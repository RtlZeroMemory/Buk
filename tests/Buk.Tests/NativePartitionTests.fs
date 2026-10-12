// What this file is:
// Native partition planning and publication boundary tests.
// What it does:
// Exercises fixed bucket boundaries, sealed membership, immutable images and actual-work
// receipt admission, including shared-helper conflicts and the original cleanup limit.
// Why and how:
// These pure boundary probes complement native execution: neither byte hashing nor a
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
