# BORROW-WITNESS-001: Sprint 3, diagnostics that keep their witnesses

| Field | Value |
| --- | --- |
| Lane | C |
| Sprint | 3 of 5 in the [Final Borrow Checker plan](../borrow-final-plan.md) |
| Minimum review tier | C (diagnostic IDs and the structured-output contract are public surface) |
| Depends on | [BORROW-CORE-001](BORROW-CORE-001.md) landed |
| Unblocks | [BORROW-PRECISION-001](BORROW-PRECISION-001.md) |
| Decisions | FN5 (ratified) |
| Profile | stdlib-core |
| Status | code landed at `819d2461c` ([PR #85](https://github.com/RtlZeroMemory/Buk/pull/85); [BORROW-FINAL-INTEGRATION-001](BORROW-FINAL-INTEGRATION-001.md), one integration of Sprints 3-5; S3 stdlib-core passed); the exit gates and the Std-rewrite readiness rows stay open in the [dated record](../assessments/borrow-qualify-001/README.md); no qualification claimed |

Line numbers are those of `2d5e2a3b`; re-anchor by function name.

## Goal

A borrow diagnostic in human text, CLI JSON and the service DTO alike names the
conflicting places with their field paths. It shows where each loan is issued,
used, invalidated and last used. It offers a machine-applicable fix only where
exactly one safe fix exists, and every piece of advice it gives has been
executed as a repair. `explain borrow` reads the same witnesses.

## Members (integrated onto `slice/borrow-witness-integration-001`)

| Member | Tasks / member specs |
| --- | --- |
| WITNESS | T3.1–T3.5 (this spec owns them, including DIAG-003 items 7 and 8) |
| DIAG | [DIAG-003](DIAG-003.md) (items 7 and 8 move here; item 12 moves to BORROW-PRECISION-001 T4.5; discharged items 17, 19–22, 24 and 26 are not scope), [DIAG-INLINE-ORIGIN-001](DIAG-INLINE-ORIGIN-001.md), [PLANNED-SITE-ORIGIN-001](PLANNED-SITE-ORIGIN-001.md), [RAW-RECONSTRUCTION-DIAG-001](RAW-RECONSTRUCTION-DIAG-001.md) |
| EXPLAIN | [EXPLAIN-BORROW-QUERY-001](EXPLAIN-BORROW-QUERY-001.md) (T3.6) |

Integration order: WITNESS, DIAG, EXPLAIN. All three share
`MirSourceDiagnostics.fs`, `SemanticServices.fs` and `CanonicalFixes.fs`, which
is why they are one bundle with one final review, one S3 and one landing.

## Milestones

- **M1 (facts survive):** T3.1, T3.5.
- **M2 (rendering and advice):** T3.2–T3.3 and the DIAG members.
- **M3 (fixes and explain):** T3.4, T3.6.

## Tasks

### T3.1 Witness survival (C24)

- **WHERE.**
  - `BorrowSolve.fs` (~172-225 conflicts; ~236 the unwitnessed guard);
  - `BorrowDiagnostics.fs`;
  - the violation types in `MirModel.fs`.
- **WHAT.**
  - `SourcedBorrowConflict` carries the loan identity, the full carrier chain
    and the place projections.
  - Today every unwitnessed conflict in a function is suppressed as soon as the
    function has any witnessed conflict (`when conflicts.Count = 0`). Instead,
    report each distinct unwitnessed conflict. This takes over DIAG-003
    item 8.
  - Reservation conflicts become structured conflicts, not only the coarse
    MIR061 text.
- **DONE WHEN.** A function with one witnessed and one unwitnessed conflict
  reports both. Verdicts are unchanged: diagnostics never feed admission.

### T3.2 Rendering

- **WHERE.** `MirSourceDiagnostics.fs`.
- **WHAT.**
  - Field-path place names, as contract diagnostics already print them.
  - Issued, invalidated and last-use spans for every family, including SEM349,
    which today omits the later use its repair must move (~373).
  - Soundness facts are kept separate from suggestions.
  - Ordering is total, with a message tiebreak.
- **DONE WHEN.** The Sprint-1 snapshot corpus is re-pinned, and its before/after
  diff is reviewed line by line.

### T3.3 Advice that works (C25, C26)

- **WHAT.**
  - Advice is derived from the case, not a per-kind template text.
  - SEM354 names the actual temporary: the receiver whose result dies, not "its
    computed argument" (~141-147).
  - Every advice string in the snapshot corpus is *executed* as a repair in
    tests.
- **DONE WHEN.** Every advice string in the snapshot corpus has an
  executed-repair test that passes, C25's corpus case included.

### T3.4 Canonical fixes only where unique (FN5)

- **WHERE.** `CanonicalFixes.fs` producers (~58, ~159) and `SemanticServices.fs`
  (`semanticFix`, ~51-53).
- **WHAT.**
  - Borrow fix candidates are built from witness facts, and only for shapes with
    one safe repair (for example, bind the temporary).
  - Applicability is computed per candidate, never hardcoded.
  - Ambiguous shapes offer **no** fix and say why in a note. An example is
    SEM202's end-the-use versus re-borrow choice, whose two repairs compile to
    programs that return 42 and 7.
  - Rejected alternative: inferring fixes from rendered text. The CAN022
    label-parsing precedent (~130-153) is not extended.
- **DONE WHEN.** The bind-the-temporary family (the C25 shape) is offered as a
  machine-applicable fix and passes apply-and-recompile. Every offered fix,
  applied, recompiles and keeps the pinned runtime result. The SEM202 A/B case
  offers no fix.

### T3.5 Structured-output parity (FN5; DIAG-003 item 7)

- **WHERE.** `SemanticServices.fs` (`semanticDiagnostic` ~27 maps related spans
  to bare ranges) and `Program.fs` CLI JSON (~131).
- **WHAT.** `SemanticDiagnosticV1` carries the related-span labels and the true
  severity. This spec owns that plumbing (moved from DIAG-003 item 7), so no
  member of this sprint depends on a later one.
- **DONE WHEN.** The service DTO and the CLI JSON carry identical facts for the
  snapshot corpus (parity test).

### T3.6 `explain borrow` on the same witnesses (member EXPLAIN-BORROW-QUERY-001)

- **WHAT.** The member spec's golden-first rule and acceptance, applied to the
  witnesses of T3.1. Explain witnesses have exactly one producer, which is this
  member. It also takes VERIFY-CONSOLIDATE-001's item 5 (FN6).
- **DONE WHEN.** The member's acceptance passes.

## Out of scope

- `bukc fix` bulk application (STD-LINT-001).
- New diagnostic IDs, unless a decision-log row ratifies one.
- Verdict changes.

## Invariants

- No verdict changes.
- Diagnostic IDs are stable.
- Source names are never printed as internal IDs.
- A fix is never offered when two safe repairs diverge semantically.
- Forged or absent origins degrade to the existing honest "spans not yet
  reported" note, never to fabricated spans.

## Acceptance

- C25's note-literal repair compiles (executed test).
- SEM349 shows the later use that keeps the value live.
- Two independent conflicts in one function are both reported.
- Every offered fix applies, recompiles and keeps its runtime result. The
  ambiguous corpus set offers none.
- The DTO and the CLI JSON carry identical facts.
- The matrix's `g1c/ie40-scope-fail-span-escape` wrong-diagnostic mark is
  repaired and its mark removed, or adjudicated with a reason in the census.
- Each retained DIAG member's assigned acceptance passes, including closure
  of RAW-RECONSTRUCTION-DIAG-001's internal-error row if retained. Ejected rows
  stay open with their next integration owner, and block final qualification.

## Tests

- The snapshot corpus.
- `BorrowDiagnosticTests.fs` and the CLI JSON tests.
- One fix-apply-and-recompile test per fix family.
- The member specs' corpus cases.
- Corpus fail headers change only where spans legitimately move.

Commands: `test -Affected`, the corpus category, then S3 stdlib-core.

## Metrics gates

- Snapshot diff reviewed line by line, never by count alone.
- At least the bind-the-temporary fix family is offered; fix-apply success is 100% of offered fixes; zero fixes in the ambiguous set.
- Identical diagnostics across repeated runs.
- Wall time within the gate table.

## Review plan

Final Tier-C review on three surfaces:
1. witness-pipeline soundness (facts, not text);
2. human and agent usability, judged by repairing fresh failures from the output
   alone;
3. structured-contract compatibility (FN5).

Each reviewer repairs one unseen failure using only the DTO.

## Failure / split criteria

- **Verdict change.** If witness survival changes any verdict, stop:
  diagnostics never feed admission.
- **Unprovable uniqueness.** A fix family that cannot prove uniqueness ships
  advice-only. If this is the required bind-the-temporary family, its gate
  remains unmet; narrow and prove a safe subfamily or obtain an explicit gate
  revision before qualification.
- **Non-converging member.** A DIAG member not converging after two rounds is
  ejected (OR5).

## Std use

None. The dogfood pain points that name borrow diagnostics are the usability
corpus.

## Adoption list

None.

## Flagship use

None.

## Documents and ledgers to update

- `compiler/diagnostics.md`;
- `language/borrowing.md` (diagnostic examples, if any);
- `status/language-capabilities.json` diagnostics rows, with evidence;
- each member spec, marked landed.
