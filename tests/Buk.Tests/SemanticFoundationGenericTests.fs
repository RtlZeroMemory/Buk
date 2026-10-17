// What this file is:
// Semantic admission and language-behavior tests. `SemanticFoundationGenericTests` is one xUnit collection in that domain.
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
type SemanticFoundationGenericTests() =
    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``interface typed lexical using selects one nominal stateful provider``() =
        let source =
            "module Main; interface Reader { func Read(self): i32; } struct Stateful { Value: i32; func Read(self): i32 { return self.Value; } } conform Stateful to Reader; func Through(using reader: Reader): i32 { return reader.Read(); } func Forward(using provider: Stateful): i32 { return Through(); } export func Main(): i32 { let provider = Stateful { Value: 42 }; return Forward(provider: provider); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic interface typed using is lexical deterministic and explicitly overridable``() =
        let source =
            "module Main; interface Consumer[T] { func Consume(take value: T); } struct Stateful { Base: i32; } conform Stateful to Consumer[i32] { func Consume(take value: i32) { return; } } func Through(using consumer: Consumer[i32]): i32 { return 42; } func Echo[T](value: T, using consumer: Consumer[i32]): T requires T: Copy { return value; } func Forward(using first: Stateful, using second: Stateful): i32 { return Through(consumer: second) + Echo[i32](0, consumer: second); } export func Main(): i32 { let first = Stateful { Base: 1 }; let second = Stateful { Base: 40 }; return Forward(first: first, second: second); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        for rejected in
            [ "module Main; interface Reader { func Read(self): i32; } struct Stateful { Value: i32; func Read(self): i32 { return self.Value; } } conform Stateful to Reader; func Through(using reader: Reader): i32 { return reader.Read(); } export func Main(): i32 { return Through(); }"
              "module Main; interface Reader { func Read(self): i32; } struct Stateful { Value: i32; func Read(self): i32 { return self.Value; } } conform Stateful to Reader; func Through(using reader: Reader): i32 { return reader.Read(); } func Ambiguous(using first: Stateful, using second: Stateful): i32 { return Through(); } export func Main(): i32 { return 42; }"
              "module Main; interface Reader { func Read(self): i32; } struct Left { Value: i32; func Read(self): i32 { return self.Value; } } struct Right { Value: i32; func Read(self): i32 { return self.Value; } } conform Left to Reader; conform Right to Reader; func Through(using reader: Reader): i32 { return reader.Read(); } func Ambiguous(using left: Left, using right: Right): i32 { return Through[Left](); } export func Main(): i32 { return 42; }"
              "module Main; func Hidden[__buk_using_0](value: __buk_using_0): __buk_using_0 { return value; } export func Main(): i32 { return 42; }" ] do
            let rejectedRoot = Helpers.tempSourcePackage rejected

            Assert.True(
                Service.build (Path.Combine(rejectedRoot, "buk.toml")) (Path.Combine(rejectedRoot, "out"))
                |> Result.isError
            )

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Projection")>]
    member _.``generic nested callable conformance is equal source free``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-generic-conformance-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let tool = Path.Combine(root, "tool")

        try
            for directory in [ library; tool ] do
                Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

            // Keep this projection-parity fixture Direct so its provider can consume the scoped value
            // immediately; suspending owned-callable disposal is exercised by the RuntimeHost lanes.
            File.WriteAllText(
                Path.Combine(library, "src", "cleanup.buk"),
                "module Generic.Cleanup; @default_noop export interface Cleanup[T] { func Cleanup(take value: T) [noalloc, no_panic, no_trap]; } export type Work[T] = scoped noalloc no_panic no_trap func take(): T; export enum Provider { Value } conform[T] Provider to Cleanup[Work[T]] { func Cleanup(take value: Work[T]) [noalloc, no_panic, no_trap] { value(); return; } } export func Through[T](take value: Work[T], using cleanup: Cleanup[Work[T]]): i32 { cleanup.Cleanup(take value); return 42; }"
            )

            File.WriteAllText(
                Path.Combine(library, "buk.toml"),
                "[package]\nname = \"generic-conformance\"\nkind = \"library\"\nroot = \"src\"\n"
            )

            File.WriteAllText(
                Path.Combine(tool, "src", "main.buk"),
                "module Main; import Generic.Cleanup.{Provider,Through}; export func Main(): i32 { let provider = Provider.Value; return Through[i32](|| 1, cleanup: provider); }"
            )

            File.WriteAllText(
                Path.Combine(tool, "buk.toml"),
                "[package]\nname = \"generic-conformance-tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\ngeneric-conformance = { path = \"../library\" }\n"
            )

            let artifact =
                Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out"))
                |> Helpers.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        finally
            if Directory.Exists root then
                Directory.Delete(root, true)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic union application reaches native execution``() =
        let source =
            "module Main; union Maybe[T] { None, Some(T) } func Value(input: Maybe[i32]): i32 { return match input { .None => 0, .Some(value) => value, }; } export func Main(): i32 { return Value(Maybe[i32].Some(42)); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; func Allocate(in storage: Allocator): i32 { return 42; } export func Main(): i32 { return Allocate(); }")>]
    [<InlineData("module Main; func Allocate(in storage: Allocator): i32 { return 42; } func Auxiliary(extra: Allocator): i32 { return Allocate(); } export func Main(in storage: Allocator): i32 { return Auxiliary(storage); }")>]
    [<InlineData("module Main; func Allocate(in storage: Allocator): i32 { return 42; } func Ambiguous(in first: Allocator, in second: Allocator): i32 { return Allocate(); } export func Main(in storage: Allocator): i32 { return 42; }")>]
    [<InlineData("module Main; func Allocate(value: i32, in storage: Allocator): i32 { return value; } export func Main(in storage: Allocator): i32 { return Allocate(in: storage, 42); }")>]
    [<InlineData("module Main; func Consume(take first: i32, second: i32): i32 { return first + second; } export func Main(): i32 { let value = 21; return Consume(first: take value, second: value); }")>]
    [<InlineData("module Main; func Route[T](take consumed: T, using storage: T): T { return storage; } func AllRetired[T](using only: T): T { return Route[T](take only); } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Factory { func Make(value: Self, in storage: Allocator): i32; } struct Cell { } conform Cell to Factory { func Make(value: Cell, storage: Allocator): i32 { return 42; } } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; struct Allocator { Id: i32; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; struct Box { Id: i32; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; struct AllocError { Id: i32; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Allocator { func Get(value: Self): i32; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Consume(take storage: Allocator): i32 { return 42; } export func Main(in storage: Allocator): i32 { return Consume(storage); }")>]
    [<InlineData("module Main; func Inspect(using value: Allocator): i32 { return 42; } export func Main(in storage: Allocator): i32 { return Inspect(); }")>]
    [<InlineData("module Main; func Inspect(in value: Allocator): i32 { return 42; } export func Main(in storage: Allocator): i32 { return Inspect(storage); }")>]
    [<InlineData("module Main; func Inspect(in value: Allocator): i32 { return 42; } export func Main(in storage: Allocator): i32 { return Inspect(value: storage); }")>]
    [<InlineData("module Main; func Inspect(using value: i32): i32 { return value; } export func Main(): i32 { return Inspect(42); }")>]
    [<InlineData("module Main; func Use(in value: Allocator): i32 { return 42; } export func Main(in storage: Allocator): i32 { let duplicate = storage; return Use(in: storage) + Use(in: duplicate) - 42; }")>]
    [<InlineData("module Main; func Identity[T](value: T): T requires T: Copy { return value; } export func Main(in storage: Allocator): i32 { let duplicate = Identity[Allocator](storage); return 42; }")>]
    [<InlineData("module Main; struct Holder { Storage: Allocator; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Run(in storage: Allocator): i32 fails AllocError { let box = Box[Allocator].Create(storage); return 42; } export func Main(in storage: Allocator): i32 { return 42; }")>]
    [<InlineData("module Main; func Identity[T](value: T): T requires T: Copy { return value; } func Run(in storage: Allocator): i32 fails AllocError { let box = try Box[i32].Create(42); let duplicate = Identity[Box[i32]](box); return 42; } export func Main(in storage: Allocator): i32 { return 42; }")>]
    [<InlineData("module Main; func Echo(take box: Box[i32]): Box[i32] { return match true { true => box, false => box, }; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Fail(take box: Box[i32]): i32 fails Box[i32] { fail box; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Bad { func Fail(value: Self): i32 fails Box[i32]; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Run(take box: Box[i32]): i32 { return match box { _ => 42, }; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Run(take box: Box[i32]): i32 { let matched = box is _; return 42; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Run(take box: Box[i32]): i32 { if box is _ { return 42; } return 0; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Run(take box: Box[i32]): i32 { return match true { true if box is _ => 42, _ => 0, }; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Run(in storage: Allocator): i32 fails AllocError { try Box[i32].Create(42); return 42; } export func Main(in storage: Allocator): i32 { return 42; }")>]
    [<InlineData("module Main; func Return(in storage: Allocator): Allocator { return storage; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Fail(in storage: Allocator): i32 fails Allocator { fail storage; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface From[S] { func From(using value: S): Self; } struct E { } conform E to From[Allocator] { func From(in value: Allocator): E { return E { }; } } export func Main(): i32 { return 42; }")>]
    member _.``using selection has no local fallback or ambiguity``(source: string) =
        let root = Helpers.tempSourcePackage source

        Assert.True(
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Result.isError
        )

    // Decision D-2026-10-07-19 (ERROR-COMPOSE-001) admits ordinary Look and Change Box
    // parameters; these three were rejection rows before it (BoxParameterTests owns the
    // authority contract).
    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; func Observe(box: Box[i32]): i32 { return 42; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Replace(change box: Box[i32]): i32 { return 42; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Reader { func Observe(value: Self, box: Box[i32]): i32; } export func Main(): i32 { return 42; }")>]
    member _.``ordinary Look and Change Box parameters build``(source: string) =
        let root = Helpers.tempSourcePackage source

        Assert.True(
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Result.isOk
        )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``failing constrained interface calls propagate and capture``() =
        let source =
            "module Main; union E { Bad } interface Fallible { func Get(value: Self): i32 fails E; } interface QuietFallible { func Get(value: Self): i32 fails E; } struct Safe { Value: i32; } struct Boom { Value: i32; } struct Quiet { Value: i32; } conform Safe to Fallible { func Get(value: Safe): i32 fails E { fail E.Bad; } } conform Boom to Fallible { func Get(value: Boom): i32 fails E { if value.Value == 0 { panic; } fail E.Bad; } } conform Quiet to QuietFallible { func Get(value: Quiet): i32 fails E { fail E.Bad; } } func Propagate[T](value: T): i32 fails E requires T: QuietFallible { return try T.Get(value); } func Capture[T](value: T): i32 requires T: Fallible { return T.Get(value) catch { .Bad => 21, }; } export func Main(): i32 { let propagated = Propagate[Quiet](Quiet { Value: 1 }) catch { .Bad => 0, }; return propagated + Capture[Safe](Safe { Value: 1 }) + Capture[Boom](Boom { Value: 1 }); }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let instantiated = generic |> Pipeline.instantiate |> Helpers.get
        let specialized = instantiated |> Pipeline.specialize |> Helpers.get
        specialized |> Pipeline.primitive |> Helpers.get |> ignore

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic function applications instantiate distinct bodies``() =
        let source =
            "module Main; func Identity[T](value: T): T requires T: Copy { return value; } func Through[T](value: T): T requires T: Copy { return Identity[T](value); } export func Main(): i32 { let flag = Through[bool](true); if flag { return Through[i32](42); } return 0; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic function substitutes product identities``() =
        let source =
            "module Main; struct Crate[T] { Value: T; } func Unbox[T](box: Crate[T]): T requires T: Copy { return box.Value; } export func Main(): i32 { return Unbox[i32](Crate[i32] { Value: 42 }); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``nested generic call arguments discover every application``() =
        let source =
            "module Main; func Identity[T](value: T): T requires T: Copy { return value; } func Outer[T](value: T): T requires T: Copy { return value; } func Compose[T](value: T): T requires T: Copy { return Outer[T](Identity[T](value)); } export func Main(): i32 { return Compose[i32](42); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``principal generic calls infer arguments receiver and expected result``() =
        let source =
            "module Main; union Option[T] { None, Some(T) } struct Holder { Value: i32; func Keep[T](self, value: T): T requires T: Copy { return value; } } func Identity[T](value: T): T requires T: Copy { return value; } func Empty[T](): Option[T] { return Option[T].None; } func Convert[S,T](value: S): Option[T] { value; return Option[T].None; } export func Main(): i32 { let direct = Identity(40); let empty: Option[i32] = Empty(); let converted: Option[bool] = Convert(42); empty; converted; let holder = Holder { Value: 0 }; return direct + holder.Keep(2); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Inference")>]
    member _.``integer defaults wait for peer array and callback evidence``() =
        let source =
            "module Main; const ByteConst: u8 = 42; func Pair[T](first: T, second: T): T requires T: Copy { second; return first; } func Same[T](seed: T, func map(T): T): T { return map(seed); } func Bridge[T,U](first: T, second: U, func map(T): U): U { first; second; return map(first); } func Cascade[T,R](seed: T, func map(T): R): R { return map(seed); } func Pick[T,R](seed: T, func map(T): R, fallback: R): R { fallback; return map(seed); } func Make[T](func make(): T): T { return make(); } func Identity[T](value: T): T requires T: Copy { return value; } export func Main(): i32 { let byte: u8 = 42; let first = Pair(0, byte); let second = Pair(byte, 0); let fromConst = Pair(0, ByteConst); let forward = [0, byte]; let reverse = [byte, 0]; let constantArray = [0, ByteConst]; let nested = [Same(0, |item| item), byte]; let same = Same(0, |item| item); let merged = Bridge(0, 0, |item| item); let typedSeed: i32 = 0; let seeded = Pick(typedSeed, |item| byte, 0); let expected: u8 = Pick(0, |item| byte, 0); let made = Make(|| { let value = 42; return value; }); let mixed = Make(|| { if false { return 0; } return byte; }); let later = Cascade(0, |item| { item; return 42; }); let tuple = Identity((42, true)); tuple; merged; later; if first == 0 { if second == byte { if fromConst == 0 { if forward[1] == byte { if reverse[0] == byte { if constantArray[1] == byte { if nested[1] == byte { if same == 0 { if seeded == byte { if expected == byte { if mixed == byte { return made; } } } } } } } } } } } return 0; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Inference"); Trait("Category", "Const")>]
    member _.``lexical constants keep precedence over module constants during delayed inference``() =
        let source =
            "module Main; const Width: u8 = 42; func Pair[T](first: T, second: T): T requires T: Copy { second; return first; } func Make[T](func make(): T): T { return make(); } export func Main(): i32 { const Width: i32 = 42; let local = Pair(0, Width); let inherited = Make(|| Pair(0, Width)); if local == 0 { if inherited == 0 { return 42; } } return 0; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Inference")>]
    [<InlineData("Same(256, byte)", "SEM006")>]
    [<InlineData("[256, byte]", "SEM006")>]
    [<InlineData("[byte, 256]", "SEM006")>]
    [<InlineData("Same(true, 0)", "SEM083")>]
    [<InlineData("Pick(0, |item| byte, 0)", "SEM083")>]
    [<InlineData("[typed, byte]", "SEM014")>]
    [<InlineData("[byte, typed]", "SEM014")>]
    member _.``integer peer conflicts diagnose independently of source order``(expression: string, expected: string) =
        let source =
            $"module Main; func Same[T](first: T, second: T): T {{ second; return first; }} func Pick[T,R](seed: T, func map(T): R, fallback: R): R {{ fallback; return map(seed); }} export func Main(): i32 {{ let byte: u8 = 1; let typed: i32 = 1; let value = {expression}; value; return 0; }}"

        let root = Helpers.tempSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(Helpers.Diagnosed diagnostics) -> Assert.Contains(diagnostics, fun problem -> problem.Id = expected)
        | result -> failwithf "expected %s diagnostic, got %A" expected result

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Inference")>]
    member _.``named argument order does not choose an integer width``() =
        let source =
            "module Main; func Same[T](first: T, second: T): T requires T: Copy { second; return first; } export func Main(): i32 { let byte: u8 = 42; let value = Same(second: byte, first: 0); let checked: u8 = value; checked; return 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "NumericConversion")>]
    member _.``exact checked and truncating integer conversions share public contracts``() =
        let source =
            "module Main; import Std.Kernel.{From,NumericConversionError,TryFrom}; func Exact[T,S](take value: S): T requires T: From[S] { return T.From(take value); } func Checked[T,S](value: S): T fails NumericConversionError requires T: TryFrom[S] { return try T.TryFrom(value); } export func Main(): i32 { let byte: u8 = 42; let explicit = Exact[i64,u8](byte); let inferred: i64 = Exact(byte); let checked: u8 = Checked(42) catch { .OutOfRange => 0, _ => 0, }; let rejected = u8.TryFrom(256) catch { .OutOfRange => 42, _ => 42, }; let wrapped = u8.Truncate(298); if explicit == inferred { return i32.From(checked) + i32.From(rejected) + i32.From(wrapped) - 84; } return 0; }"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``partial generic calls combine positional labeled and inferred arguments``() =
        let source =
            "module Main; func Pick[T,U](value: T, selected: U): T requires T: Copy { selected; return value; } export func Main(): i32 { return Pick[i32](20, true) + Pick[U: bool](22, true); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; union Option[T] { None, Some(T) } func Empty[T](): Option[T] { return Option[T].None; } export func Main(): i32 { Empty(); return 0; }",
                 "SEM083")>]
    [<InlineData("module Main; func Identity[T](value: T): T requires T: Copy { return value; } export func Main(): i32 { let value: bool = Identity(42); value; return 0; }",
                 "SEM083")>]
    [<InlineData("module Main; interface Marker { } func Keep[T](value: T): T requires T: Marker + Copy { return value; } export func Main(): i32 { return Keep(42); }",
                 "SEM095")>]
    [<InlineData("module Main; func Pick[T,U](left: T, right: U): T { right; return left; } export func Main(): i32 { return Pick[Missing: i32](42, true); }",
                 "SEM229")>]
    [<InlineData("module Main; func Pick[T,U](left: T, right: U): T { right; return left; } export func Main(): i32 { return Pick[T: i32, T: i32](42, true); }",
                 "SEM230")>]
    [<InlineData("module Main; func Pick[T,U](left: T, right: U): T { right; return left; } export func Main(): i32 { return Pick[U: bool, i32](42, true); }",
                 "SEM231")>]
    member _.``generic inference ambiguity conflicts constraints and labels fail deterministically``
        (source: string, expected: string)
        =
        let root = Helpers.tempSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | result -> failwithf "expected %s diagnostic, got %A" expected result

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``nominal conformance dispatches named static method``() =
        let source =
            "module Main; interface Valued { type Item = i32; const Default: i32 = 1; func Value(input: Self): i32; } struct Cell { Value: i32; func Value(input: Cell): i32 { return input.Value; } } conform Cell to Valued; func Read[T](value: T): i32 requires T: Valued { return T.Value(value); } export func Main(): i32 { return Read[Cell](Cell { Value: 42 }); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``explicit conformance binds associated items and adaptation body``() =
        let source =
            "module Main; interface Valued { type Item; const Default: i32; func Value(input: Self): Self.Item; } struct Cell { Value: i32; } conform Cell to Valued { type Item = i32; const Default: i32 = 42; func Value(input: Cell): i32 { return input.Value; } } func Keep[T](value: T): T requires T: Valued + Copy { return value; } export func Main(): i32 { let cell = Keep[Cell](Cell { Value: 42 }); return cell.Value; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic static dispatch preserves Change authority``() =
        let source =
            "module Main; interface Bumpable { func Bump(change value: Self): i32; } struct Cell { Value: i32; func Bump(change value: Cell): i32 { value = Cell { Value: value.Value + 1 }; return value.Value; } } conform Cell to Bumpable; func Apply[T](change value: T): i32 requires T: Bumpable { return T.Bump(change value); } export func Main(): i32 { var cell = Cell { Value: 41 }; let changed = Apply[Cell](change cell); return changed + cell.Value - 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; interface Convert[T] { } export func Main(): i32 { return 0; }", "SEM108")>]
    [<InlineData("module Main; interface A { } interface B { } struct Cell { } conform Cell to A requires Cell: B; export func Main(): i32 { return 0; }",
                 "SEM113")>]
    [<InlineData("module Main; interface A { func Value(input: Self): i32 requires Self: A; } export func Main(): i32 { return 0; }",
                 "SEM325")>]
    [<InlineData("module Main; interface Valued { type Item; func Value(input: Self): Self.Item; } struct Cell { Value: i32; } conform Cell to Valued { type Item = i32; func Value(input: Cell): i32 { return input.Value; } } func Read[T](value: T): i32 requires T: Valued { return T.Value(value); } export func Main(): i32 { return 0; }",
                 "SEM019")>]
    [<InlineData("module Main; union E { Bad } interface Fallible[F] { func Get(input: Self): i32 fails F; } func Read[T](value: T): i32 requires T: Fallible[E] { return T.Get(value) catch { _ => 0, }; } export func Main(): i32 { return 0; }",
                 "SEM108")>]
    member _.``unsupported interface variants fail closed``(source: string, expected: string) =
        let root = Helpers.tempSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.True(
                diagnostics |> List.exists (fun diagnostic -> diagnostic.Id = expected),
                $"expected {expected}, got {diagnostics |> List.map _.Id}"
            )
        | result -> failwithf "expected %s diagnostic, got %A" expected result

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData(false)>]
    [<InlineData(true)>]
    member _.``constrained associated error propagates through generic dispatch``(fail: bool) =
        let failure = if fail then "true" else "false"

        let source =
            $"""
module Main;
union ReadError {{ Broken(i32) }}
interface Reader {{
    type Error;
    func Read(change self): i32 fails Self.Error;
}}
struct Input {{
    Fail: bool;
    func Read(change self): i32 fails ReadError {{
        if self.Fail {{ fail ReadError.Broken(43); }}
        return 42;
    }}
}}
conform Input to Reader {{ type Error = ReadError; }}
func ReadOne[R](change input: R): i32 fails R.Error requires R: Reader {{
    return try input.Read();
}}
export func Main(): i32 {{
    var input = Input {{ Fail: {failure} }};
    return ReadOne(change input) catch {{ .Broken(value) => value, }};
}}
"""

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal((if fail then 43 else 42), Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("interface Fallible { type Error; func Get(input: Self): i32 fails Self.Error; } union E { Bad } struct Cell { Value: i32; } conform Cell to Fallible { type Error = E; func Get(input: Cell): i32 fails E { fail E.Bad; } } func Read[T](value: T): i32 requires T: Fallible { return T.Get(value) catch { _ => 42, }; } export func Main(): i32 { return Read(Cell { Value: 0 }); }")>]
    [<InlineData("interface Valued { type Item; func Value(input: Self): Self.Item; } struct Cell { Value: i32; } conform Cell to Valued { type Item = i32; func Value(input: Cell): i32 { return input.Value; } } func Read[T](value: T): T.Item requires T: Valued { return T.Value(value); } export func Main(): i32 { return Read(Cell { Value: 42 }); }")>]
    [<InlineData("interface Valued { type First; type Item = Self.First; func Value(input: Self): Self.Item; } struct Cell { Value: i32; } conform Cell to Valued { type First = i32; func Value(input: Cell): i32 { return input.Value; } } func Read[T](value: T): T.Item requires T: Valued { return T.Value(value); } export func Main(): i32 { return Read(Cell { Value: 42 }); }")>]
    [<InlineData("interface Valued { type Item; func Read(take self): Self.Item; } struct Cell[T] { Value: T; } conform[T] Cell[T] to Valued { type Item = T; func Read(take input: Cell[T]): T { return take input.Value; } } func ReadOne[R](take value: R): R.Item requires R: Valued { return value.Read(); } export func Main(): i32 { let flag = ReadOne(take Cell[bool] { Value: true }); if flag { return ReadOne(take Cell[i32] { Value: 42 }); } return 0; }")>]
    member _.``constrained associated signatures retain exact result and caught failure``(body: string) =
        let root = Helpers.tempSourcePackage ("module Main; " + body)

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("struct Cell[A] { Value: A; func Read(self): i32 { return 42; } } conform[B] Cell[B] to Valued { type Item = i32; }",
                 "Cell[bool] { Value: true }")>]
    [<InlineData("struct Cell[A] { Value: A; func Read(take self): A { return take self.Value; } } conform[B] Cell[B] to Valued { type Item = B; }",
                 "Cell[i32] { Value: 42 }")>]
    [<InlineData("struct Cell[A] { Value: A; func Read(take self): A { return take self.Value; } } conform Cell[i32] to Valued { type Item = i32; }",
                 "Cell[i32] { Value: 42 }")>]
    [<InlineData("struct Pair[A,B] { Value: B; func Read(take self): B { return take self.Value; } } conform[X,Y] Pair[Y,X] to Valued { type Item = X; }",
                 "Pair[bool,i32] { Value: 42 }")>]
    member _.``generic inherent conformance normalizes owner arguments``(declarations: string, value: string) =
        let mode =
            if declarations.Contains("Read(take self)") then
                "take "
            else
                ""

        let source =
            $"module Main; interface Valued {{ type Item; func Read({mode}self): Self.Item; }} {declarations} func ReadOne[R]({mode}value: R): R.Item requires R: Valued {{ return value.Read(); }} export func Main(): i32 {{ return ReadOne({mode}{value}); }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("interface Valued { type Item; func Read(take self): Self.Item; } struct Packet[T] { Value: T; } struct Cell[A] { Value: A; func Read(take self): A { return take self.Value; } } conform[B] Cell[Packet[B]] to Valued { type Item = Packet[B]; } func ReadOne[R](take value: R): R.Item requires R: Valued { return value.Read(); } export func Main(): i32 { let flag = ReadOne(take Cell[Packet[bool]] { Value: Packet[bool] { Value: true } }); let number = ReadOne(take Cell[Packet[i32]] { Value: Packet[i32] { Value: 42 } }); if flag.Value { return number.Value; } return 0; }")>]
    [<InlineData("interface Mapper { func Map[M](self, take value: M): M; } struct Pair[A,B] { First: A; Second: B; func Map[M](self, take value: M): M { return take value; } } conform[X,Y] Pair[Y,X] to Mapper; func Apply[R,M](receiver: R, take value: M): M requires R: Mapper { return R.Map[M](receiver, take value); } export func Main(): i32 { let pair = Pair[bool,i32] { First: true, Second: 17 }; let flag = Apply[Pair[bool,i32],bool](pair, true); if flag { return Apply[Pair[bool,i32],i32](pair, 42); } return 0; }")>]
    member _.``generic inherent conformance keeps nested and method arguments distinct``(body: string) =
        let root = Helpers.tempSourcePackage ("module Main; " + body)

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "BorrowCore"); Trait("Category", "SemanticCore")>]
    member _.``generic inherent conformance preserves borrowed results``(retire: bool) =
        let retirement = if retire then "Touch(change cell);" else ""

        let source =
            $"module Main; interface Getter {{ func Get(self): Span[u8] [relation result = .SharedFrom(self)]; }} struct Cell[A] {{ Marker: A; Value: [u8;1]; func Get(self): Span[u8] {{ return self.Value.AsSpan(); }} }} conform[B] Cell[B] to Getter; func Read[R](value: R): Span[u8] requires R: Getter {{ return value.Get(); }} func Touch(change value: Cell[bool]) {{ value.Marker = false; }} export func Main(): i32 {{ var cell = Cell[bool] {{ Marker: true, Value: [42] }}; let borrowed = Read(cell); {retirement} if borrowed.Count() == 1 {{ return 42; }} return 0; }}"

        let root = Helpers.tempSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Ok artifact ->
            Assert.False retire
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | Error error ->
            Assert.True(retire, sprintf "%A" error)

            Assert.True(
                (sprintf "%A" error).Contains("SEM202")
                || (sprintf "%A" error).Contains("MIR061"),
                sprintf "%A" error
            )

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("interface Reader { func Read(self): i32; } struct Cell[A] { Value: A; func Read(self): i32 { return 9; } } conform[B] Cell[B] to Reader { func Read(self): i32 { return 42; } }")>]
    member _.``generic inherent conformance preserves explicit implementation``(declarations: string) =
        let root =
            Helpers.tempSourcePackage (
                $"module Main; {declarations} func ReadOne[R](value: R): i32 requires R: Reader {{ return value.Read(); }} export func Main(): i32 {{ return ReadOne(Cell[bool] {{ Value: true }}); }}"
            )

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore"); InlineData(false); InlineData(true)>]
    member _.``generic inherent prerequisites survive nested application expansion``(constrained: bool) =
        let evidence = if constrained then "conform Token to Marked;" else ""

        let source =
            $"module Main; interface Marked {{}} interface Reader {{ func Read(self): i32; }} struct Token {{ Flag: bool; }} {evidence} func Check[T](): i32 requires T: Marked {{ return 42; }} struct Cell[A] {{ Value: A; func Read(self): i32 requires A: Marked {{ return Check[A](); }} }} conform[B] Cell[B] to Reader requires B: Marked; func ReadOne[R](value: R): i32 requires R: Reader {{ return value.Read(); }} export func Main(): i32 {{ return ReadOne(Cell[Token] {{ Value: Token {{ Flag: true }} }}); }}"

        let root = Helpers.tempSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Ok artifact ->
            Assert.True constrained
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | Error error ->
            Assert.False(constrained, sprintf "%A" error)
            Assert.Contains("SEM095", sprintf "%A" error)
