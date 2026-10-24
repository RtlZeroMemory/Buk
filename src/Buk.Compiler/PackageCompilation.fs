// What this file is:
// PackageCompilation.
// What it does:
// Dependency package composition and projection production, with opt-in nested phase timing.
// Why and how:
// A build-local dictionary owns materialized libraries; checked physical output is adapted into projection and link inputs without a second ABI policy.
// Each library compiles through LibraryCompilationMemo, which replays a retained in-process compilation, serves a persistent-store entry, or runs the leaf/dependent compiler once; every build still writes its own staged bundle/object and consumers admit bundles from those files.
// A store entry's bundle is re-signed with this process's projection signer (reseal) and must pass the producer's ordinary admission (admitStored) before it is served. The producer reads its emitted bundle once and retains exactly the image it admitted (verifiedImageBytes), so a file changed during verification is never retained; an authority change during compilation fails closed (authorityBracketed).
// Measurement spans name repeated HIR, ABI, parse and projection work. Leaf emission reuses admitted HIR; dependent emission reuses the source-free CodegenUnit. Public raw-input admission is unchanged.
// A library's diagnostics index its own entry source, so its compile failure carries that source (PackageDiagnostics), with PRJ032 replacing a cascade caused by missing authority; the memo never retains a failure, so this attribution runs on every failing request.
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


