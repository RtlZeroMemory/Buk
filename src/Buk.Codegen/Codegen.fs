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
    | PlannedCallable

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

type NativeThreadOutcomePlan =
    { OutcomeType: TypeId
      CompletedCase: CaseId
      CompletedValueField: FieldId
      FailedCase: CaseId
      FailedErrorField: FieldId
      PanickedCase: CaseId
      PanickedReportField: FieldId }

type NativeThreadHandlePlan =
    { HandleType: TypeId
      HandleStorageField: FieldId
      StorageType: TypeId
      NativeField: FieldId
      StateField: FieldId
      Outcome: NativeThreadOutcomePlan }

type NativeThreadSpawnPlan =
    { SpawnType: TypeId
      WorkType: TypeId
      StartedCase: CaseId
      StartedHandleField: FieldId
      NotStartedCase: CaseId
      NotStartedFailureField: FieldId
      FailureType: TypeId
      FailureWorkField: FieldId
      FailureErrorField: FieldId
      HandleType: TypeId }

type NativeThreadScopeSpawnPlan =
    { ScopeType: TypeId
      ScopeCapacityField: FieldId
      ScopeAcceptedField: FieldId
      SpawnType: TypeId
      WorkType: TypeId
      StartedCase: CaseId
      StartedHandleField: FieldId
      CapacityCase: CaseId
      CapacityWorkField: FieldId
      HandleType: TypeId }

type NativeThreadRuntimePlan =
    { StartFunctionId: FunctionId
      JoinFunctionId: FunctionId
      NativeHandleType: TypeId
      StartResultType: TypeId
      StartedCase: CaseId
      StartedHandleField: FieldId
      FailedCase: CaseId
      FailedErrorField: FieldId
      Handles: Map<TypeId, NativeThreadHandlePlan>
      Spawns: Map<TypeId, NativeThreadSpawnPlan>
      ScopeSpawns: Map<TypeId, NativeThreadScopeSpawnPlan> }

type private RuntimeLinkFunction =
    { Role: RuntimeLinkRole
      FunctionId: FunctionId
      OwnerTypeId: TypeId option
      IsCleanup: bool
      HasReceiver: bool
      UnsafeCallerObligation: bool
      CompilerPrimitive: CompilerPrimitive option
      ConcurrencyPrimitive: ConcurrencyPrimitive option
      Ffi: bool
      ParameterRoles: ParameterRole list
      ParameterModes: PassingMode list
      ParameterTypes: TypeId list
      ResultType: TypeId
      FailureType: TypeId option
      Execution: ExecutionKind }

