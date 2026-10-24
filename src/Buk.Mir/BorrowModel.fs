// What this file is:
// BorrowModel owns the typed fact records that the MIR borrow pipeline's stages pass to each other.
// What it does:
// Declares the call, boundary, origin, recovery, store-graph, collected-loan and access fact records, the bounded recovery problem, loan carriers, call retentions and the per-program BoundaryLoanProgram with its builder.
// Why and how:
// The records are the module interfaces of the D3 split (borrow audit, section 5): every later Borrow module reads and fills them, so no stage reaches into another's closures. BoundaryLoanProgram is built once per verification and hoists the catalogs every function reads.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

// Recovery shares one diagnostic cell and memo tables across the original function
// invocation. A failed query keeps precisely the original partial/negative cache entry.
// `Rule` classifies `Problem` as a user-caused rule. Every write goes through
// RecoveryProblem, whose precedence does not depend on write order: a user-caused rule
// dominates an invariant problem recorded before or after it. An invariant that the
// user's error causes (such as relation inference failing on the escaping result) is
// then reported as that error; once the program is fixed, an independent invariant
// still fails the build as an internal compiler error. Of two user-caused rules the one at
// the least point is kept (decision DS1, MirDiagnosticOrder), never the one recorded last,
// so the reported rule does not depend on the order the producers run in.
type internal BorrowRecoveryProblem =
    { mutable Problem: string option
      mutable Rule: MirRuleViolation option
      Order: MirPointOrder
      // The recovery steps the function's derived-write joins took, over all its queries
      // (BorrowRecovery's per-function join budget, BP-R238d).
      mutable JoinWork: int64 }

[<RequireQualifiedAccess>]
module internal RecoveryProblem =
    /// An empty problem cell of a function whose points `order` orders.
    let create order : BorrowRecoveryProblem =
        { Problem = None
          Rule = None
          Order = order
          JoinWork = 0L }

    /// Records an invariant problem, or clears the problem, unless a user-caused rule is
    /// already recorded.
    let set (state: BorrowRecoveryProblem) problem =
        if state.Rule.IsNone then
            state.Problem <- problem

    /// Records a user-caused rule violation with its verifier text, unless a rule at a lesser
    /// point is already recorded (a rule at the same point replaces it).
    let setRule (state: BorrowRecoveryProblem) rule problem =
        let earlier =
            state.Rule
            |> Option.exists (fun current ->
                compare (MirDiagnosticOrder.ruleKey state.Order current) (MirDiagnosticOrder.ruleKey state.Order rule) < 0)

        if not earlier then
            state.Problem <- Some problem
            state.Rule <- Some rule

/// The witnesses of one function's boundary check: borrow conflicts and suspension
/// crossings with witness pairs, and user-caused rules reported without one.
type internal BoundaryWitnesses =
    { Borrows: BorrowConflict list
      Suspensions: SuspensionConflict list
      Rules: MirRuleViolation list }

type internal BorrowCallReading = BoundarySignature * TypeId * RelationDescriptor * AccessSummary option * MirValue list

type internal BorrowCallReadings =
    { Values: Dictionary<MirValue, BorrowCallReading option>
      Terminators: Dictionary<MirTerminator, BorrowCallReading option * BorrowCallReading option> }

// The type graph that the stable owner walk (BorrowRecovery.stableOwnerPaths) follows:
// the types that hold an owned array through fields, case payloads and Box, Shared or
// opaque payloads, and the component of each type that lies on a cycle of that graph (a
// storage-recursive component, RS1). Every such cycle passes a case payload, because a
// cycle of fields and payloads alone is uninhabited (SEM417), so leaving out the case
// payloads that stay inside their own cyclic component leaves an acyclic graph
// (RECURSIVE-STORAGE-001 Step 5).
type internal StableOwnerGraph =
    { Types: Set<TypeId>
      Cycles: Map<TypeId, int> }

