# COMPILER-CACHE-001: persistent artifact cache with stable local trust

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (projection trust) |
| Depends on | IMPORT-ONCE-001 (lane C, landed); the in-process library memo from the 2026-09-24 reconciliation |
| Unblocks | fast CLI builds, a warm compiler daemon later, DIST-001 (source-free distribution, formerly "D10"; reuses the trust model) |
| Decisions | P2; CC1–CC3 (from IMPORT-ONCE-001) |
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

## Relation to IMPORT-ONCE-001

Part 1 of this slice ("Import once") landed separately as
[IMPORT-ONCE-001](IMPORT-ONCE-001.md). A session now admits each imported
bundle once (CC1–CC3), which moved the numeric-policy session imports from
73.86% to 9.76% of the limit. What remains here is the persistent cache. It
reuses the admission identity (image bytes, trust key, package, cohort) for its
load-time admission. It does not change the session accounting: a cache hit
still charges each distinct admission once.

Measured at IMPORT-ONCE-001 on this machine under load: `bukc build
dogfood/bsum/buk.toml` takes 22–26 s, with `compile-dependencies` at 19–21 s.
That dependency compilation is what this slice removes; the target is under
5 s warm.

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
- From IMPORT-ONCE-001's review: the producer retains the bytes it read before
  verification and compares them with a second read (`verifiedBundleBytes` in
  `PackageCompilation`), so a change A→B→A during verification would verify B
  and retain A. Retain exactly the admitted image, or check its identity,
  before a cache entry can outlive the process.

## Acceptance

- A warm second build of Rift shows no dependency compilation in measure output
  and produces the same executable hash.
- A corrupted cache entry (flipped byte) is rejected and rebuilt, never used.
- A different compiler build identity misses.
- A concurrent build of the same key by two processes is safe (atomic rename).

## Documents and ledgers to update

`compiler/incremental-compilation.md`, `compiler/projection-interface.md`
(local trust root versus distribution trust).
