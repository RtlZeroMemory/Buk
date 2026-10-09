# COMPILER-PERF-PLAN-001: the measured compiler performance plan

| Field | Value |
| --- | --- |
| Lane | C (docs only) |
| Minimum review tier | as computed by the harness |
| Depends on | ERA1-INTEGRATION-001 (landed at `8c1767cb`) |
| Unblocks | PERF-REDUNDANT-001 → PERF-PRODUCTS-001 → PERF-VERIFY-001 → PERF-IDENTITY-001 → PERF-PARALLEL-001 |
| Decisions | VC1, VC1-R, CORPUS1, CC1a (not adopted), XR1, ECUT1, LK1, MW1, HS4, RA1, ID1, DS1, FP1, CS-NATIVE2, HOST1, SGC1 (decided under the owner's delegation) |
| Profile | docs |
| Status | landed (docs); the plan is accepted and its decisions decided under the owner's delegation (9 October 2026) |

## Goal

Replace the unmet, unordered compiler-speed backlog with a measured, attributed
and verified plan that makes the compiler fast across all three budgets
(compile work, suite and S3 time, `bukc build` latency) and lays the long-term
architecture, executed as five sequential sprints.

## Deliverables

1. [Compiler performance plan](../compiler-performance-plan.md): targets, target
   architecture, sprint order, definition of done, measurement protocol,
   decisions, risk register, verification log.
2. [Baseline assessment](../assessments/compiler-performance-baseline-2026-10-09.md):
   measurements at `8c1767cb`, attribution, claim ledger.
3. Sprint specs: [PERF-REDUNDANT-001](PERF-REDUNDANT-001.md),
   [PERF-PRODUCTS-001](PERF-PRODUCTS-001.md), [PERF-VERIFY-001](PERF-VERIFY-001.md),
   [PERF-IDENTITY-001](PERF-IDENTITY-001.md), [PERF-PARALLEL-001](PERF-PARALLEL-001.md).
4. Decision-log rows (section "2026-10-09: compiler performance plan").
5. Roadmap: the performance pass is the next delivery step; COMPILE-SCALE-003,
   VERIFY-CONSOLIDATE-001, QUERY-DRIVER-001 and WARM-BUILD-002 are marked
   superseded by the sprints that absorb them.

## Acceptance

- Every number in the plan and the assessment names its command and raw-data
  location, and every task names the measured cost it removes.
- `pwsh ./tools/buk.ps1 validate -Profile docs` passes (truth, links, anchors).
- The owner delegated the decisions (9 October 2026); the plan is delivery step 1.
