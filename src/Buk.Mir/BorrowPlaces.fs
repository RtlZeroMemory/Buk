// What this file is:
// BorrowPlaces owns the MIR value-to-place extraction and place projections of the borrow checker.
// What it does:
// Maps a MIR value to the place it names, appends named projections, resolves the type at a place, selects carrier paths and stored view paths, walks a value with its nested values, and evaluates affine index values through single-store initializers.
// Why and how:
// One place algebra for every borrow stage (D3 module 2): loans, accesses, exports and diagnostics compare places built by the same functions, and nested values come from the canonical MirValue.children view. Affine evaluation keeps one AffineResolution per body: the load graph's strongly connected components and each local's initializer value, which is exact on every path that enters the local's component, so chains resolve once and every walk uses explicit stacks.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

module internal BorrowPlaces =
    /// Mutable union replacement invalidates a carried payload even when its descriptor is copied.
    let internal needsCarrierGuard
        (definitions: Map<TypeId, MirTypeDefinition>)
        localTypes
        (mutableLocals: Set<LocalId>)
        local
        =
        mutableLocals.Contains local
        && (Map.tryFind local localTypes
            |> Option.bind (fun typeId -> Map.tryFind typeId definitions)
            |> Option.exists (fun definition -> MirTypeKind.isUnion definition.Kind))

    open MirFacts

    // The one step of affine evaluation a value takes: a constant, a load, a sum, or no
    // affine index at all (every other form, which an unknown index covers fail-closed).
    type private AffineForm =
        | ConstantForm of uint64
        | LoadForm of LocalId
        | SumForm of MirValue * MirValue
        | OpaqueForm

    let private affineForm blocks (value: MirValue) =
        let value = checkedPredecessorValue blocks value |> Option.defaultValue value

        match value.Kind with
        | MirUnsignedConstant value -> ConstantForm value
        | MirLoadLocal local -> LoadForm local
        | MirBinary(left, MirAdd, right) -> SumForm(left, right)
        | MirBinary _
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirInt32Constant _
        | MirFloatConstant _
        | MirInt64Constant _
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
        | MirUnary _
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
        | MirScratchAllocator _ -> OpaqueForm

    let private affineSum left right =
        match left, right with
        | Some(AffineLocal local), Some(AffineConstant offset)
        | Some(AffineConstant offset), Some(AffineLocal local) when offset <= uint64 System.Int64.MaxValue ->
            Some(AffineLocalPlusConstant(local, int64 offset))
        | Some(AffineLocalPlusConstant(local, current)), Some(AffineConstant offset)
        | Some(AffineConstant offset), Some(AffineLocalPlusConstant(local, current)) when
            offset <= uint64 System.Int64.MaxValue
            && current <= System.Int64.MaxValue - int64 offset
            ->
            Some(AffineLocalPlusConstant(local, current + int64 offset))
        // A local whose initializer is a constant resolves to that constant, so
        // `a[i + 1]` beside `a[i]` folds to two constants (rr26); a sum that would
        // wrap names no place and stays unknown.
        | Some(AffineConstant left), Some(AffineConstant right) when left <= System.UInt64.MaxValue - right ->
            Some(AffineConstant(left + right))
        | _ -> None

    // One body's affine evaluation. A value is evaluated under the loads in progress: a
    // load of an eligible local not in progress reads the local's initializer with the
    // local added, or names the local when the initializer gives no value; a load in
    // progress, an ineligible load and every other form is no affine index.
    //
    // The load graph has an edge from a local to each eligible local its initializer
    // loads. The loads in progress are always a path of that graph, from the local whose
    // initializer is evaluated first (none for a value) to the current one. A local y that
    // a path loads from outside y's strongly connected component reaches no local of the
    // path (it would share a component with the current local), so its initializer has
    // the value it has with only y in progress, whatever the path: `Resolved` keeps that
    // value per local. A load inside the current component depends on the path, so it is
    // evaluated again on every path. Both walks use explicit stacks, so no graph shape
    // (a chain, a chain into a cycle, a long cycle) needs a stack frame per local.
    type internal AffineResolution =
        { Blocks: Map<BlockId, MirBlock>
          Initializers: Map<LocalId, MirValue>
          Ineligible: LocalId -> bool
          // Each local's component of the load graph, named by its root local.
          Components: Dictionary<LocalId, LocalId>
          // Each local's initializer value with only the local in progress.
          Resolved: Dictionary<LocalId, AffineValue option> }

    let internal affineResolution blocks initializers ineligible =
        { Blocks = blocks
          Initializers = initializers
          Ineligible = ineligible
          Components = Dictionary()
          Resolved = Dictionary() }

    // The eligible locals a value loads: the load graph's edges out of an initializer.
    let private affineLoads resolution (value: MirValue) =
        let loads = ResizeArray<LocalId>()
        let pending = Stack<MirValue>()
        pending.Push value

        while pending.Count > 0 do
            match affineForm resolution.Blocks (pending.Pop()) with
            | LoadForm local when not (resolution.Ineligible local) -> loads.Add local
            | SumForm(left, right) ->
                pending.Push right
                pending.Push left
            | LoadForm _
            | ConstantForm _
            | OpaqueForm -> ()

        List.ofSeq loads

    let private successors resolution local =
        Map.tryFind local resolution.Initializers
        |> Option.map (affineLoads resolution)
        |> Option.defaultValue []

    // Assigns the component of every local the roots reach (Tarjan's algorithm with an
    // explicit stack). A local with a component has all it reaches assigned already.
    let private assignComponents resolution roots =
        let components = resolution.Components
        let order = Dictionary<LocalId, int>()
        let low = Dictionary<LocalId, int>()
        let open' = HashSet<LocalId>()
        let members = Stack<LocalId>()
        let pending = Stack<LocalId * LocalId list>()

        let enter local =
            order[local] <- order.Count
            low[local] <- order[local]
            members.Push local
            open'.Add local |> ignore
            pending.Push(local, successors resolution local)

        for root in roots do
            if not (components.ContainsKey root || order.ContainsKey root) then
                enter root

                while pending.Count > 0 do
                    match pending.Pop() with
                    | local, next :: rest ->
                        pending.Push(local, rest)

                        if components.ContainsKey next then
                            ()
                        elif not (order.ContainsKey next) then
                            enter next
                        elif open'.Contains next then
                            low[local] <- min low[local] order[next]
                    | local, [] ->
                        if pending.Count > 0 then
                            let parent, _ = pending.Peek()
                            low[parent] <- min low[parent] low[local]

                        if low[local] = order[local] then
                            let mutable closed = false

                            while not closed do
                                let member' = members.Pop()
                                open'.Remove member' |> ignore
                                components[member'] <- local
                                closed <- member' = local

    type private AffineStep =
        // A value under the loads in progress, inside the component of the local whose
        // initializer it belongs to (none for the evaluated value itself).
        | EvaluateStep of MirValue * Set<LocalId> * LocalId option
        | SumStep
        // A load's initializer value, kept when the load entered the local's component.
        | LoadStep of LocalId * bool

    let private run resolution (steps: Stack<AffineStep>) =
        let values = Stack<AffineValue option>()

        while steps.Count > 0 do
            match steps.Pop() with
            | EvaluateStep(value, visiting, within) ->
                match affineForm resolution.Blocks value with
                | ConstantForm constant -> values.Push(Some(AffineConstant constant))
                | LoadForm local when not (Set.contains local visiting) && not (resolution.Ineligible local) ->
                    match Map.tryFind local resolution.Initializers with
                    | None -> values.Push(Some(AffineLocal local))
                    | Some initializer ->
                        let component' = resolution.Components[local]
                        let entered = within <> Some component'

                        match resolution.Resolved.TryGetValue local with
                        | true, resolved when entered ->
                            values.Push(resolved |> Option.orElse (Some(AffineLocal local)))
                        | _ ->
                            steps.Push(LoadStep(local, entered))
                            steps.Push(EvaluateStep(initializer, Set.add local visiting, Some component'))
                | SumForm(left, right) ->
                    steps.Push SumStep
                    steps.Push(EvaluateStep(right, visiting, within))
                    steps.Push(EvaluateStep(left, visiting, within))
                | LoadForm _
                | OpaqueForm -> values.Push None
            | SumStep ->
                let right = values.Pop()
                let left = values.Pop()
                values.Push(affineSum left right)
            | LoadStep(local, entered) ->
                let resolved = values.Pop()

                if entered then
                    resolution.Resolved[local] <- resolved

                values.Push(resolved |> Option.orElse (Some(AffineLocal local)))

        values.Pop()

    // Pure affine expression evaluation is shared by loan projection and boundary
    // inference. Its caller owns which initializer locals are eligible there. A value is
    // evaluated with no load in progress.
    let internal affineValueWith resolution (value: MirValue) =
        assignComponents resolution (affineLoads resolution value)
        let steps = Stack()
        steps.Push(EvaluateStep(value, Set.empty, None))
        run resolution steps

    // A local's own initializer with the local in progress (the stale-initializer filter,
    // BorrowAffine.affineScope): the value `Resolved` keeps for the local.
    let internal affineInitializerValue resolution local =
        match resolution.Resolved.TryGetValue local with
        | true, resolved -> resolved
        | _ ->
            match Map.tryFind local resolution.Initializers with
            | None -> None
            | Some initializer ->
                assignComponents resolution [ local ]
                let steps = Stack()
                steps.Push(LoadStep(local, true))
                steps.Push(EvaluateStep(initializer, Set.singleton local, Some resolution.Components[local]))
                run resolution steps |> ignore
                resolution.Resolved[local]

    let internal startsWith (prefix: PlaceProjection list) (value: PlaceProjection list) =
        prefix.Length <= value.Length && List.take prefix.Length value = prefix

    let internal carries (carrier: Place) (stored: Place) =
        carrier.Root = stored.Root && startsWith stored.Projections carrier.Projections

    // The shared physical projection for fixed-array element places. An unknown
    // index covers the full array and therefore fails closed against every element.
    let internal elementProjection affineValue (index: MirValue) =
        match affineValue index with
        | Some(AffineConstant index) when index <= uint64 System.Int32.MaxValue -> IndexProjection(int index)
        | Some index -> AffineIndexProjection index
        | None -> RangeProjection(0UL, System.UInt64.MaxValue)

    let internal preserves upstream downstream =
        upstream = downstream
        || (downstream = BackingLoan && (upstream = SharedLoan || upstream = ExclusiveLoan))
        || (upstream = ExclusiveLoan && downstream = SharedLoan)

    // The place a value names: a local with its field, case-payload and view steps.
    // `element` resolves the forms this walk does not name (an element of a fixed
    // array for call arguments); `place` resolves none of them. `viewStep` resolves a
    // field read through a view token held in a local (not a formed field view), given the
    // walk itself, the receiver, the field and the steps below: `place` names it by the
    // token alone (`mv.B` is `mv`, the token's own referent); BorrowIssue.heldTokenPlace
    // keeps the steps through a held write token.
    let rec internal placeWith
        element
        viewStep
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        projections
        (value: MirValue)
        =
        let place = placeWith element viewStep

        match value.Kind with
        | MirLoadLocal local ->
            Some
                { Root = local
                  Projections = projections }
        | MirField(receiver, field) ->
            match Map.tryFind receiver.Type typeDefinitions with
            | Some { Kind = MirView _ }
            | Some { Kind = MirMutView _ } when not (MirFacts.formedFieldView typeDefinitions receiver) ->
                viewStep (place typeDefinitions) receiver field projections
            | _ -> place typeDefinitions (FieldProjection field :: projections) receiver
        | MirCasePayload(receiver, caseId, field, _) ->
            place typeDefinitions (CaseFieldProjection(caseId, field) :: projections) receiver
        | MirPass(_, _, _, _, nested)
        | MirTransfer(_, _, nested)
        | MirOpaquePack(_, nested)
        | MirErasedPack(_, _, nested) -> place typeDefinitions projections nested
        | MirUnary(operation, nested) when (MirOperation.unaryClassification operation).PreservesPlace ->
            place typeDefinitions projections nested
        | MirBinary(nested, (MirSpanFromRaw _ | MirMutableSpanFromRaw _), _) -> place typeDefinitions projections nested
        | _ -> element projections value

    // The view step of `place`: a field read through a held view token names the token's place.
    let internal throughTokenStep
        (walk: PlaceProjection list -> MirValue -> Place option)
        receiver
        (_: FieldId)
        projections
        =
        walk projections receiver

    let internal place typeDefinitions projections value =
        placeWith (fun _ _ -> None) throughTokenStep typeDefinitions projections value

    // A computed view can preserve a place for accesses while still needing
    // its producer's authority and backing rules during boundary inference.
    let rec internal isStoredPlace (value: MirValue) =
        match value.Kind with
        | MirLoadLocal _ -> true
        | MirField(nested, _)
        | MirCasePayload(nested, _, _, _)
        | MirPass(_, _, _, _, nested)
        | MirTransfer(_, _, nested)
        | MirOpaquePack(_, nested)
        | MirErasedPack(_, _, nested) -> isStoredPlace nested
        | _ -> false

    // Resolve named fixed-array elements through the same place algebra used for
    // fields and locals. Checked accesses are recovered from their success value.
    let rec internal argumentPlace typeDefinitions blocks affineValue projections (value: MirValue) =
        placeWith
            (argumentElementPlace typeDefinitions blocks affineValue)
            throughTokenStep
            typeDefinitions
            projections
            value

    and internal argumentElementPlace typeDefinitions blocks affineValue projections (value: MirValue) =
        match (checkedPredecessorValue blocks value |> Option.defaultValue value).Kind with
        | MirBinary(operand, (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex), index) ->
            argumentPlace
                typeDefinitions
                blocks
                affineValue
                (elementProjection affineValue index :: projections)
                operand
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
        | MirAwait _
        | MirScratchAllocator _ -> None


    let rec internal appendProjections (typeDefinitions: Map<TypeId, MirTypeDefinition>) typeId names projections =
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
            | Some definition when MirTypeKind.isUnion definition.Kind || definition.Kind = MirEnum ->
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


    /// The paths to the parts of a value of `typeId` that can carry a view (`canCarryView`),
    /// to the depth where a part holds no further such part (the empty path): its product
    /// fields; with `elements` (the fixed arrays), also every element of a fixed array or span
    /// (the all-elements range, as an initialized array result carries them) and a view's
    /// referent parts (`slot.In.Left`).
    let rec internal storedViewPaths
        (canCarryView: TypeId -> bool)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (elements: Map<TypeId, MirFixedArray> option)
        visiting
        typeId
        =
        if not (canCarryView typeId) then
            []
        elif Set.contains typeId visiting then
            [ [] ]
        else
            let walk =
                storedViewPaths canCarryView typeDefinitions elements (Set.add typeId visiting)

            let everyElement = RangeProjection(0UL, System.UInt64.MaxValue)

            let nested =
                match Map.tryFind typeId typeDefinitions, elements |> Option.bind (Map.tryFind typeId) with
                | Some { Kind = (MirStruct | MirViewStruct | MirTuple _)
                         Fields = fields },
                  _ ->
                    fields
                    |> List.collect (fun field ->
                        walk field.Type |> List.map (fun path -> FieldProjection field.FieldId :: path))
                | _, Some array -> walk array.ElementTypeId |> List.map (fun path -> everyElement :: path)
                | Some { Kind = (MirView payload | MirMutView payload) }, None when elements.IsSome -> walk payload
                | Some { Kind = (MirSpan element | MirMutableSpan element) }, None when elements.IsSome ->
                    walk element |> List.map (fun path -> everyElement :: path)
                | _ -> []

            if nested.IsEmpty then [ [] ] else nested


    let rec internal typeAtPlace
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


    /// Rebuild a structural projection in the invoking body. Indexed projections
    /// need their original checked evaluation and cannot be invented from a place.
    let rec internal projectedValue definitions arrays (value: MirValue) path =
        match path with
        | [] -> Some value
        | projection :: rest ->
            let kind =
                match projection with
                | FieldProjection field -> Some(MirField(value, field))
                | CaseFieldProjection(caseId, field) -> Some(MirCasePayload(value, caseId, field, false))
                | IndexProjection _
                | RangeProjection _
                | AffineIndexProjection _
                | AffineRangeProjection _ -> None

            Option.map2
                (fun kind typeId -> { Kind = kind; Type = typeId })
                kind
                (typeAtPlace definitions arrays value.Type [ projection ])
            |> Option.bind (fun selected -> projectedValue definitions arrays selected rest)

    let rec internal selectCarrierPath selection path =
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


    let internal selectedCarrier prefix selection path =
        selectCarrierPath selection path |> Option.map (fun path -> prefix @ path)


    // Every value of a root, the root first, through the canonical child view, so no
    // nested form (a callable call's arguments, an await) is skipped (BA3, H-08).
    let rec values (value: MirValue) : MirValue list =
        value :: (MirValue.children value |> List.collect values)

    let rec internal valuePlaces (typeDefinitions: Map<TypeId, MirTypeDefinition>) (value: MirValue) =
        let place = place typeDefinitions

        match place [] value with
        | Some place -> [ place ]
        | None -> MirValue.children value |> List.collect (valuePlaces typeDefinitions)
