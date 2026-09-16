// What this file is:
// Native-domain executable Buk tests. `NativeCollectionTests` is one xUnit collection in that domain.
// What it does:
// Builds, links and runs host programs plus published consumers.
// Why and how:
// Separate collections keep native work parallel without sharing artifact directories. Class-level Slice traits select product filters without replacing Category traits.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.IO.Compression
open System.Text
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Buk.Mir
open Xunit

[<Trait("Slice", "native")>]
type NativeCollectionTests() =

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``contextual Drain and OwnedArray parameters preserve callback behavior``() =
        let source =
            "module Main; import Std.Kernel.{Option,CapacityError,Rejected}; func Set(change total: i32, take value: i32) [noalloc, no_panic, no_trap] { total = value; return; } func Ignore() { return; } func AddSeed(change total: i32, seed: i32, take value: i32) [noalloc, no_panic, no_trap] { if seed == 21 { Set(change total, take value); } return; } func Run(in storage: Allocator): i32 fails AllocError { let seed = 21; let values = OwnedArray[i32].Create(2, [copy seed] |index| seed); var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => Ignore(), }; var total = 0; items.Drain([change total, copy seed] |value| AddSeed(change total, seed, take value)); let first = match values.GetChecked(0) { .None => 0, .Some(value) => value, }; let second = match values.GetChecked(1) { .None => 0, .Some(value) => value, }; if first + second == 42 { return total; } return 0; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``native fixed-array type syntax reaches ordinary ABI planning``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Shape(values: [i32; 3], bytes: [u8; 4], nested: List[[u8; 4]]): i32 { return 42; } export func Main(): i32 { return 42; }"

        let manifest = Path.Combine(root, "buk.toml")
        let llvm = Service.emitLlvm manifest |> Helpers.get
        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get

        Assert.Contains("[3 x i32]", llvm)
        Assert.Contains("[4 x i8]", llvm)
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``native fixed-array literals evaluate in ordinary code``() =
        let root =
            Helpers.tempKernelSourcePackage
                """module Main;
union Option[T] { None, Some(T) }
struct Cell { Value: i32; }
@move_only struct Owner { Value: i32; }
func Next(change count: i32): i32 { count = count + 1; return count; }
func Accept(values: [Cell; 3]): i32 { return 40; }
func Write(value: MutView[Cell]): i32 { value.Value = 42; return value.Value; }
export func Main(): i32
{
    var count = 0;
    var listed = [Cell { Value: 20 }, Cell { Value: 21 }, Cell { Value: 22 }];
    let repeated = [Next(change count); 3];
    let runtimeIndex: usize = 2;
    let indexed = repeated[runtimeIndex];
    let owners: [Owner; 1] = [Owner { Value: 7 }];
    let borrowedValue = owners[0].Value;
    let span = listed.AsSpan();
    let spanCount = span.Count();
    let foundValue = match listed.GetChecked(2) { .None => 0, .Some(value) => value.Value, };
    let missingValue = match listed.GetChecked(3) { .None => 1, .Some(value) => value.Value, };
    let changedValue = match listed.GetMutChecked(1) { .None => 0, .Some(value) => Write(value), };
    if count != 1 { return 0; }
    if indexed != 1 { return 0; }
    if borrowedValue != 7 { return 0; }
    if listed.Count() != 3 { return 0; }
    if repeated.Count() != 3 { return 0; }
    if spanCount != 3 { return 0; }
    if foundValue != 22 { return 0; }
    if missingValue != 1 { return 0; }
    if changedValue != 42 { return 0; }
    return Accept(listed) + 2;
}
"""

        let manifest = Path.Combine(root, "buk.toml")
        let llvm = Service.emitLlvm manifest |> Helpers.get
        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get

        Assert.Contains("insertvalue [3 x i32]", llvm)
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``checked fixed-array access accepts nested places``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } struct Holder { Values: [Cell; 2]; } func Write(value: MutView[Cell]): i32 { value.Value = 20; return value.Value; } export func Main(): i32 { var holder = Holder { Values: [Cell { Value: 1 }, Cell { Value: 22 }] }; let left = match holder.Values.GetMutChecked(0) { .None => 0, .Some(value) => Write(value), }; let right = match holder.Values.GetChecked(1) { .None => 0, .Some(value) => value.Value, }; return left + right; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``live fixed-array span blocks inline owner relocation``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; struct Cell { Value: i32; } export func Main(): i32 { var values = [Cell { Value: 20 }, Cell { Value: 22 }]; let span = values.AsSpan(); values = [Cell { Value: 1 }, Cell { Value: 2 }]; return span.Count(); }"

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error _ -> ()
        | Ok _ -> failwith "fixed-array relocation was accepted while an inline-backed Span remained live"

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("Make()[0]"); InlineData("[42][0]"); InlineData("MakeHolder().Values[0]")>]
    [<InlineData("nested[0][0]")>]
    [<InlineData("Make()[(0 + 0)]"); InlineData("nested[Index()][Index()]")>]
    member _.``fixed-array index materializes general receivers and ordinary expressions``(access: string) =
        let root =
            Helpers.tempSourcePackage
                $"module Main; struct Holder {{ Values: [i32; 1]; }} func Index(): usize {{ return 0; }} func Make(): [i32; 1] {{ return [42]; }} func MakeHolder(): Holder {{ return Holder {{ Values: [42] }}; }} export func Main(): i32 {{ let nested = [[42]]; return {access}; }}"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    [<InlineData("values[0] = 42;", "values[0]")>]
    [<InlineData("holder.Values[0] = 42;", "holder.Values[0]")>]
    [<InlineData("nested[0][0] = 42;", "nested[0][0]")>]
    [<InlineData("cells[0].Value = 42;", "cells[0].Value")>]
    [<InlineData("Set(change values[0]);", "values[0]")>]
    [<InlineData("Set(change nested[0][0]);", "nested[0][0]")>]
    [<InlineData("SetCell(change cells[0]);", "cells[0].Value")>]
    member _.``fixed-array indexed places mutate original storage``(operation: string, result: string) =
        let source =
            $"module Main; struct Holder {{ Values: [i32; 1]; }} @move_only struct Cell {{ Value: i32; }} func Set(change value: i32) {{ value = 42; }} func SetCell(change value: Cell) {{ value.Value = 42; }} export func Main(): i32 {{ var values = [0]; var holder = Holder {{ Values: [0] }}; var nested = [[0]]; var cells: [Cell; 1] = [Cell {{ Value: 0 }}]; {operation} return {result}; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "MIR"); Trait("Category", "BorrowCore")>]
    [<InlineData(0, false, true); InlineData(0, true, false); InlineData(1, false, false)>]
    [<InlineData(2, true, true); InlineData(3, true, true); InlineData(4, true, true)>]
    member _.``reservation kills end active and unactivated branches``(accessPoint: int, writes: bool, accepted: bool) =
        let point = PointId.create
        let loan = LoanId.create 1

        let place =
            { Root = LocalId.create 1
              Projections = [] }

        let input =
            { Points = [ 0..4 ] |> List.map point
              Edges =
                [ 0, 1; 0, 2; 1, 3; 1, 4 ]
                |> List.map (fun (left, right) -> point left, point right)
              Loans = []
              LoanUses = []
              LoanKills = [ 2; 3; 4 ] |> List.map (fun index -> loan, point index)
              ChangeReservations =
                [ { Loan = loan
                    Place = place
                    ReservedAt = point 0
                    ActivatedAt = Some(point 1)
                    CompletedAt = None } ]
              Accesses =
                [ { Point = point accessPoint
                    Place = place
                    Kind = if writes then WriteAccess else ReadAccess } ]
              DisjointPlaces = []
              AffineFacts = []
              DisjointLoans = []
              SharedStrongClaims = []
              SharedLoanBackings = []
              SharedBackingReleases = []
              LoanCarriers = []
              CrossingEvidence = []
              CrossingDemands = []
              SuspensionResumePolicy = SameExecutionContextSameNativeThread
              SuspensionDemands = []
              Backings = []
              PlaceBackings = []
              Invalidations = []
              RegionChildren = []
              Marks = []
              BackingsAfterMarks = []
              Rewinds = [] }

        Assert.Equal(accepted, (Relations.solve input).Errors.IsEmpty)

        let afterKill =
            { input with
                Accesses = []
                LoanUses = [ loan, point 3 ] }

        Assert.False((Relations.solve afterKill).Errors.IsEmpty)

        let killedActivation =
            { input with
                Accesses = []
                LoanKills = [ loan, point 1 ] }

        Assert.False((Relations.solve killedActivation).Errors.IsEmpty)

    [<Theory; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    [<InlineData("values[0] = values[0] + 1;")>]
    [<InlineData("Set(change values[0], values[0] + 1);")>]
    member _.``indexed mutation reserves its destination while reading the value``(operation: string) =
        let source =
            $"module Main; func Set(change target: i32, value: i32) {{ target = value; }} export func Main(): i32 {{ var values = [41]; {operation} return values[0]; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    [<InlineData("values[0] = Reset(change values);")>]
    [<InlineData("Set(change values[0], Reset(change values));")>]
    [<InlineData("values[0] = Consume(take values);")>]
    member _.``indexed reservations reject overlapping writes and owner retirement``(operation: string) =
        let source =
            $"module Main; func Reset(change values: [i32; 1]): i32 {{ values = [0]; return 42; }} func Consume(take values: [i32; 1]): i32 {{ return values[0]; }} func Set(change target: i32, value: i32) {{ target = value; }} export func Main(): i32 {{ var values = [41]; {operation} return 42; }}"

        let root = Helpers.tempSourcePackage source

        match Service.emitLlvm (Path.Combine(root, "buk.toml")) with
        | Error(UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202" || diagnostic.Id = "SEM117")
        | Error error -> failwithf "expected borrow/ownership diagnostics, got %A" error
        | Ok _ -> failwith "overlapping indexed reservation was admitted"

    [<Theory; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    [<InlineData("Borrow(change holder)[0] = 42;")>]
    [<InlineData("Set(change Borrow(change holder)[0]);")>]
    member _.``returned mutable array views retain indexed authority``(operation: string) =
        let source =
            $"module Main; struct Holder {{ Values: [i32; 1]; }} func Borrow(change holder: Holder): MutView[[i32; 1]] {{ return holder.Values; }} func Set(change value: i32) {{ value = 42; }} export func Main(): i32 {{ var holder = Holder {{ Values: [0] }}; {operation} return holder.Values[0]; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    member _.``retained mutable array views reject overlapping independent authority``() =
        let source =
            "module Main; struct Holder { Values: [i32; 1]; } func Borrow(change holder: Holder): MutView[[i32; 1]] { return holder.Values; } func Set(change value: i32) { value = 42; } export func Main(): i32 { var holder = Holder { Values: [0] }; let first = Borrow(change holder); let second = Borrow(change holder); Set(change first[0]); Set(change second[0]); return 42; }"

        let root = Helpers.tempSourcePackage source

        match Service.emitLlvm (Path.Combine(root, "buk.toml")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | other -> failwithf "expected overlapping retained-view diagnostic, got %A" other

    [<Fact; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    member _.``fixed-array nested index stores evaluate each index before the value``() =
        let source =
            "module Main; func Index(change trace: i32, digit: i32): usize { trace = trace * 10 + digit; return 0; } func Value(change trace: i32): i32 { trace = trace * 10 + 3; return 42; } export func Main(): i32 { var trace = 0; var values = [[0]]; values[Index(change trace, 1)][Index(change trace, 2)] = Value(change trace); if trace == 123 { return values[0][0]; } return 1; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    [<InlineData("let values = [0]; values[0] = 42;")>]
    [<InlineData("var values = [0]; Set(change values[0], change values[0]);")>]
    [<InlineData("var values = [0]; Consume(take values[0]);")>]
    [<InlineData("var values: [Cell; 1] = [Cell { Value: 0 }]; values[0] = Cell { Value: 42 };")>]
    member _.``fixed-array indexed places reject immutable overlap take and resource replacement``(operation: string) =
        let source =
            $"module Main; @move_only struct Cell {{ Value: i32; }} func Set(change left: i32, change right: i32) {{ left = right; }} func Consume(take value: i32) {{ value; }} export func Main(): i32 {{ {operation} return 42; }}"

        let root = Helpers.tempSourcePackage source

        match Service.emitLlvm (Path.Combine(root, "buk.toml")) with
        | Error(UserDiagnostics _) -> ()
        | other -> failwithf "invalid indexed place did not reject at source binding: %A" other

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("1", "0"); InlineData("18446744073709551615", "1")>]
    member _.``fixed-array index checks ordinary bounds and arithmetic before access``(index: string, step: string) =
        let root =
            Helpers.tempSourcePackage
                $"module Main; func Make(): [i32; 1] {{ return [42]; }} export func Main(): i32 {{ let index: usize = {index}; let step: usize = {step}; return Make()[index + step]; }}"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(101, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    member _.``fixed-array temporary view permits immediate observation``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; @move_only struct Cell { Value: i32; } func Make(): [Cell; 1] { return [Cell { Value: 42 }]; } export func Main(): i32 { return Make()[0].Value; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native")>]
    [<InlineData(false, false); InlineData(false, true); InlineData(true, false); InlineData(true, true)>]
    member _.``fixed-array index admission preserves usize local and field neighbors``(field: bool, constant: bool) =
        let receiver = if field then "holder.Values" else "values"
        let keyword = if constant then "const" else "let"

        let root =
            Helpers.tempSourcePackage
                $"module Main; struct Holder {{ Values: [i32; 1]; }} export func Main(): i32 {{ let values = [42]; let holder = Holder {{ Values: [42] }}; {keyword} index: usize = 0; return {receiver}[index]; }}"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("parameter"); InlineData("bound-call"); InlineData("nested-field"); InlineData("noncopy")>]
    member _.``fixed-array index admission preserves represented place families``(scenario: string) =
        let body =
            match scenario with
            | "parameter" -> "return Read(Make(), 0);"
            | "bound-call" -> "let values = Make(); return values[0];"
            | "nested-field" ->
                "let outer = Outer { Inner: Holder { Values: [42] } }; let index: usize = 0; return outer.Inner.Values[index];"
            | _ -> "let values: [Cell; 1] = [Cell { Value: 42 }]; let value = values[0]; return value.Value;"

        let root =
            Helpers.tempSourcePackage
                $"module Main; struct Holder {{ Values: [i32; 1]; }} struct Outer {{ Inner: Holder; }} @move_only struct Cell {{ Value: i32; }} func Make(): [i32; 1] {{ return [42]; }} func Read(values: [i32; 1], index: usize): i32 {{ return values[index]; }} export func Main(): i32 {{ {body} }}"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``fixed-array direct indexing diagnoses constants and panics for runtime bounds``() =
        let runtime =
            Helpers.tempSourcePackage
                "module Main; export func Main(): i32 { let values = [20, 21, 22]; let index: usize = 3; return values[index]; }"

        let artifact =
            Service.build (Path.Combine(runtime, "buk.toml")) (Path.Combine(runtime, "out"))
            |> Helpers.get

        Assert.Equal(101, Helpers.run artifact.ExecutablePath)

        let constant =
            Helpers.tempSourcePackage
                "module Main; export func Main(): i32 { let values = [20, 21, 22]; return values[3]; }"

        match Service.build (Path.Combine(constant, "buk.toml")) (Path.Combine(constant, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM219")
        | Error problem -> failwith $"constant bounds failure was not a user diagnostic: {problem}"
        | Ok _ -> failwith "constant out-of-bounds fixed-array index was accepted"

        let mixedExit =
            Helpers.tempSourcePackage
                "module Main; union E { Bad } func Read(values: [i32; 3], index: usize): i32 fails E { return values[index]; } export func Main(): i32 { return Read([40, 41, 42], 2) catch { .Bad => 0, }; }"

        let mixedContext = Helpers.semanticContext ()

        let mixedHir =
            Helpers.parse
                "module Main; union E { Bad } func Read(values: [i32; 3], index: usize): i32 fails E { return values[index]; } export func Main(): i32 { return Read([40, 41, 42], 2) catch { .Bad => 0, }; }"
            |> Binding.bindModule mixedContext
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins mixedContext))
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify (Helpers.builtins mixedContext)
            |> Helpers.get

        let mixedProgram = Hir.value mixedHir

        let readBody =
            mixedProgram.Bodies
            |> List.find (fun body -> body.FunctionId <> mixedProgram.MainFunctionId.Value)

        let panicFunctions, _ = Hir.exitFacts mixedHir
        Assert.Contains(readBody.FunctionId, panicFunctions)

        let mixedArtifact =
            Service.build (Path.Combine(mixedExit, "buk.toml")) (Path.Combine(mixedExit, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run mixedArtifact.ExecutablePath)

    [<Theory; Trait("Category", "Native"); Trait("Category", "LLVM")>]
    [<InlineData("\"\"", "0", -1)>]
    [<InlineData("\"A\"", "1", -1)>]
    [<InlineData("\"A\"", "9223372036854775808", -1)>]
    [<InlineData("\"A\"", "0", 65)>]
    [<InlineData("\"Bük\\n\"", "1", 195)>]
    member _.``checked StringView bytes guard backing reads``(text: string, index: string, expected: int) =
        let source =
            "module Main; union Option[T] { None, Some(T) } func Read(text: StringView, index: usize): Option[u8] { return text.GetByteChecked(index); } func Check(byte: u8): i32 { if byte == EXPECTED { return 42; } return 0; } export func Main(): i32 { return match Read(TEXT, INDEX) { .None => NONE, .Some(byte) => SOME, }; }"
                .Replace("TEXT", text)
                .Replace("INDEX", index)
                .Replace("EXPECTED", string (max 0 expected))
                .Replace("NONE", if expected < 0 then "42" else "0")
                .Replace("SOME", if expected < 0 then "0" else "Check(byte)")

        let root = Helpers.tempKernelSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")
        let llvm = Service.emitLlvm manifest |> Helpers.get
        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        // Check the general function as well: a constant caller may be optimized,
        // but the false bounds edge must bypass both address formation and load.
        Assert.Matches(
            @"(?s)br i1 %text_in_bounds, label %text_byte_present, label %text_byte_done.*?text_byte_present:.*?load i8, ptr %text_byte_address.*?br label %text_byte_done.*?text_byte_done:.*?phi ",
            llvm
        )

    [<Fact; Trait("Category", "Native")>]
    member _.``UTF-8 text literal reaches native code as StringView``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } func Read(value: StringView, index: usize): Option[u8] { return value.GetByteChecked(index); } func Observe(value: StringView): u8 { if value.ByteLength() == 5 { return match Read(value, 1) { .None => 0, .Some(byte) => byte, }; } return 0; } export func Main(): i32 { if Observe(\"Bük\\n\") == 195 { return 42; } return 0; }"

        let manifest = Path.Combine(root, "buk.toml")
        let llvm = Service.emitLlvm manifest |> Helpers.get
        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get

        Assert.Contains("%buk_string_view = type { ptr, i64 }", llvm)
        Assert.Contains("@buk_text_0 = private constant [5 x i8]", llvm)
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``StringView bytes support functional iterator traversal``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } func Sum(value: StringView): usize { var total: usize = 0; for byte in value.AsBytes() { total = total + usize.From(byte); } return total; } export func Main(): i32 { if Sum(\"Buk\") == 290 { return 42; } return 0; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``for uses shared and mutable collection iterators``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } func Run(in storage: Allocator): i32 fails AllocError { var values = List[Cell].Create(2); values.AddReserved(Cell { Value: 19 }); values.AddReserved(Cell { Value: 21 }); for item in values.Mut() { item.Value = item.Value + 1; } var total: i32 = 0; for item in values { total = total + item.Value; } return total; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore")>]
    member _.``SmallList requires a discharge policy for resource payloads``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } export func Main(): i32 { let items = SmallList[Resource, 1].Create(); return 0; }"

        let lookalike =
            Helpers.tempSourcePackage
                "module Main; interface Discharge[T] { func Discharge(take value: T); } @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } enum Policy { Value } conform Policy to Discharge[Resource] { func Discharge(take value: Resource) { value.Close(); return; } } func Run(using policy: Policy): i32 { use items = SmallList[Resource, 1].Create(); return 42; } export func Main(): i32 { let policy = Policy.Value; return Run(policy: policy); }"

        for rejected in [ root; lookalike ] do
            match Service.build (Path.Combine(rejected, "buk.toml")) (Path.Combine(rejected, "out")) with
            | Error(UserDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM227")
            | result -> failwithf "expected SEM227 diagnostic, got %A" result

        let renamed =
            Helpers.tempSourcePackage
                "module Main; interface Dispose[T] { func Release(take value: T) [noalloc, no_panic, no_trap]; } @must_drop struct Resource { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } enum Policy { Value } conform Policy to Dispose[Resource] { func Release(take value: Resource) [noalloc, no_panic, no_trap] { value.Close(); return; } } func Run(using policy: Policy): i32 { use items = SmallList[Resource, 1].Create(); return 42; } export func Main(): i32 { let policy = Policy.Value; return Run(policy: policy); }"

        let artifact =
            Service.build (Path.Combine(renamed, "buk.toml")) (Path.Combine(renamed, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore")>]
    member _.``SmallList Drain infers mutable capture and preserves callback safety``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { Value: T; Error: E; } func Add(change total: i32, take value: i32) [noalloc, no_panic, no_trap] { total = value; return; } func Ignore() { return; } export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => Ignore(), }; var total = 0; items.Drain(|take value| Add(change total, take value)); return total; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let unsafeRoot =
            Helpers.tempKernelSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { Value: T; Error: E; } func Bad(take value: i32) { panic; } func Ignore() { return; } export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => Ignore(), }; items.Drain(|take value| Bad(take value)); return 0; }"

        match Service.build (Path.Combine(unsafeRoot, "buk.toml")) (Path.Combine(unsafeRoot, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM227")
        | result -> failwithf "expected scoped-consumer safety diagnostic, got %A" result

        let allocatingRoot =
            Helpers.tempKernelSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { Value: T; Error: E; } func Ignore() { return; } func Reserve(change values: List[i32]) { values.Reserve(1) catch { _ => Ignore(), }; return; } func Run(in storage: Allocator): i32 fails AllocError { var collected = List[i32].Create(0); var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => Ignore(), }; items.Drain([change collected] |take value| Reserve(change collected)); return 42; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(allocatingRoot, "buk.toml")) (Path.Combine(allocatingRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let sharedRoot =
            Helpers.tempKernelSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { Value: T; Error: E; } func Ignore() { return; } func Observe(expected: i32, take value: i32) [noalloc, no_panic, no_trap] { return; } export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => Ignore(), }; let expected = 42; items.Drain(|take value| Observe(expected, take value)); return expected; }"

        let sharedArtifact =
            Service.build (Path.Combine(sharedRoot, "buk.toml")) (Path.Combine(sharedRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run sharedArtifact.ExecutablePath)

        let collisionRoot =
            Helpers.tempKernelSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { Value: T; Error: E; } func Ignore() { return; } export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => Ignore(), }; let value = 0; items.Drain([value] |take value| Ignore()); return 0; }"

        match Service.build (Path.Combine(collisionRoot, "buk.toml")) (Path.Combine(collisionRoot, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM011")
        | result -> failwithf "expected duplicate closure binding diagnostic, got %A" result

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``owned collections discharge residual resource payloads``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-small-list-discharge-" + Guid.NewGuid().ToString("N"))

        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        for package, source in [ "Std.Kernel", "kernel.buk"; "Std.Memory", "memory.buk" ] do
            let target = Path.Combine(root, package)
            Directory.CreateDirectory(Path.Combine(target, "src")) |> ignore
            File.Copy(Path.Combine(repository, "lib", package, "buk.toml"), Path.Combine(target, "buk.toml"))
            File.Copy(Path.Combine(repository, "lib", package, "src", source), Path.Combine(target, "src", source))

        let rawOutput, nativeManifest =
            if OperatingSystem.IsWindows() then
                ("""@link(system)
module Main;
import Std.Kernel.{CapacityError, Option, Rejected};
import Std.Kernel.{Discharge};
@callconv(.C) export extern unsafe func putchar(character: i32): i32 [noalloc, no_panic, no_trap];
func WriteMarker(marker: i32) [noalloc, no_panic, no_trap]
{
    unsafe "the C runtime consumes the marker synchronously" { putchar(marker); }
    return;
}
                """,
                 """[native.system.targets."x86_64-pc-windows-msvc"]
order = [{ input = "c" }]
[native.system.targets."x86_64-pc-windows-msvc".inputs.c]
kind = "system-library"
name = "ucrt.lib"
                """)
            else
                ("""@link(system)
module Main;
import Std.Kernel.{CapacityError, Option, Rejected};
import Std.Kernel.{Discharge};
@callconv(.C) export extern unsafe func putchar(character: i32): i32 [noalloc, no_panic, no_trap];
func WriteMarker(marker: i32) [noalloc, no_panic, no_trap]
{
    unsafe "the C runtime consumes the marker synchronously" { putchar(marker); }
    return;
}
                """,
                 """[native.system.targets."x86_64-unknown-linux-gnu"]
order = [{ input = "c" }]
[native.system.targets."x86_64-unknown-linux-gnu".inputs.c]
kind = "system-library"
name = "c"
                """)

        let tryBuildTool name (source: string) =
            let tool = Path.Combine(root, name)
            Directory.CreateDirectory(Path.Combine(tool, "src")) |> ignore
            File.WriteAllText(Path.Combine(tool, "src", "main.buk"), source)

            File.WriteAllText(
                Path.Combine(tool, "buk.toml"),
                $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nkernel = {{ path = \"../Std.Kernel\" }}\nmemory = {{ path = \"../Std.Memory\" }}\n[unsafe]\nraw_ffi = \"audited\"\nraw_ffi_modules = [\"Main\"]\n{nativeManifest}"
            )

            Service.grantResolvedAuthority (Path.Combine(tool, "buk.toml")) [ name; "Buk.Std.Kernel"; "Buk.Std.Memory" ]
            |> Helpers.get
            |> ignore

            Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out-" + name))

        let buildTool name source = tryBuildTool name source |> Helpers.get

        let common =
            rawOutput
            + """
@must_drop struct Resource
{
    Marker: i32;
    @cleanup func Close(take self)
    {
        WriteMarker(self.Marker);
        return;
    }
}

enum ResourceDischarge { Policy }

conform ResourceDischarge to Discharge[Resource]
{
    func Discharge(take value: Resource) [noalloc, no_panic, no_trap]
    {
        value.Close();
        return;
    }
}

func Recover(take failure: Rejected[Resource,CapacityError])
{
    failure.Value.Close();
    return;
}

func Add(change items: SmallList[Resource, 3], marker: i32)
{
    items.Add(Resource { Marker: marker }) catch { failure => Recover(take failure), };
    return;
}
"""

        let resourceReplacementSources =
            seq {
                for owned, argumentKind in
                    [ false, "fresh"
                      false, "armed"
                      false, "nested"
                      true, "fresh"
                      true, "armed"
                      true, "nested" ] do
                    for rejected in [ false; true ] do
                        for terminal in [ "return 42;"; "fail Exit.Done;"; "panic;" ] do
                            let family = if owned then "owned" else "small"
                            let outcome = if rejected then "rejected" else "replaced"

                            let exitName =
                                if terminal = "panic;" then "panic"
                                elif terminal.StartsWith("fail") then "failure"
                                else "normal"

                            let storage = if owned then ", in storage: Allocator" else ""
                            let mainStorage = if owned then "in storage: Allocator" else ""

                            let acquire =
                                if owned then
                                    "use items = OwnedArray[Resource].Create(1, Initialize);"
                                else
                                    "use items = SmallList[Resource, 1].Create(); use initial = Resource { Marker: 65 }; items.Add(take initial) catch { failure => Recover(take failure), };"

                            let index = if rejected then 1 else 0
                            let expectedStored = if rejected then 65 else 66

                            let incoming =
                                if argumentKind <> "fresh" then
                                    "use incoming = Resource { Marker: 66 };"
                                else
                                    ""

                            let argument =
                                match argumentKind with
                                | "armed" -> "take incoming"
                                | "nested" -> "Mark(take incoming)"
                                | _ -> "Resource { Marker: 66 }"

                            let source =
                                common
                                    .Replace(
                                        "{CapacityError, Option, Rejected}",
                                        "{CapacityError, From, Option, Rejected}"
                                    )
                                    .Replace(
                                        "import Std.Kernel.{Discharge};",
                                        "import Std.Kernel.{Discharge}; import Std.Memory.{BoundsError};"
                                    )
                                + $"""
union Exit {{ Done, Allocation(AllocError) }}
conform Exit to From[AllocError]
{{
    func From(take error: AllocError): Exit {{ return Exit.Allocation(error); }}
}}
func Initialize(index: usize): Resource {{ return Resource {{ Marker: 65 }}; }}
func Mark(take value: Resource): Resource {{ WriteMarker(77); return take value; }}
func RecoverSet(take failure: Rejected[Resource,BoundsError]): Resource {{ return take failure.Value; }}
func FinishFailure(): i32 {{ WriteMarker(70); return 42; }}
func Run(using policy: ResourceDischarge{storage}): i32 fails Exit
{{
    use guard = Resource {{ Marker: 85 }};
    defer {{ WriteMarker(68); }}
    {acquire}
    if items.Count() != 1 {{ panic; }}
    {incoming}
    use {outcome} = items.Set({index}, {argument}) catch {{ failure => RecoverSet(take failure), }};
    let stored = match items.GetChecked(0) {{ .None => 0, .Some(value) => value.Marker, }};
    if stored != {expectedStored} {{ panic; }}
    {terminal}
}}
export func Main({mainStorage}): i32
{{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch {{ .Done => FinishFailure(), .Allocation(_) => 1, }};
}}
"""

                            let name = $"set-{family}-{outcome}-{exitName}-{argumentKind}"

                            let trace =
                                (if argumentKind = "nested" then "M" else "")
                                + (if rejected then "BADU" else "ABDU")
                                + (if exitName = "failure" then "F" else "")

                            yield name, source, ((if exitName = "panic" then 101 else 42), trace)

                for full in [ false; true ] do
                    let fill =
                        if full then
                            "items.Add(Resource { Marker: 65 }) catch { failure => Recover(take failure), };"
                        else
                            ""

                    let source =
                        common
                        + $"""
func Run(using policy: ResourceDischarge): i32
{{
    use guard = Resource {{ Marker: 85 }};
    defer {{ WriteMarker(68); }}
    use items = SmallList[Resource, 1].Create();
    {fill}
    use incoming = Resource {{ Marker: 66 }};
    items.Add(take incoming) catch {{ failure => Recover(take failure), }};
    if items.Count() != 1 {{ panic; }}
    return 42;
}}
export func Main(): i32 {{ let policy = ResourceDischarge.Policy; return Run(policy: policy); }}
"""

                    yield $"add-armed-full-{full}", source, (42, if full then "BADU" else "BDU")

                let genericPolicy =
                    common
                        .Replace("enum ResourceDischarge { Policy }", "enum ResourceDischarge[T] { Policy }")
                        .Replace("conform ResourceDischarge to", "conform[T] ResourceDischarge[T] to")
                    + """
func Run(using policy: ResourceDischarge[i32]): i32
{
    use items = SmallList[Resource, 1].Create();
    items.Add(Resource { Marker: 65 }) catch { failure => Recover(take failure), };
    return 42;
}
export func Main(): i32 { let policy = ResourceDischarge[i32].Policy; return Run(policy: policy); }
"""

                yield "generic-policy", genericPolicy, (42, "A")

                for owned in [ false; true ] do
                    for count, index in [ 0, 0; 1, 0; 1, 1 ] do
                        let acquire =
                            if owned then
                                $"use items = OwnedArray[Resource].Create({count}, Initialize);"
                            else
                                "use items = SmallList[Resource, 1].Create();"
                                + (if count = 1 then
                                       "items.Add(Resource { Marker: [] }) catch { failure => Recover(take failure), };"
                                   else
                                       "")

                        let source =
                            common
                                .Replace(
                                    "import Std.Kernel.{Discharge};",
                                    "import Std.Kernel.{Discharge}; import Std.Memory.{BoundsError};"
                                )
                                .Replace("Marker: i32;", "Marker: [i32; 0];")
                                .Replace("WriteMarker(self.Marker);", "WriteMarker(82);")
                                .Replace("Resource { Marker: marker }", "Resource { Marker: [] }")
                            + $"""
func Initialize(index: usize): Resource {{ return Resource {{ Marker: [] }}; }}
func RecoverSet(take failure: Rejected[Resource,BoundsError]): Resource {{ return take failure.Value; }}
func Run(using policy: ResourceDischarge, in storage: Allocator): i32 fails AllocError
{{
    {acquire}
    use incoming = Resource {{ Marker: [] }};
    use returned = items.Set({index}, take incoming) catch {{ failure => RecoverSet(take failure), }};
    if items.Count() != {count} {{ panic; }}
    return 42;
}}
export func Main(in storage: Allocator): i32
{{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch {{ _ => 1, }};
}}
"""

                        yield $"set-zero-sized-{owned}-{count}-{index}", source, (42, if count = 0 then "R" else "RR")
            }

        let normalSource =
            """
func Consume(change count: i32, take value: Resource)
{
    value.Close();
    count = 1;
    return;
}

func Run(using policy: ResourceDischarge): i32
{
    use items = SmallList[Resource, 3].Create();
    Add(change items, 65);
    Add(change items, 66);
    items.Clear();
    Add(change items, 67);
    var drained = 0;
    items.Drain([change drained] |take value| Consume(change drained, take value));
    if drained != 1 { return 0; }
    Add(change items, 68);
    Add(change items, 69);
    Add(change items, 70);
    use iter = items.IntoIter();
    return 42;
}

export func Main(): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy);
}
"""

        let normal = buildTool "normal" (common + normalSource)

        let forSource =
            """
func Run(using policy: ResourceDischarge): i32
{
    use items = SmallList[Resource, 3].Create();
    Add(change items, 73);
    Add(change items, 74);
    Add(change items, 75);
    for value in take items
    {
        value.Close();
        break;
    }
    return 42;
}

export func Main(): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy);
}
"""

        let forCleanup = buildTool "for-cleanup" (common + forSource)

        let panicSource =
            """
func Run(using policy: ResourceDischarge): i32
{
    use items = SmallList[Resource, 3].Create();
    Add(change items, 71);
    Add(change items, 72);
    panic;
}

export func Main(): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy);
}
"""

        let panic = buildTool "panic" (common + panicSource)

        let arithmeticUse =
            buildTool
                "arithmetic-use-panic"
                (common
                 + """
export func Main(): i32
{
    use resource = Resource { Marker: 85 };
    let maximum: i32 = 2147483647;
    return maximum + 1;
}
                 """)

        let arithmeticDefer =
            buildTool
                "arithmetic-defer-panic"
                (common
                 + """
export func Main(): i32
{
    defer
    {
        WriteMarker(68);
    }
    let maximum: i32 = 2147483647;
    return maximum + 1;
}
                 """)

        let negationPanics =
            [ for width, minimum in [ "i32", "2147483648"; "i64", "9223372036854775808" ] do
                  yield
                      buildTool
                          ("negation-panic-" + width)
                          (common
                           + $"func Negate(value: {width}): {width} {{ return -value; }} export func Main(): i32 {{ use guard = Resource {{ Marker: 85 }}; defer {{ WriteMarker(68); }} let minimum: {width} = -{minimum}; let ignored = Negate(minimum); return 0; }}") ]

        let booleanOwnership =
            [ for operation, left, expected in
                  [ "and", "false", (42, "DU")
                    "and", "true", (101, "CUD")
                    "or", "true", (42, "DU")
                    "or", "false", (101, "CUD") ] do
                  let artifact =
                      buildTool
                          ($"boolean-ownership-{operation}-{left}")
                          (common
                           + $"func Consume(take value: Resource): bool {{ WriteMarker(67); value.Close(); return true; }} export func Main(): i32 {{ use guard = Resource {{ Marker: 85 }}; defer {{ WriteMarker(68); }} let ignored = {left} {operation} match Consume(take guard) {{ true => panic, false => panic, }}; return 42; }}")

                  yield artifact, expected ]

        let comparisonPanics =
            [ for name, operation in [ "equal", "=="; "not-equal", "!="; "less-equal", "<="; "greater-equal", ">=" ] do
                  yield
                      buildTool
                          ("comparison-panic-" + name)
                          (common.Replace(
                              "import Std.Kernel.{CapacityError, Option, Rejected};",
                              "import Std.Kernel.{CapacityError, Eq, Ord, Ordering, Option, Rejected};"
                           )
                           + $"struct Key {{ Value: i32; func Equals(self, other: Key): bool {{ panic; }} func Compare(self, other: Key): Ordering {{ panic; }} }} conform Key to Eq; conform Key to Ord; export func Main(): i32 {{ use guard = Resource {{ Marker: 85 }}; defer {{ WriteMarker(68); }} let first = Key {{ Value: 1 }}; let second = Key {{ Value: 2 }}; let ignored = first {operation} second; return 0; }}") ]

        let failureSource =
            """
enum E { Bad }

func Run(using policy: ResourceDischarge): i32 fails E
{
    use items = SmallList[Resource, 3].Create();
    Add(change items, 71);
    Add(change items, 72);
    fail E.Bad;
}

export func Main(): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { .Bad => 42, };
}
"""

        let failure = buildTool "failure" (common + failureSource)

        let listReturn =
            buildTool
                "list-return"
                (common
                 + """
func Run(using policy: ResourceDischarge, in storage: Allocator): i32 fails AllocError
{
    use items = List[Resource].Create(2);
    items.AddReserved(Resource { Marker: 65 });
    items.AddReserved(Resource { Marker: 66 });
    return 42;
}

export func Main(in storage: Allocator): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let reservationPanic =
            buildTool
                "reservation-panic"
                (common
                 + """
func Run(using policy: ResourceDischarge, in storage: Allocator): i32 fails AllocError
{
    use guard = Resource { Marker: 85 };
    defer { WriteMarker(68); }
    use items = List[Resource].Create(1);
    items.AddReserved(Resource { Marker: 65 });
    use incoming = Resource { Marker: 66 };
    items.AddReserved(take incoming);
    return 0;
}
export func Main(in storage: Allocator): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let deliberateTrap =
            buildTool
                "reservation-trap-neighbor"
                (common
                 + """
export func Main(): i32
{
    use guard = Resource { Marker: 85 };
    defer { WriteMarker(68); }
    trap;
}
                 """)

        let capturedTakeTools =
            [ for fails in [ false; true ] do
                  for retained in [ false; true ] do
                      for closure in [ "direct"; "explicit"; "inferred"; "nested" ] do
                          let exit = if fails then "fail E.Bad;" else "return 42;"
                          let binding = if retained then "use retained = take incoming;" else ""
                          let owner = if retained then "retained" else "incoming"

                          let expression =
                              $"Consume(Maybe(), take {owner}) catch {{ .Bad => RecoverCaptured(take {owner}), }}"

                          let invoke =
                              if closure = "direct" then
                                  $"return {expression};"
                              else
                                  let captures = if closure = "explicit" then $"[take {owner}]" else ""

                                  let body =
                                      if closure = "nested" then
                                          $"Invoke(take || {expression})"
                                      else
                                          expression

                                  $"let actionValue: scoped func take(): i32 = {captures} || {body}; use action = take actionValue; return action();"

                          let source =
                              common
                              + $"""
enum E {{ Bad }}
func Maybe(): i32 fails E {{ WriteMarker(70); {exit} }}
func Consume(code: i32, take value: Resource): i32 {{ WriteMarker(67); value.Close(); return code; }}
func RecoverCaptured(take value: Resource): i32 {{ WriteMarker(72); value.Close(); return 42; }}
func Invoke(func take action(): i32): i32 {{ return action(); }}
func Run(take incoming: Resource): i32
{{
    {binding}
    {invoke}
}}
export func Main(): i32 {{ use value = Resource {{ Marker: 82 }}; return Run(take value); }}
"""

                          yield fails, buildTool ($"captured-take-{fails}-{retained}-{closure}") source ]

        let closureAbandonTools =
            [ for panics in [ false; true ] do
                  for explicit in [ false; true ] do
                      let captures = if explicit then "[take resource]" else ""
                      let exit = if panics then "panic;" else "fail E.Bad;"

                      let source =
                          common
                          + $"""
enum E {{ Bad }}
func Consume(take value: Resource): i32 {{ value.Close(); return 42; }}
func Run(): i32 fails E
{{
    use resource = Resource {{ Marker: 82 }};
    let actionValue: scoped func take(): i32 = {captures} || Consume(take resource);
    use action = take actionValue;
    {exit}
}}
export func Main(): i32 {{ return Run() catch {{ _ => 42, }}; }}
"""

                      yield panics, buildTool ($"closure-abandon-{panics}-{explicit}") source ]

        let closureStorageAbandon =
            buildTool
                "closure-storage-abandon"
                (common
                 + """
func Consume(take values: List[Resource]): i32
{
    use owned = take values;
    return 42;
}

func Run(using policy: ResourceDischarge, in storage: Allocator): i32 fails AllocError
{
    use items = List[Resource].Create(1);
    items.AddReserved(Resource { Marker: 82 });
    let actionValue: scoped func take(): i32 = [take items] || Consume(take items);
    use action = take actionValue;
    return 42;
}

export func Main(in storage: Allocator): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy, in: storage) catch { _ => 0, };
}
                 """)

        let fixedArrayStoreTools =
            [ for outcome in [ "bounds"; "overflow"; "rhs"; "success" ] do
                  let index =
                      if outcome = "bounds" then "1"
                      elif outcome = "overflow" then "18446744073709551615"
                      else "0"

                  let step = if outcome = "overflow" then "1" else "0"
                  let value = if outcome = "rhs" then "panic;" else "return 42;"

                  let source =
                      common
                      + $"""
func Index(): usize {{ WriteMarker(73); return {index}; }}
func Value(): i32 {{ WriteMarker(86); {value} }}
export func Main(): i32
{{
    use guard = Resource {{ Marker: 85 }};
    defer {{ WriteMarker(68); }}
    var values = [0];
    values[Index() + {step}] = Value();
    return values[0];
}}
"""

                  yield outcome, buildTool ($"fixed-array-store-{outcome}") source ]

        let fixedArrayIndexTools =
            [ for field in [ false; true ] do
                  for panics in [ false; true ] do
                      let receiver = if field then "holder.Values" else "values"
                      let index = if panics then 1 else 0

                      let source =
                          common
                          + $"""
struct Holder {{ Values: [i32; 1]; }}
func Make(): [i32; 1] {{ WriteMarker(82); return [42]; }}
func Index(): usize {{ WriteMarker(73); return {index}; }}
export func Main(): i32
{{
    use guard = Resource {{ Marker: 85 }};
    defer {{ WriteMarker(68); }}
    let values = Make();
    let holder = Holder {{ Values: values }};
    let index = Index();
    return {receiver}[index];
}}
"""

                      yield panics, buildTool ($"fixed-array-index-{field}-{panics}") source ]

        let matchCleanupTools =
            [ for panics in [ false; true ] do
                  let choose = if panics then "true" else "false"

                  let source =
                      common
                      + $"""
func ConsumeMatched(take value: Resource): i32 {{ value.Close(); return 42; }}
func Run(choose: bool): i32
{{
    use value = Resource {{ Marker: 82 }};
    let result = match choose {{ true if panic => 0, _ => ConsumeMatched(take value), }};
    return result;
}}
export func Main(): i32 {{ return Run({choose}); }}
"""

                  yield panics, buildTool ($"match-cleanup-{panics}") source ]

        let operandExitTools =
            [ for panics in [ false; true ] do
                  for shape in
                      [ "array"
                        "tuple"
                        "call"
                        "take"
                        "fresh"
                        "callable-exit"
                        "callable-producer"
                        "literal-producer"
                        "bounds-exit"
                        "move" ] do
                      let body =
                          match shape with
                          | "array" -> "let values = [First(), Later()];"
                          | "tuple" -> "let values = (First(), Later());"
                          | "call" -> "let value = Pair(First(), Later());"
                          | "take" -> "let value = Consume(take guard, Later());"
                          | "fresh" -> "let value = Consume(MakeResource(), Later());"
                          | "callable-exit" ->
                              "let later: func(): i32 fails E = Later; let value = Consume(MakeResource(), later());"
                          | "callable-producer" ->
                              "let maker: func(): Resource [noalloc, no_panic, no_trap] = MakeResource; use value = (maker(), Later()).0;"
                          | "literal-producer" -> "use value = (Resource { Marker: 66 }, Later()).0;"
                          | "bounds-exit" ->
                              "let values = [42]; let index: usize = 1; use value = (MakeResource(), values[index]).0;"
                          | _ -> "let value = ConsumeMove(Make(), Later());"

                      let exit = if panics then "panic;" else "fail E.Bad;"

                      let source =
                          common
                          + $"""
enum E {{ Bad }}
@move_only struct Payload {{ Value: i32; }}
func Make(): Payload [noalloc, no_panic, no_trap]
{{
    WriteMarker(67);
    return Payload {{ Value: 42 }};
}}
func First(): i32 [noalloc, no_panic, no_trap] {{ WriteMarker(67); return 42; }}
func MakeResource(): Resource [noalloc, no_panic, no_trap] {{ WriteMarker(67); return Resource {{ Marker: 66 }}; }}
func Later(): i32 fails E {{ WriteMarker(70); {exit} }}
func Pair(first: i32, second: i32): i32 {{ return first; }}
func Consume(take value: Resource, second: i32): i32 {{ value.Close(); return second; }}
func ConsumeMove(value: Payload, second: i32): i32 {{ return value.Value; }}
func Run(): i32 fails E
{{
    use guard = Resource {{ Marker: 85 }};
    defer {{ WriteMarker(68); }}
    {body}
    return 0;
}}
export func Main(): i32 {{ return Run() catch {{ .Bad => 42, }}; }}
"""

                      if
                          List.contains
                              shape
                              [ "take"
                                "fresh"
                                "callable-exit"
                                "callable-producer"
                                "literal-producer"
                                "bounds-exit" ]
                      then
                          match tryBuildTool ($"operand-{shape}-{panics}") source with
                          | Error(UserDiagnostics diagnostics) ->
                              Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM173")
                          | Error problem -> failwithf "unexpected owning argument rejection for %s: %A" shape problem
                          | Ok _ -> failwithf "unentered owning argument was accepted for %s" shape
                      else
                          let artifact = buildTool ($"operand-{shape}-{panics}") source
                          yield panics, shape, artifact ]

        let listAdd =
            buildTool
                "list-add"
                (common
                 + """
func RecoverAdd(take failure: Rejected[Resource,AllocError])
{
    failure.Value.Close();
    return;
}

func Run(using policy: ResourceDischarge, in storage: Allocator): i32 fails AllocError
{
    use items = List[Resource].Create(0);
    items.Add(Resource { Marker: 65 }) catch { failure => RecoverAdd(take failure), };
    return 42;
}

export func Main(in storage: Allocator): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let listFailure =
            buildTool
                "list-failure"
                (common
                 + """
enum E { Bad }

func Fail(take incoming: List[Resource]): i32 fails E
{
    use items = OwnedArray[Resource].FromList(take incoming);
    fail E.Bad;
}

func Run(using policy: ResourceDischarge, in storage: Allocator): i32 fails AllocError
{
    use items = List[Resource].Create(2);
    items.AddReserved(Resource { Marker: 65 });
    items.AddReserved(Resource { Marker: 66 });
    return Fail(take items) catch { .Bad => 42, };
}

export func Main(in storage: Allocator): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let listPartial =
            buildTool
                "list-partial"
                (common
                 + """
func Run(using policy: ResourceDischarge, in storage: Allocator): i32 fails AllocError
{
    use items = List[Resource].Create(3);
    items.AddReserved(Resource { Marker: 65 });
    items.AddReserved(Resource { Marker: 66 });
    items.AddReserved(Resource { Marker: 67 });
    for value in take items
    {
        value.Close();
        break;
    }
    return 42;
}

export func Main(in storage: Allocator): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let listPanic =
            buildTool
                "list-panic"
                (common
                 + """
func Run(using policy: ResourceDischarge, in storage: Allocator): i32 fails AllocError
{
    use items = List[Resource].Create(2);
    items.AddReserved(Resource { Marker: 65 });
    items.AddReserved(Resource { Marker: 66 });
    panic;
}

export func Main(in storage: Allocator): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let ownedPartial =
            buildTool
                "owned-partial"
                (common
                 + """
func Initialize(index: usize): Resource
{
    if index == 0 { return Resource { Marker: 65 }; }
    if index == 1 { return Resource { Marker: 66 }; }
    return Resource { Marker: 67 };
}

func Run(using policy: ResourceDischarge, in storage: Allocator): i32 fails AllocError
{
    use items = OwnedArray[Resource].Create(3, Initialize);
    for value in take items
    {
        value.Close();
        break;
    }
    return 42;
}

export func Main(in storage: Allocator): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let fixedPartial =
            buildTool
                "fixed-partial"
                (common
                 + """
func Values(): [Resource; 3]
{
    return [Resource { Marker: 65 }, Resource { Marker: 66 }, Resource { Marker: 67 }];
}

func Run(take items: [Resource; 3], using policy: ResourceDischarge): i32
{
    for value in take items
    {
        value.Close();
        break;
    }
    return 42;
}

export func Main(): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(take Values(), policy: policy);
}
                 """)

        let constructionSources =
            [ for count, prefix, expected in
                  [ 0, 0, (42, "Z")
                    3, 0, (101, "Z")
                    3, 1, (101, "AZ")
                    3, 2, (101, "BAZ")
                    3, 3, (42, "CBAZ") ] do
                  let source =
                      $"""
func Initialize(index: usize): Resource
{{
    if index == {prefix} {{ panic; }}
    if index == 0 {{ return Resource {{ Marker: 65 }}; }}
    if index == 1 {{ return Resource {{ Marker: 66 }}; }}
    return Resource {{ Marker: 67 }};
}}
func Run(using policy: ResourceDischarge, in storage: Allocator): i32 fails AllocError
{{
    use outer = Resource {{ Marker: 90 }};
    use items = OwnedArray[Resource].Create({count}, Initialize);
    return 42;
}}
export func Main(in storage: Allocator): i32
{{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch {{ _ => 0, }};
}}
"""

                  yield $"owned-prefix-{count}-{prefix}", source, expected ]

            @ [ "owned-allocation-rejection",
                """
func Initialize(index: usize): Resource
{
    WriteMarker(73);
    return Resource { Marker: 65 };
}
func Run(using policy: ResourceDischarge, in storage: Allocator): i32 fails AllocError
{
    use outer = Resource { Marker: 90 };
    use items = OwnedArray[Resource].Create(18446744073709551615, Initialize);
    return 0;
}
export func Main(in storage: Allocator): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 42, };
}
""",
                (42, "Z")
                "small-zero-capacity",
                """
func Run(using policy: ResourceDischarge): i32
{
    use outer = Resource { Marker: 90 };
    use items = SmallList[Resource, 0].Create();
    items.Add(Resource { Marker: 65 }) catch { failure => Recover(take failure), };
    return 42;
}
export func Main(): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy);
}
""",
                (42, "AZ") ]

        let constructionSources =
            constructionSources
            @ [ for tuple in [ false; true ] do
                    for panics in [ false; true ] do
                        let payload = "Stored"

                        let declaration =
                            if tuple then
                                "type Stored = (List[i32], i32);"
                            else
                                "struct Stored { Items: List[i32]; }"

                        let value =
                            if tuple then
                                "(take inner, 0)"
                            else
                                "Stored { Items: take inner }"

                        let terminal = if panics then "if index == 1 { panic; }" else ""

                        let source =
                            $"""
{declaration}
func AbortPayload(): {payload} {{ panic; }}
func Make(in storage: Allocator): {payload} fails AllocError
{{
    let inner = List[i32].Create(1);
    return {value};
}}
func Initialize(index: usize, in storage: Allocator): {payload}
{{
    {terminal}
    return Make() catch {{ _ => AbortPayload(), }};
}}
func Run(in storage: Allocator): i32 fails AllocError
{{
    use outer = Resource {{ Marker: 90 }};
    let items = OwnedArray[{payload}].Create(2, [storage] |index| Initialize(index, in: storage));
    return 42;
}}
export func Main(in storage: Allocator): i32
{{
    return Run() catch {{ _ => 0, }};
}}
"""

                        yield $"owned-storage-{tuple}-{panics}", source, ((if panics then 101 else 42), "Z") ]

        for name, body in [ "empty", ""; "break", "break;"; "continue", "continue;" ] do
            let leakingSource =
                $"""
func Run(using policy: ResourceDischarge): i32
{{
    use items = SmallList[Resource, 3].Create();
    Add(change items, 71);
    for value in take items {{ {body} }}
    return 42;
}}

export func Main(): i32
{{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy);
}}
"""

            match tryBuildTool ("leak-" + name) (common + leakingSource) with
            | Error _ -> ()
            | Ok _ -> failwith $"MustDrop for payload escaped through {name} body"

        let run path =
            let start =
                ProcessStartInfo(
                    path,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                )

            use childProcess = Process.Start start
            let output = childProcess.StandardOutput.ReadToEnd()
            childProcess.StandardError.ReadToEnd() |> ignore
            childProcess.WaitForExit()
            childProcess.ExitCode, output

        for explicit in [ false; true ] do
            for reversed in [ false; true ] do
                for panics in [ false; true ] do
                    let application = if explicit then "Dispatch[Cell]" else "Dispatch"
                    let terminal = if panics then "panic;" else "fail E.Bad;"
                    let callback = "|item| { WriteMarker(67); return item.Value; }"

                    let arguments =
                        if reversed then
                            $"action: {callback}, value: FailCell(), later: Later()"
                        else
                            $"value: FailCell(), action: {callback}, later: Later()"

                    let source =
                        common
                        + $"""
enum E {{ Bad }}
struct Cell {{ Value: i32; }}
func FailCell(): Cell fails E {{ WriteMarker(70); {terminal} }}
func Later(): i32 {{ WriteMarker(76); return 0; }}
func Dispatch[T](value: T, func action(T): i32, later: i32): i32 {{ return action(value); }}
func Run(): i32 fails E {{
    use guard = Resource {{ Marker: 82 }};
    return {application}({arguments});
}}
export func Main(): i32 {{ return Run() catch {{ .Bad => 42, }}; }}
"""

                    let artifact =
                        buildTool ($"inference-pre-entry-{explicit}-{reversed}-{panics}") source
                    // F is the failed argument and R is the armed caller cleanup.
                    // Neither later argument L nor callback body C may execute.
                    Assert.Equal(((if panics then 101 else 42), "FR"), run artifact.ExecutablePath)

        Assert.Equal((42, "BACFED"), run normal.ExecutablePath)

        for fails, artifact in capturedTakeTools do
            Assert.Equal((42, if fails then "FHR" else "FCR"), run artifact.ExecutablePath)

        for panics, artifact in closureAbandonTools do
            Assert.Equal(((if panics then 101 else 42), "R"), run artifact.ExecutablePath)

        Assert.Equal((42, "R"), run closureStorageAbandon.ExecutablePath)

        for panics, artifact in matchCleanupTools do
            Assert.Equal(((if panics then 101 else 42), "R"), run artifact.ExecutablePath)

        for panics, artifact in fixedArrayIndexTools do
            Assert.Equal(((if panics then 101 else 42), "RIDU"), run artifact.ExecutablePath)

        for outcome, artifact in fixedArrayStoreTools do
            let code = if outcome = "success" then 42 else 101

            let trace =
                if outcome = "bounds" || outcome = "overflow" then
                    "IDU"
                else
                    "IVDU"

            Assert.Equal((code, trace), run artifact.ExecutablePath)

        for name, source, expected in resourceReplacementSources do
            let artifact = buildTool name source
            Assert.Equal(expected, run artifact.ExecutablePath)

        for name, source, expected in constructionSources do
            let artifact = buildTool name (common + source)
            Assert.Equal(expected, run artifact.ExecutablePath)

        // Byte-count overflow requires a nonzero-sized payload.
        for name, source, expected in
            constructionSources
            |> List.filter (fun (name, _, _) -> name <> "owned-allocation-rejection") do
            let zeroSized =
                (common + source)
                    .Replace("Marker: i32;", "Marker: [i32; 0];")
                    .Replace("WriteMarker(self.Marker)", "WriteMarker(82)")
                    .Replace("Marker: 65", "Marker: []")
                    .Replace("Marker: 66", "Marker: []")
                    .Replace("Marker: 67", "Marker: []")
                    .Replace("Marker: 90", "Marker: []")
                    .Replace("Marker: marker", "Marker: []")

            let artifact = buildTool (name + "-zero-sized") zeroSized
            Assert.Equal((fst expected, String.replicate (snd expected).Length "R"), run artifact.ExecutablePath)

        Assert.Equal((42, "IKJ"), run forCleanup.ExecutablePath)
        Assert.Equal((42, "HG"), run failure.ExecutablePath)
        Assert.Equal((42, "BA"), run listReturn.ExecutablePath)
        Assert.Equal((101, "BADU"), run reservationPanic.ExecutablePath)
        let trapCode, trapOutput = run deliberateTrap.ExecutablePath
        Assert.NotEqual(0, trapCode)
        Assert.NotEqual(101, trapCode)
        Assert.Equal("", trapOutput)

        for panics, shape, artifact in operandExitTools do
            let expectedTrace = if shape = "take" then "FDU" else "CFDU"
            Assert.Equal(((if panics then 101 else 42), expectedTrace), run artifact.ExecutablePath)

        Assert.Equal((42, "A"), run listAdd.ExecutablePath)
        Assert.Equal((42, "BA"), run listFailure.ExecutablePath)
        Assert.Equal((42, "ACB"), run listPartial.ExecutablePath)
        Assert.Equal((42, "ACB"), run ownedPartial.ExecutablePath)
        Assert.Equal((42, "ACB"), run fixedPartial.ExecutablePath)
        let panicCode, panicOutput = run panic.ExecutablePath
        Assert.NotEqual(0, panicCode)
        Assert.Equal("HG", panicOutput)
        Assert.Equal((101, "U"), run arithmeticUse.ExecutablePath)
        Assert.Equal((101, "D"), run arithmeticDefer.ExecutablePath)

        for artifact in negationPanics do
            Assert.Equal((101, "DU"), run artifact.ExecutablePath)

        for artifact, expected in booleanOwnership do
            Assert.Equal(expected, run artifact.ExecutablePath)

        for artifact in comparisonPanics do
            Assert.Equal((101, "DU"), run artifact.ExecutablePath)

        let listPanicCode, listPanicOutput = run listPanic.ExecutablePath
        Assert.NotEqual(0, listPanicCode)
        Assert.Equal("BA", listPanicOutput)


        let model = Path.Combine(root, "Resource.Model")
        Directory.CreateDirectory(Path.Combine(model, "src")) |> ignore
        let modelSource = Path.Combine(model, "src", "model.buk")

        File.WriteAllText(
            modelSource,
            common
                .Replace("module Main;", "module Resource.Model;")
                .Replace("@must_drop struct Resource", "@must_drop export struct Resource")
                .Replace("@cleanup func Close", "@cleanup export func Close")
                .Replace("enum ResourceDischarge", "export enum ResourceDischarge")
                .Replace("func WriteMarker", "export func WriteMarker")
                .Replace("func Recover(", "export func Recover(")
        )

        File.WriteAllText(
            Path.Combine(model, "buk.toml"),
            $"[package]\nname = \"resourcemodel\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = {{ path = \"../Std.Kernel\" }}\nmemory = {{ path = \"../Std.Memory\" }}\n[unsafe]\nraw_ffi = \"audited\"\nraw_ffi_modules = [\"Resource.Model\"]\n{nativeManifest}"
        )

        let sourceFreeSources =
            resourceReplacementSources
            |> Seq.filter (fun (name, _, _) -> name.EndsWith("-armed", StringComparison.Ordinal))
            |> Seq.map (fun (name, source, expected) ->
                name,
                "module Main; import Std.Kernel.{CapacityError, Discharge, From, Option, Rejected}; import Std.Memory.{BoundsError}; import Resource.Model.{Resource, ResourceDischarge, WriteMarker, Recover};\n"
                + source.Substring(source.IndexOf("union Exit", StringComparison.Ordinal)),
                expected)
            |> Seq.append (
                constructionSources
                |> Seq.map (fun (name, source, expected) ->
                    name,
                    "module Main; import Std.Kernel.{CapacityError, Discharge, From, Option, Rejected}; import Std.Memory.{BoundsError}; import Resource.Model.{Resource, ResourceDischarge, WriteMarker, Recover};\n"
                    + source,
                    expected)
            )
            |> Seq.toList

        let app = Path.Combine(root, "source-free-app")
        Directory.CreateDirectory(Path.Combine(app, "src")) |> ignore
        let appSource = Path.Combine(app, "src", "main.buk")
        let _, firstSource, firstExpected = sourceFreeSources.Head
        File.WriteAllText(appSource, firstSource)
        let manifest = Path.Combine(app, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"resourceconsumer\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nkernel = { path = \"../Std.Kernel\" }\nmemory = { path = \"../Std.Memory\" }\nmodel = { path = \"../Resource.Model\" }\n"
        )

        Service.grantResolvedAuthority manifest [ "resourcemodel"; "Buk.Std.Kernel"; "Buk.Std.Memory" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "source-free-out")
        let published = Service.build manifest output |> Helpers.get
        Assert.Equal(firstExpected, run published.ExecutablePath)

        for path in
            [ modelSource
              appSource
              Path.Combine(root, "Std.Kernel", "src", "kernel.buk")
              Path.Combine(root, "Std.Memory", "src", "memory.buk") ] do
            Assert.StartsWith(Path.GetFullPath(root) + string Path.DirectorySeparatorChar, Path.GetFullPath path)
            File.Delete path
            Assert.False(File.Exists path)

        let packages =
            [ "Buk.Std.Kernel", [ "CapacityError"; "From"; "Option"; "Rejected" ]
              "Buk.Std.Memory", [ "BoundsError" ]
              "resourcemodel", [ "Resource"; "ResourceDischarge"; "WriteMarker"; "Recover" ] ]
            |> List.map (fun (package, names) ->
                StableKey.create package |> Helpers.get, Path.Combine(output, package + ".bki"), names)

        let host = Target.admittedHost () |> Helpers.get

        for source, code in
            [ firstSource
                  .Replace("using policy: ResourceDischarge", "using policy: bool")
                  .Replace("let policy = ResourceDischarge.Policy", "let policy = true"),
              "SEM227"
              firstSource
                  .Replace(
                      "using policy: ResourceDischarge",
                      "using policy: ResourceDischarge, using second: ResourceDischarge"
                  )
                  .Replace("Run(policy: policy)", "Run(policy: policy, second: policy)"),
              "SEM145" ] do
            match
                Service.compilePublishedSourceFree host (SourceFileId.create 1) (Encoding.UTF8.GetBytes source) packages
            with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = code)
            | result -> failwithf "expected source-free discharge rejection %s, got %A" code result

        let native: NativeLinkInput =
            { Dependency = "system"
              Id = "c"
              Kind = SystemLibrary
              Path = None
              SdkName = Some(if OperatingSystem.IsWindows() then "ucrt.lib" else "c")
              Identity = ContentHash.ofBytes (Encoding.UTF8.GetBytes nativeManifest) }

        for name, source, expected in sourceFreeSources do
            let compiled =
                Service.compilePublishedSourceFree host (SourceFileId.create 1) (Encoding.UTF8.GetBytes source) packages
                |> Helpers.get

            let objectPath = Path.Combine(output, name + ".obj")
            File.WriteAllBytes(objectPath, compiled.Artifact.ObjectBytes)
            let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"
            let executable = Path.Combine(output, name + ".exe")

            let plan =
                Buk.Compiler.Service.createLinkPlanManyWithNative
                    host
                    (Helpers.nativeLinker ())
                    (objectPath
                     :: ([ "Buk.Std.Kernel"; "Buk.Std.Memory"; "resourcemodel" ]
                         |> List.map (fun package -> Path.Combine(output, package + extension))))
                    executable
                    [ native ]
                    [ NativeInput native.Id ]
                    { Payloads = [] }
                |> Helpers.get
                |> Buk.Compiler.Service.verifyLinkPlan
                |> Helpers.get
                |> LinkPlan.value

            let start =
                ProcessStartInfo(
                    plan.LinkerPath,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                )

            plan.Arguments |> List.iter start.ArgumentList.Add
            use link = Process.Start start
            link.WaitForExit()
            Assert.True(link.ExitCode = 0, link.StandardOutput.ReadToEnd() + link.StandardError.ReadToEnd())
            Assert.Equal(expected, run executable)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``bounded and fixed owned collection identities are admitted``() =
        let root =
            Helpers.tempKernelSourcePackage
                """module Main;
union Option[T] { None, Some(T) }
enum CapacityError { Full }
struct Rejected[T,E] { Value: T; Error: E; }
func Ignore() { return; }
func Run(in storage: Allocator): i32 fails AllocError
{
    var small = SmallList[i32, 4].Create();
    small.Add(10) catch { _ => Ignore(), };
    small.Add(11) catch { _ => Ignore(), };
    small.Add(21) catch { _ => Ignore(), };
    let smallFound = match small.GetChecked(2) { .None => 0, .Some(value) => value, };
    var smallTotal: i32 = 0;
    for value in small { smallTotal = smallTotal + value; }
    var values = List[i32].Create(2);
    values.AddReserved(19);
    values.AddReserved(23);
    let owned = OwnedArray[i32].FromList(take values);
    let ownedFound = match owned.GetChecked(1) { .None => 0, .Some(value) => value, };
    var total: i32 = 0;
    for value in owned { total = total + value; }
    if small.IsEmpty() { return 0; }
    if small.Count() != 3 { return 0; }
    if small.Capacity() != 4 { return 0; }
    if smallFound != 21 { return 0; }
    if owned.IsEmpty() { return 0; }
    if owned.Count() != 2 { return 0; }
    if ownedFound != 23 { return 0; }
    return total;
}
export func Main(in storage: Allocator): i32
{
    return Run() catch { _ => 0, };
}
"""

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``fixed arrays use direct shared iteration``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } export func Main(): i32 { let values = [20, 22]; var total = 0; for value in values { total = total + value; } return total; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``fixed arrays expose mutable and consuming iteration``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } export func Main(): i32 { var values = [Cell { Value: 19 }, Cell { Value: 21 }]; for value in values.Mut() { value.Value = value.Value + 1; } var total = 0; for value in take values { total = total + value.Value; } return total; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``SmallList Add rejects capacity overflow``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } enum CapacityError { Full } struct Rejected[T,E] { Value: T; Error: E; } struct Holder { Items: SmallList[i32, 2]; } func Ignore() { return; } func Mark(change value: bool) { value = true; return; } export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(7) catch { _ => Ignore(), }; var rejected = false; items.Add(42) catch { _ => Mark(change rejected), }; items.Clear(); items.Add(42) catch { _ => Ignore(), }; let removed = match items.Remove(0) { .None => 0, .Some(value) => value, }; var source = SmallList[i32, 3].Create(); source.Add(10) catch { _ => Ignore(), }; source.Add(11) catch { _ => Ignore(), }; source.Add(21) catch { _ => Ignore(), }; var iter = source.IntoIter(); let first = match iter.Next() { .None => 0, .Some(value) => value, }; let second = match iter.Next() { .None => 0, .Some(value) => value, }; let third = match iter.Next() { .None => 0, .Some(value) => value, }; var holder = Holder { Items: SmallList[i32, 2].Create() }; holder.Items.Add(42) catch { _ => Ignore(), }; let nested = match holder.Items.Remove(0) { .None => 0, .Some(value) => value, }; holder.Items.Clear(); if rejected { if items.IsEmpty() { if holder.Items.IsEmpty() { if nested == removed { if first + second + third == removed { return removed; } } } } } return 0; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``SmallList Set preserves move-only ownership on success and rejection``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } enum CapacityError { Full } enum BoundsError { OutOfBounds } struct Rejected[T,E] { Value: T; Error: E; } @move_only struct Payload { Value: i32; } func Ignore() { return; } func Recover(take failure: Rejected[Payload,BoundsError]): Payload { return take failure.Value; } export func Main(): i32 { var items = SmallList[Payload, 1].Create(); items.Add(Payload { Value: 11 }) catch { _ => Ignore(), }; let replaced = items.Set(0, Payload { Value: 31 }) catch { failure => Recover(take failure), }; let current = match items.GetChecked(0) { .None => 0, .Some(value) => value.Value, }; let rejected = items.Set(1, Payload { Value: 42 }) catch { failure => Recover(take failure), }; let unchanged = match items.GetChecked(0) { .None => 0, .Some(value) => value.Value, }; if replaced.Value == 11 { if current == 31 { if rejected.Value == 42 { if unchanged == 31 { return 42; } } } } return 0; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``OwnedArray Set preserves move-only ownership on success and rejection``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } enum BoundsError { OutOfBounds } struct Rejected[T,E] { Value: T; Error: E; } @move_only struct Payload { Value: i32; } func Recover(take failure: Rejected[Payload,BoundsError]): Payload { return take failure.Value; } func Run(in storage: Allocator): i32 fails AllocError { var source = List[Payload].Create(1); source.AddReserved(Payload { Value: 11 }); var items = OwnedArray[Payload].FromList(take source); let replaced = items.Set(0, Payload { Value: 31 }) catch { failure => Recover(take failure), }; let rejected = items.Set(1, Payload { Value: 42 }) catch { failure => Recover(take failure), }; let current = match items.GetChecked(0) { .None => 0, .Some(value) => value.Value, }; if replaced.Value == 11 { if rejected.Value == 42 { if current == 31 { return 42; } } } return 0; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``owned collection allocation rejects byte-count overflow``() =
        let sources =
            [ "module Main; func Run(in storage: Allocator): i32 fails AllocError { let values = List[i32].Create(18446744073709551615); return 0; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 42, }; }"
              "module Main; func Initialize(index: usize): i32 { return 0; } func Run(in storage: Allocator): i32 fails AllocError { let values = OwnedArray[i32].Create(18446744073709551615, Initialize); return 0; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 42, }; }" ]

        for index, source in sources |> List.indexed do
            let root = Helpers.tempKernelSourcePackage source

            let artifact =
                match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
                | Ok artifact -> artifact
                | Error error -> failwith $"source {index}: {error}"

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``List AddReserved reservation violation enters controlled Panic``() =
        let root =
            Helpers.tempSourcePackage
                """module Main;
func Run(in storage: Allocator): i32 fails AllocError
{
    var values = List[i32].Create(0);
    values.AddReserved(42);
    return 0;
}

export func Main(in storage: Allocator): i32
{
    return Run() catch { _ => 42, };
}
"""

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(101, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``owned collections reclaim nested storage owners``() =
        let sources =
            [ "module Main; union Option[T] { None, Some(T) } func Run(in storage: Allocator): i32 fails AllocError { var outer = List[List[i32]].Create(3); var first = List[i32].Create(1); first.AddReserved(42); var second = List[i32].Create(1); second.AddReserved(1); var third = List[i32].Create(1); third.AddReserved(2); outer.AddReserved(take first); outer.AddReserved(take second); outer.AddReserved(take third); return 42; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
              "module Main; union Option[T] { None, Some(T) } func Run(in storage: Allocator): i32 fails AllocError { var source = List[List[i32]].Create(3); var first = List[i32].Create(1); first.AddReserved(42); var second = List[i32].Create(1); second.AddReserved(1); var third = List[i32].Create(1); third.AddReserved(2); source.AddReserved(take first); source.AddReserved(take second); source.AddReserved(take third); var outer = OwnedArray[List[i32]].FromList(take source); return 42; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
              "module Main; union Option[T] { None, Some(T) } func Run(in storage: Allocator): i32 fails AllocError { var outer = SmallList[List[i32], 2].Create(); return 42; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
              "module Main; union Option[T] { None, Some(T) } func Run(in storage: Allocator): i32 fails AllocError { let first = List[i32].Create(1); let second = List[i32].Create(1); let outer: [List[i32]; 2] = [take first, take second]; return 42; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }" ]

        for index, source in sources |> List.indexed do
            let root = Helpers.tempSourcePackage source

            let artifact =
                match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
                | Ok artifact -> artifact
                | Error error -> failwith $"source {index}: {error}"

            let marker =
                if index < 2 then
                    "reclaim_element_remaining"
                else
                    "reclaim_inline_element"

            Assert.Contains(marker, artifact.LlvmText)
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``bounded and fixed owned collections expose checked mutable views``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } enum CapacityError { Full } struct Rejected[T,E] { Value: T; Error: E; } struct Cell { Value: i32; } func Ignore() { return; } func Write(cell: MutView[Cell], value: i32): i32 { cell.Value = value; return cell.Value; } func Run(in storage: Allocator): i32 fails AllocError { var small = SmallList[Cell, 2].Create(); small.Add(Cell { Value: 1 }) catch { _ => Ignore(), }; small.Add(Cell { Value: 2 }) catch { _ => Ignore(), }; let left = match small.GetMutChecked(1) { .None => 0, .Some(cell) => Write(cell, 20), }; var values = List[Cell].Create(1); values.AddReserved(Cell { Value: 1 }); var owned = OwnedArray[Cell].FromList(take values); let right = match owned.GetMutChecked(0) { .None => 0, .Some(cell) => Write(cell, 22), }; return left + right; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``fixed-array index evaluates receiver then index exactly once``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Make(change trace: i32): [i32; 1] { trace = trace * 10 + 1; return [42]; } func Index(change trace: i32): usize { trace = trace * 10 + 2; return 0; } export func Main(): i32 { var trace = 0; let result = Make(change trace)[(Index(change trace) + 0)]; if trace == 12 { return result; } return 1; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``OwnedArray Create initializes once in ascending order``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } func Initialize(change next: usize, index: usize): i32 { if index != next { return 0; } next = next + 1; return 13; } func Run(in storage: Allocator): i32 fails AllocError { var next: usize = 0; var items = OwnedArray[i32].Create(3, |index| Initialize(change next, index)); let empty = OwnedArray[i32].Create(0, |index| Initialize(change next, index)); var total = 0; for item in take items { total = total + item; } if next != 3 { return 0; } return total + 3; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
