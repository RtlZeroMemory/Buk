// What this file is:
// Native output parity goldens of the compiler performance sprints. `NativeOutputParityTests`
// is one xUnit collection in that domain.
// What it does:
// Builds bsum, Rift, Weave and a fixed corpus sample with inspection and compares the SHA-256 of
// every published output file and of both LLVM texts with goldens captured at the parent commit;
// builds bsum at o2 without inspection and compares its published files the same way.
// Rebuilds into the same directory and checks that unchanged outputs are not rewritten (T1.13)
// while a corrupted or missing one is.
// Why and how:
// Performance work must not change a byte (plan section 5). Goldens are committed per task under
// tests/fixtures/perf-parity/; BUK_PARITY_CAPTURE=<directory> writes one JSON per case there
// instead of comparing, which is how a parent commit's goldens are produced and merged. A `.bki`
// is compared by its projection payload: the archive with the manifest's `Authority` and
// `Signature` fields excluded (the interface vector's Implementation channel after admission under this
// process's trust), because every process signs with its own ephemeral key (ruling R17). The
// goldens bind the Windows host toolchain; the Linux lane does not select Slice=backend.
// One golden set (PERF-IDENTITY-001 R90, R91): each sprint's decided output changes (RA1, FB4-OBJ,
// CONFREF1, ID1, CS-NATIVE2, T4.5's local names) are re-captured in place once, named in the file's
// `#decided-delta` and `#history` notes. PERF-IDENTITY-001's are proven by recomputation: both LLVM
// texts of every inspected case, rename-normalized (NativeOutputParity.decidedLlvm), equal the same
// form of the parent 68061041 (t4-6.json); objects and executables are built from those texts.
namespace Buk.Tests

open System
open System.Collections.Generic
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.Json
open System.Threading
open Buk.Base
open Buk.Compiler
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

