# HARNESS-S3-SPEED-001: a shorter S3 without a weaker gate

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | C (the S3 sample is publication evidence; `tools/`) |
| Depends on | none |
| Unblocks | faster landings for every later slice |
| Decisions | HS1, HS2, HS3; P1; owner request of 8 October 2026 |
| Profile | foundation |
| Status | landed |

## Goal

Bring the S3 wall time down substantially, toward 13–15 minutes, without
weakening any gate. The tests, assertions and coverage stay the same. So do the
deterministic borrow-matrix sample (`BUK_BORROW_MATRIX_BASE` reproduces it)
and the evidence semantics of the receipt.

## Why now

The owner asked for this slice on 8 October 2026 because the ~30-minute S3
slows every landing. The measurements below come from PR66's S3 receipt and
TRX (MEMORY-SAFETY-003).

- The S3 took 28.6 min: about 2.5 min of build and 26 min of tests. The tests
  step ran 7,779 tests on 12 xUnit threads, 11,290 test-seconds in all.
- Every test except one had finished by minute 16. The p95 was 14.6 min and
  the p50 8 min.
- The exception was the borrow-matrix sample, a single Fact that ran for
  24 min 22 s: "built 3005 case(s) in-process in 1408 s with 1 worker(s)".
- The cause of the single worker: `tools/borrow-matrix.ps1` derived its default
  worker count from `[Environment]::ProcessorCount`. That run set the
  process-local `DOTNET_PROCESSOR_COUNT=1`, so .NET (and so pwsh) reported one
  CPU on a 16-thread host.
- Without the sample, the end of the suite was set by serial collections that
  started late. `CorpusTests1` started at minute 11.9 and ended at 16.1. The
  corpus shards `CorpusTests3` and `CorpusTests5` ran about 700 s each.
- Other long single tests:
  - `ResidualConstructionNativeTests`: two groups, 151 s and 96 s.
  - `ResidualReplacementNativeTests`: 107 s and 89 s.
  - The O2 locked-build identity Fact of `OptimizationTests`: 194 s.
  - The published-artifact engine agreement of `BorrowMatrixToolTests`:
    164 s. That class took 415 s in all.

## Scope

1. **Worker count from the real logical CPU count.** The default `-Jobs` of
   `borrow-matrix.ps1` reads the operating system's logical CPU count:
   - `NUMBER_OF_PROCESSORS` on Windows;
   - `nproc` on Linux and macOS, falling back to `getconf _NPROCESSORS_ONLN`;
   - `[Environment]::ProcessorCount` only when neither answers.

   `DOTNET_PROCESSOR_COUNT` therefore does not affect it. The cap is
   unchanged: half the count, at least 1 and at most 8. `-Jobs` stays the
   explicit override.
