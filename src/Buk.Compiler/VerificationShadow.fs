// What this file is:
// VerificationShadow, what a compilation driver does with the verification policy (decisions VC1,
// CORPUS1; PERF-VERIFY-001 T3.1).
// What it does:
// Carries the request's policy to the driver with the build's case (its root package directory),
// selects HIR's contract check for the policy (R11), and turns the rejections a Shadow transition
// recorded (one per rendered diagnostic, located as the program's ordinary failure would be) and
// the HIR contract differences a Shadow admission returned into records {case, phase, rule, id,
// file, offset}. ShadowRecord appends them as JSON lines to `shadow-<pid>.jsonl` in the request's
// BUK_VERIFY_SHADOW_DIR; ShadowAssert fails the request with every record. Owns the driver's
// transition step, so the record, assert and transform-failure paths are one testable function.
// Why and how:
// A rejection that only a check Production skips produces is the evidence VC1 needs (Shadow
// record) and the failure CORPUS1 requires in S3 (Shadow assert). The records are rendered
// through the driver's own failure presentation, so their IDs and locations are those the
// program would report. One lock per process serializes the appends; the harness merges the
// files of every process (`buk.ps1 test -VerifyShadow`).
namespace Buk.Compiler

open System
open System.IO
open System.Text.Json.Nodes
open System.Text.RegularExpressions
open Buk.Base
open Buk.Mir
open Buk.Semantics
open Buk.SourceSyntax

/// One rejection that only a check Production skips produced, as one rendered diagnostic.
type internal ShadowRecord =
    { Case: string
      Phase: string
      Rule: string
      Id: string
      File: string
      Offset: int }

/// How many shadow records one request's compilations wrote: a library product whose compilation
/// recorded any is neither memoized nor stored, so a later Shadow request writes its records again.
[<Sealed>]
type internal ShadowFindingCount() =
    let mutable count = 0

    member _.Add(records: int) =
        Threading.Interlocked.Add(&count, records) |> ignore

    member _.Value = Threading.Volatile.Read(&count)

/// The verification policy of one compilation driver.
[<NoComparison; NoEquality>]
type internal DriverVerification =
    {
        Policy: VerificationPolicy
        /// The build's root package directory, the case of its records.
        Case: string
        /// The member path of a file the driver's diagnostics index.
        FileName: SourceFileId -> string
        /// The member path and local offset of a package-space offset (HIR contract origins).
        Locate: int -> string * int
        /// Where ShadowRecord appends records (required for it).
        Directory: string option
        /// The request's count of the records its drivers wrote.
        Findings: ShadowFindingCount
    }

