// What this file is:
// Project defines package snapshots, target identities and the Target and Loader modules.
// What it does:
// Selects admitted targets and loads manifest, source, dependency and native-input facts.
// Why and how:
// Loader owns filesystem admission, per-request limits, content identities and deterministic lock
// serialization; its snapshots contain inputs rather than bound semantics or backend artifacts.
namespace Buk.Project

open System
open System.IO
open System.Runtime.InteropServices
open System.Text
open System.Text.Json
open System.Text.RegularExpressions
open System.Threading
open Buk.Base
open Buk.SourceSyntax

type ProjectErrorKind =
    | Manifest
    | Input
    | Infrastructure
    | Unsupported
    | Capacity of QueryCapacity
    | Cancelled

type ProjectError =
    { Id: string
      Kind: ProjectErrorKind
      Message: string }

type ManifestNativeInputKind =
    | ManifestSystemLibrary
    | ManifestStaticArchive
    | ManifestImportLibrary
    | ManifestDynamicLibrary
    | ManifestObjectFile
    | ManifestAppleFramework

type ManifestNativeInput =
    { Id: string
      Kind: ManifestNativeInputKind
      Path: string option
      Name: string option
      Deployment: string option
      Loader: string option
      Runtime: string option }

type ManifestNativeOrder =
    | ManifestInput of string
    | ManifestGroup of string list
    | ManifestWholeArchive of string

type ManifestRuntimePayload =
    { Id: string
      Path: string
      Destination: string
      Loader: string }

type ManifestNativeTarget =
    { Triple: string
      Inputs: ManifestNativeInput list
      Order: ManifestNativeOrder list
      Runtime: ManifestRuntimePayload list }

type ManifestNativeDependency =
    { Name: string
      Headers: string list
      IncludeRoots: string list
      Defines: string list
      ClangOptions: string list
      Treaties: string list
      Language: string
      Clang: string
      Targets: ManifestNativeTarget list }

type ResolvedNativeInput =
    { Dependency: string
      Id: string
      Kind: ManifestNativeInputKind
      Path: string option
      SdkName: string option
      Identity: ContentHash }

type ResolvedNativeOrder =
    | ResolvedInput of string
    | ResolvedGroup of string list
    | ResolvedWholeArchive of string

type ResolvedRuntimePayload =
    { Id: string
      SourcePath: string
      Destination: string
      Loader: string
      Identity: ContentHash }

type ResolvedNativeResourceKind =
    | NativeHeader
    | NativeIncludeRoot
    | NativeTreaty

type ResolvedNativeResource =
    { Dependency: string
      Kind: ResolvedNativeResourceKind
      Path: string
      Identity: ContentHash }

type ManifestDependency =
    { Alias: string
      Path: string
      Version: string option }

type PackageManifest =
    { Name: string
      Version: string
      Kind: string
      Root: string
      Entry: string option
      TargetSources: (string * string list) list
      Dependencies: ManifestDependency list
      StrictUnsafeReasons: bool
      RawFfiRequested: bool
      RawFfiModules: string list
      NativeDependencies: ManifestNativeDependency list
      Hash: ContentHash }

type TargetIdentity =
    { Triple: string
      DataLayout: string
      LinkerKind: string }

type CodegenTarget =
    | WindowsX64
    | LinuxX64Llvm

type LoadInput =
    { Path: string
      Directory: bool
      Hash: ContentHash option }

type WorkspaceSnapshot =
    {
        ManifestPath: string
        ManifestContent: ReadOnlyMemory<byte>
        Manifest: PackageManifest
        Sources: PackageSources
        Dependencies: (string * WorkspaceSnapshot) list
        NativeInputs: ResolvedNativeInput list
        NativeOrder: ResolvedNativeOrder list
        RuntimePayloads: ResolvedRuntimePayload list
        NativeResources: ResolvedNativeResource list
        Target: TargetIdentity
        Profile: string
        ToolchainIdentity: string
        /// Every input of this package and, through their identities, of its dependency graph.
        Identity: ContentHash
        /// This package's own inputs: Identity's fields with each dependency's alias but not its
        /// identity. Library cache keys bind dependencies by their produced images instead
        /// (decision ECUT1), so a dependency edit that leaves its image unchanged cuts off here.
        /// Both identities come only from `WorkspaceSnapshot.seal`; replace sources through
        /// `WorkspaceSnapshot.withSources`, never by copy-and-update.
        OwnIdentity: ContentHash
    }

type SourceInventoryPackage =
    { ManifestPath: string
      Manifest: PackageManifest
      SourcePaths: string list }

type SourceInventory =
    { Root: string
      Packages: SourceInventoryPackage list
      Sources: (string * SourceText) list
      Identity: ContentHash }

// What this module is: WorkspaceSnapshot owns a snapshot's two identities.
// What it does: Derives Identity and OwnIdentity from the snapshot's other fields (`seal`) and
// replaces a snapshot's sources with both identities recomputed (`withSources`).
// Why and how: The loader seals every snapshot and every session edit goes through
// `withSources`, so neither identity can disagree with the sources it covers: library and
// executable keys bind OwnIdentity (decision ECUT1), and a retained, edited session must miss.
[<RequireQualifiedAccess>]
module WorkspaceSnapshot =
    // One field list for both identities; only the dependency field differs.
    let private identityText (snapshot: WorkspaceSnapshot) (dependency: string * WorkspaceSnapshot -> string) =
        let nativeIdentity =
            [ snapshot.NativeInputs
              |> List.map (fun (input: ResolvedNativeInput) -> $"{input.Id}={ContentHash.value input.Identity}")
              |> String.concat ","
              snapshot.NativeOrder |> StructuralFingerprint.ofValue |> ContentHash.value
              snapshot.RuntimePayloads
              |> List.map (fun (payload: ResolvedRuntimePayload) ->
                  $"{payload.Id}:{payload.Destination}:{payload.Loader}={ContentHash.value payload.Identity}")
              |> String.concat ","
              snapshot.NativeResources
              |> List.map (fun (resource: ResolvedNativeResource) ->
                  $"{resource.Dependency}:{resource.Kind}={ContentHash.value resource.Identity}")
              |> String.concat "," ]
            |> String.concat "|"

        String.concat
            "|"
            [ ContentHash.value snapshot.Manifest.Hash
              ContentHash.value (PackageSources.identity snapshot.Sources)
              snapshot.Dependencies |> List.map dependency |> String.concat ","
              nativeIdentity
              snapshot.Target.Triple
              snapshot.Profile
              snapshot.ToolchainIdentity ]

    /// The snapshot with Identity and OwnIdentity recomputed from its other fields.
    let seal (snapshot: WorkspaceSnapshot) =
        { snapshot with
            Identity =
                identityText snapshot (fun (alias, dependency) -> $"{alias}={ContentHash.value dependency.Identity}")
                |> ContentHash.ofString
            OwnIdentity = "buk.package-own.v1|" + identityText snapshot fst |> ContentHash.ofString }

    /// The snapshot with its sources replaced and both identities recomputed: the one route
    /// for an edited, repaired or candidate source set.
    let withSources sources (snapshot: WorkspaceSnapshot) =
        seal { snapshot with Sources = sources }

// What this module is: AuthorityScope owns the resolved graph identity signed by grants.
// What it does: Binds manifests, locations, edges, environment and native facts throughout
// the graph, and Buk source only in every current requester's downward dependency closure.
// Why and how: Application body edits must keep authority without narrowing compilation keys.
// Request paths come from the caller's current parse-derived declarations, never a grant;
// closure state is local to this computation and no snapshot/build identity is substituted.
[<RequireQualifiedAccess>]
module AuthorityScope =
    type Package =
        { Location: string
          Package: string
          Version: string
          SourceKind: string
          ManifestSha256: string
          RequestsAuthority: bool
          SourceBound: bool
          SourceIdentity: string
          NativeIdentity: string
          Target: TargetIdentity
          ToolchainIdentity: string
          Dependencies: (string * string) list
          Identity: string }

    type Scope =
        { RootLocation: string
          Target: TargetIdentity
          ToolchainIdentity: string
          CompilerBuildIdentity: string
          Packages: Package list
          Identity: string }

    let location path =
        let absolute =
            AbsolutePath.normalize(path).Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar)

        if OperatingSystem.IsWindows() then
            absolute.ToUpperInvariant()
        else
            absolute

    let packages (root: WorkspaceSnapshot) =
        let pending = Collections.Generic.Stack<WorkspaceSnapshot>()
        let visited = Collections.Generic.HashSet<string>()
        let values = ResizeArray<WorkspaceSnapshot>()
        pending.Push root

        while pending.Count > 0 do
            let current = pending.Pop()

            if visited.Add(location current.ManifestPath) then
                values.Add current
                current.Dependencies |> List.rev |> List.iter (snd >> pending.Push)

        values |> Seq.toList

    let compute
        (cancellation: CancellationToken)
        compilerBuildIdentity
        requestingManifestPaths
        (root: WorkspaceSnapshot)
        (packages: WorkspaceSnapshot list)
        =
        let requesting = requestingManifestPaths |> Seq.map location |> Set.ofSeq
        let bound = Collections.Generic.HashSet<string>()
        let pending = Collections.Generic.Stack<WorkspaceSnapshot>()

        packages
        |> List.filter (fun package -> Set.contains (location package.ManifestPath) requesting)
        |> List.iter pending.Push

        // A requester binds dependencies, not its ancestors: App -> Mid -> Trusted -> Leaf
        // excludes App/Mid sources and includes Trusted/Leaf, even if only Trusted is granted.
        while pending.Count > 0 do
            cancellation.ThrowIfCancellationRequested()
            let current = pending.Pop()

            if bound.Add(location current.ManifestPath) then
                current.Dependencies |> List.iter (snd >> pending.Push)

        let rows =
            packages
            |> List.map (fun snapshot ->
                cancellation.ThrowIfCancellationRequested()
                let path = location snapshot.ManifestPath

                let row =
                    { Location = path
                      Package = snapshot.Manifest.Name
                      Version = snapshot.Manifest.Version
                      SourceKind = "path"
                      ManifestSha256 = ContentHash.value snapshot.Manifest.Hash
                      RequestsAuthority = Set.contains path requesting
                      SourceBound = bound.Contains path
                      SourceIdentity =
                        if bound.Contains path then
                            PackageSources.identity snapshot.Sources |> ContentHash.value
                        else
                            ""
                      NativeIdentity =
                        StructuralFingerprint.ofValue (
                            snapshot.NativeInputs
                            |> List.map (fun input ->
                                { input with
                                    Path = input.Path |> Option.map location }),
                            snapshot.NativeOrder,
                            snapshot.RuntimePayloads
                            |> List.map (fun payload ->
                                { payload with
                                    SourcePath = location payload.SourcePath }),
                            snapshot.NativeResources
                            |> List.map (fun resource ->
                                { resource with
                                    Path = location resource.Path })
                        )
                        |> ContentHash.value
                      Target = snapshot.Target
                      ToolchainIdentity = snapshot.ToolchainIdentity
                      Dependencies =
                        snapshot.Dependencies
                        |> List.map (fun (alias, dependency) -> alias, location dependency.ManifestPath)
                        |> List.sortWith (fun left right -> StringComparer.Ordinal.Compare(fst left, fst right))
                      Identity = "" }

                { row with
                    Identity = StructuralFingerprint.ofValue row |> ContentHash.value })
            |> List.sortWith (fun left right -> StringComparer.Ordinal.Compare(left.Location, right.Location))

        let scope =
            { RootLocation = location root.ManifestPath
              Target = root.Target
              ToolchainIdentity = root.ToolchainIdentity
              CompilerBuildIdentity = compilerBuildIdentity
              Packages = rows
              Identity = "" }

        { scope with
            Identity = StructuralFingerprint.ofValue scope |> ContentHash.value }

