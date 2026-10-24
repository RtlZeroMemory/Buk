// What this file is:
// MirRelationInference owns boundary relation inference.
// What it does:
// Infers one body's result relations and retention from its MIR, against the contracts
// its caller supplies (the summary scheduler's P3 and the export check's P6).
// Why and how:
// Local origin propagation computes relation closure within one body; the summary
// scheduler (MirSummaryScheduler) owns the call-graph fixed point. The type-catalog facts inference reads (RelationInferenceCatalog) depend only on the type definitions, so a caller that verifies many functions against one catalog builds them once.
namespace Buk.Mir

open Buk.Base
open Buk.Semantics
open System.Collections.Generic


module internal MirRelationInference =
    open MirFacts

    // How a value's joined origin reads through its operand: a process argument is
    // static data, a pointer cast, a subview, a raw view, an element address or a Box's
    // payload moved out by IntoInner (the value the Box held, with the access its
    // origins had) has its operand's origin, another unary operation has it when the
    // operation backs its result, and every other form has no operand origin (a
    // transparent borrow or a call is read after this).
    type private OperandOrigin =
        | ProcessArgumentOrigin
        | SameOrigin of MirValue
        | UnaryOperandOrigin of MirValue
        | NoOperandOrigin

    let private operandOrigin (value: MirValue) =
        match value.Kind with
        | MirUnary(MirProcessArgument _, _) -> ProcessArgumentOrigin
        | MirUnary((MirPointerNullable | MirAssumeNonNull | MirPointerReinterpret | MirBoxIntoInner | MirFailureSetCast),
                   source) -> SameOrigin source
        | MirUnary(_, source) -> UnaryOperandOrigin source
        | MirBinary(source,
                    (MirSpanPrefix | MirSpanSuffix | MirSpanSlice | MirMutableSpanSlice | MirMutableSpanSplitAt | MirMutableSpanGetDisjointMut | MirFixedArrayIndex | MirPointerOffset),
                    _)
        | MirBinary(source, (MirSpanFromRaw _ | MirMutableSpanFromRaw _), _) -> SameOrigin source
        | MirBinary _
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirFloatConstant _
        | MirInt32Constant _
        | MirInt64Constant _
        | MirUnsignedConstant _
        | MirStringConstant _
        | MirBooleanConstant _
        | MirUnitConstant
        | MirLoadLocal _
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
        | MirAtomicOperation _
        | MirFloatOperation _
        | MirIntegerNamed _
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
        | MirScratchAllocator _ -> NoOperandOrigin

    // The local at the root of a place argument: a load, a pass, transfer or pack of it, a
    // field, case payload or element of it, a place-preserving view of it, or a value with
    // its operand's origin (a subview, a split half, a raw view: operandOrigin's SameOrigin).
    let rec private rootLocal (value: MirValue) =
        match value.Kind with
        | MirLoadLocal local -> Some local
        | MirPass(_, _, _, _, nested)
        | MirTransfer(_, _, nested)
        | MirOpaquePack(_, nested)
        | MirErasedPack(_, _, nested)
        | MirField(nested, _)
        | MirCasePayload(nested, _, _, _) -> rootLocal nested
        | MirUnary(operation, nested) when (MirOperation.unaryClassification operation).PreservesPlace ->
            rootLocal nested
        | MirUnary _
        | MirBinary _ ->
            match operandOrigin value with
            | SameOrigin source -> rootLocal source
            | ProcessArgumentOrigin
            | UnaryOperandOrigin _
            | NoOperandOrigin -> None
        // Every other form is a computed value, not a place of a local.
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
        | MirCall _
        | MirCallableCall _
        | MirClosedThunk _
        | MirInterfaceCall _
        | MirAtomicOperation _
        | MirIntegerNamed _
        | MirFloatOperation _
        | MirStructuredCallbackScope _
        | MirProduct _
        | MirFixedArrayValue _
        | MirFixedArrayRepeat _
        | MirSumCase _
        | MirCaseTest _
        | MirInvokeSuccess _
        | MirInvokeFailure _
        | MirAwait _
        | MirScratchAllocator _ -> None

    // The root local of a store or a Change pass through an element address: an element
    // assignment lowers the element's address into a MutView local and stores through it
    // (MirLowering, field assignment), so the store lands in the array's root local, as
    // HIR's element assignment named it. A nested element's address derives from its
    // enclosing element's address local.
    let private elementRootOf (typeDefinitions: Map<TypeId, MirTypeDefinition>) (function': MirFunction) =
        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let elementRoots =
            [ for block in function'.Blocks do
                  for instruction in block.Instructions do
                      match instruction with
                      | MirSnapshotLocal(local, stored) when MirParameterPassing.writeToken typeDefinitions stored.Type ->
                          match rootLocal stored with
                          | Some root -> yield local, root
                          | None -> ()
                      | (MirInitializeLocal(local, stored) | MirStoreLocal(local, stored)) ->
                          let rec unwrapped (value: MirValue) =
                              match value.Kind with
                              | MirTransfer(_, _, nested)
                              | MirPass(_, _, _, _, nested) -> unwrapped nested
                              | _ -> value

                          match
                              MirFacts.checkedPredecessorValue blocks stored
                              |> Option.defaultValue stored
                              |> unwrapped
                          with
                          | { Kind = MirBinary(_, MirFixedArrayIndex, _) } as address when
                              (match Map.tryFind address.Type typeDefinitions with
                               | Some { Kind = MirMutView _ } -> true
                               | _ -> false)
                              ->
                              match rootLocal address with
                              | Some root -> yield local, root
                              | None -> ()
                          // An exclusive view of a local's storage, a checked element token
                          // of it and a token bound out of such a local's case payload
                          // (`match alias.GetMutChecked(0) { .Some(x) => x, ... }`) write
                          // into that local, as the borrow check's viewed chain names them
                          // (BorrowIssue.viewedStep).
                          | { Kind = MirBinary(operand, (MirFixedArrayGetMutChecked | MirMutableSpanGetMutChecked), _) }
                          | { Kind = MirUnary((MirFixedArrayAsMutableSpan | MirListAsMutableSpan | MirSmallListAsMutableSpan),
                                              operand) } ->
                              match rootLocal (unwrapped operand) with
                              | Some root -> yield local, root
                              | None -> ()
                          | { Kind = MirLoadLocal other } as token when
                              MirParameterPassing.writeToken typeDefinitions token.Type
                              ->
                              yield local, other
                          | { Kind = MirCasePayload(operand, _, _, _) } as payload when
                              MirParameterPassing.writeToken typeDefinitions payload.Type
                              ->
                              match rootLocal (unwrapped operand) with
                              | Some root -> yield local, root
                              | None -> ()
                          | _ -> ()
                      | _ -> () ]
            |> Map.ofList

        let rec elementRoot visited local =
            match Map.tryFind local elementRoots with
            | Some root when not (Set.contains root visited) -> elementRoot (Set.add local visited) root
            | _ -> local

        elementRoot Set.empty

    // The captures a deferred block registered by an instruction holds; every other
    // instruction and cleanup registers none.
    let private deferredCaptures (instruction: MirInstruction) =
        match instruction with
        | MirRegisterCleanup(_, MirDeferredThunk(_, captures)) -> captures
        | MirRegisterCleanup(_,
                             (MirStaticCleanup _ | MirIntrinsicCleanup _ | MirCallableCleanup _ | MirStaticPlaceCleanup _ | MirIntrinsicPlaceCleanup _ | MirCallablePlaceCleanup _))
        | MirDeclareLocal _
        | (MirInitializeLocal _ | MirStoreLocal _)
        | MirSnapshotLocal _
        | MirStoreField _
        | MirEvaluate _
        | MirRunCleanups _
        | MirRetireLocal _
        | MirStorageDead _
        | MirReserveArgument _
        | MirReleaseArgument _
        | MirStorageReclaim _
        | MirCancellationSnapshot _
        | MirSuspendPoint _ -> []

    // Change writes (WC-15, BA8): a place a body passes by Change (an argument, a
    // receiver, a closure capture) or lends to a deferred block by Change may come back
    // holding any value it held, in any of its parts: BA8 bounds which values a Change
    // input holds after the call, not where among its fields (`Shift(change w)` may run
    // `w.A = w.B`). Each is (root local, the passed place); inference joins the place's
    // sources into the whole root local, unprojected.
    let private changeWriteFlowsWith
        includeClosureCaptures
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (function': MirFunction)
        =
        let elementRoot = elementRootOf typeDefinitions function'

        let rec passed (value: MirValue) =
            match value.Kind with
            // An invoked closure's Change captures are recovered at its completed
            // invocation; only the flow-insensitive ceiling joins them here.
            | MirClosedThunk _ when not includeClosureCaptures -> []
            | _ ->
                [ match BorrowForms.passing value with
                  | ValuePassing.PassedArgument(_, Change, _, _, nested) ->
                      match rootLocal nested with
                      | Some local -> yield elementRoot local, nested
                      | None -> ()
                  | ValuePassing.PassedArgument(_, (Look | Take), _, _, _)
                  | ValuePassing.NoPassingForm -> ()

                  for child in MirValue.children value do
                      yield! passed child ]

        [ for block in function'.Blocks do
              for instruction in block.Instructions do
                  for local, mode, typeId, _ in deferredCaptures instruction do
                      if mode = Change then
                          yield
                              local,
                              { Kind = MirLoadLocal local
                                Type = typeId }

                  yield! MirInstruction.values instruction |> List.collect passed

              yield! MirTerminator.blockValues block.Terminator |> List.collect passed ]
        |> List.distinct

    let private changeWriteFlows typeDefinitions function' =
        changeWriteFlowsWith true typeDefinitions function'

    // A call's retentions as flows (root local of the target argument, source argument),
    // of those whose source `keeps` admits.
    let private callFlowsWhere keeps (signature: BoundarySignature, relations, arguments: MirValue list) =
        RelationDescriptor.retentions signature relations
        |> List.filter (fun (_, source) -> keeps signature source)
        |> List.choose (fun (target, source) ->
            Option.map2
                (fun targetArgument sourceArgument ->
                    rootLocal targetArgument |> Option.map (fun local -> local, sourceArgument))
                (BoundarySignature.item signature.HasReceiver target arguments)
                (BoundarySignature.item signature.HasReceiver source arguments)
            |> Option.flatten)

    let private callFlows call = callFlowsWhere (fun _ _ -> true) call

    // A body may store any of its captures into a capture it holds by Change, so each
    // Change capture's root local receives every other capture (of those `sources`
    // admits) that can carry a flow.
    let private captureFlows
        (canHold: TypeId -> bool)
        sources
        (captures: (LocalId option * PassingMode * MirValue) list)
        =
        [ for target, mode, targetValue in captures do
              match target, mode with
              | Some local, Change when canHold targetValue.Type ->
                  for source, sourceMode, value in captures do
                      if source <> Some local && canHold value.Type && sources sourceMode value then
                          yield local, value
              | _ -> () ]

    // A closure's body may store a capture into a capture it holds by Change
    // (`[change chosen, right] || { chosen = right; }`). Its thunk's retention contract
    // states exactly which Take and Look captures it keeps (G2c), read as a call of the
    // thunk with the captures as its leading arguments; a retention from or into an
    // invocation parameter is the callable's boundary, read where the callable is
    // called. A capture no retention can name (BA8: a Change capture, a Look write
    // token) keeps the upper bound (each Change capture receives it), as does every
    // capture of a thunk without a contract to read.
    let private closureFlows
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (canHold: TypeId -> bool)
        resolveCall
        (value: MirValue)
        =
        let unstatable mode (value: MirValue) =
            mode = Change
            || (mode = Look && MirParameterPassing.writeToken typeDefinitions value.Type)

        match value.Kind with
        | MirClosedThunk(thunk, captures, _, _, _) ->
            let captured = List.map snd captures

            let modes =
                captured
                |> List.map (fun captured -> rootLocal captured, BorrowForms.passingMode captured, captured)

            match
                resolveCall
                    { value with
                        Kind = MirCall(thunk, captured) }
            with
            | Some(signature, _, relations, arguments, _) ->
                callFlows (signature, relations, arguments)
                @ captureFlows canHold unstatable modes
            | None -> captureFlows canHold (fun _ _ -> true) modes
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirFloatConstant _
        | MirInt32Constant _
        | MirInt64Constant _
        | MirUnsignedConstant _
        | MirStringConstant _
        | MirBooleanConstant _
        | MirUnitConstant
        | MirLoadLocal _
        | MirFunctionAddress _
        | MirInterfaceMethodAddress _
        | MirTransfer _
        | MirPass _
        | MirCall _
        | MirCallableCall _
        | MirInterfaceCall _
        | MirOpaquePack _
        | MirErasedPack _
        | MirUnary _
        | MirBinary _
        | MirAtomicOperation _
        | MirFloatOperation _
        | MirIntegerNamed _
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
        | MirScratchAllocator _ -> []

    let rec private callValues (value: MirValue) =
        value :: (MirValue.children value |> List.collect callValues)

    // The closure literals a body stores (directly or through a transfer) only into a
    // local that nothing reads: never called, so their bodies store nothing, and an
    // uninvoked callback retains only what it captured (G2c). Every other closure may
    // be called (read, passed, captured by a deferred block). A local is read when any
    // value or deferred capture names it as its root.
    let private uncalledClosures (function': MirFunction) =
        let readLocals =
            [ for block in function'.Blocks do
                  for instruction in block.Instructions do
                      yield!
                          MirInstruction.values instruction
                          |> List.collect callValues
                          |> List.choose rootLocal

                      yield! deferredCaptures instruction |> List.map (fun (local, _, _, _) -> local)

                  yield!
                      MirTerminator.blockValues block.Terminator
                      |> List.collect callValues
                      |> List.choose rootLocal ]
            |> Set.ofList

        let rec closureLiteral (value: MirValue) =
            match value.Kind with
            | MirTransfer(_, _, nested) -> closureLiteral nested
            | MirClosedThunk _ -> [ value ]
            | MirConstantParameter _
            | MirScalarConstantRecipe _
            | MirFloatConstant _
            | MirInt32Constant _
            | MirInt64Constant _
            | MirUnsignedConstant _
            | MirStringConstant _
            | MirBooleanConstant _
            | MirUnitConstant
            | MirLoadLocal _
            | MirFunctionAddress _
            | MirInterfaceMethodAddress _
            | MirPass _
            | MirCall _
            | MirCallableCall _
            | MirInterfaceCall _
            | MirOpaquePack _
            | MirErasedPack _
            | MirUnary _
            | MirBinary _
            | MirAtomicOperation _
            | MirFloatOperation _
            | MirIntegerNamed _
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
            | MirScratchAllocator _ -> []

        [ for block in function'.Blocks do
              for instruction in block.Instructions do
                  match MirInstruction.wholeDefinition instruction with
                  | Some(local, stored) when not (readLocals.Contains local) -> yield! closureLiteral stored
                  | Some _
                  | None -> () ]

    // Which retention flows a walk yields: every one, only those store recovery cannot see
    // (hidden), or only the call retentions whose source keeps its allocation backing alone
    // (a Change source, CRS1: BoundarySignature.isBackingOnlyRetentionSource).
    [<RequireQualifiedAccess>]
    type private RetentionFlowSelection =
        | All
        | Hidden
        | BackingOnlyCalls
        | LookSourceCalls

    // Retention flows (CARRIED-LOAN-CONTAINERS-001, BA8): the values a body stores into
    // a local other than by the local's whole stores, as (root local, stored value):
    // field stores, container mutators (MirFacts.mutatorRetention), calls whose
    // contract retains an argument into another (RelationDescriptor.retentions), and the
    // captures a closure or a deferred block holds by Change, which its body may store
    // into each other. `canHold` says whether a type's values can carry what a flow
    // moves; a capture flows only between captures whose types can.
    let private partialRetentionFlowsAt
        (selection: RetentionFlowSelection)
        (graph: MirFunctionGraph)
        (builtins: BuiltinTypes)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (canHold: TypeId -> bool)
        resolveCall
        (function': MirFunction)
        =
        let elementRoot = elementRootOf typeDefinitions function'
        let uncalled = uncalledClosures function'
        let lookSourceCalls = selection = RetentionFlowSelection.LookSourceCalls

        let backingOnlyCalls =
            selection = RetentionFlowSelection.BackingOnlyCalls || lookSourceCalls

        let hiddenOnly = selection <> RetentionFlowSelection.All

        let closureFlows value =
            if backingOnlyCalls then
                []
            else
                closureFlows typeDefinitions canHold resolveCall value

        let callFlows call =
            if lookSourceCalls then
                callFlowsWhere (fun signature place -> BoundarySignature.modeOf signature place = Some Look) call
            elif backingOnlyCalls then
                callFlowsWhere BoundarySignature.isBackingOnlyRetentionSource call
            else
                callFlows call

        let payloadFlows roots =
            [ if not backingOnlyCalls then
                  for receiver, incoming in roots |> List.collect MirOperation.payloadWrites do
                      match rootLocal receiver with
                      | Some local -> yield elementRoot local, incoming
                      | None -> () ]

        [ for block in function'.Blocks do
              for index, instruction in block.Instructions |> List.indexed do
                  let point = graph.PointIds[block.Id, index]

                  let flows =
                      [ match instruction with
                        | MirStoreField(local, _, value) when not hiddenOnly -> yield elementRoot local, value
                        | MirStoreField _
                        | MirRegisterCleanup _
                        | MirDeclareLocal _
                        | (MirInitializeLocal _ | MirStoreLocal _)
                        | MirSnapshotLocal _
                        | MirEvaluate _
                        | MirRunCleanups _
                        | MirRetireLocal _
                        | MirStorageDead _
                        | MirReserveArgument _
                        | MirReleaseArgument _
                        | MirStorageReclaim _
                        | MirCancellationSnapshot _
                        | MirSuspendPoint _ -> ()
                        yield! payloadFlows (MirInstruction.values instruction)

                        if not backingOnlyCalls then
                            yield!
                                deferredCaptures instruction
                                |> List.map (fun (local, mode, typeId, _) ->
                                    Some local,
                                    mode,
                                    { Kind = MirLoadLocal local
                                      Type = typeId })
                                |> captureFlows canHold (fun _ _ -> true)

                        let callbacks =
                            MirInstruction.values instruction |> List.collect MirOperation.elementCallbacks

                        for value in MirInstruction.values instruction |> List.collect callValues do
                            if
                                not hiddenOnly
                                && not (
                                    uncalled
                                    |> List.exists (fun closure -> LanguagePrimitives.PhysicalEquality closure value)
                                )
                            then
                                yield! closureFlows value

                            match resolveCall value with
                            | Some(signature, _, relations, arguments, _) ->
                                yield!
                                    callFlows (
                                        signature,
                                        relations,
                                        MirOperation.callbackArguments callbacks value arguments
                                    )
                            | None -> () ]

                  yield! flows |> List.map (fun (local, value) -> point, local, value)

              let point = graph.PointIds[block.Id, block.Instructions.Length]

              let flows =
                  [ yield! payloadFlows (MirTerminator.blockValues block.Terminator)

                    let callbacks =
                        MirTerminator.blockValues block.Terminator
                        |> List.collect MirOperation.elementCallbacks

                    for value in MirTerminator.blockValues block.Terminator |> List.collect callValues do
                        if not hiddenOnly then
                            yield! closureFlows value

                        // A call sequenced inside a terminator operand (`return Swap(change slot,
                        // next)`) retains as it does in an instruction (BP-R199, BP-R207). An
                        // invoke's result names its predecessor's call, whose flows that
                        // terminator already gave.
                        match BorrowForms.call value with
                        | ValueCall.InvokedCall _
                        | ValueCall.NotACall -> ()
                        | ValueCall.DirectCall _
                        | ValueCall.ScopeCall _
                        | ValueCall.InterfaceCall _
                        | ValueCall.CallableCall _ ->
                            match resolveCall value with
                            | Some(signature, _, relations, arguments, _) ->
                                yield!
                                    callFlows (
                                        signature,
                                        relations,
                                        MirOperation.callbackArguments callbacks value arguments
                                    )
                            | None -> ()

                    match MirFacts.mutatorRetention block.Terminator with
                    | Some call -> yield! callFlows call
                    | None ->
                        let success =
                            { Kind = MirInvokeSuccess block.Id
                              Type = builtins.Unit }

                        match block.Terminator with
                        | Some(MirInvoke _ | MirInvokeNoPanic _ | MirInvokePanic _ | MirInvokeFailurePanic _ | MirInterfaceInvoke _ | MirInterfaceInvokeNoPanic _ | MirInterfaceInvokePanic _ | MirInterfaceInvokeFailurePanic _ | MirCallableInvoke _) ->
                            match resolveCall success with
                            | Some(signature, _, relations, arguments, _) ->
                                yield! callFlows (signature, relations, arguments)
                            | None -> ()
                        | Some(MirReturn _ | MirFail _ | MirBoxCreate _ | MirSystemBoxAllocate _ | MirListReserve _ | MirSystemListReserve _ | MirSmallListAdd _ | MirSmallListSet _ | MirCheckedBinary _ | MirCheckedBinaryFailure _ | MirCheckedRefCount _ | MirTryResult _ | MirPanic | MirTrap | MirGoto _ | MirBranch _ | MirUnreachable)
                        | None -> () ]

              yield! flows |> List.map (fun (local, value) -> point, local, value) ]

    let private partialRetentionFlows graph builtins typeDefinitions canHold resolveCall function' =
        partialRetentionFlowsAt RetentionFlowSelection.All graph builtins typeDefinitions canHold resolveCall function'
        |> List.map (fun (_, local, value) -> local, value)

    // The flow-insensitive retention inputs of a body (BA8), the ceiling the
    // point-sensitive walk (retentionInputsAt) falls back to: the Take and Look
    // parameters (not write tokens) whose values, or values derived from them through
    // any of `flows`, a value carries. An allocator input is a source too (G10B2B): an
    // owner the body allocates in it and stores into a Change parameter keeps that
    // allocation, so the target retains the allocator's storage and a caller's scratch
    // allocator is kept.
    let private flowInsensitiveRetentionInputs
        (builtins: BuiltinTypes)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (canHold: TypeId -> bool)
        (parameters: Map<LocalId, BoundaryPlace * MirParameter>)
        (blocks: Map<BlockId, MirBlock>)
        (flows: (LocalId * MirValue) list)
        =
        let mutable derived = Map.empty<LocalId, Set<BoundaryPlace>>

        let rec inputs (value: MirValue) =
            if not (canHold value.Type || value.Type = builtins.Allocator) then
                Set.empty
            else
                match value.Kind with
                | MirLoadLocal local ->
                    match Map.tryFind local parameters with
                    // A Change input is a source for its allocation backing only (CRS1);
                    // the loan check rejects any of its loans, views or captures stored.
                    | Some(root, parameter) when
                        parameter.Mode = Take
                        || ((parameter.Mode = Look || parameter.Mode = Change)
                            && not (MirParameterPassing.writeToken typeDefinitions parameter.Type))
                        ->
                        // C4b: what the body stores into the parameter's own storage is part
                        // of what a value read from it may carry (an element read of a written
                        // parameter storage, BorrowRecovery.recoverPayloadRead). `derived` holds
                        // the partial flows into it, its container mutators and retaining calls
                        // included: the RetainedValue sites that read joins (CO-R85, defect #13).
                        Set.add root (Map.tryFind local derived |> Option.defaultValue Set.empty)
                    | Some _ -> Set.empty
                    | None -> Map.tryFind local derived |> Option.defaultValue Set.empty
                // A call's result derives from the arguments of the invoke it names.
                | MirInvokeSuccess predecessor ->
                    Map.tryFind predecessor blocks
                    |> Option.map (fun block ->
                        MirTerminator.blockValues block.Terminator |> List.map inputs |> Set.unionMany)
                    |> Option.defaultValue Set.empty
                | _ -> MirValue.children value |> List.map inputs |> Set.unionMany

        let mutable changed = true

        while changed do
            changed <- false

            for local, value in flows do
                let current = Map.tryFind local derived |> Option.defaultValue Set.empty
                let next = Set.union current (inputs value)

                if next <> current then
                    derived <- Map.add local next derived
                    changed <- true

        inputs

    // Whether evaluating `value` may change `local`.
    let rec private mayChangeLocal local (value: MirValue) =
        (match value.Kind with
         | MirPass(_, Change, _, _, nested) -> rootLocal nested = Some local
         // A loaded callback passed to a direct helper can mutate captured
         // places. Without an environment proof this point remains unknown.
         | _ when
             match BorrowForms.call value with
             | ValueCall.DirectCall _
             | ValueCall.InterfaceCall _
             | ValueCall.CallableCall _
             | ValueCall.ScopeCall _ -> true
             | ValueCall.InvokedCall _
             | ValueCall.NotACall -> false
             ->
             true
         | _ -> false)
        || (MirValue.children value |> List.exists (mayChangeLocal local))

    // Whether the point may change `local`: a retained partial write into it, a value
    // that may change it, or an invoke terminator.
    let private retentionChangedAt (graph: MirFunctionGraph) (partialTargets: Set<PointId * LocalId>) local point =
        let _, values = graph.Entries[point]

        partialTargets.Contains(point, local)
        || (values |> List.exists (mayChangeLocal local))
        || (match DenseMap.tryFind point graph.Terminators with
            | Some(Some(MirInvoke _ | MirInvokeNoPanic _ | MirInvokePanic _ | MirInvokeFailurePanic _ | MirInterfaceInvoke _ | MirInterfaceInvokeNoPanic _ | MirInterfaceInvokePanic _ | MirInterfaceInvokeFailurePanic _ | MirCallableInvoke _)) ->
                true
            | _ -> false)

    // The constant projection of an index value (rr26): an affine constant over the
    // single initializers of the body's immutable locals.
    let private retentionConstantIndex
        (function': MirFunction)
        (blocks: Map<BlockId, MirBlock>)
        (wholeStores: (LocalId * MirValue) list)
        =
        let immutable =
            function'.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirDeclareLocal(local, false, _) -> Some local
                | _ -> None)
            |> Set.ofList

        let constantInitializers =
            wholeStores
            |> List.groupBy fst
            |> List.choose (fun (local, stores) ->
                match stores with
                | [ _, value ] when immutable.Contains local -> Some(local, value)
                | _ -> None)
            |> Map.ofList

        let resolution =
            BorrowPlaces.affineResolution blocks constantInitializers (fun local -> not (immutable.Contains local))

        fun value ->
            match BorrowPlaces.affineValueWith resolution value with
            | Some(AffineConstant index) when index <= uint64 System.Int32.MaxValue -> Some(IndexProjection(int index))
            | _ -> None

    // What the point-sensitive retention walk (retentionInputsAt) reads for one body.
    type private RetentionReach =
        {
            Builtins: BuiltinTypes
            CanHold: TypeId -> bool
            Parameters: Map<LocalId, BoundaryPlace * MirParameter>
            Blocks: Map<BlockId, MirBlock>
            Graph: MirFunctionGraph
            /// The flow-insensitive ceiling (flowInsensitiveRetentionInputs).
            Inputs: MirValue -> Set<BoundaryPlace>
            ChangedAt: LocalId -> PointId -> bool
            ConstantIndex: MirValue -> PlaceProjection option
            /// The walk's work so far, bounded by the default MIR work limit.
            mutable Work: int
        }

    let private retentionChildSelection selection projection =
        match selection with
        | [] -> Some []
        | selected :: rest when BorrowPlaces.selectCarrierPath [ selected ] [ projection ] |> Option.isSome -> Some rest
        | _ -> None

    // The inputs that `value`, read at `point` along `selection`, carries. Exact local
    // loads read the canonical reaching definitions at their use. Calls, retained
    // partial writes and cycles keep the existing historical ceiling; this does not
    // claim independent origins for computed results.
    let rec private retentionInputsAt (reach: RetentionReach) point visiting selection (value: MirValue) =
        reach.Work <- reach.Work + 1

        if
            reach.Work > QueryLimits.defaults.MaxMirWork
            || Set.count visiting >= QueryLimits.defaults.MaxDepth
        then
            reach.Inputs value
        elif not (reach.CanHold value.Type || value.Type = reach.Builtins.Allocator) then
            Set.empty
        else
            match value.Kind with
            | MirLoadLocal local ->
                let key = point, local

                if Set.contains key visiting then
                    reach.Inputs value
                else
                    let definitions, unknown, incoming, _, _ =
                        MirStoreRecovery.reaching
                            reach.Graph
                            (fun local -> Map.containsKey local reach.Parameters)
                            (reach.ChangedAt local)
                            (fun _ _ -> false)
                            point
                            local
                            selection

                    let found =
                        definitions
                        |> List.map (fun (definedAt, stored, path) ->
                            let selected =
                                if BorrowPlaces.startsWith path selection then
                                    List.skip path.Length selection
                                else
                                    []

                            retentionInputsAt reach definedAt (Set.add key visiting) selected stored)
                        |> Set.unionMany

                    Set.union
                        found
                        (if unknown || incoming then
                             reach.Inputs value
                         else
                             Set.empty)
            | MirField(receiver, field) ->
                retentionInputsAt reach point visiting (FieldProjection field :: selection) receiver
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested) -> retentionInputsAt reach point visiting selection nested
            | MirInvokeSuccess predecessor ->
                // Checked operators evaluate their operands at the predecessor,
                // before a later store or callback can change those operands.
                match checkedPredecessorValue reach.Blocks value, Map.tryFind predecessor reach.Blocks with
                | Some operation, Some block ->
                    retentionInputsAt
                        reach
                        reach.Graph.PointIds[predecessor, block.Instructions.Length]
                        visiting
                        selection
                        operation
                | _ -> reach.Inputs value
            | MirBinary(receiver, MirFixedArrayIndex, index) ->
                match reach.ConstantIndex index with
                | Some projection -> retentionInputsAt reach point visiting (projection :: selection) receiver
                | None -> reach.Inputs value
            | MirProduct(_, fields) ->
                fields
                |> List.choose (fun (field, nested) ->
                    retentionChildSelection selection (FieldProjection field)
                    |> Option.map (fun selection -> retentionInputsAt reach point visiting selection nested))
                |> Set.unionMany
            | MirFixedArrayValue values ->
                values
                |> List.indexed
                |> List.choose (fun (index, nested) ->
                    retentionChildSelection selection (IndexProjection index)
                    |> Option.map (fun selection -> retentionInputsAt reach point visiting selection nested))
                |> Set.unionMany
            // Existing call/invoke result provenance remains conservative;
            // result arguments are never re-read at a later consumer point.
            | _ when BorrowForms.call value <> ValueCall.NotACall -> reach.Inputs value
            | _ ->
                MirValue.children value
                |> List.map (retentionInputsAt reach point visiting [])
                |> Set.unionMany

    /// A body's retention (BA8), inferred for its contract: a Change parameter keeps
    /// the Take and Look inputs (not write tokens) whose values, or values derived from
    /// them, the body stores into its storage, and the other Change inputs whose
    /// allocation backing it may store there (CRS1). A view of a parameter's own storage
    /// derives from no input
    /// (an allocator input is one: the stored owner may live in its storage):
    /// the loan check verifies every store against the contract (SEM351).
    /// `canHold` says whether a type's values can carry a borrow or a callable.
    let internal inferRetentions
        (builtins: BuiltinTypes)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (canHold: TypeId -> bool)
        resolveCall
        (function': MirFunction)
        =
        let parameters =
            function'.Parameters
            |> List.indexed
            |> List.map (fun (index, parameter) ->
                parameter.LocalId,
                ({ Root = BoundarySignature.indexRoot function'.HasReceiver index
                   Path = [] },
                 parameter))
            |> Map.ofList

        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let wholeStores =
            [ for block in function'.Blocks do
                  for instruction in block.Instructions do
                      match instruction with
                      | MirSnapshotLocal(local, value)
                      | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) -> yield local, value
                      | _ -> () ]

        // One graph for both partial-flow walks (PERF-VERIFY-001 R46): each
        // `functionStructures ()` is a fresh cache, so a second call built it again.
        let graph = (MirFacts.functionStructures () function').Cfg.Graph.Value

        let inputs =
            flowInsensitiveRetentionInputs
                builtins
                typeDefinitions
                canHold
                parameters
                blocks
                (wholeStores
                 @ partialRetentionFlows graph builtins typeDefinitions canHold resolveCall function')

        let partial =
            partialRetentionFlowsAt
                RetentionFlowSelection.All
                graph
                builtins
                typeDefinitions
                canHold
                resolveCall
                function'

        let changedAt =
            retentionChangedAt graph (partial |> List.map (fun (point, local, _) -> point, local) |> Set.ofList)

        let reaching = System.Collections.Generic.Dictionary<PointId * LocalId, _>()

        let storesAt point local =
            match reaching.TryGetValue((point, local)) with
            | true, result -> result
            | _ ->
                let result =
                    MirStoreRecovery.reaching
                        graph
                        (fun local -> Map.containsKey local parameters)
                        (changedAt local)
                        (fun _ _ -> false)
                        point
                        local
                        []

                reaching.Add((point, local), result)
                result

        let reach =
            { Builtins = builtins
              CanHold = canHold
              Parameters = parameters
              Blocks = blocks
              Graph = graph
              Inputs = inputs
              ChangedAt = changedAt
              ConstantIndex = retentionConstantIndex function' blocks wholeStores
              Work = 0 }

        let pointFlows =
            [ for block in function'.Blocks do
                  for index, instruction in block.Instructions |> List.indexed do
                      match MirInstruction.wholeDefinition instruction with
                      | Some(local, value) -> yield graph.PointIds[block.Id, index], local, value
                      | None -> () ]
            @ partial

        let survives point local =
            graph.Exits
            |> List.exists (fun exit ->
                MirStoreRecovery.originReaches (fun at _ -> storesAt at local) ((=) point) (fun _ _ -> false) exit [])

        pointFlows
        |> List.collect (fun (point, local, value) ->
            match Map.tryFind local parameters with
            | Some(root, parameter) when parameter.Mode = Change && canHold parameter.Type && survives point local ->
                retentionInputsAt reach point Set.empty [] value
                |> Set.remove root
                |> Set.toList
                |> List.map (fun source -> root, source)
            | _ -> [])
        |> List.groupBy fst
        |> List.map (fun (root, pairs) -> BackedBy(root, pairs |> List.map snd |> List.distinct |> List.sort))

    // An allocator lends no view (G10B2B): a result reached through an allocator input
    // lives in that allocator's storage, so the input only backs it (BackedBy), never a
    // Shared or Exclusive source whose loan would weaken a caller's scratch backing loan
    // (MIR061). The result facts, each once.
    let private allocatorBacking (builtins: BuiltinTypes) (function': MirFunction) facts =
        let allocators =
            function'.Parameters
            |> List.indexed
            |> List.filter (fun (_, parameter) -> parameter.Type = builtins.Allocator)
            |> List.map (fst >> BoundarySignature.indexRoot function'.HasReceiver)
            |> Set.ofList

        facts
        |> List.map (fun (target, (source: BoundaryPlace, origin)) ->
            match origin with
            | AccessOrigin(Look | Change) when allocators.Contains source.Root -> target, (source, BackingOrigin)
            | AccessOrigin _
            | BackingOrigin
            | TransferOrigin
            | PriorPayloadOrigin -> target, (source, origin))
        |> List.distinct

    // Shared Copy descriptors retain the precise carried paths of their source.
    let private carriedFacts (catalog: RelationInferenceCatalog) inPlaceSources typeId target sources =
        sources
        |> List.collect (fun (source, mode) ->
            (if catalog.SharedCopyTypes.Contains typeId then
                 inPlaceSources source
             else
                 [ source ])
            |> List.map (fun source -> target, (source, mode)))

    // A view of its operand's own storage (an array's span or a Shared owner's
    // Get) cannot escape a Take input (BA1, deriveStorageView). IntoIter instead
    // transfers the owner and its payload dependencies.
    let private storageView (value: MirValue) =
        match value.Kind with
        | MirUnary((MirFixedArrayAsSpan | MirFixedArrayAsMutableSpan | MirListAsSpan | MirListAsMutableSpan | MirSmallListAsSpan | MirSmallListAsMutableSpan | MirOwnedArrayAsPointer | MirSharedGet | MirBoxGet | MirBoxGetMut),
                   _) -> true
        | _ -> false

    // Whether a value is its own Replace exchange: its last payload write is the
    // `MirBinary(token, MirViewReplace, incoming)` it is (MirOperation owns the exhaustive
    // reading of every value form), and the token it exchanges through.
    let internal replaceExchangeToken (value: MirValue) =
        MirOperation.payloadWrites value
        |> List.tryLast
        |> Option.filter (fun (token, incoming) -> value.Kind = MirBinary(token, MirViewReplace, incoming))
        |> Option.map fst

    // Whether every return of a body reaches a value `accepts` holds for, through
    // transfers, passes and locals stored exactly once (BP-R175). Structural and
    // uncharged: the summary scheduler asks it with the Replace exchange before it runs
    // any charged inference of an open-result template (BP-R201), and inference asks it
    // with its typed Replace reading.
    let internal everyReturnReaches (accepts: MirValue -> bool) (function': MirFunction) =
        let returned =
            function'.Blocks
            |> List.choose (fun block ->
                match block.Terminator with
                | Some(MirReturn value) -> Some value
                | _ -> None)

        let definitions =
            function'.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirInitializeLocal(local, value)
                | MirStoreLocal(local, value) -> Some(local, value)
                | _ -> None)
            |> List.groupBy fst
            |> List.choose (fun (local, stores) ->
                match stores with
                | [ _, value ] -> Some(local, value)
                | _ -> None)
            |> Map.ofList

        let rec reaches visiting (value: MirValue) =
            match value.Kind with
            | MirTransfer(_, _, nested)
            | MirPass(_, _, _, _, nested) -> reaches visiting nested
            | MirLoadLocal local when not (Set.contains local visiting) ->
                Map.tryFind local definitions
                |> Option.exists (reaches (Set.add local visiting))
            | _ -> accepts value

        not returned.IsEmpty && returned |> List.forall (reaches Set.empty)

    // Whether `target` is reachable from `start` (reflexively) over block successors.
    let private blockReaches checkWork (blocks: Map<BlockId, MirBlock>) start target =
        let seen = HashSet<BlockId>()
        let pending = Stack<BlockId>([ start ])
        let mutable found = false

        while not found && pending.Count > 0 do
            checkWork ()
            let current = pending.Pop()

            if current = target then
                found <- true
            elif seen.Add current then
                match Map.tryFind current blocks with
                | Some block ->
                    for successor in MirTerminator.blockSuccessors block.Terminator do
                        pending.Push successor
                | None -> ()

        found

    // BP-R175, R5: whether a local is moved in by exactly one Replace and no other load of
    // it (`loads` and `replaces` hold one block per occurrence) can reach that Replace's block.
    let private unusedBeforeReplace
        checkWork
        blocks
        (loads: Dictionary<LocalId, ResizeArray<BlockId>>)
        (replaces: Dictionary<LocalId, ResizeArray<BlockId>>)
        local
        =
        match replaces.TryGetValue local, loads.TryGetValue local with
        | (true, replaced), (true, loaded) when replaced.Count = 1 ->
            let replaceBlock = replaced[0]
            let others = List.ofSeq loaded
            // The Replace's own load, once.
            let others = List.removeAt (List.findIndex ((=) replaceBlock) others) others

            others
            |> List.forall (fun block -> not (blockReaches checkWork blocks block replaceBlock))
        | _ -> false

    // The exit value one inference reads (decision FR1).
    type private InferenceExit =
        | ResultExit
        | FailureExit

    /// What inference reads of one exit (BP-R236b), the one owner every consumer of a
    /// template's undescribed result reads (MirSummaryScheduler.inferContract,
    /// BorrowExports.verifyResultContract and authenticateReturn).
    [<RequireQualifiedAccess>]
    type internal ExitInference =
        /// The exit's facts.
        | Described of BoundaryRelation list
        /// A template exit whose facts depend on its type arguments (P3c): a type-parameter
        /// result that is no Replace exchange, a callable-only exit holding an open type, or an
        /// own-facts exit an open-typed value reaches from an origin no template-level reading
        /// names (BP-R236 part 2). Each application's body is checked against the contract its
        /// application completes, never the template's body against an empty stated set.
        | Deferred
        /// Inference cannot describe the exit (it diverged, no return reads, or the type
        /// carries nothing).
        | Undescribed

    module internal ExitInference =
        let facts inference =
            match inference with
            | ExitInference.Described facts -> Some facts
            | ExitInference.Deferred
            | ExitInference.Undescribed -> None

    let private inferFrom
        (checkWork: unit -> unit)
        (catalog: RelationInferenceCatalog)
        (builtins: BuiltinTypes)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        resolveCall
        resolveOwnerBacking
        (recovery: BorrowModel.BorrowRecoveryFacts option)
        allowPartial
        (exit: InferenceExit)
        (function': MirFunction)
        (blocks: Map<BlockId, MirBlock>)
        =
        // The exit value whose facts are inferred: the result at each return, or (decision
        // FR1) the typed failure payload at each fail exit, described as a result-shaped
        // value of the failure type.
        let exitType =
            match exit with
            | ResultExit -> function'.ResultType
            | FailureExit -> function'.FailureType |> Option.defaultValue function'.ResultType

        let relationTypes = catalog.RelationTypes
        let viewTypes = catalog.ViewTypes

        // Whether a template's type holds an open type at any depth (application arguments,
        // fields, case payloads, tuple and inline-array elements, container payloads).
        let holdsOpen typeId =
            recovery
            |> Option.exists (fun (recovery: BorrowModel.BorrowRecoveryFacts) ->
                MirFacts.holdsOpenTemplateType
                    recovery.TypeParameters
                    recovery.Boundary.TypeApplications
                    typeDefinitions
                    fixedArrays
                    typeId)

        let typeParameter typeId =
            recovery
            |> Option.exists (fun (recovery: BorrowModel.BorrowRecoveryFacts) ->
                MirFacts.openTemplateType
                    recovery.TypeParameters
                    recovery.Boundary.TypeApplications
                    typeDefinitions
                    typeId)

        // BP-R236 part 1: a template whose exit value carries facts of its own (the catalog's
        // base reading: a relation, allocation-backed or callable type) and holds an open type
        // at any depth, without being itself open (P3c), is described here, not by its
        // applications. A value of an open type then carries what an application substitutes:
        // the inference names its sources (an iterator's claim-retaining items, CRS1's
        // Collect, `Pair[T] { Item: T; Buf: List[u8] }`). A value with no facts of its own
        // (`Wrap[T] { Item: T }`, `MapIterator[Self, ...]`) stays with its applications.
        let openTemplateExit = not (typeParameter exitType) && holdsOpen exitType

        // BP-R236h: the gate follows open-typed inputs too. An exit with facts of its own whose
        // type holds no open type can still receive an open-typed input's backing (a slot's
        // stated `backed_by(out, self)` writing `value: T` into the returned list, a retention, a
        // derived write), so a parameter (the receiver included) whose type holds an open type at
        // any depth turns the gate on as well; part 2 then names every open-typed origin or
        // defers the exit to its applications.
        let openTemplateInput =
            not (typeParameter exitType)
            && function'.Parameters
               |> List.exists (fun (parameter: MirParameter) -> holdsOpen parameter.Type)

        let openSourceTemplate =
            (catalog.RelationTypes.Contains exitType
             || catalog.AllocationBackedTypes.Contains exitType)
            && (openTemplateExit || openTemplateInput)

        // A callable-only exit type that holds an open type (`MapIterator[Self, ...]`): its own
        // facts are its closure's environment, which says nothing about the open value it
        // holds, so it publishes none and each application completes it (P3c).
        let callableOnlyOpenExit =
            openTemplateExit
            && not openSourceTemplate
            && catalog.CallableTypes.Contains exitType

        // BP-R236 part 2: with the gate on, an open-typed call value whose origin yields no
        // relations at template level (an interface slot applying an associated relation no
        // conformance selects, `I.Next`; a call whose template-level contract names no result
        // source, a helper template left to its applications) cannot be named here; the exit
        // stays undescribed, so each application completes it (P3c). Set while the facts
        // are read (every value the readers visit, an upper bound of the values that reach the
        // exit) and decided once every return's facts are read.
        let unnamedOpenOrigin = ref false

        // With the gate on, a value whose type holds an open type at any depth carries what an
        // application substitutes there (BP-R236f): a pattern-bound local reached through a
        // field or payload of a parameter (`Holder { Inner: inner }`, `.Some(item)` of a
        // `take o: Option[T]`) keeps the scrutinee's place path as its origin, never reads as
        // independent because its aggregate type states no facts of its own.
        let openSource typeId = openSourceTemplate && holdsOpen typeId

        // The caller default's sources (G10B, G10B2; MirRelationCatalog.callerDefaultSource, the
        // one predicate of inference, recovery and the export check, CO-R78). An open-typed
        // value stands for what an application substitutes there (BP-R236f).
        let callerDefaultSource typeId =
            MirRelationCatalog.callerDefaultSource catalog builtins typeId
            || openSource typeId

        // A callable carries its closure's capture dependencies (RR-10), so a value
        // that can hold one carries relations like a view.
        let mayCarryRelation _ typeId =
            MirRelationCatalog.carriesRelations catalog typeId || openSource typeId

        let payloadObservation (value: MirValue) =
            mayCarryRelation Set.empty value.Type
            && (match value.Kind with
                | MirUnary((MirPointerRead | MirViewRead), _)
                | MirBinary(_, MirViewReplace, _) -> true
                | _ -> false)

        // A Replace result that holds no view is the owner moved out of the token's referent:
        // it is backed by what backs that referent, read as the token's sources at the Replace
        // (T2.12c, BP-R158). Those include the replacing value, an upper bound. Recovery reads
        // such a payload only for allocation backing, so inference names it here. FN2's proven
        // prior-payload lineage (priorPayloadToken) takes precedence in factsAt; this upper
        // bound is the fallback for a Replace whose lineage is unproven (BP-R174).
        // A template's Replace result of a type parameter (`SwapSlot[T]`) reads the same way
        // (BP-R175, BP-R187): an instance may be an allocation-backed owner, so the template
        // states the backing (typeParameterReplaceResult) rather than leaving the result to
        // P3c, which read it as owned.
        // An allocation-backed owner that holds no view and no callable: its only
        // dependencies are the allocations it lives in.
        let viewFreeOwner typeId =
            catalog.AllocationBackedTypes.Contains typeId
            && not (relationTypes.Contains typeId)
            && not (catalog.CallableTypes.Contains typeId)

        // What a view-free owner's recovery reaches through a view is that view's backing
        // (BP-R202): such an owner borrows nothing.
        let accessAsBacking facts =
            facts
            |> List.map (function
                | target, (source, AccessOrigin(Look | Change)) -> target, (source, BackingOrigin)
                | fact -> fact)
            |> List.distinct
            |> List.sort

        // C2 (SwapSlot instance, BP-R263b): a body may spill a Replace exchange into a local
        // that is stored once and read once, by the value being read (an instance's
        // `let old = slot.Replace(take next); return old`). That load is the exchange itself:
        // its reading is the Replace reading, as its template's is (BP-R175), never the store
        // recovery's upper bound, which names the replacing value too. A local stored or read
        // more than once keeps the recovery reading.
        let spilledExchange =
            let stores = Dictionary<LocalId, ResizeArray<MirValue>>()
            let loads = Dictionary<LocalId, int>()

            let rec count (value: MirValue) =
                match BorrowForms.loadedLocal value with
                | Some local ->
                    loads[local] <-
                        match loads.TryGetValue local with
                        | true, count -> count + 1
                        | false, _ -> 1
                | None -> ()

                MirValue.children value |> List.iter count

            for block in function'.Blocks do
                for instruction in block.Instructions do
                    match MirInstruction.store instruction with
                    | Some(MirInstructionStore.WholeLocal(local, value)) ->
                        match stores.TryGetValue local with
                        | true, values -> values.Add value
                        | false, _ -> stores[local] <- ResizeArray [ value ]
                    // A field store or snapshot changes or copies the local in place.
                    | Some(MirInstructionStore.Field(local, _, value))
                    | Some(MirInstructionStore.SnapshotLocal(local, value)) ->
                        match stores.TryGetValue local with
                        | true, values -> values.Add value
                        | false, _ -> stores[local] <- ResizeArray [ value; value ]
                    | None -> ()

                (block.Instructions |> List.collect MirInstruction.values)
                @ (block.Terminator |> Option.map MirTerminator.values |> Option.defaultValue [])
                |> List.iter count

            let rec exchange visiting (value: MirValue) =
                match BorrowForms.parts value, BorrowForms.loadedLocal value with
                | ValueParts.Wrapped nested, _ -> exchange visiting nested
                | _, Some local when not (Set.contains local visiting) ->
                    match stores.TryGetValue local, loads.TryGetValue local with
                    | (true, values), (true, 1) when values.Count = 1 -> exchange (Set.add local visiting) values[0]
                    | _ -> None
                | _ -> replaceExchangeToken value |> Option.map (fun _ -> value)

            fun (value: MirValue) ->
                BorrowForms.loadedLocal value
                |> Option.bind (fun _ -> exchange Set.empty value)
                |> Option.filter (fun exchanged -> exchanged.Type = value.Type)

        let exchanged (value: MirValue) =
            spilledExchange value |> Option.defaultValue value

        let replacedBacking (value: MirValue) =
            if typeParameter value.Type || viewFreeOwner value.Type then
                replaceExchangeToken (exchanged value)
            else
                None

        // BP-R175: the Take parameter a Replace moves in, when that Replace is its one use on
        // any path to the Replace. The Replace result is the value the referent held before
        // it, so the replacing value is no source of it: a Take input that reaches the Replace
        // unused was never in the referent before (the instance then matches its template,
        // `SwapSlot[T]`). A use on a path that cannot reach the Replace (another match arm
        // that closes it, R5) cannot put it there either. Any other replacing value stays in
        // the upper bound.
        let replacingParameter =
            let rec moved (value: MirValue) =
                match value.Kind with
                | MirTransfer(_, _, nested)
                | MirPass(_, _, _, _, nested) -> moved nested
                | MirLoadLocal local -> Some local
                | _ -> None

            let loads = Dictionary<LocalId, ResizeArray<BlockId>>()
            let replaces = Dictionary<LocalId, ResizeArray<BlockId>>()

            let add (table: Dictionary<LocalId, ResizeArray<BlockId>>) local block =
                match table.TryGetValue local with
                | true, blocks -> blocks.Add block
                | false, _ -> table[local] <- ResizeArray [ block ]

            let rec count block (value: MirValue) =
                match value.Kind with
                | MirLoadLocal local -> add loads local block
                | MirBinary(_, MirViewReplace, incoming) ->
                    moved incoming |> Option.iter (fun local -> add replaces local block)
                | _ -> ()

                MirValue.children value |> List.iter (count block)

            for block in function'.Blocks do
                (block.Instructions |> List.collect MirInstruction.values)
                @ (block.Terminator |> Option.map MirTerminator.values |> Option.defaultValue [])
                |> List.iter (count block.Id)

            let takeParameters =
                function'.Parameters
                |> List.indexed
                |> List.choose (fun (index, parameter) ->
                    let local = parameter.LocalId

                    if
                        parameter.Mode = Take
                        && unusedBeforeReplace checkWork blocks loads replaces local
                    then
                        Some(
                            local,
                            { Root = BoundarySignature.indexRoot function'.HasReceiver index
                              Path = [] }
                        )
                    else
                        None)
                |> Map.ofList

            fun (value: MirValue) ->
                match value.Kind with
                | MirBinary(_, MirViewReplace, incoming) ->
                    moved incoming |> Option.bind (fun local -> Map.tryFind local takeParameters)
                | _ -> None

        // A type that carries relations only through a callable it can hold: an input's
        // value of it carries no facts (only a closure literal carries its captures,
        // factsCore), and a result of it that carries none states no fact, as before
        // RR-10, so an interface slot that states none still covers it.
        let callableOnly typeId =
            catalog.CallableTypes.Contains typeId
            && typeId <> builtins.StringView
            && not (relationTypes.Contains typeId)
            && not (catalog.AllocationBackedTypes.Contains typeId)

        // A call whose contract describes no result fact leaves a result independent when
        // its type is allocation-backed but holds no view: only a body's inference states
        // that backing, and a template application, an interface slot or a callable type
        // that cannot state it reads as it did before allocation backing existed (its
        // callers' assumption is G10B's).
        let undescribedIndependent resultType =
            resultType <> builtins.StringView && not (relationTypes.Contains resultType)

        // Initialized storage owners have two independent contracts at one MIR
        // result: the initializer's callable contract and the constructor's
        // StorageDestination backing. Keep both in their own parameter spaces.
        // C33 (round-1 F3): a contract states no fact of a call's failure payload, so an
        // allocation-backed payload reads as backed by every argument of its call that can
        // be a caller-default source, as the borrow recovery's caller reading does
        // (BorrowRecovery.failureBacking).
        let failurePayloadCall (value: MirValue) =
            match BorrowForms.invokeFailure value with
            | Some predecessor when catalog.AllocationBackedTypes.Contains value.Type ->
                resolveCall
                    { Kind = MirInvokeSuccess predecessor
                      Type = builtins.Unit }
                |> Option.bind (fun ((signature: BoundarySignature), _, _, (arguments: MirValue list), isForeign) ->
                    let sources =
                        arguments
                        |> List.indexed
                        |> List.filter (fun (_, argument) -> callerDefaultSource argument.Type)
                        |> List.map (fun (index, _) ->
                            { Root = BoundarySignature.indexRoot signature.HasReceiver index
                              Path = [] })

                    if sources.IsEmpty then
                        None
                    else
                        RelationDescriptor.create [ BackedBy({ Root = ResultRoot; Path = [] }, sources) ]
                        |> Result.toOption
                        |> Option.map (fun relations -> signature, value.Type, relations, arguments, isForeign))
            | Some _
            | None -> None

        // C1 soundness F-1c: an initialized owner's elements are its initializer callback's
        // results (BorrowCalls.ownerBackingCall). A callback whose contract names no result
        // source for an allocation-backed or open result (a template application, or an open
        // exit, read as independent by undescribedIndependent) leaves each result to the
        // caller default (G10B), as the in-body recovery reads it
        // (BorrowRecovery.undescribedBacking): backed by every callback argument (its
        // captures) that is a caller-default source.
        let initializerCallbackDefault (value: MirValue) =
            resolveOwnerBacking value
            |> Option.bind (fun (_, _, _, (arguments: MirValue list), _) ->
                arguments
                |> List.choose (fun argument ->
                    match BorrowForms.call argument with
                    | ValueCall.DirectCall _ -> resolveCall argument
                    | ValueCall.ScopeCall _
                    | ValueCall.InterfaceCall _
                    | ValueCall.CallableCall _
                    | ValueCall.InvokedCall _
                    | ValueCall.NotACall -> None)
                |> List.tryPick
                    (fun
                        ((signature: BoundarySignature),
                         resultType,
                         relations,
                         (callbackArguments: MirValue list),
                         isForeign) ->
                        // No result source: no result fact, or an owned result (a template
                        // application's undescribed result reads as owned, undescribedIndependent).
                        let undescribed =
                            InferredBorrowOrigin.resultOrigins signature relations
                            |> List.forall (fun (_, origin) -> Option.isNone origin)
                            && (catalog.AllocationBackedTypes.Contains resultType || holdsOpen resultType)

                        let sources =
                            callbackArguments
                            |> List.indexed
                            |> List.filter (fun (_, argument) -> callerDefaultSource argument.Type)
                            |> List.map (fun (index, _) ->
                                { Root = BoundarySignature.indexRoot signature.HasReceiver index
                                  Path = [] })

                        if undescribed && not sources.IsEmpty then
                            RelationDescriptor.create [ BackedBy({ Root = ResultRoot; Path = [] }, sources) ]
                            |> Result.toOption
                            |> Option.map (fun relations ->
                                signature, value.Type, relations, callbackArguments, isForeign)
                        else
                            None))

        // Whether a call value invokes a callable value, directly or as an invoke's success:
        // its callee is then argument zero of its call (BorrowCalls.callableValue).
        let invokesCallable (value: MirValue) =
            let callable =
                function
                | ValueCall.CallableCall _ -> true
                | ValueCall.DirectCall _
                | ValueCall.InterfaceCall _
                | ValueCall.ScopeCall _
                | ValueCall.InvokedCall _
                | ValueCall.NotACall -> false

            match BorrowForms.call value with
            | ValueCall.InvokedCall predecessor ->
                Map.tryFind predecessor blocks
                |> Option.bind _.Terminator
                |> Option.exists (BorrowForms.terminatorCall >> callable)
            | ValueCall.CallableCall _ -> true
            | ValueCall.DirectCall _
            | ValueCall.InterfaceCall _
            | ValueCall.ScopeCall _
            | ValueCall.NotACall -> false

        // BORROW-CLOSEOUT-002 C2 (CO-R33, N-2): a call whose contract names no result source
        // for an allocation-backed result that holds no view (a template application whose
        // result depends on its type arguments, a body that states none) leaves that result to
        // the caller default (G10B), as the in-body recovery reads it
        // (BorrowRecovery.undescribedBacking): backed by every argument that is a caller-default
        // source, a callable included (its captures, G10B). Read as independent, an exit
        // beside a described one (`Mix` returning a storage box or `Head[Box[i32]](change it)`)
        // published only the described exit's backing, which its callers read as exact.
        //
        // An invoked callable (soundness #12, CO-R72, CO-R78) is argument zero of its own call
        // (the environment as first parameter, BorrowCalls.callableValue), so its environment
        // (captures) is a source as every callable argument is (G10B2). A callable type whose
        // contract states a result source (C5's stated callable facts) is described:
        // `undescribed` is false and those stated facts govern.
        let undescribedCallDefault (value: MirValue) =
            resolveCall value
            |> Option.bind
                (fun ((signature: BoundarySignature), resultType, relations, (arguments: MirValue list), isForeign) ->
                    // The call value's own type: a template application's signature names its
                    // template's result type (`T` of `Head[T]`).
                    let undescribed =
                        not isForeign
                        && undescribedIndependent value.Type
                        && catalog.AllocationBackedTypes.Contains value.Type
                        // An open-typed value is BP-R236 part 2's (noteUnnamedOpenOrigin).
                        && not (holdsOpen value.Type)
                        && InferredBorrowOrigin.resultOrigins signature relations
                           |> List.forall (fun (_, origin) -> Option.isNone origin)

                    let sources =
                        arguments
                        |> List.indexed
                        |> List.filter (fun (_, argument) -> callerDefaultSource argument.Type)
                        |> List.map (fun (index, _) ->
                            { Root = BoundarySignature.indexRoot signature.HasReceiver index
                              Path = [] })

                    if undescribed && not sources.IsEmpty then
                        RelationDescriptor.create [ BackedBy({ Root = ResultRoot; Path = [] }, sources) ]
                        |> Result.toOption
                        |> Option.map (fun relations -> signature, resultType, relations, arguments, isForeign)
                    else
                        None)

        let relationCall value =
            let calls =
                [ resolveCall value
                  resolveOwnerBacking value
                  initializerCallbackDefault value
                  undescribedCallDefault value
                  failurePayloadCall value ]
                |> List.choose id

            match calls with
            | [] -> None
            | (signature, resultType, relations, arguments, isForeign) :: additional ->
                Some(signature, resultType, relations, arguments, isForeign, additional)

        // BP-R236 part 2: an open-typed call value (an awaited call reads as its call, a
        // fallible call as its invoke success) whose origin no template-level reading names
        // (no relation reading, or one that names no result source) leaves the exit
        // undescribed. A checked primitive's success (MutableSpan.GetDisjointMut) is no call:
        // its view names its operand (DerivedView).
        let rec openCall (value: MirValue) =
            match BorrowForms.call value with
            | ValueCall.DirectCall _
            | ValueCall.InterfaceCall _
            | ValueCall.CallableCall _ -> Some value
            | ValueCall.InvokedCall _ ->
                if (checkedPredecessorValue blocks value).IsNone then
                    Some value
                else
                    None
            | ValueCall.ScopeCall _ -> None
            | ValueCall.NotACall ->
                MirValue.children value
                |> List.tryExactlyOne
                |> Option.filter (fun nested -> value.Kind = MirAwait nested)
                |> Option.bind openCall

        let noteUnnamedOpenOrigin (value: MirValue) =
            match openCall value |> Option.filter (fun call -> holdsOpen call.Type) with
            | Some call ->
                // An invoked callable whose contract names no result source (its conservative
                // reading states an owned result, which only a stated callable fact could make
                // exact) names no origin either (soundness #12, CO-R72).
                let names (signature, relations) =
                    let origins = InferredBorrowOrigin.resultOrigins signature relations

                    if invokesCallable call then
                        origins |> List.exists (fun (_, origin) -> Option.isSome origin)
                    else
                        not origins.IsEmpty

                let unnamed =
                    match relationCall call with
                    | None -> true
                    | Some(signature, _, relations, _, _, additional) ->
                        not (names (signature, relations))
                        && additional
                           |> List.forall (fun (signature, _, relations, _, _) -> not (names (signature, relations)))

                if unnamed then
                    unnamedOpenOrigin.Value <- true
            | None -> ()

        let copiedRawDescriptor (value: MirValue) =
            let rec projected (value: MirValue) =
                match value.Kind with
                | MirField _ -> true
                | MirPass(_, _, _, _, nested)
                | MirTransfer(_, _, nested) -> projected nested
                | _ -> false

            projected value
            && value.Type <> builtins.StringView
            && relationTypes.Contains value.Type
            && not (viewTypes.Contains value.Type)

        // Wrappers and compiler views whose result borrows exactly what their operand
        // borrows. A place looks through them; an origin follows their operand even
        // when the operand is a computed value, such as a checked slice. A Shared owner's
        // Get is a view of the owner's storage, as a fixed array's span is (IE-17).
        let (|TransparentBorrow|_|) (value: MirValue) =
            match value.Kind with
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested)
            | MirOpaquePack(_, nested)
            | MirErasedPack(_, _, nested)
            | MirUnary(MirViewRead, nested)
            // An interpolation capture is a readonly view of its operand's place.
            | MirUnary(MirBorrowPlace, nested)
            | MirUnary((MirPointerNullable | MirAssumeNonNull | MirPointerReinterpret | MirViewFromRaw _ | MirMutViewFromRaw _ | MirStringAsBytes | MirMutableSpanAsSpan | MirSpanAsPointer | MirMutableSpanAsPointer | MirOwnedArrayAsPointer | MirSpanUtf8View | MirSpanIter | MirMutableSpanIter | MirMutableSpanMut | MirFixedArrayAsSpan | MirFixedArrayAsMutableSpan | MirListAsSpan | MirListAsMutableSpan | MirSmallListAsSpan | MirSmallListAsMutableSpan | MirSharedGet | MirBoxGet | MirBoxGetMut),
                       nested)
            | MirBinary(nested, (MirSpanFromRaw _ | MirMutableSpanFromRaw _), _) -> Some nested
            // A consuming iterator holds its collection's storage and elements (MirOperation.elements).
            | _ ->
                match MirOperation.elements value.Kind with
                | Some(nested, HoldsElements) -> Some nested
                | Some(_, (MovesElementOut _ | MovesElementsToCallback _))
                | None -> None

        let operationBacking (value: MirValue) =
            let value = checkedPredecessorValue blocks value |> Option.defaultValue value

            MirOperation.valueClassification typeDefinitions value
            |> Option.bind (fun usage ->
                usage.Classification.Backing
                |> Option.map (fun backing -> usage.Operand, backing))

        let operationBackingTarget target value =
            operationBacking value
            |> Option.map (fun (_, backing) ->
                let path =
                    match backing.ResultPath with
                    | DirectOperationResult -> []
                    | OptionPayloadOperationResult -> OptionSemanticRoles.payloadPath

                { target with
                    Path = target.Path @ path })
            |> Option.defaultValue target

        let rec place projections (value: MirValue) =
            checkWork ()

            match value.Kind with
            | MirLoadLocal local ->
                Some
                    { Root = local
                      Projections = projections }
            | MirField(receiver, field) ->
                match Map.tryFind receiver.Type typeDefinitions with
                | Some { Kind = MirOpaque _ } -> place [] receiver
                | Some { Kind = MirView _ }
                | Some { Kind = MirMutView _ } -> place projections receiver
                | _ -> place (FieldProjection field :: projections) receiver
            | MirCasePayload(receiver, caseId, field, _) ->
                place (CaseFieldProjection(caseId, field) :: projections) receiver
            | _ ->
                match value with
                | TransparentBorrow nested -> place projections nested
                | _ -> None

        let fieldNames = catalog.FieldNames
        let cases = catalog.Cases

        let boundaryType = MirRelationCatalog.boundaryTypeAt checkWork typeDefinitions

        // A boundary path as a caller can name it: it stops at an owner (an opaque type),
        // as `place` stops at one, because an owner's storage is not a boundary path
        // (HirRelations' publicPath, moved). It also stops at a fixed array: an array is
        // one borrowed path (BorrowClassifier's shape), so no element field is a boundary
        // path.
        let rec publicPath typeId path =
            checkWork ()

            match path, Map.tryFind typeId typeDefinitions with
            | [], _ -> []
            | _ :: _, _ when Map.containsKey typeId fixedArrays -> []
            | _ :: _, None when BuiltinTypes.tryIdentity builtins typeId |> Option.isSome -> []
            | _, Some { Kind = MirOpaque _ } -> []
            | _, Some definition when
                OwnershipObligations.builtinStorageOwner (
                    ownershipRepresentation definition.Kind definition.InlineOpaque
                )
                ->
                // Lowered collection owners keep their representation-hidden boundary.
                // Initializer payload paths remain precise until they enter this owner;
                // its public prefix carries every origin, including nested allocation.
                []
            | name :: rest, Some definition ->
                match definition.Fields |> List.tryFind (fun field -> field.Name = name) with
                | Some field -> name :: publicPath field.Type rest
                | None ->
                    match
                        definition.Cases
                        |> List.tryFind (fun case -> case.Name = name && case.Fields.Length = 1)
                    with
                    | Some case ->
                        match rest with
                        | fieldName :: fieldRest when fieldName = case.Fields.Head.Name ->
                            name :: fieldName :: publicPath case.Fields.Head.Type fieldRest
                        | _ -> name :: publicPath case.Fields.Head.Type rest
                    | None -> path
            | _ -> path

        // A path cut at the first name its type has as neither a field nor a case (a type
        // without a definition keeps the rest, as publicPath keeps it).
        let rec namedPath typeId path =
            checkWork ()

            match path, Map.tryFind typeId typeDefinitions with
            | [], _ -> []
            | _ :: _, _ when Map.containsKey typeId fixedArrays -> []
            | name :: rest, Some definition ->
                match definition.Fields |> List.tryFind (fun field -> field.Name = name) with
                | Some field -> name :: namedPath field.Type rest
                | None ->
                    match
                        definition.Cases
                        |> List.tryFind (fun case -> case.Name = name && case.Fields.Length = 1)
                    with
                    | Some case ->
                        match rest with
                        | fieldName :: fieldRest when fieldName = case.Fields.Head.Name ->
                            name :: fieldName :: namedPath case.Fields.Head.Type fieldRest
                        | _ -> name :: namedPath case.Fields.Head.Type rest
                    | None -> []
            | _, None -> path

        // A source extended by a callee's boundary path. A source cut at an owner is the
        // whole owner, so a callee path below it is dropped: appending it would name a
        // path the owner lacks (Std.Sync GetOrInit read `self.Ready` through
        // `self.Value.State`), or, by a coincident name, a narrower one than was lent. A path
        // the parameter's type does not have stops at its longest prefix that it has: a
        // source that reaches any part of a local (an in-place source, which a whole copy
        // of the local carries at its root) is not narrowed by a read of a field it lacks,
        // and a cycle of such reads cannot grow the path without end.
        let extendSource (source: BoundaryPlace) (path: string list) =
            if path.IsEmpty then
                source
            else
                let whole = source.Path @ path

                match BoundarySignature.item function'.HasReceiver source function'.Parameters with
                | Some parameter ->
                    { source with
                        Path = publicPath parameter.Type whole |> namedPath parameter.Type }
                | None -> { source with Path = whole }

        let inPlaceSources =
            MirRelationCatalog.inPlaceSources
                checkWork
                typeDefinitions
                (mayCarryRelation Set.empty)
                function'.HasReceiver
                (function'.Parameters |> List.map _.Type)

        let opaqueResultTarget target =
            target.Root = ResultRoot
            && (boundaryType exitType target.Path
                |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
                |> Option.exists (fun definition ->
                    match definition.Kind with
                    | MirOpaque _ -> true
                    | _ -> false))

        // A product field's target: the field's path, except inside an opaque result.
        let fieldTarget target name =
            if opaqueResultTarget target then
                target
            else
                { target with
                    Path = target.Path @ [ name ] }

        // A projection that names a field or a case payload, not an element.
        let structuralProjection projection =
            match projection with
            | FieldProjection _
            | CaseFieldProjection _ -> true
            | IndexProjection _
            | RangeProjection _
            | AffineIndexProjection _
            | AffineRangeProjection _ -> false

        // An entry value at a selection. An element (an index or range selection) cannot be
        // rebuilt as a value; it lives in its container's storage, a public path that stops at
        // its owner (publicPath), so the container's entry is read instead: an upper bound, as
        // a coarse transfer reads its whole argument (recoverCoarseTransfer, BP-R231).
        let selectedEntry origin selection =
            BorrowPlaces.projectedValue
                typeDefinitions
                fixedArrays
                origin
                (selection |> List.takeWhile structuralProjection)

        let projectionNames projections =
            projections
            |> List.fold
                (fun names projection ->
                    names
                    |> Option.bind (fun values ->
                        match projection with
                        | FieldProjection field ->
                            Map.tryFind field fieldNames |> Option.map (fun name -> values @ [ name ])
                        | CaseFieldProjection(caseId, field) ->
                            Map.tryFind caseId cases
                            |> Option.bind (fun case ->
                                if case.Fields.Length = 1 then
                                    Some(values @ [ case.Name ])
                                else
                                    Map.tryFind field fieldNames
                                    |> Option.map (fun fieldName -> values @ [ case.Name; fieldName ]))
                        | IndexProjection _
                        | RangeProjection _
                        | AffineIndexProjection _
                        | AffineRangeProjection _ -> None))
                (Some [])

        let instructions = function'.Blocks |> instructionsWithWork checkWork |> Seq.toList

        // A local's value is known only when it is stored once.
        let storedValues =
            instructions
            |> List.choose (function
                | MirSnapshotLocal(local, value)
                | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) -> Some(local, value)
                | _ -> None)
            |> List.groupBy fst
            |> List.choose (fun (local, stores) ->
                match stores with
                | [ _, value ] -> Some(local, value)
                | _ -> None)
            |> Map.ofList

        let rec splitResult visiting (value: MirValue) =
            match value.Kind with
            | MirBinary(_, MirMutableSpanSplitAt, _) -> true
            | MirLoadLocal local when not (Set.contains local visiting) ->
                Map.tryFind local storedValues
                |> Option.exists (splitResult (Set.add local visiting))
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested) -> splitResult visiting nested
            | MirInvokeSuccess _ -> checkedPredecessorValue blocks value |> Option.exists (splitResult visiting)
            | _ -> false

        // Each half of a split borrows the whole split operand, so selecting a half
        // adds no path to the operand's boundary place.
        let originProjectionNames source =
            match source.Projections with
            | FieldProjection _ :: rest when
                Map.tryFind source.Root storedValues |> Option.exists (splitResult Set.empty)
                ->
                projectionNames rest
            | _ -> projectionNames source.Projections

        // A directly held write token passed by Look lends exclusive authority over its
        // referent (OD2b), so views derived from it are exclusive (as in HirRelations).
        let writeTokens =
            MirParameterPassing.writeTokens typeDefinitions (function'.Parameters |> List.map _.Type)

        let mutable origins =
            Seq.zip function'.Parameters writeTokens
            |> Seq.indexed
            |> mapWithWork checkWork (fun (index, (parameter, writeToken)) ->
                let root = BoundarySignature.indexRoot function'.HasReceiver index

                let mode =
                    if parameter.Mode = Look && writeToken then
                        Change
                    else
                        parameter.Mode

                parameter.LocalId, ({ Root = root; Path = [] }, AccessOrigin mode))

        let parameterEntryOrigins = origins
        let snapshots = snapshotSources checkWork function'

        // A Take parameter's origin stays Take through views of what it carries and
        // through fields; a view of its own storage has no origin (BA1, the MIR loan
        // check reports that escape).
        // The one derivation table both origin readers use (FN3 stage 2, obligation 7): how a
        // value's origin reads through the operation that derives it from its operand.
        let derivedMode (value: MirValue) mode =
            match operationBacking value with
            | Some _ -> BackingOrigin
            | None when catalog.SharedCopyTypes.Contains value.Type -> AccessOrigin Look
            | None ->
                match value.Kind with
                | MirUnary((MirStringAsBytes | MirMutableSpanAsSpan | MirSpanAsPointer | MirSpanUtf8View | MirFixedArrayAsSpan | MirListAsSpan | MirSmallListAsSpan | MirBoxGet),
                           _) -> AccessOrigin Look
                | _ when copiedRawDescriptor value -> BackingOrigin
                | _ -> mode

        let originMode (value: MirValue) mode =
            let derived = derivedMode value mode

            if storageView value then
                InferredBorrowOrigin.deriveStorageView derived mode
            else
                Some(InferredBorrowOrigin.derive derived mode)

        let rec origin value =
            checkWork ()
            let value = snapshotSource checkWork snapshots Set.empty value

            match place [] value with
            | Some source ->
                Map.tryFind source.Root origins
                |> Option.bind (fun (boundary, mode) ->
                    originProjectionNames source
                    |> Option.bind (fun path ->
                        originMode value mode
                        |> Option.map (fun mode -> extendSource boundary path, mode)))
            | None ->
                match checkedPredecessorValue blocks value with
                | Some checkedValue -> origin checkedValue
                | None ->
                    match value.Kind with
                    | MirUnary((MirPointerNullable | MirAssumeNonNull | MirPointerReinterpret), source) -> origin source
                    | MirUnary(_, source) when operationBacking value |> Option.isSome ->
                        origin source
                        |> Option.bind (fun (boundary, mode) ->
                            originMode value mode |> Option.map (fun mode -> boundary, mode))
                    | MirBinary(source,
                                (MirSpanPrefix | MirSpanSuffix | MirSpanSlice | MirMutableSpanSlice | MirMutableSpanSplitAt | MirMutableSpanGetDisjointMut | MirFixedArrayIndex | MirPointerOffset),
                                _)
                    | MirBinary(source, (MirSpanFromRaw _ | MirMutableSpanFromRaw _), _) -> origin source
                    | _ ->
                        match value, Map.tryFind value.Type typeDefinitions with
                        | TransparentBorrow nested, _ ->
                            origin nested
                            |> Option.bind (fun (boundary, mode) ->
                                originMode value mode |> Option.map (fun mode -> boundary, mode))
                        | _, Some definition when definition.Kind = MirViewStruct ->
                            relationCall value |> Option.bind callOrigin
                        | _ -> None

        and callOrigin ((signature: BoundarySignature), _, relations, arguments, _, _) =
            checkWork ()
            let hasReceiver = signature.HasReceiver

            let source =
                InferredBorrowOrigin.resultOrigins signature relations
                |> List.choose (function
                    | { Path = [] }, Some([ source ], kind) -> Some(source, kind)
                    | _ -> None)

            match source with
            | [ boundary, kind ] ->
                let candidate =
                    BoundarySignature.item hasReceiver boundary arguments
                    |> Option.orElseWith (fun () ->
                        match boundary.Root, boundary.Path, hasReceiver with
                        | EnvironmentRoot, [], true -> List.tryHead arguments
                        | _ -> None)

                candidate
                |> Option.bind origin
                |> Option.map (fun (place, mode) ->
                    extendSource place boundary.Path, InferredBorrowOrigin.through kind mode)
            | _ -> None

        let mutable ownedLocals = Set.empty

        let rec owned (value: MirValue) =
            checkWork ()

            match value.Kind with
            | MirScalarConstantRecipe _
            | MirConstantParameter _
            | MirFloatConstant _
            | MirInt32Constant _
            | MirInt64Constant _
            | MirUnsignedConstant _
            | MirStringConstant _
            | MirBooleanConstant _
            | MirUnitConstant -> true
            // A static function value has no environment (RR-10): it carries nothing.
            | MirFunctionAddress _
            | MirInterfaceMethodAddress _ -> true
            | MirUnary((MirProcessArgumentCount _ | MirProcessArgument _), _) -> true
            | MirUnary((MirOutTake | MirAssumeInit), _) -> true
            | MirUnary((MirStringByteCount | MirSpanCount | MirMutableSpanCount | MirFixedArrayCount | MirListCount | MirListCapacity | MirListIsEmpty),
                       _) -> true
            | MirLoadLocal local -> Set.contains local ownedLocals
            | MirTransfer(_, _, nested)
            | MirPass(_, _, _, _, nested)
            | MirOpaquePack(_, nested)
            | MirErasedPack(_, _, nested)
            | MirUnary(_, nested)
            | MirField(nested, _)
            | MirCasePayload(nested, _, _, _) -> owned nested
            | MirBinary(left, _, right) -> owned left && owned right
            | MirProduct(_, fields) -> fields |> List.forall (snd >> owned)
            | MirFixedArrayValue values -> values |> List.forall owned
            | MirFixedArrayRepeat(value, _) -> owned value
            | MirSumCase(_, _, values) -> values |> List.forall owned
            | _ -> false

        let storeCounts =
            instructions
            |> List.choose (function
                | MirSnapshotLocal(local, _)
                | (MirInitializeLocal(local, _) | MirStoreLocal(local, _)) -> Some local
                | _ -> None)
            |> List.countBy id
            |> Map.ofList

        // Every value a local can hold (RE1, an upper bound over every path): its whole
        // stores, a parameter's entry value (its origin), and the values a body stores
        // into it in place (partialRetentionFlows: field and element stores, retention
        // calls, closure and deferred Change captures) and, for a place passed or
        // captured by Change, any value that place held, in any of its parts
        // (changeWriteFlows). In-place values may land in any part of the local, so they
        // join it unprojected.
        let wholeStores = instructions |> List.choose MirInstruction.wholeDefinition

        // One graph for both partial-flow walks of this body (R46, as above).
        let graph = (MirFacts.functionStructures () function').Cfg.Graph.Value

        let partialFlows =
            partialRetentionFlows graph builtins typeDefinitions (mayCarryRelation Set.empty) resolveCall function'

        // A place whose type carries no relation has no part that a Change write could
        // rearrange a borrow into (`change self.Value.Poisoned`).
        let inPlaceFlows =
            partialFlows
            @ (changeWriteFlows typeDefinitions function'
               |> List.filter (fun (_, place) -> mayCarryRelation Set.empty place.Type))

        // A Change write only rearranges what its place held, so it never makes an owned
        // local borrow; a value stored in place does.
        let flowTargets = partialFlows |> List.map fst |> Set.ofList
        let parameterLocals = function'.Parameters |> List.map _.LocalId |> Set.ofList

        let mutable changed = true

        while changed do
            checkWork ()
            changed <- false

            for instruction in instructions do
                checkWork ()

                match instruction with
                | MirSnapshotLocal(local, value)
                | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) when
                    Map.tryFind local storeCounts = Some 1
                    && not (parameterLocals.Contains local)
                    && not (Map.containsKey local origins)
                    && not (Set.contains local ownedLocals)
                    ->
                    match origin value with
                    | Some source ->
                        origins <- Map.add local source origins
                        changed <- true
                    | None when not (mayCarryRelation Set.empty value.Type) ->
                        ownedLocals <- Set.add local ownedLocals
                        changed <- true
                    | None when owned value && not (flowTargets.Contains local) ->
                        ownedLocals <- Set.add local ownedLocals
                        changed <- true
                    | None -> ()
                | _ -> ()

        // A local's origins as whole-store aliases (a field read projects them) and, apart,
        // the origins of the values written into it in place, which are never projected.
        // A local one of whose values has no origin is incomplete: a read of it falls back
        // to its facts.
        let mutable joinedOrigins = origins |> Map.map (fun _ source -> [ source ])

        let mutable retainedOrigins =
            Map.empty<LocalId, (BoundaryPlace * InferredBorrowOrigin) list>

        let mutable retainedFacts =
            Map.empty<LocalId, (BoundaryPlace * InferredBorrowOrigin) list>

        // The in-place values store recovery cannot see: retention calls, container
        // mutators, payload writes and deferred Change captures. Field stores and
        // invoked closure replacements are its own point-sensitive definitions.
        let mutable retainedHiddenFacts =
            Map.empty<LocalId, (BoundaryPlace * InferredBorrowOrigin) list>

        let hiddenFlows =
            partialRetentionFlowsAt
                RetentionFlowSelection.Hidden
                graph
                builtins
                typeDefinitions
                (mayCarryRelation Set.empty)
                resolveCall
                function'
            |> List.map (fun (_, local, value) -> local, value)
            |> List.append (changeWriteFlowsWith false typeDefinitions function')
            |> Set.ofList

        let hiddenFlow local (value: MirValue) = hiddenFlows.Contains(local, value)

        // A call retention of a Change source keeps only its allocation backing (CRS1), as
        // the loan check reads it (BorrowIssue.retentionKeeps): what it adds to the target
        // is that source's backing, never a borrow of it.
        let backingOnlyFlows =
            partialRetentionFlowsAt
                RetentionFlowSelection.BackingOnlyCalls
                graph
                builtins
                typeDefinitions
                (mayCarryRelation Set.empty)
                resolveCall
                function'
            |> List.map (fun (_, local, value) -> local, value)
            |> Set.ofList

        // A call retention of a Look source (a slot's stated `backed_by(out, self)`) keeps the
        // source's backing in the target; it keeps a shared borrow of the source only when the
        // target's value can hold one (a view type, a callable, or an open type an application
        // may make one), as an application's contract keeps a borrow only on a path whose type
        // can hold it (BP-R236i). A target that cannot (`out: List[Resource]`) keeps the source's
        // backing alone (BP-R236h fact 2, BP-R236i condition 3): the template and each
        // application then read the same flow.
        let lookSourceFlows =
            partialRetentionFlowsAt
                RetentionFlowSelection.LookSourceCalls
                graph
                builtins
                typeDefinitions
                (mayCarryRelation Set.empty)
                resolveCall
                function'
            |> List.map (fun (_, local, value) -> local, value)
            |> Set.ofList

        let localTypes =
            (function'.Parameters
             |> List.map (fun parameter -> parameter.LocalId, parameter.Type))
            @ [ for block in function'.Blocks do
                    for instruction in block.Instructions do
                        match MirInstruction.declaration instruction with
                        | Some(local, _, typeId) -> yield local, typeId
                        | None -> () ]
            |> Map.ofList

        let canHoldView typeId =
            relationTypes.Contains typeId
            || catalog.CallableTypes.Contains typeId
            || holdsOpen typeId

        let retainedAs local (value: MirValue) (origins: (BoundaryPlace * InferredBorrowOrigin) list) =
            if backingOnlyFlows.Contains(local, value) then
                origins |> List.map (fun (source, _) -> source, BackingOrigin)
            elif lookSourceFlows.Contains(local, value) then
                let holdsView = Map.tryFind local localTypes |> Option.forall canHoldView

                origins
                |> List.collect (fun (source, origin) ->
                    match origin with
                    | AccessOrigin Look when holdsView -> [ source, origin; source, BackingOrigin ]
                    | AccessOrigin Look -> [ source, BackingOrigin ]
                    | _ -> [ source, origin ])
                |> List.distinct
            else
                origins

        let mutable retainedSourceFacts =
            Map.empty<LocalId, (BoundaryPlace * InferredBorrowOrigin) list>

        // A source written into some local in place (its retained origins or facts, as
        // inPlaceSources reads them) may sit in any part of that local, so no read path and
        // no callee boundary path narrows it, wherever it flows next (a whole copy of the
        // local, a call argument, a call result): narrowing it would name the path the
        // value had before the write (WC-15). A whole-store source equal to one stays as
        // wide (an upper bound, RE1).
        let inPlaceSource (source: BoundaryPlace) =
            [ retainedOrigins; retainedFacts; retainedSourceFacts ]
            |> List.exists (
                Map.exists (fun _ values ->
                    values
                    |> List.exists (fun (boundary, _) -> inPlaceSources boundary |> List.contains source))
            )

        // A source read through `path`: extended by it unless it is an in-place source.
        let readSource (source: BoundaryPlace) (path: string list) =
            if inPlaceSource source then
                source
            else
                extendSource source path

        let mutable incompleteOrigins = Set.empty<LocalId>
        let mutable joinedChanged = true
        let mutable inferenceDiverged = false

        let joinedMode (value: MirValue) mode =
            InferredBorrowOrigin.derive (derivedMode value mode) mode

        let rec joinedOrigin (value: MirValue) =
            checkWork ()

            // As `origin` reads them: a view of a Take input's own storage has no origin
            // (BA1, InferredBorrowOrigin.deriveStorageView), so the return is left to the
            // loan check (SEM351); every other origin derives by `joinedMode`.
            let joinedModes origins =
                if storageView value && origins |> List.exists (snd >> (=) (AccessOrigin Take)) then
                    None
                else
                    Some(origins |> List.map (fun (boundary, mode) -> boundary, joinedMode value mode))

            match place [] value with
            | Some source when incompleteOrigins.Contains source.Root -> None
            | Some source ->
                let retained =
                    Map.tryFind source.Root retainedOrigins
                    |> Option.defaultValue []
                    |> List.collect (fun (boundary, mode) ->
                        inPlaceSources boundary |> List.map (fun boundary -> boundary, mode))

                Map.tryFind source.Root joinedOrigins
                |> Option.bind (fun values ->
                    originProjectionNames source
                    |> Option.bind (fun path ->
                        (values |> List.map (fun (boundary, mode) -> readSource boundary path, mode))
                        @ retained
                        |> joinedModes))
            | None ->
                match checkedPredecessorValue blocks value with
                | Some checkedValue -> joinedOrigin checkedValue
                | None ->
                    match operandOrigin value with
                    | ProcessArgumentOrigin -> Some []
                    | SameOrigin source -> joinedOrigin source
                    | UnaryOperandOrigin source when operationBacking value |> Option.isSome ->
                        joinedOrigin source |> Option.bind joinedModes
                    | UnaryOperandOrigin _
                    | NoOperandOrigin ->
                        match value with
                        | TransparentBorrow nested -> joinedOrigin nested |> Option.bind joinedModes
                        | _ -> joinedCallValueOrigin value

        and joinedCallValueOrigin (value: MirValue) =
            relationCall value
            |> Option.bind (fun (signature, resultType, relations, arguments, isForeign, additional) ->
                let calls = (signature, resultType, relations, arguments, isForeign) :: additional

                let carriesFacts ((signature: BoundarySignature), _, relations, _, _) =
                    not (InferredBorrowOrigin.resultOrigins signature relations).IsEmpty

                let calls = List.filter carriesFacts calls

                if calls.IsEmpty then
                    None
                else
                    calls
                    |> List.fold
                        (fun state call ->
                            state
                            |> Option.bind (fun accumulated ->
                                joinedCallOrigins call |> Option.map (fun origins -> accumulated @ origins)))
                        (Some []))

        and joinedCallOrigins ((signature: BoundarySignature), _, relations, arguments, _) =
            checkWork ()
            let hasReceiver = signature.HasReceiver

            // A transferred argument hands the result what it carries (TransferOrigin), so an
            // argument whose type cannot carry a relation (a Copy scalar moved into a Box
            // payload) hands it none (FR1 S2); a borrow or backing of the argument's place
            // keeps the place's origin whatever the argument's type.
            let boundaryOrigins kind boundary =
                let candidate =
                    BoundarySignature.item hasReceiver boundary arguments
                    |> Option.orElseWith (fun () ->
                        match boundary.Root, boundary.Path, hasReceiver with
                        | EnvironmentRoot, [], true -> List.tryHead arguments
                        | _ -> None)

                match candidate with
                | Some argument when kind = TransferOrigin && not (mayCarryRelation Set.empty argument.Type) -> Some []
                | _ ->
                    candidate
                    |> Option.bind joinedOrigin
                    |> Option.map (fun values ->
                        values |> List.map (fun (source, mode) -> readSource source boundary.Path, mode))

            let exact =
                InferredBorrowOrigin.resultOrigins signature relations
                |> List.filter (fun (target, _) -> target.Path.IsEmpty)

            if exact.IsEmpty then
                None
            else
                exact
                |> List.fold
                    (fun state (_, origin) ->
                        state
                        |> Option.bind (fun accumulated ->
                            match origin with
                            | None -> Some accumulated
                            | Some(sources, kind) ->
                                sources
                                |> List.map (fun source ->
                                    boundaryOrigins kind source
                                    |> Option.map (
                                        List.map (fun (place, original) ->
                                            place, InferredBorrowOrigin.through kind original)
                                    ))
                                |> List.fold (Option.map2 (@)) (Some accumulated)))
                    (Some [])
                |> Option.map (List.distinct >> List.sort)

        let mutable joinedPasses = 0
        let passLimit = instructions.Length + inPlaceFlows.Length

        // Adds `values` to `local`'s entry of `table`; Some table when that changed it.
        let joinInto (table: Map<LocalId, 'fact list>) local (values: 'fact list) =
            let current = Map.tryFind local table

            let combined =
                values @ (current |> Option.defaultValue []) |> List.distinct |> List.sort

            if current <> Some combined then
                Some(Map.add local combined table)
            else
                None

        while joinedChanged && joinedPasses <= passLimit do
            checkWork ()
            joinedPasses <- joinedPasses + 1
            joinedChanged <- false

            for local, value in wholeStores do
                checkWork ()

                match joinedOrigin value |> Option.bind (joinInto joinedOrigins local) with
                | Some table ->
                    joinedOrigins <- table
                    joinedChanged <- true
                | None -> ()

            for local, value in inPlaceFlows do
                checkWork ()

                match
                    joinedOrigin value
                    |> Option.map (retainedAs local value)
                    |> Option.bind (joinInto retainedOrigins local)
                with
                | Some table ->
                    retainedOrigins <- table
                    joinedChanged <- true
                | None -> ()

        if joinedChanged then
            inferenceDiverged <- true

        let mutable incompleteChanged = true

        while incompleteChanged do
            checkWork ()

            let incomplete =
                wholeStores @ inPlaceFlows
                |> List.choose (fun (local, value) ->
                    if
                        mayCarryRelation Set.empty value.Type
                        && (joinedOrigin value).IsNone
                        && not (owned value)
                    then
                        Some local
                    else
                        None)
                |> Set.ofList
                |> Set.union incompleteOrigins

            incompleteChanged <- incomplete <> incompleteOrigins
            incompleteOrigins <- incomplete

        // A local's facts from its whole stores (targets relative to the local) and, apart,
        // the sources of the values written into it in place, which reach any part of it.
        // A parameter written in the body starts from its entry value, its own origin; one
        // never written is read through its origin (joinedOrigin).
        let writtenParameterEntries =
            wholeStores @ inPlaceFlows
            |> List.map fst
            |> List.filter parameterLocals.Contains
            |> List.distinct
            |> List.choose (fun local ->
                Map.tryFind local origins
                |> Option.map (fun origin -> local, [ { Root = ResultRoot; Path = [] }, origin ]))
            |> Map.ofList

        // A callable-only parameter's entry value carries no facts (factsCore).
        let mutable localFacts =
            writtenParameterEntries
            |> Map.filter (fun local _ ->
                function'.Parameters
                |> List.exists (fun parameter -> parameter.LocalId = local && callableOnly parameter.Type)
                |> not)

        let mutable unresolvedFactLocals = Set.empty<LocalId>

        let mutable sourceFactsByLocal = writtenParameterEntries

        let mutable unresolvedSourceLocals = Set.empty<LocalId>

        let projectFacts
            (target: BoundaryPlace)
            (path: string list)
            (values: (BoundaryPlace * (BoundaryPlace * InferredBorrowOrigin)) list)
            =
            values
            |> List.choose (fun (nestedTarget, (source, mode)) ->
                let shared = min nestedTarget.Path.Length path.Length

                if List.take shared nestedTarget.Path <> List.take shared path then
                    None
                elif nestedTarget.Path.Length <= path.Length then
                    Some(target, (readSource source (path |> List.skip nestedTarget.Path.Length), mode))
                else
                    Some(
                        { target with
                            Path = target.Path @ (nestedTarget.Path |> List.skip path.Length) },
                        (source, mode)
                    ))
            |> List.distinct
            |> List.sort

        // A read of a local with facts: its whole-store facts projected to the read path,
        // and its in-place sources on the read's target whatever the path, both derived
        // through the read as `joinedOrigin` derives them (a copied descriptor is backing,
        // a shared view Look). None when the local has neither, so the
        // read falls back to its value.
        let localRead target (value: MirValue) (source: Place) stored retained =
            match Map.tryFind source.Root stored, Map.tryFind source.Root retained with
            | None, None -> None
            | whole, inPlace ->
                originProjectionNames source
                |> Option.map (fun path ->
                    (projectFacts target path (whole |> Option.defaultValue [])
                     |> List.map (fun (nested, (boundary, mode)) -> nested, (boundary, joinedMode value mode)))
                    @ (inPlace
                       |> Option.defaultValue []
                       |> List.collect (fun (boundary, mode) ->
                           inPlaceSources boundary
                           |> List.map (fun boundary -> target, (boundary, joinedMode value mode))))
                    |> List.distinct
                    |> List.sort)
                |> Some

        // A closure carries its environment (RR-10): what each capture carries (a copied
        // or taken value's own facts, a Look or Change capture's place origin with that
        // access), on the closure itself, which has no paths. A captured view-struct input
        // stands for its view fields (inPlaceSources): the closure holds no path of it, and
        // a view struct names no storage of its own to borrow. A closure without captures
        // carries nothing.
        let closureFacts read target (captures: (FieldId * MirValue) list) =
            captures
            |> List.fold
                (fun state (_, captured) ->
                    Option.map2
                        (fun accumulated (nested: (BoundaryPlace * (BoundaryPlace * InferredBorrowOrigin)) list) ->
                            accumulated
                            @ (nested
                               |> List.collect (fun (_, (source, mode)) ->
                                   inPlaceSources source |> List.map (fun source -> target, (source, mode)))))
                        state
                        (read { Root = ResultRoot; Path = [] } captured))
                (Some [])
            |> Option.map List.distinct

        let terminatorOf block =
            Map.tryFind block blocks |> Option.bind _.Terminator

        // A view derived from an operand (a subslice, a split half, a raw view, a checked
        // element read or an iterator step) and the path it adds to the result: none, or
        // the Option payload.
        let (|DerivedView|_|) (kind: MirValueKind) =
            match kind with
            // An element moved out of a collection (a step, a SmallList Remove, the old element a
            // Set returns), MirOperation.kindElements.
            | _ when
                (match MirOperation.kindElements terminatorOf kind with
                 | Some(_, MovesElementOut _) -> true
                 | _ -> false)
                ->
                match MirOperation.kindElements terminatorOf kind with
                | Some(source, MovesElementOut OptionPayloadOperationResult) ->
                    Some(source, OptionSemanticRoles.payloadPath)
                | Some(source, MovesElementOut DirectOperationResult) -> Some(source, [])
                | _ -> None
            | MirBinary(source,
                        (MirSpanPrefix | MirSpanSuffix | MirSpanSlice | MirMutableSpanSlice | MirMutableSpanSplitAt | MirMutableSpanGetDisjointMut | MirSpanFromRaw _ | MirMutableSpanFromRaw _),
                        _) -> Some(source, [])
            | MirBinary(source,
                        (MirSpanGetChecked | MirMutableSpanGetChecked | MirMutableSpanGetMutChecked | MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirListGetChecked),
                        _)
            | MirUnary((MirSpanNext | MirMutableSpanNext), source) -> Some(source, OptionSemanticRoles.payloadPath)
            | MirUnary _
            | MirBinary _
            | MirConstantParameter _
            | MirScalarConstantRecipe _
            | MirFloatConstant _
            | MirInt32Constant _
            | MirInt64Constant _
            | MirUnsignedConstant _
            | MirStringConstant _
            | MirBooleanConstant _
            | MirUnitConstant
            | MirLoadLocal _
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
            | MirAtomicOperation _
            | MirFloatOperation _
            | MirIntegerNamed _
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

        let payloadTarget (target: BoundaryPlace) path =
            { target with
                Path = target.Path @ path }

        // A derived view borrows what its operand borrows: the operand's origins when they
        // are known, else its facts (a local joined from a constructor or a payload has
        // facts but no origins). One definition for both readers.
        let deriveOrigins value values =
            values
            |> Option.bind (fun values ->
                values
                |> List.fold
                    (fun state (target, (source, mode)) ->
                        Option.map2
                            (fun values mode -> (target, (source, mode)) :: values)
                            state
                            (originMode value mode))
                    (Some [])
                |> Option.map (List.distinct >> List.sort))

        let deriveAt (at: PointId option) value values =
            if at.IsNone then values else deriveOrigins value values

        let derivedFrom at joined read value source viewTarget =
            (match joined source with
             | Some sources -> Some(sources |> List.map (fun origin -> viewTarget, origin))
             | None ->
                 read { Root = ResultRoot; Path = [] } source
                 |> Option.map (List.map (fun (_, origin: BoundaryPlace * InferredBorrowOrigin) -> viewTarget, origin)))
            |> deriveAt at value

        let joinedAt (at: PointId option) value =
            if at.IsNone then joinedOrigin value else None

        // The local a token argument loads, through its pass.
        let rec tokenLocal (value: MirValue) =
            match value.Kind with
            | MirLoadLocal local -> Some local
            | MirPass(_, _, _, _, passed) -> tokenLocal passed
            | _ -> None

        // FN2 through a call (rev-relations-r1 P2-2): the token argument of a call whose result
        // is only a callee's prior payload, `prior_backed_by(result, slot)`. The call returns
        // the payload the argument's referent held at the call.
        let forwardedTokenArgument (value: MirValue) =
            resolveCall value
            |> Option.bind (fun ((signature: BoundarySignature), _, relations, (arguments: MirValue list), _) ->
                let resultRelations =
                    RelationDescriptor.relations relations
                    |> List.filter (RelationDescriptor.places >> List.exists (fun place -> place.Root = ResultRoot))

                RelationDescriptor.priorPayloads relations
                |> List.tryExactlyOne
                |> Option.filter (fun (target, _) -> target = { Root = ResultRoot; Path = [] })
                |> Option.filter (fun _ -> resultRelations.Length = 1)
                |> Option.bind (fun (_, source) -> BoundarySignature.argumentIndex signature source)
                |> Option.bind (fun index -> List.tryItem index arguments))

        // FN2 (REPLACE-RESULT-BACKING-001): the token parameter whose entry payload (of a
        // relation-carrying, not allocation-backed type, BP-R178) a Replace moves out, a
        // Change token or a directly held Look token (which lends exclusive
        // authority over its referent, language/ownership.md; BP-R134), when its entry
        // lineage is proven: the parameter's local is never stored, its one load in the body
        // is a Replace's operand or the token argument of a call whose result is only that
        // callee's prior payload (`replaced`, rev-relations-r1 P3-1 and P2-2), and that use
        // lies in no block on a cycle. Then no store, Replace or write-through reaches the
        // referent between entry and the move-out on any path, and the token still names
        // its entry referent. Every other shape keeps the token's exclusive reading.
        let priorPayloadTokens =
            let loads = Dictionary<LocalId, int>()
            let replaced = HashSet<LocalId>()

            let rec count (value: MirValue) =
                match value.Kind with
                | MirLoadLocal local ->
                    loads[local] <-
                        (match loads.TryGetValue local with
                         | true, seen -> seen + 1
                         | false, _ -> 1)
                | MirBinary({ Kind = MirLoadLocal local }, MirViewReplace, _) -> replaced.Add local |> ignore
                | _ -> ()

                MirValue.children value |> List.iter count

            let blockValues (block: MirBlock) =
                (block.Instructions |> List.collect MirInstruction.values)
                @ (block.Terminator |> Option.map MirTerminator.values |> Option.defaultValue [])

            for block in function'.Blocks do
                blockValues block |> List.iter count

            // A token forwarded as a callee's prior-payload token is exchanged like a Replace
            // operand: the call moves its referent's payload out.
            let rec forwarded (value: MirValue) =
                forwardedTokenArgument value
                |> Option.bind tokenLocal
                |> Option.iter (replaced.Add >> ignore)

                MirValue.children value |> List.iter forwarded

            for block in function'.Blocks do
                blockValues block |> List.iter forwarded

            let stored =
                function'.Blocks
                |> List.collect (fun block ->
                    block.Instructions
                    |> List.choose (function
                        | MirStoreLocal(local, _)
                        | MirInitializeLocal(local, _)
                        | MirSnapshotLocal(local, _) -> Some local
                        | _ -> None))
                |> Set.ofList

            let successors (block: MirBlock) =
                block.Terminator
                |> Option.map MirTerminator.successors
                |> Option.defaultValue []

            let blocksById =
                function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

            // A block on a cycle reaches itself.
            let cyclic (start: MirBlock) =
                let seen = HashSet<BlockId>()
                let pending = Stack<BlockId>(successors start)
                let mutable found = false

                while not found && pending.Count > 0 do
                    let current = pending.Pop()

                    if current = start.Id then
                        found <- true
                    elif seen.Add current then
                        Map.tryFind current blocksById
                        |> Option.iter (successors >> List.iter pending.Push)

                found

            let rec loadsLocal local (value: MirValue) =
                value.Kind = MirLoadLocal local
                || (MirValue.children value |> List.exists (loadsLocal local))

            let tokens =
                function'.Parameters
                |> List.indexed
                |> List.choose (fun (index, parameter) ->
                    match Map.tryFind parameter.Type typeDefinitions with
                    | Some { Kind = MirMutView payload } when
                        (parameter.Mode = Change || parameter.Mode = Look)
                        // BP-R178: only a payload whose dependencies the caller's payload
                        // recovery follows (a relation-carrying, not allocation-backed type);
                        // an owner's allocation backing behind a container element is not
                        // followed there (a1), so an allocation-backed payload keeps the
                        // token's reading.
                        && relationTypes.Contains payload
                        && not (catalog.AllocationBackedTypes.Contains payload)
                        && not (stored.Contains parameter.LocalId)
                        && replaced.Contains parameter.LocalId
                        && (match loads.TryGetValue parameter.LocalId with
                            | true, 1 -> true
                            | _ -> false)
                        && not (
                            function'.Blocks
                            |> List.exists (fun block ->
                                blockValues block |> List.exists (loadsLocal parameter.LocalId) && cyclic block)
                        )
                        ->
                        Some(
                            parameter.LocalId,
                            { Root = BoundarySignature.indexRoot function'.HasReceiver index
                              Path = [] }
                        )
                    | _ -> None)
                |> Map.ofList

            tokens

        // The proven-lineage token a load of a token parameter names.
        let loadedPriorToken (value: MirValue) =
            tokenLocal value
            |> Option.bind (fun local -> Map.tryFind local priorPayloadTokens)

        // A Replace's moved-out payload, or a call forwarding the token to a callee's prior
        // payload, of a proven-lineage token: its entry payload.
        let priorPayloadToken (value: MirValue) =
            match value.Kind with
            | MirBinary(token, MirViewReplace, _) -> loadedPriorToken token
            | _ -> forwardedTokenArgument value |> Option.bind loadedPriorToken

        let entryFacts =
            parameterEntryOrigins
            |> Map.map (fun _ origin -> [ { Root = ResultRoot; Path = [] }, origin ])

        let resultRoot = { Root = ResultRoot; Path = [] }

        let readEntry carries target (origin: MirValue) =
            if carries && callableOnly origin.Type then
                Some []
            else
                place [] origin
                |> Option.bind (fun source -> localRead target origin source entryFacts Map.empty |> Option.flatten)
                |> Option.map (fun values ->
                    if carries then
                        values
                        |> List.collect (fun (target, source) ->
                            carriedFacts catalog inPlaceSources origin.Type target [ source ])
                    else
                        values)

        // A view of a parameter's stored place borrows that place whatever content a
        // reaching store put there: its access origin is the place's, not the content's.
        // Backing follows the reaching content, so an overwrite still drops the old
        // content's backing (`out = values; return out.AsSpan()` borrows `out` and is
        // backed by what `values` was allocated in). An indexed element (`a[1]`, read in
        // place as the view's operand, or held in an element-address local for a nested
        // index) and a field of one (`a[1].Z`) live in the array's storage, and an array is
        // one borrowed path (publicPath), so a view of either borrows the array's place.
        let elementAddressLocals = elementAddressLocals typeDefinitions blocks function'

        let elementInitializer local = Map.tryFind local elementAddressLocals
        let elementStorage = elementStorage typeDefinitions blocks elementInitializer

        let placeLoan (at: PointId option) operation (source: MirValue) viewTarget =
            let source = elementStorage source |> Option.defaultValue source

            match at, place [] source with
            | Some _, Some stored when
                BorrowPlaces.isStoredPlace source
                && Map.containsKey stored.Root parameterEntryOrigins
                ->
                readEntry false resultRoot source
                |> deriveOrigins operation
                |> Option.map (
                    List.choose (fun (_, (origin, mode)) ->
                        match mode with
                        | BackingOrigin -> None
                        | _ -> Some(viewTarget, (origin, mode)))
                )
            | _ -> Some []

        // An owner parameter names its allocation independently of its payload.
        // Derive only this entry source; converting every held payload fact would
        // make a downgraded Weak keep the strong claim's access loans.
        let readAllocationEntry (operation: MirValue) target (origin: MirValue) =
            if catalog.AllocationBackedTypes.Contains origin.Type then
                readEntry false target origin
                |> deriveOrigins operation
                |> Option.map (
                    List.map (fun (target, source) -> target, InferredBorrowOrigin.transferredOn true source)
                )
            else
                Some []

        let allocationFacts operation facts =
            facts
            |> Option.map (
                List.choose (fun ((target, (source, mode)) as fact) ->
                    let inputOwnsAllocation =
                        BoundarySignature.item function'.HasReceiver source (function'.Parameters |> List.map _.Type)
                        |> Option.bind (fun typeId -> boundaryType typeId source.Path)
                        |> Option.exists catalog.AllocationBackedTypes.Contains

                    if mode = BackingOrigin then
                        Some fact
                    elif inputOwnsAllocation then
                        originMode operation mode
                        |> Option.map (fun mode -> target, InferredBorrowOrigin.transferredOn true (source, mode))
                    else
                        None)
            )

        let reading = HashSet<PointId * MirValue>()

        let producerPoint at value =
            match recovery, at with
            | Some recovery, Some _ ->
                let graph = BorrowRecovery.graphFor recovery.Boundary recovery.Graphs function'
                BorrowRecovery.valueProducerPoint graph at value
            | _ -> at

        // Whether a point read since the last reset omitted a re-read of its own value
        // (recoveredProducer, BP-R231): its reading is the recovered upper bound.
        let selfOmitted = ref false

        // What one origin recovered for a point read of `value` produces, and the selection
        // still to project onto it.
        let recoveredProducer entry read at (value: MirValue) recovered (origin: MirValue, selection, kind) =
            match kind with
            // FN2: a proven-lineage token is reached only through its one Replace, so its
            // entry value here is that Replace's moved-out payload: what the referent held
            // at entry (priorPayloadTokens).
            | BorrowModel.EntryOrigin when (loadedPriorToken origin).IsSome ->
                Some [ resultRoot, ((loadedPriorToken origin).Value, PriorPayloadOrigin) ], []
            // Recovery has selected each carried entry field. Interpret that typed value
            // once: expanding the whole aggregate first would append its field again and
            // retain the aggregate's authority.
            | BorrowModel.EntryOrigin -> selectedEntry origin selection |> Option.bind (entry resultRoot), []
            | BorrowModel.DefinedAt point ->
                read (Some point) resultRoot origin, selection |> List.takeWhile structuralProjection
            // The read value itself, which recovery also names at entry (an input a store
            // changed in place): reading it again would be this read; its entry and the
            // stores are their own origins (BP-R231). That reading is an upper bound (the
            // stores' facts as written); a return whose precise reading exists uses that one
            // (atReturn, selfOmitted).
            | BorrowModel.RootOrigin when
                origin = value
                && recovered
                   |> List.exists (fun (entered, _, _, kind) -> entered = origin && kind = BorrowModel.EntryOrigin)
                ->
                selfOmitted.Value <- true
                Some [], []
            | BorrowModel.RootOrigin ->
                read (Some at) resultRoot origin, selection |> List.takeWhile structuralProjection

        // The canonical recovery owns stores and callback completions. Interpret
        // each recovered producer with the same boundary rules as historical facts.
        let rec pointRead entry read at target (value: MirValue) =
            match recovery with
            | None -> None
            | Some recovery when reading.Add(at, value) ->
                let graph = BorrowRecovery.graphFor recovery.Boundary recovery.Graphs function'
                let active = Set.singleton function'.FunctionId
                let reportsCall value = relationCall value |> Option.isSome

                let recovered =
                    BorrowRecovery.recoverBoundaryValues recovery reportsCall active graph (Some at) (Some at) value
                    |> List.distinct

                let found =
                    if recovered.IsEmpty || recovery.Problem.Problem.IsSome then
                        None
                    else
                        recovered
                        |> List.fold
                            (fun accumulated (origin, prefix, selection, kind) ->
                                let producer, remainingSelection =
                                    recoveredProducer entry read at value recovered (origin, selection, kind)

                                Option.map2
                                    (@)
                                    accumulated
                                    (Option.map2
                                        (fun prefix selection ->
                                            producer
                                            |> Option.map (
                                                projectFacts
                                                    { target with
                                                        Path = target.Path @ prefix }
                                                    selection
                                            ))
                                        (projectionNames prefix)
                                        (projectionNames remainingSelection)
                                     |> Option.flatten))
                            (Some [])
                        |> Option.map (List.distinct >> List.sort)

                reading.Remove(at, value) |> ignore
                found
            | Some _ -> None

        and factsAt (at: PointId option) target (value: MirValue) =
            checkWork ()
            let at = producerPoint at value

            match place [] value with
            | _ when mayCarryRelation Set.empty value.Type && (priorPayloadToken value).IsSome ->
                Some [ target, ((priorPayloadToken value).Value, PriorPayloadOrigin) ]
            | _ when (replacedBacking value).IsSome ->
                let replacing = replacingParameter (exchanged value)

                // A type-parameter result is read as every instance may read it: an
                // allocation-backed owner's backing, and a relation-carrying payload's
                // exclusive borrow of the token (its pointRead reading), so the template's
                // contract covers each application's inference (BP-R187).
                let origins =
                    if typeParameter value.Type then
                        [ AccessOrigin Change; BackingOrigin ]
                    else
                        [ BackingOrigin ]

                // A taken token (`take v: MutView[T]`) moves in while its referent stays the
                // caller's: the payload moved out is backed by what backs that referent, which
                // the caller reads through the token argument (a Take source is its transfer).
                // An exclusive borrow of a Take parameter is no stateable fact (the signature
                // refuses it), so reading one would leave the template's result undescribed and
                // every application SEM358 (BP-R158, C11 SEM358).
                let tokenOrigins tokenOrigin =
                    if tokenOrigin = AccessOrigin Take then
                        [ BackingOrigin ]
                    else
                        origins

                // The token's sources back the whole payload moved out: every one is a fact of
                // this read's own target, whatever path within the token (an opaque holder's
                // `w.Value`) it was stated on.
                factsAt at target (replacedBacking value).Value
                |> Option.map (
                    List.filter (fun (_, (source, _)) -> Some source <> replacing)
                    >> List.collect (fun (_, (source, tokenOrigin)) ->
                        tokenOrigins tokenOrigin |> List.map (fun origin -> target, (source, origin)))
                    >> List.distinct
                    >> List.sort
                )
            | _ when at.IsSome && payloadObservation value ->
                pointRead (readEntry true) factsAt at.Value target value |> deriveOrigins value
            | Some source when at.IsSome && BorrowPlaces.isStoredPlace value ->
                // Store recovery follows whole and field stores and invoked closures; what
                // retention calls, mutators and deferred captures wrote stays an upper bound.
                // The recovery of a view-free owner follows a view it reaches into that view's
                // backing (a Replace result moved out through a token parameter, T2.12c): such
                // an owner borrows nothing, so an access it reaches is backing, as the direct
                // Replace reading above states it (BP-R202).
                let current =
                    pointRead (readEntry true) factsAt at.Value target value
                    |> Option.map (fun facts ->
                        if viewFreeOwner value.Type then
                            accessAsBacking facts
                        else
                            facts)

                let current =
                    match localRead target value source Map.empty retainedHiddenFacts with
                    | Some(Some retained) ->
                        current
                        |> Option.map (fun facts -> facts @ retained |> List.distinct |> List.sort)
                    | Some None
                    | None -> current

                openStoredParts target value current
            | Some _ when at.IsSome -> factsCore at target value
            | Some source when Set.contains source.Root unresolvedFactLocals -> None
            | Some source ->
                localRead target value source localFacts retainedFacts
                |> Option.defaultWith (fun () -> factsCore at target value)
            | None -> factsCore at target value

        // BP-R236f: the store recovery follows only what its catalog can carry, so it omits an
        // open-typed part of a stored value (a pattern-bound `inner` of a `Holder[T]` parameter, an
        // Option payload): the historical reading names that part's origin (the scrutinee's place
        // path), and an unreadable one defers the exit. The point reading stays the one of every
        // part it can see.
        and openStoredParts target (value: MirValue) current =
            if openSourceTemplate && holdsOpen value.Type then
                let openPart (place: BoundaryPlace) =
                    List.length place.Path < List.length target.Path
                    || boundaryType value.Type (List.skip target.Path.Length place.Path)
                       |> Option.forall holdsOpen

                match factsAt None target value with
                | Some historical ->
                    current
                    |> Option.map (fun facts ->
                        facts @ (historical |> List.filter (fst >> openPart))
                        |> List.distinct
                        |> List.sort)
                | None ->
                    unnamedOpenOrigin.Value <- true
                    current
            else
                current

        and factsCore at target (value: MirValue) =
            checkWork ()

            if openSourceTemplate && not unnamedOpenOrigin.Value then
                noteUnnamedOpenOrigin value

            match relationCall value with
            | Some(signature, _, relations, _, _, additional) when
                not (mayCarryRelation Set.empty value.Type)
                && (InferredBorrowOrigin.resultOrigins signature relations |> List.isEmpty)
                && (additional
                    |> List.forall (fun (signature, _, relations, _, _) ->
                        InferredBorrowOrigin.resultOrigins signature relations |> List.isEmpty))
                ->
                Some []
            | Some call -> callFacts at target call
            | None ->
                match joinedAt at value with
                // A callable-only value with an origin is (part of) an input: its
                // environment is not a source of what carries it (CallableContract.sources;
                // stating that transfer is BA11's). Only a closure literal carries its
                // captures (RR-10, closureFacts).
                | Some sources when mayCarryRelation Set.empty value.Type && not (callableOnly value.Type) ->
                    let target = operationBackingTarget target value

                    Some(carriedFacts catalog inPlaceSources value.Type target sources)
                | Some _ -> Some []
                | None ->
                    match operationBacking value with
                    // A result that cannot carry a relation (a Copy payload moved out of a
                    // Box by IntoInner) has no facts to preserve.
                    | Some(source, backing) when
                        backing.PreservePayloadDependencies && mayCarryRelation Set.empty value.Type
                        ->
                        operationFacts at target value source true
                    | _ when not (mayCarryRelation Set.empty value.Type) || owned value -> Some []
                    | Some(source, _) -> operationFacts at target value source false
                    | None -> factsComposite at target value

        and allocationFactsAt operation at target (value: MirValue) =
            checkWork ()
            let at = producerPoint at value

            match place [] value, at with
            | Some _, Some point when BorrowPlaces.isStoredPlace value ->
                pointRead (readAllocationEntry operation) (allocationFactsAt operation) point target value
            | _ ->
                match resolveOwnerBacking value with
                // The initializer also carries its payload's dependencies. Only
                // the constructor's storage destination names this allocation.
                | Some(signature, resultType, relations, arguments, isForeign) ->
                    callFacts
                        at
                        target
                        (signature,
                         resultType,
                         relations,
                         arguments,
                         isForeign,
                         initializerCallbackDefault value |> Option.toList)
                | None ->
                    match operationBacking value with
                    | Some(source, _) -> operationFacts at target value source false
                    | None ->
                        match value.Kind with
                        | MirPass(_, _, _, _, source)
                        | MirTransfer(_, _, source)
                        | MirAwait source -> allocationFactsAt operation at target source
                        // A public call may state only an upper bound. Preserve
                        // its backing and authenticated owner transfers; a Take
                        // of a payload alone does not name the owner's allocation.
                        | _ -> factsAt at target value |> allocationFacts operation

        and operationFacts at target value source preservesPayload =
            let allocation = allocationFactsAt value at resultRoot source

            let carried =
                if preservesPayload then
                    let readEntry target (origin: MirValue) =
                        if catalog.AllocationBackedTypes.Contains origin.Type then
                            readAllocationEntry value target origin
                        else
                            readEntry true target origin

                    match place [] source, at with
                    | Some _, Some point when BorrowPlaces.isStoredPlace source ->
                        pointRead readEntry factsAt point resultRoot source
                    | _ -> factsAt at resultRoot source
                else
                    Some []

            Option.map2 (@) allocation carried
            |> Option.map (
                List.map (fun (nested, origin) ->
                    let result = operationBackingTarget target value

                    { result with
                        Path = result.Path @ nested.Path },
                    origin)
                >> List.distinct
                >> List.sort
            )

        and factsComposite at target (value: MirValue) =
            checkWork ()

            match value.Kind with
            // A started child's result holds only its work (returned on a failed start).
            | MirBinary(_, (MirRetainedCallbackStart _ | MirStructuredChildStart _), work) ->
                sourceFactsAt at target work
            | MirClosedThunk(_, captures, _, _, _) -> closureFacts (factsAt at) target captures
            | MirUnary((MirPointerNullable | MirAssumeNonNull | MirPointerReinterpret), source)
            | MirBinary(source, MirPointerOffset, _) -> factsAt at target source
            | MirTransfer(_, _, nested)
            | MirPass(_, _, _, _, nested)
            | MirErasedPack(_, _, nested)
            | MirAwait nested -> factsAt at target nested
            // A terminator's success value that moves an element out of its receiver (the old
            // element a Set returns, MirOperation.kindElements) is read as that element below
            // (DerivedView); every other success value reads its checked predecessor.
            | MirInvokeSuccess _ when (MirOperation.kindElements terminatorOf value.Kind).IsNone ->
                checkedPredecessorValue blocks value |> Option.bind (factsAt at target)
            | MirOpaquePack(_, nested) ->
                factsAt at { Root = ResultRoot; Path = [] } nested
                |> Option.map (List.map (fun (_, source) -> target, source))
            | MirProduct(_, fields) ->
                fields
                |> List.fold
                    (fun state (field, nested) ->
                        state
                        |> Option.bind (fun accumulated ->
                            Map.tryFind field fieldNames
                            |> Option.bind (fun name ->
                                factsAt at (fieldTarget target name) nested
                                |> Option.map (fun nestedFacts -> accumulated @ nestedFacts))))
                    (Some [])
            | MirFixedArrayValue values ->
                values
                |> List.fold (fun state nested -> Option.map2 (@) state (factsAt at target nested)) (Some [])
            | MirFixedArrayRepeat(nested, _) -> factsAt at target nested
            | MirSumCase(_, caseId, values) ->
                Map.tryFind caseId cases
                |> Option.bind (fun case ->
                    List.zip case.Fields values
                    |> List.fold
                        (fun state (field, value) ->
                            state
                            |> Option.bind (fun accumulated ->
                                factsAt
                                    at
                                    { target with
                                        Path =
                                            target.Path
                                            @ (if case.Fields.Length = 1 then
                                                   [ case.Name ]
                                               else
                                                   [ case.Name; field.Name ]) }
                                    value
                                |> Option.map (fun nested -> accumulated @ nested)))
                        (Some []))
            | MirField(nested, field) ->
                Map.tryFind field fieldNames
                |> Option.bind (fun name ->
                    factsAt at { Root = ResultRoot; Path = [] } nested
                    |> Option.map (projectFacts target [ name ]))
            // An element copied out of a fixed array carries the copied element's facts:
            // an array is one borrowed path (publicPath), so the copy adds no path and no
            // loan of the array's own storage, as a field copy adds only its field path.
            // The recovery follows the same step (BorrowRecovery's FixedArrayIndex push).
            | MirBinary(nested, MirFixedArrayIndex, _) ->
                factsAt at { Root = ResultRoot; Path = [] } nested
                |> Option.map (projectFacts target [])
            | MirCasePayload(nested, caseId, field, _) ->
                Map.tryFind caseId cases
                |> Option.bind (fun case ->
                    let path =
                        if case.Fields.Length = 1 then
                            Some [ case.Name ]
                        else
                            Map.tryFind field fieldNames
                            |> Option.map (fun fieldName -> [ case.Name; fieldName ])

                    path
                    |> Option.bind (fun path ->
                        factsAt at { Root = ResultRoot; Path = [] } nested
                        |> Option.map (projectFacts target path)))
            | DerivedView(source, path) ->
                Option.map2
                    (@)
                    (derivedFrom at (joinedAt at) (factsAt at) value source (payloadTarget target path))
                    (placeLoan at value source (payloadTarget target path))
            | _ ->
                match value with
                | TransparentBorrow source when at.IsSome ->
                    let loan =
                        if storageView value then
                            placeLoan at value source target
                        else
                            Some []

                    Option.map2 (@) (factsAt at target source |> deriveAt at value) loan
                | _ -> None

        // The origins of an argument's own entry place extended by a callee's boundary
        // path (defect #15): a lending source at that path borrows the argument's
        // storage there, whether or not the store recovery selected a carried part at
        // it (it selects only relation-carrying entry fields). A Take entry's storage
        // has no origin (BA1): the loan check reports that escape, as for a direct
        // storage view (deriveStorageView).
        and entryStorageOrigins kind (argument: MirValue) (boundary: BoundaryPlace) =
            joinedOrigin argument
            |> Option.bind (fun values ->
                let origins =
                    values
                    |> List.choose (fun (source, mode) ->
                        match mode with
                        | AccessOrigin Take -> None
                        | _ -> Some(readSource source boundary.Path, InferredBorrowOrigin.through kind mode))

                if origins.IsEmpty then None else Some origins)

        // The facts a call result's boundary source reads from the argument it names.
        and callBoundaryOrigins at kind (signature: BoundarySignature) arguments boundary =
            let candidate =
                BoundarySignature.item signature.HasReceiver boundary arguments
                |> Option.orElseWith (fun () ->
                    match boundary.Root, boundary.Path, signature.HasReceiver with
                    | EnvironmentRoot, [], true -> List.tryHead arguments
                    | _ -> None)

            candidate
            |> Option.bind (fun (argument: MirValue) ->
                // A transferred argument whose type cannot carry a relation (a Copy scalar
                // moved into a Box payload) hands the result nothing (FR1 S2), as in
                // joinedCallOrigins.
                if kind = TransferOrigin && not (mayCarryRelation Set.empty argument.Type) then
                    Some []
                else
                    // A Take carries the supplied value's dependencies; a lending
                    // source names the argument itself, including allocator inputs.
                    let read =
                        if kind = TransferOrigin then
                            factsAt at
                        else
                            sourceFactsAt at

                    // A Look pass of an indexed element (`Items(arr[i].L)` lends the element's shared
                    // view, BP-R243) borrows the array's place, as placeLoan reads the in-place
                    // `arr[i].L.A.AsSpan()`: an array is one borrowed path.
                    let argument =
                        if kind = TransferOrigin then
                            argument
                        else
                            lentArgumentStorage typeDefinitions blocks elementInitializer argument
                            |> Option.defaultValue argument

                    read { Root = ResultRoot; Path = [] } argument
                    |> Option.bind (fun values ->
                        let projected =
                            projectFacts { Root = ResultRoot; Path = [] } boundary.Path values
                            |> List.map snd

                        // Defect #15: the recovery read projects to nothing at a lending
                        // source's path when that path names the argument's storage (the
                        // recovery selects only relation-carrying entry parts). The
                        // origin is then the argument's entry place at that path
                        // (entryStorageOrigins): a forwarded call result's stated
                        // origins are every parameter storage reachable along the
                        // argument's source path, at any projection depth; Owned is
                        // stated only when no such origin exists.
                        if projected.IsEmpty && kind <> TransferOrigin then
                            match entryStorageOrigins kind argument boundary with
                            | Some origins -> Some origins
                            | None -> Some projected
                        else
                            Some projected))

        and callFacts
            at
            target
            ((signature: BoundarySignature), resultType, relations, arguments, isForeign, additional)
            =
            checkWork ()

            let calls = (signature, resultType, relations, arguments, isForeign) :: additional

            let resultRelations =
                calls
                |> List.collect (fun (signature, _, relations, arguments, _) ->
                    InferredBorrowOrigin.resultOrigins signature relations
                    |> List.map (fun (result, origin) -> signature, arguments, result, origin))

            if resultRelations.IsEmpty then
                if isForeign || undescribedIndependent resultType then
                    Some []
                else
                    None
            else
                resultRelations
                |> List.fold
                    (fun state (signature, arguments, result, origin) ->
                        state
                        |> Option.bind (fun accumulated ->
                            match origin with
                            | None -> Some accumulated
                            | Some(sources, kind) ->
                                sources
                                |> List.map (callBoundaryOrigins at kind signature arguments)
                                |> List.fold
                                    (fun state mapped ->
                                        Option.map2
                                            (fun current values ->
                                                (values
                                                 |> List.map (fun (source, original) ->
                                                     { target with
                                                         Path = target.Path @ result.Path },
                                                     (source, InferredBorrowOrigin.through kind original)))
                                                @ current)
                                            state
                                            mapped)
                                    (Some accumulated)))
                    (Some [])

        and sourceFactsAt (at: PointId option) target (value: MirValue) =
            checkWork ()
            let at = producerPoint at value

            match place [] value with
            | _ when mayCarryRelation Set.empty value.Type && (priorPayloadToken value).IsSome ->
                Some [ target, ((priorPayloadToken value).Value, PriorPayloadOrigin) ]
            | _ when at.IsSome && payloadObservation value ->
                pointRead (readEntry false) sourceFactsAt at.Value target value
                |> deriveOrigins value
            | Some _ when at.IsSome && BorrowPlaces.isStoredPlace value ->
                pointRead (readEntry false) sourceFactsAt at.Value target value
            | Some _ when at.IsSome -> sourceFactsCore at target value
            | Some source when Set.contains source.Root unresolvedSourceLocals -> None
            | Some source ->
                localRead target value source sourceFactsByLocal retainedSourceFacts
                |> Option.defaultWith (fun () -> sourceFactsCore at target value)
            | None -> sourceFactsCore at target value

        and sourceFactsCore at target (value: MirValue) =
            checkWork ()

            match relationCall value with
            | Some call -> callFacts at target call
            | None ->
                match joinedAt at value with
                | Some sources ->
                    let target = operationBackingTarget target value
                    Some(sources |> List.map (fun source -> target, source))
                | None ->
                    match operationBacking value with
                    | Some(source, backing) when
                        backing.PreservePayloadDependencies && mayCarryRelation Set.empty value.Type
                        ->
                        operationFacts at target value source true
                    | _ when not (mayCarryRelation Set.empty value.Type) || owned value -> Some []
                    | Some(source, _) -> operationFacts at target value source false
                    | None -> sourceFactsComposite at target value

        and sourceFactsComposite at target (value: MirValue) =
            checkWork ()

            match value.Kind with
            | MirBinary(_, (MirRetainedCallbackStart _ | MirStructuredChildStart _), work) ->
                sourceFactsAt at target work
            | MirClosedThunk(_, captures, _, _, _) -> closureFacts (sourceFactsAt at) target captures
            | MirUnary((MirPointerNullable | MirAssumeNonNull | MirPointerReinterpret), source)
            | MirBinary(source, MirPointerOffset, _) -> sourceFactsAt at target source
            | MirTransfer(_, _, nested)
            | MirPass(_, _, _, _, nested)
            | MirErasedPack(_, _, nested)
            | MirAwait nested -> sourceFactsAt at target nested
            | MirInvokeSuccess _ when (MirOperation.kindElements terminatorOf value.Kind).IsNone ->
                checkedPredecessorValue blocks value |> Option.bind (sourceFactsAt at target)
            | MirOpaquePack(_, nested) ->
                sourceFactsAt at { Root = ResultRoot; Path = [] } nested
                |> Option.map (List.map (fun (_, source) -> target, source))
            | MirProduct(_, fields) ->
                fields
                |> List.fold
                    (fun state (field, nested) ->
                        state
                        |> Option.bind (fun accumulated ->
                            Map.tryFind field fieldNames
                            |> Option.bind (fun name ->
                                sourceFactsAt at (fieldTarget target name) nested
                                |> Option.map (fun nestedFacts -> accumulated @ nestedFacts))))
                    (Some [])
            | MirFixedArrayValue values ->
                values
                |> List.fold (fun state nested -> Option.map2 (@) state (sourceFactsAt at target nested)) (Some [])
            | MirFixedArrayRepeat(nested, _) -> sourceFactsAt at target nested
            | MirSumCase(_, caseId, values) ->
                Map.tryFind caseId cases
                |> Option.bind (fun case ->
                    List.zip case.Fields values
                    |> List.fold
                        (fun state (field, nested) ->
                            state
                            |> Option.bind (fun accumulated ->
                                sourceFactsAt
                                    at
                                    { target with
                                        Path =
                                            target.Path
                                            @ (if case.Fields.Length = 1 then
                                                   [ case.Name ]
                                               else
                                                   [ case.Name; field.Name ]) }
                                    nested
                                |> Option.map (fun nestedFacts -> accumulated @ nestedFacts)))
                        (Some []))
            | MirField(nested, field) ->
                Map.tryFind field fieldNames
                |> Option.bind (fun name ->
                    sourceFactsAt at { Root = ResultRoot; Path = [] } nested
                    |> Option.map (projectFacts target [ name ]))
            // An element copied out of a fixed array, as in factsComposite.
            | MirBinary(nested, MirFixedArrayIndex, _) ->
                sourceFactsAt at { Root = ResultRoot; Path = [] } nested
                |> Option.map (projectFacts target [])
            | MirCasePayload(nested, caseId, field, _) ->
                Map.tryFind caseId cases
                |> Option.bind (fun case ->
                    let path =
                        if case.Fields.Length = 1 then
                            Some [ case.Name ]
                        else
                            Map.tryFind field fieldNames
                            |> Option.map (fun fieldName -> [ case.Name; fieldName ])

                    path
                    |> Option.bind (fun path ->
                        sourceFactsAt at { Root = ResultRoot; Path = [] } nested
                        |> Option.map (projectFacts target path)))
            | DerivedView(source, path) ->
                Option.map2
                    (@)
                    (derivedFrom at (joinedAt at) (sourceFactsAt at) value source (payloadTarget target path))
                    (placeLoan at value source (payloadTarget target path))
            | _ ->
                match value with
                | TransparentBorrow source when at.IsSome ->
                    let loan =
                        if storageView value then
                            placeLoan at value source target
                        else
                            Some []

                    Option.map2 (@) (sourceFactsAt at target source |> deriveAt at value) loan
                | _ -> None

        let facts = factsAt None
        let sourceFacts = sourceFactsAt None

        let mutable sourceFactsChanged = true
        let mutable sourceFactPasses = 0

        let root = { Root = ResultRoot; Path = [] }

        while sourceFactsChanged && sourceFactPasses <= passLimit do
            checkWork ()
            sourceFactPasses <- sourceFactPasses + 1
            sourceFactsChanged <- false

            for local, value in wholeStores do
                checkWork ()

                match sourceFacts root value |> Option.bind (joinInto sourceFactsByLocal local) with
                | Some table ->
                    sourceFactsByLocal <- table
                    sourceFactsChanged <- true
                | None -> ()

            for local, value in inPlaceFlows do
                checkWork ()

                match
                    sourceFacts root value
                    |> Option.bind (List.map snd >> retainedAs local value >> joinInto retainedSourceFacts local)
                with
                | Some table ->
                    retainedSourceFacts <- table
                    sourceFactsChanged <- true
                | None -> ()

        if sourceFactsChanged then
            inferenceDiverged <- true

        let mutable sourcePoisonChanged = true

        while sourcePoisonChanged do
            checkWork ()

            let unresolved =
                wholeStores @ inPlaceFlows
                |> List.choose (fun (local, value) -> if (sourceFacts root value).IsNone then Some local else None)
                |> Set.ofList
                |> Set.union unresolvedSourceLocals

            sourcePoisonChanged <- unresolved <> unresolvedSourceLocals
            unresolvedSourceLocals <- unresolved

        let mutable localFactsChanged = true
        let mutable localFactPasses = 0

        while localFactsChanged && localFactPasses <= passLimit do
            checkWork ()
            localFactPasses <- localFactPasses + 1
            localFactsChanged <- false

            for local, value in wholeStores do
                checkWork ()

                match facts root value |> Option.bind (joinInto localFacts local) with
                | Some table ->
                    localFacts <- table
                    localFactsChanged <- true
                | None -> ()

            for local, value in inPlaceFlows do
                checkWork ()

                match
                    facts root value
                    |> Option.bind (List.map snd >> retainedAs local value >> joinInto retainedFacts local)
                with
                | Some table ->
                    retainedFacts <- table
                    localFactsChanged <- true
                | None -> ()

                if hiddenFlow local value then
                    match
                        facts root value
                        |> Option.bind (List.map snd >> retainedAs local value >> joinInto retainedHiddenFacts local)
                    with
                    | Some table ->
                        retainedHiddenFacts <- table
                        localFactsChanged <- true
                    | None -> ()

        if localFactsChanged then
            inferenceDiverged <- true

        let mutable factPoisonChanged = true

        while factPoisonChanged do
            checkWork ()

            let unresolved =
                wholeStores @ inPlaceFlows
                |> List.choose (fun (local, value) ->
                    if mayCarryRelation Set.empty value.Type && (facts root value).IsNone then
                        Some local
                    else
                        None)
                |> Set.ofList
                |> Set.union unresolvedFactLocals

            factPoisonChanged <- unresolved <> unresolvedFactLocals
            unresolvedFactLocals <- unresolved

        let returned =
            function'.Blocks
            |> List.choose (fun block ->
                match block.Terminator, exit with
                | Some(MirReturn value), ResultExit
                | Some(MirFail value), FailureExit -> Some(block, value)
                | _ -> None)

        // BP-R175: a template whose every return is a Replace result of its type-parameter
        // result type states that result's backing by the token (replacedBacking); any other
        // type-parameter result stays undescribed for each application (P3c).
        let typeParameterReplaceResult =
            typeParameter function'.ResultType
            && everyReturnReaches (replacedBacking >> Option.isSome) function'

        let carriesNoFacts =
            not (
                mayCarryRelation Set.empty exitType
                || exit = ResultExit && typeParameterReplaceResult
            )

        if inferenceDiverged || returned.IsEmpty then
            Ok ExitInference.Undescribed
        elif carriesNoFacts && typeParameter exitType then
            Ok ExitInference.Deferred
        elif carriesNoFacts then
            Ok ExitInference.Undescribed
        else
            let result = { Root = ResultRoot; Path = [] }

            // The boundary exports the value at this return, including callback
            // replacements on its completed edge. Unknown origins still use the
            // historical upper bound; no recovered origins never proves independence.
            let atReturn (block: MirBlock) value =
                selfOmitted.Value <- false

                let current =
                    recovery
                    |> Option.bind (fun recovery ->
                        let graph = BorrowRecovery.graphFor recovery.Boundary recovery.Graphs function'
                        let at = graph.PointIds[block.Id, block.Instructions.Length]
                        factsAt (Some at) result value)

                // A reading that omitted a self re-read (BP-R231) is the upper bound of what the
                // stores wrote; the precise historical reading, where one exists, is the return's
                // (a stated contract is never compared with a source it does not reach).
                if selfOmitted.Value then
                    facts result value |> Option.orElse current
                else
                    current |> Option.orElseWith (fun () -> facts result value)

            let resolved = returned |> List.map (fun (block, value) -> atReturn block value)

            // An exit whose reading depends on an interface slot applying an associated relation no
            // exact conformance selects (a default body returning `self.Get()` through `Self.R`) is
            // each application's to describe (FORWARDED-LENDING-DEFAULT-ICE-001), never undescribed.
            let undescribedOrDeferred () =
                if
                    recovery
                    |> Option.exists (fun (recovery: BorrowModel.BorrowRecoveryFacts) ->
                        BorrowCalls.callsUnselectedAssociatedRelation recovery.Boundary function')
                then
                    ExitInference.Deferred
                else
                    ExitInference.Undescribed

            // A result every return reads only as a Look or Change borrow of an input place (a
            // view into `change self`): an open-typed value it reaches lives in that input's
            // storage, which the caller holds, and the input's own relations (retention) state
            // what backs it. Such a result owns no open-typed value (Once.GetOrInit's View[T]).
            //
            // Every open-typed part of the exit lies under a borrowed target: an open part beside
            // them is the result's own value (Entry[V]'s Value from an invoked callable beside a
            // borrowed Label, soundness #12), which no input's storage holds (BP-R236).
            let rec openPartOutside (borrowed: string list list) typeId (path: string list) =
                checkWork ()

                let prefix (shorter: string list) (longer: string list) =
                    shorter.Length <= longer.Length && List.take shorter.Length longer = shorter

                if
                    borrowed |> List.exists (fun target -> prefix target path)
                    || not (holdsOpen typeId)
                then
                    false
                elif not (borrowed |> List.exists (prefix path)) then
                    true
                else
                    let parts =
                        match Map.tryFind typeId typeDefinitions with
                        | Some definition ->
                            (definition.Fields |> List.map (fun field -> field.Type, path @ [ field.Name ]))
                            @ (definition.Cases
                               |> List.collect (fun case ->
                                   match case.Fields with
                                   | [ field ] -> [ field.Type, path @ [ case.Name ] ]
                                   | fields ->
                                       fields |> List.map (fun field -> field.Type, path @ [ case.Name; field.Name ])))
                        | None -> []

                    // A part the type definitions do not decompose stays outside (fail-closed).
                    parts.IsEmpty
                    || parts
                       |> List.exists (fun (part, partPath) -> openPartOutside borrowed part partPath)

            let borrowsOnlyInputPlaces =
                resolved
                |> List.forall (
                    Option.exists (fun facts ->
                        not (List.isEmpty facts)
                        && not (
                            openPartOutside
                                (facts |> List.map (fun ((target: BoundaryPlace), _) -> target.Path))
                                exitType
                                []
                        )
                        && facts
                           |> List.forall (fun (_, (source: BoundaryPlace, origin)) ->
                               source.Root <> ResultRoot
                               && match origin with
                                  | AccessOrigin(Look | Change) -> true
                                  | AccessOrigin Take
                                  | BackingOrigin
                                  | TransferOrigin
                                  | PriorPayloadOrigin -> false))
                )

            // BP-R236 part 2 is decided once every return's facts are read: an open-typed value
            // that reached them from an unnamed origin leaves the exit undescribed (P3c), unless
            // the result only borrows input places.
            if openSourceTemplate && unnamedOpenOrigin.Value && not borrowsOnlyInputPlaces then
                Ok ExitInference.Deferred
            elif
                resolved |> List.forall Option.isNone
                || (not allowPartial && resolved |> List.exists Option.isNone)
            then
                Ok(undescribedOrDeferred ())
            else
                // BP-R236g (a), BP-R257e: a result that only borrows input places while an
                // unnamed open value was read describes what every application reads through
                // those borrows. An application's view of an input reads the sources stored
                // into that input (its retention, inferRetentions) with the view's own access
                // (InferredBorrowOrigin.derive), so the template's borrow of an input names
                // that input's retention sources with the same access: its contract then
                // covers each application's inference (as BP-R187 does for a Replace result).
                // Every retention whose target lies in an input counts for that input, whatever
                // its path, so the sources of all of them are united.
                let resolved =
                    if openSourceTemplate && unnamedOpenOrigin.Value then
                        let retained =
                            inferRetentions builtins typeDefinitions (mayCarryRelation Set.empty) resolveCall function'
                            |> List.choose (function
                                | BackedBy(target, sources) -> Some(target.Root, sources)
                                | _ -> None)
                            |> List.groupBy fst
                            |> List.map (fun (root, retained) -> root, retained |> List.collect snd |> List.distinct)
                            |> Map.ofList

                        resolved
                        |> List.map (
                            Option.map (fun facts ->
                                facts
                                @ (facts
                                   |> List.collect (fun (target, (source: BoundaryPlace, origin)) ->
                                       Map.tryFind source.Root retained
                                       |> Option.defaultValue []
                                       |> List.map (fun retainedSource -> target, (retainedSource, origin))))
                                |> List.distinct)
                        )
                    else
                        resolved

                // A result path as a caller can name it: it stops at an owner, however the
                // body built the value (through a local, a field store or a constructor), as
                // HIR's normalizePlace cut every target (publicPath).
                let inferredFacts =
                    resolved
                    |> List.choose id
                    |> List.collect id
                    |> List.map (fun (target, origin) ->
                        (if target.Root = ResultRoot then
                             { target with
                                 Path = publicPath exitType target.Path }
                         else
                             target),
                        origin)
                    |> allocatorBacking builtins function'
                    // A view-free owner at an exit path borrows nothing (BP-R202, as
                    // accessAsBacking reads its recovery): an access reached through a
                    // Change or Look source (an element owner moved out of a Change
                    // container, `NextOf[T]` at `Box[i32]`) is that owner's backing, never
                    // a borrow of the source, which no application contract can state for
                    // a path whose substituted type holds no borrow (BP-R236i). At a
                    // template the path's type is open, not a view-free owner, so the
                    // access form stands for its applications to read.
                    |> List.map (fun ((target, (source, origin)) as fact) ->
                        match origin with
                        | AccessOrigin(Look | Change) when
                            target.Root = ResultRoot
                            && (boundaryType exitType target.Path |> Option.exists viewFreeOwner)
                            ->
                            target, (source, BackingOrigin)
                        | _ -> fact)
                    |> List.distinct

                // A type holds an address when it is a view, a pointer or an owner, or any
                // of its fields or cases holds one (a tuple of split halves, a view struct).
                let rec addressBacked visiting typeId =
                    checkWork ()

                    typeId = builtins.StringView
                    || (not (Set.contains typeId visiting)
                        && match Map.tryFind typeId typeDefinitions with
                           | Some definition ->
                               let visiting = Set.add typeId visiting

                               match definition.Kind with
                               | MirView _
                               | MirMutView _
                               | MirSpan _
                               | MirMutableSpan _ -> true
                               | MirRawPointer((ReadPointer | MutablePointer | NullableReadPointer | NullableMutablePointer),
                                               _)
                               | MirOpaque _ -> true
                               | MirBox payload
                               | MirList payload
                               | MirShared payload
                               | MirWeak payload
                               | MirAtomic payload
                               | MirSmallList(payload, _, _)
                               | MirSmallListIterator payload
                               | MirOwnedArray payload -> addressBacked visiting payload
                               | MirCallable _ -> true
                               | MirStruct
                               | MirViewStruct
                               | MirTuple _
                               | MirUnion
                               | MirFailureSet _ ->
                                   definition.Fields @ (definition.Cases |> List.collect _.Fields)
                                   |> List.exists (_.Type >> addressBacked visiting)
                               | _ -> false
                           | None ->
                               Map.tryFind typeId fixedArrays
                               |> Option.exists (fun array ->
                                   match Map.tryFind array.ElementTypeId typeDefinitions with
                                   | Some { Kind = MirMutView _ } -> true
                                   | _ -> addressBacked (Set.add typeId visiting) array.ElementTypeId))

                let targetIsAddressBacked target =
                    target.Root = ResultRoot
                    && (boundaryType exitType target.Path |> Option.exists (addressBacked Set.empty))

                // B0-above (BP-R167): whether an exclusive borrow of an input place is
                // authorised by this signature (the same validation every exclusive atom meets).
                let exclusiveCapable (place: BoundaryPlace) =
                    match RelationDescriptor.create [ ExclusiveBorrow(result, [ place ]) ] with
                    | Ok descriptor ->
                        RelationDescriptor.validateSignature
                            function'.HasReceiver
                            (function'.Parameters |> List.map _.Mode)
                            writeTokens
                            descriptor
                        |> List.forall (function
                            | BoundaryAuthorityMismatch _ -> false
                            | _ -> true)
                    | Error _ -> false

                let inferred =
                    InferredBorrowOrigin.inferredRelations
                        exclusiveCapable
                        targetIsAddressBacked
                        (fun target -> boundaryType exitType target.Path |> Option.exists (mayCarryRelation Set.empty))
                        result
                        inferredFacts

                // A path read as a borrow with authority its source does not hold (a write
                // token reached through a Look holder's field, composed through a call that
                // lends exclusive authority) describes a body that needs a write it cannot
                // have, which its own source rule rejects (SEM202). Such a reading is no
                // contract: it stays unavailable, which the export check rejects after the
                // body's own rules, never a signature-invalid fact for the verifier
                // (MIR027, review P3-2).
                let authorized relations =
                    match RelationDescriptor.create relations with
                    | Ok descriptor ->
                        RelationDescriptor.validateSignature
                            function'.HasReceiver
                            (function'.Parameters |> List.map _.Mode)
                            writeTokens
                            descriptor
                        |> List.forall (function
                            | BoundaryAuthorityMismatch _ -> false
                            | _ -> true)
                    | Error _ -> true

                // BP-R236e: a callable-only exit holding an open type publishes no fact of an
                // open-typed value (MapIterator's Self moved into result.Source, a closure's
                // captured `take item: T`): such an exit is left to its applications. A fact whose
                // source is a parameter of no open type (Spawn's `work` callable) is described.
                let openFact =
                    inferredFacts
                    |> List.exists (fun (target, (source, _)) ->
                        (BoundarySignature.item function'.HasReceiver source function'.Parameters
                         |> Option.exists (fun parameter ->
                             typeParameter parameter.Type
                             || (boundaryType parameter.Type source.Path |> Option.exists typeParameter)))
                        || (target.Root = ResultRoot
                            && boundaryType exitType target.Path |> Option.exists typeParameter))

                if callableOnlyOpenExit && openFact then
                    Ok ExitInference.Deferred
                elif inferredFacts.IsEmpty && callableOnly exitType then
                    Ok(ExitInference.Described [])
                else
                    inferred
                    |> Result.map (
                        Option.filter authorized
                        >> Option.map ExitInference.Described
                        >> Option.defaultWith undescribedOrDeferred
                    )

    let inferWithWork
        (checkWork: unit -> unit)
        (builtins: BuiltinTypes)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        resolveCall
        allowPartial
        (function': MirFunction)
        =
        checkWork ()

        let blocks =
            function'.Blocks |> mapWithWork checkWork (fun block -> block.Id, block)

        let catalog =
            MirRelationCatalog.catalogWithWork checkWork builtins typeDefinitions fixedArrays

        inferFrom
            checkWork
            catalog
            builtins
            typeDefinitions
            fixedArrays
            resolveCall
            (fun _ -> None)
            None
            allowPartial
            ResultExit
            function'
            blocks
        |> Result.toOption
        |> Option.bind ExitInference.facts

    // One function against a catalog it did not build: the catalog's facts were charged once
    // to the catalog; the body's recursive point readers charge the caller's budget.
    let internal inferWithCatalogAndOwnerBacking
        (checkWork: unit -> unit)
        (catalog: RelationInferenceCatalog)
        builtins
        typeDefinitions
        fixedArrays
        resolveCall
        resolveOwnerBacking
        recovery
        allowPartial
        (function': MirFunction)
        =
        let blocks =
            function'.Blocks |> mapWithWork checkWork (fun block -> block.Id, block)

        inferFrom
            checkWork
            catalog
            builtins
            typeDefinitions
            fixedArrays
            resolveCall
            resolveOwnerBacking
            recovery
            allowPartial
            ResultExit
            function'
            blocks

    /// Decision FR1: the facts of one body's failure payload, read at its fail exits as a
    /// result-shaped value of its failure type, unfiltered: what a stated failure contract
    /// is checked against (BorrowExports) and what inference publishes from.
    let internal inferFailureFactsWithCatalogAndOwnerBacking
        (checkWork: unit -> unit)
        (catalog: RelationInferenceCatalog)
        builtins
        typeDefinitions
        fixedArrays
        resolveCall
        resolveOwnerBacking
        recovery
        (function': MirFunction)
        =
        let blocks =
            function'.Blocks |> mapWithWork checkWork (fun block -> block.Id, block)

        inferFrom
            checkWork
            catalog
            builtins
            typeDefinitions
            fixedArrays
            resolveCall
            resolveOwnerBacking
            recovery
            false
            FailureExit
            function'
            blocks

    /// Decision FR1: the failure facts of one body, read at its fail exits as a
    /// result-shaped value of its failure type and wrapped as FailureRelation. An owned
    /// payload states no fact (the default), so an empty list. None when the failure type
    /// cannot carry a relation's fact either; also None when inference cannot describe the
    /// payload: then the body states no failure fact and the export check rejects any
    /// borrowed failure value it returns (fail closed).
    let internal inferFailureWithCatalogAndOwnerBacking
        (checkWork: unit -> unit)
        (catalog: RelationInferenceCatalog)
        builtins
        typeDefinitions
        fixedArrays
        resolveCall
        resolveOwnerBacking
        recovery
        (function': MirFunction)
        =
        match function'.FailureType with
        | Some failureType ->
            match
                inferFailureFactsWithCatalogAndOwnerBacking
                    checkWork
                    catalog
                    builtins
                    typeDefinitions
                    fixedArrays
                    resolveCall
                    resolveOwnerBacking
                    recovery
                    function'
            with
            | Ok(ExitInference.Described facts) ->
                // Only the borrow facts: a payload path that holds a view (a borrow, an exclusive
                // borrow, or the transfer of a view). A payload that holds no view keeps today's
                // reading (its allocation backing is checked at the exit, G10B), and any other
                // fact is dropped, so the export check rejects a payload whose dependencies it
                // would have described (fail closed).
                let holdsView (target: BoundaryPlace) =
                    MirRelationCatalog.boundaryTypeAt checkWork typeDefinitions failureType target.Path
                    |> Option.exists catalog.ViewTypes.Contains

                facts
                |> List.filter (function
                    | SharedBorrow({ Root = ResultRoot } as target, _)
                    | ExclusiveBorrow({ Root = ResultRoot } as target, _)
                    | BackedBy({ Root = ResultRoot } as target, _) -> holdsView target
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
                    | FailureRelation _ -> false)
                |> List.map FailureRelation
            | Ok ExitInference.Deferred
            | Ok ExitInference.Undescribed
            | Error _ -> []
        | None -> []

    let infer builtins typeDefinitions fixedArrays resolveCall allowPartial function' =
        inferWithWork ignore builtins typeDefinitions fixedArrays resolveCall allowPartial function'
