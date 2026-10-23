// What this file is:
// MirFlowVerification owns per-function MIR admission checks, flow state and same-phase function receipts.
// What it does:
// Checks values, instructions, successors and controlled exits; joins assignment, ownership and case facts.
// Serves a SemanticGeneric function's verification as the `Verified(function)` query family
// (PERF-IDENTITY-001 T4.8): keyed by the function's stable key and the hash of every input it reads.
// Why and how:
// MirFacts owns independently demanded immutable CFG/dominance products; each function receives fresh mutable
// flow state. A Verified(function) key binds the FlowEnvironment of body-free catalogs, the borrow environment,
// the function with its sharing, its constants, protected owners, mutable locals and aggregate stores, and the
// closure rows its body reads; a compute whose reads leave that slice, that touched shared verification state
// (substitution, normalization, constant failures, crossing queries) or that rejected is transient, recomputed
// on every demand (ruling R95). A reused product replays the work its compute charged, deriveBoundaryLoans
// included (R11, R84). Existing iteration/edge order is preserved so admission diagnostics
// and queue scheduling retain the same precedence. The boundary borrow solver runs first;
// its problem, with its witnesses, is the function's rejection whenever it reports one.
namespace Buk.Mir

open System
open System.Collections.Generic
open System.Runtime.ExceptionServices
open Buk.Base
open Buk.Semantics

type internal MirFlowState =
    { Incoming: Dictionary<BlockId, Set<LocalId> * Set<LocalId> * Set<MirValue * CaseId>>
      Outgoing: Dictionary<BlockId * BlockId, Set<LocalId> * Set<MirValue * CaseId>>
      Queue: Queue<BlockId>
      Reached: HashSet<BlockId>
      mutable Problem: string option
      mutable Rule: MirRuleViolation option }

// Current-pass inputs for local value retirement; no verifier/solver callback is retained.
type internal MirOwnershipFacts =
    { Definitions: Map<TypeId, MirTypeDefinition>
      Function: MirFunction
      Phase: MirPhase
      GenericParameters: Set<TypeId>
      LocalTypes: Map<LocalId, TypeId>
      BorrowedLocals: Set<LocalId>
      Copy: TypeId -> bool }

// The callee rows one function's verification read, by kind (PERF-IDENTITY-001 T4.8): contract reads
// (`FunctionAt`) and body reads (`BodyAt`). Verification is serial; the Verified(function) family
// clears the log before a compute and checks every entry against its key afterwards.
[<Sealed>]
type internal MirReadLog() =
    let contracts = ResizeArray<FunctionId * MirFunction option>()
    let bodies = ResizeArray<FunctionId * MirFunction option>()
    member _.Contract (target: FunctionId) (row: MirFunction option) = contracts.Add(target, row)
    member _.Body (target: FunctionId) (row: MirFunction option) = bodies.Add(target, row)
    member _.Contracts = List.ofSeq contracts
    member _.Bodies = List.ofSeq bodies

    member _.Clear() =
        contracts.Clear()
        bodies.Clear()

/// How SemanticGeneric verification uses the Verified(function) family: the request's families and,
/// under Shadow (ruling R94), the verify-work check a reused product's recomputation charges when
/// it is compared with the product.
type internal MirVerifiedFamily =
    {
        Families: IMirFamilies
        /// The compile unit's target triple (MirWork.Unit, ruling R101).
        Unit: string
        Recheck: (unit -> unit) option
    }

/// One function's speculative verification against private catalog forks
/// (PERF-PARALLEL-001 T5.3): its result, the work charges its task recorded, the R78
/// constant-work receipt captured on the task's private budget, its constant failures
/// and shared-counter deltas, the crossing roots it queried with their answers, the
/// callee rows it read, and whether it wrote either fork (a stable-key Offer included).
/// The caller validates and replays all of it in canonical order
/// (`MirFlowVerification.applySpeculation`) or discards the outcome whole and verifies
/// the function serially; a written fork is never accepted.
type internal MirVerificationSpeculation =
    { Result: Result<unit, MirRejection>
      Charges: WorkCharge list
      Receipt: ConstantWorkReceipt
      ConstantFailures: Diagnostic list
      SubstitutionRequests: int64
      ConstantNormalizationRequests: int64
      CrossingQueries: int64
      CrossingRoots: (TypeId * Set<CrossingFact>) list
      ContractReads: (FunctionId * MirFunction option) list
      BodyReads: (FunctionId * MirFunction option) list
      WroteCatalogs: bool }

// The coordinator freezes these catalogs after ordered program checks. Shared crossing
// and substitution state keep their invocation lifetime; function flow state stays local.
type internal MirFunctionVerificationFacts =
    { Types: MirTypeFacts
      StructureFor: MirFunction -> MirFunctionStructure
      Calls: MirCallFacts
      Dispatch: MirDispatchFacts
      BoundaryTypes: MirBoundaryTypeFacts
      Crossing: MirCrossingFacts
      Cases: Map<CaseId, TypeId * MirCaseDefinition>
      CompilerPrimitives: Map<FunctionId, CompilerPrimitive option>
      ConcurrencyPrimitives: Map<FunctionId, ConcurrencyPrimitive option>
      ConcurrencySignatures: Map<FunctionId, PassingMode list * TypeId list * TypeId * TypeId option>
      OpaqueInterfaces: Map<TypeId, InterfaceId>
      GenericParameterTypes: Set<TypeId>
      ConstantParametersByBody: Map<FunctionId * BodyId, Map<TypeId, TypeId>>
      UnresolvedSnapshotTypes: Set<TypeId>
      StorageReachableTypes: Set<TypeId>
      ExecutionByFunction: Map<FunctionId, ExecutionKind>
      ProtectedOwnersByFunction: Map<FunctionId, Map<BlockId, Set<LocalId>> * Map<BlockId * int, Set<LocalId>>>
      Retirement: MirRetirementFacts
      ExactCleanupOwners: Set<TypeId>
      AllocatorConstrainedTypes: Set<TypeId>
      TypeTemplates: Map<TypeId, MirTypeTemplate>
      ImportedFunctionIds: Set<FunctionId>
      ImportedFunctionTemplateIds: Set<FunctionId>
      ImportedOpaqueBodyIds: Set<FunctionId>
      OpaqueAccessRows: Map<FunctionId, MirOpaqueAccess>
      FieldProjectionFunctionIds: Map<FunctionId, Set<TypeId * FieldId>>
      OpaqueOwnerRows: Map<FunctionId, TypeId>
      OpaqueOwnedTypes: Set<TypeId>
      SealedTypes: Set<TypeId>
      SealedOwnedTypes: Set<TypeId>
      // Provenance reads original body applications, excluding materialized rows.
      ProvenanceTypeApplications: Map<TypeId, MirTypeApplication>
      ExactConversionFunctions: Set<FunctionId>
      // Derived on the first function that reaches the boundary solver, then shared.
      BoundaryLoans: Lazy<BoundaryLoanProgram>
      BorrowReads: MirReadLog }
// One simulation owns this mutable block state. Instructions publish their complete
// next triple in source order; the terminator reads that triple and emits edge facts.
type private MirBlockState =
    { mutable Assigned: Set<LocalId>
      mutable Available: Set<LocalId>
      mutable Facts: Set<MirValue * CaseId>
      MaterializedInvokes: HashSet<BlockId * bool> }

