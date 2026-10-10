// What this file is:
// StorageBinding owns bound storage-operation construction from admitted facts.
// What it does:
// Builds generated collection cleanup headers and bodies for the selected
// discharge/release operation, using the declaration driver's allocated IDs.
// Classifies cleanup demands and local unary members; supplies callback requirements,
// splits creation arguments, checks discharge targets and completes storage calls.
// Expands for loops through the one Iterator/Next/Some protocol; the public ForLoopMembers
// module owns the member names that expansion calls, which the compiler's member demand
// (DependencyImports.memberDemand, decision MR6) includes.
// Why and how:
// The driver retains cache checks, resource demands, identity allocation and
// publication. This owner constructs the exact Take receiver and cleanup body
// without recursively binding declarations or adding implicit destruction.
namespace Buk.Semantics

open Buk.Base
open Buk.SourceSyntax

/// The member names a `for` loop's expansion calls although the source never writes them. A
/// consumer's member demand includes them whenever it has a `for` (decision MR6), so a
/// dependency conformance that supplies them is admitted as if the call were written.
[<RequireQualifiedAccess>]
module ForLoopMembers =
    [<Literal>]
    let Iter = "Iter"

    [<Literal>]
    let IntoIter = "IntoIter"

    [<Literal>]
    let Next = "Next"

    let all = [ Iter; IntoIter; Next ]

