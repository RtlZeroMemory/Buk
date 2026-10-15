// What this file is:
// Body reuse through a retained compile context (PERF-IDENTITY-001 FRONT2, T4.7 d, R79).
// What it does:
// Runs the IncrementalParity comparator with workspace retention on and asserts how many bodies
// each step binds (`bodies-bound`) and replays (`bodies-replayed`): a one-body private edit of a
// multi-module package binds that body only; declaration, constant, generic and cross-body
// fact edits equal fresh builds; same-snapshot authority and policy inputs stay isolated; and
// a call chain thousands deep replays without nesting queries. A cached revert keeps one
// semantic generation for the next edit.
// Why and how:
// The comparator proves every retained build equals a clean build of the same tree; the counters
// prove the reuse is real (spec T4.7 acceptance, R10). Bodies are Internal queries evaluated in
// canonical order by one loop, so a deep call chain never deepens the query stack (R79).
namespace Buk.Tests

open System
open System.IO
open System.Text
open Buk.Base
open Buk.Semantics
open Xunit

module internal BodyReuseParity =
    /// Runs the comparator and returns each step's report with the retained request's counters,
    /// read when the step completes (a retained executor serves the next step too).
    let run pin steps =
        let counters = ResizeArray<Map<string, int64>>()
        let phases = ResizeArray<string>()
        let counts = ResizeArray<string>()

        let observe pin context output =
            let observation, queries = IncrementalParity.observe pin context output

            queries
            |> Option.iter (fun queries ->
                for phase in queries.PhaseRecords() do
                    phases.Add($"{counters.Count},{phase.Name},{phase.CallCount},{phase.InclusiveMilliseconds:F4}")

                for name, count in queries.Counters() do
                    counts.Add($"{counters.Count},{name},{count}"))

            counters.Add(
                match queries with
                | Some(queries: QueryExecutor) ->
                    // Phase times ride along as `ms:<phase>` (whole milliseconds, for reports).
                    queries.Counters()
                    @ (queries.PhaseRecords()
                       |> List.map (fun phase -> "ms:" + phase.Name, int64 phase.InclusiveMilliseconds))
                    |> Map.ofList
                | None -> Map.empty
            )

            observation, queries

        let reports = IncrementalParity.runWith observe pin steps
        File.WriteAllLines(Path.Combine(pin.Root, "body-reuse-phases.csv"), phases)
        File.WriteAllLines(Path.Combine(pin.Root, "body-reuse-counters.csv"), counts)
        List.zip reports (List.ofSeq counters)

    let counter (_: IncrementalParity.StepReport, counters: Map<string, int64>) name =
        counters |> Map.tryFind name |> Option.defaultValue 0L

    let package (name: string) (files: (string * string) list) =
        let root = Helpers.testArtifactRoot name

        let write (relative: string) (text: string) =
            let path = Path.Combine(root, relative)
            Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
            File.WriteAllText(path, text)

        write
            "buk.toml"
            $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"

        for relative, text in files do
            write relative text

        { IncrementalParity.Pin.Name = name
          IncrementalParity.Pin.Root = root
          IncrementalParity.Pin.Manifest = Path.Combine(root, "buk.toml")
          IncrementalParity.Pin.Grant = None
          IncrementalParity.Pin.Run = Some { Arguments = [] } }

    let factCases group : obj array seq =
        [ "execution-callee-gains-await"
          "exits-callee-gains-panic"
          "effects-callee-gains-allocation"
          "bare-fails-callee-gains-member"
          "constant-value-change"
          "instance-arguments-change"
          "take-callee-gains-failure-edge"
          "entry-failure-cleanup"
          "default-noop-payload"
          "conformance-added" ]
        |> Seq.indexed
        |> Seq.filter (fun (index, _) -> index % 5 = group)
        |> Seq.map (fun (_, name) -> [| box name |])

    // Each independent script owns its complete edit/revert sequence.
    let script (script: string) =
        let pin = IncrementalParityPins.fixture ()
        let steps = IncrementalParityPins.t47Scripts |> List.find (fst >> (=) script) |> snd
        let reports = run pin steps
        Assert.True(counter reports.Head "bodies-bound" >= 4L)

        if script = "generic-body-change" then
            Assert.Equal(1L, counter reports[1] "bodies-bound")
            Assert.Equal(3L, counter reports[1] "bodies-replayed")

        Assert.Equal(0L, counter reports[reports.Length - 1] "bodies-bound")

    let fact (name: string) =
        let beforeMode, afterMode =
            if name = "conformance-added" then "fail", "check"
            elif name = "entry-failure-cleanup" then "run", "fail"
            else "check", "fail"

        let path mode =
            Path.Combine(Corpus.directory (), mode, "binder-facts", name + ".buk")

        let parse file =
            File.ReadAllText file |> Corpus.parse |> Helpers.get

        let beforeCase = parse (path beforeMode)
        let afterCase = parse (path afterMode)
        let root = Helpers.testArtifactRoot ("body-reuse-fact-" + name)
        let manifest = Corpus.writePackage root (path beforeMode) beforeCase

        // Header comments differ between the corpus pair. Removing them makes this an edit of
        // the language program itself, so unrelated metadata cannot invalidate every product.
        let source mode =
            let text = File.ReadAllText(path mode)
            text.Substring(text.IndexOf("module Main;", StringComparison.Ordinal))

        let before = source beforeMode
        let after = source afterMode
        File.WriteAllText(Path.Combine(root, "src", "main.buk"), before)

        let pin: IncrementalParity.Pin =
            { Name = "binder-facts/" + name
              Root = root
              Manifest = manifest
              Grant = None
              Run =
                if beforeCase.Mode = Corpus.Run then
                    Some { Arguments = [] }
                else
                    None }

        let reports =
            run
                pin
                [ { Name = name
                    Edits = [ IncrementalParity.Replace("src/main.buk", before, after) ]
                    Regrant = false }
                  IncrementalParityPins.revertStep ]

        let initial = (fst reports.Head).Retained
        let edited = (fst reports[1]).Retained
        Assert.Equal((if beforeMode = "fail" then 1 else 0), initial.Exit)
        Assert.Equal((if afterMode = "fail" then 1 else 0), edited.Exit)

        if afterMode = "fail" then
            use document = System.Text.Json.JsonDocument.Parse edited.Diagnostics

            let actual =
                document.RootElement.GetProperty("diagnostics").EnumerateArray()
                |> Seq.map (fun diagnostic -> diagnostic.GetProperty("id").GetString())
                |> Seq.sort
                |> Seq.toList

            Assert.Equal<string list>(afterCase.Errors |> List.map _.Code |> List.sort, actual)

        if name = "instance-arguments-change" then
            Assert.True(counter reports[1] "bodies-replayed" >= 1L)

