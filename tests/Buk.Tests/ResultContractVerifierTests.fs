// What this file is:
// Tests of C12's independent result-contract verifier (MirResultOrigins, MIR090; rulings
// CO-R141, CO-R144).
// What it does:
// Pins the coverage relation (prefix directions, the kind table, the caller-default envelope
// for undescribed contracts, the FR1 owned failure ceiling, retention), shows a valid
// forwarding chain is clean in every policy, shows the verifier fires without any seed on
// defect #15's witness on the pre-FIX-1 base (Paranoid rejects with MIR090 where Production
// admits), and shows a forged (understating) published summary is caught through the
// explicit test-facing probe alone.
// Why and how:
// The verifier exists because BorrowExports.verifyResultContract re-runs the inference that
// produced the contract, so a wrong inferred summary verified itself (#15). These tests never
// consult inference: coverage cases are hand-built descriptors, and the program cases observe
// MirAdmission's policies and the `resultOriginsProblems` probe, whose forge is an explicit
// parameter no production route can supply.
namespace Buk.Tests

open System.IO
open Buk.Base
open Buk.Mir
open Buk.Semantics
open Xunit

module internal ResultContractProbes =
    let genericOf (source: string) =
        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
        Pipeline.lower builtins hir

    // Valid borrowing whose summaries are correct on this member's base: a direct storage
    // view (Arr) and a whole-parameter forwarder (Id). The two-helper field-forwarding twin
    // (FIX-1 d14) is itself defect #15 on this base — Arr2 publishes Owned — so it joins the
    // clean set only at the step-2 MERGE-BASE containing FIX-1.
    let validForwarding =
        "module Main; "
        + "func Get(s: Span[i32]): i32 { return 42; } "
        + "view struct VA { S: Span[i32]; A: [i32; 4]; } "
        + "func Arr(v: VA): Span[i32] { return v.A.AsSpan(); } "
        + "func Id(s: Span[i32]): Span[i32] { return s; } "
        + "export func Main(): i32 { var a: [i32; 4] = [42; 4]; let v = VA { S: a.AsSpan(), A: [42; 4] }; let r = Id(Arr(v)); return Get(r); }"

    // Defect #15's witness shape (FIX-1 o7/m5): the forwarded view's storage is a callee-local
    // owner's field, so the only sound summaries state the parameter-field origin; the
    // pre-FIX-1 inference on this member's base states Owned instead.
    let defect15Witness =
        "module Main; "
        + "func Get(s: Span[i32]): i32 { return 42; } "
        + "struct PA { S: Span[i32]; A: [i32; 4]; } "
        + "func Arr(v: PA): Span[i32] { return v.A.AsSpan(); } "
        + "func Arr2(v: PA): Span[i32] { return Arr(v); } "
        + "func Make(s: Span[i32]): Span[i32] { let v = PA { S: s, A: [5; 4] }; return Arr2(v); } "
        + "export func Main(): i32 { var a: [i32; 4] = [42; 4]; let r = Make(a.AsSpan()); return Get(r); }"

    // A generic whole-value return: Same's contract states the two field-precision
    // origins, so the verifier must leaf-expand the whole-parameter origin under the
    // applied type id the template body uses (its definition lives under the
    // template id). Corpus twin: run/borrow-closeout-fix1/change-field-rearrange-generic-direct-valid.
    let genericWholeReturn =
        "module Main; "
        + "view struct H[T] { Left: Span[T]; Right: Span[T]; } "
        + "func Same[T](h: H[T]): H[T] { return h; } "
        + "func GetLeft[T](h: H[T]): Span[T] { return h.Left; } "
        + "func Get(s: Span[i32]): i32 { return 42; } "
        + "export func Main(): i32 { var a: [i32; 4] = [42; 4]; let h = H { Left: a.AsSpan(), Right: a.AsSpan() }; return Get(GetLeft(Same(h))); }"

    // The Std.Sync Lock shape: a guard built from a Change input's places. The shared
    // components state SharedBorrow (a Change seed must not make them exclusive); the
    // mutable-view component states ExclusiveBorrow and keeps the exclusive reading.
    let lockGuard =
        "module Main; "
        + "view struct NM { Addr: Span[i32]; } "
        + "struct Storage { Native: NM; Value: [i32; 4]; } "
        + "view struct Guard { Native: NM; Protected: Span[i32]; } "
        + "view struct MutGuard { Protected: MutView[[i32; 4]]; } "
        + "func Lock(change s: Storage): Guard { return Guard { Native: s.Native, Protected: s.Value.AsSpan() }; } "
        + "func LockMut(change s: Storage): MutGuard { return MutGuard { Protected: s.Value }; } "
        + "func Get(g: Guard): i32 { return 42; } "
        + "export func Main(): i32 { var a: [i32; 4] = [42; 4]; var s = Storage { Native: NM { Addr: a.AsSpan() }, Value: [42; 4] }; let g = Lock(change s); let m = LockMut(change s); return Get(g); }"

    let descriptor relations =
        match RelationDescriptor.create relations with
        | Ok descriptor -> descriptor
        | Error errors -> failwithf "invalid test descriptor: %A" errors

    let place root path = { Root = root; Path = path }

    let origin root path kind : MirResultOrigins.Origin =
        { Root = MirResultOrigins.Boundary root
          Path = path
          Kind = kind }

