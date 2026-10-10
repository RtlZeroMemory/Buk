# PERF-REDUNDANT-001 integration record

Integration branch `slice/perf-redundant-001` (worktree
`perf-redundant-001`), base `origin/main` `5ee3fece`, for Sprint 1 of the
[compiler performance plan](../../compiler-performance-plan.md)
([spec](../../slices/PERF-REDUNDANT-001.md)). Members are merged `--no-ff` in the
order the coordinator orders, each at its CLEARED head, per
[orchestration](../../../development/orchestration.md) §2 phase 3. This record
holds every merge, conflict decision and post-merge selection; member evidence
lives in the [member matrices](members/).

## Merges

| # | Member | Member head (CLEARED tree) | Merge commit | Conflicts | Post-merge selections |
| --- | --- | --- | --- | --- | --- |
| 1 | FRONT (T1.7, T1.9, T1.10(a)(c)) | `af7db346` (tree `46a463f0`) | `4cf46a02` | none (first merge onto the base; merge tree equals the cleared tree `46a463f0`) | see [FRONT merge](#1-front) |
| 2 | BORROW (T1.8(a)-(e), T1.10a-BORROW, T1.10c-BORROW, R28 fixes) | `1cd7f8d9` (tree `23d07d52`) | `f15488b8` | none (no file shared with FRONT) | see [BORROW merge](#2-borrow) |

## 1. FRONT

- Merge `4cf46a02` = `5ee3fece` + `af7db346`; textual conflicts: none. The
  merge tree is byte-identical to the reviewed tree (`git rev-parse HEAD^{tree}`
  = `46a463f06e1a51db4b4ef53842e1f5f3f601697b`), so no semantic reconciliation
  was needed at this point.
- Shared files FRONT touched that later members may also touch:
  `tests/Buk.Tests/Buk.Tests.fsproj` (`InterfaceRequestTests.fs` after
  `CapsuleDispatchTests.fs`), `development/test-affinity.json`
  (`InterfaceRequestTests` -> `Slice=projection`), `development/decision-log.md`
  (row FB4-OBJ), `src/Buk.Mir/MirLowering.fs` (FRONT owns it per R15).
- Carried to later merges:
  - NATIVE: `tests/fixtures/perf-parity/t1-11.json` entries for
    `Buk.Std.Memory.obj` take FRONT's FB4-OBJ delta (R27'); compose with the
    RA1 delta `t1-10b.json`; verify by test, never re-capture.
  - NATIVE: keep one `payloadHash` helper (`InterfaceRequestParity` in
    `InterfaceRequestTests.fs` duplicates `NativeOutputParity`).
- Build on the merge: `pwsh ./tools/buk.ps1 build` full Release rebuild,
  exit 0 (132 s). `grants`: PASS (strict numeric policy over lib, 39 sources,
  0 violations, compliant after 1 grant pass).
- Focused selections (FRONT's test entry points; no other member merged yet):
  - `FullyQualifiedName~HirVerifierTests|FullyQualifiedName~InterfaceRequestTests|Slice=semantics|Slice=syntax`:
    1760/1760 passed, 0 skipped (TRX
    `.buk/test-results/80b2833bf7554af391b698fecf7c3b08`; HirVerifierTests 17
    rows, InterfaceRequestTests 4 rows, all of each file's facts).
  - `Category=Corpus&(DisplayName~straight-line|DisplayName~method-generic-slot)`:
    2/2 passed (TRX `.buk/test-results/24cd5d621c654f4183ad818154a17770`:
    `run/statements/straight-line-8000.buk`,
    `run/interfaces/method-generic-slot-post-pass-selection.buk`).

## 2. BORROW

- Merge `f15488b8` = `ad298fd9` + `1cd7f8d9`; textual conflicts: none.
  FRONT and BORROW change disjoint files (FRONT: binder, HIR verifiers,
  `MirLowering`, lexer; BORROW: `Borrow*`, `Provenance`, `Relations`, one call
  site each in `MirFlowVerification`, `MirRelationInference`,
  `MirSummaryScheduler`). No fsproj, architecture ledger, affinity or
  FactProducerGate allowlist edits by BORROW.
- Mechanism interaction: FRONT makes HIR verification and MIR lowering
  constant-stack; BORROW makes affine evaluation (`BorrowPlaces`) constant-stack.
  Both are needed for chained long functions (R18), checked below.
- Build: changed projects (`Buk.Tests.fsproj` and references), exit 0.
  `grants`: PASS (numeric policy compliant, 0 violations).
- Focused selections:
  - `FullyQualifiedName~BorrowRelationTests|FullyQualifiedName~MirBorrowTests|FullyQualifiedName~BorrowStructureTests|FullyQualifiedName~FactProducerGateTests|FullyQualifiedName~HirVerifierTests`:
    242/242 (TRX `.buk/test-results/0cef2425c8a14e7c90dd53c78931cad8`).
  - `Category=BorrowMatrixSample`: 4/4 shards (TRX
    `.buk/test-results/be58e48ed757462587582d953e6a5930`, 7 min 36 s).
  - `Category=Corpus&(DisplayName~/borrow-|DisplayName~/memory-safety|DisplayName~straight-line)`:
    3118/3118 (TRX `.buk/test-results/c4d0c6febc42469597102c07a9ebe737`; the
    3,117 borrow/memory-safety rows of BORROW's member run plus
    `straight-line-8000`).
- Chained long functions on the FRONT+BORROW tree (R18; MIRA's flow fix not yet
  merged; times informative, shared machine, `DOTNET_PROCESSOR_COUNT=2`). Sources
  generated exactly as BORROW's matrix specifies (chain) and FRONT's pricing
  input (independent), built in a scratch directory with this tree's
  `bukc build <buk.toml> --out <dir> --report <json>` (default CLI, 1.5 MB
  command stack), then executed:

  | Case | Build | Exit | Wall | Managed alloc | Top exclusive phases (ms) |
  | --- | --- | ---: | ---: | ---: | --- |
  | chain 4,000 | ok | 42 | 85.0 s | 56.6 GB | instantiate 29,065; codegen-ready 22,493; primitive 22,464; specialize 6,952; mir-lower 1,453 |
  | independent 4,000 | ok | 42 | 3.7 s | 1.5 GB | instantiate 1,027; mir-lower 448; bind 306; primitive 237 |
  | chain 8,000 | ok | 42 | 354.7 s | 231.7 GB | instantiate 110,427; primitive 106,717; codegen-ready 101,608; specialize 29,668; mir-lower 2,564 |

  No stack overflow in either shape (base: chained 4,000 overflows in
  HirOwnershipVerification / MirLowering / BorrowPlaces). The chained shape is
  still quadratic in the MIR verification phases (4,000 -> 8,000: ~4x), which
  MIRA's flow fix addresses; the cases are not committed until MIRA is merged.
