// What this file is:
// Contract tests for the binder's query nodes (PERF-IDENTITY-001 T4.7).
// What it does:
// Pins today's cross-body fact behavior as edit scripts (a before and an after program,
// each bound clean), body-overlay isolation and the defects the overlay removes.
// Why and how:
// A small authenticated Kernel fixture uses the ordinary binder in process. Each fact
// script states which other function's diagnostic or contract an edit must change, so
// FRONT2's incremental comparator can replay the same pair through reuse.
namespace Buk.Tests

open System
open System.Collections.Generic
open System.IO
open Buk.Base
open Buk.Semantics
open Xunit

[<Trait("Slice", "semantics"); Trait("Category", "BinderNodes")>]
type FrozenImportStoreTests() =
    [<Theory>]
    [<InlineData("set")>]
    [<InlineData("add")>]
    [<InlineData("offer")>]
    [<InlineData("remove")>]
    [<InlineData("clear")>]
    member _.``frozen import maps isolate declaration writes rollback and replay``(operation: string) =
        let origin = LayerMap<int, string>(LayerScope())
        origin.Add(1, "one")
        origin.Add(2, "two")
        let bottom = origin.Share()
        let leftScope = LayerScope()
        let left = LayerMap(leftScope, bottom)
        let right = LayerMap(LayerScope(), bottom)
        Assert.Same(left.Keys, right.Keys)

        let mutate (map: LayerMap<int, string>) =
            match operation with
            | "set" -> map[1] <- "changed"
            | "add" -> map.Add(3, "three")
            | "offer" -> map.Offer(3, "three")
            | "remove" -> map.Remove 1 |> ignore
            | "clear" -> map.Clear()
            | _ -> invalidOp "unknown map operation"

        let entries (map: LayerMap<int, string>) =
            map |> Seq.map (fun pair -> pair.Key, pair.Value) |> Seq.toArray

        let initial = entries right
        leftScope.Speculate(fun () -> mutate left)
        Assert.Equal<(int * string) array>(initial, entries left)
        Assert.Equal<(int * string) array>(initial, entries right)
        let oracle = LayerMap<int, string>(LayerScope())
        oracle.Add(1, "one")
        oracle.Add(2, "two")
        mutate oracle
        mutate left
        Assert.Equal<(int * string) array>(entries oracle, entries left)
        Assert.NotSame(left.Keys, right.Keys)
        Assert.Equal<(int * string) array>(initial, entries right)

        origin[1] <- "producer changed"
        Assert.Equal("one", right[1])
        let replay = LayerMap(LayerScope(), bottom)
        (replay :> ILayerStore).Replay(MapSet(RootStore 0, box 2, box "replayed"), id)
        Assert.Equal("replayed", replay[2])
        Assert.Equal("two", right[2])

    [<Fact>]
    member _.``frozen import lists isolate append replacement clear rollback and replay``() =
        let origin = LayerList<int>(LayerScope(), [ 1; 2 ])
        let bottom = origin.Share()
        let scope = LayerScope()
        let left = LayerList(scope, bottom)
        let right = LayerList(LayerScope(), bottom)

        scope.Speculate(fun () ->
            left.Add 3
            left.AddRange [ 4; 5 ]
            left[0] <- 9
            left.Clear())

        Assert.Equal<int array>([| 1; 2 |], left.ToArray())
        left.Add 3
        left[0] <- 9
        Assert.Equal<int array>([| 9; 2; 3 |], left.ToArray())
        Assert.Equal<int array>([| 1; 2 |], right.ToArray())
        origin.Clear()
        (left :> ILayerStore).Replay(ListAdd(RootStore 0, box 4), id)
        Assert.Equal<int array>([| 9; 2; 3; 4 |], left.ToArray())
        Assert.Equal<int array>([| 1; 2 |], right.ToArray())

    [<Fact>]
    member _.``scope fork isolates map set and list writes at the same locators``() =
        let scope = LayerScope()
        let map = LayerMap<int, string>(scope)
        map.Add(1, "one")
        let set = LayerSet<int>(scope)
        set.Add 7 |> ignore
        let list = LayerList<int>(scope, [ 1; 2 ])
        let fork = scope.Fork()
        let forkMap = fork.Forked map
        let forkSet = fork.Forked set
        let forkList = fork.Forked list
        Assert.Equal((map :> ILayerStore).Locator, (forkMap :> ILayerStore).Locator)
        Assert.Equal((set :> ILayerStore).Locator, (forkSet :> ILayerStore).Locator)
        Assert.Equal((list :> ILayerStore).Locator, (forkList :> ILayerStore).Locator)
        Assert.Same(forkMap, fork.Resolve((map :> ILayerStore).Locator, id))
        forkMap[1] <- "fork"
        forkMap.Add(2, "two")
        forkSet.Add 8 |> ignore
        forkSet.Remove 7 |> ignore
        forkList.Add 3
        forkList[0] <- 9
        Assert.Equal("one", map[1])
        Assert.False(map.ContainsKey 2)
        Assert.True(set.Contains 7)
        Assert.False(set.Contains 8)
        Assert.Equal<int array>([| 1; 2 |], list.ToArray())
        Assert.Equal("fork", forkMap[1])
        Assert.Equal("two", forkMap[2])
        Assert.False(forkSet.Contains 7)
        Assert.True(forkSet.Contains 8)
        Assert.Equal<int array>([| 9; 2; 3 |], forkList.ToArray())

    [<Fact>]
    member _.``scope fork rebinds child stores under the forked parent``() =
        let scope = LayerScope()
        let parent = LayerMap<string, LayerList<int>>(scope)
        let child = LayerList<int>(scope, [ 5 ])
        parent.Add("a", child)
        let fork = scope.Fork()
        let forkParent = fork.Forked parent
        let forkChild = forkParent["a"]
        Assert.NotSame(child, forkChild)
        Assert.Equal<int array>([| 5 |], forkChild.ToArray())
        Assert.Equal((child :> ILayerStore).Locator, (forkChild :> ILayerStore).Locator)
        Assert.Same(forkChild, fork.Resolve((forkChild :> ILayerStore).Locator, id))
        forkChild.Add 6
        Assert.Equal<int array>([| 5; 6 |], forkChild.ToArray())
        Assert.Equal<int array>([| 5 |], child.ToArray())

    [<Fact>]
    member _.``logged fork writes replay into the canonical scope by locator``() =
        let scope = LayerScope()
        let map = LayerMap<int, string>(scope)
        map.Add(1, "one")
        let fork = scope.Fork()
        let forkMap = fork.Forked map
        fork.LogWrites <- true
        fork.BeginBody()
        forkMap.Add(2, "two")
        forkMap[1] <- "changed"
        let context = SemanticContext.create ()
        let touches = fork.EndBody(context, context)
        Assert.Equal("one", map[1])
        Assert.False(map.ContainsKey 2)

        for event in touches do
            match event with
            | Wrote(MapAdd(store, _, _) as write)
            | Wrote(MapSet(store, _, _) as write) -> scope.Resolve(store, id).Replay(write, id)
            | _ -> ()

        Assert.Equal("changed", map[1])
        Assert.Equal("two", map[2])

