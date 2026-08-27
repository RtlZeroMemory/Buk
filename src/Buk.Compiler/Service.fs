namespace Buk.Compiler

open System
open System.Collections.Generic
open System.Diagnostics
open System.IO
open System.Text.RegularExpressions
open System.Threading
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax

type CompilerFailure =
    | UserDiagnostics of Diagnostic list
    | InfrastructureFailure of string

type BuildArtifact =
    { ExecutablePath: string
      ObjectPath: string
      LlvmText: string }

type SourceFreeCompilation =
    { Contracts: DeclarationContract list
      TypeApplications: TypeApplicationContract list
      FixedArrays: FixedArrayContract list
      Conformances: ConformanceContract list
      Relations: RelationSummary list
      Generics: GenericCapsule list
      PublicContract: ContentHash }

type SourceFreeConsumerFailure =
    | DependencyFailure of BkiError
    | ConsumerDiagnostics of Diagnostic list
    | ConsumerVerification of string

type SourceFreeConsumerCompilation =
    { Hir: VerifiedHir
      Mir: VerifiedCodegenReady
      Artifact: BackendArtifact }

type private RehydratedDeclarationId =
    | RehydratedType of TypeId
    | RehydratedFunction of FunctionId * BodyId
    | RehydratedInterface of InterfaceId

type SourceFreeDependency =
    private
        { Bundle: VerifiedBundle
          Cohort: string
          Context: SemanticContext
          LocalDeclarations: Map<StableKey, RehydratedDeclarationId> }

type private CompilerSession(snapshot: WorkspaceSnapshot, queries: QueryExecutor) =
    let cancellation = CancellationToken.None
    let semantics = SemanticContext.create ()
    let builtins = SemanticContext.builtins semantics

    let borrowDiagnostics body =
        let source = Text.content snapshot.EntrySource
        let keywords = Set.ofList [ "change"; "let"; "take"; "using"; "var" ]

        let names range =
            if range.Start < 0 || range.Start + range.Length > source.Length then
                []
            else
                Regex.Matches(source.Substring(range.Start, range.Length), "[A-Za-z_][A-Za-z0-9_]*")
                |> Seq.cast<Match>
                |> Seq.map _.Value
                |> Seq.filter (keywords.Contains >> not)
                |> Seq.toList

        let placeName fallback takeLast origin =
            origin
            |> Option.bind (fun range ->
                match names range with
                | [] -> None
                | values -> Some(if takeLast then List.last values else List.head values))
            |> Option.defaultValue fallback

        let loanName =
            function
            | SharedLoan -> "shared loan"
            | ExclusiveLoan -> "exclusive lending loan"
            | BackingLoan -> "authenticated backing"
            | InvalidationLoan
            | NextChangeRetentionLoan -> "next conflicting Change invalidator"
            | ResetInvalidationLoan
            | ResetRetentionLoan -> "reset invalidator"
            | RewindInvalidationLoan
            | RewindRetentionLoan -> "rewind invalidator"
            | ReleaseInvalidationLoan
            | ReleaseRetentionLoan -> "release invalidator"
            | GenerationBoundLoan -> "generation bound"

        let conflictName =
            function
            | ResetInvalidationLoan
            | ResetRetentionLoan -> "reset"
            | RewindInvalidationLoan
            | RewindRetentionLoan -> "rewind"
            | ReleaseInvalidationLoan
            | ReleaseRetentionLoan -> "release"
            | _ -> "Next/Change"

        let rank conflict =
            match conflict.LoanKind with
            | ExclusiveLoan -> 0
            | InvalidationLoan
            | ResetInvalidationLoan
            | RewindInvalidationLoan
            | ReleaseInvalidationLoan -> 1
            | SharedLoan -> 2
            | BackingLoan -> 3
            | _ -> 4

        let conflicts = Pipeline.borrowConflicts body

        conflicts
        |> List.groupBy (fun conflict -> conflict.FunctionId, conflict.Item, conflict.ConflictAt)
        |> List.map (fun (_, grouped) ->
            let conflict = grouped |> List.minBy rank
            let origins = Pipeline.borrowConflictOrigins body conflict

            let sourceName =
                placeName
                    $"local#{LocalId.value conflict.Source.Root}"
                    conflict.SourceParameterIndex.IsSome
                    origins.SourceOrigin

            let itemName =
                placeName $"local#{LocalId.value conflict.Item.Root}" false origins.ItemOrigin

            let backingNames =
                List.zip conflict.Backings origins.BackingOrigins
                |> List.map (fun ((backing, parameterIndex), origin) ->
                    placeName $"local#{LocalId.value backing.Root}" parameterIndex.IsSome origin)

            let conflictOrigin = origins.ConflictOrigin |> Option.orElse origins.FunctionOrigin

            let related =
                [ origins.SourceOrigin; origins.IssuedOrigin; origins.WitnessUseOrigin ]
                @ origins.BackingOrigins
                |> List.choose id
                |> List.distinct

            { Id = "SEM202"
              Category = Semantic
              Stage = "borrow"
              FileId = Some(Text.fileId snapshot.EntrySource)
              Range = conflictOrigin
              Message =
                $"conflicting {conflictName conflict.LoanKind} on source place '{sourceName}' while yielded item '{itemName}' remains live"
              Related = related
              Notes =
                [ $"yielded item: {itemName}"; $"authenticated relation source: {sourceName}" ]
                @ (if backingNames.IsEmpty then
                       [ "storage backing: none" ]
                   else
                       backingNames |> List.map (fun backing -> $"storage backing: {backing}"))
                @ [ $"relation witness: {loanName conflict.LoanKind}"
                    "loan issue: related source span"
                    (if origins.WitnessUseOrigin.IsSome then
                         "witness use: related source span reachable on the conflicting CFG path"
                     else
                         "witness use: none")
                    "conflicting activation: primary source span" ] })
        |> Diagnostics.order

    let query key compute fingerprint =
        match queries.Evaluate(QueryKey.create key, cancellation, compute, fingerprint) with
        | Ok value -> Ok value
        | Error QueryError.Cancelled -> Error(InfrastructureFailure "QRY001 compilation cancelled")
        | Error(QueryError.Cycle keys) ->
            let cycle = String.concat " -> " keys
            Error(InfrastructureFailure $"QRY002 query cycle: {cycle}")
        | Error(QueryError.Failed failure) -> Error failure

    member _.Snapshot = snapshot
    member _.Queries = queries
    member _.BorrowDiagnostics(body) = borrowDiagnostics body

    member _.Workspace() =
        query "Manifest:package" (fun () -> Ok snapshot) _.Identity

    member this.Parse() =
        query
            "ParseFile:entry"
            (fun () ->
                query "SourceText:entry" (fun () -> this.Workspace() |> Result.map _.EntrySource) Text.hash
                |> Result.map Parser.parse)
            (Parser.dump >> ContentHash.ofString)

    member this.ModuleHeader() =
        query "ModuleHeader:entry" (fun () -> this.Parse()) (Parser.dump >> ContentHash.ofString)

    member this.Typecheck() =
        query
            "TypecheckBody:Main"
            (fun () ->
                this.ModuleHeader()
                |> Result.map (fun tree ->
                    Binding.bindModule semantics tree
                    |> Result.bind (EntryPoint.validateExecutable builtins)))
            (function
             | Ok program -> ContentHash.ofString (sprintf "ok|%A" program)
             | Error diagnostics ->
                 diagnostics
                 |> Diagnostics.order
                 |> List.map Diagnostics.render
                 |> String.concat "\n"
                 |> fun text -> ContentHash.ofString $"error|{text}")

    member this.Diagnostics() =
        query
            "Diagnostics:entry"
            (fun () ->
                this.Typecheck()
                |> Result.map (function
                    | Ok _ -> []
                    | Error diagnostics -> Diagnostics.order diagnostics))
            (Diagnostics.order
             >> List.map Diagnostics.render
             >> String.concat "\n"
             >> ContentHash.ofString)

    member this.Bind() =
        this.Typecheck()
        |> Result.bind (function
            | Ok program -> Ok program
            | Error diagnostics ->
                this.Diagnostics()
                |> Result.bind (fun _ -> Error(UserDiagnostics(Diagnostics.order diagnostics))))

    member this.HirBody() =
        query "HirBody:Main" (fun () -> this.Bind() |> Result.map Hir.lower) Hir.fingerprint

    member this.Hir() =
        query
            "VerifyHir:Main"
            (fun () ->
                this.HirBody()
                |> Result.bind (Hir.verify builtins >> Result.mapError InfrastructureFailure))
            (Hir.dump >> ContentHash.ofString)

    member this.MirGeneric() =
        query "MirGeneric:Main" (fun () -> this.Hir() |> Result.map (Pipeline.lower builtins)) Pipeline.fingerprint

    member this.InstantiatedMir() =
        query
            "InstantiateMir:Main"
            (fun () ->
                this.MirGeneric()
                |> Result.bind (fun body ->
                    match Pipeline.instantiate body with
                    | Ok instantiated -> Ok instantiated
                    | Error problem when problem = "MIR061 conflicting imported boundary relation" ->
                        match borrowDiagnostics body with
                        | [] -> Error(InfrastructureFailure problem)
                        | diagnostics -> Error(UserDiagnostics diagnostics)
                    | Error problem -> Error(InfrastructureFailure problem)))
            Pipeline.fingerprint

    member this.SpecializedMir() =
        query
            "SpecializeMir:Main"
            (fun () ->
                this.InstantiatedMir()
                |> Result.bind (Pipeline.specialize >> Result.mapError InfrastructureFailure))
            Pipeline.fingerprint

    member this.PrimitiveMir() =
        query
            "PrimitiveMir:Main"
            (fun () ->
                this.SpecializedMir()
                |> Result.bind (Pipeline.primitive >> Result.mapError InfrastructureFailure))
            Pipeline.fingerprint

    member this.Mir() =
        query
            "CodegenReadyMir:Main"
            (fun () ->
                this.PrimitiveMir()
                |> Result.bind (Pipeline.codegenReady >> Result.mapError InfrastructureFailure))
            (Pipeline.dump >> ContentHash.ofString)

    member this.CodegenUnit() =
        query
            "CodegenUnit:Main"
            (fun () ->
                this.Mir()
                |> Result.bind (Abi.plan snapshot.Target >> Result.mapError InfrastructureFailure))
            (fun unit -> ContentHash.ofString (Pipeline.dump unit.Mir + unit.Abi.Target.Triple + unit.Abi.Symbol))

    member this.ObjectFile() =
        query
            "ObjectFile:Main"
            (fun () ->
                this.CodegenUnit()
                |> Result.bind (Backend.emitObject >> Result.mapError InfrastructureFailure))
            (fun artifact -> ContentHash.ofBytes artifact.ObjectBytes)

