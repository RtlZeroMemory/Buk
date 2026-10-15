// What this file is:
// AbiPlanning owns raw target ABI and storage plan construction from admitted MIR.
// What it does:
// Computes Panic exits, foreign classifications, parameter and callable passing plans,
// storage paths and shared control layouts; rejects a C export that would lend a Look
// parameter (ABI017).
// Why and how:
// LayoutPlanning and NativeThreadPlan supply earlier concrete facts. Ordered result
// selection preserves existing diagnostics; runtime construction and admission stay outside.
namespace Buk.Codegen

open System
open System.Collections.Generic
open System.IO
open Buk.Base
open Buk.Project
open Buk.Mir
open Buk.Semantics

[<RequireQualifiedAccess>]
module internal AbiPlanning =
    // Preserve the existing integer-only aggregate coercion rule, including the
    // final partial eight-byte lane. Noninteger classes retain their logical type.
    let private foreignType (layouts: Map<TypeId, PlannedTypeLayout>) typeId (classification: CAbiClassification) =
        let aggregate =
            match Map.tryFind typeId layouts with
            | Some layout ->
                match layout.Representation with
                | PlannedAggregate
                | PlannedByteAggregate
                | PlannedPackedAggregate
                | PlannedCUnion _
                | PlannedFixedArray _ -> true
                | _ -> false
            | None -> false

        let representation =
            match classification.Passing with
            | CAbiIgnore -> ForeignIgnored
            | CAbiIndirect _ -> ForeignIndirect
            | CAbiDirect classes when aggregate && classes |> List.forall ((=) "integer") ->
                classes
                |> List.mapi (fun index _ -> uint32 (min 8 (classification.Layout.CSize - index * 8) * 8))
                |> ForeignIntegerLanes
            | CAbiDirect _ -> ForeignLogical

        { TypeId = typeId
          Classification = classification
          Representation = representation }

    let plan target mir =
        match Target.classifyCodegen target with
        | None -> Error $"ABI001 unsupported target '{target.Triple}'"
        | Some targetKind ->
            let body = Pipeline.value mir
            let builtins = Pipeline.builtins mir
            let threadTemplates = Pipeline.nativeThreadTemplates mir

            let nativeArgumentElement =
                if targetKind = WindowsX64 then
                    builtins.U16
                else
                    builtins.U8

            let invalidArgumentElement =
                body.Functions
                |> List.exists (fun function' ->
                    function'.CompilerPrimitive = Some ProcessArgument
                    && not (
                        body.Types
                        |> List.exists (fun definition ->
                            definition.TypeId = function'.ResultType
                            && definition.Kind = MirSpan nativeArgumentElement)
                    ))

            // A published Panic exit is the function's ABI (A27), whatever its body proves.
            let panicFunctions =
                body.Functions
                |> List.choose (fun function' ->
                    if
                        function'.PublishedPanic
                        || function'.Blocks
                           |> List.exists (fun block ->
                               (block.Instructions
                                |> List.exists (function
                                    | (MirInitializeLocal(_, { Kind = MirScratchAllocator _ }) | MirStoreLocal(_,
                                                                                                               { Kind = MirScratchAllocator _ })) ->
                                        true
                                    | _ -> false))
                               || (match block.Terminator with
                                   | Some MirPanic
                                   | Some(MirCheckedBinary _) -> true
                                   | Some(MirCheckedRefCount _) -> true
                                   | _ ->
                                       Pipeline.blockHasCheckedIndex
                                           (fun typeId ->
                                               body.FixedArrays
                                               |> List.tryFind (fun array -> array.TypeId = typeId)
                                               |> Option.bind (fun array -> ConstantExtent.tryValue array.Length))
                                           block))
                    then
                        Some function'.FunctionId
                    else
                        None)
                |> HashSet

            let panicDependents = Dictionary<FunctionId, ResizeArray<FunctionId>>()
            let mutable panicEdges = 0

            let addPanicDependent target caller =
                panicEdges <- panicEdges + 1

                match panicDependents.TryGetValue target with
                | true, values -> values.Add caller
                | false, _ -> panicDependents[target] <- ResizeArray([ caller ])

            for function' in body.Functions do
                for block in function'.Blocks do
                    match block.Terminator with
                    | Some(MirInvokePanic(target, _, _, _))
                    | Some(MirInvokeFailurePanic(target, _, _, _, _)) -> addPanicDependent target function'.FunctionId
                    | Some(MirSystemBoxAllocate(_, _, arguments, _, _, _)) ->
                        arguments
                        |> List.iter (fun argument ->
                            match argument.Kind with
                            | MirCall(target, _) -> addPanicDependent target function'.FunctionId
                            | _ -> ())
                    | _ -> ()

            // Preserve eager edge collection and the original inclusive dequeue guard.
            // Exceeding either budget wins over the startup-element diagnostic below.
            let panicWork = Queue<FunctionId>(panicFunctions)
            let mutable panicDequeues = 0

            while panicWork.Count > 0 && panicDequeues <= 1048576 do
                panicDequeues <- panicDequeues + 1

                match panicDependents.TryGetValue(panicWork.Dequeue()) with
                | true, callers ->
                    for caller in callers do
                        if panicFunctions.Add caller then
                            panicWork.Enqueue caller
                | false, _ -> ()

            (if panicEdges > 65536 || panicDequeues > 1048576 then
                 Error "ABI011 panic ABI inference exceeded the bounded graph budget"
             elif invalidArgumentElement then
                 Error "ABI013 startup argument span element does not match the selected native target"
             else
                 LayoutPlanning.layoutTypes target builtins body)
            |> Result.bind (fun layouts ->
                let definitions =
                    body.Types |> List.map (fun value -> value.TypeId, value) |> Map.ofList

                let fixedArrays =
                    body.FixedArrays |> List.map (fun value -> value.TypeId, value) |> Map.ofList

                let nativeThreadPlan =
                    NativeThreadPlan.plan targetKind target builtins threadTemplates definitions body

                let rec ffiValue visiting typeId =
                    match FfiBinding.tryScalar builtins typeId with
                    | Some scalar -> Ok(CScalarValue scalar)
                    | None when Set.contains typeId visiting -> Error "ABI012 recursive C ABI value"
                    | None ->
                        match Map.tryFind typeId fixedArrays, Map.tryFind typeId definitions with
                        | Some array, _ ->
                            match array.Length with
                            | DependentExtent _ -> Error "ABI012 concrete C ABI array has a dependent extent"
                            | KnownExtent length ->
                                ffiValue (Set.add typeId visiting) array.ElementTypeId
                                |> Result.map (fun element -> CFixedArrayValue(element, length))
                        | None, Some definition ->
                            match definition.Kind with
                            | MirRawPointer(kind, _) -> Ok(CPointerValue(kind, CUnsafeValue("pointee", [])))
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

                let borrowCapable =
                    MirParameterPassing.borrowCapable
                        (body.Types |> List.map (fun value -> value.TypeId, value) |> Map.ofList)
                        (body.FixedArrays |> List.map (fun value -> value.TypeId, value) |> Map.ofList)

                let closureCaptures = Pipeline.closureCaptureParameters body

                let indirectByValueParameters modes parameters =
                    List.zip modes parameters
                    |> List.indexed
                    |> List.choose (fun (index, (mode, classification)) ->
                        match targetKind, mode, classification.Passing with
                        | LinuxX64Llvm, mode, CAbiIndirect _ when mode <> Change -> Some index
                        | _ -> None)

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
                                          IndirectByValueParameters =
                                            indirectByValueParameters imported.ParameterModes (List.rev parameters)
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
                                    | Some function' when
                                        MirParameterPassing.ofFunction borrowCapable function'
                                        |> List.exists2
                                            (fun (parameter: MirParameter) passing ->
                                                parameter.Mode = Look && passing = PassByAddress)
                                            function'.Parameters
                                        ->
                                        // The C convention copies by-value arguments, so it cannot
                                        // carry a borrow of a Look parameter's place to the result.
                                        Error
                                            $"ABI017 C export '{symbol}' must not lend a by-value parameter to its result"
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
                                                  IndirectByValueParameters =
                                                    indirectByValueParameters
                                                        (function'.Parameters |> List.map _.Mode)
                                                        (List.rev parameters)
                                                  Return = result }
                                                :: values))))
                            (Ok [])
                        |> Result.map (fun exports -> imports @ List.rev exports))

                let layoutsByType =
                    layouts |> List.map (fun value -> value.TypeId, value) |> Map.ofList

                let builtinSizeAndAlignment typeId =
                    ValueLayout.tryBuiltin target builtins typeId
                    |> Result.defaultWith invalidOp
                    |> Option.defaultWith (fun () ->
                        let layout = Map.find typeId layoutsByType
                        layout.Size, layout.Alignment)

                // This cache lives for one plan. A failed chain publishes nothing; successful
                // unwind stores inner-to-outer paths, including negative lookup results.
                let storageOwnerCache = Dictionary<TypeId, (uint32 list * bool) option>()

                let storageOwner typeId =
                    match storageOwnerCache.TryGetValue typeId with
                    | true, cached -> Ok cached
                    | false, _ ->
                        let chain = ResizeArray<TypeId * uint32>()
                        let visiting = HashSet<TypeId>()
                        let mutable current = typeId
                        let mutable result = None
                        let mutable problem = None
                        let mutable complete = false

                        while not complete do
                            if chain.Count >= 256 then
                                problem <- Some "ABI024 storage-owner nesting exceeds the admitted depth"
                                complete <- true
                            elif not (visiting.Add current) then
                                problem <- Some "ABI003 recursive value layout"
                                complete <- true
                            else
                                match storageOwnerCache.TryGetValue current with
                                | true, Some(path, _) when chain.Count + path.Length > 256 ->
                                    problem <- Some "ABI024 storage-owner nesting exceeds the admitted depth"
                                    complete <- true
                                | true, cached ->
                                    result <- cached
                                    complete <- true
                                | false, _ ->
                                    match Map.tryFind current definitions with
                                    | Some { Kind = MirBox _ } ->
                                        result <- Some([], false)
                                        complete <- true
                                    | Some { Kind = MirList _ }
                                    | Some { Kind = MirOwnedArray _ } ->
                                        result <- Some([], true)
                                        complete <- true
                                    | Some { Kind = MirStruct; Fields = [ field ] } ->
                                        match Map.tryFind current layoutsByType with
                                        | Some layout ->
                                            match
                                                layout.Fields
                                                |> List.tryFind (fun candidate -> candidate.FieldId = field.FieldId)
                                            with
                                            | Some planned ->
                                                chain.Add(current, planned.ElementIndex)
                                                current <- field.Type
                                            | None -> complete <- true
                                        | None -> complete <- true
                                    | _ -> complete <- true

                        match problem with
                        | Some error -> Error error
                        | None ->
                            for owner, elementIndex in chain |> Seq.rev do
                                result <- result |> Option.map (fun (path, isList) -> elementIndex :: path, isList)
                                storageOwnerCache[owner] <- result

                            storageOwnerCache[typeId] <- result
                            Ok result

                let storageOwnersResult =
                    layouts
                    |> List.fold
                        (fun state layout ->
                            state
                            |> Result.bind (fun owners ->
                                storageOwner layout.TypeId
                                |> Result.map (function
                                    | Some(path, isList) ->
                                        { TypeId = layout.TypeId
                                          FieldPath = path
                                          BackingPointerIndex = 0u
                                          CountIndex = if isList then Some 1u else None
                                          CapacityIndex = if isList then Some 2u else None
                                          ProviderWordIndex = if isList then 3u else 1u
                                          ContextWordIndex = if isList then 4u else 2u
                                          DischargeWordIndex = if isList then Some 5u else None
                                          CursorIndex = if isList then Some 6u else None }
                                        :: owners
                                    | None -> owners)))
                        (Ok [])
                    |> Result.map List.rev

                let sharedControlBlocksResult =
                    body.Types
                    |> List.choose (fun definition ->
                        match definition.Kind with
                        | MirShared payload
                        | MirWeak payload -> Some payload
                        | _ -> None)
                    |> List.distinct
                    |> List.fold
                        (fun state payload ->
                            state
                            |> Result.bind (fun values ->
                                let payloadSize, payloadAlignment = builtinSizeAndAlignment payload
                                let alignment = max 8 payloadAlignment

                                LayoutPlanning.alignUp 32 alignment
                                |> Result.bind (fun offset -> LayoutPlanning.addSize offset payloadSize)
                                |> Result.bind (fun size -> LayoutPlanning.alignUp size alignment)
                                |> Result.map (fun size ->
                                    { PayloadType = payload
                                      Size = size
                                      Alignment = alignment
                                      StrongCountIndex = 0u
                                      WeakCountIndex = 1u
                                      ProviderWordIndex = 2u
                                      ContextWordIndex = 3u
                                      PayloadIndex = 4u }
                                    :: values)))
                        (Ok [])
                    |> Result.map List.rev

                let finishPlan cleanup cScalarLayouts nativeThread foreignFunctions storageOwners sharedControlBlocks =
                    let layoutsByType =
                        layouts |> List.map (fun layout -> layout.TypeId, layout) |> Map.ofList

                    let signatures =
                        [ yield!
                              body.ImportedFunctions
                              |> List.map (fun function' ->
                                  function'.FunctionId, (function'.ParameterTypes, function'.ResultType))
                          yield!
                              body.Functions
                              |> List.map (fun function' ->
                                  function'.FunctionId,
                                  (function'.Parameters |> List.map _.Type, function'.ResultType)) ]
                        |> Map.ofList

                    let foreignTypes =
                        foreignFunctions
                        |> List.collect (fun (function': PlannedForeignFunction) ->
                            let parameters, result = signatures[function'.FunctionId]
                            (List.zip parameters function'.Parameters) @ [ result, function'.Return ])
                        |> List.distinct
                        |> List.map (fun (typeId, classification) -> foreignType layoutsByType typeId classification)

                    let layoutPlan =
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
                          StorageOwners = storageOwners
                          SharedControlBlocks = sharedControlBlocks
                          SystemAllocator =
                            match targetKind with
                            | WindowsX64 ->
                                { CallShape = ProcessHeapCalls
                                  ProviderWord = 1UL
                                  Library = "kernel32.lib"
                                  GetProcessHeapSymbol = "GetProcessHeap"
                                  AllocateSymbol = "HeapAlloc"
                                  ResizeSymbol = "HeapReAlloc"
                                  FreeSymbol = "HeapFree" }
                            | LinuxX64Llvm ->
                                { CallShape = CAllocatorCalls
                                  ProviderWord = 1UL
                                  Library = "libc"
                                  GetProcessHeapSymbol = ""
                                  AllocateSymbol = "malloc"
                                  ResizeSymbol = "realloc"
                                  FreeSymbol = "free" }
                          Types = layouts
                          CScalarLayouts = cScalarLayouts
                          Cleanup = cleanup }

                    let abiPlan =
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
                          ProcessExitSymbol = if targetKind = WindowsX64 then Some "ExitProcess" else None
                          StartupFailure =
                            body.MainFunctionId
                            |> Option.bind (fun main ->
                                body.Functions |> List.tryFind (fun function' -> function'.FunctionId = main))
                            |> Option.bind _.FailureType
                            |> Option.map (fun failure ->
                                { FailureType = failure
                                  TypeName =
                                    body.MainFunctionId
                                    |> Option.bind (fun main -> Map.tryFind main body.EntryFailureReports)
                                    |> Option.map _.TypeName
                                    |> Option.orElseWith (fun () ->
                                        BuiltinTypeIdentity.all
                                        |> List.tryPick (fun (identity, name) ->
                                            if BuiltinTypes.id builtins identity = failure then
                                                Some name
                                            else
                                                None))
                                    |> Option.defaultValue "<unnamed type>"
                                  Formatted =
                                    body.MainFunctionId
                                    |> Option.bind (fun main -> Map.tryFind main body.EntryFailureReports)
                                    |> Option.exists _.Formatted
                                  Reporter =
                                    body.MainFunctionId
                                    |> Option.bind (fun main -> Map.tryFind main body.EntryFailureReports)
                                    |> Option.bind _.Reporter
                                  Cleanup = Map.tryFind failure cleanup.Targets
                                  Sink =
                                    match targetKind with
                                    | WindowsX64 -> WindowsErrorSink("GetStdHandle", "WriteFile")
                                    | LinuxX64Llvm -> PosixErrorSink "write" })
                          ProcessArguments =
                            { CountSymbol = "__buk_process_argument_count"
                              ValuesSymbol = "__buk_process_argument_values"
                              LengthSymbol = if targetKind = WindowsX64 then "lstrlenW" else "strlen"
                              LengthBits = if targetKind = WindowsX64 then 32 else 64
                              FailureExitCode = 102
                              Acquisition =
                                match targetKind with
                                | WindowsX64 ->
                                    WindowsCommandLine("GetCommandLineW", "CommandLineToArgvW", "LocalFree")
                                | LinuxX64Llvm -> NativeEntryArguments }
                          NativeThread = nativeThread
                          CallablePassing =
                            body.Types
                            |> List.choose (fun definition ->
                                match definition.Kind with
                                | MirCallable contract ->
                                    Some(definition.TypeId, MirParameterPassing.ofCallable borrowCapable contract)
                                | _ -> None)
                            |> Map.ofList
                          // A C export needing a by-address Look parameter was rejected (ABI017),
                          // so its relation-driven passing is the C convention.
                          ParameterPassing =
                            (body.Functions
                             |> List.map (fun function' ->
                                 function'.FunctionId,
                                 match Map.tryFind function'.FunctionId closureCaptures with
                                 | Some captures -> MirParameterPassing.ofClosureBody borrowCapable captures function'
                                 | None -> MirParameterPassing.ofFunction borrowCapable function'))
                            @ (body.ImportedFunctions
                               |> List.map (fun function' ->
                                   function'.FunctionId, MirParameterPassing.ofImported borrowCapable function'))
                            @ (body.Interfaces
                               |> List.collect _.Methods
                               |> List.map (fun method' ->
                                   method'.FunctionId, MirParameterPassing.ofErasedSlot borrowCapable method'))
                            |> Map.ofList
                          ForeignFunctions = foreignFunctions
                          ForeignTypes = foreignTypes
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

                    Ok(layoutPlan, abiPlan)

                // All four results above are computed eagerly in source order. Select their
                // errors here in native/foreign/storage/shared order before constructing plans.
                nativeThreadPlan
                |> Result.bind (fun nativeThread ->
                    foreignFunctionsResult
                    |> Result.bind (fun foreignFunctions ->
                        storageOwnersResult
                        |> Result.bind (fun storageOwners ->
                            sharedControlBlocksResult
                            |> Result.bind (fun sharedControlBlocks ->
                                LayoutPlanning.cScalarLayouts target builtins
                                |> Result.bind (fun cScalarLayouts ->
                                    (LayoutPlanning.cleanupPlan body
                                     |> Result.bind (fun cleanup ->
                                         finishPlan
                                             cleanup
                                             cScalarLayouts
                                             nativeThread
                                             foreignFunctions
                                             storageOwners
                                             sharedControlBlocks))))))))