[<Trait("Slice", "driver"); Trait("Category", "BodyReuse")>]
type BodyReuseParityTests() =

    [<Fact>]
    member _.``one shot source coordinates stay empty with identical retained outputs work and admission``() =
        let pin =
            BodyReuseParity.package
                "source-coordinate-modes"
                [ "src/main.buk",
                  "module Main; func Keep[T](take value: T): T { return value; } export func Main(): i32 { return Keep(42); }" ]

        let context name capacity : IncrementalParity.Context =
            let memo = Buk.Compiler.LibraryCompilationMemo.create 64
            Buk.Compiler.LibraryCompilationMemo.retainWorkspaces memo capacity

            { Memo = memo
              Store = Path.Combine(pin.Root, name, "store") }

        let shot = context "shot" 0
        let retained = context "retained" 4

        let observe context label =
            IncrementalParity.observe pin context (Path.Combine(pin.Root, label, "out"))

        let ordinary, ordinaryQueries = observe shot "shot"
        let fresh, freshQueries = observe retained "retained"
        let reused, _ = observe retained "retained"
        Assert.Empty(IncrementalParity.differences ordinary fresh)
        Assert.Empty(IncrementalParity.differences fresh reused)

        Assert.DoesNotContain(
            (ordinaryQueries |> Option.get).Records(),
            fun row -> row.Key.StartsWith("Body:", StringComparison.Ordinal)
        )

        Assert.Contains(
            (freshQueries |> Option.get).Records(),
            fun row -> row.Key.StartsWith("Body:", StringComparison.Ordinal)
        )

        let raw retained =
            let request =
                { Buk.Compiler.BuildRequest.ofProcess () with
                    UserStore = false }

            let snapshot, _ =
                Buk.Codegen.Abi.loaderProfile "baseline"
                |> Result.mapError Buk.Compiler.InfrastructureFailure
                |> Result.bind (Buk.Compiler.CompilationHost.loadWorkspace request QueryLimits.defaults pin.Manifest)
                |> Helpers.get

            let queries = QueryExecutor(measure = true, retained = retained)
            queries.BeginRequest()
            let memo = Buk.Compiler.LibraryCompilationMemo.create 0

            let session =
                Buk.Compiler.PackageCompilation.sessionFromSnapshot memo request queries snapshot
                |> Helpers.get

            let bound = session.BindModule() |> Helpers.get
            let hir = session.HirBody() |> Helpers.get

            if retained then
                Assert.NotEmpty bound.Modules.SourceBodies
                Assert.NotEmpty hir.SourceCoordinates.Own
            else
                Assert.Empty bound.Modules.SourceBodies
                Assert.Empty hir.SourceCoordinates.Own

                Assert.DoesNotContain(
                    queries.Records(),
                    fun row -> row.Key.StartsWith("Body:", StringComparison.Ordinal)
                )

            let builtins = SemanticContext.builtins bound.Context
            Hir.verify builtins hir |> Helpers.get |> ignore

            let hostile =
                { hir with
                    Bodies =
                        hir.Bodies
                        |> List.map (fun body ->
                            { body with
                                Pure = true
                                NoAlloc = false }) }

            let rejection =
                match Hir.verify builtins hostile with
                | Error problem -> problem
                | Ok _ -> failwith "inconsistent effect claims were admitted"

            let projection = session.PublicProjection() |> Helpers.get
            let path = Path.Combine(pin.Root, if retained then "retained.bki" else "shot.bki")

            Projection.emit (Buk.Compiler.CompilationHost.projectionSigner ()) path projection
            |> Helpers.get
            |> ignore

            let bytes = File.ReadAllBytes path
            let work = queries.Statistics().RequestWork
            queries.Release()
            rejection, bytes, work

        let shotRejection, shotBytes, shotWork = raw false
        let retainedRejection, retainedBytes, retainedWork = raw true
        Assert.Equal(shotRejection, retainedRejection)
        Assert.Equal<byte>(shotBytes, retainedBytes)
        Assert.Equal<Map<string, int64>>(shotWork, retainedWork)


    [<Fact>]
    member _.``same-named module and type bodies keep canonical prefixes and native parity through insertion and reorder``
        ()
        =
        let header = "module Main; import Other.{Value};\n"
        let a = "struct A { func Value(self): i32 { return 20; } }\n"
        let b = "struct B { func Value(self): i32 { return 22; } }\n"
        let extra = "struct Extra { func Value(self): i32 { return 0; } }\n"

        let main =
            "export func Main(): i32 { return A {}.Value() + B {}.Value() + Value(); }\n"

        let pin =
            BodyReuseParity.package
                "canonical-body"
                [ "src/main.buk", header + a + b + main
                  "src/other.buk", "module Other; internal func Value(): i32 { return 0; }" ]

        let prefixes = ResizeArray<Set<string>>()

        let observe pin context output =
            let observation, queries = IncrementalParity.observe pin context output

            prefixes.Add(
                queries.Value.Records()
                |> List.filter (fun row -> row.Key.StartsWith("Body:", StringComparison.Ordinal))
                |> List.map (fun row -> (row.Key.Split('@')[0]).Substring("Body:".Length))
                |> Set.ofList
            )

            observation, queries

        let write name text : IncrementalParity.Step =
            { Name = name
              Edits = [ IncrementalParity.Write("src/main.buk", text) ]
              Regrant = false }

        let reports =
            IncrementalParity.runWith
                observe
                pin
                [ write "insert-Extra" (header + extra + a + b + main)
                  write "reorder-Extra" (header + a + b + extra + main)
                  IncrementalParityPins.revertStep ]

        let expected =
            [ "canonical-body/Main/function/Main"
              "canonical-body/Main/type/A/member/Value"
              "canonical-body/Main/type/B/member/Value"
              "canonical-body/Other/function/Value" ]
            |> Set.ofList

        Assert.Equal<Set<string>>(expected, prefixes[0])
        Assert.Equal<Set<string>>(expected.Add "canonical-body/Main/type/Extra/member/Value", prefixes[1])
        Assert.Equal<Set<string>>(prefixes[1], prefixes[2])
        // The revert is a physical whole-root hit: R110 preserves the last ordinary
        // generation's backing, including Extra, without promoting cached-root reaches.
        Assert.Equal<Set<string>>(prefixes[2], prefixes[3])

        for report in reports do
            Assert.Equal(Some(42, "", ""), report.Retained.Run)

