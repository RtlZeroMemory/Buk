# ASYNC-PROTOCOL-001: A0: executable protocol gate

| Field | Value |
| --- | --- |
| Lane | M (Era 3; compiler owners coordinated for A0/A1/B) |
| Minimum review tier | C |
| Depends on | ASYNC-THREAD-FREEZE-001 |
| Decisions | AT1; existing SB6/SB8/SB11/SB15 |
| Profile | advanced-concurrency (add exact target/provider lanes before support claims) |
| Status | queued; accepted design, implementation not started by the design freeze |

## Goal

Executable finite models, invariant assertions, weak-memory litmus, mutation checks and parser-checked declaration fixtures for the accepted machinery. No production runtime implementation.

## Scope and owners

Task park/notify/queue; root publication and credits; operation refs/retarget/Abandon; native retirement; cancellation rights; immutable signal cohorts; fail-fast; settled deadlines; submission queue staging.

The unique contract is [runtime machinery](../../std/runtime-machinery.md),
with [Runtime](../../std/runtime-async.md), [async execution](../../language/async-execution.md),
[Foundation](../../std/foundation-api.md), [MIR](../../compiler/mir.md) and
[projection](../../compiler/projection-interface.md) as relevant canonical owners.
[The plan](../async-threading-machinery-proposal-plan.md) fixes sequencing.

## Acceptance and tests

Enumerate capacity-one/two schedules; force reduced-width full wrap and stalled actors; mutations must fail old root order, missing issuing ref, late cancel ref, partial-read edge loss, stale HUP mutation, revoked grant and relaxed sleep handshake. Record fairness assumptions and replay commands. SC alone does not clear weak-memory obligations.

Apply the machinery section-18 matrix: positive, negative, boundary, race,
cleanup and source-free evidence. Record exact tests/targets and remaining
limitations. Models require A0 mutation sensitivity; native execution cannot
be replaced by compilation. Do not advance ledgers from design text.

## Std use and adoption list

Check maintained models into the ordinary test ownership and wire them through buk.ps1; map each invariant to a later native case. Do not rename ignored audit scripts as completed proof.

## Publication

One writer, one production owner per mechanism, required tier-C independent
reviews and matching S3 receipt through buk.ps1. Update the language/Std ledgers,
architecture and primitive inventory only for facts this slice implements and
tests. An upstream compiler prerequisite is repaired at its owner before the
dependent Std export, never bypassed with an intrinsic or verifier exception.
