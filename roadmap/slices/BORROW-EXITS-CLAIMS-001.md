# BORROW-EXITS-CLAIMS-001: Final Borrow Checker Sprint 6 — claims identity, resume policy, cancellation points

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C |
| Depends on | BORROW-SOLVER-HARDEN-001 |
| Unblocks | BORROW-DEAD-FACTS-001; any multi-worker runtime work (Era 3) |
| Decisions | FN1 |
| Profile | stdlib-core |
| Status | queued (proposal) |

## Goal

Shared-claim identity is per reaching definition, the suspension resume
policy is derived from enforced runtime facts, and cancellation executions
have borrow points — the S5 interaction surface made robust before any
facility is built on it.

## Why now / position in order

After Sprint 1's contract hardening, before dead-facts disposition (Sprint 8
needs to know which claim/backing facts are live) and before any Era-3
runtime can relocate a frame (C21). Transitively after PERF-PARALLEL-001.

## Baseline evidence

C19 (per-local last-store/last-release claim identity,
`BorrowSolve.fs:250-337`; refuted as a current false accept, verified as a
latent trap + false-reject source), C21 (hardcoded
`SameExecutionContextSameNativeThread`, `BorrowSolve.fs:415`; safety rests
on Std's `MaximumSupportedWorkers = 1`), C20 (no cancellation planned
points, `BorrowAccesses.fs:2462-2496`; non-thunk place cleanups invisible
to summaries, `MirSummaryScheduler.fs:1281-1291`).

## Scope

1. **Claims per reaching stable definition** (owner:
   `BorrowSolve.collectSharedClaims` + `BorrowIssue` backing binding):
   a redefined local's earlier claim is not overwritten; each
   `MirSharedGet`/view binds the backing of the definition reaching it.
   Weak-upgrade results get a non-invented backing or stay claimless with
   their suspension demands failing closed. Completion: two-allocation
   probe (S5 CE1 shape) classifies per definition; must-live intersection
   unchanged for single-definition locals.
2. **Resume policy from authenticated facts** (owner named here: the
   MIR execution-fact producer that already emits suspension demands feeds
   `BorrowSolve.fs:415`; no Std source is read by the compiler). The worker
   bound enters as a compiler-known fact of the admitted runtime package,
   is part of the compilation identity (a changed bound invalidates cached
   verdicts), and interacts with `.bki` exactly as other execution facts
   do — a consumer compiling against a different admitted bound
   re-derives, never inherits, the policy. Failure semantics is uniform:
   per-demand diagnosis (SEM349 for an unsatisfied context requirement);
   whole-configuration refusal is rejected. Constructing
   `SameExecutionContextMayChangeNativeThread` becomes possible and tested;
   until an admitted runtime can exceed one worker, its only producer is
   the test/raw route, recorded as such.
3. **Cancellation planned points** (owner:
   `BorrowAccesses.withPlannedPoints` + `MirReclaimPlan`): cancellation
   snapshot executions are grafted like defer unwinds at suspend/invoke
   points; the Sprint-0 place-cleanup probe is resolved (either such
   cleanups cannot target parameter places — proven and pinned — or their
   accesses enter summaries).
4. **Field-carrier kill or proof**: either field stores emit carrier kills
   keyed by path, or the reaching-definition argument is documented and
   pinned by adversarial tests (`BorrowAccesses.fs:1841-1891,530-543`).

## Out of scope

Pending-Operation containment (BA15, deferred — needs a real pending
facility); structured-child API changes (ASYNC-SCOPES-001); Provenance
phase changes beyond the probe in item 3.

## Design notes and known code sites

The solver's must-analysis is already flow-sensitive; only claim
*production* is flow-insensitive — repair the producer, not the solver
(rejected: solver-side incarnation splitting, which would guess identity
the producer owns). Resume-policy alternative considered: always demand
Send — rejected as less permissive than canonical semantics allow under a
proven same-thread runtime.

## Invariants

No verdict weakens; single-definition programs keep identical verdicts;
trap's exemption stays tied to the documented process-fatal invariant (no
new fact pretends to check it).

## Acceptance

- Sound program accepted: a `RetainedSharedBackingRequirement` met by the
  correct (non-final) incarnation across a suspension, falsely rejected
  today by claim loss — or, if Sprint-0 finds no such program, the
  acceptance is the identity regression suite with zero flips, recorded.
- Unsafe twins rejected: view of allocation A used after the local is
  redefined to B and A released (SEM202 today, must stay); a ThreadLocal
  value crossing a suspension under a may-change-thread policy (SEM349).
- Cancellation: a cleanup capturing `change x` on a cancel edge conflicts
  with a loan live in the same frame (new planned-point witness).
- Panic/failure/cancel edges × claims × generic instances covered;
  source-free parity for the policy fact (it is not published — verify).

## Tests

Corpus run/fail per acceptance row (native execution for claim survival —
cleanup/free counts, not compilation alone); raw solver tests for
multi-incarnation claims; `RuntimeCancellationTests`-style native oracle.
Commands: `test -Affected`, corpus, S3 stdlib-core.

## Metrics gates

Census delta = the claim-loss false rejections found in Sprint 0 (or 0,
recorded); accepted-program regressions = 0; no new `BND001` surface.

## Review plan

Tier C, three surfaces: claim-identity soundness, suspension/cancel
semantics vs `language/async-execution.md`, summary/consumer completeness.
Each reviewer traces one multi-incarnation body end to end.

## Failure / split criteria

If per-definition claims require changing the must-analysis itself, split:
land items 2–3, return item 1 with the counter-program. Any newly accepted
program without a canonical-semantics argument stops the Sprint.

## Std use

Std.Runtime is the policy-fact consumer. If item 2 must edit the
Std.Runtime configuration surface, this slice takes lane M's slot for that
package while it runs (cross-lane table row added by BORROW-FINAL-PLAN-001);
otherwise no Std edit occurs. No stand-ins known.

## Adoption list

None, beyond anything named under Std use above.

## Flagship use

None, beyond anything named under Std use above.

## Documents and ledgers to update

`language/async-execution.md` (policy derivation), `compiler/borrow-solver.md`
(claims, cancellation points), `status/language-capabilities.json`
(`lang.borrow-core`, `lang.async-core` blockers with evidence).
