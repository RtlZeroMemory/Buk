// What this file is:
// Focused regression tests for BORROW-WITNESS-001 member WITNESS (T3.1-T3.5).
// What it does:
// Pins the witness facts borrow diagnostics keep (unwitnessed conflicts, reservations, the
// temporary a result outlives, the later use across an await), the proven CAN023 fix applied
// and executed, the refusal of an ambiguous fix, the message order tiebreak and DTO/CLI JSON parity.
// Why and how:
// Diagnostics never feed admission, so every repair an advice names is compiled and run; the
// parity check reads the snapshot before-images, which the BorrowBaselineContract tests compare
// byte for byte with the live CLI and service routes.
namespace Buk.Tests

open System
open System.IO
open System.Text.Json
open Buk.Base
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Xunit

[<Trait("Slice", "borrow"); Trait("Category", "WitnessDiagnostic")>]
type WitnessDiagnosticTests() =
    let repository = Helpers.repositoryRoot AppContext.BaseDirectory

    let read relative =
        File.ReadAllText(Path.Combine(repository, relative)).Replace("\r\n", "\n")

    let dependenciesOf (source: string) =
        let line =
            source.Split('\n')
            |> Array.tryFind (fun line -> line.StartsWith("// deps:", StringComparison.Ordinal))

        match line with
        | Some line ->
            line.Substring("// deps:".Length).Split(',')
            |> Array.map _.Trim()
            |> Array.filter ((<>) "")
            |> Array.toList
        | None -> []

    let build (source: string) =
        let dependencies = dependenciesOf source
        let packages = dependencies |> List.map (fun name -> "Buk." + name)

        CapsuleChains.build [] source dependencies packages
        |> fun (_, _, result) -> result

    let rejected source =
        match build source with
        | Error(Helpers.Diagnosed diagnostics) -> diagnostics
        | Error failure -> failwithf "expected source diagnostics, got %A" failure
        | Ok _ -> failwith "negative built successfully"

    // A corpus case staged as the corpus runner stages it (its dependency graph and grants), for
    // dependencies the in-process capsule chain does not assemble (Std.Runtime, Std.Thread).
    let rejectedCase relative =
        let casePath = Path.Combine(repository, relative)
        let case = File.ReadAllText casePath |> Corpus.parse |> Helpers.get

        Helpers.withArtifactRoot ("witness-" + Path.GetFileNameWithoutExtension relative) (fun root ->
            let manifest = Corpus.writePackage root casePath case

            match
                Service.buildWithOptionsFor
                    (NativeSupport.oracleRequest ())
                    { Inspect = false }
                    "baseline"
                    manifest
                    (Path.Combine(root, "out"))
            with
            | Error(Helpers.Diagnosed diagnostics) -> diagnostics
            | Error failure -> failwithf "expected source diagnostics, got %A" failure
            | Ok _ -> failwith "negative built successfully")

    let runs expected source =
        let artifact = build source |> Helpers.get
        Assert.Equal(expected, Helpers.run artifact.ExecutablePath)

    let find id (diagnostics: Diagnostic list) =
        diagnostics |> List.find (fun value -> value.Id = id)

    let span (source: string) (range: TextRange) =
        source.Substring(range.Start, range.Length)

    let unwitnessed point =
        ConflictingAccess(PointId.create point, LoanId.create point, ReadAccess)

    // T3.1 / DIAG-003 item 8: an error no witness accounts for is reported at its point beside
    // the witnessed ones. The rule this replaces (`conflicts.Count = 0`) dropped it as soon as
    // the function had any witnessed conflict.
    [<Fact>]
    member _.``an unwitnessed conflict is reported beside a witnessed one``() =
        let witnessed = unwitnessed 1
        let lone = unwitnessed 2
        let errors = [ witnessed; lone; DeadLoanUse(LoanId.create 3, PointId.create 3) ]

        Assert.Equal<PointId list>(
            [ PointId.create 2 ],
            BorrowSolve.unwitnessedConflictPoints errors (fun error -> error = witnessed)
        )

        Assert.Equal<PointId list>(
            [ PointId.create 1; PointId.create 2 ],
            BorrowSolve.unwitnessedConflictPoints errors (fun _ -> false)
        )

    // C25 (T3.3, T3.4): SEM354 names the temporary whose result dies (the receiver), its proven
    // CAN023 fix binds exactly that expression, and the fixed program compiles and runs.
    [<Fact>]
    member _.``the bind-the-temporary fix names the receiver, applies and runs``() =
        let source =
            read "tests/corpus/fail/box-element-access/temporary-outlives-statement.buk"

        let value = rejected source |> find "SEM354"

        Assert.Equal(
            "a borrowed result in 'Main' outlives the temporary value of `Make(a.AsSpan())`, which is dropped at the end of its statement",
            value.Message
        )

        Assert.Contains(
            "help: bind `Make(a.AsSpan())` to a local before this statement, then borrow from that local",
            value.Notes
        )

        Assert.Contains(
            value.Related,
            fun related ->
                related.Label = "the temporary value is created here"
                && span source related.Span = "Make(a.AsSpan())"
        )

        let fix = Assert.Single value.Fixes
        Assert.Equal("CAN023", fix.Id)
        Assert.Equal(MachineApplicable, fix.Applicability)

        let repaired =
            source.Remove(fix.Range.Start, fix.Range.Length).Insert(fix.Range.Start, fix.Replacement)

        Assert.Contains("    let temporary = Make(a.AsSpan());\n    let payload: Span[u8] = temporary.Get();", repaired)
        runs 42 repaired

    // C26 (T3.3, T3.4): the SEM202 snapshot case has two repairs that both compile and return 42
    // and 7; the advice names both and no fix is offered.
    [<Fact>]
    member _.``an ambiguous change conflict names both repairs and offers no fix``() =
        let value =
            read "tests/corpus/fail/borrow-fix-g2b1/default-result-change-after.buk"
            |> rejected
            |> find "SEM202"

        Assert.Empty value.Fixes

        Assert.Contains(
            "help: end that use of 's' before 'h' is changed, or borrow from 'h' again after it",
            value.Notes
        )

        Assert.Contains(value.Notes, fun note -> note.StartsWith("no automatic fix:", StringComparison.Ordinal))
        runs 42 (read "tests/corpus/run/borrow-witness/sem202-use-before-change.buk")
        runs 7 (read "tests/corpus/run/borrow-witness/sem202-reborrow-after-change.buk")

    // T3.2: SEM349 shows the later use that keeps the value live across the await.
    [<Fact>]
    member _.``a suspension conflict shows the later use it must move``() =
        let relative =
            "tests/corpus/fail/memory-safety/await-nested-generic-span-parameter.buk"

        let source = read relative
        let value = rejectedCase relative |> find "SEM349"

        Assert.Contains(
            value.Related,
            fun related ->
                related.Label = "'s' is used here, after the await, so it is live across it"
                && (span source related.Span).Contains("s.Count()", StringComparison.Ordinal)
        )

    // BP-R98: a structured child's Change reservation is a witnessed conflict, not the coarse
    // unwitnessed rule.
    [<Fact>]
    member _.``a structured child's reservation is a witnessed conflict``() =
        let value =
            rejectedCase "tests/corpus/fail/memory-safety/scope-child-change-capture-body-write.buk"
            |> find "SEM202"

        Assert.Contains("while the structured child started by the call to 'Spawn' still reserves it", value.Message)
        Assert.DoesNotContain("'scope'", value.Message)
        Assert.Contains(value.Notes, fun note -> note.StartsWith("help: access", StringComparison.Ordinal))

    // Census diagnostic/scope-end-first-carrier-name (C33 u1): the scope-end conflict names the
    // holder live at the witness use (the outer list 'ys'), not the loan's first carrier ('xs').
    [<Fact>]
    member _.``a scope-end conflict names the holder live at the witness use``() =
        let value =
            read "tests/corpus/fail/memory-safety/scratch-claim-container-token-two-token-swap.buk"
            |> rejected
            |> find "SEM329"

        Assert.Equal("'temp' goes out of scope here while 'ys', which borrows from it, is still live", value.Message)

    // T3.2 (review F1): a place path is printed only as the source spells it. A union case's
    // payload (a synthetic field) and the whole-element range a dynamic index lowers to end the
    // path, so `h.Slot` and `arr` are named, never `h.Slot.Item1` or `arr[0..18446744073709551615]`.
    [<Fact>]
    member _.``a place path ends at a case payload or a whole-element range``() =
        let payload =
            read "tests/borrow-matrix/g4b/a10-var-field-is-overwrite-inside.buk"
            |> rejected
            |> find "SEM202"

        Assert.Equal("'h.Slot' is changed here while 't', which borrows from it, is still live", payload.Message)

        Assert.Equal<string list>(
            [ "'t' holds an exclusive borrow of 'h.Slot'"
              "help: end that use of 't' before 'h.Slot' is changed, or borrow from 'h.Slot' again after it"
              "no automatic fix: the two repairs compile and observe different values (the value before the change, or after it)" ],
            payload.Notes
        )

        let messages =
            read "tests/borrow-matrix/audit/b6/ai02-single-store-var-changed-by-call.buk"
            |> rejected
            |> List.filter (fun value -> value.Id = "SEM202")
            |> List.map _.Message
            |> List.sort

        let changed item place =
            $"'{place}' is changed here while '{item}', which borrows from it, is still live"

        // DIAG-003 item 23 (oneReportPerBorrow): the conflicts of one borrow are one report at the
        // earliest located conflict; the later ones, including the whole-element `arr[1]` reports,
        // become its related notes.
        Assert.Equal<string list>([ changed "a" "arr" ], messages)

    // T3.2: equal positions, stages and ids are ordered by message, in either input order.
    [<Fact>]
    member _.``equal positions are ordered by message``() =
        let diagnostic message =
            { Id = "SEM202"
              Category = Semantic
              Stage = "borrow"
              FileId = Some(SourceFileId.create 1)
              Range = Some(TextRange.create 4 2)
              Message = message
              Related = []
              Notes = []
              Fixes = [] }

        let values = [ diagnostic "b"; diagnostic "a" ]

        Assert.Equal<string list>([ "a"; "b" ], Diagnostics.order values |> List.map _.Message)
        Assert.Equal<string list>([ "a"; "b" ], Diagnostics.order (List.rev values) |> List.map _.Message)

    // T3.5 (FN5, DIAG-003 item 7): the service DTO and the CLI JSON carry identical facts for every
    // snapshot case: id, severity, category, stage, range, message, labelled related spans, notes.
    [<Fact>]
    member _.``the service DTO and the CLI JSON carry identical facts``() =
        let directory =
            Path.Combine(repository, "roadmap/assessments/borrow-baseline-contracts-001/diagnostics")

        use manifest =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "fixtures.json")))

        for fixture in manifest.RootElement.GetProperty("cases").EnumerateArray() do
            let id = fixture.GetProperty("id").GetString()

            use cli =
                JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, id + ".cli.json")))

            use service =
                JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, id + ".service.json")))

            let text (element: JsonElement) (name: string) =
                match element.TryGetProperty name with
                | true, value when value.ValueKind <> JsonValueKind.Null -> value.ToString()
                | _ -> "null"

            let facts (diagnostic: JsonElement) (range: JsonElement -> string) =
                [ yield text diagnostic "id"
                  yield text diagnostic "severity"
                  yield text diagnostic "category"
                  yield text diagnostic "stage"
                  yield range diagnostic
                  yield text diagnostic "message"
                  for related in diagnostic.GetProperty("related").EnumerateArray() do
                      yield $"""{text related "start"}+{text related "length"}: {text related "label"}"""
                  for note in diagnostic.GetProperty("notes").EnumerateArray() do
                      yield note.GetString() ]

            let cliFacts =
                cli.RootElement.GetProperty("diagnostics").EnumerateArray()
                |> Seq.map (fun diagnostic ->
                    facts diagnostic (fun value -> $"""{text value "start"}+{text value "length"}"""))
                |> Seq.toList

            let serviceFacts =
                service.RootElement.GetProperty("diagnostics").EnumerateArray()
                |> Seq.map (fun diagnostic ->
                    facts diagnostic (fun value ->
                        match value.TryGetProperty "range" with
                        | true, range when range.ValueKind <> JsonValueKind.Null ->
                            $"""{text range "start"}+{text range "length"}"""
                        | _ -> "null+null"))
                |> Seq.toList

            Assert.True((cliFacts = serviceFacts), $"{id}: the service DTO and the CLI JSON differ")

            // The fixes a diagnostic carries are the report's fixes (no other producer offers one
            // for these cases).
            let fix (value: JsonElement) (range: JsonElement) =
                $"""{text value "id"} {text value "applicability"} {text range "start"}+{text range "length"} {text value "replacement"}"""

            let cliFixes =
                cli.RootElement.GetProperty("diagnostics").EnumerateArray()
                |> Seq.collect (fun diagnostic -> diagnostic.GetProperty("fixes").EnumerateArray())
                |> Seq.map (fun value -> fix value value)
                |> Seq.toList

            let serviceFixes =
                service.RootElement.GetProperty("fixes").EnumerateArray()
                |> Seq.map (fun value -> fix value (value.GetProperty "range"))
                |> Seq.toList

            Assert.True((cliFixes = serviceFixes), $"{id}: the service DTO and the CLI JSON fixes differ")
