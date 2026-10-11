// What this file is:
// Tests of decision APPFACTS1 in PERF-VERIFY-001: a materialized generic application keeps its
// template's source-local facts at every phase. `ApplicationLocalsTests` and
// `ApplicationLocalsParityTests` are xUnit collections of the MIR domain.
// What it does:
// Pins the sealed template-to-copy local mapping (`UncheckedMir.ApplicationLocals`): equal to the
// SemanticGeneric application rows, unchanged by instantiation, specialization, the Primitive
// transforms and CodegenReady preparation although instantiation drops the application rows, and
// rejected (MIR063) at every forged-input admission when forged. Compares the sealed MIR of the
// parity golden cases with their parent-commit form with the mapping left out (FP1, R9, R64).
// Why and how:
// `BorrowModel.boundaryLoanProgram` maps a template's declared and pattern locals onto each
// application through this mapping; it read the application rows before, which instantiation
// consumes, so Instantiated, Specialized and Primitive verified an application without the facts
// SemanticGeneric had. Sealed bodies are read by reflection (their union case is private).
namespace Buk.Tests

open Buk.Base
open Buk.Mir
open Buk.Semantics
open Xunit

// ApplicationLocalsShape owns the reading of a sealed body and its mapping-free FP1 form.
module internal ApplicationLocalsShape =
    let private flags =
        System.Reflection.BindingFlags.Public
        ||| System.Reflection.BindingFlags.NonPublic

    /// The authority and the body of a sealed MIR body (any phase).
    let parts (admitted: obj) : EventEffectAuthority * UncheckedMir =
        let _, fields =
            Microsoft.FSharp.Reflection.FSharpValue.GetUnionFields(admitted, admitted.GetType(), flags)

        fields[1] :?> EventEffectAuthority, fields[2] :?> UncheckedMir

    /// The sealed body inside a verified CodegenReady body.
    let readyBody (ready: VerifiedCodegenReady) : obj =
        let _, fields =
            Microsoft.FSharp.Reflection.FSharpValue.GetUnionFields(box ready, typeof<VerifiedCodegenReady>, flags)

        fields[0]

    // A record's field values without the mapping field (a parent record has none to leave out).
    let private withoutMapping (record: obj) : obj array =
        Array.zip
            (Microsoft.FSharp.Reflection.FSharpType.GetRecordFields(record.GetType(), flags))
            (Microsoft.FSharp.Reflection.FSharpValue.GetRecordFields(record, flags))
        |> Array.filter (fun (field, _) -> field.Name <> "ApplicationLocals")
        |> Array.map snd

    /// The mapping-free fingerprint of a sealed body: authority and body field by field.
    let fingerprint (admitted: obj) =
        let authority, body = parts admitted

        StructuralFingerprint.ofValue (withoutMapping (box authority), withoutMapping (box body))
        |> ContentHash.value

    /// Every sealed-MIR golden row of the parity fixtures (t1-4 Primitive, t1-6 Specialized,
    /// t1-5 SemanticGeneric and Instantiated) with its mapping-free fingerprint.
    let rows (materializationSources: (string * string) list) =
        let corpus task (admitted: Buk.Compiler.CompilerSession -> obj) =
            PrimitiveParity.golden task
            |> Map.toList
            |> List.map (fun (path, _) ->
                $"{task}/{path}", PrimitiveParity.caseSession ("appfacts-" + task) path (admitted >> fingerprint))

        let sources =
            materializationSources
            |> List.collect (fun (name, source) ->
                // A source the pinned test cannot compile has no row (as in t1-5).
                try
                    let bound = Helpers.bind source |> Helpers.get
                    let builtins = Helpers.builtins bound.Module.Context
                    let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
                    let generic = Pipeline.lower builtins hir
                    let instantiated = Pipeline.instantiate generic |> Helpers.get

                    [ $"t1-5/{name}/generic", fingerprint (box generic)
                      $"t1-5/{name}/instantiated", fingerprint (box instantiated) ]
                with _ ->
                    [])

        corpus "t1-4" (fun session -> session.PrimitiveMir() |> Helpers.get |> box)
        @ corpus "t1-6" (fun session -> session.SpecializedMir() |> Helpers.get |> box)
        @ sources

