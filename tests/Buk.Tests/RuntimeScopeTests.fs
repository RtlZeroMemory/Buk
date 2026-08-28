namespace Buk.Tests

open System
open System.IO
open Xunit

[<Trait("Category", "Async")>]
type RuntimeScopeTests() =
    let buildAndRun (name: string) (source: string) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", name + "-" + Guid.NewGuid().ToString("N"))

        let output = Path.Combine(root, "out")

        let runtime =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nruntime = {{ path = \"{runtime}\" }}\n"
        )

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)

        Buk.Compiler.Service.build (Path.Combine(root, "buk.toml")) output
        |> Helpers.get
        |> _.ExecutablePath
        |> Helpers.run

    [<Fact>]
    member _.``Scope capacity returns the unstarted work branch``() =
        let result =
            buildAndRun
                "scope-capacity"
                "module Main; import Std.Runtime.{Scope, ScopePolicy}; export func Main(): i32 suspends always { use scope = Scope[i32].Create(ScopePolicy.CollectAll, 0); let result = match scope.Spawn(|| 41) { .Started(child) => match await child.Join() { .Completed(value) => value, _ => 0, }, .Capacity(work) => 41, }; use outcome = await scope.Finish(); let ignored = outcome.Count(); return result; }"

        Assert.Equal(41, result)

    [<Fact>]
    member _.``Scope contains child Panic as terminal data``() =
        let result =
            buildAndRun
                "scope-panic"
                "module Main; import Std.Runtime.{ChildOutcome, Scope, ScopePolicy}; func Blow(): i32 { return panic; } export func Main(): i32 suspends always { use scope = Scope[i32].Create(ScopePolicy.CollectAll, 1); let result = match scope.Spawn(|| Blow()) { .Started(child) => match await child.Join() { .Panicked(report) => 42, _ => 0, }, .Capacity(work) => 0, }; use outcome = await scope.Finish(); let ignored = outcome.Count(); return result; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``Scope preserves child typed failure as terminal data``() =
        let result =
            buildAndRun
                "scope-failure"
                "module Main; import Std.Runtime.{Scope, ScopePolicy}; func Blow(): i32 fails i32 { fail 7; } func Run(): i32 fails i32 suspends always { use scope = Scope[i32].Create(ScopePolicy.CollectAll, 1); let result = match scope.Spawn(|| Blow()) { .Started(child) => match await child.Join() { .Failed(error) => error + 35, _ => 0, }, .Capacity(work) => 0, }; use outcome = await scope.Finish(); let ignored = outcome.Count(); return result; } export func Main(): i32 suspends always { return (await Run()) catch { error => error, }; }"

        Assert.Equal(42, result)
