# Final Borrow Checker plan

**Accepted, 13 October 2026 (BORROW-FINAL-PLAN-001). The owner ratified
decisions FN1–FN7 the same day, after the consolidated Claude, GPT Astra and
Codex reviews of the proposal (§9). This plan is delivery step #2 in the
[roadmap](roadmap.md). It started when PERF-PARALLEL-001 landed, and the Std
rewrite builds on its result.**

**Landed.** Sprints 1-5 are on `origin/main`: BORROW-CORE-001 at `6560eba58`,
Sprints 3-5 at `819d2461c` via [PR #85](https://github.com/RtlZeroMemory/Buk/pull/85)
([BORROW-FINAL-INTEGRATION-001](slices/BORROW-FINAL-INTEGRATION-001.md)). The
[dated record](assessments/borrow-qualify-001/README.md) holds the exit gates
(all open; no qualification claimed), their executed results and the named
limits. Next:
[BORROW-CLOSEOUT-002](slices/BORROW-CLOSEOUT-002.md), then the Std rewrite
(decision CLOSEOUT-NEXT2).

The owner's order is: compiler performance first, then a stabilised borrow
checker, then the Std rewrite on top of it. This plan is the middle step.
Every sprint is driven by evidence: each task names the audit claim, census
row or bug stub it closes. The evidence is in the
[audit assessment](assessments/borrow-final-plan-001/README.md), the
[Claims Register](assessments/borrow-final-plan-001/claims-register.md)
(claims `C01`–`C34`) and the [retained probes](assessments/borrow-final-plan-001/probes.md).

This plan owns the sprint order, the exit gates, the census partition, the
disposition of prior borrow work, the decisions and the risk rules. Each
sprint's spec owns its tasks, acceptance and test plan:

| Sprint | Slice | Theme |
| --- | --- | --- |
| 1 | [BORROW-BASELINE-001](slices/BORROW-BASELINE-001.md) | Measure: three censuses, the gate table, a memory-error oracle, benchmarks and truth repairs. No verdict changes |
| 2 | [BORROW-CORE-001](slices/BORROW-CORE-001.md) | A sound, total core: solver contract, dead machinery deleted, located budgets, metered work, exits and claims, no internal errors on borrow paths, fuzz targets |
| 3 | [BORROW-WITNESS-001](slices/BORROW-WITNESS-001.md) | Diagnostics that keep their witnesses, advice that works, safe fixes, structured-output parity and `explain borrow` |
| 4 | [BORROW-PRECISION-001](slices/BORROW-PRECISION-001.md) | Close the programme-owned false rejections and ownership gaps; BA11; Replace (FN2); the boundary-join gate and ratified joins (FN3) |
| 5 | [BORROW-QUALIFY-001](slices/BORROW-QUALIFY-001.md) | Source-free parity oracle, forgery breadth, trusted-base inventory and the dated qualification |

```text
PERF-PARALLEL-001 ── 1 ── 2 ── 3 ── 4 ── 5 ── BORROW-CLOSEOUT-002 ── Std rewrite
```

**How the sprints run.**
- They run in sequence. Each sprint's gates are measured on the landed result
  of the one before.
- Each sprint is one bundle in the roadmap's sense. Its members are implemented
  in parallel worktrees and merged `--no-ff`, in dependency order, onto one
  `slice/<sprint>-integration-001` branch
  ([orchestration](../development/orchestration.md)). The sprint then gets one
  final Tier-C review, one S3 and one landing. Each retained member keeps its
  assigned acceptance and is marked landed with the sprint. Ejected members
  remain open under §8 and are never reported as passed or landed.
- While the sprints run, nothing else takes lane C's compiler owners or the S3
  slot. Docs-only work may run alongside.
- The owner may admit one urgent non-programme slice between two sprints (for
  example BUILD-FFI-TREATY-001, the possible trust gap). Its landing triggers
  the census refresh rule (§8).

**Indicative size.** The sizes below are not gates. At the performance
programme's pace of about one sprint per working day, expect:
- Sprint 1: about 1 day.
- Sprint 2: 2–3 days.
- Sprint 3: 1–2 days.
- Sprint 4: 2–3 days, plus the FN3 stage-2 checkpoint.
- Sprint 5: 1–2 days.

In total that is roughly two working weeks. The original proposal had 16
separate Tier-C landings; this plan has 5.

## 1. Where the borrow checker stands (audit at `2d5e2a3b`)

- **One owner chain.** One production chain owns borrow checking, and it fails
  closed at its edges (C01).
- **Soundness.**
  - The audit's red teams reproduced no accepted-unsound program through a
    production route.
  - One queued bug stub is a *suspected* accepted-unsound row the audit missed:
    [SCRATCH-CLAIM-CONTAINER-ESCAPE-001](slices/SCRATCH-CLAIM-CONTAINER-ESCAPE-001.md)
    (C33). A scratch-backed claim stored into an outer container is accepted.
    Accepting it already breaks the rule that scratch cannot escape, so it is
    a soundness row. A use-after-free is suspected but not demonstrated, because no
    memory-error oracle exists (C27).
  - Two raw-contract defects are real: C04's duplicate-id crash is unreachable
    through the current producer; C05's dead-alias write-through production
    reach remains unresolved and is tested in T1.8.
- **Internal errors.** Thirteen queued stubs report a borrow or ownership program
  that ends in an internal compiler error, a verifier failure or a verdict at
  the wrong stage, instead of an ordinary verdict (C34):
  - MIR006, MIR046, MIR049, MIR055, MIR056, MIR057 and MIR062;
  - HIR054;
  - the closure raw-view evidence failure;
  - the empty-slot conformance verifier (a verifier coverage gap);
  - generic-closure frames;
  - template suspension facts;
  - raw reconstruction.
- **Dead machinery.** A whole backing/region/generation subsystem is dead in
  production. Its inputs are hard-wired empty at the only production solve
  (C02, C03).
- **Budgets.** On the build route a budget overrun is an unlocated exit 2; on
  the session, explain and host routes it is an unhandled crash. Solver work is
  invisible to `mirWork` (C08, C10).
- **Precision.**
  - The verified false rejections are small and already owned (C14, C15, C17).
  - Two ratified semantics are unimplemented: BA11 (C17), and BA15, which is
    latent.
  - Boundary summaries are not principal (C12).
  - Nine matrix false-rejection marks are live.
- **Diagnostics.** Diagnostics drop the facts agents need, and two advice texts
  are wrong (C24–C26).
- **Oracles.** The test oracles cannot see an early free, 17 solver fields or a
  wrong-code mark (C27).

## 2. Production-ready definition (exit gates; bounded qualification)

The programme is finished only when BORROW-QUALIFY-001 records all of the
following on one dated tree:

1. **Soundness census: 0 open rows.** No accepted-unsound program and no forged
   acceptance remains. Every suspected row needs an argued disposition backed
   by contract/reachability evidence and targeted execution where applicable.
   A clean poison-and-quarantine run alone cannot refute a suspected defect.
2. **Internal-error census: 0 open rows.** Every borrow or ownership program in
   the census is either accepted or rejected with a located user diagnostic,
   never an internal error.
3. **False-rejection census.** The ledger keeps every baseline row, and each row
   ends in exactly one partition:
   - **programme-owned**: must be accepted, unless a soundness reproduction plus
     a ratified decision keeps the rejection;
   - **residual**: a NEW-mechanism row with a REPAIR-versus-NEW verdict, a named
     owner, a trigger and its Std impact. Residuals are counted separately and
     never reported as fixed;
   - **shrinkage**: rows removed because review found them not to be false
     rejections, reported as their own headline count.

   Programme-owned open rows must be 0.
4. **Accepted-program regressions: 0** over the corpus, the matrix store and
   dogfood, compared with the Sprint-1 baseline. The only exception is a
   soundness reproduction plus a ratified decision.
5. **Source and source-free parity.** The parity oracle agrees on borrow
   verdicts and diagnostic IDs over its *named subset*: every library-shaped
   corpus case and every cross-package matrix pair. The subset and its count
   are published. Single-package cases are outside this gate, and the
   qualification says so.
6. **Fuzz soak.** The borrow fuzz targets complete their gate-table case and
   time budgets under the memory-error oracle, with 0 unresolved crashes. Every
   minimised finding lands as a regression. An exit/stdout-only soak does not
   satisfy this gate.
7. **Scaling.** Every gate-table workload meets its numeric time ceiling *and*
   its memory ceiling on the post-performance baseline, and solver work is
   metered into `mirWork`.
8. **Diagnostics.**
   - The snapshot corpus is stable.
   - At least the bind-the-temporary fix family is offered, and every offered
     fix passes apply-and-recompile.
   - Ambiguous cases offer no fix.
   - The service DTO and the CLI JSON carry identical facts.
9. **Evidence.** Every sprint passed an authentic S3. No sprint is "done" by
   design coherence alone.

FN1 ratifies these gate *shapes*. Sprint 1's reviewed gate table sets the
numbers. Changing a number afterwards needs a further decision-log row.

## 3. Global invariants (every sprint)

- Soundness first.
- Never less permissive for implementation ease. Every currently accepted
  sound program stays accepted unless a concrete soundness reproduction proves
  otherwise.
- One production owner per mechanism. Delete what is replaced; no shims and no
  parallel solver ([greenfield rules](../development/greenfield-rules.md)).
- Verdicts and diagnostics are deterministic.
- Unknown facts fail closed.
- No borrow fact is trusted from a producer the same sprint does not
  authenticate.
- Compilation alone never proves a runtime or cleanup claim.
- Wrong-code acceptances are never deferred and never marked known-failure.

## 4. The sprints

**Sprint 1, BORROW-BASELINE-001 (measure).**
- Re-derives three censuses (soundness, internal-error, false-rejection) as one
  gated, all-row ledger with the §2 partition.
- Freezes the gate table: workloads, sizes, methods, numeric time and memory
  ceilings, soak budgets and negative-control budgets.
- Adds a poison-and-quarantine memory-error oracle, covering scratch regions
  and resizes, that must catch three explicitly built early-free and
  scratch-escape controls, and runs the SCRATCH-CLAIM probes under it.
- Bans `wrong-code` and `internal-error` known-failure marks in tooling.
- Seeds every live solver field in DenseParity, with a sensitivity test.
- Promotes the retained raw probes to regressions and runs the C05 and C20
  experiments.
- Records benchmarks and the diagnostic snapshot.
- Repairs the stale truth the audit found (C18, C29, C30, C28).
- Prepares the owner decisions Sprint 4 needs.

It changes no verdict.

**Sprint 2, BORROW-CORE-001 (a sound, total core).**
- Hardens the solver's raw contract (C04 robustness, the C05 authority-liveness
  conjunct, the C06/C07 conventions).
