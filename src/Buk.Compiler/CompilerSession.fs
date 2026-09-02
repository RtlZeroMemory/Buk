namespace Buk.Compiler

open System.Text.RegularExpressions
open System.Threading
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax

type internal CompilerSession(snapshot: WorkspaceSnapshot, queries: QueryExecutor) =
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

    member this.TypecheckModule() =
        query
            "BindModule:entry"
            (fun () ->
                this.ModuleHeader()
                |> Result.bind (fun tree ->
                    match
                        Binding.bindPackageModule
                            snapshot.Manifest.Name
                            (FfiBindgen.authenticate snapshot)
                            (FfiBindgen.authenticateTrusted snapshot)
                            (FfiBindgen.authenticateCanonicalStd snapshot)
                            semantics
                            tree
                    with
                    | Error diagnostics -> Ok(Error diagnostics)
                    | Ok module' ->
                        TreatyVerifier.authenticateModule snapshot module'
                        |> Result.map (fst >> Ok)
                        |> Result.mapError (
                            String.concat "; "
                            >> fun message -> InfrastructureFailure("FFI treaty verification failed: " + message)
                        )))
            (function
             | Ok program -> ContentHash.ofString (sprintf "ok|%A" program)
             | Error diagnostics ->
                 diagnostics
                 |> Diagnostics.order
                 |> List.map Diagnostics.render
                 |> String.concat "\n"
                 |> fun text -> ContentHash.ofString $"error|{text}")

    member this.Typecheck() =
        query
            "TypecheckBody:Main"
            (fun () ->
                this.TypecheckModule()
                |> Result.map (Result.bind (EntryPoint.validateExecutable builtins)))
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

    member this.BindModule() =
        this.TypecheckModule()
        |> Result.bind (function
            | Ok module' -> Ok module'
            | Error diagnostics -> Error(UserDiagnostics(Diagnostics.order diagnostics)))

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
            Pipeline.verifiedFingerprint

    member this.CodegenUnit() =
        query
            "CodegenUnit:Main"
            (fun () ->
                this.Mir()
                |> Result.bind (Abi.plan snapshot.Target >> Result.mapError InfrastructureFailure))
            (fun unit ->
                ContentHash.ofString (
                    ContentHash.value (Pipeline.verifiedFingerprint unit.Mir)
                    + unit.Abi.Target.Triple
                    + unit.Abi.Symbol
                ))

    member this.ObjectFile() =
        query
            "ObjectFile:Main"
            (fun () ->
                this.CodegenUnit()
                |> Result.bind (Backend.emitObject >> Result.mapError InfrastructureFailure))
            (fun artifact -> ContentHash.ofBytes artifact.ObjectBytes)
