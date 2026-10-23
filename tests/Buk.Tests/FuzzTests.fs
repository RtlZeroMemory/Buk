// What this file is:
// The test class of the borrow fuzz targets (BORROW-CORE-001 T2.14): the reference checker's
// own pins, a fixed-seed budget of every target in the ordinary suite, the landed regressions
// and the soak entries that `pwsh ./tools/buk.ps1 fuzz` drives.
// What it does:
// `FuzzTests` pins FuzzReference on hand-written inputs (each conflict rule, kills, joins,
// duplicates, the C05 dead alias and the reserved-but-not-active write), checks it against the
// seeded DenseParity inputs inside its fragment, and runs each target for a small fixed budget.
// The `soak` facts do work only in a process `buk.ps1 fuzz` started (BUK_FUZZ_TARGET names the
// target) and sit in the separate FuzzSoak class. The genuine twin checks the bki-relation
// target end to end: the section seal (damaged copies) and structural descriptor admission
// (re-sealed descriptor variants), each admitted variant run natively and in an oracle build.
// Why and how:
// The ordinary suite keeps every target honest at a fixed, cheap budget; long runs and control
// images belong to the recorded soaks, whose budgets the gate table sets. A finding of a soak is
// minimised and lands here as a named regression.
namespace Buk.Tests

open System
open System.IO
open Buk.Base
open Buk.Mir
open Buk.Semantics
open Xunit

