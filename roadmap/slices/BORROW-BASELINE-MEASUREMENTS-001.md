# BORROW-BASELINE-MEASUREMENTS-001

| Field | Value |
| --- | --- |
| Parent | [BORROW-BASELINE-001](BORROW-BASELINE-001.md), T1.2 and T1.6 |
| Status | provisional focused/tool qualification; final measurements and numerical freeze pending |
| Base | fetched main `f542889c50698bcf42873b74bb2dd5ba39918eeb` |
| Dependency | frozen [SOLVER evidence member](BORROW-BASELINE-SOLVER-EVIDENCE-001.md), merged without squashing at `a269bfef0f9746bfd4e259628bbfe70f8805d3e8` |
| Minimum review tier | C with the parent integration |
| Final prerequisite | PERF-PARALLEL-001 landing, combined INT candidate, serialized measurement lease |

Implement genuine counted loan and boundary-summary workloads through the existing
`scale` and `measure` owners. Preserve compiler verdicts and ordinary codegen.
Source preparation is authorized before the performance prerequisite under BR8;
all observations remain provisional until the combined candidate is re-anchored.

The [methodology](../assessments/borrow-baseline-measurements-001/methodology.md),
[gate-table draft](../assessments/borrow-baseline-measurements-001/gate-table.md),
[fixture manifest](../assessments/borrow-baseline-measurements-001/source-fixtures.json)
and [completion matrix](../assessments/borrow-baseline-measurements-001/completion-matrix.md)
own this member's finite scope. INT freezes the parent's final gate table from
actual post-performance measurements and independent review.

Production owners: `tools/compile-scale.ps1` for deterministic generation and
cold workflow samples; `tools/buk.ps1` for parameter forwarding and profiler
evidence validation; `MirSummaryScheduler` for its actual boundary-summary
components and inference counters. Existing NativeBuild/ServiceModel CPU,
process peak and managed-allocation fields remain the telemetry producers.
The frozen SOLVER `BorrowSolve.relationInput` remains the sole input producer;
measurement tests reuse its existing production observer.

Acceptance requires passing generation, missing-telemetry, drift and route
negative checks; actual P/L/A/E and live-width observation for each loan pin;
real recursive SCC sizes versus DAG controls; unchanged admitted relation states;
and untraced N>=5 samples with complete time/memory telemetry. Refusals and
failures remain outcomes, never successful scaling evidence. T1.6 stays incomplete
unless the equivalent 4k chain is attributed or refuted on the final tree.

No new harness, solver algorithm, fuzz generator, Std edit, verdict change,
member S3 or publication is in this member.