type ResultContractVerifierTests() =
    [<Fact; Trait("Category", "ResultContractVerifier"); Trait("Category", "MIR")>]
    member _.``coverage: prefix directions and the kind table``() =
        let result = ResultContractProbes.place ResultRoot []
        let param0 = ResultContractProbes.place (ParameterRoot 0) []
        let param0A = ResultContractProbes.place (ParameterRoot 0) [ "A" ]
        let covers = MirResultOrigins.covers Set.empty false Verified

        let sharedFromWhole =
            ResultContractProbes.descriptor [ SharedBorrow(result, [ param0 ]) ]

        // A whole-input source covers a field origin; a field source does not cover the whole.
        Assert.True(
            covers
                sharedFromWhole
                MirResultOrigins.ResultSink
                []
                (ResultContractProbes.origin (ParameterRoot 0) [ "A" ] MirResultOrigins.SharedKind)
        )

        let sharedFromField =
            ResultContractProbes.descriptor [ SharedBorrow(result, [ param0A ]) ]

        Assert.False(
            covers
                sharedFromField
                MirResultOrigins.ResultSink
                []
                (ResultContractProbes.origin (ParameterRoot 0) [] MirResultOrigins.SharedKind)
        )

        // A fact on the whole result covers a result-field origin; the reverse does not.
        Assert.True(
            covers
                sharedFromWhole
                MirResultOrigins.ResultSink
                [ "F" ]
                (ResultContractProbes.origin (ParameterRoot 0) [] MirResultOrigins.SharedKind)
        )

        let sharedFieldTarget =
            ResultContractProbes.descriptor [ SharedBorrow(ResultContractProbes.place ResultRoot [ "F" ], [ param0 ]) ]

        Assert.False(
            covers
                sharedFieldTarget
                MirResultOrigins.ResultSink
                []
                (ResultContractProbes.origin (ParameterRoot 0) [] MirResultOrigins.SharedKind)
        )

        // Kinds: an exclusive fact covers a shared origin, never the reverse; a borrow origin
        // is not covered by backing alone; backing and transfer need BackedBy.
        let exclusive =
            ResultContractProbes.descriptor [ ExclusiveBorrow(result, [ param0 ]) ]

        Assert.True(
            covers
                exclusive
                MirResultOrigins.ResultSink
                []
                (ResultContractProbes.origin (ParameterRoot 0) [] MirResultOrigins.SharedKind)
        )

        Assert.False(
            covers
                sharedFromWhole
                MirResultOrigins.ResultSink
                []
                (ResultContractProbes.origin (ParameterRoot 0) [] MirResultOrigins.ExclusiveKind)
        )

        let backed = ResultContractProbes.descriptor [ BackedBy(result, [ param0 ]) ]

        Assert.False(
            covers
                backed
                MirResultOrigins.ResultSink
                []
                (ResultContractProbes.origin (ParameterRoot 0) [] MirResultOrigins.SharedKind)
        )

        Assert.True(
            covers
                backed
                MirResultOrigins.ResultSink
                []
                (ResultContractProbes.origin (ParameterRoot 0) [] MirResultOrigins.BackingKind)
        )

        Assert.True(
            covers
                backed
                MirResultOrigins.ResultSink
                []
                (ResultContractProbes.origin (ParameterRoot 0) [] MirResultOrigins.TransferKind)
        )

        // Owned and stated-empty cover no origin: the defect #15 shape.
        let owned = ResultContractProbes.descriptor [ Owned result ]

        Assert.False(
            covers
                owned
                MirResultOrigins.ResultSink
                []
                (ResultContractProbes.origin (ParameterRoot 0) [ "A" ] MirResultOrigins.SharedKind)
        )

        Assert.False(
            covers
                (ResultContractProbes.descriptor [])
                MirResultOrigins.ResultSink
                []
                (ResultContractProbes.origin (ParameterRoot 0) [] MirResultOrigins.BackingKind)
        )

    [<Fact; Trait("Category", "ResultContractVerifier"); Trait("Category", "MIR")>]
    member _.``coverage: undescribed reads by the caller default, frame-local never covered``() =
        let covers = MirResultOrigins.covers Set.empty false Verified
        let unspecified = RelationDescriptor.unspecified

        Assert.True(
            covers
                unspecified
                MirResultOrigins.ResultSink
                []
                (ResultContractProbes.origin (ParameterRoot 0) [ "A" ] MirResultOrigins.SharedKind)
        )

        let frameLocal: MirResultOrigins.Origin =
            { Root = MirResultOrigins.FrameLocal
              Path = []
              Kind = MirResultOrigins.BackingKind }

        Assert.False(covers unspecified MirResultOrigins.ResultSink [] frameLocal)
        Assert.False(covers unspecified MirResultOrigins.FailureSink [] frameLocal)

        // FR1: a stated contract with no failure facts is the owned failure ceiling.
        let stated =
            ResultContractProbes.descriptor
                [ SharedBorrow(
                      ResultContractProbes.place ResultRoot [],
                      [ ResultContractProbes.place (ParameterRoot 0) [] ]
                  ) ]

        Assert.False(
            covers
                stated
                MirResultOrigins.FailureSink
                []
                (ResultContractProbes.origin (ParameterRoot 0) [] MirResultOrigins.SharedKind)
        )

        let statedFailure =
            ResultContractProbes.descriptor
                [ FailureRelation(
                      BackedBy(
                          ResultContractProbes.place ResultRoot [],
                          [ ResultContractProbes.place (ParameterRoot 0) [] ]
                      )
                  ) ]

        Assert.True(
            covers
                statedFailure
                MirResultOrigins.FailureSink
                []
                (ResultContractProbes.origin (ParameterRoot 0) [] MirResultOrigins.BackingKind)
        )

        // Retention: a Change-target BackedBy covers a retained origin at or under its place.
        let retention =
            ResultContractProbes.descriptor
                [ BackedBy(
                      ResultContractProbes.place (ParameterRoot 1) [],
                      [ ResultContractProbes.place (ParameterRoot 0) [] ]
                  ) ]

        Assert.True(
            covers
                retention
                (MirResultOrigins.RetentionSink(ResultContractProbes.place (ParameterRoot 1) [ "Slot" ]))
                [ "Slot" ]
                (ResultContractProbes.origin (ParameterRoot 0) [] MirResultOrigins.SharedKind)
        )

        Assert.False(
            covers
                retention
                (MirResultOrigins.RetentionSink(ResultContractProbes.place (ParameterRoot 1) []))
                []
                (ResultContractProbes.origin (ParameterRoot 2) [] MirResultOrigins.SharedKind)
        )

    [<Fact; Trait("Category", "ResultContractVerifier"); Trait("Category", "MIR")>]
    member _.``coverage: a field transfer is owned, a top origin takes any borrow or backing fact``() =
        let covers = MirResultOrigins.covers Set.empty false Verified

        let owned =
            ResultContractProbes.descriptor [ Owned(ResultContractProbes.place ResultRoot []) ]

        // A value moved out of a consumed input's field is owned data (StringBuilder.Build:
        // String { Value: take self.Value }); a view into that field's storage is backing
        // and still needs a fact. Retention keeps the narrower whole-input reading.
        Assert.True(
            covers
                owned
                MirResultOrigins.ResultSink
                []
                (ResultContractProbes.origin (ParameterRoot 0) [ "Value" ] MirResultOrigins.TransferKind)
        )

        Assert.False(
            covers
                owned
                MirResultOrigins.ResultSink
                []
                (ResultContractProbes.origin (ParameterRoot 0) [ "Value" ] MirResultOrigins.BackingKind)
        )

        Assert.False(
            covers
                owned
                (MirResultOrigins.RetentionSink(ResultContractProbes.place (ParameterRoot 1) []))
                []
                (ResultContractProbes.origin (ParameterRoot 0) [ "Value" ] MirResultOrigins.TransferKind)
        )

        // The caller-default top of an undescribed callee: a BackedBy fact covers it (a
        // List built in captured storage), and so does a borrow fact; Owned does not.
        let backed =
            ResultContractProbes.descriptor
                [ BackedBy(
                      ResultContractProbes.place ResultRoot [ "Bytes" ],
                      [ ResultContractProbes.place (ParameterRoot 0) [] ]
                  ) ]

        Assert.True(
            covers
                backed
                MirResultOrigins.ResultSink
                [ "Bytes" ]
                (ResultContractProbes.origin (ParameterRoot 0) [] MirResultOrigins.TopKind)
        )

        Assert.False(
            covers
                owned
                MirResultOrigins.ResultSink
                [ "Bytes" ]
                (ResultContractProbes.origin (ParameterRoot 0) [] MirResultOrigins.TopKind)
        )

    [<Fact; Trait("Category", "ResultContractVerifier"); Trait("Category", "MIR")>]
    member _.``storage backing and undescribed templates read by the caller default``() =
        // Backing from the `in storage` allocator is covered under any contract; backing
        // from another parameter still needs a fact.
        let coversStorage = MirResultOrigins.covers (set [ ParameterRoot 1 ]) false Verified

        Assert.True(
            coversStorage
                (ResultContractProbes.descriptor [])
                MirResultOrigins.ResultSink
                []
                (ResultContractProbes.origin (ParameterRoot 1) [] MirResultOrigins.BackingKind)
        )

        Assert.False(
            coversStorage
                (ResultContractProbes.descriptor [])
                MirResultOrigins.ResultSink
                []
                (ResultContractProbes.origin (ParameterRoot 0) [] MirResultOrigins.BackingKind)
        )

        // A generic template stating no result or failure fact reads by the caller default
        // (decided at each application); the same empty descriptor stays exact concretely.
        let coversTemplate = MirResultOrigins.covers Set.empty true Verified
        let coversConcrete = MirResultOrigins.covers Set.empty false Verified

        Assert.True(
            coversTemplate
                (ResultContractProbes.descriptor [])
                MirResultOrigins.ResultSink
                []
                (ResultContractProbes.origin (ParameterRoot 0) [] MirResultOrigins.SharedKind)
        )

        Assert.True(
            coversTemplate
                (ResultContractProbes.descriptor [])
                MirResultOrigins.FailureSink
                []
                (ResultContractProbes.origin (ParameterRoot 0) [] MirResultOrigins.SharedKind)
        )

        Assert.False(
            coversConcrete
                (ResultContractProbes.descriptor [])
                MirResultOrigins.ResultSink
                []
                (ResultContractProbes.origin (ParameterRoot 0) [] MirResultOrigins.SharedKind)
        )

    [<Fact; Trait("Category", "ResultContractVerifier"); Trait("Category", "MIR")>]
    member _.``valid direct and whole-parameter forwarding is clean in every policy``() =
        let generic = ResultContractProbes.genericOf ResultContractProbes.validForwarding

        match Pipeline.resultOriginsProblems id generic with
        | [] -> ()
        | problems ->
            let contracts =
                (Pipeline.contracts generic).Functions
                |> Map.toList
                |> List.map (fun (id, contract) ->
                    $"function#{FunctionId.value id} state=%A{contract.RelationState} relations=%A{RelationDescriptor.relations contract.Relations}")
                |> String.concat "\n"

            failwithf "valid twin findings:\n%s\ncontracts:\n%s" (String.concat "\n" problems) contracts

        for policy in [ Production; Paranoid ] do
            match Pipeline.instantiateWithWork policy (MirWork.unmetered ignore ignore) generic with
            | Ok _ -> ()
            | Error rejection -> failwithf "%A rejected the valid twin: %s" policy (MirRejection.message rejection)

    [<Fact; Trait("Category", "ResultContractVerifier"); Trait("Category", "MIR")>]
    member _.``a guard built from change places reads shared except its mutable view``() =
        let generic = ResultContractProbes.genericOf ResultContractProbes.lockGuard

        match Pipeline.resultOriginsProblems id generic with
        | [] -> ()
        | problems -> failwithf "lock guard findings:\n%s" (String.concat "\n" problems)

        // Negative neighbor: forge SharedBorrow alone over both guards; the mutable
        // view's exclusive origin must still fire.
        let forge (body: UncheckedMir) =
            let shared =
                ResultContractProbes.descriptor
                    [ SharedBorrow(
                          ResultContractProbes.place ResultRoot [],
                          [ ResultContractProbes.place (ParameterRoot 0) [] ]
                      ) ]

            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if RelationDescriptor.isUnspecified function'.Relations then
                            function'
                        else
                            { function' with Relations = shared }) }

        let problems = Pipeline.resultOriginsProblems forge generic
        Assert.False(List.isEmpty problems, "the verifier accepted a shared-only summary over a mutable view")
        Assert.True(problems |> List.exists (fun problem -> problem.Contains "exclusive"), $"%A{problems}")

    [<Fact; Trait("Category", "ResultContractVerifier"); Trait("Category", "MIR")>]
    member _.``a generic whole-value return expands to its field origins under the applied id``() =
        let generic = ResultContractProbes.genericOf ResultContractProbes.genericWholeReturn

        match Pipeline.resultOriginsProblems id generic with
        | [] -> ()
        | problems -> failwithf "generic whole-return findings:\n%s" (String.concat "\n" problems)

        // Negative neighbor: forge Owned over functions and templates alike; the leaf
        // origins must still fire (the expansion must not become an exemption).
        let forge (body: UncheckedMir) =
            let owned =
                ResultContractProbes.descriptor [ Owned(ResultContractProbes.place ResultRoot []) ]

            let forgeFunction (function': MirFunction) =
                if RelationDescriptor.isUnspecified function'.Relations then
                    function'
                else
                    { function' with Relations = owned }

            { body with
                Functions = body.Functions |> List.map forgeFunction
                FunctionTemplates =
                    body.FunctionTemplates
                    |> List.map (fun template ->
                        { template with
                            Function = forgeFunction template.Function }) }

        let problems = Pipeline.resultOriginsProblems forge generic
        Assert.False(List.isEmpty problems, "the verifier accepted Owned over a borrowing generic return")
        Assert.True(problems |> List.exists (fun problem -> problem.Contains "Left"), $"%A{problems}")

    [<Fact; Trait("Category", "ResultContractVerifier"); Trait("Category", "MIR")>]
    member _.``MIR090 fires unseeded on defect #15's witness (pre-FIX-1 base)``() =
        // On this member's base the FIX-1 producer fix is not merged, so Production admits the
        // witness and only the independent verifier sees the understated summary. After the
        // step-2 MERGE-BASE containing FIX-1, the borrow solve rejects the witness first and
        // this fact is re-pinned to the seeded-defect suite (CO-R144).
        let generic = ResultContractProbes.genericOf ResultContractProbes.defect15Witness

        match Pipeline.instantiateWithWork Production (MirWork.unmetered ignore ignore) generic with
        | Ok _ -> ()
        | Error rejection ->
            failwithf "Production no longer admits the witness (FIX-1 merged?): %s" (MirRejection.message rejection)

        let problems = Pipeline.resultOriginsProblems id generic
        Assert.False(List.isEmpty problems, "the verifier stayed silent on defect #15's witness")

        Assert.True(
            problems |> List.exists (fun problem -> problem.Contains "parameter[0].A"),
            $"no finding names the dropped parameter-field origin: %A{problems}"
        )

        match Pipeline.instantiateWithWork Paranoid (MirWork.unmetered ignore ignore) generic with
        | Ok _ -> failwith "Paranoid admitted defect #15's witness"
        | Error rejection ->
            Assert.True(
                (MirRejection.message rejection).Contains "MIR090",
                $"Paranoid rejected without MIR090: {MirRejection.message rejection}"
            )

    [<Fact; Trait("Category", "ResultContractVerifier"); Trait("Category", "MIR")>]
    member _.``a forged understating summary is caught through the probe alone``() =
        let generic = ResultContractProbes.genericOf ResultContractProbes.validForwarding

        // Forge: state Owned on every body-bearing function's result, as defect #15's wrong
        // summary producer did. The probe's forge is an explicit argument; nothing in
        // production can supply it.
        let forge (body: UncheckedMir) =
            let owned =
                ResultContractProbes.descriptor [ Owned(ResultContractProbes.place ResultRoot []) ]

            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if RelationDescriptor.isUnspecified function'.Relations then
                            function'
                        else
                            { function' with Relations = owned }) }

        let problems = Pipeline.resultOriginsProblems forge generic

        Assert.False(
            List.isEmpty problems,
            $"the verifier accepted a forged understating summary; unforged problems: %A{Pipeline.resultOriginsProblems id generic}"
        )

        Assert.True(problems |> List.exists (fun problem -> problem.Contains ".A"), $"%A{problems}")


    [<Fact; Trait("Category", "ResultContractVerifier"); Trait("Category", "MIR")>]
    member _.``the verifier shares no origin computation with inference or recovery``() =
        // The fsproj order already makes a call into MirRelationInference or BorrowRecovery a
        // compile error; this scan pins the MirStoreRecovery exclusion and that no production
        // entry point reaches the test-facing probe (CO-R144).
        let root = Corpus.directory () |> Path.GetDirectoryName |> Path.GetDirectoryName

        let codeOf relative =
            File.ReadAllLines(Path.Combine(root, relative))
            |> Array.filter (fun line -> not (line.TrimStart().StartsWith "//"))
            |> String.concat "\n"

        let verifier = codeOf "src/Buk.Mir/MirResultOrigins.fs"

        for forbidden in
            [ "MirRelationInference."
              "BorrowRecovery."
              "MirStoreRecovery."
              "BorrowExports." ] do
            Assert.False(verifier.Contains forbidden, $"MirResultOrigins references {forbidden}")

        for relative in Directory.GetFiles(Path.Combine(root, "src/Buk.Compiler"), "*.fs", SearchOption.AllDirectories) do
            Assert.False(
                File.ReadAllText(relative).Contains "resultOriginsProblems",
                $"a production compiler file reaches the probe: {relative}"
            )

    // TEMP TRIAGE2 (strip before commit): dump MIR090 findings per corpus case.
    [<Fact; Trait("Category", "ResultContractTriage")>]
    member _.``TEMP triage2 corpus cases``() : unit =
        let directory = Corpus.directory ()
        let root = Directory.GetParent(directory).Parent.FullName
        let out = File.CreateText(Path.Combine(root, ".buk/c12/triage2.txt"))

        let dump line =
            out.WriteLine(line: string)
            out.Flush()

        let cases =
            File.ReadAllLines(Path.Combine(root, ".buk/c12/cases73.txt"))
            |> Array.filter (fun line -> line.Trim().Length > 0)

        for case in cases do
            let relative = case.Replace("corpus/", "")
            let casePath = Path.Combine(directory, relative.Replace('/', Path.DirectorySeparatorChar))

            let packageRoot =
                Directory
                    .CreateDirectory(Path.Combine(root, ".buk", "c12", $"tpkg-{System.Guid.NewGuid():N}"))
                    .FullName

            try
                let parsed = File.ReadAllText casePath |> Corpus.parse |> Helpers.get
                let manifest = Corpus.writePackage packageRoot casePath parsed

                match Buk.Compiler.PackageCompilation.createSession manifest with
                | Error error -> dump $"{case}: SESSION ERROR %A{error}"
                | Ok(session, _) ->
                    match session.MirGeneric() with
                    | Error error -> dump $"{case}: GENERIC ERROR %A{error}"
                    | Ok generic ->
                        let contracts = (Pipeline.contracts generic).Functions
                        let mutable seen: (FunctionId * string) list = []

                        let observe (body: UncheckedMir) =
                            for function' in body.Functions @ (body.FunctionTemplates |> List.map _.Function) do
                                let id = function'.FunctionId

                                let state =
                                    contracts
                                    |> Map.tryFind id
                                    |> Option.map (fun c -> $"%A{c.RelationState}")
                                    |> Option.defaultValue "?"

                                seen <-
                                    (id,
                                     $"key=%A{function'.StableKey} state={state} prim=%A{function'.CompilerPrimitive} relations=%A{RelationDescriptor.relations function'.Relations}")
                                    :: seen

                            body

                        let problems = Pipeline.resultOriginsProblems observe generic
                        dump $"{case}: {problems.Length} problem(s)"

                        for problem in problems do
                            dump ("  " + problem)

                        for id, text in seen |> List.rev |> List.distinctBy fst do
                            if problems |> List.exists (fun p -> p.StartsWith($"function#{FunctionId.value id} ")) then
                                dump $"  FN fn#{FunctionId.value id} {text}"
            with error ->
                dump $"{case}: ERROR {error.Message}"

        out.Dispose()

