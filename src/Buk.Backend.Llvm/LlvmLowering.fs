// What this file is:
// The composition root for native declarations and body emission.
// What it does:
// Unwraps admitted Codegen input, prepares native tables and connects type, runtime, value, function and startup owners.
// Why and how:
// Declarations establish shared handles before dependent bodies are emitted. Native context/module lifetime and final verification remain with LlvmModule.
namespace Buk.Backend.Llvm

open System
open System.Collections.Generic
open Buk.Base
open Buk.Codegen
open Buk.Mir
open LLVMSharp.Interop

open LlvmState

module internal LlvmLowering =
    let emit
        (plan: EmissionPlan)
        (partition: NativePartition)
        (cleanupState: CleanupState)
        (context: LLVMContextRef)
        (llvmModule: LLVMModuleRef)
        =
        let verified = EmissionPlan.unit plan
        let unit = Abi.value verified
        let functionSymbols = EmissionPlan.functionSymbols plan
        let symbols = EmissionPlan.symbols plan
        let ownsSupport = EmissionPlan.isSupport partition
        let emitStartup = ownsSupport && EmissionPlan.emitStartup plan
        let mutable llvmModule = llvmModule
        llvmModule.Target <- unit.Abi.Target.Triple
        llvmModule.DataLayout <- unit.Abi.Target.DataLayout

        if ownsSupport then
            LlvmDeclarations.declareAbiAnchors
                context
                llvmModule
                unit
                (EmissionPlan.providedAnchor plan)
                (EmissionPlan.requiredAnchors plan)

        let moduleState: ModuleState =
            { Context = context
              Module = llvmModule
              Unit = unit }

        // LLVM emits definitions in declaration order. The plan fixes that order as well
        // as body order, so source declaration permutations cannot reorder object code.
        let mir =
            { Pipeline.value unit.Mir with
                Functions = EmissionPlan.orderedFunctions plan }

        let bodyMir =
            { mir with
                Functions = EmissionPlan.functions partition }

        // Helper and literal names (NativeSymbols): functions by stable key (an import by its
        // link name), types by the program's type keys, literals by content and policy.
        let naming: HelperNaming =
            let localKeys =
                mir.Functions
                |> List.map (fun function' -> function'.FunctionId, Buk.Semantics.FunctionKeys.text function'.StableKey)
                |> Map.ofList

            let importedKeys =
                mir.ImportedFunctions
                |> List.map (fun function' -> function'.FunctionId, "import:" + function'.LinkName)
                |> Map.ofList

            let typeKeys = lazy (MirTypeKeys.ofProgram unit.Builtins mir)

            { Package = mir.IdentityPackage
              PolicyIdentity = CodegenPolicy.identity unit.Policy
              LiteralComdat = NativeSymbols.literalComdatSelection unit.Abi.Target
              FunctionIdentity =
                fun functionId ->
                    match Map.tryFind functionId localKeys with
                    | Some key -> key
                    | None ->
                        match Map.tryFind functionId importedKeys with
                        | Some key -> key
                        | None -> invalidOp $"function {FunctionId.value functionId} has no stable identity"
              TypeKey = fun typeId -> typeKeys.Value typeId
              Ordinals = Dictionary<string * string, int>() }

        let foreignAbi =
            unit.Abi.ForeignFunctions
            |> List.map (fun function' -> function'.FunctionId, function')
            |> Map.ofList

        let usesSystemAllocator =
            mir.Functions
            |> List.exists (fun function' ->
                (function'.Parameters
                 |> List.exists (fun parameter -> parameter.Type = unit.Builtins.Allocator))
                || (function'.Blocks
                    |> List.exists (fun block ->
                        match block.Terminator with
                        | Some(MirSystemBoxAllocate _)
                        | Some(MirSystemListReserve _) -> true
                        | _ -> false)))

        let mirTypes =
            mir.Types |> List.map (fun value -> value.TypeId, value) |> Map.ofList

        let fixedArrays =
            mir.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let cleanupTargets = unit.Layout.Cleanup.Targets
        let storageTypes = unit.Layout.Cleanup.StorageTypes
        let dischargeTypes = unit.Layout.Cleanup.DischargeTypes

        let typeState = LlvmTypes.create moduleState mirTypes
        let allocatorType = typeState.AllocatorType
        let systemContextType = typeState.SystemContextType
        let unitType = typeState.UnitType
        let stringViewType = typeState.StringViewType
        let layoutsByType = typeState.LayoutsByType
        let fieldIndexes = typeState.FieldIndexes
        let cases = typeState.Cases
        let caseTags = typeState.CaseTags
        let tagIndexes = typeState.TagIndexes
        let llvmType = LlvmTypes.llvmType moduleState typeState
        let sharedControlPlan = LlvmTypes.sharedControlPlan moduleState
        let sharedControlType = LlvmTypes.sharedControlType moduleState typeState

        let functions = Dictionary<FunctionId, LLVMValueRef * LLVMTypeRef>()
        let exitTypes = Dictionary<FunctionId, LLVMTypeRef>()

        let overflowIntrinsics =
            Dictionary<string, LLVMValueRef * LLVMTypeRef>(StringComparer.Ordinal)

        let exits =
            unit.Abi.FunctionExits
            |> List.map (fun exit -> exit.FunctionId, exit)
            |> Map.ofList

        let tagType = LlvmTypes.tagType context

        let tagValue = LlvmTypes.tagValue tagType

        let (trapType,
             trapFunction,
             pointerType,
             systemContextPointerType,
             processArguments,
             processArgumentCount,
             processArgumentValues,
             nativeLengthType,
             nativeLength,
             acquireArguments,
             usesProcessHeap,
             getProcessHeapType,
             getProcessHeap,
             allocateHeap,
             resizeHeap,
             freeHeap,
             zero32,
             zero64,
             systemAllocate,
             systemResize,
             systemReclaim,
             systemProvider,
             scratchContextType,
             scratchAllocate,
             scratchResize,
             scratchReclaim,
             scratchProvider,
             allocatorAllocate,
             allocatorResize,
             allocatorReclaim) =
            LlvmStorage.declareStorage context llvmModule unit emitStartup ownsSupport naming systemContextType

        let ownsStorage = LlvmCleanup.ownsStorage storageTypes

        let cleanupTarget = LlvmCleanup.cleanupTarget cleanupTargets

        let needsDischarge = LlvmCleanup.needsDischarge dischargeTypes



        let reclaimValueWith =
            LlvmCleanup.reclaimValueWith
                context
                unit
                mirTypes
                fixedArrays
                fieldIndexes
                caseTags
                tagIndexes
                llvmType
                unitType
                pointerType
                trapType
                trapFunction
                allocatorReclaim
                cleanupState

        let recursiveReclaimRoutines = Dictionary<int, LLVMValueRef * LLVMTypeRef>()

        let recursiveCut =
            LlvmCleanup.recursiveCut
                context
                llvmModule
                unit
                mirTypes
                llvmType
                (LlvmTypes.sizeOf moduleState typeState)
                pointerType
                allocatorReclaim
                reclaimValueWith
                naming
                recursiveReclaimRoutines

        let reclaimValue =
            LlvmCleanup.reclaimValue recursiveCut ownsStorage reclaimValueWith

        let dischargeOwnedValue =
            LlvmCleanup.dischargeOwnedValue functions recursiveCut cleanupTarget needsDischarge reclaimValueWith

        let reclaimOwnedValue =
            LlvmCleanup.reclaimOwnedValue
                functions
                recursiveCut
                cleanupTarget
                ownsStorage
                needsDischarge
                reclaimValueWith

        let reclaimStorageBacking =
            LlvmCleanup.reclaimStorageBacking context unit allocatorReclaim pointerType

        let unsignedChecked =
            LlvmStorage.unsignedChecked context llvmModule overflowIntrinsics

        let incrementSystemOutstanding =
            LlvmStorage.incrementSystemOutstanding context trapType trapFunction unsignedChecked

        let freeSystemBacking =
            LlvmStorage.freeSystemBacking context trapType trapFunction freeHeap zero64

        let systemAllocatorContext =
            LlvmStorage.systemAllocatorContext systemContextType pointerType systemContextPointerType

        // System is one provider implementation of the generic operation-table ABI. Its
        // accounting remains private to its context; callers preserve provider/context words.
        if ownsSupport then
            LlvmStorage.emitSystemAllocator
                context
                usesSystemAllocator
                pointerType
                allocateHeap
                resizeHeap
                systemAllocate
                systemResize
                systemReclaim
                incrementSystemOutstanding
                freeSystemBacking
                systemAllocatorContext

            LlvmStorage.emitScratchAllocator
                context
                pointerType
                scratchContextType
                scratchAllocate
                scratchResize
                scratchReclaim

        let sizeOf = LlvmTypes.sizeOf moduleState typeState

        let callableExitTypes =
            LlvmTypes.declareExitTypes context unit mir llvmType exitTypes tagType

        let interfaces =
            mir.Interfaces
            |> List.map (fun interface' -> interface'.InterfaceId, interface')
            |> Map.ofList

        let erasedInterfaces =
            mir.ErasedInterfaces
            |> List.map (fun erased -> erased.TypeId, erased)
            |> Map.ofList

        let localFunctions =
            mir.Functions
            |> List.map (fun function' -> function'.FunctionId, function')
            |> Map.ofList

        let importedFunctions =
            mir.ImportedFunctions
            |> List.map (fun function' -> function'.FunctionId, function')
            |> Map.ofList

        let execution = LlvmAsyncTypes.execution localFunctions importedFunctions

        let runtimePhysicalType =
            LlvmTypes.runtimePhysicalType moduleState typeState exitTypes

        let (asyncHeaderType,
             asyncSchedulerType,
             runtimeHeaderIndex,
             runtimeSchedulerIndex,
             runtimePolicy,
             asyncSchedulerPointerType,
             asyncFrameTypes,
             asyncLocalIndexes,
             asyncRetainedLocals,
             asyncClosureIndexes,
             asyncInvokeIndexes,
             asyncAwaitPoints,
             asyncInitializerTypes,
             asyncInitializers,
             asyncCancelFunctions,
             asyncFrameSizes,
             asyncState,
             asyncInitialState) =
            LlvmAsyncTypes.declareFrames context unit mir runtimePhysicalType

        let (plannedHosts,
             asyncEnqueueType,
             asyncEnqueue,
             asyncAllocateType,
             asyncAllocate,
             asyncReleaseType,
             asyncRelease,
             asyncRequestCancelType,
             asyncRequestCancel) =
            LlvmRuntimePrograms.emitPrograms
                ownsSupport
                context
                llvmModule
                unit
                mirTypes
                fieldIndexes
                cases
                caseTags
                tagIndexes
                llvmType
                exitTypes
                exits
                tagValue
                trapType
                trapFunction
                pointerType
                allocatorAllocate
                allocatorReclaim
                unsignedChecked
                runtimePhysicalType
                asyncHeaderType
                asyncSchedulerType
                runtimeHeaderIndex
                runtimeSchedulerIndex
                asyncSchedulerPointerType
                naming

        let importedByFunction, foreignType =
            LlvmDeclarations.declareFunctions
                context
                llvmModule
                unit
                functionSymbols
                symbols
                mir
                foreignAbi
                llvmType
                functions
                exitTypes
                pointerType
                runtimePhysicalType

        let asyncInitializerType =
            LlvmDeclarations.declareInitializers
                llvmModule
                unit
                functionSymbols
                symbols
                mir
                runtimePhysicalType
                asyncInitializerTypes
                asyncInitializers
                asyncCancelFunctions

        LlvmAsyncTypes.verifyFrames unit mir asyncFrameTypes asyncFrameSizes

        LlvmAsyncFunctions.emitInitializers
            context
            bodyMir
            functions
            pointerType
            asyncHeaderType
            runtimeHeaderIndex
            asyncFrameTypes
            asyncLocalIndexes
            asyncInitializers
            asyncCancelFunctions
            asyncFrameSizes
            asyncState
            asyncInitialState

        let erasedThunks =
            LlvmCallables.emitErasedThunks
                context
                llvmModule
                unit
                mir
                llvmType
                functions
                exitTypes
                pointerType
                interfaces
                execution
                asyncInitializerTypes
                asyncInitializers
                asyncInitializerType
                naming

        let mirFunctions =
            mir.Functions |> List.map (fun value -> value.FunctionId, value) |> Map.ofList

        let structuredScopePlan = LlvmConcurrency.structuredScopePlan unit

        let structuredChildPlan = LlvmConcurrency.structuredChildPlan unit

        let structuredScopePlanFor = LlvmConcurrency.structuredScopePlanFor unit

        let nativeThreadPlan = LlvmConcurrency.nativeThreadPlan unit

        let nativeThreadHandlePlan = LlvmConcurrency.nativeThreadHandlePlan nativeThreadPlan

        let nativeThreadSpawnPlan = LlvmConcurrency.nativeThreadSpawnPlan nativeThreadPlan

        let nativeThreadSumCase =
            LlvmConcurrency.nativeThreadSumCase context fieldIndexes caseTags tagIndexes llvmType

        let startNativeThread =
            LlvmConcurrency.startNativeThread context fieldIndexes caseTags tagIndexes functions nativeThreadPlan

        let joinNativeThread =
            LlvmConcurrency.joinNativeThread context functions trapType trapFunction nativeThreadPlan

        let structuredSlotTypes =
            LlvmConcurrency.structuredSlotTypes unit runtimePhysicalType

        let caches: HelperCaches =
            { Naming = naming
              CallableAdapters = Dictionary<FunctionId * TypeId, LLVMValueRef>()
              StructuredEventDischarges = Dictionary<TypeId, LLVMValueRef>()
              StringLiterals = Dictionary<string, LLVMValueRef>(StringComparer.Ordinal)
              RecursiveReclaimRoutines = recursiveReclaimRoutines }

        let callableAdapters = caches.CallableAdapters
        let structuredEventDischarges = caches.StructuredEventDischarges
        let stringLiterals = caches.StringLiterals

        let stringLiteral =
            LlvmValues.stringLiteral context llvmModule stringViewType caches.Naming stringLiterals

        let dischargeCallableEnvironment =
            LlvmCleanup.dischargeCallableEnvironment context pointerType

        let addressOf, emitValue, storeValue, passArgument, passChildArgument =
            LlvmValues.operations
                context
                llvmModule
                unit
                foreignAbi
                mirTypes
                dischargeTypes
                unitType
                stringViewType
                layoutsByType
                fieldIndexes
                cases
                caseTags
                tagIndexes
                llvmType
                sharedControlPlan
                sharedControlType
                functions
                exitTypes
                exits
                tagValue
                trapType
                trapFunction
                pointerType
                processArguments
                processArgumentCount
                processArgumentValues
                nativeLengthType
                nativeLength
                zero32
                zero64
                scratchContextType
                scratchProvider
                allocatorAllocate
                allocatorReclaim
                reclaimOwnedValue
                reclaimStorageBacking
                dischargeOwnedValue
                unsignedChecked
                callableExitTypes
                interfaces
                erasedInterfaces
                execution
                asyncInitializerTypes
                asyncInitializers
                importedByFunction
                foreignType
                asyncInitializerType
                erasedThunks
                structuredScopePlan
                structuredChildPlan
                structuredScopePlanFor
                nativeThreadPlan
                nativeThreadHandlePlan
                nativeThreadSpawnPlan
                nativeThreadSumCase
                startNativeThread
                joinNativeThread
                structuredSlotTypes
                caches
                callableAdapters
                structuredEventDischarges
                stringLiteral
                dischargeCallableEnvironment

        LlvmAsyncFunctions.emitCancellationFunctions
            context
            unit
            bodyMir
            llvmType
            functions
            trapType
            trapFunction
            pointerType
            reclaimOwnedValue
            asyncHeaderType
            asyncSchedulerType
            runtimeHeaderIndex
            runtimeSchedulerIndex
            asyncSchedulerPointerType
            asyncFrameTypes
            asyncLocalIndexes
            asyncRetainedLocals
            asyncCancelFunctions
            asyncEnqueueType
            asyncReleaseType
            dischargeCallableEnvironment
            asyncEnqueue
            asyncRelease
            emitValue

        LlvmFunctions.emitFunctions
            context
            llvmModule
            unit
            bodyMir
            foreignAbi
            mirTypes
            unitType
            layoutsByType
            fieldIndexes
            llvmType
            sharedControlPlan
            sharedControlType
            functions
            exitTypes
            overflowIntrinsics
            exits
            tagValue
            trapType
            trapFunction
            pointerType
            zero64
            scratchContextType
            scratchProvider
            allocatorAllocate
            allocatorResize
            allocatorReclaim
            reclaimValue
            dischargeOwnedValue
            reclaimOwnedValue
            sizeOf
            callableExitTypes
            interfaces
            erasedInterfaces
            execution
            asyncHeaderType
            asyncSchedulerType
            runtimeHeaderIndex
            runtimeSchedulerIndex
            runtimePolicy
            asyncSchedulerPointerType
            asyncFrameTypes
            asyncLocalIndexes
            asyncRetainedLocals
            asyncClosureIndexes
            asyncInvokeIndexes
            asyncAwaitPoints
            asyncInitializerTypes
            asyncInitializers
            asyncState
            plannedHosts
            asyncEnqueueType
            asyncAllocateType
            asyncReleaseType
            asyncRequestCancelType
            asyncRequestCancel
            foreignType
            asyncInitializerType
            asyncEnqueue
            asyncAllocate
            asyncRelease
            addressOf
            emitValue
            storeValue
            passArgument
            passChildArgument

        let startup =
            LlvmStartup.emit
                context
                llvmModule
                unit
                emitStartup
                mir
                usesSystemAllocator
                allocatorType
                systemContextType
                functions
                exits
                tagValue
                trapType
                trapFunction
                pointerType
                processArguments
                processArgumentCount
                processArgumentValues
                acquireArguments
                usesProcessHeap
                getProcessHeapType
                getProcessHeap
                zero64
                systemProvider
                mirFunctions

        if not emitStartup then
            startup.DeleteFunction()

        ()
