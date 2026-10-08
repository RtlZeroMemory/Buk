// What this file is:
// Native Std.Thread block-result tests. `RuntimeScopeNativeTests` is one xUnit collection in the runtime domain.
// What it does:
// Builds Spawn programs whose block bodies infer their result from return statements and checks the
// joined value, including a taken owner and syntactically checked returns after panic.
// Why and how:
// RuntimeSupport writes each program into a unique .buk artifact root, so this class runs as its
// own parallel collection beside the other Thread classes without sharing directories.
// Class-level Category and Slice traits keep the runtime filters that selected these cases.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open Buk.Base
open Buk.Project
open Xunit

[<Trait("Category", "Async")>]
[<Trait("Slice", "runtime")>]
type RuntimeScopeNativeTests() =

    [<Theory;
      InlineData("return 42;", "value");
      InlineData("if true { return 42; } else { return 41; }", "value");
      InlineData("if false { return 41; } else { return 42; }", "value");
      InlineData("if false { return panic; } return 42;", "value");
      InlineData("if true { return 42; } return panic;", "value");
      InlineData("var total = 0; while total < 42 { total = total + 1; } return total;", "value");
      InlineData("", "42");
      InlineData("return;", "42");
      Trait("Category", "Callable");
      Trait("Category", "Native")>]
    member _.``Thread block result inference executes exact return contracts``(body: string, completed: string) =
        let source =
            $"module Main; import Std.Thread.{{Spawn}}; export func Main(in storage: Allocator): i32 {{ return match Spawn(|| {{ {body} }}, in: storage) {{ .Started(thread) => match thread.Join() {{ .Completed(value) => {completed}, _ => 0, }}, .NotStarted(failure) => Discard(take failure.Work), }}; }} func Discard[T,E](must_drop func take work(): T fails E): i32 {{ use rejected = take work; return 0; }}"

        let artifact =
            RuntimeSupport.buildThread "thread-block-result" source |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Callable"); Trait("Category", "Native")>]
    member _.``Thread block result inference transports a taken owner``(diverging: bool) =
        let body =
            if diverging then
                "if false { return Make(panic); } return Resource { Value: 42 };"
            else
                "use resource = Resource { Value: 42 }; return take resource;"

        let source =
            $"module Main; import Std.Thread.{{Spawn}}; @must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} func Make(value: i32): Resource {{ return Resource {{ Value: value }}; }} func Consume(take resource: Resource): i32 {{ let value = resource.Value; resource.Close(); return value; }} export func Main(in storage: Allocator): i32 {{ return match Spawn(|| {{ {body} }}, in: storage) {{ .Started(thread) => match thread.Join() {{ .Completed(value) => Consume(take value), .Failed(error) => 0, .Panicked(report) => 0, }}, .NotStarted(failure) => Discard(take failure.Work), }}; }} func Discard[T,E](must_drop func take work(): T fails E): i32 requires T: MustDrop {{ use rejected = take work; return 0; }}"

        let artifact =
            RuntimeSupport.buildThread "thread-block-owned-result" source |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Callable"); Trait("Category", "Native")>]
    member _.``Thread block result witnesses include syntactically checked returns``() =
        let source =
            "module Main; import Std.Thread.{Spawn}; export func Main(in storage: Allocator): i32 { return match Spawn(|| { panic; return 42; }, in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => 0, .Failed(error) => 0, .Panicked(report) => 42, }, .NotStarted(failure) => Discard(take failure.Work), }; } func Discard[T,E](must_drop func take work(): T fails E): i32 { use rejected = take work; return 0; }"

        let artifact =
            RuntimeSupport.buildThread "thread-block-syntactic-result" source |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