[<RequireQualifiedAccess>]
module internal StorageBinding =
    open BindingModel

    let drainCallback unitType payloadType : CallbackRequirements =
        { Owner = "SmallList.Drain"
          Parameters = [ Take, Take, payloadType ]
          ResultType = Some unitType
          FailureType = None
          InferFailureType = false
          CloseEnvironment = false
          Repeatable = true
          AllowChangeCapture = true
          RequireNonBlocking = false
          RequiredEffects = None
          RequireSafe = true
          CallableContract = None }

    let initializerCallback indexType payloadType : CallbackRequirements =
        { Owner = "OwnedArray.Create"
          Parameters = [ Look, Take, indexType ]
          ResultType = Some payloadType
          FailureType = None
          InferFailureType = false
          CloseEnvironment = false
          Repeatable = true
          AllowChangeCapture = true
          RequireNonBlocking = false
          RequiredEffects = None
          RequireSafe = false
          CallableContract = None }

    type CollectionCleanupDemand =
        | NoCollectionCleanup
        | PayloadCleanup of TypeId * BoundUnaryOperator
        | ReferenceCleanup of BoundUnaryOperator
        | IteratorCleanup of TypeId

    // Classification requests only the dependency needed by the actual shape.
    // In particular, an iterator first completes its representation; it must not
    // recursively treat an arbitrary representation as another collection owner.
    let collectionCleanupDemand (definition: SemanticTypeDefinition) =
        match definition.Kind with
        | ListType payload
        | OwnedArrayType payload -> PayloadCleanup(payload, BoundListDischargeRemaining)
        | SmallListType(payload, _, _) -> PayloadCleanup(payload, BoundSmallListDischargeRemaining)
        | SharedType _ -> ReferenceCleanup BoundSharedRelease
        | WeakType _ -> ReferenceCleanup BoundWeakRelease
        | SmallListIteratorType representation -> IteratorCleanup representation
        | _ -> NoCollectionCleanup

    let iteratorCleanupPayload (definition: SemanticTypeDefinition option) =
        match definition with
        | Some { Kind = SmallListType(payload, _, _) } -> Some payload
        | _ -> None

    let collectionCleanup
        unitType
        (definition: SemanticTypeDefinition)
        operation
        cleanupName
        functionId
        bodyId
        ownerLocal
        returnLocal
        =
        let range = definition.Origin

        let cleanupToken =
            { Kind = Identifier
              Text = cleanupName
              Range = range }

        let syntax =
            { FunctionSignatures.emptySyntax () with
                Attributes =
                    [ { Kind = Identifier
                        Text = "cleanup"
                        Range = range } ]
                Name = Some cleanupToken
                Receiver = Some Take
                DeclarationOnly = false
                Range = range }

        let parameter =
            { LocalId = ownerLocal
              Name = "self"
              Role = Ordinary
              Mode = Take
              Type = definition.TypeId
              Origin = range }

        let header =
            { Syntax = syntax
              FunctionId = functionId
              BodyId = bodyId
              Name = cleanupName
              Exported = true
              CExported = false
              ConcurrencyPrimitive = None
              RuntimeLinkRole = None
              CompilerPrimitive = None
              OwnerTypeId = Some definition.TypeId
              ConformanceId = None
              IsCleanup = true
              HasReceiver = true
              GenericParameters = []
              GenerativeParameter = None
              Constraints = []
              ParameterNames = [ "self" ]
              ParameterRoles = [ Ordinary ]
              ParameterModes = [ Take ]
              ParameterTypes = [ definition.TypeId ]
              ResultType = unitType
              FailureType = None
              Pure = false
              NoAlloc = true
              NonBlocking = false
              NoPanic = true
              NoTrap = true
              DeclaredEffects =
                { Domains = Set.empty
                  DomainsSpecified = false
                  Blocking = None }
              ExecutionCeiling = Inferred
              Relations = RelationDescriptor.independent
              AccessSummary = AccessSummary.independent }

        let owner =
            { Kind = BoundLocal ownerLocal
              Type = definition.TypeId
              Origin = range }

        let discharge =
            { Kind =
                BoundUnary(
                    operation,
                    { Kind = BoundTransfer(true, None, owner)
                      Type = definition.TypeId
                      Origin = range }
                )
              Type = unitType
              Origin = range }



        let function' =
            { FunctionId = functionId
              BodyId = bodyId
              Name = cleanupName
              Exported = true
              CExported = false
              UnsafeCallerObligation = false
              ConcurrencyPrimitive = None
              RuntimeLinkRole = None
              CompilerPrimitive = None
              OwnerTypeId = Some definition.TypeId
              ConformanceId = None
              IsCleanup = true
              HasReceiver = true
              Pure = false
              NoAlloc = true
              NonBlocking = false
              Infallible = false
              NoPanic = false
              NoTrap = false
              Effects = Set.empty
              Blocking = BlockingUnknown
              ActualExecution = Direct
              PublishedExecution = Direct
              EntersRuntimeHost = false
              Relations = RelationDescriptor.independent
              AccessSummary = AccessSummary.independent
              Parameters = [ parameter ]
              TakeFailureDispositions = []
              ResultType = unitType
              FailureType = None
              Body =
                { ResultType = unitType
                  FailureType = None
                  Parameters = [ parameter ]
                  Statements =
                    [ BoundExpressionStatement(discharge, range)
                      BoundReturn(
                          returnLocal,
                          { Kind = BoundUnitConstant
                            Type = unitType
                            Origin = range },
                          range
                      ) ] }
              Origin = range }

        header, function'

    let create range ownerType payloadType failure values =
        { Kind = BoundBoxCreate(payloadType, failure, values)
          Type = ownerType
          Origin = range }

    let dischargeArguments arguments =
        arguments
        |> List.partition (function
            | LabeledExpression(label, _, _) -> label.Text = "discharge"
            | _ -> false)

    // Labels do not advance the positional count. Select the second positional
    // expression and preserve every other argument in its original order.
    let ownedArrayInitializer arguments =
        let rec separate positional kept remaining =
            match remaining with
            | [] -> None
            | (LabeledExpression _ as argument) :: rest -> separate positional (argument :: kept) rest
            | argument :: rest when positional = 0 -> separate 1 (argument :: kept) rest
            | initializer :: rest -> Some(initializer, List.rev kept @ rest)

        separate 0 [] arguments

    let private dischargePass usizeType range discharge =
        { Kind = BoundPass(2, Look, false, None, discharge)
          Type = usizeType
          Origin = range }

    let listCreate usizeType range discharge (created: BoundExpression) =
        match created.Kind with
        | BoundBoxCreate(payload, failure, values) ->
            { created with
                Kind = BoundBoxCreate(payload, failure, values @ [ dischargePass usizeType range discharge ]) }
        | _ -> invalidOp "verified List.Create did not bind a storage creation"

    let ownedArrayCreate usizeType range discharge initialize (created: BoundExpression) =
        match created.Kind with
        | BoundBoxCreate(payload, failure, values) ->
            { created with
                Kind =
                    BoundBoxCreate(payload, failure, values @ [ dischargePass usizeType range discharge; initialize ]) }
        | _ -> invalidOp "verified OwnedArray.Create did not bind storage creation"

    let dischargeTargets unitType payloadType (targets: FunctionHeader list) =
        targets
        |> List.filter (fun target ->
            target.GenericParameters.IsEmpty
            && not target.HasReceiver
            && target.ParameterRoles = [ Ordinary ]
            && target.ParameterModes = [ Take ]
            && target.ParameterTypes = [ payloadType ]
            && target.ResultType = unitType
            && target.FailureType.IsNone
            && target.NoAlloc
            && target.NoPanic
            && target.NoTrap
            && target.ExecutionCeiling <> RequiresSuspending)
        |> List.distinctBy _.FunctionId

    let statelessProvider (definition: SemanticTypeDefinition option) =
        definition
        |> Option.exists (fun definition ->
            match definition.Kind with
            | StructType
            | ViewStructType
            | EnumType
            | FlagsEnumType
            | UnionType
            | FailureSetType _ ->
                definition.Fields.IsEmpty
                && (definition.Cases |> List.forall (fun case -> case.Fields.IsEmpty))
            | _ -> false)

    let dischargeProviderError tree range owner =
        diagnostic
            "SEM227"
            tree
            range
            $"{owner} discharge provider must have one stateless nominal noalloc/no_panic/no_trap consuming capability method"

    let selectDischarge tree range owner (candidates: BoundExpression list) =
        match candidates with
        | [ candidate ] -> Ok candidate
        | [] ->
            Error(diagnostic "SEM227" tree range $"resource-bearing {owner} requires a lexical Discharge[T] capability")
        | _ -> Error(diagnostic "SEM145" tree range "ambiguous lexical Discharge[T] capability")

    let smallListIteratorPayload (definition: SemanticTypeDefinition option) =
        match definition with
        | Some { Kind = SmallListType(payload, _, _) } -> payload
        | _ -> invalidOp "authenticated SmallList iterator has no SmallList representation"

    // Next removes the first residual element; the driver resolves Option[T]
    // before binding the mutable iterator receiver.
    let smallListNext usizeType range resultType receiver =
        { Kind =
            BoundBinary(
                receiver,
                BoundSmallListRemove,
                { Kind = BoundUnsignedConstant 0UL
                  Type = usizeType
                  Origin = range }
            )
          Type = resultType
          Origin = range }

    // Ordinary storage transfer checks retirement before an active defer. Argument
    // passing has a different diagnostic order, so its fieldTake check is separate.
    // The expression already bound and Copy checks already passed in the driver.
    let transferOwner
        tree
        (state: BodyBindingState)
        (token: Token)
        range
        (value: BoundExpression)
        (local: LocalBinding)
        =
        if not local.Available then
            Error(diagnostic "SEM117" tree token.Range $"binding '{token.Text}' was retired")
        elif state.DeferredLocals.Contains local.Id then
            Error(diagnostic "SEM155" tree token.Range $"binding '{token.Text}' is required by an active defer")
        else
            BodyState.transferAuthority tree state token.Range local
            |> Result.map (fun () -> BodyState.transferStorageLocal state local range value)

    type UnaryResult =
        | ReceiverResult
        | ExactResult of TypeId
        | AppliedResult of BuiltinTypeTemplate * TypeId

    // Read contracts are shared by local, general and view receivers. Upgrade
    // requests Option[Shared[T]] before receiver binding; release transfers the
    // bound local. Those distinct evaluation transitions stay in the driver.
    let trySharedRead kind name =
        match kind, name with
        | SharedType payload, "Get" -> Some(BoundSharedGet, AppliedResult(BuiltinView, payload))
        | SharedType _, "Retain" -> Some(BoundSharedRetain, ReceiverResult)
        | SharedType payload, "Downgrade" -> Some(BoundSharedDowngrade, AppliedResult(BuiltinWeak, payload))
        | _ -> None

    type SharedMember =
        | ReadShared of BoundUnaryOperator * UnaryResult
        | UpgradeWeak of TypeId
        | ReleaseClaim of BoundUnaryOperator

    let trySharedMember kind name =
        match trySharedRead kind name with
        | Some(operation, result) -> Some(ReadShared(operation, result))
        | None ->
            match kind, name with
            | SharedType _, "Release" -> Some(ReleaseClaim BoundSharedRelease)
            | WeakType payload, "Upgrade" -> Some(UpgradeWeak payload)
            | WeakType _, "Release" -> Some(ReleaseClaim BoundWeakRelease)
            | _ -> None

    type LocalTransferContract =
        { Operation: BoundUnaryOperator
          Result: UnaryResult
          CheckCopy: bool }

    // IntoIter and Box.IntoInner check an active defer before receiver binding. SmallList requests
    // its iterator representation before asking whether Copy preserves the local;
    // storage-owning collections always transfer. Discharge has no defer guard.
    let tryLocalTransfer unitType tree range deferredName (definition: SemanticTypeDefinition option) name =
        let contract operation result checkCopy =
            Some(
                Ok
                    { Operation = operation
                      Result = result
                      CheckCopy = checkCopy }
            )

        let deferGuarded operation result checkCopy =
            match deferredName with
            | Some name ->
                Some(Error(diagnostic "SEM155" tree range $"binding '{name}' is required by an active defer"))
            | None -> contract operation result checkCopy

        match definition |> Option.map _.Kind, name with
        | Some(ListType _ | OwnedArrayType _), "DischargeRemaining" ->
            contract BoundListDischargeRemaining (ExactResult unitType) false
        // Box.IntoInner(take self): T retires the Box binding (a later use is SEM117),
        // so a Box an active defer still needs cannot be taken (SEM155).
        | Some(BoxType payload), "IntoInner" -> deferGuarded BoundBoxIntoInner (ExactResult payload) false
        | Some(ListType _ | OwnedArrayType _), "IntoIter" -> deferGuarded BoundListIntoIter ReceiverResult false
        | Some(SmallListType _), "IntoIter" ->
            deferGuarded BoundSmallListIntoIter (AppliedResult(BuiltinSmallListIterator, definition.Value.TypeId)) true
        | _ -> None

    // Box.IntoInner consumes ownership. Local receivers retire through
    // tryLocalTransfer; computed owners use the same transfer in the driver.
    // A view lends its Box and cannot transfer ownership.
    let boxIntoInnerProblem tree range (tryOwnerDefinition: TypeId -> SemanticTypeDefinition option) kind name =
        let isBox owner =
            match tryOwnerDefinition owner |> Option.map _.Kind with
            | Some(BoxType _) -> true
            | _ -> false

        match kind, name with
        | Some(ViewType owner | MutViewType owner), "IntoInner" when isBox owner ->
            Some(diagnostic "SEM207" tree range "Box.IntoInner cannot take a Box through a view")
        | _ -> None

    type LocalUnaryContract =
        { Operation: BoundUnaryOperator
          Result: UnaryResult
          RequiresUnsafe: bool }

    // These local no-argument members all bind the receiver before requesting
    // their result type. Mutable admission precedes that binding; pointer results
    // are requested only after unsafe admission. Other member families keep their
    // different demand/transfer order in the ordinary driver.
    let tryLocalUnary
        (builtins: BuiltinTypes)
        tree
        range
        mutableLocal
        (definition: SemanticTypeDefinition option)
        name
        =
        let ordinary operation result =
            Some(
                Ok
                    { Operation = operation
                      Result = result
                      RequiresUnsafe = false }
            )

        let mutableOperation message operation result =
            if mutableLocal then
                ordinary operation result
            else
                Some(Error(diagnostic "SEM202" tree range message))

        let pointer operation template payload =
            Some(
                Ok
                    { Operation = operation
                      Result = AppliedResult(template, payload)
                      RequiresUnsafe = true }
            )

        match definition |> Option.map _.Kind, name with
        | Some(BoxType payload), "Get" -> ordinary BoundBoxGet (AppliedResult(BuiltinView, payload))
        | Some(BoxType payload), "GetMut" ->
            mutableOperation
                "Box.GetMut requires a mutable owner"
                BoundBoxGetMut
                (AppliedResult(BuiltinMutView, payload))
        | Some(SpanType _), "Count" -> ordinary BoundSpanCount (ExactResult builtins.USize)
        | Some(MutableSpanType _), "Count" -> ordinary BoundMutableSpanCount (ExactResult builtins.USize)
        | Some(MutableSpanType payload), "AsSpan" ->
            ordinary BoundMutableSpanAsSpan (AppliedResult(BuiltinSpan, payload))
        | Some(SpanType payload), "AsPointer" -> pointer BoundSpanAsPointer BuiltinPtr payload
        | Some(MutableSpanType payload), "AsPointer" -> pointer BoundMutableSpanAsPointer BuiltinMutPtr payload
        | Some(SpanType _), "Iter" -> ordinary BoundSpanIter ReceiverResult
        | Some(MutableSpanType payload), "Iter" -> ordinary BoundMutableSpanIter (AppliedResult(BuiltinSpan, payload))
        | Some(MutableSpanType _), "Mut" ->
            mutableOperation "MutableSpan.Mut requires a mutable span" BoundMutableSpanMut ReceiverResult
        | Some(ListType _ | OwnedArrayType _), "Count" -> ordinary BoundListCount (ExactResult builtins.USize)
        | Some(ListType _), "Capacity" -> ordinary BoundListCapacity (ExactResult builtins.USize)
        | Some(ListType _ | OwnedArrayType _), "IsEmpty" -> ordinary BoundListIsEmpty (ExactResult builtins.Bool)
        | Some(ListType payload | OwnedArrayType payload), ("AsSpan" | "Iter") ->
            ordinary BoundListAsSpan (AppliedResult(BuiltinSpan, payload))
        | Some(ListType payload | OwnedArrayType payload), "AsMutableSpan" ->
            mutableOperation
                "AsMutableSpan requires a mutable collection"
                BoundListAsMutableSpan
                (AppliedResult(BuiltinMutableSpan, payload))
        | Some(ListType payload | OwnedArrayType payload), "Mut" ->
            mutableOperation
                "Mut requires a mutable collection"
                BoundListAsMutableSpan
                (AppliedResult(BuiltinMutableSpan, payload))
        | Some(OwnedArrayType payload), "StablePointer" ->
            if mutableLocal then
                pointer BoundOwnedArrayAsPointer BuiltinMutPtr payload
            else
                Some(Error(diagnostic "SEM202" tree range "StablePointer requires a mutable OwnedArray"))
        | Some(SmallListType _), "Count" -> ordinary BoundSmallListCount (ExactResult builtins.USize)
        | Some(SmallListType _), "Capacity" -> ordinary BoundSmallListCapacity (ExactResult builtins.USize)
        | Some(SmallListType _), "Clear" ->
            mutableOperation
                "SmallList.Clear requires a mutable collection"
                BoundSmallListClear
                (ExactResult builtins.Unit)
        | Some(SmallListType(payload, _, _)), ("AsSpan" | "Iter") ->
            ordinary BoundSmallListAsSpan (AppliedResult(BuiltinSpan, payload))
        | Some(SmallListType(payload, _, _)), ("AsMutableSpan" | "Mut") ->
            mutableOperation
                "mutable SmallList access requires a mutable collection"
                BoundSmallListAsMutableSpan
                (AppliedResult(BuiltinMutableSpan, payload))
        | _ -> None

    let localUnary range (contract: LocalUnaryContract) resultType receiver =
        { Kind = BoundUnary(contract.Operation, receiver)
          Type = resultType
          Origin = range }

    type LocalNextContract =
        { Payload: TypeId
          ViewTemplate: BuiltinTypeTemplate option
          Operation: BoundUnaryOperator
          MissingOption: string }

    // These iterators demand their optional item type before binding the receiver.
    // SmallList's representation demand stays separate until its payload completes.
    let tryLocalNext tree range mutableLocal (definition: SemanticTypeDefinition option) name =
        let admit payload view operation mutableProblem missingOption =
            if mutableLocal then
                Some(
                    Ok
                        { Payload = payload
                          ViewTemplate = view
                          Operation = operation
                          MissingOption = missingOption }
                )
            else
                Some(Error(diagnostic "SEM202" tree range mutableProblem))

        match definition |> Option.map _.Kind, name with
        | Some(SpanType payload), "Next" ->
            admit
                payload
                (Some BuiltinView)
                BoundSpanNext
                "Span iterator Next requires a mutable iterator"
                "Span.Next requires Option[T]"
        | Some(MutableSpanType payload), "Next" ->
            admit
                payload
                (Some BuiltinMutView)
                BoundMutableSpanNext
                "MutableSpan iterator Next requires a mutable iterator"
                "MutableSpan.Next requires Option[T]"
        | Some(ListType payload | OwnedArrayType payload), "Next" ->
            admit
                payload
                None
                BoundListNext
                "owning iterator Next requires a mutable iterator"
                "List.Next requires Option[T]"
        | _ -> None

    let localNext range (contract: LocalNextContract) resultType receiver =
        { Kind = BoundUnary(contract.Operation, receiver)
          Type = resultType
          Origin = range }

    type CheckedAccessContract =
        { Payload: TypeId
          ViewTemplate: BuiltinTypeTemplate
          Operation: BoundBinaryOperator
          ReceiverConversion: (BoundUnaryOperator * BuiltinTypeTemplate) option
          MissingOption: string }

    // Shared shape selection performs no type demands or expression binding.
    // Mutable admission precedes arity; the callers retain their distinct result
    // and receiver-conversion demand positions around value binding.
    let private tryCheckedAccess tree range mutableLocal (definition: SemanticTypeDefinition option) name =
        let admit payload view operation conversion mutableProblem missingOption =
            match mutableProblem with
            | Some message when not mutableLocal -> Some(Error(diagnostic "SEM202" tree range message))
            | _ ->
                Some(
                    Ok
                        { Payload = payload
                          ViewTemplate = view
                          Operation = operation
                          ReceiverConversion = conversion
                          MissingOption = missingOption }
                )

        match definition |> Option.map _.Kind, name with
        | Some(SpanType payload), "GetChecked" ->
            admit payload BuiltinView BoundSpanGetChecked None None "Span.GetChecked requires Option[T]"
        | Some(MutableSpanType payload), "GetChecked" ->
            admit payload BuiltinView BoundMutableSpanGetChecked None None "MutableSpan.GetChecked requires Option[T]"
        | Some(MutableSpanType payload), "GetMutChecked" ->
            admit
                payload
                BuiltinMutView
                BoundMutableSpanGetMutChecked
                None
                (Some "MutableSpan.GetMutChecked requires a mutable span")
                "MutableSpan.GetMutChecked requires Option[T]"
        | Some(ListType payload | OwnedArrayType payload), "GetChecked" ->
            admit payload BuiltinView BoundListGetChecked None None "List.GetChecked requires Option[T]"
        | Some(OwnedArrayType payload), "GetMutChecked" ->
            admit
                payload
                BuiltinMutView
                BoundMutableSpanGetMutChecked
                (Some(BoundListAsMutableSpan, BuiltinMutableSpan))
                (Some "OwnedArray.GetMutChecked requires a mutable collection")
                "OwnedArray.GetMutChecked requires Option[T]"
        | Some(SmallListType(payload, _, _)), "GetChecked" ->
            admit
                payload
                BuiltinView
                BoundSpanGetChecked
                (Some(BoundSmallListAsSpan, BuiltinSpan))
                None
                "SmallList.GetChecked requires Option[T]"
        | Some(SmallListType(payload, _, _)), "GetMutChecked" ->
            admit
                payload
                BuiltinMutView
                BoundMutableSpanGetMutChecked
                (Some(BoundSmallListAsMutableSpan, BuiltinMutableSpan))
                (Some "SmallList.GetMutChecked requires a mutable collection")
                "SmallList.GetMutChecked requires Option[T]"
        | _ -> None

    let tryLocalCheckedAccess tree range mutableLocal definition name arguments =
        tryCheckedAccess tree range mutableLocal definition name
        |> Option.bind (function
            | Error problem -> Some(Error problem)
            | Ok contract ->
                match arguments with
                | [ index ] -> Some(Ok(index, contract))
                | _ -> None)

    // General receivers are already bound. Their result/conversion types are
    // demanded before arity or index binding. OwnedArray.GetMutChecked has no
    // general-receiver intrinsic route in the current subset; retain that limit.
    let tryGeneralCheckedAccess tree range mutableReceiver (definition: SemanticTypeDefinition option) name =
        match definition |> Option.map _.Kind, name with
        | Some(OwnedArrayType _), "GetMutChecked" -> None
        | _ -> tryCheckedAccess tree range mutableReceiver definition name

    let checkedAccess range (contract: CheckedAccessContract) resultType convertedType receiver index =
        let receiver =
            match contract.ReceiverConversion, convertedType with
            | Some(operation, _), Some typeId ->
                { Kind = BoundUnary(operation, receiver)
                  Type = typeId
                  Origin = range }
            | None, None -> receiver
            | _ -> invalidOp "checked storage receiver conversion was not completed"

        { Kind = BoundBinary(receiver, contract.Operation, index)
          Type = resultType
          Origin = range }

    // General receivers reuse Box.Get's non-consuming local contract. Other
    // members retain their smaller unary surface than local variables.
    // Their driver requests result types before arity and unsafe checks. Span.Iter
    // and collection IsEmpty retain their distinct identity/construction paths.
    let tryGeneralUnary builtins tree range mutableReceiver (definition: SemanticTypeDefinition option) name =
        match definition |> Option.map _.Kind, name with
        | Some(BoxType _), "Get"
        | Some(SpanType _), ("Count" | "AsPointer")
        | Some(MutableSpanType _), ("Count" | "AsSpan" | "Iter" | "AsPointer")
        | Some(ListType _), ("Count" | "Capacity" | "AsSpan" | "Iter" | "AsMutableSpan" | "Mut")
        | Some(OwnedArrayType _), ("Count" | "AsSpan" | "Iter" | "AsMutableSpan" | "Mut")
        | Some(SmallListType _), ("Count" | "Capacity" | "Clear" | "AsSpan" | "Iter" | "AsMutableSpan" | "Mut") ->
            tryLocalUnary builtins tree range mutableReceiver definition name
        | _ -> None

    // SmallList and the general List receiver spell emptiness as Count == 0.
    // Local List uses its admitted unary intrinsic; caller arity rules stay distinct.
    let isEmpty (builtins: BuiltinTypes) range countOperation receiver =
        { Kind =
            BoundBinary(
                { Kind = BoundUnary(countOperation, receiver)
                  Type = builtins.USize
                  Origin = range },
                BoundEqual,
                { Kind = BoundUnsignedConstant 0UL
                  Type = builtins.USize
                  Origin = range }
            )
          Type = builtins.Bool
          Origin = range }

    // Mutation construction consumes the selected rejection shape and completed
    // failure edge. Argument transfers and exit checks already occurred in the
    // driver; these builders neither query declarations nor retire another owner.
    let add unitType range inlineStorage receiver value (rejectedType, valueField, errorField) failure =
        { Kind = BoundListAdd(inlineStorage, receiver, value, rejectedType, valueField, errorField, failure)
          Type = unitType
          Origin = range }

    let set payloadType range receiver index value (rejectedType, valueField, errorField) failure =
        { Kind = BoundSmallListSet(receiver, index, value, rejectedType, valueField, errorField, failure)
          Type = payloadType
          Origin = range }

    let reserve unitType range receiver additional failure =
        { Kind = BoundListReserve(receiver, additional, failure)
          Type = unitType
          Origin = range }

    // Admission precedes argument arity, rejection-type requests and transfers.
    // General receivers have already been evaluated; local receivers have not.
    // Keep the two established Remove messages without changing source admission.
    let mutationProblem tree range localReceiver mutableReceiver (definition: SemanticTypeDefinition option) name =
        if mutableReceiver then
            None
        else
            let message =
                match definition |> Option.map _.Kind, name with
                | Some(MutableSpanType _), ("SplitAtMut" | "GetDisjointMut") ->
                    Some "MutableSpan partitioning requires a mutable span"
                | Some(SmallListType _), "Remove" ->
                    Some(
                        if localReceiver then
                            "SmallList.Remove requires a mutable collection"
                        else
                            "SmallList removal requires a mutable collection"
                    )
                | Some(SmallListType _), "Drain" -> Some "SmallList.Drain requires a mutable collection"
                | Some(SmallListType _ | OwnedArrayType _), "Set" -> Some "Set requires a mutable collection"
                | Some(SmallListType _), "Add" -> Some "SmallList.Add requires a mutable collection"
                | Some(ListType _), "Add" -> Some "List.Add requires a mutable list"
                | Some(ListType _), "AddReserved" -> Some "List.AddReserved requires a mutable list"
                | Some(ListType _), "Reserve" -> Some "List.Reserve requires a mutable list"
                | _ -> None

            message |> Option.map (diagnostic "SEM202" tree range)

    // Take marks the iterable owner; its operand remains the receiver used to
    // request consuming iteration and to inspect the payload cleanup obligation.
    let iterableSource =
        function
        | PassingExpression(Take, value, _) -> ungroupPlace value
        | source -> source

    // Build the existing Iterator/Next/Some control expansion from completed
    // source classification and payload ownership facts. Direct places avoid a
    // temporary owner; other sources are evaluated once into a hidden binding.
    // The ordinary driver binds this syntax, including all cleanup/use admission.
    // A `try for` loop's marker covers exactly the desugared Next call: it becomes
    // an ordinary `try` over that call, located at the statement's leading `try`,
    // so coverage, conversion and the CAN020 redundancy proof stay the one `try`
    // owner's. The body is bound outside it and keeps its own markers.
    let forStatements
        (locals: System.Collections.Generic.IReadOnlyDictionary<string, LocalBinding>)
        alreadyIterator
        consumingMustDrop
        pattern
        source
        body
        tryMarked
        range
        =
        let token kind text =
            { Kind = kind
              Text = text
              Range = range }

        let iteratorName = token Identifier $"<for:{range.Start}>"
        let sourceName = token Identifier $"<for-source:{range.Start}>"

        let consumingIterable =
            match source with
            | PassingExpression(Take, _, _) -> not alreadyIterator
            | _ -> false

        let consumingIterator =
            match source with
            | CallExpression(MemberExpression(_, Some methodName, _), [], _)
            | PassingExpression(Take, CallExpression(MemberExpression(_, Some methodName, _), [], _), _) ->
                methodName.Text = "IntoIter"
            | _ -> false

        let iterableSource = iterableSource source

        let rec isLocalPlace =
            function
            | NameExpression name -> locals.ContainsKey name.Text
            | MemberExpression(receiver, Some _, _) -> isLocalPlace receiver
            | _ -> false

        let directIterablePlace = isLocalPlace source && not alreadyIterator
        let directIteratorPlace = isLocalPlace source && alreadyIterator

        let iterator =
            CallExpression(
                MemberExpression(
                    (if directIterablePlace || consumingIterable then
                         iterableSource
                     else
                         NameExpression sourceName),
                    Some(
                        token
                            Identifier
                            (if consumingIterable then
                                 ForLoopMembers.IntoIter
                             else
                                 ForLoopMembers.Iter)
                    ),
                    range
                ),
                [],
                range
            )

        let next =
            CallExpression(
                MemberExpression(
                    (if directIteratorPlace then
                         source
                     else
                         NameExpression iteratorName),
                    Some(token Identifier ForLoopMembers.Next),
                    range
                ),
                [],
                range
            )

        let next = if tryMarked then TryExpression(next, range) else next

        let condition =
            IsExpression(next, false, CasePattern(None, Some(token Identifier "Some"), [ pattern ], range), range)

        let desugared =
            if directIteratorPlace then
                [ WhileStatement(condition, body, range) ]
            elif consumingIterable then
                [ (if consumingMustDrop then
                       UseStatement(Some iteratorName, None, iterator, range)
                   else
                       BindingStatement(Mutable, Some iteratorName, None, iterator, range))
                  WhileStatement(condition, body, range) ]
            elif alreadyIterator then
                [ (if consumingIterator then
                       UseStatement(Some iteratorName, None, source, range)
                   else
                       BindingStatement(Mutable, Some iteratorName, None, source, range))
                  WhileStatement(condition, body, range) ]
            elif directIterablePlace then
                [ BindingStatement(Mutable, Some iteratorName, None, iterator, range)
                  WhileStatement(condition, body, range) ]
            else
                [ BindingStatement(Immutable, Some sourceName, None, source, range)
                  BindingStatement(Mutable, Some iteratorName, None, iterator, range)
                  WhileStatement(condition, body, range) ]

        desugared

    // Authenticate the rejection template's positional Value/Error representation
    // before requesting an application. Materialized fields retain those positions;
    // the completed application needs the original two-field check only.
    let isRejectedTemplate (definition: SemanticTypeDefinition) =
        definition.Kind = StructType
        && definition.Fields.Length = 2
        && definition.Fields[0].Name = "Value"
        && definition.Fields[1].Name = "Error"

    let rejectedFields typeId (definition: SemanticTypeDefinition) =
        if definition.Fields.Length = 2 then
            Some(typeId, definition.Fields[0].FieldId, definition.Fields[1].FieldId)
        else
            None
