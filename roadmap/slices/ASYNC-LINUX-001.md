# ASYNC-LINUX-001: G: Linux epoll and explicit file providers

| Field | Value |
| --- | --- |
| Lane | M (Era 3; compiler owners coordinated for A0/A1/B) |
| Minimum review tier | C |
| Depends on | ASYNC-WORKERS-001 |
| Decisions | AT1; existing SB6/SB8/SB11/SB15 |
| Profile | advanced-concurrency (add exact target/provider lanes before support claims) |
| Status | queued; accepted design, implementation not started by the design freeze |

## Goal

EPOLLET sockets and independently selected Blocking/io_uring files; one explicit pump thread and ring per selected host.

## Scope and owners

Clear-before-syscall readiness, partial progress hint, event-home retirement, pump queue, B request tickets and 2B native capacity, pre-reserved cancel right and staged versus accepted SQ entries.

The unique contract is [runtime machinery](../../std/runtime-machinery.md),
with [Runtime](../../std/runtime-async.md), [async execution](../../language/async-execution.md),
[Foundation](../../std/foundation-api.md), [MIR](../../compiler/mir.md) and
[projection](../../compiler/projection-interface.md) as relevant canonical owners.
[The plan](../async-threading-machinery-proposal-plan.md) fixes sequencing.

## Acceptance and tests

Partial read then select without new edge; EOF/error/EINTR; reused descriptor copied batch; queued cancel; both CQE orders; partial enter/EINTR/EBUSY; overflow flush; unsupported kernel/seccomp; full command/ticket capacity; stalled pump leaves tasks/timers live; prior writes complete before FSYNC; exact filesystem/provider/native/source-free receipts.

Apply the machinery section-18 matrix: positive, negative, boundary, race,
cleanup and source-free evidence. Record exact tests/targets and remaining
limitations. Models require A0 mutation sensitivity; native execution cannot
be replaced by compilation. Do not advance ledgers from design text.

## Std use and adoption list

No DEFER_TASKRUN/COOP_TASKRUN/SQPOLL/IOPOLL/multishot/link chain baseline. Submission Blocking stays isolated; no implicit fallback. Add owned shutdown and command-right tests.

## Publication

One writer, one production owner per mechanism, required tier-C independent
reviews and matching S3 receipt through buk.ps1. Update the language/Std ledgers,
architecture and primitive inventory only for facts this slice implements and
tests. An upstream compiler prerequisite is repaired at its owner before the
dependent Std export, never bypassed with an intrinsic or verifier exception.
