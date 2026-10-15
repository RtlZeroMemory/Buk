# RUNTIME-PACK-ROOT-001: resolve the SDK packs root through a symlinked muxer, and assert the resolved apphost pin

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | C (the restore check is publication/evidence gate code) |
| Depends on | BUILD-RUNTIME-PATCH-001 (landed) |
| Unblocks | Linux restores whose SDK holds the pinned apphost pack (LINUX-LANE-001) |
| Decisions | RUNTIME-PATCH1; ruling BP-R48 (follow-up instead of a further review round) |
| Profile | foundation |
| Status | queued (follow-up stub) |

## Goal

The runtime-pack restore check finds the selected SDK's `packs` directory on every host, and the build
proves which apphost pack it actually used.

## Problem

Two residuals of the BUILD-RUNTIME-PATCH-001 identity review (round 2, REV-RP-IDENTITY), left unfixed under
BP-R48 because both fail closed and the digest-pinned Linux base does not trigger them today:

1. **N1 [P3].** `Get-SdkPacksRoot` in `tools/buk.ps1` returns
   `Join-Path (Split-Path -Parent (Get-Command dotnet).Source) 'packs'`. In `buk-linux-x64`, `dotnet` on PATH is
   `/usr/bin/dotnet`, a symlink to `/usr/share/dotnet/dotnet`, so the function yields `/usr/bin/packs`, which does
   not exist. An SDK that installs the apphost pack at exactly the pin is therefore still refused on Linux, a
   false refusal. Windows resolves correctly.
2. **Note [P3].** Accepting an apphost because `packs/<pack>/<pin>` exists does not prove the SDK requested the pin.
   A future SDK that stopped applying the `KnownAppHostPack` update could take its bundled apphost while a
   pin-version pack is also installed, and the check would still pass. The effect is limited to apphost
   provenance, since runtime bytes are checked at publish.

Reviewer evidence: `F:/Buk-worktrees/build-runtime-patch-001/.buk/reviews/build-runtime-patch-001/identity-r2.md`
(SHA-256 `0a6adcf97b8a276c616001eda953cb24325e41801dd50e0f9418ecc5a7625f77`), sections "N1" and
"Note (P3, no action required)".

## Scope

- Resolve the muxer's link target before deriving `packs`, for example with
  `(Get-Item $source).ResolveLinkTarget($true)`, or take the SDK's own reported base path. Add a fixture case for a
  symlinked muxer.
- Add a build-time assertion that `ResolvedAppHostPack` carries the pinned version.
- Regressions: the symlinked-muxer case accepts a pinned pack and refuses a missing one; an apphost resolved at any
  other version fails the build.
