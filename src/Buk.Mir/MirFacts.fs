// What this file is:
// MirFacts owns finite MIR type, call and value observations.
// What it does:
// Shares raw block catalogs, point graphs, dominance and ordered source observations;
// derives header-local storage activations and current type/call observations separately.
// Owns the deterministic complete function/closure value-sharing fingerprint consumed by
// flow verification and retained identity translation.
// Why and how:
// Value and type queries share immutable catalogs. Exact conformance-list references share only ordered index facts through weak keys; matching, crossing and normalization scratch retain each invocation's lifetime.
// Exact ordered block-list references share only pure CFG products through weak keys.
// Graph shape and dominance remain independent demands; mutable analysis state stays fresh.
namespace Buk.Mir

open System
open System.Collections.Generic
open System.Collections.ObjectModel
open System.Runtime.CompilerServices
open System.Threading
open Buk.Base
open Buk.Semantics


// CFG facts are computed once per function, then shared by value and flow checks.
type internal MirFunctionFacts =
    { Predecessors: Map<BlockId, Set<BlockId>>
      EntryBlock: BlockId
      BlockIds: Set<BlockId>
      ReachableBlocks: Set<BlockId>
      Dominates: BlockId -> BlockId -> bool }

// Point lists retain duplicate edges and exclude synthetic exits from flow; recovery
// maps retain last-row precedence and include exits. Point enumeration preserves the
// original dictionary insertion order, including aliased IDs in hostile raw blocks.
type internal MirFunctionGraph =
    { PointIds: IReadOnlyDictionary<BlockId * int, PointId>
      FlowEntries: (PointId * PointId option * MirInstruction option * MirValue list) list
      FlowEdges: (PointId * PointId) list
      FlowSuccessors: DenseMap<PointId, PointId list>
      FlowPredecessors: DenseMap<PointId, PointId list>
      Initializers: Map<LocalId, MirValue>
      Entry: PointId
      Exits: PointId list
      Predecessors: DenseMap<PointId, PointId list>
      // Per point, the exits it precedes, in `Exits` order (each occurrence once).
      ExitsByPredecessor: Lazy<IReadOnlyDictionary<PointId, PointId list>>
      Entries: DenseMap<PointId, MirInstruction option * MirValue list>
      Terminators: DenseMap<PointId, MirTerminator option> }

type internal MirFunctionCfg =
    { BlocksById: Map<BlockId, MirBlock>
      EntryBlock: BlockId option
      BlockIds: Set<int>
      Declarations: (LocalId * bool * TypeId) list
      ScratchLocals: Set<LocalId>
      Initializers: Map<LocalId, MirValue list>
      StoreCounts: Map<LocalId, int>
      Graph: Lazy<MirFunctionGraph>
      Flow: Lazy<MirFunctionFacts>
      SourceObservations:
          Lazy<(BlockId * int * UnsafeReconstructionEvidence) list * (BlockId * int * HirUnsafeCallTarget) list> }

// Current parameter declarations remain outside the block product. No flow verdict,
// authority, callee-dependent affine/environment result or mutable loan state is shared.
type internal MirFunctionStructure =
    { Cfg: MirFunctionCfg
      LocalEntries: (LocalId * bool * TypeId) list
      LocalTypes: Map<LocalId, TypeId>
      MutableLocals: Set<LocalId>
      StorageActivations: Lazy<Map<BlockId * int, Set<LocalId>>> }

    member facts.BlocksById = facts.Cfg.BlocksById
    member facts.BlockIds = facts.Cfg.BlockIds
    member facts.Declarations = facts.Cfg.Declarations
    member facts.ScratchLocals = facts.Cfg.ScratchLocals
    member facts.Initializers = facts.Cfg.Initializers
    member facts.StoreCounts = facts.Cfg.StoreCounts
    member facts.SourceObservations = facts.Cfg.SourceObservations

// Boundary lookups retain application/constructor template fallback before cleanup
// classification. All catalogs are immutable for this verification invocation.
type internal MirBoundaryTypeFacts =
    { Definitions: Map<TypeId, MirTypeDefinition>
      TypeApplications: Map<TypeId, MirTypeApplication>
      ApplicationTemplates: Map<TypeId, TypeId>
      ConstructorTemplates: Map<TypeId, TypeId>
      Templates: Map<TypeId, MirTypeDefinition>
      FixedArrays: Map<TypeId, MirFixedArray> }

// Root answers belong to one frozen catalog and bound family. These queries never
// escape into retained proof environments or substitute cached child walk results.
type internal MirCopyQueries =
    { Bound: TypeId -> bool
      Concrete: TypeId -> bool }

type internal MirCrossingFacts =
    { Builtins: BuiltinTypes
      Definitions: Map<TypeId, MirTypeDefinition>
      FixedArrays: Map<TypeId, MirFixedArray>
      State: CrossingState<TypeId>
      mutable Queries: int64
      // The (root, answer) sequence of a speculative task's private facts
      // (PERF-PARALLEL-001 T5.3), replayed against the shared facts in recorded order
      // before its outcome is accepted. Ordinary facts record nothing.
      Log: ResizeArray<TypeId * Set<CrossingFact>> option }

// Rows retain source order and duplicate IDs. The selection owner still applies
// last-row precedence after matching, including hostile catalogs.
type internal MirConformanceIndex =
    private | MirConformanceIndex of
        MirConformance list *
        Map<InterfaceId * int, (MirConformance * Lazy<Set<TypeId>>) list>

// Contract probes select the first raw method/application row, independently
// of the last-row dispatch maps. A missing first template remains missing.
type internal MirInterfaceSlotIndex =
    private | MirInterfaceSlotIndex of Map<FunctionId, MirInterfaceMethod> * Map<FunctionId, FunctionId>

type internal MirTypeFacts =
    { Builtins: BuiltinTypes
      Body: UncheckedMir
      ExpectedPhase: MirPhase
      Definitions: Map<TypeId, MirTypeDefinition>
      FixedArrays: Map<TypeId, MirFixedArray>
      // The shared storage-owner reaching set (MirStorageOwners), for MIR042.
      StorageOwnerTypes: Lazy<Set<TypeId>>
      Copy: MirCopyQueries
      RequiresCleanup: TypeId -> bool
      Constructors: Map<TypeId, MirTypeConstructor>
      TypeApplications: Map<TypeId, MirTypeApplication>
      Conformances: MirConformanceIndex
      Functions: Map<FunctionId, MirFunction>
      Imports: Map<FunctionId, MirImportedFunction>
      FunctionApplications: Map<FunctionId, MirFunctionApplication>
      InterfaceSlots: MirInterfaceSlotIndex
      ValidTypes: Set<TypeId>
      Fields: Map<FieldId, TypeId * TypeId>
      EffectiveFunctions: MirFunction list
      Signatures: Map<FunctionId, PassingMode list * TypeId list * TypeId * TypeId option>
      // Closure environment placement facts, built on first use by an async frame check.
      ClosureEnvironments: Lazy<ClosureEnvironmentTypes>
      // The planned uses await planning reads before specialization (R23), built on first use.
      PlannedUses: Lazy<MirFunction -> Map<BlockId * BlockId option, Set<LocalId>> * Map<BlockId * int, Set<LocalId>>> }

type internal MirCallFacts =
    { CleanupSafe: Map<FunctionId, bool>
      DrainSafe: Map<FunctionId, bool>
      ExitSafe: Map<bool * bool * FunctionId, bool>
      EffectSafe: Map<bool * FunctionId, bool>
      NonBlocking: Map<FunctionId, bool>
      InvalidTakeDispositions: bool
      // The first function whose published Take retention summary its MIR body does not support: the
      // function, the position, the published summary (None: the required row is missing) and the
      // derived one (None: not a Take position).
      InvalidTakeRetentions: (FunctionId * int * TakeRetention option * TakeRetention option) option
      FunctionRelations: Map<FunctionId, RelationDescriptor>
      FunctionAccessSummaries: Map<FunctionId, AccessSummary>
      FunctionRoles: Map<FunctionId, ParameterRole list>
      FunctionDispositions: Map<FunctionId, (int * TakeFailureDisposition list) list>
      PanicFunctions: Set<FunctionId>
      PanicInterfaceMethods: Set<FunctionId>
      NonPanicSignatures: Map<FunctionId, PassingMode list * TypeId list * TypeId * TypeId option> }

/// The one storage-owner predicate (CALLABLE-ENV-DROP-001, Step 4): the root kinds whose
/// death runs StorageReclaim, and the types that reach one. MirTransforms' reclaims,
/// LayoutPlan's storage and discharge seeds, MIR042's exit check and the verifiers'
/// storage-reachable set (MirFacts.storageReachableTypes) read it, so no layer keeps its
/// own root list.
[<RequireQualifiedAccess>]
module MirStorageOwners =
    /// A storage-owner root: Box, List, OwnedArray and an unmarked `func take` callable,
    /// whose obligation-free environment its death reclaims through the descriptor's
    /// cleanup word (CE1). The MIR twin of OwnershipObligations.storageOwnerRoot, which the
    /// binder's statement-discard rule asks (K58); OwnershipAgreementTests checks they agree.
    let isRoot (kind: MirTypeKind) =
        match kind with
        | MirBox _
        | MirList _
        | MirOwnedArray _ -> true
        | MirCallable contract -> CallableContract.storageRoot contract
        | _ -> false

    /// The members through which a value holds a storage owner inline: stored fields and case
    /// payloads, a SmallList's elements, a SmallList iterator's SmallList (its remaining
    /// elements, RS7) and a nonzero fixed array's elements. A Box, List or OwnedArray payload
    /// lies behind its owner's own storage, and a root's own payload adds nothing (the root
    /// already owns storage). The one child relation of every storage-owner reaching set.
    let members (typeDefinitions: Map<TypeId, MirTypeDefinition>) (fixedArrays: Map<TypeId, MirFixedArray>) typeId =
        match Map.tryFind typeId typeDefinitions with
        | Some { Kind = MirSmallList(payload, _, _) } -> [ payload ]
        | Some { Kind = MirSmallListIterator representation } -> [ representation ]
        | Some definition ->
            definition.Fields @ (definition.Cases |> List.collect _.Fields)
            |> List.map _.Type
        | None ->
            match Map.tryFind typeId fixedArrays with
            | Some array when not (ConstantExtent.isZero array.Length) -> [ array.ElementTypeId ]
            | _ -> []

    /// The storage-owner types of a program: the roots and every type that reaches one
    /// through `members`.
    let reachingWithWork checkWork (types: MirTypeDefinition list) (fixedArrays: MirFixedArray list) =
        let definitions =
            types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let arrays =
            fixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        SemanticTypeGraph.typesReachingWithWork
            checkWork
            (Seq.append definitions.Keys arrays.Keys)
            (members definitions arrays)
            (types
             |> Seq.choose (fun definition ->
                 if isRoot definition.Kind then
                     Some definition.TypeId
                 else
                     None))

