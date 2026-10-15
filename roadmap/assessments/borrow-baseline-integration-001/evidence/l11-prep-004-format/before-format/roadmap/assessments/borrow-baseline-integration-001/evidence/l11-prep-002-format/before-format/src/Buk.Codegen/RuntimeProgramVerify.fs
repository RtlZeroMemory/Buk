// What this file is:
// RuntimeProgramVerify independently checks executable runtime programs.
// What it does:
// Reconstructs reachability, dominance and value definitions, then validates
// operation operands, physical locations, calls and exact semantic exit carriers.
// Why and how:
// Each invocation owns its CFG worklists and definition tables. No producer cache
// is accepted as proof: use checks precede adding an operation's results to the
// available set. The existing RuntimePlanFailure reaches the planner's one catch.
namespace Buk.Codegen

open System.Collections.Generic
open Buk.Base
open Buk.Mir
open Buk.Semantics

[<RequireQualifiedAccess>]
module internal RuntimeProgramVerify =
    let validateProgram
        (builtins: BuiltinTypes)
        (types: Map<TypeId, MirTypeDefinition>)
        (exits: Map<FunctionId, PlannedFunctionExit>)
        (programs: Map<RuntimeProgramRole, RuntimeProgram>)
        (program: RuntimeProgram)
        =
        let invalid detail =
            raise (RuntimePlanFailure $"ABI024 invalid executable runtime program {program.Role}: {detail}")

        let blocks =
            program.ProgramBlocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        if
            blocks.Count <> program.ProgramBlocks.Length
            || not (blocks.ContainsKey program.Entry)
        then
            invalid "duplicate block or missing entry"

        let successors =
            program.ProgramBlocks
            |> List.map (fun block ->
                let targets =
                    match block.Terminator with
                    | Jump target -> [ target ]
                    | Branch(_, yes, no) -> [ yes; no ]
                    | Switch(_, cases, fallback) -> fallback :: (cases |> List.map snd)
                    | Return _
                    | Trap -> []

                if targets |> List.exists (blocks.ContainsKey >> not) then
                    invalid $"block {block.Id} targets a missing block"

                block.Id, List.distinct targets)
            |> Map.ofList

        let reachable = HashSet<RuntimeProgramBlockId>()
        let pending = Queue<RuntimeProgramBlockId>()
        pending.Enqueue program.Entry

        while pending.Count > 0 do
            let current = pending.Dequeue()

            if reachable.Add current then
                Map.find current successors |> List.iter pending.Enqueue

        if reachable.Count <> blocks.Count then
            invalid "contains an unreachable block"

        let predecessors =
            [ for KeyValue(source, targets) in successors do
                  for target in targets do
                      yield target, source ]
            |> List.groupBy fst
            |> List.map (fun (target, values) -> target, values |> List.map snd |> Set.ofList)
            |> Map.ofList

        let allBlocks = blocks |> Map.keys |> Set.ofSeq
        let dominators = Dictionary<RuntimeProgramBlockId, Set<RuntimeProgramBlockId>>()

        for block in allBlocks do
            dominators[block] <-
                if block = program.Entry then
                    Set.singleton block
                else
                    allBlocks

        let mutable changed = true

        while changed do
            changed <- false

            for block in allBlocks do
                if block <> program.Entry then
                    let incoming = Map.tryFind block predecessors |> Option.defaultValue Set.empty

                    let inherited =
                        if incoming.IsEmpty then
                            Set.empty
                        else
                            incoming
                            |> Seq.map (fun source -> dominators[source])
                            |> Seq.reduce Set.intersect

                    let next = Set.add block inherited

                    if next <> dominators[block] then
                        dominators[block] <- next
                        changed <- true

        let definitions =
            Dictionary<RuntimeProgramValueId, RuntimeProgramBlockId * RuntimePhysicalType>()

        match program.Result with
        | RuntimeFunctionExit functionId when not (exits.ContainsKey functionId) ->
            invalid $"returns an unknown function exit #{FunctionId.value functionId}"
        | _ -> ()

        let define block value type' =
            if not (definitions.TryAdd(value, (block, type'))) then
                invalid $"redefines value {value}"

        let operationResult block =
            function
            | ProgramInput(result, _, type') -> define block result type'
            | ConstantBool(result, _) -> define block result RuntimeBool
            | ConstantI32(result, _) -> define block result RuntimeI32
            | ConstantSemanticI32(result, typeId, _) -> define block result (RuntimeValue typeId)
            | ConstantU64(result, _) -> define block result RuntimeI64
            | ConstantByte(result, _) -> define block result RuntimeByte
            | NullPointer result -> define block result RuntimePointer
            | ZeroValue(result, type') -> define block result type'
            | Load(result, location) -> define block result location.PhysicalType
            | LoadIndirect(result, _, type') -> define block result type'
            | CheckedAddU64(result, overflow, _, _)
            | CheckedMultiplyU64(result, overflow, _, _) ->
                define block result RuntimeI64
                define block overflow RuntimeBool
            | AddU64(result, _, _)
            | MultiplyU64(result, _, _)
            | SubtractU64(result, _, _)
            | DivideU64(result, _, _)
            | RemainderU64(result, _, _) -> define block result RuntimeI64
            | Equal(result, _, _)
            | NotEqual(result, _, _)
            | UnsignedLessThan(result, _, _)
            | UnsignedLessOrEqual(result, _, _)
            | BooleanAnd(result, _, _)
            | BooleanOr(result, _, _) -> define block result RuntimeBool
            | PointerToU64(result, _) -> define block result RuntimeI64
            | U64ToPointer(result, _)
            | AlignPointer(result, _, _)
            | PointerOffset(result, _, _)
            | AddressOf(result, _)
            | AllocateScheduler result
            | AllocateStorage(result, _, _) -> define block result RuntimePointer
            | CallRuntimeProgram(Some result, role, _) ->
                match Map.tryFind role programs with
                | Some target -> define block result target.Result
                | None -> invalid $"calls missing program {role}"
            | ContinuationQuery(result, _, _)
            | ContinuationInitialize(result, _, _) -> define block result RuntimeI64
            | ConstructCase(result, typeId, _, _) -> define block result (RuntimeValue typeId)
            | ConstructFunctionExit(result, functionId, _, _) ->
                if not (exits.ContainsKey functionId) then
                    invalid $"constructs an unknown function exit #{FunctionId.value functionId}"

                define block result (RuntimeFunctionExit functionId)
            | Store _
            | ReclaimStorage _
            | CallRuntimeProgram(None, _, _)
            | ContinuationResume _
            | InvokeBodyDischarge _ -> ()

        for block in program.ProgramBlocks do
            block.Operations |> List.iter (operationResult block.Id)

        let typeOf value =
            match definitions.TryGetValue value with
            | true, (_, type') -> type'
            | _ -> invalid $"uses undefined value {value}"

        let require available value expected =
            if not (Set.contains value available) then
                invalid $"uses non-dominating value {value}"

            if typeOf value <> expected then
                invalid $"uses {value} as {expected}, not {typeOf value}"

        let requireSame available left right =
            if not (Set.contains left available && Set.contains right available) then
                invalid "uses a non-dominating operand"

            if typeOf left <> typeOf right then
                invalid "compares operands of different types"

        let locationUses available (location: RuntimeProgramLocation) =
            match location.LocationKind with
            | ConfigFieldLocation(value, _) ->
                if not (Set.contains value available) then
                    invalid "config location does not dominate its use"

                match typeOf value with
                | RuntimeValue _ -> ()
                | _ -> invalid "config location is not a value"
            | SchedulerFieldLocation(value, _)
            | HeaderFieldLocation(value, _)
            | FreeLinkLocation value -> require available value RuntimePointer
            | QueueElementLocation(queue, index) ->
                require available queue RuntimePointer
                require available index RuntimeI64
            | FrameSlotLocation(pool, index, stride) ->
                require available pool RuntimePointer
                require available index RuntimeI64
                require available stride RuntimeI64
            | ScratchLocation _ -> ()

        let operationUses available operation =
            match operation with
            | ProgramInput(_, role, type') ->
                if not (program.Inputs |> List.contains (role, type')) then
                    invalid "declares an unknown input"
            | ConstantBool _
            | ConstantI32 _
            | ConstantU64 _
            | ConstantByte _
            | NullPointer _ -> ()
            | ConstantSemanticI32(_, typeId, 1) when
                typeId = builtins.AllocError
                || (match Map.tryFind typeId types with
                    | Some { Kind = MirOpaque representation } -> representation = builtins.I32
                    | _ -> false)
                ->
                ()
            | ConstantSemanticI32 _ -> invalid "constructs a non-canonical semantic integer"
            | ZeroValue _ -> invalid "zero-initializes a semantic carrier without construction"
            | AllocateScheduler _ -> ()
            | Load(_, location) -> locationUses available location
            | LoadIndirect(_, pointer, _) -> require available pointer RuntimePointer
            | Store(location, value) ->
                locationUses available location
                require available value location.PhysicalType
            | CheckedAddU64(_, _, left, right)
            | CheckedMultiplyU64(_, _, left, right)
            | AddU64(_, left, right)
            | MultiplyU64(_, left, right)
            | SubtractU64(_, left, right)
            | DivideU64(_, left, right)
            | RemainderU64(_, left, right)
            | UnsignedLessThan(_, left, right)
            | UnsignedLessOrEqual(_, left, right) ->
                require available left RuntimeI64
                require available right RuntimeI64
            | Equal(_, left, right)
            | NotEqual(_, left, right) -> requireSame available left right
            | BooleanAnd(_, left, right)
            | BooleanOr(_, left, right) ->
                require available left RuntimeBool
                require available right RuntimeBool
            | PointerToU64(_, pointer)
            | AlignPointer(_, pointer, _) -> require available pointer RuntimePointer
            | U64ToPointer(_, word) -> require available word RuntimeI64
            | PointerOffset(_, pointer, offset) ->
                require available pointer RuntimePointer
                require available offset RuntimeI64
            | AddressOf(_, location) -> locationUses available location
            | AllocateStorage(_, allocator, bytes) ->
                if not (Set.contains allocator available) then
                    invalid "allocator does not dominate allocation"

                require available bytes RuntimeI64
            | ReclaimStorage(allocator, backing) ->
                if not (Set.contains allocator available) then
                    invalid "allocator does not dominate reclaim"

                require available backing RuntimePointer
            | CallRuntimeProgram(_, role, arguments) ->
                let target =
                    Map.tryFind role programs
                    |> Option.defaultWith (fun () -> invalid $"calls missing program {role}")

                if arguments.Length <> target.Inputs.Length then
                    invalid "runtime program call arity differs"

                List.zip arguments target.Inputs
                |> List.iter (fun (argument, (_, type')) -> require available argument type')
            | ContinuationQuery(_, initializer, arguments)
            | ContinuationInitialize(_, initializer, arguments) ->
                require available initializer RuntimePointer

                arguments
                |> List.iter (fun argument ->
                    if not (Set.contains argument available) then
                        invalid "continuation argument does not dominate call")
            | ContinuationResume(scheduler, frame) ->
                require available scheduler RuntimePointer
                require available frame RuntimePointer
            | InvokeBodyDischarge(discharge, body) ->
                if not (Set.contains discharge available && Set.contains body available) then
                    invalid "discharge operands do not dominate call"
            | ConstructCase(_, typeId, caseId, payloads) ->
                let case' =
                    Map.tryFind typeId types
                    |> Option.bind (fun definition -> definition.Cases |> List.tryFind (_.CaseId >> (=) caseId))
                    |> Option.defaultWith (fun () ->
                        invalid $"constructs unknown case #{CaseId.value caseId} of type #{TypeId.value typeId}")

                if payloads.Length <> case'.Fields.Length then
                    invalid "constructs a case with the wrong payload arity"

                List.zip payloads case'.Fields
                |> List.iter (fun (payload, field) ->
                    if not (Set.contains payload available) then
                        invalid "case payload does not dominate construction"

                    if
                        typeOf payload <> RuntimeValue field.Type
                        && not (field.Type = builtins.I32 && typeOf payload = RuntimeI32)
                    then
                        invalid $"constructs a case field of type #{TypeId.value field.Type} from {typeOf payload}")
            | ConstructFunctionExit(_, functionId, role, payload) ->
                match program.Role with
                | HostRunProgram owner when owner = functionId -> ()
                | HostRunProgram _ -> invalid "constructs another function's terminal carrier"
                | _ -> invalid "constructs a function terminal outside its host-entry program"

                let exit =
                    Map.tryFind functionId exits
                    |> Option.defaultWith (fun () ->
                        invalid $"constructs unknown function exit #{FunctionId.value functionId}")

                let payloadType =
                    match role with
                    | RuntimeProgramSuccess -> exit.SuccessType
                    | RuntimeProgramFailure ->
                        exit.FailureType
                        |> Option.defaultWith (fun () -> invalid "constructs failure for an infallible function")

                require available payload (RuntimeValue payloadType)

        for block in program.ProgramBlocks do
            let dominatingValues =
                definitions
                |> Seq.choose (fun (KeyValue(value, (definitionBlock, _))) ->
                    if definitionBlock <> block.Id && Set.contains definitionBlock dominators[block.Id] then
                        Some value
                    else
                        None)
                |> Set.ofSeq

            let mutable available = dominatingValues

            for operation in block.Operations do
                operationUses available operation

                match operation with
                | ProgramInput(result, _, _)
                | ConstantBool(result, _)
                | ConstantI32(result, _)
                | ConstantSemanticI32(result, _, _)
                | ConstantU64(result, _)
                | ConstantByte(result, _)
                | NullPointer result
                | ZeroValue(result, _)
                | Load(result, _)
                | LoadIndirect(result, _, _)
                | AddU64(result, _, _)
                | MultiplyU64(result, _, _)
                | SubtractU64(result, _, _)
                | DivideU64(result, _, _)
                | RemainderU64(result, _, _)
                | Equal(result, _, _)
                | NotEqual(result, _, _)
                | UnsignedLessThan(result, _, _)
                | UnsignedLessOrEqual(result, _, _)
                | BooleanAnd(result, _, _)
                | BooleanOr(result, _, _)
                | PointerToU64(result, _)
                | U64ToPointer(result, _)
                | AlignPointer(result, _, _)
                | PointerOffset(result, _, _)
                | AddressOf(result, _)
                | AllocateScheduler result
                | AllocateStorage(result, _, _)
                | ContinuationQuery(result, _, _)
                | ContinuationInitialize(result, _, _)
                | ConstructCase(result, _, _, _)
                | ConstructFunctionExit(result, _, _, _)
                | CallRuntimeProgram(Some result, _, _) -> available <- Set.add result available
                | CheckedAddU64(result, overflow, _, _)
                | CheckedMultiplyU64(result, overflow, _, _) ->
                    available <- available |> Set.add result |> Set.add overflow
                | Store _
                | ReclaimStorage _
                | CallRuntimeProgram(None, _, _)
                | ContinuationResume _
                | InvokeBodyDischarge _ -> ()

            match block.Terminator with
            | Branch(condition, _, _) -> require available condition RuntimeBool
            | Switch(discriminant, cases, _) ->
                if not (Set.contains discriminant available) then
                    invalid "switch discriminant does not dominate"

                if cases |> List.map fst |> List.distinct |> List.length <> cases.Length then
                    invalid "switch has duplicate cases"
            | Return ReturnVoid when program.Result <> RuntimeVoid -> invalid "returns void from a value program"
            | Return(ReturnValue value) -> require available value program.Result
            | Jump _
            | Return ReturnVoid
            | Trap -> ()

        program
