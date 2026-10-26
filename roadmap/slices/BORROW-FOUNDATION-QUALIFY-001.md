# BORROW-FOUNDATION-QUALIFY-001: the dated qualification (serial S8 = T, S10 full)

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (publication and evidence gates) |
| Depends on | S7 landed on `origin/main` (serial; FOUNDATION-9) |
| Decisions | FOUNDATION-8; the qualification shapes FN1 and the gate numbers of the Sprint-1 gate table |
| Status | serial steps S8/S10 of [BORROW-FOUNDATION-001](BORROW-FOUNDATION-001.md); fills the [dated record](../assessments/borrow-qualify-001/README.md) from executed evidence and hands the order to the Std rewrite at T (Q-1) and closes G1-G16 at S10 |

## Goal

Execute every exit gate on one dated tree and record it: the Final Borrow Checker plan's nine, the sprint's
seven (G10-G16), the census closure, the Std-readiness facilities and the timing gates; then land through the
strict harness. Q-1 executes qualification T first (sprint §6: the soundness/internal subset of G1-G9 plus
G10-G14, the supported-scope statement, one authentic S3) — the full Std rewrite starts there; Q-2..Q-5 close
G1-G16 at S10. Nothing here is satisfied by a summary another sprint wrote (T5.6).

## Task cards

### Q-0: census triage at S1 (before CONTRACT)
Owner: architect. Triage the census unassigned rows to member owners (the 425) so every later card inherits
named rows, not a pile; Q-2 at S10 only verifies closure. **Size** M. **Review** A.

### Q-1: the exit gates on the dated tree
| Field | Value |
| --- | --- |
| Member / owner role | QUALIFY / writer |
| Depends on | S7 landed (Q-1 executes T, sprint §6) |
| Size | L |
| Review tier / surface | C / qualification evidence |
| Files and functions | `roadmap/assessments/borrow-qualify-001/README.md` (every gate row: artefact, result, state), `roadmap/assessments/borrow-foundation-001/README.md` (the integration record), the pre-check scripts of the integration record; at T also `status/language-capabilities.json` (the `lang.borrow-*` rows scoped to exactly the supported-scope statement, D-05) and `roadmap/stdlib-rewrite-plan.md` §4 (the T entry gate recorded in the plan itself; Q-3 at S10 then only verifies the readiness rows) |

**Invariant.** Every gate row names the artefact executed on the dated tree (commit, tree identity, compiler
digest) and its counted result; an open gate stays open with its reason; no gate is closed by design coherence.

**Design.** G1 soundness census 0 open (every row adjudicated with its anchor; the seven #16-#22 rows included);
G2 internal-error census 0 open; G3 false-rejection partitions (programme-owned 0; residual and shrinkage counts
published); G4 accepted-program regressions 0 against the Sprint-1 baseline and against the Stage-0 tree (the
full matrix snapshot with every move attributed, the corpus, dogfood); G5 parity over the named subset, count
published, both library modes, the generated families included; G6 the fuzz soak under the oracle within the gate
table's budgets, 0 unresolved crashes; G7 scaling and mirWork (the GT rows of PERF-PARALLEL-001 that touch the
checker, the numeric-policy ceilings); G8 diagnostics (snapshot stable; the fix family; DTO and CLI JSON identical);
G9 every S3 receipt authentic; G10-G16 by their owners' artefacts (ownership gate, catalog gate, generated
lattices with `wrong-contract`, MIR090 Shadow/S3 criterion and seeded suite, zero open core arms, the cemented
contract, the churn rule in force from T). At T (Q-1) the executed subset is G1, G2, G4, G9, G10-G14 plus the
supported-scope statement; the remaining gates execute at S10.

**Acceptance.** Every row filled with an executed result or an open reason; the header no longer says skeleton;
BORROW-QUALIFICATION-001 marked superseded. **Evidence.** The pre-check run (orchestration Phase 4) in a quiet
window; the TRX paths and snapshot manifests. **Stop conditions.** A gate that cannot close for a reason outside
the sprint (QUESTION with the row and the owner it needs). **Done when.** The record is dated.

### Q-2: census closure
Owner: writer. Every row of `roadmap/assessments/borrow-baseline-001/census.json` ends in one
partition with an anchor on the dated tree; the residual register and the ledger agree; the 425 `unassigned` rows
of the audit's count are triaged by the architect at S1 (Q-0: a triage script assigning an owner slice or a
one-line drop reason per row, run in a clean checkout, its output committed and reviewed at tier A), so this card
only verifies their anchors; the ledger in both modes. **Size** L (Q-0 is M, at S1). **Review** C.

### Q-3: the Std-readiness facilities and the hand-over
Owner: architect. The dated record's Std-rewrite readiness table: place lending as a view, views as places, owner
indexing, generic iterator item relations (`g2b2/rr15*`), relation facts in source, `Collect` over claim-retaining
iterators, Replace-result backing for the MutView token API, opaque Std results with mixed backing (FN3 joins),
partial-move and fallible-Take reclaim, each marked qualified by executed evidence or named with the readiness
slice that owns it (RELATION-SOURCE-001, VIEW-PLACES-001, PLACE-LOAN-001, OWNER-INDEX-001); the FOUNDATION-8 gate
statement; `CONTEXT.md`, the roadmap's Delivery order and the lane tables hand the order to the Std rewrite
(STD-REWRITE-OWNERS-001 first). **Size** M. **Review** C/A.

### Q-4: timing gates in a quiet window
Owner: writer. E13's `explain borrow` pricing window (CO-R61, if Stage 0 carried it), the mirWork
exactness rows and the GT gate rows that touch inference, loans and MIR090 (the PERF plan's protocol); the harness
figures in `CONTEXT.md` and `CLAUDE.md` corrected to measured values (the full suite is 37-38 min at S3, not 13-16).
**Size** S-M.

### Q-5: re-pins, ledgers and the final report
Owner: writer. `roadmap/borrow-final-plan.md` and `roadmap/slices/BORROW-PRECISION-001.md` updated and
re-pinned by the census's owning script; `status/language-capabilities.json` rows with executed evidence ids from
the sprint's S3 (only); BORROW-CLOSEOUT-002's and this sprint's statuses final; the absorption ledger's every row
closed; a final report in the sprint's orchestration folder (outcome first: what landed, what the gates say, what
the Std rewrite relies on, the open owner questions). Then the final Tier C review (three surfaces: soundness of
the integrated checker against the contract; verification and trust; evidence and harness), S3 (`grants`, then
`validate -Profile stdlib-core`), `land -Rebase`. **Size** L.

## Done when

The dated record is complete, the Std rewrite's gate statement is true on origin/main, and the landing receipt is
admitted.