module internal MirFlowVerification =
    open MirFacts
    open MirMaterialization
    open MirBorrow
    open MirValueVerification

    // Immutable catalogs actually consumed below this boundary. Body-free headers
    // preserve both ordered first-row and effective last-row lookup meanings. Source
    // metadata remains freshly authenticated by the coordinator before any root hit.
    type private FlowEnvironment =
        { Builtins: BuiltinTypes
          Phase: MirPhase
          AuthenticatedTypes: Map<AuthenticatedTypeIdentity, TypeId>
          AuthenticatedProtocols: Map<AuthenticatedProtocolIdentity, InterfaceId>
          OptionRoles: Map<TypeId, OptionSemanticRoles>
          Definitions: Map<TypeId, MirTypeDefinition>
          FixedArrays: Map<TypeId, MirFixedArray>
          Constructors: Map<TypeId, MirTypeConstructor>
          Applications: Map<TypeId, MirTypeApplication>
          Conformances: MirConformance list
          Interfaces: MirInterface list
          Imports: Map<FunctionId, MirImportedFunction>
          FunctionApplications: Map<FunctionId, MirFunctionApplication>
          RawFunctionApplications: MirFunctionApplication list
          FunctionTemplates: MirFunctionTemplate list
          ErasedInterfaces: MirErasedInterface list
          TypeParameters: Set<TypeId>
          ValidTypes: Set<TypeId>
          Fields: Map<FieldId, TypeId * TypeId>
          Signatures: Map<FunctionId, PassingMode list * TypeId list * TypeId * TypeId option>
          RawHeaders: MirFunction list
          EffectiveHeaders: MirFunction list
          FunctionHeaders: Map<FunctionId, MirFunction>
          Calls: MirCallFacts
          BoundaryTypes: MirBoundaryTypeFacts
          OpaqueTypes: Map<TypeId, TypeId>
          InterfaceMethods: Map<FunctionId, InterfaceId * MirInterface * MirInterfaceMethod>
          UnavailableRelations: Set<FunctionId>
          Cases: Map<CaseId, TypeId * MirCaseDefinition>
          CompilerPrimitives: Map<FunctionId, CompilerPrimitive option>
          ConcurrencyPrimitives: Map<FunctionId, ConcurrencyPrimitive option>
          ConcurrencySignatures: Map<FunctionId, PassingMode list * TypeId list * TypeId * TypeId option>
          OpaqueInterfaces: Map<TypeId, InterfaceId>
          GenericParameters: Set<TypeId>
          UnresolvedSnapshots: Set<TypeId>
          StorageReachable: Set<TypeId>
          Executions: Map<FunctionId, ExecutionKind>
          Retirement: MirRetirementFacts
          ExactCleanupOwners: Set<TypeId>
          AllocatorConstraints: Set<TypeId>
          TypeTemplates: Map<TypeId, MirTypeTemplate>
          ImportedFunctions: Set<FunctionId>
          ImportedTemplates: Set<FunctionId>
          ImportedOpaqueBodies: Set<FunctionId>
          OpaqueAccess: Map<FunctionId, MirOpaqueAccess>
          FieldProjections: Map<FunctionId, Set<TypeId * FieldId>>
          OpaqueOwners: Map<FunctionId, TypeId>
          OpaqueOwnedTypes: Set<TypeId>
          SealedTypes: Set<TypeId>
          SealedOwnedTypes: Set<TypeId>
          ProvenanceApplications: Map<TypeId, MirTypeApplication>
          ConversionFunctions: Set<FunctionId>
          Specializations: MirSpecializationSelection list }

    let private flowEnvironment (context: MirFunctionVerificationFacts) =
        let types = context.Types
        let body = types.Body
        let header (function': MirFunction) = { function' with Blocks = [] }

        { Builtins = types.Builtins
          Phase = types.ExpectedPhase
          AuthenticatedTypes = body.AuthenticatedTypes
          AuthenticatedProtocols = body.AuthenticatedProtocols
          OptionRoles = body.OptionRoles
          Definitions = types.Definitions
          FixedArrays = types.FixedArrays
          Constructors = types.Constructors
          Applications = types.TypeApplications
          Conformances = body.Conformances
          Interfaces = body.Interfaces
          Imports = types.Imports
          FunctionApplications = types.FunctionApplications
          RawFunctionApplications = body.FunctionApplications
          FunctionTemplates =
            body.FunctionTemplates
            |> List.map (fun template ->
                { template with
                    Function = header template.Function })
          ErasedInterfaces = body.ErasedInterfaces
          TypeParameters = MirFacts.typeParameters body
          ValidTypes = types.ValidTypes
          Fields = types.Fields
          Signatures = types.Signatures
          RawHeaders = body.Functions |> List.map header
          EffectiveHeaders = types.EffectiveFunctions |> List.map header
          FunctionHeaders = types.Functions |> Map.map (fun _ function' -> header function')
          Calls = context.Calls
          BoundaryTypes = context.BoundaryTypes
          OpaqueTypes = context.Dispatch.OpaqueTypes
          InterfaceMethods = context.Dispatch.InterfaceMethods
          UnavailableRelations = context.Dispatch.UnavailableRelations
          Cases = context.Cases
          CompilerPrimitives = context.CompilerPrimitives
          ConcurrencyPrimitives = context.ConcurrencyPrimitives
          ConcurrencySignatures = context.ConcurrencySignatures
          OpaqueInterfaces = context.OpaqueInterfaces
          GenericParameters = context.GenericParameterTypes
          UnresolvedSnapshots = context.UnresolvedSnapshotTypes
          StorageReachable = context.StorageReachableTypes
          Executions = context.ExecutionByFunction
          Retirement = context.Retirement
          ExactCleanupOwners = context.ExactCleanupOwners
          AllocatorConstraints = context.AllocatorConstrainedTypes
          TypeTemplates = context.TypeTemplates
          ImportedFunctions = context.ImportedFunctionIds
          ImportedTemplates = context.ImportedFunctionTemplateIds
          ImportedOpaqueBodies = context.ImportedOpaqueBodyIds
          OpaqueAccess = context.OpaqueAccessRows
          FieldProjections = context.FieldProjectionFunctionIds
          OpaqueOwners = context.OpaqueOwnerRows
          OpaqueOwnedTypes = context.OpaqueOwnedTypes
          SealedTypes = context.SealedTypes
          SealedOwnedTypes = context.SealedOwnedTypes
          ProvenanceApplications = context.ProvenanceTypeApplications
          ConversionFunctions = context.ExactConversionFunctions
          Specializations = body.SpecializationSelections }

    let private canonicalDisjointPredicates
        (builtins: BuiltinTypes)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (left: MirValue)
        (right: MirValue)
        =
        match Map.tryFind right.Type fixedArrays with
        | Some { ElementTypeId = indexType
                 Length = KnownExtent length } when indexType = builtins.USize ->
            let index position =
                { Kind =
                    MirBinary(
                        right,
                        MirFixedArrayIndex,
                        { Kind = MirUnsignedConstant(uint64 position)
                          Type = builtins.USize }
                    )
                  Type = builtins.USize }

            let count =
                { Kind = MirUnary(MirMutableSpanCount, left)
                  Type = builtins.USize }

            let indices =
                if length = 0UL then
                    []
                else
                    [ 0UL .. length - 1UL ] |> List.map index

            let conjunction values =
                values
                |> List.fold
                    (fun left right ->
                        { Kind = MirBinary(left, MirAnd, right)
                          Type = builtins.Bool })
                    { Kind = MirBooleanConstant true
                      Type = builtins.Bool }

            let bounds =
                indices
                |> List.map (fun index ->
                    { Kind = MirBinary(index, MirLess, count)
                      Type = builtins.Bool })

            let distinct =
                [ for first in 0 .. indices.Length - 1 do
                      for second in first + 1 .. indices.Length - 1 do
                          yield
                              { Kind = MirBinary(indices[first], MirNotEqual, indices[second])
                                Type = builtins.Bool } ]

            Some(conjunction bounds, conjunction distinct)
        | _ -> None

    let dedicatedEdge (facts: MirFunctionFacts) predecessor successor =
        Map.tryFind successor facts.Predecessors = Some(Set.singleton predecessor)

    let dedicatedEdges (facts: MirFunctionFacts) predecessor success failure =
        success <> failure
        && dedicatedEdge facts predecessor success
        && dedicatedEdge facts predecessor failure

    let dedicatedPanicEdges (facts: MirFunctionFacts) predecessor success failure panic =
        success <> failure
        && success <> panic
        && failure <> panic
        && dedicatedEdge facts predecessor success
        && dedicatedEdge facts predecessor failure
        && dedicatedEdge facts predecessor panic

    let createState problem =
        { Incoming = Dictionary()
          Outgoing = Dictionary()
          Queue = Queue()
          Reached = HashSet()
          Problem = problem
          Rule = None }

    // Every problem write goes through these two, so `Rule` always classifies the current
    // `Problem`. As in the boundary check, a user-caused rule dominates an invariant
    // problem recorded before or after it.
    let setProblem (state: MirFlowState) problem =
        if state.Rule.IsNone then
            state.Problem <- problem

    let setRuleProblem (state: MirFlowState) rule problem =
        state.Problem <- Some problem
        state.Rule <- Some rule

    // From the Primitive phase on, the availability of every local that owns storage (a
    // Box, List or owned array, or an aggregate holding one) must agree exactly at a
    // join: the primitive transform's reclaim insertion, the one StorageReclaim owner,
    // reclaims an owner on the goto or branch edge where a join drops it, and this
    // check is its tripwire (`storageOwner` is None before that phase). A borrowed
    // pattern local (a binding out of a borrowed scrutinee,
    // MirCleanupVerification.borrowedOwnershipLocals) owns nothing the transform could
    // reclaim, so `storageOwner` excludes it, as the exit check does. Other ownership,
    // assignment and case facts intersect; enqueue only a new or changed incoming state.
    let mergeIncoming
        (state: MirFlowState)
        (storageOwner: (LocalId -> bool) option)
        target
        (assigned, available, facts)
        =
        let disagrees known available =
            match storageOwner with
            | None -> false
            | Some owns -> Set.filter owns known <> Set.filter owns available

        match state.Incoming.TryGetValue target with
        | true, (knownAssigned, knownAvailable, knownFacts) ->
            if disagrees knownAvailable available then
                setProblem state
                <| Some "MIR043 storage ownership differs across control-flow join"
            else
                let next =
                    Set.intersect knownAssigned assigned,
                    Set.intersect knownAvailable available,
                    Set.intersect knownFacts facts

                if next <> (knownAssigned, knownAvailable, knownFacts) then
                    state.Incoming[target] <- next
                    state.Queue.Enqueue target
        | _ ->
            state.Incoming.Add(target, (assigned, available, facts))
            state.Queue.Enqueue target

    let private isCopy (context: MirOwnershipFacts) typeId = context.Copy typeId

    // Call arguments are checked for overlap before retirement, then evaluated in
    // source order. Only the owning local (or sole non-Copy field) may be retired;
    // Copy values leave availability unchanged. The lent places of one call meet the one
    // argument rule (ArgumentAuthority) as an invariant after every transformation; MIR066
    // (BorrowArguments) reports the same rule, with every fact, as SEM125 first. Without
    // passing facts a Copy Look argument is a Copy read, which conflicts no more often
    // than the shared borrow MIR066 may give it.
    let callAuthority (context: MirOwnershipFacts) (arguments: MirValue list) =
        let rec place projections (value: MirValue) =
            match value.Kind with
            | MirLoadLocal local ->
                Some
                    { Root = local
                      Projections = projections }
            | MirField(receiver, field) -> place (FieldProjection field :: projections) receiver
            | MirUnary(MirViewRead, receiver) -> place projections receiver
            | MirErasedPack(_, _, packed) -> place projections packed
            | _ -> None

        let writeToken = MirParameterPassing.writeToken context.Definitions

        arguments
        |> List.indexed
        |> List.choose (fun (index, argument) ->
            match argument.Kind with
            | MirPass(_, mode, retires, _, passed) ->
                place [] passed
                |> Option.map (fun place ->
                    { Place = place
                      Authority = BorrowArguments.lentAuthority writeToken (isCopy context) false mode retires passed
                      Created = false
                      Carried = false
                      Transient = false
                      Argument = index })
            | _ -> None)
        |> ArgumentAuthority.firstConflict Relations.placeOverlaps
        |> Option.map (fun _ -> "MIR033 conflicting call authority")

    let singleFieldRoot (context: MirOwnershipFacts) (value: MirValue) =
        MirFacts.singleFieldRoot context.Definitions (isCopy context) value

    let retireOwnedLocal (context: MirOwnershipFacts) available local =
        let typeId = context.LocalTypes[local]

        if context.BorrowedLocals.Contains local && not (isCopy context typeId) then
            Error "MIR032 borrowed non-Copy parameter cannot transfer ownership"
        else
            Ok(Set.remove local available)

    let rec ownershipArguments (context: MirOwnershipFacts) (available: Set<LocalId>) (values: MirValue list) =
        match callAuthority context values with
        | Some problem -> Error problem
        | None ->
            values
            |> List.fold
                (fun state (argument: MirValue) ->
                    state
                    |> Result.bind (fun available ->
                        match argument.Kind with
                        | MirPass(_, mode, retires, _, passed) ->
                            ownership context available passed
                            |> Result.bind (fun available ->
                                let retiringOwner =
                                    match passed.Kind with
                                    | MirLoadLocal local -> Some local
                                    | _ -> singleFieldRoot context passed

                                match mode, retires, passed.Kind, retiringOwner with
                                | Take, true, _, Some local -> retireOwnedLocal context available local
                                // A non-retiring Take of a Copy value copies it: a read.
                                | Take, false, _, _ when isCopy context passed.Type -> Ok available
                                | Take, false, MirLoadLocal _, _ when not (isCopy context passed.Type) ->
                                    Error "MIR032 implicit Take requires Copy"
                                | Take, _, MirField _, _ -> Error "MIR032 field Take requires place analysis"
                                | Take, true, _, _ -> Error "MIR032 retiring Take requires a local"
                                | Look, true, _, _
                                | Change, true, _, _ -> Error "MIR032 non-Take argument retires"
                                | _ -> Ok available)
                        | _ -> Error "MIR032 call argument has no passing form"))
                (Ok available)

    and ownership (context: MirOwnershipFacts) (available: Set<LocalId>) (value: MirValue) =
        let fold state (values: MirValue list) =
            values
            |> List.fold
                (fun state value -> state |> Result.bind (fun available -> ownership context available value))
                state

        match value.Kind with
        | MirLoadLocal local when available.Contains local -> Ok available
        | MirLoadLocal local ->
            let typeName =
                Map.tryFind value.Type context.Definitions
                |> Option.map _.Name
                |> Option.defaultValue (string (TypeId.value value.Type))

            Error
                $"MIR032 use of retired local {LocalId.value local} ({typeName}) in function {FunctionId.value context.Function.FunctionId}"
        | MirTransfer(retires, _, transferred) ->
            ownership context available transferred
            |> Result.bind (fun available ->
                match retires, transferred.Kind with
                | true, MirLoadLocal local -> retireOwnedLocal context available local
                | true, MirCasePayload _ -> Ok available
                | true, _ ->
                    singleFieldRoot context transferred
                    |> Option.map (retireOwnedLocal context available)
                    |> Option.defaultValue (Error "MIR032 invalid storage transfer")
                | false, _ -> Ok available)
        | MirOpaquePack(_, transferred) -> ownership context available transferred
        | MirErasedPack(_, _, transferred) -> ownership context available transferred
        | MirCall(_, values)
        | MirInterfaceCall(_, _, _, values, _) -> ownershipArguments context available values
        | MirStructuredCallbackScope(_, values) -> values |> fold (Ok available)
        | MirCallableCall(callable, values) -> ownershipArguments context available (callable :: values)
        | MirClosedThunk(_, captures, _, _, _) -> ownershipArguments context available (captures |> List.map snd)
        | MirInvokeSuccess _
        | MirInvokeFailure _ -> Ok available
        | MirUnary(MirOwnedArrayFromList, operand) -> ownershipArguments context available [ operand ]
        | MirPass _ -> Error "MIR032 passing form outside call"
        | MirUnary(_, operand)
        | MirAwait operand
        | MirField(operand, _)
        | MirCaseTest(operand, _)
        | MirCasePayload(operand, _, _, _) -> ownership context available operand
        | MirBinary(left, MirListAddReserved, right) ->
            ownership context available left
            |> Result.bind (fun available -> ownershipArguments context available [ right ])
        | MirBinary(left, (MirScopeSpawn _ | MirStructuredChildStart _), { Kind = MirClosedThunk(_, captures, _, _, _) }) ->
            ownership context available left
            |> Result.bind (fun available -> ownershipArguments context available (captures |> List.map snd))
        | MirBinary(left, _, right) ->
            ownership context available left
            |> Result.bind (fun available -> ownership context available right)
        | MirProduct(_, values) -> values |> List.map snd |> fold (Ok available)
        | MirFixedArrayValue values -> values |> fold (Ok available)
        | MirFixedArrayRepeat(value, _) -> ownership context available value
        | MirSumCase(_, _, values) -> values |> fold (Ok available)
        | _ -> Ok available


    // Implicit result handoff consumes true owners. A borrowed write-token local
    // forwards the referent loan like a field projection; borrow/relation admission
    // independently checks its backing and authority. Explicit retiring transfers
    // still pass through ownership above and reject borrowed descriptors.
    let private outgoingOwnership (context: MirOwnershipFacts) available (value: MirValue) =
        ownership context available value
        |> Result.bind (fun nextAvailable ->
            match value.Kind with
            | MirLoadLocal local
            | MirTransfer(false, None, { Kind = MirLoadLocal local }) when
                context.BorrowedLocals.Contains local
                && MirParameterPassing.writeToken context.Definitions value.Type
                ->
                Ok nextAvailable
            | MirLoadLocal local
            | MirTransfer(false, None, { Kind = MirLoadLocal local }) -> retireOwnedLocal context nextAvailable local
            | _ -> Ok nextAvailable)

    // The verification of a body whose values are all present (MirValueVerification.malformedFunction).
    let private verifyWellFormed checkWork (context: MirFunctionVerificationFacts) (function': MirFunction) =
        let typeFacts = context.Types
        let callFacts = context.Calls
        let builtins = typeFacts.Builtins
        let body = typeFacts.Body
        let expectedPhase = typeFacts.ExpectedPhase
        // Evidence is frozen by the coordinator from original templates or exact
        // generated application witnesses; ordinary/concrete bodies receive none.
        let constantParameters =
            context.ConstantParametersByBody
            |> Map.tryFind (function'.FunctionId, function'.BodyId)
            |> Option.defaultValue Map.empty

        let typeDefinitions = typeFacts.Definitions
        let fixedArrays = typeFacts.FixedArrays
        let typeApplications = typeFacts.TypeApplications
        let functionsById = typeFacts.Functions
        let importedFunctionsById = typeFacts.Imports
        let functionApplicationsById = typeFacts.FunctionApplications
        let validTypes = typeFacts.ValidTypes
        let fields = typeFacts.Fields
        let signatures = typeFacts.Signatures
        let functionRoles = callFacts.FunctionRoles
        let panicFunctions = callFacts.PanicFunctions
        let panicInterfaceMethods = callFacts.PanicInterfaceMethods
        let nonPanicSignatures = callFacts.NonPanicSignatures
        let boundaryTypes = context.BoundaryTypes
        let substitutionCatalog = context.Dispatch.Substitution

        let substituteType =
            MirMaterialization.substituteWithCatalog checkWork substitutionCatalog

        let neverType = Map.tryFind NeverType body.AuthenticatedTypes

        let interfaceFailure method' contract =
            specializedInterfaceFailure neverType method' contract

        let crossingState = context.Crossing
        let cases = context.Cases
        let compilerPrimitives = context.CompilerPrimitives
        let concurrencyPrimitives = context.ConcurrencyPrimitives
        let concurrencySignatures = context.ConcurrencySignatures
        let opaqueTypes = context.Dispatch.OpaqueTypes
        let opaqueInterfaces = context.OpaqueInterfaces
        let interfaceMethods = context.Dispatch.InterfaceMethods
        let genericParameterTypes = context.GenericParameterTypes
        let unresolvedSnapshotTypes = context.UnresolvedSnapshotTypes
        let storageReachableTypes = context.StorageReachableTypes
        let protectedOwnersByFunction = context.ProtectedOwnersByFunction
        let exactCleanupOwners = context.ExactCleanupOwners
        let retirementCopy = typeFacts.Copy.Bound
        let replaceLocalRoot = MirCleanupVerification.replaceLocalRoot
        let projectionPath = MirCleanupVerification.projectionPath context.Retirement

        let caseHasOnlyCopyFields =
            MirCleanupVerification.caseHasOnlyCopyFields context.Retirement retirementCopy

        let exactRetirementCover =
            MirCleanupVerification.exactRetirementCover context.Retirement retirementCopy

        let aggregateRetirementShape =
            MirCleanupVerification.aggregateRetirementShape context.Retirement

        let validTransferValue =
            MirCleanupVerification.validTransferValue
                (fun typeId ->
                    Map.tryFind typeId fixedArrays
                    |> Option.bind (fun array -> ConstantExtent.tryValue array.Length))
                (MirCleanupVerification.rawOwnerConstituent typeDefinitions retirementCopy)

        let cleanupFunctionSafe = MirFacts.cleanupFunctionSafe typeFacts callFacts
        let exactConformance = MirFacts.exactConformance typeFacts

        let validStorageDischarge (payloadType: TypeId) (discharge: MirValue) =
            let discharge =
                match discharge.Kind with
                | MirPass(_, _, _, _, passed) -> passed
                | _ -> discharge

            match discharge.Kind with
            | MirUnsignedConstant 0UL when not (typeFacts.RequiresCleanup payloadType) -> true
            | _ ->
                validDischargeAddress
                    builtins
                    body.AuthenticatedProtocols
                    interfaceMethods
                    body.Conformances
                    body.Interfaces
                    functionApplicationsById
                    signatures
                    body.SpecializationSelections
                    (fun target -> cleanupFunctionSafe Set.empty target)
                    payloadType
                    discharge

        let invalidConcreteInterfaceTarget =
            MirContracts.invalidConcreteInterfaceTarget checkWork context.Dispatch

        let importedCleanup = MirFacts.importedCleanup builtins importedFunctionsById

        let isMustDrop = typeFacts.RequiresCleanup

        // Backed owners reclaim their payload through the storage-owner path.
        // A payload may still require Discharge, but that does not require a
        // separate MIR cleanup-stack registration for the owner itself.
        let isStorageOwner typeId =
            MirFacts.boundaryDefinition boundaryTypes typeId
            |> Option.exists (fun definition ->
                match definition.Kind with
                | MirBox _
                | MirList _
                | MirOwnedArray _ -> true
                | _ -> false)

        let requiresRegisteredCleanup typeId =
            isMustDrop typeId && not (isStorageOwner typeId)

        // A Box storage reclaim and the last Shared release discharge their payload by the
        // backend's owned-value discharge: a type with an exact cleanup runs it; otherwise its
        // stored members (fields, cases, fixed-array elements, a Box or opaque payload) are
        // discharged in turn. A List or OwnedArray payload is discharged by the discharge its
        // creation proved, and a nested Shared or Weak by its release. The walk loses an
        // obligation exactly when it reaches a MustDrop root without an exact cleanup: that
        // owner must be consumed explicitly, and no discharge can do it (WC-09). Exactness is
        // the set of cleanup functions present in MIR, which the backend's cleanup targets
        // share; a generic owner's cleanup that nothing else specializes is absent, so it
        // fails closed here too. Storage owners discharge their payload recursively;
        // reclaiming their backing does not satisfy an unhandled MustDrop root.
        // One walk judges each reachable type once, so a recursive back edge or a shared
        // descendant adds nothing (RS1, Step 5) and the walk is linear.
        let dischargeLosesObligation root =
            let discharged typeId =
                if exactCleanupOwners.Contains typeId then
                    Some []
                else
                    match Map.tryFind typeId fixedArrays with
                    | Some array -> Some [ array.ElementTypeId ]
                    | None ->
                        match Map.tryFind typeId typeDefinitions with
                        | None -> Some []
                        | Some definition ->
                            match definition.Kind with
                            | MirBox payload -> Some [ payload ]
                            | MirOpaque _ when definition.MustDropRoot -> None
                            | MirOpaque representation -> Some [ representation ]
                            | MirList _
                            | MirOwnedArray _
                            | MirShared _
                            | MirWeak _
                            | MirErasedInterface _
                            | MirCallable _
                            | MirSmallList _
                            | MirSmallListIterator _ -> Some []
                            | _ when definition.MustDropRoot -> None
                            | _ ->
                                Some(
                                    definition.Fields @ (definition.Cases |> List.collect _.Fields)
                                    |> List.map _.Type
                                )

            isMustDrop root && not (GraphComponents.allReachable discharged root)

        let ownsStorage typeId = storageReachableTypes.Contains typeId

        // The MIR reading of the binder's retire rule (canImplicitlyRetire): an old
        // value may be overwritten in place when it is Copy, or carries no MustDrop
        // obligation and reaches no reference count or erased owner, whose release is
        // not a storage reclaim. Storage owners, unmarked callables included (CE1), are
        // reclaimed at the store (the adjacent MirStorageReclaim checked below).
        // An overwrite's Copy proof is the checked context's own (a template's `T: Copy`
        // bound holds in every instantiation); so is a Take owner's on a failure edge, the
        // bound its published disposition rows are derived under (IE-04).
        let contextualCopy = typeFacts.Copy.Bound

        // Each reachable type is judged once (GraphComponents.allReachable): a recursive back
        // edge adds nothing, so a storage-recursive type is retirable exactly when its
        // finite member set is (RS1, Step 5).
        let retirable typeId =
            typeId
            |> GraphComponents.allReachable (fun typeId ->
                if contextualCopy typeId then
                    Some []
                elif isMustDrop typeId then
                    None
                else
                    match Map.tryFind typeId fixedArrays with
                    | Some array -> Some [ array.ElementTypeId ]
                    | None ->
                        match Map.tryFind typeId typeDefinitions with
                        | None -> None
                        | Some definition ->
                            match definition.Kind with
                            // An unmarked callable is retired by its storage reclaim (CE1); a
                            // `must_drop` one is MustDrop above.
                            | MirCallable _ -> Some []
                            | MirShared _
                            | MirWeak _
                            | MirErasedInterface _ -> None
                            | MirBox payload
                            | MirList payload
                            | MirOwnedArray payload
                            | MirOpaque payload
                            | MirSmallList(payload, _, _)
                            | MirSmallListIterator payload -> Some [ payload ]
                            | _ ->
                                Some(
                                    definition.Fields @ (definition.Cases |> List.collect _.Fields)
                                    |> List.map _.Type
                                ))

        let validIntrinsicCleanup = MirFacts.validIntrinsicCleanup typeDefinitions

        let isAllocatorImplementation =
            MirFacts.isAllocatorImplementation builtins context.AllocatorConstrainedTypes boundaryTypes

        let validResultApplication =
            MirFacts.validResultApplication body typeApplications context.TypeTemplates

        let parameterLocals = function'.Parameters |> List.map _.LocalId |> Set.ofList

        let functionCarriers =
            callFacts.FunctionCarriers
            |> Map.tryFind function'.FunctionId
            |> Option.defaultValue Set.empty

        let protectedOwners blockId =
            protectedOwnersByFunction
            |> Map.tryFind function'.FunctionId
            |> Option.map fst
            |> Option.bind (Map.tryFind blockId)
            |> Option.defaultValue Set.empty

        let dischargedOwners blockId instructionIndex =
            protectedOwnersByFunction
            |> Map.tryFind function'.FunctionId
            |> Option.map snd
            |> Option.bind (Map.tryFind (blockId, instructionIndex))
            |> Option.defaultValue Set.empty

        let values =
            function'.Blocks
            |> List.collect (fun block ->
                (block.Instructions |> List.collect MirInstruction.values)
                @ MirTerminator.blockValues block.Terminator)

        let hasAwait = values |> List.exists MirAsync.containsAwait

        let suspendPoints =
            function'.Blocks
            |> List.collect (fun block ->
                block.Instructions
                |> List.choose (function
                    | MirSuspendPoint(point, _, locals, _, _, _) -> Some(point, locals)
                    | _ -> None))

        let validAsyncPhase =
            (expectedPhase = SemanticGeneric
             || expectedPhase = Instantiated
             || function'.Execution <> Selectable)
            && (expectedPhase = SemanticGeneric
                || expectedPhase = Instantiated
                || expectedPhase = Specialized
                || not hasAwait)
            && ((expectedPhase = Primitive || expectedPhase = CodegenReady)
                || suspendPoints.IsEmpty)
            && (if
                    expectedPhase <> SemanticGeneric
                    && expectedPhase <> Instantiated
                    && function'.Execution = Direct
                then
                    not hasAwait && suspendPoints.IsEmpty
                else
                    true)
            && MirAsync.frameValid typeFacts.ClosureEnvironments typeFacts.PlannedUses expectedPhase function'

        let borrowedStorageParameters =
            function'.Parameters
            |> List.choose (fun parameter ->
                if parameter.Mode = Take then
                    None
                else
                    Some parameter.LocalId)
            |> Set.ofList

        let provenanceTypes =
            (function'.Parameters
             |> List.map (fun parameter -> parameter.LocalId, parameter.Type))
            @ (function'.Blocks
               |> List.collect (fun block ->
                   block.Instructions
                   |> List.choose (function
                       | MirDeclareLocal(local, _, typeId) -> Some(local, typeId)
                       | _ -> None)))
            |> Map.ofList

        let rec containsLoad (value: MirValue) =
            let any values = values |> List.exists containsLoad

            match value.Kind with
            | MirLoadLocal local -> Map.tryFind local provenanceTypes |> Option.exists (isMustDrop)
            | MirCall(_, values)
            | MirInterfaceCall(_, _, _, values, _)
            | MirSumCase(_, _, values) -> any values
            | MirPass(_, _, _, _, value)
            | MirUnary(_, value)
            | MirField(value, _)
            | MirCaseTest(value, _)
            | MirCasePayload(value, _, _, _) -> containsLoad value
            | MirBinary(left, _, right) -> containsLoad left || containsLoad right
            | MirProduct(_, fields) -> fields |> List.exists (snd >> containsLoad)
            | MirFixedArrayValue values -> values |> List.exists containsLoad
            | MirFixedArrayRepeat(value, _) -> containsLoad value
            | _ -> false

        let validOwnedLocal local typeId =
            let stores =
                function'.Blocks
                |> List.collect (fun block ->
                    block.Instructions
                    |> List.choose (fun instruction ->
                        match instruction with
                        | MirSnapshotLocal(stored, value)
                        | (MirInitializeLocal(stored, value) | MirStoreLocal(stored, value)) when stored = local ->
                            Some value
                        | _ -> None))

            not stores.IsEmpty && stores |> List.forall (fun value -> value.Type = typeId)

        let validProvenanceInstruction (block: MirBlock) index instruction =
            match instruction with
            | MirDeclareLocal(local, false, typeId) when
                requiresRegisteredCleanup typeId && validOwnedLocal local typeId
                ->
                true
            | MirDeclareLocal(local, mutable', typeId) when requiresRegisteredCleanup typeId ->
                match
                    block.Instructions |> List.tryItem (index + 1), block.Instructions |> List.tryItem (index + 2)
                with
                | Some((MirInitializeLocal(stored, value) | MirStoreLocal(stored, value))),
                  Some(MirRegisterCleanup(_, MirStaticCleanup(owner, ownerType, _)))
                | Some((MirInitializeLocal(stored, value) | MirStoreLocal(stored, value))),
                  Some(MirRegisterCleanup(_, MirIntrinsicCleanup(owner, ownerType, _)))
                | Some((MirInitializeLocal(stored, value) | MirStoreLocal(stored, value))),
                  Some(MirRegisterCleanup(_, MirCallableCleanup(owner, ownerType))) ->
                    stored = local
                    && owner = local
                    && ownerType = typeId
                    && value.Type = typeId
                    && (not (containsLoad value)
                        || match value.Kind with
                           | MirCall _
                           | MirInterfaceCall _ -> validTransferValue true value
                           | MirUnary(MirListIntoIter, { Kind = MirTransfer(true, _, _) })
                           | MirUnary(MirSmallListIntoIter, { Kind = MirTransfer(true, _, _) })
                           | MirUnary(MirBoxIntoInner, { Kind = MirTransfer(true, _, _) })
                           | MirUnary(MirFailureSetCast, { Kind = MirTransfer(true, _, _) })
                           | MirUnary(MirSharedRetain, _)
                           | MirUnary(MirSharedDowngrade, _)
                           | MirUnary(MirWeakUpgrade, _)
                           | MirUnary(MirOwnedArrayFromList,
                                      { Kind = MirPass(_, Take, true, _, { Kind = MirLoadLocal _ }) }) -> true
                           | _ -> false)
                | Some((MirInitializeLocal(stored, value) | MirStoreLocal(stored, value))), _ ->
                    not mutable'
                    && stored = local
                    && value.Type = typeId
                    && validTransferValue true value
                    && (block.Instructions
                        |> List.skip (index + 2)
                        |> List.forall (function
                            | MirRunCleanups _ -> true
                            | _ -> false))
                    && (match block.Terminator with
                        | Some(MirReturn { Kind = MirLoadLocal returned }) -> returned = local
                        | _ -> false)
                | _ -> false
            | MirDeclareLocal(_, _, typeId) when requiresRegisteredCleanup typeId -> false
            | _ -> true

        let validMustDropProvenance =
            expectedPhase = Primitive
            || expectedPhase = CodegenReady
            || (function'.Blocks
                |> List.forall (fun block ->
                    block.Instructions
                    |> List.indexed
                    |> List.forall (fun (index, instruction) -> validProvenanceInstruction block index instruction)))

        let rawProvenance =
            Provenance.verify
                builtins
                typeDefinitions
                context.ProvenanceTypeApplications
                importedFunctionsById
                context.ExactConversionFunctions
                (fst (context.StructureFor function').SourceObservations.Value)
                function'

        if not validAsyncPhase then
            Error(InvariantViolation "MIR051 invalid async phase metadata")
        elif rawProvenance |> Result.isError then
            rawProvenance
        elif
            not validMustDropProvenance
            || parameterLocals.Count <> function'.Parameters.Length
            || (function'.Parameters
                |> List.exists (fun parameter ->
                    not (validTypes.Contains parameter.Type)
                    || (parameter.Role <> Ordinary && parameter.Mode <> Look)
                    || (parameter.Type = builtins.Allocator
                        && (parameter.Role = UsingCapability || parameter.Mode <> Look))))
        then
            Error(InvariantViolation "MIR025 invalid parameters")
        elif
            not (validTypes.Contains function'.ResultType)
            || function'.ResultType = builtins.Allocator
        then
            Error(InvariantViolation "MIR010 invalid result type")
        elif
            function'.IsCleanup
            && (function'.OwnerTypeId.IsNone
                || function'.Parameters.Length <> 1
                || function'.Parameters.Head.Mode <> Take
                || function'.Parameters.Head.Type <> function'.OwnerTypeId.Value
                || function'.ResultType <> builtins.Unit
                || function'.FailureType.IsSome)
        then
            Error(InvariantViolation "MIR053 invalid cleanup function")
        elif function'.IsCleanup && not (cleanupFunctionSafe Set.empty function'.FunctionId) then
            Error(InvariantViolation "MIR054 effectful cleanup function")
        elif
            function'.FailureType
            |> Option.exists (fun typeId ->
                not (validTypes.Contains typeId)
                || typeId = builtins.Allocator
                || (Map.tryFind typeId typeDefinitions
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | MirBox _
                        | MirList _ -> true
                        | _ -> false)))
        then
            Error(InvariantViolation "MIR036 invalid failure type")
        elif function'.Blocks.IsEmpty then
            Error(InvariantViolation "MIR011 function has no basic block")
        else
            let structure = context.StructureFor function'
            let ids = structure.BlockIds
            let declarations = structure.Declarations
            let localEntries = structure.LocalEntries
            let locals = structure.LocalTypes
            let mutableLocals = structure.MutableLocals

            let borrowedPatternLocals =
                MirCleanupVerification.borrowedOwnershipLocals
                    expectedPhase
                    genericParameterTypes
                    typeFacts.Copy.Bound
                    context.Retirement
                    function'

            let scratchLocals = structure.ScratchLocals

            if
                ids.Count <> function'.Blocks.Length
                || locals.Count <> localEntries.Length
                || (declarations
                    |> List.exists (fun (local, _, type') ->
                        not (validTypes.Contains type')
                        || (type' = builtins.Allocator && not (scratchLocals.Contains local))))
            then
                InvariantViolation
                    $"MIR012 invalid block/local identity blocks={ids.Count}/{function'.Blocks.Length}; locals={locals.Count}/{localEntries.Length}; invalidDeclarations={declarations
                                                                                                                                                                          |> List.filter (fun (local, _, type') ->
                                                                                                                                                                              not (validTypes.Contains type')
                                                                                                                                                                              || (type' = builtins.Allocator && not (scratchLocals.Contains local)))}"
                |> Error
            else
                let canonicalDisjointFunctionId =
                    if body.CanonicalDisjointFunctionIds.Contains function'.FunctionId then
                        Some function'.FunctionId
                    else
                        None

                let boundaryProblem, boundaryWitnesses =
                    verifyBoundaryLoansObserved
                        checkWork
                        context.BorrowReads.Contract
                        context.BorrowReads.Body
                        context.BoundaryLoans.Value
                        canonicalDisjointFunctionId
                        mutableLocals
                        function'

                let flowState = createState boundaryProblem

                let blocks = structure.BlocksById
                let storageActivations = structure.StorageActivations.Value

                let rec validCleanupValue (value: MirValue) =
                    (IntegerConversion.isPrimitiveScalar builtins value.Type
                     || FloatOperation.isFloat builtins value.Type
                     || value.Type = builtins.Bool)
                    && (match value.Kind with
                        | MirFloatConstant _
                        | MirInt32Constant _
                        | MirInt64Constant _
                        | MirUnsignedConstant _
                        | MirBooleanConstant _
                        | MirLoadLocal _ -> true
                        | _ -> false)

                // An expanded intrinsic cleanup retires a plain owner by its transfer; a storage
                // owner stays live and the MirStorageReclaim that follows retires it
                // (MirTransforms.expandDefers).
                // A callable `use` cleanup (MirTransforms) discharges a Take callable's
                // environment; on a Panic edge too (A33).
                let validExpandedIntrinsicCleanup operation owner ownerType storageForm =
                    Map.tryFind owner locals = Some ownerType
                    && ((ownsStorage ownerType = storageForm && validIntrinsicCleanup ownerType operation)
                        || (operation = MirCallableDischarge
                            && not storageForm
                            && (Map.tryFind ownerType typeDefinitions
                                |> Option.exists (fun definition -> MirTypeKind.takeCallable definition.Kind))))

                let validExpandedCleanupInstruction =
                    function
                    | MirEvaluate value ->
                        match value.Kind with
                        | MirCall(target, [ argument ]) when
                            value.Type = builtins.Unit
                            && ((Map.tryFind target functionsById |> Option.exists _.IsCleanup)
                                || importedCleanup argument.Type target)
                            ->
                            match argument.Kind with
                            | MirPass(0, Take, true, None, passed) ->
                                match passed.Kind with
                                | MirLoadLocal owner when argument.Type = passed.Type ->
                                    Map.tryFind owner locals = Some passed.Type
                                    && ((Map.tryFind target functionsById
                                         |> Option.exists (fun cleanup ->
                                             cleanup.IsCleanup
                                             && cleanup.OwnerTypeId = Some passed.Type
                                             && cleanup.Parameters.Length = 1
                                             && cleanup.Parameters.Head.Mode = Take
                                             && cleanup.Parameters.Head.Type = passed.Type
                                             && cleanup.ResultType = builtins.Unit
                                             && cleanup.FailureType.IsNone))
                                        || importedCleanup passed.Type target)
                                | _ -> false
                            | _ -> false
                        | MirCall(target, arguments) when value.Type = builtins.Unit ->
                            Map.tryFind target functionsById
                            |> Option.exists (fun deferred ->
                                not deferred.IsCleanup
                                && deferred.ResultType = builtins.Unit
                                && deferred.FailureType.IsNone
                                && cleanupFunctionSafe Set.empty target
                                && deferred.Parameters.Length = arguments.Length
                                && (List.zip deferred.Parameters arguments
                                    |> List.forall (fun (parameter, argument) ->
                                        match argument.Kind with
                                        | MirPass(_, mode, retires, None, { Kind = MirLoadLocal local }) ->
                                            mode = parameter.Mode
                                            && retires = (mode = Take)
                                            && argument.Type = parameter.Type
                                            && Map.tryFind local locals = Some parameter.Type
                                        | _ -> false)))
                        | MirUnary(operation,
                                   { Kind = MirTransfer(true,
                                                        None,
                                                        { Kind = MirLoadLocal owner
                                                          Type = ownerType })
                                     Type = transferType }) when value.Type = builtins.Unit && transferType = ownerType ->
                            validExpandedIntrinsicCleanup operation owner ownerType false
                        | MirUnary(operation,
                                   { Kind = MirLoadLocal owner
                                     Type = ownerType }) when value.Type = builtins.Unit ->
                            validExpandedIntrinsicCleanup operation owner ownerType true
                        | _ -> false
                    | _ -> false

                let panicContinuation target =
                    Map.tryFind target blocks
                    |> Option.exists (fun block ->
                        block.Terminator = Some MirPanic
                        && (if expectedPhase = Primitive || expectedPhase = CodegenReady then
                                block.Instructions
                                |> List.forall (function
                                    | MirStorageReclaim _ -> true
                                    | MirSnapshotLocal(local, value)
                                    | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                                        mutableLocals.Contains local
                                        && Map.tryFind local locals = Some value.Type
                                        && validCleanupValue value
                                    | MirStoreField(local, _, value) ->
                                        mutableLocals.Contains local && validCleanupValue value
                                    | instruction -> validExpandedCleanupInstruction instruction)
                            else
                                block.Instructions.IsEmpty))

                let flowFacts = structure.Cfg.Flow.Value
                let dedicatedEdges = dedicatedEdges flowFacts
                let dedicatedEdge = dedicatedEdge flowFacts
                let dedicatedPanicEdges = dedicatedPanicEdges flowFacts

                let invokeValues =
                    function'.Blocks
                    |> List.choose (fun block ->
                        match block.Terminator with
                        | Some(MirInvoke(target, _, success, failure)) ->
                            match Map.tryFind target signatures with
                            | Some(_, _, successType, Some failureType) ->
                                Some(block.Id, (successType, failureType, success, failure))
                            | _ -> None
                        | Some(MirInvokeFailurePanic(target, _, success, failure, _)) ->
                            match Map.tryFind target signatures with
                            | Some(_, _, successType, Some failureType) ->
                                Some(block.Id, (successType, failureType, success, failure))
                            | _ -> None
                        | Some(MirInterfaceInvoke(subject,
                                                  interfaceId,
                                                  slot,
                                                  arguments,
                                                  success,
                                                  failure,
                                                  interfaceArguments))
                        | Some(MirInterfaceInvokeFailurePanic(subject,
                                                              interfaceId,
                                                              slot,
                                                              arguments,
                                                              success,
                                                              failure,
                                                              _,
                                                              interfaceArguments)) ->
                            match selectInterfaceMethod interfaceMethods functionApplicationsById slot with
                            | Some((owner, interface', method'), methodArguments) when owner = interfaceId ->
                                match
                                    interfaceCallContract
                                        substituteType
                                        typeApplications
                                        interface'
                                        method'
                                        methodArguments
                                        interfaceArguments
                                        subject
                                        (arguments |> List.map _.Type)
                                with
                                | Some contract ->
                                    match interfaceFailure method' contract with
                                    | Some failureType ->
                                        Some(block.Id, (contract method'.ResultType, failureType, success, failure))
                                    | None -> None
                                | _ -> None
                            | _ -> None
                        | Some(MirInvokePanic(target, _, success, _)) ->
                            match Map.tryFind target signatures with
                            | Some(_, _, successType, None) ->
                                Some(block.Id, (successType, builtins.I32, success, success))
                            | _ -> None
                        | Some(MirInvokeNoPanic(target, _, success)) ->
                            match Map.tryFind target signatures with
                            | Some(_, _, successType, None) ->
                                Some(block.Id, (successType, builtins.I32, success, success))
                            | _ -> None
                        | Some(MirInterfaceInvokePanic(subject,
                                                       interfaceId,
                                                       slot,
                                                       arguments,
                                                       success,
                                                       _,
                                                       interfaceArguments)) ->
                            match selectInterfaceMethod interfaceMethods functionApplicationsById slot with
                            | Some((owner, interface', method'), methodArguments) when
                                owner = interfaceId
                                && not (invalidConcreteInterfaceTarget subject interfaceId slot interfaceArguments)
                                ->
                                match
                                    interfaceCallContract
                                        substituteType
                                        typeApplications
                                        interface'
                                        method'
                                        methodArguments
                                        interfaceArguments
                                        subject
                                        (arguments |> List.map _.Type)
                                with
                                | Some contract when (interfaceFailure method' contract).IsNone ->
                                    let successType = contract method'.ResultType
                                    Some(block.Id, (successType, builtins.I32, success, success))
                                | _ -> None
                            | _ -> None
                        | Some(MirInterfaceInvokeNoPanic(subject,
                                                         interfaceId,
                                                         slot,
                                                         arguments,
                                                         success,
                                                         interfaceArguments)) ->
                            match selectInterfaceMethod interfaceMethods functionApplicationsById slot with
                            | Some((owner, interface', method'), methodArguments) when
                                owner = interfaceId
                                && not (invalidConcreteInterfaceTarget subject interfaceId slot interfaceArguments)
                                ->
                                match
                                    interfaceCallContract
                                        substituteType
                                        typeApplications
                                        interface'
                                        method'
                                        methodArguments
                                        interfaceArguments
                                        subject
                                        (arguments |> List.map _.Type)
                                with
                                | Some contract when (interfaceFailure method' contract).IsNone ->
                                    let successType = contract method'.ResultType
                                    Some(block.Id, (successType, builtins.I32, success, success))
                                | _ -> None
                            | _ -> None
                        | Some(MirCallableInvoke(callable, _, success, failure, _)) ->
                            match Map.tryFind callable.Type typeDefinitions with
                            | Some { Kind = MirCallable contract } ->
                                match failure, contract.FailureType with
                                | Some failed, Some failureType ->
                                    Some(block.Id, (contract.ResultType, failureType, success, failed))
                                | None, None -> Some(block.Id, (contract.ResultType, builtins.I32, success, success))
                                | _ -> None
                            | Some _ -> None
                            | None -> None
                        | Some(MirBoxCreate(_, boxType, _, success, failure, _))
                        | Some(MirSystemBoxAllocate(_, boxType, _, success, failure, _)) ->
                            Some(block.Id, (boxType, builtins.AllocError, success, failure))
                        | Some(MirListReserve(_, _, success, failure))
                        | Some(MirSystemListReserve(_, _, success, failure)) ->
                            Some(block.Id, (builtins.Unit, builtins.AllocError, success, failure))
                        | Some(MirSmallListSet(receiver, _, _, success, failure)) ->
                            match Map.tryFind receiver.Type typeDefinitions with
                            | Some { Kind = MirSmallList(payload, _, _) }
                            | Some { Kind = MirOwnedArray payload } ->
                                Some(block.Id, (payload, builtins.I32, success, failure))
                            | _ -> None
                        | Some(MirCheckedBinary(_, _, _, resultType, success, panic)) ->
                            Some(block.Id, (resultType, builtins.I32, success, panic))
                        | Some(MirCheckedBinaryFailure(_, _, _, resultType, failureType, _, _, success, failure, _, _)) ->
                            Some(block.Id, (resultType, failureType, success, failure))
                        | Some(MirCheckedRefCount(_, _, resultType, success, panic)) ->
                            Some(block.Id, (resultType, builtins.I32, success, panic))
                        // Every other terminator carries no edge result: an edge value from
                        // such a predecessor is rejected (MIR034/MIR035).
                        | Some(MirReturn _ | MirFail _ | MirSmallListAdd _ | MirTryResult _ | MirPanic | MirTrap | MirGoto _ | MirBranch _ | MirUnreachable)
                        | None -> None)
                    |> Map.ofList

                let incoming = flowState.Incoming
                let outgoing = flowState.Outgoing
                let queue = flowState.Queue
                let reached = flowState.Reached

                let resolvedByCopyOnlyCase (facts: Set<MirValue * CaseId>) local =
                    let transitiveOnly =
                        Map.tryFind local locals
                        |> Option.bind (fun typeId ->
                            Map.tryFind typeId typeDefinitions
                            |> Option.map (fun definition ->
                                not definition.MustDropRoot && not (exactCleanupOwners.Contains typeId)))
                        |> Option.defaultValue false

                    transitiveOnly
                    && (facts
                        |> Set.exists (fun (receiver, caseId) ->
                            match receiver.Kind, Map.tryFind caseId cases with
                            | MirLoadLocal root, Some(_, case) when root = local ->
                                case.Fields |> List.forall (fun field -> typeFacts.Copy.Bound field.Type)
                            | _ -> false))

                let unresolvedLocalOwner facts local =
                    (expectedPhase = Primitive || expectedPhase = CodegenReady)
                    && not (borrowedStorageParameters.Contains local)
                    && not (resolvedByCopyOnlyCase facts local)
                    && (Map.tryFind local locals |> Option.exists (isMustDrop))

                // The locals that pass unresolvedLocalOwner's fact-independent conjuncts,
                // computed once per function. Exit and edge checks visit only these, in
                // LocalId order, instead of every available local: a function with many
                // Copy locals and many exits stays linear, and the first owner found is
                // the one a scan of the available set in LocalId order would find.
                let ownerCandidates =
                    if expectedPhase = Primitive || expectedPhase = CodegenReady then
                        locals
                        |> Map.toSeq
                        |> Seq.choose (fun (local, typeId) ->
                            if not (borrowedStorageParameters.Contains local) && isMustDrop typeId then
                                Some local
                            else
                                None)
                        |> Set.ofSeq
                    else
                        Set.empty

                // The first available local outside `excluded` for which unresolvedLocalOwner holds.
                let firstUnresolvedOwner facts (available: Set<LocalId>) (excluded: Set<LocalId>) =
                    ownerCandidates
                    |> Seq.tryFind (fun local ->
                        available.Contains local
                        && not (excluded.Contains local)
                        && not (resolvedByCopyOnlyCase facts local))

                let mergeIncoming =
                    mergeIncoming
                        flowState
                        (if expectedPhase = Primitive || expectedPhase = CodegenReady then
                             Some(fun local ->
                                 not (borrowedPatternLocals.Contains local)
                                 && (Map.tryFind local locals |> Option.exists ownsStorage))
                         else
                             None)

                let rec hasUnauthenticatedPanicCall (value: MirValue) =
                    let nested values =
                        values |> List.exists hasUnauthenticatedPanicCall

                    match value.Kind with
                    | MirInterfaceCall(subject, interfaceId, slot, arguments, interfaceArguments) ->
                        let panics =
                            match expectedPhase with
                            | SemanticGeneric -> panicInterfaceMethods.Contains slot
                            | Instantiated ->
                                // A generic method call names a slot application
                                // and binds a member template; the executable
                                // witness is the member's concrete application.
                                match
                                    selectInterfaceMethod interfaceMethods functionApplicationsById slot,
                                    exactConformance subject interfaceId interfaceArguments
                                with
                                | Some((_, _, method'), methodArguments), Some(conformance, bindings) ->
                                    conformance.MethodBindings
                                    |> List.tryFind (_.Slot >> (=) method'.FunctionId)
                                    |> Option.map (fun binding ->
                                        MirMaterialization.resolveAppliedConformanceTarget
                                            body
                                            substituteType
                                            conformance
                                            bindings
                                            method'
                                            methodArguments
                                            binding.Target
                                        |> Result.defaultValue binding.Target)
                                    |> Option.exists panicFunctions.Contains
                                | _ -> false
                            | _ -> false

                        panics || nested arguments
                    | _ -> MirValue.children value |> List.exists hasUnauthenticatedPanicCall

                let rec hasUncheckedOperation (value: MirValue) =
                    (match value.Kind with
                     | MirUnary(MirNegate, _) -> true
                     | MirBinary _ ->
                         MirOperation.valueEffect
                             (fun typeId ->
                                 Map.tryFind typeId fixedArrays
                                 |> Option.bind (fun array -> ConstantExtent.tryValue array.Length))
                             value.Kind
                         |> Option.exists PrimitiveEffect.mayPanic
                     | _ -> false)
                    || (MirValue.children value |> List.exists hasUncheckedOperation)

                let verifyFormWithMode checkedRoot passedMode currentBlock assigned facts value =
                    let rec invalidDispatch (value: MirValue) =
                        (match value.Kind with
                         | MirInterfaceCall(subject, interfaceId, slot, _, interfaceArguments) ->
                             invalidConcreteInterfaceTarget subject interfaceId slot interfaceArguments
                         | _ -> false)
                        || (MirValue.children value |> List.exists invalidDispatch)

                    if invalidDispatch value then
                        Error "MIR031 interface dispatch implementation does not satisfy its exact contract"
                    elif hasUnauthenticatedPanicCall value then
                        Error "MIR039 panic-capable interface call requires a panic invoke"
                    elif
                        (if checkedRoot then MirValue.children value else [ value ])
                        |> List.exists hasUncheckedOperation
                    then
                        Error "MIR015 checked operation requires a checked terminator"
                    else
                        verifyValue
                            builtins
                            body.AuthenticatedTypes
                            validTypes
                            typeDefinitions
                            typeApplications
                            fixedArrays
                            crossingState
                            fields
                            cases
                            nonPanicSignatures
                            signatures
                            compilerPrimitives
                            concurrencyPrimitives
                            concurrencySignatures
                            functionRoles
                            interfaceMethods
                            functionApplicationsById
                            context.OpaqueOwnedTypes
                            context.ImportedOpaqueBodyIds
                            context.OpaqueAccessRows
                            context.SealedTypes
                            context.SealedOwnedTypes
                            function'.FunctionId
                            function'.OwnerTypeId
                            opaqueTypes
                            opaqueInterfaces
                            checkWork
                            substitutionCatalog
                            typeFacts
                            callFacts
                            boundaryTypes
                            storageReachableTypes
                            (expectedPhase = CodegenReady)
                            constantParameters
                            locals
                            mutableLocals
                            assigned
                            facts
                            context.ImportedFunctionTemplateIds
                            invokeValues
                            flowFacts
                            currentBlock
                            passedMode
                            value

                let verifyForm checkedRoot = verifyFormWithMode checkedRoot None
                let verify = verifyForm false
                // A storage mutation's receiver is a Change use of its place: one behind the
                // MutView of a BA10 exclusive field alias is mutated through the view's address.
                let verifyChangedReceiver currentBlock assigned facts receiver =
                    verifyFormWithMode false (Some Change) currentBlock assigned facts receiver

                let mutablePlaceOrScopedCallable =
                    MirFacts.mutablePlaceOrScopedCallable typeDefinitions mutableLocals

                let verifyInvokeArguments
                    (currentBlock: BlockId)
                    (assigned: Set<LocalId>)
                    (facts: Set<MirValue * CaseId>)
                    (roles: ParameterRole list)
                    (modes: PassingMode list)
                    (types: TypeId list)
                    (arguments: MirValue list)
                    =
                    if
                        roles.Length <> arguments.Length
                        || modes.Length <> arguments.Length
                        || types.Length <> arguments.Length
                    then
                        Error
                            $"MIR002 call argument passing mode mismatch lengths roles={roles.Length} modes={modes.Length} types={types.Length} args={arguments.Length}"
                    else
                        arguments
                        |> List.sortBy (fun argument ->
                            match argument.Kind with
                            | MirPass(index, _, _, _, _) -> index
                            | _ -> -1)
                        |> List.mapi (fun index argument ->
                            let expectedMode = modes[index]
                            let expectedType = types[index]

                            let compatibleType actualType =
                                actualType = expectedType
                                || (roles[index] = StorageDestination
                                    && isAllocatorImplementation Set.empty actualType
                                    && isAllocatorImplementation Set.empty expectedType)

                            match argument.Kind with
                            | MirPass(parameterIndex, mode, retires, _, passed) when
                                parameterIndex = index
                                && mode = expectedMode
                                && (mode = Take || not retires)
                                && compatibleType argument.Type
                                && compatibleType passed.Type
                                && (mode <> Change || mutablePlaceOrScopedCallable passed)
                                ->
                                verifyFormWithMode false (Some mode) currentBlock assigned facts passed
                            | _ -> Error "MIR002 call argument passing mode mismatch")
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())

                let rec usesLocal local (value: MirValue) =
                    match value.Kind with
                    | MirLoadLocal candidate -> candidate = local
                    | MirCall(_, arguments)
                    | MirInterfaceCall(_, _, _, arguments, _)
                    | MirSumCase(_, _, arguments) -> arguments |> List.exists (usesLocal local)
                    | MirClosedThunk(_, captures, _, _, _) -> captures |> List.exists (snd >> usesLocal local)
                    | MirUnary(_, operand)
                    | MirTransfer(_, _, operand)
                    | MirOpaquePack(_, operand)
                    | MirErasedPack(_, _, operand)
                    | MirPass(_, _, _, _, operand)
                    | MirAwait operand
                    | MirField(operand, _)
                    | MirCaseTest(operand, _)
                    | MirCasePayload(operand, _, _, _) -> usesLocal local operand
                    | MirBinary(left, _, right) -> usesLocal local left || usesLocal local right
                    | MirProduct(_, values) -> values |> List.exists (snd >> usesLocal local)
                    | MirFixedArrayValue values -> values |> List.exists (usesLocal local)
                    | MirFixedArrayRepeat(value, _) -> usesLocal local value
                    | _ -> false

                let isCopy = typeFacts.Copy.Bound

                let isBox typeId =
                    Map.tryFind typeId typeDefinitions
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | MirBox _
                        | MirList _ -> true
                        | _ -> false)

                let ownershipFacts: MirOwnershipFacts =
                    { Definitions = typeDefinitions
                      Function = function'
                      Phase = expectedPhase
                      GenericParameters = genericParameterTypes
                      LocalTypes = provenanceTypes
                      BorrowedLocals = borrowedPatternLocals
                      Copy = typeFacts.Copy.Bound }

                // The locals MIR042 requires reclaimed when available at a controlled exit,
                // computed once per function (on the first exit check that needs them), so
                // each exit tests these candidates instead of scanning its available set.
                let storageCandidates =
                    lazy
                        (locals
                         |> Map.toSeq
                         |> Seq.choose (fun (local, typeId) ->
                             if
                                 not (borrowedStorageParameters.Contains local)
                                 && not (ownershipFacts.BorrowedLocals.Contains local)
                                 && typeFacts.StorageOwnerTypes.Value.Contains typeId
                             then
                                 Some local
                             else
                                 None)
                         |> Set.ofSeq)

                let mutablePlace = MirFacts.mutablePlace typeDefinitions mutableLocals

                let retireOwnedLocal = retireOwnedLocal ownershipFacts
                let ownershipArguments = ownershipArguments ownershipFacts
                let ownership = ownership ownershipFacts

                let validInitialization blockId boxType (arguments: MirValue list) success failure initialization =
                    let validEdges =
                        match MirInitializationPlan.panic initialization with
                        | None -> dedicatedEdges blockId success failure
                        | Some panic ->
                            ids.Contains(BlockId.value panic)
                            && dedicatedPanicEdges blockId success failure panic
                            && panicContinuation panic

                    validEdges
                    && match (Map.tryFind boxType typeDefinitions |> Option.map _.Kind), arguments, initialization with
                       | Some(MirOwnedArray _), [ _; _; _; { Kind = MirCall(target, _) } ], Some plan ->
                           let execution =
                               Map.tryFind target functionsById
                               |> Option.map _.Execution
                               |> Option.orElseWith (fun () ->
                                   Map.tryFind target importedFunctionsById |> Option.map _.Execution)

                           plan.Initializer = target
                           && execution = Some Direct
                           && plan.Panic.IsSome = panicFunctions.Contains target
                       | Some(MirOwnedArray _), _, _ -> false
                       | _, _, None -> true
                       | _ -> false

                let verifyStorageCreate blockId assigned facts available payloadType boxType arguments =
                    match typeDefinitions[boxType].Kind with
                    | MirShared _ when dischargeLosesObligation payloadType ->
                        Error "MIR055 Shared release cannot discharge a MustDrop payload without cleanup",
                        Error "MIR055 Shared release cannot discharge a MustDrop payload without cleanup"
                    | MirBox _
                    | MirShared _ ->
                        verifyInvokeArguments
                            blockId
                            assigned
                            facts
                            [ Ordinary; StorageDestination ]
                            [ Take; Look ]
                            [ payloadType; builtins.Allocator ]
                            arguments,
                        ownership
                            available
                            { Kind = MirCall(function'.FunctionId, arguments)
                              Type = boxType }
                    | MirList _ ->
                        let verified =
                            verifyInvokeArguments
                                blockId
                                assigned
                                facts
                                [ Ordinary; StorageDestination; Ordinary ]
                                [ Look; Look; Look ]
                                [ builtins.USize; builtins.Allocator; builtins.USize ]
                                arguments
                            |> Result.bind (fun () ->
                                match arguments with
                                | [ _; _; discharge ] when validStorageDischarge payloadType discharge -> Ok()
                                | [ _; _; _ ] -> Error "MIR037 invalid List.Create discharge"
                                | _ -> Error "MIR037 invalid List.Create discharge")

                        verified,
                        ownership
                            available
                            { Kind = MirCall(function'.FunctionId, arguments)
                              Type = boxType }
                    | MirOwnedArray _ ->
                        match arguments with
                        | [ count; allocator; discharge; ({ Kind = MirCall(target, captures) } as initialize) ] ->
                            let callback =
                                Map.tryFind target signatures
                                |> Option.exists (fun (modes, types, result, failure) ->
                                    let captureModes =
                                        captures
                                        |> List.map (fun capture ->
                                            match capture.Kind with
                                            | MirPass(_, mode, _, _, _) -> mode
                                            | _ -> Look)

                                    (modes = captureModes @ [ Take ] || modes = captureModes @ [ Look ])
                                    && types = (captures |> List.map _.Type) @ [ builtins.USize ]
                                    && result = payloadType
                                    && initialize.Type = payloadType
                                    && failure.IsNone)

                            let verifiedCaptures =
                                captures
                                |> List.mapi (fun position capture ->
                                    match capture.Kind with
                                    | MirPass(index, mode, false, None, _) when
                                        index = position && (mode <> Take || isCopy capture.Type)
                                        ->
                                        Ok()
                                    | _ -> Error "MIR037 invalid OwnedArray.Create capture")
                                |> List.tryFind Result.isError
                                |> Option.defaultValue (Ok())
                                |> Result.bind (fun () ->
                                    match Map.tryFind target signatures with
                                    | Some(modes, types, _, _) when
                                        modes.Length = captures.Length + 1 && types.Length = captures.Length + 1
                                        ->
                                        verifyInvokeArguments
                                            blockId
                                            assigned
                                            facts
                                            (List.replicate captures.Length Ordinary)
                                            (List.take captures.Length modes)
                                            (List.take captures.Length types)
                                            captures
                                    | _ -> Error "MIR037 invalid OwnedArray.Create callback")

                            let verified =
                                verifyInvokeArguments
                                    blockId
                                    assigned
                                    facts
                                    [ Ordinary; StorageDestination; Ordinary ]
                                    [ Look; Look; Look ]
                                    [ builtins.USize; builtins.Allocator; builtins.USize ]
                                    [ count; allocator; discharge ]
                                |> Result.bind (fun () ->
                                    if validStorageDischarge payloadType discharge then
                                        Ok()
                                    else
                                        Error "MIR037 invalid OwnedArray.Create discharge")
                                |> Result.bind (fun () ->
                                    if callback then
                                        verifiedCaptures
                                    else
                                        Error "MIR037 invalid OwnedArray.Create callback")

                            let owned =
                                ownershipArguments available [ count; allocator; discharge ]
                                |> Result.bind (fun available -> ownership available initialize)

                            verified, owned
                        | _ ->
                            Error "MIR037 invalid OwnedArray.Create arguments",
                            Error "MIR032 invalid OwnedArray.Create ownership"
                    | _ -> invalidOp "unreachable storage owner"

                let requiresDisposition typeId = ownsStorage typeId || isMustDrop typeId

                let incomingInvokeOwners =
                    invokeValues
                    |> Map.toList
                    |> List.collect (fun (predecessor, (successType, failureType, success, failure)) ->
                        [ if requiresDisposition successType then
                              yield success, (predecessor, true)
                          if requiresDisposition failureType then
                              yield failure, (predecessor, false) ])
                    |> List.groupBy fst
                    |> List.map (fun (target, owners) -> target, owners |> List.map snd)
                    |> Map.ofList

                let simulate propagate validatingExits (block: MirBlock) initialAssigned initialAvailable initialFacts =
                    let state: MirBlockState =
                        { Assigned = initialAssigned
                          Available = initialAvailable
                          Facts = initialFacts
                          MaterializedInvokes = HashSet<BlockId * bool>() }

                    let materializedInvokes = state.MaterializedInvokes


                    let rec claimInvokeOwners consumes (value: MirValue) =
                        let claim predecessor success =
                            let immediate =
                                Map.tryFind predecessor invokeValues
                                |> Option.exists (fun (_, _, yes, no) -> (if success then yes else no) = block.Id)

                            consumes && immediate && materializedInvokes.Add(predecessor, success)

                        match value.Kind with
                        | MirInvokeSuccess predecessor when requiresDisposition value.Type -> claim predecessor true
                        | MirInvokeFailure predecessor when requiresDisposition value.Type -> claim predecessor false
                        | MirCall _
                        | MirCallableCall _
                        | MirInterfaceCall _
                        | MirProduct _
                        | MirSumCase _
                        | MirFixedArrayValue _
                        | MirFixedArrayRepeat _
                        | MirOpaquePack _
                        | MirErasedPack _
                        | MirClosedThunk _ when requiresDisposition value.Type && not consumes -> false
                        | MirPass(_, mode, _, _, nested) -> claimInvokeOwners (mode = Take) nested
                        | MirUnary((MirListIntoIter | MirSmallListIntoIter | MirBoxIntoInner | MirFailureSetCast),
                                   nested) ->
                            (consumes || not (requiresDisposition value.Type))
                            && claimInvokeOwners true nested
                        | MirUnary((MirListDischargeRemaining | MirSmallListDischargeRemaining | MirSharedRelease | MirWeakRelease | MirCallableDischarge | MirRetainedCallbackFinish _),
                                   nested) -> claimInvokeOwners true nested
                        | MirUnary(_, nested)
                        | MirField(nested, _)
                        | MirCaseTest(nested, _)
                        | MirCasePayload(nested, _, _, _) -> claimInvokeOwners false nested
                        | MirBinary(left, operation, right) ->
                            let consumesLeft, consumesRight =
                                match operation with
                                | MirFixedArrayIntoIter -> true, false
                                | MirViewReplace
                                | MirListAddReserved
                                | MirRetainedCallbackStart _
                                | MirScopeSpawn _
                                | MirStructuredChildStart _ -> false, true
                                | _ -> false, false

                            (consumes || not (requiresDisposition value.Type))
                            && claimInvokeOwners consumesLeft left
                            && claimInvokeOwners consumesRight right
                        | _ -> MirValue.children value |> List.forall (claimInvokeOwners consumes)

                    let rec rootLocal (value: MirValue) =
                        match value.Kind with
                        | MirLoadLocal local -> Some local
                        | MirTransfer(_, _, nested)
                        | MirOpaquePack(_, nested)
                        | MirErasedPack(_, _, nested)
                        | MirPass(_, _, _, _, nested)
                        | MirField(nested, _)
                        | MirCasePayload(nested, _, _, _) -> rootLocal nested
                        | _ -> None

                    let rec changedRoots (value: MirValue) =
                        let all values =
                            values
                            |> List.fold (fun roots value -> Set.union roots (changedRoots value)) Set.empty

                        match value.Kind with
                        | MirPass(_, Change, _, _, changed) ->
                            rootLocal changed |> Option.map Set.singleton |> Option.defaultValue Set.empty
                        | MirPass(_, _, _, _, nested)
                        | MirTransfer(_, _, nested)
                        | MirOpaquePack(_, nested)
                        | MirErasedPack(_, _, nested)
                        | MirUnary(_, nested)
                        | MirAwait nested
                        | MirField(nested, _)
                        | MirCaseTest(nested, _)
                        | MirCasePayload(nested, _, _, _) -> changedRoots nested
                        | MirCall(_, arguments)
                        | MirInterfaceCall(_, _, _, arguments, _)
                        | MirSumCase(_, _, arguments) -> all arguments
                        | MirBinary(left, _, right) -> all [ left; right ]
                        | MirProduct(_, fields) -> fields |> List.map snd |> all
                        | MirFixedArrayValue values -> all values
                        | MirFixedArrayRepeat(nested, _) -> changedRoots nested
                        | _ -> Set.empty

                    let factsAfterChanges (value: MirValue) facts =
                        let changesEnvironment typeId =
                            Map.tryFind typeId typeDefinitions
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | MirCallable contract -> contract.Invocation <> Look
                                | _ -> false)

                        let rec mayChangeEnvironment (value: MirValue) =
                            match value.Kind with
                            | MirCallableCall(callable, _) when changesEnvironment callable.Type -> true
                            | MirPass(_, (Take | Change), _, _, nested) when changesEnvironment nested.Type -> true
                            | _ -> MirValue.children value |> List.exists mayChangeEnvironment

                        let changed = changedRoots value

                        if mayChangeEnvironment value then
                            Set.empty
                        elif changed.IsEmpty then
                            facts
                        else
                            facts
                            |> Set.filter (fun (receiver, _) ->
                                changed |> Set.forall (fun local -> not (usesLocal local receiver)))

                    let rec dependsOnCasePayload receiver caseId (value: MirValue) =
                        match value.Kind with
                        | MirCasePayload(parent, selected, _, _) ->
                            (parent = receiver && selected = caseId)
                            || dependsOnCasePayload receiver caseId parent
                        | MirTransfer(_, _, nested)
                        | MirOpaquePack(_, nested)
                        | MirErasedPack(_, _, nested)
                        | MirPass(_, _, _, _, nested)
                        | MirField(nested, _) -> dependsOnCasePayload receiver caseId nested
                        | _ -> false

                    let rec dependsOnOtherCasePayload receiver caseId (value: MirValue) =
                        match value.Kind with
                        | MirCasePayload(parent, selected, _, _) ->
                            (parent = receiver && selected <> caseId)
                            || dependsOnOtherCasePayload receiver caseId parent
                        | MirTransfer(_, _, nested)
                        | MirOpaquePack(_, nested)
                        | MirErasedPack(_, _, nested)
                        | MirPass(_, _, _, _, nested)
                        | MirField(nested, _) -> dependsOnOtherCasePayload receiver caseId nested
                        | _ -> false

                    let factsWhenCaseTrue facts receiver caseId =
                        facts
                        |> Set.filter (fun (factReceiver, factCase) ->
                            (factReceiver <> receiver || factCase = caseId)
                            && not (dependsOnOtherCasePayload receiver caseId factReceiver))
                        |> Set.add (receiver, caseId)

                    // The false edge excludes the tested case; of a two-case union it proves the
                    // other case (OwnershipObligations.emptyCaseComplement, the rule SEM203 and
                    // HIR044 apply to the same `is` test, EMPTY-CASE-EVIDENCE-001).
                    let factsWhenCaseFalse facts receiver caseId =
                        let excluded =
                            facts
                            |> Set.filter (fun (factReceiver, factCase) ->
                                not (
                                    (factReceiver = receiver && factCase = caseId)
                                    || dependsOnCasePayload receiver caseId factReceiver
                                ))

                        Map.tryFind receiver.Type typeDefinitions
                        |> Option.filter (fun definition -> definition.Kind = MirUnion)
                        |> Option.bind (fun definition ->
                            OwnershipObligations.emptyCaseComplement (definition.Cases |> List.map _.CaseId) caseId)
                        |> Option.map (factsWhenCaseTrue excluded receiver)
                        |> Option.defaultValue excluded

                    let validAggregateRetirement facts index local ownerType =
                        match aggregateRetirementShape block index local ownerType with
                        | None -> false
                        | Some(_, projections) ->
                            let rec authenticatedProjection (value: MirValue) =
                                match value.Kind with
                                | MirLoadLocal root -> root = local && value.Type = ownerType
                                | MirTransfer(true, None, nested)
                                | MirField(nested, _) -> authenticatedProjection nested
                                | MirCasePayload(receiver, caseId, _, _) ->
                                    Set.contains (receiver, caseId) facts && authenticatedProjection receiver
                                | _ -> false

                            let explicitPaths = projections |> List.map fst

                            let proofPaths =
                                facts
                                |> Seq.choose (fun (receiver, caseId) ->
                                    projectionPath local ownerType receiver
                                    |> Option.filter (fun path ->
                                        caseHasOnlyCopyFields receiver.Type caseId
                                        && (not (exactCleanupOwners.Contains receiver.Type)
                                            || (path.IsEmpty
                                                && function'.IsCleanup
                                                && function'.OwnerTypeId = Some receiver.Type))))
                                |> List.ofSeq

                            let paths = (proofPaths @ explicitPaths) |> List.distinct

                            let strictPrefix
                                (prefix: Choice<FieldId, CaseId * FieldId> list)
                                (path: Choice<FieldId, CaseId * FieldId> list)
                                =
                                prefix.Length < path.Length && List.take prefix.Length path = prefix

                            let cover =
                                paths
                                |> List.filter (fun path ->
                                    paths |> List.exists (fun prefix -> strictPrefix prefix path) |> not)

                            (projections |> List.forall (snd >> authenticatedProjection))
                            && exactRetirementCover function' true ownerType cover

                    let validMutViewPayload carrierType payload =
                        Map.tryFind carrierType typeDefinitions
                        |> Option.exists (fun definition -> definition.Kind = MirMutView payload)

                    let validRollbackPlace assigned (place: MirRollbackPlace) =
                        let rec validPath current remaining =
                            match remaining with
                            | [] -> current = place.Type
                            | (owner, field) :: rest when current = owner ->
                                let fieldOwner =
                                    Map.tryFind owner typeDefinitions
                                    |> Option.bind (fun definition ->
                                        match definition.Kind with
                                        | MirStruct
                                        | MirViewStruct
                                        | MirTuple _
                                        | MirOpaque _ -> Some owner
                                        | MirMutView payload -> Some payload
                                        | _ -> None)

                                match fieldOwner, Map.tryFind field fields with
                                | Some expectedOwner, Some(actualOwner, fieldType) when actualOwner = expectedOwner ->
                                    validPath fieldType rest
                                | _ -> false
                            | _ -> false

                        Map.tryFind place.Root locals
                        |> Option.exists (fun root ->
                            Set.contains place.Root assigned && validPath root place.FieldPath)

                    // A retiring snapshot disposes the invoke results it copies (a snapshot of
                    // `Eat(take Make())` disposes Make's result, as a store does); one that cannot
                    // claim them falls to MIR015.
                    let retiringSnapshot (value: MirValue) =
                        retirementCopy value.Type && claimInvokeOwners true value

                    let checkInstruction (state: MirBlockState) instructionIndex (instruction: MirInstruction) =
                        let mutable assigned = state.Assigned
                        let mutable available = state.Available
                        let mutable facts = state.Facts

                        let initialized =
                            Map.tryFind (block.Id, instructionIndex) storageActivations
                            |> Option.defaultValue Set.empty

                        if instruction.IsMirInitializeLocal then
                            MirInstruction.wholeDefinition instruction
                            |> Option.iter (fun (local, _) ->
                                if initialized.Contains local then
                                    setProblem flowState
                                    <| Some "MIR015 initialization requires fresh local storage")

                        if flowState.Problem.IsNone then
                            match instruction with
                            | MirDeclareLocal(local, _, _) ->
                                if Set.contains local available && unresolvedLocalOwner facts local then
                                    setProblem flowState
                                    <| Some "MIR055 local declaration replaces an unresolved MustDrop owner"

                                assigned <- Set.remove local assigned
                                available <- Set.remove local available

                                facts <- facts |> Set.filter (fun (receiver, _) -> not (usesLocal local receiver))
                            | MirSnapshotLocal(local, ({ Kind = MirLoadLocal source } as value)) when
                                expectedPhase = SemanticGeneric
                                && not (mutableLocals.Contains local)
                                && not (initialized.Contains local)
                                && Map.tryFind local locals = Some value.Type
                                && assigned.Contains source
                                && available.Contains source
                                && unresolvedSnapshotTypes.Contains value.Type
                                ->
                                match verify block.Id assigned facts value with
                                | Error value -> setProblem flowState <| Some value
                                | Ok() ->
                                    assigned <- Set.add local assigned
                                    available <- Set.add local available
                            | MirSnapshotLocal(local, value) when retiringSnapshot value ->
                                if
                                    mutableLocals.Contains local
                                    || initialized.Contains local
                                    || Map.tryFind local locals <> Some value.Type
                                then
                                    setProblem flowState <| Some "MIR015 invalid Copy snapshot"
                                else
                                    match verify block.Id assigned facts value, ownership available value with
                                    | Ok(), Ok nextAvailable ->
                                        assigned <- Set.add local assigned
                                        available <- Set.add local nextAvailable
                                        facts <- factsAfterChanges value facts
                                    | Error error, _
                                    | _, Error error -> setProblem flowState <| Some error
                            | MirSnapshotLocal _ ->
                                setProblem flowState <| Some "MIR015 unresolved or invalid Copy snapshot"
                            | (MirInitializeLocal(local, ({ Kind = MirScratchAllocator(owner, _) } as value)) | MirStoreLocal(local,
                                                                                                                              ({ Kind = MirScratchAllocator(owner,
                                                                                                                                                            _) } as value))) when
                                local = owner
                                && Map.tryFind local locals = Some builtins.Allocator
                                && not (assigned.Contains local)
                                ->
                                match verify block.Id assigned facts value with
                                | Error problem -> setProblem flowState <| Some problem
                                | Ok() ->
                                    assigned <- Set.add local assigned
                                    available <- Set.add local available
                            | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) when
                                value.Type <> builtins.Allocator && Map.tryFind local locals = Some value.Type
                                ->
                                if not (claimInvokeOwners true value) then
                                    setProblem flowState
                                    <| Some "MIR046 owned invoke result requires one immediate disposition"
                                elif
                                    isBox value.Type
                                    && (((expectedPhase = Primitive || expectedPhase = CodegenReady)
                                         && available.Contains local)
                                        || (match value.Kind with
                                            | MirLoadLocal _ -> true
                                            | _ -> false))
                                then
                                    setProblem flowState <| Some "MIR045 Box store requires a fresh owner"
                                elif assigned.Contains local && not (mutableLocals.Contains local) then
                                    setProblem flowState <| Some "MIR013 assignment requires mutable local"
                                else
                                    match verify block.Id assigned facts value, ownership available value with
                                    | Error value, _
                                    | _, Error value -> setProblem flowState <| Some value
                                    | Ok(), Ok nextAvailable ->
                                        assigned <- Set.add local assigned
                                        available <- Set.add local nextAvailable

                                        let inheritedFacts =
                                            match value.Kind with
                                            | MirTransfer(true, _, { Kind = MirLoadLocal source }) ->
                                                facts
                                                |> Seq.choose (fun (receiver, caseId) ->
                                                    replaceLocalRoot source local receiver
                                                    |> Option.map (fun replaced -> replaced, caseId))
                                                |> Set.ofSeq
                                            | _ -> Set.empty

                                        facts <-
                                            facts
                                            |> Set.filter (fun (receiver, _) -> not (usesLocal local receiver))
                                            |> Set.union inheritedFacts
                                            |> factsAfterChanges value
                            | MirStoreField(local, path, value) ->
                                let destination =
                                    Map.tryFind local locals
                                    |> Option.bind (fun typeId ->
                                        path
                                        |> List.fold
                                            (fun state (_, field) ->
                                                state
                                                |> Option.bind (fun receiver ->
                                                    Map.tryFind field fields
                                                    |> Option.map (fun (_, fieldType) ->
                                                        { Kind = MirField(receiver, field)
                                                          Type = fieldType })))
                                            (Some
                                                { Kind = MirLoadLocal local
                                                  Type = typeId }))

                                let afterValueFacts = factsAfterChanges value facts

                                let aggregateStoreAuthority =
                                    destination
                                    |> Option.bind (fun _ ->
                                        let opaqueReceiverMode typeId =
                                            match Map.tryFind typeId typeDefinitions with
                                            | Some { Kind = MirView _ } -> OpaqueView
                                            | Some { Kind = MirMutView _ } -> OpaqueMutView
                                            | _ -> OpaqueDirect

                                        let receiverMode =
                                            Map.tryFind local locals
                                            |> Option.map opaqueReceiverMode
                                            |> Option.defaultValue OpaqueDirect

                                        let rootType =
                                            Map.tryFind local locals
                                            |> Option.bind (fun typeId ->
                                                match Map.tryFind typeId typeDefinitions with
                                                | Some { Kind = MirMutView payload } -> Some payload
                                                | Some _ -> Some typeId
                                                | None -> None)

                                        let ownerType =
                                            path |> List.tryHead |> Option.map fst |> Option.orElse rootType

                                        ownerType
                                        |> Option.bind (fun owner -> Map.tryFind owner typeDefinitions)
                                        |> Option.bind (fun definition ->
                                            let importedOpaqueAccess =
                                                Map.tryFind function'.FunctionId context.OpaqueAccessRows

                                            let importedOpaqueFieldAccess =
                                                match path |> List.tryHead, importedOpaqueAccess with
                                                | Some(owner, field), Some access when
                                                    Set.contains (owner, field) access.Fields
                                                    ->
                                                    true
                                                | Some(owner, field), Some access ->
                                                    Map.tryFind owner typeApplications
                                                    |> Option.exists (fun application ->
                                                        access.Fields
                                                        |> Set.exists (fun (sourceOwner, sourceField) ->
                                                            sourceOwner = application.TemplateTypeId
                                                            && application.FieldIds
                                                               |> List.exists (fun (candidate, concrete) ->
                                                                   candidate = sourceField && concrete = field)))
                                                | _ -> false

                                            let operationAuthorized =
                                                match path |> List.tryHead with
                                                | Some(owner, field) ->
                                                    importedOpaqueAccess
                                                    |> Option.exists (fun access ->
                                                        access.Operations.Contains(
                                                            owner,
                                                            field,
                                                            receiverMode,
                                                            AccessChange
                                                        )
                                                        || (Map.tryFind owner typeApplications
                                                            |> Option.exists (fun application ->
                                                                access.Operations
                                                                |> Set.exists
                                                                    (fun
                                                                        (sourceOwner,
                                                                         sourceField,
                                                                         sourceMode,
                                                                         operation) ->
                                                                        operation = AccessChange
                                                                        && sourceMode = receiverMode
                                                                        && sourceOwner = application.TemplateTypeId
                                                                        && (sourceField = field
                                                                            || application.FieldIds
                                                                               |> List.exists
                                                                                   (fun (candidate, concrete) ->
                                                                                       candidate = sourceField
                                                                                       && concrete = field))))))
                                                | None -> false

                                            let importedOpaqueFieldAccess =
                                                importedOpaqueFieldAccess && operationAuthorized

                                            if
                                                (match definition.Kind with
                                                 | MirOpaque _ -> true
                                                 | _ -> false)
                                                && not (
                                                    context.OpaqueOwnedTypes.Contains definition.TypeId
                                                    || function'.OwnerTypeId = Some definition.TypeId
                                                    || (path
                                                        |> List.tryHead
                                                        |> Option.exists (fun (owner, _) -> owner = definition.TypeId)
                                                        && importedOpaqueFieldAccess)
                                                )
                                            then
                                                Some "MIR018 invalid opaque field authority"
                                            elif
                                                definition.Sealed
                                                && not (context.SealedOwnedTypes.Contains definition.TypeId)
                                            then
                                                Some "MIR190 sealed field mutation is module-owned"
                                            else
                                                None))

                                let emptyUpdate =
                                    destination
                                    |> Option.exists (fun destination ->
                                        Map.tryFind value.Type typeDefinitions
                                        |> Option.exists (fun definition ->
                                            definition.EmptyCaseUpdateEligible
                                            && not (exactCleanupOwners.Contains value.Type)
                                            && (definition.Cases
                                                |> List.exists (fun case ->
                                                    case.Fields.IsEmpty
                                                    && afterValueFacts.Contains(destination, case.CaseId)))))

                                let rec validPath current remaining =
                                    match remaining with
                                    | [] ->
                                        current = value.Type || (path.IsEmpty && validMutViewPayload current value.Type)
                                    | (owner, field) :: rest ->
                                        if current <> owner then
                                            false
                                        else
                                            let fieldOwner =
                                                Map.tryFind owner typeDefinitions
                                                |> Option.bind (fun definition ->
                                                    match definition.Kind with
                                                    | MirStruct
                                                    | MirViewStruct
                                                    | MirTuple _
                                                    | MirOpaque _ -> Some owner
                                                    | MirMutView payload -> Some payload
                                                    | _ -> None)

                                            match fieldOwner, Map.tryFind field fields with
                                            | Some expectedOwner, Some(actualOwner, fieldType) when
                                                actualOwner = expectedOwner
                                                ->
                                                validPath fieldType rest
                                            | _ -> false

                                if aggregateStoreAuthority.IsSome then
                                    setProblem flowState <| aggregateStoreAuthority
                                elif
                                    (path.IsEmpty
                                     && (Map.tryFind local locals
                                         |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
                                         |> Option.exists (fun definition -> definition.Kind = MirMutView value.Type)
                                         |> not))
                                    || not (assigned.Contains local)
                                    || not (available.Contains local)
                                    || (not (mutableLocals.Contains local)
                                        && (Map.tryFind local locals
                                            |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
                                            |> Option.exists (fun definition ->
                                                match definition.Kind with
                                                | MirMutView _ -> true
                                                | _ -> false)
                                            |> not))
                                    || (Map.tryFind local locals
                                        |> Option.exists (fun root -> validPath root path)
                                        |> not)
                                    || value.Type = builtins.Allocator
                                    || (not emptyUpdate && not (retirable value.Type))
                                    // The old value is reclaimed first, unless the update's
                                    // evidence proves it a fieldless case that owns nothing.
                                    || ((expectedPhase = Primitive || expectedPhase = CodegenReady)
                                        && ownsStorage value.Type
                                        && not emptyUpdate
                                        && (block.Instructions |> List.tryItem (instructionIndex - 1)
                                            <> Some(
                                                MirStorageReclaim
                                                    { Root = local
                                                      FieldPath = path
                                                      Type = value.Type }
                                            )))
                                then
                                    setProblem flowState <| Some "MIR057 invalid field store"
                                else
                                    if not (claimInvokeOwners true value) then
                                        setProblem flowState
                                        <| Some "MIR046 owned field replacement requires one immediate disposition"

                                    match verify block.Id assigned facts value, ownership available value with
                                    | Ok(), Ok nextAvailable when not (nextAvailable.Contains local) ->
                                        setProblem flowState
                                        <| Some "MIR057 field store destination was retired by its replacement"
                                    | Ok(), Ok nextAvailable ->
                                        available <- nextAvailable

                                        facts <-
                                            facts
                                            |> Set.filter (fun (receiver, _) -> not (usesLocal local receiver))
                                            |> factsAfterChanges value

                                        match destination, value.Kind with
                                        | Some destination, MirSumCase(_, caseId, _) ->
                                            facts <- Set.add (destination, caseId) facts
                                        | _ -> ()
                                    | Error value, _
                                    | _, Error value -> setProblem flowState <| Some value
                            | MirEvaluate({ Kind = MirTransfer(true, None, { Kind = MirLoadLocal local }) } as value) when
                                expectedPhase = CodegenReady
                                && (aggregateRetirementShape block instructionIndex local value.Type
                                    |> Option.isSome)
                                && not (validAggregateRetirement facts instructionIndex local value.Type)
                                ->
                                setProblem flowState <| Some "MIR013 invalid retirement"
                            | MirEvaluate value when not (claimInvokeOwners false value) ->
                                setProblem flowState
                                <| Some "MIR046 owned invoke result requires one immediate disposition"
                            | MirEvaluate value when
                                Map.tryFind value.Type typeDefinitions
                                |> Option.exists (fun definition ->
                                    match definition.Kind with
                                    | MirBox _
                                    | MirList _ -> true
                                    | _ -> false)
                                ->
                                setProblem flowState <| Some "MIR044 owned Box value cannot be discarded"
                            | MirEvaluate value ->
                                match verify block.Id assigned facts value, ownership available value with
                                | Ok(), Ok nextAvailable ->
                                    available <- nextAvailable
                                    facts <- factsAfterChanges value facts
                                | Error value, _
                                | _, Error value -> setProblem flowState <| Some value
                            | MirRegisterCleanup(_, MirDeferredThunk(target, captures)) when
                                expectedPhase <> Primitive && expectedPhase <> CodegenReady
                                ->
                                match Map.tryFind target functionsById with
                                | Some deferred when
                                    not deferred.IsCleanup
                                    && deferred.ResultType = builtins.Unit
                                    && deferred.FailureType.IsNone
                                    && cleanupFunctionSafe Set.empty target
                                    && deferred.Parameters.Length = captures.Length
                                    && (captures |> List.map (fun (local, _, _, _) -> local) |> Set.ofList |> Set.count) = captures.Length
                                    && List.forall2
                                        (fun (parameter: MirParameter) (local, mode, typeId, _) ->
                                            parameter.Mode = mode
                                            && parameter.Type = typeId
                                            && Map.tryFind local locals = Some typeId
                                            && assigned.Contains local
                                            && available.Contains local
                                            && (mode <> Change || mutableLocals.Contains local))
                                        deferred.Parameters
                                        captures
                                    ->
                                    ()
                                | _ -> setProblem flowState <| Some "MIR048 invalid deferred thunk"
                            | MirRegisterCleanup(_, MirStaticCleanup(local, typeId, target)) when
                                expectedPhase <> Primitive
                                && expectedPhase <> CodegenReady
                                && Map.tryFind local locals = Some typeId
                                && assigned.Contains local
                                && available.Contains local
                                && isMustDrop typeId
                                && ((Map.tryFind target functionsById
                                     |> Option.exists (fun cleanup ->
                                         cleanup.IsCleanup
                                         && cleanup.OwnerTypeId = Some typeId
                                         && cleanup.Parameters.Length = 1
                                         && cleanup.Parameters.Head.Mode = Take
                                         && cleanup.Parameters.Head.Type = typeId
                                         && cleanup.ResultType = builtins.Unit
                                         && cleanup.FailureType.IsNone))
                                    || importedCleanup typeId target)
                                ->
                                ()
                            | MirRegisterCleanup(_, MirIntrinsicCleanup(local, typeId, operation)) when
                                expectedPhase <> Primitive
                                && expectedPhase <> CodegenReady
                                && Map.tryFind local locals = Some typeId
                                && assigned.Contains local
                                && available.Contains local
                                && isMustDrop typeId
                                && validIntrinsicCleanup typeId operation
                                ->
                                ()
                            | MirRegisterCleanup(_, MirCallableCleanup(local, typeId)) when
                                expectedPhase <> Primitive
                                && expectedPhase <> CodegenReady
                                && Map.tryFind local locals = Some typeId
                                && assigned.Contains local
                                && available.Contains local
                                && (Map.tryFind typeId typeDefinitions
                                    |> Option.exists (fun definition ->
                                        match definition.Kind with
                                        | MirCallable contract -> contract.Invocation = Take
                                        | _ -> false))
                                ->
                                ()
                            | MirRunCleanups cleanupIds when
                                expectedPhase <> Primitive
                                && expectedPhase <> CodegenReady
                                && not cleanupIds.IsEmpty
                                ->
                                available <- Set.difference available (dischargedOwners block.Id instructionIndex)
                            | MirRetireLocal(local, typeId) when
                                expectedPhase <> CodegenReady
                                && Map.tryFind local locals = Some typeId
                                && assigned.Contains local
                                && available.Contains local
                                && validAggregateRetirement facts instructionIndex local typeId
                                ->
                                match retireOwnedLocal available local with
                                | Ok after -> available <- after
                                | Error error -> setProblem flowState <| Some error
                            | MirStorageReclaim place when dischargeLosesObligation place.Type ->
                                setProblem flowState
                                <| Some "MIR055 storage reclaim cannot discharge a MustDrop payload without cleanup"
                            | MirStorageReclaim { Root = local
                                                  FieldPath = []
                                                  Type = typeId } when
                                (expectedPhase = Primitive || expectedPhase = CodegenReady)
                                && Map.tryFind local locals = Some typeId
                                && ownsStorage typeId
                                && assigned.Contains local
                                && available.Contains local
                                ->
                                match retireOwnedLocal available local with
                                | Ok after -> available <- after
                                | Error error -> setProblem flowState <| Some error
                            | MirStorageReclaim { Root = local
                                                  FieldPath = []
                                                  Type = typeId } when
                                (expectedPhase = Primitive || expectedPhase = CodegenReady)
                                && (Map.tryFind local locals
                                    |> Option.exists (fun carrierType -> validMutViewPayload carrierType typeId))
                                && ownsStorage typeId
                                && not (isMustDrop typeId)
                                && assigned.Contains local
                                && available.Contains local
                                && (block.Instructions
                                    |> List.tryItem (instructionIndex + 1)
                                    |> Option.bind MirInstruction.store
                                    |> Option.exists (function
                                        | MirInstructionStore.Field(stored, [], value) ->
                                            stored = local
                                            && value.Type = typeId
                                            && not (MirValue.readsLocal local value)
                                        | MirInstructionStore.WholeLocal _
                                        | MirInstructionStore.SnapshotLocal _
                                        | MirInstructionStore.Field _ -> false))
                                ->
                                ()
                            | MirStorageReclaim place when
                                (expectedPhase = Primitive || expectedPhase = CodegenReady)
                                && not place.FieldPath.IsEmpty
                                && validRollbackPlace assigned place
                                && ownsStorage place.Type
                                && not (isMustDrop place.Type)
                                && available.Contains place.Root
                                && (block.Instructions
                                    |> List.tryItem (instructionIndex + 1)
                                    |> Option.exists (function
                                        // The stored value is complete before the reclaim:
                                        // it reads nothing of the reclaimed owner.
                                        | MirStoreField(local, path, value) ->
                                            local = place.Root
                                            && path = place.FieldPath
                                            && value.Type = place.Type
                                            && not (MirValue.readsLocal place.Root value)
                                        | _ -> false))
                                ->
                                ()
                            | MirSuspendPoint(_, _, liveLocals, pendingLiveLocals, cancellation, invokeCancellation) when
                                (expectedPhase = Primitive || expectedPhase = CodegenReady)
                                && List.forall assigned.Contains liveLocals
                                && List.forall assigned.Contains pendingLiveLocals
                                && liveLocals.Length = (liveLocals |> List.distinct |> List.length)
                                && pendingLiveLocals.Length = (pendingLiveLocals |> List.distinct |> List.length)
                                && (cancellation.Reclaims
                                    |> List.forall (fun place ->
                                        validRollbackPlace assigned place && ownsStorage place.Type))
                                && (invokeCancellation
                                    |> Option.forall (fun plan ->
                                        plan.Reclaims
                                        |> List.forall (fun place ->
                                            validRollbackPlace assigned place && ownsStorage place.Type)))
                                ->
                                ()
                            | MirRegisterCleanup(_, MirStaticCleanup _) ->
                                setProblem flowState <| Some "MIR013 invalid static cleanup"
                            | MirRegisterCleanup(_, MirIntrinsicCleanup _) ->
                                setProblem flowState <| Some "MIR013 invalid intrinsic cleanup"
                            | MirRegisterCleanup(_, MirCallableCleanup _) ->
                                setProblem flowState <| Some "MIR013 invalid callable cleanup"
                            // A scope end names a declared local. Before the ownership
                            // phases attach storage reclaims, no use may follow it until
                            // the local is declared again.
                            // End every possibly active incarnation at its lexical
                            // boundary. Inactive paths need no load/reclaim; reads still
                            // require definite assignment after this event.
                            | MirStorageDead local when
                                Map.containsKey local locals
                                && (expectedPhase = Primitive
                                    || expectedPhase = CodegenReady
                                    || initialized.Contains local)
                                ->
                                if expectedPhase <> Primitive && expectedPhase <> CodegenReady then
                                    assigned <- Set.remove local assigned
                            // An argument window exists only for the borrow solve, in semantic
                            // generic MIR (instantiation erases it). It reserves a place of a
                            // declared local; its release names only the window.
                            | MirReserveArgument(_, reserved) when
                                expectedPhase = SemanticGeneric
                                && (MirValue.argumentWindowRoot reserved
                                    |> Option.exists (fun root -> Map.containsKey root locals))
                                ->
                                ()
                            | MirReleaseArgument _ when expectedPhase = SemanticGeneric -> ()
                            | MirRetireLocal _ -> setProblem flowState <| Some "MIR013 invalid retirement"
                            | _ -> setProblem flowState <| Some "MIR013 invalid local instruction"

                        state.Assigned <- assigned
                        state.Available <- available
                        state.Facts <- facts

                    let outgoingOwnership = outgoingOwnership ownershipFacts

                    // Propagation and unreachable shape checks do not enforce terminal
                    // owner obligations. The reachable exit pass supplies that mode
                    // explicitly together with the post-instruction block state.
                    // Value checks and retirement still precede restoration, storage
                    // reclamation and disposition checks; Trap bypasses those obligations.
                    let verifyControlledExit validatingExits (block: MirBlock) (state: MirBlockState) =
                        let assigned = state.Assigned
                        let available = state.Available
                        let facts = state.Facts

                        let missingChangeOwner (available: Set<LocalId>) =
                            validatingExits
                            && (function'.Parameters
                                |> List.exists (fun parameter ->
                                    parameter.Mode = Change
                                    && not (isCopy parameter.Type)
                                    && not (
                                        expectedPhase = SemanticGeneric
                                        && genericParameterTypes.Contains parameter.Type
                                    )
                                    && not (available.Contains parameter.LocalId)))

                        // MIR042 over the shared storage-owner reaching set: a root or an
                        // aggregate that reaches one is reclaimed on every controlled exit.
                        let hasUnreclaimedStorage (available: Set<LocalId>) =
                            validatingExits
                            && (expectedPhase = Primitive || expectedPhase = CodegenReady)
                            && (storageCandidates.Value |> Set.exists available.Contains)

                        // An owner in `available` but outside `excluded` (the block's
                        // protected owners) escapes the exit.
                        // The first owner an exit leaves unresolved: a Take parameter, then a
                        // local owner. SEM352 names it (DIAG-003 item 11).
                        let unresolvedOwner facts failureEdge (available: Set<LocalId>) (excluded: Set<LocalId>) =
                            if validatingExits && not function'.IsCleanup then
                                function'.Parameters
                                |> List.tryFind (fun parameter ->
                                    parameter.Mode = Take
                                    && (isMustDrop parameter.Type
                                        || (failureEdge
                                            && function'.FailureType.IsSome
                                            && not (contextualCopy parameter.Type)))
                                    && not (resolvedByCopyOnlyCase facts parameter.LocalId)
                                    && available.Contains parameter.LocalId
                                    && not (excluded.Contains parameter.LocalId))
                                |> Option.map _.LocalId
                                // A hands-back carrier holds the fallible Take owner: available at a
                                // failure exit, the owner escapes it (C6 review F4).
                                |> Option.orElseWith (fun () ->
                                    if failureEdge && function'.FailureType.IsSome then
                                        functionCarriers
                                        |> Seq.tryFind (fun local ->
                                            available.Contains local
                                            && not (excluded.Contains local)
                                            && not (resolvedByCopyOnlyCase facts local))
                                    else
                                        None)
                                |> Option.orElseWith (fun () -> firstUnresolvedOwner facts available excluded)
                            else
                                None

                        let hasUnresolvedOwner facts failureEdge available excluded =
                            (unresolvedOwner facts failureEdge available excluded).IsSome

                        match block.Terminator with
                        | Some(MirReturn value) when value.Type = function'.ResultType ->
                            match verify block.Id assigned facts value, outgoingOwnership available value with
                            | Ok(), Ok nextAvailable ->
                                if missingChangeOwner nextAvailable then
                                    setProblem flowState
                                    <| Some "MIR032 borrowed non-Copy parameter requires restoration before return"
                                elif hasUnreclaimedStorage nextAvailable then
                                    setProblem flowState
                                    <| Some
                                        $"MIR042 final storage owner was not reclaimed in function {FunctionId.value function'.FunctionId} block {BlockId.value block.Id}"
                                elif hasUnresolvedOwner facts false nextAvailable Set.empty then
                                    setProblem flowState <| Some "MIR055 MustDrop owner escapes return"
                            | Error value, _
                            | _, Error value -> setProblem flowState <| Some value
                        | Some(MirFail value) when function'.FailureType = Some value.Type ->
                            match verify block.Id assigned facts value, outgoingOwnership available value with
                            | Ok(), Ok nextAvailable when missingChangeOwner nextAvailable ->
                                setProblem flowState
                                <| Some "MIR032 borrowed non-Copy parameter requires restoration before failure"
                            | Ok(), Ok nextAvailable when hasUnreclaimedStorage nextAvailable ->
                                setProblem flowState
                                <| Some
                                    $"MIR042 final storage owner was not reclaimed in function {FunctionId.value function'.FunctionId} block {BlockId.value block.Id}"
                            | Ok(), Ok nextAvailable when
                                hasUnresolvedOwner facts true nextAvailable (protectedOwners block.Id)
                                ->
                                setRuleProblem
                                    flowState
                                    { Rule = FallibleTakeOwnerEscape
                                      FunctionId = function'.FunctionId
                                      Location = Some(block.Id, block.Instructions.Length)
                                      SourceLocal = unresolvedOwner facts true nextAvailable (protectedOwners block.Id) }
                                    "MIR057 fallible Take owner escapes failure"
                            | Ok(), Ok _ -> ()
                            | Error value, _
                            | _, Error value -> setProblem flowState <| Some value
                        | Some MirPanic when missingChangeOwner available ->
                            let parameters =
                                function'.Parameters
                                |> List.map (fun parameter ->
                                    parameter.LocalId, Map.tryFind parameter.Type typeDefinitions |> Option.map _.Name)

                            setProblem flowState
                            <| Some
                                $"MIR032 borrowed non-Copy parameter requires restoration before Panic function={function'.FunctionId} parameters={parameters}"
                        | Some MirPanic when hasUnreclaimedStorage available ->
                            setProblem flowState
                            <| Some
                                $"MIR042 final storage owner was not reclaimed in function {FunctionId.value function'.FunctionId} block {BlockId.value block.Id}"
                        | Some MirPanic when hasUnresolvedOwner facts false available (protectedOwners block.Id) ->
                            let unprotected = Set.difference available (protectedOwners block.Id)

                            let owners =
                                unprotected
                                |> Set.toList
                                |> List.choose (fun local ->
                                    Map.tryFind local locals
                                    |> Option.bind (fun typeId ->
                                        if isMustDrop typeId then
                                            let name =
                                                Map.tryFind typeId typeDefinitions
                                                |> Option.map _.Name
                                                |> Option.defaultValue $"type#{TypeId.value typeId}"

                                            Some $"local#{LocalId.value local}:{name}"
                                        else
                                            None))
                                |> String.concat ", "

                            setProblem flowState
                            <| Some
                                $"MIR055 MustDrop owner escapes panic in function {FunctionId.value function'.FunctionId} block {BlockId.value block.Id}: {owners}"
                        | Some MirPanic
                        | Some MirTrap -> ()
                        | _ -> invalidOp "controlled-exit verification requires an exit terminator"

                    let checkTerminator (state: MirBlockState) =
                        let assigned = state.Assigned
                        let available = state.Available
                        let facts = state.Facts

                        // Every operand the terminator evaluates, the checked operations' included
                        // (`1 + Drain(take Events())` disposes the invoke result there).
                        let terminatorValues =
                            block.Terminator |> Option.map MirTerminator.values |> Option.defaultValue []

                        if flowState.Problem.IsNone then
                            if not (terminatorValues |> List.forall (claimInvokeOwners true)) then
                                setProblem flowState
                                <| Some "MIR046 owned invoke result requires one immediate disposition"

                        if flowState.Problem.IsNone then
                            let expected = Map.tryFind block.Id incomingInvokeOwners |> Option.defaultValue []

                            if expected |> List.exists (materializedInvokes.Contains >> not) then
                                setProblem flowState
                                <| Some "MIR046 owned invoke result lacks an immediate disposition"

                        let merge target (assigned, available, nextFacts) =
                            let nextFacts =
                                terminatorValues
                                |> List.fold (fun facts value -> factsAfterChanges value facts) nextFacts

                            outgoing[(block.Id, target)] <- available, nextFacts
                            mergeIncoming target (assigned, available, nextFacts)

                        if flowState.Problem.IsNone then
                            match block.Terminator with
                            | Some(MirReturn value) when value.Type = function'.ResultType ->
                                verifyControlledExit validatingExits block state
                            | Some(MirFail value) when function'.FailureType = Some value.Type ->
                                verifyControlledExit validatingExits block state
                            | Some MirPanic
                            | Some MirTrap -> verifyControlledExit validatingExits block state
                            | Some(MirInvoke(target, arguments, success, failure)) when
                                ids.Contains(BlockId.value success)
                                && ids.Contains(BlockId.value failure)
                                && dedicatedEdges block.Id success failure
                                && not (panicFunctions.Contains target)
                                ->
                                match Map.tryFind target signatures with
                                | Some(modes, types, resultType, Some _) ->
                                    let callValue =
                                        { Kind = MirCall(target, arguments)
                                          Type = resultType }

                                    match
                                        verifyInvokeArguments
                                            block.Id
                                            assigned
                                            facts
                                            (Map.tryFind target functionRoles |> Option.defaultValue [])
                                            modes
                                            types
                                            arguments,
                                        ownership available callValue
                                    with
                                    | Ok(), Ok nextAvailable when propagate ->
                                        merge success (assigned, nextAvailable, facts)
                                        merge failure (assigned, nextAvailable, facts)
                                    | Ok(), Ok _ -> ()
                                    | Error value, _
                                    | _, Error value -> setProblem flowState <| Some value
                                | _ -> setProblem flowState <| Some "MIR037 invoke requires a failing function"
                            | Some(MirInterfaceInvoke(subject,
                                                      interfaceId,
                                                      slot,
                                                      arguments,
                                                      success,
                                                      failure,
                                                      interfaceArguments)) when
                                ids.Contains(BlockId.value success)
                                && ids.Contains(BlockId.value failure)
                                && dedicatedEdges block.Id success failure
                                && not (panicInterfaceMethods.Contains slot)
                                ->
                                match selectInterfaceMethod interfaceMethods functionApplicationsById slot with
                                | Some((owner, interface', method'), methodArguments) when
                                    owner = interfaceId
                                    && not (invalidConcreteInterfaceTarget subject interfaceId slot interfaceArguments)
                                    ->
                                    match
                                        interfaceCallContract
                                            substituteType
                                            typeApplications
                                            interface'
                                            method'
                                            methodArguments
                                            interfaceArguments
                                            subject
                                            (arguments |> List.map _.Type)
                                    with
                                    | Some contract when (interfaceFailure method' contract).IsSome ->
                                        let resultType = contract method'.ResultType

                                        let parameterTypes = method'.ParameterTypes |> List.map contract

                                        let callValue =
                                            { Kind =
                                                MirInterfaceCall(
                                                    subject,
                                                    interfaceId,
                                                    slot,
                                                    arguments,
                                                    interfaceArguments
                                                )
                                              Type = resultType }

                                        match
                                            verifyInvokeArguments
                                                block.Id
                                                assigned
                                                facts
                                                method'.ParameterRoles
                                                method'.ParameterModes
                                                parameterTypes
                                                arguments,
                                            ownership available callValue
                                        with
                                        | Ok(), Ok nextAvailable when propagate ->
                                            merge success (assigned, nextAvailable, facts)
                                            merge failure (assigned, nextAvailable, facts)
                                        | Ok(), Ok _ -> ()
                                        | Error value, _
                                        | _, Error value -> setProblem flowState <| Some value
                                    | Some _ ->
                                        setProblem flowState <| Some "MIR037 interface invoke requires a failing method"
                                    | None -> setProblem flowState <| Some "MIR037 invalid interface invoke signature"
                                | _ -> setProblem flowState <| Some "MIR037 interface invoke requires a failing method"
                            | Some(MirBoxCreate(payloadType, boxType, arguments, success, failure, initialization)) when
                                expectedPhase <> Primitive
                                && expectedPhase <> CodegenReady
                                && ids.Contains(BlockId.value success)
                                && ids.Contains(BlockId.value failure)
                                && validInitialization block.Id boxType arguments success failure initialization
                                && (Map.tryFind boxType typeDefinitions
                                    |> Option.exists (fun definition ->
                                        definition.Kind = MirBox payloadType
                                        || definition.Kind = MirShared payloadType
                                        || definition.Kind = MirList payloadType
                                        || definition.Kind = MirOwnedArray payloadType))
                                ->
                                match
                                    verifyStorageCreate block.Id assigned facts available payloadType boxType arguments
                                with
                                | Ok(), Ok nextAvailable when propagate ->
                                    merge success (assigned, nextAvailable, facts)
                                    merge failure (assigned, nextAvailable, facts)

                                    MirInitializationPlan.panic initialization
                                    |> Option.iter (fun panic -> merge panic (assigned, nextAvailable, facts))
                                | Ok(), Ok _ -> ()
                                | Error value, _
                                | _, Error value -> setProblem flowState <| Some value
                            | Some(MirSystemBoxAllocate(payloadType,
                                                        boxType,
                                                        arguments,
                                                        success,
                                                        failure,
                                                        initialization)) when
                                (expectedPhase = Primitive || expectedPhase = CodegenReady)
                                && ids.Contains(BlockId.value success)
                                && ids.Contains(BlockId.value failure)
                                && validInitialization block.Id boxType arguments success failure initialization
                                && (Map.tryFind boxType typeDefinitions
                                    |> Option.exists (fun definition ->
                                        definition.Kind = MirBox payloadType
                                        || definition.Kind = MirShared payloadType
                                        || definition.Kind = MirList payloadType
                                        || definition.Kind = MirOwnedArray payloadType))
                                ->
                                match
                                    verifyStorageCreate block.Id assigned facts available payloadType boxType arguments
                                with
                                | Ok(), Ok nextAvailable when propagate ->
                                    merge success (assigned, nextAvailable, facts)
                                    merge failure (assigned, nextAvailable, facts)

                                    MirInitializationPlan.panic initialization
                                    |> Option.iter (fun panic -> merge panic (assigned, nextAvailable, facts))
                                | Ok(), Ok _ -> ()
                                | Error value, _
                                | _, Error value -> setProblem flowState <| Some value
                            | Some(MirListReserve(receiver, additional, success, failure)) when
                                expectedPhase <> Primitive
                                && expectedPhase <> CodegenReady
                                && ids.Contains(BlockId.value success)
                                && ids.Contains(BlockId.value failure)
                                && dedicatedEdges block.Id success failure
                                && additional.Type = builtins.USize
                                && mutablePlace receiver
                                && (Map.tryFind receiver.Type typeDefinitions
                                    |> Option.exists (fun definition ->
                                        match definition.Kind with
                                        | MirList _ -> true
                                        | _ -> false))
                                ->
                                match
                                    verifyChangedReceiver block.Id assigned facts receiver,
                                    verify block.Id assigned facts additional,
                                    ownership available receiver
                                with
                                | Ok(), Ok(), Ok nextAvailable ->
                                    match ownership nextAvailable additional with
                                    | Ok nextAvailable when propagate ->
                                        merge success (assigned, nextAvailable, facts)
                                        merge failure (assigned, nextAvailable, facts)
                                    | Ok _ -> ()
                                    | Error value -> setProblem flowState <| Some value
                                | Error value, _, _
                                | _, Error value, _
                                | _, _, Error value -> setProblem flowState <| Some value
                            | Some(MirSystemListReserve(receiver, additional, success, failure)) when
                                (expectedPhase = Primitive || expectedPhase = CodegenReady)
                                && ids.Contains(BlockId.value success)
                                && ids.Contains(BlockId.value failure)
                                && dedicatedEdges block.Id success failure
                                && additional.Type = builtins.USize
                                && mutablePlace receiver
                                && (Map.tryFind receiver.Type typeDefinitions
                                    |> Option.exists (fun definition ->
                                        match definition.Kind with
                                        | MirList _ -> true
                                        | _ -> false))
                                ->
                                match
                                    verifyChangedReceiver block.Id assigned facts receiver,
                                    verify block.Id assigned facts additional,
                                    ownership available receiver
                                with
                                | Ok(), Ok(), Ok nextAvailable ->
                                    match ownership nextAvailable additional with
                                    | Ok nextAvailable when propagate ->
                                        merge success (assigned, nextAvailable, facts)
                                        merge failure (assigned, nextAvailable, facts)
                                    | Ok _ -> ()
                                    | Error value -> setProblem flowState <| Some value
                                | Error value, _, _
                                | _, Error value, _
                                | _, _, Error value -> setProblem flowState <| Some value
                            | Some(MirSmallListAdd(receiver, added, success, failure)) when
                                ids.Contains(BlockId.value success)
                                && ids.Contains(BlockId.value failure)
                                && dedicatedEdges block.Id success failure
                                && mutablePlace receiver
                                && (match Map.tryFind receiver.Type typeDefinitions, added.Kind with
                                    | Some { Kind = MirSmallList(payload, _, _) }, MirPass(0, Take, _, _, passed) ->
                                        added.Type = payload && passed.Type = payload
                                    | _ -> false)
                                ->
                                let passed =
                                    match added.Kind with
                                    | MirPass(_, _, _, _, passed) -> passed
                                    | _ -> added

                                match
                                    verifyChangedReceiver block.Id assigned facts receiver,
                                    verify block.Id assigned facts passed,
                                    ownership available receiver
                                with
                                | Ok(), Ok(), Ok nextAvailable ->
                                    match ownershipArguments nextAvailable [ added ] with
                                    | Ok successAvailable when propagate ->
                                        merge success (assigned, successAvailable, facts)
                                        merge failure (assigned, nextAvailable, facts)
                                    | Ok _ -> ()
                                    | Error value -> setProblem flowState <| Some value
                                | Error value, _, _
                                | _, Error value, _
                                | _, _, Error value -> setProblem flowState <| Some value
                            | Some(MirSmallListSet(receiver, index, value, success, failure)) when
                                ids.Contains(BlockId.value success)
                                && ids.Contains(BlockId.value failure)
                                && dedicatedEdges block.Id success failure
                                && mutablePlace receiver
                                && index.Type = builtins.USize
                                && (match Map.tryFind receiver.Type typeDefinitions, value.Kind with
                                    | Some { Kind = MirSmallList(payload, _, _) }, MirPass(0, Take, _, _, passed)
                                    | Some { Kind = MirOwnedArray payload }, MirPass(0, Take, _, _, passed) ->
                                        value.Type = payload && passed.Type = payload
                                    | _ -> false)
                                ->
                                let passed =
                                    match value.Kind with
                                    | MirPass(_, _, _, _, passed) -> passed
                                    | _ -> value

                                match
                                    verifyChangedReceiver block.Id assigned facts receiver,
                                    verify block.Id assigned facts index,
                                    verify block.Id assigned facts passed,
                                    ownership available receiver
                                with
                                | Ok(), Ok(), Ok(), Ok nextAvailable ->
                                    match ownership nextAvailable index with
                                    | Ok nextAvailable ->
                                        match ownershipArguments nextAvailable [ value ] with
                                        | Ok successAvailable when propagate ->
                                            merge success (assigned, successAvailable, facts)
                                            merge failure (assigned, nextAvailable, facts)
                                        | Ok _ -> ()
                                        | Error error -> setProblem flowState <| Some error
                                    | Error error -> setProblem flowState <| Some error
                                | Error error, _, _, _
                                | _, Error error, _, _
                                | _, _, Error error, _
                                | _, _, _, Error error -> setProblem flowState <| Some error
                            | Some(MirCheckedBinaryFailure(left,
                                                           operation,
                                                           right,
                                                           resultType,
                                                           failureType,
                                                           outOfBounds,
                                                           duplicate,
                                                           success,
                                                           failure,
                                                           bounds,
                                                           distinct)) when
                                operation = MirMutableSpanGetDisjointMut
                                && (expectedPhase <> CodegenReady
                                    || canonicalDisjointFunctionId = Some function'.FunctionId)
                                && ids.Contains(BlockId.value success)
                                && ids.Contains(BlockId.value failure)
                                && dedicatedEdges block.Id success failure
                                && requiresCheckedTerminator operation
                                && validCheckedBinaryFailure
                                    builtins
                                    body.AuthenticatedTypes
                                    typeDefinitions
                                    fixedArrays
                                    cases
                                    mutablePlace
                                    operation
                                    left
                                    right
                                    resultType
                                    failureType
                                    outOfBounds
                                    duplicate
                                ->
                                let checkedValue =
                                    { Kind = MirBinary(left, operation, right)
                                      Type = resultType }

                                let verifyPredicate (predicate: MirValue) =
                                    if predicate.Type = builtins.Bool then
                                        verifyForm false block.Id assigned facts predicate
                                    else
                                        Error "MIR071 disjoint validation predicate must be bool"

                                let predicateVerification =
                                    match bounds, distinct with
                                    | None, None when
                                        expectedPhase = SemanticGeneric
                                        || expectedPhase = Instantiated
                                        || expectedPhase = Specialized
                                        || expectedPhase = Primitive
                                        ->
                                        Ok()
                                    | Some bounds, Some distinct ->
                                        match canonicalDisjointPredicates builtins fixedArrays left right with
                                        | Some(expectedBounds, expectedDistinct) when
                                            bounds = expectedBounds && distinct = expectedDistinct
                                            ->
                                            match verifyPredicate bounds, verifyPredicate distinct with
                                            | Ok(), Ok() -> Ok()
                                            | Error error, _
                                            | _, Error error -> Error error
                                        | _ -> Error "MIR071 disjoint validation predicates are not canonical"
                                    | _ -> Error "MIR071 disjoint validation predicates must be paired"

                                match
                                    verifyForm true block.Id assigned facts checkedValue,
                                    predicateVerification,
                                    ownership available checkedValue
                                with
                                | Ok(), Ok(), Ok nextAvailable when propagate ->
                                    merge success (assigned, nextAvailable, facts)
                                    merge failure (assigned, nextAvailable, facts)
                                | Ok(), Ok(), Ok _ -> ()
                                | Error value, _, _
                                | _, Error value, _
                                | _, _, Error value -> setProblem flowState <| Some value
                            | Some(MirCheckedBinary(left, operation, right, resultType, success, panic)) when
                                ids.Contains(BlockId.value success)
                                && ids.Contains(BlockId.value panic)
                                && dedicatedEdges block.Id success panic
                                && panicContinuation panic
                                && requiresCheckedTerminator operation
                                ->
                                let checkedValue =
                                    { Kind = MirBinary(left, operation, right)
                                      Type = resultType }

                                match
                                    verifyForm true block.Id assigned facts checkedValue,
                                    ownership available checkedValue
                                with
                                | Ok(), Ok nextAvailable when propagate ->
                                    merge success (assigned, nextAvailable, facts)
                                    merge panic (assigned, nextAvailable, facts)
                                | Ok(), Ok _ -> ()
                                | Error value, _
                                | _, Error value -> setProblem flowState <| Some value
                            | Some(MirCheckedRefCount(operation, operand, resultType, success, panic)) when
                                ids.Contains(BlockId.value success)
                                && ids.Contains(BlockId.value panic)
                                && dedicatedEdges block.Id success panic
                                && panicContinuation panic
                                && (operation = MirSharedRetain
                                    || operation = MirSharedDowngrade
                                    || operation = MirWeakUpgrade)
                                ->
                                let checkedValue =
                                    { Kind = MirUnary(operation, operand)
                                      Type = resultType }

                                match verify block.Id assigned facts checkedValue, ownership available checkedValue with
                                | Ok(), Ok nextAvailable when propagate ->
                                    merge success (assigned, nextAvailable, facts)
                                    merge panic (assigned, nextAvailable, facts)
                                | Ok(), Ok _ -> ()
                                | Error value, _
                                | _, Error value -> setProblem flowState <| Some value
                            | Some(MirInvokeNoPanic(target, arguments, success)) when
                                ids.Contains(BlockId.value success)
                                && dedicatedEdge block.Id success
                                && not (panicFunctions.Contains target)
                                ->
                                match Map.tryFind target signatures with
                                | Some(modes, types, resultType, None) ->
                                    let callValue =
                                        { Kind = MirCall(target, arguments)
                                          Type = resultType }

                                    match
                                        verifyInvokeArguments
                                            block.Id
                                            assigned
                                            facts
                                            (Map.tryFind target functionRoles |> Option.defaultValue [])
                                            modes
                                            types
                                            arguments,
                                        ownership available callValue
                                    with
                                    | Ok(), Ok nextAvailable when propagate ->
                                        merge success (assigned, nextAvailable, facts)
                                    | Ok(), Ok _ -> ()
                                    | Error value, _
                                    | _, Error value -> setProblem flowState <| Some value
                                | Some(_, _, _, failure) ->
                                    setProblem flowState
                                    <| Some
                                        $"MIR003 invalid non-panic invoke target or signature (caller #{FunctionId.value function'.FunctionId} function #{FunctionId.value target} failure={failure |> Option.map TypeId.value})"
                                | None ->
                                    setProblem flowState
                                    <| Some
                                        $"MIR003 invalid non-panic invoke target or signature (caller #{FunctionId.value function'.FunctionId} function #{FunctionId.value target} missing)"
                            | Some(MirInterfaceInvokeNoPanic(subject,
                                                             interfaceId,
                                                             slot,
                                                             arguments,
                                                             success,
                                                             interfaceArguments)) when
                                ids.Contains(BlockId.value success)
                                && dedicatedEdge block.Id success
                                && not (panicInterfaceMethods.Contains slot)
                                ->
                                match selectInterfaceMethod interfaceMethods functionApplicationsById slot with
                                | Some((owner, interface', method'), methodArguments) when
                                    owner = interfaceId
                                    && not (invalidConcreteInterfaceTarget subject interfaceId slot interfaceArguments)
                                    ->
                                    match
                                        interfaceCallContract
                                            substituteType
                                            typeApplications
                                            interface'
                                            method'
                                            methodArguments
                                            interfaceArguments
                                            subject
                                            (arguments |> List.map _.Type)
                                    with
                                    | Some contract when (interfaceFailure method' contract).IsNone ->
                                        let resultType = contract method'.ResultType

                                        let parameterTypes = method'.ParameterTypes |> List.map contract

                                        let callValue =
                                            { Kind =
                                                MirInterfaceCall(
                                                    subject,
                                                    interfaceId,
                                                    slot,
                                                    arguments,
                                                    interfaceArguments
                                                )
                                              Type = resultType }

                                        match
                                            verifyInvokeArguments
                                                block.Id
                                                assigned
                                                facts
                                                method'.ParameterRoles
                                                method'.ParameterModes
                                                parameterTypes
                                                arguments,
                                            ownership available callValue
                                        with
                                        | Ok(), Ok nextAvailable when propagate ->
                                            merge success (assigned, nextAvailable, facts)
                                        | Ok(), Ok _ -> ()
                                        | Error value, _
                                        | _, Error value -> setProblem flowState <| Some value
                                    | Some _ ->
                                        setProblem flowState
                                        <| Some "MIR003 non-panic invoke requires an infallible interface method"
                                    | None ->
                                        setProblem flowState
                                        <| Some "MIR003 invalid non-panic interface invoke signature"
                                | _ ->
                                    setProblem flowState
                                    <| Some "MIR003 non-panic invoke requires an infallible interface method"
                            | Some(MirInvokePanic(target, arguments, success, panic)) when
                                ids.Contains(BlockId.value success)
                                && ids.Contains(BlockId.value panic)
                                && dedicatedEdges block.Id success panic
                                && (expectedPhase = SemanticGeneric
                                    || expectedPhase = Instantiated
                                    || panicFunctions.Contains target)
                                && panicContinuation panic
                                ->
                                match Map.tryFind target signatures with
                                | Some(modes, types, resultType, None) ->
                                    let callValue =
                                        { Kind = MirCall(target, arguments)
                                          Type = resultType }

                                    match
                                        verifyInvokeArguments
                                            block.Id
                                            assigned
                                            facts
                                            (Map.tryFind target functionRoles |> Option.defaultValue [])
                                            modes
                                            types
                                            arguments,
                                        ownership available callValue
                                    with
                                    | Ok(), Ok nextAvailable when propagate ->
                                        merge success (assigned, nextAvailable, facts)
                                        merge panic (assigned, nextAvailable, facts)
                                    | Ok(), Ok _ -> ()
                                    | Error value, _
                                    | _, Error value -> setProblem flowState <| Some value
                                | _ ->
                                    setProblem flowState
                                    <| Some "MIR039 panic invoke requires a panic-capable function"
                            | Some(MirInterfaceInvokePanic(subject,
                                                           interfaceId,
                                                           slot,
                                                           arguments,
                                                           success,
                                                           panic,
                                                           interfaceArguments)) when
                                ids.Contains(BlockId.value success)
                                && ids.Contains(BlockId.value panic)
                                && dedicatedEdges block.Id success panic
                                && (expectedPhase = SemanticGeneric
                                    || expectedPhase = Instantiated
                                    || panicInterfaceMethods.Contains slot)
                                && panicContinuation panic
                                ->
                                match selectInterfaceMethod interfaceMethods functionApplicationsById slot with
                                | Some((owner, interface', method'), methodArguments) when
                                    owner = interfaceId
                                    && not (invalidConcreteInterfaceTarget subject interfaceId slot interfaceArguments)
                                    ->
                                    match
                                        interfaceCallContract
                                            substituteType
                                            typeApplications
                                            interface'
                                            method'
                                            methodArguments
                                            interfaceArguments
                                            subject
                                            (arguments |> List.map _.Type)
                                    with
                                    | Some contract ->
                                        match interfaceFailure method' contract with
                                        | None ->
                                            let resultType = contract method'.ResultType

                                            let parameterTypes = method'.ParameterTypes |> List.map contract

                                            let callValue =
                                                { Kind =
                                                    MirInterfaceCall(
                                                        subject,
                                                        interfaceId,
                                                        slot,
                                                        arguments,
                                                        interfaceArguments
                                                    )
                                                  Type = resultType }

                                            match
                                                verifyInvokeArguments
                                                    block.Id
                                                    assigned
                                                    facts
                                                    method'.ParameterRoles
                                                    method'.ParameterModes
                                                    parameterTypes
                                                    arguments,
                                                ownership available callValue
                                            with
                                            | Ok(), Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, facts)
                                                merge panic (assigned, nextAvailable, facts)
                                            | Ok(), Ok _ -> ()
                                            | Error value, _
                                            | _, Error value -> setProblem flowState <| Some value
                                        | Some _ ->
                                            setProblem flowState
                                            <| Some "MIR039 panic invoke requires a panic-capable interface method"
                                    | None ->
                                        setProblem flowState <| Some "MIR039 invalid panic interface invoke signature"
                                | _ ->
                                    setProblem flowState
                                    <| Some "MIR039 panic invoke requires a panic-capable interface method"
                            | Some(MirInterfaceInvokeFailurePanic(subject,
                                                                  interfaceId,
                                                                  slot,
                                                                  arguments,
                                                                  success,
                                                                  failure,
                                                                  panic,
                                                                  interfaceArguments)) when
                                ids.Contains(BlockId.value success)
                                && ids.Contains(BlockId.value failure)
                                && ids.Contains(BlockId.value panic)
                                && dedicatedPanicEdges block.Id success failure panic
                                && (expectedPhase = SemanticGeneric
                                    || expectedPhase = Instantiated
                                    || panicInterfaceMethods.Contains slot)
                                && panicContinuation panic
                                ->
                                match selectInterfaceMethod interfaceMethods functionApplicationsById slot with
                                | Some((owner, interface', method'), methodArguments) when
                                    owner = interfaceId
                                    && not (invalidConcreteInterfaceTarget subject interfaceId slot interfaceArguments)
                                    ->
                                    match
                                        interfaceCallContract
                                            substituteType
                                            typeApplications
                                            interface'
                                            method'
                                            methodArguments
                                            interfaceArguments
                                            subject
                                            (arguments |> List.map _.Type)
                                    with
                                    | Some contract when (interfaceFailure method' contract).IsSome ->
                                        let resultType = contract method'.ResultType

                                        let parameterTypes = method'.ParameterTypes |> List.map contract

                                        let callValue =
                                            { Kind =
                                                MirInterfaceCall(
                                                    subject,
                                                    interfaceId,
                                                    slot,
                                                    arguments,
                                                    interfaceArguments
                                                )
                                              Type = resultType }

                                        match
                                            verifyInvokeArguments
                                                block.Id
                                                assigned
                                                facts
                                                method'.ParameterRoles
                                                method'.ParameterModes
                                                parameterTypes
                                                arguments,
                                            ownership available callValue
                                        with
                                        | Ok(), Ok nextAvailable when propagate ->
                                            merge success (assigned, nextAvailable, facts)
                                            merge failure (assigned, nextAvailable, facts)
                                            merge panic (assigned, nextAvailable, facts)
                                        | Ok(), Ok _ -> ()
                                        | Error value, _
                                        | _, Error value -> setProblem flowState <| Some value
                                    | Some _ ->
                                        setProblem flowState
                                        <| Some "MIR039 panic invoke requires a failing panic-capable interface method"
                                    | None ->
                                        setProblem flowState <| Some "MIR039 invalid panic interface invoke signature"
                                | _ ->
                                    setProblem flowState
                                    <| Some "MIR039 panic invoke requires a failing panic-capable interface method"
                            | Some(MirInvokeFailurePanic(target, arguments, success, failure, panic)) when
                                ids.Contains(BlockId.value success)
                                && ids.Contains(BlockId.value failure)
                                && ids.Contains(BlockId.value panic)
                                && dedicatedPanicEdges block.Id success failure panic
                                && (expectedPhase = SemanticGeneric
                                    || expectedPhase = Instantiated
                                    || panicFunctions.Contains target)
                                && panicContinuation panic
                                ->
                                match Map.tryFind target signatures with
                                | Some(modes, types, resultType, Some _) ->
                                    let callValue =
                                        { Kind = MirCall(target, arguments)
                                          Type = resultType }

                                    match
                                        verifyInvokeArguments
                                            block.Id
                                            assigned
                                            facts
                                            (Map.tryFind target functionRoles |> Option.defaultValue [])
                                            modes
                                            types
                                            arguments,
                                        ownership available callValue
                                    with
                                    | Ok(), Ok nextAvailable when propagate ->
                                        merge success (assigned, nextAvailable, facts)
                                        merge failure (assigned, nextAvailable, facts)
                                        merge panic (assigned, nextAvailable, facts)
                                    | Ok(), Ok _ -> ()
                                    | Error value, _
                                    | _, Error value -> setProblem flowState <| Some value
                                | _ ->
                                    setProblem flowState
                                    <| Some "MIR039 panic invoke requires a failing panic-capable function"
                            | Some(MirCallableInvoke(callable, arguments, success, failure, panic)) when
                                ids.Contains(BlockId.value success)
                                && (failure |> Option.forall (BlockId.value >> ids.Contains))
                                && (panic |> Option.forall (BlockId.value >> ids.Contains))
                                && (match failure, panic with
                                    | Some failed, Some panicked ->
                                        dedicatedPanicEdges block.Id success failed panicked
                                        && panicContinuation panicked
                                    | Some failed, None -> dedicatedEdges block.Id success failed
                                    | None, Some panicked ->
                                        dedicatedEdges block.Id success panicked && panicContinuation panicked
                                    | None, None -> false)
                                ->
                                match Map.tryFind callable.Type typeDefinitions with
                                | Some { Kind = MirCallable contract } when
                                    contract.FailureType.IsSome = failure.IsSome && contract.NoPanic = panic.IsNone
                                    ->
                                    let callValue =
                                        { Kind = MirCallableCall(callable, arguments)
                                          Type = contract.ResultType }

                                    match
                                        verifyInvokeArguments
                                            block.Id
                                            assigned
                                            facts
                                            [ Ordinary ]
                                            [ contract.Invocation ]
                                            [ callable.Type ]
                                            [ callable ],
                                        verifyInvokeArguments
                                            block.Id
                                            assigned
                                            facts
                                            (List.replicate contract.ParameterModes.Length Ordinary)
                                            contract.ParameterModes
                                            contract.ParameterTypes
                                            arguments,
                                        ownership available callValue
                                    with
                                    | Ok(), Ok(), Ok nextAvailable when propagate ->
                                        merge success (assigned, nextAvailable, facts)

                                        failure
                                        |> Option.iter (fun target -> merge target (assigned, nextAvailable, facts))

                                        panic
                                        |> Option.iter (fun target -> merge target (assigned, nextAvailable, facts))
                                    | Ok(), Ok(), Ok _ -> ()
                                    | Error value, _, _
                                    | _, Error value, _
                                    | _, _, Error value -> setProblem flowState <| Some value
                                | _ ->
                                    setProblem flowState
                                    <| Some
                                        $"MIR079 invalid callable invoke contract type #{TypeId.value callable.Type}"
                            | Some(MirTryResult(result, okCase, success, errorCase, failure)) when
                                ids.Contains(BlockId.value success)
                                && ids.Contains(BlockId.value failure)
                                && dedicatedEdges block.Id success failure
                                ->
                                match Map.tryFind okCase cases, Map.tryFind errorCase cases with
                                | Some(okOwner, ok), Some(errorOwner, error) when
                                    okOwner = result.Type
                                    && errorOwner = result.Type
                                    && okCase <> errorCase
                                    && (match result.Kind with
                                        | MirLoadLocal _ -> true
                                        | _ -> false)
                                    && (Map.tryFind result.Type typeDefinitions
                                        |> Option.exists (fun definition ->
                                            validResultApplication result.Type
                                            && definition.Kind = MirUnion
                                            && ok.Fields.Length = 1
                                            && error.Fields.Length = 1
                                            && (definition.Cases |> List.map _.CaseId |> Set.ofList) = Set.ofList
                                                [ okCase; errorCase ]))
                                    ->
                                    match verify block.Id assigned facts result, ownership available result with
                                    | Ok(), Ok nextAvailable when propagate ->
                                        merge success (assigned, nextAvailable, Set.add (result, okCase) facts)

                                        merge failure (assigned, nextAvailable, Set.add (result, errorCase) facts)
                                    | Ok(), Ok _ -> ()
                                    | Error value, _
                                    | _, Error value -> setProblem flowState <| Some value
                                | _ -> setProblem flowState <| Some "MIR038 invalid try Result edges"
                            | Some(MirGoto target) when ids.Contains(BlockId.value target) ->
                                if propagate then
                                    merge target (assigned, available, facts)
                            | Some(MirBranch(condition, whenTrue, whenFalse)) when
                                condition.Type = builtins.Bool
                                && ids.Contains(BlockId.value whenTrue)
                                && ids.Contains(BlockId.value whenFalse)
                                ->
                                match verify block.Id assigned facts condition, ownership available condition with
                                | Error value, _
                                | _, Error value -> setProblem flowState <| Some value
                                | Ok(), Ok nextAvailable when propagate ->
                                    match condition.Kind with
                                    | MirCaseTest(receiver, caseId) ->
                                        merge
                                            whenTrue
                                            (assigned, nextAvailable, factsWhenCaseTrue facts receiver caseId)

                                        merge
                                            whenFalse
                                            (assigned, nextAvailable, factsWhenCaseFalse facts receiver caseId)
                                    | _ ->
                                        merge whenTrue (assigned, nextAvailable, facts)
                                        merge whenFalse (assigned, nextAvailable, facts)
                                | Ok(), Ok _ -> ()
                            | Some MirUnreachable -> ()
                            | None -> setProblem flowState <| Some "MIR014 block has no terminator"
                            | Some(MirInvoke(target, _, _, _)) ->
                                let targetName =
                                    body.ImportedFunctions
                                    |> List.tryFind (fun function' -> function'.FunctionId = target)
                                    |> Option.map _.Name
                                    |> Option.defaultValue "<local>"

                                setProblem flowState
                                <| Some
                                    $"MIR015 invalid {expectedPhase} failing invoke target {FunctionId.value target} {targetName} panic={panicFunctions.Contains target}"
                            | Some(MirInvokeFailurePanic(target, _, _, _, _)) ->
                                setProblem flowState
                                <| Some
                                    $"MIR015 invalid {expectedPhase} failing panic invoke target {FunctionId.value target}"
                            | Some(MirCallableInvoke(callable, _, _, _, _)) ->
                                setProblem flowState
                                <| Some
                                    $"MIR079 invalid {expectedPhase} callable invoke type #{TypeId.value callable.Type}"
                            | Some(MirCheckedBinaryFailure(_, operation, _, _, _, _, _, _, _, _, _)) ->
                                setProblem flowState
                                <| Some $"MIR015 invalid {expectedPhase} typed checked operation {operation}"
                            | _ ->
                                setProblem flowState
                                <| Some $"MIR015 invalid {expectedPhase} terminator {block.Terminator}"

                    for instructionIndex, instruction in block.Instructions |> List.indexed do
                        checkInstruction state instructionIndex instruction

                    checkTerminator state

                let parameterAssignments = parameterLocals

                incoming.Add(function'.Blocks.Head.Id, (parameterAssignments, parameterAssignments, Set.empty))

                queue.Enqueue function'.Blocks.Head.Id

                while queue.Count > 0 && flowState.Problem.IsNone do
                    let blockId = queue.Dequeue()
                    reached.Add blockId |> ignore
                    let assigned, available, facts = incoming[blockId]
                    simulate true false blocks[blockId] assigned available facts

                if flowState.Problem.IsNone then
                    for KeyValue((source, target), (available, facts)) in outgoing do
                        let _, joined, _ = incoming[target]

                        match firstUnresolvedOwner facts available joined with
                        | Some local ->
                            setProblem flowState
                            <| Some
                                $"MIR055 MustDrop owner {LocalId.value local} in function {FunctionId.value function'.FunctionId} escapes edge {BlockId.value source}->{BlockId.value target}"
                        | None -> ()

                if flowState.Problem.IsNone then
                    let allAssigned = locals |> Map.toSeq |> Seq.map fst |> Set.ofSeq

                    // Each block is checked once against its final state and reads no other
                    // block's check. The passes run in list order and, only when one fails, run
                    // again from an empty problem cell over the blocks in point order (decision
                    // DS1; reached blocks first, then unreached ones). Each pass stops at the
                    // first block that records a problem, so the reported block is the first
                    // failing block in point order; within that block the simulation's own
                    // recording rules decide which problem is kept, and an invariant problem in
                    // an earlier block is reported before a rule in a later one.
                    let postPasses (blocks: MirBlock list) =
                        for block in blocks do
                            if flowState.Problem.IsNone && reached.Contains block.Id then
                                let assigned, available, facts = incoming[block.Id]
                                simulate false true block assigned available facts

                        for block in blocks do
                            if flowState.Problem.IsNone && not (reached.Contains block.Id) then
                                simulate false false block allAssigned allAssigned Set.empty

                    postPasses function'.Blocks

                    if flowState.Problem.IsSome then
                        flowState.Problem <- None
                        flowState.Rule <- None

                        postPasses (
                            MirDiagnosticOrder.sortBlocks
                                (MirDiagnosticOrder.pointOrder context.Types.Body function')
                                function'.Blocks
                        )

                // The boundary solver ran first and seeded the flow state, so its problem is
                // the reported one; only the solver can classify it as a source violation.
                match boundaryProblem, flowState.Problem with
                | Some boundary, _ -> Error(BorrowDiagnostics.rejection boundary boundaryWitnesses)
                | None, Some value ->
                    Error(
                        BorrowDiagnostics.rejection
                            value
                            { Borrows = []
                              Suspensions = []
                              Rules = Option.toList flowState.Rule }
                    )
                | None, None -> Ok()

    /// One body's verification. A body with a malformed value is rejected first, before any
    /// binding of the verification reads a value's kind (MirValueVerification.malformedFunction,
    /// ruling BP-R93).
    let verifyFunction checkWork (context: MirFunctionVerificationFacts) (function': MirFunction) =
        if MirValueVerification.malformedFunction function' then
            Error(InvariantViolation MirValueVerification.malformedValueMessage)
        else
            verifyWellFormed checkWork context function'

    /// The fingerprint of the catalogs every SemanticGeneric function's verification reads besides its
    /// own slice: the body-free FlowEnvironment and the borrow environment. It forces the shared
    /// boundary-loan program at this fixed point, before any function is verified, so whether a
    /// function's product is reused never moves that program's work into another function; the
    /// fingerprint itself is spelled only by a retained product's key.
    let environmentDigest (context: MirFunctionVerificationFacts) =
        let loans = context.BoundaryLoans.Value

        lazy
            (StructuralFingerprint.ofValue (flowEnvironment context, MirBorrow.environmentFingerprint loans)
             |> ContentHash.value)

    // Every other shared verification state a function's compute may touch (ruling R95).
    let private sharedRequests (context: MirFunctionVerificationFacts) =
        let substitution = context.Dispatch.Substitution

        substitution.SubstitutionRequests,
        substitution.ConstantNormalizationRequests,
        substitution.ConstantFailures.Count,
        context.Crossing.Queries

    let private header (function': MirFunction) = { function' with Blocks = [] }

    // A read is covered when the key hashed what it returned: a contract read by the FlowEnvironment's
    // header of the same function, a body read by the created-closure rows of the key.
    let private coveredReads
        (context: MirFunctionVerificationFacts)
        closures
        (contracts: (FunctionId * MirFunction option) list)
        (bodies: (FunctionId * MirFunction option) list)
        =
        (contracts
         |> List.forall (fun (target, row) ->
             Option.map header (Map.tryFind target context.Types.Functions) = Option.map header row))
        && (bodies
            |> List.forall (fun (target, row) ->
                List.contains target closures
                && Map.tryFind target context.Types.Functions = row))

    let private covered (context: MirFunctionVerificationFacts) closures (reads: MirReadLog) =
        coveredReads context closures reads.Contracts reads.Bodies

    /// Validates one speculative outcome against the shared verification state at this
    /// function's canonical point and, when valid, replays its whole effect there
    /// (PERF-PARALLEL-001 T5.3): the R78 receipt must be current for the shared constant
    /// budget, every recorded crossing root replayed against the shared crossing facts
    /// in recorded order must answer as the task observed (that replay spends exactly
    /// the serial queries), and a written catalog fork is never accepted. A valid
    /// outcome's receipt then spends through the same budget owner, its charges
    /// replay through `work`, its constant failures append at this position and the
    /// shared request counters advance by its deltas. An invalid outcome is discarded:
    /// its charges are never replayed and its receipt never spent, so the caller's
    /// serial verification of the function is exact by construction (its crossing
    /// prefix is already the serial one, answered from the replayed memo).
    ///
    /// A crossing ceiling the replay crosses is this function's serial crossing, but
    /// it must not fire here, before any of the function's charges have replayed, or
    /// the failed request's terminal work would be smaller than the serial one
    /// (REVMIR-r1 RM-1). The node and edge ceilings raise before the staged batch
    /// commits, leaving the shared state untouched, so such a raise is a discard: the
    /// serial verification re-queries from the replayed memo and raises at its own
    /// query with its own prefix charges. The fixed-point work ceiling would raise
    /// after its batch committed, leaving a partial memo the serial verification could
    /// consume without raising; a probe query tells the two apart (a clean state
    /// raises again, a committed batch answers) and only the latter re-raises here.
    let applySpeculation
        (work: MirWork)
        (context: MirFunctionVerificationFacts)
        (speculation: MirVerificationSpeculation)
        =
        let substitution = context.Dispatch.Substitution

        if
            speculation.WroteCatalogs
            || speculation.CrossingQueries <> int64 speculation.CrossingRoots.Length
            || not (Meta.constantWorkCurrent substitution.ConstantBudget speculation.Receipt)
        then
            false
        else
            let mutable answered = true
            let mutable ceiling: ExceptionDispatchInfo option = None
            let roots = Array.ofList speculation.CrossingRoots
            let mutable index = 0

            while answered && ceiling.IsNone && index < roots.Length do
                let root, expected = roots[index]

                try
                    answered <- MirFacts.queryCrossingFacts context.Crossing root = expected
                with :? InvalidOperationException as error when
                    error.Message.StartsWith("BND001 crossing-fact", StringComparison.Ordinal) ->
                    // The serial crossing of this function, reached by replay (RM-1 in
                    // the doc comment above): discard when the shared state is clean,
                    // re-raise when the raised batch already committed.
                    try
                        MirFacts.queryCrossingFacts context.Crossing root |> ignore
                        ceiling <- Some(ExceptionDispatchInfo.Capture error)
                    with :? InvalidOperationException as probe when
                        probe.Message.StartsWith("BND001 crossing-fact", StringComparison.Ordinal) ->
                        answered <- false

                index <- index + 1

            match ceiling with
            | Some failure ->
                failure.Throw()
                false
            | None when not answered -> false
            | None when not (Meta.tryReplayConstantWork substitution.ConstantBudget speculation.Receipt) -> false
            | None ->
                work.Traces.Replay speculation.Charges

                substitution.SubstitutionRequests <-
                    substitution.SubstitutionRequests + speculation.SubstitutionRequests

                substitution.ConstantNormalizationRequests <-
                    substitution.ConstantNormalizationRequests
                    + speculation.ConstantNormalizationRequests

                substitution.ConstantFailures.AddRange speculation.ConstantFailures
                true

    /// One SemanticGeneric function's verification as its `Verified(function)` product
    /// (PERF-IDENTITY-001 T4.8): reused when the executor retains a product under the same key,
    /// else computed; `functions-verified` counts computes, transient ones included. The key is
    /// `Verified:<package>@<target>/<function key digest>@<input hash>` (rulings R93, R101),
    /// `package` the identity package of the program being verified.
    let verifiedFunction
        (family: MirVerifiedFamily)
        (package: string)
        (environment: Lazy<string>)
        checkWork
        context
        // A validated speculative outcome of this function's verification
        // (PERF-PARALLEL-001 T5.3), consumed by the product's compute the way
        // `contractsProduct` consumes a precompute: on a product hit it is ignored.
        (precompute: (MirWork * MirVerificationSpeculation) option)
        (function': MirFunction)
        =
        let families = family.Families
        let mutable computed = false

        let closures = MirFacts.createdClosures function'

        let closureRows =
            closures |> List.map (fun target -> Map.tryFind target context.Types.Functions)

        let key () =
            let slice =
                Map.tryFind (function'.FunctionId, function'.BodyId) context.ConstantParametersByBody,
                Map.tryFind function'.FunctionId context.ProtectedOwnersByFunction,
                (context.StructureFor function').MutableLocals,
                context.Types.Body.CanonicalDisjointFunctionIds.Contains function'.FunctionId,
                Map.tryFind function'.FunctionId context.BoundaryLoans.Value.AggregateProjectionStores

            let input =
                StructuralFingerprint.ofValue (
                    environment.Value,
                    function',
                    closureRows,
                    MirFacts.sharingDigest (function' :: List.choose id closureRows),
                    slice
                )
                |> ContentHash.value

            "Verified:"
            + package
            + "@"
            + family.Unit
            + "/"
            + FunctionKeys.digest function'.StableKey
            + "@"
            + input

        families.Product(
            key,
            (fun () ->
                computed <- true
                families.Count "functions-verified"
                context.BorrowReads.Clear()
                let before = sharedRequests context

                let result, readsCovered =
                    match precompute with
                    | Some(work, speculation) when applySpeculation work context speculation ->
                        families.Count "functions-verified-speculative"

                        speculation.Result,
                        coveredReads context closures speculation.ContractReads speculation.BodyReads
                    | Some _ ->
                        families.Count "functions-verified-speculative-discarded"

                        verifyFunction checkWork context function', covered context closures context.BorrowReads
                    | None -> verifyFunction checkWork context function', covered context closures context.BorrowReads

                if Result.isError result || sharedRequests context <> before || not readsCovered then
                    families.Count "functions-verified-transient"
                    families.MarkTransient()

                result),
            StructuralFingerprint.ofValue
        )
        |> fun reused ->
            match family.Recheck with
            | Some recheck when not computed ->
                let fresh = verifyFunction recheck context function'

                if fresh = reused then
                    reused
                else
                    Error(
                        InvariantViolation
                            $"MIR088 the reused Verified product of {FunctionKeys.text function'.StableKey} differs from its recomputation"
                    )
            | _ -> reused
