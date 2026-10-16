# BORROW-WITNESS-001 member EXPLAIN: completion matrix

Member spec: [EXPLAIN-BORROW-QUERY-001](../../../slices/EXPLAIN-BORROW-QUERY-001.md) (task T3.6 of
[BORROW-WITNESS-001](../../../slices/BORROW-WITNESS-001.md)), plus VERIFY-CONSOLIDATE-001 item 5 (FN6).
Branch `slice/borrow-witness-explain-001`, base `ffe430cce`. Design note: [explain-design.md](explain-design.md).

| # | Item | Source | Evidence | Disposition |
| --- | --- | --- | --- | --- |
| E1 | Golden of today's complete explain output (text route `Service.explainBorrow` and the `explain borrow` semantic document), captured before any route edit | spec acceptance 1 | golden test + committed golden files | open |
| E2 | Golden fixtures: no conflict with normalized relations; one conflict; two functions with conflicts; reachable generic application; unreachable (non-concrete) materialized application; imported / source-dependent body; closure and defer witnesses; rejection by an earlier stage; composite package | spec acceptance 2 | golden test rows | open |
| E3 | Domain contract: explain's function set versus the build's SemanticGeneric verification set (reachable applications), proved by a domain-mismatch fixture that fails an incomplete reuse | spec "domain mismatch"; acceptance 3 | fixture test; ruling | open |
| E4 | Canonical-disjoint parity (VERIFY-CONSOLIDATE-001 item 5): explain and build pass the same canonical-disjoint fact to every function, so their SEM202 sets agree | FN6 item 5 | parity test on a canonical-disjoint program | open |
| E5 | The Verified(function) outcome carries the borrow witnesses its explanation consumes; explain reads them through the session's families (no side memo, no certificate) | spec REPAIR | code + product test | open |
| E6 | One explanation and rendering owner: the `borrow` subject of `CompilerSession.Explain`; the duplicate text route (`SemanticOperations.explainBorrowRequest`, `CompilerSession.BorrowDiagnostics`, the `MirAdmission.borrowConflictsWithWork` re-solve) deleted after E1 passes on the new route | spec acceptance 5 | deletion + migrated tests | open |
| E7 | The borrow subject's double traversal inside `Explain` (explanations and `borrowDiagnostics` each re-solve) removed | AUDIT F4/F5, MIRQ X.1 | work-counter test | open |
| E8 | Build-then-explain: identical document, work and capacity to fresh; zero unchanged Verified computes after build (accepted functions; rejected products are transient by R95) | acceptance 3 | counter test in a retained workspace | open |
| E9 | Cancellation, authority revocation, changed callee, revert and small limits (first capacity crossing preserved) | acceptance 2, 3 | tests | open |
| E10 | Stable labels: borrow explanation identities use no dense IDs or package-space offsets (MIRQ X.2, leak audit F5 for the borrow subject) | X.2 / R17 | golden delta, ruled | open |
| E11 | Source dependencies stay connected (today's text route explains them; the semantic route refuses with SVC007) | spec goal | fixture | open |
| E12 | Witness model agreed with WITNESS (T3.1 `SourcedBorrowConflict`: loan identity, carrier chain, projections); explain renders those witnesses and has exactly one producer | T3.6 | merge of WITNESS commits; test | open |
| E13 | Pricing: fresh versus build-then-explain, like-route interleaved N>=5, counters and allocation | acceptance 4 | measurement record | open |
| E14 | Determinism: identical documents across BUK_JOBS 1, 2, 8 and fresh versus incremental; both verification modes | member brief | parity test, two-mode runs | open |
| E15 | Census: rows `plan-disposition/DIAG-003, EXPLAIN-BORROW-QUERY-001, ...` (EXPLAIN part) and `plan-disposition/VERIFY-CONSOLIDATE-001` (item 5) adjudicated; `backlog/OOS-10` explain-nominal observation adjudicated against E11; re-pin of edited census-pinned files by script | BP-R77 | census diff, BorrowBaselineLedgerTests | open |
| E16 | Docs: `compiler/diagnostics.md` and the explain docs, `status/compiler-architecture.json` if files change, member spec marked landed | spec docs list | truth check | open |
| E17 | Evidence at READY: focused selections in both modes, `Slice=architecture`, corpus slices, borrow-matrix sample (BP-R38 verdict moves), `check` | fast-track brief | TRX paths and counts | open |
