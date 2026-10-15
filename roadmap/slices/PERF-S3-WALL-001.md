# PERF-S3-WALL-001: S3 wall back under 16 minutes

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | C (S3 composition is a publication gate) |
| Depends on | PERF-PARALLEL-001 |
| Decisions | S5-R12, S5-R64, S5-R137; plan §3 (S3 ≤ 16 min) |
| Profile | stdlib-core |
| Status | queued; priced carry from PERF-PARALLEL-001 GT5 (stub) |

## Goal

Bring the S3 receipt interval to the plan's target of 16 minutes or less, without dropping a test, a corpus row or a gate step.

## Priced scope

Owner: S3 composition and test cost owners (test partitioning, harness profile steps).

| Item | REPAIR or NEW | Price and evidence |
| --- | --- | --- |
| Suite size | REPAIR | GT5: the S3 receipt took 23.98 min against GT4's 21.43 min. The tests step took 1,304.99 s wall and 14,932.40 test-seconds, an average concurrency of 11.44 over 11,474 tests (GT4: 11,067). The serial tail is gone (the last one-minute bins were 11.96, 11.98, 7.86 and 1.18), so volume, not ordering, is the cost. |
| In-process tests at jobs 1 | REPAIR | The test host defaults to one compiler job (plan §10.6, T5.1), so in-process compilations do not use the worker budget. Price which classes would gain from an explicit width without changing any job-parity row. |
| Per-native-test gate cost | REPAIR | The R79/R80 native image gates run per served or published object (PERF-REUSE-GATES-001). Price their share of the native test classes and of the corpus `run` mode (2,214 cases, 1,927 s). |

## Acceptance

S3 at most 16 minutes on an authentic receipt. Executed test count is not reduced and every profile step still runs.

Source: the [GT5 gate](../assessments/perf-parallel-001/gate.md) and the [Sprint 5 record](../assessments/perf-parallel-001/README.md). This is a stub; expand it into a full specification before implementation.
