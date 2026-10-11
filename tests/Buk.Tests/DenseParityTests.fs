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
// BUK_PERF_PARITY_CAPTURE=1 rewrites the golden from a fresh selection; run it only at the parent
// commit, or at integration under that recorded delta. The golden was verified unchanged at the
// sprint base efbff990.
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

    /// The decided facts of one case, hashed.
    let caseHash path =
        PrimitiveParity.caseSession "dense-parity" path (fun session ->
            let admission =
                match session.InstantiatedMir() with
                | Ok _ -> "ok"
                | Error problems -> sprintf "%A" problems

            let conflicts =
                match session.MirGeneric() with
                | Ok body ->
                    let mutable work = 0L
                    let conflicts = Pipeline.borrowConflictsWithWork (fun () -> work <- work + 1L) body
                    sprintf "%A\nwork=%d" conflicts work
                | Error problems -> sprintf "%A" problems

            hash (admission + "\n--\n" + conflicts))

    /// One seeded relation input: a random point graph (with edges to unknown points),
    /// loans of every kind, uses, kills, reservations, accesses and shared claims.
    let relationInput seed =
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
                    Origin = OriginId.create index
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
          DisjointPlaces = []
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
          Backings = []
          PlaceBackings = []
          Invalidations = []
          RegionChildren = []
          Marks = []
          BackingsAfterMarks = []
          Rewinds = []
          SyntheticPoints = Set.empty }

    /// A seeded input's whole solution (loan states, witnesses, errors, work telemetry) or
    /// its budget refusal, hashed.
    let relationHash seed =
        let text =
            try
                let solution = Relations.solve (relationInput seed)

                sprintf
                    "%A\n%A\n%A\n%A"
                    solution.LoanStates.Value
                    solution.ConflictWitnesses
                    solution.Errors
                    solution.Telemetry
            with :? InvalidOperationException as error ->
                error.Message

        hash text

    /// A seeded input's solution in the form decision DS1 leaves invariant: as relationHash, with
    /// the errors in ordinal order of their printed form, since DS1 only fixes their canonical
    /// order (PERF-IDENTITY-001 T4.4). tests/fixtures/perf-parity/t4-4.json holds these hashes
    /// computed by this function at the parent 68061041.
    let relationDecidedHash seed =
        let text =
            try
                let solution = Relations.solve (relationInput seed)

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
            with :? InvalidOperationException as error ->
                error.Message

        hash text

[<Trait("Slice", "mir")>]
[<Trait("Category", "PerfParity")>]
type DenseParityTests() =
    [<Fact>]
    member _.``pinned borrow cases decide and charge as at the parent commit``() =
        if Environment.GetEnvironmentVariable "BUK_PERF_PARITY_CAPTURE" = "1" then
            let rows =
                (DenseParity.cases () |> List.map (fun path -> path, DenseParity.caseHash path))
                @ [ for seed in 1..100 -> $"{DenseParity.relationPrefix}{seed}", DenseParity.relationHash seed ]
                |> List.map (fun (path, hash) -> KeyValuePair(path, hash))
                |> Dictionary

            File.WriteAllText(
                DenseParity.goldenPath (),
                JsonSerializer.Serialize(rows, JsonSerializerOptions(WriteIndented = true, NewLine = "\n"))
                + "\n"
            )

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

        for path in corpus do
            let hash = DenseParity.caseHash path
            Assert.True((golden[path] = hash), $"{path}: {hash} differs from golden {golden[path]}")

        for key in relations do
            let hash =
                DenseParity.relationHash (int (key.Substring DenseParity.relationPrefix.Length))

            Assert.True((golden[key] = hash), $"{key}: {hash} differs from golden {golden[key]}")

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
