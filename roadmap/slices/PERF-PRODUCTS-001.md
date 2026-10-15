# PERF-PRODUCTS-001: Sprint 2, shared products, early cutoff, true no-op and the compile host

| Field | Value |
| --- | --- |
| Lane | C |
| Sprint | 2 of 5 in the [compiler performance plan](../compiler-performance-plan.md) |
| Minimum review tier | C (projection trust, cache keys, publication of receipts) |
| Pre-review | required after M2 |
| Depends on | PERF-REDUNDANT-001 landed and its gate measured |
| Unblocks | PERF-VERIFY-001 |
| Decisions | XR1, ECUT1, HOST1, SGC1 (decided; CC1a not adopted, so T2.2 is the lazy projection signer: see plan §10.3) |
| Profile | stdlib-core |
| Status | landed (Sprint 2 of the [compiler performance plan](../compiler-performance-plan.md); five members integrated on one branch; landed at `f5ba5310` (S3 receipt: 9,441 tests, 11.1 min); [sprint record](../assessments/perf-products-001/README.md)) |

Line numbers are those of `8c1767cb`; re-anchor by function name.

## Goal

Never redo work whose inputs did not change: across the compiles of one process
(test host, compile host), across processes (persisted admission), across
packages (early cutoff) and across builds (a true no-op). Make the compile host
the default way `bukc build` runs, through the same driver.

## Entry criteria

- Sprint 1 landed; its measured gate is in its report.
- XR1, ECUT1, HOST1 and SGC1 are decided (plan §7). CC1a is not adopted, so there
  is no persisted admission.

## Milestones

- **M1 (in-process sharing):** T2.1. Landable alone.
- **M2 (cross-package reuse and the true no-op):** T2.2–T2.6. Pre-review after M2.
- **M3 (host):** T2.7–T2.9.

## Tasks

### T2.1 Shared per-bundle import facts (narrowed by plan §10.3; the items below beyond per-bundle facts wait for Sprint 4)

- **WHERE.** `src/Buk.Compiler/SourceFreeCompilation.fs` `prepareConsumerImports`
  (~198-268), `combinedOverlay` (~144-192), `dependencyOverlay` (~58-142: loads and
  verifies every generic capsule of every dependency to compute the async ABI
  set ~81-108; computes `tryPublicAbiTypeKeys` a second time ~98);
  `src/Buk.Semantics/Projection/ProjectionBundle.fs` `loadTarget` (~1204-1239:
  linear directory scan, target decode, fixed-array realization);
  `src/Buk.Compiler/SourceFreeDependencies.fs` wire memo (~1794-1849, keyed by the
  root's `MemberDemand`); `src/Buk.Semantics/Imports/ImportedTypeCatalog.fs`
  mutable `Context`/`Types` (~82-99) written by `substituteType` (~1891-1897);
  per-bind registration `Binding.fs` ~182-210.
- **WHAT.**
  1. New module `ImportEnvironment` in `Buk.Compiler` (file after
     `SourceFreeDependencies.fs`; fsproj and `status/compiler-architecture.json`).
     `ImportEnvironment.obtain : CompilationWork -> EnvironmentKey -> Result<ImportEnvironment, CompilerFailure>`.
  2. `EnvironmentKey` = ordered admitted bundle identities of the whole dependency
     closure, cohort, target triple, compiler identity. It does **not** include
     the root's member demand.
  3. The value holds, computed once: decoded target sections and ABI type keys
     per bundle (one computation each), the async ABI set, the frozen imported
     type catalog, declaration tables, the generic inventory and the complete
     wire closure for the whole selection-free closure.
  4. A root's selection (`ImportedNameSelection`, member demand,
     canonical-disjoint selection) becomes a view computed from the environment by
     the existing selection algorithm, per compile, cheap.
  5. `ImportedTypeCatalog`'s shared value is immutable; `substituteType` writes to
     a per-compile overlay (copy-on-write context) so consumers never see each
     other's interning.
  6. Sharing goes through `LibraryCompilationMemo`'s single-flight gate and LRU
     (never an F# `Lazy`, which would cache one request's cancellation); failures
     and cancellations are never retained.
  7. Consumer authority, grant and target checks stay per compile (OC12).
  8. Delete the per-compile overlay/catalog/declaration preparation and the
     demand-keyed wire memo.
- **WHY.** Depending on Std.Kernel costs ≈1.18 s per corpus case (≈48% of corpus
  test-seconds; sceptic B: 1,700–3,000 test-s are this preparation); import
  preparation is 0.88 s of a bsum CLI edit.
- **INVARIANTS.** For every root, the selected declarations, catalog contents seen
  by binding, diagnostics, `.bki` bytes and objects equal today's. Authority
  freshness (OC12). Determinism under concurrent consumers.
- **TESTS.** (a) Selection parity: for every corpus case, the selected declaration
  set and loaded capsule set from the environment view equal the per-root
  preparation's (run once over the corpus as an experiment; pin 30 cases as a
  test). (b) Isolation: two concurrent consumers with different substitutions
  see their own overlays. (c) Key sensitivity: a changed bundle byte, cohort or
  target misses. (d) A cancelled preparation is not reused.