// DRIVER F5 / H2: a session's own products are keyed by its snapshot, so a second snapshot's
// session on the same executor (a repair candidate, R97) never reads the first's diagnostics.
// R74 (option b): a workspace's retained executor is keyed by its limits, so a product kept
// under a large inference budget is never replayed under a smaller one: the smaller request
// recomputes and reaches the capacity outcome of a clean build, and the large workspace keeps
// its products.
[<Trait("Slice", "driver"); Trait("Category", "BodyReuse")>]
type BodyReuseSignatureParityTests() =
    static member Cases: obj array seq = IncrementalParityPins.t47Cases 0

    [<Theory; MemberData(nameof BodyReuseSignatureParityTests.Cases)>]
    member _.``each T4.7 declaration and generic edit equals fresh with body reuse active``(script: string) =
        BodyReuseParity.script script

[<Trait("Slice", "driver"); Trait("Category", "BodyReuse")>]
type BodyReuseShadowParityTests() =
    static member Cases: obj array seq = IncrementalParityPins.t47Cases 1

    [<Theory; MemberData(nameof BodyReuseShadowParityTests.Cases)>]
    member _.``each T4.7 declaration and generic edit equals fresh with body reuse active``(script: string) =
        BodyReuseParity.script script

[<Trait("Slice", "driver"); Trait("Category", "BodyReuse")>]
type BodyReuseConstantParityTests() =
    static member Cases: obj array seq = IncrementalParityPins.t47Cases 2

    [<Theory; MemberData(nameof BodyReuseConstantParityTests.Cases)>]
    member _.``each T4.7 declaration and generic edit equals fresh with body reuse active``(script: string) =
        BodyReuseParity.script script

