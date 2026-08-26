namespace Buk.Compiler

open System
open System.Diagnostics
open System.IO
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

type private CompilerSession(snapshot: WorkspaceSnapshot, queries: QueryExecutor) =
    let cancellation = CancellationToken.None
    let semantics = SemanticContext.create ()
    let builtins = SemanticContext.builtins semantics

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
                |> Result.bind (Pipeline.instantiate >> Result.mapError InfrastructureFailure))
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
