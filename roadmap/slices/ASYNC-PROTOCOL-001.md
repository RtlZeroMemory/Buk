# ASYNC-PROTOCOL-001: A0: executable protocol gate

| Field | Value |
| --- | --- |
| Lane | M (Era 3; compiler owners coordinated for A0/A1/B) |
| Minimum review tier | C |
| Depends on | ASYNC-THREAD-FREEZE-001 (may start as soon as the design lands; it needs no Era-3 production work) |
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

### Follow-up self-review acceptance cases

Model the final single-settlement-gate owner, source/transport queue rights,
Select detach without source unlink, signal membership withdrawal, unknown IO
progress, post-CAS home lookup, due-timeout versus committed grant, and bounded
association batches with partial installation. Add mutations for premature
queue-right retirement, erased unclaimed FIFO position, reading home before
the CAS, and treating failed normalization's untouched count as zero.
Before A1 begins, run capability probes against the exact compiler substrate:
generic callable execution/capture (EXEC-ERGO-001 and GENERIC-EFFECT-001),
retained/disjoint source relations (RELATION-SOURCE-001 and the roadmap's
BORROW-FINISH-001 gate), and private-helper source-free loading
(CAPSULE-PRIVATE-DISPATCH-001 plus the landed import-once work). Record a
passing probe or the precise upstream blocker for each fact; no unnamed
"generic/borrow prerequisite" is an acceptable A0 exit artifact.

## Std use and adoption list

Check maintained models into the ordinary test ownership and wire them through buk.ps1; map each invariant to a later native case. Do not rename ignored audit scripts as completed proof.

## Publication

One writer, one production owner per mechanism, required tier-C independent
reviews and matching S3 receipt through buk.ps1. Update the language/Std ledgers,
architecture and primitive inventory only for facts this slice implements and
tests. An upstream compiler prerequisite is repaired at its owner before the
dependent Std export, never bypassed with an intrinsic or verifier exception.