[<Trait("Slice", "semantics"); Trait("Category", "BinderNodes")>]
type BinderNodeTests() =
    let prefix =
        "module Main; export union Never {} export union Result[T,E] { Ok(T), Err(E) } enum ReadError { Missing } "

    let bind source =
        Helpers.bindKernelFixture (Helpers.semanticContext ()) (prefix + source)

    let accepted source =
        match bind source with
        | Ok program -> program
        | Error problems ->
            problems
            |> List.map (fun problem -> $"{problem.Id} {problem.Message}")
            |> String.concat "; "
            |> failwithf "expected an admitted program: %s"

    let problems source =
        match bind source with
        | Ok _ -> []
        | Error problems -> problems |> List.map (fun problem -> problem.Id, problem.Message)

    // A balanced addition tree of `leaves` ones: evaluating it charges the constant
    // budget about two visits per leaf at a depth the evaluator admits, and its value
    // is `leaves`, so `tree - (leaves - 1)` is an expensive way to write 1.
    let sumTree leaves =
        let rec build count =
            if count = 1 then
                "1"
            else
                $"({build (count / 2)} + {build (count - count / 2)})"

        build leaves

    // One bind at `jobs` observing the canonical constant-budget balance (the Meta
    // owner's Remaining) after each committed body: the trajectory the R87 proof
    // compares across widths, beside the result fingerprint and diagnostic ids.
    // `merges` counts canonical work replays, one per accepted worker merge, so a
    // width run that silently refused every task cannot pass for the wrong reason.
    let bindBalances (jobs: int) (source: string) =
        let tree =
            Helpers.parse ((prefix + source).Replace("module Main;", "module Std.Kernel;"))

        let trajectory = ResizeArray<string * int>()
        let mutable merges = 0

        let execution: BodyExecutionInputs =
            { Workers = WorkerBudget.shared
              Jobs = jobs
              Cancellation = System.Threading.CancellationToken.None
              CheckWork = ignore
              WorkerWork =
                BodyExecutionInputs.workerWork "inference-work" 1000000 System.Threading.CancellationToken.None
              ReplayWork = fun _ -> merges <- merges + 1 }

        let result =
            Binding.bindPackageModuleObservingWithWork
                (fun state product ->
                    trajectory.Add(product.Header.Name, (ConstantBinding.budget state.ConstantState).Remaining))
                None
                execution
                "Buk.Std.Kernel"
                (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                (Helpers.semanticContext ())
                tree

        let errors =
            match result with
            | Ok _ -> []
            | Error problems -> problems |> List.map (fun problem -> problem.Id)

        StructuralFingerprint.ofValue result, errors, List.ofSeq trajectory, merges

    let readA =
        "func ReadA(code: i32): i32 fails ReadError { if code < 0 { fail ReadError.Missing; } return code; } "

    let failureMembers (program: ExecutableProgram) name =
        let function' =
            program.Module.Functions
            |> List.append (program.Module.FunctionTemplates |> List.map _.Function)
            |> List.find (fun function' -> function'.Name = name)

        function'.FailureType

    // The products of one package binding of a Kernel-renamed program, in commit order, with
    // the catalog and frontier that spell their keys (R67 iii).
    let tryObserve (text: string) =
        let products = ResizeArray<BinderNodes.BodyProduct>()
        let mutable spelling = None
        let tree = text.Replace("module Main;", "module Std.Kernel;") |> Helpers.parse

        Binding.bindPackageModuleObserving
            (fun state product ->
                products.Add product
                spelling <- Some(state.TypeCatalog, state.Layers.Frontier.Value))
            None
            "Buk.Std.Kernel"
            (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
            (Helpers.semanticContext ())
            tree
        |> Result.map (fun _ ->
            spelling
            |> Option.map (fun (catalog, frontier) -> List.ofSeq products, catalog, frontier))

    let observe source =
        match tryObserve (prefix + source) with
        | Ok(Some observed) -> observed
        | Ok None -> failwith "expected a program with bodies"
        | Error problems ->
            problems
            |> List.map (fun problem -> $"{problem.Id} {problem.Message}")
            |> String.concat "; "
            |> failwithf "expected an admitted program: %s"

    let spell (products, catalog, frontier) =
        products
        |> List.map (fun product -> product, BinderNodes.spellEntries catalog frontier product)

    // Every identity a bound function names, through the one rewriter.
    let identities (function': BoundFunction) =
        let seen = ResizeArray<IdentityClaim>()

        let record claim value =
            seen.Add claim
            value

        BoundRewrite.function'
            { Type = fun value -> record (IdentityClaim.ofType value) value
              Field = fun value -> record (IdentityClaim.ofField value) value
              Case = fun value -> record (IdentityClaim.ofCase value) value
              Function = fun value -> record (IdentityClaim.ofFunction value) value
              Body = fun value -> record (IdentityClaim.ofBody value) value
              Local = fun value -> record (IdentityClaim.ofLocal value) value
              Cleanup = fun value -> record (IdentityClaim.ofCleanup value) value
              Interface = fun value -> record (IdentityClaim.ofInterface value) value
              Conformance = fun value -> record (IdentityClaim.ofConformance value) value
              Range = id }
            function'
        |> ignore

        List.ofSeq seen

    // The rewrite through a commit map: declaration-layer identities stay, overlay ones must be
    // mapped (fail closed).
    let through (frontier: SemanticContext) (map: Dictionary<IdentityClaim, IdentityClaim>) =
        let translate claim =
            if claim.Value < SemanticContext.next claim.Domain frontier then
                claim.Value
            else
                match map.TryGetValue claim with
                | true, target -> target.Value
                | _ -> failwithf "unmapped overlay identity %s %d" (IdentityClaim.domainName claim.Domain) claim.Value

        { Type = fun value -> TypeId.create (translate (IdentityClaim.ofType value))
          Field = fun value -> FieldId.create (translate (IdentityClaim.ofField value))
          Case = fun value -> CaseId.create (translate (IdentityClaim.ofCase value))
          Function = fun value -> FunctionId.create (translate (IdentityClaim.ofFunction value))
          Body = fun value -> BodyId.create (translate (IdentityClaim.ofBody value))
          Local = fun value -> LocalId.create (translate (IdentityClaim.ofLocal value))
          Cleanup = fun value -> CleanupId.create (translate (IdentityClaim.ofCleanup value))
          Interface = fun value -> InterfaceId.create (translate (IdentityClaim.ofInterface value))
          Conformance = fun value -> ConformanceId.create (translate (IdentityClaim.ofConformance value))
          Range = id }

    // R67 (iii)(a), R83: re-committing every product of a bind, in commit order, into a target
    // whose frontier is shifted maps every identity by exactly the shift (shift-exactness), and
    // every overlay identity a bound function names is claimed by its product's touch closure
    // (claim completeness). Returns the violations.
    let recommitViolations (products: BinderNodes.BodyProduct list, catalog, frontier) =
        let shift = 1000
        let target = BinderNodes.commitTarget (SemanticContext.shifted shift frontier)
        let violations = ResizeArray<string>()

        for product, spelling in spell (products, catalog, frontier) do
            let map = BinderNodes.replayCommit target spelling product
            let name = product.Header.Name

            for KeyValue(source, mapped) in map do
                if source.Domain <> mapped.Domain || source.Value + shift <> mapped.Value then
                    violations.Add
                        $"{name}: {IdentityClaim.domainName source.Domain} {source.Value} -> {IdentityClaim.domainName mapped.Domain} {mapped.Value}"

            for function' in product.Function :: (product.Thunks |> List.map (fun (thunk, _, _) -> thunk)) do
                for claim in identities function' |> List.distinct do
                    if
                        claim.Value >= SemanticContext.next claim.Domain frontier
                        && not (map.ContainsKey claim)
                    then
                        violations.Add $"{name}: unclaimed {IdentityClaim.domainName claim.Domain} {claim.Value}"

        List.ofSeq violations

    let overlay =
        readA
        + "func Pair(code: i32): (i64, bool) { return (1, code < 0); } "
        + "func Apply[T](value: T, take callback: (func (T): i32 fails ReadError)): i32 fails ReadError { return try callback(value); } "
        + "func H(code: i32): i32 fails ReadError { let pair: (i64, bool) = Pair(code); return try Apply(code, |item| try ReadA(item + code)); } "
        + "func K(code: i32): i32 fails ReadError { let first: (i64, bool) = Pair(code); return try Apply(first.1, |flag| try ReadA(code)); } "
        + "export func Main(): i32 { return H(-1) catch { error: ReadError => K(1) catch { again: ReadError => 42, }, }; }"

    [<Theory>]
    [<InlineData("overlay")>]
    [<InlineData("inference")>]
    [<InlineData("constant")>]
    [<InlineData("failure")>]
    member _.``ordinary binding equals the complete captured body oracle``(scenario: string) =
        let source =
            match scenario with
            | "overlay" -> overlay
            | "inference" ->
                readA
                + "func Apply(take callback: (func (i32): i32 fails ReadError), value: i32): i32 fails ReadError { return try callback(value); } "
                + "func H(code: i32): i32 fails { return try Apply(|item| try ReadA(item + code), code); } "
                + "export func Main(): i32 { return H(-1) catch { error: ReadError => 42, }; }"
            | "constant" ->
                "const Count: usize = 2; func Keep[T](take value: T): T { return value; } "
                + "export func Main(): i32 { let values = [Keep(20); Count]; return values[0] + 2; }"
            | "failure" ->
                "func Bad(): i32 { let pair = (1, true); return Missing(pair.0); } "
                + "export func Main(): i32 { return Bad(); }"
            | _ -> invalidOp "unknown recording scenario"

        let tree =
            Helpers.parse ((prefix + source).Replace("module Main;", "module Std.Kernel;"))

        let authority = Helpers.canonicalStdAuthority "Buk.Std.Kernel"
        let products = ResizeArray<BinderNodes.BodyProduct>()

        let observed =
            Binding.bindPackageModuleObserving
                (fun _ product -> products.Add product)
                None
                "Buk.Std.Kernel"
                authority
                (Helpers.semanticContext ())
                tree

        let ordinary =
            Binding.bindPackageModule "Buk.Std.Kernel" None None authority (Helpers.semanticContext ()) tree

        Assert.Equal(StructuralFingerprint.ofValue observed, StructuralFingerprint.ofValue ordinary)

        if scenario = "failure" then
            match ordinary with
            | Error problems -> Assert.Contains(problems, fun problem -> problem.Message.Contains "Missing")
            | Ok _ -> failwith "missing callee was admitted"
        else
            observed |> Helpers.get |> ignore
            Assert.NotEmpty products

            if scenario = "overlay" || scenario = "inference" then
                Assert.Contains(products, fun product -> not (Array.isEmpty product.Touches))

    [<Theory>]
    [<InlineData("overlay")>]
    [<InlineData("inference")>]
    [<InlineData("constant")>]
    [<InlineData("failure")>]
    [<InlineData("crossing")>]
    [<InlineData("fanout")>]
    [<InlineData("constpressure")>]
    [<InlineData("typeadopt")>]
    [<InlineData("failmerge")>]
    [<InlineData("failpenultimate")>]
    [<InlineData("nestedadopt")>]
    member _.``private worker bodies merge to the serial bind at every job count``(scenario: string) =
        // T5.2 fork/merge behavioral proof: bodies bind privately on worker forks at
        // width and merge canonically; the result (module fingerprint, diagnostics, and
        // the total work the canonical caller accounts) is the serial bind's at every
        // job count. The test execution counts canonical checks directly and sums
        // replayed charges, the same amounts the live executor would charge at merge.
        let bindJobs (jobs: int) (source: string) =
            let tree =
                Helpers.parse ((prefix + source).Replace("module Main;", "module Std.Kernel;"))

            let authority = Helpers.canonicalStdAuthority "Buk.Std.Kernel"
            let mutable charged = 0L

            let execution: BodyExecutionInputs =
                { Workers = WorkerBudget.shared
                  Jobs = jobs
                  Cancellation = System.Threading.CancellationToken.None
                  CheckWork = fun () -> charged <- charged + 1L
                  WorkerWork =
                    BodyExecutionInputs.workerWork "inference-work" 1000000 System.Threading.CancellationToken.None
                  ReplayWork =
                    fun charges ->
                        for charge in charges do
                            charged <- charged + charge.Amount }

            let result =
                Binding.bindPackageModuleWithWork
                    None
                    execution
                    "Buk.Std.Kernel"
                    None
                    None
                    authority
                    (Helpers.semanticContext ())
                    tree

            StructuralFingerprint.ofValue result,
            charged,
            (match result with
             | Ok _ -> true
             | Error _ -> false)

        let source =
            match scenario with
            | "overlay" -> overlay
            | "inference" ->
                readA
                + "func Apply(take callback: (func (i32): i32 fails ReadError), value: i32): i32 fails ReadError { return try callback(value); } "
                + "func H(code: i32): i32 fails { return try Apply(|item| try ReadA(item + code), code); } "
                + "export func Main(): i32 { return H(-1) catch { error: ReadError => 42, }; }"
            | "constant" ->
                "const Count: usize = 2; const Width: usize = Count + 1; func Keep[T](take value: T): T { return value; } "
                + "func First(): i32 { let values = [Keep(20); Count]; return values[0]; } "
                + "func Second(): i32 { let values = [Keep(1); Width]; return values[0] + First(); } "
                + "export func Main(): i32 { return Second() + 1; }"
            | "failure" ->
                "func Bad(): i32 { let pair = (1, true); return Missing(pair.0); } "
                + "func Good(): i32 { let pair = (2, false); return pair.0; } "
                + "export func Main(): i32 { return Bad() + Good(); }"
            | "crossing" ->
                "@must_drop @no_suspend struct Resource { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { } } "
                + "func Consume(take value: Resource): i32 { use held = take value; return held.Value; } "
                + "func Add(value: i32): i32 suspends [noalloc, no_panic, no_trap] { return value; } "
                + "func Cross(take held: Resource): i32 { let step = await Add(2); return step + Consume(take held); } "
                + "func Plain(code: i32): (i64, bool) { return (1, code < 0); } "
                + "export func Main(): i32 { let pair = Plain(1); if pair.1 { return 0; } return Cross(Resource { Value: 40 }); }"
            | "fanout" ->
                [ 0..31 ]
                |> List.map (fun index ->
                    $"func Value{index}(code: i32): (i64, bool) {{ return ({index}, code < 0); }}")
                |> String.concat " "
                |> fun functions ->
                    functions
                    + " export func Main(): i32 { let pair = Value7(1); if pair.1 { return 0; } return 42; }"
            | "typeadopt" ->
                // Two bodies each adopt the same new type application: the adoption's
                // attached demand/request writes are consequences of that creation, so
                // the second body's copies must not replay into the first's entries.
                // (CrateX, not Box: Box is a reserved builtin name, SEM041.)
                "struct CrateX[T] { Value: T; } "
                + "func First(): i32 { let b = CrateX[i32] { Value: 20 }; return b.Value; } "
                + "func Second(): i32 { let b = CrateX[i32] { Value: 22 }; return b.Value; } "
                + "export func Main(): i32 { return First() + Second(); }"
            | "constpressure" ->
                // Many bodies demand the same constant extents through deep nested
                // arrays: duplicate private constant computation must not change the
                // canonical budget's accepted work, diagnostics or results. A receipt
                // the canonical balance no longer admits refuses the merge, so any
                // outcome-relevant divergence falls back to the fresh serial owner.
                [ 0..23 ]
                |> List.map (fun index ->
                    $"func Body{index}(): i32 {{ let big: i64 = 1; return Use([[[[[[[big; Count]; Count]; Count]; Count]; Count]; Count]; Count]); }}")
                |> String.concat " "
                |> fun functions ->
                    "const Count: usize = 1; func Use[T](value: T): i32 { return 42; } "
                    + functions
                    + " export func Main(): i32 { return Body0() + Body23(); }"
            | "failmerge" ->
                // A body that fails after creating a shared constant extent leaves its
                // partial canonical writes unregistered, exactly as in retained replay:
                // no later worker product may merge (its private copy of that creation
                // would replay into the failed body's entries), so it binds fresh.
                "const Count: usize = 2; func First(): i32 { return 1; } "
                + "func Bad(): i32 { let values: [i32; Count] = [20; Count]; return Missing(values[0]); } "
                + "func Second(): i32 { let values: [i32; Count] = [20; Count]; return values[0] + First(); } "
                + "export func Main(): i32 { return Second() + 1; }"
            | "failpenultimate" ->
                // The failure sits in the second-to-last body: only Main follows it, and
                // Main demands the same shared extent creation, so a merge admitted after
                // the failure would replay into the failed body's unregistered entries.
                "const Count: usize = 2; "
                + "func First(): i32 { let values: [i32; Count] = [20; Count]; return values[0]; } "
                + "func Second(): i32 { return First() + 1; } "
                + "func Bad(): i32 { let values: [i32; Count] = [20; Count]; return Missing(values[0]); } "
                + "export func Main(): i32 { let values: [i32; Count] = [20; Count]; return values[0] + Second(); }"
            | "nestedadopt" ->
                // BINDER-PARALLEL-REPLAY-001 (C11, CMP001): A creates Span[CrateX]; B's
                // instantiation of Fill[CrateX] creates the same shape while the application
                // entry is still being created. The shape's adoption writes are consequences of
                // the shape entry, so B's merge skips them with it instead of replaying a
                // duplicate application into A's.
                "struct CrateX { Value: i32; } "
                + "func Fill[T](items: List[T]): Span[T] { return items.AsSpan(); } "
                + "func A(items: List[CrateX]): usize { let s = items.AsSpan(); return s.Count(); } "
                + "func B(items: List[CrateX]): usize { let s = Fill[CrateX](items); return s.Count(); } "
                + "export func Main(): i32 { return 42; }"
            | _ -> invalidOp "unknown merge scenario"

        let serial = bindJobs 1 source
        let _, _, serialOk = serial

        // Only the failure scenarios bind to diagnostics; an Ok scenario that quietly
        // became an error bind would compare equal at every width for the wrong reason.
        let expectOk =
            scenario <> "failure"
            && scenario <> "failmerge"
            && scenario <> "failpenultimate"

        Assert.Equal(expectOk, serialOk)

        for jobs in [ 2; 8 ] do
            Assert.Equal(serial, bindJobs jobs source)

    [<Fact>]
    member _.``work capacity crosses at the same first unit at every job count``() =
        // The canonical merge decides capacity: a worker whose own recorded work exceeds
        // the limit is incomplete and its body binds fresh, and an accepted task's
        // charges replay unit by unit in header order, so the first crossing (and the
        // largest admitted limit) is the serial bind's at every width.
        let functions =
            [ 0..15 ]
            |> List.map (fun index ->
                $"func Body{index}(): i32 {{ let big: i64 = 1; return Use([[[[big; Count]; Count]; Count]; Count]); }}")
            |> String.concat " "

        let source =
            "module Main; const Count: usize = 1; func Use[T](value: T): i32 { return 42; } "
            + functions
            + " export func Main(): i32 { return Body0() + Body15(); }"

        let bindCapped (jobs: int) (maximum: int64) =
            let tree = Helpers.parse (source.Replace("module Main;", "module Std.Kernel;"))

            let mutable count = 0L

            let chargeOne () =
                count <- count + 1L

                if count > maximum then
                    raise (InvalidOperationException $"capacity-at-{count}")

            let execution: BodyExecutionInputs =
                { Workers = WorkerBudget.shared
                  Jobs = jobs
                  Cancellation = System.Threading.CancellationToken.None
                  CheckWork = chargeOne
                  WorkerWork =
                    BodyExecutionInputs.workerWork
                        "inference-work"
                        (int maximum)
                        System.Threading.CancellationToken.None
                  ReplayWork =
                    fun charges ->
                        for charge in charges do
                            for _ in 1L .. charge.Amount do
                                chargeOne () }

            try
                Binding.bindPackageModuleWithWork
                    None
                    execution
                    "Buk.Std.Kernel"
                    None
                    None
                    (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                    (Helpers.semanticContext ())
                    tree
                |> Helpers.get
                |> ignore

                Ok count
            with :? InvalidOperationException as error ->
                Error error.Message

        let total =
            match bindCapped 1 1000000L with
            | Ok total -> total
            | Error message -> failwithf "uncapped serial bind crossed capacity: %s" message

        Assert.True(total > 16L, $"expected per-body inference work, measured {total}")

        for jobs in [ 1; 2; 8 ] do
            Assert.Equal(Ok total, bindCapped jobs total)
            Assert.Equal(Error $"capacity-at-{total}", bindCapped jobs (total - 1L))
            Assert.Equal(Error $"capacity-at-{total / 2L + 1L}", bindCapped jobs (total / 2L))

    [<Fact>]
    member _.``cancellation aborts worker and serial binds and a retry binds clean``() =
        let source = overlay

        let bindWith (jobs: int) (token: System.Threading.CancellationToken) =
            let tree =
                Helpers.parse ((prefix + source).Replace("module Main;", "module Std.Kernel;"))

            let execution: BodyExecutionInputs =
                { Workers = WorkerBudget.shared
                  Jobs = jobs
                  Cancellation = token
                  CheckWork = fun () -> token.ThrowIfCancellationRequested()
                  WorkerWork = BodyExecutionInputs.workerWork "inference-work" 1000000 token
                  ReplayWork = fun _ -> token.ThrowIfCancellationRequested() }

            Binding.bindPackageModuleWithWork
                None
                execution
                "Buk.Std.Kernel"
                None
                None
                (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                (Helpers.semanticContext ())
                tree

        for jobs in [ 1; 2; 8 ] do
            use cancelled = new System.Threading.CancellationTokenSource()
            cancelled.Cancel()

            let failure = Record.Exception(fun () -> bindWith jobs cancelled.Token |> ignore)

            Assert.True(
                failure :? System.OperationCanceledException,
                $"jobs {jobs} raised {failure} instead of cancellation"
            )

            bindWith jobs System.Threading.CancellationToken.None |> Helpers.get |> ignore

    // RF-3 (REVFRONT-r1): cancellation that lands while bodies are binding, not before:
    // a shared check counter cancels the token from inside worker checks (width) or the
    // canonical check (serial), and from inside the first canonical merge replay. The
    // bind aborts as OperationCanceledException at every width, and a retry at the same
    // width binds the serial result (no fork or worker-budget state stays poisoned).
    [<Fact>]
    member _.``mid-bind cancellation aborts at width and a retry at width binds clean``() =
        let source = overlay

        let bindWith (execution: BodyExecutionInputs) =
            Binding.bindPackageModuleWithWork
                None
                execution
                "Buk.Std.Kernel"
                None
                None
                (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                (Helpers.semanticContext ())
                (Helpers.parse ((prefix + source).Replace("module Main;", "module Std.Kernel;")))

        let plain (jobs: int) : BodyExecutionInputs =
            { Workers = WorkerBudget.shared
              Jobs = jobs
              Cancellation = System.Threading.CancellationToken.None
              CheckWork = ignore
              WorkerWork =
                BodyExecutionInputs.workerWork "inference-work" 1000000 System.Threading.CancellationToken.None
              ReplayWork = ignore }

        let serial = StructuralFingerprint.ofValue (bindWith (plain 1))

        // Cancellation from the checks themselves: counting worker checks at width (so
        // the token lands during the parallel body phase) and canonical checks serially.
        for jobs in [ 1; 2; 8 ] do
            use cancelling = new System.Threading.CancellationTokenSource()
            let mutable checks = 0

            let counted () =
                if System.Threading.Interlocked.Increment(&checks) = 32 then
                    cancelling.Cancel()

            let execution: BodyExecutionInputs =
                { Workers = WorkerBudget.shared
                  Jobs = jobs
                  Cancellation = cancelling.Token
                  CheckWork =
                    fun () ->
                        if jobs = 1 then
                            counted ()

                        cancelling.Token.ThrowIfCancellationRequested()
                  WorkerWork =
                    fun () ->
                        let capture =
                            BodyExecutionInputs.workerWork "inference-work" 1000000 cancelling.Token ()

                        { Check =
                            fun () ->
                                counted ()
                                capture.Check()
                          Charges = capture.Charges }
                  ReplayWork = fun _ -> cancelling.Token.ThrowIfCancellationRequested() }

            let failure = Record.Exception(fun () -> bindWith execution |> ignore)

            Assert.True(
                failure :? System.OperationCanceledException,
                $"jobs {jobs} raised {failure} after {checks} checks instead of mid-bind cancellation"
            )

            Assert.Equal(serial, StructuralFingerprint.ofValue (bindWith (plain jobs)))

        // Cancellation from the first canonical merge replay, at width only.
        for jobs in [ 2; 8 ] do
            use cancelling = new System.Threading.CancellationTokenSource()

            let execution: BodyExecutionInputs =
                { Workers = WorkerBudget.shared
                  Jobs = jobs
                  Cancellation = cancelling.Token
                  CheckWork = fun () -> cancelling.Token.ThrowIfCancellationRequested()
                  WorkerWork = BodyExecutionInputs.workerWork "inference-work" 1000000 cancelling.Token
                  ReplayWork =
                    fun _ ->
                        cancelling.Cancel()
                        cancelling.Token.ThrowIfCancellationRequested() }

            let failure = Record.Exception(fun () -> bindWith execution |> ignore)

            Assert.True(
                failure :? System.OperationCanceledException,
                $"jobs {jobs} merge cancellation raised {failure} instead of cancellation"
            )

            Assert.Equal(serial, StructuralFingerprint.ofValue (bindWith (plain jobs)))

    // RF-3 (REVFRONT-r1): the retained path's capacity crossing at a failed body. After
    // Bad fails, merges stop (and Heavy's own worker attempt is incomplete against the
    // same limit), so Heavy binds fresh inside its Body evaluation and the executor's
    // QueryError.Capacity re-raises as the stage-work capacity outcome, at the same
    // cumulative unit and with the same bodies committed at every width.
    [<Fact>]
    member _.``retained capacity crosses inside the fresh bind after a failed body at every width``() =
        let heavy =
            [ 0..23 ]
            |> List.map (fun _ -> "Use([[[[big; Count]; Count]; Count]; Count])")
            |> String.concat " + "

        let source =
            "const Count: usize = 1; func Use[T](value: T): i32 { return 42; } "
            + "func OkA(): i32 { return 1; } "
            + "func Bad(): i32 { return Missing(1); } "
            + "func OkB(): i32 { return 2; } "
            + $"func Heavy(): i32 {{ let big: i64 = 1; return {heavy}; }} "
            + "export func Main(): i32 { return OkA() + OkB() + Heavy(); }"

        // One fresh retained executor per bind: a capacity outcome must not leak a
        // latched failure or a cached Body outcome into the next width.
        let bindRetained (jobs: int) (maximum: int64) =
            let queries = QueryExecutor(QueryLimits.defaults, true, true)
            queries.BeginRequest()
            let mutable count = 0L
            let committed = ResizeArray<string * int64>()

            let chargeOne () =
                count <- count + 1L

                if count > maximum then
                    QueryWork.raiseCapacity
                        { Key = "BinderNodeTests"
                          Limit = "inference-work"
                          Maximum = int maximum
                          Observed = count
                          Location = None }

            let execution: BodyExecutionInputs =
                { Workers = WorkerBudget.shared
                  Jobs = jobs
                  Cancellation = System.Threading.CancellationToken.None
                  CheckWork = chargeOne
                  WorkerWork =
                    BodyExecutionInputs.workerWork
                        "inference-work"
                        (int maximum)
                        System.Threading.CancellationToken.None
                  ReplayWork =
                    fun charges ->
                        for charge in charges do
                            for _ in 1L .. charge.Amount do
                                chargeOne () }

            let reuse: BodyReuseInputs =
                { Queries = queries
                  Cancellation = System.Threading.CancellationToken.None
                  Package = "Buk.Std.Kernel"
                  Environment = "retained-capacity-failed-body" }

            let result =
                Record.Exception(fun () ->
                    Binding.bindPackageModuleObservingWithWork
                        (fun _ product -> committed.Add(product.Header.Name, count))
                        (Some reuse)
                        execution
                        "Buk.Std.Kernel"
                        (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                        (Helpers.semanticContext ())
                        (Helpers.parse ((prefix + source).Replace("module Main;", "module Std.Kernel;")))
                    |> ignore)

            queries.Release()
            result, count, List.ofSeq committed

        // Calibrate from the serial retained bind: cumulative work through OkB (Bad's
        // failed bind included, Heavy not yet bound) and Heavy's own segment, so the
        // limit lands inside Heavy's fresh bind and below its own worker work (its
        // worker attempt is incomplete against the same limit).
        let uncapped, _, committedUncapped = bindRetained 1 1000000L
        Assert.Null uncapped

        Assert.Equal<string list>([ "Use"; "OkA"; "OkB"; "Heavy"; "Main" ], committedUncapped |> List.map fst)

        let through name =
            committedUncapped |> List.find (fun (candidate, _) -> candidate = name) |> snd

        let heavyOwn = through "Heavy" - through "OkB"

        let throughOkB = through "OkB"

        Assert.True(
            heavyOwn > 24L && heavyOwn / 2L > throughOkB,
            $"Heavy segment {heavyOwn} does not dominate the prefix {throughOkB}: {committedUncapped}"
        )

        let maximum = throughOkB + heavyOwn / 2L

        for jobs in [ 1; 2; 8 ] do
            let failure, count, committed = bindRetained jobs maximum

            Assert.True(
                not (isNull failure) && QueryWork.isCapacityExceeded failure,
                $"jobs {jobs} raised {failure} at {count} instead of the capacity outcome"
            )

            Assert.Equal(maximum + 1L, count)
            Assert.Equal<string list>([ "Use"; "OkA"; "OkB" ], committed |> List.map fst)

    // RF-3 (REVFRONT-r1): a refused (not failed) worker merge binds fresh through the
    // canonical owner, and its canonical writes are therefore present for the next
    // body's merge: Cross is refused (its crossing facts are unreplayable) after
    // creating the CrateX[i32] application Later also demands; Later still merges.
    [<Fact>]
    member _.``a refused merge binds fresh and the next body merges over its canonical writes``() =
        let source =
            "@must_drop @no_suspend struct Resource { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { } } "
            + "struct CrateX[T] { Value: T; } "
            + "func Consume(take value: Resource): i32 { use held = take value; return held.Value; } "
            + "func Add(value: i32): i32 suspends [noalloc, no_panic, no_trap] { return value; } "
            + "func Cross(take held: Resource): i32 { let b = CrateX[i32] { Value: 20 }; let step = await Add(b.Value); return step + Consume(take held); } "
            + "func Later(): i32 { let b = CrateX[i32] { Value: 22 }; return b.Value; } "
            + "export func Main(): i32 { return Later() + Cross(Resource { Value: 40 }); }"

        let bindJobs (jobs: int) =
            let mutable charged = 0L
            let mutable merges = 0

            let execution: BodyExecutionInputs =
                { Workers = WorkerBudget.shared
                  Jobs = jobs
                  Cancellation = System.Threading.CancellationToken.None
                  CheckWork = fun () -> charged <- charged + 1L
                  WorkerWork =
                    BodyExecutionInputs.workerWork "inference-work" 1000000 System.Threading.CancellationToken.None
                  ReplayWork =
                    fun charges ->
                        merges <- merges + 1

                        for charge in charges do
                            charged <- charged + charge.Amount }

            let result =
                Binding.bindPackageModuleWithWork
                    None
                    execution
                    "Buk.Std.Kernel"
                    None
                    None
                    (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                    (Helpers.semanticContext ())
                    (Helpers.parse ((prefix + source).Replace("module Main;", "module Std.Kernel;")))

            StructuralFingerprint.ofValue result, charged, merges

        let serialFingerprint, serialCharged, _ = bindJobs 1

        // Every body of the program (the cleanup function included), from the serial
        // bind's committed products: all but Cross must merge.
        let _, balanceErrors, trajectory, _ = bindBalances 1 source
        Assert.True(List.isEmpty balanceErrors, $"serial refused-merge bind failed: {balanceErrors}")
        Assert.Contains("Cross", trajectory |> List.map fst)

        for jobs in [ 2; 8 ] do
            let fingerprint, charged, merges = bindJobs jobs
            Assert.Equal((serialFingerprint, serialCharged), (fingerprint, charged))

            // Cross alone is refused and binds fresh; every other body merges.
            Assert.Equal(trajectory.Length - 1, merges)

    // RF-1 oracle (R87, REVFRONT-r1): the canonical constant-budget balance after each
    // committed body, the result fingerprint and the diagnostics are the serial bind's at
    // every job count, under the constant demands that could duplicate work. Module and
    // inherent constants are completed before bodies, so forks inherit their values; a
    // concrete associated constant is evaluated at its first demanding body, a shared
    // write outside an entry, so that body is unreplayable at every width and binds fresh
    // canonically (Plain and Main are its only merges); mergeable bodies charge this
    // budget only through per-demand walks a serial bind also makes at every body (a
    // constant-argument request walks its term before the catalog memo). The expected
    // merges make each mechanism's presence, not just the equality, part of the proof.
    [<Fact>]
    member _.``canonical constant balance is job independent under shared constant demands``() =
        let associated =
            "interface Sized { const Capacity: usize; } struct Owner {} "
            + $"conform Owner to Sized {{ const Capacity: usize = {sumTree 2048} - 2047; }} "
            + "func Plain(): i32 { return 1; } "
            + "func First(): i32 { let values: [i32; Owner.Capacity] = [20; Owner.Capacity]; return values[0]; } "
            + "func Second(): i32 { let values: [i32; Owner.Capacity] = [20; Owner.Capacity]; return values[0]; } "
            + "func Third(): i32 { let values: [i32; Owner.Capacity] = [20; Owner.Capacity]; return values[0]; } "
            + "func Fourth(): i32 { let values: [i32; Owner.Capacity] = [20; Owner.Capacity]; return values[0]; } "
            + "export func Main(): i32 { return Plain() + First() + Second() + Third() + Fourth(); }"

        let pressureFunctions =
            [ 0..7 ]
            |> List.map (fun index ->
                $"func Body{index}(): i32 {{ let big: i64 = 1; return Use([[[[[[[big; Count]; Count]; Count]; Count]; Count]; Count]; Count]); }}")
            |> String.concat " "

        let pressure =
            "const Count: usize = 1; func Use[T](value: T): i32 { return 42; } "
            + pressureFunctions
            + " export func Main(): i32 { return Body0() + Body7(); }"

        let constant =
            "const Count: usize = 2; const Width: usize = Count + 1; func Keep[T](take value: T): T { return value; } "
            + "func First(): i32 { let values = [Keep(20); Count]; return values[0]; } "
            + "func Second(): i32 { let values = [Keep(1); Width]; return values[0] + First(); } "
            + "export func Main(): i32 { return Second() + 1; }"

        let constGeneric =
            "struct FixedVec[const N: usize] { V: i32; } func Plain(): i32 { return 1; } "
            + $"func First(): i32 {{ let a = FixedVec[{sumTree 256} - 255] {{ V: 1 }}; return a.V; }} "
            + $"func Second(): i32 {{ let a = FixedVec[{sumTree 256} - 255] {{ V: 2 }}; return a.V; }} "
            + $"func Third(): i32 {{ let a = FixedVec[{sumTree 256} - 255] {{ V: 3 }}; return a.V; }} "
            + "export func Main(): i32 { return Plain() + First() + Second() + Third(); }"

        // The merges each scenario must achieve at width (None: every body).
        let scenarios: (string * string * int option) list =
            [ "associated", associated, Some 2
              "constpressure", pressure, None
              "constant", constant, None
              "constgeneric", constGeneric, None ]

        for name, source, expectedMerges in scenarios do
            let serialFingerprint, serialErrors, serialTrajectory, _ = bindBalances 1 source

            let expectedMerges = expectedMerges |> Option.defaultValue serialTrajectory.Length

            for jobs in [ 2; 8 ] do
                let actualFingerprint, actualErrors, actualTrajectory, merges =
                    bindBalances jobs source

                Assert.True(
                    merges >= expectedMerges,
                    $"{name} at jobs {jobs} merged {merges} of {serialTrajectory.Length} bodies (expected at least {expectedMerges}), so the balance oracle is vacuous"
                )

                Assert.True(
                    (serialFingerprint, serialErrors, serialTrajectory) =
                        (actualFingerprint, actualErrors, actualTrajectory),
                    $"{name} at jobs {jobs}: serial balances {serialTrajectory} vs jobs {jobs} {actualTrajectory}"
                )

        // Non-vacuity: serially, First pays the shared associated evaluation and Second
        // reuses the cached result, and each const-generic body pays its own argument
        // walks, so this oracle would notice a duplicate charge of either kind.
        let _, errors, trajectory, _ = bindBalances 1 associated
        Assert.True(List.isEmpty errors, $"serial associated bind failed: {errors}")

        let after name =
            trajectory |> List.find (fun (candidate, _) -> candidate = name) |> snd

        let sharedEvaluation = after "Plain" - after "First"

        Assert.True(sharedEvaluation > 1000, $"first associated demand charged only {sharedEvaluation}: {trajectory}")

        Assert.True(
            after "First" - after "Second" < sharedEvaluation / 4,
            $"second associated demand was not a cache hit: {trajectory}"
        )

        let _, genericErrors, genericTrajectory, _ = bindBalances 1 constGeneric

        Assert.True(List.isEmpty genericErrors, $"serial const-generic bind failed: {genericErrors}")

        let genericAfter name =
            genericTrajectory |> List.find (fun (candidate, _) -> candidate = name) |> snd

        Assert.True(
            genericAfter "Plain" - genericAfter "First" > 1000
            && genericAfter "First" - genericAfter "Second" > 1000,
            $"const-generic argument walks were not charged per body: {genericTrajectory}"
        )

    // RF-1 crossings: the serial spend lands within one duplicate of the 65,536 limit,
    // under both charge shapes. Associated: several bodies demand one shared associated
    // constant (one serial evaluation), then distinct associated constants spend the
    // rest, so one duplicated evaluation would flip a later distinct evaluation to
    // SEM324. Const-generic: merged bodies replay one large receipt each, so the final
    // body serially fits only because no receipt was charged twice.
    [<Fact>]
    member _.``canonical constant balance is job independent at the exhaustion crossing``() =
        let distinct letter =
            $"interface Sized{letter} {{ const Capacity: usize; }} struct Owner{letter} {{}} "
            + $"conform Owner{letter} to Sized{letter} {{ const Capacity: usize = {sumTree 2048} - 2047; }} "

        let demanding name owner =
            $"func {name}(): i32 {{ let values: [i32; {owner}.Capacity] = [20; {owner}.Capacity]; return values[0]; }} "

        let associated =
            "interface Sized { const Capacity: usize; } struct Owner {} "
            + $"conform Owner to Sized {{ const Capacity: usize = {sumTree 8192} - 8191; }} "
            + distinct "A"
            + distinct "B"
            + distinct "C"
            + "func Plain(): i32 { return 1; } "
            + demanding "D0" "Owner"
            + demanding "D1" "Owner"
            + demanding "D2" "Owner"
            + demanding "D3" "Owner"
            + demanding "T0" "OwnerA"
            + demanding "T1" "OwnerB"
            + demanding "T2" "OwnerC"
            + "export func Main(): i32 { return D0() + D3() + T0() + T1() + T2(); }"

        let constGenericBody name =
            $"func {name}(): i32 {{ let a = FixedVec[{sumTree 2048} - 2047] {{ V: 1 }}; return a.V; }} "

        let constGeneric =
            "struct FixedVec[const N: usize] { V: i32; } func Plain(): i32 { return 1; } "
            + constGenericBody "D0"
            + constGenericBody "D1"
            + constGenericBody "D2"
            + "export func Main(): i32 { return Plain() + D0() + D1() + D2(); }"

        // The merges each crossing must achieve at width (None: every body), and the
        // one-duplicate amount, read off the serial trajectory: the shared evaluation
        // the second demanding body does not repeat (associated), or one whole body
        // receipt (const-generic).
        let crossings: (string * string * int option * ((string -> int) -> int)) list =
            [ "associated", associated, Some 2, (fun after -> after "Plain" - after "D0" - (after "D0" - after "D1"))
              "constgeneric", constGeneric, None, (fun after -> after "D0" - after "D1") ]

        for name, source, expectedMerges, duplicate in crossings do
            let serialFingerprint, serialErrors, serialTrajectory, _ = bindBalances 1 source

            Assert.True(List.isEmpty serialErrors, $"serial {name} crossing bind failed: {serialErrors}")

            let after name =
                serialTrajectory |> List.find (fun (candidate, _) -> candidate = name) |> snd

            let duplicate = duplicate after
            let finalBalance = serialTrajectory |> List.last |> snd

            Assert.True(duplicate > 1000, $"{name} duplicate amount only {duplicate}: {serialTrajectory}")

            Assert.True(
                finalBalance >= 0 && finalBalance < duplicate,
                $"{name} serial final balance {finalBalance} is not within one duplicate {duplicate} of exhaustion: {serialTrajectory}"
            )

            let expectedMerges = expectedMerges |> Option.defaultValue serialTrajectory.Length

            for jobs in [ 2; 8 ] do
                let actualFingerprint, actualErrors, actualTrajectory, merges =
                    bindBalances jobs source

                Assert.True(
                    merges >= expectedMerges,
                    $"{name} crossing at jobs {jobs} merged {merges} of {serialTrajectory.Length} bodies (expected at least {expectedMerges}), so the balance oracle is vacuous"
                )

                Assert.True(
                    (serialFingerprint, serialErrors, serialTrajectory) =
                        (actualFingerprint, actualErrors, actualTrajectory),
                    $"{name} crossing at jobs {jobs} (errors {actualErrors}): serial balances {serialTrajectory} vs jobs {jobs} {actualTrajectory}"
                )

    [<Fact>]
    member _.``nonretained reuse inputs retain observer capture without body queries``() =
        let queries = QueryExecutor(measure = true, retained = false)
        queries.BeginRequest()

        let reuse: BodyReuseInputs =
            { Queries = queries
              Cancellation = System.Threading.CancellationToken.None
              Package = "Buk.Std.Kernel"
              Environment = "nonretained-body-recording" }

        let products = ResizeArray<BinderNodes.BodyProduct>()

        let tree =
            Helpers.parse ((prefix + overlay).Replace("module Main;", "module Std.Kernel;"))

        let authority = Helpers.canonicalStdAuthority "Buk.Std.Kernel"

        let observed =
            Binding.bindPackageModuleObserving
                (fun _ product -> products.Add product)
                (Some reuse)
                "Buk.Std.Kernel"
                authority
                (Helpers.semanticContext ())
                tree
            |> Helpers.get

        let ordinary =
            Binding.bindPackageModule "Buk.Std.Kernel" None None authority (Helpers.semanticContext ()) tree
            |> Helpers.get

        Assert.Equal(StructuralFingerprint.ofValue observed, StructuralFingerprint.ofValue ordinary)
        Assert.Empty(queries.Records())
        Assert.Empty(queries.Counters())
        Assert.Contains(products, fun product -> not (Array.isEmpty product.Touches))
        queries.Release()

    [<Fact>]
    member _.``ordinary binding avoids the measured replay capture allocation``() =
        let bodyCount = 128

        let functions =
            [ 0 .. bodyCount - 1 ]
            |> List.map (fun index ->
                $"func Value{index}(code: i32): i32 {{ let pair = (code, code < 0); return pair.0; }}")
            |> String.concat " "

        let tree =
            Helpers.parse (
                (prefix + functions + "export func Main(): i32 { return Value0(42); }")
                    .Replace("module Main;", "module Std.Kernel;")
            )

        let authority = Helpers.canonicalStdAuthority "Buk.Std.Kernel"

        let bind captured =
            let context = Helpers.semanticContext ()
            let before = GC.GetAllocatedBytesForCurrentThread()
            let timer = System.Diagnostics.Stopwatch.StartNew()

            let bound =
                if captured then
                    Binding.bindPackageModuleObserving (fun _ _ -> ()) None "Buk.Std.Kernel" authority context tree
                else
                    Binding.bindPackageModule "Buk.Std.Kernel" None None authority context tree

            timer.Stop()
            let bytes = GC.GetAllocatedBytesForCurrentThread() - before
            bound |> Helpers.get, bytes, timer.Elapsed.TotalMilliseconds

        bind true |> ignore
        bind false |> ignore
        let samples = ResizeArray<_>()

        for round in 1..5 do
            let mutable expected = None

            for captured in (if round % 2 = 0 then [ false; true ] else [ true; false ]) do
                let bound, bytes, milliseconds = bind captured
                let fingerprint = StructuralFingerprint.ofValue bound

                match expected with
                | None -> expected <- Some fingerprint
                | Some expected -> Assert.Equal(expected, fingerprint)

                samples.Add
                    {| round = round
                       captured = captured
                       bytes = bytes
                       milliseconds = milliseconds |}

        let median captured =
            samples
            |> Seq.filter (fun row -> row.captured = captured)
            |> Seq.map _.bytes
            |> Seq.sort
            |> Seq.item 2

        let saved = median true - median false

        let path =
            Path.Combine(Helpers.testArtifactRoot "body-recording-allocations", "samples.json")

        File.WriteAllText(
            path,
            System.Text.Json.JsonSerializer.Serialize(
                {| bodyCount = bodyCount + 1
                   capturedMedianBytes = median true
                   ordinaryMedianBytes = median false
                   savedBytes = saved
                   samples = samples.ToArray() |}
            )
        )

        Assert.True(saved > 1024L, $"replay recording saved only {saved} bytes over {bodyCount + 1} bodies")


    // Regression (GENERIC-FAILS-HEADER-ORDER-001, PERF-IDENTITY-001 FRONT §6.2, R63): a generic
    // bare-`fails` template applied by an earlier inferred body kept the applied header of its
    // first, speculative request (SEM129 at 68061041); speculative frames are discarded now.
    [<Fact>]
    member _.``a generic bare-fails template applied before its inference completes is admitted``() =
        let program =
            accepted (
                readA
                + "func F(code: i32): i32 fails { return try G(1, code); } "
                + "func G[T](value: T, code: i32): i32 fails { return try ReadA(code); } "
                + "export func Main(): i32 { return F(-1) catch { error: ReadError => 42, }; }"
            )

        Assert.True((failureMembers program "F").IsSome)

    // Control for §6.2: the same program with the template declared before its caller.
    [<Fact>]
    member _.``a generic bare-fails template declared before its caller is admitted``() =
        let program =
            accepted (
                readA
                + "func G[T](value: T, code: i32): i32 fails { return try ReadA(code); } "
                + "func F(code: i32): i32 fails { return try G(1, code); } "
                + "export func Main(): i32 { return F(-1) catch { error: ReadError => 42, }; }"
            )

        Assert.True((failureMembers program "F").IsSome)

    // Regression (PERF-IDENTITY-001 FRONT §6.1, R63): every inference round binds a bare-`fails`
    // body again; each round's closure environment type stayed published (3 for 1 closure at
    // 68061041) until speculative frames were discarded.
    [<Fact>]
    member _.``inference rounds publish one closure environment per closure``() =
        let program =
            accepted (
                readA
                + "func Apply(take callback: (func (i32): i32 fails ReadError), value: i32): i32 fails ReadError { return try callback(value); } "
                + "func H(code: i32): i32 fails { return try Apply(|item| try ReadA(item + code), code); } "
                + "export func Main(): i32 { return H(-1) catch { error: ReadError => 42, }; }"
            )

        let environments =
            program.Module.Types
            |> List.filter (fun definition -> program.Module.Modules.ClosureEnvironments.ContainsKey definition.TypeId)

        Assert.Single environments |> ignore

    // Regression (R81): a non-generic closure in a bare-`fails` body. Each round's environment
    // type entered the synthetic types (published into the module's types) until speculative
    // frames were discarded; with ID1 names the copies collide (HIR011).
    [<Fact>]
    member _.``inference rounds publish one synthetic environment for a capturing closure``() =
        let program =
            accepted (
                readA
                + "func Apply(func action(): i32): i32 { return action(); } "
                + "func First(code: i32): i32 fails { let seed = code; let value = Apply(|| seed + 1); return try ReadA(value); } "
                + "export func Main(): i32 { return First(41) catch { error: ReadError => 0, }; }"
            )

        let environments =
            program.Module.Types
            |> List.filter (fun definition -> program.Module.Modules.ClosureEnvironments.ContainsKey definition.TypeId)

        Assert.Single environments |> ignore

    // Defect (PERF-IDENTITY-001 FRONT §6.1): inference rounds rebind a generic closure and
    // leave type applications of templates the rounds dropped.
    [<Fact>]
    member _.``inference rounds leave no type application of a dropped closure template``() =
        let program =
            accepted (
                readA
                + "func Apply[T](value: T, take callback: (func (T): i32 fails ReadError)): i32 fails ReadError { return try callback(value); } "
                + "func H[T](value: T, code: i32): i32 fails { return try Apply(value, |item| try ReadA(code)); } "
                + "export func Main(): i32 { return H(1, -1) catch { error: ReadError => 42, }; }"
            )

        let known =
            Seq.append
                (program.Module.TypeTemplates |> Seq.map _.Definition.TypeId)
                (program.Module.Types |> Seq.map _.TypeId)
            |> Set.ofSeq

        let dangling =
            program.Module.TypeApplications
            |> List.filter (fun application -> not (known.Contains application.TemplateTypeId))

        Assert.Empty dangling

    // Regression (R83 F3): the module-state lists (synthetic type templates, pattern call
    // checks, fixes, inference and authority facts, unsafe operations, suspension holds,
    // cancellation edges) roll back through the one journal: a speculative frame leaves no entry.
    [<Fact>]
    member _.``a speculative frame leaves no module-state list entry``() =
        let scope = LayerScope()
        let templates = LayerList<string>(scope)
        let checks = LayerList<int>(scope)
        templates.Add "declared"

        let speculated =
            scope.Speculate(fun () ->
                templates.Add "round"
                checks.AddRange [ 1; 2 ]
                templates.Count + checks.Count)

        Assert.Equal(4, speculated)
        Assert.Equal<string>([ "declared" ], List.ofSeq templates)
        Assert.Empty checks

    // Regression (R83 F3): a generic closure in a bare-`fails` body. Each inference round
    // allocated an environment template into the synthetic type templates; the speculative frame
    // discards them, so exactly the final binding's template is published.
    [<Fact>]
    member _.``inference rounds publish one closure environment template for a generic capture``() =
        let program =
            accepted (
                readA
                + "func Apply(take callback: (func (i32): i32 fails ReadError), value: i32): i32 fails ReadError { return try callback(value); } "
                + "func Use[T](value: T, code: i32): i32 fails ReadError { return try ReadA(code); } "
                + "func H[T](value: T, code: i32): i32 fails { return try Apply(|item| try Use(value, item + code), code); } "
                + "export func Main(): i32 { return H(true, -1) catch { error: ReadError => 42, }; }"
            )

        let environments =
            program.Module.TypeTemplates
            |> List.filter (fun template ->
                program.Module.Modules.ClosureEnvironments.ContainsKey template.Definition.TypeId)

        Assert.Single environments |> ignore

    // R83 (F1): an earlier body is the only creator of a generic application whose fields a
    // later body reads (through a generic function's applied result). After the earlier body
    // stops interning that application, the later body's replayed product reproduces exactly
    // the fresh bind's later body.
    [<Fact>]
    member _.``a replayed body reproduces fresh identities after an earlier body stops creating an application it reads``
        ()
        =
        let program element =
            "struct Crate[T] { B: i32; V: T; } "
            + "func Wrap[T](take value: T, b: i32): Crate[T] { return Crate { B: b, V: value }; } "
            + $"func A(value: {element}): i32 {{ let first = Crate {{ B: 1, V: value }}; return first.B; }} "
            + "func B(): i32 { let number = Wrap(19, 1); return number.V + number.B; } "
            + "export func Main(): i32 { return A(1) + B() + 22; }"

        let before, beforeCatalog, beforeFrontier = observe (program "i32")
        let after, afterCatalog, afterFrontier = observe (program "i64")

        let named name (products: BinderNodes.BodyProduct list) =
            products |> List.find (fun product -> product.Header.Name = name)

        let target = BinderNodes.commitTarget afterFrontier

        for fresh in after |> List.takeWhile (fun product -> product.Header.Name <> "B") do
            BinderNodes.replayCommit target (BinderNodes.spellEntries afterCatalog afterFrontier fresh) fresh
            |> ignore

        let reusedB = named "B" before

        let map =
            BinderNodes.replayCommit target (BinderNodes.spellEntries beforeCatalog beforeFrontier reusedB) reusedB

        let replayed = BoundRewrite.function' (through beforeFrontier map) reusedB.Function
        Assert.Equal((named "B" after).Function, replayed)

    // R83 (F2, probe p3; listed defect fix): a bare-`fails` requester must not change a
    // diagnostic. The speculative inference rounds requested the polymorphic recursion first and
    // changed the single SEM385's message at 68061041; the discarded rounds request nothing, so
    // the message equals the one the same program reports with an explicit failure set.
    [<Fact>]
    member _.``a bare-fails requester reports the same polymorphic recursion as an explicit one``() =
        let program failures =
            "enum Cx { Three } struct Holder[T] { V: T; } "
            + "func Deep[T](take value: T, n: i32): i32 { if n == 0 { return 0; } let next = n - 1; return Deep(Holder { V: value }, next); } "
            + "func G(): i32 { return Deep(1, 3); } "
            + $"func F(code: i32): i32 {failures} {{ if code < 0 {{ fail Cx.Three; }} return Deep(true, 3); }} "
            + "export func Main(): i32 { return G() + (F(1) catch { error: Cx => 0, }) + 42; }"

        let bare = problems (program "fails")
        Assert.Equal<(string * string) list>(problems (program "fails Cx"), bare)
        Assert.Equal<string list>([ "SEM385" ], bare |> List.map fst)

    // R83 (F2, probe p1; listed defect fix): two SEM415 reports at one arm, from an ordinary
    // requester declared first and a bare-`fails` one. The final binding's declaration order
    // reports the ordinary requester's instantiation first (R34 as amended by R83); at
    // 68061041 the speculative rounds put the bare-`fails` requester's first.
    [<Fact>]
    member _.``duplicate-arm reports follow the final binding's declaration order``() =
        let program failures =
            "enum A { One } enum B { Two } enum Cx { Three } "
            + "func Read[E, X](): i32 fails E | X | A { fail A.One; } "
            + "func Handle[E, X](): i32 { return Read[E, X]() catch { error: E => 1, error: X => 2, error: A => 3, }; } "
            + "func G(): i32 { return Handle[B, A](); } "
            + $"func F(code: i32): i32 {failures} {{ if code < 0 {{ fail Cx.Three; }} return Handle[A, Cx](); }} "
            + "export func Main(): i32 { return G() + (F(1) catch { error: Cx => 0, }) + 42; }"

        let bare = problems (program "fails")
        Assert.Equal<(string * string) list>(problems (program "fails Cx"), bare)
        Assert.Equal<string list>([ "SEM415"; "SEM415" ], bare |> List.map fst)
        Assert.Contains("[B, A]", snd bare.Head)

    // R67 (iii)(a): the shifted re-commit oracle on a program whose bodies share shapes,
    // applications and closures.
    [<Fact>]
    member _.``a shifted re-commit of every body product shifts every identity exactly``() =
        let products, catalog, frontier = observe overlay
        Assert.Empty(recommitViolations (products, catalog, frontier))

        let target = BinderNodes.commitTarget (SemanticContext.shifted 1000 frontier)

        for product, spelling in spell (products, catalog, frontier) do
            let map = BinderNodes.replayCommit target spelling product
            let shifted = BoundRewrite.function' (through frontier map) product.Function
            Assert.NotEqual(product.Function, shifted)

        Assert.True(products |> List.exists (fun product -> not (Array.isEmpty product.Touches)))

    // R83 (F1): the same oracle over every bindable no-dependency check and run corpus program
    // (Kernel-renamed, as `observe`). At 682793bc three programs named identities that earlier
    // bodies created through reads no touch recorded (run/generics/move-into-literal,
    // recursion-bounded-argument, move-return-from-loop).
    [<Fact>]
    member _.``a shifted re-commit is exact and complete over every bindable corpus program``() =
        let root =
            Path.Combine(Helpers.repositoryRoot AppContext.BaseDirectory, "tests", "corpus")

        let mutable bound = 0
        let violations = ResizeArray<string>()

        for kind in [ "check"; "run" ] do
            for file in
                Directory.EnumerateFiles(Path.Combine(root, kind), "*.buk", SearchOption.AllDirectories)
                |> Seq.sort do
                let text = File.ReadAllText file

                let name =
                    Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/')

                if not (text.Contains "import ") then
                    try
                        match tryObserve text with
                        | Ok(Some observed) ->
                            bound <- bound + 1

                            for violation in recommitViolations observed do
                                violations.Add $"{name}: {violation}"
                        | Ok None
                        | Error _ -> ()
                    with error ->
                        violations.Add $"{name}: {error.Message}"

        Assert.True(bound > 400, $"only {bound} corpus programs bound")
        Assert.Empty violations

    // R67 (i), (iii)(b): an earlier body stops interning a shape a later body uses. Replaying the
    // later body's product from the first bind after the earlier body's fresh product of the
    // second bind yields exactly the later body the second bind produces fresh.
    [<Fact>]
    member _.``a replayed body reproduces fresh identities after an earlier body stops interning a shape``() =
        let program first =
            readA
            + $"func A(code: i32): bool {{ let pair: ({first}, bool) = (1, code < 0); return pair.1; }} "
            + "func B(code: i32): i64 { let pair: (i64, bool) = (2, code > 0); return pair.0; } "
            + "export func Main(): i32 { if A(1) and B(1) > 0 { return 42; } return 0; }"

        let before, beforeCatalog, beforeFrontier = observe (program "i64")
        let after, afterCatalog, afterFrontier = observe (program "u64")

        for domain in [ TypeDomain; FunctionDomain; LocalDomain; FieldDomain ] do
            Assert.Equal(SemanticContext.next domain beforeFrontier, SemanticContext.next domain afterFrontier)

        let named name (products: BinderNodes.BodyProduct list) =
            products |> List.find (fun product -> product.Header.Name = name)

        // Every body before B commits fresh from the second bind, then B's product from the first.
        let target = BinderNodes.commitTarget afterFrontier

        for fresh in after |> List.takeWhile (fun product -> product.Header.Name <> "B") do
            BinderNodes.replayCommit target (BinderNodes.spellEntries afterCatalog afterFrontier fresh) fresh
            |> ignore

        let reusedB = named "B" before

        let map =
            BinderNodes.replayCommit target (BinderNodes.spellEntries beforeCatalog beforeFrontier reusedB) reusedB

        let replayed = BoundRewrite.function' (through beforeFrontier map) reusedB.Function

        // The earlier body interned the shape in the first bind only: the later body read it.
        Assert.Contains(
            reusedB.Touches,
            fun event ->
                match event with
                | Referenced _ -> true
                | Created _
                | Claimed _
                | Wrote _ -> false
        )

        Assert.Equal((named "B" after).Function, replayed)
