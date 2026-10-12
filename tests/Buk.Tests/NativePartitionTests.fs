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
        prepareSource source |> Backend.emitVerifiedObject false |> Helpers.get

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

        let artifact = Backend.emitVerifiedObject false unit |> Helpers.get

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

        let artifact = Backend.emitVerifiedObject false unit |> Helpers.get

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

        match accepted, Backend.emitVerifiedObject false unit with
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
