# BUILD-RUNTIME-PATCH-001: patched .NET runtime packs and a self-contained compiler host

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | C (shared build definitions and the toolchain identity every S3 receipt binds) |
| Depends on | PERF-PARALLEL-001 |
| Unblocks | every fresh restore, and so every new worktree; the [Final Borrow Checker plan](../borrow-final-plan.md) |
| Decisions | S5-R135; [RUNTIME-PATCH1](../../development/decision-log.md#2026-10-14-build-runtime-patch-001-runtime-pack-and-sdk-band) (rulings BP-R3, BP-R33, BP-R36) |
| Profile | stdlib-core |
| Status | in progress |

## Goal

Every fresh restore failed, so every new worktree failed to build. Move every
runtime-family pack to the patched .NET servicing release, make the compiler host carry
that runtime itself, and re-qualify the compiler, its image identity and its receipts on
the result. NuGetAudit stays enabled and its warnings stay errors.

## Why now

NuGet advisories GHSA-3rxq-g8rj-r2cf, GHSA-4mpw-cpwj-hxxj, GHSA-87vj-4hqv-22p9,
GHSA-mc4q-93x5-f6hj (high) and GHSA-wxxw-5cvc-53j7 (medium), and on linux-x64 also
GHSA-2j93-m82w-73j2 and GHSA-w6wh-p4g7-mpj2, cover `Microsoft.NETCore.App.Runtime`
10.0.0 to 10.0.12. The compiler pinned the win-x64 and linux-x64 runtime packs at
10.0.11 for ReadyToRun, so a restore without cached audit data failed with
NU1902/NU1903 (warnings as errors). PERF-PARALLEL-001's S3 passed on a cached restore,
and its GT5 gate built with `NuGetAudit=false` as a disclosed deviation (S5-R135). The
first patched runtime is 10.0.13 (13 October 2026), shipped with SDKs 10.0.402 and
10.0.113; no 10.0.3xx SDK follows 10.0.303.

## Route (ruling BP-R33)

The owner does not install SDK 10.0.402, and the machine's .NET 11 preview
(11.0.0-preview.7) is inside the same advisory range. So the SDK stays 10.0.303
(`global.json`, the harness's exact SDK check, the toolchain identity and every
`buk.lock` are unchanged), every runtime-family pack is pinned to 10.0.13 explicitly,
and the compiler host becomes self-contained so it needs no installed 10.0.13 runtime.
The 10.0.402 band move (ruling BP-R3's first route) is not taken.

## Scope

1. **One runtime pack version.** `BukRuntimePackVersion` in `Directory.Build.props`
   (10.0.13) owns every runtime-family pack:
   - `Directory.Build.targets` updates the SDK's own `KnownFrameworkReference` rows
     (Microsoft.NETCore.App, Microsoft.AspNetCore.App, Microsoft.WindowsDesktop.App),
     `KnownAppHostPack`, `KnownRuntimePack` (NativeAOT), `KnownCrossgen2Pack`,
     `KnownILCompilerPack` and `KnownILLinkPack` rows to the pin, statically (the harness
     forbids targets, imports and tasks in build definitions; ruling BP-R36);
   - `DisableTransitiveFrameworkReferenceDownloads` repository-wide: no project references
     ASP.NET Core or Windows Desktop, so their runtime packs are never downloaded;
   - the compiler's explicit Runtime and Crossgen2 package references (both RIDs) give
     those packs lock entries; the client's ILCompiler and ILLink packs are locked;
   - the R2R publish guard `tools/compiler-r2r.targets` fails closed when the SDK
     resolves a crossgen or runtime pack other than the pin, or none.
2. **Restore assertion.** After every harness restore, `Assert-RestoredRuntimePacks`
   checks every project's `project.assets.json`: each runtime-family download dependency
   and resolved library is exactly the pin, and every project obtains the runtime and
   apphost packs of both RIDs at the pin: as a download, or from the selected SDK
   installation's `packs` directory at exactly the pin (the SDK takes an installed pack
   without downloading it). A failure names the project, pack and version.
3. **Self-contained host.** `bukc-host` is `SelfContained` (win-x64 and linux-x64) and
   starts through its apphost; the harness no longer publishes it with
   `SelfContained=false`. Every published image must carry a runtimeconfig that includes
   exactly Microsoft.NETCore.App at the pin and no shared framework
   (`Assert-SelfContainedHostImage`). The image policy records `selfContained` and
   `hostRuntime`, and the image's `hostfxr`, `hostpolicy`, `coreclr`, `clrjit` and
   `System.Private.CoreLib` must equal the active locked Runtime pack's files. The
   NativeAOT client already links the pinned runtime; its facts bind the NativeAOT runtime
   packs by content hash. The Linux Docker base is pinned by digest.
4. **Re-qualification.** Fresh restore with NuGetAudit enabled, full Release build with
   ReadyToRun and the NativeAOT client, grants, strict numeric policy, the architecture
   slice, native suites, `check`, `test -Affected`, and S3.

## Recorded limitation

Framework-dependent test hosts (`Buk.Tests`, `dotnet fsi` probes) and the SDK's own
tools still run on the machine's installed .NET 10 runtime (10.0.12 on the development
machine today). That is the developer machine's environment, not a shipped image: the
compiler image runs only its own 10.0.13 runtime. Owner action that removes it: update the
machine's .NET 10 runtime (or SDK) to a patched release when convenient. An SDK that
installs the apphost pack at exactly the pin is accepted by the restore check; one that
installs it at another version leaves the pinned pack to be downloaded.

