// What this file is:
// SourceFreeCompilation.
// What it does:
// Source-free overlay, source binding and emission orchestration
// Why and how:
// Combines dependency facts before the ordinary binding/HIR/MIR/ABI/backend pipeline; target claims are checked before semantic compilation.
// Opt-in spans time ABI planning and LLVM emission on this existing owner. The planned CodegenUnit is part of the consumer compilation so dependent package emission can reuse it.
namespace Buk.Compiler

open System
open System.Collections.Generic
open System.Diagnostics
open System.IO
open System.IO.Compression
open System.Text
open System.Text.Json
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax


module internal SourceFreeCompilationHost =
    open CompilationHost
    open SourceFreeDependencies

    let canonicalDisjointFunctionKey =
        StableKey.create "Buk.Std.Kernel/Std.Kernel/function/GetDisjointMut"
        |> Result.toOption

    let canonicalDisjointFunctionDeclaration dependency =
        let canonicalErrorKey =
            AuthenticatedTypeIdentity.stableKey DisjointIndexErrorType
            |> StableKey.create
            |> Result.toOption

        match canonicalDisjointFunctionKey, canonicalErrorKey with
        | Some functionKey, Some errorKey ->
            Projection.declarations dependency.Bundle
            |> List.exists (fun declaration ->
                declaration.DeclarationKey = functionKey
                && declaration.GenericCapsule.IsSome
                && (match declaration.Shape with
                    | FunctionDeclaration function' -> function'.FailureType = Some errorKey
                    | _ -> false))
        | _ -> false

    let canonicalDisjointFunctionEvidence dependency =
        canonicalDisjointFunctionKey
        |> Option.exists (fun key ->
            dependency.AuthenticatedTypeKeys.Contains key
            && canonicalDisjointFunctionDeclaration dependency)

    let dependencyOverlay target (_, dependency: SourceFreeDependency) =
        if not (Target.isAdmitted target) then
            Error(WrongTarget $"BKI502 target '{target.Triple}' is not admitted")
        else
            Projection.targetHashes dependency.Bundle
            |> List.map (fun hash -> Projection.loadTarget hash target.Triple dependency.Bundle)
            |> List.fold
                (fun state candidate ->
                    match state, candidate with
                    | Error problem, _ -> Error problem
                    | Ok values, Ok value -> Ok(value :: values)
                    | Ok values, Error(WrongTarget _) -> Ok values
                    | Ok _, Error problem -> Error problem)
                (Ok [])
            |> Result.bind (function
                | [ value ] -> Ok value
                | [] -> Error(WrongTarget $"BKI501 no overlay for target '{target.Triple}'")
                | _ -> Error(VerificationFailed "BKI207 duplicate target triple"))
            |> Result.bind (fun value ->
                let projectedDeclarations = Projection.declarations dependency.Bundle
                let projectedApplications = Projection.typeApplications dependency.Bundle
                let projectedArrays = Projection.fixedArrays dependency.Bundle

                let projectedGenerics =
                    projectedDeclarations
                    |> List.choose _.GenericCapsule
                    |> List.distinct
                    |> List.map (fun hash ->
                        Projection.loadGeneric hash dependency.Cohort dependency.Bundle
                        |> Result.map Projection.capsuleFacts)
                    |> List.fold
                        (fun state candidate ->
                            match state, candidate with
                            | Ok values, Ok value -> Ok(value :: values)
                            | Error problem, _
                            | _, Error problem -> Error problem)
                        (Ok [])

                projectedGenerics
                |> Result.bind (fun generics ->
                    Projection.tryPublicAbiTypeKeys projectedDeclarations projectedApplications projectedArrays
                    |> Result.bind (fun requiredLayouts ->

                        let requiredAsyncAbis =
                            Seq.append projectedDeclarations (generics |> Seq.collect _.PrivateDeclarations)
                            |> Seq.choose (fun declaration ->
                                match declaration.Shape, declaration.CodeSymbol with
                                | FunctionDeclaration function', Some symbol when
                                    function'.ActualExecution = SuspendingContract
                                    ->
                                    Some symbol
                                | _ -> None)
                            |> Set.ofSeq

                        let asyncSymbols = value.AsyncAbis |> List.map fst

                        let asyncAnchors =
                            value.AsyncAbiAnchors
                            |> List.filter (_.StartsWith("__buk_async_abi_", StringComparison.Ordinal))

                        let nativeThreadAnchors =
                            value.AsyncAbiAnchors
                            |> List.filter (_.StartsWith("__buk_native_thread_abi_", StringComparison.Ordinal))

                        let invalidAsyncCoverage =
                            Set.ofList asyncSymbols <> requiredAsyncAbis
                            || (List.distinct asyncSymbols |> List.length) <> asyncSymbols.Length
                            || asyncAnchors.Length <> 1
                            || nativeThreadAnchors.Length > 1
                            || asyncAnchors.Length + nativeThreadAnchors.Length <> value.AsyncAbiAnchors.Length

                        if value.PointerBits <> 64 then
                            Error(VerificationFailed "BKI219 target pointer width disagrees with the admitted ABI")
                        elif value.Layouts |> List.map fst |> Set.ofList <> requiredLayouts then
                            Error(
                                VerificationFailed
                                    "BKI218 target layout coverage differs from the public ABI type set"
                            )
                        elif invalidAsyncCoverage then
                            Error(
                                VerificationFailed
                                    "BKI220 target async ABI coverage differs from projected suspending functions"
                            )
                        else
                            Ok value)))

    let combinedOverlay target dependencies =
        dependencies
        |> List.map (dependencyOverlay target)
        |> List.fold
            (fun state value ->
                state
                |> Result.bind (fun accumulated -> value |> Result.map (fun overlay -> overlay :: accumulated)))
            (Ok [])
        |> Result.bind (fun overlays ->
            let layouts =
                overlays
                |> List.collect _.Layouts
                |> List.groupBy fst
                |> List.map (fun (key, values) ->
                    let values = values |> List.map snd |> List.distinct

                    let concrete =
                        values |> List.filter (fun layout -> layout.Size <> 0 || layout.Alignment <> 1)

                    key, if concrete.IsEmpty then values else concrete)

            match layouts |> List.tryFind (snd >> List.length >> (<>) 1) with
            | Some(key, _) -> Error(VerificationFailed $"BKI503 target layouts disagree for '{StableKey.value key}'")
            | None ->
                let asyncAbis = overlays |> List.collect _.AsyncAbis |> List.groupBy fst

                match
                    asyncAbis
                    |> List.tryFind (snd >> List.map snd >> List.distinct >> List.length >> (<>) 1)
                with
                | Some(symbol, _) -> Error(VerificationFailed $"BKI503 async ABI digests disagree for '{symbol}'")
                | None ->
                    let asyncAbiAnchors = overlays |> List.collect _.AsyncAbiAnchors |> List.distinct

                    let nativeThreadAnchors =
                        asyncAbiAnchors
                        |> List.filter (_.StartsWith("__buk_native_thread_abi_", StringComparison.Ordinal))

                    if nativeThreadAnchors.Length > 1 then
                        Error(VerificationFailed "BKI503 native Thread ABI digests disagree")
                    else
                        Ok(
                            Projection.targetOverlayWithAsyncContracts
                                target.Triple
                                64
                                (layouts |> List.map (fun (key, values) -> key, values.Head))
                                (asyncAbis |> List.map (fun (symbol, values) -> symbol, values.Head |> snd))
                                asyncAbiAnchors
                        ))

    let compileSourceFreeModules
        work
        borrowDiagnostics
        rawFfiPackage
        rawFfiAuthority
        trustedAuthority
        canonicalStdAuthority
        loaderProfile
        toolchainObservation
        requireExecutable
        package
        target
        fileId
        source
        dependencies
        =


        combinedOverlay target dependencies
        |> Result.mapError DependencyFailure
        |> Result.bind (fun targetOverlay ->
            let requiredForDependency required dependency =
                let canonicalDisjointSource =
                    if canonicalDisjointFunctionDeclaration dependency then
                        canonicalDisjointFunctionKey
                        |> Option.bind (fun key -> Projection.findDeclaration key dependency.Bundle)
                    else
                        None

                required
                @ (canonicalDisjointSource |> Option.map _.DeclarationKey |> Option.toList)

            dependencies
            |> List.map (fun (required, dependency) ->
                compileSourceFree (requiredForDependency required dependency) dependency)
            |> List.fold
                (fun state value ->
                    state
                    |> Result.bind (fun accumulated ->
                        value |> Result.map (fun compilation -> compilation :: accumulated)))
                (Ok [])
            |> Result.mapError DependencyFailure
            |> Result.bind (combineSourceFreeCompilations >> Result.mapError DependencyFailure)
            |> Result.bind (fun compilation ->
                let contracts: ImportedContractSet =
                    { Contracts = compilation.Contracts
                      TypeApplications = compilation.TypeApplications
                      FixedArrays = compilation.FixedArrays
                      Conformances = compilation.Conformances
                      Relations = compilation.Relations
                      Generics = compilation.Generics
                      GenericAuthorities = compilation.GenericAuthorities
                      CanonicalDisjointFunctionKeys =
                        canonicalDisjointFunctionKey
                        |> Option.filter (fun key ->
                            dependencies
                            |> List.exists (fun (_, dependency) ->
                                dependency.AuthenticatedTypeKeys.Contains key
                                && canonicalDisjointFunctionDeclaration dependency))
                        |> Option.map Set.singleton
                        |> Option.defaultValue Set.empty }

                let catalogs = dependencies |> List.map (snd >> _.Catalog)

                let authenticatedTypeKeys =
                    dependencies
                    |> List.collect (snd >> _.AuthenticatedTypeKeys >> Set.toList)
                    |> Set.ofList

                let catalog = ImportedTypeCatalog.prepare catalogs contracts authenticatedTypeKeys
                let builtins = SemanticContext.builtins (ImportedTypeCatalog.currentContext catalog)

                ImportedDeclarations.prepare catalog contracts targetOverlay.AsyncAbis
                |> Result.map (fun prepared ->
                    ImportedGenericHir.prepare prepared, ImportedTypeCatalog.typeIndex catalog)
                |> Result.mapError ConsumerVerification
                |> Result.bind (fun (prepared, types) ->
                    Text.admit fileId source
                    |> Result.mapError ConsumerVerification
                    |> Result.map (Parser.parseWithCancellation work.Cancellation)
                    |> Result.bind (fun tree ->
                        Binding.bindModuleWithImportsWithWork
                            (checkInferenceWork work)
                            (ImportedGenericHir.imports prepared)
                            rawFfiPackage
                            rawFfiAuthority
                            trustedAuthority
                            canonicalStdAuthority
                            (ImportedGenericHir.context prepared)
                            tree
                        |> Result.mapError ConsumerDiagnostics)
                    |> Result.bind (fun bound ->
                        let diagnostics =
                            (Concurrency.analyze bound).Findings
                            |> List.choose (fun finding ->
                                if finding.Classification = DefiniteRecursion then
                                    Some
                                        { Id = "SEM305"
                                          Category = Semantic
                                          Stage = "concurrency"
                                          FileId = Some bound.FileId
                                          Range = Some finding.Origin
                                          Message = "definite recursive acquisition of the same non-reentrant lock"
                                          Related = []
                                          Notes = [] }
                                else
                                    None)
                            |> List.distinct

                        if diagnostics.IsEmpty then
                            Ok bound
                        else
                            Error(ConsumerDiagnostics diagnostics))
                    |> Result.bind (fun bound ->
                        (if requireExecutable then
                             EntryPoint.validateExecutable builtins bound
                         else
                             match package with
                             | None -> Error []
                             | Some _ -> Ok { Module = bound; Main = None })
                        |> Result.mapError ConsumerDiagnostics
                        |> Result.bind (fun program ->
                            ImportedGenericHir.complete prepared program (Hir.lower program)
                            |> Result.map _.Hir
                            |> Result.mapError ConsumerVerification)
                        |> Result.bind (
                            (if requireExecutable then
                                 Hir.verify builtins
                             else
                                 Hir.verifyLibrary builtins)
                            >> Result.mapError ConsumerVerification
                        )
                        |> Result.map (fun hir -> bound, ImportedGenericHir.imports prepared, types, hir)))
                |> Result.bind (fun (bound, imports, types, hir) ->
                    let generic = Pipeline.lower builtins hir

                    let localTypeNames =
                        (bound.Types |> List.map _.Name)
                        @ (bound.TypeTemplates |> List.map _.Definition.Name)
                        |> Set.ofList

                    let projectionBound =
                        { bound with
                            TypeTemplates =
                                ((imports.TypeTemplates
                                  |> List.filter (fun template ->
                                      not (localTypeNames.Contains template.Definition.Name))
                                  |> List.map (fun template ->
                                      { template with
                                          Definition =
                                              { template.Definition with
                                                  Exported = false } }))
                                 @ bound.TypeTemplates)
                                |> List.distinctBy _.Definition.TypeId
                            TypeApplications =
                                ((imports.TypeApplications |> List.filter _.Concrete) @ bound.TypeApplications)
                                |> List.distinctBy _.TypeId
                            FixedArrays = (imports.FixedArrays @ bound.FixedArrays) |> List.distinctBy _.TypeId
                            ImportedFunctions = bound.ImportedFunctions |> List.distinctBy _.FunctionId
                            ImportedFunctionTemplates =
                                imports.FunctionTemplates |> List.map _.Function |> List.distinctBy _.FunctionId }

                    (match Pipeline.instantiateWithWork (checkMirWork work) generic with
                     | Error problem when problem = "MIR061 conflicting imported boundary relation" ->
                         match borrowDiagnostics |> Option.map (fun diagnostics -> diagnostics generic) with
                         | Some(Ok(_ :: _ as diagnostics)) -> Error(ConsumerDiagnostics diagnostics)
                         | Some(Error(UserDiagnostics diagnostics)) -> Error(ConsumerDiagnostics diagnostics)
                         | Some(Error(CompilationCapacity capacity)) -> Error(ConsumerCapacity capacity)
                         | Some(Error CompilationCancelled) -> Error ConsumerCancelled
                         | Some(Error(InfrastructureFailure failure)) -> Error(ConsumerVerification failure)
                         | _ -> Error(ConsumerVerification problem)
                     | Error problem -> Error(ConsumerVerification problem)
                     | Ok instantiated -> Ok instantiated)
                    |> Result.bind (
                        Pipeline.specializeWithWork (checkMirWork work)
                        >> Result.mapError ConsumerVerification
                    )
                    |> Result.bind (
                        Pipeline.primitiveWithWork (checkMirWork work)
                        >> Result.mapError ConsumerVerification
                    )
                    |> Result.bind (
                        Pipeline.codegenReadyWithWork (checkMirWork work)
                        >> Result.mapError ConsumerVerification
                    )
                    |> Result.bind (fun mir ->
                        work.Queries.Measure(
                            "source-free-abi-plan",
                            fun () -> Abi.planForLoaderProfile loaderProfile target toolchainObservation mir
                        )
                        |> Result.bind (fun unit ->
                            let planned =
                                unit.Layout.Types |> List.map (fun value -> value.TypeId, value) |> Map.ofList

                            let mismatch =
                                targetOverlay.Layouts
                                |> List.tryPick (fun (key, contract) ->
                                    if contract.Size = 0 && contract.Alignment = 1 then
                                        None
                                    else
                                        match Map.tryFind key types with
                                        | None -> None
                                        | Some typeId ->
                                            match Map.tryFind typeId planned with
                                            | Some layout when
                                                layout.Size = contract.Size
                                                && layout.Alignment = contract.Alignment
                                                ->
                                                None
                                            | Some _ -> Some(StableKey.value key)
                                            | None -> None)

                            match mismatch with
                            | Some key -> Error $"BKI503 target layout mismatch for '{key}'"
                            | None when requireExecutable ->
                                work.Queries.Measure(
                                    "llvm-emit",
                                    fun () ->
                                        Backend.emitObjectWithAsyncAbiAnchors targetOverlay.AsyncAbiAnchors unit
                                )
                                |> Result.map (fun artifact -> artifact, Map.empty, unit)
                            | None ->
                                let provided =
                                    package
                                    |> Option.map (fun package ->
                                        Projection.asyncAbiAnchor package unit.Runtime.AsyncAbiDigest)
                                    |> Option.defaultValue unit.Runtime.AsyncAbiSymbol

                                match package with
                                | None -> Error "library emission requires a package identity"
                                | Some package ->
                                    Projection.projectModuleWithClosureAndSymbols
                                        compilation.Contracts
                                        compilation.Generics
                                        compilation.Relations
                                        (compilation.TypeApplications
                                         @ (dependencies
                                            |> List.collect (snd >> _.Bundle >> Projection.typeApplications))
                                         |> List.distinctBy _.TypeKey)
                                        package
                                        projectionCohort
                                        builtins
                                        projectionBound
                                        hir
                                        []
                                        None
                                        None
                                    |> Result.mapError (sprintf "%A")
                                    |> Result.bind (fun (_, symbols) ->
                                        work.Queries.Measure(
                                            "llvm-emit",
                                            fun () ->
                                                Backend.emitLibraryObjectWithAsyncAbiAnchors
                                                    symbols
                                                    provided
                                                    targetOverlay.AsyncAbiAnchors
                                                    unit
                                        )
                                        |> Result.map (fun artifact -> artifact, symbols, unit)))
                        |> Result.mapError ConsumerVerification
                        |> Result.map (fun (artifact, symbols, codegenUnit) ->
                            { Bound = bound
                              FunctionSymbols = symbols
                              ProjectionBound = projectionBound
                              ProjectionDeclarations = compilation.Contracts
                              ProjectionGenerics = compilation.Generics
                              ProjectionRelations = compilation.Relations
                              ProjectionTypeApplications =
                                compilation.TypeApplications
                                @ (dependencies |> List.collect (snd >> _.Bundle >> Projection.typeApplications))
                                |> List.distinctBy _.TypeKey
                              Hir = hir
                              Mir = mir
                              Abi = codegenUnit
                              Artifact = artifact })))))

    let querySourceFree work compute =
        work.Queries.Evaluate(
            QueryKey.create "SourceFreeCompilation",
            work.Cancellation,
            compute,
            fun (compilation: SourceFreeConsumerCompilation) -> ContentHash.ofBytes compilation.Artifact.ObjectBytes
        )
        |> function
            | Ok value -> Ok value
            | Error(QueryError.Failed failure) -> Error failure
            | Error QueryError.Cancelled -> Error ConsumerCancelled
            | Error(QueryError.Capacity capacity) -> Error(ConsumerCapacity capacity)
            | Error(QueryError.Cycle keys) ->
                Error(ConsumerVerification("QRY002 query cycle: " + String.concat " -> " keys))

    let compileSourceFreeModule requireExecutable package target fileId source requiredDeclarations dependency =
        let work =
            compilationWork System.Threading.CancellationToken.None QueryLimits.defaults

        match findLinker () with
        | None -> Error(ConsumerVerification "TOOL001 native linker was not found")
        | Some linker ->
            querySourceFree work (fun () ->
                compileSourceFreeModules
                    work
                    None
                    ""
                    None
                    None
                    None
                    "release"
                    (toolchainObservation linker)
                    requireExecutable
                    package
                    target
                    fileId
                    source
                    [ requiredDeclarations, dependency ])

    let compileSourceFreeConsumer target fileId source requiredDeclarations dependency =
        compileSourceFreeModule true None target fileId source requiredDeclarations dependency

    let compilePublishedSourceFreeWithOptimization profile target fileId source packages =
        let work =
            compilationWork System.Threading.CancellationToken.None QueryLimits.defaults

        match Abi.loaderProfile profile, findLinker () with
        | Error message, _ -> Error(ConsumerVerification message)
        | _, None -> Error(ConsumerVerification "TOOL001 native linker was not found")
        | Ok selected, Some linker ->
            let observation = toolchainObservation linker

            let rec load context dependencies remaining =
                match remaining with
                | [] -> Ok(List.rev dependencies)
                | (package, path, names) :: rest ->
                    loadLibraryDependency work localProjectionTrust package projectionCohort path context
                    |> Result.mapError consumerFailure
                    |> Result.bind (fun dependency ->
                        let authenticatedKeys =
                            let declarations = Projection.declarations dependency.Bundle
                            let declarationKeys = declarations |> List.map _.DeclarationKey |> Set.ofList

                            let canonicalErrorKey =
                                AuthenticatedTypeIdentity.stableKey DisjointIndexErrorType
                                |> StableKey.create
                                |> Result.toOption

                            let canonicalFunctionKey =
                                StableKey.create "Buk.Std.Kernel/Std.Kernel/function/GetDisjointMut"
                                |> Result.toOption

                            let canonicalEvidence =
                                match canonicalErrorKey, canonicalFunctionKey with
                                | Some errorKey, Some functionKey when
                                    StableKey.value package = "Buk.Std.Kernel"
                                    && declarationKeys.Contains errorKey
                                    && declarations
                                       |> List.exists (fun declaration ->
                                           declaration.DeclarationKey = functionKey
                                           && match declaration.Shape with
                                              | FunctionDeclaration function' -> function'.FailureType = Some errorKey
                                              | _ -> false)
                                    ->
                                    true
                                | _ -> false

                            let existingAuthenticatedKeys =
                                [ yield! AuthenticatedTypeIdentity.all |> List.map AuthenticatedTypeIdentity.stableKey
                                  yield!
                                      AuthenticatedProtocolIdentity.all
                                      |> List.map AuthenticatedProtocolIdentity.stableKey ]
                                |> List.choose (StableKey.create >> Result.toOption)
                                |> List.filter declarationKeys.Contains
                                |> Set.ofList

                            if canonicalEvidence then
                                canonicalFunctionKey
                                |> Option.map (fun functionKey -> Set.add functionKey existingAuthenticatedKeys)
                                |> Option.defaultValue existingAuthenticatedKeys
                            else
                                existingAuthenticatedKeys

                        let dependency =
                            { dependency with
                                AuthenticatedTypeKeys = authenticatedKeys }

                        let required =
                            Projection.declarations dependency.Bundle
                            |> List.filter (fun declaration -> names |> List.contains declaration.Name)
                            |> List.map _.DeclarationKey

                        load
                            (ImportedTypeCatalog.context dependency.Catalog)
                            ((required, dependency) :: dependencies)
                            rest)

            querySourceFree work (fun () ->
                load (SemanticContext.create ()) [] packages
                |> Result.bind (
                    compileSourceFreeModules
                        work
                        None
                        ""
                        None
                        None
                        None
                        selected
                        observation
                        true
                        None
                        target
                        fileId
                        source
                ))

    let compilePublishedSourceFree target fileId source packages =
        compilePublishedSourceFreeWithOptimization "baseline" target fileId source packages
