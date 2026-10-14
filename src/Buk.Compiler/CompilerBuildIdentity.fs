// What this file is:
// CompilerBuildIdentity, the authority and physical compiler image identity owner.
// What it does:
// Names IL module/dependency identities for grants and verified loaded-image backing for physical caches.
// Why and how:
// R2R preserves authority semantics but has different physical images. Each consumer binds its
// required observations; missing or unqualified images disable equality with a process-unique identity.
// Native consumers borrow one caller scope through emission and publication; incomplete
// native import/binding observations refuse physical caching while fresh calls remain ordinary.
namespace Buk.Compiler

open System
open System.Runtime.InteropServices
open System.Threading
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax

/// One request's live native observation and the existing held file lease. Its
/// observation, refusal latch and closure are linearizable: a check never returns
/// Ok after a peer latched a refusal or after Close, and a closed scope refuses
/// without touching the lease its owner is about to dispose.
type internal NativeImageScope =
    { Lease: ToolchainFileLease.Scope
      Identity: Result<ContentHash, string>
      CheckCurrent: unit -> Result<unit, string>
      Close: unit -> unit }

module internal CompilerBuildIdentity =
    let private compilerAssemblies =
        [ typeof<ContentHash>
          typeof<SourceText>
          typeof<WorkspaceSnapshot>
          typeof<QueryExecutor>
          typeof<VerifiedCodegenReady>
          typeof<CodegenUnit>
          typeof<BackendArtifact>
          typeof<CompilerFailure> ]
        |> List.map _.Assembly

    let private dependencyManifests () =
        try
            // An embedding host may have its own .deps.json (xUnit, an editor, etc.).
            // That host is not the compiler build: bind the manifest beside the loaded
            // bukc assembly so a service-created grant also works in the same CLI build.
            let assembly = typeof<CompilerFailure>.Assembly.Location
            let path = IO.Path.ChangeExtension(assembly, "deps.json")

            if String.IsNullOrWhiteSpace assembly || not (IO.File.Exists path) then
                "unavailable:" + Guid.NewGuid().ToString("N")
            else
                ContentHash.ofBytes (IO.File.ReadAllBytes path) |> ContentHash.value
        with
        | :? IO.IOException
        | :? UnauthorizedAccessException -> "unavailable:" + Guid.NewGuid().ToString("N")

    let value =
        lazy
            ((compilerAssemblies
              |> List.map (fun assembly ->
                  assembly.GetName().Name
                  + "="
                  + assembly.ManifestModule.ModuleVersionId.ToString("N")))
             @ [ "deps=" + dependencyManifests () ]
             |> String.concat ",")

    // R2R preserves IL module identities and authority semantics. Physical caches must
    // additionally distinguish the emitted assembly images, including the resolved
    // FSharp runtime. Compare actual mapped backing through the existing file-lease owner:
    // a renamed DLL's original filename may now name an identical but different file.
    // Unreadable/unqualified mappings disable equality instead of using an IL-only stamp.
    let physicalImageFor (assemblies: Reflection.Assembly list) =
        if
            assemblies
            |> List.exists (fun assembly -> String.IsNullOrWhiteSpace assembly.Location)
        then
            "unavailable:" + Guid.NewGuid().ToString("N")
        else
            try
                use scope = ToolchainFileLease.hold ()

                assemblies
                |> List.distinctBy _.FullName
                |> List.map (fun assembly ->
                    scope.LoadedIdentity(assembly.Location, Marshal.GetHINSTANCE assembly.ManifestModule)
                    |> Result.map (fun hash -> assembly.GetName().Name + "=" + ContentHash.value hash))
                |> List.fold
                    (fun result image ->
                        result
                        |> Result.bind (fun images -> image |> Result.map (fun image -> image :: images)))
                    (Ok [])
                |> function
                    | Ok images ->
                        scope.Retain(assemblies |> Seq.map _.Location)
                        List.rev images |> String.concat ","
                    | Error _ -> "unavailable:" + Guid.NewGuid().ToString("N")
            with
            | :? IO.IOException
            | :? UnauthorizedAccessException -> "unavailable:" + Guid.NewGuid().ToString("N")

    /// Re-observes the loaded image paths for test-evidence drift checks. Production caches
    /// keep their process-immutable lazy identity; this observation grants no cache equality.
    let currentPhysicalImage () =
        physicalImageFor (compilerAssemblies @ [ typeof<int list>.Assembly ])

    let physicalImage = lazy (currentPhysicalImage ())

    let private cohortName =
        function
        | NativeImageCohort.Managed -> "managed"
        | NativeImageCohort.NativeDependency -> "native"
        | NativeImageCohort.WindowsSystem -> "windows-system"

    // The current observation (its files and import bindings unchanged) and every compiler
    // and native file's loaded-backing identity, in file order.
    let private loadedImages
        (scope: ToolchainFileLease.Scope)
        (observation: NativeImageObservation)
        : Result<(NativeImageFile * ContentHash) list, string> =
        if physicalImage.Value.StartsWith("unavailable:", StringComparison.Ordinal) then
            Error "compiler loaded image backing is unqualified"
        else
            try
                observation.IsCurrent()
                |> Result.bind (fun () ->
                    let compiler: NativeImageFile list =
                        compilerAssemblies @ [ typeof<int list>.Assembly ]
                        |> List.map (fun assembly ->
                            { Path = assembly.Location
                              Address = Marshal.GetHINSTANCE assembly.ManifestModule
                              Cohort = NativeImageCohort.Managed })

                    let files = compiler @ observation.Files

                    files
                    |> List.fold
                        (fun state file ->
                            state
                            |> Result.bind (fun images ->
                                scope.LoadedIdentity(file.Path, file.Address)
                                |> Result.map (fun identity -> (file, identity) :: images)))
                        (Ok [])
                    |> Result.map (fun images ->
                        scope.Retain(files |> Seq.map _.Path)
                        List.rev images))
            with
            | :? IO.IOException as problem -> Error problem.Message
            | :? UnauthorizedAccessException as problem -> Error problem.Message
            | :? DllNotFoundException as problem -> Error problem.Message
            | :? EntryPointNotFoundException as problem -> Error problem.Message

    // The physical identity of a loaded-image observation: every file identity, binding and
    // delay-module row, bound to the OS architecture and version.
    let private identityOf (observation: NativeImageObservation) (images: (NativeImageFile * ContentHash) list) =
        let identities =
            Collections.Generic.Dictionary<string, ContentHash>(StringComparer.OrdinalIgnoreCase)

        for file, identity in images do
            identities[file.Path] <- identity

        let files = images |> List.map fst

        let bindings =
            observation.Bindings
            |> List.map (fun row ->
                let kind =
                    match row.Kind with
                    | NativeImportKind.Ordinary -> "ordinary"
                    | NativeImportKind.Delay -> "delay"

                String.concat
                    ":"
                    [ kind
                      ContentHash.value identities[row.SourcePath]
                      row.IatRva.ToString(Globalization.CultureInfo.InvariantCulture)
                      ContentHash.value identities[row.ProviderPath]
                      row.TargetRva.ToString(Globalization.CultureInfo.InvariantCulture) ])

        let modules =
            observation.ModuleBindings
            |> List.map (fun row ->
                let file = files |> List.find (fun file -> file.Path = row.ModulePath)

                String.concat
                    ":"
                    [ "delay-module"
                      ContentHash.value identities[row.SourcePath]
                      row.SlotRva.ToString(Globalization.CultureInfo.InvariantCulture)
                      ContentHash.value identities[row.ModulePath]
                      cohortName file.Cohort ])

        "buk.native-image.fixed-resolver.bindings.v2\n"
        + RuntimeInformation.OSArchitecture.ToString()
        + "\n"
        + Environment.OSVersion.Version.ToString()
        + "\n"
        + (((images
             |> List.map (fun (file, identity) -> cohortName file.Cohort + "=" + ContentHash.value identity))
            @ bindings
            @ modules)
           |> List.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right))
           |> String.concat "\n")
        |> ContentHash.ofString

    /// The caller owns this one scope through native admission and publication. Static
    /// compiler stamps are still process-private on refusal; this never upgrades them.
    let nativeImageFor
        (scope: ToolchainFileLease.Scope)
        (observation: NativeImageObservation)
        : Result<ContentHash, string> =
        loadedImages scope observation |> Result.map (identityOf observation)

    // The one before-check observer (S5-R80): inert fault-injection instrumentation
    // for isolated test children. Default None constructs no event and allocates
    // nothing. A callback receives only a constant call-site label and the live
    // scope, returns unit, and cannot mint, replace, bypass or return authority;
    // labels never enter keys, receipts or policy, and nothing is retained in a
    // product or table. Only isolated test children install one, saving and
    // restoring the previous value in a finally on their own execution context.
    let private beforeCheck = AsyncLocal<(string -> NativeImageScope -> unit) option>()

    let internal getBeforeCheckObserver () = beforeCheck.Value

    let internal setBeforeCheckObserver (observer: (string -> NativeImageScope -> unit) option) =
        beforeCheck.Value <- observer

    /// Nested native consumers borrow the same caller-owned status and lease.
    /// Only its outer physical consumer acquires/disposes files; workers read the
    /// frozen status while that caller joins them and completes publication. The
    /// site label names the actual gate for the before-check observer only.
    let nativeCurrent (site: string) (current: NativeImageScope option ref) =
        match current.Value with
        | None -> Error "native image scope is not held"
        | Some scope ->
            match beforeCheck.Value with
            | Some observe -> observe site scope
            | None -> ()

            match scope.CheckCurrent() with
            | Ok() -> scope.Identity
            | Error reason -> Error reason

    let withNativeImages (current: NativeImageScope option ref) action =
        match current.Value with
        | Some _ -> action (nativeCurrent "entry" current)
        | None ->
            use lease = ToolchainFileLease.hold ()

            let enter identity check =
                // One scope-owned gate serializes the actual observation, the
                // sticky refusal latch and closure, so check/latch/lifetime are
                // linearizable for concurrent callers. The gate is held across
                // check() itself: a check that observed healthy images can no
                // longer return Ok after a peer latched a refusal, and Close
                // waits for an in-flight check before the lease is disposed.
                // check() reaches only the observation and the lease's own gate,
                // never back into this one, so the lock order cannot invert.
                let gate = obj ()
                let mutable refused = identity |> Result.map ignore
                let mutable closed = false
                // Physical authority is exactly the observed identity: the
                // R79 complete hostile/consumer candidate qualifies it.
                let authority = identity

                let checkCurrent () =
                    lock gate (fun () ->
                        if closed then
                            Error "native image scope is closed"
                        else
                            match refused with
                            | Error _ -> refused
                            | Ok() ->
                                match check () with
                                | Ok() -> Ok()
                                | Error reason ->
                                    refused <- Error reason
                                    refused)

                let scope =
                    { Lease = lease
                      Identity = authority
                      CheckCurrent = checkCurrent
                      Close = fun () -> lock gate (fun () -> closed <- true) }

                current.Value <- Some scope

                try
                    action (nativeCurrent "entry" current)
                finally
                    scope.Close()
                    current.Value <- None

            match
                Backend.withNativeImageObservation (fun observation ->
                    let initial = loadedImages lease observation

                    // A check re-observes every file's loaded backing and compares it with the
                    // entry observation directly: the identity is a function of these rows and
                    // of the observation's bindings, which IsCurrent compares, so equal rows are
                    // an equal identity without rebuilding and hashing it (INT-5).
                    enter (initial |> Result.map (identityOf observation)) (fun () ->
                        loadedImages lease observation
                        |> Result.bind (fun actual ->
                            if initial = Ok actual then
                                Ok()
                            else
                                Error "native loaded backing identity changed")))
            with
            | Ok result -> result
            | Error reason -> enter (Error reason) (fun () -> Error reason)

    // Compilation products also depend on the embedding host's resolved packages.
    // Retain the memo's existing complete host-manifest guard without making authority
    // depend on unrelated editor/test-host packages. Both observations live in this owner.
    // The .NET host joins APP_CONTEXT_DEPS_FILES with ';' on every platform (hostpolicy
    // writes it so and Microsoft.Extensions.DependencyModel splits it so); it is not a PATH
    // list, so Path.PathSeparator (':' on Unix) would read the whole value as one missing
    // file and make every Linux process unique (PERF-VERIFY-001 R48).
    let depsFiles (value: obj) =
        match value with
        | :? string as paths -> paths.Split(';', StringSplitOptions.RemoveEmptyEntries) |> Array.sort
        | _ -> [||]

    // Readable manifests yield their content identity; a list that cannot be observed
    // (absent, or a file unreadable) fails closed to a process-unique identity.
    let hostDependenciesOf (files: string array) =
        try
            if files.Length = 0 then
                "unavailable:" + Guid.NewGuid().ToString("N")
            else
                files
                |> Array.map (fun path -> ContentHash.ofBytes (IO.File.ReadAllBytes path) |> ContentHash.value)
                |> String.concat ";"
        with
        | :? IO.IOException
        | :? UnauthorizedAccessException -> "unavailable:" + Guid.NewGuid().ToString("N")

    let hostDependencies =
        lazy (hostDependenciesOf (depsFiles (AppContext.GetData "APP_CONTEXT_DEPS_FILES")))
