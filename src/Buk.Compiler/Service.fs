namespace Buk.Compiler

open System
open System.Collections.Generic
open System.Diagnostics
open System.IO
open System.Security.Cryptography
open System.Text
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

type SemanticRangeV1 = { Start: int; Length: int }

type SemanticDiagnosticV1 =
    { Id: string
      Severity: string
      Category: string
      Stage: string
      Range: SemanticRangeV1 option
      Message: string
      Related: SemanticRangeV1 list
      Notes: string list }

type SemanticFactV1 =
    { Kind: string
      Subject: string
      Properties: (string * string) list }

type SemanticFixV1 =
    { Id: string
      Applicability: string
      SourceFingerprint: string
      Range: SemanticRangeV1
      Replacement: string
      Message: string
      Facts: (string * string) list }

type SemanticTestResultV1 =
    { Name: string
      Outcome: string
      Details: string list }

type SemanticReportV1 =
    { SchemaVersion: int
      Operation: string
      SourceFingerprint: string
      Diagnostics: SemanticDiagnosticV1 list
      Facts: SemanticFactV1 list
      Fixes: SemanticFixV1 list
      Tests: SemanticTestResultV1 list }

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
    { Bound: BoundModule
      ProjectionBound: BoundModule
      ProjectionDeclarations: DeclarationContract list
      Hir: VerifiedHir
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

        let names (range: TextRange) =
            if range.Start < 0 || range.Start + range.Length > source.Length then
                []
            else
                Regex.Matches(source.Substring(range.Start, range.Length), "[A-Za-z_][A-Za-z0-9_]*")
                |> Seq.cast<Match>
                |> Seq.map _.Value
                |> Seq.filter (keywords.Contains >> not)
                |> Seq.toList

        let placeName fallback takeLast (origin: TextRange option) =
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
    let private projectionCohort = "buk-0.1|projection-2|generic-ir-1|relation-1"

    let private sourceFreeFailure =
        function
        | ConsumerDiagnostics diagnostics -> UserDiagnostics diagnostics
        | problem -> InfrastructureFailure $"{problem}"

    let private trustedStdSourceHashes =
        Map.ofList
            [ "Buk.Std.Memory", "568cd0d3164814b0bd1eddd327f04498cf3613d495728d11bb4cd5d99ac88f21"
              "Buk.Std.Sys", "595d6f6266a638bb050f55d44a995ceb8266f4a8495e1283d372ef25b34ef765" ]

    let private trustedStdPackage packageName source =
        Map.tryFind packageName trustedStdSourceHashes
        |> Option.contains (ContentHash.value (ContentHash.ofBytes source))

    let private isTrustedStdPrimitiveName =
        function
        | "WriteStandardError"
        | "WriteStandardOutput"
        | "WriteStandardOutputBytes"
        | "CurrentProcessArguments"
        | "CurrentProcessId"
        | "SpawnProcess"
        | "WaitProcess"
        | "CloseProcess"
        | "EnvironmentVariableExists"
        | "ProcessArgument"
        | "NativeCodeUnit"
        | "NativeCodeUnitEqualsByte"
        | "OpenFileRead"
        | "OpenFileReadUnits"
        | "ReadFileChunk"
        | "CloseFile"
        | "FindFirstFile"
        | "FindNextFile"
        | "CloseFind"
        | "FindDataIsDirectory"
        | "FindDataIsReparsePoint"
        | "WallClockTicks"
        | "MonotonicTicks"
        | "MonotonicFrequency" -> true
        | _ -> false

    let private authenticateStdPrimitives packageName (bound: BoundModule) =
        if packageName = "Buk.Std.Memory" && bound.Name = "Std.Memory" then
            let builtins = SemanticContext.builtins bound.Context

            match
                bound.Functions
                |> List.tryFind (fun function' -> function'.Name = "TrustedUtf8View")
            with
            | Some function' when
                not function'.Exported
                && function'.Parameters.Length = 1
                && function'.ResultType = builtins.StringView
                ->
                let parameter = function'.Parameters.Head

                let statements =
                    function'.Body.Statements
                    |> List.map (function
                        | BoundReturn(local, _, origin) ->
                            BoundReturn(
                                local,
                                { Kind =
                                    BoundUnary(
                                        BoundSpanUtf8View,
                                        { Kind = BoundLocal parameter.LocalId
                                          Type = parameter.Type
                                          Origin = origin }
                                    )
                                  Type = builtins.StringView
                                  Origin = origin },
                                origin
                            )
                        | statement -> statement)

                Ok
                    { bound with
                        Functions =
                            bound.Functions
                            |> List.map (fun candidate ->
                                if candidate.FunctionId = function'.FunctionId then
                                    { candidate with
                                        Body =
                                            { candidate.Body with
                                                Statements = statements } }
                                else
                                    candidate) }
            | _ -> Error "authenticated Std.Memory UTF-8 bridge has the wrong declaration shape"
        elif packageName = "Buk.Std.Sys" && bound.Name = "Std.Sys" then
            Ok
                { bound with
                    Functions =
                        bound.Functions
                        |> List.map (fun function' ->
                            if isTrustedStdPrimitiveName function'.Name then
                                { function' with
                                    Pure = false
                                    NoAlloc = function'.Name <> "CurrentProcessArguments" }
                            else
                                function') }
        else
            Ok bound

    let private trustedStdPrimitives packageName (bound: BoundModule) =
        if packageName = "Buk.Std.Sys" && bound.Name = "Std.Sys" then
            bound.Functions
            |> List.choose (fun function' ->
                if isTrustedStdPrimitiveName function'.Name then
                    Some(function'.FunctionId, function'.Name)
                else
                    None)
            |> Map.ofList
        else
            Map.empty

    let private usesSystemLibrary body =
        let mir = Pipeline.value body
        let builtins = Pipeline.builtins body

        mir.ModuleName = "Std.Sys"
        || (mir.Functions
            |> List.exists (fun function' ->
                (function'.Parameters
                 |> List.exists (fun parameter -> parameter.Type = builtins.Allocator))
                || (function'.Blocks
                    |> List.exists (fun block ->
                        match block.Terminator with
                        | Some(MirSystemBoxAllocate _)
                        | Some(MirSystemListReserve _) -> true
                        | _ -> false))))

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

    let private toolchainIdentity linker =
        let linkerHash =
            File.ReadAllBytes linker |> ContentHash.ofBytes |> ContentHash.value

        $"dotnet-10.0.303|llvm-20.1.2|lld-link:{linkerHash}"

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
          LocalDeclarations = locals }

    let private loadSourceFreeDependencyWithContext trustKey package cohort bundlePath context =
        Projection.openBundle bundlePath
        |> Result.bind (Projection.authenticate trustKey package cohort)
        |> Result.bind Projection.verify
        |> Result.map (rehydrateSourceFreeDependency context cohort)

    let loadSourceFreeDependency trustKey package cohort bundlePath =
        loadSourceFreeDependencyWithContext trustKey package cohort bundlePath (SemanticContext.create ())

    let compileSourceFree requiredDeclarations dependency =
        let declarations = Projection.declarations dependency.Bundle

        let cleanupByOwner =
            declarations
            |> List.choose (fun contract ->
                match contract.Shape with
                | FunctionDeclaration function' when function'.IsCleanup ->
                    function'.Parameters
                    |> List.tryHead
                    |> Option.map (fun parameter -> parameter.TypeKey, contract.DeclarationKey)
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
                            let memberOwners =
                                contract.DeclarationKey
                                :: (applicationsByKey
                                    |> Map.values
                                    |> Seq.choose (fun application ->
                                        if application.TemplateKey = contract.DeclarationKey then
                                            Some application.TypeKey
                                        else
                                            None)
                                    |> Seq.toList)

                            (match type'.Kind with
                             | OpaqueContract representation -> [ representation ]
                             | _ -> [])
                            @ (type'.Fields |> List.map _.TypeKey)
                            @ (type'.Cases |> List.collect _.Fields |> List.map _.TypeKey)
                            @ (Map.tryFind contract.DeclarationKey cleanupByOwner |> Option.defaultValue [])
                            @ (declarations
                               |> List.choose (fun candidate ->
                                   match candidate.Shape with
                                   | FunctionDeclaration _ when
                                       memberOwners
                                       |> List.exists (fun owner ->
                                           (StableKey.value candidate.DeclarationKey)
                                               .StartsWith(
                                                   StableKey.value owner + "/member/",
                                                   StringComparison.Ordinal
                                               ))
                                       ->
                                       Some candidate.DeclarationKey
                                   | _ -> None))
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
                                (Projection.typeApplications dependency.Bundle)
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

                            let allTypeApplications =
                                Projection.typeApplications dependency.Bundle
                                @ (generics |> List.collect _.PrivateTypeApplications)

                            let allFixedArrays =
                                Projection.fixedArrays dependency.Bundle
                                @ (generics |> List.collect _.PrivateFixedArrays)

                            let genericPublicTypeKeys = HashSet<StableKey>(genericPublicKeys)
                            let mutable genericTypesChanged = true

                            while genericTypesChanged do
                                genericTypesChanged <- false

                                for application in allTypeApplications do
                                    if genericPublicTypeKeys.Contains application.TypeKey then
                                        genericTypesChanged <-
                                            genericPublicTypeKeys.Add application.TemplateKey || genericTypesChanged

                                        for argument in application.ArgumentKeys do
                                            genericTypesChanged <-
                                                genericPublicTypeKeys.Add argument || genericTypesChanged

                                for array in allFixedArrays do
                                    if genericPublicTypeKeys.Contains array.TypeKey then
                                        genericTypesChanged <-
                                            genericPublicTypeKeys.Add array.ElementTypeKey || genericTypesChanged

                            let genericPublicContracts =
                                Projection.declarations dependency.Bundle
                                |> List.filter (fun contract ->
                                    genericPublicTypeKeys.Contains contract.DeclarationKey)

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
                                        match type'.Kind with
                                        | OpaqueContract representation -> addType representation
                                        | _ -> ()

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

                                        interface'.Methods
                                        |> List.iter (fun method' ->
                                            method'.GenericParameters |> List.iter (snd >> addType)
                                            method'.Parameters |> List.iter (_.TypeKey >> addType)
                                            addType method'.ResultType
                                            method'.FailureType |> Option.iter addType)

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

    let private compileSourceFreeModules borrowDiagnostics requireExecutable package target fileId source dependencies =
        let packageName = package |> Option.map StableKey.value |> Option.defaultValue ""

        let trustedPackageName =
            if trustedStdPackage packageName source then
                packageName
            else
                ""

        let mutable librarySymbols = Map.empty
        let mutable compiledBound = None

        let dependencyOverlay (_, dependency: SourceFreeDependency) =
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
                    |> List.map (fun (key, values) -> key, values |> List.map snd |> List.distinct)

                match layouts |> List.tryFind (snd >> List.length >> (<>) 1) with
                | Some(key, _) ->
                    Error(VerificationFailed $"BKI503 target layouts disagree for '{StableKey.value key}'")
                | None ->
                    Ok(
                        Projection.targetOverlay
                            target.Triple
                            64
                            (layouts |> List.map (fun (key, values) -> key, values.Head))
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
            |> Result.bind (fun compilations ->
                let compilation =
                    { Contracts = compilations |> List.collect _.Contracts |> List.distinctBy _.DeclarationKey
                      TypeApplications = compilations |> List.collect _.TypeApplications |> List.distinctBy _.TypeKey
                      FixedArrays = compilations |> List.collect _.FixedArrays |> List.distinctBy _.TypeKey
                      Conformances = compilations |> List.collect _.Conformances |> List.distinctBy _.ConformanceKey
                      Relations = compilations |> List.collect _.Relations |> List.distinctBy _.Hash
                      Generics = compilations |> List.collect _.Generics |> List.distinctBy _.Hash
                      PublicContract =
                        compilations
                        |> List.map (_.PublicContract >> ContentHash.value)
                        |> String.concat "|"
                        |> ContentHash.ofString }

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
                      "buk.builtin/i64", builtins.I64
                      "buk.builtin/u8", builtins.U8
                      "buk.builtin/u16", builtins.U16
                      "buk.builtin/u32", builtins.U32
                      "buk.builtin/usize", builtins.USize
                      "buk.builtin/bool", builtins.Bool
                      "buk.builtin/Unit", builtins.Unit
                      "buk.builtin/StringView", builtins.StringView
                      "buk.builtin/Allocator", builtins.Allocator
                      "buk.builtin/AllocError", builtins.AllocError
                      "buk.builtin/Box", builtins.Box
                      "buk.builtin/View", builtins.View
                      "buk.builtin/MutView", builtins.MutView
                      "buk.builtin/Span", builtins.Span
                      "buk.builtin/MutableSpan", builtins.MutableSpan
                      "buk.builtin/List", builtins.List
                      "buk.builtin/SmallList", builtins.SmallList
                      "buk.builtin/SmallListIterator", builtins.SmallListIterator
                      "buk.builtin/OwnedArray", builtins.OwnedArray ]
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

                let typeApplications =
                    compilation.TypeApplications
                    @ (compilation.Generics |> List.collect _.PrivateTypeApplications)
                    |> List.distinctBy _.TypeKey

                typeApplications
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

                let typeContracts = compilation.Contracts |> List.distinctBy _.DeclarationKey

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
                        | TypeDeclaration type' ->
                            if type'.GenericParameters.IsEmpty then
                                []
                            else
                                contract.DeclarationKey :: (type'.GenericParameters |> List.map snd)
                        | FunctionDeclaration function' -> function'.GenericParameters |> List.map snd
                        | InterfaceDeclaration interface' ->
                            interface'.SelfTypeKey
                            :: ((interface'.GenericParameters |> List.map snd)
                                @ (interface'.AssociatedTypes |> List.map (fun (_, key, _) -> key))
                                @ (interface'.Methods
                                   |> List.collect (fun method' -> method'.GenericParameters |> List.map snd))))
                    |> Set.ofList

                let symbolicTypes = Collections.Generic.HashSet<StableKey>(genericParameterKeys)
                let mutable symbolicChanged = true

                while symbolicChanged do
                    symbolicChanged <- false

                    for application in typeApplications do
                        if application.ArgumentKeys |> List.exists symbolicTypes.Contains then
                            symbolicChanged <- symbolicTypes.Add application.TypeKey || symbolicChanged

                    for array in compilation.FixedArrays do
                        if symbolicTypes.Contains array.ElementTypeKey then
                            symbolicChanged <- symbolicTypes.Add array.TypeKey || symbolicChanged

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

                let mutable callableTypesChanged = true

                while callableTypesChanged do
                    callableTypesChanged <- false

                    for application in typeApplications do
                        if callableTypeKeys.Contains application.TypeKey then
                            callableTypesChanged <-
                                callableTypeKeys.Add application.TemplateKey || callableTypesChanged

                            for argument in application.ArgumentKeys do
                                callableTypesChanged <- callableTypeKeys.Add argument || callableTypesChanged

                    for array in compilation.FixedArrays do
                        if callableTypeKeys.Contains array.TypeKey then
                            callableTypesChanged <- callableTypeKeys.Add array.ElementTypeKey || callableTypesChanged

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
                                          ArgumentKeys = arguments }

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
                                match StableKey.value application.TemplateKey with
                                | "buk.builtin/Box" -> Some(BoxType(resolveType argument))
                                | "buk.builtin/View" -> Some(ViewType(resolveType argument))
                                | "buk.builtin/MutView" -> Some(MutViewType(resolveType argument))
                                | "buk.builtin/Span" -> Some(SpanType(resolveType argument))
                                | "buk.builtin/MutableSpan" -> Some(MutableSpanType(resolveType argument))
                                | "buk.builtin/List" -> Some(ListType(resolveType argument))
                                | "buk.builtin/SmallListIterator" -> Some(OpaqueType(resolveType argument))
                                | "buk.builtin/OwnedArray" -> Some(OwnedArrayType(resolveType argument))
                                | _ -> None
                            | [ element; storage ] when
                                StableKey.value application.TemplateKey = "buk.builtin/SmallList"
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
                                          Kind =
                                            match shape.Kind with
                                            | StructContract -> StructType
                                            | ViewStructContract -> ViewStructType
                                            | EnumContract -> EnumType
                                            | FlagsEnumContract -> FlagsEnumType
                                            | UnionContract -> UnionType
                                            | OpaqueContract _ -> OpaqueType fields.Head.Type
                                          MoveOnlyRoot = shape.MoveOnlyRoot
                                          MustDropRoot = shape.MustDropRoot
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
                                          Name = name }) })
                        | _ -> None)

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
                          Concrete = not (symbolicTypes.Contains application.TypeKey) })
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

                let canonicalDischargeInterfaces =
                    compilation.Contracts
                    |> List.choose (fun contract ->
                        if
                            StableKey.value contract.DeclarationKey = "Buk.Std.Memory/Std.Memory/interface/Discharge"
                        then
                            match Map.tryFind contract.DeclarationKey localDeclarations with
                            | Some(RehydratedInterface interfaceId) -> Some interfaceId
                            | _ -> None
                        else
                            None)
                    |> Set.ofList

                let importedConformances =
                    compilation.Conformances
                    |> List.choose (fun conformance ->
                        match Map.tryFind conformance.InterfaceKey localDeclarations with
                        | Some(RehydratedInterface interfaceId) ->
                            let conformanceId, next = SemanticContext.addConformance context
                            context <- next

                            let interface' = importedInterfaces |> List.find (_.InterfaceId >> (=) interfaceId)

                            let associatedTypes, associatedConsts, associatedRelations =
                                (([], [], []), conformance.AssociatedItems)
                                ||> List.fold (fun (types', consts, relations') (name, item) ->
                                    match item with
                                    | AssociatedTypeContract key ->
                                        (name, resolveType key) :: types', consts, relations'
                                    | AssociatedConstContract value ->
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
                                  AssociatedTypes =
                                    interface'.AssociatedTypes
                                    |> List.map (fun (name, _, _) -> associatedTypes |> List.find (fst >> (=) name))
                                  AssociatedConsts =
                                    interface'.AssociatedConsts
                                    |> List.map (fun (name, _, _) -> associatedConsts |> List.find (fst >> (=) name))
                                  AssociatedRelations =
                                    interface'.AssociatedRelations
                                    |> List.map (fun (name, _) -> associatedRelations |> List.find (fst >> (=) name))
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
                                          DeclarationKey = StableKey.value definition.DefinitionKey
                                          LinkName = StableKey.value definition.DefinitionKey
                                          OwnerTypeId =
                                            types
                                            |> Map.toSeq
                                            |> Seq.tryPick (fun (key, typeId) ->
                                                if
                                                    (StableKey.value definition.DefinitionKey)
                                                        .StartsWith(
                                                            StableKey.value key + "/member/",
                                                            StringComparison.Ordinal
                                                        )
                                                then
                                                    Some typeId
                                                else
                                                    None)
                                          IsCleanup = definition.IsCleanup
                                          HasReceiver =
                                            definition.Parameters
                                            |> List.tryHead
                                            |> Option.exists (fun parameter -> parameter.Name = "self")
                                          ParameterNames = definition.Parameters |> List.map _.Name
                                          ParameterRoles = definition.Parameters |> List.map _.Role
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
                                              OwnerTypeId = header.Function.OwnerTypeId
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
                                          DeclarationKey = StableKey.value contract.DeclarationKey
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
                                          ParameterRoles = callable.Parameters |> List.map _.Role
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
                            canonicalDischargeInterfaces
                            (trustedPackageName = "Buk.Std.Memory")
                            context
                            tree
                        |> Result.mapError ConsumerDiagnostics
                        |> Result.bind (fun bound ->
                            authenticateStdPrimitives trustedPackageName bound
                            |> Result.mapError ConsumerVerification)
                        |> Result.map (fun bound -> bound, importedHirTemplates, importedHirApplications)))
                |> Result.bind (fun (bound, importedHirTemplates, importedHirApplications) ->
                    compiledBound <- Some bound

                    (if requireExecutable then
                         EntryPoint.validateExecutable builtins bound
                     else
                         match package with
                         | None -> Error []
                         | Some package ->
                             Projection.packageFunctionSymbols package bound
                             |> Result.mapError (fun _ -> [])
                             |> Result.bind (fun symbols ->
                                 librarySymbols <- symbols

                                 bound.Functions
                                 |> List.tryHead
                                 |> Option.orElseWith (fun () ->
                                     bound.FunctionTemplates |> List.tryHead |> Option.map _.Function)
                                 |> Option.map (fun entry -> { Module = bound; Main = entry })
                                 |> function
                                     | Some program -> Ok program
                                     | None -> Error []))
                    |> Result.mapError ConsumerDiagnostics
                    |> Result.map (fun program -> program, importedHirTemplates, importedHirApplications))
                |> Result.map (fun (program, importedHirTemplates, importedHirApplications) ->
                    let hir = Hir.lower program

                    let importedById =
                        importedHirTemplates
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

                    let symbolicTypes =
                        (hir.TypeTemplates
                         |> List.collect (fun template ->
                             template.Definition.TypeId :: (template.Parameters |> List.map _.TypeId)))
                        @ (hir.FunctionTemplates
                           |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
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

                    let substituteType concrete substitution root =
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

                                    match
                                        Map.tryFind (application.TemplateTypeId, arguments) typeApplicationsByKey
                                    with
                                    | Some replacement -> resolved[typeId] <- replacement.TypeId
                                    | None when arguments = application.Arguments -> resolved[typeId] <- typeId
                                    | None ->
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
                                              Concrete =
                                                concrete
                                                && (arguments |> List.forall (symbolicTypes.Contains >> not)) }

                                        typeApplications <- Map.add replacement generated typeApplications

                                        typeApplicationsByKey <-
                                            Map.add
                                                (application.TemplateTypeId, arguments)
                                                generated
                                                typeApplicationsByKey

                                        generatedTypeApplications.Add generated
                                        resolved[typeId] <- replacement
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
                                |> List.iter (fun field -> substituteType true substitution field.Type |> ignore)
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
                            |> List.iter (substituteType outer.Concrete substitution >> ignore)

                            for target in Hir.bodyCallTargets template.Body do
                                match byId.TryGetValue target with
                                | true, nested ->
                                    let arguments =
                                        nested.Arguments |> List.map (substituteType outer.Concrete substitution)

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
                        TypeApplications = hir.TypeApplications @ (generatedTypeApplications |> Seq.toList)
                        FunctionTemplates = importedHirTemplates @ hir.FunctionTemplates
                        FunctionApplications = applications
                        FixedArrays = hir.FixedArrays @ (generatedFixedArrays |> Seq.toList) })
                |> Result.bind (
                    (if requireExecutable then
                         Hir.verify builtins
                     else
                         Hir.verifyLibrary builtins)
                    >> Result.mapError ConsumerVerification
                )
                |> Result.bind (fun hir ->
                    let generic = Pipeline.lower builtins hir

                    (match Pipeline.instantiate generic with
                     | Error problem when problem = "MIR061 conflicting imported boundary relation" ->
                         match borrowDiagnostics |> Option.map (fun diagnostics -> diagnostics generic) with
                         | Some(_ :: _ as diagnostics) -> Error(ConsumerDiagnostics diagnostics)
                         | _ -> Error(ConsumerVerification problem)
                     | Error problem -> Error(ConsumerVerification problem)
                     | Ok instantiated -> Ok instantiated)
                    |> Result.bind (Pipeline.specialize >> Result.mapError ConsumerVerification)
                    |> Result.bind (Pipeline.primitive >> Result.mapError ConsumerVerification)
                    |> Result.bind (Pipeline.codegenReady >> Result.mapError ConsumerVerification)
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
                            | None when requireExecutable -> Backend.emitObject unit
                            | None ->
                                Backend.emitTrustedLibraryObject
                                    librarySymbols
                                    (trustedStdPrimitives trustedPackageName compiledBound.Value)
                                    unit)
                        |> Result.mapError ConsumerVerification
                        |> Result.map (fun artifact ->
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
                                        (importedTypeApplications @ compiledBound.Value.TypeApplications)
                                        |> List.distinctBy _.TypeId
                                    FixedArrays =
                                        (importedFixedArrays @ compiledBound.Value.FixedArrays)
                                        |> List.distinctBy _.TypeId }

                            { Bound = compiledBound.Value
                              ProjectionBound = projectionBound
                              ProjectionDeclarations = compilation.Contracts
                              Hir = hir
                              Mir = mir
                              Artifact = artifact })))))

    let private compileSourceFreeModule requireExecutable package target fileId source requiredDeclarations dependency =
        compileSourceFreeModules
            None
            requireExecutable
            package
            target
            fileId
            source
            [ requiredDeclarations, dependency ]

    let compileSourceFreeConsumer target fileId source requiredDeclarations dependency =
        compileSourceFreeModule true None target fileId source requiredDeclarations dependency

    let compilePublishedSourceFree target fileId source packages =
        match findLinker () with
        | None -> Error(ConsumerVerification "TOOL001 lld-link.exe was not found")
        | Some linker ->
            let trustKey = SHA256.HashData(Encoding.UTF8.GetBytes(toolchainIdentity linker))

            let rec load context dependencies remaining =
                match remaining with
                | [] -> Ok(List.rev dependencies)
                | (package, path, names) :: rest ->
                    loadSourceFreeDependencyWithContext trustKey package projectionCohort path context
                    |> Result.mapError (sprintf "%A" >> ConsumerVerification)
                    |> Result.bind (fun dependency ->
                        let required =
                            Projection.declarations dependency.Bundle
                            |> List.filter (fun declaration -> names |> List.contains declaration.Name)
                            |> List.map _.DeclarationKey

                        load dependency.Context ((required, dependency) :: dependencies) rest)

            load (SemanticContext.create ()) [] packages
            |> Result.bind (compileSourceFreeModules None true None target fileId source)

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
            let toolchain = toolchainIdentity linker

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

    let private semanticRange (range: TextRange) : SemanticRangeV1 =
        { Start = range.Start
          Length = range.Length }

    let private semanticDiagnostic (diagnostic: Diagnostic) : SemanticDiagnosticV1 =
        { Id = diagnostic.Id
          Severity = "error"
          Category = $"{diagnostic.Category}"
          Stage = diagnostic.Stage
          Range = diagnostic.Range |> Option.map semanticRange
          Message = diagnostic.Message
          Related = diagnostic.Related |> List.map semanticRange
          Notes = diagnostic.Notes }

    let private semanticFix fingerprint (candidate: CanonicalFixCandidate) : SemanticFixV1 =
        { Id = candidate.Id
          Applicability = "machine-applicable"
          SourceFingerprint = fingerprint
          Range = semanticRange candidate.Range
          Replacement = candidate.Replacement
          Message = candidate.Message
          Facts = candidate.Facts }

    let private semanticFacts operation (bound: BoundModule) borrowFacts =
        let builtins = SemanticContext.builtins bound.Context

        let builtinNames =
            Map.ofList
                [ builtins.I32, "i32"
                  builtins.I64, "i64"
                  builtins.U8, "u8"
                  builtins.U16, "u16"
                  builtins.U32, "u32"
                  builtins.USize, "usize"
                  builtins.Bool, "bool"
                  builtins.Unit, "Unit"
                  builtins.StringView, "StringView"
                  builtins.Allocator, "Allocator"
                  builtins.AllocError, "AllocError" ]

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
                | Discharged functionId ->
                    "Discharged("
                    + (Map.tryFind functionId functionNames |> Option.defaultValue "cleanup")
                    + ")"
                | Committed functionId ->
                    "Committed("
                    + (Map.tryFind functionId functionNames |> Option.defaultValue "commit")
                    + ")"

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
        | "test" -> checkFacts ()
        | _ -> []

    let private sourceCanonicalFixes fingerprint (source: string) (tree: SyntaxTree) (program: ExecutableProgram) =
        let expressionRange =
            function
            | IntegerExpression token
            | StringExpression token
            | BooleanExpression(token, _)
            | NameExpression token -> token.Range
            | PassingExpression(_, _, range)
            | FailExpression(_, range)
            | CatchExpression(_, _, range)
            | AttemptExpression(_, range)
            | TryExpression(_, range)
            | PanicExpression range
            | TrapExpression range
            | LabeledExpression(_, _, range)
            | UnaryExpression(_, _, range)
            | BinaryExpression(_, _, _, range)
            | BracketExpression(_, _, range)
            | CallExpression(_, _, range)
            | MemberExpression(_, _, range)
            | ProductExpression(_, _, range)
            | FixedArrayExpression(_, range)
            | FixedArrayRepeatExpression(_, _, range)
            | MatchExpression(_, _, range)
            | IsExpression(_, _, range)
            | ClosureExpression(_, _, _, range)
            | InvalidExpression range -> range

        let patternRange =
            function
            | WildcardPattern range
            | CasePattern(_, _, _, range)
            | ProductPattern(_, _, _, range)
            | IntegerRangePattern(_, _, _, range) -> range
            | BindingPattern token
            | IntegerPattern token
            | BooleanPattern(token, _) -> token.Range

        let mutable booleanMatches = Set.empty<TextRange>

        let rec collectBound statement =
            match statement with
            | BoundExpressionStatement({ Kind = BoundMatch(_, _, arms, _)
                                         Type = typeId },
                                       range) when
                typeId = (SemanticContext.builtins program.Module.Context).Unit
                && arms.Length = 2
                && arms |> List.forall (fun arm -> arm.Condition.IsNone && arm.Value.Type = typeId)
                && (arms |> List.map _.Pattern |> Set.ofList) = set
                    [ BoundBooleanPattern true; BoundBooleanPattern false ]
                ->
                booleanMatches <- Set.add range booleanMatches
            | BoundIf(_, yes, no, _) ->
                List.iter collectBound yes
                List.iter collectBound no
            | BoundWhile(_, body, _)
            | BoundLoop(body, _)
            | BoundBlock(body, _) -> List.iter collectBound body
            | _ -> ()

        program.Module.Functions
        |> List.collect (_.Body.Statements)
        |> List.iter collectBound

        let slice (range: TextRange) =
            source.Substring(range.Start, range.Length)

        let fixes = ResizeArray<SemanticFixV1>()

        let relationNames =
            set
                [ "borrows"
                  "backed_by"
                  "invalidated_by"
                  "retained_until"
                  "generation_bound"
                  "no_suspend_while_live"
                  "crossing_requirement" ]

        let relationsByOrigin =
            let functions =
                program.Module.Functions
                |> List.map (fun value -> value.Origin, value.Relations)

            let interfaces =
                tree.Interfaces
                |> List.collect (fun syntax ->
                    match
                        syntax.Name
                        |> Option.bind (fun name ->
                            program.Module.Interfaces |> List.tryFind (_.Name >> (=) name.Text))
                    with
                    | Some interface' ->
                        syntax.Methods
                        |> List.choose (fun methodSyntax ->
                            methodSyntax.Name
                            |> Option.bind (fun name ->
                                interface'.Methods
                                |> List.tryFind (_.Name >> (=) name.Text)
                                |> Option.map (fun method' -> methodSyntax.Range, method'.Relations)))
                    | None -> [])

            functions @ interfaces |> Map.ofList

        let presentation (syntax: FunctionSyntax) descriptor =
            let place (value: BoundaryPlace) =
                let root =
                    match value.Root with
                    | ReceiverRoot -> "self"
                    | ResultRoot -> "result"
                    | ParameterRoot index ->
                        syntax.Parameters
                        |> List.tryItem index
                        |> Option.bind _.Name
                        |> Option.map _.Text
                        |> Option.defaultValue $"parameter{index}"

                root + (value.Path |> List.map (fun name -> "." + name) |> String.concat "")

            let exact expected =
                RelationDescriptor.create expected |> Result.contains descriptor

            let relations = RelationDescriptor.relations descriptor

            relations
            |> List.tryPick (function
                | SharedBorrow(target, [ source ]) -> Some(target, source, false)
                | ExclusiveBorrow(target, source) -> Some(target, source, true)
                | _ -> None)
            |> function
                | Some(target, source, exclusive) ->
                    let facts =
                        [ if exclusive then
                              ExclusiveBorrow(target, source)
                          else
                              SharedBorrow(target, [ source ])
                          BackedBy(target, [ source ]) ]

                    let untilChange = facts @ [ InvalidatedBy(target, NextChange source) ]
                    let authority = if exclusive then "Exclusive" else "Shared"

                    if exact untilChange then
                        Some $"relation {place target} = .{authority}UntilChange({place source})"
                    elif exact facts then
                        Some $"relation {place target} = .{authority}From({place source})"
                    else
                        None
                | None ->
                    match relations with
                    | [ RetainedUntil(target, Release owner) ] ->
                        Some $"relation {place target} = .RetainedBy({place owner})"
                    | _ -> None

        let collectBoundaryPresentation (syntax: FunctionSyntax) =
            if syntax.DeclarationOnly && not syntax.Effects.IsEmpty then
                let exactItems =
                    syntax.Effects
                    |> List.filter (fun item ->
                        item.Tokens
                        |> List.tryHead
                        |> Option.exists (fun token -> relationNames.Contains token.Text))

                match exactItems, Map.tryFind syntax.Range relationsByOrigin with
                | _ :: _, Some relations ->
                    presentation syntax relations
                    |> Option.iter (fun normal ->
                        let retained =
                            syntax.Effects
                            |> List.except exactItems
                            |> List.map (fun item -> slice item.Range)

                        let replacement = String.concat ", " (retained @ [ normal ])
                        let first, last = syntax.Effects.Head, syntax.Effects |> List.last

                        fixes.Add(
                            { Id = "CAN007"
                              Applicability = "machine-applicable"
                              SourceFingerprint = fingerprint
                              Range =
                                semanticRange (
                                    TextRange.create
                                        first.Range.Start
                                        (TextRange.finish last.Range - first.Range.Start)
                                )
                              Replacement = replacement
                              Message = "exact boundary atoms have one canonical finite presentation"
                              Facts = [ "proof", "normalized-relation-equality" ] }
                        ))
                | _ -> ()

        let rec collectSyntax statement =
            match statement with
            | IfStatement(IsExpression(NameExpression subject, _, _), _, _, range) as ladder ->
                let rec flatten expected cases statement =
                    match statement with
                    | IfStatement(IsExpression(NameExpression current, (CasePattern _ as pattern), _),
                                  [ ReturnStatement(Some value, _) ],
                                  [ nested ],
                                  _) when current.Text = expected -> flatten expected ((pattern, value) :: cases) nested
                    | ReturnStatement(Some fallback, _) -> Some(List.rev cases, fallback)
                    | _ -> None

                match flatten subject.Text [] ladder with
                | Some(cases, fallback) when cases.Length >= 2 ->
                    let arms =
                        cases
                        |> List.map (fun (pattern, value) ->
                            $"{slice (patternRange pattern)} => {slice (expressionRange value)}")
                        |> fun values -> values @ [ $"_ => {slice (expressionRange fallback)}" ]
                        |> String.concat ", "

                    fixes.Add(
                        { Id = "CAN009"
                          Applicability = "machine-applicable"
                          SourceFingerprint = fingerprint
                          Range = semanticRange range
                          Replacement = $"return match {subject.Text} {{ {arms}, }};"
                          Message = "repeated closed-subject is ladder is one exhaustive match"
                          Facts = [ "proof", "same-local-case-return-ladder" ] }
                    )
                | _ -> ()

                match ladder with
                | IfStatement(_, yes, no, _) ->
                    List.iter collectSyntax yes
                    List.iter collectSyntax no
                | _ -> ()
            | ExpressionStatement(MatchExpression(subject, arms, _), range) when booleanMatches.Contains range ->
                let trueArm =
                    arms
                    |> List.find (fun arm ->
                        match arm.Pattern with
                        | BooleanPattern(_, true) -> true
                        | _ -> false)

                let falseArm =
                    arms
                    |> List.find (fun arm ->
                        match arm.Pattern with
                        | BooleanPattern(_, false) -> true
                        | _ -> false)

                fixes.Add(
                    { Id = "CAN003"
                      Applicability = "machine-applicable"
                      SourceFingerprint = fingerprint
                      Range = semanticRange range
                      Replacement =
                        $"if {slice (expressionRange subject)} {{ {slice (expressionRange trueArm.Value)}; }} else {{ {slice (expressionRange falseArm.Value)}; }}"
                      Message = "Boolean-complete Unit match is identical to if/else control"
                      Facts = [ "proof", "closed-bool-unit-match" ] }
                )
            | IfStatement(_, yes, no, _) ->
                List.iter collectSyntax yes
                List.iter collectSyntax no
            | WhileStatement(_, body, _)
            | ForStatement(_, _, body, _)
            | LoopStatement(body, _)
            | DeferStatement(body, _)
            | BlockStatement(body, _) -> List.iter collectSyntax body
            | _ -> ()

        let rec containsLocal local (expression: BoundExpression) =
            let any values =
                values |> List.exists (containsLocal local)

            match expression.Kind with
            | BoundLocal value -> value = local
            | BoundTransfer(_, _, value)
            | BoundOpaquePack(_, value)
            | BoundErasedPack(_, _, value)
            | BoundPass(_, _, _, _, value)
            | BoundUnary(_, value)
            | BoundField(value, _)
            | BoundIs(value, _, _, _)
            | BoundFail(_, value, _, _)
            | BoundAttempt(value, _, _, _, _)
            | BoundTryResult(value, _, _, _, _, _, _, _) -> containsLocal local value
            | BoundCall(_, _, _, values)
            | BoundBoxCreate(_, _, values)
            | BoundInterfaceCall(_, _, _, _, _, values)
            | BoundSumCase(_, _, values)
            | BoundFixedArray values -> any values
            | BoundListReserve(owner, capacity, _)
            | BoundBinary(owner, _, capacity) -> any [ owner; capacity ]
            | BoundListAdd(_, owner, value, _, _, _, _)
            | BoundSmallListSet(owner, _, value, _, _, _, _) -> any [ owner; value ]
            | BoundProduct(_, fields) -> fields |> List.exists (snd >> containsLocal local)
            | BoundFixedArrayRepeat(value, _) -> containsLocal local value
            | BoundMatch(subject, _, arms, _) ->
                containsLocal local subject
                || (arms
                    |> List.exists (fun arm ->
                        arm.Condition |> Option.exists (containsLocal local)
                        || containsLocal local arm.Value))
            | BoundCatch(value, _, handler, _) -> containsLocal local value || containsLocal local handler
            | _ -> false

        let rec assigns local statement =
            match statement with
            | BoundAssignment(target, _, _) -> target = local
            | BoundIf(_, yes, no, _) -> List.exists (assigns local) yes || List.exists (assigns local) no
            | BoundWhile(_, body, _)
            | BoundLoop(body, _)
            | BoundBlock(body, _) -> List.exists (assigns local) body
            | _ -> false

        let collectMutableMerge (syntax: FunctionSyntax) (bound: BoundFunction) =
            let rec scan syntaxStatements boundStatements =
                match syntaxStatements, boundStatements with
                | BindingStatement(Mutable, Some name, _, initial, bindingRange) :: IfStatement(condition,
                                                                                                [ AssignmentStatement(trueName,
                                                                                                                      trueValue,
                                                                                                                      _) ],
                                                                                                [ AssignmentStatement(falseName,
                                                                                                                      falseValue,
                                                                                                                      _) ],
                                                                                                ifRange) :: syntaxRest,
                  BoundLocalDeclaration(local, true, boundInitial, _) :: BoundIf(boundCondition,
                                                                                 [ BoundAssignment(trueLocal,
                                                                                                   boundTrue,
                                                                                                   _) ],
                                                                                 [ BoundAssignment(falseLocal,
                                                                                                   boundFalse,
                                                                                                   _) ],
                                                                                 _) :: boundRest when
                    name.Text = trueName.Text
                    && name.Text = falseName.Text
                    && local = trueLocal
                    && local = falseLocal
                    && (match boundInitial.Kind with
                        | BoundInt32Constant _
                        | BoundInt64Constant _
                        | BoundUnsignedConstant _
                        | BoundStringConstant _
                        | BoundBooleanConstant _
                        | BoundUnitConstant -> true
                        | _ -> false)
                    && not (containsLocal local boundCondition)
                    && not (containsLocal local boundTrue)
                    && not (containsLocal local boundFalse)
                    && not (boundRest |> List.exists (assigns local))
                    ->
                    fixes.Add(
                        { Id = "CAN005"
                          Applicability = "machine-applicable"
                          SourceFingerprint = fingerprint
                          Range =
                            semanticRange (
                                TextRange.create bindingRange.Start (TextRange.finish ifRange - bindingRange.Start)
                            )
                          Replacement =
                            $"let {name.Text} = match {slice (expressionRange condition)} {{ true => {slice (expressionRange trueValue)}, false => {slice (expressionRange falseValue)}, }};"
                          Message = "single-merge mutable local is an immutable match result"
                          Facts = [ "proof", "single-assignment-closed-bool-merge" ] }
                    )

                    scan syntaxRest boundRest
                | _ :: syntaxRest, _ :: boundRest -> scan syntaxRest boundRest
                | _ -> ()

            scan syntax.Body bound.Body.Statements

        let functions =
            tree.Functions
            @ (tree.Types |> List.collect _.Methods)
            @ (tree.Interfaces |> List.collect _.Methods)
            @ (tree.Conformances |> List.collect _.Methods)

        functions |> List.iter collectBoundaryPresentation

        functions
        |> List.iter (fun syntax ->
            program.Module.Functions
            |> List.tryFind (_.Origin >> (=) syntax.Range)
            |> Option.iter (collectMutableMerge syntax))

        functions |> List.collect _.Body |> List.iter collectSyntax
        fixes |> Seq.toList

    let private authenticatedIteratorRelationFixes (session: CompilerSession) fingerprint (tree: SyntaxTree) =
        session.Hir()
        |> Result.map (fun original ->
            let source = Text.content session.Snapshot.EntrySource

            tree.Conformances
            |> List.filter (fun conformance -> conformance.Interface.Name |> Option.exists (_.Text >> (=) "Iterator"))
            |> List.collect _.AssociatedRelations
            |> List.filter (fun relation -> relation.Name |> Option.exists (_.Text >> (=) "ItemRelation"))
            |> List.choose (fun relation ->
                let padded =
                    source
                        .Remove(relation.Range.Start, relation.Range.Length)
                        .Insert(relation.Range.Start, System.String(' ', relation.Range.Length))

                match Text.admit tree.FileId (Encoding.UTF8.GetBytes padded) with
                | Error _ -> None
                | Ok candidateSource ->
                    let candidateSnapshot =
                        { session.Snapshot with
                            EntrySource = candidateSource
                            Identity = Text.hash candidateSource }

                    let candidate = CompilerSession(candidateSnapshot, QueryExecutor())

                    match candidate.Hir() with
                    | Ok value when Hir.dump value = Hir.dump original ->
                        Some
                            { Id = "CAN008"
                              Applicability = "machine-applicable"
                              SourceFingerprint = fingerprint
                              Range = semanticRange relation.Range
                              Replacement = ""
                              Message = "Iterator ItemRelation is uniquely inferred from authenticated Next truth"
                              Facts = [ "proof", "source-equivalent-verified-hir"; "associated-item", "ItemRelation" ] }
                    | _ -> None))

    let private authenticatedBodyRelationFixes (session: CompilerSession) fingerprint (tree: SyntaxTree) =
        session.Hir()
        |> Result.map (fun original ->
            let source = Text.content session.Snapshot.EntrySource

            let relationNames =
                set
                    [ "borrows"
                      "backed_by"
                      "invalidated_by"
                      "retained_until"
                      "generation_bound"
                      "no_suspend_while_live"
                      "crossing_requirement" ]

            let functions =
                tree.Functions
                @ (tree.Types |> List.collect _.Methods)
                @ (tree.Conformances |> List.collect _.Methods)

            functions
            |> List.choose (fun function' ->
                let exactItems =
                    function'.Effects
                    |> List.filter (fun item ->
                        item.Tokens
                        |> List.tryHead
                        |> Option.exists (fun token -> relationNames.Contains token.Text))

                if function'.DeclarationOnly || exactItems.IsEmpty then
                    None
                else
                    let retained = function'.Effects |> List.except exactItems
                    let first, last = function'.Effects.Head, function'.Effects |> List.last

                    let range =
                        TextRange.create first.Range.Start (TextRange.finish last.Range - first.Range.Start)

                    let replacement =
                        retained
                        |> List.map (fun item -> source.Substring(item.Range.Start, item.Range.Length))
                        |> String.concat ", "

                    let padded = replacement.PadRight(range.Length)

                    let candidateText =
                        source.Remove(range.Start, range.Length).Insert(range.Start, padded)

                    match Text.admit tree.FileId (Encoding.UTF8.GetBytes candidateText) with
                    | Error _ -> None
                    | Ok candidateSource ->
                        let candidateSnapshot =
                            { session.Snapshot with
                                EntrySource = candidateSource
                                Identity = Text.hash candidateSource }

                        match CompilerSession(candidateSnapshot, QueryExecutor()).Hir() with
                        | Ok value when Hir.dump value = Hir.dump original ->
                            Some
                                { Id = "CAN006"
                                  Applicability = "machine-applicable"
                                  SourceFingerprint = fingerprint
                                  Range = semanticRange range
                                  Replacement = replacement
                                  Message = "body relation source is identical to authenticated inferred truth"
                                  Facts = [ "proof", "source-equivalent-verified-hir" ] }
                        | _ -> None))

    let private allocatorMigrationFixes fingerprint (tree: SyntaxTree) =
        let functions =
            tree.Functions
            @ (tree.Types |> List.collect _.Methods)
            @ (tree.Interfaces |> List.collect _.Methods)
            @ (tree.Conformances |> List.collect _.Methods)

        functions
        |> List.collect _.Parameters
        |> List.choose (fun parameter ->
            if
                parameter.Role = UsingCapability
                && parameter.Type.Name |> Option.exists (_.Text >> (=) "Allocator")
            then
                Some
                    { Id = "CAN010"
                      Applicability = "machine-applicable"
                      SourceFingerprint = fingerprint
                      Range =
                        { Start = parameter.Range.Start
                          Length = parameter.Type.Range.Start - parameter.Range.Start }
                      Replacement = "in: "
                      Message = "allocator storage uses the dedicated StorageDestination role"
                      Facts = [ "proof", "allocator-role-migration" ] }
            else
                None)

    let semanticReport operation manifestPath =
        let admitted =
            set [ "check"; "allocation"; "borrow"; "iterator"; "ownership"; "failure"; "test" ]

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

    let applySemanticFix (source: byte array) (fix: SemanticFixV1) =
        match Text.admit (SourceFileId.create 1) source with
        | Error problem -> Error $"SVC002 source is not valid UTF-8: {problem}"
        | Ok admitted when ContentHash.value (Text.hash admitted) <> fix.SourceFingerprint ->
            Error "SVC003 source fingerprint does not match the fix snapshot"
        | Ok admitted ->
            let text = Text.content admitted
            let range = fix.Range

            if range.Start < 0 || range.Length < 0 || range.Start + range.Length > text.Length then
                Error "SVC004 fix range is outside the authenticated source"
            else
                Ok(Encoding.UTF8.GetBytes(text.Remove(range.Start, range.Length).Insert(range.Start, fix.Replacement)))

    let applySemanticFixes (source: byte array) (fixes: SemanticFixV1 list) =
        match Text.admit (SourceFileId.create 1) source with
        | Error problem -> Error $"SVC002 source is not valid UTF-8: {problem}"
        | Ok admitted ->
            let fingerprint = ContentHash.value (Text.hash admitted)

            if fixes |> List.exists (fun fix -> fix.SourceFingerprint <> fingerprint) then
                Error "SVC003 source fingerprint does not match the fix snapshot"
            else
                let ordered = fixes |> List.sortByDescending _.Range.Start

                let invalid =
                    ordered
                    |> List.pairwise
                    |> List.exists (fun (right, left) -> left.Range.Start + left.Range.Length > right.Range.Start)

                if invalid then
                    Error "SVC005 semantic fixes overlap"
                else
                    let text = Text.content admitted

                    if
                        ordered
                        |> List.exists (fun fix ->
                            fix.Range.Start < 0
                            || fix.Range.Length < 0
                            || fix.Range.Start + fix.Range.Length > text.Length)
                    then
                        Error "SVC004 fix range is outside the authenticated source"
                    else
                        ordered
                        |> List.fold
                            (fun (value: string) (fix: SemanticFixV1) ->
                                value
                                    .Remove(fix.Range.Start, fix.Range.Length)
                                    .Insert(fix.Range.Start, fix.Replacement))
                            text
                        |> Encoding.UTF8.GetBytes
                        |> Ok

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

    let private projectionTarget
        (snapshot: WorkspaceSnapshot)
        (builtins: BuiltinTypes)
        (bound: BoundModule)
        (unit: CodegenUnit)
        (projection: ProjectionInput)
        =
        let keys = Dictionary<TypeId, StableKey>()

        [ builtins.I32, "buk.builtin/i32"
          builtins.I64, "buk.builtin/i64"
          builtins.U8, "buk.builtin/u8"
          builtins.U16, "buk.builtin/u16"
          builtins.U32, "buk.builtin/u32"
          builtins.USize, "buk.builtin/usize"
          builtins.Bool, "buk.builtin/bool"
          builtins.Unit, "buk.builtin/Unit"
          builtins.StringView, "buk.builtin/StringView"
          builtins.Allocator, "buk.builtin/Allocator"
          builtins.AllocError, "buk.builtin/AllocError"
          builtins.Box, "buk.builtin/Box"
          builtins.View, "buk.builtin/View"
          builtins.MutView, "buk.builtin/MutView"
          builtins.Span, "buk.builtin/Span"
          builtins.MutableSpan, "buk.builtin/MutableSpan"
          builtins.List, "buk.builtin/List"
          builtins.SmallList, "buk.builtin/SmallList"
          builtins.SmallListIterator, "buk.builtin/SmallListIterator"
          builtins.OwnedArray, "buk.builtin/OwnedArray" ]
        |> List.iter (fun (typeId, value) ->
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

        for definition in bound.Types do
            Map.tryFind definition.Name declarationKeys
            |> Option.iter (fun key -> keys[definition.TypeId] <- key)

        for template in bound.TypeTemplates do
            Map.tryFind template.Definition.Name declarationKeys
            |> Option.iter (fun key -> keys[template.Definition.TypeId] <- key)

        let mutable changed = true

        while changed do
            changed <- false

            for application in bound.TypeApplications do
                if
                    not (keys.ContainsKey application.TypeId)
                    && keys.ContainsKey application.TemplateTypeId
                then
                    let arguments = application.Arguments |> List.map keys.TryGetValue

                    if arguments |> List.forall fst then
                        let argumentKeys = arguments |> List.map snd

                        projection.TypeApplications
                        |> List.tryFind (fun contract ->
                            contract.TemplateKey = keys[application.TemplateTypeId]
                            && contract.ArgumentKeys = argumentKeys)
                        |> Option.iter (fun contract ->
                            keys[application.TypeId] <- contract.TypeKey
                            changed <- true)

            for array in bound.FixedArrays do
                if not (keys.ContainsKey array.TypeId) && keys.ContainsKey array.ElementTypeId then
                    projection.FixedArrays
                    |> List.tryFind (fun contract ->
                        contract.ElementTypeKey = keys[array.ElementTypeId]
                        && contract.Length = array.Length)
                    |> Option.iter (fun contract ->
                        keys[array.TypeId] <- contract.TypeKey
                        changed <- true)

        let required =
            ((projection.Declarations
              |> List.choose (fun declaration ->
                  match declaration.Shape with
                  | TypeDeclaration { Kind = OpaqueContract _ } -> None
                  | TypeDeclaration _ -> Some declaration.DeclarationKey
                  | _ -> None))
             @ (projection.TypeApplications |> List.map _.TypeKey))
            @ (projection.FixedArrays |> List.map _.TypeKey)
            |> Set.ofList

        let concreteLayouts =
            unit.Layout.Types
            |> List.choose (fun layout ->
                match keys.TryGetValue layout.TypeId with
                | true, key when required.Contains key ->
                    Some(
                        key,
                        { Size = layout.Size
                          Alignment = layout.Alignment }
                    )
                | _ -> None)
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
                   | true, key when not application.Concrete && not (concreteKeys.Contains key) -> Some key
                   | _ -> None))
            @ (projection.TypeApplications
               |> List.choose (fun application ->
                   if concreteKeys.Contains application.TypeKey then
                       None
                   else
                       Some application.TypeKey))
            |> List.distinct
            |> List.map (fun key -> key, { Size = 0; Alignment = 1 })

        let layouts = concreteLayouts @ symbolicLayouts

        if layouts |> List.map fst |> Set.ofList <> required then
            let missing =
                Set.difference required (layouts |> List.map fst |> Set.ofList)
                |> Set.toList
                |> List.map StableKey.value
                |> String.concat ", "

            Error(InfrastructureFailure $"BKI504 target layout coverage is incomplete: {missing}")
        else
            Ok(Projection.targetOverlay snapshot.Target.Triple 64 layouts)

    let private compileLeafLibrary trustKey cohort outputRoot (snapshot: WorkspaceSnapshot) =
        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context
        let source = Encoding.UTF8.GetBytes(Text.content snapshot.EntrySource)

        let trustedPackageName =
            if trustedStdPackage snapshot.Manifest.Name source then
                snapshot.Manifest.Name
            else
                ""

        let package =
            StableKey.create snapshot.Manifest.Name |> Result.mapError InfrastructureFailure

        package
        |> Result.bind (fun package ->
            Parser.parse snapshot.EntrySource
            |> Binding.bindPackageModule (trustedPackageName = "Buk.Std.Memory") context
            |> Result.mapError (Diagnostics.order >> UserDiagnostics)
            |> Result.bind (fun bound ->
                authenticateStdPrimitives trustedPackageName bound
                |> Result.mapError InfrastructureFailure)
            |> Result.bind (fun bound ->
                let entry =
                    bound.Functions
                    |> List.tryHead
                    |> Option.orElseWith (fun () -> bound.FunctionTemplates |> List.tryHead |> Option.map _.Function)

                match entry with
                | None -> Error(InfrastructureFailure "BKI222 projection requires a verified semantic body")
                | Some entry ->
                    let program = { Module = bound; Main = entry }

                    Hir.lower program
                    |> Hir.verifyLibrary builtins
                    |> Result.mapError InfrastructureFailure
                    |> Result.bind (fun hir ->
                        Pipeline.lower builtins hir
                        |> Pipeline.instantiate
                        |> Result.bind Pipeline.specialize
                        |> Result.bind Pipeline.primitive
                        |> Result.bind Pipeline.codegenReady
                        |> Result.mapError InfrastructureFailure
                        |> Result.bind (fun mir ->
                            Abi.plan snapshot.Target mir
                            |> Result.mapError InfrastructureFailure
                            |> Result.bind (fun unit ->
                                Projection.packageFunctionSymbols package bound
                                |> Result.mapError (sprintf "%A" >> InfrastructureFailure)
                                |> Result.bind (fun symbols ->
                                    Backend.emitTrustedLibraryObject
                                        symbols
                                        (trustedStdPrimitives trustedPackageName bound)
                                        unit
                                    |> Result.mapError InfrastructureFailure
                                    |> Result.bind (fun artifact ->
                                        let preliminary =
                                            projectPackageInterface package cohort builtins bound [] None None
                                            |> Result.mapError (sprintf "%A" >> InfrastructureFailure)

                                        preliminary
                                        |> Result.bind (fun preliminary ->
                                            projectionTarget snapshot builtins bound unit preliminary
                                            |> Result.bind (fun target ->
                                                let bundlePath =
                                                    Path.Combine(outputRoot, snapshot.Manifest.Name + ".bki")

                                                let objectPath =
                                                    Path.Combine(outputRoot, snapshot.Manifest.Name + ".obj")

                                                emitPackageInterface
                                                    trustKey
                                                    bundlePath
                                                    package
                                                    cohort
                                                    builtins
                                                    bound
                                                    [ target ]
                                                    None
                                                    None
                                                |> Result.mapError (sprintf "%A" >> InfrastructureFailure)
                                                |> Result.bind (fun _ ->
                                                    File.WriteAllBytes(objectPath, artifact.ObjectBytes)

                                                    loadSourceFreeDependency
                                                        trustKey
                                                        package
                                                        cohort
                                                        bundlePath
                                                    |> Result.mapError (sprintf "%A" >> InfrastructureFailure)
                                                    |> Result.map (fun dependency ->
                                                        dependency, objectPath, mir)))))))))))

    let private importedDeclarations (snapshot: WorkspaceSnapshot) (dependencySnapshot: WorkspaceSnapshot) dependency =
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
            if
                expectedPath = [ "Std"; "Kernel" ]
                && dependencySnapshot.Manifest.Name = "Buk.Std.Kernel"
            then
                contracts
                |> List.tryFind (fun contract ->
                    contract.Name = "Option"
                    && StableKey.value contract.DeclarationKey = "Buk.Std.Kernel/Std.Kernel/type/Option")
                |> Option.map (_.DeclarationKey >> Ok >> List.singleton)
                |> Option.defaultValue []
            else
                []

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

    let private sourceFreeImports (snapshot: WorkspaceSnapshot) dependencies =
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
                importedDeclarations snapshot library dependency
                |> Result.map (fun required -> required, dependency))
            |> List.fold
                (fun state value ->
                    state
                    |> Result.bind (fun accumulated -> value |> Result.map (fun import' -> import' :: accumulated)))
                (Ok [])
            |> Result.map List.rev

    let private compileDependentLibrary trustKey cohort outputRoot (snapshot: WorkspaceSnapshot) dependencies =
        StableKey.create snapshot.Manifest.Name
        |> Result.mapError InfrastructureFailure
        |> Result.bind (fun package ->
            sourceFreeImports snapshot dependencies
            |> Result.bind (fun imports ->
                compileSourceFreeModules
                    None
                    false
                    (Some package)
                    snapshot.Target
                    (Text.fileId snapshot.EntrySource)
                    (Encoding.UTF8.GetBytes(Text.content snapshot.EntrySource))
                    imports
                |> Result.mapError sourceFreeFailure
                |> Result.bind (fun compilation ->
                    Projection.projectModuleWithClosure
                        compilation.ProjectionDeclarations
                        package
                        cohort
                        (SemanticContext.builtins compilation.Bound.Context)
                        compilation.ProjectionBound
                        compilation.Hir
                        []
                        None
                        None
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
                                preliminary
                            |> Result.bind (fun target ->
                                let bundlePath = Path.Combine(outputRoot, snapshot.Manifest.Name + ".bki")
                                let objectPath = Path.Combine(outputRoot, snapshot.Manifest.Name + ".obj")

                                Projection.projectModuleWithClosure
                                    compilation.ProjectionDeclarations
                                    package
                                    cohort
                                    (SemanticContext.builtins compilation.Bound.Context)
                                    compilation.ProjectionBound
                                    compilation.Hir
                                    [ target ]
                                    None
                                    None
                                |> Result.bind (Projection.emit trustKey bundlePath)
                                |> Result.mapError (sprintf "%A" >> InfrastructureFailure)
                                |> Result.bind (fun _ ->
                                    File.WriteAllBytes(objectPath, compilation.Artifact.ObjectBytes)

                                    loadSourceFreeDependency trustKey package cohort bundlePath
                                    |> Result.mapError (sprintf "%A" >> InfrastructureFailure)
                                    |> Result.map (fun projected -> projected, objectPath, compilation.Mir))))))))

    let build manifestPath outputDirectory =
        createSession manifestPath
        |> Result.bind (fun (session, linker) ->
            try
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

                let cohort = projectionCohort

                let trustKey =
                    SHA256.HashData(Encoding.UTF8.GetBytes session.Snapshot.ToolchainIdentity)

                let compiled =
                    Collections.Generic.Dictionary<string, string * string * VerifiedCodegenReady>(
                        StringComparer.OrdinalIgnoreCase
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
                            |> Result.bind (fun package ->
                                loadSourceFreeDependencyWithContext trustKey package cohort bundlePath context
                                |> Result.mapError (sprintf "%A" >> InfrastructureFailure))
                            |> Result.bind (fun dependency ->
                                load dependency.Context ((snapshot, dependency) :: values) rest)

                    load (SemanticContext.create ()) [] dependencies

                let rec compileDependency (snapshot: WorkspaceSnapshot) =
                    match compiled.TryGetValue snapshot.ManifestPath with
                    | true, artifact -> Ok artifact
                    | false, _ ->
                        snapshot.Dependencies
                        |> List.map (snd >> compileDependency)
                        |> List.fold
                            (fun state value -> state |> Result.bind (fun () -> value |> Result.map ignore))
                            (Ok())
                        |> Result.bind (fun () ->
                            match snapshot.Dependencies with
                            | [] -> compileLeafLibrary trustKey cohort staging snapshot
                            | dependencies ->
                                loadDirectDependencies dependencies
                                |> Result.bind (compileDependentLibrary trustKey cohort staging snapshot))
                        |> Result.map (fun (_, objectPath, mir) ->
                            let artifact = Path.ChangeExtension(objectPath, ".bki"), objectPath, mir
                            compiled.Add(snapshot.ManifestPath, artifact)
                            artifact)

                session.Snapshot.Dependencies
                |> List.map (snd >> compileDependency)
                |> List.fold (fun state value -> state |> Result.bind (fun () -> value |> Result.map ignore)) (Ok())
                |> Result.bind (fun () -> loadDirectDependencies session.Snapshot.Dependencies)
                |> Result.bind (sourceFreeImports session.Snapshot)
                |> Result.bind (fun imports ->
                    compileSourceFreeModules
                        (Some session.BorrowDiagnostics)
                        true
                        None
                        session.Snapshot.Target
                        (Text.fileId session.Snapshot.EntrySource)
                        (Encoding.UTF8.GetBytes(Text.content session.Snapshot.EntrySource))
                        imports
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
                        let objectPath = Path.Combine(outputRoot, stem + ".obj")
                        let executablePath = Path.Combine(outputRoot, stem + ".exe")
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

                        LinkPlan.createMany
                            session.Snapshot.Target
                            linker
                            (objectPath :: publishedObjects)
                            executablePath
                            (usesSystemLibrary compilation.Mir
                             || (dependencyBodies |> List.exists usesSystemLibrary))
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
                            else
                                Ok
                                    { ExecutablePath = executablePath
                                      ObjectPath = objectPath
                                      LlvmText = compilation.Artifact.LlvmText })))
            with problem ->
                Error(InfrastructureFailure $"CMP001 {problem}"))
