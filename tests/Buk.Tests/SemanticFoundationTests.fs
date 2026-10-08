// What this file is:
// Semantic admission and language-behavior tests. `SemanticFoundationTests` is one xUnit collection in that domain.
// What it does:
// Binds source, verifies HIR/MIR neighbors and runs selected native proofs.
// Why and how:
// Unit-layer cases stay off the native pipeline so they can run beside host execution. Class-level Slice traits select product filters without replacing Category traits.
namespace Buk.Tests

open System
open System.IO
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "semantics")>]
type SemanticFoundationTests() =

    // A 28-level diamond of struct fields has 2^28 field paths but 29 types: any walk
    // that visits a type once per path takes minutes (BORROW-FIX-PERF-DIAMOND: the
    // borrowed-path walk took 18-30 minutes), a walk per type well under a second. The
    // bound leaves two orders of magnitude for a loaded machine.
    let diamondTimeBound = TimeSpan.FromSeconds 60.0

    let withinDiamondBound (run: unit -> 'Result) =
        let stopwatch = Diagnostics.Stopwatch.StartNew()
        let result = run ()
        stopwatch.Stop()

        Assert.True(
            stopwatch.Elapsed < diamondTimeBound,
            $"the diamond took {stopwatch.Elapsed}; a per-type walk stays far below {diamondTimeBound}"
        )

        result

    let program =
        "module Main;\n"
        + "func Compute(limit: i32): i32 {\n"
        + "  var total: i32 = 0; var i = 0;\n"
        + "  while i < limit {\n"
        + "    i = i + 1;\n"
        + "    if i == 2 { continue; }\n"
        + "    total = total + i;\n"
        + "    if total > 10 { break; }\n"
        + "  }\n"
        + "  return total;\n"
        + "}\n"
        + "export func Main(): i32 { let answer = Compute(6); return answer; }\n"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("return Make() catch { _ => Empty(), };", "SEM152")>]
    [<InlineData("return match true { true => try Make(), false => Empty(), };", "SEM152")>]
    member _.``OwnedArray control requires source owner provenance``(body: string, code: string) =
        let source =
            "module Main; func Make(in storage: Allocator): OwnedArray[i32] fails AllocError { let values = try List[i32].Create(0); return OwnedArray[i32].FromList(take values); } func Empty(): OwnedArray[i32] { panic; } func Run(in storage: Allocator): OwnedArray[i32] fails AllocError { "
            + body
            + " } export func Main(): i32 { return 42; }"

        match Helpers.parse source |> Binding.bindModule (Helpers.semanticContext ()) with
        | Ok _ -> failwith "owner-valued control unexpectedly admitted"
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = code)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``authenticated atomic case roles survive declaration reordering``() =
        let relaxed, acquire, sequential =
            CaseId.create 91, CaseId.create 92, CaseId.create 93

        let roles =
            AtomicSemantics.authenticateCases
                LoadOrderType
                [ "SeqCst", sequential; "Relaxed", relaxed; "Acquire", acquire ]
            |> Option.get

        Assert.Equal(AtomicOrderRole AtomicRelaxed, roles[relaxed])
        Assert.Equal(AtomicOrderRole AtomicAcquire, roles[acquire])
        Assert.Equal(AtomicOrderRole AtomicSequentiallyConsistent, roles[sequential])

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``default noop rejects storage and reference-count obligations``() =
        let prefix =
            "module Main; @default_noop interface Cleanup[T] { func Cleanup(take value: T) [noalloc, no_panic, no_trap]; } "

        for owner in
            [ "Box[i32]"
              "List[i32]"
              "OwnedArray[i32]"
              "Shared[i32]"
              "Weak[i32]"
              "[Box[i32]; 1]"
              "[List[i32]; 1]"
              "[OwnedArray[i32]; 1]"
              "[Shared[i32]; 1]" ] do
            let source =
                prefix
                + $"func Bad(take value: {owner}, using cleanup: Cleanup[{owner}]): i32 {{ cleanup.Cleanup(take value); return 42; }} func Probe(take value: {owner}): i32 {{ return Bad(take value); }} export func Main(): i32 {{ return 42; }}"

            match Helpers.bind source with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM144")
            | Ok _ -> failwith $"{owner} reached a no-op consuming provider"

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Architecture")>]
    member _.``copy-only diamond cleanup classification is bounded``() =
        let wrappers =
            [ yield "struct Leaf { Value: i32; }"
              for index in 1..28 do
                  yield $"struct Node{index} {{ Left: Node{index - 1}; Right: Node{index - 1}; }}" ]
            |> String.concat " "
            |> fun declarations -> declarations.Replace("Node0", "Leaf")

        let source =
            $"module Main; {wrappers} func Echo(value: Node28): Node28 {{ return value; }} func Drop(take value: Node28) {{ return; }} export func Main(): i32 {{ return 42; }}"

        withinDiamondBound (fun () -> Helpers.codegenReadySource source) |> ignore

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Architecture")>]
    member _.``array-bearing diamond owner paths have a finite work bound``() =
        let wrappers =
            [ yield "struct Leaf { Value: OwnedArray[i32]; }"
              for index in 1..28 do
                  yield $"struct Node{index} {{ Left: Node{index - 1}; Right: Node{index - 1}; }}" ]
            |> String.concat " "
            |> fun declarations -> declarations.Replace("Node0", "Leaf")

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let result =
            withinDiamondBound (fun () ->
                Helpers.parse
                    $"module Main; {wrappers} func Drop(take value: Node28) {{ return; }} export func Main(): i32 {{ return 42; }}"
                |> Binding.bindModule context
                |> Result.bind (EntryPoint.validateExecutable builtins)
                |> Helpers.get
                |> Hir.lower
                |> Hir.verify builtins
                |> Helpers.get
                |> Pipeline.lower builtins
                |> MirText.instantiate
                |> Result.bind MirText.specialize
                |> Result.bind MirText.primitive
                |> Result.bind MirText.codegenReady)

        match result with
        | Error message -> Assert.StartsWith("MIR061 stable owner paths exceed the bounded work limit", message)
        | Ok _ -> failwith "array-bearing diamond enumerated beyond the owner-path budget"

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Architecture")>]
    member _.``crossing facts solve recursive owned type fixed points``() =
        let scalar = TypeId.create 1000
        let node = TypeId.create 1001
        let nodeBox = TypeId.create 1002
        let left = TypeId.create 1003
        let right = TypeId.create 1004
        let leftBox = TypeId.create 1005
        let rightBox = TypeId.create 1006
        let visits = System.Collections.Generic.Dictionary<TypeId, int>()

        let facts =
            Concurrency.crossingFacts ((=) scalar) (fun value ->
                visits[value] <-
                    match visits.TryGetValue value with
                    | true, count -> count + 1
                    | false, _ -> 1

                match value with
                | value when value = node -> Some(CrossingAggregate(false, false, [ nodeBox ]))
                | value when value = nodeBox -> Some(CrossingPayload(false, false, node))
                | value when value = left -> Some(CrossingAggregate(false, false, [ rightBox ]))
                | value when value = rightBox -> Some(CrossingPayload(false, false, right))
                | value when value = right -> Some(CrossingAggregate(false, false, [ leftBox ]))
                | value when value = leftBox -> Some(CrossingPayload(false, false, left))
                | _ -> None)

        for typeId in [ node; nodeBox; left; right; leftBox; rightBox ] do
            Assert.Contains(SendRequired, facts typeId)
            Assert.Contains(ShareRequired, facts typeId)
            Assert.DoesNotContain(SyncRequired, facts typeId)

        for _ in 1..1024 do
            facts node |> ignore
            facts left |> ignore

        Assert.All(visits.Values, fun count -> Assert.Equal(1, count))

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Architecture")>]
    member _.``failed crossing discovery leaves no partial cache``() =
        let state = Concurrency.createCrossingState ()
        let mutable ready = false
        let visits = System.Collections.Generic.Dictionary<string, int>()

        let resolve name =
            visits[name] <-
                match visits.TryGetValue name with
                | true, count -> count + 1
                | false, _ -> 1

            match name with
            | "root" -> Ok(Some(CrossingAggregate(false, false, [ "cached"; "child" ])))
            | "child" when not ready -> Error "unfinished declaration"
            | "child" -> Ok(Some(CrossingNone(true, false)))
            | _ -> Ok(Some(CrossingAggregate(false, false, [])))

        let facts = Concurrency.queryCrossingFacts state (fun _ -> false) resolve

        facts "cached" |> Helpers.get |> ignore

        for _ in 1..16400 do
            Assert.Equal(Error "unfinished declaration", facts "root")

        ready <- true
        let completed = facts "root" |> Helpers.get
        Assert.Contains(NoSendRequired, completed)
        Assert.DoesNotContain(SendRequired, completed)
        Assert.Equal<Set<CrossingFact>>(completed, facts "root" |> Helpers.get)
        Assert.Equal(1, visits["cached"])
        Assert.Equal(16401, visits["root"])
        Assert.Equal(16401, visits["child"])

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Architecture")>]
    member _.``nested crossing queries can commit shared staged shapes``() =
        let state = Concurrency.createCrossingState ()

        let rec resolve name : Result<CrossingShape<string> option, string> =
            match name with
            | "root" -> Ok(Some(CrossingAggregate(false, false, [ "shared"; "trigger" ])))
            | "trigger" ->
                Concurrency.queryCrossingFacts state (fun _ -> false) resolve "shared"
                |> Result.map (fun _ -> Some(CrossingAggregate(false, false, [])))
            | _ -> Ok(Some(CrossingNone(true, false)))

        let facts = Concurrency.queryCrossingFacts state (fun _ -> false) resolve
        let completed = facts "root" |> Helpers.get
        Assert.Contains(NoSendRequired, completed)
        Assert.DoesNotContain(SendRequired, completed)
        Assert.Equal<Set<CrossingFact>>(completed, facts "root" |> Helpers.get)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Architecture")>]
    member _.``nested crossing queries preserve the cumulative node limit``() =
        let state = Concurrency.createCrossingState ()

        let rec resolve value : Result<CrossingShape<int> option, string> =
            match value with
            | -1 ->
                Concurrency.queryCrossingFacts state (fun _ -> false) resolve 0
                |> Result.map (fun _ -> Some(CrossingAggregate(false, false, [])))
            | 0 -> Ok(Some(CrossingAggregate(false, false, [ 1..16383 ])))
            | _ -> Ok(Some(CrossingAggregate(false, false, [])))

        let facts = Concurrency.queryCrossingFacts state (fun _ -> false) resolve

        let error =
            Assert.Throws<System.InvalidOperationException>(fun () -> facts -1 |> ignore)

        Assert.Contains("node budget", error.Message)
        Assert.Contains(SendRequired, facts 0 |> Helpers.get)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Architecture")>]
    member _.``completed containment shares repeated suffix work``() =
        let mutable work = 0L

        let charge () =
            work <- work + 1L

            if work > 1048576L then
                invalidOp "containment work exceeded"

        let cached = System.Collections.Generic.Dictionary<int, bool>()

        let tryCached node =
            match cached.TryGetValue node with
            | true, result -> Some result
            | _ -> None

        for root in 1..1500 do
            let result, completed =
                SemanticTypeGraph.containsWithWork
                    charge
                    tryCached
                    (fun node -> if node = 0 then [] else [ node - 1 ])
                    0
                    root

            for node, value in completed do
                cached[node] <- value

            Assert.True result

        Assert.True(work < 15000L)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Architecture")>]
    member _.``completed containment caches only finished cycle results``() =
        let children =
            function
            | 0 -> [ 1; 4 ]
            | 1 -> [ 0; 2 ]
            | 2 -> [ 3 ]
            | 4 -> [ 5 ]
            | 5 -> [ 4 ]
            | _ -> []

        let result, completed =
            SemanticTypeGraph.containsWithWork ignore (fun _ -> None) children 3 0

        let values = Map.ofList completed
        Assert.True result

        for node in [ 0; 1; 2; 3 ] do
            Assert.True values[node]

        for node in [ 4; 5 ] do
            Assert.False values[node]

    // A pattern matched against a type written in its own parameters (a generic
    // conformance selected for its own target) binds each parameter to itself;
    // a later occurrence must agree, and an identical leaf still matches.
    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Architecture")>]
    member _.``identical match pairs bind the parameters they contain``() =
        let shapes =
            Map.ofList [ "Crate[T]", ("Crate", [ "T" ]); "Crate[bool]", ("Crate", [ "bool" ]) ]

        let children expected found =
            match Map.tryFind expected shapes, Map.tryFind found shapes with
            | Some(left, leftArguments), Some(right, rightArguments) when
                left = right && leftArguments.Length = rightArguments.Length
                ->
                Some(List.zip leftArguments rightArguments)
            | _ -> None

        let matchPairs pairs =
            SemanticTypeGraph.tryMatchPairs ignore (set [ "T" ]) children pairs

        Assert.Equal(Some(Map.ofList [ "T", "T" ]), matchPairs [ "Crate[T]", "Crate[T]" ])
        Assert.Equal(Some(Map.ofList [ "T", "bool" ]), matchPairs [ "Crate[T]", "Crate[bool]" ])
        Assert.Equal(Some Map.empty, matchPairs [ "i32", "i32" ])
        Assert.Equal(None, matchPairs [ "Crate[T]", "Crate[T]"; "T", "bool" ])
        Assert.Equal(None, matchPairs [ "i32", "bool" ])

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Architecture")>]
    member _.``semantic containment fails deterministically at its cumulative work ceiling``() =
        let nodes = [ 0..2047 ]

        let contains =
            SemanticTypeGraph.containment nodes (fun node -> if node = 0 then [] else [ node - 1 ])
            |> SemanticTypeGraph.contains

        Assert.True(contains 0 2047)

        let problem =
            Assert.Throws<InvalidOperationException>(fun () ->
                for needle in 1..1024 do
                    contains needle 2047 |> ignore)

        Assert.Equal("BND001 semantic type containment exceeds the admitted work budget", problem.Message)

    // RS1/RS8 (RECURSIVE-STORAGE-001): an inline cycle is reported at its members; a type
    // that only reaches the cycle (`Outer`) is not reported again.
    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Architecture")>]
    member _.``value cycle classification reports mutual cycles at their members only``() =
        let source =
            "module Main; struct A { Value: B; } struct B { Value: A; } struct Outer { Value: A; } export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics ->
            let starts =
                diagnostics
                |> List.filter (fun diagnostic -> diagnostic.Id = "SEM044")
                |> List.map (fun diagnostic -> diagnostic.Range.Value.Start)
                |> List.sort

            Assert.Equal<int list>([ source.IndexOf("struct A"); source.IndexOf("struct B") ], starts)
        | Ok _ -> failwith "mutual recursive value layouts were admitted"

    // RECURSIVE-STORAGE-001 evidence item 6 (RS1, RS3): the classification reaches its fixed
    // points. A mutual cycle, a union with a non-recursive case, a List member, a generic
    // wrapper substituted with the closing type and a type whose only uninhabited member lies
    // outside its cycle are admitted; a union whose every case recurses has no finite value.
    [<Theory;
      Trait("Category", "SemanticCore");
      InlineData("mutual",
                 "union Link[T] { End, More(Box[T]) } struct A { Next: Link[B]; } struct B { Next: Link[A]; }",
                 "");
      InlineData("union-escape", "union U { Leaf, More(Box[U]) }", "");
      InlineData("union-without-escape", "union U { More(Box[U]) }", "SEM417");
      InlineData("list-escape", "struct T { Kids: List[T]; }", "");
      InlineData("wrap-substitution",
                 "union Link[T] { End, More(Box[T]) } struct Wrap[T] { Inner: Link[T]; } struct N { W: Wrap[N]; }",
                 "");
      InlineData("never-outside-cycle", "union Link[T] { End, More(Box[T]) } struct N { A: Never; Next: Link[N]; }", "")>]
    member _.``recursive storage classification reaches its fixed points``
        (case: string, declarations: string, expected: string)
        =
        let source = $"module Main; {declarations} export func Main(): i32 {{ return 42; }}"

        let recursive =
            match Helpers.bind source with
            | Ok _ -> []
            | Error diagnostics ->
                diagnostics
                |> List.map _.Id
                |> List.filter (fun id -> id = "SEM044" || id = "SEM150" || id = "SEM417")

        Assert.True(
            (if expected = "" then
                 recursive.IsEmpty
             else
                 recursive = [ expected ]),
            $"{case}: expected [{expected}], got %A{recursive}"
        )

    // RECURSIVE-STORAGE-001 evidence item 6: the exact texts of SEM044, SEM150 (declaration and
    // the K42 suspension position, which names every held value) and SEM417.
    [<Theory;
      Trait("Category", "SemanticCore");
      InlineData("SEM044",
                 "struct A { Value: B; } struct B { Value: A; }",
                 "type 'A' has recursive value layout through field 'Value'; store the recursive member through Box, List or OwnedArray");
      InlineData("SEM150",
                 "@must_drop struct Handle { Id: i32; @cleanup func Close(take self) { return; } } struct Node { H: Handle; Next: Option[Box[Node]]; }",
                 "type 'Node' owns storage recursively and carries a cleanup obligation through field 'H' (Handle); recursive storage must be obligation-free");
      InlineData("SEM417",
                 "union U { More(Box[U]) }",
                 "recursive type 'U' has no finite value: every value would contain another through its own storage; make the recursion optional with Option[Box[...]] or a collection");
      InlineData("SEM150",
                 "import Std.Kernel.{Iterator}; struct Empty { Unused: i32; func Next(change self): Option[i32] [noalloc, no_panic] { return .None; } } conform Empty to Iterator; union Tree[T] { Leaf(T), Branch(Box[Tree[T]]) } func Consume[T](take tree: Tree[T]): T requires T: MustDrop { return match tree { .Leaf(take value) => value, .Branch(take inner) => Consume(inner.IntoInner()), }; } func Walk[T](take tree: Tree[T]): T requires T: MustDrop { var items = Empty { Unused: 0 }; await for value in items { } return Consume(take tree); }",
                 "holding 'tree' (Tree[T]) across this suspension in a template whose type parameter may carry a cleanup obligation would leave its recursive storage to the frame's implicit reclaim on cancellation, and that storage carries a cleanup obligation through case 'Leaf' (T); recursive storage must be obligation-free")>]
    member _.``recursive storage diagnostics state their rule``(id: string, declarations: string, message: string) =
        let root =
            Helpers.tempKernelSourcePackage $"module Main; {declarations} export func Main(): i32 {{ return 42; }}"

        let report: SemanticReportV1 =
            Service.semanticReport "check" (Path.Combine(root, "buk.toml")) |> Helpers.get

        let messages =
            report.Diagnostics
            |> List.filter (fun diagnostic -> diagnostic.Id = id)
            |> List.map _.Message

        Assert.Contains(message, messages)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Architecture")>]
    member _.``default noop substitutes generic and structural payload shapes``() =
        let prefix =
            "module Main; @default_noop interface Cleanup[T] { func Cleanup(take value: T) [noalloc, no_panic, no_trap]; } struct Pair[T] { Value: T; } func Through[T](take value: T, using cleanup: Cleanup[T]): i32 { cleanup.Cleanup(take value); return 42; } "

        let admitted =
            prefix
            + "func PairProbe(take value: Pair[i32]): i32 { return Through[Pair[i32]](take value); } func TupleProbe(take value: (i32, bool)): i32 { return Through(take value); } func ViewProbe(take value: View[i32]): i32 { return Through[View[i32]](take value); } func SpanProbe(take value: Span[i32]): i32 { return Through[Span[i32]](take value); } func AtomicProbe(take value: Atomic[i32]): i32 { return Through[Atomic[i32]](take value); } func ArrayProbe(take value: [i32; 1]): i32 { return Through[[i32; 1]](take value); } func EmptyOwnerArrayProbe(take value: [Box[i32]; 0]): i32 { return Through[[Box[i32]; 0]](take value); } export func Main(): i32 { return 42; }"

        match Helpers.bind admitted with
        | Ok _ -> ()
        | Error diagnostics -> failwithf "obligation-free structural payload was rejected: %A" diagnostics

        for rejected in
            [ prefix
              + "func Bad(take value: Pair[Box[i32]]): i32 { return Through[Pair[Box[i32]]](take value); } export func Main(): i32 { return 42; }"
              prefix
              + "func BadArray(take value: [Box[i32]; 1]): i32 { return Through[[Box[i32]; 1]](take value); } export func Main(): i32 { return 42; }" ] do
            match Helpers.bind rejected with
            | Error diagnostics ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM144" || diagnostic.Id = "SEM150")
            | Ok _ -> failwith "structural substitution erased a Box ownership obligation"

    [<Fact;
      Trait("Category", "SemanticCore");
      Trait("Category", "Architecture");
      HostileTestId("SEM-PRIM-SCALAR-AUTH");
      HostileTestId("SEM-PROTOCOL-LOOKALIKE");
      PrimitiveFamilyEvidence("semantic-support-types", "ordinary-lookalike-denial", "SEM-PRIM-SCALAR-AUTH");
      PrimitiveFamilyEvidence("atomic-support-types", "ordinary-lookalike-denial", "SEM-PRIM-SCALAR-AUTH");
      PrimitiveFamilyEvidence("protocols", "ordinary-lookalike-denial", "SEM-PROTOCOL-LOOKALIKE")>]
    member _.``ordinary lookalike support types never acquire compiler semantics``() =
        let hostile =
            [ "module Main; enum CapacityError { Full } struct Rejected[T,E] { Value: T; Error: E; }  export func Main(): i32 { var values = SmallList[i32, 1].Create(); values.Add(42) catch { _ => {}, }; return 0; }",
              "SEM206"
              "module Main; enum LoadOrder { Relaxed, Acquire, SeqCst } export func Main(): i32 { let value = Atomic[i32].Create(42); return value.Load(LoadOrder.SeqCst); }",
              "SEM302"
              "module Main; interface From[S] { func From(take value: S): Self; } export func Main(): i32 { return 42; }",
              "SEM108" ]

        for source, expected in hostile do
            match Helpers.bind source with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
            | Ok _ -> failwith $"ordinary lookalike reached {expected} semantics"

        let renderType identity =
            let shape = AuthenticatedTypeIdentity.shape identity

            let name =
                AuthenticatedTypeIdentity.stableKey identity |> _.Split('/') |> Array.last

            let genericParameters =
                match shape.GenericParameters with
                | [] -> ""
                | values -> "[" + String.concat "," values + "]"

            let typeAt index = shape.GenericParameters[index]

            let fields =
                shape.Fields
                |> List.map (fun (field, fieldType) ->
                    $"{field}: {AuthenticatedTypeIdentity.fieldSourceType shape fieldType};")
                |> String.concat " "

            let cases =
                shape.Cases
                |> List.map (fun (caseName, indices) ->
                    match indices with
                    | [] -> caseName
                    | values -> caseName + "(" + (values |> List.map typeAt |> String.concat ",") + ")")
                |> String.concat ", "

            match shape.Kind with
            | AuthenticatedStruct -> $"struct {name}{genericParameters} {{ {fields} }}"
            | AuthenticatedUnion -> $"union {name}{genericParameters} {{ {cases} }}"
            | AuthenticatedEnum -> $"enum {name} {{ {cases} }}"
            | AuthenticatedOpaque -> $"opaque {name}: i32;"

        for identity in AuthenticatedTypeIdentity.all do
            let source =
                $"module Main; {renderType identity} export func Main(): i32 {{ return 42; }}"

            match Helpers.bind source with
            | Error _ -> ()
            | Ok program -> Assert.False(program.Module.AuthenticatedTypes.ContainsKey identity)

        let protocolLookalikes =
            [ "Allocator", "interface Allocator { func Allocate(self): i32; }"
              "Iterator", "interface Iterator { func Next(change self): i32; }"
              "From", "interface From[S] { func From(take value: S): Self; }"
              "TryFrom", "interface TryFrom[S] { func TryFrom(value: S): Self; }"
              "Eq", "interface Eq { func Equals(self, other: Self): bool [pure, noalloc]; }"
              "Hash",
              "opaque HashState: i32; interface Eq { func Equals(self, other: Self): bool [pure, noalloc]; } interface Hash requires Self: Eq { func Hash(self, state: HashState): HashState [pure, noalloc]; }"
              "Ord",
              "enum Ordering { Less, Equal, Greater } interface Eq { func Equals(self, other: Self): bool [pure, noalloc]; } interface Ord requires Self: Eq { func Compare(self, other: Self): Ordering [pure, noalloc]; }"
              "Result", "interface Result { func Value(self): i32; }"
              "Never", "interface Never { func Value(self): i32; }"
              "Rejected", "interface Rejected { func Value(self): i32; }"
              "Option", "interface Option { func Value(self): i32; }"
              "Discharge",
              "@default_noop interface Discharge[T] { func Discharge(take value: T) [noalloc, no_panic, no_trap]; }"
              "TextWriter",
              "interface TextWriter { type Error; func Write(change self, text: StringView) fails Self.Error; }"
              "DisplayFormat",
              "interface TextWriter { type Error; func Write(change self, text: StringView) fails Self.Error; } interface DisplayFormat { func Display[W](self, change writer: W) fails W.Error requires W: TextWriter; }" ]
            |> Map.ofList

        let protocolNames =
            [ yield! BuiltinProtocolIdentity.all |> List.map snd
              yield!
                  AuthenticatedProtocolIdentity.all
                  |> List.map (AuthenticatedProtocolIdentity.stableKey >> _.Split('/') >> Array.last) ]

        for name in protocolNames do
            let declaration = protocolLookalikes[name]
            let source = $"module Main; {declaration} export func Main(): i32 {{ return 42; }}"

            match Helpers.bind source with
            | Error _ -> ()
            | Ok program -> Assert.Empty program.Module.AuthenticatedProtocols

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic lexical conformance matches nested callable contracts exactly``() =
        // Each provider disposes of its payload by registering it with `use` (a closure that
        // held the payload without consuming it would be SEM170 at its body, ERA1 A34).
        let positive =
            "module Main; @default_noop interface Cleanup[T] { func Cleanup(take value: T) [noalloc, no_panic, no_trap]; } type Work[R,E] = scoped must_drop noalloc no_panic no_trap func take(): R fails E suspends; enum Provider { Value } conform[T] Provider to Cleanup[Work[T,T]] { func Cleanup(take value: Work[T,T]) [noalloc, no_panic, no_trap] { use owned = take value; return; } } func Through[T](take value: Work[T,T], using cleanup: Cleanup[Work[T,T]]): i32 { cleanup.Cleanup(take value); return 42; } func Forward[T](take value: Work[T,T], using provider: Provider): i32 { return Through[T](take value); } export func Main(): i32 { let provider = Provider.Value; use work: Work[i32,i32] = || 1; return Forward[i32](take work, provider: provider); }"

        positive |> Helpers.bind |> Helpers.get |> ignore

        let rejected =
            [ "repeated generic consistency",
              // One conformance parameter appearing twice must resolve to one identity.
              "module Main; @default_noop interface Cleanup[T] { func Cleanup(take value: T) [noalloc, no_panic, no_trap]; } type Work[R,E] = scoped must_drop noalloc no_panic no_trap func take(): R fails E suspends; enum Provider { Value } conform[T] Provider to Cleanup[Work[T,T]] { func Cleanup(take value: Work[T,T]) [noalloc, no_panic, no_trap] { use owned = take value; return; } } func Through(take value: Work[i32,bool], using cleanup: Cleanup[Work[i32,bool]]): i32 { cleanup.Cleanup(take value); return 0; } func Forward(take value: Work[i32,bool], using provider: Provider): i32 { return Through(take value); } export func Main(): i32 { return 42; }"
              "result/failure mismatch",
              // Fixed result/failure members are part of the callable identity.
              "module Main; @default_noop interface Cleanup[T] { func Cleanup(take value: T) [noalloc, no_panic, no_trap]; } type Work[R,E] = scoped must_drop noalloc no_panic no_trap func take(): R fails E suspends; enum Provider { Value } conform[T] Provider to Cleanup[Work[T,i32]] { func Cleanup(take value: Work[T,i32]) [noalloc, no_panic, no_trap] { use owned = take value; return; } } func Through(take value: Work[bool,bool], using cleanup: Cleanup[Work[bool,bool]]): i32 { cleanup.Cleanup(take value); return 0; } func Forward(take value: Work[bool,bool], using provider: Provider): i32 { return Through(take value); } export func Main(): i32 { return 42; }"
              "callable invocation mode mismatch",
              // Invocation authority cannot be widened while selecting a provider: a repeatable
              // callable's provider does not serve a `must_drop` Take payload. (A repeatable
              // payload cannot be `must_drop`, SEM419, so CE5 admits its default by type; the
              // provider question is asked in this direction.)
              "module Main; @default_noop interface Cleanup[T] { func Cleanup(take value: T) [noalloc, no_panic, no_trap]; } type TakeWork[T] = scoped must_drop noalloc no_panic no_trap func take(): T; type LookWork[T] = scoped noalloc no_panic no_trap func(): T; enum Provider { Value } conform[T] Provider to Cleanup[LookWork[T]] { func Cleanup(take value: LookWork[T]) [noalloc, no_panic, no_trap] { return; } } func Through(take value: TakeWork[i32], using cleanup: Cleanup[TakeWork[i32]]): i32 { cleanup.Cleanup(take value); return 0; } func Forward(take value: TakeWork[i32], using provider: Provider): i32 { return Through(take value); } export func Main(): i32 { return 42; }"
              "callable execution mismatch",
              // Direct and Suspending callable ceilings are distinct conformance evidence.
              "module Main; @default_noop interface Cleanup[T] { func Cleanup(take value: T) [noalloc, no_panic, no_trap]; } type DirectWork[T] = scoped must_drop noalloc no_panic no_trap func take(): T; type SuspendsWork[T] = scoped must_drop noalloc no_panic no_trap func take(): T suspends; enum Provider { Value } conform[T] Provider to Cleanup[DirectWork[T]] { func Cleanup(take value: DirectWork[T]) [noalloc, no_panic, no_trap] { use owned = take value; return; } } func Through(take value: SuspendsWork[i32], using cleanup: Cleanup[SuspendsWork[i32]]): i32 { cleanup.Cleanup(take value); return 0; } func Forward(take value: SuspendsWork[i32], using provider: Provider): i32 { return Through(take value); } export func Main(): i32 { return 42; }" ]

        for name, source in rejected do
            match Helpers.bind source with
            | Error diagnostics -> Assert.Equal("SEM144", diagnostics.Head.Id)
            | Ok _ -> failwithf "%s reached the ownership-bearing default" name

        // The closure body consumes its capture: one that still held it would be SEM170
        // at the body (ERA1 A34) before the provider selection is reached.
        let ownedDefault =
            "module Main; @default_noop interface Cleanup[T] { func Cleanup(take value: T) [noalloc, no_panic, no_trap]; } @must_drop struct Resource { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } func Finish(take resource: Resource): i32 [noalloc, no_panic, no_trap] { let value = resource.Value; resource.Close(); return value; } type Work = scoped must_drop noalloc no_panic no_trap func take(): i32; func Through(take value: Work, using cleanup: Cleanup[Work]): i32 { cleanup.Cleanup(take value); return 42; } export func Main(): i32 { use resource = Resource { Value: 1 }; use work: Work = [take resource] || Finish(take resource); return Through(take work); }"

        match Helpers.bind ownedDefault with
        | Error diagnostics -> Assert.Equal("SEM144", diagnostics.Head.Id)
        | Ok _ -> failwith "an owned callable environment reached the default-noop provider"

        // CE5: an unmarked callable payload is obligation-free by its type, repeatable kinds
        // included, so its default is admitted without a provider or value evidence.
        let byType =
            "module Main; @default_noop interface Cleanup[T] { func Cleanup(take value: T) [noalloc, no_panic, no_trap]; } type LookWork[T] = scoped noalloc no_panic no_trap func(): T; type TakeWork[T] = scoped noalloc no_panic no_trap func take(): T; func ThroughLook(take value: LookWork[i32], using cleanup: Cleanup[LookWork[i32]]): i32 { cleanup.Cleanup(take value); return 0; } func ThroughTake(take value: TakeWork[i32], using cleanup: Cleanup[TakeWork[i32]]): i32 { cleanup.Cleanup(take value); return 0; } func Look(take value: LookWork[i32]): i32 { return ThroughLook(take value); } func Take(take value: TakeWork[i32]): i32 { return ThroughTake(take value); } export func Main(): i32 { return 42; }"

        byType |> Helpers.bind |> Helpers.get |> ignore

        let storedDefaults =
            [ "capture-free", "let work: Work = || 1; return Through(take work);"
              "Look-only", "let value = 1; let work: Work = [value] || value; return Through(take work);"
              "Copy Take", "let value = 1; let work: Work = [take value] || value; return Through(take work);" ]

        for name, body in storedDefaults do
            let source =
                "module Main; @default_noop interface Cleanup[T] { func Cleanup(take value: T) [noalloc, no_panic, no_trap]; } type Work = scoped noalloc no_panic no_trap func take(): i32; func Through(take value: Work, using cleanup: Cleanup[Work]): i32 { cleanup.Cleanup(take value); return 42; } func Stored(): i32 { "
                + body
                + " } export func Main(): i32 { return Stored(); }"

            match Helpers.bind source with
            | Ok _ -> ()
            | Error diagnostics -> failwithf "%s stored callable lost exact no-op evidence: %A" name diagnostics

        let overlapping =
            "module Main; @default_noop interface Cleanup[T] { func Cleanup(take value: T) [noalloc, no_panic, no_trap]; } type Work[R,E] = scoped func take(): R fails E suspends; enum Provider { Value } conform[T] Provider to Cleanup[Work[T,T]] { func Cleanup(take value: Work[T,T]) [noalloc, no_panic, no_trap] { let discard: scoped noalloc no_panic no_trap func take(): i32 = [take value] || 0; discard(); return; } } conform[U] Provider to Cleanup[Work[i32,U]] { func Cleanup(take value: Work[i32,U]) [noalloc, no_panic, no_trap] { let discard: scoped noalloc no_panic no_trap func take(): i32 = [take value] || 0; discard(); return; } } export func Main(): i32 { return 42; }"

        match Helpers.bind overlapping with
        | Error diagnostics -> Assert.Equal<string list>([ "SEM294"; "SEM294" ], diagnostics |> List.map _.Id)
        | Ok _ -> failwith "structurally overlapping callable conformances reached coherence"

        let recursivelyDisjoint =
            "module Main; @default_noop interface Cleanup[T] { func Cleanup(take value: T) [noalloc, no_panic, no_trap]; } type Work[R,E] = scoped func take(): R fails E suspends; enum Provider { Value } conform[T] Provider to Cleanup[Work[T,T]] { func Cleanup(take value: Work[T,T]) [noalloc, no_panic, no_trap] { let discard: scoped noalloc no_panic no_trap func take(): i32 = [take value] || 0; discard(); return; } } conform[U] Provider to Cleanup[Work[U,[U; 1]]] { func Cleanup(take value: Work[U,[U; 1]]) [noalloc, no_panic, no_trap] { let discard: scoped noalloc no_panic no_trap func take(): i32 = [take value] || 0; discard(); return; } } export func Main(): i32 { return 42; }"

        recursivelyDisjoint |> Helpers.bind |> Helpers.get |> ignore

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``functions locals calls and control cross HIR and MIR``() =
        let root = Helpers.tempSourcePackage program
        let manifest = Path.Combine(root, "buk.toml")
        let hir = Service.emitHir manifest |> Helpers.get
        let mir = Service.emitMir manifest |> Helpers.get
        Assert.Contains("call func#", hir)
        Assert.Contains("local#", hir)
        Assert.Contains("branch", mir)
        Assert.Contains("goto", mir)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; export func Main(): i32 { defer { } return 42; }")>]
    [<InlineData("module Main; export func Main(): i32 { defer { return; } return 42; }")>]
    [<InlineData("module Main; export func Main(): i32 { defer { panic; } return 42; }")>]
    [<InlineData("module Main; export func Main(): i32 { defer { trap; } return 42; }")>]
    [<InlineData("module Main; export func Main(): i32 { var value = 1; defer { value = value / 1; } return 42; }")>]
    [<InlineData("module Main; union E { Bad } export func Main(): i32 { defer { fail E.Bad; } return 42; }")>]
    member _.``defer rejects empty control-transfer and effectful actions``(source: string) =
        Assert.True(Helpers.bind source |> Result.isError)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``defer admits general safe actions and pins captures``() =
        let source =
            "module Main; func Value(): i32 { return 1; } export func Main(): i32 { var value = 0; defer { value = Value(); } return value; }"

        Helpers.bind source |> Helpers.get |> ignore

        let retirement =
            "module Main; func Consume(take value: i32): i32 { return value; } export func Main(): i32 { var output = 0; let source = 1; defer { output = source; } let ignored = Consume(take source); return output + ignored; }"

        match Helpers.bind retirement with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM155")
        | Ok _ -> failwith "active defer local was retired"

        let deferredReinitialization =
            "module Main; func Consume(take value: i32): i32 { return value; } export func Main(): i32 { var value = 1; let ignored = Consume(take value); defer { value = 2; } return value + ignored; }"

        match Helpers.bind deferredReinitialization with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM117")
        | Ok _ -> failwith "deferred assignment reinitialized its target at registration"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; @move_only struct R { Value: i32; } @move_only struct Pair { Left: i32; Right: R; } func Bad(take pair: Pair): i32 { return match pair { Pair { Left: left, .. } => left, }; } export func Main(): i32 { return 42; }",
                 "SEM207")>]
    [<InlineData("module Main; @must_drop struct Pair { Left: i32; Right: i32; @cleanup func Close(take self) { return; } } func Bad(take pair: Pair): i32 { return match pair { Pair { Left: left, Right: right } => left + right, }; } export func Main(): i32 { return 42; }",
                 "SEM170")>]
    [<InlineData("module Main; @move_only struct R { Value: i32; } union Choice { Empty, Item(i32, R) } func Bad(take choice: Choice): i32 { return match choice { .Empty => 0, .Item(value, _) => value, }; } export func Main(): i32 { return 42; }",
                 "SEM207")>]
    [<InlineData("module Main; @must_drop union Choice { Item(i32), @cleanup func Close(take self) { return; } } func Bad(take choice: Choice): i32 { return match choice { .Item(value) => value, }; } export func Main(): i32 { return 42; }",
                 "SEM170")>]
    member _.``non-Copy aggregate retirement rejects partial borrowed and cleanup-bypassing matches``
        (source: string, expected: string)
        =
        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | Ok _ -> failwith $"expected {expected}"

    // Decision BA10: a match on a borrowed aggregate (a Look or Change place, not an owned
    // local) borrows it for its bindings instead of retiring it, so a whole pattern that
    // binds only Copy fields reads copies and is accepted; moving a payload out of it still
    // needs `take` on an owned local.
    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; @move_only struct Pair { Left: i32; Right: i32; } func Sum(pair: Pair): i32 { return match pair { Pair { Left: left, Right: right } => left + right, }; } export func Main(): i32 { return Sum(Pair { Left: 40, Right: 2 }); }")>]
    [<InlineData("module Main; @move_only struct Pair { Left: i32; Right: i32; } func Sum(change pair: Pair): i32 { return match pair { Pair { Left: left, Right: right } => left + right, }; } export func Main(): i32 { var pair = Pair { Left: 40, Right: 2 }; return Sum(change pair); }")>]
    member _.``a match on a borrowed aggregate lends its fields instead of retiring it``(source: string) =
        source |> Helpers.bind |> Helpers.get |> ignore

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``MIR rejects a failing interface slot forged as a value call``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; union E { Bad } interface Mixed { func Read(value: Self): i32; func Get(value: Self): i32 fails E; } struct Cell { Value: i32; } conform Cell to Mixed { func Read(value: Cell): i32 { return value.Value; } func Get(value: Cell): i32 fails E { fail E.Bad; } } func Use[T](value: T): i32 requires T: Mixed { return T.Read(value); } export func Main(): i32 { return Use[Cell](Cell { Value: 42 }); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let forge (body: UncheckedMir) =
            let failingSlot =
                body.Interfaces
                |> List.collect _.Methods
                |> List.find (fun method' -> method'.FailureType.IsSome)
                |> _.FunctionId

            let forgeValue (value: MirValue) =
                match value.Kind with
                | MirInterfaceCall(subject, interfaceId, _, arguments, interfaceArguments) ->
                    { value with
                        Kind = MirInterfaceCall(subject, interfaceId, failingSlot, arguments, interfaceArguments) }
                | _ -> value

            let forgeFunction function' =
                { function' with
                    Blocks =
                        function'.Blocks
                        |> List.map (fun block ->
                            { block with
                                Instructions =
                                    block.Instructions
                                    |> List.map (function
                                        | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                                            MirStoreLocal(local, forgeValue value)
                                        | MirEvaluate value -> MirEvaluate(forgeValue value)
                                        | instruction -> instruction)
                                Terminator =
                                    block.Terminator
                                    |> Option.map (function
                                        | MirReturn value -> MirReturn(forgeValue value)
                                        | terminator -> terminator) }) }

            { body with
                Functions = body.Functions |> List.map forgeFunction
                FunctionTemplates =
                    body.FunctionTemplates
                    |> List.map (fun template ->
                        { template with
                            Function = forgeFunction template.Function }) }

        match Pipeline.tryAdmitSemanticGenericUnchecked forge generic with
        | Error problem -> Assert.Contains("MIR031", problem)
        | Ok _ -> failwith "forged failing interface value call reached specialization"

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Inference")>]
    member _.``array defaulting resumes nominal discovery independent of element order``() =
        let source =
            "module Main; union Maybe[T] { None, Some(T) } func Empty[T](): Maybe[T] { return .None; } export func Main(): i32 { let forward = [Empty(), Maybe.Some(0)]; let reverse = [Maybe.Some(0), Empty()]; forward; reverse; return 42; }"

        source |> Helpers.bind |> Helpers.get |> ignore

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "NumericConversion")>]
    member _.``integer conversion admission is the portable ten width matrix``() =
        let builtins = Helpers.semanticContext () |> Helpers.builtins

        let ordinary =
            [ builtins.I8
              builtins.I16
              builtins.I32
              builtins.I64
              builtins.ISize
              builtins.U8
              builtins.U16
              builtins.U32
              builtins.U64
              builtins.USize ]

        // Decision SC1: From only where exact on every target, with isize/usize any width
        // from 32 to 64 bits. Stated explicitly, not re-derived from the implementation.
        let exact =
            Set.ofList
                [ builtins.I8, builtins.I16
                  builtins.I8, builtins.I32
                  builtins.I8, builtins.I64
                  builtins.I8, builtins.ISize
                  builtins.I16, builtins.I32
                  builtins.I16, builtins.I64
                  builtins.I16, builtins.ISize
                  builtins.I32, builtins.I64
                  builtins.I32, builtins.ISize
                  builtins.ISize, builtins.I64
                  builtins.U8, builtins.I16
                  builtins.U8, builtins.I32
                  builtins.U8, builtins.I64
                  builtins.U8, builtins.ISize
                  builtins.U8, builtins.U16
                  builtins.U8, builtins.U32
                  builtins.U8, builtins.U64
                  builtins.U8, builtins.USize
                  builtins.U16, builtins.I32
                  builtins.U16, builtins.I64
                  builtins.U16, builtins.ISize
                  builtins.U16, builtins.U32
                  builtins.U16, builtins.U64
                  builtins.U16, builtins.USize
                  builtins.U32, builtins.I64
                  builtins.U32, builtins.U64
                  builtins.U32, builtins.USize
                  builtins.USize, builtins.U64 ]

        Assert.Equal(28, exact.Count)

        for source in ordinary do
            for target in ordinary do
                Assert.Equal(
                    Set.contains (source, target) exact,
                    IntegerConversion.admits builtins ExactIntegerConversion source target
                )

                Assert.Equal(
                    source <> target,
                    IntegerConversion.admits builtins TruncatingIntegerConversion source target
                )

        // Rune: only its exact u32 bits; the trusted cast is the one truncating form.
        for scalar in ordinary do
            Assert.Equal(
                (scalar = builtins.U32),
                IntegerConversion.admits builtins ExactIntegerConversion builtins.Rune scalar
            )

            Assert.False(IntegerConversion.admits builtins ExactIntegerConversion scalar builtins.Rune)
            Assert.False(IntegerConversion.admits builtins TruncatingIntegerConversion builtins.Rune scalar)

            Assert.Equal(
                (scalar = builtins.U32),
                IntegerConversion.admits builtins TruncatingIntegerConversion scalar builtins.Rune
            )

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Inference"); Trait("Category", "Const")>]
    member _.``resolved u8 const arithmetic rejects overflow at its intermediate width``() =
        let source =
            "module Main; const Sum: u8 = 250 + 10; export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun problem -> problem.Id = "SEM323")
        | Ok _ -> failwith "overflowing u8 constant reached a bound module"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``redundant explicit generic arguments have a proven omission fix``() =
        let context = Helpers.semanticContext ()

        let program =
            Helpers.parse
                "module Main; func Identity[T](value: T): T requires T: Copy { return value; } export func Main(): i32 { return Identity[i32](42); }"
            |> Binding.bindModule context
            |> Helpers.get

        let fix = program.CanonicalFixCandidates |> List.exactlyOne
        Assert.Equal("CAN004", fix.Id)
        Assert.Equal("", fix.Replacement)
        Assert.Contains(("proof", "principal-local-inference"), fix.Facts)

    [<Theory; Trait("Category", "SemanticCore"); InlineData(false); InlineData(true)>]
    member _.``declared interface prerequisites imply conditional requirements``(constrained: bool) =
        let requirement = if constrained then "Strong" else "Unrelated"

        let source =
            $"module Main; interface Gate {{}} interface Strong requires Self: Gate {{}} interface Unrelated {{}} interface Ready {{}} struct Wrap[T] {{ Value: T; }} conform[T] Wrap[T] to Ready requires T: Gate; func Need[R](): i32 requires R: Ready {{ return 42; }} func Bridge[T](): i32 requires T: {requirement} {{ return Need[Wrap[T]](); }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Ok _ -> Assert.True constrained
        | Error diagnostics ->
            Assert.False(constrained, sprintf "%A" diagnostics)
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM095")

    [<Theory; Trait("Category", "SemanticCore"); InlineData(false); InlineData(true)>]
    member _.``parameterized interface prerequisites preserve their arguments``(constrained: bool) =
        let argument = if constrained then "i32" else "bool"

        let source =
            $"module Main; interface Gate[A] {{ func Consume(take value: A); }} interface Strong[A] requires Self: Gate[A] {{ func Consume(take value: A); }} func Need[T,A](): i32 requires T: Gate[A] {{ return 42; }} func Bridge[T](): i32 requires T: Strong[i32] {{ return Need[T,{argument}](); }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Ok _ -> Assert.True constrained
        | Error diagnostics ->
            Assert.False(constrained, sprintf "%A" diagnostics)
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM095")

    [<Theory; Trait("Category", "SemanticCore"); InlineData(false); InlineData(true)>]
    member _.``interface prerequisite substitution reaches nested arguments``(constrained: bool) =
        let argument = if constrained then "i32" else "bool"

        let source =
            $"module Main; struct Wrap[A] {{ Value: A; }} interface Gate[A] {{ func Consume(take value: A); }} interface Strong[A] requires Self: Gate[Wrap[A]] {{ func Consume(take value: A); }} func Need[T,A](): i32 requires T: Gate[Wrap[A]] {{ return 42; }} func Bridge[T](): i32 requires T: Strong[i32] {{ return Need[T,{argument}](); }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Ok _ -> Assert.True constrained
        | Error diagnostics ->
            Assert.False(constrained, sprintf "%A" diagnostics)
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM095")

    [<Theory; Trait("Category", "SemanticCore"); InlineData(false); InlineData(true)>]
    member _.``interface prerequisites can constrain an argument subject``(constrained: bool) =
        let subject = if constrained then "A" else "T"

        let source =
            $"module Main; interface Gate {{}} interface Strong[A] requires A: Gate {{ func Consume(take value: A); }} func Need[T](): i32 requires T: Gate {{ return 42; }} func Bridge[T,A](): i32 requires T: Strong[A] {{ return Need[{subject}](); }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Ok _ -> Assert.True constrained
        | Error diagnostics ->
            Assert.False(constrained, sprintf "%A" diagnostics)
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM095")

    [<Theory; Trait("Category", "SemanticCore"); InlineData(false); InlineData(true)>]
    member _.``transitive prerequisites preserve their subject``(constrained: bool) =
        let subject = if constrained then "T" else "U"

        let source =
            $"module Main; interface Gate {{}} interface Middle requires Self: Gate {{}} interface Strong requires Self: Middle {{}} interface Ready {{}} struct Wrap[T] {{ Value: T; }} conform[T] Wrap[T] to Ready requires T: Gate; func Need[R](): i32 requires R: Ready {{ return 42; }} func Bridge[T,U](): i32 requires {subject}: Strong {{ return Need[Wrap[T]](); }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Ok _ -> Assert.True constrained
        | Error diagnostics ->
            Assert.False(constrained, sprintf "%A" diagnostics)
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM095")

    [<Theory; Trait("Category", "SemanticCore"); InlineData(false); InlineData(true)>]
    member _.``cyclic interface assumptions do not manufacture prerequisites``(constrained: bool) =
        let extra = if constrained then ", Self: Gate" else ""

        let source =
            $"module Main; interface Gate {{}} interface Strong requires Self: Middle {{}} interface Middle requires Self: Strong{extra} {{}} func Need[T](): i32 requires T: Gate {{ return 42; }} func Bridge[T](): i32 requires T: Strong {{ return Need[T](); }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Ok _ -> Assert.True constrained
        | Error diagnostics ->
            Assert.False(constrained, sprintf "%A" diagnostics)
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM095")

    [<Theory; Trait("Category", "SemanticCore"); InlineData(false); InlineData(true)>]
    member _.``implied assumptions stay outside sibling application caches``(reverse: bool) =
        let valid = "func Hint(self): i32 requires T: Strong { return Need[Wrap[T]](); }"
        let invalid = "func Read(self): i32 { return Need[Wrap[T]](); }"
        let methods = if reverse then invalid + valid else valid + invalid

        let source =
            $"module Main; interface Gate {{}} interface Strong requires Self: Gate {{}} interface Ready {{}} struct Wrap[T] {{ Value: T; }} conform[T] Wrap[T] to Ready requires T: Gate; func Need[R](): i32 requires R: Ready {{ return 42; }} struct Cell[T] {{ Value: T; {methods} }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM095")
        | Ok _ -> failwith "unconstrained sibling borrowed another declaration's implication"

    [<Theory; Trait("Category", "SemanticCore"); InlineData(false); InlineData(true)>]
    member _.``generic inherent prerequisites stay in the caller scope``(constrained: bool) =
        let requirement = if constrained then " requires T: Marked" else ""

        let source =
            $"module Main; interface Marked {{}} interface Ready {{}} struct Wrapped[T] {{ Value: T; }} conform[T] Wrapped[T] to Ready requires T: Marked; func Require[R](): i32 requires R: Ready {{ return 42; }} struct Cell[T] {{ Value: T; func Hint(self): i32 requires T: Marked {{ return Require[Wrapped[T]](); }} func Read(self): i32{requirement} {{ return Require[Wrapped[T]](); }} }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Ok _ -> Assert.True constrained
        | Error diagnostics ->
            Assert.False constrained
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM095")

    [<Theory;
      InlineData("HIR", false);
      InlineData("HIR", true);
      InlineData("MIR", false);
      InlineData("MIR", true);
      Trait("Category", "HIR");
      Trait("Category", "MIR")>]
    member _.``generic inherent prerequisites survive typed admission``(phase: string, bareHead: bool) =
        let source =
            "module Main; interface Gate {} interface Reader { func Read(self): i32; } struct Adapter[T] { Value: i32; func Read(self): i32 requires T: Gate { return self.Value; } } conform[T] Adapter[T] to Reader requires T: Gate; export func Main(): i32 { return 42; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound
        let verified = Hir.verify builtins hir |> Helpers.get

        if phase = "HIR" then
            let forged =
                { hir with
                    Conformances =
                        hir.Conformances
                        |> List.map (fun value ->
                            if bareHead then
                                { value with
                                    TargetTypeId = value.Parameters.Head.TypeId }
                            else
                                { value with Constraints = [] }) }

            match Hir.verify builtins forged with
            | Error problem -> Assert.StartsWith("HIR", problem)
            | Ok _ -> failwith "forged conformance admitted"
        else
            let generic = Pipeline.lower builtins verified
            Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Helpers.get

            match
                Pipeline.tryAdmitSemanticGenericUnchecked
                    (fun program ->
                        { program with
                            Conformances =
                                program.Conformances
                                |> List.map (fun value ->
                                    if bareHead then
                                        { value with
                                            TargetTypeId = value.Parameters.Head.TypeId }
                                    else
                                        { value with Constraints = [] }) })
                    generic
            with
            | Error problem -> Assert.StartsWith("MIR", problem)
            | Ok _ -> failwith "forged conformance admitted"

    [<Theory; InlineData("HIR"); InlineData("MIR"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``implied interface prerequisites survive typed admission``(phase: string) =
        let source =
            "module Main; interface Gate {} interface Strong requires Self: Gate {} interface Reader { func Read(self): i32; } struct Adapter[T] { Value: i32; func Read(self): i32 requires T: Gate { return self.Value; } } conform[T] Adapter[T] to Reader requires T: Strong; export func Main(): i32 { return 42; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound
        let verified = Hir.verify builtins hir |> Helpers.get

        if phase = "HIR" then
            let forged =
                { hir with
                    Interfaces = hir.Interfaces |> List.map (fun value -> { value with Constraints = [] }) }

            match Hir.verify builtins forged with
            | Error problem -> Assert.StartsWith("HIR", problem)
            | Ok _ -> failwith "removed implied prerequisite admitted"
        else
            let generic = Pipeline.lower builtins verified
            Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Helpers.get

            match
                Pipeline.tryAdmitSemanticGenericUnchecked
                    (fun program ->
                        { program with
                            Interfaces = program.Interfaces |> List.map (fun value -> { value with Constraints = [] }) })
                    generic
            with
            | Error problem -> Assert.StartsWith("MIR", problem)
            | Ok _ -> failwith "removed implied prerequisite admitted"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("", "conform[X] Cell[X] to Reader requires X: Marked;", "SEM095")>]
    [<InlineData("", "conform[X] Cell[X] to Reader;", "SEM100")>]
    member _.``generic inherent conformance does not erase implementation prerequisites``
        (evidence: string, conformance: string, expected: string)
        =
        let source =
            $"module Main; interface Marked {{ }} interface Reader {{ func Read(self): i32; }} struct Token {{ Value: bool; }} {evidence} struct Cell[A] {{ Value: A; func Read(self): i32 requires A: Marked {{ return 42; }} }} {conformance} func ReadOne[R](value: R): i32 requires R: Reader {{ return value.Read(); }} export func Main(): i32 {{ return ReadOne(Cell[Token] {{ Value: Token {{ Value: true }} }}); }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | Ok _ -> failwith "unproved implementation prerequisite was admitted"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("interface Reader { type Error; } struct Input { Value: i32; } conform Input to Reader;", "SEM096")>]
    [<InlineData("interface Reader { type Error; } struct Input { Value: i32; } conform Input to Reader { type Error = i32; type Error = bool; }",
                 "SEM114")>]
    [<InlineData("interface Reader { type Error; } interface Other { type Error; } func Read[R](input: R): i32 fails R.Error requires R: Reader, R: Other { return 42; }",
                 "SEM103")>]
    [<InlineData("interface Reader { type Error; } func Read[R](input: R): i32 fails R.Error { return 42; }", "SEM103")>]
    [<InlineData("interface Reader { type Error; } func Convert[R,S](value: R.Error): S.Error requires R: Reader, S: Reader { return value; }",
                 "SEM019")>]
    [<InlineData("interface Valued { type Item; func Read(self): Self.Item; } struct Cell[T] { Value: T; func Read(self): bool { return true; } } conform[T] Cell[T] to Valued { type Item = i32; }",
                 "SEM100")>]
    [<InlineData("interface Reader { type Error = Self.Error; } struct Input { Value: i32; } conform Input to Reader;",
                 "SEM103")>]
    [<InlineData("interface Reader { type Error = Self.Later; type Later = i32; }", "SEM103")>]
    [<InlineData("interface Reader { type Error = [Self.Error; 0]; } struct Input { Value: i32; } conform Input to Reader;",
                 "SEM103")>]
    member _.``associated error constraints do not infer missing or interchangeable bindings``
        (body: string, expected: string)
        =
        match Helpers.bind ("module Main; " + body + " export func Main(): i32 { return 42; }") with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | Ok _ -> failwithf "expected %s" expected

    [<Theory; Trait("Category", "HIR"); Trait("Category", "MIR")>]
    [<InlineData("HIR", "arity")>]
    [<InlineData("HIR", "slot")>]
    [<InlineData("HIR", "constraint")>]
    [<InlineData("HIR", "concrete")>]
    [<InlineData("HIR", "runtime")>]
    [<InlineData("HIR", "fields")>]
    [<InlineData("HIR", "cases")>]
    [<InlineData("HIR", "constructor")>]
    [<InlineData("HIR", "unrelated")>]
    [<InlineData("HIR", "failure")>]
    [<InlineData("MIR", "arity")>]
    [<InlineData("MIR", "slot")>]
    [<InlineData("MIR", "constraint")>]
    [<InlineData("MIR", "concrete")>]
    [<InlineData("MIR", "runtime")>]
    [<InlineData("MIR", "fields")>]
    [<InlineData("MIR", "cases")>]
    [<InlineData("MIR", "constructor")>]
    [<InlineData("MIR", "unrelated")>]
    [<InlineData("MIR", "failure")>]
    member _.``associated projections require exact slot shape and constraint``(phase: string, change: string) =
        let source =
            "module Main; interface Reader { type Error; func Read(change self): i32 fails Self.Error; } struct Input { Value: i32; func Read(change self): i32 fails i32 { return self.Value; } } conform Input to Reader { type Error = i32; } func ReadOne[R](change input: R): i32 fails R.Error requires R: Reader { return try input.Read(); } export func Main(): i32 { var input = Input { Value: 42 }; return ReadOne(change input) catch { _ => 0, }; }"

        let source =
            if change = "unrelated" then
                source
                + " interface Other { type Error; } func Ignore[S](value: S): i32 requires S: Other { return 0; }"
            else
                source

        let bound = Helpers.bind source |> Helpers.get
        let builtins = SemanticContext.builtins bound.Module.Context
        let hir = Hir.lower bound
        let verified = Hir.verify builtins hir |> Helpers.get

        let reader =
            bound.Module.Interfaces
            |> List.find (fun interface' -> interface'.Name = "Reader")

        let _, slot, _ = Assert.Single reader.AssociatedTypes

        let projection =
            hir.TypeApplications
            |> List.filter (fun application ->
                application.TemplateTypeId = slot
                && match application.Arguments with
                   | subject :: _ -> subject <> reader.SelfTypeId
                   | [] -> false)
            |> Assert.Single

        let constructorId, _ = SemanticContext.addType bound.Module.Context

        let definition =
            hir.Types |> List.find (fun definition -> definition.Name = "Input")

        let ownerId = definition.TypeId
        let field = (Assert.Single definition.Fields).FieldId
        let caseId, _ = SemanticContext.addCase bound.Module.Context
        let mutable rewrites = 0

        if phase = "HIR" then
            let changed =
                match change with
                | "arity" ->
                    { hir with
                        TypeApplications = [ { projection with Arguments = [] } ] }
                | "slot" ->
                    { hir with
                        TypeApplications =
                            [ { projection with
                                  TemplateTypeId = builtins.I32 } ] }
                | "concrete" ->
                    { hir with
                        TypeApplications = [ { projection with Concrete = true } ] }
                | "constraint" ->
                    { hir with
                        FunctionTemplates =
                            hir.FunctionTemplates
                            |> List.map (fun template -> { template with Constraints = [] }) }
                | "constructor" ->
                    { hir with
                        TypeConstructors =
                            [ { TypeId = constructorId
                                TemplateTypeId = slot
                                HoleCount = 1
                                Arguments = [ None ] } ] }
                | "unrelated" ->
                    let templates =
                        hir.FunctionTemplates
                        |> List.map (fun template ->
                            let constraints =
                                template.Constraints
                                |> List.filter (fun constraint' -> constraint'.InterfaceId <> reader.InterfaceId)

                            { template with
                                Constraints = constraints })

                    { hir with
                        FunctionTemplates = templates }
                | "runtime" ->
                    { hir with
                        Types =
                            { definition with
                                TypeId = projection.TypeId }
                            :: hir.Types }
                | "failure" ->
                    let templates =
                        hir.FunctionTemplates
                        |> List.map (fun template ->
                            let statements =
                                template.Body.Statements
                                |> List.map (function
                                    | HirReturn(local, value, origin) ->
                                        match value.Kind with
                                        | HirInterfaceCall(subject,
                                                           interfaceId,
                                                           target,
                                                           _,
                                                           failure,
                                                           arguments,
                                                           interfaceArguments) ->
                                            rewrites <- rewrites + 1

                                            let value =
                                                { value with
                                                    Kind =
                                                        HirInterfaceCall(
                                                            subject,
                                                            interfaceId,
                                                            target,
                                                            Some builtins.Bool,
                                                            failure,
                                                            arguments,
                                                            interfaceArguments
                                                        ) }

                                            HirReturn(local, value, origin)
                                        | _ -> HirReturn(local, value, origin)
                                    | statement -> statement)

                            { template with
                                Body =
                                    { template.Body with
                                        Statements = statements } })

                    { hir with
                        FunctionTemplates = templates }
                | "fields" ->
                    { hir with
                        TypeApplications =
                            [ { projection with
                                  FieldIds = [ field, field ] } ] }
                | "cases" ->
                    { hir with
                        TypeApplications =
                            [ { projection with
                                  CaseIds = [ caseId, caseId ] } ] }
                | _ -> failwith "unknown mutation"

            let expected =
                if change = "failure" then
                    "HIR024 invalid interface call signature"
                else
                    "HIR023 invalid generic type application metadata"

            match Hir.verify builtins changed with
            | Error message -> Assert.StartsWith(expected, message)
            | Ok _ -> failwithf "expected %s" expected
        else
            let generic = Pipeline.lower builtins verified

            let result =
                Pipeline.tryAdmitSemanticGenericUnchecked
                    (fun body ->
                        let projection =
                            body.TypeApplications
                            |> List.filter (fun application ->
                                application.TemplateTypeId = slot
                                && match application.Arguments with
                                   | subject :: _ -> subject <> reader.SelfTypeId
                                   | [] -> false)
                            |> Assert.Single

                        let definition =
                            body.Types |> List.find (fun definition -> definition.TypeId = ownerId)

                        match change with
                        | "arity" ->
                            { body with
                                TypeApplications = [ { projection with Arguments = [] } ] }
                        | "slot" ->
                            { body with
                                TypeApplications =
                                    [ { projection with
                                          TemplateTypeId = builtins.I32 } ] }
                        | "concrete" ->
                            { body with
                                TypeApplications = [ { projection with Concrete = true } ] }
                        | "constraint" ->
                            { body with
                                FunctionTemplates =
                                    body.FunctionTemplates
                                    |> List.map (fun template -> { template with Constraints = [] }) }
                        | "constructor" ->
                            { body with
                                TypeConstructors =
                                    [ { TypeId = constructorId
                                        TemplateTypeId = slot
                                        Arguments = [ None ] } ] }
                        | "unrelated" ->
                            let templates =
                                body.FunctionTemplates
                                |> List.map (fun template ->
                                    let constraints =
                                        template.Constraints
                                        |> List.filter (fun constraint' ->
                                            constraint'.InterfaceId <> reader.InterfaceId)

                                    { template with
                                        Constraints = constraints })

                            { body with
                                FunctionTemplates = templates }
                        | "runtime" ->
                            { body with
                                Types =
                                    { definition with
                                        TypeId = projection.TypeId }
                                    :: body.Types }
                        | "failure" ->
                            let templates =
                                body.FunctionTemplates
                                |> List.map (fun template ->
                                    let blocks =
                                        template.Function.Blocks
                                        |> List.map (fun block ->
                                            match block.Terminator with
                                            | Some(MirFail({ Kind = MirInvokeFailure _ } as failed)) ->
                                                rewrites <- rewrites + 1

                                                { block with
                                                    Instructions =
                                                        block.Instructions
                                                        @ [ MirEvaluate { failed with Type = builtins.Bool } ] }
                                            | _ -> block)

                                    { template with
                                        Function =
                                            { template.Function with
                                                Blocks = blocks } })

                            { body with
                                FunctionTemplates = templates }
                        | "fields" ->
                            { body with
                                TypeApplications =
                                    [ { projection with
                                          FieldIds = [ field, field ] } ] }
                        | "cases" ->
                            { body with
                                TypeApplications =
                                    [ { projection with
                                          CaseIds = [ caseId, caseId ] } ] }
                        | _ -> failwith "unknown mutation")
                    generic

            let expected =
                if change = "failure" then
                    "MIR035 invalid invoke failure edge value"
                else
                    "MIR030 invalid generic application metadata"

            match result with
            | Error message -> Assert.StartsWith(expected, message)
            | Ok _ -> failwithf "expected %s" expected

        Assert.Equal((if change = "failure" then 1 else 0), rewrites)

    // Every value/context type mismatch spells both types through the binder's one
    // type display, including applied, tuple, fixed-array and callable shapes.
    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("func Wide(value: i64): i64 { return value; } func Probe(): i64 { let small: i32 = 40; return Wide(small); }",
                 "SEM019",
                 "argument 1 to 'Wide' has the wrong type: expected 'i64', found 'i32'")>]
    [<InlineData("func Probe(): i32 { let small: i32 = 40; let wide: i64 = small; return 1; }",
                 "SEM022",
                 "binding 'wide' initializer has the wrong type: expected 'i64', found 'i32'")>]
    [<InlineData("func Probe(): i32 { var total: i64 = 0; let small: i32 = 1; total = small; return 1; }",
                 "SEM025",
                 "assignment to 'total' has the wrong type: expected 'i64', found 'i32'")>]
    [<InlineData("func Probe(): i64 { let small: i32 = 1; return small; }",
                 "SEM019",
                 "stored value has the wrong type: expected 'i64', found 'i32'")>]
    [<InlineData("func Probe(): i32 { let flag = true; return match flag { 1 => 1, _ => 0, }; }",
                 "SEM049",
                 "pattern literal has the wrong type: expected 'bool', found 'i32'")>]
    [<InlineData("func Probe(): i32 { let value: i32 = 1; return match value { true => 1, _ => 0, }; }",
                 "SEM049",
                 "pattern literal has the wrong type: expected 'i32', found 'bool'")>]
    [<InlineData("func Probe(): i32 { let flag = true; return match flag { 1..3 => 1, _ => 0, }; }",
                 "SEM049",
                 "pattern literal has the wrong type: expected 'bool', found 'i32'")>]
    [<InlineData("func Probe(): i32 { let small: i32 = 1; const Other: bool = small; return 1; }",
                 "SEM327",
                 "constant initializer does not match its declared type: expected 'bool', found 'i32'")>]
    [<InlineData("union Maybe[T] { None, Some(T) } func Take(value: Maybe[i64]): i32 { return 1; } func Probe(): i32 { let item = Maybe[i32].Some(1); return Take(item); }",
                 "SEM019",
                 "argument 1 to 'Take' has the wrong type: expected 'Maybe[i64]', found 'Maybe[i32]'")>]
    [<InlineData("func Take(value: (i32, bool)): i32 { return 1; } func Probe(): i32 { let pair = (1, 2); return Take(pair); }",
                 "SEM019",
                 "argument 1 to 'Take' has the wrong type: expected '(i32, bool)', found '(i32, i32)'")>]
    [<InlineData("func Take(value: [u8; 4]): i32 { return 1; } func Probe(): i32 { let bytes: [u8; 3] = [1, 2, 3]; return Take(bytes); }",
                 "SEM019",
                 "argument 1 to 'Take' has the wrong type: expected '[u8; 4]', found '[u8; 3]'")>]
    [<InlineData("func Id(value: i32): i32 { return value; } func Take(action: func(i32): bool): i32 { return 1; } func Probe(): i32 { let action: func(i32): i32 = Id; return Take(action); }",
                 "SEM019",
                 "argument 1 to 'Take' has the wrong type: expected 'func(i32): bool', found 'func(i32): i32'")>]
    [<InlineData("struct Crate[const N: usize] { V: i32; } func Take(value: Crate[4]): i32 { return 1; } func Probe(): i32 { return Take(Crate[3] { V: 1 }); }",
                 "SEM019",
                 "argument 1 to 'Take' has the wrong type: expected 'Crate[4]', found 'Crate[3]'")>]
    [<InlineData("struct Crate[const N: usize] { V: i32; } func Take(value: Crate[4]): i32 { return 1; } func Probe[const N: usize](): i32 { return Take(Crate[(N + 1) * 2] { V: 1 }); }",
                 "SEM019",
                 "argument 1 to 'Take' has the wrong type: expected 'Crate[4]', found 'Crate[(N + 1) * 2]'")>]
    [<InlineData("enum Problem { Bad } func Fallible(): i32 fails Problem { return 1; } func Probe(): i32 { let value = Fallible() catch { _ => true, }; return 1; }",
                 "SEM130",
                 "catch handler has the wrong success type: expected 'i32', found 'bool'")>]
    [<InlineData("enum Mode { A, B } func Probe(mode: Mode, typed: i32, count: usize): i32 { let value = match mode { .A => typed, .B => count, }; return 1; }",
                 "SEM064",
                 "arm result has the wrong type: expected 'i32', found 'usize'")>]
    member _.``type mismatch diagnostics name the expected and found types``
        (declarations: string, id: string, message: string)
        =
        match
            $"module Main; {declarations} export func Main(): i32 {{ return 0; }}"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())
        with
        | Error diagnostics ->
            Assert.Equal<(string * string) list>(
                [ id, message ],
                diagnostics |> List.map (fun diagnostic -> diagnostic.Id, diagnostic.Message)
            )
        | Ok _ -> Assert.Fail "expected a type mismatch"

    // A rejected binding still claims its name and a statement that failed to bind
    // leaves the observed flow partial, so each program reports exactly its root
    // causes: no unknown-value, missing-return or duplicated follow-up diagnostics.
    // Independent errors (a checked use of a Copy annotation, an out-of-scope name,
    // a closure's own missing return, a genuine missing return) remain reported.
    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("func Half(value: i64): i64 { return value / 2; } export func Main(): i32 { let small: i32 = 40; let result: i32 = Half(small); return result; }",
                 "SEM019 argument 1 to 'Half' has the wrong type: expected 'i64', found 'i32'",
                 "")>]
    [<InlineData("@move_only struct Token { Id: i32; } func Consume(take token: Token): i32 { return token.Id; } export func Main(): i32 { let token = Token { Id: 42 }; let first = Consume(take token); let second = Consume(take token); return first + second; }",
                 "SEM117 binding 'token' was retired",
                 "")>]
    [<InlineData("export func Main(): i32 { let x = Missing(); let y = x + 1; return y; }",
                 "SEM017 unknown function 'Missing'",
                 "")>]
    [<InlineData("struct Pair { Left: i32; } export func Main(): i32 { let pair = Pair { Left: 1 }; let value = pair.Right; var copy = value; copy = copy + 1; return copy; }",
                 "SEM039 type has no field 'Right'",
                 "")>]
    [<InlineData("struct Cell { Value: i32; func Get(self): i32 { return self.Value; } } func Twice(change value: i32) { value = value * 2; } export func Main(): i32 { let cell = MakeCell(); var n = cell.Get(); Twice(change n); cell.Value = 3; return n + cell.Value; }",
                 "SEM017 unknown function 'MakeCell'",
                 "")>]
    [<InlineData("export func Main(): i32 { let (left, right) = Missing(); let sum = left + right; return sum; }",
                 "SEM017 unknown function 'Missing'",
                 "")>]
    [<InlineData("export func Main(): i32 { let checked: i32 = Missing(); let flag: bool = checked; return checked; }",
                 "SEM017 unknown function 'Missing'",
                 "SEM022 binding 'flag' initializer has the wrong type: expected 'bool', found 'i32'")>]
    [<InlineData("export func Main(): i32 { if true { let hidden = Missing(); } return hidden; }",
                 "SEM017 unknown function 'Missing'",
                 "SEM015 unknown value 'hidden'")>]
    [<InlineData("export func Main(): i32 { let claimed = Missing(); if true { let claimed = 1; } return claimed; }",
                 "SEM017 unknown function 'Missing'",
                 "SEM011 duplicate local binding 'claimed'")>]
    [<InlineData("func Apply(action: func(i32): i32, value: i32): i32 { return action(value); } export func Main(): i32 { let bad = Missing(); let m = Apply(|k| { let z = k; }, 1); return m + bad; }",
                 "SEM017 unknown function 'Missing'",
                 "SEM030 function 'callable' may not return a value")>]
    [<InlineData("export func Main(): i32 { let value = 1; }", "SEM030 function 'Main' may not return a value", "")>]
    // A rejected initializer that cannot leave the function keeps the genuine missing
    // return; an unknown callee might return Never, so it owns the missing return.
    [<InlineData("export func Main(): i32 { let x: i32 = true; }",
                 "SEM022 binding 'x' initializer has the wrong type: expected 'i32', found 'bool'",
                 "SEM030 function 'Main' may not return a value")>]
    [<InlineData("export func Main(): i32 { var y: i32 = 0; y = true; }",
                 "SEM025 assignment to 'y' has the wrong type: expected 'i32', found 'bool'",
                 "SEM030 function 'Main' may not return a value")>]
    [<InlineData("export func Main(): i32 { let x: i32 = Missing(); }", "SEM017 unknown function 'Missing'", "")>]
    [<InlineData("export func Main(): i32 { if true { return Missing(); } else { return 1; } }",
                 "SEM017 unknown function 'Missing'",
                 "")>]
    // A defer action dropped by its own failure is not an empty defer.
    [<InlineData("export func Main(): i32 { var x = Missing(); defer { x = 0; } return 1; }",
                 "SEM017 unknown function 'Missing'",
                 "")>]
    [<InlineData("export func Main(): i32 { var x: i32 = 1; defer { x = true; } return 1; }",
                 "SEM025 assignment to 'x' has the wrong type: expected 'i32', found 'bool'",
                 "")>]
    [<InlineData("func Work() { defer { let y: i32 = true; return; } } export func Main(): i32 { Work(); return 1; }",
                 "SEM022 binding 'y' initializer has the wrong type: expected 'i32', found 'bool'",
                 "SEM154 defer requires a non-empty synchronous action without return, break, or continue")>]
    member _.``rejected statements report only their root diagnostics``(source: string, first: string, second: string) =
        let expected =
            [ first; second ] |> List.filter (String.IsNullOrEmpty >> not) |> List.sort

        match
            $"module Main; {source}"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())
        with
        | Error diagnostics ->
            Assert.Equal<string list>(
                expected,
                diagnostics
                |> List.map (fun diagnostic -> $"{diagnostic.Id} {diagnostic.Message}")
                |> List.sort
            )
        | Ok _ -> Assert.Fail "expected binding diagnostics"
