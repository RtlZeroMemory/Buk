namespace Buk.Mir

open System.Collections.Generic
open Buk.Base

type PointId = private PointId of int
type LoanId = private LoanId of int
type OriginId = private OriginId of int
type BackingId = private BackingId of int
type RegionId = private RegionId of int
type GenerationId = private GenerationId of int

[<RequireQualifiedAccess>]
module PointId =
    let create value = PointId value
    let value (PointId value) = value

[<RequireQualifiedAccess>]
module LoanId =
    let create value = LoanId value
    let value (LoanId value) = value

[<RequireQualifiedAccess>]
module OriginId =
    let create value = OriginId value

[<RequireQualifiedAccess>]
module BackingId =
    let create value = BackingId value

[<RequireQualifiedAccess>]
module RegionId =
    let create value = RegionId value

[<RequireQualifiedAccess>]
module GenerationId =
    let create value = GenerationId value

type PlaceProjection =
    | FieldProjection of FieldId
    | CaseFieldProjection of CaseId * FieldId
    | IndexProjection of int

type Place =
    { Root: LocalId
      Projections: PlaceProjection list }

type LoanKind =
    | SharedLoan
    | ExclusiveLoan

type AccessKind =
    | ReadAccess
    | WriteAccess
    | MoveAccess
    | InvalidateAccess

type LoanIssue =
    { Loan: LoanId
      Origin: OriginId
      Place: Place
      Kind: LoanKind
      Point: PointId }

type ChangeReservation =
    { Loan: LoanId
      Place: Place
      ReservedAt: PointId
      ActivatedAt: PointId option
      CompletedAt: PointId option }

type Access =
    { Point: PointId
      Place: Place
      Kind: AccessKind }

type Backing =
    { Backing: BackingId
      Region: RegionId
      Generation: GenerationId }

type BackingInvalidation =
    { Region: RegionId
      Generation: GenerationId
      Point: PointId }

type RelationInput =
    { Points: PointId list
      Edges: (PointId * PointId) list
      Loans: LoanIssue list
      LoanUses: (LoanId * PointId) list
      LoanKills: (LoanId * PointId) list
      ChangeReservations: ChangeReservation list
      Accesses: Access list
      Backings: Backing list
      PlaceBackings: (Place * BackingId) list
      Invalidations: BackingInvalidation list }

type RelationError =
    | InvalidPoint of PointId
    | DuplicateLoan of LoanId
    | UnknownLoan of LoanId
    | DeadLoanUse of LoanId * PointId
    | ActivationWithoutReservation of LoanId
    | CompletionWithoutActivation of LoanId
    | InvalidBacking of BackingId
    | DuplicateBacking of BackingId
    | ConflictingLoans of PointId * LoanId * LoanId
    | ConflictingAccess of PointId * LoanId * AccessKind
    | InvalidatedLiveBacking of PointId * LoanId * BackingId

type RelationSolution =
    { LiveLoans: (LoanId * PointId) list
      ReservedChanges: (LoanId * PointId) list
      ActiveChanges: (LoanId * PointId) list
      Errors: RelationError list }

