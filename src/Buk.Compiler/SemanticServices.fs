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

module internal SemanticServices =
    let semanticRange (range: TextRange) : SemanticRangeV1 =
        { Start = range.Start
          Length = range.Length }

    let semanticDiagnostic (diagnostic: Diagnostic) : SemanticDiagnosticV1 =
        { Id = diagnostic.Id
          Severity = "error"
          Category = $"{diagnostic.Category}"
          Stage = diagnostic.Stage
          Range = diagnostic.Range |> Option.map semanticRange
          Message = diagnostic.Message
          Related = diagnostic.Related |> List.map (_.Span >> semanticRange)
          Notes = diagnostic.Notes }

    let semanticFix fingerprint (candidate: CanonicalFixCandidate) : SemanticFixV1 =
        { Id = candidate.Id
          Applicability = "machine-applicable"
          SourceFingerprint = fingerprint
          Range = semanticRange candidate.Range
          Replacement = candidate.Replacement
          Message = candidate.Message
          Facts = candidate.Facts }
