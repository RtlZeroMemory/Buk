# DIAG-003: semantics after syntax errors, `bukc explain <code>` and review residuals

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (binder recovery, projection attribution) |
| Depends on | DIAG-002 (MIR rejection classification, labelled related spans, no internal identities) |
| Unblocks | LSP, faster agent iteration |
| Decisions | P2, D11, DG1 |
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

Witness spans for the user-caused MIR rules that DIAG-002 reports at a coarse
anchor (decision DG1). Each producer supplies the specific spans (the borrow, the
conflicting operation, the escape or the failing call), and the pinned tests flip
from the coarse anchor to those spans.

8. **Unwitnessed borrow conflicts (`SEM202`).** The relation solver reports
   `ConflictingLoans`/`ConflictingAccess`/`InvalidatedLiveBacking` without a
   witness pair for Thread Scope captures, so the diagnostic names only the
   function and the conflict's statement. Pair the witness at the solver.
   Regressions: `ThreadBoundaryTests` (live mutable child, overlapping siblings)
   and `ThreadScopeNativeTests` (SplitAtMut `same-half` and `parent-write`).
9. **Unproven crossing requirement (`SEM350`).** Name the value and the crossing
   fact it lacks. Regression: `tests/corpus/fail/diagnostics/unproven-crossing-requirement.buk`.
10. **Borrowed value escape (`SEM351`).** Name the escaping value, the place it is
    stored in (or the exit) and the place it borrows from. Regressions:
    `NativePublishedReaderTests` (stored backing, whole Change storage) and
    `NativeIoCopyTests` (Writer retention), source and source-free.
11. **Fallible Take owner escape (`SEM352`).** Name the taken owner and the
    fallible call whose failure edge keeps it live. Regressions:
    `NativeExecutionTests` and `ThreadCrossingTests` (`later argument failure
    rejects an unprotected block capture`).
12. **Undeclared parameter invalidation (`SEM353`).** Name the parameter and the
    event, and offer the `invalidated_by(...)` relation as a fix. Regression:
    `tests/corpus/fail/diagnostics/undeclared-parameter-invalidation.buk`.
13. **Source-free parity for imported places.** A consumer that writes
    `let borrowed = Borrow(box.Get()); let changed = Exclusive(box.GetMut());`
    against published `Borrow`/`Exclusive` fails with the invariant "MIR061
    invalid imported boundary place" (`ProjectionExecutionTests`, `real bound
    package projects and compiles source-free through stable contracts`). The
    imported place must round-trip so the consumer gets the same user
    diagnostic as a with-source build of the same program; until then the
    internal compiler error is the honest report.
14. **Relation-inference failures.** "MIR062 invalid inferred relation summary …
    inference failed" (`NativeIoTests`, `owned paths construct losslessly and
    compose through borrowed file views`) is an inference limitation until shown
    otherwise. Decide whether any such case is a user contract violation; if so,
    report a user diagnostic that says what to change, and keep the rest as
    invariants.

## Acceptance

- A file with one syntax error still reports an unrelated type error elsewhere.
- Every user-caused MIR rule in the `compiler/diagnostics.md` classification
  table reports its witness spans, not only its function.
- `bukc explain` prints entries for the covered codes.
- Root diagnostics render without re-reading the root source.
- The D11 and PRJ032 regressions pass in both shapes.

## Tests

Corpus `fail` cases with `@ line:col` for recovery after syntax errors; CLI tests
for `explain <code>`; focused F# tests for items 3–7.

## Documents and ledgers to update

`compiler/diagnostics.md`, `compiler/services-tooling.md`.
