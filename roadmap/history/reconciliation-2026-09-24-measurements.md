# 24 September 2026 reconciliation: measurements

This note records the timing and resource figures behind the performance claims
in the [roadmap](../roadmap.md#landed-in-the-24-september-reconciliation) entry
for the 24 September 2026 reconciliation. They are one-off local measurements on
the development machine, not benchmark results or release budgets. Each figure
names the run that produced it.

## In-process library compilation memo

Measured by the library-cache agent on a shared CPU (other lanes were running).
An F# script called `Service.measureNative` three times in one process, so the
later calls could reuse memoized library compilations. Each cell holds the two
repeated measurements (a / b) reported for that run.

| Workload | Before the memo | With the memo | At the final memo commit |
| --- | --- | --- | --- |
| Rift, repeated in-process build | 8.1 s / 9.0 s | 3.24 s / 3.23 s | 2.65 s / 2.49 s |
| Weave, repeated in-process build | 7.5 s / 7.6 s | 1.90 s / 1.76 s | not recorded |
| `NativeCollectionTests` class | 6 min 58 s / 6 min 45 s | 4 min 01 s / 3 min 46 s | not recorded |

The memo helps only repeated builds inside one process. It does not change a
single cold CLI build; a persistent cross-process cache is COMPILER-CACHE-001.

## Full test suite

- Integrator run on 8805900 (12 xUnit threads): 2,990 of 2,992 tests passed in
  7.3 min of test time (7.7 min wall including the harness). The 2 failures were
  stale pins in `CompilerPrimitiveInventoryTests` (the xUnit thread count still
  pinned at 8, and literal CLI flag lookups flagged by the identity-minting
  scanner); 32782ad fixed both. Peak memory was 44 GB of the machine's 62 GB.
  That headroom is why 32782ad pins xUnit parallelism to 12 threads.
- Integrator run on beb03ba (the review candidate, tree ea1caee): 3,039 of
  3,039 tests passed in 7 min 30 s of test time (7.6 min wall), with test
  evidence issued.

## `truth` check

`pwsh ./tools/buk.ps1 truth` took 82.5 s before the reconciliation and about
1 s after it. Two changes produced the drop: repository text is enumerated with
`git ls-files` instead of a directory walk, and the accumulated test artifacts
under `.buk/test-artifacts` were cleaned up.
