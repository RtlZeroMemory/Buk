// What this file is:
// MirTemplateResultFlow owns the per-part parameter flow of a template's product result
// (PLACES S2, BORROW-CLOSEOUT-002 C3, decision BP-R222).
// What it does:
// Runs one conservative, flow-insensitive value-flow pass over a template's symbolic MIR
// body and, when every return exit returns a product literal of the template's result
// type, names for each top-level part of that product the parameter roots whose values
// can reach it. MirSummaryScheduler.applicationRelations drops the EL1 completion atoms
// of a part whose source root lies outside that part's flow, and states the backing of
// an allocation-backed part EL1 left undescribed on the part itself (`complete`).
// Why and how:
// Provenance invariant: a parameter's value reaches a result part only through an
// operation this pass follows (copy, move, pass, field, payload, product, unary), or
// through an operation it does not model (a call, a write through a place, a cleanup,
// an await), which joins every operand into one shared pool that every exposed local
// and every unmodeled result reads. A local is exposed wherever its place is lent
// (by address, or exclusively as a mutable span of it) or passed to an unmodeled
// operation, so a write through a derived view reaches the local it was lent from. The pass reads the body, never type mention, so two
// parameters of one type stay distinct. Parameter sets are finite and only grow, so the
// iteration reaches a fixed point. A body the pass cannot split (a non-product return, a
// result local defined more than once or exposed) keeps EL1's whole reading.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

