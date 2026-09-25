# STD-SELECT-N-001: H2: positive static-N selection

| Field | Value |
| --- | --- |
| Lane | M (Era 3; compiler owners coordinated for A0/A1/B) |
| Minimum review tier | C |
| Depends on | ASYNC-SELECT-001; fixed resource-array ownership support |
| Decisions | AT1; existing SB6/SB8/SB11/SB15 |
| Profile | advanced-concurrency (add exact target/provider lanes before support claims) |
| Status | queued; accepted design, implementation not started by the design freeze |

## Goal

Select.Any over [Operation[T]; N] with static positive N and source-indexed loser outcomes.

## Scope and owners

Reuse the Two decision/ownership core, static inline storage and ordinary resource-array transfer; no dynamic OwnedArray selector or arity catalogue.

The unique contract is [runtime machinery](../../std/runtime-machinery.md),
with [Runtime](../../std/runtime-async.md), [async execution](../../language/async-execution.md),
[Foundation](../../std/foundation-api.md), [MIR](../../compiler/mir.md) and
[projection](../../compiler/projection-interface.md) as relevant canonical owners.
[The plan](../async-threading-machinery-proposal-plan.md) fixes sequencing.

## Acceptance and tests

N=1, N=0 rejection, all/none ready, explicit rotation, deadline tie, partial array transfer/Panic, every Unclaimed/Completed/cancel loser, no extra allocation, native Windows/Linux and source-free consumers.

Apply the machinery section-18 matrix: positive, negative, boundary, race,
cleanup and source-free evidence. Record exact tests/targets and remaining
limitations. Models require A0 mutation sensitivity; native execution cannot
be replaced by compilation. Do not advance ledgers from design text.

## Std use and adoption list

Keep ordinary semantic-returning functions and one Iterator; do not introduce Operation.Map, wrappers or a new async trait.

## Publication

One writer, one production owner per mechanism, required tier-C independent
reviews and matching S3 receipt through buk.ps1. Update the language/Std ledgers,
architecture and primitive inventory only for facts this slice implements and
tests. An upstream compiler prerequisite is repaired at its owner before the
dependent Std export, never bypassed with an intrinsic or verifier exception.