module internal NativeOutputParity =
    let private sha256 (bytes: byte array) =
        Convert.ToHexString(SHA256.HashData bytes).ToLowerInvariant()

    let private textHash (text: string) = sha256 (Encoding.UTF8.GetBytes text)

    /// The signature-free projection payload of a `.bki` this process signed: the manifest without
    /// its `Authority` and `Signature` fields, plus every section's actual bytes. The one payload
    /// hash of the performance parity goldens (InterfaceRequestTests uses it too).
    let payloadHash (path: string) =
        let package =
            StableKey.create (Path.GetFileNameWithoutExtension path) |> Helpers.get

        Projection.readImage path
        |> Result.bind (fun image ->
            Projection.admissionInputs (CompilationHost.projectionTrust ()) package ProjectionCohort.current image
            |> Projection.admit)
        |> Helpers.get
        |> Projection.consume
        |> Projection.interfaceVector
        |> _.Implementation
        |> ContentHash.value

    /// Every file the build published into `output`, keyed `<case>/<name>`: objects and
    /// executables by their bytes, `.bki` files by their projection payload.
    let fileHashes case (output: string) =
        Directory.GetFiles(output, "*", SearchOption.AllDirectories)
        |> Array.map (fun path ->
            let name = Path.GetRelativePath(output, path).Replace('\\', '/')

            if Path.GetExtension path = ".bki" then
                $"{case}/{name}#payload", payloadHash path
            else
                $"{case}/{name}", sha256 (File.ReadAllBytes path))
        |> Array.sortWith (fun (left, _) (right, _) -> String.CompareOrdinal(left, right))

    /// The published files and both LLVM texts of an inspected build.
    let hashes case (output: string) (artifact: BuildArtifact) =
        let texts =
            [| $"{case}/raw.ll", textHash (artifact.RawLlvmText.Value |> Helpers.get)
               $"{case}/optimized.ll", textHash (artifact.LlvmText.Value |> Helpers.get) |]

        Array.append (fileHashes case output) texts
        |> Array.sortWith (fun (left, _) (right, _) -> String.CompareOrdinal(left, right))

    /// A golden's entries (`#` keys are the file's notes).
    let golden (repository: string) (task: string) =
        let path =
            Path.Combine(repository, "tests", "fixtures", "perf-parity", task + ".json")

        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText path)
        |> Seq.filter (fun entry -> not (entry.Key.StartsWith '#'))
        |> Seq.map (fun entry -> KeyValuePair(entry.Key, entry.Value))
        |> Dictionary

    // Generated private symbols of both spellings: the counter and ID names of the parent and the
    // stable CS-NATIVE2 names (PERF-IDENTITY-001 T4.6).
    let private symbolFamilies =
        [ "F", @"buk_fn_\d+"
          "L", @"buk_text_\d+"
          "A", @"__buk_async_init_[0-9A-Za-z_]+"
          "H",
          @"buk_(?:callable_cleanup_\d+|async_callable_adapter_\d+_\d+|callable_adapter_\d+_\d+|async_callable_\d+|callable_\d+|erased_\d+_\d+|reclaim_recursive_\d+|structured_event_discharge_\d+|thread_\d+|structured_child_\d+|runtime_program_host_\d+|repeat(?:\.\d+)?)"
          "F", @"__buk_[0-9a-f]{8}_[0-9a-f]{64}"
          "L", @"__buk_lit_[0-9a-f]{64}"
          "H", @"__buk_helper_[0-9a-f]{64}" ]

    let private symbol =
        RegularExpressions.Regex(
            "@("
            + String.concat "|" (symbolFamilies |> List.map (fun (_, family) -> $"(?:{family})"))
            + @")(?![\w.$])"
        )

    let private kindOf (name: string) =
        symbolFamilies
        |> List.find (fun (_, family) -> RegularExpressions.Regex.IsMatch(name, $"^(?:{family})$"))
        |> fst

    /// An LLVM text in the form PERF-IDENTITY-001's decided changes leave invariant: generated
    /// private symbols renamed by first occurrence (ID1 and CS-NATIVE2 names), a literal's
    /// linkage, COMDAT and alignment spelling dropped (CS-NATIVE2 literals), COMDAT lines and
    /// blank lines dropped, and every function's SSA values and labels renamed by first
    /// occurrence (T4.5's function-local `local_N`, and the names LLVM uniques after them).
    /// Named struct types keep their names.
    let decidedLlvm (text: string) =
        let types =
            RegularExpressions.Regex.Matches(text, @"^%([-\w.$]+) = type ", RegularExpressions.RegexOptions.Multiline)
            |> Seq.map _.Groups[1].Value
            |> HashSet

        let symbols = Dictionary<string, string>()
        let locals = ref (null: Dictionary<string, string>)

        let rename (table: Dictionary<string, string>) key make =
            match table.TryGetValue key with
            | true, name -> name
            | false, _ ->
                let name = make table.Count
                table[key] <- name
                name

        let local key =
            rename locals.Value key (fun index -> $"%%v{index}")

        let lines = ResizeArray<string>()

        for raw in text.Split '\n' do
            let mutable line = raw.TrimEnd '\r'

            if
                line.Trim().Length > 0
                && not (RegularExpressions.Regex.IsMatch(line, @"^\$\S+ = comdat \w+$"))
            then
                line <-
                    symbol.Replace(
                        line,
                        fun (m: RegularExpressions.Match) ->
                            let name = m.Groups[1].Value
                            rename symbols name (fun index -> $"@{kindOf name}{index}")
                    )

                if RegularExpressions.Regex.IsMatch(line, @"^@L\d+ = ") then
                    line <-
                        RegularExpressions.Regex.Replace(
                            line,
                            @"^(@L\d+ = )(?:private |linkonce_odr )?(?:unnamed_addr |local_unnamed_addr )?",
                            "$1LITERAL "
                        )

                    line <- RegularExpressions.Regex.Replace(line, @", comdat(?:\(\$[^)]*\))?", "")
                    line <- RegularExpressions.Regex.Replace(line, @", align 1$", "")

                if line.StartsWith "define " then
                    locals.Value <- Dictionary<string, string>()

                if not (isNull locals.Value) then
                    line <-
                        RegularExpressions.Regex.Replace(
                            line,
                            @"^([-\w.$]+):",
                            fun (m: RegularExpressions.Match) -> local ("%" + m.Groups[1].Value) + ":"
                        )

                    line <-
                        RegularExpressions.Regex.Replace(
                            line,
                            @"%[-\w.$]+",
                            fun (m: RegularExpressions.Match) ->
                                if types.Contains(m.Value.Substring 1) then
                                    m.Value
                                else
                                    local m.Value
                        )

                if line = "}" then
                    locals.Value <- null

                lines.Add line

        String.Join("\n", lines)

    /// Both LLVM texts of an inspected build compared, in the decided form, with the parent's
    /// (t4-6.json, captured at 68061041): PERF-IDENTITY-001's native changes are names only.
    /// Under BUK_PARITY_CAPTURE it writes both texts and their decided hashes (`<case>.t4-6.json`)
    /// there instead, so a decided-delta recapture is recomputed from the actual texts.
    let checkDecided repository (case: string) (artifact: BuildArtifact) =
        let texts =
            [ "raw.ll", artifact.RawLlvmText.Value |> Helpers.get
              "optimized.ll", artifact.LlvmText.Value |> Helpers.get ]

        match Environment.GetEnvironmentVariable "BUK_PARITY_CAPTURE" with
        | null
        | "" ->
            let parent = golden repository "t4-6"

            for name, text in texts do
                let key = $"{case}/{name}"
                Assert.True(parent.ContainsKey key, $"t4-6 pins no {key}")
                Assert.Equal(parent[key], textHash (decidedLlvm text))
        | directory ->
            Directory.CreateDirectory directory |> ignore
            let stem = Path.Combine(directory, case.Replace('/', '_'))
            let values = Dictionary<string, string>(StringComparer.Ordinal)

            for name, text in texts do
                File.WriteAllText($"{stem}.{name}", text)
                values[$"{case}/{name}"] <- textHash (decidedLlvm text)

            File.WriteAllText(
                stem + ".t4-6.json",
                JsonSerializer.Serialize(values, JsonSerializerOptions(WriteIndented = true))
            )

    /// Compares one case's hashes with the task golden, or writes them under BUK_PARITY_CAPTURE.
    let check repository case (actual: (string * string) array) =
        match Environment.GetEnvironmentVariable "BUK_PARITY_CAPTURE" with
        | null
        | "" ->
            let expected =
                golden repository "t1-11"
                |> Seq.filter (fun entry -> entry.Key.StartsWith(case + "/", StringComparison.Ordinal))
                |> Seq.map (fun entry -> entry.Key, entry.Value)
                |> Seq.sortWith (fun (left, _) (right, _) -> String.CompareOrdinal(left, right))
                |> Seq.toArray

            Assert.NotEmpty expected
            Assert.Equal<(string * string) array>(expected, actual)
        | directory ->
            Directory.CreateDirectory directory |> ignore
            let values = Dictionary<string, string>(StringComparer.Ordinal)

            for key, value in actual do
                values[key] <- value

            File.WriteAllText(
                Path.Combine(directory, case.Replace('/', '_') + ".json"),
                JsonSerializer.Serialize(values, JsonSerializerOptions(WriteIndented = true))
            )

