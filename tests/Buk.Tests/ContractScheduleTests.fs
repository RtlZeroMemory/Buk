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

[<Trait("Slice", "borrow")>]
type ContractScheduleTests() =
    let verified source =
        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        builtins, Hir.lower bound |> Hir.verify builtins |> Helpers.get

    let functionId hir name =
        (Hir.value hir).Bodies
        |> List.find (fun body -> body.Name = name)
        |> _.FunctionId

    // Runs the schedule under `budget`, counting every work charge.
    let produce budget source =
        let builtins, hir = verified source
        let mutable charges = 0

        let produced =
            MirLowering.lower builtins hir
            |> MirSummaryScheduler.produceWithBudgetAndWork (fun () -> charges <- charges + 1) budget builtins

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
        Assert.Equal(3453, charges)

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
                        Map.tryFind id names |> Option.defaultValue "",
                        sprintf
                            "%A|%A|%A|%A"
                            contract.Relations
                            contract.RelationState
                            contract.AccessSummary
                            contract.AccessState)
                    |> List.sort
                    |> List.map snd

                let conformances =
                    table.Conformances |> Map.toList |> List.map (snd >> sprintf "%A") |> List.sort

                hash (String.concat "\n" (functions @ [ "--" ] @ conformances))
            | Error problems, _
            | _, Error problems -> hash (sprintf "%A" problems))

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