[<RequireQualifiedAccess>]
module internal MirTemplateResultFlow =

    // The binary operators that only compute a value from their operands; every other
    // binary operator may write through a view or retain an operand (MirPointerWrite,
    // MirViewReplace, list and callback operators) and is modeled as unknown.
    let private pureBinary operator =
        match operator with
        | MirAdd
        | MirSubtract
        | MirMultiply
        | MirDivide
        | MirRemainder
        | MirBitAnd
        | MirBitOr
        | MirBitXor
        | MirShiftLeft
        | MirShiftRight
        | MirEqual
        | MirNotEqual
        | MirLess
        | MirLessEqual
        | MirGreater
        | MirGreaterEqual
        | MirAnd -> true
        | _ -> false

    // Every local a value names, at any depth.
    let rec private mentioned (value: MirValue) : LocalId list =
        match value.Kind with
        | MirLoadLocal local
        | MirScratchAllocator(local, _) -> [ local ]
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
        | MirInvokeSuccess _
        | MirInvokeFailure _ -> []
        | MirTransfer(_, _, inner)
        | MirPass(_, _, _, _, inner)
        | MirOpaquePack(_, inner)
        | MirErasedPack(_, _, inner)
        | MirUnary(_, inner)
        | MirField(inner, _)
        | MirCaseTest(inner, _)
        | MirCasePayload(inner, _, _, _)
        | MirAwait inner
        | MirFixedArrayRepeat(inner, _) -> mentioned inner
        | MirBinary(left, _, right) -> mentioned left @ mentioned right
        | MirCall(_, values)
        | MirInterfaceCall(_, _, _, values, _)
        | MirAtomicOperation(_, _, values)
        | MirIntegerNamed(_, values)
        | MirFloatOperation(_, values)
        | MirStructuredCallbackScope(_, values)
        | MirFixedArrayValue values
        | MirSumCase(_, _, values) -> List.collect mentioned values
        | MirCallableCall(callee, values) -> mentioned callee @ List.collect mentioned values
        | MirClosedThunk(_, captures, _, _, _)
        | MirProduct(_, captures) -> captures |> List.collect (snd >> mentioned)

    let private terminatorOperands terminator =
        match terminator with
        | MirReturn value
        | MirFail value -> [ value ]
        | MirInvoke(_, values, _, _)
        | MirInvokeNoPanic(_, values, _)
        | MirInvokePanic(_, values, _, _)
        | MirInvokeFailurePanic(_, values, _, _, _)
        | MirInterfaceInvokeNoPanic(_, _, _, values, _, _)
        | MirInterfaceInvoke(_, _, _, values, _, _, _)
        | MirInterfaceInvokePanic(_, _, _, values, _, _, _)
        | MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _)
        | MirBoxCreate(_, _, values, _, _, _)
        | MirSystemBoxAllocate(_, _, values, _, _, _) -> values
        | MirCallableInvoke(callee, values, _, _, _) -> callee :: values
        | MirListReserve(left, right, _, _)
        | MirSystemListReserve(left, right, _, _)
        | MirSmallListAdd(left, right, _, _)
        | MirCheckedBinary(left, _, right, _, _, _) -> [ left; right ]
        | MirSmallListSet(first, second, third, _, _) -> [ first; second; third ]
        | MirCheckedBinaryFailure(left, _, right, _, _, _, _, _, _, leftFailure, rightFailure) ->
            [ left; right ] @ Option.toList leftFailure @ Option.toList rightFailure
        | MirCheckedRefCount(_, value, _, _, _)
        | MirTryResult(value, _, _, _, _)
        | MirBranch(value, _, _) -> [ value ]
        | MirPanic
        | MirTrap
        | MirGoto _
        | MirUnreachable -> []

    // A terminator that runs code the pass does not see (an invoke of any kind, a box or
    // list operation); its operands join the pool. A return, fail, branch or try only
    // moves its operand.
    let private terminatorIsUnknown terminator =
        match terminator with
        | MirReturn _
        | MirFail _
        | MirTryResult _
        | MirBranch _
        | MirCheckedBinary _
        | MirCheckedBinaryFailure _
        | MirPanic
        | MirTrap
        | MirGoto _
        | MirUnreachable -> false
        | _ -> true

    let private cleanupLocals action =
        match action with
        | MirDeferredThunk(_, captures) -> captures |> List.map (fun (local, _, _, _) -> local)
        | MirStaticCleanup(local, _, _)
        | MirIntrinsicCleanup(local, _, _)
        | MirCallableCleanup(local, _) -> [ local ]
        | MirStaticPlaceCleanup(place, _)
        | MirIntrinsicPlaceCleanup(place, _)
        | MirCallablePlaceCleanup place -> [ place.Root ]

    let private planLocals (plan: MirCancellationPlan) =
        (plan.Origins |> List.map snd) @ plan.Actions |> List.collect cleanupLocals

    // The syntactic half of the split test, without the flow fixed point: every return
    // exit returns a product literal of the result type, directly or through a local whose
    // only definitions are product literals. Most templates fail it at once.
    let private returnsProductLiterals (function': MirFunction) =
        let definitions = Dictionary<LocalId, MirValue list>()

        for block in function'.Blocks do
            for instruction in block.Instructions do
                match instruction with
                | MirInitializeLocal(local, value)
                | MirStoreLocal(local, value)
                | MirSnapshotLocal(local, value) ->
                    match definitions.TryGetValue local with
                    | true, values -> definitions[local] <- value :: values
                    | _ -> definitions[local] <- [ value ]
                | _ -> ()

        let rec literal (value: MirValue) =
            match value.Kind with
            | MirProduct(typeId, _) -> typeId = function'.ResultType
            | MirTransfer(_, _, inner) -> literal inner
            | MirLoadLocal local ->
                match definitions.TryGetValue local with
                | true, [ definition ] -> literal definition
                | _ -> false
            | _ -> false

        let returns =
            function'.Blocks
            |> List.choose (fun block ->
                match block.Terminator with
                | Some(MirReturn value) -> Some value
                | _ -> None)

        not returns.IsEmpty && List.forall literal returns

    /// The parameter roots whose values can reach each top-level part of the template's
    /// result, by part name; None when the result is not split (see the file header).
    let private computePartFlows (typeDefinitions: Map<TypeId, MirTypeDefinition>) (function': MirFunction) =
        let roots =
            function'.Parameters
            |> List.mapi (fun index parameter ->
                parameter.LocalId, BoundarySignature.indexRoot function'.HasReceiver index)

        let flows = Dictionary<LocalId, Set<BoundaryRoot>>()
        let exposed = HashSet<LocalId>()
        let mutable pool: Set<BoundaryRoot> = Set.empty
        let mutable changed = true

        let flowOfLocal local =
            match flows.TryGetValue local with
            | true, flow -> flow
            | _ -> Set.empty

        let absorb local (flow: Set<BoundaryRoot>) =
            let current = flowOfLocal local
            let next = Set.union current flow

            if next.Count <> current.Count then
                flows[local] <- next
                changed <- true

        let expose locals =
            for local in locals do
                if exposed.Add local then
                    changed <- true

        // An operation the pass does not model: it may read and write every exposed place
        // and every operand, so its operands join the pool and its result reads the pool.
        let unknown (operandFlow: Set<BoundaryRoot>) locals =
            expose locals
            let next = Set.union pool operandFlow

            if next.Count <> pool.Count then
                pool <- next
                changed <- true

            next

        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let rec flowOf (value: MirValue) : Set<BoundaryRoot> =
            match value.Kind with
            | MirLoadLocal local
            | MirScratchAllocator(local, _) -> flowOfLocal local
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
            | MirInterfaceMethodAddress _ -> Set.empty
            | MirTransfer(_, _, inner)
            | MirOpaquePack(_, inner)
            | MirErasedPack(_, _, inner)
            | MirField(inner, _)
            | MirCaseTest(inner, _)
            | MirCasePayload(inner, _, _, _)
            | MirFixedArrayRepeat(inner, _) -> flowOf inner
            | MirPass(_, _, _, _, inner) ->
                // A pass may lend the place by address.
                expose (mentioned inner)
                flowOf inner
            | MirUnary(operator, inner) ->
                // An operation that lends its operand's place (by address, or
                // exclusively as a mutable span of it) or mutates that place
                // exposes it to writes through the derived value, which the pool
                // then carries into it. MirOperation's loan table names them.
                if
                    operator = MirBorrowPlace
                    || (MirOperation.unaryClassification operator).ExclusiveUse <> NoExclusiveUse
                then
                    expose (mentioned inner)

                flowOf inner
            | MirBinary(left, operator, right) ->
                let operands = Set.union (flowOf left) (flowOf right)

                if pureBinary operator then
                    operands
                else
                    unknown operands (mentioned left @ mentioned right)
            | MirProduct(_, fields) -> fields |> List.map (snd >> flowOf) |> Set.unionMany
            | MirClosedThunk(_, captures, _, _, _) ->
                // A closure may capture a place by address and write it when invoked.
                expose (captures |> List.collect (snd >> mentioned))
                captures |> List.map (snd >> flowOf) |> Set.unionMany
            | MirFixedArrayValue values
            | MirSumCase(_, _, values) -> values |> List.map flowOf |> Set.unionMany
            | MirCall(_, values)
            | MirInterfaceCall(_, _, _, values, _)
            | MirAtomicOperation(_, _, values)
            | MirIntegerNamed(_, values)
            | MirFloatOperation(_, values)
            | MirStructuredCallbackScope(_, values) ->
                unknown (values |> List.map flowOf |> Set.unionMany) (List.collect mentioned values)
            | MirCallableCall(callee, values) ->
                let operands = callee :: values
                unknown (operands |> List.map flowOf |> Set.unionMany) (List.collect mentioned operands)
            | MirAwait inner -> unknown (flowOf inner) (mentioned inner)
            | MirInvokeSuccess block
            | MirInvokeFailure block ->
                // The value an invoke terminator produced: its operands, and the pool when
                // it ran code the pass does not see.
                match Map.tryFind block blocks |> Option.bind _.Terminator with
                | Some terminator ->
                    let operands = terminatorOperands terminator |> List.map flowOf |> Set.unionMany

                    if terminatorIsUnknown terminator then
                        Set.union pool operands
                    else
                        operands
                | None -> unknown Set.empty []

        let cleanup locals =
            unknown (locals |> List.map flowOfLocal |> Set.unionMany) locals |> ignore

        // Single definitions of locals, for the product-literal return test.
        let definitions = Dictionary<LocalId, MirValue list>()
        let fieldStored = HashSet<LocalId>()

        for block in function'.Blocks do
            for instruction in block.Instructions do
                match instruction with
                | MirInitializeLocal(local, value)
                | MirStoreLocal(local, value)
                | MirSnapshotLocal(local, value) ->
                    match definitions.TryGetValue local with
                    | true, values -> definitions[local] <- value :: values
                    | _ -> definitions[local] <- [ value ]
                | MirStoreField(local, _, _) -> fieldStored.Add local |> ignore
                | _ -> ()

        for local, root in roots do
            flows[local] <- Set.singleton root

        while changed do
            changed <- false

            for block in function'.Blocks do
                for instruction in block.Instructions do
                    match instruction with
                    | MirInitializeLocal(local, value)
                    | MirStoreLocal(local, value)
                    | MirSnapshotLocal(local, value) -> absorb local (flowOf value)
                    | MirStoreField(local, _, value) ->
                        // A field store writes the local's storage; it is also modeled as
                        // unknown, so a place it reaches by address draws from it.
                        let flow = flowOf value
                        absorb local flow
                        unknown flow (local :: mentioned value) |> ignore
                    | MirEvaluate value
                    | MirReserveArgument(_, value) -> flowOf value |> ignore
                    | MirRegisterCleanup(_, action) -> cleanup (cleanupLocals action)
                    | MirCancellationSnapshot(_, origins, actions, _, _) ->
                        cleanup ((origins |> List.map snd) @ actions |> List.collect cleanupLocals)
                    | MirSuspendPoint(_, _, _, _, plan, nested) ->
                        cleanup (planLocals plan @ (nested |> Option.map planLocals |> Option.defaultValue []))
                    | MirDeclareLocal _
                    | MirRunCleanups _
                    | MirRetireLocal _
                    | MirStorageDead _
                    | MirReleaseArgument _
                    | MirStorageReclaim _ -> ()

                match block.Terminator with
                | Some terminator ->
                    let operands = terminatorOperands terminator
                    let flow = operands |> List.map flowOf |> Set.unionMany

                    if terminatorIsUnknown terminator then
                        unknown flow (List.collect mentioned operands) |> ignore
                | None -> ()

            // Every exposed place may hold what any unknown operation wrote. Set unions are
            // order-independent; the stable LocalId order keeps the walk deterministic.
            for local in exposed |> Seq.sort |> List.ofSeq do
                absorb local pool

        // A returned product literal: directly, or through one local defined once, never
        // field-stored and never exposed.
        let rec product (value: MirValue) =
            match value.Kind with
            | MirProduct(typeId, fields) when typeId = function'.ResultType -> Some fields
            | MirTransfer(_, _, inner) -> product inner
            | MirLoadLocal local when not (exposed.Contains local) && not (fieldStored.Contains local) ->
                match definitions.TryGetValue local with
                | true, [ definition ] -> product definition
                | _ -> None
            | _ -> None

        let returns =
            function'.Blocks
            |> List.choose (fun block ->
                match block.Terminator with
                | Some(MirReturn value) -> Some(product value)
                | _ -> None)

        match Map.tryFind function'.ResultType typeDefinitions with
        | Some definition when
            definition.Cases.IsEmpty
            && not definition.Fields.IsEmpty
            && not returns.IsEmpty
            && returns |> List.forall Option.isSome
            ->
            let names =
                definition.Fields
                |> List.map (fun field -> field.FieldId, field.Name)
                |> Map.ofList

            returns
            |> List.choose id
            |> List.collect id
            |> List.fold
                (fun parts (fieldId, fieldValue) ->
                    match parts, Map.tryFind fieldId names with
                    | Some parts, Some name ->
                        let flow = flowOf fieldValue

                        Some(Map.change name (Option.map (Set.union flow) >> Option.orElse (Some flow)) parts)
                    | _ -> None)
                (Some Map.empty)
            |> Option.filter (fun parts -> parts.Count = definition.Fields.Length)
        | _ -> None

    // One result per template body: applications of one template, and every scheduler
    // pass over them, read the same body (the blocks list is immutable and shared).
    // The stored value is checked against every other input the computation reads
    // (the type catalog by reference, the result type, the parameters and the
    // receiver flag), so the weak blocks key alone never decides a hit.
    let private cache =
        System.Runtime.CompilerServices.ConditionalWeakTable<
            MirBlock list,
            Map<TypeId, MirTypeDefinition> * TypeId * MirParameter list * bool * Map<string, Set<BoundaryRoot>> option
         >()

    /// The parameter roots whose values can reach each top-level part of the template's
    /// result, by part name; None when the result is not split (see the file header).
    let partFlows (typeDefinitions: Map<TypeId, MirTypeDefinition>) (function': MirFunction) =
        match cache.TryGetValue function'.Blocks with
        | true, (definitions, resultType, parameters, hasReceiver, parts) when
            obj.ReferenceEquals(definitions, typeDefinitions)
            && resultType = function'.ResultType
            && parameters = function'.Parameters
            && hasReceiver = function'.HasReceiver
            ->
            parts
        | _ ->
            let parts =
                if returnsProductLiterals function' then
                    computePartFlows typeDefinitions function'
                else
                    None

            cache.AddOrUpdate(
                function'.Blocks,
                (typeDefinitions, function'.ResultType, function'.Parameters, function'.HasReceiver, parts)
            )

            parts

    /// Drops each source of a result atom under a split part whose root is a parameter
    /// the part's flow does not reach; an atom left without sources is dropped. Whole
    /// result atoms, other roots and non-result atoms are kept.
    let narrow (parts: Map<string, Set<BoundaryRoot>>) (atoms: BoundaryRelation list) =
        let flowOfTarget (target: BoundaryPlace) =
            match target.Root, target.Path with
            | ResultRoot, part :: _ -> Map.tryFind part parts
            | _ -> None

        let reaches (flow: Set<BoundaryRoot>) (source: BoundaryPlace) =
            match source.Root with
            | ReceiverRoot
            | ParameterRoot _ -> flow.Contains source.Root
            | EnvironmentRoot
            | ResultRoot -> true

        let narrowed target sources rebuild =
            match flowOfTarget target with
            | Some flow ->
                match List.filter (reaches flow) sources with
                | [] -> None
                | kept -> Some(rebuild target kept)
            | None -> Some(rebuild target sources)

        atoms
        |> List.choose (function
            | SharedBorrow(target, sources) -> narrowed target sources (fun t s -> SharedBorrow(t, s))
            | ExclusiveBorrow(target, sources) -> narrowed target sources (fun t s -> ExclusiveBorrow(t, s))
            | BackedBy(target, sources) -> narrowed target sources (fun t s -> BackedBy(t, s))
            | atom -> Some atom)

    /// `narrow`, then the backing of a backable part no remaining atom states
    /// (CO-R165): EL1 describes only borrowed paths, so an allocation-backed part
    /// without one (a callable or direct call's owned result in `Entry.Value`) got
    /// its backing only from the unsplit reading's whole-result widening. The split
    /// states it on the part: the EL1 sources (`sources`, the same list
    /// MirSummaryScheduler.completedReading reads from
    /// BorrowClassifier.parameterSources) whose root the part's flow reaches. A
    /// subset of the unsplit sources on a finer target, so the split is never
    /// coarser than the unsplit reading; the body cross-check
    /// (BorrowExports.statedCovers) stays the backstop for an understated part.
    let complete
        (sources: BoundaryPlace list)
        (backingParts: Set<string>)
        (parts: Map<string, Set<BoundaryRoot>>)
        (atoms: BoundaryRelation list)
        =
        let narrowed = narrow parts atoms

        let statedIn part =
            narrowed
            |> List.exists (fun atom ->
                let target =
                    match atom with
                    | Owned target
                    | SharedBorrow(target, _)
                    | ExclusiveBorrow(target, _)
                    | BackedBy(target, _)
                    | PriorBackedBy(target, _) -> Some target
                    | _ -> None

                match target with
                | Some({ Root = ResultRoot; Path = [] }) -> true
                | Some({ Root = ResultRoot; Path = head :: _ }) -> head = part
                | _ -> false)

        let added =
            backingParts
            |> Set.toList
            |> List.choose (fun part ->
                if statedIn part then
                    None
                else
                    match Map.tryFind part parts with
                    | Some flow ->
                        match
                            sources
                            |> List.filter (fun source -> flow.Contains source.Root)
                            |> List.distinct
                            |> List.sort
                        with
                        | [] -> None
                        | kept -> Some(BackedBy({ Root = ResultRoot; Path = [ part ] }, kept))
                    | None -> None)

        narrowed @ added
