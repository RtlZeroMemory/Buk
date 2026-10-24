// What this file is:
// Focused tests of contract production on MIR (decision BA6, the P0-P8 schedule): result
// relations (S1a) and access summaries (P5, S1b).
// What it does:
// Checks that a recursive component converges from the bottom state, that an exhausted
// pass budget gives the conservative ceiling as an Explicit contract, that re-verification
// rejects a forged Verified contract, that an application reads its template's substituted
// contract, that a conformance member adopts its slot's contract, that an element store
// retains, that HIR holds no inferred relations or accesses, and that projection accepts
// only a contract table covering exactly the verified bodies (BKI225), and that the
// component search orders a deep chain without recursion. For access summaries: the
// binder's mode-based rule on MIR (field, element, nested pass, Take root, write token,
// defer capture), re-verification of a forged Verified summary, a stated ceiling kept
// Explicit, and SEM201 located at the access outside a stated ceiling.
// Raw call-analysis fixtures also check interface row precedence and exact panic
// propagation across a deep chain, cycles, duplicate rows and generic slots.
// Measurement regressions read real stage-qualified session reports and retain construction
// counts across generic/instantiation hits without attributing them to fresh request inference.
// Why and how:
// Source tests bind a small module, verify HIR, lower it (the scheduler runs in
// MirAdmission.lower) and read the admitted contract table, or forge one input.
// Raw owner fixtures reuse lowered record shapes and assert only their finite
// analysis products; phase admission remains covered by the source and forge tests.
namespace Buk.Tests

open Xunit
open Buk.Base
open Buk.Semantics
open Buk.Mir
open Buk.Compiler