[<Trait("Slice", "driver"); Trait("Category", "BodyReuse")>]
type BodyReuseGenericParityTests() =
    static member Cases: obj array seq = IncrementalParityPins.t47Cases 3

    [<Theory; MemberData(nameof BodyReuseGenericParityTests.Cases)>]
    member _.``each T4.7 declaration and generic edit equals fresh with body reuse active``(script: string) =
        BodyReuseParity.script script

[<Trait("Slice", "driver"); Trait("Category", "BodyReuse")>]
type BodyReuseFactParity1Tests() =
    static member Cases: obj array seq = BodyReuseParity.factCases 0

    [<Theory; MemberData(nameof BodyReuseFactParity1Tests.Cases)>]
    member _.``each cross-body fact edit and revert equals fresh with body reuse active``(name: string) =
        BodyReuseParity.fact name

[<Trait("Slice", "driver"); Trait("Category", "BodyReuse")>]
type BodyReuseFactParity2Tests() =
    static member Cases: obj array seq = BodyReuseParity.factCases 1

    [<Theory; MemberData(nameof BodyReuseFactParity2Tests.Cases)>]
    member _.``each cross-body fact edit and revert equals fresh with body reuse active``(name: string) =
        BodyReuseParity.fact name

[<Trait("Slice", "driver"); Trait("Category", "BodyReuse")>]
type BodyReuseFactParity3Tests() =
    static member Cases: obj array seq = BodyReuseParity.factCases 2

    [<Theory; MemberData(nameof BodyReuseFactParity3Tests.Cases)>]
    member _.``each cross-body fact edit and revert equals fresh with body reuse active``(name: string) =
        BodyReuseParity.fact name

[<Trait("Slice", "driver"); Trait("Category", "BodyReuse")>]
type BodyReuseFactParity4Tests() =
    static member Cases: obj array seq = BodyReuseParity.factCases 3

    [<Theory; MemberData(nameof BodyReuseFactParity4Tests.Cases)>]
    member _.``each cross-body fact edit and revert equals fresh with body reuse active``(name: string) =
        BodyReuseParity.fact name

