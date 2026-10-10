// What this file is:
// BorrowPlaces owns the MIR value-to-place extraction and place projections of the borrow checker.
// What it does:
// Maps a MIR value to the place it names, appends named projections, resolves the type at a place, selects carrier paths and stored view paths, and walks a value with its nested values.
// Why and how:
// One place algebra for every borrow stage (D3 module 2): loans, accesses, exports and diagnostics compare places built by the same functions, and nested values come from the canonical MirValue.children view.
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

    // One body's affine evaluation: its blocks, the initializer each eligible local is
    // read through, and the resolved value of each such local's initializer.
    type internal AffineResolution =
        { Blocks: Map<BlockId, MirBlock>
          Initializers: Map<LocalId, MirValue>
          Ineligible: LocalId -> bool
          Resolved: Dictionary<LocalId, AffineValue option> }

    let internal affineResolution blocks initializers ineligible =
        { Blocks = blocks
          Initializers = initializers
          Ineligible = ineligible
          Resolved = Dictionary() }

    // A value under the loads in progress (`visiting`): a load of an eligible local
    // not in progress reads its initializer's value, or names the local itself; an
    // ineligible or cyclic load is no affine index.
    let rec private evaluateWith resolution resolve visiting (value: MirValue) =
        match affineForm resolution.Blocks value with
        | ConstantForm value -> Some(AffineConstant value)
        | LoadForm local when not (Set.contains local visiting) && not (resolution.Ineligible local) ->
            resolve visiting local |> Option.orElse (Some(AffineLocal local))
        | SumForm(left, right) ->
            affineSum (evaluateWith resolution resolve visiting left) (evaluateWith resolution resolve visiting right)
        | LoadForm _
        | OpaqueForm -> None

    // The eligible locals a value loads, as evaluateWith reaches them.
    let rec private affineLoads resolution (value: MirValue) =
        match affineForm resolution.Blocks value with
        | LoadForm local when not (resolution.Ineligible local) -> [ local ]
        | SumForm(left, right) -> affineLoads resolution left @ affineLoads resolution right
        | LoadForm _
        | ConstantForm _
        | OpaqueForm -> []

    // The value a local's initializer reads with the local in progress, by recursion.
    let rec private resolveDirect resolution visiting local =
        Map.tryFind local resolution.Initializers
        |> Option.bind (evaluateWith resolution (resolveDirect resolution) (Set.add local visiting))

    // Resolves `root` and every local its initializer reads, deepest first, with an
    // explicit stack. A local resolved without meeting a load in progress (none of the
    // locals it reads lies on a cycle or among the caller's) has one value whatever the
    // caller has in progress, so it is kept. A cycle leaves the root unresolved.
    let private resolveChain resolution visiting root =
        let active = HashSet<LocalId>()
        let pending = Stack<LocalId * LocalId list>()
        let mutable acyclic = true

        let enter local =
            active.Add local |> ignore

            let loads =
                Map.tryFind local resolution.Initializers
                |> Option.map (affineLoads resolution)
                |> Option.defaultValue []

            pending.Push(local, loads)

        let resolved _ local = resolution.Resolved[local]

        enter root

        while acyclic && pending.Count > 0 do
            match pending.Pop() with
            | local, next :: rest ->
                pending.Push(local, rest)

                if resolution.Resolved.ContainsKey next then
                    ()
                elif active.Contains next || Set.contains next visiting then
                    acyclic <- false
                else
                    enter next
            | local, [] ->
                resolution.Resolved[local] <-
                    Map.tryFind local resolution.Initializers
                    |> Option.bind (evaluateWith resolution resolved Set.empty)

                active.Remove local |> ignore

    // Pure affine expression evaluation is shared by loan projection and boundary
    // inference. Its caller owns which initializer locals are eligible there. Chains of
    // single-store locals resolve once per body and without recursion per local; a
    // local on a cycle keeps the recursive walk, whose loads in progress cut it.
    let internal affineValueWith resolution visiting (value: MirValue) =
        let resolve visiting local =
            if not (resolution.Resolved.ContainsKey local) then
                resolveChain resolution visiting local

            match resolution.Resolved.TryGetValue local with
            | true, value -> value
            | _ -> resolveDirect resolution visiting local

        evaluateWith resolution resolve visiting value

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
    // array for call arguments); `place` resolves none of them.
    let rec internal placeWith element (typeDefinitions: Map<TypeId, MirTypeDefinition>) projections (value: MirValue) =
        let place = placeWith element

        match value.Kind with
        | MirLoadLocal local ->
            Some
                { Root = local
                  Projections = projections }
        | MirField(receiver, field) ->
            match Map.tryFind receiver.Type typeDefinitions with
            | Some { Kind = MirView _ }
            | Some { Kind = MirMutView _ } when not (MirFacts.formedFieldView typeDefinitions receiver) ->
                place typeDefinitions projections receiver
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

    let internal place typeDefinitions projections value =
        placeWith (fun _ _ -> None) typeDefinitions projections value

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
        placeWith (argumentElementPlace typeDefinitions blocks affineValue) typeDefinitions projections value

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


    let rec internal storedViewPaths
        (canCarryView: TypeId -> bool)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        visiting
        typeId
        =
        if not (canCarryView typeId) then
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
                        storedViewPaths canCarryView typeDefinitions (Set.add typeId visiting) field.Type
                        |> List.map (fun path -> FieldProjection field.FieldId :: path))
                | _ -> []

            if fields.IsEmpty then [ [] ] else fields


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
