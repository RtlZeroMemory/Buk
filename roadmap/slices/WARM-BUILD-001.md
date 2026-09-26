# WARM-BUILD-001: the warm-build floor of the root package compile

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (compiler hot paths across phases) |
| Depends on | COMPILER-CACHE-001 (landed) |
| Unblocks | the finishing map's "builds in under 5 s warm" criterion |
| Decisions | OG1, P2, PC1–PC5 (the persistent cache it builds on) |
| Profile | stdlib-core |
| Status | queued (owner directive of 2026-09-26: start right after COMPILER-CACHE-001) |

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

| Case | Expected |
| --- | --- |
| bsum warm build (fresh process, warm cache) | under 5 s, interleaved 3x against the base on this machine, with the shared-machine caveat stated |
| bsum cold build and numeric-policy session imports | no regression |
| Every change | behavior-preserving: byte-identical projected identities and hashes, diagnostics and test results |

## Documents and ledgers to update

`development/fsharp-code-standards.md` (a short "hot paths" section with the
rules applied) and `compiler/incremental-compilation.md` (the measured warm
numbers).
