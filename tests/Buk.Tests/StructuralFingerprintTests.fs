namespace Buk.Tests

open System
open System.Collections.Generic
open Buk.Base
open Buk.Mir
open Xunit

type FingerprintShape =
    | Left of int
    | Right of int
    | Empty

type FingerprintRecord =
    { Name: string
      Values: int list
      Shape: FingerprintShape option
      Table: Map<string, int> }

type FingerprintOtherRecord =
    { Label: string
      Items: int list
      Kind: FingerprintShape option
      Index: Map<string, int> }

[<Trait("Slice", "fingerprint")>]
type StructuralFingerprintTests() =
    let fingerprint value = StructuralFingerprint.ofValue value

    let sample () =
        { Name = "sample"
          Values = [ 1..300 ]
          Shape = Some(Left 7)
          Table = Map.ofList [ "a", 1; "b", 2 ] }

    [<Fact; Trait("Category", "Query")>]
    member _.``lists differing past the percent A print limit fingerprint differently``() =
        let original = [ 0..299 ]

        let changed =
            original |> List.mapi (fun index value -> if index = 250 then -1 else value)

        // The replaced owner: %A elides the tail, so both render identically.
        Assert.Equal(sprintf "%A" original, sprintf "%A" changed)
        Assert.NotEqual(fingerprint original, fingerprint changed)

        let arrayOriginal = Array.ofList original
        let arrayChanged = Array.ofList changed
        Assert.NotEqual(fingerprint arrayOriginal, fingerprint arrayChanged)

        let recordChanged =
            { sample () with
                Values = [ 1..299 ] @ [ 0 ] }

        Assert.NotEqual(fingerprint (sample ()), fingerprint recordChanged)

    [<Fact; Trait("Category", "Query")>]
    member _.``equal values built separately fingerprint equally and deterministically``() =
        let first = sample ()
        let second = sample ()
        Assert.False(obj.ReferenceEquals(first, second))
        Assert.Equal(fingerprint first, fingerprint second)
        Assert.Equal(fingerprint first, fingerprint first)

        // Map and Set enumerate by key, so construction order is not identity.
        Assert.Equal(fingerprint (Map.ofList [ "b", 2; "a", 1 ]), fingerprint (Map.ofList [ "a", 1; "b", 2 ]))

        Assert.Equal(fingerprint (Set.ofList [ 3; 1; 2 ]), fingerprint (Set.ofList [ 1; 2; 3 ]))

    [<Fact; Trait("Category", "Query")>]
    member _.``union case tags distinguish identical payloads``() =
        Assert.NotEqual(fingerprint (Left 1), fingerprint (Right 1))
        Assert.NotEqual(fingerprint (Some Empty), fingerprint (None: FingerprintShape option))
        Assert.NotEqual(fingerprint (Some(Left 0)), fingerprint (Some Empty))
        Assert.NotEqual(fingerprint (Ok 1: Result<int, int>), fingerprint (Error 1: Result<int, int>))

    [<Fact; Trait("Category", "Query")>]
    member _.``types lengths and element boundaries are part of the encoding``() =
        Assert.NotEqual(fingerprint [ "ab"; "c" ], fingerprint [ "a"; "bc" ])
        Assert.NotEqual(fingerprint [ [ 1 ]; [ 2; 3 ] ], fingerprint [ [ 1; 2 ]; [ 3 ] ])
        Assert.NotEqual(fingerprint ([]: int list), fingerprint [ 0 ])
        Assert.NotEqual(fingerprint (1, 2), fingerprint (2, 1))
        Assert.NotEqual(fingerprint 1, fingerprint 1L)
        Assert.NotEqual(fingerprint 1, fingerprint 1u)
        Assert.NotEqual(fingerprint "", fingerprint (null: string))
        Assert.NotEqual(fingerprint 0.0, fingerprint -0.0)
        // Lone surrogates must not collapse into one replacement character.
        Assert.NotEqual(fingerprint (string (char 0xD800)), fingerprint (string (char 0xDBFF)))

        let other =
            { Label = "sample"
              Items = [ 1..300 ]
              Kind = Some(Left 7)
              Index = Map.ofList [ "a", 1; "b", 2 ] }

        Assert.NotEqual(fingerprint (sample ()), fingerprint other)

    [<Fact; Trait("Category", "Query")>]
    member _.``deeply nested values fingerprint without recursion``() =
        let rec nest depth (value: obj) =
            if depth = 0 then
                value
            else
                nest (depth - 1) (box (Some value))

        let deep = nest 200000 (box 1)
        let deeper = nest 200000 (box 2)
        Assert.NotEqual(fingerprint deep, fingerprint deeper)

    [<Fact; Trait("Category", "Query")>]
    member _.``values without a deterministic structural identity fail closed``() =
        let unordered = Dictionary<string, int>()
        unordered["a"] <- 1

        Assert.Throws<InvalidOperationException>(fun () -> fingerprint unordered |> ignore)
        |> ignore

        Assert.Throws<InvalidOperationException>(fun () -> fingerprint (fun (value: int) -> value + 1) |> ignore)
        |> ignore

    [<Fact; Trait("Category", "MIR")>]
    member _.``CodegenReady rejects a forged function past the percent A print limit``() =
        let functions =
            [ for index in 1..130 -> $"func F{index}(): i32 {{ return {index}; }}" ]
            |> String.concat " "

        let verified =
            Helpers.codegenReadySource $"module Main; {functions} export func Main(): i32 {{ return F1(); }}"

        let body = Pipeline.value verified

        let storesConstant (function': MirFunction) =
            function'.Blocks
            |> List.exists (fun block ->
                block.Instructions
                |> List.exists (function
                    | MirStoreLocal(_, { Kind = MirInt32Constant _ })
                    | MirSnapshotLocal(_, { Kind = MirInt32Constant _ }) -> true
                    | _ -> false))

        // The forged function must sit past the first 100 list elements that %A printed.
        let index = body.Functions |> List.findIndexBack storesConstant

        Assert.True(index > 100, $"expected a constant-storing MIR function past index 100, got {index}")
        let target = body.Functions[index].FunctionId
        let forged = ref false

        let forge (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> target then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Instructions =
                                                block.Instructions
                                                |> List.map (fun instruction ->
                                                    let bump (value: MirValue) =
                                                        match value.Kind with
                                                        | MirInt32Constant number ->
                                                            forged.Value <- true

                                                            { value with
                                                                Kind = MirInt32Constant(number + 1) }
                                                        | _ -> value

                                                    match instruction with
                                                    | MirStoreLocal(local, value) -> MirStoreLocal(local, bump value)
                                                    | MirSnapshotLocal(local, value) ->
                                                        MirSnapshotLocal(local, bump value)
                                                    | instruction -> instruction) }) }) }

        let admitted = Pipeline.tryAdmitCodegenReadyUnchecked forge verified
        Assert.True(forged.Value, "the forge did not reach the constant store")

        match admitted with
        | Error problem -> Assert.Contains("MIR064 CodegenReady body differs from authenticated content", problem)
        | Ok() -> failwith "a forged constant past the print limit matched the admitted fingerprint"
