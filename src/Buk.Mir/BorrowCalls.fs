// What this file is:
// BorrowCalls owns what a call, or a compiler-known view operation, borrows and accesses.
// What it does:
// Resolves direct, interface and callable calls to their boundary signature and relations, reads applied access summaries, maps boundary places to arguments and caller places, classifies result borrowing, ownership and transfer, boundary events, and the loans of compiler-known views.
// Why and how:
// Every borrow stage asks the same questions of a call (D3 module 3); keeping the answers here lets recovery, issue, forwarding, exports and accesses agree on one call's facts. Compiler-known views are the intrinsic counterpart of borrowing calls, so their loan classification lives beside them.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

module internal BorrowCalls =
    open MirFacts
    open BorrowModel
    open BorrowPlaces

    // The access summary a call applies (borrow-solver.md, contract states). A
    // body-bearing callee's summary is Verified (inferred from its body) or Explicit
    // (a stated ceiling its body refines), so an empty one proves no access, whether
    // the callee is local or imported. A boundary without a body (an interface slot, a
    // callable type, a foreign, runtime-link or concurrency-primitive function) has
    // only a stated summary; without one it is Unavailable and the call applies its
    // parameter modes (None).
    let private appliedAccessSummary bodyBearing (summary: AccessSummary) =
        if bodyBearing || not (AccessSummary.accesses summary).IsEmpty then
            Some summary
        else
            None

    // Boundary-call lookup preserves local-before-import precedence and exact associated
    // relation fallback. These facts contain data only, not binder/verifier callbacks.
    // With an exact conformance the call reads what its devirtualized call reads: the
    // slot's relations instantiated with the conformance's associated relations, whose
    // result paths name fields of the bound member's result type (`result.Some.State` of
    // `Option[Resource]`, not of the slot's abstract `Option[Self.Item]`), PERF-VERIFY-001
    // R69. A member this body does not hold keeps the slot's result type.
    let private effectiveInterfaceRelations (context: BorrowBoundaryFacts) subject interfaceId interfaceArguments slot =
        match Map.tryFind slot context.Calls.InterfaceMethods with
        | Some(owner, _, method') when owner = interfaceId ->
            let exact =
                match
                    selectExactConformance
                        context.Constructors
                        context.TypeApplications
                        context.Calls.Definitions
                        context.FixedArrays
                        context.Conformances
                        subject
                        interfaceId
                        interfaceArguments
                with
                | ExactConformance(conformance, _) -> Some conformance
                | NoExactConformance
                | AmbiguousExactConformance -> None

            let relations =
                exact
                |> Option.bind (fun conformance ->
                    RelationDescriptor.instantiateAssociated
                        conformance.AssociatedRelations
                        method'.RelationApplications
                        method'.Relations
                    |> Result.toOption)
                |> Option.orElseWith (fun () ->
                    if method'.RelationApplications.IsEmpty then
                        Some method'.Relations
                    else
                        None)

            // The member's concrete parameter and result types, receiver first.
            let memberTypes =
                exact
                |> Option.bind (fun conformance -> conformance.MethodBindings |> List.tryFind (_.Slot >> (=) slot))
                |> Option.bind (fun binding ->
                    context.Calls.FunctionAt binding.Target
                    |> Option.map (fun member' -> member'.Parameters |> List.map _.Type, member'.ResultType)
                    |> Option.orElseWith (fun () ->
                        Map.tryFind binding.Target context.Calls.Imports
                        |> Option.map (fun imported -> imported.ParameterTypes, imported.ResultType)))

            let resultType =
                memberTypes |> Option.map snd |> Option.defaultValue method'.ResultType

            // BA11 (T4.1): an undescribed slot reads at the conformance as its admission
            // reads it (BorrowClassifier.instantiatedSlotReading).
            let relations =
                match relations, memberTypes with
                | Some relations, Some(parameterTypes, memberResult) when
                    parameterTypes.Length = method'.ParameterModes.Length
                    ->
                    Some(
                        context.Calls.SlotRelations
                            method'.HasReceiver
                            method'.ParameterModes
                            parameterTypes
                            memberResult
                            relations
                    )
                | relations, _ -> relations

            relations
            |> Option.map (fun relations ->
                interfaceMethodSignature method',
                resultType,
                relations,
                appliedAccessSummary false method'.AccessSummary)
        | _ -> None

    // A slot whose relations apply an associated relation (`applies(Self.R, result, self)`)
    // that no exact conformance selects: its call has no relations until a type argument
    // fixes the conformance (effectiveInterfaceRelations reads None).
    let private appliesUnselectedAssociated (context: BorrowBoundaryFacts) subject interfaceId interfaceArguments slot =
        match Map.tryFind slot context.Calls.InterfaceMethods with
        | Some(owner, _, method') when owner = interfaceId && not method'.RelationApplications.IsEmpty ->
            match
                selectExactConformance
                    context.Constructors
                    context.TypeApplications
                    context.Calls.Definitions
                    context.FixedArrays
                    context.Conformances
                    subject
                    interfaceId
                    interfaceArguments
            with
            | ExactConformance _ -> false
            | NoExactConformance
            | AmbiguousExactConformance -> true
        | _ -> false

    /// Whether a body calls an interface slot whose relations depend on an associated
    /// relation no exact conformance selects (a template's `Self.R`, as in a default body
    /// that returns `self.Get()` of a lending slot). Such a body's result relation depends on
    /// its type arguments, so its exit inference is Deferred and each application's body is
    /// checked against the contract its application completes (MirRelationInference's
    /// ExitInference, read by BorrowExports.verifyResultContract; FORWARDED-LENDING-DEFAULT-ICE-001).
    let internal callsUnselectedAssociatedRelation (context: BorrowBoundaryFacts) (function': MirFunction) =
        let applies call =
            match call with
            | ValueCall.InterfaceCall(subject, interfaceId, target, _, interfaceArguments) ->
                appliesUnselectedAssociated context subject interfaceId interfaceArguments target
            | ValueCall.DirectCall _
            | ValueCall.CallableCall _
            | ValueCall.ScopeCall _
            | ValueCall.InvokedCall _
            | ValueCall.NotACall -> false

        let rec valueCalls (value: MirValue) =
            applies (BorrowForms.call value)
            || (MirValue.children value |> List.exists valueCalls)

        (function'.Blocks
         |> List.exists (fun block -> block.Terminator |> Option.exists (BorrowForms.terminatorCall >> applies)))
        || (MirFacts.functionValues function' |> List.exists valueCalls)

    // MIR lists a call's arguments in evaluation order, each pass naming its parameter
    // (an `in` destination is evaluated last wherever its parameter is declared). Every
    // boundary fact (modes, relations, access summaries, parameter roles) indexes the
    // arguments by parameter, so a call is read here in parameter order. A list with a
    // bare operand is a compiler-owned operation's and is already in that order.
    let private parameterOrdered (arguments: MirValue list) =
        let indices =
            arguments
            |> List.map (fun argument ->
                match BorrowForms.passing argument with
                | ValuePassing.PassedArgument(index = index) -> Some index
                | ValuePassing.NoPassingForm -> None)

        if indices |> List.forall Option.isSome then
            List.zip indices arguments |> List.sortBy fst |> List.map snd
        else
            arguments

    let internal callable (context: BorrowCallFacts) target arguments =
        let arguments = parameterOrdered arguments

        match context.FunctionAt target with
        | Some callee ->
            Some(
                functionSignature callee,
                callee.ResultType,
                callee.Relations,
                appliedAccessSummary
                    (callee.ConcurrencyPrimitive.IsNone && callee.RuntimeLinkRole.IsNone)
                    callee.AccessSummary,
                arguments
            )
        | None ->
            Map.tryFind target context.Imports
            |> Option.map (fun callee ->
                importedSignature callee,
                callee.ResultType,
                callee.Relations,
                appliedAccessSummary
                    (callee.Ffi.IsNone
                     && callee.ConcurrencyPrimitive.IsNone
                     && callee.RuntimeLinkRole.IsNone)
                    callee.AccessSummary,
                arguments)

    /// BP-R105 (T2.12b): whether a call reads a required contract, a callable type's or an
    /// interface slot's, rather than a body's: an implementation refines such a contract
    /// without stating its allocation backing, because refinement drops unlent backing and
    /// view-free Take transfers (BoundaryRelations.refinesWith; callers assume it of every
    /// allocation-backed argument). `blockAt` resolves an invoke result's predecessor.
    let internal readsContract (blockAt: BlockId -> MirBlock option) (value: MirValue) =
        // A call through a callable value or an interface slot reads its required contract;
        // an invoked result asks the same of its predecessor's terminator call.
        let throughContract =
            function
            | ValueCall.CallableCall _
            | ValueCall.InterfaceCall _ -> true
            | ValueCall.DirectCall _
            | ValueCall.ScopeCall _
            | ValueCall.InvokedCall _
            | ValueCall.NotACall -> false

        match BorrowForms.call value with
        | ValueCall.InvokedCall predecessor ->
            blockAt predecessor
            |> Option.bind _.Terminator
            |> Option.exists (BorrowForms.terminatorCall >> throughContract)
        | ValueCall.CallableCall _
        | ValueCall.InterfaceCall _
        | ValueCall.DirectCall _
        | ValueCall.ScopeCall _
        | ValueCall.NotACall as call -> throughContract call

    // BP-R105 (T2.12b): the inference reading of a call through a required contract
    // (readsContract). A contract that states no result fact leaves the result to the
    // caller default (BorrowRecovery.undescribedBacking), and inference reads it as
    // independent so the inferring body's own callers apply that default in turn. A
    // contract that describes the result would read as exact, so an allocation-backed
    // result is also backed by every argument whose value can hold unstated allocation
    // backing (an allocation-backed value or a callable, the callable's environment
    // included): the caller default, stated in the inferring body's summary. A view
    // argument needs none, since refinement compares what is lent; a Take source reads
    // as a transfer (BoundarySignature.isTransferSource).
    let private contractBacking
        (context: BorrowCallFacts)
        (signature: BoundarySignature)
        resultType
        relations
        arguments
        =
        let atoms = RelationDescriptor.relations relations

        let describes =
            atoms
            |> List.exists (function
                | Owned { Root = ResultRoot }
                | SharedBorrow({ Root = ResultRoot }, _)
                | ExclusiveBorrow({ Root = ResultRoot }, _)
                | BackedBy({ Root = ResultRoot }, _)
                | InvalidatedBy({ Root = ResultRoot }, _)
                | RetainedUntil({ Root = ResultRoot }, _)
                | GenerationBound({ Root = ResultRoot }, _)
                | PriorBackedBy({ Root = ResultRoot }, _) -> true
                | Owned _
                | SharedBorrow _
                | ExclusiveBorrow _
                | BackedBy _
                | InvalidatedBy _
                | RetainedUntil _
                | GenerationBound _
                | PriorBackedBy _
                | Disjoint _
                | NoSuspendWhileLive _
                | CrossingRequirement _
                // FR1: a failure fact describes the failure payload, never the result.
                | FailureRelation _ -> false)

        let sources =
            arguments
            |> List.indexed
            |> List.filter (fun (_, (argument: MirValue)) -> context.CarriesBacking argument.Type)
            |> List.map (fun (index, _) ->
                { Root = BoundarySignature.indexRoot signature.HasReceiver index
                  Path = [] })

        if not describes || not (context.AllocationBacked resultType) || sources.IsEmpty then
            relations
        else
            atoms @ [ BackedBy({ Root = ResultRoot; Path = [] }, sources) ]
            |> RelationDescriptor.create
            |> Result.defaultWith (fun _ -> invalidOp "contract backing relations are not canonical")

    let private callableValue (context: BorrowCallFacts) (value: MirValue) arguments =
        Map.tryFind value.Type context.Definitions
        |> Option.bind (fun definition ->
            match definition.Kind with
            | MirCallable contract ->
                let relations =
                    RelationDescriptor.environmentAsFirstParameter (context.CallableRelations contract)
                    |> Result.defaultWith (fun _ -> invalidOp "invalid callable environment relation")

                let accessSummary = AccessSummary.environmentAsFirstParameter contract.AccessSummary

                Some(
                    callableArgumentSignature contract,
                    contract.ResultType,
                    relations,
                    appliedAccessSummary false accessSummary,
                    value :: arguments
                )
            | _ -> None)

    let private storageOwnerParameterRoles (typeDefinitions: Map<TypeId, MirTypeDefinition>) ownerType =
        Map.tryFind ownerType typeDefinitions
        |> Option.bind (fun definition ->
            match definition.Kind with
            | MirBox _
            | MirShared _ -> Some [ Ordinary; StorageDestination ]
            | MirList _ -> Some [ Ordinary; StorageDestination; Ordinary ]
            | MirOwnedArray _ -> Some [ Ordinary; StorageDestination; Ordinary; Ordinary ]
            | MirStruct
            | MirViewStruct
            | MirEnum
            | MirFlagsEnum
            | MirUnion
            | MirFailureSet _
            | MirTuple _
            | MirOpaque _
            | MirErasedInterface _
            | MirView _
            | MirMutView _
            | MirSpan _
            | MirMutableSpan _
            | MirSmallList _
            | MirSmallListIterator _
            | MirWeak _
            | MirAtomic _
            | MirRawPointer _
            | MirCFunctionPointer _
            | MirCallable _ -> None)

    let private storageOwnerBacking typeDefinitions ownerType (arguments: MirValue list) =
        storageOwnerParameterRoles typeDefinitions ownerType
        |> Option.filter (fun roles -> roles.Length = arguments.Length)
        |> Option.bind (List.tryFindIndex ((=) StorageDestination))
        |> Option.map (fun index ->
            BackedBy(
                { Root = ResultRoot; Path = [] },
                [ { Root = ParameterRoot index
                    Path = [] } ]
            ))

    // C1 (soundness F1): an initialized collection's elements are the initializer's results,
    // so the owner is also backed by what each result of the initializer callback (the
    // argument that calls the plan's initializer, F-5) may live in: the callback's result
    // reading (its contract, or the caller default for a result it does not describe, G10B).
    // The StorageDestination alone backs only the buffer, never what was put in it. An
    // initializer no argument calls names every argument (fail closed).
    let private ownerBackingCall
        typeDefinitions
        ownerType
        (initializer: MirInitializationPlan option)
        (arguments: MirValue list)
        =
        storageOwnerBacking typeDefinitions ownerType arguments
        |> Option.map (fun backing ->
            let backing =
                match backing, initializer with
                | BackedBy(target, sources), Some plan ->
                    let callback =
                        arguments
                        |> List.tryFindIndex (fun argument ->
                            match BorrowForms.call argument with
                            | ValueCall.DirectCall(callee, _) -> callee = plan.Initializer
                            | ValueCall.ScopeCall _
                            | ValueCall.InterfaceCall _
                            | ValueCall.CallableCall _
                            | ValueCall.InvokedCall _
                            | ValueCall.NotACall -> false)

                    let initializerSources =
                        match callback with
                        | Some index -> [ index ]
                        | None -> List.init arguments.Length id
                        |> List.map (fun index ->
                            { Root = ParameterRoot index
                              Path = [] })

                    BackedBy(target, sources @ initializerSources |> List.distinct)
                | backing, _ -> backing

            let relations =
                RelationDescriptor.create [ backing ]
                |> Result.defaultWith (fun _ -> invalidOp "invalid initialized owner backing")

            BoundarySignature.create false None (List.map BorrowForms.passingMode arguments),
            ownerType,
            relations,
            None,
            arguments)

    // The compiler-owned contract of a storage owner's creation. A single-value owner
    // (Box.Create, Shared.Create) takes its payload by Take, and the payload transfers
    // into the owner, which carries its dependencies while it or a claim to it lives
    // (BA1, CARRIED-LOAN-CONTAINERS-001). A selected StorageDestination also backs the
    // result's storage. Collections own fresh elements, but their allocation identity
    // remains tied to that actual destination.
    let private ownerCreation typeDefinitions ownerType (arguments: MirValue list) =
        let modes = arguments |> List.map BorrowForms.passingMode

        let result = { Root = ResultRoot; Path = [] }

        let transferredPayload =
            match modes with
            | Take :: _ -> [ BackedBy(result, [ { Root = ParameterRoot 0; Path = [] } ]) ]
            | _ -> [ Owned result ]

        let storageBacking =
            storageOwnerBacking typeDefinitions ownerType arguments |> Option.toList

        let relations =
            (transferredPayload @ storageBacking)
            |> RelationDescriptor.create
            |> Result.defaultWith (fun _ -> invalidOp "invalid storage owner creation contract")

        Some(BoundarySignature.create false None modes, ownerType, relations, None, arguments)

    // One total terminator owner supplies both callable relations and the separate
    // constructor-storage relation. Initializers keep the callback as the call while
    // the constructor backing stays indexed by the constructor's own arguments. Which
    // terminator is a call is BorrowForms.terminatorCall's one partition; owner creation is
    // not a call there (its contract is compiler-owned), so only its storage relation and its
    // owner-creation contract are read here.
    let private deriveTerminatorCallReadings (context: BorrowBoundaryFacts) terminator =
        match terminator with
        | None -> None, None
        | Some(MirBoxCreate(_, ownerType, arguments, _, _, None))
        | Some(MirSystemBoxAllocate(_, ownerType, arguments, _, _, None)) ->
            ownerCreation context.Calls.Definitions ownerType arguments,
            ownerBackingCall context.Calls.Definitions ownerType None arguments
        | Some(MirBoxCreate(_, ownerType, arguments, _, _, (Some _ as plan)))
        | Some(MirSystemBoxAllocate(_, ownerType, arguments, _, _, (Some _ as plan))) ->
            None, ownerBackingCall context.Calls.Definitions ownerType plan arguments
        | Some terminator ->
            match BorrowForms.terminatorCall terminator with
            | ValueCall.DirectCall(target, arguments) -> callable context.Calls target arguments, None
            | ValueCall.InterfaceCall(subject, interfaceId, target, arguments, interfaceArguments) ->
                (effectiveInterfaceRelations context subject interfaceId interfaceArguments target
                 |> Option.map (fun ((signature: BoundarySignature), resultType, relations, accessSummary) ->
                     signature, resultType, relations, accessSummary, parameterOrdered arguments),
                 None)
            | ValueCall.CallableCall(callable, arguments) -> callableValue context.Calls callable arguments, None
            // Container growth, checked operations, result tests, control transfers and exits
            // call nothing: their accesses come from BorrowAccesses and the primitive effect
            // table. A terminator is never a scope call or an invoked result.
            | ValueCall.ScopeCall _
            | ValueCall.InvokedCall _
            | ValueCall.NotACall -> None, None

    let private terminatorCallReadings (context: BorrowBoundaryFacts) terminator =
        match terminator with
        | None -> None, None
        | Some value ->
            match context.CallReadings.Terminators.TryGetValue value with
            | true, reading -> reading
            | _ ->
                let reading = deriveTerminatorCallReadings context terminator
                context.CallReadings.Terminators[value] <- reading
                reading

    let internal terminatorCall (context: BorrowBoundaryFacts) terminator =
        terminatorCallReadings context terminator |> fst

    // C1 (EB(C), change A): the StorageDestination argument of a compiler-owned collection
    // creation (List, OwnedArray). That allocator backs the collection's buffer only: no
    // collection operation exposes it or stores a value allocated from it into an element,
    // so it is no source of what an element holds (its element backing).
    let internal collectionStorageDestination (context: BorrowBoundaryFacts) terminator =
        let destination ownerType (arguments: MirValue list) =
            match Map.tryFind ownerType context.Calls.Definitions |> Option.map _.Kind with
            | Some(MirList _)
            | Some(MirOwnedArray _) ->
                storageOwnerParameterRoles context.Calls.Definitions ownerType
                |> Option.filter (fun roles -> roles.Length = arguments.Length)
                |> Option.bind (List.tryFindIndex ((=) StorageDestination))
                |> Option.map (fun index -> List.item index arguments)
            | _ -> None

        match terminator with
        | Some(MirBoxCreate(_, ownerType, arguments, _, _, _))
        | Some(MirSystemBoxAllocate(_, ownerType, arguments, _, _, _)) -> destination ownerType arguments
        | Some(MirReturn _)
        | Some(MirFail _)
        | Some(MirInvoke _)
        | Some(MirInvokeNoPanic _)
        | Some(MirInvokePanic _)
        | Some(MirInvokeFailurePanic _)
        | Some(MirCallableInvoke _)
        | Some(MirInterfaceInvokeNoPanic _)
        | Some(MirInterfaceInvoke _)
        | Some(MirInterfaceInvokePanic _)
        | Some(MirInterfaceInvokeFailurePanic _)
        | Some(MirListReserve _)
        | Some(MirSystemListReserve _)
        | Some(MirSmallListAdd _)
        | Some(MirSmallListSet _)
        | Some(MirCheckedBinary _)
        | Some(MirCheckedBinaryFailure _)
        | Some(MirCheckedRefCount _)
        | Some(MirTryResult _)
        | Some(MirPanic)
        | Some(MirTrap)
        | Some(MirGoto _)
        | Some(MirBranch _)
        | Some(MirUnreachable)
        | None -> None

    // The compiler-owned storage contract of an owner creation (constructor storage plus,
    // for an initialized collection, its initializer: ownerBackingCall). An initialized
    // creation has no call reading (its callback is invoked per element), so the backing
    // recovery reads its result through this contract (C1 soundness F1).
    let internal terminatorOwnerBacking (context: BorrowBoundaryFacts) terminator =
        terminatorCallReadings context terminator |> snd

    let internal initializerStorageBacking (context: BorrowOriginFacts) (value: MirValue) =
        match BorrowForms.call value with
        | ValueCall.InvokedCall predecessor ->
            Map.tryFind predecessor context.Blocks
            |> Option.bind (fun block ->
                terminatorCallReadings context.Boundary block.Terminator
                |> snd
                |> Option.map (fun (signature, resultType, relations, _, arguments) ->
                    signature, resultType, relations, arguments, false))
        | ValueCall.DirectCall _
        | ValueCall.InterfaceCall _
        | ValueCall.CallableCall _
        | ValueCall.ScopeCall _
        | ValueCall.NotACall -> None

    // Each call value's reading is derived once per function verification; values that
    // are no call are not recorded.
    let internal directCall (boundaryFacts: BorrowBoundaryFacts) (value: MirValue) =
        match boundaryFacts.CallReadings.Values.TryGetValue value with
        | true, reading -> reading
        | _ ->
            let record reading =
                boundaryFacts.CallReadings.Values[value] <- reading
                reading

            match BorrowForms.call value with
            | ValueCall.DirectCall(target, arguments)
            // A structured callback scope is a call of its trusted scope function: its body
            // closure is an argument whose captures are call arguments (BA2).
            | ValueCall.ScopeCall(target, arguments) -> record (callable boundaryFacts.Calls target arguments)
            | ValueCall.InterfaceCall(subject, interfaceId, target, arguments, interfaceArguments) ->
                effectiveInterfaceRelations boundaryFacts subject interfaceId interfaceArguments target
                |> Option.map (fun ((signature: BoundarySignature), resultType, relations, accessSummary) ->
                    signature, resultType, relations, accessSummary, parameterOrdered arguments)
                |> record
            | ValueCall.CallableCall(callable, arguments) ->
                record (callableValue boundaryFacts.Calls callable arguments)
            // An invoke result's call is the predecessor's terminator (terminatorCall, resolvedCall);
            // a value that is no call resolves no call boundary.
            | ValueCall.InvokedCall _
            | ValueCall.NotACall -> None


    // A borrow leaf (a span or view) holds no storage of its own: a by-reference access to it
    // reborrows its referent. Any other type is an owner, and a by-reference access to it (a
    // compiler-known view, or a borrowing call's source) borrows the owner's own storage, not
    // only what the owner holds (C5 FIX F2/F4, CO-R92). A borrow leaf held by value in an
    // environment points only into its referent, never into the environment's own storage
    // (C5 (a), CO-R9). The one owner of the test; the exits (return, failure, store) apply it
    // at the source path (lendsFromBorrowLeaf).
    let internal borrowLeaf (typeDefinitions: Map<TypeId, MirTypeDefinition>) typeId =
        match Map.tryFind typeId typeDefinitions |> Option.map _.Kind with
        | Some(MirSpan _ | MirMutableSpan _ | MirView _ | MirMutView _) -> true
        | _ -> false

    /// Whether a borrowing call's source lends from a borrow leaf rather than accessing an
    /// owner's storage: the argument type at the relation's source path, or a type on that
    /// path, is a span or view, so what the result borrows there is the leaf's referent, never
    /// the argument's own storage (`FieldOf(v)` returning `v.S`, rev-c5-1 F3). A path that
    /// names no place does not (an owner: fail closed). The one test of an access through a
    /// lending path, shared by FIX-1's return and failure exits and C5's store arm (CO-R102).
    let internal lendsFromBorrowLeaf
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        argumentType
        (sourcePath: string list)
        =
        match appendProjections typeDefinitions argumentType sourcePath [] with
        | Some projections ->
            [ 0 .. projections.Length ]
            |> List.exists (fun length ->
                typeAtPlace typeDefinitions Map.empty argumentType (List.take length projections)
                |> Option.exists (borrowLeaf typeDefinitions))
        | None -> false

    let internal compilerKnownLoan (typeDefinitions: Map<TypeId, MirTypeDefinition>) (loanValue: MirValue) =
        let fromClassification operand classification =
            match classification.Loan with
            | Some loan ->
                let kind =
                    match loan.Authority with
                    | SharedOperationLoan -> SharedLoan
                    | ExclusiveOperationLoan -> ExclusiveLoan

                Some(
                    operand,
                    [ kind ] @ (if loan.HasBacking then [ BackingLoan ] else []),
                    match loan.ResultPath with
                    | DirectOperationResult -> []
                    | OptionPayloadOperationResult -> OptionSemanticRoles.payloadPath
                )
            | None -> None

        let viewKind typeId =
            match Map.tryFind typeId typeDefinitions |> Option.map _.Kind with
            | Some(MirView _) -> Some SharedLoan
            | Some(MirMutView _) -> Some ExclusiveLoan
            | _ -> None

        let viewed typeId =
            match Map.tryFind typeId typeDefinitions |> Option.map _.Kind with
            | Some(MirView payload)
            | Some(MirMutView payload) -> payload
            | _ -> typeId

        // A view projected from a field of a held place (`let v: View[T] = holder.Field`,
        // and the subject of a borrowing pattern, BA10) borrows that field: the field is
        // declared with the payload type, never with the view type, and its receiver is
        // the holder itself. A field or case payload projected on through such a view
        // formed in place (a binding of a borrowing pattern, BA10: `h.P is Pair { A: a, B: b }`)
        // borrows that narrower place, so sibling bindings borrow disjoint places. A view
        // read out of a view-typed field or through a view held elsewhere (a local, a
        // parameter) carries the loans its receiver already holds.
        let rec projectedFieldView (value: MirValue) : (MirValue * LoanKind list * string list) option =
            let project
                (receiver: MirValue)
                (fields: MirFieldDefinition list)
                field
                (rebuild: MirValue -> MirValueKind)
                =
                let declared =
                    fields
                    |> List.tryFind (fun (candidate: MirFieldDefinition) -> candidate.FieldId = field)

                match viewKind value.Type, declared with
                | Some authority, Some declared when (viewKind declared.Type).IsNone ->
                    let operand =
                        match viewKind receiver.Type with
                        | None -> Some receiver
                        | Some _ -> projectedFieldView receiver |> Option.map (fun (operand, _, _) -> operand)

                    operand
                    |> Option.map (fun operand ->
                        { Kind = rebuild operand
                          Type = declared.Type },
                        [ authority; BackingLoan ],
                        [])
                | _ -> None

            let definition (receiver: MirValue) =
                Map.tryFind (viewed receiver.Type) typeDefinitions

            match value.Kind with
            | MirField(receiver, field) ->
                definition receiver
                |> Option.bind (fun owner ->
                    project receiver owner.Fields field (fun operand -> MirField(operand, field)))
            | MirCasePayload(receiver, caseId, field, consuming) when (viewKind receiver.Type).IsSome ->
                definition receiver
                |> Option.bind (fun owner -> owner.Cases |> List.tryFind (fun case -> case.CaseId = caseId))
                |> Option.bind (fun case ->
                    project receiver case.Fields field (fun operand ->
                        MirCasePayload(operand, caseId, field, consuming)))
            | _ -> None

        // Every operator loan comes from the one operation classifier (RR-36).
        MirOperation.valueClassification typeDefinitions loanValue
        |> Option.bind (fun use' -> fromClassification use'.Operand use'.Classification)
        |> Option.orElseWith (fun () -> projectedFieldView loanValue)

    // The place a compiler-known view borrows: its operand's place, narrowed to the
    // element or prefix that a constant or affine index selects.
    let internal compilerKnownLoanSource affineValue (loanValue: MirValue) (source: Place) =
        match loanValue.Kind with
        | MirBinary(_, (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex), index) ->
            { source with
                Projections = source.Projections @ [ elementProjection affineValue index ] }
        | MirBinary(_, MirSpanPrefix, count) ->
            match affineValue count with
            | Some finish ->
                { source with
                    Projections =
                        source.Projections
                        @ [ AffineRangeProjection
                                { Start = AffineConstant 0UL
                                  EndExclusive = finish } ] }
            | None -> source
        | _ -> source


    /// The physical referent of an evaluated view operand. Nested views retain
    /// their authenticated projections; unresolved operands remain unnameable.
    /// A place-preserving wrapper (a read through the view, a pass) over a nested
    /// compiler-known view (`r.Get().AsSpan()` reads the List through Box.Get's view)
    /// names that view's referent, as the place algebra does for a stored view.
    let internal compilerKnownOperandPlace definitions directPlace affineValue value =
        let rec source depth (value: MirValue) =
            if depth >= QueryLimits.defaults.MaxDepth then
                None
            else
                directPlace [] value
                |> Option.orElseWith (fun () ->
                    match compilerKnownLoan definitions value with
                    | Some(operand, _, _) ->
                        source (depth + 1) operand
                        |> Option.map (compilerKnownLoanSource affineValue value)
                    | None ->
                        match value.Kind with
                        | MirUnary(operation, nested) ->
                            if (MirOperation.unaryClassification operation).PreservesPlace then
                                source (depth + 1) nested
                            else
                                None
                        | MirPass(_, _, _, _, nested)
                        | MirTransfer(_, _, nested) -> source (depth + 1) nested
                        // Any other form is no place-preserving wrapper: unnameable here.
                        | MirConstantParameter _
                        | MirScalarConstantRecipe _
                        | MirInt32Constant _
                        | MirFloatConstant _
                        | MirInt64Constant _
                        | MirUnsignedConstant _
                        | MirStringConstant _
                        | MirBooleanConstant _
                        | MirUnitConstant
                        | MirLoadLocal _
                        | MirFunctionAddress _
                        | MirInterfaceMethodAddress _
                        | MirCall _
                        | MirCallableCall _
                        | MirClosedThunk _
                        | MirInterfaceCall _
                        | MirOpaquePack _
                        | MirErasedPack _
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
                        | MirScratchAllocator _ -> None)

        source 0 value

    // Recovers the origins a borrow-capable value carries at one point. It walks
    // transfers, span narrowing, aggregate fields and, when `at` names a point,
    // the reaching definition of every borrow-capable local it loads. `reportsCall`
    // marks call results the caller resolves itself (their relation descriptors);
    // other leaves reached through a local report that local's load. Each result is
    // (origin, carrier prefix, selection, where it was found; see RecoveredOrigin).
    let private boundaryArgument (signature: BoundarySignature) (arguments: MirValue list) boundary =
        BoundarySignature.item signature.HasReceiver boundary arguments

    /// BA1: the arguments whose supplied values a call's result carries (its transfer
    /// sources, RelationDescriptor.transfers), each with the result path it backs and
    /// the source path. A transfer lends nothing: consumers follow the argument value.
    let internal resultTransfers ((signature: BoundarySignature), _, relations, _, arguments: MirValue list) =
        RelationDescriptor.transfers signature relations
        |> List.choose (fun (target, source) ->
            match target.Root with
            | ResultRoot ->
                boundaryArgument signature arguments source
                |> Option.map (fun argument -> target, source, argument)
            | _ -> None)

    /// FN2: the token arguments whose referent's payload at the call a call's result is,
    /// each with the result path and the token's parameter place. No loan of the token
    /// is involved: consumers follow the payload the referent held before the call.
    let internal resultPriorPayloads ((signature: BoundarySignature), _, relations, _, arguments: MirValue list) =
        RelationDescriptor.priorPayloads relations
        |> List.choose (fun (target, source) ->
            boundaryArgument signature arguments source
            |> Option.map (fun argument -> target, source, argument))

    /// C33: the arguments in whose allocations a call's result lives without
    /// transferring them: the non-transfer `BackedBy` sources of its result paths
    /// (RelationDescriptor.lending), each with the result path it backs and the source
    /// path. A scratch region that backs such an argument's allocations backs the result.
    let internal resultBackingSources ((signature: BoundarySignature), _, relations, _, arguments: MirValue list) =
        RelationDescriptor.lending signature relations
        |> RelationDescriptor.relations
        |> List.collect (function
            | BackedBy(({ Root = ResultRoot } as target), sources) -> sources |> List.map (fun source -> target, source)
            | _ -> [])
        |> List.choose (fun (target, source) ->
            boundaryArgument signature arguments source
            |> Option.map (fun argument -> target, source, argument))

    /// The arguments a call's result borrows, each with the result path it lends and the
    /// argument's source path: the sources of its lending result relations (a view
    /// argument's referent, an owner argument's storage). A store of the result, or of a
    /// part of it the path overlaps, keeps what each one names (G2c3, G2c4, BP-R265).
    let internal resultBorrowTargets ((signature: BoundarySignature), _, relations, _, arguments: MirValue list) =
        RelationDescriptor.lending signature relations
        |> RelationDescriptor.relations
        |> List.collect (function
            | SharedBorrow(({ Root = ResultRoot } as target), sources)
            | ExclusiveBorrow(({ Root = ResultRoot } as target), sources) ->
                sources |> List.map (fun source -> target, source)
            | _ -> [])
        |> List.choose (fun (target, source: BoundaryPlace) ->
            boundaryArgument signature arguments source
            |> Option.map (fun argument -> target, source.Path, argument))

    /// The arguments a call's result borrows (resultBorrowTargets, whatever path each lends).
    let internal resultBorrowSources call =
        resultBorrowTargets call |> List.map (fun (_, _, argument) -> argument)

    /// The arguments a projection of a call's result borrows (BP-R265), each with the
    /// source path it lends from: those whose lent result path the projection's field
    /// selection overlaps (`selection`, read from the
    /// result root by MirFacts.projectionChain). A lent path that names no place of the
    /// result type keeps its source (fail closed). The store-retention check
    /// (BorrowForwarding.storesBorrowedResult) and a closure's stored origins
    /// (BorrowRecovery.callbackNamedOrigins, BP-R271) share it.
    let internal projectedResultBorrowSources
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        resultType
        (selection: PlaceProjection list)
        call
        =
        resultBorrowTargets call
        |> List.filter (fun (lent: BoundaryPlace, _, _) ->
            appendProjections typeDefinitions resultType lent.Path []
            |> Option.forall (fun path -> selectCarrierPath selection path |> Option.isSome))
        |> List.map (fun (_, sourcePath, argument) -> sourcePath, argument)

    // BA2: only borrowed captures can stand for a temporary environment's storage.
    // A Take/copy capture owns its slot there; returning a view of that slot cannot
    // keep the environment alive. Capture-free environments have no local backing.
    let internal borrowedCaptureValues captures =
        (Some [], captures)
        ||> List.fold (fun recovered (_, capture) ->
            let values =
                match BorrowForms.passing capture with
                | ValuePassing.PassedArgument(mode = (Look | Change); value = passed) -> Some [ passed ]
                | ValuePassing.PassedArgument(mode = Take)
                | ValuePassing.NoPassingForm -> None

            Option.map2 (@) recovered values)

    // The closure literal a callable value was created by: the literal itself, or an
    // immutable (`let`) local whose initializer chain reaches one. An immutable local's
    // definition is its only write, so no later assignment, `change` pass, field write or
    // write through a token of it can replace the value it stored (CO-R36).
    let rec private closureCreation
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (immutableLocals: Set<LocalId>)
        (initializers: Map<LocalId, MirValue>)
        visiting
        (value: MirValue)
        =
        match BorrowForms.parts value with
        | ValueParts.Captures captures -> Some captures
        | ValueParts.Wrapped nested -> closureCreation typeDefinitions immutableLocals initializers visiting nested
        | ValueParts.Product _ -> None
        | ValueParts.NoParts ->
            match place typeDefinitions [] value with
            | Some loaded when
                loaded.Projections.IsEmpty
                && value.Kind = MirLoadLocal loaded.Root
                && not (Set.contains loaded.Root visiting)
                && immutableLocals.Contains loaded.Root
                ->
                Map.tryFind loaded.Root initializers
                |> Option.bind (
                    closureCreation typeDefinitions immutableLocals initializers (Set.add loaded.Root visiting)
                )
            | Some _
            | None -> None

    /// C5 (a), CO-R9: the captured values whose backing is a closure environment's
    /// backing, each with whether it is captured by reference (Look/Change: its place)
    /// or held by value (a borrow leaf: what it holds). A callable value's environment
    /// is backed by the union of what its captures hold; None when the environment holds
    /// a by-value capture with owned storage a view could point into (only the
    /// environment backs that), or when the value's creating literal is not known here.
    let internal closureEnvironmentCaptures
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (immutableLocals: Set<LocalId>)
        (initializers: Map<LocalId, MirValue>)
        (callable: MirValue)
        =
        match Map.tryFind callable.Type typeDefinitions with
        | Some { Kind = MirCallable _ } ->
            closureCreation typeDefinitions immutableLocals initializers Set.empty callable
            |> Option.bind (fun captures ->
                (Some [], captures)
                ||> List.fold (fun recovered capture ->
                    let captured =
                        match BorrowForms.passing capture with
                        | ValuePassing.PassedArgument(mode = (Look | Change); value = captured) ->
                            Some(true, captured)
                        | ValuePassing.PassedArgument(mode = Take; value = captured) when
                            borrowLeaf typeDefinitions captured.Type
                            ->
                            Some(false, captured)
                        | ValuePassing.PassedArgument(mode = Take)
                        | ValuePassing.NoPassingForm -> None

                    Option.map2 (fun values value -> values @ [ value ]) recovered captured))
        | _ -> None

    let private computedResultOrigins (context: BorrowOriginFacts) (value: MirValue) (path: string list) =
        let call =
            match BorrowForms.call value with
            | ValueCall.InvokedCall predecessor ->
                Map.tryFind predecessor context.Blocks
                |> Option.bind (fun block -> terminatorCall context.Boundary block.Terminator)
            | ValueCall.DirectCall _
            | ValueCall.ScopeCall _
            | ValueCall.InterfaceCall _
            | ValueCall.CallableCall _
            | ValueCall.NotACall -> directCall context.Boundary value

        call
        |> Option.map (fun (signature, _, relations, _, arguments) ->
            let sources =
                RelationDescriptor.lending signature relations
                |> InferredBorrowOrigin.resultOrigins signature
                |> List.collect (function
                    | result, Some(sources, AccessOrigin(Look | Change)) when
                        result.Path.Length <= path.Length
                        && List.take result.Path.Length path = result.Path
                        ->
                        sources |> List.map (fun source -> source, path |> List.skip result.Path.Length)
                    // The requested value contains the borrowing field (a whole `H` whose
                    // `.S` lends): the value is backed by what that field's relation names
                    // (RR45), so its sources are whole sources of the requested value.
                    | result, Some(sources, AccessOrigin(Look | Change)) when
                        path.Length < result.Path.Length && List.take path.Length result.Path = path
                        ->
                        sources |> List.map (fun source -> source, [])
                    | _ -> [])

            signature, arguments, sources)

    // The place a boundary argument names. A lent element of a fixed array (`Items(arr[i].L)`,
    // BP-R243) names the array's whole place (MirFacts.lentArgumentStorage, BP-R253); its
    // index is not evaluated here (BorrowAffine follows). Every other value names the place
    // `place` gives it.
    let private lentElementPlace (context: BorrowOriginFacts) projections (value: MirValue) =
        let typeDefinitions = context.Boundary.Calls.Definitions

        match
            lentArgumentStorage
                typeDefinitions
                context.Blocks
                (fun local -> Map.tryFind local context.Initializers)
                value
        with
        | Some storage -> place typeDefinitions [] storage
        | None -> place typeDefinitions projections value

    let rec private valueBoundaryAt (context: BorrowOriginFacts) visiting (value: MirValue) (path: string list) =
        let blocks = context.Blocks
        let snapshots = context.Snapshots
        let typeDefinitions = context.Boundary.Calls.Definitions
        let immutableInitializers = context.Initializers
        let place = lentElementPlace context

        let appendPath typeId names place' =
            appendProjections typeDefinitions typeId names place'.Projections
            |> Option.map (fun projections ->
                { place' with
                    Projections = projections })

        let passed =
            match BorrowForms.passing value with
            | ValuePassing.PassedArgument(value = nested) -> nested
            | ValuePassing.NoPassingForm -> value

        // A Copy handle lends its referent value, not its snapshot's slot. Keep
        // that evaluated carrier visible so ordinary store recovery forwards its
        // payload dependencies; aggregate address passing still names the original place.
        // A snapshot of a lending call result (`IdS(mk())`, a callable invoke whose
        // relation names its capture) is followed to that call, whose result origins
        // name what the snapshot borrows.
        let passed =
            if MirParameterPassing.borrowCapable typeDefinitions context.Boundary.FixedArrays passed.Type then
                snapshotSource ignore snapshots visiting passed
            else
                let source = snapshotSource ignore snapshots visiting passed

                if
                    source <> passed
                    && computedResultOrigins context source path
                       |> Option.exists (fun (_, _, sources) -> not sources.IsEmpty)
                then
                    source
                else
                    passed

        let passed = checkedPredecessorValue blocks passed |> Option.defaultValue passed

        // Recover every lending result origin. Borrowed environments name their
        // captures, not temporary environment slots. Missing contracts stay unavailable.
        let callBoundary () =
            computedResultOrigins context passed path
            |> Option.bind (fun (signature, arguments, sources) ->
                sources
                |> function
                    | [] -> None
                    | sources ->
                        (Some [], sources)
                        ||> List.fold (fun recovered (source, suffix) ->
                            let places =
                                BoundarySignature.item signature.HasReceiver source arguments
                                |> Option.bind (fun argument ->
                                    valueBoundaryAt context visiting argument (source.Path @ suffix))

                            Option.map2 (@) recovered places)
                        |> Option.map List.distinct)

        // A closure environment's backing (closureEnvironmentCaptures): a borrowed capture
        // names its place, a by-value borrow leaf its own backing.
        let environmentBacking (callable: MirValue) =
            closureEnvironmentCaptures typeDefinitions context.ImmutableLocals immutableInitializers callable
            |> Option.bind (fun captures ->
                (Some [], captures)
                ||> List.fold (fun recovered (byReference, captured) ->
                    let places =
                        if byReference then
                            place [] captured |> Option.map List.singleton
                        else
                            valueBoundaryAt context visiting captured []

                    Option.map2 (@) recovered places))
            |> Option.map List.distinct

        let direct () =
            match place [] passed |> Option.bind (appendPath passed.Type path) with
            | Some place -> Some [ place ]
            | None ->
                match passed.Kind, path with
                | MirProduct(typeId, fields), name :: rest ->
                    Map.tryFind typeId typeDefinitions
                    |> Option.bind (fun definition ->
                        definition.Fields
                        |> List.tryFind (fun field -> field.Name = name)
                        |> Option.bind (fun field ->
                            fields
                            |> List.tryFind (fst >> (=) field.FieldId)
                            |> Option.bind (snd >> fun nested -> valueBoundaryAt context visiting nested rest)))
                | MirSumCase(typeId, caseId, values), caseName :: rest ->
                    Map.tryFind typeId typeDefinitions
                    |> Option.bind (fun definition ->
                        definition.Cases
                        |> List.tryFind (fun case -> case.CaseId = caseId && case.Name = caseName))
                    |> Option.bind (fun case ->
                        if case.Fields.Length = 1 then
                            let field = case.Fields.Head

                            let rest =
                                match rest with
                                | fieldName :: fieldRest when fieldName = field.Name -> fieldRest
                                | _ -> rest

                            values
                            |> List.tryHead
                            |> Option.bind (fun nested -> valueBoundaryAt context visiting nested rest)
                        else
                            match rest with
                            | fieldName :: fieldRest ->
                                List.zip case.Fields values
                                |> List.tryPick (fun (field, nested) ->
                                    if field.Name = fieldName then
                                        Some(valueBoundaryAt context visiting nested fieldRest)
                                    else
                                        None)
                                |> Option.flatten
                            | [] -> None)
                | MirBinary(operand, (MirSpanPrefix | MirSpanSuffix | MirSpanSlice | MirMutableSpanSlice), _), _ ->
                    valueBoundaryAt context visiting operand path
                | MirTransfer(_, _, nested), _ -> valueBoundaryAt context visiting nested path
                | MirClosedThunk _, [] -> environmentBacking passed
                | _ -> callBoundary ()

        match passed.Kind, path with
        // A callable local created by a closure literal in this body lends what its
        // captures hold (C5 (a)): an environment of borrowed captures and by-value views
        // names their backing, so `let f = || Id(s); l.AddReserved(f())` borrows `s`'s
        // referent, not `f`. An environment holding owned storage keeps naming `f`.
        | MirLoadLocal local, [] when not (Set.contains local visiting) ->
            environmentBacking passed |> Option.orElseWith direct
        | MirLoadLocal local, _ :: _ when not (Set.contains local visiting) ->
            match Map.tryFind passed.Type typeDefinitions, Map.tryFind local immutableInitializers with
            | Some { Kind = MirViewStruct }, Some initializer ->
                valueBoundaryAt context (Set.add local visiting) initializer path
                |> Option.orElseWith direct
            | _ -> direct ()
        | _ -> direct ()


    // The actual sources a boundary argument names, including computed borrowed
    // results. None means unavailable backing; Some [] is a known empty environment.
    let internal boundaryPlaces (context: BorrowOriginFacts) signature arguments boundary =
        let valueBoundary = valueBoundaryAt context Set.empty

        boundaryArgument signature arguments boundary
        |> Option.bind (fun argument -> valueBoundary argument boundary.Path)

    // Access/event targets must name one physical place; result loans retain the
    // complete finite source set through boundaryPlaces instead.
    let internal boundaryPlace (context: BorrowOriginFacts) signature arguments boundary =
        boundaryPlaces context signature arguments boundary
        |> Option.bind (function
            | [ place ] -> Some place
            | _ -> None)


    // A string literal's bytes are static data: a result that borrows such an argument
    // is backed by storage that outlives every local, so the call issues no loan for it.
    let internal staticBoundary (context: BorrowOriginFacts) signature (arguments: MirValue list) boundary =
        let rec literal (value: MirValue) =
            match value.Kind with
            | _ when MirValue.isStaticConstant value -> true
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested) -> literal nested
            | _ ->
                let source = snapshotSource ignore context.Snapshots Set.empty value
                source <> value && literal source

        boundaryArgument signature arguments boundary |> Option.exists literal

    let private invokedCall (context: BorrowOriginFacts) predecessor =
        let blocks = context.Blocks
        let terminatorCall = terminatorCall context.Boundary

        Map.tryFind predecessor blocks
        |> Option.bind (fun block -> terminatorCall block.Terminator)


    let internal resolvedCall (context: BorrowOriginFacts) (value: MirValue) =
        let invokedCall = invokedCall context
        let blocks = context.Blocks
        let typeDefinitions = context.Boundary.Calls.Definitions
        let callable = callable context.Boundary.Calls
        let directCall = directCall context.Boundary

        match BorrowForms.call value, BorrowForms.invokeFailure value with
        // Decision FR1: an invoke's failure payload is the call's second exit value. A callee
        // that states failure facts reads, for this value, as a call whose result facts are
        // those facts (result-shaped); one that states none keeps the payload unresolved
        // (an owned payload, as before FR1).
        | ValueCall.NotACall, Some predecessor ->
            invokedCall predecessor
            |> Option.bind (fun (signature, _, relations, access, arguments) ->
                let failure = RelationDescriptor.failure relations

                if (RelationDescriptor.relations failure).IsEmpty then
                    None
                else
                    Some(signature, value.Type, failure, access, arguments))
        | ValueCall.InvokedCall predecessor, _ ->
            invokedCall predecessor
            |> Option.orElseWith (fun () ->
                Map.tryFind predecessor blocks
                |> Option.bind (fun block -> initializationDescriptor typeDefinitions block.Terminator)
                |> Option.bind (fun (arrayType, target, captures, _) ->
                    callable target captures
                    |> Option.map (fun (receiver, _, relations, access, arguments) ->
                        receiver, arrayType, relations, access, arguments)))
        | ValueCall.DirectCall _, _
        | ValueCall.ScopeCall _, _
        | ValueCall.InterfaceCall _, _
        | ValueCall.CallableCall _, _
        | ValueCall.NotACall, None -> directCall value

    // A call's failure disposition is authenticated with its callee contract. Keep
    // this lookup beside resolvedCall so borrowing consumers share the same call forms.
    let private targetTakeFailureDispositions (context: BorrowBoundaryFacts) target =
        context.Calls.FunctionAt target
        |> Option.map _.TakeFailureDispositions
        |> Option.orElseWith (fun () ->
            Map.tryFind target context.Calls.Imports |> Option.map _.TakeFailureDispositions)

    let private interfaceTakeFailureDispositions
        (context: BorrowBoundaryFacts)
        (interfaceId: InterfaceId)
        (target: FunctionId)
        =
        Map.tryFind target context.Calls.InterfaceMethods
        |> Option.bind (fun (owner, _, method') ->
            if owner = interfaceId then
                Some method'.TakeFailureDispositions
            else
                None)

    let private terminatorTakeFailureDispositions (context: BorrowBoundaryFacts) (terminator: MirTerminator option) =
        match terminator with
        | Some(MirInvoke(target, _, _, _))
        | Some(MirInvokeNoPanic(target, _, _))
        | Some(MirInvokePanic(target, _, _, _))
        | Some(MirInvokeFailurePanic(target, _, _, _, _)) -> targetTakeFailureDispositions context target
        | Some(MirInterfaceInvoke(_, interfaceId, target, _, _, _, _))
        | Some(MirInterfaceInvokeNoPanic(_, interfaceId, target, _, _, _))
        | Some(MirInterfaceInvokePanic(_, interfaceId, target, _, _, _, _))
        | Some(MirInterfaceInvokeFailurePanic(_, interfaceId, target, _, _, _, _, _)) ->
            interfaceTakeFailureDispositions context interfaceId target
        | Some(MirCallableInvoke _)
        | Some(MirBoxCreate _)
        | Some(MirSystemBoxAllocate _)
        | Some(MirListReserve _)
        | Some(MirSystemListReserve _)
        | Some(MirSmallListAdd _)
        | Some(MirSmallListSet _)
        | Some(MirCheckedBinary _)
        | Some(MirCheckedBinaryFailure _)
        | Some(MirCheckedRefCount _)
        | Some(MirTryResult _)
        | Some(MirReturn _)
        | Some(MirFail _)
        | Some(MirPanic)
        | Some(MirTrap)
        | Some(MirGoto _)
        | Some(MirBranch _)
        | Some(MirUnreachable)
        | None -> None

    let private failureDispositionsAtArgument
        (signature: BoundarySignature)
        (arguments: MirValue list)
        dispositions
        argumentIndex
        =
        match
            List.tryItem argumentIndex signature.ParameterModes, List.tryItem argumentIndex arguments, dispositions
        with
        | Some Take, Some _, Some callDispositions ->
            callDispositions |> List.tryFind (fst >> (=) argumentIndex) |> Option.map snd
        | _ -> None

    let internal takeFailureDispositions (context: BorrowOriginFacts) (value: MirValue) argumentIndex =
        let calls = context.Boundary

        let dispositions =
            match BorrowForms.call value with
            | ValueCall.DirectCall(target, _)
            | ValueCall.ScopeCall(target, _) -> targetTakeFailureDispositions calls target
            | ValueCall.InterfaceCall(_, interfaceId, target, _, _) ->
                interfaceTakeFailureDispositions calls interfaceId target
            | ValueCall.InvokedCall predecessor ->
                Map.tryFind predecessor context.Blocks
                |> Option.bind (fun block -> terminatorTakeFailureDispositions calls block.Terminator)
            | ValueCall.CallableCall _
            | ValueCall.NotACall -> None

        resolvedCall context value
        |> Option.bind (fun (signature, _, _, _, arguments) ->
            failureDispositionsAtArgument signature arguments dispositions argumentIndex)

    let internal terminatorTakeFailureDispositionsAt
        (context: BorrowOriginFacts)
        (terminator: MirTerminator option)
        argumentIndex
        =
        terminatorCall context.Boundary terminator
        |> Option.bind (fun (signature, _, _, _, arguments) ->
            let dispositions = terminatorTakeFailureDispositions context.Boundary terminator
            failureDispositionsAtArgument signature arguments dispositions argumentIndex)

    let internal resolvedParameterRoles (context: BorrowOriginFacts) (value: MirValue) =
        let calls = context.Boundary.Calls

        let targetRoles target =
            calls.FunctionAt target
            |> Option.map (fun function' -> function'.Parameters |> List.map _.Role)
            |> Option.orElseWith (fun () -> Map.tryFind target calls.Imports |> Option.map _.ParameterRoles)
            |> Option.orElseWith (fun () ->
                Map.tryFind target calls.InterfaceMethods
                |> Option.map (fun (_, _, method') -> method'.ParameterRoles))

        let terminatorRoles =
            function
            | Some(MirInvoke(target, _, _, _))
            | Some(MirInvokeNoPanic(target, _, _))
            | Some(MirInvokePanic(target, _, _, _))
            | Some(MirInvokeFailurePanic(target, _, _, _, _)) -> targetRoles target
            | Some(MirInterfaceInvoke(_, _, target, _, _, _, _))
            | Some(MirInterfaceInvokeNoPanic(_, _, target, _, _, _))
            | Some(MirInterfaceInvokePanic(_, _, target, _, _, _, _))
            | Some(MirInterfaceInvokeFailurePanic(_, _, target, _, _, _, _, _)) -> targetRoles target
            | Some(MirBoxCreate(_, ownerType, _, _, _, _))
            | Some(MirSystemBoxAllocate(_, ownerType, _, _, _, _)) ->
                storageOwnerParameterRoles calls.Definitions ownerType
            | Some(MirListReserve _)
            | Some(MirSystemListReserve _)
            | Some(MirSmallListAdd _)
            | Some(MirSmallListSet _)
            | Some(MirCheckedBinary _)
            | Some(MirCheckedBinaryFailure _)
            | Some(MirCheckedRefCount _)
            | Some(MirTryResult _)
            | Some(MirReturn _)
            | Some(MirFail _)
            | Some(MirPanic)
            | Some(MirTrap)
            | Some(MirGoto _)
            | Some(MirBranch _)
            | Some(MirUnreachable)
            | Some(MirCallableInvoke _)
            | None -> None

        match BorrowForms.call value with
        | ValueCall.DirectCall(target, _)
        | ValueCall.ScopeCall(target, _) -> targetRoles target
        | ValueCall.InterfaceCall(_, _, target, _, _) -> targetRoles target
        | ValueCall.InvokedCall predecessor ->
            Map.tryFind predecessor context.Blocks
            |> Option.bind (fun block -> terminatorRoles block.Terminator)
        | ValueCall.CallableCall _
        | ValueCall.NotACall -> None


    /// A call as relation inference reads it (MirRelationInference's resolveCall): its
    /// boundary, relations and arguments, and whether it is a foreign import, whose
    /// result without relations borrows nothing. The summary scheduler (P3) and the
    /// export check (P6) resolve calls through this one reading, so a re-derivation of
    /// an admitted body sees the calls its contract was inferred from.
    let internal inferenceCall (context: BorrowOriginFacts) (value: MirValue) =
        let imports = context.Boundary.Calls.Imports

        let foreignTarget target =
            Map.tryFind target imports |> Option.exists (fun callee -> callee.Ffi.IsSome)

        // Only an import's target can be foreign. Interface methods, callables (whose contract
        // is their type's) and the trusted callback-scope function are Buk contracts: false
        // keeps their declared relations, the conservative reading.
        let isForeign =
            match BorrowForms.call value with
            | ValueCall.DirectCall(target, _) -> foreignTarget target
            | ValueCall.InvokedCall predecessor ->
                Map.tryFind predecessor context.Blocks
                |> Option.exists (fun block ->
                    match block.Terminator with
                    | Some(MirInvoke(target, _, _, _))
                    | Some(MirInvokeNoPanic(target, _, _))
                    | Some(MirInvokePanic(target, _, _, _))
                    | Some(MirInvokeFailurePanic(target, _, _, _, _)) -> foreignTarget target
                    | _ -> false)
            | ValueCall.ScopeCall _
            | ValueCall.InterfaceCall _
            | ValueCall.CallableCall _
            | ValueCall.NotACall -> false

        let contract = readsContract (fun block -> Map.tryFind block context.Blocks) value

        resolvedCall context value
        |> Option.map (fun ((signature: BoundarySignature), resultType, relations, _, arguments) ->
            let relations =
                if contract then
                    contractBacking context.Boundary.Calls signature resultType relations arguments
                else
                    relations

            signature, resultType, relations, arguments, isForeign)

    let borrowsResult ((signature: BoundarySignature), _, relations, _, _) =
        RelationDescriptor.lending signature relations
        |> RelationDescriptor.relations
        |> List.exists (function
            | SharedBorrow({ Root = ResultRoot }, _)
            | ExclusiveBorrow({ Root = ResultRoot }, _)
            | BackedBy({ Root = ResultRoot }, _)
            | InvalidatedBy({ Root = ResultRoot }, _)
            | RetainedUntil({ Root = ResultRoot }, _)
            | GenerationBound({ Root = ResultRoot }, _) -> true
            | _ -> false)


    let ownsResult (_, _, relations, _, _) =
        RelationDescriptor.relations relations
        |> List.exists (function
            | Owned { Root = ResultRoot; Path = [] } -> true
            | _ -> false)

    /// Whether a call's facts describe its result: owned, lending or transferring (BA1).
    /// A described result carries no argument's loans beyond what the facts name.
    let describesResult call =
        ownsResult call
        || borrowsResult call
        || not (resultTransfers call).IsEmpty
        || not (resultPriorPayloads call).IsEmpty


    /// The calls one program point makes, the (target, source) retention pairs each
    /// one's contract states (CARRIED-LOAN-CONTAINERS-001) and the access summary the call
    /// applies (appliedAccessSummary; None for a container mutator): an instruction's direct calls,
    /// or a terminator's call or container mutator (MirFacts.mutatorRetention). The pairs
    /// are RelationDescriptor.retentions (stated, inferred, or a mutator's); a foreign or
    /// runtime-link import, which no verification covers, keeps every Take and Look
    /// argument in every Change argument unless its contract states retention (BA1:
    /// unknown is not independence). Interface slots and callable types retain nothing
    /// unless they state it: their implementations must refine them (SEM356, SEM359).
    let internal retainingCalls (boundary: BorrowBoundaryFacts) (instruction: MirInstruction option) roots terminator =
        let unverified target =
            Map.tryFind target boundary.Calls.Imports
            |> Option.exists (fun callee -> callee.Ffi.IsSome || callee.RuntimeLinkRole.IsSome)

        let unverifiedValue value =
            match BorrowForms.call value with
            | ValueCall.DirectCall(target, _) -> unverified target
            | ValueCall.ScopeCall _
            | ValueCall.InterfaceCall _
            | ValueCall.CallableCall _
            | ValueCall.InvokedCall _
            | ValueCall.NotACall -> false

        let retained
            unverifiedCall
            (signature: BoundarySignature, relations, summary: AccessSummary option, arguments: MirValue list)
            =
            let pairs =
                match RelationDescriptor.retentions signature relations with
                | [] when unverifiedCall -> BoundarySignature.conservativeRetentions signature
                | pairs -> pairs

            signature, pairs, summary, arguments

        // A callback that receives an operand's elements retains them as it retains its
        // trailing Take parameter (MirOperation.callbackArguments, C1 F-1b).
        let callbacks = roots |> List.collect MirOperation.elementCallbacks

        let directCalls =
            [ for value in roots |> List.collect values do
                  match directCall boundary value with
                  | Some(signature, _, relations, summary, arguments) ->
                      yield
                          retained
                              (unverifiedValue value)
                              (signature, relations, summary, MirOperation.callbackArguments callbacks value arguments)
                  | None -> () ]

        match instruction with
        | Some _ -> directCalls
        | None ->
            let unverifiedCall =
                match terminator with
                | Some(MirInvoke(target, _, _, _))
                | Some(MirInvokeNoPanic(target, _, _))
                | Some(MirInvokePanic(target, _, _, _))
                | Some(MirInvokeFailurePanic(target, _, _, _, _)) -> unverified target
                | _ -> false

            // A terminator's operands may hold direct calls of their own, evaluated before it
            // (`1 + Put(change h, s)` sequences Put inside the checked addition): their
            // retentions hold wherever the result is consumed (BP-R199).
            (terminatorCall boundary terminator
             |> Option.map (fun (signature, _, relations, summary, arguments) ->
                 signature, relations, summary, arguments)
             |> Option.orElse (
                 MirFacts.mutatorRetention terminator
                 |> Option.map (fun (signature, relations, arguments) -> signature, relations, None, arguments)
             )
             |> Option.map (retained unverifiedCall)
             |> Option.toList)
            @ directCalls

    /// The place a retention's Change argument names: its own place (`ownPlace`: the
    /// argument place, which names a field through a fixed-array element, `change hs[0].S`,
    /// where the caller knows the affine facts), or for an element reached through a
    /// checked index, the indexed array (a covering place).
    let rec internal retentionTargetPlace
        (blocks: Map<BlockId, MirBlock>)
        (ownPlace: MirValue -> Place option)
        (argument: MirValue)
        =
        match argument.Kind with
        | MirPass(_, _, _, _, nested) -> retentionTargetPlace blocks ownPlace nested
        | MirInvokeSuccess predecessor ->
            match Map.tryFind predecessor blocks |> Option.bind _.Terminator with
            | Some(MirCheckedBinary(operand, MirFixedArrayIndex, _, _, _, _)) ->
                retentionTargetPlace blocks ownPlace operand
            | _ -> None
        | _ -> ownPlace argument

    let eventPlace =
        function
        | NextChange place
        | Reset place
        | Rewind place
        | Release place -> place


    let invalidationLoanKind =
        function
        | NextChange _ -> InvalidationLoan
        | Reset _ -> ResetInvalidationLoan
        | Rewind _ -> RewindInvalidationLoan
        | Release _ -> ReleaseInvalidationLoan


    let retentionLoanKind =
        function
        | NextChange _ -> NextChangeRetentionLoan
        | Reset _ -> ResetRetentionLoan
        | Rewind _ -> RewindRetentionLoan
        | Release _ -> ReleaseRetentionLoan


    let eventAccessKind =
        function
        | NextChange _ -> WriteAccess
        | Reset _ -> ResetAccess
        | Rewind _ -> RewindAccess
        | Release _ -> ReleaseAccess


    let unsupportedBoundary (_, _, relations, _, _) =
        RelationDescriptor.relations relations
        |> List.exists (function
            | SharedBorrow({ Root = ResultRoot }, _)
            | ExclusiveBorrow({ Root = ResultRoot }, _)
            | BackedBy({ Root = ResultRoot }, _)
            | InvalidatedBy({ Root = ResultRoot }, _)
            | RetainedUntil({ Root = ResultRoot }, _)
            | GenerationBound({ Root = ResultRoot }, _)
            | PriorBackedBy({ Root = ResultRoot }, _) -> false
            | InvalidatedBy(target, event) when target = eventPlace event -> false
            // Retention into a Change input: callRetentions reads it.
            | BackedBy _ as relation when RelationDescriptor.isRetention relation -> false
            | SharedBorrow _
            | ExclusiveBorrow _
            | BackedBy _
            | InvalidatedBy _
            | RetainedUntil _
            | GenerationBound _
            | PriorBackedBy _ -> true
            | _ -> false)
