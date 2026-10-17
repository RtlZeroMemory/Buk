// What this file is:
// Focused contract tests for explicit native failure propagation.
// What it does:
// Checks ordinary and callable call scopes, D12 Result transitions, explicit
// handling, canonical redundancy and independent closure bodies.
// Why and how:
// A small authenticated Kernel fixture uses the ordinary binder. Tests inspect
// admitted bodies and rejected source ranges without loading unmigrated Std.
namespace Buk.Tests

open Buk.Base
open Buk.Semantics
open Buk.Compiler
open System.IO
open System.Text
open Xunit

[<Trait("Slice", "semantics")>]
type TryMarkerTests() =
    let bind source =
        Helpers.bindKernelFixture
            (Helpers.semanticContext ())
            ("module Main; export union Never {} export union Result[T,E] { Ok(T), Err(E) } enum Error { Bad } "
             + source)

    let errors source =
        match bind source with
        | Error problems -> problems
        | Ok _ -> failwith "expected a rejected failure contract"

    [<Fact>]
    member _.``unmarked ordinary propagation names the failing call``() =
        let problems =
            errors
                "func Read(): i32 fails Error { fail .Bad; } func Forward(): i32 fails Error { return Read(); } export func Main(): i32 { return 42; }"

        let problem = Assert.Single problems
        Assert.Equal("SEM416", problem.Id)
        Assert.Contains("Read", problem.Message)
        Assert.True(problem.Range.IsSome)

    [<Fact>]
    member _.``one prefix covers nested calls while handling needs no prefix``() =
        bind
            "func Read(value: i32): i32 fails Error { return value; } func Add(left: i32, right: i32): i32 { return left + right; } func Forward(): i32 fails Error { return try Add(Read(20), Read(22)); } export func Main(): i32 { return Forward() catch { _ => 0, }; }"
        |> Helpers.get
        |> ignore

    [<Fact>]
    member _.``native call edge and Result reentry are distinct``() =
        let program =
            bind
                "func Read(): Result[i32,Error] fails Error { return .Ok(42); } func Once(): Result[i32,Error] fails Error { return try Read(); } func Twice(): i32 fails Error { return try (try Read()); } export func Main(): i32 { return Twice() catch { _ => 0, }; }"
            |> Helpers.get

        let once = program.Module.Functions |> List.find (fun value -> value.Name = "Once")

        let twice =
            program.Module.Functions |> List.find (fun value -> value.Name = "Twice")

        Assert.True(
            once.Body.Statements
            |> List.exists (function
                | BoundReturn(_, { Kind = BoundCall _ }, _) -> true
                | _ -> false)
        )

        Assert.True(
            twice.Body.Statements
            |> List.exists (function
                | BoundReturn(_, { Kind = BoundTryResult({ Kind = BoundCall _ }, _, _, _, _, _, _, _) }, _) -> true
                | _ -> false)
        )

    [<Fact>]
    member _.``catch handler calls are covered by the leading prefix``() =
        bind
            "func Read(): i32 fails Error { fail .Bad; } func Forward(): i32 fails Error { return try Read() catch { _ => Read(), }; } export func Main(): i32 { return Forward() catch { _ => 42, }; }"
        |> Helpers.get
        |> ignore

    [<Fact>]
    member _.``explicit fail is visible while its operand call still requires a marker``() =
        let problem =
            errors
                "func Make(): Error fails Error { return .Bad; } func Forward(): i32 fails Error { fail Make(); } export func Main(): i32 { return 42; }"
            |> Assert.Single

        Assert.Equal("SEM416", problem.Id)

        bind
            "func Forward(): i32 fails Error { fail .Bad; } export func Main(): i32 { return Forward() catch { _ => 42, }; }"
        |> Helpers.get
        |> ignore

    [<Fact>]
    member _.``Never substitution is infallible but an open template stays potentially failing``() =
        let program =
            bind
                "func Read[E](): i32 fails E { return 42; } func Forward[E](): i32 fails E { return try Read[E](); } export func Main(): i32 { return Read[Never](); }"
            |> Helpers.get

        Assert.DoesNotContain(program.Module.CanonicalFixCandidates, fun fix -> fix.Id = "CAN020")

    [<Fact>]
    member _.``redundant prefix is an admitted located canonical removal``() =
        let program =
            bind "func Read(): i32 { return 42; } export func Main(): i32 { return try Read(); }"
            |> Helpers.get

        let fix =
            program.Module.CanonicalFixCandidates
            |> List.filter (fun fix -> fix.Id = "CAN020")
            |> Assert.Single

        Assert.Equal("", fix.Replacement)
        Assert.True(fix.Range.Length > 0)

    [<Fact>]
    member _.``await try is rejected at the wrapper``() =
        let problems =
            errors "func Read(): i32 { return 42; } export func Main(): i32 { return await try Read(); }"

        Assert.Contains(problems, fun problem -> problem.Id = "SEM411")

    [<Fact>]
    member _.``a prefix outside a closure does not cover its body``() =
        let problems =
            errors
                "func Read(): i32 fails Error { fail .Bad; } func Apply(func action(): i32 fails Error): i32 fails Error { return try action(); } func Forward(): i32 fails Error { return try Apply(|| Read()); } export func Main(): i32 { return 42; }"

        Assert.Contains(problems, fun problem -> problem.Id = "SEM416" && problem.Message.Contains("Read"))

        bind
            "func Read(): i32 fails Error { return 42; } func Apply(func action(): i32 fails Error): i32 fails Error { return try action(); } func Forward(): i32 fails Error { return try Apply(|| try Read()); } export func Main(): i32 { return Forward() catch { _ => 0, }; }"
        |> Helpers.get
        |> ignore

    [<Fact>]
    member _.``attempt materializes the native call edge``() =
        bind
            "func Read(): i32 fails Error { fail .Bad; } export func Main(): i32 { let result: Result[i32,Error] = attempt Read(); return match result { .Ok(value) => value, .Err(_) => 42, }; }"
        |> Helpers.get
        |> ignore

    [<Fact>]
    member _.``rejected propagation repair precedes await and authenticates its source``() =
        let source =
            "module Main; export enum Error { Bad } export interface Reader { func Read(self): i32 fails Error suspends; } export func Forward[R](reader: R): i32 fails Error requires R: Reader { return await R.Read(reader); } export func Main(): i32 { return 42; }"

        let root = Helpers.tempSourcePackage source

        let report =
            Service.semanticReport "check" (Path.Combine(root, "buk.toml")) |> Helpers.get

        Assert.Contains(report.Diagnostics, fun diagnostic -> diagnostic.Id = "SEM416")

        let fix =
            report.Fixes |> List.filter (fun fix -> fix.Id = "CAN019") |> Assert.Single

        Assert.Equal(source.IndexOf("await R.Read", System.StringComparison.Ordinal), fix.Range.Start)
        Assert.Equal("try ", fix.Replacement)
        Assert.Equal("machine-applicable", fix.Applicability)

        let repaired =
            Service.applySemanticFix (Encoding.UTF8.GetBytes source) fix
            |> Helpers.get
            |> Encoding.UTF8.GetString

        Assert.Contains("try await R.Read(reader)", repaired)

        Assert.True(
            Service.applySemanticFix (Encoding.UTF8.GetBytes(source + " ")) fix
            |> Result.isError
        )

    [<Fact>]
    member _.``redundant prefix is a service warning with its removal``() =
        let root =
            Helpers.tempSourcePackage "module Main; export func Main(): i32 { return try 42; }"

        let report =
            Service.semanticReport "check" (Path.Combine(root, "buk.toml")) |> Helpers.get

        let warning =
            report.Diagnostics
            |> List.filter (fun diagnostic -> diagnostic.Id = "CAN020")
            |> Assert.Single

        Assert.Equal("warning", warning.Severity)
        Assert.Contains(report.Fixes, fun fix -> fix.Id = warning.Id && fix.Replacement = "")

    // `try for` (decision EI-TRY-FOR): the marker covers exactly the loop's own Next
    // edges. The countdown fails at its end unless its Next is declared infallible.
    static member private Countdown(failure: string) =
        "union Option[T] { None, Some(T) } struct Countdown { Remaining: i32; func Next(change self): Option[i32]"
        + failure
        + " { if self.Remaining <= 0 { return .None; } self.Remaining = self.Remaining - 1; return .Some(self.Remaining); } } "

    [<Fact>]
    member _.``try for covers the loop's Next edge and the unmarked loop is rejected at the loop``() =
        let marked =
            TryMarkerTests.Countdown " fails Error"
            + "func Sum(): i32 fails Error { var items = Countdown { Remaining: 3 }; var total = 0; try for value in items { total = total + value; } return total; } export func Main(): i32 { return Sum() catch { _ => 42, }; }"

        let program = bind marked |> Helpers.get
        Assert.DoesNotContain(program.Module.CanonicalFixCandidates, fun fix -> fix.Id = "CAN020")

        let unmarked = marked.Replace("try for", "for")
        let problem = errors unmarked |> Assert.Single
        Assert.Equal("SEM416", problem.Id)
        Assert.Contains("Next", problem.Message)

    [<Fact>]
    member _.``an unmarked failing loop gets the try for insertion``() =
        let source =
            "module Main; enum Error { Bad } "
            + TryMarkerTests.Countdown " fails Error"
            + "func Sum(): i32 fails Error { var items = Countdown { Remaining: 3 }; var total = 0; for value in items { total = total + value; } return total; } export func Main(): i32 { return Sum() catch { _ => 42, }; }"

        let root = Helpers.tempSourcePackage source

        let report =
            Service.semanticReport "check" (Path.Combine(root, "buk.toml")) |> Helpers.get

        Assert.Contains(report.Diagnostics, fun diagnostic -> diagnostic.Id = "SEM416")

        let fix =
            report.Fixes |> List.filter (fun fix -> fix.Id = "CAN019") |> Assert.Single

        Assert.Equal(source.IndexOf("for value in items", System.StringComparison.Ordinal), fix.Range.Start)
        Assert.Equal("machine-applicable", fix.Applicability)

        let repaired =
            Service.applySemanticFix (Encoding.UTF8.GetBytes source) fix
            |> Helpers.get
            |> Encoding.UTF8.GetString

        Assert.Contains("try for value in items", repaired)

    [<Fact>]
    member _.``try for over an infallible Next is a redundant located removal``() =
        let source =
            "module Main; "
            + TryMarkerTests.Countdown ""
            + "export func Main(): i32 { var items = Countdown { Remaining: 3 }; var total = 39; try for value in items { total = total + value; } return total; }"

        let root = Helpers.tempSourcePackage source

        let report =
            Service.semanticReport "check" (Path.Combine(root, "buk.toml")) |> Helpers.get

        let warning =
            report.Diagnostics
            |> List.filter (fun diagnostic -> diagnostic.Id = "CAN020")
            |> Assert.Single

        Assert.Equal("warning", warning.Severity)

        let fix =
            report.Fixes |> List.filter (fun fix -> fix.Id = "CAN020") |> Assert.Single

        Assert.Equal(source.IndexOf("try for", System.StringComparison.Ordinal), fix.Range.Start)
        Assert.Equal("try".Length, fix.Range.Length)

    [<Fact>]
    member _.``try for over an unknown generic failure is never redundant``() =
        let program =
            bind
                "union Option[T] { None, Some(T) } struct Countdown[E] { Remaining: i32; func Next(change self): Option[i32] fails E { if self.Remaining <= 0 { return .None; } self.Remaining = self.Remaining - 1; return .Some(self.Remaining); } } func Sum[E](): i32 fails E { var items = Countdown[E] { Remaining: 3 }; var total = 0; try for value in items { total = total + value; } return total; } export func Main(): i32 { return Sum[Never]() + 39; }"
            |> Helpers.get

        Assert.DoesNotContain(program.Module.CanonicalFixCandidates, fun fix -> fix.Id = "CAN020")

    [<Fact>]
    member _.``try for leaves body calls to their own markers``() =
        let problems =
            errors (
                TryMarkerTests.Countdown " fails Error"
                + "func Check(value: i32): i32 fails Error { return value; } func Sum(): i32 fails Error { var items = Countdown { Remaining: 3 }; var total = 0; try for value in items { total = total + Check(value); } return total; } export func Main(): i32 { return Sum() catch { _ => 42, }; }"
            )

        let problem = Assert.Single problems
        Assert.Equal("SEM416", problem.Id)
        Assert.Contains("Check", problem.Message)

    [<Fact>]
    member _.``try await for marks the awaited loop's Next edge``() =
        let marked =
            TryMarkerTests.Countdown " fails Error"
            + "func Sum(): i32 fails Error { var items = Countdown { Remaining: 3 }; var total = 0; try await for value in items { total = total + value; } return total; } export func Main(): i32 { return Sum() catch { _ => 42, }; }"

        bind marked |> Helpers.get |> ignore

        let problem = errors (marked.Replace("try await for", "await for")) |> Assert.Single
        Assert.Equal("SEM416", problem.Id)

    [<Fact>]
    member _.``a borrow relation diagnostic is not a try marker and gets no try fix``() =
        // Decision EI-SEM416: SEM410 keeps its landed borrow meaning; CAN019 keys on SEM416.
        // SEM410 is a defensive guard no source program reaches since B0-above (BP-R186); this
        // program, its former witness, is now the stated-relation SEM358.
        let root =
            Helpers.tempSourcePackage
                "module Main; view struct Pair { A: Span[u8]; B: MutableSpan[u8]; } opaque P: Pair; struct Impl { Arr: [u8; 2]; } func Make(change s: Impl, a: Span[u8]): P [relation result = .ExclusiveFrom(s)] { return P { Value: Pair { A: a, B: s.Arr.AsMutableSpan() } }; } export func Main(): i32 { var x: [u8; 2] = [42; 2]; var i = Impl { Arr: [1; 2] }; let p = Make(change i, x.AsSpan()); return 42; }"

        let report =
            Service.semanticReport "check" (Path.Combine(root, "buk.toml")) |> Helpers.get

        Assert.Contains(report.Diagnostics, fun diagnostic -> diagnostic.Id = "SEM358")
        Assert.DoesNotContain(report.Diagnostics, fun diagnostic -> diagnostic.Id = "SEM416")
        Assert.DoesNotContain(report.Fixes, fun fix -> fix.Id = "CAN019")

    // FR1 S1: the marker check (SEM416, repaired by CAN019) comes only where a `try` can
    // propagate. A body with no failure contract (a function, an infallible closure) can
    // only handle the call (SEM127); a defer or cleanup action may not fail at all, with or
    // without a contract (SEM168, FR2 R2-3). None of them is offered a `try` that cannot
    // repair it.
    [<Theory>]
    [<InlineData("func Run(): i32 { return Read(); }", "SEM127")>]
    [<InlineData("func Apply(func action(): i32): i32 { return action(); } func Run(): i32 { return Apply(|| Read()); }",
                 "SEM127")>]
    [<InlineData("func Run(): i32 { defer { let x = Read(); } return 42; }", "SEM168")>]
    [<InlineData("func Run(): i32 fails Error { defer { let x = Read(); } return 42; }", "SEM168")>]
    [<InlineData("@must_drop struct Res { @cleanup func Close(take self) { let x = Read(); } }", "SEM168")>]
    member _.``a call where try cannot propagate names the reachable repair and offers no try``
        (declarations: string, expected: string)
        =
        let root =
            Helpers.tempSourcePackage (
                "module Main; enum Error { Bad } func Read(): i32 fails Error { fail Error.Bad; } "
                + declarations
                + " export func Main(): i32 { return 42; }"
            )

        let report =
            Service.semanticReport "check" (Path.Combine(root, "buk.toml")) |> Helpers.get

        let problem = Assert.Single report.Diagnostics
        Assert.Equal(expected, problem.Id)
        Assert.DoesNotContain(report.Fixes, fun fix -> fix.Id = "CAN019")

    // FR1 S5: under a `try` that already covers a forwarding catch, CAN001 removes only the
    // catch suffix (a second marker would be redundant, CAN020); without one it marks the
    // operand. Either way a comment inside the removed catch text is kept, and the repaired
    // program is canonical.
    [<Theory>]
    [<InlineData("return try Read() /* kept */ catch { error => fail error, };")>]
    [<InlineData("return Read() /* kept */ catch { error => fail error, };")>]
    member _.``a forwarding catch is replaced by one marked propagation keeping its comments``(statement: string) =
        let source =
            "module Main; enum Error { Bad } func Read(): i32 fails Error { fail Error.Bad; } func Forward(): i32 fails Error { "
            + statement
            + " } export func Main(): i32 { return Forward() catch { _ => 42, }; }"

        let root = Helpers.tempSourcePackage source

        let report =
            Service.semanticReport "check" (Path.Combine(root, "buk.toml")) |> Helpers.get

        let fix =
            report.Fixes |> List.filter (fun fix -> fix.Id = "CAN001") |> Assert.Single

        let repaired =
            Service.applySemanticFix (Encoding.UTF8.GetBytes source) fix
            |> Helpers.get
            |> Encoding.UTF8.GetString

        Assert.Contains("{ return try Read() /* kept */; }", repaired)

        let again =
            Service.semanticReport "check" (Path.Combine(Helpers.tempSourcePackage repaired, "buk.toml"))
            |> Helpers.get

        Assert.Empty again.Diagnostics
        Assert.DoesNotContain(again.Fixes, fun fix -> fix.Id = "CAN001" || fix.Id = "CAN020")

    // FR1 E1 (TRY-MARKER-001 acceptance): an imported failing function requires `try` as a
    // local one does, with the dependency built from source and with a source-free consumer
    // of its published interface, including a call inside a value `if`. The marked twin
    // builds and runs.
    [<Fact; Trait("Category", "Projection"); Trait("Category", "Native")>]
    member _.``an imported failing call needs try from source and source-free``() =
        let unmarked =
            "module Main; import Probe.Lib.{Read, ReadError}; func Forward(): i32 fails ReadError { let value = if true { Read(false) } else { 0 }; return Read(false) + value; } export func Main(): i32 { let total = Forward() catch { _ => 0, }; return total - 42; }"

        let marked =
            unmarked
                .Replace("{ Read(false) }", "{ try Read(false) }")
                .Replace("return Read(false)", "return try Read(false)")

        let app = Helpers.tempKernelSourcePackage marked
        let root = Directory.GetParent(app).FullName
        let library = Path.Combine(root, "Lib")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "lib.buk")

        File.WriteAllText(
            librarySource,
            "module Probe.Lib; export enum ReadError { Missing } export func Read(flag: bool): i32 fails ReadError { if flag { fail ReadError.Missing; } return 42; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"probelib\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(app, "buk.toml")
        File.AppendAllText(manifest, "lib = { path = \"../Lib\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let markerRanges (diagnostics: (string * int) list) =
            let calls =
                [ unmarked.IndexOf("Read(false) }", System.StringComparison.Ordinal)
                  unmarked.IndexOf("Read(false) + value", System.StringComparison.Ordinal) ]

            Assert.Equal<(string * int) list>(calls |> List.map (fun start -> "SEM416", start), diagnostics)

        // Source-built dependency.
        File.WriteAllText(Path.Combine(app, "src", "main.buk"), unmarked)
        let report = Service.semanticReport "check" manifest |> Helpers.get

        report.Diagnostics
        |> List.map (fun diagnostic -> diagnostic.Id, diagnostic.Range |> Option.map _.Start |> Option.defaultValue -1)
        |> markerRanges

        // Source-free consumer: only the published interfaces remain.
        for path in librarySource :: Helpers.packageSourceFiles (Path.Combine(root, "Std.Kernel")) do
            File.Delete path

        let packages =
            [ "Buk.Std.Kernel"; "probelib" ]
            |> List.map (fun package ->
                StableKey.create package |> Helpers.get, Path.Combine(output, package + ".bki"), true)

        match
            Service.compilePublishedSourceFree
                (Buk.Project.Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 2)
                (Encoding.UTF8.GetBytes unmarked)
                packages
        with
        | Error(ConsumerDiagnostics diagnostics) ->
            diagnostics
            |> List.map (fun diagnostic ->
                diagnostic.Id, diagnostic.Range |> Option.map _.Start |> Option.defaultValue -1)
            |> markerRanges
        | Error failure -> failwithf "unexpected source-free failure: %A" failure
        | Ok _ -> failwith "a source-free unmarked imported failing call was admitted"

    // ERA1 FR2 R2-2: a bare `fails` body infers its contract, so an unmarked failing call in
    // it is SEM416 with the CAN019 `try` fix, also after the inference round rejected the
    // body (before R2-2 the final bind gave SEM127 with no fix).
    [<Theory>]
    [<InlineData("func Run(v: i32): i32 fails { return Read(v); }")>]
    [<InlineData("func Run(v: i32): i32 fails { let a = try Read(v); return Read(a); }")>]
    member _.``an unmarked call in an inferring body keeps the try fix``(declarations: string) =
        let source =
            "module Main; enum Error { Bad } func Read(v: i32): i32 fails Error { if v == 0 { fail Error.Bad; } return v; } "
            + declarations
            + " export func Main(): i32 { return 42; }"

        let root = Helpers.tempSourcePackage source

        let report =
            Service.semanticReport "check" (Path.Combine(root, "buk.toml")) |> Helpers.get

        let problem = Assert.Single report.Diagnostics
        Assert.Equal("SEM416", problem.Id)

        let fix =
            report.Fixes |> List.filter (fun fix -> fix.Id = "CAN019") |> Assert.Single

        let repaired =
            Service.applySemanticFix (Encoding.UTF8.GetBytes source) fix
            |> Helpers.get
            |> Encoding.UTF8.GetString

        let again =
            Service.semanticReport "check" (Path.Combine(Helpers.tempSourcePackage repaired, "buk.toml"))
            |> Helpers.get

        Assert.Empty again.Diagnostics
