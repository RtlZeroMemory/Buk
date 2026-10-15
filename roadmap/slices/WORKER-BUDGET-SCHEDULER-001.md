# WORKER-BUDGET-SCHEDULER-001: product workers that do not depend on thread-pool injection

| Field | Value |
| --- | --- |
| Lane | C (compiler performance owner) |
| Minimum review tier | B |
| Depends on | PERF-PARALLEL-001 (landed), BUILD-RUNTIME-PATCH-001 (landed) |
| Unblocks | gate-dependent tests under a constrained thread pool |
| Decisions | ruling BP-R63 (follow-up stub) |
| Profile | foundation |
| Status | queued (follow-up stub) |

## Goal

Choose the scheduler `WorkerBudget.Map` uses for product workers, so that compiler parallelism and the tests that
gate on it make progress under any thread-pool size.

## Problem

`WorkerBudget.Map` (`src/Buk.Base/WorkerBudget.fs`) starts each product worker with `Task.Run`, so workers wait for
thread-pool injection. Under a forced 3-worker pool, gated tests fail at their bound. BUILD-RUNTIME-PATCH-001 (rp-1,
BP-R63) moved every gate-dependent test party onto dedicated threads (`Helpers.dedicated` / `runGated`, bounded
joins that rethrow the first failure). That keeps the tests honest, but the product-side choice is still open:
dedicated threads, a private scheduler bounded by the worker budget, or the pool with an explicit minimum.

### Latent test-helper defect to fix with it (harness review N2, P3)

In `tests/Buk.Tests/TestHelpers.fs`, the `finally` of `runGated` runs `cleanup completed` and then `joinGated`. If
`cleanup` throws, its exception replaces the primary failure and the tasks are never joined. Today's three cleanups
only set events and cancel sources, so this is not reachable through any current test. The fix runs `cleanup` in its
own `try` and keeps its exception only when there is no primary failure.

Reviewer evidence: `F:/Buk-worktrees/build-runtime-patch-001/.buk/reviews/build-runtime-patch-001/harness-r3.md`
(SHA-256 `f0c507054a7c6d2170e93348458c2f318ef5c5bf95b040afe28e7b8c19e2adcb`), section "N2".

### Remaining thread-pool rendezvous in tests (merge review r3 N1, P3)

The rp-1 migration missed some gate-dependent test parties:
- **RuntimeOracleTests**, "native link observer restores nested failures and isolates concurrent siblings": its two
  parties (around lines 903 and 926) start on thread-pool `Task.Run` and meet at a two-way `Barrier`
  (`rendezvous.SignalAndWait`, 2-minute bound). Under a constrained pool the second party may never start, so the
  test fails at its bound rather than testing the observer.
- **BorrowMatrixToolTests**, "outcomes are identical for any worker count and for shards that share their
  workers" (around line 1451): it starts its two shards with `Task.Run` in the same way.

Move both onto `Helpers.dedicated`, joined by `runGated`, like the parties moved under BP-R63.

## Scope

- Pick and implement the product worker scheduler. Keep the one worker budget, job-count determinism and
  cancellation semantics.
- Regressions: gated tests pass under a forced 3-worker pool, with no dedicated-thread workaround needed on the
  product side, including the two rendezvous tests named above; a `runGated` cleanup that throws preserves the
  primary failure and still joins.
