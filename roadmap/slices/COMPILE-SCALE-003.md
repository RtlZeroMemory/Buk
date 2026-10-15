# COMPILE-SCALE-003: edit-to-executable latency on the user path

| Field | Value |
| --- | --- |
| Lane | C (compiler throughput) |
| Minimum review tier | C |
| Depends on | COMPILE-SCALE-002 (landed) |
| Profile | stdlib-core |
| Status | superseded by the [compiler performance plan](../compiler-performance-plan.md) (COMPILER-PERF-PLAN-001, proposed 9 October 2026): items 1 and 6a → PERF-REDUNDANT-001 and PERF-PRODUCTS-001; 3 → PERF-VERIFY-001 (closed by it, [sprint record](../assessments/perf-verify-001/README.md)); 4 and 7 → PERF-PRODUCTS-001; 5 → PERF-PARALLEL-001; 8 → PERF-IDENTITY-001 (superseded/closed at its scoped serial query boundary through owner merge of PR77; finer HIR/dependency/MIR translation products remain PERF-PARALLEL-001 T5.8). Item 2 (Linux ReadyToRun qualification) and item 6's publisher self-test stay queued in lane H |

## Goal

The physical `bukc build` a user runs, from the edit to a runnable executable,
becomes fast. [COMPILE-SCALE-002](COMPILE-SCALE-002.md) delivered reusable
compiler products and the ReadyToRun compiler; its throughput and latency targets
were not met. This slice carries them, ordered by the measured bottlenecks below.

## Starting evidence

COMPILE-SCALE-002's latest medians on the shared Windows development machine, with
the ReadyToRun compiler and the baseline profile
([R2R assessment](../assessments/compiler-performance-r2r-2026-10-05.md)):

| Program | Cold | Unchanged | Private edit | Public dependency change |
| --- | ---: | ---: | ---: | ---: |
| bsum (729 lines) | 5.56 s | 0.73 s | 2.51 s | 5.46 s |
| generated program (49,641 lines) | 36.0 s | 1.22 s | 33.0 s | not measured |

Where the time goes, from that slice's reports and traces:

- **MIR is fully verified five times per compile.** `MirAdmission` runs the full
  verifier after SemanticGeneric and again after each of the compiler's own
  transforms (Instantiated, Specialized, Primitive, CodegenReady); each pass also
  re-materializes generic applications and functions. In the 50k trace,
  verification owners (Flow, Borrow, PreFlowCleanup) allocate about 63% of all
  managed bytes; lowering allocates about 6%. The MIR phase chain is half of the
  50k edit (17 s of 34 s).
- **Every CLI invocation starts from zero.** It re-admits the nine Std bundles
  with full verification (about 220 ms), re-prepares imports (about 630 ms
  physical, about 30 ms in a retained session), hashes the 66 MB `lld-link.exe`
  in every link verification after plan creation already hashed it, and on an
  unchanged build rewrites the root object, copies every dependency object and
  `.bki`, and relinks.
- **Native emission is one serial whole-root module** at LLVM's default machine
  code level. It verifies the module twice even when no pass pipeline runs, and
  round-trips the object through a temporary file (8.4 s at 50k).
- **The incremental unit is the package.** A retained 50k edit reuses 5,025 of
  5,026 body lowerings and still takes about 13 s of planning.
