namespace Buk.Tests

open System
open System.Collections.Generic
open System.IO
open System.Text.RegularExpressions
open Buk.Base
open Buk.Compiler
open Buk.Codegen
open Buk.Mir
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Category", "Async")>]
[<Trait("Slice", "runtime")>]
type AsyncExecutionTests() =
    [<Fact>]
    member _.``fixed runtime ABI text remains exact across cultures``() =
        let original = Globalization.CultureInfo.CurrentCulture

        try
            let ready =
                Helpers.codegenReadySource "module Main; export func Main(): i32 { return 42; }"

            for name in [ ""; "fr-FR"; "ar-SA" ] do
                Globalization.CultureInfo.CurrentCulture <- Globalization.CultureInfo.GetCultureInfo name
                let runtime = Abi.plan Helpers.target ready |> Helpers.get |> _.Runtime
                Assert.Empty runtime.RuntimeHosts
                Assert.Empty runtime.AsyncFunctions

                let expected =
                    [ runtime.SchemaVersion
                      runtime.CompilerCohort
                      Helpers.target.Triple
                      Helpers.target.DataLayout
                      Helpers.target.LinkerKind
                      string runtime.EnqueueProgram
                      string runtime.AllocateFrameProgram
                      string runtime.ReleaseFrameProgram
                      ""
                      "" ]
                    |> String.concat "|"
                    |> ContentHash.ofString
                    |> ContentHash.value

                Assert.Equal(expected, runtime.AsyncAbiDigest)
        finally
            Globalization.CultureInfo.CurrentCulture <- original

    [<Fact>]
    member _.``Async ABI identity excludes process-local function IDs``() =
        let plan source =
            Helpers.codegenReadySource source
            |> Abi.plan Helpers.target
            |> Helpers.get
            |> _.Runtime

        let withoutPrefix =
            plan
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Pause(waiter: erased Waiter): i32 { let live = 1; return live + await waiter.Wait(); } export func Main(): i32 { return 42; }"

        let withPrefix =
            plan
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Prefix(): i32 { return 0; } func Pause(waiter: erased Waiter): i32 { let live = 1; return live + await waiter.Wait(); } export func Main(): i32 { return 42; }"

        Assert.NotEqual(
            withoutPrefix.AsyncFunctions.Keys |> Seq.exactlyOne,
            withPrefix.AsyncFunctions.Keys |> Seq.exactlyOne
        )

        Assert.Equal(withoutPrefix.AsyncAbiDigest, withPrefix.AsyncAbiDigest)
        Assert.Equal(withoutPrefix.AsyncAbiSymbol, withPrefix.AsyncAbiSymbol)

    [<Fact; HostileTestId("ASYNC-RUNTIME-PLAN-MUTATION")>]
    member _.``RuntimePlan authenticates physical async ABI and rejects field mutations``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Pause(waiter: erased Waiter): i32 { let live = 1; return live + await waiter.Wait(); } export func Main(): i32 { return 42; }"

        let unit = Abi.plan Helpers.target ready |> Helpers.get
        Assert.True(RuntimePlan.verify Helpers.target unit.Layout unit.Abi ready unit.Runtime)
        Assert.Single unit.Runtime.AsyncFunctions |> ignore
        Assert.Equal(16, unit.Runtime.FrameAlignment)

        Assert.All(
            unit.Runtime.AsyncFunctions.Values,
            fun plan -> Assert.InRange(plan.FrameAlignment, 1, unit.Runtime.FrameAlignment)
        )

        Assert.Equal(SingleWorkerNonReentrant, unit.Runtime.Policy.Workers)
        Assert.Equal(IntrusiveFreeList, unit.Runtime.Policy.FramePool)
        Assert.Equal(BoundedFifo, unit.Runtime.Policy.ReadyQueue)

        let stale =
            { unit.Runtime with
                CompilerCohort = unit.Runtime.CompilerCohort + "-stale" }

        Assert.False(RuntimePlan.verify Helpers.target unit.Layout unit.Abi ready stale)

        Assert.False(
            RuntimePlan.verify
                Helpers.target
                unit.Layout
                unit.Abi
                ready
                { unit.Runtime with
                    FrameAlignment = unit.Runtime.FrameAlignment / 2 }
        )

        let functionId, plan = unit.Runtime.AsyncFunctions |> Map.toList |> List.exactlyOne
        let field = plan.Fields.Head
        let resultSlot = Assert.Single(plan.ResultSlots)

        Assert.Contains(
            plan.Fields,
            fun field ->
                field.Role = ResultArea
                && (match field.Field.Type with
                    | RuntimeOverlay(_, alternatives) -> alternatives.Length = 1
                    | _ -> false)
        )

        let malformed =
            { unit.Runtime with
                AsyncFunctions =
                    Map.add
                        functionId
                        { plan with
                            Fields =
                                { field with
                                    Field =
                                        { field.Field with
                                            Offset = field.Field.Offset + 1 } }
                                :: plan.Fields.Tail }
                        unit.Runtime.AsyncFunctions }

        Assert.False(RuntimePlan.verify Helpers.target unit.Layout unit.Abi ready malformed)

        let schedulerField = unit.Runtime.Scheduler.Head
        let cancellationTransition = plan.Cancellation.Transitions.Head
        let suspensionEdge = plan.SuspensionEdges.Head
        let allocateEntry = unit.Runtime.AllocateFrameProgram.ProgramBlocks.Head

        let mutatedPlans =
            [ { unit.Runtime with
                  Allocation =
                      { unit.Runtime.Allocation with
                          FrameBaseAlignment = unit.Runtime.Allocation.FrameBaseAlignment / 2 } }
              { unit.Runtime with
                  Allocation =
                      { unit.Runtime.Allocation with
                          AlignmentSlack = unit.Runtime.Allocation.AlignmentSlack - 1 } }
              { unit.Runtime with
                  FreeLink =
                      { unit.Runtime.FreeLink with
                          Type = RuntimeByte } }
              { unit.Runtime with
                  ReadyQueueEntry =
                      { unit.Runtime.ReadyQueueEntry with
                          Size = unit.Runtime.ReadyQueueEntry.Size / 2 } }
              { unit.Runtime with
                  Scheduler =
                      { schedulerField with
                          Role = QueueCount }
                      :: unit.Runtime.Scheduler.Tail }
              { unit.Runtime with
                  Policy =
                      { unit.Runtime.Policy with
                          PendingTerminal = unit.Runtime.Completion.Success } }
              { unit.Runtime with
                  EnqueueProgram =
                      { unit.Runtime.EnqueueProgram with
                          ProgramBlocks = unit.Runtime.EnqueueProgram.ProgramBlocks.Tail } }
              { unit.Runtime with
                  AllocateFrameProgram =
                      { unit.Runtime.AllocateFrameProgram with
                          ProgramBlocks =
                              { allocateEntry with Terminator = Trap }
                              :: unit.Runtime.AllocateFrameProgram.ProgramBlocks.Tail } }
              { unit.Runtime with
                  Completion =
                      { unit.Runtime.Completion with
                          Failure = unit.Runtime.Completion.Panic } }
              { unit.Runtime with
                  Header =
                      { unit.Runtime.Header.Head with
                          Field =
                              { unit.Runtime.Header.Head.Field with
                                  Offset = unit.Runtime.Header.Head.Field.Offset + 1 } }
                      :: unit.Runtime.Header.Tail }
              { unit.Runtime with
                  AsyncFunctions =
                      Map.add
                          functionId
                          { plan with
                              FrameAlignment = plan.FrameAlignment * 2 }
                          unit.Runtime.AsyncFunctions }
              { unit.Runtime with
                  AsyncFunctions =
                      Map.add
                          functionId
                          { plan with
                              Fields = { field with Role = ResultArea } :: plan.Fields.Tail }
                          unit.Runtime.AsyncFunctions }
              { unit.Runtime with
                  AsyncFunctions =
                      Map.add
                          functionId
                          { plan with
                              ResultSlots =
                                  [ { resultSlot with
                                        FieldIndex = resultSlot.FieldIndex + 1u } ] }
                          unit.Runtime.AsyncFunctions }
              { unit.Runtime with
                  AsyncFunctions =
                      Map.add
                          functionId
                          { plan with
                              States =
                                  { plan.States.Head with
                                      Encoding = plan.States.Head.Encoding + 1 }
                                  :: plan.States.Tail }
                          unit.Runtime.AsyncFunctions }
              { unit.Runtime with
                  AsyncFunctions =
                      Map.add
                          functionId
                          { plan with
                              SuspensionEdges =
                                  { suspensionEdge with
                                      SuspensionPoint = suspensionEdge.SuspensionPoint + 1 }
                                  :: plan.SuspensionEdges.Tail }
                          unit.Runtime.AsyncFunctions }
              { unit.Runtime with
                  AsyncFunctions =
                      Map.add
                          functionId
                          { plan with
                              Cancellation =
                                  { plan.Cancellation with
                                      DrainsActiveChild = false } }
                          unit.Runtime.AsyncFunctions }
              { unit.Runtime with
                  AsyncFunctions =
                      Map.add
                          functionId
                          { plan with
                              Cancellation =
                                  { plan.Cancellation with
                                      Transitions =
                                          { cancellationTransition with
                                              RequestedEncoding = cancellationTransition.RequestedEncoding + 1 }
                                          :: plan.Cancellation.Transitions.Tail } }
                          unit.Runtime.AsyncFunctions }
              { unit.Runtime with
                  AsyncFunctions =
                      Map.add
                          functionId
                          { plan with
                              EntryAbi =
                                  { plan.EntryAbi with
                                      InitializerResult = RuntimeI32 } }
                          unit.Runtime.AsyncFunctions }
              { unit.Runtime with
                  AsyncFunctions =
                      Map.add
                          functionId
                          { plan with
                              EntryAbi =
                                  { plan.EntryAbi with
                                      ResumeParameters = plan.EntryAbi.ResumeParameters.Tail } }
                          unit.Runtime.AsyncFunctions }
              { unit.Runtime with
                  AsyncFunctions =
                      Map.add
                          functionId
                          { plan with
                              AsyncAbiDigest = plan.AsyncAbiDigest + "-stale" }
                          unit.Runtime.AsyncFunctions }
              { unit.Runtime with
                  TargetLayoutIdentity = unit.Runtime.TargetLayoutIdentity + "-wrong" } ]

        mutatedPlans
        |> List.iter (fun candidate ->
            Assert.False(RuntimePlan.verify Helpers.target unit.Layout unit.Abi ready candidate))

        let context = SemanticContext.create ()
        let package = "Buk.Std.Kernel"

        let authority =
            Ffi.grantTrusted
                true
                package
                (Map.ofList [ Ffi.trustedMemberKey package "Std.Kernel" "RuntimeHost" "Run", TrustedRuntimeHostEntry ])
                "runtime plan role fixture"
            |> Helpers.get

        let hostHir =
            Text.admit
                (SourceFileId.create 818)
                (System.Text.Encoding.UTF8.GetBytes
                    "module Std.Kernel; @default_noop export interface Discharge[T] { func Discharge(take value: T) [noalloc, no_panic, no_trap]; } struct RuntimeConfigStorage { FrameBytes: usize; Workers: usize; FrameCapacity: usize; QueueCapacity: usize; } export opaque RuntimeConfig: RuntimeConfigStorage { } export opaque Runtime[C]: RuntimeConfig { } export enum RuntimeCapacityError { FrameTooLarge, FrameSlotsExhausted } export opaque PanicReport: i32 { } export union RuntimeRunError[E] { Panicked(PanicReport), Capacity(RuntimeCapacityError), Body(E), Start(AllocError) } export type RuntimeHostBody[C,R,E] = scoped must_drop func take(Runtime[C]): R fails E suspends; export struct RuntimeHost { @trusted(runtime-host-entry) @generative(C) export func Run[C,R,E](config: RuntimeConfig, must_drop func take body(Runtime[C]): R fails E suspends, using bodyDischarge: Discharge[RuntimeHostBody[C,R,E]], in storage: Allocator): R fails RuntimeRunError[E] { let runtime = Runtime[C] { Value: config }; return (await body(runtime)) catch { error => fail RuntimeRunError[E].Body(error), }; } } export func Exercise(in storage: Allocator): i32 { let config = RuntimeConfig { Value: RuntimeConfigStorage { Workers: 1, QueueCapacity: 1, FrameCapacity: 1, FrameBytes: 64 } }; return RuntimeHost.Run[_,i32,i32](config, |runtime| 42, in: storage) catch { _ => 0, }; } export func Main(): i32 { return 42; }")
            |> Helpers.get
            |> Parser.parse
            |> Binding.bindPackageModule package None (Some authority) (Helpers.canonicalStdAuthority package) context
            |> Result.bind (EntryPoint.validateExecutable (SemanticContext.builtins context))
            |> Helpers.get
            |> Hir.lower

        let hostBuiltins = SemanticContext.builtins context

        for mutation in [ "slot"; "protocol"; "payload"; "representation" ] do
            let mutable changed = false

            let alter (body: HirBody) =
                { body with
                    Statements =
                        body.Statements
                        |> List.map (function
                            | HirLocalDeclaration(local,
                                                  mutable',
                                                  ({ Kind = HirInterfaceMethodAddress(subject, protocol, slot, arguments) } as value),
                                                  origin) ->
                                changed <- true

                                let value =
                                    match mutation with
                                    | "slot" ->
                                        { value with
                                            Kind =
                                                HirInterfaceMethodAddress(
                                                    subject,
                                                    protocol,
                                                    FunctionId.create -1,
                                                    arguments
                                                ) }
                                    | "protocol" ->
                                        { value with
                                            Kind =
                                                HirInterfaceMethodAddress(
                                                    subject,
                                                    InterfaceId.create -1,
                                                    slot,
                                                    arguments
                                                ) }
                                    | "payload" ->
                                        { value with
                                            Kind = HirInterfaceMethodAddress(subject, protocol, slot, []) }
                                    | _ -> { value with Type = hostBuiltins.Bool }

                                HirLocalDeclaration(local, mutable', value, origin)
                            | statement -> statement) }

            let candidate =
                { hostHir with
                    Bodies = hostHir.Bodies |> List.map alter
                    FunctionTemplates =
                        hostHir.FunctionTemplates
                        |> List.map (fun template ->
                            { template with
                                Body = alter template.Body }) }

            Assert.True changed

            match Hir.verify hostBuiltins candidate with
            | Error message -> Assert.Contains("selected Discharge address", message)
            | Ok _ -> failwith "malformed selected Discharge address crossed HIR admission"

        let hostInstantiated =
            hostHir
            |> Hir.verify hostBuiltins
            |> Helpers.get
            |> Pipeline.lower hostBuiltins
            |> MirText.instantiate
            |> Helpers.get

        for mutation in [ "slot"; "protocol"; "payload"; "representation" ] do
            let forge (body: UncheckedMir) =
                let mutable changed = false

                let address (value: MirValue) =
                    match value.Kind with
                    | MirInterfaceMethodAddress(subject, protocol, slot, arguments) ->
                        changed <- true

                        match mutation with
                        | "slot" ->
                            { value with
                                Kind = MirInterfaceMethodAddress(subject, protocol, FunctionId.create -1, arguments) }
                        | "protocol" ->
                            { value with
                                Kind = MirInterfaceMethodAddress(subject, InterfaceId.create -1, slot, arguments) }
                        | "payload" ->
                            { value with
                                Kind = MirInterfaceMethodAddress(subject, protocol, slot, []) }
                        | _ -> { value with Type = hostBuiltins.Bool }
                    | _ -> value

                let instruction =
                    function
                    | MirSnapshotLocal(local, value) -> MirSnapshotLocal(local, address value)
                    | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                        MirStoreLocal(local, address value)
                    | instruction -> instruction

                let functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions = List.map instruction block.Instructions }) })

                Assert.True changed
                { body with Functions = functions }

            match Pipeline.tryAdmitInstantiatedUnchecked forge hostInstantiated with
            | Error _ -> ()
            | Ok _ -> failwith "malformed selected Discharge address crossed instantiated MIR admission"

        let hostReady =
            hostInstantiated
            |> MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady
            |> Helpers.get

        let hostUnit = Abi.plan Helpers.target hostReady |> Helpers.get
        let hostId, host = hostUnit.Runtime.RuntimeHosts |> Map.toList |> List.exactlyOne
        let configField = host.ConfigFields.Head
        let runCase = host.RunErrorCases.Head
        let capacityCase = host.CapacityErrorCases.Head

        [ { host with
              BodyDischargeTarget = host.FunctionId }
          { host with
              BodyDischargeLocal = host.BodyParameter }
          { host with
              BodyDischargeType = hostBuiltins.Bool }
          { host with
              ConfigFields =
                  { configField with
                      Role = ConfigQueueCapacity }
                  :: host.ConfigFields.Tail }
          { host with
              ConfigRepresentationField = FieldId.create (FieldId.value host.ConfigRepresentationField + 1) }
          { host with
              RunErrorCases = { runCase with Role = BodyError } :: host.RunErrorCases.Tail }
          { host with
              RunErrorCases =
                  { runCase with
                      CaseId = host.RunErrorCases.Tail.Head.CaseId }
                  :: host.RunErrorCases.Tail }
          { host with
              CapacityErrorCases =
                  { capacityCase with
                      Role = FrameTooLargeError }
                  :: host.CapacityErrorCases.Tail }
          { host with
              Program =
                  { host.Program with
                      Result = RuntimeByte } }
          { host with
              Program =
                  { host.Program with
                      ProgramBlocks = host.Program.ProgramBlocks.Tail } } ]
        |> List.iter (fun malformedHost ->
            let malformedRuntime =
                { hostUnit.Runtime with
                    RuntimeHosts = Map.add hostId malformedHost hostUnit.Runtime.RuntimeHosts }

            Assert.False(RuntimePlan.verify Helpers.target hostUnit.Layout hostUnit.Abi hostReady malformedRuntime))

        match
            Pipeline.tryAdmitCodegenReadyUnchecked
                (fun mir ->
                    { mir with
                        Functions =
                            mir.Functions
                            |> List.map (fun function' ->
                                match function'.RuntimeHostRoles with
                                | Some roles ->
                                    { function' with
                                        RuntimeHostRoles =
                                            Some
                                                { roles with
                                                    BodyErrorCase = roles.StartErrorCase } }
                                | None -> function') })
                hostReady
        with
        | Error problem -> Assert.Contains("MIR063", problem)
        | Ok _ -> failwith "forged RuntimeHost semantic roles crossed MIR authority"

        let optionReady =
            Helpers.codegenReadyKernelFixture
                "module Main; export union Option[T] { None, Some(T) } export func Main(): i32 { let values: [i32; 1] = [42; 1]; return match values.GetChecked(0) { .None => 0, .Some(_) => 42, }; }"

        let optionUnit = Abi.plan Helpers.target optionReady |> Helpers.get

        let optionType, option =
            optionUnit.Runtime.OptionCarriers |> Map.toList |> List.exactlyOne

        let malformedOption =
            { optionUnit.Runtime with
                OptionCarriers =
                    Map.add
                        optionType
                        { option with
                            SomeCase = option.NoneCase }
                        optionUnit.Runtime.OptionCarriers }

        Assert.False(RuntimePlan.verify Helpers.target optionUnit.Layout optionUnit.Abi optionReady malformedOption)

        match
            Pipeline.tryAdmitCodegenReadyUnchecked
                (fun mir ->
                    { mir with
                        OptionRoles =
                            mir.OptionRoles
                            |> Map.map (fun _ roles -> { roles with SomeCase = roles.NoneCase }) })
                optionReady
        with
        | Error problem -> Assert.Contains("MIR063", problem)
        | Ok _ -> failwith "forged Option semantic roles crossed MIR authority"

    [<Fact>]
    member _.``RuntimeHost entry rejects a source adapter with a mutated failure mapping``() =
        let context = SemanticContext.create ()
        let package = "Buk.Std.Kernel"

        let authority =
            Ffi.grantTrusted
                true
                package
                (Map.ofList [ Ffi.trustedMemberKey package "Std.Kernel" "RuntimeHost" "Run", TrustedRuntimeHostEntry ])
                "runtime host mutation fixture"
            |> Helpers.get

        let ready =
            Text.admit
                (SourceFileId.create 819)
                (System.Text.Encoding.UTF8.GetBytes
                    "module Std.Kernel; @default_noop export interface Discharge[T] { func Discharge(take value: T) [noalloc, no_panic, no_trap]; } struct RuntimeConfigStorage { Workers: usize; QueueCapacity: usize; FrameCapacity: usize; FrameBytes: usize; } export opaque RuntimeConfig: RuntimeConfigStorage { } export opaque Runtime[C]: RuntimeConfig { } export enum RuntimeCapacityError { FrameSlotsExhausted, FrameTooLarge } export union RuntimeRunError[E] { Start(AllocError), Body(E), Capacity(RuntimeCapacityError), Panicked(i32) } export type RuntimeHostBody[C,R,E] = scoped must_drop func take(Runtime[C]): R fails E suspends; export struct RuntimeHost { @trusted(runtime-host-entry) @generative(C) export func Run[C,R,E](config: RuntimeConfig, must_drop func take body(Runtime[C]): R fails E suspends, using bodyDischarge: Discharge[RuntimeHostBody[C,R,E]], in storage: Allocator): R fails RuntimeRunError[E] { let runtime = Runtime[C] { Value: config }; return (await body(runtime)) catch { error => fail RuntimeRunError[E].Panicked(1), }; } } export func Main(in storage: Allocator): i32 { let config = RuntimeConfig { Value: RuntimeConfigStorage { Workers: 1, QueueCapacity: 1, FrameCapacity: 1, FrameBytes: 64 } }; return RuntimeHost.Run[_,i32,i32](config, |runtime| 42, in: storage) catch { _ => 0, }; }")
            |> Helpers.get
            |> Parser.parse
            |> Binding.bindPackageModule package None (Some authority) (Helpers.canonicalStdAuthority package) context
            |> Result.bind (EntryPoint.validateExecutable (SemanticContext.builtins context))
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify (SemanticContext.builtins context)
            |> Helpers.get
            |> Pipeline.lower (SemanticContext.builtins context)
            |> MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady
            |> Helpers.get

        match Abi.plan Helpers.target ready with
        | Error message -> Assert.Contains("ABI020", message)
        | Ok _ -> failwith "mutated RuntimeHost adapter reached backend planning"

    [<Fact>]
    member _.``Direct specialization has no async runtime plan``() =
        let ready =
            Helpers.codegenReadySource "module Main; export func Main(): i32 { return 42; }"

        let unit = Abi.plan Helpers.target ready |> Helpers.get
        Assert.Empty unit.Runtime.AsyncFunctions

    [<Fact;
      HostileTestId("ASYNC-RETIRED-SCHEDULER-SPELLING");
      HostileTestId("ASYNC-RETIRED-DRIVE-LOOKALIKE");
      PrimitiveEvidence("runtime-host-entry",
                        "ordinary-lookalike-denial",
                        "ASYNC-RETIRED-SCHEDULER-SPELLING",
                        "buk.trusted/runtime-host-entry")>]
    member _.``retired scheduler trusted spellings have no authority``() =
        [ "drive-execution"; "runtime-host-run"; "runtime-plan-execute" ]
        |> List.iteri (fun index spelling ->
            let context = SemanticContext.create ()

            let bound =
                Text.admit
                    (SourceFileId.create (817 + index))
                    (System.Text.Encoding.UTF8.GetBytes
                        $"module Main; @trusted({spelling}) func Drive[T](value: i32): i32 suspends {{ return value; }} export func Main(): i32 {{ return 42; }}")
                |> Helpers.get
                |> Parser.parse
                |> Binding.bindPackageModule "model" None None None context

            match bound with
            | Error diagnostics -> Assert.NotEmpty diagnostics
            | Ok _ -> failwith $"retired trusted spelling '{spelling}' was admitted")

    [<Fact; Trait("Category", "Architecture")>]
    member _.``LLVM consumes executable runtime programs without scheduler-step interpretation``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let backend =
            Directory.EnumerateFiles(Path.Combine(repository, "src", "Buk.Backend.Llvm"), "*.fs")
            |> Seq.map File.ReadAllText
            |> String.concat "\n"

        for retired in
            [ "QueryRootFrame"
              "InitializeFreeList"
              "RuntimeHostStep"
              "buk_async_allocate_frame" ] do
            Assert.DoesNotContain(retired, backend)

    [<Fact>]
    member _.``execution inference is deterministic across recursion and imports``() =
        let direct, recursive, imported =
            FunctionId.create 3, FunctionId.create 1, FunctionId.create 9

        let imports = Dictionary<FunctionId, ExecutionKind>()
        imports[imported] <- Suspending

        let equations =
            [ { FunctionId = direct
                Ceiling = Inferred
                Calls = [ recursive ]
                Intrinsic = Direct
                EntersRuntimeHost = false }
              { FunctionId = recursive
                Ceiling = AdmitsSelectable
                Calls = [ direct; imported ]
                Intrinsic = Direct
                EntersRuntimeHost = false } ]

        let inferred =
            Execution.infer imports equations
            |> List.map (fun (id, actual, _) -> FunctionId.value id, actual)

        Assert.Equal<(int * ExecutionKind) list>([ 1, Suspending; 3, Suspending ], inferred)
        Assert.True(Execution.satisfies AdmitsSelectable Suspending)
        Assert.False(Execution.satisfies RequiresSuspending Direct)
        Assert.Equal(AwaitRetained, Execution.awaitViability Selectable)

    [<Fact>]
    member _.``execution inference condenses hostile chains and cycles``() =
        let imports = Dictionary<FunctionId, ExecutionKind>()
        let imported = FunctionId.create 10000
        imports[imported] <- Suspending

        let equations =
            [ for index in 0..999 do
                  yield
                      { FunctionId = FunctionId.create index
                        Ceiling = Inferred
                        Calls =
                          [ if index = 999 then
                                imported
                            else
                                FunctionId.create (index + 1) ]
                        Intrinsic = Direct
                        EntersRuntimeHost = false }
              yield
                  { FunctionId = FunctionId.create 2000
                    Ceiling = Inferred
                    Calls = [ FunctionId.create 2001 ]
                    Intrinsic = Selectable
                    EntersRuntimeHost = false }
              yield
                  { FunctionId = FunctionId.create 2001
                    Ceiling = Inferred
                    Calls = [ FunctionId.create 2000 ]
                    Intrinsic = Direct
                    EntersRuntimeHost = false } ]

        let inferred, telemetry = Execution.inferWithTelemetry imports equations

        Assert.Equal(1002, telemetry.NodesVisited)
        Assert.Equal(1002, telemetry.EdgesVisited)
        Assert.Equal(1001, telemetry.SccCount)
        Assert.InRange(telemetry.WorklistOperations, 1001, 2001)

        Assert.Equal(
            Suspending,
            inferred
            |> List.find (fun (id, _, _) -> id = FunctionId.create 0)
            |> fun (_, value, _) -> value
        )

        Assert.Equal(
            Selectable,
            inferred
            |> List.find (fun (id, _, _) -> id = FunctionId.create 2001)
            |> fun (_, value, _) -> value
        )

    [<Fact>]
    member _.``RuntimeHost entry fact crosses Direct helpers and rejects resume nesting``() =
        let host, helper, resume =
            FunctionId.create 1, FunctionId.create 2, FunctionId.create 3

        let equations =
            [ { FunctionId = host
                Ceiling = Inferred
                Calls = []
                Intrinsic = Direct
                EntersRuntimeHost = true }
              { FunctionId = helper
                Ceiling = Inferred
                Calls = [ host ]
                Intrinsic = Direct
                EntersRuntimeHost = false }
              { FunctionId = resume
                Ceiling = Inferred
                Calls = [ helper ]
                Intrinsic = Suspending
                EntersRuntimeHost = false } ]

        let entries =
            Execution.inferRuntimeHostEntries
                (Dictionary<FunctionId, ExecutionKind>())
                (Dictionary<FunctionId, bool>())
                equations
            |> Map.ofList

        Assert.True(entries[helper])
        Assert.True(entries[resume])

        let execution =
            Execution.infer (Dictionary<FunctionId, ExecutionKind>()) equations
            |> List.find (fun (functionId, _, _) -> functionId = resume)
            |> fun (_, actual, _) -> actual

        Assert.Equal(Suspending, execution)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``suspending source rejects RuntimeHost reached through Direct and callable helpers``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "buk-runtime-nesting"

        let runtime =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"runtime-nesting-test\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nruntime = {{ path = \"{runtime}\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 1, 1, 256) catch { _ => trap, }; } func Invoke(func callback(): i32): i32 { return callback(); } func Enter(in storage: Allocator): i32 { return Invoke(|| RuntimeHost.Run[_,i32,i32](Config(), |runtime| 42, in: storage) catch { _ => 0, }); } func Resume[C](runtime: Runtime[C], in storage: Allocator): i32 { await runtime.Yield(); return Enter(in: storage); } export func Main(): i32 { return 42; }"
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.runtimeAuthorityPackages
        |> Helpers.get
        |> ignore

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM319")
        | Error(InfrastructureFailure message) ->
            Assert.True(
                message.Contains("HIR079", StringComparison.Ordinal)
                || message.Contains("HIR083", StringComparison.Ordinal),
                message
            )
        | result -> failwithf "nested RuntimeHost reached code generation: %A" result

    [<Fact>]
    member _.``source execution inference requires await and erases direct selectable calls``() =
        let source =
            "module Main; func Value(): i32 suspends { return 42; } export func Main(): i32 { return await Value(); }"

        let program = Helpers.bind source |> Helpers.get

        let value =
            program.Module.Functions
            |> List.find (fun function' -> function'.Name = "Value")

        let main =
            program.Module.Functions |> List.find (fun function' -> function'.Name = "Main")

        Assert.Equal(Direct, value.ActualExecution)
        Assert.Equal(Selectable, value.PublishedExecution)
        Assert.Equal(Direct, main.ActualExecution)

        let root = Helpers.tempSourcePackage source

        let artifact =
            Buk.Compiler.Service.buildInspected (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.DoesNotContain("SwitchToThread", (artifact.LlvmText.Value |> Helpers.get))
        Assert.False(File.Exists(Path.Combine(root, "out", "Buk.Std.Runtime.obj")))
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact>]
    member _.``genuinely suspending Main requires an explicit RuntimeHost``() =
        let context = Helpers.semanticContext ()

        let bound =
            Helpers.parse "module Main; export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Helpers.get

        let suspending =
            { bound with
                Functions =
                    bound.Functions
                    |> List.map (fun function' ->
                        if function'.Name = "Main" then
                            { function' with
                                ActualExecution = Suspending }
                        else
                            function') }

        match EntryPoint.validateExecutable (Helpers.builtins context) suspending with
        | Error diagnostics ->
            Assert.True(
                diagnostics
                |> List.exists (fun (diagnostic: Diagnostic) -> diagnostic.Id = "SEM316")
            )
        | Ok _ -> failwith "suspending Main bypassed RuntimeHost"

        let selected =
            Helpers.bind
                "module Main; func Value(): i32 suspends { return 42; } export func Main(): i32 { return Value(); }"
            |> Helpers.get

        Assert.Equal(
            Direct,
            (selected.Module.Functions |> List.find (fun value -> value.Name = "Main")).ActualExecution
        )

        Assert.Equal(
            Selectable,
            (selected.Module.Functions |> List.find (fun value -> value.Name = "Value")).PublishedExecution
        )

        let redundant =
            Helpers.bind
                "module Main; func Value(): i32 { return 42; } export func Main(): i32 { return await Value(); }"
            |> Helpers.get

        Assert.Contains(redundant.Module.CanonicalFixCandidates, fun candidate -> candidate.Id = "CAN021")

    [<Fact>]
    member _.``interface suspension participates in fixed point and ceilings``() =
        let source =
            "module Main; interface Waiter { func Wait(self): i32 suspends always; } func Run[T](value: T): i32 requires T: Waiter { return await value.Wait(); } export func Main(): i32 { return 42; }"

        let program = Helpers.bind source |> Helpers.get

        let run =
            program.Module.FunctionTemplates
            |> List.find (fun template -> template.Function.Name = "Run")

        Assert.Equal(Suspending, run.Function.ActualExecution)
        Assert.Equal(Suspending, run.Function.PublishedExecution)

        match
            Helpers.bind
                "module Main; func Wrong(): i32 suspends always { return 42; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM308")
        | Ok _ -> failwith "Direct body satisfied suspends always"

    [<Fact>]
    member _.``HIR rejects forged execution metadata``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; interface Waiter { func Wait(self): i32 suspends always; } func Run[T](value: T): i32 requires T: Waiter { let dead = 1; let live = 2; return live + await value.Wait(); } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let forged =
            { hir with
                FunctionTemplates =
                    hir.FunctionTemplates
                    |> List.map (fun template ->
                        { template with
                            Body =
                                { template.Body with
                                    ActualExecution = Direct } }) }

        match Hir.verify builtins forged with
        | Error problem -> Assert.StartsWith("HIR054 invalid execution metadata", problem)
        | Ok _ -> failwith "forged execution metadata reached verified HIR"

    [<Fact>]
    member _.``HIR rejects a forged await-for protocol marker outside its loop``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse "module Main; func Value(): i32 { return 42; } export func Main(): i32 { return Value(); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let target =
            hir.Bodies
            |> List.find (fun function' -> function'.FunctionId <> hir.MainFunctionId.Value)
            |> _.FunctionId

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun function' ->
                        if function'.FunctionId <> hir.MainFunctionId.Value then
                            function'
                        else
                            { function' with
                                Statements =
                                    function'.Statements
                                    |> List.map (function
                                        | HirReturn(local, value, origin) ->
                                            HirReturn(
                                                local,
                                                { value with
                                                    Kind = HirAwait(AwaitForProtocol target, value) },
                                                origin
                                            )
                                        | statement -> statement) }) }

        Assert.Equal(Error "HIR082 invalid await execution contract", Hir.verify builtins forged)

    [<Fact>]
    member _.``generic Selectable call specializes to Direct without suspension machinery``() =
        let source =
            "module Main; interface Waiter { func Wait(self): i32 suspends; } struct Ready { Value: i32; } conform Ready to Waiter { func Wait(self): i32 { return self.Value; } } func Read[T](value: T): i32 requires T: Waiter { return await value.Wait(); } export func Main(): i32 { return await Read[Ready](Ready { Value: 42 }); }"

        let ready = Helpers.codegenReadySource source |> Pipeline.value
        Assert.All(ready.Functions, fun function' -> Assert.Equal(Direct, function'.Execution))
        Assert.All(ready.Functions, fun function' -> Assert.Empty(function'.AwaitPlan))

        let root = Helpers.tempSourcePackage source

        let artifact =
            Buk.Compiler.Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact>]
    member _.``callable execution inference fails closed for function-address ingress``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; type Work = scoped func(): i32 suspends; type Runner = scoped func(Work): i32 suspends; func Value(): i32 suspends { return 42; } func Apply(action: Work): i32 { return await action(); } export func Main(): i32 { let indirect: Runner = Apply; let work: Work = Value; return await indirect(work); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        match generic |> MirText.instantiate |> Result.bind MirText.specialize with
        // CLOSEOUT-A BP-R180 (bisect ce42fe61f): runtime-erased Selectable dispatch is a located SEM421, no MIR051.
        | Error message -> Assert.StartsWith("SEM421 runtime-erased Selectable dispatch", message)
        | Ok _ -> failwith "function-address ingress fabricated an exact callable execution"

    [<Fact>]
    member _.``CodegenReady rejects unresolved Selectable dispatch after runtime erasure``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; func Value(): i32 { return 42; } export func Main(): i32 { return Value(); }"

        let body = Pipeline.value ready

        let target =
            body.Functions
            |> List.find (fun function' -> function'.FunctionId <> body.MainFunctionId.Value)

        let forged =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId = target.FunctionId then
                            { function' with
                                Execution = Selectable
                                PublishedExecution = Selectable }
                        else
                            function') }

        match Pipeline.tryAdmitUnchecked (Pipeline.builtins ready) forged with
        | Error problem -> Assert.Equal("MIR051 invalid async phase metadata", problem)
        | Ok _ -> failwith "unresolved Selectable dispatch reached runtime-erased codegen"

    [<Fact>]
    member _.``NoSuspend value live across await is rejected``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } @no_suspend struct Guard { Value: i32; } func Cross(guard: Guard, waiter: erased Waiter): i32 { return await waiter.Wait() + guard.Value; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let result = generic |> MirText.instantiate |> Result.bind MirText.specialize

        match result with
        | Error message -> Assert.StartsWith("MIR052 local #", message)
        | Ok _ -> failwith "NoSuspend local crossed await"

    [<Fact>]
    member _.``CodegenReady rejects forged async frame metadata``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Pause(waiter: erased Waiter): i32 { let live = 1; return live + await waiter.Wait(); } export func Main(): i32 { return 42; }"

        let forged =
            let body = Pipeline.value ready

            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.AwaitPlan.IsEmpty then
                            function'
                        else
                            { function' with
                                AwaitPlan =
                                    function'.AwaitPlan
                                    |> List.map (fun point -> { point with InvokeBlockId = None }) }) }

        match Pipeline.tryAdmitUnchecked (Pipeline.builtins ready) forged with
        | Error problem -> Assert.Equal("MIR051 invalid async phase metadata", problem)
        | Ok _ -> failwith "forged async frame metadata reached LLVM"

    [<Fact>]
    member _.``CodegenReady rejects missing duplicate and stale suspension snapshots``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Pause(waiter: erased Waiter): i32 { use resource = Resource { Value: 42 }; let resumed = await waiter.Wait(); resource.Close(); return resumed; } export func Main(): i32 { return 42; }"

        let body = Pipeline.value ready

        let target =
            body.Functions |> List.find (fun function' -> not function'.AwaitPlan.IsEmpty)

        let rewriteTarget rewrite =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> target.FunctionId then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Instructions = rewrite block.Instructions }) }) }

        let reject expected description forged =
            match Pipeline.tryAdmitUnchecked (Pipeline.builtins ready) forged with
            | Error problem -> Assert.StartsWith(expected, problem)
            | Ok _ -> failwith $"CodegenReady admitted {description} suspension snapshot metadata"

        reject
            "MIR051"
            "missing"
            (rewriteTarget (
                List.filter (function
                    | MirSuspendPoint _ -> false
                    | _ -> true)
            ))

        reject
            "MIR051"
            "duplicate"
            (rewriteTarget (
                List.collect (function
                    | MirSuspendPoint _ as point -> [ point; point ]
                    | instruction -> [ instruction ])
            ))

        reject
            "MIR051"
            "stale"
            (rewriteTarget (
                List.collect (function
                    | MirSuspendPoint(point, invoke, live, pending, cancellation, invokeCancellation) ->
                        [ MirSuspendPoint(
                              point,
                              invoke,
                              live,
                              pending,
                              { cancellation with
                                  Origins = []
                                  Actions = [] },
                              invokeCancellation
                          ) ]
                    | instruction -> [ instruction ])
            ))

    [<Fact>]
    member _.``CodegenReady rejects duplicated async frame locals``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Pause(waiter: erased Waiter): i32 { let live = 1; let resumed = await waiter.Wait(); return live + resumed; } export func Main(): i32 { return 42; }"

        let body = Pipeline.value ready

        let target =
            body.Functions |> List.find (fun function' -> not function'.AwaitPlan.IsEmpty)

        let point = target.AwaitPlan.Head
        let local = point.LiveLocals.Head

        let forged =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> target.FunctionId then
                            function'
                        else
                            { function' with
                                AwaitPlan =
                                    function'.AwaitPlan
                                    |> List.map (fun current ->
                                        if current.Point = point.Point then
                                            { current with
                                                LiveLocals = local :: current.LiveLocals }
                                        else
                                            current)
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Instructions =
                                                block.Instructions
                                                |> List.map (function
                                                    | MirSuspendPoint(id,
                                                                      invoke,
                                                                      live,
                                                                      pending,
                                                                      cancellation,
                                                                      invokeCancellation) when id = point.Point ->
                                                        MirSuspendPoint(
                                                            id,
                                                            invoke,
                                                            local :: live,
                                                            pending,
                                                            cancellation,
                                                            invokeCancellation
                                                        )
                                                    | instruction -> instruction) }) }) }

        match Pipeline.tryAdmitUnchecked (Pipeline.builtins ready) forged with
        | Error problem -> Assert.Equal("MIR051 invalid async phase metadata", problem)
        | Ok _ -> failwith "duplicated async frame local reached LLVM"

    [<Fact>]
    member _.``await for uses Iterator Next and erases for Direct producers``() =
        let source =
            "module Main; union Option[T] { None, Some(T) } export func Main(): i32 { let values: [i32; 1] = [42]; var answer = 0; await for value in values { answer = value; } return answer; }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let ready =
            Helpers.bindKernelFixture context source
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady
            |> Helpers.get
            |> Pipeline.value

        Assert.All(ready.Functions, fun function' -> Assert.Equal(Direct, function'.Execution))
        Assert.All(ready.Functions, fun function' -> Assert.Empty(function'.AwaitPlan))

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Buk.Compiler.Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact>]
    member _.``await for and unrelated Direct Next calls each carry their own removal fix``() =
        let source =
            "module Main; union Option[T] { None, Some(T) } func Next(): i32 { return 7; } export func Main(): i32 { let values: [i32; 1] = [42]; var answer = 0; await for value in values { answer = await Next(); } return answer; }"

        // The Option a span iteration produces is the canonical one (MN8), so the fixture binds
        // as the kernel whose Option is authenticated.
        let program =
            Helpers.bindKernelFixture (Helpers.semanticContext ()) source |> Helpers.get

        let fixes =
            program.Module.CanonicalFixCandidates
            |> List.filter (fun candidate -> candidate.Id = "CAN021")

        Assert.Equal(2, fixes.Length)
        Assert.All(fixes, fun candidate -> Assert.Equal("await".Length, candidate.Range.Length))

    [<Fact>]
    member _.``NoSuspend fixed-array payload live across await is rejected``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } @no_suspend struct Guard { Value: i32; } func Cross(guards: [Guard; 1], waiter: erased Waiter): i32 { return await waiter.Wait() + guards[0].Value; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        match generic |> MirText.instantiate |> Result.bind MirText.specialize with
        | Error message -> Assert.StartsWith("MIR052 local #", message)
        | Ok _ -> failwith "NoSuspend fixed-array payload crossed await"

    [<Fact; Trait("Category", "Async"); Trait("Category", "Architecture")>]
    member _.``NoSuspend scalar observations completed before await do not cross suspension``() =
        for parameters, observation in [ "guard: Guard", "guard.Value"; "guards: [Guard; 1]", "guards[0].Value" ] do
            Helpers.codegenReadySource
                $"module Main; interface Waiter {{ func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; }} @no_suspend struct Guard {{ Value: i32; }} func Cross({parameters}, waiter: erased Waiter): i32 {{ return {observation} + await waiter.Wait(); }} export func Main(): i32 {{ return 42; }}"
            |> ignore

    [<Fact; Trait("Category", "Async"); Trait("Category", "Architecture")>]
    member _.``NoSuspend propagates through struct and union wrappers across await``() =
        let sources =
            [ "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } @no_suspend struct Guard { Value: i32; } struct Wrapper { Value: Guard; } func Cross(wrapper: Wrapper, waiter: erased Waiter): i32 { return await waiter.Wait() + wrapper.Value.Value; } export func Main(): i32 { return 42; }"
              "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } @no_suspend struct Guard { Value: i32; } union Wrapper { Value(Guard) } func Read(wrapper: Wrapper): i32 { return match wrapper { .Value(guard) => guard.Value, }; } func Cross(wrapper: Wrapper, waiter: erased Waiter): i32 { return await waiter.Wait() + Read(wrapper); } export func Main(): i32 { return 42; }" ]

        for source in sources do
            let context = Helpers.semanticContext ()
            let builtins = Helpers.builtins context

            let generic =
                Helpers.parse source
                |> Binding.bindModule context
                |> Result.bind (EntryPoint.validateExecutable builtins)
                |> Helpers.get
                |> Hir.lower
                |> Hir.verify builtins
                |> Helpers.get
                |> Pipeline.lower builtins

            match generic |> MirText.instantiate |> Result.bind MirText.specialize with
            | Error message -> Assert.StartsWith("MIR052 local #", message)
            | Ok _ -> failwith "wrapped NoSuspend payload crossed await"

    [<Fact; Trait("Category", "Async"); Trait("Category", "Projection"); Trait("Category", "SourceErgonomics")>]
    member _.``generative call sites remint private domains through projection``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "buk-generative-chain"

        let first = Path.Combine(root, "first")
        let second = Path.Combine(root, "second")
        Directory.CreateDirectory(Path.Combine(first, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(second, "src")) |> ignore

        let runtime =
            Path.GetRelativePath(first, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        File.WriteAllText(
            Path.Combine(first, "buk.toml"),
            $"[package]\nname = \"generative-first\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nruntime = {{ path = \"{runtime}\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(first, "src", "main.buk"),
            "module Generative.First; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 4, 4, 4096) catch { _ => trap, }; } func Body[C](runtime: Runtime[C]): i32 fails i32 { return 42; } export func Hosted(in storage: Allocator): i32 { let config = Config(); return RuntimeHost.Run[_,i32,i32](config, |runtime| try Body(runtime), in: storage) catch { _ => 0, }; }"
        )

        File.WriteAllText(
            Path.Combine(second, "buk.toml"),
            "[package]\nname = \"generative-second\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nfirst = { path = \"../first\" }\n"
        )

        File.WriteAllText(
            Path.Combine(second, "src", "main.buk"),
            "module Main; import Generative.First.{Hosted}; export func Main(in storage: Allocator): i32 { return Hosted(in: storage); }"
        )

        Buk.Compiler.Service.grantResolvedAuthority (Path.Combine(second, "buk.toml")) Helpers.runtimeAuthorityPackages
        |> Helpers.get
        |> ignore

        let artifact =
            Buk.Compiler.Service.build (Path.Combine(second, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact>]
    member _.``Std Runtime resumes repeatedly across native queue wrap``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "buk-runtime"

        let output = Path.Combine(root, "out")

        let runtime =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"runtime-test\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nruntime = {{ path = \"{runtime}\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 8, 8, 4096) catch { _ => trap, }; } func Step[C](runtime: Runtime[C], value: i32): i32 { await runtime.Yield(); return value; } func Serve[C](runtime: Runtime[C]): i32 fails i32 { let first = await Step(runtime, 1); let second = await Step(runtime, 2); let third = await Step(runtime, 3); let fourth = await Step(runtime, 4); let fifth = await Step(runtime, 5); let sixth = await Step(runtime, 6); let seventh = await Step(runtime, 7); let eighth = await Step(runtime, 14); return first + second + third + fourth + fifth + sixth + seventh + eighth; } export func Main(in storage: Allocator): i32 { let config = Config(); return RuntimeHost.Run(config, |runtime| try await Serve(runtime), in: storage) catch { _ => 0, }; }"
        )

        let artifact =
            Buk.Compiler.Service.grantResolvedAuthority
                (Path.Combine(root, "buk.toml"))
                Helpers.runtimeAuthorityPackages
            |> Helpers.get
            |> ignore

            Buk.Compiler.Service.buildInspected (Path.Combine(root, "buk.toml")) output
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let functionBody name =
            let start =
                (artifact.LlvmText.Value |> Helpers.get).IndexOf($"@{name}(", StringComparison.Ordinal)

            Assert.True(start >= 0, $"the optimized module defines no @{name}")

            let bodyStart = (artifact.LlvmText.Value |> Helpers.get).IndexOf('{', start)

            let bodyEnd =
                (artifact.LlvmText.Value |> Helpers.get).IndexOf("\n}", bodyStart, StringComparison.Ordinal)

            (artifact.LlvmText.Value |> Helpers.get).Substring(bodyStart, bodyEnd - bodyStart)

        let metadataOperations body =
            Regex.Matches(body, "(?m)^\\s*(?:%[^=]+ = )?load\\b|^\\s*store\\b").Count

        // The runtime program helpers are keyed helpers (CS-NATIVE2): their symbols come from
        // the production namer with this program's identity package and codegen policy.
        let unit =
            let session, _ =
                PackageCompilation.createSession (Path.Combine(root, "buk.toml")) |> Helpers.get

            session.CodegenUnit() |> Helpers.get

        let helper role =
            NativeSymbols.keyedHelper
                (Pipeline.value unit.Mir).IdentityPackage
                (CodegenPolicy.identity unit.Policy)
                role
                []

        let allocate = functionBody (helper "buk_runtime_program_allocate_frame")
        let release = functionBody (helper "buk_runtime_program_release_frame")
        let operationsPerRound = metadataOperations allocate + metadataOperations release
        Assert.InRange(operationsPerRound, 1, 20)
        Assert.True(1000 * operationsPerRound <= 20 * 1000)

    [<Fact>]
    member _.``Std Runtime reports exact frame exhaustion before queue wrap``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "buk-runtime-capacity"

        let output = Path.Combine(root, "out")

        let runtime =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"runtime-capacity-test\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nruntime = {{ path = \"{runtime}\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeRunError}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 4, 4, 4096) catch { _ => trap, }; } func Step[C](runtime: Runtime[C]): i32 { await runtime.Yield(); return 0; } func Serve[C](runtime: Runtime[C]): i32 fails i32 { return await Step(runtime); } func Recover(take error: RuntimeRunError[i32]): i32 { return match error { .Capacity(capacity) => match capacity { .FrameSlotsExhausted => 42, _ => 0, }, _ => 0, }; } export func Main(in storage: Allocator): i32 { let config = Config(); return RuntimeHost.Run(config, |runtime| try await Serve(runtime), in: storage) catch { error => Recover(take error), }; }"
        )

        Buk.Compiler.Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.runtimeAuthorityPackages
        |> Helpers.get
        |> ignore

        let artifact =
            Buk.Compiler.Service.build (Path.Combine(root, "buk.toml")) output
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
