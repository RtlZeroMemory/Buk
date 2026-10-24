// What this file is:
// Focused tests of the summary scheduler's per-component schedule (PERF-IDENTITY-001
// T4.11(a)): a pass re-infers only the members whose recorded reads changed.
// What it does:
// Checks that a non-recursive member is inferred once (its production charges exactly one
// pass's work), that a recursive component reaches the same contracts and states with the
// charges pinned at the new schedule, and that the pass budget at which a component first
// reaches its fixed point is the parent's (a pass with nothing to infer still counts), so
// exhaustion and ceilings are unchanged.
// Why and how:
// Source tests bind a small module, verify HIR, lower it and run
// MirSummaryScheduler.produceWithBudgetAndWork with a counting work closure. The pinned
// counts were measured at the parent commit 68061041 and at the task commit; the
// difference is the repeated inference the schedule removes (plan §10.1, capacity near
// limits: pinned counts move with removed work).
namespace Buk.Tests

open Xunit
open Buk.Base
open Buk.Semantics
open Buk.Mir
open Buk.Compiler

[<Trait("Slice", "borrow")>]
type ContractScheduleTests() =
    let verified source =
        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        builtins, Hir.lower bound |> Hir.verify builtins |> Helpers.get

    let functionId hir name =
        let program = Hir.value hir

        program.Bodies @ (program.FunctionTemplates |> List.map _.Body)
        |> List.find (fun body -> body.Name = name)
        |> _.FunctionId

    // Runs the schedule under `budget`, counting every work charge.
    let produce budget source =
        let builtins, hir = verified source
        let mutable charges = 0

        let produced =
            MirLowering.lower builtins hir
            |> MirSummaryScheduler.produceWithBudgetAndWork
                (MirWork.unmetered (fun () -> charges <- charges + 1) ignore)
                budget
                builtins

        builtins, hir, produced, charges

    let ordinary places = places * places + 1

    let head =
        "module Main; func Head(left: [u8; 4], right: [u8; 4]): Span[u8] { return left.AsSpan(); } export func Main(): i32 { return 42; }"

    // One component: Alpha -> Beta -> Gamma -> Alpha and Gamma <-> Delta. Alpha discards
    // Beta's result and Beta keeps its own after the first pass, so in the third pass
    // Alpha's reads (Beta's row) are those of its second inference while Gamma and Delta
    // still moved: Alpha is not inferred again.
    let ring =
        "module Main; func Alpha(left: [u8; 4], right: [u8; 4], n: i32): Span[u8] { let _ = Beta(left, right, n); return left.AsSpan(); } func Beta(left: [u8; 4], right: [u8; 4], n: i32): Span[u8] { if n <= 0 { return left.AsSpan(); } let _ = Gamma(left, right, n - 1); return left.AsSpan(); } func Gamma(left: [u8; 4], right: [u8; 4], n: i32): Span[u8] { if n <= 0 { return right.AsSpan(); } let _ = Alpha(left, right, n - 1); return Delta(left, right, n - 1); } func Delta(left: [u8; 4], right: [u8; 4], n: i32): Span[u8] { if n <= 0 { return left.AsSpan(); } return Gamma(left, right, n - 1); } export func Main(): i32 { return 42; }"

    // A four-step chain closed into one component: only Fourth's base case borrows, and
    // each pass moves the borrow one member back (Third, Second, First), so the fixed point
    // needs five passes while every pass after the first infers only the member whose callee
    // just changed.
    let chain =
        "module Main; func First(left: [u8; 4], right: [u8; 4], n: i32): Span[u8] { return Second(left, right, n - 1); } func Second(left: [u8; 4], right: [u8; 4], n: i32): Span[u8] { return Third(left, right, n - 1); } func Third(left: [u8; 4], right: [u8; 4], n: i32): Span[u8] { return Fourth(left, right, n - 1); } func Fourth(left: [u8; 4], right: [u8; 4], n: i32): Span[u8] { if n <= 0 { return right.AsSpan(); } return First(left, right, n - 1); } export func Main(): i32 { return 42; }"

    // One component of mixed members: Ring (inferred), Stated (a stated contract, Explicit),
    // Generic (a template, read by Ring through its application, P3c), Count (a non-describing
    // result that calls a closure), and Cell.Borrow (a conformance member that adopts its
    // slot's contract).
    let mixed =
        "module Main; view struct TestView { Value: i32; } type Step = func(a: i32): i32; interface Lending { func Borrow(self, other: TestView, n: i32): TestView; } struct Cell { Value: i32; func Borrow(self, other: TestView, n: i32): TestView { if n <= 0 { return other; } return Ring(other, other, n - 1); } } conform Cell to Lending; func Ring(left: TestView, right: TestView, n: i32): TestView { if n <= 0 { return left; } let c = Cell { Value: n }; let b = c.Borrow(right, n - 1); let k = Count(left, right, n - 1); return Stated(b, right, k); } func Stated(left: TestView, right: TestView, n: i32): TestView [borrows(result, left), borrows(result, right)] { if n <= 0 { return left; } return Generic[i32](left, right, n - 1); } func Generic[T](left: TestView, right: TestView, n: i32): TestView { if n <= 0 { return right; } return Ring(left, right, n - 1); } func Count(left: TestView, right: TestView, n: i32): i32 { let step: Step = |a| a + 1; if n <= 0 { return step(0); } let v = Ring(left, right, n - 1); return step(v.Value); } export func Main(): i32 { return 42; }"

    // Each named body's relation contract and both states, one line per name.
    let table names (hir: VerifiedHir) (produced: MirSummaryScheduler.ProducedContracts) =
        names
        |> List.map (fun name ->
            let id = functionId hir name

            let relations =
                (produced.Body.Functions
                 @ (produced.Body.FunctionTemplates |> List.map _.Function))
                |> List.find (fun function' -> function'.FunctionId = id)
                |> _.Relations

            let states = produced.States[id]
            sprintf "%s|%A|%A|%A" name relations states.RelationState states.AccessState)

    [<Fact; Trait("Category", "MIR")>]
    member _.``a non-recursive member is inferred once``() =
        // Budget 0 runs exactly one pass. The member moves off bottom in it, which the
        // former schedule confirmed with a second full inference; it reads nothing that
        // changed, so the confirming pass now infers nothing.
        let _, hir, onePass, onePassCharges = produce (fun _ -> 0) head
        let _, _, fixedPoint, charges = produce ordinary head
        let id = functionId hir "Head"

        Assert.True(onePassCharges > 0, "the inference charged no work")
        Assert.Equal(onePassCharges, charges)
        Assert.Equal(Verified, fixedPoint.States[id].RelationState)
        Assert.Equal(Explicit, onePass.States[id].RelationState)

    [<Fact; Trait("Category", "MIR")>]
    member _.``a recursive component re-infers only members whose reads changed``() =
        let builtins, hir, produced, charges = produce ordinary ring
        let ids = [ "Alpha"; "Beta"; "Gamma"; "Delta" ] |> List.map (functionId hir)

        for id in ids do
            Assert.Equal(Verified, produced.States[id].RelationState)

        // 3,598 charges at the parent 68061041, which inferred every member in every pass;
        // the difference is Alpha's third inference.
        // 3,483 at 5e1bc8cce, the first first-parent commit with this count (the CLOSEOUT-B FIXED-4 merge: the BP-R236
        // provenance rule adds inference work per pass); unchanged to the frozen candidate (bisect, BP-R263).
        Assert.Equal(3483, charges)

        // Paranoid's re-derivation, independent of recorded reads and skips (VC1-R).
        Assert.Equal(Ok(), MirSummaryScheduler.verifyRederivationWithWork ignore builtins produced.States produced.Body)

    [<Fact; Trait("Category", "MIR")>]
    member _.``the pass budget that first reaches the fixed point is unchanged``() =
        // A pass with nothing to infer still counts against the budget, so a component
        // exhausts exactly where the former schedule did: below the parent's first
        // sufficient budget every member takes its ceiling as Explicit.
        let states passes =
            let _, hir, produced, _ = produce (fun _ -> passes) ring

            [ "Alpha"; "Beta"; "Gamma"; "Delta" ]
            |> List.map (fun name -> produced.States[functionId hir name].RelationState)

        let reached passes =
            states passes |> List.forall ((=) Verified)

        let first = [ 0..8 ] |> List.find reached
        // Budget 2 (three passes) at the parent 68061041 as here.
        Assert.Equal(2, first)
        Assert.True([ first..8 ] |> List.forall reached)
        Assert.True([ 0 .. first - 1 ] |> List.forall (states >> List.forall ((=) Explicit)))

    [<Fact; Trait("Category", "MIR")>]
    member _.``a component exhausted after a skip takes every ceiling as Explicit``() =
        let names = [ "First"; "Second"; "Third"; "Fourth" ]

        let run passes =
            let _, hir, produced, charges = produce (fun _ -> passes) chain
            table names hir produced, produced, hir, charges

        let verifiedAt passes =
            let _, produced, hir, _ = run passes

            names
            |> List.forall (fun name -> produced.States[functionId hir name].RelationState = Verified)

        let first = [ 0..8 ] |> List.find verifiedAt
        // Budget 4 (five passes) at the parent 68061041 as here.
        Assert.Equal(4, first)

        // Every budget that stops before the fixed point, including the last one, where
        // members were already skipped, gives each member its signature's ceiling as Explicit:
        // the same table as the one-pass budget.
        let ceilings, _, _, _ = run 0

        for passes in 0 .. first - 1 do
            let rows, produced, hir, _ = run passes
            Assert.Equal<string list>(ceilings, rows)

            for name in names do
                Assert.Equal(Explicit, produced.States[functionId hir name].RelationState)

        // 2,792 charges at the parent with budget 3 (every member in every pass); here only
        // the member whose callee changed is inferred after the first pass.
        let _, _, _, charges = run (first - 1)
        // 1,180 at 5e1bc8cce, the first first-parent commit with this count (the CLOSEOUT-B FIXED-4 merge: the BP-R236
        // provenance rule adds inference work per pass); unchanged to the frozen candidate (bisect, BP-R263).
        Assert.Equal(1180, charges)

    // BORROW-CLOSEOUT-002 C4b (row residual/budget-ceiling-mixed-change-look-drops-contract):
    // Save's conservative reading pairs its Change and Look sources in one shared borrow of the
    // result, which the body bound refuses (FN3 stage 2). An exhausted budget then dropped the
    // whole contract (Unavailable, FINAL-FIX-3's budget-probe.log), retention included, so
    // every caller rejected the retaining store. One rule for every ceiling: the plain reading
    // there, checked like a stated contract, with the conservative retention (Save keeps s in h:
    // BackedBy(P0, [P1])), since the exhausted inference read unconverged callee contracts.
    // Plain's reading is canonical and keeps the body bound's exclusive promotion.
    [<Fact; Trait("Category", "MIR")>]
    member _.``an exhausted mixed Change and Look signature keeps the plain ceiling``() =
        let source =
            "module Main; view struct Holder { Saved: Span[u8]; } func Save(change h: Holder, s: Span[u8]): Span[u8] { h.Saved = s; return s; } func Plain(change h: Holder): Span[u8] { return h.Saved; } export func Main(): i32 { return 42; }"

        let _, hir, exhausted, _ = produce (fun _ -> 0) source
        let _, _, fixedPoint, _ = produce ordinary source
        let save = functionId hir "Save"
        let plain = functionId hir "Plain"

        Assert.Equal(Explicit, exhausted.States[save].RelationState)
        Assert.Equal(Explicit, exhausted.States[plain].RelationState)
        Assert.Equal(Verified, fixedPoint.States[save].RelationState)

        Assert.Equal<string list>(
            [ "Save|RelationDescriptor\n  [SharedBorrow ({ Root = ResultRoot\n                   Path = [] }, [{ Root = ParameterRoot 0\n                                   Path = [] }; { Root = ParameterRoot 1\n                                                  Path = [] }]);\n   BackedBy ({ Root = ParameterRoot 0\n               Path = [] }, [{ Root = ParameterRoot 1\n                               Path = [] }]);\n   BackedBy ({ Root = ResultRoot\n               Path = [] }, [{ Root = ParameterRoot 0\n                               Path = [] }; { Root = ParameterRoot 1\n                                              Path = [] }])]|Explicit|Verified"
              "Plain|RelationDescriptor\n  [ExclusiveBorrow ({ Root = ResultRoot\n                      Path = [] }, [{ Root = ParameterRoot 0\n                                      Path = [] }]);\n   BackedBy ({ Root = ResultRoot\n               Path = [] }, [{ Root = ParameterRoot 0\n                               Path = [] }])]|Explicit|Verified" ],
            table [ "Save"; "Plain" ] hir exhausted
        )

    // The negative companion of the pin above (rev-c4b-2 C4b-2-5): where the body bound
    // refuses the reading, the ceiling is the plain shared reading, never the split the
    // bound refused (a shared borrow of the Look input beside an exclusive borrow of the
    // Change input on the result, FN3 stage 2). An exhausted member of this component
    // therefore publishes no exclusive borrow at all; a plain reading that
    // RelationDescriptor.create refused would instead stay Unavailable by the Result
    // plumbing of solveStates (no source signature reaches it: a reading's atoms sit on
    // leaf-disjoint result paths, one kind per path).
    [<Fact; Trait("Category", "MIR")>]
    member _.``an exhausted mixed Look and Change ceiling never publishes the split pair``() =
        let source =
            "module Main; func F(left: [u8; 4], change right: [u8; 4], n: i32): Span[u8] { if n <= 0 { return left.AsSpan(); } return G(left, change right, n - 1); } func G(left: [u8; 4], change right: [u8; 4], n: i32): Span[u8] { if n <= 0 { return right.AsSpan(); } return F(left, change right, n - 1); } export func Main(): i32 { return 42; }"

        let _, hir, exhausted, _ = produce (fun _ -> 0) source
        let _, _, fixedPoint, _ = produce ordinary source
        let f = functionId hir "F"

        Assert.Equal(Explicit, exhausted.States[f].RelationState)
        Assert.Equal(Verified, fixedPoint.States[f].RelationState)

        let relations =
            exhausted.Body.Functions
            |> List.find (fun function' -> function'.FunctionId = f)
            |> _.Relations
            |> RelationDescriptor.relations

        let result = { Root = ResultRoot; Path = [] }

        let parameter index =
            { Root = ParameterRoot index
              Path = [] }

        Assert.Contains(SharedBorrow(result, [ parameter 0; parameter 1 ]), relations)

        Assert.DoesNotContain(
            relations,
            fun relation ->
                match relation with
                | ExclusiveBorrow _ -> true
                | _ -> false
        )

    [<Fact; Trait("Category", "MIR")>]
    member _.``a mixed component reaches the parent's contracts``() =
        let builtins, hir, produced, charges = produce ordinary mixed
        let rows = table [ "Ring"; "Stated"; "Generic"; "Count"; "Borrow" ] hir produced

        // The table at the parent 68061041.
        let digest =
            System.Convert
                .ToHexString(
                    System.Security.Cryptography.SHA256.HashData(
                        System.Text.Encoding.UTF8.GetBytes(
                            String.concat
                                "
"
                                rows
                        )
                    )
                )
                .ToLowerInvariant()

        Assert.Equal("9cbe9c32e737ba16afee5e58c792ffc0f539b554531fa801438409f4a34a4465", digest)
        Assert.Equal(Explicit, produced.States[functionId hir "Stated"].RelationState)

        for name in [ "Ring"; "Generic"; "Count"; "Borrow" ] do
            Assert.Equal(Verified, produced.States[functionId hir name].RelationState)

        // 3,018 charges at the parent 68061041.
        // 1,998 at 5e1bc8cce, the first first-parent commit with this count (the CLOSEOUT-B FIXED-4 merge: the BP-R236
        // provenance rule adds inference work per pass); unchanged to the frozen candidate (bisect, BP-R263).
        Assert.Equal(1998, charges)
        Assert.Equal(Ok(), MirSummaryScheduler.verifyRederivationWithWork ignore builtins produced.States produced.Body)

