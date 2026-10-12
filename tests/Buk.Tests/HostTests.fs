// What this file is:
// Compile-host retention tests (PERF-IDENTITY-001 FRONT2, T4.9).
// What it does:
// Checks the workspace retention a compile host enables in its process context: the managed heap
// reaches a plateau over 50 edit/revert cycles of one workspace, the retained workspaces are a
// bounded LRU, and a request that does not complete drops its workspace's retained products.
// Why and how:
// The host keeps the last completed snapshot's query products per workspace (spec T4.9, HOST1):
// RetainCurrent sweeps everything the request did not reach, so the retained set is the current
// snapshot's and the heap after a forced compacting collection stays flat once the workload is
// warm (§10.5: at most 5% growth after cycle 10). The plateau class runs alone (heap readings are
// process-wide); the 50k plateau is measured at the gate, not here.
namespace Buk.Tests

open System
open System.IO
open System.Runtime
open Buk.Base
open Buk.Compiler
open Buk.Semantics
open Xunit

[<CollectionDefinition("HostPlateau", DisableParallelization = true)>]
type HostPlateauCollection() = class end

[<Collection("HostPlateau"); Trait("Slice", "driver"); Trait("Category", "HostRetention")>]
type HostTests() =

    let heapAfterCompaction () =
        GCSettings.LargeObjectHeapCompactionMode <- GCLargeObjectHeapCompactionMode.CompactOnce
        GC.Collect(2, GCCollectionMode.Forced, true, true)
        GC.WaitForPendingFinalizers()
        GC.Collect(2, GCCollectionMode.Forced, true, true)
        GC.GetTotalMemory false

    [<Fact>]
    member _.``the retained heap reaches a plateau over 50 edit and revert cycles``() =
        let pin =
            BodyReuseParity.package
                "host-plateau"
                [ "src/base.buk",
                  "module Fix.Base;\n\n"
                  + "internal func Scale(value: i32): i32 { return value * 2; }\n\n"
                  + "internal func Same[T](value: T): T requires T: Copy { return value; }\n"
                  "src/main.buk",
                  "module Main;\n\nimport Fix.Use.{Compute};\n\nexport func Main(): i32 { return Compute(); }\n"
                  "src/use.buk",
                  "module Fix.Use;\n\nimport Fix.Base.{Scale, Same};\n\n"
                  + "internal func Compute(): i32 { return Scale(20) + Same(2); }\n" ]

        let context: IncrementalParity.Context =
            { Memo = LibraryCompilationMemo.create LibraryCompilationMemo.defaultCapacity
              Store = Path.Combine(pin.Root, "store") }

        LibraryCompilationMemo.retainWorkspaces context.Memo LibraryCompilationMemo.defaultWorkspaces
        let output = Path.Combine(pin.Root, "out")
        let source = Path.Combine(pin.Root, "src", "base.buk")
        let original = File.ReadAllText source
        // Each cycle's edit is a new snapshot (its leaf constant moves), so the build misses every
        // whole-build cache and replays the unchanged bodies; the revert restores the original.
        let edited (cycle: int) =
            original.Replace("return value * 2;", $"return value * 2 + {cycle} - {cycle};")

        let build () =
            let observation, queries = IncrementalParity.observe pin context output
            Assert.Equal(0, observation.Exit)
            let queries = queries.Value

            let counter name =
                queries.Counters()
                |> List.tryFind (fst >> (=) name)
                |> Option.map snd
                |> Option.defaultValue 0L

            queries.Statistics().CacheEntries, counter "bodies-replayed"

        build () |> ignore
        let heaps = ResizeArray<int64>()
        let entries = ResizeArray<int>()
        let replayed = ResizeArray<int64>()

        for cycle in 1..50 do
            File.WriteAllText(source, edited cycle)
            let retained, replays = build ()
            entries.Add retained
            replayed.Add replays
            File.WriteAllText(source, original)
            build () |> ignore
            heaps.Add(heapAfterCompaction ())

        // Every edit replayed the unchanged bodies, and retained one snapshot's products.
        Assert.All(replayed, fun count -> Assert.True(count >= 3L, $"an edit replayed {count} bodies"))
        // Each cycle retains exactly the current snapshot's products.
        Assert.All(entries, fun count -> Assert.Equal(entries[1], count))
        let baseline = heaps[9]
        let peak = heaps |> Seq.skip 10 |> Seq.max

        Assert.True(
            float peak <= float baseline * 1.05,
            $"""heap grew from {baseline} to {peak} after cycle 10: {heaps |> Seq.map string |> String.concat ","}"""
        )

    [<Fact>]
    member _.``retained workspaces are a bounded LRU and an incomplete request drops its workspace``() =
        let memo = LibraryCompilationMemo.create 4
        LibraryCompilationMemo.retainWorkspaces memo 2

        let request workspace succeeded =
            let queries, complete =
                LibraryCompilationMemo.workspaceQueries memo workspace QueryLimits.defaults false

            complete succeeded
            queries

        let first = request "a" true
        request "b" true |> ignore

        Assert.Equal<string list>(
            [ "b"; "a" ],
            LibraryCompilationMemo.retainedWorkspaces memo
            |> List.map (fun key -> key.Split('|')[0])
        )
        // Using `a` again makes it most recent; a third workspace evicts the least recent (`b`).
        Assert.True(obj.ReferenceEquals(first, request "a" true))
        request "c" true |> ignore

        Assert.Equal<string list>(
            [ "c"; "a" ],
            LibraryCompilationMemo.retainedWorkspaces memo
            |> List.map (fun key -> key.Split('|')[0])
        )
        // Cancellation, capacity or an infrastructure failure drops the workspace's products.
        request "a" false |> ignore

        Assert.Equal<string list>(
            [ "c" ],
            LibraryCompilationMemo.retainedWorkspaces memo
            |> List.map (fun key -> key.Split('|')[0])
        )

        Assert.False(obj.ReferenceEquals(first, request "a" true))
        // Retention off (a one-shot CLI) keeps nothing.
        LibraryCompilationMemo.retainWorkspaces memo 0
        Assert.Empty(LibraryCompilationMemo.retainedWorkspaces memo)
