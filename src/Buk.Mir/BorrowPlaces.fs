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

    // Pure affine expression evaluation is shared by loan projection and boundary
    // inference. Its caller owns which initializer locals are eligible there.
    let rec internal affineValueFor blocks initializers ineligible visiting (value: MirValue) =
        let value = checkedPredecessorValue blocks value |> Option.defaultValue value

        match value.Kind with
        | MirUnsignedConstant value -> Some(AffineConstant value)
        | MirLoadLocal local when not (Set.contains local visiting) && not (ineligible local) ->
            Map.tryFind local initializers
            |> Option.bind (affineValueFor blocks initializers ineligible (Set.add local visiting))
            |> Option.orElse (Some(AffineLocal local))
        | MirBinary(left, MirAdd, right) ->
            match
                affineValueFor blocks initializers ineligible visiting left,
                affineValueFor blocks initializers ineligible visiting right
            with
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
        // Every other form, an ineligible or cyclic load included, is no affine index:
        // an unknown index covers the full range (elementProjection), so it fails closed.
        | MirLoadLocal _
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
        | MirScratchAllocator _ -> None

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