- Deletes the dead machinery (FN4).
- Makes every budget a located diagnostic on every route, absorbing
  [RELATION-BUDGET-CAPACITY-001](slices/RELATION-BUDGET-CAPACITY-001.md), and
  meters solver work into `mirWork`.
- Exits and claims: replaces the resume-policy assumption with a tripwire, and
  repairs claim identity and cancellation points only where Sprint 1's evidence
  shows a payoff.
- Resolves the SCRATCH-CLAIM soundness row.
- Closes the non-gated internal-error stubs (members).
- Builds the FUZZ-001 borrow targets, with sensitivity controls that exist when
  they are first scheduled.

**Sprint 3, BORROW-WITNESS-001 (agent-facing).**
- Witness survival (loan identity, the full carrier chain, field paths), and
  reporting of every unwitnessed conflict.
- Issued, invalidated and last-use spans for every family.
- Advice whose every text is executed as a repair.
- Canonical fixes only where a unique safe fix exists (FN5).
- The service DTO gets CLI JSON parity. It owns DIAG-003 item 7's label
  plumbing, so no member depends on a later one.
- `explain borrow` on the same witnesses.
- Members: DIAG-003 (except item 12, owned by Sprint-4 T4.5), EXPLAIN-BORROW-QUERY-001, DIAG-INLINE-ORIGIN-001,
  PLANNED-SITE-ORIGIN-001 and RAW-RECONSTRUCTION-DIAG-001.