[<Trait("Slice", "borrow")>]
type SummaryProductionTests() =
    let measurementSource shape count =
        let root = Helpers.repositoryRoot System.AppContext.BaseDirectory

        System.IO.Path.Combine(root, "tests", "fixtures", "borrow-baseline-measurements", $"{shape}-{count}.buk")
        |> System.IO.File.ReadAllText

    let reportCounters (operation: System.Text.Json.JsonElement) =
        operation.GetProperty("counters").EnumerateArray()
        |> Seq.map (fun value -> value.GetProperty("name").GetString(), value.GetProperty("value").GetInt64())
        |> Map.ofSeq

    let retainSummaryObservation directory name (queries: QueryExecutor) construction =
        let observation =
            {| construction = CompilationHost.measureCounters construction
               counters = CompilationHost.measureCounters (queries.Counters())
               requestWork = CompilationHost.measureCounters (queries.Statistics().RequestWork |> Map.toList)
               queries = queries.Records() |> List.map CompilationHost.measureQuery |> List.toArray |}

        System.IO.File.WriteAllText(
            System.IO.Path.Combine(directory, name + ".json"),
            System.Text.Json.JsonSerializer.Serialize(observation, CompilationHost.measureJsonOptions ())
        )

    let result = { Root = ResultRoot; Path = [] }

    let parameter index =
        { Root = ParameterRoot index
          Path = [] }

    let verified source =
        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        builtins, Hir.lower bound |> Hir.verify builtins |> Helpers.get

    let functionId hir name =
        (Hir.value hir).Bodies
        |> List.find (fun body -> body.Name = name)
        |> _.FunctionId

    let panicFixture () =
        let builtins, hir = verified "module Main; export func Main(): i32 { return 42; }"
        let prototype = MirLowering.lower builtins hir |> _.Functions |> List.exactlyOne
        let fid index = FunctionId.create (100000 + index)

        let row index terminator : MirFunction =
            { prototype with
                FunctionId = fid index
                BodyId = BodyId.create (100000 + index)
                Blocks =
                    [ { prototype.Blocks.Head with
                          Id = BlockId.create 0
                          Instructions = []
                          Terminator = Some terminator } ] }

        let application template instance concrete : MirFunctionApplication =
            { FunctionId = fid instance
              StableKey = prototype.StableKey
              BodyId = BodyId.create (100000 + instance)
              TemplateFunctionId = fid template
              ConcurrencyPrimitive = None
              Effects = Set.empty
              Blocking = prototype.Blocking
              Arguments = []
              GenerativeDomain = None
              LocalIds = []
              InstantiationOrigin = None
              Concrete = concrete
              Relations = RelationDescriptor.independent }

        let conformance bindings : MirConformance =
            { ConformanceId = ConformanceId.create 100000
              ParentConformanceId = None
              Parameters = []
              Constraints = []
              TargetTypeId = builtins.I32
              InterfaceId = InterfaceId.create 100000
              InterfaceArguments = []
              AssociatedTypes = []
              AssociatedConsts = []
              AssociatedRelations = []
              MethodBindings = bindings }

        builtins, fid, row, application, conformance

    let contracts source =
        let builtins, hir = verified source
        hir, Pipeline.contracts (Pipeline.lower builtins hir)

    let contractOf name source =
        let hir, table = contracts source
        table.Functions[functionId hir name]

    let pickOther =
        "module Main; func Pick(left: [u8; 4], right: [u8; 4], n: i32): Span[u8] { if n <= 0 { return left.AsSpan(); } return Other(left, right, n - 1); } func Other(left: [u8; 4], right: [u8; 4], n: i32): Span[u8] { if n <= 0 { return right.AsSpan(); } return Pick(left, right, n - 1); } export func Main(): i32 { return 42; }"

    let borrowedSources (contract: AdmittedContract) =
        RelationDescriptor.relations contract.Relations
        |> List.collect (function
            | SharedBorrow({ Root = ResultRoot }, sources) -> sources |> List.map _.Root
            | _ -> [])
        |> Set.ofList

    [<Fact; Trait("Category", "MIR")>]
    member _.``panic closure propagates a reverse ten thousand function chain``() =
        let _, fid, row, _, _ = panicFixture ()
        let count = 10000

        let rows =
            List.init count (fun index ->
                row
                    index
                    (if index = count - 1 then
                         MirPanic
                     else
                         MirInvoke(fid (index + 1), [], BlockId.create 1, BlockId.create 2)))

        let functions, slots = MirCallContracts.panicSummary Map.empty rows [] [] []
        Assert.Equal<Set<FunctionId>>(Set.ofList [ for index in 0 .. count - 1 -> fid index ], functions)
        Assert.Empty slots

    [<Fact; Trait("Category", "MIR")>]
    member _.``panic slot applications expand one level until independently activated``() =
        let builtins, fid, row, application, conformance = panicFixture ()

        let binding slot target =
            { Slot = fid slot
              Target = fid target
              Kind = ExplicitFulfillment }

        let call index slot =
            row
                index
                (MirInterfaceInvokeNoPanic(builtins.I32, InterfaceId.create 100000, fid slot, [], BlockId.create 1, []))

        let rows = [ row 0 MirPanic; call 1 10; call 2 11; call 3 12 ]
        let applications = [ application 10 11 false; application 11 12 true ]

        let firstFunctions, firstSlots =
            MirCallContracts.panicSummary Map.empty rows [] applications [ conformance [ binding 10 0 ] ]

        Assert.Equal<Set<FunctionId>>(Set.ofList [ fid 0; fid 1; fid 2 ], firstFunctions)
        Assert.Equal<Set<FunctionId>>(Set.ofList [ fid 10; fid 11 ], firstSlots)

        let extended =
            rows @ [ row 4 (MirInvoke(fid 0, [], BlockId.create 1, BlockId.create 2)) ]

        let functions, slots =
            MirCallContracts.panicSummary
                Map.empty
                extended
                []
                applications
                [ conformance [ binding 10 0; binding 11 4 ] ]

        Assert.Equal<Set<FunctionId>>(Set.ofList [ fid 0; fid 1; fid 2; fid 3; fid 4 ], functions)
        Assert.Equal<Set<FunctionId>>(Set.ofList [ fid 10; fid 11; fid 12 ], slots)

    [<Fact; Trait("Category", "MIR")>]
    member _.``panic application parents activate only after an actual function event``() =
        let builtins, fid, row, application, conformance = panicFixture ()

        let caller =
            row 3 (MirInterfaceInvokeNoPanic(builtins.I32, InterfaceId.create 100000, fid 10, [], BlockId.create 1, []))

        let rows = [ row 2 MirPanic; caller ]
        let applications = [ application 0 1 true; application 1 2 true ]

        let bindings =
            [ { Slot = fid 10
                Target = fid 0
                Kind = ExplicitFulfillment } ]

        let functions, slots =
            MirCallContracts.panicSummary Map.empty rows [] applications [ conformance bindings ]

        Assert.Equal<Set<FunctionId>>(Set.singleton (fid 2), functions)
        Assert.Empty slots

        let withCaller =
            rows @ [ row 1 (MirInvoke(fid 2, [], BlockId.create 1, BlockId.create 2)) ]

        let functions, slots =
            MirCallContracts.panicSummary Map.empty withCaller [] applications [ conformance bindings ]

        Assert.Equal<Set<FunctionId>>(Set.ofList [ fid 1; fid 2; fid 3 ], functions)
        Assert.Equal<Set<FunctionId>>(Set.singleton (fid 10), slots)
        Assert.DoesNotContain(fid 0, functions)

    [<Fact; Trait("Category", "MIR")>]
    member _.``panic imports and duplicate application rows preserve every raw binding target``() =
        let builtins, fid, row, application, conformance = panicFixture ()
        let prototype = row 20 MirTrap

        let imported mayPanic : MirImportedFunction =
            { FunctionId = fid 20
              Name = "Imported"
              LinkName = "Imported"
              Ffi = None
              UnsafeCallerObligation = prototype.UnsafeCallerObligation
              OwnerTypeId = prototype.OwnerTypeId
              ConcurrencyPrimitive = prototype.ConcurrencyPrimitive
              RuntimeLinkRole = prototype.RuntimeLinkRole
              IsCleanup = prototype.IsCleanup
              HasReceiver = prototype.HasReceiver
              ParameterRoles = prototype.Parameters |> List.map _.Role
              ParameterModes = prototype.Parameters |> List.map _.Mode
              ParameterTypes = prototype.Parameters |> List.map _.Type
              TakeFailureDispositions = prototype.TakeFailureDispositions
              ResultType = prototype.ResultType
              FailureType = prototype.FailureType
              Pure = prototype.Pure
              NoAlloc = prototype.NoAlloc
              NonBlocking = prototype.NonBlocking
              Effects = prototype.Effects
              Blocking = prototype.Blocking
              MayPanic = mayPanic
              MayTrap = false
              Execution = prototype.Execution
              AsyncAbiDigest = None
              Relations = prototype.Relations
              AccessSummary = prototype.AccessSummary
              OpaqueAccess = None
              StatedRelations = false }

        let falseOnly =
            { (imported false) with
                FunctionId = fid 21 }

        let success = BlockId.create 1
        let failure = BlockId.create 2

        let iface slot =
            MirInterfaceInvokeNoPanic(builtins.I32, InterfaceId.create 100000, fid slot, [], success, [])

        let rows =
            [ prototype
              row 1 (MirInvoke(fid 20, [], success, failure))
              row 2 (iface 10)
              row 3 (iface 11)
              row 4 (MirInvoke(fid 21, [], success, failure)) ]

        let applications = [ application 100 20 false; application 200 20 true ]

        let conformances =
            [ conformance
                  [ { Slot = fid 10
                      Target = fid 100
                      Kind = DefaultFulfillment } ]
              conformance
                  [ { Slot = fid 11
                      Target = fid 200
                      Kind = InherentFulfillment } ] ]

        for imports in
            [ [ imported true; imported false; falseOnly ]
              [ imported false; imported true; falseOnly ] ] do
            for applications in [ applications; List.rev applications ] do
                let functions, slots =
                    MirCallContracts.panicSummary Map.empty rows imports applications conformances

                Assert.Equal<Set<FunctionId>>(Set.ofList [ fid 1; fid 2; fid 3; fid 20 ], functions)
                Assert.Equal<Set<FunctionId>>(Set.ofList [ fid 10; fid 11 ], slots)

    [<Fact; Trait("Category", "MIR")>]
    member _.``panic analysis keeps raw seeds call variants initializers duplicate rows and unreachable blocks``() =
        let builtins, fid, row, _, conformance = panicFixture ()
        let success = BlockId.create 1
        let failure = BlockId.create 2
        let panic = BlockId.create 3
        let iface = InterfaceId.create 100000

        let value: MirValue =
            { Type = builtins.I32
              Kind = MirInt32Constant 0 }

        let initializer = Some { Initializer = fid 0; Panic = None }

        let rows =
            [ row 0 MirPanic
              row 1 (MirInvoke(fid 0, [], success, failure))
              row 2 (MirInvokePanic(fid 0, [], success, panic))
              row 3 (MirInvokeFailurePanic(fid 0, [], success, failure, panic))
              row 4 (MirInvokeNoPanic(fid 0, [], success))
              row 5 (MirInterfaceInvoke(builtins.I32, iface, fid 100, [], success, failure, []))
              row 6 (MirInterfaceInvokeNoPanic(builtins.I32, iface, fid 100, [], success, []))
              row 7 (MirInterfaceInvokePanic(builtins.I32, iface, fid 100, [], success, panic, []))
              row 8 (MirInterfaceInvokeFailurePanic(builtins.I32, iface, fid 100, [], success, failure, panic, []))
              row 9 (MirBoxCreate(builtins.I32, builtins.I32, [], success, failure, initializer))
              row 10 (MirSystemBoxAllocate(builtins.I32, builtins.I32, [], success, failure, initializer))
              row 11 (MirBoxCreate(builtins.I32, builtins.I32, [], success, failure, None))
              row 12 (MirSystemBoxAllocate(builtins.I32, builtins.I32, [], success, failure, None))
              row 13 MirTrap
              row 14 (MirCheckedBinary(value, MirAdd, value, builtins.I32, success, panic))
              row 15 (MirCheckedRefCount(MirSharedDowngrade, value, builtins.I32, success, panic))
              row
                  16
                  (MirCheckedBinaryFailure(
                      value,
                      MirAdd,
                      value,
                      builtins.I32,
                      builtins.I32,
                      CaseId.create 1,
                      CaseId.create 2,
                      success,
                      failure,
                      None,
                      None
                  ))
              row
                  17
                  (MirCallableInvoke(
                      { value with
                          Kind = MirFunctionAddress(fid 0) },
                      [],
                      success,
                      None,
                      None
                  )) ]

        let instructions index contents =
            let function' = row index MirTrap

            { function' with
                Blocks =
                    [ { function'.Blocks.Head with
                          Instructions = contents } ] }

        let scratch =
            { value with
                Kind = MirScratchAllocator(LocalId.create 9, KnownExtent 8UL) }

        let checkedIndex =
            { value with
                Kind = MirBinary(value, MirFixedArrayIndex, value) }

        let rows =
            rows
            @ [ instructions 18 [ MirStoreLocal(LocalId.create 1, scratch) ]
                instructions 19 [ MirSnapshotLocal(LocalId.create 1, scratch) ]
                instructions 20 [ MirEvaluate { value with Kind = MirCall(fid 0, []) } ]
                row 21 (MirInvokeNoPanic(fid 0, [ checkedIndex ], success)) ]

        let binding =
            { Slot = fid 100
              Target = fid 0
              Kind = ExplicitFulfillment }

        let functions, slots =
            MirCallContracts.panicSummary Map.empty rows [] [] [ conformance [ binding ] ]

        Assert.Equal<Set<FunctionId>>(
            Set.ofList [ for index in [ 0; 1; 2; 3; 5; 6; 7; 8; 9; 10; 14; 15; 18; 21 ] -> fid index ],
            functions
        )

        Assert.Equal<Set<FunctionId>>(Set.singleton (fid 100), slots)

        let cyclic =
            [ row 30 (MirInvoke(fid 31, [], success, failure))
              row 31 (MirInvoke(fid 30, [], success, failure)) ]

        let functions, slots = MirCallContracts.panicSummary Map.empty cyclic [] [] []
        Assert.Empty functions
        Assert.Empty slots

        let seed =
            { cyclic[1].Blocks.Head with
                Id = BlockId.create 99
                Terminator = Some MirPanic }

        let seeded =
            [ cyclic[0]
              { cyclic[1] with
                  Blocks = cyclic[1].Blocks @ [ seed ] } ]

        Assert.Equal<Set<FunctionId>>(
            Set.ofList [ fid 30; fid 31 ],
            MirCallContracts.panicSummary Map.empty seeded [] [] [] |> fst
        )

        for duplicates in [ [ row 0 MirTrap; row 0 MirPanic ]; [ row 0 MirPanic; row 0 MirTrap ] ] do
            Assert.Equal<Set<FunctionId>>(
                Set.ofList [ fid 0; fid 1 ],
                MirCallContracts.panicSummary Map.empty (duplicates @ [ rows[1] ]) [] [] []
                |> fst
            )

    [<Fact; Trait("Category", "MIR")>]
    member _.``interface contract index preserves first rows missing recipes and one step fallback``() =
        let builtins, hir =
            verified
                "module Main; interface Reader { func Read[M](self, value: M): i32; } struct Cell[A] { Value: A; func Read[M](self, value: M): i32 { return 42; } } conform Cell[i32] to Reader; export func Main(): i32 { return 42; }"

        let interface' = MirLowering.lower builtins hir |> _.Interfaces |> List.exactlyOne
        let prototype = List.exactlyOne interface'.Methods
        Assert.NotEmpty prototype.Parameters
        let fid index = FunctionId.create (100000 + index)

        let first =
            { prototype with
                FunctionId = fid 1
                NoPanic = true }

        let within = { first with NoPanic = false }

        let across =
            { first with
                NoAlloc = not first.NoAlloc }

        let direct = { prototype with FunctionId = fid 2 }

        let left =
            { interface' with
                Methods = [ first; within ] }

        let right =
            { interface' with
                InterfaceId = InterfaceId.create 100000
                Methods = [ across; direct ] }

        let application index template concrete : MirFunctionApplication =
            { FunctionId = fid index
              StableKey =
                Buk.Semantics.FunctionKeys.declared (
                    Buk.Semantics.StableKey.create $"test/main/function/application{index}"
                    |> Result.defaultWith failwith
                )
              BodyId = BodyId.create (100000 + index)
              TemplateFunctionId = fid template
              ConcurrencyPrimitive = None
              Effects = Set.empty
              Blocking = prototype.Blocking
              Arguments = []
              GenerativeDomain = None
              LocalIds = []
              InstantiationOrigin = None
              Concrete = concrete
              Relations = RelationDescriptor.independent }

        let applications =
            [ application 2 999 true
              application 2 1 true
              application 3 999 true
              application 3 1 true
              application 4 5 true
              application 5 1 true
              application 6 1 false
              application 7 1 true
              application 7 2 true ]

        let index = MirFacts.interfaceSlotIndex [ left; right ] applications

        let lookup index id =
            MirFacts.interfaceSlotMethod index (fid id)

        let found id = lookup index id |> Option.get
        Assert.Same(first, found 1)
        Assert.Same(direct, found 2)
        Assert.True(lookup index 3 |> Option.isNone)
        Assert.True(lookup index 4 |> Option.isNone)
        Assert.Same(first, found 5)
        Assert.Same(first, found 6)
        Assert.Same(first, found 7)
        Assert.True(lookup index 8 |> Option.isNone)

        let reordered = MirFacts.interfaceSlotIndex [ right; left ] applications
        Assert.Same(across, lookup reordered 1 |> Option.get)

        let reorderedWithin =
            MirFacts.interfaceSlotIndex
                [ { left with
                      Methods = [ within; first ] }
                  right ]
                applications

        Assert.Same(within, lookup reorderedWithin 1 |> Option.get)
        Assert.True(lookup (MirFacts.interfaceSlotIndex [] []) 1 |> Option.isNone)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "BorrowCore"); Trait("Category", "Query")>]
    member _.``codegen retirement preserves unchanged function facts and exact work``(retire: bool) =
        let builtins, hir = verified "module Main; export func Main(): i32 { return 42; }"
        let seed = MirLowering.lower builtins hir
        let function' = List.exactlyOne seed.Functions
        let local = LocalId.create 100

        let function' =
            if retire then
                { function' with
                    Blocks =
                        [ { function'.Blocks.Head with
                              Instructions = [ MirRetireLocal(local, builtins.I32) ] } ] }
            else
                function'

        let body =
            { seed with
                Phase = Primitive
                Functions = [ function' ] }

        let work =
            1
            + (function'.Blocks |> List.sumBy (fun block -> 1 + block.Instructions.Length))

        for maximum in 0..work do
            let queries = QueryExecutor()
            let token = System.Threading.CancellationToken.None

            let result =
                queries.Evaluate(
                    QueryKey.create<UncheckedMir> "codegen-retirement",
                    token,
                    (fun () ->
                        MirPhaseChain.apply
                            (MirWork.unmetered (fun () -> queries.CheckWork(token, "mir-work", maximum)) ignore)
                            MirPhaseChain.ready.Head
                            body),
                    StructuralFingerprint.ofValue
                )

            if maximum = work then
                let ready = result |> Helpers.get
                Assert.Equal(CodegenReady, ready.Phase)

                if retire then
                    Assert.NotSame(function', ready.Functions.Head)

                    match ready.Functions.Head.Blocks.Head.Instructions with
                    | [ MirEvaluate { Kind = MirTransfer(true, None, { Kind = MirLoadLocal target }) } ] ->
                        Assert.Equal(local, target)
                    | other -> failwithf "expected retirement transfer, got %A" other
                else
                    Assert.Same(function', ready.Functions.Head)

                Assert.Equal(int64 work, queries.Statistics().RequestWork["mir-work"])
            else
                match result with
                | Error(QueryError.Capacity capacity) -> Assert.Equal(int64 (maximum + 1), capacity.Observed)
                | other -> failwithf "expected first work crossing, got %A" other

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``a recursive component converges from the bottom to every terminating path``() =
        let hir, table = contracts pickOther

        for name in [ "Pick"; "Other" ] do
            let contract = table.Functions[functionId hir name]
            Assert.Equal(Verified, contract.RelationState)
            // Both terminating paths' sources, from both members, through the cycle.
            Assert.Equal<Set<BoundaryRoot>>(Set.ofList [ ParameterRoot 0; ParameterRoot 1 ], borrowedSources contract)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``a self-recursive path adds nothing to the least fixed point``() =
        let walk =
            contractOf
                "Walk"
                "module Main; func Walk(items: [u8; 8], other: [u8; 8], n: i32): Span[u8] { if n <= 0 { return items.AsSpan(); } return Walk(items, other, n - 1); } export func Main(): i32 { return 42; }"

        Assert.Equal(Verified, walk.RelationState)
        Assert.Equal<Set<BoundaryRoot>>(Set.ofList [ ParameterRoot 0 ], borrowedSources walk)

    [<Theory;
      InlineData("summary-ring", 1);
      InlineData("summary-ring", 2);
      InlineData("summary-ring", 8);
      InlineData("summary-ring", 32);
      InlineData("summary-chain", 1);
      InlineData("summary-chain", 2);
      InlineData("summary-chain", 8);
      InlineData("summary-chain", 32);
      Trait("Category", "BorrowCore");
      Trait("Category", "BorrowBaselineMeasurement")>]
    member _.``measurement summary counters distinguish real SCCs from call chains``(shape: string, count: int) =
        let root = Helpers.repositoryRoot System.AppContext.BaseDirectory

        let path =
            System.IO.Path.Combine(root, "tests", "fixtures", "borrow-baseline-measurements", $"{shape}-{count}.buk")

        let builtins, hir = verified (System.IO.File.ReadAllText path)

        let produced =
            MirLowering.lower builtins hir
            |> MirSummaryScheduler.produceWithWork ignore builtins

        let counts = Map.ofList produced.Counts

        let recursive =
            counts
            |> Map.filter (fun name _ -> name.StartsWith("summary-recursive-component-size-"))

        if shape = "summary-ring" then
            Assert.Equal(1L, recursive[$"summary-recursive-component-size-{count}"])
            Assert.Equal(1, recursive.Count)
        else
            Assert.Empty recursive
            Assert.Equal(int64 (count + 1), counts["summary-component-size-1"])

            Assert.False(
                counts
                |> Map.exists (fun name _ ->
                    name.StartsWith("summary-component-size-") && name <> "summary-component-size-1")
            )

        Assert.True(counts["summary-inference-passes"] > 0L)
        Assert.True(counts["summary-inference-evaluations"] >= int64 count)
        Assert.True(counts["summary-inference-work"] > 0L)
        Assert.Equal(0L, counts["summary-inference-reused-components"])

        for index in 0 .. count - 1 do
            Assert.Equal(Verified, produced.States[functionId hir $"Node{index}"].RelationState)

        Pipeline.lower builtins hir |> Pipeline.instantiate |> Helpers.get |> ignore

    [<Theory; InlineData("summary-ring"); InlineData("summary-chain"); Trait("Category", "BorrowBaselineMeasurement")>]
    member _.``measurement session reports retain actual summary prefixes and repeat deltas``(shape: string) =
        let root = Helpers.tempSourcePackage (measurementSource shape 2)
        let manifest = System.IO.Path.Combine(root, "buk.toml")
        let output = System.IO.Path.Combine(root, "summary-requests.json")
        Service.measureSessionRequests manifest output |> Helpers.get |> ignore

        use document =
            System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText output)

        let operations =
            document.RootElement.GetProperty("sessionOperations").EnumerateArray()
            |> Seq.toArray

        let cold = reportCounters operations[0]
        let repeat = reportCounters operations[1]
        Assert.Equal("cold-check", operations[0].GetProperty("label").GetString())
        Assert.Equal("retained-repeat-check", operations[1].GetProperty("label").GetString())
        Assert.Equal(0L, operations[1].GetProperty("executedQueries").GetInt64())
        Assert.True(operations[1].GetProperty("cacheHits").GetInt64() > 0L)

        Assert.Equal(
            operations[0].GetProperty("requestWork").GetRawText(),
            operations[1].GetProperty("requestWork").GetRawText()
        )

        // Include the complete support/imported-template population; Node/Main alone
        // are not the report's whole owner scope. Read the genuine generic product.
        let loaded, _ = PackageCompilation.createSession manifest |> Helpers.get
        let generic = loaded.MirGeneric() |> Helpers.get

        let histogram =
            Pipeline.reuseCounts generic
            |> List.filter (fun (name, _) ->
                name.StartsWith("summary-component-size-")
                || name.StartsWith("summary-recursive-component-size-"))
            |> List.map (fun (name, amount) -> "instantiated-" + name, amount)
            |> Map.ofList

        let actualHistogram =
            cold
            |> Map.filter (fun name _ ->
                name.StartsWith("instantiated-summary-component-size-")
                || name.StartsWith("instantiated-summary-recursive-component-size-"))

        Assert.NotEmpty histogram
        Assert.Equal<Map<string, int64>>(histogram, actualHistogram)

        if shape = "summary-ring" then
            Assert.True(cold["instantiated-summary-recursive-component-size-2"] >= 1L)
        else
            Assert.True(cold["instantiated-summary-component-size-1"] >= 3L)

        Assert.True(cold["instantiated-summary-inference-passes"] > 0L)

        for KeyValue(name, amount) in cold |> Map.filter (fun name _ -> name.StartsWith("instantiated-summary-")) do
            Assert.Equal(0L, repeat[name])
            Assert.True(amount >= 0L)

        Assert.False(cold |> Map.exists (fun name _ -> name.StartsWith("generic-summary-")))
        loaded.Queries.Release()

    [<Fact; Trait("Category", "BorrowBaselineMeasurement")>]
    member _.``measurement summary snapshots survive generic hits without fresh inference``() =
        let root = Helpers.tempSourcePackage (measurementSource "summary-ring" 2)

        let loaded, _ =
            PackageCompilation.createSession (System.IO.Path.Combine(root, "buk.toml"))
            |> Helpers.get

        let queries = QueryExecutor(measure = true, retained = true)
        let session = loaded.Candidate(loaded.Snapshot, queries)

        try
            let generic = session.MirGeneric() |> Helpers.get
            let saved = Pipeline.reuseCounts generic
            retainSummaryObservation root "summary-generic-construction" queries saved
            Assert.True((Map.ofList saved)["summary-inference-passes"] > 0L)
            queries.ResetStatistics()
            queries.BeginRequest()
            let instantiated = session.InstantiatedMir() |> Helpers.get
            let counts = queries.Counters() |> Map.ofList

            retainSummaryObservation
                root
                "summary-generic-hit-instantiation-compute"
                queries
                (Pipeline.reuseCounts instantiated)

            Assert.Equal<(string * int64) list>(saved, Pipeline.reuseCounts instantiated)

            Assert.Contains(
                queries.Records(),
                fun record -> record.Key.StartsWith("MirGeneric:") && record.Disposition = Hit
            )

            Assert.Contains(
                queries.Records(),
                fun record -> record.Key.StartsWith("InstantiateMir:") && record.Disposition = Recomputed
            )

            Assert.Equal(0L, Map.tryFind "contracts-inferred" counts |> Option.defaultValue 0L)

            for name, amount in saved do
                Assert.Equal(amount, counts["instantiated-" + name])

            let work = queries.Statistics().RequestWork
            Assert.True(work["mir-work"] > 0L)
            queries.ResetStatistics()
            queries.BeginRequest()
            let before = queries.Statistics()
            let repeated = session.InstantiatedMir() |> Helpers.get
            retainSummaryObservation root "summary-instantiation-hit" queries (Pipeline.reuseCounts repeated)
            Assert.Equal<(string * int64) list>(saved, Pipeline.reuseCounts repeated)
            Assert.Equal(0L, queries.Statistics().ExecutedQueries - before.ExecutedQueries)
            Assert.True(queries.Statistics().CacheHits > before.CacheHits)
            Assert.Equal<Map<string, int64>>(work, queries.Statistics().RequestWork)

            Assert.False(
                queries.Counters()
                |> List.exists (fun (name, _) -> name.StartsWith("instantiated-summary-"))
            )
        finally
            queries.Release()
            loaded.Queries.Release()

    // Contract inference's recursive point readers charge the owner's work budget (the
    // session's mir-work limit in production). A recursive payload and allocation graph
    // spends it; a budget that runs out fails the request closed instead of publishing
    // an empty or partial fact, and an ample budget gives the unbudgeted contracts.
    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``recursive contract inference charges the owner budget and fails closed on exhaustion``() =
        let builtins, hir =
            verified
                "module Main; struct Pair { A: Span[u8]; B: Span[u8]; } func Walk(p: Pair, n: i32, in storage: Allocator): Pair { if n <= 0 { return p; } let boxed = Box[Pair].Create(p) catch { _ => trap, }; let inner = boxed.Get(); return Walk(Pair { A: inner.B, B: inner.A }, n - 1); } export func Main(): i32 { return 42; }"

        let walk = functionId hir "Walk"
        let mutable charges = 0

        let counted =
            MirSummaryScheduler.produceWithWork
                (fun () -> charges <- charges + 1)
                builtins
                (MirLowering.lower builtins hir)

        Assert.True(charges > 0, "contract inference charged no work")

        let unbudgeted =
            MirSummaryScheduler.produceWithWork ignore builtins (MirLowering.lower builtins hir)

        Assert.Equal(unbudgeted.States[walk], counted.States[walk])

        let exhausted = charges / 2
        let mutable spent = 0

        let failure =
            Assert.Throws<System.InvalidOperationException>(fun () ->
                MirSummaryScheduler.produceWithWork
                    (fun () ->
                        spent <- spent + 1

                        if spent > exhausted then
                            raise (System.InvalidOperationException "work budget exhausted"))
                    builtins
                    (MirLowering.lower builtins hir)
                |> ignore)

        Assert.Equal("work budget exhausted", failure.Message)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``an exhausted pass budget gives the conservative ceiling as an Explicit contract``() =
        let builtins, hir = verified pickOther
        let pick = functionId hir "Pick"

        let produced =
            MirLowering.lower builtins hir
            |> MirSummaryScheduler.produceWithBudgetAndWork (MirWork.unmetered ignore ignore) (fun _ -> 0) builtins

        Assert.Equal(Explicit, produced.States[pick].RelationState)

        let ceiling =
            produced.Body.Functions
            |> List.find (fun function' -> function'.FunctionId = pick)

        // The EL1 reading of the signature: both Look aggregates as shared sources.
        Assert.Contains(
            SharedBorrow(result, [ parameter 0; parameter 1 ]),
            RelationDescriptor.relations ceiling.Relations
        )

        // The ordinary budget reaches the fixed point instead.
        Assert.Equal(
            Verified,
            (MirSummaryScheduler.produceWithWork ignore builtins (MirLowering.lower builtins hir))
                .States[pick]
                .RelationState
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``an exhausted read-only component with Look and Change sources keeps the plain ceiling``() =
        // FN3 stage 2 obligation 6 (BP-R114, R2-4): bodyBound never emits the mixed-authority
        // pair on a read-only path. The exhausted ceiling therefore keeps the plain shared
        // reading unsplit (BORROW-CLOSEOUT-002 C4b, CO-R81: one ceiling rule, as a bodyless
        // boundary of that signature is read), checked like a stated contract (Explicit)
        // instead of the dropped contract (Unavailable) this test pinned before C4b; the
        // ordinary budget still verifies the shared reading. The scheduler-level negative
        // companion (no exclusive borrow is published) is ContractScheduleTests' split-pair
        // pin.
        let builtins, hir =
            verified
                "module Main; func Pick(left: [u8; 4], change right: [u8; 4], n: i32): Span[u8] { if n <= 0 { return left.AsSpan(); } return Other(left, change right, n - 1); } func Other(left: [u8; 4], change right: [u8; 4], n: i32): Span[u8] { if n <= 0 { return right.AsSpan(); } return Pick(left, change right, n - 1); } export func Main(): i32 { return 42; }"

        let pick = functionId hir "Pick"

        let exhausted =
            MirLowering.lower builtins hir
            |> MirSummaryScheduler.produceWithBudgetAndWork (MirWork.unmetered ignore ignore) (fun _ -> 0) builtins

        Assert.Equal(Explicit, exhausted.States[pick].RelationState)

        let exhaustedContract =
            exhausted.Body.Functions
            |> List.find (fun function' -> function'.FunctionId = pick)

        Assert.DoesNotContain(
            RelationDescriptor.relations exhaustedContract.Relations,
            fun relation ->
                match relation with
                | ExclusiveBorrow _ -> true
                | _ -> false
        )

        let ordinary =
            MirSummaryScheduler.produceWithWork ignore builtins (MirLowering.lower builtins hir)

        Assert.Equal(Verified, ordinary.States[pick].RelationState)

        let contract =
            ordinary.Body.Functions
            |> List.find (fun function' -> function'.FunctionId = pick)

        Assert.Contains(
            SharedBorrow(result, [ parameter 0; parameter 1 ]),
            RelationDescriptor.relations contract.Relations
        )

        Assert.DoesNotContain(
            RelationDescriptor.relations contract.Relations,
            fun relation ->
                match relation with
                | ExclusiveBorrow _ -> true
                | _ -> false
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``re-verification rejects a Verified contract that differs from its body``() =
        let builtins, hir = verified pickOther
        let pick = functionId hir "Pick"
        let generic = Pipeline.lower builtins hir

        // Narrower (one source), the bottom state and one without its backing: every
        // Verified contract that differs is rejected; none is skipped for being owned.
        for relations in
            [ [ SharedBorrow(result, [ parameter 0 ]); BackedBy(result, [ parameter 0 ]) ]
              [ Owned result ]
              [ SharedBorrow(result, [ parameter 0; parameter 1 ]) ] ] do
            let forged = RelationDescriptor.create relations |> Helpers.get

            generic
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Functions =
                        mir.Functions
                        |> List.map (fun function' ->
                            if function'.FunctionId = pick then
                                { function' with Relations = forged }
                            else
                                function') })
            |> function
                | Error problem -> Assert.StartsWith("MIR062", problem)
                | Ok() -> failwith $"a Verified contract {relations} that differs from inference was admitted"

        Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Helpers.get

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``a stated contract wider than its body stays Explicit and is admitted``() =
        let builtins, hir =
            verified
                "module Main; view struct TestView { Value: i32; } func Pick(left: TestView, right: TestView): TestView [borrows(result, left), borrows(result, right)] { return left; } export func Main(): i32 { return 42; }"

        let generic = Pipeline.lower builtins hir
        Assert.Equal(Explicit, (Pipeline.contracts generic).Functions[functionId hir "Pick"].RelationState)

        Pipeline.instantiate generic
        |> Result.mapError MirRejection.message
        |> Helpers.get
        |> ignore

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``an application reads its template's contract at its substitution``() =
        let builtins, hir =
            verified
                "module Main; view struct TestView { Value: i32; } func Keep[T](value: T): T requires T: Copy { return value; } export func Main(): i32 { let s = TestView { Value: 42 }; let v = Keep[TestView](s); let n = Keep[i32](7); return v.Value + n - 7; }"

        let mutable seen = None

        Pipeline.lower builtins hir
        |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
            seen <- Some mir
            mir)
        |> Helpers.get

        let mir = seen.Value

        let view =
            mir.Types
            |> List.find (fun definition -> definition.Name = "TestView")
            |> _.TypeId

        let byArgument argument =
            mir.FunctionApplications
            |> List.find (fun application -> application.Arguments = [ argument ])

        let borrows (application: MirFunctionApplication) =
            RelationDescriptor.relations application.Relations
            |> List.exists (function
                | SharedBorrow _
                | ExclusiveBorrow _ -> true
                | _ -> false)

        // The view application borrows its argument; the i32 one cannot (BA1: a source
        // whose substituted type cannot carry a borrow drops out).
        Assert.True(borrows (byArgument view))
        Assert.False(borrows (byArgument builtins.I32))

    // BORROW-CLOSEOUT-002 C3 (PLACES S2, BP-R222): a template returning a product literal
    // completes each part's EL1 reading from the inputs its body carries into that part
    // (MirTemplateResultFlow), and the instance's export check (BorrowExports
    // .verifyResultContract) rejects a contract that splits the parts wrongly (MIR062), so a
    // pass error is rejected rather than trusted.
    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``an application splits a product result per part and a mis-split contract is rejected``() =
        let builtins, hir =
            verified
                "module Main; struct Holder { S: Span[u8]; } func Give2[A, B](take a: A, take b: B): (B, A) { return (take b, take a); } export func Main(): i32 { let x: [u8; 4] = [1; 4]; let y: [u8; 4] = [2; 4]; let t = Give2(take Holder { S: x.AsSpan() }, take y.AsSpan()); return 42; }"

        let give2 =
            (Hir.value hir).FunctionTemplates
            |> List.find (fun template -> template.Body.Name = "Give2")
            |> _.Body.FunctionId

        let generic = Pipeline.lower builtins hir
        let mutable seen = None

        generic
        |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
            seen <- Some mir
            mir)
        |> Helpers.get

        let application =
            seen.Value.FunctionApplications
            |> List.find (fun application -> application.TemplateFunctionId = give2)

        let partRoots part (relations: BoundaryRelation list) =
            relations
            |> List.collect (function
                | SharedBorrow({ Root = ResultRoot; Path = name :: _ }, sources)
                | ExclusiveBorrow({ Root = ResultRoot; Path = name :: _ }, sources)
                | BackedBy({ Root = ResultRoot; Path = name :: _ }, sources) when name = part ->
                    sources |> List.map _.Root
                | _ -> [])
            |> Set.ofList

        let honest = RelationDescriptor.relations application.Relations
        Assert.Equal<Set<BoundaryRoot>>(Set.singleton (ParameterRoot 1), partRoots "0" honest)
        Assert.Equal<Set<BoundaryRoot>>(Set.singleton (ParameterRoot 0), partRoots "1" honest)

        let swapped =
            let swap (place: BoundaryPlace) =
                match place.Root with
                | ParameterRoot 0 -> { place with Root = ParameterRoot 1 }
                | ParameterRoot 1 -> { place with Root = ParameterRoot 0 }
                | _ -> place

            honest
            |> List.map (function
                | SharedBorrow(target, sources) -> SharedBorrow(target, List.map swap sources)
                | ExclusiveBorrow(target, sources) -> ExclusiveBorrow(target, List.map swap sources)
                | BackedBy(target, sources) -> BackedBy(target, List.map swap sources)
                | relation -> relation)
            |> RelationDescriptor.create
            |> Helpers.get

        let instantiated =
            Pipeline.instantiate generic
            |> Result.mapError MirRejection.message
            |> Helpers.get

        Pipeline.tryAdmitInstantiatedUnchecked id instantiated |> Helpers.get

        Pipeline.tryAdmitInstantiatedUnchecked
            (fun mir ->
                { mir with
                    Functions =
                        mir.Functions
                        |> List.map (fun function' ->
                            if function'.FunctionId = application.FunctionId then
                                { function' with Relations = swapped }
                            else
                                function') })
            instantiated
        |> function
            | Error problem -> Assert.StartsWith("MIR062", problem)
            | Ok() -> failwith "a mis-split application contract was admitted"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``unrelated dependent extents retain exact ordinary application memo scheduling``() =
        let builtins, hir =
            verified
                "module Main; view struct TestView { Value: i32; } func Keep[T](value: T): T requires T: Copy { return value; } func First(value: i32): i32 { return Keep[i32](value); } func Second(value: i32): i32 { return First(value); } export func Main(): i32 { let v = Keep[TestView](TestView { Value: 42 }); return Second(v.Value); }"

        let seed = MirLowering.lower builtins hir
        let baseline = MirSummaryScheduler.produceWithWork ignore builtins seed
        let recipe = TypeId.create 90000

        // A dependent extent elsewhere disables the coarse constant-free catalog
        // shortcut. Neither actual application reads it; their existing exact memo
        // still returns before the substitution owner, across unrelated components.
        let body =
            { seed with
                ConstantArguments =
                    [ { TypeId = recipe
                        Term =
                          { ValueType = builtins.USize
                            Expression = ScalarValue(ScalarUnsigned 1UL) } } ]
                FixedArrays =
                    [ { TypeId = TypeId.create 90001
                        ElementTypeId = builtins.I32
                        Length = DependentExtent recipe } ] }

        let produced = MirSummaryScheduler.produceWithWork ignore builtins body
        Assert.True((baseline.States = produced.States))
        Assert.True((baseline.Body.Functions = produced.Body.Functions))
        Assert.True((baseline.Body.FunctionTemplates = produced.Body.FunctionTemplates))
        Assert.True((baseline.Body.FunctionApplications = produced.Body.FunctionApplications))
        Assert.Equal(2, produced.Body.FunctionApplications.Length)
        Assert.True((Map.ofList produced.Counts)["summary-application-elisions"] > 0L)

        MirSummaryScheduler.verifyContractStatesWithWork ignore builtins produced.States produced.Body
        |> Result.bind (fun () ->
            MirSummaryScheduler.verifyRederivationWithWork ignore builtins produced.States produced.Body)
        |> Helpers.get

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``a component classifies an Unavailable member from its final pass``() =
        let builtins, hir =
            verified
                "module Main; func Pick(left: [u8; 4], right: [u8; 4], n: i32): Span[u8] { if n > 0 { let skipped = Other(left, right, n - 1); } return left.AsSpan(); } func Other(left: [u8; 4], right: [u8; 4], n: i32): Span[u8] { let next = Pick(left, right, n - 1); if n <= 0 { return right.AsSpan(); } return next; } export func Main(): i32 { return 42; }"

        let seed = MirLowering.lower builtins hir
        let pick = functionId hir "Pick"
        let other = functionId hir "Other"

        // Other keeps its call of Pick but returns the result of a function the program
        // does not have, so inference cannot describe its result in any pass
        // (Unavailable), while Pick, in the same component, returns only its own
        // parameter's view and is Verified. The states are those the former confirming
        // pass produced (PERF-REDUNDANT-001 T1.2).
        let unknown = FunctionId.create 987654

        let body =
            { seed with
                Functions =
                    seed.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId = other then
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        match block.Terminator with
                                        | Some(MirReturn value) ->
                                            { block with
                                                Terminator =
                                                    Some(
                                                        MirReturn
                                                            { value with
                                                                Kind = MirCall(unknown, []) }
                                                    ) }
                                        | _ -> block) }
                        else
                            function') }

        let produced = MirSummaryScheduler.produceWithWork ignore builtins body
        Assert.Equal(Verified, produced.States[pick].RelationState)
        Assert.Equal(Unavailable, produced.States[other].RelationState)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``constant-sensitive applications retain visits after nonforwarding components``() =
        let builtins, hir =
            verified
                "module Main; view struct TestView { Value: Span[i32]; } func Keep[T](value: T): T requires T: Copy { return value; } func Independent(): i32 { return 7; } export func Main(): i32 { let a: [i32; 1] = [42; 1]; let s = TestView { Value: a.AsSpan() }; let v = Keep[TestView](s); return i32.Truncate(v.Value.Count()) + 41; }"

        let seed = MirLowering.lower builtins hir
        let independent = functionId hir "Independent"

        let template = List.exactlyOne seed.FunctionTemplates

        let keep = template.Function.FunctionId

        let application =
            seed.FunctionApplications
            |> List.find (fun row -> row.TemplateFunctionId = keep)

        // A real view carrier (BP-R268b): Keep[TestView]'s applications borrow their argument,
        // so every completed application states SharedBorrow + BackedBy and an incomplete one
        // keeps its seed; the cutoffs count one substitution of the result per visit.
        let view = seed.Types |> List.find (fun row -> row.Name = "TestView") |> _.TypeId
        let genericType = template.Parameters.Head.TypeId
        let recipe = TypeId.create 90000
        let normalized = TypeId.create 90001
        let dependentArray = TypeId.create 90002
        let concreteArray = TypeId.create 90003

        let literal number : ScalarConstantTerm =
            { ValueType = builtins.USize
              Expression = ScalarValue(ScalarUnsigned number) }

        let parameter' =
            { template.Function.Parameters.Head with
                Mode = Look
                Type = dependentArray }

        let template =
            { template with
                Function =
                    { template.Function with
                        Parameters = [ parameter' ]
                        ResultType = dependentArray
                        Relations = RelationDescriptor.independent
                        Blocks =
                            [ { template.Function.Blocks.Head with
                                  Instructions = []
                                  Terminator =
                                      Some(
                                          MirReturn
                                              { Kind = MirLoadLocal parameter'.LocalId
                                                Type = dependentArray }
                                      ) } ] } }

        let independent =
            seed.Functions
            |> List.find (fun row -> row.FunctionId = independent)
            |> fun row ->
                { row with
                    Relations = RelationDescriptor.create [ Owned result ] |> Helpers.get }

        let body count =
            { seed with
                Functions = [ independent ]
                FunctionTemplates = [ template ]
                ImportedFunctionTemplateIds = Set.singleton keep
                ImportedFunctions = []
                TypeTemplates = []
                TypeApplications = []
                TypeConstructors = []
                Interfaces = []
                Conformances = []
                ConstantArguments =
                    [ { TypeId = recipe
                        Term =
                          { ValueType = builtins.USize
                            Expression = ScalarBinary(literal 0UL, BoundAdd, literal 1UL) } }
                      { TypeId = normalized
                        Term = literal 1UL } ]
                FixedArrays =
                    [ { TypeId = dependentArray
                        ElementTypeId = genericType
                        Length = DependentExtent recipe }
                      { TypeId = concreteArray
                        ElementTypeId = view
                        Length = KnownExtent 1UL } ]
                FunctionApplications =
                    [ for index in 0 .. count - 1 ->
                          { application with
                              FunctionId = FunctionId.create (100000 + index)
                              BodyId = BodyId.create (100000 + index)
                              Arguments = [ view ]
                              Relations = RelationDescriptor.independent } ] }

        let expected =
            RelationDescriptor.create [ SharedBorrow(result, [ parameter 0 ]); BackedBy(result, [ parameter 0 ]) ]
            |> Helpers.get

        // Calibrate through the real application owner: a literal recipe would
        // still recover KnownExtent after exhaustion and miss the scheduling bug.
        let calibration = body 1
        let failures = ResizeArray<Diagnostic>()

        let substitute, catalog =
            MirMaterialization.structuralTypeSubstitutionCatalogWithWork ignore builtins failures calibration

        let definitions =
            calibration.Types |> List.map (fun row -> row.TypeId, row) |> Map.ofList

        let arrays =
            calibration.FixedArrays |> List.map (fun row -> row.TypeId, row) |> Map.ofList

        let parameters = MirFacts.typeParameters calibration

        let classifier =
            MirParameterPassing.borrowClassifier builtins.StringView parameters.Contains definitions arrays

        Assert.Equal(
            expected,
            MirSummaryScheduler.applicationRelations
                classifier
                definitions
                (MirRelationCatalog.catalogWithWork ignore builtins definitions arrays)
                substitute
                (fun _ _ _ -> false)
                template
                calibration.FunctionApplications.Head
            |> Helpers.get
        )

        Assert.Empty failures
        Assert.Equal(3L, catalog.ConstantNormalizationRequests)
        Assert.True(Meta.trySpendConstantWork catalog.ConstantBudget (65536 - 60))
        Assert.False(Meta.trySpendConstantWork catalog.ConstantBudget 1)

        for count, completed in [ 218, 218; 219, 216 ] do
            let produced = MirSummaryScheduler.produceWithWork ignore builtins (body count)
            Assert.Empty produced.Body.Conformances
            Assert.Equal(Explicit, produced.States[keep].RelationState)
            Assert.Equal(Explicit, produced.States[independent.FunctionId].RelationState)
            let applications = produced.Body.FunctionApplications
            Assert.Equal(count, applications.Length)

            for index, row in List.indexed applications do
                Assert.Equal(
                    (if index < completed then
                         expected
                     else
                         RelationDescriptor.independent),
                    row.Relations
                )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``recursive generic applications follow final contracts with tight pass budgets``() =
        let builtins, hir =
            verified
                "module Main; view struct TestView { Value: i32; } func Pick[T](left: T, right: T, n: i32): T requires T: Copy { if n <= 0 { return left; } return Other[T](left, right, n - 1); } func Other[T](left: T, right: T, n: i32): T requires T: Copy { if n <= 0 { return right; } return Pick[T](left, right, n - 1); } func Independent(): i32 { return 7; } export func Main(): i32 { let s = TestView { Value: 42 }; let v = Pick[TestView](s, s, 0); let n = Pick[i32](7, 9, 0); return v.Value + n - Independent(); }"

        let body = MirLowering.lower builtins hir

        let view =
            body.Types
            |> List.find (fun definition -> definition.Name = "TestView")
            |> _.TypeId

        let expected =
            RelationDescriptor.create
                [ SharedBorrow(result, [ parameter 0; parameter 1 ])
                  BackedBy(result, [ parameter 0; parameter 1 ]) ]
            |> Helpers.get

        for budget in [ (fun _ -> 0); (fun paths -> paths * paths + 1) ] do
            let produced =
                MirSummaryScheduler.produceWithBudgetAndWork (MirWork.unmetered ignore ignore) budget builtins body

            Assert.Equal(2, produced.Body.FunctionTemplates.Length)

            for template in produced.Body.FunctionTemplates do
                Assert.Equal(Verified, produced.States[template.Function.FunctionId].RelationState)

            let applications =
                produced.Body.FunctionApplications
                |> List.filter (fun application ->
                    application.Arguments = [ view ] || application.Arguments = [ builtins.I32 ])

            Assert.NotEmpty applications

            for application in applications do
                if application.Arguments = [ view ] then
                    Assert.Equal(expected, application.Relations)
                else
                    Assert.DoesNotContain(
                        RelationDescriptor.relations application.Relations,
                        fun relation ->
                            match relation with
                            | SharedBorrow _
                            | ExclusiveBorrow _ -> true
                            | _ -> false
                    )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``recursive applications invalidate bottom and ceiling template contracts``() =
        let builtins, hir =
            verified
                "module Main; view struct TestView { Value: i32; } func Pick[T](left: TestView, right: TestView, n: i32): TestView { if n <= 0 { return left; } return Other[T](left, right, n - 1); } func Other[T](left: TestView, right: TestView, n: i32): TestView { if n <= 0 { return right; } return Pick[T](left, right, n - 1); } export func Main(): i32 { let s = TestView { Value: 42 }; let a = Pick[i32](s, s, 0); let b = Pick[u8](s, s, 0); return a.Value + b.Value - 42; }"

        let body = MirLowering.lower builtins hir

        let ceiling =
            RelationDescriptor.create [ SharedBorrow(result, [ parameter 0; parameter 1 ]) ]
            |> Helpers.get

        let recipe = TypeId.create 90000

        let dependentCatalog =
            { body with
                ConstantArguments =
                    [ { TypeId = recipe
                        Term =
                          { ValueType = builtins.USize
                            Expression = ScalarValue(ScalarUnsigned 1UL) } } ]
                FixedArrays =
                    [ { TypeId = TypeId.create 90001
                        ElementTypeId = builtins.I32
                        Length = DependentExtent recipe } ] }

        // Both schedules must refresh applications when their mutually recursive
        // templates move through bottom, iterates and the exhausted ceiling.
        for body in [ body; dependentCatalog ] do
            for budget, state in [ (fun _ -> 0), Explicit; (fun paths -> paths * paths + 1), Verified ] do
                let expected =
                    if state = Verified then
                        ceiling
                    else
                        RelationDescriptor.create
                            [ SharedBorrow(result, [ parameter 0; parameter 1 ])
                              BackedBy(result, [ parameter 0; parameter 1 ]) ]
                        |> Helpers.get

                let produced =
                    MirSummaryScheduler.produceWithBudgetAndWork (MirWork.unmetered ignore ignore) budget builtins body

                Assert.Equal(2, produced.Body.FunctionTemplates.Length)

                for template in produced.Body.FunctionTemplates do
                    Assert.Equal(state, produced.States[template.Function.FunctionId].RelationState)

                    Assert.Equal(expected, template.Function.Relations)

                    Assert.NotEqual(
                        expected,
                        (body.FunctionTemplates
                         |> List.find (fun before -> before.Function.FunctionId = template.Function.FunctionId))
                            .Function.Relations
                    )

                for application in produced.Body.FunctionApplications do
                    Assert.Equal(expected, application.Relations)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``a conformance member without stated relations adopts its slot's contract``() =
        let hir, table =
            contracts
                "module Main; view struct TestView { Value: i32; } interface Lending { func Borrow(source: Self): TestView; } struct Cell { Value: i32; } conform Cell to Lending { func Borrow(source: Cell): TestView { return TestView { Value: source.Value }; } } export func Main(): i32 { return 42; }"

        let slot =
            (Hir.value hir).Interfaces
            |> List.collect _.Methods
            |> List.find (fun method' -> not (RelationDescriptor.relations method'.Relations).IsEmpty)

        let member' = table.Functions[functionId hir "Borrow"]
        Assert.Equal(Verified, member'.RelationState)
        // Its own inference is an owned result, which the slot's borrow covers.
        Assert.Equal(slot.Relations, member'.Relations)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``an element store into a Change array retains the stored input``() =
        let put =
            contractOf
                "Put"
                "module Main; func Put(change cells: [Span[u8]; 1], take s: Span[u8]) { cells[0] = s; } export func Main(): i32 { return 42; }"

        Assert.Contains(BackedBy(parameter 0, [ parameter 1 ]), RelationDescriptor.relations put.Relations)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``P5 infers the binder's mode-based access summary on MIR``() =
        let hir, table =
            contracts
                "module Main; func Bump(change x: u8) { x = x + 1; } func Inner(change x: [u8; 4]): i32 { x[0] = 7; return 0; } func Outer(n: i32): i32 { return n; } func Poke(s: MutableSpan[u8]) { return; } struct State { Bytes: [u8; 4]; Count: u8; func Touch(change self) { Bump(change self.Bytes[0]); } func Step(change self) { self.Count = self.Count + 1; } func Read(self): u8 { return self.Count; } } func Nested(change p: [u8; 4]): i32 { let z = Outer(Inner(change p)); return z; } func Consume(take state: State): u8 { return state.Count; } func Lend(s: MutableSpan[u8]) { Poke(s); } func Later(change x: u8) { defer { x = 1; } return; } func LaterToken(x: MutableSpan[u8]) { defer { Poke(x); } return; } export func Main(): i32 { return 42; }"

        let receiver path = { Root = ReceiverRoot; Path = path }

        let summary name =
            let contract = table.Functions[functionId hir name]
            Assert.Equal(Verified, contract.AccessState)
            AccessSummary.accesses contract.AccessSummary

        let access kind target = { AccessKind = kind; Target = target }

        // An element pass is a Change of the whole array field; a field store and a field
        // read name their field.
        Assert.Equal<BoundaryAccess list>([ access AccessChange (receiver [ "Bytes" ]) ], summary "Touch")
        Assert.Equal<BoundaryAccess list>([ access AccessChange (receiver [ "Count" ]) ], summary "Step")
        Assert.Equal<BoundaryAccess list>([ access AccessLook (receiver [ "Count" ]) ], summary "Read")
        // A Change pass nested in another call's argument (H-06).
        Assert.Equal<BoundaryAccess list>([ access AccessChange (parameter 0) ], summary "Nested")
        // A Take parameter records Take of its root.
        Assert.Equal<BoundaryAccess list>([ access AccessTake (parameter 0) ], summary "Consume")
        // A write token passed by Look lends its referent: a Change (OD2b).
        Assert.Equal<BoundaryAccess list>([ access AccessChange (parameter 0) ], summary "Lend")
        // A deferred block's capture accesses by its capture mode.
        Assert.Equal<BoundaryAccess list>([ access AccessChange (parameter 0) ], summary "Later")
        // A write token captured by Look is passed to the deferred body by the call rule:
        // a Change (OD2b), not a Look.
        Assert.Equal<BoundaryAccess list>([ access AccessChange (parameter 0) ], summary "LaterToken")
        Assert.Empty(summary "Poke")

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``re-verification rejects a Verified access summary that differs from its body``() =
        let builtins, hir =
            verified
                "module Main; struct State { Count: u8; Other: u8; func Step(change self) { self.Count = self.Count + 1; } } export func Main(): i32 { return 42; }"

        let step = functionId hir "Step"

        let produced =
            MirSummaryScheduler.produceWithWork ignore builtins (MirLowering.lower builtins hir)

        Assert.Equal(Verified, produced.States[step].AccessState)

        MirSummaryScheduler.verifyContractStatesWithWork ignore builtins produced.States produced.Body
        |> Result.bind (fun () ->
            MirSummaryScheduler.verifyRederivationWithWork ignore builtins produced.States produced.Body)
        |> Helpers.get

        // Omitted, Change-as-Look, wider and another field: none is the body's.
        for accesses in
            [ []
              [ { AccessKind = AccessLook
                  Target =
                    { Root = ReceiverRoot
                      Path = [ "Count" ] } } ]
              [ { AccessKind = AccessChange
                  Target = { Root = ReceiverRoot; Path = [] } } ]
              [ { AccessKind = AccessChange
                  Target =
                    { Root = ReceiverRoot
                      Path = [ "Other" ] } } ] ] do
            let forged =
                { produced.Body with
                    Functions =
                        produced.Body.Functions
                        |> List.map (fun function' ->
                            if function'.FunctionId = step then
                                { function' with
                                    AccessSummary = AccessSummary.create accesses }
                            else
                                function') }

            match MirSummaryScheduler.verifyRederivationWithWork ignore builtins produced.States forged with
            | Error problem -> Assert.StartsWith("MIR062 verified access contract", problem)
            | Ok() -> failwith $"a Verified access summary {accesses} that differs from inference was admitted"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``a stated access ceiling stays Explicit and a body outside it is SEM201 at the access``() =
        let program (ceiling: string) =
            "module Main; struct State { Count: i32; Other: i32; func Bump(change self) [access change CEILING] { self.Other = self.Other + 1; } } export func Main(): i32 { return 42; }"
                .Replace("CEILING", ceiling)

        // A ceiling wider than the body is the contract, as stated.
        let builtins, hir = verified (program "self")
        let generic = Pipeline.lower builtins hir
        let bump = (Pipeline.contracts generic).Functions[functionId hir "Bump"]
        Assert.Equal(Explicit, bump.AccessState)

        Assert.Equal<BoundaryAccess list>(
            [ { AccessKind = AccessChange
                Target = { Root = ReceiverRoot; Path = [] } } ],
            AccessSummary.accesses bump.AccessSummary
        )

        Pipeline.instantiate generic
        |> Result.mapError MirRejection.message
        |> Helpers.get
        |> ignore

        // A narrower one is the program's error, located at the store.
        let builtins, hir = verified (program "self.Count")

        match Pipeline.instantiate (Pipeline.lower builtins hir) with
        | Error(SourceViolation violation) ->
            let rule = Assert.Single(violation.Rules)
            Assert.Equal(AccessOutsideStatedSummary, rule.Rule)
            Assert.True(rule.Location.IsSome)
        | Error(InvariantViolation problem) -> failwith $"expected SEM201, got the invariant {problem}"
        | Ok _ -> failwith "a body outside its stated access ceiling was admitted"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``HIR holds no inferred relation contract``() =
        let _, hir =
            verified
                "module Main; view struct TestView { Value: i32; } func Identity(value: TestView): TestView { return value; } export func Main(): i32 { return 42; }"

        let identity =
            (Hir.value hir).Bodies |> List.find (fun body -> body.Name = "Identity")

        Assert.Empty(RelationDescriptor.relations identity.Relations)
        // Nor an inferred access summary: the body reads its parameter.
        Assert.Empty(AccessSummary.accesses identity.AccessSummary)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Projection")>]
    member _.``projection accepts only contracts covering exactly the verified bodies``() =
        let source =
            "module Lib; export view struct TestView { Value: i32; } export func Identity(value: TestView): TestView { return value; } export func Keep(value: TestView): TestView [borrows(result, value)] { return value; }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let bound =
            Helpers.parse source
            |> Binding.bindPackageModule "lib" None None None context
            |> Helpers.get

        let hir =
            Hir.lower { Module = bound; Main = None }
            |> Hir.verifyLibrary builtins
            |> Helpers.get

        let package = StableKey.create "lib" |> Helpers.get
        let table = Helpers.contracts builtins hir
        let identity = functionId hir "Identity"
        let keep = functionId hir "Keep"

        let project contracts =
            Projection.projectModule package ProjectionCohort.current builtins bound hir contracts [] None None

        project table |> Helpers.get |> ignore

        let rejected contracts =
            match project contracts with
            | Error(VerificationFailed problem) -> Assert.StartsWith("BKI225", problem)
            | other -> failwith $"expected BKI225, got {other}"

        // A missing entry, an extra one, an Unavailable one and a stated contract published
        // as something else.
        rejected
            { table with
                Functions = Map.remove identity table.Functions }

        rejected
            { table with
                Functions = Map.add (FunctionId.create 9999) table.Functions[identity] table.Functions }

        rejected
            { table with
                Functions =
                    Map.add
                        identity
                        { table.Functions[identity] with
                            RelationState = Unavailable }
                        table.Functions }

        rejected
            { table with
                Functions =
                    Map.add
                        keep
                        { table.Functions[keep] with
                            Relations = RelationDescriptor.independent }
                        table.Functions }

        // An access contract that was not produced is never published.
        rejected
            { table with
                Functions =
                    Map.add
                        identity
                        { table.Functions[identity] with
                            AccessState = Unavailable }
                        table.Functions }

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``components order a deep call chain and a mutual component without recursion``() =
        // A 20000-deep chain overflowed the recursive component search (S1a review); the
        // search is iterative and still puts every callee's component before its caller's.
        let depth = 20000
        let id = FunctionId.create
        let nodes = [ 0 .. depth - 1 ] |> List.map id

        let chain node =
            let value = FunctionId.value node
            if value + 1 < depth then [ id (value + 1) ] else []

        let ordered = GraphComponents.components nodes chain
        Assert.Equal(depth, ordered.Length)
        Assert.Equal<FunctionId list>([ id (depth - 1) ], ordered.Head)
        Assert.Equal<FunctionId list>([ id 0 ], List.last ordered)

        // 0 -> 1 <-> 2 -> 3: the mutual pair is one component, after 3 and before 0.
        let mutual node =
            match FunctionId.value node with
            | 0 -> [ id 1 ]
            | 1 -> [ id 2 ]
            | 2 -> [ id 1; id 3 ]
            | _ -> []

        Assert.Equal<FunctionId list list>(
            [ [ id 3 ]; [ id 1; id 2 ]; [ id 0 ] ],
            GraphComponents.components [ id 0; id 1; id 2; id 3 ] mutual
        )

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Projection")>]
    member _.``an interface-only projection publishes only contracts that pass P6``() =
        // A host that publishes an interface without compiling the body
        // (Service.projectPackageInterface) admits SemanticGeneric first: a body outside its
        // stated relation is refused, never published (S1a review).
        let package = StableKey.create "summary-p6" |> Helpers.get
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let project (text: string) =
            text
            |> Helpers.parse
            |> Binding.bindModule context
            |> Helpers.get
            |> fun bound ->
                Service.projectPackageInterface package CompilationHost.projectionCohort builtins bound [] None None

        let honest =
            "module Lib; export struct Buffer { Bytes: [u8; 4]; } export func Pick(change left: Buffer, change right: Buffer, first: bool): MutableSpan[u8] [relation result = .ExclusiveFrom(left, right)] { if first { return left.Bytes.AsMutableSpan(); } return right.Bytes.AsMutableSpan(); }"

        project honest |> Helpers.get |> ignore

        match project (honest.Replace(".ExclusiveFrom(left, right)", ".ExclusiveFrom(left)")) with
        | Error(VerificationFailed problem) -> Assert.StartsWith("MIR062 a return lies outside its function", problem)
        | Error other -> failwith $"unexpected failure {other}"
        | Ok _ -> failwith "a contract that P6 rejects was published"
