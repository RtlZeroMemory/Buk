namespace Buk.Mir

open System.Collections.Generic
open Buk.Base

type PointId = private PointId of int
type LoanId = private LoanId of int
type OriginId = private OriginId of int
type BackingId = private BackingId of int
type RegionId = private RegionId of int
type GenerationId = private GenerationId of int
type MarkId = private MarkId of int
type SharedClaimId = private SharedClaimId of int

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

[<RequireQualifiedAccess>]
module MarkId =
    let create value = MarkId value

[<RequireQualifiedAccess>]
module SharedClaimId =
    let create value = SharedClaimId value

type PlaceProjection =
    | FieldProjection of FieldId
    | CaseFieldProjection of CaseId * FieldId
    | IndexProjection of int
    | RangeProjection of uint64 * uint64

type Place =
    { Root: LocalId
      Projections: PlaceProjection list }

type LoanKind =
    | SharedLoan
    | ExclusiveLoan
    | BackingLoan
    | InvalidationLoan
    | NextChangeRetentionLoan
    | ResetInvalidationLoan
    | ResetRetentionLoan
    | GenerationBoundLoan
    | RewindInvalidationLoan
    | RewindRetentionLoan
    | ReleaseInvalidationLoan
    | ReleaseRetentionLoan

type AccessKind =
    | ReadAccess
    | WriteAccess
    | MoveAccess
    | InvalidateAccess
    | ResetAccess
    | RewindAccess
    | ReleaseAccess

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

type ArenaMark =
    { Mark: MarkId
      Region: RegionId
      Generation: GenerationId }

type ArenaRewind = { Mark: MarkId; Point: PointId }

type SharedStrongClaim =
    { Claim: SharedClaimId
      Backing: BackingId
      Place: Place
      CreatedAt: PointId
      DischargedAt: PointId option }

type CrossingEvidence = { Place: Place; Fact: CrossingFact }

type CrossingDemand =
    { Point: PointId
      Place: Place
      Fact: CrossingFact }

type SuspensionRequirement =
    | NoSuspendRequirement
    | RetainedSharedBackingRequirement
    | ContextRequirement of CrossingFact

type SuspensionResumePolicy =
    | SameExecutionContextSameNativeThread
    | SameExecutionContextMayChangeNativeThread
    | MayRelocateExecutionContext

type SuspensionDemand =
    { Point: PointId
      Place: Place
      Requirement: SuspensionRequirement }

type RelationInput =
    { Points: PointId list
      Edges: (PointId * PointId) list
      Loans: LoanIssue list
      LoanUses: (LoanId * PointId) list
      LoanKills: (LoanId * PointId) list
      ChangeReservations: ChangeReservation list
      Accesses: Access list
      DisjointPlaces: (Place * Place) list
      DisjointLoans: (LoanId * LoanId) list
      SharedStrongClaims: SharedStrongClaim list
      SharedLoanBackings: (LoanId * BackingId) list
      LoanCarriers: (LoanId * Place) list
      CrossingEvidence: CrossingEvidence list
      CrossingDemands: CrossingDemand list
      SuspensionResumePolicy: SuspensionResumePolicy
      SuspensionDemands: SuspensionDemand list
      Backings: Backing list
      PlaceBackings: (Place * BackingId) list
      Invalidations: BackingInvalidation list
      RegionChildren: (RegionId * RegionId) list
      Marks: ArenaMark list
      BackingsAfterMarks: (BackingId * MarkId) list
      Rewinds: ArenaRewind list }

type RelationError =
    | InvalidPoint of PointId
    | DuplicateLoan of LoanId
    | UnknownLoan of LoanId
    | DeadLoanUse of LoanId * PointId
    | ActivationWithoutReservation of LoanId
    | CompletionWithoutActivation of LoanId
    | InvalidBacking of BackingId
    | DuplicateBacking of BackingId
    | InvalidMark of MarkId
    | DuplicateMark of MarkId
    | CyclicRegion of RegionId
    | MultipleRegionParents of RegionId
    | InvalidGeneration of RegionId * GenerationId
    | ConflictingLoans of PointId * LoanId * LoanId
    | ConflictingAccess of PointId * LoanId * AccessKind
    | ContradictoryDisjoint of Place * Place
    | ContradictoryDisjointLoan of LoanId * LoanId
    | DuplicateSharedClaim of SharedClaimId
    | InvalidSharedClaimLoan of LoanId
    | ContradictorySharedLoanBacking of LoanId
    | InvalidSharedClaimPoint of SharedClaimId * PointId
    | InvalidCrossingPoint of PointId
    | ContradictoryCrossingEvidence of Place
    | UnsatisfiedCrossingDemand of PointId * Place * CrossingFact
    | NoSuspendAcrossSuspension of PointId * Place
    | MissingRetainedSuspensionBacking of PointId * Place
    | UnsatisfiedSuspensionContext of PointId * Place * CrossingFact
    | InvalidatedLiveBacking of PointId * LoanId * BackingId

