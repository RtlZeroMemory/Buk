// What this file is:
// Focused tests of relation-contract production on MIR (decision BA6, the P0-P8 schedule,
// S1a: relations; access summaries stay the binder's until S1b).
// What it does:
// Checks that a recursive component converges from the bottom state, that an exhausted
// pass budget gives the conservative ceiling as an Explicit contract, that re-verification
// rejects a forged Verified contract, that an application reads its template's substituted
// contract, that a conformance member adopts its slot's contract, that an element store
// retains, that HIR holds no inferred relations, and that projection accepts only a
// contract table covering exactly the verified bodies (BKI225), and that the component
// search orders a deep chain without recursion.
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
            Assert.Equal(Verified, contract.State)
            // Both terminating paths' sources, from both members, through the cycle.
            Assert.Equal<Set<BoundaryRoot>>(Set.ofList [ ParameterRoot 0; ParameterRoot 1 ], borrowedSources contract)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``a self-recursive path adds nothing to the least fixed point``() =
        let walk =
            contractOf
                "Walk"
                "module Main; func Walk(items: [u8; 8], other: [u8; 8], n: i32): Span[u8] { if n <= 0 { return items.AsSpan(); } return Walk(items, other, n - 1); } export func Main(): i32 { return 42; }"

        Assert.Equal(Verified, walk.State)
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
        Assert.Equal(Explicit, (Pipeline.contracts generic).Functions[functionId hir "Pick"].State)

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
        Assert.Equal(Verified, member'.State)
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
    member _.``HIR holds no inferred relation contract``() =
        let _, hir =
            verified
                "module Main; view struct TestView { Value: i32; } func Identity(value: TestView): TestView { return value; } export func Main(): i32 { return 42; }"

        let identity =
            (Hir.value hir).Bodies |> List.find (fun body -> body.Name = "Identity")

        Assert.Empty(RelationDescriptor.relations identity.Relations)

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
                            State = Unavailable }
                        table.Functions }

        rejected
            { table with
                Functions =
                    Map.add
                        keep
                        { table.Functions[keep] with
                            Relations = RelationDescriptor.independent }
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
