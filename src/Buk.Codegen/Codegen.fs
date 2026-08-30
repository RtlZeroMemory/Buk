namespace Buk.Codegen

open System
open System.Collections.Generic
open System.IO
open Buk.Base
open Buk.Project
open Buk.Mir
open Buk.Semantics

type PlannedField =
    { FieldId: FieldId
      ElementIndex: uint32
      Offset: int }

type PlannedCase =
    { CaseId: CaseId
      Tag: int32
      Fields: PlannedField list }

type PlannedTypeRepresentation =
    | PlannedAggregate
    | PlannedPackedAggregate
    | PlannedCUnion of alignmentCarrier: TypeId * trailingBytes: uint64
    | PlannedFixedArray of TypeId * uint64
    | PlannedAddress of TypeId
    | PlannedAddressCount of TypeId
    | PlannedBoxOwner
    | PlannedListOwner
    | PlannedErasedInterface

type PlannedTypeLayout =
    { TypeId: TypeId
      Representation: PlannedTypeRepresentation
      Size: int
      Alignment: int
      Elements: TypeId list
      TagElementIndex: uint32 option
      TagOffset: int option
      Fields: PlannedField list
      Cases: PlannedCase list }

type CapturedCapabilityLayout =
    { TypeId: TypeId
      Size: int
      Alignment: int
      ProviderWordIndex: uint32
      ContextWordIndex: uint32 }

type StorageOwnerLayout =
    { TypeId: TypeId
      FieldPath: uint32 list
      BackingPointerIndex: uint32
      CountIndex: uint32 option
      CapacityIndex: uint32 option
      ProviderWordIndex: uint32
      ContextWordIndex: uint32
      DischargeWordIndex: uint32 option
      CursorIndex: uint32 option }

type SystemAllocatorPlan =
    { ProviderWord: uint64
      Library: string
      GetProcessHeapSymbol: string
      AllocateSymbol: string
      ResizeSymbol: string
      FreeSymbol: string }

type SharedControlBlockPlan =
    { PayloadType: TypeId
      Size: int
      Alignment: int
      StrongCountIndex: uint32
      WeakCountIndex: uint32
      ProviderWordIndex: uint32
      ContextWordIndex: uint32
      PayloadIndex: uint32 }

type LayoutPlan =
    { TypeName: string
      Size: int
      Alignment: int
      Target: TargetIdentity
      CapturedCapabilities: CapturedCapabilityLayout list
      StorageOwners: StorageOwnerLayout list
      SharedControlBlocks: SharedControlBlockPlan list
      SystemAllocator: SystemAllocatorPlan
      Types: PlannedTypeLayout list }

type AbiPlan =
    { Symbol: string
      ReturnType: string
      CallingConvention: string
      PanicExitCode: int32
      FunctionExits: PlannedFunctionExit list
      ForeignFunctions: PlannedForeignFunction list
      Target: TargetIdentity }

and PlannedFunctionExit =
    { FunctionId: FunctionId
      SuccessType: TypeId
      FailureType: TypeId option
      MayPanic: bool
      TagBits: int
      SuccessTag: byte
      FailureTag: byte option
      PanicTag: byte option }

and PlannedForeignFunction =
    { FunctionId: FunctionId
      Symbol: string
      Convention: CCallingConvention
      NativeDependency: string option
      Parameters: CAbiClassification list
      Return: CAbiClassification }

type CodegenUnit =
    { ModuleName: string
      Mir: VerifiedCodegenReady
      Builtins: BuiltinTypes
      CExports: Map<FunctionId, string>
      Layout: LayoutPlan
      Abi: AbiPlan }

type NativeInputKind =
    | SystemLibrary
    | StaticArchive
    | ImportLibrary
    | DynamicLibrary
    | ObjectFile
    | AppleFramework

type NativeLinkInput =
    { Dependency: string
      Id: string
      Kind: NativeInputKind
      Path: string option
      SdkName: string option
      Identity: ContentHash }

type NativeLinkItem =
    | NativeInput of string
    | NativeGroup of string list
    | NativeWholeArchive of string

type RuntimePayload =
    { Id: string
      SourcePath: string
      Destination: string
      Loader: string
      Identity: ContentHash }

type RuntimePackagePlan = { Payloads: RuntimePayload list }

type LinkPlan =
    { Target: TargetIdentity
      LinkerPath: string
      ObjectPaths: string list
      OutputPath: string
      EntrySymbol: string
      NativeInputs: NativeLinkInput list
      NativeOrder: NativeLinkItem list
      Runtime: RuntimePackagePlan
      SystemLibraryPaths: string list
      SystemLibraryHashes: ContentHash list
      Arguments: string list }

type VerifiedLinkPlan = private VerifiedLinkPlan of LinkPlan

