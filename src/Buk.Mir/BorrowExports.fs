// What this file is:
// BorrowExports owns the verification of a function's exported boundary facts.
// What it does:
// Authenticates call boundary events, runs the argument rules at each call, re-infers the function's relations and compares them with the declared ones, and authenticates returned loans (local backing, Disjoint results, uncovered loans) and failure payloads.
// Why and how:
// What a function tells its callers must follow from its body (D3 module 9). verifyBoundaryExports moves whole in the coarse split, minus the argument rules; story 2 splits it (BA3 reviewed exception until then).
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

module internal BorrowExports =
    open MirFacts
    open BorrowModel
    open BorrowPlaces
    open BorrowCalls
    open BorrowAffine
    open BorrowRecovery
    open BorrowIssue

    // Export validation observes the collected/forwarded buffers in their current order.
    // It only writes the shared diagnostic cell; returned summaries cannot mint loans.
    let internal verifyBoundaryExports
        (origins: BorrowOriginFacts)
        (recovery: BorrowRecoveryFacts)
        (state: BorrowCollectedLoans)
        entries
        =
        let function' = recovery.Function
        let builtins = recovery.Builtins
        let mutableLocals = recovery.MutableLocals
        let importedFunctions = origins.Boundary.Calls.Imports
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let fixedArrays = origins.Boundary.FixedArrays
        let blocks = origins.Blocks
        let issues = state.Issues
        let disjointLoans = state.DisjointLoans
        let recoveryProblem = recovery.Problem
        let point block index = recovery.PointIds[(block, index)]
        let place = place typeDefinitions

        let violation = BorrowRecoveryFacts.violation recovery
        let locationOf = BorrowRecoveryFacts.locationOf recovery

        let appendPath typeId names place' =
            appendProjections typeDefinitions typeId names place'.Projections
            |> Option.map (fun projections ->
                { place' with
                    Projections = projections })

        let boundaryPlace = boundaryPlace origins

        let canCarryBorrow _ typeId =
            typeId = builtins.StringView || recovery.BorrowTypes.Contains typeId

        let carriesImportedLoan = carriesImportedLoan recovery issues
        let directCall = directCall origins.Boundary
        let resolvedCall = resolvedCall origins
        let terminatorCall = terminatorCall origins.Boundary
        let staticBoundary = staticBoundary origins
        let valuePlaces = valuePlaces typeDefinitions

        let functionBoundaryPlace boundary =
            BoundarySignature.item function'.HasReceiver boundary function'.Parameters
            |> Option.bind (fun parameter ->
                appendPath
                    parameter.Type
                    boundary.Path
                    { Root = parameter.LocalId
                      Projections = [] })

        let fieldNames =
            typeDefinitions
            |> Map.values
            |> Seq.collect (fun definition -> definition.Fields @ (definition.Cases |> List.collect _.Fields))
            |> Seq.map (fun field -> field.FieldId, field.Name)
            |> Map.ofSeq

        let caseDefinitions =
            typeDefinitions
            |> Map.values
            |> Seq.collect _.Cases
            |> Seq.map (fun case -> case.CaseId, case)
            |> Map.ofSeq

        let projectionNames =
            fun projections ->
                projections
                |> List.fold
                    (fun path projection ->
                        path
                        |> Option.bind (fun values ->
                            match projection with
                            | FieldProjection field ->
                                Map.tryFind field fieldNames |> Option.map (fun name -> values @ [ name ])
                            | CaseFieldProjection(case, field) ->
                                Option.map2
                                    (fun caseName fieldName -> values @ [ caseName; fieldName ])
                                    (Map.tryFind case caseDefinitions |> Option.map _.Name)
                                    (Map.tryFind field fieldNames)
                            | IndexProjection _
                            | RangeProjection _
                            | AffineIndexProjection _
                            | AffineRangeProjection _ -> Some values))
                    (Some [])

        let mutable callerOrigins =
            function'.Parameters
            |> List.indexed
            |> List.map (fun (index, parameter) ->
                parameter.LocalId,
                { Root = BoundarySignature.indexRoot function'.HasReceiver index
                  Path = [] })
            |> Map.ofList

        let callerBoundary (source: Place) =
            Map.tryFind source.Root callerOrigins
            |> Option.bind (fun boundary ->
                projectionNames source.Projections
                |> Option.map (fun path ->
                    { boundary with
                        Path = boundary.Path @ path }))

        let mutable callerOriginsChanged = true

        while callerOriginsChanged do
            callerOriginsChanged <- false

            for _, _, instruction, _ in entries do
                match instruction with
                | Some(MirSnapshotLocal(local, value))
                | Some(MirStoreLocal(local, value)) when
                    not (mutableLocals.Contains local) && not (Map.containsKey local callerOrigins)
                    ->
                    match place [] value |> Option.bind callerBoundary with
                    | Some boundary ->
                        callerOrigins <- Map.add local boundary callerOrigins
                        callerOriginsChanged <- true
                    | None -> ()
                | _ -> ()

        let rebaseEvent event boundary =
            match event with
            | NextChange _ -> NextChange boundary
            | Reset _ -> Reset boundary
            | Rewind _ -> Rewind boundary
            | Release _ -> Release boundary

        let exportsEvent boundary event =
            let expected = rebaseEvent event boundary

            RelationDescriptor.relations function'.Relations
            |> List.contains (InvalidatedBy(boundary, expected))

        let authenticateCallEvents pointId ((signature: BoundarySignature), _, relations, _, arguments) =
            RelationDescriptor.relations relations
            |> List.iter (function
                | InvalidatedBy(target, event) when target = eventPlace event ->
                    boundaryPlace signature arguments target
                    |> Option.bind callerBoundary
                    |> Option.iter (fun boundary ->
                        if not (exportsEvent boundary event) then
                            RecoveryProblem.setRule
                                recoveryProblem
                                (violation UninferredBoundaryEvent (locationOf pointId))
                                "MIR064 boundary event effect was not exported")
                | _ -> ())

        // The argument rules of each call (MIR066, BorrowArguments), built once for this function.
        let checkArguments = BorrowArguments.checker origins recovery state

        // A created-borrow conflict (SEM125) is recorded after a carried one and wins.
        let checkCall pointId call =
            authenticateCallEvents pointId call
            checkArguments pointId call

        for pointId, _, instruction, roots in entries do
            roots
            |> List.collect values
            |> List.iter (fun value -> directCall value |> Option.iter (checkCall pointId))

            if instruction.IsNone then
                blocks
                |> Map.values
                |> Seq.tryFind (fun block -> point block.Id block.Instructions.Length = pointId)
                |> Option.bind (fun block -> terminatorCall block.Terminator)
                |> Option.iter (checkCall pointId)

        let returned =
            function'.Blocks
            |> List.choose (fun block ->
                match block.Terminator with
                | Some(MirReturn value) -> Some value
                | _ -> None)

        if canCarryBorrow Set.empty function'.ResultType && not returned.IsEmpty then
            let foreignTarget target =
                Map.tryFind target importedFunctions
                |> Option.exists (fun callee -> callee.Ffi.IsSome)

            let isForeignCall (value: MirValue) =
                match value.Kind with
                | MirCall(target, _) -> foreignTarget target
                | MirInvokeSuccess predecessor ->
                    Map.tryFind predecessor blocks
                    |> Option.exists (fun block ->
                        match block.Terminator with
                        | Some(MirInvoke(target, _, _, _))
                        | Some(MirInvokeNoPanic(target, _, _))
                        | Some(MirInvokePanic(target, _, _, _))
                        | Some(MirInvokeFailurePanic(target, _, _, _, _)) -> foreignTarget target
                        | _ -> false)
                | _ -> false

            match
                MirRelationInference.infer
                    builtins
                    typeDefinitions
                    fixedArrays
                    mutableLocals
                    (fun value ->
                        resolvedCall value
                        |> Option.map (fun ((signature: BoundarySignature), resultType, relations, _, arguments) ->
                            signature, resultType, relations, arguments, isForeignCall value))
                    false
                    function'
            with
            | None ->
                RecoveryProblem.set recoveryProblem
                <| Some
                    $"MIR062 invalid inferred relation summary in function#{FunctionId.value function'.FunctionId}: inference failed"
            | Some inferred ->
                // Retention is checked store by store (rejectUnretainedStore in
                // forwardLoans); the result relations are compared here.
                let declared =
                    RelationDescriptor.relations function'.Relations
                    |> List.filter (RelationDescriptor.isRetention >> not)

                let covers broader narrower =
                    broader.Root = narrower.Root
                    && broader.Path.Length <= narrower.Path.Length
                    && List.take broader.Path.Length narrower.Path = broader.Path

                let preciseSource boundary =
                    BoundarySignature.item function'.HasReceiver boundary function'.Parameters
                    |> Option.bind (fun parameter -> Map.tryFind parameter.Type typeDefinitions)
                    |> Option.exists (fun definition ->
                        definition.Kind = MirViewStruct || MirFacts.isViewDescriptor definition.Kind)

                let authenticatesSource candidate source =
                    candidate = source || (not (preciseSource candidate) && covers candidate source)

                let authenticated =
                    inferred
                    |> List.forall (fun relation ->
                        match relation with
                        | Owned _ -> true
                        | _ ->
                            declared
                            |> List.exists (function
                                | SharedBorrow(target, declared) ->
                                    match relation with
                                    | SharedBorrow(inferredTarget, inferredSources) ->
                                        covers target inferredTarget
                                        && (inferredSources
                                            |> List.forall (fun source ->
                                                declared
                                                |> List.exists (fun candidate -> authenticatesSource candidate source)))
                                    | _ -> false
                                // A declared exclusive source list is an upper bound (RE1); it also covers
                                // an inferred shared borrow, whose callers it loans more strongly.
                                | ExclusiveBorrow(target, declared) ->
                                    match relation with
                                    | ExclusiveBorrow(inferredTarget, inferredSources)
                                    | SharedBorrow(inferredTarget, inferredSources) ->
                                        covers target inferredTarget
                                        && (inferredSources
                                            |> List.forall (fun source ->
                                                declared
                                                |> List.exists (fun candidate -> authenticatesSource candidate source)))
                                    | _ -> false
                                | BackedBy(target, declared) ->
                                    match relation with
                                    | BackedBy(inferredTarget, inferredSources) ->
                                        covers target inferredTarget
                                        && (inferredSources
                                            |> List.forall (fun source ->
                                                declared
                                                |> List.exists (fun candidate -> authenticatesSource candidate source)))
                                    | _ -> false
                                | _ -> false))

                if not declared.IsEmpty && not authenticated then
                    let weakensSource =
                        inferred
                        |> List.exists (function
                            | SharedBorrow(_, sources)
                            | BackedBy(_, sources) ->
                                declared
                                |> List.exists (function
                                    | SharedBorrow(_, candidates)
                                    | BackedBy(_, candidates) ->
                                        sources
                                        |> List.exists (fun source ->
                                            candidates
                                            |> List.exists (fun candidate ->
                                                preciseSource candidate
                                                && candidate <> source
                                                && covers candidate source))
                                    | _ -> false)
                            | ExclusiveBorrow(_, sources) ->
                                declared
                                |> List.exists (function
                                    | ExclusiveBorrow(_, candidates) ->
                                        sources
                                        |> List.exists (fun source ->
                                            candidates
                                            |> List.exists (fun candidate ->
                                                preciseSource candidate
                                                && candidate <> source
                                                && covers candidate source))
                                    | _ -> false)
                            | _ -> false)

                    RecoveryProblem.set recoveryProblem
                    <| Some(
                        if weakensSource then
                            "MIR061 forwarded relation cannot weaken its source loan"
                        else
                            $"MIR062 invalid inferred relation summary in function#{FunctionId.value function'.FunctionId}: inferred={inferred}; declared={declared}"
                    )

        if
            recoveryProblem.Problem.IsNone
            && RelationDescriptor.hasOverlappingExclusiveWithoutDisjoint function'.Relations
        then
            RecoveryProblem.set recoveryProblem
            <| Some "MIR062 overlapping exclusive results lack Disjoint"

        let rec returnedPlaces path (value: MirValue) =
            match path, value.Kind with
            | [], _ -> valuePlaces value
            | _, MirLoadLocal local -> appendPath value.Type path { Root = local; Projections = [] } |> Option.toList
            | name :: rest, MirProduct(_, fields) ->
                fields
                |> List.tryPick (fun (field, nested) ->
                    if Map.tryFind field fieldNames = Some name then
                        Some(returnedPlaces rest nested)
                    else
                        None)
                |> Option.defaultValue []
            | caseName :: rest, MirSumCase(_, caseId, values) ->
                match Map.tryFind caseId caseDefinitions with
                | Some case when case.Name = caseName && case.Fields.Length = 1 ->
                    let rest =
                        match rest with
                        | fieldName :: fieldRest when fieldName = case.Fields.Head.Name -> fieldRest
                        | _ -> rest

                    values
                    |> List.tryHead
                    |> Option.map (returnedPlaces rest)
                    |> Option.defaultValue []
                | Some case when case.Name = caseName ->
                    match rest with
                    | fieldName :: fieldRest ->
                        List.zip case.Fields values
                        |> List.tryPick (fun (field, nested) ->
                            if field.Name = fieldName then
                                Some(returnedPlaces fieldRest nested)
                            else
                                None)
                        |> Option.defaultValue []
                    | [] -> valuePlaces value
                | _ -> []
            | _ ->
                place [] value
                |> Option.bind (appendPath value.Type path)
                |> Option.map List.singleton
                |> Option.defaultValue []

        // A loan of a caller place is covered by a boundary source that names it. A
        // reborrow of a local view (a split half, an exclusive subslice or another
        // view of the view: a loan of a carrier or of elements within it) borrows
        // what that carrier holds: it is covered when every lifetime loan the
        // carrier holds is.
        let reborrowedCarrier (place: Place) (carrier: Place) =
            carrier.Root = place.Root
            && startsWith carrier.Projections place.Projections
            && place.Projections
               |> List.skip carrier.Projections.Length
               |> List.forall (function
                   | IndexProjection _
                   | RangeProjection _
                   | AffineIndexProjection _
                   | AffineRangeProjection _ -> true
                   | FieldProjection _
                   | CaseFieldProjection _ -> false)

        let rec placeCovered visited boundary (place: Place) =
            let covers broader narrower =
                broader.Root = narrower.Root
                && broader.Path.Length <= narrower.Path.Length
                && List.take broader.Path.Length narrower.Path = broader.Path

            match callerBoundary place with
            | Some actual -> boundary = actual || covers boundary actual
            | None ->
                functionBoundaryPlace boundary
                |> Option.exists (fun declared ->
                    declared = place
                    || (declared.Root = place.Root
                        && declared.Projections.Length <= place.Projections.Length
                        && List.take declared.Projections.Length place.Projections = declared.Projections))
                || (not (Set.contains place.Root visited)
                    && (let carried =
                            issues
                            |> Seq.filter (fun (carriedIssue, carriers) ->
                                (carriedIssue.Kind = ExclusiveLoan
                                 || carriedIssue.Kind = SharedLoan
                                 || carriedIssue.Kind = BackingLoan)
                                && not (state.CarrierGuardIds.Contains carriedIssue.Loan)
                                && carriers |> Seq.exists (reborrowedCarrier place))
                            |> Seq.map (fst >> _.Place)
                            |> Seq.toList

                        not carried.IsEmpty
                        && carried |> List.forall (placeCovered (Set.add place.Root visited) boundary)))

        let authenticatesReturnedLoan returnedValue carrier (issue: LoanIssue) =

            let sourceCovered boundary =
                placeCovered Set.empty boundary issue.Place

            let targetCovered target =
                returnedPlaces target.Path returnedValue |> List.exists (carries carrier)
                || (target.Path.IsEmpty
                    && (resolvedCall returnedValue |> Option.exists borrowsResult)
                    && (valuePlaces returnedValue |> List.exists (carries carrier)))

            (RelationDescriptor.lending (functionSignature function') function'.Relations
             |> RelationDescriptor.relations
             |> List.exists (function
                 | SharedBorrow(({ Root = ResultRoot } as target), sources) when
                     issue.Kind = SharedLoan || issue.Kind = ExclusiveLoan
                     ->
                     targetCovered target && List.exists sourceCovered sources
                 | BackedBy(({ Root = ResultRoot } as target), sources) when issue.Kind = BackingLoan ->
                     targetCovered target && List.exists sourceCovered sources
                 // Each return path's loan lies within the listed upper bound (RE1); an
                 // exclusive contract also authorizes a shared loan of a listed source.
                 | ExclusiveBorrow(({ Root = ResultRoot } as target), sources) when
                     issue.Kind = ExclusiveLoan || issue.Kind = SharedLoan
                     ->
                     targetCovered target && List.exists sourceCovered sources
                 | InvalidatedBy(({ Root = ResultRoot } as target), NextChange source) when
                     issue.Kind = InvalidationLoan
                     ->
                     targetCovered target && sourceCovered source
                 | InvalidatedBy(({ Root = ResultRoot } as target), event) when issue.Kind = invalidationLoanKind event ->
                     targetCovered target && sourceCovered (eventPlace event)
                 | RetainedUntil(({ Root = ResultRoot } as target), event) when issue.Kind = retentionLoanKind event ->
                     targetCovered target && sourceCovered (eventPlace event)
                 | GenerationBound(({ Root = ResultRoot } as target), source) when issue.Kind = GenerationBoundLoan ->
                     targetCovered target && sourceCovered source
                 | _ -> false))

        let graph =
            graphFor recovery.Boundary recovery.FunctionPoints recovery.Graphs function'

        // A Take parameter's storage dies with the callee: a result backed by it
        // escapes, although its supplied value's dependencies may transfer (BA1).
        let isLocalSource (source: Place) =
            function'.Parameters
            |> List.exists (fun parameter -> parameter.LocalId = source.Root && parameter.Mode <> Take)
            |> not

        // Whether a returned or failed value is backed by one of this function's own
        // locals: None when it is not, Some witness when it is, the witness naming
        // the first such local found. The scan follows recovered origins:
        // compiler-known views to their operand, borrowing calls to the arguments
        // their result relations name, loads to their immutable initializer and
        // borrow-capable aggregates to their borrow-capable children. A value it
        // cannot classify (the final case) counts as local backing: rejecting an
        // unproven origin is sound, accepting it is not. `visited` holds the values
        // on the current path, so a cyclic initializer chain stops there (again
        // counted as local backing); every step is charged to the MIR work limit.
        let backedByLocal at (source: MirValue) : LocalId option option =
            let mutable work = 0

            let rec scan visited (source: MirValue) : LocalId option option =
                work <- work + 1

                if work > QueryLimits.defaults.MaxMirWork then
                    RecoveryProblem.set recoveryProblem
                    <| Some "MIR061 local escape recovery exceeds the bounded work limit"

                    Some None
                elif Set.contains source visited then
                    Some None
                else
                    let visited = Set.add source visited

                    let recovered =
                        recoverBorrowValues
                            recovery
                            (fun _ -> false)
                            (Set.singleton function'.FunctionId)
                            graph
                            at
                            at
                            source
                        |> List.map (fun (origin, _, _, _) -> origin)

                    let recoveredOrigins = if recovered.IsEmpty then [ source ] else recovered

                    recoveredOrigins
                    |> List.tryPick (fun origin ->
                        match compilerKnownLoan typeDefinitions origin with
                        | Some(operand, _, _) -> scan visited operand
                        | None ->
                            match resolvedCall origin with
                            | Some(signature, _, relations, _, arguments) ->
                                let sources =
                                    RelationDescriptor.relations relations
                                    |> List.collect (function
                                        | SharedBorrow({ Root = ResultRoot }, sources)
                                        | BackedBy({ Root = ResultRoot }, sources) -> sources
                                        | ExclusiveBorrow({ Root = ResultRoot }, sources) -> sources
                                        | _ -> [])

                                if sources.IsEmpty then
                                    if canCarryBorrow Set.empty origin.Type then
                                        None
                                    else
                                        Some None
                                else
                                    sources
                                    |> List.tryPick (fun boundary ->
                                        if staticBoundary signature arguments boundary then
                                            None
                                        else
                                            match BoundarySignature.item signature.HasReceiver boundary arguments with
                                            | Some argument -> scan visited argument
                                            | None -> Some None)
                            | None ->
                                match origin.Kind, place [] origin with
                                | _ when MirValue.isStaticConstant origin -> None
                                | MirPass(_, _, _, _, passed), _ -> scan visited passed
                                | MirLoadLocal local, Some _ when
                                    canCarryBorrow Set.empty origin.Type || Map.containsKey local origins.Snapshots
                                    ->
                                    match Map.tryFind local origins.Initializers with
                                    | Some initializer when initializer <> origin -> scan visited initializer
                                    | _ -> None
                                | _, Some source when isLocalSource source -> Some(Some source.Root)
                                | _, Some _ -> None
                                | _ when canCarryBorrow Set.empty origin.Type ->
                                    MirValue.children origin
                                    |> List.filter (fun child -> canCarryBorrow Set.empty child.Type)
                                    |> List.tryPick (scan visited)
                                | _ -> Some None)

            scan Set.empty source

        for block in function'.Blocks do
            match block.Terminator with
            | Some(MirReturn value) ->
                let at = Some(point block.Id block.Instructions.Length)

                if canCarryBorrow Set.empty function'.ResultType then
                    match backedByLocal at value with
                    | Some sourceLocal ->
                        RecoveryProblem.setRule
                            recoveryProblem
                            { violation BorrowedResultEscape (Some(block.Id, block.Instructions.Length)) with
                                SourceLocal = sourceLocal }
                            "MIR061 returned borrow is backed by a callee local"
                    | None -> ()

                let returned = valuePlaces value

                let exclusiveLoans target =
                    let targetPlaces = returnedPlaces target.Path value

                    [ for issue, carriers in issues do
                          if issue.Kind = ExclusiveLoan then
                              for carrier in carriers do
                                  if
                                      targetPlaces |> List.exists (carries carrier)
                                      && authenticatesReturnedLoan value carrier issue
                                  then
                                      yield issue.Loan, issue.Place ]
                    |> List.distinct

                let disjointAuthenticated left right =
                    exclusiveLoans left
                    |> List.exists (fun (leftLoan, leftPlace) ->
                        exclusiveLoans right
                        |> List.exists (fun (rightLoan, rightPlace) ->
                            leftLoan <> rightLoan
                            && (not (Relations.placeOverlaps leftPlace rightPlace)
                                || (disjointLoans
                                    |> Seq.exists (fun (first, second) ->
                                        (first = leftLoan && second = rightLoan)
                                        || (first = rightLoan && second = leftLoan))))))

                let forgedDisjoint =
                    RelationDescriptor.relations function'.Relations
                    |> List.exists (function
                        | Disjoint(({ Root = ResultRoot } as left), ({ Root = ResultRoot } as right)) ->
                            not (disjointAuthenticated left right)
                        | _ -> false)

                let unauthenticated =
                    issues
                    |> Seq.tryPick (fun (issue, carriers) ->
                        carriers
                        |> Seq.tryFind (fun carrier ->
                            returned |> List.exists (carries carrier)
                            && not (authenticatesReturnedLoan value carrier issue))
                        |> Option.map (fun carrier -> issue, carrier))

                match forgedDisjoint, unauthenticated with
                | true, _ ->
                    RecoveryProblem.set recoveryProblem
                    <| Some "MIR061 declared Disjoint is not produced by distinct exclusive loans"
                | false, Some(issue, carrier) ->
                    RecoveryProblem.setRule
                        recoveryProblem
                        (violation BorrowedResultEscape (Some(block.Id, block.Instructions.Length)))
                        $"MIR061 borrowed result cannot escape without an authenticated relation in function#{FunctionId.value function'.FunctionId}: {issue.Kind} {issue.Place} via {carrier}; declared={RelationDescriptor.relations function'.Relations}"
                | false, None -> ()
            | Some(MirFail value) when canCarryBorrow Set.empty value.Type ->
                // Failure has no result-relation slot. Recover the actual backing
                // at this exit as well as imported loan carriers: packing an entry
                // view into an error must not erase its call-only lifetime.
                let at = Some(point block.Id block.Instructions.Length)

                let sources =
                    recoverBorrowValues
                        recovery
                        (fun _ -> false)
                        (Set.singleton function'.FunctionId)
                        (graphFor recovery.Boundary recovery.FunctionPoints recovery.Graphs function')
                        at
                        at
                        value

                let retainsBacking =
                    sources
                    |> List.exists (fun (source, _, selection, _) ->
                        compilerKnownLoan typeDefinitions source |> Option.isSome
                        || (place [] source
                            |> Option.exists (fun sourcePlace ->
                                function'.Parameters
                                |> List.exists (fun parameter ->
                                    parameter.LocalId = sourcePlace.Root
                                    && (typeAtPlace
                                            typeDefinitions
                                            fixedArrays
                                            parameter.Type
                                            (sourcePlace.Projections @ selection)
                                        |> Option.exists (canCarryBorrow Set.empty))))))

                let escape = backedByLocal at value

                if escape.IsSome || retainsBacking || carriesImportedLoan value then
                    RecoveryProblem.setRule
                        recoveryProblem
                        { violation BorrowedResultEscape (Some(block.Id, block.Instructions.Length)) with
                            SourceLocal = Option.flatten escape }
                        "MIR061 borrowed failure cannot escape without an authenticated relation"
            | _ -> ()
