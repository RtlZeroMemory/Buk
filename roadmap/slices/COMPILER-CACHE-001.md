# COMPILER-CACHE-001: persistent artifact cache with stable local trust

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (projection trust) |
| Depends on | IMPORT-ONCE-001 (lane C, landed); the in-process library memo from the 2026-09-24 reconciliation |
| Unblocks | fast CLI builds, a warm compiler daemon later, DIST-001 (source-free distribution, formerly "D10"; reuses the trust model) |
| Decisions | OD4 (owner ruling, 2026-09-25, amendment 4: trust root, authentication and lifecycle), OC12 (shared admission never shares consumer grants), OG1, P2; CC1–CC3 (from IMPORT-ONCE-001); PC1–PC5 (this slice) |
| Profile | stdlib-core |
| Status | landed (part 2; part 1 landed as IMPORT-ONCE-001) |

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

## Decided trust model (OD4)

The owner chose option (a), a per-user local signing key, on 25 September
2026, with amendment 4. The gate is closed; the requirements below are the
contract.

### Threat model

- The key authenticates cache entries against accidental corruption,
  truncation, stale or mismatched entries, and writes by other users or by
  processes that cannot read the user's key.
- **A per-user key is not a security boundary against arbitrary same-user
  code.** Code running as the same user can read the key (or ask the
  platform store to use it) and sign any entry. The cache does not claim
  otherwise, and nothing downstream treats a cache hit as stronger evidence
  than that.
- **Cache trust is separate from distribution trust.** A cache hit never makes
  an artifact distributable, never satisfies a DIST-001 producer pin, and a
  distribution pin never admits a cache entry. The cache key and the
  distribution signing keys are different keys with different stores.

### Key storage policy

- **Windows:** the key is generated once per user, stored under the user
  profile and protected with current-user DPAPI (not machine scope), the same
  mechanism that signs authority grants. This policy applies to the cache key
  only; grant signing is unchanged (on non-Windows hosts grants keep their
  injected signing key).
- **Linux:** the key is a file under the user's configuration directory
  (`$XDG_CONFIG_HOME/buk/`, or `~/.config/buk/`), created with mode 0600 in a
  directory with mode 0700 and owned by the user. The compiler refuses a key
  file or directory that is group- or world-accessible or owned by another
  user, and reports how to repair it; it never loosens or silently recreates
  a key.
- **macOS (when that target is admitted):** the key is stored in the user's
  login Keychain as a generic password item restricted to the user. Until the
  macOS host is admitted, the cache is disabled there rather than falling back
  to a weaker store.
- On every platform: a missing key is generated once; a key that cannot be
  read or is malformed disables the persistent cache for that build (with a
  diagnostic in `bukc measure` and verbose output) and never falls back to an
  unsigned cache. Rotation (`bukc cache clean --rotate-key` or equivalent)
  deletes the key and every entry signed with it.

### Entry authentication and lifecycle

- **Authenticated identity.** Each entry signs a manifest that binds the cache
  input identity (the complete build key below) to the exact `.bki` bytes and
  the exact native-object bytes of that build, plus every other payload the
  consumer requires from the entry (the request-work trace that replay uses,
  runtime payloads or native companions where present). A `.bki` from one
  entry can never be paired with the object of another: the pair is one
  signed unit.
- **Complete build keys.** The key covers everything the in-process
  `LibraryCompilationMemo` key covers today (snapshot identity with manifest
  and full source bytes, dependency identities and each direct dependency's
  key, resolved native inputs, target triple and full target, profile,
  toolchain, compiler build identity and projection cohort, root profile and
  toolchain facts read by dependent compilation, the root-scoped RawFfi,
  trusted and canonical-Std grant scopes, request limits and aggregate-work
  mode) plus the cache schema version. Full source identity stays in the key
  (OC11): a grant that survives an edit never makes a stale compiled package
  reusable.
- **Atomic publication.** A writer builds the entry in a private temporary
  file in the cache directory and publishes it by an atomic rename; readers
  never see a partial entry. Two processes publishing one key both succeed or
  one wins, and either result is a complete valid entry.
