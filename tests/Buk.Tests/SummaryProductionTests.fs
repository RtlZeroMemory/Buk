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
// Why and how:
// Each test binds a small module, verifies HIR, lowers it (the scheduler runs in
// MirAdmission.lower) and reads the admitted contract table, or forges one input.
namespace Buk.Tests

open Xunit
open Buk.Base
open Buk.Semantics
open Buk.Mir
open Buk.Compiler

[<Trait("Slice", "borrow")>]
type SummaryProductionTests() =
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

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``an exhausted pass budget gives the conservative ceiling as an Explicit contract``() =
        let builtins, hir = verified pickOther
        let pick = functionId hir "Pick"

        let produced =
            MirLowering.lower builtins hir
            |> MirSummaryScheduler.produceWithBudget (fun _ _ -> 0) builtins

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
            (MirSummaryScheduler.produce builtins (MirLowering.lower builtins hir)).States[pick].RelationState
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
        let produced = MirSummaryScheduler.produce builtins (MirLowering.lower builtins hir)
        Assert.Equal(Verified, produced.States[step].AccessState)

        MirSummaryScheduler.verifyVerified builtins produced.States produced.Body
        |> Helpers.get

        // Narrower (nothing), wider (all of self) and another field: none is the body's.
        for accesses in
            [ []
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

            match MirSummaryScheduler.verifyVerified builtins produced.States forged with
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

        let ordered = MirSummaryScheduler.components nodes chain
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
            MirSummaryScheduler.components [ id 0; id 1; id 2; id 3 ] mutual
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
