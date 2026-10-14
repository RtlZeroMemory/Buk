# PERF-HIR-BODY-001: per-body HIR lowering and verification products

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (HIR verification and admission) |
| Depends on | PERF-PARALLEL-001 |
| Decisions | S5-R58, S5-R72 |
| Profile | stdlib-core |
| Status | queued; priced carry from PERF-PARALLEL-001 (stub) |

## Goal

Retain HIR lowering and verification per body, with body dependencies and exact identity and range translation (FRONT5 D3).

## Priced scope

Owner: front-end and HIR query owner.

| Item | REPAIR or NEW | Price and evidence |
| --- | --- | --- |
| H1 | REPAIR | Current 50k edit lower/verify 413 ms / 807 ms and 297 MB / 792 MB allocated (FRONT5, N=5, indicative). The raw lowering product is done; verification and admission are open. |
| H2 | REPAIR | Program-level HIR preparation and checks run once; post-binding facts stay inputs of body admission. |
| H3 | test | Identity, range and dependency matrix: shifted re-commit, callee contracts and effects, unsafe sites, imported/generic/closure/thunk neighbours, fresh oracle. |
| H4 | test | Hostile verifier cases; unsupported translation refuses; cancellation or failure cannot publish checked products. |

## Acceptance

Verifier-only checked construction preserved; diagnostics and work identical to a fresh build.

Source: the [Sprint 5 record](../assessments/perf-parallel-001/README.md) and its member matrices. This is a stub; expand it
into a full specification before implementation.
