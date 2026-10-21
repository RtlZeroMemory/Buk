# RELATION-BUDGET-CAPACITY-001: the relation budget as a capacity outcome

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | B |
| Depends on | PERF-VERIFY-001 (landed) |
| Unblocks | a structured capacity diagnostic, instead of an infrastructure failure, for programs past the relation budget |
| Decisions | none yet |
| Profile | foundation |
| Status | implemented in BORROW-CORE-001 T2.6 (member SOLVER); lands with that sprint |

> **Final Borrow Checker plan (accepted 13 October 2026):** absorbed by [BORROW-CORE-001](BORROW-CORE-001.md) task T2.6 (Sprint 2; claims C08, C11). It is marked landed with that sprint.

## Goal

A program whose borrow relations exceed `Relations.solve`'s admitted budget gets a
capacity outcome (exit 4 with a located diagnostic), never an infrastructure failure.

## Problem

`Relations.solve` refuses an input past its admitted input/fact budget or work budget
with `invalidOp "BND001 relation solving exceeds the admitted …"`. No compiler owner maps
BND001 to a structured capacity outcome, so every BND001 reaches the generic
infrastructure path and is reported as `CMP001` with exit 2. The classification predates
PERF-VERIFY-001. The case became reachable in practice when PERF-VERIFY-001 (ruling R43)
removed the stack overflow in `BorrowArguments`: `scale -Workloads pathology` builds of the
chained-generic shape at 4,000 and 8,000 statements now end in `BND001` as `CMP001` exit 2
(4,000 takes about 92 s before it refuses). Found by the PERF-VERIFY-001 early review of
DENSE (F6, carried).

## Scope

- Map BND001 at its one owner to the capacity outcome the work budget already uses
  (exit 4), with the function and a source location; never a weaker budget.
- Regression: a generated program past the budget yields the capacity outcome on the
  one-shot CLI and through the compile host.
- Bound the time to refusal if the budget check can run earlier (measured, not assumed).
