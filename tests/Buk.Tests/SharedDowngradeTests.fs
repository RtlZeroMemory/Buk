// What this file is:
// Tests of the OD2b shared downgrade as one place fact (TokenReach, BORROW-OWNERS-003).
// What it does:
// Checks that HIR086 (imported executable-capsule HIR) and MIR's SEM202 agree on which
// bodies write through a token reached by shared access, that HIR leaves each leaf that reads a
// reassigned local to MIR, which decides it at the consumer too (TOKEN-REACH-DEFER1), that a hostile capsule body
// writing through such a token fails closed in HIR verification (VIEW-TOKEN-EDGE-001),
// and that source downgrades or invalid borrowed transfers report located source diagnostics.
// Why and how:
// Source-admitted bodies reach both independent phase checks. Invalid ownership
// transfers and immutable-root assignments are checked at their earlier source owner;
// a forged immutable capsule separately pins HIR's direct field-write classification.
namespace Buk.Tests

open System.IO
open Xunit
open Buk.Base
open Buk.Compiler
open Buk.Mir
open Buk.Semantics

[<Trait("Slice", "borrow")>]
type SharedDowngradeTests() =
    static let writer =
        "func W(s: MutableSpan[u8]) { unsafe \"index 0 is within the span\" { s.AsPointer().Offset(0).Write(7); } } struct Holder { Span: MutableSpan[u8]; } func Invoke(f: scoped func()) { f(); } "

    static let main body =
        $"export func Main(): i32 {{ var a: [u8; 4] = [42; 4]; {body} return i32.From(a[0]); }}"

    static let lookHolder = main "let h = Holder { Span: a.AsMutableSpan() }; F(h);"

    static let escapeMain body =
        main ("var b: [u8; 4] = [1; 4]; let h = Holder { Span: a.AsMutableSpan() }; " + body)

    static let changeHolder = main "var h = Holder { Span: a.AsMutableSpan() }; F(change h);"

    static let readS =
        "func ReadS(s: Span[u8]): u8 { return match s.GetChecked(0) { .None => 9, .Some(v) => v, }; } "

    static let reassignedArms =
        main
            "var b: [u8; 4] = [42; 4]; var e: [u8; 4] = [42; 4]; let h = Holder { Span: a.AsMutableSpan() }; var hc = Holder { Span: b.AsMutableSpan() }; var hd = Holder { Span: e.AsMutableSpan() }; F(h, change hc, change hd, false);"

    static let reassignedMain =
        main
            "var b: [u8; 4] = [42; 4]; let h = Holder { Span: a.AsMutableSpan() }; if F(h, change b) != 42 { return 1; }"

    // Each body is (declarations, admitted): a downgrade and its positive neighbour.
    static member Bodies: obj array list =
        [ [| "func F(h: Holder) { W(h.Span); } " + lookHolder; false |]
          [| "func F(change h: Holder) { W(h.Span); } " + changeHolder; true |]
          [| "func F(h: Holder) { let t = h.Span; W(t); } " + lookHolder; false |]
          // TOKEN-REACH-DEFER1: only the reassigned leaf is deferred; a downgraded sibling arm is decided.
          [| "func F(h: Holder, change hc: Holder, change hd: Holder, c: bool) { var cur = hc.Span; W(cur); cur = hd.Span; W(match c { true => cur, false => h.Span, }); } "
             + reassignedArms
             false |]
          [| "func F(h: Holder, change hc: Holder, change hd: Holder, c: bool) { var cur = hc.Span; W(cur); cur = hd.Span; W(match c { true => cur, false => hc.Span, }); } "
             + reassignedArms
             true |]
          // TOKEN-REACH-DEFER1: a copy of a reassigned local into another local is not deferred.
          [| readS
             + "func F(h: Holder, change own: [u8; 4]): u8 { var cur = own.AsMutableSpan(); W(cur); cur = h.Span; let t = cur; W(t); return ReadS(t.AsSpan()); } "
             + reassignedMain
             false |]
          [| "func F(change h: Holder) { let t = h.Span; W(t); } " + changeHolder; true |]
          [| "struct Cell { X: u8; } struct CellHolder { Span: MutableSpan[Cell]; }  func Mutate(item: MutView[Cell]) { item.X = 7; } func F(h: CellHolder) { var s = h.Span; let maybe: Option[MutView[Cell]] = s.GetMutChecked(0); match maybe { .None => {}, .Some(item) => Mutate(item), }; } export func Main(): i32 { var cells: [Cell; 1] = [Cell { X: 42 }; 1]; let h = CellHolder { Span: cells.AsMutableSpan() }; F(h); return i32.From(cells[0].X); } "
             false |]
          [| "struct Cell { X: u8; } struct CellHolder { Span: MutableSpan[Cell]; }  func Mutate(item: MutView[Cell]) { item.X = 7; } func F(change h: CellHolder) { var s = h.Span; let maybe: Option[MutView[Cell]] = s.GetMutChecked(0); match maybe { .None => {}, .Some(item) => Mutate(item), }; } export func Main(): i32 { var cells: [Cell; 1] = [Cell { X: 42 }; 1]; var h = CellHolder { Span: cells.AsMutableSpan() }; F(change h); return i32.From(cells[0].X); } "
             true |]
          [| "func F(h: Holder) { var s = h.Span; let part = (change s)[1..]; W(part); } "
             + lookHolder
             false |]
          [| "func F(change h: Holder) { var s = h.Span; let part = (change s)[1..]; W(part); } "
             + changeHolder
             true |]
          [| "func F(h: Holder) { var s = h.Span; var items = s.Mut(); } " + lookHolder
             false |]
          [| "func F(change h: Holder) { var s = h.Span; var items = s.Mut(); } "
             + changeHolder
             true |]
          // A partial store carries a token's downgrade into its destination holder.
          [| "func F(h: Holder) { var a: [u8; 1] = [1]; var c = Holder { Span: a.AsMutableSpan() }; c.Span = h.Span; W(c.Span); } "
             + lookHolder
             false |]
          [| "func F(change h: Holder) { var a: [u8; 1] = [1]; var c = Holder { Span: a.AsMutableSpan() }; c.Span = h.Span; W(c.Span); } "
             + changeHolder
             true |]
          [| "func F(h: Holder) { var a: [u8; 1] = [1]; var c: [MutableSpan[u8]; 1] = [a.AsMutableSpan()]; c[0] = h.Span; W(c[0]); } "
             + lookHolder
             false |]
          [| "func F(change h: Holder) { var a: [u8; 1] = [1]; var c: [MutableSpan[u8]; 1] = [a.AsMutableSpan()]; c[0] = h.Span; W(c[0]); } "
             + changeHolder
             true |]
          // Aggregate constructors carry non-Copy token reach into unique locals.
          // A field store out of an owned `let` holder moves the token (BORROW-FIX-G9B); out
          // of a Look holder it is a downgrade, which the constructors carry.
          [| "struct Wrapped { Value: Holder; } struct Envelope { Inner: Wrapped; } func F(take token: MutableSpan[u8]) { let source = Holder { Span: token }; var b: [u8; 1] = [1]; var inner = Holder { Span: b.AsMutableSpan() }; inner.Span = source.Span; var wrapped = Wrapped { Value: inner }; var outer = Envelope { Inner: wrapped }; W(outer.Inner.Value.Span); } "
             + main "var token = a.AsMutableSpan(); F(take token);"
             true |]
          [| "struct Wrapped { Value: Holder; } struct Envelope { Inner: Wrapped; } func F(source: Holder) { var b: [u8; 1] = [1]; var inner = Holder { Span: b.AsMutableSpan() }; inner.Span = source.Span; var wrapped = Wrapped { Value: inner }; var outer = Envelope { Inner: wrapped }; W(outer.Inner.Value.Span); } "
             + lookHolder
             false |]
          // An escape of a holder that stored a Look holder's token: a result, a Take pass
          // and a Change pass (BORROW-FIX-G9B); a Take holder's token leaves with its write.
          [| "func F(h: Holder, take x: Holder): Holder { x.Span = h.Span; return x; } "
             + escapeMain "var r = F(h, Holder { Span: b.AsMutableSpan() }); W(r.Span);"
             false |]
          [| "func Sink(take x: Holder) { W(x.Span); } func F(h: Holder, take x: Holder) { x.Span = h.Span; Sink(take x); } "
             + escapeMain "F(h, Holder { Span: b.AsMutableSpan() });"
             false |]
          [| "func G(change x: Holder) { W(x.Span); } func F(h: Holder, take x: Holder) { x.Span = h.Span; G(change x); } "
             + escapeMain "F(h, Holder { Span: b.AsMutableSpan() });"
             false |]
          [| "func G(change x: Holder) { W(x.Span); } func F(h: Holder, take x: Holder, c: bool): Holder { if c { G(change x); } x.Span = h.Span; return match c { true => x, false => x, }; } "
             + escapeMain "var r = F(h, Holder { Span: b.AsMutableSpan() }, false); W(r.Span);"
             false |]
          [| "func G(change x: Holder) { W(x.Span); } func F(take t: Holder, take x: Holder): Holder { x.Span = t.Span; G(change x); return x; } "
             + main
                 "var b: [u8; 4] = [1; 4]; var r = F(Holder { Span: a.AsMutableSpan() }, Holder { Span: b.AsMutableSpan() }); W(r.Span);"
             true |]
          [| "struct Wrapped { Value: Holder; } struct Envelope { Inner: Wrapped; } func F(take token: MutableSpan[u8]) { var inner = Holder { Span: token }; var wrapped = Wrapped { Value: inner }; var outer = Envelope { Inner: wrapped }; W(outer.Inner.Value.Span); } "
             + main "var token = a.AsMutableSpan(); F(take token);"
             true |]
          [| "struct ReadHolder { Slice: Span[u8]; } struct Mixed { Slice: Span[u8]; Write: MutableSpan[u8]; } func F(h: ReadHolder, take token: MutableSpan[u8]) { var mixed = Mixed { Slice: h.Slice, Write: token }; W(mixed.Write); } "
             + main
                 "var read: [u8; 4] = [42; 4]; var write: [u8; 4] = [1; 4]; let readonly = ReadHolder { Slice: read.AsSpan() }; var token = write.AsMutableSpan(); F(readonly, take token);"
             true |]
          [| "func ReadS(s: Span[u8]): u8 { let maybe: Option[View[u8]] = s.GetChecked(0); return match maybe { .None => 9, .Some(v) => v, }; } struct OH { O: Option[MutableSpan[u8]]; } func Eat(take h: OH) { } "
             + main
                 "let h = OH { O: Option[MutableSpan[u8]].Some(a.AsMutableSpan()) }; if h.O is .Some(x) { let r = x.AsSpan(); if h.O is .Some(y) { W(y); } let observed = ReadS(r); Eat(take h); return i32.From(observed); }"
             false |]
          [| "func F(h: Holder) { let t = h.Span; let (x, y) = t.SplitAtMut(1); W(x); } "
             + lookHolder
             false |]
          [| "func F(h: Holder) { Invoke(|| W(h.Span)); } " + lookHolder; false |]
          // A closure captures the container by Look even from a Change parameter: shared.
          [| "func F(change h: Holder) { Invoke(|| W(h.Span)); } " + changeHolder
             false |]
          [| "func F(change h: Holder) { let s = h.Span; Invoke(|| W(s)); } " + changeHolder
             true |]
          [| "func F(change h: Holder) { let s = h.Span; let f: scoped func() = || W(s); Invoke(f); } "
             + changeHolder
             true |]
          [| "func F(change h: Holder) { let s = h.Span; Invoke(|| { W(s); W(s); }); } "
             + changeHolder
             true |]
          [| "func F(s: MutableSpan[u8]) { W(s); } " + main "F(a.AsMutableSpan());"
             true |]
          [| "struct Wrapped { Value: Holder; } "
             + main
                 "let inner = Holder { Span: a.AsMutableSpan() }; var outer = Wrapped { Value: inner }; W(outer.Value.Span);"
             true |]
          // A concrete owned union held by an immutable local is still decomposed by move.
          [| "union MS { None, Some(MutableSpan[u8]) } "
             + main "let owner = MS.Some(a.AsMutableSpan()); if owner is .Some(token) { W(token); }"
             true |]
          [| "func F(h: Holder): usize { return h.Span.Count(); } "
             + main "let h = Holder { Span: a.AsMutableSpan() }; if F(h) != 4 { return 1; }"
             true |]
          // A match's result (a join) keeps its arms' reach.
          [| "func F(h: Holder, c: i32) { W(match c { 0 => h.Span, _ => trap, }); } "
             + main "let h = Holder { Span: a.AsMutableSpan() }; F(h, 0);"
             false |]
          [| "func F(change h: Holder, c: i32) { W(match c { 0 => h.Span, _ => trap, }); } "
             + main "var h = Holder { Span: a.AsMutableSpan() }; F(change h, 0);"
             true |]
          // A field store through a MutView held by a `let` holder writes a shared token.
          [| "struct P { X: u8; } view struct HV { Slot: MutView[P]; } "
             + "func F(take x: MutView[P]) { var k = HV { Slot: x }; k.Slot.X = 7; } "
             + main ""
             true |]
          // Change of a field or element writes through the projected MutView too.
          [| "struct P { X: u8; } view struct HV { Slot: MutView[P]; } func Inc(change x: u8) { x = 7; } "
             + "func F(h: HV) { var s = h.Slot; Inc(change s.X); } "
             + main ""
             false |]
          [| "struct P { X: u8; } view struct HV { Slot: MutView[P]; } func Inc(change x: u8) { x = 7; } "
             + "func F(change h: HV) { var s = h.Slot; Inc(change s.X); } "
             + main ""
             true |]
          [| "view struct HA { Slot: MutView[[u8; 4]]; } func Inc(change x: u8) { x = 7; } "
             + "func F(h: HA) { var s = h.Slot; Inc(change s[0]); } "
             + main ""
             false |]
          [| "view struct HA { Slot: MutView[[u8; 4]]; } func Inc(change x: u8) { x = 7; } "
             + "func F(change h: HA) { var s = h.Slot; Inc(change s[0]); } "
             + main ""
             true |]
          // A Change or Take pass of a downgraded token gives write authority it lacks.
          [| "func Wc(change s: MutableSpan[u8]) { W(s); } func F(h: Holder) { var v = h.Span; Wc(change v); } "
             + lookHolder
             false |]
          [| "func Wc(change s: MutableSpan[u8]) { W(s); } func F(change h: Holder) { var v = h.Span; Wc(change v); } "
             + changeHolder
             true |]
          // An immutable non-token pattern binding is an immutable holder (D-5); a token
          // binding moved out of an owned subject keeps its authority.
          [| "union MH { None, Some(Holder) } func F(take o: MH) { if o is .Some(v) { W(v.Span); } } "
             + main "F(.Some(Holder { Span: a.AsMutableSpan() }));"
             false |]
          [| "union MH { None, Some(Holder) } func F(take o: MH): i32 { return match o { .Some(v) => G(v.Span), .None => 1, }; } func G(s: MutableSpan[u8]): i32 { W(s); return 0; } "
             + main "if F(.Some(Holder { Span: a.AsMutableSpan() })) != 0 { return 1; }"
             false |]
          [| "union MH { None, Some(Holder) } func F(take o: MH): usize { if o is .Some(v) { return v.Span.Count(); } return 0; } "
             + main "if F(.Some(Holder { Span: a.AsMutableSpan() })) != 4 { return 1; }"
             true |]
          [| "union MS { None, Some(MutableSpan[u8]) } func F(take o: MS) { if o is .Some(s) { W(s); } } "
             + main "F(.Some(a.AsMutableSpan()));"
             true |] ]

    static member SourceRejectedBodies: obj array list =
        [ [| "struct P { X: u8; } view struct HV { Slot: MutView[P]; } "
             + "func F(take x: MutView[P]) { let k = HV { Slot: x }; k.Slot.X = 7; } "
             + main ""
             "SEM202" |]
          [| "func Wt(take s: MutableSpan[u8]) { W(s); } "
             + main "let h = Holder { Span: a.AsMutableSpan() }; var v = h.Span; Wt(take v);"
             "SEM207" |] ]

    [<Theory; Trait("Category", "BorrowCore"); MemberData(nameof SharedDowngradeTests.SourceRejectedBodies)>]
    member _.``invalid holder writes and token retirement reject at their source owner``
        (declarations: string, id: string)
        =
        let source =
            "module Main; union Option[T] { None, Some(T) } " + writer + declarations

        match Helpers.bindKernelFixture (Helpers.semanticContext ()) source with
        | Ok _ -> failwith "invalid holder authority or token ownership was admitted"
        | Error diagnostics ->
            let diagnostic = Assert.Single diagnostics
            Assert.Equal(id, diagnostic.Id)
            Assert.Equal("binding", diagnostic.Stage)
            Assert.True(diagnostic.Range.IsSome)

    [<Fact; Trait("Category", "HIR"); Trait("Category", "BorrowCore")>]
    member _.``HIR independently rejects a forged immutable holder field write``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            "module Main; struct P { X: u8; } view struct HV { Slot: MutView[P]; } "
            + "func F(take x: MutView[P]) { var k = HV { Slot: x }; k.Slot.X = 7; } "
            + main ""

        let program =
            source |> Helpers.bindKernelFixture context |> Helpers.get |> Hir.lower

        Hir.verify builtins program |> Helpers.get |> ignore

        let holderType =
            program.Types
            |> List.find (fun definition -> definition.Name = "HV")
            |> _.TypeId

        let mutable injected = 0

        let bodies =
            program.Bodies
            |> List.map (fun body ->
                if body.Name <> "F" then
                    body
                else
                    { body with
                        Statements =
                            body.Statements
                            |> List.map (function
                                | HirLocalDeclaration(local, true, value, origin) when value.Type = holderType ->
                                    injected <- injected + 1
                                    HirLocalDeclaration(local, false, value, origin)
                                | statement -> statement) })

        let forged =
            { program with
                Bodies = bodies
                ImportedFunctionTemplateBodyIds =
                    program.Bodies
                    |> List.filter (fun body -> body.Name = "F")
                    |> List.map _.FunctionId
                    |> Set.ofList }

        Assert.Equal(1, injected)

        match Hir.verify builtins forged with
        | Ok _ -> failwith "immutable-holder field write crossed capsule admission"
        | Error problem -> Assert.StartsWith("HIR086", problem)

    // BA4 adapter agreement: the same source-admitted body, checked as imported capsule HIR by HIR086 and
    // lowered to MIR, is rejected by both or admitted by both.
    [<Theory; Trait("Category", "HIR"); Trait("Category", "MIR"); Trait("Category", "BorrowCore")>]
    [<MemberData(nameof SharedDowngradeTests.Bodies)>]
    member _.``HIR086 and MIR agree on shared downgrades``(declarations: string, admitted: bool) =
        let source =
            "module Main; union Option[T] { None, Some(T) } " + writer + declarations

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let program =
            source |> Helpers.bindKernelFixture context |> Helpers.get |> Hir.lower

        // A hostile producer's capsule: this HIR, which no consumer binder has seen.
        let asCapsule =
            { program with
                ImportedFunctionTemplateBodyIds = program.Bodies |> List.map _.FunctionId |> Set.ofList }

        let hirAdmitted =
            match Hir.verify builtins asCapsule with
            | Ok _ -> true
            | Error problem ->
                Assert.StartsWith("HIR086", problem)
                false

        // The consumer's own HIR is not re-derived: HIR verification of source admits it.
        match Hir.verify builtins program with
        | Ok _ -> ()
        | Error problem -> failwith $"source HIR rejected: {problem}"

        let root = Helpers.tempKernelSourcePackage source

        let mirAdmitted =
            match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
            | Ok _ -> true
            | Error(Helpers.Diagnosed diagnostics) ->
                if admitted then
                    failwithf "legal downgrade neighbor rejected: %s; %A" source diagnostics

                Assert.Equal<string list>([ "SEM202" ], diagnostics |> List.map _.Id |> List.distinct)
                Assert.All(diagnostics, fun diagnostic -> Assert.Equal("borrow", diagnostic.Stage))

                false
            | result -> failwithf "MIR failed outside the downgrade rule: %A" result

        Assert.Equal(admitted, hirAdmitted)
        Assert.Equal(admitted, mirAdmitted)

    // TOKEN-REACH-DEFER1 (BP-R163): a write through a local stored whole more than once is read
    // through the definitions that reach it, which only MIR has. HIR086 defers it by name (the
    // capsule is admitted by HIR either way); MIR decides it: SEM202 when the downgraded definition
    // reaches the write, admitted when only the direct one does (BORROW-PRECISION-SURVIVORS-001).
    static member ReassignedBodies: obj array list =
        [ [| readS
             + "func F(h: Holder, change own: [u8; 4]): u8 { var cur = own.AsMutableSpan(); W(cur); cur = h.Span; W(cur); return ReadS(cur.AsSpan()); } "
             + reassignedMain
             false |]
          [| readS
             + "func F(h: Holder, change own: [u8; 4]): u8 { var cur = own.AsMutableSpan(); W(cur); cur = h.Span; return ReadS(cur.AsSpan()); } "
             + reassignedMain
             true |] ]

    [<Theory; Trait("Category", "HIR"); Trait("Category", "MIR"); Trait("Category", "BorrowCore")>]
    [<MemberData(nameof SharedDowngradeTests.ReassignedBodies)>]
    member _.``HIR086 defers reassigned-local writes and MIR decides them``(declarations: string, admitted: bool) =
        let source =
            "module Main; union Option[T] { None, Some(T) } " + writer + declarations

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let program =
            source |> Helpers.bindKernelFixture context |> Helpers.get |> Hir.lower

        let asCapsule =
            { program with
                ImportedFunctionTemplateBodyIds = program.Bodies |> List.map _.FunctionId |> Set.ofList }

        // HIR defers the write (it has no reaching definitions), never deciding it Direct or Shared.
        match Hir.verify builtins asCapsule with
        | Ok _ -> ()
        | Error problem -> failwith $"HIR decided a deferred reassigned-local write: {problem}"

        let root = Helpers.tempKernelSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")), admitted with
        | Ok _, true -> ()
        | Error(Helpers.Diagnosed diagnostics), false ->
            Assert.Equal<string list>([ "SEM202" ], diagnostics |> List.map _.Id |> List.distinct)
            Assert.All(diagnostics, fun diagnostic -> Assert.Equal("borrow", diagnostic.Stage))
        | result, _ -> failwithf "MIR did not decide the reassigned-local write as expected (%b): %A" admitted result

    // TOKEN-REACH-DEFER1 at the consumer: an imported capsule template whose reassigned local writes
    // through the downgraded definition passes HIR086 (deferred) and is rejected by the consumer's MIR,
    // which checks the template body it lowers from the capsule.
    [<Fact; Trait("Category", "HIR"); Trait("Category", "MIR"); Trait("Category", "BorrowCore")>]
    member _.``consumer MIR rejects a capsule writing through a downgraded reassigned local``() =
        let source =
            "module Main; union Option[T] { None, Some(T) } "
            + writer
            + readS
            + "func F[T](take keep: T, h: Holder, change own: [u8; 4]): u8 { var cur = own.AsMutableSpan(); W(cur); cur = h.Span; W(cur); return ReadS(cur.AsSpan()); } "
            + main
                "var b: [u8; 4] = [42; 4]; let h = Holder { Span: a.AsMutableSpan() }; if F[i32](1, h, change b) != 42 { return 1; }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let program =
            source |> Helpers.bindKernelFixture context |> Helpers.get |> Hir.lower

        let capsule =
            { program with
                ImportedFunctionTemplateBodyIds =
                    program.FunctionTemplates
                    |> List.filter (fun template -> template.Body.Name = "F")
                    |> List.map _.Body.FunctionId
                    |> Set.ofList }

        Assert.Single capsule.ImportedFunctionTemplateBodyIds |> ignore

        let verified =
            match Hir.verify builtins capsule with
            | Ok verified -> verified
            | Error problem -> failwith $"HIR decided a deferred reassigned-local write: {problem}"

        // The consumer's MIR admission (SemanticGeneric, the template and its materialized
        // instance) reports the write as the OD2b rule, the user's SEM202.
        match verified |> Pipeline.lower builtins |> Pipeline.instantiate with
        | Error(SourceViolation violation) ->
            Assert.Contains(violation.Rules, fun rule -> (sprintf "%A" rule.Rule).Contains "SharedTokenWrite")
        | Error other -> failwithf "consumer MIR failed outside the downgrade rule: %A" other
        | Ok _ -> failwith "a capsule writing through a downgraded reassigned local crossed consumer MIR admission"

    [<Theory; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    [<InlineData("Invoke(|| W(s));")>]
    [<InlineData("let f: scoped func() = || W(s); Invoke(f);")>]
    [<InlineData("Invoke(|| { W(s); W(s); });")>]
    member _.``fresh and stored closure capture one write authority``(invoke: string) =
        let source =
            "module Main; union Option[T] { None, Some(T) } "
            + writer
            + $"func F(change h: Holder) {{ let s = h.Span; {invoke} }} "
            + changeHolder

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(7, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``copied prior closure and fresh closure keep distinct capture authorities``() =
        let source =
            "module Main; union Option[T] { None, Some(T) } "
            + writer
            + "struct Pair { Left: func(); Right: func(); } func Call(f: func()) { f(); } func Apply(pair: Pair) { Call(pair.Left); Call(pair.Right); } "
            + main "let s = a.AsMutableSpan(); let f: func() = || W(s); Apply(Pair { Left: f, Right: || W(s) });"

        let root = Helpers.tempKernelSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.True(
                diagnostics
                |> List.exists (fun diagnostic -> diagnostic.Id = "SEM125" || diagnostic.Id = "SEM202"),
                sprintf "%A" diagnostics
            )
        | result -> failwithf "distinct closure capture guards were merged: %A" result

    [<Fact; Trait("Category", "HIR"); Trait("Category", "MIR"); Trait("Category", "BorrowCore")>]
    member _.``later whole-owner retirement does not authorize earlier field store moves``() =
        let source =
            "module Main; union Option[T] { None, Some(T) } union MS { None, Some(MutableSpan[u8]) } "
            + writer
            + "func ReadS(s: Span[u8]): u8 { let maybe: Option[View[u8]] = s.GetChecked(0); return match maybe { .None => 9, .Some(v) => v, }; } struct RetireHolder { Span: MutableSpan[u8]; State: MS; } struct Wrapped { Value: RetireHolder; } "
            + main
                "var b: [u8; 4] = [1; 4]; let h = RetireHolder { Span: b.AsMutableSpan(), State: MS.Some(a.AsMutableSpan()) }; var s = h.Span; if h.State is .Some(y) { let r = y.AsSpan(); W(y); let observed = ReadS(r); let moved = Wrapped { Value: take h }; return i32.From(observed); }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let program =
            source |> Helpers.bindKernelFixture context |> Helpers.get |> Hir.lower

        let typeDefinitions =
            program.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let fixedArrays =
            program.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let fields =
            program.Types
            |> List.collect (fun definition ->
                definition.Fields
                |> List.map (fun field -> field.FieldId, (definition.TypeId, field.Type)))
            |> Map.ofList

        let isCopy =
            HirTypes.dispositionCopyUnderWithFacts (builtins, fixedArrays, typeDefinitions, CopyBounds.concrete)

        let consumesPattern =
            HirTypes.consumesCompleteOwnerWithFacts (builtins, Set.empty, fields, fixedArrays, typeDefinitions) None

        let mainBody = program.Bodies |> List.find (fun body -> body.Name = "Main")

        let hirReach =
            HirTokenReach.body Set.empty typeDefinitions isCopy consumesPattern mainBody

        let projectedStore =
            mainBody.Statements
            |> List.choose (function
                | HirLocalDeclaration(local, _, value, _) ->
                    let rec projectedFromLocal (expression: HirExpression) =
                        match expression.Kind with
                        | HirLocal root -> Some(root, false)
                        | HirField(receiver, _) ->
                            projectedFromLocal receiver |> Option.map (fun (root, _) -> root, true)
                        | HirTransfer(_, _, nested) -> projectedFromLocal nested
                        | _ -> None

                    projectedFromLocal value
                    |> Option.map (fun (root, fieldProjection) -> local, root, fieldProjection, value)
                | _ -> None)
            |> List.tryFind (fun (_, _, fieldProjection, _) -> fieldProjection)
            |> Option.defaultWith (fun () -> failwith "the projected h.Span local declaration was not lowered")

        let projectionLocal, ownerLocal, _, _ = projectedStore

        let projectedBindings =
            HirFacts.bodyExpressions mainBody
            |> List.collect (fun expression ->
                match expression.Kind with
                | HirIs(subject, _, pattern, _, _) ->
                    match subject.Kind with
                    | HirField({ Kind = HirLocal root }, _) when root = ownerLocal ->
                        HirFacts.patternLocals pattern |> List.map (fun local -> local, subject)
                    | _ -> []
                | _ -> [])

        Assert.Equal(1, projectedBindings.Length)

        let hirRetired =
            HirFacts.bodyExpressions mainBody
            |> List.choose (function
                | { Kind = HirTransfer(true, _, { Kind = HirLocal local }) } -> Some local
                | _ -> None)
            |> Set.ofList

        Assert.Contains(ownerLocal, hirRetired)

        let hirProjectionStore =
            hirReach.Stores |> List.find (fun store -> store.Local = projectionLocal)

        Assert.False(
            hirProjectionStore.Moves,
            "a later whole-owner transfer must not authorize this earlier field store"
        )

        let bindingLocal, bindingSubject = projectedBindings.Head

        let hirPatternStore =
            hirReach.Stores
            |> List.find (fun store -> store.Local = bindingLocal && store.Value = bindingSubject)

        Assert.False(
            hirPatternStore.Moves,
            "a later whole-owner transfer must not authorize this earlier projected pattern"
        )

        let verified = Hir.verify builtins program |> Helpers.get
        let mir = MirLowering.lower builtins verified

        let mirTypeDefinitions =
            mir.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let mirFixedArrays =
            mir.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let mirIsCopy =
            MirFacts.isDispositionCopyTypeUnder builtins mirTypeDefinitions mirFixedArrays CopyBounds.concrete

        let mirFunction =
            mir.Functions
            |> List.find (fun function' -> function'.FunctionId = mainBody.FunctionId)

        let declared =
            mir.SourceLocals
            |> List.choose (fun (functionId, local) ->
                if functionId = mirFunction.FunctionId then
                    Some local
                else
                    None)
            |> Set.ofList

        let patterns =
            mir.SourcePatternLocals
            |> List.choose (fun (functionId, local) ->
                if functionId = mirFunction.FunctionId then
                    Some local
                else
                    None)
            |> Set.ofList

        let mirReach =
            BorrowTokenReach.body mirTypeDefinitions mirIsCopy Set.empty declared patterns mirFunction

        // MIR locals are function-local identities. Match the existing source-origin rows,
        // rather than comparing the HIR allocation numbers across lowering.
        let declarationOrigin local =
            mainBody.Statements
            |> List.choose (function
                | HirLocalDeclaration(identity, _, _, origin) when identity = local -> Some origin
                | _ -> None)
            |> List.exactlyOne

        let mirLocal origin =
            mir.LocalOrigins
            |> List.filter (fun row -> row.FunctionId = mirFunction.FunctionId && row.Origin = origin)
            |> List.exactlyOne
            |> _.LocalId

        let ownerLocal = mirLocal (declarationOrigin ownerLocal)
        let projectionLocal = mirLocal (declarationOrigin projectionLocal)

        let bindingLocal =
            HirFacts.bodyPatternOrigins mainBody
            |> List.find (fst >> (=) bindingLocal)
            |> snd
            |> mirLocal

        let rec isOwnerTransfer (value: MirValue) =
            match value.Kind with
            | MirTransfer(true, _, { Kind = MirLoadLocal source }) when source = ownerLocal -> true
            | _ -> MirValue.children value |> List.exists isOwnerTransfer

        let mirTransferExists =
            mirFunction.Blocks
            |> List.collect _.Instructions
            |> List.collect MirInstruction.values
            |> List.exists isOwnerTransfer

        Assert.True(
            mirTransferExists,
            "MIR must retain the earlier field read and the later whole-local transfer as separate facts"
        )

        let mirProjectionStore =
            mirReach.Stores |> List.find (fun store -> store.Local = projectionLocal)

        Assert.False(
            mirProjectionStore.Moves,
            "a later whole-owner transfer must not authorize this earlier field store"
        )

        let mirPatternStore =
            mirReach.Stores |> List.find (fun store -> store.Local = bindingLocal)

        Assert.False(
            mirPatternStore.Moves,
            "a later whole-owner transfer must not authorize this earlier projected pattern"
        )

        let mutable forgedProjectedTransfer = false

        let forgeValue (local: LocalId) (value: MirValue) : MirValue =
            if local = bindingLocal then
                match value.Kind with
                | MirCasePayload _ ->
                    forgedProjectedTransfer <- true

                    { Kind = MirTransfer(true, None, value)
                      Type = value.Type }
                | _ -> value
            else
                value

        let forgeProjectedTransfer (unchecked: UncheckedMir) =
            { unchecked with
                Functions =
                    unchecked.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> mainBody.FunctionId then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Instructions =
                                                block.Instructions
                                                |> List.map (function
                                                    | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                                                        MirStoreLocal(local, forgeValue local value)
                                                    | MirSnapshotLocal(local, value) ->
                                                        MirStoreLocal(local, forgeValue local value)
                                                    | instruction -> instruction) }) }) }

        let admission =
            Pipeline.lower builtins verified
            |> Pipeline.tryAdmitSemanticGenericUnchecked forgeProjectedTransfer

        Assert.True(forgedProjectedTransfer, "the projected pattern store must be found for hostile MIR mutation")

        Assert.True(
            Result.isError admission,
            "a forged projected transfer must fail existing MIR retirement validation"
        )
