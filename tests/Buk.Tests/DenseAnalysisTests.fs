// What this file is:
// Tests of the dense-state toolkit (DenseAnalysis) and of the analyses PERF-VERIFY-001 T3.7
// and T3.12 moved onto it. `DenseAnalysisTests` is one xUnit collection of the MIR domain.
// What it does:
// Checks component order against brute-force reachability, the precomputed exits of a
// function graph against the per-point exit scan it replaced, and the affine initializers
// that survive the stale-store filter (pruned by component order) on pinned bodies.
// Why and how:
// Each replacement is exact: it must answer the same question with the same list, order
// and verdict as the walk it replaced. The pinned verdicts were observed identically with
// the parent implementation.
namespace Buk.Tests

open System
open System.Collections.Generic
open Buk.Base
open Buk.Mir
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "mir")>]
[<Trait("Category", "DenseAnalysis")>]
type DenseAnalysisTests() =
    let reachableFrom (successors: Map<int, int list>) start =
        let reached = HashSet<int>()
        let pending = Stack<int>(Map.tryFind start successors |> Option.defaultValue [])

        while pending.Count > 0 do
            let next = pending.Pop()

            if reached.Add next then
                Map.tryFind next successors |> Option.defaultValue [] |> List.iter pending.Push

        reached

    let lowered (source: string) =
        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
        builtins, MirLowering.lower builtins hir

    [<Fact>]
    member _.``component order bounds reachability and equates exactly the mutually reachable nodes``() =
        let random = Random(20261010)

        for _ in 1..300 do
            let count = random.Next(1, 24)

            let successors =
                [ for node in 0 .. count - 1 -> node, [ for _ in 1 .. random.Next(0, 4) -> random.Next(0, count + 2) ] ]
                |> Map.ofList

            // Successors count and count + 1 are not nodes: the index ignores them.
            let index =
                DenseAnalysis.componentIndex [ 0 .. count - 1 ] (fun node -> successors[node])

            let known =
                successors
                |> Map.map (fun _ targets -> targets |> List.filter (fun target -> target < count))

            for source in 0 .. count - 1 do
                let reached = reachableFrom known source

                for target in 0 .. count - 1 do
                    if reached.Contains target then
                        Assert.True(index[target] <= index[source])

                    let mutual =
                        source = target
                        || (reached.Contains target && (reachableFrom known target).Contains source)

                    Assert.Equal(mutual, index[target] = index[source])

    [<Fact>]
    member _.``component order of a 100,000-node chain and ring needs no recursion``() =
        let length = 100000

        let chain =
            DenseAnalysis.componentIndex [ 0 .. length - 1 ] (fun node ->
                if node + 1 < length then [ node + 1 ] else [])

        Assert.Equal(0, chain[length - 1])
        Assert.Equal(length - 1, chain[0])

        let ring =
            DenseAnalysis.componentIndex [ 0 .. length - 1 ] (fun node -> [ (node + 1) % length ])

        Assert.True(ring.Values |> Seq.forall ((=) 0))

    [<Fact>]
    member _.``precomputed exits equal the exit scan of every point, duplicates included``() =
        let _, mir =
            lowered
                "module Main; export func Main(): i32 { var t: i32 = 0; var n: i32 = 0; while n < 3 { t = t + n; n = n + 1; } let a: i32 = t + 1; let b: i32 = a * 2; return b - 2; }"

        let main = mir.Functions |> List.find (fun function' -> function'.Blocks.Length > 3)

        let panic = main.Blocks |> List.find (fun block -> block.Terminator = Some MirPanic)

        // A duplicated raw exit block repeats its exit point in Exits.
        let forged =
            { main with
                Blocks = main.Blocks @ [ panic ] }

        for function' in [ main; forged ] do
            let graph = (MirFacts.functionStructures () function').Cfg.Graph.Value

            let points =
                Seq.append graph.PointIds.Values graph.Exits |> Seq.distinct |> Seq.toList

            Assert.True(graph.Exits.Length > 1)

            for point in points do
                let scanned =
                    graph.Exits
                    |> List.filter (fun exit ->
                        Map.tryFind exit graph.Predecessors |> Option.exists (List.contains point))

                let indexed =
                    match graph.ExitsByPredecessor.Value.TryGetValue point with
                    | true, exits -> exits
                    | _ -> []

                Assert.Equal<PointId list>(scanned, indexed)

        let forgedExits = (MirFacts.functionStructures () forged).Cfg.Graph.Value.Exits

        Assert.True(forgedExits.Length > (forgedExits |> List.distinct |> List.length))

    [<Fact>]
    member _.``an affine initializer is dropped exactly when a later store of its leaf reaches a load``() =
        let builtins, mir = lowered "module Main; export func Main(): i32 { return 42; }"

        let template =
            mir.Functions |> List.find (fun function' -> not function'.Blocks.IsEmpty)

        let local value = LocalId.create value
        let index = builtins.USize

        let load value : MirValue =
            { Kind = MirLoadLocal(local value)
              Type = index }

        let constant value : MirValue =
            { Kind = MirUnsignedConstant value
              Type = index }

        let plusOne value : MirValue =
            { Kind = MirBinary(load value, MirAdd, constant 1UL)
              Type = index }

        let block id instructions terminator : MirBlock =
            { Id = BlockId.create id
              Instructions = instructions
              Terminator = Some terminator }

        let declarations =
            [ MirDeclareLocal(local 1, true, index)
              MirDeclareLocal(local 2, false, index) ]

        let calls: BorrowModel.BorrowCallFacts =
            { FunctionAt = BorrowModel.functionLookup (fun _ _ -> ()) Map.empty
              Imports = Map.empty
              InterfaceMethods = Map.empty
              Definitions = Map.empty
              CallableRelations = fun _ -> Unchecked.defaultof<_> }

        let survivors blocks =
            let function' = { template with Blocks = blocks }
            let structure = MirFacts.functionStructures () function'

            (BorrowAffine.affineScope calls structure.BlocksById function' structure.Cfg.Graph.Value.PointIds)
                .Initializers
            |> Map.keys
            |> Seq.map LocalId.value
            |> Seq.toList

        // i = 0; j = i + 1; i = 5; return j: the later store of i reaches j's load.
        let stale =
            [ block
                  0
                  (declarations
                   @ [ MirInitializeLocal(local 1, constant 0UL)
                       MirInitializeLocal(local 2, plusOne 1)
                       MirStoreLocal(local 1, constant 5UL) ])
                  (MirReturn(load 2)) ]

        // i = 0; i = 5; j = i + 1; return j: every store of i precedes j (pruned).
        let earlier =
            [ block
                  0
                  (declarations
                   @ [ MirInitializeLocal(local 1, constant 0UL)
                       MirStoreLocal(local 1, constant 5UL)
                       MirInitializeLocal(local 2, plusOne 1) ])
                  (MirReturn(load 2)) ]

        // A loop: j = i + 1; i = j; repeat; then return j. The loop store of i shares j's
        // component, so the walk runs and finds the exit load.
        let looped =
            [ block 0 (declarations @ [ MirInitializeLocal(local 1, constant 0UL) ]) (MirGoto(BlockId.create 1))
              block
                  1
                  [ MirInitializeLocal(local 2, plusOne 1); MirStoreLocal(local 1, load 2) ]
                  (MirBranch(
                      { Kind = MirBooleanConstant true
                        Type = builtins.Bool },
                      BlockId.create 1,
                      BlockId.create 2
                  ))
              block 2 [] (MirReturn(load 2)) ]

        Assert.Equal<int list>([], survivors stale)
        Assert.Equal<int list>([ 2 ], survivors earlier)
        Assert.Equal<int list>([], survivors looped)
