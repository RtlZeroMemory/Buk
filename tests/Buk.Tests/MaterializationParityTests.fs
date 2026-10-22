// What this file is:
// Parity tests of generic materialization (PERF-REDUNDANT-001 T1.5).
// What it does:
// Pins the SemanticGeneric and Instantiated structural fingerprints of a set of generic
// programs to goldens captured before materialization stopped recomputing applications,
// and checks instantiation's handed-over route against re-materializing the extended body.
// Why and how:
// Each case binds, lowers and instantiates one source; the goldens in
// tests/fixtures/perf-parity/t1-5.json map "<case>/<phase>" to the fingerprint's hash.
// They change only under a decided change (FP1, RA1, ID1, DS1, CS-NATIVE2).
namespace Buk.Tests

open System
open System.Collections.Generic
open System.IO
open System.Text.Json
open Buk.Base
open Buk.Mir
open Buk.Semantics
open Xunit

[<Trait("Slice", "mir")>]
[<Trait("Category", "PerfParity")>]
type MaterializationParityTests() =
    static let cases =
        [ "keep-copy",
          "module Main; func Keep[T](value: T): T requires T: Copy { return value; } export func Main(): i32 { return Keep(42); }"
          "nested-struct",
          "module Main; struct Inner[T] { Value: T; } struct Outer[T] { Item: Inner[T]; } func Wrap[T](take value: T): Outer[T] { return Outer[T] { Item: Inner[T] { Value: value } }; } export func Main(): i32 { let o = Wrap[i32](42); return o.Item.Value; }"
          "nested-nested-struct",
          "module Main; struct Inner[T] { Value: T; } struct Outer[T] { Item: Inner[Inner[T]]; } func Make[T](take value: T): Outer[T] { return Outer[T] { Item: Inner[Inner[T]] { Value: Inner[T] { Value: value } } }; } export func Main(): i32 { let o = Make[i32](42); return o.Item.Value.Value; }"
          "union-pair",
          "module Main; union Maybe[T] { None, Some(T) } struct Pair[A, B] { First: A; Second: Maybe[B]; } func Build[A, B](take first: A, take second: B): Pair[A, B] { return Pair[A, B] { First: first, Second: Maybe[B].Some(second) }; } export func Main(): i32 { let p = Build[i32, bool](42, true); return p.First; }"
          "generic-method-conformance",
          "module Main; interface Reader { func Read[M](self, value: M): i32; } struct Cell[A] { Value: A; func Read[M](self, value: M): i32 { return 42; } } conform Cell[i32] to Reader; export func Main(): i32 { let c = Cell[i32] { Value: 1 }; return c.Read(true); }"
          "fallible-interface",
          "module Main; union E { Bad } interface Fallible { func Get(input: Self): i32 fails E; } struct S { } conform S to Fallible { func Get(input: S): i32 fails E { return 42; } } func Read[T](value: T): i32 requires T: Fallible { return T.Get(value) catch { _ => 0, }; } export func Main(): i32 { return Read(S { }); }"
          "associated-type",
          "module Main; interface Valued { type Item; func Read(self): Self.Item; } struct Cell { Value: i32; } conform Cell to Valued { type Item = i32; func Read(self): i32 { return self.Value; } } func ReadOne[R](value: R): R.Item requires R: Valued { return value.Read(); } export func Main(): i32 { return ReadOne(Cell { Value: 42 }); }"
          "const-generic-array",
          "module Main; func First[T, const N: usize](values: [T; N]): T requires T: Copy { return values[0]; } export func Main(): i32 { let values: [i32; 3] = [42, 1, 2]; return First[i32, 3](values); }"
          "generic-callable",
          "module Main; func Apply[T](value: T, f: func(T): T): T requires T: Copy { return f(value); } func Inc(value: i32): i32 { return value + 1; } export func Main(): i32 { return Apply(41, Inc); }"
          "generic-chain",
          "module Main; struct Cell[T] { Value: T; } func Get[T](cell: Cell[T]): T requires T: Copy { return cell.Value; } func Twice[T](cell: Cell[T]): T requires T: Copy { return Get(cell); } export func Main(): i32 { let c = Cell[i32] { Value: 42 }; let d = Cell[bool] { Value: true }; if Twice(d) { return Twice(c); } return 0; }" ]

    static let goldenPath () =
        Path.Combine(Helpers.repositoryRoot AppContext.BaseDirectory, "tests", "fixtures", "perf-parity", "t1-5.json")

    static let fingerprints (source: string) =
        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
        let generic = Pipeline.lower builtins hir
        let instantiated = Pipeline.instantiate generic |> Helpers.get

        [ "generic", Pipeline.fingerprint generic |> ContentHash.value
          "instantiated", Pipeline.fingerprint instantiated |> ContentHash.value ]

    static let actual () =
        let failed = ResizeArray<string>()

        let rows =
            cases
            |> List.collect (fun (name, source) ->
                try
                    fingerprints source |> List.map (fun (phase, hash) -> $"{name}/{phase}", hash)
                with error ->
                    failed.Add $"{name}: {error.Message.Split('\n')[0]}"
                    [])

        Assert.True(failed.Count = 0, String.Join(" | ", failed))
        rows

    // Instantiation's handed-over route against materializing the extended body afresh
    // (the former route): equal functions, interned applications, structural types,
    // context and failures. With no interned application the re-materialization adds
    // nothing; with one (an application the binder did not close, removed here by hand)
    // it adds that application's definition, which is why the fallback exists.
    static let compareRoutes (body: UncheckedMir) builtins =
        let handedFailures = ResizeArray<Diagnostic>()

        let handedMaterialized =
            MirMaterialization.materializedApplicationsWithWork ignore builtins handedFailures true body

        let handed =
            MirMaterialization.materializeExtendedFunctionsWithWork
                ignore
                None
                builtins
                handedFailures
                true
                AllApplications
                handedMaterialized
                body

        let freshFailures = ResizeArray<Diagnostic>()

        let extended =
            MirMaterialization.materializedApplicationsWithWork ignore builtins freshFailures true body
            |> fun materialized -> MirMaterialization.withMaterializedApplications materialized body

        let fresh =
            MirMaterialization.materializeFunctionsWithWork
                ignore
                None
                builtins
                freshFailures
                true
                AllApplications
                None
                extended

        Assert.True((handed = fresh), "the handed-over route differs from re-materialization")
        Assert.Equal<Diagnostic list>(List.ofSeq freshFailures, List.ofSeq handedFailures)

        let again =
            MirMaterialization.materializedApplicationsWithWork ignore builtins (ResizeArray()) true extended

        let byId (types: MirTypeDefinition list) =
            types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        handedMaterialized, again, byId extended.Types, byId (extended.Types @ again.Types)

    static let lowered source =
        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
        MirLowering.lower builtins hir, builtins

    /// The pinned generic sources (name, source), also read by the FP1 comparison (T3.4).
    static member internal Sources = cases

    [<Fact; Trait("Category", "MIR")>]
    member _.``generic and instantiated fingerprints equal their pre-T1.5 goldens``() =
        let actual = actual ()

        for key, hash in actual do
            ParityRender.recapture "t1-5" key hash

        // BUK_PERF_PARITY_CAPTURE=1 rewrites the goldens; run it only at the parent of a
        // decided change, never to make this test pass.
        if Environment.GetEnvironmentVariable "BUK_PERF_PARITY_CAPTURE" = "1" then
            let rows =
                actual |> List.map (fun (key, hash) -> KeyValuePair(key, hash)) |> Dictionary

            File.WriteAllText(
                goldenPath (),
                JsonSerializer.Serialize(rows, JsonSerializerOptions(WriteIndented = true, NewLine = "\n"))
                + "\n"
            )

        // `#` keys are the file's notes (the FP1 #decided-delta, R90).
        let golden =
            JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(goldenPath ()))
            |> Seq.filter (fun entry -> not (entry.Key.StartsWith '#'))
            |> Seq.map (fun entry -> KeyValuePair(entry.Key, entry.Value))
            |> Dictionary

        Assert.Equal(cases.Length * 2, golden.Count)

        let differences =
            actual
            |> List.choose (fun (key, hash) ->
                if not (golden.ContainsKey key) then
                    Some $"no golden for {key}"
                elif golden[key] <> hash then
                    Some $"{key}: {hash} differs from golden {golden[key]}"
                else
                    None)

        Assert.True(differences.IsEmpty, String.concat "\n" differences)

    [<Fact; Trait("Category", "MIR")>]
    member _.``instantiation hands over closed applications and re-materializes an interned one``() =
        let source = cases |> List.find (fst >> (=) "nested-struct") |> snd
        let body, builtins = lowered source

        // Closed applications (compiled source): nothing is interned, and materializing
        // the extended body repeats the context, failures and definitions exactly.
        let materialized, again, before, after = compareRoutes body builtins
        Assert.Empty materialized.Applications
        Assert.Empty again.Applications
        Assert.Equal(materialized.Context, again.Context)
        Assert.Equal<Diagnostic list>(materialized.ConstantFailures, again.ConstantFailures)
        Assert.True((before = after), "re-materialization changed the definitions")

        // Remove the concrete Inner[i32] the binder closed: materializing Outer[i32]
        // interns it, and only re-materialization defines it.
        let inner =
            body.TypeTemplates
            |> List.find (fun template -> template.Definition.Name = "Inner")
            |> _.Definition.TypeId

        let unclosed =
            { body with
                TypeApplications =
                    body.TypeApplications
                    |> List.filter (fun application -> not (application.TemplateTypeId = inner && application.Concrete)) }

        let materialized, _, before, after = compareRoutes unclosed builtins
        Assert.NotEmpty materialized.Applications
        Assert.True((before <> after), "re-materialization added no definition for the interned application")
