# MEMORY-SAFETY-002: follow-up borrow soundness bundle

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow solver, MIR lowering, access summaries) |
| Depends on | MEMORY-SAFETY-001 |
| Unblocks | sound views of block and loop locals; exclusive views built inside call arguments; precise Change-argument summaries; VIEW-WRITE-001 (MEMORY-SAFETY-003) |
| Decisions | MS1 (umbrella, drop rule and round cap), W4, P1, DG1, OG1, OD1, OD2b, MS2; SE1 and SE2 (decided under the owner's delegation, 2026-09-26) |
| Profile | stdlib-core |
| Status | landed |

## Goal

The wrong-code and P1 borrow defects left after MEMORY-SAFETY-001 are closed:
no view outlives the scope of what it borrows, no exclusive borrow created
inside an argument escapes the loan check, and a callee's access summary names
every place it may change.

## Why now

MEMORY-SAFETY-001's reviews found these defects. Each one either admits
aliasing or dangling views today, or is the residual of an item that
MEMORY-SAFETY-001 landed. The owner directed on 26 September 2026 that they
land as one bundle, fast, before VIEW-WRITE-001 comes back
(MEMORY-SAFETY-003).

## Members, in order

Each member keeps its own spec as the detailed owner of its problem and
acceptance. A member lands only as part of this umbrella.

| Order | Member | Defect class |
| --- | --- | --- |
| 1 | [ACCESS-SUMMARY-COMPLETE-001](ACCESS-SUMMARY-COMPLETE-001.md) | wrong code: a Change argument's summary omits a nested `change` in an assignment target's index, and the creation of an exclusive view of a parameter place |
| 2 | [SCOPE-EXIT-LOAN-001](SCOPE-EXIT-LOAN-001.md) | P1: a view of a block or loop local survives the scope; a reassigned carrier keeps its old loans. It also closes MEMORY-SAFETY-001's round-2 residual of item 1 (a closure that writes an outer carrier through a `change` capture) |
| 3 | [ARGUMENT-LITERAL-LOAN-001](ARGUMENT-LITERAL-LOAN-001.md) | P1: an exclusive borrow created inside a call argument does not meet live loans |

RELATION-INFER-REASSIGN-001 and VIEW-TOKEN-EDGE-001 were members of the first
draft. The owner's trim of 26 September 2026 kept them only if each was a small,
contained fix; neither is (relation inference excludes every mutable
multi-store local, and the edge shapes span four owners). They move, with
VIEW-WRITE-001 and MEMORY-SAFETY-001's fail-closed forwards, to
[MEMORY-SAFETY-003](MEMORY-SAFETY-003.md).

## Drop rule

MS1 and W4 apply per member: at most two review rounds. A member that is not
clear after round two is dropped from the landing candidate and stays queued
as its own spec at the head of lane C, while the clear members land. There is
never a third round.

## Acceptance

Each member's acceptance, as its spec states it, with these recorded
deviations:
- ARGUMENT-LITERAL-LOAN-001: the SEM202 against an earlier live view is located
  at the call statement, the finest point that MIR source points carry; the
  message names the array's owner and the live view. Two borrows created in
  the same call's arguments (or one and a place the call lends) are SEM125,
  conflicting call authority, as the binder already reports for plain places.
- SCOPE-EXIT-LOAN-001: the scope-end SEM202 is located at the statement whose
  scope ends (`if`, `while`, `loop`, a block) or at the `break`/`continue`
  that leaves it, and says the local "goes out of scope". Match-arm bindings and
  the bindings of an `is` test guarding an `if` or `while` are scoped too; a
  pattern binding has no source range, so its message says "the borrowed
  place".
