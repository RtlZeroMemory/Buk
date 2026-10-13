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
    // Read the existing stages and the sole input owner. No raw mutation is admitted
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
                let collection =
                    MirBorrow.collectBoundaryLoans
                        program
                        (BorrowModel.functionLookup (fun _ _ -> ()) program.Functions)
                        (BorrowModel.functionLookup (fun _ _ -> ()) program.Functions)
                        canonical
                        mutableLocals
                        function'

                BorrowForwarding.forwardLoans
                    collection.Origins
                    collection.Recovery
                    collection.Loans
                    program.ClosureCaptures
                    program.ViewTypes
                    collection.RepeatedAllocations
                    collection.Entries
                    collection.Retentions
                    collection.InvokedEnvironments

                BorrowExports.verifyBoundaryExports
                    program.RelationCatalog
                    (Map.tryFind function'.FunctionId program.ContractStates
                     |> Option.map _.RelationState)
                    (program.Templates.Contains function'.FunctionId)
                    collection.Origins
                    collection.Recovery
                    collection.Loans
                    collection.Entries
                    collection.Retentions

                let accessFacts: BorrowModel.BorrowAccessFacts =
                    { AffineFacts = collection.AffineFacts
                      Edges = collection.Edges
                      Crossing = program.Crossing
                      StableOwners = program.StableOwners
                      OwnerPaths = collection.OwnerPaths
                      RepeatedAllocations = collection.RepeatedAllocations }

                if collection.RecoveryProblem.Problem.IsSome then
                    [ function'.FunctionId, collection.RecoveryProblem.Problem, None ]
                else
                    let generated =
                        BorrowAccesses.generateAccesses
                            collection.Origins
                            collection.Recovery
                            collection.Loans
                            accessFacts
                            collection.Entries

                    let input =
                        BorrowSolve.relationInput collection.Recovery collection.Loans accessFacts generated

                    let scheduled =
                        collection.RecoveryProblem.Problem.IsNone
                        && (not input.Loans.IsEmpty
                            || not input.ChangeReservations.IsEmpty
                            || not input.CrossingDemands.IsEmpty
                            || not input.SuspensionDemands.IsEmpty)

                    [ function'.FunctionId,
                      collection.RecoveryProblem.Problem,
                      Some(input, scheduled, Relations.solve input) ])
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
              rows "DisjointPlaces" input.DisjointPlaces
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
              rows "Backings" input.Backings
              rows "PlaceBackings" input.PlaceBackings
              rows "Invalidations" input.Invalidations
              rows "RegionChildren" input.RegionChildren
              rows "Marks" input.Marks
              rows "BackingsAfterMarks" input.BackingsAfterMarks
              rows "Rewinds" input.Rewinds
              rows "SyntheticPoints" input.SyntheticPoints
              rows "LiveLoans" solution.LoanStates.Value.LiveLoans
              rows "ReservedChanges" solution.LoanStates.Value.ReservedChanges
              rows "ActiveChanges" solution.LoanStates.Value.ActiveChanges
              rows "ConflictWitnesses" solution.ConflictWitnesses
              rows "Errors" solution.Errors
              "Telemetry\n" + printed "Telemetry" solution.Telemetry ]

        Assert.Equal(33, fields.Length)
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
                Assert.True(Result.isError ready, "the direct overlapping-token control was accepted")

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
            | Error(UserDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
            | other -> failwithf "expected the live-loan SEM202 control, got %A" other)

// Classification is written only after inspecting retained facts and admission.
// Absence of an unsafe witness is never asserted as production unreachability.
