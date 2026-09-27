// What this file is:
// MirBorrow owns MIR boundary loan reconstruction.
// What it does:
// Reconstructs loans, backing and access constraints for the existing relation solver.
// Why and how:
// Each analysis reconstructs origin, store and forwarding facts before one boundary relation solve. Per-function recovery caches and point order preserve loan explanations without trusting producer summaries.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

// Immutable callable modes shared by affine invalidation and reaching-store recovery.
type private BorrowCallFacts =
    { Functions: Map<FunctionId, MirFunction>
      Imports: Map<FunctionId, MirImportedFunction>
      InterfaceMethods: Map<FunctionId, InterfaceId * MirInterface * MirInterfaceMethod>
      Definitions: Map<TypeId, MirTypeDefinition>
      // The caller's relations for a callable contract (MirFacts.callableCallRelations).
      CallableRelations: CallableContract -> RelationDescriptor }

// Boundary resolution consumes concrete tables; imported fallback rules stay here.
type private BorrowBoundaryFacts =
    { Calls: BorrowCallFacts
      Constructors: Map<TypeId, MirTypeConstructor>
      TypeApplications: Map<TypeId, MirTypeApplication>
      FixedArrays: Map<TypeId, MirFixedArray>
      Conformances: MirConformance list }

type private BorrowForwardingState =
    { Cache: Dictionary<LoanId * Place, Place list * Set<LoanId>>
      mutable Work: int64
      mutable NextLoan: int
      mutable Problem: string option }

// The index locals an affine value may name and the single stores it may read
// through (BR-04, AFFINE-INDEX-FACT-001). A local changed other than by its own
// stores (a `change` argument, a closure's, callback's or defer's `change`
// capture) names no affine value, since its changes have no program point. A
// single-store local is read through its initializer only where no store of the
// initializer's local can lie between that store and a load of the local.
type private AffineScope =
    { Initializers: Map<LocalId, MirValue>
      Ineligible: Set<LocalId>
      // The points that store each local (whole or field stores): an eligible
      // local's only changes.
      Stores: Map<LocalId, PointId list> }

type private BorrowStoreGraph =
    { FunctionBody: MirFunction
      BlocksById: Map<BlockId, MirBlock>
      Initializers: Map<LocalId, MirValue>
      Affine: AffineScope
      Entry: PointId
      Exits: PointId list
      Predecessors: Map<PointId, PointId list>
      Entries: Map<PointId, MirInstruction option * MirValue list>
      Terminators: Map<PointId, MirTerminator option>
      Environments: Map<PointId, (FunctionId * MirValue list) list> }

// Recovery shares one diagnostic cell and memo tables across the original function
// invocation. A failed query keeps precisely the original partial/negative cache entry.
// `Rule` classifies `Problem` as a user-caused rule. Every write goes through
// RecoveryProblem, whose precedence does not depend on write order: a user-caused rule
// dominates an invariant problem recorded before or after it. An invariant that the
// user's error causes (such as relation inference failing on the escaping result) is
// then reported as that error; once the program is fixed, an independent invariant
// still fails the build as an internal compiler error.
type internal BorrowRecoveryProblem =
    { mutable Problem: string option
      mutable Rule: MirRuleViolation option }

[<RequireQualifiedAccess>]
module internal RecoveryProblem =
    /// Records an invariant problem, or clears the problem, unless a user-caused rule is
    /// already recorded.
    let set (state: BorrowRecoveryProblem) problem =
        if state.Rule.IsNone then
            state.Problem <- problem

    /// Records a user-caused rule violation with its verifier text.
    let setRule (state: BorrowRecoveryProblem) rule problem =
        state.Problem <- Some problem
        state.Rule <- Some rule

/// The witnesses of one function's boundary check: borrow conflicts and suspension
/// crossings with witness pairs, and user-caused rules reported without one.
type internal BoundaryWitnesses =
    { Borrows: BorrowConflict list
      Suspensions: SuspensionConflict list
      Rules: MirRuleViolation list }

type private BorrowOwnerPathState =
    { mutable Work: int
      mutable Cutoff: bool }

type private BorrowRecoveryFacts =
    { Builtins: BuiltinTypes
      CanonicalDisjointFunctionId: FunctionId option
      Boundary: BorrowBoundaryFacts
      Function: MirFunction
      FunctionPoints: Dictionary<FunctionId, Dictionary<BlockId * int, PointId>>
      Graphs: Dictionary<FunctionId, BorrowStoreGraph>
      ReachingStores:
          Dictionary<
              FunctionId * PointId * LocalId * PlaceProjection list,
              (PointId * MirValue * PlaceProjection list) list * bool * bool * PointId list
           >
      BorrowTypes: Set<TypeId>
      CallableTypes: Set<TypeId>
      CanHoldCallable: TypeId -> TypeId -> bool
      Blocks: Map<BlockId, MirBlock>
      StoreCounts: Map<LocalId, int>
      MutableLocals: Set<LocalId>
      PointIds: Dictionary<BlockId * int, PointId>
      Problem: BorrowRecoveryProblem }

type private BorrowOriginFacts =
    { Boundary: BorrowBoundaryFacts
      Blocks: Map<BlockId, MirBlock>
      Initializers: Map<LocalId, MirValue>
      Affine: AffineScope
      Snapshots: Map<LocalId, MirValue> }

// Where recoverBorrowValues found an origin: evaluated by the recovered value itself,
// by the defining store of a local it loads, or flowing in from the function entry.
type private RecoveredOrigin =
    | RootOrigin
    | DefinedAt of PointId
    | EntryOrigin

// Loan identities continue monotonically across collection and forwarding. Collections
// are the same ordered buffers later consumed by export validation and the one solver.
type private BorrowCollectedLoans =
    { Issues: ResizeArray<LoanIssue * ResizeArray<Place>>
      DisjointLoans: ResizeArray<LoanId * LoanId>
      SameAuthorityLoans: ResizeArray<LoanId * LoanId>
      SharedLoanBackings: ResizeArray<LoanId * BackingId>
      CarrierGuardIds: HashSet<LoanId>
      // Loans a raw pointer's creation issued. A raw pointer's provenance is the unsafe
      // code's obligation beyond the carriers that can hold one (MirFacts
      // borrowReachableTypes): collections, owners and claims do not carry them.
      RawPointerLoans: HashSet<LoanId>
      // Partition children that reborrow the partitioned span beside the span's
      // own loans: they guard access through the span's current value only.
      SourceGuards: HashSet<LoanId>
      UnprovenIndexSources: ResizeArray<Place>
      LoanKills: ResizeArray<LoanId * PointId>
      LocalTypes: Map<LocalId, TypeId>
      StructuredReservations: ResizeArray<ChangeReservation>
      StructuredSharedLoans: HashSet<LoanId>
      SharedStrongClaims: ResizeArray<SharedStrongClaim>
      mutable NextLoan: int }

// Where one value's loans go (collectLoans): a store into a local, which the store's
// next execution overwrites, so its loans end there; or a retention into a Change
// argument's place, a container the call adds to, so it ends nothing
// (CARRIED-LOAN-CONTAINERS-001). A retained value's loans are carried by the whole
// target place: its layout does not follow the stored value's.
type private LoanCarrier =
    | StoredInto of LocalId * PointId
    | RetainedInto of Place

[<RequireQualifiedAccess>]
module private LoanCarrier =
    let at carrier (path: PlaceProjection list) =
        match carrier with
        | StoredInto(local, _) -> { Root = local; Projections = path }
        | RetainedInto place -> place

    let kill carrier =
        match carrier with
        | StoredInto(_, point) -> Some point
        | RetainedInto _ -> None

    let local carrier =
        match carrier with
        | StoredInto(local, _) -> Some local
        | RetainedInto _ -> None

// One retention of a call (RelationDescriptor.retentions): the Change argument place
// that keeps the argument value the call hands it, at the call's point; its loans are
// issued where the call has completed (after its instruction, or at the entry of each
// block its terminator continues to), so the call's own argument accesses precede them.
type private CallRetention =
    { Point: PointId
      IssuePoint: PointId
      Target: Place
      Value: MirValue }

type private BorrowAccessFacts =
    { AffineFacts: (PointId * AffineFact) list
      Edges: (PointId * PointId) list
      Crossing: MirCrossingFacts
      StableOwnerTypes: Set<TypeId>
      OwnerPaths: BorrowOwnerPathState
      RepeatedAllocations: Dictionary<PointId, bool> }

// Body-level catalogs of one boundary-loan verification. Every function of the body
// reads the same catalogs and the type sets derived from them, so a verification
// derives them once (boundaryLoanProgram) instead of once per function.
type internal BoundaryLoanProgram =
    { Builtins: BuiltinTypes
      Constructors: Map<TypeId, MirTypeConstructor>
      TypeApplications: Map<TypeId, MirTypeApplication>
      TypeDefinitions: Map<TypeId, MirTypeDefinition>
      FixedArrays: Map<TypeId, MirFixedArray>
      Crossing: MirCrossingFacts
      Functions: Map<FunctionId, MirFunction>
      ClosureCaptures: Map<FunctionId, Set<LocalId>>
      ImportedFunctions: Map<FunctionId, MirImportedFunction>
      InterfaceMethods: Map<FunctionId, InterfaceId * MirInterface * MirInterfaceMethod>
      Conformances: MirConformance list
      CallableRelations: CallableContract -> RelationDescriptor
      ViewTypes: Set<TypeId>
      BorrowTypes: Set<TypeId>
      CallableTypes: Set<TypeId>
      // Whether a value of the first type can hold a value of the second, callable, type.
      CanHoldCallable: TypeId -> TypeId -> bool
      StableOwnerTypes: Set<TypeId> }

