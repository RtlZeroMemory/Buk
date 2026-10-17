// What this file is:
// The `relation` fuzz target of BORROW-CORE-001 T2.14: raw relation inputs, generated and
// mutated, solved by `Relations.solve` and judged against the independent FuzzReference.
// What it does:
// Draws a small input over the kept relation fields: a point graph, shared and exclusive loans,
// change reservations, uses, kills, accesses of every modeled kind, carriers, same-authority
// and disjoint pairs. Some cases are mutated with hostile identities (duplicate loans, alien
// points, unknown loans) and some extended with fields outside the reference fragment (shared
// claims and releases, crossing and suspension demands, affine facts, synthetic points, passive
// loan kinds, boundary-event accesses). Every case must solve without an exception, name only
// input points in its point-bearing errors and solve identically twice; a case inside the
// fragment must also get the reference's accept/reject verdict.
// Why and how:
// Inputs are a few points wide so the reference's path enumeration stays exhaustive. Shapes are
// biased toward the contract's hard cells (one place shared by several loans, write-through
// carriers, same-authority aliases, kills at uses) instead of uniform noise. A failing case is
// shrunk by dropping facts while the same oracle still fails.
namespace Buk.Tests

open System
open Buk.Base
open Buk.Mir

module internal FuzzRelation =

    let target = "relation"

    let empty: RelationInput =
        { Points = []
          Edges = []
          Loans = []
          LoanUses = []
          LoanKills = []
          ChangeReservations = []
          Accesses = []
          AffineFacts = []
          DisjointLoans = []
          SameAuthorityLoans = []
          SharedStrongClaims = []
          SharedLoanBackings = []
          SharedBackingReleases = []
          LoanCarriers = []
          CrossingEvidence = []
          CrossingDemands = []
          SuspensionResumePolicy = SameExecutionContextSameNativeThread
          SuspensionDemands = []
          SyntheticPoints = Set.empty }

    /// The one constructor of a loan issue (the record's shape is the solver's to change).
    let issue id place kind at : LoanIssue =
        { Loan = LoanId.create id
          Place = place
          Kind = kind
          Point = PointId.create at }

    let private pick (random: Random) (values: 'a array) = values[random.Next values.Length]

    let private chance (random: Random) percent = random.Next 100 < percent

    /// One drawn case: the input and the shape names it covers.
    type Case =
        { Input: RelationInput
          Shapes: string list }

    let draw (random: Random) : Case =
        let shapes = ResizeArray<string>()
        let count = random.Next(1, 7)
        let point () = PointId.create (random.Next count)

        let place () =
            let root = if chance random 75 then 0 else 1

            let projection () =
                if chance random 80 then
                    FieldProjection(FieldId.create (random.Next 2))
                else
                    IndexProjection(random.Next 2)

            { Root = LocalId.create root
              Projections = [ for _ in 1 .. pick random [| 0; 0; 1; 1; 2 |] -> projection () ] }

        // Mostly a forward chain with a few extra edges (joins, branches, back edges).
        let edges =
            [ for p in 0 .. count - 2 do
                  if chance random 85 then
                      yield PointId.create p, PointId.create (p + 1)
              for _ in 1 .. random.Next(0, count) do
                  yield point (), point () ]
            |> List.distinct

        let loanCount = random.Next(0, 4)
        let reservationCount = if chance random 35 then random.Next(1, 3) else 0

        let loans =
            [ for id in 0 .. loanCount - 1 ->
                  issue id (place ()) (if chance random 50 then ExclusiveLoan else SharedLoan) (random.Next count) ]

        let reservations =
            [ for id in loanCount .. loanCount + reservationCount - 1 ->
                  { Loan = LoanId.create id
                    Place = place ()
                    ReservedAt = point ()
                    ActivatedAt = if chance random 70 then Some(point ()) else None
                    CompletedAt = if chance random 40 then Some(point ()) else None } ]

        let ids = loanCount + reservationCount
        let loanId () = LoanId.create (random.Next(max ids 1))

        let carrierPlace () =
            { Root = LocalId.create (8 + random.Next 2)
              Projections = [] }

        let carriers =
            if ids > 0 && chance random 45 then
                [ for _ in 1 .. random.Next(1, 3) -> loanId (), carrierPlace () ]
            else
                []

        let accessKind () =
            match random.Next 10 with
            | 0
            | 1 -> ReadAccess
            | 2
            | 3 -> WriteAccess
            | 4
            | 5
            | 6 ->
                WriteThroughAccess(
                    if carriers.IsEmpty || chance random 20 then
                        carrierPlace ()
                    else
                        snd (pick random (Array.ofList carriers))
                )
            | 7 -> MoveAccess
            | 8 -> ScopeEndAccess
            | _ -> InvalidateAccess

        let accesses =
            [ for _ in 1 .. random.Next(0, 4) ->
                  { Point = point ()
                    // Accesses usually touch a loaned place, so overlaps are common.
                    Place =
                      if not loans.IsEmpty && chance random 70 then
                          (pick random (Array.ofList loans)).Place
                      else
                          place ()
                    Kind = accessKind () } ]

        let input =
            { empty with
                Points = [ for p in 0 .. count - 1 -> PointId.create p ]
                Edges = edges
                Loans = loans
                ChangeReservations = reservations
                LoanUses =
                    (if ids = 0 then
                         []
                     else
                         [ for _ in 1 .. random.Next(0, 5) -> loanId (), point () ])
                LoanKills =
                    (if ids = 0 then
                         []
                     else
                         [ for _ in 1 .. random.Next(0, 3) -> loanId (), point () ])
                Accesses = accesses
                LoanCarriers = carriers
                SameAuthorityLoans =
                    (if ids >= 2 && chance random 30 then
                         let a = random.Next ids
                         let b = (a + 1 + random.Next(ids - 1)) % ids
                         [ LoanId.create a, LoanId.create b ]
                     else
                         [])
                DisjointLoans =
                    (if ids >= 2 && chance random 10 then
                         [ LoanId.create 0, LoanId.create 1 ]
                     else
                         []) }

        shapes.Add $"points={count}"
        shapes.Add $"loans={loanCount}"
        shapes.Add $"reservations={reservationCount}"

        for access in accesses do
            shapes.Add(
                "access="
                + (match access.Kind with
                   | WriteThroughAccess _ -> "WriteThrough"
                   | kind -> sprintf "%A" kind)
            )

        if not input.SameAuthorityLoans.IsEmpty then
            shapes.Add "sameAuthority"

        // C05 shapes (T2.2): a carrier write whose only authority does not hold at the write,
        // a merely reserved Change reservation or an established alias that is dead there.
        // Uniform drawing meets them about once in 5,000 cases.
        let input =
            if chance random 8 then
                match random.Next 2 with
                | 0 when not reservations.IsEmpty ->
                    shapes.Add "shape=c05-reserved"
                    let reservation = pick random (Array.ofList reservations)
                    let carrier = carrierPlace ()

                    { input with
                        LoanCarriers = input.LoanCarriers @ [ reservation.Loan, carrier ]
                        Accesses =
                            input.Accesses
                            @ [ { Point = reservation.ReservedAt
                                  Place = reservation.Place
                                  Kind = WriteThroughAccess carrier } ] }
                | _ when ids >= 2 && not loans.IsEmpty ->
                    shapes.Add "shape=c05-dead-alias"
                    let loan = pick random (Array.ofList loans)

                    let alias =
                        LoanId.create ((LoanId.value loan.Loan + 1 + random.Next(ids - 1)) % ids)

                    let carrier = carrierPlace ()

                    { input with
                        LoanUses = input.LoanUses @ [ loan.Loan, loan.Point ]
                        SameAuthorityLoans = input.SameAuthorityLoans @ [ loan.Loan, alias ]
                        LoanCarriers = input.LoanCarriers @ [ alias, carrier ]
                        Accesses =
                            input.Accesses
                            @ [ { Point = loan.Point
                                  Place = loan.Place
                                  Kind = WriteThroughAccess carrier } ] }
                | _ -> input
            else
                input

        // Hostile identities (C04-class inputs and alien references).
        let input =
            if chance random 12 && ids > 0 then
                shapes.Add "mutation=hostile"

                match random.Next 4 with
                | 0 when not loans.IsEmpty ->
                    let copy = pick random (Array.ofList loans)

                    { input with
                        Loans = input.Loans @ [ { copy with Point = point () } ] }
                | 1 when not reservations.IsEmpty && not loans.IsEmpty ->
                    let first = loans.Head

                    { input with
                        ChangeReservations =
                            input.ChangeReservations
                            @ [ { reservations.Head with
                                    Loan = first.Loan } ] }
                | 2 ->
                    { input with
                        LoanUses = input.LoanUses @ [ loanId (), PointId.create (count + random.Next 3) ] }
                | _ ->
                    { input with
                        LoanKills = input.LoanKills @ [ LoanId.create (ids + 5), point () ]
                        Edges = input.Edges @ [ point (), PointId.create (count + 1) ] }
            else
                input

        // Fields outside the reference fragment: only the weaker oracles judge these.
        let input =
            if chance random 20 then
                shapes.Add "mutation=unmodeled"

                match random.Next 7 with
                | 0 ->
                    { input with
                        SharedStrongClaims =
                            [ for index in 0 .. random.Next(1, 3) - 1 ->
                                  { Claim = SharedClaimId.create index
                                    Backing = BackingId.create (random.Next 2)
                                    Place = place ()
                                    CreatedAt = point ()
                                    DischargedAt = (if chance random 50 then Some(point ()) else None) } ]
                        SharedLoanBackings =
                            (if ids = 0 then
                                 []
                             else
                                 [ loanId (), BackingId.create (random.Next 2) ])
                        SharedBackingReleases = [ point (), place (), place (), BackingId.create (random.Next 2) ] }
                | 1 ->
                    { input with
                        CrossingEvidence =
                            [ { Place = place ()
                                Fact = pick random [| ShareRequired; SendRequired; SyncRequired; NoSendRequired |] } ]
                        CrossingDemands =
                            [ { Point = point ()
                                Place = place ()
                                Fact = pick random [| ShareRequired; SendRequired; ThreadLocalRequired |] } ] }
                | 2 ->
                    { input with
                        SuspensionResumePolicy =
                            pick
                                random
                                [| SameExecutionContextSameNativeThread
                                   SameExecutionContextMayChangeNativeThread
                                   MayRelocateExecutionContext |]
                        SuspensionDemands =
                            [ { Point = point ()
                                Place = place ()
                                Requirement =
                                  pick
                                      random
                                      [| NoSuspendRequirement
                                         RetainedSharedBackingRequirement
                                         ContextRequirement SendRequired
                                         ContextRequirement NoSendRequired |] } ] }
                | 3 ->
                    let local = LocalId.create 3

                    { input with
                        Accesses =
                            input.Accesses
                            @ [ { Point = point ()
                                  Place =
                                    { Root = LocalId.create 0
                                      Projections = [ AffineIndexProjection(AffineLocal local) ] }
                                  Kind = WriteAccess } ]
                        AffineFacts = [ point (), AffineInterval(AffineLocal local, 0UL, uint64 (random.Next(1, 4))) ] }
                | 4 ->
                    { input with
                        SyntheticPoints = Set.ofList [ point () ] }
                | 5 ->
                    { input with
                        Loans =
                            input.Loans
                            @ [ issue
                                    (ids + 1)
                                    (place ())
                                    (pick
                                        random
                                        [| BackingLoan; InvalidationLoan; GenerationBoundLoan; ReleaseRetentionLoan |])
                                    (random.Next count) ] }
                | _ ->
                    { input with
                        Accesses =
                            input.Accesses
                            @ [ { Point = point ()
                                  Place = place ()
                                  Kind = pick random [| ResetAccess; RewindAccess; ReleaseAccess |] } ] }
            else
                input

        { Input = input
          Shapes = List.ofSeq shapes }

    // ---- Oracles ----

    // A budget refusal (T2.6: a value, no longer a throw) is a finding like an exception.
    let private solveOnce input =
        try
            Ok(RelationSolve.admitted input)
        with error ->
            Error error

    let private sameSolution (left: RelationSolution) (right: RelationSolution) =
        left.Errors = right.Errors
        && left.ConflictWitnesses = right.ConflictWitnesses
        && left.LoanStates.Value = right.LoanStates.Value

    /// The failure of one input, as (oracle, detail), or None.
    let checkInput (input: RelationInput) =
        match solveOnce input with
        | Error error -> Some("exception", $"{error.GetType().Name}: {error.Message}")
        | Ok first ->
            // An alien point is located once the solution reports it invalid.
            let points =
                first.Errors
                |> List.choose (function
                    | InvalidPoint at
                    | InvalidCrossingPoint at
                    | InvalidSharedClaimPoint(_, at) -> Some at
                    | _ -> None)
                |> List.append input.Points
                |> Set.ofList

            let unlocated =
                first.Errors
                |> List.tryFind (fun error ->
                    match error with
                    | InvalidPoint _
                    | InvalidCrossingPoint _
                    | InvalidSharedClaimPoint _ -> false
                    | _ ->
                        match RelationError.point error with
                        | Some at -> not (points.Contains at)
                        | None -> false)

            match unlocated with
            | Some error ->
                Some("unlocated", sprintf "%A names a point neither in the input nor reported invalid" error)
            | None ->
                match solveOnce input with
                | Error error -> Some("exception", $"second solve: {error.Message}")
                | Ok second when not (sameSolution first second) -> Some("nondeterministic", "two solves differ")
                | Ok _ ->
                    match FuzzReference.decide input with
                    | FuzzReference.Unmodeled _ -> None
                    | FuzzReference.Accept when not first.Errors.IsEmpty ->
                        Some("verdict", sprintf "reference accepts; solver rejects %A" first.Errors)
                    | FuzzReference.Reject reason when first.Errors.IsEmpty ->
                        Some("verdict", $"reference rejects ({reason}); solver accepts")
                    | _ -> None

    let check (case: Case) = checkInput case.Input

    // ---- Shrinking ----

    let shrink (keep: Case -> bool) (case: Case) =
        let mutable input = case.Input
        let still candidate = keep { case with Input = candidate }

        let field (get: RelationInput -> 'a list) (set: RelationInput -> 'a list -> RelationInput) =
            input <- set input (FuzzCore.shrinkList (fun items -> still (set input items)) (get input))

        let mutable changed = true

        while changed do
            let before = input
            field _.Accesses (fun i v -> { i with Accesses = v })
            field _.Loans (fun i v -> { i with Loans = v })
            field _.ChangeReservations (fun i v -> { i with ChangeReservations = v })
            field _.LoanUses (fun i v -> { i with LoanUses = v })
            field _.LoanKills (fun i v -> { i with LoanKills = v })
            field _.Edges (fun i v -> { i with Edges = v })
            field _.LoanCarriers (fun i v -> { i with LoanCarriers = v })
            field _.SameAuthorityLoans (fun i v -> { i with SameAuthorityLoans = v })
            field _.DisjointLoans (fun i v -> { i with DisjointLoans = v })
            field _.SharedStrongClaims (fun i v -> { i with SharedStrongClaims = v })
            field _.SharedLoanBackings (fun i v -> { i with SharedLoanBackings = v })
            field _.SharedBackingReleases (fun i v -> { i with SharedBackingReleases = v })
            field _.CrossingEvidence (fun i v -> { i with CrossingEvidence = v })
            field _.CrossingDemands (fun i v -> { i with CrossingDemands = v })
            field _.SuspensionDemands (fun i v -> { i with SuspensionDemands = v })
            field _.AffineFacts (fun i v -> { i with AffineFacts = v })
            field _.Points (fun i v -> { i with Points = v })
            changed <- input <> before

        { case with Input = input }

    let witness (case: Case) = sprintf "%A" case.Input

    let cover (case: Case) = case.Shapes

    let run options =
        FuzzCore.run options draw check shrink witness cover
