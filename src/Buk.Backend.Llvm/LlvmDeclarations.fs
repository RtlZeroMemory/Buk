// What this file is:
// The module symbol and callable-signature declaration owner.
// What it does:
// Declares local/imported functions, async initializer companions and ABI anchor globals,
// including the runtime-instrumentation mode anchors every partition of a build requires or defines
// (requireAnchors, declarePartitionMode), so objects of mixed oracle modes fail to link.
// Why and how:
// Declarations precede bodies so calls share one symbol identity. Imported native symbols are reused only with the same LLVM signature.
namespace Buk.Backend.Llvm

open System
open System.Collections.Generic
open Buk.Base
open Buk.Codegen
open Buk.Mir
open LLVMSharp.Interop

open LlvmState

module internal LlvmDeclarations =
    // This table is part of the admitted ABI. Classification is only its exact key;
    // LLVM does not infer aggregate shape, passing classes or coercion widths here.
    let foreignType
        (context: LLVMContextRef)
        (plans: Map<TypeId * Buk.Semantics.CAbiClassification, PlannedForeignRepresentation>)
        (llvmType: TypeId -> LLVMTypeRef)
        (pointerType: LLVMTypeRef)
        typeId
        classification
        =
        match plans[(typeId, classification)] with
        | ForeignIgnored -> context.VoidType
        | ForeignIndirect -> pointerType
        | ForeignLogical -> llvmType typeId
        | ForeignIntegerLanes widths ->
            widths
            |> List.map context.GetIntType
            |> function
                | [ lane ] -> lane
                | lanes -> context.GetStructType(List.toArray lanes, false)

    // Apply the ABI owner's memory-copy parameters identically to declarations
    // and calls. Pointer-shaped LLVM types alone do not express SysV by-value passing.
    let foreignParameterAttributes
        (context: LLVMContextRef)
        (llvmType: TypeId -> LLVMTypeRef)
        types
        (plan: PlannedForeignFunction)
        =
        let offset =
            match plan.Return.Passing with
            | Buk.Semantics.CAbiIndirect _ -> 2
            | _ -> 1

        use byvalName = new MarshaledString("byval")
        use alignName = new MarshaledString("align")

        let byvalKind =
            LLVM.GetEnumAttributeKindForName(byvalName.Value, unativeint byvalName.Length)

        let alignKind =
            LLVM.GetEnumAttributeKindForName(alignName.Value, unativeint alignName.Length)

        plan.IndirectByValueParameters
        |> List.collect (fun index ->
            let position = enum<LLVMAttributeIndex> (index + offset)

            let typeId = List.item index types

            let attribute: LLVMAttributeRef =
                LLVMAttributeRef.op_Implicit (LLVM.CreateTypeAttribute(context, byvalKind, llvmType typeId))

            [ position, attribute
              position, context.CreateEnumAttribute(alignKind, uint64 plan.Parameters[index].Layout.CAlignment) ])

    let asyncCompanionSymbol (symbol: string) (asyncAbiDigest: string) =
        let bytes: byte array = System.Text.Encoding.UTF8.GetBytes symbol
        let digest: byte array = System.Security.Cryptography.SHA256.HashData bytes

        "__buk_async_init_"
        + Convert.ToHexString(digest).ToLowerInvariant()
        + "_"
        + asyncAbiDigest

    let asyncEntryAbi passing types =
        List.zip passing types
        |> List.map (fun (passing, typeId) ->
            match passing with
            | PassByAddress -> RuntimePointer
            | PassByValue -> RuntimeValue typeId)
        |> RuntimePlan.entryAbi

    let asyncInitializerTypeFromPlan (runtimePhysicalType: RuntimePhysicalType -> LLVMTypeRef) entryAbi =
        LLVMTypeRef.CreateFunction(
            runtimePhysicalType entryAbi.InitializerResult,
            entryAbi.InitializerParameters |> List.map runtimePhysicalType |> List.toArray,
            false
        )

    let asyncInitializerType asyncEntryAbi asyncInitializerTypeFromPlan passing types =
        asyncEntryAbi passing types |> asyncInitializerTypeFromPlan

    let declareAsyncInitializer
        (llvmModule: LLVMModuleRef)
        (asyncInitializerTypes: Dictionary<FunctionId, LLVMTypeRef>)
        (asyncInitializers: Dictionary<FunctionId, LLVMValueRef>)
        (asyncCompanionSymbol: string -> string -> string)
        (asyncInitializerTypeFromPlan: AsyncEntryAbi -> LLVMTypeRef)
        functionId
        symbol
        asyncAbiDigest
        entryAbi
        privateLinkage
        =
        let type' = asyncInitializerTypeFromPlan entryAbi

        let mutable value =
            llvmModule.AddFunction(asyncCompanionSymbol symbol asyncAbiDigest, type')

        if privateLinkage then
            value.Linkage <- LLVMLinkage.LLVMExternalLinkage

        asyncInitializerTypes.Add(functionId, type')
        asyncInitializers.Add(functionId, value)


    /// Keeps required ABI symbols live through llvm.used so linking must resolve them.
    let private requireAnchors (context: LLVMContextRef) (llvmModule: LLVMModuleRef) (symbols: string list) =
        if not symbols.IsEmpty then
            let pointerType = LLVMTypeRef.CreatePointer(context.Int8Type, 0u)

            let required =
                symbols
                |> List.map (fun symbol -> llvmModule.AddGlobal(context.Int8Type, symbol))
                |> List.toArray

            let requirementType = LLVMTypeRef.CreateArray2(pointerType, uint64 required.Length)

            let mutable requirements =
                llvmModule.AddGlobal(requirementType, "__buk_abi_requirements")

            requirements.Linkage <- LLVMLinkage.LLVMPrivateLinkage
            requirements.IsGlobalConstant <- true
            requirements.Initializer <- LLVMValueRef.CreateConstArray(pointerType, required)

            let usedType = LLVMTypeRef.CreateArray2(pointerType, 1UL)
            let mutable used = llvmModule.AddGlobal(usedType, "llvm.used")
            used.Linkage <- LLVMLinkage.LLVMAppendingLinkage
            used.Section <- "llvm.metadata"
            used.Initializer <- LLVMValueRef.CreateConstArray(pointerType, [| requirements |])

    /// A bucket partition of an instrumented build proves its own mode: it requires the mode's
    /// anchor exactly as the support partition does, so a mixed partition set fails to link and
    /// every non-empty partition of a poisoned set carries the anchor (BP-R18 M1). Ordinary
    /// buckets require nothing, so ordinary object bytes are unchanged.
    let declarePartitionMode (context: LLVMContextRef) (llvmModule: LLVMModuleRef) (unit: CodegenUnit) =
        if unit.Policy.Instrumentation = RuntimeInstrumentation.poisonQuarantine then
            requireAnchors context llvmModule [ RuntimeInstrumentation.anchor unit.Policy.Instrumentation ]

    /// Declares and requires the ABI anchors of a support partition.
    let declareAbiAnchors
        (context: LLVMContextRef)
        (llvmModule: LLVMModuleRef)
        (unit: CodegenUnit)
        emitStartup
        (providedAsyncAbiAnchor: string option)
        (requiredAsyncAbiAnchors: string list)
        =
        let providedNativeThreadAbiAnchor =
            unit.Abi.NativeThread
            |> Option.map (fun plan -> "__buk_native_thread_abi_" + plan.AbiDigest)

        unit.Abi.NativeThread
        |> Option.iter (fun plan ->
            let mutable identity =
                llvmModule.AddGlobal(context.Int8Type, "__buk_native_thread_abi_" + plan.AbiDigest)

            identity.IsGlobalConstant <- true
            identity.Initializer <- LLVMValueRef.CreateConstInt(context.Int8Type, 0UL, false))

        providedAsyncAbiAnchor
        |> Option.iter (fun symbol ->
            let mutable asyncAbiAnchor = llvmModule.AddGlobal(context.Int8Type, symbol)
            asyncAbiAnchor.IsGlobalConstant <- true
            asyncAbiAnchor.Initializer <- LLVMValueRef.CreateConstInt(context.Int8Type, 0UL, false))

        let instrumentationAnchor =
            RuntimeInstrumentation.anchor unit.Policy.Instrumentation

        if emitStartup then
            let mutable anchor = llvmModule.AddGlobal(context.Int8Type, instrumentationAnchor)
            anchor.IsGlobalConstant <- true
            anchor.Initializer <- LLVMValueRef.CreateConstInt(context.Int8Type, 1UL, false)

        let requiredAsyncAbiAnchors =
            (if emitStartup then
                 requiredAsyncAbiAnchors
             else
                 instrumentationAnchor :: requiredAsyncAbiAnchors)
            |> List.filter (fun required ->
                providedAsyncAbiAnchor <> Some required
                && providedNativeThreadAbiAnchor <> Some required)
            |> List.distinct

        requireAnchors context llvmModule requiredAsyncAbiAnchors

    /// Declares callable signatures before bodies and checks reused native-symbol types.
    let declareFunctions
        (context: LLVMContextRef)
        (llvmModule: LLVMModuleRef)
        (unit: CodegenUnit)
        (functionSymbols: Map<FunctionId, string>)
        (symbols: Map<FunctionId, string>)
        (mir: UncheckedMir)
        (foreignAbi: Map<FunctionId, PlannedForeignFunction>)
        (llvmType: TypeId -> LLVMTypeRef)
        (functions: Dictionary<FunctionId, LLVMValueRef * LLVMTypeRef>)
        (exitTypes: Dictionary<FunctionId, LLVMTypeRef>)
        (pointerType: LLVMTypeRef)
        (runtimePhysicalType: RuntimePhysicalType -> LLVMTypeRef)
        =
        let nativeSymbols =
            Dictionary<string, LLVMValueRef * LLVMTypeRef * (LLVMAttributeIndex * LLVMAttributeRef) list>(
                StringComparer.Ordinal
            )

        let importedByFunction =
            mir.ImportedFunctions
            |> List.map (fun value -> value.FunctionId, value)
            |> Map.ofList

        let foreignTypes =
            unit.Abi.ForeignTypes
            |> List.map (fun plan -> (plan.TypeId, plan.Classification), plan.Representation)
            |> Map.ofList

        let foreignType = foreignType context foreignTypes llvmType pointerType

        for function' in mir.Functions do
            let exportedPlan =
                Map.tryFind function'.FunctionId foreignAbi
                |> Option.filter (fun value -> value.NativeDependency.IsNone)

            let passing = unit.Abi.ParameterPassing[function'.FunctionId]

            let functionType =
                if function'.Execution = Buk.Semantics.Suspending then
                    let entryAbi = unit.Runtime.AsyncFunctions[function'.FunctionId].EntryAbi

                    LLVMTypeRef.CreateFunction(
                        runtimePhysicalType entryAbi.ResumeResult,
                        entryAbi.ResumeParameters |> List.map runtimePhysicalType |> List.toArray,
                        false
                    )
                else
                    LLVMTypeRef.CreateFunction(
                        (if
                             exportedPlan
                             |> Option.exists (fun value ->
                                 match value.Return.Passing with
                                 | Buk.Semantics.CAbiIndirect _
                                 | Buk.Semantics.CAbiIgnore -> true
                                 | _ -> false)
                         then
                             context.VoidType
                         elif exitTypes.ContainsKey function'.FunctionId then
                             exitTypes[function'.FunctionId]
                         else
                             exportedPlan
                             |> Option.map (fun value -> foreignType function'.ResultType value.Return)
                             |> Option.defaultWith (fun () -> llvmType function'.ResultType)),
                        [ if
                              exportedPlan
                              |> Option.exists (fun value ->
                                  match value.Return.Passing with
                                  | Buk.Semantics.CAbiIndirect _ -> true
                                  | _ -> false)
                          then
                              pointerType
                          yield!
                              match exportedPlan with
                              | Some plan ->
                                  List.zip3 function'.Parameters passing plan.Parameters
                                  |> List.map (fun (parameter, passing, classification) ->
                                      match passing with
                                      | PassByAddress -> pointerType
                                      | PassByValue -> foreignType parameter.Type classification)
                              | None ->
                                  List.zip function'.Parameters passing
                                  |> List.map (fun (parameter, passing) ->
                                      match passing with
                                      | PassByAddress -> pointerType
                                      | PassByValue -> llvmType parameter.Type) ]
                        |> List.toArray,
                        false
                    )

            let exportedSymbol = Map.tryFind function'.FunctionId functionSymbols
            let symbol = symbols[function'.FunctionId]

            let mutable functionValue = llvmModule.AddFunction(symbol, functionType)

            if exportedSymbol.IsNone then
                functionValue.Linkage <- LLVMLinkage.LLVMExternalLinkage

            let attributes =
                exportedPlan
                |> Option.map (foreignParameterAttributes context llvmType (function'.Parameters |> List.map _.Type))
                |> Option.defaultValue []

            for index, attribute in attributes do
                functionValue.AddAttributeAtIndex(index, attribute)

            nativeSymbols.Add(symbol, (functionValue, functionType, attributes))
            functions.Add(function'.FunctionId, (functionValue, functionType))

        for imported in mir.ImportedFunctions do
            match imported.Ffi, Map.tryFind imported.FunctionId foreignAbi with
            | Some ffi, Some planned when
                ffi.Convention = planned.Convention
                && Some ffi.NativeDependency = planned.NativeDependency
                && imported.LinkName = planned.Symbol
                && imported.ParameterTypes.Length = planned.Parameters.Length
                ->
                ()
            | None, None -> ()
            | _ -> invalidOp $"ABI012 foreign ABI plan mismatch for '{imported.LinkName}'"

            let planned = Map.tryFind imported.FunctionId foreignAbi
            let passing = unit.Abi.ParameterPassing[imported.FunctionId]

            let functionType =
                if imported.Execution = Buk.Semantics.Suspending then
                    let entryAbi = asyncEntryAbi passing imported.ParameterTypes

                    LLVMTypeRef.CreateFunction(
                        runtimePhysicalType entryAbi.ResumeResult,
                        entryAbi.ResumeParameters |> List.map runtimePhysicalType |> List.toArray,
                        false
                    )
                else
                    LLVMTypeRef.CreateFunction(
                        (if
                             planned
                             |> Option.exists (fun value ->
                                 value.Return.Passing
                                 |> function
                                     | Buk.Semantics.CAbiIndirect _ -> true
                                     | _ -> false)
                         then
                             context.VoidType
                         elif exitTypes.ContainsKey imported.FunctionId then
                             exitTypes[imported.FunctionId]
                         else
                             planned
                             |> Option.map (fun value -> foreignType imported.ResultType value.Return)
                             |> Option.defaultWith (fun () -> llvmType imported.ResultType)),
                        [ if
                              planned
                              |> Option.exists (fun value ->
                                  value.Return.Passing
                                  |> function
                                      | Buk.Semantics.CAbiIndirect _ -> true
                                      | _ -> false)
                          then
                              pointerType
                          yield!
                              match planned with
                              | Some plan ->
                                  List.zip3 passing imported.ParameterTypes plan.Parameters
                                  |> List.map (fun (passing, typeId, classification) ->
                                      match passing with
                                      | PassByAddress -> pointerType
                                      | PassByValue -> foreignType typeId classification)
                              | None ->
                                  List.zip passing imported.ParameterTypes
                                  |> List.map (fun (passing, typeId) ->
                                      match passing with
                                      | PassByAddress -> pointerType
                                      | PassByValue -> llvmType typeId) ]
                        |> List.toArray,
                        false
                    )

            let attributes =
                planned
                |> Option.map (foreignParameterAttributes context llvmType imported.ParameterTypes)
                |> Option.defaultValue []

            match nativeSymbols.TryGetValue imported.LinkName with
            | true, (functionValue, existingType, existingAttributes) ->
                if existingType <> functionType || existingAttributes <> attributes then
                    invalidOp $"ABI011 conflicting declarations for foreign symbol '{imported.LinkName}'"

                functions.Add(imported.FunctionId, (functionValue, existingType))
            | _ ->
                let existing = llvmModule.GetNamedFunction imported.LinkName

                let functionValue =
                    if existing.Handle = IntPtr.Zero then
                        llvmModule.AddFunction(imported.LinkName, functionType)
                    else
                        existing

                for index, attribute in attributes do
                    functionValue.AddAttributeAtIndex(index, attribute)

                nativeSymbols.Add(imported.LinkName, (functionValue, functionType, attributes))
                functions.Add(imported.FunctionId, (functionValue, functionType))

        importedByFunction, foreignType

    /// Declares local and imported async initializer companions from their entry ABI.
    let declareInitializers
        (llvmModule: LLVMModuleRef)
        (unit: CodegenUnit)
        (functionSymbols: Map<FunctionId, string>)
        (symbols: Map<FunctionId, string>)
        (mir: UncheckedMir)
        (runtimePhysicalType: RuntimePhysicalType -> LLVMTypeRef)
        (asyncInitializerTypes: Dictionary<FunctionId, LLVMTypeRef>)
        (asyncInitializers: Dictionary<FunctionId, LLVMValueRef>)
        (asyncCancelFunctions: Dictionary<FunctionId, LLVMValueRef>)
        =
        let asyncCompanionSymbol = asyncCompanionSymbol

        let asyncEntryAbi = asyncEntryAbi

        let asyncInitializerTypeFromPlan = asyncInitializerTypeFromPlan runtimePhysicalType

        let asyncInitializerType =
            asyncInitializerType asyncEntryAbi asyncInitializerTypeFromPlan

        let declareAsyncInitializer =
            declareAsyncInitializer
                llvmModule
                asyncInitializerTypes
                asyncInitializers
                asyncCompanionSymbol
                asyncInitializerTypeFromPlan

        for function' in mir.Functions do
            if function'.Execution = Buk.Semantics.Suspending then
                let exportedSymbol = Map.tryFind function'.FunctionId functionSymbols
                let symbol = symbols[function'.FunctionId]

                declareAsyncInitializer
                    function'.FunctionId
                    symbol
                    unit.Runtime.AsyncFunctions[function'.FunctionId].AsyncAbiDigest
                    unit.Runtime.AsyncFunctions[function'.FunctionId].EntryAbi
                    exportedSymbol.IsNone

                let cancelType =
                    let entryAbi = unit.Runtime.AsyncFunctions[function'.FunctionId].EntryAbi

                    LLVMTypeRef.CreateFunction(
                        runtimePhysicalType entryAbi.CancelResult,
                        entryAbi.CancelParameters |> List.map runtimePhysicalType |> List.toArray,
                        false
                    )

                let mutable cancel =
                    llvmModule.AddFunction(
                        asyncCompanionSymbol symbol unit.Runtime.AsyncFunctions[function'.FunctionId].AsyncAbiDigest
                        + "_cancel",
                        cancelType
                    )

                if exportedSymbol.IsNone then
                    cancel.Linkage <- LLVMLinkage.LLVMExternalLinkage

                asyncCancelFunctions.Add(function'.FunctionId, cancel)

        for imported in mir.ImportedFunctions do
            if imported.Execution = Buk.Semantics.Suspending then
                declareAsyncInitializer
                    imported.FunctionId
                    imported.LinkName
                    (imported.AsyncAbiDigest
                     |> Option.defaultWith (fun () ->
                         invalidOp $"missing projected async ABI digest for '{imported.LinkName}'"))
                    (asyncEntryAbi unit.Abi.ParameterPassing[imported.FunctionId] imported.ParameterTypes)
                    false

        asyncInitializerType
