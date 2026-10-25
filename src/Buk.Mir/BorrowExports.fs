// What this file is:
// BorrowExports owns the verification of a function's exported boundary facts.
// What it does:
// Authenticates call boundary events, runs the argument rules at each call, re-infers the function's relations and compares them with the declared ones, and authenticates returned loans (local backing, Disjoint results, uncovered loans) and failure payloads.
// Why and how:
// What a function tells its callers must follow from its body (D3 module 9). verifyBoundaryExports runs its stages in order over one ExportContext (BORROW-SPLIT-002): call boundary events and argument rules, the result-contract comparison, and the authentication of each return and failure exit.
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

    // Whether a boundary place covers another: the same root and a prefix of its path.
    let private coversPlace broader narrower =
        broader.Root = narrower.Root
        && broader.Path.Length <= narrower.Path.Length
        && List.take broader.Path.Length narrower.Path = broader.Path

    // A parameter of a view-struct or view-descriptor type is its own precise source: a
    // stated source on it covers only itself, never a path below it.
    let private preciseSource typeDefinitions (function': MirFunction) boundary =
        BoundarySignature.item function'.HasReceiver boundary function'.Parameters
        |> Option.bind (fun parameter -> Map.tryFind parameter.Type typeDefinitions)
        |> Option.exists (fun (definition: MirTypeDefinition) ->
            definition.Kind = MirViewStruct || MirFacts.isViewDescriptor definition.Kind)

    /// Whether stated result facts (`declared`, without retention) cover the result facts
    /// inferred from a body: each inferred borrow or backing is listed, with an upper-bound
    /// source list (RE1), and an owned result needs no listing. The export check's rule
    /// for a stated contract; P3 adopts a conformance member's slot contract by it.
    let internal statedCovers typeDefinitions (function': MirFunction) declared inferred =
        let authenticatesSource candidate source =
            candidate = source
            || (not (preciseSource typeDefinitions function' candidate)
                && coversPlace candidate source)

        // A whole Take parameter named by `backed_by` is a transfer source (BA1): it composes
        // every dependency of the supplied value, its view-struct fields' included, so it
        // covers a backing the body reaches through one of its fields.
        let transferSource candidate =
            candidate.Path.IsEmpty
            && (BoundarySignature.item function'.HasReceiver candidate function'.Parameters
                |> Option.exists (fun parameter -> parameter.Mode = Take))

        let coveredBy authenticates targetCovered inferredSources sources =
            targetCovered
            && (inferredSources
                |> List.forall (fun source -> sources |> List.exists (fun candidate -> authenticates candidate source)))

        let covered = coveredBy authenticatesSource

        let backedCovered =
            coveredBy (fun candidate source ->
                authenticatesSource candidate source
                || (transferSource candidate && coversPlace candidate source))

        inferred
        |> List.forall (fun relation ->
            match relation with
            | Owned _ -> true
            | _ ->
                declared
                |> List.exists (fun stated ->
                    match stated, relation with
                    | SharedBorrow(target, sources), SharedBorrow(inferredTarget, inferredSources) ->
                        covered (coversPlace target inferredTarget) inferredSources sources
                    // A declared exclusive source list is an upper bound (RE1); it also
                    // covers an inferred shared borrow, whose callers it loans more strongly.
                    | ExclusiveBorrow(target, sources), ExclusiveBorrow(inferredTarget, inferredSources)
                    | ExclusiveBorrow(target, sources), SharedBorrow(inferredTarget, inferredSources) ->
                        covered (coversPlace target inferredTarget) inferredSources sources
                    | BackedBy(target, sources), BackedBy(inferredTarget, inferredSources) ->
                        backedCovered (coversPlace target inferredTarget) inferredSources sources
                    // FN2: a prior payload is covered by the identical atom, or by an
                    // exclusive borrow of its token, whose callers keep everything the
                    // token carries live, its payload's dependencies included.
                    | PriorBackedBy(target, source), PriorBackedBy(inferredTarget, inferredSource) ->
                        target = inferredTarget && source = inferredSource
                    | ExclusiveBorrow(target, sources), PriorBackedBy(inferredTarget, inferredSource) ->
                        covered (coversPlace target inferredTarget) [ inferredSource ] sources
                    | _ -> false))

    /// One function's export verification: the relation catalog and contract state it
    /// is checked against, its facts, and the caller boundary each immutable local
    /// that copies a parameter place stands for.
    exception private ExportInferenceExhausted

    type private ExportContext =
        { Catalog: RelationInferenceCatalog
          ContractState: ContractState option
          Template: bool
          // A template's application (P3c): its contract is its template's completed at its
          // substitution, so a return outside it is the source program's (SEM358 at the
          // template's return), never an invariant failure.
          Application: bool
          // A body reached only as a closure (MirFacts.closureCaptureParameters): every caller
          // reads its callable type's contract through the caller default (BP-R105), never as
          // exact, so the BP-R111 comparison of a stated allocation-backed result skips it.
          ClosureOnly: bool
          Origins: BorrowOriginFacts
          Recovery: BorrowRecoveryFacts
          State: BorrowCollectedLoans
          Entries: (PointId * PointId option * MirInstruction option * MirValue list) list
          Retentions: CallRetention list
          CallerOrigins: Map<LocalId, BoundaryPlace> }

    let private canCarryBorrow (recovery: BorrowRecoveryFacts) (_: Set<TypeId>) typeId = canCarryView recovery typeId

    let private appendPath typeDefinitions typeId names (place': Place) =
        appendProjections typeDefinitions typeId names place'.Projections
        |> Option.map (fun projections ->
            { place' with
                Projections = projections })

    // Built once per verification from the same TypeDefinitions (BoundaryLoanProgram).
    let private projectionNames (catalog: RelationInferenceCatalog) projections =
        let fieldNames = catalog.FieldNames
        let caseDefinitions = catalog.Cases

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

    let private callerBoundaryIn catalog (callerOrigins: Map<LocalId, BoundaryPlace>) (source: Place) =
        Map.tryFind source.Root callerOrigins
        |> Option.bind (fun boundary ->
            projectionNames catalog source.Projections
            |> Option.map (fun path ->
                { boundary with
                    Path = boundary.Path @ path }))

    // Each parameter is its own caller origin; an immutable local stored from a
    // place under a caller origin stands for that origin's path, to a fixpoint.
    let private callerOriginsOf
        catalog
        (origins: BorrowOriginFacts)
        (isMutable: LocalId -> bool)
        (function': MirFunction)
        (instructions: MirInstruction list)
        =
        let place = place origins.Boundary.Calls.Definitions

        let mutable callerOrigins =
            function'.Parameters
            |> List.indexed
            |> List.map (fun (index, parameter) ->
                parameter.LocalId,
                { Root = BoundarySignature.indexRoot function'.HasReceiver index
                  Path = [] })
            |> Map.ofList

        let mutable callerOriginsChanged = true

        while callerOriginsChanged do
            callerOriginsChanged <- false

            for instruction in instructions do
                match instruction with
                | MirSnapshotLocal(local, value)
                | MirInitializeLocal(local, value)
                | MirStoreLocal(local, value) when not (isMutable local) && not (Map.containsKey local callerOrigins) ->
                    match place [] value |> Option.bind (callerBoundaryIn catalog callerOrigins) with
                    | Some boundary ->
                        callerOrigins <- Map.add local boundary callerOrigins
                        callerOriginsChanged <- true
                    | None -> ()
                | _ -> ()

        callerOrigins

    let private callerOrigins catalog (origins: BorrowOriginFacts) (recovery: BorrowRecoveryFacts) entries =
        entries
        |> List.choose (fun (_, _, instruction, _) -> instruction)
        |> callerOriginsOf catalog origins recovery.MutableLocals.Contains recovery.Function

    let private callerBoundary (context: ExportContext) (source: Place) =
        callerBoundaryIn context.Catalog context.CallerOrigins source

    let private rebaseEvent event boundary =
        match event with
        | NextChange _ -> NextChange boundary
        | Reset _ -> Reset boundary
        | Rewind _ -> Rewind boundary
        | Release _ -> Release boundary

    // The parameter invalidation events one call causes on its caller's boundary (DG2,
    // DIAG-003 item 12): each callee event `InvalidatedBy(t, e(t))` whose target argument
    // names one caller boundary place `b`, as `InvalidatedBy(b, e(b))`. The one reading of
    // a call's events: the export check authenticates each against the function's contract
    // (authenticateCallEvents), and the summary scheduler infers a body-bearing contract
    // from them (inferredEvents).
    let private callBoundaryEvents
        catalog
        origins
        callerOrigins
        ((signature: BoundarySignature), _, relations, _, arguments)
        =
        RelationDescriptor.relations relations
        |> List.choose (function
            | InvalidatedBy(target, event) when target = eventPlace event ->
                boundaryPlace origins signature arguments target
                |> Option.bind (callerBoundaryIn catalog callerOrigins)
                |> Option.map (fun boundary -> InvalidatedBy(boundary, rebaseEvent event boundary))
            | _ -> None)

    /// The parameter invalidation events a body's calls cause (DG2), as the
    /// `InvalidatedBy(p, e(p))` facts its inferred contract states: every call value of
    /// every instruction and terminator, read through `origins`' call readings. An event
    /// only adds an access where the function is called, so the set is monotone in the
    /// callee contracts the summary scheduler's fixed point reads.
    let internal inferredEvents
        catalog
        (origins: BorrowOriginFacts)
        (isMutable: LocalId -> bool)
        (function': MirFunction)
        =
        let instructions = function'.Blocks |> List.collect _.Instructions

        let events =
            callBoundaryEvents catalog origins (callerOriginsOf catalog origins isMutable function' instructions)

        [ for block in function'.Blocks do
              for instruction in block.Instructions do
                  for value in MirInstruction.values instruction |> List.collect values do
                      yield! directCall origins.Boundary value |> Option.map events |> Option.defaultValue []

              for value in MirTerminator.blockValues block.Terminator |> List.collect values do
                  yield! directCall origins.Boundary value |> Option.map events |> Option.defaultValue []

              yield!
                  terminatorCall origins.Boundary block.Terminator
                  |> Option.map events
                  |> Option.defaultValue [] ]
        |> List.distinct

    let private authenticateCallEvents (context: ExportContext) pointId call =
        let recovery = context.Recovery
        let violation = BorrowRecoveryFacts.violation recovery
        let locationOf = BorrowRecoveryFacts.locationOf recovery
        let exported = RelationDescriptor.relations recovery.Function.Relations

        callBoundaryEvents context.Catalog context.Origins context.CallerOrigins call
        |> List.iter (fun event ->
            if not (List.contains event exported) then
                RecoveryProblem.setRule
                    recovery.Problem
                    (violation UninferredBoundaryEvent (locationOf pointId))
                    "MIR064 boundary event effect was not exported")

    let private checkCallBoundaries (context: ExportContext) =
        let origins = context.Origins
        let recovery = context.Recovery

        let terminators =
            (graphFor origins.Boundary recovery.Graphs recovery.Function).Terminators

        let directCall = directCall origins.Boundary
        let terminatorCall = terminatorCall origins.Boundary
        // The argument rules of each call (MIR066, BorrowArguments), built once for this function.
        let checkArguments =
            BorrowArguments.checker origins recovery context.State context.Retentions

        // The one argument rule (SEM125) is checked after the call's boundary events.
        let checkCall pointId call =
            authenticateCallEvents context pointId call
            checkArguments pointId call

        // A MutView write lends its receiver as a call lends a Look argument (A13).
        let checkViewWrite = BorrowArguments.viewWriteChecker origins recovery context.State

        for pointId, _, instruction, roots in context.Entries do
            roots
            |> List.collect values
            |> List.iter (fun value -> directCall value |> Option.iter (checkCall pointId))

            for receiver, incoming in roots |> List.collect MirOperation.payloadWrites do
                checkViewWrite pointId receiver incoming

            instruction
            |> Option.bind MirInstruction.viewPayloadStore
            |> Option.iter (fun (local, incoming) ->
                Map.tryFind local context.State.LocalTypes
                |> Option.iter (fun typeId ->
                    checkViewWrite
                        pointId
                        { Kind = MirLoadLocal local
                          Type = typeId }
                        incoming))

            if instruction.IsNone then
                DenseMap.tryFind pointId terminators
                |> Option.bind terminatorCall
                |> Option.iter (checkCall pointId)

    // A body infers its contract against the admitted contracts (P6): only the
    // returns (or, with `failure`, the fail exits) in `live` are read, so a failing exit can
    // be named. Its recursive point
    // readers charge the bounded MIR work limit; exhaustion rejects the body (MIR061)
    // rather than publishing a partial reading.
    let private inferReturning (context: ExportContext) (failure: bool) (live: BlockId -> bool) =
        let origins = context.Origins
        let recovery = context.Recovery
        let function' = recovery.Function
        let work = ref 0

        let checkWork () =
            work.Value <- work.Value + 1

            if work.Value > QueryLimits.defaults.MaxMirWork then
                raise ExportInferenceExhausted

        // Decision FR1: the failure payload's facts are read at the fail exits by the same
        // inference (MirRelationInference FailureExit), result-shaped.
        let infer =
            if failure then
                MirRelationInference.inferFailureFactsWithCatalogAndOwnerBacking
            else
                fun checkWork catalog builtins typeDefinitions fixedArrays resolveCall resolveOwnerBacking recovery ->
                    MirRelationInference.inferWithCatalogAndOwnerBacking
                        checkWork
                        catalog
                        builtins
                        typeDefinitions
                        fixedArrays
                        resolveCall
                        resolveOwnerBacking
                        recovery
                        false

        try
            infer
                checkWork
                context.Catalog
                recovery.Builtins
                origins.Boundary.Calls.Definitions
                origins.Boundary.FixedArrays
                (inferenceCall origins)
                (BorrowCalls.initializerStorageBacking origins)
                (Some recovery)
                { function' with
                    Blocks =
                        function'.Blocks
                        |> List.map (fun block ->
                            match block.Terminator with
                            | Some(MirReturn _)
                            | Some(MirFail _) when not (live block.Id) ->
                                { block with
                                    Terminator = Some MirUnreachable }
                            | _ -> block) }
        with ExportInferenceExhausted ->
            RecoveryProblem.set recovery.Problem
            <| Some "MIR061 contract inference exceeds the bounded work limit"

            Ok MirRelationInference.ExitInference.Undescribed

    // Whether inferred facts reach a source through a precise stated source that
    // lists a place above it.
    let private weakensSource typeDefinitions function' declared inferred =
        let covers = coversPlace
        let preciseSource = preciseSource typeDefinitions function'

        let weakened sources candidates =
            sources
            |> List.exists (fun source ->
                candidates
                |> List.exists (fun candidate ->
                    preciseSource candidate && candidate <> source && covers candidate source))

        inferred
        |> List.exists (function
            | SharedBorrow(_, sources)
            | BackedBy(_, sources) ->
                declared
                |> List.exists (function
                    | SharedBorrow(_, candidates)
                    | BackedBy(_, candidates) -> weakened sources candidates
                    | _ -> false)
            | ExclusiveBorrow(_, sources) ->
                declared
                |> List.exists (function
                    | ExclusiveBorrow(_, candidates) -> weakened sources candidates
                    | _ -> false)
            | _ -> false)

    // Every source the first uncovered return reaches is listed, but a backing it depends on
    // is not stated: a listed borrow source without its `backed_by` (review O2), which the
    // diagnostic names instead of an outside source.
    let private missingBacking declared facts =
        facts
        |> List.exists (function
            | BackedBy(target, sources) ->
                sources
                |> List.exists (fun source ->
                    declared
                    |> List.exists (function
                        | BackedBy(stated, candidates) ->
                            coversPlace stated target
                            && candidates |> List.exists (fun candidate -> coversPlace candidate source)
                        | _ -> false)
                    |> not)
            | _ -> false)

    // Whether a return's facts borrow or are backed by a source no stated relation
    // lists, whatever its kind.
    let private outsideSources declared inferred =
        let covers = coversPlace

        inferred
        |> List.exists (function
            | SharedBorrow(target, sources)
            | ExclusiveBorrow(target, sources)
            | BackedBy(target, sources) ->
                sources
                |> List.exists (fun source ->
                    declared
                    |> List.exists (function
                        | SharedBorrow(stated, candidates)
                        | ExclusiveBorrow(stated, candidates)
                        | BackedBy(stated, candidates) ->
                            covers stated target
                            && candidates |> List.exists (fun candidate -> covers candidate source)
                        | _ -> false)
                    |> not)
            | _ -> false)

    // Strict inference resolves every return before it may prove irreducibility.
    // Missing summaries, partial origins and forged Verified contracts stay internal.
    // A join can fail while each return normalizes; anchor the first return then. Returns
    // are tried in the function's point order (decision DS1).
    let private irreducibleWitness (context: ExportContext) (returns: MirBlock list) inferred =
        if
            context.ContractState = Some Unavailable
            || context.ContractState = Some Explicit
        then
            match inferred with
            | Error failure ->
                let returns =
                    returns
                    |> List.sortBy (fun block ->
                        MirDiagnosticOrder.pointKey
                            context.Recovery.Problem.Order
                            (block.Id, block.Instructions.Length))

                let witness =
                    returns
                    |> List.tryFind (fun block -> inferReturning context false ((=) block.Id) |> Result.isError)
                    |> Option.orElse (List.tryHead returns)
                    |> Option.map (fun block -> block.Id, block.Instructions.Length)

                Some(failure, witness)
            | Ok _ -> None
        else
            None

    // TV-11: a stated contract that states no result fact leaves the result to the
    // caller default, which follows the result into the whole value of every argument
    // that is a caller-default source (MirRelationCatalog.callerDefaultSource, CO-R78). That
    // covers a returned backing whose source is such a parameter, a view or token included:
    // the caller's backing recovery follows a token (a MutView passed to a generic Replace,
    // BP-R158) to what its referent holds, as it follows any view argument.
    // One rule (CO-R143, unifying C11's E3 with CO-R78's predicate): a source backs by
    // the caller default when its type is a caller-default source (the one predicate,
    // an allocator included as a member of it) and the contract leaves that backing
    // to the default: either it states no result fact at all, or the source is the
    // allocator parameter. An allocator is the caller's region by construction and
    // EL1 never names it a backing source, so no contract states it and a stated
    // access fact says nothing about where the result lives (a generic Box result
    // whose payload borrow its application states, E3); callers follow that same
    // argument (BorrowRecovery.undescribedBacking, the same gate). Exact comparison
    // of a stated contract (SEM358) is verifyResultContract's, through
    // callerDefaultCovers, which keeps the no-result-fact gate for whole contracts.
    let private callerDefaultBacks (recovery: BorrowRecoveryFacts) (function': MirFunction) (source: BoundaryPlace) =
        BoundarySignature.item function'.HasReceiver source function'.Parameters
        |> Option.exists (fun parameter ->
            callerDefaultFollows recovery parameter.Type
            && (parameter.Type = recovery.Builtins.Allocator
                || not (statesResultFact function'.Relations)))

    let private callerDefaultCovers (recovery: BorrowRecoveryFacts) (function': MirFunction) (inferred: Lazy<_>) =
        not (statesResultFact function'.Relations)
        && (match
                inferred.Value
                |> Result.toOption
                |> Option.bind MirRelationInference.ExitInference.facts
            with
            | Some facts ->
                facts
                |> List.forall (function
                    | Owned _ -> true
                    | BackedBy({ Root = ResultRoot }, sources) ->
                        sources |> List.forall (callerDefaultBacks recovery function')
                    | _ -> false)
            | None -> false)

    // The inferred facts compared with a produced contract: backing sources the caller
    // default covers (callerDefaultBacks) do not count against it, since EL1 completion
    // never names them. A stated (Explicit) contract is compared as it stands (BP-R111).
    let private comparedInferred recovery (function': MirFunction) contractState inferred =
        if contractState = Some Explicit then
            inferred
        else
            inferred
            |> List.choose (function
                | BackedBy(target, sources) ->
                    match sources |> List.filter (callerDefaultBacks recovery function' >> not) with
                    | [] -> None
                    | kept -> Some(BackedBy(target, kept))
                | relation -> Some relation)

    // BP-R236b: a template exit inference defers to its applications (P3c), whose bodies are
    // checked against the contracts their applications complete; the template's own body is
    // never checked against the empty set it states. One reading (MirRelationInference
    // ExitInference) for verifyResultContract and authenticateReturn.
    // An application with no stated contract whose body still holds open types (a generic
    // application inside a template, `GatherX[I]` in `Outer[I]`) defers the same way: its
    // inference defers only on open types, and each concrete application of its enclosing
    // template is checked (C2, BORROW-CLOSEOUT-002). An imported template's open application
    // inherits its template's contract as stated (source-free); when that contract states no
    // result fact (its template defers), it defers the same way (soundness #12's generic route).
    let private resultDeferred (context: ExportContext) (inferred: Result<MirRelationInference.ExitInference, _>) =
        let recovery = context.Recovery
        let function' = recovery.Function

        let openApplication () =
            let openType =
                MirFacts.holdsOpenTemplateType
                    recovery.TypeParameters
                    recovery.Boundary.TypeApplications
                    context.Origins.Boundary.Calls.Definitions
                    context.Origins.Boundary.FixedArrays

            (context.ContractState = None
             || context.ContractState = Some Explicit
                && not (statesResultFact function'.Relations))
            && (openType function'.ResultType
                || function'.Parameters |> List.exists (fun parameter -> openType parameter.Type))

        (context.Template || openApplication ())
        && (match inferred with
            | Ok MirRelationInference.ExitInference.Deferred -> true
            | Ok(MirRelationInference.ExitInference.Described _)
            | Ok MirRelationInference.ExitInference.Undescribed
            | Error _ -> false)

    // A stated contract's violation is the source program's (SEM358), located at
    // the first return whose own facts reach a source outside it, else at the first
    // return whose facts it does not cover; any other contract's (Verified, or a
    // materialized application's) is an invariant failure.
    let private statedWitness (context: ExportContext) authenticated declared =
        let function' = context.Recovery.Function

        let returns =
            function'.Blocks
            |> List.choose (fun block ->
                match block.Terminator with
                | Some(MirReturn _) ->
                    inferReturning context false ((=) block.Id)
                    |> Result.toOption
                    |> Option.bind MirRelationInference.ExitInference.facts
                    |> Option.filter (authenticated >> not)
                    |> Option.map (fun facts -> (block.Id, block.Instructions.Length), facts)
                | _ -> None)

        match returns |> List.tryFind (snd >> outsideSources declared) with
        | Some(location, _) -> Some(location, false)
        | None ->
            returns
            |> List.tryHead
            |> Option.map (fun (location, facts) -> location, missingBacking declared facts)

    // The result relations a body infers are compared with its contract; retention is
    // checked store by store (rejectUnretainedStore in forwardLoans).
    let private verifyResultContract (context: ExportContext) =
        let recovery = context.Recovery
        let function' = recovery.Function
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions
        let recoveryProblem = recovery.Problem
        let contractState = context.ContractState
        let violation = BorrowRecoveryFacts.violation recovery
        let canCarryBorrow = canCarryBorrow recovery
        let inferReturning = inferReturning context false

        let inferred = lazy (inferReturning (fun _ -> true))

        let returned =
            function'.Blocks
            |> List.choose (fun block ->
                match block.Terminator with
                | Some(MirReturn _) -> Some block
                | _ -> None)

        let irreducible =
            if contractState = Some Unavailable || contractState = Some Explicit then
                irreducibleWitness context returned inferred.Value
            else
                None

        if irreducible.IsSome then
            let failure, witness = irreducible.Value

            RecoveryProblem.setRule
                recoveryProblem
                (violation (IrreducibleResultRelation failure) witness)
                "MIR062 result origins cannot reduce to one public relation"
        elif contractState = Some Unavailable then
            RecoveryProblem.set recoveryProblem
            <| Some $"MIR062 relation contract of function#{FunctionId.value function'.FunctionId} was not produced"
        elif
            (canCarryBorrow Set.empty function'.ResultType
             || recovery.CallableTypes.Contains function'.ResultType
             || ((contractState = Some Explicit || contractState = None)
                 && not context.ClosureOnly
                 && recovery.AllocationBackedTypes.Contains function'.ResultType
                 && not (callerDefaultCovers recovery function' inferred)))
            && not returned.IsEmpty
        then
            // Retention is checked store by store (rejectUnretainedStore in forwardLoans);
            // the result relations are compared here, never skipped for an empty contract.
            // A body with no contract state of its own (an in-package application, whose
            // contract its template's completes) is compared like a stated one: its callers
            // read that completed contract as exact (BP-R236h fact 3, BORROW-CLOSEOUT-002 C2).
            // A callable result carries its closure's environment (RR-10). A stated contract
            // of an allocation-backed result that holds no view is compared too (BP-R111): a
            // direct caller reads it as exact, so one that omits a Take transfer or a backing
            // would hide that backing from it (SEM358). One that states no result fact but an
            // owned one (an imported capsule's application of a template whose result depends
            // on its type arguments, TV-11) is not read as exact: its callers follow the result
            // into every allocation-backed argument (BorrowRecovery.undescribedBacking, the
            // G10B caller default), which callerDefaultCovers requires of every backing the
            // body returns. An inferred contract is the inference this check repeats. A closure
            // body has no direct caller (BP-R158).
            let declared =
                RelationDescriptor.relations function'.Relations
                |> List.filter (RelationDescriptor.isRetention >> not)

            let authenticated inferred =
                statedCovers
                    typeDefinitions
                    function'
                    declared
                    (comparedInferred recovery function' contractState inferred)

            let statedWitness () =
                statedWitness context authenticated declared

            match
                inferred.Value
                |> Result.toOption
                |> Option.bind MirRelationInference.ExitInference.facts
            with
            // A template whose result depends on its type arguments defers it to its
            // applications (resultDeferred, BP-R236b): each application's body is checked
            // against the contract its application completes (P3c).
            | None when resultDeferred context inferred.Value -> ()
            // A template whose result inference cannot describe states no result fact (the
            // scheduler's reading of the same outcome, MirSummaryScheduler.inferContract), so
            // each application completes it too. One that states a result fact its inference
            // cannot describe is an invariant failure (below).
            | None when context.Template && not (statesResultFact function'.Relations) -> ()
            // A stated contract that states no result fact for an allocation-backed result
            // that holds no view, whose body's reading is undetermined (a Std application such
            // as ThreadHandle[T, E].Join), is compared only for BP-R111. Its callers read it as
            // undescribed and assume the caller default (G10B, T2.12b: backing by every
            // allocation-backed argument), so nothing is hidden from them (BP-R193). A
            // determined reading is still compared above and below.
            | None when
                contractState = Some Explicit
                && declared.IsEmpty
                && not (canCarryBorrow Set.empty function'.ResultType)
                && not (recovery.CallableTypes.Contains function'.ResultType)
                ->
                ()
            | None ->
                RecoveryProblem.set recoveryProblem
                <| Some
                    $"MIR062 invalid inferred relation summary in function#{FunctionId.value function'.FunctionId}: inference failed"
            // An application's completed contract that states no result fact (a template that
            // defers its result, BP-R236b) is read by its callers through the caller default, so
            // a body whose facts that default covers holds it (callerDefaultCovers, TV-11).
            | Some _ when
                contractState <> Some Explicit
                && not context.Template
                && callerDefaultCovers recovery function' inferred
                ->
                ()
            // A stated contract's weakened source is the source program's violation (SEM358,
            // below); only a produced contract (Verified, or an application's) is an invariant.
            | Some inferred when
                contractState <> Some Explicit
                && weakensSource typeDefinitions function' declared inferred
                && not (authenticated inferred)
                ->
                RecoveryProblem.set recoveryProblem
                <| Some "MIR061 forwarded relation cannot weaken its source loan"
            | Some inferred when not (authenticated inferred) ->
                // An application's contract is its template's completed at its substitution
                // (P3c): a return outside it is located at the template's return, as a stated
                // template's would be (fail closed; C11 E2).
                match
                    (if contractState = Some Explicit || context.Application then
                         statedWitness ()
                     else
                         None)
                with
                | Some(location, unstatedBacking) ->
                    RecoveryProblem.setRule
                        recoveryProblem
                        (violation (ReturnOutsideStatedRelation unstatedBacking) (Some location))
                        "MIR062 a return lies outside its function's stated result relation"
                | None ->
                    RecoveryProblem.set recoveryProblem
                    <| Some
                        $"MIR062 invalid inferred relation summary in function#{FunctionId.value function'.FunctionId}: inferred={inferred}; declared={declared}"
            | Some _ -> ()

    let rec private returnedPlaces (context: ExportContext) path (value: MirValue) =
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions
        let place = place typeDefinitions
        let valuePlaces = valuePlaces typeDefinitions
        let appendPath = appendPath typeDefinitions
        let fieldNames = context.Catalog.FieldNames
        let caseDefinitions = context.Catalog.Cases
        let returnedPlaces = returnedPlaces context

        match path, value.Kind with
        | [], _ -> valuePlaces value
        | _, MirTransfer(_, _, nested)
        | _, MirPass(_, _, _, _, nested) -> returnedPlaces path nested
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
    let private reborrowedCarrier (place: Place) (carrier: Place) =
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

    let private functionBoundaryPlace (context: ExportContext) boundary =
        let function' = context.Recovery.Function

        BoundarySignature.item function'.HasReceiver boundary function'.Parameters
        |> Option.bind (fun parameter ->
            appendPath
                context.Origins.Boundary.Calls.Definitions
                parameter.Type
                boundary.Path
                { Root = parameter.LocalId
                  Projections = [] })

    let rec private placeCovered (context: ExportContext) visited boundary (place: Place) =
        let issues = context.State.Issues
        let state = context.State

        let covers broader narrower =
            broader.Root = narrower.Root
            && broader.Path.Length <= narrower.Path.Length
            && List.take broader.Path.Length narrower.Path = broader.Path

        match callerBoundary context place with
        | Some actual -> boundary = actual || covers boundary actual
        | None ->
            functionBoundaryPlace context boundary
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
                    && carried
                       |> List.forall (placeCovered context (Set.add place.Root visited) boundary)))

    // The result paths of a returned call into which a loan can flow: each result relation
    // of the call whose source argument holds one of the loan's carriers, lies within one,
    // or names no place. The call is the returned value, or the initializer of a single-store
    // local the return moves out (`let q = P(take l, a); return q;`). Empty
    // when the returned value is no such call or no source argument holds the loan; the
    // caller then reads it as unauthenticated (fail closed).
    let private returnedCallPaths (context: ExportContext) (returnedValue: MirValue) (issue: LoanIssue) =
        let origins = context.Origins
        let valuePlaces = valuePlaces origins.Boundary.Calls.Definitions
        let resolvedCall = resolvedCall origins

        let rec returnedCall visited (value: MirValue) =
            resolvedCall value
            |> Option.orElseWith (fun () ->
                BorrowForms.movedLocal value
                |> Option.filter (fun local -> not (Set.contains local visited))
                |> Option.bind (fun local ->
                    Map.tryFind local origins.Initializers
                    |> Option.bind (returnedCall (Set.add local visited))))

        let issueCarriers =
            context.State.Issues
            |> Seq.filter (fun (carried, _) -> carried.Loan = issue.Loan)
            |> Seq.collect snd
            |> Seq.toList

        // An argument that names no place (a computed value) may hold the loan.
        let holdsIssue (argument: MirValue) =
            match valuePlaces argument with
            | [] -> true
            | places ->
                places
                |> List.exists (fun place ->
                    issueCarriers
                    |> List.exists (fun carrier -> carries carrier place || carries place carrier))

        match returnedCall Set.empty returnedValue with
        | Some(signature, _, relations, _, arguments) ->
            RelationDescriptor.resultSources relations
            |> List.filter (fun (_, _, source) ->
                BoundarySignature.item signature.HasReceiver source arguments
                |> Option.exists holdsIssue)
            |> List.map (fun (_, target, _) -> target.Path)
            |> List.distinct
        | None -> []

    let private authenticatesReturnedLoan (context: ExportContext) returnedValue carrier (issue: LoanIssue) =
        let function' = context.Recovery.Function
        let valuePlaces = valuePlaces context.Origins.Boundary.Calls.Definitions
        let resolvedCall = resolvedCall context.Origins

        let sourceCovered boundary =
            placeCovered context Set.empty boundary issue.Place

        let targetCovered target =
            returnedPlaces context target.Path returnedValue
            |> List.exists (carries carrier)
            || (target.Path.IsEmpty
                && (resolvedCall returnedValue |> Option.exists borrowsResult)
                && (valuePlaces returnedValue |> List.exists (carries carrier)))

        // The issue kinds each result relation authorizes; an exclusive contract also
        // authorizes a shared loan of a listed source, and each return path's loan lies
        // within the listed upper bound (RE1).
        let authorizes relation =
            match relation with
            | SharedBorrow _
            | ExclusiveBorrow _ -> issue.Kind = SharedLoan || issue.Kind = ExclusiveLoan
            | BackedBy _ -> issue.Kind = BackingLoan
            | InvalidatedBy(_, event) -> issue.Kind = invalidationLoanKind event
            | RetainedUntil(_, event) -> issue.Kind = retentionLoanKind event
            | GenerationBound _ -> issue.Kind = GenerationBoundLoan
            | _ -> false

        let authenticatedWhere targetCovered =
            RelationDescriptor.lending (functionSignature function') function'.Relations
            |> RelationDescriptor.resultSources
            |> List.exists (fun (relation, target, source) ->
                authorizes relation && targetCovered target && sourceCovered source)

        // A returned call's result carries the loan as a whole value: every result path its
        // relations route the loan into must be authenticated, as for a returned aggregate
        // (a list moved into a pair's field backs only that field, R4 residual).
        authenticatedWhere targetCovered
        || (valuePlaces returnedValue |> List.exists (carries carrier)
            && (let paths = returnedCallPaths context returnedValue issue

                not paths.IsEmpty
                && paths
                   |> List.forall (fun path ->
                       authenticatedWhere (fun target ->
                           target.Path.Length <= path.Length
                           && List.take target.Path.Length path = target.Path))))
        // FN2: the moved-out entry payload carries what the token's referent held, which
        // the callee sees as the token parameter's incoming dependencies. The stated atom
        // is admitted only where inference proves it (statedCovers), so these loans are the
        // payload's, not a view of the token.
        || (issue.Kind = ExclusiveLoan
            || issue.Kind = SharedLoan
            || issue.Kind = BackingLoan)
           && (RelationDescriptor.priorPayloads function'.Relations
               |> List.exists (fun (target, source) -> targetCovered target && sourceCovered source))
        // An allocation-backed result whose contract states no result fact (an application of a
        // template that defers it, BP-R236b; a stated contract that states none, TV-11) is read
        // by its callers through the caller default (G10B, T2.12b): backed by every argument
        // that can carry backing; backing by its allocator is that default beside stated
        // access facts too (E3). A backing from a parameter that default covers is therefore
        // no escape (callerDefaultBacks, the owner callerDefaultCovers reads).
        || issue.Kind = BackingLoan
           && context.Recovery.AllocationBackedTypes.Contains function'.ResultType
           && (function'.Parameters
               |> List.indexed
               |> List.exists (fun (index, _) ->
                   let boundary =
                       { Root = BoundarySignature.indexRoot function'.HasReceiver index
                         Path = [] }

                   callerDefaultBacks context.Recovery function' boundary && sourceCovered boundary))

    // A Take parameter's storage dies with the callee: a result backed by it
    // escapes, although its supplied value's dependencies may transfer (BA1).
    let private isLocalSource (function': MirFunction) (source: Place) =
        function'.Parameters
        |> List.exists (fun parameter -> parameter.LocalId = source.Root && parameter.Mode <> Take)
        |> not

    // A by-reference access to an owner borrows the owner's own storage, not only what it holds
    // (defect #14, CO-R92): Some witness when the accessed operand is an owner in this
    // function's local storage (scanLocalBacking), None when the scan follows it as before.
    let private ownerStorageBacking (context: ExportContext) (elementAddresses: Map<LocalId, MirValue>) =
        let origins = context.Origins
        let recovery = context.Recovery
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let place = argumentPlace typeDefinitions origins.Blocks origins.Affine
        let isLocalSource = isLocalSource recovery.Function

        let openTemplateType =
            MirFacts.openTemplateType recovery.TypeParameters recovery.Boundary.TypeApplications typeDefinitions

        let fixedArrays = origins.Boundary.FixedArrays

        // Whether a place is storage of its root local: no step reaches it through a borrow
        // leaf (a view's places are its referent's, never the viewing local's).
        let localStorage (source: Place) =
            match Map.tryFind source.Root context.State.LocalTypes with
            | Some rootType ->
                source.Projections
                |> List.mapi (fun index _ -> List.take index source.Projections)
                |> List.forall (fun prefix ->
                    typeAtPlace typeDefinitions fixedArrays rootType prefix
                    |> Option.exists (borrowLeaf typeDefinitions >> not))
            | None -> false

        // A value of these types has no storage a view can point into, or its storage is
        // checked elsewhere: a span or view (BorrowCalls.borrowLeaf), a StringView or view
        // struct (a descriptor held by value), a callable (its environment: the closure scan)
        // and an open template type (its applications).
        let holdsNoViewableStorage typeId =
            borrowLeaf typeDefinitions typeId
            || typeId = recovery.Builtins.StringView
            || Map.tryFind typeId typeDefinitions
               |> Option.exists (fun definition -> definition.Kind = MirViewStruct)
            || recovery.CallableTypes.Contains typeId
            || openTemplateType typeId

        // A by-reference access to an owner borrows the owner's own storage, not only what it
        // holds: an owner in this function's local storage backs the result with frame
        // storage. The test is of the ACCESSED storage, the operand at the relation's source
        // path (F1: a view struct's inline array is storage, its span field a descriptor); a
        // path that names no place tests the operand itself. An element-address local, a
        // view's referent, a caller's place and a value with no place (a call's borrowed
        // result) are followed by the scan as before.
        let ownerStorage (sourcePath: string list) (operand: MirValue) =
            let projections =
                appendProjections typeDefinitions operand.Type sourcePath []
                |> Option.defaultValue []

            match typeAtPlace typeDefinitions fixedArrays operand.Type projections with
            | Some accessedType when not (holdsNoViewableStorage accessedType) ->
                match place projections operand with
                | Some source when
                    isLocalSource source
                    && not (Map.containsKey source.Root elementAddresses)
                    && localStorage source
                    ->
                    Some(Some source.Root)
                | _ -> None
            | _ -> None

        ownerStorage

    // One step of the local-backing scan (backedByLocal): `work` is the scan's one
    // charge against the MIR work limit.
    let rec private scanLocalBacking
        (context: ExportContext)
        graph
        at
        (work: int ref)
        (elementAddresses: Map<LocalId, MirValue>)
        (written: Map<LocalId, MirValue list>)
        visited
        (source: MirValue)
        : LocalId option option =
        let origins = context.Origins
        let recovery = context.Recovery
        let function' = recovery.Function
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let place = argumentPlace typeDefinitions origins.Blocks origins.Affine
        let resolvedCall = resolvedCall origins
        let staticBoundary = staticBoundary origins
        let canCarryBorrow = canCarryBorrow recovery

        let openTemplateType =
            MirFacts.openTemplateType recovery.TypeParameters recovery.Boundary.TypeApplications typeDefinitions

        let isLocalSource = isLocalSource function'
        let recoveryProblem = recovery.Problem
        let scan = scanLocalBacking context graph at work elementAddresses written
        work.Value <- work.Value + 1

        if work.Value > QueryLimits.defaults.MaxMirWork then
            RecoveryProblem.set recoveryProblem
            <| Some "MIR061 local escape recovery exceeds the bounded work limit"

            Some None
        elif Set.contains source visited then
            Some None
        else
            let visited = Set.add source visited

            let recovered =
                recoverBorrowValues recovery (fun _ -> false) (Set.singleton function'.FunctionId) graph at at source
                |> List.map (fun (origin, _, _, _) -> origin)

            let recoveredOrigins = if recovered.IsEmpty then [ source ] else recovered

            let ownerStorage = ownerStorageBacking context elementAddresses

            recoveredOrigins
            |> List.tryPick (fun origin ->
                match compilerKnownLoan typeDefinitions origin with
                | Some(operand, _, _) -> ownerStorage [] operand |> Option.orElseWith (fun () -> scan visited operand)
                | None ->
                    match resolvedCall origin with
                    | Some(signature, _, relations, _, arguments) ->
                        // A backing source is flagged: it keeps its argument's allocation backing,
                        // not a view of the argument's storage.
                        let sources =
                            RelationDescriptor.resultSources relations
                            |> List.choose (fun (relation, _, source) ->
                                match relation with
                                | SharedBorrow _
                                | ExclusiveBorrow _ -> Some(source, false)
                                | BackedBy _ -> Some(source, true)
                                | _ -> None)

                        if sources.IsEmpty then
                            if canCarryBorrow Set.empty origin.Type then
                                None
                            else
                                Some None
                        else
                            sources
                            |> List.tryPick (fun (boundary, backing) ->
                                if staticBoundary signature arguments boundary then
                                    None
                                else
                                    match BoundarySignature.item signature.HasReceiver boundary arguments with
                                    // An owner that lends nothing (`P(take l, a)` with `l: List[u32]`)
                                    // backs the result with its allocation, which travels with the
                                    // moved value; the scratch exits check that backing
                                    // (BorrowIssue.rejectExitScratchBacking). Only a borrow-capable
                                    // argument can back the result with callee-local storage (R4,
                                    // BP-R137), as for an aggregate's children below.
                                    // Only a concrete type is known to lend nothing: a template's type
                                    // parameter, or a type with no layout here (an associated projection
                                    // such as I.Item), may carry a borrow once substituted (BP-R195).
                                    | Some argument when
                                        backing
                                        && not (canCarryBorrow Set.empty argument.Type)
                                        && not (openTemplateType argument.Type)
                                        ->
                                        None
                                    | Some argument when
                                        not backing
                                        && not (lendsFromBorrowLeaf typeDefinitions argument.Type boundary.Path)
                                        ->
                                        ownerStorage boundary.Path argument
                                        |> Option.orElseWith (fun () -> scan visited argument)
                                    | Some argument -> scan visited argument
                                    | None -> Some None)
                    | None ->
                        match origin.Kind, place [] origin with
                        | _ when MirValue.isStaticConstant origin -> None
                        | MirPass(_, _, _, _, passed), _
                        // A moved local (`let q = P(take l, a); return q;`) is its value.
                        | MirTransfer(_, _, passed), _ -> scan visited passed
                        | MirClosedThunk(_, captures, _, _, _), _ ->
                            match borrowedCaptureValues captures with
                            | Some borrowed -> borrowed |> List.tryPick (scan visited)
                            | None -> Some None
                        | MirLoadLocal local, Some _ when
                            canCarryBorrow Set.empty origin.Type || Map.containsKey local origins.Snapshots
                            ->
                            match Map.tryFind local written with
                            | Some values -> values |> List.filter ((<>) origin) |> List.tryPick (scan visited)
                            | None -> None
                        // A place through an element-address local is the viewed array's.
                        | _, Some source when isLocalSource source ->
                            match Map.tryFind source.Root elementAddresses with
                            | Some address -> scan visited address
                            | None -> Some(Some source.Root)
                        | _, Some _ -> None
                        | _ when canCarryBorrow Set.empty origin.Type ->
                            MirValue.children origin
                            |> List.filter (fun child -> canCarryBorrow Set.empty child.Type)
                            |> List.tryPick (scan visited)
                        | _ -> Some None)

    // Whether a returned or failed value is backed by one of this function's own
    // locals: None when it is not, Some witness when it is, the witness naming
    // the first such local found. The scan follows recovered origins:
    // compiler-known views to their operand, borrowing calls to the arguments
    // their result relations name, loads of a local stored once to every value
    // stored into it (its definition and, if mutable, its field stores) and
    // borrow-capable aggregates to their borrow-capable children. A value it
    // cannot classify (the final case) counts as local backing: rejecting an
    // unproven origin is sound, accepting it is not. `visited` holds the values
    // on the current path, so a cyclic initializer chain stops there (again
    // counted as local backing); every step is charged to the MIR work limit.
    let private backedByLocal (context: ExportContext) graph at (source: MirValue) : LocalId option option =
        let work = ref 0
        let function' = context.Recovery.Function

        let elementAddresses =
            elementAddressLocals context.Origins.Boundary.Calls.Definitions context.Origins.Blocks function'

        // What a local stored once holds: its one whole definition and, for a mutable local,
        // every value a field store writes into it (Initializers holds no mutable local).
        let written =
            let instructions = function'.Blocks |> List.collect _.Instructions

            let fieldStores =
                instructions
                |> List.choose MirInstruction.fieldStore
                |> List.choose (fun (local, path, value) -> if path.IsEmpty then None else Some(local, value))

            instructions
            |> List.choose MirInstruction.wholeDefinition
            |> List.groupBy fst
            |> List.choose (fun (local, definitions) ->
                match definitions with
                | [ _, definition ] ->
                    Some(local, definition :: (fieldStores |> List.filter (fst >> (=) local) |> List.map snd))
                | _ -> None)
            |> Map.ofList

        scanLocalBacking context graph at work elementAddresses written Set.empty source

    // The SEM351 witness of a borrowed value that leaves by `destination`: the root of its first
    // place names the value (DIAG-003 item 10).
    let private borrowedEscape destination (places: Place list) =
        BorrowedResultEscape
            { Value = places |> List.tryHead |> Option.map _.Root
              Destination = destination }

    // The write token and call that retained a returned backing loan (writeTokenRetentions).
    let private retainedThroughToken (context: ExportContext) (recovery: BorrowRecoveryFacts) (issue: LoanIssue) =
        // A backing that reached the returned carrier through a write token's referent
        // names that token and the call that retained it (writeTokenRetentions): the
        // retention issued it on the referent, or forwarded it there. The referent is
        // reached from the returned owner through the places the token views, so the
        // returned carrier itself need not be the retention's target.
        let issuedCarriers =
            context.State.Issues
            |> Seq.tryPick (fun (candidate, carriers) -> if candidate.Loan = issue.Loan then Some carriers else None)
            |> Option.map Seq.toList
            |> Option.defaultValue []

        let retainedThrough =
            context.Retentions
            |> List.tryPick (fun retention ->
                match retention.WriteToken with
                | Some token when
                    ((issue.Point = retention.IssuePoint
                      && issuedCarriers
                         |> List.exists (fun held -> carries retention.Target held || carries held retention.Target))
                     || (match
                             context.State.CarrierOrigins.ForwardedAt.TryGetValue((issue.Loan, retention.Target.Root))
                         with
                         | true, points -> points.Contains retention.Point
                         | _ -> false))
                    ->
                    recovery.PointIds
                    |> Seq.tryFind (fun pair -> pair.Value = retention.Point)
                    |> Option.map (fun pair -> token, pair.Key)
                | Some _
                | None -> None)

        // A scratch backing that reached the carrier through a derived write (not a
        // retention of the loan itself) names the write-token site recorded beside
        // its loan when it was issued (C9 bp-r211, diagnostics only).
        match retainedThrough with
        | Some _ -> retainedThrough
        | None ->
            match context.State.ScratchRetentionSites.TryGetValue issue.Loan with
            | true, site -> Some site
            | false, _ -> None

    // A returned value's loans: no callee-local backing, every declared Disjoint
    // produced by distinct exclusive loans, and every carried loan authenticated
    // by a result relation.
    let private authenticateReturn (context: ExportContext) graph (block: MirBlock) (value: MirValue) =
        let recovery = context.Recovery
        let function' = recovery.Function
        let recoveryProblem = recovery.Problem
        let issues = context.State.Issues
        let disjointLoans = context.State.DisjointLoans
        let point block index = recovery.PointIds[(block, index)]
        let violation = BorrowRecoveryFacts.violation recovery
        let canCarryBorrow = canCarryBorrow recovery
        let valuePlaces = valuePlaces context.Origins.Boundary.Calls.Definitions
        let authenticatesReturnedLoan = authenticatesReturnedLoan context
        let at = Some(point block.Id block.Instructions.Length)

        if canCarryBorrow Set.empty function'.ResultType then
            match backedByLocal context graph at value with
            | Some sourceLocal ->
                RecoveryProblem.setRule
                    recoveryProblem
                    { violation
                          (borrowedEscape EscapesByReturn (valuePlaces value))
                          (Some(block.Id, block.Instructions.Length)) with
                        SourceLocal = sourceLocal }
                    "MIR061 returned borrow is backed by a callee local"
            | None -> ()

        let returned = valuePlaces value

        let exclusiveLoans target =
            let targetPlaces = returnedPlaces context target.Path value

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
            |> Seq.choose (fun (issue, carriers) ->
                carriers
                |> Seq.tryFind (fun carrier ->
                    returned |> List.exists (carries carrier)
                    && carrierReaches recovery context.State.CarrierOrigins issue carrier at.Value
                    && not (authenticatesReturnedLoan value carrier issue))
                |> Option.map (fun carrier -> issue, carrier))
            |> Seq.toList

        // A returned frame environment (G12) is named as such, whatever else escapes.
        let frameEnvironment =
            unauthenticated
            |> List.exists (fun (issue, _) -> issue.Place = BorrowIssue.frameEnvironmentPlace)
            || BorrowIssue.captureDependencies recovery context.Origins value
               |> List.contains BorrowIssue.FrameEnvironment

        // A returned value that keeps a scratch region's allocation backing lends nothing
        // of it: its escape names the region (C33, round-1 P1), whatever else it carries.
        let scratchLocals = (MirFacts.functionStructures () function').ScratchLocals

        let scratchBacking =
            unauthenticated
            |> List.tryFind (fun (issue, _) ->
                context.State.AllocationBackingLoans.Contains issue.Loan
                && scratchLocals.Contains issue.Place.Root)

        match forgedDisjoint, unauthenticated, frameEnvironment with
        | true, _, _ ->
            RecoveryProblem.set recoveryProblem
            <| Some "MIR061 declared Disjoint is not produced by distinct exclusive loans"
        | false, _, true ->
            RecoveryProblem.setRule
                recoveryProblem
                (violation FrameEnvironmentEscape (Some(block.Id, block.Instructions.Length)))
                $"MIR061 a callable's frame environment cannot escape function#{FunctionId.value function'.FunctionId}"
        // A template body whose result its applications complete is checked by them
        // (resultDeferred, BP-R236b).
        | false, _ :: _, false when resultDeferred context (inferReturning context false (fun _ -> true)) -> ()
        | false, first :: _, false ->
            let issue, carrier = scratchBacking |> Option.defaultValue first

            let retainedThrough = retainedThroughToken context recovery issue

            let rule =
                match scratchBacking, retainedThrough with
                | Some _, Some(token, at) -> AllocationBackingEscape(RetainedPastScratchRegion(token, at))
                | Some _, None -> AllocationBackingEscape PastScratchRegion
                | None, _ ->
                    // A loan left on a view or token local means its own source was not traced
                    // (BP-R255): the text names the untraced read, not the view as a source.
                    let untracedView =
                        not (
                            function'.Parameters
                            |> List.exists (fun parameter -> parameter.LocalId = issue.Place.Root)
                        )
                        && Map.tryFind issue.Place.Root context.State.LocalTypes
                           |> Option.bind (fun typeId -> Map.tryFind typeId context.Origins.Boundary.Calls.Definitions)
                           |> Option.exists (fun definition ->
                               match MirParameterPassing.borrowView definition with
                               | BorrowLeaf _ -> true
                               | _ -> false)

                    BorrowedResultEscape
                        { Value = Some carrier.Root
                          Destination =
                            if untracedView then
                                ReturnFromUntracedView
                            else
                                EscapesByReturn }

            RecoveryProblem.setRule
                recoveryProblem
                { violation rule (Some(block.Id, block.Instructions.Length)) with
                    SourceLocal = Some issue.Place.Root }
                $"MIR061 borrowed result cannot escape without an authenticated relation in function#{FunctionId.value function'.FunctionId}: {issue.Kind} {issue.Place} via {carrier}; declared={RelationDescriptor.relations function'.Relations}"
        | false, [], false -> ()

    // Failure has no result-relation slot. Recover the actual backing
    // at this exit as well as imported loan carriers: packing an entry
    // view into an error must not erase its call-only lifetime.
    // `inputsReported`: the stated ceiling already reported this exit (SEM358, BP-R245 F4), so
    // only a payload backed by this function's own frame is reported here (SEM351).
    let private authenticateFailure (context: ExportContext) graph (block: MirBlock) (value: MirValue) inputsReported =
        let origins = context.Origins
        let recovery = context.Recovery
        let function' = recovery.Function
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let place = place typeDefinitions
        let recoveryProblem = recovery.Problem
        let point block index = recovery.PointIds[(block, index)]
        let violation = BorrowRecoveryFacts.violation recovery
        let canCarryBorrow = canCarryBorrow recovery
        let carriesImportedLoan = carriesImportedLoan recovery context.State.Issues
        let at = Some(point block.Id block.Instructions.Length)

        let sources =
            recoverBorrowValues
                recovery
                (fun _ -> false)
                (Set.singleton function'.FunctionId)
                (graphFor recovery.Boundary recovery.Graphs function')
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
                                    origins.Boundary.FixedArrays
                                    parameter.Type
                                    (sourcePlace.Projections @ selection)
                                |> Option.exists (canCarryBorrow Set.empty))))))

        let escape = backedByLocal context graph at value

        if
            escape.IsSome
            || not inputsReported && (retainsBacking || carriesImportedLoan value)
        then
            RecoveryProblem.setRule
                recoveryProblem
                { violation
                      (borrowedEscape EscapesByFailure (valuePlaces context.Origins.Boundary.Calls.Definitions value))
                      (Some(block.Id, block.Instructions.Length)) with
                    SourceLocal = Option.flatten escape }
                "MIR061 borrowed failure cannot escape without an authenticated relation"

    // A failure value that holds no view still carries the allocation backing of
    // the storage it lives in (G10B). Failure has no result-relation slot, so a
    // backing loan of this function's own scratch owner escapes; the backing of an
    // allocator parameter is the caller's, which supplied it.
    let private authenticateFailureBacking (context: ExportContext) (block: MirBlock) (value: MirValue) =
        let recovery = context.Recovery
        let function' = recovery.Function
        let failed = valuePlaces recovery.Boundary.Calls.Definitions value

        let localBacking =
            context.State.Issues
            |> Seq.tryPick (fun (issue, carriers) ->
                if
                    context.State.AllocationBackingLoans.Contains issue.Loan
                    && not (
                        function'.Parameters
                        |> List.exists (fun parameter -> parameter.LocalId = issue.Place.Root)
                    )
                    && carriers |> Seq.exists (fun carrier -> failed |> List.exists (carries carrier))
                then
                    Some issue.Place.Root
                else
                    None)

        match localBacking with
        | Some owner ->
            RecoveryProblem.setRule
                recovery.Problem
                { BorrowRecoveryFacts.violation
                      recovery
                      (AllocationBackingEscape PastScratchRegion)
                      (Some(block.Id, block.Instructions.Length)) with
                    SourceLocal = Some owner }
                "MIR061 a failure value is backed by a scratch region of this function"
        | None -> ()

    // A failure value holding a closure whose environment lives in this frame (G12)
    // outlives that environment: failure has no relation slot to carry it.
    let private rejectFailedFrameEnvironment (context: ExportContext) (block: MirBlock) (value: MirValue) =
        let recovery = context.Recovery
        let failed = valuePlaces recovery.Boundary.Calls.Definitions value

        if
            BorrowIssue.captureDependencies recovery context.Origins value
            |> List.contains BorrowIssue.FrameEnvironment
            || context.State.Issues
               |> Seq.exists (fun (issue, carriers) ->
                   issue.Place = BorrowIssue.frameEnvironmentPlace
                   && carriers |> Seq.exists (fun carrier -> failed |> List.exists (carries carrier)))
        then
            RecoveryProblem.setRule
                recovery.Problem
                (BorrowRecoveryFacts.violation
                    recovery
                    FrameEnvironmentEscape
                    (Some(block.Id, block.Instructions.Length)))
                "MIR061 a failure value holds a callable whose environment lives in this frame"

    // Decision FR1: a stated failure contract is a ceiling over each fail exit, as a stated
    // result contract is over each return (verifyResultContract): the facts the payload
    // reaches at that exit, read by the same inference, must be listed, or the exit is the
    // source program's violation (SEM358 at the `fail`). An exit inference cannot describe
    // is not covered (fail closed). Returns whether it reported this exit.
    let private verifyStatedFailureExit (context: ExportContext) (block: MirBlock) =
        if context.ContractState = Some Explicit then
            let recovery = context.Recovery
            let function' = recovery.Function

            let declared =
                RelationDescriptor.relations (RelationDescriptor.failure function'.Relations)

            let signature = functionSignature function'
            let typeDefinitions = context.Origins.Boundary.Calls.Definitions

            // A payload path that cannot carry a borrow, backed only by transfer sources,
            // carries nothing to a caller (BA1: a transfer issues no loan, and such a path
            // brings no dependency of the moved value), so the ceiling does not ask for it.
            let carriesNothing (target: BoundaryPlace, sources: BoundaryPlace list) =
                sources |> List.forall (BoundarySignature.isTransferSource signature)
                && (function'.FailureType
                    |> Option.bind (fun failureType ->
                        MirRelationCatalog.boundaryTypeAt ignore typeDefinitions failureType target.Path)
                    |> Option.exists (canCarryBorrow recovery Set.empty >> not))

            let inferred =
                inferReturning context true ((=) block.Id)
                |> Result.toOption
                |> Option.bind MirRelationInference.ExitInference.facts
                |> Option.map (
                    List.filter (function
                        | BackedBy(target, sources) -> not (carriesNothing (target, sources))
                        | Owned _
                        | SharedBorrow _
                        | ExclusiveBorrow _
                        | InvalidatedBy _
                        | RetainedUntil _
                        | GenerationBound _
                        | PriorBackedBy _
                        | Disjoint _
                        | NoSuspendWhileLive _
                        | CrossingRequirement _
                        | FailureRelation _ -> true)
                )

            let covered =
                inferred |> Option.exists (statedCovers typeDefinitions function' declared)

            // Every source listed but a backing not stated: named as the missing backing, as
            // for a return (statedWitness).
            let missingBacking = inferred |> Option.exists (outsideSources declared >> not)

            if not covered then
                RecoveryProblem.setRule
                    recovery.Problem
                    (BorrowRecoveryFacts.violation
                        recovery
                        (FailOutsideStatedRelation(missingBacking, List.isEmpty declared))
                        (Some(block.Id, block.Instructions.Length)))
                    "MIR062 a fail exit lies outside its function's stated failure relation"

            not covered
        else
            false

    let private authenticateExits (context: ExportContext) =
        let recovery = context.Recovery
        let function' = recovery.Function
        let canCarryBorrow = canCarryBorrow recovery

        let graph = graphFor recovery.Boundary recovery.Graphs function'

        // An irreducible result (verifyResultContract) leaves the component Unavailable with
        // a placeholder contract that describes nothing; returns are not authenticated
        // against it, so the irreducible rule is the one reported (FN3 stage 2, O3).
        let irreducible =
            match recovery.Problem.Rule with
            | Some { Rule = IrreducibleResultRelation _ } -> true
            | _ -> false

        for block in function'.Blocks do
            match block.Terminator with
            | Some(MirReturn _) when irreducible -> ()
            | Some(MirReturn value) -> authenticateReturn context graph block value
            | Some(MirFail value) when canCarryBorrow Set.empty value.Type ->
                // Decision FR1: both checks run at every fail exit, whatever the contract
                // state (BP-R233). A stated contract is a ceiling over the payload's parameter
                // sources, an empty stated failure set being the owned-payload ceiling
                // (BP-R228, verifyStatedFailureExit). The frame check runs as for a return: a
                // body with failure facts authenticates each fail exit against them exactly as
                // a return against its result facts (authenticateReturn, the failure payload
                // standing for the result); one without them keeps every borrowed failure
                // value backed by its own frame or an input fail-closed (authenticateFailure).
                let failure = RelationDescriptor.failure function'.Relations

                // A payload from an input outside the ceiling is that ceiling's violation
                // (SEM358, FAIL-EXIT1); the frame check then reports only a payload of this
                // frame or its temporaries (SEM351).
                let outsideCeiling = verifyStatedFailureExit context block

                if (RelationDescriptor.relations failure).IsEmpty then
                    authenticateFailure context graph block value outsideCeiling
                else
                    let failureContext =
                        { context with
                            Recovery =
                                { recovery with
                                    Function =
                                        { function' with
                                            Relations = failure
                                            ResultType = value.Type } } }

                    authenticateReturn failureContext graph block value

                rejectFailedFrameEnvironment context block value
            | Some(MirFail value) when canCarryLoan recovery Set.empty value.Type ->
                authenticateFailureBacking context block value
                rejectFailedFrameEnvironment context block value
            | Some(MirFail value) -> rejectFailedFrameEnvironment context block value
            | _ -> ()

    // Export validation observes the collected/forwarded buffers in their current order.
    // It only writes the shared diagnostic cell; returned summaries cannot mint loans.
    let internal verifyBoundaryExports
        (catalog: RelationInferenceCatalog)
        (contractState: ContractState option)
        (template: bool)
        (application: bool)
        (closureOnly: bool)
        (origins: BorrowOriginFacts)
        (recovery: BorrowRecoveryFacts)
        (state: BorrowCollectedLoans)
        entries
        (retentions: CallRetention list)
        =
        let function' = recovery.Function
        let recoveryProblem = recovery.Problem

        let context: ExportContext =
            { Catalog = catalog
              ContractState = contractState
              Template = template
              Application = application
              ClosureOnly = closureOnly
              Origins = origins
              Recovery = recovery
              State = state
              Entries = entries
              Retentions = retentions
              CallerOrigins = callerOrigins catalog origins recovery entries }

        checkCallBoundaries context
        verifyResultContract context

        if
            recoveryProblem.Problem.IsNone
            && RelationDescriptor.hasOverlappingExclusiveWithoutDisjoint function'.Relations
        then
            RecoveryProblem.set recoveryProblem
            <| Some "MIR062 overlapping exclusive results lack Disjoint"

        authenticateExits context