// What this module is: Target is the finite native target identity owner.
// What it does: Resolves triples and checks the exact data-layout/linker combination.
// Why and how: A recognized triple alone is insufficient for Codegen admission; host
// selection returns an error when no implemented OS/architecture pairing exists.
[<RequireQualifiedAccess>]
module Target =
    let admittedTargets =
        [ { Triple = "x86_64-pc-windows-msvc"
            DataLayout = "e-m:w-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128"
            LinkerKind = "lld-link" }
          { Triple = "x86_64-unknown-linux-gnu"
            DataLayout = "e-m:e-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128"
            LinkerKind = "clang" } ]

    let resolve triple =
        admittedTargets
        |> List.tryFind (fun target -> target.Triple = triple)
        |> Option.map Ok
        |> Option.defaultWith (fun () ->
            Error
                { Id = "PRJ020"
                  Kind = Unsupported
                  Message = $"unsupported target: {triple}" })

    let classifyCodegen target =
        match target.Triple, target.DataLayout, target.LinkerKind with
        | "x86_64-pc-windows-msvc",
          "e-m:w-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128",
          "lld-link" -> Some WindowsX64
        | "x86_64-unknown-linux-gnu",
          "e-m:e-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128",
          "clang" -> Some LinuxX64Llvm
        | _ -> None

    let isCodegenSupported target = classifyCodegen target |> Option.isSome

    let isAdmitted target = classifyCodegen target |> Option.isSome

    let admittedHost () =
        if
            RuntimeInformation.IsOSPlatform OSPlatform.Windows
            && RuntimeInformation.OSArchitecture = Architecture.X64
        then
            resolve "x86_64-pc-windows-msvc"
        elif
            RuntimeInformation.IsOSPlatform OSPlatform.Linux
            && RuntimeInformation.OSArchitecture = Architecture.X64
        then
            resolve "x86_64-unknown-linux-gnu"
        else
            Error
                { Id = "PRJ020"
                  Kind = Unsupported
                  Message =
                    $"unsupported host target: {RuntimeInformation.OSDescription} {RuntimeInformation.OSArchitecture}" }

