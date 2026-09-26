// What this file is:
// HirSourceDiagnostics presents HIR admission rejections as compiler failures.
// What it does:
// Renders a conformance member whose boundary relations do not refine its interface
// slot's (SEM356), a return outside its function's stated relation (SEM358) and a
// function coerced to a callable type it does not refine (SEM359) as located user
// diagnostics; every other rejection is a compiler invariant failure.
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
        | ConformanceRelationMismatch(origin, name) ->
            Ok
                { Id = "SEM356"
                  Category = Semantic
                  Stage = "relations"
                  FileId = Some(Text.fileId source)
                  Range = Some origin
                  Message =
                    $"conformance member '{name}' does not refine the relations of its interface method; state a result relation that the method's facts allow"
                  Related = []
                  Notes = [] }
        | PinnedRelationMismatch origin ->
            Ok
                { Id = "SEM358"
                  Category = Semantic
                  Stage = "relations"
                  FileId = Some(Text.fileId source)
                  Range = Some origin
                  Message =
                    "this return borrows from a source outside the function's stated result relation; return from a listed source or list this one"
                  Related = []
                  Notes = [] }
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
