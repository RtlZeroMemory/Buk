// What this file is:
// VerificationShadow, what a compilation driver does with the verification policy (decisions VC1,
// CORPUS1; PERF-VERIFY-001 T3.1).
// What it does:
// Carries the request's policy to the driver with the build's case (its root package directory)
// and turns the rejections a Shadow transition recorded into records {case, phase, rule, id,
// file, offset}: one per rendered diagnostic, located as the program's ordinary failure would
// be. ShadowRecord appends them as JSON lines to `shadow-<pid>.jsonl` in the request's
// BUK_VERIFY_SHADOW_DIR; ShadowAssert fails the request with every record.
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
open Microsoft.FSharp.Reflection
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

/// The verification policy of one compilation driver.
[<NoComparison; NoEquality>]
type internal DriverVerification =
    {
        Policy: VerificationPolicy
        /// The build's root package directory, the case of its records.
        Case: string
        /// The member path of a file the driver's diagnostics index.
        FileName: SourceFileId -> string
        /// Where ShadowRecord appends records (required for it).
        Directory: string option
    }

[<RequireQualifiedAccess>]
module internal VerificationShadow =
    /// The driver verification of a request compiling `sources` for the build rooted at `case`;
    /// an unknown BUK_VERIFY, or `shadow` without BUK_VERIFY_SHADOW_DIR, refuses the request.
    let ofRequest request (case: string) (sources: PackageSources) =
        BuildRequest.verification request
        |> Result.bind (fun policy ->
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
                      Directory = directory })
        |> Result.mapError InfrastructureFailure

    let private ruleName (rule: MirSourceRule) =
        let case, _ = FSharpValue.GetUnionFields(rule, typeof<MirSourceRule>)
        case.Name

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
    /// named; under ShadowAssert the request fails with every record, in canonical order.
    let report verification (records: ShadowRecord list) =
        if records.IsEmpty then
            Ok()
        else
            verification.Directory
            |> Option.iter (fun directory -> append directory records)

            match verification.Policy with
            | Shadow ShadowAssert ->
                records
                |> List.sort
                |> List.map line
                |> String.concat "\n"
                |> fun text -> Error(CompilerInvariantFailure("shadow-assert: " + text))
            | Shadow ShadowRecord
            | Production
            | Paranoid -> Ok()
