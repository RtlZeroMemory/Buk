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
