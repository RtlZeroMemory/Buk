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
  per store directory).
