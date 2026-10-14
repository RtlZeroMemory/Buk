namespace Buk.Tests

open System
open System.IO
open System.Text.RegularExpressions
open Buk.Base
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Category", "SourceErgonomics")>]
[<Trait("Slice", "architecture")>]
type SourceErgonomicsPolicyTests() =
    let repository = Helpers.repositoryRoot AppContext.BaseDirectory

    let sourceFiles roots =
        roots
        |> List.collect (fun relative ->
            let root = Path.Combine(repository, relative)

            if Directory.Exists root then
                Directory.GetFiles(root, "*.buk", SearchOption.AllDirectories) |> Array.toList
            else
                [])

    let relative path =
        Path.GetRelativePath(repository, path).Replace('\\', '/')

    let assertNoMatch description pattern files =
        let regex =
            Regex(
                pattern,
                RegexOptions.CultureInvariant
                ||| RegexOptions.Multiline
                ||| RegexOptions.Singleline
            )

        let offenders =
            files
            |> List.choose (fun path ->
                let text = File.ReadAllText path
                if regex.IsMatch text then Some(relative path) else None)

        let rendered = String.Join(", ", offenders)
        Assert.True(List.isEmpty offenders, $"{description}: {rendered}")

    [<Fact>]
    member _.``first party bodies do not spell exact suspending execution``() =
        sourceFiles [ "lib"; "dogfood" ]
        |> assertNoMatch "body-bearing `suspends always` is noncanonical" @"\bsuspends\s+always(?:(?!;).)*\{"

    [<Fact>]
    member _.``synchronization callbacks do not use modifier stacks``() =
        [ Path.Combine(repository, "lib", "Std.Sync", "src", "sync.buk")
          Path.Combine(repository, "lib", "Std.Runtime", "src", "runtime.buk") ]
        |> List.filter File.Exists
        |> assertNoMatch
            "ordinary callback parameters must use declaration-shaped syntax"
            @"(?:\(|,)\s*(?:change\s+)?scoped\s+(?:nonblocking\s+)?func(?:\s+(?:change|take))?\b"

    [<Fact>]
    member _.``try owns Result consumption in first party source``() =
        sourceFiles [ "lib"; "dogfood" ]
        |> assertNoMatch "`try take` is obsolete; `try` consumes the Result operand" @"\btry\s+take\b"

    [<Fact>]
    member _.``ordinary C externs omit the default calling convention``() =
        sourceFiles [ "lib" ]
        |> assertNoMatch "ordinary C externs do not repeat the default calling convention" @"@callconv\(\.C\)"

    [<Fact>]
    member _.``declaration callback normalizes to one scoped contract``() =
        let source =
            "module Main; func Set(change value: i32): i32 { value = 42; return value; } func Apply(func callback(change i32): i32 [nonblocking], change value: i32): i32 { return callback(change value); } export func Main(): i32 { var value = 0; return Apply(Set, change value); }"

        let tree = Helpers.parse source
        Assert.Empty tree.Diagnostics

        match (tree.Functions |> List.find (_.Name.Value.Text >> (=) "Apply")).Parameters.Head.Type.Boundary with
        | CallableSyntax callable ->
            Assert.True callable.Scoped
            Assert.False callable.Escaping
            Assert.Equal(Look, callable.Invocation)
            Assert.Equal<PassingMode list>([ Change ], callable.Parameters |> List.map _.Mode)
            Assert.True callable.NonBlocking
        | _ -> failwith "expected normalized callable parameter"

        Helpers.codegenReadySource source |> ignore

    [<Fact>]
    member _.``finite effects and Blocking infer through calls and callables``() =
        let source =
            "module Main; func Leaf(): i32 [uses(Thread), Blocking] { return 42; } func Caller(): i32 { return Leaf(); } func Apply(func callback(): i32 [uses(Thread), Blocking]): i32 { return callback(); } func Generic[T](value: T): T [uses(Thread), Blocking] requires T: Copy { return value; } func GenericCaller(): i32 { return Generic[i32](42); } export func Main(): i32 { return Caller() + Apply(Leaf) + GenericCaller() - 84; }"

        let program = Helpers.bind source |> Helpers.get

        let function' name =
            program.Module.Functions |> List.find (_.Name >> (=) name)

        for name in [ "Leaf"; "Caller"; "Apply"; "GenericCaller"; "Main" ] do
            let actual = function' name
            Assert.Equal<Set<EffectDomain>>(Set.singleton EffectDomain.Thread, actual.Effects)
            Assert.Equal(BlockingPolicy.Blocking, actual.Blocking)

    [<Theory>]
    [<InlineData("uses(Io), Blocking")>]
    [<InlineData("uses(Thread), nonblocking")>]
    member _.``finite effect ceilings reject transitive excess``(ceiling: string) =
        let source =
            $"module Main; func Leaf(): i32 [uses(Thread), Blocking] {{ return 42; }} func Bad(): i32 [{ceiling}] {{ return Leaf(); }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM310")
        | Ok _ -> failwith "transitive effect ceiling excess was accepted"

    [<Fact>]
    member _.``callable effect contracts reject stronger callbacks``() =
        let source =
            "module Main; func Other(): i32 [uses(Io), Blocking] { return 42; } func Apply(func callback(): i32 [uses(Thread), Blocking]): i32 { return callback(); } export func Main(): i32 { return Apply(Other); }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM299")
        | Ok _ -> failwith "callable accepted an effect domain outside its contract"

    [<Fact>]
    member _.``callback power road is grouped and mutable capture stays explicit``() =
        let old =
            Helpers.parse
                "module Main; func Apply(scoped func(): i32 callback): i32 { return callback(); } export func Main(): i32 { return 42; }"

        Assert.Contains(old.Diagnostics, fun diagnostic -> diagnostic.Id = "SYN184")

        let grouped =
            Helpers.parse
                "module Main; func Apply(take callback: (func(): i32)): i32 { return callback(); } export func Main(): i32 { return 42; }"

        Assert.Empty grouped.Diagnostics

        let mutableCapture =
            "module Main; func Set(change value: i32): i32 { value = 42; return value; } func Apply(func callback(): i32): i32 { return callback(); } export func Main(): i32 { var state = 0; return Apply([change state] || Set(change state)); }"

        Assert.True(Helpers.bind mutableCapture |> Result.isError)

    [<Fact>]
    member _.``try consumes MoveOnly Result but preserves Copy data``() =
        let prefix =
            "module Main; union E { Bad } union Result[T,F] { Ok(T), Err(F) } @move_only struct Token { Value: i32; } "

        let valid =
            prefix
            + "func Consume(take outcome: Result[Token,E]): Token fails E { return try outcome; } func Reuse(outcome: Result[i32,E]): i32 fails E { let first = try outcome; return first + match outcome { .Ok(value) => value, .Err(_) => 0, }; } export func Main(): i32 { return 42; }"

        Helpers.codegenReadyKernelFixture valid |> ignore

        let reused =
            prefix
            + "func Bad(take outcome: Result[Token,E]): i32 fails E { let token = try outcome; return token.Value + match outcome { .Ok(value) => value.Value, .Err(_) => 0, }; } export func Main(): i32 { return 42; }"

        match Helpers.bindKernelFixture (Helpers.semanticContext ()) reused with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM117")
        | Ok _ -> failwith "try did not consume MoveOnly Result"

        let borrowed =
            prefix
            + "func Bad(outcome: Result[Token,E]): Token fails E { return try outcome; } export func Main(): i32 { return 42; }"

        match Helpers.bindKernelFixture (Helpers.semanticContext ()) borrowed with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM207")
        | Ok _ -> failwith "try consumed a borrowed Result"

        let obsolete =
            Helpers.parse (
                prefix
                + "func Bad(take outcome: Result[Token,E]): Token fails E { return try take outcome; } export func Main(): i32 { return 42; }"
            )

        Assert.Contains(obsolete.Diagnostics, fun diagnostic -> diagnostic.Id = "SYN185")

    [<Fact>]
    member _.``body execution is inferred while boundary execution stays explicit``() =
        let source =
            "module Main; interface Waiter { func Wait(self): i32 suspends always; } func Run[T](waiter: T): i32 requires T: Waiter { return await waiter.Wait(); } func Published(): i32 suspends { return 42; } export func Main(): i32 { return 42; }"

        let program = Helpers.bind source |> Helpers.get

        let run =
            program.Module.FunctionTemplates |> List.find (_.Function.Name >> (=) "Run")

        let published = program.Module.Functions |> List.find (_.Name >> (=) "Published")
        Assert.Equal(Suspending, run.Function.ActualExecution)
        Assert.Equal(Suspending, run.Function.PublishedExecution)
        Assert.Equal(Direct, published.ActualExecution)
        Assert.Equal(Selectable, published.PublishedExecution)

        match
            Helpers.bind
                "module Main; func Bad(): i32 suspends always { return 42; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM308")
        | Ok _ -> failwith "body-bearing exact execution marker was accepted"

    [<Fact>]
    member _.``body-bearing selectable marker cannot restate inferred execution``() =
        match
            Helpers.bind
                "module Main; interface Waiter { func Wait(self): i32 suspends; } func Bad[T](waiter: T): i32 suspends requires T: Waiter { return await waiter.Wait(); } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM310")
        | Ok _ -> failwith "redundant body-bearing selectable marker was accepted"
