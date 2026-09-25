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

Startup rollback, stack sizes, ready publish/sleep handshake, no migration, disposition affinity, queued/running/unobserved blocking jobs and uninvoked Work discharge.

The unique contract is [runtime machinery](../../std/runtime-machinery.md),
with [Runtime](../../std/runtime-async.md), [async execution](../../language/async-execution.md),
[Foundation](../../std/foundation-api.md), [MIR](../../compiler/mir.md) and
[projection](../../compiler/projection-interface.md) as relevant canonical owners.
[The plan](../async-threading-machinery-proposal-plan.md) fixes sequencing.

## Acceptance and tests

NoSend local suspension versus crossing rejection; ThreadLocal cleanup on exact native thread; queue/sleep adversaries on x64 and ARM64 where admitted; all startup failures; disabled/full pool returns Work; queued cancel prevents invocation; running cancel retains storage; sustained timer/driver progress.

Apply the machinery section-18 matrix: positive, negative, boundary, race,
cleanup and source-free evidence. Record exact tests/targets and remaining
limitations. Models require A0 mutation sensitivity; native execution cannot
be replaced by compilation. Do not advance ledgers from design text.

## Std use and adoption list

Replace fake inline BlockingExecutor.Run, migrate config callers and remove queueCapacity. New exports require real worker evidence; capsule-size/import metrics apply.

## Publication

One writer, one production owner per mechanism, required tier-C independent
reviews and matching S3 receipt through buk.ps1. Update the language/Std ledgers,
architecture and primitive inventory only for facts this slice implements and
tests. An upstream compiler prerequisite is repaired at its owner before the
dependent Std export, never bypassed with an intrinsic or verifier exception.