[<RequireQualifiedAccess>]
module internal StableOwnerGraph =
    let private successors (typeDefinitions: Map<TypeId, MirTypeDefinition>) typeId =
        match Map.tryFind typeId typeDefinitions with
        | Some { Kind = MirOpaque payload }
        | Some { Kind = MirShared payload }
        | Some { Kind = MirBox payload } -> [ payload ]
        | Some definition ->
            (definition.Fields |> List.map _.Type)
            @ (definition.Cases |> List.collect (fun case -> case.Fields |> List.map _.Type))
        | None -> []

    let build (typeDefinitions: Map<TypeId, MirTypeDefinition>) =
        let successors = successors typeDefinitions

        let types =
            SemanticTypeGraph.typesReaching
                typeDefinitions.Keys
                successors
                (typeDefinitions
                 |> Seq.choose (fun entry ->
                     match entry.Value.Kind with
                     | MirOwnedArray _ -> Some entry.Key
                     | _ -> None))

        let inGraph typeId =
            successors typeId |> List.filter types.Contains

        let cycles =
            GraphComponents.components (Set.toList types) inGraph
            |> List.filter (fun members ->
                match members with
                | [ single ] -> inGraph single |> List.contains single
                | _ -> true)
            |> List.mapi (fun index members -> members |> List.map (fun typeId -> typeId, index))
            |> List.concat
            |> Map.ofList

        { Types = types; Cycles = cycles }

    /// Whether the edge from `source` to `target` lies on a cycle of the graph.
    let onCycle (graph: StableOwnerGraph) source target =
        match Map.tryFind source graph.Cycles, Map.tryFind target graph.Cycles with
        | Some sourceComponent, Some targetComponent -> sourceComponent = targetComponent
        | _ -> false

// Body-level catalogs of one boundary-loan verification. Every function of the body
// reads the same catalogs and the type sets derived from them, so a verification
// derives them once (boundaryLoanProgram) instead of once per function.
type internal BoundaryLoanProgram =
    { Builtins: BuiltinTypes
      // The phase of the verified body. Only a body before Primitive still registers its
      // cleanups and has no storage reclaims, so only it has PlannedEvents.
      Phase: MirPhase
      PlannedEvents: MirReclaimPlan.PlannedEventFacts option
      StructureFor: MirFunction -> MirFunctionStructure
      Constructors: Map<TypeId, MirTypeConstructor>
      TypeApplications: Map<TypeId, MirTypeApplication>
      TypeDefinitions: Map<TypeId, MirTypeDefinition>
      FixedArrays: Map<TypeId, MirFixedArray>
      Crossing: MirCrossingFacts
      Functions: Map<FunctionId, MirFunction>
      ClosureCaptures: Map<FunctionId, Set<LocalId>>
      // The closure bodies a structured callback scope runs (MirFacts.structuredScopeBodies).
      ScopeBodies: Set<FunctionId>
      ImportedFunctions: Map<FunctionId, MirImportedFunction>
      InterfaceMethods: Map<FunctionId, InterfaceId * MirInterface * MirInterfaceMethod>
      Conformances: MirConformanceIndex
      // The admitted contract states (BA6): P6 checks a Verified contract by equality
      // (MirSummaryScheduler) and reports an Explicit one's violation as the source's.
      ContractStates: Map<FunctionId, MirContractStates>
      // The locals a source declares (parameters and statement locals); every other
      // local is a compiler temporary.
      SourceLocals: Set<FunctionId * LocalId>
      // The statement locals (`let`, `use`) the source declares in each function,
      // generic instances included through their application's local map: the
      // immutable holders of the shared downgrade (BorrowTokenReach).
      DeclaredLocals: Map<FunctionId, Set<LocalId>>
      // The locals a source pattern (`is`, `match`) binds in each function, mapped the
      // same way: an immutable non-token binding is an immutable holder too, and only a
      // retiring pattern binding moves (BorrowTokenReach).
      PatternLocals: Map<FunctionId, Set<LocalId>>
      // The SemanticGeneric templates: one may leave its result undescribed for its
      // applications to complete (P3c).
      Templates: Set<FunctionId>
      // The applications of templates (P3c): each one's contract is its template's,
      // completed at its substitution, so a body outside it is located at the template's
      // return (BorrowExports.verifyResultContract).
      Applications: Set<FunctionId>
      // The templates' type parameters, whose borrow shape substitution decides, and the
      // Copy bounds they state: argument authority reads both (BORROW-OWNERS-002).
      TypeParameters: Set<TypeId>
      CopyBound: CopyBounds<TypeId>
      Copy: MirCopyQueries
      // Exact local stores authenticated as adjacent fields of a retired aggregate.
      // TokenReach uses these occurrence facts only for its Moves bit.
      AggregateProjectionStores: Map<FunctionId, Set<BlockId * int>>
      CallableRelations: CallableContract -> RelationDescriptor
      SlotRelations: bool -> PassingMode list -> TypeId list -> TypeId -> RelationDescriptor -> RelationDescriptor
      ViewTypes: Set<TypeId>
      BorrowTypes: Set<TypeId>
      // Relation inference's facts of TypeDefinitions, built once for every function.
      RelationCatalog: RelationInferenceCatalog
      CallableTypes: Set<TypeId>
      // Whether a value of the first type can hold a value of the second, callable, type.
      CanHoldCallable: TypeId -> TypeId -> bool
      StableOwners: StableOwnerGraph
      // Each function's point order for selecting among its problems (decision DS1).
      PointOrder: MirFunction -> MirPointOrder }

