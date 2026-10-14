// What this file is:
// Native-domain executable tests for finite enums, flags, integer operators and named methods.
// What it does:
// Builds, links and runs host programs plus source-deleted consumers and raw FFI ingress.
// Why and how:
// Separate collections keep native work parallel without sharing artifact directories.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.Text
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "native")>]
type FiniteScalarNativeTests() =
    let build source =
        let root = Helpers.tempKernelSourcePackage source

        Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
        |> Helpers.get

    let buildFfi (source: string) =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let source =
            source
                .Replace("@link(test) module Main;", "@link(test) module Std.Kernel;")
                .Replace(
                    "import Std.Kernel.{Hash,HashState};",
                    "export opaque HashState: i32; export interface Eq { func Equals(self, other: Self): bool [pure, noalloc]; } export interface Hash requires Self: Eq { func Hash(self, state: HashState): HashState [pure, noalloc]; }"
                )

        let tree = Helpers.parse source
        let moduleName = tree.ModulePath |> List.map _.Text |> String.concat "."

        let authority =
            Ffi.grantRawFfi true "Buk.Std.Kernel" (Set.singleton moduleName) "finite scalar hash oracle"
            |> Helpers.get

        Binding.bindPackageModule
            "Buk.Std.Kernel"
            (Some authority)
            None
            (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
            context
            tree
        |> Result.bind (EntryPoint.validateExecutable builtins)
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> Pipeline.instantiate
        |> Result.bind Pipeline.specialize
        |> Result.bind Pipeline.primitive
        |> Result.bind Pipeline.codegenReady
        |> Helpers.get
        |> Abi.plan (Target.admittedHost () |> Helpers.get)
        |> Helpers.get
        |> Backend.emitInspectedObject Buk.Base.WorkerBudget.shared 1 None System.Threading.CancellationToken.None
        |> Helpers.get

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``represented enum hole is rejected while admitted tags convert natively``() =
        let artifact =
            build
                """module Main;
import Std.Kernel.{NumericConversionError, From};
enum Color: i32 { Red = 1, Blue = 3 }
func Convert[T](value: Color): T requires T: From[Color] { return T.From(value); }
export func Main(): i32 {
    let red = Color.TryFrom(1) catch { _ => Color.Blue, };
    let hole = Color.TryFrom(2) catch { .InvalidDiscriminant => Color.Blue, _ => Color.Red, };
    if red != Color.Red { return 1; }
    if hole != Color.Blue { return 2; }
    if i32.From(red) != 1 { return 3; }
    let converted: i32 = Convert(red);
    if converted != 1 { return 7; }
    let cases = Color.Cases;
    if cases[0] != Color.Red { return 4; }
    if cases[1] != Color.Blue { return 5; }
    let two: usize = 2;
    if Color.Count != two { return 6; }
    return 42;
}"""

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``integer bit shift remainder wrapping saturating and checked methods execute``() =
        let artifact =
            build
                """module Main;
func Next(change index: usize): usize {
    let current = index;
    index = index.WrappingAdd(1);
    return current;
}
export func Main(): i32 {
    let one: i32 = 1;
    let three: u32 = 3;
    let eight: u32 = 8;
    let thirtyTwo: u32 = 32;
    if (one << three) != 8 { return 1; }
    if (8 >> three) != 1 { return 2; }
    let negative: i32 = -8;
    if (negative >> three) != -1 { return 3; }
    let unsignedValue: u8 = 8;
    let unsignedShifted = unsignedValue >> three;
    if i32.From(unsignedShifted) != 1 { return 4; }
    var remainder: i32 = 10;
    remainder %= 4;
    if remainder != 2 { return 5; }
    var bits: i32 = 12;
    bits &= 10;
    if bits != 8 { return 6; }
    bits |= 2;
    if bits != 10 { return 7; }
    bits ^= 8;
    if bits != 2 { return 8; }
    bits <<= 1;
    if bits != 4 { return 9; }
    bits >>= 1;
    if bits != 2 { return 10; }
    if (~one) != -2 { return 11; }
    if one.WrappingAdd(2147483647) != -2147483648 { return 12; }
    if one.SaturatingAdd(2147483647) != 2147483647 { return 13; }
    if one.SaturatingSub(-2147483648) != 2147483647 { return 34; }
    let min: i32 = -2147483648;
    if min.SaturatingSub(one) != -2147483648 { return 35; }
    if one.SaturatingMul(2147483647) != 2147483647 { return 36; }
    let minusOne: i32 = -1;
    if minusOne.SaturatingMul(-2147483648) != 2147483647 { return 37; }
    let minusTwo: i32 = -2;
    if minusTwo.SaturatingMul(2147483647) != -2147483648 { return 44; }
    let zeroBits: i32 = 0;
    if zeroBits.TrailingZeros() != 32 { return 43; }
    const Saturated: i32 = 1;
    const SaturatedMax: i32 = 2147483647;
    const FoldedSaturating = Saturated.SaturatingAdd(SaturatedMax);
    if FoldedSaturating != 2147483647 { return 38; }
    let count: u32 = 1;
    let unsignedWide: u32 = 1;
    if (unsignedWide << count) != 2 { return 39; }
    let high: u8 = 128;
    let unsignedRight = high >> count;
    if i32.From(unsignedRight) != 64 { return 40; }
    let discarded: u8 = 129;
    let leftDiscard = discarded << count;
    if i32.From(leftDiscard) != 2 { return 41; }
    let checked = one.CheckedAdd(2);
    let overflow = one.CheckedAdd(2147483647);
    let sum = match checked { .Some(value) => value, .None => 0, };
    let none = match overflow { .Some(_) => 0, .None => 1, };
    if sum != 3 { return 14; }
    if none != 1 { return 15; }
    if one.LeadingZeros() != 31 { return 16; }
    if one.TrailingZeros() != 0 { return 17; }
    if one.PopCount() != 1 { return 18; }
    if one.RotateLeft(thirtyTwo) != 1 { return 19; }
    if one.RotateRight(eight) != 16777216 { return 20; }
    let raw: i32 = 16909060;
    let swapped = raw.ByteSwap();
    if swapped != 67305985 { return 21; }
    let little = raw.ToLittleEndianBytes();
    if i32.From(little[0]) != 4 { return 22; }
    if i32.From(little[1]) != 3 { return 23; }
    if i32.From(little[2]) != 2 { return 24; }
    if i32.From(little[3]) != 1 { return 25; }
    if i32.FromLittleEndianBytes(little) != raw { return 26; }
    let big = raw.ToBigEndianBytes();
    if i32.From(big[0]) != 1 { return 27; }
    if i32.FromBigEndianBytes(big) != raw { return 28; }
    var values = [0, 0, 0];
    var index: usize = 0;
    values[Next(change index)] |= 1;
    values[Next(change index)] |= 2;
    if values[0] != 1 { return 29; }
    if values[1] != 2 { return 30; }
    if values[2] != 0 { return 31; }
    if index != 2 { return 32; }
    const Folded: i32 = 40;
    const Added: i32 = 2;
    const Answer = Folded.WrappingAdd(Added);
    if Answer != 42 { return 33; }
    return 42;
}"""

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``remaining integer widths wrapping negation and checked division execute``() =
        let artifact =
            build
                """module Main;
export func Main(): i32 {
    let count: u32 = 1;
    let wide: i64 = 1;
    if (wide << count) != 2 { return 1; }
    let bits: u16 = 8;
    let expectedBits: u16 = 4;
    if (bits >> count) != expectedBits { return 2; }
    let mask: u32 = 12;
    let ten: u32 = 10;
    let eightMask: u32 = 8;
    if (mask & ten) != eightMask { return 3; }
    let size: usize = 1;
    let expectedSize: usize = 2;
    if (size << count) != expectedSize { return 4; }
    let min: i32 = -2147483648;
    if min.WrappingNeg() != min { return 5; }
    let one: i32 = 1;
    let zero: i32 = 0;
    let noneZero = match one.CheckedDiv(zero) { .Some(_) => 0, .None => 1, };
    if noneZero != 1 { return 6; }
    let minusOne: i32 = -1;
    let noneOverflow = match min.CheckedDiv(minusOne) { .Some(_) => 0, .None => 1, };
    if noneOverflow != 1 { return 7; }
    let quotient = match one.CheckedDiv(one) { .Some(value) => value, .None => 0, };
    if quotient != 1 { return 8; }
    let invalidCount: u32 = 32;
    let noneShift = match one.CheckedShl(invalidCount) { .Some(_) => 0, .None => 1, };
    if noneShift != 1 { return 9; }
    return 42;
}"""

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("let value: i32 = 1; let count: u32 = 32; let ignored = value << count;")>]
    [<InlineData("let value: u8 = 1; let count: u32 = 8; let ignored = value >> count;")>]
    [<InlineData("let value: i32 = 1; let count: u32 = 33; let ignored = value << count;")>]
    [<InlineData("var value: i32 = 1; let count: u32 = 32; value <<= count;")>]
    [<InlineData("var value: u16 = 1; let count: u32 = 16; value >>= count;")>]
    [<InlineData("let value: i64 = 1; let count: u32 = 64; let ignored = value << count;")>]
    [<InlineData("let value: usize = 1; let count: u32 = 64; let ignored = value << count;")>]
    member _.``out of width shifts panic before native evaluation``(operation: string) =
        let artifact =
            build $"module Main; export func Main(): i32 {{ {operation} return 0; }}"

        Assert.Equal(101, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``flags preserve the domain and reject undeclared bits``() =
        let artifact =
            build
                """module Main;
import Std.Kernel.{NumericConversionError};
flags enum Access: u8 { Read = 1, Write = 2, Both = 3 }
export func Main(): i32 {
    if not Access.Empty.IsEmpty() { return 1; }
    if not Access.Empty.Has(Access.Empty) { return 2; }
    let both = Access.Read | Access.Write;
    if both != Access.Both { return 3; }
    if not both.Has(Access.Read) { return 4; }
    if (both & Access.Read) != Access.Read { return 5; }
    if (Access.Read ^ Access.Write) != Access.Both { return 16; }
    if (~Access.Empty) != Access.All { return 17; }
    if (~Access.Read) != Access.Write { return 6; }
    if Access.Read.Bits() != 1 { return 14; }
    if Access.Read != Access.Read { return 15; }
    let allBits: u8 = 255;
    let truncated = Access.FromBitsTruncate(allBits);
    if truncated != Access.All { return 7; }
    let unknown: u8 = 4;
    let undeclared = Access.TryFrom(unknown) catch { .UndeclaredBits => Access.Empty, _ => Access.All, };
    if undeclared != Access.Empty { return 8; }
    let cases = Access.Cases;
    if cases[0] != Access.Read { return 10; }
    if cases[1] != Access.Write { return 11; }
    let atomCount: usize = 2;
    if Access.Count != atomCount { return 9; }
    return match both { .Read => 12, .Write => 13, _ => 42, };
}"""

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``generic Eq selects intrinsic tag-only equality``() =
        let artifact =
            build
                """module Main;
import Std.Kernel.{Eq};
enum Color { Red, Blue }
func Same[T](left: T, right: T): bool requires T: Eq { return left.Equals(right); }
export func Main(): i32 {
    if not Same(Color.Red, Color.Red) { return 1; }
    if Same(Color.Red, Color.Blue) { return 2; }
    if Color.Red == Color.Blue { return 3; }
    return 42;
}"""

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``Hash mixes HashState seed policy rather than a constant tag``() =
        let artifact =
            buildFfi
                """@link(test) module Main;
import Std.Kernel.{Hash,HashState};
enum Color { Red, Blue }
flags enum Access: u8 { Read = 1, Write = 2, Both = 3 }
func Mix[T](value: T, state: HashState): HashState requires T: Hash { return value.Hash(state); }
export func HashRed(seedBits: u32): HashState { return Mix(Color.Red, HashState.Seed(seedBits)); }
export func HashBlue(seedBits: u32): HashState { return Mix(Color.Blue, HashState.Seed(seedBits)); }
export func HashRead(seedBits: u32): HashState { return Mix(Access.Read, HashState.Seed(seedBits)); }
export extern unsafe func hash_verdict(): i32;
export func Main(): i32 {
    unsafe "the test-only native boundary observes opaque HashState representation" {
        return hash_verdict();
    }
}"""

        let root = Helpers.testArtifactRoot "finite-hash-oracle"
        let bukObject = Path.Combine(root, "hash.buk.obj")
        let llvmSource = Path.Combine(root, "hash-oracle.ll")
        let executable = Path.Combine(root, "hash-oracle.exe")

        // Keep the representation observer inside the same native module; HashState stays opaque to Buk source and public FFI.
        let hashFunctions =
            System.Text.RegularExpressions.Regex.Matches(
                artifact.Inspection.Value.LlvmText,
                @"define (?<type>%\S+) @(?<name>__buk_[0-9a-f]{8}_[0-9a-f]{64})\(i32 %0\) \{(?<body>.*?)\n\}",
                System.Text.RegularExpressions.RegexOptions.Singleline
            )
            |> Seq.cast<System.Text.RegularExpressions.Match>
            |> Seq.filter (fun m -> m.Groups["body"].Value.Contains("call "))
            |> Seq.toList

        let findHashFunction tag =
            hashFunctions
            |> List.find (fun m -> m.Groups["body"].Value.Contains($"(i32 {tag},"))

        let flagsHashFunction =
            hashFunctions |> List.find (fun m -> m.Groups["body"].Value.Contains("(i8 1,"))

        let red = findHashFunction 0
        let blue = findHashFunction 1
        let flagsRead = flagsHashFunction
        let hashStateType = red.Groups["type"].Value

        let expectedRed =
            let golden = 0x9E3779B9UL
            let seed = golden
            uint32 ((seed * golden) &&& 0xFFFFFFFFUL)

        let expectedRedSeedTwo =
            let golden = 0x9E3779B9UL
            let seed = 2UL * golden
            uint32 ((seed * golden) &&& 0xFFFFFFFFUL)

        let expectedBlue =
            let golden = 0x9E3779B9UL
            let seed = golden
            uint32 (((seed + 1UL) * golden) &&& 0xFFFFFFFFUL)

        let signed (value: uint32) =
            BitConverter.ToInt32(BitConverter.GetBytes(value), 0)

        let wrapper =
            "define i32 @hash_verdict() {\n"
            + "entry:\n"
            + "  %red_state = call "
            + hashStateType
            + " @"
            + red.Groups["name"].Value
            + "(i32 1)\n"
            + "  %red = extractvalue "
            + hashStateType
            + " %red_state, 0\n"
            + "  %red_again_state = call "
            + hashStateType
            + " @"
            + red.Groups["name"].Value
            + "(i32 1)\n"
            + "  %red_again = extractvalue "
            + hashStateType
            + " %red_again_state, 0\n"
            + "  %red_seed_two_state = call "
            + hashStateType
            + " @"
            + red.Groups["name"].Value
            + "(i32 2)\n"
            + "  %red_seed_two = extractvalue "
            + hashStateType
            + " %red_seed_two_state, 0\n"
            + "  %blue_state = call "
            + hashStateType
            + " @"
            + blue.Groups["name"].Value
            + "(i32 1)\n"
            + "  %blue = extractvalue "
            + hashStateType
            + " %blue_state, 0\n"
            + "  %flags_read_state = call "
            + hashStateType
            + " @"
            + flagsRead.Groups["name"].Value
            + "(i32 1)\n"
            + "  %flags_read = extractvalue "
            + hashStateType
            + " %flags_read_state, 0\n"
            + "  %red_expected = icmp eq i32 %red, "
            + string (signed expectedRed)
            + "\n"
            + "  %red_again_expected = icmp eq i32 %red_again, "
            + string (signed expectedRed)
            + "\n"
            + "  %red_seed_two_expected = icmp eq i32 %red_seed_two, "
            + string (signed expectedRedSeedTwo)
            + "\n"
            + "  %blue_expected = icmp eq i32 %blue, "
            + string (signed expectedBlue)
            + "\n"
            + "  %flags_read_expected = icmp eq i32 %flags_read, "
            + string (signed expectedBlue)
            + "\n"
            + "  %same_red = icmp eq i32 %red, %red_again\n"
            + "  %red_ok = and i1 %red_expected, %red_again_expected\n"
            + "  %red_seed_ok = and i1 %red_ok, %red_seed_two_expected\n"
            + "  %equal_ok = and i1 %red_seed_ok, %same_red\n"
            + "  %blue_ok = and i1 %blue_expected, %flags_read_expected\n"
            + "  %all_ok = and i1 %equal_ok, %blue_ok\n"
            + "  %result = select i1 %all_ok, i32 42, i32 0\n"
            + "  ret i32 %result\n"
            + "}\n"

        let llvm =
            artifact.Inspection.Value.LlvmText.Replace("declare i32 @hash_verdict()", wrapper)

        Assert.NotEqual<string>(artifact.Inspection.Value.LlvmText, llvm)
        File.WriteAllText(llvmSource, llvm)

        let compile =
            ProcessStartInfo(Helpers.nativeCCompiler (), UseShellExecute = false, RedirectStandardError = true)

        Helpers.nativeCCompileArguments llvmSource bukObject
        |> List.iter compile.ArgumentList.Add

        use compiler = Process.Start compile
        let compileError = compiler.StandardError.ReadToEnd()
        compiler.WaitForExit()
        Assert.True(compiler.ExitCode = 0, compileError)

        Service.createLinkPlanMany
            (Target.admittedHost () |> Helpers.get)
            (Helpers.nativeLinker ())
            [ bukObject ]
            executable
        |> Service.verifyLinkPlan
        |> Helpers.get
        |> LinkPlan.value
        |> fun plan ->
            let link =
                ProcessStartInfo(plan.LinkerPath, UseShellExecute = false, RedirectStandardError = true)

            plan.Arguments |> List.iter link.ArgumentList.Add
            use linker = Process.Start link
            let linkError = linker.StandardError.ReadToEnd()
            linker.WaitForExit()
            Assert.True(linker.ExitCode = 0, linkError)

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``represented enum conversions survive source-deleted import``() =
        let source =
            "module Main; import Colors.{Color,Probe,Same}; export func Main(): i32 { return Probe(Color.Red); }"

        let root = Helpers.tempKernelSourcePackage source
        let library = Path.Combine(root, "colors")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "colors.buk")

        File.WriteAllText(
            librarySource,
            "module Colors; import Std.Kernel.{NumericConversionError, Eq}; export enum Color: i32 { Red = 1, Blue = 3 } export func Same[T](left: T, right: T): bool requires T: Eq { return left.Equals(right); } export func Probe(color: Color): i32 { let hole = Color.TryFrom(2) catch { .InvalidDiscriminant => Color.Blue, _ => Color.Red, }; if color == Color.Red { return i32.From(hole); } return 0; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"finite-scalar-colors\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "colors = { path = \"colors\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(3, Helpers.run artifact.ExecutablePath)
        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))

        for kernelSource in Helpers.packageSourceFiles (Path.Combine(Path.GetDirectoryName root, "Std.Kernel")) do
            File.Delete kernelSource

        Assert.False(File.Exists librarySource)

        let consumer =
            "module Main; import Colors.{Color,Probe,Same}; import Std.Kernel.{NumericConversionError}; export func Main(): i32 { let admitted = Color.TryFrom(1) catch { _ => Color.Blue, }; let cases = Color.Cases; if cases[0] != Color.Red { return 1; } const Total = Color.Count; let expected: usize = 2; if Total != expected { return 2; } if i32.From(admitted) != 1 { return 4; } if not Same(admitted, Color.Red) { return 5; } return Probe(admitted); }"

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "finite-scalar-colors" |> Helpers.get,
                  Path.Combine(output, "finite-scalar-colors.bki"),
                  true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer artifact compiled.Artifact.Objects [] (Path.Combine(output, "sf"))

        Assert.Equal(3, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``generic Hash conformance survives source-deleted import``() =
        let source =
            "module Main; import Colors.{Color,Probe}; import Std.Kernel.{HashState}; export func Main(): i32 { return Probe(Color.Red, HashState.Seed(1)); }"

        let root = Helpers.tempKernelSourcePackage source
        let library = Path.Combine(root, "colors")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "colors.buk")

        File.WriteAllText(
            librarySource,
            "module Colors; import Std.Kernel.{Hash,HashState}; export enum Color { Red, Blue } export func Probe[T](value: T, state: HashState): i32 requires T: Hash { value.Hash(state); return 42; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"finite-scalar-hash\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "colors = { path = \"colors\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))

        for kernelSource in Helpers.packageSourceFiles (Path.Combine(Path.GetDirectoryName root, "Std.Kernel")) do
            File.Delete kernelSource

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "finite-scalar-hash" |> Helpers.get,
                  Path.Combine(output, "finite-scalar-hash.bki"),
                  true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(output, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``derived generic protocols survive source-deleted import``() =
        let source =
            """module Main;
import Derived.{Tag, Entry, Wrap, Probe};
export func Main(): i32 {
    let first = Entry[Tag] { Value: Tag.First };
    let second = Entry[Tag] { Value: Tag.Second };
    let wrapped = Wrap[Tag].From(Tag.First);
    return Probe(first, second, wrapped);
}"""

        let root = Helpers.tempKernelSourcePackage source
        let library = Path.Combine(root, "derived")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "derived.buk")

        File.WriteAllText(
            librarySource,
            """module Derived;
import Std.Kernel.{Eq, Hash, HashState, Ord, From};
@derive(Ord)
export enum Tag { First, Second }
@derive(Eq, Hash, Ord)
export struct Entry[T] { Value: T; }
@derive(From, Eq, Hash, Ord)
export union Wrap[T] { Value(T) }
export func Probe(first: Entry[Tag], second: Entry[Tag], wrapped: Wrap[Tag]): i32 {
    first.Hash(HashState.Seed(1));
    wrapped.Hash(HashState.Seed(1));
    if first != second and first < second and wrapped == Wrap[Tag].From(Tag.First) { return 42; }
    return 0;
}"""
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"derive-protocols\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "derived = { path = \"derived\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))

        for kernelSource in Helpers.packageSourceFiles (Path.Combine(Path.GetDirectoryName root, "Std.Kernel")) do
            File.Delete kernelSource

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "derive-protocols" |> Helpers.get, Path.Combine(output, "derive-protocols.bki"), true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(output, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``Box borrowing survives source-deleted generic and interface imports``() =
        let source =
            """module Main;
import BorrowedBox.{Cell, Reader, Inspect, Read};
export func Main(in storage: Allocator): i32 {
    let box = Box[Cell].Create(Cell { Value: 21 }) catch { _ => trap, };
    let reader = Reader { Value: 0 };
    let observed = Read(box);
    let scalar = observed.Value;
    return Inspect(reader, box) + scalar;
}
"""

        let root = Helpers.tempKernelSourcePackage source
        let library = Path.Combine(root, "borrowed-box")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "box.buk")

        File.WriteAllText(
            librarySource,
            """module BorrowedBox;
@move_only export struct Cell { Value: i32; }
export struct Reader { Value: i32; }
export interface ReadBox { func Read(self, value: Box[Cell]): i32; }
conform Reader to ReadBox {
    func Read(self, value: Box[Cell]): i32 { return value.Get().Value; }
}
export func Inspect[R](reader: R, value: Box[Cell]): i32 requires R: ReadBox {
    return R.Read(reader, value);
}
export func Read[T](value: Box[T]): View[T]
    [borrows(result, value), backed_by(result, value)] requires T: MustDrop {
    return value.Get();
}
"""
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"borrowed-box\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "borrowed = { path = \"borrowed-box\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))

        for kernelSource in Helpers.packageSourceFiles (Path.Combine(Path.GetDirectoryName root, "Std.Kernel")) do
            File.Delete kernelSource

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "borrowed-box" |> Helpers.get, Path.Combine(output, "borrowed-box.bki"), true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(output, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``flags Empty and All survive source-deleted import``() =
        let source =
            "module Main; import Accesses.{Access,Probe}; export func Main(): i32 { return Probe(); }"

        let root = Helpers.tempKernelSourcePackage source
        let library = Path.Combine(root, "accesses")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "accesses.buk")

        File.WriteAllText(
            librarySource,
            "module Accesses; export flags enum Access: u8 { Read = 1, Write = 2, Both = 3 } export func Probe(): i32 { if not Access.Empty.IsEmpty() { return 1; } if not Access.All.Has(Access.Read) { return 2; } if (~Access.Empty) != Access.All { return 3; } return 42; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"finite-scalar-accesses\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "accesses = { path = \"accesses\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))
        Assert.False(File.Exists librarySource)

        let consumer =
            "module Main; import Accesses.{Access,Probe}; export func Main(): i32 { if not Access.Empty.IsEmpty() { return 1; } if not Access.All.Has(Access.Read) { return 2; } if (~Access.Empty) != Access.All { return 3; } return Probe(); }"

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "finite-scalar-accesses" |> Helpers.get,
                  Path.Combine(output, "finite-scalar-accesses.bki"),
                  true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer artifact compiled.Artifact.Objects [] (Path.Combine(output, "sf"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "FFI")>]
    member _.``raw native integers require TryFrom before a safe enum exists``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let authority =
            Ffi.grantRawFfi true "Buk.Std.Kernel" (Set.singleton "Std.Kernel") "finite scalar ffi"
            |> Helpers.get

        let program =
            """@link(test) module Std.Kernel;
export enum NumericConversionError { OutOfRange, InvalidDiscriminant, UndeclaredBits }
enum Color: i32 { Red = 1, Blue = 3 }
@repr(C) struct Packet { Tag: i32; }
export extern unsafe func raw_tag(): i32;
export extern unsafe func raw_packet(): Packet;
export func Main(): i32 {
    let tag = unsafe "foreign tag stays a raw integer" { raw_tag() };
    let packet = unsafe "nested foreign fields stay raw integers" { raw_packet() };
    let fromTag = Color.TryFrom(tag) catch { .InvalidDiscriminant => Color.Blue, _ => Color.Red, };
    let fromField = Color.TryFrom(packet.Tag) catch { .InvalidDiscriminant => Color.Red, _ => Color.Blue, };
    if fromTag != Color.Blue { return 1; }
    if fromField != Color.Red { return 2; }
    return 42;
}"""
            |> Helpers.parse
            |> Binding.bindPackageModule
                "Buk.Std.Kernel"
                (Some authority)
                None
                (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let artifact =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get
            |> Backend.emitInspectedObject Buk.Base.WorkerBudget.shared 1 None System.Threading.CancellationToken.None
            |> Helpers.get

        let root = Helpers.testArtifactRoot "finite-scalar-ffi"
        let bukObject = Path.Combine(root, "buk.obj")
        let cSource = Path.Combine(root, "raw.c")
        let cObject = Path.Combine(root, "raw.obj")
        let executable = Path.Combine(root, "raw.exe")
        let bukObjects = NativeSupport.writeObjects bukObject artifact.Objects

        File.WriteAllText(
            cSource,
            "struct Packet { int Tag; }; int raw_tag(void) { return 2; } struct Packet raw_packet(void) { struct Packet value = { 99 }; return value; }\n"
        )

        let run tool arguments =
            let start =
                ProcessStartInfo(tool, UseShellExecute = false, RedirectStandardError = true)

            arguments |> List.iter start.ArgumentList.Add
            use child = Process.Start start
            let error = child.StandardError.ReadToEnd()
            child.WaitForExit()
            Assert.True(child.ExitCode = 0, error)

        run (Helpers.nativeCCompiler ()) (Helpers.nativeCCompileArguments cSource cObject)

        Service.createLinkPlanMany
            (Target.admittedHost () |> Helpers.get)
            (Helpers.nativeLinker ())
            (bukObjects @ [ cObject ])
            executable
        |> Service.verifyLinkPlan
        |> Helpers.get
        |> LinkPlan.value
        |> fun plan -> run plan.LinkerPath plan.Arguments

        Assert.Equal(42, Helpers.run executable)
