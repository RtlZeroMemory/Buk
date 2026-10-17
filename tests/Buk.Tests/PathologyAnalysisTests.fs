// What this file is:
// Tests of PERF-IDENTITY-001 T4.11(d) and T4.11(c): the reaching walk shared across exits, the
// memoized transient walk and the conformance rules indexed by interface.
// `PathologyAnalysisTests` is one xUnit collection of the MIR domain.
// What it does:
// On seeded random point graphs (loops, cuts, preserving and replacing mutations), checks that
// one reaching walk from several points records exactly the union of the one-point walks and
// that `survivesExits` answers as the per-exit `originReaches` loop it replaces, in each of its
// three cases. On seeded models of argument evaluation (shared temporary values, loads of a
// temporary inside its own chain, cyclic temporaries), checks that `memoizedWalk` returns the
// unmemoized walk's facts and leaves the recovery problem cell as the unmemoized walk does,
// with invariant and rule writes interleaved. Checks that the interface buckets of
// `TypeNormalization` list each origin's rules of one interface in registration order, that a
// rule with a shaped (tuple, callable, fixed array, failure set) or parameter target still
// proves a different subject while a plain target proves only itself, and that a
// reconstruction still charges the match work of every same-interface rule.
// Why and how:
// Each replacement is exact by construction (the matrix of member PATH states the argument);
// these tests pin the argument's premises on adversarial shapes no corpus case reaches.
namespace Buk.Tests

open System
open System.Collections.Generic
open Buk.Base
open Buk.Mir
open Buk.Semantics
open Xunit

// A node of the argument-evaluation model: a load of a temporary (whose one child is that
// temporary's shared value), a pass (a fact; it reports when it lends a cyclic temporary) or
// another value (no fact). Nodes compare by reference, as MIR values do in the walk.
[<ReferenceEquality>]
type internal ModelNode =
    { Id: int
      Load: int option
      Pass: bool
      Cyclic: bool
      mutable Children: ModelNode list }