2. **The S3 sample in shards.**
   - The plan stays one shared, deterministic plan. Its base, seed and cases
     are unchanged, and it is written once per test process.
   - `plan` assigns every case exactly one of four shards (`shards`, and each
     case's `shard`, schema `buk.borrow-matrix-plan.v2`). Twin groups take
     shards round-robin in plan order, and a twin shares its base case's shard,
     so every twin comparison happens within one shard.
   - The test classes `BorrowMatrixSampleShard0Tests` to
     `BorrowMatrixSampleShard3Tests` are separate xUnit collections. Each one
     builds its own shard's cases.
   - The shards share one worker pool, so at most the plan's `jobs` cases build
     at once across all of them. Compiles that time out in any shard count
     toward the plan's `stopAfterTimeouts`.
   - Each shard classifies its cases with `classify -Shard <n>`, which writes
     `shard-<n>/results.json` and `shard-<n>/report.md`. The classify gate
     fails the shard's test on the same classes as before.
   - The shared plan step asserts the following, and a failure there fails
     every shard:
     - the plan holds every hand-written regression;
     - there is one class per shard, so a missing class fails the other
       shards;
     - no shard is empty;
     - the shards are disjoint and their union is the plan.
   - A failed or missing shard is therefore a failed test, and the `tests`
     step fails on it.
3. **Long serial collections split** into separate xUnit collections, with
   their bodies and assertions unchanged:
   - The corpus runs as 16 shards instead of 8 (`CorpusTests0` to
     `CorpusTests15`). The existing partition test still covers them.
   - The `set-owned` and `source-free` residual groups get their own classes,
     `ResidualOwnedReplacementNativeTests` and
     `ResidualSourceFreeNativeTests`.
   - Three engine-agreement Facts move out of `BorrowMatrixToolTests`. The
     in-process snapshot Fact goes to `BorrowMatrixSnapshotEngineTests`. The
     published-artifact Fact and the fake-compiler Fact for both engines go
     to `BorrowMatrixArtifactEngineTests`.
4. **Determinism.** A new tool test builds one fake-compiler plan with 1 and
   with 4 workers, and as two shards that share 3 workers. It checks that the
   recorded outcomes are byte for byte equal. A second test checks that two
   shards over shared workers of `Jobs` 2 never run more than two compiles at
   once, and that a timeout in one shard stops the other shard's later cases.
   The runner's self-test checks:
   - the shard assignment, twin grouping included, with twin cycles refused;
   - `classify -Shard`, including an empty shard and a plan without `shards`;
   - that actions other than `classify` refuse `-Shard`.

   Each sample class takes its shard index from its own name, which is the
   only source of the index.
5. **Deterministic compiler builds (HS3).** Authority grants bind the compiler
   assemblies' MVIDs. Two S3 runs of tree `6de3866b` passed the tests
   (7,784 of 7,784, `dotnet test` 13.7 min against about 26 before) but failed
   numeric-policy with PRJ032 "compiler build identity changed": the S3 full
   rebuild did not reproduce the build the grants were issued against.
   - The cause is F# parallel compilation, which makes rebuilds
     non-deterministic: two rebuilds of Buk.Mir, Buk.Semantics and bukc give
     different hashes.
   - In SDK 10.0.303, `Microsoft.FSharp.NetSdk.props` defaults
     `ParallelCompilation` to true, and `Microsoft.FSharp.Targets` passes the
     empty item `@(ParallelCompilation)`, so `-p:ParallelCompilation=false` has
     no effect.
   - `Directory.Build.props` therefore passes `--parallelcompilation-` in
     `OtherFlags` and suppresses FS0075, which marks that flag "for test
     purposes only" and which `TreatWarningsAsErrors` would otherwise make an
     error.
   - The validation policy states that S3 requires deterministic builds.
6. **Documents:**
   - the validation policy's borrow-matrix sample paragraph, with a note on the
     worker count;
   - `tests/borrow-matrix/README.md`;
   - the comments in `tools/buk.ps1` and `tools/borrow-matrix.ps1`;
   - the corpus and test-suite mapping documents;
   - the shard count in `CONTEXT.md` and `CLAUDE.md`.

Out of scope, recorded as a measured follow-up: raising `maxParallelThreads`
(12) in `xunit.runner.json`. The 12 xUnit threads, the sample's workers and
the child processes of the native tests already saturate the 16 logical CPUs.
A change there needs a full-suite measurement. The O2 locked-build Fact
(194 s) stays one Fact: its iterations share one package lock, and each
profile's stale-lock check depends on the previous profile's lock, so it
cannot be split without rewriting the body. Its class started at minute 0 and
ended at 5.8 in the measured run.

Possible follow-up (review finding H7, measured at this slice's S3): each
shard's `Parallel.ForEach` may hold up to `jobs` thread-pool threads, which
block on the shared worker gate. With 4 shards and 8 jobs, up to 24 threads
wait at once. Correctness is unaffected, because compiles and their time
limits run on dedicated threads and the case-limit clock starts only after the
gate is taken. Other suite tests can still be slowed while the pool injects
threads. The alternatives were rejected for now:
- a per-shard degree (`jobs / shards`) would leave workers idle at an uneven
  tail;
- one shared queue across the shards is a larger redesign of the engine.

Take it up if the S3 shows thread-pool starvation.

## Acceptance

1. With `DOTNET_PROCESSOR_COUNT=1` in the environment, the default worker
   count still comes from the real logical CPU count (runner self-test).
2. Every planned case is built and classified exactly once across the four
   shards. The shard union equals the plan and the shards are disjoint
   (asserted in the shared plan step).
3. A failing shard fails its test. A missing shard class fails the other
   shards.
4. The outcomes are equal for 1 worker, 4 workers and two shards that share
   3 workers.
5. Test-step estimate: about 13.6 min at 12 threads, which is the floor set by
   the 9,828 test-seconds outside the sample. S3 should then take about
   16–17 min. The coordinator measures the real number at this slice's S3.
6. Two successive `build -Full` runs produce byte-identical compiler
   assemblies (HS3), so grants issued against one build cover the S3 rebuild.

## Measurements

These runs used the harness from this slice's worktree with
`pwsh ./tools/buk.ps1 test -Filter ...` and without `DOTNET_PROCESSOR_COUNT`.
The host has 16 logical CPUs and other lanes were active, so absolute times
vary by about 10%.

| Run | Filter | Run id | Result |
| --- | --- | --- | --- |
| Sample, before (base `5b05b3e5`) | `Category=BorrowMatrixSample` | `6b877cfc272b47d3974f72ae4791cdd4` | One Fact, 8 workers. 3005 cases built in 219 s; test 4 min 9 s; `dotnet test` 252 s. ok 2962, unsupported 3, known-failure 40. |
| Sample, after (round 1, `4a030401`) | `Category=BorrowMatrixSample` | `17fdb72e55194742b8efbf77e4a39933` | Four shards, 8 shared workers. 752/751/751/751 cases built in 234–244 s; shards 4 min 20 s to 4 min 31 s; `dotnet test` 274 s. The same totals: ok 2962, unsupported 3, known-failure 40. |
| Sample in PR66's S3 | (full suite, `DOTNET_PROCESSOR_COUNT=1`) | `10218d66af484a54818e22eb3b7a4db1` | 1 worker; 3005 cases in 1408 s; test 24 min 22 s. After this slice, the default ignores `DOTNET_PROCESSOR_COUNT`, so an S3 gets 8 workers (runner self-test). |
| Tool tests, after (round 1) | `Category=BorrowMatrix` | `d6e7181961724d4aaa8ae21a078ec39e` | 18 tests passed. `BorrowMatrixToolTests` 96 s, `BorrowMatrixArtifactEngineTests` 58 s, `BorrowMatrixSnapshotEngineTests` 23 s: 96 s as parallel collections, against 177 s serial in the one former class (415 s in PR66's loaded S3). |
| Residual groups, after (round 1) | `FullyQualifiedName~owned collections discharge residual resource payloads` | `be596e1ee7674ad2838fb3d42b545bd7` | 11 groups passed in 33 s. The two former two-group classes ran serially: 20.9 + 20.9 s and 21.6 + 33.7 s. Their longest collection is now 33.7 s (`source-free`). |
| Focused checks (round 1) | `outcomes are identical`, `corpus shards run every case`, `residual payload groups are each`, `self-test passes` | (inner loop) | 4 of 4 passed. |
| Tool tests (round 2, `1b078c1b`) | `Category=BorrowMatrix` | `824a6de513af4ba8ae6e6ea4775bc6d2` | 19 of 19 passed in 1 min 28 s, including the new shared-workers Fact (1.9 s), the determinism Fact and the runner self-test (37 s). |
| Determinism (round 4, with `--parallelcompilation-`) | `build -Full` twice | (harness builds) | Full rebuilds took 95 s and 90.3 s, against 61–66 s with parallel compilation: about +25 s. The SHA-256 prefixes of the 8 compiler assemblies were identical in both builds: Buk.Base `C3CB527C`, Buk.SourceSyntax `5ACCCC20`, Buk.Semantics `BC0D7C7C`, Buk.Mir `4AA1B329`, Buk.Codegen `1C238BC3`, Buk.Backend.Llvm `EE110EE7`, Buk.Project `C6784A63`, bukc `EA8F43E5`. These match the coordinator's two full solution rebuilds with the same flag. With parallel compilation, two rebuilds differed. |
| Sample (round 2, `1b078c1b`) | `Category=BorrowMatrixSample` | `e381a9181f5848a8821ea8c023544f5a` | 4 of 4 shards passed; 752/751/751/751 cases built in 236–239 s each with 8 shared workers, 0 timeouts; 4 min 26 s. The same totals: ok 2962, unsupported 3, known-failure 40. |

The sample's wall time on an idle-ish host stays about four minutes at 8
workers. The shards bound the workers rather than add any; in these runs the
four shards took about 10% longer than the single Fact, within the host's load
noise. The S3 saving comes from the worker count: 1 worker in PR66's S3, 8 now,
so about 24 min falls to about 4–5 min. Sharding gives each shard its own
verdict and report, and the four classifications run in parallel.