module internal PackageCompilation =
    open CompilationHost
    open SourceFreeDependencies
    open SourceFreeCompilationHost

    let projectPackageInterfaceFromAdmitted
        package
        cohort
        builtins
        (boundModule: BoundModule)
        (verified: VerifiedHir)
        contracts
        targets
        tooling
        native
        =
        Projection.projectModule package cohort builtins boundModule verified contracts targets tooling native

    // An interface-only projection lowers to MIR for the body-derived contracts, which
    // SemanticGeneric admission verifies before they are published (P6, P8), under the request's
    // verification policy (decision VC1), which also selects HIR's contract check (R11).
    let projectPackageInterface request package cohort builtins (boundModule: BoundModule) targets tooling native =
        BuildRequest.verification request
        |> Result.bind (fun policy -> VerificationShadow.forBoundModule policy request)
        |> Result.mapError VerificationFailed
        |> Result.bind (fun verification ->
            Hir.lower { Module = boundModule; Main = None }
            |> HirVerification.verifyLibrary (VerificationShadow.hirContractCheck verification.Policy) builtins
            |> VerificationShadow.reportHir verification
            |> Result.mapError VerificationFailed
            |> Result.bind (Result.mapError VerificationFailed)
            |> Result.map (fun verified -> verification.Policy, verified))
        |> Result.bind (fun (policy, verified) ->
            Pipeline.verifiedContracts policy (Pipeline.lower builtins verified)
            |> Result.mapError (MirRejection.message >> VerificationFailed)
            |> Result.bind (fun contracts ->
                projectPackageInterfaceFromAdmitted
                    package
                    cohort
                    builtins
                    boundModule
                    verified
                    contracts
                    targets
                    tooling
                    native))

    let emitPackageInterfaceFromAdmitted
        trustKey
        path
        package
        cohort
        builtins
        boundModule
        verified
        contracts
        targets
        tooling
        native
        =
        projectPackageInterfaceFromAdmitted
            package
            cohort
            builtins
            boundModule
            verified
            contracts
            targets
            tooling
            native
        |> Result.bind (fun input -> Projection.emit trustKey path input)

    let emitPackageInterface request trustKey path package cohort builtins boundModule targets tooling native =
        projectPackageInterface request package cohort builtins boundModule targets tooling native
        |> Result.bind (fun input -> Projection.emit trustKey path input)

    let ffiNativeCompanionWithContracts package (boundModule: BoundModule) contracts =
        let localRequirements =
            boundModule.NativeDependencies
            |> List.choose (fun dependency ->
                StableKey.create $"{StableKey.value package}/native/{dependency}"
                |> Result.toOption)

        let importedRequirements =
            contracts
            |> List.choose (fun contract ->
                match contract.Shape with
                | FunctionDeclaration { Ffi = Some ffi } ->
                    let owner = StableKey.value contract.ModuleKey |> fun value -> value.Split('/')[0]
                    StableKey.create $"{owner}/native/{ffi.NativeDependency}" |> Result.toOption
                | _ -> None)

        let requirements = (localRequirements @ importedRequirements) |> List.distinct

        if List.isEmpty requirements then
            None
        else
            Some(Projection.nativeCompanion requirements)

    let ffiNativeCompanion package boundModule =
        ffiNativeCompanionWithContracts package boundModule []

    // A projected function's published panic exit is the ABI its consumers call (A27). MIR
    // seeds the library's own ABI with it (MirFunction.PublishedPanic), so the two agree by
    // construction. This pairing keeps a disagreement in either direction an internal error
    // instead of a consumer that reads a plain return as an exit tag. Only code this library
    // emits is paired: an extern keeps its C symbol, a capsule's private declaration may name
    // another package's function (that package's build pairs it), and a compiler primitive
    // has no body to emit (a consumer lowers it in place; a missing symbol fails the link).
    let publishedExitProblem (unit: CodegenUnit) (symbols: Map<FunctionId, string>) (projection: ProjectionInput) =
        let exits =
            unit.Abi.FunctionExits
            |> List.map (fun exit -> exit.FunctionId, exit.MayPanic)
            |> Map.ofList

        let functions =
            symbols
            |> Map.toList
            |> List.map (fun (functionId, symbol) -> symbol, functionId)
            |> Map.ofList

        Seq.append projection.Declarations (projection.Generics |> Seq.collect _.PrivateDeclarations)
        |> Seq.tryPick (fun declaration ->
            match declaration.Shape, declaration.CodeSymbol with
            | FunctionDeclaration contract, Some symbol ->
                Map.tryFind symbol functions
                |> Option.bind (fun functionId -> Map.tryFind functionId exits)
                |> Option.bind (fun emitted ->
                    if emitted = contract.MayPanic then
                        None
                    else
                        Some
                            $"BKI505 the projected panic exit of '{declaration.Name}' ({symbol}) disagrees with its emitted ABI: published MayPanic=%b{contract.MayPanic}, emitted MayPanic=%b{emitted}")
            | _ -> None)

    let projectionTarget
        (snapshot: WorkspaceSnapshot)
        (builtins: BuiltinTypes)
        (bound: BoundModule)
        (unit: CodegenUnit)
        (symbols: Map<FunctionId, string>)
        (projection: ProjectionInput)
        =
        let keys = Dictionary<TypeId, StableKey>()

        BuiltinTypeIdentity.all
        |> List.iter (fun (identity, _) ->
            let typeId = BuiltinTypes.id builtins identity
            let value = BuiltinTypeIdentity.stableKey identity

            keys[typeId] <-
                StableKey.create value
                |> Result.defaultWith (fun _ -> invalidOp "invalid builtin key"))

        // A projected type is paired with its bound type by identity, never by name alone: an
        // imported type by the key its import resolved, a structural type by its structure, and a
        // type of this package by its declaring module and name (two modules may declare the same
        // type name).
        let declarationKeys =
            projection.Declarations
            |> List.choose (fun declaration ->
                match declaration.Shape with
                | TypeDeclaration _ ->
                    Some((StableKey.value declaration.ModuleKey, declaration.Name), declaration.DeclarationKey)
                | _ -> None)
            |> Map.ofList

        let projectedKeys =
            projection.Declarations |> List.map _.DeclarationKey |> Set.ofList

        let structuralKeys =
            projection.Declarations
            |> List.choose (fun declaration ->
                match declaration.Shape with
                | TypeDeclaration _ when
                    (StableKey.value declaration.DeclarationKey)
                        .StartsWith("buk.structural/", StringComparison.Ordinal)
                    ->
                    Some(declaration.Name, declaration.DeclarationKey)
                | _ -> None)
            |> Map.ofList

        let declarationKey (definition: SemanticTypeDefinition) =
            match definition.Kind, Map.tryFind definition.TypeId bound.ImportedKeys.Types with
            | FailureSetType _, _ ->
                Map.tryFind definition.TypeId bound.StableTypeKeys
                |> Option.bind (StableKey.create >> Result.toOption)
                |> Option.filter projectedKeys.Contains
            | (TupleType _ | CallableType _ | CFunctionPointerType _), _ -> Map.tryFind definition.Name structuralKeys
            | _, Some key when SyntheticOrigin.isSynthetic definition.Origin ->
                StableKey.create key |> Result.toOption |> Option.filter projectedKeys.Contains
            | _ ->
                Map.tryFind definition.TypeId bound.Modules.Types
                |> Option.bind (fun module' ->
                    Map.tryFind ($"{snapshot.Manifest.Name}/{module'}", definition.Name) declarationKeys)

        let declarationsByKey =
            projection.Declarations
            |> List.map (fun declaration -> declaration.DeclarationKey, declaration)
            |> Map.ofList

        for definition in bound.Types do
            declarationKey definition
            |> Option.iter (fun key ->
                keys[definition.TypeId] <- key

                match definition.Kind with
                | OpaqueType representation ->
                    Map.tryFind key declarationsByKey
                    |> Option.bind (fun declaration ->
                        match declaration.Shape with
                        | TypeDeclaration { Kind = OpaqueContract representationKey } -> Some representationKey
                        | _ -> None)
                    |> Option.iter (fun representationKey -> keys[representation] <- representationKey)
                | _ -> ())

        for template in bound.TypeTemplates do
            declarationKey template.Definition
            |> Option.iter (fun key -> keys[template.Definition.TypeId] <- key)

        let applicationKeys =
            projection.TypeApplications
            |> List.map (fun contract -> (contract.TemplateKey, contract.ArgumentKeys), contract.TypeKey)
            |> Map.ofList

        let arrayKeys =
            projection.FixedArrays
            |> List.map (fun contract -> (contract.ElementTypeKey, contract.Length), contract.TypeKey)
            |> Map.ofList

        let functionPointerKeys =
            projection.Declarations
            |> List.choose (fun declaration ->
                match declaration.Shape with
                | TypeDeclaration { Kind = CFunctionPointerContract(convention, parameters, result) } ->
                    Some((convention, parameters, result), declaration.DeclarationKey)
                | _ -> None)
            |> Map.ofList

        let nodes = ResizeArray<TypeId * TypeId list * (unit -> StableKey option)>()

        // Target layout needs concrete application identities only. Dependent
        // scalar recipes remain in generic projection metadata.
        for argument in bound.ConstantArguments do
            let literal =
                match argument.Term.Expression with
                | ScalarValue(ScalarInt32 value) -> Some(Int32ConstantContract value)
                | ScalarValue(ScalarInt64 value) -> Some(Int64ConstantContract value)
                | ScalarValue(ScalarUnsigned value) -> Some(UnsignedConstantContract value)
                | ScalarValue(ScalarBoolean value) -> Some(BooleanConstantContract value)
                | _ -> None

            match literal, keys.TryGetValue argument.Term.ValueType with
            | Some value, (true, valueType) ->
                keys[argument.TypeId] <-
                    Projection.scalarConstantKey
                        { ValueTypeKey = valueType
                          Kind = ScalarValueContract value }
            | _ -> ()

        for application in bound.TypeApplications do
            if not (keys.ContainsKey application.TypeId) then
                nodes.Add(
                    application.TypeId,
                    application.TemplateTypeId :: application.Arguments,
                    fun () ->
                        let arguments = application.Arguments |> List.map keys.TryGetValue

                        if keys.ContainsKey application.TemplateTypeId && arguments |> List.forall fst then
                            Map.tryFind (keys[application.TemplateTypeId], arguments |> List.map snd) applicationKeys
                        else
                            None
                )

        for array in bound.FixedArrays do
            if not (keys.ContainsKey array.TypeId) then
                nodes.Add(
                    array.TypeId,
                    array.ElementTypeId :: ConstantExtent.dependencies array.Length,
                    fun () ->
                        if keys.ContainsKey array.ElementTypeId then
                            match array.Length with
                            | KnownExtent length ->
                                Map.tryFind (keys[array.ElementTypeId], KnownExtentContract length) arrayKeys
                            | DependentExtent identity when keys.ContainsKey identity ->
                                Map.tryFind
                                    (keys[array.ElementTypeId], DependentExtentContract keys[identity])
                                    arrayKeys
                            | DependentExtent _ -> None
                        else
                            None
                )

        for definition in bound.Types do
            match definition.Kind with
            | CFunctionPointerType(convention, parameters, result) when not (keys.ContainsKey definition.TypeId) ->
                nodes.Add(
                    definition.TypeId,
                    result :: parameters,
                    fun () ->
                        let parameterKeys = parameters |> List.map keys.TryGetValue

                        if keys.ContainsKey result && parameterKeys |> List.forall fst then
                            Map.tryFind (convention, parameterKeys |> List.map snd, keys[result]) functionPointerKeys
                        else
                            None
                )
            | _ -> ()

        let maxNodes = 16384
        let maxEdges = 65536

        let edgeCount =
            nodes
            |> Seq.sumBy (fun (_, dependencies, _) -> dependencies |> List.distinct |> List.length |> int64)

        let mutable targetPairingProblem = None

        if nodes.Count > maxNodes || edgeCount > int64 maxEdges then
            targetPairingProblem <- Some "BKI504 target type graph exceeds the bounded pairing budget"
        else
            let waiting = Dictionary<TypeId, ResizeArray<int>>()
            let remaining = Array.zeroCreate nodes.Count
            let attempted = Array.zeroCreate nodes.Count

            nodes
            |> Seq.iteri (fun index (_, dependencies, _) ->
                let dependencies = dependencies |> List.distinct
                remaining[index] <- dependencies |> List.filter (keys.ContainsKey >> not) |> List.length

                dependencies
                |> List.iter (fun dependency ->
                    let values =
                        match waiting.TryGetValue dependency with
                        | true, values -> values
                        | _ ->
                            let values = ResizeArray<int>()
                            waiting[dependency] <- values
                            values

                    values.Add index))

            let ready = Queue<int>()

            remaining
            |> Array.iteri (fun index count ->
                if count = 0 then
                    ready.Enqueue index)

            while ready.Count > 0 do
                let index = ready.Dequeue()

                if not attempted[index] then
                    attempted[index] <- true
                    let target, _, resolve = nodes[index]

                    match resolve () with
                    | Some key ->
                        keys[target] <- key

                        match waiting.TryGetValue target with
                        | true, values ->
                            values
                            |> Seq.iter (fun dependent ->
                                remaining[dependent] <- remaining[dependent] - 1

                                if remaining[dependent] = 0 then
                                    ready.Enqueue dependent)
                        | _ -> ()
                    | None -> ()

        Projection.tryPublicAbiTypeKeys projection.Declarations projection.TypeApplications projection.FixedArrays
        |> Result.mapError (fun problem -> InfrastructureFailure $"{problem}")
        |> Result.bind (fun required ->
            Projection.trySymbolicTypeKeys projection.Declarations projection.TypeApplications projection.FixedArrays
            |> Result.mapError (fun problem -> InfrastructureFailure $"{problem}")
            |> Result.map (fun symbolic -> required, symbolic))
        |> Result.bind (fun (required, symbolic) ->

            let concreteLayouts =
                (unit.Layout.Types
                 |> List.choose (fun layout ->
                     match keys.TryGetValue layout.TypeId with
                     | true, key when required.Contains key ->
                         Some(
                             key,
                             { Size = layout.Size
                               Alignment = layout.Alignment }
                         )
                     | _ -> None))
                @ (projection.Declarations
                   |> List.choose (fun declaration ->
                       match declaration.Shape with
                       | TypeDeclaration { Kind = CFunctionPointerContract _ } when
                           required.Contains declaration.DeclarationKey
                           ->
                           Some(declaration.DeclarationKey, { Size = 8; Alignment = 8 })
                       | TypeDeclaration { Kind = CallableTypeContract _ } when
                           required.Contains declaration.DeclarationKey
                           ->
                           let size, alignment = ValueLayout.callable
                           Some(declaration.DeclarationKey, { Size = size; Alignment = alignment })
                       | _ -> None))
                @ (bound.Types
                   |> List.choose (fun definition ->
                       match definition.Kind, keys.TryGetValue definition.TypeId with
                       | OpaqueType _, (true, key) ->
                           Map.tryFind key declarationsByKey
                           |> Option.bind (fun declaration ->
                               match declaration.Shape with
                               | TypeDeclaration { Kind = OpaqueContract representationKey } when
                                   required.Contains representationKey
                                   ->
                                   Some representationKey
                               | TypeDeclaration { Kind = OpaqueInlineContract } when required.Contains key ->
                                   Some key
                               | _ -> None)
                           |> Option.bind (fun layoutKey ->
                               unit.Layout.Types
                               |> List.tryFind (fun layout -> layout.TypeId = definition.TypeId)
                               |> Option.map (fun layout ->
                                   layoutKey,
                                   { Size = layout.Size
                                     Alignment = layout.Alignment }))
                       | _ -> None))
                |> List.distinctBy fst

            let concreteKeys = concreteLayouts |> List.map fst |> Set.ofList

            let symbolicLayouts =
                Set.difference (Set.intersect required symbolic) concreteKeys
                |> Set.toList
                |> List.map (fun key -> key, { Size = 0; Alignment = 1 })

            let layouts = concreteLayouts @ symbolicLayouts
            let exitProblem = publishedExitProblem unit symbols projection

            if targetPairingProblem.IsSome then
                Error(InfrastructureFailure targetPairingProblem.Value)
            elif exitProblem.IsSome then
                Error(InfrastructureFailure exitProblem.Value)
            elif layouts |> List.map fst |> Set.ofList <> required then
                let missing =
                    Set.difference required (layouts |> List.map fst |> Set.ofList)
                    |> Set.toList
                    |> List.map StableKey.value
                    |> String.concat ", "

                Error(InfrastructureFailure $"BKI504 target layout coverage is incomplete: {missing}")
            else
                let projectedAsyncSymbols =
                    Seq.append projection.Declarations (projection.Generics |> Seq.collect _.PrivateDeclarations)
                    |> Seq.choose (fun declaration ->
                        match declaration.Shape, declaration.CodeSymbol with
                        | FunctionDeclaration function', Some symbol when
                            function'.ActualExecution = SuspendingContract
                            ->
                            Some symbol
                        | _ -> None)
                    |> Set.ofSeq

                let asyncAbis =
                    [ yield!
                          unit.Runtime.AsyncFunctions
                          |> Map.toList
                          |> List.choose (fun (functionId, plan) ->
                              Map.tryFind functionId symbols
                              |> Option.bind (fun symbol ->
                                  if projectedAsyncSymbols.Contains symbol then
                                      Some(symbol, plan.AsyncAbiDigest)
                                  else
                                      None))
                      yield!
                          (Pipeline.value unit.Mir).ImportedFunctions
                          |> List.choose (fun imported ->
                              if projectedAsyncSymbols.Contains imported.LinkName then
                                  imported.AsyncAbiDigest |> Option.map (fun digest -> imported.LinkName, digest)
                              else
                                  None) ]
                    |> List.distinct

                let abiAnchors =
                    [ yield Projection.asyncAbiAnchor projection.Package unit.Runtime.AsyncAbiDigest
                      match unit.Abi.NativeThread with
                      | Some native -> yield Projection.nativeThreadAbiAnchor native.AbiDigest
                      | None -> () ]

                Ok(Projection.targetOverlayWithAsyncContracts snapshot.Target.Triple 64 layouts asyncAbis abiAnchors))

    // The interface location and native filename prefix in private staging. Materialization
    // returns the actual ordered object paths; no object implies an interface by extension.
    let libraryPaths outputRoot (snapshot: WorkspaceSnapshot) =
        Path.Combine(outputRoot, snapshot.Manifest.Name + ".bki"),
        Path.Combine(
            outputRoot,
            snapshot.Manifest.Name
            + if snapshot.Target.Triple = "x86_64-pc-windows-msvc" then
                  ".obj"
              else
                  ".o"
        )

    // The producer re-admits its emitted interface through the ordinary consumer route
    // before the bytes may be retained. The file is read once into a bounded image; that
    // image is what admission authenticates and verifies and what the producer retains, so
    // a file that changes during verification can never be retained in place of it.
    let verifiedImageBytes work trust package cohort image =
        loadLibraryImage work trust package cohort image (SemanticContext.create ())
        |> Result.map (fun _ -> Projection.imageBytes image)

    let private verifiedBundleBytes work trust package cohort bundlePath =
        Projection.readImage bundlePath
        |> Result.mapError (sprintf "%A" >> InfrastructureFailure)
        |> Result.bind (verifiedImageBytes work trust package cohort)

    // A leaf library binds in a fresh context without import selection (R21) and orders a binding
    // rejection; its failures leave in its own member files.
    let compileLeafLibrary work authorities signer trust cohort outputRoot context (snapshot: WorkspaceSnapshot) =
        let raw, trusted, canonical = FfiBindgen.authoritiesFor authorities snapshot

        let driver =
            CompilationDriver(
                work.Queries,
                work.Cancellation,
                DriverInputs.ofSnapshot work snapshot snapshot.Profile snapshot.ToolchainIdentity context (fun _ ->
                    Ok(
                        { Imports = LeafImports
                          RawFfi = raw
                          Trusted = trusted
                          Canonical = canonical
                          PresentBind =
                            fun rebind ->
                                Diagnostics.order
                                >> FfiBindgen.explainWithCaptured authorities snapshot (Some rebind)
                          Identity = DriverImportIdentity.ofAuthorities "leaf" raw trusted canonical }
                        : DriverImportProduct
                    )),
                DriverRoute.leaf
            )

        StableKey.create snapshot.Manifest.Name
        |> Result.mapError InfrastructureFailure
        |> Result.bind (fun package ->
            driver.Bound()
            |> Result.bind (fun bound ->
                driver.Hir LibraryShape
                |> Result.bind (fun hir ->
                    driver.Generic LibraryShape
                    |> Result.bind (fun generic ->
                        driver.Mir LibraryShape |> Result.map (fun _ -> Pipeline.contracts generic))
                    |> Result.bind (fun contracts ->
                        driver.CodegenUnit LibraryShape
                        |> Result.bind (fun verified ->
                            let builtins = SemanticContext.builtins (SemanticContext.create ())
                            let unit = Abi.value verified

                            work.Queries.Measure(
                                "preliminary-projection",
                                fun () ->
                                    Projection.projectModuleWithClosureAndSymbols
                                        []
                                        []
                                        []
                                        []
                                        package
                                        cohort
                                        builtins
                                        bound
                                        hir
                                        contracts
                                        []
                                        None
                                        (ffiNativeCompanion package bound)
                                    |> Result.mapError (sprintf "%A" >> InfrastructureFailure)
                            )
                            |> Result.bind (fun (preliminary, symbols) ->
                                work.Queries.Measure(
                                    "llvm-emit",
                                    fun () ->
                                        CompilerBuildIdentity.nativeCurrent "leaf-emit" work.NativeImages
                                        |> ignore

                                        Backend.emitVerifiedLibraryObjectWithAsyncAbiAnchors
                                            work.Workers
                                            work.Jobs
                                            work.Partitions.Value
                                            work.Cancellation
                                            (VerificationPolicy.verifiesEachLlvmPass work.Verification)
                                            symbols
                                            (Projection.asyncAbiAnchor package unit.Runtime.AsyncAbiDigest)
                                            []
                                            verified
                                        |> Result.mapError InfrastructureFailure
                                )
                                |> Result.bind (fun artifact ->
                                    let native = ffiNativeCompanion package bound

                                    projectionTarget snapshot builtins bound unit symbols preliminary
                                    |> Result.bind (fun target ->
                                        let bundlePath, _ = libraryPaths outputRoot snapshot

                                        work.Queries.Measure(
                                            "package-interface-emit",
                                            fun () ->
                                                emitPackageInterfaceFromAdmitted
                                                    signer
                                                    bundlePath
                                                    package
                                                    cohort
                                                    builtins
                                                    bound
                                                    hir
                                                    contracts
                                                    [ target ]
                                                    None
                                                    native
                                                |> Result.mapError (sprintf "%A" >> InfrastructureFailure)
                                        )
                                        |> Result.bind (fun _ ->
                                            verifiedBundleBytes work trust package cohort bundlePath
                                            |> Result.map (fun bundle ->
                                                { LibraryCompilationMemo.Bundle = bundle
                                                  LibraryCompilationMemo.Objects = artifact.Objects }))))))))))

    // Why a module of a source dependency does not export a member: a declaration it declares
    // without `export` is reported with its declaring file.
    let private unexportedMember (dependencySnapshot: WorkspaceSnapshot) (dependencyTree: Lazy<SyntaxTree>) =
        fun (path: string) (member': Token) ->
            let dependencyTree = dependencyTree.Value

            let declaring =
                dependencyTree.Modules
                |> List.tryFind (fun module' -> DependencyImports.modulePathText module' = path)
                |> Option.bind (fun module' ->
                    let inside (range: TextRange) =
                        range.Start >= module'.Extent.Start
                        && range.Start <= TextRange.finish module'.Extent

                    let declared =
                        [ for function' in dependencyTree.Functions do
                              yield function'.Name, function'.Visibility
                          for type' in dependencyTree.Types do
                              yield type'.Name, type'.Visibility
                          for alias in dependencyTree.TypeAliases do
                              yield alias.Name, alias.Visibility
                          for interface' in dependencyTree.Interfaces do
                              yield interface'.Name, interface'.Visibility
                          for constant in dependencyTree.Constants do
                              yield constant.Name, constant.Visibility ]

                    declared
                    |> List.tryPick (fun (name, visibility) ->
                        match name with
                        | Some name when name.Text = member'.Text && inside name.Range ->
                            let file =
                                PackageSources.tryMemberAt name.Range.Start dependencySnapshot.Sources
                                |> Option.map _.RelativePath
                                |> Option.defaultValue "buk.toml"

                            Some(Visibility.ofKeyword visibility, file)
                        | _ -> None))

            match declaring with
            | Some(InternalVisibility, file) ->
                $"'{member'.Text}' is internal to package '{dependencySnapshot.Manifest.Name}' (declared in {file}) and is not exported"
            | Some(PrivateVisibility, file) ->
                $"'{member'.Text}' is private to module {path} of package '{dependencySnapshot.Manifest.Name}' (declared in {file}) and is not exported"
            | _ -> $"module {path} of package '{dependencySnapshot.Manifest.Name}' does not export '{member'.Text}'"

    /// The dependencies a package binds against: its whole loaded closure, each with the
    /// declarations the package's imports select from it (DependencyImports), and the names those
    /// imports bind per member module. Transitive dependencies are loaded for the capsules they
    /// own and serve no import path.
    let sourceFreeImports work authorities (snapshot: WorkspaceSnapshot) (tree: SyntaxTree) dependencies =
        let canonicalTypeKeys (dependency: WorkspaceSnapshot) =
            let pending = Stack<WorkspaceSnapshot>()
            let visited = HashSet<string>(StringComparer.Ordinal)
            let mutable keys = Set.empty
            pending.Push dependency

            while pending.Count > 0 do
                let current = pending.Pop()

                if visited.Add(ContentHash.value current.Identity) then
                    FfiBindgen.capturedCanonical authorities current
                    |> Option.bind (Ffi.canonicalSemantics current.Manifest.Name)
                    |> Option.iter (fun semantics ->
                        keys <-
                            semantics
                            |> Set.filter (fun key ->
                                AuthenticatedTypeIdentity.tryStableKey key |> Option.isSome
                                || AuthenticatedProtocolIdentity.tryStableKey key |> Option.isSome
                                || key = "Buk.Std.Kernel/Std.Kernel/function/GetDisjointMut")
                            |> Set.toList
                            |> List.choose (StableKey.create >> Result.toOption)
                            |> Set.ofList
                            |> Set.union keys)

                    current.Dependencies |> List.iter (snd >> pending.Push)

            keys

        let isDirect (library: WorkspaceSnapshot) =
            snapshot.Dependencies
            |> List.exists (fun (_, dependency) -> dependency.ManifestPath = library.ManifestPath)

        let direct =
            dependencies
            |> List.filter (fun ((library: WorkspaceSnapshot), _) -> isDirect library)
            |> List.map (fun ((library: WorkspaceSnapshot), dependency) ->
                let contracts = Projection.declarations dependency.Bundle

                // Only SEM212's text reads the dependency's sources: parse them on that failure,
                // never on the success path.
                let libraryTree =
                    lazy (work.Queries.Measure("import-parse", fun () -> Parser.parsePackage library.Sources))

                ({ Package = library.Manifest.Name
                   Contracts = contracts
                   Modules =
                     DependencyImports.projectedModules library.Manifest.Name (Projection.modules dependency.Bundle)
                   // The compiler-owned prelude a dependency supplies whatever the imports name.
                   CompilerKnown =
                     DependencyImports.compilerKnownKeys
                         (fun identity ->
                             contracts
                             |> List.map (fun contract -> contract.Name, contract.DeclarationKey)
                             |> FfiBindgen.authenticateBuiltinProtocol
                                 (FfiBindgen.capturedCanonical authorities library)
                                 library
                                 identity)
                         (canonicalTypeKeys library)
                         contracts
                         tree
                   Unexported = unexportedMember library libraryTree }
                : DependencyImports.Dependency))

        DependencyImports.select
            (Some(Text.fileId (PackageSources.text snapshot.Sources)))
            tree
            snapshot.Manifest.Name
            direct
        |> Result.mapError UserDiagnostics
        |> Result.map (fun selection ->
            dependencies
            |> List.map (fun ((library: WorkspaceSnapshot), dependency) ->
                let authenticatedKeys = canonicalTypeKeys library

                let authenticatedKeys =
                    match SourceFreeCompilationHost.canonicalDisjointFunctionKey with
                    | Some key when
                        Set.contains key authenticatedKeys
                        && SourceFreeCompilationHost.canonicalDisjointFunctionDeclaration dependency
                        ->
                        authenticatedKeys
                    | Some key -> Set.remove key authenticatedKeys
                    | None -> authenticatedKeys

                ((Map.tryFind library.Manifest.Name selection.Required |> Option.defaultValue [])
                 @ DependencyImports.startupKeys tree authenticatedKeys (Projection.declarations dependency.Bundle)
                 |> List.distinct),
                { dependency with
                    AuthenticatedTypeKeys = authenticatedKeys }),
            selection.Names)

    let resolveNativePlan (snapshot: WorkspaceSnapshot) =
        let snapshots =
            let rec flatten (value: WorkspaceSnapshot) =
                value
                :: (value.Dependencies
                    |> List.map snd
                    |> List.sortBy (fun dependency -> ContentHash.value dependency.Identity)
                    |> List.collect flatten)

            flatten snapshot

        let kind =
            function
            | ManifestSystemLibrary -> SystemLibrary
            | ManifestStaticArchive -> StaticArchive
            | ManifestImportLibrary -> ImportLibrary
            | ManifestDynamicLibrary -> DynamicLibrary
            | ManifestObjectFile -> ObjectFile
            | ManifestAppleFramework -> AppleFramework

        Ok(
            snapshots
            |> List.collect (fun package ->
                package.NativeInputs
                |> List.map (fun (input: ResolvedNativeInput) ->
                    ({ Dependency = input.Dependency
                       Id = input.Id
                       Kind = kind input.Kind
                       Path = input.Path
                       SdkName = input.SdkName
                       Identity = input.Identity }
                    : NativeLinkInput))),
            snapshots
            |> List.collect (fun package ->
                package.NativeOrder
                |> List.map (function
                    | ResolvedInput id -> NativeInput id
                    | ResolvedGroup ids -> NativeGroup ids
                    | ResolvedWholeArchive id -> NativeWholeArchive id)),
            { Payloads =
                snapshots
                |> List.collect (fun package ->
                    package.RuntimePayloads
                    |> List.map (fun (payload: ResolvedRuntimePayload) ->
                        ({ Id = payload.Id
                           SourcePath = payload.SourcePath
                           Destination = payload.Destination
                           Loader = payload.Loader
                           Identity = payload.Identity }
                        : RuntimePayload))) }
        )

    let compileDependentLibrary
        reuse
        work
        root
        authorities
        signer
        trust
        cohort
        outputRoot
        context
        (snapshot: WorkspaceSnapshot)
        dependencies
        =
        let raw, trusted, canonical = FfiBindgen.authoritiesFor authorities snapshot

        let driver =
            CompilationDriver(
                work.Queries,
                work.Cancellation,
                DriverInputs.ofSnapshot work snapshot root.Profile root.ToolchainIdentity context (fun tree ->
                    sourceFreeImports work authorities snapshot tree dependencies
                    |> Result.bind (fun imports ->
                        work.Queries.Measure(
                            "sf-import-prepare",
                            fun () ->
                                prepareConsumerImports
                                    work.Workers
                                    reuse
                                    work.Cancellation
                                    work.Queries
                                    snapshot.Target
                                    (raw, trusted, canonical)
                                    imports
                        )
                        |> Result.mapError sourceFreeFailure)
                    |> Result.map (fun consumer ->
                        { DriverImportProduct.consumer raw trusted canonical consumer with
                            PresentBind =
                                fun rebind -> FfiBindgen.explainWithCaptured authorities snapshot (Some rebind) })),
                DriverRoute.consumer
            )

        StableKey.create snapshot.Manifest.Name
        |> Result.mapError InfrastructureFailure
        |> Result.bind (fun package ->
            driver.Imports()
            |> Result.bind (fun _ ->
                work.Queries.Measure(
                    "source-free-compile",
                    fun () ->
                        driver.Emitted(
                            LibraryShape,
                            Some
                                { Key = package
                                  Native = ffiNativeCompanionWithContracts package },
                            false
                        )
                )
                |> Result.mapError (DriverFailure.consumer driver.Verification >> sourceFreeFailure))
            |> Result.bind (fun compilation ->
                let native =
                    ffiNativeCompanionWithContracts
                        package
                        compilation.ProjectionBound
                        compilation.ProjectionDeclarations

                // The emission's projection with symbols carries the native companion: it is the
                // preliminary interface, as for a leaf library (ruling R24).
                compilation.Projection
                |> Option.map Ok
                |> Option.defaultValue (Error(CompilerInvariantFailure "a library emission has no projection"))
                |> Result.bind (fun preliminary ->
                    let unit = work.Queries.Measure("dependent-abi-plan", fun () -> compilation.Abi)

                    projectionTarget
                        snapshot
                        (SemanticContext.builtins compilation.Bound.Context)
                        compilation.Bound
                        unit
                        compilation.FunctionSymbols
                        preliminary
                    |> Result.bind (fun target ->
                        let bundlePath, _ = libraryPaths outputRoot snapshot

                        work.Queries.Measure(
                            "final-projection",
                            fun () ->
                                Projection.projectModuleWithClosure
                                    compilation.ProjectionDeclarations
                                    compilation.ProjectionGenerics
                                    compilation.ProjectionRelations
                                    compilation.ProjectionTypeApplications
                                    package
                                    cohort
                                    (SemanticContext.builtins compilation.Bound.Context)
                                    compilation.ProjectionBound
                                    compilation.Hir
                                    compilation.Contracts
                                    [ target ]
                                    None
                                    native
                                |> Result.bind (Projection.emit signer bundlePath)
                                |> Result.mapError (sprintf "%A" >> InfrastructureFailure)
                        )
                        |> Result.bind (fun _ ->
                            verifiedBundleBytes work trust package cohort bundlePath
                            |> Result.map (fun bundle ->
                                { LibraryCompilationMemo.Bundle = bundle
                                  LibraryCompilationMemo.Objects = compilation.Artifact.Objects }))))))

    /// Runs compile and then rereads the authority inputs (grant and receipt content identities)
    /// that were read before it: a product compiled while they changed fails closed, so it is
    /// neither retained nor published under a key that records the earlier authority scope.
    let authorityBracketed
        (authorityInputs: unit -> Result<'authority, CompilerFailure>)
        (authority: 'authority)
        (compile: unit -> Result<'product, CompilerFailure>)
        ()
        =
        compile ()
        |> Result.bind (fun product ->
            authorityInputs ()
            |> Result.bind (fun current ->
                if current = authority then
                    Ok product
                else
                    Error(InfrastructureFailure "authority inputs changed during library compilation")))

    /// One dependency materialized into a build's staging directory. Vector is the interface
    /// vector of its admitted image, which the keys of its dependents bind (decision ECUT1).
    type CompiledLibrary =
        { BundlePath: string
          ObjectPaths: string list
          Vector: InterfaceVector }

    /// A package's transitive dependency closure in load order: its direct dependencies in
    /// declaration order, then breadth first every transitive one, each once by manifest path
    /// under the alias that first reached it. A capsule is shared by its owner (decision CP2), so
    /// a direct dependency's capsule may reference a capsule only its own dependency publishes.
    /// Loading allocates each member after the preceding one, so this order also fixes the
    /// imported catalogs' allocation order, which library and executable keys bind.
    let dependencyClosure (dependencies: (string * WorkspaceSnapshot) list) =
        let seen =
            HashSet<string>(
                if OperatingSystem.IsWindows() then
                    StringComparer.OrdinalIgnoreCase
                else
                    StringComparer.Ordinal
            )

        let closure = ResizeArray<string * WorkspaceSnapshot>()

        for alias, snapshot in dependencies do
            if seen.Add snapshot.ManifestPath then
                closure.Add((alias, snapshot))

        let pending = Queue<WorkspaceSnapshot>(dependencies |> List.map snd)

        while pending.Count > 0 do
            let current = pending.Dequeue()

            for alias, dependency in current.Dependencies do
                if seen.Add dependency.ManifestPath then
                    closure.Add((alias, dependency))
                    pending.Enqueue dependency

        closure |> Seq.toList

    /// The authority one root's compile reads: captured once, before its libraries compile, and
    /// passed to every reader (libraryCompiler, the session's Imports key).
    let captureAuthorities (work: CompilationWork) root =
        FfiBindgen.captureAuthorities work.Request work.Queries.Limits root

    // `authorities` is the root's capture (captureAuthorities); a capture failure is reported
    // where a library first needs it. `staging` scopes this compiler's products: its
    // LibraryCompilation and LibraryImports keys bind it, because their products name staged
    // files and fill this call's `compiled` table.
    let libraryCompiler memo work (root: WorkspaceSnapshot) staging authorities =
        LibraryCompilationMemo.attachAdmissions memo work
        work.Partitions.Value <- LibraryCompilationMemo.partitionCache memo work
        let scope = ContentHash.value (ContentHash.ofString staging)

        let cohort = projectionCohort

        // The process's signer is demanded where a bundle is sealed, resealed or admitted, never
        // up front: a build whose requests seal nothing creates none. The build that brings it
        // into existence counts projection-signer-created.
        let demand (accessor: unit -> 'value) =
            let created = projectionSignerCreated ()
            let value = accessor ()

            if not created then
                work.Queries.Count "projection-signer-created"

            value

        let signer () = demand projectionSigner
        let trust () = demand projectionTrust

        // The package loader has already admitted an acyclic dependency graph.
        // This build-local table publishes only materialized libraries, so recursion
        // shares a dependency once without serving a partially compiled library.
        let compiled =
            Collections.Generic.Dictionary<string, CompiledLibrary>(
                if OperatingSystem.IsWindows() then
                    StringComparer.OrdinalIgnoreCase
                else
                    StringComparer.Ordinal
            )

        // A package loads its dependency closure (transitive members serve no import path) in
        // one context, each member after the preceding one. Rebase every catalog onto the final
        // allocation frontier so later imports cannot allocate IDs that another dependency
        // already owns.
        let loadDependencyClosure (dependencies: (string * WorkspaceSnapshot) list) =
            let dependencies = dependencyClosure dependencies

            let rec load context values remaining =
                match remaining with
                | [] ->
                    Ok(
                        values
                        |> List.rev
                        |> List.map (fun (snapshot, dependency: SourceFreeDependency) ->
                            snapshot,
                            { dependency with
                                Catalog = ImportedTypeCatalog.withContext context dependency.Catalog })
                    )
                | (_, snapshot: WorkspaceSnapshot) :: rest ->
                    let bundlePath = compiled[snapshot.ManifestPath].BundlePath

                    StableKey.create snapshot.Manifest.Name
                    |> Result.mapError InfrastructureFailure
                    |> Result.bind (fun package ->
                        loadLibraryDependency work (trust ()) package cohort bundlePath context)
                    |> Result.bind (fun dependency ->
                        load (ImportedTypeCatalog.context dependency.Catalog) ((snapshot, dependency) :: values) rest)

            load (SemanticContext.create ()) [] dependencies

        // Key derivation, binding and import authority share one captured image graph.
        // Reread identities after producing or serving a product; a changed observation
        // fails closed before publication or materialization.
        let authorityInputs () =
            FfiBindgen.authorityInputs work.Cancellation work.Queries.Limits root

        // Dependencies materialize first because a library's memo key binds the interface
        // vectors of its whole closure, which recursion has then compiled. The memo either
        // replays a retained compilation or runs the ordinary leaf/dependent compiler once;
        // either way this build writes its own staged copies, and consumers admit them through
        // loadDependencyClosure.
        let rec compileDependency authorities (snapshot: WorkspaceSnapshot) =
            work.Cancellation.ThrowIfCancellationRequested()

            match compiled.TryGetValue snapshot.ManifestPath with
            | true, library -> Ok library
            | false, _ ->
                snapshot.Dependencies
                |> List.fold
                    (fun state (_, dependency) ->
                        state
                        |> Result.bind (fun () -> compileDependency authorities dependency |> Result.map ignore))
                    (Ok())
                |> Result.bind (fun () ->
                    let authority = FfiBindgen.capturedInputs authorities

                    let key =
                        work.Queries.Measure(
                            "library-cache-key",
                            fun () ->
                                dependencyClosure snapshot.Dependencies
                                |> List.map (fun (alias, dependency) ->
                                    { LibraryCompilationMemo.Alias = alias
                                      LibraryCompilationMemo.Snapshot = dependency
                                      LibraryCompilationMemo.Vector = compiled[dependency.ManifestPath].Vector })
                                |> LibraryCompilationMemo.key root work snapshot authorities
                        )

                    // This library's file ids index its own entry source, not the request
                    // root's. Attribute its diagnostics here (or the authority gap that caused
                    // them); failures of its dependencies were already attributed by their
                    // own compileDependency call.
                    // A leaf library's own failure arrives localized with its own sources (its
                    // member paths); a dependency's keeps the sources it was attributed with.
                    let attribute =
                        function
                        | CompilerFailure.OwnDiagnostics snapshot.Sources diagnostics ->
                            PackageDiagnostics(
                                Diagnostics.packageSources snapshot.Sources,
                                FfiBindgen.explainWithCaptured authorities snapshot None diagnostics
                            )
                            |> CompilerFailure.localize snapshot.Sources
                        | failure -> failure

                    // A library compile's products are keyed by its root and its memo key (which
                    // covers the captured authority scopes and the dependency images): two roots
                    // never share a driver product, as at the base, while the memo owns reuse.
                    let context =
                        [ "library"
                          ContentHash.value root.Identity
                          ContentHash.value (LibraryCompilationMemo.keyValue key) ]

                    let compileLibrary () =
                        let product =
                            match snapshot.Dependencies with
                            | [] ->
                                compileLeafLibrary
                                    work
                                    authorities
                                    (signer ())
                                    (trust ())
                                    cohort
                                    staging
                                    context
                                    snapshot
                            | dependencies ->
                                loadDependencyClosure dependencies
                                |> Result.bind (
                                    compileDependentLibrary
                                        (LibraryCompilationMemo.importReuse memo)
                                        work
                                        root
                                        authorities
                                        (signer ())
                                        (trust ())
                                        cohort
                                        staging
                                        context
                                        snapshot
                                )

                        product |> Result.mapError attribute

                    // A persistent entry authenticated by the per-user cache key carries a
                    // bundle signed by the process that produced it. It is re-signed with this
                    // process's projection signer and must then pass the producer's ordinary
                    // admission, exactly like a freshly emitted bundle; the admitted image's
                    // bytes are what the memo retains and this build materializes.
                    let admitStored (bytes: byte array) =
                        match
                            StableKey.create snapshot.Manifest.Name,
                            Projection.imageOfBytes bytes |> Result.bind (Projection.reseal (signer ()))
                        with
                        | Error _, _
                        | _, Error _ -> Error "malformed-interface"
                        | Ok package, Ok image ->
                            verifiedImageBytes work (trust ()) package cohort image
                            |> Result.mapError (fun _ -> "admission")

                    // The memo never retains a failure, so every failing request compiles on
                    // the miss path and receives this attribution, including PRJ032. A hit is a
                    // retained success whose key records the authority scope it bound under;
                    // a missing or stale grant changes that scope and therefore misses.
                    LibraryCompilationMemo.obtain
                        memo
                        work
                        (snapshot.Manifest.Name, snapshot.Target.Triple)
                        key
                        admitStored
                        (authorityBracketed authorityInputs authority compileLibrary)
                    |> Result.bind (fun artifact ->
                        authorityBracketed authorityInputs authority (fun () -> Ok artifact) ())
                    |> Result.bind (fun artifact ->
                        LibraryCompilationMemo.interfaceVector artifact
                        |> Result.mapError (sprintf "%A" >> InfrastructureFailure)
                        |> Result.map (fun vector ->
                            let bundlePath, objectPath = libraryPaths staging snapshot
                            let objectPaths = LibraryCompilationMemo.materialize artifact bundlePath objectPath

                            let library =
                                { BundlePath = bundlePath
                                  ObjectPaths = objectPaths
                                  Vector = vector }

                            compiled.Add(snapshot.ManifestPath, library)
                            library)))

        let compile (snapshot: WorkspaceSnapshot) =
            authorities
            |> Result.bind (fun authorities ->
                work.Queries.Evaluate(
                    QueryKey.create (
                        DriverKey.name
                            "LibraryCompilation"
                            snapshot.Manifest.Name
                            (DriverKey.hash
                                [ ContentHash.value root.Identity; ContentHash.value snapshot.Identity; scope ])
                    ),
                    work.Cancellation,
                    (fun () -> compileDependency authorities snapshot),
                    (fun _ -> snapshot.Identity),
                    current =
                        (fun _ ->
                            CompilerBuildIdentity.nativeCurrent "library-current" work.NativeImages
                            |> Result.isOk),
                    publish =
                        (fun () ->
                            CompilerBuildIdentity.nativeCurrent "library-publish" work.NativeImages
                            |> Result.isOk)
                )
                |> CompilerFailure.ofQueryResult)

        let load dependencies =
            work.Queries.Evaluate(
                QueryKey.create (
                    DriverKey.name
                        "LibraryImports"
                        root.Manifest.Name
                        (DriverKey.hash [ ContentHash.value root.Identity; scope ])
                ),
                work.Cancellation,
                (fun () -> loadDependencyClosure dependencies),
                (fun _ -> root.Identity)
            )
            |> CompilerFailure.ofQueryResult

        // Key derivation, the outer LibraryCompilation predicates and every nested
        // memo obtain read the held native scope, so one library compile holds it
        // for its whole demand; callers already holding a scope lend theirs. The
        // semantic LibraryImports load stays outside it (R80).
        let compile snapshot =
            CompilerBuildIdentity.withNativeImages work.NativeImages (fun _ -> compile snapshot)

        compiled, load, compile

    /// Prepares a package's dependency imports through the build's own route: its dependency
    /// libraries compile (or replay from `libraries`), load with their closure, the package's
    /// imports select their declarations, and the result is prepared for binding. A session given
    /// this provider (the semantic services) binds exactly as a build does.
    let consumerImports
        libraries
        (request: BuildRequest)
        limits
        (queries: QueryExecutor)
        (snapshot: WorkspaceSnapshot)
        authorities
        =
        compilationWork request limits
        |> Result.bind (fun work ->

            let staging =
                Path.Combine(BuildRequest.temporaryDirectory request, "buk-imports-" + Guid.NewGuid().ToString("N"))

            Directory.CreateDirectory staging |> ignore

            try
                let _, loadDependencyClosure, compileDependency =
                    queries.Measure(
                        "import-library-environment",
                        fun () -> libraryCompiler libraries work snapshot staging authorities
                    )

                queries.Measure(
                    "import-dependencies",
                    fun () ->
                        snapshot.Dependencies
                        |> List.fold
                            (fun state (_, dependency) ->
                                state
                                |> Result.bind (fun () -> compileDependency dependency |> Result.map ignore))
                            (Ok())
                )
                |> Result.bind (fun () ->
                    queries.Measure("import-load-closure", fun () -> loadDependencyClosure snapshot.Dependencies))
                |> Result.bind (fun dependencies ->
                    authorities
                    |> Result.bind (fun authorities ->
                        queries.Measure(
                            "import-selection",
                            fun () ->
                                sourceFreeImports
                                    work
                                    authorities
                                    snapshot
                                    (queries.Measure("import-parse", fun () -> Parser.parsePackage snapshot.Sources))
                                    dependencies
                        )
                        |> Result.bind (fun imports ->
                            prepareConsumerImports
                                work.Workers
                                (LibraryCompilationMemo.importReuse libraries)
                                request.Cancellation
                                queries
                                snapshot.Target
                                (FfiBindgen.authoritiesFor authorities snapshot)
                                imports
                            |> Result.map (fun prepared -> authorities, prepared)
                            |> Result.mapError sourceFreeFailure)))
            finally
                try
                    Directory.Delete(staging, true)
                with _ ->
                    ())

    /// Constructs the sole session route over an already loaded immutable workspace.
    /// Import preparation stays lazy, including for packages without dependencies, so
    /// resolving/locking a graph does not bind it or disturb physical-build error precedence.
    let sessionFromSnapshot libraries (request: BuildRequest) (queries: QueryExecutor) snapshot =
        let limits = queries.Limits

        BuildRequest.jobs request
        |> Result.mapError InfrastructureFailure
        |> Result.map (fun jobs ->
            CompilerSession(snapshot, queries, request, jobs, consumerImports libraries request limits))

    let private sessionFromLoaded request limits measure loaded =
        loaded
        |> Result.bind (fun (snapshot, linker) ->
            sessionFromSnapshot
                LibraryCompilationMemo.shared
                request
                (QueryExecutor(limits, measure = measure))
                snapshot
            |> Result.map (fun session -> session, linker))

    let createSessionWithLoaderProfileMeasuredAtLinker request limits manifestPath loaderProfile measure linker =
        loadWorkspaceAtLinker request limits manifestPath loaderProfile linker
        |> sessionFromLoaded request limits measure
        |> Result.map fst

    let createSessionWithLoaderProfileMeasured request limits manifestPath loaderProfile measure =
        loadWorkspace request limits manifestPath loaderProfile
        |> sessionFromLoaded request limits measure

    let createSessionWithPolicyMeasured request limits manifestPath measure =
        createSessionWithLoaderProfileMeasured request limits manifestPath "release" measure

    let createSessionWithLoaderProfile request limits manifestPath loaderProfile =
        createSessionWithLoaderProfileMeasured request limits manifestPath loaderProfile false

    let createSessionWithPolicy request limits manifestPath =
        createSessionWithPolicyMeasured request limits manifestPath false

    /// The session of `request` over `manifestPath` with default limits.
    let createSessionFor request manifestPath =
        createSessionWithPolicy request QueryLimits.defaults manifestPath

    /// An in-process session (BuildRequest.ofProcess) with default limits.
    let createSession manifestPath =
        createSessionFor (BuildRequest.ofProcess ()) manifestPath
