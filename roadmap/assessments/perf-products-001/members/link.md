# PERF-PRODUCTS-001 member LINK: completion matrix

Member LINK of the Sprint 2 integration wave: T2.2 (lazy projection signer),
T2.5 (completed-link receipt, XR1) and T2.6 (store hygiene). Branch
`slice/perf-products-001-link`, base `9a180efa`. Order: T2.2, T2.5, T2.6.
Packet: `F:/Buk/.buk/orchestration/2026-10-10/perf-s2/packets/link.md`.

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`,
`killed`, `skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`,
`out-of-scope(<reason>, <owner>)`.

Time numbers are indicative (ruling R1): five writers share the machine; A/B
interleaved, N >= 5, medians and ranges. mirWork is exact.

## Tasks

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| T2.2 | Create the process's one projection signer on first seal or reseal, under a lock; trust follows the signer (R6) | open | | Design D2 |
| T2.2-inv1 | One signer per process | open | | `Lazy` (ExecutionAndPublication) is the only creator |
| T2.2-inv2 | Identical bundles and admissions | open | | Existing projection/cache suites; bundle sections unchanged |
| T2.2-test1 | A process whose requests seal nothing creates no signer (non-producing command; root without dependencies) | open | | Child `bukc build --report`: counter `projection-signer-created` absent |
| T2.2-test2 | A producing build creates exactly one signer per process; a second build served from the in-memory memo creates none | open | | Child process: counter = 1; in-process: second build counter 0, process count 1 |
| T2.2-acc | CLI bsum unchanged <= 0.60 s together with T2.5; CLI no-op effect of T2.2 recorded honestly (R6) | open | | R6: a CLI no-op reseals Std store hits, so it still creates a signer |
| T2.5 | Store role `link`: completed-link receipt after admission and authority brackets; hit skips copies, plan verification and the link | open | | Design D5 |
| T2.5-order | Dependency admission and authority brackets run before the receipt check, exactly as today; executable key from the admitted images via the existing function | open | | Receipt check sits after `physical` and its bracket |
| T2.5-key | Key = executable key, ordered object identities, canonical link arguments, leased linker and library identities, native inputs, payload identities, output path | open | | D5 key list; Q1 (environment), Q3 (key capture) |
| T2.5-value | Value = executable SHA-256 and payload hashes | open | | |
| T2.5-oneroute | Hit and miss return identical results, outputs and diagnostics | open | | Publication of objects/interfaces shared by both routes |
| T2.5-od4 | Receipts authenticated like every entry; a receipt never makes a bundle or object trusted | open | | Same HMAC entry format, new receipt tag |
| T2.5-t1 | Delete the executable -> relinked | open | | |
| T2.5-t2 | Flip a byte of the executable -> relinked | open | | |
| T2.5-t3 | Replace the linker (lease) -> miss | open | | Copied linker with an appended overlay byte |
| T2.5-t4 | Unchanged -> no linker process (counter) | open | | `link-execute` absent, `link-store-hit` 1 |
| T2.5-t5 | Revoked grant -> the unchanged build fails | open | | |
| T2.5-t6 | Substituted dependency bundle in the store -> different key, old executable never served | open | | Validly authenticated entry of a variant under the dependency's key |
| T2.5-t7 | A changed payload -> relinked | open | | Source change (key) and destination change (value) |
| T2.5-t8 | A corrupted receipt entry -> rejected and rebuilt | open | | |
| T2.5-linux | Receipt platform-neutral; Linux lease tuple is `fstat` (R9: Linux lane at integration) | open | | Q2 |
| T2.5-acc | CLI bsum unchanged <= 0.60 s with T2.2 (A/B parent and task, N >= 5) | open | | |
| T2.6 | Size and LRU index, authenticated like entries, updated at publish, read at eviction, rebuilt only when missing or invalid | open | | Design D6 |
| T2.6-inv | Eviction policy and bounds unchanged | open | | Exact cap, LRU by recency, keep the entry just published |
| T2.6-churn | Investigate key churn (owner's store: 107,576 entries, 2.3 GB, many equal sizes); record the cause; fix only a key field that varies without affecting output (KEYS' fields -> QUESTION) | open | | Read-only listing after GO |
| T2.6-t1 | Eviction with the index | open | | |
| T2.6-t2 | Corrupted index rebuilt | open | | |
| T2.6-t3 | Concurrent publishers | open | | |
| T2.6-acc | Median publish at 10,000 entries <= 1.2x the median at 100 entries (20 runs) | open | | Q4 |
| READY-ev | `LibraryArtifactCacheTests`, `LibraryCompilationMemoTests`, `ToolchainFileLeaseTests`, `NativeOutputParityTests`, `NativeAdmissionTests`, `ProjectionHostileTests`, touched native link suites, corpus `run/` sample, new tests, numeric policy unchanged, `check` | open | | |

## Design note (Phase A)

### D2 T2.2 lazy signer

- Owner: `CompilationHost`. Delete `localProjectionSigner, localProjectionTrust =
  ProjectionAuthority.createEphemeral ()`; add a private
  `lazy (ProjectionAuthority.createEphemeral ())` (thread-safe, one factory run)
  with `projectionSigner ()`, `projectionTrust ()` and
  `projectionSignerCreated ()` (`IsValueCreated`) plus a process counter of
  factory runs for tests.
- Call sites demand the pair at the use, not at route entry:
  `PackageCompilation.libraryCompiler` replaces `let signer, trust = ...` with
  accessors used inside `compileLibrary` (seal), `admitStored` (reseal) and
  `loadDependencyClosure` (trust); a root without dependencies never touches
  them. When a build's demand creates the pair, it counts
  `projection-signer-created` on its QueryExecutor (visible in `--report`).
  `SourceFreeCompilation` (published-package route) demands trust at its load.
- Tests (about 25 sites in 12 files) move from the values to the accessors.
- R6: a CLI no-op that reseals Std store hits creates one signer; the T2.2
  effect on the CLI no-op is expected to be about zero and is recorded as
  measured; the host removes the rest.

### D5 T2.5 completed-link receipt (XR1)

- Owner: `NativeBuild` link region (after the produced executable object) and
  `LibraryArtifactStore` (role `Link`, file prefix `link-`, receipt tag 2:
  `LinkCompletion { Executable: hash; Payloads: (destination, hash) list }`,
  empty object and trace, bounded). The store comes from the memo's attached
  store under the same rule as executable reuse
  (`LibraryCompilationMemo.linkStore`, beside `executableReuseEnabled`): no
  store, aggregate work or diagnostic verification -> ordinary route only.
- Sequence (one route): admission, authority brackets and `physical` exactly as
  today -> publish root object, dependency objects and `.bki` with the existing
  write-if-changed helpers (each object hashed once, the hash reused for the
  key) -> `use linkScope` -> `resolveNativePlan` -> plan creation (`link-plan`,
  leased identities) -> receipt key -> lookup. Hit: hash the existing executable
  and each payload destination; equal -> return the same record without
  `link-verify`, `link-execute` or payload copies. Miss, rejected entry or
  changed output -> ordinary verify, link and payload copies, then hash the
  executable and payload destinations and publish the receipt (a publication
  failure is a counter, never a build failure; failures, cancellation and
  capacity never publish).
- Key text (length-prefixed fields, schema `buk.link-receipt.v1`): compiler
  identity, executable key, target (triple, data layout, linker kind), linker
  path and leased identity, plan arguments verbatim, ordered objects (path,
  SHA-256), system libraries (path, hash), SDK libraries, native inputs (id,
  kind, path, SDK name, identity) and native order, payloads (id, source,
  destination, loader, identity), output path, and the linker launch
  environment (Q1). Objects are linked from their published copies in the
  output directory, whose paths derive from the output path and package names;
  no staging path reaches the arguments, and each object's content hash stands
  beside its path.
- Telemetry: spans `link-store-lookup`, `-hit`, `-miss`, `-rejected`,
  `-outputs-changed`, `-publish`; counters `link-store-rejected:<reason>`,
  `link-store-publish-failed:<reason>`.
- Tests: new `tests/Buk.Tests/LinkReceiptTests.fs` (Slice native, Category
  LinkReceipt; affinity rule) for T2.5-t1..t8, in-process with a private store
  attached to an isolated memo where possible, child `bukc` with private
  `BUK_CACHE_DIR`/`BUK_CACHE_KEY_DIR` for the grant case. Existing
  `LibraryArtifactCacheTests` that count `*.entry` files or pin the last entry
  under a one-entry cap gain the link entry (exact new counts).
- Unchanged by design: `.bki` copies in the output directory still differ per
  CLI process (ephemeral reseal signature) and are rewritten on both routes, as
  today (Sprint 1 T1.13 note). The memo's per-build staging materialization
  (`PackageCompilation`/`LibraryCompilationMemo.materialize`) feeds admission
  and stays (KEYS/IMPORTS regions).

### D6 T2.6 store index

- Owner: `LibraryArtifactStore`. One journal file `index` in the store
  directory: header (magic, cache key id) and fixed-size records (operation
  add/touch/remove, role, 32-byte key, entry length, sequence, running total
  bytes, live count), each authenticated by HMAC (purpose
  `buk.package-cache-index.v1`) over the previous record's MAC and its body.
  Every mutation (publish, hit touch, eviction, clean, rebuild) runs under an
  exclusive lock file (`index.lock`, FileShare.None, bounded wait; on timeout a
  publish returns `index-busy` without writing and a touch is skipped).
- Publish under the cap: read the last record (total), append one record,
  rename the entry into place: O(1), no directory enumeration. A replaced key
  subtracts the existing file's length. Over the cap: read the journal once,
  order live entries by last sequence (LRU; hits append touch records, which
  replace `SetLastAccessTimeUtc`), retire until within the cap keeping the
  entry just published, then compact (rewrite live records by atomic rename)
  when records exceed twice the live count plus a constant. Rebuild from one
  enumeration (recency from the files' access times, stale temporaries removed)
  only when the index is missing, foreign, malformed or fails authentication.
  Stale-temporary cleanup moves from every publish to rebuild and compaction.
- Tests: new `tests/Buk.Tests/ArtifactStoreIndexTests.fs` (Slice native,
  Category LibraryCache; affinity rule): eviction order with the index,
  corrupted/truncated/foreign index rebuilt, concurrent publishers (index total
  equals the entries' bytes, cap held), publish performs no enumeration (scan
  counter), the 100/10,000-entry publish medians (Q4). The existing LRU test
  drops its `SetLastAccessTimeUtc` aging (recency is the index's).

### Risks

- Q1: binding the whole linker environment makes a no-op miss once after any
  environment change (other terminal); the alternative is an allowlist that can
  miss a linker input.
- Q2: on Linux the clang driver reads unleased implicit inputs (`ld`, crt
  objects, libc linker scripts); a receipt there could serve an executable a
  clean build would not produce after a system upgrade.
- Index lock contention under the parallel suite (each test uses a private
  store, so contention is per test).
- `bukc package` links into a fresh temporary directory: its receipts never hit
  (about 0.3 KB each, LRU-evicted).
