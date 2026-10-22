// What this file is:
// Tests of decision APPFACTS1 in PERF-VERIFY-001: a materialized generic application keeps its
// template's source-local facts at every phase. `ApplicationLocalsTests` and
// `ApplicationLocalsParityTests` are xUnit collections of the MIR domain.
// What it does:
// Pins the sealed template-to-copy local mapping (`UncheckedMir.ApplicationLocals`): equal to the
// SemanticGeneric application rows, unchanged by instantiation, specialization, the Primitive
// transforms and CodegenReady preparation although instantiation drops the application rows, and
// rejected (MIR063) at every forged-input admission when forged. SealedShape compares the sealed
// MIR of the parity golden cases with the sprint base, both decided shape changes normalized
// (FP1, R9, R64).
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

// SealedShape owns the sprint's one FP1 (R9, R64) comparison form of a sealed MIR body: the
// StructuralFingerprint of its authority and body field by field, with the two decided shape
// changes normalized. The APPFACTS1 mapping (`ApplicationLocals`, on the body and the authority)
// is left out. Each function's await field is left out before specialization (T3.4 plans awaits
// at SemanticGeneric and Instantiated, the parent planned none); from Specialized on its await
// points are kept (`AwaitPlan`, the parent's `Frame.AwaitPoints`; no frame is no point), so plan
// content is compared there (R63). Read by reflection, so the same code hashes a parent body and
// a head body, and the two are equal exactly when they differ only by the decided changes.
module internal SealedShape =
    let private flags =
        System.Reflection.BindingFlags.Public
        ||| System.Reflection.BindingFlags.NonPublic

    let private fieldsOf (record: obj) =
        Array.zip
            (Microsoft.FSharp.Reflection.FSharpType.GetRecordFields(record.GetType(), flags))
            (Microsoft.FSharp.Reflection.FSharpValue.GetRecordFields(record, flags))

    // A record's field values without the mapping field (a parent record has none to leave out).
    let private withoutMapping (record: obj) : obj array =
        fieldsOf record
        |> Array.filter (fun (field, _) -> field.Name <> "ApplicationLocals")
        |> Array.map snd

    // The await points a function's await field holds: `AwaitPlan` (a list) or `Frame` (an
    // option of a record whose `AwaitPoints` is the list).
    let private awaitPoints (field: System.Reflection.PropertyInfo) (value: obj) : obj option =
        match field.Name with
        | "AwaitPlan" -> Some value
        | "Frame" ->
            match value with
            | null -> Some(box ([]: MirAwaitPoint list))
            | frame ->
                let plan = frame.GetType().GetProperty("Value").GetValue(frame)
                Some(plan.GetType().GetProperty("AwaitPoints").GetValue(plan))
        | _ -> None

    let private withoutAwait (keepPoints: bool) (function': MirFunction) : obj array =
        fieldsOf (box function')
        |> Array.choose (fun (field, value) ->
            match awaitPoints field value with
            | None -> Some value
            | Some points when keepPoints -> Some points
            | Some _ -> None)

    let private templateWithoutAwait keepPoints (template: MirFunctionTemplate) : obj array =
        Microsoft.FSharp.Reflection.FSharpValue.GetRecordFields(template, flags)
        |> Array.map (function
            | :? MirFunction as function' -> box (withoutAwait keepPoints function')
            | other -> other)

    /// The normalized fingerprint of a sealed body (any phase; a VerifiedCodegenReady reads its body).
    let rec fingerprint (admitted: obj) =
        let case, fields =
            Microsoft.FSharp.Reflection.FSharpValue.GetUnionFields(admitted, admitted.GetType(), flags)

        if case.Name = "VerifiedCodegenReady" then
            fingerprint fields[0]
        else
            let body = fields[2] :?> UncheckedMir

            let keepPoints =
                match body.Phase with
                | SemanticGeneric
                | Instantiated -> false
                | Specialized
                | Primitive
                | CodegenReady -> true

            StructuralFingerprint.ofValue (
                withoutMapping fields[1],
                withoutMapping (
                    box
                        { body with
                            Functions = []
                            FunctionTemplates = [] }
                ),
                body.Functions |> List.map (withoutAwait keepPoints),
                body.FunctionTemplates |> List.map (templateWithoutAwait keepPoints)
            )
            |> ContentHash.value

    /// Every sealed-MIR golden row of the parity fixtures (t1-4, t3-2 and t3-3 Primitive, t1-6
    /// Specialized, t1-5 SemanticGeneric and Instantiated) with its normalized fingerprint.
    let rows (materializationSources: (string * string) list) =
        let corpus task (admitted: Buk.Compiler.CompilerSession -> obj) =
            PrimitiveParity.golden task
            |> Map.toList
            |> List.map (fun (path, _) ->
                $"{task}/{path}", PrimitiveParity.caseSession ("fp1-" + task) path (admitted >> fingerprint))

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

        let primitive (session: Buk.Compiler.CompilerSession) =
            session.PrimitiveMir() |> Helpers.get |> box

        corpus "t1-4" primitive
        @ corpus "t3-2" primitive
        @ corpus "t3-3" primitive
        @ corpus "t1-6" (fun session -> session.SpecializedMir() |> Helpers.get |> box)
        @ sources

// FP1 (R9, R64): the sealed-MIR parity goldens (t1-4, t1-5, t1-6, t3-2, t3-3) moved only by the sprint's two
// decided shape changes, T3.4's await plan and APPFACTS1's mapping: their normalized fingerprints on
// this tree equal those captured with the same comparison form at the sprint base efbff990
// (tests/fixtures/perf-parity/t3-fp1.json), except the three t3-3 cases whose source CONFREF1 migrated
// (a decided delta). The goldens themselves were re-captured once on the combined tree
// (#decided-delta). R68 (recorded delta): the Specialized plan takes the planned defer uses, so the
// one t1-6 row whose Suspending function keeps a local live through a pending defer
// (bounded-template-async-consumed) carries the head's points in t3-fp1 and t1-6. PERF-IDENTITY-001
// FP1 (R90, R91) re-captured t3-fp1 in place with the other sealed-MIR goldens; the Sprint-4 decided
// changes are proven by MirRenumberingParityTests against t4-5.json.
[<Trait("Slice", "mir")>]
[<Trait("Category", "PerfParity")>]
type SealedShapeParityTests() =
    [<Fact>]
    member _.``sealed MIR parity goldens differ from the sprint base only by the decided shape changes``() =
        let parent = PrimitiveParity.golden "t3-fp1"

        let actual = SealedShape.rows MaterializationParityTests.Sources |> Map.ofList

        for KeyValue(row, hash) in actual do
            ParityRender.recapture "t3-fp1" row hash

        Assert.Equal<Set<string>>(parent.Keys |> Set.ofSeq, actual.Keys |> Set.ofSeq)

        let differences =
            parent
            |> Map.toList
            |> List.filter (fun (row, hash) -> actual[row] <> hash)
            |> List.map (fun (row, hash) -> $"{row}: {actual[row]} differs from the sprint base {hash}")

        Assert.True(List.isEmpty differences, System.String.Join("\n", differences))

    // StructuralFingerprintTests' sealed-phase goldens (#decided-delta): the program's normalized
    // fingerprints at every sealed phase equal those captured with this form at efbff990.
    [<Fact>]
    member _.``sealed phase fingerprint goldens differ from the sprint base only by the decided shape changes``() =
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

        // PERF-IDENTITY-001 FP1 (R90, #decided-delta): function-local locals (T4.5) and the MIR
        // stable keys (T4.6); PERF-PARALLEL-001 (S5-R23/R46/R118): the StableFunctionKeys and
        // SourceCoordinates metadata fields. The `sealed-phase/*` rows of
        // MirRenumberingParityTests show the decided forms equal the parent's. BORROW-FINAL-INTEGRATION-001
        // BP-R150: re-captured once; classified in roadmap/assessments/borrow-final-integration-001/bp-r150/.
        let fingerprints =
            [ box generic; box instantiated; box specialized; box primitive; box ready ]
            |> List.map SealedShape.fingerprint

        fingerprints
        |> List.iteri (fun index hash -> ParityRender.recapture "sealed-phase-shape" (string index) hash)

        Assert.Equal<string list>(
            [ "7eb42a4b5efcdfc11a48ac85617b91ac857f8fda2ccd17f4d08829a88a3c41f6"
              "3e6664bfcf2ab28b1a1ad3f6320367f1491ce01d4b8759bf548bb8d690ece97e"
              "68adb141dfd133df62e0491e09c9f199f2b2615f5c4c8df957224fe2bbcda9dc"
              "2db9dc3c033b74aa82d61ad682238bb8d4c745b6525b5d83d82f0529833d9410"
              "c3f9085d8531997b002dd2049003fb36f276fef20494738fd8bc0baf60aac2f4" ],
            fingerprints
        )
