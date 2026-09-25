# ASYNC-SELECT-001: H: lossless selection and service ownership

| Field | Value |
| --- | --- |
| Lane | M (Era 3; compiler owners coordinated for A0/A1/B) |
| Minimum review tier | C |
| Depends on | ASYNC-WINDOWS-001; ASYNC-LINUX-001 |
| Decisions | AT1; existing SB6/SB8/SB11/SB15 |
| Profile | advanced-concurrency (add exact target/provider lanes before support claims) |
| Status | queued; accepted design, implementation not started by the design freeze |

## Goal

Select.Two with typed DrainSet results, TwoAndDrain and Supervisor/ServiceHandle using common task/operation ownership.

## Scope and owners

Source-order scans, terminal completion versus TryClaim, deadline ordering, unclaimed loser return, partial registration cancellation, typed service outcomes and explicit discharge.

The unique contract is [runtime machinery](../../std/runtime-machinery.md),
with [Runtime](../../std/runtime-async.md), [async execution](../../language/async-execution.md),
[Foundation](../../std/foundation-api.md), [MIR](../../compiler/mir.md) and
[projection](../../compiler/projection-interface.md) as relevant canonical owners.
[The plan](../async-threading-machinery-proposal-plan.md) fixes sequencing.

## Acceptance and tests

Both inputs ready before scan; later readiness after visited position; deadline tie; losing channel message untouched; losing completion returns buffer/prefix; ungranted FIFO position; nonterminating loser does not delay winner; all resource/Panic/cancel exits; service capacity/closed returns Work; secondary errors preserved; bounded server and source-free parity.

Apply the machinery section-18 matrix: positive, negative, boundary, race,
cleanup and source-free evidence. Record exact tests/targets and remaining
limitations. Models require A0 mutation sensitivity; native execution cannot
be replaced by compilation. Do not advance ledgers from design text.

### Follow-up self-review acceptance cases

Test that returning an unclaimed loser preserves FIFO/source membership and
owned input; retarget can race a copied old hint without a lost wake. Signal
cohort grants retire membership on observation under the same settlement gate.
Pause a timer before the ordered scan: committed readiness/grants still win
according to the documented observation order. Drain/cancellation retains all
queue/native rights and disposes each input once.

## Std use and adoption list

Delete Select allocation/AllocationRejected and silent loser discharge routes; migrate all callers. Start/Stop/Finish service APIs must have native ownership evidence before export.

## Publication

One writer, one production owner per mechanism, required tier-C independent
reviews and matching S3 receipt through buk.ps1. Update the language/Std ledgers,
architecture and primitive inventory only for facts this slice implements and
tests. An upstream compiler prerequisite is repaired at its owner before the
dependent Std export, never bypassed with an intrinsic or verifier exception.