module internal MirFacts =
    // One traversal preserves each consumer's original root order and LIFO child
    // order. Targets remain potential obligations until the current catalog checks them.
    let private sourceObservations (blocks: MirBlock list) =
        let evidence = ResizeArray<BlockId * int * UnsafeReconstructionEvidence>()
        let calls = ResizeArray<BlockId * int * HirUnsafeCallTarget>()
        let pending = Stack<MirValue>()

        let walk block index root =
            pending.Push root

            while pending.Count > 0 do
                let current = pending.Pop()

                match current.Kind with
                | MirUnary((MirViewFromRaw item | MirMutViewFromRaw item), _)
                | MirBinary(_, (MirSpanFromRaw item | MirMutableSpanFromRaw item), _) ->
                    evidence.Add(block, index, item)
                | MirFunctionAddress target
                | MirCall(target, _) -> calls.Add(block, index, HirUnsafeFunction target)
                | MirCallableCall(callable, _) -> calls.Add(block, index, HirUnsafeCallable callable.Type)
                // Observations belong to the forms above; nested values are still
                // visited below. New value forms must make this choice explicitly.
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
                | MirInterfaceMethodAddress _
                | MirTransfer _
                | MirPass _
                | MirClosedThunk _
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
                | MirScratchAllocator _ -> ()

                MirValue.children current |> List.iter pending.Push

        for block in blocks do
            block.Instructions
            |> List.iteri (fun index instruction ->
                MirInstruction.values instruction |> List.iter (walk block.Id index))

            let index = block.Instructions.Length
            MirTerminator.blockValues block.Terminator |> List.iter (walk block.Id index)

            match block.Terminator with
            | Some(MirInvoke(target, _, _, _))
            | Some(MirInvokeNoPanic(target, _, _))
            | Some(MirInvokePanic(target, _, _, _))
            | Some(MirInvokeFailurePanic(target, _, _, _, _)) -> calls.Add(block.Id, index, HirUnsafeFunction target)
            | Some(MirCallableInvoke(callable, _, _, _, _)) ->
                calls.Add(block.Id, index, HirUnsafeCallable callable.Type)
            | Some(MirReturn _)
            | Some(MirFail _)
            | Some(MirInterfaceInvokeNoPanic _)
            | Some(MirInterfaceInvoke _)
            | Some(MirInterfaceInvokePanic _)
            | Some(MirInterfaceInvokeFailurePanic _)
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
            | Some MirPanic
            | Some MirTrap
            | Some(MirGoto _)
            | Some(MirBranch _)
            | Some MirUnreachable
            | None -> ()

        List.ofSeq evidence, List.ofSeq calls

    let private scratchOwner (value: MirValue) =
        match value.Kind with
        | MirScratchAllocator(owner, _) -> Some owner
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
        | MirAwait _ -> None

    // Call only after the coordinator rejects empty/invalid block tables. Reachability
    // grows from the first block along successor edges. Dominators are the greatest
    // fixed point of D(entry) = {entry}, D(b) = {} for an unreachable b, and
    // D(b) = {b} + the intersection of D(p) over every predecessor p of a reachable b,
    // unreachable predecessors included (their empty set empties the intersection).
    // The iteration starts from the reachable set and only shrinks, so it reaches the
    // same unique fixed point in any visiting order; it runs over dense block indexes
    // with one bitset per block instead of rebuilding Maps of Sets on every pass.
    // These loops keep their finite graph behavior, without a new work charge.
    let private createFlowFacts (blocks: MirBlock list) =
        let predecessors =
            blocks
            |> List.collect (fun block ->
                MirTerminator.blockSuccessors block.Terminator
                |> List.map (fun target -> target, block.Id))
            |> List.groupBy fst
            |> List.map (fun (target, entries) -> target, entries |> List.map snd |> Set.ofList)
            |> Map.ofList

        let entryBlock = blocks.Head.Id
        let blockIds = blocks |> List.map _.Id |> Set.ofList
        let blocks = Set.toArray blockIds
        let count = blocks.Length
        let words = (count + 63) / 64
        let indexOf = Dictionary<BlockId, int>(count)

        for index in 0 .. count - 1 do
            indexOf[blocks[index]] <- index

        let entry = indexOf[entryBlock]

        // Predecessors are always block ids, so every index lookup succeeds.
        let incoming =
            blocks
            |> Array.map (fun block ->
                match Map.tryFind block predecessors with
                | Some sources -> sources |> Seq.map (fun source -> indexOf[source]) |> Seq.toArray
                | None -> [||])

        let successors = Array.init count (fun _ -> ResizeArray<int>())

        for target in 0 .. count - 1 do
            for source in incoming[target] do
                successors[source].Add target

        let reachable = Array.zeroCreate<bool> count
        let pending = Stack<int>()
        reachable[entry] <- true
        pending.Push entry

        while pending.Count > 0 do
            for target in successors[pending.Pop()] do
                if not reachable[target] then
                    reachable[target] <- true
                    pending.Push target

        let reachableBlocks =
            blocks
            |> Seq.indexed
            |> Seq.filter (fun (index, _) -> reachable[index])
            |> Seq.map snd
            |> Set.ofSeq

        let singleton index =
            let bits = Array.zeroCreate<uint64> words
            bits[index / 64] <- 1UL <<< (index % 64)
            bits

        let reachableBits = Array.zeroCreate<uint64> words

        for index in 0 .. count - 1 do
            if reachable[index] then
                reachableBits[index / 64] <- reachableBits[index / 64] ||| (1UL <<< (index % 64))

        let dominators =
            Array.init count (fun index ->
                if index = entry then singleton entry
                elif reachable[index] then Array.copy reachableBits
                else Array.zeroCreate<uint64> words)

        let next = Array.zeroCreate<uint64> words
        let mutable changed = true

        while changed do
            changed <- false

            for index in 0 .. count - 1 do
                if index <> entry && reachable[index] then
                    let sources = incoming[index]

                    if sources.Length = 0 then
                        Array.fill next 0 words 0UL
                    else
                        Array.blit dominators[sources[0]] 0 next 0 words

                        for position in 1 .. sources.Length - 1 do
                            let other = dominators[sources[position]]

                            for word in 0 .. words - 1 do
                                next[word] <- next[word] &&& other[word]

                    next[index / 64] <- next[index / 64] ||| (1UL <<< (index % 64))
                    let current = dominators[index]
                    let mutable same = true

                    for word in 0 .. words - 1 do
                        if current[word] <> next[word] then
                            same <- false
                            current[word] <- next[word]

                    if not same then
                        changed <- true

        // Keep the completed bitsets private. Admission only asks membership;
        // expanding every row into a persistent Set duplicates the quadratic table.
        let dominates source target =
            match indexOf.TryGetValue source, indexOf.TryGetValue target with
            | (true, source), (true, target) -> dominators[target][source / 64] &&& (1UL <<< (source % 64)) <> 0UL
            | _ -> false

        { Predecessors = predecessors
          EntryBlock = entryBlock
          BlockIds = blockIds
          ReachableBlocks = reachableBlocks
          Dominates = dominates }

    // Preserve the old Count-before-assignment numbering, including overwrites
    // and insertion order for duplicate raw block IDs. No mutable table escapes.
    let private pointIds (blocks: MirBlock list) =
        let points = Dictionary<BlockId * int, PointId>()

        for block in blocks do
            for index = 0 to block.Instructions.Length + 1 do
                points[(block.Id, index)] <- PointId.create points.Count

        ReadOnlyDictionary<BlockId * int, PointId>(points) :> IReadOnlyDictionary<BlockId * int, PointId>

    let private orderedGraphEntries (blocks: MirBlock list) point =
        // Ordered flow entries retain duplicates; recovery maps retain last-wins
        // point semantics and add synthetic exits. Neither projects from the other.
        [ for block in blocks do
              for index, instruction in List.indexed block.Instructions do
                  yield
                      point block.Id index,
                      Some(point block.Id (index + 1)),
                      Some instruction,
                      MirInstruction.values instruction,
                      true

              yield
                  point block.Id block.Instructions.Length, None, None, MirTerminator.blockValues block.Terminator, true

              if
                  block.Terminator.IsSome
                  && (MirTerminator.blockSuccessors block.Terminator).IsEmpty
              then
                  yield point block.Id (block.Instructions.Length + 1), None, None, [], false ]

    let private orderedGraphEdges (blocks: MirBlock list) (points: IReadOnlyDictionary<BlockId * int, PointId>) point =
        [ for block in blocks do
              for index = 0 to block.Instructions.Length - 1 do
                  yield point block.Id index, point block.Id (index + 1), true

              if
                  block.Terminator.IsSome
                  && (MirTerminator.blockSuccessors block.Terminator).IsEmpty
              then
                  yield point block.Id block.Instructions.Length, point block.Id (block.Instructions.Length + 1), false

              for target in MirTerminator.blockSuccessors block.Terminator do
                  match points.TryGetValue((target, 0)) with
                  | true, targetPoint -> yield point block.Id block.Instructions.Length, targetPoint, true
                  | _ -> () ]

    // For each exit occurrence in order, every distinct predecessor gains that exit:
    // the list a scan of `exits` filtered by "precedes" would return, built once.
    let internal exitsByPredecessor (exits: PointId list) (predecessors: DenseMap<PointId, PointId list>) =
        let index = Dictionary<PointId, ResizeArray<PointId>>()

        for exit in exits do
            for predecessor in DenseMap.tryFind exit predecessors |> Option.defaultValue [] |> List.distinct do
                match index.TryGetValue predecessor with
                | true, found -> found.Add exit
                | _ -> index.Add(predecessor, ResizeArray [ exit ])

        let frozen = Dictionary<PointId, PointId list>()

        for KeyValue(predecessor, found) in index do
            frozen.Add(predecessor, List.ofSeq found)

        ReadOnlyDictionary<PointId, PointId list>(frozen) :> IReadOnlyDictionary<PointId, PointId list>

    // The point-keyed tables are DenseMaps over PointId values (PERF-VERIFY-001 R46): the
    // same lookups and ascending iteration as the F# Maps they replace, built in one pass.
    let private createGraph (blocks: MirBlock list) initializers =
        let points = pointIds blocks
        let point block index = points[(block, index)]

        let size =
            (points.Values |> Seq.fold (fun largest at -> max largest (PointId.value at)) -1)
            + 1

        let orderedEntries = orderedGraphEntries blocks point

        let flowEntries =
            orderedEntries
            |> List.choose (fun (at, next, instruction, values, flow) ->
                if flow then Some(at, next, instruction, values) else None)

        let entries =
            orderedEntries
            |> Seq.map (fun (at, _, instruction, values, _) -> at, (instruction, values))
            |> DenseMap.ofSeq PointId.value size

        let terminators =
            blocks
            |> Seq.map (fun block -> point block.Id block.Instructions.Length, block.Terminator)
            |> DenseMap.ofSeq PointId.value size

        let orderedEdges = orderedGraphEdges blocks points point

        let flowEdges =
            orderedEdges
            |> List.choose (fun (source, target, flow) -> if flow then Some(source, target) else None)

        let predecessors =
            orderedEdges
            |> Seq.map (fun (source, target, _) -> target, source)
            |> DenseMap.group PointId.value size

        let exits =
            blocks
            |> List.choose (fun block ->
                if
                    block.Terminator.IsSome
                    && (MirTerminator.blockSuccessors block.Terminator).IsEmpty
                then
                    Some(point block.Id (block.Instructions.Length + 1))
                else
                    None)

        { PointIds = points
          FlowEntries = flowEntries
          FlowEdges = flowEdges
          FlowSuccessors = flowEdges |> DenseMap.group PointId.value size
          FlowPredecessors =
            flowEdges
            |> Seq.map (fun (source, target) -> target, source)
            |> DenseMap.group PointId.value size
          Initializers =
            initializers
            |> Map.toList
            |> List.choose (function
                | local, [ value ] -> Some(local, value)
                | _ -> None)
            |> Map.ofList
          Entry = point blocks.Head.Id 0
          Exits = exits
          Predecessors = predecessors
          ExitsByPredecessor = lazy (exitsByPredecessor exits predecessors)
          Entries = entries
          Terminators = terminators }

    /// Whether a point key is a planned point of withPlannedPoints (keyed (block, -1 - ordinal));
    /// every point of a body's own graph has a non-negative index.
    let isPlannedPoint ((_, index): BlockId * int) = index < 0

    // The planned points of one site: fresh ids after the graph's largest, keyed
    // (block, -1 - ordinal) in the block's planned order, so no (block, index) key moves.
    let private plannedChain
        first
        (points: Dictionary<BlockId * int, PointId>)
        (ordinals: Dictionary<BlockId, int>)
        (locations: Dictionary<BlockId * int, BlockId * int>)
        ((block, _) as site: BlockId * int)
        (instructions: MirInstruction list)
        =
        instructions
        |> List.map (fun instruction ->
            let ordinal =
                match ordinals.TryGetValue block with
                | true, ordinal -> ordinal
                | _ -> 0

            ordinals[block] <- ordinal + 1
            let point = PointId.create (first + locations.Count)
            points[(block, -1 - ordinal)] <- point
            locations[(block, -1 - ordinal)] <- site
            point, instruction)

    // A chain's entries: each planned point flows to the next, the last to `exit`.
    let private chainEntries (chain: (PointId * MirInstruction) list) exit =
        List.zip chain ((List.tail chain |> List.map fst) @ [ exit ])
        |> List.map (fun ((point, planned), next) -> point, Some next, Some planned, MirInstruction.values planned)

    let private chainEdges (chain: (PointId * MirInstruction) list) exit =
        List.pairwise ((List.map fst chain) @ [ exit ])

    /// PERF-VERIFY-001 T3.2, T3.3 (ruling R39): the graph the borrow solve reads for a body
    /// before Primitive. Each planned instruction (Primitive's form of one planned cleanup
    /// execution or storage reclaim) gets its own point, in Primitive's order: a site's points
    /// run immediately before the site's point (every edge into the site enters its first
    /// planned point), and an edge's points run on that edge only (the `ordinal`-th edge out
    /// of the block's terminator, as Primitive's edge block). Planned points are keyed
    /// (block, -1 - ordinal) in the point table; the returned map gives each one's site, where
    /// diagnostics locate it (an edge's: the terminator). The base graph, which every other
    /// consumer reads, is unchanged.
    let withPlannedPoints
        (graph: MirFunctionGraph)
        (planned: ((BlockId * int) * MirInstruction list) list)
        (edges: ((BlockId * int) * int * MirInstruction list) list)
        =
        let points = Dictionary<BlockId * int, PointId>()

        for KeyValue(key, point) in graph.PointIds do
            points[key] <- point

        let ordinals = Dictionary<BlockId, int>()
        let locations = Dictionary<BlockId * int, BlockId * int>()

        let first =
            (graph.PointIds.Values
             |> Seq.fold (fun top point -> max top (PointId.value point)) -1)
            + 1

        let chains =
            planned
            |> List.filter (fun (_, instructions) -> not instructions.IsEmpty)
            |> List.map (fun (site, instructions) ->
                graph.PointIds[site], plannedChain first points ordinals locations site instructions)
            |> Map.ofList

        let edgeChains =
            edges
            |> List.filter (fun (_, _, instructions) -> not instructions.IsEmpty)
            |> List.map (fun (site, ordinal, instructions) ->
                (graph.PointIds[site], ordinal), plannedChain first points ordinals locations site instructions)
            |> Map.ofList

        let retarget point =
            match Map.tryFind point chains with
            | Some chain -> fst chain.Head
            | None -> point

        let counts = Dictionary<PointId, int>()

        // Each flow edge with its replacement target and the edge chain it enters, if any.
        let routed =
            graph.FlowEdges
            |> List.map (fun (source, target) ->
                let ordinal =
                    match counts.TryGetValue source with
                    | true, count -> count
                    | _ -> 0

                counts[source] <- ordinal + 1

                match Map.tryFind (source, ordinal) edgeChains with
                | Some chain -> source, fst chain.Head, Some(chain, retarget target)
                | None -> source, retarget target, None)

        let edgeExits =
            routed
            |> List.choose (fun (source, _, chain) -> chain |> Option.map (fun chain -> source, chain))

        // The edge chains leaving each source point, in edge order.
        let edgeExitsFrom =
            edgeExits |> List.groupBy fst |> Map.ofList |> Map.map (fun _ -> List.map snd)

        let flowEntries =
            [ for at, after, instruction, values in graph.FlowEntries do
                  match Map.tryFind at chains with
                  | Some chain -> yield! chainEntries chain at
                  | None -> ()

                  yield at, Option.map retarget after, instruction, values

                  for chain, exit in Map.tryFind at edgeExitsFrom |> Option.defaultValue [] do
                      yield! chainEntries chain exit ]

        let flowEdges =
            (routed |> List.map (fun (source, target, _) -> source, target))
            @ [ for KeyValue(site, chain) in chains do
                    yield! chainEdges chain site ]
            @ [ for _, (chain, exit) in edgeExits do
                    yield! chainEdges chain exit ]

        // The extended tables are DenseMaps (R46) over the base points plus the planned ones.
        let size = first + locations.Count

        let flowPredecessors =
            flowEdges
            |> Seq.map (fun (source, target) -> target, source)
            |> DenseMap.group PointId.value size

        let plannedEntries =
            (chains |> Map.values |> List.ofSeq) @ (edgeExits |> List.map (snd >> fst))
            |> List.concat

        // Only the synthetic exits have non-flow predecessors.
        let predecessors =
            Seq.append
                (DenseMap.toSeq flowPredecessors)
                (graph.Exits
                 |> Seq.choose (fun exit ->
                     DenseMap.tryFind exit graph.Predecessors
                     |> Option.map (fun sources -> exit, sources)))
            |> DenseMap.ofSeq PointId.value size

        { graph with
            PointIds = ReadOnlyDictionary<BlockId * int, PointId>(points)
            FlowEntries = flowEntries
            FlowEdges = flowEdges
            FlowSuccessors = flowEdges |> DenseMap.group PointId.value size
            FlowPredecessors = flowPredecessors
            Entry = retarget graph.Entry
            Predecessors = predecessors
            // Built from the extended graph's own data (R39), like every lazily built field.
            ExitsByPredecessor = lazy (exitsByPredecessor graph.Exits predecessors)
            Entries =
                Seq.append
                    (DenseMap.toSeq graph.Entries)
                    (plannedEntries
                     |> Seq.map (fun (point, planned) -> point, (Some planned, MirInstruction.values planned)))
                |> DenseMap.ofSeq PointId.value size },
        locations |> Seq.map (fun pair -> pair.Key, pair.Value) |> Map.ofSeq

    let private functionCfg (blocks: MirBlock list) =
        let instructions = blocks |> List.collect _.Instructions

        let declarations = instructions |> List.choose MirInstruction.declaration

        let initializers =
            instructions
            |> List.choose MirInstruction.wholeDefinition
            |> List.groupBy fst
            |> List.map (fun (local, values) -> local, List.map snd values)
            |> Map.ofList

        { BlocksById = blocks |> List.map (fun block -> block.Id, block) |> Map.ofList
          EntryBlock = blocks |> List.tryHead |> Option.map _.Id
          BlockIds = blocks |> List.map (fun block -> BlockId.value block.Id) |> Set.ofList
          Declarations = declarations
          ScratchLocals =
            instructions
            |> List.choose (fun instruction ->
                match MirInstruction.store instruction with
                | Some(MirInstructionStore.WholeLocal(local, value)) -> scratchOwner value |> Option.filter ((=) local)
                | Some(MirInstructionStore.SnapshotLocal _)
                | Some(MirInstructionStore.Field _)
                | None -> None)
            |> Set.ofList
          Initializers = initializers
          StoreCounts = initializers |> Map.map (fun _ values -> values.Length)
          // Independent pure demands keep their original failure/demand stages.
          // PublicationOnly publishes completed products, never a thrown result.
          Graph =
            Lazy<MirFunctionGraph>((fun () -> createGraph blocks initializers), LazyThreadSafetyMode.PublicationOnly)
          Flow = Lazy<MirFunctionFacts>((fun () -> createFlowFacts blocks), LazyThreadSafetyMode.PublicationOnly)
          SourceObservations = lazy (sourceObservations blocks) }

    // Possibly active storage is a monotone union over reachable predecessors.
    // Declarations and real scope ends reset an incarnation; a whole definition
    // activates it. Lowering may omit impossible ends; admission independently
    // rejects forged ends and fresh definitions using this same immutable fact.
    let private storageActivations (cfg: MirFunctionCfg) parameters =
        let incoming = Dictionary<BlockId, Set<LocalId>>()
        let points = Dictionary<BlockId * int, Set<LocalId>>()
        let queue = Queue<BlockId>()

        let simulate (block: MirBlock) initial =
            let mutable active = initial

            for index, instruction in List.indexed block.Instructions do
                points[(block.Id, index)] <- active

                active <-
                    MirInstruction.wholeDefinition instruction
                    |> Option.fold (fun state (local, _) -> Set.add local state) active

                let reset =
                    MirInstruction.declaration instruction
                    |> Option.map (fun (local, _, _) -> local)
                    |> Option.orElse (MirInstruction.storageEnd instruction)

                active <- reset |> Option.fold (fun state local -> Set.remove local state) active

            points[(block.Id, block.Instructions.Length)] <- active
            active

        if not cfg.BlocksById.IsEmpty then
            let entry = cfg.EntryBlock.Value
            incoming.Add(entry, parameters)
            queue.Enqueue entry

            while queue.Count > 0 do
                let block = cfg.BlocksById[queue.Dequeue()]
                let active = simulate block incoming[block.Id]

                for target in MirTerminator.blockSuccessors block.Terminator do
                    if cfg.BlocksById.ContainsKey target then
                        match incoming.TryGetValue target with
                        | true, previous ->
                            let joined = Set.union previous active

                            if joined <> previous then
                                incoming[target] <- joined
                                queue.Enqueue target
                        | false, _ ->
                            incoming.Add(target, active)
                            queue.Enqueue target

            // Unreachable blocks retain admission's independent linear check, with
            // parameters initially active and no invented incoming edge facts.
            for KeyValue(id, block) in cfg.BlocksById do
                if not (incoming.ContainsKey id) then
                    simulate block parameters |> ignore

        points |> Seq.map (fun pair -> pair.Key, pair.Value) |> Map.ofSeq

    let private functionStructure cfgFor (function': MirFunction) =
        let cfg = cfgFor function'.Blocks

        let localEntries =
            (function'.Parameters
             |> List.map (fun parameter -> parameter.LocalId, parameter.Mode <> Look, parameter.Type))
            @ cfg.Declarations

        { Cfg = cfg
          LocalEntries = localEntries
          LocalTypes = localEntries |> List.map (fun (local, _, type') -> local, type') |> Map.ofList
          MutableLocals =
            localEntries
            |> List.choose (fun (local, mutable', _) -> if mutable' then Some local else None)
            |> Set.ofList
          StorageActivations = lazy (storageActivations cfg (function'.Parameters |> List.map _.LocalId |> Set.ofList)) }

    /// Every value root of a function's blocks, in block, instruction and terminator order.
    let functionValues (function': MirFunction) =
        [ for block in function'.Blocks do
              for instruction in block.Instructions do
                  yield! MirInstruction.values instruction
                  yield! MirInstruction.argumentWindow instruction |> Option.bind snd |> Option.toList

              yield! MirTerminator.blockValues block.Terminator ]

    // Number first value visits and later aliases in actual deterministic root order. This
    // binds the reference-based facts consumed by verification and retained translation.
    let sharingDigest (functions: MirFunction list) =
        let seen = Dictionary<MirValue, int>(HashIdentity.Reference)
        let order = ResizeArray<int>()
        let pending = Stack<MirValue>()

        let visit (value: MirValue) =
            pending.Push value

            while pending.Count > 0 do
                let value = pending.Pop()

                match seen.TryGetValue value with
                | true, index -> order.Add index
                | false, _ ->
                    seen.Add(value, seen.Count)
                    order.Add -1

                    for child in List.rev (MirValue.children value) do
                        pending.Push child

        for function' in functions do
            order.Add -2
            functionValues function' |> List.iter visit

        order
        |> Seq.map string
        |> String.concat ","
        |> ContentHash.ofString
        |> ContentHash.value

    /// The closures a function creates (its closed thunks' targets, sorted): the rows a reading
    /// of its body may walk whole (BorrowRecovery reads their bodies), so the family keys of
    /// PERF-IDENTITY-001 T4.8 bind their whole rows.
    let createdClosures (function': MirFunction) =
        let found = HashSet<FunctionId>()
        let pending = Stack<MirValue>()

        for root in functionValues function' do
            pending.Push root

            while pending.Count > 0 do
                let value = pending.Pop()
                MirValue.closedThunkTarget value |> Option.iter (found.Add >> ignore)

                for child in MirValue.children value do
                    pending.Push child

        found |> Seq.sort |> Seq.toList

    /// Lineage-local header facts use exact function keys; pure CFG facts use exact
    /// ordered block-list keys. Neither crosses into current callee/authority verdicts.
    /// Weak keys release obsolete versions even when lazy products refer to their inputs.
    let functionStructures () =
        let cfgs = ConditionalWeakTable<MirBlock list, MirFunctionCfg>()
        let structures = ConditionalWeakTable<MirFunction, MirFunctionStructure>()

        let createCfg =
            ConditionalWeakTable<MirBlock list, MirFunctionCfg>.CreateValueCallback(functionCfg)

        let cfgFor blocks = cfgs.GetValue(blocks, createCfg)

        let create =
            ConditionalWeakTable<MirFunction, MirFunctionStructure>.CreateValueCallback(functionStructure cfgFor)

        fun function' -> structures.GetValue(function', create)

    // The type parameters of a program's templates, interfaces and conformances: a
    // value of one may carry a borrow once substituted (BA1).
    let typeParameters (body: UncheckedMir) =
        [ yield! body.FunctionTemplates |> List.collect _.Parameters
          yield! body.TypeTemplates |> List.collect _.Parameters
          yield! body.Conformances |> List.collect _.Parameters
          yield! body.Interfaces |> List.collect _.Parameters
          yield!
              body.Interfaces
              |> List.collect (fun value -> value.Methods |> List.collect _.Parameters) ]
        |> List.map _.TypeId
        |> Set.ofList
        |> Set.union (body.Interfaces |> List.map _.SelfTypeId |> Set.ofList)

    // A template's open value type (BP-R175, BP-R191): one of its type parameters, or an
    // associated-type projection of one (`I.Item`), a non-concrete application with no
    // layout of its own. A value of one is whatever an application substitutes.
    let openTemplateType
        (typeParameters: Set<TypeId>)
        (typeApplications: Map<TypeId, MirTypeApplication>)
        (definitions: Map<TypeId, MirTypeDefinition>)
        typeId
        =
        typeParameters.Contains typeId
        || (not (Map.containsKey typeId definitions)
            && Map.tryFind typeId typeApplications
               |> Option.exists (fun application -> not application.Concrete))

    let private containerPayload (definitions: Map<TypeId, MirTypeDefinition>) typeId =
        match Map.tryFind typeId definitions |> Option.map _.Kind with
        | Some(MirBox payload | MirList payload | MirShared payload | MirWeak payload | MirOwnedArray payload) ->
            Some payload
        | Some(MirSmallList(payload, _, _)) -> Some payload
        | _ -> None

    // The types a value of this type holds: an application's arguments, a container's
    // payload, its fields and case payloads, a tuple's elements, an inline array's element.
    let private heldTypes
        (typeApplications: Map<TypeId, MirTypeApplication>)
        (definitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        typeId
        =
        let arguments =
            Map.tryFind typeId typeApplications
            |> Option.map _.Arguments
            |> Option.defaultValue []

        let members =
            match Map.tryFind typeId definitions with
            | Some definition ->
                let fields =
                    definition.Fields @ (definition.Cases |> List.collect _.Fields)
                    |> List.map _.Type

                match definition.Kind with
                | MirTuple elements -> elements @ fields
                | _ -> Option.toList (containerPayload definitions typeId) @ fields
            | None ->
                Map.tryFind typeId fixedArrays
                |> Option.map (fun array -> [ array.ElementTypeId ])
                |> Option.defaultValue []

        arguments @ members

    // Whether a template's type is open or holds an open type at any depth, through
    // application arguments, container payloads, fields, case payloads, tuple elements and
    // inline-array elements (BP-R227). Structural and uncharged: a reachability search that
    // explores each held type once (a type already explored held no open type, or the search
    // has already succeeded), so a parameter type whose held types share members, as a
    // platform aggregate's do, costs its type graph's size, not its path count (BP-R236h asks
    // this of every parameter type).
    let holdsOpenTemplateType
        (typeParameters: Set<TypeId>)
        (typeApplications: Map<TypeId, MirTypeApplication>)
        (definitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        typeId
        =
        let open' = openTemplateType typeParameters typeApplications definitions
        let held = heldTypes typeApplications definitions fixedArrays
        let explored = HashSet<TypeId>()

        let rec holds typeId =
            open' typeId || (explored.Add typeId && held typeId |> List.exists holds)

        holds typeId

    let boundaryDefinition (facts: MirBoundaryTypeFacts) typeId =
        Map.tryFind typeId facts.Definitions
        |> Option.orElseWith (fun () ->
            Map.tryFind typeId facts.ApplicationTemplates
            |> Option.orElseWith (fun () -> Map.tryFind typeId facts.ConstructorTemplates)
            |> Option.bind (fun template ->
                Map.tryFind template facts.Definitions
                |> Option.orElseWith (fun () -> Map.tryFind template facts.Templates)))

    let applicationTemplateWithFacts (boundaryTypes: MirBoundaryTypeFacts) typeId =
        Map.tryFind typeId boundaryTypes.TypeApplications
        |> Option.map _.TemplateTypeId
        |> Option.orElseWith (fun () -> Map.tryFind typeId boundaryTypes.ApplicationTemplates)
        |> Option.orElseWith (fun () -> Map.tryFind typeId boundaryTypes.ConstructorTemplates)

    let matchesApplicationFieldWithFacts
        (boundaryTypes: MirBoundaryTypeFacts)
        (application: MirTypeApplication)
        sourceOwner
        sourceField
        field
        =
        let templateField =
            Map.tryFind sourceOwner boundaryTypes.TypeApplications
            |> Option.bind (fun sourceApplication ->
                sourceApplication.FieldIds
                |> List.tryPick (fun (candidate, concrete) -> if concrete = sourceField then Some candidate else None))
            |> Option.defaultValue sourceField

        (sourceOwner = application.TemplateTypeId
         || applicationTemplateWithFacts boundaryTypes sourceOwner = Some application.TemplateTypeId)
        && (templateField = field
            || application.FieldIds
               |> List.exists (fun (candidate, concrete) -> candidate = templateField && concrete = field))

    let opaqueOperationAllowedWithFacts
        (boundaryTypes: MirBoundaryTypeFacts)
        (access: MirOpaqueAccess)
        owner
        field
        mode
        required
        =
        access.Operations.Contains(owner, field, mode, required)
        || (Map.tryFind owner boundaryTypes.TypeApplications
            |> Option.exists (fun application ->
                access.Operations
                |> Set.exists (fun (sourceOwner, sourceField, sourceMode, operation) ->
                    operation = required
                    && sourceMode = mode
                    && matchesApplicationFieldWithFacts boundaryTypes application sourceOwner sourceField field)))

    let rec isAllocatorImplementation
        (builtins: BuiltinTypes)
        (allocatorConstrainedTypes: Set<TypeId>)
        (boundaryTypes: MirBoundaryTypeFacts)
        visiting
        typeId
        =
        if typeId = builtins.Allocator || allocatorConstrainedTypes.Contains typeId then
            true
        elif Set.contains typeId visiting then
            false
        else
            boundaryDefinition boundaryTypes typeId
            |> Option.exists (fun definition ->
                match definition.Kind with
                | MirOpaque representation ->
                    isAllocatorImplementation
                        builtins
                        allocatorConstrainedTypes
                        boundaryTypes
                        (Set.add typeId visiting)
                        representation
                | _ -> false)

    let validResultApplication
        (body: UncheckedMir)
        (typeApplications: Map<TypeId, MirTypeApplication>)
        (typeTemplates: Map<TypeId, MirTypeTemplate>)
        typeId
        =
        match Map.tryFind typeId typeApplications with
        | None -> false
        | Some application ->
            match Map.tryFind application.TemplateTypeId typeTemplates with
            | Some template when
                Map.tryFind ResultType body.AuthenticatedTypes = Some template.Definition.TypeId
                && template.Definition.Kind = MirUnion
                && template.Definition.Fields.IsEmpty
                && template.Parameters.Length = 2
                && template.Parameters[0].TypeId <> template.Parameters[1].TypeId
                ->
                match template.Definition.Cases with
                | [ ok; error ] ->
                    ok.Fields.Length = 1
                    && error.Fields.Length = 1
                    && ok.Fields.Head.Type = template.Parameters[0].TypeId
                    && error.Fields.Head.Type = template.Parameters[1].TypeId
                | _ -> false
            | _ -> false

    /// MIR's adapter onto the ownership catalog (BA4): a MirTypeKind as an ownership
    /// representation, the twin of OwnershipObligations.semanticRepresentation and
    /// HirTypeDefinition.ownershipRepresentation (OwnershipAgreementTests checks all three).
    let ownershipRepresentation kind inlineOpaque =
        match kind with
        | MirStruct
        | MirViewStruct
        | MirEnum
        | MirFlagsEnum
        | MirUnion
        | MirFailureSet _
        | MirTuple _
        | MirCallable _
        | MirCFunctionPointer _ -> DeclaredRepresentation
        | MirOpaque _ when inlineOpaque -> DeclaredRepresentation
        | MirOpaque representation -> OpaqueRepresentation representation
        | MirErasedInterface _ -> ErasedRepresentation
        | MirBox payload -> BuiltinRepresentation(BuiltinTypeIdentity.Box, [ payload ])
        | MirView payload -> BuiltinRepresentation(BuiltinTypeIdentity.View, [ payload ])
        | MirMutView payload -> BuiltinRepresentation(BuiltinTypeIdentity.MutView, [ payload ])
        | MirSpan payload -> BuiltinRepresentation(BuiltinTypeIdentity.Span, [ payload ])
        | MirMutableSpan payload -> BuiltinRepresentation(BuiltinTypeIdentity.MutableSpan, [ payload ])
        | MirList payload -> BuiltinRepresentation(BuiltinTypeIdentity.List, [ payload ])
        | MirSmallList(payload, _, _) -> BuiltinRepresentation(BuiltinTypeIdentity.SmallList, [ payload ])
        | MirSmallListIterator representation ->
            BuiltinRepresentation(BuiltinTypeIdentity.SmallListIterator, [ representation ])
        | MirOwnedArray payload -> BuiltinRepresentation(BuiltinTypeIdentity.OwnedArray, [ payload ])
        | MirShared payload -> BuiltinRepresentation(BuiltinTypeIdentity.Shared, [ payload ])
        | MirWeak payload -> BuiltinRepresentation(BuiltinTypeIdentity.Weak, [ payload ])
        | MirAtomic payload -> BuiltinRepresentation(BuiltinTypeIdentity.Atomic, [ payload ])
        | MirRawPointer(pointer, payload) ->
            BuiltinRepresentation(OwnershipObligations.pointerIdentity pointer, [ payload ])

    let storageReachableTypes
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (effectiveTypes: MirTypeDefinition list)
        =
        SemanticTypeGraph.typesReaching
            (Seq.append typeDefinitions.Keys fixedArrays.Keys)
            (MirStorageOwners.members typeDefinitions fixedArrays)
            (effectiveTypes
             |> Seq.choose (fun definition ->
                 if MirStorageOwners.isRoot definition.Kind then
                     Some definition.TypeId
                 else
                     None))

    let private storedMembers (definition: MirTypeDefinition) =
        definition.Fields @ (definition.Cases |> List.collect _.Fields)
        |> List.map _.Type

    /// The Copy shape of a MIR definition.
    let copyShape (definition: MirTypeDefinition) =
        ownershipRepresentation definition.Kind definition.InlineOpaque
        |> OwnershipObligations.copyShape definition.MoveOnlyRoot definition.MustDropRoot (storedMembers definition)

    /// The write-authority shape of a MIR definition (OwnershipObligations.carriesWriteAuthority).
    let writeAuthorityShape (definition: MirTypeDefinition) =
        ownershipRepresentation definition.Kind definition.InlineOpaque
        |> OwnershipObligations.writeAuthorityShape definition.Kind.IsMirCallable (storedMembers definition)

    /// The cleanup (MustDrop) shape of a MIR definition.
    let cleanupShape (definition: MirTypeDefinition) =
        ownershipRepresentation definition.Kind definition.InlineOpaque
        |> OwnershipObligations.cleanupShape definition.MustDropRoot (storedMembers definition)

    /// The owned-disposition shape of a MIR definition: MustDrop or a storage owner's
    /// StorageReclaim (HirTypeDefinition.ownedDispositionShape).
    let ownedDispositionShape (definition: MirTypeDefinition) =
        ownershipRepresentation definition.Kind definition.InlineOpaque
        |> OwnershipObligations.ownedDispositionShape definition.MustDropRoot (storedMembers definition)

    // MustDrop over the boundary catalog; a type without a shape (a type parameter) has
    // no obligation here: its obligation is checked at instantiation, as in the binder.
    let requiresCleanup (builtins: BuiltinTypes) (facts: MirBoundaryTypeFacts) typeId =
        OwnershipObligations.requiresCleanup
            UnknownHasNoCleanup
            (OwnershipObligations.isCopyScalar builtins)
            (fun typeId ->
                match boundaryDefinition facts typeId with
                | Some definition -> Some(cleanupShape definition)
                | None ->
                    Map.tryFind typeId facts.FixedArrays
                    |> Option.map (fun array ->
                        OwnershipObligations.fixedArrayCleanupShape array.Length array.ElementTypeId))
            typeId

    let validIntrinsicCleanup (typeDefinitions: Map<TypeId, MirTypeDefinition>) owner operation =
        match Map.tryFind owner typeDefinitions, operation with
        | Some { Kind = MirList _ }, MirListDischargeRemaining
        | Some { Kind = MirOwnedArray _ }, MirListDischargeRemaining
        | Some { Kind = MirSmallList _ }, MirSmallListDischargeRemaining
        | Some { Kind = MirShared _ }, MirSharedRelease
        | Some { Kind = MirWeak _ }, MirWeakRelease -> true
        | Some { Kind = MirSmallListIterator _ }, MirSmallListDischargeRemaining -> true
        | _ -> false

    let dominates (facts: MirFunctionFacts) source target =
        facts.ReachableBlocks.Contains source
        && facts.ReachableBlocks.Contains target
        && facts.Dominates source target



    // `copyBound` is the proven Copy bound of the checked context (decision GC4); every
    // other type parameter has no shape and is not Copy. A monomorphic body has
    // no proven parameter bounds.
    let isDispositionCopyTypeUnder
        (builtins: BuiltinTypes)
        (definitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (copyBound: CopyBounds<TypeId>)
        typeId
        =
        OwnershipObligations.isDispositionCopy
            copyBound
            (OwnershipObligations.isCopyScalar builtins)
            (fun typeId ->
                match Map.tryFind typeId definitions with
                | Some definition -> Some(copyShape definition)
                | None ->
                    Map.tryFind typeId fixedArrays
                    |> Option.map (fun array ->
                        OwnershipObligations.fixedArrayCopyShape array.Length array.ElementTypeId))
            typeId

    // Only a complete root return is reusable. The owning walk still starts with
    // fresh cycle tables and node/edge limits on every miss; a cached suffix must
    // never shorten a different root's capacity accounting or cycle reasoning.
    let private completeRootQueries (query: TypeId -> bool) =
        let answers = Dictionary<TypeId, bool>()

        fun root ->
            match answers.TryGetValue root with
            | true, answer -> answer
            | false, _ ->
                let answer = query root
                answers.Add(root, answer)
                answer

    let private concreteCopyBound: CopyBounds<TypeId> = CopyBounds.concrete

    // Concrete catalog roots have no parameter proofs. Keep construction of that
    // context here with the ordinary Copy queries and the complete-root cache.
    let concreteCopyQuery builtins definitions fixedArrays =
        completeRootQueries (isDispositionCopyTypeUnder builtins definitions fixedArrays concreteCopyBound)

    let copyQueries builtins definitions fixedArrays copyBound =

        let bound =
            completeRootQueries (isDispositionCopyTypeUnder builtins definitions fixedArrays copyBound)

        { Bound = bound
          Concrete =
            if copyBound = concreteCopyBound then
                bound
            else
                concreteCopyQuery builtins definitions fixedArrays }

    let cleanupQuery builtins boundaryTypes =
        completeRootQueries (requiresCleanup builtins boundaryTypes)

    // The one definition of a place a Change argument or a mutator receiver may name:
    // a mutable local, a field of such a place, any field reached through a MutView,
    // the payload read of a MutView address (the checked element or field-of-element
    // carrier) and a mutable-span view of such a place. Value and flow verification
    // both call it (BA4).
    let rec mutablePlace
        (definitions: Map<TypeId, MirTypeDefinition>)
        (mutableLocals: Set<LocalId>)
        (candidate: MirValue)
        =
        match candidate.Kind with
        | MirLoadLocal local -> mutableLocals.Contains local
        | MirField(receiver, _) ->
            match Map.tryFind receiver.Type definitions |> Option.map _.Kind with
            | Some(MirMutView _) -> true
            | Some(MirView _) -> false
            | _ -> mutablePlace definitions mutableLocals receiver
        | MirUnary(MirViewRead, operand) ->
            Map.tryFind operand.Type definitions
            |> Option.exists (fun definition -> definition.Kind = MirMutView candidate.Type)
        | MirUnary((MirFixedArrayAsMutableSpan | MirListAsMutableSpan | MirSmallListAsMutableSpan), operand) ->
            mutablePlace definitions mutableLocals operand
        | _ -> false

    // A Change argument names a mutable place or a scoped callable value.
    let mutablePlaceOrScopedCallable
        (definitions: Map<TypeId, MirTypeDefinition>)
        (mutableLocals: Set<LocalId>)
        (candidate: MirValue)
        =
        mutablePlace definitions mutableLocals candidate
        || (match candidate.Kind, Map.tryFind candidate.Type definitions with
            | (MirClosedThunk _ | MirFunctionAddress _), Some { Kind = MirCallable contract } -> contract.Scoped
            | _ -> false)

    let singleFieldRoot (definitions: Map<TypeId, MirTypeDefinition>) isCopy (value: MirValue) =
        let rec rootAndPath (candidate: MirValue) =
            match candidate.Kind with
            | MirLoadLocal owner -> Some(owner, candidate.Type, [])
            | MirField(receiver, field) ->
                rootAndPath receiver
                |> Option.map (fun (owner, ownerType, path) -> owner, ownerType, path @ [ Choice1Of2 field ])
            | MirCasePayload(receiver, caseId, field, _) ->
                rootAndPath receiver
                |> Option.map (fun (owner, ownerType, path) -> owner, ownerType, path @ [ Choice2Of2(caseId, field) ])
            | _ -> None

        let rec validProjection ownerType path =
            match path, Map.tryFind ownerType definitions with
            | Choice1Of2 field :: tail, Some definition ->
                definition.Fields
                |> List.tryFind (fun candidate -> candidate.FieldId = field)
                |> Option.exists (fun selected ->
                    definition.Fields
                    |> List.filter (fun candidate -> candidate.FieldId <> field)
                    |> List.forall (fun candidate -> isCopy candidate.Type)
                    && (tail.IsEmpty || validProjection selected.Type tail))
            | Choice2Of2(caseId, field) :: tail, Some definition ->
                definition.Cases
                |> List.tryFind (fun candidate -> candidate.CaseId = caseId)
                |> Option.exists (fun selectedCase ->
                    selectedCase.Fields
                    |> List.tryFind (fun candidate -> candidate.FieldId = field)
                    |> Option.exists (fun selected ->
                        selectedCase.Fields
                        |> List.filter (fun candidate -> candidate.FieldId <> field)
                        |> List.forall (fun candidate -> isCopy candidate.Type)
                        && (tail.IsEmpty || validProjection selected.Type tail)))
            | _ -> false

        match rootAndPath value with
        | Some(owner, ownerType, path) when not path.IsEmpty && validProjection ownerType path -> Some owner
        | _ -> None

    /// A view or span descriptor, shared or mutable: the builtin kinds that borrow
    /// their referent by construction.
    let isViewDescriptor (kind: MirTypeKind) =
        match kind with
        | MirView _
        | MirMutView _
        | MirSpan _
        | MirMutableSpan _ -> true
        | _ -> false

    // The types whose values can hold a value of a root type: through fields, cases,
    // opaque representations, fixed-array elements and the payloads `payloadsOf`
    // names for a type kind.
    // `heldRoot` names the roots that have no definition (a type parameter): a definition or
    // a fixed array holding one directly is a root too. A fixed array has no definition, so
    // `isRoot` never reads it (C1, rev-gates-2 F6: `[T; N]` over a type parameter).
    let private typesHoldingWith
        (payloadsOf: MirTypeKind -> TypeId list)
        (checkWork: unit -> unit)
        (definitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (heldRoot: TypeId -> bool)
        (isRoot: MirTypeDefinition -> seq<TypeId> -> bool)
        =
        let typeIds = Seq.append definitions.Keys fixedArrays.Keys

        let children typeId =
            seq {
                checkWork ()

                match Map.tryFind typeId definitions with
                | Some { Kind = MirOpaque representation
                         InlineOpaque = false } -> yield representation
                | Some({ Kind = MirOpaque _
                         InlineOpaque = true } as definition) -> yield! definition.Fields |> List.map _.Type
                | Some definition ->
                    yield! payloadsOf definition.Kind

                    for field in definition.Fields do
                        checkWork ()
                        yield field.Type

                    for case in definition.Cases do
                        checkWork ()

                        for field in case.Fields do
                            checkWork ()
                            yield field.Type
                | None when
                    fixedArrays.ContainsKey typeId
                    && not (ConstantExtent.isZero fixedArrays[typeId].Length)
                    ->
                    yield fixedArrays[typeId].ElementTypeId
                | None -> ()
            }

        SemanticTypeGraph.typesReachingWithWork
            checkWork
            typeIds
            children
            (Seq.append
                (definitions
                 |> Seq.choose (fun entry ->
                     checkWork ()

                     if isRoot entry.Value (children entry.Key) then
                         Some entry.Key
                     else
                         None))
                (fixedArrays.Keys
                 |> Seq.filter (fun typeId ->
                     checkWork ()
                     children typeId |> Seq.exists heldRoot)))

    let private typesHolding payloadsOf checkWork definitions fixedArrays isRoot =
        typesHoldingWith payloadsOf checkWork definitions fixedArrays (fun _ -> false) isRoot

    // The payloads through which a value holds other values: aggregate elements,
    // collections, views, and single-value owners and claims (Box, Shared, Weak,
    // Atomic). A payload keeps the loans of what it holds for as long as its owner or
    // a claim to it lives (CARRIED-LOAN-CONTAINERS-001), so borrow-carrying and
    // callable-holding types follow the same list. Raw memory is outside the checker
    // (its provenance is the obligation of the unsafe code that reads it), and an
    // erased interface value hides what it holds: erased values exist only as scoped
    // Look arguments, whose packed value's loans the caller already carries.
    let private heldPayloads =
        function
        | MirTuple elements -> elements
        | MirView payload
        | MirMutView payload
        | MirSpan payload
        | MirMutableSpan payload
        | MirList payload
        | MirSmallList(payload, _, _)
        | MirSmallListIterator payload
        | MirOwnedArray payload
        | MirBox payload
        | MirShared payload
        | MirWeak payload
        | MirAtomic payload -> [ payload ]
        | MirStruct
        | MirViewStruct
        | MirEnum
        | MirFlagsEnum
        | MirUnion
        | MirFailureSet _
        | MirOpaque _
        | MirErasedInterface _
        | MirRawPointer _
        | MirCFunctionPointer _
        | MirCallable _ -> []

    /// The result types whose values have allocator-backed storage, including types
    /// that hold an owner or claim to one. This graph is separate from
    /// `storageReachableTypes`, whose narrower roots define storage-reclaim behavior.
    let allocationBackedTypes
        (checkWork: unit -> unit)
        (definitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        =
        typesHolding heldPayloads checkWork definitions fixedArrays (fun definition _ ->
            checkWork ()

            match definition.Kind with
            | MirBox _
            | MirList _
            | MirOwnedArray _
            | MirShared _
            | MirWeak _ -> true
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
            | MirAtomic _
            | MirRawPointer _
            | MirCFunctionPointer _
            | MirCallable _ -> false)

    /// The types whose values can carry a borrow: views, view structs, StringView, and
    /// every type whose fields, cases or held payloads can hold one. With
    /// `includeRawPointers`, also the types that hold a raw pointer (the boundary's
    /// backing view of raw memory) through fields, cases, fixed arrays or an owned
    /// array; a raw pointer's provenance is otherwise the unsafe code's obligation, so
    /// collections, owners and claims do not make their holders carry it.
    let borrowReachableTypes
        includeRawPointers
        (checkWork: unit -> unit)
        (builtins: BuiltinTypes)
        (definitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        =
        let views =
            typesHolding heldPayloads checkWork definitions fixedArrays (fun definition children ->
                definition.Kind = MirViewStruct
                || isViewDescriptor definition.Kind
                || (children |> Seq.contains builtins.StringView))

        if includeRawPointers then
            let rawPayloads =
                function
                | MirOwnedArray payload -> [ payload ]
                | _ -> []

            typesHolding rawPayloads checkWork definitions fixedArrays (fun definition _ ->
                match definition.Kind with
                | MirRawPointer((ReadPointer | MutablePointer | NullableReadPointer | NullableMutablePointer), _) ->
                    true
                | _ -> false)
            |> Set.union views
        else
            views

    /// The types whose values can hold a callable, and with it a closure's capture
    /// dependencies (BA2): callables and every aggregate, container or view whose
    /// fields or payload can hold one.
    let callableReachableTypes
        (checkWork: unit -> unit)
        (definitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        =
        typesHolding heldPayloads checkWork definitions fixedArrays (fun definition _ ->
            match definition.Kind with
            | MirCallable _ -> true
            | _ -> false)

    /// The types whose values can hold a write token (a MutView or MutableSpan: a mutable
    /// borrow view) or a callable, whose captures can (BP-R211's derived-write sites): every
    /// aggregate, container or view holding one. An opaque type is read through its
    /// representation, an inline one through its fields, as every catalog type here is
    /// (BP-R262c), so a token-free opaque (`StringBuilder: List[u8]`) holds none; one whose
    /// representation has no definition here may hold one (fail closed): a foreign handle, a
    /// type parameter, and also a builtin scalar or unit representation (`opaque X: usize`, a
    /// C scalar, an Allocator, a semicolon-only opaque), since builtin scalars have no
    /// MirTypeDefinition. That costs precision only.
    let writeTokenHolderTypes
        (checkWork: unit -> unit)
        (definitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        =
        typesHolding heldPayloads checkWork definitions fixedArrays (fun definition _ ->
            MirParameterPassing.writeTokenDefinition definition
            || match definition.Kind with
               | MirCallable _ -> true
               | MirOpaque representation when not definition.InlineOpaque ->
                   not (definitions.ContainsKey representation || fixedArrays.ContainsKey representation)
               | _ -> false)

    /// The types whose values may hold a view of a value of `target` (a view, span or mutable
    /// span over it), through fields, cases, fixed-array elements and held payloads. Fail
    /// closed: an opaque, raw memory, a C function pointer, a callable, an erased interface
    /// and a type parameter (`typeParameter`) may hold anything (BA16b,
    /// BorrowAccesses.tokenOverwriteKills).
    let viewHoldingTypes
        (checkWork: unit -> unit)
        (definitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (typeParameter: TypeId -> bool)
        (target: TypeId)
        =
        typesHoldingWith heldPayloads checkWork definitions fixedArrays typeParameter (fun definition children ->
            Seq.exists typeParameter children
            || match definition.Kind with
               | MirView payload
               | MirMutView payload
               | MirSpan payload
               | MirMutableSpan payload -> payload = target
               | MirOpaque _
               | MirErasedInterface _
               | MirRawPointer _
               | MirCFunctionPointer _
               | MirCallable _ -> true
               | MirStruct
               | MirViewStruct
               | MirEnum
               | MirFlagsEnum
               | MirUnion
               | MirFailureSet _
               | MirTuple _
               | MirBox _
               | MirList _
               | MirSmallList _
               | MirSmallListIterator _
               | MirOwnedArray _
               | MirShared _
               | MirWeak _
               | MirAtomic _ -> false)

    /// The types through whose values a write can reach storage that other values also
    /// reach: mutable views, shared and weak claims, atomics and raw pointers, and every
    /// aggregate, container or view holding one (MirClosureEnvironments loses track of a
    /// closure written through one).
    let indirectWriteTypes
        (checkWork: unit -> unit)
        (definitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        =
        typesHolding heldPayloads checkWork definitions fixedArrays (fun definition _ ->
            match definition.Kind with
            | MirMutView _
            | MirMutableSpan _
            | MirShared _
            | MirWeak _
            | MirAtomic _
            | MirRawPointer _ -> true
            | MirTuple _
            | MirView _
            | MirSpan _
            | MirList _
            | MirSmallList _
            | MirSmallListIterator _
            | MirOwnedArray _
            | MirBox _
            | MirStruct
            | MirViewStruct
            | MirEnum
            | MirFlagsEnum
            | MirUnion
            | MirFailureSet _
            | MirOpaque _
            | MirErasedInterface _
            | MirCFunctionPointer _
            | MirCallable _ -> false)

    /// The types whose values can hold a callable (and with it a closure's capture
    /// dependencies) or a value of a type parameter, which may carry a borrow once
    /// substituted: what a retention (BA8) can keep beside the borrow-carrying types.
    let retentionHolderTypes
        (checkWork: unit -> unit)
        (definitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (typeParameters: Set<TypeId>)
        =
        typesHoldingWith
            heldPayloads
            checkWork
            definitions
            fixedArrays
            typeParameters.Contains
            (fun definition children ->
                (match definition.Kind with
                 | MirCallable _ -> true
                 | _ -> false)
                || children |> Seq.exists typeParameters.Contains)
        |> Set.union typeParameters

    /// The types whose values can hold a value of one of `roots` (a type parameter, the
    /// Allocator) or of an erased interface, whose implementation is not known by type:
    /// the roots and every aggregate, container or view holding one. A write token's
    /// referent of such a type can hold whatever its contents may be (BorrowIssue
    /// writeTokenRetentions reads it as able to hold everything, fail closed).
    let typesHoldingAny
        (checkWork: unit -> unit)
        (definitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (roots: Set<TypeId>)
        =
        typesHoldingWith heldPayloads checkWork definitions fixedArrays roots.Contains (fun definition children ->
            (match definition.Kind with
             | MirErasedInterface _ -> true
             | MirBox _
             | MirList _
             | MirOwnedArray _
             | MirShared _
             | MirWeak _
             | MirStruct
             | MirViewStruct
             | MirEnum
             | MirFlagsEnum
             | MirUnion
             | MirFailureSet _
             | MirTuple _
             | MirOpaque _
             | MirView _
             | MirMutView _
             | MirSpan _
             | MirMutableSpan _
             | MirSmallList _
             | MirSmallListIterator _
             | MirAtomic _
             | MirRawPointer _
             | MirCFunctionPointer _
             | MirCallable _ -> false)
            || children |> Seq.exists roots.Contains)
        |> Set.union roots

    /// The types whose values can hold a value of one callable type: a call whose
    /// result type is not among them cannot return a closure of that type.
    let typesHoldingCallable
        (checkWork: unit -> unit)
        (definitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (callableType: TypeId)
        =
        typesHolding heldPayloads checkWork definitions fixedArrays (fun definition _ ->
            definition.TypeId = callableType)

    /// CallableContract.callerRelations with the EL1 classifier of one verification's catalogs.
    /// `isParameter` names the type parameters whose borrows are not known yet (a template
    /// body's, for the summary scheduler): a callable input of such a type leaves the call's
    /// reading undetermined instead of reading it as holding no view.
    let callableCallRelationsFor
        (builtins: BuiltinTypes)
        (isParameter: TypeId -> bool)
        (definitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        =
        CallableContract.callerRelations (
            MirParameterPassing.borrowClassifier builtins.StringView isParameter definitions fixedArrays
        )

    /// A slot's relations at one conformance, read over its member's types (BA11,
    /// BorrowClassifier.instantiatedSlotReading): conformance admission and every caller
    /// through the slot read this one function.
    let slotCallRelationsFor
        (builtins: BuiltinTypes)
        (isParameter: TypeId -> bool)
        (definitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        =
        BorrowClassifier.instantiatedSlotReading (
            MirParameterPassing.borrowClassifier builtins.StringView isParameter definitions fixedArrays
        )

    // How callers pass one MIR boundary's inputs, in argument order; BA1's transfer
    // sources (BoundarySignature.isTransferSource) are read from these.
    let functionSignature (function': MirFunction) =
        BoundarySignature.create function'.HasReceiver None (function'.Parameters |> List.map _.Mode)

    let importedSignature (function': MirImportedFunction) =
        BoundarySignature.create function'.HasReceiver None function'.ParameterModes

    let interfaceMethodSignature (method': MirInterfaceMethod) =
        BoundarySignature.create method'.HasReceiver None method'.ParameterModes

    /// A callable call whose callable value is argument zero, in the callable's own
    /// coordinates: the environment is that argument.
    let callableReceiverSignature (contract: CallableContract) =
        BoundarySignature.create true (Some contract.Invocation) (contract.Invocation :: contract.ParameterModes)

    /// A callable call in the coordinates of RelationDescriptor.environmentAsFirstParameter.
    let callableArgumentSignature (contract: CallableContract) =
        BoundarySignature.create false (Some contract.Invocation) contract.ParameterModes
        |> BoundarySignature.environmentAsFirstParameter

    type ExactConformanceSelection =
        | NoExactConformance
        | AmbiguousExactConformance
        | ExactConformance of MirConformance * Map<TypeId, TypeId>

    let private createConformanceIndex (conformances: MirConformance list) =
        conformances
        |> List.groupBy (fun row -> row.InterfaceId, row.InterfaceArguments.Length)
        |> List.map (fun (key, rows) ->
            key,
            rows
            |> List.map (fun row -> row, lazy (row.Parameters |> List.map _.TypeId |> Set.ofList)))
        |> Map.ofList
        |> fun index -> MirConformanceIndex(conformances, index)

    // SCC boundaries and adjacent phases often retain the same raw list while
    // their other catalogs change. Share only this immutable index, including
    // ordered duplicate rows; selection still reads current catalogs and charges
    // every match. Weak keys release obsolete lists even though the value owns
    // its original rows. Rebuilt or reordered lists receive independent indexes.
    let private conformanceIndexes =
        ConditionalWeakTable<MirConformance list, MirConformanceIndex>()

    let private createConformanceIndexCallback =
        ConditionalWeakTable<MirConformance list, MirConformanceIndex>.CreateValueCallback(createConformanceIndex)

    let conformanceIndex conformances =
        conformanceIndexes.GetValue(conformances, createConformanceIndexCallback)

    let conformanceRows (MirConformanceIndex(rows, _)) = rows

    // The child type pairs two structurally matching types expose to conformance
    // matching: constructor or application arguments, tuple elements, callable
    // signatures and fixed-array elements. None: the heads differ.
    let private conformanceChildPairs
        (constructors: Map<TypeId, MirTypeConstructor>)
        (typeApplications: Map<TypeId, MirTypeApplication>)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        expected
        found
        =
        match
            Map.tryFind expected constructors,
            Map.tryFind found constructors,
            Map.tryFind expected typeApplications,
            Map.tryFind found typeApplications
        with
        | Some left, Some right, _, _ when
            left.TemplateTypeId = right.TemplateTypeId
            && left.Arguments.Length = right.Arguments.Length
            ->
            List.zip left.Arguments right.Arguments
            |> List.map (function
                | Some left, Some right -> Some(left, right)
                | None, None -> None
                | _ -> Some(expected, found))
            |> fun pairs ->
                if pairs |> List.exists ((=) (Some(expected, found))) then
                    None
                else
                    pairs |> List.choose id |> Some
        | _, _, Some left, Some right when
            left.TemplateTypeId = right.TemplateTypeId
            && left.Arguments.Length = right.Arguments.Length
            ->
            Some(List.zip left.Arguments right.Arguments)
        | _ ->
            match Map.tryFind expected typeDefinitions, Map.tryFind found typeDefinitions with
            | Some { Kind = MirTuple left }, Some { Kind = MirTuple right } when left.Length = right.Length ->
                Some(List.zip left right)
            | Some { Kind = MirCallable left }, Some { Kind = MirCallable right } when
                left.UnsafeCallerObligation = right.UnsafeCallerObligation
                && left.Scoped = right.Scoped
                && left.Escaping = right.Escaping
                && left.MustDrop = right.MustDrop
                && left.NoAlloc = right.NoAlloc
                && left.NonBlocking = right.NonBlocking
                && left.Effects = right.Effects
                && left.Blocking = right.Blocking
                && left.NoPanic = right.NoPanic
                && left.NoTrap = right.NoTrap
                && left.Invocation = right.Invocation
                && left.ParameterModes = right.ParameterModes
                && left.Execution = right.Execution
                && left.ParameterTypes.Length = right.ParameterTypes.Length
                && left.FailureType.IsSome = right.FailureType.IsSome
                ->
                Some(
                    (left.ResultType, right.ResultType)
                    :: (List.zip left.ParameterTypes right.ParameterTypes)
                    @ (List.zip (left.FailureType |> Option.toList) (right.FailureType |> Option.toList))
                )
            | _ ->
                match Map.tryFind expected fixedArrays, Map.tryFind found fixedArrays with
                | Some left, Some right when left.Length = right.Length ->
                    Some [ left.ElementTypeId, right.ElementTypeId ]
                | _ -> None

    let private conformanceQuery
        (constructors: Map<TypeId, MirTypeConstructor>)
        (typeApplications: Map<TypeId, MirTypeApplication>)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (MirConformanceIndex(_, conformances))
        available
        (substitute: Map<TypeId, TypeId> -> TypeId -> TypeId)
        =
        let mutable matchingWork = 0
        let prerequisiteWitnesses = HashSet<ConformanceId>()

        let chargeMatch () =
            matchingWork <- matchingWork + 1

            if matchingWork > 1048576 then
                invalidOp "BND001 MIR conformance matching exceeds the admitted work budget"

        let matchChildren =
            conformanceChildPairs constructors typeApplications typeDefinitions fixedArrays

        let candidates interfaceId arity =
            Map.tryFind (interfaceId, arity) conformances |> Option.defaultValue []

        let matchConformance
            actual
            (interfaceArguments: TypeId list)
            (conformance: MirConformance, parameters: Lazy<Set<TypeId>>)
            =
            let parameters = parameters.Value

            SemanticTypeGraph.tryMatchPairs
                chargeMatch
                parameters
                matchChildren
                ((conformance.TargetTypeId, actual)
                 :: List.zip conformance.InterfaceArguments interfaceArguments)
            |> Option.filter (fun bindings ->
                parameters |> Set.forall (fun parameter -> Map.containsKey parameter bindings))

        let requirements bindings (constraints: MirConstraint list) =
            constraints
            |> List.map (fun value ->
                substitute bindings value.Subject, value.InterfaceId, value.Arguments |> List.map (substitute bindings))

        let prerequisitesSatisfied bindings constraints =
            let candidates (subject, requiredInterface, arguments: TypeId list) =
                candidates requiredInterface arguments.Length
                |> List.choose (fun (candidate, parameters) ->
                    matchConformance subject arguments (candidate, parameters)
                    |> Option.map (fun bindings ->
                        prerequisiteWitnesses.Add candidate.ConformanceId |> ignore

                        candidate.ConformanceId,
                        candidate.ParentConformanceId,
                        requirements bindings candidate.Constraints))

            // MustDrop is a permission every subject satisfies (decision BF-G3),
            // exactly as the binder's TypeNormalization proof admits it.
            Specialization.provesPrerequisites
                (fun ((_, interfaceId, arguments) as requirement) ->
                    GenericBounds.isMustDropRow interfaceId arguments
                    || List.contains requirement available)
                candidates
                (requirements bindings constraints)

        let select actual interfaceId (interfaceArguments: TypeId list) =
            let matching =
                candidates interfaceId interfaceArguments.Length
                |> List.choose (fun (conformance, parameters) ->
                    matchConformance actual interfaceArguments (conformance, parameters)
                    |> Option.filter (fun bindings ->
                        // Dispatch may use a previously admitted exact head;
                        // prerequisite verification always calls proves below.
                        conformance.TargetTypeId = actual
                        || available.IsEmpty
                        || prerequisitesSatisfied bindings conformance.Constraints)
                    |> Option.map (fun bindings -> conformance, bindings))

            let matchingById =
                matching
                |> List.map (fun (conformance, bindings) -> conformance.ConformanceId, (conformance, bindings))
                |> Map.ofList

            match matching with
            | [] -> NoExactConformance
            | _ ->
                Specialization.selectMostSpecific
                    (fun conformanceId ->
                        Map.tryFind conformanceId matchingById
                        |> Option.bind (fst >> _.ParentConformanceId))
                    (matchingById |> Map.keys |> Seq.toList)
                |> Option.bind (fun conformanceId -> Map.tryFind conformanceId matchingById)
                |> Option.map ExactConformance
                |> Option.defaultValue AmbiguousExactConformance

        select, prerequisitesSatisfied, (fun () -> Set.ofSeq prerequisiteWitnesses)

    let selectExactConformanceWithConstraints
        constructors
        applications
        definitions
        arrays
        conformances
        available
        actual
        interfaceId
        arguments
        =
        let select, _, _ =
            conformanceQuery constructors applications definitions arrays conformances available (fun bindings typeId ->
                Map.tryFind typeId bindings |> Option.defaultValue typeId)

        select actual interfaceId arguments

    // Instantiation retains the raw producers visited by the same strict proof.
    // Its final verifier still checks proof success; retaining rows is no proof.
    let conformancePrerequisiteDependencies
        constructors
        applications
        definitions
        arrays
        conformances
        (available: MirConstraint list)
        substitute
        (required: MirConstraint list)
        =
        let available =
            available
            |> List.map (fun value -> value.Subject, value.InterfaceId, value.Arguments)

        let _, proves, witnesses =
            conformanceQuery constructors applications definitions arrays conformances available substitute

        proves Map.empty required |> ignore
        witnesses ()

    let selectExactConformance
        constructors
        typeApplications
        typeDefinitions
        fixedArrays
        conformances
        actual
        interfaceId
        interfaceArguments
        =
        selectExactConformanceWithConstraints
            constructors
            typeApplications
            typeDefinitions
            fixedArrays
            conformances
            []
            actual
            interfaceId
            interfaceArguments

    // The panic seed of a runtime index or subrange: the operations the canonical table
    // classifies CheckedIndex (checked arithmetic reaches MIR as checked terminators).
    let rec valueHasCheckedIndex arrayLength (value: MirValue) =
        let many values =
            values |> List.exists (valueHasCheckedIndex arrayLength)

        match value.Kind with
        | MirBinary _ when MirOperation.valueEffect arrayLength value.Kind = Some PrimitiveEffect.CheckedIndex -> true
        | MirCall(_, values)
        | MirInterfaceCall(_, _, _, values, _)
        | MirSumCase(_, _, values) -> many values
        | MirTransfer(_, _, nested)
        | MirOpaquePack(_, nested)
        | MirErasedPack(_, _, nested)
        | MirPass(_, _, _, _, nested)
        | MirUnary(_, nested)
        | MirField(nested, _)
        | MirCaseTest(nested, _)
        | MirCasePayload(nested, _, _, _) -> valueHasCheckedIndex arrayLength nested
        | MirBinary(left, _, right) -> valueHasCheckedIndex arrayLength left || valueHasCheckedIndex arrayLength right
        | MirProduct(_, fields) -> fields |> List.exists (snd >> valueHasCheckedIndex arrayLength)
        | MirFixedArrayValue values -> many values
        | MirFixedArrayRepeat(value, _) -> valueHasCheckedIndex arrayLength value
        | _ -> false

    // Lowering gives every binary operation that may panic a checked terminator; the set is
    // the canonical table's (BA4), not a list of its own.
    let requiresCheckedTerminator operation =
        MirOperation.binaryEffect operation |> PrimitiveEffect.mayPanic

    let checkedPredecessorValue (blocks: Map<BlockId, MirBlock>) (value: MirValue) =
        match value.Kind with
        | MirInvokeSuccess predecessor ->
            Map.tryFind predecessor blocks
            |> Option.bind (fun block ->
                match block.Terminator with
                | Some(MirCheckedBinary(left, operation, right, resultType, _, _)) when
                    resultType = value.Type && requiresCheckedTerminator operation
                    ->
                    Some
                        { Kind = MirBinary(left, operation, right)
                          Type = resultType }
                | Some(MirCheckedBinaryFailure(left, operation, right, resultType, _, _, _, _, _, _, _)) when
                    resultType = value.Type && operation = MirMutableSpanGetDisjointMut
                    ->
                    Some
                        { Kind = MirBinary(left, operation, right)
                          Type = resultType }
                | Some(MirCheckedRefCount(operation, operand, resultType, _, _)) when resultType = value.Type ->
                    Some
                        { Kind = MirUnary(operation, operand)
                          Type = resultType }
                | _ -> None)
        | _ -> None

    // Whether `value` is a fixed-array element address: a View or MutView result of a
    // fixed-array index (checked or panic-free). A Copy element read (`let b = a[i]`) is a
    // copy in its own storage, which a view of it borrows; it is no address.
    let isElementAddress
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (blocks: Map<BlockId, MirBlock>)
        (value: MirValue)
        =
        let view =
            match Map.tryFind value.Type typeDefinitions |> Option.map _.Kind with
            | Some(MirView _ | MirMutView _) -> true
            | _ -> false

        view
        && (match (checkedPredecessorValue blocks value |> Option.defaultValue value).Kind with
            | MirBinary(_, operation, _) -> operation = MirFixedArrayIndex
            | MirUnary _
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
            | MirTransfer _
            | MirPass _
            | MirCall _
            | MirCallableCall _
            | MirClosedThunk _
            | MirInterfaceCall _
            | MirOpaquePack _
            | MirErasedPack _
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
            | MirScratchAllocator _ -> false)

    // The immutable locals that hold an element address (isElementAddress): lowering a
    // nested index (`a[1][j]`) initializes one with the inner element's address and indexes
    // through it. A place rooted at one names the viewed array's storage, not the local's
    // own, so the relation inference and the export scan read through it to its initializer.
    let elementAddressLocals
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (blocks: Map<BlockId, MirBlock>)
        (function': MirFunction)
        =
        let instructions = function'.Blocks |> List.collect _.Instructions

        let immutable =
            instructions
            |> List.choose MirInstruction.declaration
            |> List.choose (fun (local, mutable', _) -> if mutable' then None else Some local)
            |> Set.ofList

        let writes =
            instructions
            |> List.choose MirInstruction.writtenLocal
            |> List.countBy id
            |> Map.ofList

        instructions
        |> List.choose MirInstruction.wholeDefinition
        |> List.filter (fun (local, value) ->
            Map.tryFind local writes = Some 1
            && immutable.Contains local
            && isElementAddress typeDefinitions blocks value)
        |> Map.ofList

    // The array whose storage a fixed-array element lives in: for an index (`a[1]`), a field
    // or view read or Look pass of one (`a[1].Z`), or an element-address local (`initializer` names a
    // local's one immutable initializer; only an element address counts), the outermost
    // indexed array, so a nested index (`a[i][j]`) names `a`. An array is one borrowed path
    // (publicPath): whatever the index, the element names the array's whole place. Every
    // other form names no element.
    let rec elementStorage
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (blocks: Map<BlockId, MirBlock>)
        (initializer: LocalId -> MirValue option)
        (value: MirValue)
        =
        let storage = elementStorage typeDefinitions blocks initializer

        match (checkedPredecessorValue blocks value |> Option.defaultValue value).Kind with
        | MirBinary(array, MirFixedArrayIndex, _) -> Some(storage array |> Option.defaultValue array)
        | MirField(receiver, _)
        | MirUnary(MirViewRead, receiver)
        | MirPass(_, Look, _, _, receiver) -> storage receiver
        | MirLoadLocal local ->
            initializer local
            |> Option.filter (isElementAddress typeDefinitions blocks)
            |> Option.bind storage
        | MirUnary _
        | MirBinary _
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
        | MirAtomicOperation _
        | MirIntegerNamed _
        | MirFloatOperation _
        | MirStructuredCallbackScope _
        | MirProduct _
        | MirFixedArrayValue _
        | MirFixedArrayRepeat _
        | MirSumCase _
        | MirCaseTest _
        | MirCasePayload _
        | MirInvokeSuccess _
        | MirInvokeFailure _
        | MirAwait _
        | MirScratchAllocator _ -> None

    // The value a projection chain reads part of (BP-R265), with the fields it selects from
    // that root, root first: a field read selects its field; a view read or a Look pass
    // reads its receiver whole. The chain ends at the first value that is none of them. A
    // projection's borrowed sources are a subset of that root's. The one projection reading
    // lentArgumentStorage and the store-retention check (BorrowForwarding.storesBorrowedResult)
    // share.
    let projectionChain (value: MirValue) =
        let rec walk fields (value: MirValue) =
            match value.Kind with
            | MirField(receiver, field) -> walk (field :: fields) receiver
            | MirUnary(MirViewRead, receiver)
            | MirPass(_, Look, _, _, receiver) -> walk fields receiver
            | MirLoadLocal _
            | MirUnary _
            | MirBinary _
            | MirInvokeSuccess _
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
            | MirAtomicOperation _
            | MirIntegerNamed _
            | MirFloatOperation _
            | MirStructuredCallbackScope _
            | MirProduct _
            | MirFixedArrayValue _
            | MirFixedArrayRepeat _
            | MirSumCase _
            | MirCaseTest _
            | MirCasePayload _
            | MirInvokeFailure _
            | MirAwait _
            | MirScratchAllocator _ -> value, fields

        walk [] value

    let projectionRoot (value: MirValue) = fst (projectionChain value)

    // The storage a lent Look argument names (BP-R253): the one owner every consumer of an
    // argument's place reads (call boundaries, relation inference, store retention, token
    // stores). A Look pass of an indexed element (`Items(arr[i].L)`, BP-R243) reads through
    // the element's shared view: a field or view-read chain over a View-typed fixed-array
    // index result, directly or through an element-address local of a shared view type. It
    // borrows the array's place, as the in-place `arr[i].L.A.AsSpan()` does
    // (elementStorage): its index is not evaluated here, so it names the whole array. Every
    // other argument names none, and its consumer reads the argument's own place. `value`
    // is the argument or its Look pass.
    let lentArgumentStorage
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (blocks: Map<BlockId, MirBlock>)
        (initializer: LocalId -> MirValue option)
        (value: MirValue)
        =
        let sharedView (value: MirValue) =
            match Map.tryFind value.Type typeDefinitions |> Option.map _.Kind with
            | Some(MirView _) -> true
            | _ -> false

        let lent (value: MirValue) =
            match value.Kind with
            | MirLoadLocal local ->
                sharedView value
                && initializer local |> Option.exists (isElementAddress typeDefinitions blocks)
            | MirUnary _
            | MirBinary _
            | MirInvokeSuccess _ -> sharedView value && isElementAddress typeDefinitions blocks value
            | MirField _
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
            | MirAtomicOperation _
            | MirIntegerNamed _
            | MirFloatOperation _
            | MirStructuredCallbackScope _
            | MirProduct _
            | MirFixedArrayValue _
            | MirFixedArrayRepeat _
            | MirSumCase _
            | MirCaseTest _
            | MirCasePayload _
            | MirInvokeFailure _
            | MirAwait _
            | MirScratchAllocator _ -> false

        if lent (projectionRoot value) then
            elementStorage typeDefinitions blocks initializer value
        else
            None

    let blockHasCheckedIndex arrayLength (block: MirBlock) =
        let instruction =
            function
            | MirSnapshotLocal(_, value)
            | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))
            | MirStoreField(_, _, value)
            | MirEvaluate value -> valueHasCheckedIndex arrayLength value
            | _ -> false

        let terminator =
            match block.Terminator with
            | Some(MirReturn value)
            | Some(MirFail value)
            | Some(MirBranch(value, _, _)) -> valueHasCheckedIndex arrayLength value
            | Some(MirInvoke(_, values, _, _))
            | Some(MirInvokeNoPanic(_, values, _))
            | Some(MirInvokePanic(_, values, _, _))
            | Some(MirInvokeFailurePanic(_, values, _, _, _))
            | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
            | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
            | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
            | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
            | Some(MirBoxCreate(_, _, values, _, _, _))
            | Some(MirSystemBoxAllocate(_, _, values, _, _, _)) -> List.exists (valueHasCheckedIndex arrayLength) values
            | Some(MirListReserve(left, right, _, _))
            | Some(MirSystemListReserve(left, right, _, _))
            | Some(MirSmallListAdd(left, right, _, _)) ->
                valueHasCheckedIndex arrayLength left || valueHasCheckedIndex arrayLength right
            | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                valueHasCheckedIndex arrayLength receiver
                || valueHasCheckedIndex arrayLength index
                || valueHasCheckedIndex arrayLength value
            | Some(MirCheckedBinary(left, _, right, _, _, _)) ->
                valueHasCheckedIndex arrayLength left || valueHasCheckedIndex arrayLength right
            | Some(MirCheckedBinaryFailure(left, _, right, _, _, _, _, _, _, bounds, distinct)) ->
                [ left; right ] @ (bounds |> Option.toList) @ (distinct |> Option.toList)
                |> List.exists (valueHasCheckedIndex arrayLength)
            | Some(MirCheckedRefCount(_, operand, _, _, _)) -> valueHasCheckedIndex arrayLength operand
            | Some(MirTryResult(value, _, _, _, _)) -> valueHasCheckedIndex arrayLength value
            | _ -> false

        terminator || List.exists instruction block.Instructions

    let createCrossingFacts builtins definitions fixedArrays =
        { Builtins = builtins
          Definitions = definitions
          FixedArrays = fixedArrays
          State = Concurrency.createCrossingState ()
          Queries = 0L
          Log = None }

    /// Fresh crossing facts that record every query's root and answer in order, for a
    /// speculative task whose outcome is accepted only if the shared facts answer the
    /// same roots the same way (PERF-PARALLEL-001 T5.3).
    let createRecordedCrossingFacts builtins definitions fixedArrays =
        { createCrossingFacts builtins definitions fixedArrays with
            Log = Some(ResizeArray()) }

    let queryCrossingFacts (facts: MirCrossingFacts) root =
        // Even a cached/scalar query is an observation of the shared crossing owner.
        facts.Queries <- facts.Queries + 1L
        let builtins = facts.Builtins
        let typeDefinitions = facts.Definitions
        let fixedArrays = facts.FixedArrays

        Concurrency.queryCrossingFacts
            facts.State
            (fun typeId ->
                IntegerConversion.isPrimitiveScalar builtins typeId
                || FloatOperation.isFloat builtins typeId
                || typeId = builtins.Bool
                || typeId = builtins.Unit
                || typeId = builtins.AllocError
                || (FfiBinding.tryScalar builtins typeId |> Option.isSome))
            (fun typeId ->
                let shape =
                    match Map.tryFind typeId typeDefinitions, Map.tryFind typeId fixedArrays with
                    | Some definition, _ ->
                        let noSend, noSuspend = definition.NoSendRoot, definition.NoSuspendRoot
                        let fields = definition.Fields @ (definition.Cases |> List.collect _.Fields)

                        match definition.Kind with
                        | MirBox payload
                        | MirList payload
                        | MirOwnedArray payload
                        | MirShared payload
                        | MirWeak payload
                        | MirSmallList(payload, _, _) -> Some(CrossingPayload(noSend, noSuspend, payload))
                        | MirAtomic payload -> Some(CrossingAtomicPayload(noSend, noSuspend, payload))
                        | MirView payload
                        | MirSpan payload -> Some(CrossingSharePayload(noSend, noSuspend, payload))
                        | MirMutView _
                        | MirMutableSpan _
                        | MirRawPointer _
                        | MirCFunctionPointer _ -> Some(CrossingNone(noSend, noSuspend))
                        | MirOpaque representation when fields.IsEmpty ->
                            Some(CrossingPayload(noSend, noSuspend, representation))
                        | _ -> Some(CrossingAggregate(noSend, noSuspend, fields |> List.map _.Type))
                    | None, Some array -> Some(CrossingPayload(false, false, array.ElementTypeId))
                    | _ -> None

                Ok shape)
            root
        |> function
            | Ok value ->
                facts.Log |> Option.iter (fun log -> log.Add(root, value))
                value
            | Error() -> invalidOp "infallible crossing shape resolver returned a failure"

    let internal crossingFactsForType builtins definitions fixedArrays =
        let facts = createCrossingFacts builtins definitions fixedArrays
        queryCrossingFacts facts

    let internal mapWithWork checkWork project inputs =
        inputs
        |> Seq.map (fun input ->
            checkWork ()
            project input)
        |> Map.ofSeq

    let instructionsWithWork checkWork (blocks: MirBlock list) =
        seq {
            for block in blocks do
                checkWork ()

                for instruction in block.Instructions do
                    checkWork ()
                    yield instruction
        }

    // A write token (MutView or MutableSpan) held in a named field of a struct or of an opaque's
    // representation, or in a case payload (at any depth), reached from a local lends when it is
    // read in place (OD2b): the holder keeps its token
    // and the local that receives the raw field projection is a reborrow, not a second
    // owner. The token carries no cleanup obligation; the borrow solver owns the
    // exclusivity of the reborrow. Tuple elements are destructured, not lent. A token
    // local read in place (a `let` alias of a borrowed token, D-4: lowering stores the
    // load without a transfer) is a reborrow of that local the same way, so the alias
    // and its root never write while the other's views are live.
    //
    // `stored` asks the loan issuer's narrower question: does the held place store a token
    // by declaration (its reborrow source)? A MutView projected out of a field whose declared
    // type is a plain value (BA10's exclusive field loan, `let m: MutView[T] = h.F`) also
    // lends rather than moves, but it is a view of that place, which the stored-view issue
    // lends once; a second, reborrow loan of the same place would conflict with it.
    // A named place read in place: a local, or a field or non-consuming case-payload path
    // of one; never a transfer or a computed value.
    let rec heldPlace (value: MirValue) =
        match value.Kind with
        | MirLoadLocal _ -> true
        | MirField(receiver, _)
        | MirCasePayload(receiver, _, _, false) -> heldPlace receiver
        | _ -> false

    let lendsHeldWriteToken (typeDefinitions: Map<TypeId, MirTypeDefinition>) stored (value: MirValue) =
        let owner typeId =
            match Map.tryFind typeId typeDefinitions with
            | Some { Kind = MirView payload }
            | Some { Kind = MirMutView payload } -> Map.tryFind payload typeDefinitions
            | definition -> definition

        // A token projected from a held struct, tuple or opaque (whose representation field
        // is a named field like a struct's) lends its referent authority. TokenReach
        // independently downgrades a shared holder; projection alone grants no descriptor
        // mutation or transfer authority.
        let structOwner typeId =
            match Map.tryFind typeId typeDefinitions |> Option.map _.Kind, owner typeId |> Option.map _.Kind with
            | _, Some(MirStruct | MirViewStruct | MirTuple _ | MirOpaque _)
            | Some(MirView _ | MirMutView _), Some(MirTuple _) -> true
            | _ -> false

        let token typeId =
            match Map.tryFind typeId typeDefinitions |> Option.map _.Kind with
            | Some(MirMutView _ | MirMutableSpan _) -> true
            | _ -> false

        let declaredToken (fields: MirFieldDefinition list) field =
            not stored
            || fields
               |> List.exists (fun declared -> declared.FieldId = field && token declared.Type)

        let declaredCaseToken typeId caseId field =
            owner typeId
            |> Option.bind (fun definition -> definition.Cases |> List.tryFind (fun case -> case.CaseId = caseId))
            |> Option.exists (fun case -> declaredToken case.Fields field)

        match value.Kind, Map.tryFind value.Type typeDefinitions |> Option.map _.Kind with
        | MirField(receiver, field), Some(MirMutView _ | MirMutableSpan _) ->
            structOwner receiver.Type
            && heldPlace receiver
            && (owner receiver.Type
                |> Option.exists (fun definition -> declaredToken definition.Fields field))
        | MirCasePayload(receiver, caseId, field, false), Some(MirMutView _ | MirMutableSpan _) ->
            heldPlace receiver
            && (not stored || declaredCaseToken receiver.Type caseId field)
        | MirLoadLocal _, Some(MirMutView _ | MirMutableSpan _) -> true
        | _ -> false

    // An exclusive view formed in place from a held field whose declared type is a plain
    // value (BA10's exclusive field loan: the subject `h.P` of a borrowing pattern under a var
    // holder). It names the field's own place, so a step projected through it names the
    // narrower place, unlike a step through a view token held in a local or a token field.
    let formedFieldView typeDefinitions value =
        lendsHeldWriteToken typeDefinitions false value
        && not (lendsHeldWriteToken typeDefinitions true value)

    let snapshotSources checkWork (function': MirFunction) =
        function'.Blocks
        |> instructionsWithWork checkWork
        |> Seq.choose (function
            | MirSnapshotLocal(local, value) -> Some(local, value)
            | _ -> None)
        |> Map.ofSeq

    let rec snapshotSource checkWork sources visiting (value: MirValue) =
        checkWork ()
        let nested = snapshotSource checkWork sources visiting

        match value.Kind with
        | MirLoadLocal local when not (Set.contains local visiting) && Map.containsKey local sources ->
            snapshotSource checkWork sources (Set.add local visiting) sources[local]
        | MirField(receiver, field) ->
            { value with
                Kind = MirField(nested receiver, field) }
        | MirCasePayload(receiver, caseId, field, consuming) ->
            { value with
                Kind = MirCasePayload(nested receiver, caseId, field, consuming) }
        | MirPass(index, mode, retires, disarm, passed) ->
            { value with
                Kind = MirPass(index, mode, retires, disarm, nested passed) }
        | MirUnary(MirViewRead, receiver) ->
            { value with
                Kind = MirUnary(MirViewRead, nested receiver) }
        | _ -> value

    // The compiler-owned retention contracts of the container mutators: the receiver
    // keeps the value argument (List.AddReserved, List.Add's append, SmallList.Add,
    // SmallList.Set, OwnedArray.Set). They are read through RelationDescriptor.retentions
    // like a stated or inferred contract, so a body that calls them infers the same fact.
    let mutatorRetention terminator =
        let receiverKeeps parameterModes valueIndex arguments =
            let relations =
                RelationDescriptor.create
                    [ BackedBy(
                          { Root = ReceiverRoot; Path = [] },
                          [ { Root = ParameterRoot valueIndex
                              Path = [] } ]
                      ) ]
                |> Result.defaultWith (fun _ -> invalidOp "invalid container mutator retention")

            Some(BoundarySignature.create true None parameterModes, relations, arguments)

        match terminator with
        // The checked-capacity insert (List.AddReserved), found through the primitive
        // effect table: the one operator whose receiver grows by its value argument.
        | Some(MirCheckedBinary(receiver, operation, value, _, _, _)) when
            MirOperation.binaryEffect operation = PrimitiveEffect.CheckedCapacity
            ->
            receiverKeeps [ Change; Take ] 0 [ receiver; value ]
        | Some(MirSmallListAdd(receiver, value, _, _)) -> receiverKeeps [ Change; Take ] 0 [ receiver; value ]
        | Some(MirSmallListSet(receiver, index, value, _, _)) ->
            receiverKeeps [ Change; Look; Take ] 1 [ receiver; index; value ]
        | _ -> None

    let initializationDescriptor (definitions: Map<TypeId, MirTypeDefinition>) =
        function
        | Some(MirBoxCreate(_,
                            arrayType,
                            [ _; _; _; ({ Kind = MirCall(target, captures) } as descriptor) ],
                            _,
                            _,
                            Some plan))
        | Some(MirSystemBoxAllocate(_,
                                    arrayType,
                                    [ _; _; _; ({ Kind = MirCall(target, captures) } as descriptor) ],
                                    _,
                                    _,
                                    Some plan)) when plan.Initializer = target ->
            match Map.tryFind arrayType definitions with
            | Some { Kind = MirOwnedArray _ } -> Some(arrayType, target, captures, descriptor)
            | _ -> None
        | _ -> None

    let selectInterfaceMethod
        (interfaceMethods: Map<FunctionId, InterfaceId * MirInterface * MirInterfaceMethod>)
        (functionApplications: Map<FunctionId, MirFunctionApplication>)
        target
        =
        match Map.tryFind target interfaceMethods with
        | Some selected -> Some(selected, [])
        | None ->
            Map.tryFind target functionApplications
            |> Option.bind (fun application ->
                Map.tryFind application.TemplateFunctionId interfaceMethods
                |> Option.bind (fun ((_, _, method') as selected) ->
                    if method'.Parameters.Length = application.Arguments.Length then
                        Some(selected, application.Arguments)
                    else
                        None))

    // A generic interface method is invoked through a specialized application
    // of its slot. The application is the same method: exit, effect and
    // blocking facts of the call read the slot's declared contract.
    let interfaceSlotIndex (interfaces: MirInterface list) (applications: MirFunctionApplication list) =
        let addFirst key value rows =
            if Map.containsKey key rows then
                rows
            else
                Map.add key value rows

        let methods =
            interfaces
            |> List.fold
                (fun rows interface' ->
                    interface'.Methods
                    |> List.fold (fun rows method' -> addFirst method'.FunctionId method' rows) rows)
                Map.empty

        let templates =
            applications
            |> List.fold
                (fun rows application -> addFirst application.FunctionId application.TemplateFunctionId rows)
                Map.empty

        MirInterfaceSlotIndex(methods, templates)

    let interfaceSlotMethod (MirInterfaceSlotIndex(methods, templates)) slot =
        Map.tryFind slot methods
        |> Option.orElseWith (fun () ->
            Map.tryFind slot templates
            |> Option.bind (fun template -> Map.tryFind template methods))

    // Discharge addresses name the interface method. A specialized application
    // of that slot is the same method with interface arguments already stored
    // on the address; Instantiated verification keys only the method identity.
    let interfaceMethodSlot
        (interfaceMethods: Map<FunctionId, 'T>)
        (functionApplications: Map<FunctionId, MirFunctionApplication>)
        target
        =
        if Map.containsKey target interfaceMethods then
            target
        else
            match Map.tryFind target functionApplications with
            | Some application when Map.containsKey application.TemplateFunctionId interfaceMethods ->
                application.TemplateFunctionId
            | _ -> target

    // Storage owners carry a callable address whose payload is part of the
    // authenticated Discharge contract. Validate the selected slot and its
    // concrete specialization together; a bare usize-shaped function pointer
    // is not a discharge capability.
    let validDischargeAddress
        (builtins: BuiltinTypes)
        (authenticatedProtocols: Map<AuthenticatedProtocolIdentity, InterfaceId>)
        (interfaceMethods: Map<FunctionId, InterfaceId * MirInterface * MirInterfaceMethod>)
        (conformances: MirConformance list)
        (interfaces: MirInterface list)
        (functionApplications: Map<FunctionId, MirFunctionApplication>)
        (signatures: Map<FunctionId, PassingMode list * TypeId list * TypeId * TypeId option>)
        (specializationSelections: MirSpecializationSelection list)
        cleanupSafe
        payloadType
        (discharge: MirValue)
        =
        let dischargeInterfaceId = Map.tryFind DischargeProtocol authenticatedProtocols

        let selectedInterfaceMethod subject interfaceId target =
            specializationSelections
            |> List.tryFind (fun selection ->
                selection.SubjectTypeId = subject
                && selection.InterfaceId = interfaceId
                && (selection.BoundFunctionId = target || selection.SlotFunctionId = target))

        let conformanceWitness subject interfaceId payload target =
            conformances
            |> List.tryFind (fun conformance ->
                conformance.TargetTypeId = subject
                && conformance.InterfaceId = interfaceId
                && conformance.InterfaceArguments = [ payload ])
            |> Option.exists (fun conformance ->
                conformance.MethodBindings
                |> List.exists (fun binding -> binding.Target = target || binding.Slot = target))

        let validMethod subject interfaceId payload target =
            let slot =
                selectedInterfaceMethod subject interfaceId target
                |> Option.map _.SlotFunctionId
                |> Option.orElseWith (fun () ->
                    conformances
                    |> List.tryFind (fun conformance ->
                        conformance.TargetTypeId = subject
                        && conformance.InterfaceId = interfaceId
                        && conformance.InterfaceArguments = [ payload ])
                    |> Option.bind (fun conformance ->
                        conformance.MethodBindings
                        |> List.tryFind (fun binding -> binding.Target = target || binding.Slot = target)
                        |> Option.map _.Slot))
                |> Option.defaultValue (interfaceMethodSlot interfaceMethods functionApplications target)

            let method =
                interfaces
                |> List.tryFind (fun interface' -> interface'.InterfaceId = interfaceId)
                |> Option.bind (fun interface' ->
                    interface'.Methods
                    |> List.tryFind (fun method' -> method'.FunctionId = slot)
                    |> Option.map (fun method' -> interfaceId, interface', method'))
                |> Option.orElseWith (fun () -> Map.tryFind slot interfaceMethods)

            match method with
            | Some(owner, interface', method') ->
                owner = interfaceId
                && interface'.Parameters.Length = 1
                && not method'.HasReceiver
                && method'.Parameters.IsEmpty
                && method'.ParameterRoles = [ Ordinary ]
                && method'.ParameterModes = [ Take ]
                && method'.ParameterTypes = [ interface'.Parameters.Head.TypeId ]
                && method'.ResultType = builtins.Unit
                && method'.FailureType.IsNone
                && method'.NoAlloc
                && method'.NoPanic
                && method'.NoTrap
                && method'.Execution = Direct
            | None -> false

        let discharge =
            match discharge.Kind with
            | MirPass(_, _, _, _, passed) -> passed
            | _ -> discharge

        match discharge.Kind with
        | MirInterfaceMethodAddress(subject, interfaceId, target, [ payload ]) ->
            payload = payloadType
            && validMethod subject interfaceId payload target
            && (dischargeInterfaceId = Some interfaceId
                || selectedInterfaceMethod subject interfaceId target |> Option.isSome
                || conformanceWitness subject interfaceId payload target)
        | MirFunctionAddress target ->
            discharge.Type = builtins.USize
            && Map.tryFind target signatures = Some([ Take ], [ payloadType ], builtins.Unit, None)
            && cleanupSafe target
            && dischargeInterfaceId
               |> Option.exists (fun dischargeInterfaceId ->
                   specializationSelections
                   |> List.exists (fun selection ->
                       selection.InterfaceId = dischargeInterfaceId
                       && selection.BoundFunctionId = target))
        | _ -> false

    // An interface default body binds each associated slot as its own
    // template parameter and publishes a whole parameter/result/failure type
    // that is Self's projection as that slot. Binding reads a sibling member
    // call on the interface's own Self and parameters through that
    // representation (DeclarationCompletion.resolveInterfaceMethod), so the
    // call contract is recomputed the same way. Nested projections keep the
    // interned application, exactly as the default header does.
    let ownDefaultContractType
        (typeApplications: Map<TypeId, MirTypeApplication>)
        (interface': MirInterface)
        subject
        interfaceArguments
        =
        let own = interface'.SelfTypeId :: (interface'.Parameters |> List.map _.TypeId)
        let slots = interface'.AssociatedTypes |> List.map fst |> Set.ofList

        fun typeId ->
            if subject :: interfaceArguments <> own then
                typeId
            else
                match Map.tryFind typeId typeApplications with
                | Some application when application.Arguments = own && slots.Contains application.TemplateTypeId ->
                    application.TemplateTypeId
                | _ -> typeId

    // The selected contract of one interface call: the slot's types under
    // Self, the interface arguments and the method arguments. None when the
    // arities or the supplied argument types do not match that contract.
    let interfaceCallContract
        (substituteType: Map<TypeId, TypeId> -> TypeId -> TypeId)
        typeApplications
        (interface': MirInterface)
        (method': MirInterfaceMethod)
        methodArguments
        interfaceArguments
        subject
        argumentTypes
        =
        if
            method'.Parameters.Length <> List.length methodArguments
            || interface'.Parameters.Length <> List.length interfaceArguments
            || method'.ParameterTypes.Length <> List.length argumentTypes
        then
            None
        else
            let substitution =
                (List.zip method'.Parameters methodArguments
                 |> List.map (fun (parameter, argument) -> parameter.TypeId, argument))
                @ (List.zip interface'.Parameters interfaceArguments
                   |> List.map (fun (parameter, argument) -> parameter.TypeId, argument))
                |> Map.ofList
                |> Map.add interface'.SelfTypeId subject

            let contract =
                substituteType substitution
                >> ownDefaultContractType typeApplications interface' subject interfaceArguments

            let expectedTypes = method'.ParameterTypes |> List.map contract

            if expectedTypes = argumentTypes then
                Some contract
            else
                None

    // Binding interned `fails Never` as no edge. Associated Error can still
    // substitute to Never; collapse it before classifying panic vs failure
    // invokes so Iterator.Next with Error=Never matches the call.
    let specializedInterfaceFailure neverType (method': MirInterfaceMethod) (contract: TypeId -> TypeId) =
        match method'.FailureType |> Option.map contract, neverType with
        | Some source, Some neverId when source = neverId -> None
        | failureType, _ -> failureType


    let importedCleanup
        (builtins: BuiltinTypes)
        (importedFunctionsById: Map<FunctionId, MirImportedFunction>)
        owner
        target
        =
        Map.tryFind target importedFunctionsById
        |> Option.exists (fun cleanup ->
            cleanup.IsCleanup
            && cleanup.OwnerTypeId = Some owner
            && cleanup.HasReceiver
            && cleanup.ParameterRoles = [ Ordinary ]
            && cleanup.ParameterModes = [ Take ]
            && cleanup.ParameterTypes = [ owner ]
            && cleanup.ResultType = builtins.Unit
            && cleanup.FailureType.IsNone
            && cleanup.NoAlloc
            && not cleanup.MayPanic
            && not cleanup.MayTrap)


    /// The parameters each closure body receives its captures in (a target reached only as
    /// a closure, never as an ordinary call, address, thunk or entry), from one walk of
    /// every value of `functions`. The walk is also the owner of per-value checks:
    /// `visitFunction` is called once at the start of each function, in list order, and
    /// the callback it returns sees each of that function's values once, in the walk's
    /// order (block values pushed in order, popped depth first). One unit of work is
    /// charged per value.
    let internal closureCaptureParameters
        checkWork
        (visitFunction: MirFunction -> MirValue -> unit)
        (body: UncheckedMir)
        (functions: MirFunction list)
        =
        let parameters =
            functions
            |> List.map (fun body -> body.FunctionId, body.Parameters)
            |> Map.ofList

        let captures = Dictionary<FunctionId, Set<LocalId>>()

        let ordinary =
            HashSet<FunctionId>(body.Conformances |> List.collect _.MethodBindings |> List.map _.Target)

        body.MainFunctionId |> Option.iter (ordinary.Add >> ignore)

        body.EntryFailureReports
        |> Map.iter (fun _ plan -> plan.Reporter |> Option.iter (ordinary.Add >> ignore))

        body.CExports |> List.iter (fst >> ordinary.Add >> ignore)

        let cleanupTarget =
            function
            | MirDeferredThunk(target, _)
            | MirStaticCleanup(_, _, target)
            | MirStaticPlaceCleanup(_, target) -> ordinary.Add target |> ignore
            | _ -> ()

        let cancellationTargets (plan: MirCancellationPlan) =
            (List.map snd plan.Origins @ plan.Actions) |> List.iter cleanupTarget

        for function' in functions do
            let visit = visitFunction function'
            let pending = Stack<MirValue>()

            for block in function'.Blocks do
                block.Instructions
                |> List.collect MirInstruction.values
                |> List.iter pending.Push

                MirTerminator.blockValues block.Terminator |> List.iter pending.Push

                match block.Terminator with
                | Some(MirInvoke(target, _, _, _))
                | Some(MirInvokeNoPanic(target, _, _))
                | Some(MirInvokePanic(target, _, _, _))
                | Some(MirInvokeFailurePanic(target, _, _, _, _)) -> ordinary.Add target |> ignore
                | _ -> ()

                for instruction in block.Instructions do
                    match instruction with
                    | MirRegisterCleanup(_, action) -> cleanupTarget action
                    | MirCancellationSnapshot(_, origins, actions, _, _) ->
                        (List.map snd origins @ actions) |> List.iter cleanupTarget
                    | MirSuspendPoint(_, _, _, _, cancellation, invocation) ->
                        cancellationTargets cancellation
                        invocation |> Option.iter cancellationTargets
                    | _ -> ()

            while pending.Count > 0 do
                checkWork ()
                let value = pending.Pop()
                visit value

                match value.Kind with
                | MirCall(target, _)
                | MirFunctionAddress target
                | MirStructuredCallbackScope(target, _) -> ordinary.Add target |> ignore
                | MirClosedThunk(target, fields, _, _, cleanup) ->
                    (List.map snd cleanup.Origins @ cleanup.Actions)
                    |> List.iter (function
                        | MirClosureDeferredThunk(target, _)
                        | MirClosureStaticCleanup(_, _, target) -> ordinary.Add target |> ignore
                        | _ -> ())

                    match Map.tryFind target parameters with
                    | Some parameters when fields.Length <= parameters.Length ->
                        let locals =
                            parameters |> List.take fields.Length |> List.map _.LocalId |> Set.ofList

                        captures[target] <-
                            match captures.TryGetValue target with
                            | true, previous -> Set.intersect previous locals
                            | _ -> locals
                    | _ -> ()
                | _ -> ()

                MirValue.children value |> List.iter pending.Push

        captures
        |> Seq.filter (fun entry -> not (ordinary.Contains entry.Key))
        |> Seq.map (fun entry -> entry.Key, entry.Value)
        |> Map.ofSeq

    /// The closure bodies a structured callback scope (Std.Thread `Scope`) runs as its
    /// body (G1b): each closure literal whose value reaches the body argument of a call of
    /// a `StructuredCallbackScope` primitive, directly or through the locals it is stored
    /// in. Scope joins every child after its body returns and holds the body closure, so
    /// its captures, until then: only such a body's captures outlive a child it starts on
    /// its own scope parameter.
    let internal structuredScopeBodies
        (checkWork: unit -> unit)
        (functions: Map<FunctionId, MirFunction>)
        (imports: Map<FunctionId, MirImportedFunction>)
        =
        let scopePrimitive target =
            match Map.tryFind target functions with
            | Some callee -> callee.ConcurrencyPrimitive = Some StructuredCallbackScope
            | None ->
                Map.tryFind target imports
                |> Option.exists (fun callee -> callee.ConcurrencyPrimitive = Some StructuredCallbackScope)

        // Scope fails (AllocError), so its call is an invoke. Only its body argument can be
        // a closure literal (the discharge is a function address). A literal not found
        // this way is no scope body: its children then fail closed (SEM351). A local is
        // followed only when it is stored once and read once (by the path to this
        // argument): a local reassigned, or also read elsewhere (a branch handing the same
        // closure to another callee), may hold a closure that runs outside this scope.
        seq {
            for function' in Map.values functions do
                let stores =
                    function'.Blocks
                    |> List.collect _.Instructions
                    |> List.choose MirInstruction.wholeDefinition

                let reads =
                    let pending =
                        Stack<MirValue>(
                            function'.Blocks
                            |> List.collect (fun block ->
                                (block.Instructions |> List.collect MirInstruction.values)
                                @ MirTerminator.blockValues block.Terminator)
                        )

                    let counts = Dictionary<LocalId, int>()

                    // Every load of a local: the leaf a closure source resolves to (a pass
                    // or transfer around it has the load as its child, counted there).
                    while pending.Count > 0 do
                        checkWork ()
                        let value = pending.Pop()
                        let children = MirValue.children value

                        match MirValue.closureSource value with
                        | Some(Choice2Of2 local) when List.isEmpty children ->
                            counts[local] <-
                                match counts.TryGetValue local with
                                | true, count -> count + 1
                                | false, _ -> 1
                        | Some _
                        | None -> ()

                        children |> List.iter pending.Push

                    counts

                let single local =
                    (stores |> List.filter (fst >> (=) local) |> List.length) = 1
                    && (match reads.TryGetValue local with
                        | true, count -> count = 1
                        | false, _ -> false)

                let rec closures visited (value: MirValue) =
                    match MirValue.closureSource value with
                    | Some(Choice1Of2 target) -> [ target ]
                    | Some(Choice2Of2 local) when not (Set.contains local visited) && single local ->
                        stores
                        |> List.filter (fst >> (=) local)
                        |> List.collect (snd >> closures (Set.add local visited))
                    | Some(Choice2Of2 _)
                    | None -> []

                for block in function'.Blocks do
                    match block.Terminator |> Option.bind MirTerminator.directInvoke with
                    | Some(target, arguments) when scopePrimitive target ->
                        yield! arguments |> List.collect (closures Set.empty)
                    | Some _
                    | None -> ()
        }
        |> Set.ofSeq

    // Index the current function before issuing any loan or relation identities.
    // These facts describe this body only and are rebuilt after every transform.
    let cleanupFunctionSafe (input: MirTypeFacts) (facts: MirCallFacts) _ functionId =
        Map.tryFind functionId facts.CleanupSafe
        |> Option.defaultWith (fun () ->
            Map.tryFind functionId input.Imports
            |> Option.exists (fun imported ->
                imported.FailureType.IsNone
                && imported.NoAlloc
                && not imported.MayPanic
                && not imported.MayTrap))

    let drainFunctionSafe (input: MirTypeFacts) (facts: MirCallFacts) _ functionId =
        Map.tryFind functionId facts.DrainSafe
        |> Option.defaultWith (fun () ->
            Map.tryFind functionId input.Imports
            |> Option.exists (fun imported -> not imported.MayPanic && not imported.MayTrap))

    let functionExitSafe (input: MirTypeFacts) (facts: MirCallFacts) requireNoPanic requireNoTrap _ functionId =
        Map.tryFind (requireNoPanic, requireNoTrap, functionId) facts.ExitSafe
        |> Option.defaultWith (fun () ->
            Map.tryFind functionId input.Imports
            |> Option.exists (fun imported ->
                (not requireNoPanic || not imported.MayPanic)
                && (not requireNoTrap || not imported.MayTrap)))

    let effectFunctionSafe (input: MirTypeFacts) (facts: MirCallFacts) requirePure _ functionId =
        Map.tryFind (requirePure, functionId) facts.EffectSafe
        |> Option.defaultWith (fun () ->
            Map.tryFind functionId input.Imports
            |> Option.exists (fun imported -> imported.NoAlloc && (not requirePure || imported.Pure)))

    let functionNonBlocking (input: MirTypeFacts) (facts: MirCallFacts) _ functionId =
        Map.tryFind functionId facts.NonBlocking
        |> Option.defaultWith (fun () -> Map.tryFind functionId input.Imports |> Option.exists _.NonBlocking)

    let exactConformance (input: MirTypeFacts) subject interfaceId interfaceArguments =
        let constructors = input.Constructors
        let typeApplications = input.TypeApplications
        let typeDefinitions = input.Definitions
        let fixedArrays = input.FixedArrays

        match
            selectExactConformance
                constructors
                typeApplications
                typeDefinitions
                fixedArrays
                input.Conformances
                subject
                interfaceId
                interfaceArguments
        with
        | ExactConformance(conformance, bindings) -> Some(conformance, bindings)
        | NoExactConformance
        | AmbiguousExactConformance -> None



    let functionEffectFacts (input: MirTypeFacts) functionId =
        let functionsById = input.Functions
        let importedFunctionsById = input.Imports
        let functionEffectApplicationsById = input.FunctionApplications

        match Map.tryFind functionId functionsById with
        | Some function' ->
            { Domains = function'.Effects
              Blocking = function'.Blocking }
        | None ->
            Map.tryFind functionId functionEffectApplicationsById
            |> Option.map (fun application ->
                { Domains = application.Effects
                  Blocking = application.Blocking })
            |> Option.orElseWith (fun () ->
                Map.tryFind functionId importedFunctionsById
                |> Option.map (fun imported ->
                    { Domains = imported.Effects
                      Blocking = imported.Blocking }))
            |> Option.defaultValue EffectFacts.unknown

    let functionBodyEffectFacts (input: MirTypeFacts) functionId =
        let functionsById = input.Functions
        let typeDefinitions = input.Definitions
        let functionEffectFacts = functionEffectFacts input

        match Map.tryFind functionId functionsById with
        | None -> functionEffectFacts functionId
        | Some function' ->
            let many values =
                values |> List.fold EffectFacts.join EffectFacts.none

            let thread blocking =
                { Domains = Set.singleton EffectDomain.Thread
                  Blocking = blocking }

            let rec valueFacts (value: MirValue) =
                let nested values = values |> List.map valueFacts |> many

                match value.Kind with
                | MirCall(target, arguments) -> EffectFacts.join (nested arguments) (functionEffectFacts target)
                | MirInterfaceCall(_, _, slot, arguments, _) ->
                    let contract =
                        interfaceSlotMethod input.InterfaceSlots slot
                        |> Option.map (fun method' ->
                            { Domains = method'.Effects
                              Blocking = method'.Blocking })
                        |> Option.defaultValue EffectFacts.unknown

                    EffectFacts.join (nested arguments) contract
                | MirCallableCall(callable, arguments) ->
                    let contract =
                        Map.tryFind callable.Type typeDefinitions
                        |> Option.bind (fun definition ->
                            match definition.Kind with
                            | MirCallable contract ->
                                Some
                                    { Domains = contract.Effects
                                      Blocking = contract.Blocking }
                            | _ -> None)
                        |> Option.defaultValue EffectFacts.unknown

                    EffectFacts.join (nested (callable :: arguments)) contract
                | MirBinary(storage, MirRetainedCallbackStart _, value) ->
                    EffectFacts.join (nested [ storage; value ]) (thread BlockingPolicy.NonBlocking)
                | MirUnary(MirRetainedCallbackFinish _, value) ->
                    EffectFacts.join (valueFacts value) (thread BlockingPolicy.Blocking)
                | MirBinary(left, MirStructuredChildStart _, right) ->
                    EffectFacts.join (nested [ left; right ]) (thread BlockingPolicy.NonBlocking)
                | MirStructuredCallbackScope(_, arguments) ->
                    EffectFacts.join (nested arguments) (thread BlockingPolicy.Blocking)
                | MirAtomicOperation(_, _, arguments) ->
                    EffectFacts.join (nested arguments) (thread BlockingPolicy.Blocking)
                | MirFloatOperation(_, arguments)
                | MirIntegerNamed(_, arguments) -> nested arguments
                | MirUnary((MirListDischargeRemaining | MirSmallListDischargeRemaining | MirSharedRelease | MirWeakRelease),
                           value) ->
                    EffectFacts.join
                        (valueFacts value)
                        { Domains = Set.empty
                          Blocking = BlockingPolicy.Blocking }
                | MirClosedThunk(_, captures, _, _, _) -> captures |> List.map snd |> nested
                | MirOpaquePack(_, value)
                | MirErasedPack(_, _, value)
                | MirPass(_, _, _, _, value)
                | MirUnary(_, value)
                | MirAwait value
                | MirField(value, _)
                | MirCaseTest(value, _)
                | MirCasePayload(value, _, _, _)
                | MirFixedArrayRepeat(value, _) -> valueFacts value
                | MirBinary(left, _, right) -> nested [ left; right ]
                | MirProduct(_, fields) -> fields |> List.map snd |> nested
                | MirFixedArrayValue values
                | MirSumCase(_, _, values) -> nested values
                | _ -> EffectFacts.none

            let instructionFacts =
                function
                | MirSnapshotLocal(_, value)
                | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))
                | MirStoreField(_, _, value)
                | MirEvaluate value -> valueFacts value
                | MirRegisterCleanup(_, MirDeferredThunk(target, _))
                | MirRegisterCleanup(_, MirStaticCleanup(_, _, target)) -> functionEffectFacts target
                | MirRegisterCleanup(_, MirIntrinsicCleanup _) ->
                    { Domains = Set.empty
                      Blocking = BlockingPolicy.Blocking }
                | MirRegisterCleanup(_, MirCallableCleanup _) ->
                    { Domains = Set.empty
                      Blocking = BlockingPolicy.Blocking }
                | _ -> EffectFacts.none

            let interfaceFacts slot =
                interfaceSlotMethod input.InterfaceSlots slot
                |> Option.map (fun method' ->
                    { Domains = method'.Effects
                      Blocking = method'.Blocking })
                |> Option.defaultValue EffectFacts.unknown

            let terminatorFacts =
                function
                | Some(MirReturn value)
                | Some(MirFail value)
                | Some(MirTryResult(value, _, _, _, _))
                | Some(MirBranch(value, _, _)) -> valueFacts value
                | Some(MirInvoke(target, arguments, _, _))
                | Some(MirInvokeNoPanic(target, arguments, _))
                | Some(MirInvokePanic(target, arguments, _, _))
                | Some(MirInvokeFailurePanic(target, arguments, _, _, _)) ->
                    EffectFacts.join (arguments |> List.map valueFacts |> many) (functionEffectFacts target)
                | Some(MirInterfaceInvoke(_, _, slot, arguments, _, _, _))
                | Some(MirInterfaceInvokeNoPanic(_, _, slot, arguments, _, _))
                | Some(MirInterfaceInvokePanic(_, _, slot, arguments, _, _, _))
                | Some(MirInterfaceInvokeFailurePanic(_, _, slot, arguments, _, _, _, _)) ->
                    EffectFacts.join (arguments |> List.map valueFacts |> many) (interfaceFacts slot)
                | Some(MirCallableInvoke(callable, arguments, _, _, _)) ->
                    let contract =
                        Map.tryFind callable.Type typeDefinitions
                        |> Option.bind (fun definition ->
                            match definition.Kind with
                            | MirCallable contract ->
                                Some
                                    { Domains = contract.Effects
                                      Blocking = contract.Blocking }
                            | _ -> None)
                        |> Option.defaultValue EffectFacts.unknown

                    EffectFacts.join (callable :: arguments |> List.map valueFacts |> many) contract
                | Some(MirBoxCreate(_, _, arguments, _, _, _))
                | Some(MirSystemBoxAllocate(_, _, arguments, _, _, _)) -> arguments |> List.map valueFacts |> many
                | Some(MirListReserve(receiver, additional, _, _))
                | Some(MirSystemListReserve(receiver, additional, _, _))
                | Some(MirSmallListAdd(receiver, additional, _, _)) ->
                    [ receiver; additional ] |> List.map valueFacts |> many
                | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                    [ receiver; index; value ] |> List.map valueFacts |> many
                | Some(MirCheckedBinary(left, _, right, _, _, _)) -> [ left; right ] |> List.map valueFacts |> many
                | Some(MirCheckedBinaryFailure(left, _, right, _, _, _, _, _, _, bounds, distinct)) ->
                    [ left; right ] @ (bounds |> Option.toList) @ (distinct |> Option.toList)
                    |> List.map valueFacts
                    |> many
                | Some(MirCheckedRefCount(_, value, _, _, _)) -> valueFacts value
                | _ -> EffectFacts.none

            function'.Blocks
            |> List.collect (fun block ->
                (block.Instructions |> List.map instructionFacts)
                @ [ terminatorFacts block.Terminator ])
            |> many

    let private dispositionFunction (input: MirTypeFacts) functionId =
        let functionEffectApplicationsById = input.FunctionApplications

        Map.tryFind functionId functionEffectApplicationsById
        |> Option.map _.TemplateFunctionId
        |> Option.defaultValue functionId

    let directTakeDisposition (input: MirTypeFacts) target =
        let dispositionFunction = dispositionFunction input
        let functionsById = input.Functions
        let importedFunctionsById = input.Imports
        let importedCleanup = importedCleanup input.Builtins input.Imports
        let semanticTarget = dispositionFunction target

        match Map.tryFind semanticTarget functionsById with
        | Some function' when function'.FailureType.IsSome -> None
        | Some function' when function'.IsCleanup -> Some(Discharged target)
        | Some _ -> Some(Committed target)
        | None when
            Map.tryFind semanticTarget importedFunctionsById
            |> Option.exists (fun imported ->
                imported.OwnerTypeId
                |> Option.exists (fun owner -> importedCleanup owner semanticTarget))
            ->
            Some(Discharged target)
        | None when
            Map.tryFind semanticTarget importedFunctionsById
            |> Option.exists (fun imported -> not imported.IsCleanup && imported.FailureType.IsNone)
            ->
            Some(Committed target)
        | None -> None



    let validTypeInventory (builtins: BuiltinTypes) (body: UncheckedMir) (effectiveTypes: MirTypeDefinition list) =
        let validTypes =
            (effectiveTypes |> List.map _.TypeId) @ (body.FixedArrays |> List.map _.TypeId)
            |> Set.ofList
            |> Set.union (
                BuiltinTypeIdentity.all
                |> List.map (fst >> BuiltinTypes.id builtins)
                |> List.filter (fun typeId ->
                    IntegerConversion.isPrimitiveScalar builtins typeId
                    || FloatOperation.isFloat builtins typeId)
                |> Set.ofList
            )
            |> Set.add builtins.Bool
            |> Set.add builtins.Unit
            |> Set.add builtins.StringView
            |> Set.add builtins.Allocator
            |> Set.add builtins.AllocError
            |> fun types ->
                [ builtins.CVoid
                  builtins.CChar
                  builtins.CSChar
                  builtins.CUChar
                  builtins.CShort
                  builtins.CUShort
                  builtins.CInt
                  builtins.CUInt
                  builtins.CLong
                  builtins.CULong
                  builtins.CLongLong
                  builtins.CULongLong
                  builtins.CSize
                  builtins.CSSize
                  builtins.CFloat
                  builtins.CDouble
                  builtins.CWChar
                  builtins.CBool ]
                |> List.fold (fun state typeId -> Set.add typeId state) types

        let validTypes =
            body.Interfaces
            |> List.collect (fun interface' ->
                interface'.SelfTypeId
                :: ((interface'.Parameters |> List.map _.TypeId)
                    @ (interface'.AssociatedTypes |> List.map fst)
                    @ (interface'.Methods
                       |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId))))
            |> List.fold (fun types typeId -> Set.add typeId types) validTypes

        let validTypes =
            (body.TypeTemplates
             |> List.collect (fun template -> template.Definition.TypeId :: (template.Parameters |> List.map _.TypeId)))
            @ (body.FunctionTemplates
               |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
            @ (body.Conformances
               |> List.collect (fun conformance -> conformance.Parameters |> List.map _.TypeId))
            @ (body.TypeApplications |> List.map _.TypeId)
            @ (body.TypeConstructors |> List.map _.TypeId)
            @ (body.OpaqueInterfaces |> List.map _.TypeId)
            |> List.fold (fun types typeId -> Set.add typeId types) validTypes

        validTypes

    // Function reference observation shared with specialization. These functions
    // preserve its ordered target lists; callers choose roots and graph closure.
    let private referencedCleanup (cleanups: Map<TypeId, FunctionId list>) owner =
        Map.tryFind owner cleanups |> Option.defaultValue []

    let private referencedSharedCleanup (definitions: Map<TypeId, MirTypeDefinition>) cleanups owner =
        match Map.tryFind owner definitions with
        | Some { Kind = MirShared payload } -> referencedCleanup cleanups payload
        | _ -> []

    let private referencedStorageCleanup (definitions: Map<TypeId, MirTypeDefinition>) cleanups payload owner =
        match Map.tryFind owner definitions with
        | Some { Kind = MirBox owned }
        | Some { Kind = MirShared owned } when owned = payload -> referencedCleanup cleanups payload
        | _ -> []

    let private unaryFunctionTargets includeThreadCarrierIdentities definitions cleanups owner =
        function
        | MirRetainedCallbackFinish target -> if includeThreadCarrierIdentities then [ target ] else []
        | MirProcessArgumentCount target
        | MirProcessArgument target -> [ target ]
        | MirSharedRelease -> referencedSharedCleanup definitions cleanups owner
        | _ -> []

    let private binaryFunctionTargets includeThreadCarrierIdentities =
        function
        | MirRetainedCallbackStart target -> if includeThreadCarrierIdentities then [ target ] else []
        | MirScopeSpawn target
        | MirStructuredChildStart target -> [ target ]
        | _ -> []

    let private cleanupFunctionTargets includeThreadCarrierIdentities definitions cleanups =
        function
        | MirDeferredThunk(target, _)
        | MirStaticCleanup(_, _, target)
        | MirStaticPlaceCleanup(_, target) -> [ target ]
        | MirIntrinsicCleanup(_, owner, operation) ->
            unaryFunctionTargets includeThreadCarrierIdentities definitions cleanups owner operation
        | MirIntrinsicPlaceCleanup(place, operation) ->
            unaryFunctionTargets includeThreadCarrierIdentities definitions cleanups place.Type operation
        | MirCallableCleanup _
        | MirCallablePlaceCleanup _ -> []

    let private closureCleanupFunctionTargets includeThreadCarrierIdentities definitions cleanups =
        function
        | MirClosureDeferredThunk(target, _)
        | MirClosureStaticCleanup(_, _, target) -> [ target ]
        | MirClosureIntrinsicCleanup(_, owner, operation) ->
            unaryFunctionTargets includeThreadCarrierIdentities definitions cleanups owner operation
        | MirClosureCallableCleanup _ -> []

    let private cancellationFunctionTargets
        includeThreadCarrierIdentities
        definitions
        cleanups
        (plan: MirCancellationPlan)
        =
        (plan.Origins |> List.map snd) @ plan.Actions
        |> List.collect (cleanupFunctionTargets includeThreadCarrierIdentities definitions cleanups)

    // Operand shape belongs to MirValue.children. An explicit stack keeps this
    // observation finite without consuming native stack for deep value trees.
    let private valueFunctionTargetsWithCarrierIdentities
        includeThreadCarrierIdentities
        checkWork
        definitions
        cleanups
        (value: MirValue)
        =
        let pending = Stack<MirValue>()
        let targets = ResizeArray<FunctionId>()
        pending.Push value

        while pending.Count > 0 do
            checkWork ()
            let current = pending.Pop()

            let direct =
                match current.Kind with
                | MirFunctionAddress target
                | MirCall(target, _)
                | MirInterfaceCall(_, _, target, _, _)
                | MirInterfaceMethodAddress(_, _, target, _)
                | MirStructuredCallbackScope(target, _) -> [ target ]
                | MirClosedThunk(target, _, _, _, plan) ->
                    target
                    :: (((plan.Origins |> List.map snd) @ plan.Actions)
                        |> List.collect (
                            closureCleanupFunctionTargets includeThreadCarrierIdentities definitions cleanups
                        ))
                | MirUnary(operation, operand) ->
                    unaryFunctionTargets includeThreadCarrierIdentities definitions cleanups operand.Type operation
                | MirBinary(_, operation, _) -> binaryFunctionTargets includeThreadCarrierIdentities operation
                | _ -> []

            targets.AddRange direct
            MirValue.children current |> List.rev |> List.iter pending.Push

        targets |> Seq.toList

    let private instructionFunctionTargetsWithCarrierIdentities
        includeThreadCarrierIdentities
        checkWork
        definitions
        cleanups
        instruction
        =
        let direct =
            match instruction with
            | MirRegisterCleanup(_, action) ->
                cleanupFunctionTargets includeThreadCarrierIdentities definitions cleanups action
            | MirCancellationSnapshot(_, origins, actions, _, _) ->
                ((origins |> List.map snd) @ actions)
                |> List.collect (cleanupFunctionTargets includeThreadCarrierIdentities definitions cleanups)
            | MirSuspendPoint(_, _, _, _, cancellation, invoke) ->
                cancellationFunctionTargets includeThreadCarrierIdentities definitions cleanups cancellation
                @ (invoke
                   |> Option.map (cancellationFunctionTargets includeThreadCarrierIdentities definitions cleanups)
                   |> Option.defaultValue [])
            | _ -> []

        direct
        @ (MirInstruction.values instruction
           |> List.collect (
               valueFunctionTargetsWithCarrierIdentities includeThreadCarrierIdentities checkWork definitions cleanups
           ))

    let private terminatorFunctionTargetsWithCarrierIdentities
        includeThreadCarrierIdentities
        checkWork
        definitions
        cleanups
        terminator
        =
        let direct =
            match terminator with
            | Some(MirInvoke(target, _, _, _))
            | Some(MirInvokeNoPanic(target, _, _))
            | Some(MirInvokePanic(target, _, _, _))
            | Some(MirInvokeFailurePanic(target, _, _, _, _))
            | Some(MirInterfaceInvoke(_, _, target, _, _, _, _))
            | Some(MirInterfaceInvokeNoPanic(_, _, target, _, _, _))
            | Some(MirInterfaceInvokePanic(_, _, target, _, _, _, _))
            | Some(MirInterfaceInvokeFailurePanic(_, _, target, _, _, _, _, _)) -> [ target ]
            | Some(MirBoxCreate(payload, owner, _, _, _, plan))
            | Some(MirSystemBoxAllocate(payload, owner, _, _, _, plan)) ->
                referencedStorageCleanup definitions cleanups payload owner
                @ (plan
                   |> Option.map (fun value -> [ value.Initializer ])
                   |> Option.defaultValue [])
            | Some(MirCheckedBinary(_, operation, _, _, _, _)) ->
                binaryFunctionTargets includeThreadCarrierIdentities operation
            | Some(MirCheckedRefCount(operation, value, _, _, _)) ->
                unaryFunctionTargets includeThreadCarrierIdentities definitions cleanups value.Type operation
            | _ -> []

        direct
        @ (MirTerminator.blockValues terminator
           |> List.collect (
               valueFunctionTargetsWithCarrierIdentities includeThreadCarrierIdentities checkWork definitions cleanups
           ))

    // Semantic Thread operators reference their carrier signature, but native lowering
    // executes the operator itself. Only real calls/addresses and cleanup calls demand
    // the carrier body; full verification must still observe its signature identity.
    let valueFunctionTargets checkWork definitions cleanups value =
        valueFunctionTargetsWithCarrierIdentities true checkWork definitions cleanups value

    let instructionFunctionTargets checkWork definitions cleanups instruction =
        instructionFunctionTargetsWithCarrierIdentities true checkWork definitions cleanups instruction

    let terminatorFunctionTargets checkWork definitions cleanups terminator =
        terminatorFunctionTargetsWithCarrierIdentities true checkWork definitions cleanups terminator

    let private functionFunctionTargetsWithCarrierIdentities
        includeThreadCarrierIdentities
        checkWork
        definitions
        cleanups
        (function': MirFunction)
        =
        [ yield!
              function'.Blocks
              |> List.collect (fun block ->
                  (block.Instructions
                   |> List.collect (
                       instructionFunctionTargetsWithCarrierIdentities
                           includeThreadCarrierIdentities
                           checkWork
                           definitions
                           cleanups
                   ))
                  @ terminatorFunctionTargetsWithCarrierIdentities
                      includeThreadCarrierIdentities
                      checkWork
                      definitions
                      cleanups
                      block.Terminator)
          yield!
              function'.TakeFailureDispositions
              |> List.collect snd
              |> List.choose (function
                  | Discharged target
                  | Committed target -> Some target
                  | _ -> None)
          yield!
              function'.AwaitPlan
              |> List.collect (fun point ->
                  cancellationFunctionTargets includeThreadCarrierIdentities definitions cleanups point.Cancellation
                  @ (point.InvokeCancellation
                     |> Option.map (cancellationFunctionTargets includeThreadCarrierIdentities definitions cleanups)
                     |> Option.defaultValue [])) ]

    let functionFunctionTargets checkWork definitions cleanups function' =
        functionFunctionTargetsWithCarrierIdentities true checkWork definitions cleanups function'

    let functionExecutableTargets checkWork definitions cleanups function' =
        functionFunctionTargetsWithCarrierIdentities false checkWork definitions cleanups function'

    /// The type parameters of a body's function and type templates: a value of one has
    /// the Copy disposition and borrow shape its substitution decides.
    let genericParameterTypes (body: UncheckedMir) =
        (body.FunctionTemplates
         |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
        @ (body.TypeTemplates
           |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
        |> Set.ofList

    /// The Copy bounds a body's templates and conformances state (`requires T: Copy`).
    let copyBoundTypes (body: UncheckedMir) =
        Seq.append
            (body.FunctionTemplates
             |> Seq.collect _.Constraints
             |> Seq.map (fun constraint' -> constraint'.Subject, constraint'.InterfaceId, constraint'.Arguments))
            (body.Conformances
             |> Seq.collect _.Constraints
             |> Seq.map (fun constraint' -> constraint'.Subject, constraint'.InterfaceId, constraint'.Arguments))
        |> GenericBounds.copyBoundsOf

    /// The Copy reading of Take-failure disposition rows (IE-04): under the body's Copy bound,
    /// the scope the binder publishes them under (FunctionSummaries.summaryCopyBounds).
    let internal summaryDispositionCopy (types: MirTypeFacts) = types.Copy.Bound
