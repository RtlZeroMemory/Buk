# PERF-IDENTITY-001 member DRIVER: completion matrix

Member DRIVER (generation 1), branch `slice/perf-identity-001-driver`, base `68061041`.
Tasks: T4.7 item 6 (one driver over query families), T4.10 (import environment, price
first). Tier C; review surface: the driver, query keys and import trust (after-M3
pre-review, R4).

## Completion matrix

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| D1 | T4.7(6): one driver; root, library (leaf and dependent), source-free and session compiles are demands of it | implemented-unverified | WIP g1 commit (not yet built) | one owner `CompilationDriver` (CompilationDriver.fs): session, root (NativeBuild), leaf and dependent libraries (PackageCompilation), source-free entries (SourceFreeCompilation `consumerDriver`) demand it |
| D2 | T4.7(6): phase products are retained typed queries keyed by stable content identities (parse per file, bind, HIR, MIR phases, projection, ABI/codegen, object) | implemented-unverified | WIP g1 commit (not yet built) | typed `Evaluate` queries: ParseFile (SYNTAX key) [+ ParsePackage only on the session route], Imports, Bind, Program, HirLower, VerifyHir, MirGeneric, InstantiateMir, SpecializeMir, PrimitiveMir, CodegenReadyMir, CodegenUnit, Emit; keys `<Phase>:<package>@<16 hex>` (DK1, R66) |
| D3 | T4.7(6): one envelope (inner fingerprinted source rejections; outer cancellation, capacity, compiler failure never cached) | implemented-unverified | WIP g1 commit (not yet built) | `evaluate`: inner `Result<_, Diagnostic list>` fingerprinted; outer failures uncached; success fingerprint = key identity (no structural fingerprint of large products) |
| D4 | T4.7(6): replaced sequencing deleted (`PhysicalPhases`, `compilePreparedSourceFreeModules`, `compileSourceFreeModules`, `querySourceFree`'s envelope, `compileLeafLibrary`/`compileDependentLibrary` split, session phase chain and keys `BindModule:entry`, `TypecheckBody:Main`, `HirBody:Main`) | implemented-unverified | WIP g1 commit (not yet built) | deleted: `CompilationPhaseScope`, `compilePreparedSourceFreeModules`, `compileSourceFreeModules`, `querySourceFree`, `compileSourceFreeModule`, the session phase chain and keys (`ModuleHeader:entry`, `BindModule:entry`, `TypecheckBody:Main`, `HirBody:Main`, `VerifyHir:Main`, `CodegenUnit:Main`), session `lowerHir`; leaf and dependent libraries still assemble projections separately (R24 open) |
| D5 | T4.7(6): every consumer demands through the driver (SemanticOperations, CanonicalFixes, NativeBuild, PackageCompilation, SourceFreeCompilation entries, Service re-exports, measurement spans) | open | | design §1.5 |
| D6 | R14: binder entry points unchanged (`ConsumerBinding.bind`, `ConsumerBinding.lowerHir`, `Binding.bindPackageModuleWithWork`) | open | | |
| D7 | SYNTAX's `Parse()` moved verbatim; location reported to main | implemented-unverified | WIP g1 commit (not yet built) | SYNTAX body moved to `DriverParse.parsePackage` in CompilationDriver.fs (per-file ParseFile verbatim; the ParsePackage wrapper only with the session syntax-capacity flag) |
| D8 | Span names kept or every reader updated (compile-scale.ps1, buk.ps1:2519, tests); `harness-test -WithCompiler` if changed | implemented-unverified | WIP g1 commit (not yet built) | R22: sf-* and session spans kept; leaf spans leaf-parse/leaf-bind/leaf-hir-lower/leaf-hir-verify/leaf-abi-plan (leaf-mir wrapper dropped); LibraryArtifactCacheTests 249/1263 and PreparedStdTests 150 migrated to leaf-bind; tools/compile-scale.ps1 readers NOT yet updated |
| I1 | Identical outputs: diagnostics (ID, position, order), `.bki` bytes, objects, executables, exit codes | open | | parity goldens `t4-7-driver.json`, full-diagnostics comparison vs parent |
| I2 | Identical work and capacity outcomes (R11): mirWork, inference work, verify work; evaluation/depth/retention limits | open | | risk R-1 |
| I3 | Trust boundaries unchanged (plan §4.3): `.bki` always verified, CC1, OC12 per request, BuildRequest-only environment (RequestInputTests) | open | | |
| T1 | T4.10 price on base: corpus summed test-s of `import-*`/`sf-import-*`; bsum and 50k repeated in-process compile import share | done | §Measurements (corpus TRX `e7c28383…` 4,784/4,784; warm in-process rebuilds bsum and 50k ×5) | instrumentation uncommitted and reverted |
| T2 | T4.10 implement what the price supports: frozen whole-closure environment (layer A) and/or demand-keyed prepared imports (layer B) | measured-short (R64) | layer A ceiling ≤ ~4 corpus test-s and ≤ 0.4% of a warm rebuild; layer B ≤ 46.4 corpus test-s × a low demand hit rate (one-slot wire memo 78/4,888) and ≤ 1.3% bsum / 0.2% 50k warm rebuild | not built. The import environment is the driver's `Imports()` typed query producing R49's `ImportLayer` directly, retained by the executor. Remaining per-root owners: the wire closure per demand (105.7 corpus test-s; T3.13's remainder) and prepare's root-dependent allocation (declarations 19.7, wire merge 13.9, catalog 11.0) |
| T3 | T4.10 acceptance: each removed row named with its measured share | open |  | removed by item 6 (implemented-unverified): the root second parse for import selection (root and dependent `sourceFreeImports` take the driver tree; the session provider keeps `import-parse`); delta to be shown at head |
| T4 | T4.10 `MemberDemand` in import keys: keys name stable identities only | open | | `MemberDemand` = names + `BuiltinTypeIdentity` (enum): stable; recheck against AUDIT's table |
| T5 | T4.10 dense IDs a root assigns to imported declarations unchanged (numbering kept) or outputs proven independent | open | | design §2.3: numbering kept |
| C1 | R29: the measured build entry returns the request QueryExecutor on every outcome (AUDIT extends it); the one driver keeps that property | open | | AUDIT owns the entry change; the driver must not swallow the executor on failure |
| C2 | R30: every cross-request product (import environment) hangs off the one injectable context (today `LibraryCompilationMemo` memo), never a module-level singleton | open | | |
| C3 | Leak row (AUDIT, owner DRIVER, R30): `PackageCompilation.sessionFromLoaded` binds `LibraryCompilationMemo.shared` into every session whatever memo the build receives; the session uses the build's context | implemented-unverified | WIP g1 commit (not yet built) | builds no longer use the session provider: NativeBuild builds the root driver with the build memo (`libraries`); semantic sessions keep `LibraryCompilationMemo.shared` (process context) |
| C4 | R49: the T4.10 layer produces `ImportLayer = { Imports: BindingImports; Frontier: SemanticContext }` (read-only, the root's fork at its allocation frontier, R23) for FRONT's LayerTable; INT connects | implemented-unverified | WIP g1 commit (not yet built) | `CompilationDriver.ImportLayer()` returns `ImportLayer { Imports; Frontier }` from the Imports product (consumer: `ImportedGenericHir.imports/context`; leaf: empty imports, fresh context); type defined in CompilationDriver.fs, INT reconciles with FRONT |
| C5 | R52: the driver constructs one MIR work capability per request from the request's executor (MIRID's `MirWork { Check; CheckVerify; Capture; Replay }`; on this base the `checkWork`/`checkVerifyWork` pair built in one place); INT reconciles MIRID's call-site lines | implemented-unverified | WIP g1 commit (not yet built) | `DriverWork.ofCompilation` and the session record build the three checks in one place each |
| C6 | R66 / DK1: one key grammar `<Phase>:<package>@<16 hex>`; library keys lose machine paths; pinned tests migrated to the phase prefix; a test that no capacity Key holds a path separator or drive letter | implemented-unverified | WIP g1 commit | `LibraryCompilation`/`LibraryImports` keys renamed; QueryTests "production query route records native spine dependencies" migrated (no backslash/drive in any key, no '/' in driver keys; ParseFile keeps SYNTAX's relative path). Still to migrate: QueryTests ~948/1042/1058 (Contains phase name), ~1704 (`Equal("ParsePackage")`), ~2397/2524 (`BindModule:entry`), ~478-512 (old `CompilationDriver(RetainedPhases ...)`); CompilerCliTests ~1553/1560 (`ParsePackage`); dedicated capacity-key test not written |
| C7 | R68: DIAG edits SemanticOperations.fs ~429-447; keep that block intact | done | SemanticOperations.fs untouched by DRIVER | |
| F1 | R21 follow-ups: each kept route difference listed with its observable difference; a missing check traced and reported as a defect QUESTION | implemented-unverified | WIP g1 commit (not yet built) | R21/R51 flags in `DriverRoute`: `SyntaxCapacity` (session; BUILD-SYNTAX-CAPACITY-001), `Treaties` (session; BUILD-FFI-TREATY-001), `Localized`, `MirReuse` (session candidates); leaf `LeafImports` (no import selection; `PresentBind` orders) |
| E1 | READY evidence: whole corpus; CompilerCliTests, QueryTests, LibraryCompilationMemoTests, ImportAdmissionTests, ImportFactsTests, LibraryArtifactCacheTests, LinkReceiptTests, host/service tests, semantic-operation tests; Slice=architecture; FactProducerGate, primitive inventory, PerfParity; mirWork unchanged; T4.10 A/B; corpus test-s parent/head; `check` | open | | |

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
immutable values, so a reused prepared environment would need no copy: R49's
`ImportLayer = { Imports = prepared.Imports; Frontier = prepared.Context }` is that value.

## Failed hypotheses

(none yet)
