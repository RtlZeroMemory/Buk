// What this file is:
// The pinned parity test of PERF-VERIFY-001 T3.7 (dense analysis state). `DenseParityTests` is
// one xUnit collection of the MIR domain.
// What it does:
// For the 100 borrow corpus cases the golden pins (50 compile-fail, 50 run), hashes what the
// dense analyses decide: the Instantiated admission's result (its first problem and witnesses,
// as diagnostics) and the borrow conflicts of the SemanticGeneric body with the work their
// derivation charges; for 100 seeded relation inputs, the solver's whole solution (loan states,
// witnesses, errors, work telemetry), which no compiler output exposes. The test iterates the
// golden's own keys (tests/fixtures/perf-parity/t3-7.json, `{ case: sha256 }`), so adding a
// corpus case changes no pick; the selection below runs only when capturing.
// Why and how:
// T3.7 and R46 move the relation solver's point sets and the function graph's point tables onto
// dense state without changing a fact, a first problem, a witness or a work charge. The hash
// covers no MIR shape, so other members' decided shape changes leave it alone. It does cover the
// charged work and the diagnostic text: another member's decided change to either (new access
// events, a VC1-allowed first-error move) can legitimately change a hash, and then the
// integration writer re-captures the golden under a recorded delta (the cases that changed and
// the decision that changes them), never to make an unexplained difference pass. PERF-IDENTITY-001
// re-captured it once (FP1, R90): DS1's canonical error and conflict order moved 7 corpus rows
// and 88 relation rows, T4.5's renumbering the conflicts' locals; the relation rows are recomputed
// with their errors in a fixed order against t4-4.json (captured at the parent 68061041).
// BUK_PARITY_RENDER=<directory> also writes each pinned row's hashed text there (ParityRender, BP-R258).
// BUK_PERF_PARITY_CAPTURE=1 rewrites the golden from a fresh selection; run it only at the parent
// commit, or at integration under that recorded delta. The golden was verified unchanged at the
// sprint base efbff990.
// BORROW-BASELINE-001 T1.5 adds the live-field golden (borrow-baseline-live.json) over
// `relationInput seed`: one fixed shape per seed, its IDs offset by seed * 100, populating every
// live field of BorrowSolve.relationInput (the sole production constructor; the eight fields it
// fixes to [] stay empty, FN4). The sensitivity test clears each of the 19 live fields per seed
// and requires a field-specific semantic change, so its 1,900 sensitivities are 19 fields times
// 100 ID offsets of one shape, not 1,900 independent witnesses.
namespace Buk.Tests

open System
open System.Collections.Generic
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.Json
open Buk.Base
open Buk.Mir
open Xunit

