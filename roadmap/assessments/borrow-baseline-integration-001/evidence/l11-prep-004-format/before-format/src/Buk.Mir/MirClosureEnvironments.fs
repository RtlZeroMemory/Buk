// What this file is:
// MirClosureEnvironments owns the placement facts of closure environments.
// What it does:
// Numbers every closure expression (MirClosedThunk) occurrence of a function as a site,
// follows the closures each site creates through every carrier, and decides which sites
// can run again while an environment they created earlier may still be used.
// Why and how:
// A closure's captured environment needs storage for as long as the closure, or a copy of
// it, may be used. One slot per site suffices exactly when no earlier environment from the
// site can still be used when the site runs again; otherwise every execution needs storage
// of its own. Code generation gives a single-instance site one entry slot, so a loop that
// creates a closure does not grow the stack per iteration (A23), and a repeated site a
// slot per execution. Async frame planning (MirAsync) gives every site whose environment
// may stay live across a suspension a frame field, which only a single-instance site can
// use; a repeated one is SEM349 (A24).
// The flow is a forward may-analysis over the CFG. A value carries the sites it contains
// and the sites of every local it reads, restricted to types that can hold a callable. A
// call gives every argument's sites to its result and to each Change argument's root. A
// write through a mutable view, a shared claim or a raw pointer, into a Change parameter,
// or into a callable's own captures loses track of the receiver: those sites stay held for
// the rest of the activation (escaped). A declaration or storage end of a local drops what
// it held. Repetition combines the flow with backward liveness of the holders. Budgets
// bound the analysis like frame planning (MIR065).
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

/// Where code generation places one closure site's environment.
type ClosureEnvironmentPlacement =
    /// One slot for every execution: no earlier environment from the site is used after it runs again.
    | SingleEnvironment
    /// A slot per execution: an earlier environment from the site may be used after it runs again.
    | RepeatedEnvironment

/// The closures held at one program point, by local, by invoke result, and escaped; with
/// the locals their environments borrow (Look and Change captures).
type ClosureEnvironmentFlow =
    { Holders: Map<LocalId, Set<MirClosureSite>>
      Dependencies: Map<LocalId, Set<LocalId>>
      Results: Map<BlockId, Set<MirClosureSite> * Set<LocalId>>
      EscapedSites: Set<MirClosureSite>
      EscapedDependencies: Set<LocalId> }

/// One function's closure environment facts: its sites (by occurrence), the flow before
/// every position, the repeated sites, and the sites whose value object occurs at more than
/// one position (their storage cannot be told apart by occurrence).
type ClosureEnvironmentAnalysis =
    { Sites: Dictionary<MirValue, MirClosureSite>
      Flows: Dictionary<BlockId * int, ClosureEnvironmentFlow>
      Repeated: Set<MirClosureSite>
      Shared: Set<MirClosureSite> }