[<Trait("Slice", "mir")>]
[<Trait("Category", "PathologyAnalysis")>]
type PathologyAnalysisTests() =
    let unit' =
        { Kind = MirUnitConstant
          Type = TypeId.create 0 }

    let local = LocalId.create 7

    // A forged point graph: inner points 0 .. count - 1 (entry 0) and exits after them, which
    // only have predecessors (as `createGraph`'s exits).
    let graph (random: Random) =
        let count = random.Next(2, 18)
        let exitCount = random.Next(1, 5)
        let exits = [ for index in count .. count + exitCount - 1 -> PointId.create index ]
        let size = count + exitCount

        let edges =
            [ for source in 0 .. count - 1 do
                  for _ in 1 .. random.Next(0, 4) -> PointId.create source, PointId.create (random.Next(0, count)) ]
            @ [ for exit in exits do
                    for _ in 1 .. random.Next(1, 4) -> PointId.create (random.Next(0, count)), exit ]
            |> List.distinct

        let instruction () =
            match random.Next(0, 7) with
            | 0 -> Some(MirStoreLocal(local, unit'))
            | 1 -> Some(MirStorageDead local)
            | 2 -> Some(MirStoreField(local, [ TypeId.create 1, FieldId.create 0 ], unit'))
            | 3 -> Some(MirEvaluate unit')
            | _ -> None

        let entries =
            [ for index in 0 .. size - 1 ->
                  PointId.create index, ((if index < count then instruction () else None), ([]: MirValue list)) ]
            |> DenseMap.ofSeq PointId.value size

        let predecessors =
            edges
            |> Seq.map (fun (source, target) -> target, source)
            |> DenseMap.group PointId.value size

        let shape: MirFunctionGraph =
            { PointIds = Dictionary()
              FlowEntries = []
              FlowEdges = edges
              FlowSuccessors = edges |> DenseMap.group PointId.value size
              FlowPredecessors = predecessors
              Initializers = Map.empty
              Entry = PointId.create 0
              Exits = exits
              Predecessors = predecessors
              ExitsByPredecessor = lazy (MirFacts.exitsByPredecessor exits predecessors)
              Entries = entries
              Terminators = DenseMap.ofSeq PointId.value size [] }

        let changed =
            HashSet(
                [ for index in 0 .. count - 1 do
                      if random.Next(0, 4) = 0 then
                          PointId.create index ]
            )

        let replaced = HashSet(edges |> List.filter (fun _ -> random.Next(0, 3) = 0))
        let entered = PointId.create (random.Next(0, count))

        let changedAt point =
            point = entered || changed.Contains point

        let replacedAt at next = replaced.Contains((at, next))
        shape, count, changedAt, replacedAt, entered

    let isParameter (_: LocalId) = false

    let summary
        (stores: (PointId * MirValue * PlaceProjection list) list, _, _, mutations: (PointId * PointId * bool) list, _)
        =
        stores |> List.map (fun (point, _, path) -> point, path) |> Set.ofList, Set.ofList mutations

    [<Fact>]
    member _.``a reaching walk from several points records the union of the one-point walks``() =
        let random = Random(20261011)

        for _ in 1..400 do
            let shape, count, changedAt, replacedAt, _ = graph random

            let points = [ for index in 0 .. count - 1 -> PointId.create index ] @ shape.Exits
            let starts = points |> List.filter (fun _ -> random.Next(0, 3) = 0)

            for selection in [ []; [ FieldProjection(FieldId.create 0) ] ] do
                let shared =
                    MirStoreRecovery.reachingFrom shape isParameter changedAt replacedAt starts local selection
                    |> summary

                let union =
                    starts
                    |> List.map (fun start ->
                        MirStoreRecovery.reaching shape isParameter changedAt replacedAt start local selection
                        |> summary)
                    |> List.fold
                        (fun (stores, mutations) (s, m) -> Set.union stores s, Set.union mutations m)
                        (Set.empty, Set.empty)

                Assert.Equal(union, shared)

    [<Fact>]
    member _.``survivesExits answers as the per-exit originReaches loop in each of its cases``() =
        let random = Random(20261012)
        let cases = Dictionary<string, int>()

        let count' name =
            cases[name] <-
                (match cases.TryGetValue name with
                 | true, value -> value
                 | _ -> 0)
                + 1

        for _ in 1..3000 do
            let shape, _, changedAt, replacedAt, entered = graph random

            let reachingAt at selection =
                MirStoreRecovery.reaching shape isParameter changedAt replacedAt at local selection

            let reachingAll () =
                MirStoreRecovery.reachingFrom shape isParameter changedAt replacedAt shape.Exits local []

            let perExit =
                shape.Exits
                |> List.exists (fun exit ->
                    MirStoreRecovery.originReaches reachingAt ((=) entered) (fun _ _ -> false) exit [])

            let stores, _, _, mutations, _ = reachingAll ()

            if
                stores |> List.exists (fun (point, _, _) -> point = entered)
                || mutations |> List.exists (fun (point, _, _) -> point = entered)
            then
                count' "reached"
            elif mutations |> List.exists (fun (_, _, preserves) -> preserves) then
                count' (if perExit then "per-exit true" else "per-exit false")
            else
                count' "unreached"

            Assert.Equal(perExit, MirStoreRecovery.survivesExits reachingAll reachingAt ((=) entered) shape.Exits)

        // Every case of the split, and both answers of the per-exit fallback, occurred.
        for name in [ "reached"; "unreached"; "per-exit true"; "per-exit false" ] do
            Assert.True(cases.ContainsKey name, $"no seeded graph reached case '{name}'")

    [<Fact>]
    member _.``survivesExits keeps the depth ceiling of a long chain of preserving mutations``() =
        // 300 points in a line, each an unknown change of the local that preserves its value,
        // the store first, two exits after the last point: the recursion exceeds the depth
        // limit (256) and the answer is the per-exit loop's.
        let count = 300
        let size = count + 2
        let exits = [ PointId.create count; PointId.create (count + 1) ]

        let edges =
            [ for index in 0 .. count - 2 -> PointId.create index, PointId.create (index + 1) ]
            @ [ for exit in exits -> PointId.create (count - 1), exit ]

        let predecessors =
            edges
            |> Seq.map (fun (source, target) -> target, source)
            |> DenseMap.group PointId.value size

        let shape: MirFunctionGraph =
            { PointIds = Dictionary()
              FlowEntries = []
              FlowEdges = edges
              FlowSuccessors = edges |> DenseMap.group PointId.value size
              FlowPredecessors = predecessors
              Initializers = Map.empty
              Entry = PointId.create 0
              Exits = exits
              Predecessors = predecessors
              ExitsByPredecessor = lazy (MirFacts.exitsByPredecessor exits predecessors)
              Entries =
                [ for index in 0 .. size - 1 ->
                      PointId.create index,
                      ((if index = 0 then
                            Some(MirStoreLocal(local, unit'))
                        else
                            None),
                       ([]: MirValue list)) ]
                |> DenseMap.ofSeq PointId.value size
              Terminators = DenseMap.ofSeq PointId.value size [] }

        for entered in [ PointId.create 0; PointId.create 5; PointId.create (count - 1) ] do
            let changedAt point =
                PointId.value point > 0 && PointId.value point < count

            let replacedAt _ _ = false

            let reachingAt at selection =
                MirStoreRecovery.reaching shape isParameter changedAt replacedAt at local selection

            let perExit =
                exits
                |> List.exists (fun exit ->
                    MirStoreRecovery.originReaches reachingAt ((=) entered) (fun _ _ -> false) exit [])

            let shared =
                MirStoreRecovery.survivesExits
                    (fun () -> MirStoreRecovery.reachingFrom shape isParameter changedAt replacedAt exits local [])
                    reachingAt
                    ((=) entered)
                    exits

            Assert.Equal(perExit, shared)

    [<Fact>]
    member _.``a memoized transient walk returns the walk's facts and leaves the problem cell as the walk does``() =
        let random = Random(20261013)
        let cyclicMessage = Some "MIR061 cyclic argument sequencing temporary"

        let rule: MirRuleViolation =
            { Rule = BorrowedResultEscape BorrowEscapeWitness.unnamed
              FunctionId = FunctionId.create 1
              Location = None
              SourceLocal = None }

        for _ in 1..300 do
            let keys = random.Next(1, 6)
            let mutable next = 0

            let node load pass cyclic =
                next <- next + 1

                { Id = next
                  Load = load
                  Pass = pass
                  Cyclic = cyclic
                  Children = [] }

            let loads = ResizeArray<ModelNode>()

            let load key =
                // A load instance is reused or fresh: the walk dedups by reference.
                if loads.Count > 0 && random.Next(0, 3) = 0 then
                    loads[random.Next(0, loads.Count)]
                else
                    let created = node (Some key) false false
                    loads.Add created
                    created

            let rec value depth =
                match random.Next(0, if depth > 3 then 2 else 4) with
                | 0 -> load (random.Next(0, keys))
                | 1 -> node None true (random.Next(0, 3) = 0)
                | _ ->
                    let created = node None (random.Next(0, 2) = 0) (random.Next(0, 4) = 0)
                    created.Children <- [ for _ in 1 .. random.Next(0, 4) -> value (depth + 1) ]
                    created

            // Each temporary's one shared value; it may load itself or other temporaries.
            let temporaries = [| for _ in 1..keys -> value 0 |]

            let children (node: ModelNode) =
                match node.Load with
                | Some key -> [ temporaries[key] ]
                | None -> node.Children

            let memoCell = RecoveryProblem.create MirDiagnosticOrder.unmapped
            let walkCell = RecoveryProblem.create MirDiagnosticOrder.unmapped
            let memo = Dictionary<int, int list * bool>()
            let mutable reports = 0

            let visit (cell: BorrowRecoveryProblem) countReport (node: ModelNode) =
                if node.Pass then
                    if node.Cyclic then
                        countReport ()
                        RecoveryProblem.set cell cyclicMessage

                    [ node.Id ]
                else
                    []

            for _ in 1..20 do
                match random.Next(0, 8) with
                | 0 ->
                    RecoveryProblem.set memoCell None
                    RecoveryProblem.set walkCell None
                | 1 ->
                    RecoveryProblem.set memoCell (Some "another invariant")
                    RecoveryProblem.set walkCell (Some "another invariant")
                | 2 when random.Next(0, 4) = 0 ->
                    RecoveryProblem.setRule memoCell rule "a rule"
                    RecoveryProblem.setRule walkCell rule "a rule"
                | _ ->
                    let root =
                        if random.Next(0, 4) = 0 then
                            value 0
                        else
                            load (random.Next(0, keys))

                    let expected = BorrowArguments.preorderOnce children (visit walkCell ignore) root

                    let found =
                        BorrowArguments.memoizedWalk
                            memo
                            (fun () -> reports)
                            (fun () ->
                                reports <- reports + 1
                                RecoveryProblem.set memoCell cyclicMessage)
                            root.Load
                            (fun () ->
                                BorrowArguments.preorderOnce
                                    children
                                    (visit memoCell (fun () -> reports <- reports + 1))
                                    root)

                    Assert.Equal<int list>(expected, found)

                Assert.Equal(walkCell.Problem, memoCell.Problem)
                Assert.Equal(walkCell.Rule, memoCell.Rule)

    [<Fact>]
    member _.``speculative forks and write watches see plain registration overwrites at equal size``() =
        let conformance = ConformanceId.create 7
        let interfaceId = InterfaceId.create 3

        let registered () =
            let state = TypeNormalization.create (SemanticTypeCatalog.create [] [] [])
            TypeNormalization.completeAssociatedConstants state conformance []
            TypeNormalization.registerAssociatedConstantDefaults state interfaceId []
            state

        let overwrites: (TypeNormalization.State -> unit) list =
            [ fun state -> TypeNormalization.completeAssociatedConstants state conformance []
              fun state -> TypeNormalization.registerAssociatedConstantDefaults state interfaceId [] ]

        for overwrite in overwrites do
            let state = registered ()

            let forked, changed =
                TypeNormalization.forkSpeculative (SemanticTypeCatalog.create [] [] []) state
                |> Option.get

            Assert.False(changed ())
            overwrite forked
            Assert.True(changed ())

            let watched = registered ()
            let watchChanged = TypeNormalization.watchWrites watched

            try
                Assert.False(watchChanged ())
                overwrite watched
                Assert.True(watchChanged ())
            finally
                TypeNormalization.endWatch watched

    [<Fact>]
    member _.``interface buckets list each origin's rules of one interface in registration order``() =
        let random = Random(20261014)

        for _ in 1..100 do
            let state = TypeNormalization.create (SemanticTypeCatalog.create [] [] [])

            // The model: per id its origin (fixed at first registration) and current interface.
            let order = ResizeArray<ConformanceId * TypeNormalization.RuleOrigin>()
            let interfaces = Dictionary<ConformanceId, InterfaceId>()

            for _ in 1..40 do
                let id = ConformanceId.create (random.Next(0, 25))
                let interfaceId = InterfaceId.create (random.Next(0, 4))

                let origin =
                    if random.Next(0, 2) = 0 then
                        TypeNormalization.ImportedRule
                    else
                        TypeNormalization.DeclaredRule

                TypeNormalization.registerRule
                    state
                    origin
                    { ConformanceId = id
                      Parent = None
                      Parameters = []
                      Target = TypeId.create 1
                      InterfaceId = interfaceId
                      Arguments = []
                      Prerequisites = []
                      AssociatedTypes = None }

                if not (interfaces.ContainsKey id) then
                    order.Add((id, origin))

                interfaces[id] <- interfaceId

                for queried in 0..3 do
                    let queried = InterfaceId.create queried

                    for origin in [ TypeNormalization.ImportedRule; TypeNormalization.DeclaredRule ] do
                        let expected =
                            order
                            |> Seq.filter (fun (id, ruleOrigin) -> ruleOrigin = origin && interfaces[id] = queried)
                            |> Seq.map fst
                            |> Seq.toList

                        Assert.Equal<ConformanceId list>(
                            expected,
                            TypeNormalization.interfaceRules state origin queried |> Seq.toList
                        )

    // The plain-target skip (T4.11(c)): a rule whose target has a shape matches a different
    // subject of that shape through matchShape, so the skip must keep it; only a target with
    // no shape and no rule parameter matches nothing but itself.
    [<Fact>]
    member _.``a rule with a shaped or parameter target still proves a different subject``() =
        let module' =
            "module Main; type Check = func(value: i32): bool; export func Main(): i32 { return 42; }"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())
            |> Helpers.get

        let builtins = Helpers.builtins module'.Context

        let contract =
            module'.Types
            |> List.pick (fun value ->
                match value.Kind with
                | CallableType contract -> Some contract
                | _ -> None)

        let catalog =
            SemanticTypeCatalog.create module'.Types module'.FixedArrays module'.TypeConstructors

        let next = ref 900000

        let fresh () =
            next.Value <- next.Value + 1
            TypeId.create next.Value

        let i32, bool = builtins.I32, builtins.Bool

        // Each shape twice: the rule's target and a different subject of the same shape.
        let tuple () =
            let id = fresh ()
            SemanticTypeCatalog.registerTupleIdentity catalog id [ i32; bool ]
            id

        let callable () =
            let id = fresh ()
            SemanticTypeCatalog.registerCallableIdentity catalog id contract
            id

        let array () =
            let id = fresh ()

            SemanticTypeCatalog.registerFixedArray
                catalog
                { TypeId = id
                  ElementTypeId = i32
                  Length = KnownExtent 2UL }

            id

        let failureSet () =
            let id = fresh ()
            SemanticTypeCatalog.registerFailureSetIdentity catalog id [ i32 ]
            id

        let parameter = fresh ()

        // (name, target, subject, the target's shape is plain, the subject is proved)
        let cases =
            [ "tuple", tuple (), tuple (), false, true
              "callable", callable (), callable (), false, true
              "fixed array", array (), array (), false, true
              // A one-member set matches its member (matchShape's failure-set arm).
              "failure set", failureSet (), i32, false, true
              "parameter", parameter, bool, true, true
              "plain, other subject", i32, bool, true, false
              "plain, same subject", i32, i32, true, true ]

        for name, target, subject, plain, proves in cases do
            Assert.True((TypeNormalization.plainShape catalog target = plain), $"{name}: plain shape")
            Assert.True(((target = subject) = (name = "plain, same subject")), $"{name}: subject differs")
            let state = TypeNormalization.create catalog
            let interfaceId = InterfaceId.create 900001

            TypeNormalization.registerRule
                state
                TypeNormalization.DeclaredRule
                { ConformanceId = ConformanceId.create 1
                  Parent = None
                  Parameters =
                    if target = parameter then
                        [ { TypeId = parameter
                            Name = "T"
                            Kind = ConcreteTypeKind } ]
                    else
                        []
                  Target = target
                  InterfaceId = interfaceId
                  Arguments = []
                  Prerequisites = []
                  AssociatedTypes = None }

            let proof =
                TypeNormalization.provesPrerequisites
                    state
                    module'.Context
                    []
                    Map.empty
                    [ { Subject = subject
                        InterfaceId = interfaceId
                        Arguments = [] } ]

            Assert.True((proof.Value = proves), $"{name}: proved {proof.Value}")

            // The direct match agrees: the skip removes only rules matchHead rejects.
            let direct =
                TypeNormalization.matchConformance state module'.Context (ConformanceId.create 1) subject []

            Assert.True((direct.Value.IsSome = proves), $"{name}: matched {direct.Value.IsSome}")

    // Under a reconstruction every rule's target pair is matched and charged: the skip is off.
    [<Fact>]
    member _.``a reconstruction charges the match work of every same-interface rule``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context
        let catalog = SemanticTypeCatalog.create [] [] []
        let state = TypeNormalization.create catalog
        let interfaceId = InterfaceId.create 900001

        for index in 1..3 do
            TypeNormalization.registerRule
                state
                TypeNormalization.ImportedRule
                { ConformanceId = ConformanceId.create index
                  Parent = None
                  Parameters = []
                  Target = builtins.I32
                  InterfaceId = interfaceId
                  Arguments = []
                  Prerequisites = []
                  AssociatedTypes = None }

        let reconstruction = TypeNormalization.beginReconstruction state Set.empty [] []

        let proof =
            TypeNormalization.provesPrerequisites
                state
                context
                []
                Map.empty
                [ { Subject = builtins.Bool
                    InterfaceId = interfaceId
                    Arguments = [] } ]

        Assert.False(proof.Value)
        // One target pair popped and charged per rule, none matched.
        Assert.Equal(3, TypeNormalization.matchWork reconstruction)
