namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.Text
open System.Threading
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

type QueryTests() =
    [<Fact; Trait("Category", "Query")>]
    member _.``same display name keeps distinct typed query identities``() =
        let executor = QueryExecutor()
        let number: QueryKey<int> = QueryKey.create "shared"
        let text: QueryKey<string> = QueryKey.create "shared"

        Assert.Equal(
            42,
            executor.Evaluate(number, CancellationToken.None, (fun () -> Ok 42), ContentHash.ofString << string)
            |> Helpers.get
        )

        Assert.Equal(
            "forty-two",
            executor.Evaluate(text, CancellationToken.None, (fun () -> Ok "forty-two"), ContentHash.ofString)
            |> Helpers.get
        )

        Assert.Equal(
            2,
            executor.Records()
            |> List.filter (fun record -> record.Key = "shared")
            |> List.length
        )

    [<Fact; Trait("Category", "Query")>]
    member _.``query records edges hits and cutoff``() =
        let executor = QueryExecutor()
        let parent = QueryKey.create "parent"
        let child = QueryKey.create "child"
        let hash value = ContentHash.ofString (string value)

        let computeParent () =
            executor.Evaluate(child, CancellationToken.None, (fun () -> Ok 7), hash)
            |> Result.mapError string

        Assert.Equal(
            7,
            executor.Evaluate(parent, CancellationToken.None, computeParent, hash)
            |> Helpers.get
        )

        Assert.Contains("child", executor.Dependencies parent)

        Assert.Equal(
            Hit,
            (executor.Evaluate(parent, CancellationToken.None, computeParent, hash) |> ignore
             executor.Record parent)
                .Value.Disposition
        )

        executor.Invalidate parent

        Assert.Equal(
            7,
            executor.Evaluate(parent, CancellationToken.None, computeParent, hash)
            |> Helpers.get
        )

        Assert.Equal(Cutoff, (executor.Record parent).Value.Disposition)

    [<Fact; Trait("Category", "Query")>]
    member _.``cycle cancellation and failure never publish success``() =
        let executor = QueryExecutor()
        let key = QueryKey.create "cycle"
        let mutable observedCycle = false

        let compute () =
            match executor.Evaluate(key, CancellationToken.None, (fun () -> Ok 1), ContentHash.ofString << string) with
            | Error(QueryError.Cycle _) ->
                observedCycle <- true
                Error "cycle"
            | _ -> Error "missing cycle"

        Assert.True(
            executor.Evaluate(key, CancellationToken.None, compute, ContentHash.ofString << string)
            |> Result.isError
        )

        Assert.True observedCycle
        use cancelled = new CancellationTokenSource()
        cancelled.Cancel()
        let cancel: QueryKey<int> = QueryKey.create "cancel"

        Assert.Equal(
            Error QueryError.Cancelled,
            executor.Evaluate(cancel, cancelled.Token, (fun () -> Ok 1), ContentHash.ofString << string)
        )

        Assert.Equal(CancelledRun, (executor.Record cancel).Value.Disposition)

        let mutable calls = 0
        let retryKey: QueryKey<int> = QueryKey.create "retry"

        let retry () =
            calls <- calls + 1
            if calls = 1 then Error "failed" else Ok 9

        Assert.True(
            executor.Evaluate(retryKey, CancellationToken.None, retry, ContentHash.ofString << string)
            |> Result.isError
        )

        Assert.Equal(FailedRun, (executor.Record retryKey).Value.Disposition)

        Assert.Equal(
            9,
            executor.Evaluate(retryKey, CancellationToken.None, retry, ContentHash.ofString << string)
            |> Helpers.get
        )

    [<Fact; Trait("Category", "Query")>]
    member _.``production query route records native spine dependencies``() =
        let root = Helpers.tempPackage 42

        let records = Service.queryTrace (Path.Combine(root, "buk.toml")) |> Helpers.get

        let byKey = records |> List.map (fun record -> record.Key, record) |> Map.ofList

        for key in
            [ "Manifest:package"
              "SourceText:entry"
              "ParseFile:entry"
              "ModuleHeader:entry"
              "TypecheckBody:Main"
              "Diagnostics:entry"
              "HirBody:Main"
              "VerifyHir:Main"
              "MirGeneric:Main"
              "InstantiateMir:Main"
              "SpecializeMir:Main"
              "PrimitiveMir:Main"
              "CodegenReadyMir:Main"
              "CodegenUnit:Main" ] do
            Assert.True(byKey.ContainsKey key, $"missing production query record {key}")

        Assert.Contains("Manifest:package", byKey["SourceText:entry"].Dependencies)
        Assert.Contains("TypecheckBody:Main", byKey["Diagnostics:entry"].Dependencies)
        Assert.Contains("VerifyHir:Main", byKey["MirGeneric:Main"].Dependencies)
        Assert.Contains("PrimitiveMir:Main", byKey["CodegenReadyMir:Main"].Dependencies)

    [<Fact; Trait("Category", "Query")>]
    member _.``dependency changes invalidate consumers and unchanged results cut off``() =
        let executor = QueryExecutor()
        let parent = QueryKey.create "parent"
        let child = QueryKey.create "child"
        let hash value = ContentHash.ofString (string value)
        let mutable childValue = 7

        let computeChild () = Ok childValue

        let computeParent () =
            executor.Evaluate(child, CancellationToken.None, computeChild, hash)
            |> Result.map ((+) 1)
            |> Result.mapError string

        Assert.Equal(
            8,
            executor.Evaluate(parent, CancellationToken.None, computeParent, hash)
            |> Helpers.get
        )

        executor.Invalidate child

        Assert.Equal(
            7,
            executor.Evaluate(child, CancellationToken.None, computeChild, hash)
            |> Helpers.get
        )

        Assert.Equal(
            Hit,
            (executor.Evaluate(parent, CancellationToken.None, computeParent, hash) |> ignore
             executor.Record parent)
                .Value.Disposition
        )

        childValue <- 9
        executor.Invalidate child

        Assert.Equal(
            9,
            executor.Evaluate(child, CancellationToken.None, computeChild, hash)
            |> Helpers.get
        )

        Assert.Equal(
            10,
            executor.Evaluate(parent, CancellationToken.None, computeParent, hash)
            |> Helpers.get
        )

        let alternate = QueryKey.create "alternate"
        let mutable useAlternate = false

        let computeSwitchingParent () =
            let dependency = if useAlternate then alternate else child

            executor.Evaluate(dependency, CancellationToken.None, (fun () -> Ok 1), hash)
            |> Result.mapError string

        executor.Invalidate parent

        executor.Evaluate(parent, CancellationToken.None, computeSwitchingParent, hash)
        |> ignore

        useAlternate <- true
        executor.Invalidate parent

        executor.Evaluate(parent, CancellationToken.None, computeSwitchingParent, hash)
        |> ignore

        Assert.Equal<string list>([ "alternate" ], executor.Dependencies parent)
