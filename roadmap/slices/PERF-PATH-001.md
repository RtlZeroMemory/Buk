# PERF-PATH-001: pathology fixture repricing

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (flow verification and reclaim) |
| Depends on | PERF-PARALLEL-001 |
| Decisions | plan §6 M5 |
| Profile | stdlib-core |
| Status | queued; priced carry from PERF-PARALLEL-001 (stub) |

## Goal

Reprice the remaining work and allocation on the pathology fixtures and repair what has a justified owner fix.

## Priced scope

Owner: binder, HIR, flow-verification and reclaim owners.

| Item | REPAIR or NEW | Price and evidence |
| --- | --- | --- |
| O2 | REPAIR | Remaining PATH binder/HIR work and allocation. |
| PATH.1 | REPAIR | Remaining flow verification work. |
| PATH.2 | REPAIR | Remaining `addReclaims` work, with explicit backing and cleanup; no alternative borrow solver. |

## Acceptance

Exact diagnostics, work and runtime on the affected fixtures; measured-short cost recorded if no repair is justified.

Source: the [Sprint 5 record](../assessments/perf-parallel-001/README.md) and its member matrices. This is a stub; expand it
into a full specification before implementation.