[<Trait("Slice", "driver"); Trait("Category", "BodyReuse")>]
type BodyReuseFactParity5Tests() =
    static member Cases: obj array seq = BodyReuseParity.factCases 4

    [<Theory; MemberData(nameof BodyReuseFactParity5Tests.Cases)>]
    member _.``each cross-body fact edit and revert equals fresh with body reuse active``(name: string) =
        BodyReuseParity.fact name

[<Trait("Slice", "driver"); Trait("Category", "BodyReuse")>]
type BodyReuseRequestOrderTests() =
    [<Fact>]
    member _.``replayed generic requests retain their canonical order across bodies``() =
        let pin =
            BodyReuseParity.package
                "body-reuse-request-order"
                [ "src/main.buk",
                  "module Main;\n"
                  + "func Same[T](value: T): T requires T: Copy { return value; }\n"
                  + "func First(): i32 { let flag = Same(true); return Same(20); }\n"
                  + "func Second(): i32 { let flag = Same(false); return Same(22); }\n"
                  + "export func Main(): i32 { return First() + Second(); }\n" ]

        let reports =
            BodyReuseParity.run
                pin
                [ { Name = "later-requester-edit"
                    Edits = [ IncrementalParity.Replace("src/main.buk", "return Same(22);", "return Same(11 + 11);") ]
                    Regrant = false }
                  { Name = "earlier-requester-edit"
                    Edits = [ IncrementalParity.Replace("src/main.buk", "return Same(20);", "return Same(10 + 10);") ]
                    Regrant = false }
                  IncrementalParityPins.revertStep ]

        for report in reports |> List.take 3 do
            Assert.Equal(Some 42, (fst report).Retained.Run |> Option.map (fun (exit, _, _) -> exit))

        for report in reports |> List.skip 1 |> List.take 2 do
            Assert.Equal(1L, BodyReuseParity.counter report "bodies-bound")
            Assert.Equal(3L, BodyReuseParity.counter report "bodies-replayed")

[<Trait("Slice", "driver"); Trait("Category", "BodyReuse")>]
type BodyReusePrivateEditTests() =
    [<Fact>]
    member _.``a one-body private edit binds that body and replays the others``() =
        let pin =
            BodyReuseParity.package
                "body-reuse-fixture"
                [ "src/base.buk",
                  "module Fix.Base;\n\n"
                  + "internal func Scale(value: i32): i32 { return value * 2; }\n\n"
                  + "internal func Offset(value: i32): i32 { return value + 1; }\n\n"
                  + "internal func Same[T](value: T): T requires T: Copy { return value; }\n"
                  "src/main.buk",
                  "module Main;\n\nimport Fix.Use.{Compute};\n\nexport func Main(): i32 { return Compute(); }\n"
                  "src/use.buk",
                  "module Fix.Use;\n\nimport Fix.Base.{Offset, Scale, Same};\n\n"
                  + "internal func Compute(): i32 { return Scale(20) + Offset(1) + Same(0); }\n" ]

        let steps: IncrementalParity.Step list =
            [ { Name = "comment-in-first-body"
                Edits =
                  [ IncrementalParity.Replace(
                        "src/base.buk",
                        "{ return value * 2; }",
                        "{ /* moved */ return value * 2; }"
                    ) ]
                Regrant = false }
              { Name = "private-body-edit"
                Edits = [ IncrementalParity.Replace("src/base.buk", "return value + 1;", "return 1 + value;") ]
                Regrant = false }
              { Name = "revert"
                Edits = [ IncrementalParity.Revert ]
                Regrant = false } ]

        let reports = BodyReuseParity.run pin steps
        Assert.Equal(Some 42, (fst reports.Head).Retained.Run |> Option.map (fun (exit, _, _) -> exit))

        let bound =
            reports
            |> List.map (fun report -> (fst report).Step, BodyReuseParity.counter report "bodies-bound")

        let replayed =
            reports
            |> List.map (fun report -> (fst report).Step, BodyReuseParity.counter report "bodies-replayed")

        let total = BodyReuseParity.counter reports.Head "bodies-bound"
        Assert.True(total >= 5L, $"the initial build bound {total} bodies")
        // A comment in the first body moves every later body of the file: they replay.
        Assert.Equal(("comment-in-first-body", 1L), bound[1])
        Assert.Equal(("comment-in-first-body", total - 1L), replayed[1])
        Assert.Equal(("private-body-edit", 1L), bound[2])
        Assert.Equal(("private-body-edit", total - 1L), replayed[2])
        // The revert restores the initial snapshot, whose compilation the context still holds whole.
        Assert.Equal(("revert", 0L), bound[3])
        Assert.Equal(("revert", 0L), replayed[3])

