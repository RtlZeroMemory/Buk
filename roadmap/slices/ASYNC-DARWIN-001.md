# ASYNC-DARWIN-001: I: Darwin target and kqueue admission

| Field | Value |
| --- | --- |
| Lane | M (Era 3; compiler owners coordinated for A0/A1/B) |
| Minimum review tier | C |
| Depends on | ASYNC-WORKERS-001; exact Darwin ABI/link/backend prerequisites |
| Decisions | AT1; existing SB6/SB8/SB11/SB15 |
| Profile | advanced-concurrency (add exact target/provider lanes before support claims) |
| Status | queued; accepted design, implementation not started by the design freeze |

## Goal

Darwin arm64 and x86_64 qualification as separately evidenced targets with EV_CLEAR socket readiness and explicit blocking file provider.

## Scope and owners

kevent ABI/filter/error/EOF, EVFILT_USER doorbell, batch retirement, mach_absolute_time, pthread storage/stack/join and safe Panic containment.

The unique contract is [runtime machinery](../../std/runtime-machinery.md),
with [Runtime](../../std/runtime-async.md), [async execution](../../language/async-execution.md),
[Foundation](../../std/foundation-api.md), [MIR](../../compiler/mir.md) and
[projection](../../compiler/projection-interface.md) as relevant canonical owners.
[The plan](../async-threading-machinery-proposal-plan.md) fixes sequencing.

## Acceptance and tests

Exact target layout and linker/loader; source-free native consumer; partial-read edge, EOF with buffered bytes, stale batch, cancellation close, interrupted wait, clock rounding/suspend, scoped Thread borrow/join and cleanup. Both architectures require their own executed lane and receipt.

Apply the machinery section-18 matrix: positive, negative, boundary, race,
cleanup and source-free evidence. Record exact tests/targets and remaining
limitations. Models require A0 mutation sensitivity; native execution cannot
be replaced by compilation. Do not advance ledgers from design text.

## Std use and adoption list

No not-Windows-means-Linux branch, guessed pthread_t or Dispatch fallback. Missing hardware/toolchain leaves that target unadmitted; other qualified targets may publish.

## Publication

One writer, one production owner per mechanism, required tier-C independent
reviews and matching S3 receipt through buk.ps1. Update the language/Std ledgers,
architecture and primitive inventory only for facts this slice implements and
tests. An upstream compiler prerequisite is repaired at its owner before the
dependent Std export, never bypassed with an intrinsic or verifier exception.
