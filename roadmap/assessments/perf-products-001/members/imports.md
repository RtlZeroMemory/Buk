# PERF-PRODUCTS-001 member IMPORTS: completion matrix

Member IMPORTS of the Sprint 2 integration wave of
[PERF-PRODUCTS-001](../../../slices/PERF-PRODUCTS-001.md): T2.1 as narrowed by
[plan §10.3](../../../compiler-performance-plan.md#103-sprint-2-perf-products-001),
on branch `slice/perf-products-001-imports`, base `9a180efa`. Rulings: plan
§10.1 and §10.3 and the coordinator journal (R1, R7). Numbers are task evidence
on a shared machine (five writers on one host); sprint gates are measured by the
coordinator.

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`,
`killed`, `skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`,
`out-of-scope(<reason>, <spec>)`.

## Design note (Phase A, at `9a180efa`)

**What is per-bundle today.** `SourceFreeCompilationHost.dependencyOverlay`
runs once per (consumer compile, dependency). For one admitted bundle and the
consumer's target triple it scans the bundle directory for `targets/*`
(`targetHashes`), loads, hashes and decodes every target section and computes
fixed-array realization plus `tryPublicAbiTypeKeys` per section
(`ProjectionBundle.loadTarget`, before the triple check), loads every generic
capsule of the bundle (`loadGeneric`, verification already shared per admission
by `capsuleVerifications`) to build the async ABI set, recomputes
`tryPublicAbiTypeKeys` a second time and checks pointer width, layout coverage
(identical to `loadTarget`'s check, so it can never fail) and async coverage.
Its only consumer-dependent inputs are the triple, the expected cohort
(`SourceFreeDependency.Cohort`, equal to the admission's cohort on every
production route) and one side effect: the sections it reads are recorded in
the consumer handle's observation set (`VerifiedBundle.Loaded`, observable as
`Service.dependencyLoadedSections`).

**The role.** A value `BundleImportFacts = { Overlay: TargetOverlay; Observed:
string list }` (`SourceFreeCompilation.fs`): the verified per-bundle target
overlay and the exact section names its computation observed. It is a function
of the admitted bundle bytes, the triple and the expected cohort only.
- Key (`importFactsKey`, length-prefixed fields, schema `buk.import-facts.v1`):
  `ProjectionBundle.admissionIdentity` of the admission, `CompilerBuildIdentity`,
  target triple, expected cohort. The triple and cohort are inputs of the
  computation, so they must be key fields; neither is consumer state.
- The admission identity reaches the consumer through a new
  `AdmittedBundle.Identity` set by `ProjectionBundle.admit` (it already computes
  it from its `AdmissionInputs`); `Projection.admittedIdentity` returns it.
  Bundles verified outside `admit` (only test routes call `Projection.verify`)
  have none and compute per compile, as today.
- A miss computes on a fresh handle (`Projection.consume` of the shared
  admission), so `Observed` is exactly what the computation read; hit and miss
  both replay `Observed` into the consumer handle (`Projection.observeSections`,
  which only records names of existing directory entries). Failures replay too
  and are never retained.
- Storage: `LibraryCompilationMemo.LibraryMemo` gains a second table `Facts`
  beside `Admissions` and `Wires`, created with the memo's capacity (default 64,
  `0` disables). Single flight and LRU: the memo's slot gate (`Slot`, `enter`,
  `leave`, `touch`, `publish`) moves unchanged in behavior into a generic
  `SingleFlightLru` (new file `src/Buk.Compiler/SingleFlightLru.fs`, compiled
  before `SourceFreeDependencies.fs`; fsproj and
  `status/compiler-architecture.json`), used by both the product table and the
  import-facts table. Waits are cancellable; only `Ok` values are published, so
  failures, cancellations and exceptions are never retained (no F# `Lazy`).
  Pending QUESTION Q1 (the alternative is a role-local copy of the gate).
- `LibraryCompilationMemo.wireMemo` is replaced by `importReuse memo :
  ImportReuse = { Wires; Facts }` (both `None` under capacity 0 or diagnostic
  verification, the existing policy). `prepareConsumerImports` and
  `compileSourceFreeModules` take `ImportReuse` and the request's cancellation
  token; call sites: `PackageCompilation` (two), `NativeBuild` inspection
  preparation (one line, Q2), `SourceFreeCompilation` (three routes).
- Per compile, unchanged: `Target.isAdmitted` (consumer target check), authority
  and grants, `combinedOverlay` (merge of the root's dependency set),
  `ImportedTypeCatalog` rehydration and preparation, declaration preparation,
  generic inventory and the demand-keyed wire memo, all in today's order.
- Deleted: the per-compile recomputation (a hit runs no target scan, decode,
  realization, ABI-key or capsule pass), the second `tryPublicAbiTypeKeys` and
  its unreachable BKI218 check in `dependencyOverlay`; `loadTarget` computes
  realization and ABI keys only for the section whose triple matches (pure
  reorder: their results were only read after the triple check).
- Telemetry: `import-overlay` stays; new spans `import-facts-hit`, `-miss`,
  `-wait`.

**Tests** (new `tests/Buk.Tests/ImportFactsTests.fs`, `Slice=projection`,
`Category=ImportFacts`; affinity rule in the same commit):
- (a) parity: 30 pinned corpus cases plus bsum, Rift, Weave; per case the selected
  declaration keys, loaded capsule hashes (`PackageCompilation.consumerImports`)
  and every published `.bki` payload and object (`NativeOutputParity.fileHashes`),
  built twice in one process with one private memo (role cold, then warm), both
  equal to `tests/fixtures/perf-parity/t2-1.json` captured at the parent with
  the same test (parent APIs only, `BUK_PARITY_CAPTURE`).
- (b) isolation: concurrent `prepareConsumerImports` of one bundle with
  different demands through one facts table: identical facts, own selections
  and own observation sets equal to the no-reuse route.
- (c) key sensitivity: a flipped bundle byte misses (new admission identity);
  a different compiler identity, triple or cohort gives a different key.
- (d) a cancelled wait or computation and a failed computation (target triple
  absent, BKI501) retain nothing; a retry computes; `SingleFlightLru` unit rows:
  single flight under concurrency, OCE/Error not published, LRU bound.
- (e) capacity 0 and diagnostic verification (`BUK_LLVM_VERIFY_EACH=1`) give no
  facts table, with the existing environment-branch pattern of
  ImportAdmissionTests (HOST later routes the read through the request).

**Pricing plan (Phase B, uncommitted instrumentation in this worktree, reverted
before any commit).** Interlocked tick accumulators around the per-bundle part
of `dependencyOverlay`, `combinedOverlay`'s merge, wire closure/merge,
`ImportedTypeCatalog.rehydrate` and `.prepare`, `ImportedDeclarations.prepare`,
`ImportedGenericHir.prepare` and admission, dumped at process exit; run on a
~200-case Std.Kernel corpus sample and `bukc measure` on bsum. Ceiling =
per-bundle facts time per case × Kernel-dependent corpus cases (≈2,550) minus
the hit cost. Report `IMPLEMENTED IMPORTS price`.

**Risks.** (1) The narrowed scope is likely below 800 test-seconds: capsule
verification is already shared, so a warm-admission overlay is target decode,
ABI keys and the async pass; the bulk of the 1.18 s/case is per-root catalog,
declaration and wire preparation and binding (Sprint 4). (2) The slot-gate
extraction touches `LibraryCompilationMemo` lines near KEYS/HOST regions (no
shared lines). (3) Observation-set parity is test-observable; replay keeps it.

## T2.1 rows

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| 1.P | Price the narrowed task on a corpus sample and bsum; project the corpus test-seconds ceiling | open | | Phase B step 1 |
| 1.1 | Role `import-facts` in `LibraryCompilationMemo`, keyed by admission identity and compiler identity (plus triple and expected cohort), single flight and LRU, no `Lazy` | open | | Q1 |
| 1.2 | Consumers read the per-bundle facts from the role; per-compile recomputation deleted; ABI keys once; `loadTarget` realization only for the matching triple | open | | |
| 1.3 | Failures and cancellations never retained | open | | test (d) |
| 1.4 | Diagnostic verification and capacity 0 bypass the role (same policy as admissions and wires) | open | | test (e) |
| 1.5 | OC12: consumer authority, grant and target checks per compile | open | | `Target.isAdmitted`, authority untouched |
| 1.6 | Facts are a function of the admitted bundle bytes (plus triple, cohort) only; consumer observation set replayed | open | | tests (b), (c) |
| 1.7 | Per-root catalog, declaration and wire preparation unchanged, today's allocation order | open | | diff review plus parity (a) |
| 1.8 | Not built: `ImportEnvironment`, `EnvironmentKey`, frozen catalog, copy-on-write overlay (§10.3) | open | | |
| T.a | Parity golden `t2-1.json` (30 corpus + bsum, Rift, Weave; selections, capsules, `.bki` payload, objects; cold and warm) | open | | captured at the parent |
| T.b | Isolation under concurrent consumers with different demands | open | | |
| T.c | Key sensitivity (bundle byte, compiler identity, triple, cohort) | open | | |
| T.d | Cancelled or failed computation not retained; retry computes | open | | |
| T.e | Bypass under diagnostic verification | open | | |
| A.1 | Byte parity: existing goldens (`t1-*`, `int-*`) and `t2-1` pass; affected corpus directories | open | | |
| A.2 | Corpus test-seconds at parent and task commit (`test -Filter "Category=Corpus"`, `trx-summary`); target fall ≥ 800 | open | | likely `measured-short` (risk 1) |
| A.3 | mirWork unchanged (numeric policy at parent and task) | open | | parent expected 6,983,797 |
| A.4 | Focused READY selections: ImportAdmissionTests, Projection*Tests, LibraryCompilationMemoTests, LibraryArtifactCacheTests, NativeOutputParityTests, InterfaceRequestTests, CapsuleDispatchTests (signature change), ImportFactsTests; `check` | open | | |
| K.1 | KILL: a consumer result depending on per-consumer state inside a shared fact | open | Phase A analysis: the only consumer inputs are triple and cohort (key fields) and the observation set (replayed exactly) | no KILL expected |
| D.1 | Documentation: `compiler/incremental-compilation.md` paragraph on the role beside the wire memo; `status/compiler-architecture.json` file entry and lifetime sentence | open | | own rows only |
