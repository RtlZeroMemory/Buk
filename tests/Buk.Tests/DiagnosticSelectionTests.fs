// What this file is:
// Diagnostic selection tests for decision DS1 (PERF-IDENTITY-001 T4.4).
// What it does:
// Builds programs with MIR errors in several functions, or several problems in one function, and
// checks that the reported error is the canonical one (the first failing function by source
// position, the least point within a function), that inserting a declaration earlier leaves it
// unchanged, that the instantiation-limit report keeps its canonical request order, that the
// relation error order is numeric, not textual, and that the explicit renderings replacing
// reflective union text (NR1) are byte-identical.
// Why and how:
// Dense function IDs disagree with source order (a type method is numbered after every free
// function, a member file after the primary's free functions), so each fixture places the
// canonical error where list or ID order would pick another one. MIR reports one rejected
// function; its witnesses are what the user sees.
namespace Buk.Tests

open System
open System.IO
open Microsoft.FSharp.Reflection
open Buk.Base
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "mir"); Trait("Category", "DiagnosticSelection")>]
type DiagnosticSelectionTests() =
    static let executable =
        "[package]\nname = \"selection\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"

    static let prelude =
        "@move_only struct Cell { Value: i32; }\n"
        + "view struct Borrowed { Value: i32; }\n"
        + "func Borrow(cell: Cell): Borrowed [borrows(result, cell)] { return Borrowed { Value: cell.Value }; }\n"
        + "func Drop(take cell: Cell) { return; }\n"

    // A SEM202 body: `cell` moves while `first` still borrows it.
    static let conflict seed =
        $"var cell = Cell {{ Value: {seed} }}; let first = Borrow(cell); Drop(take cell); return first.Value;"

    static let build name (files: (string * string) list) =
        let root = Helpers.testArtifactRoot name
        let manifest = Path.Combine(root, "buk.toml")
        File.WriteAllText(manifest, executable)

        for relative, text in files do
            let path = Path.Combine(root, relative)
            Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
            File.WriteAllText(path, text)

        match Service.build manifest (Path.Combine(root, "out")) with
        | Error(UserDiagnostics diagnostics) ->
            let sources = Service.rootDiagnosticSource manifest
            diagnostics, sources
        | other -> failwithf "expected user diagnostics, got %s" (string (other |> Result.isOk))

    // The member path and text of the one reported diagnostic with `id`, and its local range.
    static let reported id (diagnostics: Diagnostic list, sources) =
        let value =
            diagnostics |> List.filter (fun value -> value.Id = id) |> List.exactlyOne

        let source =
            sources
            |> List.find (fun (source: DiagnosticSource) -> Some(Text.fileId source.Content) = value.FileId)

        source, value.Range.Value

    // True when the range lies inside the declaration that starts at `marker` and ends at the
    // next line that starts a declaration.
    static let within (text: string) (marker: string) (range: TextRange) =
        let start = text.IndexOf(marker, StringComparison.Ordinal)
        Assert.True(start >= 0, $"marker {marker} not found")
        let next = text.IndexOf("\nfunc ", start + 1, StringComparison.Ordinal)
        let finish = if next < 0 then text.Length else next
        range.Start >= start && range.Start < finish

    static let main body =
        "module Main;\n" + prelude + body + "export func Main(): i32 { return 0; }\n"

    // The type method is declared first, so it is the canonical first failing function; dense
    // IDs number every free function before it, so ID or list order picked `Late`.
    static let methodFirst =
        "struct Holder { Seed: i32;\n  func Early(self): i32 { "
        + conflict "self.Seed"
        + " }\n}\n"
        + "func Late(): i32 { "
        + conflict "2"
        + " }\n"

    static let growing =
        "struct Holder[T] { V: T; }\n"
        + "func Ping[T](take value: T, n: i32): i32 { if n == 0 { return 0; } let next = n - 1; return Pong(Holder { V: value }, next); }\n"
        + "func Pong[T](take value: T, n: i32): i32 { if n == 0 { return 0; } let next = n - 1; return Ping(take value, next); }\n"

    static let growthSite name (roots: string) =
        let text = "module Main;\n" + growing + roots
        let source, range = build name [ "src/main.buk", text ] |> reported "SEM385"
        let content = Text.content source.Content
        let line = content.Substring(0, range.Start).Split('\n').Length
        $"{line}:{content.Substring(range.Start, 5)}"

    [<Fact>]
    member _.``the first failing function is the first in source order, not in ID order``() =
        let source, range =
            build "selection-method" [ "src/main.buk", main methodFirst ]
            |> reported "SEM202"

        let text = Text.content source.Content
        Assert.True(within text "func Early" range, $"reported at {range.Start}")

    [<Fact>]
    member _.``inserting a declaration earlier leaves the reported error unchanged``() =
        let before =
            build "selection-insert-a" [ "src/main.buk", main methodFirst ]
            |> reported "SEM202"

        let inserted =
            "func Extra(value: i32): i32 { return value; }\n"
            + "struct Other { Value: i32; func Get(self): i32 { return self.Value; } }\n"
            + methodFirst

        let after =
            build "selection-insert-b" [ "src/main.buk", main inserted ]
            |> reported "SEM202"

        let textBefore = Text.content (fst before).Content
        let textAfter = Text.content (fst after).Content

        let line (text: string) (range: TextRange) =
            text.Substring(range.Start, range.Length)

        Assert.Equal(line textBefore (snd before), line textAfter (snd after))
        Assert.True(within textAfter "func Early" (snd after))

    // `src/a.buk` precedes `src/main.buk` in the package source space; the primary file's free
    // function is numbered before the member file's type method.
    [<Fact>]
    member _.``a member file that sorts first reports first``() =
        let member' =
            "module App.First;\n"
            + prelude
            + "internal struct Holder { Seed: i32;\n  func Early(self): i32 { "
            + conflict "self.Seed"
            + " }\n}\n"

        let primary =
            "module Main;\nimport App.First.{Holder};\n"
            + "@move_only struct Cell { Value: i32; }\n"
            + "view struct Borrowed { Value: i32; }\n"
            + "func Borrow(cell: Cell): Borrowed [borrows(result, cell)] { return Borrowed { Value: cell.Value }; }\n"
            + "func Drop(take cell: Cell) { return; }\n"
            + "func Late(): i32 { "
            + conflict "2"
            + " }\n"
            + "export func Main(): i32 { return 0; }\n"

        let source, range =
            build "selection-members" [ "src/main.buk", primary; "src/a.buk", member' ]
            |> reported "SEM202"

        Assert.EndsWith("a.buk", source.SourceFile)
        Assert.True(within (Text.content source.Content) "func Early" range)

    // The relation solver's error order is an explicit key (point, case, then numeric
    // identities); the old reflective text order put `PointId 10` before `PointId 9`.
    [<Fact>]
    member _.``relation errors order by point number, not by text``() =
        let loan = LoanId.create 1
        let other = LoanId.create 2
        let nine = ConflictingLoans(PointId.create 9, loan, other)
        let ten = ConflictingLoans(PointId.create 10, loan, other)
        Assert.True(compare (string nine) (string ten) > 0)
        Assert.True(RelationError.compare nine ten < 0)
        Assert.True(RelationError.compare (InvalidPoint(PointId.create 3)) nine < 0)
        Assert.Equal(0, RelationError.compare ten ten)

    // SEM385 follows canonical request order (R34): requesting bodies in declaration-phase
    // order (free functions before type members), then syntax order, breadth first, one report
    // per cycle. The reported site is the request inside the cycle that crosses the limit (line
    // 4, `Pong`'s call of `Ping`), the same whichever body, free function or type member, enters
    // the cycle first.
    [<Fact>]
    member _.``instantiation growth is reported at one site whatever body enters the cycle``() =
        let mainOnly =
            growthSite "selection-growth-main" "export func Main(): i32 { return Ping(1, 3) + 42; }\n"

        let memberFirst =
            growthSite
                "selection-growth-member"
                ("struct Starter { Seed: i32; func Run(self): i32 { return Pong(self.Seed, 3); } }\n"
                 + "export func Main(): i32 { return Ping(1, 3) + 42; }\n")

        let freeFirst =
            growthSite
                "selection-growth-free"
                ("func Run(): i32 { return Pong(1, 3); }\n"
                 + "export func Main(): i32 { return Ping(1, 3) + 42; }\n")

        Assert.Equal("4:Ping(", mainOnly)
        Assert.Equal(mainOnly, memberFirst)
        Assert.Equal(mainOnly, freeFirst)

    // The recovery keeps the rule at the least point, and at one point the least rule rank,
    // whatever order the producers record them in (R42); it never keeps the last one.
    [<Fact>]
    member _.``recovery rules keep the least point and rule rank in either order``() =
        let violation rule index =
            { Rule = rule
              FunctionId = FunctionId.create 1
              Location = Some(BlockId.create 0, index)
              SourceLocal = None }

        let kept (first: MirRuleViolation) (second: MirRuleViolation) =
            let state = RecoveryProblem.create MirDiagnosticOrder.unmapped
            RecoveryProblem.setRule state first "first"
            RecoveryProblem.setRule state second "second"
            state.Rule

        let early = violation (BorrowedResultEscape BorrowEscapeWitness.unnamed) 2
        let late = violation (SharedTokenWrite SharedTokenSource.LookParameter) 5
        Assert.Equal(Some early, kept early late)
        Assert.Equal(Some early, kept late early)

        let write = violation (SharedTokenWrite SharedTokenSource.LookParameter) 2
        Assert.Equal(Some write, kept write early)
        Assert.Equal(Some write, kept early write)

    // A loop's exit block is numbered before the blocks of its body, so block numbering and source
    // order disagree; a point's key follows its block's source position (plan §10.5 T4.4).
    [<Fact>]
    member _.``point keys follow block source position, not block numbering``() =
        let source =
            "module Main;\nfunc F(n: i32): i32 {\n  var total = 0;\n  var i = 0;\n  while i < n {\n    if i == 2 { total = total + 1; }\n    i = i + 1;\n  }\n  let after = total + 3;\n  return after;\n}\nexport func Main(): i32 { return 42; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let body =
            (MirLowering.lower builtins hir
             |> MirSummaryScheduler.produceWithWork ignore builtins)
                .Body

        let id =
            (Hir.value hir).Bodies |> List.find (fun row -> row.Name = "F") |> _.FunctionId

        let function' = body.Functions |> List.find (fun row -> row.FunctionId = id)

        // The block whose first located instruction lies in [from, until).
        let blockAt (from: string) (until: string) =
            let start = source.IndexOf(from, StringComparison.Ordinal)
            let finish = source.IndexOf(until, start, StringComparison.Ordinal)

            body.SourcePoints
            |> List.filter (fun point -> point.FunctionId = id)
            |> List.groupBy _.BlockId
            |> List.map (fun (block, points) -> block, (points |> List.minBy _.Index).Origin.Start)
            |> List.filter (fun (_, position) -> position >= start && position < finish)
            |> List.map fst
            |> List.head

        let inner = blockAt "total = total + 1" "i = i + 1"
        let tail = blockAt "let after" "return after"
        Assert.True(BlockId.value tail < BlockId.value inner, "the fixture needs numbering against source order")

        let order = MirDiagnosticOrder.pointOrder body function'

        Assert.True(
            compare (MirDiagnosticOrder.pointKey order (inner, 0)) (MirDiagnosticOrder.pointKey order (tail, 0)) < 0
        )

        let sorted =
            MirDiagnosticOrder.sortBlocks order function'.Blocks
            |> List.map _.Id
            |> List.filter (fun block -> block = inner || block = tail)

        Assert.Equal<BlockId list>([ inner; tail ], sorted)

    // Template instances share their template's origin, so DS1's function order cannot tell them
    // apart by position; their `MirFunction.StableKey` text does (R32), whatever the list order.
    [<Fact>]
    member _.``functions with one origin order by stable key, not by list order``() =
        let bound =
            Helpers.bind
                "module Main; func Keep[T](value: T): T requires T: Copy { return value; } export func Main(): i32 { let a = Keep(42); let b = Keep(true); return a; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let body =
            (MirLowering.lower builtins hir
             |> MirSummaryScheduler.produceWithWork ignore builtins)
                .Body

        let template = body.FunctionTemplates |> List.exactlyOne |> _.Function
        Assert.True(body.FunctionApplications.Length >= 2)

        // One candidate per instance: the template's body under the instance's identity and key.
        let instances =
            body.FunctionApplications
            |> List.map (fun application ->
                { template with
                    FunctionId = application.FunctionId
                    StableKey = application.StableKey })

        let keys (functions: MirFunction list) =
            functions |> List.map (fun function' -> FunctionKeys.text function'.StableKey)

        let expected =
            keys instances
            |> List.sortWith (fun left right -> String.CompareOrdinal(left, right))

        Assert.Equal(expected.Length, (List.distinct expected).Length)

        for candidates in [ instances; List.rev instances ] do
            Assert.Equal<string list>(expected, MirDiagnosticOrder.sortFunctions body id candidates |> keys)

    // Two conflicts on the loop's `row` while `seen` borrows it (the reassignment's move and the
    // iteration's scope end): the solver's errors are taken in point order (BorrowSolve.inPointOrder),
    // which names the move; the solver's own point-number order named the scope end.
    [<Fact>]
    member _.``the solver's first witness is the least point``() =
        let text =
            "module Main;\nexport func Main(in storage: Allocator): i32\n{\n"
            + "    let first = OwnedArray[u8].Create(1, |j| 0) catch { _ => trap, };\n"
            + "    var seen = first.AsSpan();\n    var i = 0;\n    while i < 2\n    {\n"
            + "        let row = OwnedArray[u8].Create(4, |j| 1) catch { _ => trap, };\n"
            + "        seen = row.AsSpan();\n        i = i + 1;\n    }\n"
            + "    if seen.Count() == 4 { return 42; }\n    return 1;\n}\n"

        let diagnostics, _ = build "selection-solver-witness" [ "src/main.buk", text ]
        let conflict = diagnostics |> List.find (fun value -> value.Id = "SEM202")
        Assert.Contains("is moved here while 'seen'", conflict.Message)

    // SEM150 (AUDIT E4): one request syntax reaches two obligation-carrying applications of a
    // recursive template; the report names the least by displayed type, whichever field (and so
    // whichever type number) requests it first.
    [<Theory>]
    [<InlineData("Zed, Alpha")>]
    [<InlineData("Alpha, Zed")>]
    member _.``recursive storage reports the least displayed application at one syntax``(arguments: string) =
        let text =
            "module Main;\n"
            + "@must_drop struct Zed { Id: i32; @cleanup func Close(take self) { return; } }\n"
            + "@must_drop struct Alpha { Id: i32; @cleanup func Close(take self) { return; } }\n"
            + "struct Tree[T] { Value: T; Kids: List[Tree[T]]; }\n"
            + "struct Pair[A, B] { Left: Tree[A]; Right: Tree[B]; }\n"
            + $"struct Forest {{ Both: Pair[{arguments}]; }}\n"
            + "export func Main(): i32 { return 42; }\n"

        let diagnostics, _ = build "selection-sem150" [ "src/main.buk", text ]
        let reports = diagnostics |> List.filter (fun value -> value.Id = "SEM150")
        let report = Assert.Single reports
        Assert.Contains("'Tree[Alpha]'", report.Message)

    // AUDIT F2 (R60): `facts borrow` names each boundary by its source name; the relation text
    // never shows a dense function ID.
    [<Fact>]
    member _.``borrow facts name functions by their source name``() =
        let root = Helpers.testArtifactRoot "selection-borrow-facts"
        let manifest = Path.Combine(root, "buk.toml")
        File.WriteAllText(manifest, executable)
        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main;\nstruct Cell { Value: i32; }\n"
            + "func Lend(values: Span[Cell]): Span[Cell] { return values.Prefix(1); }\n"
            + "export func Main(): i32 { return 42; }\n"
        )

        let report = Service.semanticReport "borrow" manifest |> Helpers.get

        let relations =
            report.Facts
            |> List.collect _.Properties
            |> List.filter (fst >> (=) "normalized-relation")
            |> List.map snd

        Assert.Empty report.Diagnostics
        Assert.NotEmpty relations
        Assert.Contains(relations, fun text -> text.StartsWith("function Lend\n", StringComparison.Ordinal))
        Assert.DoesNotContain(relations, fun text -> text.Contains("FunctionId", StringComparison.Ordinal))
        // R68: relations render through RelationAtom, never as reflective union text.
        Assert.Contains(
            relations,
            fun text -> text.Contains("normalized truth:\n  shared|o|p0", StringComparison.Ordinal)
        )

        Assert.DoesNotContain(relations, fun text -> text.Contains("SharedBorrow", StringComparison.Ordinal))

// NR1 replacements of reflective union text in identities and user diagnostics
// (PERF-IDENTITY-001 R35, R60): each explicit rendering is byte-identical to the reflective text
// it replaces, for every case, so no stable key or message changes.
[<Trait("Slice", "semantics"); Trait("Category", "DiagnosticSelection")>]
type ReflectionTextTests() =
    static let cases (union: Type) =
        FSharpType.GetUnionCases union
        |> Array.map (fun case -> FSharpValue.MakeUnion(case, [||]))
        |> List.ofArray

    [<Fact>]
    member _.``callable identities name passing modes as before``() =
        let modes = cases typeof<PassingMode> |> List.map unbox<PassingMode>
        Assert.Equal(3, modes.Length)

        for mode in modes do
            Assert.Equal(string mode, StableIdentity.passingModeName mode)

    [<Fact>]
    member _.``access contract errors name the access kind as before``() =
        let kinds = cases typeof<BoundaryAccessKind> |> List.map unbox<BoundaryAccessKind>
        Assert.Equal(5, kinds.Length)

        for kind in kinds do
            Assert.Equal(kind.ToString().Substring(6).ToLowerInvariant(), SignatureBinding.accessKindName kind)
