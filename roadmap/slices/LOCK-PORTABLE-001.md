# LOCK-PORTABLE-001: host-independent tracked locks

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | C |
| Depends on | MODULES-003 |
| Unblocks | lock currency checked on every host (Linux lane, other machines); HARNESS-TRAIN-001's lock gate |
| Decisions | LP1, HH1, HH2 |
| Profile | stdlib-core |
| Status | queued |

## Goal

A tracked `buk.lock` is the same bytes on every host that resolves the same
package graph. It records only host-independent facts, so `build --locked` and
the harness lock gate work on Windows, in the Linux lane and on any other
machine.

## Why now

`Loader.lockBytes` (Buk.Project) writes the host target triple and a toolchain
identity (`dotnet-…|llvm-…|linker:<SHA-256 of the host linker>`). A tracked lock
therefore differs on every host and every linker update. HARNESS-HARDEN-001 had
to make the dogfood tests build private copies, and limit `lock-check` to the
S3 host, because `build --locked` cannot pass anywhere else.

## Scope

1. **Lock contents (decision LP1).** A tracked lock records:
   - the package graph;
   - manifest and source hashes;
   - package and dependency identities;
   - the target and profile only where a package pins them.

   Toolchain and host facts move to the build cache and the S3 receipt, where
   they already belong for evidence: the linker SHA-256, the dotnet and LLVM
   versions, and the host triple of an unpinned build.
2. **One owner.** `Buk.Project` owns the lock schema. Bump the lock schema
   version, and migrate every tracked lock (dogfood, fixtures) in the same
   slice.
3. **Verification.**
   - `bukc resolve --locked` and `bukc build --locked` compare the
     host-independent lock.
   - The harness `lock-check` becomes host-independent, and its "verifiable
     only on the S3 host" note is deleted.
4. **Tests.**
   - The dogfood tests may again build the tracked manifests `--locked`.
     Decide whether the private copies stay; tests still never write tracked
     files.
5. **Libraries.** Library packages under `lib/` do not commit locks (HH1,
   settled in HARNESS-HARDEN-001). Executables, dogfood and fixtures do.

## Acceptance

- The same lock bytes result on Windows and in the Linux lane container.
- `build --locked` passes on both.
- `lock-check` is a host-independent comparison.
- A toolchain change (for example a new linker binary) no longer rewrites
  tracked locks.
- Hostile cases, each proven by a test:
  - a lock that carries host facts is refused;
  - a changed source hash is stale on every host;
  - a pinned target is honored.

## Documents and ledgers to update

- `language/modules-packages.md` (lock contents).
- `compiler/services-tooling.md`.
- `development/validation-policy.md` ("Tracked locks").
- `development/decision-log.md` (LP1 status).
