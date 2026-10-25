// What this file is:
// MirResultOrigins is the independent result-contract verifier (BORROW-CLOSEOUT-002 C12, ruling
// CO-R141/CO-R144): it recomputes, from each MIR body alone, the parameter-storage origins a
// returned, failed or retained value can carry, and checks the function's published contract
// covers them (MIR090).
// What it does:
// A forward origin dataflow over each body-bearing function: every place holds a set of origins
// (boundary root, projection path, kind: shared, exclusive, backing, transfer). Calls compose
// the callee's published descriptor over the argument places; undescribed callees yield the
// caller-default top. At MirReturn/MirFail exits and for Change inputs at exit (retention), each
// computed origin must be covered by a contract fact whose target and source paths are prefixes
// of the computed ones with a compatible kind. An undescribed contract (CO-R143: it states no
// result fact) is checked against the caller-default envelope instead: only a frame-local origin
// fires there.
// Why and how:
// Soundness defect #15 published `Owned` over a borrowing body and no verifier fired, because
// BorrowExports.verifyResultContract re-runs the inference that produced the contract. This file
// therefore shares no origin computation with MirRelationInference, BorrowRecovery or
// MirStoreRecovery: it sits before them in the fsproj compile order (calling them does not
// compile), and a source-scan test pins the exclusion. It shares only the MIR model, the
// BoundaryRelations vocabulary, MirRelationCatalog type facts and callee published contracts
// (modular, as C6's MirTakeRetention: each callee is verified in its own turn). MirAdmission
// runs it as a check Production skips (Shadow records, Paranoid rejects; decision VC1), charged
// to verify-work. A fire on a user program is an inference defect, never a user error.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

