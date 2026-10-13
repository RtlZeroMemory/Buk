# Final Borrow Checker programme (proposal)

Status: **proposal for owner review** (slice
[BORROW-FINAL-PLAN-001](slices/BORROW-FINAL-PLAN-001.md)). Nothing here is
implemented by the proposal. Audit baseline: `origin/main`
`2d5e2a3bb2a0c69fadfe7b52ebc1e71e1f47cc20` (13 October 2026;
PERF-IDENTITY-001 landed, PERF-PARALLEL-001 not landed). Evidence:
[audit assessment](assessments/borrow-final-plan-001/README.md) and
[Claims Register](assessments/borrow-final-plan-001/claims-register.md)
(claim IDs `C01`–`C32` below). Decisions proposed: FN1–FN6 in the
[decision log](../development/decision-log.md).

## Executive verdict on today's solver

- One sound owner chain exists and is fail-closed at its edges (C01); no
  production accepted-unsound program was reproduced at this baseline.
- Two raw-contract defects are real but not source-reachable today (C04, C05).
- A whole backing/region/generation subsystem is production-dead (C02, C03).
- Budgets produce crashes or unlocated infrastructure errors, and solver
  work is unmetered (C08, C10).
- Precision is bounded by non-principal boundary summaries (C12); the
  verified false rejections are small, pinned and mostly already owned
  (C14, C15, C17).
- Two ratified semantics are unimplemented or unenforced (BA11, BA15; C17).
- Diagnostics drop the facts agents need, and two advice texts are wrong
  (C24–C26).
- Test oracles cannot see an early free, 17 solver fields, or a future
  wrong-code mark (C27).

## Production-ready definition (programme exit gates)

The programme is finished only when BORROW-FINAL-QUALIFICATION-001 records,
on one dated tree: (1) soundness-reproduction census = 0 open
accepted-unsound / forged-acceptance rows; (2) false-rejection census delta:
every baseline census row is accepted, or carries a soundness reproduction
plus a ratified decision keeping the rejection; (3) accepted-program
regressions = 0 over corpus + matrix store + dogfood versus the Sprint-0
baseline, with the same exception rule; (4) source vs source-free verdict
parity over the whole corpus by the parity oracle; (5) fuzz soak: the
FUZZ-001 borrow targets complete their recorded case budgets with 0
unresolved crashes/ICEs and every minimized finding landed as a regression;
(6) scaling: benchmark families (loans, chained generics, large functions,
summary SCCs) meet the numeric time/memory bounds set in Sprint 0 on the
post-performance baseline, with solver work metered into `mirWork`;
(7) diagnostics: snapshot corpus stable, every offered fix passes
apply-and-recompile, ambiguous-fix cases offer none; (8) full required S3
profiles pass authentically per Sprint — no Sprint is "done" by design
coherence.

## Global invariants (every Sprint)

Soundness first; never less permissive for implementation ease; every
currently accepted sound behaviour stays accepted unless a concrete
soundness reproduction proves otherwise; one production owner per mechanism
(greenfield — delete what is replaced, no shims, no parallel solver);
deterministic verdicts and diagnostics; fail closed on unknown facts; no
borrow fact is trusted from a producer the same Sprint does not authenticate;
compilation alone never proves a runtime/cleanup claim.

## Sequencing