[<Trait("Slice", "backend")>]
[<Trait("Category", "PerfParity")>]
type NativeOutputParityTests() =
    static let repository () =
        Helpers.repositoryRoot AppContext.BaseDirectory

    static member Dogfood: obj array seq =
        [ "dogfood/bsum"; "dogfood/Rift"; "dogfood/Weave" ]
        |> Seq.map (fun case -> [| box case |])

    // A fixed sample across features and Std depth; a new corpus case never shifts it.
    static member CorpusSample: obj array seq =
        [ "basic-exit.buk"
          "fixed-array-sum.buk"
          "stdout-hello.buk"
          "iterator-map-filter-collect.buk"
          "derive-structural.buk"
          "failure-set-generic.buk"
          "panic-exit-code.buk"
          "typed-failure-catch.buk"
          "floats/checked-conversion-matrix.buk"
          "interpolation/all-scalar-displays.buk"
          "generics/argument-snapshot-concrete-later-change.buk"
          "text/display-owned-string.buk"
          "std-kernel/option-eq-ord.buk"
          "closure-environment/a35-await-taken-callable-local.buk"
          "recursive-storage/array-of-option-box.buk"
          "scalars/atomic-new-widths.buk"
          "io-lines/capacity-plus-one-grows.buk"
          "modules-three"
          // Repeats of at most 64 elements: RA1 must leave these bytes unchanged.
          "repeat-arrays/repeat-small.buk" ]
        |> Seq.map (fun case -> [| box case |])

    [<Theory; MemberData(nameof NativeOutputParityTests.Dogfood); Trait("Category", "Native")>]
    member _.``T1.11 dogfood objects, executables and LLVM texts equal the parent goldens``(package: string) =
        let manifest = TrackedPackages.copy (repository ()) package

        Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
        |> Helpers.get
        |> ignore

        let output = Path.Combine(Path.GetDirectoryName manifest, "out")
        let artifact = Service.buildInspected manifest output |> Helpers.get
        NativeOutputParity.check (repository ()) package (NativeOutputParity.hashes package output artifact)
        NativeOutputParity.checkDecided (repository ()) package artifact

    // The o2 pass pipeline and a build without inspection: object emission after the pipeline
    // writes the same bytes from memory as the parent's file route did.
    [<Fact; Trait("Category", "Native")>]
    member _.``T1.11 o2 bsum outputs built without inspection equal the parent goldens``() =
        let manifest = TrackedPackages.copy (repository ()) "dogfood/bsum"

        Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
        |> Helpers.get
        |> ignore

        let output = Path.Combine(Path.GetDirectoryName manifest, "out-o2")
        let artifact = Service.buildWithOptimization "o2" manifest output |> Helpers.get
        Assert.True(artifact.RawLlvmText.IsNone)
        let case = "o2/dogfood/bsum"
        NativeOutputParity.check (repository ()) case (NativeOutputParity.fileHashes case output)

    [<Fact; Trait("Category", "Native")>]
    member _.``T1.13 a rebuild keeps unchanged outputs and rewrites corrupted and missing ones``() =
        let casePath = Path.Combine(Corpus.directory (), "run", "fixed-array-sum.buk")

        let source =
            Text.admit (SourceFileId.create 1) (File.ReadAllBytes casePath) |> Helpers.get

        let case = Corpus.parse (Text.content source) |> Helpers.get

        Helpers.withArtifactRoot "unchanged-outputs" (fun root ->
            let manifest = Corpus.writePackage root casePath case
            let output = Path.Combine(root, "out")
            let first = Service.build manifest output |> Helpers.get

            // The executable is linked on every build; every other output is written only on change.
            let outputs =
                Directory.GetFiles(output, "*", SearchOption.AllDirectories)
                |> Array.filter (fun path -> path <> first.ExecutablePath)
                |> Array.sort

            let interfaces =
                outputs |> Array.filter (fun path -> Path.GetExtension path = ".bki")

            Assert.NotEmpty interfaces
            Assert.All(first.ObjectPaths, fun path -> Assert.Contains(path, outputs))
            let expected = outputs |> Array.map File.ReadAllBytes
            let aged = DateTime.UtcNow.AddHours -1.0

            let age () =
                for path in outputs do
                    if File.Exists path then
                        File.SetLastWriteTimeUtc(path, aged)

            let assertContents () =
                Array.iter2
                    (fun path (bytes: byte array) -> Assert.Equal<byte array>(bytes, File.ReadAllBytes path))
                    outputs
                    expected

            age ()
            let second = Service.build manifest output |> Helpers.get
            Assert.Equal(case.ExitCode, Helpers.run second.ExecutablePath)
            assertContents ()

            for path in outputs do
                Assert.Equal(aged, File.GetLastWriteTimeUtc path)

            // Same length, different bytes; a truncated object; a deleted dependency object.
            let corrupted = interfaces[0]
            let bytes = File.ReadAllBytes corrupted
            bytes[bytes.Length / 2] <- bytes[bytes.Length / 2] ^^^ 0xFFuy
            File.WriteAllBytes(corrupted, bytes)
            File.WriteAllBytes(first.ObjectPaths.Head, [| 0uy |])

            let missing =
                outputs
                |> Array.find (fun path ->
                    Path.GetExtension path = ".obj" && not (List.contains path first.ObjectPaths))

            File.Delete missing
            age ()
            Service.build manifest output |> Helpers.get |> ignore
            assertContents ()

            for path in outputs do
                let rewritten = path = corrupted || path = first.ObjectPaths.Head || path = missing
                Assert.Equal(not rewritten, File.GetLastWriteTimeUtc path = aged))

    [<Theory; MemberData(nameof NativeOutputParityTests.CorpusSample); Trait("Category", "Native")>]
    member _.``T1.11 corpus sample objects, executables and LLVM texts equal the parent goldens``(path: string) =
        let casePath = Path.Combine(Corpus.directory (), "run", path)
        let header = Corpus.headerFile casePath

        let source =
            Text.admit (SourceFileId.create 1) (File.ReadAllBytes header) |> Helpers.get

        let case = Corpus.parse (Text.content source) |> Helpers.get
        let key = "corpus/" + path

        Helpers.withArtifactRoot "parity-corpus" (fun root ->
            let manifest = Corpus.writePackage root casePath case
            let output = Path.Combine(root, "out")
            let artifact = Service.buildInspected manifest output |> Helpers.get
            NativeOutputParity.check (repository ()) key (NativeOutputParity.hashes key output artifact)
            NativeOutputParity.checkDecided (repository ()) key artifact)
