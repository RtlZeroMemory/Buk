# BORROW-OWNERS-004: one capture-demand walker for closures and defers

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow and ownership) |
| Depends on | [BORROW-STORY-001](BORROW-STORY-001.md) slice B2 |
| Unblocks | the program exit criteria of BM1; see the audit section 10.5 |
| Decisions | BM1, BA3, BA4, greenfield one-owner rule |
| Profile | stdlib-core |
| Status | queued |

## Goal

Closure and defer captures are inferred by one walker with one list of forms; element writes and `change a[i]` infer Change; defers capture callable calls and mutators.

## Why now

Stage 4 of BM1. Two walkers (`ClosureBinding.captureDemands` and `deferCaptureModes`) disagree, and both have fail-closed gaps that stop valid programs with internal errors (H-15, H-16). ([audit](../assessments/borrow-audit-2026-09.md), sections 4, 5.6 and 9).

## Scope

- One capture-demand function over bound expressions, used for closures and defers, with exhaustive matching.
- Element targets and `change a[i]` infer Change (BR-18); defers capture callable calls, thunks, atomics, List mutators and `await` operands.
- MIR capture loans also for thunks stored inside aggregates (read suspect, `MirBorrow` 2555, 2576).

## Acceptance

- `var w: scoped func change() = || { a[0] = 7; }; w(); return i32.From(a[0]);` exits 7; the same with a live view of `a` is SEM202.
- A defer calling a callable local builds; the H-16 program exits 42.
- The replaced producer is deleted in the same change (greenfield); a search
  shows no remaining caller.
- BORROW-MATRIX-001's snapshot changes only where this spec says; every change
  is listed in the review report.

## Closes

BR-17, BR-18, BR-93; H-15, H-16.
