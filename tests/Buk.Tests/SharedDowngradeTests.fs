// What this file is:
// Tests of the OD2b shared downgrade as one place fact (TokenReach, BORROW-OWNERS-003).
// What it does:
// Checks that HIR086 (imported executable-capsule HIR) and MIR's SEM202 agree on which
// bodies write through a token reached by shared access, that a hostile capsule body
// writing through such a token fails closed in HIR verification (VIEW-TOKEN-EDGE-001),
// and that a source downgrade reports MIR's located SEM202 and never a HIR error.
// Why and how:
// The binder no longer decides the downgrade, so a source body with a downgrade lowers
// to exactly the HIR a hostile producer could ship in a capsule. Marking every body as
// an imported capsule body (as ArgumentAuthorityTests does for HIR027) runs the HIR
// re-derivation on it; the same source built natively runs MIR's check.
namespace Buk.Tests

open System.IO
open Xunit
open Buk.Compiler
open Buk.Semantics

[<Trait("Slice", "borrow")>]
type SharedDowngradeTests() =
    static let writer =
        "func W(s: MutableSpan[u8]) { unsafe \"index 0 is within the span\" { s.AsPointer().Offset(0).Write(7); } } struct Holder { Span: MutableSpan[u8]; } func Invoke(f: scoped func()) { f(); } "

    static let main body =
        $"export func Main(): i32 {{ var a: [u8; 4] = [42; 4]; {body} return i32.From(a[0]); }}"

    static let lookHolder = main "let h = Holder { Span: a.AsMutableSpan() }; F(h);"
    static let changeHolder = main "var h = Holder { Span: a.AsMutableSpan() }; F(change h);"

    // Each body is (declarations, admitted): a downgrade and its positive neighbour.
    static member Bodies: obj array list =
        [ [| "func F(h: Holder) { W(h.Span); } " + lookHolder; false |]
          [| "func F(change h: Holder) { W(h.Span); } " + changeHolder; true |]
          [| "func F(h: Holder) { let t = h.Span; W(t); } " + lookHolder; false |]
          [| "func F(change h: Holder) { let t = h.Span; W(t); } " + changeHolder; true |]
          [| "func F(h: Holder) { let t = h.Span; let (x, y) = t.SplitAtMut(1); W(x); } "
             + lookHolder
             false |]
          [| "func F(h: Holder) { Invoke(|| W(h.Span)); } " + lookHolder; false |]
          // A closure captures the container by Look even from a Change parameter: shared.
          [| "func F(change h: Holder) { Invoke(|| W(h.Span)); } " + changeHolder
             false |]
          [| "func F(change h: Holder) { let s = h.Span; Invoke(|| W(s)); } " + changeHolder
             true |]
          [| "func F(s: MutableSpan[u8]) { W(s); } " + main "F(a.AsMutableSpan());"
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
             + "func F(take x: MutView[P]) { let k = HV { Slot: x }; k.Slot.X = 7; } "
             + main ""
             false |]
          [| "struct P { X: u8; } view struct HV { Slot: MutView[P]; } "
             + "func F(take x: MutView[P]) { var k = HV { Slot: x }; k.Slot.X = 7; } "
             + main ""
             true |]
          // A Change or Take pass of a downgraded token gives write authority it lacks.
          [| "func Wc(change s: MutableSpan[u8]) { W(s); } func F(h: Holder) { var v = h.Span; Wc(change v); } "
             + lookHolder
             false |]
          [| "func Wc(change s: MutableSpan[u8]) { W(s); } func F(change h: Holder) { var v = h.Span; Wc(change v); } "
             + changeHolder
             true |]
          [| "func Wt(take s: MutableSpan[u8]) { W(s); } "
             + main "let h = Holder { Span: a.AsMutableSpan() }; var v = h.Span; Wt(take v);"
             false |]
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

    // BA4 adapter agreement: the same body, checked as imported capsule HIR by HIR086 and
    // lowered to MIR, is rejected by both or admitted by both.
    [<Theory; Trait("Category", "HIR"); Trait("Category", "MIR"); Trait("Category", "BorrowCore")>]
    [<MemberData(nameof SharedDowngradeTests.Bodies)>]
    member _.``HIR086 and MIR agree on shared downgrades``(declarations: string, admitted: bool) =
        let source = "module Main; " + writer + declarations
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let program =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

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

        let root = Helpers.tempSourcePackage source

        let mirAdmitted =
            match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
            | Ok _ -> true
            | Error(UserDiagnostics diagnostics) ->
                Assert.Equal<string list>([ "SEM202" ], diagnostics |> List.map _.Id |> List.distinct)
                Assert.All(diagnostics, fun diagnostic -> Assert.Equal("borrow", diagnostic.Stage))
                false
            | result -> failwithf "MIR failed outside the downgrade rule: %A" result

        Assert.Equal(admitted, hirAdmitted)
        Assert.Equal(admitted, mirAdmitted)
