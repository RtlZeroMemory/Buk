# STD-RUNTIME-001: final runtime integration and evidence

| Field | Value |
| --- | --- |
| Lane | M (Era 3) |
| Minimum review tier | C |
| Depends on | ASYNC-PROTOCOL-001 through ASYNC-SELECT-001; STD-SELECT-N-001; ASYNC-DARWIN-001 for Darwin claims |
| Unblocks | Beacon qualification and production async/runtime claims |
| Decisions | AT1, SB6, SB6a, SB8, SB11, SB15 |
| Profile | advanced-concurrency plus each exact target/provider qualification lane |
| Status | queued (Era 3 integration umbrella) |

## Goal

Integrate the [accepted async sequence](../async-threading-machinery-proposal-plan.md)
and qualify the complete bounded runtime on each claimed target. Implement
through those vertical slices, not one monolithic Runtime branch. Existing
native Thread and compiler evidence is reused only for unchanged contracts.

## Scope and acceptance

The owners are [runtime machinery](../../std/runtime-machinery.md),
[Runtime](../../std/runtime-async.md), [async execution](../../language/async-execution.md),
[native Thread](../../std/native-threading.md), [synchronization](../../std/synchronization.md),
[MIR](../../compiler/mir.md) and [projection](../../compiler/projection-interface.md).
Every exported API has behavioral/native evidence or is not exported (SB6).
Shared runtime wait machinery, real BlockingExecutor, Operations, channels,
typed lossless selection and service containment have one owning route.

## Tests

Run the complete section-18 machinery matrix through the harness: deterministic
models/fake IO/time, compiler and hostile source-free facts, native providers,
allocation/handle counts, capacity/admission pressure and realistic bounded
server load. Verify graceful shutdown, partial IO, cancellation/Panic cleanup,
retained loser outcomes and thread-affine disposition across layers. Record
performance and memory budgets without converting observations to guarantees.
Windows/Linux receipts do not qualify Darwin or ARM64. Unavailable exact-target
execution leaves that target unadmitted, not the whole completed vertical hidden.

## Std use and adoption list

ASYNC-WORKERS-001 alone restores the BlockingExecutor export removed by
STD-PLATFORM-001, with actual worker behavior. Remove every displaced trusted runtime bridge and old polling,
per-call global-capacity, Select-allocation and silent-discharge route in its
owning vertical. Update primitive inventory, architecture and capability ledgers
from executed evidence. Source examples and all library/dogfood callers migrate
with each public change; final integration checks no stale owner remains.

## Publication

Tier-C reviews and exact S3 receipts per vertical. This umbrella closes only
when all claimed features/targets have corresponding evidence and open blockers
are explicitly bounded. AT1 design acceptance itself is not runtime completion.
