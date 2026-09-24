# COMPILER-CACHE-001: persistent artifact cache with stable local trust

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (projection trust) |
| Depends on | the in-process library memo from the 2026-09-24 reconciliation |
| Unblocks | part 1: the Std slices that add generic code (capacity rule, SB15); fast CLI builds, a warm compiler daemon later, DIST-001 (source-free distribution, formerly "D10"; reuses the trust model) |
| Decisions | P2, SB15 |
| Profile | stdlib-core |
| Status | queued (design gate on trust) |

## Goal

A second `bukc build` of an unchanged dependency graph does not recompile Std.
Target: Rift about 15 s → 3–4 s on a warm cache.

## Why now

Measured on Rift: `compile-dependencies` is 11.5 s of 14.8 s (78%). Trust is an
ephemeral per-process RSA key (`localProjectionSigner`/`localProjectionTrust`
from `ProjectionAuthority.createEphemeral` in `src/Buk.Compiler/CompilationHost.fs`), so
no `.bki` can be reused across processes. Every build recompiles, signs, decodes
and re-verifies all of Std.

## Parts and order

This slice lands in two parts; part 1 may land alone under W4.

1. **Import once (first).** The numeric-policy qualification session, and any
   other session that compiles several packages against the same dependencies,
   decodes and admits each imported bundle once and shares it. Today every KB of
   Kernel.bki costs about 80–90 KB of session imports across 38 qualifications
   (TEXT-001 measurements). The Std slices that add generic code wait for this
   part (capacity rule, SB15; see the roadmap's cross-lane table). Acceptance:
   the session's imported bytes grow with the number of distinct bundles, not
   with the number of qualifications, and the numbers before and after are
   recorded.
2. **Persistent cache** (the rest of this spec).

## Design gate (48-hour default)

Recommended: a **per-user local trust root**.
- A key is generated once and stored under the user profile (DPAPI-protected on
  Windows, 0600 file on Linux).
- The local artifact cache (`%LOCALAPPDATA%/buk/cache/<toolchain>/<key>` or
  `$XDG_CACHE_HOME`) stores signed `.bki` and object artifacts keyed by the
  content identity already used by the in-process memo (lock identity + target +
  profile + toolchain + compiler build identity + authority facts).
- On load, verify the signature against the local trust root and re-run the
  existing admission checks.
- Distribution trust (DIST-001) stays separate: a cache hit never makes an artifact
  distributable.

## Scope

- Cache layout, keying, signature, admission on load, eviction (size cap) and
  `bukc cache clean`.
- Reuse from the harness and the test suite (tests in one process already hit
  the in-process memo; separate test processes benefit here).
- Telemetry in `bukc measure`.

## Carried over from the 2026-09-24 review

- Add the missing in-process memo test: the post-compile authority bracket
  ("authority inputs changed during library compilation") fails closed and
  retains nothing.

## Acceptance

- A warm second build of Rift shows no dependency compilation in measure output
  and produces the same executable hash.
- A corrupted cache entry (flipped byte) is rejected and rebuilt, never used.
- A different compiler build identity misses.
- A concurrent build of the same key by two processes is safe (atomic rename).

## Documents and ledgers to update

`compiler/incremental-compilation.md`, `compiler/projection-interface.md`
(local trust root versus distribution trust).