- **ACCEPTANCE.** As narrowed by plan §10.3: full byte parity; corpus
  test-seconds fall ≥800 (parent vs task commit, §10.1).
- **KILL.** If a consumer's result depends on mutation of the shared catalog that
  cannot be moved to the overlay without changing results, stop with the case.
- **DEPENDS / TIER / SURFACES.** Sprint 1 / C / imports and projection trust.

### T2.2 Lazy projection signer

- **WHERE.** `src/Buk.Compiler/CompilationHost.fs` ~62-63: a module-level
  `ProjectionAuthority.createEphemeral()` generates an RSA-2048 key at startup in
  every process (100–200 ms), including commands that sign nothing.
- **WHAT.** Create the signer on first use (a function returning the process's one
  signer, created under a lock the first time a bundle is produced or resealed).
  CC1a is not adopted: store hits are still resealed and admitted exactly as today.
- **WHY.** Startup cost of every non-producing command; after XR1, of a no-op.
- **INVARIANTS.** One signer per process; identical bundles and admissions.
- **TESTS.** A no-op build creates no signer (counter); a producing build creates one.
- **ACCEPTANCE.** CLI bsum unchanged ≤0.60 s together with T2.5.
- **KILL.** none.
- **DEPENDS / TIER / SURFACES.** Sprint 1 / C / projection trust.

### T2.3 Early cutoff: dependents keyed by their dependencies' interface vector

- **WHERE.** `src/Buk.Compiler/LibraryCompilationMemo.fs` ~196-197 and
  `LibraryCacheKey.fs`: a library key contains its dependencies' *input* keys;
  the executable key binds complete admitted dependency contents.
- **WHAT.** A dependent's library key and the root's executable-compile key bind,
  per direct dependency, the dependency's produced **interface vector**: a
  record of channel hashes `{ PublicContract; Implementation; Companion; Tooling; Codegen }`.
  Version 1 fills `PublicContract` with `PublicContractHash`, `Implementation`
  with the hash of the produced bundle bytes excluding the manifest's authority
  and signature rows (covers capsules and inline bodies), and the other channels
  with the hashes of their sections; consumers that read none of a channel still
  bind it in v1. The link (and Sprint 2's completed-link receipt) binds every
  object's identity, so a dependency's new object always relinks.
- **WHY.** A private body edit in Std.Kernel rebuilds bsum in 9.94 s, a cold
  build, because every dependent's key changes with Kernel's inputs. With the
  vector, Kernel recompiles; dependents and the root object hit; the executable
  relinks.
- **INVARIANTS.** CC1 purity: a compile is a pure function of the exact bytes it
  reads, so equal bundle bytes give equal outputs; executable bytes after a
  cutoff equal a clean build's.
- **TESTS.** Kernel private edit → Kernel recompiled, other packages hit, root
  object hit, executable equals a clean build; Kernel public edit → dependents
  recompile; a generic capsule body edit → consumers of that capsule recompile.
- **ACCEPTANCE.** `scale` `std` workload: Kernel private edit → bsum ≤4.0 s CLI,
  ≤3.0 s host (Sprint 2 host).
- **KILL.** If any consumer's output differs between cutoff and clean build, stop.
- **DEPENDS / TIER / SURFACES.** Sprint 1 / C / cache keys.

### T2.4 Prepared Std

- **WHERE.** `tools/buk.ps1` `grants`; `LibraryCompilationMemo` store publication;
  the library key's root-scoped fields (`compiler/incremental-compilation.md`
  "In-process library reuse": RawFfi, trusted and canonical-Std grant scopes,
  request limits).
- **WHAT.** Price first: build bsum, then Rift, then Weave on one store and count
  Std store hits on the second and third builds. If Std packages miss only
  because of root-scoped key fields their compile does not read, narrow the Std
  library key to the fields it reads (CC1 purity), and make `grants` also publish
  every Std package for the host target and the `baseline` profile. Report "first
  build of a new application with prepared Std" separately from an empty store.
- **WHY.** 8.1 s of bsum's 10.2 s cold build is Std construction.
- **INVARIANTS.** Grants and authority checks of the consuming root stay fresh.
- **TESTS.** Rift built after bsum hits every shared Std package; a root with a
  different grant scope that Std compiles do read misses.
