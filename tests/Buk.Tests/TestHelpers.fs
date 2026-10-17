// What this file is:
// Shared test attributes, package fixtures and host-process helpers for Buk.Tests.
// What it does:
// Owns hostile/primitive evidence attributes, slice traits, immutable Std snapshot
// cache and unique worktree-local artifact roots used by domain suites.
// Why and how:
// Tests share admission helpers without sharing writable directories; Std sources
// are read once because they are immutable repository files, then copied into a
// fresh package tree per test so parallel runs cannot overwrite each other.
// Artifact roots live under .buk/test-artifacts; the first root of a process prunes
// roots older than the retention window, and withArtifactRoot deletes a root whose
// lifetime ends with its body, so repeated runs do not accumulate native outputs.
// Every spawned compiler inherits a private store of the test run (ruling R36).
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.Text
open System.Text.RegularExpressions
open Buk.Base
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax

[<AttributeUsage(AttributeTargets.Method, AllowMultiple = true)>]
type HostileTestIdAttribute(id: string) =
    inherit Attribute()
    member _.Id = id

[<AttributeUsage(AttributeTargets.Method, AllowMultiple = true)>]
type PrimitiveEvidenceAttribute(familyId: string, dimension: string, testId: string, identity: string) =
    inherit Attribute()
    member _.FamilyId = familyId
    member _.Dimension = dimension
    member _.TestId = testId
    member _.Identity = identity

/// Per-identity evidence: a theory whose MemberData rows (a static `Identities` property of the
/// declaring type) are primitive stable keys, each row one identity of the dimension.
[<AttributeUsage(AttributeTargets.Method, AllowMultiple = true)>]
type PrimitiveIdentityEvidenceAttribute(dimension: string, testId: string) =
    inherit Attribute()
    member _.Dimension = dimension
    member _.TestId = testId

[<AttributeUsage(AttributeTargets.Method, AllowMultiple = true)>]
type PrimitiveFamilyEvidenceAttribute(familyId: string, dimension: string, testId: string) =
    inherit Attribute()
    member _.FamilyId = familyId
    member _.Dimension = dimension
    member _.TestId = testId

/// MIR phase transitions whose error is the verifier's text, for tests that assert on that text.
/// Tests of rejection classification call Pipeline directly and match MirRejection.
// A theory whose scenario exists only on Windows (it hooks a Win32 import). Elsewhere it is
// reported as skipped, never as a vacuous pass.
type WindowsOnlyTheoryAttribute() as this =
    inherit Xunit.TheoryAttribute()

    do
        if not (OperatingSystem.IsWindows()) then
            this.Skip <- "Windows-only scenario: it interposes the Win32 WriteFile import"

module internal MirText =
    let instantiate body =
        Pipeline.instantiate body |> Result.mapError MirRejection.message

    let specialize body =
        Pipeline.specialize body |> Result.mapError MirRejection.message

    let primitive body =
        Pipeline.primitive body |> Result.mapError MirRejection.message

    let codegenReady body =
        Pipeline.codegenReady body |> Result.mapError MirRejection.message

/// The relation solve of a test input that its budget admits: a refusal is the test's failure,
/// raised with the refusal's BND001 text (a budget test matches `Relations.solve`'s Error).
module internal RelationSolve =
    let admitted input =
        match Relations.solve input with
        | Ok solution -> solution
        | Error refusal -> invalidOp (RelationCapacity.message refusal)

    /// One function with `count` span borrows of one array: its relation input's points times
    /// loans crosses the retained-fact admission limit once `count` is large enough (T2.6).
    /// The statement count the route tests use for overBudgetProgram.
    let overBudgetStatements = 1100

    let overBudgetProgram count =
        let statements =
            [ for index in 0 .. count - 1 -> $"    let s{index} = a.AsSpan();\n" ]
            |> String.concat ""

        $"module Main; export func Main(): i32 {{ let a: [i32; 4] = [1; 4];\n{statements}    return 42; }}"

    /// The span count the route tests use for liveSpansProgram.
    let workBudgetSpans = 150

    /// One function with `count` span borrows of one array, all read in reverse order at its
    /// end: every pair of loans coexists, so the solve crosses the relation-work budget during
    /// the solve (not at admission) once `count` is large enough (T2.6, review F1).
    let liveSpansProgram count =
        let borrows =
            [ for index in 0 .. count - 1 -> $"    let s{index} = a.AsSpan();\n" ]
            |> String.concat ""

        let reads =
            [ for index in count - 1 .. -1 .. 0 -> $"    t = t + Head(s{index});\n" ]
            |> String.concat ""

        $"module Main;\nfunc Head(values: Span[i32]): i32 {{ return values[0]; }}\nexport func Main(): i32 {{\n    let a: [i32; 4] = [1; 4];\n{borrows}    var t: i32 = 0;\n{reads}    return t - {count} + 42;\n}}\n"

