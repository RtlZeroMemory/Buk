# QUERY-DRIVER-001: one compilation driver with per-function queries

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C |
| Depends on | MODULES-001 (landed; per-file parsing), VERIFY-CONSOLIDATE-001 |
| Unblocks | real incremental builds, parallel codegen, LSP |
| Decisions | P2 |
| Profile | stdlib-core |
| Status | queued |

## Goal

One production driver replaces the three hand-sequenced ones (`CompilerSession`,
`PackageCompilation`, `SourceFreeCompilation`). It uses the existing query
executor (`src/Buk.Semantics/Query.fs`) with fine-grained keys, and invalidation
is actually used.

## Scope

- Query families:
  - per-file parse;
  - per-module declaration collection;
  - per-function signature;
  - per-function body typing;
  - per-function HIR/MIR per phase;
  - per-function LLVM emission;
  - per-package projection;
  - link.
- Keys are typed and free of machine paths (the doc rule). Fingerprints use the
  structural fingerprint owner.
- Per-function LLVM emission runs in parallel with thread-local LLVM contexts.
  Remove the process-wide LLVM gate (`nativeEmissionGate` in
  `src/Buk.Backend.Llvm/LlvmModule.fs`, taken by `LlvmModule.withModule`) or
  restrict it to shared-context operations.
- `bukc` gets `--jobs`.
- A retained session (used by a future daemon/LSP) calls `Invalidate` on file
  change. Tests show that a one-function edit recomputes only dependent queries.
- Delete the duplicated drivers and the duplicated `MIR061` string handling.

## Acceptance

- Behavior is identical on the full suite.
- A one-body edit in a 3-module package recomputes only that function's chain,
  shown by query telemetry.
- Parallel build output is bit-identical to serial.
- Measured wall time on Rift/Weave and the flagship.

## Documents and ledgers to update

`compiler/query-engine.md`, `compiler/incremental-compilation.md`,
`compiler/architecture.md`, `status/compiler-architecture.json`.