**Sprint 4, BORROW-PRECISION-001 (no avoidable false rejection).**
- Members:
  - FIELD-STORE-LOAN-001, then BORROW-PRECISION-SURVIVORS-001;
  - REPLACE-RESULT-BACKING-001 (FN2);
  - RELATION-ANY-SOURCE-002, including its MIR006 internal error;
  - the ownership members EMPTY-CASE-EVIDENCE-001 (an existing ruling),
    PARTIAL-MOVE-RECLAIM-001, FALLIBLE-TAKE-RECLAIM-001 (MIR057) and
    GENERIC-PANIC-EDGE-001 (MIR055); the last three have owner decisions
    prepared in Sprint 1.
- New tasks:
  - implement BA11;
  - infer invalidation events under DG2 (DIAG-003 item 12, task T4.5);
  - adjudicate the out-of-programme census rows (RR-15, FR-03/IE-40, g10b2)
    REPAIR versus NEW, repairing the REPAIR rows here;
  - the boundary-join research gate (FN3 stage 1), then joins only for the
    classes the owner ratifies at FN3 stage 2.

  The joins member may be ejected without blocking the sprint.

**Sprint 5, BORROW-QUALIFY-001 (prove it).**
- The parity oracle over its named subset.
- Per-identity forgery evidence for every borrow-relevant primitive family.
- The FN7 `Disjoint` evidence: a source-deleted SplitBoth positive case and an
  overlapping-result producer negative.