module internal Helpers =
    /// The diagnostics of a compiler failure in the shape DIAG-003 item 3 fixes (BP-R100): a
    /// diagnostic that names a file arrives in PackageDiagnostics with its package's sources, and
    /// UserDiagnostics are file-less. The old shape (a located diagnostic in UserDiagnostics,
    /// re-read from the manifest) matches nothing. Test match sites go through this helper.
    let userDiagnostics failure =
        match failure with
        | Buk.Compiler.PackageDiagnostics(sources, diagnostics) -> Some(sources, diagnostics)
        | Buk.Compiler.UserDiagnostics diagnostics when
            diagnostics
            |> List.forall (fun (diagnostic: Buk.Semantics.Diagnostic) -> diagnostic.FileId.IsNone)
            ->
            Some([], diagnostics)
        | _ -> None

    /// A failure's sources and diagnostics, in the shape `userDiagnostics` accepts.
    let (|DiagnosedIn|_|) failure = userDiagnostics failure

    /// A failure's diagnostics, in the shape `userDiagnostics` accepts.
    let (|Diagnosed|_|) failure =
        userDiagnostics failure |> Option.map snd

    let get =
        function
        | Ok value -> value
        | Error problem -> failwithf "expected success, got %A" problem

    /// `Pipeline.tryAdmitUnchecked` always ends in MIR064, even for a body the unchecked
    /// verifier accepts, so `Result.isError` on it proves nothing. A forged body is refused
    /// only when the verifier rejects it before that terminal authority refusal.
    let rejectedBeforeAuthority (result: Result<unit, string>) =
        match result with
        | Error problem -> not (problem.StartsWith "MIR064")
        | Ok() -> false

    /// A rejection with exactly this known text (a known code where the generic
    /// `rejectedBeforeAuthority` would be too weak or too strong).
    let refusedWith (expected: string) (result: Result<unit, string>) =
        match result with
        | Error problem -> problem.StartsWith expected
        | Ok() -> false

    /// One request's compilation work (the request's verification policy must be valid).
    let compilationWorkMeasured request limits measure =
        Buk.Compiler.CompilationHost.compilationWorkMeasured request limits measure
        |> get

    let compilationWork request limits =
        Buk.Compiler.CompilationHost.compilationWork request limits |> get

    /// Starts gate-test work on its own thread. A test whose tasks must run at the same time to
    /// pass its gates (a barrier, a countdown or a bounded wait for another task) never depends on
    /// thread-pool injection, which a saturated test process can delay past any timeout.
    let dedicated (work: unit -> 'T) : System.Threading.Tasks.Task<'T> =
        System.Threading.Tasks.Task.Factory.StartNew(
            Func<'T> work,
            System.Threading.CancellationToken.None,
            System.Threading.Tasks.TaskCreationOptions.LongRunning,
            System.Threading.Tasks.TaskScheduler.Default
        )

    /// `dedicated` for work without a result.
    let dedicatedAction (work: unit -> unit) : System.Threading.Tasks.Task =
        System.Threading.Tasks.Task.Factory.StartNew(
            Action work,
            System.Threading.CancellationToken.None,
            System.Threading.Tasks.TaskCreationOptions.LongRunning,
            System.Threading.Tasks.TaskScheduler.Default
        )

    /// The bounded join after a gated scenario: it waits at most `timeout` for `tasks`, then
    /// rethrows the scenario's own failure first, and fails rather than hangs when a task
    /// outlives the bound. Task faults are left for the caller to observe.
    let joinGated (timeout: TimeSpan) (primary: Runtime.ExceptionServices.ExceptionDispatchInfo option) tasks =
        let finished =
            try
                System.Threading.Tasks.Task.WaitAll((Array.ofSeq tasks: System.Threading.Tasks.Task array), timeout)
            with :? AggregateException ->
                true

        primary |> Option.iter _.Throw()

        if not finished then
            failwithf "gated tasks did not finish within %O after their scenario" timeout

    /// Runs a gated scenario: `cleanup completed` opens every gate, then the tasks are joined
    /// with `joinGated`, so the scenario's first failure is the one reported.
    let runGated (timeout: TimeSpan) (tasks: unit -> System.Threading.Tasks.Task seq) cleanup scenario =
        let mutable primary = None
        let mutable completed = false

        try
            try
                scenario ()
                completed <- true
            with error ->
                primary <- Some(Runtime.ExceptionServices.ExceptionDispatchInfo.Capture error)
        finally
            cleanup completed
            joinGated timeout primary (tasks ())

    /// The admitted MIR contracts a projection of this verified HIR publishes (P8): the one
    /// route every test that projects a module directly takes.
    let contracts builtins verified =
        Pipeline.contracts (Pipeline.lower builtins verified)

    /// The admitted relation contract of the body or template named `name`: MIR produces
    /// it (decision BA6); HIR holds only stated relations.
    let admittedRelations builtins (verified: VerifiedHir) name =
        let hir = Hir.value verified

        let functionId =
            (hir.Bodies |> List.map (fun body -> body.Name, body.FunctionId))
            @ (hir.FunctionTemplates
               |> List.map (fun template -> template.Body.Name, template.Body.FunctionId))
            |> List.find (fst >> (=) name)
            |> snd

        (contracts builtins verified).Functions[functionId].Relations

    let syncAuthorityPackages =
        [ "Buk.Std.Kernel"
          "Buk.Std.Sync"
          "Buk.Std.Sys.Sync.Mutex"
          "Buk.Std.Sys.Sync.RwLock"
          "Buk.Std.Sys.Threading" ]

    let runtimeAuthorityPackages =
        [ yield! syncAuthorityPackages
          "Buk.Std.Runtime"
          "Buk.Std.Sys.Scheduling"
          "Buk.Std.Sys.Time" ]

    let platformAuthorityPackages =
        [ "Buk.Std.Platform"
          "Buk.Std.Kernel"
          "Buk.Std.Sys.Arguments"
          "Buk.Std.Sys.Console"
          "Buk.Std.Sys.Environment"
          "Buk.Std.Sys.Files"
          "Buk.Std.Sys.Process"
          "Buk.Std.Sys.Time" ]

    let threadAuthorityPackages = "Buk.Std.Thread" :: runtimeAuthorityPackages

    let source (text: string) =
        Text.admit (SourceFileId.create 1) (Encoding.UTF8.GetBytes text) |> get

    let parse text = text |> source |> Parser.parse

    let semanticContext () = SemanticContext.create ()

    let canonicalStdAuthority package =
        [ yield! AuthenticatedTypeIdentity.all |> List.map AuthenticatedTypeIdentity.stableKey
          yield!
              AuthenticatedProtocolIdentity.all
              |> List.map AuthenticatedProtocolIdentity.stableKey
          yield!
              BuiltinProtocolIdentity.all
              |> List.map (fst >> BuiltinProtocolIdentity.stableKey) ]
        |> Set.ofList
        |> fun semantics -> Ffi.grantCanonicalStd true package semantics "test canonical authority"

    let i32 context = (SemanticContext.builtins context).I32
    let builtins context = SemanticContext.builtins context

    let bind text =
        let context = semanticContext ()

        parse text
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable (builtins context))

    let bindKernelFixture context (text: string) =
        text.Replace("module Main;", "module Std.Kernel;")
        |> parse
        |> Binding.bindPackageModule "Buk.Std.Kernel" None None (canonicalStdAuthority "Buk.Std.Kernel") context
        |> Result.bind (EntryPoint.validateExecutable (builtins context))

    let canonical = "module Main;\n\nexport func Main(): i32\n{\n    return 42;\n}\n"

    /// The production HIR route for a test program (A36): Buk.Compiler's ConsumerBinding.lowerHir,
    /// which completes the lowered HIR (each function application gets its own closure environment
    /// and the imported templates it uses), over an empty prepared import set, since a test
    /// program has no dependencies. MIR-level tests that compile SOURCE use this or the helper
    /// pipelines below, so they verify the program a build verifies; tests that forge HIR may use
    /// a bare `Hir.lower` and say so (ruling FR1 D4).
    let lowerHir (program: ExecutableProgram) =
        let contracts: ImportedContractSet =
            { Contracts = []
              TypeApplications = []
              FixedArrays = []
              Conformances = []
              Relations = []
              Generics = []
              GenericAuthorities = []
              CanonicalDisjointFunctionKeys = Set.empty
              Names = ImportedNameSelection.empty }

        let prepared =
            ImportedDeclarations.prepare (ImportedTypeCatalog.prepare [] contracts Set.empty) contracts []
            |> get
            |> ImportedGenericHir.prepare

        Buk.Compiler.ConsumerBinding.lowerHir prepared program |> get

    /// The verification policy of this test process's in-process compilations: its request
    /// environment's BUK_VERIFY (Production when absent, shadow-assert under `validate`; ruling
    /// R26). MIR verifier and hostile tests use the policy-less Pipeline forms, which are Paranoid.
    let verification =
        lazy
            (Buk.Compiler.BuildRequest.ofProcess ()
             |> Buk.Compiler.BuildRequest.verification
             |> Result.defaultWith (fun problem -> invalidOp problem))

    // A rejection a Shadow transition recorded fails the helper as a rejection would.
    let private unshadowed rejections body =
        match rejections body with
        | [] -> Ok body
        | (_, rejection) :: _ -> Error rejection

    /// Admits verified HIR through every MIR phase under the test process's policy.
    let admittedMir builtins verified =
        let policy = verification.Value

        verified
        |> Pipeline.lower builtins
        |> Pipeline.instantiateWithWork policy (MirWork.unmetered ignore ignore)
        |> Result.bind (unshadowed Pipeline.shadowRejections)
        |> Result.bind (Pipeline.specializeWithWork policy (MirWork.unmetered ignore ignore))
        |> Result.bind (unshadowed Pipeline.shadowRejections)
        |> Result.bind (Pipeline.primitiveWithWork policy (MirWork.unmetered ignore ignore))
        |> Result.bind (unshadowed Pipeline.shadowRejections)
        |> Result.bind (Pipeline.codegenReadyWithWork policy (MirWork.unmetered ignore ignore))
        |> Result.bind (unshadowed Pipeline.verifiedShadowRejections)
        |> get

    let verifiedHir value =
        let context = semanticContext ()

        parse $"module Main; export func Main(): i32 {{ return {value}; }}"
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable (builtins context))
        |> get
        |> lowerHir
        |> Hir.verify (builtins context)
        |> get

    let codegenReady value =
        let context = semanticContext ()

        verifiedHir value |> admittedMir (builtins context)

    let codegenReadySource text =
        let context = semanticContext ()

        parse text
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable (builtins context))
        |> get
        |> lowerHir
        |> Hir.verify (builtins context)
        |> get
        |> admittedMir (builtins context)

    let codegenReadyPackageSource packageName text =
        let context = semanticContext ()

        parse text
        |> Binding.bindPackageModule packageName None None None context
        |> Result.bind (EntryPoint.validateExecutable (builtins context))
        |> get
        |> lowerHir
        |> Hir.verify (builtins context)
        |> get
        |> admittedMir (builtins context)

    let codegenReadyKernelFixture text =
        let context = semanticContext ()

        bindKernelFixture context text
        |> get
        |> lowerHir
        |> Hir.verify (builtins context)
        |> get
        |> admittedMir (builtins context)

    let target = Target.admittedHost () |> get

    let rec repositoryRoot directory =
        if File.Exists(Path.Combine(directory, "Buk.sln")) then
            directory
        else
            let parent = Directory.GetParent directory

            if isNull parent then
                failwith "repository root not found"
            else
                repositoryRoot parent.FullName

    // Best-effort recursive deletion for test-owned trees. A reparse point (symlink or
    // junction) is removed as a link and never entered, so deletion cannot escape the
    // tree. Locked or vanished entries are left for a later prune: artifact cleanup must
    // never turn a passed test or an unrelated test's root creation into a failure.
    // withArtifactRoot and the S3 borrow-matrix sample's shared root clean up through it.
    let rec tryDeleteTree (directory: DirectoryInfo) =
        let entries =
            try
                directory.GetFileSystemInfos()
            with
            | :? IOException
            | :? UnauthorizedAccessException -> [||]

        for entry in entries do
            try
                if entry.Attributes.HasFlag FileAttributes.ReparsePoint then
                    entry.Delete()
                else
                    match entry with
                    | :? DirectoryInfo as child -> tryDeleteTree child
                    | file ->
                        file.Attributes <- FileAttributes.Normal
                        file.Delete()
            with
            | :? IOException
            | :? UnauthorizedAccessException -> ()

        try
            directory.Delete()
        with
        | :? IOException
        | :? UnauthorizedAccessException -> ()

    let private artifactParent () =
        Path.Combine(repositoryRoot AppContext.BaseDirectory, ".buk", "test-artifacts")

    /// Reads a BUK_TEST_ARTIFACT_RETENTION_HOURS value: unset or empty means 24 hours and
    /// 0 disables pruning. A negative or malformed value also disables it, because a
    /// mistyped setting must not widen what the test process deletes.
    let parseRetentionHours (setting: string) =
        match setting with
        | null
        | "" -> Some 24
        | text ->
            match
                Int32.TryParse(text.Trim(), Globalization.NumberStyles.None, Globalization.CultureInfo.InvariantCulture)
            with
            | true, hours when hours > 0 -> Some hours
            | _ -> None

    /// Deletes the direct children of parent whose LastWriteTimeUtc is more than hours
    /// before now. A child that is itself a reparse point is skipped rather than unlinked,
    /// and nested links are removed without being entered. Failures are ignored.
    let pruneArtifactsOlderThan (parent: string) (hours: int) (now: DateTime) =
        let parent = DirectoryInfo parent

        let children =
            try
                if parent.Exists then parent.GetDirectories() else [||]
            with
            | :? IOException
            | :? UnauthorizedAccessException -> [||]

        for child in children do
            try
                // Comparing elapsed hours avoids DateTime arithmetic overflow for very
                // large retention settings.
                if
                    not (child.Attributes.HasFlag FileAttributes.ReparsePoint)
                    && (now - child.LastWriteTimeUtc).TotalHours > float hours
                then
                    tryDeleteTree child
            with
            | :? IOException
            | :? UnauthorizedAccessException -> ()

    // Runs at most once per test process, before the first root of that process exists,
    // so it never removes a root this process created; a concurrent process's root is at
    // risk only once its directory is older than the retention window. F# `lazy` is
    // thread-safe (ExecutionAndPublication), so parallel collections wait for one prune.
    let private pruneStaleArtifacts =
        lazy
            match parseRetentionHours (Environment.GetEnvironmentVariable "BUK_TEST_ARTIFACT_RETENTION_HOURS") with
            | None -> ()
            | Some hours -> pruneArtifactsOlderThan (artifactParent ()) hours DateTime.UtcNow

    let testArtifactRoot (name: string) =
        pruneStaleArtifacts.Force()

        let root =
            Path.Combine(artifactParent (), name + "-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        root

    let private shadowLabelLock = obj ()

    /// Under a Shadow run (BUK_VERIFY_SHADOW_DIR set by `buk.ps1 test -VerifyShadow`), records
    /// that build root `root` holds test case `case`: the compiler names a record's case by its
    /// build root, and the harness joins the two (ruling R26).
    let labelShadowCase (root: string) (case: string) =
        match Environment.GetEnvironmentVariable "BUK_VERIFY_SHADOW_DIR" with
        | directory when String.IsNullOrWhiteSpace directory -> ()
        | directory ->
            let label = System.Text.Json.Nodes.JsonObject()
            label["root"] <- System.Text.Json.Nodes.JsonValue.Create(Path.GetFullPath root)
            label["case"] <- System.Text.Json.Nodes.JsonValue.Create case

            lock shadowLabelLock (fun () ->
                Directory.CreateDirectory directory |> ignore

                File.AppendAllLines(
                    Path.Combine(directory, $"cases-{Environment.ProcessId}.jsonl"),
                    [ label.ToJsonString() ]
                ))

    /// Runs body with a fresh artifact root and deletes that root when body returns.
    /// An exception leaves the root in place for diagnosis, as does BUK_KEEP_TEST_ARTIFACTS=1.
    /// Use it only when nothing inspects the root's paths after body returns.
    let withArtifactRoot (name: string) (body: string -> 'T) =
        let root = testArtifactRoot name
        let result = body root

        if Environment.GetEnvironmentVariable "BUK_KEEP_TEST_ARTIFACTS" <> "1" then
            tryDeleteTree (DirectoryInfo root)

        result

    // Ruling R36: every compiler a test spawns runs with a private persistent store and key
    // directory, so tests never publish into or evict from the user's store. Before the first
    // compiler path is handed out, the test process sets BUK_CACHE_DIR and BUK_CACHE_KEY_DIR to
    // one fresh artifact root of this run, which every child inherits unless the test names its
    // own; the root is removed when the process exits (kept with BUK_KEEP_TEST_ARTIFACTS=1).
    // In-process builds are unaffected: their requests (BuildRequest.ofProcess) use no store.
    let private privateCompilerStore =
        lazy
            let root = testArtifactRoot "compiler-store"
            Environment.SetEnvironmentVariable("BUK_CACHE_DIR", Path.Combine(root, "cache"))
            Environment.SetEnvironmentVariable("BUK_CACHE_KEY_DIR", Path.Combine(root, "keys"))

            AppDomain.CurrentDomain.ProcessExit.Add(fun _ ->
                if Environment.GetEnvironmentVariable "BUK_KEEP_TEST_ARTIFACTS" <> "1" then
                    tryDeleteTree (DirectoryInfo root))

    /// The harness selects an exact ReadyToRun image for CLI subprocesses. Direct
    /// in-process test hosts retain their own IL build and can select its apphost.
    let compilerPath () =
        privateCompilerStore.Force()

        match Environment.GetEnvironmentVariable "BUK_COMPILER_PATH" with
        | value when not (String.IsNullOrWhiteSpace value) ->
            if not (Path.IsPathRooted value) || not (File.Exists value) then
                invalidOp "BUK_COMPILER_PATH must name the harness's existing compiler image"

            value
        | _ ->
            Path.Combine(
                repositoryRoot AppContext.BaseDirectory,
                "src",
                "Buk.Compiler",
                "bin",
                "Release",
                "net10.0",
                (if OperatingSystem.IsWindows() then
                     "win-x64"
                 else
                     "linux-x64"),
                (if OperatingSystem.IsWindows() then
                     "bukc-host.exe"
                 else
                     "bukc-host")
            )

    /// The source files of a package root (every .buk under src), in ordinal path order.
    let packageSourceFiles (packageRoot: string) =
        Directory.GetFiles(Path.Combine(packageRoot, "src"), "*.buk", SearchOption.AllDirectories)
        |> Array.sortWith (fun left right -> String.CompareOrdinal(left, right))
        |> Array.toList

    /// Copies the manifest and every source file of the lib/ Std package `package`
    /// (for example "Std.Kernel") to `destination`; Std packages are multi-module.
    let copyStdPackage (package: string) (destination: string) =
        let source = Path.Combine(repositoryRoot AppContext.BaseDirectory, "lib", package)
        Directory.CreateDirectory destination |> ignore
        File.Copy(Path.Combine(source, "buk.toml"), Path.Combine(destination, "buk.toml"), true)

        for file in packageSourceFiles source do
            let target = Path.Combine(destination, Path.GetRelativePath(source, file))
            Directory.CreateDirectory(Path.GetDirectoryName target) |> ignore
            File.Copy(file, target, true)

    let tempPackage value =
        let source = $"module Main; export func Main(): i32 {{ return {value}; }}"

        let root = testArtifactRoot "pkg"

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            "[package]\nname = \"test\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"
        )

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)
        root

    let tempNamedSourcePackage packageName (source: string) =
        let root = testArtifactRoot "named-pkg"

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"{packageName}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"
        )

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)

        root

    let tempSourcePackage source = tempNamedSourcePackage "test" source

    let tempKernelSourcePackage (source: string) =
        let root = testArtifactRoot "kernel-pkg"

        let app = Path.Combine(root, "App")
        let kernel = Path.Combine(root, "Std.Kernel")
        let memory = Path.Combine(root, "Std.Memory")
        let includeMemory = source.Contains("BoundsError")
        Directory.CreateDirectory(Path.Combine(app, "src")) |> ignore
        copyStdPackage "Std.Kernel" kernel

        if includeMemory then
            copyStdPackage "Std.Memory" memory

        let declarations =
            [ @"\s*union\s+Option\[T\]\s*\{\s*None\s*,\s*Some\(T\)\s*\}"
              @"\s*union\s+Result\[T\s*,\s*E\]\s*\{\s*Ok\(T\)\s*,\s*Err\(E\)\s*\}"
              @"\s*union\s+Never\s*\{\s*\}"
              @"\s*enum\s+CapacityError\s*\{\s*Full\s*\}"
              @"\s*enum\s+DisjointIndexError\s*\{\s*OutOfBounds\s*,\s*Duplicate\s*\}"
              @"\s*enum\s+BoundsError\s*\{\s*OutOfBounds\s*\}"
              @"\s*struct\s+Rejected\[T\s*,\s*E\]\s*\{\s*Value:\s*T;\s*Error:\s*E;\s*\}" ]

        let source =
            declarations
            |> List.fold (fun current pattern -> Regex.Replace(current, pattern, " ")) source
            |> fun current ->
                // A module binds each name once (SEM370): import only the names the source does not
                // already import from that module.
                let imported path =
                    Regex.Matches(current, @"import\s+" + Regex.Escape(path: string) + @"\.\{([^}]*)\}")
                    |> Seq.collect (fun m -> m.Groups[1].Value.Split(',') |> Seq.map _.Trim())
                    |> Set.ofSeq

                let importLine path names =
                    match names |> List.filter (fun name -> not ((imported path).Contains name)) with
                    | [] -> ""
                    | missing ->
                        let members = String.concat ", " missing
                        $" import {path}.{{{members}}};"

                current.Replace(
                    "module Main;",
                    "module Main;"
                    + importLine "Std.Kernel" [ "CapacityError"; "DisjointIndexError"; "Never"; "Rejected" ]
                    + if includeMemory then
                          importLine "Std.Memory" [ "BoundsError" ]
                      else
                          ""
                )

        File.WriteAllText(
            Path.Combine(app, "buk.toml"),
            "[package]\nname = \"test\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nkernel = { path = \"../Std.Kernel\" }\n"
            + if includeMemory then
                  "memory = { path = \"../Std.Memory\" }\n"
              else
                  ""
        )

        File.WriteAllText(Path.Combine(app, "src", "main.buk"), source)

        Buk.Compiler.Service.grantResolvedAuthority
            (Path.Combine(app, "buk.toml"))
            ([ "Buk.Std.Kernel" ] @ if includeMemory then [ "Buk.Std.Memory" ] else [])
        |> get
        |> ignore

        app

    let tempManifest (text: string) =
        let root = testArtifactRoot "manifest"

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        File.WriteAllText(Path.Combine(root, "buk.toml"), text)
        root

    let run executable =
        use childProcess =
            Buk.Compiler.ChildProcess.start
                System.Threading.CancellationToken.None
                (ProcessStartInfo(executable, UseShellExecute = false))

        childProcess.WaitForExit()
        childProcess.ExitCode

    let executableOnPath name =
        Environment.GetEnvironmentVariable("PATH").Split(Path.PathSeparator)
        |> Array.map (fun directory -> Path.Combine(directory, name))
        |> Array.find File.Exists

    let nativeCCompiler () =
        executableOnPath (if OperatingSystem.IsWindows() then "clang.exe" else "clang")

    let nativeLinker () =
        executableOnPath (
            if OperatingSystem.IsWindows() then
                "lld-link.exe"
            else
                "clang"
        )

    let nativeCCompileArguments source output =
        [ if OperatingSystem.IsWindows() then
              yield "--target=x86_64-pc-windows-msvc"
          yield "-c"
          yield source
          yield "-o"
          yield output ]