- **Bounded immutable reads.** An entry is read once, with bounded sizes, into
  a private immutable image (the IMPORT-ONCE-001 `BundleImage` discipline);
  verification and every later use read that image, never the file again.
- **Ordinary admission.** A verified entry's `.bki` passes the ordinary
  authenticate and verify route (CC1–CC3) exactly like a freshly compiled
  bundle. The cache adds a trust source; it removes no check.
- **Per-consumer authority.** Each consumer applies its own grants, target
  overlay and authority checks to its own handle (CC1, OC12). A shared
  admission or a cache hit never lends one consumer's grants to another and
  never skips a consumer's target or authority check.
- **Retain exactly the verified bytes.** The producer retains the bytes it
  verified and publishes those, never bytes from a second read. This closes
  the producer read race found by IMPORT-ONCE-001's review
  (`verifiedBundleBytes` in `PackageCompilation` read, verified, then
  re-read, so a change A→B→A during verification would verify B and retain A).
- **Eviction and clean.** A size cap evicts whole entries (least recently
  used); `bukc cache clean` removes entries; eviction never leaves a manifest
  without its payloads.

## Scope

- Cache layout, complete keys, entry signing and verification, admission on
  load, eviction (size cap), key storage per platform, and `bukc cache clean`.
- Reuse from the harness and the test suite (tests in one process already hit
  the in-process memo; separate test processes benefit here).
- Telemetry in `bukc measure` (hit, miss, rejected-with-reason, disabled).

## Carried over from the 2026-09-24 review

- Add the missing in-process memo test: the post-compile authority bracket
  ("authority inputs changed during library compilation") fails closed and
  retains nothing.
- The producer read race above: retain exactly the admitted image before a
  cache entry can outlive the process (now an OD4 requirement).

## Acceptance

