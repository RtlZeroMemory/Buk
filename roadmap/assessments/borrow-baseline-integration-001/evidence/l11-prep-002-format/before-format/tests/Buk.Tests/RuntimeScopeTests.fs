// What this file is:
// Thread and Runtime Scope admission tests. `RuntimeScopeTests` is one xUnit collection in the runtime domain.
// What it does:
// Builds Std.Thread/Std.Runtime programs that must be rejected: suspending Scope work, crossing
// restrictions on inferred block results and missing or conflicting result witnesses.
// Why and how:
// RuntimeSupport.buildThread writes each package into a unique .buk artifact root, so this class
// runs as its own parallel collection beside the other Thread classes without sharing directories.
// Class-level Category and Slice traits keep the runtime filters that selected these cases.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open Buk.Project
open Xunit

[<Trait("Category", "Async")>]
[<Trait("Slice", "runtime")>]
type RuntimeScopeTests() =

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Semantics")>]
    member _.``Runtime Scope rejects suspending work until scheduled children are implemented``() =
        match
            RuntimeSupport.buildThread
                "runtime-scope-suspending-work"
                "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, Scope, ScopePolicy}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 4, 4, 4096) catch { _ => trap, }; } func Work[C](runtime: Runtime[C]): i32 { await runtime.Yield(); return 42; } func Serve[C](runtime: Runtime[C]): i32 fails i32 { use scope = Scope[i32].Create(ScopePolicy.CollectAll, 1); let result = match scope.Spawn(|| await Work(runtime)) { .Started(child) => match await child.Join() { .Completed(value) => value, _ => 0, }, .Capacity(work) => 0, }; use outcome = await scope.Finish(); let ignored = outcome.Count(); return result; } export func Main(in storage: Allocator): i32 { let config = Config(); return RuntimeHost.Run(config, |runtime| try await Serve(runtime), in: storage) catch { _ => 0, }; }"
        with
        // BORROW-FIX-G1C2: suspending Runtime Scope.Spawn work is a located SEM231 at the spawn (it was
        // the internal HIR058 before).
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(
                diagnostics,
                fun diagnostic -> diagnostic.Id = "SEM231" && diagnostic.Message.Contains "Runtime Scope.Spawn"
            )
        | result -> failwithf "expected suspending Scope work rejection, got %A" result

    [<Theory;
      InlineData("return Seed { Value: 42 };", "", "SEM297");
      InlineData("return span.Count();", "let values = [42]; let span = values.AsSpan();", "SEM227");
      Trait("Category", "Callable")>]
    member _.``Thread inferred block results preserve crossing restrictions``
        (body: string, setup: string, diagnosticId: string)
        =
        let source =
            $"module Main; import Std.Thread.{{Spawn}}; @no_send struct Seed {{ Value: i32; }} export func Main(in storage: Allocator): i32 {{ {setup} return match Spawn(|| {{ {body} }}, in: storage) {{ .Started(thread) => match thread.Join() {{ .Completed(value) => 42, _ => 0, }}, .NotStarted(failure) => Discard(take failure.Work), }}; }} func Discard[T,E](must_drop func take work(): T fails E): i32 {{ use rejected = take work; return 0; }}"

        match RuntimeSupport.buildThread "thread-block-crossing" source with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun value -> value.Id = diagnosticId)
        | result -> failwithf "expected %s, got %A" diagnosticId result

    [<Theory;
      InlineData("if true { return 42; }", "SEM030");
      InlineData("if true { return 42; } else { return false; }", "SEM026");
      InlineData("if true { return false; } else { return 42; }", "SEM026");
      InlineData("if true { return; } else { return 42; }", "SEM026");
      InlineData("panic;", "SEM227");
      InlineData("return panic;", "SEM227");
      InlineData("return 42; return false;", "SEM026");
      InlineData("fail 42;", "SEM227");
      Trait("Category", "Callable")>]
    member _.``Thread block result inference rejects missing or conflicting witnesses``
        (body: string, diagnosticId: string)
        =
        let source =
            $"module Main; import Std.Thread.{{Spawn}}; export func Main(in storage: Allocator): i32 {{ return match Spawn(|| {{ {body} }}, in: storage) {{ .Started(thread) => match thread.Join() {{ .Completed(value) => 42, _ => 0, }}, .NotStarted(failure) => Discard(take failure.Work), }}; }} func Discard[T,E](must_drop func take work(): T fails E): i32 {{ use rejected = take work; return 0; }}"

        match RuntimeSupport.buildThread "thread-block-result-rejection" source with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = diagnosticId)
        | result -> failwithf "expected %s, got %A" diagnosticId result
