# BORROW-FOUNDATION-001: finish the borrow checker (staged landing of BORROW-CLOSEOUT-002, then the foundation sprint)

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow semantics, verifiers, projection) |
| Depends on | the audit record [borrow-audit-2026-10](../assessments/borrow-audit-2026-10/README.md) and the draft [borrow contract](../../compiler/borrow-contract.md) (landed by BORROW-FINISH-PLAN-001); Stage 0 depends on the BORROW-CLOSEOUT-002 branches as they stood on 25 October 2026 (integration `c02c84907`, C1 `11692067a`, C3 `191cbf712`, C4b `693184606`, C11 `56d0e9862`, C12 `53972e580`, C78 `23701a3e0`) |
| Decisions | proposed FOUNDATION-1..FOUNDATION-8 and CONTRACT-1..CONTRACT-6 ([decision log](../../development/decision-log.md), 25 October 2026); the owner-only questions are §12 |
| Status | specified 2026-10-25 by the borrow audit; Stage 0 starts at the next Claude weekly reset (2026-10-27 20:00 UTC) under one coordinator; the Std rewrite's code sprints wait on §6 (CLOSEOUT-NEXT2 amended by FOUNDATION-8) |

Members (one spec each, with task cards a medium writer executes without design work):
[LANDING](BORROW-FOUNDATION-LANDING-001.md) (Stage 0), [CONTRACT](BORROW-FOUNDATION-CONTRACT-001.md),
[CATALOG](BORROW-FOUNDATION-CATALOG-001.md), [GENERATOR](BORROW-FOUNDATION-GENERATOR-001.md),
[VIEWED-STORAGE](BORROW-FOUNDATION-VIEWED-STORAGE-001.md), [PROVENANCE](BORROW-FOUNDATION-PROVENANCE-001.md),
[VERIFIERS](BORROW-FOUNDATION-VERIFIERS-001.md), [GATES](BORROW-FOUNDATION-GATES-001.md),
[RESIDUALS](BORROW-FOUNDATION-RESIDUALS-001.md), [QUALIFY](BORROW-FOUNDATION-QUALIFY-001.md).

## 1. Goal

A borrow checker whose defects are found by gates before a writer reports FIXED, never by an adversarial reviewer
after a merge. The sprint is judged by one question: after it, can the class of defect that produced #16-#22
(two analyses answering "which storage does this value view" with different models) or #2/#4/#7/#9/#12-#15 (a
hand-written list of IR forms missing the next form) appear again? Each class in the audit's taxonomy names the
artefact or gate that makes it impossible or immediately detected ([diagnosis §3](../assessments/borrow-audit-2026-10/10-diagnosis.md)).

## 2. The decision: (b) a staged path