module internal MirBorrow =
    open MirFacts

    let private indexFunction (mutableLocals: Set<LocalId>) (function': MirFunction) =
        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let localTypes =
            (function'.Parameters
             |> List.map (fun parameter -> parameter.LocalId, parameter.Type))
            @ (function'.Blocks
               |> List.collect (fun block ->
                   block.Instructions
                   |> List.choose (function
                       | MirDeclareLocal(local, _, typeId) -> Some(local, typeId)
                       | _ -> None)))
            |> Map.ofList

        let storeCounts =
            function'.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirSnapshotLocal(local, _)
                | MirStoreLocal(local, _) -> Some local
                | _ -> None)
            |> List.countBy id
            |> Map.ofList

        let stableStorage local =
            not (mutableLocals.Contains local) || Map.tryFind local storeCounts = Some 1

        let immutableInitializers =
            function'.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirSnapshotLocal(local, value)
                | MirStoreLocal(local, value) when stableStorage local && Map.tryFind local storeCounts = Some 1 ->
                    Some(local, value)
                | _ -> None)
            |> Map.ofList

        blocks, localTypes, storeCounts, immutableInitializers

    let rec private affineValueFor blocks (scope: AffineScope) visiting (value: MirValue) =
        let value = checkedPredecessorValue blocks value |> Option.defaultValue value

        match value.Kind with
        | MirUnsignedConstant value -> Some(AffineConstant value)
        | MirLoadLocal local when not (Set.contains local visiting) && not (scope.Ineligible.Contains local) ->
            Map.tryFind local scope.Initializers
            |> Option.bind (affineValueFor blocks scope (Set.add local visiting))
            |> Option.orElse (Some(AffineLocal local))
        | MirBinary(left, MirAdd, right) ->
            match affineValueFor blocks scope visiting left, affineValueFor blocks scope visiting right with
            | Some(AffineLocal local), Some(AffineConstant offset)
            | Some(AffineConstant offset), Some(AffineLocal local) when offset <= uint64 System.Int64.MaxValue ->
                Some(AffineLocalPlusConstant(local, int64 offset))
            | Some(AffineLocalPlusConstant(local, current)), Some(AffineConstant offset)
            | Some(AffineConstant offset), Some(AffineLocalPlusConstant(local, current)) when
                offset <= uint64 System.Int64.MaxValue
                && current <= System.Int64.MaxValue - int64 offset
                ->
                Some(AffineLocalPlusConstant(local, current + int64 offset))
            | _ -> None
        | _ -> None


    let private successors =
        function
        | Some(MirInvoke(_, _, success, failure)) -> [ success; failure ]
        | Some(MirBoxCreate(_, _, _, success, failure, initialization))
        | Some(MirSystemBoxAllocate(_, _, _, success, failure, initialization)) ->
            MirInitializationPlan.successors success failure initialization
        | Some(MirListReserve(_, _, success, failure))
        | Some(MirSystemListReserve(_, _, success, failure))
        | Some(MirSmallListAdd(_, _, success, failure))
        | Some(MirSmallListSet(_, _, _, success, failure))
        | Some(MirCheckedBinary(_, _, _, _, success, failure))
        | Some(MirCheckedBinaryFailure(_, _, _, _, _, _, _, success, failure, _, _))
        | Some(MirCheckedRefCount(_, _, _, success, failure))
        | Some(MirTryResult(_, _, success, _, failure))
        | Some(MirBranch(_, success, failure)) -> [ success; failure ]
        | Some(MirInvokeNoPanic(_, _, success))
        | Some(MirGoto success) -> [ success ]
        | Some(MirInvokePanic(_, _, success, panic)) -> [ success; panic ]
        | Some(MirInvokeFailurePanic(_, _, success, failure, panic)) -> [ success; failure; panic ]
        | Some(MirInterfaceInvoke(_, _, _, _, success, failure, _)) -> [ success; failure ]
        | Some(MirInterfaceInvokeNoPanic(_, _, _, _, success, _)) -> [ success ]
        | Some(MirInterfaceInvokePanic(_, _, _, _, success, panic, _)) -> [ success; panic ]
        | Some(MirInterfaceInvokeFailurePanic(_, _, _, _, success, failure, panic, _)) -> [ success; failure; panic ]
        | Some(MirCallableInvoke(_, _, success, failure, panic)) ->
            success :: (failure |> Option.toList) @ (panic |> Option.toList)
        | _ -> []

    let rec private passedLocalRoot (value: MirValue) =
        match value.Kind with
        | MirLoadLocal local -> Some local
        | MirPass(_, _, _, _, nested)
        | MirTransfer(_, _, nested)
        | MirField(nested, _)
        | MirCasePayload(nested, _, _, _) -> passedLocalRoot nested
        | _ -> None

    let private changedArgumentRoots (modes: PassingMode list) (arguments: MirValue list) =
        arguments
        |> List.indexed
        |> List.choose (fun (sourceIndex, argument) ->
            let parameterIndex =
                match argument.Kind with
                | MirPass(index, _, _, _, _) -> index
                | _ -> sourceIndex

            if modes |> List.tryItem parameterIndex = Some Change then
                passedLocalRoot argument
            else
                None)

    let private directChangedRoots (facts: BorrowCallFacts) target arguments =
        let functions = facts.Functions
        let importedFunctions = facts.Imports

        Map.tryFind target functions
        |> Option.map (fun callee -> callee.Parameters |> List.map _.Mode)
        |> Option.orElseWith (fun () -> Map.tryFind target importedFunctions |> Option.map _.ParameterModes)
        |> Option.map (fun modes -> changedArgumentRoots modes arguments)
        |> Option.defaultValue []

    let private interfaceChangedRoots (facts: BorrowCallFacts) target arguments =
        let interfaceMethods = facts.InterfaceMethods

        Map.tryFind target interfaceMethods
        |> Option.map (fun (_, _, method') -> changedArgumentRoots method'.ParameterModes arguments)
        |> Option.defaultValue []

    let private callableChangedRoots (facts: BorrowCallFacts) (callable: MirValue) arguments =
        Map.tryFind callable.Type facts.Definitions
        |> Option.bind (fun definition ->
            match definition.Kind with
            | MirCallable contract -> Some(changedArgumentRoots contract.ParameterModes arguments)
            | _ -> None)
        |> Option.defaultValue []

    let private changedCallRootsInValue (facts: BorrowCallFacts) (root: MirValue) =
        let pending = Stack<MirValue>()
        let changed = ResizeArray<LocalId>()
        pending.Push root

        while pending.Count > 0 do
            let value = pending.Pop()

            match value.Kind with
            | MirCall(target, arguments) -> changed.AddRange(directChangedRoots facts target arguments)
            | MirInterfaceCall(_, _, target, arguments, _) ->
                changed.AddRange(interfaceChangedRoots facts target arguments)
            | MirCallableCall(callable, arguments) -> changed.AddRange(callableChangedRoots facts callable arguments)
            | _ -> ()

            MirValue.children value |> List.iter pending.Push

        changed |> Seq.distinct |> Seq.toList

    let private changedRootsAfterTerminator (facts: BorrowCallFacts) terminator =
        match terminator with
        | Some(MirInvoke(target, arguments, _, _))
        | Some(MirInvokeNoPanic(target, arguments, _))
        | Some(MirInvokePanic(target, arguments, _, _))
        | Some(MirInvokeFailurePanic(target, arguments, _, _, _)) -> directChangedRoots facts target arguments
        | Some(MirInterfaceInvoke(_, _, target, arguments, _, _, _))
        | Some(MirInterfaceInvokeNoPanic(_, _, target, arguments, _, _))
        | Some(MirInterfaceInvokePanic(_, _, target, arguments, _, _, _))
        | Some(MirInterfaceInvokeFailurePanic(_, _, target, arguments, _, _, _, _)) ->
            interfaceChangedRoots facts target arguments
        | Some(MirCallableInvoke(callable, arguments, _, _, _)) -> callableChangedRoots facts callable arguments
        | _ -> []

    // The locals a deferred action captures by `change`: it writes them wherever the
    // cleanup runs.
    let private cleanupChangedRoots (action: MirCleanupAction) =
        match action with
        | MirDeferredThunk(_, captures) ->
            captures
            |> List.choose (fun (local, mode, _, _) -> if mode = Change then Some local else None)
        | MirStaticCleanup _
        | MirIntrinsicCleanup _
        | MirCallableCleanup _
        | MirStaticPlaceCleanup _
        | MirIntrinsicPlaceCleanup _
        | MirCallablePlaceCleanup _ -> []

    let private planChangedRoots (plan: MirCancellationPlan) =
        (plan.Origins |> List.map snd) @ plan.Actions
        |> List.collect cleanupChangedRoots

    // Every local a value may change without a store of it: the root of each `change`
    // pass (an argument, or a closure's or callback's capture) and of each argument a
    // callee's Change parameter receives.
    let private changedRootsInValue facts (root: MirValue) =
        let pending = Stack<MirValue>()
        let passed = ResizeArray<LocalId>()
        pending.Push root

        while pending.Count > 0 do
            let value = pending.Pop()

            match value.Kind, passedLocalRoot value with
            | MirPass(_, Change, _, _, _), Some local -> passed.Add local
            | MirPass(_, Change, _, _, nested), None ->
                // A change pass whose root is not a local place may change any
                // local it loads.
                let loaded = Stack<MirValue>([ nested ])

                while loaded.Count > 0 do
                    let current = loaded.Pop()

                    match current.Kind with
                    | MirLoadLocal local -> passed.Add local
                    | _ -> MirValue.children current |> List.iter loaded.Push
            | _ -> ()

            MirValue.children value |> List.iter pending.Push

        changedCallRootsInValue facts root @ List.ofSeq passed

    let private instructionChangedRoots facts instruction =
        (instructionValues instruction |> List.collect (changedRootsInValue facts))
        @ (match instruction with
           | MirRegisterCleanup(_, action) -> cleanupChangedRoots action
           | MirCancellationSnapshot(_, origins, actions, _, _) ->
               (origins |> List.map snd) @ actions |> List.collect cleanupChangedRoots
           | MirSuspendPoint(_, _, _, _, plan, resumePlan) ->
               planChangedRoots plan
               @ (resumePlan |> Option.toList |> List.collect planChangedRoots)
           | MirDeclareLocal _
           | MirStoreLocal _
           | MirSnapshotLocal _
           | MirStoreField _
           | MirEvaluate _
           | MirRunCleanups _
           | MirRetireLocal _
           | MirStorageDead _
           | MirStorageReclaim _ -> [])

    // The one owner of affine index eligibility (see AffineScope). Stores are the only
    // changes of an eligible local; each has a point that ends the facts naming it.
    let private affineScope
        (facts: BorrowCallFacts)
        (function': MirFunction)
        (pointIds: Dictionary<BlockId * int, PointId>)
        =
        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let ineligible = HashSet<LocalId>()
        let stores = Dictionary<LocalId, ResizeArray<PointId * MirValue option>>()
        let loads = Dictionary<LocalId, HashSet<PointId>>()
        let successorPoints = Dictionary<PointId, PointId list>()

        let add (table: Dictionary<LocalId, ResizeArray<PointId * MirValue option>>) local entry =
            match table.TryGetValue local with
            | true, entries -> entries.Add entry
            | _ -> table[local] <- ResizeArray [ entry ]

        let addLoads point (values: MirValue list) =
            let pending = Stack<MirValue>(values)

            while pending.Count > 0 do
                let value = pending.Pop()

                match value.Kind with
                | MirLoadLocal local ->
                    match loads.TryGetValue local with
                    | true, points -> points.Add point |> ignore
                    | _ -> loads[local] <- HashSet [ point ]
                | _ -> MirValue.children value |> List.iter pending.Push

        for block in function'.Blocks do
            for index, instruction in List.indexed block.Instructions do
                let point = pointIds[(block.Id, index)]
                successorPoints[point] <- [ pointIds[(block.Id, index + 1)] ]

                instructionChangedRoots facts instruction
                |> List.iter (ineligible.Add >> ignore)

                addLoads point (instructionValues instruction)

                match instruction with
                | MirStoreLocal(local, value)
                | MirSnapshotLocal(local, value) -> add stores local (point, Some value)
                | MirStoreField(local, _, _) -> add stores local (point, None)
                | MirDeclareLocal _
                | MirEvaluate _
                | MirRegisterCleanup _
                | MirRunCleanups _
                | MirRetireLocal _
                | MirStorageDead _
                | MirStorageReclaim _
                | MirCancellationSnapshot _
                | MirSuspendPoint _ -> ()

            let terminatorPoint = pointIds[(block.Id, block.Instructions.Length)]

            successorPoints[terminatorPoint] <-
                successors block.Terminator
                |> List.choose (fun target ->
                    match pointIds.TryGetValue((target, 0)) with
                    | true, point -> Some point
                    | _ -> None)

            changedRootsAfterTerminator facts block.Terminator
            |> List.iter (ineligible.Add >> ignore)

            terminatorValues block.Terminator
            |> List.collect (changedRootsInValue facts)
            |> List.iter (ineligible.Add >> ignore)

            addLoads terminatorPoint (terminatorValues block.Terminator)

        let ineligible = Set.ofSeq ineligible

        let storePoints =
            stores
            |> Seq.map (fun (KeyValue(local, entries)) -> local, entries |> Seq.map fst |> Seq.toList)
            |> Map.ofSeq

        let reachableAfter (starts: PointId seq) blocked =
            let reached = HashSet<PointId>()
            let pending = Stack<PointId>()

            for start in starts do
                for next in successorPoints[start] do
                    pending.Push next

            while pending.Count > 0 do
                let point = pending.Pop()

                if point <> blocked && reached.Add point then
                    successorPoints[point] |> List.iter pending.Push

            reached

        let singleStores =
            stores
            |> Seq.choose (fun (KeyValue(local, entries)) ->
                match List.ofSeq entries with
                | [ point, Some value ] when not (ineligible.Contains local) -> Some(local, (point, value))
                | _ -> None)
            |> Map.ofSeq

        // A store of the initializer's local that follows the local's own store and
        // precedes one of its loads makes the initializer stale there. Dropping one
        // local can expose another's leaf, so the filter runs to a fixed point.
        let rec settle (initializers: Map<LocalId, PointId * MirValue>) =
            let scope =
                { Initializers = initializers |> Map.map (fun _ -> snd)
                  Ineligible = ineligible
                  Stores = storePoints }

            let stale =
                initializers
                |> Map.filter (fun local (storePoint, value) ->
                    match affineValueFor blocks scope (Set.singleton local) value with
                    | Some(AffineLocal leaf)
                    | Some(AffineLocalPlusConstant(leaf, _)) ->
                        let between = reachableAfter [ storePoint ] storePoint

                        let changes =
                            Map.tryFind leaf storePoints
                            |> Option.defaultValue []
                            |> List.filter between.Contains

                        not changes.IsEmpty
                        && (match loads.TryGetValue local with
                            | true, points -> (reachableAfter changes storePoint).Overlaps points
                            | _ -> false)
                    | Some(AffineConstant _)
                    | None -> false)

            if stale.IsEmpty then
                scope
            else
                settle (Map.fold (fun current local _ -> Map.remove local current) initializers stale)

        settle singleStores

    // Affine propagation owns only block facts and its queue. The existing entry/root
    // seeding, successor order, intersection joins and sticky AffineCutoff are retained.
    // A fact names only eligible locals (AffineScope), so a store of a named local is
    // the one event that ends it.
    let private collectAffineFacts
        (blocks: Map<BlockId, MirBlock>)
        (scope: AffineScope)
        (pointIds: Dictionary<BlockId * int, PointId>)
        (function': MirFunction)
        =
        let point block index = pointIds[(block, index)]
        let affineValue = affineValueFor blocks scope

        let branchFacts (block: MirBlock) target =
            match block.Terminator with
            | Some(MirBranch({ Kind = MirBinary(left, operation, right) }, success, failure)) ->
                match
                    affineValue Set.empty left,
                    affineValue Set.empty right,
                    operation,
                    target = success,
                    target = failure
                with
                | Some left, Some right, MirNotEqual, true, _
                | Some left, Some right, MirEqual, _, true -> [ AffineNotEqual(left, right) ]
                | Some left, Some right, MirEqual, true, _ -> [ AffineEqual(left, right) ]
                | Some left, Some right, MirLess, true, _ -> [ AffineLessThan(left, right) ]
                | Some left, Some right, MirLessEqual, true, _ -> [ AffineLessOrEqual(left, right) ]
                | _ -> []
            | _ -> []

        let affineValueMentions local =
            function
            | AffineLocal candidate
            | AffineLocalPlusConstant(candidate, _) -> candidate = local
            | AffineConstant _ -> false

        let affineFactMentions local =
            function
            | AffineEqual(left, right)
            | AffineNotEqual(left, right)
            | AffineLessThan(left, right)
            | AffineLessOrEqual(left, right) -> affineValueMentions local left || affineValueMentions local right
            | AffineInterval(value, _, _) -> affineValueMentions local value
            | AffineCutoff -> false

        let factsAfterInstruction facts instruction =
            match instruction with
            | MirSnapshotLocal(local, _)
            | MirStoreLocal(local, _)
            | MirStoreField(local, _, _) -> facts |> Set.filter (affineFactMentions local >> not)
            | _ -> facts

        let factsAfterInstructions facts instructions =
            instructions |> List.fold factsAfterInstruction facts

        let blockById =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let incomingBlocks = Dictionary<BlockId, ResizeArray<BlockId>>()

        for block in function'.Blocks do
            for target in successors block.Terminator do
                match incomingBlocks.TryGetValue target with
                | true, values -> values.Add block.Id
                | _ -> incomingBlocks.Add(target, ResizeArray [ block.Id ])

        let blockFacts = Dictionary<BlockId, Set<AffineFact>>()
        let pendingFacts = Queue<BlockId>()

        for block in function'.Blocks do
            if block.Id = function'.Blocks.Head.Id || not (incomingBlocks.ContainsKey block.Id) then
                blockFacts[block.Id] <- Set.empty
                pendingFacts.Enqueue block.Id

        while pendingFacts.Count > 0 do
            let source = pendingFacts.Dequeue()

            let sourceFacts =
                match blockFacts.TryGetValue source with
                | true, facts -> facts
                | _ -> Set.empty

            match Map.tryFind source blockById with
            | None -> ()
            | Some sourceBlock ->
                let sourceFacts = factsAfterInstructions sourceFacts sourceBlock.Instructions

                for target in successors sourceBlock.Terminator do
                    if blockById.ContainsKey target then
                        let candidate = Set.union sourceFacts (branchFacts sourceBlock target |> Set.ofList)

                        let candidate =
                            if Set.count candidate <= MirDisjointness.maximumFacts then
                                candidate
                            else
                                Set.singleton AffineCutoff

                        let merged =
                            match blockFacts.TryGetValue target with
                            | true, existing when
                                Set.contains AffineCutoff existing || Set.contains AffineCutoff candidate
                                ->
                                Set.singleton AffineCutoff
                            | true, existing -> Set.intersect existing candidate
                            | _ -> candidate

                        if not (blockFacts.ContainsKey target) || merged <> blockFacts[target] then
                            blockFacts[target] <- merged
                            pendingFacts.Enqueue target

        let affineFacts =
            [ for block in function'.Blocks do
                  let mutable facts =
                      match blockFacts.TryGetValue block.Id with
                      | true, value -> value
                      | _ -> Set.empty

                  for index = 0 to block.Instructions.Length do
                      for fact in facts do
                          yield point block.Id index, fact

                      if index < block.Instructions.Length then
                          facts <- factsAfterInstruction facts block.Instructions[index] ]

        affineFacts

    let private startsWith (prefix: PlaceProjection list) (value: PlaceProjection list) =
        prefix.Length <= value.Length && List.take prefix.Length value = prefix

    let private carries (carrier: Place) (stored: Place) =
        carrier.Root = stored.Root && startsWith stored.Projections carrier.Projections

    let private preserves upstream downstream =
        upstream = downstream
        || (downstream = BackingLoan && (upstream = SharedLoan || upstream = ExclusiveLoan))
        || (upstream = ExclusiveLoan && downstream = SharedLoan)

    // Recover original sources with a cache scoped to this forwarding pass. Cache hits
    // are valid only when their dependencies avoid the caller's active loan path.
    // Incomplete cycle answers are never cached; limits and error precedence match
    // the original traversal. Reissued loans consume IDs only after each source resolves.
    // A loan of a place that owns storage (a collection, owner or claim that carries
    // the loans of what it holds, CARRIED-LOAN-CONTAINERS-001) borrows that storage
    // as well as inheriting what it carries; a loan of a view carrier only reborrows
    // what the view carries (`ownsStorage`).
    let private expandLoanSources
        (ownsStorage: Place -> bool)
        (issues: ResizeArray<LoanIssue * ResizeArray<Place>>)
        (imported: (LoanIssue * ResizeArray<Place>) list)
        (guards: (LoanIssue * ResizeArray<Place>) list)
        initialNextLoan
        initialProblem
        =
        let state =
            { Cache = Dictionary<LoanId * Place, Place list * Set<LoanId>>()
              Work = 0L
              NextLoan = initialNextLoan
              Problem = initialProblem }

        let rec originalSources visiting (current: LoanIssue) currentCarriers source =
            let key = current.Loan, source

            match state.Cache.TryGetValue key with
            | true, (sources, dependencies) when
                Set.intersect dependencies (Set.remove current.Loan visiting) |> Set.isEmpty
                ->
                sources, dependencies, true
            | _ ->
                state.Work <- state.Work + int64 imported.Length * 2L + 1L

                if
                    state.Work > int64 QueryLimits.defaults.MaxMirWork
                    || Set.count visiting > QueryLimits.defaults.MaxDepth
                then
                    state.Problem <- Some "MIR061 forwarded relation recovery exceeds the bounded work limit"
                    [ source ], Set.singleton current.Loan, false
                else
                    let sources, dependencies, complete =
                        originalSourcesCore visiting current currentCarriers source

                    if complete then
                        state.Cache[key] <- sources, dependencies

                    sources, dependencies, complete

        and originalSourcesCore visiting (current: LoanIssue) currentCarriers source =
            let candidates =
                imported
                |> List.filter (fun (_, carriers) ->
                    carriers
                    |> Seq.exists (fun carrier -> carries source carrier || carries carrier source))

            let complete =
                candidates
                |> List.forall (fun (issue, _) -> not (Set.contains issue.Loan visiting))

            let upstream =
                candidates
                |> List.filter (fun (issue, _) -> not (Set.contains issue.Loan visiting))

            if upstream.IsEmpty then
                [ source ], Set.singleton current.Loan, complete
            elif ownsStorage source then
                // A loan of storage keeps that storage borrowed and inherits only the
                // loans its own authority preserves; it weakens nothing.
                let inherited, dependencies, complete =
                    upstream
                    |> List.filter (fun (issue, _) -> preserves issue.Kind current.Kind)
                    |> List.fold
                        (fun (sources, dependencies, complete) (issue, carriers) ->
                            let nested, nestedDependencies, nestedComplete =
                                originalSources
                                    (Set.add issue.Loan visiting)
                                    issue
                                    (carriers |> Seq.toList)
                                    issue.Place

                            List.distinct (sources @ nested),
                            Set.union dependencies nestedDependencies,
                            complete && nestedComplete)
                        ([], Set.singleton current.Loan, complete)

                List.distinct (source :: inherited), dependencies, complete
            else
                let siblingKinds =
                    imported
                    |> List.choose (fun (issue, carriers) ->
                        if
                            issue.Point = current.Point
                            && issue.Place = current.Place
                            && (carriers |> Seq.toList) = currentCarriers
                        then
                            Some issue.Kind
                        else
                            None)

                if
                    upstream
                    |> List.exists (fun (issue, _) -> siblingKinds |> List.exists (preserves issue.Kind) |> not)
                then
                    state.Problem <- Some "MIR061 forwarded relation cannot weaken its source loan"

                let matching =
                    upstream |> List.filter (fun (issue, _) -> preserves issue.Kind current.Kind)

                if matching.IsEmpty then
                    state.Problem <- Some "MIR061 forwarded relation cannot weaken its source loan"
                    [ source ], Set.singleton current.Loan, complete
                else
                    let inherited, dependencies, complete =
                        matching
                        |> List.fold
                            (fun (sources, dependencies, complete) (issue, carriers) ->
                                let forwarded =
                                    carriers
                                    |> Seq.tryPick (fun carrier ->
                                        if carries source carrier then
                                            Some
                                                { issue.Place with
                                                    Projections =
                                                        issue.Place.Projections
                                                        @ List.skip carrier.Projections.Length source.Projections }
                                        else
                                            None)
                                    |> Option.defaultValue issue.Place

                                let nested, nestedDependencies, nestedComplete =
                                    originalSources
                                        (Set.add issue.Loan visiting)
                                        issue
                                        (carriers |> Seq.toList)
                                        forwarded

                                List.distinct (sources @ nested),
                                Set.union dependencies nestedDependencies,
                                complete && nestedComplete)
                            ([], Set.singleton current.Loan, complete)

                    let exact =
                        matching
                        |> List.exists (fun (_, carriers) -> carriers |> Seq.exists ((=) source))

                    let sources =
                        if
                            (current.Kind = SharedLoan
                             && (matching |> List.exists (fun (issue, _) -> issue.Kind = ExclusiveLoan)))
                            || (current.Kind = BackingLoan
                                && not (
                                    siblingKinds
                                    |> List.exists (fun kind -> kind = SharedLoan || kind = ExclusiveLoan)
                                )
                                && (matching
                                    |> List.exists (fun (issue, _) ->
                                        issue.Kind = SharedLoan || issue.Kind = ExclusiveLoan)))
                        then
                            [ source ]
                        elif
                            current.Kind = ExclusiveLoan
                            && (matching
                                |> List.forall (fun (_, carriers) ->
                                    carriers |> Seq.exists (fun carrier -> carries source carrier)))
                        then
                            // A selected child borrows through its parent's carrier.
                            // Parent liveness follows child uses; duplicating the child
                            // on inherited backing would compete with that same parent.
                            // Require full carrier containment, never mere overlap.
                            [ source ]
                        elif exact then
                            inherited
                        else
                            source :: inherited

                    List.distinct sources, dependencies, complete

        issues.Clear()

        for issue, carriers in imported do
            let carriers = carriers |> Seq.toList

            let sources, _, _ =
                originalSources (Set.singleton issue.Loan) issue carriers issue.Place

            for index, source in sources |> List.indexed do
                let issue =
                    if index = 0 then
                        { issue with Place = source }
                    else
                        let loan = LoanId.create state.NextLoan
                        state.NextLoan <- state.NextLoan + 1

                        { issue with
                            Loan = loan
                            Origin = OriginId.create (LoanId.value loan)
                            Place = source }

                issues.Add(issue, ResizeArray carriers)

        for issue, carriers in guards do
            issues.Add(issue, ResizeArray carriers)

        state.NextLoan, state.Problem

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
    let private effectiveInterfaceRelations (context: BorrowBoundaryFacts) subject interfaceId interfaceArguments slot =
        match Map.tryFind slot context.Calls.InterfaceMethods with
        | Some(owner, _, method') when owner = interfaceId ->
            let relations =
                (match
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
                 | ExactConformance(conformance, _) ->
                     RelationDescriptor.instantiateAssociated
                         conformance.AssociatedRelations
                         method'.RelationApplications
                         method'.Relations
                     |> Result.toOption
                 | NoExactConformance
                 | AmbiguousExactConformance -> None)
                |> Option.orElseWith (fun () ->
                    if method'.RelationApplications.IsEmpty then
                        Some method'.Relations
                    else
                        None)

            relations
            |> Option.map (fun relations ->
                interfaceMethodSignature method',
                method'.ResultType,
                relations,
                appliedAccessSummary false method'.AccessSummary)
        | _ -> None

    let private callable (context: BorrowCallFacts) target arguments =
        match Map.tryFind target context.Functions with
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

    // The compiler-owned contract of a storage owner's creation. A single-value owner
    // (Box.Create, Shared.Create) takes its payload by Take, and the payload transfers
    // into the owner, which carries its dependencies while it or a claim to it lives
    // (BA1, CARRIED-LOAN-CONTAINERS-001). A collection's creation (List.Create from a
    // capacity) owns fresh, empty storage. The other arguments (the allocator, a
    // discharge witness, a capacity) back nothing.
    let private ownerCreation ownerType (arguments: MirValue list) =
        let modes =
            arguments
            |> List.map (fun argument ->
                match argument.Kind with
                | MirPass(_, mode, _, _, _) -> mode
                | _ -> Look)

        let result = { Root = ResultRoot; Path = [] }

        let relations =
            match modes with
            | Take :: _ -> [ BackedBy(result, [ { Root = ParameterRoot 0; Path = [] } ]) ]
            | _ -> [ Owned result ]
            |> RelationDescriptor.create
            |> Result.defaultWith (fun _ -> invalidOp "invalid storage owner creation contract")

        Some(BoundarySignature.create false None modes, ownerType, relations, None, arguments)

    let private terminatorCall (context: BorrowBoundaryFacts) =
        function
        | Some(MirInvoke(target, arguments, _, _))
        | Some(MirInvokeNoPanic(target, arguments, _))
        | Some(MirInvokePanic(target, arguments, _, _))
        | Some(MirInvokeFailurePanic(target, arguments, _, _, _)) -> callable context.Calls target arguments
        | Some(MirInterfaceInvoke(subject, interfaceId, target, arguments, _, _, interfaceArguments))
        | Some(MirInterfaceInvokeNoPanic(subject, interfaceId, target, arguments, _, interfaceArguments))
        | Some(MirInterfaceInvokePanic(subject, interfaceId, target, arguments, _, _, interfaceArguments))
        | Some(MirInterfaceInvokeFailurePanic(subject, interfaceId, target, arguments, _, _, _, interfaceArguments)) ->
            effectiveInterfaceRelations context subject interfaceId interfaceArguments target
            |> Option.map (fun ((signature: BoundarySignature), resultType, relations, accessSummary) ->
                signature, resultType, relations, accessSummary, arguments)
        | Some(MirCallableInvoke(callable, arguments, _, _, _)) -> callableValue context.Calls callable arguments
        | Some(MirBoxCreate(_, ownerType, arguments, _, _, None))
        | Some(MirSystemBoxAllocate(_, ownerType, arguments, _, _, None)) -> ownerCreation ownerType arguments
        | _ -> None

    // Point IDs and recovery graphs are cached per root verification. Allocate points
    // in body/block/instruction order, including a terminal exit slot; never share these
    // local point allocation state between separate root verification calls.
    let private pointsFor
        (functionPoints: Dictionary<FunctionId, Dictionary<BlockId * int, PointId>>)
        (body: MirFunction)
        =
        match functionPoints.TryGetValue body.FunctionId with
        | true, points -> points
        | _ ->
            let points = Dictionary<BlockId * int, PointId>()

            for block in body.Blocks do
                for index = 0 to block.Instructions.Length + 1 do
                    points[(block.Id, index)] <- PointId.create points.Count

            functionPoints.Add(body.FunctionId, points)
            points

    let private graphFor
        (context: BorrowBoundaryFacts)
        (functionPoints: Dictionary<FunctionId, Dictionary<BlockId * int, PointId>>)
        (recoveryGraphs: Dictionary<FunctionId, BorrowStoreGraph>)
        (body: MirFunction)
        =
        let pointsFor = pointsFor functionPoints
        let terminatorCall = terminatorCall context

        match recoveryGraphs.TryGetValue body.FunctionId with
        | true, graph -> graph
        | _ ->
            let points = pointsFor body
            let point block index = points[(block, index)]

            let entries =
                [ for block in body.Blocks do
                      for index, instruction in List.indexed block.Instructions do
                          yield point block.Id index, (Some instruction, instructionValues instruction)

                      yield point block.Id block.Instructions.Length, (None, terminatorValues block.Terminator)

                      if block.Terminator.IsSome && (successors block.Terminator).IsEmpty then
                          yield point block.Id (block.Instructions.Length + 1), (None, []) ]
                |> Map.ofList

            let terminators =
                body.Blocks
                |> List.map (fun block -> point block.Id block.Instructions.Length, block.Terminator)
                |> Map.ofList

            let predecessors =
                [ for block in body.Blocks do
                      for index = 0 to block.Instructions.Length - 1 do
                          yield point block.Id index, point block.Id (index + 1)

                      if block.Terminator.IsSome && (successors block.Terminator).IsEmpty then
                          yield point block.Id block.Instructions.Length, point block.Id (block.Instructions.Length + 1)

                      for target in successors block.Terminator do
                          match points.TryGetValue((target, 0)) with
                          | true, targetPoint -> yield point block.Id block.Instructions.Length, targetPoint
                          | _ -> () ]
                |> List.groupBy snd
                |> List.map (fun (target, values) -> target, List.map fst values)
                |> Map.ofList

            let initializers =
                body.Blocks
                |> List.collect _.Instructions
                |> List.choose (function
                    | MirSnapshotLocal(local, value)
                    | MirStoreLocal(local, value) -> Some(local, value)
                    | _ -> None)
                |> List.groupBy fst
                |> List.map (fun (local, values) -> local, List.map snd values)
                |> Map.ofList

            let capturedEnvironments root =
                let pending = Stack<MirValue>()
                let visited = HashSet<LocalId>()
                let found = ResizeArray<FunctionId * MirValue list>()
                pending.Push root

                while pending.Count > 0 do
                    let value = pending.Pop()

                    match value.Kind with
                    | MirClosedThunk(target, captures, _, _, _) ->
                        found.Add(target, List.map snd captures)
                        captures |> List.iter (snd >> pending.Push)
                    | MirLoadLocal local when visited.Add local ->
                        Map.tryFind local initializers |> Option.iter (List.iter pending.Push)
                    | _ -> MirValue.children value |> List.iter pending.Push

                found |> Seq.toList

            let environments =
                entries
                |> Map.map (fun at (_, roots) ->
                    let found = ResizeArray<FunctionId * MirValue list>()
                    let pending = Stack<MirValue>(roots)

                    while pending.Count > 0 do
                        let value = pending.Pop()

                        match value.Kind with
                        | MirCall(_, arguments)
                        | MirInterfaceCall(_, _, _, arguments, _) ->
                            arguments |> List.collect capturedEnvironments |> found.AddRange
                        | MirCallableCall(callable, arguments) ->
                            callable :: arguments |> List.collect capturedEnvironments |> found.AddRange
                        | _ -> ()

                        MirValue.children value |> List.iter pending.Push

                    match Map.tryFind at terminators with
                    | Some(Some(MirCallableInvoke(callable, arguments, _, _, _))) ->
                        callable :: arguments |> List.collect capturedEnvironments |> found.AddRange
                    | Some terminator ->
                        terminatorCall terminator
                        |> Option.iter (fun (_, _, _, _, arguments) ->
                            arguments |> List.collect capturedEnvironments |> found.AddRange)
                    | None -> ()

                    found |> Seq.toList)

            let graph =
                { FunctionBody = body
                  BlocksById = body.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList
                  Initializers =
                    initializers
                    |> Map.toList
                    |> List.choose (function
                        | local, [ value ] -> Some(local, value)
                        | _ -> None)
                    |> Map.ofList
                  Affine = affineScope context.Calls body points
                  Entry = point body.Blocks.Head.Id 0
                  Exits =
                    body.Blocks
                    |> List.choose (fun block ->
                        if block.Terminator.IsSome && (successors block.Terminator).IsEmpty then
                            Some(point block.Id (block.Instructions.Length + 1))
                        else
                            None)
                  Predecessors = predecessors
                  Entries = entries
                  Terminators = terminators
                  Environments = environments }

            recoveryGraphs.Add(body.FunctionId, graph)
            graph

    // Run the one relation solver and translate its ordered errors/witnesses into MIR
    // diagnostics. Loan/carrier order remains the collection order; no second solve or
    // witness search is introduced by this boundary.
    let private solveBoundaryLoans
        (function': MirFunction)
        (pointIds: Dictionary<BlockId * int, PointId>)
        (issues: ResizeArray<LoanIssue * ResizeArray<Place>>)
        (unprovenIndexSources: ResizeArray<Place>)
        (input: RelationInput)
        =
        let mutable problem = None
        let conflicts = ResizeArray<BorrowConflict>()
        let suspensionConflicts = ResizeArray<SuspensionConflict>()
        let solution = Relations.solve input

        if not solution.Errors.IsEmpty then
            let missingIndexProof =
                unprovenIndexSources |> Seq.countBy id |> Seq.exists (snd >> (<) 1)

            problem <-
                Some(
                    if
                        solution.Errors
                        |> List.exists (function
                            | NoSuspendAcrossSuspension _
                            | MissingRetainedSuspensionBacking _ -> true
                            | _ -> false)
                    then
                        let demand =
                            solution.Errors
                            |> List.pick (function
                                | NoSuspendAcrossSuspension(_, place)
                                | MissingRetainedSuspensionBacking(_, place) -> Some place
                                | _ -> None)

                        $"MIR052 local #{LocalId.value demand.Root} cannot cross suspension without an await-valid backing"
                    elif
                        solution.Errors
                        |> List.exists (function
                            | UnsatisfiedCrossingDemand _
                            | ContradictoryCrossingEvidence _
                            | InvalidCrossingPoint _ -> true
                            | _ -> false)
                    then
                        "MIR080 crossing requirement is not proven"
                    elif missingIndexProof then
                        "MIR061 cannot prove dynamic fixed-array indices are disjoint; missing: distinct bounded indices"
                    else
                        "MIR061 conflicting imported boundary relation"
                )

            let location point =
                pointIds |> Seq.find (fun pair -> pair.Value = point) |> (fun pair -> pair.Key)

            for error in solution.Errors do
                let conflict =
                    match error with
                    | NoSuspendAcrossSuspension(point, place) -> Some(point, place, NoSuspendRequirement)
                    | MissingRetainedSuspensionBacking(point, place) ->
                        Some(point, place, RetainedSharedBackingRequirement)
                    | UnsatisfiedSuspensionContext(point, place, fact) -> Some(point, place, ContextRequirement fact)
                    | _ -> None

                conflict
                |> Option.iter (fun (point, place, requirement) ->
                    suspensionConflicts.Add
                        { FunctionId = function'.FunctionId
                          Place = place
                          Location = location point
                          Requirement = requirement })

            let addConflict error point loan lastUse =
                issues
                |> Seq.tryFind (fun (issue, _) -> issue.Loan = loan)
                |> Option.iter (fun (issue, carriers) ->
                    let item = carriers |> Seq.tryHead |> Option.defaultValue issue.Place

                    let backings =
                        issues
                        |> Seq.choose (fun (candidate, candidateCarriers) ->
                            if
                                candidate.Kind = BackingLoan
                                && candidate.Point = issue.Point
                                && candidateCarriers.Contains item
                            then
                                let place = candidate.Place

                                Some(
                                    place,
                                    (function'.Parameters
                                     |> List.tryFindIndex (fun parameter -> parameter.LocalId = place.Root))
                                )
                            else
                                None)
                        |> Seq.distinct
                        |> Seq.toList

                    conflicts.Add
                        { FunctionId = function'.FunctionId
                          Error = error
                          Source = issue.Place
                          SourceParameterIndex =
                            function'.Parameters
                            |> List.tryFindIndex (fun parameter -> parameter.LocalId = issue.Place.Root)
                          Backings = backings
                          Item = item
                          LoanKind = issue.Kind
                          IssuedAt = issue.Point
                          IssuedLocation = location issue.Point
                          WitnessUse = lastUse
                          WitnessUseLocation = lastUse |> Option.map location
                          ConflictAt = point
                          ConflictLocation = location point })

            for error, loan, lastUse in solution.ConflictWitnesses do
                match error with
                | ConflictingLoans(point, left, right) ->
                    if loan = left || loan = right then
                        addConflict error point loan lastUse
                | ConflictingAccess(point, candidate, _)
                | InvalidatedLiveBacking(point, candidate, _) when candidate = loan ->
                    addConflict error point loan lastUse
                | _ -> ()

        // A conflicting loan, access or invalidated backing and an unproven crossing are
        // the program's errors even when the solver pairs no witness with them; they are
        // reported at their point. Structural relation errors remain invariants.
        let rules =
            solution.Errors
            |> List.choose (function
                | UnsatisfiedCrossingDemand(point, _, _) -> Some(UnprovenCrossingRequirement, point)
                | ConflictingLoans(point, _, _)
                | ConflictingAccess(point, _, _)
                | InvalidatedLiveBacking(point, _, _) when conflicts.Count = 0 -> Some(UnwitnessedBorrowConflict, point)
                | _ -> None)
            |> List.distinct
            |> List.map (fun (rule, point) ->
                { Rule = rule
                  FunctionId = function'.FunctionId
                  Location = pointIds |> Seq.tryFind (fun pair -> pair.Value = point) |> Option.map _.Key
                  SourceLocal = None })

        problem,
        { Borrows = conflicts |> Seq.toList
          Suspensions = suspensionConflicts |> Seq.toList
          Rules = rules }

    // The place a value names: a local with its field, case-payload and view steps.
    // `element` resolves the forms this walk does not name (an element of a fixed
    // array for call arguments); `place` resolves none of them.
    let rec private placeWith element (typeDefinitions: Map<TypeId, MirTypeDefinition>) projections (value: MirValue) =
        let place = placeWith element

        match value.Kind with
        | MirLoadLocal local ->
            Some
                { Root = local
                  Projections = projections }
        | MirField(receiver, field) ->
            match Map.tryFind receiver.Type typeDefinitions with
            | Some { Kind = MirView _ }
            | Some { Kind = MirMutView _ } -> place typeDefinitions projections receiver
            | _ -> place typeDefinitions (FieldProjection field :: projections) receiver
        | MirCasePayload(receiver, caseId, field, _) ->
            place typeDefinitions (CaseFieldProjection(caseId, field) :: projections) receiver
        | MirPass(_, _, _, _, nested)
        | MirTransfer(_, _, nested)
        | MirOpaquePack(_, nested)
        | MirErasedPack(_, _, nested)
        | MirUnary(MirViewRead, nested)
        | MirUnary((MirPointerReinterpret | MirViewFromRaw _ | MirMutViewFromRaw _ | MirStringAsBytes | MirMutableSpanAsSpan | MirSpanAsPointer | MirMutableSpanAsPointer | MirOwnedArrayAsPointer | MirSpanUtf8View | MirSpanIter | MirMutableSpanIter | MirMutableSpanMut | MirFixedArrayAsSpan | MirFixedArrayAsMutableSpan | MirListAsSpan | MirListAsMutableSpan | MirListIntoIter | MirSmallListIntoIter | MirSmallListAsSpan | MirSmallListAsMutableSpan),
                   nested) -> place typeDefinitions projections nested
        | MirBinary(nested, (MirSpanFromRaw _ | MirMutableSpanFromRaw _), _) -> place typeDefinitions projections nested
        | _ -> element projections value

    let private place typeDefinitions projections value =
        placeWith (fun _ _ -> None) typeDefinitions projections value


    let rec private appendProjections (typeDefinitions: Map<TypeId, MirTypeDefinition>) typeId names projections =
        match names with
        | [] -> Some projections
        | name :: rest ->
            match Map.tryFind typeId typeDefinitions with
            | Some { Kind = MirView payload }
            | Some { Kind = MirMutView payload } -> appendProjections typeDefinitions payload names projections
            | Some { Kind = (MirStruct | MirViewStruct | MirTuple _ | MirOpaque _)
                     Fields = fields } ->
                fields
                |> List.tryFind (fun field -> field.Name = name)
                |> Option.bind (fun field ->
                    appendProjections typeDefinitions field.Type rest (projections @ [ FieldProjection field.FieldId ]))
            | Some definition when definition.Kind = MirUnion || definition.Kind = MirEnum ->
                definition.Cases
                |> List.tryFind (fun case -> case.Name = name)
                |> Option.bind (fun case ->
                    if case.Fields.Length = 1 then
                        let field = case.Fields.Head

                        let rest =
                            match rest with
                            | fieldName :: fieldRest when fieldName = field.Name -> fieldRest
                            | _ -> rest

                        appendProjections
                            typeDefinitions
                            field.Type
                            rest
                            (projections @ [ CaseFieldProjection(case.CaseId, field.FieldId) ])
                    else
                        match rest with
                        | [] -> Some projections
                        | fieldName :: fieldRest ->
                            case.Fields
                            |> List.tryFind (fun field -> field.Name = fieldName)
                            |> Option.bind (fun field ->
                                appendProjections
                                    typeDefinitions
                                    field.Type
                                    fieldRest
                                    (projections @ [ CaseFieldProjection(case.CaseId, field.FieldId) ])))
            | _ -> None


    let private directCall (boundaryFacts: BorrowBoundaryFacts) (value: MirValue) =
        let callable = callable boundaryFacts.Calls
        let effectiveInterfaceRelations = effectiveInterfaceRelations boundaryFacts

        match value.Kind with
        | MirCall(target, arguments) -> callable target arguments
        | MirInterfaceCall(subject, interfaceId, target, arguments, interfaceArguments) ->
            effectiveInterfaceRelations subject interfaceId interfaceArguments target
            |> Option.map (fun ((signature: BoundarySignature), resultType, relations, accessSummary) ->
                signature, resultType, relations, accessSummary, arguments)
        | MirCallableCall(callable, arguments) -> callableValue boundaryFacts.Calls callable arguments
        | _ -> None


    let private compilerKnownLoan (typeDefinitions: Map<TypeId, MirTypeDefinition>) (loanValue: MirValue) =
        match loanValue.Kind with
        | MirUnary((MirBoxGet | MirBoxGetMut as operation), operand) ->
            Some(
                operand,
                [ if operation = MirBoxGet then
                      SharedLoan
                  else
                      ExclusiveLoan
                      BackingLoan ],
                []
            )
        | MirUnary(MirSharedGet, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
        | MirUnary(MirMutableSpanAsSpan, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
        | MirUnary(MirSpanAsPointer, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
        | MirUnary(MirMutableSpanAsPointer, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
        | MirUnary(MirOwnedArrayAsPointer, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
        | MirUnary(MirViewFromRaw _, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
        | MirUnary(MirMutViewFromRaw _, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
        | MirUnary(MirStringAsBytes, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
        | MirUnary(MirSpanUtf8View, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
        | MirUnary(MirFixedArrayAsSpan, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
        | MirUnary(MirFixedArrayAsMutableSpan, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
        | MirUnary(MirListAsSpan, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
        | MirUnary(MirListAsMutableSpan, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
        | MirUnary(MirSmallListAsSpan, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
        | MirUnary(MirSmallListAsMutableSpan, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
        | MirUnary((MirSpanIter | MirMutableSpanIter), operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
        | MirUnary(MirMutableSpanMut, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
        | MirUnary(MirSpanNext, operand) -> Some(operand, [ SharedLoan; BackingLoan ], OptionSemanticRoles.payloadPath)
        | MirUnary(MirMutableSpanNext, operand) ->
            Some(operand, [ ExclusiveLoan; BackingLoan ], OptionSemanticRoles.payloadPath)
        | MirBinary(operand, (MirSpanPrefix | MirSpanSuffix | MirSpanSlice | MirMutableSpanSlice), _) ->
            let exclusive =
                match Map.tryFind loanValue.Type typeDefinitions |> Option.map _.Kind with
                | Some(MirMutableSpan _) -> true
                | _ -> false

            Some(operand, [ (if exclusive then ExclusiveLoan else SharedLoan); BackingLoan ], [])
        | MirBinary(operand, MirSpanFromRaw _, _) -> Some(operand, [ SharedLoan; BackingLoan ], [])
        | MirBinary(operand, MirMutableSpanFromRaw _, _) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
        | MirBinary(operand, operation, _) when
            operation = MirSpanGetChecked
            || operation = MirMutableSpanGetChecked
            || operation = MirMutableSpanGetMutChecked
            || operation = MirFixedArrayGetChecked
            || operation = MirFixedArrayGetMutChecked
            || operation = MirListGetChecked
            ->
            Some(
                operand,
                [ if
                      operation = MirMutableSpanGetMutChecked
                      || operation = MirFixedArrayGetMutChecked
                  then
                      ExclusiveLoan
                  else
                      SharedLoan
                  BackingLoan ],
                OptionSemanticRoles.payloadPath
            )
        | MirBinary(operand, MirFixedArrayIndex, _) when
            Map.tryFind loanValue.Type typeDefinitions
            |> Option.exists (fun definition ->
                match definition.Kind with
                | MirView _
                | MirMutView _ -> true
                | _ -> false)
            ->
            let authority =
                match Map.tryFind loanValue.Type typeDefinitions |> Option.map _.Kind with
                | Some(MirMutView _) -> ExclusiveLoan
                | _ -> SharedLoan

            Some(operand, [ authority; BackingLoan ], [])
        | _ -> None

    // The place a compiler-known view borrows: its operand's place, narrowed to the
    // element or prefix that a constant or affine index selects.
    let private compilerKnownLoanSource affineValue (loanValue: MirValue) (source: Place) =
        match loanValue.Kind with
        | MirBinary(_,
                    (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex),
                    { Kind = MirUnsignedConstant index }) when index <= uint64 System.Int32.MaxValue ->
            { source with
                Projections = source.Projections @ [ IndexProjection(int index) ] }
        | MirBinary(_, (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex), index) ->
            match affineValue Set.empty index with
            | Some index ->
                { source with
                    Projections = source.Projections @ [ AffineIndexProjection index ] }
            | None -> source
        | MirBinary(_, MirSpanPrefix, count) ->
            match affineValue Set.empty count with
            | Some finish ->
                { source with
                    Projections =
                        source.Projections
                        @ [ AffineRangeProjection
                                { Start = AffineConstant 0UL
                                  EndExclusive = finish } ] }
            | None -> source
        | _ -> source


    let rec private storedViewPaths
        (builtins: BuiltinTypes)
        (boundaryBorrowTypes: Set<TypeId>)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        visiting
        typeId
        =
        let canCarryBorrow _ typeId =
            typeId = builtins.StringView || boundaryBorrowTypes.Contains typeId

        if not (canCarryBorrow Set.empty typeId) then
            []
        elif Set.contains typeId visiting then
            [ [] ]
        else
            let fields =
                match Map.tryFind typeId typeDefinitions with
                | Some { Kind = (MirStruct | MirViewStruct | MirTuple _)
                         Fields = fields } ->
                    fields
                    |> List.collect (fun field ->
                        storedViewPaths
                            builtins
                            boundaryBorrowTypes
                            typeDefinitions
                            (Set.add typeId visiting)
                            field.Type
                        |> List.map (fun path -> FieldProjection field.FieldId :: path))
                | _ -> []

            if fields.IsEmpty then [ [] ] else fields


    let rec private typeAtPlace
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        typeId
        projections
        =
        match projections with
        | [] -> Some typeId
        | FieldProjection field :: rest ->
            Map.tryFind typeId typeDefinitions
            |> Option.bind (fun definition ->
                definition.Fields
                |> List.tryFind (_.FieldId >> (=) field)
                |> Option.bind (fun field -> typeAtPlace typeDefinitions fixedArrays field.Type rest))
        | CaseFieldProjection(caseId, fieldId) :: rest ->
            Map.tryFind typeId typeDefinitions
            |> Option.bind (fun definition ->
                definition.Cases
                |> List.tryFind (_.CaseId >> (=) caseId)
                |> Option.bind (fun case ->
                    case.Fields
                    |> List.tryFind (_.FieldId >> (=) fieldId)
                    |> Option.bind (fun field -> typeAtPlace typeDefinitions fixedArrays field.Type rest)))
        | (IndexProjection _ | RangeProjection _ | AffineIndexProjection _ | AffineRangeProjection _) :: rest ->
            Map.tryFind typeId fixedArrays
            |> Option.map _.ElementTypeId
            |> Option.orElseWith (fun () ->
                Map.tryFind typeId typeDefinitions
                |> Option.bind (fun definition ->
                    match definition.Kind with
                    | MirOwnedArray payload -> Some payload
                    | _ -> None))
            |> Option.bind (fun payload -> typeAtPlace typeDefinitions fixedArrays payload rest)


    let rec private selectCarrierPath selection path =
        match selection, path with
        | [], path -> Some path
        | _, [] -> Some []
        | selected :: selection, carried :: path when selected = carried -> selectCarrierPath selection path
        | IndexProjection index :: selection, RangeProjection(first, finish) :: path when
            index >= 0 && first <= uint64 index && uint64 index < finish
            ->
            selectCarrierPath selection path
        | AffineIndexProjection _ :: selection, (RangeProjection _ | IndexProjection _) :: path ->
            selectCarrierPath selection path
        | RangeProjection(first, finish) :: selection, IndexProjection index :: path when
            index >= 0 && first <= uint64 index && uint64 index < finish
            ->
            selectCarrierPath selection path
        | RangeProjection(first, finish) :: selection, RangeProjection(otherFirst, otherFinish) :: path when
            first < otherFinish && otherFirst < finish
            ->
            selectCarrierPath selection path
        | _ -> None


    let private selectedCarrier prefix selection path =
        selectCarrierPath selection path |> Option.map (fun path -> prefix @ path)


    let private changedCapturePlaces (context: BorrowRecoveryFacts) (_, captures: MirValue list) : Place list =
        let canCarryBorrow _ typeId =
            typeId = context.Builtins.StringView || context.BorrowTypes.Contains typeId

        let place = place context.Boundary.Calls.Definitions

        captures
        |> List.choose (fun capture ->
            match capture.Kind with
            | MirPass(_, Change, _, _, passed) when canCarryBorrow Set.empty passed.Type -> place [] passed
            | _ -> None)


    let private containsCallableCall root =
        let pending = Stack<MirValue>()
        pending.Push root
        let mutable found = false

        while pending.Count > 0 && not found do
            let value = pending.Pop()

            match value.Kind with
            | MirCallableCall _ -> found <- true
            | _ -> MirValue.children value |> List.iter pending.Push

        found


    let private storesReaching (context: BorrowRecoveryFacts) (graph: BorrowStoreGraph) at local selection =
        let reachingStores = context.ReachingStores
        let changedCallRootsInValue = changedCallRootsInValue context.Boundary.Calls
        let changedRootsAfterTerminator = changedRootsAfterTerminator context.Boundary.Calls
        let changedCapturePlaces = changedCapturePlaces context
        let key = graph.FunctionBody.FunctionId, at, local, selection

        match reachingStores.TryGetValue key with
        | true, result -> result
        | _ ->
            let pending = Stack<PointId>()
            let visited = HashSet<PointId>()
            let stores = ResizeArray<PointId * MirValue * PlaceProjection list>()
            let mutations = ResizeArray<PointId>()
            let mutable unknown = false
            let mutable reachedEntry = false

            let previous at =
                if at = graph.Entry then
                    reachedEntry <- true

                    if
                        not (
                            graph.FunctionBody.Parameters
                            |> List.exists (fun parameter -> parameter.LocalId = local)
                        )
                    then
                        unknown <- true

                match Map.tryFind at graph.Predecessors with
                | Some values -> values |> List.iter pending.Push
                | None when at <> graph.Entry -> unknown <- true
                | None -> ()

            previous at

            while pending.Count > 0 do
                let at = pending.Pop()

                if visited.Add at then
                    let instruction, roots = graph.Entries[at]

                    let unknownCaptures =
                        List.exists containsCallableCall roots
                        || (match Map.tryFind at graph.Terminators with
                            | Some(Some(MirCallableInvoke _)) -> true
                            | _ -> false)

                    let changed =
                        roots
                        |> List.collect changedCallRootsInValue
                        |> List.append (
                            Map.tryFind at graph.Terminators
                            |> Option.map changedRootsAfterTerminator
                            |> Option.defaultValue []
                        )
                        |> List.append (graph.Environments[at] |> List.collect changedCapturePlaces |> List.map _.Root)

                    match instruction with
                    | _ when unknownCaptures || List.contains local changed ->
                        unknown <- true
                        mutations.Add at
                        previous at
                    | Some(MirSnapshotLocal(target, value))
                    | Some(MirStoreLocal(target, value)) when target = local -> stores.Add(at, value, [])
                    | Some(MirStoreField(target, [], _)) when target = local ->
                        // An admitted empty path writes through a MutView; it does
                        // not replace the carrier descriptor or its provenance.
                        previous at
                    | Some(MirStoreField(target, path, value)) when target = local ->
                        let path = path |> List.map (snd >> FieldProjection)

                        if selectCarrierPath selection path |> Option.isSome then
                            stores.Add(at, value, path)

                        if not (startsWith path selection) then
                            previous at
                    | Some(MirDeclareLocal(target, _, _)) when target = local -> unknown <- true
                    | _ -> previous at

            let result =
                stores |> Seq.toList,
                (unknown || (stores.Count = 0 && not reachedEntry)),
                reachedEntry,
                mutations |> Seq.toList

            reachingStores.Add(key, result)
            result


    let private chargeOwnerPaths (recoveryProblem: BorrowRecoveryProblem) (state: BorrowOwnerPathState) amount =
        state.Work <- state.Work + amount

        if state.Work > QueryLimits.defaults.MaxMirWork then
            RecoveryProblem.set recoveryProblem
            <| Some "MIR061 stable owner paths exceed the bounded work limit"

            state.Cutoff <- true

        not state.Cutoff


    let private stableOwnerPaths
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (stableOwnerTypes: Set<TypeId>)
        (recoveryProblem: BorrowRecoveryProblem)
        (state: BorrowOwnerPathState)
        typeId
        =
        let chargeOwnerPaths = chargeOwnerPaths recoveryProblem state

        let rec paths visiting typeId =
            if not (chargeOwnerPaths 1) || Set.count visiting > QueryLimits.defaults.MaxDepth then
                RecoveryProblem.set recoveryProblem
                <| Some "MIR061 stable owner paths exceed the bounded work limit"

                state.Cutoff <- true
                []
            elif not (stableOwnerTypes.Contains typeId) || Set.contains typeId visiting then
                []
            else
                let visiting = Set.add typeId visiting

                match Map.tryFind typeId typeDefinitions with
                | Some { Kind = MirOwnedArray _ } -> [ [] ]
                | Some { Kind = MirOpaque payload }
                | Some { Kind = MirShared payload }
                | Some { Kind = MirBox payload } -> paths visiting payload
                | Some definition ->
                    let found = ResizeArray<PlaceProjection list>()
                    let mutable fields = definition.Fields

                    while not state.Cutoff && not fields.IsEmpty do
                        let field = fields.Head
                        fields <- fields.Tail
                        let mutable nested = paths visiting field.Type

                        while not state.Cutoff && not nested.IsEmpty do
                            let path = nested.Head
                            nested <- nested.Tail

                            if chargeOwnerPaths (1 + path.Length) then
                                found.Add(FieldProjection field.FieldId :: path)

                    found |> Seq.toList
                | None -> []

        paths Set.empty typeId


    let private allocationRepeats
        (recoveryProblem: BorrowRecoveryProblem)
        (repeatedAllocations: Dictionary<PointId, bool>)
        (graph: BorrowStoreGraph)
        producer
        =
        match repeatedAllocations.TryGetValue producer with
        | true, repeated -> repeated
        | _ ->
            let pending =
                Queue<PointId>(Map.tryFind producer graph.Predecessors |> Option.defaultValue [])

            let visited = HashSet<PointId>()
            let mutable repeated = false
            let mutable work = 0

            while pending.Count > 0 && not repeated do
                work <- work + 1

                if work > QueryLimits.defaults.MaxMirWork then
                    RecoveryProblem.set recoveryProblem
                    <| Some "MIR061 stable backing cycle recovery exceeds the bounded work limit"

                    repeated <- true
                else
                    let current = pending.Dequeue()

                    if current = producer then
                        repeated <- true
                    elif visited.Add current then
                        Map.tryFind current graph.Predecessors
                        |> Option.defaultValue []
                        |> List.iter pending.Enqueue

            repeatedAllocations[producer] <- repeated
            repeated


    let private stableOwnerSources (context: BorrowRecoveryFacts) repeatedAllocations at root selection =
        let function' = context.Function
        let graphFor = graphFor context.Boundary context.FunctionPoints context.Graphs
        let recoveryProblem = context.Problem
        let storesReaching = storesReaching context
        let blocks = context.Blocks
        let typeDefinitions = context.Boundary.Calls.Definitions
        let point block index = context.PointIds[(block, index)]
        let allocationRepeats = allocationRepeats recoveryProblem repeatedAllocations
        let mutableLocals = context.MutableLocals
        let storeCounts = context.StoreCounts
        let graph = graphFor function'
        let mutable work = 0

        let rec resolve visiting at fallback selection (value: MirValue) =
            work <- work + 1

            if
                work > QueryLimits.defaults.MaxMirWork
                || Set.count visiting > QueryLimits.defaults.MaxDepth
            then
                RecoveryProblem.set recoveryProblem
                <| Some "MIR061 stable backing recovery exceeds the bounded work limit"

                None
            else
                match value.Kind with
                | MirTransfer(_, _, nested)
                | MirPass(_, _, _, _, nested)
                | MirOpaquePack(_, nested) -> resolve visiting at fallback selection nested
                | MirField(nested, field) -> resolve visiting at fallback (FieldProjection field :: selection) nested
                | MirProduct(_, fields) ->
                    match selection with
                    | FieldProjection field :: rest ->
                        fields
                        |> List.tryPick (fun (candidate, nested) ->
                            if candidate = field then
                                Some(resolve visiting at fallback rest nested)
                            else
                                None)
                        |> Option.flatten
                    | _ -> None
                | MirLoadLocal local when not (Set.contains (at, local, selection) visiting) ->
                    let source =
                        { Root = local
                          Projections = selection }

                    let definitions, unknown, incoming, _ = storesReaching graph at local selection

                    if unknown then
                        None
                    else
                        definitions
                        |> List.map (fun (definedAt, initializer, path) ->
                            if startsWith path selection then
                                resolve
                                    (Set.add (at, local, selection) visiting)
                                    definedAt
                                    (Some source)
                                    (List.skip path.Length selection)
                                    initializer
                            else
                                None)
                        |> List.fold (Option.map2 (@)) (Some(if incoming then [ source ] else []))
                        |> Option.map List.distinct
                | MirInvokeSuccess predecessor ->
                    match Map.tryFind predecessor blocks with
                    | Some block ->
                        match Map.tryFind value.Type typeDefinitions, block.Terminator with
                        | Some { Kind = MirOwnedArray _ }, Some(MirBoxCreate _)
                        | Some { Kind = MirOwnedArray _ }, Some(MirSystemBoxAllocate _) when selection.IsEmpty ->
                            if allocationRepeats graph (point predecessor block.Instructions.Length) then
                                if recoveryProblem.Problem.IsNone then
                                    RecoveryProblem.set recoveryProblem
                                    <| Some "MIR061 repeated allocation cannot establish stable backing identity"

                                None
                            else
                                fallback
                                |> Option.filter (fun source ->
                                    source.Projections.IsEmpty
                                    && not (mutableLocals.Contains source.Root)
                                    && Map.tryFind source.Root storeCounts = Some 1)
                                |> Option.map List.singleton
                        | _, Some(MirBoxCreate(_, _, argument :: _, _, _, None))
                        | _, Some(MirSystemBoxAllocate(_, _, argument :: _, _, _, None)) ->
                            resolve visiting (point predecessor block.Instructions.Length) fallback selection argument
                        | _, Some(MirCheckedRefCount(MirSharedRetain, operand, _, _, _)) ->
                            resolve visiting (point predecessor block.Instructions.Length) fallback selection operand
                        | _ -> None
                    | None -> None
                | MirUnary(MirSharedRetain, operand) -> resolve visiting at fallback selection operand
                | _ -> None

        resolve Set.empty at None selection root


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
    let private resultTransfers ((signature: BoundarySignature), _, relations, _, arguments: MirValue list) =
        RelationDescriptor.transfers signature relations
        |> List.choose (fun (target, source) ->
            match target.Root with
            | ResultRoot ->
                boundaryArgument signature arguments source
                |> Option.map (fun argument -> target, source, argument)
            | _ -> None)

    let rec private recoverBorrowValues
        (context: BorrowRecoveryFacts)
        (reportsCall: MirValue -> bool)
        activeFunctions
        (graph: BorrowStoreGraph)
        at
        readPoint
        root
        =
        let typeDefinitions = context.Boundary.Calls.Definitions
        let fixedArrays = context.Boundary.FixedArrays
        let recoveryProblem = context.Problem
        let storesReaching = storesReaching context
        let terminatorCall = terminatorCall context.Boundary
        let directCall = directCall context.Boundary
        let compilerKnownLoan = compilerKnownLoan typeDefinitions

        let canCarryBorrow _ typeId =
            typeId = context.Builtins.StringView || context.BorrowTypes.Contains typeId

        let appendProjections = appendProjections typeDefinitions
        let typeAtPlace = typeAtPlace typeDefinitions fixedArrays

        let storedViewPaths =
            storedViewPaths context.Builtins context.BorrowTypes typeDefinitions

        let functions = context.Boundary.Calls.Functions
        let graphFor = graphFor context.Boundary context.FunctionPoints context.Graphs
        let place = place typeDefinitions
        let function' = context.Function

        let elementType typeId =
            match Map.tryFind typeId typeDefinitions with
            | Some { Kind = MirRawPointer(_, payload) }
            | Some { Kind = MirSpan payload }
            | Some { Kind = MirMutableSpan payload }
            | Some { Kind = MirOwnedArray payload }
            | Some { Kind = MirList payload } -> Some payload
            | _ -> Map.tryFind typeId fixedArrays |> Option.map _.ElementTypeId

        let elementStorageCache =
            Dictionary<PointId option * MirValue, (MirValue * PointId option) list option>()

        let mutable elementDepth = 0

        let rec elementStorage visiting at (value: MirValue) =
            let key = at, value

            match elementStorageCache.TryGetValue key with
            | true, result -> result
            | _ when
                elementDepth >= QueryLimits.defaults.MaxDepth
                || elementStorageCache.Count >= QueryLimits.defaults.MaxMirWork
                ->
                RecoveryProblem.set recoveryProblem
                <| Some "MIR061 pointer payload recovery exceeds the bounded work limit"

                None
            | _ ->
                elementStorageCache.Add(key, None)
                elementDepth <- elementDepth + 1

                try
                    let result = elementStorageCore visiting at value |> Option.map List.distinct
                    elementStorageCache[key] <- result
                    result
                finally
                    elementDepth <- elementDepth - 1

        and elementStorageCore visiting at (value: MirValue) =
            match value.Kind with
            | MirLoadLocal local ->
                match at with
                | Some point when not (Set.contains (point, local) visiting) ->
                    let definitions, unknown, incoming, mutations = storesReaching graph point local []

                    if unknown || incoming || not mutations.IsEmpty then
                        None
                    else
                        definitions
                        |> List.fold
                            (fun state (definitionPoint, initializer, path) ->
                                if not path.IsEmpty then
                                    None
                                else
                                    Option.map2
                                        (@)
                                        state
                                        (elementStorage
                                            (Set.add (point, local) visiting)
                                            (Some definitionPoint)
                                            initializer))
                            (Some [])
                | _ -> None
            | MirUnary(MirPointerReinterpret, nested) when elementType value.Type <> elementType nested.Type -> None
            | MirPass(_, _, _, _, nested)
            | MirUnary((MirPointerNullable | MirAssumeNonNull | MirPointerReinterpret | MirSpanAsPointer | MirMutableSpanAsPointer),
                       nested) -> elementStorage visiting at nested
            | MirBinary(nested, MirPointerOffset, _) -> elementStorage visiting at nested
            | MirUnary((MirListAsSpan | MirListAsMutableSpan | MirFixedArrayAsSpan | MirFixedArrayAsMutableSpan),
                       storage)
            | MirUnary(MirOwnedArrayAsPointer, storage) -> Some [ storage, at ]
            | _ ->
                let call =
                    match value.Kind with
                    | MirInvokeSuccess predecessor ->
                        Map.tryFind predecessor graph.BlocksById
                        |> Option.bind (fun block -> terminatorCall block.Terminator)
                    | _ -> directCall value

                call
                |> Option.bind (fun ((signature: BoundarySignature), _, relations, _, arguments) ->
                    let sources =
                        RelationDescriptor.relations relations
                        |> List.collect (function
                            | SharedBorrow({ Root = ResultRoot; Path = [] }, sources)
                            | ExclusiveBorrow({ Root = ResultRoot; Path = [] }, sources)
                            | BackedBy({ Root = ResultRoot; Path = [] }, sources) -> sources
                            | _ -> [])
                        |> List.distinct

                    if sources.IsEmpty then
                        None
                    else
                        sources
                        |> List.fold
                            (fun state source ->
                                let storage =
                                    (if source.Path.IsEmpty then
                                         BoundarySignature.item signature.HasReceiver source arguments
                                     else
                                         None)
                                    |> Option.bind (fun argument ->
                                        if elementType argument.Type <> elementType value.Type then
                                            None
                                        else
                                            match Map.tryFind argument.Type typeDefinitions with
                                            | Some { Kind = MirOwnedArray _ }
                                            | Some { Kind = MirList _ } -> Some [ argument, at ]
                                            | _ when Map.containsKey argument.Type fixedArrays ->
                                                Some [ argument, at ]
                                            | _ -> elementStorage visiting at argument)

                                Option.map2 (@) state storage)
                            (Some []))

        // BA1: the argument values whose dependencies a call's result carries, each
        // with the result path it backs and the path of the argument it transfers
        // (RelationDescriptor.transfers). No loan of the argument's storage is involved:
        // recovery continues into the supplied value, as through an alias.
        let transferredArguments (value: MirValue) =
            let call =
                match value.Kind with
                | MirInvokeSuccess predecessor ->
                    Map.tryFind predecessor graph.BlocksById
                    |> Option.bind (fun block -> terminatorCall block.Terminator)
                | _ -> directCall value

            match call with
            | Some((_, resultType, _, _, _) as call) ->
                resultTransfers call
                |> List.choose (fun (target, source, argument) ->
                    Option.map2
                        (fun resultPath argumentPath -> resultPath, argument, argumentPath)
                        (appendProjections resultType target.Path [])
                        (appendProjections argument.Type source.Path []))
            | None -> []

        let pending =
            Stack<
                MirValue *
                PlaceProjection list *
                PlaceProjection list *
                PointId option *
                (MirValue * PlaceProjection list * PlaceProjection list) option *
                Set<PointId * LocalId * PlaceProjection list>
             >()

        let found =
            ResizeArray<MirValue * PlaceProjection list * PlaceProjection list * RecoveredOrigin>()

        let recoveredAt fallback at =
            match fallback, at with
            | Some _, Some at -> DefinedAt at
            | _ -> RootOrigin

        pending.Push(root, [], [], at, None, Set.empty)

        // `visiting` stops a cycle of reaching definitions on one path; the work
        // count bounds the paths, which may share definitions across joins.
        let mutable work = 0

        while pending.Count > 0 && work <= QueryLimits.defaults.MaxMirWork do
            let value, prefix, selection, at, fallback, visiting = pending.Pop()
            work <- work + 1

            if work > QueryLimits.defaults.MaxMirWork then
                RecoveryProblem.set recoveryProblem
                <| Some "MIR061 borrow origin recovery exceeds the bounded work limit"

            let value =
                checkedPredecessorValue graph.BlocksById value |> Option.defaultValue value

            let push (child, prefix, selection) =
                pending.Push(child, prefix, selection, at, fallback, visiting)

            let transfers = transferredArguments value

            match compilerKnownLoan value, value.Kind with
            | _, MirUnary(MirPointerRead, operand) when canCarryBorrow Set.empty value.Type ->
                match elementStorage Set.empty (Option.orElse readPoint at) operand with
                | Some storages ->
                    for storage, storagePoint in storages do
                        pending.Push(
                            storage,
                            prefix,
                            RangeProjection(0UL, System.UInt64.MaxValue) :: selection,
                            storagePoint,
                            fallback,
                            visiting
                        )
                | None ->
                    RecoveryProblem.set recoveryProblem
                    <| Some "MIR061 pointer payload backing is not resolved at this read"
            | _, MirBinary(operand, MirMutableSpanSlice, _) ->
                // An exclusive subslice is an exclusive reborrow of its operand
                // (BR-12): like every compiler-known view of a view it borrows the
                // operand span itself, and it keeps the operand's own origin. An
                // operand that is itself a compiler-known view evaluated here (the
                // span of `(change array)[a..b]`) already is that one borrow of its
                // source; recording the subslice beside it would lend the source
                // twice from one evaluation.
                if (compilerKnownLoan operand).IsNone then
                    found.Add(value, prefix, selection, recoveredAt fallback at)

                push (operand, prefix, selection)
            | _, MirBinary(operand, (MirSpanPrefix | MirSpanSuffix | MirSpanSlice), _) ->
                // Shared partitions preserve external backing, not the storage of
                // the input descriptor. Recover its reaching origin at this point:
                // same-input narrowing is legal, foreign/local origins still flow
                // to the independent Change-store and escape checks.
                push (operand, prefix, selection)
            | _, MirBinary(_, MirMutableSpanGetDisjointMut, _) ->
                found.Add(value, prefix, selection, recoveredAt fallback at)
            | Some(_, _, path), _ ->
                match appendProjections value.Type path [] with
                | Some path when selectedCarrier prefix selection path |> Option.isNone -> ()
                | _ -> found.Add(value, prefix, selection, recoveredAt fallback at)
            | _, MirBinary(_, MirMutableSpanSplitAt, _) -> found.Add(value, prefix, selection, recoveredAt fallback at)
            | _ when not transfers.IsEmpty ->
                if reportsCall value then
                    found.Add(value, prefix, selection, recoveredAt fallback at)

                for resultPath, argument, argumentPath in transfers do
                    if startsWith resultPath selection then
                        push (argument, prefix, argumentPath @ List.skip resultPath.Length selection)
                    else
                        selectedCarrier prefix selection resultPath
                        |> Option.iter (fun prefix -> push (argument, prefix, argumentPath))
            | _ when reportsCall value -> found.Add(value, prefix, selection, recoveredAt fallback at)
            | _, MirLoadLocal local when canCarryBorrow Set.empty value.Type ->
                let paths =
                    typeAtPlace value.Type selection
                    |> Option.map (storedViewPaths Set.empty)
                    |> Option.defaultValue [ [] ]

                match at, paths with
                | Some _, paths when paths <> [ [] ] && not paths.IsEmpty ->
                    for path in paths do
                        push (value, prefix @ path, selection @ path)
                | Some at, _ when not (Set.contains (at, local, selection) visiting) ->
                    let definitions, unknown, incoming, mutations =
                        storesReaching graph at local selection

                    if unknown then
                        found.Add(value, prefix, selection, recoveredAt fallback (Some at))

                    if incoming then
                        found.Add(value, prefix, selection, EntryOrigin)

                    for definitionPoint, initializer, path in definitions do
                        let selected =
                            if startsWith path selection then
                                Some(prefix, List.skip path.Length selection)
                            else
                                selectedCarrier prefix selection path |> Option.map (fun prefix -> prefix, [])

                        match selected with
                        | Some(prefix, selection) ->
                            pending.Push(
                                initializer,
                                prefix,
                                selection,
                                Some definitionPoint,
                                Some(value, prefix, selection),
                                Set.add (at, local, selection) visiting
                            )
                        | None -> ()

                    for mutationPoint in mutations do
                        for target, captures in graph.Environments[mutationPoint] do
                            match Map.tryFind target functions with
                            | Some callee when captures.Length <= callee.Parameters.Length ->
                                let captureMap =
                                    List.zip (List.take captures.Length callee.Parameters) captures
                                    |> List.map (fun (parameter, capture) -> parameter.LocalId, capture)
                                    |> Map.ofList

                                let calleeGraph = graphFor callee

                                for parameter in List.take captures.Length callee.Parameters do
                                    let destination =
                                        match captureMap[parameter.LocalId].Kind with
                                        | MirPass(_, Change, _, _, _) -> place [] captureMap[parameter.LocalId]
                                        | _ -> None

                                    match destination with
                                    | Some destination when destination.Root = local ->
                                        if Set.contains target activeFunctions then
                                            RecoveryProblem.set recoveryProblem
                                            <| Some "MIR061 recursive callback store origin is not admitted"
                                        else
                                            let path = destination.Projections

                                            let selected =
                                                if startsWith path selection then
                                                    Some(prefix, List.skip path.Length selection)
                                                else
                                                    selectedCarrier prefix selection path
                                                    |> Option.map (fun prefix -> prefix, [])

                                            match selected with
                                            | Some(storePrefix, storeSelection) ->
                                                for exitPoint in calleeGraph.Exits do
                                                    let value =
                                                        { Kind = MirLoadLocal parameter.LocalId
                                                          Type = parameter.Type }

                                                    let origins =
                                                        recoverBorrowValues
                                                            context
                                                            reportsCall
                                                            (Set.add target activeFunctions)
                                                            calleeGraph
                                                            (Some exitPoint)
                                                            (Some exitPoint)
                                                            value

                                                    for origin, originPrefix, originSelection, _ in origins do
                                                        let selected =
                                                            if startsWith originPrefix storeSelection then
                                                                Some(
                                                                    storePrefix,
                                                                    List.skip originPrefix.Length storeSelection
                                                                )
                                                            else
                                                                selectedCarrier storePrefix storeSelection originPrefix
                                                                |> Option.map (fun prefix -> prefix, [])

                                                        match selected with
                                                        | Some(prefix, suffix) ->
                                                            match place [] origin with
                                                            | Some source when captureMap.ContainsKey source.Root ->
                                                                pending.Push(
                                                                    captureMap[source.Root],
                                                                    prefix,
                                                                    source.Projections @ originSelection @ suffix,
                                                                    Some mutationPoint,
                                                                    fallback,
                                                                    Set.add (at, local, selection) visiting
                                                                )
                                                            | _ ->
                                                                RecoveryProblem.set recoveryProblem
                                                                <| Some "MIR061 callback store origin is not admitted"
                                                        | None -> ()
                                            | None -> ()
                                    | _ -> ()
                            | _ -> ()
                | _ -> found.Add(value, prefix, selection, recoveredAt fallback at)
            | _ when canCarryBorrow Set.empty value.Type ->
                let nested projection child =
                    match selection with
                    | [] -> push (child, prefix @ [ projection ], [])
                    | selected :: rest when selectCarrierPath [ selected ] [ projection ] |> Option.isSome ->
                        push (child, prefix, rest)
                    | _ -> ()

                match value.Kind with
                | MirPass(_, _, _, _, child)
                | MirTransfer(_, _, child)
                | MirOpaquePack(_, child)
                | MirErasedPack(_, _, child)
                | MirUnary((MirPointerNullable | MirAssumeNonNull | MirPointerReinterpret | MirViewRead), child)
                | MirBinary(child, MirPointerOffset, _) -> push (child, prefix, selection)
                | MirField(child, field) -> push (child, prefix, FieldProjection field :: selection)
                | MirCasePayload(child, case, field, _) ->
                    push (child, prefix, CaseFieldProjection(case, field) :: selection)
                | MirProduct(_, fields) ->
                    for field, child in fields do
                        nested (FieldProjection field) child
                | MirSumCase(typeId, caseId, children) ->
                    Map.tryFind typeId typeDefinitions
                    |> Option.bind (fun definition ->
                        definition.Cases |> List.tryFind (fun case -> case.CaseId = caseId))
                    |> Option.iter (fun case ->
                        for field, child in List.zip case.Fields children do
                            nested (CaseFieldProjection(caseId, field.FieldId)) child)
                | MirBinary(child, MirFixedArrayIndex, index) ->
                    let projection =
                        match affineValueFor graph.BlocksById graph.Affine Set.empty index with
                        | Some(AffineConstant index) when index <= uint64 System.Int32.MaxValue ->
                            IndexProjection(int index)
                        | Some index when graph.FunctionBody.FunctionId = function'.FunctionId ->
                            AffineIndexProjection index
                        | Some _ -> RangeProjection(0UL, System.UInt64.MaxValue)
                        | None -> RangeProjection(0UL, System.UInt64.MaxValue)

                    push (child, prefix, projection :: selection)
                | MirFixedArrayValue children ->
                    for index, child in List.indexed children do
                        nested (IndexProjection index) child
                | MirFixedArrayRepeat(child, length) when not (ConstantExtent.isZero length) ->
                    // Symbolic repeats conservatively cover every possible index;
                    // specialization supplies the exact physical extent later.
                    let length =
                        ConstantExtent.tryValue length |> Option.defaultValue System.UInt64.MaxValue

                    match selection with
                    | [] -> push (child, prefix @ [ RangeProjection(0UL, length) ], [])
                    | selected :: rest when
                        selectCarrierPath [ selected ] [ RangeProjection(0UL, length) ] |> Option.isSome
                        ->
                        push (child, prefix, rest)
                    | _ -> ()
                | MirClosedThunk(_, captures, _, _, _) ->
                    for _, child in captures do
                        push (child, prefix, selection)
                | _ ->
                    fallback
                    |> Option.iter (fun (value, prefix, selection) ->
                        found.Add(value, prefix, selection, recoveredAt fallback at))
            | _ -> ()

        found |> Seq.toList


    let rec private valueBoundaryAt (context: BorrowOriginFacts) visiting (value: MirValue) path =
        let blocks = context.Blocks
        let snapshots = context.Snapshots
        let typeDefinitions = context.Boundary.Calls.Definitions
        let immutableInitializers = context.Initializers
        let place = place typeDefinitions

        let appendPath typeId names place' =
            appendProjections typeDefinitions typeId names place'.Projections
            |> Option.map (fun projections ->
                { place' with
                    Projections = projections })

        let callable = callable context.Boundary.Calls
        let effectiveInterfaceRelations = effectiveInterfaceRelations context.Boundary
        let terminatorCall = terminatorCall context.Boundary

        let passed =
            match value.Kind with
            | MirPass(_, _, _, _, nested) -> nested
            | _ -> value

        let passed = checkedPredecessorValue blocks passed |> Option.defaultValue passed
        let passed = snapshotSource ignore snapshots visiting passed

        let direct () =
            match place [] passed |> Option.bind (appendPath passed.Type path) with
            | Some place -> Some place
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
                | _ ->
                    let call =
                        match passed.Kind with
                        | MirCall(target, arguments) ->
                            callable target arguments
                            |> Option.map (fun ((signature: BoundarySignature), _, relations, _, arguments) ->
                                signature, relations, arguments)
                        | MirInterfaceCall(subject, interfaceId, target, arguments, interfaceArguments) ->
                            effectiveInterfaceRelations subject interfaceId interfaceArguments target
                            |> Option.map (fun ((signature: BoundarySignature), _, relations, _) ->
                                signature, relations, arguments)
                        | MirCallableCall(callable, arguments) ->
                            callableValue context.Boundary.Calls callable arguments
                            |> Option.map (fun ((signature: BoundarySignature), _, relations, _, arguments) ->
                                signature, relations, arguments)
                        | MirInvokeSuccess predecessor ->
                            Map.tryFind predecessor blocks
                            |> Option.bind (fun block -> terminatorCall block.Terminator)
                            |> Option.map (fun ((signature: BoundarySignature), _, relations, _, arguments) ->
                                signature, relations, arguments)
                        | _ -> None

                    call
                    |> Option.bind (fun ((signature: BoundarySignature), relations, arguments) ->
                        RelationDescriptor.relations relations
                        |> List.choose (function
                            | SharedBorrow(({ Root = ResultRoot } as result), [ source ])
                            | ExclusiveBorrow(({ Root = ResultRoot } as result), [ source ]) when
                                result.Path.Length <= path.Length
                                && List.take result.Path.Length path = result.Path
                                ->
                                Some(source, path |> List.skip result.Path.Length)
                            | _ -> None)
                        |> function
                            | [ (source, suffix) ] ->
                                BoundarySignature.item signature.HasReceiver source arguments
                                |> Option.bind (fun argument ->
                                    valueBoundaryAt context visiting argument (source.Path @ suffix))
                            | _ -> None)

        match passed.Kind, path with
        | MirLoadLocal local, _ :: _ when not (Set.contains local visiting) ->
            match Map.tryFind passed.Type typeDefinitions, Map.tryFind local immutableInitializers with
            | Some { Kind = MirViewStruct }, Some initializer ->
                valueBoundaryAt context (Set.add local visiting) initializer path
                |> Option.orElseWith direct
            | _ -> direct ()
        | _ -> direct ()


    // The argument a boundary place's root names.
    let private boundaryPlace (context: BorrowOriginFacts) signature arguments boundary =
        let valueBoundary = valueBoundaryAt context Set.empty

        boundaryArgument signature arguments boundary
        |> Option.bind (fun argument -> valueBoundary argument boundary.Path)


    // A string literal's bytes are static data: a result that borrows such an argument
    // is backed by storage that outlives every local, so the call issues no loan for it.
    let private staticBoundary (context: BorrowOriginFacts) signature (arguments: MirValue list) boundary =
        let rec literal (value: MirValue) =
            match value.Kind with
            | _ when MirValue.isStaticConstant value -> true
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested) -> literal nested
            | _ ->
                let source = snapshotSource ignore context.Snapshots Set.empty value
                source <> value && literal source

        boundaryArgument signature arguments boundary |> Option.exists literal

    // BA2: a result that borrows a closure argument's environment, which is a temporary
    // of the call, borrows the places the closure captures by Look or Change. None,
    // so the call still refuses the borrowed temporary (SEM354), when the argument is
    // not a closure literal or the closure owns a captured value (a Take or copy
    // capture), whose storage ends with the environment.
    let private closureEnvironmentPlaces (context: BorrowOriginFacts) signature arguments boundary =
        let place = place context.Boundary.Calls.Definitions

        let rec environment (value: MirValue) =
            match value.Kind with
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested) -> environment nested
            | MirClosedThunk(_, captures, _, _, _) ->
                (Some [], captures)
                ||> List.fold (fun places (_, capture) ->
                    match places, capture.Kind with
                    | Some places, MirPass(_, (Look | Change), _, _, passed) ->
                        place [] passed |> Option.map (fun source -> source :: places)
                    | _ -> None)
            | _ ->
                let source = snapshotSource ignore context.Snapshots Set.empty value
                if source <> value then environment source else None

        match boundary.Path with
        | [] -> boundaryArgument signature arguments boundary |> Option.bind environment
        | _ -> None


    let private invokedCall (context: BorrowOriginFacts) predecessor =
        let blocks = context.Blocks
        let terminatorCall = terminatorCall context.Boundary

        Map.tryFind predecessor blocks
        |> Option.bind (fun block -> terminatorCall block.Terminator)


    let private resolvedCall (context: BorrowOriginFacts) (value: MirValue) =
        let invokedCall = invokedCall context
        let blocks = context.Blocks
        let typeDefinitions = context.Boundary.Calls.Definitions
        let callable = callable context.Boundary.Calls
        let directCall = directCall context.Boundary

        match value.Kind with
        | MirInvokeSuccess predecessor ->
            invokedCall predecessor
            |> Option.orElseWith (fun () ->
                Map.tryFind predecessor blocks
                |> Option.bind (fun block -> initializationDescriptor typeDefinitions block.Terminator)
                |> Option.bind (fun (arrayType, target, captures, _) ->
                    callable target captures
                    |> Option.map (fun (receiver, _, relations, access, arguments) ->
                        receiver, arrayType, relations, access, arguments)))
        | _ -> directCall value


    // BA2: the capture dependencies a value carries. Every closure its evaluation
    // builds contributes each capture, the captured place with its mode; every place
    // it copies that can hold a callable contributes that place, whose closures' loans
    // the value carries again. Dependencies follow a closure through wrappers,
    // aggregates, sequencing temporaries, joins and calls whose result can hold a
    // callable. A value whose type cannot hold a callable ended every closure its
    // evaluation built, as a call consuming a closure and returning a scalar does.
    // A structured child start of a closure is not followed: its captures have one
    // owner, the structured reservation collectLoans issues at the start, which lasts
    // until the scope joins; the Work a NotStarted/Capacity result returns is a scoped
    // value of the scope body, so it cannot outlive that reservation.
    type private CaptureDependency =
        | CapturedPlace of Place * PassingMode
        | CopiedCallablePlace of Place

    // The authority a closure holds over one captured place. A directly held write token
    // captured by Look lends exclusive authority over its referent (OD2b, callables.md):
    // the closure may write through it whenever it is called, so the capture is
    // exclusive, as a Look pass of a token to a callee is a write of it (BR-80).
    let private captureAuthority typeDefinitions mode (passed: MirValue) =
        match mode with
        | Look when MirParameterPassing.writeToken typeDefinitions passed.Type -> Change
        | _ -> mode

    let private captureDependencies (context: BorrowRecoveryFacts) (origins: BorrowOriginFacts) (root: MirValue) =
        let place = place origins.Boundary.Calls.Definitions
        // Sequencing temporaries are followed once each. A temporary reached again while
        // its own source is being walked is a cycle: malformed MIR, which fails closed.
        let followed = HashSet<LocalId>()
        let active = HashSet<LocalId>()

        // A closure-holding value reaches the root through the enclosing calls (their
        // result types in `results`) only when each result type can hold its callable
        // type; otherwise a call consumed it.
        let returnedThrough results held =
            results
            |> List.forall (fun result ->
                match Map.tryFind held origins.Boundary.Calls.Definitions with
                | Some { Kind = MirCallable _ } -> context.CanHoldCallable result held
                | _ -> true)

        let rec walk results (value: MirValue) =
            match value.Kind with
            | MirClosedThunk(_, captures, _, _, _) when returnedThrough results value.Type ->
                captures
                |> List.collect (fun (_, capture) ->
                    match capture.Kind with
                    | MirPass(_, mode, _, _, passed) ->
                        match place [] passed with
                        | Some source ->
                            [ CapturedPlace(source, captureAuthority origins.Boundary.Calls.Definitions mode passed) ]
                        | None -> walk results passed
                    | _ -> walk results capture)
            | MirClosedThunk _ -> []
            | MirBinary(_, MirStructuredChildStart _, { Kind = MirClosedThunk _ }) -> []
            | MirLoadLocal local when Map.containsKey local origins.Snapshots ->
                if active.Contains local then
                    RecoveryProblem.set context.Problem
                    <| Some "MIR061 cyclic argument sequencing temporary"

                    []
                elif followed.Add local then
                    active.Add local |> ignore
                    let dependencies = walk results origins.Snapshots[local]
                    active.Remove local |> ignore
                    dependencies
                else
                    []
            | _ when not (context.CallableTypes.Contains value.Type) -> []
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested)
            | MirOpaquePack(_, nested)
            | MirErasedPack(_, _, nested) -> walk results nested
            | MirInvokeSuccess predecessor ->
                // The call's operands, whatever its terminator form.
                Map.tryFind predecessor origins.Blocks
                |> Option.toList
                |> List.collect (fun block -> terminatorValues block.Terminator)
                |> List.collect (walk (value.Type :: results))
            | MirCall _
            | MirCallableCall _
            | MirInterfaceCall _ -> MirValue.children value |> List.collect (walk (value.Type :: results))
            | _ ->
                match place [] value with
                | Some source when returnedThrough results value.Type -> [ CopiedCallablePlace source ]
                | Some _ -> []
                | None -> MirValue.children value |> List.collect (walk results)

        walk [] root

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
        ownsResult call || borrowsResult call || not (resultTransfers call).IsEmpty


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
            | GenerationBound({ Root = ResultRoot }, _) -> false
            | InvalidatedBy(target, event) when target = eventPlace event -> false
            // Retention into a Change input: callRetentions reads it.
            | BackedBy _ as relation when RelationDescriptor.isRetention relation -> false
            | SharedBorrow _
            | ExclusiveBorrow _
            | BackedBy _
            | InvalidatedBy _
            | RetainedUntil _
            | GenerationBound _ -> true
            | _ -> false)


    // Every value of a root, the root first, through the canonical child view, so no
    // nested form (a callable call's arguments, an await) is skipped (BA3, H-08).
    let rec values (value: MirValue) : MirValue list =
        value :: (MirValue.children value |> List.collect values)

    // The place an exclusive view local writes through: a local initialized with a
    // checked element index or another exclusive compiler-known view of a place stands
    // for that place (the whole array, for an element), so a retention or store into
    // the view lands on what it views.
    let rec private viewedPlace (origins: BorrowOriginFacts) visited (target: Place) =
        let typeDefinitions = origins.Boundary.Calls.Definitions

        let rec viewed (value: MirValue) =
            let value =
                checkedPredecessorValue origins.Blocks value |> Option.defaultValue value

            match value.Kind with
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested) -> viewed nested
            | MirInvokeSuccess predecessor ->
                match Map.tryFind predecessor origins.Blocks |> Option.bind _.Terminator with
                | Some(MirCheckedBinary(operand, MirFixedArrayIndex, _, _, _, _)) -> place typeDefinitions [] operand
                | _ -> None
            | _ ->
                match compilerKnownLoan typeDefinitions value with
                | Some(operand, kinds, _) when List.contains ExclusiveLoan kinds -> place typeDefinitions [] operand
                | _ -> None

        if Set.contains target.Root visited then
            target
        else
            match Map.tryFind target.Root origins.Initializers |> Option.bind viewed with
            | Some source -> viewedPlace origins (Set.add target.Root visited) source
            | None -> target

    // Every retention of one body's calls (CARRIED-LOAN-CONTAINERS-001): a target
    // argument whose type can hold a borrow or a callable keeps each source argument
    // that can hold one. A call's retentions are its contract's
    // (RelationDescriptor.retentions: stated, inferred, or a mutator's); a foreign or
    // runtime-link import, which no verification covers, keeps every Take and Look
    // argument in every Change argument unless its contract states retention (BA1:
    // unknown is not independence). Interface slots and callable types retain nothing
    // unless they state it: their implementations must refine them (SEM356, SEM359).
    let private callRetentions (origins: BorrowOriginFacts) (recovery: BorrowRecoveryFacts) entries =
        let imports = origins.Boundary.Calls.Imports
        let directCall = directCall origins.Boundary
        let terminatorCall = terminatorCall origins.Boundary
        let boundaryPlace = boundaryPlace origins
        let builtins = recovery.Builtins

        let canHold typeId =
            typeId = builtins.StringView
            || recovery.BorrowTypes.Contains typeId
            || recovery.CallableTypes.Contains typeId

        let unverified target =
            Map.tryFind target imports
            |> Option.exists (fun callee -> callee.Ffi.IsSome || callee.RuntimeLinkRole.IsSome)

        let terminators =
            origins.Blocks
            |> Map.values
            |> Seq.map (fun block -> recovery.PointIds[(block.Id, block.Instructions.Length)], block.Terminator)
            |> Map.ofSeq

        let continuations terminator =
            successors terminator
            |> List.choose (fun target ->
                match recovery.PointIds.TryGetValue((target, 0)) with
                | true, point -> Some point
                | _ -> None)

        // The place a Change argument names: its boundary place, or for an element
        // reached through a checked index, the indexed array (a covering place).
        let rec argumentPlace (argument: MirValue) =
            match argument.Kind with
            | MirPass(_, _, _, _, nested) -> argumentPlace nested
            | MirInvokeSuccess predecessor ->
                match Map.tryFind predecessor origins.Blocks |> Option.bind _.Terminator with
                | Some(MirCheckedBinary(operand, MirFixedArrayIndex, _, _, _, _)) -> argumentPlace operand
                | _ -> None
            | _ -> place origins.Boundary.Calls.Definitions [] argument

        let retained
            point
            issuePoint
            unverifiedCall
            (signature: BoundarySignature, relations, arguments: MirValue list)
            =
            let pairs =
                match RelationDescriptor.retentions signature relations with
                | [] when unverifiedCall -> BoundarySignature.conservativeRetentions signature
                | pairs -> pairs

            pairs
            |> List.choose (fun (target, source) ->
                match
                    boundaryPlace signature arguments target
                    |> Option.orElseWith (fun () ->
                        BoundarySignature.item signature.HasReceiver target arguments
                        |> Option.bind argumentPlace),
                    BoundarySignature.item signature.HasReceiver source arguments
                with
                | Some targetPlace, Some value when
                    canHold value.Type
                    && (BoundarySignature.item signature.HasReceiver target arguments
                        |> Option.exists (fun argument -> canHold argument.Type))
                    ->
                    Some
                        { Point = point
                          IssuePoint = issuePoint
                          Target = viewedPlace origins Set.empty targetPlace
                          Value = value }
                | _ -> None)

        [ for pointId, afterPoint, instruction, roots in entries do
              match instruction, afterPoint with
              | Some _, Some issuePoint ->
                  for value in roots |> List.collect values do
                      match directCall value with
                      | Some(signature, _, relations, _, arguments) ->
                          let unverifiedCall =
                              match value.Kind with
                              | MirCall(target, _) -> unverified target
                              | _ -> false

                          yield! retained pointId issuePoint unverifiedCall (signature, relations, arguments)
                      | None -> ()
              | _ ->
                  let terminator = Map.tryFind pointId terminators |> Option.flatten

                  let call =
                      terminatorCall terminator
                      |> Option.map (fun (signature, _, relations, _, arguments) -> signature, relations, arguments)
                      |> Option.orElse (MirFacts.mutatorRetention terminator)

                  let unverifiedCall =
                      match terminator with
                      | Some(MirInvoke(target, _, _, _))
                      | Some(MirInvokeNoPanic(target, _, _))
                      | Some(MirInvokePanic(target, _, _, _))
                      | Some(MirInvokeFailurePanic(target, _, _, _, _)) -> unverified target
                      | _ -> false

                  match call with
                  | Some call ->
                      for issuePoint in continuations terminator do
                          yield! retained pointId issuePoint unverifiedCall call
                  | None -> () ]

    let private collectLoans
        (origins: BorrowOriginFacts)
        (recovery: BorrowRecoveryFacts)
        (state: BorrowCollectedLoans)
        entries
        (retentions: CallRetention list)
        (backingClaimByLocal: Dictionary<LocalId, SharedClaimId * BackingId * PointId>)
        =
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let blocks = origins.Blocks
        let fixedArrays = origins.Boundary.FixedArrays
        let affineValue = affineValueFor blocks origins.Affine
        let place = place typeDefinitions
        let appendProjections = appendProjections typeDefinitions
        let boundaryPlace = boundaryPlace origins
        let staticBoundary = staticBoundary origins
        let closureEnvironmentPlaces = closureEnvironmentPlaces origins
        let compilerKnownLoan = compilerKnownLoan typeDefinitions
        let resolvedCall = resolvedCall origins
        let graphFor = graphFor recovery.Boundary recovery.FunctionPoints recovery.Graphs

        let borrowingCall value =
            resolvedCall value |> Option.exists borrowsResult

        // The one reaching-definition recovery for a stored value. Compiler-known
        // views and borrowing call results are both recovered at this store,
        // through every borrow-capable local the value loads (aliases, transfers,
        // span narrowing and aggregate fields), so a loan forwarded into another
        // carrier is issued here and ends only when this store executes again.
        let storedBorrowValues point (root: MirValue) =
            recoverBorrowValues
                recovery
                borrowingCall
                (Set.singleton recovery.Function.FunctionId)
                (graphFor recovery.Function)
                (Some point)
                (Some point)
                root

        let needsCarrierGuard local =
            recovery.MutableLocals.Contains local
            && (Map.tryFind local state.LocalTypes
                |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
                |> Option.exists (fun definition -> definition.Kind = MirUnion))

        let recoveryProblem = recovery.Problem

        let isRawPointerType typeId =
            match Map.tryFind typeId typeDefinitions with
            | Some { Kind = MirRawPointer _ } -> true
            | _ -> false

        let carriesRawPointer (carrier: Place) =
            Map.tryFind carrier.Root state.LocalTypes
            |> Option.bind (fun typeId -> typeAtPlace typeDefinitions fixedArrays typeId carrier.Projections)
            |> Option.exists (fun typeId ->
                typeId = recovery.Builtins.StringView || recovery.BorrowTypes.Contains typeId)

        let rejectTemporary pointId =
            let location =
                recovery.PointIds
                |> Seq.tryPick (fun (KeyValue(location, candidate)) ->
                    if candidate = pointId then Some location else None)

            RecoveryProblem.setRule
                recoveryProblem
                { Rule = BorrowedTemporaryResult
                  FunctionId = recovery.Function.FunctionId
                  Location = location
                  SourceLocal = None }
                "MIR061 borrowed result outlives a computed argument"

        let issues = state.Issues
        let disjointLoans = state.DisjointLoans
        let sharedLoanBackings = state.SharedLoanBackings
        let retainedBackingByLocal = Dictionary<LocalId, BackingId>()

        for KeyValue(local, (_, backing, _)) in backingClaimByLocal do
            retainedBackingByLocal[local] <- backing

        let carrierGuardIds = state.CarrierGuardIds
        let unprovenIndexSources = state.UnprovenIndexSources
        let loanKills = state.LoanKills

        // Loans issued from one evaluated origin (its defining store and value), at
        // that store and at every store that recovers it through an alias. Each loan
        // records whether its store reached the origin through a load: structurally
        // equal origins evaluated in one store's own value are separate evaluations,
        // while every load of an earlier definition names that single evaluation.
        let authorities =
            Dictionary<PointId * MirValue, ResizeArray<LoanId * PointId * bool>>()

        let addAuthority storePoint recoveredOrigin (origin: MirValue) loan issuePoint =
            let evaluatedAt, loaded =
                match recoveredOrigin with
                | DefinedAt point -> point, true
                | EntryOrigin -> storePoint, true
                | RootOrigin -> storePoint, false

            let key = evaluatedAt, origin

            match authorities.TryGetValue key with
            | true, loans -> loans.Add(loan, issuePoint, loaded)
            | _ -> authorities[key] <- ResizeArray [ loan, issuePoint, loaded ]

        let canonicalDisjointSource =
            (recovery.CanonicalDisjointFunctionId = Some recovery.Function.FunctionId
             || RelationDescriptor.relations recovery.Function.Relations
                |> List.exists (function
                    | ExclusiveBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot _; Path = [] } ]) ->
                        true
                    | _ -> false))
            && recovery.Function.Blocks
               |> List.exists (fun block ->
                   match block.Terminator with
                   | Some(MirCheckedBinaryFailure(_, MirMutableSpanGetDisjointMut, _, _, _, _, _, _, _, _, _)) -> true
                   | _ -> false)

        let canonicalDisjointRelation =
            RelationDescriptor.relations recovery.Function.Relations
            |> List.exists (function
                | ExclusiveBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot _; Path = [] } ]) -> true
                | _ -> false)

        // A partition (SplitAtMut, GetDisjointMut, Next) splits each exclusive or
        // backing loan of its source into children and keeps that parent: a live
        // child keeps the source borrowed (BR-13). A child exercises its parent's
        // authority, so it is one authority with the parent and with the parent's
        // own partition ancestors, and it is disjoint from whatever the parent is
        // disjoint from. Each child is recorded with its path in the partition
        // result; a store that recovers the result through an alias issues it
        // again for its own carrier (BR-42).
        let partitionAncestors = Dictionary<LoanId, LoanId list>()

        let partitionChildren =
            Dictionary<PointId * MirValue, ResizeArray<PlaceProjection list * LoanIssue>>()

        let partitionAliases =
            ResizeArray<
                PointId option * MirValue * PlaceProjection list * PlaceProjection list * LocalId * PointId * PointId
             >()

        // A span partition's children are also reborrows of the partitioned span
        // itself, like every compiler-known view of a view: while a half lives
        // the span cannot be read, written or partitioned again. Where the span
        // holds loans of its own, those children only guard access through the
        // span's current value (sourceGuards). A cursor's Next keeps its own
        // iterator as the remaining child instead.
        let sourceGuards = state.SourceGuards

        let partitionParents reborrowsSource (source: Place) =
            let sourceParents guards =
                [ None, ExclusiveLoan, source, guards; None, BackingLoan, source, guards ]

            let upstream =
                issues
                |> Seq.choose (fun (issue, carriers) ->
                    if
                        (issue.Kind = ExclusiveLoan || issue.Kind = BackingLoan)
                        && (carriers
                            |> Seq.exists (fun carrier -> carries carrier source || carries source carrier))
                    then
                        Some(Some issue.Loan, issue.Kind, issue.Place)
                    else
                        None)
                |> Seq.toList

            // A cursor's remaining child replaces its parent as the source's current
            // authority: a later partition splits the most refined loans only.
            let refined =
                upstream
                |> List.filter (fun (parent, _, _) ->
                    upstream
                    |> List.exists (fun (other, _, _) ->
                        match parent, other with
                        | Some parent, Some other ->
                            match partitionAncestors.TryGetValue other with
                            | true, ancestors -> List.contains parent ancestors
                            | _ -> false
                        | _ -> false)
                    |> not)

            let refined =
                refined |> List.map (fun (parent, kind, place) -> parent, kind, place, false)

            if refined.IsEmpty then sourceParents false
            elif reborrowsSource then refined @ sourceParents true
            else refined

        let inheritAuthority parent child =
            let ancestors =
                parent
                :: (match partitionAncestors.TryGetValue parent with
                    | true, ancestors -> ancestors
                    | _ -> [])

            partitionAncestors[child] <- ancestors

            for ancestor in ancestors do
                state.SameAuthorityLoans.Add(ancestor, child)

            for left, right in disjointLoans |> Seq.toList do
                if left = parent then
                    disjointLoans.Add(child, right)
                elif right = parent then
                    disjointLoans.Add(left, child)

            for loan, backing in sharedLoanBackings |> Seq.toList do
                if loan = parent then
                    sharedLoanBackings.Add(child, backing)

        let issuePartitionChild evaluation resultPath (parentLoan, kind, guard) source carrier issuePoint kill =
            let loan = LoanId.create state.NextLoan
            state.NextLoan <- state.NextLoan + 1

            if guard then
                sourceGuards.Add loan |> ignore

            let issue =
                { Loan = loan
                  Origin = OriginId.create (LoanId.value loan)
                  Place = source
                  Kind = kind
                  Point = issuePoint }

            issues.Add(issue, ResizeArray [ carrier ])
            kill |> Option.iter (fun point -> loanKills.Add(loan, point))
            parentLoan |> Option.iter (fun parent -> inheritAuthority parent loan)

            resultPath
            |> Option.iter (fun path ->
                match partitionChildren.TryGetValue evaluation with
                | true, children -> children.Add(path, issue)
                | _ -> partitionChildren[evaluation] <- ResizeArray [ path, issue ])

            loan

        let addAffine left right =
            match left, right with
            | AffineConstant left, AffineConstant right when left <= System.UInt64.MaxValue - right ->
                Some(AffineConstant(left + right))
            | AffineConstant 0UL, value
            | value, AffineConstant 0UL -> Some value
            | AffineLocal local, AffineConstant offset
            | AffineConstant offset, AffineLocal local when offset <= uint64 System.Int64.MaxValue ->
                Some(AffineLocalPlusConstant(local, int64 offset))
            | AffineLocalPlusConstant(local, current), AffineConstant offset
            | AffineConstant offset, AffineLocalPlusConstant(local, current) when
                offset <= uint64 System.Int64.MaxValue
                && current <= System.Int64.MaxValue - int64 offset
                ->
                Some(AffineLocalPlusConstant(local, current + int64 offset))
            | _ -> None

        // The halves' places: the ranges an affine split point separates, or, for a
        // split point with no affine value, an unknown range of the parent each
        // (the halves stay disjoint through the partition's own pair).
        let splitChildPlaces split (parent: Place) =
            let narrowed projections range =
                { parent with
                    Projections = projections @ [ AffineRangeProjection range ] }

            match split, List.tryLast parent.Projections with
            | None, _ ->
                let unknown =
                    { parent with
                        Projections = parent.Projections @ [ RangeProjection(0UL, System.UInt64.MaxValue) ] }

                Some(unknown, unknown)
            | Some split, Some(AffineRangeProjection outer) ->
                let enclosing = List.take (parent.Projections.Length - 1) parent.Projections

                addAffine outer.Start split
                |> Option.map (fun middle ->
                    narrowed
                        enclosing
                        { Start = outer.Start
                          EndExclusive = middle },
                    narrowed
                        enclosing
                        { Start = middle
                          EndExclusive = outer.EndExclusive })
            | Some split, _ ->
                Some(
                    narrowed
                        parent.Projections
                        { Start = AffineConstant 0UL
                          EndExclusive = split },
                    narrowed
                        parent.Projections
                        { Start = split
                          EndExclusive = AffineConstant System.UInt64.MaxValue }
                )

        let partitionSplitAt
            pointId
            issuePoint
            (target: LoanCarrier)
            prefix
            selection
            (loanValue: MirValue)
            operand
            split
            =
            match place [] operand, Map.tryFind loanValue.Type typeDefinitions with
            | Some source,
              Some { Kind = MirTuple [ _; _ ]
                     Fields = [ left; right ] } ->
                for parentLoan, kind, parent, guard in partitionParents true source do
                    match splitChildPlaces (affineValue Set.empty split) parent with
                    | Some(leftPlace, rightPlace) ->
                        let children =
                            [ for field, childPlace in [ left.FieldId, leftPlace; right.FieldId, rightPlace ] do
                                  let path = [ FieldProjection field ]

                                  match selectedCarrier prefix selection path with
                                  | Some carrierPath ->
                                      yield
                                          issuePartitionChild
                                              (pointId, loanValue)
                                              (Some path)
                                              (parentLoan, kind, guard)
                                              childPlace
                                              (LoanCarrier.at target carrierPath)
                                              issuePoint
                                              (LoanCarrier.kill target)
                                  | None -> () ]

                        match children with
                        | [ first; second ] when kind = ExclusiveLoan -> disjointLoans.Add(first, second)
                        | _ -> ()
                    | None ->
                        RecoveryProblem.set recoveryProblem
                        <| Some "MIR061 SplitAtMut affine range exceeds the bounded proof domain"
            | _ ->
                RecoveryProblem.set recoveryProblem
                <| Some "MIR061 invalid MutableSpan.SplitAtMut source"

        let partitionGetDisjointMut
            pointId
            issuePoint
            (target: LoanCarrier)
            prefix
            selection
            (loanValue: MirValue)
            operand
            =
            match place [] operand, Map.tryFind loanValue.Type fixedArrays with
            | Some source, Some { Length = KnownExtent length } when length <= uint64 System.Int32.MaxValue ->
                if length > 0UL then
                    for parentLoan, kind, parent, guard in partitionParents true source do
                        let children =
                            [ for index in 0UL .. length - 1UL do
                                  let path = [ IndexProjection(int index) ]

                                  match selectedCarrier prefix selection path with
                                  | Some carrierPath ->
                                      yield
                                          issuePartitionChild
                                              (pointId, loanValue)
                                              (Some path)
                                              (parentLoan, kind, guard)
                                              parent
                                              (LoanCarrier.at target carrierPath)
                                              issuePoint
                                              (LoanCarrier.kill target)
                                  | None ->
                                      RecoveryProblem.set recoveryProblem
                                      <| Some "MIR061 GetDisjointMut result carrier is not retained" ]

                        for leftIndex, leftChild in List.indexed children do
                            for rightChild in List.skip (leftIndex + 1) children do
                                disjointLoans.Add(leftChild, rightChild)
            | Some _, Some { Length = DependentExtent _ } when canonicalDisjointSource && canonicalDisjointRelation ->
                // ponytail: the canonical generic source helper carries the
                // boundary relation; per-element loans are materialized only
                // after const-K specialization.
                ()
            | Some _, Some _ ->
                RecoveryProblem.set recoveryProblem
                <| Some "MIR061 GetDisjointMut result exceeds the bounded proof domain"
            | _ ->
                RecoveryProblem.set recoveryProblem
                <| Some "MIR061 invalid MutableSpan.GetDisjointMut source"

        let partitionNext
            pointId
            issuePoint
            (target: LoanCarrier)
            prefix
            selection
            (loanValue: MirValue)
            (operand: MirValue)
            =
            match place [] operand with
            | Some source ->
                let itemPath = appendProjections loanValue.Type OptionSemanticRoles.payloadPath []

                let itemCarrier =
                    itemPath
                    |> Option.bind (selectedCarrier prefix selection)
                    |> Option.map (LoanCarrier.at target)

                let remainingCarrier =
                    match operand.Kind with
                    | MirLoadLocal remaining -> Some { Root = remaining; Projections = [] }
                    | _ -> None

                match itemPath, itemCarrier, remainingCarrier with
                | Some itemPath, Some itemCarrier, Some remainingCarrier ->
                    for parentLoan, kind, parent, guard in partitionParents false source do
                        let itemLoan =
                            issuePartitionChild
                                (pointId, loanValue)
                                (Some itemPath)
                                (parentLoan, kind, guard)
                                parent
                                itemCarrier
                                issuePoint
                                (LoanCarrier.kill target)

                        let remainingLoan =
                            issuePartitionChild
                                (pointId, loanValue)
                                None
                                (parentLoan, kind, guard)
                                parent
                                remainingCarrier
                                issuePoint
                                (Some pointId)

                        // MutableSpan.Mut is a partition cursor: Next publishes
                        // one item and retains only the unvisited complement.
                        // The siblings therefore carry separate exclusive
                        // authority and later Next calls cannot revisit the
                        // yielded item.
                        if kind = ExclusiveLoan then
                            disjointLoans.Add(itemLoan, remainingLoan)
                | _ ->
                    RecoveryProblem.set recoveryProblem
                    <| Some "MIR061 partition Next source is not a mutable local"
            | None ->
                RecoveryProblem.set recoveryProblem
                <| Some "MIR061 invalid MutableSpan partition source"

        // A store that recovers a partition result through an alias (a `var` or
        // destructured local, a field, a payload) carries the partition's children
        // again: its carrier holds the same exclusive halves (H-01, H-02).
        let issuePartitionAliases () =
            // Every copy of one child holds that child's single authority.
            let copies = Dictionary<LoanId, ResizeArray<LoanId>>()

            for evaluation, loanValue, prefix, selection, local, issuePoint, pointId in partitionAliases do
                match
                    evaluation
                    |> Option.bind (fun evaluation ->
                        match partitionChildren.TryGetValue((evaluation, loanValue)) with
                        | true, children -> Some(Seq.toList children)
                        | _ -> None)
                with
                | Some children ->
                    for path, child in children do
                        let guard = sourceGuards.Contains child.Loan

                        // A store of the partitioned span itself replaces the value
                        // the guard protects; the copy it receives is only a half.
                        if not (guard && child.Place.Root = local) then
                            selectedCarrier prefix selection path
                            |> Option.iter (fun carrierPath ->
                                let loan = LoanId.create state.NextLoan
                                state.NextLoan <- state.NextLoan + 1

                                issues.Add(
                                    { child with
                                        Loan = loan
                                        Origin = OriginId.create (LoanId.value loan)
                                        Point = issuePoint },
                                    ResizeArray
                                        [ { Root = local
                                            Projections = carrierPath } ]
                                )

                                loanKills.Add(loan, pointId)
                                inheritAuthority child.Loan loan

                                if guard then
                                    sourceGuards.Add loan |> ignore

                                match copies.TryGetValue child.Loan with
                                | true, earlier ->
                                    for copy in earlier do
                                        state.SameAuthorityLoans.Add(copy, loan)

                                    earlier.Add loan
                                | _ -> copies[child.Loan] <- ResizeArray [ loan ])
                | None ->
                    RecoveryProblem.set recoveryProblem
                    <| Some "MIR061 partition result alias does not reach its partition"

        // Capture loans (BA2) for one carrier. A stored closure retains borrowed capture
        // places until its last use, wherever the stored value holds it: directly, in an
        // aggregate, or in a call result that can hold a callable. Feed those loans
        // through the same carrier/liveness solver as views; invocation does not grant
        // the parent a second exclusive authority. Take captures move the captured value
        // and issue no loan. A copied place that holds closures is a fresh carrier of each
        // of its capture loans, issued once every store has issued its own (below), so a
        // copy that precedes the store it copies in block order (a catch join's) still
        // receives them; the source's next store must not end the copy's loan.
        let copiedCallables = ResizeArray<PointId * LoanCarrier * Place>()

        let issueCaptureLoan issuePoint (target: LoanCarrier) source kind =
            let loan = LoanId.create state.NextLoan
            state.NextLoan <- state.NextLoan + 1
            // This guards the captured place itself. Existing backing
            // relations are forwarded separately (forwardLoans).
            carrierGuardIds.Add loan |> ignore

            issues.Add(
                { Loan = loan
                  Origin = OriginId.create (LoanId.value loan)
                  Place = source
                  Kind = kind
                  Point = issuePoint },
                ResizeArray [ LoanCarrier.at target [] ]
            )

            LoanCarrier.kill target |> Option.iter (fun point -> loanKills.Add(loan, point))

        let issueCaptureDependencies issuePoint target value =
            for dependency in captureDependencies recovery origins value do
                match dependency with
                | CapturedPlace(source, Look) -> issueCaptureLoan issuePoint target source SharedLoan
                | CapturedPlace(source, Change) -> issueCaptureLoan issuePoint target source ExclusiveLoan
                | CapturedPlace(_, Take) -> ()
                | CopiedCallablePlace source -> copiedCallables.Add(issuePoint, target, source)

        let issueCopiedCaptureLoans () =
            let copied = HashSet<PointId * LoanCarrier * Place * LoanKind>()
            let mutable changed = true

            while changed do
                changed <- false

                for issuePoint, target, source in copiedCallables do
                    for prior, carriers in issues |> Seq.toList do
                        if
                            carrierGuardIds.Contains prior.Loan
                            && (carriers |> Seq.exists (Relations.placeOverlaps source))
                            && copied.Add((issuePoint, target, prior.Place, prior.Kind))
                        then
                            issueCaptureLoan issuePoint target prior.Place prior.Kind
                            changed <- true

        // The loans one value issues for the carrier it is stored into (LoanCarrier):
        // capture loans, held write-token reborrows, partitions, compiler-known views and
        // borrowing call results, recovered through every local the value loads.
        let issueStoredLoans pointId afterPoint (storedIn: LoanCarrier) (value: MirValue) =
            let loanValue = checkedPredecessorValue blocks value |> Option.defaultValue value

            afterPoint
            |> Option.iter (fun issuePoint -> issueCaptureDependencies issuePoint storedIn loanValue)

            match afterPoint with
            | Some issuePoint when lendsHeldWriteToken typeDefinitions loanValue ->
                // A write token read out of a held field is a reborrow (OD2b): the
                // local exclusively borrows that field until its last use, so the
                // holder cannot reach the same token while the reborrow is live.
                place [] loanValue
                |> Option.iter (fun source ->
                    let loan = LoanId.create state.NextLoan
                    state.NextLoan <- state.NextLoan + 1
                    carrierGuardIds.Add loan |> ignore

                    issues.Add(
                        { Loan = loan
                          Origin = OriginId.create (LoanId.value loan)
                          Place = source
                          Kind = ExclusiveLoan
                          Point = issuePoint },
                        ResizeArray [ LoanCarrier.at storedIn [] ]
                    )

                    LoanCarrier.kill storedIn
                    |> Option.iter (fun point -> loanKills.Add(loan, point)))
            | _ -> ()

            match loanValue.Kind with
            | MirBinary(operand, (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex), index) ->
                match index.Kind, place [] operand with
                | MirUnsignedConstant _, _
                | _, None -> ()
                | _, Some source -> unprovenIndexSources.Add source
            | _ -> ()

            let recoveredValues = storedBorrowValues pointId value

            for loanValue, prefix, selection, origin in recoveredValues do
                let recovered = origin <> RootOrigin
                let mutable handledPartitionNext = false

                match loanValue.Kind, afterPoint with
                | (MirUnary(MirMutableSpanNext, _) | MirBinary(_,
                                                               (MirMutableSpanSplitAt | MirMutableSpanGetDisjointMut),
                                                               _)),
                  Some issuePoint when recovered ->
                    let evaluation =
                        match origin with
                        | DefinedAt point -> Some point
                        | RootOrigin
                        | EntryOrigin -> None

                    match storedIn with
                    | StoredInto(local, _) ->
                        partitionAliases.Add(evaluation, loanValue, prefix, selection, local, issuePoint, pointId)
                    // A retained partition result loaded from a local reaches the
                    // container through that local's carriers (forwardLoans).
                    | RetainedInto _ -> ()

                    handledPartitionNext <-
                        match loanValue.Kind with
                        | MirUnary(MirMutableSpanNext, _) -> true
                        | _ -> false
                | _ when recovered -> ()
                | MirBinary(operand, MirMutableSpanSplitAt, split), Some issuePoint ->
                    partitionSplitAt pointId issuePoint storedIn prefix selection loanValue operand split
                | MirBinary(operand, MirMutableSpanGetDisjointMut, _), Some issuePoint ->
                    partitionGetDisjointMut pointId issuePoint storedIn prefix selection loanValue operand
                | MirUnary(MirMutableSpanNext, operand), Some issuePoint ->
                    partitionNext pointId issuePoint storedIn prefix selection loanValue operand
                    handledPartitionNext <- true
                | _ -> ()

                match compilerKnownLoan loanValue, afterPoint with
                | Some(operand, kinds, targetPath), Some issuePoint when not handledPartitionNext ->
                    let sourcePlace =
                        place [] operand |> Option.map (compilerKnownLoanSource affineValue loanValue)

                    let rawPointer = isRawPointerType loanValue.Type

                    match
                        sourcePlace,
                        (appendProjections loanValue.Type targetPath []
                         |> Option.bind (selectedCarrier prefix selection)
                         |> Option.map (LoanCarrier.at storedIn))
                    with
                    | Some _, Some carrier when rawPointer && not (carriesRawPointer carrier) -> ()
                    | Some source, Some carrier ->
                        for kind in kinds do
                            let loan = LoanId.create state.NextLoan
                            state.NextLoan <- state.NextLoan + 1

                            issues.Add(
                                { Loan = loan
                                  Origin = OriginId.create (LoanId.value loan)
                                  Place = source
                                  Kind = kind
                                  Point = issuePoint },
                                ResizeArray [ carrier ]
                            )

                            addAuthority pointId origin loanValue loan issuePoint

                            if rawPointer then
                                state.RawPointerLoans.Add loan |> ignore

                            if
                                kind = BackingLoan
                                || match loanValue.Kind with
                                   | MirUnary(MirSharedGet, _) -> true
                                   | _ -> false
                            then
                                match retainedBackingByLocal.TryGetValue source.Root with
                                | true, backing ->
                                    sharedLoanBackings.Add(loan, backing)

                                    if kind = BackingLoan && not (recovery.MutableLocals.Contains carrier.Root) then
                                        retainedBackingByLocal[carrier.Root] <- backing
                                | _ -> ()

                            LoanCarrier.kill storedIn
                            |> Option.iter (fun point -> loanKills.Add(loan, point))
                    | _ ->
                        RecoveryProblem.set recoveryProblem
                        <| Some "MIR061 invalid compiler-known view source"
                | _ -> ()

            let retainCapturedBacking (source: Place) (carrier: Place) =
                let callableSource =
                    Map.tryFind source.Root state.LocalTypes
                    |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | MirCallable _ -> true
                        | _ -> false)

                if callableSource then
                    for guard, guardCarriers in issues |> Seq.toList do
                        if
                            carrierGuardIds.Contains guard.Loan
                            && (guardCarriers |> Seq.exists (carries source))
                            && not (guardCarriers.Contains carrier)
                        then
                            guardCarriers.Add carrier

            for recovered, prefix, selection, origin in recoveredValues do
                match resolvedCall recovered with
                | Some(signature, resultType, relations, _, arguments) ->
                    let returnedExclusiveLoans = Dictionary<BoundaryPlace, LoanId list>()
                    let unselectedTargets = HashSet<BoundaryPlace>()

                    // An initialized array result carries its loans in every element.
                    let initialized =
                        match recovered.Kind with
                        | MirInvokeSuccess predecessor ->
                            Map.tryFind predecessor blocks
                            |> Option.bind (fun block -> initializationDescriptor typeDefinitions block.Terminator)
                            |> Option.isSome
                        | _ -> false

                    // Some(None): the stored selection does not retain this target.
                    let carrierFor (target: BoundaryPlace) =
                        appendProjections resultType target.Path []
                        |> Option.map (fun path ->
                            let path =
                                if initialized then
                                    RangeProjection(0UL, System.UInt64.MaxValue) :: path
                                else
                                    path

                            selectedCarrier prefix selection path |> Option.map (LoanCarrier.at storedIn))

                    let add kind target sourceBoundary =
                        let issue source carrier =
                            retainCapturedBacking source carrier

                            let loan = LoanId.create state.NextLoan
                            state.NextLoan <- state.NextLoan + 1

                            issues.Add(
                                { Loan = loan
                                  Origin = OriginId.create (LoanId.value loan)
                                  Place = source
                                  Kind = kind
                                  Point = afterPoint.Value },
                                ResizeArray [ carrier ]
                            )

                            addAuthority pointId origin recovered loan afterPoint.Value

                            if kind = ExclusiveLoan then
                                returnedExclusiveLoans[target] <-
                                    loan
                                    :: (match returnedExclusiveLoans.TryGetValue target with
                                        | true, loans -> loans
                                        | _ -> [])

                            LoanCarrier.kill storedIn
                            |> Option.iter (fun point -> loanKills.Add(loan, point))

                            if LoanCarrier.local storedIn |> Option.exists needsCarrierGuard then
                                let guard = LoanId.create state.NextLoan
                                state.NextLoan <- state.NextLoan + 1
                                carrierGuardIds.Add guard |> ignore

                                issues.Add(
                                    { Loan = guard
                                      Origin = OriginId.create (LoanId.value guard)
                                      Place = carrier
                                      Kind = SharedLoan
                                      Point = afterPoint.Value },
                                    ResizeArray [ carrier ]
                                )

                                LoanCarrier.kill storedIn
                                |> Option.iter (fun point -> loanKills.Add(guard, point))

                        match boundaryPlace signature arguments sourceBoundary, carrierFor target with
                        | _, Some None -> unselectedTargets.Add target |> ignore
                        | Some source, Some(Some carrier) when afterPoint.IsSome -> issue source carrier
                        | None, _ when staticBoundary signature arguments sourceBoundary -> ()
                        | None, Some(Some carrier) when afterPoint.IsSome ->
                            match closureEnvironmentPlaces signature arguments sourceBoundary with
                            | Some sources -> sources |> List.iter (fun source -> issue source carrier)
                            | None -> rejectTemporary pointId
                        | None, Some _ -> rejectTemporary pointId
                        | _ ->
                            RecoveryProblem.set recoveryProblem
                            <| Some "MIR061 invalid imported boundary place"

                    // A transfer source issues no loan of its argument (BA1): the
                    // supplied value's own loans reach this store through recovery.
                    let boundaryRelations =
                        RelationDescriptor.lending signature relations |> RelationDescriptor.relations

                    for relation in boundaryRelations do
                        match relation with
                        | SharedBorrow(({ Root = ResultRoot } as target), sources) ->
                            sources |> List.iter (add SharedLoan target)
                        | ExclusiveBorrow(({ Root = ResultRoot } as target), sources) ->
                            sources |> List.iter (add ExclusiveLoan target)
                        | BackedBy(({ Root = ResultRoot } as target), sources) ->
                            sources |> List.iter (add BackingLoan target)
                        | InvalidatedBy(({ Root = ResultRoot } as target), NextChange source) ->
                            add InvalidationLoan target source
                        | InvalidatedBy(({ Root = ResultRoot } as target), event) ->
                            add (invalidationLoanKind event) target (eventPlace event)
                        | RetainedUntil(({ Root = ResultRoot } as target), event) ->
                            add (retentionLoanKind event) target (eventPlace event)
                        | GenerationBound(({ Root = ResultRoot } as target), source) ->
                            add GenerationBoundLoan target source
                        | _ -> ()

                    for relation in boundaryRelations do
                        match relation with
                        | Disjoint(({ Root = ResultRoot } as left), ({ Root = ResultRoot } as right)) ->
                            match returnedExclusiveLoans.TryGetValue left, returnedExclusiveLoans.TryGetValue right with
                            | (true, leftLoans), (true, rightLoans) ->
                                for leftLoan in leftLoans do
                                    for rightLoan in rightLoans do
                                        disjointLoans.Add(leftLoan, rightLoan)
                            | _ when unselectedTargets.Contains left || unselectedTargets.Contains right -> ()
                            | _ ->
                                RecoveryProblem.set recoveryProblem
                                <| Some "MIR061 Disjoint targets must name authenticated exclusive results"
                        | _ -> ()
                | _ -> ()

        for pointId, afterPoint, instruction, _ in entries do
            match instruction with
            | Some(MirSnapshotLocal(local, value))
            | Some(MirStoreLocal(local, value)) ->
                issueStoredLoans pointId afterPoint (StoredInto(local, pointId)) value
            | _ -> ()

        for retention in retentions do
            issueStoredLoans retention.Point (Some retention.IssuePoint) (RetainedInto retention.Target) retention.Value

        issueCopiedCaptureLoans ()

        issuePartitionAliases ()

        // A loan re-issued at an alias store and the loan its origin issued at the
        // defining store are one authority: they may coexist. So are the loans one
        // store issues for several carriers of one loaded origin (copies of a raw
        // pointer into two fields); only root evaluations within one store stay
        // apart.
        for loans in authorities.Values do
            for left, leftPoint, leftLoaded in loans do
                for right, rightPoint, rightLoaded in loans do
                    if
                        LoanId.value left < LoanId.value right
                        && (leftPoint <> rightPoint || leftLoaded && rightLoaded)
                    then
                        state.SameAuthorityLoans.Add(left, right)


    let rec private valuePlaces (typeDefinitions: Map<TypeId, MirTypeDefinition>) (value: MirValue) =
        let place = place typeDefinitions

        match place [] value with
        | Some place -> [ place ]
        | None -> MirValue.children value |> List.collect (valuePlaces typeDefinitions)

    let private carriesImportedLoan
        (recovery: BorrowRecoveryFacts)
        (issues: ResizeArray<LoanIssue * ResizeArray<Place>>)
        value
        =
        let builtins = recovery.Builtins
        let typeDefinitions = recovery.Boundary.Calls.Definitions
        let fixedArrays = recovery.Boundary.FixedArrays

        let canCarryBorrow _ typeId =
            typeId = builtins.StringView || recovery.BorrowTypes.Contains typeId

        let valuePlaces = valuePlaces typeDefinitions

        let rec detachedScalar (value: MirValue) =
            match value.Kind with
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested) -> detachedScalar nested
            | MirUnary(MirViewRead, _) when
                isDispositionCopyTypeUnder builtins typeDefinitions fixedArrays CopyBounds.concrete value.Type
                && not (canCarryBorrow Set.empty value.Type)
                ->
                true
            | MirBinary _ when not (canCarryBorrow Set.empty value.Type) -> true
            | _ -> false

        if detachedScalar value then
            false
        else
            let stored = valuePlaces value

            issues
            |> Seq.exists (fun (_, carriers) ->
                carriers |> Seq.exists (fun carrier -> stored |> List.exists (carries carrier)))

    // Export validation observes the collected/forwarded buffers in their current order.
    // It only writes the shared diagnostic cell; returned summaries cannot mint loans.
    let private verifyBoundaryExports
        (origins: BorrowOriginFacts)
        (recovery: BorrowRecoveryFacts)
        (state: BorrowCollectedLoans)
        entries
        =
        let function' = recovery.Function
        let builtins = recovery.Builtins
        let mutableLocals = recovery.MutableLocals
        let importedFunctions = origins.Boundary.Calls.Imports
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let fixedArrays = origins.Boundary.FixedArrays
        let blocks = origins.Blocks
        let issues = state.Issues
        let disjointLoans = state.DisjointLoans
        let recoveryProblem = recovery.Problem
        let point block index = recovery.PointIds[(block, index)]
        let place = place typeDefinitions

        let violation rule location =
            { Rule = rule
              FunctionId = function'.FunctionId
              Location = location
              SourceLocal = None }

        let locationOf pointId =
            recovery.PointIds
            |> Seq.tryFind (fun pair -> pair.Value = pointId)
            |> Option.map _.Key

        let appendPath typeId names place' =
            appendProjections typeDefinitions typeId names place'.Projections
            |> Option.map (fun projections ->
                { place' with
                    Projections = projections })

        let boundaryPlace = boundaryPlace origins

        let canCarryBorrow _ typeId =
            typeId = builtins.StringView || recovery.BorrowTypes.Contains typeId

        let carriesImportedLoan = carriesImportedLoan recovery issues
        let directCall = directCall origins.Boundary
        let resolvedCall = resolvedCall origins
        let terminatorCall = terminatorCall origins.Boundary
        let staticBoundary = staticBoundary origins
        let valuePlaces = valuePlaces typeDefinitions

        let functionBoundaryPlace boundary =
            BoundarySignature.item function'.HasReceiver boundary function'.Parameters
            |> Option.bind (fun parameter ->
                appendPath
                    parameter.Type
                    boundary.Path
                    { Root = parameter.LocalId
                      Projections = [] })

        let fieldNames =
            typeDefinitions
            |> Map.values
            |> Seq.collect (fun definition -> definition.Fields @ (definition.Cases |> List.collect _.Fields))
            |> Seq.map (fun field -> field.FieldId, field.Name)
            |> Map.ofSeq

        let caseDefinitions =
            typeDefinitions
            |> Map.values
            |> Seq.collect _.Cases
            |> Seq.map (fun case -> case.CaseId, case)
            |> Map.ofSeq

        let projectionNames =
            fun projections ->
                projections
                |> List.fold
                    (fun path projection ->
                        path
                        |> Option.bind (fun values ->
                            match projection with
                            | FieldProjection field ->
                                Map.tryFind field fieldNames |> Option.map (fun name -> values @ [ name ])
                            | CaseFieldProjection(case, field) ->
                                Option.map2
                                    (fun caseName fieldName -> values @ [ caseName; fieldName ])
                                    (Map.tryFind case caseDefinitions |> Option.map _.Name)
                                    (Map.tryFind field fieldNames)
                            | IndexProjection _
                            | RangeProjection _
                            | AffineIndexProjection _
                            | AffineRangeProjection _ -> Some values))
                    (Some [])

        let mutable callerOrigins =
            function'.Parameters
            |> List.indexed
            |> List.map (fun (index, parameter) ->
                parameter.LocalId,
                { Root = BoundarySignature.indexRoot function'.HasReceiver index
                  Path = [] })
            |> Map.ofList

        let callerBoundary (source: Place) =
            Map.tryFind source.Root callerOrigins
            |> Option.bind (fun boundary ->
                projectionNames source.Projections
                |> Option.map (fun path ->
                    { boundary with
                        Path = boundary.Path @ path }))

        let mutable callerOriginsChanged = true

        while callerOriginsChanged do
            callerOriginsChanged <- false

            for _, _, instruction, _ in entries do
                match instruction with
                | Some(MirSnapshotLocal(local, value))
                | Some(MirStoreLocal(local, value)) when
                    not (mutableLocals.Contains local) && not (Map.containsKey local callerOrigins)
                    ->
                    match place [] value |> Option.bind callerBoundary with
                    | Some boundary ->
                        callerOrigins <- Map.add local boundary callerOrigins
                        callerOriginsChanged <- true
                    | None -> ()
                | _ -> ()

        let rebaseEvent event boundary =
            match event with
            | NextChange _ -> NextChange boundary
            | Reset _ -> Reset boundary
            | Rewind _ -> Rewind boundary
            | Release _ -> Release boundary

        let exportsEvent boundary event =
            let expected = rebaseEvent event boundary

            RelationDescriptor.relations function'.Relations
            |> List.contains (InvalidatedBy(boundary, expected))

        let authenticateCallEvents pointId ((signature: BoundarySignature), _, relations, _, arguments) =
            RelationDescriptor.relations relations
            |> List.iter (function
                | InvalidatedBy(target, event) when target = eventPlace event ->
                    boundaryPlace signature arguments target
                    |> Option.bind callerBoundary
                    |> Option.iter (fun boundary ->
                        if not (exportsEvent boundary event) then
                            RecoveryProblem.setRule
                                recoveryProblem
                                (violation UninferredBoundaryEvent (locationOf pointId))
                                "MIR064 boundary event effect was not exported")
                | _ -> ())

        // A result that borrows a lent Look argument keeps that argument's place borrowed, so
        // the same call cannot also receive any part of the place as Change. A Copy
        // argument is snapshotted before a later Change operand, and the result would then
        // borrow a hidden temporary; the call is rejected instead (VS5). A handle argument
        // (view, span) is a copy that lends what it points to, so it is not lent here.
        let lentBorrowCapable =
            MirParameterPassing.borrowCapable typeDefinitions fixedArrays

        let rec lendsLocalStorage (value: MirValue) =
            match value.Kind with
            | MirErasedPack(_, _, nested)
            | MirPass(_, _, _, _, nested) -> lendsLocalStorage nested
            | _ -> lentBorrowCapable value.Type

        let rejectLentChange pointId ((signature: BoundarySignature), _, relations, _, arguments: MirValue list) =
            let rec changedPlaces visited (value: MirValue) =
                if Set.contains value visited then
                    []
                else
                    let visited = Set.add value visited

                    let direct =
                        match value.Kind with
                        | MirPass(_, (Change | Take), _, _, passed) -> place [] passed |> Option.toList
                        | _ -> []

                    let nested =
                        match value.Kind with
                        | MirLoadLocal local -> Map.tryFind local origins.Snapshots |> Option.toList
                        | MirInvokeSuccess predecessor
                        | MirInvokeFailure predecessor ->
                            Map.tryFind predecessor blocks
                            |> Option.toList
                            |> List.collect (fun block -> terminatorValues block.Terminator)
                        | _ -> MirValue.children value

                    direct @ (nested |> List.collect (changedPlaces visited))

            let changed = arguments |> List.collect (changedPlaces Set.empty) |> List.distinct

            if not changed.IsEmpty then
                RelationDescriptor.relations relations
                |> List.collect (function
                    | SharedBorrow({ Root = ResultRoot }, sources)
                    | BackedBy({ Root = ResultRoot }, sources) -> sources
                    | _ -> [])
                |> List.map (fun source -> { source with Path = [] })
                |> List.distinct
                |> List.iter (fun root ->
                    match BoundarySignature.item signature.HasReceiver root arguments with
                    | Some({ Kind = MirPass(_, Look, _, _, passed) }) when lendsLocalStorage passed ->
                        // The whole argument place, through any sequencing snapshot.
                        boundaryPlace signature arguments root
                        |> Option.filter (fun lent -> changed |> List.exists (Relations.placeOverlaps lent))
                        |> Option.iter (fun lent ->
                            RecoveryProblem.setRule
                                recoveryProblem
                                { violation LentArgumentChanged (locationOf pointId) with
                                    SourceLocal = Some lent.Root }
                                "MIR066 a lent argument is also changed by the same call")
                    | _ -> ())

        // Every borrow created while one call's arguments are evaluated is live at the
        // call, as is every place the call lends. Inside one call they never meet as
        // loans, so two that overlap, where either is exclusive and at least one is a
        // borrow created in the arguments, are conflicting call authority. A created
        // borrow is a compiler-known view or a borrowing call's result (a borrow of the
        // places its result relation names); it reaches the argument through
        // aggregates, wrappers, sequencing temporaries and further borrowing calls.
        // One consumed by a nested call that returns no borrow has ended.
        let argumentAffineValue = affineValueFor blocks origins.Affine

        let rejectArgumentBorrows pointId (_, _, _, _, arguments: MirValue list) =
            // Sequencing temporaries are followed once each: a cyclic chain is malformed
            // MIR and fails closed instead of looping.
            let followed = HashSet<LocalId>()

            let capturedBorrows value =
                captureDependencies recovery origins value
                |> List.choose (function
                    | CapturedPlace(source, mode) -> Some(source, mode <> Look)
                    | CopiedCallablePlace _ -> None)

            let rec created (value: MirValue) =
                match compilerKnownLoan typeDefinitions value with
                | Some(operand, kinds, _) ->
                    match place [] operand with
                    | Some source ->
                        [ compilerKnownLoanSource argumentAffineValue value source, List.contains ExclusiveLoan kinds ]
                    | None -> created operand
                | None ->
                    match value.Kind with
                    | MirPass(_, _, _, _, nested)
                    | MirTransfer(_, _, nested)
                    | MirOpaquePack(_, nested)
                    | MirErasedPack(_, _, nested)
                    | MirFixedArrayRepeat(nested, _) -> created nested
                    | MirProduct(_, fields) -> fields |> List.collect (snd >> created)
                    | MirFixedArrayValue items
                    | MirSumCase(_, _, items) -> items |> List.collect created
                    // An argument sequenced into a temporary is the value evaluated there.
                    | MirLoadLocal local when Map.containsKey local origins.Snapshots ->
                        if followed.Add local then
                            created origins.Snapshots[local]
                        else
                            RecoveryProblem.set recoveryProblem
                            <| Some "MIR061 cyclic argument sequencing temporary"

                            []
                    // A closure borrows each Look capture shared and each Change or
                    // Take capture exclusively for the call (BA2); one inside a call
                    // result that can hold a callable still does.
                    | MirClosedThunk _ -> capturedBorrows value
                    | _ ->
                        match resolvedCall value with
                        | Some((signature, _, relations, _, nestedArguments) as call) when
                            borrowsResult call || not (resultTransfers call).IsEmpty
                            ->
                            // The call's result borrows the argument places its lending
                            // relation names, exclusively for an ExclusiveBorrow, and
                            // carries what its transfer arguments created (BA1).
                            let results =
                                RelationDescriptor.lending signature relations
                                |> RelationDescriptor.relations
                                |> List.collect (function
                                    | ExclusiveBorrow({ Root = ResultRoot }, sources) ->
                                        sources |> List.map (fun source -> source, true)
                                    | SharedBorrow({ Root = ResultRoot }, sources)
                                    | BackedBy({ Root = ResultRoot }, sources) ->
                                        sources |> List.map (fun source -> source, false)
                                    | _ -> [])
                                |> List.choose (fun (source, exclusive) ->
                                    boundaryPlace signature nestedArguments source
                                    |> Option.map (fun place -> place, exclusive))
                                // One result: several facts about one source are one borrow.
                                |> List.groupBy fst
                                |> List.map (fun (place, facts) -> place, facts |> List.exists snd)

                            results @ (nestedArguments |> List.collect created)
                        | _ -> capturedBorrows value

            // A pass of a named place; a pass of a created borrow is counted above.
            let rec named (value: MirValue) =
                match value.Kind with
                | MirLoadLocal _ -> true
                | MirField(receiver, _) -> named receiver
                | _ -> false

            let lent (value: MirValue) =
                match value.Kind with
                | MirPass(_, mode, _, _, nested) when named nested ->
                    match place [] nested with
                    | Some source when mode = Change || MirParameterPassing.writeToken typeDefinitions nested.Type ->
                        [ source, true ]
                    | Some source when mode = Look && lendsLocalStorage nested -> [ source, false ]
                    | _ -> []
                | _ -> []

            let borrows = arguments |> List.collect created
            let places = arguments |> List.collect lent

            let conflict =
                borrows
                |> List.indexed
                |> List.tryPick (fun (index, (left, leftExclusive)) ->
                    (borrows |> List.skip (index + 1)) @ places
                    |> List.tryFind (fun (right, rightExclusive) ->
                        (leftExclusive || rightExclusive) && Relations.placeOverlaps left right)
                    |> Option.map (fun _ -> left))

            conflict
            |> Option.iter (fun source ->
                RecoveryProblem.setRule
                    recoveryProblem
                    { violation ArgumentBorrowConflict (locationOf pointId) with
                        SourceLocal = Some source.Root }
                    "MIR066 two arguments of one call borrow overlapping places and one of them writes")

        // A Look argument that carries a loan from before the call (a view or a
        // borrowing result held in a local, possibly captured by a closure literal)
        // meets a Change or Take argument of the loaned place: the callee would hold
        // the place exclusively while the carried borrow is live. The callee's access
        // summary does not matter, since the conflict is one of call authority. It is
        // the located SEM202 of a carried loan; closure capture loans are carrier
        // guards, which the solver reports itself.
        let rejectCarriedArgumentLoans pointId (_, _, _, _, arguments: MirValue list) =
            let changed =
                arguments
                |> List.collect (fun argument ->
                    match argument.Kind with
                    | MirPass(_, (Change | Take), _, _, nested) -> valuePlaces nested
                    | _ -> [])

            if not changed.IsEmpty then
                arguments
                |> List.tryPick (fun argument ->
                    match argument.Kind with
                    | MirPass(_, Look, _, _, _) when carriesImportedLoan argument ->
                        let observed = valuePlaces argument

                        issues
                        |> Seq.tryFind (fun (issue, carriers) ->
                            not (state.CarrierGuardIds.Contains issue.Loan)
                            && (carriers
                                |> Seq.exists (fun carrier -> observed |> List.exists (carries carrier)))
                            && (changed |> List.exists (Relations.placeOverlaps issue.Place)))
                        |> Option.map fst
                    | _ -> None)
                |> Option.iter (fun issue ->
                    RecoveryProblem.setRule
                        recoveryProblem
                        { violation UnwitnessedBorrowConflict (locationOf pointId) with
                            SourceLocal = Some issue.Place.Root }
                        "MIR066 a Change or Take argument meets a loan another argument carries")

        // A created-borrow conflict (SEM125) is recorded after a carried one and wins.
        let checkCall pointId call =
            authenticateCallEvents pointId call
            rejectCarriedArgumentLoans pointId call
            rejectLentChange pointId call
            rejectArgumentBorrows pointId call

        for pointId, _, instruction, roots in entries do
            roots
            |> List.collect values
            |> List.iter (fun value -> directCall value |> Option.iter (checkCall pointId))

            if instruction.IsNone then
                blocks
                |> Map.values
                |> Seq.tryFind (fun block -> point block.Id block.Instructions.Length = pointId)
                |> Option.bind (fun block -> terminatorCall block.Terminator)
                |> Option.iter (checkCall pointId)

        let returned =
            function'.Blocks
            |> List.choose (fun block ->
                match block.Terminator with
                | Some(MirReturn value) -> Some value
                | _ -> None)

        if canCarryBorrow Set.empty function'.ResultType && not returned.IsEmpty then
            let foreignTarget target =
                Map.tryFind target importedFunctions
                |> Option.exists (fun callee -> callee.Ffi.IsSome)

            let isForeignCall (value: MirValue) =
                match value.Kind with
                | MirCall(target, _) -> foreignTarget target
                | MirInvokeSuccess predecessor ->
                    Map.tryFind predecessor blocks
                    |> Option.exists (fun block ->
                        match block.Terminator with
                        | Some(MirInvoke(target, _, _, _))
                        | Some(MirInvokeNoPanic(target, _, _))
                        | Some(MirInvokePanic(target, _, _, _))
                        | Some(MirInvokeFailurePanic(target, _, _, _, _)) -> foreignTarget target
                        | _ -> false)
                | _ -> false

            match
                MirRelationInference.infer
                    builtins
                    typeDefinitions
                    fixedArrays
                    mutableLocals
                    (fun value ->
                        resolvedCall value
                        |> Option.map (fun ((signature: BoundarySignature), resultType, relations, _, arguments) ->
                            signature, resultType, relations, arguments, isForeignCall value))
                    false
                    function'
            with
            | None ->
                RecoveryProblem.set recoveryProblem
                <| Some
                    $"MIR062 invalid inferred relation summary in function#{FunctionId.value function'.FunctionId}: inference failed"
            | Some inferred ->
                // Retention is checked store by store (rejectUnretainedStore in
                // forwardLoans); the result relations are compared here.
                let declared =
                    RelationDescriptor.relations function'.Relations
                    |> List.filter (RelationDescriptor.isRetention >> not)

                let covers broader narrower =
                    broader.Root = narrower.Root
                    && broader.Path.Length <= narrower.Path.Length
                    && List.take broader.Path.Length narrower.Path = broader.Path

                let preciseSource boundary =
                    BoundarySignature.item function'.HasReceiver boundary function'.Parameters
                    |> Option.bind (fun parameter -> Map.tryFind parameter.Type typeDefinitions)
                    |> Option.exists (fun definition ->
                        definition.Kind = MirViewStruct || MirFacts.isViewDescriptor definition.Kind)

                let authenticatesSource candidate source =
                    candidate = source || (not (preciseSource candidate) && covers candidate source)

                let authenticated =
                    inferred
                    |> List.forall (fun relation ->
                        match relation with
                        | Owned _ -> true
                        | _ ->
                            declared
                            |> List.exists (function
                                | SharedBorrow(target, declared) ->
                                    match relation with
                                    | SharedBorrow(inferredTarget, inferredSources) ->
                                        covers target inferredTarget
                                        && (inferredSources
                                            |> List.forall (fun source ->
                                                declared
                                                |> List.exists (fun candidate -> authenticatesSource candidate source)))
                                    | _ -> false
                                // A declared exclusive source list is an upper bound (RE1); it also covers
                                // an inferred shared borrow, whose callers it loans more strongly.
                                | ExclusiveBorrow(target, declared) ->
                                    match relation with
                                    | ExclusiveBorrow(inferredTarget, inferredSources)
                                    | SharedBorrow(inferredTarget, inferredSources) ->
                                        covers target inferredTarget
                                        && (inferredSources
                                            |> List.forall (fun source ->
                                                declared
                                                |> List.exists (fun candidate -> authenticatesSource candidate source)))
                                    | _ -> false
                                | BackedBy(target, declared) ->
                                    match relation with
                                    | BackedBy(inferredTarget, inferredSources) ->
                                        covers target inferredTarget
                                        && (inferredSources
                                            |> List.forall (fun source ->
                                                declared
                                                |> List.exists (fun candidate -> authenticatesSource candidate source)))
                                    | _ -> false
                                | _ -> false))

                if not declared.IsEmpty && not authenticated then
                    let weakensSource =
                        inferred
                        |> List.exists (function
                            | SharedBorrow(_, sources)
                            | BackedBy(_, sources) ->
                                declared
                                |> List.exists (function
                                    | SharedBorrow(_, candidates)
                                    | BackedBy(_, candidates) ->
                                        sources
                                        |> List.exists (fun source ->
                                            candidates
                                            |> List.exists (fun candidate ->
                                                preciseSource candidate
                                                && candidate <> source
                                                && covers candidate source))
                                    | _ -> false)
                            | ExclusiveBorrow(_, sources) ->
                                declared
                                |> List.exists (function
                                    | ExclusiveBorrow(_, candidates) ->
                                        sources
                                        |> List.exists (fun source ->
                                            candidates
                                            |> List.exists (fun candidate ->
                                                preciseSource candidate
                                                && candidate <> source
                                                && covers candidate source))
                                    | _ -> false)
                            | _ -> false)

                    RecoveryProblem.set recoveryProblem
                    <| Some(
                        if weakensSource then
                            "MIR061 forwarded relation cannot weaken its source loan"
                        else
                            $"MIR062 invalid inferred relation summary in function#{FunctionId.value function'.FunctionId}: inferred={inferred}; declared={declared}"
                    )

        if
            recoveryProblem.Problem.IsNone
            && RelationDescriptor.hasOverlappingExclusiveWithoutDisjoint function'.Relations
        then
            RecoveryProblem.set recoveryProblem
            <| Some "MIR062 overlapping exclusive results lack Disjoint"

        let rec returnedPlaces path (value: MirValue) =
            match path, value.Kind with
            | [], _ -> valuePlaces value
            | _, MirLoadLocal local -> appendPath value.Type path { Root = local; Projections = [] } |> Option.toList
            | name :: rest, MirProduct(_, fields) ->
                fields
                |> List.tryPick (fun (field, nested) ->
                    if Map.tryFind field fieldNames = Some name then
                        Some(returnedPlaces rest nested)
                    else
                        None)
                |> Option.defaultValue []
            | caseName :: rest, MirSumCase(_, caseId, values) ->
                match Map.tryFind caseId caseDefinitions with
                | Some case when case.Name = caseName && case.Fields.Length = 1 ->
                    let rest =
                        match rest with
                        | fieldName :: fieldRest when fieldName = case.Fields.Head.Name -> fieldRest
                        | _ -> rest

                    values
                    |> List.tryHead
                    |> Option.map (returnedPlaces rest)
                    |> Option.defaultValue []
                | Some case when case.Name = caseName ->
                    match rest with
                    | fieldName :: fieldRest ->
                        List.zip case.Fields values
                        |> List.tryPick (fun (field, nested) ->
                            if field.Name = fieldName then
                                Some(returnedPlaces fieldRest nested)
                            else
                                None)
                        |> Option.defaultValue []
                    | [] -> valuePlaces value
                | _ -> []
            | _ ->
                place [] value
                |> Option.bind (appendPath value.Type path)
                |> Option.map List.singleton
                |> Option.defaultValue []

        // A loan of a caller place is covered by a boundary source that names it. A
        // reborrow of a local view (a split half, an exclusive subslice or another
        // view of the view: a loan of a carrier or of elements within it) borrows
        // what that carrier holds: it is covered when every lifetime loan the
        // carrier holds is.
        let reborrowedCarrier (place: Place) (carrier: Place) =
            carrier.Root = place.Root
            && startsWith carrier.Projections place.Projections
            && place.Projections
               |> List.skip carrier.Projections.Length
               |> List.forall (function
                   | IndexProjection _
                   | RangeProjection _
                   | AffineIndexProjection _
                   | AffineRangeProjection _ -> true
                   | FieldProjection _
                   | CaseFieldProjection _ -> false)

        let rec placeCovered visited boundary (place: Place) =
            let covers broader narrower =
                broader.Root = narrower.Root
                && broader.Path.Length <= narrower.Path.Length
                && List.take broader.Path.Length narrower.Path = broader.Path

            match callerBoundary place with
            | Some actual -> boundary = actual || covers boundary actual
            | None ->
                functionBoundaryPlace boundary
                |> Option.exists (fun declared ->
                    declared = place
                    || (declared.Root = place.Root
                        && declared.Projections.Length <= place.Projections.Length
                        && List.take declared.Projections.Length place.Projections = declared.Projections))
                || (not (Set.contains place.Root visited)
                    && (let carried =
                            issues
                            |> Seq.filter (fun (carriedIssue, carriers) ->
                                (carriedIssue.Kind = ExclusiveLoan
                                 || carriedIssue.Kind = SharedLoan
                                 || carriedIssue.Kind = BackingLoan)
                                && not (state.CarrierGuardIds.Contains carriedIssue.Loan)
                                && carriers |> Seq.exists (reborrowedCarrier place))
                            |> Seq.map (fst >> _.Place)
                            |> Seq.toList

                        not carried.IsEmpty
                        && carried |> List.forall (placeCovered (Set.add place.Root visited) boundary)))

        let authenticatesReturnedLoan returnedValue carrier (issue: LoanIssue) =

            let sourceCovered boundary =
                placeCovered Set.empty boundary issue.Place

            let targetCovered target =
                returnedPlaces target.Path returnedValue |> List.exists (carries carrier)
                || (target.Path.IsEmpty
                    && (resolvedCall returnedValue |> Option.exists borrowsResult)
                    && (valuePlaces returnedValue |> List.exists (carries carrier)))

            (RelationDescriptor.lending (functionSignature function') function'.Relations
             |> RelationDescriptor.relations
             |> List.exists (function
                 | SharedBorrow(({ Root = ResultRoot } as target), sources) when
                     issue.Kind = SharedLoan || issue.Kind = ExclusiveLoan
                     ->
                     targetCovered target && List.exists sourceCovered sources
                 | BackedBy(({ Root = ResultRoot } as target), sources) when issue.Kind = BackingLoan ->
                     targetCovered target && List.exists sourceCovered sources
                 // Each return path's loan lies within the listed upper bound (RE1); an
                 // exclusive contract also authorizes a shared loan of a listed source.
                 | ExclusiveBorrow(({ Root = ResultRoot } as target), sources) when
                     issue.Kind = ExclusiveLoan || issue.Kind = SharedLoan
                     ->
                     targetCovered target && List.exists sourceCovered sources
                 | InvalidatedBy(({ Root = ResultRoot } as target), NextChange source) when
                     issue.Kind = InvalidationLoan
                     ->
                     targetCovered target && sourceCovered source
                 | InvalidatedBy(({ Root = ResultRoot } as target), event) when issue.Kind = invalidationLoanKind event ->
                     targetCovered target && sourceCovered (eventPlace event)
                 | RetainedUntil(({ Root = ResultRoot } as target), event) when issue.Kind = retentionLoanKind event ->
                     targetCovered target && sourceCovered (eventPlace event)
                 | GenerationBound(({ Root = ResultRoot } as target), source) when issue.Kind = GenerationBoundLoan ->
                     targetCovered target && sourceCovered source
                 | _ -> false))

        let graph =
            graphFor recovery.Boundary recovery.FunctionPoints recovery.Graphs function'

        // A Take parameter's storage dies with the callee: a result backed by it
        // escapes, although its supplied value's dependencies may transfer (BA1).
        let isLocalSource (source: Place) =
            function'.Parameters
            |> List.exists (fun parameter -> parameter.LocalId = source.Root && parameter.Mode <> Take)
            |> not

        // Whether a returned or failed value is backed by one of this function's own
        // locals: None when it is not, Some witness when it is, the witness naming
        // the first such local found. The scan follows recovered origins:
        // compiler-known views to their operand, borrowing calls to the arguments
        // their result relations name, loads to their immutable initializer and
        // borrow-capable aggregates to their borrow-capable children. A value it
        // cannot classify (the final case) counts as local backing: rejecting an
        // unproven origin is sound, accepting it is not. `visited` holds the values
        // on the current path, so a cyclic initializer chain stops there (again
        // counted as local backing); every step is charged to the MIR work limit.
        let backedByLocal at (source: MirValue) : LocalId option option =
            let mutable work = 0

            let rec scan visited (source: MirValue) : LocalId option option =
                work <- work + 1

                if work > QueryLimits.defaults.MaxMirWork then
                    RecoveryProblem.set recoveryProblem
                    <| Some "MIR061 local escape recovery exceeds the bounded work limit"

                    Some None
                elif Set.contains source visited then
                    Some None
                else
                    let visited = Set.add source visited

                    let recovered =
                        recoverBorrowValues
                            recovery
                            (fun _ -> false)
                            (Set.singleton function'.FunctionId)
                            graph
                            at
                            at
                            source
                        |> List.map (fun (origin, _, _, _) -> origin)

                    let recoveredOrigins = if recovered.IsEmpty then [ source ] else recovered

                    recoveredOrigins
                    |> List.tryPick (fun origin ->
                        match compilerKnownLoan typeDefinitions origin with
                        | Some(operand, _, _) -> scan visited operand
                        | None ->
                            match resolvedCall origin with
                            | Some(signature, _, relations, _, arguments) ->
                                let sources =
                                    RelationDescriptor.relations relations
                                    |> List.collect (function
                                        | SharedBorrow({ Root = ResultRoot }, sources)
                                        | BackedBy({ Root = ResultRoot }, sources) -> sources
                                        | ExclusiveBorrow({ Root = ResultRoot }, sources) -> sources
                                        | _ -> [])

                                if sources.IsEmpty then
                                    if canCarryBorrow Set.empty origin.Type then
                                        None
                                    else
                                        Some None
                                else
                                    sources
                                    |> List.tryPick (fun boundary ->
                                        if staticBoundary signature arguments boundary then
                                            None
                                        else
                                            match BoundarySignature.item signature.HasReceiver boundary arguments with
                                            | Some argument -> scan visited argument
                                            | None -> Some None)
                            | None ->
                                match origin.Kind, place [] origin with
                                | _ when MirValue.isStaticConstant origin -> None
                                | MirPass(_, _, _, _, passed), _ -> scan visited passed
                                | MirLoadLocal local, Some _ when
                                    canCarryBorrow Set.empty origin.Type || Map.containsKey local origins.Snapshots
                                    ->
                                    match Map.tryFind local origins.Initializers with
                                    | Some initializer when initializer <> origin -> scan visited initializer
                                    | _ -> None
                                | _, Some source when isLocalSource source -> Some(Some source.Root)
                                | _, Some _ -> None
                                | _ when canCarryBorrow Set.empty origin.Type ->
                                    MirValue.children origin
                                    |> List.filter (fun child -> canCarryBorrow Set.empty child.Type)
                                    |> List.tryPick (scan visited)
                                | _ -> Some None)

            scan Set.empty source

        for block in function'.Blocks do
            match block.Terminator with
            | Some(MirReturn value) ->
                let at = Some(point block.Id block.Instructions.Length)

                if canCarryBorrow Set.empty function'.ResultType then
                    match backedByLocal at value with
                    | Some sourceLocal ->
                        RecoveryProblem.setRule
                            recoveryProblem
                            { violation BorrowedResultEscape (Some(block.Id, block.Instructions.Length)) with
                                SourceLocal = sourceLocal }
                            "MIR061 returned borrow is backed by a callee local"
                    | None -> ()

                let returned = valuePlaces value

                let exclusiveLoans target =
                    let targetPlaces = returnedPlaces target.Path value

                    [ for issue, carriers in issues do
                          if issue.Kind = ExclusiveLoan then
                              for carrier in carriers do
                                  if
                                      targetPlaces |> List.exists (carries carrier)
                                      && authenticatesReturnedLoan value carrier issue
                                  then
                                      yield issue.Loan, issue.Place ]
                    |> List.distinct

                let disjointAuthenticated left right =
                    exclusiveLoans left
                    |> List.exists (fun (leftLoan, leftPlace) ->
                        exclusiveLoans right
                        |> List.exists (fun (rightLoan, rightPlace) ->
                            leftLoan <> rightLoan
                            && (not (Relations.placeOverlaps leftPlace rightPlace)
                                || (disjointLoans
                                    |> Seq.exists (fun (first, second) ->
                                        (first = leftLoan && second = rightLoan)
                                        || (first = rightLoan && second = leftLoan))))))

                let forgedDisjoint =
                    RelationDescriptor.relations function'.Relations
                    |> List.exists (function
                        | Disjoint(({ Root = ResultRoot } as left), ({ Root = ResultRoot } as right)) ->
                            not (disjointAuthenticated left right)
                        | _ -> false)

                let unauthenticated =
                    issues
                    |> Seq.tryPick (fun (issue, carriers) ->
                        carriers
                        |> Seq.tryFind (fun carrier ->
                            returned |> List.exists (carries carrier)
                            && not (authenticatesReturnedLoan value carrier issue))
                        |> Option.map (fun carrier -> issue, carrier))

                match forgedDisjoint, unauthenticated with
                | true, _ ->
                    RecoveryProblem.set recoveryProblem
                    <| Some "MIR061 declared Disjoint is not produced by distinct exclusive loans"
                | false, Some(issue, carrier) ->
                    RecoveryProblem.setRule
                        recoveryProblem
                        (violation BorrowedResultEscape (Some(block.Id, block.Instructions.Length)))
                        $"MIR061 borrowed result cannot escape without an authenticated relation in function#{FunctionId.value function'.FunctionId}: {issue.Kind} {issue.Place} via {carrier}; declared={RelationDescriptor.relations function'.Relations}"
                | false, None -> ()
            | Some(MirFail value) when canCarryBorrow Set.empty value.Type ->
                // Failure has no result-relation slot. Recover the actual backing
                // at this exit as well as imported loan carriers: packing an entry
                // view into an error must not erase its call-only lifetime.
                let at = Some(point block.Id block.Instructions.Length)

                let sources =
                    recoverBorrowValues
                        recovery
                        (fun _ -> false)
                        (Set.singleton function'.FunctionId)
                        (graphFor recovery.Boundary recovery.FunctionPoints recovery.Graphs function')
                        at
                        at
                        value

                let retainsBacking =
                    sources
                    |> List.exists (fun (source, _, selection, _) ->
                        compilerKnownLoan typeDefinitions source |> Option.isSome
                        || (place [] source
                            |> Option.exists (fun sourcePlace ->
                                function'.Parameters
                                |> List.exists (fun parameter ->
                                    parameter.LocalId = sourcePlace.Root
                                    && (typeAtPlace
                                            typeDefinitions
                                            fixedArrays
                                            parameter.Type
                                            (sourcePlace.Projections @ selection)
                                        |> Option.exists (canCarryBorrow Set.empty))))))

                let escape = backedByLocal at value

                if escape.IsSome || retainsBacking || carriesImportedLoan value then
                    RecoveryProblem.setRule
                        recoveryProblem
                        { violation BorrowedResultEscape (Some(block.Id, block.Instructions.Length)) with
                            SourceLocal = Option.flatten escape }
                        "MIR061 borrowed failure cannot escape without an authenticated relation"
            | _ -> ()

    // A loan's affine index names its locals' values where the loan was created,
    // or where a loan of the same authority (the loan it re-issues or partitions)
    // was. Where a store of such a local can come between that creation and a
    // use of the loan, the index no longer names the element the loan holds, so
    // the loan covers the whole indexed place (BR-04, AFFINE-INDEX-FACT-001).
    let private freshenAffineIndices
        (reachable: Map<PointId, PointId list> -> (PointId -> bool) -> PointId -> Set<PointId>)
        (successorsByPoint: Map<PointId, PointId list>)
        (scope: AffineScope)
        (state: BorrowCollectedLoans)
        (loanUses: (LoanId * PointId) list)
        =
        let issues = state.Issues
        let loanKills = state.LoanKills

        let usesByLoan =
            loanUses
            |> List.groupBy fst
            |> Map.ofList
            |> Map.map (fun _ -> List.map snd >> Set.ofList)

        let killsByLoan =
            loanKills
            |> Seq.groupBy fst
            |> Map.ofSeq
            |> Map.map (fun _ -> Seq.map snd >> Set.ofSeq)

        let partners =
            state.SameAuthorityLoans
            |> Seq.collect (fun (left, right) -> [ left, right; right, left ])
            |> Seq.groupBy fst
            |> Map.ofSeq
            |> Map.map (fun _ -> Seq.map snd >> Seq.toList)

        let issuePoints =
            issues |> Seq.map (fun (issue, _) -> issue.Loan, issue.Point) |> Map.ofSeq

        let valueLocal =
            function
            | AffineLocal local
            | AffineLocalPlusConstant(local, _) -> Some local
            | AffineConstant _ -> None

        let projectionLocals =
            function
            | AffineIndexProjection value -> valueLocal value |> Option.toList
            | AffineRangeProjection range -> [ range.Start; range.EndExclusive ] |> List.choose valueLocal
            | FieldProjection _
            | CaseFieldProjection _
            | IndexProjection _
            | RangeProjection _ -> []

        let stale (issue: LoanIssue) locals =
            let kills = Map.tryFind issue.Loan killsByLoan |> Option.defaultValue Set.empty
            let blocked = kills.Contains

            let created =
                issue.Point
                :: (Map.tryFind issue.Loan partners
                    |> Option.defaultValue []
                    |> List.choose (fun partner -> Map.tryFind partner issuePoints))
                |> List.distinct
                |> List.map (reachable successorsByPoint blocked)
                |> Set.unionMany

            let changes =
                locals
                |> List.collect (fun local -> Map.tryFind local scope.Stores |> Option.defaultValue [])
                |> List.filter created.Contains

            let uses = Map.tryFind issue.Loan usesByLoan |> Option.defaultValue Set.empty

            changes
            |> List.collect (fun change -> Map.tryFind change successorsByPoint |> Option.defaultValue [])
            |> List.exists (fun next -> not (Set.intersect uses (reachable successorsByPoint blocked next)).IsEmpty)

        for index = 0 to issues.Count - 1 do
            let issue, carriers = issues[index]

            let freshPrefix =
                issue.Place.Projections
                |> List.takeWhile (fun projection -> (projectionLocals projection).IsEmpty)

            let locals =
                issue.Place.Projections |> List.collect projectionLocals |> List.distinct

            if not locals.IsEmpty && stale issue locals then
                issues[index] <-
                    { issue with
                        Place =
                            { issue.Place with
                                Projections = freshPrefix } },
                    carriers

    // Access construction consumes completed loan/export facts once, then freezes one
    // RelationInput. The original conditional solve and witness ordering are retained.
    let private solveAccesses
        (origins: BorrowOriginFacts)
        (recovery: BorrowRecoveryFacts)
        (state: BorrowCollectedLoans)
        (accessFacts: BorrowAccessFacts)
        entries
        =
        let function' = recovery.Function
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let blocks = origins.Blocks
        let localTypes = state.LocalTypes
        let pointIds = recovery.PointIds
        let point block index = pointIds[(block, index)]
        let place = place typeDefinitions
        let boundaryPlace = boundaryPlace origins
        let directCall = directCall origins.Boundary
        let terminatorCall = terminatorCall origins.Boundary
        let valuePlaces = valuePlaces typeDefinitions
        let affineValue = affineValueFor blocks origins.Affine
        let affineFacts = accessFacts.AffineFacts
        let edges = accessFacts.Edges
        let crossingFacts = queryCrossingFacts accessFacts.Crossing
        let recoveryProblem = recovery.Problem
        let issues = state.Issues
        let carrierGuardIds = state.CarrierGuardIds
        let disjointLoans = state.DisjointLoans
        let sharedLoanBackings = state.SharedLoanBackings
        let sharedStrongClaims = state.SharedStrongClaims
        let loanKills = state.LoanKills
        let unprovenIndexSources = state.UnprovenIndexSources
        let structuredReservations = state.StructuredReservations
        let structuredSharedLoans = state.StructuredSharedLoans
        let typeAtPlace = typeAtPlace typeDefinitions origins.Boundary.FixedArrays

        let isArrayPlace (source: Place) =
            Map.tryFind source.Root state.LocalTypes
            |> Option.bind (fun typeId -> typeAtPlace typeId source.Projections)
            |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
            |> Option.exists (fun definition ->
                match definition.Kind with
                | MirOwnedArray _ -> true
                | _ -> false)

        let stableOwnerPaths =
            stableOwnerPaths typeDefinitions accessFacts.StableOwnerTypes recoveryProblem accessFacts.OwnerPaths

        let stableOwnerSources = stableOwnerSources recovery accessFacts.RepeatedAllocations

        let carriesLifetime kind =
            kind = SharedLoan || kind = ExclusiveLoan || kind = BackingLoan

        // Only an immutable checked-index address with one immediate place
        // consumer receives two-phase authority. Retained/general MutViews keep
        // their ordinary exclusive loan. The CFG boundary ends reservations on
        // every failed-argument edge before cleanup, without activating them.
        let successorsByPoint =
            edges |> List.groupBy fst |> Map.ofList |> Map.map (fun _ -> List.map snd)

        let predecessorsByPoint =
            edges |> List.groupBy snd |> Map.ofList |> Map.map (fun _ -> List.map fst)

        let terminatorsByPoint =
            function'.Blocks
            |> List.map (fun block -> point block.Id block.Instructions.Length, block.Terminator)
            |> Map.ofList

        // One work budget bounds the point walks of the reservation, loan-use and
        // loop-declaration passes below; `pass` names the one that exhausts it.
        let mutable reservationWork = 0

        let reachableIn pass adjacency stop start =
            let seen = HashSet<PointId>()
            let pending = Stack<PointId>()
            pending.Push start

            while pending.Count > 0 && recoveryProblem.Problem.IsNone do
                let current = pending.Pop()

                if seen.Add current then
                    reservationWork <- reservationWork + 1

                    if reservationWork > QueryLimits.defaults.MaxMirWork then
                        RecoveryProblem.set recoveryProblem
                        <| Some $"MIR061 {pass} exceeds the bounded work limit"
                    elif not (stop current) then
                        Map.tryFind current adjacency
                        |> Option.defaultValue []
                        |> List.iter pending.Push

            seen |> Set.ofSeq

        let rec unwrapped (value: MirValue) =
            match value.Kind with
            | MirTransfer(_, _, nested) -> unwrapped nested
            | _ -> value

        let indexedConsumers = ResizeArray<LoanIssue * LocalId * PointId>()

        for issue, carriers in issues do
            if
                recoveryProblem.Problem.IsNone
                && issue.Kind = ExclusiveLoan
                && carriers.Count = 1
                && carriers[0].Projections.IsEmpty
            then
                let carrier = carriers[0].Root

                let indexed =
                    Map.tryFind carrier origins.Initializers
                    |> Option.map unwrapped
                    |> Option.bind (checkedPredecessorValue blocks)
                    |> Option.exists (fun value ->
                        match value.Kind with
                        | MirBinary(_, MirFixedArrayIndex, _) ->
                            Map.tryFind value.Type typeDefinitions
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | MirMutView _ -> true
                                | _ -> false)
                        | _ -> false)

                if indexed && not (recovery.MutableLocals.Contains carrier) then
                    let contains (value: MirValue) =
                        let nested = values value
                        reservationWork <- reservationWork + nested.Length

                        if reservationWork > QueryLimits.defaults.MaxMirWork then
                            RecoveryProblem.set recoveryProblem
                            <| Some "MIR061 indexed reservation recovery exceeds the bounded work limit"

                        nested |> List.exists (fun value -> value.Kind = MirLoadLocal carrier)

                    let rec changeConsumer (value: MirValue) =
                        if not (contains value) then
                            true
                        else
                            match value.Kind with
                            | MirPass(_, Change, false, None, passed) ->
                                place [] passed |> Option.exists (fun source -> source.Root = carrier)
                            | MirCall _
                            | MirCallableCall _
                            | MirInterfaceCall _ -> MirValue.children value |> List.forall changeConsumer
                            | _ -> false

                    let uses =
                        entries
                        |> List.choose (fun (at, _, instruction, roots) ->
                            let stored =
                                match instruction with
                                | Some(MirStoreField(local, _, _)) -> local = carrier
                                | _ -> false

                            if stored || List.exists contains roots then
                                let allowed =
                                    if stored then
                                        roots |> List.forall (contains >> not)
                                    else
                                        match Map.tryFind at terminatorsByPoint |> Option.flatten with
                                        | Some(MirCheckedBinary(left, MirFixedArrayIndex, right, _, _, _)) ->
                                            (place [] left |> Option.exists (fun source -> source.Root = carrier))
                                            && not (contains right)
                                        | _ -> roots |> List.forall changeConsumer

                                Some(at, allowed)
                            else
                                None)

                    match uses with
                    | [ consumer, true ] -> indexedConsumers.Add(issue, carrier, consumer)
                    | _ -> ()

        // A nested checked address refines the selected place. Keep every parent
        // reservation through the final store/call, including the child's RHS.
        // A retained or multiply consumed child cannot authenticate this chain.
        let consumersByCarrier =
            indexedConsumers
            |> Seq.map (fun (_, carrier, consumer) -> carrier, consumer)
            |> Map.ofSeq

        let childCarriersByPoint =
            origins.Initializers
            |> Map.toList
            |> List.choose (fun (local, value) ->
                match (unwrapped value).Kind with
                | MirInvokeSuccess predecessor ->
                    Map.tryFind predecessor blocks
                    |> Option.map (fun block -> point predecessor block.Instructions.Length, local)
                | _ -> None)
            |> List.groupBy fst
            |> Map.ofList
            |> Map.map (fun _ -> List.map snd)

        let finalConsumer initial =
            let visited = HashSet<PointId>()
            let mutable current = Some initial
            let mutable result = None

            while current.IsSome && recoveryProblem.Problem.IsNone do
                let at = current.Value
                current <- None
                reservationWork <- reservationWork + 1

                if reservationWork > QueryLimits.defaults.MaxMirWork then
                    RecoveryProblem.set recoveryProblem
                    <| Some "MIR061 indexed reservation recovery exceeds the bounded work limit"
                elif visited.Add at then
                    match Map.tryFind at terminatorsByPoint |> Option.flatten with
                    | Some(MirCheckedBinary(_, MirFixedArrayIndex, _, _, _, _)) ->
                        match Map.tryFind at childCarriersByPoint |> Option.defaultValue [] with
                        | [ child ] -> current <- Map.tryFind child consumersByCarrier
                        | _ -> ()
                    | _ -> result <- Some at

            result

        for issue, _, immediate in indexedConsumers do
            match finalConsumer immediate with
            | Some consumer ->
                let reachable = reachableIn "indexed reservation recovery"
                let backwards = reachable predecessorsByPoint (fun _ -> false) consumer
                let forwards = reachable successorsByPoint ((=) consumer) issue.Point
                let region = Set.intersect backwards forwards

                if region.Contains issue.Point && region.Contains consumer then
                    structuredReservations.Add
                        { Loan = issue.Loan
                          Place = issue.Place
                          ReservedAt = issue.Point
                          ActivatedAt = Some consumer
                          CompletedAt = None }

                    for source, target in edges do
                        if region.Contains source && (source = consumer || not (region.Contains target)) then
                            loanKills.Add(issue.Loan, target)
            | None -> ()

        let useCarriers (issue: LoanIssue) carriers =
            let visited = HashSet<LoanId>()
            let pending = Stack<_>()
            let result = ResizeArray<Place>()
            pending.Push(issue, carriers)

            while pending.Count > 0 do
                let parent, carriers = pending.Pop()

                if visited.Add parent.Loan then
                    result.AddRange carriers

                    if carriesLifetime parent.Kind && not (carrierGuardIds.Contains parent.Loan) then
                        for child, childCarriers in issues do
                            if
                                carriesLifetime child.Kind
                                && not (carrierGuardIds.Contains child.Loan)
                                && preserves parent.Kind child.Kind
                                && (carriers
                                    |> Seq.exists (fun carrier -> Relations.placeOverlaps carrier child.Place))
                            then
                                pending.Push(child, childCarriers)

            result |> Seq.distinct |> Seq.toList

        // Overwriting a whole carrier ends the loans that it alone holds for its
        // old value. Store recovery issued again, for the copy's own carrier,
        // every loan that a copy of that value still needs; a loan that also
        // reaches another carrier (a derived view) is kept. Uses of the carrier
        // after such a store belong to its new value.
        let wholeStores =
            entries
            |> List.choose (fun (pointId, _, instruction, _) ->
                match instruction with
                | Some(MirStoreLocal(local, _))
                | Some(MirSnapshotLocal(local, _)) -> Some(local, pointId)
                | _ -> None)
            |> List.groupBy fst
            |> Map.ofList
            |> Map.map (fun _ -> List.map snd >> Set.ofList)

        // A partition's guard of its span (SourceGuards) protects access through
        // the span's current value only: a whole store of the span or the end of
        // its scope ends it, while the halves keep the span's own loans.
        let scopeEnds =
            entries
            |> List.choose (fun (pointId, _, instruction, _) ->
                match instruction with
                | Some(MirStorageDead local) -> Some(local, pointId)
                | _ -> None)
            |> List.groupBy fst
            |> Map.ofList
            |> Map.map (fun _ -> List.map snd >> Set.ofList)

        let storeKills =
            issues
            |> Seq.choose (fun (issue, carriers) ->
                if carrierGuardIds.Contains issue.Loan then
                    None
                elif state.SourceGuards.Contains issue.Loan then
                    let root = issue.Place.Root

                    Some(
                        issue.Loan,
                        Set.union
                            (Map.tryFind root wholeStores |> Option.defaultValue Set.empty)
                            (Map.tryFind root scopeEnds |> Option.defaultValue Set.empty)
                    )
                else
                    match useCarriers issue carriers |> List.map _.Root |> List.distinct with
                    | [ root ] -> Map.tryFind root wholeStores |> Option.map (fun stores -> issue.Loan, stores)
                    | _ -> None)
            |> Map.ofSeq

        for loan, stores in Map.toSeq storeKills do
            for store in stores do
                loanKills.Add(loan, store)

        let loanUses =
            let reachable = reachableIn "loan use recovery"

            [ for issue, carriers in issues do
                  let carriers = useCarriers issue carriers
                  // A derived loan may reuse a mutable local that held an older
                  // value. Only uses reachable after this issue belong to the
                  // new authority; earlier reads are uses of that older value.
                  let reachableUses =
                      let kills = Map.tryFind issue.Loan storeKills |> Option.defaultValue Set.empty
                      reachable successorsByPoint kills.Contains issue.Point
                  // Reassigned carriers have uses of older values before this issue.
                  // Such uses do not belong to the new captured-place guard.
                  let guardReachable =
                      if carrierGuardIds.Contains issue.Loan then
                          Some(reachable successorsByPoint (fun _ -> false) issue.Point)
                      else
                          None

                  for pointId, _, instruction, roots in entries do
                      let used =
                          (roots |> List.collect valuePlaces)
                          @ (match instruction with
                             | Some(MirStoreField(local, _, _)) -> [ { Root = local; Projections = [] } ]
                             | _ -> [])

                      if
                          reachableUses.Contains pointId
                          && (guardReachable |> Option.forall (Set.contains pointId))
                          && (carriers
                              |> Seq.exists (fun carrier -> used |> List.exists (Relations.placeOverlaps carrier)))
                      then
                          yield issue.Loan, pointId ]

        // A local declared anew on every trip through a loop no longer carries
        // the preceding trip's view. A redeclaration on a cycle through the issue
        // cuts the old loan only when every carrier root is redeclared on that
        // cycle before it; an outer carrier, or one redeclared only after it,
        // keeps the loan live (DECLARATION-KILL-001).
        let declarations =
            entries
            |> List.choose (fun (pointId, _, instruction, _) ->
                match instruction with
                | Some(MirDeclareLocal(local, _, _)) -> Some(local, pointId)
                | _ -> None)

        let declarationPoints =
            declarations
            |> List.groupBy fst
            |> Map.ofList
            |> Map.map (fun _ -> List.map snd >> Set.ofList)

        let entryPoint = point function'.Blocks.Head.Id 0
        let withoutDeclaration = Dictionary<PointId, Set<PointId>>()
        let beforeRedeclaration = Dictionary<PointId * LocalId, Set<PointId>>()
        let reachable = reachableIn "loop declaration kill recovery"

        let reachableWithout declaration =
            match withoutDeclaration.TryGetValue declaration with
            | true, points -> points
            | _ ->
                let points = reachable successorsByPoint ((=) declaration) entryPoint
                withoutDeclaration.Add(declaration, points)
                points

        // The points an issue reaches before the root is declared again.
        let reachableBeforeRedeclaration issuePoint root =
            match beforeRedeclaration.TryGetValue((issuePoint, root)) with
            | true, points -> points
            | _ ->
                let redeclared = Map.tryFind root declarationPoints |> Option.defaultValue Set.empty

                let points = reachable successorsByPoint redeclared.Contains issuePoint
                beforeRedeclaration.Add((issuePoint, root), points)
                points

        for issue, carriers in issues do
            let forward = reachable successorsByPoint (fun _ -> false) issue.Point
            let backward = reachable predecessorsByPoint (fun _ -> false) issue.Point
            let roots = useCarriers issue carriers |> List.map _.Root |> List.distinct

            declarations
            |> List.filter (fun (local, declaration) ->
                List.contains local roots
                && forward.Contains declaration
                && backward.Contains declaration
                && not ((reachableWithout declaration).Contains issue.Point)
                && roots
                   |> List.forall (fun root ->
                       root = local
                       || not ((reachableBeforeRedeclaration issue.Point root).Contains declaration)))
            |> List.map snd
            |> List.distinct
            |> List.iter (fun declaration -> loanKills.Add(issue.Loan, declaration))

        for pointId, afterPoint, _, roots in entries do
            // The child's reservation of one place: exclusive (a Change) or shared.
            let reserve exclusive source =
                let loan = LoanId.create state.NextLoan
                state.NextLoan <- state.NextLoan + 1

                if exclusive then
                    structuredReservations.Add
                        { Loan = loan
                          Place = source
                          ReservedAt = pointId
                          ActivatedAt = afterPoint |> Option.orElse (Some pointId)
                          CompletedAt = None }
                else
                    structuredSharedLoans.Add loan |> ignore

                    issues.Add(
                        { Loan = loan
                          Origin = OriginId.create (LoanId.value loan)
                          Place = source
                          Kind = SharedLoan
                          Point = pointId },
                        ResizeArray [ source ]
                    )

                loan

            let carrying (captured: Place) =
                issues
                |> Seq.filter (fun (_, carriers) ->
                    carriers
                    |> Seq.exists (fun carrier -> carries carrier captured || carries captured carrier))
                |> Seq.map fst
                |> Seq.toList

            for value in roots |> List.collect values do
                match value.Kind with
                | MirBinary(_, MirStructuredChildStart _, { Kind = MirClosedThunk(_, captures, _, _, _) }) ->
                    for _, capture in captures do
                        match capture.Kind with
                        | MirPass(_, (Look | Change as mode), _, _, passed) ->
                            let mode = captureAuthority typeDefinitions mode passed

                            place [] passed
                            |> Option.iter (fun captured ->
                                carrying captured
                                |> List.tryFind (fun issue -> mode <> Change || issue.Kind = ExclusiveLoan)
                                |> Option.map _.Place
                                |> Option.defaultValue captured
                                |> reserve (mode = Change)
                                |> ignore)
                        // A Take capture transfers the taken value into the child (BA1):
                        // the child holds every dependency the value carries, so each
                        // lending loan it carries is reserved for the child, exclusively
                        // when it is exclusive, as one authority with that loan. Another
                        // dependency (backing, an event) rides with a lending loan of the
                        // same place, or else is held shared. A value that carries no
                        // loan borrows nothing.
                        | MirPass(_, Take, _, _, passed) ->
                            place [] passed
                            |> Option.iter (fun captured ->
                                let carried = carrying captured

                                let lent (issue: LoanIssue) =
                                    issue.Kind = ExclusiveLoan || issue.Kind = SharedLoan

                                for issue in carried do
                                    if lent issue then
                                        let loan = reserve (issue.Kind = ExclusiveLoan) issue.Place
                                        state.SameAuthorityLoans.Add(issue.Loan, loan)
                                    elif
                                        not (
                                            carried
                                            |> List.exists (fun other ->
                                                lent other && Relations.placeOverlaps other.Place issue.Place)
                                        )
                                    then
                                        reserve false issue.Place |> ignore)
                        | _ -> ()
                | _ -> ()

        // A scoped local's storage ends at each MirStorageDead, where every live
        // loan of it conflicts. The store that initializes its next declaration
        // (a loop's next trip) begins new storage, so it is not a second write
        // of the old one.
        let scopedInitializers =
            let scoped =
                function'.Blocks
                |> Seq.collect _.Instructions
                |> Seq.choose (function
                    | MirStorageDead local -> Some local
                    | _ -> None)
                |> Set.ofSeq

            function'.Blocks
            |> Seq.collect (fun block ->
                block.Instructions
                |> List.pairwise
                |> List.indexed
                |> List.choose (fun (index, pair) ->
                    match pair with
                    | MirDeclareLocal(declared, _, _), MirStoreLocal(stored, _) when
                        declared = stored && scoped.Contains stored
                        ->
                        Some(point block.Id (index + 1))
                    | _ -> None))
            |> HashSet

        let accesses = ResizeArray<Access>()
        let crossingDemands = ResizeArray<CrossingDemand>()
        let suspensionDemands = ResizeArray<SuspensionDemand>()

        let retainedBackingType typeId =
            Map.tryFind typeId typeDefinitions
            |> Option.exists (fun definition -> MirFacts.isViewDescriptor definition.Kind)

        let elementIndex (value: MirValue) =
            checkedPredecessorValue blocks value |> Option.defaultValue value

        // The place a call argument names. Beyond `place`, it names an element of a
        // fixed array (an unchecked index, or the success value of a checked one), so
        // `change a[0].Y` reaches a: a constant index is that element, an affine one
        // its affine element, and any other index every element.
        let rec argumentPlace projections (value: MirValue) =
            placeWith elementPlace typeDefinitions projections value

        and elementPlace projections (value: MirValue) =
            match (elementIndex value).Kind with
            | MirBinary(operand, (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex), index) ->
                let projection =
                    match affineValue Set.empty index with
                    | Some(AffineConstant index) when index <= uint64 System.Int32.MaxValue ->
                        IndexProjection(int index)
                    | Some index -> AffineIndexProjection index
                    | None -> RangeProjection(0UL, System.UInt64.MaxValue)

                argumentPlace (projection :: projections) operand
            | _ -> None

        // Whether a passed value names the caller's place: a local, a field path or an
        // element of a fixed array, not a view constructed from a place.
        let rec namesArgumentPlace (value: MirValue) =
            match value.Kind, (elementIndex value).Kind with
            | (MirLoadLocal _ | MirField _), _
            | _, MirBinary(_, (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex), _) -> true
            | MirUnary(MirViewRead, nested), _ -> namesArgumentPlace nested
            | _ -> false

        // A callee's summary access reaches the caller through the argument's own place.
        // A path into a view-struct argument is not resolved to the backing its
        // initializer borrows: the argument's loans already cover that backing, and
        // an access resolved there would conflict with the very loan the call uses.
        // An argument with no place (a computed value) keeps the relation boundary.
        let argumentAccessPlace (signature: BoundarySignature) (arguments: MirValue list) (target: BoundaryPlace) =
            let passed =
                BoundarySignature.item signature.HasReceiver target arguments
                |> Option.map (fun argument ->
                    match argument.Kind with
                    | MirPass(_, _, _, _, nested) -> nested
                    | _ -> argument)

            match passed with
            | Some passed when namesArgumentPlace passed ->
                argumentPlace [] passed
                |> Option.bind (fun argumentPlace ->
                    appendProjections typeDefinitions passed.Type target.Path argumentPlace.Projections
                    |> Option.map (fun projections ->
                        { argumentPlace with
                            Projections = projections }))
                |> Option.orElseWith (fun () -> boundaryPlace signature arguments target)
            | _ -> boundaryPlace signature arguments target

        // A write through a write token lent by Look (to a callee or a closure) needs a
        // directly held token (OD2b). A place under a Look parameter that is not itself a
        // token is a shared downgrade, which cannot regain write authority: the binder
        // rejects it in concrete code, and a generic instance, whose forwarded value
        // substitution made a token, is rejected here.
        let sharedParameters =
            function'.Parameters
            |> List.filter (fun parameter ->
                parameter.Mode = Look
                && not (MirParameterPassing.writeToken typeDefinitions parameter.Type))
            |> List.map _.LocalId
            |> Set.ofList

        // A local that holds a value read from under a shared root (`let t = b.V`)
        // is an alias of the downgraded token, which OD2b's "aliases" covers: any one
        // store of such a value makes the local shared. Flow-insensitive, so a local
        // later reassigned an owned token stays shared (fail-closed).
        let sharedRoots =
            let stores =
                function'.Blocks
                |> List.collect _.Instructions
                |> List.choose (function
                    | MirStoreLocal(local, value)
                    | MirSnapshotLocal(local, value) -> Some(local, value)
                    | _ -> None)

            let rec close roots =
                let grown =
                    stores
                    |> List.fold
                        (fun roots (local, value) ->
                            match argumentPlace [] value with
                            | Some source when Set.contains source.Root roots -> Set.add local roots
                            | _ -> roots)
                        roots

                if grown = roots then roots else close grown

            close sharedParameters

        let addLentTokenWrite pointId (source: Place) =
            if sharedRoots.Contains source.Root then
                RecoveryProblem.setRule
                    recoveryProblem
                    { Rule = SharedTokenWrite
                      FunctionId = function'.FunctionId
                      Location =
                        recovery.PointIds
                        |> Seq.tryPick (fun (KeyValue(location, candidate)) ->
                            if candidate = pointId then Some location else None)
                      SourceLocal = Some source.Root }
                    "MIR067 a write token reached through a Look parameter lends no write authority"

            accesses.Add
                { Point = pointId
                  Place = source
                  Kind = WriteAccess }

        let addArgumentAccesses pointId call (arguments: MirValue list) =
            let stableReceiver =
                call
                |> Option.exists (fun ((signature: BoundarySignature), _, relations, _, _) ->
                    if not signature.HasReceiver then
                        false
                    else
                        let relations = RelationDescriptor.relations relations

                        (relations
                         |> List.exists (function
                             | SharedBorrow({ Root = ResultRoot }, sources) ->
                                 sources
                                 |> List.exists (fun source -> source.Root = ReceiverRoot && not source.Path.IsEmpty)
                             | _ -> false))
                        && (relations
                            |> List.exists (function
                                | BackedBy({ Root = ResultRoot }, sources) ->
                                    sources
                                    |> List.exists (fun source ->
                                        source.Root = ReceiverRoot && not source.Path.IsEmpty)
                                | _ -> false))
                        && (relations
                            |> List.exists (function
                                | InvalidatedBy({ Root = ResultRoot }, NextChange { Root = ReceiverRoot }) -> true
                                | _ -> false)
                            |> not))

            match
                call
                |> Option.bind (fun ((signature: BoundarySignature), _, _, summary, _) ->
                    summary |> Option.map (fun value -> signature, value))
            with
            | Some(signature, summary) ->
                for access in AccessSummary.accesses summary do
                    match argumentAccessPlace signature arguments access.Target with
                    | Some place ->
                        let kind =
                            match access.AccessKind with
                            | AccessLook
                            | AccessRetain -> ReadAccess
                            | AccessChange -> WriteAccess
                            | AccessTake -> MoveAccess
                            | AccessInvalidate -> InvalidateAccess

                        // A Change of a write token the callee holds by Look is a write
                        // through the lent token.
                        let lentToken =
                            match
                                BoundarySignature.item signature.HasReceiver { access.Target with Path = [] } arguments
                            with
                            | Some { Kind = MirPass(_, Look, _, _, passed) } ->
                                MirParameterPassing.writeToken typeDefinitions passed.Type
                            | _ -> false

                        if kind = WriteAccess && lentToken then
                            addLentTokenWrite pointId place
                        else
                            accesses.Add
                                { Point = pointId
                                  Place = place
                                  Kind = kind }
                    | None -> ()
            | None ->
                for argument in arguments do
                    match argument.Kind with
                    | MirPass(0, Change, _, _, _) when stableReceiver -> ()
                    | MirPass(_, Change, _, _, passed) ->
                        argumentPlace [] passed
                        |> Option.iter (fun place ->
                            accesses.Add
                                { Point = pointId
                                  Place = place
                                  Kind = WriteAccess })
                    // A directly held write token passed by Look lends exclusive authority
                    // over its referent (OD2b): without a summary, the callee may write it.
                    | MirPass(_, Look, _, _, passed) when MirParameterPassing.writeToken typeDefinitions passed.Type ->
                        argumentPlace [] passed |> Option.iter (addLentTokenWrite pointId)
                    | MirPass(_, Take, _, _, passed) ->
                        argumentPlace [] passed
                        |> Option.iter (fun place ->
                            accesses.Add
                                { Point = pointId
                                  Place = place
                                  Kind = MoveAccess })
                    | _ -> ()

        let addBoundaryEventAccesses pointId ((signature: BoundarySignature), _, relations, _, arguments) =
            RelationDescriptor.relations relations
            |> List.iter (function
                | InvalidatedBy(target, event) when target = eventPlace event ->
                    boundaryPlace signature arguments target
                    |> Option.iter (fun place ->
                        accesses.Add
                            { Point = pointId
                              Place = place
                              Kind = eventAccessKind event })
                | _ -> ())

        let addBoundaryCrossingDemands pointId ((signature: BoundarySignature), _, relations, _, arguments) =
            RelationDescriptor.relations relations
            |> List.iter (function
                | CrossingRequirement(target, fact) ->
                    boundaryPlace signature arguments target
                    |> Option.iter (fun place ->
                        crossingDemands.Add
                            { Point = pointId
                              Place = place
                              Fact = fact })
                | _ -> ())

        // One call's accesses: its argument accesses (the applied summary, or the
        // parameter modes) and its boundary events and crossing demands. `arguments`
        // are the call's own; a callable call passes its callable value first.
        let addCallAccesses pointId call arguments =
            addArgumentAccesses pointId call arguments

            call
            |> Option.iter (fun call ->
                addBoundaryEventAccesses pointId call
                addBoundaryCrossingDemands pointId call)

        let addThreadCaptureDemands pointId factForMode (captures: (FieldId * MirValue) list) =
            captures
            |> List.iter (fun (_, (capture: MirValue)) ->
                match capture.Kind with
                | MirPass(_, mode, _, _, passed) ->
                    factForMode mode
                    |> Option.iter (fun fact ->
                        place [] passed
                        |> Option.iter (fun place ->
                            crossingDemands.Add
                                { Point = pointId
                                  Place = place
                                  Fact = fact }))
                | _ -> ())

        let borrowCapable =
            MirParameterPassing.borrowCapable typeDefinitions origins.Boundary.FixedArrays

        // The arguments a call's evaluation reads. An argument the callee receives by
        // address (a Change place, or a Look place the passing rule lends by address)
        // is reached by the callee's summary through its own place (argumentAccessPlace),
        // so evaluating it reads nothing more (BR-54). Every other argument is read where
        // the caller evaluates it: a Look argument passed by value is copied at the call,
        // whatever the summary says. Without a summary every argument is read.
        let readArguments
            ((signature: BoundarySignature), _, relations, summary: AccessSummary option, arguments: MirValue list)
            =
            match summary with
            | None -> arguments
            | Some _ ->
                let modes =
                    arguments
                    |> List.map (fun argument ->
                        match argument.Kind with
                        | MirPass(_, mode, _, _, _) -> mode
                        | _ -> Look)

                let passing =
                    MirParameterPassing.ofSignature
                        borrowCapable
                        signature.HasReceiver
                        modes
                        (arguments |> List.map _.Type)
                        relations

                List.zip arguments passing
                |> List.filter (fun (argument, passing) ->
                    match argument.Kind with
                    | MirPass(_, (Change | Look), _, _, passed) when
                        passing = PassByAddress && namesArgumentPlace passed
                        ->
                        (argumentPlace [] passed).IsNone
                    | _ -> true)
                |> List.map fst

        // Metadata extraction does not read a container's borrowed elements. Reads
        // needed to obtain a descriptor (calls or view dereferences) still count.
        let rec readValuePlaces (value: MirValue) =
            match value.Kind with
            | MirTransfer(true, _, operand) when
                Map.tryFind operand.Type typeDefinitions
                |> Option.exists (fun definition ->
                    match definition.Kind with
                    | MirOwnedArray _ -> true
                    | _ -> false)
                ->
                descriptorReads operand
            | MirUnary((MirStringByteCount | MirSpanCount | MirMutableSpanCount | MirFixedArrayCount | MirListCount | MirListCapacity | MirListIsEmpty),
                       operand) -> descriptorReads operand
            | _ ->
                match place [] value, directCall value with
                | Some source, _ -> [ source ]
                | None, Some call -> readArguments call |> List.collect readValuePlaces
                | None, None -> MirValue.children value |> List.collect readValuePlaces

        and descriptorReads (value: MirValue) =
            match value.Kind with
            | MirLoadLocal _ -> []
            | MirPass(_, Look, _, _, nested)
            | MirOpaquePack(_, nested) -> descriptorReads nested
            | MirField(receiver, _)
            | MirCasePayload(receiver, _, _, _) ->
                match Map.tryFind receiver.Type typeDefinitions with
                | Some { Kind = MirView _ }
                | Some { Kind = MirMutView _ } -> readValuePlaces value
                | _ -> descriptorReads receiver
            | _ -> readValuePlaces value

        let plannedSuspensions =
            (if
                 function'.Blocks
                 |> List.exists (fun block ->
                     block.Instructions
                     |> List.exists (function
                         | MirSuspendPoint _ -> true
                         | _ -> false))
             then
                 None
             else
                 function'.Frame)
            |> Option.map _.AwaitPoints
            |> Option.defaultValue []
            |> List.map (fun planned ->
                point planned.BlockId planned.InstructionIndex, planned.LiveLocals @ planned.PendingLiveLocals)
            |> Map.ofList

        for pointId, _, instruction, roots in entries do
            let suspensionLocals =
                match instruction with
                | Some(MirSuspendPoint(_, _, liveLocals, pendingLiveLocals, _, _)) -> liveLocals @ pendingLiveLocals
                | _ -> Map.tryFind pointId plannedSuspensions |> Option.defaultValue []

            suspensionLocals
            |> List.distinct
            |> List.iter (fun local ->
                Map.tryFind local localTypes
                |> Option.iter (fun typeId ->
                    let place = { Root = local; Projections = [] }
                    let contextFacts = crossingFacts typeId

                    if contextFacts.Contains NoSuspendRequired then
                        suspensionDemands.Add
                            { Point = pointId
                              Place = place
                              Requirement = NoSuspendRequirement }

                    if retainedBackingType typeId then
                        suspensionDemands.Add
                            { Point = pointId
                              Place = place
                              Requirement = RetainedSharedBackingRequirement }

                    if contextFacts.Contains NoSendRequired then
                        suspensionDemands.Add
                            { Point = pointId
                              Place = place
                              Requirement = ContextRequirement NoSendRequired }))

            let terminator =
                if instruction.IsNone then
                    blocks
                    |> Map.values
                    |> Seq.tryFind (fun block -> point block.Id block.Instructions.Length = pointId)
                    |> Option.bind _.Terminator
                else
                    None

            let terminatorCall = terminatorCall terminator

            // A terminator call's roots are its arguments.
            let readPlaces =
                terminatorCall
                |> Option.map readArguments
                |> Option.defaultValue roots
                |> List.collect (fun value ->
                    match value.Kind with
                    | MirBinary(operand,
                                (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex),
                                { Kind = MirUnsignedConstant index }) when index <= uint64 System.Int32.MaxValue ->
                        place [] operand
                        |> Option.map (fun source ->
                            [ { source with
                                  Projections = source.Projections @ [ IndexProjection(int index) ] } ])
                        |> Option.defaultValue []
                    | MirBinary(operand,
                                (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex),
                                index) ->
                        match place [] operand, affineValue Set.empty index with
                        | Some source, Some index ->
                            [ { source with
                                  Projections = source.Projections @ [ AffineIndexProjection index ] } ]
                        | _ -> []
                    | _ -> readValuePlaces value)

            for place in readPlaces do
                accesses.Add
                    { Point = pointId
                      Place = place
                      Kind = ReadAccess }

            for value in roots |> List.collect values do
                match value.Kind with
                | MirUnary(MirSharedRelease, operand) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = MoveAccess })
                | MirBinary(operand, MirMutableSpanGetDisjointMut, _) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirBinary(operand, MirListAddReserved, _) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirBinary(operand, MirSmallListRemove, _) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirBinary(operand, MirSmallListDrain, _) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirUnary(MirListNext, operand) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirUnary(MirRangeIterNext, operand) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirUnary(MirSmallListClear, operand) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirBinary(_, MirRetainedCallbackStart _, { Kind = MirClosedThunk(_, captures, _, _, _) }) ->
                    addThreadCaptureDemands pointId (fun _ -> Some SendRequired) captures
                // A write token captured by Look is lent to the closure exclusively where
                // the closure is built, as a Look pass of it to a callee writes it (BR-80):
                // every live view derived from the token meets that write.
                | MirClosedThunk(_, captures, _, _, _) ->
                    for _, capture in captures do
                        match capture.Kind with
                        | MirPass(_, Look, _, _, passed) when captureAuthority typeDefinitions Look passed = Change ->
                            place [] passed |> Option.iter (addLentTokenWrite pointId)
                        | _ -> ()
                | MirCall(_, arguments)
                | MirInterfaceCall(_, _, _, arguments, _) -> addCallAccesses pointId (directCall value) arguments
                | MirCallableCall(callable, arguments) ->
                    addCallAccesses pointId (directCall value) (callable :: arguments)
                | _ ->
                    // Creating an exclusive view writes its source where it is
                    // evaluated, whether or not a carrier stores it: a view built
                    // inside an argument meets every live loan of its source.
                    match compilerKnownLoan typeDefinitions value with
                    | Some(operand, kinds, _) when List.contains ExclusiveLoan kinds ->
                        place [] operand
                        |> Option.iter (fun source ->
                            accesses.Add
                                { Point = pointId
                                  Place = compilerKnownLoanSource affineValue value source
                                  Kind = WriteAccess })
                    | _ -> ()

            let receiverWrite receiver =
                place [] receiver
                |> Option.iter (fun source ->
                    accesses.Add
                        { Point = pointId
                          Place = source
                          Kind = WriteAccess })

            match terminator with
            | Some(MirInvoke(_, arguments, _, _))
            | Some(MirInvokeNoPanic(_, arguments, _))
            | Some(MirInvokePanic(_, arguments, _, _))
            | Some(MirInvokeFailurePanic(_, arguments, _, _, _))
            | Some(MirInterfaceInvoke(_, _, _, arguments, _, _, _))
            | Some(MirInterfaceInvokeNoPanic(_, _, _, arguments, _, _))
            | Some(MirInterfaceInvokePanic(_, _, _, arguments, _, _, _))
            | Some(MirInterfaceInvokeFailurePanic(_, _, _, arguments, _, _, _, _)) ->
                addCallAccesses pointId terminatorCall arguments
            | Some(MirCallableInvoke(callable, arguments, _, _, _)) ->
                addCallAccesses pointId terminatorCall (callable :: arguments)
            | Some(MirSmallListAdd(receiver, _, _, _))
            | Some(MirCheckedBinary(receiver, MirListAddReserved, _, _, _, _))
            | Some(MirListReserve(receiver, _, _, _))
            | Some(MirSystemListReserve(receiver, _, _, _))
            | Some(MirSmallListSet(receiver, _, _, _, _)) -> receiverWrite receiver
            | _ -> ()

            match instruction with
            | Some(MirStorageDead local) ->
                accesses.Add
                    { Point = pointId
                      Place = { Root = local; Projections = [] }
                      Kind = ScopeEndAccess }
            | Some(MirStorageReclaim place) ->
                accesses.Add
                    { Point = pointId
                      Place =
                        { Root = place.Root
                          Projections = place.FieldPath |> List.map (snd >> FieldProjection) }
                      Kind = MoveAccess }
            | Some(MirStoreField(local, path, _)) ->
                accesses.Add
                    { Point = pointId
                      Place =
                        { Root = local
                          Projections = path |> List.map (snd >> FieldProjection) }
                      Kind = WriteAccess }
            | Some(MirSnapshotLocal(local, _))
            | Some(MirStoreLocal(local, _)) when not (scopedInitializers.Contains pointId) ->
                accesses.Add
                    { Point = pointId
                      Place = { Root = local; Projections = [] }
                      Kind = WriteAccess }
            | _ -> ()

        let originalAccesses = accesses |> Seq.toList
        let sharedBackingReleases = ResizeArray<PointId * Place * Place * BackingId>()

        for access in originalAccesses do
            match Map.tryFind access.Place.Root localTypes with
            | Some typeId ->
                let paths =
                    if access.Kind = ReadAccess then
                        if isArrayPlace access.Place then
                            [ access.Place.Projections ]
                        else
                            []
                    else
                        typeAtPlace typeId access.Place.Projections
                        |> Option.map stableOwnerPaths
                        |> Option.defaultValue []
                        |> List.map (fun path -> access.Place.Projections @ path)

                for path in paths do
                    match
                        stableOwnerSources
                            access.Point
                            { Kind = MirLoadLocal access.Place.Root
                              Type = typeId }
                            path
                    with
                    | Some sources ->
                        match sources with
                        | [ source ] when access.Kind = MoveAccess ->
                            sharedStrongClaims
                            |> Seq.filter (fun claim ->
                                claim.Place = access.Place && claim.DischargedAt = Some access.Point)
                            |> Seq.iter (fun claim ->
                                sharedBackingReleases.Add(access.Point, source, access.Place, claim.Backing))
                        | _ -> ()

                        for source in sources do
                            if source <> access.Place then
                                accesses.Add { access with Place = source }
                    | None -> ()
            | None -> ()

        let conflicts = ResizeArray<BorrowConflict>()

        let suspensionConflicts = ResizeArray<SuspensionConflict>()
        let solverRules = ResizeArray<MirRuleViolation>()

        freshenAffineIndices (reachableIn "affine index staleness") successorsByPoint origins.Affine state loanUses

        let crossingEvidence =
            crossingDemands
            |> Seq.choose (fun demand ->
                Map.tryFind demand.Place.Root localTypes
                |> Option.bind (fun root -> typeAtPlace root demand.Place.Projections)
                |> Option.map (fun typeId ->
                    crossingFacts typeId
                    |> Set.toList
                    |> List.map (fun fact -> { Place = demand.Place; Fact = fact })))
            |> Seq.collect id
            |> Seq.distinct
            |> Seq.toList

        if
            recoveryProblem.Problem.IsNone
            && (issues.Count > 0
                || structuredReservations.Count > 0
                || crossingDemands.Count > 0
                || suspensionDemands.Count > 0)
        then
            let solvedProblem, solved =
                solveBoundaryLoans
                    function'
                    pointIds
                    issues
                    unprovenIndexSources
                    { Points = pointIds.Values |> Seq.toList
                      Edges = edges
                      Loans =
                        let reserved = structuredReservations |> Seq.map _.Loan |> Set.ofSeq

                        issues
                        |> Seq.map fst
                        |> Seq.filter (fun issue -> not (reserved.Contains issue.Loan))
                        |> Seq.toList
                      LoanUses =
                        loanUses
                        @ [ for issue, _ in issues do
                                if structuredSharedLoans.Contains issue.Loan then
                                    // A child's shared loan is used by the later accesses of
                                    // its place, never by those before the child starts.
                                    let after =
                                        reachableIn
                                            "structured shared loan uses"
                                            successorsByPoint
                                            (fun _ -> false)
                                            issue.Point

                                    for access in accesses do
                                        if
                                            Relations.placeOverlaps issue.Place access.Place
                                            && after.Contains access.Point
                                        then
                                            yield issue.Loan, access.Point ]
                      LoanKills = loanKills |> Seq.toList
                      ChangeReservations = structuredReservations |> Seq.toList
                      Accesses = accesses |> Seq.toList
                      DisjointPlaces = []
                      AffineFacts = affineFacts
                      DisjointLoans = disjointLoans |> Seq.distinct |> Seq.toList
                      SameAuthorityLoans = state.SameAuthorityLoans |> Seq.distinct |> Seq.toList
                      SharedStrongClaims = sharedStrongClaims |> Seq.toList
                      SharedLoanBackings = sharedLoanBackings |> Seq.distinct |> Seq.toList
                      SharedBackingReleases = sharedBackingReleases |> Seq.distinct |> Seq.toList
                      LoanCarriers =
                        issues
                        |> Seq.collect (fun (issue, carriers) ->
                            carriers |> Seq.map (fun carrier -> issue.Loan, carrier))
                        |> Seq.distinct
                        |> Seq.toList
                      CrossingEvidence = crossingEvidence
                      CrossingDemands = crossingDemands |> Seq.toList
                      SuspensionResumePolicy = SameExecutionContextSameNativeThread
                      SuspensionDemands = suspensionDemands |> Seq.toList
                      Backings = []
                      PlaceBackings = []
                      Invalidations = []
                      RegionChildren = []
                      Marks = []
                      BackingsAfterMarks = []
                      Rewinds = [] }

            RecoveryProblem.set recoveryProblem <| solvedProblem
            conflicts.AddRange solved.Borrows
            suspensionConflicts.AddRange solved.Suspensions
            solverRules.AddRange solved.Rules

        recoveryProblem.Problem,
        { Borrows = conflicts |> Seq.toList
          Suspensions = suspensionConflicts |> Seq.toList
          Rules = Seq.toList solverRules @ Option.toList recoveryProblem.Rule }


    // Carrier propagation and provenance rejection share the original issue buffers.
    // Source expansion owns its bounded cache; this stage preserves all checks before
    // returned-boundary authentication and access construction.
    let private forwardLoans
        (origins: BorrowOriginFacts)
        (recovery: BorrowRecoveryFacts)
        (state: BorrowCollectedLoans)
        (closureCaptures: Map<FunctionId, Set<LocalId>>)
        (boundaryViewTypes: Set<TypeId>)
        repeatedAllocations
        entries
        (retentions: CallRetention list)
        (invokedEnvironments: Map<PointId, (FunctionId * MirValue list) list>)
        =
        let builtins = recovery.Builtins
        let function' = recovery.Function
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let functions = origins.Boundary.Calls.Functions
        let blocks = origins.Blocks
        let issues = state.Issues
        let carrierGuardIds = state.CarrierGuardIds
        let recoveryProblem = recovery.Problem
        let recoveryFacts = recovery
        let point block index = recovery.PointIds[(block, index)]
        let place = place typeDefinitions
        let valuePlaces = valuePlaces typeDefinitions
        let directCall = directCall origins.Boundary
        let resolvedCall = resolvedCall origins
        let terminatorCall = terminatorCall origins.Boundary

        let canCarryBorrow _ typeId =
            typeId = builtins.StringView || recovery.BorrowTypes.Contains typeId

        let graphFor = graphFor recovery.Boundary recovery.FunctionPoints recovery.Graphs
        let recoverBorrowValues = recoverBorrowValues recovery (fun _ -> false)

        let borrowResultValues at root =
            recoverBorrowValues (Set.singleton function'.FunctionId) (graphFor function') at at root

        let directBorrowResultValues point root =
            recoverBorrowValues (Set.singleton function'.FunctionId) (graphFor function') None (Some point) root

        let changedCapturePlaces = changedCapturePlaces recovery
        let typeAtPlace = typeAtPlace typeDefinitions origins.Boundary.FixedArrays

        let isArrayPlace (source: Place) =
            Map.tryFind source.Root state.LocalTypes
            |> Option.bind (fun typeId -> typeAtPlace typeId source.Projections)
            |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
            |> Option.exists (fun definition ->
                match definition.Kind with
                | MirOwnedArray _ -> true
                | _ -> false)

        let stablePlaceSources at (source: Place) =
            Map.tryFind source.Root state.LocalTypes
            |> Option.bind (fun typeId ->
                stableOwnerSources
                    recovery
                    repeatedAllocations
                    at
                    { Kind = MirLoadLocal source.Root
                      Type = typeId }
                    source.Projections)

        let needsCarrierGuard local =
            recovery.MutableLocals.Contains local
            && (Map.tryFind local state.LocalTypes
                |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
                |> Option.exists (fun definition -> definition.Kind = MirUnion))

        let tracksMutableCarrier local =
            not (recovery.MutableLocals.Contains local)
            || (Map.tryFind local state.LocalTypes
                |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
                |> Option.exists (fun definition -> definition.Kind = MirViewStruct || definition.Kind = MirUnion))

        let captureSourcePlaces (target, captures) =
            match Map.tryFind target functions with
            | Some callee when callee.Parameters.Length >= List.length captures ->
                let capturePlaces =
                    List.zip (callee.Parameters |> List.take (List.length captures)) captures
                    |> List.map (fun (parameter, value) -> parameter.LocalId, place [] value)
                    |> Map.ofList

                let mutable unknown = false

                let selected =
                    callee.Blocks
                    |> List.collect (fun block ->
                        (block.Instructions |> List.collect instructionValues)
                        @ terminatorValues block.Terminator)
                    |> List.collect valuePlaces
                    |> List.choose (fun source ->
                        match Map.tryFind source.Root capturePlaces with
                        | Some(Some capture) ->
                            Some
                                { capture with
                                    Projections = capture.Projections @ source.Projections }
                        | Some None ->
                            unknown <- true
                            None
                        | None -> None)

                if unknown then
                    captures |> List.collect valuePlaces
                else
                    selected
            | _ -> captures |> List.collect valuePlaces

        let invokedCapturePlaces =
            invokedEnvironments
            |> Map.values
            |> Seq.collect id
            |> Seq.map (fun environment -> changedCapturePlaces environment, captureSourcePlaces environment)
            |> Seq.filter (fun (targets, _) -> not targets.IsEmpty)
            |> Seq.toList

        // A store that recovers a loan through a loaded local re-issues it for its
        // own carrier (collectLoans), killed where that store executes again. The
        // loaded local's loan is not forwarded into the same carrier: its kill sits
        // at the local's own issue, so the carrier would stay borrowed after it is
        // overwritten (a join store behind a failure edge) or be released while it
        // still holds an older iteration's view.
        let reissued =
            issues
            |> Seq.collect (fun (issue, carriers) ->
                carriers
                |> Seq.map (fun carrier -> issue.Point, issue.Place, issue.Kind, carrier))
            |> HashSet

        // Where a carrier local received each loan: the store that issued it for
        // that carrier, or the store that forwarded it there. A load forwards a
        // loan only when one of those stores reaches it, so a carrier that was
        // overwritten does not pass its old value's loans on.
        let storeAt =
            entries
            |> List.choose (fun (pointId, afterPoint, instruction, _) ->
                match afterPoint, instruction with
                | Some after, Some(MirSnapshotLocal(local, _))
                | Some after, Some(MirStoreLocal(local, _))
                | Some after, Some(MirStoreField(local, _, _)) -> Some(after, (pointId, local))
                | _ -> None)
            |> Map.ofList

        let forwardedAt = Dictionary<LoanId * LocalId, HashSet<PointId>>()

        let reachesLoad (issue: LoanIssue) root at =
            let entered =
                (match Map.tryFind issue.Point storeAt with
                 | Some(store, local) when local = root -> [ store ]
                 | _ -> [])
                @ (match forwardedAt.TryGetValue((issue.Loan, root)) with
                   | true, stores -> List.ofSeq stores
                   | _ -> [])

            match entered with
            | [] -> true
            | _ ->
                let definitions, unknown, incoming, _ =
                    storesReaching recovery (graphFor function') at root []

                unknown
                || incoming
                || definitions |> List.exists (fun (store, _, _) -> List.contains store entered)

        // A place whose type is not a view (a struct, array, collection, owner or claim)
        // holds storage a loan of it borrows; a view's loan reborrows its referent.
        let ownsStorage (place: Place) =
            Map.tryFind place.Root state.LocalTypes
            |> Option.bind (fun typeId -> typeAtPlace typeId place.Projections)
            |> Option.exists (fun typeId ->
                typeId <> builtins.StringView
                && (match Map.tryFind typeId typeDefinitions with
                    | Some definition ->
                        not (
                            definition.Kind = MirViewStruct
                            || MirFacts.isViewDescriptor definition.Kind
                            || (match definition.Kind with
                                | MirRawPointer _ -> true
                                | _ -> false)
                        )
                    | None -> origins.Boundary.FixedArrays.ContainsKey typeId))

        let retainedRoots =
            retentions |> List.map (fun retention -> retention.Target.Root) |> Set.ofList

        // A raw pointer's loan reaches only carriers that can hold a raw pointer.
        let carriesLoan (issue: LoanIssue) (carrier: Place) =
            not (state.RawPointerLoans.Contains issue.Loan)
            || (Map.tryFind carrier.Root state.LocalTypes
                |> Option.bind (fun typeId -> typeAtPlace typeId carrier.Projections)
                |> Option.exists (canCarryBorrow Set.empty))

        let mutable changed = true
        let carrierGuards = ResizeArray<Place * PointId>()

        // A stored value that holds closures carries the loans its captured places and
        // its copied closure-holding places carry (BA2), wherever it holds them. A
        // copy's capture loans themselves were issued again for it (collectLoans).
        // A retention's target keeps them too (CARRIED-LOAN-CONTAINERS-001).
        let closureSources =
            (entries
             |> List.choose (fun (_, _, instruction, _) ->
                 match instruction with
                 | Some(MirSnapshotLocal(target, value))
                 | Some(MirStoreLocal(target, value)) -> Some({ Root = target; Projections = [] }, value)
                 | _ -> None))
            @ (retentions |> List.map (fun retention -> retention.Target, retention.Value))
            |> List.choose (fun (target, value) ->
                match captureDependencies recovery origins value with
                | [] -> None
                | dependencies -> Some(target, dependencies))

        while changed do
            changed <- false

            for rebased, dependencies in closureSources do
                for dependency in dependencies do
                    for issue, carriers in issues do
                        let source, carried =
                            match dependency with
                            | CapturedPlace(source, _) -> source, true
                            | CopiedCallablePlace source -> source, not (carrierGuardIds.Contains issue.Loan)

                        if
                            carried
                            && carriesLoan issue rebased
                            && not (carriers.Contains rebased)
                            && carriers
                               |> Seq.exists (fun carrier -> carries carrier source || carries source carrier)
                        then
                            carriers.Add rebased
                            changed <- true

            for pointId, afterPoint, instruction, _ in entries do
                match instruction with
                | Some(MirSnapshotLocal(target, value))
                | Some(MirStoreLocal(target, value)) when
                    (tracksMutableCarrier target || not retainedRoots.IsEmpty)
                    && canCarryBorrow Set.empty value.Type
                    ->
                    for nested, prefix, selection, _ in directBorrowResultValues pointId value do
                        match place [] nested with
                        | Some source ->
                            let source =
                                { source with
                                    Projections = source.Projections @ selection }

                            for issue, carriers in issues do
                                for carrier in carriers |> Seq.toList do
                                    // A mutable target is otherwise re-issued its loans by
                                    // recovery at the store; loans a retention put on the
                                    // source, which recovery cannot see, are forwarded.
                                    if
                                        carrier.Root = source.Root
                                        && (tracksMutableCarrier target || retainedRoots.Contains carrier.Root)
                                    then
                                        let path = selectedCarrier prefix source.Projections carrier.Projections

                                        match path with
                                        | Some path ->
                                            let rebased = { Root = target; Projections = path }

                                            let reissuedHere =
                                                afterPoint
                                                |> Option.exists (fun point ->
                                                    reissued.Contains(point, issue.Place, issue.Kind, rebased))

                                            if
                                                not (carriers.Contains rebased)
                                                && not reissuedHere
                                                && reachesLoad issue source.Root pointId
                                            then
                                                carriers.Add rebased
                                                changed <- true

                                                match forwardedAt.TryGetValue((issue.Loan, target)) with
                                                | true, stores -> stores.Add pointId |> ignore
                                                | _ -> forwardedAt.Add((issue.Loan, target), HashSet [ pointId ])

                                                if needsCarrierGuard target then
                                                    afterPoint
                                                    |> Option.iter (fun point -> carrierGuards.Add(rebased, point))
                                        | None -> ()
                        | None -> ()
                | _ -> ()

            // A retention's target keeps what its source argument's places carry, as
            // a store's target does; it adds to the container, so nothing is replaced.
            for retention in retentions do
                for nested, _, selection, _ in directBorrowResultValues retention.Point retention.Value do
                    match place [] nested with
                    | Some source ->
                        let source =
                            { source with
                                Projections = source.Projections @ selection }

                        for issue, carriers in issues do
                            if
                                not (carriers.Contains retention.Target)
                                && carriesLoan issue retention.Target
                                && not (
                                    reissued.Contains(retention.IssuePoint, issue.Place, issue.Kind, retention.Target)
                                )
                                && carriers
                                   |> Seq.exists (fun carrier -> carries carrier source || carries source carrier)
                                && reachesLoad issue source.Root retention.Point
                            then
                                carriers.Add retention.Target
                                changed <- true
                    | None -> ()

            for targets, sources in invokedCapturePlaces do
                for _, carriers in issues do
                    if
                        carriers
                        |> Seq.exists (fun carrier ->
                            sources
                            |> List.exists (fun source -> carries carrier source || carries source carrier))
                    then
                        for target in targets do
                            if not (carriers.Contains target) then
                                carriers.Add target
                                changed <- true

        for carrier, issuePoint in carrierGuards |> Seq.distinct do
            let guard = LoanId.create state.NextLoan
            state.NextLoan <- state.NextLoan + 1
            carrierGuardIds.Add guard |> ignore

            issues.Add(
                { Loan = guard
                  Origin = OriginId.create (LoanId.value guard)
                  Place = carrier
                  Kind = SharedLoan
                  Point = issuePoint },
                ResizeArray [ carrier ]
            )


        let imported =
            issues
            |> Seq.filter (fun (issue, _) -> not (carrierGuardIds.Contains issue.Loan))
            |> Seq.toList

        let guards =
            issues
            |> Seq.filter (fun (issue, _) -> carrierGuardIds.Contains issue.Loan)
            |> Seq.toList

        let forwardedNextLoan, forwardingProblem =
            expandLoanSources ownsStorage issues imported guards state.NextLoan recoveryProblem.Problem

        state.NextLoan <- forwardedNextLoan
        RecoveryProblem.set recoveryProblem <| forwardingProblem

        for index = 0 to issues.Count - 1 do
            let issue, carriers = issues[index]

            if isArrayPlace issue.Place then
                match stablePlaceSources issue.Point issue.Place with
                | Some [ source ] -> issues[index] <- { issue with Place = source }, carriers
                | _ -> ()

        let carriesImportedLoan = carriesImportedLoan recoveryFacts issues

        let ordinaryTarget target =
            match Map.tryFind target functions with
            | Some callee -> not callee.UnsafeCallerObligation
            | None ->
                Map.tryFind target origins.Boundary.Calls.Imports
                |> Option.exists (fun callee ->
                    not callee.UnsafeCallerObligation
                    && callee.Ffi.IsNone
                    && callee.ConcurrencyPrimitive.IsNone
                    && callee.RuntimeLinkRole.IsNone)

        let ordinaryValue (value: MirValue) =
            match value.Kind with
            | MirCall(target, _) -> ordinaryTarget target
            | MirInterfaceCall _ -> true
            | _ -> false

        let ordinaryTerminator =
            function
            | Some(MirInvoke(target, _, _, _))
            | Some(MirInvokeNoPanic(target, _, _))
            | Some(MirInvokePanic(target, _, _, _))
            | Some(MirInvokeFailurePanic(target, _, _, _, _)) -> ordinaryTarget target
            | Some(MirInterfaceInvoke _)
            | Some(MirInterfaceInvokeNoPanic _)
            | Some(MirInterfaceInvokePanic _)
            | Some(MirInterfaceInvokeFailurePanic _) -> true
            | _ -> false

        let callDropsProvenance ordinary ((_, resultType, _, _, arguments: MirValue list) as call) =
            let borrowedArguments = arguments |> List.filter carriesImportedLoan

            not borrowedArguments.IsEmpty
            && (not (describesResult call)
                && (canCarryBorrow Set.empty resultType
                    // Ordinary safe bodies and nominal implementations independently
                    // reject incoming backing stored into Change state below. A
                    // borrowed field alone does not imply retention (Writer may only
                    // update a counter). Keep the conservative rule for unsafe,
                    // foreign and runtime boundaries, and keep result/overlap checks.
                    || (not ordinary
                        && arguments
                           |> List.exists (fun argument ->
                               canCarryBorrow Set.empty argument.Type
                               && (match argument.Kind with
                                   | MirPass(_, Change, _, _, _) -> borrowedArguments |> List.contains argument |> not
                                   | MirPass(_, Take, _, _, _) -> false
                                   | _ -> false)))))

        for _, _, _, roots in entries do
            let calls = roots |> List.collect values |> List.choose directCall

            if List.exists unsupportedBoundary calls then
                RecoveryProblem.set recoveryProblem
                <| Some "MIR061 boundary relation requires dedicated import"
            else
                match
                    roots
                    |> List.collect values
                    |> List.tryPick (fun value ->
                        directCall value |> Option.filter (callDropsProvenance (ordinaryValue value)))
                with
                | Some call ->
                    RecoveryProblem.set recoveryProblem
                    <| Some
                        $"MIR061 borrowed argument forwarding is not yet admitted in function #{FunctionId.value function'.FunctionId}: {call}"
                | None -> ()

        for block in function'.Blocks do
            match terminatorCall block.Terminator with
            | Some call when unsupportedBoundary call ->
                RecoveryProblem.set recoveryProblem
                <| Some "MIR061 boundary relation requires dedicated import"
            | Some call when callDropsProvenance (ordinaryTerminator block.Terminator) call ->
                RecoveryProblem.set recoveryProblem
                <| Some
                    $"MIR061 borrowed argument forwarding is not yet admitted in function #{FunctionId.value function'.FunctionId}: {call}"
            | _ -> ()

        // Retention (CARRIED-LOAN-CONTAINERS-001): the (Change parameter, source
        // parameter) pairs the function's relations state or its body's published
        // contract infers (RelationDescriptor.retentions). A store into a Change
        // parameter's storage is admitted only from these sources.
        let retainedFrom =
            RelationDescriptor.retentions (functionSignature function') function'.Relations
            |> List.choose (fun (target, source) ->
                Option.map2
                    (fun (targetParameter: MirParameter) (sourceParameter: MirParameter) ->
                        targetParameter.LocalId, sourceParameter.LocalId)
                    (BoundarySignature.item function'.HasReceiver target function'.Parameters)
                    (BoundarySignature.item function'.HasReceiver source function'.Parameters))
            |> Set.ofList

        // A parameter whose value a retention may keep at this place: a Take input's
        // supplied value, or a Look input's value or a view of the referent it carries.
        // A Look write token lends its referent for the call only (OD2b), so nothing
        // derived from it is retained.
        let retainedSource target (source: Place) =
            retainedFrom.Contains(target, source.Root)
            && (function'.Parameters
                |> List.exists (fun parameter ->
                    parameter.LocalId = source.Root
                    && (parameter.Mode = Take
                        || (parameter.Mode = Look
                            && not (MirParameterPassing.writeToken typeDefinitions parameter.Type)))))

        // Whether a place names a parameter's carried value rather than its storage: its
        // type is a view (or StringView), so a loan of it borrows the referent.
        let viewPlace (source: Place) =
            function'.Parameters
            |> List.exists (fun parameter ->
                parameter.LocalId = source.Root
                && (typeAtPlace parameter.Type source.Projections
                    |> Option.exists (fun typeId -> typeId = builtins.StringView || boundaryViewTypes.Contains typeId)))

        // A parameter whose storage a store writes: a Change parameter, or a Look write
        // token (whose referent storage outlives the call but retains nothing, OD2b).
        let writableParameter local =
            function'.Parameters
            |> List.exists (fun parameter ->
                parameter.LocalId = local
                && (parameter.Mode = Change
                    || (parameter.Mode = Look
                        && MirParameterPassing.writeToken typeDefinitions parameter.Type)))

        // The parameter a store into a local writes: the local itself, or the parameter
        // an exclusive view local was taken from (an element or field reached through a
        // checked index or a mutable view, `cells[0] = s`, `hs[1].Last = s`).
        let writtenParameter local =
            let written = viewedPlace origins Set.empty { Root = local; Projections = [] }

            if writableParameter written.Root then
                Some written.Root
            else
                None

        // Whether a loan of a parameter place borrows the referent the parameter's value
        // carries (a view, a view struct, StringView) rather than storage the parameter
        // owns (an array, a collection): only a referent may be retained.
        let referentPlace (source: Place) =
            function'.Parameters
            |> List.exists (fun parameter ->
                parameter.LocalId = source.Root
                && (typeAtPlace parameter.Type source.Projections
                    |> Option.exists (fun typeId ->
                        typeId = builtins.StringView
                        || (Map.tryFind typeId typeDefinitions
                            |> Option.exists (fun definition ->
                                definition.Kind = MirViewStruct || MirFacts.isViewDescriptor definition.Kind)))))

        // A value stored into a writable parameter's storage (a field, element or whole
        // store, or a call's retention into it) keeps its dependencies past the call.
        // Each must be a retained source's value (above); an incoming borrow from any
        // other parameter, a view of local storage, a closure's capture or a loan of a
        // local escapes (SEM351). A local that received retentions stands for the
        // values retained into it (checked in turn).
        let rec unretained visited target pointId (value: MirValue) =
            let storedValues = borrowResultValues (Some pointId) value

            let storedPlaces incoming =
                storedValues
                |> List.choose (fun (nested, _, selection, origin) ->
                    (if incoming = (origin = EntryOrigin) then
                         place [] nested
                     else
                         None)
                    |> Option.map (fun source ->
                        { source with
                            Projections = source.Projections @ selection }))

            let capturedTogether (source: Place) =
                Map.tryFind function'.FunctionId closureCaptures
                |> Option.exists (fun captures -> captures.Contains target && captures.Contains source.Root)

            let storesIncomingBorrow =
                storedPlaces true @ storedPlaces false
                |> List.exists (fun source ->
                    source.Root <> target
                    && not (capturedTogether source)
                    && viewPlace source
                    && not (retainedSource target source))

            let storesDirectBorrow =
                storedValues
                |> List.exists (fun (nested, prefix, selection, _) ->
                    match compilerKnownLoan typeDefinitions nested with
                    | Some(operand, _, path) ->
                        (appendProjections typeDefinitions nested.Type path []
                         |> Option.bind (selectedCarrier prefix selection)
                         |> Option.isSome)
                        && not (
                            place [] operand
                            |> Option.exists (fun source -> referentPlace source && retainedSource target source)
                        )
                    | None ->
                        match nested.Kind with
                        | MirBinary(_, (MirMutableSpanSplitAt | MirMutableSpanGetDisjointMut), _) -> true
                        | _ -> false)

            let storesCarriedLoan =
                issues
                |> Seq.exists (fun (issue, carriers) ->
                    carriers
                    |> Seq.exists (fun carrier ->
                        storedPlaces false
                        |> List.exists (fun source ->
                            source.Root = carrier.Root
                            && selectCarrierPath source.Projections carrier.Projections |> Option.isSome))
                    && (carrierGuardIds.Contains issue.Loan
                        || not (referentPlace issue.Place && retainedSource target issue.Place)))

            // A closure stored there keeps its captured places borrowed: a Look or Change
            // capture refers to storage the store outlives. A copied closure-holding
            // place carries its closures' capture loans, unless it is a retained
            // source's value (a Take callable parameter).
            let storesCapture =
                captureDependencies recovery origins value
                |> List.exists (function
                    | CapturedPlace(_, Take) -> false
                    | CapturedPlace(source, _) -> not (capturedTogether source)
                    | CopiedCallablePlace source ->
                        not (retainedSource target source)
                        && issues
                           |> Seq.exists (fun (issue, carriers) ->
                               carrierGuardIds.Contains issue.Loan
                               && carriers
                                  |> Seq.exists (fun carrier -> carries carrier source || carries source carrier)))

            let storesRetainedValue () =
                storedPlaces false
                |> List.map _.Root
                |> List.distinct
                |> List.filter (fun local -> not (writableParameter local) && not (Set.contains local visited))
                |> List.exists (fun local ->
                    retentions
                    |> List.filter (fun retention -> retention.Target.Root = local)
                    |> List.distinctBy (fun retention -> retention.Point, retention.Value)
                    |> List.exists (fun retention ->
                        unretained (Set.add local visited) target retention.Point retention.Value))

            // Only a writable parameter's storage outlives the call; a local's field
            // store keeps its older rule (a direct view or a carried loan escapes).
            let writable = writableParameter target

            (writable && storesIncomingBorrow)
            || storesDirectBorrow
            || storesCarriedLoan
            || (writable && storesCapture)
            || (writable && storesRetainedValue ())

        let rejectUnretainedStore target pointId (value: MirValue) destination =
            if unretained Set.empty target pointId value then
                RecoveryProblem.setRule
                    recoveryProblem
                    { Rule = BorrowedResultEscape
                      FunctionId = function'.FunctionId
                      Location =
                        recovery.PointIds
                        |> Seq.tryFind (fun pair -> pair.Value = pointId)
                        |> Option.map _.Key
                      SourceLocal = None }
                    $"MIR061 borrowed result cannot escape into {destination}"

        for pointId, _, instruction, roots in entries do
            let rec materializedBorrowedCalls (value: MirValue) =
                match resolvedCall value with
                | Some call when borrowsResult call -> [ value ]
                | Some(_, _, _, _, arguments) -> arguments |> List.collect materializedBorrowedCalls
                | _ ->
                    match value.Kind with
                    | MirPass(_, _, _, _, nested)
                    | MirTransfer(_, _, nested)
                    | MirOpaquePack(_, nested)
                    | MirErasedPack(_, _, nested)
                    | MirField(nested, _)
                    | MirCasePayload(nested, _, _, _) -> materializedBorrowedCalls nested
                    | MirProduct(_, fields) -> fields |> List.collect (snd >> materializedBorrowedCalls)
                    | MirFixedArrayValue values -> values |> List.collect materializedBorrowedCalls
                    | MirFixedArrayRepeat(value, _) -> materializedBorrowedCalls value
                    | MirSumCase(_, _, arguments) -> arguments |> List.collect materializedBorrowedCalls
                    | MirBinary(left, _, right) -> materializedBorrowedCalls left @ materializedBorrowedCalls right
                    | _ -> []

            let borrowedCalls = roots |> List.collect materializedBorrowedCalls

            let rec scalarProjectionOf borrowed (value: MirValue) =
                if value = borrowed then
                    not (canCarryBorrow Set.empty value.Type)
                else
                    match value.Kind with
                    | MirField(nested, _)
                    | MirCasePayload(nested, _, _, _) ->
                        not (canCarryBorrow Set.empty value.Type)
                        && (nested = borrowed || scalarProjectionOf borrowed nested)
                    | _ -> false

            // A call's transfer argument is carried by its result (BA1), as a field
            // of a product is.
            let rec directlyCarries (borrowed: MirValue) (value: MirValue) =
                value = borrowed
                || (match value.Kind with
                    | MirPass(_, Look, _, _, nested)
                    | MirTransfer(_, _, nested)
                    | MirOpaquePack(_, nested)
                    | MirErasedPack(_, _, nested) -> directlyCarries borrowed nested
                    | MirProduct(_, fields) -> fields |> List.exists (snd >> directlyCarries borrowed)
                    | MirSumCase(_, _, values)
                    | MirFixedArrayValue values -> values |> List.exists (directlyCarries borrowed)
                    | MirFixedArrayRepeat(value, _) -> directlyCarries borrowed value
                    | _ ->
                        resolvedCall value
                        |> Option.exists (
                            resultTransfers
                            >> List.exists (fun (_, _, argument) ->
                                match argument.Kind with
                                | MirPass(_, Take, _, _, nested) -> directlyCarries borrowed nested
                                | _ -> directlyCarries borrowed argument)
                        ))

            let returnedDirectly borrowed =
                blocks
                |> Map.values
                |> Seq.exists (fun block ->
                    point block.Id block.Instructions.Length = pointId
                    && (match block.Terminator with
                        | Some(MirReturn value) -> directlyCarries borrowed value
                        | _ -> false))

            let argumentsConsumeByLook (borrowed: MirValue) (arguments: MirValue list) =
                let borrowedPlaces = valuePlaces borrowed

                let conflicts =
                    arguments
                    |> List.exists (fun argument ->
                        match argument.Kind with
                        | MirPass(_, (Change | Take), _, _, nested) ->
                            valuePlaces nested
                            |> List.exists (fun changed ->
                                borrowedPlaces |> List.exists (Relations.placeOverlaps changed))
                        | _ -> false)

                not conflicts
                && (arguments
                    |> List.exists (fun argument ->
                        match argument.Kind with
                        | MirPass(_, Look, _, _, nested) -> directlyCarries borrowed nested
                        | _ -> false))

            let consumedByLook (borrowed: MirValue) (value: MirValue) =
                values value
                |> List.exists (fun candidate ->
                    resolvedCall candidate
                    |> Option.exists (fun (_, _, _, _, arguments) -> argumentsConsumeByLook borrowed arguments))

            let consumedByTerminatorLook borrowed =
                blocks
                |> Map.values
                |> Seq.exists (fun block ->
                    point block.Id block.Instructions.Length = pointId
                    && (terminatorCall block.Terminator
                        |> Option.exists (fun (_, _, _, _, arguments) -> argumentsConsumeByLook borrowed arguments)))

            let scalarBorrowedSource borrowed =
                resolvedCall borrowed
                |> Option.exists (fun (_, _, _, _, arguments) ->
                    arguments
                    |> List.exists (fun argument ->
                        not (canCarryBorrow Set.empty argument.Type)
                        && (valuePlaces argument
                            |> List.exists (fun source ->
                                issues
                                |> Seq.exists (fun (_, carriers) ->
                                    carriers
                                    |> Seq.exists (fun carrier ->
                                        carrier.Root = source.Root
                                        && startsWith carrier.Projections source.Projections))))))

            let initializationResult borrowed =
                blocks
                |> Map.values
                |> Seq.exists (fun block ->
                    point block.Id block.Instructions.Length = pointId
                    && (initializationDescriptor typeDefinitions block.Terminator
                        |> Option.exists (fun (_, _, _, descriptor) ->
                            descriptor = borrowed
                            && (resolvedCall borrowed
                                |> Option.exists (fun (_, _, relations, _, _) ->
                                    RelationDescriptor.relations relations
                                    |> List.exists (function
                                        | ExclusiveBorrow _ -> true
                                        | _ -> false)
                                    |> not)))))

            let exactMaterialization =
                match instruction, borrowedCalls with
                | None, [ borrowed ] when initializationResult borrowed -> true
                | Some(MirSnapshotLocal(_, value)), [ borrowed ]
                | Some(MirStoreLocal(_, value)), [ borrowed ] ->
                    consumedByLook borrowed value
                    || directlyCarries borrowed value
                    || scalarProjectionOf borrowed value
                | None, [ borrowed ] when returnedDirectly borrowed && not (scalarBorrowedSource borrowed) -> true
                | None, _ when borrowedCalls |> List.forall consumedByTerminatorLook -> true
                | _, [ borrowed ] when roots |> List.forall (scalarProjectionOf borrowed) -> true
                | _ when
                    borrowedCalls
                    |> List.forall (fun borrowed -> roots |> List.exists (consumedByLook borrowed))
                    ->
                    true
                | _ -> false

            if not borrowedCalls.IsEmpty && not exactMaterialization then
                RecoveryProblem.setRule
                    recoveryProblem
                    { Rule = BorrowedResultEscape
                      FunctionId = function'.FunctionId
                      Location =
                        recovery.PointIds
                        |> Seq.tryFind (fun pair -> pair.Value = pointId)
                        |> Option.map _.Key
                      SourceLocal = None }
                    $"MIR061 borrowed result requires direct immutable storage in function #{FunctionId.value function'.FunctionId} at point {PointId.value pointId}"

            // Stores into a writable parameter's storage: field and element stores
            // (through a view of the parameter included), whole stores, and retentions.
            let escapingStore =
                match instruction with
                | Some(MirStoreField(local, _, value)) ->
                    match writtenParameter local with
                    | Some parameter -> [ parameter, pointId, value, "field storage" ]
                    | None -> [ local, pointId, value, "field storage" ]
                | Some(MirStoreLocal(local, value)) when writableParameter local ->
                    [ local, pointId, value, "whole Change storage" ]
                | _ -> []

            let retainedStores =
                retentions
                |> List.filter (fun retention -> retention.Point = pointId)
                |> List.choose (fun retention ->
                    writtenParameter retention.Target.Root
                    |> Option.map (fun parameter -> parameter, retention.Point, retention.Value, "Change storage"))
                |> List.distinctBy (fun (target, _, value, _) -> target, value)

            for target, point, value, destination in escapingStore @ retainedStores do
                if
                    canCarryBorrow Set.empty value.Type
                    || recovery.CallableTypes.Contains value.Type
                then
                    rejectUnretainedStore target point value destination

    let private collectSharedClaims
        (origins: BorrowOriginFacts)
        (function': MirFunction)
        (pointIds: Dictionary<BlockId * int, PointId>)
        (sharedStrongClaims: ResizeArray<SharedStrongClaim>)
        entries
        =
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let blocks = origins.Blocks
        let point block index = pointIds[(block, index)]
        let place = place typeDefinitions
        let values = values
        let backingClaimByLocal = Dictionary<LocalId, SharedClaimId * BackingId * PointId>()
        let mutable nextSharedClaim = 0
        let mutable nextSharedBacking = 0

        let addSharedClaim local backing createdAt =
            let claim = SharedClaimId.create nextSharedClaim
            nextSharedClaim <- nextSharedClaim + 1
            backingClaimByLocal[local] <- claim, backing, createdAt

        let newSharedBacking () =
            let backing = BackingId.create nextSharedBacking
            nextSharedBacking <- nextSharedBacking + 1
            backing

        let isStableBackingType typeId =
            Map.tryFind typeId typeDefinitions
            |> Option.exists (fun definition ->
                match definition.Kind with
                | MirShared _
                | MirBox _
                | MirList _
                | MirOwnedArray _ -> true
                | _ -> false)

        let entryPoint = point function'.Blocks.Head.Id 0

        for parameter in function'.Parameters do
            if isStableBackingType parameter.Type then
                addSharedClaim parameter.LocalId (newSharedBacking ()) entryPoint

        let retainedSource (value: MirValue) =
            match value.Kind with
            | MirUnary(MirSharedRetain, operand) -> place [] operand
            | MirInvokeSuccess predecessor ->
                Map.tryFind predecessor blocks
                |> Option.bind (fun block ->
                    match block.Terminator with
                    | Some(MirCheckedRefCount(MirSharedRetain, operand, _, _, _)) -> place [] operand
                    | _ -> None)
            | _ -> None

        for _, afterPoint, instruction, _ in entries do
            match instruction, afterPoint with
            | Some(MirSnapshotLocal(local, value)), Some createdAt
            | Some(MirStoreLocal(local, value)), Some createdAt when isStableBackingType value.Type ->
                match retainedSource value with
                | Some source when backingClaimByLocal.ContainsKey source.Root ->
                    let _, backing, _ = backingClaimByLocal[source.Root]
                    addSharedClaim local backing createdAt
                | _ -> addSharedClaim local (newSharedBacking ()) createdAt
            | _ -> ()

        let sharedReleasePoints = Dictionary<LocalId, PointId>()

        for pointId, _, _, roots in entries do
            for value in roots |> List.collect values do
                match value.Kind with
                | MirUnary(MirSharedRelease, operand) ->
                    place [] operand
                    |> Option.iter (fun released -> sharedReleasePoints[released.Root] <- pointId)
                | _ -> ()

        for KeyValue(local, (claim, backing, createdAt)) in backingClaimByLocal do
            sharedStrongClaims.Add
                { Claim = claim
                  Backing = backing
                  Place = { Root = local; Projections = [] }
                  CreatedAt = createdAt
                  DischargedAt =
                    match sharedReleasePoints.TryGetValue local with
                    | true, point -> Some point
                    | _ -> None }

        backingClaimByLocal

    let internal boundaryLoanProgram
        (builtins: BuiltinTypes)
        (constructors: Map<TypeId, MirTypeConstructor>)
        (typeApplications: Map<TypeId, MirTypeApplication>)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (crossingState: MirCrossingFacts)
        (functions: Map<FunctionId, MirFunction>)
        (closureCaptures: Map<FunctionId, Set<LocalId>>)
        (importedFunctions: Map<FunctionId, MirImportedFunction>)
        (interfaceMethods: Map<FunctionId, InterfaceId * MirInterface * MirInterfaceMethod>)
        (conformances: MirConformance list)
        : BoundaryLoanProgram =
        { Builtins = builtins
          Constructors = constructors
          TypeApplications = typeApplications
          TypeDefinitions = typeDefinitions
          FixedArrays = fixedArrays
          Crossing = crossingState
          Functions = functions
          ClosureCaptures = closureCaptures
          ImportedFunctions = importedFunctions
          InterfaceMethods = interfaceMethods
          Conformances = conformances
          CallableRelations = MirFacts.callableCallRelationsFor builtins typeDefinitions fixedArrays
          ViewTypes = borrowReachableTypes false ignore builtins typeDefinitions fixedArrays
          BorrowTypes = borrowReachableTypes true ignore builtins typeDefinitions fixedArrays
          CallableTypes = callableReachableTypes ignore typeDefinitions fixedArrays
          CanHoldCallable =
            let holders =
                System.Collections.Concurrent.ConcurrentDictionary<TypeId, Set<TypeId>>()

            fun holder callableType ->
                holders.GetOrAdd(callableType, typesHoldingCallable ignore typeDefinitions fixedArrays).Contains holder
          StableOwnerTypes =
            SemanticTypeGraph.typesReaching
                typeDefinitions.Keys
                (fun typeId ->
                    match Map.tryFind typeId typeDefinitions with
                    | Some { Kind = MirOpaque payload }
                    | Some { Kind = MirShared payload }
                    | Some { Kind = MirBox payload } -> [ payload ]
                    | Some definition -> definition.Fields |> List.map _.Type
                    | None -> [])
                (typeDefinitions
                 |> Seq.choose (fun entry ->
                     match entry.Value.Kind with
                     | MirOwnedArray _ -> Some entry.Key
                     | _ -> None)) }

    let internal verifyBoundaryLoans
        (program: BoundaryLoanProgram)
        (canonicalDisjointFunctionId: FunctionId option)
        (mutableLocals: Set<LocalId>)
        (function': MirFunction)
        =
        let builtins = program.Builtins
        let constructors = program.Constructors
        let typeApplications = program.TypeApplications
        let typeDefinitions = program.TypeDefinitions
        let fixedArrays = program.FixedArrays
        let crossingState = program.Crossing
        let functions = program.Functions
        let closureCaptures = program.ClosureCaptures
        let importedFunctions = program.ImportedFunctions
        let interfaceMethods = program.InterfaceMethods
        let conformances = program.Conformances

        let blocks, localTypes, storeCounts, immutableInitializers =
            indexFunction mutableLocals function'

        let functionPoints = Dictionary<FunctionId, Dictionary<BlockId * int, PointId>>()

        let pointsFor = pointsFor functionPoints

        let pointIds = pointsFor function'

        let callableRelations = program.CallableRelations

        let callFacts =
            { Functions = functions
              Imports = importedFunctions
              InterfaceMethods = interfaceMethods
              Definitions = typeDefinitions
              CallableRelations = callableRelations }

        let point block index = pointIds[(block, index)]

        let edges =
            [ for block in function'.Blocks do
                  for index = 0 to block.Instructions.Length - 1 do
                      yield point block.Id index, point block.Id (index + 1)

                  for target in successors block.Terminator do
                      match pointIds.TryGetValue((target, 0)) with
                      | true, targetPoint -> yield point block.Id block.Instructions.Length, targetPoint
                      | _ -> () ]


        let affine = affineScope callFacts function' pointIds

        let affineFacts = collectAffineFacts blocks affine pointIds function'

        let boundaryFacts: BorrowBoundaryFacts =
            { Calls = callFacts
              Constructors = constructors
              TypeApplications = typeApplications
              FixedArrays = fixedArrays
              Conformances = conformances }

        let snapshots = snapshotSources ignore function'

        let originFacts: BorrowOriginFacts =
            { Boundary = boundaryFacts
              Blocks = blocks
              Initializers = immutableInitializers
              Affine = affine
              Snapshots = snapshots }

        let resolvedCall = resolvedCall originFacts

        let entries =
            [ for block in function'.Blocks do
                  for index, instruction in block.Instructions |> List.indexed do
                      yield
                          point block.Id index,
                          Some(point block.Id (index + 1)),
                          Some instruction,
                          instructionValues instruction

                  yield point block.Id block.Instructions.Length, None, None, terminatorValues block.Terminator ]

        let issues = ResizeArray<LoanIssue * ResizeArray<Place>>()
        let structuredReservations = ResizeArray<ChangeReservation>()
        let structuredSharedLoans = HashSet<LoanId>()
        let disjointLoans = ResizeArray<LoanId * LoanId>()
        let sharedStrongClaims = ResizeArray<SharedStrongClaim>()
        let sharedLoanBackings = ResizeArray<LoanId * BackingId>()
        let carrierGuardIds = HashSet<LoanId>()
        let unprovenIndexSources = ResizeArray<Place>()
        let loanKills = ResizeArray<LoanId * PointId>()
        let recoveryProblem: BorrowRecoveryProblem = { Problem = None; Rule = None }

        for predecessor in function'.Blocks do
            match initializationDescriptor typeDefinitions predecessor.Terminator with
            | Some(arrayType, _, _, _) ->
                let result =
                    { Kind = MirInvokeSuccess predecessor.Id
                      Type = arrayType }

                if resolvedCall result |> Option.exists borrowsResult then
                    let success =
                        match predecessor.Terminator with
                        | Some(MirBoxCreate(_, _, _, success, _, _))
                        | Some(MirSystemBoxAllocate(_, _, _, success, _, _)) -> success
                        | _ -> invalidOp "initializer descriptor has no success edge"

                    let occurrences =
                        entries
                        |> List.collect (fun (at, _, instruction, roots) ->
                            roots
                            |> List.collect values
                            |> List.filter ((=) result)
                            |> List.map (fun _ -> at, instruction))

                    let materialized =
                        match occurrences, Map.tryFind success blocks with
                        | [ at, Some(MirStoreLocal(local, value)) ], Some block when
                            value = result && not (mutableLocals.Contains local)
                            ->
                            block.Instructions
                            |> List.indexed
                            |> List.exists (fun (index, instruction) ->
                                point block.Id index = at
                                && instruction = MirStoreLocal(local, result)
                                && (block.Instructions
                                    |> List.take index
                                    |> List.forall (function
                                        | MirDeclareLocal _ -> true
                                        | _ -> false)))
                        | _ -> false

                    if not materialized then
                        RecoveryProblem.set recoveryProblem
                        <| Some "MIR061 initializer result requires immediate immutable storage"
            | None -> ()

        let backingClaimByLocal =
            collectSharedClaims originFacts function' pointIds sharedStrongClaims entries

        let boundaryViewTypes = program.ViewTypes
        let boundaryBorrowTypes = program.BorrowTypes

        let recoveryGraphs = Dictionary<FunctionId, BorrowStoreGraph>()

        let graphFor = graphFor boundaryFacts functionPoints recoveryGraphs

        let invokedEnvironments = (graphFor function').Environments

        let reachingStores =
            Dictionary<
                FunctionId * PointId * LocalId * PlaceProjection list,
                (PointId * MirValue * PlaceProjection list) list * bool * bool * PointId list
             >()

        let recoveryFacts: BorrowRecoveryFacts =
            { Builtins = builtins
              CanonicalDisjointFunctionId = canonicalDisjointFunctionId
              Boundary = boundaryFacts
              Function = function'
              FunctionPoints = functionPoints
              Graphs = recoveryGraphs
              ReachingStores = reachingStores
              BorrowTypes = boundaryBorrowTypes
              CallableTypes = program.CallableTypes
              CanHoldCallable = program.CanHoldCallable
              Blocks = blocks
              StoreCounts = storeCounts
              MutableLocals = mutableLocals
              PointIds = pointIds
              Problem = recoveryProblem }

        let stableOwnerTypes = program.StableOwnerTypes

        let ownerPathState: BorrowOwnerPathState = { Work = 0; Cutoff = false }
        let repeatedAllocations = Dictionary<PointId, bool>()

        let collectedLoans: BorrowCollectedLoans =
            { Issues = issues
              DisjointLoans = disjointLoans
              SameAuthorityLoans = ResizeArray()
              SharedLoanBackings = sharedLoanBackings
              CarrierGuardIds = carrierGuardIds
              RawPointerLoans = HashSet<LoanId>()
              SourceGuards = HashSet<LoanId>()
              UnprovenIndexSources = unprovenIndexSources
              LoanKills = loanKills
              LocalTypes = localTypes
              StructuredReservations = structuredReservations
              StructuredSharedLoans = structuredSharedLoans
              SharedStrongClaims = sharedStrongClaims
              NextLoan = 0 }

        let retentions = callRetentions originFacts recoveryFacts entries

        collectLoans originFacts recoveryFacts collectedLoans entries retentions backingClaimByLocal

        forwardLoans
            originFacts
            recoveryFacts
            collectedLoans
            closureCaptures
            boundaryViewTypes
            repeatedAllocations
            entries
            retentions
            invokedEnvironments

        verifyBoundaryExports originFacts recoveryFacts collectedLoans entries

        let accessFacts: BorrowAccessFacts =
            { AffineFacts = affineFacts
              Edges = edges
              Crossing = crossingState
              StableOwnerTypes = stableOwnerTypes
              OwnerPaths = ownerPathState
              RepeatedAllocations = repeatedAllocations }

        solveAccesses originFacts recoveryFacts collectedLoans accessFacts entries

    let boundaryConflicts
        checkWork
        select
        builtins
        (body: UncheckedMir)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (functions: MirFunction list)
        =
        let functionsById =
            functions
            |> List.map (fun function' -> function'.FunctionId, function')
            |> Map.ofList

        let interfaceMethods =
            body.Interfaces
            |> List.collect (fun interface' ->
                interface'.Methods
                |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, interface', method')))
            |> Map.ofList

        let fixedArrays =
            body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let crossingState = createCrossingFacts builtins typeDefinitions fixedArrays
        let closureCaptures = closureCaptureParameters checkWork body functions

        let program =
            lazy
                (boundaryLoanProgram
                    builtins
                    (body.TypeConstructors
                     |> List.map (fun constructor -> constructor.TypeId, constructor)
                     |> Map.ofList)
                    (body.TypeApplications
                     |> List.map (fun application -> application.TypeId, application)
                     |> Map.ofList)
                    typeDefinitions
                    fixedArrays
                    crossingState
                    functionsById
                    closureCaptures
                    (body.ImportedFunctions
                     |> List.map (fun imported -> imported.FunctionId, imported)
                     |> Map.ofList)
                    interfaceMethods
                    body.Conformances)

        functions
        |> List.collect (fun function' ->
            let mutableLocals =
                (function'.Parameters
                 |> List.choose (fun parameter ->
                     if parameter.Mode = Change then
                         Some parameter.LocalId
                     else
                         None))
                @ (function'.Blocks
                   |> List.collect (fun block ->
                       block.Instructions
                       |> List.choose (function
                           | MirDeclareLocal(local, true, _) -> Some local
                           | _ -> None)))
                |> Set.ofList

            verifyBoundaryLoans program.Value body.CanonicalDisjointFunctionId mutableLocals function'
            |> snd
            |> select)


    let borrowRelationExplanations (body: UncheckedMir) =
        let associated =
            body.Conformances
            |> List.collect _.AssociatedRelations
            |> List.choose (fun (name, value) ->
                match value with
                | ExactRelation descriptor ->
                    let normalized =
                        if descriptor = RelationDescriptor.independent then
                            ".Independent"
                        elif descriptor = RelationDescriptor.stableShared then
                            ".StableShared"
                        elif descriptor = RelationDescriptor.sharedLend then
                            ".SharedLend"
                        elif descriptor = RelationDescriptor.exclusiveLend then
                            ".ExclusiveLend"
                        else
                            ".Forwarded (normalized exact)"

                    let expansion =
                        match RelationDescriptor.relations descriptor with
                        | [] -> "Independent"
                        | relations -> relations |> List.map string |> String.concat "; "

                    Some $"{name} = {normalized}; expansion = {expansion}"
                | ForwardedRelation -> None)

        let place value =
            let root =
                match value.Root with
                | ReceiverRoot -> "self"
                | EnvironmentRoot -> "environment"
                | ParameterRoot index -> $"parameter[{index}]"
                | ResultRoot -> "result"

            root + (value.Path |> List.map (fun name -> "." + name) |> String.concat "")

        let presentation descriptor =
            RelationDescriptor.presentation place descriptor

        let explain sourceRequirement label descriptor =
            presentation descriptor
            |> Option.map (fun normal ->
                let facts =
                    RelationDescriptor.relations descriptor
                    |> List.map (fun relation -> $"  {relation}")
                    |> String.concat "\n"

                $"{label}\ninferred presentation:\n  {normal}\nnormalized truth:\n{facts}\nsource requirement:\n  {sourceRequirement}")

        let boundaries =
            (body.Functions
             |> List.choose (fun function' ->
                 explain "none # body-bearing" $"function {function'.FunctionId}" function'.Relations))
            @ (body.Interfaces
               |> List.collect _.Methods
               |> List.choose (fun method' ->
                   explain
                       "finite presentation or exact atoms # bodyless"
                       $"interface method {method'.FunctionId}"
                       method'.Relations))

        (associated @ boundaries) |> List.distinct

    let sourceOrigins (body: UncheckedMir) functionId =
        let sourceFunction, localMap =
            body.FunctionApplications
            |> List.tryFind (fun application -> application.FunctionId = functionId)
            |> Option.map (fun application -> application.TemplateFunctionId, application.LocalIds |> Map.ofList)
            |> Option.defaultValue (functionId, Map.empty)

        let sourceLocal local =
            localMap
            |> Map.tryFindKey (fun _ materialized -> materialized = local)
            |> Option.defaultValue local

        let sourcePoint includeCurrent (blockId, index) =
            body.SourcePoints
            |> List.filter (fun point ->
                point.FunctionId = sourceFunction
                && point.BlockId = blockId
                && (if includeCurrent then
                        point.Index <= index
                    else
                        point.Index < index))
            |> List.sortByDescending _.Index
            |> List.tryHead
            |> Option.map _.Origin

        let localOrigin local =
            body.LocalOrigins
            |> List.tryFind (fun entry -> entry.FunctionId = sourceFunction && entry.LocalId = sourceLocal local)
            |> Option.map _.Origin

        sourceFunction, localOrigin, sourcePoint

    let borrowConflictOrigins (body: UncheckedMir) (conflict: BorrowConflict) =
        let sourceFunction, localOrigin, sourcePoint =
            sourceOrigins body conflict.FunctionId

        let sourceOrigin =
            conflict.SourceParameterIndex
            |> Option.bind (fun index ->
                body.LocalOrigins
                |> List.filter (fun entry -> entry.FunctionId = sourceFunction)
                |> List.tryItem index
                |> Option.map _.Origin)
            |> Option.orElseWith (fun () -> localOrigin conflict.Source.Root)

        { FunctionOrigin =
            body.FunctionOrigins
            |> List.tryFind (fun entry -> entry.FunctionId = sourceFunction)
            |> Option.map _.Origin
          SourceOrigin = sourceOrigin
          BackingOrigins = conflict.Backings |> List.map (fun (backing, _) -> localOrigin backing.Root)
          ItemOrigin =
            localOrigin conflict.Item.Root
            |> Option.orElseWith (fun () -> sourcePoint false conflict.IssuedLocation)
          IssuedOrigin = sourcePoint false conflict.IssuedLocation
          WitnessUseOrigin = conflict.WitnessUseLocation |> Option.bind (sourcePoint true)
          ConflictOrigin = sourcePoint true conflict.ConflictLocation }

    let sourcedBorrowConflict (body: UncheckedMir) (conflict: BorrowConflict) : SourcedBorrowConflict =
        { Borrow = conflict
          BorrowOrigins = borrowConflictOrigins body conflict }

    let sourcedSuspensionConflict (body: UncheckedMir) (conflict: SuspensionConflict) : SourcedSuspensionConflict =
        let sourceFunction, localOrigin, sourcePoint =
            sourceOrigins body conflict.FunctionId

        { Suspension = conflict
          ValueOrigin = localOrigin conflict.Place.Root
          SuspensionOrigin = sourcePoint true conflict.Location
          EnclosingFunctionOrigin =
            body.FunctionOrigins
            |> List.tryFind (fun entry -> entry.FunctionId = sourceFunction)
            |> Option.map _.Origin }

    let sourcedRuleViolation (body: UncheckedMir) (violation: MirRuleViolation) : SourcedRuleViolation =
        let sourceFunction, localOrigin, sourcePoint =
            sourceOrigins body violation.FunctionId

        { Violation = violation
          PointOrigin = violation.Location |> Option.bind (sourcePoint true)
          SourceOrigin = violation.SourceLocal |> Option.bind localOrigin
          EnclosingFunctionOrigin =
            body.FunctionOrigins
            |> List.tryFind (fun entry -> entry.FunctionId = sourceFunction)
            |> Option.map _.Origin }

    // Producers classify by the rule they check (compiler/diagnostics.md): a problem that
    // comes with a borrow or suspension witness or a user-caused rule is the source
    // program's; any other problem is a compiler invariant.
    let rejection problem (witnesses: BoundaryWitnesses) =
        if
            witnesses.Borrows.IsEmpty
            && witnesses.Suspensions.IsEmpty
            && witnesses.Rules.IsEmpty
        then
            InvariantViolation problem
        else
            SourceViolation
                { VerifierProblem = problem
                  Borrows = witnesses.Borrows
                  Suspensions = List.distinct witnesses.Suspensions
                  Rules = List.distinct witnesses.Rules }

    /// Locates a source violation's witnesses against the SemanticGeneric body, whose
    /// application table maps every materialized function and local back to its source.
    let locate (generic: UncheckedMir) (violation: MirSourceViolation) : LocatedSourceViolation =
        { LocatedBorrows = violation.Borrows |> List.map (sourcedBorrowConflict generic)
          LocatedSuspensions = violation.Suspensions |> List.map (sourcedSuspensionConflict generic)
          LocatedRules = violation.Rules |> List.map (sourcedRuleViolation generic) }