[<RequireQualifiedAccess>]
module Relations =
    let placeOverlaps (left: Place) (right: Place) =
        if left.Root <> right.Root then
            false
        else
            let rec overlaps left right =
                match left, right with
                | [], _
                | _, [] -> true
                | FieldProjection leftField :: _, FieldProjection rightField :: _ when leftField <> rightField -> false
                | CaseFieldProjection(leftCase, leftField) :: _, CaseFieldProjection(rightCase, rightField) :: _ when
                    leftCase <> rightCase || leftField <> rightField
                    ->
                    false
                | IndexProjection leftIndex :: _, IndexProjection rightIndex :: _ when leftIndex <> rightIndex -> false
                | leftHead :: leftTail, rightHead :: rightTail when leftHead = rightHead -> overlaps leftTail rightTail
                | _ -> true

            overlaps left.Projections right.Projections

    let solve (input: RelationInput) =
        let points = input.Points |> Set.ofList
        let successors = Dictionary<PointId, ResizeArray<PointId>>()
        let predecessors = Dictionary<PointId, ResizeArray<PointId>>()

        let add (table: Dictionary<PointId, ResizeArray<PointId>>) key value =
            match table.TryGetValue key with
            | true, values -> values.Add value
            | _ -> table.Add(key, ResizeArray [ value ])

        input.Edges
        |> List.iter (fun (source, target) ->
            add successors source target
            add predecessors target source)

        let reachable (table: Dictionary<PointId, ResizeArray<PointId>>) starts blocked =
            let reached = HashSet<PointId>()
            let pending = Queue<PointId>()
            starts |> Seq.iter pending.Enqueue

            while pending.Count > 0 do
                let point = pending.Dequeue()

                if points.Contains point && reached.Add point && not (blocked point) then
                    match table.TryGetValue point with
                    | true, next -> next |> Seq.iter pending.Enqueue
                    | _ -> ()

            reached |> Set.ofSeq

        let loanIds = input.Loans |> List.map _.Loan
        let reservationIds = input.ChangeReservations |> List.map _.Loan
        let allLoanIds = Set.ofList (loanIds @ reservationIds)
        let errors = ResizeArray<RelationError>()

        input.Edges
        |> List.collect (fun (source, target) -> [ source; target ])
        |> List.append input.Points
        |> List.filter (points.Contains >> not)
        |> List.iter (InvalidPoint >> errors.Add)

        let duplicateLoans =
            (loanIds @ reservationIds)
            |> List.countBy id
            |> List.choose (fun (loan, count) -> if count > 1 then Some loan else None)
            |> Set.ofList

        duplicateLoans |> Set.iter (DuplicateLoan >> errors.Add)

        let validLoans =
            input.Loans |> List.filter (_.Loan >> duplicateLoans.Contains >> not)

        let validReservations =
            input.ChangeReservations
            |> List.filter (_.Loan >> duplicateLoans.Contains >> not)

        input.LoanUses @ input.LoanKills
        |> List.iter (fun (loan, point) ->
            if not (allLoanIds.Contains loan) then
                errors.Add(UnknownLoan loan)

            if not (points.Contains point) then
                errors.Add(InvalidPoint point))

        let killsByLoan =
            input.LoanKills
            |> List.groupBy fst
            |> Map.ofList
            |> Map.map (fun _ -> List.map snd >> Set.ofList)

        let usesByLoan =
            input.LoanUses
            |> List.groupBy fst
            |> Map.ofList
            |> Map.map (fun _ -> List.map snd >> Set.ofList)

        let live = Dictionary<LoanId, Set<PointId>>()
        let kinds = Dictionary<LoanId, LoanKind * Place>()

        validLoans
        |> List.iter (fun issue ->
            if not (points.Contains issue.Point) then
                errors.Add(InvalidPoint issue.Point)

            let kills = Map.tryFind issue.Loan killsByLoan |> Option.defaultValue Set.empty
            let uses = Map.tryFind issue.Loan usesByLoan |> Option.defaultValue Set.empty
            let forward = reachable successors [ issue.Point ] kills.Contains
            let backward = reachable predecessors uses kills.Contains
            live[issue.Loan] <- Set.difference (Set.intersect forward backward) kills
            kinds[issue.Loan] <- issue.Kind, issue.Place

            uses
            |> Set.filter (forward.Contains >> not)
            |> Set.iter (fun point -> errors.Add(DeadLoanUse(issue.Loan, point))))

        let reserved = Dictionary<LoanId, Set<PointId>>()
        let active = Dictionary<LoanId, Set<PointId>>()

        validReservations
        |> List.iter (fun reservation ->
            if not (points.Contains reservation.ReservedAt) then
                errors.Add(InvalidPoint reservation.ReservedAt)

            if reservation.ActivatedAt.IsNone && reservation.CompletedAt.IsSome then
                errors.Add(CompletionWithoutActivation reservation.Loan)

            reservation.ActivatedAt
            |> Option.filter (points.Contains >> not)
            |> Option.iter (InvalidPoint >> errors.Add)

            reservation.CompletedAt
            |> Option.filter (points.Contains >> not)
            |> Option.iter (InvalidPoint >> errors.Add)

            let completion = reservation.CompletedAt |> Option.toList |> Set.ofList

            let reservationReach =
                reachable successors [ reservation.ReservedAt ] completion.Contains

            let activationReach =
                reservation.ActivatedAt
                |> Option.map (fun point -> reachable successors [ point ] completion.Contains)
                |> Option.defaultValue Set.empty

            match reservation.ActivatedAt with
            | Some activation when not (reservationReach.Contains activation) ->
                errors.Add(ActivationWithoutReservation reservation.Loan)
            | _ -> ()

            match reservation.ActivatedAt, reservation.CompletedAt with
            | Some _, Some completion when not (activationReach.Contains completion) ->
                errors.Add(CompletionWithoutActivation reservation.Loan)
            | _ -> ()

            reserved[reservation.Loan] <- Set.difference (Set.difference reservationReach activationReach) completion
            active[reservation.Loan] <- Set.difference activationReach completion
            live[reservation.Loan] <- Set.difference reservationReach completion
            kinds[reservation.Loan] <- ExclusiveLoan, reservation.Place)

        let state loan point =
            let reserved' =
                reserved.TryGetValue loan
                |> function
                    | true, values -> values.Contains point
                    | _ -> false

            let active' =
                active.TryGetValue loan
                |> function
                    | true, values -> values.Contains point
                    | _ -> false

            reserved', active'

        let orderedLoans = allLoanIds |> Set.toList |> List.sortBy LoanId.value

        for index = 0 to orderedLoans.Length - 1 do
            let left = orderedLoans[index]

            for rightIndex = index + 1 to orderedLoans.Length - 1 do
                let right = orderedLoans[rightIndex]

                if live.ContainsKey left && live.ContainsKey right then
                    let leftKind, leftPlace = kinds[left]
                    let rightKind, rightPlace = kinds[right]

                    if placeOverlaps leftPlace rightPlace then
                        Set.intersect live[left] live[right]
                        |> Set.iter (fun point ->
                            let leftReserved, leftActive = state left point
                            let rightReserved, rightActive = state right point

                            if
                                leftActive
                                || rightActive
                                || (leftReserved && rightReserved)
                                || (leftReserved && rightKind = ExclusiveLoan && not rightReserved)
                                || (rightReserved && leftKind = ExclusiveLoan && not leftReserved)
                                || (not leftReserved
                                    && not rightReserved
                                    && (leftKind = ExclusiveLoan || rightKind = ExclusiveLoan))
                            then
                                errors.Add(ConflictingLoans(point, left, right)))

        input.Accesses
        |> List.iter (fun access ->
            if not (points.Contains access.Point) then
                errors.Add(InvalidPoint access.Point)

            orderedLoans
            |> List.iter (fun loan ->
                if live.ContainsKey loan && live[loan].Contains access.Point then
                    let kind, place = kinds[loan]
                    let reserved', active' = state loan access.Point

                    let conflict =
                        placeOverlaps place access.Place
                        && (match access.Kind with
                            | ReadAccess -> active' || (kind = ExclusiveLoan && not reserved')
                            | WriteAccess
                            | MoveAccess
                            | InvalidateAccess -> reserved' || active' || kind = SharedLoan || kind = ExclusiveLoan)

                    if conflict then
                        errors.Add(ConflictingAccess(access.Point, loan, access.Kind))))

        let duplicateBackings =
            input.Backings
            |> List.groupBy _.Backing
            |> List.choose (fun (backing, facts) ->
                if facts |> List.distinct |> List.length > 1 then
                    Some backing
                else
                    None)
            |> Set.ofList

        duplicateBackings |> Set.iter (DuplicateBacking >> errors.Add)

        let backings =
            input.Backings
            |> List.distinct
            |> List.filter (_.Backing >> duplicateBackings.Contains >> not)
            |> List.map (fun backing -> backing.Backing, backing)
            |> Map.ofList

        let placeBackings =
            input.PlaceBackings
            |> List.groupBy fst
            |> List.map (fun (place, facts) -> place, facts |> List.map snd |> Set.ofList)
            |> Map.ofList

        input.PlaceBackings
        |> List.iter (fun (_, backing) ->
            if not (Map.containsKey backing backings) then
                errors.Add(InvalidBacking backing))

        input.Invalidations
        |> List.iter (fun invalidation ->
            if not (points.Contains invalidation.Point) then
                errors.Add(InvalidPoint invalidation.Point)

            orderedLoans
            |> List.iter (fun loan ->
                if live.ContainsKey loan && live[loan].Contains invalidation.Point then
                    let _, place = kinds[loan]

                    Map.tryFind place placeBackings
                    |> Option.defaultValue Set.empty
                    |> Set.iter (fun backing ->
                        Map.tryFind backing backings
                        |> Option.iter (fun fact ->
                            if fact.Region = invalidation.Region && fact.Generation = invalidation.Generation then
                                errors.Add(InvalidatedLiveBacking(invalidation.Point, loan, backing))))))

        let pairs (table: Dictionary<LoanId, Set<PointId>>) =
            table
            |> Seq.collect (fun pair -> pair.Value |> Seq.map (fun point -> pair.Key, point))
            |> Seq.sortBy (fun (loan, point) -> LoanId.value loan, PointId.value point)
            |> Seq.toList

        { LiveLoans = pairs live
          ReservedChanges = pairs reserved
          ActiveChanges = pairs active
          Errors = errors |> Seq.distinct |> Seq.sortBy string |> Seq.toList }
