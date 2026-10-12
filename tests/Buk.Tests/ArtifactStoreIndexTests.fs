// What this file is:
// Store index tests (PERF-PRODUCTS-001 T2.6). `ArtifactStoreIndexTests` is one xUnit class.
// What it does:
// Publishes synthetic entries into private LibraryArtifactStore directories and checks that the
// authenticated size and recency index replaces directory enumeration on publish and lookup, keeps
// least-recently-used eviction under the same cap, is rebuilt when corrupted, truncated, foreign or
// missing, and stays exact under concurrent publishers; an entry file the journal does not know is
// accounted and evicted by the next rebuild or sweep (an elapsed sweep interval, on a publish or a
// hit). A measurement (explicit opt-in) compares the median publish at 100 and 10,000 entries.
// Why and how:
// Eviction used to enumerate the store directory twice per publish. The index must change only that
// cost: the policy (whole entries, least recently used first, never the entry just published, within
// the cap) and the accounting stay those of the directory.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.Threading.Tasks
open Buk.Base
open Buk.Compiler
open Xunit
open Xunit.Abstractions

module private StoreIndexFixture =
    let key root =
        LibraryCacheKey.obtainIn (Path.Combine(root, "keys"))
        |> Result.mapError _.Message
        |> Helpers.get

    let entry (fill: byte) : LibraryArtifactStore.Entry =
        { Receipt = LibraryArtifactStore.LibraryInterface(Array.create 1000 fill)
          Objects = []
          Object = Array.create 100 fill
          Work = [] }

    let entryKey (index: int) = ContentHash.ofString $"entry-{index}"

    let path directory (key: ContentHash) =
        Path.Combine(directory, ContentHash.value key + ".entry")

    let entryFiles directory =
        Directory.GetFiles(directory, "*.entry") |> Array.sort

    let storedBytes directory =
        entryFiles directory |> Array.sumBy (fun file -> FileInfo(file).Length)

    let size root =
        LibraryArtifactStore.encode
            (LibraryArtifactStore.open' (Path.Combine(root, "probe")) (key root) 1L)
            (entryKey 0)
            (entry 1uy)
        |> Option.get
        |> Array.length
        |> int64

    let present directory (keys: ContentHash array) =
        keys
        |> Array.filter (path directory >> File.Exists)
        |> Array.map ContentHash.value

    let hit store (key: ContentHash) =
        match LibraryArtifactStore.lookup store LibraryArtifactStore.Library key with
        | LibraryArtifactStore.Hit _ -> ()
        | other -> failwithf "expected a hit, got %A" other

    let flip (path: string) offset =
        let bytes = File.ReadAllBytes path
        bytes[offset] <- bytes[offset] ^^^ 0x5Auy
        File.WriteAllBytes(path, bytes)

open StoreIndexFixture

[<Trait("Slice", "native"); Trait("Category", "StoreIndex")>]
type ArtifactStoreIndexTests(output: ITestOutputHelper) =

    [<Fact>]
    member _.``publishing and hitting with a valid index enumerate no store directory``() =
        let root = Helpers.testArtifactRoot "store-index-scans"
        let directory = Path.Combine(root, "store")

        let store =
            LibraryArtifactStore.open' directory (key root) LibraryArtifactStore.defaultMaxBytes

        // The first publication builds the index of the new store (one enumeration).
        LibraryArtifactStore.publish store (entryKey 0) (entry 0uy) |> Helpers.get
        let scans = LibraryArtifactStore.directoryScans directory

        for index in 1..50 do
            LibraryArtifactStore.publish store (entryKey index) (entry (byte index))
            |> Helpers.get

            hit store (entryKey (index - 1))

        // Scans are counted per store directory, so parallel tests on other stores cannot add one.
        Assert.Equal(scans, LibraryArtifactStore.directoryScans directory)
        Assert.Equal(Some(storedBytes directory, 51L), LibraryArtifactStore.indexTotals store)

    [<Fact>]
    member _.``eviction keeps the cap and retires least recently used entries; a hit refreshes recency``() =
        let root = Helpers.testArtifactRoot "store-index-lru"
        let directory = Path.Combine(root, "store")
        let size = size root
        // Room for two entries, not three.
        let store = LibraryArtifactStore.open' directory (key root) (2L * size + 1L)
        let keys = [| 0..3 |] |> Array.map entryKey

        LibraryArtifactStore.publish store keys[0] (entry 1uy) |> Helpers.get
        LibraryArtifactStore.publish store keys[1] (entry 2uy) |> Helpers.get

        // A hit on the older entry makes the other one least recently used.
        hit store keys[0]
        LibraryArtifactStore.publish store keys[2] (entry 3uy) |> Helpers.get

        Assert.Equal<string array>(
            [| keys[0]; keys[2] |] |> Array.map ContentHash.value |> Array.sort,
            present directory keys |> Array.sort
        )

        // Without a hit, the oldest entry goes; the entry just published always stays.
        LibraryArtifactStore.publish store keys[3] (entry 4uy) |> Helpers.get

        Assert.Equal<string array>(
            [| keys[2]; keys[3] |] |> Array.map ContentHash.value |> Array.sort,
            present directory keys |> Array.sort
        )

        Assert.True(storedBytes directory <= 2L * size + 1L)
        Assert.Equal(Some(storedBytes directory, 2L), LibraryArtifactStore.indexTotals store)

        for survivor in [ keys[2]; keys[3] ] do
            hit store survivor

    [<Fact>]
    member _.``a corrupted, truncated, foreign or missing index is rebuilt with exact accounting``() =
        let root = Helpers.testArtifactRoot "store-index-rebuild"
        let directory = Path.Combine(root, "store")
        let size = size root
        let store = LibraryArtifactStore.open' directory (key root) (4L * size + 1L)
        let index = Path.Combine(directory, "index")
        let mutable next = 0

        let publish () =
            LibraryArtifactStore.publish store (entryKey next) (entry (byte next))
            |> Helpers.get

            next <- next + 1

        for _ in 1..3 do
            publish ()

        let damaged (damage: unit -> unit) =
            damage ()
            let scans = LibraryArtifactStore.directoryScans directory
            publish ()
            // The damaged index was rebuilt from one enumeration of the entries.
            Assert.True(LibraryArtifactStore.directoryScans directory > scans)
            Assert.True(storedBytes directory <= 4L * size + 1L)

            Assert.Equal(
                Some(storedBytes directory, int64 (entryFiles directory).Length),
                LibraryArtifactStore.indexTotals store
            )

        damaged (fun () -> flip index (int (FileInfo(index).Length) - 50))
        damaged (fun () -> File.WriteAllBytes(index, File.ReadAllBytes(index)[.. int (FileInfo(index).Length) - 11]))
        damaged (fun () -> File.Delete index)

        // An index authenticated by another key is foreign: rebuilt, never trusted.
        let foreignRoot = Helpers.testArtifactRoot "store-index-foreign"

        let foreign =
            LibraryArtifactStore.open' (Path.Combine(foreignRoot, "store")) (key foreignRoot) (4L * size + 1L)

        LibraryArtifactStore.publish foreign (entryKey 100) (entry 9uy) |> Helpers.get
        damaged (fun () -> File.Copy(Path.Combine(foreignRoot, "store", "index"), index, true))

        // Eviction after the rebuilds still holds the cap with whole entries.
        for _ in 1..4 do
            publish ()

        Assert.Equal(4, (entryFiles directory).Length)

        for file in entryFiles directory do
            hit store (Path.GetFileNameWithoutExtension file |> ContentHash.tryParse |> Option.get)

    [<Fact>]
    member _.``a journal grown by hits is compacted to its live entries and keeps their recency``() =
        let root = Helpers.testArtifactRoot "store-index-compact"
        let directory = Path.Combine(root, "store")
        let size = size root
        let store = LibraryArtifactStore.open' directory (key root) (2L * size + 1L)
        let index = Path.Combine(directory, "index")
        LibraryArtifactStore.publish store (entryKey 0) (entry 0uy) |> Helpers.get
        LibraryArtifactStore.publish store (entryKey 1) (entry 1uy) |> Helpers.get

        // Past four records per live entry plus 4,096, the next hit compacts (PERF-PRODUCTS-001 R40): a
        // read-mostly journal stays bounded without any publication. The last hit makes entry 1
        // the most recently used, so entry 0 is the one evicted afterwards.
        let mutable largest = 0L

        for _ in 1..2100 do
            hit store (entryKey 1)
            hit store (entryKey 0)
            largest <- max largest (FileInfo(index).Length)

        hit store (entryKey 1)
        let compacted = FileInfo(index).Length
        Assert.True(compacted < largest / 10L, $"index of {compacted} bytes after {largest}")
        LibraryArtifactStore.publish store (entryKey 2) (entry 2uy) |> Helpers.get

        Assert.Equal<string array>(
            [| entryKey 1; entryKey 2 |] |> Array.map ContentHash.value |> Array.sort,
            present directory ([| 0..2 |] |> Array.map entryKey) |> Array.sort
        )

        Assert.Equal(Some(storedBytes directory, 2L), LibraryArtifactStore.indexTotals store)

    [<Fact>]
    member _.``concurrent publishers keep the index exact and the store within its cap``() =
        let root = Helpers.testArtifactRoot "store-index-concurrent"
        let directory = Path.Combine(root, "store")
        let size = size root
        let cap = 40L * size + 1L

        let stores =
            [| for _ in 1..8 -> LibraryArtifactStore.open' directory (key root) cap |]

        Parallel.For(
            0,
            stores.Length,
            fun writer ->
                for item in 0..24 do
                    let index = writer * 100 + item

                    match LibraryArtifactStore.publish stores[writer] (entryKey index) (entry (byte index)) with
                    | Ok() -> ()
                    | Error reason -> failwithf "publication %d failed: %s" index reason

                    if item % 5 = 0 then
                        LibraryArtifactStore.lookup stores[writer] LibraryArtifactStore.Library (entryKey index)
                        |> ignore
        )
        |> ignore

        let bytes = storedBytes directory
        Assert.True(bytes <= cap, $"{bytes} bytes exceed the cap {cap}")
        Assert.Equal(40, (entryFiles directory).Length)
        Assert.Equal(Some(bytes, 40L), LibraryArtifactStore.indexTotals stores[0])
        Assert.Empty(Directory.GetFiles(directory, "*.tmp"))

    [<Fact>]
    member _.``an entry the journal does not know is accounted and evicted by the next sweep or rebuild``() =
        let root = Helpers.testArtifactRoot "store-index-unindexed"
        let directory = Path.Combine(root, "store")
        let size = size root
        let cap = 4L * size + 1L
        let store = LibraryArtifactStore.open' directory (key root) cap

        let later =
            LibraryArtifactStore.withClock (fun () -> DateTime.UtcNow.AddHours 2.0) store

        // A valid entry name no journal record knows (an interrupted or foreign writer), older than
        // every indexed entry, holding three entries' bytes.
        let unindexed number =
            let file = path directory (entryKey number)
            File.WriteAllBytes(file, Array.zeroCreate (int (3L * size)))
            File.SetLastAccessTimeUtc(file, DateTime.UtcNow.AddDays -1.0)
            file

        let exact () =
            Assert.True(storedBytes directory <= cap, $"{storedBytes directory} bytes exceed the cap {cap}")

            Assert.Equal(
                Some(storedBytes directory, int64 (entryFiles directory).Length),
                LibraryArtifactStore.indexTotals store
            )

        for number in 0..1 do
            LibraryArtifactStore.publish store (entryKey number) (entry (byte number))
            |> Helpers.get

        // Within the sweep interval the journal is not reconciled: the file escapes the accounting.
        let first = unindexed 50
        LibraryArtifactStore.publish store (entryKey 2) (entry 2uy) |> Helpers.get
        Assert.True(File.Exists first)

        // Once the interval elapsed, the next publication sweeps: the file enters as least recent
        // and is the first one evicted.
        let scans = LibraryArtifactStore.directoryScans directory
        LibraryArtifactStore.publish later (entryKey 3) (entry 3uy) |> Helpers.get
        Assert.True(LibraryArtifactStore.directoryScans directory > scans)
        Assert.False(File.Exists first)

        Assert.Equal<string array>(
            [| 0..3 |] |> Array.map (entryKey >> ContentHash.value) |> Array.sort,
            present directory ([| 0..3 |] |> Array.map entryKey) |> Array.sort
        )

        exact ()

        // A hit sweeps too, so a read-mostly store never defers it.
        let second = unindexed 51
        hit (LibraryArtifactStore.withClock (fun () -> DateTime.UtcNow.AddHours 4.0) store) (entryKey 3)
        Assert.False(File.Exists second)
        exact ()

        // A rebuilt journal accounts every entry file, by access time.
        let third = unindexed 52
        File.Delete(Path.Combine(directory, "index"))
        LibraryArtifactStore.publish store (entryKey 4) (entry 4uy) |> Helpers.get
        Assert.False(File.Exists third)
        exact ()

    [<Fact>]
    member _.``unheld output locks are deleted by a sweep and by cache clean; held ones stay``() =
        let root = Helpers.testArtifactRoot "store-index-locks"
        let directory = LibraryArtifactStore.entriesDirectory root

        let store =
            LibraryArtifactStore.open' directory (key root) LibraryArtifactStore.defaultMaxBytes

        let locks () =
            Directory.GetFiles(Path.Combine(directory, "locks"), "*.lock") |> Array.sort

        let hold name =
            LibraryArtifactStore.tryHoldOutput
                store
                (Path.Combine(root, name, "app.exe"))
                Threading.CancellationToken.None
                ignore
            |> Option.get

        use held = hold "held"
        let heldFile = locks () |> Array.exactlyOne
        (hold "released").Dispose()
        Assert.Equal(2, (locks ()).Length)

        // Within the sweep interval nothing is deleted; once it elapsed, the next sweep deletes the
        // unheld lock file and keeps the held one.
        LibraryArtifactStore.publish store (entryKey 0) (entry 0uy) |> Helpers.get
        Assert.Equal(2, (locks ()).Length)

        LibraryArtifactStore.publish
            (LibraryArtifactStore.withClock (fun () -> DateTime.UtcNow.AddHours 2.0) store)
            (entryKey 1)
            (entry 1uy)
        |> Helpers.get

        Assert.Equal<string array>([| heldFile |], locks ())

        // cache clean deletes every unheld lock file at once.
        (hold "again").Dispose()
        Assert.Equal(2, (locks ()).Length)
        LibraryArtifactStore.cleanRoot root |> Helpers.get |> ignore
        Assert.Equal<string array>([| heldFile |], locks ())
        held.Dispose()
        LibraryArtifactStore.cleanRoot root |> Helpers.get |> ignore
        Assert.Empty(locks ())

    // Plan §10.3 T2.6: the median publish at 10,000 entries is at most 1.2x the median at 100.
    [<Fact; Trait("Category", "Measurement")>]
    member _.``publish cost is independent of store size (100 versus 10,000 entries, 20 runs)``() =
        // A measurement, not an assertion (PERF-PRODUCTS-001 R18): it runs its 10,000-entry store only on
        // request (BUK_MEASURE=1 and an explicit filter) and reports the medians.
        let root = Helpers.testArtifactRoot "store-index-measure"

        let median count =
            let directory = Path.Combine(root, $"store-{count}")

            let store =
                LibraryArtifactStore.open' directory (key root) LibraryArtifactStore.defaultMaxBytes

            for index in 0 .. count - 1 do
                LibraryArtifactStore.publish store (entryKey index) (entry (byte index))
                |> Helpers.get

            let samples =
                [| for run in 0..19 ->
                       let timer = Stopwatch.StartNew()

                       LibraryArtifactStore.publish store (entryKey (count + run)) (entry (byte run))
                       |> Helpers.get

                       timer.Elapsed.TotalMilliseconds |]
                |> Array.sort

            let value = (samples[9] + samples[10]) / 2.0
            output.WriteLine $"entries={count} median={value:F3}ms min={samples[0]:F3}ms max={samples[19]:F3}ms"
            value

        if Environment.GetEnvironmentVariable "BUK_MEASURE" <> "1" then
            output.WriteLine "measurement not requested (BUK_MEASURE=1)"
        else
            let small = median 100
            let large = median 10000
            output.WriteLine $"ratio={large / small:F3}"