[<Trait("Slice", "borrow"); Trait("Category", "Fuzz")>]
type FuzzTests() =
    let point = PointId.create
    let loan = LoanId.create

    let root value =
        { Root = LocalId.create value
          Projections = [] }

    let field value fieldId =
        { Root = LocalId.create value
          Projections = [ FieldProjection(FieldId.create fieldId) ] }

    let chain count =
        { FuzzRelation.empty with
            Points = [ for p in 0 .. count - 1 -> point p ]
            Edges = [ for p in 0 .. count - 2 -> point p, point (p + 1) ] }

    let access at place kind =
        { Point = point at
          Place = place
          Kind = kind }

    let verdict input =
        match FuzzReference.decide input with
        | FuzzReference.Accept -> "accept"
        | FuzzReference.Reject _ -> "reject"
        | FuzzReference.Unmodeled reason -> $"unmodeled: {reason}"

    let exclusiveAcrossWrite writePlace =
        { chain 3 with
            Loans = [ FuzzRelation.issue 1 (root 1) ExclusiveLoan 0 ]
            LoanUses = [ loan 1, point 2 ]
            Accesses = [ access 1 writePlace WriteAccess ] }

    [<Fact>]
    member _.``case seeds are the same in every process``() =
        // Literal values: a per-process hash (HashCode.Combine) would differ from run to run, so
        // a control's production replay and a stored finding would meet other cases.
        Assert.Equal(595722552, FuzzCore.caseSeed 1 0)
        Assert.Equal(2103022959, FuzzCore.caseSeed 1 1)
        Assert.Equal(1872498290, FuzzCore.caseSeed 7 12345)

    [<Fact>]
    member _.``reference lets a carrier write through a disjoint sibling authority``() =
        // Relation soak seed 1, case 21273: the write through loan 1's carrier lands in loan 1's
        // part, which a DisjointLoans fact proves apart from the live shared loan 0.
        let sibling =
            { chain 1 with
                Loans =
                    [ FuzzRelation.issue 0 (root 0) SharedLoan 0
                      FuzzRelation.issue 1 (root 0) ExclusiveLoan 0 ]
                LoanUses = [ loan 1, point 0; loan 0, point 0 ]
                DisjointLoans = [ loan 0, loan 1 ]
                LoanCarriers = [ loan 1, root 9 ]
                Accesses = [ access 0 (root 0) (WriteThroughAccess(root 9)) ] }

        Assert.Equal("accept", verdict sibling)
        Assert.Equal("reject", verdict { sibling with DisjointLoans = [] })

        Assert.Equal(
            "reject",
            verdict
                { sibling with
                    LoanCarriers = [ loan 1, root 8 ] }
        )
        // A dead sibling authorizes nothing.
        Assert.Equal(
            "reject",
            verdict
                { sibling with
                    LoanUses = [ loan 0, point 0 ] }
        )

    [<Fact>]
    member _.``reference rejects a write under a live exclusive loan and accepts a disjoint field``() =
        Assert.Equal("reject", verdict (exclusiveAcrossWrite (root 1)))
        Assert.Equal("reject", verdict (exclusiveAcrossWrite (field 1 0)))

        let disjoint =
            { exclusiveAcrossWrite (field 1 1) with
                Loans = [ FuzzRelation.issue 1 (field 1 0) ExclusiveLoan 0 ] }

        Assert.Equal("accept", verdict disjoint)
        Assert.Equal("accept", verdict (exclusiveAcrossWrite (root 2)))

    [<Fact>]
    member _.``reference reads under shared loans and rejects writes under them``() =
        let shared kind =
            { chain 3 with
                Loans = [ FuzzRelation.issue 1 (root 1) SharedLoan 0 ]
                LoanUses = [ loan 1, point 2 ]
                Accesses = [ access 1 (root 1) kind ] }

        Assert.Equal("accept", verdict (shared ReadAccess))
        Assert.Equal("reject", verdict (shared WriteAccess))
        Assert.Equal("reject", verdict (shared MoveAccess))

    [<Fact>]
    member _.``reference ends a loan at its last use and at its kill``() =
        let ended =
            { exclusiveAcrossWrite (root 1) with
                LoanUses = [ loan 1, point 0 ] }

        Assert.Equal("accept", verdict ended)

        // A use after a kill can never be live.
        let killed =
            { exclusiveAcrossWrite (root 1) with
                LoanKills = [ loan 1, point 1 ] }

        Assert.Equal("reject", verdict killed)

        // Uses before kills at one point: the loan is not live at its kill point.
        let killAtUse =
            { chain 3 with
                Loans = [ FuzzRelation.issue 1 (root 1) ExclusiveLoan 0 ]
                LoanUses = [ loan 1, point 1 ]
                LoanKills = [ loan 1, point 1 ]
                Accesses = [ access 1 (root 1) WriteAccess ] }

        Assert.Equal("accept", verdict killAtUse)

        // ...but it is live on every point from its issue up to that point: the backward walk
        // from its use passes through the kill (COINCIDENT-USE-LIVENESS-001; found by the
        // relation target after SOLVER M1, cases 1104, 1723 and 2393 of the suite budget).
        let throughKillAtUse =
            { chain 3 with
                Loans = [ FuzzRelation.issue 1 (root 1) ExclusiveLoan 0 ]
                LoanUses = [ loan 1, point 2 ]
                LoanKills = [ loan 1, point 2 ]
                Accesses = [ access 1 (root 1) WriteAccess ] }

        Assert.Equal("reject", verdict throughKillAtUse)

    [<Fact>]
    member _.``reference keeps loans of exclusive branches apart and rejects ordered ones``() =
        let diamond =
            { FuzzRelation.empty with
                Points = [ for p in 0..3 -> point p ]
                Edges = [ point 0, point 1; point 0, point 2; point 1, point 3; point 2, point 3 ]
                Loans =
                    [ FuzzRelation.issue 1 (root 1) ExclusiveLoan 1
                      FuzzRelation.issue 2 (root 1) ExclusiveLoan 2 ]
                LoanUses = [ loan 1, point 3; loan 2, point 3 ] }

        Assert.Equal("accept", verdict diamond)

        let ordered =
            { chain 3 with
                Loans =
                    [ FuzzRelation.issue 1 (root 1) ExclusiveLoan 0
                      FuzzRelation.issue 2 (root 1) SharedLoan 1 ]
                LoanUses = [ loan 1, point 2; loan 2, point 2 ] }

        Assert.Equal("reject", verdict ordered)

        Assert.Equal(
            "accept",
            verdict
                { ordered with
                    SameAuthorityLoans = [ loan 1, loan 2 ] }
        )

        Assert.Equal(
            "accept",
            verdict
                { ordered with
                    DisjointLoans = [ loan 1, loan 2 ] }
        )

    [<Fact>]
    member _.``reference rejects duplicate identities and alien references``() =
        let duplicate =
            { chain 2 with
                Loans =
                    [ FuzzRelation.issue 1 (root 1) SharedLoan 0
                      FuzzRelation.issue 1 (root 2) SharedLoan 1 ] }

        Assert.Equal("reject", verdict duplicate)

        let acrossReservations =
            { chain 2 with
                Loans = [ FuzzRelation.issue 1 (root 1) SharedLoan 0 ]
                ChangeReservations =
                    [ { Loan = loan 1
                        Place = root 2
                        ReservedAt = point 0
                        ActivatedAt = None
                        CompletedAt = None } ] }

        Assert.Equal("reject", verdict acrossReservations)

        Assert.Equal(
            "reject",
            verdict
                { chain 2 with
                    LoanUses = [ loan 4, point 0 ] }
        )

        Assert.Equal(
            "reject",
            verdict
                { chain 2 with
                    Edges = [ point 0, point 7 ] }
        )

    [<Fact>]
    member _.``reference write-through needs a live exclusive authority (post-T2.2 contract)``() =
        let carrier = root 9

        let issue id =
            FuzzRelation.issue id (root 1) ExclusiveLoan 0

        let deadAlias killAtWrite =
            { chain 3 with
                Loans = [ issue 1; issue 2 ]
                LoanUses = [ loan 1, point 2; loan 2, point (if killAtWrite then 1 else 0) ]
                LoanKills = (if killAtWrite then [ loan 2, point 1 ] else [])
                Accesses = [ access 1 (root 1) (WriteThroughAccess carrier) ]
                SameAuthorityLoans = [ loan 1, loan 2 ]
                LoanCarriers = [ loan 2, carrier ] }

        // C05: the carrier's authority is dead at the write; its live alias does not authorize it.
        Assert.Equal("reject", verdict (deadAlias false))
        // The authority is used at the write's own point (uses before kills): it still authorizes.
        Assert.Equal("accept", verdict (deadAlias true))

        let liveSelf =
            { chain 3 with
                Loans = [ issue 1 ]
                LoanUses = [ loan 1, point 2 ]
                Accesses = [ access 1 (root 1) (WriteThroughAccess carrier) ]
                LoanCarriers = [ loan 1, carrier ] }

        Assert.Equal("accept", verdict liveSelf)

        Assert.Equal(
            "reject",
            verdict
                { liveSelf with
                    LoanCarriers = [ loan 1, root 8 ] }
        )

        let reservation activation =
            { chain 3 with
                ChangeReservations =
                    [ { Loan = loan 1
                        Place = root 1
                        ReservedAt = point 0
                        ActivatedAt = Some(point activation)
                        CompletedAt = None } ]
                Accesses = [ access 1 (root 1) (WriteThroughAccess carrier) ]
                LoanCarriers = [ loan 1, carrier ] }

        // Reserved but not active at the write: a reservation authorizes only once active.
        Assert.Equal("reject", verdict (reservation 2))
        Assert.Equal("accept", verdict (reservation 1))

    [<Fact>]
    member _.``reference lets a shared loan coexist with a reservation but not with its activation``() =
        let shared activation =
            { chain 3 with
                Loans = [ FuzzRelation.issue 1 (root 1) SharedLoan 0 ]
                LoanUses = [ loan 1, point 2 ]
                ChangeReservations =
                    [ { Loan = loan 2
                        Place = root 1
                        ReservedAt = point 0
                        ActivatedAt = activation
                        CompletedAt = None } ] }

        Assert.Equal("accept", verdict (shared None))
        Assert.Equal("reject", verdict (shared (Some(point 2))))

    [<Fact>]
    member _.``reference declines inputs outside its fragment``() =
        Assert.StartsWith(
            "unmodeled",
            verdict
                { chain 2 with
                    Loans = [ FuzzRelation.issue 1 (root 1) BackingLoan 0 ] }
        )

        Assert.StartsWith(
            "unmodeled",
            verdict
                { chain 2 with
                    SyntheticPoints = Set.ofList [ point 0 ] }
        )

    [<Fact>]
    member _.``reference agrees with the solver on the seeded DenseParity inputs it models``() =
        let mutable modeled = 0

        for seed in 0..99 do
            let input = DenseParity.historicalRelationInput seed

            match FuzzReference.decide input with
            | FuzzReference.Unmodeled _ -> ()
            | expected ->
                modeled <- modeled + 1
                let solved = RelationSolve.admitted input

                match expected with
                | FuzzReference.Accept -> Assert.True(solved.Errors.IsEmpty, $"seed {seed}: %A{solved.Errors}")
                | _ -> Assert.False(solved.Errors.IsEmpty, $"seed {seed}: reference rejects")

        Assert.True(modeled > 0, "no DenseParity seed lies inside the reference fragment")

    [<Fact>]
    member _.``relation target holds its oracles at the fixed suite budget``() =
        let summary = FuzzRelation.run (FuzzCore.suiteOptions FuzzRelation.target 1 3000)
        Assert.Equal(3000, summary.Completed)
        Assert.True(summary.Findings.IsEmpty, FuzzCore.describe summary)

    [<Fact>]
    member _.``bki-relation invariants name each hostile structure and pass genuine descriptors``() =
        let p index =
            { Root = ParameterRoot index
              Path = [] }

        let result path = { Root = ResultRoot; Path = path }
        Assert.True((FuzzBki.violation [ ExclusiveBorrow(result [], []) ]).IsSome)
        Assert.True((FuzzBki.violation [ Disjoint(result [], result [ "S" ]) ]).IsSome)

        Assert.True(
            (FuzzBki.violation [ ExclusiveBorrow(result [], [ p 0 ]); SharedBorrow(result [ "S" ], [ p 1 ]) ]).IsSome
        )

        Assert.True(
            (FuzzBki.violation
                [ ExclusiveBorrow(result [], [ p 0 ])
                  ExclusiveBorrow(result [ "S" ], [ p 1 ]) ])
                .IsSome
        )

        Assert.True((FuzzBki.violation [ ExclusiveBorrow(result [], [ p 0; p 1 ]) ]).IsNone)

        Assert.True(
            (FuzzBki.violation
                [ ExclusiveBorrow(result [ "Bytes" ], [ p 0 ])
                  SharedBorrow(result [ "Count" ], [ p 1 ]) ])
                .IsNone
        )

        Assert.True((FuzzBki.violation [ Disjoint(result [ "Bytes" ], result [ "Count" ]) ]).IsNone)
        // The production decoder refuses the hostile row sets (BKI201) and admits the genuine one.
        let framed (row: string) = Text.Encoding.UTF8.GetBytes(row + "\n")
        Assert.Equal(None, FuzzBki.checkBytes (framed "exclusive|o|"))
        Assert.True((ProjectionCodec.decodeRelation (framed "exclusive|o|")) |> Result.isError)
        Assert.Equal(None, FuzzBki.checkBytes (framed "exclusive|o|p0,p1"))
        Assert.True((ProjectionCodec.decodeRelation (framed "exclusive|o|p0,p1")) |> Result.isOk)

    // FN3 stage 2 class B (BP-R114, language/borrowing.md): a shared borrow beside an exclusive
    // one on the exact same place with disjoint sources is the ratified mixed-authority pair, so
    // the oracle admits it as the production decoder does (BP-R247a, an oracle correction of the
    // bki-relation fixed-budget case 190; no check removed). Every other overlap stays invalid:
    // a shared source overlapping an exclusive source, and a shared fact on a descendant place.
    [<Fact>]
    member _.``bki-relation admits the class-B mixed-authority pair and refuses every other overlap``() =
        let framed (rows: string list) =
            Text.Encoding.UTF8.GetBytes((rows |> String.concat "\n") + "\n")

        let p index path =
            { Root = ParameterRoot index
              Path = path }

        for root in [ ReceiverRoot; ParameterRoot 0; ResultRoot ] do
            let target path = { Root = root; Path = path }
            let exclusive = ExclusiveBorrow(target [], [ p 1 [] ])
            Assert.True((FuzzBki.violation [ exclusive; SharedBorrow(target [], [ p 2 [] ]) ]).IsNone)
            Assert.True((FuzzBki.violation [ exclusive; SharedBorrow(target [], [ p 1 [ "S" ] ]) ]).IsSome)
            Assert.True((FuzzBki.violation [ exclusive; SharedBorrow(target [ "S" ], [ p 2 [] ]) ]).IsSome)

            let render relations =
                relations |> List.map RelationAtom.render |> framed

            Assert.True(
                ProjectionCodec.decodeRelation (render [ exclusive; SharedBorrow(target [], [ p 2 [] ]) ])
                |> Result.isOk
            )

            for refused in
                [ [ exclusive; SharedBorrow(target [], [ p 1 [ "S" ] ]) ]
                  [ exclusive; SharedBorrow(target [ "S" ], [ p 2 [] ]) ] ] do
                match ProjectionCodec.decodeRelation (render refused) with
                | Error problem -> Assert.Contains("BKI201", $"%A{problem}")
                | Ok _ -> failwithf "an overlapping exclusive and shared pair was admitted: %A" refused

        // The exact rows of the fixed-budget case 190 (seed 1): the class-B pair over the receiver.
        let case190 =
            framed
                [ "exclusive|r|o/Q291bnQ=/Qnl0ZXM="
                  "shared|r|e/Qnl0ZXM=/Qnl0ZXM=,p1/Q291bnQ=/Q291bnQ=,p2" ]

        Assert.Equal(None, FuzzBki.checkBytes case190)
        Assert.True(ProjectionCodec.decodeRelation case190 |> Result.isOk)

    // Finding bki-relation seed 1 case 9 (BP-R64): one damaged byte made the row reader throw
    // DecoderFallbackException instead of refusing the section as BKI104.
    [<Fact>]
    member _.``regression bki-relation invalid UTF-8 rows fail closed without an exception``() =
        let damaged =
            Text.Encoding.UTF8.GetBytes "crossing|e|no-suspend\ncrossing|p0/Qnl0ZXM=|send\n"

        damaged[30] <- 0xC3uy
        Assert.Equal(None, FuzzBki.checkBytes damaged)
        Assert.True(ProjectionCodec.decodeRelation damaged |> Result.isError)

    [<Fact>]
    member _.``bki-relation target holds its oracles at the fixed suite budget``() =
        let summary = FuzzBki.run (FuzzCore.suiteOptions FuzzBki.target 1 3000)
        Assert.Equal(3000, summary.Completed)
        Assert.True(summary.Findings.IsEmpty, FuzzCore.describe summary)
        Assert.True(summary.Coverage.ContainsKey "hostile=exclusive-split-sources")

    // The genuine twin, built from source twice: in production and under the runtime oracle
    // (BP-R139: the oracle library and consumers are built with the poison-quarantine-v1 request).
    // Its source-free consumer admits and runs 42 in both builds, and its violating consumer is
    // rejected (SEM202). Then:
    // - `damaged` copies of the whole .bki, one bit flipped each: the section seal refuses them
    //   (mostly BKI301), and an admitted copy must give code identical to the genuine admission;
    // - `variants` re-sealed descriptor variants (FuzzBki.variant): a mutated relation section
    //   behind a valid seal reaches structural descriptor admission. An admitted variant must be a
    //   structurally valid descriptor whose consumer runs 42 natively and in the oracle build
    //   without a violation marker; a refusal must name its code; the violating consumer must stay
    //   refused while the variant keeps Pick's exclusive fact over `right`.
    // Returns the outcome counts and the problems (empty when every oracle holds).
    static member GenuineTwin(damaged: int, variants: int, seed: int) =
        FuzzTests.ResealedTwin(
            FuzzBki.genuineTwin (),
            FuzzBki.genuineTwinWith (Some(NativeSupport.oracleRequest ())),
            FuzzBki.variant,
            FuzzBki.violationMustBeRefused,
            "SEM202",
            damaged,
            variants,
            seed
        )

    // FUZZ rows L1 and L3: the FN2/CRS1 exchange twin under the same oracles. Its targeted
    // variants retarget `prior_backed_by(result, slot)` (a Look input, a path, a non-result
    // target), drop it (a weaker re-signed contract, FN7) and forge Change-source retentions over
    // the write token `slot` (CRS1 refuses a write token as a source, the target itself and a
    // path); its violation must stay refused while the variant keeps the prior payload.
    static member ExchangeTwin(damaged: int, variants: int, seed: int) =
        FuzzTests.ResealedTwin(
            FuzzBki.exchangeTwinWith None,
            FuzzBki.exchangeTwinWith (Some(NativeSupport.oracleRequest ())),
            FuzzBki.exchangeVariant,
            FuzzBki.exchangeViolationMustBeRefused,
            "SEM202",
            damaged,
            variants,
            seed
        )

    // FUZZ row L2: the Reclaimed twin under the same oracles. Its targeted variants forge Keep's
    // failure disposition in the declarations section (Reclaimed of a must_drop owner or of another
    // type, Returned, dropped, moved or duplicated rows); its violation, a use of the taken owner,
    // stays refused under every variant.
    static member ReclaimTwin(damaged: int, variants: int, seed: int) =
        FuzzTests.ResealedTwin(
            FuzzBki.reclaimTwinWith None,
            FuzzBki.reclaimTwinWith (Some(NativeSupport.oracleRequest ())),
            FuzzBki.reclaimVariant,
            (fun _ _ -> true),
            "SEM117",
            damaged,
            variants,
            seed
        )

    static member private ResealedTwin
        (
            twin: FuzzBki.Twin,
            oracle: FuzzBki.Twin,
            variantOf: byte array -> int -> int -> FuzzBki.Variant,
            mustRefuse: byte array -> FuzzBki.Variant -> bool,
            violationCode: string,
            damaged: int,
            variants: int,
            seed: int
        ) =
        let counts =
            Collections.Generic.SortedDictionary<string, int>(StringComparer.Ordinal)

        let count key =
            counts[key] <-
                (match counts.TryGetValue key with
                 | true, value -> value
                 | _ -> 0)
                + 1

        let problems = ResizeArray<string>()

        let execute (executable: string) =
            let start =
                Diagnostics.ProcessStartInfo(
                    executable,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                )

            use child = Diagnostics.Process.Start start
            let output = child.StandardOutput.ReadToEndAsync()
            let error = child.StandardError.ReadToEndAsync()
            child.WaitForExit()
            output.Result |> ignore
            child.ExitCode, error.Result

        let link
            (library:
                {| Artifact: Buk.Compiler.BuildArtifact
                   Root: string |})
            objects
            name
            =
            NativeSupport.linkPublishedConsumer library.Artifact objects [] (Path.Combine(library.Root, name))

        // Runs one admitted consumer natively and in the oracle build; both must exit 42 cleanly.
        let runBoth label production oracleCompiled name =
            let exit, _ =
                execute (
                    link
                        {| Artifact = twin.Artifact
                           Root = twin.Root |}
                        production
                        name
                )

            count $"{label}/native-runs"

            if exit <> 42 then
                problems.Add $"{name}: native exit {exit}, expected 42"

            let oracleExit, stderr =
                execute (
                    link
                        {| Artifact = oracle.Artifact
                           Root = oracle.Root |}
                        oracleCompiled
                        name
                )

            count $"{label}/oracle-runs"

            if oracleExit <> 42 || NativeSupport.hasRuntimeOracleViolation stderr then
                problems.Add $"{name}: oracle exit {oracleExit}, expected 42 without a violation: {stderr}"

        let genuine = twin.Compile twin.Bki twin.Consumer |> Helpers.get
        let genuineOracle = oracle.Compile oracle.Bki oracle.Consumer |> Helpers.get
        runBoth "genuine" genuine.Artifact.Objects genuineOracle.Artifact.Objects "source-free"

        match twin.Compile twin.Bki twin.Violation with
        | Error failure -> Assert.Contains(violationCode, $"%A{failure}")
        | Ok _ -> failwith "the genuine source-free contract admitted its violation"

        let bytes = File.ReadAllBytes twin.Bki
        let oracleBytes = File.ReadAllBytes oracle.Bki

        // Whole-archive damage: the seal.
        for index in 0 .. damaged - 1 do
            let random = FuzzCore.caseRandom seed index
            let copy = Array.copy bytes
            let offset = random.Next copy.Length
            copy[offset] <- copy[offset] ^^^ byte (1 <<< random.Next 8)
            let path = Path.Combine(twin.Root, $"damaged-{index}.bki")
            File.WriteAllBytes(path, copy)

            match twin.Compile path twin.Consumer with
            | Ok compiled ->
                count "damaged/admitted"

                if compiled.Artifact.CodegenIdentity <> genuine.Artifact.CodegenIdentity then
                    problems.Add $"damaged byte {offset} admitted different code"
            | Error failure ->
                count $"""damaged/refused/{FuzzBki.refusalCode failure |> Option.defaultValue "unlocated"}"""

            match twin.Compile path twin.Violation with
            | Ok _ -> problems.Add $"damaged byte {offset} admitted the violating consumer"
            | Error _ -> ()

        // Re-sealed descriptor variants: structural admission.
        let signer = Buk.Compiler.CompilationHost.projectionSigner ()

        for index in 0 .. variants - 1 do
            let variant = variantOf bytes seed index
            let name = $"variant-{index}-{variant.Family}"
            count $"resealed/family/{variant.Family}"

            // A relation variant replaces its content-addressed section; a declarations variant
            // (FUZZ row L2) rewrites that named section.
            let resealed image =
                if variant.Relation.StartsWith("relations/", StringComparison.Ordinal) then
                    FuzzBki.reseal signer image variant.Relation variant.Bytes
                else
                    FuzzBki.resealNamed signer image variant.Relation (fun _ -> variant.Bytes)

            match resealed bytes, resealed oracleBytes with
            | Error "the replacement is the genuine section", _ -> count "resealed/genuine-bytes"
            | Error problem, _
            | _, Error problem -> problems.Add $"{name}: the route could not re-seal: {problem}"
            | Ok image, Ok oracleImage ->
                let path = Path.Combine(twin.Root, name + ".bki")
                let oraclePath = Path.Combine(oracle.Root, name + ".bki")
                File.WriteAllBytes(path, image)
                File.WriteAllBytes(oraclePath, oracleImage)

                match twin.Compile path twin.Consumer, oracle.Compile oraclePath oracle.Consumer with
                | Ok compiled, Ok oracleCompiled ->
                    count "resealed/admitted"

                    match
                        (if variant.Relation.StartsWith("relations/", StringComparison.Ordinal) then
                             FuzzBki.checkBytes variant.Bytes
                         else
                             None)
                    with
                    | Some(kind, detail) ->
                        problems.Add $"{name}: admitted a descriptor the oracle refuses ({kind}: {detail})"
                    | None -> ()

                    runBoth "resealed" compiled.Artifact.Objects oracleCompiled.Artifact.Objects name
                | Error failure, Error _ ->
                    match FuzzBki.refusalCode failure with
                    | Some code -> count $"resealed/refused/{code}"
                    | None -> problems.Add $"{name}: unlocated refusal %A{failure}"
                | production, oracleResult ->
                    problems.Add
                        $"{name}: production and oracle builds disagree (%A{Result.isOk production} vs %A{Result.isOk oracleResult})"

                match twin.Compile path twin.Violation with
                | Error failure ->
                    count
                        $"""resealed/violation-refused/{FuzzBki.refusalCode failure |> Option.defaultValue "unlocated"}"""
                | Ok _ when mustRefuse bytes variant ->
                    problems.Add $"{name}: admitted the violating consumer while the variant keeps the fact it needs"
                | Ok _ -> count "resealed/violation-admitted-weakened-contract"

        Map.ofSeq (counts |> Seq.map (fun pair -> pair.Key, pair.Value)), List.ofSeq problems

    [<Fact; Trait("Category", "Native")>]
    member _.``bki-relation Reclaimed twin admits its consumer, rejects its violation and forged declaration variants hold``
        ()
        =
        let counts, problems = FuzzTests.ReclaimTwin(4, 24, 1)
        Assert.True(problems.IsEmpty, String.concat Environment.NewLine problems)
        // The forged dispositions reached the importer: some declaration family was drawn and the
        // own-type Reclaimed of a must_drop owner was refused with a code.
        Assert.True(counts.ContainsKey "resealed/family/reclaimed-own-mustdrop", sprintf "%A" counts)

        Assert.True(
            counts
            |> Map.exists (fun key _ -> key.StartsWith("resealed/refused/", StringComparison.Ordinal)),
            sprintf "%A" counts
        )

    [<Fact; Trait("Category", "Native")>]
    member _.``bki-relation genuine twin admits its consumer, rejects its violation and re-sealed variants hold``() =
        let _, problems = FuzzTests.GenuineTwin(12, 12, 1)
        Assert.True(problems.IsEmpty, String.concat Environment.NewLine problems)

    [<Fact; Trait("Category", "Native")>]
    member _.``bki-relation FN2 and CRS1 exchange twin admits its consumer, rejects its violation and re-sealed variants hold``
        ()
        =
        let counts, problems = FuzzTests.ExchangeTwin(12, 24, 1)
        Assert.True(problems.IsEmpty, String.concat Environment.NewLine problems)
        // The targeted families reached the importer: at least one forged prior payload and one
        // forged Change-source retention were refused with a code.
        let refused =
            counts
            |> Map.exists (fun key _ -> key.StartsWith("resealed/refused/", StringComparison.Ordinal))

        Assert.True(refused, sprintf "%A" counts)

        Assert.True(
            counts
            |> Map.exists (fun key _ -> key.StartsWith("resealed/family/prior-", StringComparison.Ordinal)),
            sprintf "%A" counts
        )

        Assert.True(
            counts
            |> Map.exists (fun key _ -> key.StartsWith("resealed/family/crs1-", StringComparison.Ordinal)),
            sprintf "%A" counts
        )

    // F7g: BKI117 (canonical bytes) is not a fail-closed control. Every noncanonical spelling it
    // refuses (reordered or repeated sources, split source facts) normalizes to the descriptor of
    // the canonical rows, so removing it would admit identical facts, which no fail-closed oracle
    // can observe.
    [<Fact>]
    member _.``bki-relation BKI117 spellings normalize to the canonical descriptor``() =
        let p index =
            { Root = ParameterRoot index
              Path = [] }

        let o = { Root = ResultRoot; Path = [] }

        let canonical =
            RelationDescriptor.create [ ExclusiveBorrow(o, [ p 0; p 1 ]); BackedBy(o, [ p 0; p 1 ]) ]
            |> Helpers.get
            |> RelationDescriptor.relations

        for spelling in
            [ [ ExclusiveBorrow(o, [ p 1; p 0 ]); BackedBy(o, [ p 0; p 1 ]) ]
              [ ExclusiveBorrow(o, [ p 0; p 0; p 1 ]); BackedBy(o, [ p 1; p 0 ]) ]
              [ ExclusiveBorrow(o, [ p 0; p 1 ]); BackedBy(o, [ p 0 ]); BackedBy(o, [ p 1 ]) ] ] do
            Assert.Equal<BoundaryRelation list>(
                canonical,
                RelationDescriptor.create spelling
                |> Helpers.get
                |> RelationDescriptor.relations
            )

