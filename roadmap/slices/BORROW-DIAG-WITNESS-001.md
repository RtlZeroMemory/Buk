# BORROW-DIAG-WITNESS-001: Final Borrow Checker Sprint 9a — witness-preserving diagnostics and safe fixes

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (declared; diagnostic IDs/contracts are public surface) |
| Depends on | BORROW-EXITS-CLAIMS-001; BORROW-BOUNDARY-JOIN-001 landed or formally killed (either outcome unblocks); DIAG-003 items 2/3 may land earlier independently |
| Unblocks | EXPLAIN-BORROW-QUERY-001, DIAG-INLINE-ORIGIN-001 |
| Decisions | FN5 (structured-output contract) |
| Profile | stdlib-core |
| Status | queued (proposal) |

## Goal

A borrow diagnostic — human, CLI JSON and service DTO alike — names the
conflicting places with field paths, shows where each loan is issued, used,
invalidated and last used, and offers a machine-applicable fix only where a
unique safe fix exists.

## Why now / position in order

Diagnostics are built on witnesses; Sprints 1–6 settle the producers this
slice consumes. It does not wait for joined summaries: if Sprint 7 is
killed at its gate, this slice proceeds on Sprint 6's witnesses.
Transitively after PERF-PARALLEL-001. The single C25 advice fix may be pulled forward by the
owner without disturbing this order (see programme risks).

## Baseline evidence

C24–C26: `BorrowConflict` drops `LoanId`, carrier chain beyond the first,
and place projections at rendering (`BorrowSolve.fs:172-225`,
`MirSourceDiagnostics.fs`); unwitnessed second errors swallowed
(`BorrowSolve.fs:236`); SEM349 lacks the later-use span
(`MirSourceDiagnostics.fs:373`); SEM354's advice executed and refuted (the
temporary that dies is the receiver, not "its computed argument");
SEM202's note silently selects one of two compiling semantics (42 vs 7);
no borrow `CanonicalFix`; `semanticFix` hardcodes
`machine-applicable` (`SemanticServices.fs:52`); DTO drops related labels
(`:27`) that CLI JSON keeps (`Program.fs:131`); reservation conflicts can
surface only as coarse MIR061.

Current output (executed at audit) → required shape, one example:

```text
today:  SEM354 a borrowed result in 'Main' outlives its computed argument
        note: bind the argument to a local first, then borrow from that local
needed: SEM354 'payload' borrows from the temporary result of Make(...) here,
        which is reclaimed at the end of this statement
        note: 'payload' is used later here; bind the Make(...) result to a
        local first (fix available), or finish using 'payload' in this statement
```

## Scope

1. **Witness survival** (owners: `BorrowSolve.fs`, `BorrowDiagnostics.fs`,
   `MirModel.fs` violation types): carry loan identity, full carrier chain
   and place projections into `SourcedBorrowConflict`; per-error (not
   per-function) unwitnessed-conflict reporting; reservation conflicts get
   structured conflicts, not only MIR061.
2. **Rendering** (`MirSourceDiagnostics.fs`): field-path place names
   (as contract diagnostics already do), issued/invalidated/last-used spans
   for every family including SEM349, soundness facts separated from
   suggestions, total deterministic ordering (message tiebreak).
3. **Advice correctness**: SEM354 names the actual temporary; advice is
   case-derived, not per-kind template text; every advice string in the
   snapshot corpus is *executed* as a repair in tests.
4. **Canonical fixes where unique** (owner: `CanonicalFixes.fs` producers +
   `SemanticServices.fs`): borrow fix candidates only for shapes with one
   safe repair (e.g. bind-the-temporary); applicability is computed, never
   hardcoded; ambiguous shapes (SEM202 end-use vs re-borrow) offer **no**
   fix and say why in a note. FN5 ratifies the structured fields.
5. **Structured parity**: service DTO carries related-span labels and real
   severity, matching CLI JSON facts (FN5); explain-borrow prerequisites
   (suspensions/rules routes) prepared for EXPLAIN-BORROW-QUERY-001.
   Scope boundary vs DIAG-003 (one owner each): service-label plumbing is
   DIAG-003 item 7's, consumed here — this slice owns the borrow *facts*
   those labels carry; unwitnessed-conflict reporting is this slice's
   (item 1), and DIAG-003 item 8 is deleted from DIAG-003 by this
   programme's cross-link (its SEM349/350/351/352 naming and
   MIR061/MIR062 classification stay DIAG-003's, rendered on these
   witnesses). Explain witnesses have exactly one producer:
   EXPLAIN-BORROW-QUERY-001.

## Out of scope

EXPLAIN-BORROW-QUERY-001's query reuse itself; `bukc fix` bulk application
(STD-LINT-001); new diagnostic IDs unless FN5 ratifies one.

## Design notes and known code sites

Producers classify by rule, never by message text — preserved. Fix
candidates are constructed from witness facts (the proof), and application
re-checks fingerprint/range as today; rejected alternative: inferring
fixes from rendered text — the CAN022 label-parsing precedent
(`CanonicalFixes.fs:130-153`) is explicitly not extended.

## Invariants

No verdict changes; IDs stable unless FN5 says otherwise; source names
never printed as internal IDs; a fix is never offered when two safe
repairs diverge semantically.

## Acceptance

- C25's corpus case: the note-literal repair compiles (executed test).
- SEM349 shows the later use that keeps the value live.
- Two independent errors in one function are both reported.
- Fix-apply tests: every offered fix, applied, recompiles and preserves
  the pinned runtime result; the SEM202 A/B case offers no fix.
- DTO and CLI JSON carry identical facts for the snapshot corpus.
- Forged/absent origins degrade to the existing honest "spans not yet
  reported" note, never fabricated spans.

## Tests

Snapshot corpus from Sprint 0 re-pinned with before/after diffs reviewed;
`BorrowDiagnosticTests.fs` + CLI JSON tests; fix-apply-and-recompile tests
per fix family; corpus fail headers updated only where spans legitimately
move. Commands: `test -Affected`, corpus, S3 stdlib-core.

## Metrics gates

Snapshot diff reviewed line-by-line (no count-only gate); fix-apply
success = 100% of offered fixes in the corpus; zero fixes offered in the
ambiguous corpus set; diagnostic determinism across repeated runs.

## Review plan

Tier C, three surfaces: witness-pipeline soundness (facts, not text),
human/agent usability judged by repairing fresh failures from output
alone, structured-contract compatibility (FN5). Each reviewer repairs one
unseen failure using only the DTO.

## Failure / split criteria

If witness survival changes any verdict, stop — diagnostics never feed
admission. If a fix family cannot prove uniqueness, it ships advice-only.

## Std use

Dogfood pain points naming borrow diagnostics are the usability corpus;
no Std source change expected.

## Adoption list

None, beyond anything named under Std use above.

## Flagship use

None, beyond anything named under Std use above.

## Documents and ledgers to update

`compiler/diagnostics.md`, `language/borrowing.md` (diagnostic examples if
any), DIAG-003 cross-links, `status/language-capabilities.json`
diagnostics rows with evidence.