[<Trait("Slice", "driver"); Trait("Category", "BodyReuse")>]
type BodyReuseSnapshotTests() =
    [<Fact>]
    member _.``session products of two snapshots on one executor stay apart``() =
        let pin =
            BodyReuseParity.package
                "body-reuse-sessions"
                [ "src/main.buk", "module Main;\n\nexport func Main(): i32 { return Missing(); }\n" ]

        let request = Buk.Compiler.BuildRequest.ofProcess ()

        let session () =
            Buk.Compiler.PackageCompilation.createSessionWithPolicyMeasured
                request
                QueryLimits.defaults
                pin.Manifest
                true
            |> Helpers.get
            |> fst

        let first = session ()
        let broken = first.Diagnostics() |> Helpers.get
        Assert.NotEmpty broken

        File.WriteAllText(
            Path.Combine(pin.Root, "src", "main.buk"),
            "module Main;\n\nexport func Main(): i32 { return 42; }\n"
        )

        let fixedSnapshot = (session ()).Snapshot

        let second =
            Buk.Compiler.PackageCompilation.sessionFromSnapshot
                Buk.Compiler.LibraryCompilationMemo.shared
                request
                first.Queries
                fixedSnapshot
            |> Helpers.get

        Assert.Empty(second.Diagnostics() |> Helpers.get)
        Assert.Equal<Diagnostic list>(broken, first.Diagnostics() |> Helpers.get)

[<Trait("Slice", "driver"); Trait("Category", "BodyReuse")>]
type BodyReuseAuthorityTests() =
    [<Fact>]
    member _.``session diagnostics on the same snapshot recheck revoked authority and its valid neighbor``() =
        let root = Helpers.testArtifactRoot "body-reuse-session-authority"

        let write (relative: string) (text: string) =
            let path = Path.Combine(root, relative)
            Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
            File.WriteAllText(path, text)

        write "trusted/buk.toml" "[package]\nname = \"session-trusted\"\nkind = \"library\"\nroot = \"src\"\n"
        write "trusted/src/main.buk" "module Trusted; export trusted func Boundary(value: i32): i32 { return value; }"

        write
            "app/buk.toml"
            "[package]\nname = \"session-reader\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\ntrusted = { path = \"../trusted\" }\n"

        write "app/src/main.buk" "module Main; import Trusted.{Boundary}; export func Main(): i32 { return 42; }"
        let manifest = Path.Combine(root, "app", "buk.toml")

        let grant =
            Buk.Compiler.Service.grantResolvedAuthority manifest [ "session-trusted" ]
            |> Helpers.get

        let snapshot =
            Buk.Compiler.PackageCompilation.createSessionWithPolicyMeasured
                (Buk.Compiler.BuildRequest.ofProcess ())
                QueryLimits.defaults
                manifest
                true
            |> Helpers.get
            |> fst
            |> _.Snapshot

        let queries = QueryExecutor()

        let opened () =
            Buk.Compiler.PackageCompilation.sessionFromSnapshot
                (Buk.Compiler.LibraryCompilationMemo.create 0)
                (Buk.Compiler.BuildRequest.ofProcess ())
                queries
                snapshot
            |> Helpers.get

        Assert.Empty(opened().Diagnostics() |> Helpers.get)
        let granted = File.ReadAllBytes grant
        File.Delete grant
        queries.BeginRequest()

        match opened().Diagnostics() with
        | Error failure -> Assert.Contains("PRJ032", sprintf "%A" failure)
        | Ok diagnostics -> failwithf "revoked authority returned stale diagnostics: %A" diagnostics

        File.WriteAllBytes(grant, granted)
        queries.BeginRequest()
        Assert.Empty(opened().Diagnostics() |> Helpers.get)

