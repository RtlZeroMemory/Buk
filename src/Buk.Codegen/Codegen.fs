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
      BackingPointerIndex: uint32
      CountIndex: uint32 option
      CapacityIndex: uint32 option
      ProviderWordIndex: uint32
      ContextWordIndex: uint32 }

type SystemAllocatorPlan =
    { ProviderWord: uint64
      Library: string
      GetProcessHeapSymbol: string
      AllocateSymbol: string
      FreeSymbol: string }

type LayoutPlan =
    { TypeName: string
      Size: int
      Alignment: int
      Target: TargetIdentity
      CapturedCapabilities: CapturedCapabilityLayout list
      StorageOwners: StorageOwnerLayout list
      SystemAllocator: SystemAllocatorPlan
      Types: PlannedTypeLayout list }

type AbiPlan =
    { Symbol: string
      ReturnType: string
      CallingConvention: string
      PanicExitCode: int32
      FunctionExits: PlannedFunctionExit list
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

type CodegenUnit =
    { ModuleName: string
      Mir: VerifiedCodegenReady
      Builtins: BuiltinTypes
      Layout: LayoutPlan
      Abi: AbiPlan }

type LinkPlan =
    { Target: TargetIdentity
      LinkerPath: string
      ObjectPaths: string list
      OutputPath: string
      EntrySymbol: string
      SystemLibraryPath: string option
      SystemLibraryHash: ContentHash option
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
            elif typeId = builtins.U8 then
                Ok(1, 1)
            elif typeId = builtins.USize then
                Ok(8, 8)
            elif typeId = builtins.Bool then
                Ok(1, 1)
            elif typeId = builtins.Unit then
                Ok(0, 1)
            elif typeId = builtins.Allocator then
                Ok(16, 8)
            elif typeId = builtins.AllocError then
                Ok(4, 4)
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
                    | MirErasedInterface _ -> []
                    | MirFlagsEnum -> []
                    | MirBox _
                    | MirList _ -> []
                    | MirView _
                    | MirMutView _
                    | MirSpan _
                    | MirMutableSpan _ -> []

                if definition.Kind = MirFlagsEnum then
                    visiting.Remove definition.TypeId |> ignore
                    Error "ABI004 flags enum layout is not admitted"
                elif
                    match definition.Kind with
                    | MirBox _
                    | MirList _
                    | MirErasedInterface _
                    | MirView _
                    | MirMutView _
                    | MirSpan _
                    | MirMutableSpan _ -> true
                    | _ -> false
                then
                    let representation, size =
                        match definition.Kind with
                        | MirBox _ -> PlannedBoxOwner, 24
                        | MirList _ -> PlannedListOwner, 40
                        | MirErasedInterface _ -> PlannedErasedInterface, 16
                        | MirView payload
                        | MirMutView payload -> PlannedAddress payload, 8
                        | MirSpan payload
                        | MirMutableSpan payload -> PlannedAddressCount payload, 16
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
                else
                    let offsets = ResizeArray<int>()
                    let mutable offset = 0
                    let mutable alignment = 1
                    let mutable problem = None

                    for element in elements do
                        if problem.IsNone then
                            match sizeAndAlignment element with
                            | Error value -> problem <- Some value
                            | Ok(size, elementAlignment) ->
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

                        let value: PlannedTypeLayout =
                            { TypeId = definition.TypeId
                              Representation = PlannedAggregate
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
                | MirFlagsEnum
                | MirBox _
                | MirList _
                | MirErasedInterface _
                | MirView _
                | MirMutView _
                | MirSpan _
                | MirMutableSpan _ -> []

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
        if not (Target.isAdmitted target) then
            Error $"ABI001 unsupported target '{target.Triple}'"
        else
            let body = Pipeline.value mir
            let builtins = Pipeline.builtins mir

            let mutable panicFunctions =
                body.Functions
                |> List.choose (fun function' ->
                    if function'.Blocks |> List.exists (fun block -> block.Terminator = Some MirPanic) then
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
                                    | _ -> false)
                            then
                                Set.add function'.FunctionId state
                            else
                                state)
                        panicFunctions

                changed <- next <> panicFunctions
                panicFunctions <- next

            layoutTypes builtins body
            |> Result.map (fun layouts ->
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
                            match
                                Map.tryFind
                                    layout.TypeId
                                    (body.Types |> List.map (fun t -> t.TypeId, t) |> Map.ofList)
                            with
                            | Some { Kind = MirBox _ } ->
                                Some
                                    { TypeId = layout.TypeId
                                      BackingPointerIndex = 0u
                                      CountIndex = None
                                      CapacityIndex = None
                                      ProviderWordIndex = 1u
                                      ContextWordIndex = 2u }
                            | Some { Kind = MirList _ } ->
                                Some
                                    { TypeId = layout.TypeId
                                      BackingPointerIndex = 0u
                                      CountIndex = Some 1u
                                      CapacityIndex = Some 2u
                                      ProviderWordIndex = 3u
                                      ContextWordIndex = 4u }
                            | _ -> None)
                      SystemAllocator =
                        { ProviderWord = 1UL
                          Library = "kernel32.lib"
                          GetProcessHeapSymbol = "GetProcessHeap"
                          AllocateSymbol = "HeapAlloc"
                          FreeSymbol = "HeapFree" }
                      Types = layouts }
                  Abi =
                    { Symbol = "mainCRTStartup"
                      ReturnType = "i32"
                      CallingConvention = "win64"
                      PanicExitCode = 101
                      FunctionExits =
                        (body.Functions
                         |> List.map (fun function' ->
                             let mayPanic = panicFunctions.Contains function'.FunctionId

                             { FunctionId = function'.FunctionId
                               SuccessType = function'.ResultType
                               FailureType = function'.FailureType
                               MayPanic = mayPanic
                               TagBits = if mayPanic then 8 else 1
                               SuccessTag = if mayPanic then 0uy else 1uy
                               FailureTag =
                                 function'.FailureType |> Option.map (fun _ -> if mayPanic then 1uy else 0uy)
                               PanicTag = if mayPanic then Some 2uy else None }))
                        @ (body.ImportedFunctions
                           |> List.map (fun function' ->
                               { FunctionId = function'.FunctionId
                                 SuccessType = function'.ResultType
                                 FailureType = function'.FailureType
                                 MayPanic = function'.MayPanic
                                 TagBits = if function'.MayPanic then 8 else 1
                                 SuccessTag = if function'.MayPanic then 0uy else 1uy
                                 FailureTag =
                                   function'.FailureType
                                   |> Option.map (fun _ -> if function'.MayPanic then 1uy else 0uy)
                                 PanicTag = if function'.MayPanic then Some 2uy else None }))
                      Target = target } })

    let verify unit = plan unit.Abi.Target unit.Mir = Ok unit

[<RequireQualifiedAccess>]
module LinkPlan =
    let systemLibraryPath () =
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
            |> Seq.map (fun version -> Path.Combine(version, "um", "x64", "kernel32.lib"))
            |> Seq.tryFind File.Exists
            |> Option.defaultValue (Path.Combine(root, "kernel32.lib"))
        else
            Path.Combine(root, "kernel32.lib")

    let createMany target linkerPath objectPaths outputPath usesSystemAllocator =
        let systemLibrary =
            if usesSystemAllocator then
                let path = systemLibraryPath ()
                Some(path, File.ReadAllBytes path |> ContentHash.ofBytes)
            else
                None

        let arguments =
            [ "/nologo"
              "/nodefaultlib"
              "/machine:x64"
              "/subsystem:console"
              "/entry:mainCRTStartup"
              $"/out:{Path.GetFullPath outputPath}"
              yield! objectPaths |> List.map Path.GetFullPath ]
            @ (systemLibrary |> Option.map (fst >> List.singleton) |> Option.defaultValue [])

        { Target = target
          LinkerPath = Path.GetFullPath linkerPath
          ObjectPaths = objectPaths |> List.map Path.GetFullPath
          OutputPath = Path.GetFullPath outputPath
          EntrySymbol = "mainCRTStartup"
          SystemLibraryPath = systemLibrary |> Option.map fst
          SystemLibraryHash = systemLibrary |> Option.map snd
          Arguments = arguments }

    let create target linkerPath objectPath outputPath usesSystemAllocator =
        createMany target linkerPath [ objectPath ] outputPath usesSystemAllocator

    let verify plan =
        let linkerName = Path.GetFileName plan.LinkerPath

        let expectedArguments =
            [ "/nologo"
              "/nodefaultlib"
              "/machine:x64"
              "/subsystem:console"
              "/entry:mainCRTStartup"
              $"/out:{Path.GetFullPath plan.OutputPath}"
              yield! plan.ObjectPaths |> List.map Path.GetFullPath ]
            @ (plan.SystemLibraryPath |> Option.map List.singleton |> Option.defaultValue [])

        if not (Target.isAdmitted plan.Target) then
            Error "LNK001 unsupported target"
        elif plan.EntrySymbol <> "mainCRTStartup" then
            Error "LNK002 invalid entry symbol"
        elif
            not (
                linkerName.Equals("lld-link", StringComparison.OrdinalIgnoreCase)
                || linkerName.Equals("lld-link.exe", StringComparison.OrdinalIgnoreCase)
            )
        then
            Error "LNK003 target requires lld-link"
        elif not (File.Exists plan.LinkerPath) then
            Error "LNK004 linker does not exist"
        elif plan.ObjectPaths.IsEmpty || plan.ObjectPaths |> List.exists (File.Exists >> not) then
            Error "LNK005 object file does not exist"
        elif plan.Arguments <> expectedArguments then
            Error "LNK006 link plan differs from the canonical plan"
        elif plan.SystemLibraryPath.IsSome <> plan.SystemLibraryHash.IsSome then
            Error "LNK007 incomplete System import plan"
        elif
            plan.SystemLibraryPath
            |> Option.exists (fun path -> path <> systemLibraryPath ())
        then
            Error "LNK007 non-canonical System import library"
        elif plan.SystemLibraryPath |> Option.exists (File.Exists >> not) then
            Error "LNK007 kernel32 import library does not exist"
        elif
            match plan.SystemLibraryPath, plan.SystemLibraryHash with
            | Some path, Some expected -> File.ReadAllBytes path |> ContentHash.ofBytes <> expected
            | _ -> false
        then
            Error "LNK008 kernel32 import library identity changed"
        else
            Ok(VerifiedLinkPlan plan)

    let value (VerifiedLinkPlan plan) = plan