- A trusted-base inventory, including the `MirCallContracts` re-solve
  disposition.
- The fuzz soak record.
- The dated, bounded qualification that replaces BORROW-QUALIFICATION-001's
  assessment and reconciles the remaining truth.

## 5. Census partition and residuals

Sprint 1 re-derives the false-rejection census mechanically on the
post-performance tree. It starts from:
- FIELD-STORE-LOAN-001's six rows and rr19a/b (C14);
- the three survivors (C15);
- BA11's member-shaped cases (C17);
- REPLACE's two rows (C16), counted as programme-owned once FN2 is ratified;
- RELATION-ANY-SOURCE-002's and EMPTY-CASE-EVIDENCE-001's rejected-valid
  cells;
- the live matrix store's nine false-rejection marks.

Every row needs a pinned case, a safety argument tied to `language/*.md` and an
unsafe twin. A baseline row still missing one stays in the ledger as an open
row, counted in the totals, until review moves it to a partition with a
reason.

Expected residual candidates, which Sprint 4 adjudicates and nothing excludes
silently:

| Rows | Mechanism | Default verdict | Std impact |
| --- | --- | --- | --- |
| `g2b3/fr03-*`, `g1c/ie40-scope-fail-span-read-after` | caller-side failure relation (failure-root algebra) | NEW (public-design gate) | failure payloads that carry a borrow of an argument, for example a parse error holding an input view |
| `g2b2/rr15b-*`, `g2b2/rr15d-*` | generic forwarding of a conformance's associated item relation | adjudicated in Sprint 4: REPAIR if it falls within the existing associated-relation contract, else NEW | generic iterator adapters over borrowed items; high for the Std rewrite |
| `g10b2/g10b2-overwritten-in-block-valid` | flow-sensitive `storesLocalAllocation` | adjudicated in Sprint 4 | scratch reuse in loops |
| SEM410 opaque mixed-authority family (C13) | designed Unsupported | changes only through FN3 stage 2 | opaque Std results with mixed backing |

