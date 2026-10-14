# PERF-SUBSTITUTION-001: content-keyed substitution products

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (MIR materialization and catalogs) |
| Depends on | PERF-PARALLEL-001 |
| Decisions | S5-R95, S5-R104 |
| Profile | stdlib-core |
| Status | queued; priced carry from PERF-PARALLEL-001 (stub) |

## Goal

Key substitution by content so that materialization results survive identity shifts and replay deterministically.

## Priced scope

Owner: substitution and catalog owner (`MirMaterialization.substituteWithCatalog`).

| Item | REPAIR or NEW | Price and evidence |
| --- | --- | --- |
| SUB.1 | NEW | Content-keyed substitution products with total symbolic identities and complete normalization and catalog inputs; exact result and work. |
| SUB.2 | NEW | Deterministic publication of substitution-generated applications, callables, tuples and structural types; canonical replay reproduces catalogs and current-context IDs. |
| SUB.3 | REPAIR | Keep R95 Refuse/Propagate/Scope until content-keyed replay is proven total; failure and cancellation are never retained. |

## Acceptance

Hit, miss and access work exact; fresh = incremental = jobs 1/2/8.

Source: the [Sprint 5 record](../assessments/perf-parallel-001/README.md) and its member matrices. This is a stub; expand it
into a full specification before implementation.
