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
| T2.2 | Create the process's one projection signer on first seal or reseal, under a lock; trust follows the signer (R6) | done | `3d34dd5d`: `CompilationHost.projectionSigner`/`projectionTrust` over one `lazy` pair (deleted: module-level `localProjectionSigner, localProjectionTrust = createEphemeral ()`); `PackageCompilation.libraryCompiler` demands them at seal (`compileLibrary`), reseal (`admitStored`) and admission (`loadDependencyClosure`); `SourceFreeCompilation` at load; 25 test sites in 7 files migrated | Counter `projection-signer-created` marks the build that created the pair |
| T2.2-inv1 | One signer per process | done | `Lazy` (ExecutionAndPublication) is the only creator; test asserts `projectionSignerCreations () = 1` after builds | |
| T2.2-inv2 | Identical bundles and admissions | done | Existing suites unchanged: TRX `.buk/test-results/0ea7735c6afa43e18cfe0a23925cdf41` 303/303 (`LibraryCache`, `LinkReceipt`, `StoreIndex`, `LibraryCompilationMemoTests`, `ToolchainFileLeaseTests`, `NativeOutputParityTests` incl. t1 goldens, `NativeAdmissionTests`, `ProjectionHostileTests`, `CompilerCliTests`) | |
| T2.2-test1 | A process whose requests seal nothing creates no signer | done | `LibraryArtifactCacheTests` "a process creates its projection signer only when a request seals and then once": child `bukc build --report` of a dependency-free root, counter 0 | Same TRX |
| T2.2-test2 | Producing build creates one; a second in-memory-memo build creates none | done | Same test: cold child 1, warm child (store hits resealed) 1; "a second build served from the in-memory memo creates no projection signer": second build counter 0, process creations 1 | |
| T2.2-acc | CLI no-op with T2.5 <= 0.60 s; T2.2's CLI effect honest (R6) | measured-short (see T2.5-acc) | Every candidate `unchanged` sample created a signer (counter 1, `.buk/perf/ab-t25`): T2.2 contributes about 0 to the CLI no-op, as R6 predicts | Owner of the rest: the host (T2.7) |
| T2.5 | Completed-link receipt (XR1), store role `link` | done | `47810761` (`NativeBuild` link region, `LibraryArtifactStore` `Link`/`LinkCompletion`, `LibraryCompilationMemo.linkStore`, `LinkPlan.closed`) | |
| T2.5-order | Admission and authority brackets first; executable key from the admitted images | done | Receipt check after `physical` and its `authorityBracketed`; key returned from the `physical` block (R18); test t5 | |
| T2.5-key | Key fields | done | `NativeBuild.linkReceiptKey`: compiler identity and image, executable key, target, entry, linker path with recorded and current leased identity, arguments verbatim, objects (path, SHA-256), system libraries, SDK libraries, native inputs (recorded and current identity) and order, payloads (recorded and current source identity, destination, loader), output path, the linker start's complete environment (R16) | Objects link from output-directory copies; no staging path in the arguments |
| T2.5-value | Executable SHA-256 and payload hashes | done | `LinkReceipt { Executable; Payloads }`, bounded 64 KiB | |
| T2.5-oneroute | Identical results, outputs and diagnostics | done | Test t4: outputs (except per-process `.bki` signatures, as before) byte-equal, executable last-write unchanged; a fresh link elsewhere gives the same bytes; same result record built by one function | |
| T2.5-od4 | Authenticated like every entry; never trusts a bundle or object | done | Same entry format and HMAC; t8 | |
| T2.5-t1..t8 | Delete exe; flip byte; replace linker; unchanged no linker; revoked grant fails; substituted dependency entry; changed payload (source and destination); corrupted receipt | done | `LinkReceiptTests` 7/7 (same TRX): t4 `link-execute` 0, `link-store-hit` 1; t5 PRJ032, report has no `link-store`/`link-execute`; t6 old executable never served (52 vs 42) | Fail-before at the parent not run (the parent has no receipt; every reuse assertion would fail by construction) |
| T2.5-linux | Platform-neutral; Linux keeps relinking (R17) | done (Windows) / integration-only(Linux lane, R9) | `LinkPlan.closed` false for clang plans; counter `link-store-open-plan` | Carried follow-up (R17): lease the clang driver's implicit inputs or link with an explicit closed plan |
| T2.5-acc | CLI bsum unchanged <= 0.60 s with T2.2 | measured-short | A/B parent R2R image vs `47810761` image, interleaved, N=5 (`.buk/perf/ab-t25/results.json`): unchanged 957 [827-996] -> 847 [716-951] ms (-11.5%); missing-output 918 -> 875; dependency-warm 3992 -> 3636 (receipt hit); link spans about 10 ms | Remaining (candidate compiler wall about 560 ms): `import-admission-miss` 161 ms and `library-store-admit` 62 ms (Std re-admission, OD4/CC1a: host T2.7), `library-cache-key` 38 ms (KEYS), about 290 ms process start/JIT/load (host) |
| T2.6 | Size and LRU index, authenticated, updated at publish, read at eviction, rebuilt when missing or invalid | done | `679cd2e0`, `4ebe000f`: HMAC-chained append-only journal (add/touch/remove, running total and live count) under `index.lock`; hits append touch records (deleted: `SetLastAccessTimeUtc` touch, per-publish `evict` enumeration) | |
| T2.6-inv | Policy and bounds unchanged | done | Whole entries, LRU by sequence, never the entry just published, exact cap; generation 2: `package-v4` directory and the sweep reconcile entry files the journal does not know (F3) | Timing change only: stale temporaries and unindexed entries are handled by the sweep (at most hourly, or on journal growth, after a publish or hit) instead of every publication |
| T2.6-churn | Key churn cause | done (no key fix) | Read-only listing: 107,200 entries, 2,147,479,353 B (at the 2 GiB cap), 98,120 executable entries (~20k/day); 372 entries of one size share one object, 17 in one minute: distinct test sources and compiler identities, published by test processes that spawn `bukc` without a private `BUK_CACHE_DIR` | Follow-up (test helpers, not LINK): private stores for spawned compilers |
| T2.6-t1..t3 | Eviction with index; corrupted/truncated/foreign/missing index rebuilt; concurrent publishers | done | `ArtifactStoreIndexTests` 5/5 + compaction test (same TRX) | Also: publish/hit perform zero directory scans (counter) |
| T2.6-acc | Median publish 10,000 vs 100 entries (20 runs) | done | `BUK_MEASURE=1`, filter `publish cost is independent`: 100 entries 2.718 ms [2.488-4.040], 10,000 entries 2.564 ms [2.405-3.053], ratio 0.943 | |
| READY-ev | Evidence set and `check` | done | TRX `0ea7735c6afa43e18cfe0a23925cdf41` 303/303 (selection above); corpus shard `CorpusTests0` 295/295 (TRX `b668041de5444fa9b3c948956edbf2d6`); numeric policy strict mirWork 6,983,797 (unchanged; `.buk/perf/np-link.json`); `check` PASS at `4ebe000f` | Generation 2 (review fixes): TRX `70221af79afa4de0be752bcca77edfbb` 310/310, mirWork 6,983,797, `check` at the fixes commit (see Review r1 findings) |

