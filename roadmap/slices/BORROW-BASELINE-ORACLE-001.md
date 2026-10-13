# BORROW-BASELINE-ORACLE-001: native memory-error oracle

| Field | Value |
| --- | --- |
| Parent | [BORROW-BASELINE-001](BORROW-BASELINE-001.md), T1.4 |
| Minimum review tier | C |
| Depends on | PERF-PARALLEL-001 for final authority |
| Status | provisional implementation under owner BR8 |
| Profile | parent stdlib-core; no member S3 |

Implement one poison/quarantine mechanism in the existing LlvmStorage owner. Keep
provider authentication, captured authority, cleanup, capacity admission and logical
storage balance. Every successful physical resize moves and preserves its prefix;
a failed resize leaves its original alive. Retain physical Scratch reservations and
children until process termination, retiring them at actual lexical and function
exits after armed cleanup and evaluated return/failure payloads. Trap keeps fatal
semantics; successful startup teardown adds the canary sweep to the existing leak trap.

BuildRequest snapshots BUK_RUNTIME_ORACLE. Abi admits exactly `none` and
`poison-quarantine-v1`, and CodegenPolicy carries that identity through driver,
library, executable and link caches. Instrumented emitted library objects require
the matching native anchor. Corpus/matrix consumers use this same contract and
record actual mode and ordered object identity before execution. Unknown modes
fail closed. No semantic verdict changes are authorized.

Pin the exact H08 source with the callable-site argument-access application removed
in a distinct test-only compiler image; boundary events, crossing, operand reads,
moves and loans remain ordinary. Pin normal exit 42 and poisoned exit 221. Pin a
raw native free/read control against the actual emitted owner and a c1 read-through
Scratch claim control. Preserve original c1/c3 outcomes and C33's contract-unsound
classification regardless of detection.

The [assessment](../assessments/borrow-baseline-oracle-001/README.md) and
[completion matrix](../assessments/borrow-baseline-oracle-001/completion-matrix.md)
retain O01–O25 and R1–R13. The mandatory region proof uses the same emitted
reservation/child/end helpers as Scratch; unavailable Arena source routing is an
explicit acceptance question, never a waiver or an executed Arena claim. Final
measurement, reviews, S3 and sprint completion belong to post-performance INT.
