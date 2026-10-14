# PERF-LLVM-COLD-001: cold LLVM emission under 2 seconds at 50k

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (LLVM backend) |
| Depends on | PERF-PARALLEL-001 |
| Decisions | S5-R121, S5-R122, S5-R137; CS-NATIVE2-PARTITION1 |
| Profile | stdlib-core |
| Status | queued; priced carry from PERF-PARALLEL-001 GT5 (stub) |

## Goal

Meet spec T5.5's cold LLVM acceptance: 50k cold LLVM emission of 2 s or less at jobs 8, with byte-identical partition objects.

## Priced scope

Owner: LLVM backend (`LlvmLowering`, `MirTypeKeys` and the per-partition lowering inputs).

| Item | REPAIR or NEW | Price and evidence |
| --- | --- | --- |
| LLVM-F5 | REPAIR | Whole-program tables are re-derived for each partition (`MirTypeKeys.ofProgram` and siblings; final review S5-R121/R122). At GT5, `llvm-emit` for the 50k cold build was 5.13 s at jobs 8, 4.65 s at jobs 16 and 14.43 s at jobs 1, over 151 partitions. Derive the program tables once per emission plan and share them read-only across workers. |
| Scaling | investigation | Jobs 8 and jobs 16 differ little. After LLVM-F5, price the remaining per-partition fixed cost and the worker scaling before any further change. |

## Acceptance

50k cold `llvm-emit` at most 2 s at jobs 8 at N=5 (plan §6). Partition objects stay byte-identical for every job count and between fresh and incremental builds (NativePartition parity). A one-body edit still re-emits at most two partitions.

Source: the [GT5 gate](../assessments/perf-parallel-001/gate.md) and the [Sprint 5 record](../assessments/perf-parallel-001/README.md). This is a stub; expand it into a full specification before implementation.
