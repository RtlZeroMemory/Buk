# BORROW-FOUNDATION-001: finish the borrow checker (staged landing of BORROW-CLOSEOUT-002, then the foundation sprint)

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow semantics, verifiers, projection) |
| Depends on | the audit record [borrow-audit-2026-10](../assessments/borrow-audit-2026-10/README.md) and the draft [borrow contract](../../compiler/borrow-contract.md) (landed by BORROW-FINISH-PLAN-001); Stage 0 depends on the BORROW-CLOSEOUT-002 branches as they stood on 25 October 2026 (integration `c02c84907`, C1 `11692067a`, C3 `191cbf712`, C4b `693184606`, C11 `56d0e9862`, C12 `53972e580`, C78 `23701a3e0`) |
| Decisions | FOUNDATION-1..FOUNDATION-9 and CONTRACT-1..CONTRACT-6 ([decision log](../../development/decision-log.md)); FOUNDATION-1 (staged path, unification first in Stage 1), FOUNDATION-8 as amended (Std code at qualification T, §6) and FOUNDATION-9 (serial execution) decided by the owner 2026-10-26; CONTRACT-4/CONTRACT-6 fail-closed defaults owner-directed 2026-10-26 and in force without ratification; no row in this sprint auto-ratifies |
| Status | specified 2026-10-25 by the borrow audit; amended 2026-10-26 (Muse re-verification of PR #86: serial execution, harness strictness fixes landed with the plan, Std gate split, replication gate L-0); execution is serial under one coordinator (§4); the full Std rewrite starts at qualification T (§6), not at G15 |

Members (one spec each, with task cards one writer-run executes without design work):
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

Why not finish the architecture inside the integration branch (option a): that work is many serial cards, not
one landing; the branch already diverges from main by 1,300 files; every unlanded card keeps 15 fixed defects off
main and keeps C1's seven on a main-based branch that drifts from C2's and FIX-1's rewrites of the same two files.
Why not a new sprint that subsumes CLOSEOUT-002 without landing first (option c): the same, and the reviewed
fixes would be re-reviewed against moved code. The owner's CO-R176 ("the viewed-storage unification is
in-sprint, before freeze"; text imported into the decision log by BORROW-FINISH-PLAN-001) is honored in substance
as the first code member of Stage 1 (VIEWED-STORAGE), built against the generator that makes its verification
systematic. Placement decided by the owner 2026-10-26 (FOUNDATION-1); §12 records the decision, it is not an
open default.

**Replication gate (L-0, before Stage 0).** The 22-defect record was executed by the audit author alone, with
probes outside any diff. Stage 0 does not start until a writer who did not author the audit re-executes all 41
witnesses on main, the integration and C1 in both library modes and pins every reproducing defect in-tree (fail
pin + unsafe twin + valid run twin; value-discriminating twins where the heap oracle is blind). A witness that
does not reproduce corrects the audit record and the 22-count first. Cost: 1 writer-run + 1 reviewer-run, no S3.

## 3. Members and what each owns

| Member | Mechanism (one owner module per judgment) | Serial step (§4) | Tier |
| --- | --- | --- | --- |
| LANDING | L-0 replication, then the Stage-0 landing: C1 re-merge, MIR057 and bounded-template interactions, C3/C4b/C11 merges, C12 as a Shadow station, CONTRACT-4 conformance refusal, the landing checklist, pre-check, final review, S3, land; carry records | S0 | C |
| CONTRACT | `compiler/borrow-contract.md` cemented; `language/` paragraphs; decision rows; the semantics-change checklist in the agent workflow; the reviewer surface | S1 | C (docs) |
| CATALOG | S2 subset: every operation yielding a MutView/token/element-view gets a row, a new op without one fails `check`; S3: the eight hand lists deleted in three batches; S6 K-7 completion: every remaining operation decided, the undecided budget at zero; type-property agreement tests, the operator-name gate rule | S2, S3, S6 | C |
| GENERATOR | the `escape`, forwarding-chain and callable-contract families with contract-derived verdicts and the `wrong-contract` judge; value twins; S3 sample; seeded-defect runner; the pins of every audit witness | S3 | A/C |
| VIEWED-STORAGE | `BorrowViewedStorage.fs` before inference, read by inference, loans, exports, diagnostics and MIR090; the BorrowIssue split; `BorrowPlaces` the only place walk; PROVENANCE P-1 (callee-first access, soundness) lands inside this step | S4 | C |
| PROVENANCE | one caller default; one predicate per type-carry meaning; one closure-environment walk; one element-backing owner (P-1 is in S4) | S5 | C |
| VERIFIERS | take retention owned by MIR; MIR090 with the token-write sink (second consumer of the one owner for viewed storage, independent elsewhere, §6); MIR062 disposition; every internal-error pin with a valid run twin | S6 | C |
| GATES | the one-owner-per-judgment test; FactProducerGate core open arms to zero; the size gate extended; the per-mechanism file splits (CO-R4) | S2 rules, S7 splits | C/A |
| QUALIFY (T) | dated supported-scope qualification T: soundness 0, ICE 0, generator green, Shadow MIR090 zero untriaged, authentic S3 (§6); the full Std rewrite starts here | S8 | C |
| RESIDUALS | the carried NEW rows implemented on the foundation: C5 callable environment facts, C78 nested-token retention, C2 phase 2, C6 ownership rows, C1 phase 2, C4/C4b/C9/C11 leftovers; after T, pull-driven by named Std consumers, one card at a time | S9 | C |
| QUALIFY (full) | gates G1-G16 executed on a dated tree; census closure; Std-readiness rows; the census-pinned docs re-pinned | S10 | C |

## 4. Serial execution (FOUNDATION-9, owner-decided 2026-10-26)

One writer, one batch at a time (below). No waves, no wave runs, no end-of-wave re-pins. Landing target per step:
Stage 0 (S0) executes its cards serially on the Stage-0 integration branch — its intermediate states are
deliberately not landable on main (L-0 pins reproducing wrong-code before fixes exist; L-1 leaves the MIR057
internal error for L-3) — and lands once, reviewed, at L-13/L-14. From E0b (S1) onward every card lands on
`origin/main` through the ordinary slice flow (`slice-start`, `check`, one review, `validate`,
`land -Rebase`) before the next batch starts; no batch from S1 on may carry a known-red acceptance state onto
main. This sprint is a scoped exemption from OR1's integration-branch default; OR1 is unchanged for
independent work (the Std rewrite's packages, §6).

Why serial, from CLOSEOUT-002's measured record (W6): the integration writer alone took 19.5% of writer time;
13 of 30 merge rows conflicted; five interaction defects arrived through clean auto-merges; the critical path
(K-1 → V-1 → V-2 → V-3 → P-5/X-2) was serial anyway; the fastest defect closure ran one writer plus one
reviewer. The cards are not file-disjoint (`MirRelationInference.fs` is edited by cards of five members,
`BorrowIssue.fs` and `BorrowForwarding.fs` by four each), so parallel writers buy merge defects, not speed.

The only parallelism kept: (a) one reviewer-run on the previous landed batch while the writer starts the next —
findings return as the next batch's first input or as a fix card inserted at the head of the queue; (b) long
measurement runs (full generated families, matrix snapshot, soak) in the background at full machine power.

Writer/reviewer mechanics: cards are the specification and verification units; **landings are batches**.
One fresh writer-run executes one batch (below): a bounded context of consecutive cards sharing owner files
and one mechanism, on one slice branch, with one commit per card, E-A per card inside the batch, E-B and one
review and one S3 at the batch end. Batch budget: at most 1 L + 1 M, or 3 M, or 4-5 S (pure-move batches may
pair two Ls: their proof is zero moved verdicts, not judgment). Core cards (V-1, V-2, X-2, X-1 at L; V-3 at M on the critical path) and
every Stage-0 merge stay solo landings (the final Stage-0 `land -Rebase` at L-13/L-14 is the landing itself,
not a merge under this rule). Stage-0 "landings" below and in §10 mean batch segments on the integration
branch; Stage 0 still lands on main exactly once. No batch crosses a ◆ checkpoint, a design-note/QUESTION boundary or a
`.bki` format step. A batch whose card fails E-A/E-B stops at that card: land the clear prefix, the rest
re-queues at the head. One binding brief per role plus the batch's cards, nothing else; never rotate
mid-batch (~200k-400k context guide by budget); reviewers at the highest effort for semantics surfaces until
GENERATOR lands (reviewers are the only effective defect finder until then, W6); core batches get the
strongest available writer or the architect writes them directly — the cards' acceptance cells are the
protection, not the writer's effort level. A QUESTION blocks the serial chain until the architect rules;
there is no timed auto-apply. A card not converged after its review stops the chain (OR5 restated at card
level: split the card, land the clear part, the rest becomes a new card at the head of the queue); a
wrong-code acceptance is never deferred past its card.

File sequence (single writer, in card order; an edit outside the card's named files is a QUESTION):
VIEWED-STORAGE cards own `BorrowViewedStorage.fs` (new), `BorrowIssue.fs`, `MirRelationInference.fs`,
`BorrowForwarding.fs`, `BorrowAccesses.fs`, `MirFlowVerification.fs` (its place walk); PROVENANCE then takes
`MirSummaryScheduler.fs` (P-1 first, inside S4), `BorrowRecovery.fs`, `MirRelationCatalog.fs`,
`MirClosureEnvironments.fs`, `MirStoreRecovery.fs` and its reader edits; VERIFIERS owns
`MirResultOrigins.fs`, `MirAdmission.fs`'s station table, the take-retention files (`MirTakeRetention.fs`,
`TakeRetention.fs`, `MirCallContracts.fs`, X-1 after P-1) and the mode documents. `BorrowExports.fs` belongs
to PROVENANCE/VERIFIERS cards only (V-2 has no `viewedPlace` readers there).

Total serial order (86 sprint cards to S10 plus E0b, an existing docs slice; A-4 is checkpoint duty inside its member, not a landing card; `◆` = checkpoint: `test -Affected` + A-4 floor + goldens re-captured via
`buk.ps1 goldens`, never deferred — the audit's second-ranked bottleneck):

`H-1 → H-2 → H-3 ◆ → L-0 → L-1 → L-2 → L-3 → L-4 → L-4b → L-5 → L-6 → L-7 → L-8 → L-9 → L-10(close) → L-11 →
L-12 → L-13 → L-14 ◆S0 (Stage-0 cards serial on the integration branch; L-14 is the one landing) →
E0b (STD-REWRITE-OWNERS-001, docs; an existing slice, not a sprint card) → Q-0 → C-1 → C-2 → C-3 → C-4 → C-5 ◆S1 → K-1(subset) → K-2 → A-1 → K-4 ◆S2 → G-0 →
G-1 → G-2 → G-6 → G-3 → G-4 → K-3.1 → K-3.2 → K-3.3 → K-3.4 → K-3.5 → K-3.6 → K-3.7 → K-3.9 → K-5 ◆S3 (K-3's
eight list deletions in three batches; sub-task 8 is V-2) → V-1 → V-2 → V-3 → V-4 → V-5 → P-1 ◆S4 → P-2 → P-3 → P-4 → P-5 → P-6 → P-7 ◆S5 →
G-5a → X-4 → X-2 → G-5b → K-6 → K-7 → X-1 → X-6 → X-3 → X-5 ◆S6 → A-3 → A-5 → A-2(close) ◆S7 →
Q-1(T) ◆S8=T: full Std rewrite starts → R-1 → R-2 → R-3 → R-4 → R-5 → R-6 → R-7 → R-8a → R-8b → R-8c → R-9
(pull-driven by Std after T) ◆S9 → G-7 → Q-2 → Q-3 → Q-4 → Q-5 ◆S10`

Batches (each `[…]` is one writer-run, one review, one landing; unlisted cards are solo landings;
46 landings to T for 70 sprint cards + E0b (A-4 is checkpoint duty, not a landing card), 32 of them after Stage 0):

`[H-1 H-2 H-3] ◆ | L-0 | L-1 | L-2 | L-3 | L-4 | L-4b | L-5 | L-6 | L-7 | L-8 | [L-9 L-10] | [L-11 L-12] |
[L-13 L-14] ◆S0 | E0b | Q-0 | [C-1 C-2] | [C-3 C-4] | C-5 ◆S1 | [K-1 K-2] | [A-1 K-4] ◆S2 |
G-0 | [G-1] | [G-2 G-6] | [G-3 G-4] | [K-3.1 K-3.2] | [K-3.3 K-3.4 K-3.5] | [K-3.6 K-3.7 K-3.9] | K-5 ◆S3 |
V-1 | V-2 | V-3 | [V-4 V-5] | P-1 ◆S4 | [P-2 P-3] | [P-4 P-5] | [P-6 P-7] ◆S5 |
[G-5a X-4] | X-2 | [G-5b K-6] | K-7 | X-1 | [X-6 X-3 X-5] ◆S6 | [A-3 A-5] | A-2(close) ◆S7 | Q-1 ◆S8=T |
R-* (solo by default after T; batch only cards one Std trigger pulls together, same budget) ◆S9 |
[G-7 Q-2] | [Q-3 Q-4] | Q-5 ◆S10`

H-1..H-3 are the residual harness cards specified in
[BORROW-FINISH-PLAN-001](BORROW-FINISH-PLAN-001.md) (semantic golden classifier, work-count hash split,
ExplainBorrow text structure); the mechanical harness fixes land with that slice itself, before H-1.
Dependency fixes applied in this order: the G-5↔X-2 cycle is split into G-5a (non-MIR090 seeds, before X-2)
and G-5b (MIR090 seeds, after X-2); K-3 sub-task 8 (`valueViews` deletion) is owned by V-2; K-6 is the HIR
mapping only and X-1 owns the disposition-copy deletion; the five cards sharing one `.bki` format step
(X-1, X-6, R-1, R-3, R-5) state their step explicitly in their cards.

## 5. Evidence, review and the FIXED definition

Standard evidence sets, named by the task cards:

- **E-A (focused):** build and `grants` at full machine power (no external processor cap on any run of this
  sprint); the card's acceptance cells natively and with
  `BUK_RUNTIME_ORACLE=poison-quarantine-v1` in the probe's build environment; the focused test selection once
  in Production (`shadow-assert` runs at S3 only, per the harness routing — inner-loop runs never set it);
  `check` (the hygiene pre-gate: whitespace, pins and records are green before any reviewer sees the card).
- **E-B (batch heavy, measured per commit):** each card's generator lattice slice (its families' cells, both library modes, with the
  `wrong-contract` judge) and the stack-oracle leg on cross-frame cells; the borrow-matrix sample in both library
  modes (the corpus shadow run is source-path only, so the library-mode cells are the member-level cover for a
  source-free-only move); one corpus shadow run with StdCore and dogfood; the BP-R233 rerun of every earlier probe
  set of the area (named in the card; the retired review worktrees' sets live under
  `F:/Buk/.buk/orchestration/borrow-closeout-002/archive/review-probes/<name>/.buk/rev/`, the rev-c1-4 and rev-c1-5 sets copied there on 25 October 2026, and GENERATOR G-6 pins them all) when a check is replaced or relaxed; zero
  moved verdicts outside the union of the batch's cells, measured at each card's own commit so a zero-move
  card (V-4, V-5) is never masked by a later card in its batch, every moved verdict explained in the matrix.
- **E-C (checkpoint, at each ◆ in §4):** `test -Affected` (full suite only at S0 and T freezes), the ledger in
  both modes, the goldens re-captured and classified by `buk.ps1 goldens` in the same checkpoint (never
  carried), the full matrix snapshot against the Stage-0 tree with every move attributed at S4-close and
  S10, the architecture gates.

**FIXED means:** E-A and E-B green; the card's seeded-defect proof fires (GENERATOR G-5a/G-5b — for the
viewed-storage class the catching gate is the generator, demonstrated on a seeded defect, not MIR090); MIR090
reports zero untriaged alarms on the card head once VERIFIERS X-2 has landed (Shadow/S3 gate, §6); the matrix
row names every cell with its executed verdict; the design note's invariant sentence is unchanged or its
change is ruled. **Blocking rule:** only a P1 (wrong code, internal error, mode disagreement) blocks FIXED;
P2/P3 findings land with the card and open a follow-up card — 8 of 25 CLOSEOUT-002 blocks carried no P1 and
each cost a round plus a recheck (W6).

Review tiers follow the policy (C for borrow semantics, verifiers, projection and `language/`; A for tests,
roadmap and assessments). Every reviewer of a borrow change gets the contract's sections as its surface and
reports alignment with them, not with the writer's design note. The recheck rule: a second P1 of the same class
in one member stops route fixes; the member returns QUESTION with data and the architect re-designs (the audit's
first-ranked bottleneck was six rounds of widening lists). Rechecks are delta-scoped and resume the same
reviewer-run.

What the writer-run gets: a task card with the invariant, the owning functions, the acceptance cells, the evidence
commands and the stop conditions; a design note for every NEW mechanism, ruled before code. What the architect
decides: every ambiguity (journaled as a ruling), every invariant change, every new fact or `.bki` step, every
precision-versus-soundness trade.

## 6. Exit gates: "borrow checker finished"

G1-G9 are the Final Borrow Checker plan's nine ([plan §2](../borrow-final-plan.md), [dated record](../assessments/borrow-qualify-001/README.md)), closed on one dated tree. The sprint adds:

| Gate | Statement | Executed by |
| --- | --- | --- |
| G10 | one owner per catalogued judgment: the architecture test names the owner of every §1.2 judgment of the contract and fails on a second definition; exception list empty | GATES A-1 |
| G11 | the operation catalog is exhaustive and the only source: every operator case has every column; no operator-name arm outside `MirModel.fs`; the eight hand lists are deleted | CATALOG K-1..K-7 |
| G12 | the escape, forwarding-chain and callable-contract lattices are green with the `wrong-contract` judge in both library modes, sampled in S3; every audit witness is a pin with its twin | GENERATOR G-1..G-4, G-6 |
| G13 | MIR090 runs in Shadow as an S3 gate by default (FOUNDATION-7 as amended; enabling Production needs a new decision row with the mirWork and zero-alarm evidence) with zero untriaged alarms over corpus, matrix store, Std and dogfood; for the viewed-storage class MIR090 is a second consumer of the one owner, not an independent verifier; a seeded-defect proof exists for every class of the audit's `defects.md`, each detected by its named gate: the viewed-storage class (#16-#22) by the escape family and the `wrong-contract` judge, demonstrated on a seeded viewed-storage defect (MIR090 reads the same shared map and cannot see a seed in it); the forwarded-projection, storage-backing, stated-empty and retention classes by MIR090; reintroduced duplicates by the one-owner gate | VERIFIERS X-2, GENERATOR G-5a/G-5b |
| G14 | zero open entries in the allowlist for the core borrow producers (`Borrow*`, `MirBorrow`, `MirRelationInference`, `MirFlowVerification`'s borrow checks) and zero hits of the denied shapes of the one-owner gate (omitted flows, predicate defaults and map defaults are invisible to the syntactic allowlist, so the gate names them by shape: `undescribedIndependent`-style `Some []` defaults, single-root `Map.ofList` tables); the size gate covers the inference and verification files | GATES A-1, A-2, A-3 |
| G15 | the contract is cemented: every routine D-item resolved; CONTRACT-4 and CONTRACT-6 fail-closed defaults in force without ratification (a refusal needs no permission; lifting one does); CONTRACT-1/CONTRACT-2 ratified or recorded as owner-pending; the `language/` paragraphs landed, the checklist in the agent workflow, the reviewer surface in the review policy | CONTRACT |
| G16 | the churn rule holds from qualification T onward: a new accepted-wrong-code or internal error reopens qualification automatically; a new false rejection does not — it enters the census residual partition with a REPAIR/NEW verdict, an owner and a named Std trigger; per-checkpoint churn (golden re-captures + moved verdicts, GATES A-4) stays inside its floor; capacity ceilings (derived-write join limits, the mixed Change+Look contract drop) are named limitations of the supported scope, and no card raises one without a BP-R233 full probe-set rerun | GATES A-4, QUALIFY Q-1/Q-2 |

**Qualification T (S8, the Std gate).** A dated tree with: L-0 replication closed and Stage 0 landed (no known
accepted-wrong-code, no internal error); G10-G14 green; the generator lattices green in both library modes
(G12); Shadow MIR090 zero untriaged (G13); one authentic S3 `stdlib-core` receipt; the supported-scope
statement naming every exclusion (FFI trust D-28 until its owner lands it, capacity ceilings, deferred
facilities) and `status/language-capabilities.json` scoped to exactly that statement. Full close is G1-G16
at S10.

The Std rewrite (FOUNDATION-8 as amended; owner-decided 2026-10-26; amends CLOSEOUT-NEXT2): the Std is fully
rewritten, and the rewrite starts at T. STD-REWRITE-OWNERS-001 (E0b, documents) is serialized after Stage 0,
before CONTRACT. Std code starts at T — explicitly not after RESIDUALS: RESIDUALS rows are fail-closed
precision, and after T each is pull-driven by a named Std consumer as an ordinary serial card (S9). From T,
Std packages are independent work and return to the ordinary OR1 flow (parallel packages, integration branch
where they share owners); borrow-owner files stay serial under this sprint until S10. The Std plan's readiness
slices that edit borrow owner files (VIEW-PLACES-001, PLACE-LOAN-001, RELATION-SOURCE-001, OWNER-INDEX-001;
`roadmap/stdlib-rewrite-plan.md` §4) start after P-7/X-1 land, serialized in this sprint's queue under the
one-owner gate and the contract's checklist (QUALIFY Q-3 updates the Std plan's §4 table at T).

Honest limit of the gates (the re-check's F14): for the viewed-storage class, the cover after unification is one
owner plus the enumerated escape lattice with value twins and the `wrong-contract` judge; MIR090 shares that map by
design and is independent for the other classes (forwarding, storage backing, retention, stated-empty contracts).

## 7. Absorption (CO-R56)

Every open item known on 25 October 2026 is a task, merged into a task, or dropped with a recorded reason, in the
[absorption ledger](../assessments/borrow-audit-2026-10/absorption-ledger.md): the CLOSEOUT-002 spec rows and its
47-row census list, the coordinator handoff queue, the open rows of every branch (C1's two REPAIRs, C2's phase 2,
C5 (b)-(d), C6's P3s, C78 phase 3, C9's IO-1 gap, C11's WIP, C12's steps 2-5 and nine alarms, C10b's parity
ceiling), the reviews' P3s, the before-freeze list, and the seven defects #16-#22 that have no census row today.

## 8. Decision rows (decided and proposed; full text and statuses in the decision log)

| Row | Default |
| --- | --- |
| FOUNDATION-1 | staged path (b); the viewed-storage unification is the first code member of Stage 1 (amends CO-R176's placement, not its substance) |
| FOUNDATION-2 | one owner per catalogued judgment is an architecture gate (G10) |
| FOUNDATION-3 | the operation catalog is the single source of per-operation borrow behavior; an operator-name arm outside `MirModel.fs` fails the gate |
| FOUNDATION-4 | a generated cell's expected verdict derives from the contract, and `wrong-contract` (accepted with an understated contract) is a verdict class beside `wrong-code` |
| FOUNDATION-5 | take retention: MIR's derivation is the owner; the binder consumes it; MIR057 becomes the consumer's self-check or retires |
| FOUNDATION-6 | a callee-first access phase runs before relation inference (closes CO-R172's REPAIR) |
| FOUNDATION-7 | MIR090 runs in Shadow with S3 as the gate by default; enabling Production needs a new decision row (mirWork delta and zero alarms as its evidence); independence is the origin dataflow for the forwarding/backing/retention classes, the catalog and the viewed-storage map are shared data it consumes |
| FOUNDATION-8 | the Std rewrite (full): E0b serialized after Stage 0; Std code at qualification T (§6), not at G15; RESIDUALS pull-driven by Std after T (owner-decided 2026-10-26) |
| FOUNDATION-9 | serial execution for this sprint: one writer, cards landed in bounded-context batches onto `origin/main` through the ordinary slice flow (Stage 0 once from its integration branch); scoped exemption from OR1, which is unchanged for independent work (owner-decided 2026-10-26) |
| CONTRACT-1 | the soundness paragraph (contract §4) enters `language/constitution.md` (owner ratification) |
| CONTRACT-2 | delete `RetainedUntil` and `GenerationBound`; keep `NoSuspendWhileLive` (stated only) and `CrossingRequirement` (type-derived) and say so |
| CONTRACT-3 | the construct table (contract §2, w1-constructs) is normative in `language/borrowing.md` |
| CONTRACT-4 | the `.ExclusivePartition` preset is refused at a conformance until the partition proof exists; the refusal is code in Stage 0 (LANDING L-4b), in force without ratification |
| CONTRACT-5 | CO-R59a/CO-R96 (view-free access atoms as backing loans; stated borrows exact; the `.bki` bit) recorded as a row |
| CONTRACT-6 | until the partition proof exists, the compiler-known mutable-span iterator's two-live-items acceptance is a trusted compiler-owned partition with a conformance alarm (documented beside CONTRACT-4 as trusted, not as settled safe semantics; the catalog row names the trust, GENERATOR pins the D-27 cell); the proof (CORE-ITER-PARTITION-001) replaces the trust |

## 9. Documents that change (by member)

- CONTRACT: `compiler/borrow-contract.md` (status draft to cemented), `compiler/borrow-solver.md` (contract-states
  table, atom list, module map's stale deferral line), `language/borrowing.md` (the construct table; EL1 and
  retention text per D-02/D-15/D-16/D-17), `language/arrays.md` (partition receiver rule), `language/iteration.md`
  (the preset), `language/constitution.md` (the promise), `language/unsafe-ffi.md` (raw-pointer carrier limit),
  `language/callables.md` and `language/failure.md` (with RESIDUALS R-1), `development/agent-workflow.md` (the
  checklist), `development/slice-review-policy.md` (the contract as the reviewer surface), `development/decision-log.md`.
- QUALIFY: `roadmap/borrow-final-plan.md` and `roadmap/slices/BORROW-PRECISION-001.md` (re-pinned),
  `roadmap/assessments/borrow-qualify-001/README.md`, `status/language-capabilities.json` (D-05; scoped to
  the supported-scope statement already at T, §6),
  `roadmap/stdlib-rewrite-plan.md` §4 (entry at T and the readiness slices' start, FOUNDATION-8 as amended).
- VERIFIERS X-6: the `.bki` relation cohort (CONTRACT-2's deletion is one format step, CO-R98).
- Every member: its matrix under `roadmap/assessments/borrow-foundation-001/members/`.

## 10. Cost in agentic units (estimates; basis stated)

Units: one **writer-run** = one fresh writer executing one batch (one commit per card inside it; cards
carry Size S/M/L and the batch budget is §4's); one **reviewer-run** = one review or delta recheck;
**compute** = machine minutes at full power.
No human-calendar estimates: throughput is runs per quota window, which the coordinator sizes (§4). Measured
compute (W6): S3 full suite 37-38 min; matrix sample 4-5 min; parity 40 min; soak 22 min. History, not a
basis: CLOSEOUT-002 spent 69 writer instances + 28 reviewer instances to *find* 22 defects without closing
([w6-process D1](../assessments/borrow-audit-2026-10/findings/w6-process.md)) — its cost driver was rounds,
rotations and integration, all removed by §4.

| Serial step | Cards (landings) | Writer-runs | Reviewer-runs | S3 runs (compute) |
| --- | --- | --- | --- | --- |
| H (harness residuals, one golden-machinery batch) | 3 (1) | 1-2 | 4 (1 batch + 3 H-close surfaces) | 1 building |
| S0 Stage 0 (incl. L-0 replication, L-4b) | 16 (13) | 13-17 (merges stay solo; L-11's 512 golden re-captures run through `buk.ps1 goldens` classification; the C1 re-merge is one conflict hunk by merge simulation) | 13 + 3 final Tier-C surfaces | 1 full at freeze (integration-branch cards need no per-card S3) |
| E0b + S1 CONTRACT (+Q-0) | 7 (5) | 5 | 5 | docs profile (seconds) |
| S2 CATALOG subset + GATES rules | 4 (2) | 2-3 | 2 | 2 building |
| S3 GENERATOR + G-4 + K-3.1-K-3.9 + K-5 | 15 (8) | 8-10 | 8 | 7 building + G-0 docs profile |
| S4 VIEWED-STORAGE + P-1 (critical path K-1 → V-1 → V-2 → V-3, solo) | 6 (5) | 5-7 | 5 (highest effort) | 5 building |
| S5 PROVENANCE rest | 6 (3) | 3-4 | 3 | 3 building |
| S6 VERIFIERS + G-5a/G-5b/K-6/K-7 | 10 (6) | 6-8 | 6 | 6 building |
| S7 GATES close | 3 (2) | 2 | 2 | 2 building |
| S8 = T (Std rewrite starts) | 1 (1) | 1-2 | 3 surfaces | 1 full + snapshot + soak + parity (≈100 min) |
| S9 RESIDUALS (Std-pull after T, solo by default) | 11 (11) | 11-16 | 11 | 11 building |
| S10 full QUALIFY G1-G16 | 5 (3) | 3-4 | 3 + 3 surfaces | 1 full set (≈100 min) |
| **Total to T (S8)** | **71 cards, 46 landings (incl. E0b)** | **≈46-60 writer-runs** | **54 reviewer-runs** | **26 building S3 + 2 full freezes** |
| **Total to S10** | **87 cards, 60 landings (incl. E0b)** | **≈60-80 writer-runs** | **71 reviewer-runs** | **≈37 building S3 + 3 full freezes** |

Each building S3 is 37-38 compute-minutes on the single S3 slot; serial landings never queue behind another
member of this sprint. Fix-round allowance is inside the run ranges: the second-P1 rule (§5) converts a
further route-fix round into a re-design QUESTION instead of more runs.

## 11. Risks and stop rules

- The C1 re-merge across C2's and FIX-1's rewrites of `MirRelationInference.fs`/`BorrowIssue.fs` exceeds the
  threshold: LANDING L-1 re-implements CO-R174 on the integration instead of merging (stop condition in the card).
- rev-c1-5's recheck of `11692067a` finds a #23: Stage 0 fixes it fail-closed on the integration and GENERATOR G-1
  adds its cell; no route fix beyond the second P1 of the class.
- Precision loss when both readers move onto one model: VIEWED-STORAGE measures the valid halves first; a moved
  valid verdict is a unification defect fixed in the shared module, never in a reader.
- mirWork exactness and GT gates: every shared analysis is memoized and charged; QUALIFY measures.
- Reviewer budget: Stage 0 and T each need three Tier C surfaces; the coordinator reserves reviewer-runs for
  them when sizing a quota window (§4) instead of discovering the shortfall at freeze.
- The Std rewrite waits on T only (§6): if a RESIDUALS row blocks a named Std package after T, its card jumps
  to the head of the S9 queue; it never re-gates packages that do not need it.

## 12. Owner decisions (recorded 2026-10-26; nothing in this sprint auto-ratifies)

1. **Placement of the viewed-storage unification — decided: Stage 1 first code member (FOUNDATION-1).** CO-R176
   placed it inside CLOSEOUT-002 before freeze; its substance is kept, its placement amended so the generator
   verifies it. The rejected alternative (inside Stage 0) cost +2 to +4 writer-runs before main carries the 22
   fixes, verified by the existing reviewer probes only.
2. **Std rewrite entry — decided: qualification T (FOUNDATION-8 as amended).** E0b serialized after Stage 0;
   Std code at T; RESIDUALS pull-driven after T. Starting Std code at Stage 0 was rejected: it puts the full
   rewrite on a checker with two producers for Q1 and no systematic generator, which is how the 22 defects
   were accepted.
3. **Serial execution — decided (FOUNDATION-9, §4).** Harness strictness fixes land with the plan itself
   (BORROW-FINISH-PLAN-001), residual harness cards H-1..H-3 run first in the serial queue.
4. **Still owner-pending (recorded, not defaulted):** CONTRACT-1 (constitution text) and CONTRACT-2 (public
   algebra deletion) need explicit ratification before their cards land; CONTRACT-4/CONTRACT-6 fail-closed
   defaults are owner-directed and in force meanwhile (§6 G15).