## Tasks

- **T1 Spec and decision.** This specification and decision RUNTIME-PATCH1.
  DONE WHEN: both are on the branch.
- **T2 Pack pins.** Scope item 1; package locks regenerated with `buk.ps1 restore`.
  DONE WHEN: no tracked `packages.lock.json` and no project's restored downloads name a
  10.0.0–10.0.12 runtime-family pack.
- **T3 Restore proof.** Locked restore with NuGetAudit enabled from a worktree without
  `obj/` and an empty package cache passes with no NU1902/NU1903; the same command at
  `ef13ad251` fails. DONE WHEN: recorded in the completion matrix.
- **T4 4xx-band experiment (disclosed).** Plain `dotnet build -c Release` on SDK 10.0.401
  in a scratch worktree; SDK-independent fixes applied here. DONE WHEN: reported.
- **T5 Restore assertion.** Scope item 2 with a harness self-test. DONE WHEN: `harness-test`
  passes with the fixture cases.
- **T6 Self-contained host.** Scope item 3. DONE WHEN: the published host starts with no
  installed 10.0.13 runtime and loads the image's own 10.0.13 runtime.
- **T7 Re-qualification.** `build`, `grants`, strict numeric policy with Production
  mirWork exactly 5,344,379, `Slice=architecture`, the native suites that run the client
  and host, the toolchain and identity tests, `check`, and `test -Affected` (or the one
  authorized full pre-check). DONE WHEN: counted TRX evidence is recorded.

## Acceptance

- A fresh worktree restores and builds with NuGetAudit enabled; no tracked file
  suppresses or lowers it.
- One property owns every runtime-family pack version; every restore and every R2R
  publish fails closed on any other version.
- The published compiler host is self-contained on the pinned runtime and starts without
  an installed runtime of that version.
- Numeric policy is unchanged (Production mirWork 5,344,379).
- S3 passes on the patched packs; the receipt's candidate identity binds the pin.

## Test plan

- Negative control: `ef13ad251` locked restore with an empty cache fails NU1902/NU1903;
  the candidate passes and its cache holds only 10.0.13 runtime-family packs.
- `harness-test`: the R2R pack guard fixture (pinned, crossgen mismatch, runtime mismatch,
  none, empty pin) and the restored-pack fixture (pinned, wrong download, library-only
  pack, SDK-installed apphost, inexact pin).
- The published host's loaded `coreclr`, `hostfxr`, `hostpolicy` and
  `System.Private.CoreLib` come from the image at 10.0.13.
- `Slice=architecture`, numeric policy, native suites exercising `bukc` and `bukc-host`,
  `check`, `test -Affected`.

## Review surfaces

1. Build definitions: fsproj, props and targets, package locks, restore and audit
   behaviour.
2. Toolchain and receipt identity: the image policy, Codegen admission, receipts.
3. Harness: `tools/buk.ps1` restore assertion, image publication, grants, numeric
   policy, Docker parity.

## Files

`Directory.Build.props`, `Directory.Build.targets`, `src/Buk.Compiler/Buk.Compiler.fsproj`,
`src/Buk.Compiler/Program.fs`, `src/Buk.Compiler/CompilationDriver.fs`,
`src/Buk.Client/Buk.Client.fsproj`, `src/*/packages.lock.json`,
`tools/compiler-r2r.targets`, `tools/buk.ps1`, `tools/docker/linux-x64.Dockerfile`,
`compiler/incremental-compilation.md`, `tools/global.docker.json` (deleted: referenced
nowhere, ruling BP-R6), `development/decision-log.md`,
`development/validation-policy.md`, and the roadmap rows.

Source: the [Sprint 5 record](../assessments/perf-parallel-001/README.md).