[<RequireQualifiedAccess>]
module Service =
    let private projectDiagnostic category (problem: ProjectError) : Diagnostic =
        { Id = problem.Id
          Category = category
          Stage = "project"
          FileId = None
          Range = None
          Message = problem.Message
          Related = []
          Notes = [] }

    let private findLinker () =
        let start = ProcessStartInfo("where.exe", "lld-link.exe")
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

    let projectPackageInterface package cohort builtins (boundModule: BoundModule) targets tooling native =
        let projectionEntry =
            boundModule.Functions
            |> List.tryHead
            |> Option.orElseWith (fun () -> boundModule.FunctionTemplates |> List.tryHead |> Option.map _.Function)

        match projectionEntry with
        | None -> Error(VerificationFailed "BKI222 projection requires a verified semantic body")
        | Some entry ->
            Hir.lower { Module = boundModule; Main = entry }
            |> Hir.verifyLibrary builtins
            |> Result.mapError VerificationFailed
            |> Result.bind (fun verified ->
                Projection.projectModule package cohort builtins boundModule verified targets tooling native)

    let emitPackageInterface trustKey path package cohort builtins boundModule targets tooling native =
        projectPackageInterface package cohort builtins boundModule targets tooling native
        |> Result.bind (fun input -> Projection.emit trustKey path input)

    let loadSourceFreeDependency trustKey package cohort bundlePath =
        Projection.openBundle bundlePath
        |> Result.bind (Projection.authenticate trustKey package cohort)
        |> Result.bind Projection.verify
        |> Result.map (fun bundle ->
            let mutable context = SemanticContext.create ()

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
              LocalDeclarations = locals })

    let compileSourceFree requiredDeclarations dependency =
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

        let applicationsByKey =
            Projection.typeApplications dependency.Bundle
            |> List.map (fun application -> application.TypeKey, application)
            |> Map.ofList

        let fixedArraysByKey =
            Projection.fixedArrays dependency.Bundle
            |> List.map (fun array -> array.TypeKey, array)
            |> Map.ofList

        let declarationKeys key =
            let pending = Collections.Generic.Stack<StableKey>()
            let visited = Collections.Generic.HashSet<StableKey>()
            let declarations = Collections.Generic.HashSet<StableKey>()
            pending.Push key

            while pending.Count > 0 do
                let current = pending.Pop()

                if visited.Add current then
                    if dependency.LocalDeclarations.ContainsKey current then
                        declarations.Add current |> ignore
                    else
                        match Map.tryFind current applicationsByKey, Map.tryFind current fixedArraysByKey with
                        | None, Some array -> pending.Push array.ElementTypeKey
                        | Some application, _ ->
                            pending.Push application.TemplateKey
                            application.ArgumentKeys |> List.iter pending.Push
                        | None, None -> ()

            declarations |> Seq.toList

        let rec closeInterfaces seen pending =
            match pending with
            | [] -> Ok seen
            | key :: rest when Set.contains key seen -> closeInterfaces seen rest
            | key :: rest ->
                require key
                |> Result.bind (fun contract ->
                    let prerequisites =
                        match contract.Shape with
                        | TypeDeclaration type' ->
                            (type'.Fields |> List.map _.TypeKey)
                            @ (type'.Cases |> List.collect _.Fields |> List.map _.TypeKey)
                        | FunctionDeclaration function' ->
                            function'.ResultType :: (function'.FailureType |> Option.toList)
                            @ (function'.Parameters |> List.map _.TypeKey)
                            @ (function'.TakeFailureDispositions
                               |> List.collect (fun (_, dispositions) ->
                                   dispositions
                                   |> List.choose (function
                                       | TransferredContract key
                                       | DischargedContract key
                                       | CommittedContract key -> Some key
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
                                              | CommittedContract key -> Some key
                                              | ReturnedContract -> None)))))

                    let prerequisites = prerequisites |> List.collect declarationKeys |> List.distinct

                    closeInterfaces (Set.add key seen) (prerequisites @ rest))

        closeInterfaces Set.empty requiredDeclarations
        |> Result.bind (requireClosed requiredDeclarations)
        |> Result.bind (fun contracts ->
            let required = contracts |> List.map _.DeclarationKey |> Set.ofList

            let conformances =
                Projection.conformances dependency.Bundle
                |> List.filter (fun conformance ->
                    required.Contains conformance.TargetTypeKey
                    || required.Contains conformance.InterfaceKey
                    || conformance.MemberBindings
                       |> List.exists (fun (contract, bound) -> required.Contains contract || required.Contains bound))

            conformances
            |> List.collect (fun conformance ->
                conformance.InterfaceKey :: (conformance.MemberBindings |> List.map snd))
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

                    let invalidConformance =
                        conformances
                        |> List.tryPick (fun conformance ->
                            Projection.verifyConformanceSemantics
                                (fun hash -> Map.tryFind hash descriptors)
                                contracts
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
                        contracts
                        |> List.choose _.GenericCapsule
                        |> List.distinct
                        |> List.map (fun hash -> Projection.loadGeneric hash dependency.Cohort dependency.Bundle)
                        |> List.fold
                            (fun state value ->
                                state
                                |> Result.bind (fun accumulated ->
                                    value |> Result.map (fun generic -> generic :: accumulated)))
                            (Ok [])
                        |> Result.bind (fun generics ->
                            let generics = List.rev generics
                            let privateContracts = generics |> List.collect _.PrivateDeclarations

                            let rec nodeKeys nodes =
                                nodes
                                |> List.collect (fun node -> node.NodeTypeKey :: node.Keys @ nodeKeys node.Children)

                            let genericPublicKeys =
                                generics
                                |> List.collect (fun capsule ->
                                    capsule.Definitions
                                    |> List.collect (fun definition ->
                                        (definition.Body |> nodeKeys)
                                        @ (definition.TakeFailureDispositions
                                           |> List.collect (fun (_, dispositions) ->
                                               dispositions
                                               |> List.choose (function
                                                   | DischargedContract key
                                                   | CommittedContract key -> Some key
                                                   | ReturnedContract
                                                   | TransferredContract _ -> None)))))
                                |> Set.ofList

                            let genericPublicContracts =
                                Projection.declarations dependency.Bundle
                                |> List.filter (fun contract -> genericPublicKeys.Contains contract.DeclarationKey)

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

                            canonical
                                (fun (value: GenericDefinition) -> value.DefinitionKey)
                                (generics |> List.collect _.Definitions)
                            |> Result.bind (fun _ ->
                                canonical
                                    (fun (value: GenericFunctionApplication) -> value.ApplicationKey)
                                    (generics |> List.collect _.Applications))
                            |> Result.bind (fun _ ->
                                canonical
                                    (fun (value: DeclarationContract) -> value.DeclarationKey)
                                    (contracts @ genericPublicContracts @ privateContracts))
                            |> Result.bind (fun contracts ->
                                let allTypeApplications =
                                    Projection.typeApplications dependency.Bundle
                                    @ (generics |> List.collect _.PrivateTypeApplications)

                                let allFixedArrays =
                                    Projection.fixedArrays dependency.Bundle
                                    @ (generics |> List.collect _.PrivateFixedArrays)

                                let typeRoots = Collections.Generic.HashSet<StableKey>()
                                let addType key = typeRoots.Add key |> ignore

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
                                        | TypeDeclaration type' -> type'.GenericParameters |> List.map snd
                                        | FunctionDeclaration function' ->
                                            function'.GenericParameters |> List.map snd
                                        | InterfaceDeclaration interface' ->
                                            interface'.GenericParameters |> List.map snd)
                                    |> fun keys ->
                                        keys
                                        @ (generics
                                           |> List.collect (fun capsule ->
                                               capsule.Definitions |> List.collect _.GenericParameters))
                                    |> Set.ofList

                                let symbolicTypes = Collections.Generic.HashSet<StableKey>(genericTypeKeys)
                                let mutable symbolicChanged = true

                                while symbolicChanged do
                                    symbolicChanged <- false

                                    for application in allTypeApplications do
                                        if application.ArgumentKeys |> List.exists symbolicTypes.Contains then
                                            symbolicChanged <-
                                                symbolicTypes.Add application.TypeKey || symbolicChanged

                                    for array in allFixedArrays do
                                        if symbolicTypes.Contains array.ElementTypeKey then
                                            symbolicChanged <- symbolicTypes.Add array.TypeKey || symbolicChanged

                                let selectedApplication (application: TypeApplicationContract) =
                                    typeRoots.Contains application.TypeKey
                                    || (typeRoots.Contains application.TemplateKey
                                        && not (symbolicTypes.Contains application.TypeKey))

                                genericPublicKeys |> Set.iter addType

                                for contract in contracts do
                                    addType contract.DeclarationKey

                                    match contract.Shape with
                                    | TypeDeclaration type' ->
                                        type'.GenericParameters |> List.iter (snd >> addType)
                                        type'.Fields |> List.iter (_.TypeKey >> addType)
                                        type'.Cases |> List.collect _.Fields |> List.iter (_.TypeKey >> addType)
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

                                let mutable typeClosureChanged = true

                                while typeClosureChanged do
                                    typeClosureChanged <- false

                                    for application in allTypeApplications do
                                        if selectedApplication application then
                                            for key in
                                                application.TypeKey
                                                :: application.TemplateKey
                                                :: application.ArgumentKeys do
                                                typeClosureChanged <- typeRoots.Add key || typeClosureChanged

                                    for array in allFixedArrays do
                                        if typeRoots.Contains array.TypeKey then
                                            typeClosureChanged <-
                                                typeRoots.Add array.ElementTypeKey || typeClosureChanged

                                let selectedTypeApplications =
                                    allTypeApplications |> List.filter selectedApplication

                                let selectedFixedArrays =
                                    allFixedArrays |> List.filter (fun array -> typeRoots.Contains array.TypeKey)

                                canonical
                                    (fun (value: TypeApplicationContract) -> value.TypeKey)
                                    selectedTypeApplications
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

    let compileSourceFreeConsumer target fileId source requiredDeclarations dependency =
        let overlay =
            if not (Target.isAdmitted target) then
                Error(WrongTarget $"BKI502 target '{target.Triple}' is not admitted")
            else
                Projection.targetHashes dependency.Bundle
                |> List.map (fun hash -> Projection.loadTarget hash target.Triple dependency.Bundle)
                |> List.tryPick (function
                    | Ok value -> Some(Ok value)
                    | Error(WrongTarget _) -> None
                    | Error problem -> Some(Error problem))
                |> Option.defaultValue (Error(WrongTarget $"BKI501 no overlay for target '{target.Triple}'"))
                |> Result.bind (fun value ->
                    let projectedDeclarations = Projection.declarations dependency.Bundle
                    let projectedApplications = Projection.typeApplications dependency.Bundle
                    let projectedArrays = Projection.fixedArrays dependency.Bundle

                    let realizedArrays =
                        Projection.realizedFixedArrayKeys projectedDeclarations projectedApplications projectedArrays

                    let requiredLayouts =
                        ((projectedDeclarations
                          |> List.choose (fun declaration ->
                              match declaration.Shape with
                              | TypeDeclaration { Kind = OpaqueContract _ } -> None
                              | TypeDeclaration _ -> Some declaration.DeclarationKey
                              | _ -> None))
                         @ (projectedApplications |> List.map _.TypeKey))
                        @ (projectedArrays
                           |> List.choose (fun array ->
                               if realizedArrays.Contains array.TypeKey then
                                   Some array.TypeKey
                               else
                                   None))
                        |> Set.ofList

                    if value.PointerBits <> 64 then
                        Error(VerificationFailed "BKI219 target pointer width disagrees with the admitted ABI")
                    elif value.Layouts |> List.map fst |> Set.ofList <> requiredLayouts then
                        Error(VerificationFailed "BKI218 target layout coverage differs from the public ABI type set")
                    else
                        Ok value)

        overlay
        |> Result.mapError DependencyFailure
        |> Result.bind (fun targetOverlay ->
            compileSourceFree requiredDeclarations dependency
            |> Result.mapError DependencyFailure
            |> Result.bind (fun compilation ->
                let mutable context = dependency.Context
                let builtins = SemanticContext.builtins context
                let mutable localDeclarations = dependency.LocalDeclarations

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
                    [ "buk.builtin/i32", builtins.I32
                      "buk.builtin/u8", builtins.U8
                      "buk.builtin/usize", builtins.USize
                      "buk.builtin/bool", builtins.Bool
                      "buk.builtin/Unit", builtins.Unit
                      "buk.builtin/Allocator", builtins.Allocator
                      "buk.builtin/AllocError", builtins.AllocError
                      "buk.builtin/Box", builtins.Box
                      "buk.builtin/View", builtins.View
                      "buk.builtin/MutView", builtins.MutView
                      "buk.builtin/Span", builtins.Span
                      "buk.builtin/MutableSpan", builtins.MutableSpan
                      "buk.builtin/List", builtins.List ]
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

                compilation.TypeApplications
                |> List.iter (fun application ->
                    ensureType application.TypeKey
                    ensureType application.TemplateKey
                    application.ArgumentKeys |> List.iter ensureType)

                compilation.FixedArrays
                |> List.iter (fun array ->
                    ensureType array.TypeKey
                    ensureType array.ElementTypeKey)

                compilation.Contracts
                |> List.iter (fun contract ->
                    match contract.Shape with
                    | TypeDeclaration type' -> type'.GenericParameters |> List.iter (snd >> ensureType)
                    | FunctionDeclaration function' -> function'.GenericParameters |> List.iter (snd >> ensureType)
                    | InterfaceDeclaration interface' ->
                        ensureType interface'.SelfTypeKey
                        interface'.GenericParameters |> List.iter (snd >> ensureType)
                        interface'.AssociatedTypes |> List.iter (fun (_, key, _) -> ensureType key)

                        interface'.Methods
                        |> List.iter (fun method' -> method'.GenericParameters |> List.iter (snd >> ensureType)))

                let resolveType key =
                    Map.tryFind key types
                    |> Option.defaultWith (fun () ->
                        invalidOp $"verified projection type is unavailable: {StableKey.value key}")

                let fieldsByKey = Dictionary<StableKey, FieldId>()
                let casesByKey = Dictionary<StableKey, CaseId>()

                let nestedKey prefix category name =
                    StableKey.create $"{StableKey.value prefix}/{category}/{name}"
                    |> Result.defaultWith (fun _ -> invalidOp "verified declaration produced an invalid nested key")

                let typeContracts =
                    (Projection.declarations dependency.Bundle @ compilation.Contracts)
                    |> List.distinctBy _.DeclarationKey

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

                            let fields = shape.Fields |> List.map (field contract.DeclarationKey)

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
                                      Name = contract.Name
                                      Exported = true
                                      Kind =
                                        match shape.Kind with
                                        | StructContract -> StructType
                                        | ViewStructContract -> ViewStructType
                                        | EnumContract -> EnumType
                                        | FlagsEnumContract -> FlagsEnumType
                                        | UnionContract -> UnionType
                                        | OpaqueContract target -> OpaqueType(resolveType target)
                                      MoveOnlyRoot = shape.MoveOnlyRoot
                                      MustDropRoot = shape.MustDropRoot
                                      Fields = fields |> List.choose id
                                      Cases = cases |> List.choose id
                                      Origin = TextRange.create 0 0 }
                        | _ -> None)

                let applicationsByKey =
                    compilation.TypeApplications
                    |> List.map (fun application -> application.TypeKey, application)
                    |> Map.ofList

                let applicationsByShape =
                    compilation.TypeApplications
                    |> List.map (fun application ->
                        (application.TemplateKey, application.ArgumentKeys), application.TypeKey)
                    |> Map.ofList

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
                        | TypeDeclaration type' -> type'.GenericParameters |> List.map snd
                        | FunctionDeclaration function' -> function'.GenericParameters |> List.map snd
                        | InterfaceDeclaration interface' -> interface'.GenericParameters |> List.map snd)
                    |> Set.ofList

                let symbolicTypes = Collections.Generic.HashSet<StableKey>(genericParameterKeys)
                let mutable symbolicChanged = true

                while symbolicChanged do
                    symbolicChanged <- false

                    for application in compilation.TypeApplications do
                        if application.ArgumentKeys |> List.exists symbolicTypes.Contains then
                            symbolicChanged <- symbolicTypes.Add application.TypeKey || symbolicChanged

                    for array in compilation.FixedArrays do
                        if symbolicTypes.Contains array.ElementTypeKey then
                            symbolicChanged <- symbolicTypes.Add array.TypeKey || symbolicChanged

                let symbolicApplicationTypes =
                    compilation.TypeApplications
                    |> List.choose (fun application ->
                        if symbolicTypes.Contains application.TypeKey then
                            Some(resolveType application.TypeKey)
                        else
                            None)
                    |> Set.ofList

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
                                    resolved[key] <- replacement
                            | Some application, _ ->
                                let arguments = application.ArgumentKeys |> List.map value

                                resolved[key] <-
                                    Map.tryFind (application.TemplateKey, arguments) applicationsByShape
                                    |> Option.defaultValue key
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
                    compilation.TypeApplications
                    |> List.choose (fun application ->
                        let kind =
                            match application.ArgumentKeys with
                            | [ argument ] ->
                                match StableKey.value application.TemplateKey with
                                | "buk.builtin/Box" -> Some(BoxType(resolveType argument))
                                | "buk.builtin/View" -> Some(ViewType(resolveType argument))
                                | "buk.builtin/MutView" -> Some(MutViewType(resolveType argument))
                                | "buk.builtin/Span" -> Some(SpanType(resolveType argument))
                                | "buk.builtin/MutableSpan" -> Some(MutableSpanType(resolveType argument))
                                | "buk.builtin/List" -> Some(ListType(resolveType argument))
                                | _ -> None
                            | _ -> None

                        match kind with
                        | Some kind ->
                            Some
                                { TypeId = resolveType application.TypeKey
                                  Name = StableKey.value application.TypeKey
                                  Exported = true
                                  Kind = kind
                                  MoveOnlyRoot = false
                                  MustDropRoot = false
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

                                    Some
                                        { TypeId = resolveType application.TypeKey
                                          Name = StableKey.value application.TypeKey
                                          Exported = true
                                          Kind =
                                            match shape.Kind with
                                            | StructContract -> StructType
                                            | ViewStructContract -> ViewStructType
                                            | EnumContract -> EnumType
                                            | FlagsEnumContract -> FlagsEnumType
                                            | UnionContract -> UnionType
                                            | OpaqueContract target -> OpaqueType(typeId target)
                                          MoveOnlyRoot = shape.MoveOnlyRoot
                                          MustDropRoot = shape.MustDropRoot
                                          Fields = shape.Fields |> List.map (field application.TypeKey)
                                          Cases = cases
                                          Origin = TextRange.create 0 0 }
                                | _ -> None))
                    |> List.filter (fun definition -> not (symbolicApplicationTypes.Contains definition.TypeId))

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
                                          Name = name }) })
                        | _ -> None)

                let importedTypeApplications =
                    compilation.TypeApplications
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
                                                    nestedKey application.TemplateKey owner field.Name
                                                ),
                                                fieldsByKey.TryGetValue(
                                                    nestedKey application.TypeKey owner field.Name
                                                )
                                            with
                                            | (true, templateField), (true, applicationField) ->
                                                Some(templateField, applicationField)
                                            | _ -> None)

                                    let directFields = fields "field"

                                    let caseFields =
                                        shape.Cases
                                        |> List.collect (fun case' ->
                                            case'.Fields
                                            |> List.choose (fun field ->
                                                let templateCase =
                                                    nestedKey application.TemplateKey "case" case'.Name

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
                                                    nestedKey application.TemplateKey "case" case'.Name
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
                          Concrete = not (symbolicTypes.Contains application.TypeKey) })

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
                                    match Map.tryFind constraint'.InterfaceKey localDeclarations with
                                    | Some(RehydratedInterface requiredId) ->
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
                                                      Name = name })
                                              ParameterNames = method'.Parameters |> List.map _.Name
                                              ParameterUsings = method'.Parameters |> List.map _.IsUsing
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
                                                            | DischargedContract key ->
                                                                match Map.tryFind key localDeclarations with
                                                                | Some(RehydratedFunction(target, _)) ->
                                                                    Some(Discharged target)
                                                                | _ -> None
                                                            | CommittedContract key ->
                                                                match Map.tryFind key localDeclarations with
                                                                | Some(RehydratedFunction(target, _)) ->
                                                                    Some(Committed target)
                                                                | _ -> None)

                                                    if values |> List.forall Option.isSome then
                                                        Some(index, values |> List.choose id)
                                                    else
                                                        None)
                                              ResultType = resolveType method'.ResultType
                                              FailureType = method'.FailureType |> Option.map resolveType
                                              Pure = method'.Pure
                                              NoAlloc = method'.NoAlloc
                                              NoPanic = method'.NoPanic
                                              NoTrap = method'.NoTrap
                                              Relations = relation method'.Relations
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
                                  Name = contract.Name
                                  Exported = true
                                  Parameters =
                                    interface'.GenericParameters
                                    |> List.map (fun (name, key) ->
                                        { TypeId = resolveType key
                                          Name = name })
                                  Constraints = constraints
                                  AssociatedTypes =
                                    interface'.AssociatedTypes
                                    |> List.map (fun (name, key, value) ->
                                        name, resolveType key, value |> Option.map resolveType)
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

                let importedConformances =
                    compilation.Conformances
                    |> List.choose (fun conformance ->
                        match Map.tryFind conformance.InterfaceKey localDeclarations with
                        | Some(RehydratedInterface interfaceId) ->
                            let conformanceId, next = SemanticContext.addConformance context
                            context <- next

                            let associatedTypes, associatedConsts, associatedRelations =
                                (([], [], []), conformance.AssociatedItems)
                                ||> List.fold (fun (types', consts, relations') (name, item) ->
                                    match item with
                                    | AssociatedTypeContract key ->
                                        (name, resolveType key) :: types', consts, relations'
                                    | AssociatedConstContract value ->
                                        let interface' =
                                            importedInterfaces |> List.find (_.InterfaceId >> (=) interfaceId)

                                        let _, typeId, _ =
                                            interface'.AssociatedConsts
                                            |> List.find (fun (item, _, _) -> item = name)

                                        types', (name, constant typeId value) :: consts, relations'
                                    | AssociatedRelationContract hash ->
                                        types', consts, (name, ExactRelation relations[hash]) :: relations')

                            let bindings =
                                conformance.MemberBindings
                                |> List.choose (fun (contract, bound) ->
                                    match
                                        Map.tryFind contract localDeclarations, Map.tryFind bound localDeclarations
                                    with
                                    | Some(RehydratedFunction(contractId, _)), Some(RehydratedFunction(boundId, _)) ->
                                        Some(contractId, boundId)
                                    | _ -> None)

                            Some
                                { ConformanceId = conformanceId
                                  TargetTypeId = resolveType conformance.TargetTypeKey
                                  InterfaceId = interfaceId
                                  InterfaceArguments = conformance.InterfaceArguments |> List.map resolveType
                                  AssociatedTypes = List.rev associatedTypes
                                  AssociatedConsts = List.rev associatedConsts
                                  AssociatedRelations = List.rev associatedRelations
                                  MethodBindings = bindings }
                        | _ -> None)

                let importedTemplates =
                    compilation.Generics
                    |> List.collect _.Definitions
                    |> List.distinctBy _.DefinitionKey
                    |> fun definitions ->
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

                        let applications =
                            compilation.Generics
                            |> List.collect _.Applications
                            |> List.distinctBy _.ApplicationKey

                        let applicationIds =
                            applications
                            |> List.map (fun application ->
                                let functionId, next = SemanticContext.addFunction context
                                context <- next
                                let bodyId, next = SemanticContext.addBody context
                                context <- next
                                application.ApplicationKey, (functionId, bodyId))
                            |> Map.ofList

                        let resolveDefinitionType (definition: GenericDefinition) key =
                            Map.tryFind key definitionTypes[definition.DefinitionKey]
                            |> Option.orElseWith (fun () -> Map.tryFind key types)

                        let resolveAll values =
                            if values |> List.forall Option.isSome then
                                Some(values |> List.choose id)
                            else
                                None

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
                                    match
                                        resolveDefinitionType definition constraint'.SubjectTypeKey,
                                        Map.tryFind constraint'.InterfaceKey localDeclarations,
                                        constraint'.ArgumentTypeKeys
                                        |> List.map (resolveDefinitionType definition)
                                        |> resolveAll
                                    with
                                    | Some subject, Some(RehydratedInterface interfaceId), Some arguments ->
                                        Some
                                            { Subject = subject
                                              InterfaceId = interfaceId
                                              Arguments = arguments }
                                    | _ -> None)
                                |> resolveAll

                            match parameterTypes, resultType, failureType, constraints with
                            | None, _, _, _ -> Error "BKI230 generic parameter type is unavailable"
                            | _, None, _, _ -> Error "BKI231 generic result type is unavailable"
                            | _, _, None, _ -> Error "BKI232 generic failure type is unavailable"
                            | _, _, _, None -> Error "BKI237 generic constraint is unavailable"
                            | Some parameterTypes, Some resultType, Some failureType, Some constraints ->
                                Ok
                                    { Function =
                                        { FunctionId = functionId
                                          BodyId = bodyId
                                          Name = (StableKey.value definition.DefinitionKey).Split('/') |> Array.last
                                          LinkName = StableKey.value definition.DefinitionKey
                                          OwnerTypeId = None
                                          IsCleanup = definition.IsCleanup
                                          HasReceiver =
                                            definition.Parameters
                                            |> List.tryHead
                                            |> Option.exists (fun parameter -> parameter.Name = "self")
                                          ParameterNames = definition.Parameters |> List.map _.Name
                                          ParameterUsings = definition.Parameters |> List.map _.IsUsing
                                          ParameterModes = definition.Parameters |> List.map _.Mode
                                          ParameterTypes = parameterTypes
                                          TakeFailureDispositions = []
                                          ResultType = resultType
                                          FailureType = failureType
                                          NoAlloc = definition.NoAlloc
                                          MayPanic = definition.MayPanic
                                          MayTrap = definition.MayTrap
                                          Relations = relation definition.Relations }
                                      GenericParameters =
                                        definition.GenericParameters
                                        |> List.mapi (fun index key ->
                                            { TypeId = genericType definition index key
                                              Name = (StableKey.value key).Split('/') |> Array.last })
                                      Constraints = constraints
                                      Pure = definition.Pure
                                      NoAlloc = definition.NoAlloc })
                        |> List.fold
                            (fun state value ->
                                state
                                |> Result.bind (fun accumulated ->
                                    value |> Result.map (fun template -> template :: accumulated)))
                            (Ok [])
                        |> Result.map List.rev
                        |> Result.bind (fun headers ->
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
                                          IsUsing = header.Function.ParameterUsings[index]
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

                                let resolveFunction key =
                                    Map.tryFind key definitionIds
                                    |> Option.map fst
                                    |> Option.orElseWith (fun () ->
                                        Map.tryFind key applicationIds |> Option.map fst)
                                    |> Option.orElseWith (fun () ->
                                        match Map.tryFind key localDeclarations with
                                        | Some(RehydratedFunction(functionId, _)) -> Some functionId
                                        | _ -> None)

                                let resolveInterface key =
                                    match Map.tryFind key localDeclarations with
                                    | Some(RehydratedInterface interfaceId) -> Some interfaceId
                                    | _ -> None

                                let takeFailureDispositions =
                                    let sequence values =
                                        values
                                        |> List.fold
                                            (fun state value ->
                                                state
                                                |> Result.bind (fun accumulated ->
                                                    value |> Result.map (fun item -> item :: accumulated)))
                                            (Ok [])
                                        |> Result.map List.rev

                                    definition.TakeFailureDispositions
                                    |> List.map (fun (index, dispositions) ->
                                        dispositions
                                        |> List.map (function
                                            | ReturnedContract -> Ok Returned
                                            | TransferredContract key ->
                                                resolveDefinitionType definition key
                                                |> Option.map (Transferred >> Ok)
                                                |> Option.defaultValue (
                                                    Error
                                                        "BKI229 generic take-failure type identity is unavailable"
                                                )
                                            | DischargedContract key ->
                                                resolveFunction key
                                                |> Option.map (Discharged >> Ok)
                                                |> Option.defaultValue (
                                                    Error
                                                        "BKI229 generic take-failure discharge identity is unavailable"
                                                )
                                            | CommittedContract key ->
                                                resolveFunction key
                                                |> Option.map (Committed >> Ok)
                                                |> Option.defaultValue (
                                                    Error
                                                        "BKI229 generic take-failure commit identity is unavailable"
                                                ))
                                        |> sequence
                                        |> Result.map (fun dispositions -> index, dispositions))
                                    |> sequence

                                takeFailureDispositions
                                |> Result.bind (fun takeFailureDispositions ->
                                    Projection.rehydrateGenericBody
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
                                    |> Result.map (fun statements ->
                                        { Body =
                                            { BodyId = bodyId
                                              FunctionId = functionId
                                              OwnerTypeId = None
                                              IsCleanup = definition.IsCleanup
                                              HasReceiver = header.Function.HasReceiver
                                              Pure = header.Pure
                                              NoAlloc = header.NoAlloc
                                              Relations = header.Function.Relations
                                              Parameters = parameters
                                              TakeFailureDispositions = takeFailureDispositions
                                              ResultType = header.Function.ResultType
                                              FailureType = header.Function.FailureType
                                              Statements = statements
                                              Origin = TextRange.create 0 0 }
                                          Parameters =
                                            header.GenericParameters
                                            |> List.map (fun parameter -> { TypeId = parameter.TypeId }) })))
                            |> List.fold
                                (fun state value ->
                                    state
                                    |> Result.bind (fun accumulated ->
                                        value |> Result.map (fun template -> template :: accumulated)))
                                (Ok [])
                            |> Result.bind (fun templates ->
                                applications
                                |> List.map (fun application ->
                                    match
                                        Map.tryFind application.TemplateKey definitionIds,
                                        application.ArgumentKeys
                                        |> List.map (fun key ->
                                            match genericTypeIds.TryGetValue key with
                                            | true, typeId -> Some typeId
                                            | _ -> Map.tryFind key types)
                                        |> resolveAll
                                    with
                                    | Some(templateFunctionId, _), Some arguments ->
                                        let functionId, bodyId = applicationIds[application.ApplicationKey]

                                        Ok(
                                            { FunctionId = functionId
                                              BodyId = bodyId
                                              TemplateFunctionId = templateFunctionId
                                              Arguments = arguments
                                              LocalIds = []
                                              Concrete = application.Concrete }
                                            : HirFunctionApplication
                                        )
                                    | _ -> Error "BKI238 generic application identity is unavailable")
                                |> List.fold
                                    (fun state value ->
                                        state
                                        |> Result.bind (fun accumulated ->
                                            value |> Result.map (fun application -> application :: accumulated)))
                                    (Ok [])
                                |> Result.map (fun applications ->
                                    headers, List.rev templates, List.rev applications)))

                let importedFunctions =
                    compilation.Contracts
                    |> List.choose (fun contract ->
                        match contract.Shape, Map.tryFind contract.DeclarationKey localDeclarations with
                        | FunctionDeclaration callable, Some(RehydratedFunction(functionId, bodyId)) when
                            contract.GenericCapsule.IsNone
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
                                            | DischargedContract key ->
                                                match Map.tryFind key localDeclarations with
                                                | Some(RehydratedFunction(target, _)) -> Some(Discharged target)
                                                | _ -> None
                                            | CommittedContract key ->
                                                match Map.tryFind key localDeclarations with
                                                | Some(RehydratedFunction(target, _)) -> Some(Committed target)
                                                | _ -> None)
                                        |> fun resolved ->
                                            if resolved |> List.forall Option.isSome then
                                                Some(index, resolved |> List.choose id)
                                            else
                                                None)

                                if dispositions |> List.forall Option.isSome then
                                    Some
                                        { FunctionId = functionId
                                          BodyId = bodyId
                                          Name = contract.Name
                                          LinkName = contract.CodeSymbol |> Option.get
                                          IsCleanup = callable.IsCleanup
                                          OwnerTypeId =
                                            types
                                            |> Map.toSeq
                                            |> Seq.tryPick (fun (key, typeId) ->
                                                if
                                                    (StableKey.value contract.DeclarationKey)
                                                        .StartsWith(
                                                            StableKey.value key + "/member/",
                                                            StringComparison.Ordinal
                                                        )
                                                then
                                                    Some typeId
                                                else
                                                    None)
                                          HasReceiver = callable.HasReceiver
                                          ParameterNames = callable.Parameters |> List.map _.Name
                                          ParameterUsings = callable.Parameters |> List.map _.IsUsing
                                          ParameterModes = callable.Parameters |> List.map _.Mode
                                          ParameterTypes =
                                            callable.Parameters |> List.map (_.TypeKey >> resolveType)
                                          TakeFailureDispositions = dispositions |> List.choose id
                                          ResultType = resolveType callable.ResultType
                                          FailureType = callable.FailureType |> Option.map resolveType
                                          NoAlloc = callable.NoAlloc
                                          MayPanic = callable.MayPanic
                                          MayTrap = callable.MayTrap
                                          Relations = relation }
                                else
                                    None)
                        | _ -> None)

                importedTemplates
                |> Result.mapError ConsumerVerification
                |> Result.bind (fun (importedTemplates, importedHirTemplates, importedHirApplications) ->
                    Text.admit fileId source
                    |> Result.mapError ConsumerVerification
                    |> Result.map Parser.parse
                    |> Result.bind (fun tree ->
                        Binding.bindModuleWithImports
                            importedTypeDefinitions
                            importedTypeTemplates
                            importedTypeApplications
                            importedFixedArrays
                            importedFunctions
                            importedTemplates
                            importedInterfaces
                            importedConformances
                            context
                            tree
                        |> Result.mapError ConsumerDiagnostics
                        |> Result.map (fun bound -> bound, importedHirTemplates, importedHirApplications)))
                |> Result.bind (fun (bound, importedHirTemplates, importedHirApplications) ->
                    EntryPoint.validateExecutable builtins bound
                    |> Result.mapError ConsumerDiagnostics
                    |> Result.map (fun program -> program, importedHirTemplates, importedHirApplications))
                |> Result.map (fun (program, importedHirTemplates, importedHirApplications) ->
                    let hir = Hir.lower program

                    let importedById =
                        importedHirTemplates
                        |> List.map (fun template -> template.Body.FunctionId, template)
                        |> Map.ofList

                    let mutable applicationContext = program.Module.Context

                    let typeApplications =
                        hir.TypeApplications
                        |> List.map (fun application -> application.TypeId, application)
                        |> Map.ofList

                    let typeApplicationsByKey =
                        hir.TypeApplications
                        |> List.map (fun application ->
                            (application.TemplateTypeId, application.Arguments), application)
                        |> Map.ofList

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

                    let substituteType _ substitution root =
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

                                match Map.tryFind typeId typeApplications, fixedArrays.TryGetValue typeId with
                                | None, (false, _) -> resolved[typeId] <- typeId
                                | None, (true, array) ->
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
                                | Some application, _ ->
                                    let arguments = application.Arguments |> List.map value

                                    resolved[typeId] <-
                                        typeApplicationsByKey
                                        |> Map.tryFind (application.TemplateTypeId, arguments)
                                        |> Option.map _.TypeId
                                        |> Option.defaultValue typeId
                            | None when active.Add typeId ->
                                pending.Push(typeId, true)

                                match Map.tryFind typeId typeApplications, fixedArrays.TryGetValue typeId with
                                | Some application, _ ->
                                    application.Arguments
                                    |> List.rev
                                    |> List.iter (fun dependency -> pending.Push(dependency, false))
                                | None, (true, array) -> pending.Push(array.ElementTypeId, false)
                                | _ -> ()
                            | None -> resolved[typeId] <- typeId

                        value root

                    let typeTemplates =
                        hir.TypeTemplates
                        |> List.map (fun template -> template.Definition.TypeId, template)
                        |> Map.ofList

                    for application in hir.TypeApplications do
                        if application.Concrete then
                            match Map.tryFind application.TemplateTypeId typeTemplates with
                            | Some template when template.Parameters.Length = application.Arguments.Length ->
                                let substitution =
                                    List.zip template.Parameters application.Arguments
                                    |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                                    |> Map.ofList

                                (template.Definition.Fields
                                 @ (template.Definition.Cases |> List.collect _.Fields))
                                |> List.iter (fun field ->
                                    substituteType Set.empty substitution field.Type |> ignore)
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

                    let byKey =
                        Collections.Generic.Dictionary<FunctionId * TypeId list, HirFunctionApplication>()

                    for application in importedHirApplications @ hir.FunctionApplications do
                        pending.Enqueue application
                        byId[application.FunctionId] <- application
                        byKey[(application.TemplateFunctionId, application.Arguments)] <- application
                        usedFunctions.Add application.FunctionId |> ignore
                        usedBodies.Add application.BodyId |> ignore

                    let rec allocateApplication () =
                        let functionId, next = SemanticContext.addFunction applicationContext
                        applicationContext <- next
                        let bodyId, next = SemanticContext.addBody applicationContext
                        applicationContext <- next

                        if usedFunctions.Add functionId && usedBodies.Add bodyId then
                            functionId, bodyId
                        else
                            allocateApplication ()

                    while pending.Count > 0 do
                        let outer = pending.Dequeue()

                        match Map.tryFind outer.TemplateFunctionId importedById with
                        | None -> ()
                        | Some template when outer.Arguments.Length = template.Parameters.Length ->
                            let substitution =
                                List.zip template.Parameters outer.Arguments
                                |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                                |> Map.ofList

                            Hir.bodyTypes template.Body
                            |> List.iter (substituteType Set.empty substitution >> ignore)

                            for target in Hir.bodyCallTargets template.Body do
                                match byId.TryGetValue target with
                                | true, nested ->
                                    let arguments =
                                        nested.Arguments |> List.map (substituteType Set.empty substitution)

                                    let key = nested.TemplateFunctionId, arguments

                                    if not (byKey.ContainsKey key) then
                                        let functionId, bodyId = allocateApplication ()

                                        let application =
                                            { nested with
                                                FunctionId = functionId
                                                BodyId = bodyId
                                                Arguments = arguments
                                                Concrete = outer.Concrete }

                                        byId.Add(functionId, application)
                                        byKey.Add(key, application)
                                        pending.Enqueue application
                                | _ -> ()
                        | Some _ -> ()

                    let applications =
                        byKey.Values
                        |> Seq.toList
                        |> List.map (fun application ->
                            match Map.tryFind application.TemplateFunctionId importedById with
                            | None -> application
                            | Some template ->
                                let localIds =
                                    Hir.bodyLocals template.Body
                                    |> List.map (fun source ->
                                        let target, next = SemanticContext.addLocal applicationContext
                                        applicationContext <- next
                                        source, target)

                                { application with LocalIds = localIds })

                    { hir with
                        FunctionTemplates = importedHirTemplates @ hir.FunctionTemplates
                        FunctionApplications = applications
                        FixedArrays = hir.FixedArrays @ (generatedFixedArrays |> Seq.toList) })
                |> Result.bind (Hir.verify builtins >> Result.mapError ConsumerVerification)
                |> Result.bind (fun hir ->
                    Pipeline.lower builtins hir
                    |> Pipeline.instantiate
                    |> Result.bind Pipeline.specialize
                    |> Result.bind Pipeline.primitive
                    |> Result.bind Pipeline.codegenReady
                    |> Result.mapError ConsumerVerification
                    |> Result.bind (fun mir ->
                        Abi.plan target mir
                        |> Result.bind (fun unit ->
                            let planned =
                                unit.Layout.Types |> List.map (fun value -> value.TypeId, value) |> Map.ofList

                            let mismatch =
                                targetOverlay.Layouts
                                |> List.tryPick (fun (key, contract) ->
                                    match Map.tryFind key types with
                                    | None -> None
                                    | Some typeId ->
                                        match Map.tryFind typeId planned with
                                        | Some layout when
                                            layout.Size = contract.Size && layout.Alignment = contract.Alignment
                                            ->
                                            None
                                        | Some _ -> Some(StableKey.value key)
                                        | None -> None)

                            match mismatch with
                            | Some key -> Error $"BKI503 target layout mismatch for '{key}'"
                            | None -> Backend.emitObject unit)
                        |> Result.mapError ConsumerVerification
                        |> Result.map (fun artifact ->
                            { Hir = hir
                              Mir = mir
                              Artifact = artifact })))))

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

    let private createSession manifestPath =
        match Target.admittedHost (), findLinker () with
        | Error problem, _ -> Error(UserDiagnostics [ projectDiagnostic Unsupported problem ])
        | _, None -> Error(InfrastructureFailure "TOOL001 lld-link.exe was not found")
        | Ok target, Some linker ->
            let linkerHash =
                File.ReadAllBytes linker |> ContentHash.ofBytes |> ContentHash.value

            let toolchain = $"dotnet-10.0.303|llvm-20.1.2|lld-link:{linkerHash}"

            match Loader.load manifestPath target "release" toolchain with
            | Ok snapshot -> Ok(CompilerSession(snapshot, QueryExecutor()), Path.GetFullPath linker)
            | Error problems ->
                if
                    problems
                    |> List.exists (fun problem -> problem.Kind = ProjectErrorKind.Infrastructure)
                then
                    Error(
                        InfrastructureFailure(
                            problems
                            |> List.map (fun problem -> $"{problem.Id} {problem.Message}")
                            |> String.concat Environment.NewLine
                        )
                    )
                else
                    let diagnostics =
                        problems
                        |> List.map (fun problem ->
                            let category =
                                match problem.Kind with
                                | ProjectErrorKind.Unsupported -> Unsupported
                                | ProjectErrorKind.Manifest
                                | ProjectErrorKind.Input -> Project
                                | ProjectErrorKind.Infrastructure -> Infrastructure

                            projectDiagnostic category problem)

                    Error(UserDiagnostics diagnostics)

    let emitHir manifestPath =
        createSession manifestPath
        |> Result.bind (fun (session, _) -> session.Hir())
        |> Result.map Hir.dump

    let emitMir manifestPath =
        createSession manifestPath
        |> Result.bind (fun (session, _) -> session.Mir())
        |> Result.map Pipeline.dump

    let emitLlvm manifestPath =
        createSession manifestPath
        |> Result.bind (fun (session, _) -> session.CodegenUnit())
        |> Result.bind (Backend.render >> Result.mapError InfrastructureFailure)

    let explainBorrow manifestPath =
        createSession manifestPath
        |> Result.bind (fun (session, _) ->
            session.MirGeneric()
            |> Result.map (fun body ->
                match session.BorrowDiagnostics body with
                | [] ->
                    match Pipeline.borrowRelationExplanations body with
                    | [] -> "borrow: no conflicting live loans\n"
                    | relations ->
                        "borrow: normalized associated relations\n"
                        + (relations |> List.map (fun relation -> $"  {relation}\n") |> String.concat "")
                | diagnostics -> diagnostics |> List.map Diagnostics.render |> String.concat Environment.NewLine))

    let queryTrace manifestPath =
        createSession manifestPath
        |> Result.bind (fun (session, _) ->
            session.Diagnostics()
            |> Result.bind (fun _ -> session.CodegenUnit())
            |> Result.map (fun _ -> session.Queries.Records()))

    let build manifestPath outputDirectory =
        createSession manifestPath
        |> Result.bind (fun (session, linker) ->
            session.CodegenUnit()
            |> Result.bind (fun unit ->
                try
                    let outputRoot = Path.GetFullPath outputDirectory
                    Directory.CreateDirectory outputRoot |> ignore
                    let stem = session.Snapshot.Manifest.Name
                    let objectPath = Path.Combine(outputRoot, stem + ".obj")
                    let executablePath = Path.Combine(outputRoot, stem + ".exe")

                    session.ObjectFile()
                    |> Result.bind (fun backendArtifact ->
                        File.WriteAllBytes(objectPath, backendArtifact.ObjectBytes)

                        let usesSystemAllocator =
                            (Pipeline.value unit.Mir).Functions
                            |> List.collect _.Blocks
                            |> List.exists (fun block ->
                                match block.Terminator with
                                | Some(MirSystemBoxAllocate _) -> true
                                | _ -> false)

                        LinkPlan.create session.Snapshot.Target linker objectPath executablePath usesSystemAllocator
                        |> LinkPlan.verify
                        |> Result.mapError InfrastructureFailure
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
                            elif not (File.Exists executablePath) then
                                Error(InfrastructureFailure "LNK007 linker reported success without an executable")
                            else
                                Ok
                                    { ExecutablePath = executablePath
                                      ObjectPath = objectPath
                                      LlvmText = backendArtifact.LlvmText }))
                with problem ->
                    Error(InfrastructureFailure $"CMP001 {problem.Message}")))
