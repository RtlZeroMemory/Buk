// What this file is:
// BorrowArguments builds the argument-authority facts of one call (MIR066) and reports
// the one argument rule's conflict as SEM125.
// What it does:
// For each argument, in evaluation order, it builds the transient facts of the passes
// nested in its evaluation, the borrows its value creates (views, borrowing-call results,
// closure captures), the loans its value already carries, and the place the call lends;
// ArgumentAuthority decides whether two of them conflict.
// Why and how:
// SEM125 has one definition, ArgumentAuthority in Buk.Base (BORROW-OWNERS-002). This
// module is its one user-diagnostic caller, located at the call's source point; MIR033
// (MirFlowVerification) reads the same lent authority through `lentAuthority`.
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
    open BorrowRecovery
    open BorrowIssue

    /// The authority with which a call holds a place an argument lends. A Change, or a
    /// write token lent by Look (OD2b), is exclusive; a Look of a non-Copy value, or of a
    /// Copy value the callee receives by address (and may lend), is shared; a Copy value
    /// passed by value, or taken without retiring, is read into a copy; a retiring Take
    /// moves. MIR033 reads the same authority with its own place walk.
    let internal lentAuthority writeToken isCopy byAddress mode retires (passed: MirValue) =
        ArgumentAuthority.lent (writeToken passed.Type) (isCopy passed.Type) byAddress mode retires

    // A carried loan holds its place with the authority of its kind: an exclusive loan
    // exclusively, every other loan (shared, backing, event and retention loans) at least
    // as a shared borrow of the place.
    let private carriedAuthority kind =
        match kind with
        | ExclusiveLoan -> ExclusiveAuthority
        | SharedLoan
        | BackingLoan
        | InvalidationLoan
        | NextChangeRetentionLoan
        | ResetInvalidationLoan
        | ResetRetentionLoan
        | GenerationBoundLoan
        | RewindInvalidationLoan
        | RewindRetentionLoan
        | ReleaseInvalidationLoan
        | ReleaseRetentionLoan -> SharedAuthority

    // BA2: a closure borrows each Look capture shared, each Change capture exclusively
    // and each Take capture by move, whatever mode passes the closure.
    let private captureAuthority mode =
        match mode with
        | Look -> SharedAuthority
        | Change -> ExclusiveAuthority
        | Take -> MovedAuthority

    let private fact index created transient (place, authority) : ArgumentAuthorityFact<Place> =
        { Place = place
          Authority = authority
          Created = created
          Carried = false
          Transient = transient
          Argument = index }

    // The facts one function's argument rule reads, built once per function.
    type private ArgumentFactContext =
        { Origins: BorrowOriginFacts
          Recovery: BorrowRecoveryFacts
          State: BorrowCollectedLoans
          Place: PlaceProjection list -> MirValue -> Place option
          ArgumentPlace: PlaceProjection list -> MirValue -> Place option
          NamesArgumentPlace: MirValue -> bool
          WriteToken: TypeId -> bool
          IsCopy: TypeId -> bool
          // The transient facts of a walk rooted at a local's load, and whether that walk
          // reported a cyclic temporary, memoized per function (PERF-IDENTITY-001 T4.11(d)).
          Transients: Dictionary<LocalId, (Place * ArgumentAuthorityKind) list * bool>
          // The cyclic-temporary reports made so far: a walk that raised it reported one.
          mutable CyclicReports: int }

    // The one problem write of a transient walk (an invariant problem, not a rule).
    let private reportCyclicTemporary (context: ArgumentFactContext) =
        context.CyclicReports <- context.CyclicReports + 1

        RecoveryProblem.set context.Recovery.Problem
        <| Some "MIR061 cyclic argument sequencing temporary"

    // An argument sequenced into a temporary, or lent from a compiler temporary, is the
    // value evaluated there (a kept place acts as a snapshot). Each temporary is followed
    // once per walk: a cyclic chain is malformed MIR and fails closed.
    let private temporaryValue (context: ArgumentFactContext) (followed: HashSet<LocalId>) local =
        match Map.tryFind local context.Origins.Snapshots with
        | Some value -> Some value
        | None -> Map.tryFind local context.Origins.ArgumentTemporaries
        |> Option.bind (fun value ->
            if followed.Add local then
                Some value
            else
                reportCyclicTemporary context
                None)

    let private isTemporary (context: ArgumentFactContext) local =
        Map.containsKey local context.Origins.Snapshots
        || Map.containsKey local context.Origins.ArgumentTemporaries

    // The checked element index a view local was initialized with: lowering keeps a
    // dynamically indexed element (`change v[i]`) as a view of it.
    let private checkedElement (context: ArgumentFactContext) local =
        Map.tryFind local context.Origins.Initializers
        |> Option.filter (fun initializer ->
            match checkedPredecessorValue context.Origins.Blocks initializer with
            | Some { Kind = MirBinary(_, MirFixedArrayIndex, _) } -> true
            | _ -> false)

    // The place an argument lends, when its value (through any temporary) names one. A
    // read through a checked element view lends that element, so unproven-distinct
    // indices of one array overlap (the argument rule, not the solver, reports them).
    let private lentPlace (context: ArgumentFactContext) (passed: MirValue) =
        let followed = HashSet()

        let rec evaluated (value: MirValue) =
            match value.Kind with
            | MirLoadLocal local when isTemporary context local ->
                temporaryValue context followed local
                |> Option.map evaluated
                |> Option.defaultValue value
            // An erased pack lends the packed place by address (never snapshotted).
            | MirErasedPack(_, _, packed) -> evaluated packed
            | MirUnary(MirViewRead, { Kind = MirLoadLocal local }) ->
                match checkedElement context local with
                | Some element ->
                    { value with
                        Kind = MirUnary(MirViewRead, element) }
                | None -> value
            | _ -> value

        let value = evaluated passed

        if context.NamesArgumentPlace value then
            context.ArgumentPlace [] value
        else
            None

    // A compiler-known view a value forms (its operand), and the borrow it holds on the
    // operand's place when the operand names one: exclusively for an exclusive view.
    let private knownViewBorrow (context: ArgumentFactContext) (value: MirValue) =
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions
        let affineValue = affineValueFor context.Origins.Blocks context.Origins.Affine

        compilerKnownLoan typeDefinitions value
        |> Option.map (fun (operand, kinds, _) ->
            operand,
            context.Place [] operand
            |> Option.map (fun source ->
                compilerKnownLoanSource affineValue value source,
                if List.contains ExclusiveLoan kinds then
                    ExclusiveAuthority
                else
                    SharedAuthority))

    // The passes nested inside an argument's evaluation, reached through every child,
    // sequencing temporaries and the calls an invoke terminator made. A nested Look is
    // read by value here: its sharing matters only against an earlier move. A nested pass
    // of a view formed there (`W(a.AsMutableSpan())`) holds the view's borrow of its
    // source for that nested call (BR-60: an exclusive one writes the source before entry).
    let private transientPass (context: ArgumentFactContext) (value: MirValue) =
        match value.Kind with
        | MirPass(_, mode, retires, _, inner) ->
            match lentPlace context inner with
            | Some place -> [ place, lentAuthority context.WriteToken context.IsCopy false mode retires inner ]
            | None ->
                match knownViewBorrow context inner with
                | Some(_, Some borrow) -> [ borrow ]
                | Some(_, None)
                | None -> []
        | _ -> []

    // The values a transient walk descends into from one value, in evaluation order.
    let private transientChildren (context: ArgumentFactContext) (value: MirValue) =
        match value.Kind with
        | MirLoadLocal local ->
            match Map.tryFind local context.Origins.Snapshots with
            | Some value -> [ value ]
            | None -> Map.tryFind local context.Origins.ArgumentTemporaries |> Option.toList
        | MirInvokeSuccess predecessor
        | MirInvokeFailure predecessor ->
            Map.tryFind predecessor context.Origins.Blocks
            |> Option.toList
            |> List.collect (fun block -> MirTerminator.blockValues block.Terminator)
        | _ -> MirValue.children value

    // A pre-order walk on an explicit stack (PERF-VERIFY-001 R43): a chain of argument
    // temporaries nests as deep as the statements that built it, which overflowed the
    // command stack in a recursive walk. Children are pushed in reverse and a node is
    // marked visited (by reference) when it is popped, so the visits and their order are
    // the recursive walk's: each node once, at its first pre-order occurrence.
    let internal preorderOnce
        (children: 'T -> 'T list)
        (visit: 'T -> 'R list)
        (root: 'T)
        : 'R list when 'T: not struct =
        let visited = HashSet<'T>(HashIdentity.Reference)
        let found = ResizeArray<'R>()
        let pending = Stack<'T>()
        pending.Push root

        while pending.Count > 0 do
            let node = pending.Pop()

            if visited.Add node then
                found.AddRange(visit node)
                children node |> List.rev |> List.iter pending.Push

        List.ofSeq found

    /// A walk memoized by its key (none: not memoized). The walk reports through `report`,
    /// whose count `reports` reads; a hit returns the walk's result and, when the walk
    /// reported, reports once more. That leaves a cell written only by identical reports as
    /// the walk left it (PERF-IDENTITY-001 T4.11(d)).
    let internal memoizedWalk
        (memo: Dictionary<'K, 'R list * bool>)
        (reports: unit -> int)
        (report: unit -> unit)
        (key: 'K option)
        (walk: unit -> 'R list)
        =
        match key with
        | None -> walk ()
        | Some key ->
            match memo.TryGetValue key with
            | true, (found, reported) ->
                if reported then
                    report ()

                found
            | _ ->
                let before = reports ()
                let found = walk ()
                memo[key] <- (found, reports () > before)
                found

    // The local a value loads, for every value form (no default arm): a walk rooted at a
    // load has the same facts for every load of one local.
    let private loadedLocal (value: MirValue) =
        match value.Kind with
        | MirLoadLocal local -> Some local
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirInt32Constant _
        | MirFloatConstant _
        | MirInt64Constant _
        | MirUnsignedConstant _
        | MirStringConstant _
        | MirBooleanConstant _
        | MirUnitConstant
        | MirFunctionAddress _
        | MirInterfaceMethodAddress _
        | MirTransfer _
        | MirPass _
        | MirCall _
        | MirCallableCall _
        | MirClosedThunk _
        | MirInterfaceCall _
        | MirOpaquePack _
        | MirErasedPack _
        | MirUnary _
        | MirBinary _
        | MirAtomicOperation _
        | MirIntegerNamed _
        | MirFloatOperation _
        | MirStructuredCallbackScope _
        | MirProduct _
        | MirFixedArrayValue _
        | MirFixedArrayRepeat _
        | MirField _
        | MirSumCase _
        | MirCaseTest _
        | MirCasePayload _
        | MirInvokeSuccess _
        | MirInvokeFailure _
        | MirAwait _
        | MirScratchAllocator _ -> None

    // A walk rooted at a load of `local` visits the same nodes, other than loads of that
    // local, in the same pre-order whichever load roots it: a load yields no fact and its one
    // child is the local's shared temporary value. So its facts are memoized by the local.
    // The walk's only problem write is the cyclic-temporary report (an invariant problem
    // through RecoveryProblem.set, one message); a memo hit repeats it once, which leaves the
    // problem cell as the walk's identical writes did (PERF-IDENTITY-001 T4.11(d)).
    let private transientWalk (context: ArgumentFactContext) (passed: MirValue) =
        memoizedWalk
            context.Transients
            (fun () -> context.CyclicReports)
            (fun () -> reportCyclicTemporary context)
            (loadedLocal passed)
            (fun () -> preorderOnce (transientChildren context) (transientPass context) passed)

    let private transientFacts (context: ArgumentFactContext) index (passed: MirValue) =
        transientWalk context passed |> List.map (fact index false true)

    // The borrows a borrowing call's result holds: the places its lending relation names,
    // exclusively for an ExclusiveBorrow (one result: several facts about one source are
    // one borrow).
    let private resultBorrows
        (context: ArgumentFactContext)
        ((signature: BoundarySignature), _, relations, _, arguments: MirValue list)
        =
        RelationDescriptor.lending signature relations
        |> RelationDescriptor.relations
        |> List.collect (function
            | ExclusiveBorrow({ Root = ResultRoot }, sources) -> sources |> List.map (fun source -> source, true)
            | SharedBorrow({ Root = ResultRoot }, sources)
            | BackedBy({ Root = ResultRoot }, sources) -> sources |> List.map (fun source -> source, false)
            | _ -> [])
        |> List.collect (fun (source, exclusive) ->
            boundaryPlaces context.Origins signature arguments source
            |> Option.toList
            |> List.collect (List.map (fun place -> place, exclusive)))
        |> List.groupBy fst
        |> List.map (fun (place, facts) ->
            place,
            if facts |> List.exists snd then
                ExclusiveAuthority
            else
                SharedAuthority)

    // The borrows an argument's value creates while it is evaluated: a compiler-known
    // view, a borrowing call's result (and what its transfer arguments created, BA1) and
    // closure captures (BA2). They reach the argument through aggregates, wrappers,
    // temporaries and further borrowing calls; one consumed by a nested call that returns
    // no borrow has ended.
    let private createdFacts (context: ArgumentFactContext) index (argument: MirValue) =
        let followed = HashSet()
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions

        // A `[copy x]` capture (SnapshotPlace) creates no borrow: its read is the nested
        // capture pass, which transientFacts classifies with lentAuthority.
        let captured value =
            captureDependencies context.Recovery context.Origins value
            |> List.choose (function
                | CapturedPlace(source, mode) -> Some(source, captureAuthority mode)
                | SnapshotPlace _
                | CopiedCallablePlace _
                | FrameEnvironment -> None)

        // A temporary holding a borrowing call's result, or a non-Copy component of one
        // (lowering may sequence `MkO(change b).In` into its own temporary before `.Span`).
        let borrowingCallTemporary (receiver: MirValue) =
            let sequenced = HashSet()

            let rec holds (receiver: MirValue) =
                context.Place [] receiver
                |> Option.filter (fun place -> sequenced.Add place.Root)
                |> Option.bind (fun place ->
                    Map.tryFind place.Root context.Origins.ArgumentTemporaries
                    |> Option.filter (fun _ -> not (Map.containsKey place.Root context.Origins.Snapshots)))
                |> Option.map (fun stored ->
                    checkedPredecessorValue context.Origins.Blocks stored
                    |> Option.defaultValue stored)
                |> Option.exists (fun stored ->
                    match stored.Kind with
                    | MirField(nested, _)
                    | MirCasePayload(nested, _, _, _) when not (context.IsCopy stored.Type) -> holds nested
                    | _ ->
                        (knownViewBorrow context stored).IsNone
                        && resolvedCall context.Origins stored |> Option.exists borrowsResult)

            holds receiver

        let rec created (value: MirValue) =
            let value =
                checkedPredecessorValue context.Origins.Blocks value
                |> Option.defaultValue value

            match MirOperation.valueClassification typeDefinitions value with
            | Some use' when use'.Classification.ExclusiveUse = ExclusivePartitionUse ->
                match context.Place [] use'.Operand with
                | Some source -> [ source, ExclusiveAuthority ]
                | None -> created use'.Operand
            | _ -> createdOrdinary value

        and createdOrdinary (value: MirValue) =
            match knownViewBorrow context value with
            | Some(_, Some borrow) -> [ borrow ]
            | Some(operand, None) -> created operand
            | None ->
                match value.Kind with
                | MirPass(_, _, _, _, nested)
                | MirTransfer(_, _, nested)
                | MirOpaquePack(_, nested)
                | MirErasedPack(_, _, nested)
                | MirFixedArrayRepeat(nested, _) -> created nested
                | MirProduct(_, fields) -> fields |> List.collect (snd >> component')
                | MirFixedArrayValue items
                | MirSumCase(_, _, items) -> items |> List.collect component'
                | MirLoadLocal local ->
                    if isTemporary context local then
                        List.collect created (Option.toList (temporaryValue context followed local))
                    else
                        createdByCall value
                | MirClosedThunk _ -> captured value
                // A component of a value created here keeps the borrows that value created
                // (`TwoS(MkH(change b).Span, change b)`): which component of a borrowing
                // result holds which borrow is not known after the call, as for a result
                // carried whole (BorrowIssue.heldTokenComponents). A Copy component holds none.
                // Only a component of a borrowing call's argument temporary is followed: a
                // named local's loans are carried facts (carriedFacts), and a compiler-known
                // view's payload is lent as that view's own use (lentPlace).
                | MirField(receiver, _)
                | MirCasePayload(receiver, _, _, _) ->
                    if not (context.IsCopy value.Type) && borrowingCallTemporary receiver then
                        created receiver @ captured value |> List.distinct
                    else
                        createdByCall value
                | MirConstantParameter _
                | MirScalarConstantRecipe _
                | MirFloatConstant _
                | MirInt32Constant _
                | MirInt64Constant _
                | MirUnsignedConstant _
                | MirStringConstant _
                | MirBooleanConstant _
                | MirUnitConstant
                | MirFunctionAddress _
                | MirInterfaceMethodAddress _
                | MirCall _
                | MirCallableCall _
                | MirInterfaceCall _
                | MirUnary _
                | MirBinary _
                | MirAtomicOperation _
                | MirFloatOperation _
                | MirIntegerNamed _
                | MirStructuredCallbackScope _
                | MirCaseTest _
                | MirInvokeSuccess _
                | MirInvokeFailure _
                | MirAwait _
                | MirScratchAllocator _ -> createdByCall value

        // A borrowing call's result holds its lending relation's borrows and what its
        // arguments created (BA1); any other leaf creates only its captures.
        and createdByCall (value: MirValue) =
            match resolvedCall context.Origins value with
            | Some((_, _, _, _, nestedArguments) as call) when borrowsResult call || not (resultTransfers call).IsEmpty ->
                resultBorrows context call @ (nestedArguments |> List.collect created)
            | _ -> captured value

        // A write token an aggregate reads in place out of a held field is an exclusive
        // reborrow of that field for as long as the aggregate lives (OD2b, G4B2B3), so a
        // sibling argument of the same call cannot reach the token beside it. An argument
        // temporary (a nested call's result the lowering stored first) is followed to the
        // value it holds: its borrows are its source's, not the temporary's own place.
        and component' (value: MirValue) =
            let temporary =
                context.Place [] value
                |> Option.filter (fun place -> place.Projections.IsEmpty && isTemporary context place.Root)

            match temporary with
            | Some place ->
                temporaryValue context followed place.Root
                |> Option.map component'
                |> Option.defaultValue []
            | None ->
                // A token field of an argument temporary (`MkH(change b).Span`) holds what
                // the temporary's value created, not a borrow of the temporary's own place.
                if lendsHeldWriteToken typeDefinitions false value then
                    context.Place [] value
                    |> Option.filter (fun source ->
                        not (
                            borrowingCallTemporary
                                { value with
                                    Kind = MirLoadLocal source.Root }
                        ))
                    |> Option.map (fun source -> [ source, ExclusiveAuthority ])
                    |> Option.defaultWith (fun () -> created value)
                else
                    created value

        created argument |> List.map (fact index true false)

    // The loans an argument's value already carries from before the call (a view or a
    // borrowing result held in a local, a closure's capture loans, a container's retained
    // loans), marked created: BA2 treats them like the argument's own (decision D-1). A
    // closure literal carries the loans of the places it captures, whatever mode passes
    // it (BA2, R2 SCOPE-SPAWN-CAPTURE-001): a view captured beside a Change capture of
    // its source meets it. A raw pointer's loans are the unsafe code's obligation
    // (RawPointerLoans). A carrier lowering moved an invoke's MoveOnly result into (an
    // exclusive checked subslice, a borrowing call's result), whether it is the whole
    // argument or a payload of one, is evaluated by this argument: the loans it holds are
    // the argument's created facts (createdFacts follows the temporary to the invoke and
    // its inputs), so they are not counted again as carried. A loan this same call's
    // retention issues into its target (issuedByCall) exists only once the call has
    // completed: it is no loan the argument carries into the call (G4B2B3). A later
    // execution of the call, in a loop, meets it as an ordinary live loan in the solve.
    let private carriedFacts
        (context: ArgumentFactContext)
        (issuedByCall: LoanIssue -> ResizeArray<Place> -> bool)
        pointId
        index
        (created: ArgumentAuthorityFact<Place> list)
        (argument: MirValue)
        =
        let resultCarrier (place: Place) =
            let followed = HashSet()

            let rec createdResult (value: MirValue) =
                match value.Kind with
                | MirPass(_, _, _, _, nested)
                | MirTransfer(_, _, nested)
                | MirField(nested, _)
                | MirCasePayload(nested, _, _, _) -> createdResult nested
                | MirLoadLocal local when not (Map.containsKey local context.Origins.Snapshots) ->
                    temporaryValue context followed local |> Option.exists createdResult
                | _ ->
                    match BorrowForms.call value with
                    | ValueCall.InvokedCall _ -> true
                    | ValueCall.DirectCall _
                    | ValueCall.InterfaceCall _
                    | ValueCall.CallableCall _
                    | ValueCall.ScopeCall _ ->
                        resolvedCall context.Origins value
                        |> Option.exists (fun call -> borrowsResult call || not (resultTransfers call).IsEmpty)
                    | ValueCall.NotACall -> false

            not (Map.containsKey place.Root context.Origins.Snapshots)
            && temporaryValue context followed place.Root |> Option.exists createdResult

        let captured =
            captureDependencies context.Recovery context.Origins argument
            |> List.choose (function
                | CapturedPlace(source, _)
                | SnapshotPlace source -> Some source
                | CopiedCallablePlace _
                | FrameEnvironment -> None)

        if
            not captured.IsEmpty
            || carriesImportedLoan context.Recovery context.State.Issues argument
        then
            let observed =
                (valuePlaces context.Origins.Boundary.Calls.Definitions argument
                 |> List.filter (resultCarrier >> not))
                @ captured

            // A fresh closure argument has already contributed its capture guards
            // through createdFacts. Its physical temporary also carries those
            // guards, but each capture is one authority. Keep forwarded referent
            // loans and the guards of prior named closures as carried facts.
            let createdCaptureGuard (issue: LoanIssue) (carrier: Place) =
                context.State.LiteralCaptureLoans.Contains issue.Loan
                && isTemporary context carrier.Root
                && (Map.tryFind issue.Point context.State.CarrierOrigins.StoreAt
                    |> Option.exists (List.exists (fun (_, local) -> local = carrier.Root)))
                && (created
                    |> List.exists (fun fact ->
                        fact.Place = issue.Place && fact.Authority = carriedAuthority issue.Kind))

            context.State.Issues
            |> Seq.filter (fun (issue, carriers) ->
                not (context.State.RawPointerLoans.Contains issue.Loan)
                && not (issuedByCall issue carriers)
                && carriers
                   |> Seq.exists (fun carrier ->
                       observed |> List.exists (carries carrier)
                       && not (createdCaptureGuard issue carrier)
                       && carrierReaches context.Recovery context.State.CarrierOrigins issue carrier pointId))
            |> Seq.map (fun (issue, _) ->
                { fact index true false (issue.Place, carriedAuthority issue.Kind) with
                    Carried = true })
            |> Seq.toList
        else
            []

    // The place the call lends for one argument; a Look argument the callee receives by
    // address is shared even when its value is Copy, since the result may borrow it.
    let private lentFacts (context: ArgumentFactContext) index passing (argument: MirValue) =
        match argument.Kind with
        | MirPass(_, mode, retires, _, passed) ->
            lentPlace context passed
            |> Option.map (fun place ->
                let authority =
                    lentAuthority context.WriteToken context.IsCopy (passing = PassByAddress) mode retires passed

                fact index false false (place, authority))
            |> Option.toList
        | _ -> []

    // One call's facts in evaluation order: per argument, the passes nested in its
    // evaluation, the borrows it creates and carries, then the place the call lends.
    let private callFacts
        (context: ArgumentFactContext)
        issuedByCall
        pointId
        ((signature: BoundarySignature), _, relations, _, arguments: MirValue list)
        =
        let modes =
            arguments
            |> List.map (fun argument ->
                match argument.Kind with
                | MirPass(_, mode, _, _, _) -> mode
                | _ -> Look)

        let passing =
            MirParameterPassing.ofSignature
                (MirParameterPassing.borrowCapable
                    context.Origins.Boundary.Calls.Definitions
                    context.Origins.Boundary.FixedArrays)
                signature.HasReceiver
                modes
                (arguments |> List.map _.Type)
                relations

        List.zip arguments passing
        |> List.indexed
        |> List.collect (fun (index, (argument, passing)) ->
            let passed =
                match argument.Kind with
                | MirPass(_, _, _, _, passed) -> passed
                | _ -> argument

            let created = createdFacts context index argument

            transientFacts context index passed
            @ created
            @ carriedFacts context issuedByCall pointId index created argument
            @ lentFacts context index passing argument)

    let private argumentContext
        (origins: BorrowOriginFacts)
        (recovery: BorrowRecoveryFacts)
        (state: BorrowCollectedLoans)
        : ArgumentFactContext =
        let typeDefinitions = origins.Boundary.Calls.Definitions

        { Origins = origins
          Recovery = recovery
          State = state
          Place = place typeDefinitions
          ArgumentPlace = argumentPlace typeDefinitions origins.Blocks origins.Affine
          NamesArgumentPlace = namesArgumentPlace origins.Blocks
          WriteToken = MirParameterPassing.writeToken typeDefinitions
          IsCopy = recovery.Copy.Bound
          Transients = Dictionary()
          CyclicReports = 0 }

    // BP-R173 (ruling PP-16): a template over an unbounded type parameter is checked per
    // instance. A plain Look argument whose type is such a parameter, and which no result
    // relation of the callee names, is unknown at the template, not a borrow: an instance
    // with a Copy type passes a copy, any other instance lends it and meets the rule there
    // (every application is checked with its concrete types, a consumer's capsule
    // instances included). A Copy-bounded parameter is decided here.
    let private deferredTemplateLook
        (recovery: BorrowRecoveryFacts)
        ((signature: BoundarySignature), _, relations, _, arguments: MirValue list)
        (fact: ArgumentAuthorityFact<Place>)
        =
        not fact.Created
        && not fact.Carried
        && not fact.Transient
        && fact.Authority = SharedAuthority
        && (arguments
            |> List.tryItem fact.Argument
            |> Option.exists (fun argument ->
                match BorrowForms.passing argument with
                | ValuePassing.PassedArgument(_, Look, _, _, passed) ->
                    recovery.TypeParameters.Contains passed.Type
                    && not (CopyBounds.proves passed.Type recovery.CopyBound)
                    && not (
                        RelationDescriptor.relations relations
                        |> List.exists (function
                            | SharedBorrow(_, sources)
                            | ExclusiveBorrow(_, sources)
                            | BackedBy(_, sources) ->
                                sources
                                |> List.exists (fun source ->
                                    source.Root = (if signature.HasReceiver && fact.Argument = 0 then
                                                       ReceiverRoot
                                                   else
                                                       ParameterRoot(
                                                           fact.Argument - (if signature.HasReceiver then 1 else 0)
                                                       )))
                            | _ -> false)
                    )
                | ValuePassing.PassedArgument _
                | ValuePassing.NoPassingForm -> false))

    // The argument rule of one function's calls (MIR066), built once from its facts; the
    // result checks one call and records its SEM125 at the call's point. The call's own
    // retentions (collectLoans issued them at their IssuePoint into their Target) are
    // told apart from the loans its arguments carry.
    let internal checker
        (origins: BorrowOriginFacts)
        (recovery: BorrowRecoveryFacts)
        (state: BorrowCollectedLoans)
        (retentions: CallRetention list)
        =
        let retentionsAt = retentions |> List.groupBy _.Point |> Map.ofList
        let context = argumentContext origins recovery state

        fun pointId call ->
            let own = Map.tryFind pointId retentionsAt |> Option.defaultValue []

            let issuedByCall (issue: LoanIssue) (carriers: ResizeArray<Place>) =
                own
                |> List.exists (fun retention ->
                    retention.IssuePoint = issue.Point && carriers.Contains retention.Target)

            let facts =
                callFacts context issuedByCall pointId call
                |> List.filter (deferredTemplateLook recovery call >> not)

            ArgumentAuthority.firstConflict Relations.placeOverlaps facts
            |> Option.iter (fun (earlier, later) ->
                let _, _, _, _, arguments = call

                let wholeRootCapture (fact: ArgumentAuthorityFact<Place>) =
                    fact.Created
                    && (arguments
                        |> List.tryItem fact.Argument
                        |> Option.exists (fun argument ->
                            captureDependencies recovery origins argument
                            |> List.exists (function
                                | CapturedPlace(source, _) ->
                                    source.Root = fact.Place.Root && source.Projections.IsEmpty
                                | _ -> false)))

                let hoistEndsConflict (fact: ArgumentAuthorityFact<Place>) =
                    fact.Transient
                    && (arguments
                        |> List.tryItem fact.Argument
                        |> Option.exists (fun argument ->
                            let passed =
                                match BorrowForms.passing argument with
                                | ValuePassing.PassedArgument(_, _, _, _, passed) -> passed
                                | ValuePassing.NoPassingForm -> argument

                            // Prove a computation here; a prior pattern payload can
                            // replay old transient facts without a call to hoist.
                            snapshotSource ignore origins.Snapshots Set.empty passed
                            |> resolvedCall origins
                            |> Option.isSome))
                    // Ending a nested call does not restore a binding it took.
                    && not (
                        facts
                        |> List.exists (fun candidate ->
                            candidate.Argument = fact.Argument
                            && candidate.Transient
                            && candidate.Authority = MovedAuthority)
                    )
                    && (facts
                        |> List.filter (fun candidate ->
                            candidate.Argument <> fact.Argument || not candidate.Transient)
                        |> ArgumentAuthority.firstConflict Relations.placeOverlaps
                        |> Option.isNone)

                let advice =
                    { HoistTransient = hoistEndsConflict earlier || hoistEndsConflict later
                      WholeRootCapture = wholeRootCapture earlier || wholeRootCapture later }

                RecoveryProblem.setRule
                    recovery.Problem
                    { BorrowRecoveryFacts.violation
                          recovery
                          (ArgumentBorrowConflict advice)
                          (BorrowRecoveryFacts.locationOf recovery pointId) with
                        SourceLocal = Some later.Place.Root }
                    "MIR066 conflicting call authority")

    // A MutView write (Set's payload store, Replace) lends its receiver by Look under the
    // canonical argument window (decision BP-REPLACE-RECEIVER), so the one argument rule
    // reads it as a call's: the receiver is the earlier argument, the stored value the
    // later one, whose nested passes and created borrows are its facts (PR69 review A13).
    let internal viewWriteChecker
        (origins: BorrowOriginFacts)
        (recovery: BorrowRecoveryFacts)
        (state: BorrowCollectedLoans)
        =
        let context = argumentContext origins recovery state

        fun pointId (receiver: MirValue) (incoming: MirValue) ->
            let lent =
                lentPlace context receiver
                |> Option.map (fun place ->
                    fact
                        0
                        false
                        false
                        (place, lentAuthority context.WriteToken context.IsCopy true Look false receiver))
                |> Option.toList

            lent @ transientFacts context 1 incoming @ createdFacts context 1 incoming
            |> ArgumentAuthority.firstConflict Relations.placeOverlaps
            |> Option.iter (fun (_, later) ->
                RecoveryProblem.setRule
                    recovery.Problem
                    { BorrowRecoveryFacts.violation
                          recovery
                          (ArgumentBorrowConflict
                              { HoistTransient = false
                                WholeRootCapture = false })
                          (BorrowRecoveryFacts.locationOf recovery pointId) with
                        SourceLocal = Some later.Place.Root }
                    "MIR066 conflicting call authority")
