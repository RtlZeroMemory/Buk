# REF-ASSEMBLY-001: stop body edits from rebuilding every downstream project

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | B |
| Depends on | none |
| Unblocks | edit loop about 52 s → about 20 s (target) |
| Decisions | P8 (COMPILER-PERF-001 partial wins merge individually) |
| Profile | foundation |
| Status | queued |

## Goal

A body-only edit in `Buk.Semantics` recompiles `Buk.Semantics` only. Today every
probe reports `referenceChanged=True`: the MVID and compiler-generated names
change, so Mir → Codegen → Backend → Compiler → Tests all rebuild.

## Scope

- Enable deterministic reference assemblies (`ProduceReferenceAssembly`,
  `Deterministic`) and measure whether F# reference outputs stay stable for
  body-only edits.
- Test whether `InternalsVisibleTo` (Semantics, Mir, Compiler → Buk.Tests) leaks
  internal generated names into reference assemblies. If it does, route tests
  through public support modules and drop it.
- Add `.fsi` signature files at the large module boundaries where needed.
- Salvage COMPILER-PERF-001 partial wins from `codex/compiler-perf-001` (branch
  head 51f71fd plus 25 dirty files in its worktree `C:/Users/k3nig/.codex/worktrees/fdd3/Buk`):
  warm 5.5 → 2.9 s, docs 4.8 → 2.8 s. Cherry-pick the measured,
  correctness-preserving parts and record the rest as closed.

## Acceptance

- A body edit in `Buk.Semantics` followed by a focused test is measured (median
  of 3) and the downstream-rebuild count is reported.
- Build stamps stay correct: a signature change still rebuilds dependents.

## Documents and ledgers to update

`roadmap/compiler-rebuild-performance-plan.md` (close it with results),
`development/validation-policy.md`.
