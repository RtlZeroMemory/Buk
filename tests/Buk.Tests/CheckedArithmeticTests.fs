namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.Text
open System.Threading
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

type CheckedArithmeticTests() =
    let build source =
        let root = Helpers.tempSourcePackage source

        Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
        |> Helpers.get

    [<Fact; Trait("Category", "Native")>]
    member _.``ordinary integer operators are checked across admitted widths``() =
        let source =
            "module Main; func Ops(i32 left, i32 right): i32 { let added = left + right; let restored = added - right; let multiplied = restored * 2; let divided = multiplied / 2; let remainder = divided % 5; if remainder != 2 { return 0; } return divided; } func I64(i64 left, i64 right): i64 { return left + right; } func U8(u8 left, u8 right): u8 { return left + right; } func U16(u16 left, u16 right): u16 { return left + right; } func U32(u32 left, u32 right): u32 { return left + right; } func USize(usize left, usize right): usize { return left + right; } export func Main(): i32 { if I64(20, 22) != 42 { return 0; } if U8(20, 22) != 42 { return 0; } if U16(20, 22) != 42 { return 0; } if U32(20, 22) != 42 { return 0; } if USize(20, 22) != 42 { return 0; } return Ops(42, 2); }"

        let artifact = build source
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        for intrinsic in
            [ "llvm.sadd.with.overflow.i32"
              "llvm.sadd.with.overflow.i64"
              "llvm.uadd.with.overflow.i8"
              "llvm.uadd.with.overflow.i16"
              "llvm.uadd.with.overflow.i32"
              "llvm.uadd.with.overflow.i64"
              "llvm.ssub.with.overflow.i32"
              "llvm.smul.with.overflow.i32" ] do
            Assert.Contains(intrinsic, artifact.LlvmText)

        Assert.Contains("sdiv i32", artifact.LlvmText)
        Assert.Contains("srem i32", artifact.LlvmText)

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("let value: i32 = 2147483647; let ignored = value + 1;")>]
    [<InlineData("let value: u8 = 255; let ignored = value + 1;")>]
    [<InlineData("let value: u16 = 0; let ignored = value - 1;")>]
    [<InlineData("let value: i64 = 3037000500; let ignored = value * value;")>]
    [<InlineData("let value: i32 = 1; let zero: i32 = 0; let ignored = value / zero;")>]
    [<InlineData("let value: u32 = 1; let zero: u32 = 0; let ignored = value / zero;")>]
    [<InlineData("let minimum: i32 = -2147483647 - 1; let ignored = minimum / -1;")>]
    [<InlineData("let minimum: i32 = -2147483647 - 1; let ignored = -minimum;")>]
    [<InlineData("let value: i32 = 1; let zero: i32 = 0; let ignored = value % zero;")>]
    [<InlineData("let minimum: i32 = -2147483647 - 1; let ignored = minimum % -1;")>]
    member _.``exceptional arithmetic exits through controlled Panic``(operation: string) =
        let artifact =
            build $"module Main; export func Main(): i32 {{ {operation} return 0; }}"

        Assert.Equal(101, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``no panic ceiling rejects ordinary checked arithmetic``() =
        let source =
            "module Main; interface Safe { func Value(self): i32 [noalloc, no_panic, no_trap]; } struct Bad { func Value(self): i32 { return 40 + 2; } } conform Bad to Safe; export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM191")
        | Ok _ -> failwith "checked arithmetic exceeded a no_panic ceiling"

    [<Fact; Trait("Category", "MIR")>]
    member _.``checked arithmetic Panic runs armed use and defer cleanup``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; @must_drop struct Guard { i32 Value; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } func Run(i32 maximum): i32 { var marker = 0; use guard = Guard { Value: 1 }; defer { marker = 7; } return maximum + 1; } export func Main(): i32 { return Run(2147483647); }"
            |> Pipeline.value

        let cleanupTarget = ready.Functions |> List.find _.IsCleanup |> _.FunctionId

        let deferTarget =
            ready.Functions
            |> List.find (fun function' ->
                function'.Blocks
                |> List.collect _.Instructions
                |> List.exists (function
                    | MirStoreLocal(_, { Kind = MirInt32Constant 7 }) -> true
                    | _ -> false))
            |> _.FunctionId

        let run =
            ready.Functions
            |> List.find (fun function' ->
                function'.Blocks
                |> List.exists (fun block ->
                    match block.Terminator with
                    | Some(MirCheckedBinary _) -> true
                    | _ -> false))

        let blocks = run.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let starts =
            blocks.Values
            |> Seq.choose (fun block ->
                match block.Terminator with
                | Some(MirCheckedBinary(_, _, _, _, panic)) -> Some panic
                | _ -> None)
            |> Seq.toList

        let rec callsOnPanicPath visiting target blockId =
            if Set.contains blockId visiting then
                false
            else
                let block = blocks[blockId]

                (block.Instructions
                 |> List.exists (function
                     | MirEvaluate { Kind = MirCall(candidate, _) } -> candidate = target
                     | _ -> false))
                || (match block.Terminator with
                    | Some(MirGoto next) -> callsOnPanicPath (Set.add blockId visiting) target next
                    | _ -> false)

        Assert.Contains(starts, callsOnPanicPath Set.empty cleanupTarget)
        Assert.Contains(starts, callsOnPanicPath Set.empty deferTarget)
