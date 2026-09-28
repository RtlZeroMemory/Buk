// What this file is:
// BorrowTokenReach is the MIR adapter and checker of the OD2b shared downgrade (TokenReach).
// What it does:
// Views a MIR function's parameters, locals, stores and values as TokenReach's holders,
// stores and steps, and finds the first use that needs write authority from a token
// whose reach is shared: a Look pass or capture, an exclusive split, GetMutChecked,
// GetDisjointMut, subslice or mutable iteration, and a field store through a MutView.
// Why and how:
// MIR is the only producer of the user's SEM202 for a downgrade (BORROW-OWNERS-003,
// D-1). It runs on every checked function, generic instances included, whose
// substituted types make a `T` a token; the holder rule reads the source's `let` and
// `use` locals and pattern bindings (BoundaryLoanProgram.DeclaredLocals and
// PatternLocals), so a lowering temporary is never an immutable holder. A lowering
// temporary carries the reach of what it stores; only a pattern binding moves.
namespace Buk.Mir

open Buk.Base
open Buk.Semantics

module internal BorrowTokenReach =
    open MirFacts

    let private sharedView (typeDefinitions: Map<TypeId, MirTypeDefinition>) typeId =
        Map.tryFind typeId typeDefinitions
        |> Option.exists (fun definition ->
            match definition.Kind with
            | MirView _
            | MirSpan _ -> true
            | _ -> false)

    let private mutView (typeDefinitions: Map<TypeId, MirTypeDefinition>) typeId =
        Map.tryFind typeId typeDefinitions
        |> Option.exists (fun definition ->
            match definition.Kind with
            | MirMutView _ -> true
            | _ -> false)

    // A binary operation reads through its left operand: an element or a derived token.
    // A by-value element of a MutableSpan is a shared read too; a write needs
    // GetMutChecked, whose MutView keeps the span's reach.
    let private binaryStep typeDefinitions (left: MirValue) operation =
        match operation with
        | _ when sharedView typeDefinitions left.Type -> ReachStep.SharedViewRead
        | MirMutableSpanGetChecked -> ReachStep.SharedViewRead
        | _ -> ReachStep.Through left

    // The value an invoke's success edge carries: a checked operation's result reads
    // through its operand; a call's result is fresh.
    let private successStep typeDefinitions (blocks: Map<BlockId, MirBlock>) predecessor =
        match Map.tryFind predecessor blocks |> Option.bind _.Terminator with
        | Some(MirCheckedBinary(left, operation, _, _, _, _))
        | Some(MirCheckedBinaryFailure(left, operation, _, _, _, _, _, _, _, _, _)) ->
            binaryStep typeDefinitions left operation
        | Some(MirTryResult(value, _, _, _, _))
        | Some(MirCheckedRefCount(_, value, _, _, _)) -> ReachStep.Through value
        | Some(MirInvoke _)
        | Some(MirInvokeNoPanic _)
        | Some(MirInvokePanic _)
        | Some(MirInvokeFailurePanic _)
        | Some(MirCallableInvoke _)
        | Some(MirInterfaceInvokeNoPanic _)
        | Some(MirInterfaceInvoke _)
        | Some(MirInterfaceInvokePanic _)
        | Some(MirInterfaceInvokeFailurePanic _)
        | Some(MirBoxCreate _)
        | Some(MirSystemBoxAllocate _)
        | Some(MirListReserve _)
        | Some(MirSystemListReserve _)
        | Some(MirSmallListAdd _)
        | Some(MirSmallListSet _) -> ReachStep.Fresh
        // No invoke produced it: malformed MIR, which other verifiers reject. It lends
        // nothing directly held.
        | Some(MirReturn _)
        | Some(MirFail _)
        | Some MirPanic
        | Some MirTrap
        | Some(MirGoto _)
        | Some(MirBranch _)
        | Some MirUnreachable
        | None -> ReachStep.SharedViewRead

    // An element of a fixed array is read through an element view of its own array;
    // that view is not shared access: the element keeps the array's reach.
    let private elementView blocks (value: MirValue) =
        let elementOperation (value: MirValue) =
            match value.Kind with
            | MirBinary(_, (MirFixedArrayIndex | MirFixedArrayGetChecked | MirFixedArrayGetMutChecked), _) -> true
            | _ -> false

        elementOperation value
        || (checkedPredecessorValue blocks value |> Option.exists elementOperation)

    let private step typeDefinitions blocks (value: MirValue) : ReachStep<LocalId, MirValue> =
        match value.Kind with
        | MirLoadLocal local -> ReachStep.Local local
        // A Shared owner gives shared access to its payload.
        | MirUnary(MirSharedGet, _) -> ReachStep.SharedViewRead
        | MirField(receiver, _)
        | MirCasePayload(receiver, _, _, _)
        | MirUnary(_, receiver) ->
            if sharedView typeDefinitions receiver.Type && not (elementView blocks receiver) then
                ReachStep.SharedViewRead
            else
                ReachStep.Through receiver
        | MirBinary(left, operation, _) -> binaryStep typeDefinitions left operation
        | MirTransfer(_, _, nested)
        | MirPass(_, _, _, _, nested)
        | MirOpaquePack(_, nested)
        | MirErasedPack(_, _, nested) -> ReachStep.Through nested
        | MirInvokeSuccess predecessor -> successStep typeDefinitions blocks predecessor
        | MirConstantParameter _
        | MirScalarConstantRecipe _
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
        | MirClosedThunk _
        | MirInterfaceCall _
        | MirAtomicOperation _
        | MirIntegerNamed _
        | MirStructuredCallbackScope _
        | MirProduct _
        | MirFixedArrayValue _
        | MirFixedArrayRepeat _
        | MirSumCase _
        | MirCaseTest _
        | MirInvokeFailure _
        | MirAwait _
        | MirScratchAllocator _ -> ReachStep.Fresh

    /// The TokenReach view of one function. `declared` holds the source's `let` and `use`
    /// locals of this function and `patterns` its pattern bindings (a generic instance's
    /// mapped from its template).
    let body
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (declared: Set<LocalId>)
        (patterns: Set<LocalId>)
        (function': MirFunction)
        : TokenReachBody<LocalId, MirValue> =
        let writeToken = MirParameterPassing.writeToken typeDefinitions

        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let parameters =
            function'.Parameters
            |> List.map (fun parameter ->
                parameter.LocalId,
                if parameter.Mode = Look && not (writeToken parameter.Type) then
                    TokenHolder.LookHolder
                else
                    TokenHolder.UniqueHolder)
            |> Map.ofList

        let instructions = function'.Blocks |> List.collect _.Instructions

        let locals =
            instructions
            |> List.choose (function
                | MirDeclareLocal(local, mutable', typeId) ->
                    Some(
                        local,
                        // A pattern binding is an immutable holder, as a `let` is (D-5).
                        if
                            not mutable'
                            && (declared.Contains local || patterns.Contains local)
                            && not (writeToken typeId)
                        then
                            TokenHolder.ImmutableHolder
                        else
                            TokenHolder.UniqueHolder
                    )
                | _ -> None)
            |> Map.ofList

        // A local retired whole (a tuple binding or a consuming pattern decomposes it)
        // gives its parts away: a store read out of it is a move.
        let retired =
            instructions
            |> List.choose (function
                | MirRetireLocal(local, _)
                // Codegen-ready MIR spells the retirement as a discarded transfer.
                | MirEvaluate { Kind = MirTransfer(true, None, { Kind = MirLoadLocal local }) } -> Some local
                | _ -> None)
            |> Set.ofList

        let rec projectionRoot (value: MirValue) =
            match value.Kind with
            | MirLoadLocal local -> Some local
            | MirField(receiver, _)
            | MirCasePayload(receiver, _, _, _)
            | MirTransfer(_, _, receiver) -> projectionRoot receiver
            | _ -> None

        // A pattern binding moves its value out of its subject (binder parity, as in
        // HirTokenReach): out of an owned immutable holder it keeps full authority, while
        // a Look or downgraded subject stays shared. A retiring transfer of a whole local
        // (a match subject moved into its temporary) moves it too. Every other store (a
        // `let`, a lowering temporary such as a field-store carrier or a match result)
        // keeps the reach of what it reads.
        let wholeMove (value: MirValue) =
            match value.Kind with
            | MirTransfer(true, _, { Kind = MirLoadLocal _ }) -> true
            | _ -> false

        let moves local value =
            patterns.Contains local
            || wholeMove value
            || (projectionRoot value |> Option.exists retired.Contains)

        { Holder =
            fun local ->
                match Map.tryFind local parameters with
                | Some holder -> holder
                | None -> Map.tryFind local locals |> Option.defaultValue TokenHolder.UniqueHolder
          Stores =
            instructions
            |> List.choose (function
                | MirStoreLocal(local, value) ->
                    Some
                        { Local = local
                          Value = value
                          Moves = moves local value }
                | MirSnapshotLocal(local, value) ->
                    Some
                        { Local = local
                          Value = value
                          Moves = false }
                | _ -> None)
          Step = step typeDefinitions blocks }

    // A value that needs write authority from the token it reads: any pass (or capture)
    // of a token, since a Look pass lends it exclusively (OD2b, D-2) and a Change or
    // Take pass gives its write authority, and the compiler's exclusive operations on a
    // MutableSpan.
    let private writeUse typeDefinitions (value: MirValue) =
        let writeToken = MirParameterPassing.writeToken typeDefinitions

        match value.Kind with
        | MirPass(_, _, _, _, passed) when writeToken passed.Type -> Some passed
        | MirUnary(MirMutableSpanMut, operand)
        | MirBinary(operand, (MirMutableSpanSplitAt | MirMutableSpanGetDisjointMut | MirMutableSpanGetMutChecked), _) ->
            Some operand
        | MirBinary(operand, MirMutableSpanSlice, _) when writeToken value.Type -> Some operand
        | _ -> None

    /// The first use in block order that needs write authority from a downgraded token:
    /// its location, the local it reads and the shared access it was reached through.
    let firstSharedWrite
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (declared: Set<LocalId>)
        (patterns: Set<LocalId>)
        (function': MirFunction)
        =
        let view = body typeDefinitions declared patterns function'
        let facts = TokenReach.solve view

        let shared (value: MirValue) =
            match TokenReach.reach view facts value with
            | TokenReach.Shared source -> Some(BorrowPlaces.place typeDefinitions [] value |> Option.map _.Root, source)
            | TokenReach.Direct -> None

        let valueUse roots =
            roots
            |> List.collect BorrowPlaces.values
            |> List.tryPick (writeUse typeDefinitions >> Option.bind shared)

        let localTypes =
            function'.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirDeclareLocal(local, _, typeId) -> Some(local, typeId)
                | _ -> None)
            |> Map.ofList

        // A field store through a MutView writes its referent.
        let storeUse instruction =
            match instruction with
            | MirStoreField(local, _, _) when Map.tryFind local localTypes |> Option.exists (mutView typeDefinitions) ->
                shared
                    { Kind = MirLoadLocal local
                      Type = localTypes[local] }
            | _ -> None

        // A checked exclusive operation is a terminator; it uses its operand as the
        // operation's value would.
        let terminatorUse terminator =
            match terminator with
            | Some(MirCheckedBinary(left, operation, right, resultType, _, _))
            | Some(MirCheckedBinaryFailure(left, operation, right, resultType, _, _, _, _, _, _, _)) ->
                writeUse
                    typeDefinitions
                    { Kind = MirBinary(left, operation, right)
                      Type = resultType }
                |> Option.bind shared
            | _ -> None

        function'.Blocks
        |> List.tryPick (fun block ->
            block.Instructions
            |> List.indexed
            |> List.tryPick (fun (index, instruction) ->
                storeUse instruction
                |> Option.orElseWith (fun () -> valueUse (MirInstruction.values instruction))
                |> Option.map (fun (local, source) -> (block.Id, index), local, source))
            |> Option.orElseWith (fun () ->
                terminatorUse block.Terminator
                |> Option.orElseWith (fun () -> valueUse (MirTerminator.blockValues block.Terminator))
                |> Option.map (fun (local, source) -> (block.Id, block.Instructions.Length), local, source)))
