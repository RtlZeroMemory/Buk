// What this file is:
// Borrow, memory and explanation tests. `BorrowRelationTests` is one xUnit collection in that domain.
// What it does:
// Checks ownership facts, explanations and relation adversaries.
// Why and how:
// Malformed IR neighbors stay independent of native execution proofs. Class-level Slice traits select product filters without replacing Category traits.
namespace Buk.Tests

open System
open System.Collections.Generic
open System.IO
open System.Runtime.CompilerServices
open System.Text
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "borrow")>]
type BorrowRelationTests() =

    let point value = PointId.create value
    let loan value = LoanId.create value

    // The refinement boundary of the relation tests: a receiver and parameters, all by Look.
    let lookSignature = BoundarySignature.create true None [ Look; Look; Look; Look ]

    // No input of the relation tests is known to hold no view: every transfer is compared.
    let noView (_: BoundaryPlace) = false
    let readOnly (_: BoundaryPlace) = false

    let place local projections =
        { Root = LocalId.create local
          Projections = projections }

    let input points edges loans uses kills reservations accesses =
        { Points = List.map point points
          Edges = edges |> List.map (fun (source, target) -> point source, point target)
          Loans = loans
          LoanUses = uses
          LoanKills = kills
          ChangeReservations = reservations
          Accesses = accesses
          AffineFacts = []
          DisjointLoans = []
          SameAuthorityLoans = []
          SharedStrongClaims = []
          SharedLoanBackings = []
          SharedBackingReleases = []
          LoanCarriers = []
          CrossingEvidence = []
          CrossingDemands = []
          SuspensionResumePolicy = SameExecutionContextSameNativeThread
          SuspensionDemands = []
          SyntheticPoints = Set.empty }

    let codegenReadySource source =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        source
        |> Helpers.parse
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable builtins)
        |> Result.mapError (sprintf "%A")
        |> Result.map Hir.lower
        |> Result.bind (Hir.verify builtins)
        |> Result.map (Pipeline.lower builtins)
        |> Result.bind MirText.instantiate
        |> Result.bind MirText.specialize
        |> Result.bind MirText.primitive
        |> Result.bind MirText.codegenReady

    [<MethodImpl(MethodImplOptions.NoInlining)>]
    let temporaryStructure force (structureFor: MirFunction -> MirFunctionStructure) (original: MirFunction) =
        let temporary =
            { original with
                FunctionId = FunctionId.create 999 }

        let structure = structureFor temporary

        if force then
            ignore structure.SourceObservations.Value

        WeakReference<MirFunction>(temporary), WeakReference<MirFunctionStructure>(structure)

    [<MethodImpl(MethodImplOptions.NoInlining)>]
    let temporaryCfg force (structureFor: MirFunction -> MirFunctionStructure) (original: MirFunction) =
        let blocks =
            original.Blocks
            |> List.map (fun block ->
                { block with
                    Instructions = List.ofSeq block.Instructions })

        let cfg = (structureFor { original with Blocks = blocks }).Cfg

        if force then
            ignore cfg.Graph.Value
            ignore cfg.Flow.Value
            ignore cfg.SourceObservations.Value

        WeakReference<MirBlock list>(blocks), WeakReference<MirFunctionCfg>(cfg)

    let boundaryProgram builtins (body: UncheckedMir) states structureFor =
        let definitions = body.Types |> List.map (fun row -> row.TypeId, row) |> Map.ofList
        let arrays = body.FixedArrays |> List.map (fun row -> row.TypeId, row) |> Map.ofList

        let functions =
            body.Functions |> List.map (fun row -> row.FunctionId, row) |> Map.ofList

        BorrowModel.boundaryLoanProgram
            body.Phase
            ignore
            structureFor
            builtins
            (body.TypeConstructors |> List.map (fun row -> row.TypeId, row) |> Map.ofList)
            (body.TypeApplications |> List.map (fun row -> row.TypeId, row) |> Map.ofList)
            definitions
            arrays
            (MirFacts.createCrossingFacts builtins definitions arrays)
            functions
            (MirFacts.closureCaptureParameters ignore (fun _ _ -> ()) body body.Functions)
            (body.ImportedFunctions
             |> List.map (fun row -> row.FunctionId, row)
             |> Map.ofList)
            (body.Interfaces
             |> List.collect (fun row ->
                 row.Methods
                 |> List.map (fun method' -> method'.FunctionId, (row.InterfaceId, row, method')))
             |> Map.ofList)
            (MirFacts.conformanceIndex body.Conformances)
            states
            (Set.ofList body.SourceLocals)
            (Set.ofList body.SourcePatternLocals)
            body.ApplicationLocals
            (body.FunctionTemplates |> List.map _.Function.FunctionId |> Set.ofList)
            body.ImportedFunctionTemplateIds
            (MirFacts.genericParameterTypes body)
            (MirFacts.copyBoundTypes body)
            Map.empty
            (MirDiagnosticOrder.pointOrder body)

    [<Theory;
      Trait("Category", "BorrowCore");
      Trait("Category", "MIR");
      InlineData("module Main; func Add(left: i32, right: i32): i32 { return left + right; } export func Main(): i32 { return Add(20, 22); }");
      InlineData("module Main; func Peek(items: [u8; 2]): Span[u8] { return items.AsSpan(); } export func Main(): i32 { return 42; }");
      InlineData("module Main; @move_only struct Pair[T] { Left: T; Right: T; } func Add(left: i32, right: i32): i32 { return left + right; } func Consume(take pair: Pair[i32]): i32 { return match pair { Pair { Left: left, Right: right } => Add(left, right), }; } export func Main(): i32 { return Consume(take Pair[i32] { Left: 20, Right: 22 }); }");
      InlineData("module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Pause(waiter: erased Waiter): i32 { let live = 1; return live + await waiter.Wait(); } func Again(waiter: erased Waiter): i32 { let live = 1; return live + await waiter.Wait(); } export func Main(): i32 { return 42; }")>]
    member _.``admitted pipeline agrees with full raw codegen admission and crossing roots query the crossing owner``
        (source: string)
        =
        // Only SemanticGeneric admission reuses Verified(function) products (decision VC1); the
        // later phases are verified fresh under Paranoid, which the policy-less forms are.
        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
        let generic = Pipeline.lower builtins hir

        let primitive =
            generic
            |> Pipeline.instantiate
            |> Helpers.get
            |> Pipeline.specialize
            |> Helpers.get
            |> Pipeline.primitive
            |> Helpers.get

        let ready = Pipeline.codegenReady primitive |> Helpers.get

        if source.Contains("func Pause") then
            let states =
                (Pipeline.contracts generic).Functions
                |> Map.map (fun _ contract ->
                    { RelationState = contract.RelationState
                      AccessState = contract.AccessState })

            let program =
                boundaryProgram builtins (Pipeline.value ready) states (MirFacts.functionStructures ())

            let pauseId =
                (Hir.value hir).Bodies
                |> List.find (fun row -> row.Name = "Pause")
                |> _.FunctionId

            let pause = program.Functions[pauseId]
            let before = program.Crossing.Queries
            let full = MirBorrow.verifyBoundaryLoans ignore program None Set.empty pause
            Assert.Equal(None, fst full)
            Assert.True(program.Crossing.Queries > before)
            let warmed = program.Crossing.Queries
            let reads = ResizeArray<FunctionId>()

            let repeated =
                MirBorrow.verifyBoundaryLoansObserved
                    ignore
                    (fun target _ -> reads.Add target)
                    (fun target _ -> reads.Add target)
                    program
                    None
                    Set.empty
                    pause

            // A crossing root queries the shared crossing owner on every run: its Verified(function)
            // product is transient (MirFlowVerification.verifiedFunction, ruling R95).
            Assert.Equal(full, repeated)
            Assert.True(program.Crossing.Queries > warmed)

        Pipeline.tryAdmitCodegenReadyUnchecked id ready |> Helpers.get
        let repeated = Pipeline.codegenReady primitive |> Helpers.get
        Assert.Equal(Pipeline.verifiedFingerprint ready, Pipeline.verifiedFingerprint repeated)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``shared raw function facts retain duplicates precedence and call occurrence order``() =
        let bound =
            Helpers.bind "module Main; export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context

        let seed =
            MirLowering.lower builtins (Hir.lower bound |> Hir.verify builtins |> Helpers.get)

        let original = List.exactlyOne seed.Functions
        let structureFor = MirFacts.functionStructures ()

        let temporary =
            [ temporaryStructure false structureFor original
              temporaryStructure true structureFor original ]

        for _ in 1..3 do
            GC.Collect()
            GC.WaitForPendingFinalizers()

        Assert.All(
            temporary,
            fun (function', structure) ->
                Assert.False(fst (function'.TryGetTarget()))
                Assert.False(fst (structure.TryGetTarget()))
        )

        let published = Array.zeroCreate<MirFunctionStructure> 32

        System.Threading.Tasks.Parallel.For(0, published.Length, fun index -> published[index] <- structureFor original)
        |> ignore

        Assert.All(published, fun structure -> Assert.Same(published[0], structure))
        GC.KeepAlive structureFor
        let local = LocalId.create 100

        let first, second, outer, last =
            FunctionId.create 101, FunctionId.create 102, FunctionId.create 103, FunctionId.create 104

        let address target =
            { Kind = MirFunctionAddress target
              Type = builtins.I32 }

        let shared =
            { Kind = MirCall(outer, [ address first; address second ])
              Type = builtins.I32 }

        let block =
            { original.Blocks.Head with
                Instructions =
                    [ MirDeclareLocal(local, true, builtins.I32)
                      MirDeclareLocal(local, false, builtins.Bool)
                      MirStoreLocal(local, shared)
                      MirSnapshotLocal(local, shared) ]
                Terminator = Some(MirInvokeNoPanic(last, [ address first; address second ], BlockId.create 8)) }

        let winning =
            { block with
                Instructions = []
                Terminator = None }

        let function' =
            { original with
                Parameters =
                    [ { LocalId = local
                        Role = Ordinary
                        Mode = Look
                        Type = builtins.Unit } ]
                Blocks = [ block; winning ] }

        let structure = structureFor function'
        Assert.Same(structure, structureFor function')
        Assert.Equal(1, structure.BlockIds.Count)
        Assert.Same(winning, structure.BlocksById[block.Id])
        Assert.Equal(3, structure.LocalEntries.Length)
        Assert.Equal(builtins.Bool, structure.LocalTypes[local])
        Assert.Contains(local, structure.MutableLocals)
        Assert.Equal(2, structure.StoreCounts[local])
        Assert.All(structure.Initializers[local], fun value -> Assert.Same(shared, value))
        let evidence, calls = structure.SourceObservations.Value
        Assert.Empty evidence

        Assert.Equal<FunctionId list>(
            [ outer; second; first; outer; second; first; first; second; last ],
            calls
            |> List.map (fun (_, _, target) ->
                match target with
                | HirUnsafeFunction target -> target
                | other -> failwithf "%A" other)
        )

        Assert.Equal<int list>([ 2; 2; 2; 3; 3; 3; 4; 4; 4 ], calls |> List.map (fun (_, index, _) -> index))

        let reconstruction start =
            { Site = UnsafeSiteId.create "Main" "Main" RawViewReconstruction { Start = start; Length = 1 }
              Reason = "raw observation"
              AssertedProofClasses = Set.empty }

        let firstEvidence, secondEvidence = reconstruction 10, reconstruction 20

        let reconstruct evidence =
            { Kind = MirUnary(MirViewFromRaw evidence, address first)
              Type = builtins.I32 }

        let rawRoot =
            { Kind = MirBinary(reconstruct firstEvidence, MirAdd, reconstruct secondEvidence)
              Type = builtins.I32 }

        let rawFunction =
            { original with
                Blocks =
                    [ { block with
                          Instructions = [ MirEvaluate rawRoot; MirEvaluate rawRoot ]
                          Terminator = Some(MirReturn rawRoot) } ] }

        let observedEvidence, _ = (structureFor rawFunction).SourceObservations.Value

        Assert.Equal<UnsafeReconstructionEvidence list>(
            [ secondEvidence
              firstEvidence
              secondEvidence
              firstEvidence
              secondEvidence
              firstEvidence ],
            observedEvidence |> List.map (fun (_, _, evidence) -> evidence)
        )

        Assert.Equal<int list>([ 0; 0; 1; 1; 2; 2 ], observedEvidence |> List.map (fun (_, index, _) -> index))

        let changed = { function' with Blocks = [ winning ] }
        Assert.NotSame(structure, structureFor changed)
        Assert.Equal(builtins.Unit, (structureFor changed).LocalTypes[local])
        Assert.Empty((structureFor changed).MutableLocals)

        let empty =
            structureFor
                { function' with
                    Blocks = []
                    Parameters = [] }

        Assert.Empty empty.BlocksById
        Assert.Empty empty.LocalTypes

        Assert.Equal<(BlockId * int * UnsafeReconstructionEvidence) list * (BlockId * int * HirUnsafeCallTarget) list>(
            ([], []),
            empty.SourceObservations.Value
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``pure CFG products share exact block lists with independent demands and weak retention``() =
        let bound =
            Helpers.bind
                "module Main; func Read(value: i32): i32 { return value; } export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let original =
            (MirLowering.lower builtins hir).Functions
            |> List.find (fun row -> row.Parameters.Length = 1)

        let structureFor = MirFacts.functionStructures ()
        let originalFacts = structureFor original
        let cfg = originalFacts.Cfg
        Assert.False(cfg.Graph.IsValueCreated)
        Assert.False(cfg.Flow.IsValueCreated)
        let shape = cfg.Graph.Value
        Assert.False(cfg.Flow.IsValueCreated)
        Assert.Same(shape, cfg.Graph.Value)

        let newLocal = LocalId.create 90000

        let header =
            { original with
                FunctionId = FunctionId.create 90000
                BodyId = BodyId.create 90000
                Parameters =
                    [ { LocalId = newLocal
                        Role = Ordinary
                        Mode = Change
                        Type = builtins.Bool } ] }

        let headerFacts = structureFor header
        Assert.NotSame(originalFacts, headerFacts)
        Assert.Same(cfg, headerFacts.Cfg)
        Assert.Same(shape, headerFacts.Cfg.Graph.Value)
        Assert.False(originalFacts.LocalTypes.ContainsKey newLocal)
        Assert.Equal(builtins.Bool, headerFacts.LocalTypes[newLocal])
        Assert.Contains(newLocal, headerFacts.MutableLocals)

        let rebuilt =
            { original with
                Blocks = original.Blocks |> List.toArray |> Array.toList }

        let rebuiltCfg = (structureFor rebuilt).Cfg
        Assert.NotSame(cfg, rebuiltCfg)
        let flow = rebuiltCfg.Flow.Value
        Assert.False(rebuiltCfg.Graph.IsValueCreated)
        Assert.Same(flow, rebuiltCfg.Flow.Value)
        Assert.Equal<(PointId * PointId) list>(shape.FlowEdges, rebuiltCfg.Graph.Value.FlowEdges)
        Assert.Equal<Map<BlockId, Set<BlockId>>>(cfg.Flow.Value.Predecessors, flow.Predecessors)
        Assert.Same(cfg.Flow.Value, headerFacts.Cfg.Flow.Value)

        let writable =
            Assert.IsAssignableFrom<IDictionary<BlockId * int, PointId>>(shape.PointIds)

        Assert.True writable.IsReadOnly

        Assert.Throws<NotSupportedException>(fun () -> writable[(original.Blocks.Head.Id, 0)] <- point 90000)
        |> ignore

        let cold = MirFacts.functionStructures ()
        let published = Array.zeroCreate<MirFunctionCfg> 32

        System.Threading.Tasks.Parallel.For(
            0,
            published.Length,
            fun index ->
                let cfg =
                    (cold
                        { original with
                            FunctionId = FunctionId.create (91000 + index) })
                        .Cfg

                ignore cfg.Graph.Value
                ignore cfg.Flow.Value
                published[index] <- cfg
        )
        |> ignore

        Assert.All(
            published,
            fun found ->
                Assert.Same(published[0], found)
                Assert.Same(published[0].Graph.Value, found.Graph.Value)
                Assert.Same(published[0].Flow.Value, found.Flow.Value)
        )

        let empty = (structureFor { original with Blocks = [] }).Cfg

        // Both original producers read Blocks.Head after their caller's admission.
        // The shared raw owner preserves that failure and retries failed lazy demands.
        for _ in 1..2 do
            Assert.Throws<InvalidOperationException>(fun () -> ignore empty.Graph.Value)
            |> ignore

            Assert.Throws<InvalidOperationException>(fun () -> ignore empty.Flow.Value)
            |> ignore

            Assert.False(empty.Graph.IsValueCreated)
            Assert.False(empty.Flow.IsValueCreated)

        let temporary =
            [ temporaryCfg false structureFor original
              temporaryCfg true structureFor original ]

        for _ in 1..3 do
            GC.Collect()
            GC.WaitForPendingFinalizers()

        Assert.All(
            temporary,
            fun (blocks, cfg) ->
                Assert.False(fst (blocks.TryGetTarget()))
                Assert.False(fst (cfg.TryGetTarget()))
        )

        GC.KeepAlive structureFor
        GC.KeepAlive cold

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``shared graph preserves ordered edges synthetic exits store counts and lazy lifetime``() =
        let bound =
            Helpers.bind "module Main; export func Main(): i32 { return 0; }" |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
        let seed = MirLowering.lower builtins hir
        let original = List.exactlyOne seed.Functions
        let a, b, c = LocalId.create 100, LocalId.create 101, LocalId.create 102

        let number value =
            { Kind = MirInt32Constant value
              Type = builtins.I32 }

        let condition =
            { Kind = MirBooleanConstant true
              Type = builtins.Bool }

        let block id instructions terminator =
            { original.Blocks.Head with
                Id = BlockId.create id
                Instructions = instructions
                Terminator = terminator }

        let body =
            { original with
                Blocks =
                    [ block
                          20
                          [ MirDeclareLocal(a, true, builtins.I32)
                            MirDeclareLocal(b, false, builtins.I32)
                            MirDeclareLocal(c, false, builtins.I32)
                            MirStoreLocal(a, number 1)
                            MirStoreLocal(a, number 2)
                            MirSnapshotLocal(b, number 3) ]
                          (Some(MirBranch(condition, BlockId.create 10, BlockId.create 10)))
                      block 10 [] (Some(MirReturn(number 0)))
                      block 5 [] (Some(MirGoto(BlockId.create 5)))
                      block 30 [] None ] }

        let facts: BorrowModel.BorrowBoundaryFacts =
            { Calls =
                { FunctionAt = BorrowModel.functionLookup (fun _ _ -> ()) Map.empty
                  BodyAt = BorrowModel.functionLookup (fun _ _ -> ()) Map.empty
                  Imports = Map.empty
                  InterfaceMethods = Map.empty
                  Definitions = Map.empty
                  CallableRelations = fun _ -> RelationDescriptor.independent
                  SlotRelations = fun _ _ _ _ relations -> relations
                  AllocationBacked = (fun _ -> false)
                  CarriesBacking = (fun _ -> false)
                  RelationsStated = (fun _ -> true) }
              StructureFor = MirFacts.functionStructures ()
              Constructors = Map.empty
              TypeApplications = Map.empty
              FixedArrays = Map.empty
              Conformances = MirFacts.conformanceIndex []
              CallReadings = BorrowModel.callReadings () }

        let graphs = Dictionary<FunctionId, BorrowModel.BorrowStoreGraph>()
        let graph = BorrowRecovery.graphShapeFor facts graphs body
        Assert.Equal(14, graph.PointIds.Count)

        Assert.Equal<PointId list>(
            [ 0; 1; 2; 3; 4; 5; 6; 8; 10; 12 ] |> List.map point,
            graph.FlowEntries |> List.map (fun (at, _, _, _) -> at)
        )

        let edges =
            [ 0, 1; 1, 2; 2, 3; 3, 4; 4, 5; 5, 6; 6, 8; 6, 8; 10, 10 ]
            |> List.map (fun (a, b) -> point a, point b)

        Assert.Equal<(PointId * PointId) list>(edges, graph.FlowEdges)
        Assert.Equal<PointId list>([ point 8; point 8 ], graph.FlowSuccessors[point 6])
        Assert.Equal<PointId list>([ point 6; point 6 ], graph.FlowPredecessors[point 8])
        Assert.Equal<PointId list>([ point 8 ], graph.Predecessors[point 9])
        Assert.Equal<PointId list>([ point 9 ], graph.Exits)
        Assert.True(graph.Entries.ContainsKey(point 9))
        Assert.False(graph.Entries.ContainsKey(point 13))

        Assert.Equal<PointId list>(
            [ 6; 8; 10; 12 ] |> List.map point,
            graph.Terminators |> DenseMap.toSeq |> Seq.map fst |> List.ofSeq
        )

        Assert.Equal(2, graph.StoreCounts[a])
        Assert.Equal(1, graph.StoreCounts[b])
        Assert.False(graph.StoreCounts.ContainsKey c)
        Assert.Equal<Map<LocalId, MirValue>>(Map.ofList [ b, number 3 ], graph.Initializers)

        Assert.Equal<Map<LocalId, TypeId>>(
            Map.ofList [ a, builtins.I32; b, builtins.I32; c, builtins.I32 ],
            graph.LocalTypes
        )

        Assert.Equal(point 0, graph.Entry)
        Assert.Same(graph, BorrowRecovery.graphShapeFor facts graphs body)
        Assert.False(graph.AffineFact.IsValueCreated)
        Assert.False(graph.EnvironmentFact.IsValueCreated)
        graph.Affine |> ignore
        Assert.True(graph.AffineFact.IsValueCreated)
        Assert.False(graph.EnvironmentFact.IsValueCreated)
        Assert.Same(graph, BorrowRecovery.graphFor facts graphs body)
        Assert.True(graph.EnvironmentFact.IsValueCreated)
        let fresh = BorrowRecovery.graphShapeFor facts (Dictionary()) body
        Assert.NotSame(graph, fresh)
        Assert.Same(graph.Shape, fresh.Shape)
        Assert.Same(graph.PointIds, fresh.PointIds)
        Assert.NotSame(graph.AffineFact, fresh.AffineFact)
        Assert.NotSame(graph.EnvironmentFact, fresh.EnvironmentFact)

        let duplicated =
            { original with
                Blocks =
                    [ block 40 [ MirEvaluate(number 1); MirEvaluate(number 2) ] (Some(MirGoto(BlockId.create 999)))
                      block 40 [] (Some(MirReturn(number 0)))
                      block 10 [] None ] }

        let duplicateGraph = BorrowRecovery.graphShapeFor facts (Dictionary()) duplicated

        Assert.Equal(6, duplicateGraph.PointIds.Count)

        Assert.Equal<(BlockId * int * PointId) list>(
            [ BlockId.create 40, 0, point 4
              BlockId.create 40, 1, point 4
              BlockId.create 40, 2, point 2
              BlockId.create 40, 3, point 3
              BlockId.create 10, 0, point 4
              BlockId.create 10, 1, point 5 ],
            duplicateGraph.PointIds
            |> Seq.map (fun item -> let b, i = item.Key in b, i, item.Value)
            |> Seq.toList
        )

        Assert.Equal<PointId list>(
            [ 4; 4; 2; 4; 4 ] |> List.map point,
            duplicateGraph.FlowEntries |> List.map (fun (at, _, _, _) -> at)
        )

        Assert.Equal<(PointId * PointId) list>([ point 4, point 4; point 4, point 2 ], duplicateGraph.FlowEdges)
        Assert.Equal<PointId list>([ point 4; point 4 ], duplicateGraph.Predecessors[point 4])
        Assert.Equal<PointId list>([ point 4 ], duplicateGraph.Exits)
        Assert.Equal(point 4, duplicateGraph.Entry)

        Assert.Equal(
            Some(BlockId.create 40, 0),
            duplicateGraph.PointIds
            |> Seq.tryFind (fun item -> item.Value = point 4)
            |> Option.map _.Key
        )

        Assert.Equal(None, duplicateGraph.Terminators[point 4])
        Assert.False(duplicateGraph.AffineFact.IsValueCreated)
        Assert.False(duplicateGraph.EnvironmentFact.IsValueCreated)

        let target = FunctionId.create 100000

        let scalar n : MirValue =
            { Kind = MirUnsignedConstant n
              Type = builtins.USize }

        let argument: MirValue =
            { Kind = MirLoadLocal a
              Type = builtins.USize }

        let affineBody =
            { original with
                Blocks =
                    [ block
                          20
                          [ MirDeclareLocal(a, false, builtins.USize)
                            MirStoreLocal(a, scalar 0UL)
                            MirEvaluate
                                { Kind = MirCall(target, [ argument ])
                                  Type = builtins.I32 } ]
                          (Some(MirReturn(number 0))) ] }

        let callee mode =
            { original with
                FunctionId = target
                Parameters =
                    [ { LocalId = b
                        Role = Ordinary
                        Mode = mode
                        Type = builtins.USize } ] }

        let withFunctions functions (reads: ResizeArray<FunctionId>) =
            { facts with
                Calls =
                    { facts.Calls with
                        FunctionAt = BorrowModel.functionLookup (fun id _ -> reads.Add id) functions
                        BodyAt = BorrowModel.functionLookup (fun id _ -> reads.Add id) functions }
                CallReadings = BorrowModel.callReadings () }

        let lookReads, changeReads = ResizeArray<FunctionId>(), ResizeArray<FunctionId>()

        let lookGraph =
            BorrowRecovery.graphShapeFor
                (withFunctions (Map.ofList [ target, callee Look ]) lookReads)
                (Dictionary())
                affineBody

        let changeGraph =
            BorrowRecovery.graphShapeFor
                (withFunctions (Map.ofList [ target, callee Change ]) changeReads)
                (Dictionary())
                affineBody

        Assert.Empty lookReads
        Assert.Empty changeReads
        Assert.Same(lookGraph.Shape, changeGraph.Shape)
        Assert.True(lookGraph.Affine.Initializers.ContainsKey a)
        Assert.False(lookGraph.Affine.Ineligible.Contains a)
        Assert.False(changeGraph.Affine.Initializers.ContainsKey a)
        Assert.True(changeGraph.Affine.Ineligible.Contains a)
        Assert.True(lookGraph.Initializers.ContainsKey a)
        Assert.True(changeGraph.Initializers.ContainsKey a)
        Assert.Equal<FunctionId list>([ target ], List.ofSeq lookReads)
        Assert.Equal<FunctionId list>([ target ], List.ofSeq changeReads)

        let callback = FunctionId.create 100001
        let capture = number 9

        let thunk: MirValue =
            { Kind =
                MirClosedThunk(
                    callback,
                    [ FieldId.create 0, capture ],
                    builtins.I32,
                    None,
                    { Origins = []
                      Actions = []
                      Reclaims = [] }
                )
              Type = builtins.I32 }

        let environmentBody =
            { original with
                Blocks =
                    [ block 20 [] (Some(MirInvokeNoPanic(target, [ thunk ], BlockId.create 10)))
                      block 10 [] (Some(MirReturn(number 0))) ] }

        let missingReads, presentReads =
            ResizeArray<FunctionId>(), ResizeArray<FunctionId>()

        let missingGraph =
            BorrowRecovery.graphShapeFor (withFunctions Map.empty missingReads) (Dictionary()) environmentBody

        let presentGraph =
            BorrowRecovery.graphShapeFor
                (withFunctions (Map.ofList [ target, callee Look ]) presentReads)
                (Dictionary())
                environmentBody

        Assert.Empty missingReads
        Assert.Empty presentReads
        Assert.Same(missingGraph.Shape, presentGraph.Shape)
        Assert.Empty(missingGraph.Environments[point 0])
        Assert.Equal<(FunctionId * MirValue list) list>([ callback, [ capture ] ], presentGraph.Environments[point 0])
        Assert.Equal<FunctionId list>([ target ], List.ofSeq missingReads)
        Assert.Equal<FunctionId list>([ target ], List.ofSeq presentReads)
        Assert.False(missingGraph.AffineFact.IsValueCreated)
        Assert.False(presentGraph.AffineFact.IsValueCreated)

        let requested = ResizeArray<MirFunction>()

        let tracked =
            { facts with
                StructureFor =
                    fun row ->
                        requested.Add row
                        facts.StructureFor row }

        let cachedGraphs = Dictionary()
        let first = BorrowRecovery.graphShapeFor tracked cachedGraphs body

        let changed =
            { body with
                Blocks = [ block 20 [] None ] }

        Assert.Same(first, BorrowRecovery.graphShapeFor tracked cachedGraphs changed)
        Assert.Same(body, first.FunctionBody)
        Assert.Equal(1, requested.Count)

        let changedGraph = BorrowRecovery.graphShapeFor tracked (Dictionary()) changed

        Assert.Equal(2, changedGraph.PointIds.Count)
        Assert.Equal<PointId list>([ point 0 ], changedGraph.FlowEntries |> List.map (fun (at, _, _, _) -> at))
        Assert.Empty changedGraph.FlowEdges
        Assert.Empty changedGraph.Exits
        Assert.False(changedGraph.Entries.ContainsKey(point 1))

        // The raw graph's discarded-edge and missing-exit cases remain hostile
        // inputs. Ordinary duplicate branch destinations remain valid MIR.
        let generic = Pipeline.lower builtins hir
        let exit = block 90000 [] (Some(MirReturn(number 0)))

        let transformed blocks =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun mir ->
                    { mir with
                        Functions =
                            mir.Functions
                            |> List.map (fun row ->
                                if row.FunctionId = original.FunctionId then
                                    { row with Blocks = blocks }
                                else
                                    row) })
                generic

        for blocks, diagnostic in
            [ [ original.Blocks.Head; exit; exit ], "MIR012"
              [ { original.Blocks.Head with
                    Terminator = None } ],
              "MIR014"
              [ { original.Blocks.Head with
                    Terminator = Some(MirGoto(BlockId.create 90000)) } ],
              "MIR015" ] do
            match transformed blocks with
            | Error problem -> Assert.StartsWith(diagnostic, problem)
            | Ok() -> failwithf "malformed graph admitted: %s" diagnostic

        transformed
            [ { original.Blocks.Head with
                  Terminator = Some(MirBranch(condition, exit.Id, exit.Id)) }
              exit ]
        |> Helpers.get

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``shared call readings retain parameter order and exact snapshot contracts``() =
        let bound =
            Helpers.bind
                "module Main; func Get(left: i32, right: i32): i32 { return left + right; } export func Main(): i32 { return Get(20, 22); }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
        let body = MirLowering.lower builtins hir

        let identity name =
            (Hir.value hir).Bodies
            |> List.find (fun value -> value.Name = name)
            |> _.FunctionId

        let callee =
            body.Functions |> List.find (fun value -> value.FunctionId = identity "Get")

        let target = callee.FunctionId

        let arguments =
            [ 20; 22 ]
            |> List.mapi (fun index number ->
                let literal =
                    { Kind = MirInt32Constant number
                      Type = builtins.I32 }

                { Kind = MirPass(index, Look, false, None, literal)
                  Type = builtins.I32 })

        let call =
            { Kind = MirCall(target, List.rev arguments)
              Type = builtins.I32 }

        let terminator =
            Some(MirInvokeNoPanic(target, List.rev arguments, BlockId.create 100))

        let snapshot functions : BorrowModel.BorrowBoundaryFacts =
            { Calls =
                { FunctionAt = BorrowModel.functionLookup (fun _ _ -> ()) functions
                  BodyAt = BorrowModel.functionLookup (fun _ _ -> ()) functions
                  Imports = Map.empty
                  InterfaceMethods = Map.empty
                  Definitions = Map.empty
                  CallableRelations = fun _ -> RelationDescriptor.independent
                  SlotRelations = fun _ _ _ _ relations -> relations
                  AllocationBacked = (fun _ -> false)
                  CarriesBacking = (fun _ -> false)
                  RelationsStated = (fun _ -> true) }
              StructureFor = MirFacts.functionStructures ()
              Constructors = Map.empty
              TypeApplications = Map.empty
              FixedArrays = Map.empty
              Conformances = MirFacts.conformanceIndex []
              CallReadings = BorrowModel.callReadings () }

        let first = snapshot (Map.ofList [ target, callee ])

        let changed =
            { callee with
                Relations = RelationDescriptor.sharedLend }

        let second = snapshot (Map.ofList [ target, changed ])

        for facts, expected in [ first, callee.Relations; second, changed.Relations ] do
            let reading = BorrowCalls.directCall facts call |> Option.get
            Assert.Same(box reading, box (BorrowCalls.directCall facts call |> Option.get))
            let _, _, relations, _, ordered = reading
            Assert.Equal(expected, relations)
            Assert.Equal<MirValue list>(arguments, ordered)
            let termReading = BorrowCalls.terminatorCall facts terminator |> Option.get
            Assert.Same(box termReading, box (BorrowCalls.terminatorCall facts terminator |> Option.get))
            let _, _, termRelations, _, termArguments = termReading
            Assert.Equal(expected, termRelations)
            Assert.Equal<MirValue list>(arguments, termArguments)

        let absent = snapshot Map.empty
        Assert.Equal(None, BorrowCalls.directCall absent call)
        Assert.Equal(None, BorrowCalls.terminatorCall absent terminator)
        Assert.True((BorrowCalls.directCall first call).IsSome)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``MIR operator classification keeps exclusive results and partitions distinct``() =
        let typeDefinition (typeId: TypeId) (kind: MirTypeKind) : MirTypeDefinition =
            { TypeId = typeId
              Name = "TestType"
              Kind = kind
              Representation = None
              Sealed = true
              InlineOpaque = false
              ModuleOwned = false
              MoveOnlyRoot = false
              MustDropRoot = false
              NoSendRoot = false
              NoSuspendRoot = false
              EmptyCaseUpdateEligible = false
              Fields = []
              Cases = []
              FiniteScalar = None }

        let mutableSpan = TypeId.create 11
        let mutView = TypeId.create 12
        let span = TypeId.create 13
        let splitResult = TypeId.create 14
        let shared = TypeId.create 24
        let weak = TypeId.create 25

        let definitions =
            [ mutableSpan, typeDefinition mutableSpan (MirMutableSpan(TypeId.create 13))
              mutView, typeDefinition mutView (MirMutView(TypeId.create 13))
              span, typeDefinition span (MirSpan(TypeId.create 13))
              splitResult, typeDefinition splitResult (MirTuple [ mutableSpan; mutableSpan ])
              shared, typeDefinition shared (MirShared(TypeId.create 13))
              weak, typeDefinition weak (MirWeak(TypeId.create 13)) ]
            |> Map.ofList

        let sliced = MirOperation.binaryClassification definitions mutableSpan MirSpanSlice

        let sharedSlice = MirOperation.binaryClassification definitions span MirSpanSlice

        let indexed =
            MirOperation.binaryClassification definitions mutView MirFixedArrayIndex

        let split =
            MirOperation.binaryClassification definitions splitResult MirMutableSpanSplitAt

        let next = MirOperation.unaryClassification MirMutableSpanNext

        // A conversion can retain allocation backing without naming the old owner's place.
        Assert.False((MirOperation.unaryClassification MirOwnedArrayFromList).PreservesPlace)
        Assert.True((MirOperation.unaryClassification MirOwnedArrayFromList).Backing.IsSome)
        Assert.True((MirOperation.unaryClassification MirListAsSpan).PreservesPlace)
        Assert.True((MirOperation.unaryClassification MirViewRead).PreservesPlace)

        let sharedNext = MirOperation.unaryClassification MirSpanNext

        Assert.Equal(ReceiverMutationUse, (MirOperation.unaryClassification MirSmallListClear).ExclusiveUse)

        Assert.Equal(
            ReceiverMutationUse,
            (MirOperation.binaryClassification definitions span MirListAddReserved).ExclusiveUse
        )

        Assert.Equal(
            NoExclusiveUse,
            (MirOperation.binaryClassification definitions span (MirScopeSpawn(FunctionId.create 1))).ExclusiveUse
        )

        Assert.True(MirOperation.unaryChangesReceiver MirMutableSpanAsPointer)
        Assert.False(MirOperation.unaryChangesReceiver MirSpanAsPointer)

        Assert.Equal(
            Some SharedOperationLoan,
            (MirOperation.unaryClassification MirSpanAsPointer).Loan
            |> Option.map _.Authority
        )

        Assert.Equal(
            Some ExclusiveOperationLoan,
            (MirOperation.unaryClassification MirMutableSpanAsPointer).Loan
            |> Option.map _.Authority
        )

        Assert.True(MirOperation.unaryChangesReceiver MirSpanNext)
        Assert.Equal(Some SharedOperationLoan, sharedNext.Loan |> Option.map _.Authority)
        Assert.Equal(ReceiverChange.Changed, sharedNext.ReceiverChange)
        Assert.Equal(ReceiverChange.Changed, MirOperation.binaryReceiverChange definitions mutableSpan MirSpanSlice)

        Assert.Equal(
            ReceiverChange.ChangedWhenExclusive,
            MirOperation.binaryReceiverChange definitions span MirSpanSlice
        )

        Assert.Equal(
            { Loan =
                Some
                    { Authority = ExclusiveOperationLoan
                      HasBacking = true
                      ResultPath = DirectOperationResult }
              ExclusiveUse = ExclusiveLoanUse
              Backing = None
              PreservesPlace = false
              ReceiverChange = ReceiverChange.Changed },
            sliced
        )

        Assert.Equal(
            { Loan =
                Some
                    { Authority = ExclusiveOperationLoan
                      HasBacking = true
                      ResultPath = DirectOperationResult }
              ExclusiveUse = ExclusiveLoanUse
              Backing = None
              PreservesPlace = false
              ReceiverChange = ReceiverChange.Changed },
            indexed
        )

        Assert.Equal(
            { Loan = None
              ExclusiveUse = ExclusivePartitionUse
              Backing = None
              PreservesPlace = false
              ReceiverChange = ReceiverChange.Changed },
            split
        )

        Assert.Equal(
            { Loan =
                Some
                    { Authority = SharedOperationLoan
                      HasBacking = true
                      ResultPath = DirectOperationResult }
              ExclusiveUse = NoExclusiveUse
              Backing = None
              PreservesPlace = false
              ReceiverChange = ReceiverChange.ChangedWhenExclusive },
            sharedSlice
        )

        Assert.Equal(
            { Loan =
                Some
                    { Authority = ExclusiveOperationLoan
                      HasBacking = true
                      ResultPath = OptionPayloadOperationResult }
              ExclusiveUse = ExclusiveLoanUse
              Backing = None
              PreservesPlace = false
              ReceiverChange = ReceiverChange.Changed },
            next
        )

        let predecessor = BlockId.create 20

        let checkedResult: MirValue =
            { Kind = MirInvokeSuccess predecessor
              Type = splitResult }

        let operand: MirValue =
            { Kind = MirLoadLocal(LocalId.create 21)
              Type = mutableSpan }

        let index: MirValue =
            { Kind = MirUnsignedConstant 1UL
              Type = TypeId.create 22 }

        let directResult: MirValue =
            { Kind = MirBinary(operand, MirMutableSpanSplitAt, index)
              Type = splitResult }

        let checkedBlocks =
            Map.ofList
                [ predecessor,
                  { Id = predecessor
                    Instructions = []
                    Terminator =
                      Some(
                          MirCheckedBinary(
                              operand,
                              MirMutableSpanSplitAt,
                              index,
                              splitResult,
                              BlockId.create 23,
                              BlockId.create 24
                          )
                      ) } ]

        let directClassification = MirOperation.valueClassification definitions directResult

        let checkedClassification =
            MirFacts.checkedPredecessorValue checkedBlocks checkedResult
            |> Option.map (MirOperation.valueClassification definitions)
            |> Option.flatten

        Assert.Equal(directClassification, checkedClassification)
        Assert.Equal(None, MirFacts.checkedPredecessorValue Map.empty checkedResult)

        Assert.Equal(
            MirOperation.binaryReceiverChange definitions directResult.Type MirMutableSpanSplitAt,
            MirOperation.binaryReceiverChange definitions checkedResult.Type MirMutableSpanSplitAt
        )

        let directMutableSlice: MirValue =
            { Kind = MirBinary(operand, MirSpanSlice, index)
              Type = mutableSpan }

        let checkedMutableSlice: MirValue =
            { Kind = MirInvokeSuccess predecessor
              Type = mutableSpan }

        let checkedSliceBlocks =
            Map.ofList
                [ predecessor,
                  { Id = predecessor
                    Instructions = []
                    Terminator =
                      Some(
                          MirCheckedBinary(
                              operand,
                              MirSpanSlice,
                              index,
                              mutableSpan,
                              BlockId.create 25,
                              BlockId.create 28
                          )
                      ) } ]

        let directSliceClassification =
            MirOperation.valueClassification definitions directMutableSlice

        let checkedSliceClassification =
            MirFacts.checkedPredecessorValue checkedSliceBlocks checkedMutableSlice
            |> Option.map (MirOperation.valueClassification definitions)
            |> Option.flatten

        Assert.Equal(directSliceClassification, checkedSliceClassification)

        Assert.Equal(
            MirOperation.binaryReceiverChange definitions directMutableSlice.Type MirSpanSlice,
            MirOperation.binaryReceiverChange definitions checkedMutableSlice.Type MirSpanSlice
        )

        let sharedOperand: MirValue =
            { Kind = MirLoadLocal(LocalId.create 26)
              Type = shared }

        let directDowngrade: MirValue =
            { Kind = MirUnary(MirSharedDowngrade, sharedOperand)
              Type = weak }

        let checkedDowngrade: MirValue =
            { Kind = MirInvokeSuccess predecessor
              Type = weak }

        let checkedRefCountBlocks =
            Map.ofList
                [ predecessor,
                  { Id = predecessor
                    Instructions = []
                    Terminator =
                      Some(
                          MirCheckedRefCount(
                              MirSharedDowngrade,
                              sharedOperand,
                              weak,
                              BlockId.create 27,
                              BlockId.create 28
                          )
                      ) } ]

        let directBacking = MirOperation.valueClassification definitions directDowngrade

        let checkedBacking =
            MirFacts.checkedPredecessorValue checkedRefCountBlocks checkedDowngrade
            |> Option.map (MirOperation.valueClassification definitions)
            |> Option.flatten

        Assert.Equal(directBacking, checkedBacking)

        Assert.Equal(
            Some
                { ResultPath = DirectOperationResult
                  PreservePayloadDependencies = false },
            directBacking |> Option.bind (fun usage -> usage.Classification.Backing)
        )

        Assert.Equal(None, directBacking |> Option.bind (fun usage -> usage.Classification.Loan))

    // A chain of single-store locals (`let v{i} = v{i-1} + 1;`) resolves without one
    // stack frame per local (R15: 4,000 statements overflowed the CLI's stack), and so do
    // a chain into a cycle and a long cycle (R28 F2); each keeps the values the base
    // recursive walk gives, and a cycle still cuts at the load in progress.
    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``affine evaluation resolves long initializer chains without recursion per local``() =
        // On a thread with bukc's command stack (Program.CommandStackBytes), the production limit.
        let mutable failure = None

        let thread =
            Threading.Thread(
                (fun () ->
                    try
                        BorrowRelationTests.AffineChains()
                    with error ->
                        failure <- Some error),
                Program.CommandStackBytes
            )

        thread.Start()
        thread.Join()

        failure
        |> Option.iter (fun error -> Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw())

    static member private AffineChains() =
        let indexType = TypeId.create 7
        let local index = LocalId.create index

        let load index : MirValue =
            { Kind = MirLoadLocal(local index)
              Type = indexType }

        let constant value : MirValue =
            { Kind = MirUnsignedConstant value
              Type = indexType }

        let sum left right : MirValue =
            { Kind = MirBinary(left, MirAdd, right)
              Type = indexType }

        let length = 100000

        let chain step =
            [ 0, constant 0UL ]
            @ [ for index in 1..length -> index, sum (load (index - 1)) step ]
            |> List.map (fun (index, value) -> local index, value)
            |> Map.ofList

        let evaluate initializers ineligible value =
            BorrowPlaces.affineValueWith (BorrowPlaces.affineResolution Map.empty initializers ineligible) value

        let counted = chain (constant 1UL)
        Assert.Equal(Some(AffineConstant(uint64 length)), evaluate counted (fun _ -> false) (load length))
        // A non-affine step (an i32 constant) still walks the chain and names the local.
        let opaque =
            chain
                { Kind = MirInt32Constant 1
                  Type = indexType }

        Assert.Equal(Some(AffineLocal(local length)), evaluate opaque (fun _ -> false) (load length))
        // An ineligible link stops the chain there.
        Assert.Equal(
            Some(AffineLocalPlusConstant(local 11, 4L)),
            evaluate counted (fun candidate -> candidate = local 10) (load 15)
        )

        // Shared resolution: a later query, and a local's own initializer (the settle
        // walk), read the resolved chain.
        let resolution = BorrowPlaces.affineResolution Map.empty counted (fun _ -> false)
        Assert.Equal(Some(AffineConstant(uint64 length)), BorrowPlaces.affineValueWith resolution (load length))
        Assert.Equal(Some(AffineConstant 7UL), BorrowPlaces.affineInitializerValue resolution (local 7))
        Assert.Equal(Some(AffineConstant 8UL), BorrowPlaces.affineValueWith resolution (sum (load 7) (constant 1UL)))

        // A chain into a self-cycle (v0 = v0 + 1): the cycle cuts at v0 and the chain
        // above it names v0 (R28 F2; the base walk overflowed here).
        let intoCycle = counted |> Map.add (local 0) (sum (load 0) (constant 1UL))

        let cycleResolution =
            BorrowPlaces.affineResolution Map.empty intoCycle (fun _ -> false)

        Assert.Equal(
            Some(AffineLocalPlusConstant(local 0, int64 length)),
            BorrowPlaces.affineValueWith cycleResolution (load length)
        )

        Assert.Equal(None, BorrowPlaces.affineInitializerValue cycleResolution (local 0))

        Assert.Equal(
            Some(AffineLocalPlusConstant(local 0, int64 length)),
            BorrowPlaces.affineInitializerValue cycleResolution (local length)
        )

        // One long cycle (v{i} = v{i+1} + 1, the last reading v0): every load inside it
        // depends on the loads in progress, and the walk still keeps no frame per local.
        let ring =
            [ for index in 0 .. length - 1 -> local index, sum (load ((index + 1) % length)) (constant 1UL) ]
            |> Map.ofList

        let ringResolution = BorrowPlaces.affineResolution Map.empty ring (fun _ -> false)

        Assert.Equal(
            Some(AffineLocalPlusConstant(local (length - 1), int64 (length - 1))),
            BorrowPlaces.affineValueWith ringResolution (load 0)
        )

        Assert.Equal(
            Some(AffineLocalPlusConstant(local 0, int64 (length - 1))),
            BorrowPlaces.affineInitializerValue ringResolution (local 1)
        )

        // A cycle (a = b + 1, b = a + 1, c = a + 2) cuts at the load in progress. After
        // `c` keeps a's value, b's own initializer still reads a with b in progress
        // (R28 F1: a kept value serves only a load from outside its cycle).
        let cyclic =
            Map.ofList
                [ local 1, sum (load 2) (constant 1UL)
                  local 2, sum (load 1) (constant 1UL)
                  local 3, sum (load 1) (constant 2UL) ]

        let cyclicResolution =
            BorrowPlaces.affineResolution Map.empty cyclic (fun _ -> false)

        Assert.Equal(Some(AffineLocalPlusConstant(local 2, 3L)), BorrowPlaces.affineValueWith cyclicResolution (load 3))
        Assert.Equal(Some(AffineLocalPlusConstant(local 2, 1L)), BorrowPlaces.affineValueWith cyclicResolution (load 1))

        Assert.Equal(
            Some(AffineLocalPlusConstant(local 1, 1L)),
            BorrowPlaces.affineInitializerValue cyclicResolution (local 2)
        )

        Assert.Equal(Some(AffineLocalPlusConstant(local 1, 1L)), BorrowPlaces.affineValueWith cyclicResolution (load 2))

    // Shared resolutions answer every query as the base recursive walk does (R28 F1):
    // random small load graphs (chains, diamonds, cycles, ineligible and uninitialized
    // locals, opaque steps), each queried in a random order for values and for each
    // local's own initializer with the local in progress, against a copy of the base walk.
    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``shared affine resolutions match the base walk on random load graphs``() =
        let indexType = TypeId.create 7
        let local index = LocalId.create index

        let value kind : MirValue = { Kind = kind; Type = indexType }

        let rec baseValue initializers ineligible visiting (evaluated: MirValue) =
            match evaluated.Kind with
            | MirUnsignedConstant constant -> Some(AffineConstant constant)
            | MirLoadLocal loaded when not (Set.contains loaded visiting) && not (ineligible loaded) ->
                Map.tryFind loaded initializers
                |> Option.bind (baseValue initializers ineligible (Set.add loaded visiting))
                |> Option.orElse (Some(AffineLocal loaded))
            | MirBinary(left, MirAdd, right) ->
                match
                    baseValue initializers ineligible visiting left, baseValue initializers ineligible visiting right
                with
                | Some(AffineLocal loaded), Some(AffineConstant offset)
                | Some(AffineConstant offset), Some(AffineLocal loaded) when offset <= uint64 Int64.MaxValue ->
                    Some(AffineLocalPlusConstant(loaded, int64 offset))
                | Some(AffineLocalPlusConstant(loaded, current)), Some(AffineConstant offset)
                | Some(AffineConstant offset), Some(AffineLocalPlusConstant(loaded, current)) when
                    offset <= uint64 Int64.MaxValue && current <= Int64.MaxValue - int64 offset
                    ->
                    Some(AffineLocalPlusConstant(loaded, current + int64 offset))
                | Some(AffineConstant left), Some(AffineConstant right) when left <= UInt64.MaxValue - right ->
                    Some(AffineConstant(left + right))
                | _ -> None
            | _ -> None

        let random = Random 2810
        let locals = 7

        let rec form depth =
            match random.Next 10 with
            | 0
            | 1
            | 2 -> value (MirUnsignedConstant(uint64 (random.Next 4)))
            | 7
            | 8 when depth > 0 -> value (MirBinary(form (depth - 1), MirAdd, form (depth - 1)))
            | 9 -> value (MirInt32Constant 1)
            | _ -> value (MirLoadLocal(local (1 + random.Next(locals + 1))))

        let mutable checks = 0

        for _ in 1..3000 do
            let initializers =
                [ for index in 1..locals do
                      if random.Next 7 > 0 then
                          local index, form 2 ]
                |> Map.ofList

            let ineligibleLocals =
                [ for index in 1..locals do
                      if random.Next 7 = 0 then
                          local index ]
                |> Set.ofList

            let ineligible candidate = ineligibleLocals.Contains candidate

            let resolution = BorrowPlaces.affineResolution Map.empty initializers ineligible

            for _ in 1..12 do
                if random.Next 2 = 0 then
                    let queried = form 2

                    Assert.Equal(
                        baseValue initializers ineligible Set.empty queried,
                        BorrowPlaces.affineValueWith resolution queried
                    )
                else
                    let own = local (1 + random.Next locals)

                    Assert.Equal(
                        Map.tryFind own initializers
                        |> Option.bind (baseValue initializers ineligible (Set.singleton own)),
                        BorrowPlaces.affineInitializerValue resolution own
                    )

                checks <- checks + 1

        Assert.Equal(36000, checks)

    // The one reaching-definition memo keeps each variant apart (R28 F5): at the same
    // point, local and selection, a walk that follows moves and one that does not, and a
    // walk with a carrier's supplemental mutation points and one without, give different
    // results, whichever is asked first.
    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``reaching store memo separates followed moves and supplemental points``() =
        let bound =
            Helpers.bind "module Main; export func Main(): i32 { return 0; }" |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
        let original = (MirLowering.lower builtins hir).Functions |> List.exactlyOne
        let a = LocalId.create 100

        let number value =
            { Kind = MirInt32Constant value
              Type = builtins.I32 }

        let moved =
            { Kind =
                MirTransfer(
                    true,
                    None,
                    { Kind = MirLoadLocal a
                      Type = builtins.I32 }
                )
              Type = builtins.I32 }

        // p0 declares a, p1 stores 1, p2 evaluates a constant, p3 moves a out, p4 follows.
        let body =
            { original with
                Blocks =
                    [ { original.Blocks.Head with
                          Id = BlockId.create 20
                          Instructions =
                              [ MirDeclareLocal(a, true, builtins.I32)
                                MirStoreLocal(a, number 1)
                                MirEvaluate(number 5)
                                MirEvaluate moved
                                MirEvaluate(number 6) ]
                          Terminator = Some(MirReturn(number 0)) } ] }

        let boundary: BorrowModel.BorrowBoundaryFacts =
            { Calls =
                { FunctionAt = BorrowModel.functionLookup (fun _ _ -> ()) Map.empty
                  BodyAt = BorrowModel.functionLookup (fun _ _ -> ()) Map.empty
                  Imports = Map.empty
                  InterfaceMethods = Map.empty
                  Definitions = Map.empty
                  CallableRelations = fun _ -> RelationDescriptor.independent
                  SlotRelations = fun _ _ _ _ relations -> relations
                  AllocationBacked = (fun _ -> false)
                  CarriesBacking = (fun _ -> false)
                  RelationsStated = (fun _ -> true) }
              StructureFor = MirFacts.functionStructures ()
              Constructors = Map.empty
              TypeApplications = Map.empty
              FixedArrays = Map.empty
              Conformances = MirFacts.conformanceIndex []
              CallReadings = BorrowModel.callReadings () }

        let graphs = Dictionary<FunctionId, BorrowModel.BorrowStoreGraph>()
        let graph = BorrowRecovery.graphFor boundary graphs body

        let point index =
            graph.PointIds[(BlockId.create 20, index)]

        let recovery () : BorrowModel.BorrowRecoveryFacts =
            { Builtins = builtins
              TypeParameters = Set.empty
              CopyBound = Unchecked.defaultof<_>
              Copy = Unchecked.defaultof<_>
              CanonicalDisjointFunctionId = None
              Boundary = boundary
              Function = body
              Graphs = graphs
              ReachingStores = Dictionary()
              BorrowTypes = Set.empty
              AllocationBackedTypes = Set.empty
              CallableTypes = Set.empty
              WriteTokenHolderTypes = Set.empty
              CanHoldCallable = fun _ _ -> false
              Blocks = graph.BlocksById
              StoreCounts = graph.StoreCounts
              MutableLocals = Set.empty
              ScopeBodyCaptures = None
              PointIds = graph.PointIds
              Problem = RecoveryProblem.create MirDiagnosticOrder.unmapped }

        let stored = [ point 1, number 1, [] ]
        // After the move: the plain walk ends at the retiring transfer, the walk through
        // moves reaches the store.
        let retired = [], true, false, [], true
        let throughMove = stored, false, false, [], true
        // Before the move: the constant at p2 is a supplemental mutation point.
        let plain = stored, false, false, [], true
        let supplemented = stored, true, false, [ point 2, point 3, true ], false

        let queries: (string * (BorrowModel.BorrowRecoveryFacts -> _) * _) list =
            [ "plain after the move", (fun facts -> BorrowRecovery.storesReaching facts graph (point 4) a []), retired
              "through moves",
              (fun facts -> BorrowRecovery.storesReachingThroughMoves facts graph (point 4) a []),
              throughMove
              "plain before the move", (fun facts -> BorrowRecovery.storesReaching facts graph (point 3) a []), plain
              "with supplemental points",
              (fun facts -> BorrowRecovery.storesReachingWithEntries facts graph [ point 2 ] (point 3) a []),
              supplemented ]

        for order in [ queries; List.rev queries ] do
            let facts = recovery ()

            for name, query, expected in order do
                Assert.True((expected = query facts), name)
                // A repeated query is a memo hit with the same result.
                Assert.True((expected = query facts), name)

            Assert.Equal(4, facts.ReachingStores.Count)

    // The view walks' memo keeps followed repoints apart and belongs to one origin facts
    // value (R28 F3, F5): a token place a Change pass may replace views what a closure
    // stores into it only when repoints are followed, whichever is asked first, and a copy
    // of the origin facts with other affine facts gets its own memo.
    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``view alias memo separates repoints and follows its origin facts``() =
        let mutView = TypeId.create 12
        let target = LocalId.create 1
        let token = LocalId.create 2

        let definition: MirTypeDefinition =
            { TypeId = mutView
              Name = "TestType"
              Kind = MirMutView(TypeId.create 13)
              Representation = None
              Sealed = true
              InlineOpaque = false
              ModuleOwned = false
              MoveOnlyRoot = false
              MustDropRoot = false
              NoSendRoot = false
              NoSuspendRoot = false
              EmptyCaseUpdateEligible = false
              Fields = []
              Cases = []
              FiniteScalar = None }

        let place local : Place = { Root = local; Projections = [] }

        let boundary: BorrowModel.BorrowBoundaryFacts =
            { Calls =
                { FunctionAt = BorrowModel.functionLookup (fun _ _ -> ()) Map.empty
                  BodyAt = BorrowModel.functionLookup (fun _ _ -> ()) Map.empty
                  Imports = Map.empty
                  InterfaceMethods = Map.empty
                  Definitions = Map.ofList [ mutView, definition ]
                  CallableRelations = fun _ -> RelationDescriptor.independent
                  SlotRelations = fun _ _ _ _ relations -> relations
                  AllocationBacked = (fun _ -> false)
                  CarriesBacking = (fun _ -> false)
                  RelationsStated = (fun _ -> true) }
              StructureFor = MirFacts.functionStructures ()
              Constructors = Map.empty
              TypeApplications = Map.empty
              FixedArrays = Map.empty
              Conformances = MirFacts.conformanceIndex []
              CallReadings = BorrowModel.callReadings () }

        let affine ineligible : BorrowModel.AffineScope =
            { Initializers = Map.empty
              Ineligible = ineligible
              Stores = Map.empty
              Resolution = BorrowPlaces.affineResolution Map.empty Map.empty ineligible.Contains }

        let origins () : BorrowModel.BorrowOriginFacts =
            { Boundary = boundary
              Blocks = Map.empty
              Initializers = Map.empty
              ImmutableLocals = Set.empty
              Affine = affine (Set.singleton target)
              Snapshots = Map.empty
              SnapshotPoints = Map.empty
              ArgumentTemporaries = Map.empty
              Views =
                { Definitions = Map.empty
                  LocalTypes = Map.ofList [ target, mutView; token, mutView ]
                  ClosureStores =
                    lazy
                        [ place target,
                          { Kind = MirLoadLocal token
                            Type = mutView } ] } }

        let repointed = [ place target; place token ]
        let unrepointed = [ place target ]

        for repointsFirst in [ true; false ] do
            let facts = origins ()

            let ask repoints =
                let expected = if repoints then repointed else unrepointed
                Assert.Equal<Place list>(expected, BorrowIssue.viewedAliasesWith repoints facts (place target))

            ask repointsFirst
            ask (not repointsFirst)
            ask repointsFirst

            // A copy whose target may not be replaced follows no repoint, although the
            // original's memo holds the repointed aliases.
            let copy = { facts with Affine = affine Set.empty }

            Assert.Equal<Place list>(unrepointed, BorrowIssue.viewedAliasesWith true copy (place target))
            Assert.Equal<Place list>(repointed, BorrowIssue.viewedAliasesWith true facts (place target))

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``unknown fixed-array read records a whole-array read fact``() =
        let root = LocalId.create 31
        let index = LocalId.create 32
        let sourceType = TypeId.create 33
        let resultType = TypeId.create 34
        let indexType = TypeId.create 35

        let source: MirValue =
            { Kind = MirLoadLocal root
              Type = sourceType }

        let indexLocal: MirValue =
            { Kind = MirLoadLocal index
              Type = indexType }

        let one: MirValue =
            { Kind = MirUnsignedConstant 1UL
              Type = indexType }

        let indexValue: MirValue =
            { Kind = MirBinary(indexLocal, MirSubtract, one)
              Type = indexType }

        let value: MirValue =
            { Kind = MirBinary(source, MirFixedArrayIndex, indexValue)
              Type = resultType }

        let calls: BorrowModel.BorrowCallFacts =
            { FunctionAt = BorrowModel.functionLookup (fun _ _ -> ()) Map.empty
              BodyAt = BorrowModel.functionLookup (fun _ _ -> ()) Map.empty
              Imports = Map.empty
              InterfaceMethods = Map.empty
              Definitions = Map.empty
              CallableRelations = fun _ -> Unchecked.defaultof<_>
              SlotRelations = fun _ _ _ _ relations -> relations
              AllocationBacked = (fun _ -> false)
              CarriesBacking = (fun _ -> false)
              RelationsStated = (fun _ -> true) }

        let boundary: BorrowModel.BorrowBoundaryFacts =
            { Calls = calls
              StructureFor = MirFacts.functionStructures ()
              Constructors = Map.empty
              TypeApplications = Map.empty
              FixedArrays = Map.empty
              Conformances = MirFacts.conformanceIndex []
              CallReadings = BorrowModel.callReadings () }

        let affine: BorrowModel.AffineScope =
            { Initializers = Map.empty
              Ineligible = Set.empty
              Stores = Map.empty
              Resolution = BorrowPlaces.affineResolution Map.empty Map.empty (fun _ -> false) }

        Assert.True(BorrowAffine.affineValueFor Map.empty affine indexValue |> Option.isNone)

        let origins: BorrowModel.BorrowOriginFacts =
            { Boundary = boundary
              Blocks = Map.empty
              Initializers = Map.empty
              ImmutableLocals = Set.empty
              Affine = affine
              Snapshots = Map.empty
              SnapshotPoints = Map.empty
              ArgumentTemporaries = Map.empty
              Views = BorrowModel.BorrowViewDefinitions.empty }

        let accesses = ResizeArray<Access>()

        let pass: BorrowAccesses.AccessPass =
            { Origins = origins
              Recovery = Unchecked.defaultof<_>
              State = Unchecked.defaultof<_>
              AccessFacts = Unchecked.defaultof<_>
              Entries = []
              SuccessorsByPoint = DenseMap.ofSeq PointId.value 0 []
              PredecessorsByPoint = DenseMap.ofSeq PointId.value 0 []
              TerminatorsByPoint = DenseMap.ofSeq PointId.value 0 []
              Accesses = accesses
              CrossingDemands = ResizeArray<CrossingDemand>()
              OwnerCreationPayloads = System.Collections.Generic.HashSet<PointId * Place>()
              SuspensionDemands = ResizeArray<SuspensionDemand>()
              ReservationWork = 0 }

        let at = point 9

        BorrowAccesses.addReadAccesses pass [] at None [ value ]

        Assert.Equal(1, accesses.Count)

        Assert.Equal<Access>(
            { Point = at
              Place =
                { Root = root
                  Projections = [ RangeProjection(0UL, UInt64.MaxValue) ] }
              Kind = ReadAccess },
            accesses[0]
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``bounded affine disjointness proves only finite checked forms``() =
        let left = AffineLocal(LocalId.create 1)
        let right = AffineLocal(LocalId.create 2)

        let distinct, distinctTelemetry =
            MirDisjointness.proveDistinct [ AffineNotEqual(left, right) ] left right

        Assert.True distinct
        Assert.Equal(1, distinctTelemetry.AffineQueries)

        let ranges, rangeTelemetry =
            MirDisjointness.proveRanges
                []
                { Start = left
                  EndExclusive = AffineLocalPlusConstant(LocalId.create 1, 4L) }
                { Start = AffineLocalPlusConstant(LocalId.create 1, 4L)
                  EndExclusive = AffineLocalPlusConstant(LocalId.create 1, 7L) }

        Assert.True ranges
        Assert.InRange(rangeTelemetry.ProofDepth, 1, 2)

        let unknown, _ = MirDisjointness.proveDistinct [] left right

        let invalid, _ =
            MirDisjointness.proveRanges
                []
                { Start = AffineConstant System.UInt64.MaxValue
                  EndExclusive = AffineConstant 0UL }
                { Start = AffineConstant 0UL
                  EndExclusive = AffineConstant 1UL }

        Assert.False unknown
        Assert.False invalid

        let mid = AffineLocal(LocalId.create 3)
        let count = AffineLocal(LocalId.create 4)

        let splitFacts =
            [ AffineLessOrEqual(AffineConstant 0UL, mid); AffineLessOrEqual(mid, count) ]

        let split, _ =
            MirDisjointness.proveRanges
                splitFacts
                { Start = AffineConstant 0UL
                  EndExclusive = mid }
                { Start = mid; EndExclusive = count }

        Assert.True split

        let _, cutoff =
            MirDisjointness.proveDistinct (List.replicate 129 (AffineEqual(left, left))) left right

        Assert.Equal(1, cutoff.CutoffCount)

        let cutoffInput =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = loan 10
                    Place = place 10 [ AffineIndexProjection left ]
                    Kind = ExclusiveLoan
                    Point = point 0 }
                  { Loan = loan 11
                    Place = place 10 [ AffineIndexProjection right ]
                    Kind = ExclusiveLoan
                    Point = point 0 } ]
                [ loan 10, point 1; loan 11, point 1 ]
                []
                []
                []

        let cutoffSolution =
            RelationSolve.admitted
                { cutoffInput with
                    AffineFacts = [ point 0, AffineCutoff; point 1, AffineCutoff ] }

        Assert.NotEmpty cutoffSolution.Errors
        Assert.True(cutoffSolution.Telemetry.CutoffCount > 0)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``relation solver rejects quadratic retained fact inputs before allocation``() =
        let hostile =
            input
                [ 0..1499 ]
                []
                [ for index in 0..1499 ->
                      { Loan = loan index
                        Place = place index []
                        Kind = SharedLoan
                        Point = point 0 } ]
                []
                []
                []
                []

        // A typed refusal, never an exception (BORROW-CORE-001 T2.6).
        Assert.Equal(
            Error
                { Limit = "relation-retained-facts"
                  Maximum = 2097152L
                  Observed = 2250000L },
            Relations.solve hostile |> Result.map ignore
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``relation solver refuses work past the budget as a typed capacity``() =
        let shared count =
            input
                [ 0 ]
                []
                [ for index in 0 .. count - 1 ->
                      { Loan = loan index
                        Place = place index []
                        Kind = SharedLoan
                        Point = point 0 } ]
                []
                []
                []
                []

        // The largest admitted width of this shape stays inside the work budget (8388608).
        match Relations.solve (shared 4095) with
        | Ok solved -> Assert.Equal(8386564, solved.Telemetry.WorklistOperations)
        | Error capacity -> failwithf "expected an admitted solve, got %A" capacity

        // One loan more crosses it during the solve: the first charge past the maximum is the
        // typed refusal, never an escaping exception (BORROW-CORE-001 T2.6, review F1).
        Assert.Equal(
            Error
                { Limit = "relation-work"
                  Maximum = 8388608L
                  Observed = 8388609L },
            Relations.solve (shared 4096) |> Result.map ignore
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``crossing evidence is closed and requirements fail closed``() =
        let owner = place 1 []
        let at = point 0
        let baseInput = input [ 0 ] [] [] [] [] [] []

        let accepted =
            RelationSolve.admitted
                { baseInput with
                    CrossingEvidence =
                        [ { Place = owner; Fact = ShareRequired }
                          { Place = owner; Fact = SyncRequired } ]
                    CrossingDemands =
                        [ { Point = at
                            Place = owner
                            Fact = ShareRequired } ] }

        Assert.Empty accepted.Errors

        let forged =
            RelationSolve.admitted
                { baseInput with
                    CrossingEvidence =
                        [ { Place = owner; Fact = SendRequired }
                          { Place = owner; Fact = NoSendRequired } ]
                    CrossingDemands =
                        [ { Point = at
                            Place = owner
                            Fact = SyncRequired } ] }

        Assert.Contains(ContradictoryCrossingEvidence owner, forged.Errors)
        Assert.Contains(UnsatisfiedCrossingDemand(at, owner, SyncRequired), forged.Errors)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``NLL ends a shared loan at its last use across a loop``() =
        let root = place 1 []
        let borrowed = loan 1

        let solved =
            input
                [ 0; 1; 2; 3 ]
                [ 0, 1; 1, 2; 2, 1; 2, 3 ]
                [ { Loan = borrowed
                    Place = root
                    Kind = SharedLoan
                    Point = point 0 } ]
                [ borrowed, point 1 ]
                []
                []
                [ { Point = point 3
                    Place = root
                    Kind = WriteAccess } ]
            |> RelationSolve.admitted

        Assert.Empty solved.Errors
        Assert.Contains((borrowed, point 1), solved.LoanStates.Value.LiveLoans)
        Assert.DoesNotContain((borrowed, point 3), solved.LoanStates.Value.LiveLoans)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``mutually exclusive branch loans remain exclusive at their join``() =
        let root = place 1 []

        let solve edges =
            input
                [ 0; 1; 2; 3; 4 ]
                edges
                [ { Loan = loan 1
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 1 }
                  { Loan = loan 2
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 2 } ]
                [ loan 1, point 3; loan 2, point 3 ]
                []
                []
                []
            |> RelationSolve.admitted

        Assert.Empty((solve [ 0, 1; 0, 2; 1, 3; 2, 3; 3, 4 ]).Errors)

        Assert.Contains(
            solve [ 0, 1; 1, 2; 2, 3; 3, 4 ] |> _.Errors,
            function
            | ConflictingLoans _ -> true
            | _ -> false
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``backing and invalidation loans preserve distinct access laws``() =
        let root = place 1 []

        let solve kind access =
            let borrowed = loan 1

            input
                [ 0; 1; 2 ]
                [ 0, 1; 1, 2 ]
                [ { Loan = borrowed
                    Place = root
                    Kind = kind
                    Point = point 0 } ]
                [ borrowed, point 2 ]
                []
                []
                [ { Point = point 1
                    Place = root
                    Kind = access } ]
            |> RelationSolve.admitted

        Assert.Empty((solve BackingLoan WriteAccess).Errors)
        Assert.NotEmpty((solve BackingLoan MoveAccess).Errors)
        Assert.NotEmpty((solve InvalidationLoan WriteAccess).Errors)
        Assert.Empty((solve InvalidationLoan ReadAccess).Errors)

        let composite =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = loan 1
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 0 }
                  { Loan = loan 2
                    Place = root
                    Kind = InvalidationLoan
                    Point = point 0 } ]
                [ loan 1, point 1; loan 2, point 1 ]
                []
                []
                []
            |> RelationSolve.admitted

        Assert.Empty composite.Errors

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``write through a MutView uses only its contained exclusive authority``() =
        let backing = place 1 [ IndexProjection 0 ]

        let writtenField =
            { backing with
                Projections = backing.Projections @ [ FieldProjection(FieldId.create 1) ] }

        let carrier = place 2 []
        let independentCarrier = place 3 []

        let issue id source kind =
            { Loan = loan id
              Place = source
              Kind = kind
              Point = point 0 }

        let solveWith accessCarrier issues carriers sameAuthority =
            let relationInput =
                input
                    [ 0; 1; 2 ]
                    [ 0, 1; 1, 2 ]
                    issues
                    (issues |> List.map (fun issue -> issue.Loan, point 2))
                    []
                    []
                    [ { Point = point 1
                        Place = writtenField
                        Kind = WriteThroughAccess accessCarrier } ]

            { relationInput with
                LoanCarriers = carriers
                SameAuthorityLoans = sameAuthority }
            |> RelationSolve.admitted

        let solve issues carriers sameAuthority =
            solveWith carrier issues carriers sameAuthority

        let own = solve [ issue 1 backing ExclusiveLoan ] [ loan 1, carrier ] []
        Assert.Empty own.Errors

        let shared = solve [ issue 2 (place 1 []) SharedLoan ] [ loan 2, carrier ] []

        Assert.Contains(
            shared.Errors,
            function
            | ConflictingAccess(_, loanId, WriteThroughAccess accessCarrier) ->
                loanId = loan 2 && accessCarrier = carrier
            | _ -> false
        )

        let independent =
            solve
                [ issue 3 backing ExclusiveLoan; issue 4 backing ExclusiveLoan ]
                [ loan 3, carrier; loan 4, independentCarrier ]
                []

        Assert.Contains(
            independent.Errors,
            function
            | ConflictingAccess(_, loanId, WriteThroughAccess accessCarrier) ->
                loanId = loan 4 && accessCarrier = carrier
            | _ -> false
        )

        let disjoint =
            solve
                [ issue 4 backing ExclusiveLoan
                  issue 5 (place 1 [ IndexProjection 1 ]) ExclusiveLoan ]
                [ loan 4, carrier; loan 5, independentCarrier ]
                []

        Assert.Empty disjoint.Errors

        let ancestorCarrier =
            solveWith
                (place 2 [ FieldProjection(FieldId.create 2) ])
                [ issue 6 backing ExclusiveLoan ]
                [ loan 6, place 2 [] ]
                []

        Assert.NotEmpty ancestorCarrier.Errors

        let uncertainSource =
            solve [ issue 7 (place 1 [ RangeProjection(0UL, 4UL) ]) ExclusiveLoan ] [ loan 7, carrier ] []

        Assert.NotEmpty uncertainSource.Errors

        let sharedAuthorityAlias =
            solve
                [ issue 8 backing ExclusiveLoan; issue 9 backing ExclusiveLoan ]
                [ loan 8, carrier; loan 9, independentCarrier ]
                [ loan 8, loan 9 ]

        Assert.Empty sharedAuthorityAlias.Errors

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``affine disjointness accepts only authenticated no-wrap addition``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.bindKernelFixture
                context
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } struct Holder { Values: [Cell; 2]; } func ReadAdjacent(change holder: Holder, index: usize): i32 { let left = holder.Values.GetMutChecked(index); let right = holder.Values.GetMutChecked(index + 1); return match left { .None => 0, .Some(leftValue) => match right { .None => 0, .Some(rightValue) => leftValue.Value + rightValue.Value, }, }; } export func Main(): i32 { return 42; }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let mutable admitted = None

        generic
        |> Pipeline.tryAdmitSemanticGenericUnchecked (fun body ->
            admitted <- Some body
            body)
        |> Helpers.get
        |> ignore

        let raw = admitted.Value

        let checkedAdd =
            raw.Functions
            |> List.collect _.Blocks
            |> List.pick (fun block ->
                match block.Terminator with
                | Some(MirCheckedBinary(left, MirAdd, right, resultType, success, panic)) ->
                    Some(block.Id, left, right, resultType, success, panic)
                | _ -> None)

        let predecessor, left, right, resultType, success, panic = checkedAdd

        let forgeTerminator replacement (body: UncheckedMir) =
            let mutable changed = false

            let functions =
                body.Functions
                |> List.map (fun function' ->
                    { function' with
                        Blocks =
                            function'.Blocks
                            |> List.map (fun block ->
                                { block with
                                    Terminator =
                                        if block.Id = predecessor then
                                            changed <- true
                                            replacement block.Terminator
                                        else
                                            block.Terminator }) })

            Assert.True(changed)
            { body with Functions = functions }

        let uncheckedAdd _ =
            Some(
                MirBranch(
                    { Kind = MirBinary(left, MirAdd, right)
                      Type = resultType },
                    success,
                    panic
                )
            )

        match Pipeline.tryAdmitSemanticGenericUnchecked (forgeTerminator uncheckedAdd) generic with
        | Error _ -> ()
        | Ok _ -> failwith "forged unchecked usize addition minted affine disjointness"

        let panicResult _ =
            Some(MirCheckedBinary(left, MirAdd, right, resultType, panic, success))

        match Pipeline.tryAdmitSemanticGenericUnchecked (forgeTerminator panicResult) generic with
        | Error _ -> ()
        | Ok _ -> failwith "checked usize panic edge minted affine disjointness"

        Assert.Contains(raw.Functions |> List.collect _.Blocks, fun block -> block.Id = success && block.Id <> panic)

        Assert.Contains(
            raw.Functions |> List.collect _.Blocks,
            fun block -> block.Id = panic && block.Terminator = Some MirPanic
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``overlap is field-sensitive but roots overlap every projection``() =
        let left = place 1 [ FieldProjection(FieldId.create 1) ]
        let right = place 1 [ FieldProjection(FieldId.create 2) ]
        let root = place 1 []

        Assert.False(Relations.placeOverlaps left right)
        Assert.True(Relations.placeOverlaps root left)
        Assert.False(Relations.placeOverlaps (place 1 [ IndexProjection 0 ]) (place 1 [ IndexProjection 1 ]))

        Assert.False(
            Relations.placeOverlaps (place 1 [ RangeProjection(0UL, 4UL) ]) (place 1 [ RangeProjection(4UL, 8UL) ])
        )

        Assert.True(
            Relations.placeOverlaps (place 1 [ RangeProjection(0UL, 5UL) ]) (place 1 [ RangeProjection(4UL, 8UL) ])
        )

        let solved =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = loan 1
                    Place = left
                    Kind = SharedLoan
                    Point = point 0 } ]
                [ loan 1, point 1 ]
                []
                []
                [ { Point = point 1
                    Place = right
                    Kind = WriteAccess } ]
            |> RelationSolve.admitted

        Assert.Empty solved.Errors

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        Helpers.bindKernelFixture
            context
            "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } struct Holder { Values: [Cell; 2]; } export func Main(): i32 { var holder = Holder { Values: [Cell { Value: 20 }, Cell { Value: 22 }] }; let left = holder.Values.GetMutChecked(0); let right = holder.Values.GetMutChecked(1); return match left { .None => 0, .Some(leftValue) => match right { .None => 0, .Some(rightValue) => leftValue.Value + rightValue.Value, }, }; }"
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        let adjacent =
            Helpers.bindKernelFixture
                context
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } struct Holder { Values: [Cell; 2]; } func ReadAdjacent(change holder: Holder, index: usize): i32 { let left = holder.Values.GetMutChecked(index); let right = holder.Values.GetMutChecked(index + 1); return match left { .None => 0, .Some(leftValue) => match right { .None => 0, .Some(rightValue) => leftValue.Value + rightValue.Value, }, }; } export func Main(): i32 { var holder = Holder { Values: [Cell { Value: 20 }, Cell { Value: 22 }] }; return ReadAdjacent(change holder, 0); }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        adjacent
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        let nonlinearIndices =
            Helpers.bindKernelFixture
                context
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } struct Holder { Values: [Cell; 2]; } func ReadNonlinear(change holder: Holder, index: usize): i32 { let left = holder.Values.GetMutChecked(index); let right = holder.Values.GetMutChecked(index * 2); return match left { .None => 0, .Some(leftValue) => match right { .None => 0, .Some(rightValue) => leftValue.Value + rightValue.Value, }, }; } export func Main(): i32 { var holder = Holder { Values: [Cell { Value: 20 }, Cell { Value: 22 }] }; return ReadNonlinear(change holder, 0); }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        match nonlinearIndices with
        | Error problem when problem.Contains("missing: distinct bounded indices") -> ()
        | Error problem -> failwith $"wrong nonlinear-index proof failure: {problem}"
        | Ok _ -> failwith "nonlinear indices minted an unproven disjointness fact"

        Helpers.bindKernelFixture
            context
            "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } struct Holder { Values: [Cell; 2]; } view struct SplitView { Left: MutView[Cell]; Right: MutView[Cell]; } func SplitBoth(change holder: Holder): SplitView [pure, noalloc, borrows(result.Left, holder), backed_by(result.Left, holder), borrows(result.Right, holder), backed_by(result.Right, holder), disjoint(result.Left, result.Right)] { let left = match holder.Values.GetMutChecked(0) { .None => panic, .Some(value) => value, }; let right = match holder.Values.GetMutChecked(1) { .None => panic, .Some(value) => value, }; return SplitView { Left: left, Right: right }; } export func Main(): i32 { var holder = Holder { Values: [Cell { Value: 20 }, Cell { Value: 22 }] }; let split = SplitBoth(change holder); return split.Left.Value + split.Right.Value; }"
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        let forgedSplit =
            Helpers.bindKernelFixture
                context
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } struct Holder { Values: [Cell; 2]; } view struct SplitView { Left: MutView[Cell]; Right: MutView[Cell]; } func SplitBoth(change holder: Holder): SplitView [pure, noalloc, borrows(result.Left, holder), backed_by(result.Left, holder), borrows(result.Right, holder), backed_by(result.Right, holder), disjoint(result.Left, result.Right)] { let left = match holder.Values.GetMutChecked(0) { .None => panic, .Some(value) => value, }; let right = match holder.Values.GetMutChecked(0) { .None => panic, .Some(value) => value, }; return SplitView { Left: left, Right: right }; } export func Main(): i32 { return 42; }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        match
            forgedSplit
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Error problem when problem.StartsWith("MIR061") -> ()
        | Error problem -> failwith $"wrong forged Disjoint failure: {problem}"
        | Ok _ -> failwith "declared Disjoint minted overlapping exclusive results"

        let dynamicIndices =
            Helpers.bindKernelFixture
                context
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } struct Holder { Values: [Cell; 2]; } func ReadBoth(change holder: Holder, leftIndex: usize, rightIndex: usize): i32 { let left = holder.Values.GetMutChecked(leftIndex); let right = holder.Values.GetMutChecked(rightIndex); return match left { .None => 0, .Some(leftValue) => match right { .None => 0, .Some(rightValue) => leftValue.Value + rightValue.Value, }, }; } export func Main(): i32 { var holder = Holder { Values: [Cell { Value: 20 }, Cell { Value: 22 }] }; return ReadBoth(change holder, 0, 1); }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        match dynamicIndices with
        | Error problem when problem.Contains("missing: distinct bounded indices") -> ()
        | Error problem -> failwith $"wrong dynamic-index proof failure: {problem}"
        | Ok _ -> failwith "dynamic indices minted an unproven disjointness fact"

        Helpers.bindKernelFixture
            context
            "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } struct Holder { Values: [Cell; 2]; } func ReadDistinct(change holder: Holder, leftIndex: usize, rightIndex: usize): i32 { if leftIndex == rightIndex { return 0; } let left = holder.Values.GetMutChecked(leftIndex); let right = holder.Values.GetMutChecked(rightIndex); return match left { .None => 0, .Some(leftValue) => match right { .None => 0, .Some(rightValue) => leftValue.Value + rightValue.Value, }, }; } export func Main(): i32 { var holder = Holder { Values: [Cell { Value: 20 }, Cell { Value: 22 }] }; return ReadDistinct(change holder, 0, 1); }"
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        let changedIndex =
            Helpers.bindKernelFixture
                context
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } struct Holder { Values: [Cell; 2]; } func Set(next: usize, change value: usize) { value = next; } func ReadDistinct(change holder: Holder, change leftIndex: usize, rightIndex: usize): i32 { if leftIndex == rightIndex { return 0; } Set(value: change leftIndex, next: rightIndex); let left = holder.Values.GetMutChecked(leftIndex); let right = holder.Values.GetMutChecked(rightIndex); return match left { .None => 0, .Some(leftValue) => match right { .None => 0, .Some(rightValue) => leftValue.Value + rightValue.Value, }, }; } export func Main(): i32 { return 42; }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        match changedIndex with
        | Error problem when problem.Contains("missing: distinct bounded indices") -> ()
        | Error problem -> failwith $"wrong changed-index proof failure: {problem}"
        | Ok _ -> failwith "a Change call left stale affine disjointness facts live"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``authenticated Disjoint discharges conservative overlap and forged loan facts fail closed``() =
        let root = place 1 []
        let left = loan 1
        let right = loan 2

        let conservative =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = left
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 0 }
                  { Loan = right
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 0 } ]
                [ left, point 1; right, point 1 ]
                []
                []
                []

        Assert.Contains(
            conservative |> RelationSolve.admitted |> _.Errors,
            fun error ->
                match error with
                | ConflictingLoans _ -> true
                | _ -> false
        )

        Assert.Empty(
            RelationSolve.admitted
                { conservative with
                    DisjointLoans = [ left, right ] }
            |> _.Errors
        )

        let forged = loan 99

        Assert.Contains(
            ContradictoryDisjointLoan(left, forged),
            RelationSolve.admitted
                { conservative with
                    DisjointLoans = [ left, forged ] }
            |> _.Errors
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``same-authority loans coexist but still conflict with accesses``() =
        let root = place 1 []
        let source = loan 1
        let reissued = loan 2

        let twins =
            input
                [ 0; 1; 2 ]
                [ 0, 1; 1, 2 ]
                [ { Loan = source
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 0 }
                  { Loan = reissued
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 1 } ]
                [ source, point 2; reissued, point 2 ]
                []
                []
                []

        Assert.Contains(
            twins |> RelationSolve.admitted |> _.Errors,
            fun error ->
                match error with
                | ConflictingLoans _ -> true
                | _ -> false
        )

        let sameAuthority =
            { twins with
                SameAuthorityLoans = [ source, reissued ] }

        Assert.Empty(RelationSolve.admitted sameAuthority |> _.Errors)

        let unrelated = loan 3

        let thirdLoan =
            { sameAuthority with
                Loans =
                    sameAuthority.Loans
                    @ [ { Loan = unrelated
                          Place = root
                          Kind = ExclusiveLoan
                          Point = point 1 } ]
                LoanUses = sameAuthority.LoanUses @ [ unrelated, point 2 ] }

        let conflicts = RelationSolve.admitted thirdLoan |> _.Errors

        Assert.Contains(
            conflicts,
            fun error ->
                match error with
                | ConflictingLoans(_, left, right) -> left = unrelated || right = unrelated
                | _ -> false
        )

        Assert.DoesNotContain(
            conflicts,
            fun error ->
                match error with
                | ConflictingLoans(_, left, right) ->
                    (left = source && right = reissued) || (left = reissued && right = source)
                | _ -> false
        )

        Assert.Contains(
            RelationSolve.admitted
                { sameAuthority with
                    Accesses =
                        [ { Point = point 1
                            Place = root
                            Kind = WriteAccess } ] }
            |> _.Errors,
            fun error ->
                match error with
                | ConflictingAccess(_, loan, WriteAccess) -> loan = source || loan = reissued
                | _ -> false
        )

        Assert.Contains(
            UnknownLoan(loan 99),
            RelationSolve.admitted
                { twins with
                    SameAuthorityLoans = [ source, loan 99 ] }
            |> _.Errors
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``Shared view follows the live strong claim set``() =
        let owner = place 1 []
        let sibling = place 2 []
        let view = loan 1
        let backing = BackingId.create 7

        let relationInput =
            input
                [ 0; 1; 2; 3 ]
                [ 0, 1; 1, 2; 2, 3 ]
                [ { Loan = view
                    Place = owner
                    Kind = SharedLoan
                    Point = point 0 } ]
                [ view, point 3 ]
                []
                []
                [ { Point = point 2
                    Place = owner
                    Kind = MoveAccess } ]

        let claim value place created discharged =
            { Claim = SharedClaimId.create value
              Backing = backing
              Place = place
              CreatedAt = point created
              DischargedAt = discharged |> Option.map point }

        Assert.Empty(
            RelationSolve.admitted
                { relationInput with
                    SharedStrongClaims = [ claim 1 owner 0 (Some 2); claim 2 sibling 1 None ]
                    SharedLoanBackings = [ view, backing ] }
            |> _.Errors
        )

        Assert.Contains(
            RelationSolve.admitted
                { relationInput with
                    SharedStrongClaims = [ claim 1 owner 0 (Some 2); claim 2 sibling 1 (Some 1) ]
                    SharedLoanBackings = [ view, backing ] }
            |> _.Errors,
            fun error ->
                match error with
                | ConflictingAccess _ -> true
                | _ -> false
        )

    [<Theory;
      InlineData("retained", true);
      InlineData("final-release", false);
      InlineData("simultaneous-release", false);
      InlineData("branch", false);
      InlineData("write", false);
      InlineData("unrelated", false);
      InlineData("wrong-point", false);
      Trait("Category", "BorrowCore")>]
    member _.``transferred Shared backing releases preserve exact claim identity``(scenario: string, accepted: bool) =
        let physical = place 1 []
        let owner = place 2 []
        let sibling = place 3 []
        let borrowed = loan 1
        let backing = BackingId.create 7

        let claim id source created discharged =
            { Claim = SharedClaimId.create id
              Backing = backing
              Place = source
              CreatedAt = point created
              DischargedAt = discharged |> Option.map point }

        let relationInput =
            input
                [ 0; 1; 2; 3; 4 ]
                (if scenario = "branch" then
                     [ 0, 1; 0, 2; 1, 2; 2, 3; 3, 4 ]
                 else
                     [ 0, 1; 1, 2; 2, 3; 3, 4 ])
                [ { Loan = borrowed
                    Place = physical
                    Kind = BackingLoan
                    Point = point 0 } ]
                [ borrowed, point 4 ]
                []
                []
                [ { Point = point 3
                    Place = physical
                    Kind = if scenario = "write" then InvalidateAccess else MoveAccess } ]

        let retained =
            claim
                2
                sibling
                1
                (if scenario = "final-release" then Some 2
                 elif scenario = "simultaneous-release" then Some 3
                 else None)

        let result =
            RelationSolve.admitted
                { relationInput with
                    SharedStrongClaims =
                        [ claim 1 owner 0 (Some 3)
                          if scenario = "unrelated" then
                              { retained with
                                  Backing = BackingId.create 8 }
                          else
                              retained ]
                    SharedBackingReleases =
                        [ (point (if scenario = "wrong-point" then 2 else 3), physical, owner, backing) ] }

        if accepted then
            Assert.Empty result.Errors
        else
            Assert.Contains(
                result.Errors,
                fun error ->
                    match error with
                    | ConflictingAccess _ -> true
                    | _ -> false
            )

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Async")>]
    member _.``suspension requires a live retained Shared backing``() =
        let owner = place 1 []
        let viewCarrier = place 2 []
        let backingLoan = loan 1
        let backing = BackingId.create 9
        let at = point 1

        let relationInput =
            { input
                  [ 0; 1; 2 ]
                  [ 0, 1; 1, 2 ]
                  [ { Loan = backingLoan
                      Place = owner
                      Kind = BackingLoan
                      Point = point 0 } ]
                  [ backingLoan, point 2 ]
                  []
                  []
                  [] with
                SharedLoanBackings = [ backingLoan, backing ]
                LoanCarriers = [ backingLoan, viewCarrier ]
                SuspensionDemands =
                    [ { Point = at
                        Place = viewCarrier
                        Requirement = RetainedSharedBackingRequirement } ] }

        let claim discharged =
            { Claim = SharedClaimId.create 1
              Backing = backing
              Place = owner
              CreatedAt = point 0
              DischargedAt = discharged |> Option.map point }

        let retained =
            RelationSolve.admitted
                { relationInput with
                    SharedStrongClaims = [ claim None ] }

        Assert.Empty retained.Errors

        let released =
            RelationSolve.admitted
                { relationInput with
                    SharedStrongClaims = [ claim (Some 0) ] }

        Assert.Contains(MissingRetainedSuspensionBacking(at, viewCarrier), released.Errors)

        let raw =
            RelationSolve.admitted
                { relationInput with
                    SharedStrongClaims = []
                    SharedLoanBackings = [] }

        Assert.Contains(MissingRetainedSuspensionBacking(at, viewCarrier), raw.Errors)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Async")>]
    member _.``same context same native thread suspension preserves local affinity``() =
        let local = place 1 []
        let at = point 0

        let relationInput =
            { input [ 0 ] [] [] [] [] [] [] with
                SuspensionDemands =
                    [ { Point = at
                        Place = local
                        Requirement = ContextRequirement NoSendRequired }
                      { Point = at
                        Place = local
                        Requirement = ContextRequirement ThreadLocalRequired } ] }

        Assert.Empty((RelationSolve.admitted relationInput).Errors)

        let migrating =
            RelationSolve.admitted
                { relationInput with
                    SuspensionResumePolicy = MayRelocateExecutionContext }

        Assert.Contains(UnsatisfiedSuspensionContext(at, local, NoSendRequired), migrating.Errors)
        Assert.Contains(UnsatisfiedSuspensionContext(at, local, ThreadLocalRequired), migrating.Errors)

    // T2.8 (C21) tripwire. The production resume policy keeps every resume on the suspending
    // native thread, which is sound only while Std.Runtime admits one worker. The check parses
    // the runtime source with the compiler's own parser: the bound must be the literal 1 and
    // RuntimeConfig.Create must reject `workers > MaximumSupportedWorkers`. Raising the bound or
    // dropping the guard fails this test until the policy is derived from runtime facts (the
    // multi-worker async sprint), so the dormant assumption cannot change silently.
    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Async")>]
    member _.``production resume policy is pinned to the one-worker runtime bound``() =
        let tripwire (text: string) : string list =
            let tree = Parser.parse (Helpers.source text)

            let bound =
                tree.Constants
                |> List.filter (fun constant ->
                    constant.Name
                    |> Option.exists (fun name -> name.Text = "MaximumSupportedWorkers"))

            let boundProblems =
                match bound with
                | [ { Value = IntegerExpression token } ] when token.Text = "1" -> []
                | [ _ ] -> [ "MaximumSupportedWorkers is not the literal 1" ]
                | _ -> [ "MaximumSupportedWorkers is not declared exactly once" ]

            let rec statements (body: StatementSyntax list) =
                body
                |> List.collect (fun statement ->
                    statement
                    :: (SyntaxParts.statement statement
                        |> List.collect (function
                            | SyntaxPart.Statement nested -> statements [ nested ]
                            | SyntaxPart.Expression _ -> [])))

            let rejectsUnsupportedWorkers =
                function
                | ExpressionStatement(FailExpression(MemberExpression(_, Some error, _), _), _) ->
                    error.Text = "UnsupportedWorkerCount"
                | _ -> false

            let guarded (statement: StatementSyntax) =
                match statement with
                | IfStatement(BinaryExpression(NameExpression workers, GreaterThan, NameExpression limit, _),
                              yes,
                              _,
                              _,
                              _) ->
                    workers.Text = "workers"
                    && limit.Text = "MaximumSupportedWorkers"
                    && List.exists rejectsUnsupportedWorkers yes
                | _ -> false

            let create =
                tree.Types
                |> List.collect _.Methods
                |> List.filter (fun method -> method.Name |> Option.exists (fun name -> name.Text = "Create"))

            let guardProblems =
                if
                    create
                    |> List.exists (fun method -> statements method.Body |> List.exists guarded)
                then
                    []
                else
                    [ "no Create rejects workers > MaximumSupportedWorkers with UnsupportedWorkerCount" ]

            List.map (fun (diagnostic: SyntaxDiagnostic) -> diagnostic.Message) tree.Diagnostics
            @ boundProblems
            @ guardProblems

        Assert.Equal(SameExecutionContextSameNativeThread, BorrowSolve.productionResumePolicy)

        let runtime =
            Path.Combine(Helpers.repositoryRoot AppContext.BaseDirectory, "lib", "Std.Runtime", "src", "runtime.buk")

        let text = File.ReadAllText runtime
        Assert.Empty(tripwire text)

        // Sensitivity: the same check fails on a raised bound and on a removed guard.
        let raised =
            text.Replace("const MaximumSupportedWorkers: usize = 1;", "const MaximumSupportedWorkers: usize = 2;")

        Assert.NotEqual<string>(text, raised)
        Assert.Equal<string list>([ "MaximumSupportedWorkers is not the literal 1" ], tripwire raised)

        let unguarded =
            text.Replace("if workers > MaximumSupportedWorkers", "if workers > MaximumSupportedCapacity")

        Assert.NotEqual<string>(text, unguarded)

        Assert.Equal<string list>(
            [ "no Create rejects workers > MaximumSupportedWorkers with UnsupportedWorkerCount" ],
            tripwire unguarded
        )

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Async")>]
    member _.``Shared Get view crosses suspension while its strong claim remains live``() =
        let source =
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } struct Cell { Value: i32; } func Cross(owner: Shared[Cell], waiter: erased Waiter): i32 { let borrowed = owner.Get(); let waited = await waiter.Wait(); return borrowed.Value + waited; } export func Main(): i32 { return 42; }"

        match codegenReadySource source with
        | Ok _ -> ()
        | Error problem -> failwithf "retained Shared backing failed suspension proof: %s" problem

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Async")>]
    member _.``raw fixed frame span cannot cross suspension``() =
        let source =
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Cross(values: [i32; 1], waiter: erased Waiter): usize { let span = values.AsSpan(); let waited = await waiter.Wait(); return span.Count(); } export func Main(): i32 { return 42; }"

        match codegenReadySource source with
        | Error problem -> Assert.StartsWith("MIR052 local #", problem)
        | Ok _ -> failwith "raw fixed-frame Span crossed suspension"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Async")>]
    member _.``released Shared claim cannot authorize a live view across suspension``() =
        let source =
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } struct Cell { Value: i32; } func Cross(take owner: Shared[Cell], waiter: erased Waiter): i32 { let borrowed = owner.Get(); owner.Release(); let waited = await waiter.Wait(); return borrowed.Value + waited; } export func Main(): i32 { return 42; }"

        match codegenReadySource source with
        | Error problem -> Assert.True(problem.StartsWith("MIR052 local #") || problem.StartsWith("MIR061"), problem)
        | Ok _ -> failwith "released Shared claim authorized a live view across suspension"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``sum payload loans permit dead strong updates and reject live transitions``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let lower source =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        let source =
            "module Main; view struct TestView { Value: i32; } union Choice { Empty, Item(TestView) } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Edit(change source: Cell) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; var choice = Choice.Item(Borrow(cell)); let snapshot = match choice { .Empty => 0, .Item(item) => item.Value, }; choice = Choice.Empty; Edit(change cell); return snapshot + cell.Value; }"

        source |> lower |> Helpers.get |> ignore

        let live =
            source.Replace(
                "let snapshot = match choice { .Empty => 0, .Item(item) => item.Value, }; choice = Choice.Empty; Edit(change cell); return snapshot + cell.Value;",
                "let alias = match choice { .Empty => TestView { Value: 0 }, .Item(item) => item, }; choice = Choice.Empty; Edit(change cell); return alias.Value;"
            )

        match lower live with
        | Error problem when problem.StartsWith("MIR061") -> ()
        | Error problem -> failwith $"wrong strong-update proof failure: {problem}"
        | Ok _ -> failwith "live sum payload survived a discriminant transition"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``two-phase Change permits reads before activation and rejects them after``() =
        let root = place 1 []
        let change = loan 1

        let solved =
            input
                [ 0; 1; 2; 3 ]
                [ 0, 1; 1, 2; 2, 3 ]
                []
                []
                []
                [ { Loan = change
                    Place = root
                    ReservedAt = point 0
                    ActivatedAt = Some(point 2)
                    CompletedAt = Some(point 3) } ]
                [ { Point = point 1
                    Place = root
                    Kind = ReadAccess }
                  { Point = point 2
                    Place = root
                    Kind = ReadAccess } ]
            |> RelationSolve.admitted

        Assert.Contains((change, point 1), solved.LoanStates.Value.ReservedChanges)
        Assert.Contains((change, point 2), solved.LoanStates.Value.ActiveChanges)
        Assert.True(solved.Errors = [ ConflictingAccess(point 2, change, ReadAccess) ])

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``boundary descriptors normalize finite sources and reject movable self references``() =
        let receiver = { Root = ReceiverRoot; Path = [] }
        let result = { Root = ResultRoot; Path = [] }

        let parameter =
            { Root = ParameterRoot 0
              Path = [ "items" ] }

        let descriptor =
            RelationDescriptor.create
                [ SharedBorrow(result, [ parameter; receiver; parameter ])
                  InvalidatedBy(result, NextChange receiver) ]
            |> Helpers.get

        Assert.True(
            RelationDescriptor.relations descriptor =
                [ SharedBorrow(result, [ receiver; parameter ])
                  InvalidatedBy(result, NextChange receiver) ]
        )

        Assert.False(RelationDescriptor.flatMapCanStoreInner false descriptor)
        Assert.True(RelationDescriptor.flatMapCanStoreInner true descriptor)
        Assert.True(RelationDescriptor.flatMapCanStoreInner false RelationDescriptor.independent)

        Assert.True(RelationDescriptor.create [ BackedBy(result, []) ] = Error [ EmptyBoundarySources result ])

        let invalidatedOnly =
            RelationDescriptor.create [ InvalidatedBy(result, NextChange receiver) ]
            |> Helpers.get

        let generationOnly =
            RelationDescriptor.create [ GenerationBound(result, receiver) ] |> Helpers.get

        Assert.False(RelationDescriptor.flatMapCanStoreInner false invalidatedOnly)
        Assert.False(RelationDescriptor.flatMapCanStoreInner false generationOnly)

        let field = { result with Path = [ "Value" ] }
        let otherField = { result with Path = [ "Other" ] }

        let disjoint =
            RelationDescriptor.create [ Disjoint(otherField, field) ] |> Helpers.get

        Assert.Equal<BoundaryRelation list>([ Disjoint(otherField, field) ], RelationDescriptor.relations disjoint)

        Assert.Equal(
            Error [ ContradictoryBoundaryDisjoint(result, field) ],
            RelationDescriptor.create [ Disjoint(result, field) ]
        )

        Assert.Equal(
            Error [ ConflictingBoundaryBorrow result ],
            RelationDescriptor.create [ ExclusiveBorrow(result, [ receiver ]); SharedBorrow(field, [ parameter ]) ]
        )

        let resetEffect =
            RelationDescriptor.create [ InvalidatedBy(parameter, Reset parameter) ]
            |> Helpers.get

        Assert.Equal<RelationDescriptorError list>(
            [ BoundaryAuthorityMismatch parameter ],
            RelationDescriptor.validateSignature false [ Look ] [ false ] resetEffect
        )

        Assert.Empty(RelationDescriptor.validateSignature false [ Change ] [ false ] resetEffect)

        let releaseEffect =
            RelationDescriptor.create [ InvalidatedBy(parameter, Release parameter) ]
            |> Helpers.get

        Assert.Empty(RelationDescriptor.validateSignature false [ Take ] [ false ] releaseEffect)

        Assert.Equal<RelationDescriptorError list>(
            [ BoundaryAuthorityMismatch parameter ],
            RelationDescriptor.validateSignature false [ Change ] [ false ] releaseEffect
        )

        let resetDependency =
            RelationDescriptor.create [ InvalidatedBy(result, Reset parameter) ]
            |> Helpers.get

        Assert.Empty(RelationDescriptor.validateSignature false [ Look ] [ false ] resetDependency)

        // A directly held write token passed by Look lends exclusive referent authority
        // (OD2b); any other Look parameter cannot be an exclusive source.
        let exclusiveParameter =
            RelationDescriptor.create [ ExclusiveBorrow(result, [ parameter ]); BackedBy(result, [ parameter ]) ]
            |> Helpers.get

        Assert.Empty(RelationDescriptor.validateSignature false [ Look ] [ true ] exclusiveParameter)
        Assert.Empty(RelationDescriptor.validateSignature false [ Change ] [ false ] exclusiveParameter)

        Assert.Equal<RelationDescriptorError list>(
            [ BoundaryAuthorityMismatch parameter ],
            RelationDescriptor.validateSignature false [ Look ] [ false ] exclusiveParameter
        )

        Assert.Equal<RelationDescriptorError list>(
            [ BoundaryAuthorityMismatch parameter ],
            RelationDescriptor.validateSignature false [ Take ] [ true ] exclusiveParameter
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``disjoint refinement matches the finite region oracle``() =
        let receiver path = { Root = ReceiverRoot; Path = path }

        let parameter root path =
            { Root = ParameterRoot root
              Path = path }

        let leftParent = receiver [ "Left" ]
        let leftChild = receiver [ "Left"; "Inner" ]
        let leftSibling = receiver [ "Left"; "Other" ]
        let rightParent = parameter 0 [ "Right" ]
        let rightChild = parameter 0 [ "Right"; "Inner" ]
        let rightSibling = parameter 0 [ "Right"; "Other" ]
        let distinctRoot = parameter 1 []

        let endpoints =
            [ leftParent
              leftChild
              leftSibling
              rightParent
              rightChild
              rightSibling
              distinctRoot ]

        let regions =
            [ for mask in 1..3 do
                  yield
                      [ 0; 1 ]
                      |> List.mapi (fun index value -> if mask &&& (1 <<< index) <> 0 then Some value else None)
                      |> List.choose id
                      |> Set.ofList ]

        let layouts =
            [ for parent in regions do
                  for child in regions do
                      if Set.isSubset child parent then
                          for sibling in regions do
                              yield parent, child, sibling ]

        // Independent denotational oracle: exhaust every nonempty two-cell region
        // assignment in the bounded endpoint domain while preserving containment.
        let models =
            [ for leftLayout in layouts do
                  let leftParentRegion, leftChildRegion, leftSiblingRegion = leftLayout

                  for rightLayout in layouts do
                      let rightParentRegion, rightChildRegion, rightSiblingRegion = rightLayout

                      for distinctRegion in regions do
                          yield
                              Map.ofList
                                  [ leftParent, leftParentRegion
                                    leftChild, leftChildRegion
                                    leftSibling, leftSiblingRegion
                                    rightParent, rightParentRegion
                                    rightChild, rightChildRegion
                                    rightSibling, rightSiblingRegion
                                    distinctRoot, distinctRegion ] ]

        let disjoint model (left, right) =
            match Map.tryFind left model, Map.tryFind right model with
            | Some leftRegion, Some rightRegion -> Set.intersect leftRegion rightRegion |> Set.isEmpty
            | _ -> false // unknown information never proves a positive guarantee

        let implies actual required =
            models
            |> List.forall (fun model -> not (disjoint model actual) || disjoint model required)

        let pairs =
            endpoints
            |> List.indexed
            |> List.collect (fun (index, left) ->
                endpoints |> List.skip (index + 1) |> List.map (fun right -> left, right))

        let descriptor pair =
            RelationDescriptor.create [ Disjoint pair ] |> Helpers.get

        let validPairs =
            pairs
            |> List.choose (fun pair ->
                match RelationDescriptor.create [ Disjoint pair ] with
                | Ok value -> Some(pair, value)
                | Error _ -> None)

        // Exhaust the bounded endpoint domain: the production relation may reject a
        // conservative implication, but it must never admit one the oracle refutes.
        for actualPair, actualDescriptor in validPairs do
            for requiredPair, requiredDescriptor in validPairs do
                let production =
                    RelationDescriptor.refines lookSignature noView readOnly requiredDescriptor actualDescriptor

                Assert.False(
                    production && not (implies actualPair requiredPair),
                    $"unsound Disjoint refinement: actual={actualPair}, required={requiredPair}"
                )

        Assert.True(implies (leftParent, rightParent) (leftChild, rightChild))
        Assert.False(implies (leftChild, rightChild) (leftParent, rightParent))

        let unknown = receiver [ "Unknown" ]
        Assert.False(disjoint (List.head models) (leftParent, unknown))

        Assert.False(
            RelationDescriptor.refines
                lookSignature
                noView
                readOnly
                (descriptor (leftParent, rightParent))
                (descriptor (leftChild, rightChild))
        )

        Assert.True(
            RelationDescriptor.refines
                lookSignature
                noView
                readOnly
                (descriptor (leftChild, rightChild))
                (descriptor (rightChild, leftChild))
        )

        let repeated =
            RelationDescriptor.create
                [ Disjoint(leftChild, rightChild)
                  Disjoint(rightChild, leftChild)
                  Disjoint(leftChild, rightChild) ]
            |> Helpers.get

        Assert.Equal<BoundaryRelation list>([ Disjoint(leftChild, rightChild) ], RelationDescriptor.relations repeated)

        Assert.False(
            RelationDescriptor.satisfies
                lookSignature
                noView
                readOnly
                (descriptor (leftChild, rightChild))
                RelationDescriptor.independent
        )

        Assert.False(
            RelationDescriptor.satisfies
                lookSignature
                noView
                readOnly
                (descriptor (leftChild, rightChild))
                RelationDescriptor.unspecified
        )

        let joinDisjoint branches =
            if
                branches
                |> List.forall (fun branch ->
                    RelationDescriptor.relations branch
                    |> List.exists (fun relation -> relation = Disjoint(leftChild, rightChild)))
            then
                descriptor (leftChild, rightChild)
            else
                RelationDescriptor.unspecified

        let joinedWithUnknown =
            joinDisjoint [ descriptor (leftChild, rightChild); RelationDescriptor.unspecified ]

        Assert.True(RelationDescriptor.isUnspecified joinedWithUnknown)

        Assert.False(
            RelationDescriptor.satisfies
                lookSignature
                noView
                readOnly
                (descriptor (leftChild, rightChild))
                joinedWithUnknown
        )

        let interactionRequired =
            RelationDescriptor.create [ Owned leftParent; Disjoint(leftChild, rightChild) ]
            |> Helpers.get

        let interactionActual =
            RelationDescriptor.create [ Owned leftParent; Disjoint(leftParent, rightParent) ]
            |> Helpers.get

        Assert.False(RelationDescriptor.refines lookSignature noView readOnly interactionRequired interactionActual)

        let owned place =
            RelationDescriptor.create [ Owned place ] |> Helpers.get

        let noSuspend place =
            RelationDescriptor.create [ NoSuspendWhileLive place ] |> Helpers.get

        Assert.False(RelationDescriptor.refines lookSignature noView readOnly (owned leftParent) (owned leftChild))
        Assert.True(RelationDescriptor.refines lookSignature noView readOnly (owned leftChild) (owned leftParent))

        // NoSuspendWhileLive restricts callers. Conformance refinement keeps the guarantee
        // direction; the callable-type mode (FN3 stage 2, class A) reads the restriction
        // direction: a supplied restriction lies on or under a required one.
        Assert.False(
            RelationDescriptor.refinesConformance
                lookSignature
                noView
                readOnly
                (noSuspend leftParent)
                (noSuspend leftChild)
        )

        Assert.True(
            RelationDescriptor.refinesConformance
                lookSignature
                noView
                readOnly
                (noSuspend leftChild)
                (noSuspend leftParent)
        )

        Assert.True(
            RelationDescriptor.refines lookSignature noView readOnly (noSuspend leftParent) (noSuspend leftChild)
        )

        Assert.False(
            RelationDescriptor.refines lookSignature noView readOnly (noSuspend leftChild) (noSuspend leftParent)
        )

        // Independent finite property oracle: an owned/no-suspend parent guarantees
        // the contained child, but a child fact does not establish its ancestor.
        let parentChildPropertyModels =
            [ Map.ofList [ leftParent, false; leftChild, false ]
              Map.ofList [ leftParent, false; leftChild, true ]
              Map.ofList [ leftParent, true; leftChild, true ] ]

        let propertyImplies actual required =
            parentChildPropertyModels
            |> List.forall (fun model -> not (Map.find actual model) || Map.find required model)

        let checkProperty refine make =
            Assert.Equal(propertyImplies leftParent leftChild, refine (make leftChild) (make leftParent))
            Assert.Equal(propertyImplies leftChild leftParent, refine (make leftParent) (make leftChild))

        let callable = RelationDescriptor.refines lookSignature noView readOnly

        let conformance =
            RelationDescriptor.refinesConformance lookSignature noView readOnly

        checkProperty callable owned
        checkProperty conformance owned
        checkProperty conformance noSuspend

        // The callable-type restriction oracle: a required restriction on a place restricts
        // every place it contains, so the supplied restriction must be implied by it.
        Assert.Equal(propertyImplies leftParent leftChild, callable (noSuspend leftParent) (noSuspend leftChild))
        Assert.Equal(propertyImplies leftChild leftParent, callable (noSuspend leftChild) (noSuspend leftParent))

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``access refinement preserves permission and effect ceilings``() =
        let root = { Root = ReceiverRoot; Path = [] }

        let child =
            { Root = ReceiverRoot
              Path = [ "Value" ] }

        let access kind target =
            AccessSummary.create [ { AccessKind = kind; Target = target } ]

        let oracleCoversKind broader narrower =
            broader = narrower
            || (narrower = AccessLook && (broader = AccessChange || broader = AccessTake))

        let oracleCovers (broader: BoundaryPlace) (narrower: BoundaryPlace) =
            broader.Root = narrower.Root
            && broader.Path.Length <= narrower.Path.Length
            && List.take broader.Path.Length narrower.Path = broader.Path

        let oracleCreate accesses =
            accesses
            |> List.distinct
            |> List.filter (fun candidate ->
                accesses
                |> List.exists (fun broader ->
                    broader <> candidate
                    && oracleCoversKind broader.AccessKind candidate.AccessKind
                    && oracleCovers broader.Target candidate.Target)
                |> not)

        let oracleRefines ceiling actual =
            oracleCreate actual
            |> List.forall (fun candidate ->
                oracleCreate ceiling
                |> List.exists (fun required ->
                    oracleCoversKind required.AccessKind candidate.AccessKind
                    && oracleCovers required.Target candidate.Target))

        let places =
            [ root
              child
              { Root = ReceiverRoot
                Path = [ "Other" ] }
              { Root = ParameterRoot 0; Path = [] } ]

        let accessCases =
            [ yield []
              for kind in [ AccessLook; AccessChange; AccessTake; AccessInvalidate; AccessRetain ] do
                  for target in places do
                      yield [ { AccessKind = kind; Target = target } ] ]

        for ceiling in accessCases do
            for actual in accessCases do
                let production =
                    AccessSummary.refines (AccessSummary.create ceiling) (AccessSummary.create actual)

                let oracle = oracleRefines ceiling actual
                Assert.Equal(oracle, production)

        let same kind =
            AccessSummary.refines (access kind root) (access kind root)

        for kind in [ AccessLook; AccessChange; AccessTake; AccessInvalidate; AccessRetain ] do
            Assert.True(same kind)

        Assert.True(AccessSummary.refines (access AccessChange root) (access AccessLook child))
        Assert.True(AccessSummary.refines (access AccessTake root) (access AccessLook child))
        Assert.True(AccessSummary.refines (access AccessLook root) AccessSummary.independent)
        Assert.False(AccessSummary.refines (access AccessLook root) (access AccessChange child))
        Assert.False(AccessSummary.refines (access AccessTake root) (access AccessChange child))
        Assert.True(AccessSummary.refines (access AccessInvalidate root) (access AccessInvalidate child))
        Assert.False(AccessSummary.refines (access AccessInvalidate child) (access AccessInvalidate root))
        Assert.False(AccessSummary.refines (access AccessRetain root) (access AccessInvalidate child))
        Assert.False(AccessSummary.refines AccessSummary.independent (access AccessLook root))

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``callable environment roots use invocation authority and do not alias a receiver``() =
        let environment = { Root = EnvironmentRoot; Path = [] }
        let result = { Root = ResultRoot; Path = [] }

        let descriptor =
            RelationDescriptor.create [ SharedBorrow(result, [ environment ]) ]
            |> Helpers.get

        Assert.Empty(RelationDescriptor.validateSignatureWithEnvironment false (Some Look) [] [] descriptor)

        Assert.Equal<RelationDescriptorError list>(
            [ BoundaryAuthorityMismatch environment ],
            RelationDescriptor.validateSignatureWithEnvironment false (Some Take) [] [] descriptor
        )

        let backingDescriptor =
            RelationDescriptor.create [ BackedBy(result, [ environment ]) ] |> Helpers.get

        Assert.Equal<RelationDescriptorError list>(
            [ BoundaryAuthorityMismatch environment ],
            RelationDescriptor.validateSignatureWithEnvironment false (Some Take) [] [] backingDescriptor
        )

        let target = { Root = ParameterRoot 0; Path = [] }
        let source = { Root = ReceiverRoot; Path = [] }
        Assert.Equal(Error [], RelationDescriptor.apply target source descriptor)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``finite relation presentations normalize to exact atoms``() =
        let context = Helpers.semanticContext ()
        Helpers.builtins context |> ignore

        let interface' =
            Helpers.parse
                "module Main; interface Lens { func Shared(self): Self [relation result = .SharedFrom(self)]; func Exclusive(change self): Self [relation result = .ExclusiveFrom(self)]; func SharedChange(change self): Self [relation result = .SharedUntilChange(self)]; func ExclusiveChange(change self): Self [relation result = .ExclusiveUntilChange(self)]; func Retained(take self): Self [relation result = .RetainedBy(self)]; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Helpers.get
            |> _.Interfaces
            |> List.exactlyOne

        let result = { Root = ResultRoot; Path = [] }
        let receiver = { Root = ReceiverRoot; Path = [] }

        let expected =
            Map.ofList
                [ "Shared", [ SharedBorrow(result, [ receiver ]); BackedBy(result, [ receiver ]) ]
                  "Exclusive", [ ExclusiveBorrow(result, [ receiver ]); BackedBy(result, [ receiver ]) ]
                  "SharedChange",
                  [ SharedBorrow(result, [ receiver ])
                    BackedBy(result, [ receiver ])
                    InvalidatedBy(result, NextChange receiver) ]
                  "ExclusiveChange",
                  [ ExclusiveBorrow(result, [ receiver ])
                    BackedBy(result, [ receiver ])
                    InvalidatedBy(result, NextChange receiver) ]
                  "Retained", [ RetainedUntil(result, Release receiver) ] ]
            |> Map.map (fun _ relations -> RelationDescriptor.create relations |> Helpers.get)

        for method' in interface'.Methods do
            Assert.True(
                RelationDescriptor.refines lookSignature noView readOnly expected[method'.Name] method'.Relations
            )

    [<Theory; Trait("Category", "BorrowCore")>]
    [<InlineData("module Main; interface Bad { func Read(self): i32 [relation result = .ExclusiveFrom(self)]; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Bad { func Read(self): i32 [relation result = .Unknown(self)]; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Bad { func Read(self): i32 [relation result = .SharedFrom(self) + .RetainedBy(self)]; } export func Main(): i32 { return 42; }")>]
    member _.``relation presentations reject invalid authority unknown names and composition``(source: string) =
        let context = Helpers.semanticContext ()
        Helpers.builtins context |> ignore

        source
        |> Helpers.parse
        |> Binding.bindModule context
        |> Result.isError
        |> Assert.True

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``borrow explanation reports inferred presentation and normalized truth``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; struct Cell { Value: i32; } func Lend(values: Span[Cell]): Span[Cell] { return values.Prefix(1); } export func Main(): i32 { return 42; }"

        // The relation facts of the semantic `borrow` operation (the deleted text route printed the
        // same normalized relations, EXPLAIN-BORROW-QUERY-001).
        let explanation =
            (Service.semanticReport "borrow" (Path.Combine(root, "buk.toml")) |> Helpers.get).Facts
            |> List.collect (fun fact -> fact.Properties |> List.map snd)
            |> String.concat "\n"

        Assert.Contains("inferred presentation:", explanation)
        Assert.Contains("result = .SharedFrom(parameter[0])", explanation)
        Assert.Contains("normalized truth:", explanation)
        Assert.Contains("source requirement:", explanation)
        Assert.Contains("none # body-bearing", explanation)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``associated ItemRelation survives syntax binding HIR and MIR``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let bound =
            Helpers.parse
                "module Main; interface Iterator { relation ItemRelation = .Independent; func Next(change self): i32 [applies(Self.ItemRelation, result, self)]; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let hir = bound |> Hir.lower |> Hir.verify builtins |> Helpers.get

        let mutable mirRelations = []

        hir
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
            mirRelations <- mir.Interfaces.Head.AssociatedRelations
            mir)
        |> Helpers.get

        Assert.Equal(1, (Hir.value hir).Interfaces.Head.AssociatedRelations.Length)
        Assert.Equal(1, mirRelations.Length)

        match snd mirRelations.Head with
        | ExactRelation descriptor -> Assert.Empty(RelationDescriptor.relations descriptor)
        | ForwardedRelation -> failwith "Independent became Forwarded"

        let hirProgram = Hir.value hir

        let validApplication =
            hirProgram.Interfaces.Head.Methods.Head.RelationApplications.Head

        let forgeHirApplication application =
            { hirProgram with
                Interfaces =
                    hirProgram.Interfaces
                    |> List.map (fun interface' ->
                        { interface' with
                            Methods =
                                interface'.Methods
                                |> List.map (fun method' ->
                                    { method' with
                                        RelationApplications = [ application ] }) }) }

        Assert.True(
            Hir.verify
                builtins
                (forgeHirApplication
                    { validApplication with
                        Name = "Missing" })
            |> Result.isError
        )

        Assert.True(
            Hir.verify
                builtins
                (forgeHirApplication
                    { validApplication with
                        Target =
                            { Root = ResultRoot
                              Path = [ "Missing" ] } })
            |> Result.isError
        )

        Assert.True(
            Hir.verify
                builtins
                (forgeHirApplication
                    { validApplication with
                        Target = { Root = ParameterRoot 99; Path = [] } })
            |> Result.isError
        )

        Assert.True(
            hir
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Interfaces =
                        mir.Interfaces
                        |> List.map (fun interface' ->
                            { interface' with
                                Methods =
                                    interface'.Methods
                                    |> List.map (fun method' ->
                                        { method' with
                                            RelationApplications =
                                                [ { validApplication with
                                                      Name = "Missing" } ] }) }) })
            |> Result.isError
        )

        Assert.True(
            hir
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Interfaces =
                        mir.Interfaces
                        |> List.map (fun interface' ->
                            { interface' with
                                Methods =
                                    interface'.Methods
                                    |> List.map (fun method' ->
                                        { method' with
                                            RelationApplications =
                                                [ { validApplication with
                                                      Target =
                                                          { Root = ResultRoot
                                                            Path = [ "Missing" ] } } ] }) }) })
            |> Result.isError
        )

        let result = { Root = ResultRoot; Path = [] }
        let receiver = { Root = ReceiverRoot; Path = [] }

        for name, preset in
            [ "Independent", RelationDescriptor.independent
              "StableShared", RelationDescriptor.stableShared
              "SharedLend", RelationDescriptor.sharedLend
              "ExclusiveLend", RelationDescriptor.exclusiveLend ] do
            let bound =
                Helpers.bind
                    $"module Main; interface Iterator {{ relation ItemRelation = .{name}; func Next(change self): i32 [applies(Self.ItemRelation, result, self)]; }} export func Main(): i32 {{ return 42; }}"
                |> Helpers.get

            let expected = RelationDescriptor.apply result receiver preset |> Helpers.get
            let interface' = bound.Module.Interfaces.Head
            Assert.Equal(ExactRelation preset, snd interface'.AssociatedRelations.Head)
            Assert.Empty(RelationDescriptor.relations interface'.Methods.Head.Relations)
            let application = Assert.Single(interface'.Methods.Head.RelationApplications)
            Assert.Equal("ItemRelation", application.Name)

            Assert.Equal(
                expected,
                RelationDescriptor.apply application.Target application.Source preset
                |> Helpers.get
            )

        match
            Helpers.bind
                "module Main; interface Iterator { relation ItemRelation = .Borrowed; func Next(change self): i32; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM198")
        | Ok _ -> failwith ".Borrowed reached semantic relations"

        let lendingSource =
            "module Main; union Option[T] { None, Some(T) } view struct TestView { Value: i32; } interface Iterator { type Item; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] [applies(Self.ItemRelation, result.Some, self)]; } struct Cursor { Current: TestView; func Next(change self): Option[TestView] [borrows(result.Some, self), backed_by(result.Some, self), invalidated_by(result.Some, next_change(self))] { return Option[TestView].Some(self.Current); } } conform Cursor to Iterator { type Item = TestView; relation ItemRelation = .ExclusiveLend; } export func Main(): i32 { return 42; }"

        let lendingBound =
            Helpers.parse lendingSource
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let lendingProgram = lendingBound |> Hir.lower

        let targetFunction =
            lendingProgram.Conformances.Head.MethodBindings.Head |> _.Target

        let actual =
            lendingProgram.Bodies
            |> List.find (fun body -> body.FunctionId = targetFunction)
            |> _.Relations

        let expected =
            RelationDescriptor.apply
                { Root = ResultRoot; Path = [ "Some" ] }
                { Root = ReceiverRoot; Path = [] }
                RelationDescriptor.exclusiveLend
            |> Helpers.get

        Assert.Equal(expected, actual)

        let lending = lendingProgram |> Hir.verify builtins |> Helpers.get

        lending
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        let inferredAccess =
            Helpers.parse
                "module Main; view struct TestView { Value: i32; } struct Config { Value: i32; } struct State { Config: Config; Counter: i32; } func Bump(change state: State) { state.Counter = state.Counter + 1; } func Borrow(state: State): TestView [borrows(result, state.Config)] { return TestView { Value: state.Config.Value }; } export func Main(): i32 { var state = State { Config: Config { Value: 41 }, Counter: 0 }; let borrowed = Borrow(state); Bump(change state); return borrowed.Value + state.Counter; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let bump =
            inferredAccess
            |> Hir.value
            |> _.Bodies
            |> List.find (fun body -> body.Name = "Bump")

        // HIR carries only stated summaries; MIR produces the inferred one (P5).
        Assert.Empty(bump.AccessSummary |> AccessSummary.accesses)

        Assert.Equal<BoundaryAccess list>(
            [ { AccessKind = AccessChange
                Target =
                  { Root = ParameterRoot 0
                    Path = [ "Counter" ] } } ],
            (Helpers.contracts builtins inferredAccess).Functions[bump.FunctionId].AccessSummary
            |> AccessSummary.accesses
        )

        inferredAccess
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        Assert.True(
            lending
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    SourcePoints =
                        match mir.SourcePoints with
                        | point :: rest -> { point with Index = -1 } :: rest
                        | [] -> failwith "lending MIR has no source points" })
            |> Result.isError
        )

        Assert.True(
            lending
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    FunctionOrigins =
                        match mir.FunctionOrigins with
                        | origin :: rest ->
                            { origin with
                                Origin = TextRange.create -1 0 }
                            :: rest
                        | [] -> failwith "lending MIR has no function origins" })
            |> Result.isError
        )

        Assert.True(
            lending
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    LocalOrigins =
                        match mir.LocalOrigins with
                        | origin :: rest ->
                            { origin with
                                Origin = TextRange.create -1 0 }
                            :: rest
                        | [] -> failwith "lending MIR has no local origins" })
            |> Result.isError
        )

        // A forwarded relation that its member does not forward stays forwarded after P3b
        // on MIR, whose metadata check requires an exact one (decision BA6).
        Assert.True(
            lendingSource.Replace(".ExclusiveLend", ".Forwarded")
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Result.map (Pipeline.lower builtins)
            |> Result.bind (Pipeline.tryAdmitSemanticGenericUnchecked id)
            |> Result.isError
        )

        let forwardingSource =
            "module Std.Kernel; union Never {} union Option[T] { None, Some(T) } struct Cell { Value: i32; } interface Iterator { type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; } func Lend(values: Span[Cell]): Option[View[Cell]] { return values.GetChecked(0); } struct Cursor { Values: Span[Cell]; func Next(change self): Option[View[Cell]] { return Lend(self.Values); } } conform Cursor to Iterator { type Item = View[Cell]; relation ItemRelation = .Forwarded; } export func Main(): i32 { return 42; }"

        let bindForwarding text =
            text
            |> Helpers.parse
            |> Binding.bindPackageModule
                "Buk.Std.Kernel"
                None
                None
                (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                context
            |> Result.bind (EntryPoint.validateExecutable builtins)

        // P3b derives a forwarded relation on MIR (decision BA6): the admitted associated
        // relations of the program's one local conformance.
        let admittedAssociated verified =
            (Helpers.contracts builtins verified).Conformances[(Hir.value verified).Conformances.Head.ConformanceId]

        let forwarded =
            forwardingSource
            |> bindForwarding
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> admittedAssociated

        let item = { Root = ResultRoot; Path = [] }

        let iterator =
            { Root = ReceiverRoot
              Path = [ "Values" ] }

        let forwardedDescriptor =
            RelationDescriptor.create [ SharedBorrow(item, [ iterator ]); BackedBy(item, [ iterator ]) ]
            |> Helpers.get

        Assert.Equal<(string * AssociatedRelationValue) list>(
            [ "ItemRelation", ExactRelation forwardedDescriptor ],
            forwarded
        )

        let inferredForwarded =
            forwardingSource.Replace(
                "conform Cursor to Iterator { type Item = View[Cell]; relation ItemRelation = .Forwarded; }",
                "conform Cursor to Iterator;"
            )
            |> bindForwarding
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> admittedAssociated

        Assert.Equal<(string * AssociatedRelationValue) list>(
            [ "ItemRelation", ExactRelation forwardedDescriptor ],
            inferredForwarded
        )

        let aliasedForwarded =
            forwardingSource.Replace("return Lend(self.Values);", "let yielded = Lend(self.Values); return yielded;")
            |> bindForwarding
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> admittedAssociated

        Assert.Equal<(string * AssociatedRelationValue) list>(
            [ "ItemRelation", ExactRelation forwardedDescriptor ],
            aliasedForwarded
        )

        // A member whose stated contract is not what the calls it returns give does not
        // authentically forward, and more than one preset fits it: the relation stays
        // forwarded after P3b and MIR rejects it as a source refinement (SEM356, like
        // base's HIR rule; tests/corpus/fail/relations/forwarded-relation-underivable.buk).
        match
            forwardingSource.Replace(
                "func Next(change self): Option[View[Cell]]",
                "func Next(change self): Option[View[Cell]] [borrows(result.Some, self.Values), backed_by(result.Some, self.Values), invalidated_by(result.Some, next_change(self.Values))]"
            )
            |> bindForwarding
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Error message -> Assert.StartsWith("MIR062 a contract does not refine its stated contract", message)
        | Ok() -> failwith "an underivable forwarded relation was admitted"

        Assert.True(
            lending
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Conformances =
                        mir.Conformances
                        |> List.map (fun conformance ->
                            { conformance with
                                AssociatedRelations = [ "ItemRelation", ForwardedRelation ] }) })
            |> Result.isError
        )

        let unsupportedAssociated =
            RelationDescriptor.create [ Owned { Root = ResultRoot; Path = [] } ]
            |> Helpers.get

        let hirProgram = Hir.value hir

        Assert.True(
            Hir.verify
                builtins
                { hirProgram with
                    Interfaces =
                        hirProgram.Interfaces
                        |> List.map (fun interface' ->
                            { interface' with
                                AssociatedRelations = [ "ItemRelation", ExactRelation unsupportedAssociated ] }) }
            |> Result.isError
        )

        Assert.True(
            hir
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Interfaces =
                        mir.Interfaces
                        |> List.map (fun interface' ->
                            { interface' with
                                AssociatedRelations = [ "ItemRelation", ExactRelation unsupportedAssociated ] }) })
            |> Result.isError
        )

        for applied in [ "Self.Missing"; "Bogus.ItemRelation"; "ItemRelation"; "Self..ItemRelation" ] do
            match
                Helpers.bind
                    $"module Main; interface Iterator {{ relation ItemRelation = .Independent; func Next(change self): i32 [applies({applied}, result, self)]; }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM201")
            | Ok _ -> failwith "invalid associated relation application reached HIR"

        let lending =
            Helpers.bindKernelFixture
                context
                "module Main; union Never { } union Option[T] { None, Some(T) } interface Iterator { type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; } struct Counter { Value: i32; func Next(change self): Option[i32] fails Never { return Option[i32].None; } } conform Counter to Iterator { type Item = i32; type Error = Never; relation ItemRelation = .Independent; } export func Main(): i32 { return 42; }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        lending
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        match
            Helpers.bind
                "module Main; interface Iterator { relation ItemRelation = .Borrowed; func Next(change self): i32; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM198")
        | Ok _ -> failwith "unrecognized relation descriptor reached semantics"

    // K34 (C06): `.Forwarded` over an Owned member normalizes to the exact .Independent
    // relation in the contracts a projection publishes, never a bare Forwarded tag
    // (iteration.md); a stated .SharedLend preset stays the published ceiling.
    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``Forwarded over an Owned member publishes Independent and a stated preset stays``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let published (preset: string) =
            let verified =
                "module Main; union Option[T] { None, Some(T) } view struct TestView { Value: i32; } interface Iterator { type Item; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] [applies(Self.ItemRelation, result.Some, self)]; } struct Cursor { Current: TestView; Tag: i32; func Next(change self): Option[TestView] { return Option[TestView].Some(TestView { Value: 42 }); } } conform Cursor to Iterator { type Item = TestView; relation ItemRelation = PRESET; } export func Main(): i32 { return 42; }"
                    .Replace("PRESET", preset)
                |> Helpers.parse
                |> Binding.bindModule context
                |> Result.bind (EntryPoint.validateExecutable builtins)
                |> Helpers.get
                |> Hir.lower
                |> Hir.verify builtins
                |> Helpers.get

            (Helpers.contracts builtins verified).Conformances[(Hir.value verified).Conformances.Head.ConformanceId]

        match published ".Forwarded" with
        | [ "ItemRelation", ExactRelation descriptor ] -> Assert.Empty(RelationDescriptor.relations descriptor)
        | other -> failwithf "Forwarded did not normalize to Independent: %A" other

        match published ".SharedLend" with
        | [ "ItemRelation", ExactRelation descriptor ] -> Assert.NotEmpty(RelationDescriptor.relations descriptor)
        | other -> failwithf "the stated SharedLend preset was not published: %A" other

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``function relation contracts bind authority and survive MIR``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let bound =
            Helpers.parse
                "module Main; struct Cell { Left: i32; Right: i32; } interface Lending { func View(self): i32 [borrows(result, self), backed_by(result, self), invalidated_by(result, next_change(self))]; func Mut(change self): i32 [borrows(result, self)]; func Separate(change value: Cell) [disjoint(value.Left, value.Right)]; func Bump(change value: Cell) [access change value.Left]; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let hir = bound |> Hir.lower |> Hir.verify builtins |> Helpers.get

        let mutable methods = []

        hir
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
            methods <- mir.Interfaces.Head.Methods
            mir)
        |> Helpers.get
        |> ignore

        let receiver = { Root = ReceiverRoot; Path = [] }
        let result = { Root = ResultRoot; Path = [] }

        Assert.True(
            RelationDescriptor.relations methods[0].Relations =
                [ SharedBorrow(result, [ receiver ])
                  BackedBy(result, [ receiver ])
                  InvalidatedBy(result, NextChange receiver) ]
        )

        Assert.True(RelationDescriptor.relations methods[1].Relations = [ ExclusiveBorrow(result, [ receiver ]) ])

        Assert.Equal<BoundaryRelation list>(
            [ Disjoint(
                  { Root = ParameterRoot 0
                    Path = [ "Left" ] },
                  { Root = ParameterRoot 0
                    Path = [ "Right" ] }
              ) ],
            RelationDescriptor.relations methods[2].Relations
        )

        Assert.Equal<BoundaryAccess list>(
            [ { AccessKind = AccessChange
                Target =
                  { Root = ParameterRoot 0
                    Path = [ "Left" ] } } ],
            methods[3].AccessSummary |> AccessSummary.accesses
        )

        match
            Helpers.bind
                "module Main; func Bad(value: i32): i32 [borrows(result, missing)] { return value; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM201")
        | Ok _ -> failwith "malformed boundary contract reached semantics"

        Helpers.bind
            "module Main; struct Cell { Value: i32; } func View(value: Cell): i32 [borrows(result, value.Value)] { return value.Value; } export func Main(): i32 { return 42; }"
        |> Helpers.get
        |> ignore

        let casePathHir =
            Helpers.parse
                "module Main; union Maybe { None, Some(i32) } func View(value: Maybe): Maybe [borrows(result.Some, value.Some)] { return value; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        casePathHir
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        // The second path first fails through the named union payload, then
        // succeeds through its implicit single-field payload. Both are admitted.
        for path in [ "Some.Item1.Item1.Value"; "Some.Item1.Value" ] do
            Helpers.bind
                $"module Main; struct Nested {{ Value: i32; }} struct Cell {{ Item1: Nested; }} union Maybe {{ Some(Cell) }} interface Reader {{ func Read(value: Maybe): i32 [borrows(result, value.{path})]; }} export func Main(): i32 {{ return 42; }}"
            |> Helpers.get
            |> ignore

        for source in
            [ "module Main; struct Cell { Value: i32; } func Bad(value: Cell): i32 [borrows(result, value.Missing)] { return value.Value; } export func Main(): i32 { return 42; }"
              "module Main; struct Cell { Value: i32; } union Maybe { Some(Cell) } interface Reader { func Read(value: Maybe): i32 [borrows(result, value.Some.Missing)]; } export func Main(): i32 { return 42; }"
              "module Main; func Bad(value: i32): i32 [applies(result, value)] { return value; } export func Main(): i32 { return 42; }"
              "module Main; func Bad(change left: i32, change right: i32): i32 [borrows(result, left), borrows(result, right)] { return left; } export func Main(): i32 { return 42; }" ] do
            match Helpers.bind source with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM201")
            | Ok _ -> failwith "invalid boundary contract reached semantics"

        match
            Helpers.bind
                "module Main; struct Cell { Value: i32; } interface Bad { func Forge(change value: Cell) [disjoint(value, value.Value)]; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM201")
        | Ok _ -> failwith "contradictory disjoint relation reached semantics"

        Helpers.parse
            "module Main; view struct TestView { Value: i32; } struct Config { Value: i32; } struct State { Config: Config; Counter: i32; } interface StateOps { func Bump(change state: State) [access change state.Counter]; } conform State to StateOps { func Bump(change state: State) { state.Counter = state.Counter + 1; } } func Borrow(state: State): TestView [borrows(result, state.Config)] { return TestView { Value: state.Config.Value }; } func Use[T](change state: State): i32 requires T: StateOps { let borrowed = Borrow(state); T.Bump(change state); return borrowed.Value + state.Counter; } export func Main(): i32 { var state = State { Config: Config { Value: 41 }, Counter: 0 }; return Use[State](change state); }"
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable builtins)
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        let invalidAccessHir =
            Helpers.parse
                "module Main; struct Config { Value: i32; } struct State { Config: Config; Counter: i32; } interface StateOps { func Bump(change state: State) [access change state.Counter]; } conform State to StateOps { func Bump(change state: State) { state.Config.Value = 42; } } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        // The member's access summary is produced on MIR (P5); P6 rejects a member whose
        // accesses exceed its interface method's stated ceiling, at the member (SEM356).
        match
            invalidAccessHir
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
        with
        | Error(SourceViolation violation) ->
            Assert.Contains(
                violation.Rules,
                fun rule ->
                    (match rule.Rule with
                     | ConformanceRelationNotRefined _ -> true
                     | _ -> false)
            )
        | Error(InvariantViolation problem) -> failwith $"expected SEM356, got the invariant {problem}"
        | Ok _ -> failwith "a member whose accesses exceed its slot's ceiling was admitted"

        let invalidRelations =
            RelationDescriptor.create
                [ SharedBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 99; Path = [] } ]) ]
            |> Helpers.get

        let validMir = hir |> Pipeline.lower builtins

        let invalidPathRelations =
            RelationDescriptor.create
                [ Owned
                      { Root = ResultRoot
                        Path = [ "Missing" ] } ]
            |> Helpers.get

        let hirProgram = Hir.value hir

        Assert.True(
            Hir.verify
                builtins
                { hirProgram with
                    Bodies =
                        hirProgram.Bodies
                        |> List.map (fun body ->
                            if body.FunctionId = hirProgram.MainFunctionId.Value then
                                { body with
                                    Relations = invalidPathRelations }
                            else
                                body) }
            |> Result.isError
        )

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun mir ->
                    { mir with
                        Functions =
                            mir.Functions
                            |> List.map (fun function' ->
                                if function'.FunctionId = mir.MainFunctionId.Value then
                                    { function' with
                                        Relations = invalidRelations }
                                else
                                    function') })
                validMir
            |> Result.isError
        )

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun mir ->
                    { mir with
                        Functions =
                            mir.Functions
                            |> List.map (fun function' ->
                                if function'.FunctionId = mir.MainFunctionId.Value then
                                    { function' with
                                        Relations = invalidPathRelations }
                                else
                                    function') })
                validMir
            |> Result.isError
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``Iterator conformance infers exact protocol facts from Next``() =
        let infer relation next =
            let context = Helpers.semanticContext ()

            let bound =
                Helpers.bindKernelFixture
                    context
                    $"module Main; union Never {{}} union Option[T] {{ None, Some(T) }} struct Item {{ Value: i32; }} interface Iterator {{ type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; }} struct Cursor {{ Current: Item; {next} }} conform Cursor to Iterator; export func Main(): i32 {{ return 42; }}"
                |> Helpers.get

            // P3b derives the forwarded relation on MIR (decision BA6).
            let verified =
                bound |> Hir.lower |> Hir.verify (Helpers.builtins context) |> Helpers.get

            let conformance = (Hir.value verified).Conformances.Head.ConformanceId

            (Helpers.contracts (Helpers.builtins context) verified).Conformances[conformance].Head
            |> snd
            |> fun actual -> Assert.Equal<AssociatedRelationValue>(ExactRelation relation, actual)

        infer
            RelationDescriptor.independent
            "func Next(change self): Option[Item] { return Option[Item].Some(Item { Value: 42 }); }"

        infer
            RelationDescriptor.stableShared
            "func Next(change self): Option[Item] [relation result.Some = .SharedFrom(self)] { return Option[Item].Some(self.Current); }"

        infer
            RelationDescriptor.sharedLend
            "func Next(change self): Option[Item] [relation result.Some = .SharedUntilChange(self)] { return Option[Item].Some(self.Current); }"

        infer
            RelationDescriptor.exclusiveLend
            "func Next(change self): Option[Item] [relation result.Some = .ExclusiveUntilChange(self)] { return Option[Item].Some(self.Current); }"

        let fallible =
            let context = Helpers.semanticContext ()

            "module Main; union Never {} union Option[T] { None, Some(T) } union StepError { Failed } interface Iterator { type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; } struct Cursor { Value: i32; func Next(change self): Option[i32] fails StepError { return Option[i32].Some(self.Value); } } conform Cursor to Iterator; export func Main(): i32 { return 42; }"
            |> Helpers.bindKernelFixture context
            |> Helpers.get

        Assert.Equal(
            fallible.Module.Types |> List.find (_.Name >> (=) "StepError") |> _.TypeId,
            fallible.Module.Conformances.Head.AssociatedTypes |> List.item 1 |> snd
        )

        let ambiguous =
            "module Main; union Never {} union Option[T] { None, Some(T) } interface Iterator { type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; } struct Cursor { func Next(change self): Option[i32] { return Option[i32].None; } func Next(change self): Option[bool] { return Option[bool].None; } } conform Cursor to Iterator; export func Main(): i32 { return 42; }"

        match Helpers.bindKernelFixture (Helpers.semanticContext ()) ambiguous with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM003")
        | Ok _ -> failwith "ambiguous Iterator Item was inferred"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``HIR and MIR independently reject MustDrop field stores``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; struct Token { Value: i32; } struct Holder { Item: Token; } func Replace(change holder: Holder, item: Token) { holder.Item = item; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let makeTokenMoveOnly (definition: HirTypeDefinition) =
            if definition.Name = "Token" then
                { definition with
                    MoveOnlyRoot = true
                    MustDropRoot = true }
            else
                definition

        let forgedHir =
            { hir with
                Types = hir.Types |> List.map makeTokenMoveOnly }

        Assert.True(Hir.verify builtins forgedHir |> Result.isError)

        let validMir = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun mir ->
                    { mir with
                        Types =
                            mir.Types
                            |> List.map (fun definition ->
                                if definition.Name = "Token" then
                                    { definition with
                                        MoveOnlyRoot = true
                                        MustDropRoot = true }
                                else
                                    definition) })
                validMir
            |> Result.isError
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``relation syntax recovery preserves following declarations``() =
        let missingSemicolon =
            Helpers.parse
                "module Main; interface Iterator { relation ItemRelation = .Independent func Next(change self): i32; } export func Main(): i32 { return 42; }"

        Assert.Contains(missingSemicolon.Diagnostics, fun diagnostic -> diagnostic.Id = "SYN086")
        Assert.Single(missingSemicolon.Interfaces.Head.Methods) |> ignore
        Assert.Single(missingSemicolon.Functions) |> ignore

        let unmatched =
            Helpers.parse
                "module Main; interface Iterator { relation ItemRelation = .Independent( func Next(change self): i32; } export func Main(): i32 { return 42; }"

        Assert.NotEmpty unmatched.Diagnostics
        Assert.Single(unmatched.Functions) |> ignore

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``reservation conflicts with active exclusive and completion is authenticated``() =
        let root = place 1 []
        let exclusive = loan 1
        let change = loan 2

        let conflict =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = exclusive
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 0 } ]
                [ exclusive, point 1 ]
                []
                [ { Loan = change
                    Place = root
                    ReservedAt = point 0
                    ActivatedAt = None
                    CompletedAt = None } ]
                []
            |> RelationSolve.admitted

        Assert.Contains(
            conflict.Errors,
            fun error ->
                match error with
                | ConflictingLoans(_, left, right) -> left = exclusive && right = change
                | _ -> false
        )

        let badCompletion =
            input
                [ 0; 1; 2 ]
                [ 0, 1 ]
                []
                []
                []
                [ { Loan = change
                    Place = root
                    ReservedAt = point 0
                    ActivatedAt = Some(point 1)
                    CompletedAt = Some(point 2) } ]
                []
            |> RelationSolve.admitted

        Assert.Contains(CompletionWithoutActivation change, badCompletion.Errors)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``dead uses fail closed``() =
        let root = place 1 []
        let borrowed = loan 1

        let dead =
            input
                [ 0; 1; 2 ]
                [ 0, 1; 1, 2 ]
                [ { Loan = borrowed
                    Place = root
                    Kind = SharedLoan
                    Point = point 0 } ]
                [ borrowed, point 2 ]
                [ borrowed, point 1 ]
                []
                []
            |> RelationSolve.admitted

        Assert.Contains(DeadLoanUse(borrowed, point 2), dead.Errors)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``malformed relation identities fail closed``() =
        let root = place 1 []
        let duplicate = loan 1

        let solved =
            input
                [ 0; 1 ]
                []
                [ { Loan = duplicate
                    Place = root
                    Kind = SharedLoan
                    Point = point 0 }
                  { Loan = duplicate
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 0 } ]
                [ loan 9, point 1 ]
                []
                []
                []
            |> RelationSolve.admitted

        Assert.Contains(DuplicateLoan duplicate, solved.Errors)
        Assert.Contains(UnknownLoan(loan 9), solved.Errors)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "BorrowCore")>]
    member _.``C04 raw duplicate loan with access is DuplicateLoan and never throws``(reservation: bool) =
        let root = place 1 []

        let shared =
            { Loan = loan 1
              Place = root
              Kind = SharedLoan
              Point = point 0 }

        let duplicate =
            { input [ 0; 1 ] [ 0, 1 ] [ shared ] [] [] [] [] with
                Loans =
                    if reservation then
                        [ shared ]
                    else
                        [ shared; { shared with Kind = ExclusiveLoan } ]
                ChangeReservations =
                    if reservation then
                        [ { Loan = loan 1
                            Place = root
                            ReservedAt = point 0
                            ActivatedAt = Some(point 1)
                            CompletedAt = None } ]
                    else
                        [] }

        Assert.Equal<RelationError list>([ DuplicateLoan(loan 1) ], (RelationSolve.admitted duplicate).Errors)

        // A duplicate id has no kind or live set, so no loan loop reads it: an access over
        // its place reports the duplicate and nothing else (BORROW-CORE-001 T2.1).
        let accessed =
            RelationSolve.admitted
                { duplicate with
                    Accesses =
                        [ { Point = point 1
                            Place = root
                            Kind = ReadAccess } ] }

        Assert.Equal<RelationError list>([ DuplicateLoan(loan 1) ], accessed.Errors)
        Assert.Empty accessed.ConflictWitnesses
        Assert.Empty accessed.LoanStates.Value.LiveLoans

        // A third copy and an access at an alien point stay data too.
        let tripled =
            RelationSolve.admitted
                { duplicate with
                    Loans = duplicate.Loans @ [ { shared with Kind = ExclusiveLoan } ]
                    Accesses =
                        [ { Point = point 7
                            Place = root
                            Kind = WriteAccess } ] }

        Assert.Equal<RelationError list>([ DuplicateLoan(loan 1); InvalidPoint(point 7) ], tripled.Errors)

        let distinct =
            if reservation then
                { duplicate with
                    ChangeReservations =
                        [ { duplicate.ChangeReservations.Head with
                              Loan = loan 2 } ] }
            else
                { duplicate with
                    Loans =
                        [ shared
                          { duplicate.Loans[1] with
                              Loan = loan 2 } ] }

        let control =
            RelationSolve.admitted
                { distinct with
                    Accesses =
                        [ { Point = point 1
                            Place = root
                            Kind = ReadAccess } ] }

        Assert.DoesNotContain(DuplicateLoan(loan 1), control.Errors)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "BorrowCore")>]
    member _.``C05 raw dead alias authorizes no write through``(killAtWrite: bool) =
        let root = place 1 []
        let carrier = place 9 []

        let issue id =
            { Loan = loan id
              Place = root
              Kind = ExclusiveLoan
              Point = point 0 }

        let raw =
            { input
                  [ 0; 1; 2 ]
                  [ 0, 1; 1, 2 ]
                  [ issue 1; issue 2 ]
                  [ loan 1, point 2; loan 2, point (if killAtWrite then 1 else 0) ]
                  (if killAtWrite then [ loan 2, point 1 ] else [])
                  []
                  [ { Point = point 1
                      Place = root
                      Kind = WriteThroughAccess carrier } ] with
                SameAuthorityLoans = [ loan 1, loan 2 ]
                LoanCarriers = [ loan 2, carrier ] }

        let solved = RelationSolve.admitted raw
        Assert.Contains((loan 1, point 1), solved.LoanStates.Value.LiveLoans)

        // The authority (loan 2) is not live at the write in either twin. Used and killed at
        // the write (killAtWrite), its use there precedes its kill (COINCIDENT-USE-LIVENESS-001):
        // that use is the write through its carrier, which it authorizes (BORROW-CORE-001
        // T2.2). Used only before the write, it is a dead alias and authorizes nothing.
        Assert.DoesNotContain((loan 2, point 1), solved.LoanStates.Value.LiveLoans)
        Assert.Contains((loan 2, point 0), solved.LoanStates.Value.LiveLoans)

        if killAtWrite then
            Assert.Empty solved.Errors
        else
            Assert.Equal<RelationError list>(
                [ ConflictingAccess(point 1, loan 1, WriteThroughAccess carrier) ],
                solved.Errors
            )

        let unrelated = RelationSolve.admitted { raw with SameAuthorityLoans = [] }

        if killAtWrite then
            Assert.Equal<RelationError list>(
                [ ConflictingLoans(point 0, loan 1, loan 2)
                  ConflictingAccess(point 1, loan 1, WriteThroughAccess carrier) ],
                unrelated.Errors
            )
        else
            Assert.Contains(ConflictingAccess(point 1, loan 1, WriteThroughAccess carrier), unrelated.Errors)
            Assert.Contains(ConflictingLoans(point 0, loan 1, loan 2), unrelated.Errors)

        let liveSelf =
            RelationSolve.admitted
                { raw with
                    Loans = [ issue 1 ]
                    LoanUses = [ loan 1, point 1 ]
                    LoanKills = []
                    SameAuthorityLoans = []
                    LoanCarriers = [ loan 1, carrier ] }

        Assert.Empty liveSelf.Errors
        Assert.Contains((loan 1, point 1), liveSelf.LoanStates.Value.LiveLoans)

    // BORROW-CORE-001 T2.2 (BP-R17): a Change reservation authorizes a write through its
    // carrier only while active, never while it is only reserved; its use at the write is
    // no grace (C07). An active reservation authorizes the write for itself and its alias.
    [<Theory; InlineData("reserved-only"); InlineData("active"); Trait("Category", "BorrowCore")>]
    member _.``C05 raw reserved but not active authority authorizes no write through``(shape: string) =
        let root = place 1 []
        let carrier = place 9 []

        let raw =
            { input
                  [ 0; 1; 2; 3 ]
                  [ 0, 1; 1, 2; 2, 3 ]
                  [ { Loan = loan 1
                      Place = root
                      Kind = ExclusiveLoan
                      Point = point 0 } ]
                  [ loan 1, point 3; loan 2, point 1 ]
                  []
                  [ { Loan = loan 2
                      Place = root
                      ReservedAt = point 0
                      ActivatedAt = Some(point (if shape = "active" then 1 else 2))
                      CompletedAt = None } ]
                  [ { Point = point 1
                      Place = root
                      Kind = WriteThroughAccess carrier } ] with
                SameAuthorityLoans = [ loan 1, loan 2 ]
                LoanCarriers = [ loan 2, carrier ] }

        let solved = RelationSolve.admitted raw

        if shape = "active" then
            Assert.Empty solved.Errors
        else
            Assert.Equal<RelationError list>(
                [ ConflictingAccess(point 1, loan 1, WriteThroughAccess carrier)
                  ConflictingAccess(point 1, loan 2, WriteThroughAccess carrier) ],
                solved.Errors
            )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``C06 raw use at its own kill point keeps the loan live there unlike a use after the kill``() =
        let root = place 1 []

        let issued =
            { Loan = loan 7
              Place = root
              Kind = SharedLoan
              Point = point 0 }

        let raw =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ issued ]
                [ loan 7, point 1 ]
                [ loan 7, point 1 ]
                []
                [ { Point = point 1
                    Place = root
                    Kind = WriteAccess } ]

        // One point is one instruction: its uses, then its kill, then its own accesses
        // (COINCIDENT-USE-LIVENESS-001). The use at p1 keeps the loan live from its issue up
        // to p1; the kill at p1 ends it before p1's own write, as a store that ends the loan
        // its target held does.
        let coincident = RelationSolve.admitted raw
        Assert.Empty coincident.Errors
        Assert.Equal<(LoanId * PointId) list>([ loan 7, point 0 ], coincident.LoanStates.Value.LiveLoans)

        let after =
            RelationSolve.admitted
                { raw with
                    Points = [ point 0; point 1; point 2 ]
                    Edges = [ point 0, point 1; point 1, point 2 ]
                    LoanUses = [ loan 7, point 2 ]
                    Accesses = [] }

        Assert.Equal<RelationError list>([ DeadLoanUse(loan 7, point 2) ], after.Errors)

    // REV-BB-SOLVER F1: an exclusive loan issued at p0 whose only later use is at its own kill
    // point p2 was never live, so a write to its place at p1 was accepted. The use at p2 now
    // keeps the loan live from p0 up to p2, and is the conflict's witness; the kill still ends
    // the loan at p2, before that point's own accesses.
    [<Theory; Trait("Category", "BorrowCore")>]
    [<InlineData("use-at-kill")>]
    [<InlineData("no-kill")>]
    [<InlineData("kill-after-use")>]
    [<InlineData("use-after-kill")>]
    [<InlineData("no-access")>]
    member _.``a loan used at its own kill point is live from its issue through that use``(shape: string) =
        let root = place 1 []

        let issued =
            { Loan = loan 2
              Place = root
              Kind = ExclusiveLoan
              Point = point 0 }

        let write =
            { Point = point 1
              Place = root
              Kind = WriteAccess }

        let uses, kills, accesses =
            match shape with
            | "use-at-kill" -> [ loan 2, point 2 ], [ loan 2, point 2 ], [ write ]
            | "no-kill" -> [ loan 2, point 2 ], [], [ write ]
            | "kill-after-use" -> [ loan 2, point 2 ], [ loan 2, point 3 ], [ write ]
            | "use-after-kill" -> [ loan 2, point 3 ], [ loan 2, point 2 ], [ write ]
            | _ -> [ loan 2, point 2 ], [ loan 2, point 2 ], []

        let solved =
            input [ 0; 1; 2; 3 ] [ 0, 1; 1, 2; 2, 3 ] [ issued ] uses kills [] accesses
            |> RelationSolve.admitted

        let conflict = ConflictingAccess(point 1, loan 2, WriteAccess)

        match shape with
        | "use-after-kill" ->
            // The kill at p2 ends the loan before its use at p3: that use is dead, and the
            // loan is live nowhere, so the write at p1 meets no live loan.
            Assert.Equal<RelationError list>([ DeadLoanUse(loan 2, point 3) ], solved.Errors)
            Assert.Empty solved.LoanStates.Value.LiveLoans
        | _ ->
            let expectedLive =
                [ loan 2, point 0; loan 2, point 1 ]
                @ (if kills = [ loan 2, point 2 ] then
                       []
                   else
                       [ loan 2, point 2 ])

            Assert.Equal<(LoanId * PointId) list>(expectedLive, solved.LoanStates.Value.LiveLoans)

            if accesses.IsEmpty then
                Assert.Empty solved.Errors
            else
                Assert.Equal<RelationError list>([ conflict ], solved.Errors)

                // The witness is the use at p2, also when p2 kills the loan.
                Assert.Equal<(RelationError * LoanId * PointId option) list>(
                    [ conflict, loan 2, Some(point 2) ],
                    solved.ConflictWitnesses
                )

    // REV-LIVENESS F3: one point orders its issues first, then its uses, its kill and its own
    // accesses. A loan issued and killed at one point is live nowhere, so a loop that issues,
    // uses and kills it at p2 never carries it to the writes at p1 and p3; issued at p0
    // instead, the same loan is live at p0 and p1 up to its use at p2, and the write at p1
    // conflicts (the kill at p2 still ends it before p3).
    [<Theory; InlineData(true); InlineData(false); Trait("Category", "BorrowCore")>]
    member _.``an issue at its own kill point precedes the kill``(issueAtKill: bool) =
        let root = place 1 []
        let issuePoint = if issueAtKill then 2 else 0

        let solved =
            input
                [ 0; 1; 2; 3 ]
                [ 0, 1; 1, 2; 2, 3; 3, 1 ]
                [ { Loan = loan 4
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point issuePoint } ]
                [ loan 4, point 2 ]
                [ loan 4, point 2 ]
                []
                [ { Point = point 1
                    Place = root
                    Kind = WriteAccess }
                  { Point = point 3
                    Place = root
                    Kind = WriteAccess } ]
            |> RelationSolve.admitted

        if issueAtKill then
            Assert.Empty solved.Errors
            Assert.Empty solved.LoanStates.Value.LiveLoans
        else
            Assert.Equal<RelationError list>([ ConflictingAccess(point 1, loan 4, WriteAccess) ], solved.Errors)

            Assert.Equal<(LoanId * PointId) list>(
                [ loan 4, point 0; loan 4, point 1 ],
                solved.LoanStates.Value.LiveLoans
            )

    // COINCIDENT-USE-LIVENESS-001: a Next item and the cursor's remainder are disjoint
    // partition siblings (DisjointLoans). The remainder stays live up to the next Next that
    // reads it, so a write through the item meets it; the write lands in the item's part and
    // does not conflict. It still conflicts against an overlapping sibling (no disjointness
    // fact), against a forged fact naming an unknown loan (FN7: only authenticated producers'
    // facts discharge overlap), when the sibling authority is dead at the write, through a
    // carrier that does not hold it, when the authority is shared, when the authority's place
    // does not contain the written place, and when the authority is a reservation that is
    // reserved but not yet active (BORROW-CORE-001 T2.2); an active reservation authorizes.
    [<Theory; Trait("Category", "BorrowCore")>]
    [<InlineData("disjoint")>]
    [<InlineData("not-disjoint")>]
    [<InlineData("forged")>]
    [<InlineData("authority-dead")>]
    [<InlineData("other-carrier")>]
    [<InlineData("shared-authority")>]
    [<InlineData("authority-place-excludes-write")>]
    [<InlineData("authority-place-contains-write")>]
    [<InlineData("reserved-only")>]
    [<InlineData("active-reservation")>]
    member _.``a write through a disjoint sibling authority does not conflict with the live sibling``(shape: string) =
        let root = place 1 []
        let rootF = place 1 [ FieldProjection(FieldId.create 1) ]
        let rootG = place 1 [ FieldProjection(FieldId.create 2) ]
        let item = place 8 []
        let remainder = place 3 []
        let viaCarrier = if shape = "other-carrier" then place 9 [] else item

        let written =
            match shape with
            | "authority-place-excludes-write" -> rootG
            | "authority-place-contains-write" -> rootF
            | _ -> root

        let issue id kind loanPlace =
            { Loan = loan id
              Place = loanPlace
              Kind = kind
              Point = point 0 }

        let authorityPlace =
            match shape with
            | "authority-place-excludes-write"
            | "authority-place-contains-write" -> rootF
            | _ -> root

        let reservation =
            match shape with
            | "reserved-only" -> Some(point 2)
            | "active-reservation" -> Some(point 1)
            | _ -> None

        let loans =
            [ issue 1 ExclusiveLoan root ]
            @ (match reservation with
               | Some _ -> []
               | None ->
                   [ issue
                         2
                         (if shape = "shared-authority" then
                              SharedLoan
                          else
                              ExclusiveLoan)
                         authorityPlace ])

        let reservations =
            reservation
            |> Option.map (fun activatedAt ->
                { Loan = loan 2
                  Place = root
                  ReservedAt = point 0
                  ActivatedAt = Some activatedAt
                  CompletedAt = None })
            |> Option.toList

        let solved =
            { input
                  [ 0; 1; 2 ]
                  [ 0, 1; 1, 2 ]
                  loans
                  [ loan 1, point 2; loan 2, point (if shape = "authority-dead" then 0 else 2) ]
                  []
                  reservations
                  [ { Point = point 1
                      Place = written
                      Kind = WriteThroughAccess viaCarrier } ] with
                DisjointLoans =
                    match shape with
                    | "not-disjoint" -> []
                    | "forged" -> [ loan 2, loan 99 ]
                    | _ -> [ loan 2, loan 1 ]
                LoanCarriers = [ loan 1, remainder; loan 2, item ] }
            |> RelationSolve.admitted

        let conflict = ConflictingAccess(point 1, loan 1, WriteThroughAccess viaCarrier)

        match shape with
        | "disjoint"
        | "authority-place-contains-write"
        | "active-reservation" -> Assert.Empty solved.Errors
        | "not-disjoint" -> Assert.Contains(conflict, solved.Errors)
        | "other-carrier" ->
            // The other carrier holds neither sibling, so the write meets both.
            Assert.Equal<RelationError list>(
                [ conflict; ConflictingAccess(point 1, loan 2, WriteThroughAccess(place 9 [])) ],
                solved.Errors
            )
        | "shared-authority" ->
            // A shared authority authorizes no write, and the write meets it too.
            Assert.Contains(conflict, solved.Errors)
            Assert.Contains(ConflictingAccess(point 1, loan 2, WriteThroughAccess item), solved.Errors)
        | "forged" ->
            Assert.Contains(conflict, solved.Errors)
            Assert.Contains(ContradictoryDisjointLoan(loan 2, loan 99), solved.Errors)
        | _ -> Assert.Contains(conflict, solved.Errors)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``C07 raw reservation own use before activation differs from use at kill``() =
        let root = place 1 []

        let reservation =
            { Loan = loan 5
              Place = root
              ReservedAt = point 0
              ActivatedAt = Some(point 1)
              CompletedAt = None }

        let raw = input [ 0; 1 ] [ 0, 1 ] [] [ loan 5, point 0 ] [] [ reservation ] []

        Assert.Empty((RelationSolve.admitted raw).Errors)

        let killed =
            RelationSolve.admitted
                { raw with
                    Points = [ point 0; point 1; point 2 ]
                    Edges = [ point 0, point 1; point 1, point 2 ]
                    LoanUses = [ loan 5, point 1 ]
                    LoanKills = [ loan 5, point 1 ] }

        Assert.Equal<RelationError list>(
            [ ActivationWithoutReservation(loan 5); DeadLoanUse(loan 5, point 1) ],
            killed.Errors
        )

    // T2.3 (C07): after a valid activation, a reservation used at its own kill point is a
    // DeadLoanUse, while an ordinary loan used at its own kill point is live up to it (C06).
    [<Theory; InlineData(true); InlineData(false); Trait("Category", "BorrowCore")>]
    member _.``C07 raw reservation used at its kill point after activation is dead unlike a loan``(reservation: bool) =
        let root = place 1 []

        let raw =
            input
                [ 0; 1; 2; 3 ]
                [ 0, 1; 1, 2; 2, 3 ]
                (if reservation then
                     []
                 else
                     [ { Loan = loan 5
                         Place = root
                         Kind = ExclusiveLoan
                         Point = point 0 } ])
                [ loan 5, point 2 ]
                [ loan 5, point 2 ]
                (if reservation then
                     [ { Loan = loan 5
                         Place = root
                         ReservedAt = point 0
                         ActivatedAt = Some(point 1)
                         CompletedAt = None } ]
                 else
                     [])
                []

        let solved = RelationSolve.admitted raw

        if reservation then
            Assert.Equal<RelationError list>([ DeadLoanUse(loan 5, point 2) ], solved.Errors)
            Assert.Contains((loan 5, point 1), solved.LoanStates.Value.ActiveChanges)
        else
            Assert.Empty solved.Errors
            Assert.Contains((loan 5, point 1), solved.LoanStates.Value.LiveLoans)
            Assert.DoesNotContain((loan 5, point 2), solved.LoanStates.Value.LiveLoans)

    // T2.4: the diagnostic tails read one reverse point map. A conflict at a point outside the
    // function's point map (only a forged raw input has one) never throws: it is a rule
    // without a location, which diagnostics place at the enclosing function (BP-R17.5). The
    // diagnostics do not depend on the order of the input lists.
    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "MIR")>]
    member _.``boundary solve tails locate an absent point at the function and keep a total order``() =
        let bound =
            Helpers.bind "module Main; export func Main(): i32 { let a = 41; return a + 1; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let body =
            (MirLowering.lower builtins hir
             |> MirSummaryScheduler.produceWithWork ignore builtins)
                .Body

        let function' = body.Functions |> List.head
        let order = MirDiagnosticOrder.pointOrder body function'
        let entry = function'.Blocks.Head.Id
        let pointIds = Dictionary<BlockId * int, PointId>()
        pointIds[(entry, 0)] <- point 0
        pointIds[(entry, 1)] <- point 1
        let root = place 1 []

        let issue id at =
            { Loan = loan id
              Place = root
              Kind = SharedLoan
              Point = point at }

        let write at =
            { Point = point at
              Place = root
              Kind = WriteAccess }

        let solve (loans: LoanIssue list) accesses =
            let issues =
                ResizeArray(loans |> List.map (fun issue -> issue, ResizeArray [ root ]))

            { input [ 0; 1; 99 ] [ 0, 1; 1, 99 ] loans [ loan 1, point 99; loan 2, point 99 ] [] [] accesses with
                Points = [ point 0; point 1; point 99 ] }
            |> BorrowSolve.solveBoundaryLoans
                ignore
                order
                function'
                pointIds
                issues
                (ResizeArray())
                Set.empty
                (lazy (Dictionary<LoanId * PointId, Place>() :> IReadOnlyDictionary<_, _>))

        // Only the absent point conflicts: no structured conflict, one unlocated rule.
        let absentProblem, absent = solve [ issue 1 0 ] [ write 99 ]
        Assert.Equal(Some "MIR061 conflicting imported boundary relation", absentProblem)
        Assert.Empty absent.Borrows

        Assert.Equal<MirSourceRule list>([ UnwitnessedBorrowConflict ], absent.Rules |> List.map _.Rule)
        Assert.Equal(None, absent.Rules.Head.Location)

        // Located conflicts at one point and the absent one: reordering the inputs changes nothing.
        let forward = solve [ issue 1 0; issue 2 0 ] [ write 1; write 99 ]
        let reversed = solve [ issue 2 0; issue 1 0 ] [ write 99; write 1 ]
        Assert.Equal(sprintf "%A" forward, sprintf "%A" reversed)
        Assert.Equal(sprintf "%A" forward, sprintf "%A" (solve [ issue 1 0; issue 2 0 ] [ write 1; write 99 ]))

        let _, located = forward

        let conflictLoans =
            located.Borrows
            |> List.choose (fun conflict ->
                match conflict.Error with
                | ConflictingAccess(_, candidate, _) -> Some candidate
                | _ -> None)

        Assert.Equal<LoanId list>([ loan 1; loan 2 ], conflictLoans)
        Assert.Contains(located.Rules, fun rule -> rule.Rule = UnwitnessedBorrowConflict && rule.Location.IsNone)

    // BP-R144 (BORROW-CLOSEOUT-002 C9, census row diagnostic/bp-r144-per-arm-forged-input-pins):
    // each suspension demand at a point outside the function's point map (only a forged input has
    // one) is reported by its own arm: an unsatisfied context demand is the unproven crossing of
    // its fact naming the place's root, a no-suspend or retained-backing demand an unwitnessed
    // conflict, and a closure-environment or erased-dispatch demand is invalid solver input.
    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "MIR")>]
    member _.``an unlocated suspension demand is reported by its own arm``() =
        let bound =
            Helpers.bind "module Main; export func Main(): i32 { let a = 41; return a + 1; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let body =
            (MirLowering.lower builtins hir
             |> MirSummaryScheduler.produceWithWork ignore builtins)
                .Body

        let function' = body.Functions |> List.head
        let order = MirDiagnosticOrder.pointOrder body function'
        let entry = function'.Blocks.Head.Id
        let pointIds = Dictionary<BlockId * int, PointId>()
        pointIds[(entry, 0)] <- point 0
        let root = place 3 []

        let solve requirement =
            { input [ 0; 99 ] [ 0, 99 ] [] [] [] [] [] with
                SuspensionDemands =
                    [ { Point = point 99
                        Place = root
                        Requirement = requirement } ] }
            |> BorrowSolve.solveBoundaryLoans
                ignore
                order
                function'
                pointIds
                (ResizeArray())
                (ResizeArray())
                Set.empty
                (lazy (Dictionary<LoanId * PointId, Place>() :> IReadOnlyDictionary<_, _>))

        let rules requirement =
            let problem, facts = solve requirement
            Assert.True(problem.IsSome)
            Assert.Empty facts.Suspensions
            facts.Rules |> List.map (fun rule -> rule.Rule, rule.Location, rule.SourceLocal)

        Assert.Equal<(MirSourceRule * (BlockId * int) option * LocalId option) list>(
            [ UnprovenCrossingRequirement SendRequired, None, Some root.Root ],
            rules (ContextRequirement SendRequired)
        )

        for requirement in [ NoSuspendRequirement; RetainedSharedBackingRequirement ] do
            Assert.Equal<(MirSourceRule * (BlockId * int) option * LocalId option) list>(
                [ UnwitnessedBorrowConflict, None, None ],
                rules requirement
            )

        // The async frame planner owns these two; the solver refuses them as input, so they
        // never reach a rule.
        for requirement in [ ClosureEnvironmentRequirement; ErasedSelectableDispatchRequirement ] do
            Assert.Empty(rules requirement)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``C09 raw maximal point loan product pins work and shape without a time gate``() =
        let pointCount = 32768
        let loanCount = 64
        let root = place 1 []

        let raw =
            input
                [ 0 .. pointCount - 1 ]
                [ for value in 0 .. pointCount - 2 -> value, value + 1 ]
                [ for value in 0 .. loanCount - 1 ->
                      { Loan = loan (100 + value)
                        Place = root
                        Kind = SharedLoan
                        Point = point (value * 512) } ]
                [ for value in 0 .. loanCount - 1 -> loan (100 + value), point (value * 512) ]
                []
                []
                []

        let solved = RelationSolve.admitted raw
        Assert.Empty solved.Errors
        Assert.Equal(64, solved.LoanStates.Value.LiveLoans.Length)
        Assert.Equal(4293728, solved.Telemetry.WorklistOperations)
        Assert.True(solved.Telemetry.WorklistOperations < 8388608)

        let aboveCeiling =
            { raw with
                Loans = { raw.Loans.Head with Loan = loan 999 } :: raw.Loans }

        // Exactly at the retained-fact cap (32768 x 64) the solve is admitted, as before; one
        // loan over it is the typed refusal (T2.6).
        Assert.Equal(
            Error
                { Limit = "relation-retained-facts"
                  Maximum = 2097152L
                  Observed = 2129920L },
            Relations.solve aboveCeiling |> Result.map ignore
        )

        // The metered work tracks the dense traffic (T2.7, C09): every coexisting pair reads
        // three 512-word point sets, so the charge exceeds the popcount worklist by at least that.
        Assert.True(solved.Work - int64 solved.Telemetry.WorklistOperations >= 2016L * 3L * 512L)

    [<Theory; InlineData("index"); InlineData("result"); Trait("Category", "HIR")>]
    member _.``S03 suffix HIR rejects forged index and result identities``(mutation: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            "module Main; const Passed: i32 = 42; func Tail(bytes: Span[i32], start: usize): Span[i32] { return bytes.Suffix(start); } export func Main(): i32 { return Passed; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Hir.verify builtins hir |> Helpers.get |> ignore
        let mutable changed = 0

        let rewrite (value: HirExpression) =
            match value.Kind with
            | HirBinary(left, HirSpanSuffix, right) ->
                changed <- changed + 1

                if mutation = "index" then
                    { value with
                        Kind =
                            HirBinary(
                                left,
                                HirSpanSuffix,
                                { right with
                                    Kind = HirBooleanConstant false
                                    Type = builtins.Bool }
                            ) }
                else
                    { value with Type = builtins.I32 }
            | _ -> value

        let statement =
            function
            | HirReturn(local, value, origin) -> HirReturn(local, rewrite value, origin)
            | value -> value

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements = List.map statement body.Statements }) }

        Assert.Equal(1, changed)
        Assert.True(Hir.verify builtins forged |> Result.isError)

    [<Theory; InlineData("index"); InlineData("result"); InlineData("unchecked"); Trait("Category", "MIR")>]
    member _.``S03 suffix MIR rejects forged checked identities and unchecked evaluation``(mutation: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let ready =
            Helpers.codegenReadySource
                "module Main; const Passed: i32 = 42; func Tail(bytes: Span[i32], start: usize): Span[i32] { return bytes.Suffix(start); } export func Main(): i32 { return Passed; }"

        let mutable changed = 0

        let rewrite =
            function
            | MirCheckedBinary(left, MirSpanSuffix, right, resultType, success, panic) ->
                changed <- changed + 1

                match mutation with
                | "index" ->
                    MirCheckedBinary(
                        left,
                        MirSpanSuffix,
                        { right with
                            Kind = MirBooleanConstant false
                            Type = builtins.Bool },
                        resultType,
                        success,
                        panic
                    )
                | "result" -> MirCheckedBinary(left, MirSpanSuffix, right, builtins.I32, success, panic)
                | _ ->
                    MirReturn
                        { Kind = MirBinary(left, MirSpanSuffix, right)
                          Type = resultType }
            | terminator -> terminator

        let block (value: MirBlock) =
            { value with
                Terminator = Option.map rewrite value.Terminator }

        let rewriteFunction (body: MirFunction) =
            { body with
                Blocks = List.map block body.Blocks }

        let result =
            Pipeline.tryAdmitCodegenReadyUnchecked
                (fun program ->
                    { program with
                        Functions = List.map rewriteFunction program.Functions })
                ready

        Assert.Equal(1, changed)
        Assert.True(Result.isError result)

    [<Theory;
      InlineData("Prefix", "self", false);
      InlineData("Suffix", "self", false);
      InlineData("Prefix", "self-alias", false);
      InlineData("Suffix", "self-alias", false);
      InlineData("Prefix", "foreign", false);
      InlineData("Suffix", "foreign", false);
      InlineData("Prefix", "local-empty", true);
      InlineData("Suffix", "local-empty", true);
      InlineData("Prefix", "foreign-snapshot", false);
      InlineData("Suffix", "foreign-snapshot", false);
      InlineData("Prefix", "mixed-branch", false);
      InlineData("Suffix", "mixed-branch", false);
      Trait("Category", "BorrowCore")>]
    member _.``Span partitions preserve incoming descriptor origin at Change writeback``
        (operation: string, shape: string, escapes: bool)
        =
        let body =
            match shape with
            | "self" -> $"receiver = receiver.{operation}(Partition);"
            | "self-alias" -> $"let own = receiver.{operation}(Partition); receiver = own;"
            | "foreign" -> $"receiver = foreign.{operation}(Partition);"
            | "local-empty" ->
                let boundary =
                    if operation = "Prefix" then
                        "EmptyLength"
                    else
                        "OriginalLength"

                $"let local: [u8; OriginalLength] = [LocalByte; OriginalLength]; receiver = local.AsSpan().{operation}({boundary});"
            | "foreign-snapshot" ->
                $"let original = receiver; var selected = foreign; let snapshot = selected.{operation}(Partition); selected = original; receiver = original; receiver = snapshot;"
            | "mixed-branch" ->
                $"var selected = receiver.{operation}(Partition); if chooseForeign {{ selected = foreign.{operation}(Partition); }} receiver = selected;"
            | _ -> invalidArg (nameof shape) shape

        let source =
            $"""module Main;
const OriginalLength: usize = 2;
const EmptyLength: usize = 0;
const Partition: usize = 1;
const ExpectedLength: usize = 1;
const OriginalByte: u8 = 7;
const ForeignByte: u8 = 255;
const LocalByte: u8 = 19;
const Passed: i32 = 42;
const Failed: i32 = 0;
func Narrow(change receiver: Span[u8], foreign: Span[u8], chooseForeign: bool): usize {{
    {body}
    return receiver.Count();
}}
export func Main(): i32 {{
    let original: [u8; OriginalLength] = [OriginalByte; OriginalLength];
    let other: [u8; OriginalLength] = [ForeignByte; OriginalLength];
    var receiver = original.AsSpan();
    let count = Narrow(change receiver, other.AsSpan(), true);
    if count == ExpectedLength and receiver.Count() == ExpectedLength {{ return Passed; }}
    return Failed;
}}
"""

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let result =
            Hir.lower bound
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        // CARRIED-LOAN-CONTAINERS-001: a partition of the Look input `foreign` written
        // back into the Change receiver is Narrow's retention (the caller keeps `other`
        // borrowed); a partition of body-local storage still escapes.
        if escapes then
            match result with
            | Error problem -> Assert.Contains("MIR061", problem)
            | Ok _ -> failwith "partition writeback erased foreign or local backing origin"
        else
            result |> Helpers.get

    [<Theory; InlineData("direct"); InlineData("Prefix"); InlineData("Suffix"); Trait("Category", "BorrowCore")>]
    member _.``Writer failure payload cannot retain call only offered bytes``(shape: string) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let io =
            File
                .ReadAllText(Path.Combine(repository, "lib", "Std.IO", "src", "IO.buk"))
                .Replace("module Std.IO;", "module Main;")

        let saved =
            if shape = "direct" then
                "bytes"
            else
                $"bytes.{shape}(FailurePartition)"

        let source =
            io
            + $"""
const PayloadLength: usize = 2;
const PayloadByte: u8 = 255;
const FailurePartition: usize = 1;
const InitialCalls: usize = 0;
const CallStride: usize = 1;
const Passed: i32 = 42;
const Failed: i32 = 0;
view struct Fault {{ Saved: Span[u8]; }}
struct Sink {{ Calls: usize; }}
conform Sink to Writer {{
    type Error = Fault;
    func Write(change self, bytes: Span[u8]): usize fails Fault {{
        self.Calls = self.Calls + CallStride;
        fail Fault {{ Saved: {saved} }};
    }}
}}
func Observe(fault: Fault): i32 {{
    if fault.Saved.Count() == FailurePartition {{ return Passed; }}
    return Failed;
}}
func Recover(error: WriteAllError[Fault]): i32 {{
    return match error {{ .Writer(fault) => Observe(fault), .NoProgress => Failed, }};
}}
func Run(change sink: Sink, bytes: Span[u8]): i32 fails WriteAllError[Fault] {{
    try WriteAll(change sink, bytes);
    return Failed;
}}
export func Main(): i32 {{
    let bytes: [u8; PayloadLength] = [PayloadByte; PayloadLength];
    var sink = Sink {{ Calls: InitialCalls }};
    return Run(change sink, bytes.AsSpan()) catch {{ error => Recover(error), }};
}}
"""

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let result =
            Hir.lower bound
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        // Decision FR1: the member's failure payload now infers its borrow of the offered bytes
        // (a FailureRelation), which the Writer.Write slot (an owned failure payload) does not
        // state, so the conformance is refused as a contract that does not refine its slot
        // (MIR062; before FR1 the failure escape itself, MIR061).
        match result with
        | Error problem -> Assert.Contains("MIR062", problem)
        | Ok _ -> failwith "Writer error envelope retained call-only offered backing"

    // Boundary-loan catalogs are derived once per body (WARM-BUILD-001). Verifying each
    // function over one shared set of catalogs, forward and then in reverse, must give exactly
    // what freshly built catalogs give, on a body with generics, fixed arrays and a borrowing
    // view: the shared value carries no state from one function to the next.
    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``shared boundary-loan catalogs verify every function as freshly built catalogs do``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            "module Main; view struct Window { Value: i32; } struct Cell { Value: i32; Weights: [i32; 2]; } func Peek(source: Cell): Window [borrows(result, source)] { return Window { Value: source.Value }; } func Echo[T](value: T): T requires T: Copy { return value; } func Sum(values: [i32; 3]): i32 { return values[0] + values[1] + values[2]; } export func Main(): i32 { let cell = Cell { Value: 30, Weights: [4, 5] }; let window = Peek(cell); let weights = Echo(cell.Weights); return window.Value + weights[0] + Echo(3) + Sum([0, 1, 0]) - 1; }"

        let body =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get
            |> Pipeline.value

        Assert.NotEmpty body.FixedArrays
        // Peek, Sum and Main plus Echo's two concrete applications (i32 and [i32; 2]).
        Assert.True(
            body.Functions.Length >= 5,
            $"expected the generic applications as functions, got {body.Functions.Length}"
        )

        let typeDefinitions =
            body.Types |> List.map (fun value -> value.TypeId, value) |> Map.ofList

        let fixedArrays =
            body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let functions = body.Functions

        let program () =
            BorrowModel.boundaryLoanProgram
                body.Phase
                ignore
                (MirFacts.functionStructures ())
                builtins
                (body.TypeConstructors
                 |> List.map (fun constructor -> constructor.TypeId, constructor)
                 |> Map.ofList)
                (body.TypeApplications
                 |> List.map (fun application -> application.TypeId, application)
                 |> Map.ofList)
                typeDefinitions
                fixedArrays
                (MirFacts.createCrossingFacts builtins typeDefinitions fixedArrays)
                (functions |> List.map (fun value -> value.FunctionId, value) |> Map.ofList)
                (MirFacts.closureCaptureParameters ignore (fun _ _ -> ()) body functions)
                (body.ImportedFunctions
                 |> List.map (fun imported -> imported.FunctionId, imported)
                 |> Map.ofList)
                (body.Interfaces
                 |> List.collect (fun interface' ->
                     interface'.Methods
                     |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, interface', method')))
                 |> Map.ofList)
                (MirFacts.conformanceIndex body.Conformances)
                Map.empty
                (Set.ofList body.SourceLocals)
                (Set.ofList body.SourcePatternLocals)
                body.ApplicationLocals
                (body.FunctionTemplates |> List.map _.Function.FunctionId |> Set.ofList)
                body.ImportedFunctionTemplateIds
                (MirFacts.genericParameterTypes body)
                (MirFacts.copyBoundTypes body)
                Map.empty
                (MirDiagnosticOrder.pointOrder body)

        let shared = program ()

        Assert.Equal<Set<TypeId>>(
            MirFacts.borrowReachableTypes false ignore builtins typeDefinitions fixedArrays,
            shared.ViewTypes
        )

        // The relation catalog (MirRelationCatalog) also states StringView, which carries
        // relations although it is not a definition the reachability walk visits.
        Assert.Equal<Set<TypeId>>(
            MirFacts.borrowReachableTypes true ignore builtins typeDefinitions fixedArrays
            |> Set.add builtins.StringView,
            shared.BorrowTypes
        )

        Assert.True(
            shared.ViewTypes
            |> Set.exists (fun typeId -> typeDefinitions.ContainsKey typeId)
        )

        for function' in functions @ List.rev functions do
            // The mutable locals exactly as MirBorrow.boundaryConflicts derives them.
            let mutableLocals =
                (function'.Parameters
                 |> List.choose (fun parameter ->
                     if parameter.Mode = Change then
                         Some parameter.LocalId
                     else
                         None))
                @ (function'.Blocks
                   |> List.collect (fun block ->
                       block.Instructions
                       |> List.choose (function
                           | MirDeclareLocal(local, true, _) -> Some local
                           | _ -> None)))
                |> Set.ofList

            let expected =
                MirBorrow.verifyBoundaryLoans
                    ignore
                    (program ())
                    body.CanonicalDisjointFunctionId
                    mutableLocals
                    function'

            let actual =
                MirBorrow.verifyBoundaryLoans ignore shared body.CanonicalDisjointFunctionId mutableLocals function'

            Assert.Equal(expected, actual)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``a Weak scalar claim carries backing without entering StorageReclaim types``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let verified =
            Helpers.parse
                "module Main; func MoveWeak(take value: Weak[i32]): Weak[i32] { return take value; } func DowngradeClaim(owner: Shared[i32]): Weak[i32] { return owner.Downgrade(); } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let result = Helpers.admittedRelations builtins verified "MoveWeak"

        Assert.Contains(
            BackedBy({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 0; Path = [] } ]),
            RelationDescriptor.relations result
        )

        let downgraded = Helpers.admittedRelations builtins verified "DowngradeClaim"

        Assert.Contains(
            BackedBy({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 0; Path = [] } ]),
            RelationDescriptor.relations downgraded
        )

        let body =
            verified
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get
            |> Pipeline.value

        let typeDefinitions =
            body.Types |> List.map (fun value -> value.TypeId, value) |> Map.ofList

        let fixedArrays =
            body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let allocationBacked =
            MirFacts.allocationBackedTypes ignore typeDefinitions fixedArrays

        let reclaimReachable =
            MirFacts.storageReachableTypes typeDefinitions fixedArrays body.Types

        let weakTypes =
            typeDefinitions
            |> Map.toSeq
            |> Seq.choose (fun (typeId, definition) ->
                match definition.Kind with
                | MirWeak _ -> Some typeId
                | _ -> None)
            |> Set.ofSeq

        Assert.NotEmpty weakTypes

        for weakType in weakTypes do
            Assert.Contains(weakType, allocationBacked)
            Assert.DoesNotContain(weakType, reclaimReachable)

    [<Theory;
      Trait("Category", "BorrowCore");
      InlineData(false, false);
      InlineData(false, true);
      InlineData(true, false);
      InlineData(true, true)>]
    member _.``claim operations keep allocation sources through immediate and stored producers``(upgrade, stored) =
        let input, result, expression, path =
            if upgrade then
                "Weak[i32]", "Option[Shared[i32]]", "value.Upgrade()", OptionSemanticRoles.payloadPath
            else
                "Shared[i32]", "Weak[i32]", "value.Downgrade()", []

        let body =
            if upgrade && stored then
                "use producer = take value; return producer.Upgrade();"
            elif stored then
                $"use result = {expression}; return take result;"
            else
                $"return {expression};"

        let mode = if upgrade && stored then "take " else ""

        let bound =
            Helpers.bindKernelFixture
                (Helpers.semanticContext ())
                $"module Main; union Option[T] {{ None, Some(T) }} func Probe({mode}value: {input}): {result} {{ {body} }} export func Main(): i32 {{ return 42; }}"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let verified = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let actual =
            Helpers.admittedRelations builtins verified "Probe"
            |> RelationDescriptor.relations

        Assert.Equal<BoundaryRelation list>(
            [ BackedBy({ Root = ResultRoot; Path = path }, [ { Root = ParameterRoot 0; Path = [] } ]) ],
            actual
        )

    [<Theory; Trait("Category", "BorrowCore"); InlineData(false); InlineData(true)>]
    member _.``claim backing separates allocation from held payload authority``(retained) =
        let result, operation =
            if retained then
                "Shared[Span[u8]]", "Retain"
            else
                "Weak[Span[u8]]", "Downgrade"

        let bound =
            Helpers.bind
                $"module Main; func Probe(payload: Span[u8], in storage: Allocator): {result} {{ use owner = Shared[Span[u8]].Create(payload) catch {{ _ => panic, }}; return owner.{operation}(); }} export func Main(): i32 {{ return 42; }}"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let verified = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let actual =
            Helpers.admittedRelations builtins verified "Probe"
            |> RelationDescriptor.relations

        let target = { Root = ResultRoot; Path = [] }
        let storage = { Root = ParameterRoot 1; Path = [] }
        let payload = { Root = ParameterRoot 0; Path = [] }

        let expected =
            if retained then
                [ SharedBorrow(target, [ payload ]); BackedBy(target, [ payload; storage ]) ]
            else
                [ BackedBy(target, [ storage ]) ]

        Assert.Equal<BoundaryRelation list>(List.sort expected, List.sort actual)

    [<Theory;
      Trait("Category", "BorrowCore");
      InlineData(false, false);
      InlineData(false, true);
      InlineData(true, false);
      InlineData(true, true)>]
    member _.``claim operations preserve owner allocation through a Take helper``(retained, helper) =
        let result, operation =
            if retained then
                "Shared[i32]", "Retain"
            else
                "Weak[i32]", "Downgrade"

        let mode, body =
            if helper then
                "take ", $"use forwarded = Forward(take value); return forwarded.{operation}();"
            else
                "", $"return value.{operation}();"

        let bound =
            Helpers.bind
                $"module Main; func Forward(take value: Shared[i32]): Shared[i32] {{ return take value; }} func Probe({mode}value: Shared[i32]): {result} {{ {body} }} export func Main(): i32 {{ return 42; }}"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let verified = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let actual =
            Helpers.admittedRelations builtins verified "Probe"
            |> RelationDescriptor.relations

        Assert.Equal<BoundaryRelation list>(
            [ BackedBy({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 0; Path = [] } ]) ],
            actual
        )

    [<Theory; Trait("Category", "BorrowCore"); InlineData(false); InlineData(true)>]
    member _.``claim backing selects one owner field without its sibling``(retained) =
        let result, operation =
            if retained then
                "Shared[i32]", "Retain"
            else
                "Weak[i32]", "Downgrade"

        let bound =
            Helpers.bind
                $"module Main; struct Holder {{ Selected: Shared[i32]; Other: Shared[i32]; }} func Probe(holder: Holder): {result} {{ return holder.Selected.{operation}(); }} export func Main(): i32 {{ return 42; }}"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let verified = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let actual =
            Helpers.admittedRelations builtins verified "Probe"
            |> RelationDescriptor.relations

        Assert.Equal<BoundaryRelation list>(
            [ BackedBy(
                  { Root = ResultRoot; Path = [] },
                  [ { Root = ParameterRoot 0
                      Path = [ "Selected" ] } ]
              ) ],
            actual
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``relation origins retain independent backing and reject incompatible access``() =
        let result = { Root = ResultRoot; Path = [] }
        let payload = { Root = ParameterRoot 0; Path = [] }
        let storage = { Root = ParameterRoot 1; Path = [] }
        let authorised (_: BoundaryPlace) = true

        let accessWithBacking =
            InferredBorrowOrigin.relationsOf
                authorised
                true
                result
                [ payload, AccessOrigin Look; storage, BackingOrigin ]

        Assert.Equal<BoundaryRelation list option>(
            Some [ SharedBorrow(result, [ payload ]); BackedBy(result, [ payload; storage ]) ],
            accessWithBacking |> Helpers.get
        )

        let transferWithBacking =
            InferredBorrowOrigin.relationsOf authorised false result [ payload, TransferOrigin; storage, BackingOrigin ]

        Assert.Equal<BoundaryRelation list option>(
            Some [ BackedBy(result, [ payload; storage ]) ],
            transferWithBacking |> Helpers.get
        )

        let mixedAccess =
            InferredBorrowOrigin.relationsOf
                authorised
                false
                result
                [ payload, AccessOrigin Look; storage, AccessOrigin Change ]

        // FN3 stage 2 (BP-R114): a Look/Change mix of distinct sources is the mixed-authority pair.
        Assert.Equal(Ok(Some [ SharedBorrow(result, [ payload ]); ExclusiveBorrow(result, [ storage ]) ]), mixedAccess)

        // B0: a Look place on or under a Change place is subsumed by the exclusive borrow. A
        // Look place above a Change place widens the exclusive half to it when an exclusive
        // borrow of it is authorised (B0-above, BP-R167), and stays irreducible otherwise.
        let storageField = { storage with Path = [ "Y" ] }

        Assert.Equal(
            Ok(Some [ ExclusiveBorrow(result, [ storage ]) ]),
            InferredBorrowOrigin.relationsOf
                authorised
                false
                result
                [ storage, AccessOrigin Look
                  storageField, AccessOrigin Look
                  storage, AccessOrigin Change ]
        )

        Assert.Equal(
            Ok(Some [ ExclusiveBorrow(result, [ storage ]) ]),
            InferredBorrowOrigin.relationsOf
                authorised
                false
                result
                [ storage, AccessOrigin Look; storageField, AccessOrigin Change ]
        )

        // Beside an independent Look source the widened place is the pair's exclusive half.
        Assert.Equal(
            Ok(Some [ SharedBorrow(result, [ payload ]); ExclusiveBorrow(result, [ storage ]) ]),
            InferredBorrowOrigin.relationsOf
                authorised
                false
                result
                [ payload, AccessOrigin Look
                  storage, AccessOrigin Look
                  storageField, AccessOrigin Change ]
        )

        Assert.Equal(
            Error(MixedBorrowAuthorities result),
            InferredBorrowOrigin.relationsOf
                (fun _ -> false)
                false
                result
                [ storage, AccessOrigin Look; storageField, AccessOrigin Change ]
        )

        // A Take mix has no proved public normalization. It is not the known
        // shared/exclusive source failure and must not be reclassified as one.
        Assert.Equal(
            Ok None,
            InferredBorrowOrigin.relationsOf
                authorised
                false
                result
                [ payload, AccessOrigin Take; storage, AccessOrigin Look ]
        )

        let exclusiveChange =
            InferredBorrowOrigin.relationsOf authorised false result [ payload, AccessOrigin Change ]

        Assert.Equal<BoundaryRelation list option>(
            Some [ ExclusiveBorrow(result, [ payload ]) ],
            exclusiveChange |> Helpers.get
        )

    [<Theory; Trait("Category", "BorrowCore")>]
    [<InlineData("", "List[i32]", "take values", "")>]
    [<InlineData("@move_only struct Holder { Value: List[i32]; }", "Holder", "Holder { Value: take values }", "Value")>]
    [<InlineData("@move_only opaque Holder: List[i32] {}", "Holder", "Holder { Value: take values }", "")>]
    [<InlineData("@move_only struct Holder { Value: List[i32]; } func Wrap(take value: List[i32]): Holder { return Holder { Value: take value }; }",
                 "Holder",
                 "Wrap(take values)",
                 "Value")>]
    [<InlineData("struct Token { Code: i32; } func Plain(): Token { return Token { Code: 7 }; } @move_only struct Holder { Token: Token; Scalar: i32; Value: List[i32]; }",
                 "Shared[Holder]",
                 "try Shared[Holder].Create(Holder { Token: Plain(), Scalar: scalar, Value: take values })",
                 "")>]
    member _.``changed owner result wrappers preserve only destination backing``
        (declaration, resultType, returned, path)
        =
        let bound =
            Helpers.bind
                $"module Main; {declaration} func Append(change values: List[i32], scalar: i32) {{ values.AddReserved(scalar); }} func Make(in storage: Allocator, scalar: i32): {resultType} fails AllocError {{ var values = try List[i32].Create(1); Append(change values, scalar); return {returned}; }} export func Main(): i32 {{ return 42; }}"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let verified = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let actual =
            Helpers.admittedRelations builtins verified "Make"
            |> RelationDescriptor.relations

        let target =
            { Root = ResultRoot
              Path = if path = "" then [] else [ path ] }

        let backing = BackedBy(target, [ { Root = ParameterRoot 0; Path = [] } ])
        Assert.Equal<BoundaryRelation list>([ backing ], actual)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``retained aggregate claim preserves allocator and excludes copied scalar``() =
        let bound =
            Helpers.bind
                "module Main; struct Token { Code: i32; } func Plain(): Token { return Token { Code: 7 }; } @move_only struct Holder { Token: Token; Scalar: i32; Value: List[i32]; } func Make(in storage: Allocator, scalar: i32): Shared[Holder] fails AllocError { let values = try List[i32].Create(1); use shared = try Shared[Holder].Create(Holder { Token: Plain(), Scalar: scalar, Value: take values }); use retained = shared.Retain(); return take retained; } export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let verified = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let actual =
            Helpers.admittedRelations builtins verified "Make"
            |> RelationDescriptor.relations

        Assert.Equal<BoundaryRelation list>(
            [ BackedBy({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 0; Path = [] } ]) ],
            actual
        )

    [<Theory; Trait("Category", "BorrowCore")>]
    [<InlineData(true); InlineData(false)>]
    member _.``changed local flow cycles and unknown sources stay unresolved``(cycle: bool) =
        let bound =
            Helpers.bind
                "module Main; func Probe(input: Span[i32]): Span[i32] { var value = input; return value; } export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let verified = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let functionId =
            (Hir.value verified).Bodies
            |> List.find (fun body -> body.Name = "Probe")
            |> _.FunctionId

        let body = MirLowering.lower builtins verified

        let function' =
            body.Functions |> List.find (fun body -> body.FunctionId = functionId)

        let local, stored =
            function'.Blocks
            |> List.collect _.Instructions
            |> List.pick (function
                | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) -> Some(local, value)
                | _ -> None)

        let loaded =
            { stored with
                Kind = MirLoadLocal local }

        let source =
            { loaded with
                Kind = MirLoadLocal(if cycle then local else LocalId.create 1000000) }

        let function' =
            { function' with
                Blocks =
                    function'.Blocks
                    |> List.map (fun block ->
                        { block with
                            Instructions =
                                block.Instructions
                                |> List.collect (function
                                    | (MirInitializeLocal(target, _) | MirStoreLocal(target, _)) when target = local ->
                                        [ MirStoreLocal(local, source)
                                          MirEvaluate
                                              { loaded with
                                                  Kind = MirPass(0, Change, false, None, loaded) } ]
                                    | instruction -> [ instruction ]) }) }

        let definitions =
            body.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let arrays =
            body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let actual =
            MirRelationInference.infer builtins definitions arrays (fun _ -> None) false function'

        Assert.Equal<BoundaryRelation list option>(None, actual)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``initialized OwnedArray is backed by its destination and its initializer (C1 F1)``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let verified source =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let scalar =
            verified
                "module Main; func Allocate(in storage: Allocator): OwnedArray[i32] fails AllocError { return try OwnedArray[i32].Create(1, |index| 42); } export func Main(): i32 { return 42; }"

        let scalarMir = MirLowering.lower builtins scalar

        let scalarFunctionId =
            (Hir.value scalar).Bodies
            |> List.find (fun body -> body.Name = "Allocate")
            |> _.FunctionId

        let allocation =
            scalarMir.Functions
            |> List.find (fun body -> body.FunctionId = scalarFunctionId)

        let allocationBlocks =
            allocation.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let materializationDiagnostics = ResizeArray<Diagnostic>()

        let materializedTypes, _, _ =
            MirMaterialization.materializeApplicationsWithWork
                ignore
                builtins
                materializationDiagnostics
                false
                scalarMir

        let allocationDefinitions =
            (scalarMir.Types @ materializedTypes)
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let calls: BorrowModel.BorrowCallFacts =
            { FunctionAt = BorrowModel.functionLookup (fun _ _ -> ()) Map.empty
              BodyAt = BorrowModel.functionLookup (fun _ _ -> ()) Map.empty
              Imports = Map.empty
              InterfaceMethods = Map.empty
              Definitions = allocationDefinitions
              CallableRelations = fun _ -> RelationDescriptor.independent
              SlotRelations = fun _ _ _ _ relations -> relations
              AllocationBacked = (fun _ -> false)
              CarriesBacking = (fun _ -> false)
              RelationsStated = (fun _ -> true) }

        let boundary: BorrowModel.BorrowBoundaryFacts =
            { Calls = calls
              StructureFor = MirFacts.functionStructures ()
              Constructors = Map.empty
              TypeApplications = Map.empty
              FixedArrays = Map.empty
              Conformances = MirFacts.conformanceIndex []
              CallReadings = BorrowModel.callReadings () }

        let affine: BorrowModel.AffineScope =
            { Initializers = Map.empty
              Ineligible = Set.empty
              Stores = Map.empty
              Resolution = BorrowPlaces.affineResolution Map.empty Map.empty (fun _ -> false) }

        let origins: BorrowModel.BorrowOriginFacts =
            { Boundary = boundary
              Blocks = allocationBlocks
              Initializers = Map.empty
              ImmutableLocals = Set.empty
              Affine = affine
              Snapshots = Map.empty
              SnapshotPoints = Map.empty
              ArgumentTemporaries = Map.empty
              Views = BorrowModel.BorrowViewDefinitions.empty }

        let initializedCreation =
            allocation.Blocks
            |> List.choose (fun block ->
                match block.Terminator with
                | Some(MirBoxCreate(_, ownerType, arguments, _, _, Some _))
                | Some(MirSystemBoxAllocate(_, ownerType, arguments, _, _, Some _)) ->
                    let result: MirValue =
                        { Kind = MirInvokeSuccess block.Id
                          Type = ownerType }

                    Some(BorrowCalls.initializerStorageBacking origins result, ownerType, arguments)
                | _ -> None)
            |> List.tryHead
            |> Option.defaultWith (fun () -> failwith "Allocate has no initialized owner terminator")

        match initializedCreation with
        | Some(signature, resultType, relations, descriptorArguments, isForeign), ownerType, arguments ->
            Assert.Equal(4, arguments.Length)
            Assert.Equal(4, signature.ParameterModes.Length)
            Assert.Equal(ownerType, resultType)
            Assert.Equal<MirValue list>(arguments, descriptorArguments)
            Assert.False(isForeign)

            Assert.Contains(
                // C1 soundness F1: the elements are the initializer's results, so the initializer
                // callable (parameter 3) backs the owner beside the storage destination (parameter 1).
                BackedBy(
                    { Root = ResultRoot; Path = [] },
                    [ { Root = ParameterRoot 1; Path = [] }; { Root = ParameterRoot 3; Path = [] } ]
                ),
                RelationDescriptor.relations relations
            )
        | None, _, _ -> failwith "initialized owner backing descriptor is missing"

        let scalarRelations = Helpers.admittedRelations builtins scalar "Allocate"
        let result = { Root = ResultRoot; Path = [] }
        let storage = { Root = ParameterRoot 0; Path = [] }

        Assert.Contains(BackedBy(result, [ storage ]), RelationDescriptor.relations scalarRelations)

        let payload =
            verified
                "module Main; func Make(bytes: Span[u8], in storage: Allocator): OwnedArray[Span[u8]] fails AllocError { return try OwnedArray[Span[u8]].Create(1, |index| bytes); } export func Main(): i32 { return 42; }"

        let payloadRelations =
            Helpers.admittedRelations builtins payload "Make"
            |> RelationDescriptor.relations

        Assert.Contains(
            BackedBy(result, [ { Root = ParameterRoot 0; Path = [] }; { Root = ParameterRoot 1; Path = [] } ]),
            payloadRelations
        )

        Assert.Contains(
            payloadRelations,
            function
            | BackedBy(({ Root = ResultRoot } as target), sources)
            | SharedBorrow(({ Root = ResultRoot } as target), sources)
            | ExclusiveBorrow(({ Root = ResultRoot } as target), sources) ->
                target = result && List.contains { Root = ParameterRoot 0; Path = [] } sources
            | _ -> false
        )

    // MIR flow facts compute reachability and dominators over dense bitsets. They must equal
    // the Map-of-Sets fixed point they replaced, on control-flow graphs with self loops,
    // unreachable predecessors, unreachable cycles and edges to missing blocks.
    [<Fact; Trait("Category", "MIR")>]
    member _.``flow facts equal the reference dominator fixed point on hostile control flow``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let template =
            Helpers.codegenReadySource "module Main; export func Main(): i32 { return 42; }"
            |> Pipeline.value
            |> _.Functions
            |> List.head

        let condition =
            { Kind = MirBooleanConstant true
              Type = builtins.Bool }

        // The replaced algorithm, kept here as the oracle.
        let reference (predecessors: Map<BlockId, Set<BlockId>>) entryBlock (blockIds: Set<BlockId>) =
            let mutable reachableBlocks = Set.singleton entryBlock
            let mutable reachabilityChanged = true

            while reachabilityChanged do
                let next =
                    blockIds
                    |> Seq.fold
                        (fun reachable block ->
                            let incoming = Map.tryFind block predecessors |> Option.defaultValue Set.empty

                            if not (Set.intersect incoming reachableBlocks |> Set.isEmpty) then
                                Set.add block reachable
                            else
                                reachable)
                        reachableBlocks

                reachabilityChanged <- next <> reachableBlocks
                reachableBlocks <- next

            let mutable dominators =
                blockIds
                |> Seq.map (fun block ->
                    block,
                    if block = entryBlock then Set.singleton entryBlock
                    elif reachableBlocks.Contains block then reachableBlocks
                    else Set.empty)
                |> Map.ofSeq

            let mutable dominatorsChanged = true

            while dominatorsChanged do
                let next =
                    blockIds
                    |> Seq.map (fun block ->
                        if block = entryBlock then
                            block, Set.singleton entryBlock
                        elif not (reachableBlocks.Contains block) then
                            block, Set.empty
                        else
                            let incoming = Map.tryFind block predecessors |> Option.defaultValue Set.empty

                            let shared =
                                match incoming |> Set.toList with
                                | [] -> Set.empty
                                | first :: rest ->
                                    rest
                                    |> List.fold
                                        (fun shared predecessor -> Set.intersect shared dominators[predecessor])
                                        dominators[first]

                            block, Set.add block shared)
                    |> Map.ofSeq

                dominatorsChanged <- next <> dominators
                dominators <- next

            reachableBlocks, dominators

        let random = Random 20260926
        let mutable graphs = 0

        for size in [ 1; 2; 3; 5; 8; 13; 21; 34; 70; 130 ] do
            for _ in 1..12 do
                // Block ids are shuffled so Set order differs from list order; the entry is
                // the first listed block, as in real functions.
                let ids =
                    [ 0 .. size - 1 ]
                    |> List.sortBy (fun _ -> random.Next())
                    |> List.map (fun value -> BlockId.create (value * 7 + 3))

                let target () =
                    // One edge in twenty names a block that does not exist.
                    if random.Next 20 = 0 then
                        BlockId.create (100000 + random.Next 5)
                    else
                        ids[random.Next size]

                let blocks =
                    ids
                    |> List.map (fun id ->
                        let terminator =
                            match random.Next 4 with
                            | 0 -> None
                            | 1 -> Some(MirGoto(target ()))
                            | _ -> Some(MirBranch(condition, target (), target ()))

                        { Id = id
                          Instructions = []
                          Terminator = terminator })

                let facts =
                    ((MirFacts.functionStructures ()) { template with Blocks = blocks }).Cfg.Flow.Value

                let expectedReachable, expectedDominators =
                    reference facts.Predecessors facts.EntryBlock facts.BlockIds

                Assert.Equal(ids.Head, facts.EntryBlock)
                Assert.Equal<Set<BlockId>>(Set.ofList ids, facts.BlockIds)
                Assert.Equal<Set<BlockId>>(expectedReachable, facts.ReachableBlocks)

                for target in ids do
                    for source in ids do
                        Assert.Equal(expectedDominators[target].Contains source, facts.Dominates source target)

                    Assert.False(facts.Dominates (BlockId.create -1) target)
                    Assert.False(facts.Dominates target (BlockId.create -1))

                graphs <- graphs + 1

        Assert.Equal(120, graphs)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``relation presentation source lists normalize order duplicates and one element``() =
        let context = Helpers.semanticContext ()
        Helpers.builtins context |> ignore

        let interface' =
            Helpers.parse
                "module Main; interface Lens { func Ordered(self, other: Self): Self [relation result = .SharedFrom(self, other)]; func Reordered(self, other: Self): Self [relation result = .SharedFrom(other, self, other)]; func Single(change self, change other: Self): Self [relation result = .ExclusiveFrom(self)]; func Either(change self, change other: Self): Self [relation result = .ExclusiveFrom(other, self)]; func SharedChange(self, other: Self): Self [relation result = .SharedUntilChange(self, other)]; func ExclusiveChange(change self, change other: Self): Self [relation result = .ExclusiveUntilChange(self, other)]; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Helpers.get
            |> _.Interfaces
            |> List.exactlyOne

        let relations name =
            interface'.Methods |> List.find (_.Name >> (=) name) |> _.Relations

        let result = { Root = ResultRoot; Path = [] }
        let receiver = { Root = ReceiverRoot; Path = [] }
        let other = { Root = ParameterRoot 0; Path = [] }
        let both = [ receiver; other ]

        let exact values =
            RelationDescriptor.create values |> Helpers.get

        Assert.Equal(relations "Ordered", relations "Reordered")
        Assert.Equal(exact [ SharedBorrow(result, both); BackedBy(result, both) ], relations "Ordered")

        Assert.Equal(
            exact [ ExclusiveBorrow(result, [ receiver ]); BackedBy(result, [ receiver ]) ],
            relations "Single"
        )

        Assert.Equal(exact [ ExclusiveBorrow(result, both); BackedBy(result, both) ], relations "Either")

        Assert.Equal(
            exact
                [ SharedBorrow(result, both)
                  BackedBy(result, both)
                  InvalidatedBy(result, NextChange receiver)
                  InvalidatedBy(result, NextChange other) ],
            relations "SharedChange"
        )

        Assert.Equal(
            exact
                [ ExclusiveBorrow(result, both)
                  BackedBy(result, both)
                  InvalidatedBy(result, NextChange receiver)
                  InvalidatedBy(result, NextChange other) ],
            relations "ExclusiveChange"
        )

        // A one-element list keeps the single-source row, so existing .bki identities hold.
        Assert.Equal("exclusive|o|r", ProjectionCodec.relationAtom (ExclusiveBorrow(result, [ receiver ])))

        Assert.Equal(
            "exclusive|o|r,p0",
            ProjectionCodec.relationAtom (
                exact [ ExclusiveBorrow(result, [ other; receiver; other ]) ]
                |> RelationDescriptor.relations
                |> List.exactlyOne
            )
        )

    [<Theory; Trait("Category", "BorrowCore")>]
    [<InlineData("module Main; interface Bad { func Read(change self, other: Self): Self [relation result = .ExclusiveFrom(self, other)]; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Bad { func Read(self, take other: Self): Self [relation result = .SharedFrom(self, other)]; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Bad { func Read(self, other: Self): Self [relation result = .RetainedBy(self, other)]; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Bad { func Read(change self, change other: Self): Self [relation result = .ExclusiveFrom(self), relation result = .ExclusiveFrom(other)]; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Bad { func Read(self, other: Self): Self [relation result = .SharedFrom(self, missing)]; } export func Main(): i32 { return 42; }")>]
    member _.``relation source lists reject lending authority gaps owner lists and split exclusive facts``
        (source: string)
        =
        let context = Helpers.semanticContext ()
        Helpers.builtins context |> ignore

        source
        |> Helpers.parse
        |> Binding.bindModule context
        |> Result.isError
        |> Assert.True

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``source list refinement admits fewer sources and weaker authority only``() =
        let result = { Root = ResultRoot; Path = [] }
        let left = { Root = ParameterRoot 0; Path = [] }
        let right = { Root = ParameterRoot 1; Path = [] }

        let exact values =
            RelationDescriptor.create values |> Helpers.get

        let shared sources =
            exact [ SharedBorrow(result, sources); BackedBy(result, sources) ]

        let exclusive sources =
            exact [ ExclusiveBorrow(result, sources); BackedBy(result, sources) ]

        let untilChange borrow sources =
            exact (
                [ borrow sources; BackedBy(result, sources) ]
                @ (sources |> List.map (fun source -> InvalidatedBy(result, NextChange source)))
            )

        let sharedUntil = untilChange (fun sources -> SharedBorrow(result, sources))

        // The first descriptor is the required contract; the second is supplied.
        Assert.True(
            RelationDescriptor.refines lookSignature noView readOnly (exclusive [ left; right ]) (exclusive [ left ])
        )

        Assert.False(
            RelationDescriptor.refines lookSignature noView readOnly (exclusive [ left ]) (exclusive [ left; right ])
        )

        Assert.True(
            RelationDescriptor.refines lookSignature noView readOnly (shared [ left; right ]) (shared [ right ])
        )

        Assert.False(
            RelationDescriptor.refines lookSignature noView readOnly (shared [ right ]) (shared [ left; right ])
        )

        Assert.True(
            RelationDescriptor.refines lookSignature noView readOnly (exclusive [ left; right ]) (shared [ left ])
        )

        Assert.False(
            RelationDescriptor.refines lookSignature noView readOnly (shared [ left ]) (exclusive [ left; right ])
        )

        Assert.True(
            RelationDescriptor.refines
                lookSignature
                noView
                readOnly
                (sharedUntil [ left; right ])
                (sharedUntil [ left ])
        )

        Assert.False(
            RelationDescriptor.refines
                lookSignature
                noView
                readOnly
                (sharedUntil [ left ])
                (sharedUntil [ left; right ])
        )
        // A supplied borrow of a listed source keeps that source's invalidation, so
        // stable and lending contracts stay distinct in conformance refinement. A callable
        // type's invalidation is an upper bound (FN3 stage 2, class A): its callers drop the
        // result at the next change though the supplied value is stable.
        Assert.False(
            RelationDescriptor.refinesConformance
                lookSignature
                noView
                readOnly
                (sharedUntil [ left; right ])
                (shared [ left ])
        )

        Assert.True(
            RelationDescriptor.refines lookSignature noView readOnly (sharedUntil [ left; right ]) (shared [ left ])
        )

        // The Iterator item descriptors are receiver contracts, refined only by conformance
        // (a callable type has no receiver), where a missing invalidation is a permission
        // (BorrowAccesses.stableReceiver): a stable item never meets a lending slot.
        Assert.False(
            RelationDescriptor.refinesConformance
                lookSignature
                noView
                readOnly
                RelationDescriptor.sharedLend
                RelationDescriptor.stableShared
        )

        // Separate exclusive atoms over one place are conjunctive and conflict.
        match RelationDescriptor.create [ ExclusiveBorrow(result, [ left ]); ExclusiveBorrow(result, [ right ]) ] with
        | Error errors -> Assert.Contains(ConflictingBoundaryBorrow result, errors)
        | Ok _ -> failwith "split exclusive facts must not read as alternatives"

        match RelationDescriptor.create [ ExclusiveBorrow(result, []) ] with
        | Error errors -> Assert.Contains(EmptyBoundarySources result, errors)
        | Ok _ -> failwith "an empty exclusive source list is not a borrow"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``callable refinement is an upper bound while conformance refinement keeps the fact count``() =
        // FN3 stage 2, class A (BP-R114) on raw descriptors: the first descriptor is required.
        let result = { Root = ResultRoot; Path = [] }
        let resultA = { result with Path = [ "A" ] }
        let resultB = { result with Path = [ "B" ] }
        let left = { Root = ParameterRoot 0; Path = [] }
        let right = { Root = ParameterRoot 1; Path = [] }

        let create relations =
            RelationDescriptor.create relations |> Helpers.get

        let required =
            create
                [ SharedBorrow(resultA, [ left ])
                  BackedBy(resultA, [ left ])
                  SharedBorrow(resultB, [ right ])
                  BackedBy(resultB, [ right ]) ]

        // Rule 1: fewer supplied atoms, each covered by a required one.
        let fewer = create [ SharedBorrow(resultA, [ left ]); BackedBy(resultA, [ left ]) ]

        Assert.True(RelationDescriptor.refines lookSignature noView readOnly required fewer)
        Assert.False(RelationDescriptor.refinesConformance lookSignature noView readOnly required fewer)

        // A supplied atom outside every required one is still refused.
        let outside =
            create [ SharedBorrow(resultA, [ right ]); BackedBy(resultA, [ right ]) ]

        Assert.False(RelationDescriptor.refines lookSignature noView readOnly required outside)

        // Rule 2: a supplied Owned refines a covering upper-bound requirement; an Owned no
        // required atom covers stays refused.
        Assert.True(RelationDescriptor.refines lookSignature noView readOnly required (create [ Owned resultB ]))

        Assert.False(
            RelationDescriptor.refinesConformance lookSignature noView readOnly required (create [ Owned resultB ])
        )

        Assert.False(
            RelationDescriptor.refines
                lookSignature
                noView
                readOnly
                (create [ SharedBorrow(resultA, [ left ]); BackedBy(resultA, [ left ]) ])
                (create [ Owned resultB ])
        )

        // Rule 3: required guarantees (Disjoint, Owned) must be met by a supplied atom.
        let guarded =
            create [ Owned resultB; SharedBorrow(resultA, [ left ]); BackedBy(resultA, [ left ]) ]

        Assert.False(RelationDescriptor.refines lookSignature noView readOnly guarded fewer)
        Assert.True(RelationDescriptor.refines lookSignature noView readOnly guarded (create [ Owned resultB ]))

        let disjoint = create [ Disjoint(left, right) ]
        Assert.False(RelationDescriptor.refines lookSignature noView readOnly disjoint RelationDescriptor.independent)
        Assert.True(RelationDescriptor.refines lookSignature noView readOnly disjoint disjoint)

        // NoSuspendWhileLive restricts callers: in the callable mode a supplied atom lies on
        // or under a required one; the conformance mode keeps its direction.
        let noSuspend place = create [ NoSuspendWhileLive place ]

        Assert.True(RelationDescriptor.refines lookSignature noView readOnly (noSuspend result) (noSuspend resultA))
        Assert.False(RelationDescriptor.refines lookSignature noView readOnly (noSuspend resultA) (noSuspend result))

        Assert.True(
            RelationDescriptor.refinesConformance lookSignature noView readOnly (noSuspend resultA) (noSuspend result)
        )

        // The writability key goes with every cross-kind match (class B): a supplied exclusive
        // borrow never meets a shared requirement of a writable place, even with fewer atoms.
        let exclusiveA =
            create [ ExclusiveBorrow(resultA, [ left ]); BackedBy(resultA, [ left ]) ]

        Assert.True(RelationDescriptor.refines lookSignature noView readOnly required exclusiveA)
        Assert.False(RelationDescriptor.refines lookSignature noView (fun _ -> true) required exclusiveA)

        // Rule 2 carries the same key: a supplied Owned meets a required shared atom of a
        // writable place only through its exclusive partner.
        let sharedOnly = create [ SharedBorrow(resultA, [ left ]) ]
        Assert.True(RelationDescriptor.refines lookSignature noView readOnly sharedOnly (create [ Owned resultA ]))

        Assert.False(
            RelationDescriptor.refines lookSignature noView (fun _ -> true) sharedOnly (create [ Owned resultA ])
        )

        let pair =
            create [ SharedBorrow(resultA, [ left ]); ExclusiveBorrow(resultA, [ right ]) ]

        Assert.True(RelationDescriptor.refines lookSignature noView (fun _ -> true) pair (create [ Owned resultA ]))

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``mixed authority pair is canonical only on one place with non overlapping sources and refines kind for kind``
        ()
        =
        // FN3 stage 2, class B (BP-R114): obligations 1 and 3 on raw descriptors.
        let result = { Root = ResultRoot; Path = [] }
        let resultB = { result with Path = [ "B" ] }
        let token = { Root = ParameterRoot 0; Path = [] }
        let source = { Root = ParameterRoot 1; Path = [] }
        let sourceX = { source with Path = [ "X" ] }
        let writable (_: BoundaryPlace) = true

        let backed relations sources =
            relations @ [ BackedBy(result, sources) ]

        // Obligation 1: the pair is admitted on one exact place with non-overlapping sources.
        let pair =
            RelationDescriptor.create (
                backed [ SharedBorrow(result, [ token ]); ExclusiveBorrow(result, [ source ]) ] [ token; source ]
            )
            |> Helpers.get

        let conflicts relations =
            match RelationDescriptor.create relations with
            | Error errors ->
                Assert.True(
                    errors
                    |> List.exists (function
                        | ConflictingBoundaryBorrow _ -> true
                        | _ -> false),
                    $"%A{relations} must conflict: %A{errors}"
                )
            | Ok _ -> failwith $"%A{relations} is not a canonical mixed-authority pair"

        // A shared source on, under or above an exclusive source; a shared atom on another
        // overlapping place; a second exclusive atom beside the pair.
        conflicts (backed [ SharedBorrow(result, [ source ]); ExclusiveBorrow(result, [ source ]) ] [ source ])
        conflicts (backed [ SharedBorrow(result, [ sourceX ]); ExclusiveBorrow(result, [ source ]) ] [ source ])
        conflicts (backed [ SharedBorrow(result, [ source ]); ExclusiveBorrow(result, [ sourceX ]) ] [ source ])
        conflicts (backed [ SharedBorrow(resultB, [ token ]); ExclusiveBorrow(result, [ source ]) ] [ token; source ])

        conflicts (
            backed
                [ SharedBorrow(result, [ token ])
                  ExclusiveBorrow(result, [ source ])
                  ExclusiveBorrow(result, [ sourceX ]) ]
                [ token; source ]
        )

        // Obligation 3: the swapped pair (t exclusive, s shared) never refines the pair, in
        // either refinement mode, whether writability comes from the result type or only
        // from the required exclusive partner.
        let swapped =
            RelationDescriptor.create (
                backed [ ExclusiveBorrow(result, [ token ]); SharedBorrow(result, [ source ]) ] [ token; source ]
            )
            |> Helpers.get

        for writability in [ readOnly; writable ] do
            Assert.True(RelationDescriptor.refines lookSignature noView writability pair pair)
            Assert.True(RelationDescriptor.refinesConformance lookSignature noView writability pair pair)
            Assert.False(RelationDescriptor.refines lookSignature noView writability pair swapped)
            Assert.False(RelationDescriptor.refinesConformance lookSignature noView writability pair swapped)
            Assert.False(RelationDescriptor.refines lookSignature noView writability swapped pair)

        // A supplied exclusive borrow meets a shared requirement only on a read-only place,
        // including a supplied borrow of a descendant of a writable required place.
        let sharedTokens =
            RelationDescriptor.create (backed [ SharedBorrow(result, [ token ]) ] [ token ])
            |> Helpers.get

        let exclusiveToken =
            RelationDescriptor.create (backed [ ExclusiveBorrow(result, [ token ]) ] [ token ])
            |> Helpers.get

        let exclusiveTokenB =
            RelationDescriptor.create [ ExclusiveBorrow(resultB, [ token ]); BackedBy(resultB, [ token ]) ]
            |> Helpers.get

        Assert.True(RelationDescriptor.refines lookSignature noView readOnly sharedTokens exclusiveToken)
        Assert.False(RelationDescriptor.refines lookSignature noView writable sharedTokens exclusiveToken)
        Assert.False(RelationDescriptor.refinesConformance lookSignature noView writable sharedTokens exclusiveToken)
        Assert.False(RelationDescriptor.refines lookSignature noView writable sharedTokens exclusiveTokenB)
        // The reverse arm stays: a supplied shared borrow refines an exclusive requirement.
        Assert.True(RelationDescriptor.refines lookSignature noView writable exclusiveToken sharedTokens)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``borrowed paths walk each type once and keep recursive cuts per path``() =
        // A diamond: "D{n}" holds two "D{n-1}" fields over a field-less leaf, so it has
        // 2^n field paths but n + 1 types.
        let shapeCalls = ref 0

        let diamond (name: string) =
            shapeCalls.Value <- shapeCalls.Value + 1

            match name with
            | "D0" -> NoBorrow
            | _ ->
                let child = $"D{int (name.Substring 1) - 1}"
                BorrowPaths [ [ "left" ], child; [ "right" ], child ]

        // Depth 20 keeps a per-path walk a fast failure (2^21 shape calls), not a hang.
        Assert.Equal<((string list * bool) list) option>(Some [], BodylessReading.borrowedPaths diamond "D20")
        Assert.Equal(21, shapeCalls.Value)

        // The same diamond with a writable leaf keeps every path, in field order.
        let viewDiamond (name: string) =
            match name with
            | "D0" -> WritableBorrow
            | _ ->
                let child = $"D{int (name.Substring 1) - 1}"
                BorrowPaths [ [ "left" ], child; [ "right" ], child ]

        Assert.Equal<((string list * bool) list) option>(
            Some
                [ [ "left"; "left" ], true
                  [ "left"; "right" ], true
                  [ "right"; "left" ], true
                  [ "right"; "right" ], true ],
            BodylessReading.borrowedPaths viewDiamond "D2"
        )

        // Mutually recursive "A" and "B" are cut where each re-enters the walk's stack,
        // so the paths under "x" and "y" differ although both reach both types; a type
        // with an unknown borrow is unknown wherever it is reached.
        let mutual name =
            match name with
            | "Root" -> BorrowPaths [ [ "x" ], "A"; [ "y" ], "B" ]
            | "A" -> BorrowPaths [ [ "b" ], "B"; [ "v" ], "Span" ]
            | "B" -> BorrowPaths [ [ "a" ], "A"; [ "w" ], "MutableSpan" ]
            | "Span" -> ReadOnlyBorrow
            | "MutableSpan" -> WritableBorrow
            | "Unknown" -> BorrowPaths [ [ "first" ], "Span"; [ "item" ], "T" ]
            | "Twice" -> BorrowPaths [ [ "one" ], "Unknown"; [ "two" ], "Unknown" ]
            | "T" -> UnknownBorrow
            | _ -> NoBorrow

        Assert.Equal<((string list * bool) list) option>(
            Some
                [ [ "x"; "b"; "w" ], true
                  [ "x"; "v" ], false
                  [ "y"; "a"; "v" ], false
                  [ "y"; "w" ], true ],
            BodylessReading.borrowedPaths mutual "Root"
        )

        Assert.Equal<((string list * bool) list) option>(None, BodylessReading.borrowedPaths mutual "Twice")

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``bodyless empty and unknown diamonds share completed observations``() =
        for leaf in [ NoBorrow; UnknownBorrow ] do
            let mutable visits = 0

            let shape depth =
                visits <- visits + 1
                Assert.True(visits <= 60, "a 28-level diamond must not enumerate its unfolded paths")

                if depth = 0 then
                    leaf
                else
                    BorrowPaths [ [ "left" ], depth - 1; [ "right" ], depth - 1 ]

            let expected = if leaf = NoBorrow then Some [] else None

            Assert.Equal<((string list * bool) list) option>(expected, BodylessReading.borrowedPaths shape 28)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``bodyless walks resolve each type once per walk and start fresh per walk``() =
        for answer, expected in
            [ NoBorrow, Some []
              UnknownBorrow, None
              ReadOnlyBorrow, Some [ [ "first" ], false; [ "second" ], false ] ] do
            let mutable visits = 0

            let shape name =
                if name = "root" then
                    BorrowPaths [ [ "first" ], "child"; [ "second" ], "child" ]
                else
                    visits <- visits + 1
                    answer

            Assert.Equal<((string list * bool) list) option>(expected, BodylessReading.borrowedPaths shape "root")
            Assert.Equal(1, visits)

            // A later walk resolves again: the memo lives only as long as one walk.
            Assert.Equal<((string list * bool) list) option>(expected, BodylessReading.borrowedPaths shape "root")
            Assert.Equal(2, visits)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``bodyless path observations never cache ancestor cycle cutoffs``() =
        let shape name =
            match name with
            | "root" -> BorrowPaths [ [ "first" ], "A"; [ "second" ], "B" ]
            | "A" -> BorrowPaths [ [ "toB" ], "B"; [ "leaf" ], "borrow" ]
            | "B" -> BorrowPaths [ [ "toA" ], "A" ]
            | "borrow" -> ReadOnlyBorrow
            | _ -> NoBorrow

        Assert.Equal<((string list * bool) list) option>(
            Some [ [ "first"; "leaf" ], false; [ "second"; "toA"; "leaf" ], false ],
            BodylessReading.borrowedPaths shape "root"
        )

        Assert.Equal<((string list * bool) list) option>(
            Some [ [ "leaf" ], false ],
            BodylessReading.borrowedPaths shape "A"
        )

        Assert.Equal<((string list * bool) list) option>(
            Some [ [ "toA"; "leaf" ], false ],
            BodylessReading.borrowedPaths shape "B"
        )

    // CALLABLE-IDENTITY-EL1-001: the field types are interned while S is still being
    // completed (a spelling key for the implied one); reconciliation at S's outermost
    // completion merges the two spellings into one identity in either declaration order,
    // and every structural parent follows the merge.
    [<Theory; InlineData(false); InlineData(true); Trait("Category", "BorrowCore")>]
    member _.``callable identity completion merges recursive readings and every structural parent``(reverse: bool) =
        let implied = "Implied: func(s: S): Span[u8];"

        let explicit =
            "Explicit: func(s: S): Span[u8] [relation result = .SharedFrom(self, s)];"

        let pair =
            "Pairs: [(func(s: S): Span[u8], i32); 2]; Stated: [(func(s: S): Span[u8] [relation result = .SharedFrom(self, s)], i32); 2];"

        let fields = if reverse then explicit + implied else implied + explicit
        let source = "module Main; struct S { " + fields + pair + " Payload: Span[u8]; }"

        let module' =
            source
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())
            |> Helpers.get

        let owner = module'.Types |> List.find (fun value -> value.Name = "S")

        let field name =
            owner.Fields |> List.find (fun value -> value.Name = name)

        Assert.Equal((field "Implied").Type, (field "Explicit").Type)
        Assert.Equal((field "Pairs").Type, (field "Stated").Type)

        let contract =
            module'.Types
            |> List.pick (fun value ->
                match value.Kind with
                | CallableType contract when value.TypeId = (field "Implied").Type -> Some contract
                | _ -> None)

        let result = { Root = ResultRoot; Path = [] }

        let sources =
            [ { Root = EnvironmentRoot; Path = [] }; { Root = ParameterRoot 0; Path = [] } ]

        Assert.Contains(SharedBorrow(result, sources), RelationDescriptor.relations contract.Relations)

        Assert.Single(
            module'.Types
            |> List.filter (fun value ->
                match value.Kind with
                | CallableType _ -> true
                | _ -> false)
        )
        |> ignore

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``callable identity completion preserves distinct backing and undetermined readings``() =
        let module' =
            "module Main; type Get = func take(a: Span[u8], b: Span[u8]): Span[u8] [borrows(result, a)];"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())
            |> Helpers.get

        let original =
            module'.Types
            |> List.pick (fun value ->
                match value.Kind with
                | CallableType value -> Some value
                | _ -> None)

        let catalog =
            SemanticTypeCatalog.create module'.Types module'.FixedArrays module'.TypeConstructors

        for application in module'.TypeApplications do
            SemanticTypeCatalog.registerApplicationAlias
                catalog
                { TypeId = application.TypeId
                  TemplateTypeId = application.TemplateTypeId
                  Arguments = application.Arguments }

        let result = { Root = ResultRoot; Path = [] }

        let a, b =
            { Root = ParameterRoot 0; Path = [] }, { Root = ParameterRoot 1; Path = [] }

        let wider =
            { original with
                Relations =
                    RelationDescriptor.create [ SharedBorrow(result, [ a ]); BackedBy(result, [ a; b ]) ]
                    |> Helpers.get }

        let wide, context =
            SemanticTypeCatalog.requestCallable catalog module'.Context wider

        let generic, context = SemanticContext.addType context

        SemanticTypeCatalog.registerParameter
            catalog
            { TypeId = generic
              Name = "T"
              Kind = ConcreteTypeKind }

        let unknown =
            { original with
                ParameterTypes = [ generic; generic ]
                Relations = RelationDescriptor.create [] |> Helpers.get }

        let unknownId, _ = SemanticTypeCatalog.requestCallable catalog context unknown

        let maps =
            SemanticTypeCatalog.completeIdentities catalog (SemanticContext.builtins context) ignore

        let originalId =
            module'.Types
            |> List.find (fun value -> value.Kind = CallableType original)
            |> _.TypeId

        Assert.NotEqual(SemanticIdentity.typeId maps originalId, SemanticIdentity.typeId maps wide)
        Assert.Equal(Some unknown, SemanticTypeCatalog.tryCallable catalog unknownId)
        Assert.Equal(Some wider, SemanticTypeCatalog.tryCallable catalog wide)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``callable identity completion stores a singleton reading without changing its ID``() =
        let module' =
            "module Main; type Get = func(s: Span[u8]): Span[u8];"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())
            |> Helpers.get

        let catalog =
            SemanticTypeCatalog.create module'.Types module'.FixedArrays module'.TypeConstructors

        for application in module'.TypeApplications do
            SemanticTypeCatalog.registerApplicationAlias
                catalog
                { TypeId = application.TypeId
                  TemplateTypeId = application.TemplateTypeId
                  Arguments = application.Arguments }

        let definition =
            module'.Types
            |> List.find (fun value ->
                match value.Kind with
                | CallableType _ -> true
                | _ -> false)

        let maps =
            SemanticTypeCatalog.completeIdentities catalog (SemanticContext.builtins module'.Context) ignore

        Assert.Empty maps.Types
        let completed = SemanticIdentity.definition maps definition

        let contract =
            match completed.Kind with
            | CallableType value -> value
            | _ -> failwith "callable expected"

        let result = { Root = ResultRoot; Path = [] }

        let sources =
            [ { Root = EnvironmentRoot; Path = [] }; { Root = ParameterRoot 0; Path = [] } ]

        let expected =
            RelationDescriptor.create [ SharedBorrow(result, sources); BackedBy(result, sources) ]
            |> Helpers.get

        Assert.Equal(expected, contract.Relations)
        Assert.Equal(Some contract, SemanticTypeCatalog.tryCallable catalog definition.TypeId)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``callable identity completion leaves a missing reading distinct from a stated source``() =
        let module' =
            "module Main; type Missing = func change(change s: MutableSpan[u8]): MutableSpan[u8]; type Stated = func change(change s: MutableSpan[u8]): MutableSpan[u8] [relation result = .ExclusiveFrom(s)];"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())
            |> Helpers.get

        let catalog =
            SemanticTypeCatalog.create module'.Types module'.FixedArrays module'.TypeConstructors

        for application in module'.TypeApplications do
            SemanticTypeCatalog.registerApplicationAlias
                catalog
                { TypeId = application.TypeId
                  TemplateTypeId = application.TemplateTypeId
                  Arguments = application.Arguments }

        let maps =
            SemanticTypeCatalog.completeIdentities catalog (SemanticContext.builtins module'.Context) ignore

        Assert.Empty maps.Types
        Assert.Equal(2, SemanticTypeCatalog.knownCallables catalog |> Seq.length)

        for definition in module'.Types do
            match definition.Kind with
            | CallableType contract ->
                Assert.Equal(Some contract, SemanticTypeCatalog.tryCallable catalog definition.TypeId)
            | _ -> ()

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``bodyless default reading follows EL1 per borrowed result path``() =
        let result path = { Root = ResultRoot; Path = path }
        let a = { Root = ParameterRoot 0; Path = [] }
        let b = { Root = ParameterRoot 1; Path = [] }
        let environment = { Root = EnvironmentRoot; Path = [] }

        // "Pair" is { w: MutableSpan[u8], r: Span[u8] }; "Nested" holds a Pair and a Span.
        let shape name =
            match name with
            | "Span" -> ReadOnlyBorrow
            | "MutableSpan" -> WritableBorrow
            | "T" -> UnknownBorrow
            | "Pair" -> BorrowPaths [ [ "w" ], "MutableSpan"; [ "r" ], "Span"; [ "count" ], "usize" ]
            | "Nested" -> BorrowPaths [ [ "pair" ], "Pair"; [ "tail" ], "Span" ]
            | "Loop" -> BorrowPaths [ [ "next" ], "Loop"; [ "view" ], "Span" ]
            | "Holder" -> BorrowPaths [ [ "item" ], "T"; [ "view" ], "Span" ]
            | _ -> NoBorrow

        let source place authority =
            { Place = place; Authority = authority }

        let read sources stated typeName =
            BodylessReading.read shape (Some sources) stated typeName

        let adds relations = ReadingAdds relations

        // Rule 1: one sound source is implied.
        Assert.Equal(
            adds [ SharedBorrow(result [], [ a ]); BackedBy(result [], [ a ]) ],
            read [ source a SharedSource ] [] "Span"
        )

        Assert.Equal(
            adds [ ExclusiveBorrow(result [], [ a ]); BackedBy(result [], [ a ]) ],
            read [ source a ExclusiveSource; source b SharedSource ] [] "MutableSpan"
        )

        // Rule 2 (EL1a): a read-only path with a mixed Change and Look pair is shared from both.
        Assert.Equal(
            adds [ SharedBorrow(result [], [ a; b ]); BackedBy(result [], [ a; b ]) ],
            read [ source a ExclusiveSource; source b SharedSource ] [] "Span"
        )

        // Composite: w is exclusive from a, r is shared from a or b.
        Assert.Equal(
            adds
                [ ExclusiveBorrow(result [ "w" ], [ a ])
                  BackedBy(result [ "w" ], [ a ])
                  SharedBorrow(result [ "r" ], [ a; b ])
                  BackedBy(result [ "r" ], [ a; b ]) ],
            read [ source a ExclusiveSource; source b SharedSource ] [] "Pair"
        )

        Assert.Equal<((string list * bool) list) option>(
            Some [ [ "pair"; "w" ], true; [ "pair"; "r" ], false; [ "tail" ], false ],
            BodylessReading.borrowedPaths shape "Nested"
        )

        Assert.Equal<((string list * bool) list) option>(
            Some [ [ "view" ], false ],
            BodylessReading.borrowedPaths shape "Loop"
        )

        // A generic parameter's borrows are not known before substitution.
        Assert.Equal(ReadingUndetermined, read [ source a SharedSource ] [] "Holder")
        Assert.Equal(ReadingUndetermined, BodylessReading.read shape None [] "Span")
        Assert.Equal(adds [], read [ source a SharedSource ] [] "usize")

        // Rule 3: a writable path with two exclusive-capable sources needs an annotation,
        // including a Change invocation's environment and a Look write token.
        let ambiguous = AmbiguousExclusiveSources(result [], [ environment; a ])

        Assert.Equal(
            ReadingMissing([ ambiguous ], []),
            read [ source environment ExclusiveSource; source a ExclusiveSource ] [] "MutableSpan"
        )

        Assert.Equal(
            ReadingMissing(
                [ AmbiguousExclusiveSources(result [ "w" ], [ a; b ]) ],
                [ SharedBorrow(result [ "r" ], [ a; b ]); BackedBy(result [ "r" ], [ a; b ]) ]
            ),
            read [ source a ExclusiveSource; source b WriteTokenSource ] [] "Pair"
        )

        // A lone Look token backs a writable path exclusively (OD2b referent authority).
        Assert.Equal(
            adds [ ExclusiveBorrow(result [], [ b ]); BackedBy(result [], [ b ]) ],
            read [ source b WriteTokenSource; source a SharedSource ] [] "MutableSpan"
        )

        // No exclusive-capable source: a Look, non-token source never backs a writable path.
        Assert.Equal(
            ReadingMissing([ NoBackingSource(result [], true) ], []),
            read [ source a SharedSource ] [] "MutableSpan"
        )

        Assert.Equal(ReadingMissing([ NoBackingSource(result [], false) ], []), read [] [] "Span")

        // Stated facts keep their paths; only undescribed paths are read.
        Assert.Equal(
            adds [ SharedBorrow(result [ "r" ], [ a; b ]); BackedBy(result [ "r" ], [ a; b ]) ],
            read
                [ source a ExclusiveSource; source b ExclusiveSource ]
                [ ExclusiveBorrow(result [ "w" ], [ b ]) ]
                "Pair"
        )

        // A caller that must apply a contract without a reading loans conservatively.
        Assert.Equal<BoundaryRelation list>(
            [ ExclusiveBorrow(result [], [ environment; a ])
              BackedBy(result [], [ environment; a ]) ],
            BodylessReading.conservative [ source environment ExclusiveSource; source a ExclusiveSource ] ambiguous
        )

        let place (value: BoundaryPlace) =
            match value.Root with
            | ParameterRoot 0 -> "left"
            | ParameterRoot 1 -> "right"
            | _ -> "result"

        Assert.Equal<string list>(
            [ "[relation result = .ExclusiveFrom(left)]"
              "[relation result = .ExclusiveFrom(right)]"
              "[relation result = .ExclusiveFrom(left, right)]" ],
            BodylessReading.hints place (AmbiguousExclusiveSources(result [], [ a; b ]))
        )

    // BA1: a Take input is a transfer source. It is read only as backing, lends
    // nothing, adds no exclusive authority, keeps rule 3 among several exclusive-capable
    // sources, and is interpreted once (BoundarySignature, RelationDescriptor.transfers
    // and lending), which every consumer calls.
    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``a Take input is a transfer source read only as backing``() =
        let result path = { Root = ResultRoot; Path = path }
        let a = { Root = ParameterRoot 0; Path = [] }
        let b = { Root = ParameterRoot 1; Path = [] }
        let environment = { Root = EnvironmentRoot; Path = [] }

        let shape name =
            match name with
            | "Span" -> ReadOnlyBorrow
            | "MutableSpan" -> WritableBorrow
            | "Pair" -> BorrowPaths [ [ "w" ], "MutableSpan"; [ "r" ], "Span" ]
            | _ -> NoBorrow

        let source place authority =
            { Place = place; Authority = authority }

        let read sources typeName =
            BodylessReading.read shape (Some sources) [] typeName

        // A lone transfer backs a writable path without an exclusive borrow of itself.
        Assert.Equal(
            ReadingAdds [ BackedBy(result [], [ a ]) ],
            read [ source a (TransferSource true); source b SharedSource ] "MutableSpan"
        )

        // A read-only path: shared from the lending sources, backed by every source.
        Assert.Equal(
            ReadingAdds [ SharedBorrow(result [], [ b ]); BackedBy(result [], [ a; b ]) ],
            read [ source a (TransferSource false); source b SharedSource ] "Span"
        )

        Assert.Equal(ReadingAdds [ BackedBy(result [], [ a ]) ], read [ source a (TransferSource false) ] "Span")

        // A transfer of a read-only value cannot back a writable path.
        Assert.Equal(
            ReadingMissing([ NoBackingSource(result [], true) ], []),
            read [ source a (TransferSource false) ] "MutableSpan"
        )

        // Several exclusive-capable sources, a transfer among them, keep rule 3; the
        // conservative reading never lends from the transfer.
        let ambiguous = AmbiguousExclusiveSources(result [ "w" ], [ a; b ])

        Assert.Equal(
            ReadingMissing([ ambiguous ], [ SharedBorrow(result [ "r" ], [ b ]); BackedBy(result [ "r" ], [ a; b ]) ]),
            read [ source a (TransferSource true); source b ExclusiveSource ] "Pair"
        )

        Assert.Equal<BoundaryRelation list>(
            [ ExclusiveBorrow(result [ "w" ], [ b ]); BackedBy(result [ "w" ], [ a; b ]) ],
            BodylessReading.conservative [ source a (TransferSource true); source b ExclusiveSource ] ambiguous
        )

        // The exact atom `backed_by(result, p)` of a transfer states the path (rule 3 met).
        Assert.Equal(
            ReadingAdds [],
            BodylessReading.read
                shape
                (Some [ source a (TransferSource true); source b ExclusiveSource ])
                [ BackedBy(result [], [ a ]) ]
                "MutableSpan"
        )

        // A body bound never turns a transfer into a borrow, and a backing-only reading
        // widens without an empty shared borrow.
        Assert.Equal<BoundaryRelation list option>(
            Some [ BackedBy(result [], [ a ]) ],
            BodylessReading.bodyBound [ source a (TransferSource true) ] [ BackedBy(result [], [ a ]) ]
        )

        // One interpretation: the signature decides which sources transfer.
        let signature = BoundarySignature.create false None [ Take; Look ]

        let descriptor =
            RelationDescriptor.create [ BackedBy(result [], [ a; b ]) ]
            |> Result.defaultWith (failwithf "%A")

        Assert.True(BoundarySignature.isTransferSource signature a)
        Assert.False(BoundarySignature.isTransferSource signature b)

        Assert.Equal<(BoundaryPlace * BoundaryPlace) list>(
            [ result [], a ],
            RelationDescriptor.transfers signature descriptor
        )

        Assert.Equal<BoundaryRelation list>(
            [ BackedBy(result [], [ b ]) ],
            RelationDescriptor.lending signature descriptor |> RelationDescriptor.relations
        )

        // Only backing may name a transfer source; a consumed environment names none.
        let modes = [ Take; Look ]
        Assert.Empty(RelationDescriptor.validateSignature false modes [ false; false ] descriptor)

        for borrowed in [ SharedBorrow(result [], [ a ]); ExclusiveBorrow(result [], [ a ]) ] do
            let invalid =
                RelationDescriptor.create [ borrowed ] |> Result.defaultWith (failwithf "%A")

            Assert.Contains(
                BoundaryAuthorityMismatch a,
                RelationDescriptor.validateSignature false modes [ false; false ] invalid
            )

        let consumed =
            RelationDescriptor.create [ BackedBy(result [], [ environment ]) ]
            |> Result.defaultWith (failwithf "%A")

        Assert.Contains(
            BoundaryAuthorityMismatch environment,
            RelationDescriptor.validateSignatureWithEnvironment false (Some Take) [] [] consumed
        )

    // CARRIED-LOAN-CONTAINERS-001: retention is `BackedBy` with a Change input as its
    // target, read once (RelationDescriptor.retentions). It lends nothing, names whole
    // Take or Look inputs, or another Change input for its allocation backing only
    // (CRS1), never a write token passed by Look or Change or the target itself, is an
    // upper bound in refinement, and an unstated slot or callable contract reads none.
    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``a Change input retains the inputs its contract names``() =
        let receiver = { Root = ReceiverRoot; Path = [] }

        let parameter index =
            { Root = ParameterRoot index
              Path = [] }

        let result = { Root = ResultRoot; Path = [] }

        let create relations =
            RelationDescriptor.create relations |> Result.defaultWith (failwithf "%A")
        // receiver Change; value Take; view Look; token Look (a write token); other Change
        let modes = [ Change; Take; Look; Look; Change ]
        let tokens = [ false; false; false; true; false ]
        let signature = BoundarySignature.create true None modes

        let retaining =
            create
                [ BackedBy(receiver, [ parameter 0; parameter 1 ])
                  BackedBy(result, [ parameter 0 ]) ]

        Assert.Equal<(BoundaryPlace * BoundaryPlace) list>(
            [ receiver, parameter 0; receiver, parameter 1 ],
            RelationDescriptor.retentions signature retaining
        )

        // Retention is not a result transfer and lends nothing.
        Assert.Equal<(BoundaryPlace * BoundaryPlace) list>(
            [ result, parameter 0 ],
            RelationDescriptor.transfers signature retaining
        )

        Assert.Empty(RelationDescriptor.lending signature retaining |> RelationDescriptor.relations)
        Assert.Empty(RelationDescriptor.validateSignature true modes tokens retaining)

        // CRS1: another Change input is a retention source of allocation backing only.
        let changeSource = create [ BackedBy(receiver, [ parameter 3 ]) ]
        Assert.Empty(RelationDescriptor.validateSignature true modes tokens changeSource)

        Assert.Equal<(BoundaryPlace * BoundaryPlace) list>(
            [ receiver, parameter 3 ],
            RelationDescriptor.retentions signature changeSource
        )

        Assert.True(BoundarySignature.isBackingOnlyRetentionSource signature (parameter 3))
        Assert.False(BoundarySignature.isBackingOnlyRetentionSource signature (parameter 1))

        // A forged Change-source retention: a Change write token as its source (an
        // importer reads it through this same validation).
        Assert.Contains(
            BoundaryAuthorityMismatch(parameter 3),
            RelationDescriptor.validateSignature true modes [ false; false; false; true; true ] changeSource
        )

        // Invalid: a Take target, the target itself as its source, a write-token source, a
        // path target.
        for invalid, culprit in
            [ BackedBy(parameter 0, [ parameter 1 ]), parameter 0
              BackedBy(receiver, [ receiver ]), receiver
              BackedBy(receiver, [ parameter 2 ]), parameter 2
              BackedBy({ receiver with Path = [ "Items" ] }, [ parameter 0 ]), { receiver with Path = [ "Items" ] } ] do
            Assert.Contains(
                BoundaryAuthorityMismatch culprit,
                RelationDescriptor.validateSignature true modes tokens (create [ invalid ])
            )

        // A stated retention is an upper bound; retaining more does not refine it.
        let stated = create [ BackedBy(receiver, [ parameter 0 ]) ]
        let none = create []
        Assert.True(RelationDescriptor.refines lookSignature noView readOnly stated none)
        Assert.True(RelationDescriptor.refines lookSignature noView readOnly stated stated)
        Assert.False(RelationDescriptor.refines lookSignature noView readOnly none stated)

        // A transfer into the result is compared unless its input holds no view: then it
        // is allocation backing, which every contract admits (G10R).
        let transfer =
            create
                [ BackedBy(
                      { Root = ResultRoot
                        Path = [ "Message" ] },
                      [ parameter 0 ]
                  ) ]

        Assert.False(RelationDescriptor.refines signature noView readOnly none transfer)
        Assert.True(RelationDescriptor.refines signature ((=) (parameter 0)) readOnly none transfer)
        Assert.False(RelationDescriptor.refines signature ((=) (parameter 1)) readOnly none transfer)
        Assert.True(RelationDescriptor.refines signature ((=) (parameter 0)) readOnly transfer none)

        Assert.False(
            RelationDescriptor.refines
                lookSignature
                noView
                readOnly
                stated
                (create [ BackedBy(receiver, [ parameter 0; parameter 1 ]) ])
        )

        // An unstated contract reads no retention, so a retaining supply does not meet it.
        Assert.False(RelationDescriptor.satisfies lookSignature noView readOnly RelationDescriptor.unspecified stated)
        Assert.True(RelationDescriptor.satisfies lookSignature noView readOnly RelationDescriptor.unspecified none)

        // An unverifiable boundary retains every Take and Look input in every Change input.
        Assert.Equal<(BoundaryPlace * BoundaryPlace) list>(
            [ receiver, parameter 0
              receiver, parameter 1
              receiver, parameter 2
              parameter 3, parameter 0
              parameter 3, parameter 1
              parameter 3, parameter 2 ],
            BoundarySignature.conservativeRetentions signature
        )

    // A shared contract lets callers keep reading its sources, so it never describes a
    // writable result path; refinement relies on that when an exclusive supplied borrow
    // meets a shared requirement. The owner reports every such target, on or above a
    // writable path, and stays undetermined while a reachable type is unknown.
    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``a shared borrow of a writable result path is reported``() =
        let shape typeName =
            match typeName with
            | "Pair" -> BorrowPaths [ [ "W" ], "MutableSpan"; [ "R" ], "Span" ]
            | "MutableSpan" -> WritableBorrow
            | "Span" -> ReadOnlyBorrow
            | _ -> NoBorrow

        let place path = { Root = ResultRoot; Path = path }

        let left = { Root = ParameterRoot 0; Path = [] }

        let shared path = SharedBorrow(place path, [ left ])

        let check relations =
            BodylessReading.sharedOnWritable shape relations "Pair"

        Assert.Equal<BoundaryPlace list option>(Some [ place [ "W" ] ], check [ shared [ "W" ] ])
        Assert.Equal<BoundaryPlace list option>(Some [ place [] ], check [ shared [] ])
        Assert.Equal<BoundaryPlace list option>(Some [], check [ shared [ "R" ] ])
        Assert.Equal<BoundaryPlace list option>(Some [], check [ ExclusiveBorrow(place [ "W" ], [ left ]) ])

        Assert.Equal<BoundaryPlace list option>(
            None,
            BodylessReading.sharedOnWritable (fun _ -> UnknownBorrow) [ shared [] ] "Pair"
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``carried result paths include owners arrays writable siblings and unknown payloads``() =
        let t = TypeId.create

        let classifier =
            BorrowClassifier.create
                (t 1)
                ((=) (t 22))
                (fun id ->
                    if id = t 6 then Some(t 5, false)
                    elif id = t 7 then Some(t 5, true)
                    else None)
                (fun id ->
                    if id = t 2 then
                        Some(BorrowLeaf false)
                    elif id = t 3 then
                        Some(BorrowLeaf true)
                    elif id = t 4 then
                        Some(BorrowLender(Some [ t 2 ]))
                    elif id = t 5 then
                        Some(BorrowLender(Some [ t 3 ]))
                    elif id = t 8 then
                        Some(BorrowComposite(true, false, [ "R", t 2; "W", t 5 ], [], []))
                    elif id = t 9 then
                        Some(BorrowLender(Some [ t 10 ]))
                    elif id = t 10 then
                        Some(BorrowComposite(false, false, [ "Next", t 9; "R", t 2 ], [], []))
                    elif id = t 11 then
                        Some(BorrowLender(Some [ t 22 ]))
                    else
                        None)

        Assert.Equal(ReadOnlyBorrow, classifier.BorrowShape(t 4))
        Assert.Equal(WritableBorrow, classifier.BorrowShape(t 5))
        Assert.Equal(WritableBorrow, classifier.BorrowShape(t 6))
        Assert.Equal(NoBorrow, classifier.BorrowShape(t 7))
        Assert.Equal(Some(Some true), classifier.Carries(t 8))
        Assert.Equal(ReadOnlyBorrow, classifier.BorrowShape(t 9))
        Assert.Equal(UnknownBorrow, classifier.BorrowShape(t 11))
        Assert.Equal(None, classifier.Carries(t 11))
        Assert.Equal(Some None, classifier.Carries(t 7))

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``a shared result ceiling admits a complete Take payload without lending its environment``() =
        let result = { Root = ResultRoot; Path = [] }
        let input = { Root = ParameterRoot 0; Path = [] }
        let environment = { Root = EnvironmentRoot; Path = [] }
        let signature = BoundarySignature.create false (Some Look) [ Take ]

        let descriptor atoms =
            RelationDescriptor.create atoms |> Helpers.get

        let required =
            descriptor
                [ SharedBorrow(result, [ environment ])
                  BackedBy(result, [ environment; input ]) ]

        let valid = descriptor [ BackedBy(result, [ input ]) ]
        Assert.Empty(RelationDescriptor.validateSignatureWithEnvironment false (Some Look) [ Take ] [ false ] valid)
        Assert.True(RelationDescriptor.refines signature (fun _ -> false) readOnly required valid)

        // Inside the callable type's ceiling (FN3 stage 2, class A): an owned result, a backing
        // by the environment's allocation alone and a narrower transfer path. Conformance
        // refinement keeps the fact count and refuses each.
        for within in
            [ descriptor [ Owned result ]
              descriptor [ BackedBy(result, [ environment ]) ]
              descriptor [ BackedBy({ result with Path = [ "Part" ] }, [ input ]) ] ] do
            Assert.True(RelationDescriptor.refines signature (fun _ -> false) readOnly required within)
            Assert.False(RelationDescriptor.refinesConformance signature (fun _ -> false) readOnly required within)

        Assert.False(
            RelationDescriptor.refines
                signature
                (fun _ -> false)
                readOnly
                required
                (descriptor [ ExclusiveBorrow(result, [ input ]); BackedBy(result, [ input ]) ])
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``conformance refinement compares allocation backing that callable refinement admits``() =
        // CONFREF1: a member result backed by a Change or Look input's allocation refines only a
        // slot that states that backing; a callable type keeps admitting it implicitly. A transfer
        // from a Take input whose type holds no view issues no loan and is compared by neither.
        let signature = BoundarySignature.create true None [ Change; Look; Take ]

        let result =
            { Root = ResultRoot
              Path = [ "Some"; "State" ] }

        let receiver =
            { Root = ReceiverRoot
              Path = [ "State" ] }

        let look = { Root = ParameterRoot 0; Path = [] }
        let take = { Root = ParameterRoot 1; Path = [] }

        let descriptor relations =
            RelationDescriptor.create relations |> Helpers.get

        let noView _ = true

        for source in [ receiver; look ] do
            let backed = descriptor [ BackedBy(result, [ source ]) ]
            Assert.True(RelationDescriptor.refines signature noView readOnly RelationDescriptor.independent backed)

            Assert.False(
                RelationDescriptor.refinesConformance signature noView readOnly RelationDescriptor.independent backed
            )

            Assert.True(RelationDescriptor.refinesConformance signature noView readOnly backed backed)

            // A stated whole-input backing covers a member's field backing of that input.
            let whole =
                descriptor [ BackedBy({ result with Path = [ "Some" ] }, [ { source with Path = [] } ]) ]

            Assert.True(RelationDescriptor.refinesConformance signature noView readOnly whole backed)
            Assert.False(RelationDescriptor.refinesConformance signature noView readOnly backed whole)

        let transferred = descriptor [ BackedBy(result, [ take ]) ]

        Assert.True(
            RelationDescriptor.refinesConformance signature noView readOnly RelationDescriptor.independent transferred
        )

        Assert.False(
            RelationDescriptor.refinesConformance
                signature
                (fun _ -> false)
                readOnly
                RelationDescriptor.independent
                transferred
        )

        // Lent backing was compared before CONFREF1 and still is, in both modes.
        let lent =
            descriptor [ SharedBorrow(result, [ receiver ]); BackedBy(result, [ receiver ]) ]

        let borrowOnly = descriptor [ SharedBorrow(result, [ receiver ]) ]
        Assert.False(RelationDescriptor.refines signature noView readOnly borrowOnly lent)
        Assert.False(RelationDescriptor.refinesConformance signature noView readOnly borrowOnly lent)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``a source covered by another source of the same atom folds into one identity``() =
        // RELATION-ANY-SOURCE-002 (ra06): `.SharedFrom(other, other.Bytes)` is `.SharedFrom(other)`;
        // a loan or backing of `other` covers `other.Bytes`. Siblings and other roots stay.
        let result = { Root = ResultRoot; Path = [] }
        let other = { Root = ParameterRoot 0; Path = [] }
        let bytes = { other with Path = [ "Bytes" ] }
        let count = { other with Path = [ "Count" ] }
        let second = { Root = ParameterRoot 1; Path = [] }

        let descriptor relations =
            RelationDescriptor.create relations |> Helpers.get

        let folded =
            descriptor [ SharedBorrow(result, [ other; bytes ]); BackedBy(result, [ bytes; other ]) ]

        let whole =
            descriptor [ SharedBorrow(result, [ other ]); BackedBy(result, [ other ]) ]

        Assert.Equal(whole, folded)

        Assert.Equal(
            descriptor [ ExclusiveBorrow(result, [ other ]) ],
            descriptor [ ExclusiveBorrow(result, [ bytes; other ]) ]
        )

        let siblings = descriptor [ SharedBorrow(result, [ bytes; count; second ]) ]

        Assert.Equal<BoundaryRelation list>(
            [ SharedBorrow(result, [ bytes; count; second ] |> List.sort) ],
            RelationDescriptor.relations siblings
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``prior payload atoms name one Change write token and refine only themselves``() =
        // FN2 (REPLACE-RESULT-BACKING-001): `prior_backed_by(result, slot)` names one whole Change
        // or Look input that is a directly held write token (a Look write token lends exclusive
        // authority over its referent, BP-R134). It refines only an identical atom, is never
        // read by EL1, lends nothing, and states the path it names.
        let result = { Root = ResultRoot; Path = [] }
        let slot = { Root = ParameterRoot 0; Path = [] }

        let descriptor relations =
            RelationDescriptor.create relations |> Helpers.get

        let prior = descriptor [ PriorBackedBy(result, slot) ]
        Assert.Empty(RelationDescriptor.validateSignature false [ Change; Look ] [ true; false ] prior)
        Assert.Empty(RelationDescriptor.validateSignature false [ Look; Look ] [ true; false ] prior)

        for modes, tokens, expected in
            [ [ Look; Look ], [ false; false ], slot
              [ Take; Look ], [ true; false ], slot
              [ Change; Look ], [ false; false ], slot ] do
            Assert.Equal<RelationDescriptorError list>(
                [ BoundaryAuthorityMismatch expected ],
                RelationDescriptor.validateSignature false modes tokens prior
            )

        let partial = descriptor [ PriorBackedBy(result, { slot with Path = [ "Inner" ] }) ]

        Assert.NotEmpty(RelationDescriptor.validateSignature false [ Change; Look ] [ true; false ] partial)

        Assert.NotEmpty(
            RelationDescriptor.validateSignature
                false
                [ Change; Look ]
                [ true; false ]
                (descriptor [ PriorBackedBy(slot, slot) ])
        )

        let signature = BoundarySignature.create false None [ Change; Look ]
        let noView _ = false

        let exclusive =
            descriptor [ ExclusiveBorrow(result, [ slot ]); BackedBy(result, [ slot ]) ]

        Assert.True(RelationDescriptor.refinesConformance signature noView readOnly prior prior)
        Assert.True(RelationDescriptor.refines signature noView readOnly prior prior)
        // Exact in the callable-type mode too (FN3 class A keeps it out of the upper bounds).
        Assert.False(RelationDescriptor.refines signature noView readOnly prior RelationDescriptor.independent)
        Assert.False(RelationDescriptor.refinesConformance signature noView readOnly exclusive prior)
        Assert.False(RelationDescriptor.refinesConformance signature noView readOnly prior exclusive)

        Assert.False(
            RelationDescriptor.refinesConformance signature noView readOnly RelationDescriptor.independent prior
        )

        Assert.Empty(RelationDescriptor.relations (RelationDescriptor.lending signature prior))
        Assert.Equal<(BoundaryPlace * BoundaryPlace) list>([ result, slot ], RelationDescriptor.priorPayloads prior)
        Assert.Empty(RelationDescriptor.transfers signature prior)

        let classifier =
            BorrowClassifier.createOver (fun _ -> false) (fun _ -> false) (fun _ -> None) (fun (typeId: int) ->
                match typeId with
                | 1 -> Some(BorrowLeaf true)
                | 2 -> Some(BorrowLeaf false)
                | _ -> None)

        // EL1 reads the token as an exclusive source and never as a prior payload; a stated
        // prior payload states the path, so nothing is added beside it.
        let sources =
            BorrowClassifier.parameterSources classifier false [ Change; Look ] [ 1; 2 ]

        match BodylessReading.read classifier.BorrowShape sources [] 2 with
        | ReadingAdds added ->
            Assert.DoesNotContain(
                added,
                fun relation ->
                    match relation with
                    | PriorBackedBy _ -> true
                    | _ -> false
            )
        | outcome -> failwithf "unexpected EL1 outcome %A" outcome

        Assert.Equal(
            ReadingAdds [],
            BodylessReading.read classifier.BorrowShape sources (RelationDescriptor.relations prior) 2
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``one conformance member rule reads an empty slot with only the Owned carve-out``() =
        // VERIFIER-CONFORMANCE-EMPTY-SLOT-001: P6, the MIR verifier and BKI202 all apply
        // RelationDescriptor.refinesConformanceSlot. Against an empty slot reading (a generic
        // Self result) a member's Owned fact refines; a backing the slot does not state does not,
        // unless it is a transfer from a Take input whose type holds no view.
        let signature = BoundarySignature.create true None [ Look; Take ]
        let parameterTypes = [ "Receiver"; "Plain" ]
        let plainHoldsNoView typeName = typeName = "Plain"

        let result =
            { Root = ResultRoot
              Path = [ "Some"; "State" ] }

        let receiver =
            { Root = ReceiverRoot
              Path = [ "State" ] }

        let take = { Root = ParameterRoot 0; Path = [] }

        let descriptor relations =
            RelationDescriptor.create relations |> Helpers.get

        let empty = descriptor []

        let refines holdsNoView expected actual =
            RelationDescriptor.refinesConformanceSlot
                signature
                true
                parameterTypes
                holdsNoView
                (fun _ -> false)
                true
                (fun _ -> false)
                expected
                expected
                actual

        Assert.True(refines plainHoldsNoView empty empty)
        Assert.True(refines plainHoldsNoView empty (descriptor [ Owned { Root = ResultRoot; Path = [] } ]))
        Assert.False(refines plainHoldsNoView empty (descriptor [ BackedBy(result, [ receiver ]) ]))
        Assert.True(refines plainHoldsNoView empty (descriptor [ BackedBy(result, [ take ]) ]))
        Assert.False(refines (fun _ -> false) empty (descriptor [ BackedBy(result, [ take ]) ]))

        // BA11 (BORROW-PRECISION-001 T4.1): the slot's completion at the conformance also meets
        // it; a backing that neither reading states still does not.
        let completed = descriptor [ BackedBy(result, [ receiver ]) ]

        let refinesSlot actual =
            RelationDescriptor.refinesConformanceSlot
                signature
                true
                parameterTypes
                (fun _ -> false)
                (fun _ -> false)
                true
                (fun _ -> false)
                empty
                completed
                actual

        Assert.True(refinesSlot (descriptor [ BackedBy(result, [ receiver ]) ]))
        Assert.False(refinesSlot (descriptor [ BackedBy(result, [ take ]) ]))

        Assert.False(
            refines
                plainHoldsNoView
                empty
                (descriptor [ Owned { Root = ResultRoot; Path = [] }; BackedBy(result, [ receiver ]) ])
        )

        // A stated slot reading stays exact: the carve-out applies to the empty reading only.
        let stated = descriptor [ BackedBy(result, [ receiver ]) ]
        Assert.True(refines plainHoldsNoView stated stated)

        Assert.False(
            refines
                plainHoldsNoView
                stated
                (descriptor [ Owned { Root = ResultRoot; Path = [] }; BackedBy(result, [ receiver ]) ])
        )

        // CO-R78/R2-F1: a slot stating no result fact leaves its result to the caller
        // default, so a member backing by a caller-default source alone refines it; a
        // borrow is not a backing and stays compared, mixed sources are not admitted,
        // and a slot stating an Owned result fact stays exact.
        let refinesDefault expected actual =
            RelationDescriptor.refinesConformanceSlot
                signature
                true
                parameterTypes
                plainHoldsNoView
                ((=) "Receiver")
                true
                (fun _ -> false)
                expected
                expected
                actual

        Assert.True(refinesDefault empty (descriptor [ BackedBy(result, [ receiver ]) ]))

        // A stated slot whose reading expands to no atom is not unstated (CO-R139):
        // the same backing does not refine it.
        Assert.False(
            RelationDescriptor.refinesConformanceSlot
                signature
                true
                parameterTypes
                plainHoldsNoView
                ((=) "Receiver")
                false
                (fun _ -> false)
                empty
                empty
                (descriptor [ BackedBy(result, [ receiver ]) ])
        )

        Assert.False(refinesDefault empty (descriptor [ SharedBorrow(result, [ receiver ]) ]))
        Assert.False(refinesDefault empty (descriptor [ BackedBy(result, [ receiver; take ]) ]))

        Assert.False(
            refinesDefault
                (descriptor [ Owned { Root = ResultRoot; Path = [] } ])
                (descriptor [ BackedBy(result, [ receiver ]) ])
        )
