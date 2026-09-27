// What this file is:
// HirSourceDiagnostics presents HIR admission rejections as compiler failures.
// What it does:
// Renders a function coerced to a callable type whose access ceiling it does not refine
// (SEM359) as a located user diagnostic; every other rejection is a compiler invariant
// failure.
// Why and how:
// Body relations are inferred during HIR admission, so HIR classifies the rejection
// (HirRejection) and this module only presents it, as MirSourceDiagnostics does for MIR.
namespace Buk.Compiler

open Buk.Base
open Buk.Semantics
open Buk.SourceSyntax

module internal HirSourceDiagnostics =
    /// The located user diagnostic of a source-level rejection of the package whose
    /// source is `source`, or the invariant message of any other rejection.
    let failure (source: SourceText) rejection : Result<Diagnostic, string> =
        match rejection with
        | CallableRelationMismatch origin ->
            Ok
                { Id = "SEM359"
                  Category = Semantic
                  Stage = "relations"
                  FileId = Some(Text.fileId source)
                  Range = Some origin
                  Message =
                    "the function's result relation does not refine the callable type's: it borrows from a source the type does not list, or with stronger authority"
                  Related = []
                  Notes = [] }
        | HirInvariant message -> Error message
