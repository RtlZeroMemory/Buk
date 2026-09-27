// What this file is:
// BorrowArguments owns the borrow rules of one call's arguments (MIR066).
// What it does:
// Rejects a Change or Take argument (a closure literal's captures included) that meets a loan another argument carries, a lent Look argument that the same call also changes, and two arguments whose created borrows overlap where one writes.
// Why and how:
// The argument rules read the same collected loans and call facts as the boundary exports but judge one call's authority, so they are one module (D3 module 7) that later owns the argument-authority rule (BORROW-OWNERS-002).
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

module internal BorrowArguments =
    open MirFacts
    open BorrowModel
    open BorrowPlaces
    open BorrowCalls
    open BorrowAffine
    open BorrowIssue

    // The argument rules of one function's calls, built once from its facts; the
    // result checks one call. A created-borrow conflict (SEM125) is recorded after a
    // carried one and wins, so the order below is part of the rule.
    let internal checker (origins: BorrowOriginFacts) (recovery: BorrowRecoveryFacts) (state: BorrowCollectedLoans) =
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let fixedArrays = origins.Boundary.FixedArrays
        let blocks = origins.Blocks
        let issues = state.Issues
        let recoveryProblem = recovery.Problem
        let place = place typeDefinitions
        let violation = BorrowRecoveryFacts.violation recovery
        let locationOf = BorrowRecoveryFacts.locationOf recovery
        let boundaryPlace = boundaryPlace origins
        let carriesImportedLoan = carriesImportedLoan recovery issues
        let resolvedCall = resolvedCall origins
        let valuePlaces = valuePlaces typeDefinitions

        // A result that borrows a lent Look argument keeps that argument's place borrowed, so
        // the same call cannot also receive any part of the place as Change. A Copy
        // argument is snapshotted before a later Change operand, and the result would then
        // borrow a hidden temporary; the call is rejected instead (VS5). A handle argument
        // (view, span) is a copy that lends what it points to, so it is not lent here.
        let lentBorrowCapable =
            MirParameterPassing.borrowCapable typeDefinitions fixedArrays

        let rec lendsLocalStorage (value: MirValue) =
            match value.Kind with
            | MirErasedPack(_, _, nested)
            | MirPass(_, _, _, _, nested) -> lendsLocalStorage nested
            | _ -> lentBorrowCapable value.Type

        let rejectLentChange pointId ((signature: BoundarySignature), _, relations, _, arguments: MirValue list) =
            let rec changedPlaces visited (value: MirValue) =
                if Set.contains value visited then
                    []
                else
                    let visited = Set.add value visited

                    let direct =
                        match value.Kind with
                        | MirPass(_, (Change | Take), _, _, passed) -> place [] passed |> Option.toList
                        | _ -> []

                    let nested =
                        match value.Kind with
                        | MirLoadLocal local -> Map.tryFind local origins.Snapshots |> Option.toList
                        | MirInvokeSuccess predecessor
                        | MirInvokeFailure predecessor ->
                            Map.tryFind predecessor blocks
                            |> Option.toList
                            |> List.collect (fun block -> terminatorValues block.Terminator)
                        | _ -> MirValue.children value

                    direct @ (nested |> List.collect (changedPlaces visited))

            let changed = arguments |> List.collect (changedPlaces Set.empty) |> List.distinct

            if not changed.IsEmpty then
                RelationDescriptor.relations relations
                |> List.collect (function
                    | SharedBorrow({ Root = ResultRoot }, sources)
                    | BackedBy({ Root = ResultRoot }, sources) -> sources
                    | _ -> [])
                |> List.map (fun source -> { source with Path = [] })
                |> List.distinct
                |> List.iter (fun root ->
                    match BoundarySignature.item signature.HasReceiver root arguments with
                    | Some({ Kind = MirPass(_, Look, _, _, passed) }) when lendsLocalStorage passed ->
                        // The whole argument place, through any sequencing snapshot.
                        boundaryPlace signature arguments root
                        |> Option.filter (fun lent -> changed |> List.exists (Relations.placeOverlaps lent))
                        |> Option.iter (fun lent ->
                            RecoveryProblem.setRule
                                recoveryProblem
                                { violation LentArgumentChanged (locationOf pointId) with
                                    SourceLocal = Some lent.Root }
                                "MIR066 a lent argument is also changed by the same call")
                    | _ -> ())

        // Every borrow created while one call's arguments are evaluated is live at the
        // call, as is every place the call lends. Inside one call they never meet as
        // loans, so two that overlap, where either is exclusive and at least one is a
        // borrow created in the arguments, are conflicting call authority. A created
        // borrow is a compiler-known view or a borrowing call's result (a borrow of the
        // places its result relation names); it reaches the argument through
        // aggregates, wrappers, sequencing temporaries and further borrowing calls.
        // One consumed by a nested call that returns no borrow has ended.
        let argumentAffineValue = affineValueFor blocks origins.Affine

        let rejectArgumentBorrows pointId (_, _, _, _, arguments: MirValue list) =
            // Sequencing temporaries are followed once each: a cyclic chain is malformed
            // MIR and fails closed instead of looping.
            let followed = HashSet<LocalId>()

            let capturedBorrows value =
                captureDependencies recovery origins value
                |> List.choose (function
                    | CapturedPlace(source, mode) -> Some(source, mode <> Look)
                    | CopiedCallablePlace _ -> None)

            let rec created (value: MirValue) =
                match compilerKnownLoan typeDefinitions value with
                | Some(operand, kinds, _) ->
                    match place [] operand with
                    | Some source ->
                        [ compilerKnownLoanSource argumentAffineValue value source, List.contains ExclusiveLoan kinds ]
                    | None -> created operand
                | None ->
                    match value.Kind with
                    | MirPass(_, _, _, _, nested)
                    | MirTransfer(_, _, nested)
                    | MirOpaquePack(_, nested)
                    | MirErasedPack(_, _, nested)
                    | MirFixedArrayRepeat(nested, _) -> created nested
                    | MirProduct(_, fields) -> fields |> List.collect (snd >> created)
                    | MirFixedArrayValue items
                    | MirSumCase(_, _, items) -> items |> List.collect created
                    // An argument sequenced into a temporary, or lent from a compiler
                    // temporary, is the value evaluated there.
                    | MirLoadLocal local when
                        Map.containsKey local origins.Snapshots
                        || Map.containsKey local origins.ArgumentTemporaries
                        ->
                        if followed.Add local then
                            Map.tryFind local origins.Snapshots
                            |> Option.defaultWith (fun () -> origins.ArgumentTemporaries[local])
                            |> created
                        else
                            RecoveryProblem.set recoveryProblem
                            <| Some "MIR061 cyclic argument sequencing temporary"

                            []
                    // A closure borrows each Look capture shared and each Change or
                    // Take capture exclusively for the call (BA2); one inside a call
                    // result that can hold a callable still does.
                    | MirClosedThunk _ -> capturedBorrows value
                    | _ ->
                        match resolvedCall value with
                        | Some((signature, _, relations, _, nestedArguments) as call) when
                            borrowsResult call || not (resultTransfers call).IsEmpty
                            ->
                            // The call's result borrows the argument places its lending
                            // relation names, exclusively for an ExclusiveBorrow, and
                            // carries what its transfer arguments created (BA1).
                            let results =
                                RelationDescriptor.lending signature relations
                                |> RelationDescriptor.relations
                                |> List.collect (function
                                    | ExclusiveBorrow({ Root = ResultRoot }, sources) ->
                                        sources |> List.map (fun source -> source, true)
                                    | SharedBorrow({ Root = ResultRoot }, sources)
                                    | BackedBy({ Root = ResultRoot }, sources) ->
                                        sources |> List.map (fun source -> source, false)
                                    | _ -> [])
                                |> List.choose (fun (source, exclusive) ->
                                    boundaryPlace signature nestedArguments source
                                    |> Option.map (fun place -> place, exclusive))
                                // One result: several facts about one source are one borrow.
                                |> List.groupBy fst
                                |> List.map (fun (place, facts) -> place, facts |> List.exists snd)

                            results @ (nestedArguments |> List.collect created)
                        | _ -> capturedBorrows value

            // A pass of a named place; a pass of a created borrow is counted above.
            let rec named (value: MirValue) =
                match value.Kind with
                | MirLoadLocal _ -> true
                | MirField(receiver, _) -> named receiver
                | _ -> false

            let lent (value: MirValue) =
                match value.Kind with
                | MirPass(_, mode, _, _, nested) when named nested ->
                    match place [] nested with
                    | Some source when mode = Change || MirParameterPassing.writeToken typeDefinitions nested.Type ->
                        [ source, true ]
                    | Some source when mode = Look && lendsLocalStorage nested -> [ source, false ]
                    | _ -> []
                | _ -> []

            let borrows = arguments |> List.collect created
            let places = arguments |> List.collect lent

            let conflict =
                borrows
                |> List.indexed
                |> List.tryPick (fun (index, (left, leftExclusive)) ->
                    (borrows |> List.skip (index + 1)) @ places
                    |> List.tryFind (fun (right, rightExclusive) ->
                        (leftExclusive || rightExclusive) && Relations.placeOverlaps left right)
                    |> Option.map (fun _ -> left))

            conflict
            |> Option.iter (fun source ->
                RecoveryProblem.setRule
                    recoveryProblem
                    { violation ArgumentBorrowConflict (locationOf pointId) with
                        SourceLocal = Some source.Root }
                    "MIR066 two arguments of one call borrow overlapping places and one of them writes")

        // A Look argument that carries a loan from before the call (a view or a
        // borrowing result held in a local, possibly captured by a closure literal)
        // meets a Change or Take argument of the loaned place: the callee would hold
        // the place exclusively while the carried borrow is live. The callee's access
        // summary does not matter, since the conflict is one of call authority. It is
        // the located SEM202 of a carried loan. The capture loans a stored closure
        // carries are carrier guards, which the solver reports itself, so they are
        // not carried loans here.
        // A closure literal's captured places are arguments of the call (BA2), whatever
        // mode passes the closure: a Look capture is a Look argument of the captured
        // place and a Change or Take capture a Change or Take argument of it. So one
        // closure that captures a place by Change beside a view of that place (the body
        // of Thread Scope, a `take` callable) meets its own carried loan here.
        let rejectCarriedArgumentLoans pointId (_, _, _, _, arguments: MirValue list) =
            let captures =
                arguments
                |> List.collect (captureDependencies recovery origins)
                |> List.choose (function
                    | CapturedPlace(source, mode) -> Some(source, mode)
                    | CopiedCallablePlace _ -> None)

            let changed =
                (arguments
                 |> List.collect (fun argument ->
                     match argument.Kind with
                     | MirPass(_, (Change | Take), _, _, nested) -> valuePlaces nested
                     | _ -> []))
                @ (captures |> List.filter (fun (_, mode) -> mode <> Look) |> List.map fst)

            let observed =
                (arguments
                 |> List.filter (fun argument ->
                     match argument.Kind with
                     | MirPass(_, Look, _, _, _) -> carriesImportedLoan argument
                     | _ -> false)
                 |> List.map valuePlaces)
                @ (captures
                   |> List.filter (fun (_, mode) -> mode = Look)
                   |> List.map (fun (source, _) -> [ source ]))

            if not changed.IsEmpty then
                observed
                |> List.tryPick (fun observed ->
                    issues
                    |> Seq.tryFind (fun (issue, carriers) ->
                        not (state.CarrierGuardIds.Contains issue.Loan)
                        && (carriers
                            |> Seq.exists (fun carrier -> observed |> List.exists (carries carrier)))
                        && (changed |> List.exists (Relations.placeOverlaps issue.Place)))
                    |> Option.map fst)
                |> Option.iter (fun issue ->
                    RecoveryProblem.setRule
                        recoveryProblem
                        { violation UnwitnessedBorrowConflict (locationOf pointId) with
                            SourceLocal = Some issue.Place.Root }
                        "MIR066 a Change or Take argument meets a loan another argument carries")

        fun pointId call ->
            rejectCarriedArgumentLoans pointId call
            rejectLentChange pointId call
            rejectArgumentBorrows pointId call
