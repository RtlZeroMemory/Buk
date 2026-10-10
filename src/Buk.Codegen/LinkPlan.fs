// What this file is:
// LinkPlan admission and canonical linker policy.
// What it does:
// Builds arguments from resolved host observations and checks file identities before launch.
// Why and how:
// Discovery remains in the host. Verification preserves first-error order and retains
// file freshness checks; only this signature-hidden owner constructs the token. File
// identities come from the host's `identity` reader (its toolchain file lease, decision LK1);
// this owner never reads file bytes itself.
namespace Buk.Codegen

open System
open System.IO
open Buk.Base
open Buk.Project

type LinkPlan =
    { Target: TargetIdentity
      LinkerPath: string
      LinkerIdentity: ContentHash option
      ObjectPaths: string list
      OutputPath: string
      EntrySymbol: string
      NativeInputs: NativeLinkInput list
      NativeOrder: NativeLinkItem list
      Runtime: RuntimePackagePlan
      SystemLibraryPaths: string list
      SystemLibraryHashes: ContentHash list
      SdkLibraries: ResolvedSdkLibrary list
      Arguments: string list
      Closed: bool }

type VerifiedLinkPlan = private VerifiedLinkPlan of LinkPlan

[<RequireQualifiedAccess>]
module LinkPlan =
    let private mathArguments (target: TargetIdentity) =
        if target.Triple = "x86_64-unknown-linux-gnu" then
            [ "-lm" ]
        else
            []

    // The canonical head of a plan's arguments (the linker's own options, the output and the
    // objects) and whether that plan is closed. The msvc head links with /nodefaultlib, so its
    // linker reads only explicit, identified arguments (objects, native inputs, SDK and system
    // libraries); a clang driver plan (Linux) also reads the driver's implicit inputs (its linker,
    // C runtime objects and libc scripts), which no lease observes. Closedness is decided here,
    // where the head is built, and recorded in the plan (PERF-PRODUCTS-001 R54).
    let private canonicalHead (target: TargetIdentity) outputPath (objectPaths: string list) =
        if target.Triple = "x86_64-pc-windows-msvc" then
            [ "/nologo"
              "/Brepro"
              "/nodefaultlib"
              "/machine:x64"
              "/subsystem:console"
              "/entry:mainCRTStartup"
              $"/out:{AbsolutePath.normalize outputPath}"
              yield! objectPaths |> List.map AbsolutePath.normalize ],
            true
        else
            [ "-no-pie"
              "-o"
              AbsolutePath.normalize outputPath
              yield! objectPaths |> List.map AbsolutePath.normalize ],
            false

    let canonicalRuntimePlan (runtime: RuntimePackagePlan) =
        runtime.Payloads
        |> List.fold
            (fun state payload ->
                state
                |> Result.bind (fun payloads ->
                    Loader.normalizeRuntimeDestination payload.Destination
                    |> Result.mapError (fun _ -> "LNK012 invalid runtime package plan")
                    |> Result.map (fun destination ->
                        { payload with
                            Destination = destination }
                        :: payloads)))
            (Ok [])
        |> Result.map (fun payloads -> { Payloads = List.rev payloads })

    let private runtimeDestinationsAreDisjoint (plan: LinkPlan) =
        let comparison =
            if plan.Target.Triple = "x86_64-pc-windows-msvc" then
                StringComparison.OrdinalIgnoreCase
            else
                StringComparison.Ordinal

        let collides (left: string) (right: string) =
            String.Equals(left, right, comparison)
            || left.StartsWith(right + "/", comparison)
            || right.StartsWith(left + "/", comparison)

        let outputRoot = Path.GetDirectoryName(AbsolutePath.normalize plan.OutputPath)

        let relativeArtifact path =
            let relative =
                Path.GetRelativePath(outputRoot, AbsolutePath.normalize path).Replace('\\', '/')

            if relative = ".." || relative.StartsWith("../", StringComparison.Ordinal) then
                None
            else
                Some relative

        let artifacts =
            Path.GetFileName plan.OutputPath
            :: (plan.ObjectPaths
                |> List.collect (fun path -> [ path; Path.ChangeExtension(path, ".bki") ])
                |> List.choose relativeArtifact)

        let destinations = plan.Runtime.Payloads |> List.map _.Destination

        (destinations
         |> List.exists (fun destination -> artifacts |> List.exists (collides destination)))
        || (destinations
            |> List.indexed
            |> List.exists (fun (index, destination) ->
                destinations |> List.skip (index + 1) |> List.exists (collides destination)))

    // Classify one occurrence without filesystem observations. The host uses this
    // same check to stop discovery where canonical argument construction stops.
    let nativeInput (byId: Map<string, NativeLinkInput>) id =
        match Map.tryFind id byId with
        | None -> Error $"LNK010 native order references unknown input '{id}'"
        | Some input ->
            match input.Kind, input.Path, input.SdkName with
            | (StaticArchive | ImportLibrary | ObjectFile), Some _, None -> Ok input
            | SystemLibrary, None, Some name when Loader.isValidSdkName name -> Ok input
            | kind, _, _ -> Error $"LNK009 unsupported or incomplete native input '{input.Id}' ({kind})"

    let private nativeArguments
        (resolved: ResolvedLinkInputs)
        (target: TargetIdentity)
        (inputs: NativeLinkInput list)
        order
        =
        let byId = inputs |> List.map (fun input -> input.Id, input) |> Map.ofList
        let mutable sdkOccurrences = resolved.SdkLibraries

        let inputArgument (input: NativeLinkInput) =
            match input.Kind, input.Path, input.SdkName with
            | (StaticArchive | ImportLibrary | ObjectFile), Some path, None -> Ok(AbsolutePath.normalize path)
            | SystemLibrary, None, Some name when target.Triple = "x86_64-unknown-linux-gnu" -> Ok("-l" + name)
            | SystemLibrary, None, Some name ->
                match sdkOccurrences with
                | occurrence :: rest when occurrence.InputId = input.Id && occurrence.SdkName = name ->
                    sdkOccurrences <- rest

                    occurrence.Path
                    |> Option.map Ok
                    |> Option.defaultValue (Error $"LNK009 SDK library does not exist: '{name}'")
                | _ -> Error $"LNK009 SDK library does not exist: '{name}'"
            | kind, _, _ -> Error $"LNK009 unsupported or incomplete native input '{input.Id}' ({kind})"

        let resolve id =
            nativeInput byId id |> Result.bind inputArgument

        order
        |> List.fold
            (fun state item ->
                state
                |> Result.bind (fun arguments ->
                    match item with
                    | NativeInput id -> resolve id |> Result.map (fun value -> arguments @ [ value ])
                    | NativeGroup ids ->
                        ids
                        |> List.fold
                            (fun groupState id ->
                                groupState
                                |> Result.bind (fun values ->
                                    resolve id |> Result.map (fun value -> values @ [ value ])))
                            (Ok [])
                        |> Result.map (fun values ->
                            if target.Triple = "x86_64-pc-windows-msvc" then
                                arguments @ values
                            else
                                arguments @ [ "-Wl,--start-group" ] @ values @ [ "-Wl,--end-group" ])
                    | NativeWholeArchive id ->
                        resolve id
                        |> Result.map (fun value ->
                            arguments
                            @ if target.Triple = "x86_64-pc-windows-msvc" then
                                  [ $"/wholearchive:{value}" ]
                              else
                                  [ "-Wl,--whole-archive"; value; "-Wl,--no-whole-archive" ])))
            (Ok [])

    let private createManyWithNativeCore
        linkerIdentity
        (resolved: ResolvedLinkInputs)
        (target: TargetIdentity)
        linkerPath
        objectPaths
        outputPath
        nativeInputs
        nativeOrder
        runtime
        =
        // Normalize before the host observes SDK occurrences; construction consumes
        // the normalized payload and immutable observations, without rediscovery.
        let systemLibraries = resolved.SystemLibraryPaths

        (if resolved.SystemLibraryPaths.Length <> resolved.SystemLibraryHashes.Length then
             Error "LNK007 incomplete System import plan"
         else
             Ok runtime)
        |> Result.bind (fun runtime ->
            nativeArguments resolved target nativeInputs nativeOrder
            |> Result.map (fun nativeArguments ->
                let head, closed = canonicalHead target outputPath objectPaths
                let arguments = head @ nativeArguments @ systemLibraries @ mathArguments target

                let fullLinkerPath = AbsolutePath.normalize linkerPath

                { Target = target
                  LinkerPath = fullLinkerPath
                  LinkerIdentity = linkerIdentity fullLinkerPath
                  ObjectPaths = objectPaths |> List.map AbsolutePath.normalize
                  OutputPath = AbsolutePath.normalize outputPath
                  EntrySymbol =
                    if target.Triple = "x86_64-pc-windows-msvc" then
                        "mainCRTStartup"
                    else
                        "main"
                  NativeInputs = nativeInputs
                  NativeOrder = nativeOrder
                  Runtime = runtime
                  SystemLibraryPaths = systemLibraries
                  SystemLibraryHashes = resolved.SystemLibraryHashes
                  SdkLibraries = resolved.SdkLibraries
                  Arguments = arguments
                  Closed = closed }))

    let createManyWithNative
        (identity: string -> ContentHash)
        resolved
        target
        linkerPath
        objects
        output
        inputs
        order
        runtime
        =
        createManyWithNativeCore
            (fun path -> if File.Exists path then Some(identity path) else None)
            resolved
            target
            linkerPath
            objects
            output
            inputs
            order
            runtime

    // Native compilation already captured the toolchain observation for its snapshot. Reuse
    // it; verify still revalidates the selected file's identity through the lease before launch.
    let internal createManyWithNativeForToolchain
        observation
        resolved
        target
        linkerPath
        objects
        output
        inputs
        order
        runtime
        =
        createManyWithNativeCore
            (fun _ -> Abi.linkerIdentity observation)
            resolved
            target
            linkerPath
            objects
            output
            inputs
            order
            runtime

    let private verifyAbsolute (identity: string -> ContentHash) (resolved: ResolvedLinkInputs) (plan: LinkPlan) =
        let linkerName = Path.GetFileName plan.LinkerPath

        let systemLibraries = resolved.SystemLibraryPaths

        let expectedArguments =
            nativeArguments resolved plan.Target plan.NativeInputs plan.NativeOrder
            |> Result.map (fun nativeArguments ->
                let head, closed = canonicalHead plan.Target plan.OutputPath plan.ObjectPaths
                head @ nativeArguments @ plan.SystemLibraryPaths @ mathArguments plan.Target, closed)

        if not (Target.isAdmitted plan.Target) then
            Error "LNK001 unsupported target"
        elif
            plan.EntrySymbol
            <> (if plan.Target.Triple = "x86_64-pc-windows-msvc" then
                    "mainCRTStartup"
                else
                    "main")
        then
            Error "LNK002 invalid entry symbol"
        elif
            (if plan.Target.Triple = "x86_64-pc-windows-msvc" then
                 not (
                     linkerName.Equals("lld-link", StringComparison.OrdinalIgnoreCase)
                     || linkerName.Equals("lld-link.exe", StringComparison.OrdinalIgnoreCase)
                 )
             else
                 not (linkerName.Equals("clang", StringComparison.OrdinalIgnoreCase)))
        then
            Error $"LNK003 target requires {plan.Target.LinkerKind}"
        elif not (File.Exists plan.LinkerPath) || plan.LinkerIdentity.IsNone then
            Error "LNK004 linker does not exist"
        elif plan.LinkerIdentity <> Some(identity plan.LinkerPath) then
            Error "LNK012 linker identity changed"
        elif plan.ObjectPaths.IsEmpty || plan.ObjectPaths |> List.exists (File.Exists >> not) then
            Error "LNK005 object file does not exist"
        elif expectedArguments <> Ok(plan.Arguments, plan.Closed) then
            Error "LNK006 link plan differs from the canonical plan"
        elif
            plan.NativeInputs
            |> List.exists (fun input ->
                match input.Path with
                | Some path -> not (File.Exists path) || identity path <> input.Identity
                | None ->
                    input.Kind <> SystemLibrary
                    || input.SdkName |> Option.exists (Loader.isValidSdkName >> not)
                    || input.SdkName.IsNone)
        then
            Error "LNK011 native input identity changed"
        elif
            (plan.SdkLibraries
             |> List.map (fun value -> value.InputId, value.SdkName, value.Path))
            <> (resolved.SdkLibraries
                |> List.map (fun value -> value.InputId, value.SdkName, value.Path))
        then
            Error "LNK011 native input identity changed"
        elif
            plan.SdkLibraries
            |> List.exists (fun library ->
                match library.Path, library.Identity with
                | Some path, Some expected -> not (File.Exists path) || identity path <> expected
                | _ -> true)
        then
            Error "LNK011 native input identity changed"
        elif
            plan.Runtime.Payloads
            |> List.exists (fun payload ->
                Loader.normalizeRuntimeDestination payload.Destination <> Ok payload.Destination
                || not (Loader.isValidSdkName payload.Loader)
                || not (File.Exists payload.SourcePath)
                || identity payload.SourcePath <> payload.Identity)
        then
            Error "LNK012 invalid runtime package plan"
        elif runtimeDestinationsAreDisjoint plan then
            Error "LNK012 invalid runtime package plan"
        elif plan.SystemLibraryPaths.Length <> plan.SystemLibraryHashes.Length then
            Error "LNK007 incomplete System import plan"
        elif
            plan.SystemLibraryPaths
            <> (if plan.Target.Triple = "x86_64-pc-windows-msvc" then
                    systemLibraries
                else
                    [])
        then
            Error "LNK007 non-canonical System import library"
        elif plan.SystemLibraryPaths |> List.exists (File.Exists >> not) then
            Error "LNK007 System import library does not exist"
        elif
            List.zip plan.SystemLibraryPaths plan.SystemLibraryHashes
            |> List.exists (fun (path, expected) -> identity path <> expected)
        then
            Error "LNK008 System import library identity changed"
        else
            Ok(VerifiedLinkPlan plan)

    /// Admits `plan` against the current files. A canonical plan names every file by its absolute
    /// path; one that does not differs from the canonical plan (and is never resolved against the
    /// process directory, which a compile host does not share with its clients).
    let verify (identity: string -> ContentHash) (resolved: ResolvedLinkInputs) (plan: LinkPlan) =
        let paths =
            plan.LinkerPath :: plan.OutputPath :: plan.ObjectPaths
            @ (plan.NativeInputs |> List.choose _.Path)
            @ (plan.Runtime.Payloads |> List.map _.SourcePath)

        if paths |> List.forall Path.IsPathFullyQualified then
            verifyAbsolute identity resolved plan
        else
            Error "LNK006 link plan differs from the canonical plan"

    let matchesToolchainIdentity expected (plan: LinkPlan) =
        match plan.LinkerIdentity with
        | Some identity -> Abi.toolchainIdentity (ContentHash.value identity) = expected
        | None -> false

    // The closedness the plan's builder recorded with its canonical head (verification refuses a
    // plan whose recorded closedness differs from its head's).
    let closed (plan: LinkPlan) = plan.Closed

    /// The admitted plan linking `objectPaths` (one for each of the plan's objects, in order, holding
    /// the same bytes) into `outputPath`: only the canonical head changes, so a build links
    /// build-private copies of its published objects into a build-private executable with exactly
    /// the inputs and options verification admitted (PERF-PRODUCTS-001 R53).
    let relocate (VerifiedLinkPlan plan) (outputPath: string) (objectPaths: string list) =
        let head, _ = canonicalHead plan.Target plan.OutputPath plan.ObjectPaths

        if
            objectPaths.Length <> plan.ObjectPaths.Length
            || List.truncate head.Length plan.Arguments <> head
            || not (Path.IsPathFullyQualified outputPath)
            || objectPaths |> List.exists (Path.IsPathFullyQualified >> not)
        then
            Error "LNK006 link plan differs from the canonical plan"
        elif objectPaths |> List.exists (File.Exists >> not) then
            Error "LNK005 object file does not exist"
        else
            let relocated, _ = canonicalHead plan.Target outputPath objectPaths

            Ok(
                VerifiedLinkPlan
                    { plan with
                        OutputPath = AbsolutePath.normalize outputPath
                        ObjectPaths = objectPaths |> List.map AbsolutePath.normalize
                        Arguments = relocated @ List.skip head.Length plan.Arguments }
            )

    let value (VerifiedLinkPlan plan) = plan
