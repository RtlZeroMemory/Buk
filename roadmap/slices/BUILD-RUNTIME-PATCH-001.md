# BUILD-RUNTIME-PATCH-001: patched .NET runtime pack

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | C (shared build definitions and the toolchain identity every S3 receipt binds) |
| Depends on | PERF-PARALLEL-001 |
| Decisions | S5-R135 |
| Profile | stdlib-core |
| Status | queued; first item before any new work (stub) |

## Goal

Every fresh restore currently fails, so every new worktree fails to build. Update the pinned
.NET runtime pack to a patched 10.0.x release and re-qualify the compiler on it.

## Priced scope

Owner: harness and build definitions.

| Item | REPAIR or NEW | Price and evidence |
| --- | --- | --- |
| Runtime pack update | NEW | A fresh restore fails with NU1902/NU1903 advisories (warnings as errors) on `Microsoft.NETCore.App.Runtime` 10.0.11 (win-x64 and linux-x64): GHSA-3rxq-g8rj-r2cf, GHSA-4mpw-cpwj-hxxj, GHSA-87vj-4hqv-22p9, GHSA-mc4q-93x5-f6hj, GHSA-wxxw-5cvc-53j7. PERF-PARALLEL-001's S3 passed on a cached restore. The GT5 gate built with `NuGetAudit=false` as a disclosed deviation (S5-R135). |
| Re-qualification | REPAIR (evidence) | Fresh restore with NuGetAudit enabled; a full Release build; ReadyToRun and the NativeAOT client; grants and strict numeric policy; S3 on the updated pack. |

## Acceptance

A fresh worktree restores and builds with NuGetAudit enabled. S3 passes on the patched pack.
Compiler identities and receipts name the new runtime.

Source: the [Sprint 5 record](../assessments/perf-parallel-001/README.md). This is a stub;
expand it into a full specification before implementation.
