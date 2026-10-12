// What this file is:
// The shared published-artifact execution driver of the borrow matrix.
// What it does:
// Builds the scratch producer graph, isolates its published bytes, removes its scratch
// source/manifests, then compiles and links the consumer through the existing service.
// Why and how:
// Both engines load this driver with their selected compiler. Publication and import
// stay in one process because the existing local projection signer is process-scoped.
// This driver records stages and artifact identity; the PowerShell runner owns verdicts.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.Security.Cryptography
open System.Text.Json.Nodes
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax

module BorrowMatrixArtifact =
    let private hash (bytes: byte array) =
        Convert.ToHexString(SHA256.HashData bytes).ToLowerInvariant()

    // Deletion is limited to these exact scratch children, never a manifest-derived path.
    let private removeProducer directory =
        for name in [ "lib"; "app"; "out" ] do
            let root = Path.GetFullPath directory
            let path = Path.GetFullPath(Path.Combine(root, name))

            if Path.GetDirectoryName path <> root then
                invalidOp "producer removal escaped the case directory"

            Directory.Delete(path, true)

    let private consumerFailure =
        function
        | ConsumerDiagnostics diagnostics -> UserDiagnostics diagnostics
        | ConsumerCancelled -> CompilationCancelled
        | ConsumerCapacity capacity -> CompilationCapacity capacity
        | ConsumerInvariant problem -> CompilerInvariantFailure problem
        | failure -> InfrastructureFailure $"{failure}"

    let private linker () =
        Service.findLinker ()
        |> Option.defaultWith (fun () -> invalidOp "TOOL001 native linker was not found")

    /// Returns build-command output; both engines feed it to their ordinary output reader.
    let build (directory: string) manifest out =
        let consumerPath = Path.Combine(directory, "consumer", "main.buk")
        let consumerBytes = File.ReadAllBytes consumerPath

        let sources =
            Text.admit (SourceFileId.create 1) consumerBytes
            |> Result.map (PackageSources.single consumerPath "main.buk")

        let sourceLookup () =
            match sources with
            | Ok sources -> Diagnostics.packageSources sources
            | Error _ -> []

        let evidence = JsonObject()
        evidence["mode"] <- JsonValue.Create "published-artifact"
        evidence["stage"] <- JsonValue.Create "producer"

        evidence["producerInputSha256"] <-
            JsonValue.Create(hash (File.ReadAllBytes(Path.Combine(directory, "lib", "src", "lib.buk"))))

        evidence["consumerInputSha256"] <- JsonValue.Create(hash consumerBytes)
        evidence["sourceUnavailable"] <- JsonValue.Create false
        evidence["consumerImportReached"] <- JsonValue.Create false

        let save () =
            File.WriteAllText(Path.Combine(directory, "execution.json"), evidence.ToJsonString())

        save ()
        let producer = Service.build manifest out

        let result =
            producer
            |> Result.bind (fun artifact ->
                let linkerPath = linker ()

                let target =
                    Target.admittedHost ()
                    |> Result.mapError (fun error -> InfrastructureFailure error.Message)

                target
                |> Result.bind (fun selected ->
                    use stream = File.OpenRead linkerPath

                    let identity =
                        ContentHash.ofStream stream |> ContentHash.value |> Abi.toolchainIdentity

                    Loader.load manifest selected "release" identity
                    |> Result.mapError (fun problems -> InfrastructureFailure $"{problems}"))
                |> Result.bind (fun graph ->
                    let direct = graph.Dependencies |> List.map (snd >> _.Manifest.Name) |> Set.ofList
                    let published = Path.Combine(directory, "consumer", "published")
                    Directory.CreateDirectory published |> ignore
                    let images = JsonArray()

                    let packages =
                        Directory.GetFiles(out, "*.bki")
                        |> Array.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right))
                        |> Array.map (fun path ->
                            let name = Path.GetFileNameWithoutExtension path
                            let bytes = File.ReadAllBytes path
                            let destination = Path.Combine(published, Path.GetFileName path)
                            File.WriteAllBytes(destination, bytes)
                            let row = JsonObject()
                            row["package"] <- JsonValue.Create name
                            row["sha256"] <- JsonValue.Create(hash bytes)
                            row["direct"] <- JsonValue.Create(direct.Contains name)
                            images.Add row
                            StableKey.create name |> Result.defaultWith invalidOp, destination, direct.Contains name)
                        |> Array.toList

                    evidence["artifacts"] <- images
                    evidence["producerCodegenIdentity"] <- JsonValue.Create artifact.CodegenIdentity
                    let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"

                    let objects =
                        Directory.GetFiles(out, "*" + extension)
                        |> Array.filter (fun path ->
                            artifact.ObjectPaths
                            |> List.forall (fun root -> Path.GetFullPath path <> Path.GetFullPath root))
                        |> Array.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right))
                        |> Array.map (fun path ->
                            let destination = Path.Combine(published, Path.GetFileName path)
                            File.Copy(path, destination, true)
                            destination)
                        |> Array.toList

                    removeProducer directory
                    evidence["sourceUnavailable"] <- JsonValue.Create true
                    evidence["stage"] <- JsonValue.Create "consumer"
                    save ()

                    target
                    |> Result.bind (fun target ->
                        sources
                        |> Result.mapError InfrastructureFailure
                        |> Result.bind (fun sources ->
                            evidence["consumerImportReached"] <- JsonValue.Create true
                            save ()

                            Service.compilePublishedPackageSourceFree target sources packages
                            |> Result.mapError consumerFailure)
                        |> Result.bind (fun compiled ->
                            Directory.CreateDirectory out |> ignore
                            let objectPath = Path.Combine(out, "consumer" + extension)

                            let executable =
                                Path.Combine(
                                    out,
                                    if OperatingSystem.IsWindows() then
                                        "consumer.exe"
                                    else
                                        "consumer"
                                )

                            let objectPaths = NativeSupport.writeObjects objectPath compiled.Artifact.Objects

                            evidence["consumerObjectSha256"] <-
                                JsonValue.Create(
                                    ContentHash.value (NativeObjects.identity compiled.Artifact.Objects)
                                )

                            save ()

                            Service.createLinkPlanMany target linkerPath (objectPaths @ objects) executable
                            |> Service.verifyLinkPlan
                            |> Result.mapError InfrastructureFailure
                            |> Result.bind (fun verified ->
                                let plan = LinkPlan.value verified

                                let start =
                                    ProcessStartInfo(
                                        plan.LinkerPath,
                                        UseShellExecute = false,
                                        RedirectStandardOutput = true,
                                        RedirectStandardError = true
                                    )

                                plan.Arguments |> List.iter start.ArgumentList.Add
                                use child = Process.Start start
                                let output = child.StandardOutput.ReadToEndAsync()
                                let errors = child.StandardError.ReadToEndAsync()
                                child.WaitForExit()

                                if child.ExitCode = 0 then
                                    Ok executable
                                else
                                    Error(
                                        InfrastructureFailure
                                            $"LNK006 linker failed ({child.ExitCode}): {output.Result}{errors.Result}"
                                    ))))))

        match result with
        | Ok executable -> 0, executable + Environment.NewLine, ""
        | Error failure ->
            let lookup =
                if producer |> Result.isError then
                    (fun () -> Service.rootDiagnosticSource manifest)
                else
                    sourceLookup

            Program.exitCode failure, "", Program.failureDocument lookup failure + Environment.NewLine
