// What this file is:
// RangeTests owns CORE-RANGE-001 value, iteration and cardinality checks.
// What it does:
// Binds authenticated Kernel-shaped Range types, then lowers and verifies
// HIR/MIR for construction, queries, Iter/Next and direct `for`.
// Why and how:
// bindKernelFixture authenticates Range without a host linker. Native
// execution remains a separate Native-category cell for machines with lld-link.
namespace Buk.Tests

open System.IO
open System.Diagnostics
open System.Text
open Buk.Base
open Buk.Compiler
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Xunit

[<Trait("Slice", "syntax")>]
type RangeTests() =

    let kernelPrelude =
        """
export union Option[T] { None, Some(T) }
export union Never {}
export struct Range[T] { Start: T; End: T; }
export struct RangeInclusive[T] { Start: T; Last: T; }
export struct RangeIter[T]
{
    NextValue: T;
    Stop: T;
    Step: usize;
    Ascending: bool;
    Exhausted: bool;
}
"""

    let bind source =
        Helpers.bindKernelFixture (Helpers.semanticContext ()) $"module Main;{kernelPrelude}{source}"

    let kernelText source =
        $"module Main;{kernelPrelude}{source}".Replace("module Main;", "module Std.Kernel;")

    let recordedZeros source =
        let program = bind source |> Helpers.get
        kernelText source, program.Module.UsizeRangeStartZeros

    let codegenReady source =
        let program = bind source |> Helpers.get
        let builtins = Helpers.builtins program.Module.Context

        Hir.lower program
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> Pipeline.instantiate
        |> Result.bind Pipeline.specialize
        |> Result.bind Pipeline.primitive
        |> Result.bind Pipeline.codegenReady
        |> Helpers.get

    let verified source =
        codegenReady source |> ignore
        bind source |> Helpers.get

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``half-open i32 range binds Iter Next and direct for``() =
        verified
            """
func Run(): i32 {
    var total: i32 = 0;
    for value in 0..5 {
        total = total + value;
    }
    return total;
}
export func Main(): i32 {
    return Run();
}
"""
        |> ignore

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``empty reversed range IsEmpty and reusable Iter verify``() =
        verified
            """
func Run(): i32 {
    let values = 5..2;
    var total: i32 = 0;
    for value in values {
        total = total + value;
    }
    for value in values {
        total = total + value;
    }
    if values.IsEmpty() {
        return 42;
    }
    return total;
}
export func Main(): i32 {
    return Run();
}
"""
        |> ignore

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``inclusive Contains TryLength and independent iterators verify``() =
        verified
            """
func LengthIsThree(range: RangeInclusive[i32]): bool {
    let expected: usize = 3;
    return match range.TryLength() {
        .None => false,
        .Some(count) => count == expected,
    };
}
func Run(): i32 {
    let values = 1..=3;
    var first: i32 = 0;
    var second: i32 = 0;
    var left = values.Iter();
    var right = values.Iter();
    first = match left.Next() {
        .None => 0,
        .Some(value) => value,
    };
    second = match right.Next() {
        .None => 0,
        .Some(value) => value,
    };
    if not values.Contains(2) {
        return 0;
    }
    if not LengthIsThree(values) {
        return 1;
    }
    if first == 1 {
        if second == 1 {
            return 42;
        }
    }
    return first + second;
}
export func Main(): i32 {
    return Run();
}
"""
        |> ignore

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``delayed integer range endpoint infers usize from the other side``() =
        verified
            """
func Probe(width: usize): i32 {
    let values = 0..width;
    if values.IsEmpty() {
        return 0;
    }
    return 1;
}
export func Main(): i32 {
    return Probe(1);
}
"""
        |> ignore

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``mismatched range endpoints are rejected``() =
        match
            bind
                """
func Probe(start: i32, width: usize): i32 {
    let values = start..width;
    return 0;
}
export func Main(): i32 {
    return Probe(0, 1);
}
"""
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM345")
        | Ok _ -> failwith "expected SEM345 diagnostic"

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``half-open slice of a fixed array binds a shared span``() =
        verified
            """
const Capacity: usize = 4;
func Run(): i32 {
    var values: [i32; Capacity] = [1, 2, 3, 4];
    let sliced = values[1..3];
    let expected: usize = 2;
    if sliced.Count() != expected {
        return 1;
    }
    return 42;
}
export func Main(): i32 {
    return Run();
}
"""
        |> ignore

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``open slices omit bounds without introducing range types``() =
        verified
            """
const Capacity: usize = 4;
func Run(): i32 {
    var values: [i32; Capacity] = [1, 2, 3, 4];
    let prefix = values[..2];
    let suffix = values[2..];
    let all = values[..];
    let two: usize = 2;
    let four: usize = 4;
    if prefix.Count() != two {
        return 1;
    }
    if suffix.Count() != two {
        return 2;
    }
    if all.Count() != four {
        return 3;
    }
    return 42;
}
export func Main(): i32 {
    return Run();
}
"""
        |> ignore

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``inclusive slicing is rejected``() =
        match
            bind
                """
const Capacity: usize = 4;
func Run(): i32 {
    var values: [i32; Capacity] = [1, 2, 3, 4];
    let sliced = values[1..=3];
    return 0;
}
export func Main(): i32 {
    return Run();
}
"""
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM346")
        | Ok _ -> failwith "expected SEM346 diagnostic"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``usize range Start zero is recorded for structural numeric policy``() =
        let program =
            bind
                """
func Probe(width: usize): i32 {
    let values = 0..width;
    return 1;
}
export func Main(): i32 {
    return Probe(1);
}
"""
            |> Helpers.get

        Assert.NotEmpty program.Module.UsizeRangeStartZeros

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``inclusive usize Start zero is recorded``() =
        let source =
            """
func Probe(last: usize): i32 {
    let values = 0..=last;
    return 1;
}
export func Main(): i32 {
    return Probe(1);
}
"""

        let text, zeros = recordedZeros source

        let recorded =
            zeros |> List.map (fun range -> text.Substring(range.Start, range.Length))

        Assert.Equal<string list>([ "0" ], recorded)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``product RangeInclusive usize Start zero is recorded``() =
        let source =
            """
func Probe(width: usize): i32 {
    let values = RangeInclusive[usize] { Start: 0, Last: width };
    return 1;
}
export func Main(): i32 {
    return Probe(1);
}
"""

        let text, zeros = recordedZeros source

        let recorded =
            zeros |> List.map (fun range -> text.Substring(range.Start, range.Length))

        Assert.Equal<string list>([ "0" ], recorded)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``open slices do not record a synthetic Start zero``() =
        let _, zeros =
            recordedZeros
                """
const Capacity: usize = 4;
func Probe(count: usize): usize {
    var values: [i32; Capacity] = [1, 2, 3, 4];
    return values[..count].Count();
}
export func Main(): i32 {
    return 0;
}
"""

        Assert.Empty zeros

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``product usize Range End zero is not a Start exemption``() =
        let _, zeros =
            recordedZeros
                """
func Probe(width: usize): i32 {
    let values = Range[usize] { Start: width, End: 0 };
    return 1;
}
export func Main(): i32 {
    return Probe(1);
}
"""

        Assert.Empty zeros

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``StepBy zero stride is not a usize range Start exemption``() =
        let _, zeros =
            recordedZeros
                """
func Probe(width: usize): i32 {
    var items = (1..width).StepBy(0);
    return 1;
}
export func Main(): i32 {
    return Probe(1);
}
"""

        Assert.Empty zeros

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``i32 range Start zero is not a usize structural exemption``() =
        let program =
            bind
                """
func Probe(): i32 {
    let values = 0..5;
    if values.IsEmpty() {
        return 0;
    }
    return 1;
}
export func Main(): i32 {
    return Probe();
}
"""
            |> Helpers.get

        Assert.Empty program.Module.UsizeRangeStartZeros

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``StepBy and Rev compose on a finite range iterator``() =
        verified
            """
func Run(): i32 {
    var total: i32 = 0;
    var items = (0..6).StepBy(2).Rev();
    total = match items.Next() {
        .None => 0,
        .Some(value) => value,
    };
    return total;
}
export func Main(): i32 {
    return Run();
}
"""
        |> ignore

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``direct for consumes composed range iterators``() =
        verified
            """
func Run(): i32 {
    var total: i32 = 0;
    for value in (0..6).Rev() {
        total = total + value;
    }
    for value in (0..6).StepBy(2) {
        total = total + value;
    }
    for value in (0..6).Iter().StepBy(2) {
        total = total + value;
    }
    return total;
}
export func Main(): i32 {
    return Run();
}
"""
        |> ignore

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``named range values retain composed iterator classification``() =
        verified
            """
struct Holder {
    Values: Range[i32];
}
func MakeRange(): Range[i32] {
    return 0..6;
}
func Run(): i32 {
    var total: i32 = 0;
    let values = 0..6;
    for value in values.Rev() {
        total = total + value;
    }
    for value in values.StepBy(2) {
        total = total + value;
    }
    let iterator = values.Iter();
    for value in iterator.Rev() {
        total = total + value;
    }
    for value in iterator.StepBy(2) {
        total = total + value;
    }
    let holder = Holder { Values: 0..6 };
    for value in holder.Values.StepBy(2) {
        total = total + value;
    }
    for value in MakeRange().StepBy(2) {
        total = total + value;
    }
    return total;
}
export func Main(): i32 {
    return Run();
}
"""
        |> ignore

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``non-range Rev is not a range iterator source``() =
        match
            bind
                """
struct Lookalike {
    func Rev(self): i32 {
        return 1;
    }
}
func Run(): i32 {
    let value = Lookalike {};
    for item in value.Rev() {
        item;
    }
    return 42;
}
export func Main(): i32 {
    return Run();
}
"""
        with
        | Error _ -> ()
        | Ok _ -> failwith "non-range Rev was admitted as a range iterator"

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR rejects forged RangeIter products``() =
        let program =
            bind
                """
func Run(): i32 {
    var items = (0..5).Iter();
    return 42;
}
export func Main(): i32 {
    return Run();
}
"""
            |> Helpers.get

        let builtins = Helpers.builtins program.Module.Context
        let hir = Hir.lower program
        let mutable changed = 0

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirLocalDeclaration(local, mutable', value, origin) ->
                                        match value.Kind with
                                        | HirUnary(HirRangeIter, _) ->
                                            changed <- changed + 1

                                            HirLocalDeclaration(
                                                local,
                                                mutable',
                                                { value with
                                                    Kind = HirProduct(value.Type, []) },
                                                origin
                                            )
                                        | _ -> HirLocalDeclaration(local, mutable', value, origin)
                                    | statement -> statement) }) }

        Assert.Equal(1, changed)

        match Hir.verify builtins forged with
        | Error problem -> Assert.Contains("HIR009", problem)
        | Ok _ -> failwith "HIR admitted a forged RangeIter product"

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR rejects forged RangeIter products``() =
        let program =
            bind
                """
func Run(): i32 {
    var items = (0..5).Iter();
    return 42;
}
export func Main(): i32 {
    return Run();
}
"""
            |> Helpers.get

        let builtins = Helpers.builtins program.Module.Context

        let ready =
            Hir.lower program
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get

        let mutable changed = 0

        let rewriteValue (value: MirValue) : MirValue =
            match value.Kind with
            | MirValueKind.MirUnary(MirUnaryOperator.MirRangeIter, _) ->
                changed <- changed + 1

                { value with
                    Kind = MirValueKind.MirProduct(value.Type, []) }
            | _ -> value

        let forge (program: UncheckedMir) : UncheckedMir =
            { program with
                Functions =
                    program.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | MirStoreLocal(local, value) ->
                                                    MirStoreLocal(local, rewriteValue value)
                                                | MirEvaluate value -> MirEvaluate(rewriteValue value)
                                                | instruction -> instruction) }) }) }

        match Pipeline.tryAdmitCodegenReadyUnchecked forge ready with
        | Error problem ->
            Assert.Equal(1, changed)
            Assert.Contains("MIR017", problem)
        | Ok _ -> failwith "MIR admitted a forged RangeIter product"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``range syntax requires authenticated Kernel Range types``() =
        match
            Helpers.bind
                """
module Main;
struct Range[T] { Start: T; End: T; }
func Run(): i32 {
    let values = 0..5;
    return 0;
}
export func Main(): i32 {
    return Run();
}
"""
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM206")
        | Ok _ -> failwith "expected SEM206 diagnostic"

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``admitted integer endpoint families bind``() =
        verified
            """
func ProbeU8(first: u8, last: u8): bool {
    return (first..=last).Contains(first);
}
func ProbeU16(first: u16, last: u16): bool {
    return (first..last).IsEmpty();
}
func ProbeU32(first: u32, last: u32): bool {
    return (first..=last).Contains(last);
}
func ProbeI64(first: i64, last: i64): bool {
    return (first..last).IsEmpty();
}
func ProbeUSize(width: usize): bool {
    return (0..width).IsEmpty();
}
export func Main(): i32 {
    return 42;
}
"""
        |> ignore

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``immutable range iterator Next is rejected``() =
        match
            bind
                """
func Run(): i32 {
    let items = (0..3).Iter();
    return match items.Next() {
        .None => 0,
        .Some(value) => value,
    };
}
export func Main(): i32 {
    return Run();
}
"""
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | Ok _ -> failwith "expected SEM202 diagnostic"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``slice of a non-contiguous value is rejected``() =
        match
            bind
                """
func Probe(value: i32): i32 {
    let sliced = value[0..1];
    return 0;
}
export func Main(): i32 {
    return Probe(1);
}
"""
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM347")
        | Ok _ -> failwith "expected SEM347 diagnostic"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``exclusive slice of a shared span is rejected``() =
        match
            bind
                """
func Probe(values: Span[i32]): usize {
    return (change values)[0..1].Count();
}
export func Main(): i32 {
    return 0;
}
"""
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM346")
        | Ok _ -> failwith "expected SEM346 diagnostic"

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``span parameter slices and exclusive array slices verify``() =
        verified
            """
const Capacity: usize = 4;
func Shared(values: Span[i32]): usize {
    return values[1..3].Count();
}
func Exclusive(): usize {
    var values: [i32; Capacity] = [1, 2, 3, 4];
    let sliced = (change values)[1..3];
    return sliced.Count();
}
export func Main(): i32 {
    return 42;
}
"""
        |> ignore

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``mutating a fixed array while a shared slice is live is rejected``() =
        let source =
            """
const Capacity: usize = 4;
func Run(): i32 {
    var values: [i32; Capacity] = [1, 2, 3, 4];
    let sliced = values[1..3];
    values[0] = 9;
    let expected: usize = 2;
    if sliced.Count() != expected {
        return 1;
    }
    return 42;
}
export func Main(): i32 {
    return Run();
}
"""

        let program = bind source |> Helpers.get
        let builtins = Helpers.builtins program.Module.Context

        match Hir.lower program |> Hir.verify builtins with
        | Error message ->
            Assert.True(
                message.Contains("HIR027", System.StringComparison.Ordinal)
                || message.Contains("HIR", System.StringComparison.Ordinal),
                message
            )
        | Ok hir ->
            match hir |> Pipeline.lower builtins |> Pipeline.instantiate with
            | Error message ->
                Assert.True(
                    message.Contains("MIR", System.StringComparison.Ordinal)
                    || message.Contains("borrow", System.StringComparison.OrdinalIgnoreCase),
                    message
                )
            | Ok _ -> failwith "live shared slice allowed later owner mutation"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``usize range End zero is not a Start exemption``() =
        let program =
            bind
                """
func Probe(width: usize): i32 {
    let values = width..0;
    return 1;
}
export func Main(): i32 {
    return Probe(1);
}
"""
            |> Helpers.get

        Assert.Empty program.Module.UsizeRangeStartZeros

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``product usize Range Start zero is recorded``() =
        let program =
            bind
                """
func Probe(width: usize): i32 {
    let values = Range[usize] { Start: 0, End: width };
    return 1;
}
export func Main(): i32 {
    return Probe(1);
}
"""
            |> Helpers.get

        Assert.NotEmpty program.Module.UsizeRangeStartZeros

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``slice Start zero is recorded as a usize range Start``() =
        let program =
            bind
                """
const Capacity: usize = 4;
func Probe(count: usize): usize {
    var values: [i32; Capacity] = [1, 2, 3, 4];
    return values[0..count].Count();
}
export func Main(): i32 {
    return 0;
}
"""
            |> Helpers.get

        Assert.NotEmpty program.Module.UsizeRangeStartZeros

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``Rev then StepBy is a distinct composition from StepBy then Rev``() =
        verified
            """
func Run(): i32 {
    var left = (0..6).Rev().StepBy(2);
    var right = (0..6).StepBy(2).Rev();
    let first = match left.Next() {
        .None => 0,
        .Some(value) => value,
    };
    let second = match right.Next() {
        .None => 0,
        .Some(value) => value,
    };
    if first == 5 {
        if second == 4 {
            return 42;
        }
    }
    return first + second;
}
export func Main(): i32 {
    return Run();
}
"""
        |> ignore

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``contiguous collection owners share the slice conversion``() =
        verified
            """
func FromList(values: List[i32]): usize {
    return values[1..].Count();
}
func FromOwned(values: OwnedArray[i32]): usize {
    return values[..2].Count();
}
func FromSmall(values: SmallList[i32, 4]): usize {
    return values[..].Count();
}
export func Main(): i32 {
    return 42;
}
"""
        |> ignore

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``boolean range endpoints are rejected``() =
        match
            bind
                """
func Probe(): i32 {
    let values = true..false;
    return 0;
}
export func Main(): i32 {
    return Probe();
}
"""
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM345")
        | Ok _ -> failwith "expected SEM345 diagnostic"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``contextual usize Range argument records Start zero``() =
        let program =
            bind
                """
func Take(values: Range[usize]): bool {
    return values.IsEmpty();
}
func Run(): i32 {
    if Take(0..5) {
        return 0;
    }
    return 1;
}
export func Main(): i32 {
    return Run();
}
"""
            |> Helpers.get

        Assert.NotEmpty program.Module.UsizeRangeStartZeros

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``ordinary index zero is not a usize range Start exemption``() =
        let program =
            bind
                """
const Capacity: usize = 4;
func Run(): i32 {
    var values: [i32; Capacity] = [1, 2, 3, 4];
    return values[0];
}
export func Main(): i32 {
    return Run();
}
"""
            |> Helpers.get

        Assert.Empty program.Module.UsizeRangeStartZeros

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``zero StepBy is a checked Panic terminator``() =
        let ready =
            codegenReady
                """
func Run(): i32 {
    var items = (0..5).StepBy(0);
    return match items.Next() {
        .None => 0,
        .Some(value) => value,
    };
}
export func Main(): i32 {
    return Run();
}
"""

        let mir = Pipeline.value ready

        let panic =
            mir.Functions
            |> List.tryPick (fun function' ->
                function'.Blocks
                |> List.tryPick (fun block ->
                    match block.Terminator with
                    | Some(MirCheckedBinary(_, MirRangeIterStepBy, _, _, _, panic)) -> Some panic
                    | _ -> None))

        match panic with
        | None -> failwith "StepBy(0) did not lower to a checked terminator"
        | Some panic ->
            Assert.Contains(
                mir.Functions
                |> List.collect (fun function' -> function'.Blocks)
                |> List.map (fun block -> block.Id, block.Terminator),
                fun (blockId, terminator) -> blockId = panic && terminator = Some MirPanic
            )

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``lawful reuse after a shared slice loan ends verifies``() =
        verified
            """
const Capacity: usize = 4;
func Run(): i32 {
    var values: [i32; Capacity] = [1, 2, 3, 4];
    {
        let sliced = values[1..3];
        let expected: usize = 2;
        if sliced.Count() != expected {
            return 1;
        }
    }
    values[0] = 9;
    return values[0];
}
export func Main(): i32 {
    return Run();
}
"""
        |> ignore

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``exclusive MutableSpan slices verify``() =
        verified
            """
func Exclusive(values: MutableSpan[i32]): usize {
    return (change values)[1..3].Count();
}
export func Main(): i32 {
    return 42;
}
"""
        |> ignore

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``huge i64 interval can be sampled through Next without a length``() =
        verified
            """
func Probe(last: i64): i64 {
    var items = (0..last).Iter();
    return match items.Next() {
        .None => 0,
        .Some(value) => value,
    };
}
export func Main(): i32 {
    return 42;
}
"""
        |> ignore

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR")>]
    member _.``forged range Contains on ordinary integers is rejected at HIR``() =
        let program =
            bind
                """
func Run(): i32 {
    return 1 + 2;
}
export func Main(): i32 {
    return Run();
}
"""
            |> Helpers.get

        let builtins = Helpers.builtins program.Module.Context
        let hir = Hir.lower program
        Hir.verify builtins hir |> Helpers.get |> ignore

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirReturn(local, value, origin) ->
                                        let rec rewrite (expression: HirExpression) =
                                            match expression.Kind with
                                            | HirBinary(left, HirAdd, right) ->
                                                { expression with
                                                    Kind = HirBinary(rewrite left, HirRangeContains, rewrite right) }
                                            | HirBinary(left, operator, right) ->
                                                { expression with
                                                    Kind = HirBinary(rewrite left, operator, rewrite right) }
                                            | _ -> expression

                                        HirReturn(local, rewrite value, origin)
                                    | statement -> statement) }) }

        match Hir.verify builtins forged with
        | Error message -> Assert.Contains("HIR080", message)
        | Ok _ -> failwith "forged range Contains reached verified HIR"

    [<Fact; Trait("Category", "MIR")>]
    member _.``forged range Contains on ordinary integers is rejected at MIR``() =
        let program =
            bind
                """
func Run(): i32 {
    if 1 == 2 {
        return 0;
    }
    return 1;
}
export func Main(): i32 {
    return Run();
}
"""
            |> Helpers.get

        let builtins = Helpers.builtins program.Module.Context

        let generic =
            Hir.lower program
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let rec rewriteValue (value: MirValue) =
            match value.Kind with
            | MirBinary(left, MirEqual, right) ->
                { value with
                    Kind = MirBinary(rewriteValue left, MirRangeContains, rewriteValue right) }
            | MirBinary(left, operation, right) ->
                { value with
                    Kind = MirBinary(rewriteValue left, operation, rewriteValue right) }
            | MirUnary(operation, operand) ->
                { value with
                    Kind = MirUnary(operation, rewriteValue operand) }
            | _ -> value

        let rewriteInstruction =
            function
            | MirStoreLocal(local, value) -> MirStoreLocal(local, rewriteValue value)
            | MirSnapshotLocal(local, value) -> MirSnapshotLocal(local, rewriteValue value)
            | MirEvaluate value -> MirEvaluate(rewriteValue value)
            | instruction -> instruction

        let rewriteTerminator =
            function
            | Some(MirReturn value) -> Some(MirReturn(rewriteValue value))
            | Some(MirBranch(value, first, second)) -> Some(MirBranch(rewriteValue value, first, second))
            | terminator -> terminator

        match
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Functions =
                            body.Functions
                            |> List.map (fun function' ->
                                { function' with
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions = block.Instructions |> List.map rewriteInstruction
                                                Terminator = rewriteTerminator block.Terminator }) }) })
                generic
        with
        | Error message -> Assert.Contains("MIR080", message)
        | Ok _ -> failwith "forged range Contains reached verified MIR"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``Take cannot precede StepBy Panic``() =
        match
            bind
                """
@must_drop struct Resource {
    Value: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; }
}
func Probe(take value: Resource, items: RangeIter[i32]): i32 {
    value.Close();
    return 0;
}
export func Main(): i32 {
    use resource = Resource { Value: 1 };
    return Probe(take resource, (0..1).StepBy(0));
}
"""
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM173")
        | Ok _ -> failwith "StepBy Panic did not block a prior Take"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``Take after a non-zero StepBy is admitted``() =
        bind
            """
@must_drop struct Resource {
    Value: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; }
}
func Probe(items: RangeIter[i32], take value: Resource): i32 {
    value.Close();
    return 0;
}
export func Main(): i32 {
    use resource = Resource { Value: 1 };
    return Probe((0..1).StepBy(1), take resource);
}
"""
        |> Helpers.get
        |> ignore

    [<Fact; Trait("Category", "HIR")>]
    member _.``MustDrop Take cannot survive StepBy Panic``() =
        let program =
            bind
                """
@must_drop struct Guard {
    Value: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; }
}
func Run(take guard: Guard): i32 {
    let ignored = (0..5).StepBy(0);
    ignored;
    guard.Close();
    return 0;
}
export func Main(): i32 {
    return 42;
}
"""
            |> Helpers.get

        let builtins = Helpers.builtins program.Module.Context

        match Hir.lower program |> Hir.verify builtins with
        | Error message -> Assert.Contains("HIR046 MustDrop owner escapes a Panic edge", message)
        | Ok _ -> failwith "MustDrop Take parameter survived StepBy Panic"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``lookalike Start field does not steer range endpoint inference``() =
        match
            bind
                """
struct Crate { Start: u32; End: u32; }
func Probe(width: usize): Crate {
    return 0..width;
}
export func Main(): i32 {
    return 42;
}
"""
        with
        | Error diagnostics ->
            Assert.Contains(
                diagnostics,
                fun diagnostic ->
                    diagnostic.Id = "SEM019"
                    || diagnostic.Id = "SEM026"
                    || diagnostic.Id = "SEM345"
                    || diagnostic.Id = "SEM206"
            )
        | Ok _ -> failwith "lookalike Start inferred a range payload"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``RangeIter product construction is not source-admitted``() =
        match
            bind
                """
func Run(): i32 {
    var items = RangeIter[i32] {
        NextValue: 0,
        Stop: 5,
        Step: 0,
        Ascending: true,
        Exhausted: false
    };
    return 0;
}
export func Main(): i32 {
    return Run();
}
"""
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM206")
        | Ok _ -> failwith "source-constructed RangeIter was admitted"

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``empty reversed StepBy zero is still a checked Panic terminator``() =
        let ready =
            codegenReady
                """
func Run(): i32 {
    var items = (5..2).StepBy(0);
    return 0;
}
export func Main(): i32 {
    return Run();
}
"""

        let mir = Pipeline.value ready

        let panic =
            mir.Functions
            |> List.tryPick (fun function' ->
                function'.Blocks
                |> List.tryPick (fun block ->
                    match block.Terminator with
                    | Some(MirCheckedBinary(_, MirRangeIterStepBy, _, _, _, panic)) -> Some panic
                    | _ -> None))

        match panic with
        | None -> failwith "empty reversed StepBy(0) did not lower to a checked terminator"
        | Some panic ->
            Assert.Contains(
                mir.Functions
                |> List.collect (fun function' -> function'.Blocks)
                |> List.map (fun block -> block.Id, block.Terminator),
                fun (blockId, terminator) -> blockId = panic && terminator = Some MirPanic
            )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``RangeIter cursor fields are not source-assignable``() =
        match
            bind
                """
func Run(): i32 {
    var items = (0..5).Iter();
    items.Step = 0;
    return match items.Next() {
        .None => 0,
        .Some(value) => value,
    };
}
export func Main(): i32 {
    return Run();
}
"""
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM206")
        | Ok _ -> failwith "RangeIter field assignment was admitted"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``nested RangeIter cursor fields are not source-assignable``() =
        match
            bind
                """
struct Wrap { Items: RangeIter[i32]; }
func Run(): i32 {
    var items = (0..5).Iter();
    var wrap = Wrap { Items: items };
    wrap.Items.Step = 0;
    return 0;
}
export func Main(): i32 {
    return Run();
}
"""
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM206")
        | Ok _ -> failwith "nested RangeIter field assignment was admitted"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``RangeIter Next requires a mutable local iterator``() =
        match
            bind
                """
struct Wrap { Items: RangeIter[i32]; }
func Run(): i32 {
    var items = (0..5).Iter();
    var wrap = Wrap { Items: items };
    return match wrap.Items.Next() {
        .None => 0,
        .Some(value) => value,
    };
}
export func Main(): i32 {
    return Run();
}
"""
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | Ok _ -> failwith "RangeIter field Next was admitted"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``Change of a RangeIter cursor field is not source-admitted``() =
        match
            bind
                """
func Set(change step: usize) {
    step = 0;
}
func Run(): i32 {
    var items = (0..5).Iter();
    Set(change items.Step);
    return match items.Next() {
        .None => 0,
        .Some(value) => value,
    };
}
export func Main(): i32 {
    return Run();
}
"""
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM206")
        | Ok _ -> failwith "Change of RangeIter Step was admitted"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``indexed RangeIter cursor fields are not source-assignable``() =
        match
            bind
                """
func Run(): i32 {
    var slots: [RangeIter[i32]; 1] = [(0..5).Iter()];
    slots[0].Step = 0;
    return 0;
}
export func Main(): i32 {
    return Run();
}
"""
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM206")
        | Ok _ -> failwith "indexed RangeIter field assignment was admitted"

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``reversed slice bounds lower to a checked Panic terminator``() =
        let ready =
            codegenReady
                """
const Capacity: usize = 4;
func Run(): i32 {
    var values: [i32; Capacity] = [1, 2, 3, 4];
    let sliced = values[3..1];
    sliced;
    return 0;
}
export func Main(): i32 {
    return Run();
}
"""

        let mir = Pipeline.value ready

        let panic =
            mir.Functions
            |> List.tryPick (fun function' ->
                function'.Blocks
                |> List.tryPick (fun block ->
                    match block.Terminator with
                    | Some(MirCheckedBinary(_, (MirSpanSlice | MirMutableSpanSlice), _, _, _, panic)) -> Some panic
                    | _ -> None))

        match panic with
        | None -> failwith "reversed slice did not lower to a checked terminator"
        | Some panic ->
            Assert.Contains(
                mir.Functions
                |> List.collect (fun function' -> function'.Blocks)
                |> List.map (fun block -> block.Id, block.Terminator),
                fun (blockId, terminator) -> blockId = panic && terminator = Some MirPanic
            )

    [<Fact; Trait("Category", "HIR")>]
    member _.``MustDrop Take cannot survive an invalid slice Panic``() =
        let program =
            bind
                """
@must_drop struct Guard {
    Value: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; }
}
const Capacity: usize = 4;
func Run(take guard: Guard): i32 {
    var values: [i32; Capacity] = [1, 2, 3, 4];
    let ignored = values[3..1];
    ignored;
    guard.Close();
    return 0;
}
export func Main(): i32 {
    return 42;
}
"""
            |> Helpers.get

        let builtins = Helpers.builtins program.Module.Context

        match Hir.lower program |> Hir.verify builtins with
        | Error message -> Assert.Contains("HIR046 MustDrop owner escapes a Panic edge", message)
        | Ok _ -> failwith "MustDrop Take parameter survived an invalid slice Panic"

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``exclusive contiguous collection slices verify``() =
        verified
            """
func FromList(change values: List[i32]): usize {
    return (change values)[1..].Count();
}
func FromOwned(change values: OwnedArray[i32]): usize {
    return (change values)[..2].Count();
}
func FromSmall(change values: SmallList[i32, 4]): usize {
    return (change values)[..].Count();
}
export func Main(): i32 {
    return 42;
}
"""
        |> ignore

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``RangeIter Next without a cursor store remains admitted``() =
        verified
            """
func Run(): i32 {
    var items = (0..5).Iter();
    return match items.Next() {
        .None => 0,
        .Some(value) => value,
    };
}
export func Main(): i32 {
    return Run();
}
"""
        |> ignore

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native"); Trait("Slice", "native")>]
    member _.``native half-open range for-loop sums endpoints once``() =
        let source =
            """module Main;
import Std.Kernel.{Option, Range, RangeInclusive, RangeIter};

func Run(): i32 {
    var total: i32 = 0;
    for value in 0..5 {
        total = total + value;
    }
    return total;
}

export func Main(): i32 {
    return Run();
}
"""

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(10, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native"); Trait("Slice", "native")>]
    member _.``native ranges execute composition boundaries and slices``() =
        let source =
            """module Main;
import Std.Kernel.{Option, Range, RangeInclusive, RangeIter};

func Mark(change calls: i32): i32 {
    calls = calls + 1;
    return calls;
}
func MarkIndex(change calls: i32): usize {
    calls = calls + 1;
    return 2;
}

func ListSlice(change values: List[i32]): usize {
    let interior = values[1..3].Count();
    let empty = values[2..2].Count();
    let suffix = values[4..].Count();
    let full = values[..].Count();
    return interior + empty + suffix + full;
}
func OwnedSlice(change values: OwnedArray[i32]): usize {
    return values[..2].Count();
}
func SmallSlice(change values: SmallList[i32, 4]): usize {
    return values[..].Count();
}
func SpanSlice(values: Span[i32]): usize {
    return values[1..3].Count();
}
func MutableSpanSlice(change values: MutableSpan[i32]): usize {
    return values[1..3].Count();
}
func Ignore() {
    return;
}

func Run(in storage: Allocator): i32 fails AllocError {
    var calls: i32 = 0;
    let values = Mark(change calls)..Mark(change calls);
    var endpointTotal: i32 = 0;
    for value in values {
        endpointTotal = endpointTotal + value;
    }
    if calls != 2 { return 1; }
    if endpointTotal != 1 { return 2; }

    var reversed: i32 = 0;
    for value in (0..3).Rev() {
        reversed = reversed + value;
    }
    if reversed != 3 { return 3; }

    var emptyReversed: i32 = 0;
    for value in (5..2) {
        emptyReversed = emptyReversed + value;
    }
    if emptyReversed != 0 { return 43; }

    let inclusiveBoundaries: RangeInclusive[i32] = 2..=4;
    if not inclusiveBoundaries.Contains(2) { return 44; }
    if not inclusiveBoundaries.Contains(4) { return 45; }
    if inclusiveBoundaries.Contains(5) { return 46; }
    let emptyInclusive: RangeInclusive[i32] = 4..=2;
    if not emptyInclusive.IsEmpty() { return 47; }
    if emptyInclusive.Contains(4) { return 48; }

    let equal: Range[i32] = 3..3;
    if not equal.IsEmpty() { return 4; }
    if not (match equal.TryLength() {
        .Some(count) => count == 0,
        .None => false,
    }) { return 5; }

    var stepped: i32 = 0;
    for value in (0..5).StepBy(2) {
        stepped = stepped + value;
    }
    if stepped != 6 { return 6; }

    var composed: i32 = 0;
    for value in (0..5).Iter().StepBy(2) {
        composed = composed + value;
    }
    if composed != 6 { return 7; }

    var orderLeft: i32 = 0;
    for value in (0..6).Rev().StepBy(2) {
        orderLeft = orderLeft + value;
    }
    var orderRight: i32 = 0;
    for value in (0..6).StepBy(2).Rev() {
        orderRight = orderRight + value;
    }
    if orderLeft != 9 or orderRight != 6 { return 8; }

    var inclusiveCount: i32 = 0;
    for value in 2147483646..=2147483647 {
        inclusiveCount = inclusiveCount + 1;
    }
    if inclusiveCount != 2 { return 9; }

    let fullExclusive: Range[i32] = -2147483648..2147483647;
    if not (match fullExclusive.TryLength() {
        .Some(count) => count == 4294967295,
        .None => false,
    }) { return 10; }

    let fullInclusive: RangeInclusive[i64] = -9223372036854775808..=9223372036854775807;
    if not (match fullInclusive.TryLength() {
        .None => true,
        .Some(_) => false,
    }) { return 11; }

    let fullByte: RangeInclusive[u8] = 0..=255;
    if not (match fullByte.TryLength() {
        .Some(count) => count == 256,
        .None => false,
    }) { return 12; }

    var byOne: i32 = 0;
    for value in (0..5).StepBy(1) {
        byOne = byOne + value;
    }
    if byOne != 10 { return 13; }

    var byLarge: i32 = 0;
    for value in (0..5).StepBy(4) {
        byLarge = byLarge + value;
    }
    if byLarge != 4 { return 14; }

    var byMaximum: i32 = 0;
    for value in (0..5).StepBy(18446744073709551615) {
        byMaximum = byMaximum + value;
    }
    if byMaximum != 0 { return 15; }

    var reversedTwice: i32 = 0;
    for value in (0..3).Rev().Rev() {
        reversedTwice = reversedTwice + value;
    }
    if reversedTwice != 3 { return 16; }

    var items = (0..2).Iter();
    let first = match items.Next() {
        .None => -1,
        .Some(value) => value,
    };
    let second = match items.Next() {
        .None => -1,
        .Some(value) => value,
    };
    let exhausted = match items.Next() {
        .None => 42,
        .Some(_) => 0,
    };
    if first != 0 or second != 1 or exhausted != 42 { return 17; }

    var array: [i32; 4] = [10, 20, 30, 40];
    let slice = array[1..3];
    if slice.Count() != 2 { return 18; }

    var boundCalls: i32 = 0;
    let bounded = array[MarkIndex(change boundCalls)..MarkIndex(change boundCalls)];
    if boundCalls != 2 or bounded.Count() != 0 { return 19; }

    var spanValues: [i32; 4] = [10, 20, 30, 40];
    if SpanSlice(spanValues.AsSpan()) != 2 { return 20; }

    var mutableValues: [i32; 4] = [10, 20, 30, 40];
    var mutableSpan = mutableValues.AsMutableSpan();
    if MutableSpanSlice(change mutableSpan) != 2 { return 21; }

    var list = List[i32].Create(4);
    list.AddReserved(10);
    list.AddReserved(20);
    list.AddReserved(30);
    list.AddReserved(40);
    if ListSlice(change list) != 6 { return 22; }

    var ownedSource = List[i32].Create(2);
    ownedSource.AddReserved(10);
    ownedSource.AddReserved(20);
    var owned = OwnedArray[i32].FromList(take ownedSource);
    if OwnedSlice(change owned) != 2 { return 23; }

    var small = SmallList[i32, 4].Create();
    small.Add(10) catch { _ => Ignore(), };
    small.Add(20) catch { _ => Ignore(), };
    if SmallSlice(change small) != 2 { return 24; }
    return 42;
}

export func Main(in storage: Allocator): i32 {
    return Run(in: storage) catch { _ => 0, };
}
"""

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native"); Trait("Slice", "native")>]
    member _.``native ranges panic on zero StepBy and invalid slices``() =
        let runPanic executable =
            let start = ProcessStartInfo(executable, UseShellExecute = false)
            use child = Process.Start start
            Assert.True(child.WaitForExit(30000))
            Assert.Equal(101, child.ExitCode)

        let stepSource =
            "module Main; import Std.Kernel.{Option, Range, RangeInclusive, RangeIter}; export func Main(): i32 { let ignored = (0..5).StepBy(0); ignored; return 42; }"

        let stepRoot = Helpers.tempKernelSourcePackage stepSource

        let stepArtifact =
            Service.build (Path.Combine(stepRoot, "buk.toml")) (Path.Combine(stepRoot, "out"))
            |> Helpers.get

        runPanic stepArtifact.ExecutablePath

        let sliceSource =
            "module Main; import Std.Kernel.{Option, Range, RangeInclusive, RangeIter}; export func Main(): i32 { let values: [i32; 4] = [1, 2, 3, 4]; let ignored = values[3..1]; ignored; return 42; }"

        let sliceRoot = Helpers.tempKernelSourcePackage sliceSource

        let sliceArtifact =
            Service.build (Path.Combine(sliceRoot, "buk.toml")) (Path.Combine(sliceRoot, "out"))
            |> Helpers.get

        runPanic sliceArtifact.ExecutablePath

    [<Fact;
      Trait("Category", "StdCore");
      Trait("Category", "Native");
      Trait("Category", "Projection");
      Trait("Slice", "native")>]
    member _.``native range consumer survives source-deleted published import``() =
        let source =
            "module Main; import Ranges.{DefaultRangeOwner,Probe,ProbeArray,ProbeComposed,ProbeGenericRange,ProbeInclusive,ProbeMutable,ProbeReturned,ProbeSpan,RangeDefaults}; func Run(): i32 { var values: [i32; 4] = [10, 20, 30, 40]; var mutableValues: [i32; 4] = [10, 20, 30, 40]; var mutableSpan = mutableValues.AsMutableSpan(); let returned = ProbeReturned(values.AsSpan()); let owner = DefaultRangeOwner { Value: 0 }; return Probe(0..5) + ProbeInclusive(0..=3) + ProbeComposed(0..5) + ProbeArray(values) + i32.Truncate(ProbeSpan(values.AsSpan())) + i32.Truncate(ProbeMutable(change mutableSpan)) + i32.Truncate(returned.Count()) + ProbeGenericRange[i32](take (0..5)) + owner.Echo(0..5).End; } export func Main(): i32 { return Run(); }"

        let root = Helpers.tempKernelSourcePackage source
        let library = Path.Combine(root, "ranges")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore

        let librarySource = Path.Combine(library, "src", "ranges.buk")

        File.WriteAllText(
            librarySource,
            "module Ranges; import Std.Kernel.{Option, Range, RangeInclusive, RangeIter}; export interface RangeDefaults { func Echo(self, value: Range[i32]): Range[i32] { return value; } } export struct DefaultRangeOwner { Value: i32; } conform DefaultRangeOwner to RangeDefaults; export func Probe(values: Range[i32]): i32 { var total: i32 = 0; for value in values { total = total + value; } return total; } export func ProbeInclusive(values: RangeInclusive[i32]): i32 { var total: i32 = 0; for value in values { total = total + value; } return total; } export func ProbeComposed(values: Range[i32]): i32 { var total: i32 = 0; for value in values.StepBy(2) { total = total + value; } return total; } export func ProbeArray(values: [i32; 4]): i32 { var total: i32 = 0; for value in values[1..3] { total = total + value; } return total; } export func ProbeSpan(values: Span[i32]): usize { return values[1..3].Count(); } export func ProbeMutable(change values: MutableSpan[i32]): usize { return values[1..3].Count(); } export func ProbeReturned(values: Span[i32]): Span[i32] { return values[1..3]; } export func ProbeGenericRange[T](take values: Range[T]): i32 { values; return 5; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"ranges\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "ranges = { path = \"ranges\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(88, Helpers.run artifact.ExecutablePath)

        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))
        File.Delete(Path.Combine(Path.GetDirectoryName root, "Std.Kernel", "src", "kernel.buk"))
        Assert.False(File.Exists librarySource)

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "ranges" |> Helpers.get,
                  Path.Combine(output, "ranges.bki"),
                  [ "DefaultRangeOwner"
                    "RangeDefaults"
                    "Probe"
                    "ProbeArray"
                    "ProbeInclusive"
                    "ProbeComposed"
                    "ProbeMutable"
                    "ProbeReturned"
                    "ProbeSpan"
                    "ProbeGenericRange" ]
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get,
                  Path.Combine(output, "Buk.Std.Kernel.bki"),
                  [ "Option"; "Range"; "RangeInclusive"; "RangeIter" ] ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(output, "source-free"))

        Assert.Equal(88, Helpers.run executable)
