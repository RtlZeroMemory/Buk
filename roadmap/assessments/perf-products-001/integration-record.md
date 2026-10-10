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