[<RequireQualifiedAccess>]
module Abi =
    let private alignUp value alignment =
        ((value + alignment - 1) / alignment) * alignment

    let private layoutTypes builtins (mir: UncheckedMir) : Result<PlannedTypeLayout list, string> =
        let symbolicTypes =
            HashSet<TypeId>(
                (mir.TypeTemplates
                 |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                @ (mir.FunctionTemplates
                   |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
            )

        let mutable symbolicChanged = true

        while symbolicChanged do
            symbolicChanged <- false

            for application in mir.TypeApplications do
                if application.Arguments |> List.exists symbolicTypes.Contains then
                    symbolicChanged <- symbolicTypes.Add application.TypeId || symbolicChanged

            for array in mir.FixedArrays do
                if symbolicTypes.Contains array.ElementTypeId then
                    symbolicChanged <- symbolicTypes.Add array.TypeId || symbolicChanged

        let concreteFixedArrays =
            mir.FixedArrays
            |> List.filter (fun array -> not (symbolicTypes.Contains array.TypeId))

        let definitions =
            mir.Types |> List.map (fun value -> value.TypeId, value) |> Map.ofList

        let fixedArrays =
            concreteFixedArrays |> List.map (fun value -> value.TypeId, value) |> Map.ofList

        let layouts = Dictionary<TypeId, PlannedTypeLayout>()
        let visiting = HashSet<TypeId>()

        let rec sizeAndAlignment (typeId: TypeId) : Result<int * int, string> =
            if typeId = builtins.I32 then
                Ok(4, 4)
            elif typeId = builtins.I64 then
                Ok(8, 8)
            elif typeId = builtins.U8 then
                Ok(1, 1)
            elif typeId = builtins.U16 then
                Ok(2, 2)
            elif typeId = builtins.U32 then
                Ok(4, 4)
            elif typeId = builtins.USize then
                Ok(8, 8)
            elif typeId = builtins.Bool then
                Ok(1, 1)
            elif typeId = builtins.Unit then
                Ok(0, 1)
            elif typeId = builtins.StringView then
                Ok(16, 8)
            elif typeId = builtins.Allocator then
                Ok(16, 8)
            elif typeId = builtins.AllocError then
                Ok(4, 4)
            elif
                typeId = builtins.CChar
                || typeId = builtins.CSChar
                || typeId = builtins.CUChar
                || typeId = builtins.CBool
            then
                Ok(1, 1)
            elif
                typeId = builtins.CShort
                || typeId = builtins.CUShort
                || typeId = builtins.CWChar
            then
                Ok(2, 2)
            elif
                typeId = builtins.CInt
                || typeId = builtins.CUInt
                || typeId = builtins.CLong
                || typeId = builtins.CULong
                || typeId = builtins.CFloat
            then
                Ok(4, 4)
            elif
                typeId = builtins.CLongLong
                || typeId = builtins.CULongLong
                || typeId = builtins.CSize
                || typeId = builtins.CSSize
                || typeId = builtins.CDouble
            then
                Ok(8, 8)
            elif typeId = builtins.CVoid then
                Ok(0, 1)
            elif layouts.ContainsKey typeId then
                let value = layouts[typeId]
                Ok(value.Size, value.Alignment)
            else
                match Map.tryFind typeId definitions, Map.tryFind typeId fixedArrays with
                | None, Some array -> planFixedArray array |> Result.map (fun value -> value.Size, value.Alignment)
                | None, None -> Error "ABI002 layout references an unknown type"
                | Some definition, _ -> plan definition |> Result.map (fun value -> value.Size, value.Alignment)

        and planFixedArray (array: MirFixedArray) : Result<PlannedTypeLayout, string> =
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
                    let stride = alignUp elementSize alignment

                    if stride <> 0 && array.Length > uint64 Int32.MaxValue / uint64 stride then
                        visiting.Remove array.TypeId |> ignore
                        Error "ABI008 fixed-array layout exceeds the admitted target layout range"
                    else
                        let layout =
                            { TypeId = array.TypeId
                              Representation = PlannedFixedArray(array.ElementTypeId, array.Length)
                              Size = int (uint64 stride * array.Length)
                              Alignment = alignment
                              Elements = []
                              TagElementIndex = None
                              TagOffset = None
                              Fields = []
                              Cases = [] }

                        layouts.Add(array.TypeId, layout)
                        visiting.Remove array.TypeId |> ignore
                        Ok layout

        and plan (definition: MirTypeDefinition) : Result<PlannedTypeLayout, string> =
            if layouts.ContainsKey definition.TypeId then
                Ok layouts[definition.TypeId]
            elif not (visiting.Add definition.TypeId) then
                Error "ABI003 recursive value layout"
            else
                let elements =
                    match definition.Kind with
                    | MirStruct
                    | MirViewStruct -> definition.Fields |> List.map _.Type
                    | MirEnum -> [ builtins.I32 ]
                    | MirUnion -> builtins.I32 :: (definition.Cases |> List.collect _.Fields |> List.map _.Type)
                    | MirOpaque representation -> [ representation ]
                    | MirAtomic payload -> [ payload ]
                    | MirSmallList(_, storage, _) -> [ storage; builtins.USize; builtins.USize ]
                    | MirErasedInterface _ -> []
                    | MirFlagsEnum -> []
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

                if definition.Kind = MirFlagsEnum then
                    visiting.Remove definition.TypeId |> ignore
                    Error "ABI004 flags enum layout is not admitted"
                elif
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
                then
                    let representation, size =
                        match definition.Kind with
                        | MirBox _ -> PlannedBoxOwner, 24
                        | MirList _
                        | MirOwnedArray _ -> PlannedListOwner, 56
                        | MirShared payload
                        | MirWeak payload -> PlannedAddress payload, 8
                        | MirErasedInterface _ -> PlannedErasedInterface, 16
                        | MirCallable _ -> PlannedErasedInterface, 16
                        | MirView payload
                        | MirMutView payload -> PlannedAddress payload, 8
                        | MirSpan payload
                        | MirMutableSpan payload -> PlannedAddressCount payload, 16
                        | MirRawPointer(_, payload) -> PlannedAddress payload, 8
                        | MirCFunctionPointer _ -> PlannedAddress builtins.CVoid, 8
                        | _ -> PlannedAggregate, 0

                    let layout =
                        { TypeId = definition.TypeId
                          Representation = representation
                          Size = size
                          Alignment = 8
                          TagElementIndex = None
                          TagOffset = None
                          Fields = []
                          Cases = []
                          Elements = [] }

                    layouts.Add(definition.TypeId, layout)
                    visiting.Remove definition.TypeId |> ignore
                    Ok layout
                elif definition.Kind = MirUnion && definition.Representation.IsSome then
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

                        if
                            packing.IsSome
                            && packing.Value <> 1
                            && values |> List.exists (fun (_, _, a) -> a > packing.Value)
                        then
                            visiting.Remove definition.TypeId |> ignore
                            Error "ABI010 selected C packing is not implemented by the LLVM target owner"
                        else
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
                                      Tag = int32 tag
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
                else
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

                                offset <- alignUp offset elementAlignment
                                offsets.Add offset
                                offset <- offset + size
                                alignment <- max alignment elementAlignment

                    match problem with
                    | Some value ->
                        visiting.Remove definition.TypeId |> ignore
                        Error value
                    | None ->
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
                                  Tag = int32 tag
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
                                  Representation = if packed then PlannedPackedAggregate else PlannedAggregate
                                  Size = alignUp offset alignment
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
                | MirViewStruct -> definition.Fields |> List.map _.Type
                | MirEnum -> [ builtins.I32 ]
                | MirUnion -> builtins.I32 :: (definition.Cases |> List.collect _.Fields |> List.map _.Type)
                | MirOpaque representation -> [ representation ]
                | MirAtomic payload -> [ payload ]
                | MirSmallList(_, storage, _) -> [ storage; builtins.USize; builtins.USize ]
                | MirFlagsEnum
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
            ordered
            |> Seq.fold
                (fun state item ->
                    state
                    |> Result.bind (fun values ->
                        match item with
                        | Choice1Of2 definition -> plan definition |> Result.map (fun value -> value :: values)
                        | Choice2Of2 array -> planFixedArray array |> Result.map (fun value -> value :: values)))
                (Ok [])
            |> Result.map List.rev

    let plan target mir =
        match Target.classifyCodegen target with
        | None -> Error $"ABI001 unsupported target '{target.Triple}'"
        | Some targetKind ->
            let body = Pipeline.value mir
            let builtins = Pipeline.builtins mir

            let mutable panicFunctions =
                body.Functions
                |> List.choose (fun function' ->
                    if
                        function'.Blocks
                        |> List.exists (fun block ->
                            match block.Terminator with
                            | Some MirPanic
                            | Some(MirCheckedBinary _) -> true
                            | Some(MirCheckedRefCount _) -> true
                            | _ -> Pipeline.blockHasCheckedIndex block)
                    then
                        Some function'.FunctionId
                    else
                        None)
                |> Set.ofList

            let mutable changed = true

            while changed do
                let next =
                    body.Functions
                    |> List.fold
                        (fun state function' ->
                            if
                                function'.Blocks
                                |> List.exists (fun block ->
                                    match block.Terminator with
                                    | Some(MirInvokePanic(target, _, _, _))
                                    | Some(MirInvokeFailurePanic(target, _, _, _, _)) ->
                                        panicFunctions.Contains target
                                    | Some(MirSystemBoxAllocate(_, _, arguments, _, _)) ->
                                        arguments
                                        |> List.exists (fun argument ->
                                            match argument.Kind with
                                            | MirCall(target, _) -> panicFunctions.Contains target
                                            | _ -> false)
                                    | _ -> false)
                            then
                                Set.add function'.FunctionId state
                            else
                                state)
                        panicFunctions

                changed <- next <> panicFunctions
                panicFunctions <- next

            layoutTypes builtins body
            |> Result.bind (fun layouts ->
                let definitions =
                    body.Types |> List.map (fun value -> value.TypeId, value) |> Map.ofList

                let fixedArrays =
                    body.FixedArrays |> List.map (fun value -> value.TypeId, value) |> Map.ofList

                let rec ffiValue visiting typeId =
                    match FfiBinding.tryScalar builtins typeId with
                    | Some scalar -> Ok(CScalarValue scalar)
                    | None when Set.contains typeId visiting -> Error "ABI012 recursive C ABI value"
                    | None ->
                        match Map.tryFind typeId fixedArrays, Map.tryFind typeId definitions with
                        | Some array, _ ->
                            ffiValue (Set.add typeId visiting) array.ElementTypeId
                            |> Result.map (fun element -> CFixedArrayValue(element, array.Length))
                        | None, Some definition ->
                            match definition.Kind with
                            | MirRawPointer(kind, payload) -> Ok(CPointerValue(kind, CUnsafeValue("pointee", [])))
                            | MirCFunctionPointer(convention, parameters, result) ->
                                parameters
                                |> List.fold
                                    (fun state parameter ->
                                        state
                                        |> Result.bind (fun values ->
                                            ffiValue (Set.add typeId visiting) parameter
                                            |> Result.map (fun value -> value :: values)))
                                    (Ok [])
                                |> Result.map List.rev
                                |> Result.bind (fun parameterValues ->
                                    ffiValue (Set.add typeId visiting) result
                                    |> Result.map (fun resultValue ->
                                        CFunctionPointerValue(convention, parameterValues, resultValue)))
                            | MirStruct
                            | MirUnion when definition.Representation.IsSome ->
                                let members =
                                    if definition.Kind = MirUnion then
                                        definition.Cases
                                        |> List.collect (fun case' ->
                                            case'.Fields
                                            |> List.map (fun field -> case'.Name + "." + field.Name, field.Type))
                                    else
                                        definition.Fields |> List.map (fun field -> field.Name, field.Type)

                                members
                                |> List.fold
                                    (fun state (name, memberType) ->
                                        state
                                        |> Result.bind (fun values ->
                                            ffiValue (Set.add typeId visiting) memberType
                                            |> Result.map (fun value -> (name, value) :: values)))
                                    (Ok [])
                                |> Result.map (fun values ->
                                    if definition.Kind = MirUnion then
                                        CUnionValue(definition.Name, definition.Representation.Value, List.rev values)
                                    else
                                        CStructValue(
                                            definition.Name,
                                            definition.Representation.Value,
                                            List.rev values
                                        ))
                            | MirOpaque payload when definition.Representation = Some TransparentRepresentation ->
                                ffiValue (Set.add typeId visiting) payload
                                |> Result.map (fun value ->
                                    CStructValue(definition.Name, TransparentRepresentation, [ "Value", value ]))
                            | _ -> Error $"ABI012 '{definition.Name}' is not C ABI compatible"
                        | _ -> Error "ABI012 C ABI references an unknown type"

                let classify typeId convention =
                    ffiValue Set.empty typeId |> Result.bind (Ffi.classify target convention)

                let foreignFunctionsResult =
                    body.ImportedFunctions
                    |> List.choose (fun imported -> imported.Ffi |> Option.map (fun ffi -> imported, ffi))
                    |> List.fold
                        (fun state (imported, ffi) ->
                            state
                            |> Result.bind (fun values ->
                                imported.ParameterTypes
                                |> List.map (fun typeId -> classify typeId ffi.Convention)
                                |> List.fold
                                    (fun parameters item ->
                                        parameters
                                        |> Result.bind (fun values ->
                                            item |> Result.map (fun value -> value :: values)))
                                    (Ok [])
                                |> Result.bind (fun parameters ->
                                    classify imported.ResultType ffi.Convention
                                    |> Result.map (fun result ->
                                        { FunctionId = imported.FunctionId
                                          Symbol = imported.LinkName
                                          Convention = ffi.Convention
                                          NativeDependency = Some ffi.NativeDependency
                                          Parameters = List.rev parameters
                                          Return = result }
                                        :: values))))
                        (Ok [])
                    |> Result.map List.rev
                    |> Result.bind (fun imports ->
                        body.CExports
                        |> List.fold
                            (fun state (functionId, symbol) ->
                                state
                                |> Result.bind (fun values ->
                                    match
                                        body.Functions |> List.tryFind (fun item -> item.FunctionId = functionId)
                                    with
                                    | None -> Error "ABI012 C export has no function body"
                                    | Some function' when
                                        function'.FailureType.IsSome || panicFunctions.Contains function'.FunctionId
                                        ->
                                        Error $"ABI015 C export '{symbol}' must not expose failure or Panic"
                                    | Some function' ->
                                        function'.Parameters
                                        |> List.map (fun parameter -> classify parameter.Type C)
                                        |> List.fold
                                            (fun parameters item ->
                                                parameters
                                                |> Result.bind (fun values ->
                                                    item |> Result.map (fun value -> value :: values)))
                                            (Ok [])
                                        |> Result.bind (fun parameters ->
                                            classify function'.ResultType C
                                            |> Result.map (fun result ->
                                                { FunctionId = functionId
                                                  Symbol = symbol
                                                  Convention = C
                                                  NativeDependency = None
                                                  Parameters = List.rev parameters
                                                  Return = result }
                                                :: values))))
                            (Ok [])
                        |> Result.map (fun exports -> imports @ List.rev exports))

                let layoutsByType =
                    layouts |> List.map (fun value -> value.TypeId, value) |> Map.ofList

                let builtinSizeAndAlignment typeId =
                    if
                        typeId = builtins.I32
                        || typeId = builtins.U32
                        || typeId = builtins.AllocError
                        || typeId = builtins.CInt
                        || typeId = builtins.CUInt
                        || typeId = builtins.CLong
                        || typeId = builtins.CULong
                        || typeId = builtins.CFloat
                    then
                        4, 4
                    elif
                        typeId = builtins.I64
                        || typeId = builtins.USize
                        || typeId = builtins.CLongLong
                        || typeId = builtins.CULongLong
                        || typeId = builtins.CSize
                        || typeId = builtins.CSSize
                        || typeId = builtins.CDouble
                    then
                        8, 8
                    elif
                        typeId = builtins.U16
                        || typeId = builtins.CShort
                        || typeId = builtins.CUShort
                        || typeId = builtins.CWChar
                    then
                        2, 2
                    elif
                        typeId = builtins.U8
                        || typeId = builtins.Bool
                        || typeId = builtins.CChar
                        || typeId = builtins.CSChar
                        || typeId = builtins.CUChar
                        || typeId = builtins.CBool
                    then
                        1, 1
                    elif typeId = builtins.Unit || typeId = builtins.CVoid then
                        0, 1
                    elif typeId = builtins.StringView || typeId = builtins.Allocator then
                        16, 8
                    else
                        let layout = Map.find typeId layoutsByType
                        layout.Size, layout.Alignment

                let rec storageOwner visiting typeId =
                    if Set.contains typeId visiting then
                        None
                    else
                        match Map.tryFind typeId definitions with
                        | Some { Kind = MirBox _ } -> Some([], false)
                        | Some { Kind = MirList _ }
                        | Some { Kind = MirOwnedArray _ } -> Some([], true)
                        | Some { Kind = MirStruct; Fields = [ field ] } ->
                            storageOwner (Set.add typeId visiting) field.Type
                            |> Option.bind (fun (path, isList) ->
                                Map.tryFind typeId layoutsByType
                                |> Option.bind (fun layout ->
                                    layout.Fields
                                    |> List.tryFind (fun candidate -> candidate.FieldId = field.FieldId)
                                    |> Option.map (fun planned -> planned.ElementIndex :: path, isList)))
                        | _ -> None

                foreignFunctionsResult
                |> Result.map (fun foreignFunctions ->
                    { ModuleName = body.ModuleName
                      Mir = mir
                      Builtins = builtins
                      Layout =
                        { TypeName = "i32"
                          Size = 4
                          Alignment = 4
                          Target = target
                          CapturedCapabilities =
                            [ { TypeId = builtins.Allocator
                                Size = 16
                                Alignment = 8
                                ProviderWordIndex = 0u
                                ContextWordIndex = 1u } ]
                          StorageOwners =
                            layouts
                            |> List.choose (fun layout ->
                                match storageOwner Set.empty layout.TypeId with
                                | Some(path, false) ->
                                    Some
                                        { TypeId = layout.TypeId
                                          FieldPath = path
                                          BackingPointerIndex = 0u
                                          CountIndex = None
                                          CapacityIndex = None
                                          ProviderWordIndex = 1u
                                          ContextWordIndex = 2u
                                          DischargeWordIndex = None
                                          CursorIndex = None }
                                | Some(path, true) ->
                                    Some
                                        { TypeId = layout.TypeId
                                          FieldPath = path
                                          BackingPointerIndex = 0u
                                          CountIndex = Some 1u
                                          CapacityIndex = Some 2u
                                          ProviderWordIndex = 3u
                                          ContextWordIndex = 4u
                                          DischargeWordIndex = Some 5u
                                          CursorIndex = Some 6u }
                                | _ -> None)
                          SharedControlBlocks =
                            body.Types
                            |> List.choose (fun definition ->
                                match definition.Kind with
                                | MirShared payload
                                | MirWeak payload -> Some payload
                                | _ -> None)
                            |> List.distinct
                            |> List.map (fun payload ->
                                let payloadSize, payloadAlignment = builtinSizeAndAlignment payload

                                let alignment = max 8 payloadAlignment

                                { PayloadType = payload
                                  Size = alignUp (alignUp 32 alignment + payloadSize) alignment
                                  Alignment = alignment
                                  StrongCountIndex = 0u
                                  WeakCountIndex = 1u
                                  ProviderWordIndex = 2u
                                  ContextWordIndex = 3u
                                  PayloadIndex = 4u })
                          SystemAllocator =
                            match targetKind with
                            | WindowsX64 ->
                                { ProviderWord = 1UL
                                  Library = "kernel32.lib"
                                  GetProcessHeapSymbol = "GetProcessHeap"
                                  AllocateSymbol = "HeapAlloc"
                                  ResizeSymbol = "HeapReAlloc"
                                  FreeSymbol = "HeapFree" }
                            | LinuxX64Llvm ->
                                { ProviderWord = 1UL
                                  Library = "libc"
                                  GetProcessHeapSymbol = ""
                                  AllocateSymbol = "malloc"
                                  ResizeSymbol = "realloc"
                                  FreeSymbol = "free" }
                          Types = layouts }
                      Abi =
                        { Symbol =
                            match targetKind with
                            | WindowsX64 -> "mainCRTStartup"
                            | LinuxX64Llvm -> "main"
                          ReturnType = "i32"
                          CallingConvention =
                            match targetKind with
                            | WindowsX64 -> "win64"
                            | LinuxX64Llvm -> "sysv64"
                          PanicExitCode = 101
                          ForeignFunctions = foreignFunctions
                          FunctionExits =
                            (body.Functions
                             |> List.map (fun function' ->
                                 let mayPanic = panicFunctions.Contains function'.FunctionId

                                 { FunctionId = function'.FunctionId
                                   SuccessType = function'.ResultType
                                   FailureType = function'.FailureType
                                   MayPanic = mayPanic
                                   TagBits = if mayPanic && function'.FailureType.IsSome then 8 else 1
                                   SuccessTag = 0uy
                                   FailureTag = function'.FailureType |> Option.map (fun _ -> 1uy)
                                   PanicTag =
                                     if mayPanic then
                                         Some(if function'.FailureType.IsSome then 2uy else 1uy)
                                     else
                                         None }))
                            @ (body.ImportedFunctions
                               |> List.map (fun function' ->
                                   { FunctionId = function'.FunctionId
                                     SuccessType = function'.ResultType
                                     FailureType = function'.FailureType
                                     MayPanic = function'.MayPanic
                                     TagBits =
                                       if function'.MayPanic && function'.FailureType.IsSome then
                                           8
                                       else
                                           1
                                     SuccessTag = 0uy
                                     FailureTag = function'.FailureType |> Option.map (fun _ -> 1uy)
                                     PanicTag =
                                       if function'.MayPanic then
                                           Some(if function'.FailureType.IsSome then 2uy else 1uy)
                                       else
                                           None }))
                          Target = target }
                      CExports = body.CExports |> Map.ofList }))

    let verify unit = plan unit.Abi.Target unit.Mir = Ok unit

[<RequireQualifiedAccess>]
module LinkPlan =
    let stackProbeLibraryPath =
        lazy
            ([ Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
               Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) ]
             |> Seq.filter Directory.Exists
             |> Seq.collect (fun root ->
                 let visualStudio = Path.Combine(root, "Microsoft Visual Studio")

                 if Directory.Exists visualStudio then
                     Directory.EnumerateFiles(visualStudio, "libcmt.lib", SearchOption.AllDirectories)
                 else
                     Seq.empty)
             |> Seq.filter (fun path ->
                 path.EndsWith(Path.Combine("lib", "x64", "libcmt.lib"), StringComparison.OrdinalIgnoreCase))
             |> Seq.sortDescending
             |> Seq.tryHead)

    let compilerRuntimePath linkerPath =
        let root =
            Directory.GetParent(Path.GetDirectoryName(Path.GetFullPath linkerPath)).FullName

        let clangRoot = Path.Combine(root, "lib", "clang")

        if Directory.Exists clangRoot then
            Directory.EnumerateDirectories clangRoot
            |> Seq.sortDescending
            |> Seq.collect (fun version ->
                [ Path.Combine(version, "lib", "windows", "clang_rt.builtins-x86_64.lib")
                  Path.Combine(version, "lib", "windows", "libclang_rt.builtins-x86_64.a") ])
            |> Seq.tryFind File.Exists
        else
            None

    let systemLibraryPaths () =
        let root =
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Windows Kits",
                "10",
                "Lib"
            )

        let versionRoot =
            if Directory.Exists root then
                Directory.EnumerateDirectories root
                |> Seq.sortDescending
                |> Seq.tryFind (fun version -> File.Exists(Path.Combine(version, "um", "x64", "kernel32.lib")))
                |> Option.defaultValue root
            else
                root

        [ "kernel32.lib"; "shell32.lib" ]
        |> List.map (fun library -> Path.Combine(versionRoot, "um", "x64", library))

    let private nativeArguments (target: TargetIdentity) (inputs: NativeLinkInput list) order =
        let byId = inputs |> List.map (fun input -> input.Id, input) |> Map.ofList

        let sdkLibrary name =
            systemLibraryPaths ()
            |> List.tryHead
            |> Option.map (Path.GetDirectoryName >> fun directory -> Path.Combine(directory, name))
            |> Option.filter File.Exists

        let inputArgument input =
            match input.Kind, input.Path, input.SdkName with
            | (StaticArchive | ImportLibrary | ObjectFile), Some path, None -> Ok(Path.GetFullPath path)
            | SystemLibrary, None, Some name when target.Triple = "x86_64-unknown-linux-gnu" -> Ok("-l" + name)
            | SystemLibrary, None, Some name ->
                sdkLibrary name
                |> Option.map Ok
                |> Option.defaultValue (Error $"LNK009 SDK library does not exist: '{name}'")
            | kind, _, _ -> Error $"LNK009 unsupported or incomplete native input '{input.Id}' ({kind})"

        let resolve id =
            Map.tryFind id byId
            |> Option.map inputArgument
            |> Option.defaultValue (Error $"LNK010 native order references unknown input '{id}'")

        order
        |> List.fold
            (fun state item ->
                state
                |> Result.bind (fun arguments ->
                    match item with
                    | NativeInput id -> resolve id |> Result.map (fun value -> arguments @ [ value ])
                    | NativeGroup ids ->
                        ids
                        |> List.fold
                            (fun groupState id ->
                                groupState
                                |> Result.bind (fun values ->
                                    resolve id |> Result.map (fun value -> values @ [ value ])))
                            (Ok [])
                        |> Result.map (fun values ->
                            if target.Triple = "x86_64-pc-windows-msvc" then
                                arguments @ values
                            else
                                arguments @ [ "-Wl,--start-group" ] @ values @ [ "-Wl,--end-group" ])
                    | NativeWholeArchive id ->
                        resolve id
                        |> Result.map (fun value ->
                            arguments
                            @ if target.Triple = "x86_64-pc-windows-msvc" then
                                  [ $"/wholearchive:{value}" ]
                              else
                                  [ "-Wl,--whole-archive"; value; "-Wl,--no-whole-archive" ])))
            (Ok [])

    let createManyWithNative
        (target: TargetIdentity)
        linkerPath
        objectPaths
        outputPath
        usesSystemAllocator
        nativeInputs
        nativeOrder
        runtime
        =
        let systemLibraries =
            (if target.Triple = "x86_64-pc-windows-msvc" then
                 (compilerRuntimePath linkerPath |> Option.toList)
                 @ (stackProbeLibraryPath.Value |> Option.toList)
                 @ (if usesSystemAllocator then systemLibraryPaths () else [])
             else
                 [])
            |> List.map (fun path -> path, File.ReadAllBytes path |> ContentHash.ofBytes)

        nativeArguments target nativeInputs nativeOrder
        |> Result.map (fun nativeArguments ->
            let arguments =
                (if target.Triple = "x86_64-pc-windows-msvc" then
                     [ "/nologo"
                       "/Brepro"
                       "/nodefaultlib"
                       "/machine:x64"
                       "/subsystem:console"
                       "/entry:mainCRTStartup"
                       $"/out:{Path.GetFullPath outputPath}"
                       yield! objectPaths |> List.map Path.GetFullPath ]
                 else
                     [ "-no-pie"
                       "-o"
                       Path.GetFullPath outputPath
                       yield! objectPaths |> List.map Path.GetFullPath ])
                @ nativeArguments
                @ (systemLibraries |> List.map fst)

            { Target = target
              LinkerPath = Path.GetFullPath linkerPath
              ObjectPaths = objectPaths |> List.map Path.GetFullPath
              OutputPath = Path.GetFullPath outputPath
              EntrySymbol =
                if target.Triple = "x86_64-pc-windows-msvc" then
                    "mainCRTStartup"
                else
                    "main"
              NativeInputs = nativeInputs
              NativeOrder = nativeOrder
              Runtime = runtime
              SystemLibraryPaths = systemLibraries |> List.map fst
              SystemLibraryHashes = systemLibraries |> List.map snd
              Arguments = arguments })

    let createMany target linkerPath objectPaths outputPath usesSystemAllocator =
        createManyWithNative target linkerPath objectPaths outputPath usesSystemAllocator [] [] { Payloads = [] }
        |> Result.defaultWith invalidOp

    let create target linkerPath objectPath outputPath usesSystemAllocator =
        createMany target linkerPath [ objectPath ] outputPath usesSystemAllocator

    let verify plan =
        let linkerName = Path.GetFileName plan.LinkerPath

        let runtimeLibraries =
            if plan.Target.Triple = "x86_64-pc-windows-msvc" then
                (compilerRuntimePath plan.LinkerPath |> Option.toList)
                @ (stackProbeLibraryPath.Value |> Option.toList)
            else
                []

        let systemLibraries = runtimeLibraries @ systemLibraryPaths ()

        let expectedArguments =
            nativeArguments plan.Target plan.NativeInputs plan.NativeOrder
            |> Result.map (fun nativeArguments ->
                (if plan.Target.Triple = "x86_64-pc-windows-msvc" then
                     [ "/nologo"
                       "/Brepro"
                       "/nodefaultlib"
                       "/machine:x64"
                       "/subsystem:console"
                       "/entry:mainCRTStartup"
                       $"/out:{Path.GetFullPath plan.OutputPath}"
                       yield! plan.ObjectPaths |> List.map Path.GetFullPath ]
                 else
                     [ "-no-pie"
                       "-o"
                       Path.GetFullPath plan.OutputPath
                       yield! plan.ObjectPaths |> List.map Path.GetFullPath ])
                @ nativeArguments
                @ plan.SystemLibraryPaths)

        if not (Target.isAdmitted plan.Target) then
            Error "LNK001 unsupported target"
        elif
            plan.EntrySymbol
            <> (if plan.Target.Triple = "x86_64-pc-windows-msvc" then
                    "mainCRTStartup"
                else
                    "main")
        then
            Error "LNK002 invalid entry symbol"
        elif
            (if plan.Target.Triple = "x86_64-pc-windows-msvc" then
                 not (
                     linkerName.Equals("lld-link", StringComparison.OrdinalIgnoreCase)
                     || linkerName.Equals("lld-link.exe", StringComparison.OrdinalIgnoreCase)
                 )
             else
                 not (linkerName.Equals("clang", StringComparison.OrdinalIgnoreCase)))
        then
            Error $"LNK003 target requires {plan.Target.LinkerKind}"
        elif not (File.Exists plan.LinkerPath) then
            Error "LNK004 linker does not exist"
        elif plan.ObjectPaths.IsEmpty || plan.ObjectPaths |> List.exists (File.Exists >> not) then
            Error "LNK005 object file does not exist"
        elif expectedArguments <> Ok plan.Arguments then
            Error "LNK006 link plan differs from the canonical plan"
        elif
            plan.NativeInputs
            |> List.exists (fun input ->
                match input.Path with
                | Some path ->
                    not (File.Exists path)
                    || (File.ReadAllBytes path |> ContentHash.ofBytes) <> input.Identity
                | None -> input.Kind <> SystemLibrary || input.SdkName.IsNone)
        then
            Error "LNK011 native input identity changed"
        elif
            plan.Runtime.Payloads
            |> List.exists (fun payload ->
                Path.IsPathRooted payload.Destination
                || payload.Destination.Split([| '/'; '\\' |], StringSplitOptions.RemoveEmptyEntries)
                   |> Array.contains ".."
                || not (File.Exists payload.SourcePath)
                || (File.ReadAllBytes payload.SourcePath |> ContentHash.ofBytes)
                   <> payload.Identity)
        then
            Error "LNK012 invalid runtime package plan"
        elif plan.SystemLibraryPaths.Length <> plan.SystemLibraryHashes.Length then
            Error "LNK007 incomplete System import plan"
        elif
            plan.SystemLibraryPaths <> runtimeLibraries
            && plan.SystemLibraryPaths <> systemLibraries
        then
            Error "LNK007 non-canonical System import library"
        elif plan.SystemLibraryPaths |> List.exists (File.Exists >> not) then
            Error "LNK007 System import library does not exist"
        elif
            List.zip plan.SystemLibraryPaths plan.SystemLibraryHashes
            |> List.exists (fun (path, expected) -> File.ReadAllBytes path |> ContentHash.ofBytes <> expected)
        then
            Error "LNK008 System import library identity changed"
        else
            Ok(VerifiedLinkPlan plan)

    let value (VerifiedLinkPlan plan) = plan
