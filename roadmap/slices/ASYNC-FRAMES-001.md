# ASYNC-FRAMES-001: A1: task roots, frame admission and projection

| Field | Value |
| --- | --- |
| Lane | M (Era 3; compiler owners coordinated for A0/A1/B) |
| Minimum review tier | C |
| Depends on | ASYNC-PROTOCOL-001; final source/generic/borrow prerequisites |
| Decisions | AT1; existing SB6/SB8/SB11/SB15 |
| Profile | advanced-concurrency (add exact target/provider lanes before support claims) |
| Status | queued; accepted design, implementation not started by the design freeze |

## Goal

One typed root envelope and stackless trampoline, static demand/admission and task-local budget exits; source-free summaries through the existing async companion.

## Scope and owners

Root/capture/result layout, Direct task roots, closed/open call graphs, budgeted recursion, reservation credits, parent-before-release, retained unobserved roots, exit-drain verifier facts.

The unique contract is [runtime machinery](../../std/runtime-machinery.md),
with [Runtime](../../std/runtime-async.md), [async execution](../../language/async-execution.md),
[Foundation](../../std/foundation-api.md), [MIR](../../compiler/mir.md) and
[projection](../../compiler/projection-interface.md) as relevant canonical owners.
[The plan](../async-threading-machinery-proposal-plan.md) fixes sequencing.

## Acceptance and tests

Direct erasure and one native resume activation; huge T with tiny body; exact-fit and one-over capacity/bytes; cyclic/open diagnostic; child FrameBudget spares siblings; root overrun; source-free/generic/hostile summaries and target layout mismatch.

Apply the machinery section-18 matrix: positive, negative, boundary, race,
cleanup and source-free evidence. Record exact tests/targets and remaining
limitations. Models require A0 mutation sensitivity; native execution cannot
be replaced by compilation. Do not advance ledgers from design text.

## Std use and adoption list

Replace per-call global frame exhaustion and recursive/queue-roundtrip continuation code; migrate existing RuntimeHost/Scope frame callers. No parallel MIR lowering.

## Publication

One writer, one production owner per mechanism, required tier-C independent
reviews and matching S3 receipt through buk.ps1. Update the language/Std ledgers,
architecture and primitive inventory only for facts this slice implements and
tests. An upstream compiler prerequisite is repaired at its owner before the
dependent Std export, never bypassed with an intrinsic or verifier exception.
