# ASYNC-SCOPES-001: C: scheduled structured children

| Field | Value |
| --- | --- |
| Lane | M (Era 3; compiler owners coordinated for A0/A1/B) |
| Minimum review tier | C |
| Depends on | ASYNC-OPERATIONS-001 |
| Decisions | AT1; existing SB6/SB8/SB11/SB15 |
| Profile | advanced-concurrency (add exact target/provider lanes before support claims) |
| Status | queued; accepted design, implementation not started by the design freeze |

## Goal

Schedule independent heterogeneous children; recycle live scope slots; Next/Finish observation and structured fail-fast.

## Scope and owners

Spawn/SpawnBudgeted Capacity/Closed ownership, Join/Defer/Complete root race, typed E events, atomic closed-scope walk and retained scope lifetime.

The unique contract is [runtime machinery](../../std/runtime-machinery.md),
with [Runtime](../../std/runtime-async.md), [async execution](../../language/async-execution.md),
[Foundation](../../std/foundation-api.md), [MIR](../../compiler/mir.md) and
[projection](../../compiler/projection-interface.md) as relevant canonical owners.
[The plan](../async-threading-machinery-proposal-plan.md) fixes sequencing.

## Acceptance and tests

No inline child invocation; Direct/Suspending T variants; borrowed captures; Join versus late Defer; streamed event slot reuse; secondary failures; Next/Finish no duplication; Next with only joinable children live returns None; a child cancelled before its first turn is still invoked and cleans up its captures; Child.Index equals its deferred event's Index; fail-fast versus Spawn; unjoined root fills pool; Panic/cancel cleanup and source-free parity.

Apply the machinery section-18 matrix: positive, negative, boundary, race,
cleanup and source-free evidence. Record exact tests/targets and remaining
limitations. Models require A0 mutation sensitivity; native execution cannot
be replaced by compilation. Do not advance ledgers from design text.

### Follow-up self-review acceptance cases

Check source/source-free retained Child and event-consumer partitions: live
Children permit Spawn/Defer, only one Next consumer is admitted, and Finish
cannot invalidate live handles. ScopeOutcome iteration retains event backing
after consuming Scope. Event publication order is enqueue order after required
child disposal, not task-start order or a reordered wall-clock history.

## Std use and adoption list

Replace synchronous closed-work Spawn adapters where scheduled semantics take ownership. Preserve verified Thread.Scope implementation and shared borrow rules.

## Publication

One writer, one production owner per mechanism, required tier-C independent
reviews and matching S3 receipt through buk.ps1. Update the language/Std ledgers,
architecture and primitive inventory only for facts this slice implements and
tests. An upstream compiler prerequisite is repaired at its owner before the
dependent Std export, never bypassed with an intrinsic or verifier exception.
