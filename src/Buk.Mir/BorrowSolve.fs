// What this file is:
// BorrowSolve owns the relation solve of the boundary loans and the shared-claim facts it consumes.
// What it does:
// Runs the Relations solver on the assembled loans, uses, kills, accesses and demands, maps its failures to rule violations, and collects the Shared claims of a function.
// Why and how:
// The solver engine lives in Relations; this module adapts the borrow facts to it (D3 module 11). In the coarse split it compiles before BorrowAccesses because solveAccesses, moved whole, still calls the solve.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

module internal BorrowSolve =
    open MirFacts
    open BorrowModel
    open BorrowPlaces

    // Run the one relation solver and translate its ordered errors/witnesses into MIR
    // diagnostics. Loan/carrier order remains the collection order; no second solve or
    // witness search is introduced by this boundary.
    let internal solveBoundaryLoans
        (function': MirFunction)
        (pointIds: Dictionary<BlockId * int, PointId>)
        (issues: ResizeArray<LoanIssue * ResizeArray<Place>>)
        (unprovenIndexSources: ResizeArray<Place>)
        (input: RelationInput)
        =
        let mutable problem = None
        let conflicts = ResizeArray<BorrowConflict>()
        let suspensionConflicts = ResizeArray<SuspensionConflict>()
        let solution = Relations.solve input

        if not solution.Errors.IsEmpty then
            let missingIndexProof =
                unprovenIndexSources |> Seq.countBy id |> Seq.exists (snd >> (<) 1)

            problem <-
                Some(
                    if
                        solution.Errors
                        |> List.exists (function
                            | NoSuspendAcrossSuspension _
                            | MissingRetainedSuspensionBacking _ -> true
                            | _ -> false)
                    then
                        let demand =
                            solution.Errors
                            |> List.pick (function
                                | NoSuspendAcrossSuspension(_, place)
                                | MissingRetainedSuspensionBacking(_, place) -> Some place
                                | _ -> None)

                        $"MIR052 local #{LocalId.value demand.Root} cannot cross suspension without an await-valid backing"
                    elif
                        solution.Errors
                        |> List.exists (function
                            | UnsatisfiedCrossingDemand _
                            | ContradictoryCrossingEvidence _
                            | InvalidCrossingPoint _ -> true
                            | _ -> false)
                    then
                        "MIR080 crossing requirement is not proven"
                    elif missingIndexProof then
                        "MIR061 cannot prove dynamic fixed-array indices are disjoint; missing: distinct bounded indices"
                    else
                        "MIR061 conflicting imported boundary relation"
                )

            let location point =
                pointIds |> Seq.find (fun pair -> pair.Value = point) |> (fun pair -> pair.Key)

            for error in solution.Errors do
                let conflict =
                    match error with
                    | NoSuspendAcrossSuspension(point, place) -> Some(point, place, NoSuspendRequirement)
                    | MissingRetainedSuspensionBacking(point, place) ->
                        Some(point, place, RetainedSharedBackingRequirement)
                    | UnsatisfiedSuspensionContext(point, place, fact) -> Some(point, place, ContextRequirement fact)
                    | _ -> None

                conflict
                |> Option.iter (fun (point, place, requirement) ->
                    suspensionConflicts.Add
                        { FunctionId = function'.FunctionId
                          Place = place
                          Location = location point
                          Requirement = requirement })

            let addConflict error point loan lastUse =
                issues
                |> Seq.tryFind (fun (issue, _) -> issue.Loan = loan)
                |> Option.iter (fun (issue, carriers) ->
                    let item = carriers |> Seq.tryHead |> Option.defaultValue issue.Place

                    let backings =
                        issues
                        |> Seq.choose (fun (candidate, candidateCarriers) ->
                            if
                                candidate.Kind = BackingLoan
                                && candidate.Point = issue.Point
                                && candidateCarriers.Contains item
                            then
                                let place = candidate.Place

                                Some(
                                    place,
                                    (function'.Parameters
                                     |> List.tryFindIndex (fun parameter -> parameter.LocalId = place.Root))
                                )
                            else
                                None)
                        |> Seq.distinct
                        |> Seq.toList

                    conflicts.Add
                        { FunctionId = function'.FunctionId
                          Error = error
                          Source = issue.Place
                          SourceParameterIndex =
                            function'.Parameters
                            |> List.tryFindIndex (fun parameter -> parameter.LocalId = issue.Place.Root)
                          Backings = backings
                          Item = item
                          LoanKind = issue.Kind
                          IssuedAt = issue.Point
                          IssuedLocation = location issue.Point
                          WitnessUse = lastUse
                          WitnessUseLocation = lastUse |> Option.map location
                          ConflictAt = point
                          ConflictLocation = location point })

            for error, loan, lastUse in solution.ConflictWitnesses do
                match error with
                | ConflictingLoans(point, left, right) ->
                    if loan = left || loan = right then
                        addConflict error point loan lastUse
                | ConflictingAccess(point, candidate, _)
                | InvalidatedLiveBacking(point, candidate, _) when candidate = loan ->
                    addConflict error point loan lastUse
                | _ -> ()

        // A conflicting loan, access or invalidated backing and an unproven crossing are
        // the program's errors even when the solver pairs no witness with them; they are
        // reported at their point. Structural relation errors remain invariants.
        let rules =
            solution.Errors
            |> List.choose (function
                | UnsatisfiedCrossingDemand(point, _, _) -> Some(UnprovenCrossingRequirement, point)
                | ConflictingLoans(point, _, _)
                | ConflictingAccess(point, _, _)
                | InvalidatedLiveBacking(point, _, _) when conflicts.Count = 0 -> Some(UnwitnessedBorrowConflict, point)
                | _ -> None)
            |> List.distinct
            |> List.map (fun (rule, point) ->
                { Rule = rule
                  FunctionId = function'.FunctionId
                  Location = pointIds |> Seq.tryFind (fun pair -> pair.Value = point) |> Option.map _.Key
                  SourceLocal = None })

        problem,
        { Borrows = conflicts |> Seq.toList
          Suspensions = suspensionConflicts |> Seq.toList
          Rules = rules }

    let internal collectSharedClaims
        (origins: BorrowOriginFacts)
        (function': MirFunction)
        (pointIds: Dictionary<BlockId * int, PointId>)
        (sharedStrongClaims: ResizeArray<SharedStrongClaim>)
        entries
        =
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let blocks = origins.Blocks
        let point block index = pointIds[(block, index)]
        let place = place typeDefinitions
        let values = values
        let backingClaimByLocal = Dictionary<LocalId, SharedClaimId * BackingId * PointId>()
        let mutable nextSharedClaim = 0
        let mutable nextSharedBacking = 0

        let addSharedClaim local backing createdAt =
            let claim = SharedClaimId.create nextSharedClaim
            nextSharedClaim <- nextSharedClaim + 1
            backingClaimByLocal[local] <- claim, backing, createdAt

        let newSharedBacking () =
            let backing = BackingId.create nextSharedBacking
            nextSharedBacking <- nextSharedBacking + 1
            backing

        let isStableBackingType typeId =
            Map.tryFind typeId typeDefinitions
            |> Option.exists (fun definition ->
                match definition.Kind with
                | MirShared _
                | MirBox _
                | MirList _
                | MirOwnedArray _ -> true
                | _ -> false)

        let entryPoint = point function'.Blocks.Head.Id 0

        for parameter in function'.Parameters do
            if isStableBackingType parameter.Type then
                addSharedClaim parameter.LocalId (newSharedBacking ()) entryPoint

        let retainedSource (value: MirValue) =
            match value.Kind with
            | MirUnary(MirSharedRetain, operand) -> place [] operand
            | MirInvokeSuccess predecessor ->
                Map.tryFind predecessor blocks
                |> Option.bind (fun block ->
                    match block.Terminator with
                    | Some(MirCheckedRefCount(MirSharedRetain, operand, _, _, _)) -> place [] operand
                    | _ -> None)
            | _ -> None

        for _, afterPoint, instruction, _ in entries do
            match instruction, afterPoint with
            | Some(MirSnapshotLocal(local, value)), Some createdAt
            | Some(MirStoreLocal(local, value)), Some createdAt when isStableBackingType value.Type ->
                match retainedSource value with
                | Some source when backingClaimByLocal.ContainsKey source.Root ->
                    let _, backing, _ = backingClaimByLocal[source.Root]
                    addSharedClaim local backing createdAt
                | _ -> addSharedClaim local (newSharedBacking ()) createdAt
            | _ -> ()

        let sharedReleasePoints = Dictionary<LocalId, PointId>()

        for pointId, _, _, roots in entries do
            for value in roots |> List.collect values do
                match value.Kind with
                | MirUnary(MirSharedRelease, operand) ->
                    place [] operand
                    |> Option.iter (fun released -> sharedReleasePoints[released.Root] <- pointId)
                | _ -> ()

        for KeyValue(local, (claim, backing, createdAt)) in backingClaimByLocal do
            sharedStrongClaims.Add
                { Claim = claim
                  Backing = backing
                  Place = { Root = local; Projections = [] }
                  CreatedAt = createdAt
                  DischargedAt =
                    match sharedReleasePoints.TryGetValue local with
                    | true, point -> Some point
                    | _ -> None }

        backingClaimByLocal