module internal DenseParity =
    let goldenPath () = PrimitiveParity.goldenFile "t3-7"

    /// True when the file opens with a corpus header (a leading comment block holding a
    /// `// corpus:` directive); package modules without one are not cases.
    let private hasCorpusHeader (path: string) =
        File.ReadLines path
        |> Seq.takeWhile (fun line -> line.TrimStart().StartsWith "//")
        |> Seq.exists (fun line -> line.TrimStart().StartsWith "// corpus:")

    /// Capture only: 50 evenly spaced headered `.buk` cases of each kind, in ordinal path order.
    let cases () =
        let root = Corpus.directory ()

        let pick (kind: string) =
            let all =
                Directory.GetDirectories(Path.Combine(root, kind), "borrow*")
                |> Seq.collect (fun directory -> Directory.GetFiles(directory, "*.buk", SearchOption.AllDirectories))
                |> Seq.filter hasCorpusHeader
                |> Seq.map (fun path -> Path.GetRelativePath(root, path).Replace('\\', '/'))
                |> Seq.sortWith (fun left right -> String.CompareOrdinal(left, right))
                |> Seq.toArray

            [ for index in 0..49 -> all[index * all.Length / 50] ]

        pick "fail" @ pick "run"

    /// The prefix of the seeded relation rows' keys.
    let relationPrefix = "relations/"

    let private hash (text: string) =
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes text)).ToLowerInvariant()

    /// The decided facts of one case as the text its hash covers.
    let caseText path =
        PrimitiveParity.caseSession "dense-parity" path (fun session ->
            let admission =
                match session.InstantiatedMir() with
                | Ok _ -> "ok"
                | Error problems -> PrimitiveParity.failureText problems

            let conflicts =
                match session.MirGeneric() with
                | Ok body ->
                    let mutable work = 0L
                    // The build's SemanticGeneric rejections (EXPLAIN-BORROW-QUERY-001).
                    let conflicts =
                        Pipeline.semanticGenericRejectionsWithWork
                            Production
                            (MirWork.unmetered (fun () -> work <- work + 1L) ignore)
                            body

                    sprintf "%A\nwork=%d" conflicts work
                | Error problems -> PrimitiveParity.failureText problems

            admission + "\n--\n" + conflicts)

    /// The decided facts of one case, hashed (and rendered under BUK_PARITY_RENDER, BP-R258).
    let caseHash path =
        let text = caseText path
        let value = hash text
        ParityRender.write "t3-7" path value text
        value

    /// One seeded relation input: a random point graph (with edges to unknown points),
    /// loans of every kind, uses, kills, reservations, accesses and shared claims.
    let historicalRelationInput seed =
        let random = Random(seed)
        let count = random.Next(1, 40)

        let point () =
            PointId.create (random.Next(0, count + 2))

        let place () =
            { Root = LocalId.create (random.Next(0, 4))
              Projections = [ for _ in 1 .. random.Next(0, 2) -> FieldProjection(FieldId.create (random.Next(0, 2))) ] }

        let kinds =
            [| SharedLoan
               ExclusiveLoan
               BackingLoan
               InvalidationLoan
               NextChangeRetentionLoan
               ResetInvalidationLoan
               ResetRetentionLoan
               GenerationBoundLoan
               RewindInvalidationLoan
               RewindRetentionLoan
               ReleaseInvalidationLoan
               ReleaseRetentionLoan |]

        let loans = random.Next(0, 6)
        let reservations = random.Next(0, 3)

        let loanId () =
            LoanId.create (random.Next(0, loans + reservations + 1))

        let optionalPoint () =
            if random.Next(0, 3) = 0 then None else Some(point ())

        { Points = [ for value in 0 .. count - 1 -> PointId.create value ]
          Edges = [ for _ in 1 .. random.Next(0, count * 2) -> point (), point () ]
          Loans =
            [ for index in 0 .. loans - 1 ->
                  { Loan = LoanId.create index
                    Place = place ()
                    Kind = kinds[random.Next(0, kinds.Length)]
                    Point = point () } ]
          LoanUses = [ for _ in 1 .. random.Next(0, 8) -> loanId (), point () ]
          LoanKills = [ for _ in 1 .. random.Next(0, 4) -> loanId (), point () ]
          ChangeReservations =
            [ for index in loans .. loans + reservations - 1 ->
                  { Loan = LoanId.create index
                    Place = place ()
                    ReservedAt = point ()
                    ActivatedAt = optionalPoint ()
                    CompletedAt = optionalPoint () } ]
          Accesses =
            [ for _ in 1 .. random.Next(0, 6) ->
                  { Point = point ()
                    Place = place ()
                    Kind = if random.Next(0, 2) = 0 then ReadAccess else WriteAccess } ]
          AffineFacts = []
          DisjointLoans = []
          SameAuthorityLoans = []
          SharedStrongClaims =
            [ for index in 0 .. random.Next(0, 3) - 1 ->
                  { Claim = SharedClaimId.create index
                    Backing = BackingId.create (random.Next(0, 2))
                    Place = place ()
                    CreatedAt = point ()
                    DischargedAt = optionalPoint () } ]
          SharedLoanBackings = []
          SharedBackingReleases = []
          LoanCarriers = []
          CrossingEvidence = []
          CrossingDemands = []
          SuspensionResumePolicy = SameExecutionContextSameNativeThread
          SuspensionDemands = []
          SyntheticPoints = Set.empty }

    /// A seeded input's whole solution (loan states, witnesses, errors, work telemetry) or
    /// its budget refusal, hashed.
    let private historicalInputHash input =
        // A refusal hashes its BND001 text, the preimage of the historical fixtures.
        let text =
            match Relations.solve input with
            | Ok solution ->
                sprintf
                    "%A\n%A\n%A\n%A"
                    solution.LoanStates.Value
                    solution.ConflictWitnesses
                    solution.Errors
                    solution.Telemetry
            | Error refusal -> RelationCapacity.message refusal

        hash text

    // Only the new baseline uses counted atomic rows. Historical fixtures retain
    // their exact structured-format preimage above, including its old limits.
    let baselineSolutionText (solution: RelationSolution) =
        let printed name value =
            let text = sprintf "%A" value

            if text.Contains("...", StringComparison.Ordinal) then
                invalidOp $"truncated new-baseline solution field: {name}"

            text

        let rows name values =
            [ yield $"{name} count={List.length values}"
              for value in values do
                  yield printed name value ]
            |> String.concat "\n"

        let states = solution.LoanStates.Value

        [ rows "LiveLoans" states.LiveLoans
          rows "ReservedChanges" states.ReservedChanges
          rows "ActiveChanges" states.ActiveChanges
          rows "ConflictWitnesses" solution.ConflictWitnesses
          rows "Errors" solution.Errors
          "Telemetry\n" + printed "Telemetry" solution.Telemetry
          $"Work\n{solution.Work}" ]
        |> String.concat "\n\n"

    let baselineSolutionHash solution = hash (baselineSolutionText solution)

    let private inputHash input =
        // Only the solve's budget refusal is a hashed outcome. Encoding refusal must
        // propagate, never turn a truncated required field into an apparently valid hash.
        match Relations.solve input with
        | Ok solution -> baselineSolutionHash solution
        | Error refusal -> hash ("BudgetRefusal\n" + RelationCapacity.message refusal)

    // The historical fixtures own their original random algorithm. The baseline fixture
    // owns these bounded, independent witnesses; every seed exercises all live fields.
    let relationInput seed =
        let id value = seed * 100 + value
        let point value = PointId.create (id value)
        let loan value = LoanId.create (id value)

        let place value =
            { Root = LocalId.create (id value)
              Projections = [] }

        let backing value = BackingId.create (id value)

        let issue value root kind =
            { Loan = loan value
              Place = place root
              Kind = kind
              Point = point 0 }

        let access root at kind =
            { Point = point at
              Place = place root
              Kind = kind }

        let left = AffineLocal(LocalId.create (id 80))
        let right = AffineLocal(LocalId.create (id 81))

        let affineIssue value index =
            { issue value 4 ExclusiveLoan with
                Place =
                    { place 4 with
                        Projections = [ AffineIndexProjection index ] } }

        let kinds =
            [ SharedLoan, WriteAccess
              ExclusiveLoan, ReadAccess
              BackingLoan, MoveAccess
              InvalidationLoan, InvalidateAccess
              NextChangeRetentionLoan, WriteAccess
              ResetInvalidationLoan, ResetAccess
              ResetRetentionLoan, ResetAccess
              GenerationBoundLoan, ResetAccess
              RewindInvalidationLoan, RewindAccess
              RewindRetentionLoan, RewindAccess
              ReleaseInvalidationLoan, ReleaseAccess
              ReleaseRetentionLoan, ReleaseAccess ]

        let claim value storage root created discharged =
            { Claim = SharedClaimId.create (id value)
              Backing = backing storage
              Place = place root
              CreatedAt = point created
              DischargedAt = Option.map point discharged }

        { historicalRelationInput seed with
            Points = [ for value in 0..4 -> point value ]
            Edges = [ for value in 0..3 -> point value, point (value + 1) ]
            Loans =
                [ issue 1 1 SharedLoan
                  issue 2 2 SharedLoan
                  affineIssue 4 left
                  affineIssue 5 right
                  issue 6 5 ExclusiveLoan
                  issue 7 5 ExclusiveLoan
                  issue 8 6 ExclusiveLoan
                  issue 9 6 ExclusiveLoan
                  issue 10 7 BackingLoan
                  issue 11 9 BackingLoan
                  issue 12 12 ExclusiveLoan
                  issue 13 13 SharedLoan
                  yield! kinds |> List.mapi (fun index (kind, _) -> issue (20 + index) (20 + index) kind) ]
            LoanUses =
                [ for value in [ 1; 2; 4; 5; 6; 7; 8; 9; 10; 11; 12; 13 ] -> loan value, point 4 ]
                @ [ loan 1, point 2; loan 3, point 2 ]
                @ [ for index in 0..11 -> loan (20 + index), point 4 ]
            LoanKills = [ loan 2, point 1 ]
            ChangeReservations =
                [ { Loan = loan 3
                    Place = place 3
                    ReservedAt = point 0
                    ActivatedAt = Some(point 1)
                    CompletedAt = Some(point 3) } ]
            Accesses =
                [ access 1 1 WriteAccess
                  access 2 1 WriteAccess
                  access 3 2 ReadAccess
                  access 6 1 WriteAccess
                  access 9 3 MoveAccess
                  access 12 1 (WriteThroughAccess(place 82))
                  access 13 1 (WriteThroughAccess(place 83))
                  access 13 1 ScopeEndAccess
                  yield! kinds |> List.mapi (fun index (_, kind) -> access (20 + index) 1 kind) ]
            AffineFacts = [ for value in 0..4 -> point value, AffineNotEqual(left, right) ]
            DisjointLoans = [ loan 6, loan 7 ]
            SameAuthorityLoans = [ loan 8, loan 9 ]
            SharedStrongClaims = [ claim 1 1 7 0 None; claim 2 2 10 0 (Some 3); claim 3 2 11 1 None ]
            SharedLoanBackings = [ loan 10, backing 1 ]
            SharedBackingReleases = [ point 3, place 9, place 10, backing 2 ]
            LoanCarriers = [ loan 10, place 8; loan 12, place 82 ]
            CrossingEvidence =
                [ { Place = place 84
                    Fact = SendRequired }
                  { Place = place 84
                    Fact = ShareRequired }
                  { Place = place 84
                    Fact = SyncRequired } ]
            CrossingDemands =
                [ { Point = point 1
                    Place = place 84
                    Fact = SendRequired }
                  { Point = point 1
                    Place = place 84
                    Fact = ShareRequired }
                  { Point = point 1
                    Place = place 84
                    Fact = SyncRequired }
                  { Point = point 1
                    Place = place 85
                    Fact = SendRequired } ]
            SuspensionResumePolicy = SameExecutionContextSameNativeThread
            SuspensionDemands =
                [ { Point = point 1
                    Place = place 8
                    Requirement = RetainedSharedBackingRequirement }
                  { Point = point 1
                    Place = place 86
                    Requirement = NoSuspendRequirement }
                  { Point = point 1
                    Place = place 87
                    Requirement = ContextRequirement NoSendRequired }
                  { Point = point 1
                    Place = place 87
                    Requirement = ContextRequirement ThreadLocalRequired } ]
            SyntheticPoints = Set.singleton (point 2) }

    let historicalRelationHash seed =
        historicalInputHash (historicalRelationInput seed)

    let relationHash seed = inputHash (relationInput seed)

    /// Clear one live collection only. The scalar has no empty value, so its alternate
    /// resume policy is an explicit perturbation rather than a fabricated empty state.
    let sensitivityInputs (input: RelationInput) =
        [ "Points", { input with Points = [] }
          "Edges", { input with Edges = [] }
          "Loans", { input with Loans = [] }
          "LoanUses", { input with LoanUses = [] }
          "LoanKills", { input with LoanKills = [] }
          "ChangeReservations", { input with ChangeReservations = [] }
          "Accesses", { input with Accesses = [] }
          "AffineFacts", { input with AffineFacts = [] }
          "DisjointLoans", { input with DisjointLoans = [] }
          "SameAuthorityLoans", { input with SameAuthorityLoans = [] }
          "SharedStrongClaims", { input with SharedStrongClaims = [] }
          "SharedLoanBackings", { input with SharedLoanBackings = [] }
          "SharedBackingReleases",
          { input with
              SharedBackingReleases = [] }
          "LoanCarriers", { input with LoanCarriers = [] }
          "CrossingEvidence", { input with CrossingEvidence = [] }
          "CrossingDemands", { input with CrossingDemands = [] }
          "SuspensionResumePolicy",
          { input with
              SuspensionResumePolicy = MayRelocateExecutionContext }
          "SuspensionDemands", { input with SuspensionDemands = [] }
          "SyntheticPoints",
          { input with
              SyntheticPoints = Set.empty } ]

    let sensitivityHash input = inputHash input

    /// A seeded input's solution in the form decision DS1 leaves invariant: as relationHash, with
    /// the errors in ordinal order of their printed form, since DS1 only fixes their canonical
    /// order (PERF-IDENTITY-001 T4.4). tests/fixtures/perf-parity/t4-4.json holds these hashes
    /// computed by this function at the parent 68061041.
    let relationDecidedHash seed =
        let text =
            match Relations.solve (historicalRelationInput seed) with
            | Ok solution ->

                let errors =
                    solution.Errors
                    |> List.map (sprintf "%A")
                    |> List.sortWith (fun left right -> String.CompareOrdinal(left, right))

                sprintf
                    "%A\n%A\n%s\n%A"
                    solution.LoanStates.Value
                    solution.ConflictWitnesses
                    (String.concat "\n" errors)
                    solution.Telemetry
            | Error refusal -> RelationCapacity.message refusal

        hash text

