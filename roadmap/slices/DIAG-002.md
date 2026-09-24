# DIAG-002: diagnostics that humans and agents can act on

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (MIR/borrow reporting) |
| Depends on | the 2026-09-24 reconciliation (DIAG-001 part: path:line:col rendering, expected/found types, cascade suppression, JSON diagnostics) |
| Unblocks | TRY-MARKER-001 fix-its, LSP, faster agent iteration |
| Decisions | P2 |
| Profile | stdlib-core |
| Status | queued |

## Goal

Every user-caused error is a user diagnostic with a precise span, and the common
mistakes read well.

## Scope

1. **Borrow/MIR errors as user diagnostics.** Today only the exact string
   `"MIR061 conflicting imported boundary relation"` is routed to user
   diagnostics (`CompilerSession.InstantiatedMir` in
   `src/Buk.Compiler/CompilerSession.fs`, with a sibling copy in
   `compileSourceFreeModules` in `src/Buk.Compiler/SourceFreeCompilation.fs`).
   Other user errors, such as a lock guard live across `await`, surface as
   `infrastructure: MIR052 local #N` with exit 2 and no span, and a test locks
   this in (``lock guard live across await is rejected`` in
   `tests/Buk.Tests/ThreadCrossingTests.fs`). Classify MIR verifier
   failures into user-caused (reported with source spans, local names and
   witness notes) versus internal (an internal compiler error with a bug-report
   hint). Remove the string-equality routing. Coordinate with
   VERIFY-CONSOLIDATE-001, which moves the borrow check out of the verifier; do
   this slice first with a classification table, and let VERIFY-CONSOLIDATE-001
   move the owner.
2. **Semantics after syntax errors.** A syntax error currently aborts all
   semantic analysis (the `tree.Diagnostics` check at the start of
   `bindModuleCore` in `src/Buk.Semantics/Binding/Binding.fs`). Bind the
   declarations that parsed cleanly and suppress diagnostics that depend on
   broken regions.
3. **No internal identities in messages.** Examples are `function#101` in SEM230
   and `local #N`. Always print source names; audit `Diagnostics` message
   construction for `#` identities.
4. **Explanations.** `bukc explain <code>` (for example `bukc explain SEM117`)
   prints a curated explanation with an example and fix. Start with the top 30
   codes by frequency in the test suite.
5. **Borrow witness notes.** Replace boilerplate notes ("loan issue: related
   source span") with specific notes: "`items` is borrowed here", "mutated here",
   "borrow used later here".
6. **Carry the root diagnostic source in the failure** (deferred from the
   2026-09-24 review). Root failures still return `UserDiagnostics`; the CLI
   re-reads the root source (`CompilationHost.rootDiagnosticSource`,
   `Service.rootDiagnosticSource`) to render it. Produce
   `PackageDiagnostics(rootSource, …)` where root diagnostics are created
   (`CompilerSession` bind/MIR queries, the root compile in `NativeBuild`, root
   import checks), keep `UserDiagnostics` only for file-less diagnostics, delete
   the re-read helpers, and update the test match sites (including
   `CorpusTests`).
7. **SVC011 repair equivalence** (`SemanticOperations`) still compares the
   lossy `Hir.dump`. Add a range-insensitive structural HIR fingerprint and use
   it there.
8. **Builtin qualifiers versus generic parameters.** A generic parameter named
   `C` with an associated type `Size` still lets `C.Size.From(x)` resolve to the
   builtin conversion in expression position. Qualifier resolution must check
   generic parameters as well as locals and constants (decision D11).
9. **PRJ032 attribution residuals** (deferred from the 2026-09-24 review).
   `FfiBindgen.explainMissingAuthority` still emits PRJ032 when no binder
   diagnostic was replaced (for example an ungranted canonical owner with only a
   syntax error), and for a package whose only request is owned canonical
   identities it replaces a genuine located binder error (such as SEM022) with an
   unlocated note. Emit PRJ032 only when the replaced set is non-empty, and keep
   located binder diagnostics beside PRJ032 for canonical-ownership-only requests.
   Regressions: both shapes.

## Acceptance

- The lock-guard-across-`await` case gives a user diagnostic with a span and exit
  code 1.
- A file with one syntax error still reports an unrelated type error elsewhere.
- No message contains `#<digits>` identities (regression test over the corpus).
- `bukc explain` prints entries for the covered codes.

## Tests

Corpus `fail` cases with `@ line:col`; update the tests that asserted
infrastructure output.

## Documents and ledgers to update

`compiler/diagnostics.md`, `compiler/services-tooling.md`.