// The soak entries that `pwsh ./tools/buk.ps1 fuzz -Target <target>` drives (it sets
// BUK_FUZZ_TARGET for the test process). They live in their own class and category, FuzzSoak,
// so the counted Category=Fuzz selection never includes an entry that soaked nothing (P3-3 of
// the FUZZ member review). xUnit skips are not used: the harness's TRX evidence check refuses a
// run whose skipped results vstest leaves out of its notExecuted counter.
[<Trait("Slice", "borrow"); Trait("Category", "FuzzSoak")>]
type FuzzSoakTests() =

    /// Whether a bki-relation run also runs the genuine twin: only a soak does. A control image
    /// removes an admission check on purpose, so the twin's strict oracle would fail its run before
    /// the harness could record the control's verdict (final review P1-1); the control's detection
    /// is the descriptor stream's own finding, and the soak keeps the twin strict.
    static member internal RunsGenuineTwin(options: FuzzCore.Options) = options.Control.IsNone

    [<Fact; Trait("Category", "Fuzz")>]
    member _.``a bki-relation control run skips the genuine twin so its verdict is recorded``() =
        let soak = FuzzCore.suiteOptions FuzzBki.target 1 10

        Assert.True(FuzzSoakTests.RunsGenuineTwin soak)

        Assert.False(
            FuzzSoakTests.RunsGenuineTwin
                { soak with
                    Control = Some "bki-relation-boundary-admission"
                    StopOn = [ "admitted-invalid" ] }
        )

    [<Fact>]
    member _.``soak relation (buk.ps1 fuzz only)``() =
        match FuzzCore.soakOptions FuzzRelation.target with
        | None -> ()
        | Some options -> FuzzRelation.run options |> ignore

    [<Fact>]
    member _.``soak bki-relation (buk.ps1 fuzz only)``() =
        match FuzzCore.soakOptions FuzzBki.target with
        | None -> ()
        | Some options when not (FuzzSoakTests.RunsGenuineTwin options) -> FuzzBki.run options |> ignore
        | Some options ->
            FuzzBki.run options |> ignore
            // About a third of the re-sealed variants are admitted (soak-bki-3 at 15e2720e8: 65 of
            // 200), so n/50 variants give the gate's 100 source-deleted consumer runs at n = 20,000.
            let budget = max 12 (options.Cases / 100)
            let variants = max 12 (options.Cases / 50)
            let counts, problems = FuzzTests.GenuineTwin(budget, variants, options.Seed)

            let exchangeCounts, exchangeProblems =
                FuzzTests.ExchangeTwin(budget, variants, options.Seed)

            let reclaimCounts, reclaimProblems =
                FuzzTests.ReclaimTwin(budget, variants, options.Seed)

            let problems = problems @ exchangeProblems @ reclaimProblems

            options.Output
            |> Option.iter (fun directory ->
                File.WriteAllText(
                    Path.Combine(directory, "genuine-twin.json"),
                    Text.Json.JsonSerializer.Serialize(
                        {| schemaVersion = "buk.fuzz-genuine-twin.v1"
                           seed = options.Seed
                           damagedCopies = budget
                           resealedVariants = variants
                           counts = counts
                           exchangeCounts = exchangeCounts
                           reclaimCounts = reclaimCounts
                           problems = problems |},
                        Text.Json.JsonSerializerOptions(WriteIndented = true)
                    )
                    + "\n"
                ))

            Assert.True(problems.IsEmpty, String.concat Environment.NewLine problems)
