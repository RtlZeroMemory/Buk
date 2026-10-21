# DIAG-003: semantics after syntax errors, `bukc explain <code>` and review residuals

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (binder recovery, projection attribution) |
| Depends on | DIAG-002 (MIR rejection classification, labelled related spans, no internal identities); the Sprint-3 integration of BORROW-WITNESS-001 |
| Unblocks | LSP, faster agent iteration |
| Decisions | P2, D11, DG1, DG2; RE1 and EL1 (item 26) |
| Profile | stdlib-core |
| Status | queued (member of BORROW-WITNESS-001) |

> **Final Borrow Checker plan (accepted 13 October 2026):** member DIAG of [BORROW-WITNESS-001](BORROW-WITNESS-001.md) (Sprint 3). Items 7 and 8 moved to that sprint's tasks T3.5 and T3.1. Item 12's verdict change is owned solely by [BORROW-PRECISION-001](BORROW-PRECISION-001.md) T4.5; its description below is retained as context, not Sprint-3 acceptance. Items already discharged in this spec's own text (17, 19-22, 24, 26) are not scope.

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
7. **Service related-span labels — MOVED to [BORROW-WITNESS-001](BORROW-WITNESS-001.md) T3.5; not DIAG-003 scope.** DIAG-002 added a label to every related span
   (`RelatedSpan`) and to the CLI JSON; the semantic service DTO
   (`SemanticDiagnosticV1.Related`) still carries bare ranges. Carry the label
   through the service schema.

Witness spans for the user-caused MIR rules that DIAG-002 reports at a coarse
anchor (decision DG1). Each producer supplies the specific spans (the borrow, the
conflicting operation, the escape or the failing call), and the pinned tests flip
from the coarse anchor to those spans.

8. **Unwitnessed borrow conflicts (`SEM202`) — MOVED to [BORROW-WITNESS-001](BORROW-WITNESS-001.md) T3.1; not DIAG-003 scope.** The relation solver reports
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
    `NativeIoCopyTests` (Writer retention), source and source-free. Decide, against
    `language/borrowing.md` (body-bearing summaries infer retention), whether a
    shape such as `holder.Saved = Borrow(source)` for `change holder` is a retention
    relation the compiler should infer; if so it is a limitation like DG2 (an
    Unsupported diagnostic that names the relation to pin, then inference), and if
    not, say which declared relation, if any, admits it before the diagnostic
    suggests one. Regression: `tests/corpus/fail/diagnostics/borrowed-result-kept-in-field.buk`.
11. **Fallible Take owner escape (`SEM352`).** Name the taken owner and the
    fallible call whose failure edge keeps it live. Regressions:
    `NativeExecutionTests` and `ThreadCrossingTests` (`later argument failure
    rejects an unprotected block capture`).
12. **Invalidation-event inference (decision DG2).** Body-bearing contracts are
    inferred (`language/borrowing.md`), but boundary event authentication does not
    infer a call's invalidation of a parameter, so an undeclared one is reported as
    the Unsupported `SEM353`. Infer the event into the function's contract; the
    regression `tests/corpus/fail/diagnostics/undeclared-parameter-invalidation.buk`
    then becomes a `run` case, and `SEM353` remains only for contracts that cannot
    be inferred (bodyless and imported declarations).
    Done by BORROW-PRECISION-001 T4.5: the regression is now
    `tests/corpus/run/memory-safety/inferred-parameter-invalidation.buk`, with unsafe caller twins
    (SEM202), a stated-contract twin (SEM353) and a source-free pair.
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
    invariants. The `StringView.FromTrustedUtf8(<slice expression>)` variant
    (a view built from a sliced span or from a field of `self` inside the
    unsafe call) is fixed by [VIEW-SELF-COPY-001](VIEW-SELF-COPY-001.md):
    inference follows a transparent view over a computed operand.
15. **Remaining MIR061 recovery problems.** Classify each `RecoveryProblem.set`
    site in `MirBorrow` as user-caused or invariant, with the reason recorded in the
    `compiler/diagnostics.md` table: for example "callback store origin is not
    admitted", "partition Next source is not a mutable local", the MutableSpan
    SplitAtMut/GetDisjointMut source checks, "forwarded relation cannot weaken its
    source loan", "borrowed argument forwarding is not yet admitted", "boundary
    relation requires dedicated import" and "initializer result requires immediate
    immutable storage". A user-caused site gets a rule, a regression and a user
    diagnostic.
16. **Capture borrows.** A witnessed SEM202 whose borrower is a closure capture of
    the same place says "'value' is changed here while a borrow of it is still
    live". Name the closure or child that holds the capture. Regression:
    `ThreadBoundaryTests` (`Thread Scope rejects mutation while a shared child is
    live`).

