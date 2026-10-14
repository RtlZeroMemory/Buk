// What this file is:
// Concurrent LLVM emission parity and native worker-lifetime tests.
// What it does:
// Emits sixteen distinct admitted programs serially and at explicit jobs 1, 2 and 8.
// Why and how:
// One injected budget owns every emission; exact object bytes and counters prove parity and release.
namespace Buk.Tests

open System
open System.IO
open System.Text.RegularExpressions
open System.Threading
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Xunit

[<Trait("Slice", "workers"); Trait("Category", "Native"); Trait("Category", "PerfParity")>]
type WorkerEmissionTests() =
    [<Theory; InlineData(1); InlineData(2); InlineData(8)>]
    member _.``sixteen concurrent LLVM programs exactly match serial object bytes``(jobs: int) =
        let budget = WorkerBudget.create WorkerBudget.shared.Capacity jobs

        let units =
            [| for index in 0..15 ->
                   let source =
                       $"module Main; func Marker(): StringView {{ return \"case-{index}\"; }} func Add(value: i32): i32 {{ return value + {index}; }} export func Main(): i32 {{ return Add({42 - index}); }}"

                   Helpers.codegenReadySource source
                   |> Abi.planVerified Helpers.target
                   |> Helpers.get |]

        let emit unit =
            Backend.emitVerifiedObject budget jobs None CancellationToken.None false unit
            |> Helpers.get
            |> _.Objects

        let serial = Array.map emit units

        for _ in 1..5 do
            let width = min jobs budget.Capacity
            use entered = new Barrier(width)
            use first = new ThreadLocal<bool>(fun () -> true)

            let concurrent =
                budget.Map(
                    jobs,
                    CancellationToken.None,
                    units,
                    fun unit ->
                        if first.Value then
                            first.Value <- false
                            Assert.True(entered.SignalAndWait(TimeSpan.FromSeconds 20.0))

                        emit unit
                )

            for index in 0..15 do
                NativeSupport.assertObjects serial[index] concurrent[index]

            Assert.Equal(0, budget.Active)

        Assert.Equal(min jobs WorkerBudget.shared.Capacity, budget.Peak)

    [<Theory; InlineData(2); InlineData(8)>]
    member _.``one multi-partition plan emits identical ordered objects at serial and parallel jobs``(jobs: int) =
        let declarations =
            [ for index in 0..99 -> $"func F{index:D3}(value: i32): i32 {{ return value + {index}; }}" ]

        let calls = [ for index in 0..99 -> $"F{index:D3}({index})" ] |> String.concat " + "

        let unit =
            Helpers.codegenReadySource (
                "module Main; "
                + String.concat " " declarations
                + $" export func Main(): i32 {{ return {calls}; }}"
            )
            |> Abi.planVerified Helpers.target
            |> Helpers.get

        let budget = WorkerBudget.create WorkerBudget.shared.Capacity 8

        let serial =
            Backend.emitVerifiedObject budget 1 None CancellationToken.None false unit
            |> Helpers.get

        Assert.True(NativeObjects.entries serial.Objects |> List.length >= 3)

        let widened =
            Backend.emitVerifiedObject budget jobs None CancellationToken.None false unit
            |> Helpers.get

        NativeSupport.assertObjects serial.Objects widened.Objects
        Assert.Equal(serial.CodegenIdentity, widened.CodegenIdentity)
        Assert.Equal(serial.LlvmTextRenderCount, widened.LlvmTextRenderCount)

        Assert.Equal<CleanupWorkReceipt list>(
            NativeObjects.entries serial.Objects |> List.map _.CleanupWork,
            NativeObjects.entries widened.Objects |> List.map _.CleanupWork
        )

        let serialText =
            Backend.renderVerified budget 1 CancellationToken.None false unit |> Helpers.get

        let widenedText =
            Backend.renderVerified budget jobs CancellationToken.None false unit
            |> Helpers.get

        Assert.Equal(serialText, widenedText)
        Assert.Equal(0, budget.Active)

    [<Fact>]
    member _.``cleanup capacity failure and pre-cancelled emission match at parallel jobs``() =
        let wrappers =
            [ yield "struct Leaf { Value: List[i32]; }"
              for index in 1..15 do
                  yield $"struct Node{index} {{ Left: Node{index - 1}; Right: Node{index - 1}; }}" ]
            |> String.concat " "
            |> fun declarations -> declarations.Replace("Node0", "Leaf")

        let unit =
            Helpers.codegenReadySource
                $"module Main; {wrappers} func Drop(take value: Shared[Node15]) {{ value.Release(); return; }} export func Main(): i32 {{ return 42; }}"
            |> Abi.plan Helpers.target
            |> Helpers.get

        for jobs in [ 1; 8 ] do
            match Backend.render WorkerBudget.shared jobs CancellationToken.None unit with
            | Error problem -> Assert.StartsWith("LLVM003 value cleanup emission exceeds", problem)
            | Ok _ -> failwith "exponential cleanup emission was admitted"

        let budget = WorkerBudget.create 8 8

        let small =
            Helpers.codegenReadySource "module Main; export func Main(): i32 { return 42; }"
            |> Abi.planVerified Helpers.target
            |> Helpers.get

        use cancellation = new CancellationTokenSource()
        cancellation.Cancel()

        Assert.ThrowsAny<OperationCanceledException>(fun () ->
            Backend.emitVerifiedObject budget 8 None cancellation.Token false small
            |> ignore)
        |> ignore

        Assert.Equal(0, budget.Active)

    [<Fact>]
    member _.``canceled emission never acquires a native worker and a fresh emission still succeeds``() =
        let budget = WorkerBudget.create 8 1

        let unit =
            Helpers.codegenReadySource "module Main; export func Main(): i32 { return 42; }"
            |> Abi.planVerified Helpers.target
            |> Helpers.get

        use cancellation = new CancellationTokenSource()
        cancellation.Cancel()

        Assert.ThrowsAny<OperationCanceledException>(fun () ->
            Backend.emitVerifiedObject budget 1 None cancellation.Token false unit |> ignore)
        |> ignore

        Assert.Equal(0, budget.Active)
        Assert.Equal(0, budget.Peak)

        let artifact =
            Backend.emitVerifiedObject budget 1 None CancellationToken.None false unit
            |> Helpers.get

        Assert.NotEmpty(NativeObjects.entries artifact.Objects)
        Assert.Equal(0, budget.Active)

