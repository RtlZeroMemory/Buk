# NATIVE-IMAGE-DELAY-STATUS-001: native image non-success delay-loader status

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (native image trust) |
| Depends on | PERF-PARALLEL-001 |
| Decisions | S5-R79, S5-R81; decision row NATIVE-LLVM-IMAGE1 |
| Profile | stdlib-core |
| Status | queued; priced carry from PERF-PARALLEL-001 (stub) |

## Goal

Execute the genuine non-success delay-loader status branch that S5-R81 left open, so the refusal path has executed evidence.

## Priced scope

Owner: native image observation owner.

| Item | REPAIR or NEW | Price and evidence |
| --- | --- | --- |
| R81 | REPAIR (evidence) | The refusal path exists and was never executed; no status was faked. |

## Acceptance

An executed test reaches the branch and refuses; Windows qualification R79 stays 272/272.

Source: the [Sprint 5 record](../assessments/perf-parallel-001/README.md) and its member matrices. This is a stub; expand it
into a full specification before implementation.
