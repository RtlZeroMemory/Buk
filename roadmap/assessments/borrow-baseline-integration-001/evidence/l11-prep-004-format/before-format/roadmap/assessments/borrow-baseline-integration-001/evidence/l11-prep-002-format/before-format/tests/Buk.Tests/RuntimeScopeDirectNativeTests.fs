// What this file is:
// Native Std.Runtime Scope tests. `RuntimeScopeDirectNativeTests` is one xUnit collection in the runtime domain.
// What it does:
// Builds RuntimeHost programs with Direct Scope work and checks closed work, borrowed captures that
// complete before the parent resumes and Take captures retired at construction.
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
type RuntimeScopeDirectNativeTests() =

    [<Fact; Trait("Category", "Backend")>]
    member _.``Runtime Scope admits direct struct backed closed work``() =
        let source =
            "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, Scope, ScopePolicy}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 4, 4, 4096) catch { _ => trap, }; } func Work(): i32 { return 42; } func Serve[C](runtime: Runtime[C]): i32 fails i32 { use scope = Scope[i32].Create(ScopePolicy.CollectAll, 1); let result = match scope.Spawn(|| Work()) { .Started(child) => match await child.Join() { .Completed(value) => value, _ => 0, }, .Capacity(work) => 0, }; use outcome = await scope.Finish(); let ignored = outcome.Count(); return result; } export func Main(in storage: Allocator): i32 { let config = Config(); return RuntimeHost.Run(config, |runtime| try await Serve(runtime), in: storage) catch { _ => 0, }; }"

        RuntimeSupport.buildThread "runtime-scope-closed-work" source
        |> Helpers.get
        |> _.ExecutablePath
        |> Helpers.run
        |> fun exitCode -> Assert.Equal(42, exitCode)

    [<Theory; Trait("Category", "Callable"); Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    [<InlineData(false)>]
    [<InlineData(true)>]
    member _.``Runtime Scope direct work completes its borrowed capture before parent resumes``
        (conflictingParent: bool)
        =
        let join =
            if conflictingParent then
                "await ConflictingJoin(take child, change value)"
            else
                "match await child.Join() { .Completed(item) => item, _ => 0, }"

        let source =
            $"module Main; import Std.Runtime.{{Runtime,RuntimeConfig,RuntimeHost,Scope,ScopePolicy,Child}}; func ConflictingJoin(take child: Child[i32,i32], change value: i32): i32 {{ value = 7; return match await child.Join() {{ .Completed(item) => item, _ => 0, }}; }} func Config(): RuntimeConfig {{ return RuntimeConfig.Create(1,8,8,4096) catch {{ _ => trap, }}; }} func Serve[C](runtime: Runtime[C]): i32 fails i32 {{ var value = 0; use scope = Scope[i32].Create(ScopePolicy.CollectAll,1); let result = match scope.Spawn(|| {{ value = 42; return value; }}) {{ .Started(child) => {join}, .Capacity(work) => 0, }}; use outcome = await scope.Finish(); return result; }} export func Main(in storage: Allocator): i32 {{ return RuntimeHost.Run(Config(), |runtime| try await Serve(runtime), in: storage) catch {{ _ => 0, }}; }}"

        match RuntimeSupport.buildThread "runtime-scope-borrowed-work" source with
        | Ok artifact -> Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | Error failure -> failwithf "unexpected direct scoped capture failure: %A" failure

    [<Theory; Trait("Category", "Callable"); Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    [<InlineData(false)>]
    [<InlineData(true)>]
    member _.``Runtime Scope direct work retires its Take capture at construction``(reuse: bool) =
        let result = if reuse then "resource.Value" else "result"

        let source =
            $"module Main; import Std.Runtime.{{Runtime,RuntimeConfig,RuntimeHost,Scope,ScopePolicy}}; @move_only struct Resource {{ Value: i32; }} func Consume(take value: Resource): i32 {{ return value.Value; }} func Config(): RuntimeConfig {{ return RuntimeConfig.Create(1,4,4,4096) catch {{ _ => trap, }}; }} func Serve[C](runtime: Runtime[C]): i32 fails i32 {{ let resource = Resource {{ Value: 42 }}; use scope = Scope[i32].Create(ScopePolicy.CollectAll,1); let result = match scope.Spawn(|| Consume(take resource)) {{ .Started(child) => match await child.Join() {{ .Completed(item) => item, _ => 0, }}, .Capacity(work) => 0, }}; use outcome = await scope.Finish(); return {result}; }} export func Main(in storage: Allocator): i32 {{ return RuntimeHost.Run(Config(), |runtime| try await Serve(runtime), in: storage) catch {{ _ => 0, }}; }}"

        match RuntimeSupport.buildThread "runtime-scope-take-work" source with
        | Ok artifact when not reuse -> Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | Ok _ -> failwith "Runtime Scope restored a retired Take capture"
        | Error(Buk.Compiler.UserDiagnostics diagnostics) when reuse ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM117")
        | Error failure -> failwithf "unexpected scoped Take capture failure: %A" failure