[<RequireQualifiedAccess>]
module MirClosureEnvironments =
    let budgetError = "MIR065 closure planning exceeded its bounded graph budget"

    let private maxNodes = 16384
    let private maxEdges = 65536
    let private maxWork = 1048576

    let private emptyFlow =
        { Holders = Map.empty
          Dependencies = Map.empty
          Results = Map.empty
          EscapedSites = Set.empty
          EscapedDependencies = Set.empty }

    /// The type facts of one MIR body's type definitions and fixed arrays.
    let typesOf (definitions: Map<TypeId, MirTypeDefinition>) (fixedArrays: Map<TypeId, MirFixedArray>) =
        let holders = MirFacts.callableReachableTypes ignore definitions fixedArrays
        let writers = MirFacts.indirectWriteTypes ignore definitions fixedArrays

        { HoldsClosure = holders.Contains
          WritesThrough = writers.Contains }

    /// The type facts of one MIR body.
    let types (definitions: MirTypeDefinition list) (fixedArrays: MirFixedArray list) =
        typesOf
            (definitions
             |> List.map (fun definition -> definition.TypeId, definition)
             |> Map.ofList)
            (fixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList)

    let private isThunk (value: MirValue) =
        match value.Kind with
        | MirClosedThunk _ -> true
        | _ -> false

    /// The closure expressions of one position's values, in preorder over the canonical
    /// value traversal: the order of a site's Ordinal.
    let private thunksIn (values: MirValue list) =
        let pending = Stack<MirValue>()
        values |> List.rev |> List.iter pending.Push
        let found = ResizeArray<MirValue>()

        while pending.Count > 0 do
            let current = pending.Pop()

            if isThunk current then
                found.Add current

            MirValue.children current |> List.rev |> List.iter pending.Push

        List.ofSeq found

    // The values of every position of a block: its instructions, then its terminator.
    let private positions (block: MirBlock) =
        (block.Instructions |> List.map MirInstruction.values)
        @ [ block.Terminator |> Option.map MirTerminator.values |> Option.defaultValue [] ]

    /// The closure expression a site names, if the function has it.
    let thunkAt (function': MirFunction) (site: MirClosureSite) =
        function'.Blocks
        |> List.tryFind (fun block -> block.Id = site.Block)
        |> Option.bind (fun block -> positions block |> List.tryItem site.Position)
        |> Option.bind (fun values -> thunksIn values |> List.tryItem site.Ordinal)

    // Every closure expression occurrence by reference, and the sites whose value object
    // also occurs at another position.
    let private indexSites (function': MirFunction) =
        let index = Dictionary<MirValue, MirClosureSite>(HashIdentity.Reference)
        let shared = HashSet<MirClosureSite>()

        for block in function'.Blocks do
            positions block
            |> List.iteri (fun position values ->
                thunksIn values
                |> List.iteri (fun ordinal thunk ->
                    let site =
                        { Block = block.Id
                          Position = position
                          Ordinal = ordinal }

                    match index.TryGetValue thunk with
                    | true, earlier when earlier <> site ->
                        shared.Add earlier |> ignore
                        shared.Add site |> ignore
                    | true, _ -> ()
                    | _ -> index[thunk] <- site))

        index, Set.ofSeq shared

    /// The closure sites of a function by occurrence (reference identity), for code generation.
    let siteIndex (function': MirFunction) = fst (indexSites function')

    let private loads (value: MirValue) =
        let pending = Stack<MirValue>()
        let locals = HashSet<LocalId>()
        pending.Push value

        while pending.Count > 0 do
            let current = pending.Pop()

            match current.Kind with
            | MirLoadLocal local -> locals.Add local |> ignore
            | _ -> MirValue.children current |> List.iter pending.Push

        Set.ofSeq locals

    // The local a written place is rooted at, through fields, payloads, passes and transfers.
    let rec private placeRoot (value: MirValue) =
        match value.Kind with
        | MirLoadLocal local -> Some local
        | MirField(owner, _)
        | MirCasePayload(owner, _, _, _)
        | MirPass(_, _, _, _, owner)
        | MirTransfer(_, _, owner) -> placeRoot owner
        | _ -> None

    let private heldBy (flow: ClosureEnvironmentFlow) local =
        Map.tryFind local flow.Holders |> Option.defaultValue Set.empty

    let private dependenciesOf (flow: ClosureEnvironmentFlow) local =
        Map.tryFind local flow.Dependencies |> Option.defaultValue Set.empty

    // The locals a closure's environment borrows: its Look and Change captures' places, and
    // for a Take capture the borrows of the closures it moves in (the capture itself when it
    // holds none), as frame planning has always retained them.
    let private captureDependencies (flow: ClosureEnvironmentFlow) (captures: (FieldId * MirValue) list) =
        captures
        |> List.fold
            (fun dependencies (_, capture) ->
                match capture.Kind with
                | MirPass(_, Take, _, _, passed) ->
                    loads passed
                    |> Set.fold
                        (fun dependencies local ->
                            if flow.Holders.ContainsKey local then
                                Set.union dependencies (dependenciesOf flow local)
                            else
                                Set.add local dependencies)
                        dependencies
                | MirPass(_, (Look | Change), _, _, passed) -> Set.union dependencies (loads passed)
                | _ -> dependencies)
            Set.empty

    /// The closures a value carries at a flow state: the sites it contains and the closures
    /// of every local and invoke result it reads, through types that can hold a callable.
    let private carried
        (types: ClosureEnvironmentTypes)
        (sites: Dictionary<MirValue, MirClosureSite>)
        (flow: ClosureEnvironmentFlow)
        (value: MirValue)
        =
        let mutable held = Set.empty
        let mutable dependencies = Set.empty
        let pending = Stack<MirValue>()

        if isThunk value || types.HoldsClosure value.Type then
            pending.Push value

        while pending.Count > 0 do
            let current = pending.Pop()

            match current.Kind with
            | MirClosedThunk(_, captures, _, _, _) ->
                match sites.TryGetValue current with
                | true, site -> held <- Set.add site held
                | _ -> ()

                dependencies <- Set.union dependencies (captureDependencies flow captures)

                for _, capture in captures do
                    if types.HoldsClosure capture.Type then
                        pending.Push capture
            | MirLoadLocal local ->
                held <- Set.union held (heldBy flow local)
                dependencies <- Set.union dependencies (dependenciesOf flow local)
            | MirInvokeSuccess block
            | MirInvokeFailure block ->
                match Map.tryFind block flow.Results with
                | Some(results, resultDependencies) ->
                    held <- Set.union held results
                    dependencies <- Set.union dependencies resultDependencies
                | None -> ()
            | _ ->
                for child in MirValue.children current do
                    if isThunk child || types.HoldsClosure child.Type then
                        pending.Push child

        held, dependencies

    let private carriedAll types sites flow (values: MirValue list) =
        values
        |> List.fold
            (fun (held, dependencies) value ->
                let valueHeld, valueDependencies = carried types sites flow value
                Set.union held valueHeld, Set.union dependencies valueDependencies)
            (Set.empty, Set.empty)

    let private escape (held, dependencies) (flow: ClosureEnvironmentFlow) =
        { flow with
            EscapedSites = Set.union flow.EscapedSites held
            EscapedDependencies = Set.union flow.EscapedDependencies dependencies }

    let private assign local (held, dependencies) (flow: ClosureEnvironmentFlow) =
        let replace values map =
            if Set.isEmpty values then
                Map.remove local map
            else
                Map.add local values map

        { flow with
            Holders = replace held flow.Holders
            Dependencies = replace dependencies flow.Dependencies }

    let private add local (held, dependencies) (flow: ClosureEnvironmentFlow) =
        assign local (Set.union held (heldBy flow local), Set.union dependencies (dependenciesOf flow local)) flow

    /// The facts of one function the transfer functions read: its local types and the
    /// receivers whose writes leave the activation's own storage.
    type private Context =
        { Types: ClosureEnvironmentTypes
          Sites: Dictionary<MirValue, MirClosureSite>
          LocalTypes: Map<LocalId, TypeId>
          ChangeParameters: Set<LocalId> }

    let private escapingReceiver (context: Context) local =
        context.ChangeParameters.Contains local
        || (Map.tryFind local context.LocalTypes
            |> Option.exists context.Types.WritesThrough)

    // A written receiver: a tracked local keeps what it receives, any other root loses it.
    let private deliver (context: Context) receiver carriedValues flow =
        match receiver with
        | Some local when not (escapingReceiver context local) -> add local carriedValues flow
        | _ -> escape carriedValues flow

    // A call's arguments reach its Change arguments' places (when they can hold a closure).
    // A Change argument formed in place (a closure literal, a call result, an aggregate) is a
    // statement temporary: what the call writes into it ends with the statement.
    let private deliverChangeArguments (context: Context) (arguments: MirValue list) carriedValues flow =
        arguments
        |> List.fold
            (fun flow argument ->
                match argument.Kind with
                | MirPass(_, Change, _, _, passed) when isThunk passed || MirValue.isProducedInPlace passed -> flow
                | MirPass(_, Change, _, _, passed) when context.Types.HoldsClosure passed.Type ->
                    deliver context (placeRoot passed) carriedValues flow
                | _ -> flow)
            flow

    let private isEmpty (held: Set<MirClosureSite>, dependencies: Set<LocalId>) = held.IsEmpty && dependencies.IsEmpty

    // An operation that stores its right operand into its left one: a List add keeps the
    // value in the list's local; a pointer write or a MutView replace reaches storage that
    // other values reach (escaped). Every other operator stores nothing.
    let private operatorWrite (context: Context) operation (receiver: MirValue) (stored: MirValue) flow =
        let carriedValues = carried context.Types context.Sites flow stored

        if isEmpty carriedValues then
            flow
        else
            match operation with
            | MirListAddReserved -> deliver context (placeRoot receiver) carriedValues flow
            | MirPointerWrite
            | MirViewReplace -> escape carriedValues flow
            | _ -> flow

    /// The writes of the calls and storing operations a value makes, at any depth: what the
    /// arguments carry reaches each Change argument's place; a called closure's own captures
    /// may keep its arguments; an atomic operation's operands reach shared storage.
    let private callEffects (context: Context) flow (value: MirValue) =
        let pending = Stack<MirValue>()
        let mutable flow = flow
        pending.Push value

        while pending.Count > 0 do
            let current = pending.Pop()

            match current.Kind with
            | MirCall(_, arguments)
            | MirInterfaceCall(_, _, _, arguments, _) ->
                let carriedValues = carriedAll context.Types context.Sites flow arguments

                if not (isEmpty carriedValues) then
                    flow <- deliverChangeArguments context arguments carriedValues flow
            // Calling a closure stores nothing of the closure itself; its Change captures may
            // keep the arguments.
            | MirCallableCall(_, arguments) ->
                let carriedValues = carriedAll context.Types context.Sites flow arguments

                if not (isEmpty carriedValues) then
                    flow <- escape carriedValues flow
            | MirBinary(receiver, operation, stored) -> flow <- operatorWrite context operation receiver stored flow
            | MirAtomicOperation(_, _, operands) ->
                let carriedValues = carriedAll context.Types context.Sites flow operands

                if not (isEmpty carriedValues) then
                    flow <- escape carriedValues flow
            | _ -> ()

            MirValue.children current |> List.iter pending.Push

        flow

    let private forget local (flow: ClosureEnvironmentFlow) =
        { flow with
            Holders = Map.remove local flow.Holders
            Dependencies = Map.remove local flow.Dependencies }

    let private transferInstruction (context: Context) flow instruction =
        match instruction with
        | MirDeclareLocal(local, _, _)
        | MirStorageDead local -> forget local flow
        | MirSnapshotLocal(local, value)
        | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
            let flow = callEffects context flow value
            let carriedValues = carried context.Types context.Sites flow value

            if escapingReceiver context local then
                escape carriedValues flow
            else
                assign local carriedValues flow
        | MirStoreField(local, _, value) ->
            let flow = callEffects context flow value
            deliver context (Some local) (carried context.Types context.Sites flow value) flow
        | MirEvaluate value -> callEffects context flow value
        | MirRegisterCleanup _
        | MirRunCleanups _
        | MirRetireLocal _
        | MirReserveArgument _
        | MirReleaseArgument _
        | MirStorageReclaim _
        | MirCancellationSnapshot _
        | MirSuspendPoint _ -> flow

    // A terminator's calls write their Change arguments; its result (read through
    // MirInvokeSuccess/Failure of this block) carries what its operands carry.
    let private transferTerminator (context: Context) (block: MirBlock) flow =
        match block.Terminator with
        | None -> flow
        | Some terminator ->
            let values = MirTerminator.values terminator
            let flow = values |> List.fold (callEffects context) flow
            let carriedValues = carriedAll context.Types context.Sites flow values

            let flow =
                if isEmpty carriedValues then
                    flow
                else
                    match terminator with
                    | MirInvoke(_, arguments, _, _)
                    | MirInvokeNoPanic(_, arguments, _)
                    | MirInvokePanic(_, arguments, _, _)
                    | MirInvokeFailurePanic(_, arguments, _, _, _)
                    | MirInterfaceInvoke(_, _, _, arguments, _, _, _)
                    | MirInterfaceInvokeNoPanic(_, _, _, arguments, _, _)
                    | MirInterfaceInvokePanic(_, _, _, arguments, _, _, _)
                    | MirInterfaceInvokeFailurePanic(_, _, _, arguments, _, _, _, _) ->
                        deliverChangeArguments context arguments carriedValues flow
                    | MirCallableInvoke(_, arguments, _, _, _) ->
                        let carriedArguments = carriedAll context.Types context.Sites flow arguments

                        if isEmpty carriedArguments then
                            flow
                        else
                            escape carriedArguments flow
                    | MirSmallListAdd(receiver, _, _, _)
                    | MirSmallListSet(receiver, _, _, _, _) -> deliver context (placeRoot receiver) carriedValues flow
                    | MirCheckedBinary(receiver, operation, stored, _, _, _)
                    | MirCheckedBinaryFailure(receiver, operation, stored, _, _, _, _, _, _, _, _) ->
                        operatorWrite context operation receiver stored flow
                    | MirReturn _
                    | MirFail _
                    | MirBranch _
                    | MirTryResult _
                    | MirBoxCreate _
                    | MirSystemBoxAllocate _
                    | MirListReserve _
                    | MirSystemListReserve _
                    | MirCheckedRefCount _
                    | MirPanic
                    | MirTrap
                    | MirGoto _
                    | MirUnreachable -> flow

            { flow with
                Results =
                    if isEmpty carriedValues then
                        Map.remove block.Id flow.Results
                    else
                        Map.add block.Id carriedValues flow.Results }

    let private unionMaps (left: Map<'key, Set<'value>>) (right: Map<'key, Set<'value>>) =
        right
        |> Map.fold
            (fun state key values ->
                Map.add key (Set.union values (Map.tryFind key state |> Option.defaultValue Set.empty)) state)
            left

    let private merge (left: ClosureEnvironmentFlow) (right: ClosureEnvironmentFlow) =
        { Holders = unionMaps left.Holders right.Holders
          Dependencies = unionMaps left.Dependencies right.Dependencies
          Results =
            right.Results
            |> Map.fold
                (fun state block (held, dependencies) ->
                    let knownHeld, knownDependencies =
                        Map.tryFind block state |> Option.defaultValue (Set.empty, Set.empty)

                    Map.add block (Set.union held knownHeld, Set.union dependencies knownDependencies) state)
                left.Results
          EscapedSites = Set.union left.EscapedSites right.EscapedSites
          EscapedDependencies = Set.union left.EscapedDependencies right.EscapedDependencies }

    let private context types sites (function': MirFunction) =
        { Types = types
          Sites = sites
          LocalTypes =
            (function'.Parameters
             |> List.map (fun parameter -> parameter.LocalId, parameter.Type))
            @ (function'.Blocks
               |> List.collect (fun block ->
                   block.Instructions
                   |> List.choose (fun instruction ->
                       MirInstruction.declaration instruction
                       |> Option.map (fun (local, _, typeId) -> local, typeId))))
            |> Map.ofList
          ChangeParameters =
            function'.Parameters
            |> List.choose (fun parameter ->
                if parameter.Mode = Change then
                    Some parameter.LocalId
                else
                    None)
            |> Set.ofList }

    let private predecessorsOf (function': MirFunction) =
        function'.Blocks
        |> List.collect (fun block ->
            block.Terminator
            |> Option.map MirTerminator.successors
            |> Option.defaultValue []
            |> List.map (fun target -> target, block.Id))
        |> List.groupBy fst
        |> List.map (fun (target, entries) -> target, entries |> List.map snd)
        |> Map.ofList

    // The forward fixpoint, then the flow before every position (an instruction index, or
    // the instruction count for the terminator). A function without closure sites holds none.
    let private flowsOf (context: Context) (function': MirFunction) =
        let flows = Dictionary<BlockId * int, ClosureEnvironmentFlow>()

        if context.Sites.Count = 0 then
            for block in function'.Blocks do
                for position in 0 .. block.Instructions.Length do
                    flows[(block.Id, position)] <- emptyFlow

            Ok flows
        else
            let blocks =
                function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

            let predecessors = predecessorsOf function'
            let outputs = Dictionary<BlockId, ClosureEnvironmentFlow>()
            let inputs = Dictionary<BlockId, ClosureEnvironmentFlow>()

            for block in function'.Blocks do
                outputs[block.Id] <- emptyFlow
                inputs[block.Id] <- emptyFlow

            let pending = Queue<BlockId>()
            let queued = HashSet<BlockId>()

            let enqueue block =
                if queued.Add block then
                    pending.Enqueue block

            function'.Blocks |> List.iter (_.Id >> enqueue)
            let mutable dequeues = 0
            let mutable work = 0L
            let mutable bounded = true

            let withinBudget (flow: ClosureEnvironmentFlow) =
                let nodes = flow.Holders.Count + flow.Dependencies.Count

                let facts =
                    (flow.Holders |> Seq.sumBy (fun entry -> entry.Value.Count))
                    + (flow.Dependencies |> Seq.sumBy (fun entry -> entry.Value.Count))

                work <- work + int64 nodes + int64 facts
                nodes <= maxNodes && facts <= maxEdges && work <= int64 maxWork

            let transferBlock (block: MirBlock) input =
                block.Instructions |> List.fold (transferInstruction context) input

            while bounded && pending.Count > 0 && dequeues < maxWork do
                let blockId = pending.Dequeue()
                queued.Remove blockId |> ignore
                dequeues <- dequeues + 1
                let block = blocks[blockId]

                let input =
                    Map.tryFind blockId predecessors
                    |> Option.defaultValue []
                    |> List.fold (fun state predecessor -> merge state outputs[predecessor]) emptyFlow

                let output = transferBlock block input |> transferTerminator context block

                if input <> inputs[blockId] || output <> outputs[blockId] then
                    bounded <- withinBudget input && withinBudget output
                    inputs[blockId] <- input
                    outputs[blockId] <- output

                    block.Terminator
                    |> Option.map MirTerminator.successors
                    |> Option.defaultValue []
                    |> List.iter enqueue

            if not bounded || pending.Count > 0 then
                Error budgetError
            else
                for block in function'.Blocks do
                    let mutable state = inputs[block.Id]

                    block.Instructions
                    |> List.iteri (fun position instruction ->
                        flows[(block.Id, position)] <- state
                        state <- transferInstruction context state instruction)

                    flows[(block.Id, block.Instructions.Length)] <- state

                Ok flows

    // Backward liveness of locals before every position: a load anywhere in a position's
    // values, or the reclaim of a local's storage, uses it; a declaration or whole store
    // defines it. Suspension markers and cancellation snapshots are not uses, so the facts
    // agree before and after suspend markers are laid out.
    let private livenessOf (function': MirFunction) =
        let instructionUses instruction =
            match instruction with
            | MirStorageReclaim place -> Set.singleton place.Root
            | _ -> MirInstruction.values instruction |> List.map loads |> Set.unionMany

        let instructionDefinitions instruction =
            match MirInstruction.declaration instruction, MirInstruction.wholeDefinition instruction with
            | Some(local, _, _), _
            | None, Some(local, _) -> Set.singleton local
            | None, None -> Set.empty

        let terminatorUses (block: MirBlock) =
            block.Terminator
            |> Option.map (MirTerminator.values >> List.map loads >> Set.unionMany)
            |> Option.defaultValue Set.empty

        let predecessors = predecessorsOf function'

        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let liveIn = Dictionary<BlockId, Set<LocalId>>()

        for block in function'.Blocks do
            liveIn[block.Id] <- Set.empty

        let backward (block: MirBlock) output =
            block.Instructions
            |> List.rev
            |> List.fold
                (fun live instruction ->
                    Set.union (instructionUses instruction) (Set.difference live (instructionDefinitions instruction)))
                (Set.union (terminatorUses block) output)

        let liveOut (block: MirBlock) =
            block.Terminator
            |> Option.map MirTerminator.successors
            |> Option.defaultValue []
            |> List.fold (fun state target -> Set.union state liveIn[target]) Set.empty

        let pending = Queue<BlockId>()
        let queued = HashSet<BlockId>()

        let enqueue block =
            if queued.Add block then
                pending.Enqueue block

        function'.Blocks |> List.rev |> List.iter (_.Id >> enqueue)
        let mutable dequeues = 0

        while pending.Count > 0 && dequeues < maxWork do
            let blockId = pending.Dequeue()
            queued.Remove blockId |> ignore
            dequeues <- dequeues + 1
            let block = blocks[blockId]
            let input = backward block (liveOut block)

            if input <> liveIn[blockId] then
                liveIn[blockId] <- input

                Map.tryFind blockId predecessors |> Option.defaultValue [] |> List.iter enqueue

        if pending.Count > 0 then
            Error budgetError
        else
            let live = Dictionary<BlockId * int, Set<LocalId>>()

            for block in function'.Blocks do
                let mutable state = Set.union (terminatorUses block) (liveOut block)
                live[(block.Id, block.Instructions.Length)] <- state

                for position, instruction in block.Instructions |> List.indexed |> List.rev do
                    state <-
                        Set.union
                            (instructionUses instruction)
                            (Set.difference state (instructionDefinitions instruction))

                    live[(block.Id, position)] <- state

            Ok live

    /// The closure sites held at a flow state by the given locals, and those escaped.
    let held (flow: ClosureEnvironmentFlow) (locals: Set<LocalId>) =
        locals
        |> Set.fold (fun state local -> Set.union state (heldBy flow local)) flow.EscapedSites

    /// The closure sites a position's values contain (a value in flight at that position).
    let sitesAt (analysis: ClosureEnvironmentAnalysis) (function': MirFunction) blockId position =
        function'.Blocks
        |> List.tryFind (fun block -> block.Id = blockId)
        |> Option.bind (fun block -> positions block |> List.tryItem position)
        |> Option.map (fun values ->
            thunksIn values
            |> List.choose (fun thunk ->
                match analysis.Sites.TryGetValue thunk with
                | true, site -> Some site
                | _ -> None)
            |> Set.ofList)
        |> Option.defaultValue Set.empty

    /// One function's closure environment facts, or MIR065 past the planning budget.
    let analyze (types: ClosureEnvironmentTypes) (function': MirFunction) =
        let sites, shared = indexSites function'
        let context = context types sites function'

        flowsOf context function'
        |> Result.bind (fun flows ->
            let liveness =
                if sites.Count = 0 then
                    Ok(Dictionary<BlockId * int, Set<LocalId>>())
                else
                    livenessOf function'

            liveness
            |> Result.map (fun live ->
                let repeated =
                    sites.Values
                    |> Seq.filter (fun site ->
                        let flow = flows[(site.Block, site.Position)]

                        flow.EscapedSites.Contains site
                        || live[(site.Block, site.Position)]
                           |> Set.exists (fun local -> (heldBy flow local).Contains site))
                    |> Set.ofSeq

                { Sites = sites
                  Flows = flows
                  Repeated = repeated
                  Shared = shared }))

    /// Code generation's placement of every closure site of a function. Past the planning
    /// budget every site keeps a slot per execution.
    let placements (types: ClosureEnvironmentTypes) (function': MirFunction) =
        match analyze types function' with
        | Ok analysis ->
            analysis.Sites.Values
            |> Seq.map (fun site ->
                site,
                if analysis.Repeated.Contains site || analysis.Shared.Contains site then
                    RepeatedEnvironment
                else
                    SingleEnvironment)
            |> Map.ofSeq
        | Error _ ->
            siteIndex function'
            |> Seq.map (fun entry -> entry.Value, RepeatedEnvironment)
            |> Map.ofSeq
