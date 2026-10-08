// What this file is:
// HIR/MIR verifier tests. `MirAsyncTests` is one xUnit collection in that domain.
// What it does:
// Admits and rejects structured IR independently of host execution.
// Why and how:
// Async, borrow and core verifier cases are separate collections because they do not share mutable IR. Class-level Slice traits select product filters without replacing Category traits.
namespace Buk.Tests

open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Semantics
open Xunit

[<Trait("Slice", "mir")>]
type MirAsyncTests() =

    [<Fact; Trait("Category", "Async"); Trait("Category", "Cleanup")>]
    member _.``both cancellation phases keep Change replacement backing with the caller``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Make(in storage: Allocator): OwnedArray[i32] { return OwnedArray[i32].Create(2, |i| 42) catch { _ => trap, }; } func Run(waiter: erased Waiter, change values: OwnedArray[i32], take incoming: OwnedArray[i32], in storage: Allocator): i32 { values = Make(); let local = Make(); let resumed = await waiter.Wait(); incoming.AsSpan(); local.AsSpan(); return resumed; } export func Main(): i32 { return 42; }"

        let function' =
            (Pipeline.value ready).Functions
            |> List.find (fun function' ->
                function'.Frame.IsSome
                && (function'.Parameters |> List.exists (fun p -> p.Mode = Change)))

        let changed =
            function'.Parameters |> List.find (fun p -> p.Mode = Change) |> _.LocalId

        let taken = function'.Parameters |> List.find (fun p -> p.Mode = Take) |> _.LocalId
        let points = function'.Frame.Value.AwaitPoints
        Assert.NotEmpty points

        for point in points do
            for plan in [ point.Cancellation; point.InvokeCancellation.Value ] do
                Assert.DoesNotContain(plan.Reclaims, fun place -> place.Root = changed)
                Assert.Contains(plan.Reclaims, fun place -> place.Root = taken)
                Assert.Contains(plan.Reclaims, fun place -> place.Root <> taken)
                Assert.Equal<MirRollbackPlace list>(plan.Reclaims, plan.ReclaimOrigins)

    [<Fact; Trait("Category", "Async")>]
    member _.``async inventories preserve raw postorder occurrences and deep trees``() =
        let template =
            Helpers.codegenReadySource "module Main; export func Main(): i32 { return 42; }"
            |> Pipeline.value
            |> _.Functions
            |> List.exactlyOne

        let value kind : MirValue =
            { Kind = kind
              Type = template.ResultType }

        let awaited id =
            value (MirAwait(value (MirInvokeSuccess(BlockId.create id))))

        let shared = awaited 17
        let binary = value (MirBinary(awaited 91, MirAdd, shared))
        Assert.Equal(Some(BlockId.create 17), MirAsync.invokeBlock binary)

        let repeated = value (MirFixedArrayValue [ shared; awaited 3; shared ])
        Assert.Equal(Some(BlockId.create 17), MirAsync.invokeBlock repeated)
        Assert.Equal(Some(BlockId.create 17), MirAsync.invokeBlock (value (MirAwait repeated)))

        Assert.Equal(
            Some(BlockId.create 17),
            MirAsync.invokeBlock (value (MirFixedArrayRepeat(shared, KnownExtent 0UL)))
        )

        Assert.Equal(
            Some(BlockId.create 17),
            MirAsync.invokeBlock (value (MirStructuredCallbackScope(template.FunctionId, [ binary ])))
        )

        Assert.Equal(None, MirAsync.invokeBlock (value (MirInvokeSuccess(BlockId.create 17))))
        Assert.Equal(None, MirAsync.invokeBlock (value (MirAwait(value (MirInvokeFailure(BlockId.create 17))))))

        let cloned = awaited 17
        Assert.NotSame(shared, cloned)

        Assert.Equal(
            Some(BlockId.create 17),
            MirAsync.invokeBlock (value (MirFixedArrayValue [ cloned; awaited 3; shared ]))
        )

        let mutable deep = shared

        for _ in 1..30000 do
            deep <- value (MirUnary(MirNegate, deep))

        Assert.Equal(Some(BlockId.create 17), MirAsync.invokeBlock deep)

        // Raw inventories establish order and multiplicity, not admission of these
        // deliberately supplied closure/type/CFG shapes.
        let cleanup marker : MirClosureCleanupPlan =
            { Origins = []
              Actions = []
              Reclaims = [ FieldId.create marker, template.ResultType ] }

        let c, d, a = cleanup 1, cleanup 2, cleanup 3

        let closure plan captures =
            value (MirClosedThunk(template.FunctionId, captures, template.ResultType, None, plan))

        let childC, childD = closure c [], closure d []
        let parent = closure a [ FieldId.create 9, childC; FieldId.create 2, childD ]

        let cancellation marker : MirCancellationPlan =
            { Origins = []
              Actions = []
              ReclaimOrigins = []
              Reclaims =
                [ { Root = LocalId.create marker
                    FieldPath = []
                    Type = template.ResultType } ] }

        let point id plan =
            { Point = id
              BlockId = BlockId.create 8
              InstructionIndex = 0
              InvokeBlockId = None
              LiveLocals = []
              PendingLiveLocals = []
              FrameClosureStores = []
              Cancellation = plan
              InvokeCancellation = Some plan }

        let firstCancellation, secondCancellation = cancellation 1, cancellation 2

        let raw =
            { template with
                Blocks =
                    [ { Id = BlockId.create 8
                        Instructions = [ MirEvaluate parent; MirEvaluate childC ]
                        Terminator = Some(MirReturn childC) }
                      { Id = BlockId.create 2
                        Instructions = [ MirEvaluate childD ]
                        Terminator = None } ]
                Frame = Some { AwaitPoints = [ point 9 secondCancellation; point 1 firstCancellation ] } }

        let inventory = (MirAsync.cleanupAuthority [ raw ])[raw.FunctionId]
        Assert.Equal<MirClosureCleanupPlan list>([ c; d; a; c; c; d ], inventory.Closures)
        Assert.Same(c, inventory.Closures[0])
        Assert.Same(c, inventory.Closures[3])

        Assert.Equal<(int * MirCancellationPlan * MirCancellationPlan option) list>(
            [ 1, firstCancellation, Some firstCancellation
              9, secondCancellation, Some secondCancellation ],
            inventory.Cancellations
        )

        let wrapped =
            { raw with
                Blocks =
                    [ { raw.Blocks.Head with
                          Instructions =
                              [ MirEvaluate(value (MirStructuredCallbackScope(template.FunctionId, [ parent ])))
                                MirEvaluate(value (MirFixedArrayRepeat(childC, KnownExtent 0UL))) ]
                          Terminator = None } ] }

        Assert.Equal<MirClosureCleanupPlan list>(
            [ c; d; a; c ],
            (MirAsync.cleanupAuthority [ wrapped ] |> Map.find raw.FunctionId).Closures
        )

        let empty = { raw with Blocks = []; Frame = None }
        let replaced = MirAsync.cleanupAuthority [ raw; empty ] |> Map.find raw.FunctionId
        Assert.Empty replaced.Closures
        Assert.Empty replaced.Cancellations

    [<Fact; Trait("Category", "Async")>]
    member _.``async specialization charges every occurrence at the exact observation boundary``() =
        let template =
            Helpers.codegenReadySource "module Main; export func Main(): i32 { return 42; }"
            |> Pipeline.value
            |> _.Functions
            |> List.exactlyOne

        let callableId = TypeId.create 1000000

        let contract: CallableContract =
            { UnsafeCallerObligation = false
              Scoped = true
              Escaping = false
              MustDrop = false
              NoAlloc = false
              NonBlocking = false
              Effects = Set.empty
              Blocking = template.Blocking
              NoPanic = false
              NoTrap = false
              Invocation = Look
              ParameterModes = []
              ParameterTypes = []
              ResultType = template.ResultType
              FailureType = None
              Execution = Selectable
              EntersRuntimeHost = false
              Relations = template.Relations
              AccessSummary = template.AccessSummary }

        let definition: MirTypeDefinition =
            { TypeId = callableId
              Name = "Observed"
              Kind = MirCallable contract
              Representation = None
              Sealed = false
              InlineOpaque = false
              ModuleOwned = false
              MoveOnlyRoot = false
              MustDropRoot = false
              NoSendRoot = false
              NoSuspendRoot = false
              Fields = []
              Cases = []
              FiniteScalar = None }

        let address: MirValue =
            { Kind = MirFunctionAddress template.FunctionId
              Type = callableId }

        let mutable chain = address

        for _ in 1..1022 do
            chain <-
                { Kind = MirTransfer(false, None, chain)
                  Type = callableId }

        let instructions =
            [ MirEvaluate chain; MirEvaluate chain ]
            @ List.replicate 1024 (MirEvaluate address)

        let function' =
            { template with
                Execution = Direct
                Frame = None
                Parameters = []
                CompilerPrimitive = None
                ConcurrencyPrimitive = None
                Blocks =
                    [ { template.Blocks.Head with
                          Instructions = instructions
                          Terminator =
                              Some(
                                  MirReturn
                                      { Kind = MirInt32Constant 42
                                        Type = template.ResultType }
                              ) } ] }

        let run definitions body =
            MirAsync.prepareSpecialization definitions [] [] [] None [] Set.empty [ body ]

        let accepted definitions body =
            let types, functions, conflicts = run definitions body |> Helpers.get
            Assert.Empty conflicts
            let selected = List.exactlyOne functions
            Assert.Equal(Direct, selected.Execution)
            Assert.Equal(None, selected.Frame)

            match (List.exactlyOne types).Kind with
            | MirCallable selected -> Assert.Equal(Direct, selected.Execution)
            | _ -> failwith "callable observation changed its kind"

        // Each selectable wrapper observes its full chain: twice the triangular
        // 1023-node walk plus 1024 shared leaves is exactly 1,048,576 probes.
        accepted [ definition ] function'

        let over =
            { function' with
                Blocks =
                    [ { function'.Blocks.Head with
                          Instructions = instructions @ [ MirEvaluate address ] } ] }

        let rejected () =
            Assert.Equal(Error "MIR065 closure planning exceeded its bounded graph budget", run [ definition ] over)

        rejected ()

        accepted
            [ { definition with
                  Kind = MirCallable { contract with Execution = Direct } } ]
            over

        rejected ()
        accepted [ definition ] function'

    [<Fact;
      Trait("Category", "HIR");
      Trait("Category", "MIR");
      Trait("Category", "Async");
      HostileTestId("MIR-SUSPEND-FORGERY");
      HostileTestId("MIR-TRUSTED-FORGERY");
      PrimitiveFamilyEvidence("suspend-execution", "hir-forgery-denial", "MIR-SUSPEND-FORGERY");
      PrimitiveFamilyEvidence("suspend-execution", "mir-forgery-denial", "MIR-SUSPEND-FORGERY");
      PrimitiveFamilyEvidence("runtime-host-entry", "hir-forgery-denial", "MIR-TRUSTED-FORGERY");
      PrimitiveFamilyEvidence("runtime-host-entry", "mir-forgery-denial", "MIR-TRUSTED-FORGERY");
      PrimitiveFamilyEvidence("trusted-runtime-bridges", "hir-forgery-denial", "MIR-TRUSTED-FORGERY");
      PrimitiveFamilyEvidence("trusted-runtime-bridges", "mir-forgery-denial", "MIR-TRUSTED-FORGERY")>]
    member _.``compiler suspension primitive authority cannot be forged``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse "module Main; export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let forgedHir =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            CompilerPrimitive = Some SuspendExecution }) }

        let assertPrimitiveAuthorityRejected result =
            match result with
            | Error message -> Assert.StartsWith("HIR055", message)
            | Ok _ -> failwith "forged compiler primitive authority reached verified HIR"

        Hir.verify builtins forgedHir |> assertPrimitiveAuthorityRejected

        let assertSemanticAuthorityRejected (result: Result<VerifiedHir, string>) =
            match result with
            | Error message -> Assert.True(message.StartsWith("HIR080") || message.StartsWith("HIR081"), message)
            | Ok _ -> failwith "forged semantic authority reached verified HIR"

        let concurrencyPrimitives =
            [ RuntimeHostEntry
              RuntimeScopeSpawn
              MutexAcquire
              MutexScopedAcquire
              RwLockReadAcquire
              RwLockWriteAcquire
              RwLockScopedReadAcquire
              RwLockScopedWriteAcquire
              LockGuardRelease
              RetainedCallbackStart
              RetainedCallbackFinish
              StructuredChildStart ]

        for primitive in concurrencyPrimitives do
            Hir.verify
                builtins
                { hir with
                    Bodies =
                        hir.Bodies
                        |> List.map (fun body ->
                            { body with
                                ConcurrencyPrimitive = Some primitive }) }
            |> assertSemanticAuthorityRejected

        for role in [ ForeignThreadStartSupport; ForeignThreadJoinSupport ] do
            Hir.verify
                builtins
                { hir with
                    Bodies =
                        hir.Bodies
                        |> List.map (fun body ->
                            { body with
                                RuntimeLinkRole = Some role }) }
            |> assertSemanticAuthorityRejected

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        for primitive in concurrencyPrimitives do
            match
                Pipeline.tryAdmitSemanticGenericUnchecked
                    (fun body ->
                        { body with
                            Functions =
                                body.Functions
                                |> List.map (fun function' ->
                                    { function' with
                                        ConcurrencyPrimitive = Some primitive }) })
                    generic
            with
            | Error message -> Assert.Contains("MIR063", message)
            | Ok _ -> failwith "forged concurrency primitive reached specialization"

        for role in [ ForeignThreadStartSupport; ForeignThreadJoinSupport ] do
            match
                Pipeline.tryAdmitSemanticGenericUnchecked
                    (fun body ->
                        { body with
                            Functions =
                                body.Functions
                                |> List.map (fun function' ->
                                    { function' with
                                        RuntimeLinkRole = Some role }) })
                    generic
            with
            | Error message -> Assert.Contains("MIR063", message)
            | Ok _ -> failwith "forged runtime link reached specialization"

        match
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Functions =
                            body.Functions
                            |> List.map (fun function' ->
                                { function' with
                                    CompilerPrimitive = Some SuspendExecution }) })
                generic
        with
        | Error message -> Assert.Contains("MIR063", message)
        | Ok _ -> failwith "forged compiler primitive reached specialization"

        let package = "trusted_runtime"

        let declaration =
            Ffi.trustedFunctionKey package "Trusted.Runtime" "SuspendExecutionOnce"

        let authority =
            Ffi.grantTrusted true package (Map.ofList [ declaration, TrustedSuspendExecution ]) "test receipt"
            |> Helpers.get

        let trustedHir =
            Helpers.parse
                "module Trusted.Runtime; export trusted func SuspendExecutionOnce(value: i32): i32 { return value; }"
            |> Binding.bindPackageModule package None (Some authority) None context
            |> Helpers.get
            |> fun bound -> Hir.lower { Module = bound; Main = None }

        let trustedBody = trustedHir.Bodies |> List.exactlyOne

        Hir.verifyLibrary
            builtins
            { trustedHir with
                Bodies =
                    [ { trustedBody with
                          OwnerTypeId = Some builtins.I32 } ] }
        |> assertPrimitiveAuthorityRejected

        Hir.verifyLibrary
            builtins
            { trustedHir with
                CExports = [ trustedBody.FunctionId, "park" ] }
        |> assertPrimitiveAuthorityRejected

        let rejectHir transform =
            Hir.verifyLibrary
                builtins
                { trustedHir with
                    Bodies = [ transform trustedBody ] }
            |> assertPrimitiveAuthorityRejected

        rejectHir (fun body -> { body with Parameters = [] })

        rejectHir (fun body ->
            { body with
                Parameters = body.Parameters |> List.map (fun parameter -> { parameter with Mode = Take }) })

        rejectHir (fun body -> { body with ResultType = builtins.U32 })

        rejectHir (fun body ->
            { body with
                FailureType = Some builtins.I32 })

        rejectHir (fun body -> { body with Pure = false })

        rejectHir (fun body ->
            { body with
                Effects = Set.singleton EffectDomain.Io })

        rejectHir (fun body -> { body with Statements = [] })

        let trustedGeneric =
            trustedHir
            |> Hir.verifyLibrary builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let rejected transform =
            match Pipeline.tryAdmitSemanticGenericUnchecked transform trustedGeneric with
            | Error message -> Assert.Contains("MIR063", message)
            | Ok _ -> failwith "invalid compiler primitive shape reached specialization"

        rejected (fun body ->
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            OwnerTypeId = Some builtins.I32 }) })

        rejected (fun body ->
            { body with
                CExports = [ trustedBody.FunctionId, "park" ] })

        rejected (fun body ->
            { body with
                Functions = body.Functions |> List.map (fun function' -> { function' with Parameters = [] }) })

        rejected (fun body ->
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            ResultType = builtins.U32 }) })

        rejected (fun body ->
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            FailureType = Some builtins.I32 }) })

        rejected (fun body ->
            { body with
                Functions = body.Functions |> List.map (fun function' -> { function' with NoAlloc = false }) })

        rejected (fun body ->
            { body with
                Functions = body.Functions |> List.map (fun function' -> { function' with Blocks = [] }) })

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``implicit closure captures beneath await are rewritten to thunk parameters``() =
        Helpers.codegenReadySource
            "module Main; interface Waiter { func Wait(self, value: i32): i32 suspends always [pure, noalloc, no_panic, no_trap]; } type Work = scoped func take(): i32 suspends; func Run[T](waiter: T): i32 requires T: Waiter { let captured = 42; let action: Work = || await T.Wait(waiter, captured); return await action(); } export func Main(): i32 { return 42; }"
        |> Pipeline.value
        |> ignore

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``Look closure across await retains its environment and backing locals``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(waiter: erased Waiter, in storage: Allocator): usize fails AllocError { var values = List[i32].Create(1); values.AddReserved(42); let span = values.AsSpan(); let read: scoped func(): usize = [span] || span.Count(); let resumed = await waiter.Wait(); resumed; return read(); } export func Main(): i32 { return 42; }"

        let raw = Pipeline.value ready

        let lookCapture =
            raw.Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | (MirInitializeLocal(_, { Kind = MirClosedThunk(_, captures, _, _, _) }) | MirStoreLocal(_,
                                                                                                          { Kind = MirClosedThunk(_,
                                                                                                                                  captures,
                                                                                                                                  _,
                                                                                                                                  _,
                                                                                                                                  _) })) ->
                    captures
                    |> List.tryPick (fun (_, capture) ->
                        match capture.Kind with
                        | MirPass(_, Look, _, _, { Kind = MirLoadLocal local }) -> Some local
                        | _ -> None)
                | _ -> None)
            |> List.exactlyOne

        let unit = Abi.plan Helpers.target ready |> Helpers.get
        let plan = unit.Runtime.AsyncFunctions.Values |> Seq.exactlyOne

        Assert.Contains(
            plan.Fields,
            fun (field: AsyncFrameField) ->
                match field.Role with
                | ClosureEnvironment _ -> true
                | _ -> false
        )

        Assert.Contains(plan.Fields, fun (field: AsyncFrameField) -> field.Role = RetainedLocal lookCapture)

        Assert.True(
            plan.Fields
            |> List.filter (fun (field: AsyncFrameField) ->
                match field.Role with
                | RetainedLocal _ -> true
                | _ -> false)
            |> List.length
            >= 2
        )

        let invalid =
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(waiter: erased Waiter, in storage: Allocator): usize fails AllocError { var values = List[i32].Create(1); values.AddReserved(42); let span = values.AsSpan(); let read: scoped func(): usize = [span] || span.Count(); let resumed = await waiter.Wait(); values.Reserve(2); resumed; return read(); } export func Main(): i32 { return 42; }"

        let failure =
            Assert.ThrowsAny<System.Exception>(fun () -> Helpers.codegenReadySource invalid |> ignore)

        Assert.Contains("MIR061", failure.Message)

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``reassigned closures retain every Look and Change backing across await``() =
        let assertCapturesRetained source =
            let ready = Helpers.codegenReadySource source
            let raw = Pipeline.value ready

            let captures =
                raw.Functions
                |> List.collect _.Blocks
                |> List.collect _.Instructions
                |> List.choose (function
                    | (MirInitializeLocal(closureLocal, { Kind = MirClosedThunk(_, captures, _, _, _) }) | (MirInitializeLocal(closureLocal,
                                                                                                                               { Kind = MirClosedThunk(_,
                                                                                                                                                       captures,
                                                                                                                                                       _,
                                                                                                                                                       _,
                                                                                                                                                       _) }) | MirStoreLocal(closureLocal,
                                                                                                                                                                             { Kind = MirClosedThunk(_,
                                                                                                                                                                                                     captures,
                                                                                                                                                                                                     _,
                                                                                                                                                                                                     _,
                                                                                                                                                                                                     _) }))) ->
                        captures
                        |> List.tryPick (fun (_, capture) ->
                            match capture.Kind with
                            | MirPass(_, (Look | Change), _, _, { Kind = MirLoadLocal local }) ->
                                Some(closureLocal, local)
                            | _ -> None)
                    | _ -> None)
                |> List.groupBy fst
                |> List.find (fun (_, entries) -> entries.Length > 1)
                |> fun (_, entries) -> entries |> List.map snd |> Set.ofList

            let plan =
                (Abi.plan Helpers.target ready |> Helpers.get).Runtime.AsyncFunctions.Values
                |> Seq.exactlyOne

            Assert.Contains(
                plan.Fields,
                fun field ->
                    match field.Role with
                    | ClosureEnvironment _ -> true
                    | _ -> false
            )

            for capture in captures do
                Assert.Contains(plan.Fields, fun field -> field.Role = RetainedLocal capture)

        assertCapturesRetained
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(waiter: erased Waiter): i32 { let early = 20; let late = 22; var action: scoped func(): i32 = [early] || early; let firstWait = await waiter.Wait(); firstWait; let left = action(); action = [late] || late; let secondWait = await waiter.Wait(); secondWait; return left + action(); } export func Main(): i32 { return 42; }"

        assertCapturesRetained
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Read(change value: i32): i32 { return value; } func Run(waiter: erased Waiter, alternate: bool): i32 { var early = 20; var late = 22; var action: scoped func change(): i32 = [change early] || Read(change early); if alternate { action = [change late] || Read(change late); } let resumed = await waiter.Wait(); resumed; return action(); } export func Main(): i32 { return 42; }"

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``closure captures assigned after the last await stay off the frame``() =
        let assertAdmitted source =
            Helpers.codegenReadySource source |> Pipeline.value |> ignore

        assertAdmitted
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } @no_suspend struct Guard { Value: i32; } func Run(waiter: erased Waiter): i32 { let early = 20; var action: scoped func(): i32 = [early] || early; let resumed = await waiter.Wait(); resumed; let later = Guard { Value: 22 }; action = [later] || later.Value; return action(); } export func Main(): i32 { return 42; }"

        assertAdmitted
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } @no_suspend struct Guard { Value: i32; } func ReadI32(change value: i32): i32 { return value; } func ReadGuard(change value: Guard): i32 { return value.Value; } func Run(waiter: erased Waiter): i32 { var early = 20; var action: scoped func change(): i32 = [change early] || ReadI32(change early); let resumed = await waiter.Wait(); resumed; var later = Guard { Value: 22 }; action = [change later] || ReadGuard(change later); return action(); } export func Main(): i32 { return 42; }"

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``moved closure aliases across await retain the originating environment``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(waiter: erased Waiter): i32 { let captured = 42; let first: scoped func(): i32 = [captured] || captured; let second: scoped func(): i32 = first; let third: scoped func(): i32 = second; let resumed = await waiter.Wait(); resumed; return third(); } export func Main(): i32 { return 42; }"

        let raw = Pipeline.value ready

        let backing =
            raw.Functions
            |> List.find (fun function' -> function'.Execution = Suspending)
            |> _.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | (MirInitializeLocal(local, { Kind = MirInt32Constant 42 }) | (MirInitializeLocal(local,
                                                                                                   { Kind = MirInt32Constant 42 }) | MirStoreLocal(local,
                                                                                                                                                   { Kind = MirInt32Constant 42 }))) ->
                    Some local
                | _ -> None)
            |> List.exactlyOne

        let plan =
            (Abi.plan Helpers.target ready |> Helpers.get).Runtime.AsyncFunctions.Values
            |> Seq.exactlyOne

        Assert.Contains(
            plan.Fields,
            fun (field: AsyncFrameField) ->
                match field.Role with
                | ClosureEnvironment _ -> true
                | _ -> false
        )

        Assert.Contains(plan.Fields, fun (field: AsyncFrameField) -> field.Role = RetainedLocal backing)

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``non-callable move aliases retain only the live owner across await``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } @move_only struct Packet { Bytes: [u8; 256]; } func Consume(take packet: Packet): i32 { packet.Bytes[0]; return 42; } func Run(waiter: erased Waiter): i32 { let first = Packet { Bytes: [42; 256] }; let second: Packet = first; let third: Packet = second; let resumed = await waiter.Wait(); resumed; return Consume(take third); } export func Main(): i32 { return 42; }"

        let raw = Pipeline.value ready
        let packetType = raw.Types |> List.find (_.Name >> (=) "Packet") |> _.TypeId

        let packetLocals =
            raw.Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirDeclareLocal(local, _, typeId) when typeId = packetType -> Some local
                | _ -> None)
            |> Set.ofList

        let plan =
            (Abi.plan Helpers.target ready |> Helpers.get).Runtime.AsyncFunctions.Values
            |> Seq.exactlyOne

        let retainedPackets =
            plan.Fields
            |> List.choose (fun field ->
                match field.Role with
                | RetainedLocal local when Set.contains local packetLocals -> Some local
                | _ -> None)

        Assert.Single retainedPackets |> ignore

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``Take nested closures across await retain every environment``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } type Work = scoped noalloc no_panic no_trap func take(): i32; func Run(waiter: erased Waiter): i32 { let captured = 42; let inner: Work = [take captured] || captured; let outerValue: Work = [take inner] || inner(); use outer = take outerValue; let resumed = await waiter.Wait(); return outer() + resumed; } export func Main(): i32 { return 42; }"

        let raw = Pipeline.value ready

        let closureLocals =
            raw.Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | (MirInitializeLocal(local, { Kind = MirClosedThunk _ }) | (MirInitializeLocal(local,
                                                                                                { Kind = MirClosedThunk _ }) | MirStoreLocal(local,
                                                                                                                                             { Kind = MirClosedThunk _ }))) ->
                    Some local
                | _ -> None)

        let plan =
            (Abi.plan Helpers.target ready |> Helpers.get).Runtime.AsyncFunctions.Values
            |> Seq.exactlyOne

        Assert.Equal(2, closureLocals.Length)

        Assert.Contains(
            plan.Fields,
            fun (field: AsyncFrameField) ->
                match field.Role with
                | ClosureEnvironment _ -> true
                | _ -> false
        )

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``borrowed nested callables retain their stack slot across await``() =
        let assertInnerRetained source =
            let ready = Helpers.codegenReadySource source
            let raw = Pipeline.value ready

            let inner =
                raw.Functions
                |> List.find (fun function' -> function'.Execution = Suspending)
                |> _.Blocks
                |> List.collect _.Instructions
                |> List.choose (function
                    | (MirInitializeLocal(local, { Kind = MirClosedThunk _ }) | (MirInitializeLocal(local,
                                                                                                    { Kind = MirClosedThunk _ }) | MirStoreLocal(local,
                                                                                                                                                 { Kind = MirClosedThunk _ }))) ->
                        Some local
                    | _ -> None)
                |> List.head

            let plan =
                (Abi.plan Helpers.target ready |> Helpers.get).Runtime.AsyncFunctions.Values
                |> Seq.exactlyOne

            Assert.Contains(plan.Fields, fun field -> field.Role = RetainedLocal inner)

        assertInnerRetained
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } type Work = scoped noalloc no_panic no_trap func(): i32; func Run(waiter: erased Waiter): i32 { let captured = 42; let inner: Work = [captured] || captured; let outer: Work = [inner] || inner(); let resumed = await waiter.Wait(); return outer() + resumed; } export func Main(): i32 { return 42; }"

        assertInnerRetained
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } type Work = scoped noalloc no_panic no_trap func change(): i32; func Run(waiter: erased Waiter): i32 { var captured = 42; var inner: Work = [change captured] || captured; var outer: Work = [change inner] || inner(); let resumed = await waiter.Wait(); return outer() + resumed; } export func Main(): i32 { return 42; }"

    [<Fact; Trait("Category", "Architecture"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``closure dependency planning is iterative and explicitly bounded``() =
        let locals = List.init 12000 (fun index -> LocalId.create (index + 1))

        let dependencies =
            locals
            |> List.pairwise
            |> List.map (fun (previous, current) -> current, Set.singleton previous)
            |> Map.ofList

        let closed =
            MirAsync.closeClosureDependencies dependencies (Set.singleton locals[locals.Length - 1])
            |> Helpers.get

        Assert.Equal(locals.Length, closed.Count)

        let overBudget =
            List.init 16385 (fun index -> LocalId.create (index + 1)) |> Set.ofList

        match MirAsync.closeClosureDependencies Map.empty overBudget with
        | Error problem -> Assert.Equal("MIR065 closure planning exceeded its bounded graph budget", problem)
        | Ok _ -> failwith "closure dependency planning exceeded its node budget"

        let template =
            Helpers.codegenReadySource "module Main; export func Main(): i32 { return 42; }"
            |> Pipeline.value
            |> _.Functions
            |> List.exactlyOne

        let blockCount = 12000

        let blocks =
            List.init blockCount (fun index ->
                let id = BlockId.create (blockCount - index - 1)

                { Id = id
                  Instructions = []
                  Terminator =
                    if index = blockCount - 1 then
                        Some(
                            MirReturn
                                { Kind = MirInt32Constant 42
                                  Type = template.ResultType }
                        )
                    else
                        Some(MirGoto(BlockId.create (blockCount - index - 2))) })

        MirAsync.plan { template with Blocks = blocks } |> Helpers.get |> ignore

        let moveChain count =
            let closureLocals = List.init count (fun index -> LocalId.create (index + 1))

            let cleanup =
                { Origins = []
                  Actions = []
                  Reclaims = [] }

            let first =
                MirStoreLocal(
                    closureLocals.Head,
                    { Kind = MirClosedThunk(template.FunctionId, [], template.ResultType, None, cleanup)
                      Type = template.ResultType }
                )

            let moves =
                closureLocals
                |> List.pairwise
                |> List.map (fun (source, target) ->
                    MirStoreLocal(
                        target,
                        { Kind =
                            MirTransfer(
                                true,
                                None,
                                { Kind = MirLoadLocal source
                                  Type = template.ResultType }
                            )
                          Type = template.ResultType }
                    ))

            { template with
                Blocks =
                    [ { Id = BlockId.create 0
                        Instructions = first :: moves
                        Terminator =
                          Some(
                              MirReturn
                                  { Kind = MirInt32Constant 42
                                    Type = template.ResultType }
                          ) } ] }

        MirAsync.plan (moveChain 12000) |> Helpers.get |> ignore

        match MirAsync.plan (moveChain 16385) with
        | Error problem -> Assert.Equal("MIR065 closure planning exceeded its bounded graph budget", problem)
        | Ok _ -> failwith "closure-flow construction exceeded its node budget"

        let highFact = moveChain 12000
        let head = highFact.Blocks |> List.exactlyOne

        let tail =
            [ for index in 1..100 do
                  { Id = BlockId.create index
                    Instructions = []
                    Terminator =
                      if index = 100 then
                          Some(
                              MirReturn
                                  { Kind = MirInt32Constant 42
                                    Type = template.ResultType }
                          )
                      else
                          Some(MirGoto(BlockId.create (index + 1))) } ]

        match
            MirAsync.plan
                { highFact with
                    Blocks =
                        { head with
                            Terminator = Some(MirGoto(BlockId.create 1)) }
                        :: tail }
        with
        | Error problem -> Assert.Equal("MIR065 closure planning exceeded its bounded graph budget", problem)
        | Ok _ -> failwith "aggregate closure fact work exceeded its planning budget"

    [<Fact; Trait("Category", "Architecture"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``atomic operands participate in await discovery and frame liveness``() =
        let contained =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Suspend(waiter: erased Waiter): i32 { let value = Atomic[i32].Create(await waiter.Wait()); return 0; } export func Main(): i32 { return 42; }"
            |> Pipeline.value

        let containedFrame =
            contained.Functions
            |> List.find (fun function' -> function'.Execution = Suspending)
            |> _.Frame
            |> Option.get

        Assert.Single(containedFrame.AwaitPoints) |> ignore

        let live =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Pick(left: i32, right: i32): i32 { return left + right; } func Suspend(waiter: erased Waiter): i32 { let before = 41; let resumed = await waiter.Wait(); let value = Atomic[i32].Create(Pick(before, resumed)); return 0; } export func Main(): i32 { return 42; }"
            |> Pipeline.value

        let suspend =
            live.Functions |> List.find (fun function' -> function'.Execution = Suspending)

        let before =
            suspend.Blocks
            |> List.collect _.Instructions
            |> List.pick (function
                | (MirInitializeLocal(local, { Kind = MirInt32Constant 41 }) | (MirInitializeLocal(local,
                                                                                                   { Kind = MirInt32Constant 41 }) | MirStoreLocal(local,
                                                                                                                                                   { Kind = MirInt32Constant 41 }))) ->
                    Some local
                | _ -> None)

        let point = suspend.Frame.Value.AwaitPoints |> List.exactlyOne
        Assert.Contains(before, point.LiveLocals)

        let atomic =
            Helpers.codegenReadySource
                "module Main; export func Main(): i32 { let value = Atomic[i32].Create(42); return 42; }"

        let forgeAwait (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | (MirInitializeLocal(local,
                                                                      ({ Kind = MirAtomicOperation(operation,
                                                                                                   plan,
                                                                                                   value :: rest) } as stored)) | (MirInitializeLocal(local,
                                                                                                                                                      ({ Kind = MirAtomicOperation(operation,
                                                                                                                                                                                   plan,
                                                                                                                                                                                   value :: rest) } as stored)) | MirStoreLocal(local,
                                                                                                                                                                                                                                ({ Kind = MirAtomicOperation(operation,
                                                                                                                                                                                                                                                             plan,
                                                                                                                                                                                                                                                             value :: rest) } as stored)))) ->
                                                    MirStoreLocal(
                                                        local,
                                                        { stored with
                                                            Kind =
                                                                MirAtomicOperation(
                                                                    operation,
                                                                    plan,
                                                                    { value with Kind = MirAwait value } :: rest
                                                                ) }
                                                    )
                                                | instruction -> instruction) }) }) }

        match
            Pipeline.tryAdmitUnchecked
                (Helpers.builtins (Helpers.semanticContext ()))
                (forgeAwait (Pipeline.value atomic))
        with
        | Error problem -> Assert.Contains("MIR051", problem)
        | Ok _ -> failwith "atomic-contained residual await crossed CodegenReady admission"

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``Take closure across await cannot hide span backing``() =
        let invalid =
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(waiter: erased Waiter): usize { let values: [i32; 1] = [42]; let span = values.AsSpan(); let read: scoped func(): usize = [take span] || span.Count(); let resumed = await waiter.Wait(); resumed; return read(); } export func Main(): i32 { return 42; }"

        let failure =
            Assert.ThrowsAny<System.Exception>(fun () -> Helpers.codegenReadySource invalid |> ignore)

        Assert.Contains("SEM227", failure.Message)

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``CodegenReady rejects captured closure environments outside frame-backed locals``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let valid =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(waiter: erased Waiter): i32 { let captured = 41; let action: scoped func(): i32 = [captured] || captured; let resumed = await waiter.Wait(); return action() + resumed; } export func Main(): i32 { return 42; }"
            |> Pipeline.value

        let capturedClosure =
            valid.Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.pick (function
                | (MirInitializeLocal(_, ({ Kind = MirClosedThunk(_, captures, _, _, _) } as value)) | (MirInitializeLocal(_,
                                                                                                                           ({ Kind = MirClosedThunk(_,
                                                                                                                                                    captures,
                                                                                                                                                    _,
                                                                                                                                                    _,
                                                                                                                                                    _) } as value)) | MirStoreLocal(_,
                                                                                                                                                                                    ({ Kind = MirClosedThunk(_,
                                                                                                                                                                                                             captures,
                                                                                                                                                                                                             _,
                                                                                                                                                                                                             _,
                                                                                                                                                                                                             _) } as value)))) when
                    not captures.IsEmpty
                    ->
                    Some value
                | _ -> None)

        let expectAsyncRejection description rewrite =
            let forged = rewrite valid

            match Pipeline.tryAdmitUnchecked builtins forged with
            | Error problem -> Assert.Contains("MIR051", problem)
            | Ok _ -> failwith $"CodegenReady admitted captured closure environment through {description}"

        expectAsyncRejection "a nested fixed-array value" (fun body ->
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | (MirInitializeLocal(local,
                                                                      ({ Kind = MirClosedThunk(_, captures, _, _, _) } as value)) | (MirInitializeLocal(local,
                                                                                                                                                        ({ Kind = MirClosedThunk(_,
                                                                                                                                                                                 captures,
                                                                                                                                                                                 _,
                                                                                                                                                                                 _,
                                                                                                                                                                                 _) } as value)) | MirStoreLocal(local,
                                                                                                                                                                                                                 ({ Kind = MirClosedThunk(_,
                                                                                                                                                                                                                                          captures,
                                                                                                                                                                                                                                          _,
                                                                                                                                                                                                                                          _,
                                                                                                                                                                                                                                          _) } as value)))) when
                                                    not captures.IsEmpty
                                                    ->
                                                    MirStoreLocal(
                                                        local,
                                                        { Kind = MirFixedArrayValue [ value ]
                                                          Type = value.Type }
                                                    )
                                                | instruction -> instruction) }) }) })

        expectAsyncRejection "a field store" (fun body ->
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | (MirInitializeLocal(local,
                                                                      ({ Kind = MirClosedThunk(_, captures, _, _, _) } as value)) | (MirInitializeLocal(local,
                                                                                                                                                        ({ Kind = MirClosedThunk(_,
                                                                                                                                                                                 captures,
                                                                                                                                                                                 _,
                                                                                                                                                                                 _,
                                                                                                                                                                                 _) } as value)) | MirStoreLocal(local,
                                                                                                                                                                                                                 ({ Kind = MirClosedThunk(_,
                                                                                                                                                                                                                                          captures,
                                                                                                                                                                                                                                          _,
                                                                                                                                                                                                                                          _,
                                                                                                                                                                                                                                          _) } as value)))) when
                                                    not captures.IsEmpty
                                                    ->
                                                    MirStoreField(local, [], value)
                                                | instruction -> instruction) }) }) })

        expectAsyncRejection "a terminator return" (fun body ->
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if
                            function'.Execution = Suspending
                            && (function'.Blocks
                                |> List.exists (fun block ->
                                    block.Instructions
                                    |> List.exists (function
                                        | (MirInitializeLocal(_, { Kind = MirClosedThunk(_, captures, _, _, _) }) | MirStoreLocal(_,
                                                                                                                                  { Kind = MirClosedThunk(_,
                                                                                                                                                          captures,
                                                                                                                                                          _,
                                                                                                                                                          _,
                                                                                                                                                          _) })) ->
                                            not captures.IsEmpty
                                        | _ -> false)))
                        then
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.mapi (fun index block ->
                                        if index = 0 then
                                            { block with
                                                Terminator = Some(MirReturn capturedClosure) }
                                        else
                                            block) }
                        else
                            function') })

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``captured closures used by immediate Direct calls remain valid in suspending bodies``() =
        Helpers.codegenReadySource
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Apply(func action(): i32): i32 { return action(); } func Run(waiter: erased Waiter): i32 { let captured = 20; let before = Apply([captured] || captured); let resumed = await waiter.Wait(); return before + Apply([captured] || captured + 22) + resumed - 42; } export func Main(): i32 { return 42; }"
        |> ignore

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``aliased closure versions retain distinct frame environments``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(waiter: erased Waiter): i32 { let a = 20; let b = 22; var first: scoped func(): i32 = [a] || a; let alias: scoped func(): i32 = first; first = [b] || b; let resumed = await waiter.Wait(); resumed; return alias() + first(); } export func Main(): i32 { return 42; }"

        let plan =
            ready
            |> Abi.plan Helpers.target
            |> Helpers.get
            |> _.Runtime.AsyncFunctions
            |> Map.values
            |> Seq.find (fun plan ->
                plan.Fields
                |> List.exists (fun field ->
                    match field.Role with
                    | ClosureEnvironment _ -> true
                    | _ -> false))

        Assert.Equal(
            2,
            plan.Fields
            |> List.filter (fun field ->
                match field.Role with
                | ClosureEnvironment _ -> true
                | _ -> false)
            |> List.length
        )

        let function': MirFunction =
            (Pipeline.value ready).Functions
            |> List.find (fun function' -> function'.Execution = Suspending)

        let retainedConstants =
            function'.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | (MirInitializeLocal(local, { Kind = MirInt32Constant value }) | (MirInitializeLocal(local,
                                                                                                      { Kind = MirInt32Constant value }) | MirStoreLocal(local,
                                                                                                                                                         { Kind = MirInt32Constant value }))) when
                    value = 20 || value = 22
                    ->
                    Some local
                | _ -> None)
            |> Set.ofList

        let retainedLocals =
            plan.Fields
            |> List.choose (fun field ->
                match field.Role with
                | RetainedLocal local -> Some local
                | _ -> None)
            |> Set.ofList

        Assert.True(Set.isSubset retainedConstants retainedLocals)

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``sequential closure versions may use distinct frame layouts``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(waiter: erased Waiter): i32 { let first = 20; let second = 22; var action: scoped func(): i32 = [first] || first; let resumed = await waiter.Wait(); let before = action() + resumed; action = [first, second] || first + second; let resumedAgain = await waiter.Wait(); return before + action() + resumedAgain; } export func Main(): i32 { return 42; }"

        let environmentSizes =
            ready
            |> Abi.plan Helpers.target
            |> Helpers.get
            |> _.Runtime.AsyncFunctions
            |> Map.values
            |> Seq.collect _.Fields
            |> Seq.choose (fun field ->
                match field.Role with
                | ClosureEnvironment _ -> Some field.Field.Size
                | _ -> None)
            |> Seq.distinct
            |> Seq.sort
            |> Seq.toList

        Assert.Equal<int list>([ 8; 16 ], environmentSizes)

    [<Fact;
      Trait("Category", "Callable");
      Trait("Category", "MIR");
      Trait("Category", "Async");
      Trait("Category", "Cleanup")>]
    member _.``owned closures keep distinct completion and cancellation environments``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; type Work = scoped func take(): i32; func Consume(take box: Box[i32]): i32 { return 1; } interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(waiter: erased Waiter, in storage: Allocator): i32 fails AllocError { let firstBox = Box[i32].Create(20); let secondBox = Box[i32].Create(22); let firstValue: Work = [take firstBox] || Consume(take firstBox); use first = take firstValue; let secondValue: Work = [take secondBox] || Consume(take secondBox); use second = take secondValue; let resumed = await waiter.Wait(); resumed; panic; } export func Main(): i32 { return 42; }"

        let body = Pipeline.value ready

        let run =
            body.Functions
            |> List.find (fun function' ->
                function'.Frame |> Option.exists (fun frame -> not frame.AwaitPoints.IsEmpty))

        let point = run.Frame.Value.AwaitPoints |> List.exactlyOne

        Assert.Equal(2, point.FrameClosureStores.Length)

        let cancellationActions =
            [ point.Cancellation.Actions.Length
              point.InvokeCancellation
              |> Option.map (_.Actions.Length)
              |> Option.defaultValue 0 ]
            |> List.max

        Assert.Equal(2, cancellationActions)

    [<Fact;
      Trait("Category", "Callable");
      Trait("Category", "MIR");
      Trait("Category", "Async");
      Trait("Category", "Cleanup")>]
    member _.``repeatable retained closure generations reject before aliasing cleanup or frame reuse``() =
        let sources =
            [ "scalar",
              "module Main; type Work = scoped func take(): i32; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(waiter: erased Waiter): i32 { var saved: Work = || 0; let discardedSaved = saved(); var current: Work = || 0; let discardedCurrent = current(); var index = 0; while index < 2 { let snapshot = index; current = [take snapshot] || snapshot; if index == 0 { saved = current; index = 1; } else { let resumed = await waiter.Wait(); resumed; return saved() + current(); } } return 0; } export func Main(): i32 { return 42; }"
              "owned",
              "module Main; type Work = scoped must_drop func take(): i32; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Consume(take resource: Resource): i32 { let value = resource.Value; resource.Close(); return value; } interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(waiter: erased Waiter): i32 { var index = 0; while index < 2 { use resource = Resource { Value: index }; let current: Work = [take resource] || Consume(take resource); if index == 0 { index = 1; } else { let resumed = await waiter.Wait(); resumed; return current(); } } return 0; } export func Main(): i32 { return 42; }" ]

        for description, source in sources do
            let context = Helpers.semanticContext ()

            let bound =
                Helpers.parse source
                |> Binding.bindModule context
                |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))

            match bound with
            | Error diagnostics ->
                Assert.Contains(
                    diagnostics,
                    // The owned generation is a `must_drop` local, which `let` cannot hold (SEM166).
                    fun diagnostic -> diagnostic.Id = (if description = "scalar" then "SEM320" else "SEM166")
                )
            | Ok _ -> failwith $"{description} loop admitted aliased closure environment generations"

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``CodegenReady permits cyclic closure storage only after the prior generation retires``() =
        let source =
            "module Main; type Work = scoped func take(): i32; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(waiter: erased Waiter): i32 { var index = 0; while index < 2 { let snapshot = index; let current: Work = [take snapshot] || snapshot; let resumed = await waiter.Wait(); resumed; let discarded = current(); index = index + 1; } return 42; } export func Main(): i32 { return 42; }"

        let ready = Helpers.codegenReadySource source
        let body = Pipeline.value ready

        let closureLocal =
            body.Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.pick (function
                | (MirInitializeLocal(local, { Kind = MirClosedThunk(_, captures, _, _, _) }) | (MirInitializeLocal(local,
                                                                                                                    { Kind = MirClosedThunk(_,
                                                                                                                                            captures,
                                                                                                                                            _,
                                                                                                                                            _,
                                                                                                                                            _) }) | MirStoreLocal(local,
                                                                                                                                                                  { Kind = MirClosedThunk(_,
                                                                                                                                                                                          captures,
                                                                                                                                                                                          _,
                                                                                                                                                                                          _,
                                                                                                                                                                                          _) }))) when
                    not captures.IsEmpty
                    ->
                    Some local
                | _ -> None)

        let mutable changed = false

        let retain (value: MirValue) =
            match value.Kind with
            | MirTransfer(true, cleanup, ({ Kind = MirLoadLocal local } as loaded)) when local = closureLocal ->
                changed <- true

                { value with
                    Kind = MirTransfer(false, cleanup, loaded) }
            | MirPass(index, Take, true, cleanup, ({ Kind = MirLoadLocal local } as loaded)) when local = closureLocal ->
                changed <- true

                { value with
                    Kind = MirPass(index, Take, false, cleanup, loaded) }
            | _ -> value

        let forge (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | MirEvaluate value -> MirEvaluate(retain value)
                                                | (MirInitializeLocal(local, value) | (MirInitializeLocal(local, value) | MirStoreLocal(local,
                                                                                                                                        value))) ->
                                                    MirStoreLocal(local, retain value)
                                                | instruction -> instruction)
                                        Terminator =
                                            block.Terminator
                                            |> Option.map (function
                                                | MirCallableInvoke(callable, arguments, success, failure, panic) ->
                                                    MirCallableInvoke(
                                                        retain callable,
                                                        arguments,
                                                        success,
                                                        failure,
                                                        panic
                                                    )
                                                | terminator -> terminator) }) }) }

        match Pipeline.tryAdmitCodegenReadyUnchecked forge ready with
        | Error problem ->
            Assert.True(changed)
            Assert.Contains("MIR051", problem)
        | Ok _ -> failwith "CodegenReady admitted a retained closure generation across its backedge"

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``async frame rejects conflicting retained closure layouts``() =
        let admitted =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(waiter: erased Waiter): i32 { let captured = 41; let action: scoped func(): i32 = [captured] || captured; let resumed = await waiter.Wait(); return action() + resumed; } export func Main(): i32 { return 42; }"

        let ready = Pipeline.value admitted
        let builtins = Pipeline.builtins admitted

        let run =
            ready.Functions
            |> List.find (fun function' ->
                function'.Blocks
                |> List.exists (fun block ->
                    block.Instructions
                    |> List.exists (function
                        | (MirInitializeLocal(_, { Kind = MirClosedThunk(_, captures, _, _, _) }) | MirStoreLocal(_,
                                                                                                                  { Kind = MirClosedThunk(_,
                                                                                                                                          captures,
                                                                                                                                          _,
                                                                                                                                          _,
                                                                                                                                          _) })) ->
                            not captures.IsEmpty
                        | _ -> false)))

        let forged =
            { run with
                Blocks =
                    run.Blocks
                    |> List.map (fun block ->
                        { block with
                            Instructions =
                                block.Instructions
                                |> List.collect (function
                                    | (MirInitializeLocal(local,
                                                          ({ Kind = MirClosedThunk(target,
                                                                                   (field, capture) :: captures,
                                                                                   resultType,
                                                                                   failureType,
                                                                                   cleanup) } as stored)) | MirStoreLocal(local,
                                                                                                                          ({ Kind = MirClosedThunk(target,
                                                                                                                                                   (field,
                                                                                                                                                    capture) :: captures,
                                                                                                                                                   resultType,
                                                                                                                                                   failureType,
                                                                                                                                                   cleanup) } as stored))) ->
                                        let conflicting =
                                            { stored with
                                                Kind =
                                                    MirClosedThunk(
                                                        target,
                                                        (field, { capture with Type = builtins.I64 }) :: captures,
                                                        resultType,
                                                        failureType,
                                                        cleanup
                                                    ) }

                                        [ MirStoreLocal(local, stored); MirStoreLocal(local, conflicting) ]
                                    | instruction -> [ instruction ]) }) }

        let forgedReady =
            { ready with
                Functions =
                    ready.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId = forged.FunctionId then
                            forged
                        else
                            function') }

        match Pipeline.tryAdmitUnchecked builtins forgedReady with
        | Error problem -> Assert.Contains("MIR051", problem)
        | Ok _ -> failwith "CodegenReady admitted conflicting retained closure layouts"

    [<Fact; Trait("Category", "MIR"); Trait("Category", "Async"); Trait("Category", "Cleanup")>]
    member _.``sealed authority authenticates exact async cancellation cleanup and reclaim plans``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Alternate(take value: Resource) [noalloc, no_panic, no_trap] { value.Close(); return; } func Consume(take box: Box[i32]): i32 { return 1; } func Run(waiter: erased Waiter, in storage: Allocator): i32 fails AllocError { use firstResource = Resource { Value: 1 }; use secondResource = Resource { Value: 2 }; let firstBox = Box[i32].Create(20); let secondBox = Box[i32].Create(22); let resumed = await waiter.Wait(); firstResource.Close(); secondResource.Close(); return Consume(take firstBox) + Consume(take secondBox) + resumed; } export func Main(): i32 { return 42; }"

        let body = Pipeline.value ready

        let target, plan =
            body.Functions
            |> List.pick (fun function' ->
                function'.Frame
                |> Option.bind (fun frame ->
                    frame.AwaitPoints
                    |> List.tryPick (fun point ->
                        if
                            point.Cancellation.Actions.Length >= 2
                            && point.Cancellation.Reclaims.Length >= 2
                        then
                            Some(function'.FunctionId, point.Cancellation)
                        else
                            None)))

        let originalCleanupTarget, cleanupType =
            plan.Actions
            |> List.pick (function
                | MirStaticCleanup(_, typeId, cleanup) -> Some(cleanup, typeId)
                | _ -> None)

        let alternateCleanupTarget =
            body.Functions
            |> List.find (fun function' ->
                function'.FunctionId <> originalCleanupTarget
                && (function'.Parameters |> List.map _.Mode) = [ Take ]
                && (function'.Parameters |> List.map _.Type) = [ cleanupType ]
                && function'.ResultType = (Pipeline.builtins ready).Unit
                && function'.FailureType.IsNone)
            |> _.FunctionId

        let forge rewrite =
            fun (current: UncheckedMir) ->
                { current with
                    Functions =
                        current.Functions
                        |> List.map (fun function' ->
                            if function'.FunctionId <> target then
                                function'
                            else
                                { function' with
                                    Frame =
                                        function'.Frame
                                        |> Option.map (fun frame ->
                                            { AwaitPoints =
                                                frame.AwaitPoints
                                                |> List.map (fun point ->
                                                    { point with
                                                        Cancellation = rewrite point.Cancellation
                                                        InvokeCancellation =
                                                            point.InvokeCancellation |> Option.map rewrite }) })
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions =
                                                    block.Instructions
                                                    |> List.map (function
                                                        | MirSuspendPoint(point,
                                                                          invoke,
                                                                          live,
                                                                          pending,
                                                                          cancellation,
                                                                          invokeCancellation) ->
                                                            MirSuspendPoint(
                                                                point,
                                                                invoke,
                                                                live,
                                                                pending,
                                                                rewrite cancellation,
                                                                invokeCancellation |> Option.map rewrite
                                                            )
                                                        | instruction -> instruction) }) }) }

        let exactRejection description rewrite =
            match Pipeline.tryAdmitCodegenReadyUnchecked (forge rewrite) ready with
            | Error problem -> Assert.Contains("MIR063", problem)
            | Ok _ -> failwith $"sealed authority admitted {description} cancellation forgery"

        exactRejection "omitted cleanup" (fun current ->
            { current with
                Origins = []
                Actions = [] })

        exactRejection "extra cleanup" (fun current ->
            let _, action = current.Origins.Head

            let extraId =
                current.Origins
                |> List.choose (function
                    | MirRegisteredCleanup cleanupId, _ -> Some(CleanupId.value cleanupId)
                    | _ -> None)
                |> List.append [ 0 ]
                |> List.max
                |> fun value -> MirRegisteredCleanup(CleanupId.create (value + 1000000))

            { current with
                Origins = current.Origins @ [ extraId, action ]
                Actions = current.Actions @ [ action ] })

        exactRejection "reordered cleanup" (fun current ->
            { current with
                Origins = List.rev current.Origins
                Actions = List.rev current.Actions })

        exactRejection "same-signature cleanup target substitution" (fun current ->
            let replace =
                function
                | MirStaticCleanup(local, typeId, cleanup) when cleanup = originalCleanupTarget ->
                    MirStaticCleanup(local, typeId, alternateCleanupTarget)
                | action -> action

            { current with
                Origins =
                    current.Origins
                    |> List.map (fun (cleanupId, action) -> cleanupId, replace action)
                Actions = current.Actions |> List.map replace })

        exactRejection "omitted storage reclaim" (fun current ->
            { current with
                ReclaimOrigins = []
                Reclaims = [] })

        exactRejection "extra storage reclaim" (fun current ->
            { current with
                ReclaimOrigins = current.ReclaimOrigins @ [ current.ReclaimOrigins.Head ]
                Reclaims = current.Reclaims @ [ current.Reclaims.Head ] })

        exactRejection "reordered storage reclaim" (fun current ->
            { current with
                ReclaimOrigins = List.rev current.ReclaimOrigins
                Reclaims = List.rev current.Reclaims })

    [<Fact; Trait("Category", "MIR"); Trait("Category", "Async"); Trait("Category", "Cleanup")>]
    member _.``async precommit rollback authenticates distinct same-type ownership sites``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } interface Waiter { func Wait(self, take first: Resource, take second: Resource): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(waiter: erased Waiter, take first: Resource, take second: Resource): i32 { return await waiter.Wait(take first, take second); } export func Main(): i32 { return 42; }"

        let body = Pipeline.value ready

        let target, plan =
            body.Functions
            |> List.pick (fun function' ->
                function'.Frame
                |> Option.bind (fun frame ->
                    frame.AwaitPoints
                    |> List.tryPick (fun point ->
                        let canonical =
                            point.Cancellation.Origins
                            |> List.choose (function
                                | MirCanonicalLocalCleanup(local, typeId), action -> Some(local, typeId, action)
                                | _ -> None)

                        if canonical.Length = 2 then
                            Some(function'.FunctionId, point.Cancellation)
                        else
                            None)))

        let forge rewrite =
            fun (current: UncheckedMir) ->
                { current with
                    Functions =
                        current.Functions
                        |> List.map (fun function' ->
                            if function'.FunctionId <> target then
                                function'
                            else
                                { function' with
                                    Frame =
                                        function'.Frame
                                        |> Option.map (fun frame ->
                                            { AwaitPoints =
                                                frame.AwaitPoints
                                                |> List.map (fun point ->
                                                    { point with
                                                        Cancellation = rewrite point.Cancellation }) })
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions =
                                                    block.Instructions
                                                    |> List.map (function
                                                        | MirSuspendPoint(point,
                                                                          invoke,
                                                                          live,
                                                                          pending,
                                                                          cancellation,
                                                                          invokeCancellation) ->
                                                            MirSuspendPoint(
                                                                point,
                                                                invoke,
                                                                live,
                                                                pending,
                                                                rewrite cancellation,
                                                                invokeCancellation
                                                            )
                                                        | instruction -> instruction) }) }) }

        let reject description rewrite =
            match Pipeline.tryAdmitCodegenReadyUnchecked (forge rewrite) ready with
            | Error problem -> Assert.Contains("MIR063", problem)
            | Ok _ -> failwith $"sealed authority admitted {description} canonical rollback forgery"

        let canonical =
            plan.Origins
            |> List.choose (function
                | MirCanonicalLocalCleanup(local, typeId), action -> Some(local, typeId, action)
                | _ -> None)

        Assert.Equal(2, canonical.Length)
        Assert.Equal(2, canonical |> List.map (fun (local, _, _) -> local) |> Set.ofList |> Set.count)

        let rollbackType = canonical.Head |> fun (_, typeId, _) -> typeId

        let expectedRollbackOrder =
            body.Functions
            |> List.find (fun function' -> function'.FunctionId = target)
            |> _.Parameters
            |> List.choose (fun parameter ->
                if parameter.Mode = Take && parameter.Type = rollbackType then
                    Some parameter.LocalId
                else
                    None)
            |> List.rev

        Assert.Equal<LocalId list>(expectedRollbackOrder, canonical |> List.map (fun (local, _, _) -> local))

        reject "wrong ownership site" (fun current ->
            let local, typeId, _ = canonical.Head

            let replacement =
                MirCanonicalLocalCleanup(LocalId.create (LocalId.value local + 1000000), typeId)

            { current with
                Origins =
                    current.Origins
                    |> List.map (fun (origin, action) ->
                        match origin with
                        | MirCanonicalLocalCleanup(actual, _) when actual = local -> replacement, action
                        | _ -> origin, action) })

        reject "duplicated same-type ownership site" (fun current ->
            let firstOrigin, _ =
                current.Origins
                |> List.find (
                    fst
                    >> function
                        | MirCanonicalLocalCleanup _ -> true
                        | _ -> false
                )

            { current with
                Origins =
                    current.Origins
                    |> List.map (fun (origin, action) ->
                        match origin with
                        | MirCanonicalLocalCleanup _ -> firstOrigin, action
                        | _ -> origin, action) })

        reject "swapped ownership-site actions" (fun current ->
            let canonicalActions =
                current.Origins
                |> List.choose (function
                    | MirCanonicalLocalCleanup _, action -> Some action
                    | _ -> None)
                |> List.rev

            let mutable index = 0

            { current with
                Origins =
                    current.Origins
                    |> List.map (fun (origin, action) ->
                        match origin with
                        | MirCanonicalLocalCleanup _ ->
                            let replacement = canonicalActions[index]
                            index <- index + 1
                            origin, replacement
                        | _ -> origin, action) })

    [<Fact; Trait("Category", "MIR"); Trait("Category", "Async"); Trait("Category", "Cleanup")>]
    member _.``async precommit rollback authenticates a field-qualified ownership place``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } struct Holder { Value: Resource; } interface Waiter { func Wait(self, take value: Resource): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(waiter: erased Waiter, take holder: Holder): i32 { return await waiter.Wait(take holder.Value); } export func Main(): i32 { return 42; }"

        let body = Pipeline.value ready

        let target, place =
            body.Functions
            |> List.pick (fun function' ->
                function'.Frame
                |> Option.bind (fun frame ->
                    frame.AwaitPoints
                    |> List.tryPick (fun point ->
                        point.Cancellation.Origins
                        |> List.tryPick (function
                            | MirCanonicalPlaceCleanup place, MirStaticPlaceCleanup(actionPlace, _) when
                                place = actionPlace
                                ->
                                Some(function'.FunctionId, place)
                            | _ -> None))))

        Assert.Single(place.FieldPath) |> ignore

        let forge rewrite =
            fun (current: UncheckedMir) ->
                let rewritePlan (plan: MirCancellationPlan) =
                    { plan with
                        Origins =
                            plan.Origins
                            |> List.map (fun (origin, action) ->
                                match origin, action with
                                | MirCanonicalPlaceCleanup actual, MirStaticPlaceCleanup(actionPlace, cleanup) when
                                    actual = place && actionPlace = place
                                    ->
                                    let replacement = rewrite place
                                    MirCanonicalPlaceCleanup replacement, MirStaticPlaceCleanup(replacement, cleanup)
                                | _ -> origin, action)
                        Actions =
                            plan.Actions
                            |> List.map (function
                                | MirStaticPlaceCleanup(actual, cleanup) when actual = place ->
                                    MirStaticPlaceCleanup(rewrite place, cleanup)
                                | action -> action) }

                { current with
                    Functions =
                        current.Functions
                        |> List.map (fun function' ->
                            if function'.FunctionId <> target then
                                function'
                            else
                                { function' with
                                    Frame =
                                        function'.Frame
                                        |> Option.map (fun frame ->
                                            { AwaitPoints =
                                                frame.AwaitPoints
                                                |> List.map (fun point ->
                                                    { point with
                                                        Cancellation = rewritePlan point.Cancellation
                                                        InvokeCancellation =
                                                            point.InvokeCancellation |> Option.map rewritePlan }) })
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions =
                                                    block.Instructions
                                                    |> List.map (function
                                                        | MirSuspendPoint(point,
                                                                          invoke,
                                                                          live,
                                                                          pending,
                                                                          cancellation,
                                                                          invokeCancellation) ->
                                                            MirSuspendPoint(
                                                                point,
                                                                invoke,
                                                                live,
                                                                pending,
                                                                rewritePlan cancellation,
                                                                invokeCancellation |> Option.map rewritePlan
                                                            )
                                                        | instruction -> instruction) }) }) }

        let reject description rewrite =
            match Pipeline.tryAdmitCodegenReadyUnchecked (forge rewrite) ready with
            | Error problem -> Assert.Contains("MIR063", problem)
            | Ok _ -> failwith $"sealed authority admitted a forged rollback {description}"

        reject "field path" (fun current ->
            let owner, field = current.FieldPath.Head

            { current with
                FieldPath = [ owner, FieldId.create (FieldId.value field + 1000000) ] })

        reject "field type" (fun current ->
            { current with
                Type = TypeId.create (TypeId.value current.Type + 1000000) })

    [<Fact; Trait("Category", "MIR"); Trait("Category", "Async"); Trait("Category", "Cleanup")>]
    member _.``async precommit rollback authenticates a field-qualified storage reclaim``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; struct Holder { Value: List[i32]; } interface Waiter { func Wait(self, take value: List[i32]): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(waiter: erased Waiter, take holder: Holder): i32 { return await waiter.Wait(take holder.Value); } export func Main(): i32 { return 42; }"

        let body = Pipeline.value ready

        let reclaim =
            body.Functions
            |> List.pick (fun function' ->
                function'.Frame
                |> Option.bind (fun frame ->
                    frame.AwaitPoints
                    |> List.tryPick (fun point ->
                        point.Cancellation.Reclaims
                        |> List.tryFind (fun place -> not place.FieldPath.IsEmpty))))

        Assert.Single(reclaim.FieldPath) |> ignore

    [<Fact; Trait("Category", "MIR"); Trait("Category", "Async"); Trait("Category", "Cleanup")>]
    member _.``partial move with an owned sibling is rejected before rollback planning``() =
        let context = Helpers.semanticContext ()

        let result =
            Helpers.parse
                "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } struct Holder { First: Resource; Second: Resource; } interface Waiter { func Wait(self, take value: Resource): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(waiter: erased Waiter, take holder: Holder): i32 { return await waiter.Wait(take holder.First); } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context

        match result with
        | Error diagnostics ->
            Assert.True(
                diagnostics
                |> List.exists (fun diagnostic ->
                    diagnostic.Id = "SEM124"
                    && diagnostic.Message = "field transfer requires consuming its single-field owner")
            )
        | Ok _ -> failwith "partial move with an owned sibling reached rollback planning"
