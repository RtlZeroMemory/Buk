// What this file is:
// Tests of the dense-state toolkit (DenseAnalysis) and of the analyses PERF-VERIFY-001 T3.7
// and T3.12 moved onto it. `DenseAnalysisTests` is one xUnit collection of the MIR domain.
// What it does:
// Checks dense sets against F# sets, component order against brute-force reachability,
// the precomputed exits of a function graph against the per-point exit scan it replaced,
// and the affine initializers
// that survive the stale-store filter (pruned by component order) on pinned bodies, the
// order of the exits value completions return, the transient walk's order against a
// recursive reference, and that a call's transient argument facts over a long temporary
// chain fit bukc's command stack (R43).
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
    member _.``dense sets answer as the F# sets they replace, in ascending order``() =
        let random = Random(20261011)

        for _ in 1..200 do
            let universe =
                [ for _ in 1 .. random.Next(0, 150) -> random.Next(0, 400) ] |> Set.ofList

            let index = DenseIndex(Set.toArray universe)

            let sample () =
                [ for _ in 1 .. random.Next(0, 120) -> random.Next(-5, 405) ] |> Set.ofList

            let dense (members: Set<int>) =
                let set = DenseSet index
                members |> Set.iter (set.Add >> ignore)
                set

            let left, right, removed = sample (), sample (), sample ()
            let leftKnown = Set.intersect left universe
            let rightKnown = Set.intersect right universe

            let check (expected: Set<int>) (actual: DenseSet<int>) =
                Assert.Equal<int list>(Set.toList expected, List.ofSeq actual.Keys)
                Assert.Equal(expected.Count, actual.Count)

                for probe in -5 .. 405 do
                    Assert.Equal(expected.Contains probe, actual.Contains probe)

            check leftKnown (dense left)
            check (Set.intersect leftKnown rightKnown) ((dense left).Intersect(dense right))
            check (Set.difference leftKnown rightKnown) ((dense left).Except(dense right))
            check (Set.difference leftKnown removed) ((dense left).ExceptKeys removed)

            let fresh = DenseSet index

            for key in left do
                Assert.Equal(universe.Contains key, fresh.Add key)
                Assert.False(fresh.Add key)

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
                        DenseMap.tryFind exit graph.Predecessors |> Option.exists (List.contains point))

                let indexed =
                    match graph.ExitsByPredecessor.Value.TryGetValue point with
                    | true, exits -> exits
                    | _ -> []

                Assert.Equal<PointId list>(scanned, indexed)

        let forgedExits = (MirFacts.functionStructures () forged).Cfg.Graph.Value.Exits

        Assert.True(forgedExits.Length > (forgedExits |> List.distinct |> List.length))

    // valueCompletions answers a point without flow successors with its exits in the exit
    // scan's order (duplicates included), and every use site iterates that order. In
    // well-formed MIR a terminator point precedes only its own block's exit, so the order is
    // observable only when distinct exits share a predecessor: the forged shape below.
    [<Fact>]
    member _.``value completions keep the exit scan order of a point without flow successors``() =
        let _, mir =
            lowered
                "module Main; export func Main(): i32 { var t: i32 = 0; var n: i32 = 0; while n < 3 { t = t + n; n = n + 1; } if t > 100 { panic; } return t; }"

        let main = mir.Functions |> List.find (fun function' -> function'.Blocks.Length > 3)
        let structure = MirFacts.functionStructures () main
        let shape = structure.Cfg.Graph.Value
        let first, second = shape.Exits[0], shape.Exits[1]
        let terminator = shape.Predecessors[first] |> List.head

        Assert.NotEqual(first, second)
        Assert.Equal<PointId list option>(None, DenseMap.tryFind terminator shape.FlowSuccessors)

        let size = (shape.PointIds.Values |> Seq.map PointId.value |> Seq.max) + 1

        let exits = [ second; second; first ]

        let predecessors =
            DenseMap.group PointId.value size [ first, terminator; second, terminator ]

        let forged =
            { shape with
                Exits = exits
                Predecessors = predecessors
                ExitsByPredecessor = lazy (MirFacts.exitsByPredecessor exits predecessors) }

        let graph: BorrowModel.BorrowStoreGraph =
            { FunctionBody = main
              Structure = structure
              Shape = forged
              AffineFact = lazy (failwith "not read")
              EnvironmentFact = lazy (failwith "not read")
              PointChanges = Dictionary()
              FlowCycles = Dictionary() }

        let scanned =
            exits
            |> List.filter (fun exit -> DenseMap.tryFind exit predecessors |> Option.exists (List.contains terminator))

        Assert.Equal<PointId list>([ second; second; first ], scanned)
        Assert.Equal<PointId list>(scanned, BorrowRecovery.valueCompletions graph terminator None)
        Assert.Equal<PointId list>([ first ], BorrowRecovery.valueCompletions graph terminator (Some first))

        let flowing, successors = DenseMap.toSeq shape.FlowSuccessors |> Seq.head
        Assert.Equal<PointId list>(successors, BorrowRecovery.valueCompletions graph flowing None)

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
              BodyAt = BorrowModel.functionLookup (fun _ _ -> ()) Map.empty
              Imports = Map.empty
              InterfaceMethods = Map.empty
              Definitions = Map.empty
              CallableRelations = fun _ -> Unchecked.defaultof<_>
              SlotRelations = fun _ _ _ _ relations -> relations
              AllocationBacked = (fun _ -> false)
              CarriesBacking = (fun _ -> false)
              RelationsStated = (fun _ -> true) }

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

    // R43: the transient walk visits each node once, at its first pre-order occurrence, in
    // the recursive walk's order, over shared and repeated children and back edges.
    [<Fact>]
    member _.``transient walk visits in the recursive pre-order``() =
        let recursive (children: int ref -> int ref list) (visit: int ref -> string list) root =
            let visited = HashSet<int ref>(HashIdentity.Reference)
            let found = ResizeArray<string>()

            let rec walk node =
                if visited.Add node then
                    found.AddRange(visit node)
                    children node |> List.iter walk

            walk root
            List.ofSeq found

        let visit (node: int ref) =
            match node.Value % 3 with
            | 0 -> []
            | 1 -> [ $"n{node.Value}" ]
            | _ -> [ $"n{node.Value}"; $"n{node.Value}'" ]

        let walkBoth (successors: int list[]) =
            let nodes = Array.init successors.Length ref

            let children (node: int ref) =
                successors[node.Value] |> List.map (fun next -> nodes[next])

            recursive children visit nodes[0], BorrowArguments.preorderOnce children visit nodes[0]

        // 0 -> [1; 2; 1], 1 -> [4; 2], 2 -> [4], 4 -> [0]: shared (2, 4), repeated (1) and a back edge.
        let pinned = [| [ 1; 2; 1 ]; [ 4; 2 ]; [ 4 ]; []; [ 0 ] |]
        let reference, walked = walkBoth pinned
        Assert.Equal<string list>([ "n1"; "n4"; "n2"; "n2'" ], reference)
        Assert.Equal<string list>(reference, walked)

        let random = Random(43)

        for _ in 1..300 do
            let count = random.Next(1, 25)

            let successors =
                Array.init count (fun node ->
                    [ for _ in 1 .. random.Next(0, 4) ->
                          // Mostly forward edges (a DAG with sharing), some repeated or backward.
                          if random.Next(0, 5) = 0 then
                              random.Next(0, count)
                          else
                              random.Next(node, count) ])

            let reference, walked = walkBoth successors
            Assert.Equal<string list>(reference, walked)

    // R43: the transient argument facts of a call walk the argument's temporaries on an
    // explicit stack. In an instantiated generic body the chained `let`s are argument
    // temporaries, so `s.Next(v{n-1})` nests n deep; the recursive walk overflowed bukc's
    // command stack (Program.CommandStackBytes) from about 1,800 such statements.
    [<Fact>]
    member _.``transient argument facts of a long temporary chain run on the command stack``() =
        let count = 3000

        let statements =
            [ 1 .. count - 1 ]
            |> List.map (fun index -> $"let v{index}: i32 = v{index - 1} + 1;")
            |> String.concat " "

        let source =
            "module Main; interface Step { func Next(self, value: i32): i32; } struct Counter { Limit: i32; } "
            + "conform Counter to Step { func Next(self, value: i32): i32 { return value + 1; } } "
            + $"func Run[T](s: T): i32 requires T: Step {{ let v0: i32 = 0; {statements} "
            + $"return s.Next(v{count - 1}) - {count} + 42; }} "
            + "export func Main(): i32 { return Run(Counter { Limit: 1 }); }"

        let onThread (stackBytes: int) (work: unit -> 'T) : 'T =
            let mutable result = None

            let thread =
                Threading.Thread(
                    (fun () ->
                        result <-
                            Some(
                                try
                                    Ok(work ())
                                with error ->
                                    Error error
                            )),
                    stackBytes
                )

            thread.Start()
            thread.Join()

            match result with
            | Some(Ok value) -> value
            | Some(Error error) ->
                Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw()
                failwith "unreachable"
            | None -> failwith "the command-stack thread ended without a result"

        // Binding, HIR and MIR lowering run on a large stack: the test isolates instantiation,
        // whose verification derives the borrow facts.
        let lowered =
            onThread (256 * 1024 * 1024) (fun () ->
                let bound = Helpers.bind source |> Helpers.get
                let builtins = Helpers.builtins bound.Module.Context
                Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins)

        match onThread Buk.Compiler.Program.CommandStackBytes (fun () -> Pipeline.instantiate lowered) with
        | Ok _ -> ()
        | Error problem -> failwith $"a long valid generic chain was rejected: {problem}"
