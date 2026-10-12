// What this file is:
// Request and CLI worker-configuration tests.
// What it does:
// Checks host defaults, explicit option precedence, shared injection and invalid-setting refusal.
// Why and how:
// Immutable request environments keep concurrent test configuration out of process-global state.
namespace Buk.Tests

open System.Collections.Generic
open System.IO
open Buk.Base
open Buk.Compiler
open Buk.Semantics
open Xunit

[<Trait("Slice", "workers"); Trait("Category", "WorkerConfiguration")>]
type WorkerConfigurationTests() =
    let request setting =
        let request = BuildRequest.ofProcess ()

        let variables =
            Dictionary<string, string>(request.Environment, BuildRequest.environmentComparer)

        variables.Remove "BUK_JOBS" |> ignore

        for name, value in setting do
            variables[name] <- value

        { request with
            Environment =
                BuildRequest.environment (variables |> Seq.map (fun pair -> pair.Key, pair.Value))
                |> Helpers.get }

    [<Fact>]
    member _.``CLI host and test requests share the counting owner with their distinct defaults``() =
        let test = request []

        let cli =
            { BuildRequest.ofCommandLine [||] with
                Environment = test.Environment }

        Assert.Same(WorkerBudget.shared, test.Workers)
        Assert.Same(test.Workers, cli.Workers)
        Assert.Equal(Ok 1, BuildRequest.jobs test)
        Assert.Equal(Ok WorkerBudget.shared.Capacity, BuildRequest.jobs cli)
        Assert.Equal(Ok 1, BuildRequest.jobs { test with UserStore = true })
        let work = CompilationHost.compilationWork test QueryLimits.defaults |> Helpers.get
        Assert.Same(test.Workers, work.Workers)
        Assert.Equal(1, work.Jobs)

    [<Theory; InlineData("1"); InlineData("2"); InlineData("8")>]
    member _.``test-host explicit jobs use the same process ceiling``(jobs: string) =
        let test = request [ "BUK_JOBS", jobs ]
        let work = CompilationHost.compilationWork test QueryLimits.defaults |> Helpers.get
        Assert.Equal(min (int jobs) WorkerBudget.shared.Capacity, work.Jobs)
        Assert.Same(WorkerBudget.shared, work.Workers)

    [<Fact>]
    member _.``parsed build jobs override invalid environment and invalid selected jobs refuse work``() =
        let parsed =
            CommandLine.parse [| "build"; "buk.toml"; "--out"; "out"; "--jobs"; "2" |]

        let jobs =
            match parsed with
            | CommandLine.Run invocation -> CommandLine.tryOption CommandLine.Flag.Jobs invocation
            | _ -> failwith "build --jobs was not parsed"

        let selected =
            { request [ "BUK_JOBS", "invalid" ] with
                JobsOverride = jobs }

        Assert.Equal(Ok(min 2 WorkerBudget.shared.Capacity), BuildRequest.jobs selected)
        Assert.True(Result.isError (BuildRequest.jobs (request [ "BUK_JOBS", "invalid" ])))

        let invalid =
            { selected with
                JobsOverride = Some "0" }

        let queries = QueryExecutor()
        Assert.True(Result.isError (CompilationHost.compilationWorkOn invalid queries))
        Assert.Empty(queries.Statistics().RequestWork)

    [<Fact>]
    member _.``sessions reject invalid jobs before constructing a driver``() =
        let test = request []
        let root = Helpers.testArtifactRoot "session-worker-config"
        let manifest = Path.Combine(root, "buk.toml")
        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            manifest,
            "[package]\nname = \"worker-config\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"
        )

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), "module Main; export func Main(): i32 { return 42; }")
        let session, _ = PackageCompilation.createSessionFor test manifest |> Helpers.get
        let invalid = { test with JobsOverride = Some "0" }
        let queries = QueryExecutor()

        let rejected =
            PackageCompilation.sessionFromSnapshot LibraryCompilationMemo.shared invalid queries session.Snapshot

        Assert.True(Result.isError rejected)
        Assert.Empty(queries.Statistics().RequestWork)

        let budget = WorkerBudget.create WorkerBudget.shared.Capacity 1
        let bounded = { test with Workers = budget }

        let work =
            CompilationHost.compilationWork bounded QueryLimits.defaults |> Helpers.get

        let inputs =
            DriverInputs.ofSnapshot work session.Snapshot "release" session.Snapshot.ToolchainIdentity [] (fun _ ->
                Assert.Equal(1, budget.Active)
                Error(InfrastructureFailure "root worker scope"))

        let driver =
            CompilationDriver(work.Queries, bounded.Cancellation, inputs, DriverRoute.consumer)

        match driver.Imports() with
        | Error(InfrastructureFailure "root worker scope") -> ()
        | _ -> failwith "driver did not preserve its import failure"

        Assert.Equal(0, budget.Active)
        Assert.Equal(1, budget.Peak)
