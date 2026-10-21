// What this file is:
// Production lowering evidence for BORROW-BASELINE-001 C05 and C20.
// What it does:
// Retains ordinary package/session phase facts, actual BorrowSolve inputs and admission results.
// Why and how:
// Real Std dependencies supply authenticated view constructors. Existing producer stages and
// the sole input owner are read without injecting raw facts or weakening admission.
namespace Buk.Tests

open System
open System.Collections.Generic
open System.IO
open Buk.Base
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Xunit

[<Trait("Slice", "borrow")>]
type BorrowBaselineProductionTests() =
    let overlapAdmissionMatches =
        function
        | Error "MIR061 conflicting imported boundary relation" -> true
        | _ -> false

    let overlapSessionMatches =
        function
        // One SEM202 for the one borrow of 'cells' (DIAG-003 item 23, BP-R135): its later
        // conflicts are related spans of that report, not reports of their own.
        | Error(Helpers.Diagnosed [ diagnostic ]) ->
            diagnostic.Id = "SEM202"
            && diagnostic.Category = Semantic
            && diagnostic.Stage = "borrow"
            && (diagnostic.Related
                |> List.exists (fun related -> related.Label = "the same borrow also conflicts here"))
        | _ -> false

    let overlapRawMatches (input: RelationInput) (solution: RelationSolution) =
        solution.Errors
        |> List.exists (function
            | ConflictingAccess(point, target, WriteThroughAccess carrier) as conflict ->
                (input.Accesses
                 |> List.exists (fun access -> access.Point = point && access.Kind = WriteThroughAccess carrier))
                && List.contains (target, point) solution.LoanStates.Value.LiveLoans
                && (input.Loans
                    |> List.exists (fun held ->
                        held.Loan = target
                        && held.Kind = ExclusiveLoan
                        && (input.Loans
                            |> List.exists (fun issued ->
                                issued.Loan <> target
                                && issued.Kind = ExclusiveLoan
                                && issued.Point = point
                                && issued.Place = held.Place
                                && List.contains (issued.Loan, carrier) input.LoanCarriers
                                && (List.contains (ConflictingLoans(point, target, issued.Loan)) solution.Errors
                                    || List.contains (ConflictingLoans(point, issued.Loan, target)) solution.Errors)))))
                && (solution.ConflictWitnesses
                    |> List.exists (fun (error, loan, usePoint) ->
                        error = conflict
                        && loan = target
                        && (usePoint
                            |> Option.exists (fun actual ->
                                actual <> point && List.contains (target, actual) input.LoanUses))))
            | _ -> false)

    // Read the sole production owner through its solve observer. No raw mutation is admitted
    // as production evidence; phase admission below remains an independent prerequisite.
    let productionRelationInputs builtins states (body: UncheckedMir) =
        let constantFailures = ResizeArray<Diagnostic>()

        let applications =
            MirMaterialization.materializedApplicationsWithWork ignore builtins constantFailures false body

        let definitions =
            body.Types @ applications.Types
            |> List.map (fun row -> row.TypeId, row)
            |> Map.ofList

        let materialized, _, _, _ =
            MirMaterialization.materializeFunctionsWithWork
                ignore
                None
                builtins
                constantFailures
                false
                AllApplications
                (Some applications)
                body

        let functions =
            body.Functions @ (body.FunctionTemplates |> List.map _.Function) @ materialized

        Assert.Empty constantFailures

        let retirement: MirRetirementFacts =
            { Builtins = builtins
              Definitions = definitions
              FixedArrays = body.FixedArrays |> List.map (fun row -> row.TypeId, row) |> Map.ofList
              ExactCleanupOwners = MirCleanupVerification.exactCleanupOwners body functions
              CopyBound = MirFacts.copyBoundTypes body }

        let stores =
            functions
            |> List.map (fun function' ->
                function'.FunctionId,
                MirCleanupVerification.aggregateProjectionStoreLocations body.Phase retirement function')
            |> Map.ofList

        MirBorrow.boundaryFunctions
            ignore
            (fun program canonical mutableLocals function' ->
                // The production reconstruction reports its own recovery problem, schedule and
                // input (MirBorrow.verifyBoundaryLoansSolveObserved); nothing is re-derived here.
                let observed = ResizeArray()

                MirBorrow.verifyBoundaryLoansSolveObserved
                    ignore
                    (fun recovery scheduled (input: Lazy<RelationInput>) ->
                        let problem = recovery.Problem

                        observed.Add(
                            function'.FunctionId,
                            problem,
                            if problem.IsSome then
                                None
                            else
                                Some(input.Value, scheduled, RelationSolve.admitted input.Value)
                        ))
                    program
                    canonical
                    mutableLocals
                    function'
                |> ignore

                Assert.Equal(1, observed.Count)
                List.ofSeq observed)
            builtins
            states
            body
            definitions
            functions
            stores

    // Print each atomic row separately: the enclosing HIR/MIR context exceeds
    // F# structured formatting's default budget before reaching the solve facts.
    let printed name value =
        let text = sprintf "%A" value
        Assert.False(text.Contains("...", StringComparison.Ordinal), $"truncated required evidence: {name}")
        text

    let rows name values =
        let values = values |> Seq.toList

        seq {
            yield $"{name} count={values.Length}"

            for value in values do
                yield printed name value
        }
        |> String.concat "\n"

    let relationEvidence (input: RelationInput) (solution: RelationSolution) =
        let fields =
            [ rows "Points" input.Points
              rows "Edges" input.Edges
              rows "Loans" input.Loans
              rows "LoanUses" input.LoanUses
              rows "LoanKills" input.LoanKills
              rows "ChangeReservations" input.ChangeReservations
              rows "Accesses" input.Accesses
              rows "AffineFacts" input.AffineFacts
              rows "DisjointLoans" input.DisjointLoans
              rows "SameAuthorityLoans" input.SameAuthorityLoans
              rows "SharedStrongClaims" input.SharedStrongClaims
              rows "SharedLoanBackings" input.SharedLoanBackings
              rows "SharedBackingReleases" input.SharedBackingReleases
              rows "LoanCarriers" input.LoanCarriers
              rows "CrossingEvidence" input.CrossingEvidence
              rows "CrossingDemands" input.CrossingDemands
              "SuspensionResumePolicy\n"
              + printed "SuspensionResumePolicy" input.SuspensionResumePolicy
              rows "SuspensionDemands" input.SuspensionDemands
              rows "SyntheticPoints" input.SyntheticPoints
              rows "LiveLoans" solution.LoanStates.Value.LiveLoans
              rows "ReservedChanges" solution.LoanStates.Value.ReservedChanges
              rows "ActiveChanges" solution.LoanStates.Value.ActiveChanges
              rows "ConflictWitnesses" solution.ConflictWitnesses
              rows "Errors" solution.Errors
              "Telemetry\n" + printed "Telemetry" solution.Telemetry ]

        Assert.Equal(25, fields.Length)
        String.concat "\n\n" fields

    let functionEvidence (function': MirFunction) =
        [ yield
              sprintf
                  "Function=%A\nStableKey=%s\nExecution=%s"
                  function'.FunctionId
                  (printed "StableKey" function'.StableKey)
                  (printed "Execution" function'.Execution)
          yield rows "Relations" (RelationDescriptor.relations function'.Relations)
          yield rows "AccessSummary" (AccessSummary.accesses function'.AccessSummary)
          yield rows "Parameters" function'.Parameters
          yield rows "AwaitPlan" function'.AwaitPlan
          for block in function'.Blocks do
              yield sprintf "Block=%A" block.Id
              yield rows "Instructions" block.Instructions
              yield "Terminator=" + printed "Terminator" block.Terminator ]
        |> String.concat "\n\n"

    let writeProductionExperiment name source generic admission ready facts (body: UncheckedMir) =
        let root = Helpers.repositoryRoot AppContext.BaseDirectory
        let directory = Path.Combine(root, ".buk", "borrow-baseline-solver", "experiments")
        Directory.CreateDirectory directory |> ignore

        let context =
            sprintf
                "source=%s\n\nSemanticGeneric=%A\n\nadmission=%A\n\nCodegenReady=%A\n"
                source
                generic
                admission
                ready

        let boundary =
            facts
            |> List.map (fun (functionId, problem, solved) ->
                let header = sprintf "Function=%A\nRecoveryProblem=%A" functionId problem

                match solved with
                | None -> header + "\nNo constructed input: recovery prerequisite failed."
                | Some(input, scheduled, solution) ->
                    sprintf "%s\nProductionSolveScheduled=%b\n\n%s" header scheduled (relationEvidence input solution))
            |> String.concat "\n\n"

        let functions (body: UncheckedMir) =
            body.Functions |> List.map functionEvidence |> String.concat "\n\n"

        let readyFunctions =
            match ready with
            | Ok readyBody -> functions readyBody
            // A source rejection carries its package's sources (DIAG-003 item 3); the experiment
            // already records the source, so the row prints the diagnostics.
            | Error(Helpers.DiagnosedIn(_, diagnostics)) -> "Rejected=" + printed "CodegenReady rejection" diagnostics
            | Error rejection -> "Rejected=" + printed "CodegenReady rejection" rejection

        let text =
            context
            + $"\n\nCompleteBoundaryFacts count={facts.Length} inputFields=27 solutionFields=6\n"
            + boundary
            + "\n\nSemanticGenericFunctions\n"
            + functions body
            + "\n\nCodegenReadyFunctions\n"
            + readyFunctions

        File.WriteAllText(Path.Combine(directory, name + ".txt"), text)

    [<Theory;
      InlineData("c05-live-self");
      InlineData("c05-kill-at-write");
      InlineData("c05-divergent-kill");
      InlineData("c05-overlap-control");
      InlineData("c20-static-field");
      InlineData("c20-whole-local");
      InlineData("c20-deferred-thunk");
      InlineData("c20-take-callable-field");
      Trait("Category", "BorrowCore");
      Trait("Category", "BorrowBaselineExperiment")>]
    member _.``baseline production experiments retain actual phase and solve facts``(name: string) =
        let root = Helpers.repositoryRoot AppContext.BaseDirectory

        let source =
            File.ReadAllText(Path.Combine(root, "tests", "fixtures", "borrow-baseline", name + ".buk"))

        let path = Path.Combine(root, "tests", "fixtures", "borrow-baseline", name + ".buk")

        PrimitiveParity.caseSession "borrow-baseline" path (fun session ->
            let generic = session.MirGeneric() |> Helpers.get
            let captured = ref None

            let admission =
                Pipeline.tryAdmitSemanticGenericUnchecked
                    (fun body ->
                        captured.Value <- Some body
                        body)
                    generic

            let body = captured.Value.Value
            let builtins = Helpers.builtins body.Context

            let states =
                (Pipeline.contracts generic).Functions
                |> Map.map (fun _ row ->
                    { RelationState = row.RelationState
                      AccessState = row.AccessState }
                    : MirContractStates)

            let facts = productionRelationInputs builtins states body
            let repeated = productionRelationInputs builtins states body

            let decided rows =
                rows
                |> List.map (fun (functionId, problem, solved) ->
                    functionId,
                    problem,
                    solved
                    |> Option.map (fun (input, scheduled, solution) ->
                        input,
                        scheduled,
                        solution.LoanStates.Value,
                        solution.ConflictWitnesses,
                        solution.Errors,
                        solution.Telemetry))

            Assert.True(decided facts = decided repeated, "production input construction was not deterministic")

            let ready = session.Mir()

            writeProductionExperiment
                name
                source
                (session.Hir(), body, decided facts)
                admission
                (ready |> Result.map Pipeline.value)
                facts
                body

            if name = "c05-live-self" then
                ready |> Helpers.get |> ignore

                Assert.Contains(
                    facts,
                    fun (_, problem, solved) ->
                        problem.IsNone
                        && (solved
                            |> Option.exists (fun (input, scheduled, solution) ->
                                scheduled
                                && input.Accesses
                                   |> List.exists (fun access ->
                                       match access.Kind with
                                       | WriteThroughAccess carrier ->
                                           input.LoanCarriers
                                           |> List.exists (fun (loan, actual) ->
                                               actual = carrier
                                               && List.contains
                                                   (loan, access.Point)
                                                   solution.LoanStates.Value.LiveLoans)
                                       | _ -> false)))
                )

            if name = "c05-overlap-control" then
                let run =
                    (session.Hir() |> Helpers.get |> Hir.value).Bodies
                    |> List.find (fun row -> row.Name = "Run")
                    |> _.FunctionId

                let _, problem, solved =
                    facts |> List.find (fun (functionId, _, _) -> functionId = run)

                Assert.True(problem.IsNone, "Run input collection failed before the overlap")
                let input, scheduled, solution = solved |> Option.get
                Assert.True(scheduled, "Run's conflict was not a production-scheduled solve")

                Assert.True(
                    overlapRawMatches input solution,
                    "Run lacks the live exclusive overlap, issuing carrier and later-use witness"
                )

                let neighbors =
                    [ "access conflict",
                      input,
                      { solution with
                          Errors =
                              solution.Errors
                              |> List.filter (function
                                  | ConflictingAccess _ -> false
                                  | _ -> true) }
                      "loan conflict",
                      input,
                      { solution with
                          Errors =
                              solution.Errors
                              |> List.filter (function
                                  | ConflictingLoans _ -> false
                                  | _ -> true) }
                      "live target",
                      input,
                      { solution with
                          LoanStates =
                              lazy
                                  { solution.LoanStates.Value with
                                      LiveLoans = [] } }
                      "issuing carrier", { input with LoanCarriers = [] }, solution
                      "later-use witness", input, { solution with ConflictWitnesses = [] } ]

                for missing, changedInput, changedSolution in neighbors do
                    Assert.False(
                        overlapRawMatches changedInput changedSolution,
                        $"missing {missing} satisfied the overlap control"
                    )

                Assert.True(
                    overlapAdmissionMatches admission,
                    "independent Paranoid admission must reject MIR061 at its own boundary"
                )

                let actual =
                    match ready with
                    | Error(Helpers.Diagnosed diagnostics) ->
                        diagnostics
                        |> List.map (fun diagnostic -> $"{diagnostic.Id}/{diagnostic.Category}/{diagnostic.Stage}")
                        |> String.concat ", "
                    | Error failure -> $"%A{failure}"
                    | Ok _ -> "accepted"

                Assert.True(
                    overlapSessionMatches ready,
                    $"actual session must reject with one Semantic/borrow SEM202 for the borrow, got {actual}"
                )

                match ready with
                | Error(Helpers.Diagnosed diagnostics) ->
                    Assert.All(
                        diagnostics,
                        fun diagnostic -> Assert.True(diagnostic.FileId.IsSome && diagnostic.Range.IsSome)
                    )

                    Assert.Contains(
                        diagnostics,
                        fun diagnostic ->
                            diagnostic.Related
                            |> List.exists (fun note ->
                                source
                                    .Substring(note.Span.Start, note.Span.Length)
                                    .Contains("current", StringComparison.Ordinal))
                    )
                | _ -> failwith "overlap session diagnostic owner changed"

            // Exact outcome per remaining row (REV-BB-SOLVER final r1 F3): admission, the session
            // result and each row's key fact. Every row but the overlap control (MIR061, above)
            // is admitted at SemanticGeneric today.
            if name <> "c05-overlap-control" then
                Assert.True(Result.isOk admission, "SemanticGeneric admission changed")

            let runId () =
                (session.Hir() |> Helpers.get |> Hir.value).Bodies
                |> List.find (fun row -> row.Name = "Run")
                |> _.FunctionId

            if name = "c05-kill-at-write" || name = "c05-divergent-kill" then
                // Accepted today: the scheduled Run solve reports nothing, and the write goes
                // through a carrier whose loan is live at the write (it is killed later, C05).
                ready |> Helpers.get |> ignore
                let run = runId ()

                let _, problem, solved =
                    facts |> List.find (fun (functionId, _, _) -> functionId = run)

                Assert.True(problem.IsNone, "Run input collection failed")
                let input, scheduled, solution = solved |> Option.get
                Assert.True(scheduled, "Run's solve is not production-scheduled")
                Assert.Empty solution.Errors
                Assert.NotEmpty input.LoanKills

                Assert.True(
                    input.Accesses
                    |> List.exists (fun access ->
                        match access.Kind with
                        | WriteThroughAccess carrier ->
                            input.LoanCarriers
                            |> List.exists (fun (loan, actual) ->
                                actual = carrier
                                && List.contains (loan, access.Point) solution.LoanStates.Value.LiveLoans)
                        | _ -> false),
                    "Run lacks a live carrier write-through"
                )

            let runPlan () =
                let readyBody = ready |> Helpers.get |> Pipeline.value
                let run = runId ()
                (readyBody.Functions |> List.find (fun function' -> function'.FunctionId = run)).AwaitPlan

            if name = "c20-whole-local" then
                // The awaited whole local is cancelled by its static cleanup.
                Assert.Contains(
                    runPlan (),
                    fun point ->
                        point.Cancellation.Origins
                        |> List.exists (function
                            | MirCanonicalLocalCleanup(local, typeId), MirStaticCleanup(actual, actualType, _) ->
                                local = actual && typeId = actualType
                            | _ -> false)
                )

            if name = "c20-deferred-thunk" then
                // The registered defer is cancelled through its deferred thunk on both paths.
                let isThunk =
                    function
                    | MirRegisteredCleanup _, MirDeferredThunk _ -> true
                    | _ -> false

                Assert.Contains(
                    runPlan (),
                    fun point ->
                        List.exists isThunk point.Cancellation.Origins
                        && point.InvokeCancellation
                           |> Option.exists (fun plan -> List.exists isThunk plan.Origins)
                )

            if name = "c20-take-callable-field" then
                // The census MIR051 row (CLOSEOUT-A, BP-R177): the field-carried `suspends` callable is
                // read out of its aggregate only; with no producer in the program its type refines
                // vacuously Direct, so Run's invocation is a Direct call and the program reaches
                // CodegenReady (it was the MIR051 invariant).
                let readyBody = ready |> Helpers.get |> Pipeline.value
                let run = runId ()

                let runFunction =
                    readyBody.Functions |> List.find (fun function' -> function'.FunctionId = run)

                Assert.Equal(Direct, runFunction.Execution)

            if name = "c20-static-field" then
                let readyBody = ready |> Helpers.get |> Pipeline.value

                Assert.Contains(
                    readyBody.Functions,
                    fun function' ->
                        function'.AwaitPlan
                        |> List.exists (fun point ->
                            point.Cancellation.Origins
                            |> List.exists (function
                                | MirCanonicalPlaceCleanup place, MirStaticPlaceCleanup(actual, _) ->
                                    place = actual && not place.FieldPath.IsEmpty
                                | _ -> false))
                ))

    // BORROW-CORE-001 T2.10 (C20) cannot-target pin. Place cleanups have one producer, the
    // canonical rollback origins of a suspending invoke (MirTransforms): the place a retiring Take
    // pass of that invoke moves. Over every await plan of each accepted case, every place cleanup
    // is rooted in a body local or a Take parameter (never a Look or Change parameter place, whose
    // moves at a suspension are rejected first), equals a place its own invoke moves with a
    // retiring Take pass, and a Take parameter root is taken by the function's access summary, so
    // the registration (summary-invisible in MirSummaryScheduler) adds no unsummarized access.
    [<Theory;
      InlineData("fixture:c20-static-field");
      InlineData("fixture:c20-whole-local");
      InlineData("check/borrow-core-exits/c20-take-field-pending-take.buk");
      Trait("Category", "BorrowCore");
      Trait("Category", "BorrowBaselineExperiment")>]
    member _.``cancellation place cleanups target only places their invoke moves``(case: string) =
        let root = Helpers.repositoryRoot AppContext.BaseDirectory

        let path =
            if case.StartsWith("fixture:", StringComparison.Ordinal) then
                Path.Combine(root, "tests", "fixtures", "borrow-baseline", case.Substring 8 + ".buk")
            else
                case

        PrimitiveParity.caseSession "borrow-core-exits" path (fun session ->
            let ready = session.Mir() |> Helpers.get |> Pipeline.value

            let rec transferred (value: MirValue) : MirRollbackPlace option =
                match value.Kind with
                | MirLoadLocal local ->
                    Some
                        { Root = local
                          FieldPath = []
                          Type = value.Type }
                | MirField(receiver, field) ->
                    transferred receiver
                    |> Option.map (fun place ->
                        { place with
                            FieldPath = place.FieldPath @ [ receiver.Type, field ]
                            Type = value.Type })
                | MirTransfer(true, _, inner) -> transferred inner
                | MirPass(_, Take, true, _, passed) -> transferred passed
                | _ -> None

            let rec retiringTakes (value: MirValue) =
                match value.Kind with
                | MirPass(_, Take, true, _, passed) -> Option.toList (transferred passed)
                | _ -> []

            let cleanups =
                [ for function' in ready.Functions do
                      for point in function'.AwaitPlan do
                          for plan in point.Cancellation :: Option.toList point.InvokeCancellation do
                              for action in plan.Actions do
                                  match action with
                                  | MirStaticPlaceCleanup(place, _)
                                  | MirIntrinsicPlaceCleanup(place, _)
                                  | MirCallablePlaceCleanup place -> yield function', point, place
                                  | _ -> () ]

            let wholeCleanups =
                ready.Functions
                |> List.exists (fun function' ->
                    function'.AwaitPlan
                    |> List.exists (fun point ->
                        point.Cancellation :: Option.toList point.InvokeCancellation
                        |> List.exists (fun plan ->
                            plan.Actions
                            |> List.exists (function
                                | MirStaticCleanup _
                                | MirIntrinsicCleanup _
                                | MirCallableCleanup _ -> true
                                | _ -> false))))

            if case = "fixture:c20-whole-local" then
                Assert.Empty cleanups
                Assert.True(wholeCleanups, "the whole-local control has no whole-local cancellation cleanup")
            else
                Assert.NotEmpty cleanups

            for function', point, place in cleanups do
                Assert.NotEmpty place.FieldPath

                let moved =
                    point.InvokeBlockId
                    |> Option.bind (fun invoke -> function'.Blocks |> List.tryFind (fun block -> block.Id = invoke))
                    |> Option.bind _.Terminator
                    |> Option.map (MirTerminator.values >> List.collect retiringTakes)
                    |> Option.defaultValue []

                Assert.Contains(place, moved)

                match
                    function'.Parameters
                    |> List.tryFindIndex (fun parameter -> parameter.LocalId = place.Root)
                with
                | None -> ()
                | Some index ->
                    let parameter = function'.Parameters[index]
                    Assert.Equal(Take, parameter.Mode)

                    let taken =
                        AccessSummary.accesses function'.AccessSummary
                        |> List.filter (fun access -> access.AccessKind = AccessTake && access.Target.Path.IsEmpty)
                        |> List.map _.Target.Root

                    Assert.True(
                        List.contains (ParameterRoot index) taken,
                        sprintf
                            "summary %A does not take parameter %d"
                            (AccessSummary.accesses function'.AccessSummary)
                            index
                    ))

    [<Theory;
      InlineData("wrong-id");
      InlineData("wrong-stage");
      InlineData("wrong-category");
      InlineData("compiler-invariant");
      InlineData("wrong-count");
      InlineData("unfolded-conflicts");
      InlineData("accepted");
      InlineData("wrong-admission");
      InlineData("accepted-admission");
      Trait("Category", "BorrowBaselineExperiment")>]
    member _.``overlap control refuses unrelated phase and diagnostic neighbors``(neighbor: string) =
        let diagnostic =
            { Id = "SEM202"
              Category = Semantic
              Stage = "borrow"
              FileId = None
              Range = None
              Message = "bounded result neighbor"
              Related =
                [ { Span = TextRange.create 0 1
                    Label = "the same borrow also conflicts here" } ]
              Fixes = []
              Notes = [] }

        // One report per borrow (DIAG-003 item 23): the control's conflicts fold into one SEM202.
        let diagnostics = [ diagnostic ]
        let admission = Error "MIR061 conflicting imported boundary relation"
        let ready = Error(UserDiagnostics diagnostics)
        Assert.True(overlapAdmissionMatches admission && overlapSessionMatches ready)

        let changedAdmission, changedReady =
            match neighbor with
            | "wrong-id" ->
                admission, Error(UserDiagnostics(diagnostics |> List.map (fun row -> { row with Id = "MIR051" })))
            | "wrong-stage" ->
                admission, Error(UserDiagnostics(diagnostics |> List.map (fun row -> { row with Stage = "lowering" })))
            | "wrong-category" ->
                admission,
                Error(UserDiagnostics(diagnostics |> List.map (fun row -> { row with Category = Invariant })))
            | "compiler-invariant" -> admission, Error(CompilerInvariantFailure "MIR051 unrelated invariant")
            | "wrong-count" -> admission, Error(UserDiagnostics(diagnostics @ diagnostics))
            | "unfolded-conflicts" ->
                admission, Error(UserDiagnostics(diagnostics |> List.map (fun row -> { row with Related = [] })))
            | "accepted" -> admission, Ok()
            | "wrong-admission" -> Error "MIR051 unrelated invariant", ready
            | "accepted-admission" -> Ok(), ready
            | _ -> failwith "unowned overlap neighbor"

        Assert.False(overlapAdmissionMatches changedAdmission && overlapSessionMatches changedReady)

    [<Theory;
      InlineData("loans-live", 0);
      InlineData("loans-live", 1);
      InlineData("loans-live", 8);
      InlineData("loans-live", 32);
      InlineData("loans-live", 64);
      InlineData("loans-sequential", 0);
      InlineData("loans-sequential", 1);
      InlineData("loans-sequential", 8);
      InlineData("loans-sequential", 32);
      InlineData("loans-sequential", 64);
      InlineData("loans-disjoint", 0);
      InlineData("loans-disjoint", 1);
      InlineData("loans-disjoint", 8);
      InlineData("loans-disjoint", 32);
      InlineData("loans-disjoint", 64);
      Trait("Category", "BorrowBaselineExperiment");
      Trait("Category", "BorrowBaselineMeasurement")>]
    member _.``measurement fixtures count materialized production loans and live width``(shape: string, count: int) =
        let root = Helpers.repositoryRoot AppContext.BaseDirectory
        let name = $"{shape}-{count}"

        let path =
            Path.Combine(root, "tests", "fixtures", "borrow-baseline-measurements", name + ".buk")

        PrimitiveParity.caseSession "borrow-measurement" path (fun session ->
            let hir = session.Hir() |> Helpers.get

            let main =
                (Hir.value hir).Bodies
                |> List.find (fun row -> row.Name = "Main")
                |> _.FunctionId

            let generic = session.MirGeneric() |> Helpers.get
            let captured = ref None

            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    captured.Value <- Some body
                    body)
                generic
            |> Helpers.get
            |> ignore

            let body = captured.Value.Value
            let builtins = Helpers.builtins body.Context

            let states =
                (Pipeline.contracts generic).Functions
                |> Map.map (fun _ row ->
                    { RelationState = row.RelationState
                      AccessState = row.AccessState }
                    : MirContractStates)

            let _, problem, solved =
                productionRelationInputs builtins states body
                |> List.find (fun (id, _, _) -> id = main)

            Assert.True(problem.IsNone, "loan workload had a producer prerequisite failure")
            let input, scheduled, solution = solved.Value

            let width =
                solution.LoanStates.Value.LiveLoans
                |> List.countBy snd
                |> List.map snd
                |> List.fold max 0

            let sourceRoots = input.Loans |> List.map _.Place.Root |> Set.ofList |> Set.count

            let directory =
                Path.Combine(root, ".buk", "borrow-baseline-measurements", "workload-facts")

            Directory.CreateDirectory directory |> ignore

            let sourceHash =
                System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes path)
                |> Convert.ToHexString
                |> _.ToLowerInvariant()

            let counts =
                {| name = name
                   sourceSha256 = sourceHash
                   phase = "SemanticGeneric"
                   requestedViews = count
                   points = input.Points.Length
                   loans = input.Loans.Length
                   accesses = input.Accesses.Length
                   edges = input.Edges.Length
                   loanUses = input.LoanUses.Length
                   loanKills = input.LoanKills.Length
                   carriers = input.LoanCarriers.Length
                   sameAuthority = input.SameAuthorityLoans.Length
                   disjointLoans = input.DisjointLoans.Length
                   sourceRoots = sourceRoots
                   maximumLiveLoans = width
                   scheduled = scheduled
                   conflicts = solution.Errors.Length
                   worklistOperations = solution.Telemetry.WorklistOperations |}

            File.WriteAllText(
                Path.Combine(directory, name + ".json"),
                System.Text.Json.JsonSerializer.Serialize counts
            )

            File.WriteAllText(Path.Combine(directory, name + ".txt"), relationEvidence input solution)
            Assert.Empty solution.Errors
            Assert.Equal(count > 0, scheduled)
            Assert.Equal(count, input.Loans.Length)

            Assert.Equal(
                (if shape = "loans-disjoint" then count
                 elif count > 0 then 1
                 else 0),
                sourceRoots
            )

            Assert.Equal((if shape = "loans-sequential" then min count 1 else count), width)
            session.Mir() |> Helpers.get |> ignore)

    [<Fact; Trait("Category", "BorrowBaselineExperiment"); Trait("Category", "BorrowBaselineMeasurement")>]
    member _.``measurement loan fixture rejects a write while its borrowed result is live``() =
        let root = Helpers.repositoryRoot AppContext.BaseDirectory

        let path =
            Path.Combine(root, "tests", "fixtures", "borrow-baseline-measurements", "loans-live-1-write.buk")

        PrimitiveParity.caseSession "borrow-measurement-negative" path (fun session ->
            match session.Mir() with
            | Error(Helpers.Diagnosed diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
            | other -> failwithf "expected the live-loan SEM202 control, got %A" other)

// Classification is written only after inspecting retained facts and admission.
// Absence of an unsafe witness is never asserted as production unreachability.
