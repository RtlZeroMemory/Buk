// What this file is:
// Focused regression tests for BORROW-DIAGNOSTICS-001.
// What it does:
// Pins diagnostic owners, authentic user spans, related witnesses and conditional advice.
// Why and how:
// The same small matrix inputs supply negatives and executed valid neighbors. Published
// consumers remove producer sources before import, so a source-path result cannot stand
// in for artifact-only origin evidence.
namespace Buk.Tests

open System
open System.IO
open Buk.Base
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Xunit

[<Trait("Slice", "borrow")>]
type BorrowDiagnosticTests() =
    let repository = Helpers.repositoryRoot AppContext.BaseDirectory

    let read relative =
        File.ReadAllText(Path.Combine(repository, relative))

    let case name =
        read ("tests/borrow-matrix/diagnostics/" + name + ".buk")

    let build (source: string) =
        let dependencies =
            if source.Contains("// deps: Std.Kernel") || source.Contains("import Std.Kernel") then
                [ "Std.Kernel" ]
            else
                []

        CapsuleChains.build [] source dependencies (if dependencies.IsEmpty then [] else [ "Buk.Std.Kernel" ])
        |> fun (_, _, result) -> result

    let rejected source =
        match build source with
        | Error(Helpers.Diagnosed diagnostics) -> diagnostics
        | Error failure -> failwithf "expected source diagnostics, got %A" failure
        | Ok _ -> failwith "negative built successfully"

    let diagnostic id (diagnostics: Diagnostic list) =
        let value = diagnostics |> List.find (fun value -> value.Id = id)
        Assert.Equal(Semantic, value.Category)
        Assert.True(value.FileId.IsSome)
        Assert.True(value.Range.IsSome)
        Assert.True(value.Range.Value.Start > 0 && value.Range.Value.Length > 0)
        value

    let span (source: string) (range: TextRange) =
        source.Substring(range.Start, range.Length)

    let primary source (value: Diagnostic) = span source value.Range.Value

    let related source (marker: string) (value: Diagnostic) =
        Assert.Contains(value.Related, fun note -> (span source note.Span).Contains(marker, StringComparison.Ordinal))

    [<Theory;
      InlineData("change-expression-consumes", "SEM207", "Drop");
      InlineData("change-block-consumes", "SEM207", "}");
      InlineData("take-look-noncopy", "SEM207", "take t");
      InlineData("take-then-look-current", "SEM125", "t")>]
    member _.``invalid closure and retirement source stays ahead of invariants``
        (name: string, id: string, marker: string)
        =
        let source = case name
        let diagnostics = rejected source
        let value = diagnostic id diagnostics
        Assert.Contains(marker, primary source value)
        Assert.DoesNotContain(diagnostics, fun value -> value.Category = Invariant)

    [<Theory;
      InlineData("change-block-restores");
      InlineData("take-owned-noncopy");
      InlineData("take-look-copy");
      InlineData("inferred-look-copy");
      InlineData("change-expression-copy");
      InlineData("look-then-take-copy");
      InlineData("argument-transient-hoisted");
      InlineData("argument-field-snapshot");
      InlineData("argument-generic-copy-bound");
      InlineData("cleanup-requirement-satisfied");
      InlineData("defer-safe-neighbor");
      InlineData("live-borrows-ended");
      InlineData("fail-ceiling-input-payload-stated")>]
    member _.``diagnostic repair valid neighbors execute``(name: string) =
        let artifact = case name |> build |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    // BP-R245 F4 (FAIL-EXIT1): under the owned-payload ceiling a payload from an input is the
    // ceiling's violation at the fail, whose advice names the failure facts that state it.
    [<Fact>]
    member _.``an input payload under the empty failure ceiling is SEM358 with the failure facts as advice``() =
        let source = case "fail-ceiling-input-payload"
        let diagnostics = rejected source
        let value = diagnostic "SEM358" diagnostics
        Assert.Contains("fail t", primary source value)
        Assert.DoesNotContain(diagnostics, fun value -> value.Id = "SEM351")
        // Nothing is stated: the text names the owned-payload ceiling (C9, rev-final-s2 r2 N2).
        Assert.Equal(
            "this fail in 'F' fails with a borrowed value, but 'F' states no failure relation, so its failure payload must be owned",
            value.Message
        )

        let advice = String.concat " " value.Notes
        Assert.Contains("borrows(failure, <source>), backed_by(failure, <source>)", advice)

    [<Theory;
      InlineData("argument-carried", "F(r, change a)", false, false, false);
      InlineData("argument-created", "F(a.AsSpan(), change a)", false, false, false);
      InlineData("argument-transient", "F(change t, Read(change t))", true, false, false);
      InlineData("argument-generic-copy-hint", "f(y, change y)", false, true, false);
      InlineData("argument-transient-created", "F(change a, Borrow(change a))", false, false, false);
      InlineData("argument-transient-created-hoisted", "F(change a, s)", false, false, false);
      InlineData("argument-whole-capture", "F(change pair.Left, || pair.Right)", false, false, true)>]
    member _.``argument advice describes the actual conflicting authority``
        (name: string, call: string, hoist: bool, copy: bool, capture: bool)
        =
        let source = case name
        let value = rejected source |> diagnostic "SEM125"
        Assert.Contains(call, primary source value)
        let advice = String.concat " " value.Notes
        Assert.Equal(hoist, advice.Contains("earlier statement", StringComparison.Ordinal))
        Assert.Equal(copy, advice.Contains("Copy bound", StringComparison.Ordinal))
        Assert.Equal(capture, advice.Contains("whole root", StringComparison.Ordinal))
        Assert.DoesNotContain("does not yet report", advice)

    [<Fact>]
    member _.``implicit cleanup requirement is located at the requesting type``() =
        let source = case "cleanup-missing-requirement"
        let value = rejected source |> diagnostic "SEM095"
        Assert.Contains("Resource[i32]", primary source value)
        Assert.Contains("implicit cleanup", value.Message)
        Assert.Contains("Gate", value.Message)
        related source "Close" value
        Assert.DoesNotContain("Copy", String.concat " " value.Notes)

    [<Fact>]
    member _.``MustDrop is generic permission rather than an exact cleanup witness``() =
        let source = read "tests/borrow-matrix/g3c/mixed-bounds-wrong-param.buk"
        let value = rejected source |> diagnostic "SEM095"
        Assert.Contains("Keep(", primary source value)
        Assert.Contains("requires U: MustDrop", value.Message)
        Assert.Contains("does not prove an exact @cleanup", String.concat " " value.Notes)
        related source "Keep" value

    [<Fact>]
    member _.``cleanup panic reports its operation``() =
        let source = case "cleanup-operation-panic"
        let values = rejected source |> List.filter (fun value -> value.Id = "SEM168")

        let value =
            values |> List.exactlyOne |> (fun value -> diagnostic "SEM168" [ value ])

        Assert.Contains("panic", primary source value)
        Assert.Contains("may panic", value.Message)

    [<Fact>]
    member _.``SmallList cleanup insertion names only its canonical effects``() =
        let source = case "cleanup-smalllist-operation"

        let value =
            rejected source
            |> List.filter (fun value -> value.Id = "SEM168")
            |> List.exactlyOne

        diagnostic "SEM168" [ value ] |> ignore
        Assert.Contains("xs.Add(1)", primary source value)
        Assert.Contains("SmallList insertion", value.Message)
        Assert.Contains("lacks a compiler proof of noalloc", value.Message)
        Assert.DoesNotContain("may allocate", value.Message)
        Assert.DoesNotContain("panic", value.Message)

    [<Fact>]
    member _.``generic callable keeps retention distinct from its unknown result``() =
        let source = case "contract-generic-retention"

        let value =
            rejected source
            |> List.filter (fun value -> value.Id = "SEM359")
            |> List.exactlyOne

        diagnostic "SEM359" [ value ] |> ignore
        Assert.Contains("retains", value.Message)
        Assert.Contains("'item'", value.Message)
        Assert.DoesNotContain("result relation", value.Message)
        Assert.Contains("|sink, item, value|", primary source value)
        related source "sink.AddReserved(item)" value

    [<Fact>]
    member _.``nested defer preserves distinct causes once each``() =
        let source = case "defer-nested-distinct"
        let values = rejected source |> List.filter (fun value -> value.Id = "SEM168")
        Assert.Equal(2, values.Length)
        Assert.Equal(2, values |> List.map _.Range |> List.distinct |> List.length)

        Assert.Contains(
            values,
            fun value -> (primary source value).Contains("trap") && value.Message.Contains("may trap")
        )

        Assert.Contains(
            values,
            fun value -> (primary source value).Contains("panic") && value.Message.Contains("may panic")
        )

    [<Theory;
      InlineData("tests/borrow-matrix/g2b1/wc07-generic-independent-borrowing-next.buk",
                 "SEM356",
                 "result relation",
                 "self",
                 "Next",
                 "");
      InlineData("tests/borrow-matrix/m7/i2-conformance-retains-unstated.buk", "SEM356", "retains", "s", "Keep", "");
      InlineData("tests/borrow-matrix/g2b1/generic-member-exceeds-access-ceiling.buk",
                 "SEM356",
                 "access ceiling",
                 "state",
                 "Bump",
                 "");
      InlineData("tests/corpus/fail/relations/refine-wider-to-narrower.buk",
                 "SEM359",
                 "result relation",
                 "right",
                 "Pick",
                 "let narrow: OnlyLeft = Pick");
      InlineData("tests/corpus/fail/memory-safety/carried-loan-callable-retains-unstated.buk",
                 "SEM359",
                 "retains",
                 "s",
                 "Push",
                 "Apply(change l, Push, a.AsSpan())");
      InlineData("tests/corpus/fail/relations/access-callable-coercion-exceeds.buk",
                 "SEM359",
                 "access ceiling",
                 "c",
                 "Both",
                 "Apply(change c, Both)")>]
    member _.``refinement names its contract dimension and source input``
        (path: string, id: string, dimension: string, input: string, target: string, coercion: string)
        =
        let source = read path

        let _, _, result =
            CapsuleChains.build [] source [ "Std.Kernel" ] [ "Buk.Std.Kernel" ]

        let values =
            match result with
            | Error(Helpers.Diagnosed diagnostics) -> diagnostics
            | other -> failwithf "expected %s, got %A" id other

        let value =
            values
            |> List.filter (fun value -> value.Id = id)
            |> List.exactlyOne
            |> (fun value -> diagnostic id [ value ])

        let declaration = "func " + target + "("

        if id = "SEM356" then
            Assert.Equal(source.LastIndexOf(declaration, StringComparison.Ordinal), value.Range.Value.Start)
            Assert.Contains(declaration, primary source value)
        else
            let start = source.LastIndexOf(coercion, StringComparison.Ordinal)
            Assert.InRange(value.Range.Value.Start, start, start + coercion.Length - 1)
            Assert.Contains(target, primary source value)

        Assert.Contains(dimension, value.Message)
        Assert.Contains("'" + input + "'", value.Message)
        Assert.DoesNotContain("parameter[", value.Message)
        Assert.DoesNotContain("function#", value.Message)

        Assert.Contains(
            value.Related,
            fun note ->
                note.Label.Contains("supplied implementation")
                && note.Span.Start = source.LastIndexOf(declaration, StringComparison.Ordinal)
                && (span source note.Span).Contains(declaration)
        )

        if id = "SEM356" then
            Assert.Contains(
                value.Related,
                fun note ->
                    note.Label.Contains("interface contract")
                    && note.Span.Start = source.IndexOf(declaration, StringComparison.Ordinal)
                    && (span source note.Span).Contains(declaration)
            )

    [<Fact>]
    member _.``move conflict retains both live borrower witnesses``() =
        let source = case "live-borrows-move"
        let values = rejected source |> List.filter (fun value -> value.Id = "SEM202")
        let value = values |> List.exactlyOne
        Assert.Contains("is moved", value.Message)
        related source "first" value
        related source "second" value

    [<Theory;
      InlineData("dg01-duplicate-sem202.buk", "is changed");
      InlineData("d06-read-conflict-wording.buk", "is read")>]
    member _.``borrow conflict wording and dedup retain a located rejection``(name: string, wording: string) =
        let source = read ("roadmap/assessments/borrow-backlog-2026-09-probes/" + name)

        let _, _, result =
            CapsuleChains.build [] source [ "Std.Kernel" ] [ "Buk.Std.Kernel" ]

        match result with
        | Error(Helpers.Diagnosed diagnostics) ->
            let value =
                diagnostics |> List.filter (fun value -> value.Id = "SEM202") |> List.exactlyOne

            diagnostic "SEM202" [ value ] |> ignore
            Assert.Contains(wording, value.Message)
            related source "a" value
            Assert.Contains(value.Related, fun note -> note.Label.Contains("used later"))
            Assert.DoesNotContain(value.Related, fun note -> note.Label.Contains("'a' also borrows 'a'"))
        | other -> failwithf "expected live borrow rejection: %A" other

    [<Fact>]
    member _.``generic element downgrade relates the original holder``() =
        let source = read "tests/borrow-matrix/m8/g-generic-container-element-downgrade.buk"
        let value = rejected source |> diagnostic "SEM202"
        Assert.Contains("write authority", value.Message)
        related source "xs" value
        Assert.DoesNotContain("does not yet report", String.concat " " value.Notes)

    [<Fact>]
    member _.``unknown source spans preserve distinct semantic places``() =
        let source = case "live-borrows-move"
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let generic = Pipeline.lower builtins hir

        match Pipeline.instantiate generic with
        | Error(SourceViolation violation) ->
            let located = Pipeline.locateSourceViolation generic violation
            let first = located.LocatedBorrows.Head

            let unnamed =
                { first with
                    BorrowOrigins =
                        { first.BorrowOrigins with
                            SourceOrigin = None } }

            let other =
                { unnamed with
                    Borrow =
                        { unnamed.Borrow with
                            Source =
                                { unnamed.Borrow.Source with
                                    Root = LocalId.create 99999 } } }

            let diagnostics =
                MirSourceDiagnostics.violationDiagnostics
                    (Helpers.source source)
                    { LocatedBorrows = [ unnamed; unnamed; other ]
                      LocatedSuspensions = []
                      LocatedRules = [] }

            Assert.Equal(2, diagnostics.Length)
        | _ -> failwith "the fixture did not reach the borrow conflict"

    [<Theory;
      InlineData("fail/borrow-fix-g4b2b5/g4b2b5-ba10-alias-case-same-payload-twice.buk", 1);
      InlineData("fail/memory-safety/g4b-y14-option-in-struct-drop-read.buk", 2);
      InlineData("fail/memory-safety/exclusive-subslice-span-write.buk", 1)>]
    member _.``repeated borrow witnesses retain the existing source causes``(path: string, expected: int) =
        let source = read ("tests/corpus/" + path)

        let _, _, result =
            CapsuleChains.build [] source [ "Std.Kernel"; "Std.Memory" ] [ "Buk.Std.Kernel" ]

        match result with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.Equal(expected, diagnostics |> List.filter (fun value -> value.Id = "SEM202") |> List.length)
        | other -> failwithf "expected borrow source diagnostics, got %A" other

    [<Fact>]
    member _.``source-free generic conformance locates the genuine consumer contract``() =
        let folder = "tests/borrow-matrix/g2b1/sf-imported-generic-struct-independent/"

        let library =
            CapsuleChains.library "diagnostic-contract-lib" [] (read (folder + "lib.buk"))

        let good =
            "module Main; import Lib.{Cursor}; export func Main(): i32 { return 42; }"

        let root, output, built = CapsuleChains.build [ library ] good [ library.Name ] []
        let artifact = built |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        CapsuleChains.deleteSources root [ library ]
        let bad = read (folder + "main.buk")

        match CapsuleChains.sourceFree output [ library.Name, true ] bad with
        | Error(ConsumerDiagnostics diagnostics) ->
            let value = diagnostic "SEM356" diagnostics
            let declaration = "func Next(change self)"
            Assert.Equal(bad.IndexOf(declaration, StringComparison.Ordinal), value.Range.Value.Start)
            Assert.Contains(declaration, primary bad value)

            Assert.Contains(
                value.Related,
                fun note ->
                    note.Label.Contains("interface contract")
                    && (span bad note.Span).Contains(declaration)
            )

            Assert.DoesNotContain("does not yet report", String.concat " " value.Notes)
        | other -> failwithf "expected consumer conformance rejection: %A" other

    // DIAG-003 items 9-11: SEM350, SEM351 and SEM352 name the value, the destination and the
    // owner from their producers' locals. SEM352 is no longer reachable from source (the binder's
    // SEM173 rejects first), so its rendering is pinned on a located violation.
    [<Theory; InlineData("crossing"); InlineData("escape-into"); InlineData("escape-return"); InlineData("take-owner")>]
    member _.``rule diagnostics name their value, destination and owner``(shape: string) =
        let source =
            "module Main;