[<Trait("Slice", "mir")>]
[<Trait("Category", "ApplicationFacts")>]
type ApplicationLocalsTests() =
    // One ordinary (non-dispatch) application of a template with a declared and a pattern local.
    static let source =
        "module Main; func Keep[T](take value: T, flag: i32): T { let kept = value; let level = match flag { 1 => 1, other => other + 1, }; _ = level; return kept; } export func Main(): i32 { return Keep(42, 1); }"

    static let phases () =
        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
        let generic = Pipeline.lower builtins hir
        let instantiated = Pipeline.instantiate generic |> Helpers.get
        let specialized = Pipeline.specialize instantiated |> Helpers.get
        let primitive = Pipeline.primitive specialized |> Helpers.get
        let ready = Pipeline.codegenReady primitive |> Helpers.get
        generic, instantiated, specialized, primitive, ready

    // Forgeries of the mapping: a copy local retargeted to another local, and a row removed.
    static let forgeries (body: UncheckedMir) : (string * UncheckedMir) list =
        let row = body.ApplicationLocals |> List.find (fun row -> row.LocalIds.Length >= 2)

        // The first two copy locals exchanged: each template local names another copy local.
        let retargeted =
            body.ApplicationLocals
            |> List.map (fun candidate ->
                match candidate.LocalIds with
                | (first, firstCopy) :: (second, secondCopy) :: rest when candidate = row ->
                    { candidate with
                        LocalIds = (first, secondCopy) :: (second, firstCopy) :: rest }
                | _ -> candidate)

        [ "retargeted",
          { body with
              ApplicationLocals = retargeted }
          "removed",
          { body with
              ApplicationLocals = body.ApplicationLocals |> List.filter ((<>) row) } ]

    static let rejectedAsAuthorityMismatch (label: string) (result: Result<unit, string>) =
        match result with
        | Error message -> Assert.Contains("MIR063", message)
        | Ok() -> failwithf "%s: a forged application mapping was admitted" label

    [<Fact>]
    member _.``the template-to-copy mapping is sealed and the same at every phase``() =
        let generic, instantiated, specialized, primitive, ready = phases ()
        let genericAuthority, genericBody = ApplicationLocalsShape.parts (box generic)

        let expected =
            genericBody.FunctionApplications |> List.map MirApplicationLocals.ofApplication

        Assert.NotEmpty expected
        Assert.Equal<MirApplicationLocals list>(expected, genericBody.ApplicationLocals)
        Assert.Equal<MirApplicationLocals list>(expected, genericAuthority.ApplicationLocals)

        let _, instantiatedBody = ApplicationLocalsShape.parts (box instantiated)

        // Instantiation materializes the application and drops its row; the mapping stays.
        let application =
            expected
            |> List.find (fun row ->
                instantiatedBody.Functions
                |> List.exists (fun function' -> function'.FunctionId = row.FunctionId))

        Assert.DoesNotContain(instantiatedBody.FunctionApplications, fun row -> row.FunctionId = application.FunctionId)

        let readyBody = ApplicationLocalsShape.readyBody ready

        for label, admitted in
            [ "instantiated", box instantiated
              "specialized", box specialized
              "primitive", box primitive
              "codegen-ready", readyBody ] do
            let authority, body = ApplicationLocalsShape.parts admitted
            Assert.True((body.ApplicationLocals = expected), $"{label}: the body mapping changed")
            Assert.True((authority.ApplicationLocals = expected), $"{label}: the sealed mapping changed")

    [<Fact>]
    member _.``a forged application mapping is rejected at every forged-input admission``() =
        let generic, instantiated, _, _, ready = phases ()
        let _, genericBody = ApplicationLocalsShape.parts (box generic)
        let _, instantiatedBody = ApplicationLocalsShape.parts (box instantiated)

        let _, readyRaw =
            ApplicationLocalsShape.parts (ApplicationLocalsShape.readyBody ready)

        Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Result.isOk)
        Assert.True(Pipeline.tryAdmitInstantiatedUnchecked id instantiated |> Result.isOk)
        Assert.True(Pipeline.tryAdmitCodegenReadyUnchecked id ready |> Result.isOk)

        for label, forged in forgeries genericBody do
            Pipeline.tryAdmitSemanticGenericUnchecked (fun _ -> forged) generic
            |> rejectedAsAuthorityMismatch $"semantic-generic {label}"

        for label, forged in forgeries instantiatedBody do
            Pipeline.tryAdmitInstantiatedUnchecked (fun _ -> forged) instantiated
            |> rejectedAsAuthorityMismatch $"instantiated {label}"

        for label, forged in forgeries readyRaw do
            Pipeline.tryAdmitCodegenReadyUnchecked (fun _ -> forged) ready
            |> rejectedAsAuthorityMismatch $"codegen-ready {label}"

// FP1 (R9, R64): the sealed-MIR parity goldens move only by the APPFACTS1 mapping field. Their
// mapping-free fingerprints equal those captured at the parent commit 8d6c5842
// (tests/fixtures/perf-parity/t3-appfacts.json, captured with this comparison form).
[<Trait("Slice", "mir")>]
[<Trait("Category", "PerfParity")>]
type ApplicationLocalsParityTests() =
    [<Fact>]
    member _.``sealed MIR parity goldens differ from the parent only by the application mapping``() =
        let parent = PrimitiveParity.golden "t3-appfacts"

        let actual =
            ApplicationLocalsShape.rows MaterializationParityTests.Sources |> Map.ofList

        Assert.Equal<Set<string>>(parent.Keys |> Set.ofSeq, actual.Keys |> Set.ofSeq)

        for KeyValue(row, hash) in parent do
            Assert.True((actual[row] = hash), $"{row}: {actual[row]} differs from the parent {hash}")
