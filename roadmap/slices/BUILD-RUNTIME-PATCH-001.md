# BUILD-RUNTIME-PATCH-001: patched .NET runtime pack and SDK servicing band

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | C (shared build definitions and the toolchain identity every S3 receipt binds) |
| Depends on | PERF-PARALLEL-001 |
| Unblocks | every fresh restore, and so every new worktree; the [Final Borrow Checker plan](../borrow-final-plan.md) |
| Decisions | S5-R135; [RUNTIME-PATCH1](../../development/decision-log.md#2026-10-14-build-runtime-patch-001-runtime-pack-and-sdk-band) (ruling BP-R3) |
| Profile | stdlib-core |
| Status | in progress (stage 1 implemented; stage 2 waits for SDK 10.0.402 on the machine) |

## Goal

Every fresh restore fails today, so every new worktree fails to build. Move every
runtime-derived pack to the patched .NET servicing release, move the SDK to the band
that ships it, and re-qualify the compiler, its toolchain identity and its receipts
on the result. NuGetAudit stays enabled and its warnings stay errors.

## Why now

NuGet advisories GHSA-3rxq-g8rj-r2cf, GHSA-4mpw-cpwj-hxxj, GHSA-87vj-4hqv-22p9,
GHSA-mc4q-93x5-f6hj (high) and GHSA-wxxw-5cvc-53j7 (medium) cover
`Microsoft.NETCore.App.Runtime` 10.0.0 to 10.0.12. The compiler pins the win-x64 and
linux-x64 runtime packs at 10.0.11 for ReadyToRun, so a restore without cached audit
data fails with NU1902/NU1903 (warnings as errors). PERF-PARALLEL-001's S3 passed on a
cached restore, and its GT5 gate built with `NuGetAudit=false` as a disclosed
deviation (S5-R135). The first patched runtime is 10.0.13 (13 October 2026), shipped
with SDKs 10.0.402 and 10.0.113; no 10.0.3xx SDK follows 10.0.303.

## Scope

1. **One runtime pack version.** `BukRuntimePackVersion` in `Directory.Build.props` is
   the single owner of every runtime-derived pack version:
   - the compiler's ReadyToRun runtime and Crossgen2 packs (win-x64 and linux-x64) and
     its `RuntimeFrameworkVersion` (`src/Buk.Compiler/Buk.Compiler.fsproj`);
   - the client's NativeAOT `Microsoft.DotNet.ILCompiler` (and its `runtime.<rid>` packs)
     and `Microsoft.NET.ILLink.Tasks` (`src/Buk.Client/Buk.Client.fsproj`, through the
     SDK's own `KnownILCompilerPack` and `KnownILLinkPack` rows);
   - the publish guard `tools/compiler-r2r.targets`, which fails closed when the SDK
     resolves a crossgen or runtime pack other than the pinned one.
   The previous compiler-local `BukR2RPackVersion` is removed.
2. **The SDK servicing band.** `global.json`, the harness's exact SDK check
   (`$script:SdkVersion` in `tools/buk.ps1`, enforced by `doctor`) and the Linux Docker
   image move to SDK 10.0.402, whose bundled runtime is the pinned 10.0.13.
3. **Toolchain identity.** The admitted toolchain prefix in `src/Buk.Codegen/Codegen.fs`,
   every tracked `buk.lock` toolchain string (`dogfood/`, `tests/fixtures/`), the tests
   that pin it and the documents that name the current toolchain move to
   `dotnet-10.0.402`. Lock files are regenerated through the harness (`restore` for
   `packages.lock.json`, `locks -Apply` for `buk.lock`), never edited by hand.
   Historical assessment and history records stay unchanged.
4. **Re-qualification.** Fresh restore with NuGetAudit enabled, full Release build with
   ReadyToRun and the NativeAOT client, grants, strict numeric policy, the
   architecture slice, native suites, `check`, and S3 on the updated packs.

## Two-stage plan

The machine had SDKs 10.0.303 and 10.0.401 (runtimes up to 10.0.12) when the slice
started; installing SDK 10.0.402 needs the owner (administrator rights).

- **Stage 1 (SDK 10.0.303 still selected).** Pin the packs at 10.0.13 and regenerate the
  package locks. A locked restore with NuGetAudit enabled passes and the compiler
  projects compile. `bukc-host` is framework-dependent (`SelfContained=false`) and
  requires runtime 10.0.13, so it cannot run on this machine yet; that failure is
  recorded, not worked around. A disclosed experiment builds the solution on SDK
  10.0.401 in a scratch worktree to price the 4xx-band F# toolchain ripple.
- **Stage 2 (after SDK 10.0.402 is installed).** Move the SDK, the harness check, the
  Docker image and the toolchain identity; re-lock; re-qualify.

Fallback (ruling BP-R3), only if the 4xx-band F# toolchain ripple cannot converge inside
the slice and only after a coordinator ruling: SDK 10.0.303 with the explicit 10.0.13
pins. Suppressing the advisories (`NuGetAuditSuppress`, a lowered audit level or
`NuGetAudit=false` in tracked files) is never an option; it weakens a check.

## Tasks

- **T1 Spec and decision.** This specification and decision RUNTIME-PATCH1.
  DONE WHEN: both are on the branch.
- **T2 Pack pins.** Scope item 1; package locks regenerated with `buk.ps1 restore`.
  DONE WHEN: no tracked `packages.lock.json` names a 10.0.0–10.0.12 runtime-derived pack.
- **T3 Stage-1 proof.** `buk.ps1 restore -Locked` with NuGetAudit enabled passes with no
  NU1902/NU1903, from a checkout without `obj/`; the projects compile; a negative
  control at `origin/main` reproduces NU1903 under the same command; the `bukc-host`
  start failure is recorded verbatim. DONE WHEN: recorded in the completion matrix.
- **T4 4xx-band experiment.** Plain `dotnet build -c Release` on SDK 10.0.401 in a
  scratch worktree; new warnings, errors and formatting impact listed; SDK-independent
  fixes applied here. DONE WHEN: the ripple list is reported and the scratch worktree is
  removed.
- **T5 SDK band move.** Scope items 2 and 3. DONE WHEN: `doctor` passes on SDK 10.0.402,
  `locks` reports every `buk.lock` current, and no current document names 10.0.303 as
  the pinned SDK.
- **T6 Fresh-restore proof.** A throwaway worktree of the candidate commit (no `obj/`)
  restores in locked mode with NuGetAudit enabled. DONE WHEN: recorded and the throwaway
  worktree removed.
- **T7 Re-qualification.** `build` (ReadyToRun compiler and NativeAOT client), `grants`,
  strict numeric policy with Production mirWork exactly 5,344,379, `Slice=architecture`,
  the native suites that run the client and host, the toolchain and identity tests,
  `check`, and `test -Affected` (or the one authorized full pre-check). Compiler build
  identities and receipts name the new runtime. DONE WHEN: counted TRX evidence is
  recorded.

## Acceptance

- A fresh worktree restores and builds with NuGetAudit enabled; no tracked file
  suppresses or lowers it.
- One property owns every runtime-derived pack version; the SDK-bundled runtime of the
  pinned SDK equals it; the publish guard still fails closed on a mismatch.
- The toolchain identity is `dotnet-10.0.402|llvm-20.1.2|linker:<hash>` in Codegen
  admission, every tracked `buk.lock` and the identity tests; an old-prefix identity is
  refused.
- Numeric policy is unchanged (Production mirWork 5,344,379).
- S3 passes on the patched packs, and its receipt names the new toolchain.

## Test plan

- Negative control: `origin/main` restore with fresh audit data fails NU1903; the
  candidate passes.
- `doctor` refuses a `global.json` or a selected SDK other than 10.0.402 (existing
  harness self-test, re-pointed by `$script:SdkVersion`).
- `ProjectionHostileTests` and the Codegen toolchain admission tests run with the new
  prefix; a lock carrying the old prefix is refused.
- `Slice=architecture`, numeric policy, native suites exercising `bukc` and
  `bukc-host`, `check`, `test -Affected`.

## Review surfaces

1. Build definitions: fsproj, props and targets, package locks, restore and audit
   behaviour.
2. Toolchain and receipt identity: SDK and runtime identity in the compiler build
   identity, `buk.lock` toolchain strings, receipts, Codegen admission.
3. Harness: `tools/buk.ps1` SDK checks, `doctor`, grants, numeric policy, Docker parity.

## Files

`Directory.Build.props`, `global.json`, `src/Buk.Compiler/Buk.Compiler.fsproj`,
`src/Buk.Client/Buk.Client.fsproj`, `src/*/packages.lock.json`,
`tools/compiler-r2r.targets`, `tools/buk.ps1`, `tools/docker/linux-x64.Dockerfile`,
`src/Buk.Codegen/Codegen.fs`, `tests/Buk.Tests/ProjectionHostileTests.fs`, tracked
`buk.lock` files under `dogfood/` and `tests/fixtures/`, `development/decision-log.md`,
`development/validation-policy.md`, `compiler/fsharp-host.md`, and the roadmap rows.

Source: the [Sprint 5 record](../assessments/perf-parallel-001/README.md).