[<Trait("Slice", "driver"); Trait("Category", "BodyReuse")>]
type BodyReusePolicyTests() =
    [<Fact>]
    member _.``session diagnostics on the same snapshot reject an invalid verification policy``() =
        let pin =
            BodyReuseParity.package
                "body-reuse-session-policy"
                [ "src/main.buk", "module Main; export func Main(): i32 { return 42; }" ]

        let request = Buk.Compiler.BuildRequest.ofProcess ()

        let template =
            Buk.Compiler.PackageCompilation.createSessionWithPolicyMeasured
                request
                QueryLimits.defaults
                pin.Manifest
                true
            |> Helpers.get
            |> fst

        let queries = QueryExecutor()

        let opened request =
            Buk.Compiler.PackageCompilation.sessionFromSnapshot
                (Buk.Compiler.LibraryCompilationMemo.create 0)
                request
                queries
                template.Snapshot
            |> Helpers.get

        Assert.Empty((opened request).Diagnostics() |> Helpers.get)

        let variables =
            Collections.Generic.Dictionary<string, string>(
                request.Environment,
                Buk.Compiler.BuildRequest.environmentComparer
            )

        variables["BUK_VERIFY"] <- "invalid-session-policy"

        let invalid =
            { request with
                Environment =
                    Buk.Compiler.BuildRequest.environment (variables |> Seq.map (fun pair -> pair.Key, pair.Value))
                    |> Helpers.get }

        queries.BeginRequest()

        match (opened invalid).Diagnostics() with
        | Error failure -> Assert.Contains("BUK_VERIFY", sprintf "%A" failure)
        | Ok diagnostics -> failwithf "invalid verification policy returned stale diagnostics: %A" diagnostics

        queries.BeginRequest()
        Assert.Empty((opened request).Diagnostics() |> Helpers.get)

[<Trait("Slice", "driver"); Trait("Category", "BodyReuse")>]
type BodyReuseCapacityTests() =
    [<Fact>]
    member _.``a product kept under large limits is not replayed under smaller ones``() =
        let memo = Buk.Compiler.LibraryCompilationMemo.create 4
        Buk.Compiler.LibraryCompilationMemo.retainWorkspaces memo 4

        let large =
            { QueryLimits.defaults with
                MaxInferenceWork = 1000 }

        let small =
            { QueryLimits.defaults with
                MaxInferenceWork = 4 }

        let mutable computed = 0

        let body (queries: QueryExecutor) =
            queries.Evaluate(
                QueryKey.create<int> "Body:fixture/Main#0@text",
                Threading.CancellationToken.None,
                (fun () ->
                    computed <- computed + 1

                    queries.ChargeWork("inference-work", queries.Limits.MaxInferenceWork, 5L)
                    |> ignore

                    Ok 1),
                string >> ContentHash.ofString,
                QueryAccounting.Internal
            )
            : Result<int, QueryError<string>>

        let first, completeFirst =
            Buk.Compiler.LibraryCompilationMemo.workspaceQueries memo "build|fixture" large true

        Assert.Equal(Ok 1, body first)
        completeFirst true false

        let smaller, completeSmaller =
            Buk.Compiler.LibraryCompilationMemo.workspaceQueries memo "build|fixture" small true

        Assert.False(obj.ReferenceEquals(first, smaller))

        match body smaller with
        | Error(QueryError.Capacity capacity) -> Assert.Equal("inference-work", capacity.Limit)
        | other -> failwithf "expected the clean build's capacity outcome, got %A" other

        Assert.Equal(2, computed)
        completeSmaller false false

        let again, completeAgain =
            Buk.Compiler.LibraryCompilationMemo.workspaceQueries memo "build|fixture" large true

        Assert.True(obj.ReferenceEquals(first, again))
        Assert.Equal(Ok 1, body again)
        Assert.Equal(2, computed)
        completeAgain true false

[<Trait("Slice", "driver"); Trait("Category", "BodyReuse")>]
type BodyReuseDepthTests() =
    [<Fact>]
    member _.``a call chain thousands of bodies deep replays without nesting queries``() =
        let depth = 3000
        let text = StringBuilder("module Main;\n\n")

        for index = 0 to depth - 1 do
            text.Append($"func Step{index}(value: i32): i32 {{ return Step{index + 1}(value) + 0; }}\n")
            |> ignore

        text.Append($"func Step{depth}(value: i32): i32 {{ return value; }}\n\n")
        |> ignore

        text.Append("export func Main(): i32 { return Step0(42); }\n") |> ignore

        let pin =
            BodyReuseParity.package "body-reuse-chain" [ "src/main.buk", text.ToString() ]

        let steps: IncrementalParity.Step list =
            [ { Name = "chain-body-edit"
                Edits =
                  [ IncrementalParity.Replace(
                        "src/main.buk",
                        $"return Step{depth / 2 + 1}(value) + 0;",
                        $"return Step{depth / 2 + 1}(value) - 0;"
                    ) ]
                Regrant = false } ]

        let reports = BodyReuseParity.run pin steps
        Assert.Equal(Some 42, (fst reports.Head).Retained.Run |> Option.map (fun (exit, _, _) -> exit))
        Assert.Equal(1L, BodyReuseParity.counter reports[1] "bodies-bound")
        Assert.Equal(int64 (depth + 1), BodyReuseParity.counter reports[1] "bodies-replayed")

