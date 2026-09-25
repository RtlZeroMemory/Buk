# ASYNC-WORKERS-001: E: fixed-home lanes and real blocking executor

| Field | Value |
| --- | --- |
| Lane | M (Era 3; compiler owners coordinated for A0/A1/B) |
| Minimum review tier | C |
| Depends on | ASYNC-WAITABLES-001; native Thread start/join evidence |
| Decisions | AT1; existing SB6/SB8/SB11/SB15 |
| Profile | advanced-concurrency (add exact target/provider lanes before support claims) |
| Status | queued; accepted design, implementation not started by the design freeze |

## Goal

Multiple execution lanes, Local/Workers crossing proofs, cross-lane doorbells and independently provisioned BlockingExecutor.

## Scope and owners

Startup rollback, stack sizes, ready publish/sleep handshake, no migration, disposition affinity, queued/running/unobserved blocking jobs and uninvoked Work discharge. Sole owner of the portable registration table, the association protocol (including `QueuedAtAssociation`/`Issuing` cores and Faulted), registration retirement and the Foundation `IoStart`/`IoCompletion`/`IoTransferError` types, all exercised through the fake driver. F, G and I add native backends only. Sole owner of restoring the BlockingExecutor export.

The unique contract is [runtime machinery](../../std/runtime-machinery.md),
with [Runtime](../../std/runtime-async.md), [async execution](../../language/async-execution.md),
[Foundation](../../std/foundation-api.md), [MIR](../../compiler/mir.md) and
[projection](../../compiler/projection-interface.md) as relevant canonical owners.
[The plan](../async-threading-machinery-proposal-plan.md) fixes sequencing.

## Acceptance and tests

A truly idle host with no pending timer and no busy wakeups; fake-driver association races (a Direct Begin while the other direction is Associating, cancel before and after detach to Issuing, association failure with the same code on every path, Close during Associating); NoSend local suspension versus crossing rejection; ThreadLocal cleanup on exact native thread; queue/sleep adversaries on x64 and ARM64 where admitted; all startup failures; disabled/full pool returns Work; queued cancel prevents invocation; running cancel retains storage; sustained timer/driver progress.

Apply the machinery section-18 matrix: positive, negative, boundary, race,
cleanup and source-free evidence. Record exact tests/targets and remaining
limitations. Models require A0 mutation sensitivity; native execution cannot
be replaced by compilation. Do not advance ledgers from design text.

### Follow-up self-review acceptance cases

Association runs on the event home and drains fixed-size batches; no file
submission or user callback is accidentally executed by the associator. Check
post-CAS home lookup across full generation wrap, final-empty/enqueue wake,
queued/dequeued cancellation with a retained dispatcher, retained association
rights after the first request cancels, and Close after partial native install.
Fake driver tests must expose those pauses. Gate all hidden host relations and
Blocking Work/result/error/provider crossings, including rejected NoSend.
Pre-reserve close jobs in handle backing and test retirement with a full public
blocking-job pool; cleanup cannot allocate/reject or block an execution lane.

## Std use and adoption list

Replace fake inline BlockingExecutor.Run, migrate config callers and remove queueCapacity. New exports require real worker evidence; capsule-size/import metrics apply.

## Publication

One writer, one production owner per mechanism, required tier-C independent
reviews and matching S3 receipt through buk.ps1. Update the language/Std ledgers,
architecture and primitive inventory only for facts this slice implements and
tests. An upstream compiler prerequisite is repaired at its owner before the
dependent Std export, never bypassed with an intrinsic or verifier exception.
