# QUERY-DRIVER-001: one compilation driver with per-function queries

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C |
| Depends on | MODULES-001 (landed; per-file parsing), VERIFY-CONSOLIDATE-001 |
| Unblocks | real incremental builds, parallel codegen, LSP |
| Decisions | P2 |
| Profile | stdlib-core |
| Status | superseded/closed for the single driver and serial query-family owner by [PERF-IDENTITY-001](PERF-IDENTITY-001.md), landed through PR77 after owner merge; [executed scope](../assessments/perf-identity-001/integration-record.md#17-final-integration-only-dispositions). Fine HIR/MIR products, parallelism/jobs and partition emission remain [PERF-PARALLEL-001](PERF-PARALLEL-001.md); this historical spec is not an independent queued slice |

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
- One binding route for every service. `bukc build` and `bukc facts` resolve
  imports through `DependencyImports` for every package (MODULES-NAMESPACE-001,
  decision MN6). The other session services of a package without dependencies
  (`emit`, `explain`, `unsafe-map`, the codegen-unit and MIR queries, semantic
  documents) still bind through the session's route without an import provider
  (`CompilerSession`'s `None` branch), so an unknown import path is SEM017 there
  instead of the build's SEM211. Give every session the prepared-imports route,
  delete that branch, and migrate the `ModulePackageTests` case "a dependency
  import never makes another module's private declaration visible" to expect
  SEM211.

## Acceptance

- Behavior is identical on the full suite, except the stated SEM017→SEM211
  change for an unknown import path in the session services.
- A one-body edit in a 3-module package recomputes only that function's chain,
  shown by query telemetry.
- Parallel build output is bit-identical to serial.
- Measured wall time on Rift/Weave and the flagship.

## Documents and ledgers to update

`compiler/query-engine.md`, `compiler/incremental-compilation.md`,
`compiler/architecture.md`, `status/compiler-architecture.json`.

## Meta integration consumer

META-EVAL-001 consumes this query owner for early per-function verified MIR and
reentrant const requests. This slice's keys alone do not prove that integration:
META-EVAL-001 owns dependency-closed callee preparation, cross-project request
contract, cancellation/cycle diagnostics and no partial success. Keep one driver;
do not implement a second Meta query framework.