## Review r1 findings (REV-LINK r1, `link-r1.md`; rulings R38-R40, R42)

Generation 2 fixes on `fe564e37`. Evidence run (after the fixes): TRX
`.buk/test-results/70221af79afa4de0be752bcca77edfbb` 310/310 passed
(`LibraryArtifactCacheTests`, `LinkReceiptTests`, `ArtifactStoreIndexTests`,
`LibraryCompilationMemoTests`, `ToolchainFileLeaseTests`,
`NativeOutputParityTests`, `NativeAdmissionTests`, `ProjectionHostileTests`,
`CompilerCliTests`); numeric policy strict mirWork 6,983,797 (unchanged,
`.buk/perf/np-link-g2.json`). Fails-before-fix: with the three fixes disabled
in one uncommitted build (LINK strip, output lock, unknown-entry accounting),
TRX `.buk/test-results/57807cba0e9e4a118b4301a18529051f` failed 4/20: the `_LINK_` test (bytes
differ from the variable-free link), the unindexed-entry test (entry not
evicted), the rebuild test (unindexed foreign entry unaccounted) and the
interleaving test (rebuild of the first inputs hit the receipt holding the
second build's executable: `link-store-outputs-changed` 0, line 668; TRX `e82f1c4ecb06464d95d8969bd293294f`, 1/1 failed).

| Finding | Disposition | Fix | Regression |
| --- | --- | --- | --- |
| F1 P1 `LINK`/`_LINK_` stale hit | done | `NativeBuild.linkerStart` removes `LINK` and `_LINK_` (case-insensitively) from the start environment on every route; the receipt key still hashes the environment passed (R16). Decision-log row LK1b. Docs (incremental-compilation, status, NativeBuild header) no longer claim "everything the linker reads": the key binds what the plan and leases bind and what the linker is told | `LinkReceiptTests` "LINK and _LINK_ never reach the linker, so a changed response file leaves the fresh-link bytes": `_LINK_=@extra.rsp`, `LINK=/version:2.0`; executable equals the variable-free link; rsp changed → reused, equal to a fresh link |
| F2 P2 output race | done | `LibraryArtifactStore.tryHoldOutput`: `locks/<sha256 of the canonical output path>.lock` under the store, FileShare.None, held from the object writes (the linker reads those too) through the receipt check, link, payload copies and publication; waited for without a bound, cancellable (r2 N2, R44) | `LinkReceiptTests` "a concurrent build of the same output waits for the receipt holder and never records its link": internal hook `NativeBuild.linkHook` starts the second build (other inputs, same output) between the first link and its publication; the second waits (`output-lock-contended`), the first inputs then relink (`link-store-outputs-changed` 1, exit 42, bytes equal a fresh link) |
| F3 P2 unindexed entries break the cap | done | Store directory `package-v4`; index header carries the sweep time (`BUKIDX02`); one `sweep` (rebuild and compaction) enumerates once, removes stale temporaries and reconciles: known names keep journal recency, unknown entries enter least recent, missing ones drop; eviction follows | `ArtifactStoreIndexTests` "an entry the journal does not know is accounted and evicted by the next sweep or rebuild" (publish after an elapsed interval, hit after an elapsed interval, rebuild) |
| F4 P3 temporaries/journal deferred to publish | done | `maintain` after every publish and hit: sweep when the journal exceeds 4·live+4096 records or the header's sweep time is ≥ 1 h old (or in the future); test clock via `LibraryArtifactStore.withClock` | Same test (hit path); compaction test now compacts on hits alone (no publication) |
| F5 P3 touch resurrects a removed entry | done (no dedicated regression) | `lookup` appends `Touched` only if the entry file exists under the index lock (eviction runs under the same lock); `liveEntries` ignores a `Touched` for a non-live name | A deterministic regression needs a read/evict interleaving hook inside `lookup`; not added (R40 lists no test for F5) |
| F6 P3 test gaps | done | | R16: `LinkReceiptTests` "a changed linker environment misses the receipt and relinks (ruling R16)" (bukc child env) and the unit row below; `LinkPlan.closed`: "only the msvc plan with nodefaultlib is a closed plan"; isolated current fields: "each current identity and the linker environment change the receipt key on their own" (synthetic plan, one leased identity changed at a time); cross-process: "concurrent bukc processes keep the shared store index exact" (3 processes, one store); matrix category wording `StoreIndex`; `cache clean` busy-lock behaviour documented in incremental-compilation.md |
| r2 N1 P3 lock files never removed (R44) | done | `cache clean` (`cleanRoot`) deletes every unheld `locks/*.lock` (opened FileShare.None with DeleteOnClose, failures skipped); every sweep deletes unheld lock files older than the sweep interval. Every output-lock attempt opens its file under the store's index lock, the lock deletions run under, so no attempt can lock an already unlinked file (Linux flock) | `ArtifactStoreIndexTests` "unheld output locks are deleted by a sweep and by cache clean; held ones stay"; TRX `94170ca2e17f4e559be675a5f1c5aa4e` |
| r2 N2 P3 2-minute busy fallback (R44) | done | `tryHoldOutput` waits without a bound, honouring the request's cancellation (OperationCanceledException → `CompilationCancelled` before any write); the fallback and `link-store-output-busy` are deleted. Only a lock file that cannot be created at all (`link-store-output-lock-unavailable`) links without a receipt | `LinkReceiptTests` "a held output lock makes the build wait; cancelling it ends cleanly without writing" (output directory empty; after release the build links, exit 42); TRX `94170ca2e17f4e559be675a5f1c5aa4e` 65/65 (`Category=LinkReceipt|StoreIndex|LibraryCache`) |
| R42 compile-scale | done | `tools/compile-scale.ps1` `Remove-ExecutableEntries` also cleans `package-v4` and removes `link-*.entry` (historical stores kept on purpose per the function's comment) | not run (measurement tool) |

## Design note (Phase A; implemented as described, except: eviction appends removal records and compaction is amortized; the T2.6 measurement is an opt-in `BUK_MEASURE=1` test)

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
  Stale-temporary cleanup moves from every publish to the sweep (generation 2,
  ruling R40: hourly or on journal growth, after a publish or a hit).
- Tests: new `tests/Buk.Tests/ArtifactStoreIndexTests.fs` (Slice native,
  Category StoreIndex; affinity rule): eviction order with the index,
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
