// What this file is:
// MirTakeRetention re-derives each function's Take retention summaries from its MIR body (BORROW-CLOSEOUT-002
// C6 B2, decision CLOSEOUT-C6-RETENTION1) to check the binder's published summaries cover them.
// What it does:
// For each published (Take position, summary) of a function, it taints the position's local, follows the owner
// through local moves, aggregates, call results and stores to a fixpoint, and reports a summary that does not
// cover the derived may-flow (a derived hand-back the summary lacks, or a derived retaining position outside it).
// Why and how:
// The binder (Binding/TakeRetention.fs) is the one producer; MIR is the single re-deriving verifier and checks
// coverage, never equality (CO-R64): a more conservative binder summary is fine. Each function is checked
// against its callees' published summaries (the inductive argument over the call graph), so no fixpoint over
// functions is needed. MirCallContracts reports a failure as MIR057.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

module internal MirTakeRetention =
    type Inputs =
        { Copy: TypeId -> bool
          WriteAuthority: TypeId -> bool
          // A callee's published summary at a Take position (its own, its template's or its import's).
          Summary: FunctionId -> int -> TakeRetention option
          // Whether a callee's failure payload can hold storage: its invoke value may carry a taken
          // owner back through the payload even when its summary does not hand it back in the result
          // (the binder producer's FailureHolds).
          FailureHolds: FunctionId -> bool }

    type private Flow =
        { Inputs: Inputs
          Positions: Map<LocalId, int>
          Writable: Set<int>
          Tainted: HashSet<LocalId>
          // The blocks whose invoke terminator's value (MirInvokeSuccess/MirInvokeFailure) may hold the owner.
          Results: HashSet<BlockId>
          mutable HandsBack: bool
          mutable Retained: Set<int>
          mutable Top: bool }

    // The place a `change` argument names, if the value is one.
    let private changed (value: MirValue) =
        match value.Kind with
        | MirPass(_, Change, _, _, place) -> Some place
        | _ -> None

    // Whether a value may hold the owner: a tainted local, a projection, aggregate or carrier of one, or a call
    // result that hands a tainted argument back.
    let rec private mentions (flow: Flow) (value: MirValue) =
        not (flow.Inputs.Copy value.Type) && mentionsKind flow value

    and private mentionsKind flow value =
        match value.Kind with
        | MirLoadLocal local -> flow.Tainted.Contains local
        // A `take` argument moves the owner; a lent (Look) or `change` argument does not (a tainted `change`
        // place is the top rule of callRetention), as the binder's Lent and Changed steps read it.
        | MirPass(_, Take, _, _, nested)
        | MirTransfer(_, _, nested)
        | MirOpaquePack(_, nested)
        | MirErasedPack(_, _, nested)
        | MirField(nested, _)
        | MirCasePayload(nested, _, _, _)
        | MirAwait nested
        | MirUnary(_, nested) -> mentions flow nested
        | MirPass(_, Look, _, _, _)
        | MirPass(_, Change, _, _, _) -> false
        | MirProduct(_, fields)
        | MirClosedThunk(_, fields, _, _, _) -> fields |> List.exists (snd >> mentions flow)
        | MirFixedArrayValue values
        | MirSumCase(_, _, values)
        | MirStructuredCallbackScope(_, values) -> List.exists (mentions flow) values
        | MirFixedArrayRepeat(nested, _) -> mentions flow nested
        | MirCall(target, values) -> handsBack flow (Some target) values
        | MirInterfaceCall(_, _, _, values, _) -> handsBack flow None values
        | MirCallableCall(callable, values) -> handsBack flow None (callable :: values)
        | MirInvokeSuccess block
        | MirInvokeFailure block -> flow.Results.Contains block
        // A view replace's value is the place's old value, never the stored one: only its address
        // operand can carry the owner to the result (the binder's Operands step reads the same).
        | MirBinary(left, MirViewReplace, _) -> mentions flow left
        | MirBinary(left, _, right) -> mentions flow left || mentions flow right
        | MirAtomicOperation(_, _, values)
        | MirIntegerNamed(_, values)
        | MirFloatOperation(_, values) -> List.exists (mentions flow) values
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
        | MirCaseTest _
        | MirScratchAllocator _ -> false

    // A call hands the owner back when a tainted argument sits at a position whose summary hands back, or
    // may come back in the callee's failure payload (FailureHolds), or, with no summary, always: the
    // call's value is not Copy, checked by the caller.
    and private handsBack flow target values =
        values
        |> List.indexed
        |> List.exists (fun (position, argument) ->
            mentions flow argument
            && (target
                |> Option.bind (fun target ->
                    flow.Inputs.Summary target position
                    |> Option.map (fun summary -> summary.HandsBack || flow.Inputs.FailureHolds target))
                |> Option.defaultValue true))

    let private top (flow: Flow) = flow.Top <- true

    let private retainLocal (flow: Flow) crosses local =
        match Map.tryFind local flow.Positions with
        | Some position -> flow.Retained <- Set.add position flow.Retained
        | None when not crosses -> flow.Tainted.Add local |> ignore
        | None -> top flow

    // The place a value is stored into: a parameter adds its position, a local without write authority on the
    // way becomes a holder, anything else is top.
    let rec private placeRoot (flow: Flow) crossesView (place: MirValue) =
        let crosses = crossesView || flow.Inputs.WriteAuthority place.Type

        match place.Kind with
        | MirLoadLocal local -> retainLocal flow crosses local
        | MirPass(_, _, _, _, nested)
        | MirTransfer(_, _, nested)
        | MirField(nested, _) -> placeRoot flow crosses nested
        | _ -> top flow

    // Whether a place's root local is tainted (a `change` of a holder).
    let rec private placeTainted (flow: Flow) (place: MirValue) =
        match place.Kind with
        | MirLoadLocal local -> flow.Tainted.Contains local
        | MirPass(_, _, _, _, nested)
        | MirTransfer(_, _, nested)
        | MirField(nested, _) -> placeTainted flow nested
        | _ -> false

    let private writeCapable (flow: Flow) (argument: MirValue) =
        match changed argument with
        | Some place -> not (flow.Inputs.Copy place.Type)
        | None -> flow.Inputs.WriteAuthority argument.Type

    // A call's retention: each tainted argument is kept where the callee's summary says (or in every
    // write-capable argument, without one); a tainted non-Copy `change` argument may be emptied anywhere (top).
    let private callRetention (flow: Flow) target (values: MirValue list) =
        let indexed = List.indexed values

        for position, argument in indexed do
            match changed argument with
            | Some place when placeTainted flow place && not (flow.Inputs.Copy place.Type) -> top flow
            | _ when mentions flow argument ->
                let receivers =
                    match target |> Option.bind (fun target -> flow.Inputs.Summary target position) with
                    | Some retention -> retention.RetainedIn
                    | None -> indexed |> List.filter (snd >> writeCapable flow) |> List.map fst

                for receiver in receivers do
                    match List.tryItem receiver values with
                    | Some place -> placeRoot flow false place
                    | None -> top flow
            | _ -> ()

    // A primitive operation with a tainted operand may store it through a `change` operand (an insertion) or
    // through another operand that carries write authority (a view or span store; the tainted value is not its
    // own destination).
    let private operation (flow: Flow) (operands: MirValue list) =
        if List.exists (mentions flow) operands then
            for operand in operands do
                match changed operand with
                | Some place -> placeRoot flow false place
                | None when flow.Inputs.WriteAuthority operand.Type && not (mentions flow operand) ->
                    placeRoot flow true operand
                | None -> ()

    // The effects of one value node and its operands.
    let rec private visitValue (flow: Flow) (value: MirValue) =
        match value.Kind with
        | MirCall(target, values) ->
            List.iter (visitValue flow) values
            callRetention flow (Some target) values
        | MirInterfaceCall(_, _, _, values, _) ->
            List.iter (visitValue flow) values
            callRetention flow None values
        | MirCallableCall(callable, values) ->
            List.iter (visitValue flow) (callable :: values)
            callRetention flow None (callable :: values)
        | MirStructuredCallbackScope(_, values) ->
            List.iter (visitValue flow) values

            if List.exists (mentions flow) values then
                top flow
        | MirAtomicOperation(_, _, values) ->
            List.iter (visitValue flow) values

            if List.exists (mentions flow) values then
                top flow
        | MirBinary(left, _, right) ->
            visitValue flow left
            visitValue flow right
            operation flow [ left; right ]
        | MirTransfer(_, _, nested)
        | MirPass(_, _, _, _, nested)
        | MirOpaquePack(_, nested)
        | MirErasedPack(_, _, nested)
        | MirField(nested, _)
        | MirCasePayload(nested, _, _, _)
        | MirCaseTest(nested, _)
        | MirAwait nested
        | MirUnary(_, nested)
        | MirFixedArrayRepeat(nested, _) -> visitValue flow nested
        | MirProduct(_, fields)
        | MirClosedThunk(_, fields, _, _, _) -> fields |> List.iter (snd >> visitValue flow)
        | MirFixedArrayValue values
        | MirSumCase(_, _, values)
        | MirIntegerNamed(_, values)
        | MirFloatOperation(_, values) -> List.iter (visitValue flow) values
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
        | MirInvokeSuccess _
        | MirInvokeFailure _
        | MirScratchAllocator _ -> ()

    // A whole value given to a local: a write-capable parameter keeps it in the caller's place.
    let private storeLocal (flow: Flow) local value =
        visitValue flow value

        if mentions flow value then
            match Map.tryFind local flow.Positions with
            | Some position when flow.Writable.Contains position -> flow.Retained <- Set.add position flow.Retained
            | _ -> flow.Tainted.Add local |> ignore

    let private visitInstruction (flow: Flow) instruction =
        match instruction with
        | MirInitializeLocal(local, value)
        | MirStoreLocal(local, value)
        | MirSnapshotLocal(local, value) -> storeLocal flow local value
        | MirStoreField(local, _, value) ->
            visitValue flow value

            if mentions flow value then
                retainLocal flow false local
        | MirEvaluate value
        | MirReserveArgument(_, value) -> visitValue flow value
        | MirRegisterCleanup(_, MirDeferredThunk(_, captures)) ->
            if captures |> List.exists (fun (local, _, _, _) -> flow.Tainted.Contains local) then
                top flow
        | MirRegisterCleanup _
        | MirDeclareLocal _
        | MirRunCleanups _
        | MirRetireLocal _
        | MirStorageDead _
        | MirReleaseArgument _
        | MirStorageReclaim _
        | MirCancellationSnapshot _
        | MirSuspendPoint _ -> ()

    // An invoke terminator: its call's retention, and whether its value may hold the owner.
    let private invoke (flow: Flow) (block: BlockId) target values =
        List.iter (visitValue flow) values
        callRetention flow target values

        if handsBack flow target values then
            flow.Results.Add block |> ignore

    let private visitTerminator (flow: Flow) (block: BlockId) terminator =
        match terminator with
        | MirReturn value ->
            visitValue flow value

            if mentions flow value then
                flow.HandsBack <- true
        // A failure payload is no hand-back (the binder producer's rule): the payload value is
        // visited for the stores and calls inside it, nothing more.
        | MirFail value -> visitValue flow value
        | MirInvoke(target, values, _, _)
        | MirInvokeNoPanic(target, values, _)
        | MirInvokePanic(target, values, _, _)
        | MirInvokeFailurePanic(target, values, _, _, _) -> invoke flow block (Some target) values
        | MirCallableInvoke(callable, values, _, _, _) -> invoke flow block None (callable :: values)
        | MirInterfaceInvokeNoPanic(_, _, _, values, _, _)
        | MirInterfaceInvoke(_, _, _, values, _, _, _)
        | MirInterfaceInvokePanic(_, _, _, values, _, _, _)
        | MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _) -> invoke flow block None values
        | MirBoxCreate(_, _, values, _, _, _)
        | MirSystemBoxAllocate(_, _, values, _, _, _) ->
            List.iter (visitValue flow) values

            if List.exists (mentions flow) values then
                flow.Results.Add block |> ignore
        | MirTryResult(value, _, _, _, _) ->
            visitValue flow value

            if mentions flow value then
                flow.Results.Add block |> ignore
        | MirSmallListAdd(receiver, added, _, _)
        | MirSmallListSet(receiver, _, added, _, _) ->
            visitValue flow receiver
            visitValue flow added

            if mentions flow added then
                placeRoot flow false receiver
        | MirListReserve(receiver, count, _, _)
        | MirSystemListReserve(receiver, count, _, _) ->
            visitValue flow receiver
            visitValue flow count
        | MirCheckedBinary(left, _, right, _, _, _)
        | MirCheckedBinaryFailure(left, _, right, _, _, _, _, _, _, _, _) ->
            visitValue flow left
            visitValue flow right
            operation flow [ left; right ]
        | MirCheckedRefCount(_, value, _, _, _)
        | MirBranch(value, _, _) -> visitValue flow value
        | MirPanic
        | MirTrap
        | MirGoto _
        | MirUnreachable -> ()

    // The summary MIR derives for one Take position of one function.
    let derive (inputs: Inputs) (function': MirFunction) position =
        let flow =
            { Inputs = inputs
              Positions =
                function'.Parameters
                |> List.mapi (fun index parameter -> parameter.LocalId, index)
                |> Map.ofList
              Writable =
                function'.Parameters
                |> List.indexed
                |> List.filter (fun (_, parameter) ->
                    (parameter.Mode = Change && not (inputs.Copy parameter.Type))
                    || inputs.WriteAuthority parameter.Type)
                |> List.map fst
                |> Set.ofList
              Tainted = HashSet [ function'.Parameters[position].LocalId ]
              Results = HashSet()
              HandsBack = false
              Retained = Set.empty
              Top = false }

        let mutable count = -1

        while count <> flow.Tainted.Count + flow.Results.Count && not flow.Top do
            count <- flow.Tainted.Count + flow.Results.Count

            for block in function'.Blocks do
                block.Instructions |> List.iter (visitInstruction flow)
                block.Terminator |> Option.iter (visitTerminator flow block.Id)

        if flow.Top then
            { HandsBack = not (inputs.Copy function'.ResultType)
              RetainedIn = Set.toList flow.Writable }
        else
            { HandsBack = flow.HandsBack
              RetainedIn = Set.toList flow.Retained }

    // Whether a published summary covers the derived one: every derived hand-back and retaining position is in it.
    let covers (published: TakeRetention) (derived: TakeRetention) =
        (published.HandsBack || not derived.HandsBack)
        && Set.isSubset (Set.ofList derived.RetainedIn) (Set.ofList published.RetainedIn)

    /// The first Take retention row of a function its MIR body does not support, with the derived summary: a
    /// position that is not a non-Copy Take parameter (derived None), a published summary that does not cover
    /// the body's derived may-flow, or a missing row (published None). Every non-Copy Take position of a
    /// non-primitive function must publish a row - the producer's and the importer's expected set - so a
    /// dropped capsule row is refused here instead of silently degrading its callers to the fallback
    /// (rev-c6-3 R1-4).
    let invalid (inputs: Inputs) (function': MirFunction) =
        let uncovered =
            function'.TakeRetentions
            |> List.tryPick (fun (position, published) ->
                match List.tryItem position function'.Parameters with
                | Some parameter when parameter.Mode = Take && not (inputs.Copy parameter.Type) ->
                    let derived = derive inputs function' position

                    if covers published derived then
                        None
                    else
                        Some(function'.FunctionId, position, Some published, Some derived)
                | _ -> Some(function'.FunctionId, position, Some published, None))

        let missing =
            if function'.CompilerPrimitive.IsSome || function'.ConcurrencyPrimitive.IsSome then
                None
            else
                function'.Parameters
                |> List.indexed
                |> List.tryPick (fun (position, parameter) ->
                    if
                        parameter.Mode = Take
                        && not (inputs.Copy parameter.Type)
                        && not (
                            function'.TakeRetentions
                            |> List.exists (fun (published, _) -> published = position)
                        )
                    then
                        Some(function'.FunctionId, position, None, Some(derive inputs function' position))
                    else
                        None)

        uncovered |> Option.orElse missing

    /// The report of a coverage failure. A capsule template (or an application of one) shipped its summary in a
    /// dependency's `.bki`: an invalid imported fact (BKI253, CO-R119). A local function's summary is the
    /// binder's own (MIR057).
    let report
        (importedTemplates: Set<FunctionId>)
        (templateOf: FunctionId -> FunctionId option)
        (templateKey: FunctionId -> string option)
        (origin: FunctionId -> int option)
        (moduleName: string)
        (functionId, position: int, published: TakeRetention option, derived: TakeRetention option)
        =
        let show (summary: TakeRetention) =
            $"handsBack={summary.HandsBack} retainedIn={summary.RetainedIn}"

        let summaries =
            $"position {position}, published {published |> Option.map show}, derived {derived |> Option.map show}"

        let capsule =
            if importedTemplates.Contains functionId then
                Some functionId
            else
                templateOf functionId |> Option.filter importedTemplates.Contains

        match capsule with
        | Some template ->
            let key =
                templateKey template
                |> Option.defaultValue $"function#{FunctionId.value template}"

            $"BKI253 published take retention of capsule template {key} does not cover its body: {summaries}"
        | None ->
            let offset = origin functionId |> Option.map string |> Option.defaultValue "?"

            $"MIR057 invalid take retention in {moduleName}, function#{FunctionId.value functionId}, source offset {offset}: {summaries}"
