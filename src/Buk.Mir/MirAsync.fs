namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

[<RequireQualifiedAccess>]
module internal MirAsync =
    let rec private mapValue transform (value: MirValue) =
        let map = mapValue transform
        let many values = values |> List.map map

        let kind =
            match value.Kind with
            | MirTransfer(retires, cleanup, nested) -> MirTransfer(retires, cleanup, map nested)
            | MirPass(index, mode, retires, cleanup, nested) -> MirPass(index, mode, retires, cleanup, map nested)
            | MirCall(target, values) -> MirCall(target, many values)
            | MirClosedThunk(target, captures, resultType, failureType) ->
                MirClosedThunk(
                    target,
                    captures |> List.map (fun (field, capture) -> field, map capture),
                    resultType,
                    failureType
                )
            | MirInterfaceCall(subject, interfaceId, target, values) ->
                MirInterfaceCall(subject, interfaceId, target, many values)
            | MirOpaquePack(typeId, nested) -> MirOpaquePack(typeId, map nested)
            | MirErasedPack(typeId, interfaceId, nested) -> MirErasedPack(typeId, interfaceId, map nested)
            | MirUnary(operation, nested) -> MirUnary(operation, map nested)
            | MirBinary(left, operation, right) -> MirBinary(map left, operation, map right)
            | MirProduct(typeId, fields) ->
                MirProduct(typeId, fields |> List.map (fun (field, nested) -> field, map nested))
            | MirFixedArrayValue values -> MirFixedArrayValue(many values)
            | MirFixedArrayRepeat(nested, length) -> MirFixedArrayRepeat(map nested, length)
            | MirField(nested, field) -> MirField(map nested, field)
            | MirSumCase(typeId, caseId, values) -> MirSumCase(typeId, caseId, many values)
            | MirCaseTest(nested, caseId) -> MirCaseTest(map nested, caseId)
            | MirCasePayload(nested, caseId, fieldId) -> MirCasePayload(map nested, caseId, fieldId)
            | MirAwait nested -> MirAwait(map nested)
            | other -> other

        transform { value with Kind = kind }

    let rec private uses (value: MirValue) =
        let many values =
            values |> List.fold (fun state value -> Set.union state (uses value)) Set.empty

        match value.Kind with
        | MirLoadLocal local -> Set.singleton local
        | MirTransfer(_, _, nested)
        | MirPass(_, _, _, _, nested)
        | MirOpaquePack(_, nested)
        | MirErasedPack(_, _, nested)
        | MirUnary(_, nested)
        | MirField(nested, _)
        | MirCaseTest(nested, _)
        | MirCasePayload(nested, _, _)
        | MirAwait nested -> uses nested
        | MirCall(_, values)
        | MirInterfaceCall(_, _, _, values)
        | MirFixedArrayValue values
        | MirSumCase(_, _, values) -> many values
        | MirClosedThunk(_, captures, _, _) -> captures |> List.map snd |> many
        | MirBinary(left, _, right) -> Set.union (uses left) (uses right)
        | MirProduct(_, fields) -> fields |> List.map snd |> many
        | MirFixedArrayRepeat(nested, _) -> uses nested
        | _ -> Set.empty

    let rec private containsAwait (value: MirValue) =
        let nested = mapValue id value

        match nested.Kind with
        | MirAwait _ -> true
        | _ ->
            let mutable found = false

            mapValue
                (fun child ->
                    if child.Kind <> nested.Kind then
                        match child.Kind with
                        | MirAwait _ -> found <- true
                        | _ -> ()

                    child)
                nested
            |> ignore

            found

    let private stripAwait value =
        mapValue
            (fun nested ->
                match nested.Kind with
                | MirAwait awaited -> awaited
                | _ -> nested)
            value

    let private callTargets (value: MirValue) =
        let targets = ResizeArray<FunctionId>()

        mapValue
            (fun nested ->
                match nested.Kind with
                | MirCall(target, _)
                | MirInterfaceCall(_, _, target, _)
                | MirClosedThunk(target, _, _, _) -> targets.Add target
                | _ -> ()

                nested)
            value
        |> ignore

        targets |> Seq.toList

    let private instructionValues =
        function
        | MirStoreLocal(_, value)
        | MirStoreField(_, _, value)
        | MirEvaluate value -> [ value ]
        | _ -> []

    let private terminatorValues =
        function
        | MirReturn value
        | MirFail value
        | MirBranch(value, _, _) -> [ value ]
        | MirInvoke(_, values, _, _)
        | MirInvokeNoPanic(_, values, _)
        | MirInvokePanic(_, values, _, _)
        | MirInvokeFailurePanic(_, values, _, _, _)
        | MirInterfaceInvoke(_, _, _, values, _, _)
        | MirInterfaceInvokePanic(_, _, _, values, _, _)
        | MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _)
        | MirBoxCreate(_, _, values, _, _)
        | MirSystemBoxAllocate(_, _, values, _, _) -> values
        | MirListReserve(left, right, _, _)
        | MirSystemListReserve(left, right, _, _)
        | MirSmallListAdd(left, right, _, _)
        | MirCheckedBinary(left, _, right, _, _) -> [ left; right ]
        | MirCheckedRefCount(_, operand, _, _, _) -> [ operand ]
        | MirSmallListSet(first, second, third, _, _) -> [ first; second; third ]
        | MirTryResult(value, _, _, _, _) -> [ value ]
        | _ -> []

    let private successors =
        function
        | MirInvoke(_, _, first, second)
        | MirInterfaceInvoke(_, _, _, _, first, second)
        | MirBoxCreate(_, _, _, first, second)
        | MirSystemBoxAllocate(_, _, _, first, second)
        | MirListReserve(_, _, first, second)
        | MirSystemListReserve(_, _, first, second)
        | MirSmallListAdd(_, _, first, second)
        | MirSmallListSet(_, _, _, first, second)
        | MirCheckedBinary(_, _, _, first, second)
        | MirCheckedRefCount(_, _, _, first, second)
        | MirTryResult(_, _, first, _, second)
        | MirBranch(_, first, second) -> [ first; second ]
        | MirInvokeNoPanic(_, _, target)
        | MirGoto target -> [ target ]
        | MirInvokePanic(_, _, first, second)
        | MirInterfaceInvokePanic(_, _, _, _, first, second) -> [ first; second ]
        | MirInvokeFailurePanic(_, _, first, second, third)
        | MirInterfaceInvokeFailurePanic(_, _, _, _, first, second, third) -> [ first; second; third ]
        | _ -> []

    let private instructionUses instruction =
        instructionValues instruction
        |> List.fold (fun state value -> Set.union state (uses value)) Set.empty

    let private instructionDefs =
        function
        | MirDeclareLocal(local, _, _)
        | MirStoreLocal(local, _) -> Set.singleton local
        | _ -> Set.empty

    let private plan (function': MirFunction) =
        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let liveIn = Dictionary<BlockId, Set<LocalId>>()
        let liveOut = Dictionary<BlockId, Set<LocalId>>()

        for block in function'.Blocks do
            liveIn[block.Id] <- Set.empty
            liveOut[block.Id] <- Set.empty

        let mutable changed = true

        while changed do
            changed <- false

            for block in function'.Blocks |> List.sortByDescending (fun block -> BlockId.value block.Id) do
                let output =
                    block.Terminator
                    |> Option.map successors
                    |> Option.defaultValue []
                    |> List.fold (fun state target -> Set.union state liveIn[target]) Set.empty

                let terminalUses =
                    block.Terminator
                    |> Option.map terminatorValues
                    |> Option.defaultValue []
                    |> List.fold (fun state value -> Set.union state (uses value)) Set.empty

                let input =
                    block.Instructions
                    |> List.rev
                    |> List.fold
                        (fun live instruction ->
                            Set.union (instructionUses instruction) (Set.difference live (instructionDefs instruction)))
                        (Set.union terminalUses output)

                if output <> liveOut[block.Id] || input <> liveIn[block.Id] then
                    liveOut[block.Id] <- output
                    liveIn[block.Id] <- input
                    changed <- true

        let points = ResizeArray<MirAwaitPoint>()
        let mutable point = 0

        for block in function'.Blocks |> List.sortBy (fun block -> BlockId.value block.Id) do
            let terminalUses =
                block.Terminator
                |> Option.map terminatorValues
                |> Option.defaultValue []
                |> List.fold (fun state value -> Set.union state (uses value)) Set.empty

            let mutable live = Set.union terminalUses liveOut[block.Id]

            if
                block.Terminator
                |> Option.exists (terminatorValues >> List.exists containsAwait)
            then
                points.Add
                    { Point = point
                      BlockId = block.Id
                      InstructionIndex = block.Instructions.Length
                      LiveLocals = live |> Set.toList }

                point <- point + 1

            for index in [ block.Instructions.Length - 1 .. -1 .. 0 ] do
                let instruction = block.Instructions[index]

                if instructionValues instruction |> List.exists containsAwait then
                    points.Add
                        { Point = point
                          BlockId = block.Id
                          InstructionIndex = index
                          LiveLocals =
                            Set.union (instructionUses instruction) (Set.difference live (instructionDefs instruction))
                            |> Set.toList }

                    point <- point + 1

                live <- Set.union (instructionUses instruction) (Set.difference live (instructionDefs instruction))

        { AwaitPoints =
            points
            |> Seq.sortBy (fun point -> BlockId.value point.BlockId, point.InstructionIndex)
            |> Seq.toList }

    let frameValid phase (function': MirFunction) =
        match phase, function'.Execution, function'.Frame with
        | (SemanticGeneric | Instantiated), _, None -> true
        | (SemanticGeneric | Instantiated), _, Some _ -> false
        | (Specialized | Primitive | CodegenReady), Direct, None -> true
        | Specialized, Suspending, Some frame -> frame = plan function'
        | (Primitive | CodegenReady), Suspending, Some frame ->
            let planned =
                frame.AwaitPoints
                |> List.map (fun point -> point.Point, point.BlockId, point.LiveLocals)
                |> List.sortBy (fun (point, _, _) -> point)

            let emitted =
                function'.Blocks
                |> List.collect (fun block ->
                    block.Instructions
                    |> List.choose (function
                        | MirSuspendPoint(point, locals) -> Some(point, block.Id, locals)
                        | _ -> None))
                |> List.sortBy (fun (point, _, _) -> point)

            planned = emitted
            && (planned
                |> List.mapi (fun expected (point, _, _) -> expected = point)
                |> List.forall id)
        | _ -> false

    let private rewriteInstruction value =
        function
        | MirStoreLocal(local, stored) -> MirStoreLocal(local, value stored)
        | MirStoreField(local, path, stored) -> MirStoreField(local, path, value stored)
        | MirEvaluate evaluated -> MirEvaluate(value evaluated)
        | other -> other

    let private rewriteTerminator value =
        function
        | MirReturn returned -> MirReturn(value returned)
        | MirFail failed -> MirFail(value failed)
        | MirInvoke(target, values, first, second) -> MirInvoke(target, List.map value values, first, second)
        | MirInvokeNoPanic(target, values, next) -> MirInvokeNoPanic(target, List.map value values, next)
        | MirInvokePanic(target, values, first, second) -> MirInvokePanic(target, List.map value values, first, second)
        | MirInvokeFailurePanic(target, values, first, second, third) ->
            MirInvokeFailurePanic(target, List.map value values, first, second, third)
        | MirInterfaceInvoke(subject, interfaceId, target, values, first, second) ->
            MirInterfaceInvoke(subject, interfaceId, target, List.map value values, first, second)
        | MirInterfaceInvokePanic(subject, interfaceId, target, values, first, second) ->
            MirInterfaceInvokePanic(subject, interfaceId, target, List.map value values, first, second)
        | MirInterfaceInvokeFailurePanic(subject, interfaceId, target, values, first, second, third) ->
            MirInterfaceInvokeFailurePanic(subject, interfaceId, target, List.map value values, first, second, third)
        | MirBoxCreate(payload, box, values, first, second) ->
            MirBoxCreate(payload, box, List.map value values, first, second)
        | MirSystemBoxAllocate(payload, box, values, first, second) ->
            MirSystemBoxAllocate(payload, box, List.map value values, first, second)
        | MirListReserve(left, right, first, second) -> MirListReserve(value left, value right, first, second)
        | MirSystemListReserve(left, right, first, second) ->
            MirSystemListReserve(value left, value right, first, second)
        | MirSmallListAdd(left, right, first, second) -> MirSmallListAdd(value left, value right, first, second)
        | MirSmallListSet(first, second, third, yes, no) ->
            MirSmallListSet(value first, value second, value third, yes, no)
        | MirCheckedBinary(left, operation, right, first, second) ->
            MirCheckedBinary(value left, operation, value right, first, second)
        | MirCheckedRefCount(operation, operand, resultType, first, second) ->
            MirCheckedRefCount(operation, value operand, resultType, first, second)
        | MirTryResult(result, okCase, first, errorCase, second) ->
            MirTryResult(value result, okCase, first, errorCase, second)
        | MirBranch(condition, first, second) -> MirBranch(value condition, first, second)
        | other -> other

    let specialize
        (types: MirTypeDefinition list)
        (imports: MirImportedFunction list)
        (interfaces: MirInterface list)
        (functions: MirFunction list)
        =
        let typesById =
            types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let rec unsafeCrossing visiting typeId =
            if Set.contains typeId visiting then
                false
            else
                match Map.tryFind typeId typesById with
                | Some { NoSuspendRoot = true }
                | Some { Kind = MirView _ }
                | Some { Kind = MirMutView _ }
                | Some { Kind = MirSpan _ }
                | Some { Kind = MirMutableSpan _ } -> true
                | Some definition ->
                    definition.Fields @ (definition.Cases |> List.collect _.Fields)
                    |> List.exists (fun field -> unsafeCrossing (Set.add typeId visiting) field.Type)
                | None -> false

        let external = Dictionary<FunctionId, ExecutionKind>()

        imports
        |> List.iter (fun function' -> external[function'.FunctionId] <- function'.Execution)

        interfaces
        |> List.collect _.Methods
        |> List.iter (fun method' -> external[method'.FunctionId] <- method'.Execution)

        let calls (function': MirFunction) =
            function'.Blocks
            |> List.collect (fun block ->
                let values =
                    (block.Instructions |> List.collect instructionValues)
                    @ (block.Terminator |> Option.map terminatorValues |> Option.defaultValue [])

                let terminalTargets =
                    match block.Terminator with
                    | Some(MirInvoke(target, _, _, _))
                    | Some(MirInvokeNoPanic(target, _, _))
                    | Some(MirInvokePanic(target, _, _, _))
                    | Some(MirInvokeFailurePanic(target, _, _, _, _))
                    | Some(MirInterfaceInvoke(_, _, target, _, _, _))
                    | Some(MirInterfaceInvokePanic(_, _, target, _, _, _))
                    | Some(MirInterfaceInvokeFailurePanic(_, _, target, _, _, _, _)) -> [ target ]
                    | _ -> []

                terminalTargets @ (values |> List.collect callTargets))
            |> List.distinct

        let executions =
            functions
            |> List.map (fun function' ->
                { FunctionId = function'.FunctionId
                  Ceiling = Inferred
                  Calls = calls function'
                  Intrinsic =
                    function'.CompilerPrimitive
                    |> Option.map CompilerPrimitive.execution
                    |> Option.defaultValue Direct })
            |> Execution.infer external
            |> List.map (fun (functionId, execution, _) -> functionId, execution)
            |> Map.ofList

        functions
        |> List.map (fun (function': MirFunction) ->
            let function' =
                { function' with
                    Execution = Map.find function'.FunctionId executions }

            match function'.Execution with
            | Direct ->
                Ok
                    { function' with
                        Frame = None
                        Blocks =
                            function'.Blocks
                            |> List.map (fun block ->
                                { block with
                                    Instructions = block.Instructions |> List.map (rewriteInstruction stripAwait)
                                    Terminator = block.Terminator |> Option.map (rewriteTerminator stripAwait) }) }
            | Selectable ->
                Error $"MIR051 unresolved Selectable execution in function #{FunctionId.value function'.FunctionId}"
            | Suspending ->
                let frame = plan function'

                let localTypes =
                    Seq.append
                        (function'.Parameters
                         |> Seq.map (fun parameter -> parameter.LocalId, parameter.Type))
                        (function'.Blocks
                         |> Seq.collect _.Instructions
                         |> Seq.choose (function
                             | MirDeclareLocal(local, _, typeId) -> Some(local, typeId)
                             | _ -> None))
                    |> Map.ofSeq

                match
                    frame.AwaitPoints
                    |> List.tryPick (fun point ->
                        point.LiveLocals
                        |> List.tryFind (fun local ->
                            Map.tryFind local localTypes |> Option.exists (unsafeCrossing Set.empty))
                        |> Option.map (fun local -> point, local))
                with
                | Some(point, local) ->
                    Error $"MIR052 local #{LocalId.value local} has raw view backing across await point {point.Point}"
                | None -> Ok { function' with Frame = Some frame })
        |> List.fold
            (fun state next ->
                state
                |> Result.bind (fun values -> next |> Result.map (fun value -> value :: values)))
            (Ok [])
        |> Result.map List.rev

    let primitive (functions: MirFunction list) =
        functions
        |> List.map (fun (function': MirFunction) ->
            let frame =
                match function'.Execution with
                | Direct -> None
                | Suspending -> Some(plan function')
                | Selectable -> function'.Frame

            let points =
                frame
                |> Option.map _.AwaitPoints
                |> Option.defaultValue []
                |> List.map (fun point -> (point.BlockId, point.InstructionIndex), point)
                |> Map.ofList

            { function' with
                Frame = frame
                Blocks =
                    function'.Blocks
                    |> List.map (fun block ->
                        let instructions = ResizeArray<MirInstruction>()

                        block.Instructions
                        |> List.iteri (fun index instruction ->
                            Map.tryFind (block.Id, index) points
                            |> Option.iter (fun point ->
                                instructions.Add(MirSuspendPoint(point.Point, point.LiveLocals)))

                            instructions.Add(rewriteInstruction stripAwait instruction))

                        Map.tryFind (block.Id, block.Instructions.Length) points
                        |> Option.iter (fun point -> instructions.Add(MirSuspendPoint(point.Point, point.LiveLocals)))

                        { block with
                            Instructions = instructions |> Seq.toList
                            Terminator = block.Terminator |> Option.map (rewriteTerminator stripAwait) }) })