type private NativeThreadUse =
    | NativeSpawnUse of spawnType: TypeId * workType: TypeId * resultType: TypeId * failureType: TypeId option
    | NativeJoinUse of handleType: TypeId * outcomeType: TypeId * cleanupJoin: bool
    | NativeScopeSpawnUse of
        scopeType: TypeId *
        spawnType: TypeId *
        workType: TypeId *
        resultType: TypeId *
        failureType: TypeId option
    | InvalidNativeThreadUse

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
      NativeThread: NativeThreadRuntimePlan option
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

    let private cScalarSizeAndAlignment target scalar =
        Ffi.scalarLayout target scalar
        |> Result.map (fun layout -> layout.CSize, layout.CAlignment)

    let private layoutTypes target builtins (mir: UncheckedMir) : Result<PlannedTypeLayout list, string> =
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
            elif typeId = builtins.CShort || typeId = builtins.CUShort then
                Ok(2, 2)
            elif typeId = builtins.CInt || typeId = builtins.CUInt || typeId = builtins.CFloat then
                Ok(4, 4)
            elif typeId = builtins.CLong then
                cScalarSizeAndAlignment target CScalar.CLong
            elif typeId = builtins.CULong then
                cScalarSizeAndAlignment target CScalar.CULong
            elif typeId = builtins.CWChar then
                cScalarSizeAndAlignment target CScalar.CWChar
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
                    | MirViewStruct
                    | MirTuple _ -> definition.Fields |> List.map _.Type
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
                        | MirCallable _ -> PlannedCallable, 24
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
                | MirViewStruct
                | MirTuple _ -> definition.Fields |> List.map _.Type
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

    let private nativeThreadUses (body: UncheckedMir) =
        let rec uses cleanupJoin (value: MirValue) =
            let current =
                match value.Kind with
                | MirUnary(MirThreadSpawn _, ({ Kind = MirClosedThunk(_, _, resultType, failureType, _) } as work)) ->
                    [ NativeSpawnUse(value.Type, work.Type, resultType, failureType) ]
                | MirUnary(MirThreadSpawn _, _) -> [ InvalidNativeThreadUse ]
                | MirUnary(MirThreadJoin _, handle) -> [ NativeJoinUse(handle.Type, value.Type, cleanupJoin) ]
                | MirBinary(scope,
                            MirThreadScopeSpawn _,
                            ({ Kind = MirClosedThunk(_, _, resultType, failureType, _) } as work)) ->
                    [ NativeScopeSpawnUse(scope.Type, value.Type, work.Type, resultType, failureType) ]
                | MirBinary(_, MirThreadScopeSpawn _, _) -> [ InvalidNativeThreadUse ]
                | _ -> []

            let many values =
                values |> List.collect (uses cleanupJoin)

            current
            @ (match value.Kind with
               | MirCall(_, values)
               | MirInterfaceCall(_, _, _, values, _)
               | MirAtomicOperation(_, values)
               | MirFixedArrayValue values
               | MirSumCase(_, _, values) -> many values
               | MirCallableCall(callable, values) -> many (callable :: values)
               | MirClosedThunk(_, captures, _, _, _)
               | MirProduct(_, captures) -> captures |> List.map snd |> many
               | MirTransfer(_, _, nested)
               | MirPass(_, _, _, _, nested)
               | MirOpaquePack(_, nested)
               | MirErasedPack(_, _, nested)
               | MirUnary(_, nested)
               | MirField(nested, _)
               | MirCaseTest(nested, _)
               | MirCasePayload(nested, _, _)
               | MirAwait nested
               | MirFixedArrayRepeat(nested, _) -> uses cleanupJoin nested
               | MirBinary(left, _, right) -> many [ left; right ]
               | _ -> [])

        body.Functions
        |> List.collect (fun function' ->
            let cleanupJoin =
                function'.IsCleanup && function'.ConcurrencyPrimitive = Some NativeThreadJoin

            function'.Blocks
            |> List.collect (fun block ->
                let instruction =
                    function
                    | MirStoreLocal(_, value)
                    | MirStoreField(_, _, value)
                    | MirEvaluate value -> uses cleanupJoin value
                    | _ -> []

                let terminator =
                    function
                    | Some(MirReturn value)
                    | Some(MirFail value)
                    | Some(MirBranch(value, _, _))
                    | Some(MirTryResult(value, _, _, _, _)) -> uses cleanupJoin value
                    | Some(MirInvoke(_, values, _, _))
                    | Some(MirInvokeNoPanic(_, values, _))
                    | Some(MirInvokePanic(_, values, _, _))
                    | Some(MirInvokeFailurePanic(_, values, _, _, _))
                    | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
                    | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
                    | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
                    | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
                    | Some(MirBoxCreate(_, _, values, _, _))
                    | Some(MirSystemBoxAllocate(_, _, values, _, _)) -> values |> List.collect (uses cleanupJoin)
                    | Some(MirCallableInvoke(callable, values, _, _, _)) ->
                        (callable :: values) |> List.collect (uses cleanupJoin)
                    | Some(MirListReserve(left, right, _, _))
                    | Some(MirSystemListReserve(left, right, _, _))
                    | Some(MirSmallListAdd(left, right, _, _))
                    | Some(MirCheckedBinary(left, _, right, _, _, _)) ->
                        [ left; right ] |> List.collect (uses cleanupJoin)
                    | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                        [ receiver; index; value ] |> List.collect (uses cleanupJoin)
                    | Some(MirCheckedRefCount(_, value, _, _, _)) -> uses cleanupJoin value
                    | _ -> []

                (block.Instructions |> List.collect instruction) @ terminator block.Terminator))

    let plan target mir =
        match Target.classifyCodegen target with
        | None -> Error $"ABI001 unsupported target '{target.Triple}'"
        | Some targetKind ->
            let body = Pipeline.value mir
            let builtins = Pipeline.builtins mir
            let threadTemplates = Pipeline.nativeThreadTemplates mir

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

            layoutTypes target builtins body
            |> Result.bind (fun layouts ->
                let definitions =
                    body.Types |> List.map (fun value -> value.TypeId, value) |> Map.ofList

                let fixedArrays =
                    body.FixedArrays |> List.map (fun value -> value.TypeId, value) |> Map.ofList

                let runtimeLinks =
                    [ yield!
                          body.Functions
                          |> List.choose (fun function' ->
                              function'.RuntimeLinkRole
                              |> Option.map (fun role ->
                                  { Role = role
                                    FunctionId = function'.FunctionId
                                    OwnerTypeId = function'.OwnerTypeId
                                    IsCleanup = function'.IsCleanup
                                    HasReceiver = function'.HasReceiver
                                    UnsafeCallerObligation = function'.UnsafeCallerObligation
                                    CompilerPrimitive = function'.CompilerPrimitive
                                    ConcurrencyPrimitive = function'.ConcurrencyPrimitive
                                    Ffi = false
                                    ParameterRoles = function'.Parameters |> List.map _.Role
                                    ParameterModes = function'.Parameters |> List.map _.Mode
                                    ParameterTypes = function'.Parameters |> List.map _.Type
                                    ResultType = function'.ResultType
                                    FailureType = function'.FailureType
                                    Execution = function'.Execution }))
                      yield!
                          body.ImportedFunctions
                          |> List.choose (fun function' ->
                              function'.RuntimeLinkRole
                              |> Option.map (fun role ->
                                  { Role = role
                                    FunctionId = function'.FunctionId
                                    OwnerTypeId = function'.OwnerTypeId
                                    IsCleanup = function'.IsCleanup
                                    HasReceiver = function'.HasReceiver
                                    UnsafeCallerObligation = function'.UnsafeCallerObligation
                                    CompilerPrimitive = None
                                    ConcurrencyPrimitive = function'.ConcurrencyPrimitive
                                    Ffi = function'.Ffi.IsSome
                                    ParameterRoles = function'.ParameterRoles
                                    ParameterModes = function'.ParameterModes
                                    ParameterTypes = function'.ParameterTypes
                                    ResultType = function'.ResultType
                                    FailureType = function'.FailureType
                                    Execution = function'.Execution })) ]

                let nativeUses = nativeThreadUses body

                let nativeThreadPlan =
                    if nativeUses.IsEmpty then
                        Ok None
                    else
                        let exact role =
                            runtimeLinks |> List.filter (_.Role >> (=) role) |> List.tryExactlyOne

                        let nativeLinks =
                            runtimeLinks
                            |> List.filter (fun function' ->
                                function'.Role = NativeThreadStartSupport
                                || function'.Role = NativeThreadJoinSupport)

                        let one (values: Set<TypeId>) =
                            values |> Set.toList |> List.tryExactlyOne

                        let hasSpawnUse =
                            nativeUses
                            |> List.exists (function
                                | NativeSpawnUse _ -> true
                                | _ -> false)

                        let hasScopeUse =
                            nativeUses
                            |> List.exists (function
                                | NativeScopeSpawnUse _ -> true
                                | _ -> false)

                        let required needed values =
                            if needed then one values else Some builtins.Unit

                        match
                            required hasSpawnUse threadTemplates.SpawnTypeTemplates,
                            one threadTemplates.HandleTypeTemplates,
                            one threadTemplates.OutcomeTypeTemplates,
                            required hasScopeUse threadTemplates.ScopeTypeTemplates,
                            required hasScopeUse threadTemplates.ScopeSpawnTypeTemplates,
                            exact NativeThreadStartSupport,
                            exact NativeThreadJoinSupport
                        with
                        | Some spawnTypeTemplate,
                          Some handleTypeTemplate,
                          Some outcomeTypeTemplate,
                          Some scopeTypeTemplate,
                          Some scopeSpawnTypeTemplate,
                          Some start,
                          Some join when nativeLinks.Length = 2 ->
                            let common (function': RuntimeLinkFunction) =
                                function'.OwnerTypeId.IsNone
                                && not function'.IsCleanup
                                && not function'.HasReceiver
                                && not function'.UnsafeCallerObligation
                                && function'.CompilerPrimitive.IsNone
                                && function'.ConcurrencyPrimitive.IsNone
                                && not function'.Ffi
                                && function'.FailureType.IsNone
                                && function'.Execution = Direct

                            let nullableVoid typeId =
                                match Map.tryFind typeId definitions with
                                | Some { Kind = MirRawPointer(NullableMutablePointer, payload) } ->
                                    payload = builtins.CVoid
                                | _ -> false

                            let applications =
                                body.TypeApplications
                                |> List.map (fun application -> application.TypeId, application)
                                |> Map.ofList

                            let instantiation template arguments =
                                body.TypeApplications
                                |> List.filter (fun application ->
                                    application.TemplateTypeId = template
                                    && application.Arguments = arguments
                                    && application.Concrete)
                                |> List.tryExactlyOne

                            let outcomePlan resultType failureType =
                                match instantiation outcomeTypeTemplate [ resultType; failureType ] with
                                | Some application ->
                                    match Map.tryFind application.TypeId definitions with
                                    | Some { Kind = MirUnion
                                             Cases = [ completed; failed; panicked ] } ->
                                        match completed.Fields, failed.Fields, panicked.Fields with
                                        | [ completedValue ], [ failedError ], [ panickedReport ] when
                                            completedValue.Type = resultType
                                            && failedError.Type = failureType
                                            && panickedReport.Type = builtins.I32
                                            ->
                                            Ok
                                                { OutcomeType = application.TypeId
                                                  CompletedCase = completed.CaseId
                                                  CompletedValueField = completedValue.FieldId
                                                  FailedCase = failed.CaseId
                                                  FailedErrorField = failedError.FieldId
                                                  PanickedCase = panicked.CaseId
                                                  PanickedReportField = panickedReport.FieldId }
                                        | _ -> Error "ABI016 invalid native Thread outcome cases"
                                    | _ -> Error "ABI016 invalid native Thread outcome contract"
                                | None -> Error "ABI016 invalid native Thread outcome instantiation"

                            let handlePlan nativeHandleType resultType failureType handleType =
                                match Map.tryFind handleType applications, Map.tryFind handleType definitions with
                                | Some application,
                                  Some { Kind = MirOpaque storageType
                                         MoveOnlyRoot = true
                                         MustDropRoot = true
                                         Fields = [ handleStorageField ] } when
                                    application.TemplateTypeId = handleTypeTemplate
                                    && application.Concrete
                                    && application.Arguments = [ resultType; failureType ]
                                    && handleStorageField.Type = storageType
                                    ->
                                    match Map.tryFind storageType definitions with
                                    | Some { Kind = MirStruct
                                             Fields = [ nativeField; stateField ] } when
                                        nativeField.Type = nativeHandleType && nullableVoid stateField.Type
                                        ->
                                        outcomePlan resultType failureType
                                        |> Result.map (fun outcome ->
                                            { HandleType = handleType
                                              HandleStorageField = handleStorageField.FieldId
                                              StorageType = storageType
                                              NativeField = nativeField.FieldId
                                              StateField = stateField.FieldId
                                              Outcome = outcome })
                                    | _ -> Error "ABI016 invalid native Thread handle storage contract"
                                | _ -> Error "ABI016 invalid native Thread handle contract"

                            let spawnPlan nativeHandleType spawnType workType resultType failureType =
                                let failureType = defaultArg failureType builtins.Unit

                                match Map.tryFind spawnType applications, Map.tryFind spawnType definitions with
                                | Some application,
                                  Some { Kind = MirUnion
                                         Cases = [ started; notStarted ] } when
                                    application.TemplateTypeId = spawnTypeTemplate
                                    && application.Concrete
                                    && application.Arguments = [ resultType; failureType; workType ]
                                    ->
                                    match started.Fields, notStarted.Fields with
                                    | [ startedHandle ], [ notStartedFailure ] ->
                                        match
                                            Map.tryFind notStartedFailure.Type applications,
                                            Map.tryFind notStartedFailure.Type definitions
                                        with
                                        | Some failureApplication,
                                          Some { Kind = MirStruct
                                                 Fields = [ failureWork; failureError ] } when
                                            failureApplication.Concrete
                                            && failureApplication.Arguments = [ workType ]
                                            && failureWork.Type = workType
                                            && failureError.Type = builtins.I32
                                            ->
                                            handlePlan nativeHandleType resultType failureType startedHandle.Type
                                            |> Result.map (fun handle ->
                                                { SpawnType = spawnType
                                                  WorkType = workType
                                                  StartedCase = started.CaseId
                                                  StartedHandleField = startedHandle.FieldId
                                                  NotStartedCase = notStarted.CaseId
                                                  NotStartedFailureField = notStartedFailure.FieldId
                                                  FailureType = notStartedFailure.Type
                                                  FailureWorkField = failureWork.FieldId
                                                  FailureErrorField = failureError.FieldId
                                                  HandleType = startedHandle.Type },
                                                handle)
                                        | _ -> Error "ABI016 invalid native Thread start-failure contract"
                                    | _ -> Error "ABI016 invalid native Thread spawn cases"
                                | _ -> Error "ABI016 invalid native Thread spawn contract"

                            let scopeSpawnPlan nativeHandleType scopeType spawnType workType resultType failureType =
                                let failureType = defaultArg failureType builtins.Unit

                                match
                                    Map.tryFind scopeType applications,
                                    Map.tryFind scopeType definitions,
                                    Map.tryFind spawnType applications,
                                    Map.tryFind spawnType definitions
                                with
                                | Some scopeApplication,
                                  Some { Kind = MirStruct
                                         MoveOnlyRoot = true
                                         MustDropRoot = true
                                         Fields = [ _; capacityField; acceptedField ] },
                                  Some application,
                                  Some { Kind = MirUnion
                                         Cases = [ started; capacity ] } when
                                    scopeApplication.TemplateTypeId = scopeTypeTemplate
                                    && scopeApplication.Arguments = [ failureType ]
                                    && scopeApplication.Concrete
                                    && application.TemplateTypeId = scopeSpawnTypeTemplate
                                    && application.Concrete
                                    && capacityField.Type = builtins.USize
                                    && acceptedField.Type = builtins.USize
                                    && application.Arguments = [ resultType; failureType; workType ]
                                    ->
                                    match started.Fields, capacity.Fields with
                                    | [ startedHandle ], [ capacityWork ] when capacityWork.Type = workType ->
                                        handlePlan nativeHandleType resultType failureType startedHandle.Type
                                        |> Result.map (fun handle ->
                                            { ScopeType = scopeType
                                              ScopeCapacityField = capacityField.FieldId
                                              ScopeAcceptedField = acceptedField.FieldId
                                              SpawnType = spawnType
                                              WorkType = workType
                                              StartedCase = started.CaseId
                                              StartedHandleField = startedHandle.FieldId
                                              CapacityCase = capacity.CaseId
                                              CapacityWorkField = capacityWork.FieldId
                                              HandleType = startedHandle.Type },
                                            handle)
                                    | _ -> Error "ABI016 invalid native Thread scope-spawn cases"
                                | _ -> Error "ABI016 invalid native Thread scope-spawn contract"

                            let addExact key value values =
                                match Map.tryFind key values with
                                | None -> Ok(Map.add key value values)
                                | Some existing when existing = value -> Ok values
                                | Some _ -> Error "ABI016 conflicting native Thread instantiation contract"

                            let highLevelPlans nativeHandleType =
                                nativeUses
                                |> List.fold
                                    (fun state use' ->
                                        state
                                        |> Result.bind (fun (handles, spawns, scopeSpawns) ->
                                            match use' with
                                            | NativeSpawnUse(spawnType, workType, resultType, failureType) ->
                                                spawnPlan nativeHandleType spawnType workType resultType failureType
                                                |> Result.bind (fun (spawn, handle) ->
                                                    addExact handle.HandleType handle handles
                                                    |> Result.bind (fun handles ->
                                                        addExact spawn.SpawnType spawn spawns
                                                        |> Result.map (fun spawns -> handles, spawns, scopeSpawns)))
                                            | NativeJoinUse(handleType, outcomeType, cleanupJoin) ->
                                                match Map.tryFind handleType applications with
                                                | Some { TemplateTypeId = template
                                                         Arguments = [ resultType; failureType ]
                                                         Concrete = true } when template = handleTypeTemplate ->
                                                    handlePlan nativeHandleType resultType failureType handleType
                                                    |> Result.bind (fun handle ->
                                                        if
                                                            (cleanupJoin && outcomeType <> builtins.Unit)
                                                            || (not cleanupJoin
                                                                && outcomeType <> handle.Outcome.OutcomeType)
                                                        then
                                                            Error "ABI016 native Thread join outcome mismatch"
                                                        else
                                                            addExact handle.HandleType handle handles
                                                            |> Result.map (fun handles ->
                                                                handles, spawns, scopeSpawns))
                                                | _ -> Error "ABI016 invalid native Thread join instantiation"
                                            | NativeScopeSpawnUse(scopeType,
                                                                  spawnType,
                                                                  workType,
                                                                  resultType,
                                                                  failureType) ->
                                                scopeSpawnPlan
                                                    nativeHandleType
                                                    scopeType
                                                    spawnType
                                                    workType
                                                    resultType
                                                    failureType
                                                |> Result.bind (fun (scopeSpawn, handle) ->
                                                    addExact handle.HandleType handle handles
                                                    |> Result.bind (fun handles ->
                                                        addExact scopeSpawn.SpawnType scopeSpawn scopeSpawns
                                                        |> Result.map (fun scopeSpawns ->
                                                            handles, spawns, scopeSpawns)))
                                            | InvalidNativeThreadUse ->
                                                Error "ABI016 invalid native Thread carrier residue"))
                                    (Ok(Map.empty, Map.empty, Map.empty))

                            match
                                start.ParameterTypes, Map.tryFind start.ResultType definitions, join.ParameterTypes
                            with
                            | [ callbackType; contextType ],
                              Some { Kind = MirUnion
                                     Cases = [ started; failed ] },
                              [ joinHandleType ] when
                                common start
                                && common join
                                && start.ParameterRoles = [ Ordinary; Ordinary ]
                                && start.ParameterModes = [ Look; Look ]
                                && join.ParameterRoles = [ Ordinary ]
                                && join.ParameterModes = [ Take ]
                                && join.ResultType = builtins.Bool
                                && nullableVoid contextType
                                && started.Fields.Length = 1
                                && failed.Fields.Length = 1
                                && failed.Fields.Head.Type = builtins.I32
                                && joinHandleType = started.Fields.Head.Type
                                && (match Map.tryFind callbackType definitions with
                                    | Some { Kind = MirCFunctionPointer(C, [ parameter ], result) } ->
                                        parameter = contextType
                                        && result = (match targetKind with
                                                     | WindowsX64 -> builtins.U32
                                                     | LinuxX64Llvm -> contextType)
                                    | _ -> false)
                                && (match Map.tryFind joinHandleType definitions with
                                    | Some { Kind = MirOpaque _
                                             MoveOnlyRoot = true
                                             MustDropRoot = true } -> true
                                    | _ -> false)
                                ->
                                highLevelPlans joinHandleType
                                |> Result.map (fun (handles, spawns, scopeSpawns) ->
                                    Some
                                        { StartFunctionId = start.FunctionId
                                          JoinFunctionId = join.FunctionId
                                          NativeHandleType = joinHandleType
                                          StartResultType = start.ResultType
                                          StartedCase = started.CaseId
                                          StartedHandleField = started.Fields.Head.FieldId
                                          FailedCase = failed.CaseId
                                          FailedErrorField = failed.Fields.Head.FieldId
                                          Handles = handles
                                          Spawns = spawns
                                          ScopeSpawns = scopeSpawns })
                            | _ -> Error "ABI016 invalid native thread runtime-link contract"
                        | _ -> Error "ABI016 native thread runtime-link roles must be unique and paired"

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
                                        function'.FailureType.IsSome
                                        || panicFunctions.Contains function'.FunctionId
                                        || function'.Execution <> Direct
                                        ->
                                        Error
                                            $"ABI015 C export '{symbol}' must not expose failure, Panic, or suspension"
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
                    elif typeId = builtins.U16 || typeId = builtins.CShort || typeId = builtins.CUShort then
                        2, 2
                    elif typeId = builtins.CLong then
                        cScalarSizeAndAlignment target CScalar.CLong |> Result.defaultWith invalidOp
                    elif typeId = builtins.CULong then
                        cScalarSizeAndAlignment target CScalar.CULong |> Result.defaultWith invalidOp
                    elif typeId = builtins.CWChar then
                        cScalarSizeAndAlignment target CScalar.CWChar |> Result.defaultWith invalidOp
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

                nativeThreadPlan
                |> Result.bind (fun nativeThread ->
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
                              NativeThread = nativeThread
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
                          CExports = body.CExports |> Map.ofList })))

    let verify unit = plan unit.Abi.Target unit.Mir = Ok unit

[<RequireQualifiedAccess>]
module LinkPlan =
    let private canonicalRuntimePlan runtime =
        runtime.Payloads
        |> List.fold
            (fun state payload ->
                state
                |> Result.bind (fun payloads ->
                    Loader.normalizeRuntimeDestination payload.Destination
                    |> Result.mapError (fun _ -> "LNK012 invalid runtime package plan")
                    |> Result.map (fun destination ->
                        { payload with
                            Destination = destination }
                        :: payloads)))
            (Ok [])
        |> Result.map (fun payloads -> { Payloads = List.rev payloads })

    let private runtimeDestinationsAreDisjoint plan =
        let comparison =
            if plan.Target.Triple = "x86_64-pc-windows-msvc" then
                StringComparison.OrdinalIgnoreCase
            else
                StringComparison.Ordinal

        let collides (left: string) (right: string) =
            String.Equals(left, right, comparison)
            || left.StartsWith(right + "/", comparison)
            || right.StartsWith(left + "/", comparison)

        let outputRoot = Path.GetDirectoryName(Path.GetFullPath plan.OutputPath)

        let relativeArtifact path =
            let relative =
                Path.GetRelativePath(outputRoot, Path.GetFullPath path).Replace('\\', '/')

            if relative = ".." || relative.StartsWith("../", StringComparison.Ordinal) then
                None
            else
                Some relative

        let artifacts =
            Path.GetFileName plan.OutputPath
            :: (plan.ObjectPaths
                |> List.collect (fun path -> [ path; Path.ChangeExtension(path, ".bki") ])
                |> List.choose relativeArtifact)

        let destinations = plan.Runtime.Payloads |> List.map _.Destination

        (destinations
         |> List.exists (fun destination -> artifacts |> List.exists (collides destination)))
        || (destinations
            |> List.indexed
            |> List.exists (fun (index, destination) ->
                destinations |> List.skip (index + 1) |> List.exists (collides destination)))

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

    let private sdkLibraryPath name =
        let root =
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Windows Kits",
                "10",
                "Lib"
            )

        if Directory.Exists root then
            Directory.EnumerateDirectories root
            |> Seq.sortDescending
            |> Seq.collect (fun version ->
                [ Path.Combine(version, "um", "x64", name)
                  Path.Combine(version, "ucrt", "x64", name) ])
            |> Seq.tryFind File.Exists
        else
            None

    let private nativeArguments (target: TargetIdentity) (inputs: NativeLinkInput list) order =
        let byId = inputs |> List.map (fun input -> input.Id, input) |> Map.ofList

        let inputArgument input =
            match input.Kind, input.Path, input.SdkName with
            | (StaticArchive | ImportLibrary | ObjectFile), Some path, None -> Ok(Path.GetFullPath path)
            | SystemLibrary, None, Some name when
                Loader.isValidSdkName name && target.Triple = "x86_64-unknown-linux-gnu"
                ->
                Ok("-l" + name)
            | SystemLibrary, None, Some name when Loader.isValidSdkName name ->
                sdkLibraryPath name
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

        canonicalRuntimePlan runtime
        |> Result.bind (fun runtime ->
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
                  Arguments = arguments }))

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
                | None ->
                    input.Kind <> SystemLibrary
                    || input.SdkName |> Option.exists (Loader.isValidSdkName >> not)
                    || input.SdkName.IsNone)
        then
            Error "LNK011 native input identity changed"
        elif
            plan.Runtime.Payloads
            |> List.exists (fun payload ->
                Loader.normalizeRuntimeDestination payload.Destination <> Ok payload.Destination
                || not (Loader.isValidSdkName payload.Loader)
                || not (File.Exists payload.SourcePath)
                || (File.ReadAllBytes payload.SourcePath |> ContentHash.ofBytes)
                   <> payload.Identity)
        then
            Error "LNK012 invalid runtime package plan"
        elif runtimeDestinationsAreDisjoint plan then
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
