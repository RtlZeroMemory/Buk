// What this file is:
// The shared published-artifact execution driver of the borrow matrix.
// What it does:
// Builds the scratch producer graph, isolates its published bytes, removes its scratch
// source/manifests, then compiles and links the consumer through the existing service.
// Why and how:
// Both engines load this driver with their selected compiler. Publication and import
// stay in one process because the existing local projection signer is process-scoped.
// This driver records stages and artifact identity; the PowerShell runner owns verdicts.
// The command-line engine #loads this one file against the compiler assemblies alone, so it
// must not reference any other test source (TestHelpers' Helpers module included).
namespace Buk.Tests

open System
open System.IO
open System.Security.Cryptography
open System.Text.Json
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

    // A pair case's producer is its library; a consumer-only case (a library-shaped corpus case,
    // BP-R119) has none, and its scratch producer is the dependency-only application.
    let private producerInput directory =
        let library = Path.Combine(directory, "lib", "src", "lib.buk")

        if File.Exists library then
            library
        else
            Path.Combine(directory, "app", "src", "main.buk")

    // Deletion is limited to these exact scratch children, never a manifest-derived path. The
    // application and the output always exist here; the library exists exactly for a pair case.
    let private removeProducer directory =
        for name in [ "lib"; "app"; "out" ] do
            let root = Path.GetFullPath directory
            let path = Path.GetFullPath(Path.Combine(root, name))

            if Path.GetDirectoryName path <> root then
                invalidOp "producer removal escaped the case directory"

            if name <> "lib" || Directory.Exists path then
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

        let mutable nativeInputs: NativeLinkInput list = []
        let mutable nativeOrder: NativeLinkItem list = []
        let mutable runtime: RuntimePackagePlan = { Payloads = [] }
        let evidence = JsonObject()
        evidence["mode"] <- JsonValue.Create "published-artifact"
        evidence["stage"] <- JsonValue.Create "producer"

        evidence["producerInputSha256"] <- JsonValue.Create(hash (File.ReadAllBytes(producerInput directory)))

        evidence["consumerInputSha256"] <- JsonValue.Create(hash consumerBytes)
        evidence["sourceUnavailable"] <- JsonValue.Create false
        evidence["consumerImportReached"] <- JsonValue.Create false

        let save () =
            File.WriteAllText(Path.Combine(directory, "execution.json"), evidence.ToJsonString())

        save ()

        let request =
            BuildRequest.ofProcess ()
            |> BuildRequest.withRuntimeInstrumentation "poison-quarantine-v1"

        let producerLink = Path.Combine(directory, "producer-native-link.json")

        let producer =
            Service.withNativeLinkEvidence out producerLink (fun () ->
                Service.buildWithOptionsFor request { Inspect = false } "baseline" manifest out)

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

                    let capturedInputs, capturedOrder, capturedRuntime =
                        Service.resolvedNativePlan graph |> Result.defaultWith invalidOp

                    let published = Path.Combine(directory, "consumer", "published")
                    Directory.CreateDirectory published |> ignore
                    // Native inputs are already authenticated by the producer's canonical owner.
                    // Copy only producer-private bytes before removing the source graph.
                    let retain (path: string) =
                        if
                            Path
                                .GetFullPath(path)
                                .StartsWith(
                                    Path.GetFullPath(directory) + string Path.DirectorySeparatorChar,
                                    StringComparison.Ordinal
                                )
                        then
                            let destination =
                                Path.Combine(published, hash (File.ReadAllBytes path) + "-" + Path.GetFileName path)

                            File.Copy(path, destination, true)
                            destination
                        else
                            path

                    nativeInputs <-
                        capturedInputs
                        |> List.map (fun input ->
                            { input with
                                Path = input.Path |> Option.map retain })

                    nativeOrder <- capturedOrder

                    runtime <-
                        { capturedRuntime with
                            Payloads =
                                capturedRuntime.Payloads
                                |> List.map (fun payload ->
                                    { payload with
                                        SourcePath = retain payload.SourcePath }) }

                    let ffiPaths =
                        capturedInputs
                        |> List.choose (fun input -> if input.Kind = ObjectFile then input.Path else None)
                        |> Set.ofList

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

                    let linkRows =
                        JsonSerializer.Deserialize<NativeLinkObservation array>(File.ReadAllText producerLink)

                    let linked =
                        linkRows
                        |> Array.rev
                        |> Array.find (fun row -> row.State = "completed" || row.State = "receipt-reused")

                    if not (linked.CodegenIdentity.Contains("|poison-quarantine-v1|", StringComparison.Ordinal)) then
                        invalidOp "producer has no captured oracle identity"

                    let objects =
                        linked.Objects
                        |> List.filter (fun row ->
                            artifact.ObjectPaths
                            |> List.forall (fun root -> Path.GetFullPath row.PublishedPath <> Path.GetFullPath root)
                            && not (ffiPaths.Contains row.PublishedPath))
                        |> List.map (fun row ->
                            let destination = Path.Combine(published, Path.GetFileName row.PublishedPath)
                            File.Copy(row.PublishedPath, destination, true)
                            destination)

                    File.Copy(producerLink, Path.Combine(published, "producer-native-link.json"), true)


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

                            Service.compilePublishedPackageSourceFreeWithOptimizationFor
                                request
                                "baseline"
                                target
                                sources
                                packages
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

                            let objectPaths = NativeObjects.write objectPath compiled.Artifact.Objects

                            evidence["consumerObjectSha256"] <-
                                JsonValue.Create(
                                    ContentHash.value (NativeObjects.identity compiled.Artifact.Objects)
                                )

                            save ()

                            Service.createLinkPlanManyWithNative
                                target
                                linkerPath
                                (objectPaths @ objects)
                                executable
                                nativeInputs
                                nativeOrder
                                runtime
                            |> Result.bind Service.verifyLinkPlan
                            |> Result.mapError InfrastructureFailure
                            |> Result.bind (fun verified ->
                                Service.withNativeLinkEvidence
                                    out
                                    (Path.Combine(directory, "consumer-native-link.json"))
                                    (fun () ->
                                        Service.linkVerifiedFor request compiled.Artifact.CodegenIdentity verified))))))

        match result with
        | Ok executable -> 0, executable + Environment.NewLine, ""
        | Error failure ->
            // The consumer compile here is the engine's own source-free route: its source
            // diagnostics carry the consumer's sources as the CLI's root failures do.
            let failure =
                match failure, sources with
                // consumerFailure delivers the consumer's located diagnostics as UserDiagnostics;
                // this is where they gain the consumer's sources (a file-less-only pattern such as
                // the tests' Helpers.Diagnosed would leave them unlocated).
                | UserDiagnostics diagnostics, Ok consumer when producer |> Result.isOk ->
                    CompilerFailure.ofPackageDiagnostics consumer diagnostics
                | _ -> failure

            Program.exitCode failure, "", Program.failureDocument failure + Environment.NewLine
