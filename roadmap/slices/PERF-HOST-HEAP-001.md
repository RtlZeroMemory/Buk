# PERF-HOST-HEAP-001: compile-host retained heap

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | B (host retention) |
| Depends on | PERF-PARALLEL-001 |
| Decisions | Sprint 4 GT4 (R125); FRONT5 R1 |
| Profile | stdlib-core |
| Status | queued; priced carry from PERF-PARALLEL-001 (stub) |

## Goal

Bound the compile host heap growth over the 50k 50-cycle workload (target 5% after cycle 10).

## Priced scope

Owner: `LibraryCompilationMemo` physical-product retention.

| Item | REPAIR or NEW | Price and evidence |
| --- | --- | --- |
| R125 | REPAIR | GT4 +32.04%; FRONT5 reproduced +31.52%; physical byte arrays explain 99.63% of the 110 MB growth; query and admission root counts are fixed. |

## Acceptance

Heap after cycle 10 within 5%; all runtime and work oracles of the 50-cycle workload pass.

Source: the [Sprint 5 record](../assessments/perf-parallel-001/README.md) and its member matrices. This is a stub; expand it
into a full specification before implementation.
