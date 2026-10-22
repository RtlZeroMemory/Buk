namespace Buk.Tests

open System
open System.Collections.Generic
open Buk.Base
open Buk.Mir
open Buk.Semantics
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

type FingerprintByteProbe =
    | ByteProbe of obj
    | NestProbe of FingerprintByteProbe

type private FingerprintWide<'value> =
    | WideEmpty
    | WideOne of Item: 'value
    | WideFour of First: 'value * Second: string * Third: int64 * Fourth: obj option

type private FingerprintSingle = FingerprintSingle of int

[<Struct>]
type private FingerprintStruct =
    | StructNumber of number: int
    | StructText of text: string

[<Trait("Slice", "fingerprint")>]
type StructuralFingerprintTests() =
    let fingerprint value = StructuralFingerprint.ofValue value

    let sample () =
        { Name = "sample"
          Values = [ 1..300 ]
          Shape = Some(Left 7)
          Table = Map.ofList [ "a", 1; "b", 2 ] }

    [<Theory; Trait("Category", "Query")>]
    [<InlineData(0, "2efb2e1ea7a99cfc07480191914642d88bc5b971c41d5f1d182925741e368fca")>]
    [<InlineData(1, "42e538ad85d9006d662e79bbecb41f4360f9db74eda48a11a514cd4210cb043b")>]
    [<InlineData(2, "3892af925f581d1c8e92dca9af588f4daf21beb3826854b16247c181f16650cd")>]
    [<InlineData(3, "898d0ba9bf0afaee649d75dea3f27592f67dc37adeee6d1aa10359ddc24b1660")>]
    [<InlineData(4, "6d435265da65aa9003d38ac6ec26c29766ed477bdf2e2ed2bff2ce2f3e48913d")>]
    [<InlineData(5, "3944bcd562c7f0afcbbf7f9b398bb19b6cdd8d244015321ae8372c045e523d50")>]
    [<InlineData(6, "d67d4a140a9b1cfa46451ba1534d732b22d343053b1e93fa4a0d6d0240393104")>]
    [<InlineData(7, "b11d464b4079ef13c8b7ffc982eb33b0f5261cf33c33eab18b96724507a6f4e3")>]
    [<InlineData(8, "c031c9895ed573a1647379e8f7975f030d9fec87c30e9be6b6444ef6d9168789")>]
    [<InlineData(9, "59d99f630cb2bf96c3aca7503128ceee776bd02837aa68dfa9eb4a5f95a9815f")>]
    [<InlineData(10, "e6446e029038f00293ab7a1a4f4c3e5bce9f3fd6a960b2d2115dee96fb235b6b")>]
    member _.``canonical encoding retains its pre-streaming digests``(row: int, expected: string) =
        let nested depth wrap seed =
            let mutable value = seed

            for _ in 1..depth do
                value <- wrap value

            value

        let value: obj =
            match row with
            | 0 ->
                box
                    [ null
                      box (null: string)
                      box ([]: int list)
                      box ([||]: obj array)
                      box (Map.empty<string, int>)
                      box (Set.empty<int>)
                      box (None: FingerprintShape option)
                      box Empty ]
            | 1 ->
                box
                    [ box (sample ())
                      box (Left 7)
                      box (Right 7)
                      box (Some Empty)
                      box (Some(Left 7))
                      box (Map.ofList [ "b", Right 2; "a", Left 1 ])
                      box (Set.ofList [ 3; 1; 2 ])
                      box ([ "a"; "b" ], [| 1L; -2L |], Some "tail")
                      box (ResizeArray<obj>([ box "head"; box [ 1; 2 ]; box (Some 3) ]))
                      box (sample ()) ]
            | 2 ->
                [ 0; 1; 127; 128; 300 ]
                |> List.map (fun count ->
                    let bytes = Array.init count (fun index -> byte (index % 256))

                    box (
                        Array.init count id,
                        [ 0 .. count - 1 ],
                        bytes,
                        ImmutableBytes.ofArray bytes,
                        String.replicate count "x"
                    ))
                |> box
            | 3 ->
                box
                    [ box ""
                      box "a\u0000🙂"
                      box (string (char 0xD800))
                      box (string (char 0xDBFF))
                      box 0.0
                      box -0.0
                      box 0.0f
                      box -0.0f
                      box -1y
                      box -2s
                      box -3
                      box -4L
                      box 5uy
                      box 6us
                      box 7u
                      box 8UL
                      box 9M
                      box (bigint.Parse "123456789012345678901234567890")
                      box true
                      box 'λ' ]
            | 4 -> nested 200000 (fun value -> box (Some value)) (box 1)
            | 5 -> nested 200000 (fun value -> box [ value ]) (box (sample ()))
            | 6
            | 7
            | 8
            | 9
            | 10 ->
                box
                    [ box (WideEmpty: FingerprintWide<int>)
                      box (WideOne 3)
                      box (
                          WideFour(
                              (if row = 7 then 4 else 3),
                              (if row = 8 then "changed" else "a\u0000🙂"),
                              (if row = 9 then -4L else -3L),
                              Some(if row = 10 then box (Right 7) else box (Left 7))
                          )
                      )
                      box (WideOne "text")
                      box (WideFour((null: string), "tail", 4L, None))
                      box (WideFour("head", null, 0L, Some null))
                      box (FingerprintSingle 9)
                      box (StructNumber 7)
                      box (StructText "text")
                      box (ValueNone: obj voption)
                      box (ValueSome null)
                      box (ValueSome(box (Some(Left 1))))
                      box (None: obj option)
                      box (Some null) ]
            | _ -> invalidArg "row" "unknown canonical encoding fixture"

        let actual = fingerprint value |> ContentHash.value

        Assert.Equal(expected, actual)

    [<Fact; Trait("Category", "Query")>]
    member _.``frozen bytes retain content encoding equality and ordered case facts``() =
        let rec nested depth value =
            if depth = 0 then
                value
            else
                nested (depth - 1) (NestProbe value)

        for count in [ 0; 1; 127; 128; 300 ] do
            let input = Array.init count (fun index -> byte (index % 256))
            let frozen = ImmutableBytes.ofArray input
            let separate = ImmutableBytes.ofArray (Array.copy input)
            Assert.Equal(frozen, separate)
            Assert.Equal(frozen.GetHashCode(), separate.GetHashCode())
            Assert.Equal(fingerprint input, fingerprint frozen)
            Assert.Equal(fingerprint (ByteProbe(box input)), fingerprint (ByteProbe(box frozen)))
            Assert.Equal(sprintf "%A" (ByteProbe(box input)), sprintf "%A" (ByteProbe(box frozen)))

            for depth in [ 1; 50; 85; 90; 95 ] do
                // The private owner's debug display has its own depth bound. Canonical
                // identity must retain all bytes even where %A elides either view.
                Assert.Equal(
                    fingerprint (nested depth (ByteProbe(box input))),
                    fingerprint (nested depth (ByteProbe(box frozen)))
                )

            if count > 0 then
                input[count - 1] <- input[count - 1] ^^^ 1uy
                let copy = frozen.ToArray()
                copy[count - 1] <- copy[count - 1] ^^^ 2uy
                Assert.Equal(separate, frozen)
                Assert.NotEqual(fingerprint input, fingerprint frozen)

        let originals = [ [||]; [| 255uy |]; [| 0uy; 0uy |]; [| 0uy; 1uy |] ]
        let values = originals |> List.map ImmutableBytes.ofArray
        Assert.Equal<ImmutableBytes>(List.sort originals |> List.map ImmutableBytes.ofArray, List.sort values)
        Assert.Equal(4, (Set.ofList values).Count)

        let mir bytes : MirValue =
            { Kind = MirStringConstant bytes
              Type = TypeId.create 1 }

        Assert.Equal(4, (values |> List.map mir |> Set.ofList).Count)
        Assert.True(compare (mir values[1]) (mir values[2]) < 0)

        Assert.Throws<ArgumentNullException>(fun () -> ImmutableBytes.ofArray null |> ignore)
        |> ignore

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

    // SVC011 (DIAG-003 item 4): a range-insensitive fingerprint ignores excluded nodes only.
    [<Fact; Trait("Category", "Query")>]
    member _.``an excluding fingerprint ignores excluded nodes and keeps every other difference``() =
        let ranged start (value: int) : TextRange * int = { Start = start; Length = 3 }, value
        let excluded = fun (runtimeType: Type) -> runtimeType = typeof<TextRange>
        let fingerprint = StructuralFingerprint.ofValueExcluding excluded
        Assert.Equal(fingerprint [ ranged 1 7 ], fingerprint [ ranged 90 7 ])
        Assert.NotEqual(fingerprint [ ranged 1 7 ], fingerprint [ ranged 1 8 ])
        Assert.NotEqual(fingerprint [ ranged 1 7 ], fingerprint [ ranged 1 7; ranged 1 7 ])
        // Without exclusions the encoding is ofValue's.
        Assert.Equal(
            StructuralFingerprint.ofValue [ ranged 1 7 ],
            StructuralFingerprint.ofValueExcluding (fun _ -> false) [ ranged 1 7 ]
        )

        Assert.NotEqual(StructuralFingerprint.ofValue [ ranged 1 7 ], StructuralFingerprint.ofValue [ ranged 90 7 ])

    [<Fact; Trait("Category", "Query")>]
    member _.``values without a deterministic structural identity fail closed``() =
        let unordered = Dictionary<string, int>()
        unordered["a"] <- 1

        Assert.Throws<InvalidOperationException>(fun () -> fingerprint unordered |> ignore)
        |> ignore

        Assert.Throws<InvalidOperationException>(fun () -> fingerprint (fun (value: int) -> value + 1) |> ignore)
        |> ignore

        Assert.Throws<InvalidOperationException>(fun () ->
            fingerprint [ box [ box (fun (value: int) -> value + 1); box 2 ]; box 3 ]
            |> ignore)
        |> ignore

        // A failed child walk cannot leave iterator or encoder state in metadata.
        Assert.Equal(fingerprint (sample ()), fingerprint (sample ()))

    [<Fact; Trait("Category", "MIR")>]
    member _.``sealed phase fingerprints preserve complete canonical roots across repeated fresh and concurrent reads``
        ()
        =
        let fresh () =
            let bound =
                Helpers.bind
                    "module Main; func Keep[T](value: T): T requires T: Copy { return value; } export func Main(): i32 { return Keep(42); }"
                |> Helpers.get

            let builtins = Helpers.builtins bound.Module.Context
            let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
            let generic = Pipeline.lower builtins hir
            let instantiated = Pipeline.instantiate generic |> Helpers.get
            let specialized = Pipeline.specialize instantiated |> Helpers.get
            let primitive = Pipeline.primitive specialized |> Helpers.get
            let ready = Pipeline.codegenReady primitive |> Helpers.get

            [ (fun () -> Pipeline.fingerprint generic)
              (fun () -> Pipeline.fingerprint instantiated)
              (fun () -> Pipeline.fingerprint specialized)
              (fun () -> Pipeline.fingerprint primitive)
              (fun () -> Pipeline.verifiedFingerprint ready) ]

        let readers = fresh ()

        for read in readers do
            let concurrent =
                [| for _ in 1..4 -> System.Threading.Tasks.Task.Run(fun () -> read ()) |]
                |> System.Threading.Tasks.Task.WhenAll
                |> _.GetAwaiter().GetResult()

            for digest in concurrent do
                Assert.Equal(concurrent[0], digest)

        let hashes readers =
            readers |> List.map (fun read -> read () |> ContentHash.value)

        let actual = hashes readers

        actual
        |> List.iteri (fun index hash -> ParityRender.recapture "sealed-phase-root" (string index) hash)

        Assert.Equal<string list>(actual, hashes readers)
        Assert.Equal<string list>(actual, hashes (fresh ()))
        Assert.Equal(5, actual |> Set.ofList |> Set.count)

        let expected =
            // PR56 added InstantiationOrigin to the generic application record.
            // Its None participates in the complete root; later phases erase it.
            // FLOAT-001 adds the f32/f64 builtin identities and float MIR cases, which
            // every sealed root contains from the generic phase on. The ERA1 integration
            // recaptured them from the combined roots: PR67's startup identities and value
            // forms, PR68's float and formatting identities and PR69's MIR facts, then
            // again after PR70's failure-set and marker identities, RECURSIVE-STORAGE-001
            // and CALLABLE-ENV-DROP-001 joined the combined roots. #decided-delta
            // PERF-VERIFY-001 (FP1, R9, R64): T3.4's `AwaitPlan` and APPFACTS1's
            // `ApplicationLocals` join every sealed root; SealedShapeParityTests proves that the
            // normalized fingerprints of this program equal the sprint base's at every phase.
            // PERF-IDENTITY-001 FP1 (R8, R90, #decided-delta): locals are numbered per function
            // (T4.5) and MIR carries its stable keys (T4.6: StableKey, IdentityPackage,
            // StableInterfaceKeys); the `sealed-phase/*` rows of MirRenumberingParityTests show
            // the decided forms equal the parent's at every phase.
            // PERF-PARALLEL-001 (S5-R23/R46/R118, #decided-delta): every sealed root gains exactly
            // one UncheckedMir.StableFunctionKeys and one (empty) UncheckedMir.SourceCoordinates
            // field; the golden transition's rank-text classification attributes these five rows.
            // BORROW-FINAL-INTEGRATION-001 BP-R150 (#decided-delta): the one re-capture; the sealed-phase
            // rows are classified in roadmap/assessments/borrow-final-integration-001/bp-r150/.
            [ "7a526b61b6a848f824cf5afa63be3db52a0d7e77c7e88058f20c5162257ac4a5"
              "e1798b3050852d33bea0b0dcd122db03b9c493e7c636670a979de1ddb19e865f"
              "f7553d38d9e15b71dc27101d9f8ccbf9db7d2778f719821ae686c287d8b3432e"
              "d6d223c99cd47b3c519969e126dae66d3004fe30dd2ff8dcb87b07b032a76e4a"
              "5ef306b99f2664438bc8abd6034c344b8c68fd591b0cdce9f8afb9b73177d4a0" ]

        if actual <> expected then
            let captured = String.concat "|" actual
            failwith $"sealed-phase-goldens: {captured}"

    [<Fact; Trait("Category", "MIR")>]
    member _.``CodegenReady rejects a forged function past the percent A print limit``() =
        let functions =
            [ for index in 1..130 -> $"func F{index}(): i32 {{ return {index}; }}" ]
            |> String.concat " "

        let verified =
            Helpers.codegenReadySource $"module Main; {functions} export func Main(): i32 {{ return F1(); }}"

        let body = Pipeline.value verified
        let originalDigest = Pipeline.verifiedFingerprint verified

        let storesConstant (function': MirFunction) =
            function'.Blocks
            |> List.exists (fun block ->
                block.Instructions
                |> List.exists (function
                    | (MirInitializeLocal(_, { Kind = MirInt32Constant _ }) | MirStoreLocal(_,
                                                                                            { Kind = MirInt32Constant _ }))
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
                                                    | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                                                        MirStoreLocal(local, bump value)
                                                    | MirSnapshotLocal(local, value) ->
                                                        MirSnapshotLocal(local, bump value)
                                                    | instruction -> instruction) }) }) }

        let admitted = Pipeline.tryAdmitCodegenReadyUnchecked forge verified
        Assert.True(forged.Value, "the forge did not reach the constant store")

        match admitted with
        | Error problem -> Assert.Contains("MIR064 CodegenReady body differs from authenticated content", problem)
        | Ok() -> failwith "a forged constant past the print limit matched the admitted fingerprint"

        Assert.Equal(originalDigest, Pipeline.verifiedFingerprint verified)
