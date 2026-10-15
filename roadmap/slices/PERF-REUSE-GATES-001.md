# PERF-REUSE-GATES-001: native trust-gate cost on reuse paths

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (native image trust, store publication) |
| Depends on | PERF-PARALLEL-001 |
| Decisions | S5-R117, S5-R128, S5-R130, S5-R131; decision row NATIVE-LLVM-IMAGE1 |
| Profile | stdlib-core |
| Status | queued; priced carry from PERF-PARALLEL-001 (stub) |

## Goal

Bring the no-compile reuse rows (unchanged, missing-output, warm, host cold and prepared) back to the GT4 level without weakening any R79/R80 gate.

## Priced scope

Owner: PARTS store/memo owner (`LibraryCompilationMemo`, `LibraryArtifactStore`, `CompilerBuildIdentity`) with the native image observation owner.

| Item | REPAIR or NEW | Price and evidence |
| --- | --- | --- |
| Batched leaf publication | REPAIR | Host 50k cold `executable-store-publish` 571 ms vs GT4 7 ms: 151 leaves, each with a gate (~1.5 ms), an fsync-ed entry write and an index lock and journal append. Publish one served batch under one index lock and one journal append (INT-5 record in members/parts.md). |
| Cheaper loaded-image binding walk | REPAIR | About 1.0 ms per gate over 547 bindings after INT-5 (from ~2.9 ms); host bsum unchanged `library-cache-hit` 31.6 ms vs GT4 2.2 ms (9 hits x 3 gates). |
| Gate granularity per served batch | NEW (owner decision) | R79/R80 run one check per object served or published; checking once per served batch is a trust-design choice for the owner. The dependency route stays ~0.17 s vs GT4 0.01 s (four ~3.5 ms gates per library hit plus keys). |

## Acceptance

Every R79/R80 refusal and authentication unchanged; reuse rows within 20% of GT4 at N=5 (plan section 6); NativeImage and store suites green.

Source: the [Sprint 5 record](../assessments/perf-parallel-001/README.md) and its member matrices. This is a stub; expand it
into a full specification before implementation.
