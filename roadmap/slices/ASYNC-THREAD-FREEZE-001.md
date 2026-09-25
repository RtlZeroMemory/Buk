# ASYNC-THREAD-FREEZE-001: accept async and threading machinery

| Field | Value |
| --- | --- |
| Lane | M (design reconciliation; no change to current lane head) |
| Minimum review tier | C |
| Depends on | Claude resolution review and owner delegation |
| Decisions | AT1 |
| Profile | docs |
| Status | landed (completed design freeze; owner ratified direct publication without further checks/reviewers) |

## Goal

Verify Claude's F01–F10 resolutions, repair remaining counterexamples and accept
one detailed [runtime machinery owner](../../std/runtime-machinery.md), with
consistent language/Std/compiler contracts and ordered implementation slices.
The owner explicitly authorized independent repairs and publication to main.

## Scope

Normative design and roadmap only. No runtime implementation, capability-state
advance, native support claim or completed A0 qualification. The previous
proposal worktree remains untouched for provenance. Canonical public deltas
and their migration belong to the specified implementation slices.

## Acceptance and tests

The earlier review/check history is recorded in the
[review notes](../async-threading-machinery-review-notes.md). After the final
coordinator repairs, the owner explicitly instructed direct publication to
origin/main without running any further checks or reviewers. No new review
clearance or validation receipt is claimed. This publication instruction does
not waive A0's checked-in models, memory litmus, mutation gates or the later
implementation/native evidence requirements.

## Std use and adoption

Design-only: accepted API inventory, no placeholder exports. The detailed
[implementation plan](../async-threading-machinery-proposal-plan.md) assigns
each replacement and caller migration to one implementation owner.

## Greenfield owner report

Added owner: std/runtime-machinery.md. Replaced owners: provisional proposal
algorithms and Claude's unratified repair sketches (retained only in the old
unpublished worktree). Reconciled active language, Std, MIR/projection and roadmap
text. No production code/tests/config removed because implementation has not
started. Search proof checks active owners for stale queueCapacity signatures,
Select AllocationRejected, Unit loser drain and hostwide nested exhaustion.