**Stage 0** lands the BORROW-CLOSEOUT-002 integration as a stabilization step, with C1's #16-#22 fixes merged and
the two sprint-introduced interactions fixed. It carries the reviewed fixes for all 22 accepted-wrong-code defects
that are on origin/main today (executed on 25 October 2026: all 22 reproduce on main; the integration rejects
#1-#15; #16-#22 are fixed only on C1, [w4-defects §1](../assessments/borrow-audit-2026-10/findings/w4-defects.md)).
**Stage 1** is this sprint's foundation and the carried rows on it.

Why not finish the architecture inside the integration branch (option a): that work is weeks, not days; the
branch already diverges from main by 1,300 files; every week unlanded keeps 15 fixed defects off main and keeps
C1's seven on a main-based branch that drifts from C2's and FIX-1's rewrites of the same two files. Why not a new
sprint that subsumes CLOSEOUT-002 without landing first (option c): the same, and the reviewed fixes would be
re-reviewed against moved code. The owner's CO-R176 ("the viewed-storage unification is in-sprint, before freeze")
is honored as the first code member of Stage 1 (VIEWED-STORAGE), built against the generator that makes its
verification systematic; the alternative placement is §12's first question.

## 3. Members and what each owns

| Member | Mechanism (one owner module per judgment) | Stage, wave | Tier |
| --- | --- | --- | --- |
| LANDING | the Stage-0 landing: C1 re-merge, MIR057 and bounded-template interactions, C3/C4b/C11 merges, C12 as a Shadow station, the landing checklist, pre-check, final review, S3, land; carry records | 0 | C |
| CONTRACT | `compiler/borrow-contract.md` cemented; `language/` paragraphs; decision rows; the semantics-change checklist in the agent workflow; the reviewer surface | 1, wave 1 | C (docs) |
| CATALOG | one operation record with every column; the type-property catalog with agreement tests; the eight hand lists deleted with set-difference evidence; the operator-name gate rule | 1, wave 1 | C |
| GENERATOR | the `escape`, forwarding-chain and callable-contract families with contract-derived verdicts and the `wrong-contract` judge; value twins; S3 sample; seeded-defect runner; the pins of every audit witness | 1, wave 1 | A/C |
| VIEWED-STORAGE | `BorrowViewedStorage.fs` before inference, read by inference, loans, exports, diagnostics and MIR090; the BorrowIssue split; `BorrowPlaces` the only place walk | 1, wave 2 | C |
| PROVENANCE | callee-first access before relations; one caller default; one predicate per type-carry meaning; one closure-environment walk; one element-backing owner | 1, wave 2 | C |
| VERIFIERS | take retention owned by MIR; MIR090 in Production with the token-write sink; MIR062 disposition; every internal-error pin with a valid run twin | 1, wave 2 | C |
| GATES | the one-owner-per-judgment test; FactProducerGate core open arms to zero; the size gate extended; the per-mechanism file splits (CO-R4) | 1, waves 1-3 | C/A |
| RESIDUALS | the carried NEW rows implemented on the foundation: C5 callable environment facts, C78 nested-token retention, C2 phase 2, C6 ownership rows, C1 phase 2, C4/C4b/C9/C11 leftovers | 1, wave 3 | C |
| QUALIFY | gates G1-G15 executed on a dated tree; census closure; Std-readiness rows; the census-pinned docs re-pinned | 1, wave 4 | C |

## 4. Waves, cap and order

- **Stage 0** runs alone (one coordinator, one medium writer at a time plus xhigh reviewers, as CO-R169 set), after
  the Claude weekly reset. Muse stays stopped unless a decision row says otherwise.
- **Wave 1:** CONTRACT, CATALOG, GENERATOR, and GATES' rule tasks (A-1, A-2, written as tests that fail today and
  are allowlisted to today's counts). Three to four writers.
- **Wave 2 runs in two halves, because its cards are not file-disjoint** (the re-check's F1: `MirRelationInference.fs`
  is edited by eight cards of two members, `MirSummaryScheduler.fs` by four, `BorrowExports.fs` and
  `BorrowForwarding.fs` by two members each). **Wave 2a:** VIEWED-STORAGE (V-1..V-5) and the VERIFIERS cards that
  touch only their own files (X-2 on `MirResultOrigins.fs`, X-4, X-5); **wave 2b**, after 2a merges: PROVENANCE
  (P-1..P-7), X-1 (take retention: `MirTakeRetention.fs`, `TakeRetention.fs`, `MirCallContracts.fs`, and the
  scheduler's publishing edit, serialized after P-1) and X-3. File ownership per half: in 2a VIEWED-STORAGE owns
  `BorrowViewedStorage.fs` (new), `BorrowIssue.fs`, `MirRelationInference.fs`, `BorrowForwarding.fs`,
  `BorrowAccesses.fs`, `MirFlowVerification.fs` (its place walk) and `BorrowExports.fs`; VERIFIERS owns
  `MirResultOrigins.fs`, `MirAdmission.fs`'s station table and the mode documents. In 2b PROVENANCE owns
  `MirSummaryScheduler.fs` (P-1 first), `BorrowRecovery.fs`, `MirRelationCatalog.fs`, `MirClosureEnvironments.fs`,
  `MirStoreRecovery.fs`, `MirRelationInference.fs` (its reader edits), `BorrowExports.fs` and `BorrowForwarding.fs`;
  VERIFIERS X-1 owns the take-retention files and takes the scheduler after P-1 lands. An edit outside a member's
  files in its half is a QUESTION; two members never hold one file in one half.
- **Wave 3:** RESIDUALS (one member design at a time per owner file; R-1 and R-2 first) and GATES' splits (A-4,
  A-5, pure moves after wave 2's merges).
- **Wave 4:** QUALIFY.
- Cap: 6 writers + 2 reviewers live. Integration branch `slice/borrow-foundation-001-integration-001`, merges
  `--no-ff` in dependency order after each wave, one wave run per wave (`test -Affected`; goldens re-captured
  per wave, not deferred: the audit's second-ranked bottleneck). A member not converged at its wave's end is
  ejected (OR5) and its tasks stay open and owned; a wrong-code acceptance is never ejected.

## 5. Evidence, review and the FIXED definition

Standard evidence sets, named by the task cards:

- **E-A (focused):** build and `grants` through `machine.ps1`; the card's acceptance cells natively and with
  `BUK_RUNTIME_ORACLE=poison-quarantine-v1` in the probe's build environment; the focused test selection once
  under `BUK_VERIFY=shadow-assert` and once in Production; `check`.
- **E-B (member heavy):** the member's generator lattice slice (its families' cells, both library modes, with the
  `wrong-contract` judge) and the stack-oracle leg on cross-frame cells; the borrow-matrix sample in both library
  modes (the corpus shadow run is source-path only, so the library-mode cells are the member-level cover for a
  source-free-only move); one corpus shadow run with StdCore and dogfood; the BP-R233 rerun of every earlier probe
  set of the area (named in the card; the retired review worktrees' sets live under
  `F:/Buk/.buk/orchestration/borrow-closeout-002/archive/review-probes/<name>/.buk/rev/`, the rev-c1-4 and rev-c1-5 sets copied there on 25 October 2026, and GENERATOR G-6 pins them all) when a check is replaced or relaxed; zero
  moved verdicts outside the card's cells, every moved verdict explained in the matrix.
- **E-C (integration):** the wave run, the ledger in both modes, the goldens re-captured and classified, the full
  matrix snapshot against the Stage-0 tree with every move attributed, the architecture gates.

**FIXED means:** E-A and E-B green; the member's seeded-defect proof fires (GENERATOR G-5); MIR090 reports zero
untriaged alarms on the member head once VERIFIERS X-2 has landed; the matrix row names every cell with its
executed verdict; the design note's invariant sentence is unchanged or its change is ruled.

Review tiers follow the policy (C for borrow semantics, verifiers, projection and `language/`; A for tests,
roadmap and assessments). Every reviewer of a borrow change gets the contract's sections as its surface and
reports alignment with them, not with the writer's design note. The recheck rule: a second P1 of the same class
in one member stops route fixes; the member returns QUESTION with data and the architect re-designs (the audit's
first-ranked bottleneck was six rounds of widening lists).

What medium writers get: a task card with the invariant, the owning functions, the acceptance cells, the evidence
commands and the stop conditions; a design note for every NEW mechanism, ruled before code. What the architect
decides: every ambiguity (journaled as a ruling), every invariant change, every new fact or `.bki` step, every
precision-versus-soundness trade.

## 6. Exit gates: "borrow checker finished"

G1-G9 are the Final Borrow Checker plan's nine ([plan §2](../borrow-final-plan.md), [dated record](../assessments/borrow-qualify-001/README.md)), closed on one dated tree. The sprint adds:

| Gate | Statement | Executed by |
| --- | --- | --- |
| G10 | one owner per catalogued judgment: the architecture test names the owner of every §1.2 judgment of the contract and fails on a second definition; exception list empty | GATES A-1 |
| G11 | the operation catalog is exhaustive and the only source: every operator case has every column; no operator-name arm outside `MirModel.fs`; the eight hand lists are deleted | CATALOG K-1..K-4 |
| G12 | the escape, forwarding-chain and callable-contract lattices are green with the `wrong-contract` judge in both library modes, sampled in S3; every audit witness is a pin with its twin | GENERATOR G-1..G-4, G-6 |
| G13 | MIR090 runs in Production (or in Shadow as an S3 gate, by ruling FOUNDATION-7) with zero untriaged alarms over corpus, matrix store, Std and dogfood; a seeded-defect proof exists for every class of the audit's `defects.md`, each detected by its named gate: the viewed-storage class (#16-#22) by the escape family and the `wrong-contract` judge (MIR090 reads the same shared map and cannot see a seed in it); the forwarded-projection, storage-backing, stated-empty and retention classes by MIR090; reintroduced duplicates by the one-owner gate | VERIFIERS X-2, GENERATOR G-5 |
| G14 | zero open entries in the allowlist for the core borrow producers (`Borrow*`, `MirBorrow`, `MirRelationInference`, `MirFlowVerification`'s borrow checks) and zero hits of the denied shapes of the one-owner gate (omitted flows, predicate defaults and map defaults are invisible to the syntactic allowlist, so the gate names them by shape: `undescribedIndependent`-style `Some []` defaults, single-root `Map.ofList` tables); the size gate covers the inference and verification files | GATES A-1, A-2, A-3 |
| G15 | the contract is cemented: every routine D-item resolved, every owner-ratification row (CONTRACT-1, CONTRACT-2, CONTRACT-4, CONTRACT-6) either ratified or recorded as pending by the owner, the `language/` paragraphs landed, the checklist in the agent workflow, the reviewer surface in the review policy | CONTRACT |

The Std rewrite: STD-REWRITE-OWNERS-001 (E0b, documents) may start after Stage 0 lands; the Std code sprints start
when G1-G15 are closed on the dated tree (FOUNDATION-8; amends CLOSEOUT-NEXT2's "after BORROW-CLOSEOUT-002"). The
Std plan's readiness slices that edit borrow owner files (VIEW-PLACES-001, PLACE-LOAN-001, RELATION-SOURCE-001,
OWNER-INDEX-001; `roadmap/stdlib-rewrite-plan.md` §4) start after wave 2b has merged, each as a member of this
sprint's wave 3 or later under the one-owner gate and the contract's checklist, never beside wave 2 (QUALIFY Q-3
updates the Std plan's §4 table accordingly).

Honest limit of the gates (the re-check's F14): for the viewed-storage class, the cover after unification is one
owner plus the enumerated escape lattice with value twins and the `wrong-contract` judge; MIR090 shares that map by
design and is independent for the other classes (forwarding, storage backing, retention, stated-empty contracts).

## 7. Absorption (CO-R56)

Every open item known on 25 October 2026 is a task, merged into a task, or dropped with a recorded reason, in the
[absorption ledger](../assessments/borrow-audit-2026-10/absorption-ledger.md): the CLOSEOUT-002 spec rows and its
47-row census list, the coordinator handoff queue, the open rows of every branch (C1's two REPAIRs, C2's phase 2,
C5 (b)-(d), C6's P3s, C78 phase 3, C9's IO-1 gap, C11's WIP, C12's steps 2-5 and nine alarms, C10b's parity
ceiling), the reviews' P3s, the before-freeze list, and the seven defects #16-#22 that have no census row today.

## 8. Proposed decision rows (defaults; full text in the decision log)

| Row | Default |
| --- | --- |
| FOUNDATION-1 | staged path (b); the viewed-storage unification is the first code member of Stage 1 (amends CO-R176's placement, not its substance) |
| FOUNDATION-2 | one owner per catalogued judgment is an architecture gate (G10) |
| FOUNDATION-3 | the operation catalog is the single source of per-operation borrow behavior; an operator-name arm outside `MirModel.fs` fails the gate |
| FOUNDATION-4 | a generated cell's expected verdict derives from the contract, and `wrong-contract` (accepted with an understated contract) is a verdict class beside `wrong-code` |
| FOUNDATION-5 | take retention: MIR's derivation is the owner; the binder consumes it; MIR057 becomes the consumer's self-check or retires |
| FOUNDATION-6 | a callee-first access phase runs before relation inference (closes CO-R172's REPAIR) |
| FOUNDATION-7 | MIR090 runs in Production when its mirWork delta is at most 5% and alarms are zero; otherwise Shadow with S3 as the gate; independence is the origin dataflow, the catalog and the viewed-storage map are shared data |
| FOUNDATION-8 | the Std rewrite: E0b after Stage 0; code sprints at G15 |
| CONTRACT-1 | the soundness paragraph (contract §4) enters `language/constitution.md` (owner ratification) |
| CONTRACT-2 | delete `RetainedUntil` and `GenerationBound`; keep `NoSuspendWhileLive` (stated only) and `CrossingRequirement` (type-derived) and say so |
| CONTRACT-3 | the construct table (contract §2, w1-constructs) is normative in `language/borrowing.md` |
| CONTRACT-4 | the `.ExclusivePartition` preset is refused at a conformance until the partition proof exists |
| CONTRACT-5 | CO-R59a/CO-R96 (view-free access atoms as backing loans; stated borrows exact; the `.bki` bit) recorded as a row |
| CONTRACT-6 | the compiler-known mutable-span iterator is a compiler-owned partition in the catalog (today an exclusive loan whose items are accepted two at a time without a proof, D-27), documented beside CONTRACT-4, replaced by the partition proof |

## 9. Documents that change (by member)

- CONTRACT: `compiler/borrow-contract.md` (status draft to cemented), `compiler/borrow-solver.md` (contract-states
  table, atom list, module map's stale deferral line), `language/borrowing.md` (the construct table; EL1 and
  retention text per D-02/D-15/D-16/D-17), `language/arrays.md` (partition receiver rule), `language/iteration.md`
  (the preset), `language/constitution.md` (the promise), `language/unsafe-ffi.md` (raw-pointer carrier limit),
  `language/callables.md` and `language/failure.md` (with RESIDUALS R-1), `development/agent-workflow.md` (the
  checklist), `development/slice-review-policy.md` (the contract as the reviewer surface), `development/decision-log.md`.
- QUALIFY: `roadmap/borrow-final-plan.md` and `roadmap/slices/BORROW-PRECISION-001.md` (re-pinned),
  `roadmap/assessments/borrow-qualify-001/README.md`, `status/language-capabilities.json` (D-05),
  `roadmap/stdlib-rewrite-plan.md` §4 (the entry gate and the readiness slices' start, FOUNDATION-8).
- VERIFIERS X-6: the `.bki` relation cohort (CONTRACT-2's deletion is one format step, CO-R98).
- Every member: its matrix under `roadmap/assessments/borrow-foundation-001/members/`.

## 10. Cost and time (estimates; basis stated)

Basis: CLOSEOUT-002 ran 15 members for about 48 hours of wall clock with 69 writer and 28 reviewer instances and
consumed roughly one Claude weekly quota plus one Muse weekly quota, finding 22 defects
([w6-process D1](../assessments/borrow-audit-2026-10/findings/w6-process.md)); the harness figures: full suite 37-38
min at S3, 66-80 min as a loaded `test -Affected` under shadow-assert, matrix sample 4-5 min, parity 40 min, soak 22
min.

| Stage / wave | Writers | Wall clock | Model budget (order of magnitude) |
| --- | --- | --- | --- |
| Stage 0 | 1 medium writer serial + xhigh reviewers | 5-8 working days (L-7's six WIP items, L-8's nine alarms, L-11's 512 golden re-captures with classification, four reviewer rechecks, the pre-check and three Tier C surfaces; the C1 re-merge itself is one conflict hunk by the re-check's merge simulation) | 30-45% of one Claude weekly |
| Wave 1 | 3-4 | 5-7 days | 40-60% of one weekly |
| Wave 2a + 2b | 3 then 3 | 10-14 days (the serial chain K-1 -> V-1 -> V-2 -> V-3 -> P-5/X-2 is the critical path; the C1 writer's "about one day" priced the unification alone, before the BorrowIssue split, the reader moves and the loan-check review) | 60-90% of one weekly |
| Wave 3 | 4-6 | 10-14 days | one weekly |
| Wave 4 | 2 | 3-5 days | 20-30% of one weekly |
| Total | - | 33-48 working days: 7-10 weeks of calendar time at the cap | 3-4 Claude weekly quotas at the measured rate (about 1.5% per hour for seven writers and two to three xhigh reviewers, at 60-80% duty); Muse, if re-enabled by ruling, shifts writer hours off Claude at the cost the audit measured (compaction churn above 200k) |

## 11. Risks and stop rules

- The C1 re-merge across C2's and FIX-1's rewrites of `MirRelationInference.fs`/`BorrowIssue.fs` exceeds the
  threshold: LANDING L-1 re-implements CO-R174 on the integration instead of merging (stop condition in the card).
- rev-c1-5's recheck of `11692067a` finds a #23: Stage 0 fixes it fail-closed on the integration and GENERATOR G-1
  adds its cell; no route fix beyond the second P1 of the class.
- Precision loss when both readers move onto one model: VIEWED-STORAGE measures the valid halves first; a moved
  valid verdict is a unification defect fixed in the shared module, never in a reader.
- mirWork exactness and GT gates: every shared analysis is memoized and charged; QUALIFY measures.
- The Opus budget: Stage 0 needs three Tier C surfaces; the coordinator checks usage before each batch and keeps
  12% for the final review as CO-R169 did.
- The Std rewrite waits on G10-G15: E0b runs in parallel (FOUNDATION-8); the owner may lower the gate (§12).

## 12. Owner-only questions (a decision the plan cannot make; defaults applied if unanswered after 48 hours)

1. **Placement of the viewed-storage unification.** CO-R176 placed it inside CLOSEOUT-002 before freeze. The plan
   places it first in Stage 1 (FOUNDATION-1) so that the generator verifies it. Cost of the alternative: +2 to
   +4 days before main carries the 22 fixes, verification by the existing 520 reviewer probes only. Default: Stage 1.
2. **Std rewrite entry.** FOUNDATION-8 lets the docs slice E0b start after Stage 0 and holds the code sprints to
   G15. The alternative, starting Std code after Stage 0, puts the rewrite on a checker with two producers for Q1
   and no systematic generator; the audit found that is how the 22 defects were accepted. Default: G15.
