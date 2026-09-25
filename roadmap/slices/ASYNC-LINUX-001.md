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

EPOLLET sockets and independently selected Blocking/io_uring files; one explicit pump thread and ring per selected host. Uses the shared `IoStart`/`IoCompletion` shapes and the same association protocol (section 12), with no Linux-specific variant.

## Scope and owners

Clear-before-syscall readiness, partial progress hint, event-home retirement, pump queue, B request tickets and 2B native capacity, pre-reserved cancel right and staged versus accepted SQ entries.

The unique contract is [runtime machinery](../../std/runtime-machinery.md),
with [Runtime](../../std/runtime-async.md), [async execution](../../language/async-execution.md),
[Foundation](../../std/foundation-api.md), [MIR](../../compiler/mir.md) and
[projection](../../compiler/projection-interface.md) as relevant canonical owners.
[The plan](../async-threading-machinery-proposal-plan.md) fixes sequencing.

## Acceptance and tests

Partial read then select without new edge; native association races and Faulted association code parity; full epoll mask registered once with no MOD; zero-byte stream EOF versus zero-length datagram and datagram truncation; saturated generic BlockingExecutor beside the io_uring pump; error capture before ambient errno changes; EOF/error/EINTR; reused descriptor copied batch; queued cancel; both CQE orders; partial enter/EINTR/EBUSY; fault-injected CQ overflow flush with the invariant check; unsupported kernel/seccomp; full command/ticket capacity; stalled pump leaves tasks/timers live; prior writes complete before FSYNC; exact filesystem/provider/native/source-free receipts.

Apply the machinery section-18 matrix: positive, negative, boundary, race,
cleanup and source-free evidence. Record exact tests/targets and remaining
limitations. Models require A0 mutation sensitivity; native execution cannot
be replaced by compilation. Do not advance ledgers from design text.

### Follow-up self-review acceptance cases

Qualify shared-registration native alias rules, descriptor reuse with a
duplicated open-file description, full-mask ADD, and canceled association with
queued/dequeued cores. Preserve initialized buffer/progress facts and prove
submission/command queue rights through every cancellation order. Force
close EINTR/error and descriptor reuse: never retry an already-retired Linux
descriptor. Blocking file close remains on its selected provider boundary.
Distinguish startup/probed unsupported capability from a post-submission
filesystem rejection: the latter is terminal error data and returns backing.

## Std use and adoption list

No DEFER_TASKRUN/COOP_TASKRUN/SQPOLL/IOPOLL/multishot/link chain baseline. Submission Blocking stays isolated; no implicit fallback. Add owned shutdown and command-right tests.

## Publication

One writer, one production owner per mechanism, required tier-C independent
reviews and matching S3 receipt through buk.ps1. Update the language/Std ledgers,
architecture and primitive inventory only for facts this slice implements and
tests. An upstream compiler prerequisite is repaired at its owner before the
dependent Std export, never bypassed with an intrinsic or verifier exception.
