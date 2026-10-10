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
  both replay `Observed` into the consumer handle. Since r1 (F1) `Observed` is an
  opaque `SectionObservation` made only by `Projection.observation` and carrying
  the admission identity; `Projection.replay` accepts it only into a handle whose
  admission identity is equal (an O(1) check), so no caller can record arbitrary
  names. Routes without the role compute on the consumer's own handle and replay
  nothing. Failures replay too and are never retained.
- Storage: `LibraryCompilationMemo.LibraryMemo` gains a second table `Facts`
  beside `Admissions` and `Wires`, created with the memo's capacity (default 64,
  `0` disables). Single flight and LRU: the memo's slot gate (`Slot`, `enter`,
  `leave`, `touch`, `publish`) moves unchanged in behavior into a generic
  `SingleFlightLru` (new file `src/Buk.Compiler/SingleFlightLru.fs`, compiled
  before `SourceFreeDependencies.fs`; fsproj and
  `status/compiler-architecture.json`), used by both the product table and the
  import-facts table. Waits are cancellable; only `Ok` values are published, so
  failures, cancellations and exceptions are never retained (no F# `Lazy`).
  Ruled R19 (approved).
- `LibraryCompilationMemo.wireMemo` is replaced by `importReuse memo :
  ImportReuse = { Wires; Facts }` (both `None` under capacity 0 or diagnostic
  verification, the existing policy). `prepareConsumerImports` and
  `compileSourceFreeModules` take `ImportReuse` and the request's cancellation
  token; call sites: `PackageCompilation` (two), `NativeBuild` inspection
  preparation (one line, R20), `SourceFreeCompilation` (three routes).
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

## Measurements (shared machine, `DOTNET_PROCESSOR_COUNT=2`, indicative)

- Parent `9a180efa`: corpus 4,745/4,745, 2,492 test-s, wall 4.3 min (TRX
  `.buk/test-results/eb2cb4c0…`, summary `.buk/perf/corpus-parent.json`); mirWork
  6,983,797 (`.buk/perf/np-parent.json`).
- Task `32fb2674` (overlay facts and R33 indexes): corpus 4,745/4,745, 2,582
  test-s, wall 4.4 min (TRX `c70eeca2…`, `.buk/perf/corpus-t21.json`); mirWork
  6,983,797 (`.buk/perf/np-t21.json`). The test-seconds difference is machine
  noise: the removed work is about 60 test-s (instrumented rows below), below the
  run-to-run spread on this host.
- Pricing instrumentation (uncommitted, reverted; full corpus; summed per-call wall
  under 16 shards; `.buk/perf/price-corpus{,2,3,4}.tsv`):

| Region | Parent (run 2) | Task (runs 3, 4) | Owner |
| --- | ---: | ---: | --- |
| per-bundle overlay (`dependencyOverlay`), 6,136 calls | 45.0 s | 22.9 s: 18 misses 3.4 s, 6,118 hits 0.006 s, replay 0.32 s; the rest is single-flight waiting behind the cold first computations at shard start | this task |
| per-bundle selection indexes (eight maps per `selectSourceFree` call), 195,672 builds | 15.7 s | 0.19 s (6,113 lookups) | this task (R33) |
| wire closure `compileSourceFreeClosureCore` | 367 s | 377 s | per root; T2.1b |
| wire merge `combineSourceFreeCompilations` | 45.4 s | unchanged | per root; PERF-IDENTITY-001 |
| `ImportedDeclarations.prepare` | 27.4 s | unchanged | per root; PERF-IDENTITY-001 |
| `ImportedTypeCatalog.prepare` | 14.1 s | unchanged | per root; PERF-IDENTITY-001 |
| catalog `rehydrate` | 3.9 s | unchanged | per root; PERF-IDENTITY-001 |
| generic inventory | 2.4 s | unchanged | per root |
| overlay merge (`combinedOverlay` minus per-bundle work) | 1.1 s | unchanged | per root |
| relation decode / generic loads inside the closure | 3.8 s / 0.5 s | unchanged | generics already shared |

Run 3 still had a replay guard (an F# `Map` lookup per observed name, about 3 ms per
hit). It is replaced by `HashSet.UnionWith`: the key binds the admission identity, so
the names come from the same directory. Run 4 measured the fixed path.

## T2.1 rows

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| 1.P | Price the narrowed task; project the corpus test-seconds ceiling | done | price runs 1 and 2 (table above), reported to `main` | ceiling about 60 test-s (overlay 45 plus indexes 15.7) against the 800 target |
| 1.1 | Role `import-facts` in `LibraryCompilationMemo`, single flight and LRU, no `Lazy` (R19) | done | f47b8c08: `SingleFlightLru` (new file) serves the products, facts and indexes tables; ImportFactsTests "the single-flight table computes once, retains only successes and stays bounded" | facts key: admission identity, `CompilerBuildIdentity`, triple, expected cohort (R20); indexes key: identity and compiler (R33) |
| 1.2 | Consumers read per-bundle facts from the role; recomputation deleted; ABI keys once; `loadTarget` realization only for the matching triple | done | f47b8c08, 32fb2674; corpus TRX c70eeca2 4,745/4,745; t2-1 and t1 goldens pass | the second `tryPublicAbiTypeKeys` and its unreachable BKI218 check are deleted |
| 1.3 | Failures and cancellations never retained | done | ImportFactsTests "failed and cancelled import-facts computations are never retained" | BKI501 twice computes twice; a cancelled token retains nothing |
| 1.4 | Capacity 0 and diagnostic verification bypass the role | done | ImportFactsTests "capacity zero and diagnostic verification bypass the import-facts role" | environment-branch pattern; HOST routes the read through the request (R26) |
| 1.5 | OC12: consumer checks per compile | done | `Target.isAdmitted` runs before the lookup; authority and grant code untouched (diff) | |
| 1.6 | Facts a function of admitted bytes (plus triple and cohort); observations replayed | done | ImportFactsTests "a warm import-facts hit returns the computed overlay and replays its observations", "import-facts keys bind the admitted bytes, compiler, triple and cohort" | observation sets equal the per-compile route |
| 1.7 | Per-root catalog, declaration and wire preparation unchanged, in today's order | done | diff: only `dependencyOverlay` and the eight index bindings of `selectSourceFree` change; t2-1 selections equal the parent golden cold and warm | |
| 1.8 | Not built: `ImportEnvironment`, `EnvironmentKey`, frozen catalog, copy-on-write overlay | done | diff | §10.3 |
| T.a | Parity golden `t2-1.json` | done | 69a98655 (captured at the parent; 33/33 in compare mode at the parent); 33/33 at the task (TRX b4bc221e; after the replay fix TRX 73763707) | 30 corpus cases plus bsum, Rift, Weave: selections, `.bki` payloads, objects, executables, diagnostics |
| T.b | Isolation under concurrent consumers with different demands | done | ImportFactsTests "concurrent consumers with different demands share one computation and keep their own selections" | 12 concurrent preparations: one facts miss, one index miss |
| T.c | Key sensitivity | done | ImportFactsTests "import-facts keys bind the admitted bytes, compiler, triple and cohort" | a changed bundle byte misses |
| T.d | Cancelled or failed computation not retained | done | rows 1.3 and 1.1 | |
| T.e | Bypass under diagnostic verification | done | row 1.4 | |
| A.1 | Byte parity: `t1-*`, `int-*`, `t2-1` | done | NativeOutputParityTests and ImportFactsTests in TRX b4bc221e (354/354) and, after the replay fix, TRX 73763707 (455/455, adds SemanticExplanationTests) | |
| A.2 | Corpus test-seconds fall ≥ 800 | measured-short | parent 2,492 vs task 2,582 (noise); removed work about 60 test-s (instrumented) | remaining owners: the T2.1b attribution and the per-root rows above (PERF-IDENTITY-001) |
| A.3 | mirWork unchanged | done | 6,983,797 at the parent and at the task | |
| A.4 | Focused READY selections and `check` | done | at a7a49039: focused TRX 73763707 455/455 (ImportAdmission, Projection*, LibraryCompilationMemo, LibraryArtifactCache, NativeOutputParity, InterfaceRequest, CapsuleDispatch, SemanticExplanation, ImportFacts); corpus 4,745/4,745 TRX 3ffaa0b6 (2,627 test-s, `.buk/perf/corpus-final.json`, noise as in A.2); `check` PASS | |
| K.1 | KILL: a consumer result depending on per-consumer state inside a shared fact | done (no KILL) | triple and cohort are key fields; observations replayed exactly (row 1.6) | |
| D.1 | Documentation | done | e12ec401: `compiler/incremental-compilation.md` paragraph; `status/compiler-architecture.json` file entry and lifetime sentence | |

## Review r1 findings (R45)

Review `imports-r1.md` (clear, four P3). Fixed by IMPORTS generation 2 on `266785f4`.

| Finding | Fix | Disposition | Evidence |
| --- | --- | --- | --- |
| F1 `observeSections` accepted any name; the matrix claimed otherwise | `ProjectionBundle.SectionObservation` is opaque: only `observation` makes one and it carries the admission identity. `replay` checks identity equality (O(1)) and refuses an unidentified or foreign admission. `BundleImportFacts.Observed` holds the observation. Routes without the role compute on the consumer's own handle and replay nothing. Design note and `compiler/incremental-compilation.md` corrected | done | ImportFacts TRX `605b680b` 42/42 (observation equality rows unchanged and passing) |
| F2 no call-site key rows | Two rows. "one import-facts table keys each overlay by the requested triple": host triple, then another triple on one table gives BKI501 and a miss. "one selection-index table keys each admission by its identity": base and variant through one `Indexes` table give one index miss each, two entries and selections equal to the no-reuse route; a repeat consumer hits | done | ImportFacts TRX `605b680b` 42/42 |
| F3 headers omit the selection indexes | One sentence each in `SourceFreeDependencies.fs` and `SingleFlightLru.fs` | done | diff; `check` |
| F4 indexes table bounded by entry count only | `status/compiler-architecture.json` `stateLifetime` names the entry-count-only bound (no byte cap; it may outlive a byte-evicted admission); integration host-memory check (R8) covers it | done | diff; `check` |

Focused selection after the fixes (ImportAdmission, Projection*, LibraryCompilationMemo,
LibraryArtifactCache, NativeOutputParity, InterfaceRequest, CapsuleDispatch): TRX
`a2af8e1a` 344/344.

## T2.1b rows (R34, R41)

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| B.P | Price exact algorithmic cuts in per-root selection | done | instrumented corpus run 3 (`.buk/perf/price-corpus3.tsv`, at 32fb2674 plus instrumentation) | attribution below |
| B.1 | Implement if the ceiling is ≥ 150 test-s | skipped-ruling (R41) | exact index-lookup ceiling about 40–50 test-s | carried to PERF-VERIFY-001 (R41) |

T2.1b attribution (run 3, summed seconds over the corpus; the corpus total is 2,492
test-s at the parent):
- Wire closure: 377 s over 4,744 closures. `selectSourceFree` takes 353 s over 24,491 calls in 15,398 rounds (3.2 rounds per closure). The final round of each closure alone takes 94.7 s.
- Inside selection:
  - `invalidConformance` re-verifies every selected conformance in every round (`Projection.verifyConformanceSemanticsIndexed`): 169.8 s.
  - The uninstrumented identity/canonical tail after the symbolic owners: about 133 s.
  - Member-binding application prefix scan (`List.tryFind` over declarations): 19.3 s.
  - Symbolic owner claims over every bundle declaration, per round: 18.2 s.
  - `closeInterfaces` plus `requireClosed`: 8.8 s.
  - `Projection.findDeclaration` linear scans: 8.8 s over 3,229,042 calls.
  - Invalid-callable check: 2.6 s.
  - Inherited defaults: 1.2 s.
- Exact index cuts (prefix index, first-occurrence key index, per-bundle claims) reach about 40–50 s.
- Per-dependency round reuse saves little: most corpus closures depend only on Std.Kernel, and each round changes Kernel's own reach.
- The carried mechanism (R41, PERF-VERIFY-001): an incremental closure that verifies only newly selected conformances and runs identity admission over the round delta. Priced at about 303 test-s (169.8 plus about 133).
