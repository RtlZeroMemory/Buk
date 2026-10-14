# PERF-FRONT-COLD-001: cold front end under 1.5 seconds at 50k

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (binder, query engine) |
| Depends on | PERF-PARALLEL-001 |
| Decisions | S5-R87, S5-R137 |
| Profile | stdlib-core |
| Status | queued; priced carry from PERF-PARALLEL-001 GT5 (stub) |

## Goal

Meet spec T5.2's acceptance: the 50k cold front end, from parse through HIR verify, in 1.5 s or less at jobs 8, with output, diagnostics and work identical for every job count.

## Priced scope

Owner: binder (`BinderNodes`) and the HIR lowering and verification owners. [PERF-HIR-BODY-001](PERF-HIR-BODY-001.md) and [PERF-BIND-DEMAND-001](PERF-BIND-DEMAND-001.md) cover the retained edit route only; this slice covers the cold route.

| Item | REPAIR or NEW | Price and evidence |
| --- | --- | --- |
| Cold bind | REPAIR | GT5 50k cold, jobs 8: `sf-bind` 2,186 ms. At jobs 16 it is 2,069 ms and at jobs 1 it is 3,922 ms, so parallel binding saves less than half. Price the serial merge, the canonical work replay and the private-fork setup per body. |
| Cold HIR lowering and verification | REPAIR | GT5 jobs 8: `sf-hir-lower` 324 ms and `sf-hir-verify` 710 ms, which the parallel route does not reduce. Price per-body parallel HIR with one `HirCallSummaryOracle` per worker (spec T5.2 carry). |

Measured total at GT5, jobs 8: 3.29 s against 1.5 s (exclusive phase sum, indicative).

## Acceptance

50k cold front end at most 1.5 s at jobs 8 at N=5 (plan §6). Identical results for jobs 1, 2 and 8 over bsum, the 50k program and the corpus.

Source: the [GT5 gate](../assessments/perf-parallel-001/gate.md) and the [Sprint 5 record](../assessments/perf-parallel-001/README.md). This is a stub; expand it into a full specification before implementation.
