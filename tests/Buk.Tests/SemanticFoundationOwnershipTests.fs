// What this file is:
// Semantic admission and language-behavior tests. `SemanticFoundationOwnershipTests` is one xUnit collection in that domain.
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
type SemanticFoundationOwnershipTests() =
    [<Theory;
      InlineData("let", "");
      InlineData("var", "left = left + 1; right = right - 1; if left != 21 or right != 21 { return 0; }");
      Trait("Category", "SemanticCore");
      Trait("Category", "HIR")>]
    member _.``Copy tuple bindings preserve source reuse and reject forged retirement``(kind: string, mutate: string) =
        let source =
            $"module Main; export func Main(): i32 {{ let pair = (20, 22); {kind} (left, right) = pair; {mutate} let (again, last) = pair; if again != 20 or last != 22 {{ return 0; }} return left + right; }}"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Hir.verify builtins hir |> Helpers.get |> ignore
        let mutable changed = 0

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.collect (fun statement ->
                                    match statement with
                                    | HirLocalDeclaration(local, _, value, origin) when changed = 0 ->
                                        changed <- changed + 1

                                        [ statement
                                          HirExpressionStatement(
                                              { Kind =
                                                  HirTransfer(
                                                      true,
                                                      None,
                                                      { Kind = HirLocal local
                                                        Type = value.Type
                                                        Origin = origin }
                                                  )
                                                Type = value.Type
                                                Origin = origin },
                                              origin
                                          ) ]
                                    | _ -> [ statement ]) }) }

        Assert.Equal(1, changed)
        Assert.Equal(Error "HIR048 invalid storage transfer placement", Hir.verify builtins forged)
        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``tuple ownership follows its elements``() =
        let source =
            "module Main; @must_drop struct Token { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } func Drain(take token: Token): i32 [noalloc, no_panic, no_trap] { let value = token.Value; token.Close(); return value; } func Consume(take pair: (Token, i32)): i32 { return match pair { (token, value) => Drain(take token) + value, }; } export func Main(): i32 { return Consume(take (Token { Value: 40 }, 2)); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "MIR"); Trait("Category", "Native")>]
    member _.``non-Copy product retirement commits after guards and covers nested fields``() =
        let source =
            "module Main; @move_only struct Pair { Left: i32; Right: i32; } @move_only struct Inner { Left: i32; Right: i32; } @move_only struct Outer { Inner: Inner; Tail: i32; } @must_drop struct Resource { Left: i32; Right: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return match self { Resource { Left: left, Right: right } => Ignore(left, right), }; } } func Ignore(left: i32, right: i32) [noalloc, no_panic, no_trap] { return; } func Guarded(take pair: Pair): i32 { return match pair { Pair { Left: left, Right: right } if left < 0 => 0, Pair { Left: left, Right: right } => left + right, }; } func Nested(take outer: Outer): i32 { return match outer { Outer { Inner: Inner { Left: left, Right: right }, Tail: tail } => left + right + tail, }; } export func Main(): i32 { let pair = Pair { Left: 20, Right: 22 }; let outer = Outer { Inner: Inner { Left: 20, Right: 1 }, Tail: 21 }; { use resource = Resource { Left: 1, Right: 1 }; } return Guarded(take pair) + Nested(take outer) - 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "MIR"); Trait("Category", "Native")>]
    member _.``aggregate retirement omits and wildcards only Copy fields``() =
        let source =
            "module Main; @must_drop struct Token { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } struct Envelope { Tag: i32; Count: i32; Resource: Token; } func Drain(take token: Token): i32 [noalloc, no_panic, no_trap] { let value = token.Value; token.Close(); return value; } func Consume(take envelope: Envelope): i32 { return match envelope { Envelope { Tag: _, Resource: token, .. } => Drain(take token), }; } export func Main(): i32 { return Consume(take Envelope { Tag: 1, Count: 2, Resource: Token { Value: 42 } }); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``typed failure remains control while Result remains ordinary data``() =
        let source =
            "module Main;\n"
            + "union CheckError { Bad(i32) }\n"
            + "union Result[T,E] { Ok(T), Err(E) }\n"
            + "func Check(value: i32): i32 fails CheckError { if value < 0 { fail CheckError.Bad(2); } return value; }\n"
            + "func Propagate(): i32 fails CheckError { return try Check(42); }\n"
            + "func CatchIt(): i32 { return Check(-1) catch { .Bad(code) => code + 40, }; }\n"
            + "func AttemptIt(): i32 fails CheckError { let stored: Result[i32,CheckError] = attempt Check(42); return try stored; }\n"
            + "func Data(): i32 { let stored: Result[i32,CheckError] = attempt Check(-1); return match stored { .Ok(value) => value, .Err(_) => 42, }; }\n"
            + "export func Main(): i32 { let propagated = Propagate() catch { .Bad(code) => code, }; let attempted = AttemptIt() catch { .Bad(code) => code, }; return propagated + CatchIt() + attempted + Data() - 126; }\n"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        let hir = Service.emitHir (Path.Combine(root, "buk.toml")) |> Helpers.get
        Assert.Contains("catch", hir)
        Assert.Contains("attempt", hir)
        Assert.Contains("try", hir)
        let mir = Service.emitMir (Path.Combine(root, "buk.toml")) |> Helpers.get
        Assert.Contains("invoke", mir)
        Assert.Contains("try-result", mir)
        let llvm = Service.emitLlvm (Path.Combine(root, "buk.toml")) |> Helpers.get
        Assert.Contains("%buk_exit_", llvm)
        Assert.Contains("invoke_tag", llvm)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``typed failure selects one direct nominal From edge``() =
        let source =
            "module Main; import Std.Kernel.{From}; "
            + "union Low { Bad(i32) } union High { Low(Low) } union Result[T,E] { Ok(T), Err(E) } "
            + "conform High to From[Low] { func From(take value: Low): High { return High.Low(value); } } "
            + "func LowCall(): i32 fails Low { fail Low.Bad(42); } "
            + "func HighCall(): i32 fails High { return try LowCall(); } "
            + "func NativeCatch(): i32 fails High { return LowCall() catch { .Bad(code) => code, }; } "
            + "func TryConvert(): i32 fails High { let stored: Result[i32,Low] = attempt LowCall(); return try stored; } "
            + "export func Main(): i32 { let converted = HighCall() catch { .Low(_) => 42, }; let native = NativeCatch() catch { .Low(_) => 0, }; let tried = TryConvert() catch { .Low(_) => 42, }; return converted + native + tried - 84; }"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``panic propagates to startup while trap remains fatal``() =
        let build source =
            let root = Helpers.tempSourcePackage source

            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        let panic =
            build
                "module Main; func Deep(): i32 { panic; } func Middle(): i32 { return Deep() + 1; } export func Main(): i32 { return Middle(); }"

        Assert.Equal(101, Helpers.run panic.ExecutablePath)

        let distinct =
            build
                "module Main; union E { Bad } func Both(): i32 fails E { panic; } export func Main(): i32 { return Both() catch { .Bad => 42, }; }"

        Assert.Equal(101, Helpers.run distinct.ExecutablePath)

        let interfacePanic =
            build
                "module Main; interface Value { func Get(value: Self): i32; } struct Cell { Item: i32; } conform Cell to Value { func Get(value: Cell): i32 { panic; } } func Use[T](value: T): i32 requires T: Value { return T.Get(value); } export func Main(): i32 { return Use[Cell](Cell { Item: 0 }); }"

        Assert.Equal(101, Helpers.run interfacePanic.ExecutablePath)

        let mixedInterface =
            "module Main; interface Value { func Get(value: Self): i32; } struct Safe { Item: i32; } struct Boom { Item: i32; } conform Safe to Value { func Get(value: Safe): i32 { return value.Item; } } conform Boom to Value { func Get(value: Boom): i32 { panic; } } func Use[T](value: T): i32 requires T: Value { return T.Get(value); } "

        let safe =
            build (
                mixedInterface
                + "export func Main(): i32 { return Use[Safe](Safe { Item: 42 }); }"
            )

        Assert.Equal(42, Helpers.run safe.ExecutablePath)

        let boom =
            build (
                mixedInterface
                + "export func Main(): i32 { return Use[Boom](Boom { Item: 0 }); }"
            )

        Assert.Equal(101, Helpers.run boom.ExecutablePath)

        let conversionSource =
            "module Main; import Std.Kernel.{From}; union Low { Bad } union High { Low(Low) } conform High to From[Low] { func From(take value: Low): High { panic; } } "

        let implicitConversionRoot =
            Helpers.tempKernelSourcePackage (
                conversionSource
                + "func LowCall(): i32 fails Low { fail Low.Bad; } func HighCall(): i32 fails High { return try LowCall(); } export func Main(): i32 { return HighCall() catch { .Low(_) => 42, }; }"
            )

        Assert.True(
            Service.build
                (Path.Combine(implicitConversionRoot, "buk.toml"))
                (Path.Combine(implicitConversionRoot, "out"))
            |> Result.isError
        )

        let explicitConversionRoot =
            Helpers.tempKernelSourcePackage (
                conversionSource
                + "export func Main(): i32 { return match High.From(Low.Bad) { .Low(_) => 42, }; }"
            )

        let conversionPanic =
            Service.build
                (Path.Combine(explicitConversionRoot, "buk.toml"))
                (Path.Combine(explicitConversionRoot, "out"))
            |> Helpers.get

        Assert.Equal(101, Helpers.run conversionPanic.ExecutablePath)

        let trap =
            build
                "module Main; func Deep(): i32 { trap; } func Middle(): i32 { return Deep() + 1; } export func Main(): i32 { return Middle(); }"

        let trapExit = Helpers.run trap.ExecutablePath
        Assert.NotEqual(42, trapExit)
        Assert.NotEqual(101, trapExit)

        let contextual =
            build
                "module Main; func Match(value: bool): i32 { return match value { true => panic, false => 42, }; } func TrapMatch(value: bool): bool { return match value { true => trap, false => true, }; } func Equality(): i32 { let value = panic == true; return 0; } func Negate(): i32 { let value = -panic; return 0; } export func Main(): i32 { let ignored = TrapMatch(false); return Match(false); }"

        Assert.Equal(42, Helpers.run contextual.ExecutablePath)

        let takeFailure =
            build
                "module Main; union E { Bad(i32) } func Consume(take value: i32): i32 { return value; } func F(): i32 fails E { let resource = 42; let comparison = (fail E.Bad(Consume(take resource))) == true; return 0; } export func Main(): i32 { return F() catch { .Bad(code) => code, }; }"

        Assert.Equal(42, Helpers.run takeFailure.ExecutablePath)

        let root =
            Helpers.tempSourcePackage
                "module Main; func Deep(): i32 { panic; } export func Main(): i32 { return Deep(); }"

        Assert.Contains("panic", Service.emitHir (Path.Combine(root, "buk.toml")) |> Helpers.get)
        Assert.Contains("panic bb", Service.emitMir (Path.Combine(root, "buk.toml")) |> Helpers.get)
        Assert.Contains("main_tag", Service.emitLlvm (Path.Combine(root, "buk.toml")) |> Helpers.get)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``Box create binds through explicit System storage``() =
        let source =
            "module Main; func Consume(take box: Box[i32]): i32 { return 42; } func Run(in storage: Allocator): i32 fails AllocError { let box = try Box[i32].Create(42); return Consume(take box); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.buildInspected (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        Assert.Contains(
            (if OperatingSystem.IsWindows() then
                 "@HeapAlloc"
             else
                 "@malloc"),
            (artifact.LlvmText.Value |> Helpers.get)
        )

        Assert.Contains(
            (if OperatingSystem.IsWindows() then "@HeapFree" else "@free"),
            (artifact.LlvmText.Value |> Helpers.get)
        )

        Assert.Contains("storage_is_balanced", (artifact.LlvmText.Value |> Helpers.get))

        let ready = Helpers.codegenReadySource source

        let reclaims =
            (Pipeline.value ready).Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirStorageReclaim place -> Some(place.Root, place.Type)
                | _ -> None)

        Assert.Single reclaims |> ignore

        let plan = Abi.plan Helpers.target ready |> Helpers.get
        Assert.Single plan.Layout.StorageOwners |> ignore

        Assert.Equal(
            (if OperatingSystem.IsWindows() then
                 "kernel32.lib"
             else
                 "libc"),
            plan.Layout.SystemAllocator.Library
        )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``in: Allocator resolves explicit and lexical destinations``() =
        let source =
            "module Main; func Allocate(value: i32, in storage: Allocator): i32 { return value; } func Explicit(in storage: Allocator): i32 { return Allocate(40, in: storage); } func Lexical(in storage: Allocator): i32 { return Allocate(41); } func Auxiliary(extra: Allocator, in storage: Allocator): i32 { return Allocate(42, in: extra); } func Leading(in storage: Allocator, value: i32): i32 { return value; } func Into(change output: i32): i32 { output = output + 1; return output; } export func Main(in system: Allocator): i32 { var output = 40; let written = Into(into: change output); return Explicit(in: system) + Lexical() + Auxiliary(system) + Leading(42) + written - 164; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.buildInspected (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("%buk_captured_allocator = type { i64, i64 }", (artifact.LlvmText.Value |> Helpers.get))

        let allocatorLayout =
            source
            |> Helpers.codegenReadySource
            |> Abi.plan Helpers.target
            |> Helpers.get
            |> _.Layout.CapturedCapabilities
            |> List.exactlyOne

        Assert.Equal(16, allocatorLayout.Size)
        Assert.Equal(8, allocatorLayout.Alignment)

        let ordered =
            Helpers.tempSourcePackage
                "module Main; func Next(change counter: i32): i32 { counter = counter + 1; return counter; } func Pair(first: i32, second: i32): i32 { return first * 10 + second; } export func Main(): i32 { var counter = 0; return Pair(second: Next(change counter), first: Next(change counter)) + 21; }"

        let orderedArtifact =
            Service.build (Path.Combine(ordered, "buk.toml")) (Path.Combine(ordered, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run orderedArtifact.ExecutablePath)

        let interfaceRouting =
            Helpers.tempSourcePackage
                "module Main; interface Factory { func Make(value: Self, in storage: Allocator): i32; } struct Cell { Value: i32; } conform Cell to Factory { func Make(value: Cell, in storage: Allocator): i32 { return value.Value; } } func Explicit[T](value: T, in storage: Allocator): i32 requires T: Factory { return T.Make(value, in: storage); } func Lexical[T](value: T, in storage: Allocator): i32 requires T: Factory { return T.Make(value); } export func Main(in system: Allocator): i32 { let cell = Cell { Value: 21 }; return Explicit[Cell](cell, in: system) + Lexical[Cell](cell); }"

        let interfaceArtifact =
            Service.build (Path.Combine(interfaceRouting, "buk.toml")) (Path.Combine(interfaceRouting, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run interfaceArtifact.ExecutablePath)

        let consumedCandidate =
            Helpers.tempSourcePackage
                "module Main; func Route[T](take consumed: T, using storage: T): T requires T: Copy { return storage; } func Pick[T](using first: T, using second: T): T requires T: Copy { return Route[T](take first); } export func Main(): i32 { return Pick[i32](first: 0, second: 42); }"

        let candidateArtifact =
            Service.build (Path.Combine(consumedCandidate, "buk.toml")) (Path.Combine(consumedCandidate, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run candidateArtifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; union A { Value } union B { Value } func F(): i32 fails A { fail A.Value; } func G(): i32 fails B { return try F(); } export func Main(): i32 { return 0; }")>]
    [<InlineData("module Main; union E { Value } func F(): i32 fails E { fail E.Value; } export func Main(): i32 { return try F(); }")>]
    [<InlineData("module Main; union E { Value } export func Main(): i32 { return attempt 42; }")>]
    [<InlineData("module Main; union E { Bad } union Result { Ok(i32), Err(E) } func F(): i32 fails E { fail E.Bad; } export func Main(): i32 { let value = attempt F(); return 0; }")>]
    [<InlineData("module Main; union E { Bad } union Result[T,E] { Ok(T), Err(E), Other } func F(): i32 fails E { fail E.Bad; } export func Main(): i32 { let value = attempt F(); return 0; }")>]
    [<InlineData("module Main; union E { Bad } union Result[T,E] { Ok(i32), Err(E) } func F(): bool fails E { fail E.Bad; } export func Main(): i32 { let value: Result[bool,E] = attempt F(); return 0; }")>]
    [<InlineData("module Main; union A { Value } union B { A(A) } union C { B(B) } interface From[S] { func From(take value: S): Self; } conform B to From[A] { func From(take value: A): B { return B.A(value); } } conform C to From[B] { func From(take value: B): C { return C.B(value); } } func F(): i32 fails A { fail A.Value; } func G(): i32 fails C { return F(); } export func Main(): i32 { return 0; }")>]
    member _.``invalid typed failure boundaries fail closed``(source: string) =
        let root = Helpers.tempSourcePackage source

        Assert.True(
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Result.isError
        )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``look change and take execute with their frozen authority``() =
        let source =
            "module Main; func Bump(change value: i32): i32 { value = value + 1; return value; } func Consume(take value: i32): i32 { return value; } export func Main(): i32 { var value = 41; let changed = Bump(change value); let consumed = Consume(take value); return changed + consumed - 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``bare Copy take stays live and assignment reinitializes explicit take``() =
        let source =
            "module Main; func Consume(take value: i32): i32 { return value; } func BeforeChange(copy: i32, change value: i32): i32 { value = value + 2; return copy; } export func Main(): i32 { var value = 20; let copy = Consume(value); let ordered = BeforeChange(value, change value); let moved = Consume(take value); value = 2; return copy + ordered + moved + value - 22; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``ownership joins preserve only surviving control edges``() =
        let source =
            "module Main; enum Choice { A, B } func Consume(take value: i32): i32 { return value; } func Match(choice: Choice): i32 { let value = 21; let selected = match choice { .A => Consume(take value), .B => Consume(take value), }; return selected + 21; } func Diverge(): i32 { let value = 42; if true { let consumed = Consume(take value); return consumed; } return value; } export func Main(): i32 { return Match(Choice.A) + Diverge() - 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; func Edit(change value: i32): i32 { return value; } export func Main(): i32 { var value = 42; return Edit(value); }",
                 "SEM119")>]
    [<InlineData("module Main; func Edit(change value: i32): i32 { return value; } export func Main(): i32 { let value = 42; return Edit(change value); }",
                 "SEM122")>]
    [<InlineData("module Main; func Consume(take value: i32): i32 { return value; } export func Main(): i32 { let value = 42; let consumed = Consume(take value); return value; }",
                 "SEM117")>]
    [<InlineData("module Main; func Consume[T](take value: T): T { return value; } func Forward[T](value: T): T { return Consume[T](value); } export func Main(): i32 { return 42; }",
                 "SEM120")>]
    [<InlineData("module Main; func Consume(take value: i32): i32 { return value; } export func Main(): i32 { let value = 42; if true { let consumed = Consume(take value); } return value; }",
                 "SEM117")>]
    [<InlineData("module Main; func Consume(take value: i32): i32 { return value; } export func Main(): i32 { let value = 42; while true { let consumed = Consume(take value); } return 0; }",
                 "SEM123")>]
    [<InlineData("module Main; func Consume(take value: i32): i32 { return value; } export func Main(): i32 { var value = 42; loop { let consumed = Consume(take value); break; value = 42; } return value; }",
                 "SEM123")>]
    [<InlineData("module Main; func Consume(take value: i32): i32 { return value; } export func Main(): i32 { var value = 42; let consumed = Consume(take value); while false { value = 42; } return value; }",
                 "SEM117")>]
    // A named non-Copy field needs `take` (language/ownership.md); a bare Copy field satisfies Take
    // and stays live (BORROW-FIX-G6B, RR-27), so the field here is MoveOnly.
    [<InlineData("module Main; @move_only struct Inner { V: i32; } struct Cell { Value: Inner; } func Consume(take value: Inner): i32 { return value.V; } export func Main(): i32 { let cell = Cell { Value: Inner { V: 42 } }; return Consume(cell.Value); }",
                 "SEM124")>]
    [<InlineData("module Main; func Both(change left: i32, change right: i32): i32 { return left + right; } export func Main(): i32 { var value = 21; return Both(change value, change value); }",
                 "SEM125")>]
    // A later shared Copy read of a reserved place is admitted (two-phase reservation);
    // a Change nested in a later argument is not.
    [<InlineData("module Main; func Bump(change value: i32): i32 { value += 1; return value; } func Ordered(change left: i32, right: i32): i32 { return left + right; } export func Main(): i32 { var value = 21; return Ordered(change value, Bump(change value)); }",
                 "SEM125")>]
    // Generic bodies: the template (a Change before a type-parameter Look) and, for an
    // earlier type-parameter Look before a Change, the write-token instance
    // (BORROW-OWNERS-002: SEM125 comes from MIR, per materialized instance).
    [<InlineData("module Main; struct Owner[T] { Value: T; } func Both[T](change owner: Owner[T], value: T): i32 { return 42; } func Forward[T](change owner: Owner[T]): i32 { return Both[T](change owner, owner.Value); } export func Main(): i32 { return 42; }",
                 "SEM125")>]
    [<InlineData("module Main; struct Owner[T] { Value: T; Count: i32; } func Use[T](first: T, second: i32, change third: Owner[T]): i32 { return second; } func Forward[T](change owner: Owner[T]): i32 { return Use[T](owner.Value, owner.Count, change owner); } export func Main(): i32 { var bytes: [u8; 4] = [0; 4]; var owner = Owner[MutableSpan[u8]] { Value: bytes.AsMutableSpan(), Count: 42 }; return Forward[MutableSpan[u8]](change owner); }",
                 "SEM125")>]
    member _.``invalid ownership authority fails closed``(source: string, expected: string) =
        let root = Helpers.tempSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | result -> failwithf "expected %s diagnostic, got %A" expected result
