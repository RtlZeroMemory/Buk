# PERF-MIR-IDENTITY-002: contract and verification identity translation

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (MIR identity, retained products) |
| Depends on | PERF-PARALLEL-001 |
| Decisions | S5-R94, S5-R104; decision rows HIR-IDENTITY-CATALOG1, MIR-VALUE-TRANSLATION1, MIR-METADATA-TRANSPORT1, MIR-LOWERED-TRANSPORT1 |
| Profile | stdlib-core |
| Status | queued; priced carry from PERF-PARALLEL-001 (stub) |

## Goal

Extend the Sprint 5 identity transport, which retains only `MirLowered` across identity shifts, to the contract and verification products.

## Priced scope

Owner: MIR identity owner (`MirLowering`, `MirSummaryScheduler`, `MirFlowVerification`, `BodyReuse.encode/decode`).

| Item | REPAIR or NEW | Price and evidence |
| --- | --- | --- |
| ID.3 | NEW | Function-local environment slices at `MirLowering`, `MirSummaryScheduler` and `MirFlowVerification`; every positive and absent read recorded; uncovered reads fail closed. |
| ID.4 | REPAIR | Declaration- and body-relative positions through the existing `BodyReuse.encode/decode` owner (R94-a); imported, source and generated metadata shift exactly; unsupported positions refuse reuse. |

## Acceptance

Shifted re-commit oracles equal fresh builds field by field; refusals are counted; job-count parity.

Source: the [Sprint 5 record](../assessments/perf-parallel-001/README.md) and its member matrices. This is a stub; expand it
into a full specification before implementation.