- **ACCEPTANCE.** First build of bsum with prepared Std ≤2.6 s CLI, ≤1.3 s host.
- **KILL.** If the Std key's root-scoped fields are read by Std compiles, stop and
  report which; prepared Std then applies only to roots with equal scopes.
- **DEPENDS / TIER / SURFACES.** T2.3 / C / cache keys, authority.

### T2.5 Completed-link receipt: a true no-op (XR1)

- **WHERE.** `src/Buk.Compiler/NativeBuild.fs` ~226-364 (every build stages,
  copies, plans, verifies and runs the linker); `LinkPlan.fs` ~161-220.
- **WHAT.** A store role `link`: key = executable key, ordered object identities,
  canonical link arguments (object content hashes in place of staging paths),
  leased linker and library identities (T1.12), native inputs and payload
  identities, output path; value = produced executable SHA-256 and payload
  hashes. On a hit, hash the existing executable and payloads; if equal, skip
  staging, copies and the link and return; otherwise run the ordinary route.
  Dependency admission and authority brackets run before the receipt check,
  exactly as today; the executable key is computed from the admitted images.
- **WHY.** Link verify + link + plan ≈180 ms, staging and copies, re-admission:
  most of the 0.85 s no-op.
- **INVARIANTS.** A missing, corrupt or modified executable or payload is rebuilt;
  any changed input misses.
- **TESTS.** Delete the executable → relinked; flip a byte → relinked; replace
  the linker (T1.12 lease) → miss; unchanged → no linker process (counter);
  revoked grant → the unchanged build fails; substituted dependency bundle in the
  store → different key, old executable never served.
- **ACCEPTANCE.** CLI bsum unchanged ≤0.60 s (with T2.2).
- **KILL.** none expected.
- **DEPENDS / TIER / SURFACES.** XR1, T1.12 / C / native build, receipts.

### T2.6 Store hygiene

- **WHERE.** `LibraryArtifactStore.fs` ~559-578 (eviction scans the store
  directory twice per publish; the owner's real store holds 107,576 entries,
  2.3 GB).
- **WHAT.** Keep a size and LRU index file (authenticated like entries) updated
  at publish and read at eviction; rebuild it only when missing or invalid.
  Investigate key churn (many equal-size entries) and record the cause; fix it
  if a key field varies without affecting output.
- **WHY.** Every publishing build pays a full directory enumeration.
- **INVARIANTS.** Eviction policy and bounds unchanged.
- **TESTS.** Eviction with index; corrupted index rebuilt; concurrent publishers.
- **ACCEPTANCE.** Publish cost independent of store size (10k-entry store test).
- **KILL.** none.
- **DEPENDS / TIER / SURFACES.** none / B / store.

### T2.7 The compile host and its client (HOST1)

- **WHERE.** `src/Buk.Compiler/Program.fs` (entry, command thread ~449-482),
  `NativeBuild.fs` ~381-391 (`CancellationToken.None`), ambient reads:
  `CompilationHost.fs` ~153 (cwd and PATH for the linker),
  `LibraryCompilationMemo.fs` ~190-194, ~287-288 (`BUK_LLVM_VERIFY_EACH`),
  store configuration (`BUK_CACHE_DIR`, `BUK_CACHE_MAX_BYTES`), memo creation
  (`BUK_LIBRARY_CACHE_ENTRIES`), console output.
- **WHAT.**
  1. **Request inputs.** Every ambient read above becomes a field of a
     `BuildRequest` (argv, cwd, the `BUK_*` and `PATH` values, stdout/stderr
     sinks, cancellation token) passed from the entry point; nothing below the
     entry reads the environment or console directly.
  2. **Host.** `bukc host` (same executable) serves `BuildRequest`s over a named
     pipe `buk-<user SID>-<image identity>` created with `PipeOptions.CurrentUserOnly`;
     one request at a time per workspace, requests for different workspaces
     queued; each request runs the same driver functions as the CLI on a
     `CommandStackBytes` thread; a client disconnect cancels the request. The
     host keeps `LibraryCompilationMemo.shared`, the import environments, CC1a
     receipts, the toolchain leases and the bounded executable memo. Idle exit
     after 10 minutes; a managed-heap ceiling (default 4 GB) triggers a graceful
     restart after the current request.
  3. **Client.** A separate NativeAOT project `Buk.Client` (no reference to any
     `Buk.*` assembly; new project in the solution and the architecture ledger)
     installed as `bukc.exe` beside the compiler image (the compiler executable
     becomes `bukc-host.exe`). It forwards argv, cwd, the environment subset and
     stdio; it starts the host when the pipe is absent; if the host cannot be
     reached within 2 s, or `BUK_HOST=0`, it runs `bukc-host.exe` as an
     ordinary one-shot process with the same arguments (the in-process route).
     Exit codes and output are passed through byte for byte.
  4. **Harness.** `scale -Host` measures through the client with a warmed host
     (one discarded warm-up build per scenario); tests keep using the in-process
     route.
