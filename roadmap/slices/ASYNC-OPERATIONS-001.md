# ASYNC-OPERATIONS-001: B: parked tasks and terminal operations

| Field | Value |
| --- | --- |
| Lane | M (Era 3; compiler owners coordinated for A0/A1/B) |
| Minimum review tier | C |
| Depends on | ASYNC-FRAMES-001 |
| Decisions | AT1; existing SB6/SB8/SB11/SB15 |
| Profile | advanced-concurrency (add exact target/provider lanes before support claims) |
| Status | queued; accepted design, implementation not started by the design freeze |

## Goal

Single-worker event-driven parking, intrusive ready queue, Operation/ExternalCompleter and compiler-generated containment drain.

## Scope and owners

Permanent task headers, immutable settlement LeafLock, pre-reserved producer rights, result/control versus quiescence, legal disposal lane, paved borrowed request core versus movable owned backing.

The unique contract is [runtime machinery](../../std/runtime-machinery.md),
with [Runtime](../../std/runtime-async.md), [async execution](../../language/async-execution.md),
[Foundation](../../std/foundation-api.md), [MIR](../../compiler/mir.md) and
[projection](../../compiler/projection-interface.md) as relevant canonical owners.
[The plan](../async-threading-machinery-proposal-plan.md) fixes sequencing.

## Acceptance and tests

All register/publish/park orders; inline and delayed callback; callback-before-submit-return; retarget then final release; Abandon in every terminal order; full pool; illegal backing escape and NoSend disposal; missing right/verifier negatives; stuck callback retains storage in isolated process.

Apply the machinery section-18 matrix: positive, negative, boundary, race,
cleanup and source-free evidence. Record exact tests/targets and remaining
limitations. Models require A0 mutation sensitivity; native execution cannot
be replaced by compilation. Do not advance ledgers from design text.

### Follow-up self-review acceptance cases

Use one immutable settlement gate, retaining its source through record
retirement; never nest source and record gates. Exercise queue pop/cancel/final
release and callback-before-return with dispatcher rights. An unclaimed owned
buffer still needs one disposition. Copied old hints may fire after retarget;
the new consumer must recheck. Reject Operation/Executor/IoAuthority escape in
results, aggregates and captures despite missing nominal C parameters.

## Std use and adoption list

Remove yield/retry completion stand-ins and displaced trusted bridges. Add fake driver plus deterministic transition hooks and source-free consumers.

## Publication

One writer, one production owner per mechanism, required tier-C independent
reviews and matching S3 receipt through buk.ps1. Update the language/Std ledgers,
architecture and primitive inventory only for facts this slice implements and
tests. An upstream compiler prerequisite is repaired at its owner before the
dependent Std export, never bypassed with an intrinsic or verifier exception.
