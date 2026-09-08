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

[<RequireQualifiedAccess>]
module Service =
    type private CompilationWork =
        { Cancellation: System.Threading.CancellationToken
          Queries: QueryExecutor
          BoundAggregateWork: bool }

    let private compilationWork cancellation limits =
        { Cancellation = cancellation
          Queries = QueryExecutor(limits)
          BoundAggregateWork = false }

    let private checkMirWork work () =
        if work.BoundAggregateWork then
            work.Queries.CheckWork(work.Cancellation, "mir-work", work.Queries.Limits.MaxMirWork)
        else
            work.Cancellation.ThrowIfCancellationRequested()

    let private localProjectionSigner, private localProjectionTrust =
        ProjectionAuthority.createEphemeral ()

    let private projectionCohort = ProjectionCohort.current

    let private sourceFreeFailure =
        function
        | ConsumerDiagnostics diagnostics -> UserDiagnostics diagnostics
        | ConsumerCancelled -> CompilationCancelled
        | ConsumerCapacity capacity -> CompilationCapacity capacity
        | problem -> InfrastructureFailure $"{problem}"

    let private consumerFailure =
        function
        | UserDiagnostics diagnostics -> ConsumerDiagnostics diagnostics
        | InfrastructureFailure message -> ConsumerVerification message
        | CompilationCancelled -> ConsumerCancelled
        | CompilationCapacity capacity -> ConsumerCapacity capacity

    let private nestedIdentityKey owner category name =
        StableKey.create $"{StableKey.value owner}/{category}/{name}" |> Result.toOption

    let private closeStableKeys (roots: seq<StableKey>) (children: StableKey -> seq<StableKey>) =
        let closed = HashSet<StableKey>(roots)
        let pending = Queue<StableKey>(closed)
        let mutable work = 0
        let mutable exceeded = false

        while pending.Count > 0 && not exceeded do
            work <- work + 1

            if work > 1048576 then
                exceeded <- true
            else
                for child in children (pending.Dequeue()) do
                    work <- work + 1

                    if work > 1048576 then
                        exceeded <- true
                    elif closed.Add child then
                        pending.Enqueue child

        closed, exceeded

    let private productIdentityKeys owner (type': TypeDeclarationContract) =
        [ for field in type'.Fields do
              yield! nestedIdentityKey owner "field" field.Name |> Option.toList

          for case' in type'.Cases do
              match nestedIdentityKey owner "case" case'.Name with
              | None -> ()
              | Some caseKey ->
                  yield caseKey

                  for field in case'.Fields do
                      yield! nestedIdentityKey caseKey "field" field.Name |> Option.toList ]

    let private declarationIdentityKeys (declaration: DeclarationContract) =
        declaration.DeclarationKey
        :: (match declaration.Shape with
            | ConstantDeclaration _ -> []
            | TypeDeclaration type' ->
                (type'.GenericParameters |> List.map snd)
                @ productIdentityKeys declaration.DeclarationKey type'
            | TypeAliasDeclaration alias -> alias.GenericParameters |> List.map snd
            | FunctionDeclaration function' -> function'.GenericParameters |> List.map snd
            | InterfaceDeclaration interface' ->
                interface'.SelfTypeKey
                :: ((interface'.GenericParameters |> List.map snd)
                    @ (interface'.AssociatedTypes |> List.map (fun (_, key, _) -> key))
                    @ (interface'.AssociatedConstructors |> List.map (fun (_, key, _, _) -> key))
                    @ (interface'.Methods
                       |> List.collect (fun method' -> method'.MemberKey :: (method'.GenericParameters |> List.map snd)))))

    let private conformanceIdentityKeys (conformance: ConformanceContract) =
        conformance.ConformanceKey :: conformance.GenericParameters

    type private SourceFreeIdentityClaim =
        | BuiltinIdentity
        | DeclarationIdentity of DeclarationContract
        | TypeApplicationIdentity of TypeApplicationContract
        | FixedArrayIdentity of FixedArrayContract
        | ConformanceIdentity of ConformanceContract
        | GenericDefinitionIdentity of GenericDefinition
        | GenericApplicationIdentity of GenericFunctionApplication
        | InterfaceMethodIdentity of StableKey * InterfaceMethodContract
        | SymbolicTypeIdentity of StableKey
        | ProductMemberIdentity of StableKey
        | GenerativeDomainIdentity of StableKey

    let private productIdentityClaims owner (type': TypeDeclarationContract) =
        [ for field in type'.Fields do
              match nestedIdentityKey owner "field" field.Name with
              | Some key -> yield key, ProductMemberIdentity owner
              | None -> ()

          for case' in type'.Cases do
              match nestedIdentityKey owner "case" case'.Name with
              | None -> ()
              | Some caseKey ->
                  yield caseKey, ProductMemberIdentity owner

                  for field in case'.Fields do
                      match nestedIdentityKey caseKey "field" field.Name with
                      | Some key -> yield key, ProductMemberIdentity caseKey
                      | None -> () ]

    let private symbolicIdentityOwner fallback key =
        let value = StableKey.value key

        [ "/parameter/"; "/associated/"; "/generic/" ]
        |> List.tryPick (fun marker ->
            let index = value.LastIndexOf(marker, StringComparison.Ordinal)

            if index > 0 then
                StableKey.create (value.Substring(0, index)) |> Result.toOption
            else
                None)
        |> Option.orElseWith (fun () ->
            if value.EndsWith("/Self", StringComparison.Ordinal) then
                StableKey.create (value.Substring(0, value.Length - 5)) |> Result.toOption
            else
                None)
        |> Option.defaultValue fallback

    let private declarationIdentityClaims (declaration: DeclarationContract) =
        let symbolic owner keys =
            keys
            |> List.map (fun key -> key, SymbolicTypeIdentity(symbolicIdentityOwner owner key))

        [ yield declaration.DeclarationKey, DeclarationIdentity declaration

          match declaration.Shape with
          | ConstantDeclaration _ -> ()
          | TypeDeclaration type' ->
              yield! type'.GenericParameters |> List.map snd |> symbolic declaration.DeclarationKey
              yield! productIdentityClaims declaration.DeclarationKey type'
          | TypeAliasDeclaration alias ->
              yield! alias.GenericParameters |> List.map snd |> symbolic declaration.DeclarationKey
          | FunctionDeclaration function' ->
              yield!
                  function'.GenericParameters
                  |> List.map snd
                  |> symbolic declaration.DeclarationKey
          | InterfaceDeclaration interface' ->
              yield!
                  interface'.SelfTypeKey
                  :: ((interface'.GenericParameters |> List.map snd)
                      @ (interface'.AssociatedTypes |> List.map (fun (_, key, _) -> key))
                      @ (interface'.AssociatedConstructors |> List.map (fun (_, key, _, _) -> key)))
                  |> symbolic declaration.DeclarationKey

              for method' in interface'.Methods do
                  yield method'.MemberKey, InterfaceMethodIdentity(declaration.DeclarationKey, method')
                  yield! method'.GenericParameters |> List.map snd |> symbolic method'.MemberKey ]

    let private typeApplicationIdentityClaims
        (contracts: DeclarationContract list)
        (application: TypeApplicationContract)
        =
        [ yield application.TypeKey, TypeApplicationIdentity application

          match
              contracts
              |> List.tryFind (fun declaration -> declaration.DeclarationKey = application.TemplateKey)
          with
          | Some { Shape = TypeDeclaration type' } -> yield! productIdentityClaims application.TypeKey type'
          | _ -> () ]

    let private sourceFreeIdentityAdmission
        (contracts: DeclarationContract list)
        (typeApplications: TypeApplicationContract list)
        (fixedArrays: FixedArrayContract list)
        (conformances: ConformanceContract list)
        (relations: RelationSummary list)
        (generics: GenericCapsule list)
        (applications: GenericFunctionApplication list)
        =
        let definitions = generics |> List.collect _.Definitions |> List.distinct
        let domains = applications |> List.choose _.GenerativeDomain

        let builtinKeys =
            BuiltinTypeIdentity.all
            |> List.choose (fun (identity, _) ->
                BuiltinTypeIdentity.stableKey identity |> StableKey.create |> Result.toOption)

        let descriptors =
            relations
            |> List.map (fun relation -> relation.Hash, relation.Descriptor)
            |> Map.ofList

        let definitionMap =
            definitions
            |> List.map (fun definition -> definition.DefinitionKey, definition)
            |> Map.ofList

        let conformanceProblem =
            conformances
            |> List.tryPick (fun conformance ->
                Projection.verifyConformanceSemantics
                    (fun hash -> Map.tryFind hash descriptors)
                    contracts
                    typeApplications
                    fixedArrays
                    definitionMap
                    applications
                    conformances
                    conformance
                |> function
                    | Ok() -> None
                    | Error problem -> Some problem)

        let claims =
            [ for key in builtinKeys do
                  yield key, BuiltinIdentity

              for declaration in contracts do
                  yield! declarationIdentityClaims declaration

              for application in typeApplications do
                  yield! typeApplicationIdentityClaims contracts application

              for array in fixedArrays do
                  yield array.TypeKey, FixedArrayIdentity array

              for conformance in conformances do
                  yield conformance.ConformanceKey, ConformanceIdentity conformance

                  for parameter in conformance.GenericParameters do
                      yield parameter, SymbolicTypeIdentity(symbolicIdentityOwner conformance.ConformanceKey parameter)

              for definition in definitions do
                  yield definition.DefinitionKey, GenericDefinitionIdentity definition

                  for parameter in definition.GenericParameters do
                      yield parameter, SymbolicTypeIdentity(symbolicIdentityOwner definition.DefinitionKey parameter)

              for application in applications do
                  yield application.ApplicationKey, GenericApplicationIdentity application

                  match application.GenerativeDomain with
                  | Some domain -> yield domain, GenerativeDomainIdentity application.ApplicationKey
                  | None -> () ]

        let validDefinitionAlias (declaration: DeclarationContract) (definition: GenericDefinition) =
            generics
            |> List.exists (fun capsule ->
                capsule.Definitions |> List.contains definition
                && Projection.genericDefinitionMatchesDeclaration
                    capsule.Hash
                    capsule.DefinitionKey
                    definition
                    declaration)

        let validMethodAlias boundKey (interfaceKey: StableKey) (method': InterfaceMethodContract) =
            conformances
            |> List.exists (fun conformance ->
                conformance.InterfaceKey = interfaceKey
                && conformance.MemberBindings |> List.contains (method'.MemberKey, boundKey))

        let validClaims ((_, values): StableKey * SourceFreeIdentityClaim list) =
            match values |> List.distinct with
            | [ _ ] -> true
            | values ->
                let declarations =
                    values
                    |> List.choose (function
                        | DeclarationIdentity declaration -> Some declaration
                        | _ -> None)

                let definitions =
                    values
                    |> List.choose (function
                        | GenericDefinitionIdentity definition -> Some definition
                        | _ -> None)

                let methods =
                    values
                    |> List.choose (function
                        | InterfaceMethodIdentity(interfaceKey, method') -> Some(interfaceKey, method')
                        | _ -> None)

                match declarations, definitions, methods with
                | [ declaration ], [ definition ], [] when values.Length = 2 ->
                    validDefinitionAlias declaration definition
                | [ declaration ], [], [ interfaceKey, method' ] when values.Length = 2 ->
                    validMethodAlias declaration.DeclarationKey interfaceKey method'
                | [], [ definition ], [ interfaceKey, method' ] when values.Length = 2 ->
                    validMethodAlias definition.DefinitionKey interfaceKey method'
                | [ declaration ], [ definition ], [ interfaceKey, method' ] when values.Length = 3 ->
                    validDefinitionAlias declaration definition
                    && validMethodAlias declaration.DeclarationKey interfaceKey method'
                | _ -> false

        let invalidClaim =
            claims
            |> List.groupBy (fun (key, _) -> key)
            |> List.map (fun (key, entries) -> key, entries |> List.map snd)
            |> List.tryFind (validClaims >> not)

        if not (ScopedRuntimeDomain.areFresh domains) then
            Error(VerificationFailed "BKI229 source-free dependencies reuse a generative domain")
        else
            match conformanceProblem with
            | Some problem -> Error problem
            | None when invalidClaim.IsSome ->
                Error(VerificationFailed "BKI217 source-free dependency semantic identities disagree")
            | None -> Ok()

    let combineSourceFreeCompilations (compilations: SourceFreeCompilation list) =
        let canonical key values =
            values
            |> List.groupBy key
            |> List.map (fun (_, copies) ->
                if copies |> List.forall ((=) copies.Head) then
                    Ok copies.Head
                else
                    Error(VerificationFailed "BKI217 dependencies disagree on a shared semantic identity"))
            |> List.fold
                (fun state value ->
                    state
                    |> Result.bind (fun accumulated -> value |> Result.map (fun item -> item :: accumulated)))
                (Ok [])
            |> Result.map (List.sortBy key)

        canonical (fun (value: DeclarationContract) -> value.DeclarationKey) (compilations |> List.collect _.Contracts)
        |> Result.bind (fun contracts ->
            canonical
                (fun (value: TypeApplicationContract) -> value.TypeKey)
                (compilations |> List.collect _.TypeApplications)
            |> Result.bind (fun typeApplications ->
                canonical
                    (fun (value: FixedArrayContract) -> value.TypeKey)
                    (compilations |> List.collect _.FixedArrays)
                |> Result.bind (fun fixedArrays ->
                    canonical
                        (fun (value: ConformanceContract) -> value.ConformanceKey)
                        (compilations |> List.collect _.Conformances)
                    |> Result.bind (fun conformances ->
                        canonical
                            (fun (value: RelationSummary) -> value.Hash)
                            (compilations |> List.collect _.Relations)
                        |> Result.bind (fun relations ->
                            canonical
                                (fun (value: GenericCapsule) -> value.Hash)
                                (compilations |> List.collect _.Generics)
                            |> Result.bind (fun generics ->
                                canonical (fun (value: GenericCapsule) -> value.DefinitionKey) generics
                                |> Result.bind (fun _ ->
                                    canonical
                                        (fun (value: GenericDefinition) -> value.DefinitionKey)
                                        (generics |> List.collect _.Definitions)
                                    |> Result.bind (fun _ ->
                                        canonical
                                            (fun (value: GenericFunctionApplication) -> value.ApplicationKey)
                                            (generics |> List.collect _.Applications)
                                        |> Result.bind (fun applications ->
                                            canonical
                                                (fun (value: GenericFunctionApplication) ->
                                                    value.TemplateKey, value.ArgumentKeys)
                                                applications
                                            |> Result.bind (fun _ ->
                                                canonical
                                                    (fun (value: DeclarationContract) -> value.DeclarationKey)
                                                    (contracts
                                                     @ (generics |> List.collect _.PrivateDeclarations))
                                                |> Result.bind (fun allContracts ->
                                                    canonical
                                                        (fun (value: TypeApplicationContract) ->
                                                            value.TypeKey)
                                                        (typeApplications
                                                         @ (generics
                                                            |> List.collect _.PrivateTypeApplications))
                                                    |> Result.bind (fun allTypeApplications ->
                                                        canonical
                                                            (fun (value: TypeApplicationContract) ->
                                                                value.TemplateKey,
                                                                value.ArgumentKeys,
                                                                value.HoleIndexes)
                                                            allTypeApplications
                                                        |> Result.bind (fun _ ->
                                                            canonical
                                                                (fun (value: FixedArrayContract) ->
                                                                    value.TypeKey)
                                                                (fixedArrays
                                                                 @ (generics
                                                                    |> List.collect _.PrivateFixedArrays))
                                                            |> Result.bind (fun allFixedArrays ->
                                                                canonical
                                                                    (fun (value: FixedArrayContract) ->
                                                                        value.ElementTypeKey,
                                                                        value.Length)
                                                                    allFixedArrays
                                                                |> Result.bind (fun _ ->
                                                                    canonical
                                                                        (fun (value: ConformanceContract) ->
                                                                            value.ConformanceKey)
                                                                        (conformances
                                                                         @ (generics
                                                                            |> List.collect
                                                                                _.PrivateConformances))
                                                                    |> Result.bind
                                                                        (fun allConformances ->
                                                                            (sourceFreeIdentityAdmission
                                                                                allContracts
                                                                                allTypeApplications
                                                                                allFixedArrays
                                                                                allConformances
                                                                                relations
                                                                                generics
                                                                                applications)
                                                                            |> Result.map (fun () ->
                                                                                { Contracts = contracts
                                                                                  TypeApplications =
                                                                                    typeApplications
                                                                                  FixedArrays =
                                                                                    fixedArrays
                                                                                  Conformances =
                                                                                    conformances
                                                                                  Relations = relations
                                                                                  Generics = generics
                                                                                  PublicContract =
                                                                                    compilations
                                                                                    |> List.map (
                                                                                        _.PublicContract
                                                                                        >> ContentHash.value
                                                                                    )
                                                                                    |> List.distinct
                                                                                    |> List.sort
                                                                                    |> String.concat
                                                                                        "|"
                                                                                    |> ContentHash.ofString })))))))))))))))))

    let private projectDiagnostic category (problem: ProjectError) : Diagnostic =
        { Id = problem.Id
          Category = category
          Stage = "project"
          FileId = None
          Range = None
          Message = problem.Message
          Related = []
          Notes = [] }

    let private projectFailure (problems: ProjectError list) =
        let capacity =
            problems
            |> List.tryPick (fun problem ->
                match problem.Kind with
                | ProjectErrorKind.Capacity value -> Some value
                | _ -> None)

        if
            problems
            |> List.exists (fun problem -> problem.Kind = ProjectErrorKind.Cancelled)
        then
            CompilationCancelled
        elif capacity.IsSome then
            CompilationCapacity capacity.Value
        elif
            problems
            |> List.exists (fun problem -> problem.Kind = ProjectErrorKind.Infrastructure)
        then
            problems
            |> List.map (fun problem -> $"{problem.Id} {problem.Message}")
            |> String.concat Environment.NewLine
            |> InfrastructureFailure
        else
            problems
            |> List.map (fun problem ->
                let category =
                    match problem.Kind with
                    | ProjectErrorKind.Unsupported -> Unsupported
                    | ProjectErrorKind.Manifest
                    | ProjectErrorKind.Input -> Project
                    | ProjectErrorKind.Infrastructure
                    | ProjectErrorKind.Cancelled
                    | ProjectErrorKind.Capacity _ -> Infrastructure

                projectDiagnostic category problem)
            |> UserDiagnostics

    let private findLinker () =
        let windows = OperatingSystem.IsWindows()

        let start =
            ProcessStartInfo((if windows then "where.exe" else "which"), (if windows then "lld-link.exe" else "clang"))

        start.RedirectStandardOutput <- true
        start.RedirectStandardError <- true
        start.UseShellExecute <- false
        use childProcess = Process.Start start
        let output = childProcess.StandardOutput.ReadToEnd()
        childProcess.WaitForExit()

        if childProcess.ExitCode = 0 then
            output.Split([| '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
            |> Array.tryHead
        else
            None

    let private toolchainIdentity linker =
        let linkerHash =
            File.ReadAllBytes linker |> ContentHash.ofBytes |> ContentHash.value

        $"dotnet-10.0.303|llvm-20.1.2|linker:{linkerHash}"

    let grantResolvedAuthorityForTarget target manifestPath packages =
        Target.resolve target
        |> Result.mapError (fun problem -> projectFailure [ problem ])
        |> Result.bind (fun target ->
            match findLinker () with
            | None -> Error(InfrastructureFailure "TOOL001 native linker was not found")
            | Some linker ->
                Loader.load manifestPath target "release" (toolchainIdentity linker)
                |> Result.mapError projectFailure
                |> Result.bind (
                    FfiBindgen.grantResolvedAuthority (Set.ofList packages)
                    >> Result.mapError InfrastructureFailure
                ))

    let grantResolvedAuthority manifestPath packages =
        Target.admittedHost ()
        |> Result.mapError (fun problem -> InfrastructureFailure problem.Message)
        |> Result.bind (fun target -> grantResolvedAuthorityForTarget target.Triple manifestPath packages)

    let projectPackageInterface package cohort builtins (boundModule: BoundModule) targets tooling native =
        Hir.lower { Module = boundModule; Main = None }
        |> Hir.verifyLibrary builtins
        |> Result.mapError VerificationFailed
        |> Result.bind (fun verified ->
            Projection.projectModule package cohort builtins boundModule verified targets tooling native)

    let emitPackageInterface trustKey path package cohort builtins boundModule targets tooling native =
        projectPackageInterface package cohort builtins boundModule targets tooling native
        |> Result.bind (fun input -> Projection.emit trustKey path input)

    let private ffiNativeCompanionWithContracts package (boundModule: BoundModule) contracts =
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

    let private ffiNativeCompanion package boundModule =
        ffiNativeCompanionWithContracts package boundModule []

    let private rehydrateSourceFreeDependency initialContext cohort bundle =
        let mutable context = initialContext

        let locals =
            Projection.declarations bundle
            |> List.collect (fun declaration ->
                let local, next =
                    match declaration.Shape with
                    | FunctionDeclaration _ ->
                        let value, next = SemanticContext.addFunction context
                        let body, next = SemanticContext.addBody next
                        RehydratedFunction(value, body), next
                    | InterfaceDeclaration _ ->
                        let value, next = SemanticContext.addInterface context
                        RehydratedInterface value, next
                    | TypeDeclaration _ ->
                        let value, next = SemanticContext.addType context
                        RehydratedType value, next
                    | TypeAliasDeclaration _ -> RehydratedAlias, context
                    | ConstantDeclaration _ -> RehydratedConstant, context

                context <- next

                let nested =
                    match declaration.Shape with
                    | InterfaceDeclaration interface' ->
                        interface'.Methods
                        |> List.map (fun method' ->
                            let functionId, next = SemanticContext.addFunction context
                            let bodyId, next = SemanticContext.addBody next
                            context <- next
                            method'.MemberKey, RehydratedFunction(functionId, bodyId))
                    | _ -> []

                (declaration.DeclarationKey, local) :: nested)
            |> Map.ofList

        { Bundle = bundle
          Cohort = cohort
          Context = context
          LocalDeclarations = locals
          AuthenticatedTypeKeys = Set.empty }

    let private loadSourceFreeDependencyWithContext trustKey package cohort bundlePath context =
        Projection.openBundle bundlePath
        |> Result.bind (Projection.authenticate trustKey package cohort)
        |> Result.bind Projection.verify
        |> Result.map (rehydrateSourceFreeDependency context cohort)

    let loadSourceFreeDependency trustKey package cohort bundlePath =
        loadSourceFreeDependencyWithContext trustKey package cohort bundlePath (SemanticContext.create ())

    let private loadLibraryDependency work trustKey package cohort bundlePath context =
        work.Cancellation.ThrowIfCancellationRequested()

        let size =
            try
                Some(FileInfo(bundlePath).Length)
            with
            | :? IOException
            | :? UnauthorizedAccessException -> None

        // Projection owns missing/unreadable artifact failures even when metadata cannot be charged.
        (match size with
         | Some bytes when work.BoundAggregateWork ->
             work.Queries.ChargeWork("imported-bytes", work.Queries.Limits.MaxImportedBytes, bytes)
             |> CompilerFailure.ofQueryResult
         | _ -> Ok())
        |> Result.bind (fun () ->
            loadSourceFreeDependencyWithContext trustKey package cohort bundlePath context
            |> Result.mapError (sprintf "%A" >> InfrastructureFailure))

    let compileSourceFree requiredDeclarations dependency =
        let declarations = Projection.declarations dependency.Bundle

        let applicationsByKey =
            Projection.typeApplications dependency.Bundle
            |> List.map (fun application -> application.TypeKey, application)
            |> Map.ofList

        let applicationsByTemplate =
            applicationsByKey
            |> Map.values
            |> Seq.groupBy _.TemplateKey
            |> Seq.map (fun (template, applications) -> template, applications |> Seq.map _.TypeKey |> Seq.toList)
            |> Map.ofSeq

        let membersByOwner =
            declarations
            |> List.choose (fun candidate ->
                match candidate.Shape with
                | FunctionDeclaration _
                | ConstantDeclaration _ ->
                    let key = StableKey.value candidate.DeclarationKey
                    let suffix = String.Concat("/member/", candidate.Name)

                    if key.EndsWith(suffix, StringComparison.Ordinal) then
                        Some(key.Substring(0, key.Length - suffix.Length), candidate.DeclarationKey)
                    else
                        None
                | _ -> None)
            |> List.groupBy fst
            |> List.map (fun (owner, members) -> owner, members |> List.map snd)
            |> Map.ofList

        let cleanupByOwner =
            declarations
            |> List.choose (fun contract ->
                match contract.Shape with
                | FunctionDeclaration function' when function'.IsCleanup ->
                    function'.Parameters
                    |> List.tryHead
                    |> Option.map (fun parameter ->
                        let owner =
                            Map.tryFind parameter.TypeKey applicationsByKey
                            |> Option.map _.TemplateKey
                            |> Option.defaultValue parameter.TypeKey

                        owner, contract.DeclarationKey)
                | _ -> None)
            |> List.groupBy fst
            |> List.map (fun (owner, values) -> owner, values |> List.map snd)
            |> Map.ofList

        let require key =
            match Map.tryFind key dependency.LocalDeclarations, Projection.findDeclaration key dependency.Bundle with
            | Some _, Some declaration -> Ok declaration
            | _ -> Error(MissingSection $"declaration/{StableKey.value key}")

        let requireAll keys =
            keys
            |> List.map require
            |> List.fold
                (fun state value ->
                    state
                    |> Result.bind (fun accumulated -> value |> Result.map (fun contract -> contract :: accumulated)))
                (Ok [])
            |> Result.map List.rev

        let requireClosed preferred keys =
            preferred @ (Set.difference keys (Set.ofList preferred) |> Set.toList)
            |> List.distinct
            |> requireAll

        let fixedArraysByKey =
            Projection.fixedArrays dependency.Bundle
            |> List.map (fun array -> array.TypeKey, array)
            |> Map.ofList

        let mutable sourceFreeLoadWork = 0L

        let chargeSourceFreeLoad amount =
            sourceFreeLoadWork <- sourceFreeLoadWork + int64 amount

            if sourceFreeLoadWork > 1048576L then
                invalidOp "BND001 source-free dependency closure exceeds the admitted work budget"

        let declarationKeyCache =
            Collections.Generic.Dictionary<StableKey, StableKey list>()

        let declarationKeys key =
            let pending = Collections.Generic.Stack<StableKey * bool>()
            let active = Collections.Generic.HashSet<StableKey>()
            pending.Push(key, false)

            while pending.Count > 0 do
                let current, expanded = pending.Pop()
                chargeSourceFreeLoad 1

                if declarationKeyCache.ContainsKey current then
                    ()
                elif expanded then
                    active.Remove current |> ignore

                    let declarations =
                        if dependency.LocalDeclarations.ContainsKey current then
                            [ current ]
                        else
                            match Map.tryFind current applicationsByKey, Map.tryFind current fixedArraysByKey with
                            | None, Some array -> declarationKeyCache[array.ElementTypeKey]
                            | Some application, _ ->
                                application.TemplateKey :: application.ArgumentKeys
                                |> List.collect (fun child -> declarationKeyCache[child])
                                |> List.distinct
                            | None, None -> []

                    chargeSourceFreeLoad declarations.Length
                    declarationKeyCache[current] <- declarations
                elif active.Add current then
                    pending.Push(current, true)

                    let children =
                        if dependency.LocalDeclarations.ContainsKey current then
                            []
                        else
                            match Map.tryFind current applicationsByKey, Map.tryFind current fixedArraysByKey with
                            | None, Some array -> [ array.ElementTypeKey ]
                            | Some application, _ -> application.TemplateKey :: application.ArgumentKeys
                            | None, None -> []

                    for child in List.rev children do
                        if not (declarationKeyCache.ContainsKey child) then
                            pending.Push(child, false)
                else
                    invalidOp "BND001 cyclic source-free dependency type closure"

            declarationKeyCache[key]

        let closeInterfaces (seen: Set<StableKey>) (keys: StableKey list) =
            let seen = Collections.Generic.HashSet<StableKey>(seen)
            let pending = Collections.Generic.Queue<StableKey>(keys)
            let mutable failure = None

            while pending.Count > 0 && failure.IsNone do
                let key = pending.Dequeue()
                chargeSourceFreeLoad 1

                if seen.Add key then
                    match require key with
                    | Error error -> failure <- Some error
                    | Ok contract ->
                        let prerequisites =
                            match contract.Shape with
                            | ConstantDeclaration(typeKey, _) -> [ typeKey ]
                            | TypeDeclaration type' ->
                                let memberOwners =
                                    contract.DeclarationKey
                                    :: (Map.tryFind contract.DeclarationKey applicationsByTemplate
                                        |> Option.defaultValue [])

                                (match type'.Kind with
                                 | OpaqueContract representation -> [ representation ]
                                 | _ -> [])
                                @ (type'.Fields |> List.map _.TypeKey)
                                @ (type'.Cases |> List.collect _.Fields |> List.map _.TypeKey)
                                @ (Map.tryFind contract.DeclarationKey cleanupByOwner |> Option.defaultValue [])
                                @ (memberOwners
                                   |> List.collect (
                                       StableKey.value
                                       >> fun owner -> Map.tryFind owner membersByOwner |> Option.defaultValue []
                                   ))
                            | TypeAliasDeclaration alias -> declarationKeys alias.TargetTypeKey
                            | FunctionDeclaration function' ->
                                function'.ResultType :: (function'.FailureType |> Option.toList)
                                @ (function'.Parameters |> List.map _.TypeKey)
                                @ (function'.TakeFailureDispositions
                                   |> List.collect (fun (_, dispositions) ->
                                       dispositions
                                       |> List.choose (function
                                           | TransferredContract key
                                           | DischargedContract key
                                           | EnvironmentDischargedContract key
                                           | CommittedContract key
                                           | InvokedContract key -> Some key
                                           | ReturnedContract -> None)))
                                @ (function'.Constraints
                                   |> List.collect (fun constraint' ->
                                       constraint'.InterfaceKey :: constraint'.ArgumentTypeKeys))
                            | InterfaceDeclaration interface' ->
                                (interface'.Constraints
                                 |> List.collect (fun constraint' ->
                                     constraint'.InterfaceKey :: constraint'.ArgumentTypeKeys))
                                @ (interface'.AssociatedTypes
                                   |> List.collect (fun (_, key, value) -> key :: Option.toList value))
                                @ (interface'.Methods
                                   |> List.collect (fun method' ->
                                       method'.ResultType :: (method'.FailureType |> Option.toList)
                                       @ (method'.Parameters |> List.map _.TypeKey)
                                       @ (method'.TakeFailureDispositions
                                          |> List.collect (fun (_, dispositions) ->
                                              dispositions
                                              |> List.choose (function
                                                  | TransferredContract key
                                                  | DischargedContract key
                                                  | EnvironmentDischargedContract key
                                                  | CommittedContract key
                                                  | InvokedContract key -> Some key
                                                  | ReturnedContract -> None)))))

                        prerequisites
                        |> List.collect declarationKeys
                        |> List.distinct
                        |> List.iter pending.Enqueue

            match failure with
            | Some error -> Error error
            | None -> Ok(seen |> Set.ofSeq)

        closeInterfaces Set.empty requiredDeclarations
        |> Result.bind (requireClosed requiredDeclarations)
        |> Result.bind (fun contracts ->
            let required = contracts |> List.map _.DeclarationKey |> Set.ofList

            let conformances =
                Projection.conformances dependency.Bundle
                |> List.filter (fun conformance ->
                    (declarationKeys conformance.TargetTypeKey |> List.exists required.Contains)
                    || required.Contains conformance.InterfaceKey
                    || conformance.MemberBindings
                       |> List.exists (fun (contract, bound) -> required.Contains contract || required.Contains bound))

            conformances
            |> List.collect (fun conformance ->
                [ conformance.InterfaceKey ]
                @ (conformance.Constraints |> List.map _.InterfaceKey)
                @ (conformance.MemberBindings
                   |> List.map (fun (_, target) ->
                       declarations
                       |> List.tryFind (fun declaration ->
                           declaration.GenericCapsule.IsSome
                           && (StableKey.value target)
                               .StartsWith(
                                   StableKey.value declaration.DeclarationKey + "/application/",
                                   StringComparison.Ordinal
                               ))
                       |> Option.map _.DeclarationKey
                       |> Option.defaultValue target)))
            |> List.distinct
            |> closeInterfaces required
            |> Result.bind (Set.toList >> requireAll)
            |> Result.bind (fun conformanceContracts ->
                let contracts = contracts @ conformanceContracts |> List.distinctBy _.DeclarationKey

                let relationHashes =
                    (contracts |> List.collect _.Relations)
                    @ (conformances
                       |> List.collect (fun conformance ->
                           conformance.AssociatedItems
                           |> List.choose (function
                               | _, AssociatedRelationContract hash -> Some hash
                               | _ -> None)))

                relationHashes
                |> List.distinct
                |> List.map (fun hash -> Projection.loadRelation hash dependency.Bundle)
                |> List.fold
                    (fun state value ->
                        state
                        |> Result.bind (fun accumulated ->
                            value |> Result.map (fun relation -> relation :: accumulated)))
                    (Ok [])
                |> Result.bind (fun relations ->
                    let relations = List.rev relations

                    let descriptors =
                        relations |> List.map (fun value -> value.Hash, value.Descriptor) |> Map.ofList

                    let loadedGenerics =
                        lazy
                            (contracts
                             |> List.choose _.GenericCapsule
                             |> List.distinct
                             |> List.map (fun hash ->
                                 Projection.loadGeneric hash dependency.Cohort dependency.Bundle)
                             |> List.fold
                                 (fun state value ->
                                     state
                                     |> Result.bind (fun accumulated ->
                                         value |> Result.map (fun generic -> generic :: accumulated)))
                                 (Ok []))

                    let invalidConformance =
                        match loadedGenerics.Value with
                        | Error problem -> Some problem
                        | Ok generics ->
                            conformances
                            |> List.tryPick (fun conformance ->
                                Projection.verifyConformanceSemantics
                                    (fun hash -> Map.tryFind hash descriptors)
                                    contracts
                                    (Projection.typeApplications dependency.Bundle)
                                    (Projection.fixedArrays dependency.Bundle)
                                    (generics
                                     |> List.collect _.Definitions
                                     |> List.map (fun definition -> definition.DefinitionKey, definition)
                                     |> Map.ofList)
                                    (generics |> List.collect _.Applications |> List.distinct)
                                    conformances
                                    conformance
                                |> function
                                    | Ok() -> None
                                    | Error problem -> Some problem)

                    let invalidCallable =
                        contracts
                        |> List.choose (fun contract ->
                            match contract.Shape with
                            | FunctionDeclaration callable -> Some(contract, callable)
                            | _ -> None)
                        |> List.exists (fun (contract, callable) ->
                            let atoms =
                                contract.Relations
                                |> List.collect (fun hash ->
                                    Map.tryFind hash descriptors
                                    |> Option.map RelationDescriptor.relations
                                    |> Option.defaultValue [])

                            match RelationDescriptor.create atoms with
                            | Error _ -> true
                            | Ok descriptor ->
                                RelationDescriptor.validateSignature
                                    callable.HasReceiver
                                    (callable.Parameters |> List.map _.Mode)
                                    descriptor
                                |> List.isEmpty
                                |> not)

                    match invalidConformance with
                    | Some problem -> Error problem
                    | None when invalidCallable ->
                        Error(VerificationFailed "BKI223 imported callable relation/signature mismatch")
                    | None ->
                        loadedGenerics.Value
                        |> Result.bind (fun generics ->
                            let generics = List.rev generics
                            let privateContracts = generics |> List.collect _.PrivateDeclarations

                            let rec nodeKeys nodes =
                                nodes
                                |> List.collect (fun node -> node.NodeTypeKey :: node.Keys @ nodeKeys node.Children)

                            let genericPublicKeys =
                                generics
                                |> List.collect (fun capsule ->
                                    [ yield! capsule.PrivateClosure
                                      yield!
                                          capsule.Definitions
                                          |> List.collect (fun definition ->
                                              definition.GenericParameters
                                              @ (definition.Parameters |> List.map _.TypeKey)
                                              @ [ definition.ResultType ]
                                              @ (definition.FailureType |> Option.toList)
                                              @ (definition.Constraints
                                                 |> List.collect (fun constraint' ->
                                                     constraint'.SubjectTypeKey
                                                     :: constraint'.InterfaceKey
                                                     :: constraint'.ArgumentTypeKeys))
                                              @ (definition.Body |> nodeKeys)
                                              @ (definition.TakeFailureDispositions
                                                 |> List.collect (fun (_, dispositions) ->
                                                     dispositions
                                                     |> List.choose (function
                                                         | DischargedContract key
                                                         | EnvironmentDischargedContract key
                                                         | CommittedContract key -> Some key
                                                         | ReturnedContract
                                                         | TransferredContract _
                                                         | InvokedContract _ -> None))))
                                      for application in capsule.PrivateTypeApplications do
                                          yield application.TypeKey
                                          yield application.TemplateKey
                                          yield! application.ArgumentKeys
                                      for array in capsule.PrivateFixedArrays do
                                          yield array.TypeKey
                                          yield array.ElementTypeKey
                                      for conformance in capsule.PrivateConformances do
                                          yield conformance.ConformanceKey
                                          yield conformance.TargetTypeKey
                                          yield conformance.InterfaceKey
                                          yield! conformance.GenericParameters
                                          yield! conformance.InterfaceArguments

                                          yield!
                                              conformance.MemberBindings
                                              |> List.collect (fun (slot, bound) -> [ slot; bound ])

                                          yield!
                                              conformance.AssociatedItems
                                              |> List.choose (function
                                                  | _, AssociatedTypeContract key
                                                  | _, AssociatedConstructorContract(_, key) -> Some key
                                                  | _, AssociatedRelationContract _
                                                  | _, AssociatedConstContract _ -> None) ])
                                |> Set.ofList

                            let allTypeApplications =
                                Projection.typeApplications dependency.Bundle
                                @ (generics |> List.collect _.PrivateTypeApplications)

                            let allFixedArrays =
                                Projection.fixedArrays dependency.Bundle
                                @ (generics |> List.collect _.PrivateFixedArrays)

                            let availableDeclarations =
                                Projection.declarations dependency.Bundle @ privateContracts

                            let symbolicOwnerGroups =
                                availableDeclarations
                                |> List.collect (fun declaration ->
                                    declarationIdentityClaims declaration
                                    |> List.choose (function
                                        | key, SymbolicTypeIdentity owner -> Some(key, owner)
                                        | _ -> None))
                                |> List.groupBy fst

                            let conflictingSymbolicOwner =
                                symbolicOwnerGroups
                                |> List.tryPick (fun (key, claims) ->
                                    let owners = claims |> List.map snd |> List.distinct

                                    if owners.Length = 1 then None else Some(key, owners))

                            let symbolicOwners =
                                symbolicOwnerGroups
                                |> List.map (fun (key, claims) -> key, claims.Head |> snd)
                                |> Map.ofList

                            let canonical key values =
                                values
                                |> List.groupBy key
                                |> List.map (fun (_, copies) ->
                                    if copies |> List.forall ((=) copies.Head) then
                                        Ok copies.Head
                                    else
                                        Error(
                                            VerificationFailed
                                                "BKI217 generic capsules disagree on a shared semantic identity"
                                        ))
                                |> List.fold
                                    (fun state value ->
                                        state
                                        |> Result.bind (fun accumulated ->
                                            value |> Result.map (fun item -> item :: accumulated)))
                                    (Ok [])
                                |> Result.map List.rev

                            let canonicalApplications =
                                canonical
                                    (fun (value: GenericFunctionApplication) -> value.ApplicationKey)
                                    (generics |> List.collect _.Applications)

                            let aggregateOccupiedIdentities =
                                Set.unionMany
                                    [ (Projection.declarations dependency.Bundle @ privateContracts)
                                      |> List.collect declarationIdentityKeys
                                      |> Set.ofList
                                      allTypeApplications |> List.map _.TypeKey |> Set.ofList
                                      allFixedArrays |> List.map _.TypeKey |> Set.ofList
                                      (Projection.conformances dependency.Bundle
                                       @ (generics |> List.collect _.PrivateConformances))
                                      |> List.collect conformanceIdentityKeys
                                      |> Set.ofList
                                      generics
                                      |> List.collect (fun capsule ->
                                          (capsule.Definitions |> List.map _.DefinitionKey)
                                          @ (capsule.Definitions |> List.collect _.GenericParameters)
                                          @ (capsule.Applications |> List.map _.ApplicationKey))
                                      |> Set.ofList ]

                            let generativeAdmission =
                                match conflictingSymbolicOwner with
                                | Some(symbolicKey, owners) ->
                                    Error(
                                        VerificationFailed
                                            $"BKI217 declarations disagree on symbolic type ownership for '{StableKey.value symbolicKey}': {owners |> List.map StableKey.value}"
                                    )
                                | None ->
                                    canonicalApplications
                                    |> Result.bind (fun applications ->
                                        let domains = applications |> List.choose _.GenerativeDomain

                                        if not (ScopedRuntimeDomain.areFresh domains) then
                                            Error(
                                                VerificationFailed
                                                    "BKI229 source-free generic capsules reuse a generative domain"
                                            )
                                        elif
                                            not
                                                (Set.intersect (domains |> Set.ofList) aggregateOccupiedIdentities)
                                                    .IsEmpty
                                        then
                                            Error(
                                                VerificationFailed
                                                    "BKI217 source-free generative domain collides with a semantic identity"
                                            )
                                        else
                                            Ok())

                            let publicApplications =
                                allTypeApplications
                                |> List.map (fun value -> value.TypeKey, value)
                                |> Map.ofList

                            let publicArrays =
                                allFixedArrays |> List.map (fun value -> value.TypeKey, value) |> Map.ofList

                            let genericPublicTypeKeys, genericTypesExceeded =
                                closeStableKeys genericPublicKeys (fun key ->
                                    [ match Map.tryFind key publicApplications with
                                      | Some application ->
                                          yield application.TemplateKey
                                          yield! application.ArgumentKeys
                                      | None -> ()
                                      match Map.tryFind key publicArrays with
                                      | Some array -> yield array.ElementTypeKey
                                      | None -> ()
                                      yield! Map.tryFind key symbolicOwners |> Option.toList ])

                            let genericPublicContracts =
                                Projection.declarations dependency.Bundle
                                |> List.filter (fun contract ->
                                    genericPublicTypeKeys.Contains contract.DeclarationKey)

                            (if genericTypesExceeded then
                                 Error(
                                     VerificationFailed "BKI504 source-free type closure exceeds the graph budget"
                                 )
                             else
                                 generativeAdmission)
                            |> Result.bind (fun () ->
                                canonical
                                    (fun (value: GenericDefinition) -> value.DefinitionKey)
                                    (generics |> List.collect _.Definitions))
                            |> Result.bind (fun _ ->
                                canonical
                                    (fun (value: DeclarationContract) -> value.DeclarationKey)
                                    (contracts @ genericPublicContracts @ privateContracts))
                            |> Result.bind (fun contracts ->
                                let typeRoots = Collections.Generic.HashSet<StableKey>()
                                let addType key = typeRoots.Add key |> ignore

                                let availableDeclarationsByKey =
                                    availableDeclarations
                                    |> List.distinctBy _.DeclarationKey
                                    |> List.map (fun declaration -> declaration.DeclarationKey, declaration)
                                    |> Map.ofList

                                let selectedDeclarations =
                                    Collections.Generic.Dictionary<StableKey, DeclarationContract>()

                                contracts
                                |> List.iter (fun declaration ->
                                    selectedDeclarations[declaration.DeclarationKey] <- declaration)

                                let declarationReferences declaration =
                                    match declaration.Shape with
                                    | ConstantDeclaration(typeKey, _) -> [ typeKey ]
                                    | TypeDeclaration type' ->
                                        [ match type'.Kind with
                                          | OpaqueContract key -> yield key
                                          | CFunctionPointerContract(_, parameters, result) ->
                                              yield result
                                              yield! parameters
                                          | CallableTypeContract(_,
                                                                 _,
                                                                 _,
                                                                 _,
                                                                 _,
                                                                 _,
                                                                 _,
                                                                 _,
                                                                 _,
                                                                 parameters,
                                                                 result,
                                                                 failure,
                                                                 _,
                                                                 _) ->
                                              yield result
                                              yield! failure |> Option.toList
                                              yield! parameters
                                          | TupleContract elements -> yield! elements
                                          | _ -> ()
                                          yield! type'.GenericParameters |> List.map snd
                                          yield! type'.Fields |> List.map _.TypeKey
                                          yield! type'.Cases |> List.collect _.Fields |> List.map _.TypeKey ]
                                    | TypeAliasDeclaration alias ->
                                        alias.TargetTypeKey :: (alias.GenericParameters |> List.map snd)
                                    | FunctionDeclaration function' ->
                                        [ yield function'.ResultType
                                          yield! function'.FailureType |> Option.toList
                                          yield! function'.GenericParameters |> List.map snd
                                          yield! function'.Parameters |> List.map _.TypeKey
                                          yield!
                                              function'.Constraints
                                              |> List.collect (fun constraint' ->
                                                  constraint'.SubjectTypeKey
                                                  :: constraint'.InterfaceKey
                                                  :: constraint'.ArgumentTypeKeys)
                                          yield!
                                              function'.TakeFailureDispositions
                                              |> List.collect (fun (_, dispositions) ->
                                                  dispositions
                                                  |> List.choose (function
                                                      | ReturnedContract -> None
                                                      | TransferredContract key
                                                      | DischargedContract key
                                                      | EnvironmentDischargedContract key
                                                      | CommittedContract key
                                                      | InvokedContract key -> Some key)) ]
                                    | InterfaceDeclaration interface' ->
                                        [ yield interface'.SelfTypeKey
                                          yield! interface'.GenericParameters |> List.map snd
                                          yield!
                                              interface'.Constraints
                                              |> List.collect (fun constraint' ->
                                                  constraint'.SubjectTypeKey
                                                  :: constraint'.InterfaceKey
                                                  :: constraint'.ArgumentTypeKeys)
                                          yield!
                                              interface'.AssociatedTypes
                                              |> List.collect (fun (_, key, value) -> key :: Option.toList value)
                                          yield!
                                              interface'.Methods
                                              |> List.collect (fun method' ->
                                                  method'.MemberKey
                                                  :: method'.ResultType
                                                  :: ((method'.FailureType |> Option.toList)
                                                      @ (method'.GenericParameters |> List.map snd)
                                                      @ (method'.Parameters |> List.map _.TypeKey))) ]

                                let applicationsByType =
                                    allTypeApplications
                                    |> List.map (fun application -> application.TypeKey, application)
                                    |> Map.ofList

                                let fixedArraysByType =
                                    allFixedArrays |> List.map (fun array -> array.TypeKey, array) |> Map.ofList

                                let genericTypeKeys =
                                    (Projection.declarations dependency.Bundle @ contracts @ privateContracts)
                                    |> List.collect (fun contract ->
                                        match contract.Shape with
                                        | ConstantDeclaration _ -> []
                                        | TypeDeclaration type' -> type'.GenericParameters |> List.map snd
                                        | TypeAliasDeclaration alias -> alias.GenericParameters |> List.map snd
                                        | FunctionDeclaration function' ->
                                            function'.GenericParameters |> List.map snd
                                        | InterfaceDeclaration interface' ->
                                            interface'.SelfTypeKey
                                            :: ((interface'.GenericParameters |> List.map snd)
                                                @ (interface'.AssociatedTypes |> List.map (fun (_, key, _) -> key))
                                                @ (interface'.Methods
                                                   |> List.collect (fun method' ->
                                                       method'.GenericParameters |> List.map snd))))
                                    |> fun keys ->
                                        keys
                                        @ (generics
                                           |> List.collect (fun capsule ->
                                               capsule.Definitions |> List.collect _.GenericParameters))
                                    |> Set.ofList

                                let symbolicDependents = Dictionary<StableKey, ResizeArray<StableKey>>()

                                let addSymbolicDependent source dependent =
                                    match symbolicDependents.TryGetValue source with
                                    | true, values -> values.Add dependent
                                    | false, _ -> symbolicDependents[source] <- ResizeArray([ dependent ])

                                for application in allTypeApplications do
                                    application.ArgumentKeys
                                    |> List.distinct
                                    |> List.iter (fun argument ->
                                        addSymbolicDependent argument application.TypeKey)

                                for array in allFixedArrays do
                                    addSymbolicDependent array.ElementTypeKey array.TypeKey

                                let symbolicTypes, symbolicExceeded =
                                    closeStableKeys genericTypeKeys (fun key ->
                                        match symbolicDependents.TryGetValue key with
                                        | true, values -> values :> seq<_>
                                        | false, _ -> Seq.empty)

                                let mutable materializationExceeded = symbolicExceeded

                                let selectedApplication (application: TypeApplicationContract) =
                                    typeRoots.Contains application.TypeKey

                                genericPublicKeys |> Set.iter addType

                                for contract in contracts do
                                    addType contract.DeclarationKey

                                    match contract.Shape with
                                    | ConstantDeclaration(typeKey, _) -> addType typeKey
                                    | TypeDeclaration type' ->
                                        match type'.Kind with
                                        | OpaqueContract representation -> addType representation
                                        | _ -> ()

                                        type'.GenericParameters |> List.iter (snd >> addType)
                                        type'.Fields |> List.iter (_.TypeKey >> addType)
                                        type'.Cases |> List.collect _.Fields |> List.iter (_.TypeKey >> addType)
                                    | TypeAliasDeclaration alias ->
                                        alias.GenericParameters |> List.iter (snd >> addType)
                                        addType alias.TargetTypeKey
                                    | FunctionDeclaration function' ->
                                        function'.GenericParameters |> List.iter (snd >> addType)
                                        function'.Parameters |> List.iter (_.TypeKey >> addType)
                                        addType function'.ResultType
                                        function'.FailureType |> Option.iter addType
                                    | InterfaceDeclaration interface' ->
                                        addType interface'.SelfTypeKey
                                        interface'.GenericParameters |> List.iter (snd >> addType)

                                        interface'.AssociatedTypes
                                        |> List.iter (fun (_, key, value) ->
                                            addType key
                                            value |> Option.iter addType)

                                        interface'.Methods
                                        |> List.iter (fun method' ->
                                            method'.GenericParameters |> List.iter (snd >> addType)
                                            method'.Parameters |> List.iter (_.TypeKey >> addType)
                                            addType method'.ResultType
                                            method'.FailureType |> Option.iter addType)

                                for conformance in conformances @ (generics |> List.collect _.PrivateConformances) do
                                    addType conformance.TargetTypeKey
                                    addType conformance.InterfaceKey
                                    conformance.GenericParameters |> List.iter addType
                                    conformance.InterfaceArguments |> List.iter addType

                                    conformance.AssociatedItems
                                    |> List.iter (fun (_, item) ->
                                        match item with
                                        | AssociatedTypeContract key
                                        | AssociatedConstructorContract(_, key) -> addType key
                                        | AssociatedRelationContract _
                                        | AssociatedConstContract _ -> ())

                                let typeClosure, typeClosureExceeded =
                                    closeStableKeys typeRoots (fun key ->
                                        [ match Map.tryFind key availableDeclarationsByKey with
                                          | Some declaration ->
                                              selectedDeclarations.TryAdd(key, declaration) |> ignore
                                              yield! declarationReferences declaration
                                          | None -> ()
                                          match Map.tryFind key applicationsByType with
                                          | Some application ->
                                              yield application.TemplateKey
                                              yield! application.ArgumentKeys
                                          | None -> ()
                                          match Map.tryFind key fixedArraysByType with
                                          | Some array -> yield array.ElementTypeKey
                                          | None -> ()
                                          yield! Map.tryFind key symbolicOwners |> Option.toList ])

                                materializationExceeded <- materializationExceeded || typeClosureExceeded
                                typeClosure |> Seq.iter (typeRoots.Add >> ignore)

                                let contracts = selectedDeclarations.Values |> Seq.toList

                                let selectedTypeApplications =
                                    allTypeApplications |> List.filter selectedApplication

                                let selectedFixedArrays =
                                    allFixedArrays |> List.filter (fun array -> typeRoots.Contains array.TypeKey)

                                (if materializationExceeded then
                                     Error(
                                         VerificationFailed
                                             "BKI504 source-free type materialization exceeds the graph budget"
                                     )
                                 else
                                     canonical
                                         (fun (value: TypeApplicationContract) -> value.TypeKey)
                                         selectedTypeApplications)
                                |> Result.bind (canonical (fun value -> value.TemplateKey, value.ArgumentKeys))
                                |> Result.bind (fun typeApplications ->
                                    canonical
                                        (fun (value: FixedArrayContract) -> value.TypeKey)
                                        selectedFixedArrays
                                    |> Result.bind (canonical (fun value -> value.ElementTypeKey, value.Length))
                                    |> Result.bind (fun fixedArrays ->
                                        canonical
                                            (fun (value: ConformanceContract) -> value.ConformanceKey)
                                            (conformances @ (generics |> List.collect _.PrivateConformances))
                                        |> Result.bind (fun conformances ->
                                            let relationHashes =
                                                (relations |> List.map _.Hash)
                                                @ (privateContracts |> List.collect _.Relations)
                                                @ (generics
                                                   |> List.collect (fun capsule ->
                                                       capsule.RelationInputs
                                                       @ (capsule.Definitions |> List.collect _.Relations)))

                                            relationHashes
                                            |> List.distinct
                                            |> List.map (fun hash ->
                                                Projection.loadRelation hash dependency.Bundle)
                                            |> List.fold
                                                (fun state value ->
                                                    state
                                                    |> Result.bind (fun accumulated ->
                                                        value
                                                        |> Result.map (fun relation ->
                                                            relation :: accumulated)))
                                                (Ok [])
                                            |> Result.map (fun loadedRelations ->
                                                { Contracts = contracts
                                                  TypeApplications = typeApplications
                                                  FixedArrays = fixedArrays
                                                  Conformances = conformances
                                                  Relations = loadedRelations |> List.distinctBy _.Hash
                                                  Generics = generics
                                                  PublicContract = Projection.publicContract dependency.Bundle })))))))))

    let dependencyHover declaration dependency =
        let synthesize contract =
            Projection.synthesizeDeclaration (Projection.fixedArrays dependency.Bundle) contract

        Projection.findDeclaration declaration dependency.Bundle
        |> Option.bind (fun contract ->
            contract.Relations
            |> List.map (fun hash -> Projection.loadRelation hash dependency.Bundle)
            |> List.fold
                (fun state value ->
                    state
                    |> Result.bind (fun accumulated -> value |> Result.map (fun relation -> relation :: accumulated)))
                (Ok [])
            |> Result.toOption
            |> Option.map (fun relations ->
                let relation =
                    match relations with
                    | [] -> "independent"
                    | relations ->
                        relations
                        |> List.rev
                        |> List.map (_.Descriptor >> Projection.describeRelation)
                        |> String.concat "; "

                $"{synthesize contract}; relation={relation}"))

    let dependencyDefinition declaration toolingHash dependency =
        let synthesize contract =
            Projection.synthesizeDeclaration (Projection.fixedArrays dependency.Bundle) contract

        Projection.findDeclaration declaration dependency.Bundle
        |> Option.map (fun contract ->
            match toolingHash with
            | None -> Ok(synthesize contract)
            | Some hash ->
                Projection.loadTooling hash dependency.Bundle
                |> Result.map (fun tooling ->
                    tooling.Declarations
                    |> List.tryFind (fst >> (=) declaration)
                    |> Option.map snd
                    |> Option.defaultValue (synthesize contract)))
        |> Option.defaultValue (Error(MissingSection $"declaration/{StableKey.value declaration}"))

    let dependencyLoadedSections dependency =
        Projection.loadedSections dependency.Bundle

    let private compileSourceFreeModules
        work
        borrowDiagnostics
        rawFfiPackage
        rawFfiAuthority
        trustedAuthority
        canonicalStdAuthority
        requireExecutable
        package
        target
        fileId
        source
        dependencies
        =
        let packageName = package |> Option.map StableKey.value |> Option.defaultValue ""

        let mutable librarySymbols = Map.empty
        let mutable compiledBound = None

        let dependencyOverlay (_, dependency: SourceFreeDependency) =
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
                        |> List.map (fun hash -> Projection.loadGeneric hash dependency.Cohort dependency.Bundle)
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
                                Error(
                                    VerificationFailed "BKI219 target pointer width disagrees with the admitted ABI"
                                )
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

        let overlay =
            dependencies
            |> List.map dependencyOverlay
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
                | Some(key, _) ->
                    Error(VerificationFailed $"BKI503 target layouts disagree for '{StableKey.value key}'")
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

        overlay
        |> Result.mapError DependencyFailure
        |> Result.bind (fun targetOverlay ->
            dependencies
            |> List.map (fun (required, dependency) -> compileSourceFree required dependency)
            |> List.fold
                (fun state value ->
                    state
                    |> Result.bind (fun accumulated ->
                        value |> Result.map (fun compilation -> compilation :: accumulated)))
                (Ok [])
            |> Result.mapError DependencyFailure
            |> Result.bind (combineSourceFreeCompilations >> Result.mapError DependencyFailure)
            |> Result.bind (fun compilation ->
                let mutable context =
                    dependencies
                    |> List.tryLast
                    |> Option.map (snd >> _.Context)
                    |> Option.defaultWith SemanticContext.create

                let builtins = SemanticContext.builtins context

                let mutable localDeclarations =
                    dependencies
                    |> List.collect (snd >> _.LocalDeclarations >> Map.toList)
                    |> Map.ofList

                for contract in compilation.Contracts do
                    if not (localDeclarations.ContainsKey contract.DeclarationKey) then
                        let local, next =
                            match contract.Shape with
                            | FunctionDeclaration _ ->
                                let functionId, next = SemanticContext.addFunction context
                                let bodyId, next = SemanticContext.addBody next
                                RehydratedFunction(functionId, bodyId), next
                            | InterfaceDeclaration _ ->
                                let interfaceId, next = SemanticContext.addInterface context
                                RehydratedInterface interfaceId, next
                            | TypeDeclaration _ ->
                                let typeId, next = SemanticContext.addType context
                                RehydratedType typeId, next
                            | TypeAliasDeclaration _ -> RehydratedAlias, context
                            | ConstantDeclaration _ -> RehydratedConstant, context

                        context <- next
                        localDeclarations <- Map.add contract.DeclarationKey local localDeclarations

                        match contract.Shape with
                        | InterfaceDeclaration interface' ->
                            for method' in interface'.Methods do
                                if not (localDeclarations.ContainsKey method'.MemberKey) then
                                    let functionId, next = SemanticContext.addFunction context
                                    let bodyId, next = SemanticContext.addBody next
                                    context <- next

                                    localDeclarations <-
                                        Map.add
                                            method'.MemberKey
                                            (RehydratedFunction(functionId, bodyId))
                                            localDeclarations
                        | _ -> ()

                let builtinTypes =
                    BuiltinTypeIdentity.all
                    |> List.map (fun (identity, _) ->
                        BuiltinTypeIdentity.stableKey identity, BuiltinTypes.id builtins identity)
                    |> List.choose (fun (key, typeId) ->
                        StableKey.create key |> Result.toOption |> Option.map (fun key -> key, typeId))
                    |> Map.ofList

                let mutable types =
                    localDeclarations
                    |> Map.toList
                    |> List.choose (function
                        | key, RehydratedType typeId -> Some(key, typeId)
                        | _ -> None)
                    |> Map.ofList
                    |> Map.fold (fun state key typeId -> Map.add key typeId state) builtinTypes

                let ensureType key =
                    if not (types.ContainsKey key) then
                        let typeId, next = SemanticContext.addType context
                        context <- next
                        types <- Map.add key typeId types

                let projectedTypeApplications =
                    compilation.TypeApplications
                    @ (compilation.Generics |> List.collect _.PrivateTypeApplications)
                    |> List.distinctBy _.TypeKey

                projectedTypeApplications
                |> List.iter (fun application ->
                    ensureType application.TypeKey
                    ensureType application.TemplateKey
                    application.ArgumentKeys |> List.iter ensureType)

                let constructorApplications =
                    projectedTypeApplications
                    |> List.filter (fun application -> not application.HoleIndexes.IsEmpty)

                let typeApplications =
                    projectedTypeApplications |> List.filter _.HoleIndexes.IsEmpty

                compilation.FixedArrays
                |> List.iter (fun array ->
                    ensureType array.TypeKey
                    ensureType array.ElementTypeKey)

                compilation.Contracts
                |> List.iter (fun contract ->
                    match contract.Shape with
                    | ConstantDeclaration(typeKey, _) -> ensureType typeKey
                    | TypeDeclaration type' -> type'.GenericParameters |> List.iter (snd >> ensureType)
                    | TypeAliasDeclaration alias ->
                        alias.GenericParameters |> List.iter (snd >> ensureType)
                        ensureType alias.TargetTypeKey
                    | FunctionDeclaration function' -> function'.GenericParameters |> List.iter (snd >> ensureType)
                    | InterfaceDeclaration interface' ->
                        ensureType interface'.SelfTypeKey
                        interface'.GenericParameters |> List.iter (snd >> ensureType)
                        interface'.AssociatedTypes |> List.iter (fun (_, key, _) -> ensureType key)

                        interface'.Methods
                        |> List.iter (fun method' -> method'.GenericParameters |> List.iter (snd >> ensureType)))

                compilation.Generics
                |> List.collect _.Definitions
                |> List.iter (fun definition -> definition.GenericParameters |> List.iter ensureType)

                compilation.Conformances
                |> List.iter (fun conformance -> conformance.GenericParameters |> List.iter ensureType)

                let resolveType key =
                    Map.tryFind key types
                    |> Option.defaultWith (fun () ->
                        invalidOp $"verified projection type is unavailable: {StableKey.value key}")

                let fieldsByKey = Dictionary<StableKey, FieldId>()
                let casesByKey = Dictionary<StableKey, CaseId>()

                let nestedKey prefix category name =
                    StableKey.create $"{StableKey.value prefix}/{category}/{name}"
                    |> Result.defaultWith (fun _ -> invalidOp "verified declaration produced an invalid nested key")

                let typeContracts = compilation.Contracts |> List.distinctBy _.DeclarationKey

                let authenticatedTypeKeys =
                    dependencies
                    |> List.collect (snd >> _.AuthenticatedTypeKeys >> Set.toList)
                    |> Set.ofList

                let importedAuthenticatedTypes =
                    typeContracts
                    |> List.choose (fun contract ->
                        if authenticatedTypeKeys.Contains contract.DeclarationKey then
                            AuthenticatedTypeIdentity.tryStableKey (StableKey.value contract.DeclarationKey)
                            |> Option.bind (fun identity ->
                                Map.tryFind contract.DeclarationKey types
                                |> Option.map (fun typeId -> identity, typeId))
                        else
                            None)
                    |> Map.ofList

                let importedAuthenticatedProtocols =
                    typeContracts
                    |> List.choose (fun contract ->
                        if authenticatedTypeKeys.Contains contract.DeclarationKey then
                            AuthenticatedProtocolIdentity.tryStableKey (StableKey.value contract.DeclarationKey)
                            |> Option.bind (fun identity ->
                                Map.tryFind contract.DeclarationKey localDeclarations
                                |> Option.bind (function
                                    | RehydratedInterface interfaceId -> Some(identity, interfaceId)
                                    | _ -> None))
                        else
                            None)
                    |> Map.ofList

                let genericKind key =
                    typeContracts
                    |> List.tryPick (fun contract ->
                        contract.ConstructorParameters
                        |> List.tryFind (fst >> (=) key)
                        |> Option.map (snd >> ConstructorKind))
                    |> Option.defaultValue ConcreteTypeKind

                let importedTypeDefinitions =
                    typeContracts
                    |> List.choose (fun contract ->
                        match contract.Shape, Map.tryFind contract.DeclarationKey types with
                        | TypeDeclaration shape, Some typeId ->
                            let field owner (value: FieldContract) : SemanticField option =
                                Map.tryFind value.TypeKey types
                                |> Option.map (fun fieldType ->
                                    let fieldId, next = SemanticContext.addField context
                                    context <- next
                                    fieldsByKey[nestedKey owner "field" value.Name] <- fieldId

                                    { FieldId = fieldId
                                      Name = value.Name
                                      Type = fieldType
                                      Origin = TextRange.create 0 0 })

                            let fields =
                                let visible = shape.Fields |> List.map (field contract.DeclarationKey)

                                match shape.Kind, visible with
                                | OpaqueContract representation, [] ->
                                    let fieldId, next = SemanticContext.addField context
                                    context <- next
                                    fieldsByKey[nestedKey contract.DeclarationKey "field" "Value"] <- fieldId

                                    [ Some
                                          { FieldId = fieldId
                                            Name = "Value"
                                            Type = resolveType representation
                                            Origin = TextRange.create 0 0 } ]
                                | _ -> visible

                            let cases =
                                shape.Cases
                                |> List.map (fun case' ->
                                    let caseId, next = SemanticContext.addCase context
                                    context <- next
                                    let caseKey = nestedKey contract.DeclarationKey "case" case'.Name
                                    casesByKey[caseKey] <- caseId
                                    let fields = case'.Fields |> List.map (field caseKey)

                                    if fields |> List.exists Option.isNone then
                                        None
                                    else
                                        Some
                                            { CaseId = caseId
                                              Name = case'.Name
                                              Fields = fields |> List.choose id
                                              Origin = TextRange.create 0 0 })

                            if fields |> List.exists Option.isNone || cases |> List.exists Option.isNone then
                                None
                            else
                                Some
                                    { TypeId = typeId
                                      Name =
                                        match shape.Kind with
                                        | CFunctionPointerContract _ -> "<extern-function>"
                                        | CallableTypeContract _ -> "<callable>"
                                        | _ -> contract.Name
                                      Exported = true
                                      Representation = shape.Representation
                                      Kind =
                                        match shape.Kind with
                                        | StructContract -> StructType
                                        | ViewStructContract -> ViewStructType
                                        | EnumContract -> EnumType
                                        | FlagsEnumContract -> FlagsEnumType
                                        | UnionContract -> UnionType
                                        | TupleContract elements -> TupleType(elements |> List.map resolveType)
                                        | OpaqueContract target -> OpaqueType(resolveType target)
                                        | CFunctionPointerContract(convention, parameters, result) ->
                                            CFunctionPointerType(
                                                convention,
                                                parameters |> List.map resolveType,
                                                resolveType result
                                            )
                                        | CallableTypeContract(unsafe',
                                                               scoped,
                                                               escaping,
                                                               noAlloc,
                                                               nonblocking,
                                                               noPanic,
                                                               noTrap,
                                                               invocation,
                                                               modes,
                                                               parameters,
                                                               result,
                                                               failure,
                                                               execution,
                                                               effects) ->
                                            CallableType
                                                { UnsafeCallerObligation = unsafe'
                                                  Scoped = scoped
                                                  Escaping = escaping
                                                  NoAlloc = noAlloc
                                                  NonBlocking = nonblocking
                                                  Effects = Set.ofList effects.Domains
                                                  Blocking = effects.Blocking
                                                  NoPanic = noPanic
                                                  NoTrap = noTrap
                                                  Invocation = invocation
                                                  ParameterModes = modes
                                                  ParameterTypes = parameters |> List.map resolveType
                                                  ResultType = resolveType result
                                                  FailureType = failure |> Option.map resolveType
                                                  Execution =
                                                    match execution with
                                                    | DirectContract -> Direct
                                                    | SelectableContract -> Selectable
                                                    | SuspendingContract -> Suspending
                                                  EntersRuntimeHost = false }
                                      MoveOnlyRoot = shape.MoveOnlyRoot
                                      MustDropRoot = shape.MustDropRoot
                                      NoSendRoot = shape.NoSendRoot
                                      NoSuspendRoot = shape.NoSuspendRoot
                                      Fields = fields |> List.choose id
                                      Cases = cases |> List.choose id
                                      Origin = TextRange.create 0 0 }
                        | _ -> None)

                let mutable applicationsByKey =
                    typeApplications
                    |> List.map (fun application -> application.TypeKey, application)
                    |> Map.ofList

                let mutable applicationsByShape =
                    typeApplications
                    |> List.map (fun application ->
                        (application.TemplateKey, application.ArgumentKeys), application.TypeKey)
                    |> Map.ofList

                let expandedTypeApplications =
                    ResizeArray<TypeApplicationContract>(typeApplications)

                let mutable fixedArraysByKey =
                    compilation.FixedArrays
                    |> List.map (fun array -> array.TypeKey, array)
                    |> Map.ofList

                let mutable fixedArraysByShape =
                    compilation.FixedArrays
                    |> List.map (fun array -> (array.ElementTypeKey, array.Length), array.TypeKey)
                    |> Map.ofList

                let expandedFixedArrays = ResizeArray<FixedArrayContract>(compilation.FixedArrays)

                let genericParameterKeys =
                    typeContracts
                    |> List.collect (fun contract ->
                        match contract.Shape with
                        | ConstantDeclaration _ -> []
                        | TypeDeclaration type' ->
                            if type'.GenericParameters.IsEmpty then
                                []
                            else
                                contract.DeclarationKey :: (type'.GenericParameters |> List.map snd)
                        | TypeAliasDeclaration alias -> alias.GenericParameters |> List.map snd
                        | FunctionDeclaration function' -> function'.GenericParameters |> List.map snd
                        | InterfaceDeclaration interface' ->
                            interface'.SelfTypeKey
                            :: ((interface'.GenericParameters |> List.map snd)
                                @ (interface'.AssociatedTypes |> List.map (fun (_, key, _) -> key))
                                @ (interface'.Methods
                                   |> List.collect (fun method' -> method'.GenericParameters |> List.map snd))))
                    |> Set.ofList

                let symbolicDependents = Dictionary<StableKey, ResizeArray<StableKey>>()

                let addSymbolicDependent source dependent =
                    match symbolicDependents.TryGetValue source with
                    | true, values -> values.Add dependent
                    | false, _ -> symbolicDependents[source] <- ResizeArray([ dependent ])

                for application in typeApplications do
                    application.ArgumentKeys
                    |> List.distinct
                    |> List.iter (fun argument -> addSymbolicDependent argument application.TypeKey)

                for array in compilation.FixedArrays do
                    addSymbolicDependent array.ElementTypeKey array.TypeKey

                let symbolicTypes, symbolicExceeded =
                    closeStableKeys genericParameterKeys (fun key ->
                        match symbolicDependents.TryGetValue key with
                        | true, values -> values :> seq<_>
                        | false, _ -> Seq.empty)

                let symbolicApplicationTypes =
                    typeApplications
                    |> List.choose (fun application ->
                        if symbolicTypes.Contains application.TypeKey then
                            Some(resolveType application.TypeKey)
                        else
                            None)
                    |> Set.ofList

                let callableTypeKeys =
                    typeContracts
                    |> List.collect (fun contract ->
                        match contract.Shape with
                        | FunctionDeclaration function' ->
                            function'.ResultType :: (function'.FailureType |> Option.toList)
                            @ (function'.Parameters |> List.map _.TypeKey)
                        | _ -> [])
                    |> HashSet<StableKey>

                let applicationsByType =
                    typeApplications |> List.map (fun value -> value.TypeKey, value) |> Map.ofList

                let arraysByType =
                    compilation.FixedArrays
                    |> List.map (fun value -> value.TypeKey, value)
                    |> Map.ofList

                let callableTypeClosure, callableExceeded =
                    closeStableKeys callableTypeKeys (fun key ->
                        [ match Map.tryFind key applicationsByType with
                          | Some application ->
                              yield application.TemplateKey
                              yield! application.ArgumentKeys
                          | None -> ()
                          match Map.tryFind key arraysByType with
                          | Some array -> yield array.ElementTypeKey
                          | None -> () ])

                callableTypeClosure |> Seq.iter (callableTypeKeys.Add >> ignore)

                if symbolicExceeded || callableExceeded then
                    typeApplications |> List.iter (_.TypeKey >> symbolicTypes.Add >> ignore)

                let substituteType _ substitution root =
                    let resolved = Collections.Generic.Dictionary<StableKey, StableKey>()
                    let active = Collections.Generic.HashSet<StableKey>()
                    let pending = Collections.Generic.Stack<StableKey * bool>()
                    pending.Push(root, false)

                    let value key =
                        match resolved.TryGetValue key with
                        | true, replacement -> replacement
                        | false, _ -> key

                    while pending.Count > 0 do
                        let key, expanded = pending.Pop()

                        match Map.tryFind key substitution with
                        | Some replacement -> resolved[key] <- replacement
                        | None when resolved.ContainsKey key -> ()
                        | None when expanded ->
                            active.Remove key |> ignore

                            match Map.tryFind key applicationsByKey, Map.tryFind key fixedArraysByKey with
                            | None, None -> resolved[key] <- key
                            | None, Some array ->
                                let element = value array.ElementTypeKey

                                match Map.tryFind (element, array.Length) fixedArraysByShape with
                                | Some replacement -> resolved[key] <- replacement
                                | None when element = array.ElementTypeKey -> resolved[key] <- key
                                | None ->
                                    let replacement = Projection.fixedArrayKey element array.Length
                                    ensureType replacement

                                    let generated =
                                        { TypeKey = replacement
                                          ElementTypeKey = element
                                          Length = array.Length }

                                    fixedArraysByKey <- Map.add replacement generated fixedArraysByKey

                                    fixedArraysByShape <-
                                        Map.add (element, array.Length) replacement fixedArraysByShape

                                    expandedFixedArrays.Add generated

                                    if symbolicTypes.Contains element then
                                        symbolicTypes.Add replacement |> ignore

                                    resolved[key] <- replacement
                            | Some application, _ ->
                                let arguments = application.ArgumentKeys |> List.map value

                                match Map.tryFind (application.TemplateKey, arguments) applicationsByShape with
                                | Some replacement -> resolved[key] <- replacement
                                | None when arguments = application.ArgumentKeys -> resolved[key] <- key
                                | None ->
                                    let replacement = Projection.typeApplicationKey application.TemplateKey arguments

                                    let generated =
                                        { TypeKey = replacement
                                          TemplateKey = application.TemplateKey
                                          ArgumentKeys = arguments
                                          HoleIndexes = [] }

                                    ensureType replacement
                                    applicationsByKey <- Map.add replacement generated applicationsByKey

                                    applicationsByShape <-
                                        Map.add (application.TemplateKey, arguments) replacement applicationsByShape

                                    expandedTypeApplications.Add generated

                                    if arguments |> List.exists symbolicTypes.Contains then
                                        symbolicTypes.Add replacement |> ignore

                                    resolved[key] <- replacement
                        | None when active.Add key ->
                            pending.Push(key, true)

                            match Map.tryFind key applicationsByKey, Map.tryFind key fixedArraysByKey with
                            | Some application, _ ->
                                application.ArgumentKeys
                                |> List.rev
                                |> List.iter (fun dependency -> pending.Push(dependency, false))
                            | None, Some array -> pending.Push(array.ElementTypeKey, false)
                            | _ -> ()
                        | None -> resolved[key] <- key

                    value root

                let importedApplicationDefinitions =
                    expandedTypeApplications
                    |> Seq.toList
                    |> List.choose (fun application ->
                        let kind =
                            match application.ArgumentKeys with
                            | [ argument ] ->
                                match
                                    BuiltinTypeIdentity.tryParseStableKey (StableKey.value application.TemplateKey)
                                with
                                | Some BuiltinTypeIdentity.Box -> Some(BoxType(resolveType argument))
                                | Some BuiltinTypeIdentity.View -> Some(ViewType(resolveType argument))
                                | Some BuiltinTypeIdentity.MutView -> Some(MutViewType(resolveType argument))
                                | Some BuiltinTypeIdentity.Span -> Some(SpanType(resolveType argument))
                                | Some BuiltinTypeIdentity.MutableSpan -> Some(MutableSpanType(resolveType argument))
                                | Some BuiltinTypeIdentity.List -> Some(ListType(resolveType argument))
                                | Some BuiltinTypeIdentity.SmallListIterator ->
                                    Some(SmallListIteratorType(resolveType argument))
                                | Some BuiltinTypeIdentity.OwnedArray -> Some(OwnedArrayType(resolveType argument))
                                | _ -> None
                            | [ element; storage ] when
                                BuiltinTypeIdentity.tryParseStableKey (StableKey.value application.TemplateKey) = Some
                                    BuiltinTypeIdentity.SmallList
                                ->
                                fixedArraysByKey
                                |> Map.tryFind storage
                                |> Option.map (fun array ->
                                    SmallListType(resolveType element, resolveType storage, array.Length))
                            | _ -> None

                        match kind with
                        | Some kind ->
                            Some
                                { TypeId = resolveType application.TypeKey
                                  Name = StableKey.value application.TypeKey
                                  Exported = true
                                  Kind = kind
                                  Representation = None
                                  MoveOnlyRoot = false
                                  MustDropRoot = false
                                  NoSendRoot = false
                                  NoSuspendRoot = false
                                  Fields = []
                                  Cases = []
                                  Origin = TextRange.create 0 0 }
                        | None ->
                            typeContracts
                            |> List.tryFind (fun contract -> contract.DeclarationKey = application.TemplateKey)
                            |> Option.bind (fun contract ->
                                match contract.Shape with
                                | TypeDeclaration shape when
                                    shape.GenericParameters.Length = application.ArgumentKeys.Length
                                    ->
                                    let substitution =
                                        List.zip (shape.GenericParameters |> List.map snd) application.ArgumentKeys
                                        |> Map.ofList

                                    let typeId = substituteType Set.empty substitution >> resolveType

                                    let field owner (value: FieldContract) =
                                        let fieldId, next = SemanticContext.addField context
                                        context <- next
                                        fieldsByKey[nestedKey owner "field" value.Name] <- fieldId

                                        { FieldId = fieldId
                                          Name = value.Name
                                          Type = typeId value.TypeKey
                                          Origin = TextRange.create 0 0 }

                                    let cases =
                                        shape.Cases
                                        |> List.map (fun case' ->
                                            let caseId, next = SemanticContext.addCase context
                                            context <- next
                                            let caseKey = nestedKey application.TypeKey "case" case'.Name
                                            casesByKey[caseKey] <- caseId

                                            { CaseId = caseId
                                              Name = case'.Name
                                              Fields = case'.Fields |> List.map (field caseKey)
                                              Origin = TextRange.create 0 0 })

                                    let fields =
                                        match shape.Kind, shape.Fields with
                                        | OpaqueContract representation, [] ->
                                            let fieldId, next = SemanticContext.addField context
                                            context <- next
                                            fieldsByKey[nestedKey application.TypeKey "field" "Value"] <- fieldId

                                            [ { FieldId = fieldId
                                                Name = "Value"
                                                Type = typeId representation
                                                Origin = TextRange.create 0 0 } ]
                                        | _ -> shape.Fields |> List.map (field application.TypeKey)

                                    Some
                                        { TypeId = resolveType application.TypeKey
                                          Name = StableKey.value application.TypeKey
                                          Exported = true
                                          Representation = shape.Representation
                                          Kind =
                                            match shape.Kind with
                                            | StructContract -> StructType
                                            | ViewStructContract -> ViewStructType
                                            | EnumContract -> EnumType
                                            | FlagsEnumContract -> FlagsEnumType
                                            | UnionContract -> UnionType
                                            | TupleContract elements -> TupleType(elements |> List.map typeId)
                                            | OpaqueContract _ -> OpaqueType fields.Head.Type
                                            | CFunctionPointerContract(convention, parameters, result) ->
                                                CFunctionPointerType(
                                                    convention,
                                                    parameters |> List.map typeId,
                                                    typeId result
                                                )
                                            | CallableTypeContract(unsafe',
                                                                   scoped,
                                                                   escaping,
                                                                   noAlloc,
                                                                   nonblocking,
                                                                   noPanic,
                                                                   noTrap,
                                                                   invocation,
                                                                   modes,
                                                                   parameters,
                                                                   result,
                                                                   failure,
                                                                   execution,
                                                                   effects) ->
                                                CallableType
                                                    { UnsafeCallerObligation = unsafe'
                                                      Scoped = scoped
                                                      Escaping = escaping
                                                      NoAlloc = noAlloc
                                                      NonBlocking = nonblocking
                                                      Effects = Set.ofList effects.Domains
                                                      Blocking = effects.Blocking
                                                      NoPanic = noPanic
                                                      NoTrap = noTrap
                                                      Invocation = invocation
                                                      ParameterModes = modes
                                                      ParameterTypes = parameters |> List.map typeId
                                                      ResultType = typeId result
                                                      FailureType = failure |> Option.map typeId
                                                      Execution =
                                                        match execution with
                                                        | DirectContract -> Direct
                                                        | SelectableContract -> Selectable
                                                        | SuspendingContract -> Suspending
                                                      EntersRuntimeHost = false }
                                          MoveOnlyRoot = shape.MoveOnlyRoot
                                          MustDropRoot = shape.MustDropRoot
                                          NoSendRoot = shape.NoSendRoot
                                          NoSuspendRoot = shape.NoSuspendRoot
                                          Fields = fields
                                          Cases = cases
                                          Origin = TextRange.create 0 0 }
                                | _ -> None))
                    |> List.filter (fun definition ->
                        not (symbolicApplicationTypes.Contains definition.TypeId)
                        || (types
                            |> Map.exists (fun key typeId ->
                                typeId = definition.TypeId && callableTypeKeys.Contains key)))

                let importedTypeDefinitions =
                    importedTypeDefinitions @ importedApplicationDefinitions

                let importedTypeDefinitionsById =
                    importedTypeDefinitions
                    |> List.map (fun definition -> definition.TypeId, definition)
                    |> Map.ofList

                let importedTypeTemplates =
                    typeContracts
                    |> List.choose (fun contract ->
                        match contract.Shape with
                        | TypeDeclaration shape when not shape.GenericParameters.IsEmpty ->
                            let typeId = resolveType contract.DeclarationKey

                            Map.tryFind typeId importedTypeDefinitionsById
                            |> Option.map (fun definition ->
                                { Definition = definition
                                  Parameters =
                                    shape.GenericParameters
                                    |> List.map (fun (name, key) ->
                                        { TypeId = resolveType key
                                          Name = name
                                          Kind = genericKind key }) })
                        | _ -> None)

                let importedTypeAliases =
                    typeContracts
                    |> List.choose (fun contract ->
                        match contract.Shape with
                        | TypeAliasDeclaration shape ->
                            Some
                                { Name = contract.Name
                                  Exported = false
                                  Imported = true
                                  Parameters =
                                    shape.GenericParameters
                                    |> List.map (fun (name, key) ->
                                        { TypeId = resolveType key
                                          Name = name
                                          Kind = genericKind key })
                                  TargetTypeId = resolveType shape.TargetTypeKey }
                        | _ -> None)

                let importedApplicationsByKey =
                    expandedTypeApplications
                    |> Seq.map (fun application -> application.TypeKey, application)
                    |> Map.ofSeq

                let importedFixedArraysByKey =
                    expandedFixedArrays |> Seq.map (fun array -> array.TypeKey, array) |> Map.ofSeq

                let importedTypeDependencies key =
                    match Map.tryFind key importedApplicationsByKey, Map.tryFind key importedFixedArraysByKey with
                    | Some application, _ -> application.ArgumentKeys
                    | None, Some array -> [ array.ElementTypeKey ]
                    | _ -> []

                let importedTypeKeys =
                    Set.union
                        (importedApplicationsByKey |> Map.keys |> Set.ofSeq)
                        (importedFixedArraysByKey |> Map.keys |> Set.ofSeq)

                let concretePending = Dictionary<StableKey, int>()
                let concreteDependents = Dictionary<StableKey, ResizeArray<StableKey>>()

                for key in importedTypeKeys do
                    let dependencies =
                        importedTypeDependencies key
                        |> List.filter importedTypeKeys.Contains
                        |> List.distinct

                    concretePending[key] <- dependencies.Length

                    for dependency in dependencies do
                        match concreteDependents.TryGetValue dependency with
                        | true, values -> values.Add key
                        | false, _ -> concreteDependents[dependency] <- ResizeArray([ key ])

                let concrete = Dictionary<StableKey, bool>()

                let concreteWork =
                    Queue<StableKey>(
                        concretePending
                        |> Seq.choose (fun entry -> if entry.Value = 0 then Some entry.Key else None)
                    )

                while concreteWork.Count > 0 do
                    let key = concreteWork.Dequeue()

                    concrete[key] <-
                        not (symbolicTypes.Contains key)
                        && (importedTypeDependencies key
                            |> List.forall (fun dependency ->
                                match concrete.TryGetValue dependency with
                                | true, value -> value
                                | false, _ -> not (symbolicTypes.Contains dependency)))

                    match concreteDependents.TryGetValue key with
                    | true, dependents ->
                        for dependent in dependents do
                            concretePending[dependent] <- concretePending[dependent] - 1

                            if concretePending[dependent] = 0 then
                                concreteWork.Enqueue dependent
                    | false, _ -> ()

                let importedTypeConcrete key =
                    match concrete.TryGetValue key with
                    | true, value -> value
                    | false, _ -> not (symbolicTypes.Contains key) && not (importedTypeKeys.Contains key)

                let importedTypeApplications =
                    expandedTypeApplications
                    |> Seq.toList
                    |> List.map (fun application ->
                        let fieldIds, caseIds =
                            typeContracts
                            |> List.tryFind (fun contract -> contract.DeclarationKey = application.TemplateKey)
                            |> Option.map (fun contract ->
                                match contract.Shape with
                                | TypeDeclaration shape ->
                                    let fields owner =
                                        shape.Fields
                                        |> List.choose (fun field ->
                                            match
                                                fieldsByKey.TryGetValue(
                                                    nestedKey contract.DeclarationKey owner field.Name
                                                ),
                                                fieldsByKey.TryGetValue(
                                                    nestedKey application.TypeKey owner field.Name
                                                )
                                            with
                                            | (true, templateField), (true, applicationField) ->
                                                Some(templateField, applicationField)
                                            | _ -> None)

                                    let directFields =
                                        match shape.Kind with
                                        | OpaqueContract _ ->
                                            match
                                                fieldsByKey.TryGetValue(
                                                    nestedKey contract.DeclarationKey "field" "Value"
                                                ),
                                                fieldsByKey.TryGetValue(
                                                    nestedKey application.TypeKey "field" "Value"
                                                )
                                            with
                                            | (true, templateField), (true, applicationField) ->
                                                [ templateField, applicationField ]
                                            | _ -> []
                                        | _ -> fields "field"

                                    let caseFields =
                                        shape.Cases
                                        |> List.collect (fun case' ->
                                            case'.Fields
                                            |> List.choose (fun field ->
                                                let templateCase =
                                                    nestedKey contract.DeclarationKey "case" case'.Name

                                                let applicationCase =
                                                    nestedKey application.TypeKey "case" case'.Name

                                                match
                                                    fieldsByKey.TryGetValue(
                                                        nestedKey templateCase "field" field.Name
                                                    ),
                                                    fieldsByKey.TryGetValue(
                                                        nestedKey applicationCase "field" field.Name
                                                    )
                                                with
                                                | (true, templateField), (true, applicationField) ->
                                                    Some(templateField, applicationField)
                                                | _ -> None))

                                    let cases =
                                        shape.Cases
                                        |> List.choose (fun case' ->
                                            match
                                                casesByKey.TryGetValue(
                                                    nestedKey contract.DeclarationKey "case" case'.Name
                                                ),
                                                casesByKey.TryGetValue(
                                                    nestedKey application.TypeKey "case" case'.Name
                                                )
                                            with
                                            | (true, templateCase), (true, applicationCase) ->
                                                Some(templateCase, applicationCase)
                                            | _ -> None)

                                    directFields @ caseFields, cases
                                | _ -> [], [])
                            |> Option.defaultValue ([], [])

                        { TypeId = resolveType application.TypeKey
                          TemplateTypeId = resolveType application.TemplateKey
                          Arguments = application.ArgumentKeys |> List.map resolveType
                          FieldIds = fieldIds
                          CaseIds = caseIds
                          Concrete = importedTypeConcrete application.TypeKey })

                let importedTypeConstructors =
                    constructorApplications
                    |> List.map (fun application ->
                        let supplied =
                            Collections.Generic.Queue<TypeId>(application.ArgumentKeys |> List.map resolveType)

                        let holes = application.HoleIndexes |> Set.ofList
                        let length = application.ArgumentKeys.Length + application.HoleIndexes.Length

                        { TypeId = resolveType application.TypeKey
                          TemplateTypeId = resolveType application.TemplateKey
                          HoleCount = application.HoleIndexes.Length
                          Arguments =
                            [ 0 .. length - 1 ]
                            |> List.map (fun index ->
                                if holes.Contains index then
                                    None
                                else
                                    Some(supplied.Dequeue())) })
                    |> List.distinctBy _.TypeId

                let importedFixedArrays =
                    expandedFixedArrays
                    |> Seq.toList
                    |> List.map (fun array ->
                        { TypeId = resolveType array.TypeKey
                          ElementTypeId = resolveType array.ElementTypeKey
                          Length = array.Length })

                let relations =
                    compilation.Relations
                    |> List.map (fun value -> value.Hash, value.Descriptor)
                    |> Map.ofList

                let relation hashes =
                    hashes
                    |> List.collect (fun hash ->
                        Map.tryFind hash relations
                        |> Option.map RelationDescriptor.relations
                        |> Option.defaultValue [])
                    |> RelationDescriptor.create
                    |> Result.defaultWith (fun _ -> invalidOp "verified relation composition failed")

                let constant typeId value =
                    { Kind =
                        match value with
                        | Int32ConstantContract value -> BoundInt32Constant value
                        | Int64ConstantContract value -> BoundInt64Constant value
                        | UnsignedConstantContract value -> BoundUnsignedConstant value
                        | BooleanConstantContract value -> BoundBooleanConstant value
                        | UnitConstantContract -> BoundUnitConstant
                      Type = typeId
                      Origin = TextRange.create 0 0 }

                let importedInterfaces =
                    compilation.Contracts
                    |> List.choose (fun contract ->
                        match contract.Shape, Map.tryFind contract.DeclarationKey localDeclarations with
                        | InterfaceDeclaration interface', Some(RehydratedInterface interfaceId) ->
                            let constraints =
                                interface'.Constraints
                                |> List.choose (fun constraint' ->
                                    let allocatorConstraint =
                                        BuiltinTypeIdentity.tryParseStableKey (
                                            StableKey.value constraint'.InterfaceKey
                                        ) = Some BuiltinTypeIdentity.Allocator

                                    match
                                        allocatorConstraint, Map.tryFind constraint'.InterfaceKey localDeclarations
                                    with
                                    | true, _ ->
                                        Some
                                            { Subject = resolveType constraint'.SubjectTypeKey
                                              InterfaceId = BuiltinProtocolIdentity.allocatorInterfaceId
                                              Arguments = [] }
                                    | false, Some(RehydratedInterface requiredId) ->
                                        Some
                                            { Subject = resolveType constraint'.SubjectTypeKey
                                              InterfaceId = requiredId
                                              Arguments = constraint'.ArgumentTypeKeys |> List.map resolveType }
                                    | _ -> None)

                            let methods =
                                interface'.Methods
                                |> List.choose (fun method' ->
                                    match Map.tryFind method'.MemberKey localDeclarations with
                                    | Some(RehydratedFunction(functionId, _)) ->
                                        Some
                                            { FunctionId = functionId
                                              Name = method'.Name
                                              HasReceiver = method'.HasReceiver
                                              GenericParameters =
                                                method'.GenericParameters
                                                |> List.map (fun (name, key) ->
                                                    { TypeId = resolveType key
                                                      Name = name
                                                      Kind = genericKind key })
                                              ParameterNames = method'.Parameters |> List.map _.Name
                                              ParameterRoles = method'.Parameters |> List.map _.Role
                                              ParameterModes = method'.Parameters |> List.map _.Mode
                                              ParameterTypes =
                                                method'.Parameters |> List.map (_.TypeKey >> resolveType)
                                              TakeFailureDispositions =
                                                method'.TakeFailureDispositions
                                                |> List.choose (fun (index, values) ->
                                                    let values =
                                                        values
                                                        |> List.map (function
                                                            | ReturnedContract -> Some Returned
                                                            | TransferredContract key ->
                                                                Some(Transferred(resolveType key))
                                                            | EnvironmentDischargedContract key ->
                                                                Some(EnvironmentDischarged(resolveType key))
                                                            | DischargedContract key ->
                                                                match Map.tryFind key localDeclarations with
                                                                | Some(RehydratedFunction(target, _)) ->
                                                                    Some(Discharged target)
                                                                | _ -> None
                                                            | CommittedContract key ->
                                                                match Map.tryFind key localDeclarations with
                                                                | Some(RehydratedFunction(target, _)) ->
                                                                    Some(Committed target)
                                                                | _ -> None
                                                            | InvokedContract _ ->
                                                                Some(
                                                                    Invoked(
                                                                        resolveType
                                                                            method'.Parameters[index].TypeKey
                                                                    )
                                                                ))

                                                    if values |> List.forall Option.isSome then
                                                        Some(index, values |> List.choose id)
                                                    else
                                                        None)
                                              ResultType = resolveType method'.ResultType
                                              FailureType = method'.FailureType |> Option.map resolveType
                                              Pure = method'.Pure
                                              NoAlloc = method'.NoAlloc
                                              NonBlocking = method'.NonBlocking
                                              Effects = Set.ofList method'.Effects.Domains
                                              Blocking = method'.Effects.Blocking
                                              NoPanic = method'.NoPanic
                                              NoTrap = method'.NoTrap
                                              Execution =
                                                match method'.Execution with
                                                | DirectContract -> Direct
                                                | SelectableContract -> Selectable
                                                | SuspendingContract -> Suspending
                                              EntersRuntimeHost = method'.EntersRuntimeHost
                                              Relations = relation method'.Relations
                                              AccessSummary = AccessSummary.create method'.Accesses
                                              RelationApplications =
                                                method'.RelationApplications
                                                |> List.map (fun application ->
                                                    { Name = application.Name
                                                      Target = application.Target
                                                      Source = application.Source })
                                              HasDefault = false }
                                    | _ -> None)

                            Some
                                { InterfaceId = interfaceId
                                  SelfTypeId = resolveType interface'.SelfTypeKey
                                  SelfKind = genericKind interface'.SelfTypeKey
                                  Name = contract.Name
                                  Exported = true
                                  DefaultNoop = interface'.DefaultNoop
                                  Parameters =
                                    interface'.GenericParameters
                                    |> List.map (fun (name, key) ->
                                        { TypeId = resolveType key
                                          Name = name
                                          Kind = genericKind key })
                                  Constraints = constraints
                                  AssociatedTypes =
                                    interface'.AssociatedTypes
                                    |> List.map (fun (name, key, value) ->
                                        name, resolveType key, value |> Option.map resolveType)
                                  AssociatedConstructors =
                                    interface'.AssociatedConstructors
                                    |> List.map (fun (name, key, arity, value) ->
                                        name,
                                        { TypeId = resolveType key
                                          Name = name
                                          Kind = ConstructorKind arity },
                                        value |> Option.map resolveType)
                                  AssociatedConsts =
                                    interface'.AssociatedConsts
                                    |> List.map (fun (name, typeKey, value) ->
                                        let typeId = resolveType typeKey
                                        name, typeId, value |> Option.map (constant typeId))
                                  AssociatedRelations =
                                    interface'.AssociatedRelations
                                    |> List.map (fun (name, hash) -> name, ExactRelation relations[hash])
                                  Methods = methods }
                        | _ -> None)

                let genericDefinitions =
                    compilation.Generics
                    |> List.collect _.Definitions
                    |> List.distinctBy _.DefinitionKey

                for definition in genericDefinitions do
                    if not (localDeclarations.ContainsKey definition.DefinitionKey) then
                        let functionId, next = SemanticContext.addFunction context
                        context <- next
                        let bodyId, next = SemanticContext.addBody context
                        context <- next

                        localDeclarations <-
                            Map.add
                                definition.DefinitionKey
                                (RehydratedFunction(functionId, bodyId))
                                localDeclarations

                let genericApplications =
                    compilation.Generics
                    |> List.collect _.Applications
                    |> List.distinctBy _.ApplicationKey

                let applicationIds =
                    genericApplications
                    |> List.map (fun application ->
                        let functionId, next = SemanticContext.addFunction context
                        context <- next
                        let bodyId, next = SemanticContext.addBody context
                        context <- next
                        application.ApplicationKey, (functionId, bodyId))
                    |> Map.ofList

                let importedConformanceIds =
                    compilation.Conformances
                    |> List.map (fun conformance ->
                        let conformanceId, next = SemanticContext.addConformance context
                        context <- next
                        conformance.ConformanceKey, conformanceId)
                    |> Map.ofList

                let importedConformances: SemanticConformance list =
                    compilation.Conformances
                    |> List.choose (fun conformance ->
                        match Map.tryFind conformance.InterfaceKey localDeclarations with
                        | Some(RehydratedInterface interfaceId) ->
                            let conformanceId = importedConformanceIds[conformance.ConformanceKey]

                            let interface' = importedInterfaces |> List.find (_.InterfaceId >> (=) interfaceId)

                            let interfaceContract =
                                compilation.Contracts
                                |> List.pick (fun declaration ->
                                    match declaration.Shape with
                                    | InterfaceDeclaration shape when
                                        declaration.DeclarationKey = conformance.InterfaceKey
                                        ->
                                        Some shape
                                    | _ -> None)

                            let constantSubstitution =
                                [ yield interfaceContract.SelfTypeKey, conformance.TargetTypeKey
                                  yield!
                                      List.zip
                                          (interfaceContract.GenericParameters |> List.map snd)
                                          conformance.InterfaceArguments
                                  for name, slot, _ in interfaceContract.AssociatedTypes do
                                      match conformance.AssociatedItems |> List.find (fst >> (=) name) |> snd with
                                      | AssociatedTypeContract key -> yield slot, key
                                      | _ -> () ]
                                |> Map.ofList

                            let associatedTypes, associatedConstructors, associatedConsts, associatedRelations =
                                (([], [], [], []), conformance.AssociatedItems)
                                ||> List.fold (fun (types', constructors', consts, relations') (name, item) ->
                                    match item with
                                    | AssociatedTypeContract key ->
                                        (name, resolveType key) :: types', constructors', consts, relations'
                                    | AssociatedConstructorContract(_, key) ->
                                        types', (name, resolveType key) :: constructors', consts, relations'
                                    | AssociatedConstContract value ->
                                        let _, typeKey, _ =
                                            interfaceContract.AssociatedConsts
                                            |> List.find (fun (item, _, _) -> item = name)

                                        let typeId =
                                            substituteType Set.empty constantSubstitution typeKey |> resolveType

                                        types', constructors', (name, constant typeId value) :: consts, relations'
                                    | AssociatedRelationContract hash ->
                                        types',
                                        constructors',
                                        consts,
                                        (name, ExactRelation relations[hash]) :: relations')

                            let bindings =
                                conformance.MemberBindings
                                |> List.choose (fun (contract, bound) ->
                                    let boundFunction =
                                        Map.tryFind bound applicationIds
                                        |> Option.map (fun (functionId, bodyId) ->
                                            RehydratedFunction(functionId, bodyId))
                                        |> Option.orElseWith (fun () -> Map.tryFind bound localDeclarations)

                                    match Map.tryFind contract localDeclarations, boundFunction with
                                    | Some(RehydratedFunction(contractId, _)), Some(RehydratedFunction(boundId, _)) ->
                                        Some(contractId, boundId)
                                    | _ -> None)

                            let imported: SemanticConformance =
                                { ConformanceId = conformanceId
                                  DeclarationKey = Some(StableKey.value conformance.ConformanceKey)
                                  ParentConformanceId =
                                    conformance.ParentConformanceKey
                                    |> Option.bind (fun parent -> Map.tryFind parent importedConformanceIds)
                                  Parameters =
                                    conformance.GenericParameters
                                    |> List.mapi (fun index key ->
                                        { TypeId = resolveType key
                                          Name = $"T{index}"
                                          Kind =
                                            conformance.ConstructorParameters
                                            |> List.tryFind (fst >> (=) key)
                                            |> Option.map (snd >> ConstructorKind)
                                            |> Option.defaultValue ConcreteTypeKind })
                                  TargetTypeId = resolveType conformance.TargetTypeKey
                                  Constraints =
                                    conformance.Constraints
                                    |> List.map (fun value ->
                                        { Subject = resolveType value.SubjectTypeKey
                                          InterfaceId =
                                            (match Map.tryFind value.InterfaceKey localDeclarations with
                                             | Some(RehydratedInterface id) -> id
                                             | _ ->
                                                 invalidOp
                                                     "authenticated conformance prerequisite interface is missing")
                                          Arguments = value.ArgumentTypeKeys |> List.map resolveType })
                                  InterfaceId = interfaceId
                                  InterfaceArguments = conformance.InterfaceArguments |> List.map resolveType
                                  AssociatedTypes =
                                    interface'.AssociatedTypes
                                    |> List.map (fun (name, _, _) -> associatedTypes |> List.find (fst >> (=) name))
                                  AssociatedConstructors =
                                    interface'.AssociatedConstructors
                                    |> List.map (fun (name, _, _) ->
                                        associatedConstructors |> List.find (fst >> (=) name))
                                  AssociatedConsts =
                                    interface'.AssociatedConsts
                                    |> List.map (fun (name, _, _) -> associatedConsts |> List.find (fst >> (=) name))
                                  AssociatedRelations =
                                    interface'.AssociatedRelations
                                    |> List.map (fun (name, _) -> associatedRelations |> List.find (fst >> (=) name))
                                  MethodBindings = bindings }

                            Some imported
                        | _ -> None)

                let exactMemberOwner declarationKey =
                    let declaration = StableKey.value declarationKey

                    types
                    |> Map.toList
                    |> List.choose (fun (key, typeId) ->
                        let prefix = StableKey.value key + "/member/"

                        if declaration.StartsWith(prefix, StringComparison.Ordinal) then
                            let memberName = declaration.Substring(prefix.Length)

                            if memberName <> "" && not (memberName.Contains("/", StringComparison.Ordinal)) then
                                Some(key, typeId)
                            else
                                None
                        else
                            None)
                    |> function
                        | [ owner ] -> Some owner
                        | _ -> None

                let importedTemplates =
                    genericDefinitions
                    |> fun definitions ->
                        let applications = genericApplications

                        let rootParameters =
                            compilation.Generics
                            |> List.collect (fun capsule ->
                                capsule.Definitions
                                |> List.filter (fun definition -> definition.DefinitionKey = capsule.DefinitionKey)
                                |> List.collect _.GenericParameters)
                            |> List.distinct

                        let rootTypeIds =
                            rootParameters |> List.map (fun key -> key, resolveType key) |> Map.ofList

                        let genericTypeIds = Dictionary<StableKey, TypeId>()

                        for KeyValue(key, typeId) in rootTypeIds do
                            genericTypeIds.Add(key, typeId)

                        for domain in applications |> List.choose _.GenerativeDomain |> List.distinct do
                            if not (genericTypeIds.ContainsKey domain) then
                                let typeId, next = SemanticContext.addType context
                                context <- next
                                genericTypeIds.Add(domain, typeId)

                        let genericType (_definition: GenericDefinition) index key =
                            match genericTypeIds.TryGetValue key with
                            | true, typeId -> typeId
                            | false, _ ->
                                let typeId =
                                    Map.tryFind key types
                                    |> Option.defaultWith (fun () ->
                                        let typeId, next = SemanticContext.addType context
                                        context <- next
                                        types <- Map.add key typeId types
                                        typeId)

                                genericTypeIds.Add(key, typeId)
                                typeId

                        let definitionTypes =
                            definitions
                            |> List.map (fun definition ->
                                definition.DefinitionKey,
                                (definition.GenericParameters
                                 |> List.mapi (genericType definition)
                                 |> List.zip definition.GenericParameters
                                 |> Map.ofList))
                            |> Map.ofList

                        let definitionIds =
                            definitions
                            |> List.map (fun definition ->
                                match Map.tryFind definition.DefinitionKey localDeclarations with
                                | Some(RehydratedFunction(functionId, bodyId)) ->
                                    definition.DefinitionKey, (functionId, bodyId)
                                | _ ->
                                    let functionId, next = SemanticContext.addFunction context
                                    context <- next
                                    let bodyId, next = SemanticContext.addBody context
                                    context <- next
                                    definition.DefinitionKey, (functionId, bodyId))
                            |> Map.ofList

                        let resolveDefinitionType (definition: GenericDefinition) key =
                            Map.tryFind key definitionTypes[definition.DefinitionKey]
                            |> Option.orElseWith (fun () -> Map.tryFind key types)

                        let resolveAll values =
                            if values |> List.forall Option.isSome then
                                Some(values |> List.choose id)
                            else
                                None

                        let sequence values =
                            values
                            |> List.fold
                                (fun state value ->
                                    state
                                    |> Result.bind (fun accumulated ->
                                        value |> Result.map (fun item -> item :: accumulated)))
                                (Ok [])
                            |> Result.map List.rev

                        let resolveFunction key =
                            Map.tryFind key definitionIds
                            |> Option.map fst
                            |> Option.orElseWith (fun () -> Map.tryFind key applicationIds |> Option.map fst)
                            |> Option.orElseWith (fun () ->
                                match Map.tryFind key localDeclarations with
                                | Some(RehydratedFunction(functionId, _)) -> Some functionId
                                | _ -> None)

                        let resolveTakeFailureDispositions
                            (definition: GenericDefinition)
                            (parameterTypes: TypeId list)
                            =
                            definition.TakeFailureDispositions
                            |> List.map (fun (index, dispositions) ->
                                dispositions
                                |> List.map (function
                                    | ReturnedContract -> Ok Returned
                                    | TransferredContract key ->
                                        resolveDefinitionType definition key
                                        |> Option.map (Transferred >> Ok)
                                        |> Option.defaultValue (
                                            Error "BKI229 generic take-failure type identity is unavailable"
                                        )
                                    | EnvironmentDischargedContract key ->
                                        resolveDefinitionType definition key
                                        |> Option.map (EnvironmentDischarged >> Ok)
                                        |> Option.defaultValue (
                                            Error "BKI229 generic callable cleanup type identity is unavailable"
                                        )
                                    | DischargedContract key ->
                                        resolveFunction key
                                        |> Option.map (Discharged >> Ok)
                                        |> Option.defaultValue (
                                            Error "BKI229 generic take-failure discharge identity is unavailable"
                                        )
                                    | CommittedContract key ->
                                        resolveFunction key
                                        |> Option.map (Committed >> Ok)
                                        |> Option.defaultValue (
                                            Error "BKI229 generic take-failure commit identity is unavailable"
                                        )
                                    | InvokedContract _ ->
                                        parameterTypes
                                        |> List.tryItem index
                                        |> Option.map (Invoked >> Ok)
                                        |> Option.defaultValue (
                                            Error "BKI229 generic take-failure parameter index is unavailable"
                                        ))
                                |> sequence
                                |> Result.map (fun dispositions -> index, dispositions))
                            |> sequence

                        definitions
                        |> List.map (fun (definition: GenericDefinition) ->
                            let functionId, bodyId = definitionIds[definition.DefinitionKey]

                            let parameterTypes =
                                definition.Parameters
                                |> List.map (fun parameter -> resolveDefinitionType definition parameter.TypeKey)
                                |> resolveAll

                            let resultType = resolveDefinitionType definition definition.ResultType

                            let failureType =
                                match definition.FailureType with
                                | None -> Some None
                                | Some key -> resolveDefinitionType definition key |> Option.map Some

                            let constraints =
                                definition.Constraints
                                |> List.map (fun constraint' ->
                                    let allocatorConstraint =
                                        BuiltinTypeIdentity.tryParseStableKey (
                                            StableKey.value constraint'.InterfaceKey
                                        ) = Some BuiltinTypeIdentity.Allocator

                                    match
                                        resolveDefinitionType definition constraint'.SubjectTypeKey,
                                        allocatorConstraint,
                                        Map.tryFind constraint'.InterfaceKey localDeclarations,
                                        constraint'.ArgumentTypeKeys
                                        |> List.map (resolveDefinitionType definition)
                                        |> resolveAll
                                    with
                                    | Some subject, true, _, Some [] ->
                                        Some
                                            { Subject = subject
                                              InterfaceId = BuiltinProtocolIdentity.allocatorInterfaceId
                                              Arguments = [] }
                                    | Some subject, false, Some(RehydratedInterface interfaceId), Some arguments ->
                                        Some
                                            { Subject = subject
                                              InterfaceId = interfaceId
                                              Arguments = arguments }
                                    | _ -> None)
                                |> resolveAll

                            let takeFailureDispositions =
                                parameterTypes
                                |> Option.map (resolveTakeFailureDispositions definition)
                                |> Option.defaultValue (Error "BKI230 generic parameter type is unavailable")

                            match parameterTypes, resultType, failureType, constraints, takeFailureDispositions with
                            | None, _, _, _, _ -> Error "BKI230 generic parameter type is unavailable"
                            | _, None, _, _, _ -> Error "BKI231 generic result type is unavailable"
                            | _, _, None, _, _ -> Error "BKI232 generic failure type is unavailable"
                            | _, _, _, None, _ -> Error "BKI237 generic constraint is unavailable"
                            | _, _, _, _, Error problem -> Error problem
                            | Some parameterTypes,
                              Some resultType,
                              Some failureType,
                              Some constraints,
                              Ok takeFailureDispositions ->
                                Ok
                                    { Function =
                                        { FunctionId = functionId
                                          BodyId = bodyId
                                          Name = (StableKey.value definition.DefinitionKey).Split('/') |> Array.last
                                          DeclarationKey = StableKey.value definition.DefinitionKey
                                          LinkName = StableKey.value definition.DefinitionKey
                                          Ffi = None
                                          UnsafeCallerObligation = definition.UnsafeCallerObligation
                                          ConcurrencyPrimitive = definition.ConcurrencyPrimitive
                                          RuntimeLinkRole = definition.RuntimeLinkRole
                                          OwnerTypeId = exactMemberOwner definition.DefinitionKey |> Option.map snd
                                          IsCleanup = definition.IsCleanup
                                          HasReceiver =
                                            definition.Parameters
                                            |> List.tryHead
                                            |> Option.exists (fun parameter -> parameter.Name = "self")
                                          ParameterNames = definition.Parameters |> List.map _.Name
                                          ParameterRoles = definition.Parameters |> List.map _.Role
                                          ParameterModes = definition.Parameters |> List.map _.Mode
                                          ParameterTypes = parameterTypes
                                          TakeFailureDispositions = takeFailureDispositions
                                          ResultType = resultType
                                          FailureType = failureType
                                          Pure = definition.Pure
                                          NoAlloc = definition.NoAlloc
                                          NonBlocking = definition.NonBlocking
                                          Effects = Set.ofList definition.Effects.Domains
                                          Blocking = definition.Effects.Blocking
                                          MayPanic = definition.MayPanic
                                          MayTrap = definition.MayTrap
                                          ActualExecution =
                                            match definition.ActualExecution with
                                            | DirectContract -> Direct
                                            | SelectableContract -> Selectable
                                            | SuspendingContract -> Suspending
                                          Execution =
                                            match definition.Execution with
                                            | DirectContract -> Direct
                                            | SelectableContract -> Selectable
                                            | SuspendingContract -> Suspending
                                          EntersRuntimeHost = definition.EntersRuntimeHost
                                          AsyncAbiDigest = None
                                          Relations = relation definition.Relations
                                          LockOrder = definition.LockOrder
                                          AccessSummary = AccessSummary.create definition.Accesses }
                                      GenericParameters =
                                        definition.GenericParameters
                                        |> List.mapi (fun index key ->
                                            { TypeId = genericType definition index key
                                              Name = (StableKey.value key).Split('/') |> Array.last
                                              Kind = genericKind key })
                                      GenerativeParameter =
                                        definition.GenerativeParameter
                                        |> Option.bind (fun key ->
                                            definition.GenericParameters
                                            |> List.tryFindIndex ((=) key)
                                            |> Option.map (fun index -> genericType definition index key))
                                      Constraints = constraints
                                      Pure = definition.Pure
                                      NoAlloc = definition.NoAlloc
                                      NonBlocking = definition.NonBlocking
                                      Effects = Set.ofList definition.Effects.Domains
                                      Blocking = definition.Effects.Blocking })
                        |> List.fold
                            (fun state value ->
                                state
                                |> Result.bind (fun accumulated ->
                                    value |> Result.map (fun template -> template :: accumulated)))
                            (Ok [])
                        |> Result.map List.rev
                        |> Result.bind (fun headers ->
                            let importedGenericTypes =
                                [ yield! importedTypeDefinitions |> List.map _.TypeId
                                  yield! importedTypeApplications |> List.map _.TypeId
                                  yield! importedTypeConstructors |> List.map _.TypeId
                                  yield!
                                      headers
                                      |> List.collect (fun header -> header.GenericParameters |> List.map _.TypeId) ]
                                |> Set.ofList

                            match
                                headers
                                |> List.tryFind (fun header ->
                                    header.Function.OwnerTypeId
                                    |> Option.exists (importedGenericTypes.Contains >> not))
                            with
                            | Some header ->
                                Error
                                    $"BKI239 imported generic owner is unavailable: {header.Function.DeclarationKey} owner={header.Function.OwnerTypeId |> Option.map TypeId.value}"
                            | None ->
                                definitions
                                |> List.map (fun definition ->
                                    let functionId, bodyId = definitionIds[definition.DefinitionKey]

                                    let header =
                                        headers |> List.find (fun header -> header.Function.FunctionId = functionId)

                                    let parameters =
                                        header.Function.ParameterTypes
                                        |> List.mapi (fun index typeId ->
                                            let localId, next = SemanticContext.addLocal context
                                            context <- next

                                            { LocalId = localId
                                              Role = header.Function.ParameterRoles[index]
                                              Mode = header.Function.ParameterModes[index]
                                              Type = typeId
                                              Origin = TextRange.create 0 0 })

                                    let allocateLocal () =
                                        let value, next = SemanticContext.addLocal context
                                        context <- next
                                        value

                                    let allocateCleanup () =
                                        let value, next = SemanticContext.addCleanup context
                                        context <- next
                                        value

                                    let resolveInterface key =
                                        match Map.tryFind key localDeclarations with
                                        | Some(RehydratedInterface interfaceId) -> Some interfaceId
                                        | _ -> None

                                    let takeFailureDispositions =
                                        resolveTakeFailureDispositions definition header.Function.ParameterTypes

                                    takeFailureDispositions
                                    |> Result.bind (fun takeFailureDispositions ->
                                        Projection.rehydrateGenericBody
                                            definition.DefinitionKey
                                            (resolveDefinitionType definition)
                                            resolveFunction
                                            resolveInterface
                                            (fun key ->
                                                match fieldsByKey.TryGetValue key with
                                                | true, fieldId -> Some fieldId
                                                | _ -> None)
                                            (fun key ->
                                                match casesByKey.TryGetValue key with
                                                | true, caseId -> Some caseId
                                                | _ -> None)
                                            allocateLocal
                                            allocateCleanup
                                            parameters
                                            definition.Body
                                        |> Result.mapError (fun problem -> $"{problem}")
                                        |> Result.map (fun (statements, unsafeCalls) ->
                                            let body: HirBody =
                                                { BodyId = bodyId
                                                  FunctionId = functionId
                                                  ModuleName =
                                                    StableKey.value definition.DefinitionKey
                                                    |> fun key -> key.Split('/')[1]
                                                  Name = header.Function.Name
                                                  OwnerTypeId = header.Function.OwnerTypeId
                                                  IsCleanup = definition.IsCleanup
                                                  HasReceiver = header.Function.HasReceiver
                                                  UnsafeCallerObligation = definition.UnsafeCallerObligation
                                                  Pure = header.Pure
                                                  NoAlloc = header.NoAlloc
                                                  NonBlocking = header.NonBlocking
                                                  Effects = Set.ofList definition.Effects.Domains
                                                  Blocking = definition.Effects.Blocking
                                                  CompilerPrimitive = definition.CompilerPrimitive
                                                  ConcurrencyPrimitive = definition.ConcurrencyPrimitive
                                                  RuntimeLinkRole = definition.RuntimeLinkRole
                                                  ActualExecution = header.Function.ActualExecution
                                                  PublishedExecution = header.Function.Execution
                                                  EntersRuntimeHost = header.Function.EntersRuntimeHost
                                                  Relations = header.Function.Relations
                                                  AccessSummary = header.Function.AccessSummary
                                                  Parameters = parameters
                                                  TakeFailureDispositions = takeFailureDispositions
                                                  ResultType = header.Function.ResultType
                                                  FailureType = header.Function.FailureType
                                                  UnsafeCalls = unsafeCalls
                                                  Statements = statements
                                                  Origin = TextRange.create 0 0 }

                                            { Body = body
                                              Parameters =
                                                header.GenericParameters
                                                |> List.map (fun parameter ->
                                                    { TypeId = parameter.TypeId
                                                      Kind = parameter.Kind })
                                              GenerativeParameter = header.GenerativeParameter
                                              Constraints = header.Constraints })))
                                |> List.fold
                                    (fun state value ->
                                        state
                                        |> Result.bind (fun accumulated ->
                                            value |> Result.map (fun template -> template :: accumulated)))
                                    (Ok [])
                                |> Result.bind (fun templates ->
                                    let templatePrimitives =
                                        templates
                                        |> List.map (fun template ->
                                            template.Body.FunctionId, template.Body.ConcurrencyPrimitive)
                                        |> Map.ofList

                                    let templateEffects =
                                        [ yield!
                                              templates
                                              |> List.map (fun template ->
                                                  template.Body.FunctionId,
                                                  (template.Body.Effects, template.Body.Blocking))
                                          yield!
                                              importedInterfaces
                                              |> List.collect _.Methods
                                              |> List.map (fun method' ->
                                                  method'.FunctionId, (method'.Effects, method'.Blocking)) ]
                                        |> Map.ofList

                                    applications
                                    |> List.map (fun application ->
                                        let templateFunctionId =
                                            Map.tryFind application.TemplateKey definitionIds
                                            |> Option.map fst
                                            |> Option.orElseWith (fun () ->
                                                match Map.tryFind application.TemplateKey localDeclarations with
                                                | Some(RehydratedFunction(functionId, _)) -> Some functionId
                                                | _ -> None)

                                        match
                                            templateFunctionId,
                                            application.ArgumentKeys
                                            |> List.map (fun key ->
                                                match genericTypeIds.TryGetValue key with
                                                | true, typeId -> Some typeId
                                                | _ -> Map.tryFind key types)
                                            |> resolveAll
                                        with
                                        | Some templateFunctionId, Some arguments ->
                                            let functionId, bodyId = applicationIds[application.ApplicationKey]

                                            Ok(
                                                { FunctionId = functionId
                                                  BodyId = bodyId
                                                  TemplateFunctionId = templateFunctionId
                                                  ConcurrencyPrimitive =
                                                    Map.tryFind templateFunctionId templatePrimitives
                                                    |> Option.defaultValue None
                                                  Effects =
                                                    Map.tryFind templateFunctionId templateEffects
                                                    |> Option.map fst
                                                    |> Option.defaultValue Set.empty
                                                  Blocking =
                                                    Map.tryFind templateFunctionId templateEffects
                                                    |> Option.map snd
                                                    |> Option.defaultValue BlockingUnknown
                                                  Arguments = arguments
                                                  GenerativeDomain =
                                                    application.GenerativeDomain
                                                    |> Option.bind (fun key ->
                                                        match genericTypeIds.TryGetValue key with
                                                        | true, typeId -> Some typeId
                                                        | _ -> Map.tryFind key types)
                                                  LocalIds = []
                                                  Concrete = application.Concrete }
                                                : HirFunctionApplication
                                            )
                                        | _ ->
                                            Error
                                                $"BKI238 generic application identity is unavailable: {application.ApplicationKey}, template={templateFunctionId}, missing arguments={application.ArgumentKeys
                                                                                                                                                                                      |> List.filter (fun key -> not (genericTypeIds.ContainsKey key) && not (types.ContainsKey key))}")
                                    |> List.fold
                                        (fun state value ->
                                            state
                                            |> Result.bind (fun accumulated ->
                                                value
                                                |> Result.map (fun application -> application :: accumulated)))
                                        (Ok [])
                                    |> Result.map (fun applications ->
                                        headers, List.rev templates, List.rev applications)))

                let importedOwner (declarationKey: StableKey) = exactMemberOwner declarationKey

                let importedConstants =
                    compilation.Contracts
                    |> List.choose (fun contract ->
                        match contract.Shape with
                        | ConstantDeclaration(typeKey, value) ->
                            Some
                                { Name = contract.Name
                                  OwnerTypeId = importedOwner contract.DeclarationKey |> Option.map snd
                                  Exported = false
                                  Imported = true
                                  Value = constant (resolveType typeKey) value
                                  Origin = TextRange.create 0 0 }
                        | _ -> None)

                let importedFunctions =
                    compilation.Contracts
                    |> List.choose (fun contract ->
                        match contract.Shape, Map.tryFind contract.DeclarationKey localDeclarations with
                        | FunctionDeclaration callable, Some(RehydratedFunction(functionId, bodyId)) when
                            contract.GenericCapsule.IsNone && contract.CodeSymbol.IsSome
                            ->
                            let relationAtoms =
                                contract.Relations
                                |> List.collect (fun hash ->
                                    Map.tryFind hash relations
                                    |> Option.map RelationDescriptor.relations
                                    |> Option.defaultValue [])

                            RelationDescriptor.create relationAtoms
                            |> Result.toOption
                            |> Option.bind (fun relation ->
                                let dispositions =
                                    callable.TakeFailureDispositions
                                    |> List.map (fun (index, values) ->
                                        values
                                        |> List.map (function
                                            | ReturnedContract -> Some Returned
                                            | TransferredContract key -> Some(Transferred(resolveType key))
                                            | EnvironmentDischargedContract key ->
                                                Some(EnvironmentDischarged(resolveType key))
                                            | DischargedContract key ->
                                                match Map.tryFind key localDeclarations with
                                                | Some(RehydratedFunction(target, _)) -> Some(Discharged target)
                                                | _ -> None
                                            | CommittedContract key ->
                                                match Map.tryFind key localDeclarations with
                                                | Some(RehydratedFunction(target, _)) -> Some(Committed target)
                                                | _ -> None
                                            | InvokedContract _ ->
                                                Some(Invoked(resolveType callable.Parameters[index].TypeKey)))
                                        |> fun resolved ->
                                            if resolved |> List.forall Option.isSome then
                                                Some(index, resolved |> List.choose id)
                                            else
                                                None)

                                if dispositions |> List.forall Option.isSome then
                                    let owner = importedOwner contract.DeclarationKey

                                    Some
                                        { FunctionId = functionId
                                          BodyId = bodyId
                                          Name = contract.Name
                                          DeclarationKey = StableKey.value contract.DeclarationKey
                                          LinkName = contract.CodeSymbol |> Option.get
                                          Ffi = callable.Ffi
                                          UnsafeCallerObligation = callable.UnsafeCallerObligation
                                          IsCleanup = callable.IsCleanup
                                          OwnerTypeId = owner |> Option.map snd
                                          ConcurrencyPrimitive = callable.ConcurrencyPrimitive
                                          RuntimeLinkRole = callable.RuntimeLinkRole
                                          HasReceiver = callable.HasReceiver
                                          ParameterNames = callable.Parameters |> List.map _.Name
                                          ParameterRoles = callable.Parameters |> List.map _.Role
                                          ParameterModes = callable.Parameters |> List.map _.Mode
                                          ParameterTypes =
                                            callable.Parameters |> List.map (_.TypeKey >> resolveType)
                                          TakeFailureDispositions = dispositions |> List.choose id
                                          ResultType = resolveType callable.ResultType
                                          FailureType = callable.FailureType |> Option.map resolveType
                                          Pure = callable.Pure
                                          NoAlloc = callable.NoAlloc
                                          NonBlocking = callable.NonBlocking
                                          Effects = Set.ofList callable.Effects.Domains
                                          Blocking = callable.Effects.Blocking
                                          MayPanic = callable.MayPanic
                                          MayTrap = callable.MayTrap
                                          ActualExecution =
                                            match callable.ActualExecution with
                                            | DirectContract -> Direct
                                            | SelectableContract -> Selectable
                                            | SuspendingContract -> Suspending
                                          Execution =
                                            match callable.Execution with
                                            | DirectContract -> Direct
                                            | SelectableContract -> Selectable
                                            | SuspendingContract -> Suspending
                                          EntersRuntimeHost = callable.EntersRuntimeHost
                                          AsyncAbiDigest =
                                            targetOverlay.AsyncAbis
                                            |> List.tryPick (fun (symbol, digest) ->
                                                if symbol = contract.CodeSymbol.Value then
                                                    Some digest
                                                else
                                                    None)
                                          Relations = relation
                                          LockOrder = callable.LockOrder
                                          AccessSummary = AccessSummary.create callable.Accesses }
                                else
                                    None)
                        | _ -> None)

                let mutable projectionImportedFunctions = []

                importedTemplates
                |> Result.mapError ConsumerVerification
                |> Result.bind (fun (importedTemplates, importedHirTemplates, importedHirApplications) ->
                    projectionImportedFunctions <- importedTemplates

                    let importedFieldOwners =
                        [ for definition in importedTypeDefinitions do
                              for field in definition.Fields @ (definition.Cases |> List.collect _.Fields) do
                                  yield field.FieldId, definition.TypeId
                          for application in importedTypeApplications do
                              for _, field in application.FieldIds do
                                  yield field, application.TypeId ]
                        |> Map.ofList

                    let importedEnvironmentOwners =
                        Hir.closureEnvironmentTypes
                            (fun field -> Map.tryFind field importedFieldOwners)
                            (importedTypeApplications
                             |> List.map (fun application -> application.TypeId, application.TemplateTypeId))
                            (importedHirTemplates |> List.map _.Body)

                    let importedEnvironmentTemplates =
                        importedTypeApplications
                        |> List.choose (fun application ->
                            if importedEnvironmentOwners.Contains application.TypeId then
                                Some application.TemplateTypeId
                            else
                                None)
                        |> Set.ofList

                    Text.admit fileId source
                    |> Result.mapError ConsumerVerification
                    |> Result.map (Parser.parseWithCancellation work.Cancellation)
                    |> Result.bind (fun tree ->
                        Binding.bindModuleWithImports
                            importedTypeDefinitions
                            importedTypeTemplates
                            importedTypeApplications
                            importedTypeConstructors
                            importedTypeAliases
                            importedConstants
                            importedFixedArrays
                            importedFunctions
                            importedTemplates
                            (importedHirApplications
                             |> List.map (fun application ->
                                 { FunctionId = application.FunctionId
                                   BodyId = application.BodyId
                                   TemplateFunctionId = application.TemplateFunctionId
                                   Arguments = application.Arguments
                                   GenerativeDomain = application.GenerativeDomain
                                   LocalIds = application.LocalIds
                                   Concrete = application.Concrete }))
                            importedInterfaces
                            importedConformances
                            importedAuthenticatedTypes
                            importedAuthenticatedProtocols
                            importedEnvironmentTemplates
                            rawFfiPackage
                            rawFfiAuthority
                            trustedAuthority
                            canonicalStdAuthority
                            context
                            tree
                        |> Result.mapError ConsumerDiagnostics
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
                                              Message =
                                                "definite recursive acquisition of the same non-reentrant lock"
                                              Related = []
                                              Notes = [] }
                                    else
                                        None)
                                |> List.distinct

                            if diagnostics.IsEmpty then
                                Ok bound
                            else
                                Error(ConsumerDiagnostics diagnostics))
                        |> Result.map (fun bound -> bound, importedHirTemplates, importedHirApplications)))
                |> Result.bind (fun (bound, importedHirTemplates, importedHirApplications) ->
                    compiledBound <- Some bound

                    (if requireExecutable then
                         EntryPoint.validateExecutable builtins bound
                     else
                         match package with
                         | None -> Error []
                         | Some _ -> Ok { Module = bound; Main = None })
                    |> Result.mapError ConsumerDiagnostics
                    |> Result.map (fun program -> program, importedHirTemplates, importedHirApplications))
                |> Result.bind (fun (program, importedHirTemplates, importedHirApplications) ->
                    let hir = Hir.lower program

                    let templatesById =
                        importedHirTemplates @ hir.FunctionTemplates
                        |> List.map (fun template -> template.Body.FunctionId, template)
                        |> Map.ofList

                    let mutable applicationContext = program.Module.Context

                    let mutable typeApplications =
                        hir.TypeApplications
                        |> List.map (fun application -> application.TypeId, application)
                        |> Map.ofList

                    let mutable typeApplicationsByKey =
                        hir.TypeApplications
                        |> List.map (fun application ->
                            (application.TemplateTypeId, application.Arguments), application)
                        |> Map.ofList

                    let generatedTypeApplications = ResizeArray<HirTypeApplication>()

                    let callableTypes =
                        hir.Types
                        |> List.choose (fun definition ->
                            match definition.Kind with
                            | HirCallable contract -> Some(definition.TypeId, definition, contract)
                            | _ -> None)

                    let mutable callableTypesById =
                        callableTypes
                        |> List.map (fun (typeId, definition, contract) -> typeId, (definition, contract))
                        |> Map.ofList

                    let mutable callableTypesByContract =
                        callableTypes
                        |> List.map (fun (typeId, _, contract) -> contract, typeId)
                        |> Map.ofList

                    let generatedTypes = ResizeArray<HirTypeDefinition>()

                    let symbolicTypes =
                        (hir.TypeTemplates
                         |> List.collect (fun template ->
                             template.Definition.TypeId :: (template.Parameters |> List.map _.TypeId)))
                        @ (hir.FunctionTemplates
                           |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                        @ (importedHirTemplates
                           |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                        @ (hir.TypeAliases
                           |> List.collect (fun alias -> alias.Parameters |> List.map _.TypeId))
                        @ (hir.Conformances
                           |> List.collect (fun conformance -> conformance.Parameters |> List.map _.TypeId))
                        @ (hir.Interfaces
                           |> List.collect (fun interface' ->
                               interface'.SelfTypeId
                               :: ((interface'.Parameters |> List.map _.TypeId)
                                   @ (interface'.Methods
                                      |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId)))))
                        |> Set.ofList

                    let fixedArrays =
                        Collections.Generic.Dictionary<TypeId, HirFixedArray>(
                            hir.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList
                        )

                    let fixedArraysByKey =
                        Collections.Generic.Dictionary<TypeId * uint64, TypeId>(
                            hir.FixedArrays
                            |> List.map (fun array -> (array.ElementTypeId, array.Length), array.TypeId)
                            |> Map.ofList
                        )

                    let generatedFixedArrays = ResizeArray<HirFixedArray>()

                    let typeTemplates =
                        hir.TypeTemplates
                        |> List.map (fun template -> template.Definition.TypeId, template)
                        |> Map.ofList

                    let closureFieldOwners =
                        [ for definition in hir.Types do
                              for field in definition.Fields @ (definition.Cases |> List.collect _.Fields) do
                                  yield field.FieldId, definition.TypeId
                          for template in hir.TypeTemplates do
                              for field in
                                  template.Definition.Fields
                                  @ (template.Definition.Cases |> List.collect _.Fields) do
                                  yield field.FieldId, template.Definition.TypeId
                          for application in hir.TypeApplications do
                              for _, field in application.FieldIds do
                                  yield field, application.TypeId ]
                        |> Map.ofList

                    let closedTypeApplications = Collections.Generic.HashSet<TypeId>()

                    let concreteTypes = Collections.Generic.Dictionary<TypeId, bool>()
                    let mutable concreteTypeWork = 0L

                    let isConcreteType root =
                        let active = Collections.Generic.HashSet<TypeId>()
                        let pending = Collections.Generic.Stack<TypeId * bool>()
                        pending.Push(root, false)

                        while pending.Count > 0 do
                            concreteTypeWork <- concreteTypeWork + 1L

                            if concreteTypeWork > 1048576L then
                                invalidOp "BND001 source-free type concreteness exceeds the admitted work budget"

                            let typeId, expanded = pending.Pop()

                            if concreteTypes.ContainsKey typeId then
                                ()
                            elif symbolicTypes.Contains typeId then
                                concreteTypes[typeId] <- false
                            elif expanded then
                                active.Remove typeId |> ignore

                                let children =
                                    match
                                        Map.tryFind typeId callableTypesById,
                                        Map.tryFind typeId typeApplications,
                                        fixedArrays.TryGetValue typeId
                                    with
                                    | Some(_, contract), _, _ ->
                                        contract.ParameterTypes
                                        @ [ contract.ResultType ]
                                        @ (contract.FailureType |> Option.toList)
                                    | None, Some application, _ -> application.Arguments
                                    | None, None, (true, array) -> [ array.ElementTypeId ]
                                    | _ -> []

                                concreteTypeWork <- concreteTypeWork + int64 children.Length

                                if concreteTypeWork > 1048576L then
                                    invalidOp "BND001 source-free type concreteness exceeds the admitted work budget"

                                concreteTypes[typeId] <- children |> List.forall (fun child -> concreteTypes[child])
                            elif active.Add typeId then
                                let children =
                                    match
                                        Map.tryFind typeId callableTypesById,
                                        Map.tryFind typeId typeApplications,
                                        fixedArrays.TryGetValue typeId
                                    with
                                    | Some(_, contract), _, _ ->
                                        contract.ParameterTypes
                                        @ [ contract.ResultType ]
                                        @ (contract.FailureType |> Option.toList)
                                    | None, Some application, _ -> application.Arguments
                                    | None, None, (true, array) -> [ array.ElementTypeId ]
                                    | _ -> []

                                pending.Push(typeId, true)

                                for child in List.rev children do
                                    if not (concreteTypes.ContainsKey child) then
                                        pending.Push(child, false)
                            else
                                concreteTypes[typeId] <- false

                        concreteTypes[root]

                    let mutable normalizeAssociated: bool -> TypeId -> TypeId list -> TypeId option =
                        fun _ _ _ -> None

                    let rec substituteType concrete substitution root =
                        let resolved = Collections.Generic.Dictionary<TypeId, TypeId>()
                        let active = Collections.Generic.HashSet<TypeId>()
                        let pending = Collections.Generic.Stack<TypeId * bool>()
                        pending.Push(root, false)

                        let value typeId =
                            match resolved.TryGetValue typeId with
                            | true, replacement -> replacement
                            | false, _ -> typeId

                        while pending.Count > 0 do
                            let typeId, expanded = pending.Pop()

                            match Map.tryFind typeId substitution with
                            | Some replacement -> resolved[typeId] <- replacement
                            | None when resolved.ContainsKey typeId -> ()
                            | None when expanded ->
                                active.Remove typeId |> ignore

                                match
                                    Map.tryFind typeId callableTypesById,
                                    Map.tryFind typeId typeApplications,
                                    fixedArrays.TryGetValue typeId
                                with
                                | Some(definition, contract), _, _ ->
                                    let replacement =
                                        { contract with
                                            ParameterTypes = contract.ParameterTypes |> List.map value
                                            ResultType = value contract.ResultType
                                            FailureType = contract.FailureType |> Option.map value }

                                    match Map.tryFind replacement callableTypesByContract with
                                    | Some typeId -> resolved[definition.TypeId] <- typeId
                                    | None when replacement = contract ->
                                        resolved[definition.TypeId] <- definition.TypeId
                                    | None ->
                                        let typeId, next = SemanticContext.addType applicationContext
                                        applicationContext <- next

                                        let generated =
                                            { definition with
                                                TypeId = typeId
                                                Kind = HirCallable replacement }

                                        callableTypesById <-
                                            Map.add typeId (generated, replacement) callableTypesById

                                        callableTypesByContract <- Map.add replacement typeId callableTypesByContract
                                        generatedTypes.Add generated
                                        resolved[definition.TypeId] <- typeId
                                | None, None, (false, _) -> resolved[typeId] <- typeId
                                | None, None, (true, array) ->
                                    let element = value array.ElementTypeId

                                    match fixedArraysByKey.TryGetValue((element, array.Length)) with
                                    | true, replacement -> resolved[typeId] <- replacement
                                    | _ when element = array.ElementTypeId -> resolved[typeId] <- typeId
                                    | _ ->
                                        let replacement, next = SemanticContext.addType applicationContext
                                        applicationContext <- next

                                        let generated: HirFixedArray =
                                            { TypeId = replacement
                                              ElementTypeId = element
                                              Length = array.Length }

                                        fixedArrays.Add(replacement, generated)
                                        fixedArraysByKey.Add((element, array.Length), replacement)
                                        generatedFixedArrays.Add generated
                                        resolved[typeId] <- replacement
                                | None, Some application, _ ->
                                    let arguments = application.Arguments |> List.map value

                                    match
                                        normalizeAssociated concrete application.TemplateTypeId arguments,
                                        Map.tryFind (application.TemplateTypeId, arguments) typeApplicationsByKey
                                    with
                                    | Some replacement, _ -> resolved[typeId] <- replacement
                                    | None, Some replacement ->
                                        resolved[typeId] <- replacement.TypeId

                                        match Map.tryFind application.TemplateTypeId typeTemplates with
                                        | Some template when
                                            template.Parameters.Length = arguments.Length
                                            && closedTypeApplications.Add replacement.TypeId
                                            ->
                                            let fieldSubstitution =
                                                List.zip template.Parameters arguments
                                                |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                                                |> Map.ofList

                                            (template.Definition.Fields
                                             @ (template.Definition.Cases |> List.collect _.Fields))
                                            |> List.iter (fun field ->
                                                substituteType concrete fieldSubstitution field.Type |> ignore)
                                        | _ -> ()
                                    | None, None when arguments = application.Arguments -> resolved[typeId] <- typeId
                                    | None, None ->
                                        let replacement, next = SemanticContext.addType applicationContext
                                        applicationContext <- next

                                        let fields =
                                            application.FieldIds
                                            |> List.map (fun (template, _) ->
                                                let field, next = SemanticContext.addField applicationContext
                                                applicationContext <- next
                                                template, field)

                                        let cases =
                                            application.CaseIds
                                            |> List.map (fun (template, _) ->
                                                let case', next = SemanticContext.addCase applicationContext
                                                applicationContext <- next
                                                template, case')

                                        let generated: HirTypeApplication =
                                            { TypeId = replacement
                                              TemplateTypeId = application.TemplateTypeId
                                              Arguments = arguments
                                              FieldIds = fields
                                              CaseIds = cases
                                              Concrete = arguments |> List.forall isConcreteType }

                                        typeApplications <- Map.add replacement generated typeApplications

                                        typeApplicationsByKey <-
                                            Map.add
                                                (application.TemplateTypeId, arguments)
                                                generated
                                                typeApplicationsByKey

                                        generatedTypeApplications.Add generated
                                        resolved[typeId] <- replacement

                                        match Map.tryFind application.TemplateTypeId typeTemplates with
                                        | Some template when
                                            template.Parameters.Length = arguments.Length
                                            && closedTypeApplications.Add replacement
                                            ->
                                            let fieldSubstitution =
                                                List.zip template.Parameters arguments
                                                |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                                                |> Map.ofList

                                            (template.Definition.Fields
                                             @ (template.Definition.Cases |> List.collect _.Fields))
                                            |> List.iter (fun field ->
                                                substituteType concrete fieldSubstitution field.Type |> ignore)
                                        | _ -> ()
                            | None when active.Add typeId ->
                                pending.Push(typeId, true)

                                match
                                    Map.tryFind typeId callableTypesById,
                                    Map.tryFind typeId typeApplications,
                                    fixedArrays.TryGetValue typeId
                                with
                                | Some(_, contract), _, _ ->
                                    [ yield! contract.ParameterTypes
                                      yield contract.ResultType
                                      yield! contract.FailureType |> Option.toList ]
                                    |> List.rev
                                    |> List.iter (fun dependency -> pending.Push(dependency, false))
                                | None, Some application, _ ->
                                    application.Arguments
                                    |> List.rev
                                    |> List.iter (fun dependency -> pending.Push(dependency, false))
                                | None, None, (true, array) -> pending.Push(array.ElementTypeId, false)
                                | _ -> ()
                            | None -> resolved[typeId] <- typeId

                        value root

                    for application in hir.TypeApplications do
                        match Map.tryFind application.TemplateTypeId typeTemplates with
                        | Some template when template.Parameters.Length = application.Arguments.Length ->
                            let substitution =
                                List.zip template.Parameters application.Arguments
                                |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                                |> Map.ofList

                            (template.Definition.Fields
                             @ (template.Definition.Cases |> List.collect _.Fields))
                            |> List.iter (fun field ->
                                substituteType application.Concrete substitution field.Type |> ignore)
                        | _ -> ()

                    let pending = Collections.Generic.Queue<HirFunctionApplication>()
                    let byId = Collections.Generic.Dictionary<FunctionId, HirFunctionApplication>()

                    let usedFunctions =
                        Collections.Generic.HashSet<FunctionId>(
                            (hir.Bodies |> List.map _.FunctionId)
                            @ (hir.FunctionTemplates |> List.map _.Body.FunctionId)
                            @ (hir.ImportedFunctions |> List.map _.FunctionId)
                            @ (importedHirTemplates |> List.map _.Body.FunctionId)
                        )

                    let usedBodies =
                        Collections.Generic.HashSet<BodyId>(
                            (hir.Bodies |> List.map _.BodyId)
                            @ (hir.FunctionTemplates |> List.map _.Body.BodyId)
                            @ (importedHirTemplates |> List.map _.Body.BodyId)
                        )

                    let rec allocateApplication () =
                        let functionId, next = SemanticContext.addFunction applicationContext
                        applicationContext <- next
                        let bodyId, next = SemanticContext.addBody applicationContext
                        applicationContext <- next

                        if usedFunctions.Add functionId && usedBodies.Add bodyId then
                            functionId, bodyId
                        else
                            allocateApplication ()

                    let byKey =
                        Collections.Generic.Dictionary<FunctionId * TypeId list, HirFunctionApplication>()

                    let applicationAliases = Collections.Generic.Dictionary<FunctionId, FunctionId>()

                    for application in importedHirApplications @ hir.FunctionApplications do
                        let key = application.TemplateFunctionId, application.Arguments

                        match byKey.TryGetValue key with
                        | true, existing -> applicationAliases[application.FunctionId] <- existing.FunctionId
                        | false, _ ->
                            let originalFunctionId = application.FunctionId

                            let application =
                                if
                                    usedFunctions.Contains application.FunctionId
                                    || usedBodies.Contains application.BodyId
                                then
                                    let functionId, bodyId = allocateApplication ()

                                    { application with
                                        FunctionId = functionId
                                        BodyId = bodyId }
                                else
                                    usedFunctions.Add application.FunctionId |> ignore
                                    usedBodies.Add application.BodyId |> ignore
                                    application

                            if application.FunctionId <> originalFunctionId then
                                applicationAliases[originalFunctionId] <- application.FunctionId

                            pending.Enqueue application
                            byId[application.FunctionId] <- application
                            byKey[key] <- application

                    let rec canonicalFunction functionId =
                        match applicationAliases.TryGetValue functionId with
                        | true, canonical when canonical <> functionId -> canonicalFunction canonical
                        | false, _ -> functionId
                        | _ -> functionId

                    let failure =
                        function
                        | HirFailureFrom target -> HirFailureFrom(canonicalFunction target)
                        | HirFailureIdentity -> HirFailureIdentity

                    let callFailure =
                        function
                        | HirPropagate conversion -> HirPropagate(failure conversion)
                        | HirCapture -> HirCapture

                    let rec expression (value: HirExpression) =
                        let many = List.map expression

                        let kind =
                            match value.Kind with
                            | HirFunctionAddress target -> HirFunctionAddress(canonicalFunction target)
                            | HirCall(target, failureType, edge, arguments) ->
                                HirCall(
                                    canonicalFunction target,
                                    failureType,
                                    Option.map callFailure edge,
                                    many arguments
                                )
                            | HirCallableCall(callable, failureType, edge, arguments) ->
                                HirCallableCall(
                                    expression callable,
                                    failureType,
                                    Option.map callFailure edge,
                                    many arguments
                                )
                            | HirClosedThunk(target, captures, result, failureType) ->
                                HirClosedThunk(
                                    canonicalFunction target,
                                    captures |> List.map (fun (field, capture) -> field, expression capture),
                                    result,
                                    failureType
                                )
                            | HirBoxCreate(payload, edge, arguments) ->
                                HirBoxCreate(payload, callFailure edge, many arguments)
                            | HirListReserve(receiver, additional, edge) ->
                                HirListReserve(expression receiver, expression additional, callFailure edge)
                            | HirListAdd(small, receiver, added, rejected, valueField, errorField, edge) ->
                                HirListAdd(
                                    small,
                                    expression receiver,
                                    expression added,
                                    rejected,
                                    valueField,
                                    errorField,
                                    callFailure edge
                                )
                            | HirSmallListSet(receiver, index, added, rejected, valueField, errorField, edge) ->
                                HirSmallListSet(
                                    expression receiver,
                                    expression index,
                                    expression added,
                                    rejected,
                                    valueField,
                                    errorField,
                                    callFailure edge
                                )
                            | HirInterfaceCall(subject,
                                               interfaceId,
                                               target,
                                               failureType,
                                               edge,
                                               arguments,
                                               interfaceArguments) ->
                                HirInterfaceCall(
                                    subject,
                                    interfaceId,
                                    canonicalFunction target,
                                    failureType,
                                    Option.map callFailure edge,
                                    many arguments,
                                    interfaceArguments
                                )
                            | HirTransfer(retires, cleanup, nested) ->
                                HirTransfer(retires, cleanup, expression nested)
                            | HirPass(index, mode, retires, cleanup, nested) ->
                                HirPass(index, mode, retires, cleanup, expression nested)
                            | HirOpaquePack(typeId, nested) -> HirOpaquePack(typeId, expression nested)
                            | HirErasedPack(typeId, interfaceId, nested) ->
                                HirErasedPack(typeId, interfaceId, expression nested)
                            | HirUnary(operation, nested) -> HirUnary(operation, expression nested)
                            | HirBinary(left, operation, right) ->
                                HirBinary(expression left, operation, expression right)
                            | HirProduct(typeId, fields) ->
                                HirProduct(
                                    typeId,
                                    fields |> List.map (fun (field, nested) -> field, expression nested)
                                )
                            | HirFixedArray values -> HirFixedArray(many values)
                            | HirFixedArrayRepeat(nested, length) -> HirFixedArrayRepeat(expression nested, length)
                            | HirField(receiver, field) -> HirField(expression receiver, field)
                            | HirSumCase(typeId, caseId, values) -> HirSumCase(typeId, caseId, many values)
                            | HirMatch(subject, subjectLocal, arms, resultLocal) ->
                                HirMatch(
                                    expression subject,
                                    subjectLocal,
                                    arms
                                    |> List.map (fun arm ->
                                        { arm with
                                            Condition = Option.map expression arm.Condition
                                            Value = expression arm.Value }),
                                    resultLocal
                                )
                            | HirIs(subject, subjectLocal, pattern, resultLocal) ->
                                HirIs(expression subject, subjectLocal, pattern, resultLocal)
                            | HirFail(local, nested, failureType, edge) ->
                                HirFail(local, expression nested, failureType, callFailure edge)
                            | HirCatch(nested, local, handler, resultLocal) ->
                                HirCatch(expression nested, local, expression handler, resultLocal)
                            | HirAttempt(nested, success, failed, payload, result) ->
                                HirAttempt(expression nested, success, failed, payload, result)
                            | HirTryResult(nested,
                                           success,
                                           successField,
                                           failed,
                                           failedField,
                                           payload,
                                           failureType,
                                           edge) ->
                                HirTryResult(
                                    expression nested,
                                    success,
                                    successField,
                                    failed,
                                    failedField,
                                    payload,
                                    failureType,
                                    callFailure edge
                                )
                            | HirAwait(site, nested) ->
                                let site =
                                    match site with
                                    | ExplicitAwait -> ExplicitAwait
                                    | AwaitForProtocol target -> AwaitForProtocol(canonicalFunction target)

                                HirAwait(site, expression nested)
                            | other -> other

                        { value with Kind = kind }

                    let rec statement =
                        function
                        | HirLocalDeclaration(local, mutable', value, origin) ->
                            HirLocalDeclaration(local, mutable', expression value, origin)
                        | HirAssignment(local, value, origin) -> HirAssignment(local, expression value, origin)
                        | HirFieldAssignment(target, value, origin) ->
                            HirFieldAssignment(expression target, expression value, origin)
                        | HirExpressionStatement(value, origin) -> HirExpressionStatement(expression value, origin)
                        | HirReturn(local, value, origin) -> HirReturn(local, expression value, origin)
                        | HirIf(condition, yes, no, origin) ->
                            HirIf(expression condition, List.map statement yes, List.map statement no, origin)
                        | HirWhile(condition, body, origin) ->
                            HirWhile(expression condition, List.map statement body, origin)
                        | HirLoop(body, origin) -> HirLoop(List.map statement body, origin)
                        | HirDefer(cleanup, target, captures, origin) ->
                            HirDefer(cleanup, canonicalFunction target, captures, origin)
                        | HirUse(cleanup, local, target, value, origin) ->
                            let target =
                                match target with
                                | StaticCleanupTarget target -> StaticCleanupTarget(canonicalFunction target)
                                | CallableEnvironmentCleanupTarget typeId -> CallableEnvironmentCleanupTarget typeId

                            HirUse(cleanup, local, target, expression value, origin)
                        | HirAwaitFor(body, origin) -> HirAwaitFor(List.map statement body, origin)
                        | HirBlock(body, origin) -> HirBlock(List.map statement body, origin)
                        | other -> other

                    let body (value: HirBody) =
                        { value with
                            Statements = List.map statement value.Statements
                            TakeFailureDispositions =
                                value.TakeFailureDispositions
                                |> List.map (fun (index, dispositions) ->
                                    index,
                                    dispositions
                                    |> List.map (function
                                        | Discharged target -> Discharged(canonicalFunction target)
                                        | Committed target -> Committed(canonicalFunction target)
                                        | disposition -> disposition)) }

                    let importedHirTemplates =
                        importedHirTemplates
                        |> List.map (fun template ->
                            { template with
                                Body = body template.Body })

                    let hir =
                        { hir with
                            Bodies = List.map body hir.Bodies
                            FunctionTemplates =
                                hir.FunctionTemplates
                                |> List.map (fun template ->
                                    { template with
                                        Body = body template.Body })
                            Conformances =
                                hir.Conformances
                                |> List.map (fun conformance ->
                                    { conformance with
                                        MethodBindings =
                                            conformance.MethodBindings
                                            |> List.map (fun (slot, target) ->
                                                canonicalFunction slot, canonicalFunction target) })
                            OpaqueInterfaces =
                                hir.OpaqueInterfaces
                                |> List.map (fun opaque ->
                                    { opaque with
                                        FunctionId = canonicalFunction opaque.FunctionId }) }

                    let templatesById =
                        importedHirTemplates @ hir.FunctionTemplates
                        |> List.map (fun template -> template.Body.FunctionId, template)
                        |> Map.ofList

                    let ensureApplication template arguments concrete (seed: HirFunctionApplication option) =
                        let key = template, arguments

                        match byKey.TryGetValue key with
                        | true, existing when concrete && not existing.Concrete ->
                            seed
                            |> Option.filter (fun application ->
                                application.TemplateFunctionId = template && application.Arguments = arguments)
                            |> Option.iter (fun application ->
                                applicationAliases[application.FunctionId] <- existing.FunctionId)

                            let upgraded = { existing with Concrete = true }
                            byKey[key] <- upgraded
                            byId[existing.FunctionId] <- upgraded
                            pending.Enqueue upgraded
                            upgraded
                        | true, existing ->
                            seed
                            |> Option.filter (fun application ->
                                application.TemplateFunctionId = template && application.Arguments = arguments)
                            |> Option.iter (fun application ->
                                applicationAliases[application.FunctionId] <- existing.FunctionId)

                            existing
                        | false, _ ->
                            let functionId, bodyId = allocateApplication ()

                            let application: HirFunctionApplication =
                                match seed with
                                | Some existing ->
                                    { existing with
                                        FunctionId = functionId
                                        BodyId = bodyId
                                        Arguments = arguments
                                        Concrete = concrete }
                                | None ->
                                    { FunctionId = functionId
                                      BodyId = bodyId
                                      TemplateFunctionId = template
                                      ConcurrencyPrimitive =
                                        Map.tryFind template templatesById
                                        |> Option.bind (fun template -> template.Body.ConcurrencyPrimitive)
                                      Effects =
                                        Map.tryFind template templatesById
                                        |> Option.map (fun template -> template.Body.Effects)
                                        |> Option.defaultValue Set.empty
                                      Blocking =
                                        Map.tryFind template templatesById
                                        |> Option.map (fun template -> template.Body.Blocking)
                                        |> Option.defaultValue BlockingUnknown
                                      Arguments = arguments
                                      GenerativeDomain =
                                        Map.tryFind template templatesById
                                        |> Option.bind (fun template ->
                                            template.GenerativeParameter
                                            |> Option.bind (fun parameter ->
                                                template.Parameters
                                                |> List.tryFindIndex (fun candidate ->
                                                    candidate.TypeId = parameter)
                                                |> Option.map (fun index -> arguments[index])))
                                      LocalIds = []
                                      Concrete = concrete }

                            byId.Add(functionId, application)
                            byKey.Add(key, application)
                            pending.Enqueue application
                            application

                    let constructorsById =
                        hir.TypeConstructors
                        |> List.map (fun constructor -> constructor.TypeId, constructor)
                        |> Map.ofList

                    let hirTypesById =
                        hir.Types
                        |> List.map (fun definition -> definition.TypeId, definition)
                        |> Map.ofList

                    let sameCallableShape (left: CallableContract) (right: CallableContract) =
                        left.UnsafeCallerObligation = right.UnsafeCallerObligation
                        && left.Scoped = right.Scoped
                        && left.Escaping = right.Escaping
                        && left.NoAlloc = right.NoAlloc
                        && left.NonBlocking = right.NonBlocking
                        && left.Effects = right.Effects
                        && left.Blocking = right.Blocking
                        && left.NoPanic = right.NoPanic
                        && left.NoTrap = right.NoTrap
                        && left.Invocation = right.Invocation
                        && left.ParameterModes = right.ParameterModes
                        && left.ParameterTypes.Length = right.ParameterTypes.Length
                        && left.FailureType.IsSome = right.FailureType.IsSome
                        && left.Execution = right.Execution

                    let mutable conformanceMatchWork = 0

                    let chargeConformanceMatch () =
                        conformanceMatchWork <- conformanceMatchWork + 1

                        if conformanceMatchWork > 1048576 then
                            invalidOp "BND001 source-free conformance matching exceeds the admitted work budget"

                    let conformanceMatchChildren expected found =
                        match
                            Map.tryFind expected constructorsById,
                            Map.tryFind found constructorsById,
                            Map.tryFind expected typeApplications,
                            Map.tryFind found typeApplications
                        with
                        | Some left, Some right, _, _ when
                            left.TemplateTypeId = right.TemplateTypeId
                            && left.Arguments.Length = right.Arguments.Length
                            ->
                            let pairs = List.zip left.Arguments right.Arguments

                            if
                                pairs
                                |> List.forall (function
                                    | None, None
                                    | Some _, Some _ -> true
                                    | _ -> false)
                            then
                                pairs
                                |> List.choose (function
                                    | Some left, Some right -> Some(left, right)
                                    | _ -> None)
                                |> Some
                            else
                                None
                        | _, _, Some left, Some right when
                            left.TemplateTypeId = right.TemplateTypeId
                            && left.Arguments.Length = right.Arguments.Length
                            ->
                            Some(List.zip left.Arguments right.Arguments)
                        | _ ->
                            match
                                Map.tryFind expected callableTypesById,
                                Map.tryFind found callableTypesById,
                                Map.tryFind expected hirTypesById,
                                Map.tryFind found hirTypesById,
                                fixedArrays.TryGetValue expected,
                                fixedArrays.TryGetValue found
                            with
                            | Some(_, left), Some(_, right), _, _, _, _ when sameCallableShape left right ->
                                Some(
                                    (left.ResultType, right.ResultType)
                                    :: (List.zip left.ParameterTypes right.ParameterTypes)
                                    @ (List.zip
                                        (left.FailureType |> Option.toList)
                                        (right.FailureType |> Option.toList))
                                )
                            | _, _, Some { Kind = HirTuple left }, Some { Kind = HirTuple right }, _, _ when
                                left.Length = right.Length
                                ->
                                Some(List.zip left right)
                            | _, _, _, _, (true, left), (true, right) when left.Length = right.Length ->
                                Some [ left.ElementTypeId, right.ElementTypeId ]
                            | _ -> None

                    let matchConformanceHead
                        (conformance: SemanticConformance)
                        actual
                        (actualInterfaceArguments: TypeId list)
                        =
                        let parameters = conformance.Parameters |> List.map _.TypeId |> Set.ofList

                        if conformance.InterfaceArguments.Length <> actualInterfaceArguments.Length then
                            None
                        else
                            SemanticTypeGraph.tryMatchPairs
                                chargeConformanceMatch
                                parameters
                                conformanceMatchChildren
                                (List.zip
                                    (conformance.TargetTypeId :: conformance.InterfaceArguments)
                                    (actual :: actualInterfaceArguments))
                            |> Option.filter (fun bindings ->
                                conformance.Parameters
                                |> List.forall (fun parameter -> bindings.ContainsKey parameter.TypeId))

                    let matchConformance (conformance: SemanticConformance) actual actualInterfaceArguments =
                        let requirements bindings (constraints: SemanticConstraint list) =
                            constraints
                            |> List.map (fun value ->
                                substituteType false bindings value.Subject,
                                value.InterfaceId,
                                value.Arguments |> List.map (substituteType false bindings))

                        let candidates (subject, interfaceId, arguments) =
                            program.Module.Conformances
                            |> List.filter (fun value -> value.InterfaceId = interfaceId)
                            |> List.choose (fun candidate ->
                                matchConformanceHead candidate subject arguments
                                |> Option.map (fun bindings ->
                                    candidate.ConformanceId,
                                    candidate.ParentConformanceId,
                                    requirements bindings candidate.Constraints))

                        matchConformanceHead conformance actual actualInterfaceArguments
                        |> Option.filter (fun bindings ->
                            Specialization.provesPrerequisites
                                (fun _ -> false)
                                candidates
                                (requirements bindings conformance.Constraints))

                    let associatedSlots =
                        program.Module.Interfaces
                        |> List.collect (fun interface' ->
                            interface'.AssociatedTypes
                            |> List.map (fun (name, slot, _) -> slot, (interface', name)))
                        |> Map.ofList

                    let activeAssociated = Collections.Generic.HashSet<TypeId * TypeId list>()

                    normalizeAssociated <-
                        fun concrete slot arguments ->
                            match Map.tryFind slot associatedSlots, arguments with
                            | Some(interface', name), subject :: interfaceArguments when
                                activeAssociated.Add(slot, arguments)
                                ->
                                try
                                    let matching =
                                        program.Module.Conformances
                                        |> List.filter (fun conformance ->
                                            conformance.InterfaceId = interface'.InterfaceId)
                                        |> List.choose (fun conformance ->
                                            matchConformance conformance subject interfaceArguments
                                            |> Option.map (fun bindings ->
                                                conformance.ConformanceId, (conformance, bindings)))
                                        |> Map.ofList

                                    Specialization.selectMostSpecific
                                        (fun id ->
                                            matching |> Map.tryFind id |> Option.bind (fst >> _.ParentConformanceId))
                                        (matching |> Map.keys |> Seq.toList)
                                    |> Option.bind (fun id -> Map.tryFind id matching)
                                    |> Option.bind (fun (conformance, bindings) ->
                                        conformance.AssociatedTypes
                                        |> List.tryFind (fst >> (=) name)
                                        |> Option.map (snd >> substituteType concrete bindings))
                                finally
                                    activeAssociated.Remove(slot, arguments) |> ignore
                            | _ -> None

                    while pending.Count > 0 do
                        let outer = pending.Dequeue()

                        match Map.tryFind outer.TemplateFunctionId templatesById with
                        | None -> ()
                        | Some template when outer.Arguments.Length = template.Parameters.Length ->
                            let substitution =
                                List.zip template.Parameters outer.Arguments
                                |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                                |> Map.ofList

                            Hir.bodyTypes template.Body
                            |> List.iter (substituteType outer.Concrete substitution >> ignore)

                            Hir.bodyClosureFields template.Body
                            |> List.choose (fun field -> Map.tryFind field closureFieldOwners)
                            |> List.iter (substituteType outer.Concrete substitution >> ignore)

                            for target in Hir.bodyCallTargets template.Body do
                                match byId.TryGetValue target with
                                | true, nested ->
                                    let arguments =
                                        nested.Arguments |> List.map (substituteType outer.Concrete substitution)

                                    let key = nested.TemplateFunctionId, arguments

                                    let concrete = arguments |> List.forall isConcreteType

                                    match byKey.TryGetValue key with
                                    | true, existing when concrete && not existing.Concrete ->
                                        let upgraded = { existing with Concrete = true }
                                        byKey[key] <- upgraded
                                        byId[existing.FunctionId] <- upgraded
                                        pending.Enqueue upgraded
                                    | false, _ ->
                                        let functionId, bodyId = allocateApplication ()

                                        let application =
                                            { nested with
                                                FunctionId = functionId
                                                BodyId = bodyId
                                                Arguments = arguments
                                                Concrete = concrete }

                                        byId.Add(functionId, application)
                                        byKey.Add(key, application)
                                        pending.Enqueue application
                                    | true, _ -> ()
                                | _ ->
                                    match Map.tryFind target templatesById with
                                    | Some nestedTemplate ->
                                        let arguments =
                                            nestedTemplate.Parameters
                                            |> List.map (fun parameter ->
                                                substituteType outer.Concrete substitution parameter.TypeId)

                                        let key = target, arguments

                                        let concrete = arguments |> List.forall isConcreteType

                                        match byKey.TryGetValue key with
                                        | true, existing when concrete && not existing.Concrete ->
                                            let upgraded = { existing with Concrete = true }
                                            byKey[key] <- upgraded
                                            byId[existing.FunctionId] <- upgraded
                                            pending.Enqueue upgraded
                                        | false, _ ->
                                            let functionId, bodyId = allocateApplication ()

                                            let application: HirFunctionApplication =
                                                { FunctionId = functionId
                                                  BodyId = bodyId
                                                  TemplateFunctionId = target
                                                  ConcurrencyPrimitive =
                                                    Map.tryFind target templatesById
                                                    |> Option.bind (fun template ->
                                                        template.Body.ConcurrencyPrimitive)
                                                  Effects = nestedTemplate.Body.Effects
                                                  Blocking = nestedTemplate.Body.Blocking
                                                  Arguments = arguments
                                                  GenerativeDomain =
                                                    nestedTemplate.GenerativeParameter
                                                    |> Option.bind (fun parameter ->
                                                        nestedTemplate.Parameters
                                                        |> List.tryFindIndex (fun candidate ->
                                                            candidate.TypeId = parameter)
                                                        |> Option.map (fun index -> arguments[index]))
                                                  LocalIds = []
                                                  Concrete = concrete }

                                            byId.Add(functionId, application)
                                            byKey.Add(key, application)
                                            pending.Enqueue application
                                        | _ -> ()
                                    | None -> ()

                            for subject, interfaceId, interfaceArguments, slot in
                                Hir.bodyInterfaceCalls template.Body do
                                let templateSlot, methodArguments =
                                    match byId.TryGetValue slot with
                                    | true, application ->
                                        let arguments =
                                            application.Arguments
                                            |> List.map (substituteType outer.Concrete substitution)

                                        let concrete = arguments |> List.forall isConcreteType

                                        ensureApplication
                                            application.TemplateFunctionId
                                            arguments
                                            concrete
                                            (Some application)
                                        |> ignore

                                        application.TemplateFunctionId, arguments
                                    | _ -> slot, []

                                let actualSubject = substituteType outer.Concrete substitution subject

                                let actualInterfaceArguments =
                                    interfaceArguments |> List.map (substituteType outer.Concrete substitution)

                                program.Module.Conformances
                                |> List.choose (fun conformance ->
                                    if conformance.InterfaceId = interfaceId then
                                        matchConformance conformance actualSubject actualInterfaceArguments
                                        |> Option.map (fun bindings -> conformance, bindings)
                                    else
                                        None)
                                |> List.iter (fun (conformance, bindings) ->
                                    conformance.MethodBindings
                                    |> List.tryFind (fst >> (=) templateSlot)
                                    |> Option.iter (fun (_, target) ->
                                        let target, arguments =
                                            match byId.TryGetValue target with
                                            | true, application ->
                                                let method' =
                                                    program.Module.Interfaces
                                                    |> List.find (fun value -> value.InterfaceId = interfaceId)
                                                    |> _.Methods
                                                    |> List.find (fun value -> value.FunctionId = templateSlot)

                                                let bindings =
                                                    List.zip method'.GenericParameters methodArguments
                                                    |> List.fold
                                                        (fun state (parameter, argument) ->
                                                            Map.add parameter.TypeId argument state)
                                                        bindings

                                                application.TemplateFunctionId,
                                                application.Arguments
                                                |> List.map (substituteType outer.Concrete bindings)
                                            | _ ->
                                                target,
                                                (conformance.Parameters
                                                 |> List.map (fun parameter -> bindings[parameter.TypeId]))
                                                @ methodArguments

                                        let concrete = arguments |> List.forall isConcreteType

                                        if templatesById.ContainsKey target then
                                            ensureApplication target arguments concrete None |> ignore))
                        | Some _ -> ()

                    let applications =
                        byKey.Values
                        |> Seq.toList
                        |> List.map (fun application ->
                            match Map.tryFind application.TemplateFunctionId templatesById with
                            | Some template when application.LocalIds.IsEmpty ->
                                let localIds =
                                    Hir.bodyLocals template.Body
                                    |> List.map (fun source ->
                                        let target, next = SemanticContext.addLocal applicationContext
                                        applicationContext <- next
                                        source, target)

                                { application with LocalIds = localIds }
                            | _ -> application)

                    let typeApplications =
                        hir.TypeApplications @ (generatedTypeApplications |> Seq.toList)
                        |> List.map (fun application ->
                            { application with
                                Concrete = application.Arguments |> List.forall isConcreteType })

                    { hir with
                        Types = hir.Types @ (generatedTypes |> Seq.toList)
                        TypeApplications = typeApplications
                        Bodies = hir.Bodies
                        FunctionTemplates =
                            importedHirTemplates @ hir.FunctionTemplates
                            |> List.map (fun template ->
                                { template with
                                    Body = body template.Body })
                        FunctionApplications = applications
                        FixedArrays = hir.FixedArrays @ (generatedFixedArrays |> Seq.toList) }
                    |> Hir.extendPrimitiveAuthority
                    |> Result.mapError ConsumerVerification)
                |> Result.bind (
                    (if requireExecutable then
                         Hir.verify builtins
                     else
                         Hir.verifyLibrary builtins)
                    >> Result.mapError ConsumerVerification
                )
                |> Result.bind (fun hir ->
                    let generic = Pipeline.lower builtins hir

                    let localTypeNames =
                        (compiledBound.Value.Types |> List.map _.Name)
                        @ (compiledBound.Value.TypeTemplates |> List.map _.Definition.Name)
                        |> Set.ofList

                    let projectionBound =
                        { compiledBound.Value with
                            TypeTemplates =
                                ((importedTypeTemplates
                                  |> List.filter (fun template ->
                                      not (localTypeNames.Contains template.Definition.Name))
                                  |> List.map (fun template ->
                                      { template with
                                          Definition =
                                              { template.Definition with
                                                  Exported = false } }))
                                 @ compiledBound.Value.TypeTemplates)
                                |> List.distinctBy _.Definition.TypeId
                            TypeApplications =
                                ((importedTypeApplications |> List.filter _.Concrete)
                                 @ compiledBound.Value.TypeApplications)
                                |> List.distinctBy _.TypeId
                            FixedArrays =
                                (importedFixedArrays @ compiledBound.Value.FixedArrays)
                                |> List.distinctBy _.TypeId
                            ImportedFunctions = importedFunctions |> List.distinctBy _.FunctionId
                            ImportedFunctionTemplates =
                                projectionImportedFunctions
                                |> List.map _.Function
                                |> List.distinctBy _.FunctionId }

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
                        Abi.plan target mir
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
                                Backend.emitObjectWithAsyncAbiAnchors targetOverlay.AsyncAbiAnchors unit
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
                                        librarySymbols <- symbols

                                        Backend.emitLibraryObjectWithAsyncAbiAnchors
                                            symbols
                                            provided
                                            targetOverlay.AsyncAbiAnchors
                                            unit))
                        |> Result.mapError ConsumerVerification
                        |> Result.map (fun artifact ->
                            { Bound = compiledBound.Value
                              FunctionSymbols = librarySymbols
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
                              Artifact = artifact })))))

    let private querySourceFree work compute =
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

    let private compileSourceFreeModule requireExecutable package target fileId source requiredDeclarations dependency =
        let work =
            compilationWork System.Threading.CancellationToken.None QueryLimits.defaults

        querySourceFree work (fun () ->
            compileSourceFreeModules
                work
                None
                ""
                None
                None
                None
                requireExecutable
                package
                target
                fileId
                source
                [ requiredDeclarations, dependency ])

    let compileSourceFreeConsumer target fileId source requiredDeclarations dependency =
        compileSourceFreeModule true None target fileId source requiredDeclarations dependency

    let compilePublishedSourceFree target fileId source packages =
        let work =
            compilationWork System.Threading.CancellationToken.None QueryLimits.defaults

        match findLinker () with
        | None -> Error(ConsumerVerification "TOOL001 native linker was not found")
        | Some linker ->
            let rec load context dependencies remaining =
                match remaining with
                | [] -> Ok(List.rev dependencies)
                | (package, path, names) :: rest ->
                    loadLibraryDependency work localProjectionTrust package projectionCohort path context
                    |> Result.mapError consumerFailure
                    |> Result.bind (fun dependency ->
                        let declarationKeys =
                            Projection.declarations dependency.Bundle
                            |> List.map _.DeclarationKey
                            |> Set.ofList

                        let authenticatedKeys =
                            [ yield! AuthenticatedTypeIdentity.all |> List.map AuthenticatedTypeIdentity.stableKey
                              yield!
                                  AuthenticatedProtocolIdentity.all
                                  |> List.map AuthenticatedProtocolIdentity.stableKey ]
                            |> List.choose (StableKey.create >> Result.toOption)
                            |> List.filter declarationKeys.Contains
                            |> Set.ofList

                        let dependency =
                            { dependency with
                                AuthenticatedTypeKeys = authenticatedKeys }

                        let required =
                            Projection.declarations dependency.Bundle
                            |> List.filter (fun declaration -> names |> List.contains declaration.Name)
                            |> List.map _.DeclarationKey

                        load dependency.Context ((required, dependency) :: dependencies) rest)

            querySourceFree work (fun () ->
                load (SemanticContext.create ()) [] packages
                |> Result.bind (compileSourceFreeModules work None "" None None None true None target fileId source))

    let dependencyTarget target hash dependency =
        if not (Target.isAdmitted target) then
            Error(WrongTarget $"BKI502 target '{target.Triple}' is not admitted")
        else
            Projection.loadTarget hash target.Triple dependency.Bundle
            |> Result.bind (fun overlay ->
                if overlay.PointerBits <> 64 then
                    Error(VerificationFailed "BKI219 target pointer width disagrees with the admitted ABI")
                else
                    Ok overlay)

    let private createSessionWithPolicy cancellation limits manifestPath =
        match Target.admittedHost (), findLinker () with
        | Error problem, _ -> Error(UserDiagnostics [ projectDiagnostic Unsupported problem ])
        | _, None -> Error(InfrastructureFailure "TOOL001 native linker was not found")
        | Ok target, Some linker ->
            let toolchain = toolchainIdentity linker

            match Loader.loadWithPolicy cancellation limits manifestPath target "release" toolchain with
            | Ok snapshot -> Ok(CompilerSession(snapshot, QueryExecutor(limits), cancellation), Path.GetFullPath linker)
            | Error problems -> Error(projectFailure problems)

    let private createSession manifestPath =
        createSessionWithPolicy System.Threading.CancellationToken.None QueryLimits.defaults manifestPath

    let entryTypecheckRequest manifestPath (cancellation: System.Threading.CancellationToken) limits =
        if cancellation.IsCancellationRequested then
            Error CompilationCancelled
        else
            createSessionWithPolicy cancellation limits manifestPath
            |> Result.bind (fun (session, _) -> session.Diagnostics())

    let entryTypecheckLatest
        (requests: QueryRequests<Result<Diagnostic list, CompilerFailure>>)
        manifestPath
        cancellation
        =
        requests.Run(cancellation, fun token -> entryTypecheckRequest manifestPath token requests.Limits)
        |> CompilerFailure.ofQueryResult
        |> Result.bind id

    let codegenUnitRequest manifestPath (cancellation: System.Threading.CancellationToken) limits =
        if cancellation.IsCancellationRequested then
            Error CompilationCancelled
        else
            createSessionWithPolicy cancellation limits manifestPath
            |> Result.bind (fun (session, _) -> session.CodegenUnit())

    open SemanticServices

    let private semanticExplanationInSession subject (session: CompilerSession) =
        if not (SemanticExplanations.subjects.Contains subject) then
            Error(InfrastructureFailure $"SVC006 unknown explanation subject '{subject}'")
        else if not session.Snapshot.Dependencies.IsEmpty then
            Error(
                InfrastructureFailure
                    "SVC007 source dependency explanation is not yet connected; use the authenticated source-free contract service"
            )
        else
            match session.Explain subject with
            | Error(UserDiagnostics diagnostics) ->
                Ok(
                    SemanticExplanations.rejected
                        subject
                        (ContentHash.value session.Snapshot.Identity)
                        session.Snapshot.EntryPath
                        diagnostics
                )
            | result -> result

    let explainSourceFreeRequest subject (dependency: SourceFreeDependency) (queries: QueryExecutor) cancellation =
        let publicHash = Projection.publicContract dependency.Bundle
        let identity = ContentHash.value publicHash

        let query name compute fingerprint =
            queries.Evaluate(
                QueryKey.create $"{name}:{dependency.Cohort}:{identity}",
                cancellation,
                compute,
                fingerprint
            )
            |> CompilerFailure.ofQueryResult

        query
            $"SemanticExplanation:{subject}"
            (fun () ->
                if not (SemanticExplanations.subjects.Contains subject) then
                    Error(InfrastructureFailure $"SVC006 unknown explanation subject '{subject}'")
                else
                    query
                        "PublicContract"
                        (fun () ->
                            Ok(
                                Projection.declarations dependency.Bundle,
                                Projection.conformances dependency.Bundle,
                                Projection.fixedArrays dependency.Bundle
                            ))
                        (fun _ -> publicHash)
                    |> Result.bind (fun (declarations, conformances, arrays) ->
                        let hashes =
                            (declarations |> List.collect _.Relations)
                            @ (conformances
                               |> List.collect _.AssociatedItems
                               |> List.choose (function
                                   | _, AssociatedRelationContract hash -> Some hash
                                   | _ -> None))
                            |> List.distinct

                        let loaded =
                            hashes
                            |> List.fold
                                (fun result hash ->
                                    result
                                    |> Result.bind (fun relations ->
                                        query
                                            $"RelationSummary:{ContentHash.value hash}"
                                            (fun () ->
                                                Projection.relationSectionBytes hash dependency.Bundle
                                                |> Result.mapError (fun problem ->
                                                    InfrastructureFailure $"{problem}")
                                                |> Result.bind (fun bytes ->
                                                    queries.ChargeWork(
                                                        "imported-bytes",
                                                        queries.Limits.MaxImportedBytes,
                                                        int64 bytes
                                                    )
                                                    |> CompilerFailure.ofQueryResult)
                                                |> Result.bind (fun () ->
                                                    cancellation.ThrowIfCancellationRequested()

                                                    Projection.loadRelation hash dependency.Bundle
                                                    |> Result.mapError (fun problem ->
                                                        InfrastructureFailure $"{problem}")))
                                            _.Hash
                                        |> Result.map (fun relation -> relation :: relations)))
                                (Ok [])

                        loaded
                        |> Result.map (fun relations ->
                            SemanticExplanations.contracts
                                subject
                                identity
                                None
                                identity
                                declarations
                                (List.rev relations)
                                arrays
                                conformances)))
            (SemanticExplanations.renderJson >> ContentHash.ofString)

    let explainSourceFree subject dependency =
        explainSourceFreeRequest subject dependency (QueryExecutor()) System.Threading.CancellationToken.None

    let renderSemanticExplanation json report =
        if json then
            SemanticExplanations.renderJson report
        else
            SemanticExplanations.renderHuman report

    let semanticApiDifference beforeManifest afterManifest =
        createSession beforeManifest
        |> Result.bind (fun (before, _) ->
            createSession afterManifest
            |> Result.bind (fun (after, _) ->
                if
                    not before.Snapshot.Dependencies.IsEmpty
                    || not after.Snapshot.Dependencies.IsEmpty
                then
                    Error(InfrastructureFailure "SVC007 source dependency API comparison is not yet connected")
                else
                    before.PublicProjection()
                    |> Result.bind (fun left ->
                        after.PublicProjection()
                        |> Result.bind (fun right ->
                            if left.Package <> right.Package then
                                Error(
                                    InfrastructureFailure "SVC013 API comparison requires the same package identity"
                                )
                            else
                                after.Explain "api"
                                |> Result.bind (fun current ->
                                    before.Explain "api"
                                    |> Result.map (fun previous ->
                                        let explanations =
                                            current.Explanations @ previous.Explanations
                                            |> List.distinctBy _.SubjectIdentity
                                            |> List.map (fun value -> value.SubjectIdentity, value)
                                            |> Map.ofList

                                        let changes =
                                            Projection.semanticPackageDiff
                                                left.Declarations
                                                left.FixedArrays
                                                left.Conformances
                                                right.Declarations
                                                right.FixedArrays
                                                right.Conformances

                                        { current with
                                            Explanations =
                                                changes
                                                |> List.map (fun change ->
                                                    let key, consequence =
                                                        match change with
                                                        | Added key ->
                                                            key, "Public declaration or contract added."
                                                        | Removed key ->
                                                            key, "Public declaration or contract removed."
                                                        | Changed(key, categories) ->
                                                            key,
                                                            "Public contract changed: "
                                                            + String.concat ", " categories

                                                    let identity = StableKey.value key

                                                    let explanation =
                                                        Map.tryFind identity explanations
                                                        |> Option.defaultValue
                                                            { SubjectIdentity = identity
                                                              Name = identity
                                                              Truth = []
                                                              Cause = "canonical package contract comparison"
                                                              Witnesses = []
                                                              Consequence = consequence
                                                              UnsupportedReason =
                                                                Some
                                                                    "This view does not expand conformance or structural array contracts." }

                                                    { explanation with
                                                        Consequence = consequence
                                                        Truth =
                                                            (match change with
                                                             | Removed _ -> []
                                                             | _ -> explanation.Truth)
                                                            @ (previous.Explanations
                                                               |> List.tryFind (fun value ->
                                                                   value.SubjectIdentity = identity)
                                                               |> Option.map (fun value ->
                                                                   value.Truth
                                                                   |> List.map (fun fact ->
                                                                       { fact with
                                                                           Kind = "previous." + fact.Kind }))
                                                               |> Option.defaultValue []) }) }))))))

    let private semanticFacts operation (bound: BoundModule) borrowFacts =
        let builtins = SemanticContext.builtins bound.Context

        let builtinNames =
            BuiltinTypeIdentity.all
            |> List.map (fun (identity, name) -> BuiltinTypes.id builtins identity, name)
            |> Map.ofList

        let typeNames =
            bound.Types
            |> List.map (fun definition -> definition.TypeId, definition.Name)
            |> Map.ofList

        let typeName typeId =
            Map.tryFind typeId typeNames
            |> Option.orElseWith (fun () -> Map.tryFind typeId builtinNames)
            |> Option.defaultValue "application"

        let modeName =
            function
            | Look -> "Look"
            | Change -> "Change"
            | Take -> "Take"

        let roleName =
            function
            | Ordinary -> "Ordinary"
            | UsingCapability -> "UsingCapability"
            | StorageDestination -> "StorageDestination"

        let checkFacts () =
            [ { Kind = "check"
                Subject = bound.Name
                Properties =
                  [ "functions", string bound.Functions.Length
                    "types", string bound.Types.Length
                    "interfaces", string bound.Interfaces.Length
                    "conformances", string bound.Conformances.Length ] } ]

        let allocationFacts () =
            bound.Functions
            |> List.map (fun function' ->
                let destinations =
                    function'.Parameters
                    |> List.filter (_.Role >> (=) StorageDestination)
                    |> List.map _.Name

                { Kind = "allocation"
                  Subject = function'.Name
                  Properties =
                    [ "ceiling", if function'.NoAlloc then "noalloc" else "may-allocate"
                      "storage-destination",
                      if destinations.IsEmpty then
                          "none"
                      else
                          String.concat "," destinations ] })

        let iteratorFacts () =
            let iteratorIds =
                bound.Interfaces
                |> List.filter (_.Name >> (=) "Iterator")
                |> List.map _.InterfaceId
                |> Set.ofList

            bound.Conformances
            |> List.filter (_.InterfaceId >> iteratorIds.Contains)
            |> List.map (fun conformance ->
                { Kind = "iterator"
                  Subject = typeName conformance.TargetTypeId
                  Properties =
                    (conformance.AssociatedTypes
                     |> List.map (fun (name, value) -> name, typeName value))
                    @ (conformance.AssociatedRelations
                       |> List.map (fun (name, value) -> name, $"{value}"))
                    @ [ "selected-members", string conformance.MethodBindings.Length ] })

        let ownershipFacts () =
            let functions =
                bound.Functions
                |> List.map (fun function' ->
                    { Kind = "ownership"
                      Subject = function'.Name
                      Properties =
                        function'.Parameters
                        |> List.map (fun parameter ->
                            parameter.Name,
                            $"{modeName parameter.Mode};{roleName parameter.Role};{typeName parameter.Type}") })

            let owners =
                bound.Types
                |> List.choose (fun type' ->
                    let storageReclaim =
                        match type'.Kind with
                        | BoxType _
                        | ListType _
                        | SmallListType _
                        | OwnedArrayType _ -> true
                        | _ -> false

                    if type'.MoveOnlyRoot || type'.MustDropRoot || storageReclaim then
                        Some
                            { Kind = "ownership-type"
                              Subject = type'.Name
                              Properties =
                                [ "move-only", string type'.MoveOnlyRoot
                                  "must-drop", string type'.MustDropRoot
                                  "storage-reclaim", string storageReclaim ] }
                    else
                        None)

            functions @ owners

        let failureFacts () =
            let functionNames =
                bound.Functions
                |> List.map (fun value -> value.FunctionId, value.Name)
                |> Map.ofList

            let disposition =
                function
                | Returned -> "Returned"
                | Transferred typeId -> $"Transferred({typeName typeId})"
                | EnvironmentDischarged typeId -> $"EnvironmentDischarged({typeName typeId})"
                | Discharged functionId ->
                    "Discharged("
                    + (Map.tryFind functionId functionNames |> Option.defaultValue "cleanup")
                    + ")"
                | Committed functionId ->
                    "Committed("
                    + (Map.tryFind functionId functionNames |> Option.defaultValue "commit")
                    + ")"
                | Invoked typeId -> $"Invoked({typeName typeId})"

            bound.Functions
            |> List.filter (fun function' ->
                function'.FailureType.IsSome || not function'.TakeFailureDispositions.IsEmpty)
            |> List.map (fun function' ->
                { Kind = "failure"
                  Subject = function'.Name
                  Properties =
                    [ "failure", function'.FailureType |> Option.map typeName |> Option.defaultValue "none"
                      "fallible-take-dispositions",
                      function'.TakeFailureDispositions
                      |> List.map (fun (index, values) ->
                          $"parameter[{index}]=" + (values |> List.map disposition |> String.concat "|"))
                      |> String.concat ";" ] })

        match operation with
        | "check" -> checkFacts ()
        | "allocation" -> allocationFacts ()
        | "borrow" ->
            let names =
                bound.Functions
                |> List.map (fun function' ->
                    $"function {FunctionId.value function'.FunctionId}", $"function {function'.Name}")
                |> fun functions ->
                    functions
                    @ (bound.Interfaces
                       |> List.collect _.Methods
                       |> List.map (fun method' ->
                           $"interface method {FunctionId.value method'.FunctionId}",
                           $"interface method {method'.Name}"))

            borrowFacts
            |> List.map (fun fact ->
                { Kind = "borrow"
                  Subject = bound.Name
                  Properties =
                    [ "normalized-relation",
                      names |> List.fold (fun value (dense, name) -> value.Replace(dense, name)) fact ] })
        | "iterator" -> iteratorFacts ()
        | "ownership" -> ownershipFacts ()
        | "failure" -> failureFacts ()
        | "concurrency" ->
            let analysis = Concurrency.analyze bound

            let names =
                bound.Functions
                |> List.map (fun function' -> function'.FunctionId, function'.Name)
                |> Map.ofList

            let classification =
                function
                | DefiniteRecursion -> "definite-recursion"
                | ProvenCycle -> "proven-cycle"
                | PotentialDynamicIdentityCycle -> "potential-dynamic-identity-cycle"
                | UnknownLockOrder -> "unknown"

            { Kind = "lock-order-summary"
              Subject = bound.Name
              Properties =
                [ "edge-count", string analysis.EdgeCount
                  "primitive-count",
                  string (
                      (bound.Functions
                       |> List.filter (fun function' -> function'.ConcurrencyPrimitive.IsSome))
                          .Length
                      + (bound.ImportedFunctions
                         |> List.filter (fun function' -> function'.ConcurrencyPrimitive.IsSome))
                          .Length
                      + (bound.ImportedFunctionTemplates
                         |> List.filter (fun function' -> function'.ConcurrencyPrimitive.IsSome))
                          .Length
                      + (bound.FunctionTemplates
                         |> List.filter (fun template -> template.Function.ConcurrencyPrimitive.IsSome))
                          .Length
                  ) ] }
            :: (analysis.Findings
                |> List.map (fun finding ->
                    { Kind = "lock-order"
                      Subject =
                        Map.tryFind finding.FunctionId names
                        |> Option.defaultValue $"function#{FunctionId.value finding.FunctionId}"
                      Properties =
                        [ "classification", classification finding.Classification
                          "before", finding.Before |> Option.defaultValue "unknown"
                          "after", finding.After |> Option.defaultValue "unknown" ] }))
        | "test" -> checkFacts ()
        | _ -> []

    open CanonicalFixes

    let private semanticReportSingle operation manifestPath =
        let admitted =
            set
                [ "check"
                  "allocation"
                  "borrow"
                  "iterator"
                  "ownership"
                  "failure"
                  "concurrency"
                  "test" ]

        if not (admitted.Contains operation) then
            Error(InfrastructureFailure $"SVC001 unknown semantic report operation '{operation}'")
        else
            createSession manifestPath
            |> Result.bind (fun (session, _) ->
                let fingerprint = Text.hash session.Snapshot.EntrySource |> ContentHash.value

                session.Diagnostics()
                |> Result.bind (fun diagnostics ->
                    if not diagnostics.IsEmpty then
                        session.Parse()
                        |> Result.map (fun tree ->
                            { SchemaVersion = 1
                              Operation = operation
                              SourceFingerprint = fingerprint
                              Diagnostics = diagnostics |> List.map semanticDiagnostic
                              Facts = []
                              Fixes = allocatorMigrationFixes fingerprint tree
                              Tests =
                                if operation = "test" then
                                    [ { Name = "compile"
                                        Outcome = "failed"
                                        Details = diagnostics |> List.map _.Id } ]
                                else
                                    [] })
                    else
                        session.Bind()
                        |> Result.bind (fun program ->
                            session.Parse()
                            |> Result.bind (fun tree ->
                                let borrowFacts =
                                    if operation = "borrow" then
                                        session.MirGeneric() |> Result.map Pipeline.borrowRelationExplanations
                                    else
                                        Ok []

                                let iteratorFixes = authenticatedIteratorRelationFixes session fingerprint tree
                                let bodyRelationFixes = authenticatedBodyRelationFixes session fingerprint tree

                                match borrowFacts, iteratorFixes, bodyRelationFixes with
                                | Error problem, _, _
                                | _, Error problem, _
                                | _, _, Error problem -> Error problem
                                | Ok borrowFacts, Ok iteratorFixes, Ok bodyRelationFixes ->
                                    Ok(
                                        let sourceFixes =
                                            sourceCanonicalFixes
                                                fingerprint
                                                (Text.content session.Snapshot.EntrySource)
                                                tree
                                                program

                                        { SchemaVersion = 1
                                          Operation = operation
                                          SourceFingerprint = fingerprint
                                          Diagnostics = []
                                          Facts = semanticFacts operation program.Module borrowFacts
                                          Fixes =
                                            program.Module.CanonicalFixCandidates
                                            |> List.distinct
                                            |> List.map (semanticFix fingerprint)
                                            |> List.append sourceFixes
                                            |> List.append iteratorFixes
                                            |> List.append bodyRelationFixes
                                          Tests =
                                            if operation = "test" then
                                                [ { Name = "compile"
                                                    Outcome = "passed"
                                                    Details = [ "semantic and entry validation passed" ] } ]
                                            else
                                                [] }
                                    )))))

    let renderSemanticReport (report: SemanticReportV1) =
        System.Text.Json.JsonSerializer.Serialize(
            report,
            System.Text.Json.JsonSerializerOptions(
                WriteIndented = true,
                PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase
            )
        )

    let applySemanticFixes (source: byte array) (fixes: SemanticFixV1 list) =
        match Text.admit (SourceFileId.create 1) source with
        | Error problem -> Error $"SVC002 source is not valid UTF-8: {problem}"
        | Ok admitted ->
            let fingerprint = ContentHash.value (Text.hash admitted)

            if fixes |> List.exists (fun fix -> fix.SourceFingerprint <> fingerprint) then
                Error "SVC003 source fingerprint does not match the fix snapshot"
            else
                let text = Text.content admitted

                let valid (fix: SemanticFixV1) =
                    fix.Range.Start >= 0
                    && fix.Range.Start <= text.Length
                    && fix.Range.Length >= 0
                    && fix.Range.Length <= text.Length - fix.Range.Start
                    && not (isNull fix.Replacement)

                let ordered = fixes |> List.sortByDescending _.Range.Start

                let invalid =
                    ordered
                    |> List.pairwise
                    |> List.exists (fun (right, left) ->
                        int64 left.Range.Start + int64 left.Range.Length > int64 right.Range.Start
                        || left.Range.Start = right.Range.Start)

                if not (fixes |> List.forall valid) then
                    Error "SVC004 fix range or replacement is invalid for the authenticated source"
                elif invalid then
                    Error "SVC005 semantic fixes overlap"
                else
                    ordered
                    |> List.fold
                        (fun (value: string) (fix: SemanticFixV1) ->
                            value.Remove(fix.Range.Start, fix.Range.Length).Insert(fix.Range.Start, fix.Replacement))
                        text
                    |> Encoding.UTF8.GetBytes
                    |> Ok

    let applySemanticFix source fix = applySemanticFixes source [ fix ]

    let private applySemanticRepairInSession (session: CompilerSession) (request: SemanticRepairRequestV1) =
        let snapshot = session.Snapshot

        if
            request.SnapshotIdentity <> ContentHash.value snapshot.Identity
            || request.FileIdentity <> snapshot.EntryPath
            || request.SourceFingerprint <> ContentHash.value (Text.hash snapshot.EntrySource)
        then
            Error(InfrastructureFailure "SVC008 repair snapshot or file identity is stale")
        elif not snapshot.Dependencies.IsEmpty then
            Error(InfrastructureFailure "SVC009 repair recheck currently requires a single source package")
        else
            session.Bind()
            |> Result.bind (fun program ->
                let candidates =
                    program.Module.CanonicalFixCandidates
                    |> List.map (semanticFix request.SourceFingerprint)
                    |> Set.ofList

                if request.Fixes.IsEmpty || not (request.Fixes |> List.forall candidates.Contains) then
                    Error(
                        InfrastructureFailure
                            "SVC014 repair must contain exact compiler-proven canonical candidates from this snapshot"
                    )
                else
                    session.PublicProjection())
            |> Result.bind (fun originalProjection ->
                let originalHash =
                    Projection.inputPublicContract originalProjection |> ContentHash.value

                if originalHash <> request.ExpectedPublicContractHash then
                    Error(InfrastructureFailure "SVC010 repair expected public contract does not match")
                else
                    Encoding.UTF8.GetBytes(Text.content snapshot.EntrySource)
                    |> fun source -> applySemanticFixes source request.Fixes
                    |> Result.mapError InfrastructureFailure
                    |> Result.bind (fun replacement ->
                        Text.admit (Text.fileId snapshot.EntrySource) replacement
                        |> Result.mapError (fun problem -> InfrastructureFailure $"SVC002 {problem}")
                        |> Result.bind (fun source ->
                            let candidateSnapshot =
                                { snapshot with
                                    EntrySource = source
                                    Identity =
                                        ContentHash.ofString (
                                            ContentHash.value snapshot.Identity
                                            + ":repair:"
                                            + ContentHash.value (Text.hash source)
                                        ) }

                            let candidate =
                                CompilerSession(
                                    candidateSnapshot,
                                    QueryExecutor(session.Queries.Limits),
                                    session.Cancellation
                                )

                            session.Hir()
                            |> Result.bind (fun originalHir ->
                                candidate.Hir()
                                |> Result.bind (fun candidateHir ->
                                    if Hir.dump originalHir <> Hir.dump candidateHir then
                                        Error(
                                            InfrastructureFailure
                                                "SVC011 repair equivalence is not proven by normalized verified HIR"
                                        )
                                    else
                                        candidate.PublicProjection()
                                        |> Result.bind (fun projection ->
                                            let hash =
                                                Projection.inputPublicContract projection |> ContentHash.value

                                            if hash <> originalHash then
                                                Error(
                                                    InfrastructureFailure
                                                        "SVC012 repair changes the public contract"
                                                )
                                            else
                                                candidate.Mir()
                                                |> Result.map (fun _ ->
                                                    { Source = replacement
                                                      SourceFingerprint = ContentHash.value (Text.hash source)
                                                      PublicContractHash = hash })))))))

    let applySemanticRepair manifestPath request =
        createSession manifestPath
        |> Result.bind (fun (session, _) -> applySemanticRepairInSession session request)

    let private explainWithRepairs subject (session: CompilerSession) =
        semanticExplanationInSession subject session
        |> Result.bind (fun report ->
            match report.PublicContractHash, report.FileIdentity with
            | Some hash, Some file ->
                session.BindModule()
                |> Result.bind (fun bound ->
                    let fingerprint = Text.hash session.Snapshot.EntrySource |> ContentHash.value

                    let candidate =
                        bound.CanonicalFixCandidates
                        |> List.sortBy (fun fix -> fix.Range.Length, fix.Range.Start)
                        |> List.tryHead

                    match candidate with
                    | None -> Ok report
                    | Some candidate ->
                        let request =
                            { SnapshotIdentity = report.SnapshotIdentity
                              FileIdentity = file
                              SourceFingerprint = fingerprint
                              ExpectedPublicContractHash = hash
                              Fixes = [ semanticFix fingerprint candidate ] }

                        match applySemanticRepairInSession session request with
                        | Error CompilationCancelled -> Error CompilationCancelled
                        | Error(CompilationCapacity capacity) -> Error(CompilationCapacity capacity)
                        | Error _ -> Ok report
                        | Ok _ -> Ok { report with Repairs = [ request ] })
            | _ -> Ok report)

    let semanticExplanationRequest subject manifestPath (cancellation: System.Threading.CancellationToken) limits =
        if cancellation.IsCancellationRequested then
            Error CompilationCancelled
        else
            createSessionWithPolicy cancellation limits manifestPath
            |> Result.bind (fun (session, _) -> explainWithRepairs subject session)

    let semanticExplanation subject manifestPath =
        semanticExplanationRequest subject manifestPath System.Threading.CancellationToken.None QueryLimits.defaults

    let openSemanticDocument manifestPath =
        createSession manifestPath
        |> Result.map (fun (session, _) -> SemanticDocument(session.Snapshot, session.Queries.Limits))

    let semanticDocumentExplanation subject (document: SemanticDocument) =
        let version, snapshot = document.Capture()

        explainWithRepairs subject (CompilerSession(snapshot, QueryExecutor(document.Limits)))
        |> Result.map (fun report -> version, report)

    let applySemanticDocumentRepair (document: SemanticDocument) expectedVersion request =
        let version, snapshot = document.Capture()

        if version <> expectedVersion then
            Error(InfrastructureFailure "SVC016 document version is stale")
        else
            applySemanticRepairInSession (CompilerSession(snapshot, QueryExecutor(document.Limits))) request
            |> Result.bind (fun repaired -> document.Update(expectedVersion, repaired.Source))

    let private emitHirSingle manifestPath =
        createSession manifestPath
        |> Result.bind (fun (session, _) -> session.Hir())
        |> Result.map Hir.dump

    let unsafeMap manifestPath asJson =
        createSession manifestPath
        |> Result.bind (fun (session, _) -> session.Bind())
        |> Result.map (fun program ->
            let operations = program.Module.UnsafeOperations |> List.sortBy _.Origin.Start

            if asJson then
                operations
                |> List.map (fun operation ->
                    {| category = Ffi.unsafeCategoryName operation.Category
                       reason = operation.Reason
                       enclosingDeclaration = operation.EnclosingDeclaration
                       authority = operation.Authority
                       start = operation.Origin.Start
                       length = operation.Origin.Length |})
                |> fun value -> JsonSerializer.Serialize(value, JsonSerializerOptions(WriteIndented = true))
            else
                operations
                |> List.map (fun operation ->
                    let authority = operation.Authority |> Option.defaultValue "none"
                    $"{Ffi.unsafeCategoryName operation.Category}\t{operation.EnclosingDeclaration}\t{operation.Origin.Start}:{operation.Origin.Length}\t{operation.Reason}\t{authority}")
                |> String.concat Environment.NewLine
                |> fun value -> if value = "" then value else value + Environment.NewLine)

    let generateFfiBindings (manifestPath: string) (dependencyName: string) (moduleName: string) (outputPath: string) =
        createSession manifestPath
        |> Result.bind (fun (session, _) ->
            let snapshot = session.Snapshot

            Loader.verifyNativeResources snapshot
            |> Result.mapError projectFailure
            |> Result.bind (fun () ->
                match
                    snapshot.Manifest.NativeDependencies
                    |> List.filter (fun (item: ManifestNativeDependency) -> item.Name = dependencyName)
                with
                | [ (dependency: ManifestNativeDependency) ] when
                    dependency.Language = "c" && dependency.Headers.Length = 1
                    ->
                    let configuration: BindgenConfiguration =
                        { Target = snapshot.Target.Triple
                          ClangPath =
                            if dependency.Clang = "sdk-default" then
                                "clang"
                            else
                                dependency.Clang
                          IncludeRoots =
                            Loader.nativeResources snapshot dependency.Name NativeIncludeRoot
                            |> List.map _.Path
                          Defines = dependency.Defines
                          ClangOptions = dependency.ClangOptions }

                    let header =
                        Loader.nativeResources snapshot dependency.Name NativeHeader |> List.exactlyOne

                    FfiBindgen.generateConfigured configuration header.Path moduleName dependencyName outputPath
                    |> Result.mapError InfrastructureFailure
                | [ dependency ] when dependency.Language <> "c" ->
                    Error(InfrastructureFailure $"native dependency '{dependencyName}' is not C")
                | [ _ ] ->
                    Error(InfrastructureFailure $"native dependency '{dependencyName}' must name exactly one header")
                | [] -> Error(InfrastructureFailure $"unknown native dependency '{dependencyName}'")
                | _ -> Error(InfrastructureFailure $"duplicate native dependency '{dependencyName}'")))

    let verifyFfiTreaties manifestPath =
        createSession manifestPath
        |> Result.bind (fun (session, _) ->
            Loader.verifyNativeResources session.Snapshot
            |> Result.mapError projectFailure
            |> Result.bind (fun () -> session.BindModule())
            |> Result.bind (fun boundModule ->
                TreatyVerifier.authenticateModule session.Snapshot boundModule
                |> Result.mapError (fun messages ->
                    InfrastructureFailure("FFI treaty verification failed: " + String.concat "; " messages))
                |> Result.map (fun (_, applications) ->
                    applications
                    |> List.map (fun application ->
                        $"{application.Plan.Symbol}\t{application.Plan.NativeDependency}\t{application.Plan.Blocking}\t{application.FileName}")
                    |> String.concat Environment.NewLine
                    |> fun value -> if value = "" then value else value + Environment.NewLine)))

    let private emitMirSingle manifestPath =
        createSession manifestPath
        |> Result.bind (fun (session, _) -> session.Mir())
        |> Result.map Pipeline.dump

    let private emitLlvmSingle manifestPath =
        createSession manifestPath
        |> Result.bind (fun (session, _) -> session.CodegenUnit())
        |> Result.bind (Backend.render >> Result.mapError InfrastructureFailure)

    let emitCHeader manifestPath =
        createSession manifestPath
        |> Result.bind (fun (session, _) -> session.BindModule())
        |> Result.bind (fun boundModule -> FfiHeader.generate boundModule |> Result.mapError InfrastructureFailure)

    let explainFfi manifestPath =
        let passing =
            function
            | CAbiIgnore -> "ignore"
            | CAbiDirect registers -> "direct(" + String.concat "," registers + ")"
            | CAbiIndirect alignment -> $"indirect(align={alignment})"

        createSession manifestPath
        |> Result.bind (fun (session, _) -> session.CodegenUnit())
        |> Result.map (fun unit ->
            unit.Abi.ForeignFunctions
            |> List.map (fun function' ->
                let parameters =
                    function'.Parameters
                    |> List.mapi (fun index parameter ->
                        $"p{index}:{parameter.Layout.CSize}/{parameter.Layout.CAlignment}:{passing parameter.Passing}")
                    |> String.concat " "

                let dependency = function'.NativeDependency |> Option.defaultValue "export"

                $"{function'.Symbol}\t{function'.Convention}\t{dependency}\t{parameters}\treturn:{function'.Return.Layout.CSize}/{function'.Return.Layout.CAlignment}:{passing function'.Return.Passing}")
            |> String.concat Environment.NewLine
            |> fun value -> if value = "" then value else value + Environment.NewLine)

    let explainBorrowRequest manifestPath cancellation limits =
        createSessionWithPolicy cancellation limits manifestPath
        |> Result.bind (fun (session, _) ->
            session.MirGeneric()
            |> Result.bind (fun body ->
                session.BorrowDiagnostics body
                |> Result.map (function
                    | [] ->
                        match Pipeline.borrowRelationExplanations body with
                        | [] -> "borrow: no conflicting live loans\n"
                        | relations ->
                            "borrow: normalized associated relations\n"
                            + (relations |> List.map (fun relation -> $"  {relation}\n") |> String.concat "")
                    | diagnostics -> diagnostics |> List.map Diagnostics.render |> String.concat Environment.NewLine)))

    let explainBorrow manifestPath =
        explainBorrowRequest manifestPath System.Threading.CancellationToken.None QueryLimits.defaults

    let queryTrace manifestPath =
        createSession manifestPath
        |> Result.bind (fun (session, _) ->
            session.Diagnostics()
            |> Result.bind (fun _ -> session.CodegenUnit())
            |> Result.map (fun _ -> session.Queries.Records()))

    let queryBaseline manifestPath =
        createSession manifestPath
        |> Result.bind (fun (session, _) ->
            let samples = ResizeArray<string * float * QueryRecord list * QueryStatistics>()

            let measure label action =
                session.Queries.BeginRequest()
                let timer = Stopwatch.StartNew()

                action ()
                |> Result.map (fun _ ->
                    timer.Stop()

                    samples.Add(
                        label,
                        timer.Elapsed.TotalMilliseconds,
                        session.Queries.Records(),
                        session.Queries.Statistics()
                    ))

            measure "cold-check" session.Diagnostics
            |> Result.bind (fun () -> measure "retained-repeat-check" session.Diagnostics)
            |> Result.bind (fun () -> measure "explain-after-check" (fun () -> session.Explain "api"))
            |> Result.bind (fun () -> measure "retained-repeat-explain" (fun () -> session.Explain "api"))
            |> Result.bind (fun () -> measure "codegen-after-explain" session.CodegenUnit)
            |> Result.bind (fun () -> measure "retained-repeat-codegen" session.CodegenUnit)
            |> Result.bind (fun () ->
                measure "released" (fun () ->
                    session.Queries.Release()
                    Ok()))
            |> Result.map (fun () -> samples |> Seq.toList))

    let private projectionTarget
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

        let declarationKeys =
            projection.Declarations
            |> List.choose (fun declaration ->
                match declaration.Shape with
                | TypeDeclaration _ -> Some(declaration.Name, declaration.DeclarationKey)
                | _ -> None)
            |> Map.ofList

        let declarationsByKey =
            projection.Declarations
            |> List.map (fun declaration -> declaration.DeclarationKey, declaration)
            |> Map.ofList

        for definition in bound.Types do
            Map.tryFind definition.Name declarationKeys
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
            Map.tryFind template.Definition.Name declarationKeys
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
                    [ array.ElementTypeId ],
                    fun () ->
                        if keys.ContainsKey array.ElementTypeId then
                            Map.tryFind (keys[array.ElementTypeId], array.Length) arrayKeys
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
                               | _ -> None)
                           |> Option.bind (fun representationKey ->
                               unit.Layout.Types
                               |> List.tryFind (fun layout -> layout.TypeId = definition.TypeId)
                               |> Option.map (fun layout ->
                                   representationKey,
                                   { Size = layout.Size
                                     Alignment = layout.Alignment }))
                       | _ -> None))
                |> List.distinctBy fst

            let concreteKeys = concreteLayouts |> List.map fst |> Set.ofList

            let symbolicLayouts =
                (projection.Declarations
                 |> List.choose (fun declaration ->
                     match declaration.Shape with
                     | TypeDeclaration({ Kind = OpaqueContract _ } as type') -> None
                     | TypeDeclaration type' when
                         not type'.GenericParameters.IsEmpty
                         && not (concreteKeys.Contains declaration.DeclarationKey)
                         ->
                         Some declaration.DeclarationKey
                     | _ -> None))
                @ (bound.TypeApplications
                   |> List.choose (fun application ->
                       match keys.TryGetValue application.TypeId with
                       | true, key when
                           required.Contains key
                           && not application.Concrete
                           && not (concreteKeys.Contains key)
                           ->
                           Some key
                       | _ -> None))
                @ (projection.TypeApplications
                   |> List.choose (fun application ->
                       if
                           not (required.Contains application.TypeKey)
                           || concreteKeys.Contains application.TypeKey
                       then
                           None
                       else
                           Some application.TypeKey))
                |> List.distinct
                |> List.map (fun key -> key, { Size = 0; Alignment = 1 })

            let layouts = concreteLayouts @ symbolicLayouts

            if targetPairingProblem.IsSome then
                Error(InfrastructureFailure targetPairingProblem.Value)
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

    let private compileLeafLibrary work root signer trust cohort outputRoot (snapshot: WorkspaceSnapshot) =
        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context

        let package =
            StableKey.create snapshot.Manifest.Name |> Result.mapError InfrastructureFailure

        package
        |> Result.bind (fun package ->
            Parser.parseWithCancellation work.Cancellation snapshot.EntrySource
            |> Binding.bindPackageModule
                snapshot.Manifest.Name
                (FfiBindgen.authenticateIn root snapshot)
                (FfiBindgen.authenticateTrustedIn root snapshot)
                (FfiBindgen.authenticateCanonicalStdIn root snapshot)
                context
            |> Result.mapError (Diagnostics.order >> UserDiagnostics)
            |> Result.bind (fun bound ->
                let program = { Module = bound; Main = None }

                Hir.lower program
                |> Hir.verifyLibrary builtins
                |> Result.mapError InfrastructureFailure
                |> Result.bind (fun hir ->
                    Pipeline.lower builtins hir
                    |> Pipeline.instantiateWithWork (checkMirWork work)
                    |> Result.bind (Pipeline.specializeWithWork (checkMirWork work))
                    |> Result.bind (Pipeline.primitiveWithWork (checkMirWork work))
                    |> Result.bind (Pipeline.codegenReadyWithWork (checkMirWork work))
                    |> Result.mapError InfrastructureFailure
                    |> Result.bind (fun mir ->
                        Abi.plan snapshot.Target mir
                        |> Result.mapError InfrastructureFailure
                        |> Result.bind (fun unit ->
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
                                []
                                None
                                (ffiNativeCompanion package bound)
                            |> Result.mapError (sprintf "%A" >> InfrastructureFailure)
                            |> Result.bind (fun (preliminary, symbols) ->
                                Backend.emitLibraryObjectWithAsyncAbiAnchors
                                    symbols
                                    (Projection.asyncAbiAnchor package unit.Runtime.AsyncAbiDigest)
                                    []
                                    unit
                                |> Result.mapError InfrastructureFailure
                                |> Result.bind (fun artifact ->
                                    let native = ffiNativeCompanion package bound

                                    projectionTarget snapshot builtins bound unit symbols preliminary
                                    |> Result.bind (fun target ->
                                        let bundlePath =
                                            Path.Combine(outputRoot, snapshot.Manifest.Name + ".bki")

                                        let objectPath =
                                            Path.Combine(
                                                outputRoot,
                                                snapshot.Manifest.Name
                                                + if snapshot.Target.Triple = "x86_64-pc-windows-msvc" then
                                                      ".obj"
                                                  else
                                                      ".o"
                                            )

                                        emitPackageInterface
                                            signer
                                            bundlePath
                                            package
                                            cohort
                                            builtins
                                            bound
                                            [ target ]
                                            None
                                            native
                                        |> Result.mapError (sprintf "%A" >> InfrastructureFailure)
                                        |> Result.bind (fun _ ->
                                            File.WriteAllBytes(objectPath, artifact.ObjectBytes)

                                            loadLibraryDependency
                                                work
                                                trust
                                                package
                                                cohort
                                                bundlePath
                                                (SemanticContext.create ())
                                            |> Result.map (fun dependency -> dependency, objectPath, mir))))))))))

    let private importedDeclarations
        (root: WorkspaceSnapshot)
        (snapshot: WorkspaceSnapshot)
        (dependencySnapshot: WorkspaceSnapshot)
        dependency
        =
        let imports = Parser.parse snapshot.EntrySource |> _.Imports
        let contracts = Projection.declarations dependency.Bundle

        let expectedPath =
            Parser.parse dependencySnapshot.EntrySource |> _.ModulePath |> List.map _.Text

        let explicit =
            imports
            |> List.filter (fun import' -> import'.Path |> List.map _.Text = expectedPath)
            |> List.collect (fun import' ->
                import'.Members
                |> List.map (fun member' ->
                    contracts
                    |> List.tryFind (fun contract -> contract.Name = member'.Text)
                    |> Option.map (_.DeclarationKey >> Ok)
                    |> Option.defaultValue (
                        Error
                            { Id = "SEM212"
                              Category = Semantic
                              Stage = "import"
                              FileId = Some(Text.fileId snapshot.EntrySource)
                              Range = Some member'.Range
                              Message = $"dependency does not export '{member'.Text}'"
                              Related = []
                              Notes = [] }
                    )))

        let compilerOwned =
            contracts
            |> List.map (fun contract -> contract.Name, contract.DeclarationKey)
            |> FfiBindgen.authenticateBuiltinProtocolIn root dependencySnapshot BuiltinProtocolIdentity.Option
            |> Option.map (Ok >> List.singleton)
            |> Option.defaultValue []

        explicit @ compilerOwned
        |> List.distinct
        |> List.fold
            (fun state item ->
                state
                |> Result.bind (fun values ->
                    item
                    |> Result.mapError (List.singleton >> UserDiagnostics)
                    |> Result.map (fun value -> value :: values)))
            (Ok [])
        |> Result.map List.rev

    let private sourceFreeImports (root: WorkspaceSnapshot) (snapshot: WorkspaceSnapshot) dependencies =
        let canonicalTypeKeys (dependency: WorkspaceSnapshot) =
            let pending = Stack<WorkspaceSnapshot>()
            let visited = HashSet<string>(StringComparer.Ordinal)
            let mutable keys = Set.empty
            pending.Push dependency

            while pending.Count > 0 do
                let current = pending.Pop()

                if visited.Add(ContentHash.value current.Identity) then
                    FfiBindgen.authenticateCanonicalStdIn root current
                    |> Option.bind (Ffi.canonicalSemantics current.Manifest.Name)
                    |> Option.iter (fun semantics ->
                        keys <-
                            semantics
                            |> Set.filter (fun key ->
                                AuthenticatedTypeIdentity.tryStableKey key |> Option.isSome
                                || AuthenticatedProtocolIdentity.tryStableKey key |> Option.isSome)
                            |> Set.toList
                            |> List.choose (StableKey.create >> Result.toOption)
                            |> Set.ofList
                            |> Set.union keys)

                    current.Dependencies |> List.iter (snd >> pending.Push)

            keys

        let declaredPaths =
            dependencies
            |> List.map (
                fst
                >> fun library -> Parser.parse library.EntrySource |> _.ModulePath |> List.map _.Text
            )
            |> Set.ofList

        match
            Parser.parse snapshot.EntrySource
            |> _.Imports
            |> List.tryFind (fun import' -> not (declaredPaths.Contains(import'.Path |> List.map _.Text)))
        with
        | Some import' ->
            Error(
                UserDiagnostics
                    [ { Id = "SEM211"
                        Category = Semantic
                        Stage = "import"
                        FileId = Some(Text.fileId snapshot.EntrySource)
                        Range = Some import'.Range
                        Message = "import path does not name a declared dependency module"
                        Related = []
                        Notes = [] } ]
            )
        | None ->
            dependencies
            |> List.map (fun (library, dependency) ->
                importedDeclarations root snapshot library dependency
                |> Result.map (fun required ->
                    required,
                    { dependency with
                        AuthenticatedTypeKeys = canonicalTypeKeys library }))
            |> List.fold
                (fun state value ->
                    state
                    |> Result.bind (fun accumulated -> value |> Result.map (fun import' -> import' :: accumulated)))
                (Ok [])
            |> Result.map List.rev

    let private resolveNativePlan (snapshot: WorkspaceSnapshot) =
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

    let private compileDependentLibrary
        work
        root
        signer
        trust
        cohort
        outputRoot
        (snapshot: WorkspaceSnapshot)
        dependencies
        =
        StableKey.create snapshot.Manifest.Name
        |> Result.mapError InfrastructureFailure
        |> Result.bind (fun package ->
            sourceFreeImports root snapshot dependencies
            |> Result.bind (fun imports ->
                compileSourceFreeModules
                    work
                    None
                    snapshot.Manifest.Name
                    (FfiBindgen.authenticateIn root snapshot)
                    (FfiBindgen.authenticateTrustedIn root snapshot)
                    (FfiBindgen.authenticateCanonicalStdIn root snapshot)
                    false
                    (Some package)
                    snapshot.Target
                    (Text.fileId snapshot.EntrySource)
                    (Text.bytes snapshot.EntrySource)
                    imports
                |> Result.mapError sourceFreeFailure
                |> Result.bind (fun compilation ->
                    let native =
                        ffiNativeCompanionWithContracts
                            package
                            compilation.ProjectionBound
                            compilation.ProjectionDeclarations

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
                        []
                        None
                        native
                    |> Result.mapError (sprintf "%A" >> InfrastructureFailure)
                    |> Result.bind (fun preliminary ->
                        Abi.plan snapshot.Target compilation.Mir
                        |> Result.mapError InfrastructureFailure
                        |> Result.bind (fun unit ->
                            projectionTarget
                                snapshot
                                (SemanticContext.builtins compilation.Bound.Context)
                                compilation.Bound
                                unit
                                compilation.FunctionSymbols
                                preliminary
                            |> Result.bind (fun target ->
                                let bundlePath = Path.Combine(outputRoot, snapshot.Manifest.Name + ".bki")

                                let objectPath =
                                    Path.Combine(
                                        outputRoot,
                                        snapshot.Manifest.Name
                                        + if snapshot.Target.Triple = "x86_64-pc-windows-msvc" then
                                              ".obj"
                                          else
                                              ".o"
                                    )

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
                                    [ target ]
                                    None
                                    native
                                |> Result.bind (Projection.emit signer bundlePath)
                                |> Result.mapError (sprintf "%A" >> InfrastructureFailure)
                                |> Result.bind (fun _ ->
                                    File.WriteAllBytes(objectPath, compilation.Artifact.ObjectBytes)

                                    loadLibraryDependency
                                        work
                                        trust
                                        package
                                        cohort
                                        bundlePath
                                        (SemanticContext.create ())
                                    |> Result.map (fun projected -> projected, objectPath, compilation.Mir))))))))

    let private libraryCompiler work (root: WorkspaceSnapshot) staging =
        let cohort = projectionCohort

        let signer, trust = localProjectionSigner, localProjectionTrust

        let compiled =
            Collections.Generic.Dictionary<string, string * string * VerifiedCodegenReady>(
                if OperatingSystem.IsWindows() then
                    StringComparer.OrdinalIgnoreCase
                else
                    StringComparer.Ordinal
            )

        let loadDirectDependencies dependencies =
            let rec load context values remaining =
                match remaining with
                | [] ->
                    Ok(
                        values
                        |> List.rev
                        |> List.map (fun (snapshot, dependency: SourceFreeDependency) ->
                            snapshot, { dependency with Context = context })
                    )
                | (_, snapshot: WorkspaceSnapshot) :: rest ->
                    let bundlePath, _, _ = compiled[snapshot.ManifestPath]

                    StableKey.create snapshot.Manifest.Name
                    |> Result.mapError InfrastructureFailure
                    |> Result.bind (fun package -> loadLibraryDependency work trust package cohort bundlePath context)
                    |> Result.bind (fun dependency -> load dependency.Context ((snapshot, dependency) :: values) rest)

            load (SemanticContext.create ()) [] dependencies

        let rec compileDependency (snapshot: WorkspaceSnapshot) =
            work.Cancellation.ThrowIfCancellationRequested()

            match compiled.TryGetValue snapshot.ManifestPath with
            | true, artifact -> Ok artifact
            | false, _ ->
                snapshot.Dependencies
                |> List.fold
                    (fun state (_, dependency) ->
                        state
                        |> Result.bind (fun () -> compileDependency dependency |> Result.map ignore))
                    (Ok())
                |> Result.bind (fun () ->
                    match snapshot.Dependencies with
                    | [] -> compileLeafLibrary work root signer trust cohort staging snapshot
                    | dependencies ->
                        loadDirectDependencies dependencies
                        |> Result.bind (compileDependentLibrary work root signer trust cohort staging snapshot))
                |> Result.map (fun (_, objectPath, mir) ->
                    let artifact = Path.ChangeExtension(objectPath, ".bki"), objectPath, mir
                    compiled.Add(snapshot.ManifestPath, artifact)
                    artifact)

        let compile (snapshot: WorkspaceSnapshot) =
            work.Queries.Evaluate(
                QueryKey.create
                    $"LibraryCompilation:{root.ManifestPath}:{ContentHash.value root.Identity}:{snapshot.ManifestPath}",
                work.Cancellation,
                (fun () -> compileDependency snapshot),
                (fun _ -> snapshot.Identity)
            )
            |> CompilerFailure.ofQueryResult

        let load dependencies =
            work.Queries.Evaluate(
                QueryKey.create $"LibraryImports:{root.ManifestPath}:{ContentHash.value root.Identity}",
                work.Cancellation,
                (fun () -> loadDirectDependencies dependencies),
                (fun _ -> root.Identity)
            )
            |> CompilerFailure.ofQueryResult

        compiled, load, compile

    let private numericPolicyFailure =
        function
        | UserDiagnostics diagnostics ->
            diagnostics
            |> Diagnostics.order
            |> List.map Diagnostics.render
            |> String.concat "\n"
        | InfrastructureFailure message -> $"infrastructure: {message}"
        | CompilationCancelled -> "compilation cancelled"
        | CompilationCapacity capacity -> $"capacity: {capacity.Limit} exceeds {capacity.Maximum}: {capacity.Key}"

    let private numericPolicyInput path hash : NumericPolicyInputV1 =
        { Path = path
          Sha256 = ContentHash.value hash }

    let private numericPolicyTargets (manifest: PackageManifest) =
        if manifest.TargetSources.IsEmpty then
            Target.admittedTargets |> List.map _.Triple
        else
            manifest.TargetSources |> List.map fst

    let private loadNumericPolicyTarget cancellation limits toolchain manifest triple =
        match Target.resolve triple with
        | Error problem -> Error(projectFailure [ problem ]), []
        | Ok target ->
            let result, inputs =
                Loader.loadWithInputsWithPolicy cancellation limits manifest target "release" toolchain

            result |> Result.mapError projectFailure, inputs

    let private numericPolicyAuthority cancellation limits snapshot =
        FfiBindgen.authorityInputs cancellation limits snapshot
        |> Result.map (fun inputs ->
            (inputs
             |> List.map (fun (path, hash) ->
                 { NumericPolicyAuthorityInputV1.Path = path
                   Sha256 = hash })),
            FfiBindgen.authorityState cancellation snapshot)

    let private numericPolicyQualificationInputs cancellation limits manifest triple snapshot loadInputs =
        let authority =
            match snapshot with
            | Ok snapshot -> numericPolicyAuthority cancellation limits snapshot
            | Error _ -> Ok([], [])

        authority
        |> Result.map (fun (inputs, state) ->
            { Manifest = manifest
              Target = triple
              Source =
                snapshot
                |> Result.toOption
                |> Option.map (fun (snapshot: WorkspaceSnapshot) ->
                    numericPolicyInput snapshot.EntryPath (Text.hash snapshot.EntrySource))
              SnapshotIdentity =
                snapshot
                |> Result.toOption
                |> Option.map (fun snapshot -> ContentHash.value snapshot.Identity)
              LoadInputs =
                loadInputs
                |> List.map (fun (input: LoadInput) ->
                    { Path = input.Path
                      Directory = input.Directory
                      Sha256 = input.Hash |> Option.map ContentHash.value })
              AuthorityInputs = inputs
              AuthorityState = state
              LoadFailure =
                match snapshot with
                | Ok _ -> None
                | Error problem -> Some(numericPolicyFailure problem)
              Passed = false
              FailureKind = None
              Diagnostics = []
              Failure = None })

    let private numericPolicyInventoryInputs (inventory: SourceInventory) =
        (inventory.Packages
         |> List.map (fun package -> numericPolicyInput package.ManifestPath package.Manifest.Hash))
        @ (inventory.Sources
           |> List.map (fun (path, source) -> numericPolicyInput path (Text.hash source)))

    let private validNumericPolicyReport (report: NumericPolicyReportV1) =
        let present value = not (isNull (box value))
        let text value = not (String.IsNullOrWhiteSpace value)

        let hash (value: string) =
            text value
            && value.Length = 64
            && (value |> Seq.forall (fun c -> (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))

        let values check items =
            present items
            && (items |> List.forall (fun value -> present value && check value))

        let input (value: NumericPolicyInputV1) =
            present value && text value.Path && hash value.Sha256

        let range (value: SemanticRangeV1) =
            present value && value.Start >= 0 && value.Length >= 0

        let diagnostic (value: SemanticDiagnosticV1) =
            text value.Id
            && text value.Severity
            && text value.Category
            && text value.Stage
            && text value.Message
            && Option.forall range value.Range
            && values range value.Related
            && values (fun _ -> true) value.Notes

        let file (value: NumericPolicyFileV1) =
            text value.Path
            && hash value.Sha256
            && text value.Manifest
            && value.CandidateInitializers >= 0
            && values diagnostic value.Diagnostics

        let qualification (value: NumericPolicyQualificationV1) =
            text value.Manifest
            && text value.Target
            && Option.forall input value.Source
            && Option.forall hash value.SnapshotIdentity
            && values
                (fun (input: NumericPolicyLoadInputV1) -> text input.Path && Option.forall hash input.Sha256)
                value.LoadInputs
            && values
                (fun (value: NumericPolicyAuthorityInputV1) -> text value.Path && Option.forall hash value.Sha256)
                value.AuthorityInputs
            && values (fun (value: NumericPolicyAuthorityStateV1) -> text value.Manifest) value.AuthorityState
            && Option.forall text value.LoadFailure
            && Option.forall text value.Failure
            && values diagnostic value.Diagnostics
            && (value.Source.IsSome = value.SnapshotIdentity.IsSome)
            && (if value.Passed then
                    value.Source.IsSome
                    && value.LoadFailure.IsNone
                    && value.FailureKind.IsNone
                    && value.Failure.IsNone
                    && value.Diagnostics.IsEmpty
                else
                    value.Failure.IsSome
                    && (value.FailureKind
                        |> Option.exists (fun kind ->
                            List.contains kind [ "diagnostics"; "infrastructure"; "cancelled"; "capacity" ])))

        present report
        && report.SchemaVersion = "buk.numeric-policy.v1"
        && text report.Root
        && hash report.InventoryIdentity
        && report.Violations >= 0
        && report.MirWork >= 0L
        && report.ImportedBytes >= 0L
        && values input report.Inputs
        && values file report.Files
        && values qualification report.Qualifications
        && values text report.UnqualifiedSources
        && report.Violations = (report.Files
                                |> List.sumBy (fun file ->
                                    file.Diagnostics
                                    |> List.filter (fun problem -> problem.Id = "STD001")
                                    |> List.length))
        && report.Compliant = (report.Violations = 0
                               && (report.Files |> List.forall (fun file -> file.Diagnostics.IsEmpty))
                               && (report.Qualifications |> List.forall _.Passed)
                               && report.UnqualifiedSources.IsEmpty)

    /// Rechecks the inputs of an already executed report. The receipt owns proof that it was executed.
    let verifyNumericPolicyInputsWithPolicy cancellation limits directory (report: NumericPolicyReportV1) =
        try
            Loader.sourceInventoryWithPolicy cancellation limits directory
            |> Result.mapError projectFailure
            |> Result.bind (fun inventory ->
                if
                    not (validNumericPolicyReport report)
                    || report.Root <> inventory.Root
                    || report.InventoryIdentity <> ContentHash.value inventory.Identity
                    || report.Inputs <> numericPolicyInventoryInputs inventory
                then
                    Error(InfrastructureFailure "numeric-policy report inventory is missing or changed")
                elif
                    isNull (box report.Qualifications)
                    || (report.Qualifications |> List.exists (box >> isNull))
                then
                    Error(InfrastructureFailure "numeric-policy report qualification inputs are missing")
                else
                    match findLinker () with
                    | None -> Error(InfrastructureFailure "TOOL001 native linker was not found")
                    | Some linker ->
                        let toolchain = toolchainIdentity linker

                        let expected =
                            inventory.Packages
                            |> List.collect (fun package ->
                                numericPolicyTargets package.Manifest
                                |> List.map (fun triple -> package.ManifestPath, triple))
                            |> List.fold
                                (fun state (manifest, triple) ->
                                    state
                                    |> Result.bind (fun values ->
                                        let snapshot, loadInputs =
                                            loadNumericPolicyTarget cancellation limits toolchain manifest triple

                                        match snapshot with
                                        | Error(CompilationCancelled as problem)
                                        | Error(CompilationCapacity _ as problem) -> Error problem
                                        | _ ->
                                            numericPolicyQualificationInputs
                                                cancellation
                                                limits
                                                manifest
                                                triple
                                                snapshot
                                                loadInputs
                                            |> Result.map (fun value -> value :: values)))
                                (Ok [])
                            |> Result.map List.rev

                        expected
                        |> Result.bind (fun expected ->
                            let recorded =
                                report.Qualifications
                                |> List.map (fun value ->
                                    { value with
                                        Passed = false
                                        FailureKind = None
                                        Diagnostics = []
                                        Failure = None })

                            if expected <> recorded then
                                Error(
                                    InfrastructureFailure
                                        "numeric-policy target, snapshot or authority inputs changed"
                                )
                            else
                                Loader.sourceInventoryWithPolicy cancellation limits directory
                                |> Result.mapError projectFailure
                                |> Result.bind (fun current ->
                                    cancellation.ThrowIfCancellationRequested()

                                    if current.Identity = inventory.Identity then
                                        Ok()
                                    else
                                        Error(
                                            InfrastructureFailure
                                                "numeric-policy source inventory changed during verification"
                                        ))))
        with
        | :? OperationCanceledException when cancellation.IsCancellationRequested -> Error CompilationCancelled
        | :? UnauthorizedAccessException as problem -> Error(InfrastructureFailure problem.Message)
        | :? IOException as problem -> Error(InfrastructureFailure problem.Message)

    let verifyNumericPolicyInputs directory report =
        verifyNumericPolicyInputsWithPolicy
            System.Threading.CancellationToken.None
            QueryLimits.defaults
            directory
            report

    let numericPolicyWithPolicy (cancellation: System.Threading.CancellationToken) limits directory strict =
        let work =
            { compilationWork cancellation limits with
                BoundAggregateWork = true }

        Loader.sourceInventoryWithPolicy cancellation limits directory
        |> Result.mapError projectFailure
        |> Result.bind (fun inventory ->
            try
                let pathComparer =
                    if OperatingSystem.IsWindows() then
                        StringComparer.OrdinalIgnoreCase
                    else
                        StringComparer.Ordinal

                let sourceInputs = Dictionary<string, SourceText>(pathComparer)
                let manifestInputs = Dictionary<string, SourceInventoryPackage>(pathComparer)
                let owners = Dictionary<string, string>(pathComparer)

                for path, source in inventory.Sources do
                    sourceInputs.Add(path, source)

                for package in inventory.Packages do
                    manifestInputs.Add(package.ManifestPath, package)

                    for source in package.SourcePaths do
                        owners.Add(source, package.ManifestPath)

                let files =
                    inventory.Sources
                    |> List.map (fun (path, source) ->
                        cancellation.ThrowIfCancellationRequested()
                        let characters = (Text.content source).Length

                        if characters > limits.MaxSyntaxCharacters then
                            Error(
                                CompilationCapacity
                                    { Key = path
                                      Limit = "syntax-characters"
                                      Maximum = limits.MaxSyntaxCharacters
                                      Observed = int64 characters }
                            )
                        else
                            let tree = Parser.parseWithCancellation cancellation source

                            let syntax =
                                tree.Diagnostics
                                |> List.map (fun problem ->
                                    { Id = problem.Id
                                      Category = Syntax
                                      Stage = "syntax"
                                      FileId = Some tree.FileId
                                      Range = Some problem.Range
                                      Message = problem.Message
                                      Related = []
                                      Notes = [] })

                            Ok
                                { Path = path
                                  Sha256 = ContentHash.value (Text.hash source)
                                  Manifest = owners[path]
                                  CandidateInitializers = tree.ConstantInitializers.Length
                                  Diagnostics =
                                    syntax @ NumericPolicy.diagnostics cancellation tree
                                    |> Diagnostics.order
                                    |> List.map semanticDiagnostic })
                    |> List.fold
                        (fun state value ->
                            state
                            |> Result.bind (fun values -> value |> Result.map (fun value -> value :: values)))
                        (Ok [])
                    |> Result.map List.rev

                files
                |> Result.bind (fun files ->
                    match findLinker () with
                    | None -> Error(InfrastructureFailure "TOOL001 native linker was not found")
                    | Some linker ->
                        let toolchain = toolchainIdentity linker
                        let qualifications = ResizeArray<NumericPolicyQualificationV1>()
                        let qualified = HashSet<string>(pathComparer)
                        let mutable terminalFailure = None

                        let matchesInventory snapshot =
                            let visited = HashSet<string * ContentHash>()

                            let rec matches (snapshot: WorkspaceSnapshot) =
                                cancellation.ThrowIfCancellationRequested()

                                if not (visited.Add(snapshot.ManifestPath, snapshot.Identity)) then
                                    true
                                else
                                    let current =
                                        match manifestInputs.TryGetValue snapshot.ManifestPath with
                                        | true, expected ->
                                            expected.Manifest.Hash = snapshot.Manifest.Hash
                                            && (match sourceInputs.TryGetValue snapshot.EntryPath with
                                                | true, source -> Text.hash source = Text.hash snapshot.EntrySource
                                                | _ -> false)
                                        | _ -> false

                                    current && (snapshot.Dependencies |> List.forall (snd >> matches))

                            matches snapshot

                        for package in inventory.Packages do
                            for triple in numericPolicyTargets package.Manifest do
                                if terminalFailure.IsNone then
                                    cancellation.ThrowIfCancellationRequested()

                                    let snapshot, loadInputs =
                                        loadNumericPolicyTarget
                                            cancellation
                                            limits
                                            toolchain
                                            package.ManifestPath
                                            triple

                                    match
                                        numericPolicyQualificationInputs
                                            cancellation
                                            limits
                                            package.ManifestPath
                                            triple
                                            snapshot
                                            loadInputs
                                    with
                                    | Error failure -> terminalFailure <- Some failure
                                    | Ok inputs ->
                                        let validation =
                                            snapshot
                                            |> Result.bind (fun snapshot ->
                                                if package.Manifest.Kind <> "library" then
                                                    Error(
                                                        InfrastructureFailure
                                                            "numeric-policy qualification requires a library package"
                                                    )
                                                elif not (matchesInventory snapshot) then
                                                    Error(
                                                        InfrastructureFailure
                                                            "numeric-policy inventory differs from the actual compilation graph"
                                                    )
                                                else
                                                    let staging =
                                                        Path.Combine(
                                                            Path.GetTempPath(),
                                                            "buk-policy-" + Guid.NewGuid().ToString("N")
                                                        )

                                                    Directory.CreateDirectory staging |> ignore

                                                    try
                                                        let _, _, compileLibrary =
                                                            libraryCompiler work snapshot staging

                                                        compileLibrary snapshot
                                                        |> Result.map ignore
                                                        |> Result.bind (fun () ->
                                                            cancellation.ThrowIfCancellationRequested()

                                                            numericPolicyAuthority cancellation limits snapshot
                                                            |> Result.bind (fun current ->
                                                                if
                                                                    current = (inputs.AuthorityInputs,
                                                                               inputs.AuthorityState)
                                                                then
                                                                    Ok()
                                                                else
                                                                    Error(
                                                                        InfrastructureFailure
                                                                            "numeric-policy authority input changed during qualification"
                                                                    )))
                                                    finally
                                                        Directory.Delete(staging, true))

                                        match validation with
                                        | Error(CompilationCancelled as failure)
                                        | Error(CompilationCapacity _ as failure) -> terminalFailure <- Some failure
                                        | _ -> ()

                                        if Result.isOk validation then
                                            inputs.Source
                                            |> Option.iter (fun source -> qualified.Add source.Path |> ignore)

                                        qualifications.Add
                                            { inputs with
                                                Passed = Result.isOk validation
                                                FailureKind =
                                                    match validation with
                                                    | Ok() -> None
                                                    | Error(UserDiagnostics _) -> Some "diagnostics"
                                                    | Error(InfrastructureFailure _) -> Some "infrastructure"
                                                    | Error CompilationCancelled -> Some "cancelled"
                                                    | Error(CompilationCapacity _) -> Some "capacity"
                                                Diagnostics =
                                                    match validation with
                                                    | Error(UserDiagnostics problems) ->
                                                        problems |> Diagnostics.order |> List.map semanticDiagnostic
                                                    | _ -> []
                                                Failure =
                                                    match validation with
                                                    | Ok() -> None
                                                    | Error failure -> Some(numericPolicyFailure failure) }

                        let qualifications = qualifications |> Seq.toList

                        let unqualified =
                            files |> List.map _.Path |> List.filter (qualified.Contains >> not)

                        let violations =
                            files
                            |> List.sumBy (fun file ->
                                file.Diagnostics
                                |> List.filter (fun problem -> problem.Id = "STD001")
                                |> List.length)

                        match terminalFailure with
                        | Some failure -> Error failure
                        | None ->
                            let statistics = work.Queries.Statistics()

                            let report =
                                { SchemaVersion = "buk.numeric-policy.v1"
                                  Root = inventory.Root
                                  InventoryIdentity = ContentHash.value inventory.Identity
                                  Strict = strict
                                  Compliant =
                                    violations = 0
                                    && (files |> List.forall (fun file -> file.Diagnostics.IsEmpty))
                                    && (qualifications |> List.forall _.Passed)
                                    && unqualified.IsEmpty
                                  Violations = violations
                                  MirWork = statistics.RequestWork |> Map.tryFind "mir-work" |> Option.defaultValue 0L
                                  ImportedBytes =
                                    statistics.RequestWork |> Map.tryFind "imported-bytes" |> Option.defaultValue 0L
                                  Inputs = numericPolicyInventoryInputs inventory
                                  Files = files
                                  Qualifications = qualifications
                                  UnqualifiedSources = unqualified }

                            verifyNumericPolicyInputsWithPolicy cancellation limits inventory.Root report
                            |> Result.map (fun () -> report))
            with
            | :? OperationCanceledException when cancellation.IsCancellationRequested -> Error CompilationCancelled
            | :? UnauthorizedAccessException as problem -> Error(InfrastructureFailure problem.Message)
            | :? IOException as problem -> Error(InfrastructureFailure problem.Message))

    let numericPolicy directory strict =
        numericPolicyWithPolicy System.Threading.CancellationToken.None QueryLimits.defaults directory strict

    let private numericPolicyJsonOptions () =
        JsonSerializerOptions(
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = Serialization.JsonUnmappedMemberHandling.Disallow,
            RespectRequiredConstructorParameters = true,
            AllowDuplicateProperties = false
        )

    let writeNumericPolicyReport path (report: NumericPolicyReportV1) =
        try
            if not (validNumericPolicyReport report) then
                Error(InfrastructureFailure "malformed numeric-policy report shape")
            else
                let path = Path.GetFullPath path
                let root = Path.TrimEndingDirectorySeparator(Path.GetFullPath report.Root)

                let rootPrefix =
                    if Path.EndsInDirectorySeparator root then
                        root
                    else
                        root + string Path.DirectorySeparatorChar

                let comparison =
                    if OperatingSystem.IsWindows() then
                        StringComparison.OrdinalIgnoreCase
                    else
                        StringComparison.Ordinal

                let inputPaths =
                    (report.Inputs |> List.map _.Path)
                    @ (report.Qualifications
                       |> List.collect (fun value -> value.AuthorityInputs |> List.map _.Path))
                    @ (report.Qualifications
                       |> List.collect (fun value -> value.LoadInputs |> List.map _.Path))

                let inputDirectory =
                    report.Qualifications
                    |> List.collect _.LoadInputs
                    |> List.exists (fun input ->
                        let directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath input.Path)

                        let prefix =
                            if Path.EndsInDirectorySeparator directory then
                                directory
                            else
                                directory + string Path.DirectorySeparatorChar

                        input.Directory
                        && (path.Equals(directory, comparison) || path.StartsWith(prefix, comparison)))

                let mutable ancestor = path
                let mutable linked = false

                while not (String.IsNullOrEmpty ancestor) do
                    if File.Exists ancestor || Directory.Exists ancestor then
                        linked <-
                            linked
                            || ((File.GetAttributes ancestor &&& FileAttributes.ReparsePoint) <> enum 0)

                    ancestor <- Path.GetDirectoryName ancestor

                if
                    linked
                    || inputDirectory
                    || path.Equals(root, comparison)
                    || path.StartsWith(rootPrefix, comparison)
                    || (inputPaths
                        |> List.exists (fun input -> path.Equals(Path.GetFullPath input, comparison)))
                then
                    Error(
                        InfrastructureFailure
                            "numeric-policy report output must be outside the audited root and input paths, without links"
                    )
                else
                    let bytes = JsonSerializer.SerializeToUtf8Bytes(report, numericPolicyJsonOptions ())
                    let maximum = QueryLimits.defaults.MaxSourceBytes

                    if bytes.Length > maximum then
                        Error(
                            CompilationCapacity
                                { Key = path
                                  Limit = "numeric-report-bytes"
                                  Maximum = maximum
                                  Observed = int64 bytes.Length }
                        )
                    else
                        Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
                        let temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp"

                        try
                            File.WriteAllBytes(temporary, bytes)
                            File.Move(temporary, path, true)
                            Ok path
                        finally
                            if File.Exists temporary then
                                File.Delete temporary
        with
        | :? UnauthorizedAccessException as problem -> Error(InfrastructureFailure problem.Message)
        | :? IOException as problem -> Error(InfrastructureFailure problem.Message)
        | :? ArgumentException as problem -> Error(InfrastructureFailure problem.Message)

    let readNumericPolicyReport path =
        try
            use stream = File.OpenRead path
            let maximum = QueryLimits.defaults.MaxSourceBytes

            if stream.Length > int64 maximum then
                Error(
                    CompilationCapacity
                        { Key = path
                          Limit = "numeric-report-bytes"
                          Maximum = maximum
                          Observed = stream.Length }
                )
            else
                let bytes = Array.zeroCreate<byte> (int stream.Length)
                stream.ReadExactly bytes

                if stream.ReadByte() <> -1 then
                    Error(InfrastructureFailure "numeric-policy report changed while reading")
                else
                    let report =
                        JsonSerializer.Deserialize<NumericPolicyReportV1>(
                            ReadOnlySpan<byte>(bytes),
                            numericPolicyJsonOptions ()
                        )

                    if not (validNumericPolicyReport report) then
                        Error(InfrastructureFailure "malformed numeric-policy report shape")
                    else
                        Ok report
        with
        | :? JsonException as problem ->
            Error(InfrastructureFailure $"malformed numeric-policy report: {problem.Message}")
        | :? UnauthorizedAccessException as problem -> Error(InfrastructureFailure problem.Message)
        | :? IOException as problem -> Error(InfrastructureFailure problem.Message)
        | :? ArgumentException as problem -> Error(InfrastructureFailure problem.Message)

    let private buildWithSession
        (session: Result<CompilerSession * string, CompilerFailure>)
        refreshLock
        outputDirectory
        =
        session
        |> Result.bind (fun (session, linker) ->
            try
                if refreshLock && Loader.verifyLock session.Snapshot |> Result.isError then
                    Loader.writeLock session.Snapshot |> ignore

                let outputRoot = Path.GetFullPath outputDirectory

                let staging =
                    Path.Combine(Path.GetTempPath(), "buk-build-" + Guid.NewGuid().ToString("N"))

                Directory.CreateDirectory staging |> ignore

                use stagingCleanup =
                    { new IDisposable with
                        member _.Dispose() =
                            try
                                Directory.Delete(staging, true)
                            with _ ->
                                () }

                let work = compilationWork session.Cancellation session.Queries.Limits

                let compiled, loadDirectDependencies, compileDependency =
                    libraryCompiler work session.Snapshot staging

                session.Snapshot.Dependencies
                |> List.fold
                    (fun state (_, dependency) ->
                        state
                        |> Result.bind (fun () -> compileDependency dependency |> Result.map ignore))
                    (Ok())
                |> Result.bind (fun () -> loadDirectDependencies session.Snapshot.Dependencies)
                |> Result.bind (sourceFreeImports session.Snapshot session.Snapshot)
                |> Result.bind (fun imports ->
                    querySourceFree work (fun () ->
                        compileSourceFreeModules
                            work
                            (Some session.BorrowDiagnostics)
                            session.Snapshot.Manifest.Name
                            (FfiBindgen.authenticate session.Snapshot)
                            (FfiBindgen.authenticateTrusted session.Snapshot)
                            (FfiBindgen.authenticateCanonicalStd session.Snapshot)
                            true
                            None
                            session.Snapshot.Target
                            (Text.fileId session.Snapshot.EntrySource)
                            (Text.bytes session.Snapshot.EntrySource)
                            imports)
                    |> Result.mapError sourceFreeFailure
                    |> Result.bind (fun compilation ->
                        let dependencyObjects =
                            compiled.Values
                            |> Seq.map (fun (_, objectPath, _) -> objectPath)
                            |> Seq.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right))
                            |> Seq.toList

                        let dependencyBodies =
                            compiled.Values |> Seq.map (fun (_, _, mir) -> mir) |> Seq.toList

                        Directory.CreateDirectory outputRoot |> ignore
                        let stem = session.Snapshot.Manifest.Name

                        let objectPath =
                            Path.Combine(outputRoot, stem + (if OperatingSystem.IsWindows() then ".obj" else ".o"))

                        let executablePath =
                            Path.Combine(outputRoot, stem + (if OperatingSystem.IsWindows() then ".exe" else ""))

                        File.WriteAllBytes(objectPath, compilation.Artifact.ObjectBytes)

                        let publishedObjects =
                            dependencyObjects
                            |> List.map (fun source ->
                                let target = Path.Combine(outputRoot, Path.GetFileName source)
                                File.Copy(source, target, true)

                                File.Copy(
                                    Path.ChangeExtension(source, ".bki"),
                                    Path.ChangeExtension(target, ".bki"),
                                    true
                                )

                                target)

                        resolveNativePlan session.Snapshot
                        |> Result.mapError InfrastructureFailure
                        |> Result.bind (fun (nativeInputs, nativeOrder, runtime) ->
                            LinkPlan.createManyWithNative
                                session.Snapshot.Target
                                linker
                                (objectPath :: publishedObjects)
                                executablePath
                                nativeInputs
                                nativeOrder
                                runtime
                            |> Result.mapError InfrastructureFailure)
                        |> Result.bind (LinkPlan.verify >> Result.mapError InfrastructureFailure)
                        |> Result.bind (fun verifiedPlan ->
                            let plan = LinkPlan.value verifiedPlan
                            let start = ProcessStartInfo(plan.LinkerPath)
                            start.UseShellExecute <- false
                            start.RedirectStandardOutput <- true
                            start.RedirectStandardError <- true

                            for argument in plan.Arguments do
                                start.ArgumentList.Add argument

                            use childProcess = Process.Start start
                            let standardOutput = childProcess.StandardOutput.ReadToEnd()
                            let standardError = childProcess.StandardError.ReadToEnd()
                            childProcess.WaitForExit()

                            if childProcess.ExitCode <> 0 then
                                Error(
                                    InfrastructureFailure
                                        $"LNK006 linker failed ({childProcess.ExitCode}): {standardOutput}{standardError}"
                                )
                            else
                                for payload in plan.Runtime.Payloads do
                                    let destination = Path.GetFullPath(payload.Destination, outputRoot)
                                    let directory = Path.GetDirectoryName destination

                                    if not (String.IsNullOrEmpty directory) then
                                        Directory.CreateDirectory directory |> ignore

                                    File.Copy(payload.SourcePath, destination, true)

                                Ok
                                    { ExecutablePath = executablePath
                                      ObjectPath = objectPath
                                      Bound = compilation.ProjectionBound
                                      HirText = Hir.dump compilation.Hir
                                      MirText = Pipeline.dump compilation.Mir
                                      LlvmText = compilation.Artifact.LlvmText })))
            with problem ->
                Error(InfrastructureFailure $"CMP001 {problem}"))

    let build manifestPath outputDirectory =
        buildWithSession (createSession manifestPath) true outputDirectory

    let semanticReport operation manifestPath =
        createSession manifestPath
        |> Result.bind (fun ((session, _) as resolved) ->
            if session.Snapshot.Dependencies.IsEmpty then
                semanticReportSingle operation manifestPath
            elif operation <> "concurrency" then
                semanticReportSingle operation manifestPath
            else
                let output =
                    Path.Combine(Path.GetTempPath(), "buk-concurrency-" + Guid.NewGuid().ToString("N"))

                try
                    buildWithSession (Ok resolved) false output
                    |> Result.map (fun artifact ->
                        { SchemaVersion = 1
                          Operation = operation
                          SourceFingerprint = Text.hash session.Snapshot.EntrySource |> ContentHash.value
                          Diagnostics = []
                          Facts = semanticFacts operation artifact.Bound []
                          Fixes = []
                          Tests = [] })
                finally
                    if Directory.Exists output then
                        Directory.Delete(output, true))

    let private emitResolved manifestPath single select =
        createSession manifestPath
        |> Result.bind (fun ((session, _) as resolved) ->
            if session.Snapshot.Dependencies.IsEmpty then
                single manifestPath
            else
                let output =
                    Path.Combine(Path.GetTempPath(), "buk-emit-" + Guid.NewGuid().ToString("N"))

                try
                    buildWithSession (Ok resolved) false output |> Result.map select
                finally
                    if Directory.Exists output then
                        Directory.Delete(output, true))

    let emitHir manifestPath =
        emitResolved manifestPath emitHirSingle _.HirText

    let emitMir manifestPath =
        emitResolved manifestPath emitMirSingle _.MirText

    let emitLlvm manifestPath =
        emitResolved manifestPath emitLlvmSingle _.LlvmText

    let resolvePackages manifestPath =
        createSession manifestPath
        |> Result.map (fun (session, _) -> Loader.writeLock session.Snapshot)

    let buildLocked manifestPath outputDirectory =
        createSession manifestPath
        |> Result.bind (fun ((session, _) as resolved) ->
            Loader.verifyLock session.Snapshot
            |> Result.mapError (List.map (projectDiagnostic Project) >> UserDiagnostics)
            |> Result.bind (fun _ -> buildWithSession (Ok resolved) false outputDirectory))

    let package manifestPath archivePath =
        createSession manifestPath
        |> Result.bind (fun ((session, _) as resolved) ->
            if session.Snapshot.Manifest.Kind <> "executable" then
                Error(InfrastructureFailure "PKG001 only executable products can be packaged")
            else
                let staging =
                    Path.Combine(Path.GetTempPath(), "buk-package-" + Guid.NewGuid().ToString("N"))

                try
                    try
                        buildWithSession (Ok resolved) true staging
                        |> Result.bind (fun artifact ->
                            let output = Path.GetFullPath archivePath
                            let directory = Path.GetDirectoryName output

                            if not (String.IsNullOrEmpty directory) then
                                Directory.CreateDirectory directory |> ignore

                            let temporary = output + "." + Guid.NewGuid().ToString("N") + ".tmp"

                            try
                                let writeArchive () =
                                    use stream =
                                        new FileStream(
                                            temporary,
                                            FileMode.CreateNew,
                                            FileAccess.Write,
                                            FileShare.None,
                                            4096,
                                            FileOptions.WriteThrough
                                        )

                                    do
                                        use archive = new ZipArchive(stream, ZipArchiveMode.Create, true)
                                        let timestamp = DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero)

                                        let entry executable (name: string) =
                                            let entry =
                                                archive.CreateEntry(name.Replace('\\', '/'), CompressionLevel.Optimal)

                                            entry.LastWriteTime <- timestamp

                                            entry.ExternalAttributes <-
                                                (if executable then 0o100755 else 0o100644) <<< 16

                                            entry

                                        let addContent executable name (content: ReadOnlyMemory<byte>) =
                                            use destination = (entry executable name).Open()
                                            destination.Write(content.Span)

                                        let addFile executable name path =
                                            use destination = (entry executable name).Open()
                                            use source = File.OpenRead path
                                            source.CopyTo destination

                                        addContent false "buk.toml" session.Snapshot.ManifestContent

                                        addContent
                                            false
                                            "buk.lock"
                                            (ReadOnlyMemory<byte>(Loader.lockBytes session.Snapshot))

                                        Directory.GetFiles(staging, "*", SearchOption.AllDirectories)
                                        |> Array.filter (fun path ->
                                            let extension = Path.GetExtension path
                                            extension <> ".obj" && extension <> ".o" && extension <> ".bki")
                                        |> Array.sortWith (fun left right ->
                                            StringComparer.Ordinal.Compare(left, right))
                                        |> Array.iter (fun path ->
                                            addFile
                                                (Path.GetFullPath path = Path.GetFullPath artifact.ExecutablePath)
                                                ("bin/" + Path.GetRelativePath(staging, path))
                                                path)

                                    stream.Flush(true)

                                writeArchive ()
                                File.Move(temporary, output, true)
                                Ok output
                            finally
                                if File.Exists temporary then
                                    File.Delete temporary)
                    with problem ->
                        Error(InfrastructureFailure $"PKG002 {problem.Message}")
                finally
                    if Directory.Exists staging then
                        Directory.Delete(staging, true))