- **Std builds from source** on a first build per compiler identity (about 5.8 s
  of bsum's cold build).
- **The corpus is dominated by per-test toolchain work**, not compilation: in the
  pre-COMPILE-SCALE-002 corpus trace, linker discovery processes, toolchain and
  link-plan hashing and linking take about half of the attributed samples, and
  MIR verification about 1%.

## Work, in order

Each package states its expected gain first, starts with a throwaway experiment
that measures its ceiling on physical bsum and the 50k program, and stops with a
report if two approaches miss its gate.

1. **Baseline and corpus.** Re-measure the table above on the current tree. Run
   the identical complete corpus filter before and after each package that can
   affect it, with counts, failures and elapsed time.
2. **Linux ReadyToRun.** Qualify locked restore, R2R publication and execution
   on Linux ([R2R-BUILD-001](R2R-BUILD-001.md) landed for Windows only).
3. **Verify once** ([VERIFY-CONSOLIDATE-001](VERIFY-CONSOLIDATE-001.md) item 3). *Closed by [PERF-VERIFY-001](PERF-VERIFY-001.md).*
   Price it with a local flag that skips the four post-transform verifications.
   Run the corpus and the borrow matrix with those verifiers in record-only mode:
   any rejection of a program SemanticGeneric accepted is a transform defect or a
   misplaced source rule, fixed at its owner. Then make it one policy parameter of
   the admission owner: production verifies SemanticGeneric and every imported
   `.bki`; `BUK_VERIFY=paranoid`, the MIR verifier and hostile tests and the S3
   corpus run all five. Delete the later-phase proof and receipt machinery this
   supersedes. Apply the same rule to the duplicated LLVM module verification.
4. **Process-level reuse.** A retained build host over the existing driver with a
   small NativeAOT client, completed-link reuse that leaves unchanged outputs
   untouched, persisted admission receipts, toolchain identity leases revalidated
   by file identity, and object emission to memory.
5. **Native partitions** under the ratified decision CS-NATIVE1, then parallel
   emission of misses with one LLVM context and target machine per worker.
6. **Store hygiene**: `cache clean` and eviction remove retired store schema
   directories (`library-v1` is orphaned since the v3 executable store).
   Add a self-test of the ReadyToRun publisher's reuse decision (equal manifest,
   one IL change, policy change, invalid previous image).
7. **Prepared Std**: a harness or CLI step that builds Std into the
   authenticated store once per compiler identity; report first builds with
   prepared Std separately from an empty cache.
8. **Body-level incremental work**: file-relative syntax, stable semantic
   identities without absolute offsets or foreign dense IDs, complete per-body
   semantic products with observed dependencies, and SCC-scoped summary
   invalidation. Acceptance is that unchanged bodies are not visited, not that
   their visits hit a cache.

## Decisions to propose when this slice starts

- **VC1.** Production compiles verify SemanticGeneric MIR and imported `.bki`;
  the four post-transform verifiers run in paranoid mode, tests and S3. Amends WB3.
- **CC1a.** Successful bundle admissions persist across processes, keyed by the
  compiler build identity plus CC1's inputs; consumer checks stay fresh (OC12).
- **LK1.** Toolchain content hashes are taken once per host or process lifetime and
  revalidated before each launch by volume, file ID, size and last-write time.
- **CORPUS1.** The inner-loop corpus runs in production mode; S3 runs it paranoid.

## Targets

Sub-millisecond edit-to-executable builds are not physically achievable: the
linker alone takes about 70 ms for bsum. Sub-millisecond targets apply only to a
retained host's no-op detection and single-body diagnostics.

| Scenario | First gate | Target |
| --- | ---: | ---: |
| bsum unchanged build | ≤150 ms | ≤30 ms |
| bsum private edit to runnable executable | ≤1 s | ≤200 ms |
| bsum first build with prepared Std | ≤1.5 s | ≤0.5 s |
| 50k private edit | ≤10 s | ≤2 s |
| 50k cold | ≤15 s | ≤5 s |

## Acceptance

- The physical CLI is the headline metric: three interleaved rounds, runtime
  oracles outside the timer; retained-API numbers are supporting evidence only.
- Same-policy object, executable and `.bki` parity, unchanged diagnostics, and
  every hostile-input test; a new layout or policy compares fresh, incremental,
  serial and parallel builds under that policy.
- The identical complete corpus before and after, with counts and elapsed time.

## Item 8 closeout

[PERF-IDENTITY-001](PERF-IDENTITY-001.md) owns file-relative parsing, stable
declaration/function identities, body replay and SCC contract cutoff. The
combined 50k ordinary-host indication binds 1 body, replays 4,215 and lowers 1
function. Demand visits and 388 transient verification recomputations remain;
unchanged bodies are not claimed unvisited. Per-body HIR, fine dependencies,
total MIR translation and per-instance products are priced carries in
[PERF-PARALLEL-001](PERF-PARALLEL-001.md#t58-priced-sprint-4-carries), which owns
the remaining item-8 granularity. The [sprint record](../assessments/perf-identity-001/README.md)
preserves this boundary; Linux R2R qualification and the publisher self-test
remain queued in lane H.