- **WHY.** JIT 0.5–0.75 s, process start, load, authority parsing, admission and
  import preparation are paid on every CLI build (≈2.4 s of the 3.78 s bsum
  edit; ≈0.8 s of the no-op).
- **INVARIANTS.** One route (I9 in the R5 report): host and one-shot runs execute
  the same functions with the same request inputs and produce identical outputs,
  diagnostics and exit codes; authority read fresh per request; failures,
  cancellations and capacity outcomes never retained.
- **TESTS.** Host vs one-shot parity over bsum, Rift, Weave and 20 corpus cases;
  cancellation by client kill then retry; host crash mid-request → client falls
  back; two workspaces; grant revocation between requests; environment change
  (`PATH` with a different linker) between requests → different lease;
  memory-ceiling restart.
- **ACCEPTANCE.** Host: bsum unchanged ≤60 ms, bsum private edit ≤1.3 s,
  50k private edit ≤45 s.
- **KILL.** If the NativeAOT client cannot be built in the pinned SDK without new
  package sources, ship the host with the same executable as client (a smaller
  gain: .NET start ~50–90 ms) and report.
- **CARRIED (PERF-REDUNDANT-001, decision HS5).** Since HS5 the compiler image
  embeds no commit stamp and no SourceLink, so grant identity and physical image
  identity are functions of the compiler sources *and the checkout path*: the
  PDB CodeView path inside each assembly differs per worktree, so two checkouts
  of the same commit produce different images (measured by MEAS, coordinator
  rulings R23''). The pipe name `buk-<user SID>-<image identity>` and every
  store key that includes the image identity inherit that path dependence.
  Decide here, before keys depend on it, whether builds are path-independent
  (`PathMap` / deterministic source paths) so that HOST1 and ECUT1 keys depend
  on sources only; record the decision in the decision log.
- **DEPENDS / TIER / SURFACES.** HOST1, T2.1 / C / process model, harness.

### T2.8 Host GC policy (SGC1)

- **WHERE.** The host's runtimeconfig (`Buk.Compiler.fsproj` properties).
- **WHAT.** The host runs `ServerGarbageCollector=true` with DATAS (the .NET 10
  default for server GC); price the CLI (one-shot) with server GC on bsum
  cold/edit/no-op and the 50k edit; adopt for the one-shot route only if no bsum
  scenario regresses by more than 2% and peak memory stays under 1.5× workstation.
- **WHY.** 50k edit 61.7–68.9 s → 54.5 s with server GC (baseline measurement).
- **INVARIANTS.** Output bytes unaffected.
- **TESTS.** none beyond parity (GC policy cannot change semantics).
- **ACCEPTANCE.** Host 50k private edit ≤45 s (with T2.7).
- **KILL.** If host memory exceeds the ceiling on the 50k program, use workstation GC.
- **DEPENDS / TIER / SURFACES.** SGC1, T2.7 / B / host.

### T2.9 Measurement through the host

- **WHERE.** `tools/compile-scale.ps1`.
- **WHAT.** The `-Host` switch (T2.7 item 4) and the protocol's M3 rows.
- **WHY.** Gates from Sprint 2 on are host medians.
- **INVARIANTS.** Runtime oracles stay outside the timer.
- **TESTS.** Harness self-test.
- **ACCEPTANCE.** M3 runs.
- **KILL.** none.
- **DEPENDS / TIER / SURFACES.** T2.7 / C (tools) / harness.

## Out of scope

Verification policy, identity changes, body-level reuse, parallelism.

## Acceptance (sprint gate)

1. Host: bsum unchanged ≤60 ms; bsum private edit ≤1.3 s; 50k private edit ≤45 s;
   Kernel private edit → bsum ≤3.0 s.
2. CLI one-shot: bsum unchanged ≤0.60 s; bsum private edit ≤2.9 s; first build
   with prepared Std ≤2.9 s; Kernel private edit → bsum ≤4.0 s.
3. S3 ≤22 min; mirWork unchanged or lower than Sprint 1's.
4. Parity: host = one-shot = clean build outputs and diagnostics.

## Review surfaces

1. Cache keys, early cutoff and the no-op receipt (T2.1–T2.6).
2. Process model and request inputs (T2.7–T2.9).
3. Tests and evidence: hostile-record and parity coverage.

## Greenfield

Deleted: the per-compile recomputation of per-bundle import facts, the eager
signer, the eviction scan, every mid-build ambient read, relinking of unchanged
outputs.
The one-shot route is the host's driver called in process, not a second route.

## Exit and stop conditions

As in Sprint 1. The host milestone may land after M2 if M1–M2 meet their part of
the gate.
