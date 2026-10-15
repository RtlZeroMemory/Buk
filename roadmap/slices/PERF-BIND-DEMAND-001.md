# PERF-BIND-DEMAND-001: demand-gated parallel binding tasks

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | B (binder scheduling) |
| Depends on | PERF-PARALLEL-001 |
| Decisions | S5-R87, S5-R97 |
| Profile | stdlib-core |
| Status | queued; priced carry from PERF-PARALLEL-001 (stub) |

## Goal

Create private binding tasks on demand instead of when the reuse frame is built, and remove the remaining one-shot front-end overhead.

## Priced scope

Owner: binder (`BinderNodes.ordinaryBodies`).

| Item | REPAIR or NEW | Price and evidence |
| --- | --- | --- |
| RF-2 | REPAIR | A warm retained request at width privately binds every body and discards the tasks (correctness unaffected). Lazy or per-body task creation at the same owner. |
| O1 | REPAIR | Parse/HIR and residual retained recording one-shot overhead; S5-R45 removed the binder share, with allocation savings but no end-to-end speedup. |

## Acceptance

Bind counters and outputs identical at jobs 1/2/8; no dispatch change outside the owner.

Source: the [Sprint 5 record](../assessments/perf-parallel-001/README.md) and its member matrices. This is a stub; expand it
into a full specification before implementation.