17. **Match-coverage cascades** (split from MODULES-001's final review): resolved
    by [MATCH-LITERAL-JOIN-001](MATCH-LITERAL-JOIN-001.md) with
    [NESTED-EXHAUSTIVE-001](NESTED-EXHAUSTIVE-001.md). Coverage is recorded as
    soon as an arm's pattern binds, whatever its value does; SEM065 is
    suppressed only by an explicit flag that some arm's *pattern* failed, and
    the "every arm failed" SEM063 suppression uses an explicit arm-failure flag
    instead of counting errors. The three regressions are corpus cases:
    `fail/match-coverage/unreachable-arm-and-missing-case.buk`,
    `fail/match-join/failed-arm-value-and-uncovered-case.buk` and
    `fail/match-join/failed-arm-value-covers-its-case.buk`. Nothing remains
    here.

18. **Unsatisfied bound on an inferred call** (found by TEXT-001's review).
    SEM095 for a call whose inferred type argument violates a bound is placed on
    the callee's declaration, and has no location at all when the callee is
    imported: `Hex(value)` with `value: i32` against Std.Kernel's
    `requires u64: From[T]` prints only the message. Anchor it at the call
    (MD3), naming the argument, the bound and the callee. Regression: tighten
    `tests/corpus/fail/text/hex-rejects-signed.buk` and
    `hex-rejects-non-integer.buk` to `@ line:col`.

19. **Missing `Result` import under `attempt`** (found by FLAGSHIP-001, bsum
    pain point 16). `attempt f()` in a module that does not import
    `Std.Kernel.Result` reports `SEM132 attempt requires an ordinary
    Result[success,failure] union application`. Say that `Result` is not in
    scope and suggest the import. Narrowed by decisions F4 and PR1 (ratified and
    decided on 25 September 2026, implemented by
    [PRELUDE-RESULT-001](PRELUDE-RESULT-001.md)): once `Result` is in the
    prelude and `attempt` materializes the canonical Std.Kernel `Result` by
    identity, a missing import or a user `Result` no longer causes SEM132. The
    remaining wording covers only a graph in which the canonical `Result` is
    unavailable: name that cause. If this slice lands first, the message says
    what is missing today and PRELUDE-RESULT-001 narrows it.

20. **One report per cross-module name collision** (bsum pain point 18).
    Resolved by MODULES-NAMESPACE-001: two modules of one package may declare
    the same private constant (each module has its own namespace), SEM366 is
    removed, and a name bound twice within one module is one SEM370 report.

21. **Block arms in `match`** (bsum pain point 12). `.Help => { return .Help; },`
    reports about six syntax diagnostics per arm (SYN019, SYN035, SYN038,
    SYN037). Report one diagnostic at the `{` that says a match arm is an
    expression, and resume at the next arm.

22. **Interface methods returning a borrow** (found by VIEW-SELF-COPY-001).
    Moved: this internal error on an interface slot without relation facts is a
    correctness bug (DG1), owned by
    [IFACE-BORROW-RESULT-001](IFACE-BORROW-RESULT-001.md) inside
    MEMORY-SAFETY-001. Nothing of it remains here.

23. **Duplicate SEM202 for one write** (found by VIEW-SELF-COPY-001). A write
    to an indexed element of a place while a span borrowed from it is live
    (`let tail = buffer.Tail(); buffer.Bytes[41] = 1; Use(tail);`, and the same
    shape with a direct `buffer.Bytes.AsSpan()`) reports SEM202 twice at the
    write; the second report's "borrowed here" note points at the write itself.
    Report one SEM202 whose notes name the borrow and the later use. The corpus
    cases `tests/corpus/fail/views/look-receiver-view-blocks-mutation.buk` and
    `callable-result-borrow-blocks-mutation.buk` then list SEM202 once. The same
    pair (one report naming the borrowing value, one "a borrow of it" report from
    its carrier guard or backing loan) appears in the MEMORY-SAFETY-001 cases
    `tests/corpus/fail/memory-safety/callable-borrow-contract-{look-capture,nested,take-argument,list-source}-conflict`
    (the last is `callable-borrow-contract-list-source.buk`),
    `interface-result-complete-fields-conflict.buk` and
    `view-write-suspend-conflict.buk`; they list SEM202 once too.

24. **A non-exported member of an imported type** (triaged by WAVE2-CLOSE-001
    from a CAPSULE-PRIVATE-DISPATCH-001 review). In another package,
    `holder.Count()` on an imported `export struct Holder[T]` whose member is
    `func Count(self): i32` without `export` reports `SEM105 type has no
    constrained interface method 'Count'`. Rejecting it is correct, because
    members are module-private unless exported. Within one package the same
    call reports SEM363 (`tests/corpus/fail/modules-private-member`). Report
    the same visibility diagnostic across packages: name the member, its type
    and its package, and say that it is not exported.
    Resolved by MEMBER-RESOLUTION-001: across packages the call reports
    SEM363, naming the member, its type and its package.

25. **Unlocated cyclic constant substitution** (found by the
    GENERIC-CATCH-ARGUMENT-001 reviewers). SEM325 "cyclic constant parameter
    substitution" and the SEM323 that can precede it come from constant
    substitution in `Meta.fs` with no source range, so they are package-level
    diagnostics. After `func Count[const N: usize](n: i32): i32 { … return
    Count[N + 1](next); }` the located SEM385 at the recursive call is
    followed by an unlocated SEM325 (pinned as a cascade in
    `tests/corpus/fail/generics/recursion-growing-const-argument.buk`). Carry
    the use-site range of the constant application into the substitution, or
    suppress SEM325 once SEM385 rejected the chain, and update that corpus
    header.

26. **Borrow-source annotation hints** (owner direction, 2026-09-26, with
    RE1/EL1). SEM357 and the OD3 declaration diagnostic list the concrete
    relation annotations that would fix them (`.ExclusiveFrom(left)`,
    `.ExclusiveFrom(right)`, and the RELATION-ANY-SOURCE-001 "any of these"
    form), including the body-inferred candidate when one exists, as hints
    that are never applied automatically (OD3). They are the input for the
    future LSP's quick-pick. Implemented with
    [RELATION-ANY-SOURCE-001](RELATION-ANY-SOURCE-001.md).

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

## Added by BORROW-AUDIT-001

From the [audit](../assessments/borrow-audit-2026-09.md): H-22, one element write while a view is live reports two
SEM202 (the write is also reported as an exclusive borrow), and one loop
program with two `GetMutChecked` calls reported 25; H-23, a view of a negated
`is` binding kept across a loop backedge is reported at the function header
("the borrowed place is changed here") instead of the loop's scope end.
