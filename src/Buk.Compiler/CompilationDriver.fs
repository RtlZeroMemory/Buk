// What this file is:
// CompilationDriver is the compiler's shared admitted MIR phase spine.
// What it does:
// Demands generic, instantiated, specialized, primitive and codegen-ready products from verified HIR.
// Why and how:
// Every host uses these same transitions and failure presentation. Retained sessions demand typed
// queries; physical compilation keeps request-local lazy phase products inside its existing query
// envelope, preserving query capacity and preparation-error precedence during driver consolidation.
// Deterministic source rejections are fingerprinted inner query products; cancellation, capacity
// and compiler failures remain outer failures and never acquire successful cache entries.
// Each transition runs under the request's verification policy (decision VC1); the rejections a
// Shadow transition records are rendered through this driver's failure presentation and reported
// by VerificationShadow (a ShadowAssert finding is an outer failure, never cached).
namespace Buk.Compiler

open System
open System.Threading
open Buk.Base
open Buk.Mir
open Buk.Semantics

type internal CompilationPhaseScope =
    | RetainedPhases of QueryExecutor * CancellationToken * string
    | PhysicalPhases of QueryExecutor * string

type internal CompilationDriver
    (
        scope: CompilationPhaseScope,
        builtins: BuiltinTypes,
        checkWork: unit -> unit,
        verification: DriverVerification,
        failure: MirBody<SemanticGenericState> -> MirRejection -> CompilerFailure,
        hir: unit -> Result<VerifiedHir, CompilerFailure>,
        ?previousMir: MirReuseFacts
    ) =

    let demand kind phase compute fingerprint =
        match scope with
        | RetainedPhases(queries, cancellation, suffix) ->
            fun () ->
                queries.Evaluate(
                    QueryKey.create (kind + suffix),
                    cancellation,
                    (fun () ->
                        match compute () with
                        | Ok value -> Ok(Ok value)
                        | Error(UserDiagnostics diagnostics) -> Ok(Error diagnostics)
                        | Error failure -> Error failure),
                    (function
                    | Ok value -> ContentHash.ofString ("ok|" + ContentHash.value (fingerprint value))
                    | Error diagnostics ->
                        diagnostics
                        |> Diagnostics.order
                        |> List.map Diagnostics.render
                        |> String.concat "\n"
                        |> fun text -> ContentHash.ofString ("error|" + text))
                )
                |> CompilerFailure.ofQueryResult
                |> Result.bind (Result.mapError UserDiagnostics)
        | PhysicalPhases(queries, prefix) ->
            // These products live only for this physical request. Repeated dependencies in the
            // spine demand the same admitted value rather than rerunning a phase or charging it twice.
            let product = lazy (queries.Measure(prefix + phase, compute))
            fun () -> product.Value

    let generic =
        let lower =
            match scope with
            | RetainedPhases _ -> Pipeline.lowerWithReuseWithWork checkWork previousMir builtins
            | PhysicalPhases _ -> Pipeline.lowerWithWork checkWork builtins

        demand "MirGeneric" "mir-lower" (fun () -> hir () |> Result.map lower) Pipeline.fingerprint

    // Whether a Shadow transition of this chain recorded a rejection, and the first one's
    // failure in phase order (PERF-VERIFY-001 T3.1).
    let mutable shadowed: CompilerFailure option = None

    // Runs one transition: a transform failure after a recorded rejection is recorded as its
    // own case (T3.1 KILL); the rejections a Shadow transition recorded are reported.
    let transition phase generic step (rejections: 'Body -> (string * MirRejection) list) =
        let transformFailure (problem: string) =
            if shadowed.IsSome then
                VerificationShadow.report
                    verification
                    [ VerificationShadow.transformFailure verification phase problem ]
                |> ignore

        let result =
            try
                step ()
            with
            | :? OperationCanceledException -> reraise ()
            | error ->
                transformFailure error.Message
                reraise ()

        match result with
        | Error rejection ->
            let rendered = failure generic rejection

            match rendered with
            | UserDiagnostics _ -> ()
            | _ -> transformFailure (MirRejection.message rejection)

            Error rendered
        | Ok(body: 'Body) ->
            rejections body
            |> List.collect (fun (check, rejection) ->
                let rendered = failure generic rejection

                if shadowed.IsNone then
                    shadowed <- Some rendered

                VerificationShadow.records verification check rejection rendered)
            |> VerificationShadow.report verification
            |> Result.map (fun () -> body)

    let observeReuse stage counts value =
        let queries =
            match scope with
            | RetainedPhases(queries, _, _)
            | PhysicalPhases(queries, _) -> queries

        for name, amount in counts value do
            queries.Count(stage + "-" + name, amount)

        value

    let instantiated =
        demand
            "InstantiateMir"
            "mir-instantiate"
            (fun () ->
                generic ()
                |> Result.bind (fun body ->
                    transition
                        "Instantiated"
                        body
                        (fun () -> Pipeline.instantiateWithWork verification.Policy checkWork body)
                        Pipeline.shadowRejections)
                |> Result.map (observeReuse "instantiated" Pipeline.reuseCounts))
            Pipeline.fingerprint

    let specialized =
        demand
            "SpecializeMir"
            "mir-specialize"
            (fun () ->
                generic ()
                |> Result.bind (fun body ->
                    instantiated ()
                    |> Result.bind (fun instantiated ->
                        transition
                            "Specialized"
                            body
                            (fun () -> Pipeline.specializeWithWork verification.Policy checkWork instantiated)
                            Pipeline.shadowRejections))
                |> Result.map (observeReuse "specialized" Pipeline.reuseCounts))
            Pipeline.fingerprint

    let primitive =
        demand
            "PrimitiveMir"
            "mir-primitive"
            (fun () ->
                generic ()
                |> Result.bind (fun body ->
                    specialized ()
                    |> Result.bind (fun specialized ->
                        transition
                            "Primitive"
                            body
                            (fun () -> Pipeline.primitiveWithWork verification.Policy checkWork specialized)
                            Pipeline.shadowRejections)
                    |> Result.map (observeReuse "primitive" Pipeline.reuseCounts)))
            Pipeline.fingerprint

    let ready =
        demand
            "CodegenReadyMir"
            "mir-codegen-ready"
            (fun () ->
                generic ()
                |> Result.bind (fun body ->
                    primitive ()
                    |> Result.bind (fun primitive ->
                        transition
                            "CodegenReady"
                            body
                            (fun () -> Pipeline.codegenReadyWithWork verification.Policy checkWork primitive)
                            Pipeline.verifiedShadowRejections)
                    |> Result.map (observeReuse "codegen-ready" Pipeline.verifiedReuseCounts)))
            Pipeline.verifiedFingerprint

    // Until Production skips the later checks (PERF-VERIFY-001 T3.5), a Shadow compilation reports
    // the outcome Production reports: its first recorded rejection, after the whole chain ran so
    // that every later check that rejects is recorded.
    let ordinary result =
        match result with
        | Ok _ when shadowed.IsSome ->
            (try
                ready () |> ignore
             with
             | :? OperationCanceledException -> reraise ()
             | _ -> ())

            Error shadowed.Value
        | result -> result

    member _.Generic() = generic ()
    member _.Instantiated() = instantiated () |> ordinary
    member _.Specialized() = specialized () |> ordinary
    member _.Primitive() = primitive () |> ordinary
    member _.Mir() = ready () |> ordinary

    // Snapshot only completed current query backing, including its cancellation and
    // capacity fence. Release/invalidation remove eligibility; observing it never
    // forces a phase or retains this driver/executor in the candidate session.
    member _.ReuseFacts() =
        match scope with
        | PhysicalPhases _ -> None
        | RetainedPhases(queries, _, suffix) ->
            let peek name (facts: 'T -> MirReuseFacts option) =
                queries.TryPeekCompleted<Result<'T, Diagnostic list>>(QueryKey.create (name + suffix))
                |> Option.bind Result.toOption
                |> Option.bind facts

            [ (fun () -> peek "CodegenReadyMir" Pipeline.verifiedReuseFacts)
              (fun () -> peek "PrimitiveMir" (fun (body: MirBody<PrimitiveState>) -> Pipeline.reuseFacts body))
              (fun () -> peek "SpecializeMir" (fun (body: MirBody<SpecializedState>) -> Pipeline.reuseFacts body))
              (fun () -> peek "InstantiateMir" (fun (body: MirBody<InstantiatedState>) -> Pipeline.reuseFacts body)) ]
            |> List.tryPick (fun read -> read ())