[<Trait("Slice", "driver"); Trait("Category", "BodyReuseScale")>]
type BodyReuseScaleTests() =

    // Spec T4.7 acceptance: the 50k `scale` program's one-body private edit (its leaf constant)
    // binds exactly that body through a retained context (the compile host's route), replays every
    // other body, and the edited build equals a clean build.
    [<Fact>]
    member _.``a one-body private edit of the 50k program binds one body``() =
        let root = Helpers.testArtifactRoot "body-reuse-50k"
        let program = Path.Combine(root, "program")

        let exit, output =
            BorrowMatrixTools.pwsh
                (TimeSpan.FromMinutes 5.0)
                [ BorrowMatrixTools.script "generate-scale.ps1"
                  "-Lines"
                  "50000"
                  "-Language"
                  "buk"
                  "-Seed"
                  "1"
                  "-Edits"
                  "1"
                  "-OutputDirectory"
                  program
                  "-StdRoot"
                  Path.Combine(Helpers.repositoryRoot AppContext.BaseDirectory, "lib") ]

        Assert.True((exit = 0), output)

        use description =
            System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(program, "scale.json")))

        let scale = description.RootElement
        let editPath = scale.GetProperty("editPath").GetString()
        let edit = scale.GetProperty("edits")[0]
        let before = File.ReadAllText(Path.Combine(program, editPath))

        let after =
            File.ReadAllText(Path.Combine(program, edit.GetProperty("replacement").GetString()))

        let manifest = Path.Combine(program, "buk.toml")
        let packages = Corpus.grantedPackages [ "Std.Kernel"; "Std.Platform" ]

        let pin: IncrementalParity.Pin =
            { Name = "body-reuse-50k"
              Root = root
              Manifest = manifest
              Grant =
                Some(fun () ->
                    Buk.Compiler.Service.grantResolvedAuthority manifest packages
                    |> Helpers.get
                    |> ignore)
              Run = Some { Arguments = [] } }

        let steps: IncrementalParity.Step list =
            [ { Name = "leaf-body-edit"
                Edits = [ IncrementalParity.Replace(editPath, before, after) ]
                Regrant = false } ]

        let reports = BodyReuseParity.run pin steps
        let functions = scale.GetProperty("functions").GetInt32()
        let edited = reports[1]

        Assert.Equal(
            Some(edit.GetProperty("expectedStdout").GetString()),
            (fst edited).Retained.Run |> Option.map (fun (_, text, _) -> text)
        )

        Assert.True(BodyReuseParity.counter reports.Head "bodies-bound" >= int64 functions)
        Assert.Equal(1L, BodyReuseParity.counter edited "bodies-bound")

        Assert.True(BodyReuseParity.counter edited "bodies-demanded" >= int64 functions)

        let timing (report: IncrementalParity.StepReport, counters: Map<string, int64>) =
            report.Step
            + ": "
            + (counters
               |> Seq.filter (fun pair -> pair.Key.StartsWith "ms:" || pair.Key.StartsWith "bodies-")
               |> Seq.map (fun pair -> $"{pair.Key}={pair.Value}")
               |> String.concat ",")

        // The phase times of each step, for the member's pricing record (indicative).
        File.WriteAllLines(Path.Combine(root, "body-reuse-50k-phases.txt"), List.map timing reports)

        // The first request also compiles the Std libraries from source (their bodies count too);
        // the edited request binds the root package only.
        Assert.Equal(
            BodyReuseParity.counter edited "bodies-demanded" - 1L,
            BodyReuseParity.counter edited "bodies-replayed"
        )
