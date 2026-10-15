# PERF-MIR-COLD-001: cold MIR within the parallel waves

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (MIR transforms, admission and work accounting) |
| Depends on | PERF-PARALLEL-001 |
| Decisions | S5-R100, S5-R101, S5-R104 |
| Profile | stdlib-core |
| Status | queued; priced carry from PERF-PARALLEL-001 (stub) |

## Goal

Bring the 50k cold MIR stage to the T5.3 target (3 s at jobs 8) inside the existing component and function waves, without a second scheduler or route.

## Priced scope

Owner: MIR phase owners (`MirLowering`, `MirMaterialization`, `MirVerification`, `MirAdmission`).

| Item | REPAIR or NEW | Price and evidence |
| --- | --- | --- |
| T5.3 gap | REPAIR | Indicative MIR-exclusive 10.2 s at jobs 8 on the 50k program (MIR member, shared machine); the dispatched stages are not the bottleneck. Specialize stays serial. |
| FINE.1 | NEW | Per-instance and finer transform products over the existing transitions. Needs stable application and translation identities first. |
| ONCE.1 | REPAIR | Reprice the remaining one-shot specialize/ready/trace overhead after the PR77 family fix; retention-only recording is gated only where exact. |
| SHAPE.1 | REPAIR | Run the existing shape check before P6 refinement at `MirAdmission`/`MirVerification`, preserving source-error precedence and full admission strength. |

## Acceptance

Production mirWork stays exactly 5,344,379 unless a ruling removes work; job-count parity (1, 2, 8) of outputs, work and capacity; corpus and borrow-matrix sample green.

Source: the [Sprint 5 record](../assessments/perf-parallel-001/README.md) and its member matrices. This is a stub; expand it
into a full specification before implementation.
