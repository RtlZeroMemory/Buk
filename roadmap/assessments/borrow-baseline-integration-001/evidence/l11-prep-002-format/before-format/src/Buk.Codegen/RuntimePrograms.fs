// What this file is:
// RuntimePrograms owns executable runtime program construction.
// What it does:
// Builds immutable enqueue, frame allocation/release and host-entry programs in
// the existing RuntimeProgram algebra, without layout recovery or LLVM calls.
// Why and how:
// Static helper programs retain their single construction lifetime. Host programs
// allocate value IDs within one program and receive exact carrier identities plus
// allocation, completion and scheduler policy from the later physical planner.
namespace Buk.Codegen

open Buk.Base
open Buk.Semantics

[<RequireQualifiedAccess>]
module internal RuntimePrograms =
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

    let enqueueProgram =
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

    let allocateFrameProgram =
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

    let releaseFrameProgram =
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

    // These fixed immutable programs have the same lifetime as their ABI text.
    // Keep the exact existing representation; blocks are demanded only for async functions.
    let enqueueText = lazy (string enqueueProgram)
    let allocateFrameText = lazy (string allocateFrameProgram)
    let releaseFrameText = lazy (string releaseFrameProgram)
    let enqueueBlocksText = lazy (string enqueueProgram.ProgramBlocks)
    let allocateFrameBlocksText = lazy (string allocateFrameProgram.ProgramBlocks)
    let releaseFrameBlocksText = lazy (string releaseFrameProgram.ProgramBlocks)

    let runtimeHostProgram
        (allocation: RuntimeAllocationPlan)
        (completion: AsyncCompletionPlan)
        (schedulerPolicy: RuntimeSchedulerPolicy)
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
        (argumentTypes: RuntimePhysicalType list)
        =
        let mutable nextValue = 0

        let next () =
            let value = valueId nextValue
            nextValue <- nextValue + 1
            value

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

        let one64, nextHead, wrappedHead, nextCount, _ =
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
