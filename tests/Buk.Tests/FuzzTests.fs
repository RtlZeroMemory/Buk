// What this file is:
// The test class of the borrow fuzz targets (BORROW-CORE-001 T2.14): the reference checker's
// own pins, a fixed-seed budget of every target in the ordinary suite, the landed regressions
// and the soak entries that `pwsh ./tools/buk.ps1 fuzz` drives.
// What it does:
// `FuzzTests` pins FuzzReference on hand-written inputs (each conflict rule, kills, joins,
// duplicates, the C05 dead alias and the reserved-but-not-active write), checks it against the
// seeded DenseParity inputs inside its fragment, and runs each target for a small fixed budget.
// The `soak` facts run only in a process `buk.ps1 fuzz` started (BUK_FUZZ_TARGET names the
// target); elsewhere they return at once and assert nothing.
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
    member _.``soak relation (buk.ps1 fuzz only)``() =
        match FuzzCore.soakOptions FuzzRelation.target with
        | None -> ()
        | Some options -> FuzzRelation.run options |> ignore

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

    // The genuine twin: built from source, its source-free consumer admits and runs 42 and its
    // violating consumer is rejected (SEM202); each damaged copy of its .bki either fails closed or
    // admits code identical to the genuine admission, and never admits the violation.
    static member GenuineTwin(mutations: int, seed: int) =
        let twin = FuzzBki.genuineTwin ()
        let genuine = twin.Compile twin.Bki twin.Consumer |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                twin.Artifact
                genuine.Artifact.Objects
                []
                (Path.Combine(twin.Root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        match twin.Compile twin.Bki twin.Violation with
        | Error failure -> Assert.Contains("SEM202", $"%A{failure}")
        | Ok _ -> failwith "the genuine source-free contract admitted its violation"

        let bytes = File.ReadAllBytes twin.Bki

        for index in 0 .. mutations - 1 do
            let random = FuzzCore.caseRandom seed index
            let damaged = Array.copy bytes
            let offset = random.Next damaged.Length
            damaged[offset] <- damaged[offset] ^^^ byte (1 <<< random.Next 8)
            let path = Path.Combine(twin.Root, $"damaged-{index}.bki")
            File.WriteAllBytes(path, damaged)

            match twin.Compile path twin.Consumer with
            | Ok compiled ->
                Assert.True(
                    (compiled.Artifact.CodegenIdentity = genuine.Artifact.CodegenIdentity),
                    $"damaged byte {offset} admitted different code"
                )
            | Error _ -> ()

            match twin.Compile path twin.Violation with
            | Ok _ -> failwith $"damaged byte {offset} admitted the violating consumer"
            | Error _ -> ()

    [<Fact; Trait("Category", "Native")>]
    member _.``bki-relation genuine twin admits and rejects its violation and damaged copies fail closed``() =
        FuzzTests.GenuineTwin(12, 1)

    [<Fact>]
    member _.``soak bki-relation (buk.ps1 fuzz only)``() =
        match FuzzCore.soakOptions FuzzBki.target with
        | None -> ()
        | Some options ->
            FuzzBki.run options |> ignore
            FuzzTests.GenuineTwin(max 12 (options.Cases / 100), options.Seed)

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