// What this module is: Loader admits package and source inputs from the filesystem.
// What it does: Parses the supported manifest subset, resolves dependencies and hashes
// source/native resources, exposes inventory evidence and reads or writes lock state.
// Why and how: Each request owns its caches, observations and capacity counters;
// deterministic snapshots are published only after their dependencies and inputs resolve.
[<RequireQualifiedAccess>]
module Loader =
    exception private LoadCapacityExceeded of QueryCapacity

    let private error id kind message =
        { Id = id
          Kind = kind
          Message = message }

    let private pathComparer =
        if OperatingSystem.IsWindows() then
            StringComparer.OrdinalIgnoreCase
        else
            StringComparer.Ordinal

    let private confinedPath root candidate =
        let root = AbsolutePath.normalize root
        let candidate = AbsolutePath.normalize candidate
        let relative = Path.GetRelativePath(root, candidate)

        not (Path.IsPathRooted relative)
        && relative <> ".."
        && not (relative.StartsWith(".." + string Path.DirectorySeparatorChar, StringComparison.Ordinal))
        && not (relative.StartsWith(".." + string Path.AltDirectorySeparatorChar, StringComparison.Ordinal))

    let private hasReparsePointBelow root candidate =
        let relative =
            Path.GetRelativePath(AbsolutePath.normalize root, AbsolutePath.normalize candidate)

        relative.Split(
            [| Path.DirectorySeparatorChar; Path.AltDirectorySeparatorChar |],
            StringSplitOptions.RemoveEmptyEntries
        )
        |> Array.scan (fun current segment -> Path.Combine(current, segment)) (AbsolutePath.normalize root)
        |> Array.skip 1
        |> Array.exists (fun path ->
            (File.Exists path || Directory.Exists path)
            && (File.GetAttributes(path) &&& FileAttributes.ReparsePoint) <> enum 0)

    // Lexical containment and existing descendant reparse checks are separate conditions.
    // This is a path-admission check, not an atomic filesystem snapshot across later IO.
    let private admittedPackagePath root candidate =
        confinedPath root candidate && not (hasReparsePointBelow root candidate)

    let private windowsReservedLeaf (name: string) =
        let stem =
            name.Split('.', StringSplitOptions.None)
            |> Array.head
            |> fun part -> part.ToUpperInvariant()

        stem = "CON"
        || stem = "PRN"
        || stem = "AUX"
        || stem = "NUL"
        || (stem.Length = 4
            && (stem.StartsWith("COM", StringComparison.Ordinal)
                || stem.StartsWith("LPT", StringComparison.Ordinal))
            && stem[3] >= '1'
            && stem[3] <= '9')

    let isValidSdkName (name: string) =
        not (String.IsNullOrWhiteSpace name)
        && name <> "."
        && name <> ".."
        && not (name.StartsWith("-", StringComparison.Ordinal))
        && not (name.EndsWith(' ') || name.EndsWith('.'))
        && not (windowsReservedLeaf name)
        && (name
            |> Seq.forall (fun character -> Char.IsAsciiLetterOrDigit character || ".+-_".Contains character))

    let normalizeRuntimeDestination destination =
        if String.IsNullOrWhiteSpace destination then
            Error "runtime destination must be a non-empty relative package path"
        else
            let normalized = destination.Replace('\\', '/')

            let invalidPart (part: string) =
                part = ""
                || part = "."
                || part = ".."
                || part.EndsWith(' ')
                || part.EndsWith('.')
                || windowsReservedLeaf part
                || part
                   |> Seq.exists (fun character -> Char.IsControl character || "<>:\"|?*".Contains character)

            let parts = normalized.Split('/', StringSplitOptions.None)

            if normalized.StartsWith('/') || parts |> Array.exists invalidPart then
                Error "runtime destination must be a portable relative package path"
            else
                Ok(String.concat "/" parts)

    let private checkCapacity path limit maximum observed =
        if observed > int64 maximum then
            raise (
                LoadCapacityExceeded
                    { Key = path
                      Limit = limit
                      Maximum = maximum
                      Observed = observed
                      Location = None }
            )

    // Admit the observed length before allocation, then check cancellation between chunks.
    // Short reads and changed final length fail; same-length concurrent rewriting is not
    // claimed to be detected by this helper. Its caller hashes the bytes actually read.
    let private readBoundedFile (cancellation: CancellationToken) admit path =
        cancellation.ThrowIfCancellationRequested()
        use stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)
        let length = stream.Length
        admit path length
        let bytes = Array.zeroCreate<byte> (int length)
        let mutable offset = 0

        while offset < bytes.Length do
            cancellation.ThrowIfCancellationRequested()
            let count = stream.Read(bytes, offset, min 65536 (bytes.Length - offset))

            if count = 0 then
                raise (EndOfStreamException("input changed while being read"))

            offset <- offset + count

        cancellation.ThrowIfCancellationRequested()

        if stream.Length <> length then
            raise (IOException("input changed while being read"))

        bytes

    // One load/verification request shares byte and traversal counters across all native
    // resources. Observation precedes IO so the host also sees missing or rejected paths.
    let private nativePolicy (cancellation: CancellationToken) (limits: QueryLimits) observe =
        let mutable totalBytes = 0L
        let mutable entries = 0L

        let read path =
            observe path false None

            let bytes =
                readBoundedFile
                    cancellation
                    (fun path length ->
                        checkCapacity path "native-bytes" limits.MaxNativeBytes length
                        checkCapacity path "total-native-bytes" limits.MaxTotalNativeBytes (totalBytes + length)
                        totalBytes <- totalBytes + length)
                    path

            observe path false (Some bytes)
            bytes

        let visit path depth =
            observe path false None
            cancellation.ThrowIfCancellationRequested()
            checkCapacity path "native-depth" limits.MaxNativeDepth (int64 depth)
            checkCapacity path "native-entries" limits.MaxNativeEntries (entries + 1L)
            entries <- entries + 1L

        read, visit, observe

    let private nativeResourceIdentity (readNative, visitNative, observe) kind path =
        observe path (kind = NativeIncludeRoot) None

        match kind with
        | NativeHeader
        | NativeTreaty ->
            if File.Exists path then
                Ok(readNative path |> ContentHash.ofBytes)
            else
                Error [ error "PRJ026" Input $"native resource is not a file: {path}" ]
        | NativeIncludeRoot ->
            if not (Directory.Exists path) then
                Error [ error "PRJ026" Input $"native include root is not a directory: {path}" ]
            else
                // Sorted relative names plus content hashes identify include-root membership.
                // Reject links before descent; charge each discovered entry before sorting
                // so enumeration cannot bypass the native traversal limit.
                let rec collect
                    (root: string)
                    (directory: string)
                    depth
                    (state: Result<string list, ProjectError list>)
                    =
                    Directory.EnumerateFileSystemEntries directory
                    |> Seq.map (fun entry ->
                        visitNative entry (depth + 1)
                        entry)
                    |> Seq.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right))
                    |> Seq.fold
                        (fun current entry ->
                            current
                            |> Result.bind (fun values ->
                                let attributes = File.GetAttributes entry

                                if (attributes &&& FileAttributes.ReparsePoint) <> enum 0 then
                                    Error [ error "PRJ011" Manifest $"native resource traverses a link: {entry}" ]
                                elif (attributes &&& FileAttributes.Directory) <> enum 0 then
                                    collect root entry (depth + 1) (Ok values)
                                else
                                    let relative = Path.GetRelativePath(root, entry).Replace('\\', '/')
                                    let identity = readNative entry |> ContentHash.ofBytes |> ContentHash.value
                                    Ok($"{relative.Length}:{relative}:{identity}" :: values)))
                        state

                visitNative path 0

                collect path path 0 (Ok [])
                |> Result.map (List.rev >> String.concat "\n" >> ContentHash.ofString)

    let private parseQuoted lineNumber (value: string) =
        let trimmed = value.Trim()

        if trimmed.Length >= 2 && trimmed[0] = '"' && trimmed[trimmed.Length - 1] = '"' then
            let parsed = trimmed.Substring(1, trimmed.Length - 2)

            if parsed |> Seq.exists Char.IsControl then
                Error(error "PRJ003" Manifest $"line {lineNumber}: control character in quoted string")
            else
                Ok parsed
        else
            Error(error "PRJ003" Manifest $"line {lineNumber}: expected quoted string")

    let private semVer =
        Regex(
            "^(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)(?:-((?:0|[1-9][0-9]*|[0-9A-Za-z-]*[A-Za-z-][0-9A-Za-z-]*)(?:\\.(?:0|[1-9][0-9]*|[0-9A-Za-z-]*[A-Za-z-][0-9A-Za-z-]*))*))?(?:\\+[0-9A-Za-z-]+(?:\\.[0-9A-Za-z-]+)*)?$",
            RegexOptions.CultureInvariant
        )

    let private isExactSemVer (value: string) = semVer.IsMatch value

    // This is the implemented manifest grammar, not a general TOML parser. First join
    // bracketed array statements, then validate table/field identities and the finite
    // native payload grammar before constructing the manifest record.
    let private parseManifest (bytes: byte array) =
        let text = UTF8Encoding(false, true).GetString bytes
        let fields = Collections.Generic.Dictionary<string, string>(StringComparer.Ordinal)

        let dependencies =
            Collections.Generic.Dictionary<string, string * string option>(StringComparer.Ordinal)

        let extensionFields =
            Collections.Generic.Dictionary<string * string, string>(HashIdentity.Structural)

        let errors = ResizeArray<ProjectError>()
        let sourceTables = Collections.Generic.HashSet<string>(StringComparer.Ordinal)
        let nativeTables = Collections.Generic.HashSet<string>(StringComparer.Ordinal)
        let mutable table = ""

        let statements = ResizeArray<int * string>()
        let mutable pending: (int * string * int) option = None

        let bracketDelta (value: string) =
            value
            |> Seq.sumBy (function
                | '[' -> 1
                | ']' -> -1
                | _ -> 0)

        for index, rawLine in text.Replace("\r\n", "\n").Split('\n') |> Array.indexed do
            let line = rawLine.Trim()

            match pending with
            | Some(lineNumber, value, depth) ->
                let combined = value + " " + line
                let nextDepth = depth + bracketDelta line

                if nextDepth = 0 then
                    statements.Add(lineNumber, combined)
                    pending <- None
                else
                    pending <- Some(lineNumber, combined, nextDepth)
            | None ->
                let separator = line.IndexOf('=')

                let depth =
                    if separator >= 0 then
                        bracketDelta (line.Substring(separator + 1))
                    else
                        0

                if separator >= 0 && depth > 0 then
                    pending <- Some(index + 1, line, depth)
                else
                    statements.Add(index + 1, line)

        if pending.IsSome then
            errors.Add(error "PRJ003" Manifest "unterminated manifest array")

        for lineNumber, line in statements do

            if line <> "" && not (line.StartsWith('#')) then
                if line.StartsWith('[') then
                    if not (line.EndsWith(']')) then
                        table <- ""
                        errors.Add(error "PRJ003" Manifest $"line {lineNumber}: malformed manifest table")
                    elif line = "[package]" then
                        table <- "package"
                    elif line = "[dependencies]" then
                        table <- "dependencies"
                    elif
                        line = "[unsafe]"
                        || line.StartsWith("[native.", StringComparison.Ordinal)
                        || line.StartsWith("[source.targets.\"", StringComparison.Ordinal)
                    then
                        table <- line.Substring(1, line.Length - 2)

                        if table.StartsWith("native.", StringComparison.Ordinal) then
                            nativeTables.Add table |> ignore

                        if table.StartsWith("source.targets.", StringComparison.Ordinal) then
                            if Regex.IsMatch(table, "^source\\.targets\\.\"[^\"]+\"$") then
                                sourceTables.Add table |> ignore
                            else
                                errors.Add(
                                    error "PRJ002" Unsupported $"line {lineNumber}: unsupported source table '{line}'"
                                )
                    else
                        table <- ""
                        errors.Add(error "PRJ002" Unsupported $"line {lineNumber}: unsupported manifest table '{line}'")
                else
                    let separator = line.IndexOf('=')

                    if separator < 1 then
                        errors.Add(error "PRJ003" Manifest $"line {lineNumber}: malformed manifest assignment")
                    elif table = "" then
                        errors.Add(error "PRJ001" Manifest $"line {lineNumber}: package field outside [package]")
                    elif table = "dependencies" then
                        let alias = line.Substring(0, separator).Trim()
                        let value = line.Substring(separator + 1).Trim()
                        let paths = Regex.Matches(value, "(?:^|[,\\s])path\\s*=\\s*\"([^\"]+)\"")
                        let versions = Regex.Matches(value, "(?:^|[,\\s])version\\s*=\\s*\"([^\"]+)\"")

                        let residue =
                            Regex
                                .Replace(value, "(?:path|version)\\s*=\\s*\"[^\"]+\"", "")
                                .Replace("{", "")
                                .Replace("}", "")
                                .Replace(",", "")
                                .Trim()

                        if paths.Count > 1 then
                            errors.Add(error "PRJ004" Manifest $"line {lineNumber}: duplicate dependency member 'path'")
                        elif versions.Count > 1 then
                            errors.Add(
                                error "PRJ004" Manifest $"line {lineNumber}: duplicate dependency member 'version'"
                            )
                        elif
                            not (Regex.IsMatch(alias, "^[A-Za-z][A-Za-z0-9_-]*$"))
                            || paths.Count <> 1
                            || residue <> ""
                        then
                            errors.Add(
                                error
                                    "PRJ003"
                                    Manifest
                                    $"line {lineNumber}: dependency must be 'name = {{ path = \"...\", version = \"x.y.z\" }}'"
                            )
                        elif versions.Count = 1 && not (isExactSemVer versions[0].Groups[1].Value) then
                            errors.Add(
                                error "PRJ003" Manifest $"line {lineNumber}: dependency version must be exact SemVer"
                            )
                        elif dependencies.ContainsKey alias then
                            errors.Add(error "PRJ004" Manifest $"line {lineNumber}: duplicate dependency '{alias}'")
                        else
                            dependencies.Add(
                                alias,
                                (paths[0].Groups[1].Value,
                                 if versions.Count = 1 then
                                     Some versions[0].Groups[1].Value
                                 else
                                     None)
                            )
                    elif
                        table = "unsafe"
                        || table.StartsWith("native.", StringComparison.Ordinal)
                        || table.StartsWith("source.targets.\"", StringComparison.Ordinal)
                    then
                        let key = line.Substring(0, separator).Trim()
                        let value = line.Substring(separator + 1).Trim()
                        let identity = table, key

                        if extensionFields.ContainsKey identity then
                            errors.Add(error "PRJ004" Manifest $"line {lineNumber}: duplicate field '{table}.{key}'")
                        else
                            extensionFields.Add(identity, value)
                    else
                        let key = line.Substring(0, separator).Trim()

                        if
                            key <> "name"
                            && key <> "version"
                            && key <> "kind"
                            && key <> "root"
                            && key <> "entry"
                        then
                            errors.Add(
                                error "PRJ002" Unsupported $"line {lineNumber}: unsupported package field '{key}'"
                            )
                        elif fields.ContainsKey key then
                            errors.Add(error "PRJ004" Manifest $"line {lineNumber}: duplicate package field '{key}'")
                        else
                            match parseQuoted lineNumber (line.Substring(separator + 1)) with
                            | Ok value -> fields.Add(key, value)
                            | Error problem -> errors.Add problem

        for sourceTable in sourceTables do
            if not (extensionFields.ContainsKey(sourceTable, "paths")) then
                errors.Add(error "PRJ005" Manifest $"missing {sourceTable}.paths")

        if not (text.Split('\n') |> Array.exists (fun line -> line.Trim() = "[package]")) then
            errors.Add(error "PRJ001" Manifest "missing [package] table")

        for required in [ "name" ] do
            if not (fields.ContainsKey required) then
                errors.Add(error "PRJ005" Manifest $"missing package.{required}")

        let allowedExtensionFields table =
            if table = "unsafe" then
                Set.ofList [ "reasons"; "raw_ffi"; "raw_ffi_modules" ]
            elif Regex.IsMatch(table, "^source\.targets\.\"[^\"]+\"$") then
                Set.singleton "paths"
            elif Regex.IsMatch(table, "^native\.[A-Za-z][A-Za-z0-9_-]*$") then
                Set.ofList
                    [ "headers"
                      "include_roots"
                      "defines"
                      "clang_options"
                      "treaties"
                      "language"
                      "clang" ]
            elif Regex.IsMatch(table, "^native\.[A-Za-z][A-Za-z0-9_-]*\.targets\.\"[^\"]+\"$") then
                Set.ofList [ "order"; "runtime" ]
            elif
                Regex.IsMatch(
                    table,
                    "^native\.[A-Za-z][A-Za-z0-9_-]*\.targets\.\"[^\"]+\"\.inputs\.[A-Za-z][A-Za-z0-9_-]*$"
                )
            then
                Set.ofList [ "kind"; "path"; "name"; "deployment"; "loader"; "runtime" ]
            else
                Set.empty

        for nativeTable in nativeTables do
            if allowedExtensionFields nativeTable |> Set.isEmpty then
                errors.Add(error "PRJ002" Unsupported $"unsupported manifest table '{nativeTable}'")

        for KeyValue((extensionTable, extensionKey), _) in extensionFields do
            if not (Set.contains extensionKey (allowedExtensionFields extensionTable)) then
                errors.Add(error "PRJ002" Unsupported $"unsupported manifest field '{extensionTable}.{extensionKey}'")

        let fieldOr key fallback =
            match fields.TryGetValue key with
            | true, value -> value
            | false, _ -> fallback

        if errors.Count > 0 then
            Error(errors |> Seq.toList)
        elif fields.ContainsKey "version" && not (isExactSemVer fields["version"]) then
            Error [ error "PRJ003" Manifest "package.version must be exact SemVer" ]
        elif
            fieldOr "kind" "library" <> "executable"
            && fieldOr "kind" "library" <> "library"
        then
            Error [ error "PRJ006" Unsupported "package.kind must be executable or library" ]
        elif not (Regex.IsMatch(fields["name"], "^[A-Za-z][A-Za-z0-9_-]*(\.[A-Za-z][A-Za-z0-9_-]*)*$")) then
            Error [ error "PRJ008" Manifest "package.name must be a portable identifier" ]
        elif fields["name"].StartsWith("buk.", StringComparison.Ordinal) then
            Error
                [ error
                      "PRJ008"
                      Manifest
                      "package.name must not start with 'buk.', which is reserved for compiler-owned identities" ]
        elif fieldOr "kind" "library" = "executable" && not (fields.ContainsKey "entry") then
            Error [ error "PRJ005" Manifest "missing package.entry" ]
        elif fieldOr "kind" "library" = "library" && fields.ContainsKey "entry" then
            Error [ error "PRJ009" Manifest "library packages omit package.entry" ]
        elif
            fields.ContainsKey "entry"
            && not (fields["entry"].EndsWith(".buk", StringComparison.OrdinalIgnoreCase))
        then
            Error [ error "PRJ007" Manifest "package.entry must name a .buk file" ]
        else
            let extension table key =
                match extensionFields.TryGetValue((table, key)) with
                | true, value -> Some value
                | _ -> None

            // Regex matches alone could silently accept extra syntax. Check every gap
            // and the trailing residue so all array/object text belongs to this subset.
            let commaItems pattern (value: string) =
                let items = Regex.Matches(value, pattern) |> Seq.cast<Match> |> Seq.toList
                let mutable previous = 0
                let mutable valid = true

                for index, item in items |> List.indexed do
                    let separator = value.Substring(previous, item.Index - previous).Trim()
                    valid <- valid && separator = (if index = 0 then "" else ",")
                    previous <- item.Index + item.Length

                let tail = value.Substring(previous).Trim()

                if valid && (tail = "" || (not items.IsEmpty && tail = ",")) then
                    Some items
                else
                    None

            let arrayItems pattern (value: string) =
                if value.StartsWith('[') && value.EndsWith(']') then
                    commaItems pattern (value.Substring(1, value.Length - 2))
                else
                    None

            let quotedArray table key =
                match extension table key with
                | None -> Ok []
                | Some value ->
                    match arrayItems "\"([^\"]*)\"" value with
                    | Some items -> Ok(items |> List.map (fun item -> item.Groups[1].Value))
                    | None -> Error(error "PRJ003" Manifest $"{table}.{key} must be an array of strings")

            let quotedDefault table key fallback =
                match extension table key with
                | None -> Ok fallback
                | Some value -> parseQuoted 0 value

            // Each target table lists the member files that belong only to that target. A list is
            // non-empty and duplicate-free; files listed for other targets leave the package.
            let targetSources =
                extensionFields.Keys
                |> Seq.choose (fun (table, key) ->
                    let matched = Regex.Match(table, "^source\.targets\.\"([^\"]+)\"$")

                    if matched.Success && key = "paths" then
                        Some(matched.Groups[1].Value, table)
                    else
                        None)
                |> Seq.sortBy fst
                |> Seq.map (fun (triple, table) ->
                    quotedArray table "paths"
                    |> Result.bind (fun paths ->
                        if paths.IsEmpty then
                            Error(error "PRJ003" Manifest $"{table}.paths must list at least one source")
                        elif (paths |> List.distinct).Length <> paths.Length then
                            Error(error "PRJ004" Manifest $"{table}.paths lists a source twice")
                        else
                            Ok(triple, paths)))
                |> Seq.fold
                    (fun state item ->
                        state
                        |> Result.bind (fun values -> item |> Result.map (fun value -> value :: values)))
                    (Ok [])
                |> Result.map List.rev

            let parseKind =
                function
                | "system-library" -> Ok ManifestSystemLibrary
                | "static-archive" -> Ok ManifestStaticArchive
                | "import-library" -> Ok ManifestImportLibrary
                | "dynamic-library" -> Ok ManifestDynamicLibrary
                | "object-file" -> Ok ManifestObjectFile
                | "apple-framework" -> Ok ManifestAppleFramework
                | value -> Error(error "PRJ002" Unsupported $"unsupported native input kind '{value}'")

            let nativeNames =
                nativeTables
                |> Seq.choose (fun table ->
                    let matched = Regex.Match(table, "^native\.([A-Za-z][A-Za-z0-9_-]*)(?:\.|$)")

                    if matched.Success then
                        Some matched.Groups[1].Value
                    else
                        None)
                |> Seq.distinct
                |> Seq.sort
                |> Seq.toList

            let parseNative name =
                let baseTable = $"native.{name}"

                let targetTriples =
                    nativeTables
                    |> Seq.choose (fun table ->
                        let matched =
                            Regex.Match(table, $"^native\.{Regex.Escape name}\.targets\.\"([^\"]+)\"")

                        if matched.Success then
                            Some matched.Groups[1].Value
                        else
                            None)
                    |> Seq.distinct
                    |> Seq.sort
                    |> Seq.toList

                let parseTarget triple =
                    let table = $"{baseTable}.targets.\"{triple}\""

                    let inputs =
                        nativeTables
                        |> Seq.choose (fun candidate ->
                            let prefix = table + ".inputs."

                            if candidate.StartsWith(prefix, StringComparison.Ordinal) then
                                Some(candidate.Substring(prefix.Length))
                            else
                                None)
                        |> Seq.distinct
                        |> Seq.sort
                        |> Seq.map (fun id ->
                            let inputTable = table + ".inputs." + id

                            quotedDefault inputTable "kind" ""
                            |> Result.bind parseKind
                            |> Result.bind (fun kind ->
                                let optional key =
                                    match extension inputTable key with
                                    | None -> Ok None
                                    | Some value -> parseQuoted 0 value |> Result.map Some

                                optional "path"
                                |> Result.bind (fun path ->
                                    optional "name"
                                    |> Result.bind (fun sdkName ->
                                        optional "deployment"
                                        |> Result.bind (fun deployment ->
                                            optional "loader"
                                            |> Result.bind (fun loader ->
                                                optional "runtime"
                                                |> Result.bind (fun runtime ->
                                                    let validSource =
                                                        match kind with
                                                        | ManifestSystemLibrary
                                                        | ManifestAppleFramework -> sdkName.IsSome && path.IsNone
                                                        | _ -> path.IsSome && sdkName.IsNone

                                                    if not validSource then
                                                        Error(
                                                            error
                                                                "PRJ003"
                                                                Manifest
                                                                $"native input '{id}' has an invalid kind/source pairing"
                                                        )
                                                    else
                                                        Ok
                                                            { Id = id
                                                              Kind = kind
                                                              Path = path
                                                              Name = sdkName
                                                              Deployment = deployment
                                                              Loader = loader
                                                              Runtime = runtime })))))))
                        |> Seq.toList

                    let order =
                        match extension table "order" with
                        | None -> Error(error "PRJ005" Manifest $"missing {table}.order")
                        | Some value ->
                            let invalid () =
                                Error(error "PRJ003" Manifest $"invalid native order for '{name}'")

                            match
                                arrayItems
                                    "\{\s*(input|whole_archive)\s*=\s*\"([^\"]+)\"\s*\}|\{\s*group\s*=\s*\[([^\]]*)\]\s*\}"
                                    value
                            with
                            | None -> invalid ()
                            | Some items ->
                                items
                                |> List.map (fun item ->
                                    match item.Groups[1].Value with
                                    | "input" -> Ok(ManifestInput item.Groups[2].Value)
                                    | "whole_archive" -> Ok(ManifestWholeArchive item.Groups[2].Value)
                                    | _ ->
                                        match commaItems "\"([^\"]+)\"" item.Groups[3].Value with
                                        | Some values ->
                                            Ok(ManifestGroup(values |> List.map (fun value -> value.Groups[1].Value)))
                                        | None -> invalid ())
                                |> List.fold
                                    (fun state value ->
                                        state
                                        |> Result.bind (fun values ->
                                            value |> Result.map (fun value -> value :: values)))
                                    (Ok [])
                                |> Result.map List.rev

                    let runtime =
                        match extension table "runtime" with
                        | None -> Ok []
                        | Some value ->
                            let parsePayload (item: Match) =
                                let parsedFields = commaItems "([A-Za-z_]+)\s*=\s*\"([^\"]*)\"" item.Groups[1].Value

                                let fields =
                                    parsedFields
                                    |> Option.toList
                                    |> List.concat
                                    |> List.map (fun field -> field.Groups[1].Value, field.Groups[2].Value)

                                let field name =
                                    fields |> List.tryFind (fst >> (=) name) |> Option.map snd

                                match field "id", field "path", field "destination", field "loader" with
                                | Some id, Some path, Some destination, Some loader when
                                    fields.Length = 4 && parsedFields.IsSome
                                    ->
                                    Ok
                                        { Id = id
                                          Path = path
                                          Destination = destination
                                          Loader = loader }
                                | _ ->
                                    Error(
                                        error
                                            "PRJ003"
                                            Manifest
                                            $"native runtime for '{name}' requires id, path, destination, and loader"
                                    )

                            match arrayItems "\{([^{}]+)\}" value with
                            | None -> Error(error "PRJ003" Manifest $"invalid native runtime for '{name}'")
                            | Some objects ->
                                objects
                                |> List.map parsePayload
                                |> List.fold
                                    (fun state payload ->
                                        state
                                        |> Result.bind (fun values ->
                                            payload |> Result.map (fun value -> value :: values)))
                                    (Ok [])
                                |> Result.map List.rev

                    inputs
                    |> List.fold
                        (fun state input ->
                            state
                            |> Result.bind (fun values -> input |> Result.map (fun value -> value :: values)))
                        (Ok [])
                    |> Result.bind (fun inputs ->
                        order
                        |> Result.bind (fun order ->
                            runtime
                            |> Result.bind (fun runtime ->
                                let inputs = List.rev inputs
                                let ids = inputs |> List.map _.Id |> Set.ofList

                                let orderedIds =
                                    order
                                    |> List.collect (function
                                        | ManifestInput id
                                        | ManifestWholeArchive id -> [ id ]
                                        | ManifestGroup values -> values)

                                let runtimeById =
                                    runtime |> List.map (fun payload -> payload.Id, payload) |> Map.ofList

                                let invalidInput =
                                    inputs
                                    |> List.tryFind (fun input ->
                                        match input.Kind, input.Deployment, input.Loader, input.Runtime with
                                        | (ManifestImportLibrary | ManifestDynamicLibrary),
                                          Some "packaged",
                                          Some loader,
                                          Some id ->
                                            match Map.tryFind id runtimeById with
                                            | Some payload -> payload.Loader <> loader
                                            | None -> true
                                        | (ManifestImportLibrary | ManifestDynamicLibrary),
                                          Some "external",
                                          Some _,
                                          None -> false
                                        | ManifestImportLibrary, _, _, _
                                        | ManifestDynamicLibrary, _, _, _ -> true
                                        | _, None, None, None -> false
                                        | _ -> true)

                                let invalidOrder =
                                    order
                                    |> List.exists (function
                                        | ManifestGroup values ->
                                            values
                                            |> List.exists (fun id ->
                                                inputs
                                                |> List.tryFind (fun input -> input.Id = id)
                                                |> Option.exists (fun input -> input.Kind <> ManifestStaticArchive))
                                        | ManifestWholeArchive id ->
                                            inputs
                                            |> List.tryFind (fun input -> input.Id = id)
                                            |> Option.exists (fun input -> input.Kind <> ManifestStaticArchive)
                                        | ManifestInput _ -> false)

                                // Runtime payload IDs must have exactly one packaged input owner.
                                // External deployments carry no payload; group/whole-archive
                                // directives are meaningful only for static archives.
                                let runtimeReferences =
                                    inputs
                                    |> List.choose (fun input ->
                                        match input.Deployment, input.Runtime with
                                        | Some "packaged", Some runtimeId -> Some runtimeId
                                        | _ -> None)

                                let invalidRuntime =
                                    runtime
                                    |> List.tryFind (fun payload ->
                                        runtimeReferences |> List.filter ((=) payload.Id) |> List.length <> 1)

                                if orderedIds |> List.exists (ids.Contains >> not) then
                                    Error(
                                        error
                                            "PRJ003"
                                            Manifest
                                            $"native order for '{name}' references an unknown input"
                                    )
                                elif runtime |> List.map _.Id |> List.distinct |> List.length <> runtime.Length then
                                    Error(error "PRJ004" Manifest $"native runtime for '{name}' has duplicate ids")
                                elif invalidRuntime.IsSome then
                                    Error(
                                        error
                                            "PRJ003"
                                            Manifest
                                            $"native runtime '{invalidRuntime.Value.Id}' for '{name}' requires exactly one packaged input"
                                    )
                                elif invalidInput.IsSome then
                                    Error(
                                        error
                                            "PRJ003"
                                            Manifest
                                            $"native input '{invalidInput.Value.Id}' has invalid deployment"
                                    )
                                elif invalidOrder then
                                    Error(
                                        error
                                            "PRJ003"
                                            Manifest
                                            $"native archive policy for '{name}' requires static archives"
                                    )
                                else
                                    Ok
                                        { Triple = triple
                                          Inputs = inputs
                                          Order = order
                                          Runtime = runtime })))

                quotedArray baseTable "headers"
                |> Result.bind (fun headers ->
                    quotedArray baseTable "include_roots"
                    |> Result.bind (fun includeRoots ->
                        quotedArray baseTable "defines"
                        |> Result.bind (fun defines ->
                            quotedArray baseTable "clang_options"
                            |> Result.bind (fun clangOptions ->
                                quotedArray baseTable "treaties"
                                |> Result.bind (fun treaties ->
                                    quotedDefault baseTable "language" "c"
                                    |> Result.bind (fun language ->
                                        quotedDefault baseTable "clang" "sdk-default"
                                        |> Result.bind (fun clang ->
                                            targetTriples
                                            |> List.map parseTarget
                                            |> List.fold
                                                (fun state target ->
                                                    state
                                                    |> Result.bind (fun values ->
                                                        target |> Result.map (fun value -> value :: values)))
                                                (Ok [])
                                            |> Result.map (fun targets ->
                                                { Name = name
                                                  Headers = headers
                                                  IncludeRoots = includeRoots
                                                  Defines = defines
                                                  ClangOptions = clangOptions
                                                  Treaties = treaties
                                                  Language = language
                                                  Clang = clang
                                                  Targets = List.rev targets }))))))))

            let nativeDependencies =
                nativeNames
                |> List.map parseNative
                |> List.fold
                    (fun state dependency ->
                        state
                        |> Result.bind (fun values -> dependency |> Result.map (fun value -> value :: values)))
                    (Ok [])

            let unsafeReasons = quotedDefault "unsafe" "reasons" "review"
            let rawFfi = quotedDefault "unsafe" "raw_ffi" "deny"
            let rawModules = quotedArray "unsafe" "raw_ffi_modules"

            targetSources
            |> Result.bind (fun targetSources ->
                nativeDependencies
                |> Result.bind (fun nativeDependencies ->
                    unsafeReasons
                    |> Result.bind (fun unsafeReasons ->
                        rawFfi
                        |> Result.bind (fun rawFfi ->
                            rawModules
                            |> Result.bind (fun rawModules ->
                                if unsafeReasons <> "review" && unsafeReasons <> "strict" then
                                    Error(error "PRJ002" Unsupported "unsafe.reasons must be review or strict")
                                elif rawFfi <> "deny" && rawFfi <> "audited" then
                                    Error(error "PRJ002" Unsupported "unsafe.raw_ffi must be deny or audited")
                                elif rawFfi = "deny" && not rawModules.IsEmpty then
                                    Error(
                                        error "PRJ003" Manifest "raw_ffi_modules requires unsafe.raw_ffi = audited"
                                    )
                                else
                                    Ok(targetSources, nativeDependencies, unsafeReasons, rawFfi, rawModules))))))
            |> Result.map (fun (targetSources, nativeDependencies, unsafeReasons, rawFfi, rawModules) ->
                { Name = fields["name"]
                  Version = fieldOr "version" "0.0.0"
                  Kind = fieldOr "kind" "library"
                  Root = fieldOr "root" "src"
                  Entry =
                    if fields.ContainsKey "entry" then
                        Some fields["entry"]
                    else
                        None
                  TargetSources = targetSources
                  Dependencies =
                    dependencies
                    |> Seq.map (fun pair ->
                        { Alias = pair.Key
                          Path = fst pair.Value
                          Version = snd pair.Value })
                    |> Seq.sortBy _.Alias
                    |> Seq.toList
                  StrictUnsafeReasons = unsafeReasons = "strict"
                  RawFfiRequested = rawFfi = "audited"
                  RawFfiModules = rawModules
                  NativeDependencies = List.rev nativeDependencies
                  Hash = ContentHash.ofBytes bytes })
            |> Result.mapError List.singleton

    let private resolveNative
        native
        (packagePath: string)
        (packageName: string)
        (target: TargetIdentity)
        (toolchainIdentity: string)
        (dependencies: ManifestNativeDependency list)
        =
        let readNative, _, observe = native
        let packageRoot = Path.GetDirectoryName packagePath

        let confined relative =
            let path = Path.GetFullPath(relative, packageRoot)

            if Path.IsPathRooted relative || not (admittedPackagePath packageRoot path) then
                Error [ error "PRJ011" Manifest $"native path '{relative}' escapes the package root" ]
            else
                observe path false None
                Ok path

        dependencies
        |> List.sortBy _.Name
        |> List.fold
            (fun state (dependency: ManifestNativeDependency) ->
                state
                |> Result.bind (fun (inputs, order, runtime, resources) ->
                    match
                        dependency.Targets
                        |> List.tryFind (fun selected -> selected.Triple = target.Triple)
                    with
                    | None ->
                        Error
                            [ error
                                  "PRJ025"
                                  Unsupported
                                  $"native dependency '{dependency.Name}' has no target '{target.Triple}'" ]
                    | Some selected ->
                        let dependencyId = packageName + "/" + dependency.Name
                        let qualify id = dependencyId + "/" + id

                        let resolveInput (input: ManifestNativeInput) =
                            match input.Path, input.Name with
                            | Some relative, None ->
                                confined relative
                                |> Result.bind (fun path ->
                                    if not (File.Exists path) then
                                        Error [ error "PRJ026" Input $"native input does not exist: {path}" ]
                                    else
                                        Ok
                                            { Dependency = dependencyId
                                              Id = qualify input.Id
                                              Kind = input.Kind
                                              Path = Some path
                                              SdkName = None
                                              Identity = readNative path |> ContentHash.ofBytes })
                            | None, Some name when
                                (input.Kind = ManifestSystemLibrary || input.Kind = ManifestAppleFramework)
                                && isValidSdkName name
                                ->
                                Ok
                                    { Dependency = dependencyId
                                      Id = qualify input.Id
                                      Kind = input.Kind
                                      Path = None
                                      SdkName = Some name
                                      Identity = ContentHash.ofString $"{toolchainIdentity}|{target.Triple}|{name}" }
                            | _ ->
                                Error
                                    [ error
                                          "PRJ027"
                                          Manifest
                                          $"native input '{input.Id}' has an invalid kind/source pairing" ]

                        let resolveRuntime (payload: ManifestRuntimePayload) =
                            if not (isValidSdkName payload.Id && isValidSdkName payload.Loader) then
                                Error [ error "PRJ029" Manifest "runtime id and loader must be portable leaf names" ]
                            else
                                normalizeRuntimeDestination payload.Destination
                                |> Result.mapError (fun problem -> [ error "PRJ029" Manifest problem ])
                                |> Result.bind (fun destination ->
                                    confined payload.Path
                                    |> Result.bind (fun path ->
                                        if not (File.Exists path) then
                                            Error [ error "PRJ028" Input $"runtime payload does not exist: {path}" ]
                                        else
                                            Ok
                                                { Id = qualify payload.Id
                                                  SourcePath = path
                                                  Destination = destination
                                                  Loader = payload.Loader
                                                  Identity = readNative path |> ContentHash.ofBytes }))

                        let resolveResource kind relative =
                            confined relative
                            |> Result.bind (fun path ->
                                nativeResourceIdentity native kind path
                                |> Result.map (fun identity ->
                                    { Dependency = dependencyId
                                      Kind = kind
                                      Path = path
                                      Identity = identity }))

                        let declaredResources =
                            [ yield! dependency.Headers |> List.map (fun path -> NativeHeader, path)
                              yield! dependency.IncludeRoots |> List.map (fun path -> NativeIncludeRoot, path)
                              yield! dependency.Treaties |> List.map (fun path -> NativeTreaty, path) ]

                        selected.Inputs
                        |> List.map resolveInput
                        |> List.fold
                            (fun current value ->
                                current
                                |> Result.bind (fun values ->
                                    value |> Result.map (fun resolved -> resolved :: values)))
                            (Ok [])
                        |> Result.bind (fun selectedInputs ->
                            selected.Runtime
                            |> List.map resolveRuntime
                            |> List.fold
                                (fun current value ->
                                    current
                                    |> Result.bind (fun values ->
                                        value |> Result.map (fun resolved -> resolved :: values)))
                                (Ok [])
                            |> Result.bind (fun selectedRuntime ->
                                declaredResources
                                |> List.map (fun (kind, path) -> resolveResource kind path)
                                |> List.fold
                                    (fun current value ->
                                        current
                                        |> Result.bind (fun values ->
                                            value |> Result.map (fun resolved -> resolved :: values)))
                                    (Ok [])
                                |> Result.map (fun selectedResources ->
                                    List.rev selectedInputs @ inputs,
                                    order
                                    @ (selected.Order
                                       |> List.map (function
                                           | ManifestInput id -> ResolvedInput(qualify id)
                                           | ManifestGroup ids -> ResolvedGroup(List.map qualify ids)
                                           | ManifestWholeArchive id -> ResolvedWholeArchive(qualify id))),
                                    List.rev selectedRuntime @ runtime,
                                    List.rev selectedResources @ resources)))))
            (Ok([], [], [], []))

    // Inventory all discovered manifests and every .buk file under their source roots,
    // including target variants. Missing owners, overlapping owners and links are errors;
    // qualification must not silently omit a source just because it is not the active entry.
    let sourceInventoryWithPolicy (cancellation: CancellationToken) (limits: QueryLimits) directory =
        try
            cancellation.ThrowIfCancellationRequested()
            let root = AbsolutePath.normalize directory
            let problems = ResizeArray<ProjectError>()
            let files = ResizeArray<string>()
            let mutable entries = 0L

            let rec discover path depth =
                cancellation.ThrowIfCancellationRequested()
                entries <- entries + 1L
                checkCapacity path "source-entries" limits.MaxSourceEntries entries
                checkCapacity path "source-depth" limits.MaxSourceDepth (int64 depth)
                let attributes = File.GetAttributes path

                if (attributes &&& FileAttributes.ReparsePoint) <> enum 0 then
                    problems.Add(error "PRJ011" Manifest $"source inventory traverses a link: {path}")
                elif (attributes &&& FileAttributes.Directory) <> enum 0 then
                    for entry in Directory.EnumerateFileSystemEntries path do
                        discover entry (depth + 1)
                else
                    files.Add path

            if hasReparsePointBelow (Path.GetPathRoot root) root then
                Error [ error "PRJ011" Manifest $"source inventory root traverses a link: {root}" ]
            elif not (Directory.Exists root) then
                Error [ error "PRJ012" Input $"source inventory root does not exist: {root}" ]
            else
                discover root 0

                let orderedFiles =
                    files
                    |> Seq.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right))
                    |> Seq.toList

                let manifests =
                    orderedFiles
                    |> List.filter (fun path -> pathComparer.Equals(Path.GetFileName path, "buk.toml"))

                checkCapacity root "packages" limits.MaxPackages (int64 manifests.Length)

                if manifests.IsEmpty then
                    problems.Add(error "PRJ010" Input $"source inventory contains no manifests: {root}")

                let sources = Collections.Generic.HashSet<string>(pathComparer)
                let packages = ResizeArray<SourceInventoryPackage>()

                for path in manifests do
                    let bytes =
                        readBoundedFile
                            cancellation
                            (fun path size -> checkCapacity path "manifest-bytes" limits.MaxManifestBytes size)
                            path

                    match parseManifest bytes with
                    | Error errors ->
                        for problem in errors do
                            problems.Add
                                { problem with
                                    Message = $"{path}: {problem.Message}" }
                    | Ok manifest ->
                        let packageDirectory = Path.GetDirectoryName path
                        let sourceRoot = Path.GetFullPath(manifest.Root, packageDirectory)

                        if
                            Path.IsPathRooted manifest.Root
                            || not (admittedPackagePath packageDirectory sourceRoot)
                        then
                            problems.Add(error "PRJ011" Manifest $"package.root escapes its package: {path}")
                        elif not (Directory.Exists sourceRoot) then
                            problems.Add(error "PRJ012" Input $"source root does not exist: {sourceRoot}")
                        else
                            let owned =
                                orderedFiles
                                |> List.filter (fun file ->
                                    pathComparer.Equals(Path.GetExtension file, ".buk")
                                    && confinedPath sourceRoot file)

                            if owned.IsEmpty then
                                problems.Add(error "PRJ012" Input $"source root contains no .buk files: {sourceRoot}")

                            for declared in
                                (manifest.Entry |> Option.toList) @ (manifest.TargetSources |> List.collect snd) do
                                let selected = Path.GetFullPath(declared, packageDirectory)

                                if Path.IsPathRooted declared || not (admittedPackagePath sourceRoot selected) then
                                    problems.Add(
                                        error "PRJ011" Manifest $"declared source escapes its root: {selected}"
                                    )
                                elif not (File.Exists selected) then
                                    problems.Add(error "PRJ012" Input $"declared source does not exist: {selected}")
                                elif not (owned |> List.exists (fun file -> pathComparer.Equals(file, selected))) then
                                    problems.Add(
                                        error
                                            "PRJ012"
                                            Input
                                            $"declared source is not an inventoried .buk file: {selected}"
                                    )

                            for source in owned do
                                if not (sources.Add source) then
                                    problems.Add(
                                        error "PRJ017" Manifest $"source has multiple manifest owners: {source}"
                                    )

                            packages.Add
                                { ManifestPath = path
                                  Manifest = manifest
                                  SourcePaths = owned }

                for path in orderedFiles do
                    cancellation.ThrowIfCancellationRequested()

                    if
                        pathComparer.Equals(Path.GetExtension path, ".buk")
                        && not (sources.Contains path)
                    then
                        problems.Add(error "PRJ012" Input $"production source has no manifest owner: {path}")

                let mutable totalBytes = 0L

                let admitted =
                    sources
                    |> Seq.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right))
                    |> Seq.choose (fun path ->
                        let bytes =
                            readBoundedFile
                                cancellation
                                (fun path size ->
                                    checkCapacity path "source-bytes" limits.MaxSourceBytes size
                                    totalBytes <- totalBytes + size
                                    checkCapacity path "total-source-bytes" limits.MaxTotalSourceBytes totalBytes)
                                path

                        match Text.admit (SourceFileId.create 1) bytes with
                        | Ok source -> Some(path, source)
                        | Error problem ->
                            problems.Add(error "PRJ013" Input $"source is not valid UTF-8: {path}: {problem}")
                            None)
                    |> Seq.toList

                cancellation.ThrowIfCancellationRequested()

                if problems.Count > 0 then
                    Error(
                        problems
                        |> Seq.sortBy (fun problem -> problem.Id, problem.Message)
                        |> Seq.toList
                    )
                else
                    let packages = packages |> Seq.toList

                    let identity =
                        [ for package in packages do
                              yield package.ManifestPath, package.Manifest.Hash
                          for path, source in admitted do
                              yield path, Text.hash source ]
                        |> List.map (fun (path, hash) ->
                            let relative = Path.GetRelativePath(root, path).Replace('\\', '/')
                            $"{relative.Length}:{relative}:{ContentHash.value hash}")
                        |> String.concat "\n"
                        |> ContentHash.ofString

                    Ok
                        { Root = root
                          Packages = packages
                          Sources = admitted
                          Identity = identity }
        with
        | :? OperationCanceledException when cancellation.IsCancellationRequested ->
            Error [ error "PRJ031" Cancelled "source inventory cancelled" ]
        | LoadCapacityExceeded capacity ->
            Error [ error "PRJ019" (Capacity capacity) $"{capacity.Limit} exceeds {capacity.Maximum}: {capacity.Key}" ]
        | :? UnauthorizedAccessException as problem -> Error [ error "PRJ014" Infrastructure problem.Message ]
        | :? IOException as problem -> Error [ error "PRJ014" Infrastructure problem.Message ]
        | :? DecoderFallbackException as problem ->
            Error [ error "PRJ003" Manifest $"manifest is not valid UTF-8: {problem.Message}" ]
        | :? ArgumentException as problem ->
            Error [ error "PRJ011" Manifest $"invalid source inventory path: {problem.Message}" ]
        | :? NotSupportedException as problem ->
            Error [ error "PRJ011" Manifest $"invalid source inventory path: {problem.Message}" ]

    let private loadCore
        (cancellation: CancellationToken)
        (limits: QueryLimits)
        (observe: string -> bool -> byte array option -> unit)
        manifestPath
        target
        profile
        toolchainIdentity
        =
        try
            cancellation.ThrowIfCancellationRequested()
            let mutable totalSourceBytes = 0L

            let native = nativePolicy cancellation limits observe

            let readInput limit maximum isSource path =
                observe path false None

                let bytes =
                    readBoundedFile
                        cancellation
                        (fun path length ->
                            checkCapacity path limit maximum length

                            if isSource then
                                checkCapacity
                                    path
                                    "total-source-bytes"
                                    limits.MaxTotalSourceBytes
                                    (totalSourceBytes + length)

                                totalSourceBytes <- totalSourceBytes + length)
                        path

                observe path false (Some bytes)
                bytes

            // Completed snapshots are shared by normalized path within this request.
            // The separate visiting set detects cycles before cache lookup; active plus
            // completed package counts participate in the package capacity check.
            let snapshots =
                Collections.Generic.Dictionary<string, WorkspaceSnapshot>(pathComparer)

            let rec loadManifest visiting manifestPath =
                cancellation.ThrowIfCancellationRequested()
                let fullManifestPath = AbsolutePath.normalize manifestPath
                observe fullManifestPath false None

                if visiting |> Set.exists (fun path -> pathComparer.Equals(path, fullManifestPath)) then
                    Error [ error "PRJ016" Manifest $"dependency cycle reaches: {fullManifestPath}" ]
                elif snapshots.ContainsKey fullManifestPath then
                    Ok snapshots[fullManifestPath]
                elif not (File.Exists fullManifestPath) then
                    Error [ error "PRJ010" Input $"manifest does not exist: {fullManifestPath}" ]
                else
                    checkCapacity
                        fullManifestPath
                        "packages"
                        limits.MaxPackages
                        (int64 snapshots.Count + int64 visiting.Count + 1L)

                    checkCapacity fullManifestPath "load-depth" limits.MaxLoadDepth (int64 visiting.Count + 1L)

                    let manifestBytes =
                        readInput "manifest-bytes" limits.MaxManifestBytes false fullManifestPath

                    match parseManifest manifestBytes with
                    | Error errors -> Error errors
                    | Ok manifest ->
                        (let packageDirectory = Path.GetDirectoryName fullManifestPath
                         let rootPath = Path.GetFullPath(manifest.Root, packageDirectory)

                         if
                             Path.IsPathRooted manifest.Root
                             || manifest.Entry |> Option.exists Path.IsPathRooted
                             || manifest.TargetSources |> List.exists (snd >> List.exists Path.IsPathRooted)
                             || not (admittedPackagePath packageDirectory rootPath)
                         then
                             Error [ error "PRJ011" Manifest "package.root or package.entry escapes the package root" ]
                         else
                             observe rootPath true None

                             let dependencies =
                                 manifest.Dependencies
                                 |> List.fold
                                     (fun state requirement ->
                                         state
                                         |> Result.bind (fun values ->
                                             let dependencyDirectory =
                                                 Path.GetFullPath(requirement.Path, packageDirectory)

                                             if
                                                 Path.IsPathRooted requirement.Path
                                                 || hasReparsePointBelow packageDirectory dependencyDirectory
                                             then
                                                 Error
                                                     [ error
                                                           "PRJ011"
                                                           Manifest
                                                           "dependency.path must be relative and link-free" ]
                                             else
                                                 loadManifest
                                                     (Set.add fullManifestPath visiting)
                                                     (Path.Combine(dependencyDirectory, "buk.toml"))
                                                 |> Result.bind (fun dependency ->
                                                     if dependency.Manifest.Kind <> "library" then
                                                         Error
                                                             [ error
                                                                   "PRJ018"
                                                                   Manifest
                                                                   $"dependency '{dependency.Manifest.Name}' is not a library" ]
                                                     elif
                                                         requirement.Version
                                                         |> Option.exists ((<>) dependency.Manifest.Version)
                                                     then
                                                         Error
                                                             [ error
                                                                   "PRJ022"
                                                                   Manifest
                                                                   $"dependency '{dependency.Manifest.Name}' resolved version '{dependency.Manifest.Version}', expected exact '{requirement.Version.Value}'" ]
                                                     else
                                                         Ok((requirement.Alias, dependency) :: values))))
                                     (Ok [])
                                 |> Result.map List.rev

                             dependencies
                             |> Result.bind (fun dependencies ->
                                 // Every .buk file under package.root is a member, except files that
                                 // target tables list only for other targets. A declared target table
                                 // requires an exact entry for the selected target.
                                 let relativeOf (path: string) =
                                     Path.GetRelativePath(packageDirectory, path).Replace('\\', '/')

                                 let declared paths =
                                     paths
                                     |> List.map (fun (path: string) -> Path.GetFullPath(path, packageDirectory))

                                 let discovered =
                                     let files = ResizeArray<string>()
                                     let mutable entries = 0L

                                     let rec walk directory depth =
                                         cancellation.ThrowIfCancellationRequested()
                                         checkCapacity directory "source-depth" limits.MaxSourceDepth (int64 depth)

                                         for entry in Directory.EnumerateFileSystemEntries directory do
                                             entries <- entries + 1L
                                             checkCapacity entry "source-entries" limits.MaxSourceEntries entries
                                             let attributes = File.GetAttributes entry

                                             if (attributes &&& FileAttributes.ReparsePoint) <> enum 0 then
                                                 raise (ArgumentException $"package source traverses a link: {entry}")
                                             elif (attributes &&& FileAttributes.Directory) <> enum 0 then
                                                 walk entry (depth + 1)
                                             elif pathComparer.Equals(Path.GetExtension entry, ".buk") then
                                                 files.Add(AbsolutePath.normalize entry)

                                     if Directory.Exists rootPath then
                                         walk rootPath 0

                                     files
                                     |> Seq.sortWith (fun left right ->
                                         StringComparer.Ordinal.Compare(relativeOf left, relativeOf right))
                                     |> Seq.toList

                                 let listedProblems =
                                     manifest.TargetSources
                                     |> List.collect (snd >> declared)
                                     |> List.choose (fun path ->
                                         if not (admittedPackagePath rootPath path) then
                                             Some(
                                                 error "PRJ011" Manifest $"target source escapes package.root: {path}"
                                             )
                                         elif not (pathComparer.Equals(Path.GetExtension path, ".buk")) then
                                             Some(
                                                 error
                                                     "PRJ007"
                                                     Manifest
                                                     $"target source must name a .buk file: {path}"
                                             )
                                         elif not (File.Exists path) then
                                             Some(error "PRJ012" Input $"target source does not exist: {path}")
                                         else
                                             None)

                                 let members =
                                     match manifest.TargetSources, listedProblems with
                                     | _, problem :: rest -> Error(problem :: rest)
                                     | [], [] -> Ok discovered
                                     | targets, [] ->
                                         match targets |> List.tryFind (fst >> (=) target.Triple) with
                                         | None ->
                                             Error
                                                 [ error
                                                       "PRJ021"
                                                       Unsupported
                                                       $"package '{manifest.Name}' has no source for target '{target.Triple}'" ]
                                         | Some(_, selected) ->
                                             let selected = declared selected

                                             let excluded =
                                                 targets
                                                 |> List.filter (fst >> (<>) target.Triple)
                                                 |> List.collect (snd >> declared)
                                                 |> List.filter (fun path ->
                                                     not (
                                                         selected
                                                         |> List.exists (fun value ->
                                                             pathComparer.Equals(value, path))
                                                     ))

                                             discovered
                                             |> List.filter (fun path ->
                                                 not (
                                                     excluded
                                                     |> List.exists (fun value -> pathComparer.Equals(value, path))
                                                 ))
                                             |> Ok

                                 members
                                 |> Result.bind (fun members ->
                                     let entryPath =
                                         manifest.Entry
                                         |> Option.map (fun entry -> Path.GetFullPath(entry, packageDirectory))

                                     match entryPath with
                                     | Some entryPath when not (admittedPackagePath rootPath entryPath) ->
                                         Error [ error "PRJ011" Manifest "package.entry escapes package.root" ]
                                     | Some entryPath when not (File.Exists entryPath) ->
                                         Error [ error "PRJ012" Input $"entry source does not exist: {entryPath}" ]
                                     | Some entryPath when
                                         not (
                                             members |> List.exists (fun path -> pathComparer.Equals(path, entryPath))
                                         )
                                         ->
                                         Error
                                             [ error
                                                   "PRJ012"
                                                   Input
                                                   $"entry source is not a member for target '{target.Triple}': {entryPath}" ]
                                     | _ when members.IsEmpty ->
                                         Error
                                             [ error
                                                   "PRJ012"
                                                   Input
                                                   $"package source root has no .buk file: {rootPath}" ]
                                     | _ ->
                                         members
                                         |> List.map (fun path ->
                                             observe path false None

                                             path,
                                             relativeOf path,
                                             readInput "source-bytes" limits.MaxSourceBytes true path)
                                         |> PackageSources.create
                                             fullManifestPath
                                             // The primary is the member the entry matched, in the
                                             // member's own spelling.
                                             (entryPath
                                              |> Option.bind (fun entryPath ->
                                                  members
                                                  |> List.tryFind (fun path -> pathComparer.Equals(path, entryPath)))
                                              |> Option.map relativeOf)
                                         |> Result.mapError (fun (path, message) ->
                                             if pathComparer.Equals(path, fullManifestPath) then
                                                 [ error
                                                       "PRJ012"
                                                       Input
                                                       $"package sources are not admitted: {message}" ]
                                             else
                                                 [ error
                                                       "PRJ013"
                                                       Input
                                                       $"package source is not valid UTF-8: {path}: {message}" ]))
                                 |> Result.bind (fun sources ->
                                     resolveNative
                                         native
                                         fullManifestPath
                                         manifest.Name
                                         target
                                         toolchainIdentity
                                         manifest.NativeDependencies
                                     |> Result.map
                                         (fun (nativeInputs, nativeOrder, runtimePayloads, nativeResources) ->
                                             // Both identities are placeholders until `seal`
                                             // derives them from the fields below.
                                             let snapshot =
                                                 { ManifestPath = fullManifestPath
                                                   ManifestContent = ReadOnlyMemory manifestBytes
                                                   Manifest = manifest
                                                   Sources = sources
                                                   Dependencies = dependencies
                                                   NativeInputs = nativeInputs
                                                   NativeOrder = nativeOrder
                                                   RuntimePayloads = runtimePayloads
                                                   NativeResources = nativeResources
                                                   Target = target
                                                   Profile = profile
                                                   ToolchainIdentity = toolchainIdentity
                                                   Identity = manifest.Hash
                                                   OwnIdentity = manifest.Hash }
                                                 |> WorkspaceSnapshot.seal

                                             snapshots.Add(fullManifestPath, snapshot)
                                             snapshot))))

            loadManifest Set.empty manifestPath
            |> Result.bind (fun root ->
                let packages =
                    snapshots.Values
                    |> Seq.map (fun snapshot -> snapshot.Manifest.Name, snapshot.ManifestPath)
                    |> Seq.sort
                    |> Seq.toList

                match
                    packages
                    |> List.groupBy fst
                    |> List.tryPick (fun (name, values) ->
                        let seen = Collections.Generic.HashSet<string>(pathComparer)

                        let paths =
                            values |> List.map (snd >> AbsolutePath.normalize) |> List.filter seen.Add

                        if paths.Length > 1 then Some name else None)
                with
                | Some name -> Error [ error "PRJ017" Manifest $"package '{name}' resolves from multiple paths" ]
                | None -> Ok root)
            |> fun result ->
                cancellation.ThrowIfCancellationRequested()
                result
        with
        | :? OperationCanceledException when cancellation.IsCancellationRequested ->
            Error [ error "PRJ031" Cancelled "package loading cancelled" ]
        | LoadCapacityExceeded capacity ->
            Error [ error "PRJ019" (Capacity capacity) $"{capacity.Limit} exceeds {capacity.Maximum}: {capacity.Key}" ]
        | :? UnauthorizedAccessException as problem -> Error [ error "PRJ014" Infrastructure problem.Message ]
        | :? IOException as problem -> Error [ error "PRJ014" Infrastructure problem.Message ]
        | :? DecoderFallbackException as problem ->
            Error [ error "PRJ003" Manifest $"manifest is not valid UTF-8: {problem.Message}" ]
        | :? ArgumentException as problem ->
            Error [ error "PRJ011" Manifest $"invalid package path: {problem.Message}" ]
        | :? NotSupportedException as problem ->
            Error [ error "PRJ011" Manifest $"invalid package path: {problem.Message}" ]

    let loadWithPolicy cancellation limits manifestPath target profile toolchainIdentity =
        loadCore cancellation limits (fun _ _ _ -> ()) manifestPath target profile toolchainIdentity

    /// Retains admitted inputs even when a later load step fails.
    // Preserve path observations even if loading later fails. A successful byte read
    // upgrades its hash without erasing a prior directory observation or known hash.
    let loadWithInputsWithPolicy cancellation limits manifestPath target profile toolchainIdentity =
        let inputs = Collections.Generic.Dictionary<string, LoadInput>(pathComparer)

        let observe path directory bytes =
            let path = AbsolutePath.normalize path

            let previous =
                match inputs.TryGetValue path with
                | true, value -> Some value
                | _ -> None

            inputs[path] <-
                { Path = path
                  Directory = directory || (previous |> Option.exists _.Directory)
                  Hash =
                    (bytes |> Option.map ContentHash.ofBytes)
                    |> Option.orElse (previous |> Option.bind _.Hash) }

        let result =
            loadCore cancellation limits observe manifestPath target profile toolchainIdentity

        result,
        (inputs.Values
         |> Seq.sortWith (fun left right -> pathComparer.Compare(left.Path, right.Path))
         |> Seq.toList)

    let load manifestPath target profile toolchainIdentity =
        loadWithPolicy CancellationToken.None QueryLimits.defaults manifestPath target profile toolchainIdentity

    let nativeResources (snapshot: WorkspaceSnapshot) dependency kind =
        let dependencyId = snapshot.Manifest.Name + "/" + dependency

        snapshot.NativeResources
        |> List.filter (fun resource -> resource.Dependency = dependencyId && resource.Kind = kind)

    let verifyNativeResourcesWithPolicy cancellation limits (snapshot: WorkspaceSnapshot) =
        let native = nativePolicy cancellation limits (fun _ _ _ -> ())

        try
            cancellation.ThrowIfCancellationRequested()

            snapshot.NativeResources
            |> List.fold
                (fun state resource ->
                    state
                    |> Result.bind (fun () ->
                        nativeResourceIdentity native resource.Kind resource.Path
                        |> Result.bind (fun identity ->
                            if identity = resource.Identity then
                                Ok()
                            else
                                Error [ error "PRJ030" Input $"native resource identity changed: {resource.Path}" ])))
                (Ok())
            |> Result.map (fun () -> cancellation.ThrowIfCancellationRequested())
        with
        | :? OperationCanceledException when cancellation.IsCancellationRequested ->
            Error [ error "PRJ031" Cancelled "native resource verification cancelled" ]
        | LoadCapacityExceeded capacity ->
            Error [ error "PRJ019" (Capacity capacity) $"{capacity.Limit} exceeds {capacity.Maximum}: {capacity.Key}" ]
        | :? UnauthorizedAccessException as problem -> Error [ error "PRJ014" Infrastructure problem.Message ]
        | :? IOException as problem -> Error [ error "PRJ014" Infrastructure problem.Message ]

    let verifyNativeResources snapshot =
        verifyNativeResourcesWithPolicy CancellationToken.None QueryLimits.defaults snapshot

    // Lock serialization consumes an already loaded acyclic graph. Stable package and
    // dependency order, relative paths and content identities define the exact bytes
    // verified by verifyLock; native linker order remains semantically ordered.
    let lockBytes (root: WorkspaceSnapshot) =
        let rootDirectory = Path.GetDirectoryName root.ManifestPath

        let rec collect snapshot =
            snapshot :: (snapshot.Dependencies |> List.collect (snd >> collect))

        let packages =
            collect root
            |> List.distinctBy _.ManifestPath
            |> List.sortBy (fun snapshot -> snapshot.Manifest.Name, snapshot.Manifest.Version)

        use stream = new MemoryStream()
        use writer = new Utf8JsonWriter(stream, JsonWriterOptions(Indented = true))
        writer.WriteStartObject()
        writer.WriteString("schema", "buk.lock.v3")
        writer.WriteString("target", root.Target.Triple)
        writer.WriteString("profile", root.Profile)
        writer.WriteString("toolchain", root.ToolchainIdentity)
        writer.WriteString("root", root.Manifest.Name)
        writer.WriteStartArray("packages")

        for snapshot in packages do
            writer.WriteStartObject()
            writer.WriteString("name", snapshot.Manifest.Name)
            writer.WriteString("version", snapshot.Manifest.Version)

            writer.WriteString(
                "manifest",
                Path.GetRelativePath(rootDirectory, snapshot.ManifestPath).Replace('\\', '/')
            )

            writer.WriteString("manifestHash", ContentHash.value snapshot.Manifest.Hash)
            writer.WriteString("sourceHash", ContentHash.value (PackageSources.identity snapshot.Sources))
            writer.WriteStartArray("sources")

            for member' in PackageSources.members snapshot.Sources do
                writer.WriteStartObject()
                writer.WriteString("path", Path.GetRelativePath(rootDirectory, member'.Path).Replace('\\', '/'))
                writer.WriteString("hash", ContentHash.value (Text.hash member'.Source))
                writer.WriteEndObject()

            writer.WriteEndArray()
            writer.WriteString("identity", ContentHash.value snapshot.Identity)
            writer.WriteStartArray("dependencies")

            for alias, dependency in snapshot.Dependencies |> List.sortBy fst do
                writer.WriteStartObject()
                writer.WriteString("alias", alias)
                writer.WriteString("name", dependency.Manifest.Name)
                writer.WriteString("version", dependency.Manifest.Version)
                writer.WriteString("identity", ContentHash.value dependency.Identity)
                writer.WriteEndObject()

            writer.WriteEndArray()
            writer.WriteStartArray("nativeInputs")

            for input in snapshot.NativeInputs |> List.sortBy _.Id do
                writer.WriteStartObject()
                writer.WriteString("dependency", input.Dependency)
                writer.WriteString("id", input.Id)

                writer.WriteString(
                    "kind",
                    match input.Kind with
                    | ManifestSystemLibrary -> "system-library"
                    | ManifestStaticArchive -> "static-archive"
                    | ManifestImportLibrary -> "import-library"
                    | ManifestDynamicLibrary -> "dynamic-library"
                    | ManifestObjectFile -> "object"
                    | ManifestAppleFramework -> "apple-framework"
                )

                match input.Path, input.SdkName with
                | Some path, _ ->
                    writer.WriteString("path", Path.GetRelativePath(rootDirectory, path).Replace('\\', '/'))
                | _, Some name -> writer.WriteString("name", name)
                | _ -> ()

                writer.WriteString("identity", ContentHash.value input.Identity)
                writer.WriteEndObject()

            writer.WriteEndArray()
            writer.WriteStartArray("nativeResources")

            for resource in snapshot.NativeResources do
                writer.WriteStartObject()
                writer.WriteString("dependency", resource.Dependency)

                writer.WriteString(
                    "kind",
                    match resource.Kind with
                    | NativeHeader -> "header"
                    | NativeIncludeRoot -> "include-root"
                    | NativeTreaty -> "treaty"
                )

                writer.WriteString("path", Path.GetRelativePath(rootDirectory, resource.Path).Replace('\\', '/'))
                writer.WriteString("identity", ContentHash.value resource.Identity)
                writer.WriteEndObject()

            writer.WriteEndArray()
            writer.WriteStartArray("nativeOrder")

            for item in snapshot.NativeOrder do
                writer.WriteStartObject()

                match item with
                | ResolvedInput id ->
                    writer.WriteString("kind", "input")
                    writer.WriteString("id", id)
                | ResolvedGroup ids ->
                    writer.WriteString("kind", "group")
                    writer.WriteStartArray("ids")
                    ids |> List.iter writer.WriteStringValue
                    writer.WriteEndArray()
                | ResolvedWholeArchive id ->
                    writer.WriteString("kind", "whole-archive")
                    writer.WriteString("id", id)

                writer.WriteEndObject()

            writer.WriteEndArray()
            writer.WriteStartArray("runtime")

            for payload in snapshot.RuntimePayloads |> List.sortBy _.Id do
                writer.WriteStartObject()
                writer.WriteString("id", payload.Id)

                writer.WriteString("path", Path.GetRelativePath(rootDirectory, payload.SourcePath).Replace('\\', '/'))

                writer.WriteString("destination", payload.Destination)
                writer.WriteString("loader", payload.Loader)
                writer.WriteString("identity", ContentHash.value payload.Identity)
                writer.WriteEndObject()

            writer.WriteEndArray()
            writer.WriteEndObject()

        writer.WriteEndArray()
        writer.WriteEndObject()
        writer.Flush()

        Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n")
        |> Encoding.UTF8.GetBytes

    let lockPath (snapshot: WorkspaceSnapshot) =
        Path.Combine(Path.GetDirectoryName snapshot.ManifestPath, "buk.lock")

    // One pathname gate covers read and publication, across compiler processes. Windows
    // ReplaceFile performs multiple steps; readers must not observe its intermediate
    // pathname, and simultaneous first publishers must not race replacement. The gate
    // carries no authority and never substitutes for the exact byte comparison.
    let private withLockFile path action =
        let canonical = AbsolutePath.normalize path

        let canonical =
            if OperatingSystem.IsWindows() then
                canonical.ToUpperInvariant()
            else
                canonical

        let identity =
            ContentHash.ofString (Environment.UserName + "\n" + canonical)
            |> ContentHash.value

        use gate = new Mutex(false, "buk-package-lock-" + identity)

        let acquired =
            try
                gate.WaitOne(TimeSpan.FromSeconds 30.0)
            with :? AbandonedMutexException ->
                true

        if not acquired then
            raise (IOException "timed out waiting for package lock publication")

        try
            action ()
        finally
            gate.ReleaseMutex()

    let private readLockImage path =
        use input =
            new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read ||| FileShare.Delete)

        use image = new MemoryStream()
        input.CopyTo image
        image.ToArray()

    // Flush a same-directory temporary before replacement, and clean it on failure.
    // An equal image is already the requested product: concurrent builders do not rewrite it.
    let writeLock snapshot =
        let path = lockPath snapshot
        let bytes = lockBytes snapshot

        withLockFile path (fun () ->
            if File.Exists path && readLockImage path = bytes then
                path
            else
                let temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp"

                try
                    do
                        use stream =
                            new FileStream(
                                temporary,
                                FileMode.CreateNew,
                                FileAccess.Write,
                                FileShare.None,
                                4096,
                                FileOptions.WriteThrough
                            )

                        stream.Write(bytes)
                        stream.Flush(true)

                    if File.Exists path then
                        // Unlike Move(overwrite=true), Replace accepts delete-sharing old-image
                        // handles. All owner readers/writers also hold the pathname gate above.
                        File.Replace(temporary, path, null)
                    else
                        File.Move(temporary, path)

                    path
                finally
                    if File.Exists temporary then
                        File.Delete temporary)

    let verifyLock snapshot =
        let path = lockPath snapshot
        let expected = lockBytes snapshot

        withLockFile path (fun () ->
            if not (File.Exists path) then
                Error [ error "PRJ023" Input $"lock file does not exist: {path}" ]
            elif readLockImage path <> expected then
                Error [ error "PRJ024" Input "buk.lock does not match the resolved package graph" ]
            else
                Ok path)
