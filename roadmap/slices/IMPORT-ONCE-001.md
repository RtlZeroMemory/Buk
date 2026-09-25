# IMPORT-ONCE-001: admit each imported bundle once per compilation session

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (projection trust, import admission) |
| Depends on | the in-process library memo from the 2026-09-24 reconciliation (landed) |
| Unblocks | the Std slices that add generic code (capacity rule, SB15: STRING-001, ITER-TERMINAL-001, PARSE-001, ITER-ADAPT-001, HASH-001, HASHMAP-001, QUEUE-001, together with CAPSULE-PRIVATE-DISPATCH-001); COMPILER-CACHE-001 (persistent cache) |
| Decisions | CC1, CC2, CC3; SB15, P2 |
| Profile | stdlib-core |
| Status | landed |

Split out of [COMPILER-CACHE-001](COMPILER-CACHE-001.md) as its part 1
("Import once"). By coordinator decision CO1 (a wave-2 process decision kept
in the coordinator's record, not in the decision log) this slice ran
concurrently with VIEW-SELF-COPY-001 (lane C's other writer); the paths are
disjoint.

## Goal

A session that compiles several packages against the same dependencies (the
numeric-policy qualification session, a native build's dependency graph)
decodes and admits each imported `.bki` bundle once and shares the admission.
The session's imported bytes grow with the number of distinct bundles, not with
the number of qualifications or consumers.

## Why now

Strict numeric-policy session imports were the wave's binding capacity
constraint: 99,128,198 bytes, or 73.86% of the 134,217,728-byte limit, at
5cb0635. Every KB of Kernel.bki cost about 80–90 KB of session imports because
each of the 38 qualifications (19 packages × 2 targets) re-opened, re-verified
and re-charged every bundle in its graph, and every memo hit replayed those
charges. In-flight Std slices were about to add 6–7 more points
(STDIN-001's `Std.IO.Buffered` alone 5.8). The Std slices that add generic code
wait on this part under the capacity rule (SB15).

## Design

- **One immutable admission, one handle per consumer (CC3).**
  `ProjectionBundle.readImage` reads an archive once into a bounded private
  image (at most 16 MiB) and records the SHA-256 of its exact bytes. Opening,
  authenticating, verifying and every later lazy section read (generic
  capsules, relations, targets, tooling, native companions) use that image and
  never the file again. Each section read still rechecks its content hash. The
  result of admission, `AdmittedBundle`, holds no per-consumer state. A
  consumer gets its own `VerifiedBundle` handle through `Projection.consume`,
  with its own record of observed sections, seeded from the sections that
  verification observed.
- **Admission identity (CC1).** `Projection.admissionIdentity` hashes exactly
  what admission reads: the image bytes, the trust key (authority and
  public-key hash), the expected package and the cohort. This is structural:
  `admit` and `admissionIdentity` both take one opaque `AdmissionInputs` value
  and read nothing else, so a later input to admission has to become a field
  of that value and therefore of the key. The compiler build is
  fixed within the process, and the table never outlives its session.
  Authority, target and profile are consumer-side facts. Each consumer applies
  them to its own handle: authenticated canonical type keys, raw FFI, trusted
  and canonical-Std checks in its compilation, and the memo key's authority
  scope for the library it compiles. They therefore never enter the shared
  value. Target has a consumer-side check: `loadTarget` rejects an overlay
  whose triple differs from the consumer's (BKI501), and it runs on the
  consumer's own handle. No consumer-side check reads a dependency bundle's
  profile: the bundle records none, and the library memo key separates
  profiles (`profile` and `root-profile`).
- **Session owner.** `ImportAdmission` (new, `src/Buk.Compiler/ImportAdmission.fs`)
  holds one table per `CompilationWork`. `SourceFreeDependencies.loadLibraryDependency`
  is the single library-import route: producer verification, dependency
  loading and published-package consumers. It admits through that table, so
  there is no second cache route. The one-shot test loader
  (`loadSourceFreeDependency`) composes the same `admit`. An identity is
  admitted at most once per session: its outcome, a shared admission or its
  rejection, is served to every later consumer of that identity, and only
  successes count as retained admissions. Different bytes are admitted afresh.
  Concurrent consumers of one identity may race to admit it; all continue
  from the first published outcome.
- **Accounting (CC2).** `QueryExecutor.ChargeDistinctWork` charges an amount
  at most once per request for a given limit and identity. Every call is
  recorded in active `CaptureWork` traces, so `LibraryCompilationMemo` traces
  carry each import as a distinct charge. A replayed trace charges an identity
  exactly when the replaying request has not charged it yet. The numeric-policy
  report's `importedBytes` is therefore the sum of the distinct admitted
  bundles, whatever the memo held when the session started.

## Meaning of the numeric-policy limit

In the numeric-policy session, an aggregate session that is a single request,
`MaxImportedBytes` (128 MiB) now bounds the distinct bundle image bytes the
session admits. That is the decode and verify work the session actually
performs, and it bounds proportionally the admissions its table retains.
Ordinary builds charge no imported bytes, as before. It still bounds real
work, now per distinct bundle rather than per consumer. It no longer counts a
consumer's rehydration of an already admitted bundle into its own semantic
context. That work stays proportional to the per-bundle limits (16 MiB
archive, 4 MiB section) and to the package graph. `mirWork` is unaffected.

## Measurements (this machine, lib at the candidate)

| Quantity | Before (5cb0635) | After |
| --- | --- | --- |
| Strict numeric-policy session imports | 99,128,198 bytes (73.86%) | 13,093,440 bytes (9.76%) |
| Numeric-policy `mirWork` | 6,449,255 | 6,449,255 |
| Numeric-policy report | byte-identical across runs | byte-identical across runs; identical to the baseline except `importedBytes` |
| Numeric-policy wall time (A/B, machine load 60–82%) | 42–45 s | 43–50 s (no measurable change) |
| `bukc build dogfood/bsum/buk.toml`, first run then repeats (A/B, load 54–97%) | 27.2 s, 26.3 s, 24.8 s | 23.5 s, 26.0 s, 21.9 s |
| bsum `measure native` wall | 25.4 s | 23.3 s |
| bsum bundle admissions | 23 full admissions | 9 admissions, 14 shared (`import-admission-hit`) |
| bsum executable | identical SHA-256 before and after | |

The inventory identity (`af735505…`) and the report hash are deterministic:
two runs after the change produce byte-identical reports. bsum stays far from
the 5 s warm target, because dependency compilation dominates (19–21 s of
`compile-dependencies`). The persistent cache in COMPILER-CACHE-001 owns that
win. Every bsum run is "cold" at the process level; the numbers differ only by
OS file cache and JIT warmth.

## Acceptance

- The numeric-policy session charges exactly the sum of its distinct bundles,
  and a warm process memo reports the identical result (test
  `a numeric-policy session charges exactly its distinct bundles on cold and warm memos`).
- Hostile inputs: a byte flipped after the first admission, a section rewritten
  with a recomputed hash, a bundle signed by a foreign key, and a different
  trust key, package or cohort. Each is admitted afresh and rejected, never
  served from the shared admission. A rejected identity is rejected once per
  session and charged once, and a refused charge admits nothing.
- Concurrent consumers of one session share one admission and keep separate
  handles and observation sets.
- A consumer for another target that reuses a shared admission is still
  refused the other target's overlay (BKI501), exactly as without sharing.
- An ungranted root in the same session as a granted one still gets PRJ032.
- Replayed and recomputed distinct charges agree from any starting request,
  through nested captures, and a latched capacity crossing is still reported,
  including through a replay.
- A second aggregate session over a warm isolated memo replays every library
  and charges exactly what the cold session charged; an ordinary session
  charges no imported bytes.

## Tests

- `tests/Buk.Tests/ImportAdmissionTests.fs` (10): sharing and per-consumer
  handles, bytes changed after admission, trust/package/cohort separation and
  forged bundles, target isolation on a shared admission, concurrent
  consumers continuing from one admission, a rejected identity rejected and
  charged once, a refused charge, distinct charging, the numeric-policy
  session end to end (cold and warm process memo, and an isolated warm memo
  with asserted replays and an uncharged ordinary session), and authority
  isolation in a shared session.
- `tests/Buk.Tests/QueryTests.fs` (1 new): distinct request work under charge,
  replay, per-limit identity, new requests, capacity latching, nested
  captures, replayed capacity crossings and negative amounts.
- No corpus cases: no language or Std behavior changes.

## Carried over

The post-compile authority bracket test for the in-process memo stays with
COMPILER-CACHE-001: this slice does not change `LibraryCompilationMemo`. So
does the producer's retained-bytes check (`verifiedBundleBytes` compares the
bytes read before and after verification, not the verified image itself). The
staging directory is process-owned, and a persistent cache must retain exactly
the admitted image.

## Documents and ledgers updated

`compiler/incremental-compilation.md`, `compiler/projection-interface.md`,
`status/compiler-architecture.json`, `development/decision-log.md` (CC1–CC3,
SB15 bookkeeping), `roadmap/roadmap.md`, `roadmap/slices/README.md`, and the
specs that named COMPILER-CACHE-001 part 1.