module internal MirResultOrigins =
    type OriginKind =
        | SharedKind
        | ExclusiveKind
        | BackingKind
        | TransferKind
        // The caller-default top of an undescribed callee: the value may borrow or be
        // backed by the source, and a correct contract states one of those facts.
        | TopKind

    type OriginRoot =
        | Boundary of BoundaryRoot
        | FrameLocal

    type Origin =
        { Root: OriginRoot
          Path: string list
          Kind: OriginKind }

    type Sink =
        | ResultSink
        | FailureSink
        | RetentionSink of BoundaryPlace

    type Finding =
        { FunctionId: FunctionId
          Sink: Sink
          Target: string list
          Origin: Origin }

    type private Callee =
        { Descriptor: RelationDescriptor
          HasReceiver: bool }

    type private Inputs =
        { CheckWork: unit -> unit
          Builtins: BuiltinTypes
          Copy: TypeId -> bool
          Catalog: RelationInferenceCatalog
          Definitions: Map<TypeId, MirTypeDefinition>
          FixedArrays: Map<TypeId, MirFixedArray>
          Callees: Map<FunctionId, Callee>
          // Field and case names over template and applied ids too (the catalog's maps are
          // keyed by the ids of the definitions it was built from; applied bodies use the
          // application's remapped ids, whose names are the template's).
          FieldNames: Map<FieldId, string>
          Cases: Map<CaseId, MirCaseDefinition>
          // The template id of each application/constructor id a body uses (builtin
          // applications such as Span[T] have no definition of their own here).
          TemplateOf: Map<TypeId, TypeId> }

    // Whether a type's values can carry a borrow, backing or callable dependency, by kind:
    // view and owner kinds carry; aggregates carry what their fields carry; a fixed array
    // carries what its element carries. A type with no definition here may carry when the
    // catalog names it a carrier or it is not Copy; a Copy builtin scalar cannot.
    let private carriesType (inputs: Inputs) (root: TypeId) =
        let rec carries (visiting: Set<TypeId>) typeId =
            inputs.CheckWork()

            if visiting.Contains typeId then
                false
            else
                match Map.tryFind typeId inputs.Definitions with
                | Some definition ->
                    match definition.Kind with
                    // An opaque value carries exactly what its representation carries
                    // (HashState over i32 carries nothing).
                    | MirOpaque representation -> carries (visiting.Add typeId) representation
                    | MirView _
                    | MirMutView _
                    | MirSpan _
                    | MirMutableSpan _
                    | MirViewStruct
                    | MirCallable _
                    | MirBox _
                    | MirList _
                    | MirOwnedArray _
                    | MirShared _
                    | MirWeak _
                    | MirSmallList _
                    | MirSmallListIterator _
                    | MirErasedInterface _ -> true
                    | _ ->
                        let visiting = visiting.Add typeId

                        definition.Fields @ (definition.Cases |> List.collect _.Fields)
                        |> List.exists (fun field -> carries visiting field.Type)
                | None ->
                    match Map.tryFind typeId inputs.FixedArrays with
                    | Some fixedArray -> carries visiting fixedArray.ElementTypeId
                    | None ->
                        // No definition in this snapshot (a builtin or an applied type):
                        // a raw-pointer application is an unsafe Copy handle and carries
                        // no relation; any other application resolves through its
                        // template; a catalog carrier (StringView and friends) or
                        // anything that is not a Copy scalar may carry. An applied Span
                        // is Copy but no scalar, so it stays a carrier.
                        match Map.tryFind typeId inputs.TemplateOf with
                        | Some template when
                            template = inputs.Builtins.Ptr
                            || template = inputs.Builtins.MutPtr
                            || template = inputs.Builtins.NullablePtr
                            || template = inputs.Builtins.NullableMutPtr
                            || template = inputs.Builtins.OutPtr
                            ->
                            false
                        | Some template when Map.containsKey template inputs.Definitions ->
                            carries (visiting.Add typeId) template
                        | _ ->
                            inputs.Catalog.RelationTypes.Contains typeId
                            || inputs.Catalog.ViewTypes.Contains typeId
                            || inputs.Catalog.AllocationBackedTypes.Contains typeId
                            || inputs.Catalog.CallableTypes.Contains typeId
                            || not (OwnershipObligations.isCopyScalar inputs.Builtins typeId)

        carries Set.empty root

    // Whether a type's values can carry exclusive authority (a mutable view of
    // storage), by kind: only the mutable-view kinds do; aggregates carry what
    // their fields carry. An unknown type keeps the exclusive reading.
    let private carriesExclusive (inputs: Inputs) (root: TypeId) =
        let rec carries (visiting: Set<TypeId>) typeId =
            inputs.CheckWork()

            if visiting.Contains typeId then
                false
            else
                match Map.tryFind typeId inputs.Definitions with
                | Some definition ->
                    match definition.Kind with
                    | MirOpaque representation -> carries (visiting.Add typeId) representation
                    | MirMutView _
                    | MirMutableSpan _ -> true
                    | _ ->
                        let visiting = visiting.Add typeId

                        definition.Fields @ (definition.Cases |> List.collect _.Fields)
                        |> List.exists (fun field -> carries visiting field.Type)
                | None ->
                    match Map.tryFind typeId inputs.FixedArrays with
                    | Some fixedArray -> carries visiting fixedArray.ElementTypeId
                    | None ->
                        // A builtin application by its template id: the mutable-view
                        // templates carry exclusive authority; the shared-view ones
                        // and the raw-pointer handles (unsafe copies, not views) do
                        // not; any other template resolves to its definition.
                        match Map.tryFind typeId inputs.TemplateOf with
                        | Some template when
                            template = inputs.Builtins.MutView || template = inputs.Builtins.MutableSpan
                            ->
                            true
                        | Some template when
                            template = inputs.Builtins.View
                            || template = inputs.Builtins.Span
                            || template = inputs.Builtins.StringView
                            || template = inputs.Builtins.Ptr
                            || template = inputs.Builtins.MutPtr
                            || template = inputs.Builtins.NullablePtr
                            || template = inputs.Builtins.NullableMutPtr
                            || template = inputs.Builtins.OutPtr
                            ->
                            false
                        | Some template -> carries (visiting.Add typeId) template
                        | None -> true

        carries Set.empty root

    // A value's origins keyed by the path inside the value that carries them.
    type private Pairs = Set<string list * Origin>

    // Origins stored at a place (local, projection path).
    type private State = Map<LocalId * string list, Set<Origin>>
    // ---------------------------------------------------------------- coverage

    let private isPrefix (prefix: string list) (path: string list) =
        let rec loop prefix path =
            match prefix, path with
            | [], _ -> true
            | step :: rest, head :: tail when step = head -> loop rest tail
            | _ -> false

        loop prefix path

    /// Whether one contract fact covers an origin: target and source prefix rules and the kind
    /// table of the design note (an exclusive fact may cover a shared origin; backing and
    /// transfer origins need a BackedBy; a PriorBackedBy covers the token place's exclusive
    /// upper bound and its backing).
    let coversFact (target: string list) (origin: Origin) (relation: BoundaryRelation) =
        let sourceCovers (source: BoundaryPlace) =
            match origin.Root with
            | FrameLocal -> false
            | Boundary root -> source.Root = root && isPrefix source.Path origin.Path

        let covered (factTarget: BoundaryPlace) kinds (sources: BoundaryPlace list) =
            factTarget.Root = ResultRoot
            && isPrefix factTarget.Path target
            && (origin.Kind = TopKind || List.contains origin.Kind kinds)
            && List.exists sourceCovers sources

        match relation with
        | SharedBorrow(factTarget, sources) -> covered factTarget [ SharedKind ] sources
        | ExclusiveBorrow(factTarget, sources) -> covered factTarget [ SharedKind; ExclusiveKind ] sources
        | BackedBy(factTarget, sources) -> covered factTarget [ BackingKind; TransferKind ] sources
        | GenerationBound(factTarget, source) -> covered factTarget [ BackingKind ] [ source ]
        | PriorBackedBy(factTarget, source) -> covered factTarget [ ExclusiveKind; BackingKind ] [ source ]
        | Owned _
        | InvalidatedBy _
        | RetainedUntil _
        | Disjoint _
        | NoSuspendWhileLive _
        | CrossingRequirement _
        | FailureRelation _ -> false

    /// Whether the published descriptor covers one origin at a sink. An undescribed contract
    /// (UnspecifiedRelationDescriptor), and a stated (Explicit) contract that states no result
    /// fact, read by the caller default (CO-R143, CALLER-DEFAULT1): its envelope contains every
    /// boundary origin but no frame-local one — this is also the reading of a generic template
    /// whose result is decided at each application. An inferred (Verified) contract is exact
    /// even when it states no fact (inference proving independence claims exactly that), and so
    /// is every contract that states a result fact, `.Independent` included — that exactness is
    /// what catches defect #15, whose inferred summary stated Owned over a borrowing body. The
    /// failure sink with no failure facts is the FR1 owned ceiling: exact. A whole-value
    /// transfer origin (a Take input moved into the exit value) is owned data: only a borrow
    /// or backing *into* its storage (a non-empty origin path) needs a stated fact.
    let covers
        (storageRoots: Set<BoundaryRoot>)
        (isTemplate: bool)
        (state: ContractState)
        (descriptor: RelationDescriptor)
        (sink: Sink)
        (target: string list)
        (origin: Origin)
        =
        let relations = RelationDescriptor.relations descriptor

        let resultFacts =
            relations
            |> List.filter (function
                | FailureRelation _ -> false
                | _ -> true)

        let hasResultFact =
            resultFacts
            |> List.exists (fun relation ->
                RelationDescriptor.places relation
                |> List.tryHead
                |> Option.exists (fun place -> place.Root = ResultRoot))

        let hasFailureFact =
            relations
            |> List.exists (function
                | FailureRelation _ -> true
                | _ -> false)

        // A generic template that states no result fact is decided at each application
        // (TEMPLATE-RESULT1): like an Explicit contract with no result fact, it reads by
        // the caller default (CO-R143). A stated `.Independent` states Owned, a result
        // fact, so it stays exact.
        let callerDefault =
            RelationDescriptor.isUnspecified descriptor
            || (state = Explicit && not hasResultFact)
            || (isTemplate && not hasResultFact && not hasFailureFact)

        // A transfer origin names a value moved out of a consumed (Take) input: at an
        // exit it is owned data at any path, because nothing of that input stays
        // behind (a view *into* its storage is minted by a call as backing, never as
        // a transfer). Retention into a Change input is narrower: only the
        // whole-input transfer is the caller's own value coming back.
        let transfer = origin.Kind = TransferKind && origin.Root <> FrameLocal
        let wholeTransfer = transfer && List.isEmpty origin.Path

        // Backing from an `in storage` allocator is the caller-default reading of every
        // contract (the caller supplies the allocator to back the function's
        // allocations, EL1/G10B): it never needs a stated fact. A Top origin rooted
        // at the allocator is that backing (an allocator lends no borrow).
        let storageBacking =
            (origin.Kind = BackingKind || origin.Kind = TopKind)
            && match origin.Root with
               | Boundary root -> storageRoots.Contains root
               | FrameLocal -> false

        match storageBacking, sink with
        | true, _ -> true
        | false, RetentionSink held ->
            let noRetentionFact = not (relations |> List.exists RelationDescriptor.isRetention)

            if callerDefault || (state = Explicit && noRetentionFact) || wholeTransfer then
                origin.Root <> FrameLocal
            else
                relations
                |> List.exists (fun relation ->
                    match relation with
                    | BackedBy(factTarget, sources) when RelationDescriptor.isRetention relation ->
                        factTarget.Root = held.Root
                        && isPrefix factTarget.Path held.Path
                        && List.contains origin.Kind [ BackingKind; TransferKind; SharedKind; ExclusiveKind; TopKind ]
                        && sources
                           |> List.exists (fun source ->
                               match origin.Root with
                               | FrameLocal -> false
                               | Boundary root -> source.Root = root && isPrefix source.Path origin.Path)
                    | _ -> false)
        | false, FailureSink ->
            if callerDefault || transfer then
                origin.Root <> FrameLocal
            else
                RelationDescriptor.failure descriptor
                |> RelationDescriptor.relations
                |> List.exists (coversFact target origin)
        | false, ResultSink ->
            if callerDefault || transfer then
                origin.Root <> FrameLocal
            else
                resultFacts |> List.exists (coversFact target origin)

    // ---------------------------------------------------------------- the dataflow

    // Contract paths are shallow; an origin path widened to this prefix stays coverable by
    // every fact that covered the untruncated path (its source is a prefix of both), and the
    // bound keeps recursive generic types from minting unbounded path chains in the fixpoint.
    let private maxPath = 8

    let private truncate (path: string list) =
        if path.Length > maxPath then
            List.truncate maxPath path
        else
            path

    type private Flow =
        { Inputs: Inputs
          Function: MirFunction
          // Argument position (receiver at 0) of each parameter local, and its boundary root.
          Roots: Map<LocalId, BoundaryRoot>
          ChangeLocals: Map<LocalId, BoundaryRoot>
          InvokeResults: Dictionary<BlockId, Pairs * Pairs> }

    let private fieldName (inputs: Inputs) (field: FieldId) =
        inputs.FieldNames
        |> Map.tryFind field
        |> Option.defaultValue $"field#{FieldId.value field}"

    // The boundary path steps of a case payload field, in the vocabulary contract paths
    // and `boundaryTypeAt` use: the case name alone for a single-field case, then the
    // field name when a case has several fields.
    let private caseSteps (inputs: Inputs) (case: CaseId) (field: FieldId) =
        match Map.tryFind case inputs.Cases with
        | Some definition when definition.Fields.Length = 1 -> [ definition.Name ]
        | Some definition -> [ definition.Name; fieldName inputs field ]
        | None -> [ fieldName inputs field ]

    let private caseFieldSteps (definition: MirCaseDefinition) (field: MirFieldDefinition) =
        if definition.Fields.Length = 1 then
            [ definition.Name ]
        else
            [ definition.Name; field.Name ]

    let private boundaryRootOf (function': MirFunction) (index: int) =
        if function'.HasReceiver && index = 0 then
            ReceiverRoot
        else
            ParameterRoot(index - if function'.HasReceiver then 1 else 0)

    let private seedKind (parameter: MirParameter) =
        match parameter.Role with
        | StorageDestination -> BackingKind
        | Ordinary
        | UsingCapability ->
            match parameter.Mode with
            | Look -> SharedKind
            | Change -> ExclusiveKind
            | Take -> TransferKind

    // The place a value names, through passes, transfers, fields and case payloads.
    let rec private placeOf (inputs: Inputs) (value: MirValue) : (LocalId * string list) option =
        match value.Kind with
        | MirLoadLocal local -> Some(local, [])
        | MirField(nested, field) ->
            placeOf inputs nested
            |> Option.map (fun (local, path) -> local, truncate (path @ [ fieldName inputs field ]))
        | MirCasePayload(nested, case, field, _) ->
            placeOf inputs nested
            |> Option.map (fun (local, path) -> local, truncate (path @ caseSteps inputs case field))
        | MirPass(_, _, _, _, nested)
        | MirTransfer(_, _, nested)
        | MirOpaquePack(_, nested)
        | MirErasedPack(_, _, nested) -> placeOf inputs nested
        | _ -> None

    // Loading a place: origins stored deeper keep their relative path; origins stored at an
    // ancestor project into that storage along the remaining steps.
    let private loadPlace (state: State) (local: LocalId, path: string list) : Pairs =
        state
        |> Map.toSeq
        |> Seq.collect (fun ((storedLocal, stored), origins) ->
            if storedLocal <> local then
                Seq.empty
            elif isPrefix stored path then
                let suffix = List.skip stored.Length path

                origins
                |> Seq.map (fun origin ->
                    [],
                    { origin with
                        Path = truncate (origin.Path @ suffix) })
            elif isPrefix path stored then
                origins |> Seq.map (fun origin -> List.skip path.Length stored, origin)
            else
                Seq.empty)
        |> Set.ofSeq

    // A whole-value origin of an aggregate expands to the type's relation-carrying leaves
    // (a struct returned by value carries its fields' dependencies at their own paths). The
    // whole-value pair is kept beside its leaves: projecting the value into a field the leaf
    // walk did not name (a fixed array's storage) reads it. Sinks subsume it (see `report`).
    // The origin path extends along the leaf steps only when the origin's own value has
    // this aggregate's shape (the same struct forwarded); an origin of another shape
    // flattened into this value (a scope a spawn result is computed from) keeps its path.
    let private expandLeaves
        (inputs: Inputs)
        (originType: Origin -> TypeId option)
        (typeId: TypeId)
        (pairs: Pairs)
        : Pairs =
        let carries typeId = carriesType inputs typeId

        let rec leaves (visiting: Set<TypeId>) depth typeId (extend: bool) (target: string list) (origin: Origin) =
            inputs.CheckWork()

            match Map.tryFind typeId inputs.Definitions with
            | Some definition when depth < 8 && not (visiting.Contains typeId) ->
                let fields =
                    [ yield! definition.Fields |> List.map (fun field -> [ field.Name ], field)
                      for case in definition.Cases do
                          yield! case.Fields |> List.map (fun field -> caseFieldSteps case field, field) ]
                    |> List.filter (fun (_, field) -> carries field.Type)

                match fields with
                | [] -> [ target, origin ]
                | fields ->
                    fields
                    |> List.collect (fun (steps, field) ->
                        leaves
                            (visiting.Add typeId)
                            (depth + 1)
                            field.Type
                            extend
                            (target @ steps)
                            (if extend then
                                 { origin with
                                     Path = truncate (origin.Path @ steps) }
                             else
                                 origin))
            | _ -> [ target, origin ]

        pairs
        |> Set.toList
        |> List.collect (fun (target, origin) ->
            if List.isEmpty target then
                let extend =
                    match originType origin with
                    | Some originType -> originType = typeId
                    | None -> true

                (target, origin) :: leaves Set.empty 0 typeId extend target origin
            else
                [ target, origin ])
        |> Set.ofList

    // The type of the value an origin names in its boundary input, when the root is one
    // of this function's inputs (frame-local and environment origins have none here).
    let private originTypeOf (inputs: Inputs) (function': MirFunction) (origin: Origin) =
        let parameterType index =
            function'.Parameters |> List.tryItem index |> Option.map _.Type

        let rootType =
            match origin.Root with
            | FrameLocal -> None
            | Boundary ReceiverRoot -> parameterType 0
            | Boundary(ParameterRoot index) -> parameterType (index + if function'.HasReceiver then 1 else 0)
            | Boundary _ -> None

        rootType
        |> Option.bind (fun rootType ->
            MirRelationCatalog.boundaryTypeAt inputs.CheckWork inputs.Definitions rootType origin.Path)

    // Projecting a value's origins along a path: pairs under a step keep the remainder; a
    // whole-value origin projects into its source storage.
    let private project (step: string) (pairs: Pairs) : Pairs =
        pairs
        |> Set.toList
        |> List.collect (fun (target, origin) ->
            match target with
            | head :: rest when head = step -> [ rest, origin ]
            | [] ->
                [ [],
                  { origin with
                      Path = truncate (origin.Path @ [ step ]) } ]
            | _ -> [])
        |> Set.ofList

    let private projectPath (path: string list) (pairs: Pairs) : Pairs =
        path |> List.fold (fun pairs step -> project step pairs) pairs

    // The origins of one value in a state. A place value reads its storage's origins with no
    // type gate: a Copy array's storage is exactly what a view of it borrows (MirFixedArrayAsSpan
    // over a field place). A non-place Copy value whose type carries no relation (a scalar)
    // carries none. Origins that reach a sink inside a relation-free component are filtered
    // there by type, so scalar plumbing cannot mint a finding.
    let rec private evalValue (flow: Flow) (state: State) (value: MirValue) : Pairs =
        flow.Inputs.CheckWork()

        // A copy-scalar value is a copy wherever it was loaded from: it carries no origin
        // even when the loaded place is parameter storage. Views of that storage have
        // non-scalar types (spans, fixed arrays), so their origins are unaffected.
        if OwnershipObligations.isCopyScalar flow.Inputs.Builtins value.Type then
            Set.empty
        else
            match placeOf flow.Inputs value with
            | Some place ->
                loadPlace state place
                |> expandLeaves flow.Inputs (originTypeOf flow.Inputs flow.Function) value.Type
            | None ->
                if flow.Inputs.Copy value.Type && not (carriesType flow.Inputs value.Type) then
                    Set.empty
                else
                    evalKind flow state value

    and private evalKind (flow: Flow) (state: State) (value: MirValue) : Pairs =
        let eval = evalValue flow state

        let union values =
            values |> List.map eval |> List.fold Set.union Set.empty

        match value.Kind with
        | MirLoadLocal local ->
            loadPlace state (local, [])
            |> expandLeaves flow.Inputs (originTypeOf flow.Inputs flow.Function) value.Type
        | MirField(nested, field) -> eval nested |> project (fieldName flow.Inputs field)
        | MirCasePayload(nested, case, field, _) -> eval nested |> projectPath (caseSteps flow.Inputs case field)
        | MirPass(_, _, _, _, nested)
        | MirTransfer(_, _, nested)
        | MirOpaquePack(_, nested)
        | MirErasedPack(_, _, nested)
        | MirUnary(_, nested)
        | MirFixedArrayRepeat(nested, _)
        | MirAwait nested -> eval nested
        | MirProduct(_, fields)
        | MirClosedThunk(_, fields, _, _, _) ->
            fields
            |> List.map (fun (field, fieldValue) ->
                eval fieldValue
                |> Set.map (fun (target, origin) -> fieldName flow.Inputs field :: target, origin))
            |> List.fold Set.union Set.empty
        | MirSumCase(_, case, values) ->
            let definition = flow.Inputs.Cases |> Map.tryFind case

            values
            |> List.mapi (fun index fieldValue ->
                let steps =
                    match
                        definition
                        |> Option.bind (fun definition -> definition.Fields |> List.tryItem index)
                    with
                    | Some field -> caseFieldSteps definition.Value field
                    | None -> [ string index ]

                eval fieldValue |> Set.map (fun (target, origin) -> steps @ target, origin))
            |> List.fold Set.union Set.empty
        | MirFixedArrayValue values
        | MirStructuredCallbackScope(_, values) -> union values
        | MirCall(target, values) -> callOrigins flow state (Some target) false values
        | MirInterfaceCall(_, _, method, values, _) -> callOrigins flow state (Some method) true values
        | MirCallableCall(callable, values) -> callableOrigins flow state callable values
        | MirInvokeSuccess block ->
            flow.InvokeResults
            |> tryGet block
            |> Option.map fst
            |> Option.defaultValue Set.empty
        | MirInvokeFailure block ->
            flow.InvokeResults
            |> tryGet block
            |> Option.map snd
            |> Option.defaultValue Set.empty
        | MirBinary(left, MirViewReplace, _) -> eval left
        // A scope start: the result is the spawn outcome, whose failure payloads hand
        // the work back; the scope operand is the authority the work is retained
        // under (see valueEffects), not data the result carries.
        | MirBinary(_, (MirRetainedCallbackStart _ | MirScopeSpawn _ | MirStructuredChildStart _), work) -> eval work
        | MirBinary(left, _, right) -> Set.union (eval left) (eval right)
        | MirAtomicOperation(_, _, values)
        | MirIntegerNamed(_, values)
        | MirFloatOperation(_, values) -> union values
        | MirCaseTest(nested, _) -> eval nested
        | MirScratchAllocator _ ->
            Set.singleton (
                [],
                { Root = FrameLocal
                  Path = []
                  Kind = BackingKind }
            )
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

    and private tryGet (key: BlockId) (table: Dictionary<BlockId, Pairs * Pairs>) =
        match table.TryGetValue key with
        | true, value -> Some value
        | _ -> None

    // The argument values of a call by callee argument position (receiver at 0): a MirPass
    // names its position; anything else keeps list order.
    and private argumentsByPosition (values: MirValue list) =
        values
        |> List.mapi (fun index value ->
            match value.Kind with
            | MirPass(position, _, _, _, _) -> position, value
            | _ -> index, value)
        |> Map.ofList

    // Caller-default top: every origin any argument carries, at the whole result,
    // re-kinded Top — an undescribed callee may borrow or be backed by a source, and
    // inference states the kind it derives, so any borrow/backing fact covers it.
    and private callerDefault (flow: Flow) (state: State) (values: MirValue list) : Pairs =
        values
        |> List.map (evalValue flow state)
        |> List.fold Set.union Set.empty
        |> Set.map (fun (_, origin) -> [], { origin with Kind = TopKind })

    // Origins a call's result (or, with `failure`, its failure value) carries under the
    // callee's published descriptor: each result fact's sources read at their argument places.
    and private composed (flow: Flow) (state: State) (callee: Callee) (failure: bool) (values: MirValue list) : Pairs =
        let arguments = argumentsByPosition values

        let argumentAt (source: BoundaryPlace) =
            BoundarySignature.rootIndex callee.HasReceiver source
            |> Option.bind (fun position -> Map.tryFind position arguments)

        let readSource kind (target: string list) (source: BoundaryPlace) =
            match argumentAt source with
            | Some argument ->
                evalValue flow state argument
                |> projectPath source.Path
                |> Set.map (fun (_, origin) -> target, { origin with Kind = kind })
            | None ->
                // An environment or unmappable source: the caller default over every argument.
                callerDefault flow state values
                |> Set.map (fun (_, origin) -> target, { origin with Kind = kind })

        let facts =
            if failure then
                RelationDescriptor.failure callee.Descriptor |> RelationDescriptor.relations
            else
                RelationDescriptor.relations callee.Descriptor
                |> List.filter (function
                    | FailureRelation _ -> false
                    | _ -> true)

        facts
        |> List.map (fun relation ->
            match relation with
            | SharedBorrow(target, sources) when target.Root = ResultRoot ->
                sources
                |> List.map (readSource SharedKind target.Path)
                |> List.fold Set.union Set.empty
            | ExclusiveBorrow(target, sources) when target.Root = ResultRoot ->
                sources
                |> List.map (readSource ExclusiveKind target.Path)
                |> List.fold Set.union Set.empty
            | BackedBy(target, sources) when target.Root = ResultRoot ->
                sources
                |> List.map (fun source ->
                    let kind =
                        match argumentAt source with
                        | Some argument ->
                            match argument.Kind with
                            | MirPass(_, Take, _, _, _) -> TransferKind
                            | _ -> BackingKind
                        | None -> BackingKind

                    readSource kind target.Path source)
                |> List.fold Set.union Set.empty
            | GenerationBound(target, source) when target.Root = ResultRoot ->
                readSource BackingKind target.Path source
            | PriorBackedBy(target, source) when target.Root = ResultRoot -> readSource BackingKind target.Path source
            | _ -> Set.empty)
        |> List.fold Set.union Set.empty

    and private callOrigins
        (flow: Flow)
        (state: State)
        (target: FunctionId option)
        (slot: bool)
        (values: MirValue list)
        : Pairs =
        match target |> Option.bind (fun target -> Map.tryFind target flow.Inputs.Callees) with
        | Some callee when not (RelationDescriptor.isUnspecified callee.Descriptor) ->
            let exact = composed flow state callee false values

            if slot then
                // A slot or callable-type contract never makes allocation backing exact
                // (borrowing.md: every such caller assumes it).
                let backingTop =
                    callerDefault flow state values
                    |> Set.map (fun (target, origin) -> target, { origin with Kind = BackingKind })

                Set.union exact backingTop
            else
                exact
        | _ -> callerDefault flow state values

    and private callableOrigins (flow: Flow) (state: State) (callable: MirValue) (values: MirValue list) : Pairs =
        let exact =
            match callable.Kind with
            | MirFunctionAddress target -> callOrigins flow state (Some target) false values
            | _ -> callerDefault flow state (callable :: values)

        let backingTop =
            callerDefault flow state (callable :: values)
            |> Set.map (fun (target, origin) -> target, { origin with Kind = BackingKind })

        Set.union exact backingTop

    // ---------------------------------------------------------------- transfer

    let private storePairs (local: LocalId, path: string list) (pairs: Pairs) (state: State) : State =
        pairs
        |> Set.fold
            (fun state (target, origin) ->
                let place = local, truncate (path @ target)

                state
                |> Map.change place (fun origins -> Some(origins |> Option.defaultValue Set.empty |> Set.add origin)))
            state

    let private killLocal (local: LocalId) (state: State) : State =
        state |> Map.filter (fun (stored, _) _ -> stored <> local)

    // The retention a call performs: value origins the callee keeps in a Change argument's
    // storage, per its descriptor's retention facts; an undescribed callee may keep any
    // argument's origins in any write-capable (Change) argument place.
    let private callRetentionEffects
        (flow: Flow)
        (state: State)
        (target: FunctionId option)
        (values: MirValue list)
        : State =
        let weakStore (argument: MirValue) (path: string list) (pairs: Pairs) (state: State) =
            match placeOf flow.Inputs argument with
            | Some(local, placePath) -> storePairs (local, placePath @ path) pairs state
            | None -> state

        match target |> Option.bind (fun target -> Map.tryFind target flow.Inputs.Callees) with
        | Some callee when not (RelationDescriptor.isUnspecified callee.Descriptor) ->
            let arguments = argumentsByPosition values

            RelationDescriptor.relations callee.Descriptor
            |> List.fold
                (fun state relation ->
                    match relation with
                    | BackedBy(held, sources) when RelationDescriptor.isRetention relation ->
                        match
                            BoundarySignature.rootIndex callee.HasReceiver held
                            |> Option.bind (fun position -> Map.tryFind position arguments)
                        with
                        | Some heldArgument ->
                            sources
                            |> List.fold
                                (fun state source ->
                                    match
                                        BoundarySignature.rootIndex callee.HasReceiver source
                                        |> Option.bind (fun position -> Map.tryFind position arguments)
                                    with
                                    | Some sourceArgument ->
                                        // The callee states this retention as BackedBy: an
                                        // origin retained in owned storage backs it from
                                        // here on (mirroring `composed`'s kind reading).
                                        let kind =
                                            match sourceArgument.Kind with
                                            | MirPass(_, Take, _, _, _) -> TransferKind
                                            | _ -> BackingKind

                                        let pairs =
                                            evalValue flow state sourceArgument
                                            |> projectPath source.Path
                                            |> Set.map (fun (target, origin) -> target, { origin with Kind = kind })

                                        weakStore heldArgument held.Path pairs state
                                    | None -> state)
                                state
                        | None -> state
                    | _ -> state)
                state
        | _ ->
            let origins = callerDefault flow state values

            values
            |> List.fold
                (fun state value ->
                    match value.Kind with
                    | MirPass(_, Change, _, _, _) -> weakStore value [] origins state
                    | _ -> state)
                state

    // Every call inside a value performs its retention in the current state.
    let rec private valueEffects (flow: Flow) (state: State) (value: MirValue) : State =
        flow.Inputs.CheckWork()

        let state =
            match value.Kind with
            | MirCall(target, values) -> callRetentionEffects flow state (Some target) values
            | MirInterfaceCall(_, _, method, values, _) -> callRetentionEffects flow state (Some method) values
            | MirCallableCall(callable, values) -> callRetentionEffects flow state None (callable :: values)
            // A scope start retains the work (and what it carries) in the scope place
            // for the child's life: a weak store of the work origins there.
            | MirBinary(scope, (MirRetainedCallbackStart _ | MirScopeSpawn _ | MirStructuredChildStart _), work) ->
                match placeOf flow.Inputs scope with
                | Some place -> storePairs place (evalValue flow state work) state
                | None -> state
            | _ -> state

        MirValue.children value
        |> List.fold (fun state child -> valueEffects flow state child) state

    let private storeValue
        (flow: Flow)
        (state: State)
        (local: LocalId)
        (path: string list)
        (strong: bool)
        (value: MirValue)
        : State =
        let state = valueEffects flow state value
        let pairs = evalValue flow state value
        let state = if strong then killLocal local state else state
        storePairs (local, path) pairs state

    let private transferInstruction (flow: Flow) (state: State) (instruction: MirInstruction) : State =
        flow.Inputs.CheckWork()

        match instruction with
        | MirInitializeLocal(local, value)
        | MirStoreLocal(local, value)
        | MirSnapshotLocal(local, value) -> storeValue flow state local [] true value
        | MirStoreField(local, fields, value) ->
            let path = fields |> List.map (snd >> fieldName flow.Inputs)
            storeValue flow state local path false value
        | MirEvaluate value
        | MirReserveArgument(_, value) -> valueEffects flow state value
        | MirRetireLocal(local, _)
        | MirStorageDead local -> killLocal local state
        | MirDeclareLocal _
        | MirRegisterCleanup _
        | MirRunCleanups _
        | MirReleaseArgument _
        | MirStorageReclaim _
        | MirCancellationSnapshot _
        | MirSuspendPoint _ -> state

    // An invoke terminator: its retention effects, and its success/failure value origins
    // recorded for MirInvokeSuccess/MirInvokeFailure reads in successor blocks.
    let private transferInvoke
        (flow: Flow)
        (state: State)
        (block: BlockId)
        (target: FunctionId option)
        (slot: bool)
        (values: MirValue list)
        : State =
        let state =
            values |> List.fold (fun state value -> valueEffects flow state value) state

        let state = callRetentionEffects flow state target values

        let success, failure =
            match target |> Option.bind (fun target -> Map.tryFind target flow.Inputs.Callees) with
            | Some callee when not (RelationDescriptor.isUnspecified callee.Descriptor) ->
                let success = callOrigins flow state target slot values
                let failure = composed flow state callee true values
                success, failure
            | _ ->
                let top = callerDefault flow state values
                top, top

        let merged =
            match tryGet block flow.InvokeResults with
            | Some(oldSuccess, oldFailure) -> Set.union oldSuccess success, Set.union oldFailure failure
            | None -> success, failure

        flow.InvokeResults[block] <- merged
        state

    let private recordResults (flow: Flow) (block: BlockId) (success: Pairs) (failure: Pairs) =
        let merged =
            match tryGet block flow.InvokeResults with
            | Some(oldSuccess, oldFailure) -> Set.union oldSuccess success, Set.union oldFailure failure
            | None -> success, failure

        flow.InvokeResults[block] <- merged

    let private transferTerminator (flow: Flow) (state: State) (block: MirBlock) : State =
        flow.Inputs.CheckWork()

        match block.Terminator with
        | None -> state
        | Some terminator ->
            match terminator with
            | MirReturn value
            | MirFail value -> valueEffects flow state value
            | MirInvoke(target, values, _, _)
            | MirInvokeNoPanic(target, values, _)
            | MirInvokePanic(target, values, _, _)
            | MirInvokeFailurePanic(target, values, _, _, _) ->
                transferInvoke flow state block.Id (Some target) false values
            | MirCallableInvoke(callable, values, _, _, _) ->
                let state = valueEffects flow state callable

                let state =
                    values |> List.fold (fun state value -> valueEffects flow state value) state

                let state = callRetentionEffects flow state None (callable :: values)
                let results = callableOrigins flow state callable values
                recordResults flow block.Id results results
                state
            | MirInterfaceInvokeNoPanic(_, _, method, values, _, _)
            | MirInterfaceInvoke(_, _, method, values, _, _, _)
            | MirInterfaceInvokePanic(_, _, method, values, _, _, _)
            | MirInterfaceInvokeFailurePanic(_, _, method, values, _, _, _, _) ->
                transferInvoke flow state block.Id (Some method) true values
            | MirBoxCreate(_, _, values, _, _, _)
            | MirSystemBoxAllocate(_, _, values, _, _, _) ->
                let state =
                    values |> List.fold (fun state value -> valueEffects flow state value) state

                // An allocation result is backed by its storage (and by whatever the
                // stored payload carries): backing, never the seed kind of an argument
                // place the storage was loaded from.
                let results =
                    values
                    |> List.map (evalValue flow state)
                    |> List.fold Set.union Set.empty
                    |> Set.map (fun (_, origin) -> [], { origin with Kind = BackingKind })

                recordResults flow block.Id results Set.empty
                state
            | MirSmallListAdd(receiver, added, _, _)
            | MirSmallListSet(receiver, _, added, _, _) ->
                let state = valueEffects flow state receiver
                let state = valueEffects flow state added

                match placeOf flow.Inputs receiver with
                | Some place -> storePairs place (evalValue flow state added) state
                | None -> state
            | MirTryResult(value, _, _, _, _) ->
                let state = valueEffects flow state value
                recordResults flow block.Id (evalValue flow state value) Set.empty
                state
            | MirListReserve(receiver, count, _, _)
            | MirSystemListReserve(receiver, count, _, _)
            | MirCheckedBinary(receiver, _, count, _, _, _)
            | MirCheckedBinaryFailure(receiver, _, count, _, _, _, _, _, _, _, _) ->
                let state = valueEffects flow state receiver
                valueEffects flow state count
            | MirCheckedRefCount(_, value, _, _, _)
            | MirBranch(value, _, _) -> valueEffects flow state value
            | MirPanic
            | MirTrap
            | MirGoto _
            | MirUnreachable -> state

    // ---------------------------------------------------------------- one function

    let private joinStates (left: State) (right: State) : State =
        Map.fold
            (fun joined place origins ->
                joined
                |> Map.change place (fun existing ->
                    Some(existing |> Option.defaultValue Set.empty |> Set.union origins)))
            left
            right

    let private checkFunction
        (inputs: Inputs)
        (state: ContractState, isTemplate: bool, function': MirFunction)
        : Finding list =
        let storageRoots =
            function'.Parameters
            |> List.mapi (fun index parameter -> index, parameter)
            |> List.filter (fun (_, parameter) -> parameter.Role = StorageDestination)
            |> List.map (fun (index, _) -> boundaryRootOf function' index)
            |> Set.ofList

        let flow =
            { Inputs = inputs
              Function = function'
              Roots =
                function'.Parameters
                |> List.mapi (fun index parameter -> parameter.LocalId, boundaryRootOf function' index)
                |> Map.ofList
              ChangeLocals =
                function'.Parameters
                |> List.mapi (fun index parameter -> index, parameter)
                |> List.filter (fun (_, parameter) -> parameter.Mode = Change)
                |> List.map (fun (index, parameter) -> parameter.LocalId, boundaryRootOf function' index)
                |> Map.ofList
              InvokeResults = Dictionary() }

        let entryState: State =
            function'.Parameters
            |> List.mapi (fun index parameter ->
                (parameter.LocalId, []),
                Set.singleton
                    { Root = Boundary(boundaryRootOf function' index)
                      Path = []
                      Kind = seedKind parameter })
            |> Map.ofList

        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        match function'.Blocks with
        | [] -> []
        | entry :: _ ->
            let entries = Dictionary<BlockId, State>()
            entries[entry.Id] <- entryState
            let worklist = Queue<BlockId>([ entry.Id ])
            let queued = HashSet<BlockId>([ entry.Id ])

            let enqueue block =
                if queued.Add block then
                    worklist.Enqueue block

            while worklist.Count > 0 do
                let blockId = worklist.Dequeue()
                queued.Remove blockId |> ignore

                match
                    Map.tryFind blockId blocks,
                    (match entries.TryGetValue blockId with
                     | true, state -> Some state
                     | _ -> None)
                with
                | Some block, Some entryState ->
                    inputs.CheckWork()

                    let afterInstructions =
                        block.Instructions
                        |> List.fold (fun state instruction -> transferInstruction flow state instruction) entryState

                    let afterTerminator = transferTerminator flow afterInstructions block

                    for successor in MirTerminator.blockSuccessors block.Terminator do
                        let joined =
                            match entries.TryGetValue successor with
                            | true, existing -> joinStates existing afterTerminator
                            | _ -> afterTerminator

                        let changed =
                            match entries.TryGetValue successor with
                            | true, existing -> existing <> joined
                            | _ -> true

                        if changed then
                            entries[successor] <- joined
                            enqueue successor
                | _ -> ()

            // Sinks, read in a final transfer of each exit block at the fixpoint. An origin
            // inside a component whose type carries no relation is scalar plumbing, not a
            // borrow: it is not reported (the component's type decides, never its shape).
            let mutable found: Finding list = []

            let report (sink: Sink) (rootType: TypeId option) (pairs: Pairs) =
                // A whole-component pair whose origin also appears at a leaf target under
                // it — the same origin, or the leaf origin it expands to along a carrying
                // component — is subsumed by the leaves: the contract states
                // field-precision facts there, and the whole pair is only kept for
                // projections into un-named storage.
                let pairs =
                    pairs
                    |> Set.filter (fun (target, origin) ->
                        not (
                            pairs
                            |> Set.exists (fun (other, otherOrigin) ->
                                other.Length > target.Length
                                && isPrefix target other
                                && otherOrigin.Root = origin.Root
                                && otherOrigin.Kind = origin.Kind
                                && isPrefix origin.Path otherOrigin.Path)
                        ))

                for target, origin in pairs do
                    let componentType =
                        rootType
                        |> Option.bind (fun rootType ->
                            MirRelationCatalog.boundaryTypeAt inputs.CheckWork inputs.Definitions rootType target)

                    let carries =
                        componentType |> Option.map (carriesType inputs) |> Option.defaultValue true

                    // A place load from a Change input seeds exclusive, but the
                    // authority an exit component carries is its type's: a shared
                    // view or owner copied out of change storage is a shared
                    // origin (inference states SharedBorrow there, and a
                    // mutable-view component keeps the exclusive reading).
                    let origin =
                        if
                            origin.Kind = ExclusiveKind
                            && (componentType
                                |> Option.map (carriesExclusive inputs)
                                |> Option.defaultValue true
                                |> not)
                        then
                            { origin with Kind = SharedKind }
                        else
                            origin

                    if
                        carries
                        && not (covers storageRoots isTemplate state function'.Relations sink target origin)
                    then
                        found <-
                            { FunctionId = function'.FunctionId
                              Sink = sink
                              Target = target
                              Origin = origin }
                            :: found

            for block in function'.Blocks do
                match
                    block.Terminator,
                    (match entries.TryGetValue block.Id with
                     | true, state -> Some state
                     | _ -> None)
                with
                | Some(MirReturn value), Some entryState
                | Some(MirFail value), Some entryState ->
                    let sink =
                        match block.Terminator with
                        | Some(MirReturn _) -> ResultSink
                        | _ -> FailureSink

                    let afterInstructions =
                        block.Instructions
                        |> List.fold (fun state instruction -> transferInstruction flow state instruction) entryState

                    let afterEffects = valueEffects flow afterInstructions value

                    let rootType =
                        match sink with
                        | ResultSink -> Some function'.ResultType
                        | FailureSink -> function'.FailureType
                        | RetentionSink _ -> None

                    report sink rootType (evalValue flow afterEffects value)

                    // Retention: origins left in a Change input's storage at the exit, other
                    // than that input's own storage origin.
                    for (local, path), origins in Map.toSeq afterEffects do
                        match Map.tryFind local flow.ChangeLocals with
                        | Some root ->
                            let held = { Root = root; Path = path }

                            let pairs =
                                origins
                                |> Set.filter (fun origin ->
                                    match origin.Root with
                                    | Boundary heldRoot -> heldRoot <> root
                                    | FrameLocal -> true)
                                |> Set.map (fun origin -> path, origin)

                            let heldType =
                                function'.Parameters
                                |> List.tryFind (fun parameter -> parameter.LocalId = local)
                                |> Option.map _.Type

                            report (RetentionSink held) heldType pairs
                        | None -> ()
                | _ -> ()

            found
            |> List.distinct
            |> List.sortBy (fun finding -> string finding.Sink, finding.Target, string finding.Origin)

    // ---------------------------------------------------------------- entry points

    let private calleesOf (body: UncheckedMir) =
        let ofFunction (function': MirFunction) =
            function'.FunctionId,
            { Descriptor = function'.Relations
              HasReceiver = function'.HasReceiver }

        let templates =
            body.FunctionTemplates
            |> List.map (fun template -> template.Function.FunctionId, template.Function)
            |> Map.ofList

        [ yield! body.Functions |> List.map ofFunction
          yield! body.FunctionTemplates |> List.map (_.Function >> ofFunction)
          yield!
              body.FunctionApplications
              |> List.map (fun application ->
                  application.FunctionId,
                  { Descriptor = application.Relations
                    HasReceiver =
                      templates
                      |> Map.tryFind application.TemplateFunctionId
                      |> Option.exists _.HasReceiver })
          yield!
              body.ImportedFunctions
              |> List.map (fun imported ->
                  imported.FunctionId,
                  { Descriptor = imported.Relations
                    HasReceiver = imported.HasReceiver })
          yield!
              body.Interfaces
              |> List.collect (fun interface' ->
                  interface'.Methods
                  |> List.map (fun method ->
                      method.FunctionId,
                      { Descriptor = method.Relations
                        HasReceiver = method.HasReceiver })) ]
        |> Map.ofList

    let private describe (finding: Finding) =
        let place (root: OriginRoot) (path: string list) =
            let rootText =
                match root with
                | FrameLocal -> "frame-local"
                | Boundary ReceiverRoot -> "self"
                | Boundary EnvironmentRoot -> "environment"
                | Boundary(ResultRoot) -> "result"
                | Boundary(ParameterRoot index) -> $"parameter[{index}]"

            match path with
            | [] -> rootText
            | _ -> rootText + "." + String.concat "." path

        let kind =
            match finding.Origin.Kind with
            | SharedKind -> "shared borrow"
            | ExclusiveKind -> "exclusive borrow"
            | BackingKind -> "backing"
            | TransferKind -> "transfer"
            | TopKind -> "borrow or backing"

        let sink =
            match finding.Sink with
            | ResultSink -> "result"
            | FailureSink -> "failure"
            | RetentionSink held -> $"retained in {place (Boundary held.Root) held.Path}"

        let target =
            match finding.Target with
            | [] -> sink
            | path -> sink + "." + String.concat "." path

        $"function#{FunctionId.value finding.FunctionId} {target} <- {kind} of {place finding.Origin.Root finding.Origin.Path}"

    /// The MIR090 findings of a body, in canonical order (function id, then sink, target,
    /// origin): empty when every published contract covers its body.
    let findings
        (checkWork: unit -> unit)
        (builtins: BuiltinTypes)
        (states: Map<FunctionId, MirContractStates>)
        (body: UncheckedMir)
        =
        let definitions =
            [ yield! body.Types; yield! body.TypeTemplates |> List.map _.Definition ]
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        // Bodies name applied type ids; their definitions live under the template id.
        // Leaf expansion, carrier and boundary-type walks key on the id a body uses, so
        // each application id also names its template's definition (field and case
        // names are the template's, exactly as the pair remaps below state).
        let definitionsByUse =
            body.TypeApplications
            |> List.fold
                (fun definitions application ->
                    match
                        Map.tryFind application.TypeId definitions, Map.tryFind application.TemplateTypeId definitions
                    with
                    | None, Some definition -> definitions |> Map.add application.TypeId definition
                    | _ -> definitions)
                definitions

        let fixedArrays =
            body.FixedArrays
            |> List.map (fun fixedArray -> fixedArray.TypeId, fixedArray)
            |> Map.ofList

        let catalog =
            MirRelationCatalog.catalogWithWork checkWork builtins definitions fixedArrays

        // Names under applied ids too: an application's field/case ids name the template's
        // fields/cases (the pair lists pair template and applied ids; both take the name).
        let fieldNames =
            body.TypeApplications
            |> List.fold
                (fun names application ->
                    application.FieldIds
                    |> List.fold
                        (fun names (left, right) ->
                            match Map.tryFind left names |> Option.orElse (Map.tryFind right names) with
                            | Some name -> names |> Map.add left name |> Map.add right name
                            | None -> names)
                        names)
                catalog.FieldNames

        let cases =
            body.TypeApplications
            |> List.fold
                (fun cases application ->
                    application.CaseIds
                    |> List.fold
                        (fun cases (left, right) ->
                            match Map.tryFind left cases |> Option.orElse (Map.tryFind right cases) with
                            | Some definition -> cases |> Map.add left definition |> Map.add right definition
                            | None -> cases)
                        cases)
                catalog.Cases

        let inputs =
            { CheckWork = checkWork
              Builtins = builtins
              Copy = MirFacts.concreteCopyQuery builtins definitions fixedArrays
              Catalog = catalog
              Definitions = definitionsByUse
              FixedArrays = fixedArrays
              Callees = calleesOf body
              FieldNames = fieldNames
              Cases = cases
              TemplateOf =
                [ yield!
                      body.TypeApplications
                      |> List.map (fun application -> application.TypeId, application.TemplateTypeId)
                  yield!
                      body.TypeConstructors
                      |> List.map (fun constructor -> constructor.TypeId, constructor.TemplateTypeId) ]
                |> Map.ofList }

        let functions =
            [ yield! body.Functions |> List.map (fun function' -> false, function')
              yield! body.FunctionTemplates |> List.map (fun template -> true, template.Function) ]
            |> List.choose (fun (isTemplate, function') ->
                if function'.Blocks.IsEmpty then
                    None
                else
                    states
                    |> Map.tryFind function'.FunctionId
                    |> Option.map _.RelationState
                    |> Option.filter (fun state -> state <> Unavailable)
                    |> Option.map (fun state -> state, isTemplate, function'))
            |> List.sortBy (fun (_, _, function') -> FunctionId.value function'.FunctionId)

        functions |> List.collect (checkFunction inputs)

    /// Admission form (MirAdmission.verifyResultOrigins): Ok when no contract understates its
    /// body; the error names the first findings as one MIR090 invariant text.
    let verifyWithWork checkWork builtins states body =
        match findings checkWork builtins states body with
        | [] -> Ok()
        | found ->
            let shown = found |> List.truncate 20 |> List.map describe |> String.concat "; "
            Error $"MIR090 published result contract does not cover a body origin ({found.Length} finding(s)): {shown}"

    /// Each finding as its MIR090 text. The test-facing form: tests forge a published
    /// descriptor by transforming the body they pass (MirAdmission.resultOriginsProblems), an
    /// explicit parameter only — no production entry point can reach it (CO-R144).
    let problems checkWork builtins states body =
        findings checkWork builtins states body |> List.map describe
