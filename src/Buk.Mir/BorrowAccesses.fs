// What this file is:
// BorrowAccesses owns access generation for the borrow solve.
// What it does:
// Generates the accesses of every MIR form, applies callee access summaries, kills loans at overwrites, declarations and scope ends, adds structured-child reservations and suspension and crossing demands, then hands them to the solve.
// Why and how:
// The solver can only see what this module generates (D3 module 10). solveAccesses moves whole in the coarse split; story 2 splits it into one function per access family and moves the solve input to BorrowSolve (BA3 reviewed exception until then).
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

module internal BorrowAccesses =
    open MirFacts
    open BorrowModel
    open BorrowPlaces
    open BorrowCalls
    open BorrowAffine
    open BorrowRecovery
    open BorrowIssue
    open BorrowSolve

    // Access construction consumes completed loan/export facts once, then freezes one
    // RelationInput. The original conditional solve and witness ordering are retained.
    let internal solveAccesses
        (origins: BorrowOriginFacts)
        (recovery: BorrowRecoveryFacts)
        (state: BorrowCollectedLoans)
        (accessFacts: BorrowAccessFacts)
        entries
        =
        let function' = recovery.Function
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let blocks = origins.Blocks
        let localTypes = state.LocalTypes
        let pointIds = recovery.PointIds
        let point block index = pointIds[(block, index)]
        let place = place typeDefinitions
        let boundaryPlace = boundaryPlace origins
        let directCall = directCall origins.Boundary
        let terminatorCall = terminatorCall origins.Boundary
        let valuePlaces = valuePlaces typeDefinitions
        let affineValue = affineValueFor blocks origins.Affine
        let affineFacts = accessFacts.AffineFacts
        let edges = accessFacts.Edges
        let crossingFacts = queryCrossingFacts accessFacts.Crossing
        let recoveryProblem = recovery.Problem
        let issues = state.Issues
        let carrierGuardIds = state.CarrierGuardIds
        let disjointLoans = state.DisjointLoans
        let sharedLoanBackings = state.SharedLoanBackings
        let sharedStrongClaims = state.SharedStrongClaims
        let loanKills = state.LoanKills
        let unprovenIndexSources = state.UnprovenIndexSources
        let structuredReservations = state.StructuredReservations
        let structuredSharedLoans = state.StructuredSharedLoans
        let typeAtPlace = typeAtPlace typeDefinitions origins.Boundary.FixedArrays

        let isArrayPlace (source: Place) =
            Map.tryFind source.Root state.LocalTypes
            |> Option.bind (fun typeId -> typeAtPlace typeId source.Projections)
            |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
            |> Option.exists (fun definition ->
                match definition.Kind with
                | MirOwnedArray _ -> true
                | _ -> false)

        let stableOwnerPaths =
            stableOwnerPaths typeDefinitions accessFacts.StableOwnerTypes recoveryProblem accessFacts.OwnerPaths

        let stableOwnerSources = stableOwnerSources recovery accessFacts.RepeatedAllocations

        let carriesLifetime kind =
            kind = SharedLoan || kind = ExclusiveLoan || kind = BackingLoan

        // Only an immutable checked-index address with one immediate place
        // consumer receives two-phase authority. Retained/general MutViews keep
        // their ordinary exclusive loan. The CFG boundary ends reservations on
        // every failed-argument edge before cleanup, without activating them.
        let successorsByPoint =
            edges |> List.groupBy fst |> Map.ofList |> Map.map (fun _ -> List.map snd)

        let predecessorsByPoint =
            edges |> List.groupBy snd |> Map.ofList |> Map.map (fun _ -> List.map fst)

        let terminatorsByPoint =
            function'.Blocks
            |> List.map (fun block -> point block.Id block.Instructions.Length, block.Terminator)
            |> Map.ofList

        // One work budget bounds the point walks of the reservation, loan-use and
        // loop-declaration passes below; `pass` names the one that exhausts it.
        let mutable reservationWork = 0

        let reachableIn pass adjacency stop start =
            let seen = HashSet<PointId>()
            let pending = Stack<PointId>()
            pending.Push start

            while pending.Count > 0 && recoveryProblem.Problem.IsNone do
                let current = pending.Pop()

                if seen.Add current then
                    reservationWork <- reservationWork + 1

                    if reservationWork > QueryLimits.defaults.MaxMirWork then
                        RecoveryProblem.set recoveryProblem
                        <| Some $"MIR061 {pass} exceeds the bounded work limit"
                    elif not (stop current) then
                        Map.tryFind current adjacency
                        |> Option.defaultValue []
                        |> List.iter pending.Push

            seen |> Set.ofSeq

        let rec unwrapped (value: MirValue) =
            match value.Kind with
            | MirTransfer(_, _, nested) -> unwrapped nested
            | _ -> value

        let indexedConsumers = ResizeArray<LoanIssue * LocalId * PointId>()

        for issue, carriers in issues do
            if
                recoveryProblem.Problem.IsNone
                && issue.Kind = ExclusiveLoan
                && carriers.Count = 1
                && carriers[0].Projections.IsEmpty
            then
                let carrier = carriers[0].Root

                let indexed =
                    Map.tryFind carrier origins.Initializers
                    |> Option.map unwrapped
                    |> Option.bind (checkedPredecessorValue blocks)
                    |> Option.exists (fun value ->
                        match value.Kind with
                        | MirBinary(_, MirFixedArrayIndex, _) ->
                            Map.tryFind value.Type typeDefinitions
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | MirMutView _ -> true
                                | _ -> false)
                        | _ -> false)

                if indexed && not (recovery.MutableLocals.Contains carrier) then
                    let contains (value: MirValue) =
                        let nested = values value
                        reservationWork <- reservationWork + nested.Length

                        if reservationWork > QueryLimits.defaults.MaxMirWork then
                            RecoveryProblem.set recoveryProblem
                            <| Some "MIR061 indexed reservation recovery exceeds the bounded work limit"

                        nested |> List.exists (fun value -> value.Kind = MirLoadLocal carrier)

                    let rec changeConsumer (value: MirValue) =
                        if not (contains value) then
                            true
                        else
                            match value.Kind with
                            | MirPass(_, Change, false, None, passed) ->
                                place [] passed |> Option.exists (fun source -> source.Root = carrier)
                            | MirCall _
                            | MirCallableCall _
                            | MirInterfaceCall _ -> MirValue.children value |> List.forall changeConsumer
                            | _ -> false

                    let uses =
                        entries
                        |> List.choose (fun (at, _, instruction, roots) ->
                            let stored =
                                match instruction with
                                | Some(MirStoreField(local, _, _)) -> local = carrier
                                | _ -> false

                            if stored || List.exists contains roots then
                                let allowed =
                                    if stored then
                                        roots |> List.forall (contains >> not)
                                    else
                                        match Map.tryFind at terminatorsByPoint |> Option.flatten with
                                        | Some(MirCheckedBinary(left, MirFixedArrayIndex, right, _, _, _)) ->
                                            (place [] left |> Option.exists (fun source -> source.Root = carrier))
                                            && not (contains right)
                                        | _ -> roots |> List.forall changeConsumer

                                Some(at, allowed)
                            else
                                None)

                    match uses with
                    | [ consumer, true ] -> indexedConsumers.Add(issue, carrier, consumer)
                    | _ -> ()

        // A nested checked address refines the selected place. Keep every parent
        // reservation through the final store/call, including the child's RHS.
        // A retained or multiply consumed child cannot authenticate this chain.
        let consumersByCarrier =
            indexedConsumers
            |> Seq.map (fun (_, carrier, consumer) -> carrier, consumer)
            |> Map.ofSeq

        let childCarriersByPoint =
            origins.Initializers
            |> Map.toList
            |> List.choose (fun (local, value) ->
                match (unwrapped value).Kind with
                | MirInvokeSuccess predecessor ->
                    Map.tryFind predecessor blocks
                    |> Option.map (fun block -> point predecessor block.Instructions.Length, local)
                | _ -> None)
            |> List.groupBy fst
            |> Map.ofList
            |> Map.map (fun _ -> List.map snd)

        let finalConsumer initial =
            let visited = HashSet<PointId>()
            let mutable current = Some initial
            let mutable result = None

            while current.IsSome && recoveryProblem.Problem.IsNone do
                let at = current.Value
                current <- None
                reservationWork <- reservationWork + 1

                if reservationWork > QueryLimits.defaults.MaxMirWork then
                    RecoveryProblem.set recoveryProblem
                    <| Some "MIR061 indexed reservation recovery exceeds the bounded work limit"
                elif visited.Add at then
                    match Map.tryFind at terminatorsByPoint |> Option.flatten with
                    | Some(MirCheckedBinary(_, MirFixedArrayIndex, _, _, _, _)) ->
                        match Map.tryFind at childCarriersByPoint |> Option.defaultValue [] with
                        | [ child ] -> current <- Map.tryFind child consumersByCarrier
                        | _ -> ()
                    | _ -> result <- Some at

            result

        for issue, _, immediate in indexedConsumers do
            match finalConsumer immediate with
            | Some consumer ->
                let reachable = reachableIn "indexed reservation recovery"
                let backwards = reachable predecessorsByPoint (fun _ -> false) consumer
                let forwards = reachable successorsByPoint ((=) consumer) issue.Point
                let region = Set.intersect backwards forwards

                if region.Contains issue.Point && region.Contains consumer then
                    structuredReservations.Add
                        { Loan = issue.Loan
                          Place = issue.Place
                          ReservedAt = issue.Point
                          ActivatedAt = Some consumer
                          CompletedAt = None }

                    for source, target in edges do
                        if region.Contains source && (source = consumer || not (region.Contains target)) then
                            loanKills.Add(issue.Loan, target)
            | None -> ()

        let useCarriers (issue: LoanIssue) carriers =
            let visited = HashSet<LoanId>()
            let pending = Stack<_>()
            let result = ResizeArray<Place>()
            pending.Push(issue, carriers)

            while pending.Count > 0 do
                let parent, carriers = pending.Pop()

                if visited.Add parent.Loan then
                    result.AddRange carriers

                    if carriesLifetime parent.Kind && not (carrierGuardIds.Contains parent.Loan) then
                        for child, childCarriers in issues do
                            if
                                carriesLifetime child.Kind
                                && not (carrierGuardIds.Contains child.Loan)
                                && preserves parent.Kind child.Kind
                                && (carriers
                                    |> Seq.exists (fun carrier -> Relations.placeOverlaps carrier child.Place))
                            then
                                pending.Push(child, childCarriers)

            result |> Seq.distinct |> Seq.toList

        // Overwriting a whole carrier ends the loans that it alone holds for its
        // old value. Store recovery issued again, for the copy's own carrier,
        // every loan that a copy of that value still needs; a loan that also
        // reaches another carrier (a derived view) is kept. Uses of the carrier
        // after such a store belong to its new value.
        let wholeStores =
            entries
            |> List.choose (fun (pointId, _, instruction, _) ->
                match instruction with
                | Some(MirStoreLocal(local, _))
                | Some(MirSnapshotLocal(local, _)) -> Some(local, pointId)
                | _ -> None)
            |> List.groupBy fst
            |> Map.ofList
            |> Map.map (fun _ -> List.map snd >> Set.ofList)

        // A partition's guard of its span (SourceGuards) protects access through
        // the span's current value only: a whole store of the span or the end of
        // its scope ends it, while the halves keep the span's own loans.
        let scopeEnds =
            entries
            |> List.choose (fun (pointId, _, instruction, _) ->
                match instruction with
                | Some(MirStorageDead local) -> Some(local, pointId)
                | _ -> None)
            |> List.groupBy fst
            |> Map.ofList
            |> Map.map (fun _ -> List.map snd >> Set.ofList)

        let storeKills =
            issues
            |> Seq.choose (fun (issue, carriers) ->
                if carrierGuardIds.Contains issue.Loan then
                    None
                elif state.SourceGuards.Contains issue.Loan then
                    let root = issue.Place.Root

                    Some(
                        issue.Loan,
                        Set.union
                            (Map.tryFind root wholeStores |> Option.defaultValue Set.empty)
                            (Map.tryFind root scopeEnds |> Option.defaultValue Set.empty)
                    )
                else
                    match useCarriers issue carriers |> List.map _.Root |> List.distinct with
                    | [ root ] -> Map.tryFind root wholeStores |> Option.map (fun stores -> issue.Loan, stores)
                    | _ -> None)
            |> Map.ofSeq

        for loan, stores in Map.toSeq storeKills do
            for store in stores do
                loanKills.Add(loan, store)

        let loanUses =
            let reachable = reachableIn "loan use recovery"

            [ for issue, carriers in issues do
                  let carriers = useCarriers issue carriers
                  // A derived loan may reuse a mutable local that held an older
                  // value. Only uses reachable after this issue belong to the
                  // new authority; earlier reads are uses of that older value.
                  let reachableUses =
                      let kills = Map.tryFind issue.Loan storeKills |> Option.defaultValue Set.empty
                      reachable successorsByPoint kills.Contains issue.Point
                  // Reassigned carriers have uses of older values before this issue.
                  // Such uses do not belong to the new captured-place guard.
                  let guardReachable =
                      if carrierGuardIds.Contains issue.Loan then
                          Some(reachable successorsByPoint (fun _ -> false) issue.Point)
                      else
                          None

                  for pointId, _, instruction, roots in entries do
                      let used =
                          (roots |> List.collect valuePlaces)
                          @ (match instruction with
                             | Some(MirStoreField(local, _, _)) -> [ { Root = local; Projections = [] } ]
                             | _ -> [])

                      if
                          reachableUses.Contains pointId
                          && (guardReachable |> Option.forall (Set.contains pointId))
                          && (carriers
                              |> Seq.exists (fun carrier -> used |> List.exists (Relations.placeOverlaps carrier)))
                      then
                          yield issue.Loan, pointId ]

        // A local declared anew on every trip through a loop no longer carries
        // the preceding trip's view. A redeclaration on a cycle through the issue
        // cuts the old loan only when every carrier root is redeclared on that
        // cycle before it; an outer carrier, or one redeclared only after it,
        // keeps the loan live (DECLARATION-KILL-001).
        let declarations =
            entries
            |> List.choose (fun (pointId, _, instruction, _) ->
                match instruction with
                | Some(MirDeclareLocal(local, _, _)) -> Some(local, pointId)
                | _ -> None)

        let declarationPoints =
            declarations
            |> List.groupBy fst
            |> Map.ofList
            |> Map.map (fun _ -> List.map snd >> Set.ofList)

        let entryPoint = point function'.Blocks.Head.Id 0
        let withoutDeclaration = Dictionary<PointId, Set<PointId>>()
        let beforeRedeclaration = Dictionary<PointId * LocalId, Set<PointId>>()
        let reachable = reachableIn "loop declaration kill recovery"

        let reachableWithout declaration =
            match withoutDeclaration.TryGetValue declaration with
            | true, points -> points
            | _ ->
                let points = reachable successorsByPoint ((=) declaration) entryPoint
                withoutDeclaration.Add(declaration, points)
                points

        // The points an issue reaches before the root is declared again.
        let reachableBeforeRedeclaration issuePoint root =
            match beforeRedeclaration.TryGetValue((issuePoint, root)) with
            | true, points -> points
            | _ ->
                let redeclared = Map.tryFind root declarationPoints |> Option.defaultValue Set.empty

                let points = reachable successorsByPoint redeclared.Contains issuePoint
                beforeRedeclaration.Add((issuePoint, root), points)
                points

        for issue, carriers in issues do
            let forward = reachable successorsByPoint (fun _ -> false) issue.Point
            let backward = reachable predecessorsByPoint (fun _ -> false) issue.Point
            let roots = useCarriers issue carriers |> List.map _.Root |> List.distinct

            declarations
            |> List.filter (fun (local, declaration) ->
                List.contains local roots
                && forward.Contains declaration
                && backward.Contains declaration
                && not ((reachableWithout declaration).Contains issue.Point)
                && roots
                   |> List.forall (fun root ->
                       root = local
                       || not ((reachableBeforeRedeclaration issue.Point root).Contains declaration)))
            |> List.map snd
            |> List.distinct
            |> List.iter (fun declaration -> loanKills.Add(issue.Loan, declaration))

        for pointId, afterPoint, _, roots in entries do
            // The child's reservation of one place: exclusive (a Change) or shared.
            let reserve exclusive source =
                let loan = LoanId.create state.NextLoan
                state.NextLoan <- state.NextLoan + 1

                if exclusive then
                    structuredReservations.Add
                        { Loan = loan
                          Place = source
                          ReservedAt = pointId
                          ActivatedAt = afterPoint |> Option.orElse (Some pointId)
                          CompletedAt = None }
                else
                    structuredSharedLoans.Add loan |> ignore

                    issues.Add(
                        { Loan = loan
                          Origin = OriginId.create (LoanId.value loan)
                          Place = source
                          Kind = SharedLoan
                          Point = pointId },
                        ResizeArray [ source ]
                    )

                loan

            let carrying (captured: Place) =
                issues
                |> Seq.filter (fun (_, carriers) ->
                    carriers
                    |> Seq.exists (fun carrier -> carries carrier captured || carries captured carrier))
                |> Seq.map fst
                |> Seq.toList

            for value in roots |> List.collect values do
                match value.Kind with
                | MirBinary(_, MirStructuredChildStart _, { Kind = MirClosedThunk(_, captures, _, _, _) }) ->
                    for _, capture in captures do
                        match capture.Kind with
                        | MirPass(_, (Look | Change as mode), _, _, passed) ->
                            let mode = captureAuthority typeDefinitions mode passed

                            place [] passed
                            |> Option.iter (fun captured ->
                                carrying captured
                                |> List.tryFind (fun issue -> mode <> Change || issue.Kind = ExclusiveLoan)
                                |> Option.map _.Place
                                |> Option.defaultValue captured
                                |> reserve (mode = Change)
                                |> ignore)
                        // A Take capture transfers the taken value into the child (BA1):
                        // the child holds every dependency the value carries, so each
                        // lending loan it carries is reserved for the child, exclusively
                        // when it is exclusive, as one authority with that loan. Another
                        // dependency (backing, an event) rides with a lending loan of the
                        // same place, or else is held shared. A value that carries no
                        // loan borrows nothing.
                        | MirPass(_, Take, _, _, passed) ->
                            place [] passed
                            |> Option.iter (fun captured ->
                                let carried = carrying captured

                                let lent (issue: LoanIssue) =
                                    issue.Kind = ExclusiveLoan || issue.Kind = SharedLoan

                                for issue in carried do
                                    if lent issue then
                                        let loan = reserve (issue.Kind = ExclusiveLoan) issue.Place
                                        state.SameAuthorityLoans.Add(issue.Loan, loan)
                                    elif
                                        not (
                                            carried
                                            |> List.exists (fun other ->
                                                lent other && Relations.placeOverlaps other.Place issue.Place)
                                        )
                                    then
                                        reserve false issue.Place |> ignore)
                        | _ -> ()
                | _ -> ()

        // A scoped local's storage ends at each MirStorageDead, where every live
        // loan of it conflicts. The store that initializes its next declaration
        // (a loop's next trip) begins new storage, so it is not a second write
        // of the old one.
        let scopedInitializers =
            let scoped =
                function'.Blocks
                |> Seq.collect _.Instructions
                |> Seq.choose (function
                    | MirStorageDead local -> Some local
                    | _ -> None)
                |> Set.ofSeq

            function'.Blocks
            |> Seq.collect (fun block ->
                block.Instructions
                |> List.pairwise
                |> List.indexed
                |> List.choose (fun (index, pair) ->
                    match pair with
                    | MirDeclareLocal(declared, _, _), MirStoreLocal(stored, _) when
                        declared = stored && scoped.Contains stored
                        ->
                        Some(point block.Id (index + 1))
                    | _ -> None))
            |> HashSet

        let accesses = ResizeArray<Access>()
        let crossingDemands = ResizeArray<CrossingDemand>()
        let suspensionDemands = ResizeArray<SuspensionDemand>()

        let retainedBackingType typeId =
            Map.tryFind typeId typeDefinitions
            |> Option.exists (fun definition -> MirFacts.isViewDescriptor definition.Kind)

        let elementIndex (value: MirValue) =
            checkedPredecessorValue blocks value |> Option.defaultValue value

        // The place a call argument names. Beyond `place`, it names an element of a
        // fixed array (an unchecked index, or the success value of a checked one), so
        // `change a[0].Y` reaches a: a constant index is that element, an affine one
        // its affine element, and any other index every element.
        let rec argumentPlace projections (value: MirValue) =
            placeWith elementPlace typeDefinitions projections value

        and elementPlace projections (value: MirValue) =
            match (elementIndex value).Kind with
            | MirBinary(operand, (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex), index) ->
                let projection =
                    match affineValue Set.empty index with
                    | Some(AffineConstant index) when index <= uint64 System.Int32.MaxValue ->
                        IndexProjection(int index)
                    | Some index -> AffineIndexProjection index
                    | None -> RangeProjection(0UL, System.UInt64.MaxValue)

                argumentPlace (projection :: projections) operand
            | _ -> None

        // Whether a passed value names the caller's place: a local, a field path or an
        // element of a fixed array, not a view constructed from a place.
        let rec namesArgumentPlace (value: MirValue) =
            match value.Kind, (elementIndex value).Kind with
            | (MirLoadLocal _ | MirField _), _
            | _, MirBinary(_, (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex), _) -> true
            | MirUnary(MirViewRead, nested), _ -> namesArgumentPlace nested
            | _ -> false

        // A callee's summary access reaches the caller through the argument's own place.
        // A path into a view-struct argument is not resolved to the backing its
        // initializer borrows: the argument's loans already cover that backing, and
        // an access resolved there would conflict with the very loan the call uses.
        // An argument with no place (a computed value) keeps the relation boundary.
        let argumentAccessPlace (signature: BoundarySignature) (arguments: MirValue list) (target: BoundaryPlace) =
            let passed =
                BoundarySignature.item signature.HasReceiver target arguments
                |> Option.map (fun argument ->
                    match argument.Kind with
                    | MirPass(_, _, _, _, nested) -> nested
                    | _ -> argument)

            match passed with
            | Some passed when namesArgumentPlace passed ->
                argumentPlace [] passed
                |> Option.bind (fun argumentPlace ->
                    appendProjections typeDefinitions passed.Type target.Path argumentPlace.Projections
                    |> Option.map (fun projections ->
                        { argumentPlace with
                            Projections = projections }))
                |> Option.orElseWith (fun () -> boundaryPlace signature arguments target)
            | _ -> boundaryPlace signature arguments target

        // A write through a write token lent by Look (to a callee or a closure) needs a
        // directly held token (OD2b). A place under a Look parameter that is not itself a
        // token is a shared downgrade, which cannot regain write authority: the binder
        // rejects it in concrete code, and a generic instance, whose forwarded value
        // substitution made a token, is rejected here.
        let sharedParameters =
            function'.Parameters
            |> List.filter (fun parameter ->
                parameter.Mode = Look
                && not (MirParameterPassing.writeToken typeDefinitions parameter.Type))
            |> List.map _.LocalId
            |> Set.ofList

        // A local that holds a value read from under a shared root (`let t = b.V`)
        // is an alias of the downgraded token, which OD2b's "aliases" covers: any one
        // store of such a value makes the local shared. Flow-insensitive, so a local
        // later reassigned an owned token stays shared (fail-closed).
        let sharedRoots =
            let stores =
                function'.Blocks
                |> List.collect _.Instructions
                |> List.choose (function
                    | MirStoreLocal(local, value)
                    | MirSnapshotLocal(local, value) -> Some(local, value)
                    | _ -> None)

            let rec close roots =
                let grown =
                    stores
                    |> List.fold
                        (fun roots (local, value) ->
                            match argumentPlace [] value with
                            | Some source when Set.contains source.Root roots -> Set.add local roots
                            | _ -> roots)
                        roots

                if grown = roots then roots else close grown

            close sharedParameters

        let addLentTokenWrite pointId (source: Place) =
            if sharedRoots.Contains source.Root then
                RecoveryProblem.setRule
                    recoveryProblem
                    { Rule = SharedTokenWrite
                      FunctionId = function'.FunctionId
                      Location =
                        recovery.PointIds
                        |> Seq.tryPick (fun (KeyValue(location, candidate)) ->
                            if candidate = pointId then Some location else None)
                      SourceLocal = Some source.Root }
                    "MIR067 a write token reached through a Look parameter lends no write authority"

            accesses.Add
                { Point = pointId
                  Place = source
                  Kind = WriteAccess }

        let addArgumentAccesses pointId call (arguments: MirValue list) =
            let stableReceiver =
                call
                |> Option.exists (fun ((signature: BoundarySignature), _, relations, _, _) ->
                    if not signature.HasReceiver then
                        false
                    else
                        let relations = RelationDescriptor.relations relations

                        (relations
                         |> List.exists (function
                             | SharedBorrow({ Root = ResultRoot }, sources) ->
                                 sources
                                 |> List.exists (fun source -> source.Root = ReceiverRoot && not source.Path.IsEmpty)
                             | _ -> false))
                        && (relations
                            |> List.exists (function
                                | BackedBy({ Root = ResultRoot }, sources) ->
                                    sources
                                    |> List.exists (fun source ->
                                        source.Root = ReceiverRoot && not source.Path.IsEmpty)
                                | _ -> false))
                        && (relations
                            |> List.exists (function
                                | InvalidatedBy({ Root = ResultRoot }, NextChange { Root = ReceiverRoot }) -> true
                                | _ -> false)
                            |> not))

            match
                call
                |> Option.bind (fun ((signature: BoundarySignature), _, _, summary, _) ->
                    summary |> Option.map (fun value -> signature, value))
            with
            | Some(signature, summary) ->
                for access in AccessSummary.accesses summary do
                    match argumentAccessPlace signature arguments access.Target with
                    | Some place ->
                        let kind =
                            match access.AccessKind with
                            | AccessLook
                            | AccessRetain -> ReadAccess
                            | AccessChange -> WriteAccess
                            | AccessTake -> MoveAccess
                            | AccessInvalidate -> InvalidateAccess

                        // A Change of a write token the callee holds by Look is a write
                        // through the lent token.
                        let lentToken =
                            match
                                BoundarySignature.item signature.HasReceiver { access.Target with Path = [] } arguments
                            with
                            | Some { Kind = MirPass(_, Look, _, _, passed) } ->
                                MirParameterPassing.writeToken typeDefinitions passed.Type
                            | _ -> false

                        if kind = WriteAccess && lentToken then
                            addLentTokenWrite pointId place
                        else
                            accesses.Add
                                { Point = pointId
                                  Place = place
                                  Kind = kind }
                    | None -> ()
            | None ->
                for argument in arguments do
                    match argument.Kind with
                    | MirPass(0, Change, _, _, _) when stableReceiver -> ()
                    | MirPass(_, Change, _, _, passed) ->
                        argumentPlace [] passed
                        |> Option.iter (fun place ->
                            accesses.Add
                                { Point = pointId
                                  Place = place
                                  Kind = WriteAccess })
                    // A directly held write token passed by Look lends exclusive authority
                    // over its referent (OD2b): without a summary, the callee may write it.
                    | MirPass(_, Look, _, _, passed) when MirParameterPassing.writeToken typeDefinitions passed.Type ->
                        argumentPlace [] passed |> Option.iter (addLentTokenWrite pointId)
                    | MirPass(_, Take, _, _, passed) ->
                        argumentPlace [] passed
                        |> Option.iter (fun place ->
                            accesses.Add
                                { Point = pointId
                                  Place = place
                                  Kind = MoveAccess })
                    | _ -> ()

        let addBoundaryEventAccesses pointId ((signature: BoundarySignature), _, relations, _, arguments) =
            RelationDescriptor.relations relations
            |> List.iter (function
                | InvalidatedBy(target, event) when target = eventPlace event ->
                    boundaryPlace signature arguments target
                    |> Option.iter (fun place ->
                        accesses.Add
                            { Point = pointId
                              Place = place
                              Kind = eventAccessKind event })
                | _ -> ())

        let addBoundaryCrossingDemands pointId ((signature: BoundarySignature), _, relations, _, arguments) =
            RelationDescriptor.relations relations
            |> List.iter (function
                | CrossingRequirement(target, fact) ->
                    boundaryPlace signature arguments target
                    |> Option.iter (fun place ->
                        crossingDemands.Add
                            { Point = pointId
                              Place = place
                              Fact = fact })
                | _ -> ())

        // A closure literal an argument evaluates for the call carries its capture
        // dependencies into the call (BA2), whatever the callee does with it: a Look
        // capture reads its place at the call, a Change capture writes it and a Take
        // capture moves it, so a loan of the place live across the call meets it.
        // The captures come from the one capture walk, which also follows a closure
        // through wrappers and callable-returning calls in the argument.
        let addClosureCaptureAccesses pointId (arguments: MirValue list) =
            for dependency in arguments |> List.collect (captureDependencies recovery origins) do
                match dependency with
                | CapturedPlace(source, mode) ->
                    accesses.Add
                        { Point = pointId
                          Place = source
                          Kind =
                            match mode with
                            | Look -> ReadAccess
                            | Change -> WriteAccess
                            | Take -> MoveAccess }
                // A copied callable place is read by the call like any argument place;
                // its closures' loans travel with the carrier that holds them.
                | CopiedCallablePlace _ -> ()

        // One call's accesses: its argument accesses (the applied summary, or the
        // parameter modes), the capture accesses of its closure-literal arguments and
        // its boundary events and crossing demands. `arguments` are the call's own; a
        // callable call passes its callable value first.
        let addCallAccesses pointId call arguments =
            addArgumentAccesses pointId call arguments
            addClosureCaptureAccesses pointId arguments

            call
            |> Option.iter (fun call ->
                addBoundaryEventAccesses pointId call
                addBoundaryCrossingDemands pointId call)

        let addThreadCaptureDemands pointId factForMode (captures: (FieldId * MirValue) list) =
            captures
            |> List.iter (fun (_, (capture: MirValue)) ->
                match capture.Kind with
                | MirPass(_, mode, _, _, passed) ->
                    factForMode mode
                    |> Option.iter (fun fact ->
                        place [] passed
                        |> Option.iter (fun place ->
                            crossingDemands.Add
                                { Point = pointId
                                  Place = place
                                  Fact = fact }))
                | _ -> ())

        let borrowCapable =
            MirParameterPassing.borrowCapable typeDefinitions origins.Boundary.FixedArrays

        // The arguments a call's evaluation reads. An argument the callee receives by
        // address (a Change place, or a Look place the passing rule lends by address)
        // is reached by the callee's summary through its own place (argumentAccessPlace),
        // so evaluating it reads nothing more (BR-54). Every other argument is read where
        // the caller evaluates it: a Look argument passed by value is copied at the call,
        // whatever the summary says. Without a summary every argument is read.
        let readArguments
            ((signature: BoundarySignature), _, relations, summary: AccessSummary option, arguments: MirValue list)
            =
            match summary with
            | None -> arguments
            | Some _ ->
                let modes =
                    arguments
                    |> List.map (fun argument ->
                        match argument.Kind with
                        | MirPass(_, mode, _, _, _) -> mode
                        | _ -> Look)

                let passing =
                    MirParameterPassing.ofSignature
                        borrowCapable
                        signature.HasReceiver
                        modes
                        (arguments |> List.map _.Type)
                        relations

                List.zip arguments passing
                |> List.filter (fun (argument, passing) ->
                    match argument.Kind with
                    | MirPass(_, (Change | Look), _, _, passed) when
                        passing = PassByAddress && namesArgumentPlace passed
                        ->
                        (argumentPlace [] passed).IsNone
                    | _ -> true)
                |> List.map fst

        // Metadata extraction does not read a container's borrowed elements. Reads
        // needed to obtain a descriptor (calls or view dereferences) still count.
        let rec readValuePlaces (value: MirValue) =
            match value.Kind with
            | MirTransfer(true, _, operand) when
                Map.tryFind operand.Type typeDefinitions
                |> Option.exists (fun definition ->
                    match definition.Kind with
                    | MirOwnedArray _ -> true
                    | _ -> false)
                ->
                descriptorReads operand
            | MirUnary((MirStringByteCount | MirSpanCount | MirMutableSpanCount | MirFixedArrayCount | MirListCount | MirListCapacity | MirListIsEmpty),
                       operand) -> descriptorReads operand
            | _ ->
                match place [] value, directCall value with
                | Some source, _ -> [ source ]
                | None, Some call -> readArguments call |> List.collect readValuePlaces
                | None, None -> MirValue.children value |> List.collect readValuePlaces

        and descriptorReads (value: MirValue) =
            match value.Kind with
            | MirLoadLocal _ -> []
            | MirPass(_, Look, _, _, nested)
            | MirOpaquePack(_, nested) -> descriptorReads nested
            | MirField(receiver, _)
            | MirCasePayload(receiver, _, _, _) ->
                match Map.tryFind receiver.Type typeDefinitions with
                | Some { Kind = MirView _ }
                | Some { Kind = MirMutView _ } -> readValuePlaces value
                | _ -> descriptorReads receiver
            | _ -> readValuePlaces value

        let plannedSuspensions =
            (if
                 function'.Blocks
                 |> List.exists (fun block ->
                     block.Instructions
                     |> List.exists (function
                         | MirSuspendPoint _ -> true
                         | _ -> false))
             then
                 None
             else
                 function'.Frame)
            |> Option.map _.AwaitPoints
            |> Option.defaultValue []
            |> List.map (fun planned ->
                point planned.BlockId planned.InstructionIndex, planned.LiveLocals @ planned.PendingLiveLocals)
            |> Map.ofList

        for pointId, _, instruction, roots in entries do
            let suspensionLocals =
                match instruction with
                | Some(MirSuspendPoint(_, _, liveLocals, pendingLiveLocals, _, _)) -> liveLocals @ pendingLiveLocals
                | _ -> Map.tryFind pointId plannedSuspensions |> Option.defaultValue []

            suspensionLocals
            |> List.distinct
            |> List.iter (fun local ->
                Map.tryFind local localTypes
                |> Option.iter (fun typeId ->
                    let place = { Root = local; Projections = [] }
                    let contextFacts = crossingFacts typeId

                    if contextFacts.Contains NoSuspendRequired then
                        suspensionDemands.Add
                            { Point = pointId
                              Place = place
                              Requirement = NoSuspendRequirement }

                    if retainedBackingType typeId then
                        suspensionDemands.Add
                            { Point = pointId
                              Place = place
                              Requirement = RetainedSharedBackingRequirement }

                    if contextFacts.Contains NoSendRequired then
                        suspensionDemands.Add
                            { Point = pointId
                              Place = place
                              Requirement = ContextRequirement NoSendRequired }))

            let terminator =
                if instruction.IsNone then
                    blocks
                    |> Map.values
                    |> Seq.tryFind (fun block -> point block.Id block.Instructions.Length = pointId)
                    |> Option.bind _.Terminator
                else
                    None

            let terminatorCall = terminatorCall terminator

            // A terminator call's roots are its arguments.
            let readPlaces =
                terminatorCall
                |> Option.map readArguments
                |> Option.defaultValue roots
                |> List.collect (fun value ->
                    match value.Kind with
                    | MirBinary(operand,
                                (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex),
                                { Kind = MirUnsignedConstant index }) when index <= uint64 System.Int32.MaxValue ->
                        place [] operand
                        |> Option.map (fun source ->
                            [ { source with
                                  Projections = source.Projections @ [ IndexProjection(int index) ] } ])
                        |> Option.defaultValue []
                    | MirBinary(operand,
                                (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex),
                                index) ->
                        match place [] operand, affineValue Set.empty index with
                        | Some source, Some index ->
                            [ { source with
                                  Projections = source.Projections @ [ AffineIndexProjection index ] } ]
                        | _ -> []
                    | _ -> readValuePlaces value)

            for place in readPlaces do
                accesses.Add
                    { Point = pointId
                      Place = place
                      Kind = ReadAccess }

            for value in roots |> List.collect values do
                match value.Kind with
                | MirUnary(MirSharedRelease, operand) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = MoveAccess })
                | MirBinary(operand, MirMutableSpanGetDisjointMut, _) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirBinary(operand, MirListAddReserved, _) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirBinary(operand, MirSmallListRemove, _) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirBinary(operand, MirSmallListDrain, _) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirUnary(MirListNext, operand) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirUnary(MirRangeIterNext, operand) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirUnary(MirSmallListClear, operand) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirBinary(_, MirRetainedCallbackStart _, { Kind = MirClosedThunk(_, captures, _, _, _) }) ->
                    addThreadCaptureDemands pointId (fun _ -> Some SendRequired) captures
                // A write token captured by Look is lent to the closure exclusively where
                // the closure is built, as a Look pass of it to a callee writes it (BR-80):
                // every live view derived from the token meets that write.
                | MirClosedThunk(_, captures, _, _, _) ->
                    for _, capture in captures do
                        match capture.Kind with
                        | MirPass(_, Look, _, _, passed) when captureAuthority typeDefinitions Look passed = Change ->
                            place [] passed |> Option.iter (addLentTokenWrite pointId)
                        | _ -> ()
                | MirCall(_, arguments)
                | MirInterfaceCall(_, _, _, arguments, _) -> addCallAccesses pointId (directCall value) arguments
                | MirCallableCall(callable, arguments) ->
                    addCallAccesses pointId (directCall value) (callable :: arguments)
                | _ ->
                    // Creating an exclusive view writes its source where it is
                    // evaluated, whether or not a carrier stores it: a view built
                    // inside an argument meets every live loan of its source.
                    match compilerKnownLoan typeDefinitions value with
                    | Some(operand, kinds, _) when List.contains ExclusiveLoan kinds ->
                        place [] operand
                        |> Option.iter (fun source ->
                            accesses.Add
                                { Point = pointId
                                  Place = compilerKnownLoanSource affineValue value source
                                  Kind = WriteAccess })
                    | _ -> ()

            let receiverWrite receiver =
                place [] receiver
                |> Option.iter (fun source ->
                    accesses.Add
                        { Point = pointId
                          Place = source
                          Kind = WriteAccess })

            match terminator with
            | Some(MirInvoke(_, arguments, _, _))
            | Some(MirInvokeNoPanic(_, arguments, _))
            | Some(MirInvokePanic(_, arguments, _, _))
            | Some(MirInvokeFailurePanic(_, arguments, _, _, _))
            | Some(MirInterfaceInvoke(_, _, _, arguments, _, _, _))
            | Some(MirInterfaceInvokeNoPanic(_, _, _, arguments, _, _))
            | Some(MirInterfaceInvokePanic(_, _, _, arguments, _, _, _))
            | Some(MirInterfaceInvokeFailurePanic(_, _, _, arguments, _, _, _, _)) ->
                addCallAccesses pointId terminatorCall arguments
            | Some(MirCallableInvoke(callable, arguments, _, _, _)) ->
                addCallAccesses pointId terminatorCall (callable :: arguments)
            | Some(MirSmallListAdd(receiver, _, _, _))
            | Some(MirCheckedBinary(receiver, MirListAddReserved, _, _, _, _))
            | Some(MirListReserve(receiver, _, _, _))
            | Some(MirSystemListReserve(receiver, _, _, _))
            | Some(MirSmallListSet(receiver, _, _, _, _)) -> receiverWrite receiver
            | _ -> ()

            match instruction with
            | Some(MirStorageDead local) ->
                accesses.Add
                    { Point = pointId
                      Place = { Root = local; Projections = [] }
                      Kind = ScopeEndAccess }
            | Some(MirStorageReclaim place) ->
                accesses.Add
                    { Point = pointId
                      Place =
                        { Root = place.Root
                          Projections = place.FieldPath |> List.map (snd >> FieldProjection) }
                      Kind = MoveAccess }
            | Some(MirStoreField(local, path, _)) ->
                accesses.Add
                    { Point = pointId
                      Place =
                        { Root = local
                          Projections = path |> List.map (snd >> FieldProjection) }
                      Kind = WriteAccess }
            | Some(MirSnapshotLocal(local, _))
            | Some(MirStoreLocal(local, _)) when not (scopedInitializers.Contains pointId) ->
                accesses.Add
                    { Point = pointId
                      Place = { Root = local; Projections = [] }
                      Kind = WriteAccess }
            | _ -> ()

        let originalAccesses = accesses |> Seq.toList
        let sharedBackingReleases = ResizeArray<PointId * Place * Place * BackingId>()

        for access in originalAccesses do
            match Map.tryFind access.Place.Root localTypes with
            | Some typeId ->
                let paths =
                    if access.Kind = ReadAccess then
                        if isArrayPlace access.Place then
                            [ access.Place.Projections ]
                        else
                            []
                    else
                        typeAtPlace typeId access.Place.Projections
                        |> Option.map stableOwnerPaths
                        |> Option.defaultValue []
                        |> List.map (fun path -> access.Place.Projections @ path)

                for path in paths do
                    match
                        stableOwnerSources
                            access.Point
                            { Kind = MirLoadLocal access.Place.Root
                              Type = typeId }
                            path
                    with
                    | Some sources ->
                        match sources with
                        | [ source ] when access.Kind = MoveAccess ->
                            sharedStrongClaims
                            |> Seq.filter (fun claim ->
                                claim.Place = access.Place && claim.DischargedAt = Some access.Point)
                            |> Seq.iter (fun claim ->
                                sharedBackingReleases.Add(access.Point, source, access.Place, claim.Backing))
                        | _ -> ()

                        for source in sources do
                            if source <> access.Place then
                                accesses.Add { access with Place = source }
                    | None -> ()
            | None -> ()

        let conflicts = ResizeArray<BorrowConflict>()

        let suspensionConflicts = ResizeArray<SuspensionConflict>()
        let solverRules = ResizeArray<MirRuleViolation>()

        freshenAffineIndices (reachableIn "affine index staleness") successorsByPoint origins.Affine state loanUses

        let crossingEvidence =
            crossingDemands
            |> Seq.choose (fun demand ->
                Map.tryFind demand.Place.Root localTypes
                |> Option.bind (fun root -> typeAtPlace root demand.Place.Projections)
                |> Option.map (fun typeId ->
                    crossingFacts typeId
                    |> Set.toList
                    |> List.map (fun fact -> { Place = demand.Place; Fact = fact })))
            |> Seq.collect id
            |> Seq.distinct
            |> Seq.toList

        if
            recoveryProblem.Problem.IsNone
            && (issues.Count > 0
                || structuredReservations.Count > 0
                || crossingDemands.Count > 0
                || suspensionDemands.Count > 0)
        then
            let solvedProblem, solved =
                solveBoundaryLoans
                    function'
                    pointIds
                    issues
                    unprovenIndexSources
                    { Points = pointIds.Values |> Seq.toList
                      Edges = edges
                      Loans =
                        let reserved = structuredReservations |> Seq.map _.Loan |> Set.ofSeq

                        issues
                        |> Seq.map fst
                        |> Seq.filter (fun issue -> not (reserved.Contains issue.Loan))
                        |> Seq.toList
                      LoanUses =
                        loanUses
                        @ [ for issue, _ in issues do
                                if structuredSharedLoans.Contains issue.Loan then
                                    // A child holds its shared loan until Scope joins it,
                                    // after the scope body returns, as it holds an exclusive
                                    // reservation that no completion ends. The loan is
                                    // therefore used by every later event that could meet
                                    // it, not only by the later uses of the captured place:
                                    // each later access of an overlapping place and each
                                    // later loan or reservation of one (a checked element
                                    // write, a view, another child's capture). Never by
                                    // those before the child starts.
                                    let after =
                                        reachableIn
                                            "structured shared loan uses"
                                            successorsByPoint
                                            (fun _ -> false)
                                            issue.Point

                                    let meets (place: Place) at =
                                        Relations.placeOverlaps issue.Place place && after.Contains at

                                    for access in accesses do
                                        if meets access.Place access.Point then
                                            yield issue.Loan, access.Point

                                    for other, _ in issues do
                                        if other.Loan <> issue.Loan && meets other.Place other.Point then
                                            yield issue.Loan, other.Point

                                    for reservation in structuredReservations do
                                        for at in reservation.ReservedAt :: Option.toList reservation.ActivatedAt do
                                            if meets reservation.Place at then
                                                yield issue.Loan, at ]
                      LoanKills = loanKills |> Seq.toList
                      ChangeReservations = structuredReservations |> Seq.toList
                      Accesses = accesses |> Seq.toList
                      DisjointPlaces = []
                      AffineFacts = affineFacts
                      DisjointLoans = disjointLoans |> Seq.distinct |> Seq.toList
                      SameAuthorityLoans = state.SameAuthorityLoans |> Seq.distinct |> Seq.toList
                      SharedStrongClaims = sharedStrongClaims |> Seq.toList
                      SharedLoanBackings = sharedLoanBackings |> Seq.distinct |> Seq.toList
                      SharedBackingReleases = sharedBackingReleases |> Seq.distinct |> Seq.toList
                      LoanCarriers =
                        issues
                        |> Seq.collect (fun (issue, carriers) ->
                            carriers |> Seq.map (fun carrier -> issue.Loan, carrier))
                        |> Seq.distinct
                        |> Seq.toList
                      CrossingEvidence = crossingEvidence
                      CrossingDemands = crossingDemands |> Seq.toList
                      SuspensionResumePolicy = SameExecutionContextSameNativeThread
                      SuspensionDemands = suspensionDemands |> Seq.toList
                      Backings = []
                      PlaceBackings = []
                      Invalidations = []
                      RegionChildren = []
                      Marks = []
                      BackingsAfterMarks = []
                      Rewinds = [] }

            RecoveryProblem.set recoveryProblem <| solvedProblem
            conflicts.AddRange solved.Borrows
            suspensionConflicts.AddRange solved.Suspensions
            solverRules.AddRange solved.Rules

        recoveryProblem.Problem,
        { Borrows = conflicts |> Seq.toList
          Suspensions = suspensionConflicts |> Seq.toList
          Rules = Seq.toList solverRules @ Option.toList recoveryProblem.Rule }
