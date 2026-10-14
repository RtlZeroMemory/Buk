// What this file is:
// LayoutPlanning is the target value-layout owner for admitted MIR.
// What it does:
// Orders concrete dependencies and produces physical fields, cases, sizes and alignments.
// Why and how:
// Invocation-local dictionaries publish completed layouts only. Checked arithmetic and
// separate logical-place accounting bound both byte size and zero-sized inline expansion.
namespace Buk.Codegen

open System
open System.Collections.Generic
open System.IO
open Buk.Base
open Buk.Project
open Buk.Mir
open Buk.Semantics

[<RequireQualifiedAccess>]
module internal LayoutPlanning =
    // These are the three target-dependent scalar widths used by native lowering.
    // Keep their semantic TypeIds; integer signedness remains the existing operation fact.
    let cScalarLayouts target (builtins: BuiltinTypes) =
        [ builtins.CLong, CScalar.CLong
          builtins.CULong, CScalar.CULong
          builtins.CWChar, CScalar.CWChar ]
        |> List.fold
            (fun state (typeId, scalar) ->
                state
                |> Result.bind (fun layouts ->
                    Ffi.scalarLayout target scalar
                    |> Result.map (fun layout -> (typeId, layout) :: layouts)))
            (Ok [])
        |> Result.map List.rev

    let alignUp value alignment =
        let aligned =
            ((int64 value + int64 alignment - 1L) / int64 alignment) * int64 alignment

        if aligned > int64 Int32.MaxValue then
            Error "ABI008 aggregate layout exceeds the admitted target layout range"
        else
            Ok(int aligned)

    let addSize left right =
        let total = int64 left + int64 right

        if total > int64 Int32.MaxValue then
            Error "ABI008 aggregate layout exceeds the admitted target layout range"
        else
            Ok(int total)

    let layoutTypes target builtins (mir: UncheckedMir) : Result<PlannedTypeLayout list, string> =
        let symbolicTypes =
            HashSet<TypeId>(
                (mir.TypeTemplates
                 |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                @ (mir.FunctionTemplates
                   |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
            )

        let symbolicDependents = Dictionary<TypeId, ResizeArray<TypeId>>()

        let addSymbolicDependent source dependent =
            match symbolicDependents.TryGetValue source with
            | true, values -> values.Add dependent
            | false, _ -> symbolicDependents[source] <- ResizeArray([ dependent ])

        for application in mir.TypeApplications do
            application.Arguments
            |> List.distinct
            |> List.iter (fun argument -> addSymbolicDependent argument application.TypeId)

        // Const recipes carry parameter dependence through their interned identity.
        // Keep template-only dimensions out of the concrete layout worklist.
        for argument in mir.ConstantArguments do
            let pending = Stack<ScalarConstantTerm>()
            pending.Push argument.Term

            while pending.Count > 0 do
                match pending.Pop().Expression with
                | ScalarValue _ -> ()
                | ScalarParameter parameter -> addSymbolicDependent parameter argument.TypeId
                | ScalarAssociatedConstant selection ->
                    (selection.Subject :: selection.Arguments)
                    |> List.iter (fun dependency -> addSymbolicDependent dependency argument.TypeId)
                | ScalarUnary(_, nested) -> pending.Push nested
                | ScalarBinary(left, _, right) ->
                    pending.Push right
                    pending.Push left

        for array in mir.FixedArrays do
            addSymbolicDependent array.ElementTypeId array.TypeId

            ConstantExtent.dependencies array.Length
            |> List.iter (fun dependency -> addSymbolicDependent dependency array.TypeId)

        // Each type enters this invocation's symbolic closure once; dependency occurrence order is retained.
        let symbolicWork = Queue<TypeId>(symbolicTypes)

        while symbolicWork.Count > 0 do
            match symbolicDependents.TryGetValue(symbolicWork.Dequeue()) with
            | true, dependents ->
                for dependent in dependents do
                    if symbolicTypes.Add dependent then
                        symbolicWork.Enqueue dependent
            | false, _ -> ()

        let concreteFixedArrays =
            mir.FixedArrays
            |> List.filter (fun array -> not (symbolicTypes.Contains array.TypeId))

        let layouts = Dictionary<TypeId, PlannedTypeLayout>()
        let visiting = HashSet<TypeId>()

        let sizeAndAlignment (typeId: TypeId) : Result<int * int, string> =
            ValueLayout.tryBuiltin target builtins typeId
            |> Result.bind (function
                | Some layout -> Ok layout
                | None when layouts.ContainsKey typeId ->
                    let value = layouts[typeId]
                    Ok(value.Size, value.Alignment)
                | None -> Error "ABI002 layout references an unknown type")

        let planFixedArray (array: MirFixedArray) : Result<PlannedTypeLayout, string> =
            match array.Length with
            | DependentExtent _ -> Error "ABI002 concrete fixed-array layout has a dependent extent"
            | KnownExtent length ->
                if layouts.ContainsKey array.TypeId then
                    Ok layouts[array.TypeId]
                elif not (visiting.Add array.TypeId) then
                    Error "ABI003 recursive value layout"
                else
                    match sizeAndAlignment array.ElementTypeId with
                    | Error error ->
                        visiting.Remove array.TypeId |> ignore
                        Error error
                    | Ok(elementSize, alignment) ->
                        match alignUp elementSize alignment with
                        | Error error ->
                            visiting.Remove array.TypeId |> ignore
                            Error error
                        | Ok stride when stride <> 0 && length > uint64 Int32.MaxValue / uint64 stride ->
                            visiting.Remove array.TypeId |> ignore
                            Error "ABI008 fixed-array layout exceeds the admitted target layout range"
                        | Ok stride ->
                            let layout =
                                { TypeId = array.TypeId
                                  Representation = PlannedFixedArray(array.ElementTypeId, length)
                                  Size = int (uint64 stride * length)
                                  Alignment = alignment
                                  Elements = []
                                  TagElementIndex = None
                                  TagOffset = None
                                  Fields = []
                                  Cases = [] }

                            layouts.Add(array.TypeId, layout)
                            visiting.Remove array.TypeId |> ignore
                            Ok layout

        let plan (definition: MirTypeDefinition) : Result<PlannedTypeLayout, string> =
            if layouts.ContainsKey definition.TypeId then
                Ok layouts[definition.TypeId]
            elif
                (match definition.Kind with
                 | MirSmallList(_, _, DependentExtent _) -> true
                 | _ -> false)
            then
                Error "ABI002 concrete SmallList layout has a dependent capacity"
            elif not (visiting.Add definition.TypeId) then
                Error "ABI003 recursive value layout"
            else
                let elements =
                    match definition.Kind with
                    | MirStruct
                    | MirViewStruct
                    | MirTuple _ -> definition.Fields |> List.map _.Type
                    | MirEnum ->
                        match definition.FiniteScalar with
                        | Some facts -> [ facts.IntegerType ]
                        | None -> [ builtins.I32 ]
                    | MirUnion
                    | MirFailureSet _ -> builtins.I32 :: (definition.Cases |> List.collect _.Fields |> List.map _.Type)
                    | MirOpaque _ when definition.InlineOpaque -> definition.Fields |> List.map _.Type
                    | MirOpaque representation -> [ representation ]
                    | MirSmallListIterator owner -> [ owner ]
                    | MirAtomic payload -> [ payload ]
                    | MirSmallList(_, storage, _) -> [ storage; builtins.USize; builtins.USize ]
                    | MirErasedInterface _ -> []
                    | MirFlagsEnum ->
                        match definition.FiniteScalar with
                        | Some facts -> [ facts.IntegerType ]
                        | None -> []
                    | MirBox _
                    | MirList _
                    | MirOwnedArray _
                    | MirShared _
                    | MirWeak _ -> []
                    | MirView _
                    | MirMutView _
                    | MirSpan _
                    | MirMutableSpan _ -> []
                    | MirRawPointer _
                    | MirCFunctionPointer _ -> []
                    | MirCallable _ -> []

                match definition.Kind, definition.FiniteScalar with
                | MirEnum, None when definition.Cases |> List.forall (fun case -> case.Fields.IsEmpty) ->
                    match sizeAndAlignment builtins.I32 with
                    | Error value ->
                        visiting.Remove definition.TypeId |> ignore
                        Error value
                    | Ok(size, alignment) ->
                        let cases =
                            definition.Cases
                            |> List.mapi (fun index case ->
                                { CaseId = case.CaseId
                                  Tag = int64 index
                                  Fields = [] })

                        let layout =
                            { TypeId = definition.TypeId
                              Representation = PlannedInteger builtins.I32
                              Size = size
                              Alignment = alignment
                              Elements = [ builtins.I32 ]
                              TagElementIndex = None
                              TagOffset = None
                              Fields = []
                              Cases = cases }

                        layouts.Add(definition.TypeId, layout)
                        visiting.Remove definition.TypeId |> ignore
                        Ok layout
                | (MirEnum | MirFlagsEnum), Some facts ->
                    match sizeAndAlignment facts.IntegerType with
                    | Error value ->
                        visiting.Remove definition.TypeId |> ignore
                        Error value
                    | Ok(size, alignment) ->
                        let cases =
                            definition.Cases
                            |> List.fold
                                (fun state case ->
                                    state
                                    |> Result.bind (fun cases ->
                                        match case.DiscriminantBits with
                                        | None -> Error "ABI004 finite-scalar case is missing discriminant bits"
                                        | Some bits ->
                                            Ok(
                                                { CaseId = case.CaseId
                                                  Tag = int64 bits
                                                  Fields = [] }
                                                :: cases
                                            )))
                                (Ok [])
                            |> Result.map List.rev

                        match cases with
                        | Error value ->
                            visiting.Remove definition.TypeId |> ignore
                            Error value
                        | Ok cases ->
                            let layout =
                                { TypeId = definition.TypeId
                                  Representation = PlannedInteger facts.IntegerType
                                  Size = size
                                  Alignment = alignment
                                  Elements = [ facts.IntegerType ]
                                  TagElementIndex = None
                                  TagOffset = None
                                  Fields = []
                                  Cases = cases }

                            layouts.Add(definition.TypeId, layout)
                            visiting.Remove definition.TypeId |> ignore
                            Ok layout
                | MirFlagsEnum, None ->
                    visiting.Remove definition.TypeId |> ignore
                    Error "ABI004 flags enum layout requires finite-scalar facts"
                | _ when
                    match definition.Kind with
                    | MirBox _
                    | MirList _
                    | MirOwnedArray _
                    | MirShared _
                    | MirWeak _
                    | MirErasedInterface _
                    | MirCallable _
                    | MirView _
                    | MirMutView _
                    | MirSpan _
                    | MirMutableSpan _ -> true
                    | MirRawPointer _
                    | MirCFunctionPointer _ -> true
                    | _ -> false
                    ->
                    let representation, (size, alignment) =
                        match definition.Kind with
                        | MirBox _ -> PlannedBoxOwner, (24, 8)
                        | MirList _
                        | MirOwnedArray _ -> PlannedListOwner, (56, 8)
                        | MirShared payload
                        | MirWeak payload -> PlannedAddress payload, (8, 8)
                        | MirErasedInterface _ -> PlannedErasedInterface, (16, 8)
                        | MirCallable _ -> PlannedCallable, ValueLayout.callable
                        | MirView payload
                        | MirMutView payload -> PlannedAddress payload, (8, 8)
                        | MirSpan payload
                        | MirMutableSpan payload -> PlannedAddressCount payload, (16, 8)
                        | MirRawPointer(_, payload) -> PlannedAddress payload, (8, 8)
                        | MirCFunctionPointer _ -> PlannedAddress builtins.CVoid, (8, 8)
                        | _ -> PlannedAggregate, (0, 8)

                    let layout =
                        { TypeId = definition.TypeId
                          Representation = representation
                          Size = size
                          Alignment = alignment
                          TagElementIndex = None
                          TagOffset = None
                          Fields = []
                          Cases = []
                          Elements = [] }

                    layouts.Add(definition.TypeId, layout)
                    visiting.Remove definition.TypeId |> ignore
                    Ok layout
                | _ when definition.Kind = MirUnion && definition.Representation.IsSome ->
                    let members = definition.Cases |> List.collect _.Fields

                    let memberLayouts =
                        members
                        |> List.fold
                            (fun state field ->
                                state
                                |> Result.bind (fun values ->
                                    sizeAndAlignment field.Type
                                    |> Result.map (fun (size, alignment) -> (field, size, alignment) :: values)))
                            (Ok [])

                    match memberLayouts with
                    | Error value ->
                        visiting.Remove definition.TypeId |> ignore
                        Error value
                    | Ok [] ->
                        visiting.Remove definition.TypeId |> ignore
                        Error "ABI009 empty C unions are unsupported"
                    | Ok values ->
                        let packing =
                            match definition.Representation with
                            | Some(PackedCRepresentation value) -> Some value
                            | _ -> None

                        let effectiveAlignment (_, _, alignment) =
                            packing |> Option.map (min alignment) |> Option.defaultValue alignment

                        let carrier, carrierSize, _ = values |> List.maxBy effectiveAlignment
                        let alignment = values |> List.map effectiveAlignment |> List.max

                        let size =
                            values
                            |> List.map (fun (_, size, _) -> size)
                            |> List.max
                            |> fun value -> alignUp value alignment

                        match size with
                        | Error error ->
                            visiting.Remove definition.TypeId |> ignore
                            Error error
                        | Ok _ when
                            packing.IsSome
                            && packing.Value <> 1
                            && values |> List.exists (fun (_, _, a) -> a > packing.Value)
                            ->
                            visiting.Remove definition.TypeId |> ignore
                            Error "ABI010 selected C packing is not implemented by the LLVM target owner"
                        | Ok size ->
                            let fields =
                                members
                                |> List.map (fun field ->
                                    { FieldId = field.FieldId
                                      ElementIndex = 0u
                                      Offset = 0 })

                            let cases =
                                definition.Cases
                                |> List.mapi (fun tag case' ->
                                    { CaseId = case'.CaseId
                                      Tag = int64 tag
                                      Fields =
                                        case'.Fields
                                        |> List.map (fun field ->
                                            fields |> List.find (fun value -> value.FieldId = field.FieldId)) })

                            let layout =
                                { TypeId = definition.TypeId
                                  Representation = PlannedCUnion(carrier.Type, uint64 (size - carrierSize))
                                  Size = size
                                  Alignment = alignment
                                  Elements = [ carrier.Type ]
                                  TagElementIndex = None
                                  TagOffset = None
                                  Fields = []
                                  Cases = cases }

                            layouts.Add(definition.TypeId, layout)
                            visiting.Remove definition.TypeId |> ignore
                            Ok layout
                | _ ->
                    let offsets = ResizeArray<int>()
                    let mutable offset = 0
                    let mutable alignment = 1
                    let mutable problem = None

                    for element in elements do
                        if problem.IsNone then
                            match sizeAndAlignment element with
                            | Error value -> problem <- Some value
                            | Ok(size, naturalAlignment) ->
                                let elementAlignment =
                                    match definition.Representation with
                                    | Some(PackedCRepresentation packing) -> min packing naturalAlignment
                                    | _ -> naturalAlignment

                                match alignUp offset elementAlignment with
                                | Error value -> problem <- Some value
                                | Ok aligned ->
                                    match addSize aligned size with
                                    | Error value -> problem <- Some value
                                    | Ok next ->
                                        offsets.Add aligned
                                        offset <- next
                                        alignment <- max alignment elementAlignment

                    match problem with
                    | Some value ->
                        visiting.Remove definition.TypeId |> ignore
                        Error value
                    | None ->
                        match alignUp offset alignment with
                        | Error value ->
                            visiting.Remove definition.TypeId |> ignore
                            Error value
                        | Ok finalSize ->
                            let fields =
                                definition.Fields
                                |> List.mapi (fun index field ->
                                    { FieldId = field.FieldId
                                      ElementIndex = uint32 index
                                      Offset = offsets[index] })

                            let mutable elementIndex = 1

                            let cases =
                                definition.Cases
                                |> List.mapi (fun tag case ->
                                    let caseFields =
                                        case.Fields
                                        |> List.map (fun field ->
                                            let index = elementIndex
                                            elementIndex <- elementIndex + 1

                                            { FieldId = field.FieldId
                                              ElementIndex = uint32 index
                                              Offset = offsets[index] })

                                    { CaseId = case.CaseId
                                      Tag = int64 tag
                                      Fields = caseFields })

                            let packed =
                                match definition.Representation with
                                | Some(PackedCRepresentation packing) ->
                                    packing = 1
                                    && elements
                                       |> List.exists (fun element ->
                                           sizeAndAlignment element |> Result.exists (fun (_, a) -> a > 1))
                                | _ -> false

                            let unsupportedPacking =
                                match definition.Representation with
                                | Some(PackedCRepresentation packing) when packing <> 1 ->
                                    elements
                                    |> List.exists (fun element ->
                                        sizeAndAlignment element |> Result.exists (fun (_, a) -> a > packing))
                                | _ -> false

                            if unsupportedPacking then
                                visiting.Remove definition.TypeId |> ignore
                                Error "ABI010 selected C packing is not implemented by the LLVM target owner"
                            else
                                let value: PlannedTypeLayout =
                                    { TypeId = definition.TypeId
                                      Representation =
                                        if packed then
                                            PlannedPackedAggregate
                                        else
                                            match definition.Kind with
                                            // Atomic Bool occupies a byte even though ordinary Bool values are i1.
                                            | MirAtomic payload when payload = builtins.Bool -> PlannedByteAggregate
                                            | _ -> PlannedAggregate
                                      Size = finalSize
                                      Alignment = alignment
                                      Elements = elements
                                      TagElementIndex = if definition.Cases.IsEmpty then None else Some 0u
                                      TagOffset = if definition.Cases.IsEmpty then None else Some offsets[0]
                                      Fields = fields
                                      Cases = cases }

                                visiting.Remove definition.TypeId |> ignore
                                layouts.Add(definition.TypeId, value)
                                Ok value

        let items =
            (mir.Types
             |> List.map (fun definition -> definition.TypeId, Choice1Of2 definition))
            @ (concreteFixedArrays |> List.map (fun array -> array.TypeId, Choice2Of2 array))
            |> Map.ofList

        let dependencies =
            function
            | Choice2Of2(array: MirFixedArray) -> [ array.ElementTypeId ]
            | Choice1Of2(definition: MirTypeDefinition) ->
                match definition.Kind with
                | MirStruct
                | MirViewStruct
                | MirTuple _ -> definition.Fields |> List.map _.Type
                | MirEnum ->
                    match definition.FiniteScalar with
                    | Some facts -> [ facts.IntegerType ]
                    | None -> [ builtins.I32 ]
                | MirUnion
                | MirFailureSet _ -> builtins.I32 :: (definition.Cases |> List.collect _.Fields |> List.map _.Type)
                | MirOpaque _ when definition.InlineOpaque -> definition.Fields |> List.map _.Type
                | MirOpaque representation -> [ representation ]
                | MirSmallListIterator owner -> [ owner ]
                | MirAtomic payload -> [ payload ]
                | MirSmallList(_, storage, _) -> [ storage; builtins.USize; builtins.USize ]
                | MirFlagsEnum ->
                    match definition.FiniteScalar with
                    | Some facts -> [ facts.IntegerType ]
                    | None -> []
                | MirBox _
                | MirList _
                | MirOwnedArray _
                | MirShared _
                | MirWeak _
                | MirErasedInterface _
                | MirView _
                | MirMutView _
                | MirSpan _
                | MirMutableSpan _ -> []
                | MirRawPointer _
                | MirCFunctionPointer _
                | MirCallable _ -> []

        let pending = Dictionary<TypeId, int>()
        let dependents = Dictionary<TypeId, ResizeArray<TypeId>>()

        for KeyValue(typeId, item) in items do
            let dependencies =
                dependencies item |> List.filter items.ContainsKey |> List.distinct

            pending[typeId] <- dependencies.Length

            for dependency in dependencies do
                match dependents.TryGetValue dependency with
                | true, values -> values.Add typeId
                | false, _ -> dependents[dependency] <- ResizeArray([ typeId ])

        // Dependencies are distinct per item. Only a zero pending count enqueues an item;
        // incomplete ordering rejects cycles before any physical layout is published.
        let ready =
            Queue<TypeId>(
                pending
                |> Seq.choose (fun pair -> if pair.Value = 0 then Some pair.Key else None)
            )

        let ordered = ResizeArray<Choice<MirTypeDefinition, MirFixedArray>>()

        while ready.Count > 0 do
            let typeId = ready.Dequeue()
            ordered.Add items[typeId]

            match dependents.TryGetValue typeId with
            | true, values ->
                for dependent in values do
                    pending[dependent] <- pending[dependent] - 1

                    if pending[dependent] = 0 then
                        ready.Enqueue dependent
            | false, _ -> ()

        if ordered.Count <> items.Count then
            Error "ABI003 recursive value layout"
        else
            // Bound logical expansion even for zero-sized or nested inline values.
            let logicalPlaces = Dictionary<TypeId, uint64>()
            let mutable totalPlaces = 0UL
            let maxPlaces = 65536UL

            let placeCount typeId =
                match logicalPlaces.TryGetValue typeId with
                | true, count -> max 1UL count
                | _ -> 1UL

            // Compute physical layouts eagerly before the logical-place fold, preserving its
            // first error. Zero-byte elements still charge logical expansion through placeCount.
            let physicalLayouts =
                ordered
                |> Seq.fold
                    (fun state item ->
                        state
                        |> Result.bind (fun values ->
                            match item with
                            | Choice1Of2 definition -> plan definition |> Result.map (fun value -> value :: values)
                            | Choice2Of2 array -> planFixedArray array |> Result.map (fun value -> value :: values)))
                    (Ok [])

            ordered
            |> Seq.fold
                (fun state item ->
                    state
                    |> Result.bind (fun values ->
                        let typeId, places =
                            match item with
                            | Choice2Of2 array ->
                                let length =
                                    match array.Length with
                                    | KnownExtent length -> length
                                    | DependentExtent _ ->
                                        invalidOp "dependent extent survived concrete layout planning"

                                let elementPlaces = max 1UL (placeCount array.ElementTypeId)

                                array.TypeId,
                                (if length > maxPlaces / elementPlaces then
                                     maxPlaces + 1UL
                                 else
                                     length * elementPlaces)
                            | Choice1Of2 definition ->
                                definition.TypeId,
                                (dependencies item
                                 |> List.fold
                                     (fun total dependency -> min (maxPlaces + 1UL) (total + placeCount dependency))
                                     0UL)

                        if places > maxPlaces || totalPlaces + places > 1048576UL then
                            Error "ABI011 inline layout exceeds the admitted logical-place work budget"
                        else
                            logicalPlaces[typeId] <- places
                            totalPlaces <- totalPlaces + places

                            Ok values))
                physicalLayouts
            |> Result.map List.rev

    // Cleanup dependencies use distinct child edges, so repeated fields do not
    // multiply graph work. Components of the cleanup graph (GraphComponents) replace the
    // old acyclicity requirement: a recursive component whose cycles all pass through an
    // owner's payload is reclaimed by one routine (RS4), any other cycle is LLVM003. Depth
    // admission runs over the condensation, a recursive component weighing its longest
    // inline path. Upward storage, discharge and obligation propagation follow; only
    // immutable completed facts leave this owner.
    exception private CleanupPlanFailure of string

    let cleanupChildren (mirTypes: Map<TypeId, MirTypeDefinition>) (fixedArrays: Map<TypeId, MirFixedArray>) typeId =
        match Map.tryFind typeId mirTypes with
        | Some { Kind = MirBox payload }
        | Some { Kind = MirList payload }
        | Some { Kind = MirOwnedArray payload }
        | Some { Kind = MirSmallList(payload, _, _) } -> [ payload ]
        // A SmallList iterator holds its SmallList and so its remaining elements (RS7).
        | Some { Kind = MirSmallListIterator representation } -> [ representation ]
        | Some definition ->
            definition.Fields @ (definition.Cases |> List.collect _.Fields)
            |> List.map _.Type
        | None ->
            // An empty fixed array holds no element, so it reaches nothing (as in
            // MirStorageOwners' reaching closure).
            match Map.tryFind typeId fixedArrays with
            | Some array when not (ConstantExtent.isZero array.Length) -> [ array.ElementTypeId ]
            | _ -> []

    let propagateCleanupFacts (cleanupDependents: Dictionary<TypeId, ResizeArray<TypeId>>) (seeds: seq<TypeId>) =
        let facts = HashSet<TypeId>(seeds)
        let pending = Queue<TypeId>(facts)

        while pending.Count > 0 do
            match cleanupDependents.TryGetValue(pending.Dequeue()) with
            | true, dependents ->
                for dependent in dependents do
                    if facts.Add dependent then
                        pending.Enqueue dependent
            | false, _ -> ()

        facts

    let cleanupPlan (mir: UncheckedMir) =
        let mirTypes =
            mir.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let fixedArrays =
            mir.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let builtins = SemanticContext.builtins mir.Context

        try
            let cleanupTargets =
                Seq.append
                    (mir.Functions
                     |> Seq.choose (fun function' ->
                         if function'.IsCleanup then
                             function'.OwnerTypeId |> Option.map (fun owner -> owner, function'.FunctionId)
                         else
                             None))
                    (mir.ImportedFunctions
                     |> Seq.choose (fun function' ->
                         if function'.IsCleanup then
                             function'.OwnerTypeId |> Option.map (fun owner -> owner, function'.FunctionId)
                         else
                             None))
                |> Map.ofSeq

            let cleanupChildren = cleanupChildren mirTypes fixedArrays

            let cleanupTypeIds =
                Set.union (mirTypes |> Map.keys |> Set.ofSeq) (fixedArrays |> Map.keys |> Set.ofSeq)

            let dependencies =
                cleanupTypeIds
                |> Seq.map (fun typeId ->
                    typeId, cleanupChildren typeId |> List.filter cleanupTypeIds.Contains |> List.distinct)
                |> Map.ofSeq

            let cleanupDependents = Dictionary<TypeId, ResizeArray<TypeId>>()

            for KeyValue(typeId, children) in dependencies do
                for dependency in children do
                    match cleanupDependents.TryGetValue dependency with
                    | true, values -> values.Add typeId
                    | false, _ -> cleanupDependents[dependency] <- ResizeArray([ typeId ])

            let isOwner typeId =
                match Map.tryFind typeId mirTypes with
                | Some { Kind = MirBox _ | MirList _ | MirOwnedArray _ } -> true
                | _ -> false

            // The cleanup graph's components, each after every component it reaches. A
            // component with a cycle must break every cycle at an owner's payload edge:
            // inline storage has no finite reclaim (the binder reports it as SEM044 first).
            let components =
                GraphComponents.components (cleanupTypeIds |> Set.toList) (fun typeId -> dependencies[typeId])

            let componentOf = Dictionary<TypeId, int>()

            for index, members in List.indexed components do
                for member' in members do
                    if not (componentOf.TryAdd(member', index)) then
                        invalidOp "LLVM003 cleanup components are not disjoint"

            let cleanupDepths = Dictionary<int, int>()
            let recursiveMembers = ResizeArray<TypeId list>()

            for index, members in List.indexed components do
                let memberSet = Set.ofList members

                let inside typeId =
                    dependencies[typeId] |> List.filter memberSet.Contains

                let recursive =
                    members.Length > 1 || (inside members.Head |> List.contains members.Head)

                // The depth a component's reclaim expands inline: its longest member path
                // once the owners' payload edges (where emission cuts) are removed.
                let weight =
                    if recursive then
                        let inlineChildren typeId =
                            if isOwner typeId then [] else inside typeId

                        let longest = Dictionary<TypeId, int>()

                        for inlineComponent in GraphComponents.components members inlineChildren do
                            match inlineComponent with
                            | [ typeId ] when not (inlineChildren typeId |> List.contains typeId) ->
                                longest[typeId] <-
                                    1
                                    + (inlineChildren typeId
                                       |> List.fold (fun deepest child -> max deepest longest[child]) 0)
                            | _ -> raise (CleanupPlanFailure "LLVM003 inline recursive cleanup graph")

                        recursiveMembers.Add members
                        longest.Values |> Seq.max
                    else
                        1

                let depth =
                    members
                    |> List.collect (fun typeId -> dependencies[typeId])
                    |> List.map (fun dependency -> componentOf[dependency])
                    |> List.filter ((<>) index)
                    |> List.fold (fun deepest dependency -> max deepest cleanupDepths[dependency]) 0
                    |> (+) weight

                if depth > 512 then
                    raise (CleanupPlanFailure "LLVM003 value cleanup nesting exceeds the admitted backend depth")

                cleanupDepths[index] <- depth

            let propagateCleanupFacts (seeds: seq<TypeId>) =
                propagateCleanupFacts cleanupDependents seeds

            // The storage-owner roots and their reaching set are MirStorageOwners' (Step 4), the
            // one predicate MIR reclaims by; discharge propagates from the same roots and the
            // cleanup targets over the cleanup graph, which also follows owner payloads.
            let storageRoots =
                mir.Types
                |> List.choose (fun definition ->
                    if MirStorageOwners.isRoot definition.Kind then
                        Some definition.TypeId
                    else
                        None)

            let storageTypes =
                MirStorageOwners.reachingWithWork ignore mir.Types mir.FixedArrays

            let dischargeTypes =
                propagateCleanupFacts (Seq.append storageRoots (cleanupTargets |> Map.keys))

            // The MustDrop types: a collection disposes such an element only through its
            // captured Discharge policy (K46 (B)).
            let mustDropTypes =
                mir.Types
                |> List.choose (fun definition ->
                    match definition.Kind with
                    | MirShared _
                    | MirWeak _ -> Some definition.TypeId
                    | _ when definition.MustDropRoot -> Some definition.TypeId
                    | _ -> None)
                |> Seq.append (cleanupTargets |> Map.keys)
                |> propagateCleanupFacts

            // RS2's fail-closed backstop: the types that reach a cleanup obligation root, the
            // MustDrop types and the erased interface owners. A recursive component among
            // them is blocked. A `must_drop` callable is MustDrop (CE2), so it blocks. Any other
            // callable is no obligation root (K46): a repeatable callable is obligation-free
            // (SEM227), and an unmarked `func take` member is a storage owner whose
            // obligation-free environment the routine reclaims through the descriptor's
            // cleanup word (CE1, LlvmCleanup.reclaimValueWith).
            let obligationTypes =
                mir.Types
                |> List.choose (fun definition ->
                    match definition.Kind with
                    | MirErasedInterface _ when definition.TypeId <> builtins.Allocator -> Some definition.TypeId
                    | _ -> None)
                |> propagateCleanupFacts
                |> Seq.append mustDropTypes
                |> Set.ofSeq

            let recursiveComponents =
                recursiveMembers
                |> Seq.mapi (fun id members ->
                    { Id = id
                      Members = members
                      Owners = members |> List.filter isOwner
                      Blocked = members |> List.exists obligationTypes.Contains })
                |> Seq.toList

            // Step 4's invariant: each storage owner of a cycle belongs to exactly one
            // component, the one whose members list it, so the cut finds one routine.
            let ownerComponent =
                recursiveComponents
                |> List.fold
                    (fun (owners: Map<TypeId, int>) component' ->
                        if component'.Owners.IsEmpty then
                            invalidOp "LLVM003 recursive cleanup component has no storage owner"

                        component'.Owners
                        |> List.fold
                            (fun (owners: Map<TypeId, int>) owner ->
                                if owners.ContainsKey owner || not (List.contains owner component'.Members) then
                                    invalidOp
                                        "LLVM003 recursive cleanup owner is not a member of exactly one component"

                                Map.add owner component'.Id owners)
                            owners)
                    Map.empty

            Ok
                { Targets = cleanupTargets
                  StorageTypes = Set.ofSeq storageTypes
                  DischargeTypes = Set.ofSeq dischargeTypes
                  MustDropTypes = Set.ofSeq mustDropTypes
                  Recursive =
                    { Components = recursiveComponents
                      OwnerComponent = ownerComponent
                      ObligationTypes = obligationTypes } }
        with CleanupPlanFailure message ->
            Error message
