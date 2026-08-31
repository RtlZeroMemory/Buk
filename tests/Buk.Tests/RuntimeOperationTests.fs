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

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.runtimeAuthorityPackages
        |> Helpers.get
        |> ignore

        Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))

    let buildAndRun name source =
        build name source |> Helpers.get |> _.ExecutablePath |> Helpers.run

    [<Fact>]
    member _.``Runtime producer completion drains to the terminal value``() =
        let result =
            buildAndRun
                "operation-terminal"
                "module Main; import Std.Runtime.{ExternalCompleter}; export func Main(): i32 { use producer = ExternalCompleter[i32].Create(); use operation = producer.Complete(42); return match await operation.CancelAndDrain() { .Completed(value) => value, .Cancelled(_) => 0, }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``Operation Result completion remains data``() =
        let result =
            buildAndRun
                "operation-result-data"
                "module Main; import Std.Runtime.{ExternalCompleter}; union E { Bad } union Stored[T,E] { Ok(T), Err(E) } export func Main(): i32 { use producer = ExternalCompleter[Stored[i32,E]].Create(); use operation = producer.Complete(Stored[i32,E].Err(E.Bad)); let completion = await operation.Await(); return match completion { .Ok(value) => value, .Err(_) => 42, }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``ExternalCompleter producer authority is one shot``() =
        let result =
            buildAndRun
                "external-completer"
                "module Main; import Std.Runtime.{ExternalCompleter}; export func Main(): i32 { use producer = ExternalCompleter[i32].Create(); use operation = producer.Complete(42); return await operation.Await(); }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``Select Two uses deterministic source order when both are ready``() =
        let result =
            buildAndRun
                "select-source-order"
                "module Main; import Std.Runtime.{ExternalCompleter, Select}; export func Main(): i32 { use firstProducer = ExternalCompleter[i32].Create(); use secondProducer = ExternalCompleter[i32].Create(); use first = firstProducer.Complete(42); use second = secondProducer.Complete(7); use selected = await Select.Two(take first, take second); let outcome = selected.Outcome; selected.Abandon(); return match outcome { .First(value) => value, .Second(value) => value, .DeadlineElapsed => 0, }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``IoBuffer owns stable backing across suspension``() =
        let result =
            buildAndRun
                "io-buffer-retained"
                "module Main; import Std.Runtime.{IoBuffer, RuntimeConfig, RuntimeConfigError, RuntimeHost}; func Suspend(): i32 fails RuntimeConfigError { let config = RuntimeConfig.Create(1, 4); return await RuntimeHost.Run(config, |runtime| 0); } func Run(in: Allocator storage): i32 fails AllocError { use buffer = IoBuffer.Register(42, in: storage); let capacity = buffer.Capacity(); let marker = (await Suspend()) catch { _ => 1, }; if marker == 0 { if capacity == 42 { return 42; } } return 0; } export func Main(in: Allocator storage): i32 { return (await Run(in: storage)) catch { error => 0, }; }"

        Assert.Equal(42, result)

    [<Fact>]
    member _.``Runtime construction and suspension shims stay producer-private``() =
        let sources =
            [ "operation-private-constructor",
              "module Main; import Std.Runtime.{Operation}; export func Main(): i32 { use operation = Operation[i32].Completed(42); return await operation.Await(); }"
              "child-private-constructor",
              "module Main; import Std.Runtime.{Child}; export func Main(): i32 { use child = Child[i32,i32].Completed(42); return 0; }"
              "runtime-private-suspension",
              "module Main; import Std.Runtime.{RuntimeSuspendOnce}; export func Main(): i32 { return await RuntimeSuspendOnce(42); }" ]

        for name, source in sources do
            match build name source with
            | Error _ -> ()
            | Ok _ -> failwith $"private Runtime construction surface '{name}' was exported"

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
