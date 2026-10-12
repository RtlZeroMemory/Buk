# PERF-IDENTITY-001 member DRIVER: completion matrix

Member DRIVER (generation 3; generation 1 to 5d026019, generation 2 to e5661eca), branch `slice/perf-identity-001-driver`, base `68061041`.
Tasks: T4.7 item 6 (one driver over query families), T4.10 (import environment, price
first). Tier C; review surface: the driver, query keys and import trust (after-M3
pre-review, R4).

## Completion matrix

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| D1 | T4.7(6): one driver; root, library (leaf and dependent), source-free and session compiles are demands of it | done | f346ef6a..615d23d7; corpus 4,784/4,784 (capture run on 615d23d7); focused 1,365/1,365 (E1); `CompilationDriverTests` 5/5 | one owner `CompilationDriver` (CompilationDriver.fs): session (CompilerSession), root (NativeBuild `driverFor`), leaf and dependent libraries (PackageCompilation), source-free entries (SourceFreeCompilation `consumerDriver`) |
| D2 | T4.7(6): phase products are retained typed queries keyed by stable content identities (parse per file, bind, HIR, MIR phases, projection, ABI/codegen, object) | done | `CompilationDriverTests` "session and build demand the same driver phases" (ParseFile, Imports, Bind, Program, HirLower, VerifyHir, five MIR, CodegenUnit on both routes; Emit on builds; ParsePackage session only); QueryTests "production query route records native spine dependencies" | keys `<Phase>:<package>@<16 hex>` (DK1); the hex binds content identity, route flags, policy, `DriverInputs.Context` (physical routes: root identity and authority scope or library memo key) and, from Imports on, the imports' identity |
| D3 | T4.7(6): one envelope (inner fingerprinted source rejections; outer cancellation, capacity, compiler failure never cached) | done | `CompilationDriverTests` "outer cancellation is never cached and a later request recomputes the phase", "capacity is never cached and an inner source rejection is" | success fingerprint = key identity (a product is a function of its key) |
| D4 | T4.7(6): replaced sequencing deleted | done | 5d026019, 615d23d7 | deleted: `CompilationPhaseScope` (`RetainedPhases`/`PhysicalPhases`), `compilePreparedSourceFreeModules`, `compileSourceFreeModules`, `querySourceFree` and its `SourceFreeCompilation` query, `compileSourceFreeModuleIn`, the session phase chain and keys (`ModuleHeader:entry`, `BindModule:entry`, `TypecheckBody:Main`, `HirBody:Main`, `VerifyHir:Main`, `CodegenUnit:Main`), session `lowerHir`, the root's second parse (`import-parse` on build routes), the dependent library's separate `preliminary-projection` (R24). Kept by R21: leaf vs consumer imports (one `DriverImports` case each) |
| D5 | T4.7(6): every consumer demands through the driver | done | E1 (SemanticExplanation, SemanticFoundation, CompileHost, ClientHostEndToEnd, CapsuleDispatch, CompilerCli) | SemanticOperations, CanonicalFixes, NumericPolicyService and Service reach phases only through `CompilerSession` members (the driver) or NativeBuild/PackageCompilation (the driver); spans come from `DriverSpans` |
| D6 | R14: binder entry points unchanged | done | `git diff 68061041 -- src/Buk.Semantics` empty | `ConsumerBinding.bind`/`lowerHir` moved verbatim into CompilationDriver.fs; `Binding.bindPackageModuleWithWork` called unchanged |
| D7 | SYNTAX's `Parse()` moved verbatim; location reported to main | done | 5d026019 | `DriverParse.parsePackage` in CompilationDriver.fs (per-file ParseFile key verbatim; the ParsePackage wrapper only with the session syntax-capacity flag) |
| D8 | Span names kept or every reader updated; `harness-test -WithCompiler` | done | 1f76815f: compile-scale.ps1 318/1681/1683 read `leaf-bind`; LibraryArtifactCacheTests 249/1263 and PreparedStdTests 150 read `leaf-bind` | R22: sf-* and session spans kept; leaf spans leaf-parse/leaf-bind/leaf-hir-lower/leaf-hir-verify/leaf-mir-*/leaf-abi-plan (the inclusive `leaf-mir` wrapper dropped, no reader); a route's parse span times one demand per compile (1f76815f). `harness-test -WithCompiler` at 14a6ab6f: PASS harness-self-test (scale workloads 1k one-shot and via host, host edits, routes, harness-state) |
| I1 | Identical outputs: diagnostics (ID, position, order), `.bki` bytes, objects, executables, exit codes | done | full-outcome comparison, parent 68061041 vs 615d23d7: per corpus case the executable SHA-256 or the full `%A` diagnostics/failure, 4,756 files, `diff -r` empty (28 cases share a file name under the capture's path flattening on both sides); ImportFactsTests, NativeOutputParityTests and PerfParity goldens pass (E1) | capture hook `.buk/rotation/corpus-outcome-capture.patch`, never committed |
| I2 | Identical work and capacity outcomes (R11) | done | `numeric-policy -Strict` mirWork 5,925,947 at f346ef6a (= base), attribution exact; LibraryArtifactCacheTests inference boundary and replayed-work cases pass (E1) | changed pinned capacity shapes are listed in C6 (evaluations, depth, retained queries under lowered limits; cause: dependency compiles now run driver phase queries) |
| I3 | Trust boundaries unchanged (plan §4.3) | done | E1 (ImportAdmissionTests, RequestInputTests, LibraryArtifactCacheTests authority and ABA cases) | `.bki` admission and import preparation code unchanged; authority captured per request and bound into physical keys (H1); no environment read added |
| T1 | T4.10 price on base | done | §Measurements | |
| T2 | T4.10 implement what the price supports | measured-short (R64) | layer A ceiling ≤ ~4 corpus test-s and ≤ 0.4% of a warm rebuild; layer B ≤ 46.4 corpus test-s × a low demand hit rate and ≤ 1.3% bsum / 0.2% 50k | whole-closure bottom-layer wiring not built. The active `Imports()` query returns `DriverImportProduct` and retains the existing preparation route. R114 deletes the unused proposed `ImportLayer` type/member. Remaining owners: wire closure per demand (105.7 corpus test-s; T3.13's remainder) and prepare's root-dependent allocation (declarations 19.7, wire merge 13.9, catalog 11.0) |
| T3 | T4.10 acceptance: each removed row named with its measured share | done | removed: the root's second parse for import selection. Base share: corpus `import-parse` 1.9 test-s; warm in-process 50k 0.18–0.22 s (≈0.7%). Head: §Measurements T3; `CompilationDriverTests` "a build parses its root once" (`import-parse` 0 calls, `sf-parse` 2 = dependent + root, `leaf-parse` 1) | the session provider (`consumerImports`) keeps its own measured `import-parse` |
| T4 | T4.10 `MemberDemand` in import keys: stable identities only | done | journal (AUDIT table): "Ruled out: `MemberDemand` carries no dense ID"; driver keys carry no member demand | |
| T5 | T4.10 dense IDs a root assigns to imported declarations unchanged | done | numbering kept (per-root preparation unchanged); I1 identical | |
| C1 | R29: build entry returns the request executor on every outcome; the driver keeps it | done (INT) | the driver evaluates on the caller's `work.Queries` and owns no executor **Final combined disposition:** buildRootMeasured returns the current request executor on success and failure; the failed-build work and comparator stale-detection regressions pass on the combined tree ([integration record](../integration-record.md#17-final-integration-only-dispositions)). | AUDIT extends `buildRootMeasured` |
| C2 | R30: cross-request products hang off the injectable context | done | no cross-request product added (T2 not built); driver products live on the caller's executor | |
| C3 | Leak row (R30): `sessionFromLoaded` binds `LibraryCompilationMemo.shared` | done | builds never force the session provider: the root driver's Imports use the build's `libraries` memo; `CompilationDriverTests` builds run on an isolated disabled memo | semantic sessions keep `shared` (the process context) |
| C4 | R49: frozen whole-closure imports as the binder's bottom layer | carried (R104/R114, FRONT2 I1) | The member checkpoint supplied `CompilationDriver.ImportLayer()` but no caller; integration's production/test/doc search found only its type and member. R114 deletes that unused scaffolding; current Imports preparation and the exact environment fingerprint remain active | NEW whole-closure bottom-layer mechanism, PERF-PARALLEL-001 driver/layer owner (T5.8). The predecessor called this REPAIR of the boundary; final R114/FRONT2 disposition distinguishes active Imports preparation from the unimplemented bottom-layer mechanism. FRONT2's `badd9382` 50k price: import preparation 9 ms retained edit / 1,528 ms cold, N=1 indicative; this is the whole preparation upper bound, not isolated wiring cost |
| C5 | R52: one MIR work capability per request | done | `DriverWork` built in one place per route (`DriverWork.ofCompilation`, the session record) | INT reconciles MIRID's `MirWork` |
| C6 | R66 / DK1: one key grammar; pinned tests migrated; no machine path in capacity keys | done | `CompilationDriverTests` "a capacity crossing names a driver key without a machine path in libraries and roots" (`Bind:driver-base@…`, `Bind:driver-app@…`) | migrated: QueryTests 1701 (`ParsePackage:` prefix), 2406 and 2533 (`Bind:` prefix), "fingerprint cancellation cannot export newly admitted phase proofs" (driver half on a cancelled session), "production query route records native spine dependencies"; LibraryArtifactCacheTests "root import preparation retains priority …" (boundaries = the smallest the failing build needs, plus no root driver query before BKI501; cause: dependency compiles run phase queries); CapsuleDispatchTests (`consumerDriver`); span names in PreparedStdTests and LibraryArtifactCacheTests. Unchanged: QueryTests 945/1039/1055 (phase prefix), CompilerCliTests 1553 (constructed value) |
| C7 | R68: SemanticOperations.fs ~429-447 intact | done | SemanticOperations.fs untouched | |
| C8 | R73: a new optimization phase is added as one query without restructuring the driver | done | design note §1.9 | |
| F1 | R21/R51 follow-ups: route differences explicit | done | `DriverRoute` | `SyntaxCapacity` (session; BUILD-SYNTAX-CAPACITY-001), `Treaties` (session; BUILD-FFI-TREATY-001), `Localized` (session, leaf), `MirReuse` (session candidates); leaf `LeafImports` (no import selection; `PresentBind` orders). Each follow-up is one flag |
| E1 | READY evidence | done | focused 1,365/1,365 at 615d23d7 (plus the uncommitted capture hook): QueryTests, CompilerCliTests, LibraryArtifactCacheTests, ImportFactsTests, NativeOutputParityTests, CapsuleDispatchTests, SemanticExplanationTests, LibraryCompilationMemoTests, ImportAdmissionTests, LinkReceiptTests, CompileHostTests, ClientHostEndToEndTests, SemanticFoundationTests, PreparedStdTests, EarlyCutoffTests, ModeParityTests, VerificationPolicyTests, Category=Driver, Slice=architecture, Category=PerfParity, FactProducerGateTests, CompilerPrimitiveInventoryTests, RequestInputTests; corpus 4,784/4,784 clean at 14a6ab6f (harness test-evidence PASS); mirWork 5,925,947; `check` PASS at 14a6ab6f (truth, architecture, 33 gate tests, locks, scalars, diff-check) | |

## Review r1 fix round (generation 3, rulings R75-R77, R79)

Review `driver-r1.md` (candidate e5661eca) was blocked; fixes on 2c0e566a. Every new test is in
`CompilationDriverTests` (Category=Driver). "Fails before" = run on e5661eca's code with only the
new tests added (`.buk/g3/before.log`): 9 failed of 23.

| # | Finding / ruling | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| R1F1 | P1 F1 (R75): ParseFile keys omitted the member's file id; two packages of one build shared a tree with the wrong FileId | done | "packages sharing a member file at different indices build like separate files" (member, entry): before SEM212 / CMP001 KeyNotFoundException at `Parser.mergeMembers`; after build and run 42 | key `ParseFile:{RelativePath}:{SourceFileId}:{Base}:{hash}`; SYNTAX's file-relative product may drop it later (INT reruns the regression) |
| R1F2 | P1 F2 (R76, R79, decision QC1): capacity depended on driver query granularity | done | `QueryAccounting` (Query.fs, option at `Evaluate`); the driver alone passes `Internal` (`DriverParse` file and package queries, the phase envelope, Imports). Restored the base's fixed-limit "root import preparation retains priority over speculative policy and query capacity" verbatim (only the `leaf-bind` span rename kept): before 3/3 boundaries failed, after pass. "driver queries count toward neither retained nor evaluation capacity" (MaxRetainedQueries 8, MaxEvaluations 16; build runs 42, session diagnostics): before capacity at `CodegenReadyMir:driver-base`/`Bind:driver-base`, after pass. "a dependency chain at the load depth limit builds at default query limits" (127 libraries + root): pass | R79: depth counts Demand queries only; internal nesting bounded by construction; rule documented in Query.fs header and `compiler/query-engine.md`. QC1 effects (ruling R82, accepted; review r2 R1): no build the base accepted is refused at any limit. Builds whose only base crossing was the deleted demand-class root wrapper `SourceFreeCompilation` now build: `MaxRetainedQueries`/`MaxEvaluations` exactly at the base usage (two-package build: base refused at 2/2 with Observed 3, head builds; pinned by "a two-package build fits retained and evaluation limits the deleted root wrapper exceeded") and `MaxDepth` 1 on the executable-reuse path (the base nested it under `ExecutableCompilation`); semantic services on packages the base refused only for retained-query count, evaluation count or depth now succeed. Statistics `RequestEvaluations` counts Demand evaluations only (lifetime `Evaluations` counts all) |
| R1F3 | P2 F3 (R77): no test failed if a key omitted an input; no H1 regression | done | "each driver input separates the phase keys on one executor" (context, policy, profile, target, toolchain, aggregate, inspect: two keys, two computes); "one library compiled for two roots with different authority keeps attribution exact" (numeric policy, granted/ungranted roots over one trusted library; qualifications [true;true]/[false;false]; report requires exact attribution) | probe: dropping `inputs.Context` from the base identity fails context, aggregate and the H1 case (`.buk/g3/h1probe.log`) |
| R1F4 | P3 F4 (R77): cache identity truncated to 64 bits | done | `DriverKey.name` keys on the full SHA-256; Query.fs `CapacityKey.display` shows `@` + first 16 hex in capacity text only; "capacity is never cached and an inner source rejection is" asserts capacity key length prefix+16 and the retained record prefix+64 | DK1 display unchanged |
| R1F5 | P3 F5 (R77): session Imports key omitted the authority | done | "a session executor kept across a revoked grant prepares its imports again": before the second request bound the revoked library from the retained product; after PRJ032 and two Imports keys | the session captures authority once (`FfiBindgen.captureAuthorities`, lazily) and passes it to its preparation (`consumerImports` and `libraryCompiler` take the capture; `PackageCompilation.captureAuthorities` for the physical callers); `DriverInputs.ImportScope` (session: root scopes + every grant/receipt image identity) enters the Imports key and is the session product's identity, so every later phase key binds it. T4.9 obligation (FRONT2): the session's own constant-key queries (`Diagnostics:entry`, `ObjectFile:Main`, `PackageInterface:entry`, `Manifest:package`, `SemanticExplanation:<subject>`; base design) are not keyed by snapshot or authority and must be before a session executor is retained |
| R1F6 | P3 F6 (R77): LibraryCompilation key dropped root/library scope | done | `LibraryCompilation` and `LibraryImports` keys bind the call's staging identity (hash of the staging directory; never in display text); numeric policy, grants and E1 pass | products name staged files and fill the call's `compiled` table |
| R1F7 | P3 F7 (R77) | done | `DriverFailure.consumer` recognizes the request's verification error by identity (the very failure value the verification produced; no text comparison); `compile-scale.ps1` comment names the driver's consumer route; `ExecutableCompilation:<package>@<memo key>` (`obtainExecutable` takes the package name) | |
| R1E | Fix-round evidence | done | r2 record fixes (R82): Category=Driver 20/20 + priority theory 6/6 + QueryTests 60/60 (86/86), `check` PASS. At 033ec30e: focused E1 selection plus NumericPolicyTests, WireClosureParityTests, MemberResolutionTests, IncrementalParity 1,426/1,428 on 2c0e566a, the two failures were QueryTests pins migrated in 033ec30e (QC1: `entryTypecheckRequest` at MaxEvaluations 3 now succeeds, 0 still crosses at Observed 1; ParseFile key prefix with file id), QueryTests 60/60 after; Category=Driver 18/18 + priority theory 6/6 (24/24); corpus 4,784/4,784 (heavy wrapper); `numeric-policy -Strict` mirWork 5,925,947 (= base), compliant; `check` PASS (truth, architecture, 33 gate tests, locks, scalars, diff-check) | harness-test not rerun: tools change is one comment line in compile-scale.ps1 |

## Design note (Phase A)

### 1. T4.7 item 6: one driver

**1.1 Today (base `68061041`).** Three sequencers run the same phases in different
envelopes and with route differences:

| Route | Sequencer | Envelope | Route-specific behaviour |
| --- | --- | --- | --- |
| Semantic services (`facts`, `explain`, `emit`, fixes, `query-baseline`) | `CompilerSession` (retained queries `ParsePackage`, `ParseFile:*`, `BindModule:entry`, `TypecheckBody:Main`, `HirBody:Main`, `VerifyHir:Main`, `CodegenUnit:Main`, `ObjectFile:Main`, `PackageInterface:entry`, MIR via `CompilationDriver(RetainedPhases)`) | typed queries, inner diagnostics | `syntax-characters` capacity in Parse; `TreatyVerifier.authenticateModule` after bind; `explainWithCaptured` on bind errors; localized MIR failures; `lowerWithReuse` + `previousMir` for candidates |
| Root executable build | `NativeBuild.buildRootMeasured` → `prepareConsumerImports` → `querySourceFree` → `compilePreparedSourceFreeModules` (`sf-*` spans, `CompilationDriver(PhysicalPhases "sf-")`) | one query `SourceFreeCompilation`, lazies inside | `Parser.parsePackageWithCancellation` (no per-file query, no syntax capacity); no treaty authentication; `explainAuthority` at the end |
| Dependent library | `PackageCompilation.compileDependentLibrary` → `compileSourceFreeModules` (same `sf-*` body, `requireExecutable=false`) then `preliminary-projection`, `final-projection` | inside `LibraryCompilation:*` query + memo | three projections (`sf-projection` with symbols, preliminary, final) |
| Leaf library | `PackageCompilation.compileLeafLibrary` (`leaf-*` spans, `Binding.bindPackageModuleWithWork` with `BindingImports.empty`, `Hir.lower`) | inside `LibraryCompilation:*` + memo | no import selection (`DependencyImports.select` never runs); two projections |
| Source-free (tests, `compilePublished*`, `compileSourceFreeConsumer`) | `compileSourceFreeModules` via `querySourceFree` | one query | as root/dependent |

**1.2 Target.** One owner, `CompilationDriver` (file `src/Buk.Compiler/CompilationDriver.fs`,
moved in the compile order after `SourceFreeDependencies`/`DependencyImports`, before
`CompilerSession`; `ConsumerBinding` moves into it). One driver instance per (package
snapshot, request); its phase products are typed `QueryExecutor.Evaluate` queries on the
executor the caller supplies (`work.Queries` for builds, the session executor for semantic
services). Library, root, source-free and session compiles are demands on it:

- `Parse()` → per-file `ParseFile` queries + merge (SYNTAX's code, moved verbatim);
- `Imports()` → the prepared consumer imports (T4.10 environment; empty for a leaf);
- `Bound()` → binder entry (R14), inner diagnostics;
- `Program()` → executable validation (roots only);
- `HirLowered()`, `HirVerified()` → `verify` (executable) or `verifyLibrary` (library);
- `Generic()`/`Instantiated()`/`Specialized()`/`Primitive()`/`Mir()` → today's five
  transitions, unchanged (MIRQ restructures them in phase 2);
- `CodegenUnit()` → ABI plan; `Projection()` → library projection with symbols;
  `Object()` → executable or library object (inspect flag in the key);
- library interface emission (staging file write + `verifiedImageBytes`) stays a step of
  the library product, outside retained queries (it writes files).

Route differences that exist today stay **explicit driver inputs** (`DriverRole`:
`Executable`, `Library of StableKey`, `Semantic`), each listed with its owner, so outputs
stay identical: syntax capacity and treaty authentication (Semantic), executable
validation, verify vs verifyLibrary, failure localization, MIR reuse facts (Semantic
candidates only, until MIRQ). Unifying any of them changes a diagnostic or capacity
outcome and needs a decision (Q1).

**1.3 Keys.** Query key = `<Phase>:<DriverKey>` (`ParseFile` keeps SYNTAX's key).
`DriverKey` = SHA-256 of length-prefixed fields: schema `buk.driver.v1`, role, package
source identity (`WorkspaceSnapshot.Identity`), import environment key (T4.10) plus the
captured authority scope, verification policy, profile, target triple, toolchain
identity, inspect flag. No path, request object, cancellation token or dense ID. Request
inputs (cancellation, work counters, shadow sinks) are passed to the driver per request
and never captured in a retained value, so T4.9 can keep the executor (not the driver) per
workspace.

**1.4 Envelope.** One `demand`: `Evaluate` with an inner `Result<'T, Diagnostic list>`
fingerprinted (`ok|…`/`error|…`, today's `RetainedPhases` rule); cancellation, capacity
and compiler/infrastructure failures are outer and never cached. `PhysicalPhases` and the
lazies go. Spans: the compute runs inside `queries.Measure(<prefix><phase>)`, prefix by
role (Q2).

**1.5 Consumers.** `CompilerSession` keeps only the semantic services over a `Semantic`
driver (snapshot, request, `Candidate`, `Diagnostics`, `Explain`, `BorrowDiagnostics`,
public projection for `explain api`) and exposes the driver for phase demands
(SemanticOperations ~40 sites, CanonicalFixes 3, tests ~90 uses). NativeBuild demands
`Object()` of an `Executable` driver on `work.Queries` (executable store, receipt and
inspection logic unchanged). PackageCompilation's leaf/dependent split becomes one
library product over a `Library` driver. `compileSourceFreeConsumer`,
`compilePublished*` (Service re-exports, ~200 test calls) keep their signatures and demand
the same driver. NumericPolicyService, Service, SemanticExplanations, CompileHost need no
change (they reach the driver through SemanticOperations/NativeBuild).

**1.6 Deleted.** `CompilationPhaseScope` (`RetainedPhases`/`PhysicalPhases`),
`compilePreparedSourceFreeModules`, `compileSourceFreeModules`, the `SourceFreeCompilation`
query and `querySourceFree`, `compileLeafLibrary`/`compileDependentLibrary` sequencing
(one library product), the session's own phase chain and its keys (`ModuleHeader:entry`,
`BindModule:entry`, `TypecheckBody:Main`, `HirBody:Main`, `VerifyHir:Main`,
`CodegenUnit:Main`, `ObjectFile:Main`), and one of the dependent library's three
projections if the parity goldens prove the leaf shape (preliminary with symbols, then
final) byte-identical.

**1.7 Contracts.**
- SYNTAX: `Parse()` moves verbatim into `CompilationDriver.fs` (a top-level `parsePackage
  queries cancellation sources` used by every route); SYNTAX's parse-key/rebase edit lands
  there at integration.
- FRONT/FRONT2 (R14): the driver calls the unchanged binder entries in `Bound()`; FRONT2's
  per-body families replace that one query's compute behind the same executor. FRONT's
  overlay interner is the natural home of the copy-on-write context T4.10 layer A/B needs
  (Q3).
- MIRQ: the five MIR transitions are driver queries; MIRQ re-keys them per function.
- AUDIT: the comparator drives public entry points; nothing new needed.
- T4.9 (FRONT2): executor retention only; keys already content-only.

**1.8 Tests.** New `CompilationDriverTests.fs` (Slice=driver, affinity rule): a session and
a build of one package demand the same driver keys and products; an outer cancellation or
capacity outcome is not cached and a re-demand recomputes; a source rejection is an inner,
cached product; every route charges identical mirWork/inference work for the same package
(fresh). Parity: `tests/fixtures/perf-parity/t4-7-driver.json` captured at the parent
(`.bki` and object bytes of every Std library and dependent library, bsum, a corpus sample
of roots); full-diagnostics comparison of the whole corpus parent vs head (R59). QueryTests
pinning old literal keys migrate to the driver keys.

**1.9 Adding a phase (R73, optimization readiness).** A phase is one local function over the
generic `phase name detail compute` helper; the driver holds no phase table or enumerated
list that a new phase must be registered in. To add an HIR simplification after `VerifyHir`:
`let simplified shape = phase "SimplifyHir" [ shapeName shape ] (fun product -> hirVerified shape |> Result.bind (...))`,
then point `generic` at `simplified` instead of `hirVerified`. A MIR transform between
transitions is one `mirPhase "<Name>" shape "<span>" (fun () -> ... transition ...)` that
demands its predecessor and is demanded by its successor. Each gets, with no other change:
- key `<Phase>:<package>@<16 hex>` from `identityOf` (base identity, imports' identity, phase
  name, detail list); a new input of the phase goes into its detail list;
- the one envelope (`evaluate`): a source rejection returns `UserDiagnostics` and becomes a
  fingerprinted inner product; cancellation, capacity and compiler failures stay outer and
  uncached;
- work: the compute charges through `inputs.Work` (inference, mir, verify checks), which the
  executor captures per query and replays on reuse (R11); a MIR transform runs under
  `transition` (request verification policy, Shadow reporting, source-mapped rejections);
- spans: optional, by route (`DriverSpans.Mir` prefix for MIR phases).
Fixed points a new phase may need to touch, each local: `Emit` demands its chain explicitly to
keep today's span order (add the phase there only if its span must precede emission), and
`ReuseFacts` peeks the MIR products that carry reuse facts (add a phase only if it carries
them). Route differences stay `DriverRoute` flags, so a phase that exists on one route only is
one flag, not a second driver.

### 2. T4.10: import environment (price first)

**2.1 What is per root today** (helper survey, IMPORTS matrix): the closure load
(`loadDependencyClosure`: admission shared; full `ImportedTypeCatalog.rehydrate` of every
bundle into one context in closure order), `combinedOverlay` (per-bundle facts shared), the
wire closure (one replaceable slot guarded by demand), `combineSourceFreeCompilations`
(45.4 test-s), `ImportedTypeCatalog.prepare` (14.1), `ImportedDeclarations.prepare` (27.4),
rehydrate (3.9), inventory 2.4, overlay merge 1.1 (≈94 of 2,492 corpus test-s).

**2.2 Split by input.** Root-independent (function of ordered admitted closure, cohort,
triple, compiler): closure load and rehydrate, combined overlay (layer A). Demand-dependent
(required keys per dependency, `MemberDemand`, `ImportedNameSelection`, authenticated
keys): wire merge, catalog and declaration preparation, generic inventory (layer B).

**2.3 Shape.** New module `ImportEnvironment.fs` beside `SourceFreeCompilation` (plan §4.2),
tables owned by `LibraryCompilationMemo` role `import-facts` (process only, CC1; no store
role, R12):
- `EnvironmentKey` = SHA-256(schema, compiler identity, triple, cohort, ordered
  admission identities in closure load order); layer A product = loaded closure + combined
  overlay, frozen.
- `DemandKey` = EnvironmentKey + canonical demand (per dependency ordered required keys,
  `MemberDemand`, names, direct packages, importable, authenticated and canonical-disjoint
  keys); layer B product = prepared consumer imports. This is the host edit case (bsum and
  50k private edits keep their demand).
- Dense IDs: a reused product hands the root a copy of the prepared semantic state at the
  same allocation frontier as fresh preparation, so imported and root IDs are unchanged
  (numbering kept; no dependency on SYMBOLS/DIAG). Needs a deterministic fork of
  `SemanticContext` plus catalogs and prepared declarations (Q3).
- Trust: admission per bundle still runs (shared, CC1); `Target.isAdmitted`, authority
  capture and grants fresh per request (OC12) and authority-derived keys are key inputs;
  successes only; captured work replayed (`CaptureWork`/`ReplayWork`, R11).

**2.4 Pricing plan (after GO, before code).** (a) Corpus summed test-s of every `import-*`
and `sf-import-*` span at base (`test -Filter "Category=Corpus"` with measurement, the
IMPORTS method). (b) Uncommitted in-process experiment: compile bsum and the 50k program
twice in one process with `LibraryCompilationMemo.shared`, read the second compile's
import spans (the host edit's import share without `-ViaHost`, R13). (c) Cost of the
fork/copy of the prepared state on the same programs. Proceed with layer B if (b) minus
(c) is at least 5% of the bsum edit; layer A if (a)'s rehydrate + overlay rows exceed the
copy cost across the corpus; otherwise `measured-short` with the numbers.

### 3. Risks

- R-1 Capacity: driver queries add `Evaluate` calls (evaluation count, depth ≤ ~70 of 256,
  retained ≤ ~600 of 4096 for a Std closure); tests with lowered limits may cross
  differently. Check every test that sets `QueryLimits` before switching the physical
  routes; mirWork/inference work are unchanged by construction.
- R-2 Route differences (syntax capacity, treaty authentication, leaf binding without
  import selection) must stay explicit unless a decision unifies them (Q1).
- R-3 Merge conflicts at integration: SYNTAX (Parse), FRONT (ConsumerBinding move), MIRQ
  (driver MIR), SYMBOLS (dependent projection). Recommend DRIVER merges early.
- R-4 Size: ~2,000 changed lines across six files; done in order (driver + session,
  physical root, libraries, source-free entries, deletion), each step with the parity
  goldens.
- R-5 T4.10 layer B may price below its copy cost; then `measured-short`.

## Measurements

All at base `68061041` plus uncommitted pricing instrumentation (reverted; patch kept outside
the repository): `QueryExecutor.Measure` accumulates inclusive wall per span name when
measurement is off, plus temporary spans `price-admit`, `price-rehydrate` (inside
`loadLibraryDependency`), `price-load-closure`, `price-selection` (root build). Shared machine,
`DOTNET_PROCESSOR_COUNT=2`, indicative.

**T4.10 price 1, corpus** (`test -Filter "Category=Corpus"`, 4,784/4,784 passed, TRX
`e7c28383…`, 2,149 test-s instrumented, wall 3.9 min; `.buk/perf/corpus-price-base.json`).
Summed inclusive seconds over all shard processes:

| Span | Calls | s | Layer |
| --- | ---: | ---: | --- |
| `sf-import-prepare` (inclusive of the rows below it) | 4,807 | 180.4 | |
| `import-wire-closure` | 4,888 | 105.7 | demand (T3.13 remainder; already one-slot memo, 78 hits) |
| `import-overlay` (43 facts misses 25.1 s at shard start) | 4,888 | 27.8 | A (per bundle already shared) |
| `import-declarations` | 4,888 | 19.7 | B |
| `import-wire-merge` | 4,888 | 13.9 | B |
| `import-type-catalog` | 4,888 | 11.0 | B |
| `import-generic-inventory` | 4,888 | 1.8 | B |
| `price-selection` (root `sourceFreeImports`; `import-parse` 1.9 s is the root parsed a second time) | 4,793 | 15.3 | item 6 (shared Parse) |
| `price-load-closure` (admit 9.6, rehydrate 2.7) | 4,793 | 12.4 | A |

Layer B corpus ceiling: 46.4 test-s times the demand hit rate; the one-slot wire memo hit
78 of 4,888, so corpus roots rarely repeat a demand. Layer A ceiling: rehydrate 2.7 plus the
overlay merge (≈1) test-s; admission is already shared (CC1).

**T4.10 price 2, warm in-process rebuild** (the host edit's import share without
`-ViaHost`, R13): an uncommitted xUnit harness builds each program once cold, then five times
warm in one process (`LibraryCompilationMemo.shared`, no persistent store). Warm 3–5:

| Program | Wall s | `sf-import-prepare` | `import-declarations` + `import-type-catalog` (B) | selection (`import-parse`) | load closure (A) |
| --- | --- | --- | --- | --- | --- |
| bsum | 0.895, 0.879, 0.856 | 0.013, 0.012, 0.011 | 0.012, 0.011, 0.009 | 0.018, 0.004, 0.003 (0.003, 0.002, 0.001) | 0.003 |
| 50k (generated, seed 1) | 29.5, 32.0, 32.1 | 0.051, 0.052, 0.051 | 0.050, 0.050, 0.049 | 0.230, 0.252, 0.208 (0.197, 0.218, 0.175) | 0.003–0.004 |

The wire closure and merge already hit their memo on an unchanged demand (warm rows show
≤ 0.001 s). Layer B removes ≤ 1.3% of the bsum edit and ≤ 0.2% of the 50k edit; layer A
≤ 0.4%. The largest per-root import row on the edit path is the second parse of the root
for import selection (50k: ≈0.2 s, 0.7%), which item 6 removes by having selection read the
driver's `Parse`. Prepared imports (`PreparedImportedDeclarations`, `SemanticContext`) are
immutable values, so the proposed whole-closure bottom layer would need no copy.
The member's R49 `ImportLayer` representation had no caller and was deleted under
R114; its actual wiring remains carried with FRONT2 I1 under R104. This historical
price does not establish that the proposed layer is implemented.

**T3 delta at head** (615d23d7, uncommitted throwaway harness removed after the run; in-process
`NativeBuild.buildWithSessionMeasured` with `LibraryCompilationMemo.shared` and measurement, the
generated 50k program, one cold then five warm builds; shared machine, indicative, not
interleaved with the parent). Warm walls 27.86, 29.08, 25.75, 27.33, 26.45 s; `import-parse`
0 ms in every build (the root parses once: `sf-parse` 157, 205, 143, 269, 180 ms);
`sf-import-prepare` 5–62 ms. The removed row's measured share is the parent's `import-parse`
(warm 50k 0.18–0.22 s ≈ 0.7% of the warm rebuild; corpus 1.9 test-s).

## Failed hypotheses

- H1 (g1 WIP, found in g2): physical driver keys bound only the package's content identity, so
  the Imports query of one library compiled for two roots in one request (numeric policy) was
  shared although the roots' captured authority scopes differ; later phase keys inherited the
  stale product's identity. Symptom: `grants` failed with the ICE "numeric-policy mir-work
  attribution replayed other than its retained shares" (a compile hit products the request had
  already charged, so its memo shares were short of its captured trace). Fix f346ef6a:
  `DriverInputs.Context` binds the compiling root and the authority scope (libraries: root
  identity and memo key) into every physical key, so products never collide where the base
  recompiled and never outlive their authority. After the fix: grants pass, mirWork 5,925,947.
- H2: measuring the parse span around every `parse()` demand counted 41 `sf-parse` calls per
  build (every phase demands the parse for its dependency edge); the span now times the first
  demand per driver only.
