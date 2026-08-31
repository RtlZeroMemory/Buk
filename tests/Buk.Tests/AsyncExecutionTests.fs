namespace Buk.Tests

open System
open System.Collections.Generic
open System.IO
open Buk.Base
open Buk.Mir
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Category", "Async")>]
type AsyncExecutionTests() =
    [<Fact>]
    member _.``execution inference is deterministic across recursion and imports``() =
        let direct, recursive, imported =
            FunctionId.create 3, FunctionId.create 1, FunctionId.create 9

        let imports = Dictionary<FunctionId, ExecutionKind>()
        imports[imported] <- Suspending

        let equations =
            [ { FunctionId = direct
                Ceiling = Inferred
                Calls = [ recursive ]
                Intrinsic = Direct }
              { FunctionId = recursive
                Ceiling = AdmitsSelectable
                Calls = [ direct; imported ]
                Intrinsic = Direct } ]

        let inferred =
            Execution.infer imports equations
            |> List.map (fun (id, actual, _) -> FunctionId.value id, actual)

        Assert.Equal<(int * ExecutionKind) list>([ 1, Suspending; 3, Suspending ], inferred)
        Assert.True(Execution.satisfies AdmitsSelectable Suspending)
        Assert.False(Execution.satisfies RequiresSuspending Direct)
        Assert.Equal(AwaitRetained, Execution.awaitViability Selectable)

    [<Fact>]
    member _.``source execution inference requires await and erases direct selectable calls``() =
        let source =
            "module Main; func Value(): i32 suspends { return 42; } export func Main(): i32 { return await Value(); }"

        let program = Helpers.bind source |> Helpers.get

        let value =
            program.Module.Functions
            |> List.find (fun function' -> function'.Name = "Value")

        let main =
            program.Module.Functions |> List.find (fun function' -> function'.Name = "Main")

        Assert.Equal(Direct, value.ActualExecution)
        Assert.Equal(Selectable, value.PublishedExecution)
        Assert.Equal(Direct, main.ActualExecution)

        let root = Helpers.tempSourcePackage source

        let artifact =
            Buk.Compiler.Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.DoesNotContain("SwitchToThread", artifact.LlvmText)
        Assert.False(File.Exists(Path.Combine(root, "out", "Buk.Std.Runtime.obj")))
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        match
            Helpers.bind
                "module Main; func Value(): i32 suspends { return 42; } export func Main(): i32 { return Value(); }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM230")
        | Ok _ -> failwith "selectable call without await was admitted"

        match
            Helpers.bind
                "module Main; func Value(): i32 { return 42; } export func Main(): i32 { return await Value(); }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM231")
        | Ok _ -> failwith "known Direct call accepted await"

    [<Fact>]
    member _.``interface suspension participates in fixed point and ceilings``() =
        let source =
            "module Main; interface Waiter { func Wait(self): i32 suspends always; } func Run[T](T value): i32 requires T: Waiter { return await value.Wait(); } export func Main(): i32 { return 42; }"

        let program = Helpers.bind source |> Helpers.get

        let run =
            program.Module.FunctionTemplates
            |> List.find (fun template -> template.Function.Name = "Run")

        Assert.Equal(Suspending, run.Function.ActualExecution)
        Assert.Equal(Suspending, run.Function.PublishedExecution)

        match
            Helpers.bind
                "module Main; func Wrong(): i32 suspends always { return 42; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM308")
        | Ok _ -> failwith "Direct body satisfied suspends always"

    [<Fact>]
    member _.``HIR rejects forged execution metadata``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; interface Waiter { func Wait(self): i32 suspends always; } func Run[T](T value): i32 requires T: Waiter { let dead = 1; let live = 2; return live + await value.Wait(); } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let forged =
            { hir with
                FunctionTemplates =
                    hir.FunctionTemplates
                    |> List.map (fun template ->
                        { template with
                            Body =
                                { template.Body with
                                    ActualExecution = Direct } }) }

        Assert.Equal(Error "HIR054 invalid execution metadata", Hir.verify builtins forged)

    [<Fact>]
    member _.``generic Selectable call specializes to Direct without suspension machinery``() =
        let source =
            "module Main; interface Waiter { func Wait(self): i32 suspends; } struct Ready { i32 Value; } conform Ready to Waiter { func Wait(self): i32 { return self.Value; } } func Read[T](T value): i32 requires T: Waiter { return await value.Wait(); } export func Main(): i32 { return await Read[Ready](Ready { Value: 42 }); }"

        let ready = Helpers.codegenReadySource source |> Pipeline.value
        Assert.All(ready.Functions, fun function' -> Assert.Equal(Direct, function'.Execution))
        Assert.All(ready.Functions, fun function' -> Assert.Null(function'.Frame |> Option.toObj))

        let root = Helpers.tempSourcePackage source

        let artifact =
            Buk.Compiler.Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact>]
    member _.``NoSuspend value live across await is rejected``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } @no_suspend struct Guard { i32 Value; } func Cross(Guard guard, erased Waiter waiter): i32 { return guard.Value + await waiter.Wait(); } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let result = generic |> Pipeline.instantiate |> Result.bind Pipeline.specialize

        match result with
        | Error message -> Assert.StartsWith("MIR052 local #", message)
        | Ok _ -> failwith "NoSuspend local crossed await"

    [<Fact>]
    member _.``CodegenReady rejects forged async frame metadata``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Pause(erased Waiter waiter): i32 { return await waiter.Wait(); } export func Main(): i32 { return 42; }"

        let forged =
            let body = Pipeline.value ready

            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        match function'.Frame with
                        | Some frame when not frame.AwaitPoints.IsEmpty ->
                            { function' with
                                Frame =
                                    Some
                                        { frame with
                                            AwaitPoints =
                                                frame.AwaitPoints
                                                |> List.map (fun point -> { point with LiveLocals = [] }) } }
                        | _ -> function') }

        match Pipeline.tryAdmitUnchecked (Pipeline.builtins ready) forged with
        | Error problem -> Assert.Equal("MIR051 invalid async phase metadata", problem)
        | Ok _ -> failwith "forged async frame metadata reached LLVM"

    [<Fact>]
    member _.``await for uses Iterator Next and erases for Direct producers``() =
        let source =
            "module Main; union Option[T] { None, Some(T) } export func Main(): i32 { let values: [i32; 1] = [42]; var answer = 0; await for value in values { answer = value; } return answer; }"

        let ready = Helpers.codegenReadySource source |> Pipeline.value
        Assert.All(ready.Functions, fun function' -> Assert.Equal(Direct, function'.Execution))
        Assert.All(ready.Functions, fun function' -> Assert.Null(function'.Frame |> Option.toObj))

        let root = Helpers.tempSourcePackage source

        let artifact =
            Buk.Compiler.Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact>]
    member _.``execution contracts survive a source-free dependency chain``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "buk-async-chain-" + Guid.NewGuid().ToString("N"))

        let package (name: string) (source: string) (manifest: string) =
            let directory = Path.Combine(root, name)
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore
            File.WriteAllText(Path.Combine(directory, "src", "main.buk"), source)
            File.WriteAllText(Path.Combine(directory, "buk.toml"), manifest)
            directory

        let first =
            package
                "first"
                "module Async.First; export func Value(): i32 suspends { return 42; }"
                "[package]\nname = \"async-first\"\nkind = \"library\"\nroot = \"src\"\n"

        let second =
            package
                "second"
                "module Async.Second; import Async.First.{Value}; export func Forward(): i32 suspends { return await Value(); }"
                "[package]\nname = \"async-second\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nfirst = { path = \"../first\" }\n"

        let third =
            package
                "third"
                "module Main; import Async.Second.{Forward}; export func Main(): i32 { return await Forward(); }"
                "[package]\nname = \"async-third\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsecond = { path = \"../second\" }\n"

        let artifact =
            Buk.Compiler.Service.build (Path.Combine(third, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.True(Directory.Exists first)
        Assert.True(Directory.Exists second)
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Async"); Trait("Category", "Projection"); Trait("Category", "SourceErgonomics")>]
    member _.``generative call sites remint private domains through projection``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "buk-generative-chain-" + Guid.NewGuid().ToString("N"))

        let first = Path.Combine(root, "first")
        let second = Path.Combine(root, "second")
        Directory.CreateDirectory(Path.Combine(first, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(second, "src")) |> ignore

        let runtime =
            Path.GetRelativePath(first, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        File.WriteAllText(
            Path.Combine(first, "buk.toml"),
            $"[package]\nname = \"generative-first\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nruntime = {{ path = \"{runtime}\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(first, "src", "main.buk"),
            "module Generative.First; import Std.Runtime.{RuntimeConfig, RuntimeConfigError, RuntimeHost}; func Run(): i32 fails RuntimeConfigError { let config = RuntimeConfig.Create(1, 4); return await RuntimeHost.Run(config, |runtime| 42); } export func Hosted(): i32 { return (await Run()) catch { _ => 0, }; }"
        )

        File.WriteAllText(
            Path.Combine(second, "buk.toml"),
            "[package]\nname = \"generative-second\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nfirst = { path = \"../first\" }\n"
        )

        File.WriteAllText(
            Path.Combine(second, "src", "main.buk"),
            "module Main; import Generative.First.{Hosted}; export func Main(): i32 { return await Hosted(); }"
        )

        Buk.Compiler.Service.grantResolvedAuthority (Path.Combine(second, "buk.toml")) Helpers.runtimeAuthorityPackages
        |> Helpers.get
        |> ignore

        let artifact =
            Buk.Compiler.Service.build (Path.Combine(second, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact>]
    member _.``closed Scope work survives generic source-free projection``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "buk-async-scope-chain-" + Guid.NewGuid().ToString("N"))

        let runtime = Path.Combine(repository, "lib", "Std.Runtime")

        let package (name: string) (source: string) (dependencies: string) =
            let directory = Path.Combine(root, name)
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore
            File.WriteAllText(Path.Combine(directory, "src", "main.buk"), source)

            File.WriteAllText(
                Path.Combine(directory, "buk.toml"),
                $"[package]\nname = \"{name}\"\nkind = \"library\"\nroot = \"src\"\n{dependencies}"
            )

            directory

        let first =
            let directory = Path.Combine(root, "first")
            let runtimePath = Path.GetRelativePath(directory, runtime).Replace('\\', '/')

            package
                "first"
                "module Async.First; import Std.Runtime.{Scope, ScopePolicy}; func Anchor(): i32 { return 0; } export func Scoped[T](T ignored): i32 fails i32 { use scope = Scope[i32].Create(ScopePolicy.CollectAll, 1); let result = match scope.Spawn([ignored] || fail 7) { .Started(child) => match await child.Join() { .Failed(error) => error + 35, _ => 0, }, .Capacity(work) => 0, }; use outcome = await scope.Finish(); return result; }"
                $"[dependencies]\nruntime = {{ path = \"{runtimePath}\" }}\n"

        let second =
            package
                "second"
                "module Async.Second; import Async.First.{Scoped}; export func Forward(): i32 fails i32 { return await Scoped[i32](0); }"
                "[dependencies]\nfirst = { path = \"../first\" }\n"

        let third = Path.Combine(root, "third")
        Directory.CreateDirectory(Path.Combine(third, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(third, "buk.toml"),
            "[package]\nname = \"third\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsecond = { path = \"../second\" }\n"
        )

        File.WriteAllText(
            Path.Combine(third, "src", "main.buk"),
            "module Main; import Async.Second.{Forward}; export func Main(): i32 { return (await Forward()) catch { error => error, }; }"
        )

        let artifact =
            Buk.Compiler.Service.grantResolvedAuthority
                (Path.Combine(third, "buk.toml"))
                Helpers.runtimeAuthorityPackages
            |> Helpers.get
            |> ignore

            Buk.Compiler.Service.build (Path.Combine(third, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.True(Directory.Exists first)
        Assert.True(Directory.Exists second)
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact>]
    member _.``Std Runtime suspension uses the native scheduling package``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "buk-runtime-" + System.Guid.NewGuid().ToString("N"))

        let output = Path.Combine(root, "out")

        let runtime =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"runtime-test\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nruntime = {{ path = \"{runtime}\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeConfigError, RuntimeHost}; func Serve[C](Runtime[C] runtime): i32 { let deadline = runtime.Deadline(0); if runtime.DeadlineReached(deadline) { return 42; } return 0; } func Hosted(): i32 fails RuntimeConfigError { let config = RuntimeConfig.Create(1, 4); return await RuntimeHost.Run(config, |runtime| Serve(runtime)); } export func Main(): i32 { return (await Hosted()) catch { _ => 0, }; }"
        )

        let artifact =
            Buk.Compiler.Service.grantResolvedAuthority
                (Path.Combine(root, "buk.toml"))
                Helpers.runtimeAuthorityPackages
            |> Helpers.get
            |> ignore

            Buk.Compiler.Service.build (Path.Combine(root, "buk.toml")) output
            |> Helpers.get

        let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"

        let schedulingObject =
            File.ReadAllBytes(Path.Combine(output, "Buk.Std.Sys.Scheduling" + extension))

        Assert.Contains(
            (if OperatingSystem.IsWindows() then
                 "SwitchToThread"
             else
                 "sched_yield"),
            System.Text.Encoding.ASCII.GetString schedulingObject
        )

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact>]
    member _.``Scope owns closed one-shot work and joins it natively``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "buk-scope-" + System.Guid.NewGuid().ToString("N"))

        let output = Path.Combine(root, "out")

        let runtime =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"scope-test\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nruntime = {{ path = \"{runtime}\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Runtime.{ChildOutcome, Scope, ScopePolicy}; func Run(): i32 { use scope = Scope[i32].Create(ScopePolicy.CollectAll, 1); let captured = 42; let value = match scope.Spawn(|| captured) { .Started(child) => match await child.Join() { .Completed(result) => result, _ => 0, }, .Capacity(work) => 0, }; use outcome = await scope.Finish(); let ignored = outcome.Count(); return value; } export func Main(): i32 { return await Run(); }"
        )

        let artifact =
            Buk.Compiler.Service.grantResolvedAuthority
                (Path.Combine(root, "buk.toml"))
                Helpers.runtimeAuthorityPackages
            |> Helpers.get
            |> ignore

            Buk.Compiler.Service.build (Path.Combine(root, "buk.toml")) output
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