[<Trait("Slice", "workers"); Trait("Slice", "architecture"); Trait("Category", "Architecture")>]
type WorkerBudgetArchitectureTests() =
    [<Fact>]
    member _.``only the LLVM observation owner constructs native image witnesses``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let mintSites =
            Directory.EnumerateFiles(Path.Combine(repository, "src"), "*.fs", SearchOption.AllDirectories)
            |> Seq.collect (fun path ->
                Regex.Matches(File.ReadAllText path, @"\bNativeImageObservation\s*\(")
                |> Seq.cast<Match>
                |> Seq.map (fun occurrence -> path, occurrence.Index))
            |> Seq.toList

        let path, _ = Assert.Single mintSites
        Assert.Equal(Path.Combine(repository, "src", "Buk.Backend.Llvm", "LlvmModule.fs"), path)
        let source = File.ReadAllText path
        Assert.Contains("[<Sealed>]", source)
        Assert.Matches(@"type NativeImageObservation\s+internal\s*\(", source)
        Assert.DoesNotContain("NativeImageObservation\n    public", source)

    [<Fact>]
    member _.``LLVM uses the shared worker owner and contains no process-wide backend emission lock``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory
        let directory = Path.Combine(repository, "src", "Buk.Backend.Llvm")
        let moduleSource = File.ReadAllText(Path.Combine(directory, "LlvmModule.fs"))
        Assert.DoesNotContain("nativeEmissionGate", moduleSource)
        Assert.Contains("workers.Run", moduleSource)

        for path in Directory.EnumerateFiles(directory, "*.fs") do
            let source = File.ReadAllText path
            // Only the R52 resolver's exact initialization lock is permitted; scan all other text.
            let outsideResolverLock =
                if Path.GetFileName path = "LlvmModule.fs" then
                    let sites = Regex.Matches(source, @"(?m)^\s*lock\s+gate\s+\(fun\s+\(\)\s+->")
                    let site = Assert.Single sites

                    let initialization =
                        source.IndexOf("    let private initialization =", StringComparison.Ordinal)

                    let initialized =
                        source.IndexOf(
                            "            LLVM.InitializeX86TargetInfo()",
                            initialization,
                            StringComparison.Ordinal
                        )

                    Assert.True(initialization >= 0 && initialized > initialization)
                    Assert.InRange(site.Index, initialization, initialized - 1)
                    source.Remove(site.Index, site.Length)
                else
                    source

            Assert.DoesNotMatch(@"(?m)^\s*lock\s+", outsideResolverLock)
            Assert.DoesNotContain("Monitor.Enter", source)
            Assert.DoesNotContain("SemaphoreSlim", source)

[<CollectionDefinition("TargetMachinePool", DisableParallelization = true)>]
type TargetMachinePoolCollection() = class end

/// Runs alone: the live-machine count is process-wide, so no other emission may overlap it.
[<Collection("TargetMachinePool"); Trait("Slice", "workers"); Trait("Category", "Native")>]
type TargetMachinePoolTests() =
    [<Fact>]
    member _.``emission from short-lived threads keeps live target machines within the retention bound``() =
        let unit =
            Helpers.codegenReadySource
                "module Main; func Add(value: i32): i32 { return value + 1; } export func Main(): i32 { return Add(41); }"
            |> Abi.planVerified Helpers.target
            |> Helpers.get

        let budget = WorkerBudget.create WorkerBudget.shared.Capacity 1

        let emit () =
            Backend.emitVerifiedObject budget 1 None CancellationToken.None false unit
            |> Helpers.get
            |> _.Objects

        let expected = emit ()
        let before = Backend.liveTargetMachines ()
        // Each dedicated thread emits once and retires, as idle thread-pool workers do in the host.
        let threads = 2 * WorkerBudget.shared.Capacity + 3

        for _ in 1..threads do
            let mutable emitted = None
            let thread = Thread(fun () -> emitted <- Some(emit ()))
            thread.Start()
            Assert.True(thread.Join(TimeSpan.FromSeconds 60.0))
            NativeSupport.assertObjects expected (Option.get emitted)

        // One target/policy key: at most the process worker ceiling stays alive.
        Assert.InRange(Backend.liveTargetMachines () - before, 0, WorkerBudget.shared.Capacity)
