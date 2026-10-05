# R2R-BUILD-001: a ReadyToRun bukc for user-facing builds

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | C (all of `tools/` and shared build definitions) |
| Depends on | WARM-BUILD-001 |
| Unblocks | the finishing map's "builds in under 5 s warm" criterion |
| Decisions | WB4 (this slice carries the under-5 s row), WB2 (tiered PGO off); OG1; OD10 (harness-only publication) |
| Profile | stdlib-core; lands solo (it touches `tools/` and shared build definitions) |
| Status | landed for Windows with [COMPILE-SCALE-002](COMPILE-SCALE-002.md) (5 October 2026); Linux execution is unqualified and carried by [COMPILE-SCALE-003](COMPILE-SCALE-003.md) |

## Goal

bsum builds warm in under 5 s through the compiler a user runs. The plain
`build` inner loop and the in-process tests stay JIT-compiled, so no lane pays
the crossgen cost on every build.

## Why now

WARM-BUILD-001 removed the repeated verification in the root package compile
and turned tiered PGO off. What remains of the warm build is mostly JIT
warm-up: the root compile takes about 4 s warm against about 2 s when the same
code runs after dependency compilation in a cold build. Its measurements
(interleaved on scratch caches, shared development machine) were, for warm
bsum:

| Compiler | Warm wall, median (range) |
| --- | --- |
| COMPILER-CACHE-001 base (JIT) | 9.9 s (9.7–11.8) |
| WARM-BUILD-001's first three commits (JIT) | 8.3 s (7.8–8.9) |
| the same, `DOTNET_TieredPGO=0` | 7.8 s (5.7–7.9) |
| the same, ReadyToRun | 5.6 s (5.3–7.8) |
| the same, ReadyToRun and `DOTNET_TieredPGO=0` | 4.8 s (4.1–5.5) |

WARM-BUILD-001's landed JIT compiler, with tiered PGO off in its
runtimeconfig, measured 5.5 s against 8.8 s for its base in a later
interleaved run. The ReadyToRun images came from `dotnet publish
-p:PublishReadyToRun=true` of `Buk.Compiler` (Buk.* and FSharp.Core), which
took about 40 s on top of an up-to-date build.

## Scope

1. The harness produces a ReadyToRun `bukc` next to the JIT one, incrementally:
   crossgen runs only for own-IL or outgoing dependency-catalog misses. The
   catalog binds reachable public references and exact implementation images;
   affected consumers recross conservatively. Crossgen/runtime packs are pinned
   in the lock files (locked restore keeps working).
2. That `bukc` is the compiler wherever a user-facing compiler runs: `grants`,
   `measure`, dogfood builds and CLI-driven tests. The in-process tests and the
   `build` inner loop keep the JIT assemblies.
3. The persistent cache key (decision PC5) distinguishes the two compilers
   exactly as it distinguishes any two compiler builds; if their identities
   differ, a warm cache primed by one is not reused by the other.

## Out of scope

NativeAOT (the compiler uses reflection in `StructuralFingerprint` and
reflection-based formatting in identity strings). Changes to compiler
behavior.

## Acceptance

| Case | Expected |
| --- | --- |
| warm bsum through the ReadyToRun `bukc` | median under 5 s, interleaved at least 3x against the JIT compiler on scratch `BUK_CACHE_DIR`/`BUK_CACHE_KEY_DIR`, shared-machine caveat stated |
| GC settings on the ReadyToRun compiler | `gcConcurrent=0` and a larger gen0 budget re-measured interleaved; kept only with a gain beyond run-to-run noise |
| outputs | the ReadyToRun and JIT compilers produce byte-identical objects and executables and identical `.bki` sections (the signed manifest aside) for bsum and the Std packages |
| incremental crossgen | a private leaf compiler edit changing only bukc recrosses one assembly; a Buk.Semantics edit recrosses only its affected IL/catalog closure, retaining upstream/external images; added time and actual own-IL/crossgen counts are reported separately, including no-op zero-crossgen |
| `build` inner loop and in-process tests | unchanged time and behavior |
| locked restore | `build -Full` with locked restore passes with the crossgen pack pinned |

## Documents and ledgers to update

`development/validation-policy.md` and the harness help (which compiler each
command runs), `compiler/incremental-compilation.md` (the warm numbers), the
finishing map's Era-1 build row.

## Draft qualification, 5 October 2026 (historical; see Status)

The [frozen assessment](../assessments/compiler-performance-r2r-2026-10-05.md)
records 441 focused passes, final harness self-tests, Windows locked full build,
three interleaved JIT/R2R ordinary rounds with native/BKI/runtime parity, private
Semantics/leaf edits, unchanged and competing cold publication, and nine bounded
GC-setting runs. Bsum unchanged/private medians are 0.729/2.508 s; forced
dependency-warm recomputation is 2.497 s. GC defaults remain unchanged.

The owner stopped the session at this feature. Linux engine unavailability,
full corpus/final Tier C/S3 and landing remain open. Current unchanged timing
already met under 5 s with JIT; the historical warm experiment used a different
recomputation path. This draft evidence does not mark the finishing-map row done.