[<RequireQualifiedAccess>]
module internal VerificationShadow =
    /// The driver verification of a request whose parsed policy is `policy`, compiling `sources`
    /// for the build rooted at `case`; `shadow` without BUK_VERIFY_SHADOW_DIR is the request's
    /// error.
    let create policy findings request (case: string) (sources: PackageSources) =
        let directory = BuildRequest.shadowDirectory request

        match policy, directory with
        | Shadow ShadowRecord, None -> Error "BUK_VERIFY=shadow requires BUK_VERIFY_SHADOW_DIR"
        | _ ->
            Ok
                { Policy = policy
                  Case = case
                  FileName =
                    fun fileId ->
                        PackageSources.tryMemberByFileId fileId sources
                        |> Option.map _.RelativePath
                        |> Option.defaultWith (fun () -> $"file#{SourceFileId.value fileId}")
                  Locate =
                    fun offset ->
                        PackageSources.localize (TextRange.create offset 0) sources
                        |> Option.map (fun (member', local) -> member'.RelativePath, local.Start)
                        |> Option.defaultValue ("", offset)
                  Directory = directory
                  Findings = findings }

    /// The driver verification of a request that compiles no package sources (an interface-only
    /// projection of a bound module): its records name no case and locate offsets in package space.
    let forBoundModule policy request =
        match policy, BuildRequest.shadowDirectory request with
        | Shadow ShadowRecord, None -> Error "BUK_VERIFY=shadow requires BUK_VERIFY_SHADOW_DIR"
        | _, directory ->
            Ok
                { Policy = policy
                  Case = ""
                  FileName = fun fileId -> $"file#{SourceFileId.value fileId}"
                  Locate = fun offset -> "", offset
                  Directory = directory
                  Findings = ShadowFindingCount() }

    /// How HIR admits call contracts under a policy (rulings R11, R30): Production checks the
    /// published claims; Paranoid also re-solves and fails on a difference (HIR088); Shadow
    /// re-solves and returns the differences as data, which `reportHir` turns into records.
    let hirContractCheck =
        function
        | Production -> HirContractCheck.PublishedClaims
        | Paranoid -> HirContractCheck.ResolvedComparison
        | Shadow _ -> HirContractCheck.ResolvedReport

    /// The stable name of a source rule in records (exhaustive: a new rule names itself here).
    let private ruleName =
        function
        | UnwitnessedBorrowConflict -> "UnwitnessedBorrowConflict"
        | UnprovenCrossingRequirement _ -> "UnprovenCrossingRequirement"
        | BorrowedResultEscape _ -> "BorrowedResultEscape"
        | AllocationBackingEscape _ -> "AllocationBackingEscape"
        | ScratchRegionExitHolder -> "ScratchRegionExitHolder"
        | FrameEnvironmentEscape -> "FrameEnvironmentEscape"
        | BorrowedTemporaryResult -> "BorrowedTemporaryResult"
        | FallibleTakeOwnerEscape -> "FallibleTakeOwnerEscape"
        | UninferredBoundaryEvent -> "UninferredBoundaryEvent"
        | ArgumentBorrowConflict _ -> "ArgumentBorrowConflict"
        | SharedTokenWrite _ -> "SharedTokenWrite"
        | ReturnOutsideStatedRelation _ -> "ReturnOutsideStatedRelation"
        | FailOutsideStatedRelation _ -> "FailOutsideStatedRelation"
        | IrreducibleResultRelation _ -> "IrreducibleResultRelation"
        | ConformanceRelationNotRefined _ -> "ConformanceRelationNotRefined"
        | CallableRelationNotRefined _ -> "CallableRelationNotRefined"
        | AccessOutsideStatedSummary -> "AccessOutsideStatedSummary"
        | RawReconstructionUnproven _ -> "RawReconstructionUnproven"

    let private rule =
        function
        | SourceViolation violation when not violation.Borrows.IsEmpty -> "borrow"
        | SourceViolation violation when not violation.Suspensions.IsEmpty -> "suspension"
        | SourceViolation violation ->
            match violation.Rules with
            | first :: _ -> "rule:" + ruleName first.Rule
            | [] -> "source"
        | InvariantViolation _ -> "invariant"

    let private problemId (problem: string) =
        let matched = Regex.Match(problem, "^[A-Z]+[0-9]+")
        if matched.Success then matched.Value else "ICE"

    let private file verification (diagnostic: Diagnostic) =
        diagnostic.FileId |> Option.map verification.FileName |> Option.defaultValue ""

    /// The records of one rejection a Shadow transition recorded at `phase`, rendered as `failure`.
    let records verification (phase: string) rejection (failure: CompilerFailure) =
        let record id file offset =
            { Case = verification.Case
              Phase = phase
              Rule = rule rejection
              Id = id
              File = file
              Offset = offset }

        match failure with
        | UserDiagnostics diagnostics
        | PackageDiagnostics(_, diagnostics) ->
            diagnostics
            |> List.map (fun diagnostic ->
                record
                    diagnostic.Id
                    (file verification diagnostic)
                    (diagnostic.Range |> Option.map _.Start |> Option.defaultValue -1))
        | CompilerInvariantFailure problem
        | InfrastructureFailure problem -> [ record (problemId problem) "" -1 ]
        | CompilationCancelled -> [ record "cancelled" "" -1 ]
        | CompilationCapacity _ -> [ record "capacity" "" -1 ]

    /// The record of a transform that failed on an input only a skipped check rejected (T3.1 KILL).
    let transformFailure verification (phase: string) (problem: string) =
        { Case = verification.Case
          Phase = phase
          Rule = "transform-failure"
          Id = problemId problem
          File = ""
          Offset = -1 }

    let private line (record: ShadowRecord) =
        let value = JsonObject()
        value["case"] <- JsonValue.Create record.Case
        value["phase"] <- JsonValue.Create record.Phase
        value["rule"] <- JsonValue.Create record.Rule
        value["id"] <- JsonValue.Create record.Id
        value["file"] <- JsonValue.Create record.File
        value["offset"] <- JsonValue.Create record.Offset
        value.ToJsonString()

    let private appendLock = obj ()

    /// Appends records to this process's file in `directory`.
    let append directory (records: ShadowRecord list) =
        if not records.IsEmpty then
            lock appendLock (fun () ->
                Directory.CreateDirectory directory |> ignore

                File.AppendAllLines(
                    Path.Combine(directory, $"shadow-{Environment.ProcessId}.jsonl"),
                    records |> List.map line
                ))

    /// Handles the records of one phase under the driver's policy: appended when a directory is
    /// named; under ShadowAssert the request fails with every record, in canonical order (the
    /// failure's text).
    let private reportText verification (records: ShadowRecord list) =
        if records.IsEmpty then
            Ok()
        else
            verification.Findings.Add records.Length

            verification.Directory
            |> Option.iter (fun directory -> append directory records)

            match verification.Policy with
            | Shadow ShadowAssert ->
                records
                |> List.sort
                |> List.map line
                |> String.concat "\n"
                |> fun text -> Error("shadow-assert: " + text)
            | Shadow ShadowRecord
            | Production
            | Paranoid -> Ok()

    /// As `reportText`, failing the request as a compiler invariant failure (ruling R26 Q3).
    let report verification records =
        reportText verification records |> Result.mapError CompilerInvariantFailure

    /// The record of one HIR call contract whose published claim differs from its re-solved
    /// summary (a Shadow admission's data, canonical order kept): phase `HIR`, rule
    /// `contract:<contract>`, ID HIR088, located at the function's origin.
    let private hirRecord verification (difference: HirContractDifference) =
        let file, offset =
            difference.Origin
            |> Option.map (fun range -> verification.Locate range.Start)
            |> Option.defaultValue ("", -1)

        { Case = verification.Case
          Phase = "HIR"
          Rule = "contract:" + difference.Contract
          Id = "HIR088"
          File = file
          Offset = offset }

    /// Reports the contract differences a HIR admission returned and returns HIR's own outcome; the
    /// outer error is a ShadowAssert failure's text, which each caller fails as an invariant. The
    /// list is empty in Production. Under Paranoid (ResolvedComparison) a difference fails the
    /// admission with HIR088 and is also returned, so a `contract:` record is written when a shadow
    /// directory is set; the request fails with HIR088 either way.
    let reportHir verification (admission: HirAdmission) =
        admission.ContractDifferences
        |> List.map (hirRecord verification)
        |> reportText verification
        |> Result.map (fun () -> admission.Result)

    /// One driver transition under the policy: `step` produces the next phase's body, `rejections`
    /// reads the rejections a Shadow transition recorded on it, rendered by `render` and reported.
    /// `shadowed` is the chain's flag that an earlier transition recorded one; after it, a transform
    /// that fails (an exception other than cancellation or work capacity, or a non-user rejection)
    /// is recorded as its own `transform-failure` case and the failure propagates (T3.1 KILL).
    let transition
        verification
        (shadowed: bool ref)
        (render: MirRejection -> CompilerFailure)
        (phase: string)
        (step: unit -> Result<'Body, MirRejection>)
        (rejections: 'Body -> (string * MirRejection) list)
        =
        let recordTransformFailure (problem: string) =
            if shadowed.Value then
                report verification [ transformFailure verification phase problem ] |> ignore

        let result =
            try
                step ()
            with
            | :? OperationCanceledException -> reraise ()
            | error when QueryWork.isCapacityExceeded error -> reraise ()
            | error ->
                recordTransformFailure error.Message
                reraise ()

        match result with
        | Error rejection ->
            let rendered = render rejection

            // A user rejection renders as diagnostics in either shape: a localized route's
            // diagnostics carry their package's sources (DIAG-003 item 3).
            match rendered with
            | UserDiagnostics _
            | PackageDiagnostics _ -> ()
            | _ -> recordTransformFailure (MirRejection.message rejection)

            Error rendered
        | Ok body ->
            rejections body
            |> List.collect (fun (check, rejection) ->
                shadowed.Value <- true
                records verification check rejection (render rejection))
            |> report verification
            |> Result.map (fun () -> body)
