# PERF-PRODUCTS-001 member KEYS: completion matrix

Member KEYS of the Sprint 2 integration wave (T2.3 early cutoff, T2.4 prepared
Std). Branch `slice/perf-products-001-keys`, base `9a180efa`. Spec:
[PERF-PRODUCTS-001](../../../slices/PERF-PRODUCTS-001.md); binding rulings:
[plan §10.3](../../../compiler-performance-plan.md#103-sprint-2-perf-products-001)
and coordinator rulings R7 and R11. Time numbers are indicative: five writers
share one machine (ruling R1).

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`,
`killed`, `skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`,
`out-of-scope(<reason>, <spec>)`.

## Design note (Phase A, code read at `9a180efa`)

**Why nothing cuts off today.** Two layers bind dependency *inputs*:
`LibraryCompilationMemo.key` binds each direct dependency's own key
(`PackageCompilation.compileDependency` passes `library.Key`), and the key's
`package` field is `snapshot.Identity`, which the loader (`Project.fs`
`loadCore`) computes over `alias=dependency.Identity` of every dependency, so a
Kernel source edit changes every dependent's identity as well. Both must go;
removing only the dependency keys would still miss.

**Owning functions and new types.**
- `Buk.Project` `WorkspaceSnapshot` gains `OwnIdentity`: the loader's identity
  text without the dependency identities (manifest bytes, sources, dependency
  aliases, native inputs/order/payloads/resources, triple, profile, toolchain).
  `Identity` stays byte-identical (locks, query keys and every other reader keep
  it). One construction site.
- `Buk.Semantics` projection: `InterfaceVector = { PublicContract;
  Implementation; Companion; Tooling; Codegen }` (`ContentHash` each), computed
  by one private function over an opened image's manifest and section
  directory, exposed as `Projection.interfaceVector` (over `BundleImage` bytes,
  for library keys before any admission) and over a `VerifiedBundle` (for the
  executable key from admitted imports, memoized lazily in the immutable
  `AdmittedBundle`, no cancellation inside the lazy so no cancellation is ever
  cached). Channels (v1, every consumer binds all five): `PublicContract` =
  manifest public contract hash; `Implementation` = today's
  `physicalContentIdentity` unchanged (whole manifest minus `Authority` and
  `Signature`, every section; parity goldens keep using it); `Companion` =
  `relations/*` and `native/*`; `Codegen` = `targets/*`; `Tooling` =
  `tooling/*` (each: length-prefixed name, length, directory hash and bytes,
  sorted by name; an empty channel hashes its tag only). The channel split is a
  routine naming choice inside R11 (finer consumers later change values, not
  the schema).
- `PackageCompilation`: one `dependencyClosure` function (extracted from
  `loadDependencyClosure`: the ordered breadth-first closure that also fixes
  catalog allocation order) used by both loading and key derivation.
  `CompiledLibrary.Key` is replaced by `Vector` (computed once from the memo's
  retained, admitted bundle bytes; `LibraryArtifact` carries it lazily so a hit
  never rehashes).
- `LibraryCompilationMemo.key` (schema `buk.library-memo.v4`): compiler/image/
  host-dependencies, cohort, `OwnIdentity`, full target, profile, toolchain,
  root-profile/root-toolchain (until T2.4), own authority scope, limits,
  aggregate-work, verify-each, then one `closure` field per closure member in
  closure order: alias, package name, the five channels and that member's
  authority scope triple. `executableKey` (schema `buk.executable-memo.v4`) is
  the same derivation over the root plus `CodegenIdentity`; its closure vectors
  come from the admitted imports (`fst imports`), paired with the closure
  snapshots for scopes; the separate `importedContents` fingerprint is deleted.
- Deleted: dependency input keys in keys, `CompiledLibrary.Key`, the
  `executable-import-identity` per-bundle hashing pass (replaced by the memoized
  vector), `importedContents`.

**Why the closure, scopes and order.** A dependent's compile reads the admitted
bundles of the whole closure (capsules reference capsules of transitive owners,
CP2), the canonical-Std scope of every closure member (`sourceFreeImports`
`canonicalTypeKeys` walks the closure) and the closure order (it fixes the
allocation order of imported catalogs, hence dense IDs and symbols). Dependency
*sources* reach only failure text (`unexportedMember`, SEM212), and failures are
never retained. Signing is RSA PKCS#1 v1.5 (deterministic), so equal content
under one signer gives equal bytes and equal admission identities: an aggregate
replay after a cutoff charges exactly what recompilation charges.

**T2.4 plan (price first).** Code reading predicts the price: in one load every
snapshot carries the loader's single profile and toolchain, so `root.Profile`/
`root.ToolchainIdentity` (read by `compileDependentLibrary`) equal the
library's own; grant scopes are `package|rows` with no root identity; limits
and aggregate mode are defaults on the CLI. So Std is expected to hit across
bsum, Rift and Weave already; the experiment measures it. Narrowing then means
`compileDependentLibrary` reads the snapshot's own profile/toolchain (equal by
the loader invariant, so no output changes) and the two root fields leave the
key. Publication needs a library-only compile route: `bukc prepare
<manifest>...` (one process, one memo) compiling each package graph as
libraries into the attached store, invoked by `grants` for every `lib/*`
manifest after the grant passes (QUESTION Q2). `scale` gains `prepared`: the
run's lib copy is prepared into the run's private store, then the first bsum
build is timed.

**Risks.** (1) Kernel recompilation itself may dominate the 4.0 s target
(Kernel is 84% of mirWork): measured-short is recorded with the owning cost.
(2) An offset-shifting private edit changes capsule bytes (closure names carry
offsets until ID1): the known miss, tested and reported. (3) Shared-file merges:
`ProjectionBundle.fs` (IMPORTS may touch admitted-bundle facts), `NativeBuild.fs`
(LINK's receipt binds the executable key), `compile-scale.ps1`, `buk.ps1`.

## T2.3 Early cutoff (ECUT1, R11)

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| 3.1 | Library key binds the interface vector of every admitted image in the transitive closure, canonical order, plus every closure member's authority scope; dependency input keys removed | done | f3af5292: `LibraryCompilationMemo.key` schema v4 binds per closure member (from `PackageCompilation.dependencyClosure`, the load order) alias, package, five channels, authority scope; `CompiledLibrary.Key` deleted; `EarlyCutoffTests` 5/5 and the focused set 126/126 (TRX b7519c96, PASS test-evidence) | closure order = catalog allocation order |
| 3.2 | Executable-compile key binds the same closure vectors and scopes (from admitted imports) | done | f3af5292: `executableKey` = library derivation over the root + CodegenIdentity, vectors from `Projection.interfaceVector` of each admitted import, checked against the closure by package; `importedContents` and the `executable-import-identity` pass deleted (span now `executable-cache-key`) | |
| 3.3 | Own package identity excludes dependency identities (`OwnIdentity`) | done | f3af5292 `Project.fs`: one field list, `Identity` unchanged byte for byte (parity goldens and locks unchanged: `NativeOutputParityTests` passed in TRX b7519c96) | R12 |
| 3.4 | Vector channels cover the whole physical content except the signature envelope | done | `ProjectionBundle.vectorOf`: Implementation = former `physicalContentIdentity` hash, unchanged (parity goldens `t1-*.json` still pass); `ImportAdmissionTests.interface vectors bind dormant actual bytes without demanding them` (tooling byte: Implementation and Tooling move, other channels equal; image route equals admission route) | lazily memoized per `AdmittedBundle` and per retained artifact; nothing cancellable inside the lazies (R12) |
| 3.I1 | CC1 purity: equal image bytes give equal outputs | done | every `EarlyCutoffTests` case compares all objects and the executable with a clean build (no memo, no store) of the same tree; `scale std` paired products equal between parent and candidate compilers (Assert-PairedProducts, 5 rounds) | dependency sources reach only failure text (SEM212), never retained |
| 3.I2 | Executable bytes after a cutoff equal a clean build's (KILL if any consumer output differs) | done | `EarlyCutoffTests` (private, inserted, public, capsule, shifted): objects + executable byte-equal to clean; no KILL | |
| 3.I3 | Store entries still re-admitted (OD4) | done | store route unchanged (`admitStored` reseal + admission); `LibraryArtifactCacheTests` 100% pass in TRX b7519c96 incl. damaged/substituted/foreign-key entries | |
| 3.T1 | Test: base private edit → base recompiled, every other package hits, root object hits, executable equals a clean build | done | `EarlyCutoffTests.a private base edit recompiles only the base and the root object hits` (also an inserted private function before every declaration: still cutoff) | |
| 3.T2 | Test: base public edit → dependents recompile | done | `EarlyCutoffTests.a public base edit recompiles every dependent and the root object` (3 misses, root miss) | |
| 3.T3 | Test: generic capsule body edit → consumers recompile, including a transitive consumer (A1) | done | `EarlyCutoffTests.a generic capsule edit recompiles its direct and transitive consumers` (cut-top imports only cut-mid; 3 misses, root miss) | |
| 3.T4 | Test: transitive grant-scope change misses | done | `EarlyCutoffTests.a transitive grant scope separates the dependent's library key` (cut-wrap's own scope empty under every root; granted roots share the key, an ungranted root's differs) | |
| 3.T5 | Test: offset-shifting private edit → known miss until ID1 | done (known miss) | `EarlyCutoffTests.an offset-shifting private edit misses until stable closure names`: a private function inserted before a capsule holding a closure changes the base image (closure names carry offsets): 3 misses, root miss, outputs equal clean | without a closure in a capsule the same insertion cuts off (3.T1) |
| 3.T6 | Existing memo/cache/parity tests updated where they pinned dependency-input misses | done | `LibraryCompilationMemoTests.library source edits miss by content…` (private base edit: 1 miss, 1 hit); `LibraryArtifactCacheTests.changed sources, manifests…` (mid-source, base-source, base-member, base-manifest: dependent and root object hit; dependency edge: miss); both pass in TRX b7519c96 | |
| 3.A1 | `scale` `std` workload: Kernel private edit → bsum ≤ 4.0 s CLI | measured-short | `scale -Workloads std -Repeat 5 -SkipRust -BaselineCompiler <parent image ba403be9…> -Output .buk/perf/scale-t23-std` (interleaved, shared machine, indicative): parent 9.34 s (8.13–10.21) → task 5.72 s (5.23–6.11), −39%; cache split asserted: exactly Kernel misses, root object hits. Remaining cost: Kernel's own recompilation, `dependencies` group 3.61 s (Kernel's pipeline: MIR phases and verification, owned by PERF-VERIFY-001 and PERF-IDENTITY-001 body-level reuse), plus process start and JIT (0.91 s, 5,569 methods; removed by the host, HOST1) | cold unchanged (9.22 → 9.16 s) |
| 3.A2 | Host row ≤ 3.0 s | integration-only(host) | | |
| 3.A3 | mirWork unchanged (6,983,797) | done | `numeric-policy -Strict -Output .buk/perf/np-t23.json` at f3af5292: mirWork 6,983,797 (parent 6,983,797, coordinator gate) | |
| 3.D | `compiler/incremental-compilation.md` key sections; ECUT1 row amends OC11 (R15); scale std assertion (R14) | done | f3af5292 | |

## T2.4 Prepared Std (price first)

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| 4.P | Price: one private store, bsum then Rift then Weave; Std store hits on the 2nd and 3rd builds | done | parent 9a180efa compiler, `scratchpad/price-t24.ps1` (private `BUK_CACHE_DIR`/`BUK_CACHE_KEY_DIR`, `bukc build --report`): bsum 9 Std packages miss and publish (1 of them published by the first attempt that stopped at PRJ032); Rift: library store 9 hits, 0 misses; Weave: 9 hits, 0 misses (executable miss each, as expected) | every shared Std package already hits across roots |
| 4.K | KILL check: root-scoped fields read by Std compiles (proof by code path) | done (KILL condition met for grant scopes; fallback in force) | Std compiles read the grant scopes (`canonicalTypeKeys`, `FfiBindgen.authenticateBuiltinProtocol`, binder authorities) and `root.Profile`/`root.ToolchainIdentity` (`compileDependentLibrary`). Profile and toolchain equal the library's own by the loader invariant (`Loader.loadCore` gives every snapshot of one load the same profile and toolchain; one construction site). Grant scopes are `package\|rows` (`Ffi.rawFfiScope`/`trustedScope`/`canonicalStdScope`) and are bound in the key (`authorityScope`), so the spec's fallback applies: prepared Std serves only roots with equal grant scopes. Limits and aggregate mode are request defaults on the CLI. The price (4.P) shows no Std miss across the tracked roots, whose scopes are equal | review r1 F2 (R43): relabelled from "no KILL" |
| 4.1 | Narrow the Std library key to the fields its compile reads | out-of-scope(condition not met: 4.P shows no Std miss across roots, so the spec's "if Std packages miss only because of root-scoped fields" is false; the key keeps its fields, PERF-PRODUCTS-001 T2.4) | 4.P, 4.K | |
| 4.2 | `grants` also publishes every Std package (host target, `baseline`) into the user's store | done | 38b4c600: `bukc prepare` (R13: CommandLine/Program/Service lines, `NativeBuild.prepareWithOptimization`), `Publish-PreparedStd` in `tools/buk.ps1` after a passing lib grant route. Real run at 0f6c4bf5 (`DOTNET_PROCESSOR_COUNT=2`): `PASS grants` after 1 grant pass, `prepared` each of the 20 lib packages, `PREPARED 20 lib package(s) into the library store in 13.4 s`. `harness-test -WithCompiler` passed (`Test-Grants`: prepare runs once over the tracked lib manifests after a pass, never for `-Manifest`, and a failing prepare fails grants) | |
| 4.3 | `scale` `prepared` scenario | done | 38b4c600: std workload, candidate only: `Publish-PreparedStd` (bsum's Std closure, lib-root PRJ032 grants, timed setup) into a fresh store per round, then `Measure-Buk 'prepared'`. Run `.buk/perf/scale-t24-std` (4.A1): 5/5 samples valid, cache split asserted each round (9 library hits, 0 library misses, executable miss) | |
| 4.T1 | Test: Rift after bsum hits every shared Std package | done | `PreparedStdTests.Rift built after bsum hits every shared Std package` (fresh processes, private store; Rift executable equals a store-less build) passed (2/2, PreparedStdTests, test-evidence PASS at 38b4c600 content) | |
| 4.T2 | Test: a root with a different grant scope that Std compiles read misses | done | `PreparedStdTests.prepared libraries serve roots with equal grant scopes and never a different scope` (prepare refuses without the library's grant (PRJ032) and for executables (PRP001); a granted root is served both prepared libraries; an ungranted root misses the trusted library, fails PRJ032, adds no entry) | |
| 4.A1 | First bsum build with prepared Std ≤ 2.6 s CLI (gate 2.9 s); reported separately from an empty store | measured-short | 0f6c4bf5, `scale -Workloads std -Repeat 5 -SkipRust -BaselineCompiler .buk/perf/parent-compiler/bukc.exe -Output .buk/perf/scale-t24-std` (interleaved, shared machine, indicative): **prepared** (candidate only) 4.05 s median (3.85–4.23); **empty store (cold)** parent 10.59 s (9.49–10.84), candidate 10.22 s (9.37–10.77): prepared is −60% against the empty store. Prepared split: dependencies 0.3 s (re-admission and reseal of 9 stored bundles, OD4), import preparation 1.3 s, root compile 2.1 s (MIR 1.1 s), link 0.1 s, JIT 0.71 s (4,391 methods). Same run: Kernel private edit → bsum parent 10.51 s (9.39–10.80) → candidate 6.81 s (6.02–7.08), −35% | Owners of the remaining 1.45 s over 2.6 s: root import preparation (IMPORTS T2.1 import facts, then the host's retained admissions, HOST1), the root's own MIR (PERF-VERIFY-001 / PERF-IDENTITY-001), process start and JIT (HOST1). The host row (4.A3) is integration-only |
| 4.A2 | `grants` added duration (HS4 S3 step) | done | real `grants` at 0f6c4bf5 (`DOTNET_PROCESSOR_COUNT=2`): total 109.5 s (1 grant pass, compiler changed since the last grant), of which `bukc prepare` over the 20 lib manifests 13.4 s (the PREPARED line). A grants run without prepare was not timed in the same window, so 13.4 s is the added step's own wall time | indicative (shared machine) |
| 4.A3 | Host row ≤ 1.3 s | integration-only(host) | | |

## Review r1 fixes (ruling R43)

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| R43.F1 | One owner for snapshot source replacement; both identities recomputed; regression | done | `Buk.Project.WorkspaceSnapshot.seal` derives Identity and OwnIdentity from the snapshot's other fields (the loader seals every snapshot through it; Identity byte-identical: `NativeOutputParityTests` and the lock checks pass) and `WorkspaceSnapshot.withSources` is the one replacement route, used at CompilerSession (document edit), CanonicalFixes (fix candidate), SemanticOperations (repair candidate, measured member edit). Regression `EarlyCutoffTests.an edited session snapshot carries the identities and key of a fresh load` (edited Identity, OwnIdentity and library key equal a fresh load of the edited tree and differ from the original). It fails with the document-edit site of 22ba8a63 restored (uncommitted): `Assert.NotEqual() Failure: Values are equal` on OwnIdentity | Private construction is not possible cleanly: F# record copy-and-update cannot be restricted per field, and a private representation hides every field from all readers. The field doc names `withSources` as the only route. Edited identities are now content identities: an edit back to the loaded bytes gives the loaded identity (document versions stay GUIDs, so stale repairs are still refused: `SemanticExplanationTests` pass) |
| R43.F2 | 4.K records the KILL condition met for grant scopes, fallback in force | done | row 4.K | |
| R43.F3 | Build-level non-empty-scope miss test, if cheap | out-of-scope(not constructible with unchanged inputs, PERF-PRODUCTS-001 T2.4) | A scope is `package\|rows`, where the rows come from the package's own requested declarations, and a grant authorizes a package's whole request or nothing (`grantResolvedAuthority manifest [packages]`). So for an unchanged image the scope is either the full request or absent. A different non-empty scope needs different declarations, which changes OwnIdentity and the image first. The present/absent pair is covered at build level (`PreparedStdTests` 4.T2: the ungranted root misses, fails PRJ032, adds no entry) and the transitive pair at key level (3.T4) | |
| R43.F4 | `prepare` in the NativeBuild.fs header and in language/modules-packages.md | done | NativeBuild.fs header; modules-packages.md paragraph beside `resolve` and `package` (PRP001, fresh authority, equal-key reuse, `grants`) | the OC11 pointer stays on the ECUT1 row (optional per the review) |
| R43.F5 | Dependency sources parsed only for SEM212 text: lazy, SEM212 byte-identical, measured | done | `PackageCompilation.sourceFreeImports`: the dependency tree is a `lazy` that only `unexportedMember` (SEM212 text) forces. SEM212 cases pass byte-identical: corpus `fail/std-kernel/*-reexport-text`, `fail/fixed-array-literal-codes` (corpus 4745/4745, TRX `bb6f5b3a`), `ModuleNamespaceTests`, `ModulePackageTests`, `NativeGenericTests` (in the 526/526 run). `import-parse` span, `scale std` N=5 (`.buk/perf/scale-t24-std` at 22ba8a63 vs `.buk/perf/scale-f5b-std`): cold 89.8 ms, 21 calls, 79 MB → 7.7 ms, 6 calls, 8 MB; Kernel private edit 22.0 ms, 4 calls → 2.4 ms, 1 call; prepared 16.2 ms, 4 calls → 1.7 ms, 1 call | Walls were not interleaved (different windows; prepared 4.05 → 3.70 s, cold 10.22 → 9.49 s), so only the span delta is attributed. An interleaved A/B against the 22ba8a63 image is refused by the scale script, whose baseline cache assertion expects a compiler without early cutoff |

## Member evidence

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| E1 | `LibraryCompilationMemoTests`, `LibraryArtifactCacheTests`, `NativeOutputParityTests`, `ImportAdmissionTests`, `ArgumentAuthorityTests`, Std/dogfood subsets | done | 0f6c4bf5 content, `test -Filter` over EarlyCutoffTests, PreparedStdTests, LibraryCompilationMemoTests, LibraryArtifactCacheTests, ImportAdmissionTests, NativeOutputParityTests, ArgumentAuthorityTests, InterfaceRequestTests, CompilerCliTests, NativeStdTests, NativeDogfoodTests: 274/274 passed, PASS test-evidence (TRX `46a2651c`). Corpus `test -Filter "Category=Corpus"` (every case builds through the in-process library memo with the v4 keys): 4745/4745 passed, PASS test-evidence (TRX `bcd9ff96`). After the r1 fixes (R43): the same set plus SemanticExplanationTests, ModuleNamespaceTests, ModulePackageTests, NativeGenericTests and CapsuleDispatchTests: 526/526 passed, PASS test-evidence (TRX `b5b4eb63`); corpus 4745/4745, PASS test-evidence (TRX `bb6f5b3a`) | |
| E2 | harness-test (grants, scale) | done | `harness-test -WithCompiler` at 0f6c4bf5: PASS harness-self-test (incl. PASS compile-scale self-test, the five grants fixtures, PASS scale workloads) | the std workload's `prepared` cell ran for real in 4.A1 |
| E3 | numeric policy | done | `numeric-policy -Strict -Output .buk/perf/np-t24.json` at 0f6c4bf5: 39 sources, 0 violations, mirWork 6,983,797 (unchanged from the parent); after the r1 fixes `np-r43.json`: 6,983,797 | |
| E4 | `check` | done | `pwsh ./tools/buk.ps1 check` passed on 22ba8a63 and on the r1 fixes commit (this matrix's commit) | |
