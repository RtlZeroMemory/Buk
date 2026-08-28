namespace Buk.Tests

open System
open System.IO
open Buk.Compiler
open Xunit

[<Trait("Category", "Async")>]
type RuntimeOperationTests() =
    let build name (source: string) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", name + "-" + Guid.NewGuid().ToString("N"))

        let runtime =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nruntime = {{ path = \"{runtime}\" }}\n"
        )

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)
        Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))

    let buildAndRun name source =
        build name source |> Helpers.get |> _.ExecutablePath |> Helpers.run

    [<Fact>]
    member _.``Operation completion and cancellation drain are distinct terminal outcomes``() =
        let result =
            buildAndRun
                "operation-terminal"
                "module Main; import Std.Runtime.{CancellationOutcome, Operation}; export func Main(): i32 suspends always { use ready = Operation[i32].Completed(40); let value = await ready.Await(); use pending = Operation[i32].Pending(2); let cancelled = await pending.CancelAndDrain(); return value + match cancelled { .Cancelled(_) => 2, .Completed(completion) => completion, }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``Operation Result completion remains data``() =
        let result =
            buildAndRun
                "operation-result-data"
                "module Main; import Std.Runtime.{Operation}; union E { Bad } union Stored[T,E] { Ok(T), Err(E) } export func Main(): i32 suspends always { use operation = Operation[Stored[i32,E]].Completed(Stored[i32,E].Err(E.Bad)); let completion = await operation.Await(); return match completion { .Ok(value) => value, .Err(_) => 42, }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``ExternalCompleter producer authority is one shot``() =
        let result =
            buildAndRun
                "external-completer"
                "module Main; import Std.Runtime.{ExternalCompleter}; export func Main(): i32 suspends always { use producer = ExternalCompleter[i32].Create(); use operation = producer.Complete(42); return await operation.Await(); }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``Select Two uses deterministic source order when both are ready``() =
        let result =
            buildAndRun
                "select-source-order"
                "module Main; import Std.Runtime.{Operation, Select}; export func Main(): i32 suspends always { use first = Operation[i32].Completed(42); use second = Operation[i32].Completed(7); use selected = await Select.Two(take first, take second); let outcome = selected.Outcome; selected.Abandon(); return match outcome { .First(value) => value, .Second(value) => value, .DeadlineElapsed => 0, }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``Select Two observes a ready second operation``() =
        let result =
            buildAndRun
                "select-second-ready"
                "module Main; import Std.Runtime.{Operation, Select}; export func Main(): i32 suspends always { use first = Operation[i32].Pending(1); use second = Operation[i32].Completed(42); use selected = await Select.Two(take first, take second); let outcome = selected.Outcome; selected.Abandon(); return match outcome { .First(value) => value, .Second(value) => value, .DeadlineElapsed => 0, }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``IoBuffer owns stable backing across suspension``() =
        let result =
            buildAndRun
                "io-buffer-retained"
                "module Main; import Std.Runtime.{IoBuffer, RuntimeSuspendOnce}; func Run(in: Allocator storage): i32 fails AllocError suspends always { use buffer = IoBuffer.Register(42, in: storage); let capacity = buffer.Capacity(); let ignored = await RuntimeSuspendOnce(0); if capacity == 42 { return 42; } return 0; } export func Main(in: Allocator storage): i32 suspends always { return (await Run(in: storage)) catch { error => 0, }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``Deadline domain mismatch is rejected statically``() =
        match
            build
                "deadline-domain-mismatch"
                "module Main; import Std.Runtime.{Deadline, Runtime}; func Wrong[A,B](Runtime[A] runtime, Deadline[B] deadline): bool { return runtime.DeadlineReached(deadline); } export func Main(): i32 { return 42; }"
        with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM019")
        | result -> failwithf "cross-runtime deadline was admitted: %A" result

    [<Fact>]
    member _.``RuntimeConfig rejects unsupported worker topology``() =
        let result =
            buildAndRun
                "runtime-worker-bound"
                "module Main; import Std.Runtime.{RuntimeConfig, RuntimeConfigError}; func Check(): i32 fails RuntimeConfigError { let config = RuntimeConfig.Create(2, 4); return 0; } export func Main(): i32 { return Check() catch { .UnsupportedWorkerCount => 42, _ => 0, }; }"

        Assert.Equal(42, result)
