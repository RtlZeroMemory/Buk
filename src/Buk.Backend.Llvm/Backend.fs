namespace Buk.Backend.Llvm

open System
open System.Collections.Generic
open System.IO
open Buk.Base
open Buk.Codegen
open Buk.Mir
open LLVMSharp.Interop

type BackendArtifact =
    { LlvmText: string
      ObjectBytes: byte array }

[<RequireQualifiedAccess>]
module Backend =
    let private initialize () =
        LLVM.InitializeX86TargetInfo()
        LLVM.InitializeX86Target()
        LLVM.InitializeX86TargetMC()
        LLVM.InitializeX86AsmPrinter()

    let private withModule unit action =
        if not (Abi.verify unit) then
            Error $"LLVM001 unsupported target '{unit.Abi.Target.Triple}'"
        else
            try
                initialize ()
                use context = LLVMContextRef.Create()
                let mutable llvmModule = context.CreateModuleWithName unit.ModuleName

                try
                    use builder = context.CreateBuilder()
                    llvmModule.Target <- unit.Abi.Target.Triple
                    llvmModule.DataLayout <- unit.Abi.Target.DataLayout
                    let mir = Pipeline.value unit.Mir
                    let userTypes = Dictionary<TypeId, LLVMTypeRef>()

                    for definition in unit.Layout.Types do
                        userTypes.Add(
                            definition.TypeId,
                            context.CreateNamedStruct($"buk_type_{TypeId.value definition.TypeId}")
                        )

                    let llvmType type' =
                        if type' = unit.Builtins.I32 then
                            context.Int32Type
                        elif type' = unit.Builtins.Bool then
                            context.Int1Type
                        elif userTypes.ContainsKey type' then
                            userTypes[type']
                        else
                            invalidOp "verified CodegenReady MIR contains an unsupported type"

                    let fieldIndexes = Dictionary<FieldId, uint32>()
                    let cases = Dictionary<CaseId, PlannedCase>()
                    let caseTags = Dictionary<CaseId, int32>()
                    let tagIndexes = Dictionary<TypeId, uint32>()

                    for definition in unit.Layout.Types do
                        match definition.TagElementIndex with
                        | Some index -> tagIndexes.Add(definition.TypeId, index)
                        | None -> ()

                        for field in definition.Fields do
                            fieldIndexes.Add(field.FieldId, field.ElementIndex)

                        for case in definition.Cases do
                            cases.Add(case.CaseId, case)
                            caseTags.Add(case.CaseId, case.Tag)

                            for field in case.Fields do
                                fieldIndexes.Add(field.FieldId, field.ElementIndex)

                        userTypes[definition.TypeId]
                            .StructSetBody(definition.Elements |> List.map llvmType |> List.toArray, false)

                    let targetData =
                        LLVMTargetDataRef.FromStringRepresentation(unit.Layout.Target.DataLayout)

                    try
                        for definition in unit.Layout.Types do
                            let llvmDefinition = userTypes[definition.TypeId]

                            if
                                targetData.ABISizeOfType llvmDefinition <> uint64 definition.Size
                                || targetData.ABIAlignmentOfType llvmDefinition <> uint32 definition.Alignment
                            then
                                invalidOp "LLVM physical type layout differs from the verified LayoutPlan"

                            let verifyField field =
                                if
                                    targetData.OffsetOfElement(llvmDefinition, field.ElementIndex)
                                    <> uint64 field.Offset
                                then
                                    invalidOp "LLVM field offset differs from the verified LayoutPlan"

                            definition.Fields |> List.iter verifyField
                            definition.Cases |> List.collect _.Fields |> List.iter verifyField

                            match definition.TagElementIndex, definition.TagOffset with
                            | Some index, Some offset when
                                targetData.OffsetOfElement(llvmDefinition, index) = uint64 offset
                                ->
                                ()
                            | None, None -> ()
                            | _ -> invalidOp "LLVM tag offset differs from the verified LayoutPlan"
                    finally
                        LLVM.DisposeTargetData targetData

                    let functions = Dictionary<FunctionId, LLVMValueRef * LLVMTypeRef>()

                    for function' in mir.Functions do
                        let functionType =
                            LLVMTypeRef.CreateFunction(
                                llvmType function'.ResultType,
                                function'.Parameters
                                |> List.map (fun parameter ->
                                    let type' = llvmType parameter.Type

                                    if parameter.Mode = Change then
                                        LLVMTypeRef.CreatePointer(type', 0u)
                                    else
                                        type')
                                |> List.toArray,
                                false
                            )

                        let symbol = $"buk_fn_{FunctionId.value function'.FunctionId}"

                        functions.Add(
                            function'.FunctionId,
                            (llvmModule.AddFunction(symbol, functionType), functionType)
                        )

                    let rec emitValue (locals: Dictionary<LocalId, LLVMValueRef>) (value: MirValue) =
                        match value.Kind with
                        | MirInt32Constant number ->
                            LLVMValueRef.CreateConstInt(context.Int32Type, uint64 (uint32 number), true)
                        | MirBooleanConstant boolean ->
                            LLVMValueRef.CreateConstInt(context.Int1Type, (if boolean then 1UL else 0UL), false)
                        | MirLoadLocal local ->
                            builder.BuildLoad2(llvmType value.Type, locals[local], $"load_{LocalId.value local}")
                        | MirPass(_, _, passed) -> emitValue locals passed
                        | MirCall(target, arguments) ->
                            let functionValue, functionType = functions[target]

                            let argument (value: MirValue) =
                                match value.Kind with
                                | MirPass(Change, _, { Kind = MirLoadLocal local }) -> locals[local]
                                | MirPass(_, _, passed) -> emitValue locals passed
                                | _ -> invalidOp "verified call argument has no passing mode"

                            builder.BuildCall2(
                                functionType,
                                functionValue,
                                arguments |> List.map argument |> List.toArray,
                                "call"
                            )
                        | MirInterfaceCall _ -> invalidOp "interface call reached LLVM emission"
                        | MirUnary(MirNegate, operand) ->
                            builder.BuildSub(
                                LLVMValueRef.CreateConstInt(context.Int32Type, 0UL, false),
                                emitValue locals operand,
                                "neg"
                            )
                        | MirBinary(left, operation, right) ->
                            let left, right = emitValue locals left, emitValue locals right

                            match operation with
                            | MirAdd -> builder.BuildAdd(left, right, "add")
                            | MirSubtract -> builder.BuildSub(left, right, "sub")
                            | MirMultiply -> builder.BuildMul(left, right, "mul")
                            | MirDivide -> builder.BuildSDiv(left, right, "div")
                            | MirRemainder -> builder.BuildSRem(left, right, "rem")
                            | MirEqual -> builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, left, right, "eq")
                            | MirNotEqual -> builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, left, right, "ne")
                            | MirLess -> builder.BuildICmp(LLVMIntPredicate.LLVMIntSLT, left, right, "lt")
                            | MirLessEqual -> builder.BuildICmp(LLVMIntPredicate.LLVMIntSLE, left, right, "le")
                            | MirGreater -> builder.BuildICmp(LLVMIntPredicate.LLVMIntSGT, left, right, "gt")
                            | MirGreaterEqual -> builder.BuildICmp(LLVMIntPredicate.LLVMIntSGE, left, right, "ge")
                            | MirAnd -> builder.BuildAnd(left, right, "and")
                        | MirProduct(typeId, fields) ->
                            fields
                            |> List.fold
                                (fun product (field, fieldValue) ->
                                    builder.BuildInsertValue(
                                        product,
                                        emitValue locals fieldValue,
                                        fieldIndexes[field],
                                        "field"
                                    ))
                                (llvmType typeId).Undef
                        | MirField(receiver, field) ->
                            builder.BuildExtractValue(emitValue locals receiver, fieldIndexes[field], "field")
                        | MirSumCase(typeId, caseId, payload) ->
                            let tagged =
                                builder.BuildInsertValue(
                                    (llvmType typeId).Undef,
                                    LLVMValueRef.CreateConstInt(
                                        context.Int32Type,
                                        uint64 (uint32 caseTags[caseId]),
                                        false
                                    ),
                                    tagIndexes[typeId],
                                    "tag"
                                )

                            List.zip cases[caseId].Fields payload
                            |> List.fold
                                (fun value (field, payloadValue) ->
                                    builder.BuildInsertValue(
                                        value,
                                        emitValue locals payloadValue,
                                        field.ElementIndex,
                                        "payload"
                                    ))
                                tagged
                        | MirCaseTest(receiver, caseId) ->
                            builder.BuildICmp(
                                LLVMIntPredicate.LLVMIntEQ,
                                builder.BuildExtractValue(emitValue locals receiver, tagIndexes[receiver.Type], "tag"),
                                LLVMValueRef.CreateConstInt(context.Int32Type, uint64 (uint32 caseTags[caseId]), false),
                                "case"
                            )
                        | MirCasePayload(receiver, _, field) ->
                            builder.BuildExtractValue(emitValue locals receiver, fieldIndexes[field], "payload")

                    for function' in mir.Functions do
                        let functionValue, _ = functions[function'.FunctionId]
                        let blocks = Dictionary<BlockId, LLVMBasicBlockRef>()

                        for block in function'.Blocks do
                            blocks.Add(block.Id, context.AppendBasicBlock(functionValue, $"bb{BlockId.value block.Id}"))

                        let locals = Dictionary<LocalId, LLVMValueRef>()
                        builder.PositionAtEnd blocks[function'.Blocks.Head.Id]

                        function'.Parameters
                        |> List.iteri (fun index parameter ->
                            if parameter.Mode = Change then
                                locals.Add(parameter.LocalId, functionValue.GetParam(uint32 index))
                            else
                                locals.Add(
                                    parameter.LocalId,
                                    builder.BuildAlloca(
                                        llvmType parameter.Type,
                                        $"local_{LocalId.value parameter.LocalId}"
                                    )
                                )

                                builder.BuildStore(functionValue.GetParam(uint32 index), locals[parameter.LocalId])
                                |> ignore)

                        for block in function'.Blocks do
                            for instruction in block.Instructions do
                                match instruction with
                                | MirDeclareLocal(local, _, type') when not (locals.ContainsKey local) ->
                                    locals.Add(
                                        local,
                                        builder.BuildAlloca(llvmType type', $"local_{LocalId.value local}")
                                    )
                                | _ -> ()

                        for block in function'.Blocks do
                            builder.PositionAtEnd blocks[block.Id]

                            for instruction in block.Instructions do
                                match instruction with
                                | MirDeclareLocal _ -> ()
                                | MirStoreLocal(local, value) ->
                                    builder.BuildStore(emitValue locals value, locals[local]) |> ignore
                                | MirEvaluate value -> emitValue locals value |> ignore

                            match block.Terminator with
                            | Some(MirReturn value) -> builder.BuildRet(emitValue locals value) |> ignore
                            | Some(MirGoto target) -> builder.BuildBr(blocks[target]) |> ignore
                            | Some(MirBranch(condition, whenTrue, whenFalse)) ->
                                builder.BuildCondBr(emitValue locals condition, blocks[whenTrue], blocks[whenFalse])
                                |> ignore
                            | Some MirUnreachable -> builder.BuildUnreachable() |> ignore
                            | None -> invalidOp "verified CodegenReady MIR block has no terminator"

                    let startupType = LLVMTypeRef.CreateFunction(context.Int32Type, Array.empty, false)
                    let startup = llvmModule.AddFunction(unit.Abi.Symbol, startupType)
                    let startupEntry = context.AppendBasicBlock(startup, "entry")
                    builder.PositionAtEnd startupEntry
                    let mainFunction, mainType = functions[mir.MainFunctionId]
                    let result = builder.BuildCall2(mainType, mainFunction, Array.empty, "main")
                    builder.BuildRet result |> ignore

                    llvmModule.Verify LLVMVerifierFailureAction.LLVMReturnStatusAction
                    action llvmModule
                finally
                    llvmModule.Dispose()
            with problem ->
                Error $"LLVM002 {problem.Message}"

    let render unit =
        withModule unit (fun llvmModule -> Ok(llvmModule.PrintToString()))

    let emitObject unit =
        withModule unit (fun llvmModule ->
            let root =
                Path.Combine(Path.GetTempPath(), "buk-object-" + Guid.NewGuid().ToString("N"))

            let path = Path.Combine(root, "module.obj")
            Directory.CreateDirectory root |> ignore
            let target = LLVMTargetRef.GetTargetFromTriple unit.Abi.Target.Triple

            let machine =
                target.CreateTargetMachine(
                    unit.Abi.Target.Triple,
                    "generic",
                    "",
                    LLVMCodeGenOptLevel.LLVMCodeGenLevelDefault,
                    LLVMRelocMode.LLVMRelocDefault,
                    LLVMCodeModel.LLVMCodeModelDefault
                )

            try
                machine.EmitToFile(llvmModule, path, LLVMCodeGenFileType.LLVMObjectFile)

                Ok
                    { LlvmText = llvmModule.PrintToString()
                      ObjectBytes = File.ReadAllBytes path }
            finally
                LLVM.DisposeTargetMachine machine

                let tempPrefix =
                    Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)
                    + string Path.DirectorySeparatorChar

                let resolved = Path.GetFullPath root

                if
                    resolved.StartsWith(tempPrefix, StringComparison.OrdinalIgnoreCase)
                    && Path.GetFileName(resolved).StartsWith("buk-object-", StringComparison.Ordinal)
                then
                    Directory.Delete(resolved, true))