type RelationSolution =
    { LiveLoans: (LoanId * PointId) list
      ReservedChanges: (LoanId * PointId) list
      ActiveChanges: (LoanId * PointId) list
      ConflictWitnesses: (RelationError * LoanId * PointId option) list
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
                | RangeProjection(leftStart, leftEnd) :: _, RangeProjection(rightStart, rightEnd) :: _ when
                    leftStart < leftEnd
                    && rightStart < rightEnd
                    && (leftEnd <= rightStart || rightEnd <= leftStart)
                    ->
                    false
                | IndexProjection index :: _, RangeProjection(start, finish) :: _
                | RangeProjection(start, finish) :: _, IndexProjection index :: _ when
                    start < finish && (uint64 index < start || uint64 index >= finish)
                    ->
                    false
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

        let contains broader narrower =
            broader.Root = narrower.Root
            && broader.Projections.Length <= narrower.Projections.Length
            && List.take broader.Projections.Length narrower.Projections = broader.Projections

        let disjoint =
            input.DisjointPlaces
            |> List.choose (fun (left, right) ->
                if placeOverlaps left right then
                    errors.Add(ContradictoryDisjoint(left, right))
                    None
                else
                    Some(left, right))

        let provenDisjoint left right =
            disjoint
            |> List.exists (fun (first, second) ->
                (contains first left && contains second right)
                || (contains first right && contains second left))

        let disjointLoans =
            input.DisjointLoans
            |> List.choose (fun (left, right) ->
                if
                    left = right
                    || not (allLoanIds.Contains left)
                    || not (allLoanIds.Contains right)
                then
                    errors.Add(ContradictoryDisjointLoan(left, right))
                    None
                else
                    Some(left, right))

        let provenDisjointLoans left right =
            disjointLoans
            |> List.exists (fun (first, second) -> (first = left && second = right) || (first = right && second = left))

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

        let issuePoints =
            (validLoans |> List.map (fun loan -> loan.Loan, loan.Point))
            @ (validReservations |> List.map (fun loan -> loan.Loan, loan.ReservedAt))
            |> Map.ofList

        let reachableFrom = Dictionary<PointId, Set<PointId>>()

        let reaches source target =
            let reached =
                match reachableFrom.TryGetValue source with
                | true, reached -> reached
                | _ ->
                    let reached = reachable successors [ source ] (fun _ -> false)
                    reachableFrom[source] <- reached
                    reached

            reached.Contains target

        let canCoexist left right =
            match Map.tryFind left issuePoints, Map.tryFind right issuePoints with
            | Some leftPoint, Some rightPoint -> reaches leftPoint rightPoint || reaches rightPoint leftPoint
            | _ -> true

        let crossingByPlace =
            input.CrossingEvidence
            |> List.groupBy _.Place
            |> List.map (fun (place, evidence) -> place, (evidence |> List.map _.Fact |> Set.ofList))
            |> Map.ofList

        crossingByPlace
        |> Map.iter (fun place facts ->
            if
                (facts.Contains SendRequired && facts.Contains NoSendRequired)
                || (facts.Contains ThreadLocalRequired && not (facts.Contains NoSendRequired))
                || (facts.Contains SyncRequired && not (facts.Contains ShareRequired))
            then
                errors.Add(ContradictoryCrossingEvidence place))

        input.CrossingDemands
        |> List.iter (fun demand ->
            if not (points.Contains demand.Point) then
                errors.Add(InvalidCrossingPoint demand.Point)
            else
                let facts =
                    Map.tryFind demand.Place crossingByPlace |> Option.defaultValue Set.empty

                let satisfied =
                    facts.Contains demand.Fact
                    || (demand.Fact = ShareRequired && facts.Contains SyncRequired)

                if not satisfied then
                    errors.Add(UnsatisfiedCrossingDemand(demand.Point, demand.Place, demand.Fact)))

        let duplicateClaims =
            input.SharedStrongClaims
            |> List.countBy _.Claim
            |> List.choose (fun (claim, count) -> if count > 1 then Some claim else None)
            |> Set.ofList

        duplicateClaims |> Set.iter (DuplicateSharedClaim >> errors.Add)

        let sharedClaims =
            input.SharedStrongClaims
            |> List.filter (fun claim ->
                if duplicateClaims.Contains claim.Claim then
                    false
                elif not (points.Contains claim.CreatedAt) then
                    errors.Add(InvalidSharedClaimPoint(claim.Claim, claim.CreatedAt))
                    false
                elif claim.DischargedAt |> Option.exists (points.Contains >> not) then
                    errors.Add(InvalidSharedClaimPoint(claim.Claim, claim.DischargedAt.Value))
                    false
                else
                    true)

        let sharedLoanBackings =
            input.SharedLoanBackings
            |> List.groupBy fst
            |> List.choose (fun (loan, values) ->
                let backings = values |> List.map snd |> List.distinct

                if not (allLoanIds.Contains loan) then
                    errors.Add(InvalidSharedClaimLoan loan)
                    None
                elif backings.Length <> 1 then
                    errors.Add(ContradictorySharedLoanBacking loan)
                    None
                else
                    Some(loan, backings.Head))
            |> Map.ofList

        let claimsCreatedAt = sharedClaims |> List.groupBy _.CreatedAt |> Map.ofList

        let claimsDischargedAt =
            sharedClaims
            |> List.choose (fun claim -> claim.DischargedAt |> Option.map (fun point -> point, claim))
            |> List.groupBy fst
            |> List.map (fun (point, claims) -> point, claims |> List.map snd)
            |> Map.ofList

        let entryPoints =
            points
            |> Set.filter (fun point ->
                match predecessors.TryGetValue point with
                | true, values -> values.Count = 0
                | _ -> true)

        let reachablePoints = reachable successors entryPoints (fun _ -> false)
        let allClaims = sharedClaims |> List.map _.Claim |> Set.ofList
        let claimState = Dictionary<PointId, Set<SharedClaimId>>()
        let claimOut = Dictionary<PointId, Set<SharedClaimId>>()

        reachablePoints
        |> Set.iter (fun point ->
            claimState[point] <- if entryPoints.Contains point then Set.empty else allClaims
            claimOut[point] <- if entryPoints.Contains point then Set.empty else allClaims)

        let mutable claimsChanged = true

        while claimsChanged do
            claimsChanged <- false

            for point in reachablePoints do
                let incomingClaims =
                    if entryPoints.Contains point then
                        Set.empty
                    else
                        match predecessors.TryGetValue point with
                        | true, values ->
                            values
                            |> Seq.filter reachablePoints.Contains
                            |> Seq.map (fun predecessor -> claimOut[predecessor])
                            |> Seq.reduce Set.intersect
                        | _ -> Set.empty

                let atPoint =
                    Map.tryFind point claimsCreatedAt
                    |> Option.defaultValue []
                    |> List.fold (fun state claim -> Set.add claim.Claim state) incomingClaims

                let afterPoint =
                    Map.tryFind point claimsDischargedAt
                    |> Option.defaultValue []
                    |> List.fold (fun state claim -> Set.remove claim.Claim state) atPoint

                if claimState[point] <> atPoint || claimOut[point] <> afterPoint then
                    claimState[point] <- atPoint
                    claimOut[point] <- afterPoint
                    claimsChanged <- true

        let carriersByLoan =
            input.LoanCarriers
            |> List.groupBy fst
            |> List.map (fun (loan, carriers) -> loan, carriers |> List.map snd |> List.distinct)
            |> Map.ofList

        input.LoanCarriers
        |> List.iter (fun (loan, _) ->
            if not (allLoanIds.Contains loan) then
                errors.Add(UnknownLoan loan))

        let liveStrongClaim backing point =
            match claimState.TryGetValue point with
            | true, liveClaims ->
                sharedClaims
                |> List.exists (fun claim -> claim.Backing = backing && liveClaims.Contains claim.Claim)
            | _ -> false

        input.SuspensionDemands
        |> List.iter (fun demand ->
            if not (points.Contains demand.Point) then
                errors.Add(InvalidCrossingPoint demand.Point)
            else
                match demand.Requirement with
                | NoSuspendRequirement -> errors.Add(NoSuspendAcrossSuspension(demand.Point, demand.Place))
                | ContextRequirement fact ->
                    let satisfied =
                        match input.SuspensionResumePolicy, fact with
                        | SameExecutionContextSameNativeThread, (NoSendRequired | ThreadLocalRequired) -> true
                        | SameExecutionContextMayChangeNativeThread, NoSendRequired -> true
                        | MayRelocateExecutionContext, SendRequired -> true
                        | _, (ShareRequired | SyncRequired | StableAddressRequired) -> true
                        | _ -> false

                    if not satisfied then
                        errors.Add(UnsatisfiedSuspensionContext(demand.Point, demand.Place, fact))
                | RetainedSharedBackingRequirement ->
                    let retained =
                        orderedLoans
                        |> List.exists (fun loan ->
                            match kinds.TryGetValue loan, live.TryGetValue loan with
                            | (true, (BackingLoan, _)), (true, livePoints) when livePoints.Contains demand.Point ->
                                let carriesDemand =
                                    Map.tryFind loan carriersByLoan
                                    |> Option.defaultValue []
                                    |> List.exists (placeOverlaps demand.Place)

                                carriesDemand
                                && (Map.tryFind loan sharedLoanBackings
                                    |> Option.exists (fun backing -> liveStrongClaim backing demand.Point))
                            | _ -> false)

                    if not retained then
                        errors.Add(MissingRetainedSuspensionBacking(demand.Point, demand.Place)))

        let releaseHasSurvivingClaim loan (access: Access) =
            match Map.tryFind loan sharedLoanBackings, claimState.TryGetValue access.Point with
            | Some backing, (true, liveClaims) ->
                let released =
                    sharedClaims
                    |> List.filter (fun claim ->
                        claim.Backing = backing
                        && claim.Place = access.Place
                        && claim.DischargedAt = Some access.Point)
                    |> List.map _.Claim
                    |> Set.ofList

                not released.IsEmpty
                && sharedClaims
                   |> List.exists (fun claim ->
                       claim.Backing = backing
                       && not (released.Contains claim.Claim)
                       && liveClaims.Contains claim.Claim)
            | _ -> false

        for index = 0 to orderedLoans.Length - 1 do
            let left = orderedLoans[index]

            for rightIndex = index + 1 to orderedLoans.Length - 1 do
                let right = orderedLoans[rightIndex]

                if live.ContainsKey left && live.ContainsKey right then
                    let leftKind, leftPlace = kinds[left]
                    let rightKind, rightPlace = kinds[right]

                    if
                        placeOverlaps leftPlace rightPlace
                        && not (provenDisjoint leftPlace rightPlace)
                        && not (provenDisjointLoans left right)
                        && canCoexist left right
                    then
                        Set.intersect live[left] live[right]
                        |> Set.iter (fun point ->
                            let leftReserved, leftActive = state left point
                            let rightReserved, rightActive = state right point

                            let leftIssuedExclusive = leftKind = ExclusiveLoan && not leftReserved
                            let rightIssuedExclusive = rightKind = ExclusiveLoan && not rightReserved

                            let passive kind =
                                kind = BackingLoan
                                || kind = InvalidationLoan
                                || kind = NextChangeRetentionLoan
                                || kind = ResetInvalidationLoan
                                || kind = ResetRetentionLoan
                                || kind = GenerationBoundLoan
                                || kind = RewindInvalidationLoan
                                || kind = RewindRetentionLoan
                                || kind = ReleaseInvalidationLoan
                                || kind = ReleaseRetentionLoan

                            if
                                (leftActive && not (passive rightKind))
                                || (rightActive && not (passive leftKind))
                                || (leftReserved && rightReserved)
                                || (leftReserved && rightIssuedExclusive)
                                || (rightReserved && leftIssuedExclusive)
                                || (not leftReserved
                                    && not rightReserved
                                    && ((leftKind = ExclusiveLoan && not (passive rightKind))
                                        || (rightKind = ExclusiveLoan && not (passive leftKind))))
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
                        && not (provenDisjoint place access.Place)
                        && (match access.Kind with
                            | ReadAccess -> active' || (kind = ExclusiveLoan && not reserved')
                            | WriteAccess ->
                                reserved'
                                || active'
                                || kind = SharedLoan
                                || kind = ExclusiveLoan
                                || kind = InvalidationLoan
                                || kind = NextChangeRetentionLoan
                            | MoveAccess
                            | InvalidateAccess ->
                                access.Kind <> MoveAccess || not (releaseHasSurvivingClaim loan access)
                            | ResetAccess ->
                                kind = SharedLoan
                                || kind = ExclusiveLoan
                                || kind = BackingLoan
                                || kind = ResetInvalidationLoan
                                || kind = ResetRetentionLoan
                                || kind = GenerationBoundLoan
                            | RewindAccess ->
                                kind = SharedLoan
                                || kind = ExclusiveLoan
                                || kind = BackingLoan
                                || kind = RewindInvalidationLoan
                                || kind = RewindRetentionLoan
                            | ReleaseAccess ->
                                kind = SharedLoan
                                || kind = ExclusiveLoan
                                || kind = BackingLoan
                                || kind = ReleaseInvalidationLoan
                                || kind = ReleaseRetentionLoan)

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

        let duplicateMarks =
            input.Marks
            |> List.countBy _.Mark
            |> List.choose (fun (mark, count) -> if count > 1 then Some mark else None)
            |> Set.ofList

        duplicateMarks |> Set.iter (DuplicateMark >> errors.Add)

        let marks =
            input.Marks
            |> List.filter (_.Mark >> duplicateMarks.Contains >> not)
            |> List.map (fun mark -> mark.Mark, mark)
            |> Map.ofList

        let regions =
            (backings |> Map.values |> Seq.map _.Region)
            |> Seq.append (marks |> Map.values |> Seq.map _.Region)
            |> Seq.append (input.RegionChildren |> Seq.collect (fun (child, parent) -> [ child; parent ]))
            |> Set.ofSeq

        let parents =
            input.RegionChildren
            |> List.groupBy fst
            |> List.map (fun (child, facts) -> child, facts |> List.map snd |> Set.ofList)
            |> Map.ofList

        parents
        |> Map.iter (fun child values ->
            if values.Count > 1 then
                errors.Add(MultipleRegionParents child))

        let descendsFrom child ancestor =
            let reached = HashSet<RegionId>()
            let pending = Queue<RegionId>()
            pending.Enqueue child
            let mutable found = false

            while pending.Count > 0 && not found do
                let region = pending.Dequeue()

                if reached.Add region then
                    if region = ancestor then
                        found <- true
                    else
                        Map.tryFind region parents
                        |> Option.defaultValue Set.empty
                        |> Set.iter pending.Enqueue

            found

        regions
        |> Set.iter (fun region ->
            Map.tryFind region parents
            |> Option.defaultValue Set.empty
            |> Set.filter (fun parent -> descendsFrom parent region)
            |> Set.iter (fun _ -> errors.Add(CyclicRegion region)))

        input.BackingsAfterMarks
        |> List.iter (fun (backing, mark) ->
            if not (Map.containsKey backing backings) then
                errors.Add(InvalidBacking backing)

            if not (Map.containsKey mark marks) then
                errors.Add(InvalidMark mark)

            match Map.tryFind backing backings, Map.tryFind mark marks with
            | Some backingFact, Some markFact when
                not (
                    backingFact.Region = markFact.Region
                    || descendsFrom backingFact.Region markFact.Region
                )
                || (backingFact.Region = markFact.Region
                    && backingFact.Generation <> markFact.Generation)
                ->
                errors.Add(InvalidMark mark)
            | _ -> ())

        let invalidate point invalidatedBackings =
            orderedLoans
            |> List.iter (fun loan ->
                if live.ContainsKey loan && live[loan].Contains point then
                    let _, place = kinds[loan]

                    Map.tryFind place placeBackings
                    |> Option.defaultValue Set.empty
                    |> Set.intersect invalidatedBackings
                    |> Set.iter (fun backing -> errors.Add(InvalidatedLiveBacking(point, loan, backing))))

        input.Invalidations
        |> List.iter (fun invalidation ->
            if not (points.Contains invalidation.Point) then
                errors.Add(InvalidPoint invalidation.Point)

            let generationKnown =
                (backings
                 |> Map.values
                 |> Seq.exists (fun fact ->
                     fact.Region = invalidation.Region && fact.Generation = invalidation.Generation))
                || (marks
                    |> Map.values
                    |> Seq.exists (fun fact ->
                        fact.Region = invalidation.Region && fact.Generation = invalidation.Generation))

            if not generationKnown then
                errors.Add(InvalidGeneration(invalidation.Region, invalidation.Generation))

            let invalidated =
                backings
                |> Map.toSeq
                |> Seq.choose (fun (backing, fact) ->
                    if
                        (fact.Region = invalidation.Region && fact.Generation = invalidation.Generation)
                        || (fact.Region <> invalidation.Region
                            && descendsFrom fact.Region invalidation.Region)
                    then
                        Some backing
                    else
                        None)
                |> Set.ofSeq

            invalidate invalidation.Point invalidated)

        input.Rewinds
        |> List.iter (fun rewind ->
            if not (points.Contains rewind.Point) then
                errors.Add(InvalidPoint rewind.Point)

            match Map.tryFind rewind.Mark marks with
            | None -> errors.Add(InvalidMark rewind.Mark)
            | Some mark ->
                let stale =
                    input.Invalidations
                    |> List.exists (fun invalidation ->
                        ((mark.Region = invalidation.Region && mark.Generation = invalidation.Generation)
                         || (mark.Region <> invalidation.Region
                             && descendsFrom mark.Region invalidation.Region))
                        && (reachable successors [ invalidation.Point ] (fun _ -> false)).Contains rewind.Point)

                if stale then
                    errors.Add(InvalidMark rewind.Mark)

                let seeds =
                    input.BackingsAfterMarks
                    |> List.choose (fun (backing, candidate) -> if candidate = rewind.Mark then Some backing else None)
                    |> Set.ofList

                let seedRegions =
                    seeds
                    |> Seq.choose (fun backing -> Map.tryFind backing backings |> Option.map _.Region)
                    |> Set.ofSeq

                let invalidated =
                    backings
                    |> Map.toSeq
                    |> Seq.choose (fun (backing, fact) ->
                        if
                            seeds.Contains backing
                            || (seedRegions
                                |> Set.exists (fun region -> fact.Region <> region && descendsFrom fact.Region region))
                        then
                            Some backing
                        else
                            None)
                    |> Set.ofSeq

                invalidate rewind.Point invalidated)

        let pairs (table: Dictionary<LoanId, Set<PointId>>) =
            table
            |> Seq.collect (fun pair -> pair.Value |> Seq.map (fun point -> pair.Key, point))
            |> Seq.sortBy (fun (loan, point) -> LoanId.value loan, PointId.value point)
            |> Seq.toList

        let nearestUse loan start =
            let targets = Map.tryFind loan usesByLoan |> Option.defaultValue Set.empty
            let kills = Map.tryFind loan killsByLoan |> Option.defaultValue Set.empty
            let reached = HashSet<PointId>()
            let pending = Queue<PointId>()
            pending.Enqueue start
            let mutable found = None

            while pending.Count > 0 && found.IsNone do
                let point = pending.Dequeue()

                if points.Contains point && reached.Add point && not (kills.Contains point) then
                    if targets.Contains point then
                        found <- Some point
                    else
                        match successors.TryGetValue point with
                        | true, next -> next |> Seq.sortBy PointId.value |> Seq.iter pending.Enqueue
                        | _ -> ()

            found

        let finalErrors = errors |> Seq.distinct |> Seq.sortBy string |> Seq.toList

        let conflictWitnesses =
            finalErrors
            |> List.collect (fun error ->
                match error with
                | ConflictingLoans(point, left, right) ->
                    [ error, left, nearestUse left point; error, right, nearestUse right point ]
                | ConflictingAccess(point, loan, _)
                | InvalidatedLiveBacking(point, loan, _) -> [ error, loan, nearestUse loan point ]
                | _ -> [])

        { LiveLoans = pairs live
          ReservedChanges = pairs reserved
          ActiveChanges = pairs active
          ConflictWitnesses = conflictWitnesses
          Errors = finalErrors }
