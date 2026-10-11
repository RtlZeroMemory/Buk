// What this file is:
// HIR call-contract tests of PERF-VERIFY-001 T3.9. `HirCallSummaryTests` is one xUnit collection.
// What it does:
// Forges published binder claims and body facts on lowered HIR and admits it under both values
// of the R11 parameter: Production checks the claims, Paranoid also re-solves and compares.
// Why and how:
// A claim must cover its body's own facts and its callees' claims; an over-claim is rejected
// with the decision's own diagnostic in both values, and an under-claim is stricter in
// Production and HIR088 in Paranoid. HIR046 reads the callee's checked NoPanic claim, the
// binder's Panic-edge decision (VERIFY-CONSOLIDATE-001 item 4).
namespace Buk.Tests

open System.IO
open System.Text.RegularExpressions
open Buk.Base
open Buk.Semantics
open Xunit

[<Trait("Slice", "semantics"); Trait("Category", "HirContracts")>]
type HirCallSummaryTests() =
    static let lowered source =
        let bound = Helpers.bind source |> Helpers.get
        Helpers.builtins bound.Module.Context, Hir.lower bound

    static let bodyNamed name (hir: HirProgram) =
        hir.Bodies |> List.find (fun body -> body.Name = name)

    static let replaceBody name (rewrite: HirBody -> HirBody) (hir: HirProgram) =
        { hir with
            Bodies =
                hir.Bodies
                |> List.map (fun body -> if body.Name = name then rewrite body else body) }

    // Moves `donor`'s statements into `name` and back, so every local and cleanup identity
    // stays unique (HIR020); `rewrite` then sets `name`'s claims.
    static let transplant donor name (rewrite: HirBody -> HirBody) (hir: HirProgram) =
        let donated = bodyNamed donor hir
        let receiver = bodyNamed name hir

        hir
        |> replaceBody donor (fun body ->
            { body with
                Statements = receiver.Statements })
        |> replaceBody name (fun body ->
            rewrite
                { body with
                    Statements = donated.Statements })

    static let admit check builtins hir =
        HirVerification.verify check builtins hir

    static let rejected (admission: HirAdmission) =
        match admission.Result with
        | Error message -> message
        | Ok _ -> failwith "forged HIR was admitted"

    // A Take MustDrop parameter stays live across `Probe()`; the binder admits it because Probe
    // cannot panic. `Boom` lends a panicking body of Probe's signature to the forgeries.
    static let panicEdgeSource =
        "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Probe(): i32 { return 1; } func Boom(): i32 { return panic; } func Work(take owner: Resource): i32 { let value: i32 = Probe(); owner.Close(); return value; } export func Main(): i32 { return Work(Resource { Value: 41 }) + 1; }"

    // A `@cleanup` body relies on its callee's claims (cleanup-action predicate, HIR007).
    static let cleanupSource =
        "module Main; func Note(): i32 { return 1; } func Boom(): i32 { return panic; } @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { if Note() == 2 { return; } return; } } export func Main(): i32 { use owner = Resource { Value: 41 }; return owner.Value + 1; }"

    [<Fact>]
    member _.``exact published claims pass under both parameter values``() =
        for source in [ panicEdgeSource; cleanupSource ] do
            let builtins, hir = lowered source

            for check in [ HirContractCheck.PublishedClaims; HirContractCheck.ResolvedComparison ] do
                let admission = admit check builtins hir
                Assert.True(Result.isOk admission.Result, $"%A{check}: %A{admission.Result}")
                Assert.Empty(admission.ContractDifferences)

    [<Fact>]
    member _.``a MustDrop Take parameter across a forged Panic edge is HIR046 under both values``() =
        let builtins, hir = lowered panicEdgeSource

        // The forged callee panics: once with its NoPanic claim kept (an over-claim the check
        // refuses), once with the claim withdrawn as an honest producer would.
        for keepClaim in [ true; false ] do
            let forged =
                hir
                |> transplant "Boom" "Probe" (fun probe -> { probe with NoPanic = keepClaim })

            for check in [ HirContractCheck.PublishedClaims; HirContractCheck.ResolvedComparison ] do
                let admission = admit check builtins forged
                Assert.StartsWith("HIR046 MustDrop", rejected admission)
                Assert.Empty(admission.ContractDifferences)

    [<Fact>]
    member _.``an under-claimed NoPanic is a Panic edge in Production and HIR088 in the comparison``() =
        let builtins, hir = lowered panicEdgeSource

        // Probe's body is unchanged (it cannot panic) but its published claim says it may:
        // HIR046 reads the claim, never its own classification of the callee's body.
        let forged =
            hir |> replaceBody "Probe" (fun probe -> { probe with NoPanic = false })

        let production = admit HirContractCheck.PublishedClaims builtins forged
        Assert.StartsWith("HIR046 MustDrop owner escapes a Panic edge", rejected production)
        Assert.Empty(production.ContractDifferences)

        let paranoid = admit HirContractCheck.ResolvedComparison builtins forged
        Assert.StartsWith("HIR088 published call contract disagrees with its re-solved summary", rejected paranoid)

        Assert.Contains(
            paranoid.ContractDifferences,
            fun difference ->
                difference.Function = "Main.Probe"
                && difference.Contract = "no_panic"
                && not difference.Claimed
                && difference.Solved
        )

    [<Fact>]
    member _.``an over-claim that does not cover its callee's claim is rejected under both values``() =
        let builtins, hir = lowered cleanupSource

        // Close keeps claiming no_panic while its callee Note now panics and says so.
        let forged =
            hir |> transplant "Boom" "Note" (fun note -> { note with NoPanic = false })

        for check in [ HirContractCheck.PublishedClaims; HirContractCheck.ResolvedComparison ] do
            let admission = admit check builtins forged
            Assert.Equal("HIR007 invalid body", rejected admission)
            Assert.Empty(admission.ContractDifferences)

    [<Fact>]
    member _.``an over-claim on the body's own facts is rejected under both values``() =
        let builtins, hir = lowered cleanupSource

        // Note panics but still claims no_panic: the claim does not cover its own facts.
        let forged = hir |> transplant "Boom" "Note" id

        for check in [ HirContractCheck.PublishedClaims; HirContractCheck.ResolvedComparison ] do
            let admission = admit check builtins forged
            Assert.Equal("HIR007 invalid body", rejected admission)
            Assert.Empty(admission.ContractDifferences)

    [<Fact>]
    member _.``an under-claim is refused in Production and reported as HIR088 by the comparison``() =
        let builtins, hir = lowered cleanupSource
        let forged = hir |> replaceBody "Note" (fun note -> { note with NoPanic = false })

        Assert.Equal("HIR007 invalid body", rejected (admit HirContractCheck.PublishedClaims builtins forged))

        let paranoid = admit HirContractCheck.ResolvedComparison builtins forged
        Assert.StartsWith("HIR088 published call contract disagrees with its re-solved summary", rejected paranoid)
        Assert.NotEmpty(paranoid.ContractDifferences)

        // Shadow reports the same differences as data and keeps Production's outcome.
        let shadow = admit HirContractCheck.ResolvedReport builtins forged
        Assert.Equal("HIR007 invalid body", rejected shadow)
        Assert.Equal<HirContractDifference list>(paranoid.ContractDifferences, shadow.ContractDifferences)

        for difference in shadow.ContractDifferences do
            Assert.False(difference.Claimed)
            Assert.True(difference.Solved)

    [<Fact>]
    member _.``recursive claimed bodies hold and a failing member fails its dependents``() =
        let source =
            "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Even(flag: bool): bool { if flag { return Odd(false); } return true; } func Odd(flag: bool): bool { if flag { return Even(false); } return Leaf(); } func Leaf(): bool { return false; } func Boom(): bool { return panic; } func Work(take owner: Resource): i32 { let even: bool = Even(true); owner.Close(); if even { return 42; } return 0; } export func Main(): i32 { return Work(Resource { Value: 41 }); }"

        let builtins, hir = lowered source

        for check in [ HirContractCheck.PublishedClaims; HirContractCheck.ResolvedComparison ] do
            Assert.True(Result.isOk (admit check builtins hir).Result)

        let forged = hir |> transplant "Boom" "Leaf" id

        for check in [ HirContractCheck.PublishedClaims; HirContractCheck.ResolvedComparison ] do
            let admission = admit check builtins forged
            Assert.StartsWith("HIR046 MustDrop", rejected admission)
            Assert.Empty(admission.ContractDifferences)

    // A 4,000-deep call chain: the claim resolver and the comparison walk callees iteratively,
    // so a chain this deep neither overflows the stack nor reports a difference
    // (FINAL-ANALYSES F2).
    [<Fact>]
    member _.``a 4,000-function call chain passes under both parameter values``() =
        let depth = 4000

        let functions =
            [ for index in 0 .. depth - 2 -> $"func F{index}(): i32 {{ return F{index + 1}(); }}" ]
            @ [ $"func F{depth - 1}(): i32 {{ return 42; }}" ]

        let source =
            "module Main; "
            + String.concat " " functions
            + " export func Main(): i32 { return F0(); }"

        let builtins, hir = lowered source

        for check in [ HirContractCheck.PublishedClaims; HirContractCheck.ResolvedComparison ] do
            let admission = admit check builtins hir
            Assert.True(Result.isOk admission.Result, $"%A{check}: %A{admission.Result}")
            Assert.Empty(admission.ContractDifferences)

    // Ruling R30: production code passes its own HirContractCheck; the policy-less Hir facade
    // (the Paranoid value) is a test convenience only.
    [<Fact; Trait("Slice", "architecture")>]
    member _.``no production source calls the policy-less HIR verification facade``() =
        let root = Helpers.repositoryRoot System.AppContext.BaseDirectory
        let source = Path.Combine(root, "src")
        let facade = Path.Combine(source, "Buk.Semantics", "Hir", "Hir.fs")
        let call = Regex(@"\bHir\.verify(Library)?\b", RegexOptions.CultureInvariant)

        let callers =
            Directory.EnumerateFiles(source, "*.fs", SearchOption.AllDirectories)
            |> Seq.filter (fun path ->
                not (
                    System.String.Equals(
                        Path.GetFullPath path,
                        Path.GetFullPath facade,
                        System.StringComparison.OrdinalIgnoreCase
                    )
                ))
            |> Seq.filter (fun path -> call.IsMatch(File.ReadAllText path))
            |> Seq.map (fun path -> Path.GetRelativePath(root, path))
            |> List.ofSeq

        Assert.Empty(callers)
