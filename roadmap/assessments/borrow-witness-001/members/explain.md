# BORROW-WITNESS-001 member EXPLAIN: completion matrix

Member spec: [EXPLAIN-BORROW-QUERY-001](../../../slices/EXPLAIN-BORROW-QUERY-001.md) (task T3.6 of
[BORROW-WITNESS-001](../../../slices/BORROW-WITNESS-001.md)), plus VERIFY-CONSOLIDATE-001 item 5 (FN6).
Branch `slice/borrow-witness-explain-001`, base `ffe430cce`. Design note: [explain-design.md](explain-design.md).

| # | Item | Source | Evidence | Disposition |
| --- | --- | --- | --- | --- |
| E1 | Golden of today's complete explain output (text route `Service.explainBorrow` and the `explain borrow` semantic document), captured before any route edit | spec acceptance 1 | `2e8c2a2b1`: 13 fixtures x (JSON, text, text route) at `ffe430cce`, `ExplainBorrowGoldenTests` | done |
| E2 | Golden fixtures: no conflict with normalized relations; one conflict; two functions with conflicts; reachable generic application; unreachable (non-concrete) materialized application; imported / source-dependent body; closure and defer witnesses; rejection by an earlier stage; composite package | spec acceptance 2 | `tests/fixtures/explain-borrow/` (13 fixtures, JSON and text), re-pinned on the one producer; delta list below | done |
| E3 | Domain contract: explain's function set versus the build's SemanticGeneric verification set (reachable applications), proved by a domain-mismatch fixture that fails an incomplete reuse | spec "domain mismatch"; acceptance 3; BP-R97 Q1 | BP-R97 Q1 (explain = the build's verified set). `unreachable-application` golden: the all-applications traversal's duplicate conflict copies became the one the build verifies. `MirQueryFamilyTests` "explain borrow after a build recomputes no accepted product..." (review r1 F1): a fresh explanation verifies exactly as many functions as a fresh build (positive control, > 0); its `unreachable-application` row is an accepted interface default the build never verifies, so a producer that verified more than the build's set would raise the fresh count above the build's | done |
| E4 | Canonical-disjoint parity (VERIFY-CONSOLIDATE-001 item 5): explain and build pass the same canonical-disjoint fact to every function, so their SEM202 sets agree | FN6 item 5 | By construction: explain calls the build's own `verifyScopedRejections` (one call site of the canonical-disjoint fact). BP-R128 comparison: 0 build-verdict moves over 223 cases; every SemanticGeneric-stage head equals the build's `expect-error` (115/115) | done |
| E5 | The Verified(function) outcome carries the borrow witnesses its explanation consumes; explain reads them through the session's families (no side memo, no certificate) | spec REPAIR | `semanticGenericRejectionsWithWork` runs under `verifiedFamily policy work` (the session's families); rejections carry WITNESS's T3.1 `Borrows` (Loan, Carriers) and are located by `locateSourceViolation` | done |
| E6 | One explanation and rendering owner: the `borrow` subject of `CompilerSession.Explain`; the duplicate text route (`SemanticOperations.explainBorrowRequest`, `CompilerSession.BorrowDiagnostics`, the `MirAdmission.borrowConflictsWithWork` re-solve) deleted after E1 passes on the new route | spec acceptance 5; BP-R128 | Deleted in `506cd0b06`; no test-only second route (the one-off comparison harness lives only in `explain-compare/`). Perf-parity goldens t3-7, t4-11d and t4-5's t3-7 group migrated to the producer and re-captured by `explain-compare/capture.ps1` after the BP-R128 comparison (`explain-compare/README.md`) | done |
| E7 | The borrow subject's double traversal inside `Explain` (explanations and `borrowDiagnostics` each re-solve) removed | AUDIT F4/F5, MIRQ X.1 | The borrow branch calls the producer once and renders its rejections and their located witnesses; QueryTests' capacity key is `SemanticExplanation:borrow` (one charge site) | done |
| E8 | Build-then-explain: identical document, work and capacity to fresh; zero unchanged Verified computes after build (accepted functions; rejected products are transient by R95) | acceptance 1, 3 | `MirQueryFamilyTests` (accepted, two-functions, unreachable-application; jobs 1, 2, 8): equal rejections and request work, computes after the build = transient computes (0 for `accepted`, the catalog-touching interface application for `unreachable-application`, the rejected ones for `two-functions`). `ExplainBorrowGoldenTests` "explain borrow after a build in the same session matches the fresh golden": `InstantiatedMir()` then `Explain "borrow"` on one session renders every golden byte for byte (13 fixtures) | done |
| E9 | Cancellation, authority revocation, changed callee, revert and small limits (first capacity crossing preserved) | acceptance 2, 3; BP-R167 | Cancellation inside the producer: `MirQueryFamilyTests` "explain borrow cancelled inside its verification leaves the retained executor exact" (cancelled at the first Verified compute; Cancelled; the next request on the same retained executor equals a fresh one, rejections and work). Revocation: `CompilationDriverTests` "explain borrow on a session executor kept across a revoked grant re-checks authority" (PRJ032 after revocation; equal to the first explanation once re-granted). Small limits: QueryTests (first crossing `PackageInterface`, then `SemanticExplanation:borrow`). Changed callee and revert: the Verified family's edit/revert reuse (`MirQueryFamilyTests`) | done |
| E10 | Stable labels: borrow explanation identities use no dense IDs or package-space offsets (MIRQ X.2, leak audit F5 for the borrow subject) | X.2 / R17; BP-R97 Q2 | Golden delta: identities and witnesses are `<member path>:<file offset>:<length>`; no FunctionId, LoanId or package-space offset in any borrow golden | done |
| E11 | Source dependencies stay connected (today's text route explains them; the semantic route refuses with SVC007) | spec goal; BP-R97 Q3 | `source-dependency`, `composite`, `kernel-closure`, `kernel-accepted` goldens: SVC007/SVC017 replaced by the explanation | done |
| E12 | Witness model agreed with WITNESS (T3.1 `SourcedBorrowConflict`: loan identity, carrier chain, projections); explain renders those witnesses and has exactly one producer | T3.6 | WITNESS merged (`2a116dd87` = cdcd2e8f9, `c20c5bb5b` = b9e0b5958); the goldens render WITNESS's related labels, notes and the no-fix note | done |
| E13 | Pricing: fresh versus build-then-explain, like-route interleaved N>=5, counters and allocation | acceptance 4 | Counters done (E8: equal work, zero accepted recomputes). The timed like-route N>=5 window needs the quiet gate protocol | carried (NEW measurement, BP-R141): to the Sprint 3 gate run on the integration tree |
| E14 | Determinism: identical documents across BUK_JOBS 1, 2, 8 and fresh versus incremental; both verification modes | member brief | E8 test at jobs 1/2/8 (fresh vs retained); goldens pass in Production and shadow-assert | done |
| E15 | Census: rows `plan-disposition/DIAG-003, EXPLAIN-BORROW-QUERY-001, ...` (EXPLAIN part) and `plan-disposition/VERIFY-CONSOLIDATE-001` (item 5) adjudicated; `backlog/OOS-10` explain-nominal observation adjudicated against E11; re-pin of edited census-pinned files by script | BP-R77 | `explain-census-repin.py` (3 files, pinned methods byte-identical). The two plan-disposition rows are non-census documentary rows (their own `applicability.state`); their EXPLAIN part is this matrix. OOS-10's explain half: SVC007 no longer answers `explain borrow` for dependency packages (E11), so the matrix explain comparison is no longer nominal; the row's other halves (run-directory normalization, snapshot fields) are tools/borrow-matrix.ps1 work outside EXPLAIN | done (OOS-10 stays open for its matrix-tool halves) |
| E16 | Docs: `compiler/diagnostics.md` and the explain docs, `status/compiler-architecture.json` if files change, member spec marked landed | spec docs list | `compiler/services-tooling.md` (one producer, one renderer, file-relative labels, dependencies). No file added or removed in src. Spec status changes at landing (integration) | done |
| E17 | Evidence at READY: focused selections in both modes, `Slice=architecture`, corpus slices, borrow-matrix sample (BP-R38 verdict moves), full matrix snapshot vs base (BP-R157), `check` | fast-track brief | See "Evidence" below | done |

## Golden delta (E1 to E2, BP-R97)

Every `tests/fixtures/explain-borrow` delta from the `ffe430cce` capture to the one producer:
- Text-route goldens (`*.text-route.txt`) deleted with the route; its relation facts are the
  semantic `borrow` facts (BorrowRelationTests, BorrowRelationNativeTests migrated).
- All ranges, explanation identities and witnesses: `<offset>` became `src/main.buk:<offset>`
  (file-relative, Q2).
- SEM202 diagnostics carry WITNESS's related labels, help and no-fix notes (T3.2/T3.3).
- `unreachable-application`, `generic-reachable`: the all-applications traversal's duplicate
  conflict copies (three, two) became the one the build verifies (Q1).
- `defer`: the build's SEM353 is now explained (the boundary-only re-solve had no conflict).
- `source-dependency`, `composite`, `kernel-closure`, `kernel-accepted`: SVC007/SVC017 failures
  became explanations (Q3).
- `earlier-stage-rejection`: file-relative positions only.

## Evidence

- BP-R128 comparison: `explain-compare/README.md` (223 cases, 0 admission moves).
- Focused selection, 862 tests (Production `.buk/test-results/6300dfbd27024842b6ff019b0b42e725`,
  shadow-assert `.buk/test-results/5b5033d4803c4322b5a3d3e03c8efc04`): 859 passed, 3 failed: the
  QueryTests capacity pin (fixed in `QueryTests`, re-run below) and two BorrowRelationNativeTests
  note pins moved by WITNESS T3.2/T3.3 (reported to the coordinator as a WITNESS finding).
- After the fixes, 234 tests (QueryTests capacity, SemanticExplanationTests, ExplainBorrow,
  ExplainBorrowGolden, DenseParity, PathologyParity, MirRenumbering, BorrowBaselineLedger):
  Production 234/234 `.buk/test-results/e6a8eee293aa47f8b7a237e3ba283a47`, shadow-assert 234/234
  `.buk/test-results/69c6a5337d914f64af383abbe9358e22`.

At `cc0487f1b` plus this record (WITNESS fc6462628 merged):
- Corpus and borrow-matrix sample, once under `BUK_VERIFY=shadow-assert` (BP-R142): 5024/5024
  `.buk/test-results/d694172081d148a284af80de5ec27439` (an earlier run failed only on a full F: drive,
  infrastructure).
- Focused selection (the 862-test selection plus SemanticExplanationTests, 964 tests): Production
  964/964 `.buk/test-results/23fdc5feb8f346a8bac5f435c2513907`, shadow-assert 964/964
  `.buk/test-results/65eacb75fb3049c9b601633d92f7ca07`.
- Full `tests/borrow-matrix` snapshot (BP-R157, 3182 cases, Production) against
  `borrow-precision-places-001/.buk/places/snap-base` (`ffe430cce`): **0 verdict, stage or class
  moves**. Diagnostics differ in 896 cases, all WITNESS T3.1 to T3.3 rendering (EXPLAIN changes no
  build diagnostic): 445 message texts name the changed place (`'h'` to `'h.Span'`), 416 notes only,
  31 related labels, and 4 SEM202 multiplicities (audit b7 ms01b, b8 ms04, b8 ms05: one per live
  holder; g9 rr02b: holder at the witness use), the moves WITNESS records. The snapshot does not
  record explanations (`explain` is null in every case of both snapshots), so it says nothing
  about them; the explanation evidence is the goldens and the BP-R128 comparison (review r1 F6).
- `check` on the final head (below in the READY event).

## Review round 1 (rev-explain-r1)

- F1: positive control, accepted unreachable application, session build-then-explain golden theory (E3, E8).
- F2 and BP-R167: cancellation inside the producer and authority revocation (E9); the earlier
  pre-session cancellation test was vacuous for the subject and is deleted.
- F3: `MirSourceDiagnostics.borrowDiagnostics` deleted; BorrowDiagnosticTests drives `violationDiagnostics`.
- F4: `MirAdmission.boundaryConflicts` is now `boundarySuspensionConflicts` (only the suspension
  subject's own re-solve remains; its all-applications traversal is that subject's, not borrow's).
- F5: MirBorrowTests asserts the head is a SourceViolation with borrow witnesses.
- F6: the two overstated lines are reworded (E3; the snapshot paragraph above).
