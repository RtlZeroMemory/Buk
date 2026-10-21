// What this file is:
// BorrowTokenReach is the MIR adapter and checker of the OD2b shared downgrade (TokenReach).
// What it does:
// Views a MIR function's parameters, locals, stores and values as TokenReach's holders,
// stores and steps, and finds the first use that needs write authority from a token
// whose reach is shared: a Look pass or capture, an exclusive split, GetMutChecked,
// GetDisjointMut, subslice or mutable iteration, a field store through a MutView, and
// an escape (a result, a failure value, a Take pass or a Change pass) of a value that
// holds a token borrowed from the caller or, handed on, an aggregate around a token read
// in place, and a field store that copies such a token into a Change parameter's storage.
// Why and how:
// MIR is the only producer of the user's SEM202 for a downgrade (BORROW-OWNERS-003,
// D-1). It runs on every checked function, generic instances included, whose
// substituted types make a `T` a token; the holder rule reads the source's `let` and
// `use` locals and pattern bindings (BoundaryLoanProgram.DeclaredLocals and
// PatternLocals), so a lowering temporary is never an immutable holder. A lowering
// temporary carries the reach of what it stores; a move needs retirement evidence.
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
    let private elementView blocks snapshots (value: MirValue) =
        let elementOperation (value: MirValue) =
            match value.Kind with
            | MirBinary(_, (MirFixedArrayIndex | MirFixedArrayGetChecked | MirFixedArrayGetMutChecked), _) -> true
            | _ -> false

        let recovered = snapshotSource ignore snapshots Set.empty value

        if
            elementOperation recovered
            || (checkedPredecessorValue blocks recovered |> Option.exists elementOperation)
        then
            Some recovered
        else
            None

    let private step typeDefinitions blocks snapshots isCopy (value: MirValue) : ReachStep<LocalId, MirValue> =
        match value.Kind with
        | MirLoadLocal local -> ReachStep.Local local
        // A Shared owner gives shared access to its payload.
        | MirUnary(MirSharedGet, _) -> ReachStep.SharedViewRead
        | MirField(receiver, _)
        | MirCasePayload(receiver, _, _, _)
        | MirUnary(_, receiver) ->
            if sharedView typeDefinitions receiver.Type then
                match elementView blocks snapshots receiver with
                // Reach through the original checked element, not its Copy descriptor
                // local: Copy stores are omitted below, so that local has no reach fact.
                | Some element -> ReachStep.Through element
                | None -> ReachStep.SharedViewRead
            else
                ReachStep.Through receiver
        | MirBinary(left, operation, _) -> binaryStep typeDefinitions left operation
        | MirTransfer(true, _, nested) -> ReachStep.RetiringTransfer nested
        | MirTransfer(false, _, nested)
        | MirPass(_, _, _, _, nested)
        | MirOpaquePack(_, nested)
        | MirErasedPack(_, _, nested) -> ReachStep.Through nested
        | MirInvokeSuccess predecessor -> successStep typeDefinitions blocks predecessor
        | MirProduct _
        | MirFixedArrayValue _
        | MirFixedArrayRepeat _
        | MirSumCase _ ->
            MirValue.children value
            |> List.filter (fun nested -> not (isCopy nested.Type))
            |> ReachStep.Join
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
        | MirClosedThunk _
        | MirInterfaceCall _
        | MirAtomicOperation _
        | MirFloatOperation _
        | MirIntegerNamed _
        | MirStructuredCallbackScope _
        | MirCaseTest _
        | MirInvokeFailure _
        | MirAwait _
        | MirScratchAllocator _ -> ReachStep.Fresh

    // Element stores use a materialized MutView address. Follow that address back
    // to its storage, stopping at an ordinary local's own storage (a Copy snapshot
    // has a fresh destination). This uses the same projection steps as reach.
    let private storageRoots typeDefinitions valueStep instructions =
        let definitions =
            instructions
            |> List.choose MirInstruction.wholeDefinition
            |> List.groupBy fst
            |> List.map (fun (local, values) -> local, values |> List.map snd)
            |> Map.ofList

        let rec roots visited (value: MirValue) =
            match valueStep value with
            | ReachStep.Local local when Set.contains local visited -> []
            | ReachStep.Local local ->
                local
                :: (if mutView typeDefinitions value.Type then
                        Map.tryFind local definitions
                        |> Option.defaultValue []
                        |> List.collect (roots (Set.add local visited))
                    else
                        [])
            | ReachStep.Through value -> roots visited value
            | ReachStep.RetiringTransfer value -> roots visited value
            | ReachStep.Join values -> values |> List.collect (roots visited)
            | ReachStep.SharedViewRead
            | ReachStep.Fresh -> []

        roots Set.empty

    // The type of every local a store can name: the parameters and the declared locals.
    let private localTypes (function': MirFunction) =
        (function'.Parameters
         |> List.map (fun parameter -> parameter.LocalId, parameter.Type))
        @ (function'.Blocks
           |> List.collect _.Instructions
           |> List.choose MirInstruction.declaration
           |> List.map (fun (local, _, typeId) -> local, typeId))
        |> Map.ofList

    /// The TokenReach view of one function. `declared` holds the source's `let` and `use`
    /// locals of this function and `patterns` its pattern bindings (a generic instance's
    /// mapped from its template).
    let body
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        isCopy
        (aggregateProjectionStores: Set<BlockId * int>)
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
                if writeToken parameter.Type then
                    TokenHolder.UniqueHolder
                else
                    match parameter.Mode with
                    | Look -> TokenHolder.LookHolder
                    | Change -> TokenHolder.LentHolder
                    | Take -> TokenHolder.UniqueHolder)
            |> Map.ofList

        let instructions = function'.Blocks |> List.collect _.Instructions
        let snapshots = snapshotSources ignore function'
        let valueStep = step typeDefinitions blocks snapshots isCopy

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

        // A store moves only through a retiring transfer recognized by `step`, or this
        // exact store occurrence's authenticated aggregate-retirement proof. A later
        // retirement elsewhere in the body cannot authorize an earlier projection read.
        let transferMoves (value: MirValue) =
            match valueStep value with
            | ReachStep.RetiringTransfer _ -> true
            | ReachStep.Local _
            | ReachStep.Through _
            | ReachStep.Join _
            | ReachStep.SharedViewRead
            | ReachStep.Fresh -> false

        let localTypes = localTypes function'

        let roots = storageRoots typeDefinitions valueStep instructions

        { Holder =
            fun local ->
                match Map.tryFind local parameters with
                | Some holder -> holder
                | None -> Map.tryFind local locals |> Option.defaultValue TokenHolder.UniqueHolder
          Stores =
            function'.Blocks
            |> List.collect (fun block ->
                block.Instructions
                |> List.indexed
                |> List.collect (fun (index, instruction) ->
                    match MirInstruction.store instruction with
                    | Some(MirInstructionStore.WholeLocal(local, value)) ->
                        [ { Local = local
                            Value = value
                            Moves = transferMoves value || Set.contains (block.Id, index) aggregateProjectionStores
                            Token = writeToken value.Type
                            Place = false } ]
                    | Some(MirInstructionStore.SnapshotLocal(local, value)) ->
                        [ { Local = local
                            Value = value
                            Moves = false
                            Token = writeToken value.Type
                            Place = false } ]
                    | Some(MirInstructionStore.Field(local, _, value)) ->
                        roots
                            { Kind = MirLoadLocal local
                              Type = localTypes[local] }
                        |> List.distinct
                        |> List.map (fun target ->
                            { Local = target
                              Value = value
                              Moves = transferMoves value
                              Token = writeToken value.Type
                              Place = true })
                    | None -> []))
            // A copied value cannot contain a MoveOnly write token. Its destination
            // storage is independent even when read-only descriptors retain backing.
            |> List.filter (fun store -> not (isCopy store.Value.Type))
          Step = valueStep
          // A raw field or case-payload projection; a token local read in place is a
          // whole-local reborrow or a move, which the loans and moves decide.
          HeldToken =
            fun value ->
                match valueStep value with
                | ReachStep.Local _ -> false
                | ReachStep.Through _
                | ReachStep.RetiringTransfer _
                | ReachStep.Join _
                | ReachStep.SharedViewRead
                | ReachStep.Fresh -> lendsHeldWriteToken typeDefinitions false value }

    // The uses that need write authority from the tokens a value reads, to write through
    // one (TokenUse.Write) or to leave with them (TokenUse.Escape): any pass (or capture)
    // of a token, since a Look pass lends it exclusively (OD2b, D-2), and the compiler's
    // exclusive operations on a MutableSpan. A Take or Change pass is both: it writes
    // through the token and carries it out, so a carrier token passed by Take or Change
    // is an escape too (G4B2C, `x is (take t, k)` over a carrier).
    // The compiler's exclusive operations on a MutableSpan: the uses of a value that is
    // not a token pass.
    let private classifiedWriteUses typeDefinitions (value: MirValue) =
        MirOperation.valueClassification typeDefinitions value
        |> Option.toList
        |> List.collect (fun use' ->
            match use'.Classification.ExclusiveUse with
            | ExclusiveLoanUse
            | ExclusivePartitionUse -> [ TokenUse.Write use'.Operand ]
            // A write-token receiver mutates its referent; other receiver mutations
            // use the owner or iterator access BorrowAccesses records.
            | ReceiverMutationUse when MirParameterPassing.writeToken typeDefinitions use'.Operand.Type ->
                [ TokenUse.Write use'.Operand ]
            | ReceiverMutationUse
            | NoExclusiveUse -> [])

    let private writeUse typeDefinitions isCopy (value: MirValue) =
        match value.Kind with
        | MirPass(_, mode, _, _, passed) ->
            let write =
                MirParameterPassing.writeToken typeDefinitions passed.Type
                || mode = Change
                   && (BorrowPlaces.values passed
                       |> List.exists (fun nested -> mutView typeDefinitions nested.Type))

            // A value that leaves with its holder's authority: a Take pass gives the
            // value away and a Change pass lends its write (a `change self` receiver
            // included). A result and a failure value are the terminator's escapes.
            let escape =
                match mode with
                | Take
                | Change -> not (isCopy passed.Type)
                | Look -> false

            if write || escape then
                [ if write then
                      TokenUse.Write passed
                  if escape then
                      TokenUse.Escape passed ]
            else
                classifiedWriteUses typeDefinitions value
        | _ -> classifiedWriteUses typeDefinitions value

    /// The first use in the function's point order (decision DS1) that needs write authority
    /// from a downgraded token: its location, the local it reads and the shared access it was
    /// reached through. `definitionsAt location local` gives the values stored in `local` on
    /// every path into the use at `location`, or None when a path holds an unknown value
    /// (MirStoreRecovery's reaching definitions, BORROW-PRECISION-SURVIVORS-001).
    let firstSharedWrite
        (definitionsAt: BlockId * int -> LocalId -> MirValue list option)
        (order: MirPointOrder)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        isCopy
        aggregateProjectionStores
        (declared: Set<LocalId>)
        (patterns: Set<LocalId>)
        (function': MirFunction)
        =
        let view =
            body typeDefinitions isCopy aggregateProjectionStores declared patterns function'

        let facts = TokenReach.solve view

        // Presentation follows authenticated snapshots and checked element addresses,
        // using the same place walk as call arguments. It does not change token reach.
        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let snapshots = snapshotSources ignore function'

        let sourceLocal value =
            snapshotSource ignore snapshots Set.empty value
            |> BorrowPlaces.argumentPlace typeDefinitions blocks (fun _ -> None) []
            |> Option.map _.Root

        let shared location (value: MirValue) =
            match TokenReach.reachAt view facts (definitionsAt location) value with
            | TokenReach.Shared source -> Some(sourceLocal value, source)
            | TokenReach.Direct -> None

        // An escape carries a holder's tokens out of the function. A token the caller
        // still owns (read through a Look parameter, a View or a Span, or copied out of a
        // Change parameter's place) holds no write authority to carry; an owned immutable
        // local gives its token away (BF-G4A).
        let located escape (value: MirValue) =
            escape view facts value |> Option.map (fun source -> sourceLocal value, source)

        // A result leaves through the function's projected relation and a Take or Change
        // pass through the call's loans (BorrowIssue); a failure value hands the value on
        // with no relation back (handOff).
        let escaping = located TokenReach.escape
        let handingOff = located TokenReach.handOff

        let decide location use' =
            match use' with
            | TokenUse.Write value -> shared location value
            | TokenUse.Escape value -> escaping value
            | TokenUse.Fail value -> handingOff value

        let valueUse location roots =
            roots
            |> List.collect BorrowPlaces.values
            |> List.tryPick (writeUse typeDefinitions isCopy >> List.tryPick (decide location))

        let localTypes = localTypes function'

        // The place a value reads in place, through its derivations (a subslice reads
        // its operand's place).
        let rec readPlace (value: MirValue) =
            match BorrowPlaces.place typeDefinitions [] value with
            | Some place -> Some place
            | None ->
                match view.Step value with
                | ReachStep.Through inner -> readPlace inner
                | ReachStep.Local _
                | ReachStep.RetiringTransfer _
                | ReachStep.Join _
                | ReachStep.SharedViewRead
                | ReachStep.Fresh -> None

        // A store into the place it reads from (or a container of it) replaces the
        // token it copies: `w.S = w.S.Slice(..)` leaves one token.
        let overwritesSource local path value =
            let target = path |> List.map (snd >> FieldProjection)

            readPlace value
            |> Option.exists (fun source ->
                source.Root = local
                && source.Projections.Length >= target.Length
                && List.take target.Length source.Projections = target)

        // A field store through a MutView writes its referent, whether a parameter or a
        // declared local holds the MutView. A field store into a Change parameter's own
        // storage of a token the caller still owns duplicates it there (F-B).
        let storeUse location instruction =
            match instruction with
            | MirStoreField(local, _, _) when Map.tryFind local localTypes |> Option.exists (mutView typeDefinitions) ->
                shared
                    location
                    { Kind = MirLoadLocal local
                      Type = localTypes[local] }
            | MirStoreField(local, path, value) when not (isCopy value.Type) && not (overwritesSource local path value) ->
                TokenReach.lentStore view facts local value
                |> Option.map (fun source -> Some local, source)
            | _ -> None

        // A checked exclusive operation is a terminator; it uses its operand as the
        // operation's value would.
        let terminatorUse location terminator =
            match terminator with
            | Some(MirCheckedBinary(left, operation, right, resultType, _, _))
            | Some(MirCheckedBinaryFailure(left, operation, right, resultType, _, _, _, _, _, _, _)) ->
                writeUse
                    typeDefinitions
                    isCopy
                    { Kind = MirBinary(left, operation, right)
                      Type = resultType }
                |> List.tryPick (decide location)
            | Some(MirReturn value) when not (isCopy value.Type) -> escaping value
            | Some(MirFail value) when not (isCopy value.Type) -> handingOff value
            | _ -> None

        // Each block's first use; of several blocks, the least point.
        match
            function'.Blocks
            |> List.choose (fun block ->
                block.Instructions
                |> List.indexed
                |> List.tryPick (fun (index, instruction) ->
                    let location = block.Id, index

                    storeUse location instruction
                    |> Option.orElseWith (fun () -> valueUse location (MirInstruction.values instruction))
                    |> Option.map (fun (local, source) -> location, local, source))
                |> Option.orElseWith (fun () ->
                    let location = block.Id, block.Instructions.Length

                    terminatorUse location block.Terminator
                    |> Option.orElseWith (fun () -> valueUse location (MirTerminator.blockValues block.Terminator))
                    |> Option.map (fun (local, source) -> location, local, source)))
        with
        | [] -> None
        | uses ->
            uses
            |> List.minBy (fun (location, _, _) -> MirDiagnosticOrder.pointKey order location)
            |> Some
