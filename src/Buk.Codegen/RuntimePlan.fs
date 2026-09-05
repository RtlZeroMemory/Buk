namespace Buk.Codegen

open System
open System.Collections.Generic
open System.IO
open Buk.Base
open Buk.Project
open Buk.Mir
open Buk.Semantics

[<RequireQualifiedAccess>]
module RuntimePlan =
    exception private RuntimePlanFailure of string

    let schemaVersion = "buk.runtime-plan.v1"
    let compilerCohort = ProjectionCohort.current
    let frameAlignment = 16

    let allocation =
        { FrameBaseAlignment = frameAlignment
          AlignmentSlack = frameAlignment - 1 }

    let completion =
        { Success = 0uy
          Failure = 1uy
          Panic = 2uy }

    let schedulerPolicy =
        { Workers = SingleWorkerNonReentrant
          FramePool = IntrusiveFreeList
          ReadyQueue = BoundedFifo
          PendingTerminal = 255uy
          CapacityTerminal = 4uy
          FrameSlotsExhausted = 0uy
          FrameTooLarge = 1uy
          TrapOnStall = true }

    let entryAbi parameters =
        { InitializerParameters =
            [ RuntimePointer
              RuntimePointer
              RuntimePointer
              RuntimePointer
              RuntimeI32
              RuntimeI32
              RuntimeI32
              RuntimePointer
              RuntimePointer ]
            @ parameters
          InitializerResult = RuntimeI64
          InitializerQueryMode = NullFrameReturnsRequiredSize
          ResumeParameters = [ RuntimePointer; RuntimePointer ]
          ResumeResult = RuntimeVoid
          CancelParameters = [ RuntimePointer; RuntimePointer ]
          CancelResult = RuntimeVoid
          CallingConvention = BukContinuationCallingConvention
          Linkage = DigestBoundCompanionLinkage }

    let private alignUp value alignment =
        if alignment <= 0 || value > Int32.MaxValue - (alignment - 1) then
            raise (RuntimePlanFailure "ABI019 runtime-plan layout arithmetic overflow")
        else
            (value + alignment - 1) / alignment * alignment

    let private checkedAdd left right =
        if left < 0 || right < 0 || left > Int32.MaxValue - right then
            raise (RuntimePlanFailure "ABI019 runtime-plan layout arithmetic overflow")
        else
            left + right

    let private digest (text: string) =
        text
        |> System.Text.Encoding.UTF8.GetBytes
        |> System.Security.Cryptography.SHA256.HashData
        |> Convert.ToHexString
        |> fun value -> value.ToLowerInvariant()

    let private valueId value = RuntimeProgramValueId value
    let private runtimeValueId (RuntimeProgramValueId value) = value
    let private blockId value = RuntimeProgramBlockId value

    let private schedulerLocation scheduler role physicalType : RuntimeProgramLocation =
        { LocationKind = SchedulerFieldLocation(valueId scheduler, role)
          PhysicalType = physicalType }

    let private headerLocation frame role physicalType : RuntimeProgramLocation =
        { LocationKind = HeaderFieldLocation(valueId frame, role)
          PhysicalType = physicalType }

    let private freeLinkLocation frame : RuntimeProgramLocation =
        { LocationKind = FreeLinkLocation(valueId frame)
          PhysicalType = RuntimeI64 }

    let private queueLocation queue index : RuntimeProgramLocation =
        { LocationKind = QueueElementLocation(valueId queue, valueId index)
          PhysicalType = RuntimeI64 }

    let private frameLocation pool index stride : RuntimeProgramLocation =
        { LocationKind = FrameSlotLocation(valueId pool, valueId index, valueId stride)
          PhysicalType = RuntimeByte }

    let private configLocation config role : RuntimeProgramLocation =
        { LocationKind = ConfigFieldLocation(valueId config, role)
          PhysicalType = RuntimeI64 }

    let private scratchLocation index physicalType : RuntimeProgramLocation =
        { LocationKind = ScratchLocation index
          PhysicalType = physicalType }

    let private enqueueProgram =
        { Role = EnqueueProgram
          Inputs = [ SchedulerInput, RuntimePointer; FrameInput, RuntimePointer ]
          Result = RuntimeBool
          Entry = blockId 0
          ProgramBlocks =
            [ { Id = blockId 0
                Operations =
                  [ ProgramInput(valueId 0, SchedulerInput, RuntimePointer)
                    ProgramInput(valueId 1, FrameInput, RuntimePointer)
                    Load(valueId 2, headerLocation 1 QueueMembership RuntimeByte)
                    ConstantByte(valueId 3, 0uy)
                    NotEqual(valueId 4, valueId 2, valueId 3) ]
                Terminator = Branch(valueId 4, blockId 1, blockId 2) }
              { Id = blockId 1
                Operations = [ ConstantBool(valueId 5, true) ]
                Terminator = Return(ReturnValue(valueId 5)) }
              { Id = blockId 2
                Operations =
                  [ Load(valueId 6, schedulerLocation 0 QueueCount RuntimeI64)
                    Load(valueId 7, schedulerLocation 0 QueueCapacity RuntimeI64)
                    UnsignedLessThan(valueId 8, valueId 6, valueId 7) ]
                Terminator = Branch(valueId 8, blockId 3, blockId 4) }
              { Id = blockId 3
                Operations =
                  [ ConstantByte(valueId 9, 1uy)
                    Store(headerLocation 1 QueueMembership RuntimeByte, valueId 9)
                    Load(valueId 10, schedulerLocation 0 QueueTail RuntimeI64)
                    Load(valueId 11, schedulerLocation 0 ReadyQueue RuntimePointer)
                    PointerToU64(valueId 12, valueId 1)
                    Store(queueLocation 11 10, valueId 12)
                    ConstantU64(valueId 13, 1UL)
                    AddU64(valueId 14, valueId 10, valueId 13)
                    RemainderU64(valueId 15, valueId 14, valueId 7)
                    Store(schedulerLocation 0 QueueTail RuntimeI64, valueId 15)
                    AddU64(valueId 16, valueId 6, valueId 13)
                    Store(schedulerLocation 0 QueueCount RuntimeI64, valueId 16)
                    ConstantBool(valueId 17, true) ]
                Terminator = Return(ReturnValue(valueId 17)) }
              { Id = blockId 4
                Operations = []
                Terminator = Trap } ] }

    let private allocateFrameProgram =
        { Role = AllocateFrameProgram
          Inputs = [ SchedulerInput, RuntimePointer ]
          Result = RuntimePointer
          Entry = blockId 0
          ProgramBlocks =
            [ { Id = blockId 0
                Operations =
                  [ ProgramInput(valueId 0, SchedulerInput, RuntimePointer)
                    Load(valueId 1, schedulerLocation 0 FrameCapacity RuntimeI64)
                    Load(valueId 2, schedulerLocation 0 FreeHead RuntimeI64)
                    UnsignedLessThan(valueId 3, valueId 2, valueId 1) ]
                Terminator = Branch(valueId 3, blockId 1, blockId 3) }
              { Id = blockId 1
                Operations =
                  [ Load(valueId 4, schedulerLocation 0 FramePool RuntimePointer)
                    Load(valueId 5, schedulerLocation 0 FrameStride RuntimeI64)
                    AddressOf(valueId 6, frameLocation 4 2 5)
                    Load(valueId 7, freeLinkLocation 6)
                    UnsignedLessOrEqual(valueId 8, valueId 7, valueId 1) ]
                Terminator = Branch(valueId 8, blockId 2, blockId 4) }
              { Id = blockId 2
                Operations =
                  [ Store(schedulerLocation 0 FreeHead RuntimeI64, valueId 7)
                    ConstantByte(valueId 9, 1uy)
                    Store(headerLocation 6 FrameOccupied RuntimeByte, valueId 9) ]
                Terminator = Return(ReturnValue(valueId 6)) }
              { Id = blockId 3
                Operations = [ NullPointer(valueId 10) ]
                Terminator = Return(ReturnValue(valueId 10)) }
              { Id = blockId 4
                Operations = []
                Terminator = Trap } ] }

    let private releaseFrameProgram =
        { Role = ReleaseFrameProgram
          Inputs = [ SchedulerInput, RuntimePointer; FrameInput, RuntimePointer ]
          Result = RuntimeVoid
          Entry = blockId 0
          ProgramBlocks =
            [ { Id = blockId 0
                Operations =
                  [ ProgramInput(valueId 0, SchedulerInput, RuntimePointer)
                    ProgramInput(valueId 1, FrameInput, RuntimePointer)
                    Load(valueId 2, schedulerLocation 0 FramePool RuntimePointer)
                    Load(valueId 3, schedulerLocation 0 FrameStride RuntimeI64)
                    Load(valueId 4, schedulerLocation 0 FrameCapacity RuntimeI64)
                    ConstantU64(valueId 5, 0UL)
                    NotEqual(valueId 6, valueId 3, valueId 5) ]
                Terminator = Branch(valueId 6, blockId 1, blockId 4) }
              { Id = blockId 1
                Operations =
                  [ PointerToU64(valueId 7, valueId 1)
                    PointerToU64(valueId 8, valueId 2)
                    SubtractU64(valueId 9, valueId 7, valueId 8)
                    MultiplyU64(valueId 10, valueId 4, valueId 3)
                    UnsignedLessOrEqual(valueId 11, valueId 8, valueId 7)
                    UnsignedLessThan(valueId 12, valueId 9, valueId 10)
                    BooleanAnd(valueId 13, valueId 11, valueId 12)
                    RemainderU64(valueId 14, valueId 9, valueId 3)
                    Equal(valueId 15, valueId 14, valueId 5)
                    BooleanAnd(valueId 16, valueId 13, valueId 15) ]
                Terminator = Branch(valueId 16, blockId 2, blockId 4) }
              { Id = blockId 2
                Operations =
                  [ Load(valueId 17, headerLocation 1 FrameOccupied RuntimeByte)
                    ConstantByte(valueId 18, 1uy)
                    Equal(valueId 19, valueId 17, valueId 18) ]
                Terminator = Branch(valueId 19, blockId 3, blockId 4) }
              { Id = blockId 3
                Operations =
                  [ DivideU64(valueId 20, valueId 9, valueId 3)
                    Load(valueId 21, schedulerLocation 0 FreeHead RuntimeI64)
                    ConstantByte(valueId 22, 0uy)
                    Store(headerLocation 1 FrameOccupied RuntimeByte, valueId 22)
                    Store(freeLinkLocation 1, valueId 21)
                    Store(schedulerLocation 0 FreeHead RuntimeI64, valueId 20) ]
                Terminator = Return ReturnVoid }
              { Id = blockId 4
                Operations = []
                Terminator = Trap } ] }

    let private runtimeHostProgram
        functionId
        configType
        bodyType
        dischargeType
        allocatorType
        successType
        failureType
        allocErrorType
        panicReportType
        (roles: RuntimeHostSemanticRoles)
        parameterModes
        parameterTypes
        =
        let mutable nextValue = 0

        let next () =
            let value = valueId nextValue
            nextValue <- nextValue + 1
            value

        let argumentTypes =
            List.zip parameterModes parameterTypes
            |> List.map (fun (mode, typeId) ->
                if mode = Change then
                    RuntimePointer
                else
                    RuntimeValue typeId)

        let inputs =
            [ yield ConfigInput, RuntimeValue configType
              yield BodyInput, RuntimeValue bodyType
              yield BodyDischargeInput, RuntimeValue dischargeType
              yield StorageInput, RuntimeValue allocatorType
              yield BodyInitializerInput, RuntimePointer
              yield BodyEnvironmentInput, RuntimePointer
              yield SuccessDestinationInput, RuntimePointer
              yield FailureDestinationInput, RuntimePointer
              yield! argumentTypes |> List.mapi (fun index type' -> BodyArgumentInput index, type') ]

        let input role physicalType =
            let result = next ()
            result, ProgramInput(result, role, physicalType)

        let config, configInput = input ConfigInput (RuntimeValue configType)
        let body, bodyInput = input BodyInput (RuntimeValue bodyType)

        let discharge, dischargeInput =
            input BodyDischargeInput (RuntimeValue dischargeType)

        let storage, storageInput = input StorageInput (RuntimeValue allocatorType)
        let initializer, initializerInput = input BodyInitializerInput RuntimePointer
        let environment, environmentInput = input BodyEnvironmentInput RuntimePointer
        let successDestination, successInput = input SuccessDestinationInput RuntimePointer
        let failureDestination, failureInput = input FailureDestinationInput RuntimePointer

        let argumentValues, argumentInputs =
            argumentTypes
            |> List.mapi (fun index physicalType -> input (BodyArgumentInput index) physicalType)
            |> List.unzip

        let scheduler, nullPointer, zero32, zero64, zeroByte =
            next (), next (), next (), next (), next ()

        let requiredFrameBytes, queueCapacity, frameCapacity, frameBytes =
            next (), next (), next (), next ()

        let rootFits = next ()

        let entryOperations =
            [ configInput
              bodyInput
              dischargeInput
              storageInput
              initializerInput
              environmentInput
              successInput
              failureInput
              yield! argumentInputs
              AllocateScheduler scheduler
              NullPointer nullPointer
              ConstantI32(zero32, 0)
              ConstantU64(zero64, 0UL)
              ConstantByte(zeroByte, 0uy)
              ContinuationQuery(
                  requiredFrameBytes,
                  initializer,
                  [ scheduler
                    nullPointer
                    nullPointer
                    environment
                    zero32
                    zero32
                    zero32
                    nullPointer
                    nullPointer
                    yield! argumentValues ]
              )
              Load(queueCapacity, configLocation (runtimeValueId config) ConfigQueueCapacity)
              Load(frameCapacity, configLocation (runtimeValueId config) ConfigFrameCapacity)
              Load(frameBytes, configLocation (runtimeValueId config) ConfigFrameBytes)
              UnsignedLessOrEqual(rootFits, requiredFrameBytes, frameBytes) ]

        let frameTooLargeCapacity, frameTooLargeError, frameTooLargeExit =
            next (), next (), next ()

        let poolBytes, poolOverflow, queueEntryBytes, queueBytes, queueOverflow =
            next (), next (), next (), next (), next ()

        let totalBytes, totalOverflow, alignmentSlack, allocationBytes, alignmentOverflow =
            next (), next (), next (), next (), next ()

        let totalEmpty, productOverflow, sizeOverflow, baseInvalidSize, invalidSize =
            next (), next (), next (), next (), next ()

        let startAllocError, startError, startExit = next (), next (), next ()
        let backing, backingReady = next (), next ()

        let alignedBacking, queueBacking, pendingTag, capacityKind, initIndex =
            next (), next (), next (), next (), next ()

        let initializeIndex, initializeSlot, initializeNext, initializeMore =
            next (), next (), next (), next ()

        let root, rootReady = next (), next ()
        let exhaustedCapacity, exhaustedError, exhaustedExit = next (), next (), next ()
        let initialized, enqueued = next (), next ()
        let rootTag, pending, rootPending = next (), next (), next ()
        let queueCount, hasReady = next (), next ()
        let queueHead, queue, readyWord, readyFrame = next (), next (), next (), next ()

        let one64, nextHead, wrappedHead, nextCount, resumed =
            next (), next (), next (), next (), next ()

        let completedTag = next ()
        let successValue, successExit = next (), next ()
        let failureValue, bodyError, failureExit = next (), next (), next ()
        let panicCode, panicError, panicExit = next (), next (), next ()
        let capacityValue, slotsKind, slotsExhausted = next (), next (), next ()

        let nestedSlotsCapacity, nestedSlotsError, nestedSlotsExit =
            next (), next (), next ()

        let nestedTooLargeCapacity, nestedTooLargeError, nestedTooLargeExit =
            next (), next (), next ()

        { Role = HostRunProgram functionId
          Inputs = inputs
          Result = RuntimeFunctionExit functionId
          Entry = blockId 0
          ProgramBlocks =
            [ { Id = blockId 0
                Operations = entryOperations
                Terminator = Branch(rootFits, blockId 2, blockId 1) }
              { Id = blockId 1
                Operations =
                  [ InvokeBodyDischarge(discharge, body)
                    ConstructCase(frameTooLargeCapacity, roles.CapacityErrorType, roles.FrameTooLargeCase, [])
                    ConstructCase(
                        frameTooLargeError,
                        roles.RunErrorType,
                        roles.CapacityErrorCase,
                        [ frameTooLargeCapacity ]
                    )
                    ConstructFunctionExit(frameTooLargeExit, functionId, RuntimeProgramFailure, frameTooLargeError) ]
                Terminator = Return(ReturnValue frameTooLargeExit) }
              { Id = blockId 2
                Operations =
                  [ CheckedMultiplyU64(poolBytes, poolOverflow, frameCapacity, frameBytes)
                    ConstantU64(queueEntryBytes, 8UL)
                    CheckedMultiplyU64(queueBytes, queueOverflow, queueCapacity, queueEntryBytes)
                    CheckedAddU64(totalBytes, totalOverflow, poolBytes, queueBytes)
                    ConstantU64(alignmentSlack, uint64 allocation.AlignmentSlack)
                    CheckedAddU64(allocationBytes, alignmentOverflow, totalBytes, alignmentSlack)
                    Equal(totalEmpty, totalBytes, zero64)
                    BooleanOr(productOverflow, poolOverflow, queueOverflow)
                    BooleanOr(sizeOverflow, totalOverflow, alignmentOverflow)
                    BooleanOr(baseInvalidSize, productOverflow, sizeOverflow)
                    BooleanOr(invalidSize, baseInvalidSize, totalEmpty) ]
                Terminator = Branch(invalidSize, blockId 3, blockId 4) }
              { Id = blockId 3
                Operations =
                  [ InvokeBodyDischarge(discharge, body)
                    ConstantSemanticI32(startAllocError, allocErrorType, 1)
                    ConstructCase(startError, roles.RunErrorType, roles.StartErrorCase, [ startAllocError ])
                    ConstructFunctionExit(startExit, functionId, RuntimeProgramFailure, startError) ]
                Terminator = Return(ReturnValue startExit) }
              { Id = blockId 4
                Operations =
                  [ AllocateStorage(backing, storage, allocationBytes)
                    NotEqual(backingReady, backing, nullPointer) ]
                Terminator = Branch(backingReady, blockId 5, blockId 3) }
              { Id = blockId 5
                Operations =
                  [ AlignPointer(alignedBacking, backing, allocation.FrameBaseAlignment)
                    PointerOffset(queueBacking, alignedBacking, poolBytes)
                    Store(schedulerLocation (runtimeValueId scheduler) FramePool RuntimePointer, alignedBacking)
                    Store(schedulerLocation (runtimeValueId scheduler) FrameCapacity RuntimeI64, frameCapacity)
                    Store(schedulerLocation (runtimeValueId scheduler) FrameStride RuntimeI64, frameBytes)
                    Store(schedulerLocation (runtimeValueId scheduler) ReadyQueue RuntimePointer, queueBacking)
                    Store(schedulerLocation (runtimeValueId scheduler) QueueCapacity RuntimeI64, queueCapacity)
                    Store(schedulerLocation (runtimeValueId scheduler) QueueHead RuntimeI64, zero64)
                    Store(schedulerLocation (runtimeValueId scheduler) QueueTail RuntimeI64, zero64)
                    Store(schedulerLocation (runtimeValueId scheduler) QueueCount RuntimeI64, zero64)
                    ConstantByte(pendingTag, schedulerPolicy.PendingTerminal)
                    Store(schedulerLocation (runtimeValueId scheduler) RootTerminalTag RuntimeByte, pendingTag)
                    ConstantByte(capacityKind, 0uy)
                    Store(schedulerLocation (runtimeValueId scheduler) CapacityKind RuntimeByte, capacityKind)
                    Store(schedulerLocation (runtimeValueId scheduler) FreeHead RuntimeI64, zero64)
                    ConstantU64(initIndex, 0UL)
                    Store(scratchLocation 0 RuntimeI64, initIndex) ]
                Terminator = Jump(blockId 6) }
              { Id = blockId 6
                Operations =
                  [ Load(initializeIndex, scratchLocation 0 RuntimeI64)
                    AddressOf(
                        initializeSlot,
                        frameLocation
                            (runtimeValueId alignedBacking)
                            (runtimeValueId initializeIndex)
                            (runtimeValueId frameBytes)
                    )
                    Store(headerLocation (runtimeValueId initializeSlot) FrameOccupied RuntimeByte, zeroByte)
                    ConstantU64(one64, 1UL)
                    AddU64(initializeNext, initializeIndex, one64)
                    Store(freeLinkLocation (runtimeValueId initializeSlot), initializeNext)
                    Store(scratchLocation 0 RuntimeI64, initializeNext)
                    UnsignedLessThan(initializeMore, initializeNext, frameCapacity) ]
                Terminator = Branch(initializeMore, blockId 6, blockId 7) }
              { Id = blockId 7
                Operations =
                  [ CallRuntimeProgram(Some root, AllocateFrameProgram, [ scheduler ])
                    NotEqual(rootReady, root, nullPointer) ]
                Terminator = Branch(rootReady, blockId 9, blockId 8) }
              { Id = blockId 8
                Operations =
                  [ ReclaimStorage(storage, backing)
                    InvokeBodyDischarge(discharge, body)
                    ConstructCase(exhaustedCapacity, roles.CapacityErrorType, roles.FrameSlotsExhaustedCase, [])
                    ConstructCase(exhaustedError, roles.RunErrorType, roles.CapacityErrorCase, [ exhaustedCapacity ])
                    ConstructFunctionExit(exhaustedExit, functionId, RuntimeProgramFailure, exhaustedError) ]
                Terminator = Return(ReturnValue exhaustedExit) }
              { Id = blockId 9
                Operations =
                  [ ContinuationInitialize(
                        initialized,
                        initializer,
                        [ scheduler
                          root
                          nullPointer
                          environment
                          zero32
                          zero32
                          zero32
                          successDestination
                          failureDestination
                          yield! argumentValues ]
                    )
                    CallRuntimeProgram(Some enqueued, EnqueueProgram, [ scheduler; root ]) ]
                Terminator = Jump(blockId 10) }
              { Id = blockId 10
                Operations =
                  [ Load(rootTag, schedulerLocation (runtimeValueId scheduler) RootTerminalTag RuntimeByte)
                    ConstantByte(pending, schedulerPolicy.PendingTerminal)
                    Equal(rootPending, rootTag, pending) ]
                Terminator = Branch(rootPending, blockId 11, blockId 13) }
              { Id = blockId 11
                Operations =
                  [ Load(queueCount, schedulerLocation (runtimeValueId scheduler) QueueCount RuntimeI64)
                    NotEqual(hasReady, queueCount, zero64) ]
                Terminator = Branch(hasReady, blockId 12, blockId 19) }
              { Id = blockId 12
                Operations =
                  [ Load(queueHead, schedulerLocation (runtimeValueId scheduler) QueueHead RuntimeI64)
                    Load(queue, schedulerLocation (runtimeValueId scheduler) ReadyQueue RuntimePointer)
                    Load(readyWord, queueLocation (runtimeValueId queue) (runtimeValueId queueHead))
                    U64ToPointer(readyFrame, readyWord)
                    AddU64(nextHead, queueHead, one64)
                    RemainderU64(wrappedHead, nextHead, queueCapacity)
                    Store(schedulerLocation (runtimeValueId scheduler) QueueHead RuntimeI64, wrappedHead)
                    SubtractU64(nextCount, queueCount, one64)
                    Store(schedulerLocation (runtimeValueId scheduler) QueueCount RuntimeI64, nextCount)
                    Store(headerLocation (runtimeValueId readyFrame) QueueMembership RuntimeByte, zeroByte)
                    ContinuationResume(scheduler, readyFrame) ]
                Terminator = Jump(blockId 10) }
              { Id = blockId 13
                Operations =
                  [ ReclaimStorage(storage, backing)
                    Load(completedTag, schedulerLocation (runtimeValueId scheduler) RootTerminalTag RuntimeByte) ]
                Terminator =
                  Switch(
                      completedTag,
                      [ uint64 completion.Success, blockId 14
                        uint64 completion.Failure, blockId 15
                        uint64 completion.Panic, blockId 16 ],
                      blockId 17
                  ) }
              { Id = blockId 14
                Operations =
                  [ LoadIndirect(successValue, successDestination, RuntimeValue successType)
                    ConstructFunctionExit(successExit, functionId, RuntimeProgramSuccess, successValue) ]
                Terminator = Return(ReturnValue successExit) }
              { Id = blockId 15
                Operations =
                  [ LoadIndirect(failureValue, failureDestination, RuntimeValue failureType)
                    ConstructCase(bodyError, roles.RunErrorType, roles.BodyErrorCase, [ failureValue ])
                    ConstructFunctionExit(failureExit, functionId, RuntimeProgramFailure, bodyError) ]
                Terminator = Return(ReturnValue failureExit) }
              { Id = blockId 16
                Operations =
                  [ ConstantSemanticI32(panicCode, panicReportType, 1)
                    ConstructCase(panicError, roles.RunErrorType, roles.PanicErrorCase, [ panicCode ])
                    ConstructFunctionExit(panicExit, functionId, RuntimeProgramFailure, panicError) ]
                Terminator = Return(ReturnValue panicExit) }
              { Id = blockId 17
                Operations =
                  [ Load(capacityValue, schedulerLocation (runtimeValueId scheduler) CapacityKind RuntimeByte)
                    ConstantByte(slotsKind, schedulerPolicy.FrameSlotsExhausted)
                    Equal(slotsExhausted, capacityValue, slotsKind) ]
                Terminator = Branch(slotsExhausted, blockId 18, blockId 20) }
              { Id = blockId 18
                Operations =
                  [ ConstructCase(nestedSlotsCapacity, roles.CapacityErrorType, roles.FrameSlotsExhaustedCase, [])
                    ConstructCase(
                        nestedSlotsError,
                        roles.RunErrorType,
                        roles.CapacityErrorCase,
                        [ nestedSlotsCapacity ]
                    )
                    ConstructFunctionExit(nestedSlotsExit, functionId, RuntimeProgramFailure, nestedSlotsError) ]
                Terminator = Return(ReturnValue nestedSlotsExit) }
              { Id = blockId 19
                Operations = []
                Terminator = Trap }
              { Id = blockId 20
                Operations =
                  [ ConstructCase(nestedTooLargeCapacity, roles.CapacityErrorType, roles.FrameTooLargeCase, [])
                    ConstructCase(
                        nestedTooLargeError,
                        roles.RunErrorType,
                        roles.CapacityErrorCase,
                        [ nestedTooLargeCapacity ]
                    )
                    ConstructFunctionExit(nestedTooLargeExit, functionId, RuntimeProgramFailure, nestedTooLargeError) ]
                Terminator = Return(ReturnValue nestedTooLargeExit) } ] }

    let private validateProgram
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

    let private planUnchecked (target: TargetIdentity) (layout: LayoutPlan) (abi: AbiPlan) (mir: VerifiedCodegenReady) =
        if
            target.Triple <> "x86_64-pc-windows-msvc"
            && target.Triple <> "x86_64-unknown-linux-gnu"
        then
            raise (RuntimePlanFailure "ABI023 runtime plans currently require an admitted 64-bit target")

        let body = Pipeline.value mir
        let builtins = Pipeline.builtins mir

        let exits =
            abi.FunctionExits |> List.map (fun item -> item.FunctionId, item) |> Map.ofList

        let layouts =
            layout.Types
            |> List.map (fun item -> item.TypeId, (item.Size, item.Alignment))
            |> Map.ofList

        let valueLayout typeId =
            ValueLayout.tryBuiltin target builtins typeId
            |> Result.defaultWith (fun error -> raise (RuntimePlanFailure error))
            |> Option.defaultWith (fun () ->
                Map.tryFind typeId layouts
                |> Option.defaultWith (fun () ->
                    raise (RuntimePlanFailure "ABI002 runtime layout references an unknown type")))

        let rec physicalLayout =
            function
            | RuntimeVoid -> 0, 1
            | RuntimeBool -> 1, 1
            | RuntimeByte -> 1, 1
            | RuntimeI32 -> 4, 4
            | RuntimeI64
            | RuntimePointer -> 8, 8
            | RuntimeBytes size -> size, 1
            | RuntimeValue typeId -> valueLayout typeId
            | RuntimeFunctionExit functionId ->
                let exit = Map.find functionId exits

                RuntimeStruct
                    [ yield (if exit.TagBits = 8 then RuntimeByte else RuntimeBool)
                      yield RuntimeValue exit.SuccessType
                      yield! exit.FailureType |> Option.map RuntimeValue |> Option.toList ]
                |> physicalLayout
            | RuntimeStruct fields ->
                let size, alignment, _ = physicalFields fields
                size, alignment
            | RuntimeOverlay(size, alternatives) ->
                let layouts = alternatives |> List.map physicalLayout
                let alignment = layouts |> List.map snd |> List.max

                if layouts |> List.exists (fst >> (<) size) then
                    raise (RuntimePlanFailure "ABI019 runtime overlay is smaller than an alternative")

                alignUp size alignment, alignment

        and physicalFields types =
            ((0, 1, []), types)
            ||> List.fold (fun (offset, maximumAlignment, planned) physicalType ->
                let size, alignment = physicalLayout physicalType
                let offset = alignUp offset alignment

                checkedAdd offset size,
                max maximumAlignment alignment,
                { Index = uint32 planned.Length
                  Offset = offset
                  Size = size
                  Alignment = alignment
                  Type = physicalType }
                :: planned)
            |> fun (size, alignment, planned) -> alignUp size alignment, alignment, List.rev planned

        let headerRoles =
            [ FrameOccupied
              ResumeState
              ResumeEntry
              CancelEntry
              ParentFrame
              ParentSuccessState
              ParentFailureState
              ParentPanicState
              SuccessDestination
              FailureDestination
              ChildFrame
              PendingState
              CancellationRequested
              QueueMembership ]

        let headerTypes =
            [ RuntimeByte
              RuntimeI32
              RuntimePointer
              RuntimePointer
              RuntimePointer
              RuntimeI32
              RuntimeI32
              RuntimeI32
              RuntimePointer
              RuntimePointer
              RuntimePointer
              RuntimeI32
              RuntimeByte
              RuntimeByte ]

        let headerSize, headerAlignment, headerFields = physicalFields headerTypes

        let header =
            List.zip headerRoles headerFields
            |> List.map (fun (role, field) -> ({ Role = role; Field = field }: RuntimeHeaderField))

        let freeLink =
            { Index = 0u
              Offset = 8
              Size = 8
              Alignment = 8
              Type = RuntimeI64 }

        let schedulerRoles =
            [ FramePool
              FrameCapacity
              FrameStride
              ReadyQueue
              QueueCapacity
              QueueHead
              QueueTail
              QueueCount
              RootTerminalTag
              CapacityKind
              CancelRequested
              FreeHead ]

        let _, _, schedulerFields =
            physicalFields
                [ RuntimePointer
                  RuntimeI64
                  RuntimeI64
                  RuntimePointer
                  RuntimeI64
                  RuntimeI64
                  RuntimeI64
                  RuntimeI64
                  RuntimeByte
                  RuntimeByte
                  RuntimeByte
                  RuntimeI64 ]

        let scheduler =
            List.zip schedulerRoles schedulerFields
            |> List.map (fun (role, field) -> ({ Role = role; Field = field }: RuntimeSchedulerField))

        let functions =
            body.Functions |> List.map (fun item -> item.FunctionId, item) |> Map.ofList

        let types = body.Types |> List.map (fun item -> item.TypeId, item) |> Map.ofList

        let representedAsI32 typeId =
            typeId = builtins.I32
            || (match Map.tryFind typeId types with
                | Some { Kind = MirOpaque representation } -> representation = builtins.I32
                | _ -> false)

        let fixedArrays =
            body.FixedArrays |> List.map (fun item -> item.TypeId, item) |> Map.ofList

        let interfaces =
            body.Interfaces |> List.map (fun item -> item.InterfaceId, item) |> Map.ofList

        let importedFunctions =
            body.ImportedFunctions
            |> List.map (fun item -> item.FunctionId, item)
            |> Map.ofList

        let optionCarriers =
            body.AuthenticatedTypes
            |> Map.tryFind OptionType
            |> Option.map (fun optionTemplate ->
                body.TypeApplications
                |> List.filter (fun application -> application.TemplateTypeId = optionTemplate)
                |> List.map (fun application ->
                    match
                        application.Arguments,
                        Map.tryFind application.TypeId types,
                        Map.tryFind application.TypeId body.OptionRoles
                    with
                    | [ payload ], Some { Kind = MirUnion; Cases = cases }, Some roles when
                        roles.TypeId = application.TypeId && cases.Length = 2
                        ->
                        let byId = cases |> List.map (fun case' -> case'.CaseId, case') |> Map.ofList

                        match Map.tryFind roles.NoneCase byId, Map.tryFind roles.SomeCase byId with
                        | Some none, Some some when
                            byId.Count = 2
                            && roles.NoneCase <> roles.SomeCase
                            && none.Fields.IsEmpty
                            && (match some.Fields with
                                | [ field ] -> field.FieldId = roles.SomeField && field.Type = payload
                                | _ -> false)
                            ->
                            application.TypeId,
                            { TypeId = application.TypeId
                              PayloadType = payload
                              NoneCase = roles.NoneCase
                              SomeCase = roles.SomeCase
                              SomeField = roles.SomeField }
                        | _ ->
                            raise (
                                RuntimePlanFailure
                                    $"ABI021 authenticated Option application #{TypeId.value application.TypeId} has an invalid carrier"
                            )
                    | _ ->
                        raise (
                            RuntimePlanFailure
                                $"ABI021 authenticated Option application #{TypeId.value application.TypeId} has an invalid carrier"
                        ))
                |> Map.ofList)
            |> Option.defaultValue Map.empty

        let runtimeHosts =
            body.Functions
            |> List.filter (fun function' -> function'.ConcurrencyPrimitive = Some RuntimeHostEntry)
            |> List.map (fun function' ->
                let invalid detail =
                    raise (
                        RuntimePlanFailure
                            $"ABI020 RuntimeHost function #{FunctionId.value function'.FunctionId} {detail}"
                    )

                if function'.Parameters.Length <> 4 then
                    invalid "does not have the authenticated four-parameter contract"

                let semanticRoles =
                    function'.RuntimeHostRoles
                    |> Option.defaultWith (fun () -> invalid "does not have authenticated semantic roles")

                let configParameter = function'.Parameters[0]
                let bodyParameter = function'.Parameters[1]

                let bodyDischargeParameter =
                    function'.Parameters
                    |> List.filter (fun parameter -> parameter.Role = UsingCapability)
                    |> List.tryExactlyOne
                    |> Option.defaultWith (fun () -> invalid "does not have one body-discharge capability")

                let storageParameter =
                    function'.Parameters
                    |> List.filter (fun parameter -> parameter.Role = StorageDestination)
                    |> List.tryExactlyOne
                    |> Option.defaultWith (fun () -> invalid "does not have one storage destination")

                let localTypes =
                    function'.Blocks
                    |> List.collect _.Instructions
                    |> List.choose (function
                        | MirDeclareLocal(local, _, typeId) -> Some(local, typeId)
                        | _ -> None)
                    |> Map.ofList

                let dischargeLocal, dischargeType =
                    function'.Blocks
                    |> List.collect _.Instructions
                    |> List.choose (function
                        | MirSnapshotLocal(local, { Kind = MirClosedThunk(_, _, _, _, _) })
                        | MirStoreLocal(local, { Kind = MirClosedThunk(_, _, _, _, _) }) ->
                            Map.tryFind local localTypes
                            |> Option.bind (fun typeId ->
                                match Map.tryFind typeId types with
                                | Some { Kind = MirCallable contract } when
                                    contract.ParameterTypes = [ bodyParameter.Type ]
                                    && contract.ParameterModes = [ Take ]
                                    && contract.ResultType = builtins.Unit
                                    && contract.FailureType.IsNone
                                    && contract.Execution = Direct
                                    ->
                                    Some(local, typeId)
                                | _ -> None)
                        | _ -> None)
                    |> List.tryExactlyOne
                    |> Option.defaultWith (fun () ->
                        invalid "does not define one exact rejected-body discharge policy")

                let bodyContract =
                    match Map.tryFind bodyParameter.Type types with
                    | Some { Kind = MirCallable contract } -> contract
                    | _ -> invalid "body parameter is not callable"

                let bodyInvokeBlock, bodySuccessBlock, bodyFailureBlock, bodyPanicBlock =
                    let rec isBodyParameter (value: MirValue) =
                        match value.Kind with
                        | MirLoadLocal local -> local = bodyParameter.LocalId
                        | MirTransfer(_, _, nested)
                        | MirPass(_, _, _, _, nested) -> isBodyParameter nested
                        | _ -> false

                    function'.Blocks
                    |> List.choose (fun block ->
                        match block.Terminator with
                        | Some(MirCallableInvoke(callable, arguments, success, failure, panic)) when
                            callable.Type = bodyParameter.Type
                            && isBodyParameter callable
                            && arguments.Length = bodyContract.ParameterTypes.Length
                            ->
                            Some(block.Id, success, failure, panic)
                        | _ -> None)
                    |> List.tryExactlyOne
                    |> Option.defaultWith (fun () -> invalid "does not contain one exact suspending body invocation")

                let configRepresentationType, configRepresentationField, configFields =
                    match Map.tryFind semanticRoles.ConfigType types with
                    | Some { Kind = MirOpaque representation
                             Fields = [ representationField ] } when
                        semanticRoles.ConfigType = configParameter.Type
                        && representation = semanticRoles.ConfigRepresentationType
                        && representationField.FieldId = semanticRoles.ConfigRepresentationField
                        && representationField.Type = representation
                        ->
                        match Map.tryFind representation types with
                        | Some { Kind = MirStruct; Fields = fields } ->
                            let byId = fields |> List.map (fun field -> field.FieldId, field) |> Map.ofList

                            let fieldRoles =
                                [ WorkerCount, semanticRoles.WorkerCountField
                                  ConfigQueueCapacity, semanticRoles.QueueCapacityField
                                  ConfigFrameCapacity, semanticRoles.FrameCapacityField
                                  ConfigFrameBytes, semanticRoles.FrameBytesField ]

                            match fieldRoles |> List.map snd |> Set.ofList with
                            | ids when
                                fields.Length = 4
                                && byId.Count = 4
                                && ids.Count = 4
                                && fieldRoles
                                   |> List.forall (fun (_, fieldId) ->
                                       Map.tryFind fieldId byId
                                       |> Option.exists (fun field -> field.Type = builtins.USize))
                                ->
                                representation,
                                representationField.FieldId,
                                fieldRoles
                                |> List.map (fun (role, fieldId) -> { Role = role; FieldId = fieldId })
                            | _ -> invalid "config representation does not have the exact runtime field schema"
                        | _ -> invalid "config representation does not have the exact runtime field schema"
                    | _ -> invalid "config parameter does not have the exact opaque representation"

                let runErrorType =
                    function'.FailureType
                    |> Option.defaultWith (fun () -> invalid "does not expose a typed runtime outcome")

                let (runErrorCases, capacityErrorType): RuntimeRunErrorCasePlan list * TypeId =
                    match Map.tryFind runErrorType types, bodyContract.FailureType with
                    | Some { Kind = MirUnion; Cases = cases }, Some bodyFailure when
                        semanticRoles.RunErrorType = runErrorType
                        ->
                        let byId = cases |> List.map (fun case' -> case'.CaseId, case') |> Map.ofList

                        let panicPayloadType =
                            match Map.tryFind semanticRoles.PanicErrorCase byId with
                            | Some { Fields = [ field ] } when representedAsI32 field.Type -> field.Type
                            | _ -> invalid "typed runtime Panic outcome is not represented by i32"

                        let roleCases: (RuntimeRunErrorRole * CaseId * FieldId * TypeId) list =
                            [ StartError,
                              semanticRoles.StartErrorCase,
                              semanticRoles.StartErrorField,
                              builtins.AllocError
                              BodyError, semanticRoles.BodyErrorCase, semanticRoles.BodyErrorField, bodyFailure
                              CapacityError,
                              semanticRoles.CapacityErrorCase,
                              semanticRoles.CapacityErrorField,
                              semanticRoles.CapacityErrorType
                              PanicError, semanticRoles.PanicErrorCase, semanticRoles.PanicErrorField, panicPayloadType ]

                        if
                            cases.Length = 4
                            && byId.Count = 4
                            && (roleCases |> List.map (fun (_, caseId, _, _) -> caseId) |> Set.ofList).Count = 4
                            && roleCases
                               |> List.forall (fun (_, caseId, fieldId, payloadType) ->
                                   Map.tryFind caseId byId
                                   |> Option.exists (fun case' ->
                                       match case'.Fields with
                                       | [ field ] -> field.FieldId = fieldId && field.Type = payloadType
                                       | _ -> false))
                        then
                            roleCases
                            |> List.map (fun (role, caseId, fieldId, payloadType) ->
                                { Role = role
                                  CaseId = caseId
                                  PayloadField = fieldId
                                  PayloadType = payloadType }),
                            semanticRoles.CapacityErrorType
                        else
                            invalid "typed runtime outcome does not have the exact carrier schema"
                    | _ -> invalid "typed runtime outcome does not have the exact carrier schema"

                let bodyErrorCase: RuntimeRunErrorCasePlan =
                    runErrorCases |> List.find (_.Role >> (=) BodyError)

                let blockById =
                    function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

                let storedValues =
                    function'.Blocks
                    |> List.collect _.Instructions
                    |> List.choose (function
                        | MirSnapshotLocal(local, value)
                        | MirStoreLocal(local, value) -> Some(local, value)
                        | _ -> None)
                    |> List.groupBy fst
                    |> List.map (fun (local, values) -> local, values |> List.map snd)
                    |> Map.ofList

                let rec carriesInvokeValue expected visiting (value: MirValue) =
                    match value.Kind with
                    | MirInvokeSuccess source when expected = true -> source = bodyInvokeBlock
                    | MirInvokeFailure source when expected = false -> source = bodyInvokeBlock
                    | MirTransfer(_, _, nested)
                    | MirPass(_, _, _, _, nested)
                    | MirAwait nested -> carriesInvokeValue expected visiting nested
                    | MirLoadLocal local when not (Set.contains local visiting) ->
                        match Map.tryFind local storedValues with
                        | Some values when not values.IsEmpty ->
                            values |> List.forall (carriesInvokeValue expected (Set.add local visiting))
                        | _ -> false
                    | _ -> false

                let rec exactBodyFailure visiting blockId =
                    if Set.contains blockId visiting then
                        false
                    else
                        match Map.tryFind blockId blockById |> Option.bind _.Terminator with
                        | Some(MirFail failed) ->
                            let rec exactFailureValue visiting (value: MirValue) =
                                match value.Kind with
                                | MirSumCase(typeId, caseId, [ payload ]) ->
                                    typeId = runErrorType
                                    && caseId = bodyErrorCase.CaseId
                                    && carriesInvokeValue false Set.empty payload
                                | MirTransfer(_, _, nested)
                                | MirPass(_, _, _, _, nested) -> exactFailureValue visiting nested
                                | MirLoadLocal local when not (Set.contains local visiting) ->
                                    match Map.tryFind local storedValues with
                                    | Some values when not values.IsEmpty ->
                                        values |> List.forall (exactFailureValue (Set.add local visiting))
                                    | _ -> false
                                | _ -> false

                            exactFailureValue Set.empty failed
                        | Some(MirGoto next) -> exactBodyFailure (Set.add blockId visiting) next
                        | _ -> false

                let rec exactBodySuccess visiting blockId =
                    if Set.contains blockId visiting then
                        false
                    else
                        match Map.tryFind blockId blockById |> Option.bind _.Terminator with
                        | Some(MirReturn value) -> carriesInvokeValue true Set.empty value
                        | Some(MirGoto next) -> exactBodySuccess (Set.add blockId visiting) next
                        | _ -> false

                if bodyFailureBlock |> Option.exists (exactBodyFailure Set.empty) |> not then
                    invalid "does not wrap the body failure in the authenticated runtime Body carrier"

                if not (exactBodySuccess Set.empty bodySuccessBlock) then
                    invalid "does not return the authenticated body success value unchanged"

                let capacityErrorCases =
                    match Map.tryFind capacityErrorType types with
                    | Some { Kind = MirEnum; Cases = cases } ->
                        let byId = cases |> List.map (fun case' -> case'.CaseId, case') |> Map.ofList

                        if
                            cases.Length = 2
                            && byId.Count = 2
                            && semanticRoles.FrameSlotsExhaustedCase <> semanticRoles.FrameTooLargeCase
                            && [ semanticRoles.FrameSlotsExhaustedCase; semanticRoles.FrameTooLargeCase ]
                               |> List.forall (fun caseId -> Map.tryFind caseId byId |> Option.exists _.Fields.IsEmpty)
                        then
                            [ { Role = FrameSlotsExhaustedError
                                CaseId = semanticRoles.FrameSlotsExhaustedCase }
                              { Role = FrameTooLargeError
                                CaseId = semanticRoles.FrameTooLargeCase } ]
                        else
                            invalid "capacity outcome does not have the exact carrier schema"
                    | _ -> invalid "capacity outcome does not have the exact carrier schema"

                function'.FunctionId,
                { FunctionId = function'.FunctionId
                  ConfigParameter = configParameter.LocalId
                  BodyParameter = bodyParameter.LocalId
                  BodyDischargeParameter = bodyDischargeParameter.LocalId
                  StorageParameter = storageParameter.LocalId
                  BodyDischargeLocal = dischargeLocal
                  BodyDischargeType = dischargeType
                  BodyCallableType = bodyParameter.Type
                  BodyParameterModes = bodyContract.ParameterModes
                  BodyParameterTypes = bodyContract.ParameterTypes
                  BodyInvokeBlock = bodyInvokeBlock
                  BodySuccessBlock = bodySuccessBlock
                  BodyFailureBlock = bodyFailureBlock
                  BodyPanicBlock = bodyPanicBlock
                  ConfigType = configParameter.Type
                  ConfigRepresentationType = configRepresentationType
                  ConfigRepresentationField = configRepresentationField
                  ConfigFields = configFields
                  RunErrorType = runErrorType
                  RunErrorCases = runErrorCases
                  CapacityErrorType = capacityErrorType
                  CapacityErrorCases = capacityErrorCases
                  Program =
                    runtimeHostProgram
                        function'.FunctionId
                        configParameter.Type
                        bodyParameter.Type
                        dischargeType
                        builtins.Allocator
                        bodyContract.ResultType
                        (bodyContract.FailureType
                         |> Option.defaultWith (fun () -> invalid "body callable does not expose a failure type"))
                        builtins.AllocError
                        (runErrorCases |> List.find (_.Role >> (=) PanicError) |> _.PayloadType)
                        semanticRoles
                        bodyContract.ParameterModes
                        bodyContract.ParameterTypes })
            |> Map.ofList

        let executablePrograms =
            [ yield enqueueProgram.Role, enqueueProgram
              yield allocateFrameProgram.Role, allocateFrameProgram
              yield releaseFrameProgram.Role, releaseFrameProgram
              yield!
                  runtimeHosts
                  |> Map.values
                  |> Seq.map (fun host -> host.Program.Role, host.Program) ]
            |> Map.ofList

        executablePrograms
        |> Map.iter (fun _ program -> validateProgram builtins types exits executablePrograms program |> ignore)

        let execution target =
            Map.tryFind target functions
            |> Option.map _.Execution
            |> Option.orElseWith (fun () ->
                body.ImportedFunctions
                |> List.tryFind (_.FunctionId >> (=) target)
                |> Option.map _.Execution)
            |> Option.defaultValue Direct

        let cancellationLocals (plan: MirCancellationPlan) =
            [ yield!
                  plan.Actions
                  |> List.collect (function
                      | MirDeferredThunk(_, captures) -> captures |> List.map (fun (local, _, _, _) -> local)
                      | MirStaticCleanup(local, _, _)
                      | MirIntrinsicCleanup(local, _, _)
                      | MirCallableCleanup(local, _) -> [ local ]
                      | MirStaticPlaceCleanup(place, _)
                      | MirIntrinsicPlaceCleanup(place, _)
                      | MirCallablePlaceCleanup place -> [ place.Root ])
              yield! plan.Reclaims |> List.map _.Root ]

        let invokeTypes terminator =
            match terminator with
            | MirInvoke(target, _, _, _)
            | MirInvokeFailurePanic(target, _, _, _, _) when execution target = Suspending ->
                let exit = Map.find target exits
                exit.FailureType |> Option.map (fun failure -> exit.SuccessType, failure)
            | MirInvokeNoPanic(target, _, _)
            | MirInvokePanic(target, _, _, _) when execution target = Suspending ->
                let result = (Map.find target exits).SuccessType
                Some(result, result)
            | MirCallableInvoke(callable, _, _, failure, _) ->
                match Map.tryFind callable.Type types with
                | Some { Kind = MirCallable contract } when contract.Execution = Suspending ->
                    match failure, contract.FailureType with
                    | Some _, Some failed -> Some(contract.ResultType, failed)
                    | None, None -> Some(contract.ResultType, contract.ResultType)
                    | _ -> None
                | _ -> None
            | MirInterfaceInvoke(_, interfaceId, slot, _, _, _, _)
            | MirInterfaceInvokeFailurePanic(_, interfaceId, slot, _, _, _, _, _) ->
                interfaces[interfaceId].Methods
                |> List.tryFind (fun method' -> method'.FunctionId = slot && method'.Execution = Suspending)
                |> Option.bind (fun method' ->
                    method'.FailureType |> Option.map (fun failure -> method'.ResultType, failure))
            | MirInterfaceInvokeNoPanic(_, interfaceId, slot, _, _, _)
            | MirInterfaceInvokePanic(_, interfaceId, slot, _, _, _, _) ->
                interfaces[interfaceId].Methods
                |> List.tryFind (fun method' -> method'.FunctionId = slot && method'.Execution = Suspending)
                |> Option.map (fun method' -> method'.ResultType, method'.ResultType)
            | _ -> None

        let semanticTypeIdentities = System.Collections.Generic.Dictionary<TypeId, string>()
        let mutable semanticTypeNodes = 0

        let rec stableSemanticTypeIdentity depth visiting typeId =
            if depth > 256 then
                raise (RuntimePlanFailure "ABI022 async ABI type identity exceeds the bounded depth")
            elif semanticTypeIdentities.ContainsKey typeId then
                semanticTypeIdentities[typeId]
            else
                let builtin =
                    BuiltinTypeIdentity.all
                    |> List.tryPick (fun (identity, _) ->
                        if BuiltinTypes.id builtins identity = typeId then
                            Some("builtin:" + BuiltinTypeIdentity.name identity)
                        else
                            None)
                    |> Option.orElseWith (fun () ->
                        Map.tryFind typeId fixedArrays
                        |> Option.map (fun array ->
                            let size, alignment = valueLayout typeId

                            let element =
                                stableSemanticTypeIdentity (depth + 1) (Set.add typeId visiting) array.ElementTypeId

                            "fixed-array:" + digest $"{array.Length}:{size}/{alignment}:{element}"))

                match builtin with
                | Some identity -> identity
                | None ->
                    semanticTypeNodes <- semanticTypeNodes + 1

                    if semanticTypeNodes > 4096 then
                        raise (RuntimePlanFailure "ABI022 async ABI type identity exceeds the bounded node count")

                    let definition = Map.find typeId types
                    let size, alignment = valueLayout typeId
                    let name = $"{definition.Name.Length}:{definition.Name}"

                    if Set.contains typeId visiting then
                        $"recursive:{name}:{size}/{alignment}"
                    else
                        let visiting = Set.add typeId visiting
                        let nested = stableSemanticTypeIdentity (depth + 1) visiting

                        let kind =
                            match definition.Kind with
                            | MirStruct -> "struct"
                            | MirViewStruct -> "view-struct"
                            | MirEnum -> "enum"
                            | MirFlagsEnum -> "flags"
                            | MirUnion -> "union"
                            | MirTuple elements -> "tuple:" + (elements |> List.map nested |> String.concat ",")
                            | MirOpaque representation -> "opaque:" + nested representation
                            | MirErasedInterface _ -> "erased-interface"
                            | MirBox payload -> "box:" + nested payload
                            | MirView payload -> "view:" + nested payload
                            | MirMutView payload -> "mut-view:" + nested payload
                            | MirSpan payload -> "span:" + nested payload
                            | MirMutableSpan payload -> "mutable-span:" + nested payload
                            | MirList payload -> "list:" + nested payload
                            | MirSmallList(payload, storage, capacity) ->
                                $"small-list:{nested payload}:{nested storage}:{capacity}"
                            | MirSmallListIterator owner -> "small-list-iterator:" + nested owner
                            | MirOwnedArray payload -> "owned-array:" + nested payload
                            | MirShared payload -> "shared:" + nested payload
                            | MirWeak payload -> "weak:" + nested payload
                            | MirAtomic payload -> "atomic:" + nested payload
                            | MirRawPointer(pointerKind, payload) -> $"raw:{pointerKind}:{nested payload}"
                            | MirCFunctionPointer(convention, parameters, result) ->
                                let parameters = parameters |> List.map nested |> String.concat ","
                                $"c-function:{convention}:{parameters}->{nested result}"
                            | MirCallable contract ->
                                let failure = contract.FailureType |> Option.map nested |> Option.defaultValue "-"
                                let parameters = contract.ParameterTypes |> List.map nested |> String.concat ","

                                $"callable:{contract.Invocation}:{contract.Execution}:{contract.ParameterModes}:{parameters}->{nested contract.ResultType}:{failure}"

                        let fields =
                            definition.Fields
                            |> List.map (fun field -> $"{field.Name.Length}:{field.Name}:{nested field.Type}")
                            |> String.concat ","

                        let cases =
                            definition.Cases
                            |> List.map (fun case' ->
                                let fields =
                                    case'.Fields
                                    |> List.map (fun field -> $"{field.Name.Length}:{field.Name}:{nested field.Type}")
                                    |> String.concat ","

                                $"{case'.Name.Length}:{case'.Name}({fields})")
                            |> String.concat ","

                        let descriptor = $"{name}:{kind}:{size}/{alignment}:fields[{fields}]:cases[{cases}]"

                        if descriptor.Length > 1048576 then
                            raise (RuntimePlanFailure "ABI022 async ABI type identity exceeds the bounded output size")

                        let identity = "type:" + digest descriptor
                        semanticTypeIdentities[typeId] <- identity
                        identity

        let planFunction (function': MirFunction) =
            let awaits = function'.Frame |> Option.map _.AwaitPoints |> Option.defaultValue []

            let frameClosureStores = awaits |> List.collect _.FrameClosureStores |> Set.ofList

            let retained =
                [ yield! function'.Parameters |> List.map _.LocalId
                  for point in awaits do
                      yield! point.LiveLocals
                      yield! point.PendingLiveLocals
                      yield! cancellationLocals point.Cancellation

                      yield!
                          point.InvokeCancellation
                          |> Option.map cancellationLocals
                          |> Option.defaultValue [] ]
                |> Set.ofList

            let localTypes =
                [ yield!
                      function'.Parameters
                      |> List.map (fun parameter ->
                          parameter.LocalId,
                          if parameter.Mode = Change then
                              RuntimePointer
                          else
                              RuntimeValue parameter.Type)
                  yield!
                      function'.Blocks
                      |> List.collect _.Instructions
                      |> List.choose (function
                          | MirDeclareLocal(local, _, typeId) when retained.Contains local ->
                              Some(local, RuntimeValue typeId)
                          | _ -> None) ]
                |> List.distinctBy fst

            let closureTypes =
                function'.Blocks
                |> List.collect (fun block ->
                    block.Instructions
                    |> List.indexed
                    |> List.map (fun (index, instruction) -> block.Id, index, instruction))
                |> List.choose (fun (block, index, instruction) ->
                    match instruction with
                    | MirSnapshotLocal(local, { Kind = MirClosedThunk(_, captures, _, _, _) })
                    | MirStoreLocal(local, { Kind = MirClosedThunk(_, captures, _, _, _) }) when
                        Set.contains (block, index) frameClosureStores
                        ->
                        let physicalType =
                            captures
                            |> List.map (fun (_, capture) ->
                                match capture.Kind with
                                | MirPass(_, (Look | Change), _, _, _) -> RuntimePointer
                                | MirPass _ -> RuntimeValue capture.Type
                                | _ -> invalidOp "verified closure capture lacks a passing mode")
                            |> RuntimeStruct

                        let _, alignment = physicalLayout physicalType
                        Some(block, index, physicalType, alignment)
                    | _ -> None)

            let resultTypes =
                function'.Blocks
                |> List.choose (fun block -> block.Terminator |> Option.bind invokeTypes)
                |> List.collect (fun (success, failure) -> [ success; failure ])
                |> List.distinct

            // The frame flattens the header fields; its first payload starts after the
            // last field, not after the standalone header struct's trailing padding.
            let mutable offset =
                headerFields |> List.last |> (fun field -> checkedAdd field.Offset field.Size)

            let mutable maximumAlignment = headerAlignment
            let planned = ResizeArray<AsyncFrameField>()

            let add role physicalType forcedAlignment =
                let size, naturalAlignment = physicalLayout physicalType
                let alignment = max naturalAlignment forcedAlignment
                offset <- alignUp offset alignment

                planned.Add
                    { Role = role
                      Field =
                        { Index = uint32 (header.Length + planned.Count)
                          Offset = offset
                          Size = size
                          Alignment = alignment
                          Type = physicalType } }

                offset <- checkedAdd offset size
                maximumAlignment <- max maximumAlignment alignment

            localTypes
            |> List.iter (fun (local, physicalType) -> add (RetainedLocal local) physicalType 1)

            closureTypes
            |> List.iter (fun (block, index, physicalType, alignment) ->
                add (ClosureEnvironment(block, index)) physicalType alignment)

            if not resultTypes.IsEmpty then
                let size = resultTypes |> List.map (valueLayout >> fst) |> List.max
                let physicalType = RuntimeOverlay(size, resultTypes |> List.map RuntimeValue)
                let _, alignment = physicalLayout physicalType
                add ResultArea physicalType alignment

            let resultSlots =
                if resultTypes.IsEmpty then
                    []
                else
                    let fieldIndex = planned |> Seq.find (_.Role >> (=) ResultArea) |> _.Field.Index

                    function'.Blocks
                    |> List.choose (fun block ->
                        block.Terminator |> Option.bind invokeTypes |> Option.map (fun _ -> block.Id))
                    |> List.map (fun block ->
                        { Block = block
                          FieldIndex = fieldIndex })

            let frameSize = alignUp offset maximumAlignment

            if maximumAlignment > frameAlignment then
                Error
                    $"ABI018 suspending frame for function #{FunctionId.value function'.FunctionId} requires unsupported alignment {maximumAlignment}"
            else
                let states =
                    [ if function'.CompilerPrimitive = Some SuspendExecution then
                          yield
                              { Role = PrimitiveInitialState
                                Encoding = 0 }
                      for index, block in
                          function'.Blocks
                          |> List.sortBy (fun block -> BlockId.value block.Id)
                          |> List.indexed do
                          yield
                              { Role = LogicalState block.Id
                                Encoding = int32 (index + 1) } ]

                let entryAbi =
                    function'.Parameters
                    |> List.map (fun parameter ->
                        if parameter.Mode = Change then
                            RuntimePointer
                        else
                            RuntimeValue parameter.Type)
                    |> entryAbi

                let rec physicalIdentity physicalType =
                    match physicalType with
                    | RuntimeVoid -> "void"
                    | RuntimeBool -> "bool"
                    | RuntimeByte -> "byte"
                    | RuntimeI32 -> "i32"
                    | RuntimeI64 -> "i64"
                    | RuntimePointer -> "pointer"
                    | RuntimeBytes size -> $"bytes:{size}"
                    | RuntimeValue typeId -> "value:" + stableSemanticTypeIdentity 0 Set.empty typeId
                    | RuntimeFunctionExit functionId ->
                        let exit = Map.find functionId exits

                        let failureIdentity =
                            exit.FailureType
                            |> Option.map (stableSemanticTypeIdentity 0 Set.empty)
                            |> Option.defaultValue "-"

                        $"exit:{stableSemanticTypeIdentity 0 Set.empty exit.SuccessType}:{failureIdentity}:{exit.TagBits}:{exit.SuccessTag}:{exit.FailureTag}:{exit.PanicTag}"
                    | RuntimeStruct fields ->
                        fields
                        |> List.map physicalIdentity
                        |> String.concat ","
                        |> fun value -> $"struct({value})"
                    | RuntimeOverlay(size, alternatives) ->
                        alternatives
                        |> List.map physicalIdentity
                        |> List.sort
                        |> String.concat ","
                        |> fun value -> $"overlay({size};{value})"

                let frameRoleIdentity =
                    function
                    | RetainedLocal _ -> "retained"
                    | ClosureEnvironment _ -> "closure-environment"
                    | ResultArea -> "result"

                let cancellationTransitions =
                    awaits
                    |> List.map (fun point ->
                        let doubled = checkedAdd point.Point point.Point

                        { SuspensionPoint = point.Point
                          RequestedEncoding = int32 (checkedAdd doubled 1)
                          DrainingEncoding = int32 (checkedAdd doubled 2)
                          CleanupCount = point.Cancellation.Actions.Length + point.Cancellation.Reclaims.Length
                          CancelsActiveChild = true
                          DrainsActiveChild = true })

                let descriptor =
                    [ schemaVersion
                      compilerCohort
                      target.Triple
                      target.DataLayout
                      target.LinkerKind
                      $"pool-alignment:{frameAlignment}"
                      $"allocation:{allocation.FrameBaseAlignment}:{allocation.AlignmentSlack}"
                      $"policy:{schedulerPolicy.Workers}:{schedulerPolicy.FramePool}:{schedulerPolicy.ReadyQueue}:{schedulerPolicy.PendingTerminal}:{schedulerPolicy.CapacityTerminal}:{schedulerPolicy.FrameSlotsExhausted}:{schedulerPolicy.FrameTooLarge}:{schedulerPolicy.TrapOnStall}"
                      $"free-link:{physicalIdentity freeLink.Type}:{freeLink.Offset}:{freeLink.Size}:{freeLink.Alignment}"
                      scheduler
                      |> List.map (fun field ->
                          $"{field.Role}:{physicalIdentity field.Field.Type}:{field.Field.Index}:{field.Field.Offset}:{field.Field.Size}:{field.Field.Alignment}")
                      |> String.concat ","
                      $"ready-entry:{physicalIdentity RuntimeI64}:0:8:8"
                      $"enqueue-program:{enqueueProgram.ProgramBlocks}"
                      $"allocate-program:{allocateFrameProgram.ProgramBlocks}"
                      $"release-program:{releaseFrameProgram.ProgramBlocks}"
                      string frameSize
                      string maximumAlignment
                      header
                      |> List.map (fun field ->
                          $"{field.Role}:{physicalIdentity field.Field.Type}:{field.Field.Index}:{field.Field.Offset}:{field.Field.Size}:{field.Field.Alignment}")
                      |> String.concat ","
                      planned
                      |> Seq.map (fun field ->
                          $"{frameRoleIdentity field.Role}:{physicalIdentity field.Field.Type}:{field.Field.Index}:{field.Field.Offset}:{field.Field.Size}:{field.Field.Alignment}")
                      |> String.concat ","
                      states
                      |> List.map (fun state -> $"{state.Role}:{state.Encoding}")
                      |> String.concat ","
                      cancellationTransitions
                      |> List.mapi (fun index transition ->
                          $"{index}:{transition.RequestedEncoding}:{transition.DrainingEncoding}:{transition.CleanupCount}:{transition.CancelsActiveChild}:{transition.DrainsActiveChild}")
                      |> String.concat ","
                      "entry:"
                      + (entryAbi.InitializerParameters |> List.map physicalIdentity |> String.concat ",")
                      + $"->{physicalIdentity entryAbi.InitializerResult}:{entryAbi.InitializerQueryMode}:{entryAbi.CallingConvention}:{entryAbi.Linkage}"
                      "resume:"
                      + (entryAbi.ResumeParameters |> List.map physicalIdentity |> String.concat ",")
                      + $"->{physicalIdentity entryAbi.ResumeResult}"
                      "cancel:"
                      + (entryAbi.CancelParameters |> List.map physicalIdentity |> String.concat ",")
                      + $"->{physicalIdentity entryAbi.CancelResult}"
                      $"terminal:success={completion.Success},failure={completion.Failure},panic={completion.Panic}"
                      "cancellation:cancel-child=true,drain-child=true" ]
                    |> String.concat "|"

                Ok(
                    function'.FunctionId,
                    { FunctionId = function'.FunctionId
                      FrameSize = frameSize
                      FrameAlignment = maximumAlignment
                      Fields = planned |> Seq.toList
                      ResultSlots = resultSlots
                      States = states
                      SuspensionPoints = awaits |> List.map _.Point |> List.sort
                      SuspensionEdges =
                        awaits
                        |> List.choose (fun point ->
                            point.InvokeBlockId
                            |> Option.map (fun invoke ->
                                { InvokeBlock = invoke
                                  SuspensionPoint = point.Point }))
                        |> List.sortBy (fun edge -> BlockId.value edge.InvokeBlock)
                      CancellationCleanupCounts =
                        awaits
                        |> List.map (fun point ->
                            point.Point, point.Cancellation.Actions.Length + point.Cancellation.Reclaims.Length)
                      Completion = completion
                      Cancellation =
                        { States = awaits |> List.map _.Point |> List.sort
                          CleanupCounts =
                            awaits
                            |> List.map (fun point ->
                                point.Point, point.Cancellation.Actions.Length + point.Cancellation.Reclaims.Length)
                          Transitions = cancellationTransitions
                          CancelsActiveChild = true
                          DrainsActiveChild = true }
                      EntryAbi = entryAbi
                      AsyncAbiDigest = digest descriptor }
                )

        body.Functions
        |> List.filter (_.Execution >> (=) Suspending)
        |> List.fold
            (fun state function' ->
                state
                |> Result.bind (fun plans ->
                    planFunction function' |> Result.map (fun (id, plan) -> Map.add id plan plans)))
            (Ok Map.empty)
        |> Result.map (fun asyncFunctions ->
            let stableType = stableSemanticTypeIdentity 0 Set.empty

            let typeOrdinal typeId fieldId =
                Map.find typeId types |> _.Fields |> List.findIndex (_.FieldId >> (=) fieldId)

            let caseOrdinal typeId caseId =
                Map.find typeId types |> _.Cases |> List.findIndex (_.CaseId >> (=) caseId)

            let caseFieldOrdinal typeId caseId fieldId =
                Map.find typeId types
                |> _.Cases
                |> List.find (_.CaseId >> (=) caseId)
                |> _.Fields
                |> List.findIndex (_.FieldId >> (=) fieldId)

            let normalizedHost (host: RuntimeHostFunctionPlan) =
                let rec semanticTypes =
                    function
                    | RuntimeValue typeId -> [ typeId ]
                    | RuntimeStruct fields
                    | RuntimeOverlay(_, fields) -> fields |> List.collect semanticTypes
                    | _ -> []

                let locationTypes location = semanticTypes location.PhysicalType

                let operationTypes =
                    function
                    | ProgramInput(_, _, type')
                    | ZeroValue(_, type')
                    | LoadIndirect(_, _, type') -> semanticTypes type'
                    | ConstantSemanticI32(_, typeId, _) -> [ typeId ]
                    | Load(_, location)
                    | Store(location, _)
                    | AddressOf(_, location) -> locationTypes location
                    | ConstructCase(_, typeId, _, _) -> [ typeId ]
                    | _ -> []

                let programTypes =
                    [ yield! host.Program.Inputs |> List.collect (snd >> semanticTypes)
                      yield! semanticTypes host.Program.Result
                      yield!
                          host.Program.ProgramBlocks
                          |> List.collect (fun block -> block.Operations |> List.collect operationTypes) ]

                let typeIds =
                    [ yield host.ConfigType
                      yield host.ConfigRepresentationType
                      yield host.RunErrorType
                      yield host.CapacityErrorType
                      yield host.BodyDischargeType
                      yield host.BodyCallableType
                      yield! host.BodyParameterTypes
                      yield! host.RunErrorCases |> List.map _.PayloadType
                      yield! programTypes
                      match (Map.find host.BodyCallableType types).Kind with
                      | MirCallable contract ->
                          yield contract.ResultType
                          yield! contract.FailureType |> Option.toList
                      | _ -> () ]
                    |> List.distinct
                    |> List.sortBy stableType
                    |> List.mapi (fun index typeId -> typeId, TypeId.create index)
                    |> Map.ofList

                let normalizedType typeId =
                    Map.tryFind typeId typeIds
                    |> Option.defaultWith (fun () ->
                        raise (RuntimePlanFailure "ABI025 host program contains an unplanned semantic type"))

                let normalizedCase typeId caseId =
                    if typeId = host.RunErrorType then
                        CaseId.create (caseOrdinal typeId caseId)
                    elif typeId = host.CapacityErrorType then
                        CaseId.create (caseOrdinal typeId caseId)
                    else
                        CaseId.create 0

                let rec physical =
                    function
                    | RuntimeValue typeId -> RuntimeValue(normalizedType typeId)
                    | RuntimeFunctionExit _ -> RuntimeFunctionExit(FunctionId.create 0)
                    | RuntimeStruct fields -> RuntimeStruct(List.map physical fields)
                    | RuntimeOverlay(size, alternatives) -> RuntimeOverlay(size, List.map physical alternatives)
                    | other -> other

                let role =
                    function
                    | HostRunProgram _ -> HostRunProgram(FunctionId.create 0)
                    | other -> other

                let location location =
                    { location with
                        PhysicalType = physical location.PhysicalType }

                let operation =
                    function
                    | ProgramInput(value, input, type') -> ProgramInput(value, input, physical type')
                    | ConstantSemanticI32(value, typeId, constant) ->
                        ConstantSemanticI32(value, normalizedType typeId, constant)
                    | ZeroValue(value, type') -> ZeroValue(value, physical type')
                    | Load(value, address) -> Load(value, location address)
                    | LoadIndirect(value, address, type') -> LoadIndirect(value, address, physical type')
                    | Store(address, value) -> Store(location address, value)
                    | CallRuntimeProgram(result, target, arguments) ->
                        CallRuntimeProgram(result, role target, arguments)
                    | ConstructCase(result, typeId, caseId, arguments) ->
                        ConstructCase(result, normalizedType typeId, normalizedCase typeId caseId, arguments)
                    | ConstructFunctionExit(result, _, exit, value) ->
                        ConstructFunctionExit(result, FunctionId.create 0, exit, value)
                    | other -> other

                let program =
                    { host.Program with
                        Role = HostRunProgram(FunctionId.create 0)
                        Inputs = host.Program.Inputs |> List.map (fun (input, type') -> input, physical type')
                        Result = physical host.Program.Result
                        ProgramBlocks =
                            host.Program.ProgramBlocks
                            |> List.map (fun block ->
                                { block with
                                    Operations = List.map operation block.Operations }) }

                [ "host-run"
                  stableType host.ConfigType
                  $"config-representation:{stableType host.ConfigRepresentationType}:{typeOrdinal host.ConfigType host.ConfigRepresentationField}"
                  host.ConfigFields
                  |> List.sortBy _.Role
                  |> List.map (fun field -> $"{field.Role}:{typeOrdinal host.ConfigRepresentationType field.FieldId}")
                  |> String.concat ","
                  $"run-error:{stableType host.RunErrorType}"
                  host.RunErrorCases
                  |> List.sortBy _.Role
                  |> List.map (fun case' ->
                      $"{case'.Role}:{caseOrdinal host.RunErrorType case'.CaseId}:{caseFieldOrdinal host.RunErrorType case'.CaseId case'.PayloadField}:{stableType case'.PayloadType}")
                  |> String.concat ","
                  $"capacity-error:{stableType host.CapacityErrorType}"
                  host.CapacityErrorCases
                  |> List.sortBy _.Role
                  |> List.map (fun case' -> $"{case'.Role}:{caseOrdinal host.CapacityErrorType case'.CaseId}")
                  |> String.concat ","
                  host.BodyParameterModes |> List.map string |> String.concat ","
                  host.BodyParameterTypes |> List.map stableType |> String.concat ","
                  string program ]
                |> String.concat "|"

            let asyncAbiDigest =
                [ schemaVersion
                  compilerCohort
                  target.Triple
                  target.DataLayout
                  target.LinkerKind
                  string enqueueProgram
                  string allocateFrameProgram
                  string releaseFrameProgram
                  runtimeHosts
                  |> Map.values
                  |> Seq.map normalizedHost
                  |> Seq.sort
                  |> String.concat "|"
                  asyncFunctions
                  |> Map.values
                  |> Seq.map _.AsyncAbiDigest
                  |> Seq.sort
                  |> String.concat "|" ]
                |> String.concat "|"
                |> digest

            let result: RuntimePrimitivePlan =
                { SchemaVersion = schemaVersion
                  CompilerCohort = compilerCohort
                  TargetIdentity = target
                  TargetLayoutIdentity = digest ($"{target.Triple}|{target.DataLayout}|{target.LinkerKind}")
                  AsyncAbiDigest = asyncAbiDigest
                  AsyncAbiSymbol = "__buk_async_abi_" + asyncAbiDigest
                  FrameAlignment = frameAlignment
                  Allocation = allocation
                  Completion = completion
                  Policy = schedulerPolicy
                  EnqueueProgram = enqueueProgram
                  AllocateFrameProgram = allocateFrameProgram
                  ReleaseFrameProgram = releaseFrameProgram
                  Header = header
                  FreeLink = freeLink
                  Scheduler = scheduler
                  ReadyQueueEntry =
                    { Index = 0u
                      Offset = 0
                      Size = 8
                      Alignment = 8
                      Type = RuntimeI64 }
                  OptionCarriers = optionCarriers
                  RuntimeHosts = runtimeHosts
                  AsyncFunctions = asyncFunctions }

            result)

    let plan target layout abi mir =
        try
            planUnchecked target layout abi mir
        with RuntimePlanFailure message ->
            Error message

    let verify target layout abi mir plan' = plan target layout abi mir = Ok plan'
