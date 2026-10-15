# PERF-PRODUCTS-001 integration record

Integration branch `slice/perf-products-001` (worktree `perf-products-001`),
base `origin/main` `9a180efa`, for Sprint 2 of the
[compiler performance plan](../../compiler-performance-plan.md)
([spec](../../slices/PERF-PRODUCTS-001.md)). Members are merged `--no-ff` in the
order the coordinator orders, each at its CLEARED head, per
[orchestration](../../../development/orchestration.md) §2 phase 3. This record
holds every merge, conflict decision and post-merge selection; member evidence
lives in the [member matrices](members/).

## 0. Pre-merge record work

- `b85aee3e`: Sprint 1's README gate rows from the GT1 quiet-machine
  measurement (ruling R2), the `NativeOutputParityTests` header rewording and
  the carried ADV-2 test-affinity rules (`Category=PerfParity` on the five
  parity classes; the `src/Buk.Mir/`, `src/Buk.Semantics/` and
  `src/Buk.Codegen/` rules select it; `tests/fixtures/perf-parity/` maps to
  it). Base build and grants passed; `Category=PerfParity` 133/133 passed
  (TRX `.buk/test-results/544aee05b9a34245a3e4a628457f4279`).

## Merges

| # | Member | Member head (CLEARED tree) | Merge commit | Conflicts | Post-merge selections |
| --- | --- | --- | --- | --- | --- |
| 1 | LINK (T2.2, T2.5, T2.6) | `b2a5e0f6` (tree `9af27e9d`) | `5dcfe0b3` | none textual (`test-affinity.json`, `NativeOutputParityTests.fs` auto-merged) | 420/420, see [LINK merge](#1-link) |
| 2 | IMPORTS (T2.1 narrowed) | `72ed5579` (tree `cffb2c65`) | `2cd03f05` | `status/compiler-architecture.json` (union); `LibraryCompilationMemo.fs`, `NativeBuild.fs`, `PackageCompilation.fs`, `SourceFreeCompilation.fs`, `Buk.Tests.fsproj`, `CapsuleDispatchTests.fs`, `test-affinity.json` auto-merged | 662/663 (one racy LINK test), see [IMPORTS merge](#2-imports) |
| 3 | KEYS (T2.3, T2.4, R43) | `52fce9c5` (tree `b1d12654`) | `ba9d9155` | `LibraryCompilationMemo.fs`, `ProjectionBundle.fs`, `incremental-compilation.md`, `test-affinity.json`, `Buk.Tests.fsproj`; interaction fixes `a5be780c` (R48), `79749fe7` | 838/838 after the interaction fixes; corpus 4,745/4,745, see [KEYS merge](#3-keys) |
| 4 | HOST (T2.7(a), T2.7(b)) | `3f313da5` (tree `8aeb6be2`) | `f7e793ce` | `LibraryCompilationMemo.fs`, `NativeBuild.fs`, `PackageCompilation.fs`, `Program.fs`, `ImportAdmissionTests.fs`, `incremental-compilation.md`, `compiler-architecture.json`; request routing of the other members' code in the merge; interaction fix `55043cde` | 1,326/1,326; corpus 4,746/4,746, see [HOST merge](#4-host) |
| 5 | CLIENT (T2.7(c)(d), T2.8, T2.9, HS6) | `33923e6a` (tree `a3e67442`) | `773a8a28` | `test-affinity.json` (union), `tools/buk.ps1` (scale help) | 1,411/1,411, see [CLIENT merge](#5-client) |

## 1. LINK

- Merge `5dcfe0b3` = `b85aee3e` + `b2a5e0f6` (tree `9054a6db`); no textual
  conflict. The merge tree differs from LINK's cleared tree only by `b85aee3e`
  (`git diff b2a5e0f6 5dcfe0b3`: five files, the pre-merge record work).
- Auto-merged shared files: `development/test-affinity.json` (LINK's
  `LinkReceiptTests` → `Category=LinkReceipt` and `ArtifactStoreIndexTests` →
  `Category=StoreIndex` beside the PerfParity rules),
  `tests/Buk.Tests/NativeOutputParityTests.fs` (T2.2's
  `CompilationHost.projectionTrust ()` beside the header rewording). Decision
  log: row LK1b added (LINK's own row).
- Ambient reads in LINK's code: the linker start (`NativeBuild.linkerStart`)
  inherits `ProcessStartInfo.Environment` from the process, and the link
  receipt key hashes that start's environment (R16). No request exists before
  HOST merges; carried to the HOST merge: the linker start's environment comes
  from the request's environment (LK1b's `LINK`/`_LINK_` removal applies to it),
  so the receipt key hashes the environment actually passed.
- Build on the merge: full Release rebuild 99.9 s, 0 warnings; `grants` passed
  (one pass, numeric policy compliant, 0 violations).
- Selection (LINK's READY list plus the pre-merge PerfParity category):
  `Category=LinkReceipt|Category=StoreIndex|Category=LibraryCache|Category=PerfParity|FullyQualifiedName~LibraryCompilationMemoTests|~ToolchainFileLeaseTests|~NativeOutputParityTests|~NativeAdmissionTests|~ProjectionHostileTests|~CompilerCliTests`:
  420/420 passed (TRX `.buk/test-results/b22a3041864d4d6ea79ff39070deca07`).

## 2. IMPORTS

- Merge `2cd03f05` = `ea3bfe3d` + `72ed5579` (tree `9286008d`).
- Conflict: `status/compiler-architecture.json`, the `LibraryCompilationMemo`
  `stateLifetime` text. Resolution: LINK's text (lazy signer, package-v4 store
  with its index, completed-link receipt) with IMPORTS' import-facts and
  selection-index sentences inserted after the wire-closure sentences.
- Auto-merged at their owners: `LibraryCompilationMemo.fs` (IMPORTS' extraction
  of the gate into `SingleFlightLru` with the products, import-facts and
  selection-index tables; LINK's `linkStore` arm kept), `NativeBuild.fs` and
  `PackageCompilation.fs` (`importReuse` replaces `wireMemo` at the inspection
  and dependency call sites; LINK's signer demands and link region unchanged),
  `SourceFreeCompilation.fs`, `Buk.Tests.fsproj` (`ImportFactsTests.fs`),
  `CapsuleDispatchTests.fs`, `test-affinity.json` (`ImportFactsTests` rule).
  No new ambient read in IMPORTS' code.
- Build on the merge: full Release rebuild 92.4 s; `grants` passed (one pass).
- Selection (IMPORTS' list plus LINK's, since the merge touched LINK's files):
  `Category=ImportFacts|~ImportAdmissionTests|~Projection|~LibraryCompilationMemoTests|~LibraryArtifactCacheTests|~NativeOutputParityTests|~InterfaceRequestTests|~CapsuleDispatchTests|Category=LinkReceipt|Category=StoreIndex|Category=LibraryCache|Category=PerfParity|~ToolchainFileLeaseTests|~NativeAdmissionTests|~CompilerCliTests`:
  662/663 (TRX `.buk/test-results/6ca0240b61cb465b822caba16d734b88`). The
  failure is `ArtifactStoreIndexTests` "publishing and hitting with a valid
  index enumerate no store directory" (expected 33 scans, actual 34): the test
  compares the process-wide `LibraryArtifactStore.directoryScans ()` counter
  across 50 publications while other in-process store tests run in parallel,
  so a concurrent test's enumeration of its own store counts. Rerun alone,
  `Category=StoreIndex` 8/8 passed. A test race in LINK's counter, not an
  IMPORTS interaction; routed to the coordinator (recommended fix: count scans
  per store directory). Fixed after the KEYS merge under ruling R48
  (`a5be780c`, see [KEYS merge](#3-keys)).

## 3. KEYS

- Merge `ba9d9155` = `c7ad697b` + `52fce9c5` (tree `d951f5ec`).
- Conflicts, resolved at their owners:
  - `src/Buk.Compiler/LibraryCompilationMemo.fs`: KEYS' `ClosureMember` type
    and v4 `executableKey root work authorities closure codegenIdentity` sit
    over IMPORTS' `SingleFlightLru` tables (KEYS' copy of the old `Slot` gate
    type is dropped: IMPORTS deleted it); LINK's `linkStore` is kept before
    `executableKey`. KEYS' `retain` (receipt copied once, lazy `Interface`
    vector) now also passes LINK's `LinkCompletion` receipt through and gives it
    no interface vector (`Malformed "link receipt"`, like an executable
    receipt). NativeBuild's link region keeps capturing KEYS' key from
    `physical` (R18; auto-merged).
  - `src/Buk.Semantics/Projection/ProjectionBundle.fs`: `AdmittedBundle` keeps
    both KEYS' `Vector: Lazy<InterfaceVector>` and IMPORTS'
    `Identity: ContentHash option`; the verified-outside-admit constructor sets
    both. `.fsi` auto-merged.
  - `compiler/incremental-compilation.md`: KEYS' prepared-Std paragraph, with
    the store named `package-v4` (LINK's version, R39).
  - `development/test-affinity.json`, `tests/Buk.Tests/Buk.Tests.fsproj`: union
    (LINK's `LinkReceiptTests`/`ArtifactStoreIndexTests`, KEYS'
    `EarlyCutoffTests`/`PreparedStdTests`).
  - Decision log: KEYS' ECUT1 amendment auto-merged beside LINK's LK1b row.
- Carried to the HOST merge: KEYS' `bukc prepare` command line, dispatch and
  `Service` entry (R13) are in HOST's files (`CommandLine.fs`, `Program.fs`,
  `Service.fs`); HOST routes them through the request. No new ambient read in
  KEYS' code.
- Interaction defects found only on the combined tree:
  - R48 (`a5be780c`): `LibraryArtifactStore.directoryScans` was a process-wide
    counter; `ArtifactStoreIndexTests` asserted it unchanged across 50
    publications while parallel in-process store tests enumerated their own
    stores (IMPORTS+LINK selection: expected 33, actual 34). Scans are now
    counted per full store directory (a `ConcurrentDictionary`, ordinal
    ignore-case on Windows), `directoryScans` takes the directory, and the
    three test sites pass their own store directory.
  - KEYS × LINK (`79749fe7`): `PreparedStdTests` counted prepared entries under
    `cache/package-v3`; LINK's index moved the store to `package-v4`, so the
    test read an absent directory (expected 2 entries, actual 0; its earlier
    `Assert.Empty` was vacuous for the same reason). The fixture now asks
    `LibraryArtifactStore.entriesDirectory`.
- Build on the merge: full Release rebuild 104.4 s; `grants` passed (one pass)
  and now runs `prepare`: 20 lib packages prepared into the store in 12.8 s.
- Selection (KEYS' list plus IMPORTS' and LINK's):
  `Category=EarlyCutoff|Category=PreparedStd|Category=LinkReceipt|Category=ImportFacts|Category=PerfParity|Category=StoreIndex|Category=LibraryCache|~LibraryCompilationMemoTests|~LibraryArtifactCacheTests|~ImportAdmissionTests|~NativeOutputParityTests|~ArgumentAuthorityTests|~InterfaceRequestTests|~CompilerCliTests|~SemanticExplanationTests|~ModulePackageTests|~Projection|~CapsuleDispatchTests|~ToolchainFileLeaseTests|~NativeAdmissionTests`:
  first run 837/838 at `a5be780c` (TRX
  `.buk/test-results/5ebb09cfbb33414b9754d455f76bb474`; the one failure was
  the KEYS × LINK defect above, the R48 test passed), then 838/838 at
  `79749fe7` (TRX `.buk/test-results/5e164e4bc1a74ce0bebc914acc25e29c`).
- `harness-test`: architecture, architecture-self-test (46 rejection cases)
  and harness-self-test passed.
- Corpus once on the combined tree at `79749fe7` (KEYS' keys apply to every
  case): `Category=Corpus` 4,745/4,745 passed (TRX
  `.buk/test-results/c7a7d375e8424f78b8bd54d0502d2089`). A first run passed
  4,745/4,745 too but issued no evidence, because this record was edited
  during it.

## 4. HOST

- Merge `f7e793ce` = `70248d7c` + `3f313da5` (tree `763648ee`). HOST makes
  every request input explicit (R26); the merge routes the other members' new
  code through the request.
- Conflicts and request routing, at their owners:
  - `src/Buk.Compiler/NativeBuild.fs`: LINK's link region (receipt route,
    per-output lock, `link` closure) is kept, plus HOST's two additions there:
    the R46 lease retention of toolchain and SDK records (now at the head of
    the plan bind, before the receipt check) and the render lock of the text
    lazies (now in `result ()`). The linker runs as `linkerRequest
    work.Request`, which is the request's environment without `LINK` and
    `_LINK_` (LK1b). `linkerStart` builds the start from exactly that
    request's environment, `ChildProcess.run` gives the linker the same block,
    and the receipt key hashes `linkerStart` of the same request (R16).
    Before this, `linkerStart` removed the variables from an inherited process
    environment, and `ChildProcess.run` would have put them back. KEYS'
    `prepareWithOptimization` becomes `prepareFor request`, with the
    request's temporary directory and `compilationWork session.Request`; its
    `ofProcess` form is not kept (no caller).
  - `src/Buk.Compiler/LibraryCompilationMemo.fs`: IMPORTS' `SingleFlightLru`
    tables sit beside HOST's per-request store map (`Stores`, one enabled store
    per configuration key, R49/R51). HOST's `configure` returns LINK's
    `open'` store (package-v4 with index and locks), so the store has one
    owner. `importReuse memo request` reads diagnostic verification from the
    request; LINK's `linkStore` reads it from `work.Request`. KEYS'
    `BUK_LLVM_VERIFY_EACH` key fields already read the request.
  - `src/Buk.Compiler/PackageCompilation.fs`: `importReuse` with
    `work.Request` / `request`, and IMPORTS' cancellation from
    `request.Cancellation`.
  - `src/Buk.Compiler/Program.fs`, `Service.fs`: `bukc prepare` (KEYS, R13)
    dispatches `Service.prepareFor request (profileOr ())` per manifest. Its
    manifest positionals are path arguments that `CommandLine.resolvePaths`
    resolves against the request directory.
  - `compiler/incremental-compilation.md`: LINK's store and index text and
    KEYS' closure-key text, with HOST's per-request store selection
    (command-line requests, one-shot or hosted).
  - `status/compiler-architecture.json`: the `LibraryCompilationMemo`
    `stateLifetime` text combines all four members: request routing, the
    per-request store, the linker without `LINK`/`_LINK_`, CompilationHost's
    per-link observation and the compile host's lifetime.
  - `tests/Buk.Tests/ImportAdmissionTests.fs`, `ImportFactsTests.fs`:
    `importReuse memo (BuildRequest.ofProcess ())`.
  - Test migrations to the request-taking APIs: `EarlyCutoffTests` and
    `LinkReceiptTests` select their private store through a `UserStore`
    request (`attachStore` is gone). `LinkReceiptTests` also uses
    `linkerRequest`/`findLinker` with a request. `LibraryArtifactCacheTests`
    and `ImportFactsTests` open their sessions with a request.
- Interaction fix `55043cde`, found only on the combined tree: HOST's
  architecture test (`RequestInputTests` "only BuildRequest reads the process
  environment, directory, console or temporary path") rejected three
  single-argument `Path.GetFullPath` calls in `LibraryArtifactStore`. These
  were R48's per-store scan counter and LINK's per-output lock (R39). Both
  paths are always fully qualified, so they use `AbsolutePath.normalize`.
  `CompileHostTests` "cache clean through the host clears the store" seeded
  `package-v3`, which LINK had moved to `package-v4`; it now asks
  `entriesDirectory`.
- Build on the merge: full Release rebuild 90.7 s. `grants` passed (one pass;
  prepare: 20 lib packages in 13.6 s), and `harness-test` passed
  (architecture, 46 rejection cases, harness-self-test).
- Selection, covering all four merged members:
  `Category=RequestInputs|Category=CompileHost|Category=PerfParity|Category=LinkReceipt|Category=StoreIndex|Category=LibraryCache|Category=ImportFacts|Category=EarlyCutoff|Category=PreparedStd|~CompilerCliTests|~LibraryCompilationMemo|~LibraryArtifactCache|~ToolchainFileLease|~Package|~Backend|~NumericPolicy|~Ffi|~NativeOutputParityTests|~NativeAdmissionTests|~Projection|~ImportAdmissionTests|~InterfaceRequestTests|~CapsuleDispatchTests|~ArgumentAuthorityTests|~SemanticExplanationTests`.
  The first run at `f7e793ce` passed 1,324/1,326 (TRX
  `.buk/test-results/a942a8a36fb44bf18b721d4259444550`); its two failures
  were the defects above. The run at `55043cde` passed 1,326/1,326 (TRX
  `.buk/test-results/702c66324dcf4dc18763186a973d14cc`).
- `LibraryArtifactCacheTests` "a retained executable demands one captured
  inspection after its files change", run 3× at `55043cde`: 1/1 each.
- Corpus at `55043cde`: `Category=Corpus` 4,746/4,746 passed (TRX
  `.buk/test-results/f710f8d7057e4b9da88ae81de2d0cbb0`).

## 5. CLIENT

- Merge `773a8a28` = `0ab49898` + `33923e6a` (tree `6c81ac45`).
- Conflicts:
  - `development/test-affinity.json`: union of HOST's `RequestInputTests` →
    `Category=RequestInputs` and `CompileHostTests` → `Category=CompileHost`
    rules with CLIENT's `CompilerClientTests` → `Slice=client` rule.
  - `tools/buk.ps1`: the `scale` help line takes CLIENT's route text
    (one-shot client with `BUK_HOST=0`, `-ViaHost`) and keeps KEYS'
    prepared-Std wording.
- Auto-merged at their owners: `tools/compile-scale.ps1` (KEYS' prepared
  scenario, `Publish-PreparedStd`, calls the image client through CLIENT's
  one-shot route, which the run's `BUK_HOST=0` covers; LINK's
  `Remove-ExecutableEntries` already lists `package-v4`), `tools/buk.ps1`
  (`grants` runs `prepare` through `Invoke-BukCompiler` on the renamed image),
  `Buk.Compiler.fsproj` (`AssemblyName` `bukc-host` beside HOST's
  `Compile` lines), decision log (HS6 and SGC1 rows beside LK1b and ECUT1),
  `TestHelpers.compilerPath` (`bukc-host`). No textual or semantic conflict
  in the compiler: the client references no Buk assembly.
- Build on the merge: full Release rebuild 84.8 s; `build -UserCompiler`
  published the NativeAOT client (5.3 s) and the R2R image (11 assemblies,
  8.7 s). `grants` passed (one pass; prepare: 20 lib packages in 11.4 s).
  `harness-test` passed, and `harness-test -WithCompiler` passed (scale
  workloads: the generated 1k program builds and exits 42).
- Selection: `Slice=client`, every class that spawns the image
  (`CompilerCliTests`, `NativeExecutionTests`, `CapsuleDispatchTests`,
  `OptimizationTests`, `BorrowMatrixToolTests`, `CompileHost`, `LinkReceipt`,
  `PreparedStd`, `LibraryArtifactCache`, `NumericPolicy`) and the HOST, LINK,
  KEYS and IMPORTS selections of the HOST merge: 1,411/1,411 passed (TRX
  `.buk/test-results/b36cfde71035435ab8e06ed438944ceb`).

## 6. Combined-tree items (ruling R52)

| Item | Commit | Evidence |
| --- | --- | --- |
| Client↔host end to end: the same pipe name for the real image; bsum, `run/basic-exit.buk`, `run/callable-helper-dispatch.buk` and `fail/borrow-structure-array-overlap.buk` through a real host equal `BUK_HOST=0` (stdout, stderr, exit, outputs; the host's processor time rises on every served build); the client falls back when the host is killed mid-request | `d420a084` (`ClientHostEndToEndTests`, `Slice=client`, `Category=ClientHost`) | `Category=ClientHost` 4/4 (TRX `4524edd2`); no `bukc-host` process left afterwards |
| R36: every test-spawned compiler uses the test run's private `BUK_CACHE_DIR`/`BUK_CACHE_KEY_DIR` (set by `Helpers.compilerPath`, removed at process exit); a test asserts that a spawned compiler publishes into it | `d420a084` | same TRX |
| Final selection: the CLIENT merge's selection plus `Category=ClientHost` | `d420a084` | 1,415/1,415 (TRX `6c7a6d5f`) |
| mirWork | `d420a084` | 6,983,797, distinct 1,217,271, compliant, 0 violations (`.buk/perf/np-int.json`) |
| Parity goldens (R7) | — | every `t1-*` and `t2-1` golden passes unchanged in the selections above; none re-captured |
| Records | this commit | sprint README, coordinator decisions (the coordinator's draft), spec status, PERF-VERIFY-001 T3.13–T3.15, PERF-IDENTITY-001 T4.10, stub [LINK-RECEIPT-LINUX-001](../../slices/LINK-RECEIPT-LINUX-001.md), roadmap and CONTEXT; the status ledgers need no change (`compiler-architecture.json` carries every member's files) |
| Skipped under R52 | — | the Linux lane (carried: PERF-VERIFY-001 T3.15), the timed `-ViaHost` rows and the 50k host-memory check (post-landing gate); the `-ViaHost` smoke run joined `harness-test -WithCompiler` in §7 (R56) |

## 7. Final-round fix batch (rulings R53–R56)

The final adversarial round (three reviewers, Tier C) and the authorized full
pre-check (9,431/9,432, TRX `1f821b02`) found the findings below; the second
integration writer fixed them on this branch.

| Ruling, finding | Fix | Commit | Regression |
| --- | --- | --- | --- |
| R54 (pre-check) | `LinkPlan` records closedness (`Closed`) where the msvc builder builds the canonical `/nodefaultlib` head; `closed` reads it; verification refuses a mismatch. Semantics, Mir, Codegen and Backend.Llvm affinity rules select `Slice=architecture`. | `39440db6` | `LinkReceiptTests` "the plan builder records closedness with its canonical head"; `CompilerPrimitiveInventoryTests` deny-by-default passes |
| R53 F1 (FINAL-KEYS, P1) | The linker runs the verified plan relocated (`LinkPlan.relocate`) to build-private objects and a build-private executable, copied into place write-if-changed; the receipt holds the staged executable's SHA-256 and the leased payload source identities. Precondition held: the linked bytes are path-independent (every PerfParity executable golden, captured from direct links, passes). | `8627d02a` | `LinkReceiptTests` "a foreign writer of the output between link and publication never matches the receipt" |
| R53 F2 (P2) | An in-memory hit publishes to the request's enabled store when it lacks the entry. | `8627d02a` | `CompileHostTests` "each request's store receives what the host serves from memory" (two stores, `prepare` through the host) |
| R55 F1 (FINAL-HOST, P2) | OS-rule process snapshot; repeated names run one-shot in the client; R30 amended: refusals end without an exit frame. | `52da91ae`, `f50e16fd` | `RequestInputTests` snapshot order; `CompilerClientTests` repeated names; `ClientHostEndToEndTests` `Path`+`PATH` block equals `BUK_HOST=0`; `CompileHostTests` refusals |
| R55 F2 (P2) | `ChildProcess.run` waits cancellably and kills the child's tree; the measure route ends cancelled. | `52da91ae` | `CompileHostTests` "a cancelled request ends its running child and frees the host" |
| R55 F3–F5 (P3) | Empty closed stdin for every child; Windows kill-on-close job for the one-shot child (Linux unbound, documented); client-route CPU and peak null with a client-only basis, like-basis speedups. | `52da91ae`, `f50e16fd` | `RequestInputTests` empty stdin; `ClientHostEndToEndTests` killing a one-shot client; compile-scale self-test |
| R56 F1, F2 (FINAL-EVIDENCE, P1) | Client route record (`BUK_CLIENT_ROUTE_FILE`); control variables stripped from the request and the one-shot child; the end-to-end test and `scale -ViaHost` require the host route. The first real `-ViaHost` run also needed: an empty serving-host list under StrictMode, and host-route cache splits that count memory hits and R53 publications. | `f50e16fd` | `ClientHostEndToEndTests`; `CompilerClientTests` route record; real 1k `-ViaHost` smoke in `harness-test -WithCompiler` |
| R56 F3–F6 (P2, P3) | README T2.7(d)/T2.9 and T2.8 implemented-unverified; compile-host files select `Slice=client`; decision-log GT2; SGC1 evidence note; R46 row and R53–R56 rows in the coordinator decisions; sprint-qualified ruling references in touched code; HS6 scope in `Directory.Build.props`; superseded CLIENT note. | `f50e16fd`, records commit | `truth`, `check` |

Evidence on the fixed tree (Release build, `build -UserCompiler`, `grants`):

- Focused selection `Category=LinkReceipt|StoreIndex|LibraryCache|EarlyCutoff|PreparedStd|ImportFacts|RequestInputs|CompileHost|PerfParity`, `Slice=client` and `CompilerPrimitiveInventoryTests`: 323/323 (TRX `63d28c5e`).
- `Category=ClientHost` five times green: 6/6 each (the run above and TRX `c4809198`, `68476d18`, `baff8848`, `b014077a`).
- Corpus: 4,746/4,746 (TRX `e4b666e8`).
- mirWork 6,983,797, distinct 1,217,271, compliant, 0 violations (`.buk/perf/np-int-g2.json`).
- `harness-test` and `harness-test -WithCompiler` passed (the latter with the real 1k `-ViaHost` smoke run: every measured sample's route record names the host).