The internal-error census starts from C34's thirteen stubs and MIR061 (DIAG-003
item 13), plus any internal error a Sprint-1 probe or a fuzz target finds. The soundness census starts from
C04, C05 and C33.

## 6. Disposition matrix (prior borrow work)

Dispositions:
1. landed, no remainder;
2. prerequisite;
3. absorbed into a named sprint;
4. remains independent;
5. retired by decision;
6. deferred beyond this programme, with a trigger.

| Item | Disposition | Evidence / owner |
| --- | --- | --- |
| BORROW-QUALIFICATION-001 + dated assessment | (1) landed PR60 `6ba26cab`; replaced as the live qualification by Sprint 5 | its residuals are dispositioned below |
| Qualification residuals: failure-root (FR03/IE-40), associated-item (RR15) | (3) Sprint 4 adjudication (T4.2); NEW rows stay bounded residuals with their design gates | §5 |
| Qualification residuals: affine/borrowed-pattern precision | (3) Sprint 1 census rows, owned by Sprint 4 if REPAIR | §5 |
| Qualification residual: pending Abandon (BA15) | (6) deferred; trigger: a genuinely pending Operation facility (Era 3). Sprint 1 keeps the latent pin, and Sprint 5 checks the premise | K4 |
| Qualification residual: stable escaping closures | (6) deferred; trigger: an owner-approved stable-environment facility | roadmap design gates |
| Generic Send (GENERIC-SEND-BOUND-001), opaque associated items, Channel | (4) remain independent with their slices and gates | no sprint depends on them |
| Precision queue: scalar nested-argument over-retention (f09/FR08) | (3) Sprint 1 census row; Sprint 4 owns it beside BORROW-PRECISION-SURVIVORS-001 | census |
| Precision queue: indexed element/token alias (i13/FR25) | (3) Sprint 1 census row; Sprint 4 owns the remainder (VIEW-TOKEN-EDGE-001 landed) | census |
| Precision queue: overwritten-carrier/reassignment survivors (rr23/PP-04) | (3) Sprint 1 census row; Sprint 4 adjudicates. BA16 keeps the token-move rule unless a precision change with full dependency transfer is ratified | MS003 manifest :34 |
| Precision queue: complete-product loop restrictions | (1) landed with PR69; any survivor enters the Sprint 1 census | completion matrix |
| BA11 (decision, no slice) | (3) Sprint 4 T4.1 | C17 |
| BA13 | (1) implemented PR69; its language-doc statement is Sprint 1 T1.9 | C18 |
| Borrow backlog (`borrow-backlog-2026-09.md`) | (1) historical input; any ID with no owner enters the Sprint 1 census as unowned (a failed row until assigned) | S11 §2 |
| BORROW-STRUCTURE-DEBT / BORROW-TEST-DEBT labels | (3) borrow-specific test debt goes to Sprints 1/2; structure rows without an owner stay labelled debt | debt reconciliation |
| MEMORY-SAFETY-003 and members (VIEW-WRITE-001, VIEW-TOKEN-EDGE-001, RELATION-INFER-REASSIGN-001) | (1) code landed (PR66); the missing own receipt is recorded as truth in Sprint 1 T1.9; P3 remainders: vt06/DQ-05 to Sprint 3, rr23/PP-04 to Sprint 4, SEM355 wording to DIAG-003 (Sprint 3) | C29 |
| BORROW-PRECISION-CLOSEOUT-001 (PR69) + EDGE-RECLAIM/CALLABLE-IDENTITY parts | (1) landed; gated follow-ups are Sprint 4 members | completion matrix |
| FIELD-STORE-LOAN-001, BORROW-PRECISION-SURVIVORS-001, REPLACE-RESULT-BACKING-001 | (3) Sprint 4 members | C14, C15, C16 |
| RELATION-ANY-SOURCE-002 | (3) Sprint 4 member (whole remainder, including MIR006); its BA11 item moves to T4.1 | C17, C34 |
| EMPTY-CASE-EVIDENCE-001, PARTIAL-MOVE-RECLAIM-001, FALLIBLE-TAKE-RECLAIM-001, GENERIC-PANIC-EDGE-001 | (3) Sprint 4 members; decision rows prepared in Sprint 1 T1.10 | C34 |
| RELATION-BUDGET-CAPACITY-001 | (3) absorbed by Sprint 2 T2.6 | C08, C11 |
| SCRATCH-CLAIM-CONTAINER-ESCAPE-001 | (3) Sprint 2 member (soundness row) | C33 |
| MATCH-TAKE-TRANSFER-PLACEMENT-001, SPAN-INDEX-VIEW-COPY-001, FORWARDED-LENDING-DEFAULT-ICE-001, CLOSURE-RAW-VIEW-EVIDENCE-001, VERIFIER-CONFORMANCE-EMPTY-SLOT-001, MUSTDROP-INLINE-TAKE-ARG-001, CLEANUP-JOIN-TAKE-001, ASYNC-GENERIC-CLOSURE-FRAME-001, TEMPLATE-SUSPENSION-FACTS-001 | (3) Sprint 2 members (internal-error census) | C34 |
| DIAG-003, EXPLAIN-BORROW-QUERY-001, DIAG-INLINE-ORIGIN-001, PLANNED-SITE-ORIGIN-001, RAW-RECONSTRUCTION-DIAG-001 | (3) Sprint 3 members; DIAG-003 items 7 and 8 move to the sprint's own tasks; its discharged items (17, 19–22, 24, 26) are not scope | C24 |
| VERIFY-CONSOLIDATE-001 | (5) retired from the lane order (FN6); item 5 goes to EXPLAIN-BORROW-QUERY-001 (Sprint 3); the MIR half of item 4 goes to Sprint 5 T5.4 | C31 |
| FUZZ-001 | (3) its borrow targets are Sprint 2 T2.14; its general parser/MIR scope stays in lane H | C27 |
| RELATION-SOURCE-001 | (4) Std-rewrite readiness (relation facts in source); the Std rewrite plan sequences it on top of the qualified checker | §7 |
| BORROW-FINISH-001 design freeze (`borrow-checker-finishing.md`) | (4) remains the Phase-8 design owner; Sprints 2 and 5 correct its overclaims | C28 |
| Arena/Pool/Handle, ExclusivePartition publication, generators | (6) deferred beyond this programme. Triggers: ARENA-001 designs its own generation mechanism (FN4 deletes only the dead encoding); Pool/Handle has no slice (an owner-approved Pool slice is the trigger) | C03 |

