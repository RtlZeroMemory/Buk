// What this file is:
// The independent reference checker of the `relation` fuzz target (BORROW-CORE-001 T2.14). It
// decides accept or reject for a raw relation input inside its modeled fragment.
// What it does:
// Restates the relation contract of compiler/borrow-solver.md and the post-T2.2 write-through
// rule as an exhaustive, naive enumeration: liveness by explicit simple-path search over the
// point graph, then every loan pair and every loan/access pair at every point. `decide` returns
// `Unmodeled` for an input that leaves the fragment, so no verdict is claimed there.
// Why and how:
// The fuzz oracle is only as good as its independence: this file shares no code with
// `Relations.solve`, only the input types it reads. It works on plain integers, enumerates
// paths instead of running a worklist, and states the conflict rules as a small table of loan
// modes. It is deliberately slow (inputs of a few points) and never optimised. The modeled
// fragment and the unmodeled fields are listed in tests/fuzz/README.md.
namespace Buk.Tests

open Buk.Base
open Buk.Mir

module internal FuzzReference =

    type Verdict =
        | Accept
        | Reject of string
        | Unmodeled of string

    // The mode a live loan holds at one point. A reservation is Reserved before its activation
    // and Active from it; an ordinary loan keeps its issued kind.
    type private Mode =
        | SharedMode
        | ExclusiveMode
        | ReservedMode
        | ActiveMode

    type private Projection =
        | Field of int
        | Index of int

    type private PlaceR = { Root: int; Path: Projection list }

    type private LoanR =
        { Id: int
          Place: PlaceR
          Exclusive: bool
          Issue: int
          // Some (activation, completion) for a change reservation.
          Reservation: (int option * int option) option }

    let private projection =
        function
        | FieldProjection field -> Some(Field(FieldId.value field))
        | IndexProjection index -> Some(Index index)
        | _ -> None

    let private placeOf (place: Place) =
        let path = place.Projections |> List.map projection

        if path |> List.forall Option.isSome then
            Some
                { Root = LocalId.value place.Root
                  Path = path |> List.choose id }
        else
            None

    // Two places overlap when they share a root and, at the first position where their paths
    // differ, the two projections are of different kinds (nothing proves them apart) — or one
    // path is a prefix of the other.
    let private overlap (left: PlaceR) (right: PlaceR) =
        let rec walk left right =
            match left, right with
            | [], _
            | _, [] -> true
            | l :: lt, r :: rt when l = r -> walk lt rt
            | Field _ :: _, Field _ :: _ -> false
            | Index _ :: _, Index _ :: _ -> false
            | _ -> true

        left.Root = right.Root && walk left.Path right.Path

    let private covers (broader: PlaceR) (narrower: PlaceR) =
        broader.Root = narrower.Root
        && broader.Path.Length <= narrower.Path.Length
        && List.truncate broader.Path.Length narrower.Path = broader.Path

    /// Decides one input. Fields outside the fragment make it Unmodeled.
    let decide (input: RelationInput) : Verdict =
        let outside =
            [ if not input.AffineFacts.IsEmpty then
                  "AffineFacts"
              if not input.SharedStrongClaims.IsEmpty then
                  "SharedStrongClaims"
              if not input.SharedLoanBackings.IsEmpty then
                  "SharedLoanBackings"
              if not input.SharedBackingReleases.IsEmpty then
                  "SharedBackingReleases"
              if not input.CrossingEvidence.IsEmpty then
                  "CrossingEvidence"
              if not input.CrossingDemands.IsEmpty then
                  "CrossingDemands"
              if not input.SuspensionDemands.IsEmpty then
                  "SuspensionDemands"
              if not input.SyntheticPoints.IsEmpty then
                  "SyntheticPoints"
              if
                  input.Loans
                  |> List.exists (fun loan -> loan.Kind <> SharedLoan && loan.Kind <> ExclusiveLoan)
              then
                  "passive loan kinds"
              if
                  input.Accesses
                  |> List.exists (fun access ->
                      match access.Kind with
                      | ResetAccess
                      | RewindAccess
                      | ReleaseAccess -> true
                      | _ -> false)
              then
                  "boundary-event accesses"
              if
                  (input.Loans |> List.exists (fun loan -> (placeOf loan.Place).IsNone))
                  || (input.ChangeReservations
                      |> List.exists (fun loan -> (placeOf loan.Place).IsNone))
                  || (input.Accesses
                      |> List.exists (fun access ->
                          (placeOf access.Place).IsNone
                          || (match access.Kind with
                              | WriteThroughAccess carrier -> (placeOf carrier).IsNone
                              | _ -> false)))
                  || (input.LoanCarriers |> List.exists (fun (_, carrier) -> (placeOf carrier).IsNone))
              then
                  "range or affine projections" ]

        if not outside.IsEmpty then
            Unmodeled(String.concat ", " outside)
        else
            let points = input.Points |> List.map PointId.value |> Set.ofList
            let edges = input.Edges |> List.map (fun (a, b) -> PointId.value a, PointId.value b)
            let loanIds = input.Loans |> List.map (fun loan -> LoanId.value loan.Loan)

            let reservationIds =
                input.ChangeReservations |> List.map (fun loan -> LoanId.value loan.Loan)

            let allIds = loanIds @ reservationIds
            let known = Set.ofList allIds
            let problems = ResizeArray<string>()
            let problem text = problems.Add text

            // ---- Well-formedness ----
            for a, b in edges do
                if not (points.Contains a) || not (points.Contains b) then
                    problem $"edge {a}->{b} names an unknown point"

            for id in allIds |> List.countBy id |> List.filter (fun (_, n) -> n > 1) |> List.map fst do
                problem $"loan {id} is issued twice"

            let duplicated =
                allIds
                |> List.countBy id
                |> List.filter (fun (_, n) -> n > 1)
                |> List.map fst
                |> Set.ofList

            for loan, at in input.LoanUses @ input.LoanKills do
                if not (known.Contains(LoanId.value loan)) then
                    problem $"use/kill names unknown loan {LoanId.value loan}"

                if not (points.Contains(PointId.value at)) then
                    problem $"use/kill at unknown point {PointId.value at}"

            for loan, _ in input.LoanCarriers do
                if not (known.Contains(LoanId.value loan)) then
                    problem $"carrier names unknown loan {LoanId.value loan}"

            for a, b in input.SameAuthorityLoans do
                for loan in [ a; b ] do
                    if not (known.Contains(LoanId.value loan)) then
                        problem $"same-authority names unknown loan {LoanId.value loan}"

            for a, b in input.DisjointLoans do
                if
                    a = b
                    || not (known.Contains(LoanId.value a))
                    || not (known.Contains(LoanId.value b))
                then
                    problem $"contradictory disjoint loans {LoanId.value a},{LoanId.value b}"

            for access in input.Accesses do
                if not (points.Contains(PointId.value access.Point)) then
                    problem $"access at unknown point {PointId.value access.Point}"

            // ---- Paths ----
            let successors p =
                edges |> List.filter (fun (a, _) -> a = p) |> List.map snd |> List.distinct

            let predecessors p =
                edges |> List.filter (fun (_, b) -> b = p) |> List.map fst |> List.distinct

            // Every point that ends a simple path from `start` along `next` whose points before
            // the end all avoid `stops` (the start included, unless the path is the start alone).
            let pathEnds (next: int -> int list) (stops: Set<int>) start =
                let found = System.Collections.Generic.HashSet<int>()

                let rec extend visited current =
                    found.Add current |> ignore

                    if not (Set.contains current stops) then
                        for following in next current do
                            if not (Set.contains following visited) then
                                extend (Set.add following visited) following

                extend (Set.singleton start) start
                Set.ofSeq found

            let usesOf id =
                input.LoanUses
                |> List.filter (fun (loan, _) -> LoanId.value loan = id)
                |> List.map (snd >> PointId.value)
                |> Set.ofList

            let killsOf id =
                input.LoanKills
                |> List.filter (fun (loan, _) -> LoanId.value loan = id)
                |> List.map (snd >> PointId.value)
                |> Set.ofList

            let loans =
                [ for loan in input.Loans do
                      if not (duplicated.Contains(LoanId.value loan.Loan)) then
                          yield
                              { Id = LoanId.value loan.Loan
                                Place = (placeOf loan.Place).Value
                                Exclusive = (loan.Kind = ExclusiveLoan)
                                Issue = PointId.value loan.Point
                                Reservation = None }
                  for loan in input.ChangeReservations do
                      if not (duplicated.Contains(LoanId.value loan.Loan)) then
                          yield
                              { Id = LoanId.value loan.Loan
                                Place = (placeOf loan.Place).Value
                                Exclusive = true
                                Issue = PointId.value loan.ReservedAt
                                Reservation =
                                  Some(
                                      loan.ActivatedAt |> Option.map PointId.value,
                                      loan.CompletedAt |> Option.map PointId.value
                                  ) } ]

            // The points where each loan holds a mode.
            let modes =
                [ for loan in loans do
                      if not (points.Contains loan.Issue) then
                          problem $"loan {loan.Id} issued at unknown point {loan.Issue}"

                      let kills = killsOf loan.Id
                      let uses = usesOf loan.Id

                      match loan.Reservation with
                      | None ->
                          // Live: on a kill-free path from the issue through the point to a use.
                          // A point's uses come before its kill (COINCIDENT-USE-LIVENESS-001), so
                          // the backward walk from a use passes through a kill that is also a use.
                          let reached = pathEnds successors kills loan.Issue
                          let killsAfterUses = Set.difference kills uses

                          for used in uses do
                              if not (reached.Contains used) then
                                  problem $"loan {loan.Id} used at {used} where it cannot be live"

                          let live =
                              points
                              |> Set.filter (fun p ->
                                  not (kills.Contains p)
                                  && reached.Contains p
                                  && (uses
                                      |> Set.exists (fun used ->
                                          (pathEnds predecessors killsAfterUses used).Contains p)))

                          yield
                              loan,
                              (live
                               |> Set.toList
                               |> List.map (fun p -> p, (if loan.Exclusive then ExclusiveMode else SharedMode)))
                      | Some(activation, completion) ->
                          if activation.IsNone && completion.IsSome then
                              problem $"reservation {loan.Id} completes without activation"

                          for point in Option.toList activation @ Option.toList completion do
                              if not (points.Contains point) then
                                  problem $"reservation {loan.Id} names unknown point {point}"

                          let stops = Set.union kills (Option.toList completion |> Set.ofList)
                          let reserved = pathEnds successors stops loan.Issue

                          let activeReach =
                              match activation with
                              | Some point -> pathEnds successors stops point
                              | None -> Set.empty

                          match activation with
                          | Some point when not (reserved.Contains point) || kills.Contains point ->
                              problem $"reservation {loan.Id} activates outside its reservation"
                          | _ -> ()

                          match activation, completion with
                          | Some _, Some point when not (activeReach.Contains point) ->
                              problem $"reservation {loan.Id} completes outside its activation"
                          | _ -> ()

                          let live = Set.difference reserved stops

                          for used in uses do
                              if not (live.Contains used) then
                                  problem $"reservation {loan.Id} used at {used} where it is not live"

                          yield
                              loan,
                              [ for p in live do
                                    yield
                                        p,
                                        (if (Set.difference activeReach stops).Contains p then
                                             ActiveMode
                                         else
                                             ReservedMode) ] ]

            let modeAt (loan: LoanR) point =
                modes
                |> List.find (fun (candidate, _) -> candidate.Id = loan.Id)
                |> snd
                |> List.tryFind (fun (p, _) -> p = point)
                |> Option.map snd

            let pairIn pairs a b =
                pairs
                |> List.exists (fun (x, y) ->
                    let x, y = LoanId.value x, LoanId.value y
                    (x = a && y = b) || (x = b && y = a))

            // ---- Loan against loan ----
            // Two loans whose issues lie on no common path never coexist.
            let ordered (a: LoanR) (b: LoanR) =
                (pathEnds successors Set.empty a.Issue).Contains b.Issue
                || (pathEnds successors Set.empty b.Issue).Contains a.Issue

            let clash first second =
                match first, second with
                | SharedMode, SharedMode
                | SharedMode, ReservedMode
                | ReservedMode, SharedMode -> false
                | _ -> true

            for left in loans do
                for right in loans do
                    if
                        left.Id < right.Id
                        && not (pairIn input.DisjointLoans left.Id right.Id)
                        && not (pairIn input.SameAuthorityLoans left.Id right.Id)
                        && ordered left right
                        && overlap left.Place right.Place
                    then
                        for p in points do
                            match modeAt left p, modeAt right p with
                            | Some l, Some r when clash l r -> problem $"loans {left.Id} and {right.Id} conflict at {p}"
                            | _ -> ()

            // ---- Loan against access ----
            let carriers id =
                input.LoanCarriers
                |> List.filter (fun (loan, _) -> LoanId.value loan = id)
                |> List.map (snd >> placeOf >> Option.get)

            // The post-T2.2 authority rule: an ordinary authority authorizes while live (or when
            // used at the write's own point, uses before kills); a reservation only while active.
            let authorizes (authority: LoanR) point =
                match modeAt authority point with
                | Some ActiveMode
                | Some ExclusiveMode -> true
                | Some _ -> false
                | None -> authority.Reservation.IsNone && (usesOf authority.Id).Contains point

            for access in input.Accesses do
                let at = PointId.value access.Point
                let place = (placeOf access.Place).Value

                for loan in loans do
                    match modeAt loan at with
                    | Some mode when overlap loan.Place place ->
                        let conflict =
                            match access.Kind with
                            | ReadAccess -> mode = ActiveMode || mode = ExclusiveMode
                            | WriteThroughAccess carrier ->
                                let carrier = (placeOf carrier).Value

                                let authorized =
                                    loan.Exclusive
                                    && covers loan.Place place
                                    && loans
                                       |> List.exists (fun authority ->
                                           (authority.Id = loan.Id
                                            || pairIn input.SameAuthorityLoans authority.Id loan.Id)
                                           && authority.Exclusive
                                           && covers authority.Place place
                                           && carriers authority.Id |> List.contains carrier
                                           && authorizes authority at)

                                // Disjoint sibling authority (compiler/borrow-solver.md): the
                                // carrier holds another exclusive authority, live at the write (a
                                // reservation: active), containing the written place and proven
                                // disjoint from this loan; the write lands in its part.
                                let disjointSibling =
                                    loans
                                    |> List.exists (fun authority ->
                                        authority.Id <> loan.Id
                                        && pairIn input.DisjointLoans authority.Id loan.Id
                                        && authority.Exclusive
                                        && covers authority.Place place
                                        && carriers authority.Id |> List.contains carrier
                                        && (match modeAt authority at with
                                            | Some ActiveMode
                                            | Some ExclusiveMode -> true
                                            | _ -> false))

                                not authorized && not disjointSibling
                            | _ -> true

                        if conflict then
                            problem $"loan {loan.Id} conflicts with {access.Kind} at {at}"
                    | _ -> ()

            if problems.Count = 0 then Accept else Reject problems[0]