The whole programme depends on PERF-PARALLEL-001 landing (the live compiler
performance programme's last sprint). Sprint 0 re-measures every audit
number on that baseline; audit numbers in the assessment are labelled
pre-PERF-PARALLEL and are never frozen into Sprint gates. Refresh tasks if
`origin/main` moves before approval: rebase this proposal, re-run the
Sprint-0 census method on the new tree, re-adjudicate any claim whose code
site changed.

Order rationale: measurement and oracles before semantic change; contract
hardening before precision built on the same producers; verifier/fuzz
oracles early enough to guard the riskiest solver changes; diagnostics on
stabilised witnesses; dead-machinery disposition before final verification;
qualification last. No Sprint needs a later Sprint to be sound, tested or
reviewable. Lane H's FUZZ-001 runs in parallel with lane C after Sprint 0
(path-disjoint: `tools/`, `tests/` infrastructure vs `src/Buk.Mir`); all
other Sprints are sequential in lane C because they share `Borrow*` owners.

## Sprint map

| Sprint | Slice | Goal (one line) | Depends on | Headline gate |
| --- | --- | --- | --- | --- |
| 0 | [BORROW-BASELINE-001](slices/BORROW-BASELINE-001.md) (new) | Freeze censuses, oracles and benchmark families on the post-perf baseline | PERF-PARALLEL-001 | Live gated census ledgers; wrong-code marks machine-forbidden |
| 1 | [BORROW-SOLVER-HARDEN-001](slices/BORROW-SOLVER-HARDEN-001.md) (new; absorbs RELATION-BUDGET-CAPACITY-001) | Raw-contract robustness: no solver crash, no unlocated budget failure, metered work | Sprint 0 | C04/C05/C08 closed with regressions; verdict parity on the full corpus |
| 2 | [FIELD-STORE-LOAN-001](slices/FIELD-STORE-LOAN-001.md) (existing) | Views stored into local holders' fields carry their loans | Sprint 1 | 4 rows SEM351→run/42, 2 rows →SEM202, PR69's 3 unsound shapes stay rejected |
| 3 | [BORROW-PRECISION-SURVIVORS-001](slices/BORROW-PRECISION-SURVIVORS-001.md) (existing) | Token reach, parametric part charging, indexed-element call results | Sprint 2 | Its 5 pinned rows flip as specified; outlived twin stays rejected |
| 4 | [BORROW-BA11-TRANSFER-001](slices/BORROW-BA11-TRANSFER-001.md) (new) | Implement ratified BA11 Take-transfer default reading | Sprint 1 | `from-union-borrowed-case` accepted; `g10r-` neighbours flip to SEM202, not run |
| 5 | [REPLACE-RESULT-BACKING-001](slices/REPLACE-RESULT-BACKING-001.md) (existing) | Replace results follow the prior payload | FN2 ratified; Sprint 3 | 2 rows re-admitted; 5 unsound twins stay SEM202, source-free included |
| 6 | [BORROW-EXITS-CLAIMS-001](slices/BORROW-EXITS-CLAIMS-001.md) (new) | Per-reaching-definition shared claims; derived resume policy; cancellation borrow points | Sprint 1 | CE1-class identity cannot recur; policy keyed to enforced runtime facts |
| 7 | [BORROW-BOUNDARY-JOIN-001](slices/BORROW-BOUNDARY-JOIN-001.md) (new, decision-gated) | Joined/principal-enough boundary summaries where a finite domain exists | FN3 ratified; Sprint 4 | Named SEM410/SEM356 recovery classes accepted with unsafe twins rejected |
| 8 | [BORROW-DEAD-FACTS-001](slices/BORROW-DEAD-FACTS-001.md) (new, decision-gated) | Delete or wire the dead backing/region/mark + DisjointPlaces machinery; correct the docs | FN4 ratified; Sprint 6 | Zero production-dead solver fields, or producers + forged tests for each kept field |
| 9 | [BORROW-DIAG-WITNESS-001](slices/BORROW-DIAG-WITNESS-001.md) (new) + [DIAG-003](slices/DIAG-003.md) (existing, trimmed) + [EXPLAIN-BORROW-QUERY-001](slices/EXPLAIN-BORROW-QUERY-001.md) (existing) | Witness-preserving diagnostics, honest structured output, safe canonical fixes, explain on Verified witnesses | Sprint 7 | C25/C26 closed by executed repair tests; DTO/CLI structured parity |
| 10 | [FUZZ-001](slices/FUZZ-001.md) (existing, borrow-first) | Oracles-first fuzzing: solver raw inputs, Buk programs, `.bki` mutation, native differential | Sprint 0 (oracles); guards Sprints 2–9 | Recorded soak budgets complete; 0 unresolved crashes at each guarded Sprint's landing |
| 11 | [BORROW-VERIFY-PARITY-001](slices/BORROW-VERIFY-PARITY-001.md) (new) | Whole-corpus source/source-free parity oracle; forged-input breadth; trusted-base inventory | Sprint 8 | Parity oracle green; every primitive family has per-identity forgery evidence or a named gap |
| 12 | [BORROW-FINAL-QUALIFICATION-001](slices/BORROW-FINAL-QUALIFICATION-001.md) (new) | Dated supported-scope qualification replacing BORROW-QUALIFICATION-001 | Sprints 0–11 | All production-ready gates above, on one tree, with authentic S3 |

Sprints 2, 3, 5, 9 (DIAG/EXPLAIN parts) and 10 are existing slices
re-sequenced, not duplicated; their specs keep their own acceptance and gain
programme cross-links. Each new Sprint spec is one independently landable
slice; none is an integration wave.

## Disposition matrix (prior borrow work)

Dispositions: (1) landed/no remainder; (2) prerequisite; (3) absorbed into a
named Sprint; (4) remains independent; (5) proposed retire (owner decision);
(6) deferred beyond this programme with trigger. Evidence is in the audit
(S9/S11 surfaces) and Claims Register.

| Item | Disposition | Evidence / new owner |
| --- | --- | --- |
| BORROW-QUALIFICATION-001 + dated assessment | (1) landed PR60 `6ba26cab`; superseded as the live qualification by Sprint 12 | C29-adjacent; its residuals dispositioned below |
| Qualification residuals: failure-root (FR03/IE-40), associated-item (RR15), affine/borrowed-pattern precision | (4) remain with their named design gates; failure-root algebra keeps its public-design gate | Live marks name owners; not silently absorbed |
| Qualification residuals: pending Abandon (BA15) | (6) deferred; trigger = a genuinely pending Operation facility (Era 3); Sprint 0 census keeps the latent pin | K4: no pending Operation constructible today |
| Qualification residuals: stable escaping closures, generic Send, opaque associated items, Channel | (6)/(4) deferred or independent with existing gates (ASYNC-SCOPES-001, GENERIC-SEND-BOUND-001) | Roadmap public-design gates unchanged |
| Borrow backlog (`borrow-backlog-2026-09.md`) | (1) historical input; surviving IDs are owned by the specs below, not the backlog | S11 §2 |
| BORROW-STRUCTURE-DEBT / BORROW-TEST-DEBT labels (68 CS/DOC/TG rows) | (3) test-debt rows absorbed by Sprint 0/10 scope where borrow-specific; structure rows without a slice owner get no new owner here and stay labelled debt | Debt reconciliation; only CS-12 had a slice owner |
| MEMORY-SAFETY-003 (VIEW-WRITE-001, VIEW-TOKEN-EDGE-001, RELATION-INFER-REASSIGN-001) | (1) code landed on main (PR66); **no surviving code remainder**. Missing own authentic S3 receipt is a truth remainder | C29 → Sprint 12 truth repair |
| BORROW-PRECISION-CLOSEOUT-001 (PR69) + EDGE-RECLAIM/CALLABLE-IDENTITY parts | (1) landed; its gated follow-ups are Sprints 2/3/5 rows | Completion matrix |
| FIELD-STORE-LOAN-001 | (3) Sprint 2 (spec unchanged in substance) | C14 |
| BORROW-PRECISION-SURVIVORS-001 | (3) Sprint 3 | C15 |
| REPLACE-RESULT-BACKING-001 | (3) Sprint 5, gated on FN2 | C16 |
| RELATION-BUDGET-CAPACITY-001 | (3) absorbed by Sprint 1 | C08, C11 |
| RELATION-ANY-SOURCE-002 | (4) remains independent, trimmed: its BA11/SEM356 item moves to Sprint 4; MIR006 ICE stays its defect | S11 §5; C17 |
| BA11 (decision, no slice) | (3) Sprint 4 (new spec) | C17 |
| BA13 | (1) implemented PR69; doc/log repair only | C18 → Sprint 12 |
| DIAG-003 | (3) Sprint 9, trimmed of already-discharged items (17, 19–22, 24, 26 per its own text) | S11 §5 |
| DIAG-INLINE-ORIGIN-001 | (4) independent after DIAG-003's dedup policy (Sprint 9) | Its spec's D6 verdict |
| EXPLAIN-BORROW-QUERY-001 | (3) Sprint 9, after witness stabilisation | C24 |
| VERIFY-CONSOLIDATE-001 | (5) proposed retire from lane order (FN6): spec already closed by PERF-VERIFY-001; item 5 → EXPLAIN-BORROW-QUERY-001; item 4 MIR half → Sprint 11 inventory | C31 |
| FUZZ-001 | (3) Sprint 10, borrow-first realization; depends on NIGHTLY-001 for scheduling as its spec states | C27 |
| RELATION-SOURCE-001 | (4) remains independent (Std-facing builtin-facts-in-source); sequenced after the programme core, before MIGRATE-HEAP | Its roadmap dependencies unchanged |
| FALLIBLE-TAKE-RECLAIM-001, PARTIAL-MOVE-RECLAIM-001, EMPTY-CASE-EVIDENCE-001 | (4) remain independent lane-C slices with their owner-decision gates; FALLIBLE-TAKE's MIR057/inexact-publication defects keep their severity there | S11 §5 — not borrow-solver precision |
| BORROW-FINISH-001 design freeze (`borrow-checker-finishing.md`) | (4) remains the Phase-8 design owner; this programme implements only the parts with baseline evidence and corrects its overclaims at Sprint 12 | C28; no second finishing story |
| Arena/Pool/Handle, ExclusivePartition publication, generators | (6) Std/language facilities deferred beyond this programme; Sprint 8 must not pretend the solver already serves them | C03; ARENA-001/STD-POOL-001 own the Std side |

Counts: landed/no-remainder 5 groups; prerequisite 1 (PERF-PARALLEL-001);
absorbed 9; independent 5; proposed-retire 1; deferred 4 groups.

## Interaction with the later Std rewrite

Compiler semantics land here first; Std API idioms that would consume new
precision (for example broader `Mut` partition publications) stay with the
Std rewrite and their existing slices (DECL-VIEWS-001, ARENA-001). No Sprint
in this programme requires unlanded Std, async-runtime or Linux-lane work.
Where a Sprint changes a source idiom, the slice itself migrates `lib/`,
`dogfood/` and `tests/` per SB7, as its spec states.

## Risks and kill/defer criteria

- If PERF-PARALLEL-001 changes solver-adjacent owners, Sprint 0's refresh
  re-adjudicates claims before any semantic Sprint starts; a claim that
  flips stops its Sprint, not the programme.
- BORROW-BOUNDARY-JOIN-001 is the highest-uncertainty Sprint: if no finite
  decidable join domain survives its research gate, it splits to the
  recovery classes that do, and the rest returns to the owner — the
  programme does not block on a lattice.
- Wrong advice (C25) is a live user-facing defect; the owner may pull that
  single fix forward as an immediate prerequisite slice without disturbing
  the order.
- Any accepted-unsound reproduction found by fuzzing pre-empts the running
  Sprint and becomes the earliest landable fix; wrong-code acceptances are
  never deferred and never marked known-failure.
- A Sprint that cannot clear in two review rounds or twelve hours splits
  per W4; the split rule is restated in each spec.

## Documents and ledgers plan

Per Sprint, its spec lists exact files. Standing rules for the programme:
`language/borrowing.md` and `compiler/borrow-solver.md` change only with the
Sprint that changes the semantics; capability states in `status/*.json`
move only with passing evidence tests named in the review attestation;
designed vs implemented vs executed-evidence stays distinct in every
assessment; the final qualification replaces (never silently extends) the
2026 qualification assessment and repairs the stale truth found by this
audit (C18, C29, C30, C31, stale status fields).