| Case | Expected |
| --- | --- |
| A warm second build of Rift in a fresh process | no dependency compilation in measure output; the same executable hash as a cold build |
| Fresh-process reuse of bsum's Std graph | cache hits for every unchanged dependency; bsum runs with the same output as a cold build (native execution) |
| A flipped byte in a cached `.bki`, object or manifest; a truncated entry | rejected with a recorded reason and rebuilt, never used |
| Object/interface substitution: an entry's object replaced by another entry's object, or its `.bki` by another entry's `.bki`, each individually validly signed | rejected (the signed pair does not match) and rebuilt |
| An entry signed by a different key (another user's key, a rotated key) | rejected and rebuilt |
| A changed source byte, manifest byte, dependency, native input, target, profile or toolchain fact | cache miss; the package recompiles |
| A different compiler build identity or projection cohort | cache miss |
| Changed authority: a grant added, removed or changed for the root | cache miss for every key that includes the changed scope; no consumer receives another consumer's grant |
| Two consumers with different grants sharing one dependency entry | each applies its own authority checks; the one without the grant is rejected by its own check |
| Two processes building the same key concurrently | both builds succeed; the cache holds one complete valid entry |
| A writer killed between writing and renaming (interrupted write) | no partial entry is visible; the next build rebuilds and publishes normally |
| The key file on Linux made group- or world-readable | the cache is refused with a repair diagnostic; the build succeeds without the cache |
| Missing or unreadable key store | the cache is disabled for the build with a diagnostic; never an unsigned fallback |
| The producer read race (a file changed A→B→A during verification) | the published entry holds exactly the verified bytes (focused test with an injected change) |
| A cache hit used as distribution evidence (a DIST-001 pin check) | refused |

## Tests

F# tests with fresh processes (never only the in-process memo), private cache
and key directories per test, and native execution of the reused programs.
Linux key-permission tests run on the Linux lane when it exists; until then
the permission check has focused unit tests of its decision function.

## Documents and ledgers to update

`compiler/incremental-compilation.md` and `compiler/projection-interface.md`
(the trust model is stated as accepted design by OWNER-RULINGS-001; confirm
it matches what landed), `status/compiler-architecture.json` for new files,
and the ledger row that owns build caching, with executed evidence only.

## Landed

Part 2 landed on 2026-09-26. Decisions PC1–PC5 record the mechanics that OD4
left open. [Incremental compilation](../../compiler/incremental-compilation.md)
is the canonical description.

- `LibraryCacheKey` (the per-user key per platform, with the Linux permission
  policy), `LibraryArtifactStore` (single-file HMAC entries, atomic publication,
  bounded reads, LRU cap, clean) and `UserDataProtection` (the one DPAPI owner,
  shared with authority grants) are new. `LibraryCompilationMemo` consults the
  store on an in-memory miss when the bukc host attached it. `PackageCompilation`
  re-signs a hit's bundle (`ProjectionBundle.reseal`) and re-admits it through the
  producer's ordinary admission; the producer retains exactly the image it verified.
- CLI: `bukc cache clean [--rotate-key]`. Settings: `BUK_CACHE_DIR`,
  `BUK_CACHE_KEY_DIR`, `BUK_CACHE_MAX_BYTES` (0 turns the cache off).

### Measurements (bsum, this machine, 2026-09-26)

The machine is shared with other lanes. The runs were interleaved three times
against the base build (origin/main 009344a3) while a profiling job was running,
so treat single numbers as noisy.

| Run | Process wall | `compile-dependencies` | `compile-consumer` (root) | Managed allocation |
| --- | --- | --- | --- | --- |
| base | 16.2–18.3 s | 12.4–14.7 s | 2.5–2.7 s | 11.5 GB |
| cold (empty cache) | 16.0–19.5 s | 12.5–15.1 s | 2.5–2.9 s | 11.5 GB |
| warm (fresh process) | 8.9–9.4 s | 0.63–0.78 s (9 hits) | 7.0–7.4 s | 3.7 GB |

The cache for bsum's graph holds 9 entries (1.62 MB). Warm builds skip every
dependency compilation, and each executable ran with exit 0.

The under-5 s target is not reached by the cache alone. In a warm process, the
root package compile pays JIT warm-up that a cold build pays inside dependency
compilation: a probe measured about 3.5 s of JIT compilation time (about 32,000
methods) and 0.2 s of GC pause in a 9.5 s warm build. The root compile also
allocates about 3.5 GB. ReadyToRun publishing did not help (8.2–9.5 s).
[WARM-BUILD-001](WARM-BUILD-001.md) owns the remaining root-compile floor.

### Acceptance evidence

`tests/Buk.Tests/LibraryArtifactCacheTests.fs` (`Category=LibraryCache`) runs
the real bukc host in separate processes, with a private cache and key directory
per test:

- fresh-process reuse, with identical executables and native execution;
- bsum's Std graph reused in a fresh process, with identical executable and
  output;
- flipped bundle, object, trace, authentication-code, key and length bytes,
  magic and truncation, each rejected with its reason and rebuilt;
- object and interface substitution between two validly signed entries, and
  swapped entries (`key-mismatch`);
- foreign and rotated keys;
- changed source, manifest, dependency and profile, each missing exactly the
  affected libraries;
- grant scopes: a shared entry, an ungranted consumer rejected by its own check,
  and a granted consumer that then hits;
- concurrent writers;
- an interrupted write, simulated by the temporary file a killed writer leaves,
  and stale-orphan cleanup;
- an unwritable or malformed key store, and `BUK_CACHE_MAX_BYTES=0`;
- LRU eviction of whole entries;
- a cached interface that fails authentication outside the process that
  resealed it.

In-process cases cover:

- the Linux permission decision function (the Linux lane runs the platform path
  when it exists);
- key creation, reuse, racing first use and rotation;
- the settings parser;
- resealing;
- the producer race (the retained bytes are the verified image even after the
  file changed);
- the carried-over authority bracket: inputs that change during compilation fail
  closed, and nothing is retained or published.

A different compiler build identity or cohort, target or toolchain is a key
input covered by the in-process key tests
(`LibraryCompilationMemoTests`, "every key input beyond the snapshot identity
separates compilations"). The store keys entries by that same key, so a single
test build cannot produce a second compiler build.