func Work(take owner: Cell, change holder: Holder, value: Span[u8]) { return; }
"

        let at (marker: string) =
            Some(TextRange.create (source.IndexOf(marker, StringComparison.Ordinal)) marker.Length)

        let rule, sourceLocal, target, valueOrigin =
            match shape with
            | "crossing" -> UnprovenCrossingRequirement SendRequired, at "value: Span[u8]", None, None
            | "escape-into" ->
                BorrowedResultEscape
                    { Value = Some(LocalId.create 2)
                      Destination = EscapesIntoPlace(LocalId.create 1) },
                at "value: Span[u8]",
                at "holder: Holder",
                at "value: Span[u8]"
            | "escape-return" ->
                BorrowedResultEscape
                    { Value = None
                      Destination = EscapesByReturn },
                at "value: Span[u8]",
                None,
                None
            | _ -> FallibleTakeOwnerEscape, at "owner: Cell", None, None

        let violation: SourcedRuleViolation =
            { Violation =
                { Rule = rule
                  FunctionId = FunctionId.create 1
                  Location = None
                  SourceLocal = None }
              PointOrigin = at "return;"
              SourceOrigin = sourceLocal
              SourceIsStatementTemporary = false
              TargetOrigin = target
              RetentionOrigin = None
              ValueOrigin = valueOrigin
              EnclosingFunctionOrigin = at "func Work"
              InstantiationOrigin = None
              TemplateName = None
              ContractOrigin = None
              SuppliedContractOrigin = None
              ContractInputs = [] }

        let value =
            MirSourceDiagnostics.violationDiagnostics
                (Helpers.source source)
                { LocatedBorrows = []
                  LocatedSuspensions = []
                  LocatedRules = [ violation ] }
            |> List.exactlyOne

        match shape with
        | "crossing" ->
            Assert.Equal("SEM350", value.Id)
            Assert.StartsWith("'value' in 'Work' crosses a thread or task boundary", value.Message)
            Assert.Contains("`send`", value.Message)
        | "escape-into" ->
            Assert.Equal("SEM351", value.Id)
            Assert.Equal("'value' in 'Work' escapes into 'holder', which outlives 'value'", value.Message)
        | "escape-return" ->
            Assert.Equal("SEM351", value.Id)

            Assert.Equal(
                "a borrowed value in 'Work' escapes through this return, which outlives 'value'",
                value.Message
            )
        | _ ->
            Assert.Equal("SEM352", value.Id)
            Assert.StartsWith("'owner', taken by a fallible call in 'Work',", value.Message)

    [<Fact>]
    member _.``a current operation is not another later borrower``() =
        let source =
            "module Main;\nview struct Borrowed { Value: i32; }\nfunc Borrow(a: [i32; 1]): Borrowed [borrows(result, a)] { return Borrowed { Value: a[0] }; }\nexport func Main(): i32 { var a: [i32; 1] = [42]; let v = Borrow(a); a[0] = 7; return v.Value; }\n"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let generic = Pipeline.lower builtins hir

        match Pipeline.instantiate generic with
        | Error(SourceViolation violation) ->
            let located = Pipeline.locateSourceViolation generic violation

            let value =
                MirSourceDiagnostics.violationDiagnostics (Helpers.source source) located
                |> List.exactlyOne

            diagnostic "SEM202" [ value ] |> ignore
            Assert.Contains("a[0] = 7", primary source value)
            related source "v.Value" value

            Assert.DoesNotContain(value.Related, fun note -> (span source note.Span).Contains("a[0] = 7"))
        | other -> failwithf "expected borrow source violation: %A" other

    [<Theory;
      InlineData("argument-transient-retiring", "SEM125");
      InlineData("argument-transient-retiring-hoisted", "SEM117")>]
    member _.``hoisting a retiring take does not restore its source``(name: string, id: string) =
        let source = case name
        let value = rejected source |> diagnostic id
        Assert.DoesNotContain("compute the transient", String.concat " " value.Notes)

        if id = "SEM125" then
            Assert.Contains("Put(change b, Own(take b))", primary source value)
        else
            Assert.Equal(source.LastIndexOf("b, owned", StringComparison.Ordinal), value.Range.Value.Start)

    [<Fact>]
    member _.``an already bound child whose application keeps its template facts is accepted and runs``() =
        // Formerly a SEM125 diagnostic test; decision APPFACTS1 (ratified 2026-10-11) accepts the
        // program, since the generic application keeps its template's source-local facts and
        // `Child[i32,i32]` cannot hold the callable.
        let source =
            read "tests/borrow-matrix/g1c2/runtime-spawn-direct-change-parent-write.buk"

        let _, _, result =
            CapsuleChains.build [] source [ "Std.Kernel"; "Std.Runtime" ] Helpers.runtimeAuthorityPackages

        match result with
        | Ok artifact -> Assert.Equal(46, Helpers.run artifact.ExecutablePath)
        | other -> failwithf "expected the program to build and run: %A" other

    [<Fact>]
    member _.``artifact generic conflict is anchored in the consumer after source removal``() =
        let library =
            CapsuleChains.library
                "diagnostic-lib"
                []
                "module Lib; export func Forward[T](x: T, f: func(a: T, b: T): i32): i32 { return f(x, x); }"

        let good =
            "module Main; import Lib.{Forward}; func Both(a: i32, b: i32): i32 { return a + b; } export func Main(): i32 { return Forward(21, Both); }"

        let root, output, built = CapsuleChains.build [ library ] good [ library.Name ] []
        let artifact = built |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        CapsuleChains.deleteSources root [ library ]

        let bad =
            "module Main; import Lib.{Forward}; func Both(a: MutableSpan[u8], b: MutableSpan[u8]): i32 { return 42; } export func Main(): i32 { var a: [u8; 1] = [1]; var m = a.AsMutableSpan(); return Forward(m, Both); }"

        match CapsuleChains.sourceFree output [ library.Name, true ] bad with
        | Error(ConsumerDiagnostics diagnostics) ->
            let value = diagnostic "SEM125" diagnostics
            Assert.Contains("Forward(m, Both)", primary bad value)

            Assert.Contains(
                value.Related,
                fun note -> note.Label.Contains("instantiates") && (span bad note.Span).Contains("Forward")
            )

            Assert.DoesNotContain("Copy bound", String.concat " " value.Notes)
        | other -> failwithf "expected consumer generic conflict: %A" other

    [<Fact>]
    member _.``callable mismatch exposes shared and exclusive result authority``() =
        let source =
            read "tests/corpus/fail/relations/g2a-bl-ra02b-generic-shared-on-writable.buk"

        let value = rejected source |> diagnostic "SEM019"
        Assert.Contains("SharedFrom(parameter0)", value.Message)
        Assert.Contains("ExclusiveFrom(parameter0)", value.Message)
        Assert.DoesNotContain("TypeId", value.Message)
        Assert.Contains("UseShared[T](pick)", primary source value)

    [<Theory; InlineData("g10-scratch-helper-owner-escape-store"); InlineData("g10b-helper-wrap-store-outer")>]
    member _.``computed scratch owners preserve scope diagnostic identity and witnesses``(name: string) =
        let source = read ("tests/corpus/fail/memory-safety/" + name + ".buk")
        let value = rejected source |> diagnostic "SEM329"
        Assert.Contains("temp", value.Message)
        Assert.Contains("goes out of scope", value.Message)
        Assert.Contains(value.Related, fun note -> note.Label.Contains("borrowed", StringComparison.Ordinal))
        Assert.DoesNotContain(value.Notes, fun note -> note.Contains("clone", StringComparison.OrdinalIgnoreCase))

    // C33 (SCRATCH-CLAIM-CONTAINER-ESCAPE-001, round-1 P1/P2/A4): an allocation-backing escape
    // lends nothing, so it names the input whose backing the stored value keeps and the Change
    // input it lands in, or the scratch region it leaves, with its own advice. A dependency's
    // generic body is named by its declaration key at the instantiating call, with the body
    // note.
    [<Theory;
      InlineData("tests/corpus/fail/memory-safety/claim-change-stated-without-retention.buk",
                 "'Move' stores a value that keeps the allocation backing of Change input 'source' into Change input 'items'",
                 "`backed_by(items, source)`",
                 "");
      InlineData("tests/corpus/fail/memory-safety/scratch-claim-container-stated-look.buk",
                 "'Step' stores a value that keeps the allocation backing of Look input 's' into Change input 'items'",
                 "`backed_by(items, s)`",
                 "");
      InlineData("tests/corpus/fail/memory-safety/scratch-claim-container-closure-store.buk",
                 "a value in 'Run' keeps the allocation backing of scratch region 'temp' and leaves the region",
                 "inside the scratch block",
                 "");
      InlineData("tests/corpus/fail/memory-safety/scratch-claim-container-token-callee-region.buk",
                 "a value in 'PutLocal' keeps the allocation backing of scratch region 'mine' and leaves the region",
                 "inside the scratch block",
                 "");
      InlineData("tests/corpus/fail/memory-safety/scratch-claim-container-collect.buk",
                 "a value in 'Run' keeps the allocation backing of scratch region 'temp' and leaves the region",
                 "inside the scratch block",
                 "")>]
    member _.``allocation-backing escapes name their inputs or region``
        (path: string, message: string, advice: string, note: string)
        =
        let value = rejected (read path) |> diagnostic "SEM351"
        Assert.Equal(message, value.Message)
        Assert.Contains(value.Notes, fun text -> text.Contains(advice, StringComparison.Ordinal))

        if note <> "" then
            Assert.Contains(note, value.Notes)


    // BP-R89 to BP-R92, review R2-1: a store through a write token whose referent no retention
    // reaches names the token's path, the holder's real mode and no `backed_by` advice, since no
    // contract can name a token's referent (OD2b).
    [<Theory;
      // A token inside another token's referent stays fail-closed (BP-R92); a token a Take argument
      // holds at a plain field path is retained into by the caller since CLOSEOUT-C.
      InlineData("tests/corpus/fail/memory-safety/scratch-claim-container-token-aggregate-nested-token.buk",
                 "'Mv' stores a value that keeps the allocation backing of Take input 'g' through a write token inside the referent of write token 'g.A', which Take input 'g' holds; the caller cannot retain into that token's referent");
      InlineData("tests/corpus/fail/memory-safety/scratch-claim-container-token-nested-token-referent.buk",
                 "'Mv' stores a value that keeps the allocation backing of Look input 'a' through a write token inside the referent of write token 'a', Look input 'a'; the caller cannot retain into that token's referent");
      // R3-1 (rev-c33-anchors round 3): a top-level token's referent is one the caller retains
      // into; the cause is the token held inside the source input (BP-R91, n5), here a Change
      // input (a Take input's held tokens are retained since CLOSEOUT-C).
      InlineData("tests/corpus/fail/memory-safety/scratch-claim-container-token-held-token-change-source.buk",
                 "'Move' stores a value that keeps the allocation backing of Change input 'ss' through write token 'slot', Look input 'slot'; that backing comes through a write token held inside the input, whose referent the caller keeps no backing of")>]
    member _.``allocation-backing escapes through a held write token name the token and no contract``
        (path: string, message: string)
        =
        let value = rejected (read path) |> diagnostic "SEM351"
        Assert.Equal(message, value.Message)

        Assert.Contains(
            value.Notes,
            fun text -> text.Contains("pass each write token as its own parameter", StringComparison.Ordinal)
        )

        Assert.DoesNotContain(value.Notes, fun text -> text.Contains("backed_by", StringComparison.Ordinal))

    // C33 round 3 (BP-R75): a scratch backing retained through a write token into the
    // referent that leaves names the token and the storing call in related notes.
    // BORROW-CLOSEOUT-002 C9 (bp-r211): the backing reaches the return through the
    // derived-write join, so the site is the diagnostics-only record the join keeps
    // beside the issued loan (OriginSites / ScratchRetentionSites, first contributor).
    [<Fact>]
    member _.``a scratch escape retained through a write token names the token and the call``() =
        let source =
            read "tests/corpus/fail/memory-safety/scratch-claim-container-token-claim-call.buk"

        let value = rejected source |> diagnostic "SEM351"

        Assert.Equal(
            "a value in 'Run' keeps the allocation backing of scratch region 'temp' and leaves the region",
            value.Message
        )

        Assert.Equal<string list>(
            [ "'temp' is declared here"
              "'slot' is declared here"
              "the value is retained through write token 'slot' here"
              "'Run' is declared here" ],
            value.Related |> List.map _.Label
        )

        Assert.StartsWith("scratch 256 as temp", span source value.Related.Head.Span)

        let retained =
            value.Related
            |> List.find (fun related -> related.Label = "the value is retained through write token 'slot' here")

        Assert.StartsWith("Move", span source retained.Span)

    // BORROW-CLOSEOUT-002 C9 (C1 wording, CO-R107): the element route's SEM351 names
    // the local the escaping view borrows from ('bytes'), not the allocator backing
    // the inner list ('storage'): an allocation backing loan is no borrow source
    // (BorrowForwarding.borrowedSource).
    [<Fact>]
    member _.``an element escape names the borrowed local, not the allocator``() =
        let source =
            read "tests/corpus/fail/borrow-closeout/c1-r2f1-closure-inner-list-view-store-write.buk"

        let value = rejected source |> diagnostic "SEM351"

        Assert.Equal("'v' in a closure escapes into 'slot', which outlives 'bytes'", value.Message)
        Assert.Contains(value.Related, fun related -> related.Label = "'bytes' is declared here")
        Assert.DoesNotContain("storage", value.Message)

    // BORROW-CLOSEOUT-002 C9 IO-1: a loan issued by an inline call and a later use inside an inline
    // call are located at those calls (MirOperandOrigins), not at the statements holding them; the
    // change itself is the `Touch(change arr)` call. Before: borrowed @ the `let v` statement, used
    // @ the `return` statement.
    [<Fact>]
    member _.``inline calls locate the borrow and the later use at the calls``() =
        let source = read "tests/corpus/fail/diagnostics/io1-nested-call-origins.buk"
        let value = rejected source |> diagnostic "SEM202"
        Assert.StartsWith("Touch(change arr)", primary source value)

        let at label =
            value.Related
            |> List.find (fun related -> related.Label = label)
            |> fun related -> span source related.Span

        Assert.StartsWith("Keep(arr.AsSpan())", at "'arr' is borrowed here")
        Assert.StartsWith("First(v)", at "'v' is used later here")

    // A violation in a closure inside a local generic keeps the closure subject (round-1 P2).
    [<Fact>]
    member _.``a closure in a local generic keeps its subject``() =
        let source = read "tests/borrow-matrix/m8/g-generic-container-closure-downgrade.buk"
        let value = rejected source |> diagnostic "SEM202"
        Assert.Contains("a closure reaches the write token", value.Message)

    // BORROW-CLOSEOUT-002 C9 (BP-R232, a11): a reborrow that cannot keep its referent's backing
    // names the lost backing; nothing escapes, so the text never says "escapes".
    [<Fact>]
    member _.``a reborrow that loses its backing names the backing, not an escape``() =
        let source = read "tests/corpus/fail/borrow-core/bp-r232-var-holder-box-get-is.buk"

        let value = rejected source |> diagnostic "SEM351"

        Assert.Equal(
            "a value borrowed through 'x' in 'Main' is used here, but it needs the allocation backing of 'b', which bukc cannot track through 'x'",
            value.Message
        )

        Assert.StartsWith("g", primary source value)

        Assert.Equal<string list>(
            [ "read the value through 'b' directly, or move it out of 'b' before borrowing it" ],
            value.Notes
        )

        related source "var b" value

    // BORROW-CLOSEOUT-002 C9 (DIAG-003 item 10, surface 2 r3): a heap-owned local's backing
    // resolves to its allocator, which the escape does not outlive; the text names no allocator.
    [<Theory;
      InlineData("tests/corpus/fail/borrow-core/bp-r271-closure-heap-span-escape.buk",
                 "'t' in 'Fill' escapes into 'l', which outlives what it borrows from");
      InlineData("tests/corpus/fail/memory-safety/carried-loan-look-list-element-stored-callee-local.buk",
                 "'m' in 'Build' escapes into 'l', which outlives 'a'")>]
    member _.``a heap-owned local's escape does not name its allocator as the source``(path: string, text: string) =
        let source = read path
        let value = rejected source |> diagnostic "SEM351"
        Assert.Equal(text, value.Message)
        Assert.DoesNotContain(value.Related, fun note -> note.Label.Contains("storage", StringComparison.Ordinal))

    // BORROW-CLOSEOUT-002 C9 (backlog DQ-14, decision CLOSEOUT-C9-ARGRETIRE1): a binding taken by an
    // earlier argument and used by a later one of the same call is SEM125 with MIR's text, in
    // either order; a use after the call stays SEM117.
    [<Theory;
      InlineData("tests/corpus/fail/diagnostics/dq14-take-then-look.buk", "SEM125", "bx)", true);
      InlineData("tests/corpus/fail/diagnostics/dq14-take-then-take.buk", "SEM125", "bx)", true);
      InlineData("tests/corpus/fail/diagnostics/dq14-look-then-take.buk", "SEM125", "PickL(bx, take bx)", false);
      InlineData("tests/corpus/fail/diagnostics/dq14-take-then-use-after-call.buk", "SEM117", "bx.Get()", false)>]
    member _.``a binding taken by an earlier argument is the call's conflicting authority``
        (path: string, id: string, marker: string, binder: bool)
        =
        let source = read path
        let diagnostics = rejected source
        Assert.Equal<string list>([ id ], diagnostics |> List.map _.Id)
        let value = diagnostics.Head
        Assert.StartsWith(marker.Substring(0, 2), primary source value)

        if id = "SEM125" then
            Assert.Contains("the arguments of this call use 'bx' at the same time", value.Message)

            Assert.Contains(
                "pass disjoint places or end the conflicting borrow before this call",
                String.concat " " value.Notes
            )

        if binder then
            Assert.Equal(
                "conflicting call authority: the arguments of this call use 'bx' at the same time, and one of them changes, moves or exclusively borrows it",
                value.Message
            )

            related source "take bx" value