Counts (rows above):
- landed, no remainder (1): 6;
- prerequisite (2): none here; PERF-PARALLEL-001 is the plan-level
  prerequisite;
- absorbed (3): 15;
- independent (4): 3;
- retired (5): 1;
- deferred (6): 3.

Sprint 1 recounts mechanically.

## 7. Interaction with the Std rewrite

The owner's order puts the Std rewrite on top of this programme's qualified
checker:
- **Compiler semantics land here first.** No sprint requires unlanded Std,
  async-runtime or Linux work.
- **SB7 migrations.** When a sprint changes a source idiom, the slice migrates
  `lib/`, `dogfood/` and `tests/` itself (SB7).
- **Std-rewrite readiness slices are not programme scope.** They include place
  lending as a view, views as places, owner indexing and relation facts in
  source (RELATION-SOURCE-001). They are Std-rewrite work built on the
  qualified checker. Sprint 5's assessment lists the borrow facilities they
  rely on and whether each is qualified, so the Std rewrite starts from a
  stated scope.
- **Container-only defects.** A defect that exists only in compiler-owned
  container intrinsics (List, SmallList, OwnedArray) is superseded by the Std
  rewrite under the owner's applicability rule, and the rewrite carries it as a
  must-pass regression. The exception is any wrong-code or unsound acceptance,
  demonstrated at runtime or shown against the language contract (such as
  C33's scratch escape). It is fixed in this programme whatever its scope.
- **Arena.** FN4 deletes the dead generation encoding. ARENA-001 designs and
  evidences its own mechanism when the Std rewrite schedules it.

## 8. Risks and kill/defer rules

- **Census refresh.** If PERF-PARALLEL-001 or an admitted non-programme slice
  moves a cited code site, the next sprint's first task re-adjudicates the
  affected claims and re-derives the affected census and benchmark rows. A
  claim that flips stops its task, not the programme.
- **Accepted-unsound reproduction.** Any reproduction, from fuzzing, the
  memory-error oracle or review, pre-empts the running sprint and becomes the
  earliest landable fix.
- **Owner decisions.** The FALLIBLE-TAKE schema row, the PARTIAL-MOVE reclaim
  rule and the GENERIC-PANIC-EDGE design gate are prepared in Sprint 1 and put
  to the owner then. FN3 stage-2 classes are prepared after T4.3's research and
  Tier-C pre-review in Sprint 4. A member whose decision is
  still unratified when its sprint integrates is ejected (OR5), and the rest of
  the sprint lands.
- **Ejected members.** An ejected member's census rows stay programme-owned and
  open in their original census; ejection never turns a row into a residual.
  The member re-enters the next sprint's integration branch. A member ejected
  from Sprint 4 or 5 is admitted before Sprint 5 integrates. Sprint 5 lists any
  row still open as a gate shortfall, and it cannot qualify while one remains.
- **Boundary joins.** This is the highest-uncertainty work. If the gate finds no
  finite, decidable class, the joins member is struck and recorded; the
  programme never blocks on a lattice.
- **Non-converging members.** A member not converging after two review rounds
  is ejected (OR5) and re-enters as stated under "Ejected members".
- **C25 pull-forward.** C25, the wrong SEM354 advice, may be pulled forward as an
  immediate fix without disturbing the order.

## 9. Decisions and review record

The decisions are FN1–FN7 in the [decision log](../development/decision-log.md).
All were ratified by the owner on 13 October 2026. FN3 stage 2 is the one part
still pending: it ratifies named classes during Sprint 4.

The proposal was reviewed by Muse's three Tier-C reviewers, a Claude
cross-model review and GPT Astra, with Codex comments on PR 79. Their findings
are consolidated here; each reviewer's report stays in its review record.

| Finding | Source | Resolution |
| --- | --- | --- |
| Exit gate (2) could never pass: sound rows owned outside the programme | Claude, Astra | Bounded qualification and a three-way partition (§2 gate 3, §5) |
| FN7's fact-free place check refuses valid same-parent partitions (SplitBoth) | Astra (P1) | FN7 revised: producer trust stays; evidence pins in Sprint 5 |
| The proposal's 9a needed 9b's label plumbing | Astra | Diagnostics is one sprint; label plumbing is its own task T3.5 |
| C05 alternative incompatible with the fuzz negative control | Astra | T2.2 always lands the solver conjunct. The first fuzz control is an existing check; the conjunct control is added after T2.2 |
| The proposal's Sprint 0 did not freeze memory ceilings or soak budgets | Astra | Gate table T1.2, complete before Sprint 2 starts |
| Runnable C04/C05/C09 probes | Astra | `probes.md` script, executed on `052b3e1d` |
| Sixteen landings against the owner's sprint sizing | Claude | Five sprints |
| Dead machinery deleted too late | Claude | Sprint 2 (FN4) |
| The proposal's Sprint 9 was not an integration branch; its Sprint 7 dependency contradicted itself; diagnostics waited behind the riskiest work | Claude | Sprint 3 is one bundle; diagnostics precede precision and joins |
| Speculative resume-policy derivation; claim/cancel work for refuted exploits | Claude | Tripwire (T2.8); evidence-conditional T2.9/T2.10 |
| Memory-error oracle unspecified | Claude | Poison-and-quarantine allocator with a cost ceiling (T1.4) |
| "Nightly" in gates | Claude | Recorded manual runs only |
| Plan not aligned with the Std rewrite | Claude | §7, plus the owner's order recorded in FN1 |
| Lane C interleaving | Claude | The programme holds lane C ("How the sprints run"); non-programme slices follow it |
| FN2 cited no consumer | Claude | FN2 cites the Std MutView token API |
| Parity gate wider than its oracle | Codex | Gate 5 names its subset |
| FUZZ-001 called path-disjoint and coordinated in one plan | Codex | Borrow fuzz targets are a Sprint 2 task on the integration branch |
| BA13 missing from the language owner | Codex | Sprint 1 T1.9 (`language/arrays.md`) |
| SCRATCH-CLAIM suspected unsound stub and 13 internal-error stubs missing from the audit | Claude (consolidation) | C33, C34; soundness and internal-error censuses |
| Tier-C round on `90a85fc8` (three Claude reviewers): C33 must be fixed unconditionally; the oracle missed scratch and resizes and its H-08 control no longer runs; FN2 lacked an entry-payload proof; rows without arguments left the census; ejected rows became residuals with no re-entry; missing DONE WHEN lines; vacuous fix gates; EMPTY-CASE gate; T4.1 guard-3 case; T2.2 conjunct versus the use-at-kill convention; FUZZ cross-lane row; finishing map | Claude Tier-C reviewers | Addressed in `bbe4bce1`; the owner subsequently requested the Astra follow-up review, fixes and harness landing recorded below |
| FN2 entry payload proof omitted descriptor rebinding; BA11 excluded writable Take transfers | Astra follow-up | FN2 and REPLACE require proven entry-referent lineage and rebinding negatives; T4.1 preserves `TransferSource true` and its ambiguity tests |
| Universal mutation rejection and fuzz controls exceeded their trust/reachability boundaries | Astra follow-up | T2.14 has target-specific controls; T5.2 names violated admission invariants and preserves FN7 |
| Poisoning claimed universal detection; C05 and C20 confused unresolved with unreachable; C33 retained a reclassification escape | Astra follow-up | T1.4 states detection limits; census closure needs affirmative evidence; T2.10 retains unresolved carries; T2.12 and acceptance require C33's SEM351 fix |
| Intermediate zero-row gates conflicted with ejection; qualification admitted REPAIR residuals | Astra follow-up | Retained-member gates and total-open reporting, with absolute zero at qualification; Sprint 5 permits only NEW precision residuals |
| DIAG-003 item 12 changed verdicts in the witness sprint; FN3 stage-2 preparation preceded its research | Astra follow-up | Invalidation inference has one owner, Sprint-4 T4.5; FN3 stage 2 follows the T4.3 gate |
| FALLIBLE-TAKE's historical inexact disposition report could wait behind a new-schema decision | Astra follow-up | T1.1 explicitly retains the suspected soundness row for replay; any confirmed existing-contract repair pre-empts the owner-gated facility |

## 10. Documents and ledgers

Each sprint spec lists its exact files. Standing rules:
- `language/borrowing.md` and `compiler/borrow-solver.md` change only with the
  sprint that changes the semantics.
- Capability states in `status/*.json` move only with passing evidence tests
  named in the review attestation.
- Every assessment keeps designed, implemented and executed evidence distinct.
- Sprint 5's qualification replaces BORROW-QUALIFICATION-001's assessment; it
  never silently extends it.
