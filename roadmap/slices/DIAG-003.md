# DIAG-003: semantics after syntax errors, `bukc explain <code>` and review residuals

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (binder recovery, projection attribution) |
| Depends on | DIAG-002 (MIR rejection classification, labelled related spans, no internal identities) |
| Unblocks | TRY-MARKER-001 fix-its, LSP, faster agent iteration |
| Decisions | P2, D11 |
| Profile | stdlib-core |
| Status | queued |

## Goal

Split from DIAG-002 under W4. A file with a syntax error still gets its
unrelated semantic errors, every common code has a curated explanation, and the
residuals deferred by the 2026-09-24 reviews are closed at their owners.

## Scope

1. **Semantics after syntax errors.** A syntax error currently aborts all
   semantic analysis (the `tree.Diagnostics` check at the start of
   `bindModuleCore` in `src/Buk.Semantics/Binding/Binding.fs`). Bind the
   declarations that parsed cleanly and suppress diagnostics that depend on
   broken regions.
2. **Explanations.** `bukc explain <code>` (for example `bukc explain SEM117`)
   prints a curated explanation with an example and fix. Start with the top 30
   codes by frequency in the test suite, and include SEM202 and SEM349 from
   DIAG-002. `explain` already takes subjects (`ownership`, `borrow`, …); a code
   argument must not be ambiguous with a subject.
3. **Carry the root diagnostic source in the failure** (deferred from the
   2026-09-24 review). Root failures still return `UserDiagnostics`; the CLI
   re-reads the root source (`CompilationHost.rootDiagnosticSource`,
   `Service.rootDiagnosticSource`) to render it. Produce
   `PackageDiagnostics(rootSource, …)` where root diagnostics are created
   (`CompilerSession` bind/MIR queries, `MirSourceDiagnostics.failure`, the root
   compile in `NativeBuild`, root import checks), keep `UserDiagnostics` only
   for file-less diagnostics, delete the re-read helpers, and update the test
   match sites (including `CorpusTests`).
4. **SVC011 repair equivalence** (`SemanticOperations`) still compares the
   lossy `Hir.dump`. Add a range-insensitive structural HIR fingerprint and use
   it there.
5. **Builtin qualifiers versus generic parameters.** A generic parameter named
   `C` with an associated type `Size` still lets `C.Size.From(x)` resolve to the
   builtin conversion in expression position. Qualifier resolution must check
   generic parameters as well as locals and constants (decision D11).
6. **PRJ032 attribution residuals** (deferred from the 2026-09-24 review).
   `FfiBindgen.explainMissingAuthority` still emits PRJ032 when no binder
   diagnostic was replaced (for example an ungranted canonical owner with only a
   syntax error), and for a package whose only request is owned canonical
   identities it replaces a genuine located binder error (such as SEM022) with an
   unlocated note. Emit PRJ032 only when the replaced set is non-empty, and keep
   located binder diagnostics beside PRJ032 for canonical-ownership-only requests.
   Regressions: both shapes.
7. **Service related-span labels.** DIAG-002 added a label to every related span
   (`RelatedSpan`) and to the CLI JSON; the semantic service DTO
   (`SemanticDiagnosticV1.Related`) still carries bare ranges. Carry the label
   through the service schema.

## Acceptance

- A file with one syntax error still reports an unrelated type error elsewhere.
- `bukc explain` prints entries for the covered codes.
- Root diagnostics render without re-reading the root source.
- The D11 and PRJ032 regressions pass in both shapes.

## Tests

Corpus `fail` cases with `@ line:col` for recovery after syntax errors; CLI tests
for `explain <code>`; focused F# tests for items 3–7.

## Documents and ledgers to update

`compiler/diagnostics.md`, `compiler/services-tooling.md`.