module internal ContractScheduleParity =
    let goldenPath () = PrimitiveParity.goldenFile "t4-11a"

    let private hash (text: string) =
        System.Convert
            .ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes text))
            .ToLowerInvariant()

    /// The contracts one case's summary production admits, without dense IDs: each body's
    /// relation and access contract and states in the order of its HIR name (ruling R20), and
    /// each conformance's associated relations (P3b), sorted. Applications (P3c) follow their
    /// template's contract at their substitution.
    let caseHash path =
        PrimitiveParity.caseSession "contract-parity" path (fun session ->
            match session.Hir(), session.MirGeneric() with
            | Ok hir, Ok generic ->
                let names =
                    (Hir.value hir).Bodies
                    |> List.map (fun body -> body.FunctionId, body.Name)
                    |> Map.ofList

                let table = Pipeline.contracts generic

                let functions =
                    table.Functions
                    |> Map.toList
                    |> List.map (fun (id, contract) ->
                        let name = Map.tryFind id names |> Option.defaultValue ""

                        sprintf
                            "%s|%A|%A|%A|%A"
                            name
                            contract.Relations
                            contract.RelationState
                            contract.AccessSummary
                            contract.AccessState)
                    |> List.sort

                let conformances =
                    table.Conformances |> Map.toList |> List.map (snd >> sprintf "%A") |> List.sort

                hash (String.concat "\n" (functions @ [ "--" ] @ conformances))
            // A failure hashes its kind and diagnostic IDs only: no dense ID reaches the digest.
            | Error failure, _
            | _, Error failure ->
                match failure with
                | UserDiagnostics diagnostics
                | PackageDiagnostics(_, diagnostics) ->
                    diagnostics
                    |> List.map _.Id
                    |> String.concat ","
                    |> sprintf "diagnostics:%s"
                    |> hash
                | InfrastructureFailure _ -> hash "infrastructure"
                | CompilerInvariantFailure _ -> hash "invariant"
                | CompilationCancelled -> hash "cancelled"
                | CompilationCapacity _ -> hash "capacity")

[<Trait("Slice", "borrow")>]
[<Trait("Category", "PerfParity")>]
type ContractScheduleParityTests() =
    [<Fact>]
    member _.``pinned borrow cases admit the parent's contracts``() =
        if System.Environment.GetEnvironmentVariable "BUK_PERF_PARITY_CAPTURE" = "1" then
            let rows =
                DenseParity.cases ()
                |> List.map (fun path ->
                    System.Collections.Generic.KeyValuePair(path, ContractScheduleParity.caseHash path))
                |> System.Collections.Generic.Dictionary

            System.IO.File.WriteAllText(
                ContractScheduleParity.goldenPath (),
                System.Text.Json.JsonSerializer.Serialize(
                    rows,
                    System.Text.Json.JsonSerializerOptions(WriteIndented = true, NewLine = "\n")
                )
                + "\n"
            )

        let golden = PrimitiveParity.golden "t4-11a"
        Assert.Equal(100, golden.Count)

        for KeyValue(path, expected) in golden do
            let hash = ContractScheduleParity.caseHash path
            Assert.True((expected = hash), $"{path}: {hash} differs from golden {expected}")
