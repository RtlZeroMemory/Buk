// What this file is:
// SemanticServices adapts compiler diagnostics and canonical fixes to service records.
// What it does:
// Copies source ranges, diagnostic evidence and authenticated fix fields into the versioned DTOs.
// Why and how:
// This projection preserves the existing source-coordinate convention and supplied fingerprint;
// it does not infer a repair or authenticate the source itself.
namespace Buk.Compiler

open Buk.Base
open Buk.Semantics
open Buk.SourceSyntax

module internal SemanticServices =
    let semanticRange (range: TextRange) : SemanticRangeV1 =
        { Start = range.Start
          Length = range.Length }

    let semanticDiagnostic (diagnostic: Diagnostic) : SemanticDiagnosticV1 =
        { Id = diagnostic.Id
          File = None
          Severity = Diagnostics.severity diagnostic
          Category = $"{diagnostic.Category}"
          Stage = diagnostic.Stage
          Range = diagnostic.Range |> Option.map semanticRange
          Message = diagnostic.Message
          Related =
            diagnostic.Related
            |> List.map (fun related ->
                { Start = related.Span.Start
                  Length = related.Span.Length
                  Label = related.Label })
          Notes = diagnostic.Notes }

    /// A diagnostic already localized to a member file of `sources`, naming that file.
    let semanticDiagnosticIn (sources: PackageSources) (diagnostic: Diagnostic) =
        { semanticDiagnostic diagnostic with
            File =
                diagnostic.FileId
                |> Option.bind (fun fileId -> PackageSources.tryMemberByFileId fileId sources)
                |> Option.map _.RelativePath }

    /// Moves a package-space fix to its member file: local range, the file's relative path and
    /// that file's own content fingerprint. A fix that crosses members is dropped.
    let localizeFix (sources: PackageSources) (fix: SemanticFixV1) =
        PackageSources.localize (TextRange.create fix.Range.Start fix.Range.Length) sources
        |> Option.map (fun (member', local) ->
            { fix with
                File = Some member'.RelativePath
                SourceFingerprint = ContentHash.value (Text.hash member'.Source)
                Range =
                    { Start = local.Start
                      Length = local.Length } })

    /// The fixes a localized diagnostic carries (its stage proved them), each naming the
    /// diagnostic's member file and that file's own fingerprint, like a localized fix.
    let rec diagnosticFixesIn (sources: PackageSources) (diagnostic: Diagnostic) =
        diagnostic.FileId
        |> Option.bind (fun fileId -> PackageSources.tryMemberByFileId fileId sources)
        |> Option.map (fun member' ->
            diagnostic.Fixes
            |> List.map (fun candidate ->
                { semanticFix (ContentHash.value (Text.hash member'.Source)) candidate with
                    File = Some member'.RelativePath }))
        |> Option.defaultValue []

    and semanticFix fingerprint (candidate: CanonicalFixCandidate) : SemanticFixV1 =
        { Id = candidate.Id
          Applicability = FixApplicability.text candidate.Applicability
          File = None
          SourceFingerprint = fingerprint
          Range = semanticRange candidate.Range
          Replacement = candidate.Replacement
          Message = candidate.Message
          Facts = candidate.Facts }