[<Trait("Slice", "mir")>]
[<Trait("Category", "PerfParity")>]
type DenseParityTests() =
    [<Fact>]
    member _.``pinned borrow cases decide and charge as at the parent commit``() =
        if Environment.GetEnvironmentVariable "BUK_PERF_PARITY_CAPTURE" = "1" then
            // A re-capture keeps the pinned case set and order (BP-R128): only the hashes move.
            PrimitiveParity.golden "t3-7"
            |> Map.keys
            |> Seq.map (fun key ->
                if key.StartsWith(DenseParity.relationPrefix, StringComparison.Ordinal) then
                    key, DenseParity.historicalRelationHash (int (key.Substring DenseParity.relationPrefix.Length))
                else
                    key, DenseParity.caseHash key)
            |> Seq.toList
            |> PrimitiveParity.writeGolden "t3-7" true

        // `#` keys are the file's notes (the FP1 #decided-delta, R90); the file keeps its key order.
        let golden =
            JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(DenseParity.goldenPath ()))
            |> Seq.filter (fun entry -> not (entry.Key.StartsWith '#'))
            |> Seq.map (fun entry -> KeyValuePair(entry.Key, entry.Value))
            |> Dictionary

        let relations, corpus =
            golden.Keys
            |> Seq.toList
            |> List.partition (fun key -> key.StartsWith(DenseParity.relationPrefix, StringComparison.Ordinal))

        Assert.Equal(100, corpus.Length)
        Assert.Equal<string list>([ for seed in 1..100 -> $"{DenseParity.relationPrefix}{seed}" ], relations)

        // BUK_PARITY_RENDER (BP-R258) renders every pinned row before the first mismatch stops the loop.
        if ParityRender.enabled () then
            for path in corpus do
                try
                    DenseParity.caseHash path |> ignore
                with :? FileNotFoundException ->
                    ParityRender.missing "t3-7" path

        // BUK_PARITY_RECAPTURE (BP-R260) records every row before the first mismatch stops the loop.
        if ParityRender.recapturing () then
            for path in corpus do
                ParityRender.recapture "t3-7" path (DenseParity.caseHash path)

            for key in relations do
                ParityRender.recapture
                    "t3-7"
                    key
                    (DenseParity.historicalRelationHash (int (key.Substring DenseParity.relationPrefix.Length)))

        for path in corpus do
            let hash = DenseParity.caseHash path
            Assert.True((golden[path] = hash), $"{path}: {hash} differs from golden {golden[path]}")

        for key in relations do
            let hash =
                DenseParity.historicalRelationHash (int (key.Substring DenseParity.relationPrefix.Length))

            Assert.True((golden[key] = hash), $"{key}: {hash} differs from golden {golden[key]}")

    // BP-R210: a rejected case's admission carries its package sources, whose absolute paths name
    // each capture's fresh artifact directory; the hash covers their identity only, so two
    // captures of one compiler agree.
    [<Fact>]
    member _.``a rejected case hashes the same in two captures``() =
        let path = "fail/borrow-aliases/alias-write-live-closure.buk"
        Assert.Equal(DenseParity.caseHash path, DenseParity.caseHash path)

    // PERF-IDENTITY-001 T4.4 (DS1): the relation rows of t3-7 moved by the canonical error order
    // only. In that order-free form every seeded solution equals the parent's (t4-4.json).
    [<Fact>]
    member _.``seeded relation solutions differ from the parent only by the DS1 error order``() =
        let parent = PrimitiveParity.golden "t4-4"
        Assert.Equal(100, parent.Count)

        let differing =
            [ for KeyValue(key, expected) in parent do
                  let hash =
                      DenseParity.relationDecidedHash (int (key.Substring DenseParity.relationPrefix.Length))

                  if hash <> expected then
                      $"{key}: {hash} differs from the parent's {expected}" ]

        Assert.True(differing.IsEmpty, String.concat "\n" differing)

    [<Theory; InlineData(99); InlineData(100); InlineData(101); InlineData(118)>]
    member _.``baseline encoding retains collection tails beyond structured format limits``(count: int) =
        let original = RelationSolve.admitted (DenseParity.relationInput 1)
        let states = original.LoanStates.Value
        Assert.Equal(118, states.LiveLoans.Length)
        let pairs = states.LiveLoans |> List.take count
        let point = PointId.create 1000000

        let changedPairs =
            pairs
            |> List.mapi (fun index (loan, actual) -> loan, if index = count - 1 then point else actual)

        let errors = [ for index in 1..count -> InvalidPoint(PointId.create index) ]

        let changedErrors =
            errors
            |> List.mapi (fun index error -> if index = count - 1 then InvalidPoint point else error)

        let witnesses =
            [ for index in 1..count -> InvalidPoint(PointId.create index), LoanId.create 1, Some(PointId.create index) ]

        let changedWitnesses =
            witnesses
            |> List.mapi (fun index (error, loan, actual) ->
                error, loan, if index = count - 1 then Some point else actual)

        if count > 100 then
            Assert.Equal<(LoanId * PointId) list>(List.take 100 pairs, List.take 100 changedPairs)
            Assert.Equal<RelationError list>(List.take 100 errors, List.take 100 changedErrors)

            Assert.Equal<(RelationError * LoanId * PointId option) list>(
                List.take 100 witnesses,
                List.take 100 changedWitnesses
            )

        let examples =
            [ "LiveLoans",
              { original with
                  LoanStates = lazy { states with LiveLoans = pairs } },
              { original with
                  LoanStates = lazy { states with LiveLoans = changedPairs } }
              "ReservedChanges",
              { original with
                  LoanStates = lazy { states with ReservedChanges = pairs } },
              { original with
                  LoanStates =
                      lazy
                          { states with
                              ReservedChanges = changedPairs } }
              "ActiveChanges",
              { original with
                  LoanStates = lazy { states with ActiveChanges = pairs } },
              { original with
                  LoanStates =
                      lazy
                          { states with
                              ActiveChanges = changedPairs } }
              "ConflictWitnesses",
              { original with
                  ConflictWitnesses = witnesses },
              { original with
                  ConflictWitnesses = changedWitnesses }
              "Errors", { original with Errors = errors }, { original with Errors = changedErrors } ]

        for name, before, after in examples do
            let text = DenseParity.baselineSolutionText before
            Assert.Contains($"{name} count={count}\n", text)
            Assert.DoesNotContain("...", text)
            Assert.Equal(before.Telemetry, after.Telemetry)
            Assert.NotEqual<string>(DenseParity.baselineSolutionText before, DenseParity.baselineSolutionText after)
            Assert.NotEqual<string>(DenseParity.baselineSolutionHash before, DenseParity.baselineSolutionHash after)

    [<Fact>]
    member _.``baseline encoding covers every solution field and telemetry scalar``() =
        let names type' =
            Microsoft.FSharp.Reflection.FSharpType.GetRecordFields type'
            |> Array.map _.Name
            |> Array.toList

        Assert.Equal<string list>(
            [ "LoanStates"; "ConflictWitnesses"; "Errors"; "Telemetry"; "Work" ],
            names typeof<RelationSolution>
        )

        Assert.Equal<string list>([ "LiveLoans"; "ReservedChanges"; "ActiveChanges" ], names typeof<RelationLoanStates>)

        Assert.Equal<string list>(
            [ "RelationCount"
              "EdgeSensitiveFallbackCount"
              "DisjointnessQueries"
              "AffineProofQueries"
              "ProofDepth"
              "WorklistOperations"
              "CutoffCount" ],
            names typeof<RelationTelemetry>
        )

        let original = RelationSolve.admitted (DenseParity.relationInput 1)
        let actual = original.Telemetry

        let changes =
            [ { actual with
                  RelationCount = actual.RelationCount + 1 }
              { actual with
                  EdgeSensitiveFallbackCount = actual.EdgeSensitiveFallbackCount + 1 }
              { actual with
                  DisjointnessQueries = actual.DisjointnessQueries + 1 }
              { actual with
                  AffineProofQueries = actual.AffineProofQueries + 1 }
              { actual with
                  ProofDepth = actual.ProofDepth + 1 }
              { actual with
                  WorklistOperations = actual.WorklistOperations + 1 }
              { actual with
                  CutoffCount = actual.CutoffCount + 1 } ]

        for telemetry in changes do
            Assert.NotEqual<string>(
                DenseParity.baselineSolutionHash original,
                DenseParity.baselineSolutionHash { original with Telemetry = telemetry }
            )

        // The metered work (BORROW-CORE-001 T2.7) is encoded too.
        Assert.NotEqual<string>(
            DenseParity.baselineSolutionHash original,
            DenseParity.baselineSolutionHash
                { original with
                    Work = original.Work + 1L }
        )

    [<Fact>]
    member _.``baseline encoding refuses truncated nested error values``() =
        let original = RelationSolve.admitted (DenseParity.relationInput 1)

        let deep =
            { Root = LocalId.create 1
              Projections = [ for index in 1..101 -> IndexProjection index ] }

        let value =
            { original with
                Errors = [ ContradictoryCrossingEvidence deep ] }

        let refused =
            Assert.Throws<InvalidOperationException>(fun () -> DenseParity.baselineSolutionHash value |> ignore)

        Assert.Equal("truncated new-baseline solution field: Errors", refused.Message)

    [<Fact>]
    member _.``baseline seeded inputs cover every live field with semantic sensitivity``() =
        let capture =
            Environment.GetEnvironmentVariable "BUK_BORROW_BASELINE_PARITY_CAPTURE" = "1"
        // Captures are local artifacts first: the harness refuses tracked mutation during tests.
        let path =
            if capture then
                let directory =
                    Path.Combine(Helpers.repositoryRoot AppContext.BaseDirectory, ".buk", "borrow-baseline-solver")

                Directory.CreateDirectory directory |> ignore
                Path.Combine(directory, "borrow-baseline-live.json")
            else
                PrimitiveParity.goldenFile "borrow-baseline-live"

        if capture then
            let rows =
                [ yield
                      KeyValuePair(
                          "#seed-contract",
                          "BORROW-BASELINE-001 T1.5 independent every-live-field witnesses; historical t3-7/t4-4 unchanged"
                      )
                  yield
                      KeyValuePair(
                          "#solution-encoding",
                          "counted atomic loan-state, witness and error rows; complete telemetry; truncation refuses encoding"
                      )
                  for seed in 1..100 -> KeyValuePair($"relations/{seed}", DenseParity.relationHash seed) ]
                |> Dictionary

            File.WriteAllText(
                path,
                JsonSerializer.Serialize(rows, JsonSerializerOptions(WriteIndented = true, NewLine = "\n"))
                + "\n"
            )

        let golden =
            JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText path)
            |> Seq.filter (fun entry -> not (entry.Key.StartsWith '#'))
            |> Seq.map (fun entry -> entry.Key, entry.Value)
            |> Map.ofSeq

        Assert.Equal(100, golden.Count)

        for seed in 1..100 do
            let input = DenseParity.relationInput seed
            let baseline = RelationSolve.admitted input
            let expected = golden[$"relations/{seed}"]
            Assert.Equal(expected, DenseParity.relationHash seed)

            let accessCase =
                function
                | ReadAccess -> 0
                | WriteAccess -> 1
                | WriteThroughAccess _ -> 2
                | MoveAccess -> 3
                | InvalidateAccess -> 4
                | ScopeEndAccess -> 5
                | ResetAccess -> 6
                | RewindAccess -> 7
                | ReleaseAccess -> 8

            let kinds = input.Accesses |> List.map (_.Kind >> accessCase) |> Set.ofList
            Assert.Equal(9, kinds.Count)
            Assert.Equal(12, input.Loans |> List.map _.Kind |> Set.ofList |> Set.count)

            let mutations = DenseParity.sensitivityInputs input
            Assert.Equal(19, mutations.Length)

            for field, changed in mutations do
                let solved = RelationSolve.admitted changed

                let semantic solution =
                    solution.LoanStates.Value, solution.ConflictWitnesses, solution.Errors

                Assert.True(
                    semantic baseline <> semantic solved,
                    $"seed {seed}: {field} changed only telemetry or nothing"
                )

                Assert.NotEqual<string>(expected, DenseParity.sensitivityHash changed)

                let id value = seed * 100 + value
                let p value = PointId.create (id value)
                let l value = LoanId.create (id value)

                let root value =
                    { Root = LocalId.create (id value)
                      Projections = [] }

                match field with
                | "Points" -> Assert.Contains(InvalidPoint(p 0), solved.Errors)
                | "Edges" -> Assert.Contains(DeadLoanUse(l 1, p 4), solved.Errors)
                | "Loans" -> Assert.Contains(UnknownLoan(l 1), solved.Errors)
                | "LoanUses" -> Assert.DoesNotContain((l 1, p 1), solved.LoanStates.Value.LiveLoans)
                | "LoanKills" ->
                    Assert.DoesNotContain(DeadLoanUse(l 2, p 4), solved.Errors)
                    Assert.Contains(ConflictingAccess(p 1, l 2, WriteAccess), solved.Errors)
                | "ChangeReservations" -> Assert.Contains(UnknownLoan(l 3), solved.Errors)
                | "Accesses" ->
                    Assert.DoesNotContain(
                        solved.Errors,
                        fun error ->
                            match error with
                            | ConflictingAccess _ -> true
                            | _ -> false
                    )
                | "AffineFacts" -> Assert.Contains(ConflictingLoans(p 0, l 4, l 5), solved.Errors)
                | "DisjointLoans" -> Assert.Contains(ConflictingLoans(p 0, l 6, l 7), solved.Errors)
                | "SameAuthorityLoans" -> Assert.Contains(ConflictingLoans(p 0, l 8, l 9), solved.Errors)
                | "SharedStrongClaims"
                | "SharedLoanBackings" -> Assert.Contains(MissingRetainedSuspensionBacking(p 1, root 8), solved.Errors)
                | "SharedBackingReleases" -> Assert.Contains(ConflictingAccess(p 3, l 11, MoveAccess), solved.Errors)
                | "LoanCarriers" ->
                    Assert.Contains(ConflictingAccess(p 1, l 12, WriteThroughAccess(root 82)), solved.Errors)
                | "CrossingEvidence" ->
                    Assert.Contains(UnsatisfiedCrossingDemand(p 1, root 84, SendRequired), solved.Errors)
                | "CrossingDemands" ->
                    Assert.DoesNotContain(
                        solved.Errors,
                        fun error ->
                            match error with
                            | UnsatisfiedCrossingDemand _ -> true
                            | _ -> false
                    )
                | "SuspensionResumePolicy" ->
                    Assert.Contains(UnsatisfiedSuspensionContext(p 1, root 87, ThreadLocalRequired), solved.Errors)
                | "SuspensionDemands" -> Assert.DoesNotContain(NoSuspendAcrossSuspension(p 1, root 86), solved.Errors)
                | "SyntheticPoints" ->
                    Assert.Contains(
                        (ConflictingAccess(p 1, l 1, WriteAccess), l 1, Some(p 4)),
                        baseline.ConflictWitnesses
                    )

                    Assert.Contains(
                        (ConflictingAccess(p 1, l 1, WriteAccess), l 1, Some(p 2)),
                        solved.ConflictWitnesses
                    )
                | _ -> failwith $"unowned sensitivity field {field}"

                if field = "SyntheticPoints" then
                    Assert.Equal<RelationError list>(baseline.Errors, solved.Errors)
                    Assert.Equal(baseline.LoanStates.Value, solved.LoanStates.Value)

                    Assert.NotEqual<(RelationError * LoanId * PointId option) list>(
                        baseline.ConflictWitnesses,
                        solved.ConflictWitnesses
                    )
