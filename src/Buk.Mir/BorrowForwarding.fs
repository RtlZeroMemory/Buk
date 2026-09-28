// What this file is:
// BorrowForwarding owns loan forwarding along reaching stores and closure environments.
// What it does:
// Forwards issued loans to the locals, fields and results that later hold the borrowed value, through calls, closure environments and same-authority pairs, and rejects provenance the facts cannot follow.
// Why and how:
// Carrier propagation must see every store that moves a borrowed value (D3 module 8). forwardLoans moves whole in the coarse split; story 2 splits it (BA3 reviewed exception until then).
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

module internal BorrowForwarding =
    open MirFacts
    open BorrowModel
    open BorrowPlaces
    open BorrowCalls
    open BorrowRecovery
    open BorrowIssue

    // Carrier propagation and provenance rejection share the original issue buffers.
    // Source expansion owns its bounded cache; this stage preserves all checks before
    // returned-boundary authentication and access construction.
    let internal forwardLoans
        (origins: BorrowOriginFacts)
        (recovery: BorrowRecoveryFacts)
        (state: BorrowCollectedLoans)
        (closureCaptures: Map<FunctionId, Set<LocalId>>)
        (boundaryViewTypes: Set<TypeId>)
        repeatedAllocations
        entries
        (retentions: CallRetention list)
        (invokedEnvironments: Map<PointId, (FunctionId * MirValue list) list>)
        =
        let builtins = recovery.Builtins
        let function' = recovery.Function
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let functions = origins.Boundary.Calls.Functions
        let blocks = origins.Blocks
        let issues = state.Issues
        let carrierGuardIds = state.CarrierGuardIds
        let recoveryProblem = recovery.Problem
        let recoveryFacts = recovery
        let point block index = recovery.PointIds[(block, index)]
        let place = place typeDefinitions
        let valuePlaces = valuePlaces typeDefinitions
        let directCall = directCall origins.Boundary
        let resolvedCall = resolvedCall origins
        let terminatorCall = terminatorCall origins.Boundary

        let canCarryBorrow _ typeId =
            typeId = builtins.StringView || recovery.BorrowTypes.Contains typeId

        let graphFor = graphFor recovery.Boundary recovery.FunctionPoints recovery.Graphs
        let recoverBorrowValues = recoverBorrowValues recovery (fun _ -> false)

        let borrowResultValues at root =
            recoverBorrowValues (Set.singleton function'.FunctionId) (graphFor function') at at root

        let directBorrowResultValues point root =
            recoverBorrowValues (Set.singleton function'.FunctionId) (graphFor function') None (Some point) root

        let changedCapturePlaces = changedCapturePlaces recovery
        let typeAtPlace = typeAtPlace typeDefinitions origins.Boundary.FixedArrays

        let isArrayPlace (source: Place) =
            Map.tryFind source.Root state.LocalTypes
            |> Option.bind (fun typeId -> typeAtPlace typeId source.Projections)
            |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
            |> Option.exists (fun definition ->
                match definition.Kind with
                | MirOwnedArray _ -> true
                | _ -> false)

        let stablePlaceSources at (source: Place) =
            Map.tryFind source.Root state.LocalTypes
            |> Option.bind (fun typeId ->
                stableOwnerSources
                    recovery
                    repeatedAllocations
                    at
                    { Kind = MirLoadLocal source.Root
                      Type = typeId }
                    source.Projections)

        let needsCarrierGuard local =
            recovery.MutableLocals.Contains local
            && (Map.tryFind local state.LocalTypes
                |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
                |> Option.exists (fun definition -> definition.Kind = MirUnion))

        let tracksMutableCarrier local =
            not (recovery.MutableLocals.Contains local)
            || (Map.tryFind local state.LocalTypes
                |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
                |> Option.exists (fun definition -> definition.Kind = MirViewStruct || definition.Kind = MirUnion))

        let captureSourcePlaces (target, captures) =
            match Map.tryFind target functions with
            | Some callee when callee.Parameters.Length >= List.length captures ->
                let capturePlaces =
                    List.zip (callee.Parameters |> List.take (List.length captures)) captures
                    |> List.map (fun (parameter, value) -> parameter.LocalId, place [] value)
                    |> Map.ofList

                let mutable unknown = false

                let selected =
                    callee.Blocks
                    |> List.collect (fun block ->
                        (block.Instructions |> List.collect instructionValues)
                        @ terminatorValues block.Terminator)
                    |> List.collect valuePlaces
                    |> List.choose (fun source ->
                        match Map.tryFind source.Root capturePlaces with
                        | Some(Some capture) ->
                            Some
                                { capture with
                                    Projections = capture.Projections @ source.Projections }
                        | Some None ->
                            unknown <- true
                            None
                        | None -> None)

                if unknown then
                    captures |> List.collect valuePlaces
                else
                    selected
            | _ -> captures |> List.collect valuePlaces

        let invokedCapturePlaces =
            invokedEnvironments
            |> Map.values
            |> Seq.collect id
            |> Seq.map (fun environment -> changedCapturePlaces environment, captureSourcePlaces environment)
            |> Seq.filter (fun (targets, _) -> not targets.IsEmpty)
            |> Seq.toList

        // A store that recovers a loan through a loaded local re-issues it for its
        // own carrier (collectLoans), killed where that store executes again. The
        // loaded local's loan is not forwarded into the same carrier: its kill sits
        // at the local's own issue, so the carrier would stay borrowed after it is
        // overwritten (a join store behind a failure edge) or be released while it
        // still holds an older iteration's view.
        let reissued =
            issues
            |> Seq.collect (fun (issue, carriers) ->
                carriers
                |> Seq.map (fun carrier -> issue.Point, issue.Place, issue.Kind, carrier))
            |> HashSet

        // Where a carrier local received each loan: the store that issued it for
        // that carrier, or the store that forwarded it there. A load forwards a
        // loan only when one of those stores reaches it, so a carrier that was
        // overwritten does not pass its old value's loans on.
        let storeAt =
            entries
            |> List.choose (fun (pointId, afterPoint, instruction, _) ->
                match afterPoint, instruction with
                | Some after, Some(MirSnapshotLocal(local, _))
                | Some after, Some(MirStoreLocal(local, _))
                | Some after, Some(MirStoreField(local, _, _)) -> Some(after, (pointId, local))
                | _ -> None)
            |> Map.ofList

        let forwardedAt = Dictionary<LoanId * LocalId, HashSet<PointId>>()

        let reachesLoad (issue: LoanIssue) root at =
            let entered =
                (match Map.tryFind issue.Point storeAt with
                 | Some(store, local) when local = root -> [ store ]
                 | _ -> [])
                @ (match forwardedAt.TryGetValue((issue.Loan, root)) with
                   | true, stores -> List.ofSeq stores
                   | _ -> [])

            match entered with
            | [] -> true
            | _ ->
                let definitions, unknown, incoming, _ =
                    storesReaching recovery (graphFor function') at root []

                unknown
                || incoming
                || definitions |> List.exists (fun (store, _, _) -> List.contains store entered)

        // A place whose type is not a view (a struct, array, collection, owner or claim)
        // holds storage a loan of it borrows; a view's loan reborrows its referent.
        let ownsStorage (place: Place) =
            Map.tryFind place.Root state.LocalTypes
            |> Option.bind (fun typeId -> typeAtPlace typeId place.Projections)
            |> Option.exists (fun typeId ->
                typeId <> builtins.StringView
                && (match Map.tryFind typeId typeDefinitions with
                    | Some definition ->
                        not (
                            definition.Kind = MirViewStruct
                            || MirFacts.isViewDescriptor definition.Kind
                            || (match definition.Kind with
                                | MirRawPointer _ -> true
                                | _ -> false)
                        )
                    | None -> origins.Boundary.FixedArrays.ContainsKey typeId))

        let retainedRoots =
            retentions |> List.map (fun retention -> retention.Target.Root) |> Set.ofList

        // A raw pointer's loan reaches only carriers that can hold a raw pointer.
        let carriesLoan (issue: LoanIssue) (carrier: Place) =
            not (state.RawPointerLoans.Contains issue.Loan)
            || (Map.tryFind carrier.Root state.LocalTypes
                |> Option.bind (fun typeId -> typeAtPlace typeId carrier.Projections)
                |> Option.exists (canCarryBorrow Set.empty))

        let mutable changed = true
        let carrierGuards = ResizeArray<Place * PointId>()

        // A stored value that holds closures carries the loans its captured places and
        // its copied closure-holding places carry (BA2), wherever it holds them. A
        // copy's capture loans themselves were issued again for it (collectLoans).
        // A retention's target keeps them too (CARRIED-LOAN-CONTAINERS-001).
        let closureSources =
            (entries
             |> List.choose (fun (_, _, instruction, _) ->
                 match instruction with
                 | Some(MirSnapshotLocal(target, value))
                 | Some(MirStoreLocal(target, value)) -> Some({ Root = target; Projections = [] }, value)
                 | _ -> None))
            @ (retentions |> List.map (fun retention -> retention.Target, retention.Value))
            |> List.choose (fun (target, value) ->
                match captureDependencies recovery origins value with
                | [] -> None
                | dependencies -> Some(target, dependencies))

        while changed do
            changed <- false

            for rebased, dependencies in closureSources do
                for dependency in dependencies do
                    for issue, carriers in issues do
                        let source, carried =
                            match dependency with
                            | CapturedPlace(source, _)
                            | SnapshotPlace source -> source, true
                            | CopiedCallablePlace source -> source, not (carrierGuardIds.Contains issue.Loan)

                        if
                            carried
                            && carriesLoan issue rebased
                            && not (carriers.Contains rebased)
                            && carriers
                               |> Seq.exists (fun carrier -> carries carrier source || carries source carrier)
                        then
                            carriers.Add rebased
                            changed <- true

            for pointId, afterPoint, instruction, _ in entries do
                match instruction with
                | Some(MirSnapshotLocal(target, value))
                | Some(MirStoreLocal(target, value)) when
                    (tracksMutableCarrier target || not retainedRoots.IsEmpty)
                    && canCarryBorrow Set.empty value.Type
                    ->
                    for nested, prefix, selection, _ in directBorrowResultValues pointId value do
                        match place [] nested with
                        | Some source ->
                            let source =
                                { source with
                                    Projections = source.Projections @ selection }

                            for issue, carriers in issues do
                                for carrier in carriers |> Seq.toList do
                                    // A mutable target is otherwise re-issued its loans by
                                    // recovery at the store; loans a retention put on the
                                    // source, which recovery cannot see, are forwarded.
                                    if
                                        carrier.Root = source.Root
                                        && (tracksMutableCarrier target || retainedRoots.Contains carrier.Root)
                                    then
                                        let path = selectedCarrier prefix source.Projections carrier.Projections

                                        match path with
                                        | Some path ->
                                            let rebased = { Root = target; Projections = path }

                                            let reissuedHere =
                                                afterPoint
                                                |> Option.exists (fun point ->
                                                    reissued.Contains(point, issue.Place, issue.Kind, rebased))

                                            if
                                                not (carriers.Contains rebased)
                                                && not reissuedHere
                                                && reachesLoad issue source.Root pointId
                                            then
                                                carriers.Add rebased
                                                changed <- true

                                                match forwardedAt.TryGetValue((issue.Loan, target)) with
                                                | true, stores -> stores.Add pointId |> ignore
                                                | _ -> forwardedAt.Add((issue.Loan, target), HashSet [ pointId ])

                                                if needsCarrierGuard target then
                                                    afterPoint
                                                    |> Option.iter (fun point -> carrierGuards.Add(rebased, point))
                                        | None -> ()
                        | None -> ()
                | _ -> ()

            // A retention's target keeps what its source argument's places carry, as
            // a store's target does; it adds to the container, so nothing is replaced.
            for retention in retentions do
                for nested, _, selection, _ in directBorrowResultValues retention.Point retention.Value do
                    match place [] nested with
                    | Some source ->
                        let source =
                            { source with
                                Projections = source.Projections @ selection }

                        for issue, carriers in issues do
                            if
                                not (carriers.Contains retention.Target)
                                && carriesLoan issue retention.Target
                                && not (
                                    reissued.Contains(retention.IssuePoint, issue.Place, issue.Kind, retention.Target)
                                )
                                && carriers
                                   |> Seq.exists (fun carrier -> carries carrier source || carries source carrier)
                                && reachesLoad issue source.Root retention.Point
                            then
                                carriers.Add retention.Target
                                changed <- true
                    | None -> ()

            for targets, sources in invokedCapturePlaces do
                for _, carriers in issues do
                    if
                        carriers
                        |> Seq.exists (fun carrier ->
                            sources
                            |> List.exists (fun source -> carries carrier source || carries source carrier))
                    then
                        for target in targets do
                            if not (carriers.Contains target) then
                                carriers.Add target
                                changed <- true

        for carrier, issuePoint in carrierGuards |> Seq.distinct do
            let guard = LoanId.create state.NextLoan
            state.NextLoan <- state.NextLoan + 1
            carrierGuardIds.Add guard |> ignore

            issues.Add(
                { Loan = guard
                  Origin = OriginId.create (LoanId.value guard)
                  Place = carrier
                  Kind = SharedLoan
                  Point = issuePoint },
                ResizeArray [ carrier ]
            )


        let imported =
            issues
            |> Seq.filter (fun (issue, _) -> not (carrierGuardIds.Contains issue.Loan))
            |> Seq.toList

        let guards =
            issues
            |> Seq.filter (fun (issue, _) -> carrierGuardIds.Contains issue.Loan)
            |> Seq.toList

        let forwardedNextLoan, forwardingProblem =
            expandLoanSources ownsStorage issues imported guards state.NextLoan recoveryProblem.Problem

        state.NextLoan <- forwardedNextLoan
        RecoveryProblem.set recoveryProblem <| forwardingProblem

        for index = 0 to issues.Count - 1 do
            let issue, carriers = issues[index]

            if isArrayPlace issue.Place then
                match stablePlaceSources issue.Point issue.Place with
                | Some [ source ] -> issues[index] <- { issue with Place = source }, carriers
                | _ -> ()

        let carriesImportedLoan = carriesImportedLoan recoveryFacts issues

        let ordinaryTarget target =
            match Map.tryFind target functions with
            | Some callee -> not callee.UnsafeCallerObligation
            | None ->
                Map.tryFind target origins.Boundary.Calls.Imports
                |> Option.exists (fun callee ->
                    not callee.UnsafeCallerObligation
                    && callee.Ffi.IsNone
                    && callee.ConcurrencyPrimitive.IsNone
                    && callee.RuntimeLinkRole.IsNone)

        let ordinaryValue (value: MirValue) =
            match value.Kind with
            | MirCall(target, _) -> ordinaryTarget target
            | MirInterfaceCall _ -> true
            | _ -> false

        let ordinaryTerminator =
            function
            | Some(MirInvoke(target, _, _, _))
            | Some(MirInvokeNoPanic(target, _, _))
            | Some(MirInvokePanic(target, _, _, _))
            | Some(MirInvokeFailurePanic(target, _, _, _, _)) -> ordinaryTarget target
            | Some(MirInterfaceInvoke _)
            | Some(MirInterfaceInvokeNoPanic _)
            | Some(MirInterfaceInvokePanic _)
            | Some(MirInterfaceInvokeFailurePanic _) -> true
            | _ -> false

        let callDropsProvenance ordinary ((_, resultType, _, _, arguments: MirValue list) as call) =
            let borrowedArguments = arguments |> List.filter carriesImportedLoan

            not borrowedArguments.IsEmpty
            && (not (describesResult call)
                && (canCarryBorrow Set.empty resultType
                    // Ordinary safe bodies and nominal implementations independently
                    // reject incoming backing stored into Change state below. A
                    // borrowed field alone does not imply retention (Writer may only
                    // update a counter). Keep the conservative rule for unsafe,
                    // foreign and runtime boundaries, and keep result/overlap checks.
                    || (not ordinary
                        && arguments
                           |> List.exists (fun argument ->
                               canCarryBorrow Set.empty argument.Type
                               && (match argument.Kind with
                                   | MirPass(_, Change, _, _, _) -> borrowedArguments |> List.contains argument |> not
                                   | MirPass(_, Take, _, _, _) -> false
                                   | _ -> false)))))

        for _, _, _, roots in entries do
            let calls = roots |> List.collect values |> List.choose directCall

            if List.exists unsupportedBoundary calls then
                RecoveryProblem.set recoveryProblem
                <| Some "MIR061 boundary relation requires dedicated import"
            else
                match
                    roots
                    |> List.collect values
                    |> List.tryPick (fun value ->
                        directCall value |> Option.filter (callDropsProvenance (ordinaryValue value)))
                with
                | Some call ->
                    RecoveryProblem.set recoveryProblem
                    <| Some
                        $"MIR061 borrowed argument forwarding is not yet admitted in function #{FunctionId.value function'.FunctionId}: {call}"
                | None -> ()

        for block in function'.Blocks do
            match terminatorCall block.Terminator with
            | Some call when unsupportedBoundary call ->
                RecoveryProblem.set recoveryProblem
                <| Some "MIR061 boundary relation requires dedicated import"
            | Some call when callDropsProvenance (ordinaryTerminator block.Terminator) call ->
                RecoveryProblem.set recoveryProblem
                <| Some
                    $"MIR061 borrowed argument forwarding is not yet admitted in function #{FunctionId.value function'.FunctionId}: {call}"
            | _ -> ()

        // Retention (CARRIED-LOAN-CONTAINERS-001): the (Change parameter, source
        // parameter) pairs the function's relations state or its body's published
        // contract infers (RelationDescriptor.retentions). A store into a Change
        // parameter's storage is admitted only from these sources.
        let retainedFrom =
            RelationDescriptor.retentions (functionSignature function') function'.Relations
            |> List.choose (fun (target, source) ->
                Option.map2
                    (fun (targetParameter: MirParameter) (sourceParameter: MirParameter) ->
                        targetParameter.LocalId, sourceParameter.LocalId)
                    (BoundarySignature.item function'.HasReceiver target function'.Parameters)
                    (BoundarySignature.item function'.HasReceiver source function'.Parameters))
            |> Set.ofList

        // A parameter whose value a retention may keep at this place: a Take input's
        // supplied value, or a Look input's value or a view of the referent it carries.
        // A Look write token lends its referent for the call only (OD2b), so nothing
        // derived from it is retained.
        let retainedSource target (source: Place) =
            retainedFrom.Contains(target, source.Root)
            && (function'.Parameters
                |> List.exists (fun parameter ->
                    parameter.LocalId = source.Root
                    && (parameter.Mode = Take
                        || (parameter.Mode = Look
                            && not (MirParameterPassing.writeToken typeDefinitions parameter.Type)))))

        // Whether a place names a parameter's carried value rather than its storage: its
        // type is a view (or StringView), so a loan of it borrows the referent.
        let viewPlace (source: Place) =
            function'.Parameters
            |> List.exists (fun parameter ->
                parameter.LocalId = source.Root
                && (typeAtPlace parameter.Type source.Projections
                    |> Option.exists (fun typeId -> typeId = builtins.StringView || boundaryViewTypes.Contains typeId)))

        // A parameter whose storage a store writes: a Change parameter, or a Look write
        // token (whose referent storage outlives the call but retains nothing, OD2b).
        let writableParameter local =
            function'.Parameters
            |> List.exists (fun parameter ->
                parameter.LocalId = local
                && (parameter.Mode = Change
                    || (parameter.Mode = Look
                        && MirParameterPassing.writeToken typeDefinitions parameter.Type)))

        // The parameter a store into a local writes: the local itself, or the parameter
        // an exclusive view local was taken from (an element or field reached through a
        // checked index or a mutable view, `cells[0] = s`, `hs[1].Last = s`).
        let writtenParameter local =
            let written = viewedPlace origins Set.empty { Root = local; Projections = [] }

            if writableParameter written.Root then
                Some written.Root
            else
                None

        // Whether a loan of a parameter place borrows the referent the parameter's value
        // carries (a view, a view struct, StringView) rather than storage the parameter
        // owns (an array, a collection): only a referent may be retained.
        let referentPlace (source: Place) =
            function'.Parameters
            |> List.exists (fun parameter ->
                parameter.LocalId = source.Root
                && (typeAtPlace parameter.Type source.Projections
                    |> Option.exists (fun typeId ->
                        typeId = builtins.StringView
                        || (Map.tryFind typeId typeDefinitions
                            |> Option.exists (fun definition ->
                                definition.Kind = MirViewStruct || MirFacts.isViewDescriptor definition.Kind)))))

        // A value stored into a writable parameter's storage (a field, element or whole
        // store, or a call's retention into it) keeps its dependencies past the call.
        // Each must be a retained source's value (above); an incoming borrow from any
        // other parameter, a view of local storage, a closure's capture or a loan of a
        // local escapes (SEM351). A local that received retentions stands for the
        // values retained into it (checked in turn).
        let rec unretained visited target pointId (value: MirValue) =
            let storedValues = borrowResultValues (Some pointId) value

            let storedPlaces incoming =
                storedValues
                |> List.choose (fun (nested, _, selection, origin) ->
                    (if incoming = (origin = EntryOrigin) then
                         place [] nested
                     else
                         None)
                    |> Option.map (fun source ->
                        { source with
                            Projections = source.Projections @ selection }))

            let capturedTogether (source: Place) =
                Map.tryFind function'.FunctionId closureCaptures
                |> Option.exists (fun captures -> captures.Contains target && captures.Contains source.Root)

            let storesIncomingBorrow =
                storedPlaces true @ storedPlaces false
                |> List.exists (fun source ->
                    source.Root <> target
                    && not (capturedTogether source)
                    && viewPlace source
                    && not (retainedSource target source))

            let storesDirectBorrow =
                storedValues
                |> List.exists (fun (nested, prefix, selection, _) ->
                    match compilerKnownLoan typeDefinitions nested with
                    | Some(operand, _, path) ->
                        (appendProjections typeDefinitions nested.Type path []
                         |> Option.bind (selectedCarrier prefix selection)
                         |> Option.isSome)
                        && not (
                            place [] operand
                            |> Option.exists (fun source -> referentPlace source && retainedSource target source)
                        )
                    | None ->
                        match nested.Kind with
                        | MirBinary(_, (MirMutableSpanSplitAt | MirMutableSpanGetDisjointMut), _) -> true
                        | _ -> false)

            let storesCarriedLoan =
                issues
                |> Seq.exists (fun (issue, carriers) ->
                    carriers
                    |> Seq.exists (fun carrier ->
                        storedPlaces false
                        |> List.exists (fun source ->
                            source.Root = carrier.Root
                            && selectCarrierPath source.Projections carrier.Projections |> Option.isSome))
                    && (carrierGuardIds.Contains issue.Loan
                        || not (referentPlace issue.Place && retainedSource target issue.Place)))

            // A closure stored there keeps its captured places borrowed: a Look or Change
            // capture refers to storage the store outlives. A copied closure-holding
            // place carries its closures' capture loans, unless it is a retained
            // source's value (a Take callable parameter).
            let storesCapture =
                captureDependencies recovery origins value
                |> List.exists (function
                    | CapturedPlace(_, Take)
                    | SnapshotPlace _ -> false
                    | CapturedPlace(source, _) -> not (capturedTogether source)
                    | CopiedCallablePlace source ->
                        not (retainedSource target source)
                        && issues
                           |> Seq.exists (fun (issue, carriers) ->
                               carrierGuardIds.Contains issue.Loan
                               && carriers
                                  |> Seq.exists (fun carrier -> carries carrier source || carries source carrier)))

            let storesRetainedValue () =
                storedPlaces false
                |> List.map _.Root
                |> List.distinct
                |> List.filter (fun local -> not (writableParameter local) && not (Set.contains local visited))
                |> List.exists (fun local ->
                    retentions
                    |> List.filter (fun retention -> retention.Target.Root = local)
                    |> List.distinctBy (fun retention -> retention.Point, retention.Value)
                    |> List.exists (fun retention ->
                        unretained (Set.add local visited) target retention.Point retention.Value))

            // Only a writable parameter's storage outlives the call; a local's field
            // store keeps its older rule (a direct view or a carried loan escapes).
            let writable = writableParameter target

            (writable && storesIncomingBorrow)
            || storesDirectBorrow
            || storesCarriedLoan
            || (writable && storesCapture)
            || (writable && storesRetainedValue ())

        let rejectUnretainedStore target pointId (value: MirValue) destination =
            if unretained Set.empty target pointId value then
                RecoveryProblem.setRule
                    recoveryProblem
                    { Rule = BorrowedResultEscape
                      FunctionId = function'.FunctionId
                      Location =
                        recovery.PointIds
                        |> Seq.tryFind (fun pair -> pair.Value = pointId)
                        |> Option.map _.Key
                      SourceLocal = None }
                    $"MIR061 borrowed result cannot escape into {destination}"

        for pointId, _, instruction, roots in entries do
            let rec materializedBorrowedCalls (value: MirValue) =
                match resolvedCall value with
                | Some call when borrowsResult call -> [ value ]
                | Some(_, _, _, _, arguments) -> arguments |> List.collect materializedBorrowedCalls
                | _ ->
                    match value.Kind with
                    | MirPass(_, _, _, _, nested)
                    | MirTransfer(_, _, nested)
                    | MirOpaquePack(_, nested)
                    | MirErasedPack(_, _, nested)
                    | MirField(nested, _)
                    | MirCasePayload(nested, _, _, _) -> materializedBorrowedCalls nested
                    | MirProduct(_, fields) -> fields |> List.collect (snd >> materializedBorrowedCalls)
                    | MirFixedArrayValue values -> values |> List.collect materializedBorrowedCalls
                    | MirFixedArrayRepeat(value, _) -> materializedBorrowedCalls value
                    | MirSumCase(_, _, arguments) -> arguments |> List.collect materializedBorrowedCalls
                    | MirBinary(left, _, right) -> materializedBorrowedCalls left @ materializedBorrowedCalls right
                    | _ -> []

            let borrowedCalls = roots |> List.collect materializedBorrowedCalls

            let rec scalarProjectionOf borrowed (value: MirValue) =
                if value = borrowed then
                    not (canCarryBorrow Set.empty value.Type)
                else
                    match value.Kind with
                    | MirField(nested, _)
                    | MirCasePayload(nested, _, _, _) ->
                        not (canCarryBorrow Set.empty value.Type)
                        && (nested = borrowed || scalarProjectionOf borrowed nested)
                    | _ -> false

            // A call's transfer argument is carried by its result (BA1), as a field
            // of a product is.
            let rec directlyCarries (borrowed: MirValue) (value: MirValue) =
                value = borrowed
                || (match value.Kind with
                    | MirPass(_, Look, _, _, nested)
                    | MirTransfer(_, _, nested)
                    | MirOpaquePack(_, nested)
                    | MirErasedPack(_, _, nested) -> directlyCarries borrowed nested
                    | MirProduct(_, fields) -> fields |> List.exists (snd >> directlyCarries borrowed)
                    | MirSumCase(_, _, values)
                    | MirFixedArrayValue values -> values |> List.exists (directlyCarries borrowed)
                    | MirFixedArrayRepeat(value, _) -> directlyCarries borrowed value
                    | _ ->
                        resolvedCall value
                        |> Option.exists (
                            resultTransfers
                            >> List.exists (fun (_, _, argument) ->
                                match argument.Kind with
                                | MirPass(_, Take, _, _, nested) -> directlyCarries borrowed nested
                                | _ -> directlyCarries borrowed argument)
                        ))

            let returnedDirectly borrowed =
                blocks
                |> Map.values
                |> Seq.exists (fun block ->
                    point block.Id block.Instructions.Length = pointId
                    && (match block.Terminator with
                        | Some(MirReturn value) -> directlyCarries borrowed value
                        | _ -> false))

            let argumentsConsumeByLook (borrowed: MirValue) (arguments: MirValue list) =
                let borrowedPlaces = valuePlaces borrowed

                let conflicts =
                    arguments
                    |> List.exists (fun argument ->
                        match argument.Kind with
                        | MirPass(_, (Change | Take), _, _, nested) ->
                            valuePlaces nested
                            |> List.exists (fun changed ->
                                borrowedPlaces |> List.exists (Relations.placeOverlaps changed))
                        | _ -> false)

                not conflicts
                && (arguments
                    |> List.exists (fun argument ->
                        match argument.Kind with
                        | MirPass(_, Look, _, _, nested) -> directlyCarries borrowed nested
                        | _ -> false))

            let consumedByLook (borrowed: MirValue) (value: MirValue) =
                values value
                |> List.exists (fun candidate ->
                    resolvedCall candidate
                    |> Option.exists (fun (_, _, _, _, arguments) -> argumentsConsumeByLook borrowed arguments))

            let consumedByTerminatorLook borrowed =
                blocks
                |> Map.values
                |> Seq.exists (fun block ->
                    point block.Id block.Instructions.Length = pointId
                    && (terminatorCall block.Terminator
                        |> Option.exists (fun (_, _, _, _, arguments) -> argumentsConsumeByLook borrowed arguments)))

            let scalarBorrowedSource borrowed =
                resolvedCall borrowed
                |> Option.exists (fun (_, _, _, _, arguments) ->
                    arguments
                    |> List.exists (fun argument ->
                        not (canCarryBorrow Set.empty argument.Type)
                        && (valuePlaces argument
                            |> List.exists (fun source ->
                                issues
                                |> Seq.exists (fun (_, carriers) ->
                                    carriers
                                    |> Seq.exists (fun carrier ->
                                        carrier.Root = source.Root
                                        && startsWith carrier.Projections source.Projections))))))

            let initializationResult borrowed =
                blocks
                |> Map.values
                |> Seq.exists (fun block ->
                    point block.Id block.Instructions.Length = pointId
                    && (initializationDescriptor typeDefinitions block.Terminator
                        |> Option.exists (fun (_, _, _, descriptor) ->
                            descriptor = borrowed
                            && (resolvedCall borrowed
                                |> Option.exists (fun (_, _, relations, _, _) ->
                                    RelationDescriptor.relations relations
                                    |> List.exists (function
                                        | ExclusiveBorrow _ -> true
                                        | _ -> false)
                                    |> not)))))

            let exactMaterialization =
                match instruction, borrowedCalls with
                | None, [ borrowed ] when initializationResult borrowed -> true
                | Some(MirSnapshotLocal(_, value)), [ borrowed ]
                | Some(MirStoreLocal(_, value)), [ borrowed ] ->
                    consumedByLook borrowed value
                    || directlyCarries borrowed value
                    || scalarProjectionOf borrowed value
                | None, [ borrowed ] when returnedDirectly borrowed && not (scalarBorrowedSource borrowed) -> true
                | None, _ when borrowedCalls |> List.forall consumedByTerminatorLook -> true
                | _, [ borrowed ] when roots |> List.forall (scalarProjectionOf borrowed) -> true
                | _ when
                    borrowedCalls
                    |> List.forall (fun borrowed -> roots |> List.exists (consumedByLook borrowed))
                    ->
                    true
                | _ -> false

            if not borrowedCalls.IsEmpty && not exactMaterialization then
                RecoveryProblem.setRule
                    recoveryProblem
                    { Rule = BorrowedResultEscape
                      FunctionId = function'.FunctionId
                      Location =
                        recovery.PointIds
                        |> Seq.tryFind (fun pair -> pair.Value = pointId)
                        |> Option.map _.Key
                      SourceLocal = None }
                    $"MIR061 borrowed result requires direct immutable storage in function #{FunctionId.value function'.FunctionId} at point {PointId.value pointId}"

            // Stores into a writable parameter's storage: field and element stores
            // (through a view of the parameter included), whole stores, and retentions.
            let escapingStore =
                match instruction with
                | Some(MirStoreField(local, _, value)) ->
                    match writtenParameter local with
                    | Some parameter -> [ parameter, pointId, value, "field storage" ]
                    | None -> [ local, pointId, value, "field storage" ]
                | Some(MirStoreLocal(local, value)) when writableParameter local ->
                    [ local, pointId, value, "whole Change storage" ]
                | _ -> []

            let retainedStores =
                retentions
                |> List.filter (fun retention -> retention.Point = pointId)
                |> List.choose (fun retention ->
                    writtenParameter retention.Target.Root
                    |> Option.map (fun parameter -> parameter, retention.Point, retention.Value, "Change storage"))
                |> List.distinctBy (fun (target, _, value, _) -> target, value)

            for target, point, value, destination in escapingStore @ retainedStores do
                if
                    canCarryBorrow Set.empty value.Type
                    || recovery.CallableTypes.Contains value.Type
                then
                    rejectUnretainedStore target point value destination
