# WARM-BUILD-001: the warm-build floor of the root package compile

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (compiler hot paths across phases) |
| Depends on | COMPILER-CACHE-001 (landed) |
| Unblocks | the finishing map's "builds in under 5 s warm" criterion, with [R2R-BUILD-001](R2R-BUILD-001.md) |
| Decisions | WB1–WB3; OG1, P2, OC12, PC1–PC5 (the persistent cache it builds on) |
| Profile | stdlib-core |
| Status | landed |

## Goal

bsum builds warm in under 5 s on the development machine. The persistent
dependency cache already removes dependency compilation.

## Why now

COMPILER-CACHE-001 took bsum's warm build from about 17 s to about 9 s.
`compile-dependencies` fell from about 13–15 s to about 0.7 s. What remains is
the root package compile (`compile-consumer`, about 7 s warm against 2.5–2.9 s
in a cold build) plus LLVM emission and linking. In a warm process, the root
compile pays the JIT warm-up that a cold build pays inside dependency
compilation. A probe measured about 3.5 s of JIT compilation time (about 32,000
methods), 0.2 s of GC pause and about 3.5 GB of managed allocation in the root
compile, for a five-module program.

This slice's own profile (sampled thread time and allocation ticks with
`dotnet-trace`, cold and warm) confirmed the cache writer's findings and
corrected two of them:

| Finding | Measured at base |
| --- | --- |
| `ProjectionBundle.loadGeneric` had no memo: 83 loads of 32 distinct capsules in the root compile | capsule verification was 57% of all managed allocation in a cold build (7.0 of 12.3 GB) |
| each capsule verification re-verified the whole public semantic index | `verifySemanticIndex` 6.0 GB cold; still about 12% of a warm build after the memo (moved to [WARM-BUILD-002](WARM-BUILD-002.md)) |
| `projectedDispositionCopyUnder` was partially applied but not staged | 2.5 GB cold; its declaration `Map` was the largest single allocation type (1.9 GB) |
| MIR admission re-verified sealed input (eight verifications, five needed) | about 1.1 GB cold |
| `verifyBoundaryLoans` rebuilt body-level catalogs (call relations, three reachable-type sets, import maps) for every function | 1.6 GB cold |
| codegenReady fingerprinted every admitted MIR body by reflection for a check only a test hook reads | about 0.45 s warm |
| runtime settings | contrary to the earlier probe, tiered PGO off and ReadyToRun both gave clear wall-time gains once the verification waste was gone |

## Scope

In the owner's order:

1. Algorithmic waste in the root compile: repeated admission, verification,
   rehydration or instantiation, caches that miss, and repeated traversals.
2. Hot paths:
   - arrays, `ResizeArray` or pooled buffers instead of list chains;
   - hashed lookup tables instead of `Map`/`Set` where lookups dominate;
   - value options, struct tuples and records;
   - no `sprintf`/`%A` in keys, fingerprints or hot paths;
   - no closures or `seq {}` in inner loops;
   - spans where they matter.
3. Runtime settings last: GC mode, tiered compilation and PGO, ReadyToRun, and
   NativeAOT feasibility for bukc, each with interleaved before/after numbers.

## Out of scope

Weakening any verifier. Parallel compiler paths (OG1). Changing projected
identities, hashes or diagnostics, unless a deliberate reported bug fix
requires it.

## Acceptance

Targets:

| Case | Expected |
| --- | --- |
| bsum warm build (fresh process, warm cache) | under 5 s, interleaved 3x against the base on this machine, with the shared-machine caveat stated |
| bsum cold build and numeric-policy session imports | no regression |

Behavior preservation:

| Rule | Expected |
| --- | --- |
| outputs | byte-identical objects and executables; every `.bki` section byte-identical (the manifest carries the per-process signature and differs between any two runs) |
| diagnostics and tests | identical; every existing test passes |
| memos | a memo returns exactly what the computation returns, keyed by every input it reads (WB1), and replays the computation's observable side effects (observed sections) |
| verification | no check is skipped: a value is verified once by the transition that constructs it (WB3); trust-boundary and per-consumer authority and target checks are unchanged (OC12) |
| work accounting | counted work may only fall where a duplicate verification is removed; the change is reported |

## Landed

Six commits, each with its measured gain in its message:

1. capsule verification outcomes kept per admission, keyed by the capsule hash
   and expected cohort, with observed sections replayed per consumer (WB1);
   disposition-copy tables staged once per index;
2. sealed MIR input no longer re-verified (WB3; VERIFY-CONSOLIDATE-001 item 2);
3. boundary-loan body catalogs derived once per body;
4. the CodegenReady fingerprint taken by its only reader (WB3);
5. `TieredPGO=false` for bukc (WB2);
6. tests for the capsule memo (shared outcome, observations, cohort key,
   failure) and for the staged disposition-copy query.

Measurements, bsum, interleaved runs on scratch `BUK_CACHE_DIR` and
`BUK_CACHE_KEY_DIR`, on the shared development machine where other lanes run
(medians of 3 runs unless stated):

| Run | Base | Candidate |
| --- | --- | --- |
| warm, final | 8.8 s (COMPILER-CACHE-001 main) | 5.5 s |
| cold, final | 17.7 s | 9.3 s |
| warm managed allocation | 3.62 GB | 1.59 GB |
| cold managed allocation | 11.53 GB | 3.73 GB |
| `compile-consumer`, warm / cold | 7.3 s / 2.7 s | 4.1 s / 1.3 s |
| numeric-policy over `lib` (session imports) | 35.9–41.3 s | 17.8–23.1 s |

The progression in one earlier interleaved run (warm medians): base 9.9 s,
the verification fixes 8.3 s, with `DOTNET_TieredPGO=0` 7.8 s, with
ReadyToRun 5.6 s, with ReadyToRun and tiered PGO off 4.8 s (4.1 s best). A
second run isolated tiered PGO (6.9 s to 5.7 s) and the fingerprint move (5.7 s
to 5.45 s). The warm target is therefore reached only with ReadyToRun, which
touches the harness and the shared build definitions:
[R2R-BUILD-001](R2R-BUILD-001.md) (lane H) delivers it. The remaining
verification floor (the public index inside each capsule verification, the
re-planned codegen unit) is [WARM-BUILD-002](WARM-BUILD-002.md).

Deliberate differences: the numeric-policy report's `mirWork` falls from
6,860,686 to 6,466,424 because three duplicate MIR verifications per pipeline
no longer run (WB3); the report is otherwise identical. The hostile-mutation
check `tryAdmitCodegenReadyUnchecked` fingerprints the authenticated body when
it runs, before its forge, instead of at admission.

## Documents and ledgers to update

`development/fsharp-code-standards.md` (a "hot paths" section with the rules
applied), `compiler/incremental-compilation.md` (the measured warm numbers),
`compiler/projection-interface.md` (capsule outcomes per admission),
`compiler/mir.md` (a sealed input is not verified again), the decision log
(WB1–WB3), VERIFY-CONSOLIDATE-001 (item 2 landed here), the lane C and H rows,
the finishing map's Era-1 build row and bsum pain point 21.
