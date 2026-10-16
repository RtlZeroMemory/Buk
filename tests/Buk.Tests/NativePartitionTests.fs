// What this file is:
// Native partition planning and publication boundary tests.
// What it does:
// Exercises fixed bucket boundaries, sealed membership, immutable images and actual-work
// receipt admission, including shared-helper conflicts and the original cleanup limit.
// Why and how:
// Pure admission probes and actual emission probes complement native execution: byte hashing or a
// successful compilation alone proves cleanup admission or complete partition membership.
namespace Buk.Tests

open System
open System.IO
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Semantics
open Xunit

[<Trait("Slice", "backend"); Trait("Category", "NativePartitions")>]
type NativePartitionTests() =
    let prepareSource source =
        Helpers.codegenReadySource source
        |> Abi.planVerified Helpers.target
        |> Helpers.get

    let emitSource source =
        prepareSource source
        |> Backend.emitVerifiedObject Buk.Base.WorkerBudget.shared 1 None System.Threading.CancellationToken.None false
        |> Helpers.get

    let scalarFunctions () =
        [ for index in 0..69 -> $"func F{index:D3}(): i32 {{ return {if index = 69 then 42 else 0}; }}" ]

    let scalarCalls () =
        [ for index in 0..69 -> $"F{index:D3}()" ] |> String.concat " + "

    let scalarProgram declarations calls =
        "module Main; "
        + String.concat " " declarations
        + $" export func Main(): i32 {{ return {calls}; }}"

    let object key codegen work =
        let image = ImmutableBytes.ofArray [| 1uy; 2uy; 3uy |]

        { PartitionKey = key
          CodegenIdentity = codegen
          ImageIdentity = NativeObjects.imageIdentity image
          Image = image
          CleanupWork = work }

    let work owner count : CleanupOwnerWork =
        { Owner = owner
          Operations = List.replicate count { TypeKey = "type:owner" } }

    [<Theory>]
    [<InlineData(0, 1)>]
    [<InlineData(1, 1)>]
    [<InlineData(64, 1)>]
    [<InlineData(65, 2)>]
    [<InlineData(128, 2)>]
    [<InlineData(129, 4)>]
    [<InlineData(8192, 128)>]
    [<InlineData(8193, 256)>]
    [<InlineData(16384, 256)>]
    [<InlineData(Int32.MaxValue, 256)>]
    member _.``bucket table counts concrete functions and clamps without overflow``(count, expected) =
        Assert.Equal(expected, EmissionPlan.bucketCount count)

    [<Fact>]
    member _.``bucket selection uses the unsigned big endian digest prefix``() =
        // SHA-256("abc") starts ba7816bf8f01cfea: the low byte gives bucket 234 at 256.
        let key = StableKey.create "abc" |> Helpers.get |> FunctionKeys.declared
        Assert.Equal(234, EmissionPlan.bucketOf 256 key)
        Assert.Equal(106, EmissionPlan.bucketOf 128 key)
        Assert.Equal(2, EmissionPlan.bucketOf 8 key)
        Assert.Equal(0, EmissionPlan.bucketOf 1 key)

        Assert.Throws<ArgumentException>(fun () -> EmissionPlan.bucketOf 3 key |> ignore)
        |> ignore

    [<Fact>]
    member _.``native objects freeze bytes and refuse invalid order hashes and work``() =
        let codegen = ContentHash.ofString "codegen"
        let support = object "support" codegen []
        let bucket = object "bucket-000" codegen []
        let set = NativeObjects.createSet [ support; bucket ] |> Helpers.get
        let copied = (NativeObjects.entries set).Head.Image.ToArray()
        copied[0] <- 99uy
        Assert.Equal(1uy, (NativeObjects.entries set).Head.Image[0])

        for entries in
            [ []
              [ bucket; support ]
              [ support; support ]
              [ { support with
                    PartitionKey = "bucket-256" } ]
              [ { support with
                    ImageIdentity = ContentHash.ofString "wrong" } ]
              [ { support with
                    CleanupWork = Unchecked.defaultof<CleanupWorkReceipt> } ]
              [ { support with
                    CleanupWork = [ work "helper" 1; work "helper" 1 ] } ] ] do
            Assert.True(NativeObjects.createSet entries |> Result.isError)

    [<Theory>]
    [<InlineData(16383, true)>]
    [<InlineData(16384, true)>]
    [<InlineData(16385, false)>]
    member _.``cleanup bound is global across partition receipts``(total, accepted) =
        let first = total / 2
        let receipts = [ [ work "support" first ]; [ work "bucket" (total - first) ] ]

        if accepted then
            Assert.Equal(Ok(), EmissionPlan.checkCleanupWork receipts)
        else
            Assert.Equal(Error EmissionPlan.CleanupWorkFailure, EmissionPlan.checkCleanupWork receipts)

    [<Fact>]
    member _.``equal shared helper receipts count once and unequal receipts refuse``() =
        let helper = work "shared-helper" 100
        let receipts = [ [ helper; work "first" 8000 ]; [ helper; work "second" 8284 ] ]
        Assert.Equal(Ok(), EmissionPlan.checkCleanupWork receipts)

        let conflict =
            { helper with
                Operations = { TypeKey = "different" } :: helper.Operations.Tail }

        Assert.Equal(
            Error "LLVM002 conflicting shared native cleanup work receipts",
            EmissionPlan.checkCleanupWork [ [ helper ]; [ conflict ] ]
        )

    [<Fact>]
    member _.``publication requires every sealed partition and matching codegen identity``() =
        let unit =
            Helpers.codegenReadySource "module Main; export func Main(): i32 { return 42; }"
            |> Abi.planVerified Helpers.target
            |> Helpers.get

        let plan =
            EmissionPlan.create (Abi.value unit).CExports true None [] unit |> Helpers.get

        let objects =
            EmissionPlan.partitions plan
            |> List.map (fun partition ->
                object (EmissionPlan.partitionKey partition) (EmissionPlan.codegenIdentity partition) [])

        Assert.True(EmissionPlan.admitObjects plan objects |> Result.isOk)
        Assert.True(EmissionPlan.admitObjects plan objects.Tail |> Result.isError)

        Assert.True(
            EmissionPlan.admitObjects
                plan
                ({ objects.Head with
                    CodegenIdentity = ContentHash.ofString "other" }
                 :: objects.Tail)
            |> Result.isError
        )

        let artifact =
            Backend.emitVerifiedObject
                Buk.Base.WorkerBudget.shared
                1
                None
                System.Threading.CancellationToken.None
                false
                unit
            |> Helpers.get

        Assert.Equal<string list>(
            objects |> List.map _.PartitionKey,
            NativeObjects.entries artifact.Objects |> List.map _.PartitionKey
        )

        Assert.Equal(0, artifact.LlvmTextRenderCount)

    [<Fact>]
    member _.``declaration order preserves every emitted partition image``() =
        let functions = scalarFunctions ()
        let calls = scalarCalls ()

        let emit declarations =
            scalarProgram declarations calls |> emitSource |> _.Objects

        let original = emit functions |> NativeObjects.entries
        let reordered = emit (List.rev functions) |> NativeObjects.entries
        Assert.Equal(3, original.Length)

        for first, second in List.zip original reordered do
            Assert.Equal(first.PartitionKey, second.PartitionKey)
            Assert.Equal(first.ImageIdentity, second.ImageIdentity)
            Assert.Equal<byte>(first.Image.ToArray(), second.Image.ToArray())
            Assert.Equal<CleanupWorkReceipt>(first.CleanupWork, second.CleanupWork)

    [<Fact; Trait("Category", "Native")>]
    member _.``one body edit changes at most two sliced partition identities and images``() =
        let functions editedIndex =
            [ for index in 0..99 -> $"func F{index:D3}(): i32 {{ return {if index = editedIndex then 7 else 0}; }}" ]

        let calls = [ for index in 0..99 -> $"F{index:D3}()" ] |> String.concat " + "

        let identities source =
            let unit = prepareSource source
            let facts = Abi.value unit
            let plan = EmissionPlan.create facts.CExports true None [] unit |> Helpers.get

            EmissionPlan.partitions plan
            |> List.map (fun partition -> EmissionPlan.partitionKey partition, EmissionPlan.codegenIdentity partition)
            |> Map.ofList

        let baseline = identities (scalarProgram (functions -1) calls)
        let edited = identities (scalarProgram (functions 42) calls)
        Assert.Equal(3, baseline.Count)

        let changed =
            baseline
            |> Map.filter (fun key identity -> edited[key] <> identity)
            |> Map.toList

        Assert.InRange(changed.Length, 1, 2)

        let images source =
            (emitSource source).Objects
            |> NativeObjects.entries
            |> List.map (fun object -> object.PartitionKey, object.ImageIdentity)
            |> Map.ofList

        let baselineImages = images (scalarProgram (functions -1) calls)
        let editedImages = images (scalarProgram (functions 42) calls)

        let changedImages =
            baselineImages
            |> Map.filter (fun key identity -> editedImages[key] <> identity)
            |> Map.toList

        Assert.InRange(changedImages.Length, 1, 2)
        Assert.Equal<string list>(changed |> List.map fst, changedImages |> List.map fst)

    [<Fact; Trait("Category", "Native")>]
    member _.``partition cache reuses unchanged partitions and re-emits at most two after one body edit``() =
        let stored = System.Collections.Generic.Dictionary<string, NativePartitionObject>()
        let mutable loads = 0
        let mutable hits = 0
        let mutable publishes = 0

        let gate = obj ()

        let cache: NativePartitionCache =
            { Load =
                fun identity ->
                    lock gate (fun () ->
                        loads <- loads + 1

                        match stored.TryGetValue(ContentHash.value identity) with
                        | true, object ->
                            hits <- hits + 1
                            Some object
                        | false, _ -> None)
              Publish =
                fun object ->
                    lock gate (fun () ->
                        publishes <- publishes + 1
                        stored[ContentHash.value object.CodegenIdentity] <- object) }

        let emitWithCache source =
            Backend.emitVerifiedObject
                Buk.Base.WorkerBudget.shared
                2
                (Some cache)
                System.Threading.CancellationToken.None
                false
                (prepareSource source)
            |> Helpers.get

        let functions editedIndex =
            [ for index in 0..99 -> $"func F{index:D3}(): i32 {{ return {if index = editedIndex then 7 else 0}; }}" ]

        let calls = [ for index in 0..99 -> $"F{index:D3}()" ] |> String.concat " + "
        let baseline = scalarProgram (functions -1) calls

        let cold = emitWithCache baseline
        let partitions = NativeObjects.entries cold.Objects |> List.length
        Assert.Equal(3, partitions)
        Assert.Equal(partitions, publishes)
        Assert.Equal(0, hits)

        publishes <- 0
        hits <- 0
        let warm = emitWithCache baseline
        Assert.Equal(0, publishes)
        Assert.Equal(partitions, hits)
        NativeSupport.assertObjects cold.Objects warm.Objects

        publishes <- 0
        hits <- 0
        let edited = emitWithCache (scalarProgram (functions 42) calls)
        Assert.InRange(publishes, 1, 2)
        Assert.Equal(partitions - publishes, hits)

        let freshEdited =
            Backend.emitVerifiedObject
                Buk.Base.WorkerBudget.shared
                1
                None
                System.Threading.CancellationToken.None
                false
                (prepareSource (scalarProgram (functions 42) calls))
            |> Helpers.get

        NativeSupport.assertObjects freshEdited.Objects edited.Objects
        Assert.True(loads >= partitions * 3)

    [<Fact; Trait("Category", "Native")>]
    member _.``partition cache entries with a foreign key are ignored and emitted fresh``() =
        let mutable publishes = 0

        let foreign: NativePartitionCache =
            { Load =
                fun identity ->
                    let image = ImmutableBytes.ofArray [| 9uy |]

                    Some
                        { PartitionKey = "bucket-999"
                          CodegenIdentity = identity
                          ImageIdentity = NativeObjects.imageIdentity image
                          Image = image
                          CleanupWork = [] }
              Publish = fun _ -> publishes <- publishes + 1 }

        let artifact =
            Backend.emitVerifiedObject
                Buk.Base.WorkerBudget.shared
                2
                (Some foreign)
                System.Threading.CancellationToken.None
                false
                (prepareSource "module Main; export func Main(): i32 { return 42; }")
            |> Helpers.get

        Assert.Equal(NativeObjects.entries artifact.Objects |> List.length, publishes)

        for object in NativeObjects.entries artifact.Objects do
            Assert.NotEqual<byte>([| 9uy |], object.Image.ToArray())

    [<Fact; Trait("Category", "Native")>]
    member _.``native definitions belong to exactly their sealed bucket and support owns startup``() =
        if OperatingSystem.IsWindows() then
            let source = scalarProgram (scalarFunctions ()) (scalarCalls ())
            let unit = prepareSource source
            let facts = Abi.value unit
            let plan = EmissionPlan.create facts.CExports true None [] unit |> Helpers.get

            let artifact =
                Backend.emitVerifiedObject
                    Buk.Base.WorkerBudget.shared
                    1
                    None
                    System.Threading.CancellationToken.None
                    false
                    unit
                |> Helpers.get

            let tables =
                NativeObjects.entries artifact.Objects
                |> List.map (fun object -> object.PartitionKey, NativeSupport.coffSymbolTable (object.Image.ToArray()))

            let owners name =
                tables
                |> List.collect (fun (key, symbols) ->
                    symbols
                    |> List.choose (fun symbol ->
                        if symbol.Name = name && symbol.Section > 0s then
                            Some key
                        else
                            None))

            for partition in EmissionPlan.partitions plan do
                for function' in EmissionPlan.functions partition do
                    Assert.Equal<string list>(
                        [ EmissionPlan.partitionKey partition ],
                        owners ((EmissionPlan.symbols plan)[function'.FunctionId])
                    )

            for symbol in
                [ facts.Abi.Symbol
                  "buk.trap"
                  facts.Abi.ProcessArguments.CountSymbol
                  facts.Abi.ProcessArguments.ValuesSymbol ] do
                Assert.Equal<string list>([ "support" ], owners symbol)

            let main = (Buk.Mir.Pipeline.value facts.Mir).MainFunctionId |> Option.get

            let mainBucket =
                EmissionPlan.partitions plan
                |> List.find (fun partition ->
                    EmissionPlan.functions partition
                    |> List.exists (fun function' -> function'.FunctionId = main))
                |> EmissionPlan.partitionKey

            let imports = tables |> List.find (fst >> (=) mainBucket) |> snd

            let otherBodies =
                EmissionPlan.partitions plan
                |> List.filter (fun partition -> EmissionPlan.partitionKey partition <> mainBucket)
                |> List.collect EmissionPlan.functions

            Assert.NotEmpty otherBodies

            for function' in otherBodies do
                let symbol = (EmissionPlan.symbols plan)[function'.FunctionId]
                Assert.Contains(imports, fun imported -> imported.Name = symbol && imported.Section = 0s)

            let root = Helpers.tempSourcePackage source

            let built =
                Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
                |> Helpers.get

            Assert.Equal(3, built.ObjectPaths.Length)
            Assert.Equal(42, Helpers.run built.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``a build removes stale root partition objects and keeps every other output file``() =
        if OperatingSystem.IsWindows() then
            let root =
                Helpers.tempSourcePackage (scalarProgram (scalarFunctions ()) (scalarCalls ()))

            let output = Path.Combine(root, "out")
            Directory.CreateDirectory output |> ignore
            // An older single object, a dropped bucket, and files that are no root partition object.
            let stale = [ "test.obj"; "test.bucket-007.obj" ]
            let kept = [ "test.notes.obj"; "test.bucket-007.txt"; "other.bucket-007.obj" ]

            for name in stale @ kept do
                File.WriteAllText(Path.Combine(output, name), name)

            let built = Service.build (Path.Combine(root, "buk.toml")) output |> Helpers.get

            Assert.Equal(3, built.ObjectPaths.Length)

            Assert.Equal<string list>(
                [ "test.bucket-000.obj"; "test.bucket-001.obj"; "test.support.obj" ],
                Directory.EnumerateFiles(output, "test.*.obj")
                |> Seq.map Path.GetFileName
                |> Seq.filter (fun name -> name <> "test.notes.obj")
                |> Seq.sort
                |> Seq.toList
            )

            for name in stale do
                Assert.False(File.Exists(Path.Combine(output, name)), name)

            for name in kept do
                Assert.Equal(name, File.ReadAllText(Path.Combine(output, name)))

            Assert.Equal(42, Helpers.run built.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``library support defines the provided ABI and retains each required anchor once``() =
        if OperatingSystem.IsWindows() then
            let unit = prepareSource (scalarProgram (scalarFunctions ()) (scalarCalls ()))
            let provided = "partition_provided_abi"
            let required = "partition_required_abi"

            let artifact =
                Backend.emitVerifiedLibraryObjectWithAsyncAbiAnchors
                    Buk.Base.WorkerBudget.shared
                    1
                    None
                    System.Threading.CancellationToken.None
                    false
                    Map.empty
                    provided
                    [ required; provided; required ]
                    unit
                |> Helpers.get

            let tables =
                NativeObjects.entries artifact.Objects
                |> List.map (fun object -> object.PartitionKey, NativeSupport.coffSymbolTable (object.Image.ToArray()))

            let references name =
                tables
                |> List.collect (fun (key, symbols) ->
                    symbols
                    |> List.filter (fun symbol -> symbol.Name = name)
                    |> List.map (fun symbol -> key, symbol.Section))

            let definition = Assert.Single(references provided)
            Assert.Equal("support", fst definition)
            Assert.True(snd definition > 0s)
            Assert.Equal<(string * int16) list>([ "support", 0s ], references required)
            Assert.Empty(references (Abi.value unit).Abi.Symbol)

    [<Fact>]
    member _.``a body edit changes one image and insertion below threshold changes at most two``() =
        let functions = scalarFunctions ()
        let calls = scalarCalls ()

        let images declarations calls =
            scalarProgram declarations calls
            |> emitSource
            |> _.Objects
            |> NativeObjects.entries
            |> List.map (fun object -> object.PartitionKey, object.ImageIdentity)
            |> Map.ofList

        let original = images functions calls

        let edited =
            images
                (functions
                 |> List.mapi (fun index body -> if index = 3 then "func F003(): i32 { return 1; }" else body))
                calls

        let inserted =
            images ("func Added(): i32 { return 0; }" :: functions) (calls + " + Added()")

        let changed current =
            Assert.Equal<string list>(original |> Map.keys |> Seq.toList, current |> Map.keys |> Seq.toList)

            original
            |> Map.toList
            |> List.filter (fun (key, image) -> current[key] <> image)

        Assert.Single(changed edited) |> ignore
        Assert.InRange((changed inserted).Length, 1, 2)
        Assert.Equal(original["support"], inserted["support"])

    [<Fact>]
    member _.``actual cleanup charges retain their definition and stable type owners``() =
        let unit =
            prepareSource
                "module Main; struct Row { First: Box[i32]; Second: Box[i32]; } func Drop(take value: Row) { return; } export func Main(): i32 { return 42; }"

        let plan =
            EmissionPlan.create (Abi.value unit).CExports true None [] unit |> Helpers.get

        let artifact =
            Backend.emitVerifiedObject
                Buk.Base.WorkerBudget.shared
                1
                None
                System.Threading.CancellationToken.None
                false
                unit
            |> Helpers.get

        let drop =
            EmissionPlan.orderedFunctions plan
            |> List.find (fun function' ->
                FunctionKeys.text function'.StableKey
                |> _.EndsWith("/function/Drop", StringComparison.Ordinal))

        let objects = NativeObjects.entries artifact.Objects
        Assert.Empty(objects.Head.CleanupWork)
        let work = objects.Tail |> List.collect _.CleanupWork
        let owner = Assert.Single work
        Assert.Equal((EmissionPlan.symbols plan)[drop.FunctionId], owner.Owner)
        Assert.Equal(3, owner.Operations.Length)
        Assert.Equal(2, owner.Operations |> List.map _.TypeKey |> List.distinct |> List.length)
        Assert.Equal(Ok(), EmissionPlan.checkCleanupWork (objects |> List.map _.CleanupWork))

    [<Theory>]
    [<InlineData(16383, true)>]
    [<InlineData(16384, true)>]
    [<InlineData(16385, false)>]
    member _.``actual cleanup emission admits the exact global boundary across buckets``(total, accepted) =
        let row name count =
            let fields =
                [ for index in 0 .. count - 1 -> $"Field{index:D3}: Box[i32];" ]
                |> String.concat " "

            $"struct {name} {{ {fields} }}"

        let lastFields = total - 63 * 256 - 1

        let drops =
            [ for index in 0..62 -> $"func Drop{index:D3}(take value: Row) {{ return; }}" ]
            |> String.concat " "

        let unit =
            prepareSource (
                "module Main; "
                + row "Row" 255
                + row "Last" lastFields
                + drops
                + "func DropLast(take value: Last) { return; } export func Main(): i32 { return 42; }"
            )

        match
            accepted,
            Backend.emitVerifiedObject
                Buk.Base.WorkerBudget.shared
                1
                None
                System.Threading.CancellationToken.None
                false
                unit
        with
        | true, Ok artifact ->
            let objects = NativeObjects.entries artifact.Objects
            Assert.Equal(3, objects.Length)
            Assert.Empty(objects.Head.CleanupWork)
            Assert.All(objects.Tail, fun object -> Assert.NotEmpty object.CleanupWork)
            let owners = objects |> List.collect _.CleanupWork
            Assert.Equal(64, owners.Length)
            Assert.Equal(total, owners |> List.sumBy (fun owner -> owner.Operations.Length))
            Assert.Equal(Ok(), EmissionPlan.checkCleanupWork (objects |> List.map _.CleanupWork))
        | false, Error message ->
            Assert.Equal(EmissionPlan.CleanupWorkFailure, message)
            emitSource "module Main; export func Main(): i32 { return 17; }" |> ignore
        | _, other -> failwithf "unexpected actual cleanup boundary result: %A" other

    [<Theory>]
    [<InlineData(1, 16384, true)>]
    [<InlineData(1, 16385, false)>]
    [<InlineData(8, 16384, true)>]
    [<InlineData(8, 16385, false)>]
    member _.``cached and fresh partition receipts share the exact global cleanup boundary``(jobs, total, accepted) =
        let unit =
            prepareSource (
                scalarProgram
                    ("struct Row { First: Box[i32]; Second: Box[i32]; } func Drop(take value: Row) { return; }"
                     :: scalarFunctions ())
                    (scalarCalls ())
            )

        let fresh =
            Backend.emitVerifiedObject WorkerBudget.shared 1 None Threading.CancellationToken.None false unit
            |> Helpers.get
            |> _.Objects
            |> NativeObjects.entries

        let freshCharges =
            fresh
            |> List.sumBy (fun object -> object.CleanupWork |> List.sumBy _.Operations.Length)

        Assert.InRange(freshCharges, 1, 16)
        // A cached bucket without fresh charges holds the rest of the budget.
        let cachedFrom =
            fresh
            |> List.find (fun object -> object.PartitionKey <> "support" && object.CleanupWork.IsEmpty)

        let cached =
            { cachedFrom with
                CleanupWork = [ work "cached-owner" (total - freshCharges) ] }

        let mutable loads = 0
        let mutable publishes = 0

        let cache: NativePartitionCache =
            { Load =
                fun identity ->
                    Threading.Interlocked.Increment(&loads) |> ignore

                    if identity = cached.CodegenIdentity then
                        Some cached
                    else
                        None
              Publish = fun _ -> Threading.Interlocked.Increment(&publishes) |> ignore }

        let budget = WorkerBudget.create WorkerBudget.shared.Capacity jobs

        let result =
            Backend.emitVerifiedObject budget jobs (Some cache) Threading.CancellationToken.None false unit

        Assert.Equal(fresh.Length, loads)

        match accepted, result with
        | true, Ok artifact ->
            let objects = NativeObjects.entries artifact.Objects

            let expected =
                fresh
                |> List.map (fun object ->
                    if object.PartitionKey = cached.PartitionKey then
                        cached
                    else
                        object)

            let shape (object: NativePartitionObject) =
                object.PartitionKey, object.CodegenIdentity, object.ImageIdentity, object.CleanupWork

            Assert.Equal<(string * ContentHash * ContentHash * CleanupWorkReceipt) list>(
                expected |> List.map shape,
                objects |> List.map shape
            )

            Assert.Equal(fresh.Length - 1, publishes)
        | false, Error message ->
            Assert.Equal(EmissionPlan.CleanupWorkFailure, message)
            Assert.Equal(0, publishes)
        | _, other -> failwithf "unexpected mixed cleanup boundary result: %A" other

    [<Fact>]
    member _.``an equal shared reclaim helper emitted in two buckets is counted once``() =
        let drops =
            [ for index in 0..7 -> $"func Drop{index:D3}(take value: Chain) {{ return; }}" ]

        let objects =
            emitSource (
                scalarProgram
                    ("union Chain { End(i32), Link(Box[Chain]) }" :: drops @ scalarFunctions ())
                    (scalarCalls ())
            )
            |> _.Objects
            |> NativeObjects.entries

        let receipts = objects |> List.map _.CleanupWork

        let shared =
            receipts
            |> List.collect id
            |> List.groupBy _.Owner
            |> List.filter (fun (_, works) -> works.Length > 1)

        Assert.NotEmpty shared

        for _, works in shared do
            Assert.All(works, fun work -> Assert.Equal(works.Head, work))

        let distinct =
            receipts
            |> List.collect id
            |> List.distinctBy _.Owner
            |> List.sumBy _.Operations.Length

        let repeated = receipts |> List.sumBy (List.sumBy _.Operations.Length)
        Assert.True(repeated > distinct)
        Assert.Equal(Ok(), EmissionPlan.checkCleanupWork receipts)
        // The admitted total is the distinct one: padding to exactly the bound admits.
        let padding = [ work "padding-owner" (EmissionPlan.CleanupWorkLimit - distinct) ]
        Assert.Equal(Ok(), EmissionPlan.checkCleanupWork (padding :: receipts))
        let over = [ work "padding-owner" (EmissionPlan.CleanupWorkLimit - distinct + 1) ]
        Assert.Equal(Error EmissionPlan.CleanupWorkFailure, EmissionPlan.checkCleanupWork (over :: receipts))

    [<Fact; Trait("Category", "Native")>]
    member _.``every partition identity input separates the sliced cache identity``() =
        let functions = scalarFunctions ()
        let calls = scalarCalls ()
        let baseline = prepareSource (scalarProgram functions calls)

        let identitiesWith startup provided required unit =
            EmissionPlan.create (Abi.value unit).CExports startup provided required unit
            |> Helpers.get
            |> EmissionPlan.partitions
            |> List.map (fun partition -> EmissionPlan.partitionKey partition, EmissionPlan.codegenIdentity partition)

        let identities unit = identitiesWith true None [] unit
        let baselineIdentities = identities baseline
        let allKeys = baselineIdentities |> List.map fst

        let changedKeys other =
            List.zip baselineIdentities other
            |> List.choose (fun ((key, before), (_, after)) -> if before = after then None else Some key)

        // A declaration (signature) edit enters the shared declaration digest,
        // so every partition identity changes.
        let signatureFunctions =
            functions
            |> List.mapi (fun index declaration ->
                if index = 69 then
                    "func F069(value: i32): i32 { return value; }"
                else
                    declaration)

        let signatureCalls =
            [ for index in 0..69 -> if index = 69 then "F069(42)" else $"F{index:D3}()" ]
            |> String.concat " + "

        let signatureEdit = prepareSource (scalarProgram signatureFunctions signatureCalls)
        Assert.Equal<string list>(allKeys, changedKeys (identities signatureEdit))

        // Support extras (startup, provided and required anchors) separate the
        // support identity only; bucket identities stay cacheable.
        Assert.Equal<string list>([ "support" ], changedKeys (identitiesWith false None [] baseline))

        Assert.Equal<string list>(
            [ "support" ],
            changedKeys (identitiesWith true (Some "__buk_async_abi_probe") [] baseline)
        )

        Assert.Equal<string list>(
            [ "support" ],
            changedKeys (identitiesWith true None [ "__buk_async_abi_probe" ] baseline)
        )

        // The target enters through the ABI/layout facts and the codegen
        // policy identity, so a foreign target separates every partition.
        let ready = Helpers.codegenReadySource (scalarProgram functions calls)
        let linux = Buk.Project.Target.resolve "x86_64-unknown-linux-gnu" |> Helpers.get
        let linuxUnit = Abi.planVerified linux ready |> Helpers.get
        Assert.Equal<string list>(allKeys, changedKeys (identities linuxUnit))

        // The loader profile enters through the same policy identity.
        let packageRoot =
            Helpers.tempSourcePackage "module Main; export func Main(): i32 { return 42; }"

        let session, _ =
            PackageCompilation.createSession (Path.Combine(packageRoot, "buk.toml"))
            |> Helpers.get

        let observation =
            (session.CodegenUnit() |> Helpers.get).ToolchainObservation |> Option.get

        let releaseUnit =
            Abi.planVerifiedForLoaderProfile "none" "release" Helpers.target observation ready
            |> Helpers.get

        let developmentUnit =
            Abi.planVerifiedForLoaderProfile "none" "development" Helpers.target observation ready
            |> Helpers.get

        let releaseIdentities = identities releaseUnit

        let profileChanged =
            List.zip releaseIdentities (identities developmentUnit)
            |> List.choose (fun ((key, before), (_, after)) -> if before = after then None else Some key)

        Assert.Equal<string list>(allKeys, profileChanged)

        // The stored leaf identity additionally binds the qualified native
        // (toolchain lease) identity, so either component separates leaves.
        let sliced = baselineIdentities.Head |> snd
        let nativeA = ContentHash.ofString "native-a"
        let nativeB = ContentHash.ofString "native-b"
        let slicedB = ContentHash.ofString "sliced-b"
        let leaf = LibraryCompilationMemo.leafStoreIdentity nativeA sliced
        Assert.NotEqual(leaf, LibraryCompilationMemo.leafStoreIdentity nativeB sliced)
        Assert.NotEqual(leaf, LibraryCompilationMemo.leafStoreIdentity nativeA slicedB)
        Assert.NotEqual(leaf, sliced)

    [<Fact; Trait("Category", "Native")>]
    member _.``build level jobs and cache states reproduce identical outputs and bounded edit publication``() =
        let root = Helpers.testArtifactRoot "partition-build-parity"

        let write (relative: string) (text: string) =
            let path = Path.Combine(root, relative)
            Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
            File.WriteAllText(path, text)

        let libSource lastValue =
            let declarations =
                [ for index in 0..69 ->
                      $"func F{index:D3}(): i32 {{ return {if index = 69 then lastValue else index}; }}" ]
                |> String.concat " "

            let calls = [ for index in 0..69 -> $"F{index:D3}()" ] |> String.concat " + "

            $"module Partition.Lib; {declarations} export func Total(): i32 {{ return {calls}; }}"

        write "lib/buk.toml" "[package]\nname = \"partition-lib\"\nkind = \"library\"\nroot = \"src\"\n"
        write "lib/src/lib.buk" (libSource 69)

        write
            "buk.toml"
            "[package]\nname = \"partition-app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nlib = { path = \"lib\" }\n"

        write
            "src/main.buk"
            "module Main; import Partition.Lib.{Total}; export func Main(): i32 { if Total() == 2415 { return 42; } return 7; }"

        let manifest = Path.Combine(root, "buk.toml")

        let request jobs cacheName =
            let baseRequest = BuildRequest.ofProcess ()

            let variables =
                System.Collections.Generic.Dictionary<string, string>(
                    baseRequest.Environment,
                    BuildRequest.environmentComparer
                )

            variables["BUK_CACHE_DIR"] <- Path.Combine(root, cacheName)
            variables["BUK_CACHE_KEY_DIR"] <- Path.Combine(root, cacheName + "-keys")

            { baseRequest with
                UserStore = true
                JobsOverride = Some(string jobs)
                Environment =
                    variables
                    |> Seq.map (fun pair -> pair.Key, pair.Value)
                    |> BuildRequest.environment
                    |> Helpers.get }

        let build jobs cacheName output =
            NativeBuild.buildWithSessionMeasured
                (LibraryCompilationMemo.create 32)
                { Inspect = false }
                (PackageCompilation.createSessionWithPolicyMeasured
                    (request jobs cacheName)
                    QueryLimits.defaults
                    manifest
                    true)
                true
                (Path.Combine(root, output))
                WorkMeasure.Measured
            |> Helpers.get

        let census output =
            let directory = Path.Combine(root, output)

            Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
            |> Array.map (fun path -> Path.GetRelativePath(directory, path), File.ReadAllBytes path)
            |> Array.sortBy fst
            |> List.ofArray

        let assertCensusEqual (left: (string * byte array) list) (right: (string * byte array) list) =
            Assert.Equal<string list>(left |> List.map fst, right |> List.map fst)
            Assert.Equal<byte array list>(left |> List.map snd, right |> List.map snd)

        let entries cacheName =
            let directory =
                LibraryArtifactStore.entriesDirectory (Path.Combine(root, cacheName))

            if Directory.Exists directory then
                Directory.GetFiles(directory, "*.entry")
                |> Array.map Path.GetFileName
                |> Set.ofArray
            else
                Set.empty

        let emissions (queries: QueryExecutor) =
            queries.PhaseRecords()
            |> List.filter (fun phase -> phase.Name = "llvm-emit")
            |> List.sumBy _.CallCount

        let work (queries: QueryExecutor) = queries.Statistics().RequestWork

        let fresh1, fresh1Queries = build 1 "store" "fresh1"
        let fresh1Census = census "fresh1"
        Assert.Equal(42, Helpers.run fresh1.ExecutablePath)
        Assert.True(emissions fresh1Queries >= 2L)

        let fresh8, fresh8Queries = build 8 "store8" "fresh8"
        assertCensusEqual fresh1Census (census "fresh8")
        Assert.Equal<Map<string, int64>>(work fresh1Queries, work fresh8Queries)
        Assert.Equal(42, Helpers.run fresh8.ExecutablePath)

        // A new memo over the populated store serves the library without
        // re-emitting it, at another jobs width, with identical bytes/work.
        let cached, cachedQueries = build 2 "store" "cached"
        assertCensusEqual fresh1Census (census "cached")
        Assert.Equal<Map<string, int64>>(work fresh1Queries, work cachedQueries)
        Assert.True(emissions cachedQueries < emissions fresh1Queries)
        Assert.Equal(42, Helpers.run cached.ExecutablePath)

        // One body edit: the mixed build (cached leaves plus the edited
        // bucket) matches a fresh edited build byte for byte, and the store
        // gains at most the changed leaves plus their root receipts.
        let beforeEdit = entries "store"
        write "lib/src/lib.buk" (libSource 1000)
        let mixed, mixedQueries = build 8 "store" "mixed"
        let afterEdit = entries "store"
        let published = Set.difference afterEdit beforeEdit

        let publishedPartitions =
            published
            |> Set.filter (fun name -> name.StartsWith("partition-", StringComparison.Ordinal))

        Assert.True(
            publishedPartitions.Count >= 1 && publishedPartitions.Count <= 2,
            $"published {publishedPartitions.Count} new partition entries"
        )

        Assert.True(published.Count <= 4, $"published {published.Count} new entries")
        Assert.True(emissions mixedQueries >= 1L)

        // INT-4 (S5-R124): leaves this build served from the store are not rewritten; only
        // the edited partitions are published.
        let counter name =
            mixedQueries.Counters()
            |> List.tryFind (fst >> (=) name)
            |> Option.map snd
            |> Option.defaultValue 0L

        Assert.True(counter "partition-store-current" >= 1L, "no unchanged leaf was recognized as current")

        Assert.True(
            counter "partition-store-published" <= 2L,
            $"""rewrote {counter "partition-store-published"} partition leaves"""
        )

        let freshEdited, _ = build 1 "store-edited" "fresh-edited"
        assertCensusEqual (census "fresh-edited") (census "mixed")
        Assert.Equal(7, Helpers.run mixed.ExecutablePath)
        Assert.Equal(7, Helpers.run freshEdited.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``build level first error and cancellation agree across jobs``() =
        let root = Helpers.testArtifactRoot "partition-build-error"

        let write (relative: string) (text: string) =
            let path = Path.Combine(root, relative)
            Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
            File.WriteAllText(path, text)

        write "lib/buk.toml" "[package]\nname = \"partition-error-lib\"\nkind = \"library\"\nroot = \"src\"\n"
        write "lib/src/lib.buk" "module Partition.Err; export func Answer(): i32 { return 42; }"

        write
            "buk.toml"
            "[package]\nname = \"partition-error-app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nlib = { path = \"lib\" }\n"

        write
            "src/main.buk"
            "module Main; import Partition.Err.{Answer}; export func Main(): i32 { return Answer() + Missing(); }"

        let manifest = Path.Combine(root, "buk.toml")

        let buildRaw (request: BuildRequest) output =
            NativeBuild.buildWithSessionMeasured
                (LibraryCompilationMemo.create 0)
                { Inspect = false }
                (PackageCompilation.createSessionWithPolicyMeasured request QueryLimits.defaults manifest true)
                true
                (Path.Combine(root, output))
                WorkMeasure.Measured

        let rendered jobs =
            let request =
                { BuildRequest.ofProcess () with
                    JobsOverride = Some(string jobs) }

            match buildRaw request $"error{jobs}" with
            | Ok _ -> failwith "broken build succeeded"
            | Error(Helpers.Diagnosed diagnostics, _)
            | Error(PackageDiagnostics(_, diagnostics), _) ->
                diagnostics |> List.map Diagnostics.render |> String.concat "\n"
            | Error(failure, _) -> failwithf "unexpected build failure: %A" failure

        let first = rendered 1
        Assert.False(String.IsNullOrWhiteSpace first)
        Assert.Equal(first, rendered 8)

        let cancellation = new System.Threading.CancellationTokenSource()
        cancellation.Cancel()

        let cancelledRequest =
            BuildRequest.withCancellation
                cancellation.Token
                { BuildRequest.ofProcess () with
                    JobsOverride = Some "8" }

        match buildRaw cancelledRequest "cancelled" with
        | Error(CompilationCancelled, _) -> ()
        | other -> failwithf "expected cancellation, found %A" other

        Assert.False(File.Exists(Path.Combine(root, "cancelled", "partition-error-app.exe")))
        Assert.False(File.Exists(Path.Combine(root, "cancelled", "partition-error-app")))