// The fact records the borrow stages pass to each other. They are scoped to this
// module, which only the Borrow modules open.
module internal BorrowModel =
    open MirFacts

    // Every body probe, including absence before import fallback, passes this owner.
    let functionLookup observe functions target =
        let row = Map.tryFind target functions
        observe target row
        row

    let callReadings () =
        { Values = Dictionary<MirValue, BorrowCallReading option>(HashIdentity.Reference)
          Terminators =
            Dictionary<MirTerminator, BorrowCallReading option * BorrowCallReading option>(HashIdentity.Reference) }

    // Immutable callable modes shared by affine invalidation and reaching-store recovery.
    // Two read kinds (PERF-IDENTITY-001 T4.8, SCC review F6): `FunctionAt` reads a callee's
    // contract (signature, relations, access summary, flags; never its blocks) and `BodyAt` its
    // whole row, blocks included (a closure body Recovery walks). Both report the read to their
    // observer, so a product's dependencies name what it read and of which kind.
    type BorrowCallFacts =
        { FunctionAt: FunctionId -> MirFunction option
          BodyAt: FunctionId -> MirFunction option
          Imports: Map<FunctionId, MirImportedFunction>
          InterfaceMethods: Map<FunctionId, InterfaceId * MirInterface * MirInterfaceMethod>
          Definitions: Map<TypeId, MirTypeDefinition>
          // The caller's relations for a callable contract (MirFacts.callableCallRelations).
          CallableRelations: CallableContract -> RelationDescriptor
          // A slot's relations at one conformance, from its member's types (BA11,
          // BorrowClassifier.instantiatedSlotReading; MirFacts.slotCallRelationsFor).
          SlotRelations: bool -> PassingMode list -> TypeId list -> TypeId -> RelationDescriptor -> RelationDescriptor
          // Whether a value of the type is allocation-backed, and whether an argument of the
          // type can hold allocation backing a contract does not state: an allocation-backed
          // value or a callable's captures (the catalog's AllocationBackedTypes and
          // CallableTypes). The backing a call through a contract reads
          // (BorrowCalls.contractBacking).
          AllocationBacked: TypeId -> bool
          CarriesBacking: TypeId -> bool
          // Whether a callee's result relations are source-stated (contract state Explicit; an
          // import's projected bit, CO-R96), or unknown: a caller reads such a contract exactly.
          // Only an inferred one may be read through its concrete types (BorrowIssue.accessIssueKind).
          RelationsStated: FunctionId -> bool }

    // Boundary resolution consumes concrete tables; imported fallback rules stay here.
    type BorrowBoundaryFacts =
        { Calls: BorrowCallFacts
          StructureFor: MirFunction -> MirFunctionStructure
          Constructors: Map<TypeId, MirTypeConstructor>
          TypeApplications: Map<TypeId, MirTypeApplication>
          FixedArrays: Map<TypeId, MirFixedArray>
          Conformances: MirConformanceIndex
          CallReadings: BorrowCallReadings }

    type BorrowForwardingState =
        { Cache: Dictionary<LoanId * Place, Place list * Set<LoanId>>
          mutable Work: int64
          mutable NextLoan: int
          mutable Problem: string option
          // BP-R232: the first reborrow whose carrier's upstream backing loan no sibling
          // preserves (point, reborrowing carrier root, upstream place root): a located user
          // rejection instead of MIR061; it never admits the program.
          mutable BackingNotKept: (PointId * LocalId * LocalId) option }

    // The index locals an affine value may name and the single stores it may read
    // through (BR-04, AFFINE-INDEX-FACT-001). A local changed other than by its own
    // stores (a `change` argument, a closure's, callback's or defer's `change`
    // capture) names no affine value, since its changes have no program point. A
    // single-store local is read through its initializer only where no store of the
    // initializer's local can lie between that store and a load of the local.
    type AffineScope =
        { Initializers: Map<LocalId, MirValue>
          Ineligible: Set<LocalId>
          // The points that store each local (whole or field stores): an eligible
          // local's only changes.
          Stores: Map<LocalId, PointId list>
          // The body's affine evaluation over these initializers (BorrowPlaces).
          Resolution: BorrowPlaces.AffineResolution }

    type BorrowStoreGraph =
        { FunctionBody: MirFunction
          Structure: MirFunctionStructure
          Shape: MirFunctionGraph
          AffineFact: Lazy<AffineScope>
          EnvironmentFact: Lazy<DenseMap<PointId, (FunctionId * MirValue list) list>>
          // Per point, whether it changes unknown captures and the roots it changes
          // (BorrowRecovery.storeChangedAt). A graph serves one recovery context (its
          // Graphs table), so the answer is a function of the point.
          PointChanges: Dictionary<PointId, struct (bool * HashSet<LocalId>)> }

        member graph.BlocksById = graph.Structure.BlocksById
        member graph.LocalTypes = graph.Structure.LocalTypes
        member graph.StoreCounts = graph.Structure.StoreCounts
        member graph.PointIds = graph.Shape.PointIds
        member graph.FlowEntries = graph.Shape.FlowEntries
        member graph.FlowEdges = graph.Shape.FlowEdges
        member graph.FlowSuccessors = graph.Shape.FlowSuccessors
        member graph.FlowPredecessors = graph.Shape.FlowPredecessors
        member graph.Initializers = graph.Shape.Initializers
        member graph.Entry = graph.Shape.Entry
        member graph.Exits = graph.Shape.Exits
        member graph.Predecessors = graph.Shape.Predecessors
        member graph.Entries = graph.Shape.Entries
        member graph.Terminators = graph.Shape.Terminators
        member graph.Affine = graph.AffineFact.Value
        member graph.Environments = graph.EnvironmentFact.Value

    // One body's stable owner path walk: its work, and each type's paths once computed.
    type BorrowOwnerPathState =
        { mutable Work: int
          mutable Cutoff: bool
          Paths: Dictionary<TypeId, PlaceProjection list list> }

    type BorrowRecoveryFacts =
        { Builtins: BuiltinTypes
          // The body's type parameters and Copy bounds (BoundaryLoanProgram).
          TypeParameters: Set<TypeId>
          CopyBound: CopyBounds<TypeId>
          Copy: MirCopyQueries
          CanonicalDisjointFunctionId: FunctionId option
          Boundary: BorrowBoundaryFacts
          Function: MirFunction
          Graphs: Dictionary<FunctionId, BorrowStoreGraph>
          // Reaching definitions per (function, point, local, selection, whether moves
          // are followed, the supplemental mutation points of a carrier's entries).
          ReachingStores:
              Dictionary<
                  FunctionId * PointId * LocalId * PlaceProjection list * bool * Set<PointId>,
                  (PointId * MirValue * PlaceProjection list) list *
                  bool *
                  bool *
                  (PointId * PointId * bool) list *
                  bool
               >
          BorrowTypes: Set<TypeId>
          // The types whose values carry allocation backing although they hold no
          // view (RelationInferenceCatalog.AllocationBackedTypes): their carriers move
          // the backing loans of the allocator their storage came from (G10B).
          AllocationBackedTypes: Set<TypeId>
          CallableTypes: Set<TypeId>
          // The types whose values can hold a write token or a callable
          // (RelationInferenceCatalog.WriteTokenHolderTypes): BP-R211's derived-write sites.
          WriteTokenHolderTypes: Set<TypeId>
          CanHoldCallable: TypeId -> TypeId -> bool
          Blocks: Map<BlockId, MirBlock>
          StoreCounts: Map<LocalId, int>
          MutableLocals: Set<LocalId>
          // When the function is a structured scope body: its capture parameters, which
          // the scope's caller holds until Scope joins the children (G1b).
          ScopeBodyCaptures: Set<LocalId> option
          PointIds: IReadOnlyDictionary<BlockId * int, PointId>
          Problem: BorrowRecoveryProblem }

    // Located rule violations of the function a recovery describes, shared by the
    // export and argument rules.
    [<RequireQualifiedAccess>]
    module BorrowRecoveryFacts =
        let violation (recovery: BorrowRecoveryFacts) rule location =
            { Rule = rule
              FunctionId = recovery.Function.FunctionId
              Location = location
              SourceLocal = None }

        // The block and instruction index of a point, when the point has one.
        let locationOf (recovery: BorrowRecoveryFacts) pointId =
            recovery.PointIds
            |> Seq.tryFind (fun pair -> pair.Value = pointId)
            |> Option.map _.Key

    // Every definition of a body's places, flow-insensitively (FR1 B1): a write through a
    // view place lands on what each definition of that place views. `Definitions` holds
    // each local's whole definitions (the empty path) and field stores (the stored field
    // path); `LocalTypes` the declared types (a token place a Change pass may replace
    // also views what the call's retention stores into it, BorrowIssue.viewedSteps);
    // `ClosureStores` each captured value a closure invoked in the body stores into one
    // of its Change captures (BorrowIssue.closureTokenStores).
    type BorrowViewDefinitions =
        { Definitions: Map<LocalId, (PlaceProjection list * MirValue) list>
          LocalTypes: Map<LocalId, TypeId>
          ClosureStores: Lazy<(Place * MirValue) list> }

    [<RequireQualifiedAccess>]
    module BorrowViewDefinitions =
        // No body: a summary reading names no view place's definitions.
        let empty =
            { Definitions = Map.empty
              LocalTypes = Map.empty
              ClosureStores = lazy [] }

        // One body's definitions. A field store with an empty path is a MutView Set (a
        // write through the view), not a definition of the view local. A container
        // element store (List.AddReserved's checked insert, a SmallList's Add or Set)
        // defines every element place of its receiver place with the stored value: a
        // token stored there and later moved out (`for x in take xs`, B1-R4) views what
        // the stored token views (BP-R67, era1 n9).
        let ofBody typeDefinitions localTypes closureStores (blocks: MirBlock list) =
            let elementStore receiver value =
                BorrowPlaces.place typeDefinitions [] receiver
                |> Option.map (fun (place: Place) ->
                    place.Root, (place.Projections @ [ RangeProjection(0UL, System.UInt64.MaxValue) ], value))

            let elementStores =
                blocks
                |> List.choose (fun block ->
                    match block.Terminator with
                    | Some(MirCheckedBinary(receiver, operator, value, _, _, _)) when operator = MirListAddReserved ->
                        elementStore receiver value
                    | Some(MirSmallListAdd(receiver, value, _, _))
                    | Some(MirSmallListSet(receiver, _, value, _, _)) -> elementStore receiver value
                    // No other terminator stores a container element.
                    | Some(MirReturn _ | MirFail _ | MirInvoke _ | MirInvokeNoPanic _ | MirInvokePanic _ | MirInvokeFailurePanic _ | MirCallableInvoke _ | MirInterfaceInvokeNoPanic _ | MirInterfaceInvoke _ | MirInterfaceInvokePanic _ | MirInterfaceInvokeFailurePanic _ | MirBoxCreate _ | MirSystemBoxAllocate _ | MirListReserve _ | MirSystemListReserve _ | MirCheckedBinary _ | MirCheckedBinaryFailure _ | MirCheckedRefCount _ | MirTryResult _ | MirPanic | MirTrap | MirGoto _ | MirBranch _ | MirUnreachable)
                    | None -> None)

            let definitions =
                blocks
                |> List.collect _.Instructions
                |> List.choose (fun instruction ->
                    match MirInstruction.wholeDefinition instruction, MirInstruction.fieldStore instruction with
                    | Some(local, value), _ -> Some(local, ([], value))
                    | None, Some(local, (_ :: _ as path), value) ->
                        Some(local, (path |> List.map (snd >> FieldProjection), value))
                    | None, Some(_, [], _)
                    | None, None -> None)
                |> fun stores -> stores @ elementStores
                |> List.groupBy fst
                |> List.map (fun (local, entries) -> local, List.map snd entries)
                |> Map.ofList

            { Definitions = definitions
              LocalTypes = localTypes
              ClosureStores = closureStores }

    type BorrowOriginFacts =
        { Boundary: BorrowBoundaryFacts
          Blocks: Map<BlockId, MirBlock>
          Initializers: Map<LocalId, MirValue>
          // The locals declared immutable (`let`, MirFunctionCfg.Declarations): a definition
          // is their only write (CO-R36, BorrowCalls.closureEnvironmentCaptures).
          ImmutableLocals: Set<LocalId>
          Affine: AffineScope
          Snapshots: Map<LocalId, MirValue>
          SnapshotPoints: Map<LocalId, PointId>
          // Compiler temporaries stored once with an evaluated value (a lent
          // non-addressable Copy argument, a materialized owned array): a call's argument
          // rules read the value evaluated there, as for a snapshot.
          ArgumentTemporaries: Map<LocalId, MirValue>
          // The definitions BorrowIssue.viewedSteps reads for where a write through a view
          // place lands.
          Views: BorrowViewDefinitions }

    // Where recoverBorrowValues found an origin: evaluated by the recovered value itself,
    // by the defining store of a local it loads, or flowing in from the function entry.
    type RecoveredOrigin =
        | RootOrigin
        | DefinedAt of PointId
        | EntryOrigin

    // The store occurrences carrying each loan. Forwarding, source expansion,
    // argument authority and liveness consume the same reaching-definition facts.
    type BorrowCarrierOrigins =
        { StoreAt: Map<PointId, (PointId * LocalId) list>
          IssuedCarriers: Dictionary<LoanId, Place list>
          ForwardedAt: Dictionary<LoanId * LocalId, HashSet<PointId>>
          EnteredEdges: Dictionary<LoanId * LocalId, HashSet<PointId * PointId>>
          ForwardedEdges: Dictionary<LoanId * LocalId, HashSet<PointId * PointId>> }

    // Loan identities continue monotonically across collection and forwarding. Collections
    // are the same ordered buffers later consumed by export validation and the one solver.
    type BorrowCollectedLoans =
        { Issues: ResizeArray<LoanIssue * ResizeArray<Place>>
          mutable CarrierOrigins: BorrowCarrierOrigins
          DisjointLoans: ResizeArray<LoanId * LoanId>
          SameAuthorityLoans: ResizeArray<LoanId * LoanId>
          SharedLoanBackings: ResizeArray<LoanId * BackingId>
          AllocationBackingLoans: HashSet<LoanId>
          CarrierGuardIds: HashSet<LoanId>
          HeldTokenLoans: HashSet<LoanId>
          // A closure's capture loans (BA2): they guard the captured places while the
          // carrier holds that closure, so a whole store of their one carrier ends
          // them like a view's loans (G2c, a closure carrier overwritten).
          CaptureLoans: HashSet<LoanId>
          // Guards issued directly by a closure literal, before copied closures
          // receive independent guards. Argument creation represents only these.
          LiteralCaptureLoans: HashSet<LoanId>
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
          // The closure literals (by reference) whose Look and Change captures a
          // stored carrier holds through capture loans; their captures need no access
          // where the literal is evaluated.
          LoanedClosures: HashSet<MirValue>
          SharedStrongClaims: ResizeArray<SharedStrongClaim>
          // Diagnostics only (C9 bp-r211): for a scratch backing loan, the write token
          // and call location whose derived write contributed its backing (the first
          // contributor). Read only by BorrowExports.retainedThroughToken when naming
          // the escape; never read by forwarding, export authentication or the solver.
          ScratchRetentionSites: Dictionary<LoanId, LocalId * (BlockId * int)>
          mutable NextLoan: int }

    // Where one value's loans go (collectLoans): a store into a local, which the store's
    // next execution overwrites, so its loans end there. Callback stores preserve the
    // value's field layout too, but enter through a completion edge rather than an
    // instruction that can kill them. A retention into a Change
    // argument's place, a container the call adds to, so it ends nothing
    // (CARRIED-LOAN-CONTAINERS-001). A retained value's loans are carried by the whole
    // target place: its layout does not follow the stored value's.
    type LoanCarrier =
        | StoredInto of Place * PointId option
        | RetainedInto of Place

    [<RequireQualifiedAccess>]
    module LoanCarrier =
        let at carrier (path: PlaceProjection list) =
            match carrier with
            | StoredInto(place, _) ->
                { place with
                    Projections = place.Projections @ path }
            | RetainedInto place -> place

        let kill carrier =
            match carrier with
            | StoredInto(_, point) -> point
            | RetainedInto _ -> None

        let local carrier =
            match carrier with
            | StoredInto(place, _) -> Some place.Root
            | RetainedInto _ -> None

    // One retention of a call (RelationDescriptor.retentions): the Change argument place
    // that keeps the argument value the call hands it, at the call's point; its loans are
    // issued where the call has completed (after its instruction, or at the entry of each
    // block its terminator continues to), so the call's own argument accesses precede them.
    type CallRetention =
        { Point: PointId
          IssuePoint: PointId
          Target: Place
          Value: MirValue
          Keeps: RetainedDependencies
          // The write token whose referent keeps the value (writeTokenRetentions), named in a
          // rejection the retention causes; None for a contract's retention.
          WriteToken: LocalId option }

    // What a retention keeps of its value. A contract's retention keeps everything the
    // value carries. A write token's referent keeps only what its type can hold
    // (BorrowIssue.writeTokenRetentions, ruling BP-R74): the value's view loans, its
    // allocation backing, or both. Another write token input keeps none of its own loans
    // there (OD2b), only the allocation backing its referent place carries (its container's
    // and its contents'), when its referent type can hold backing; the callee may move or
    // claim the contents into the target (rulings BP-R75, BP-R79, BP-R82).
    // A callable retained where it cannot be held keeps what its known creation's captures
    // hold: each captured place under its capture's authority and what it carries, never
    // the frame environment (C5, CENV1; BorrowCalls.closureEnvironmentCaptures). A
    // by-reference input of a closure invocation keeps its own storage in a captured
    // token's referent, under the capture's authority (C5, defect #11).
    and [<RequireQualifiedAccess>] RetainedDependencies =
        | Everything
        | ViewLoans
        | AllocationBacking
        | ReferentBacking
        | EnvironmentCaptures
        | InputStorage of PassingMode

    [<RequireQualifiedAccess>]
    module RetainedDependencies =
        /// Whether a retention keeps its value as a whole stored value, which the store checks
        /// follow: not a token's referent backing, a callable's resolved captures or an
        /// input's storage, each checked by its own rule.
        let keepsValue =
            function
            | RetainedDependencies.ReferentBacking
            | RetainedDependencies.EnvironmentCaptures
            | RetainedDependencies.InputStorage _ -> false
            | RetainedDependencies.Everything
            | RetainedDependencies.ViewLoans
            | RetainedDependencies.AllocationBacking -> true

    type BorrowAccessFacts =
        { AffineFacts: (PointId * AffineFact) list
          Edges: (PointId * PointId) list
          Crossing: MirCrossingFacts
          StableOwners: StableOwnerGraph
          OwnerPaths: BorrowOwnerPathState
          RepeatedAllocations: Dictionary<PointId, bool> }

    let internal callableHolders typeDefinitions fixedArrays =
        let holders =
            System.Collections.Concurrent.ConcurrentDictionary<TypeId, Set<TypeId>>()

        fun holder callableType ->
            holders.GetOrAdd(callableType, typesHoldingCallable ignore typeDefinitions fixedArrays).Contains holder

    let internal boundaryLoanProgram
        (phase: MirPhase)
        (checkWork: unit -> unit)
        (structureFor: MirFunction -> MirFunctionStructure)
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
        (conformances: MirConformanceIndex)
        (contractStates: Map<FunctionId, MirContractStates>)
        (sourceLocals: Set<FunctionId * LocalId>)
        (patternLocals: Set<FunctionId * LocalId>)
        (applications: MirApplicationLocals list)
        (templates: Set<FunctionId>)
        (importedTemplates: Set<FunctionId>)
        (typeParameters: Set<TypeId>)
        (copyBound: CopyBounds<TypeId>)
        (aggregateProjectionStores: Map<FunctionId, Set<BlockId * int>>)
        (pointOrder: MirFunction -> MirPointOrder)
        : BoundaryLoanProgram =
        // A function's locals, a generic instance's mapped from its template through the
        // body's sealed mapping, the same at every phase (APPFACTS1).
        let perFunction (locals: Set<FunctionId * LocalId>) =
            let direct =
                locals
                |> Seq.groupBy fst
                |> Seq.map (fun (functionId, locals) -> functionId, locals |> Seq.map snd |> Set.ofSeq)
                |> Map.ofSeq

            applications
            |> List.fold
                (fun mapped (application: MirApplicationLocals) ->
                    match Map.tryFind application.TemplateFunctionId direct with
                    | Some locals ->
                        let localIds = Map.ofList application.LocalIds

                        let instance =
                            locals |> Set.map (MirApplicationLocals.copyOf application.FunctionId localIds)

                        Map.add application.FunctionId instance mapped
                    | None -> mapped)
                direct

        // An application's relation contract is its template's at its substitution (P3c).
        // When the source states the template's contract (Explicit), a body of an
        // application outside it is the source program's violation (SEM358 at the template's
        // return), as the template's own would be; a default body that returns through a
        // slot an associated relation fixes is checked only in its applications
        // (FORWARDED-LENDING-DEFAULT-ICE-001). An imported capsule's template is Explicit only as
        // the body its published contract must cover; that contract is its library's inference
        // (CO-R96: a capsule's relations are re-derived at instantiation), so its applications
        // are produced contracts, read as the same-package applications are (C11 E1).
        let contractStates =
            applications
            |> List.fold
                (fun (states: Map<FunctionId, MirContractStates>) (application: MirApplicationLocals) ->
                    match
                        Map.tryFind application.FunctionId states, Map.tryFind application.TemplateFunctionId states
                    with
                    | None, Some template when
                        template.RelationState = Explicit
                        && not (importedTemplates.Contains application.TemplateFunctionId)
                        ->
                        Map.add application.FunctionId template states
                    | _ -> states)
                contractStates

        let declaredLocals =
            let parameters =
                functions
                |> Map.toSeq
                |> Seq.collect (fun (functionId, function') ->
                    function'.Parameters |> Seq.map (fun parameter -> functionId, parameter.LocalId))
                |> Set.ofSeq

            perFunction (Set.difference sourceLocals parameters)

        let relationCatalog =
            MirRelationCatalog.catalogWithWork ignore builtins typeDefinitions fixedArrays

        let copy = MirFacts.copyQueries builtins typeDefinitions fixedArrays copyBound

        // Only a body before Primitive still registers its cleanups and has no storage reclaims.
        let plannedEvents =
            match phase with
            | SemanticGeneric
            | Instantiated
            | Specialized ->
                Some(
                    MirReclaimPlan.plannedEventFacts
                        checkWork
                        builtins
                        typeDefinitions
                        fixedArrays
                        copy.Bound
                        (fun functionId ->
                            Map.tryFind functionId aggregateProjectionStores
                            |> Option.defaultValue Set.empty)
                )
            | Primitive
            | CodegenReady -> None

        { Builtins = builtins
          Phase = phase
          PlannedEvents = plannedEvents
          StructureFor = structureFor
          Constructors = constructors
          TypeApplications = typeApplications
          TypeDefinitions = typeDefinitions
          FixedArrays = fixedArrays
          Crossing = crossingState
          Functions = functions
          ClosureCaptures = closureCaptures
          ScopeBodies = MirFacts.structuredScopeBodies ignore functions importedFunctions
          ImportedFunctions = importedFunctions
          InterfaceMethods = interfaceMethods
          Conformances = conformances
          ContractStates = contractStates
          SourceLocals = sourceLocals
          DeclaredLocals = declaredLocals
          PatternLocals = perFunction patternLocals
          Templates = templates
          Applications = applications |> List.map _.FunctionId |> Set.ofList
          TypeParameters = typeParameters
          CopyBound = copyBound
          Copy = copy
          AggregateProjectionStores = aggregateProjectionStores
          CallableRelations =
            MirFacts.callableCallRelationsFor builtins typeParameters.Contains typeDefinitions fixedArrays
          SlotRelations = MirFacts.slotCallRelationsFor builtins typeParameters.Contains typeDefinitions fixedArrays
          ViewTypes = relationCatalog.ViewTypes
          BorrowTypes = relationCatalog.RelationTypes
          RelationCatalog = relationCatalog
          CallableTypes = relationCatalog.CallableTypes
          CanHoldCallable = callableHolders typeDefinitions fixedArrays
          StableOwners = StableOwnerGraph.build typeDefinitions
          PointOrder = pointOrder }
