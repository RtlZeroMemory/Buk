# LINUX-LANE-001: Linux native as a first-class lane

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | B |
| Depends on | HARNESS-GRANTS-001 (lane H, earlier in this lane); FACTS-MODULES-001 (lane L1) |
| Unblocks | portability claims, future epoll/io_uring runtime work |
| Decisions | P2 |
| Profile | foundation |
| Status | queued |

## Goal

"Linux native is not claimed" disappears from acceptance records. The Linux
x64 lane (`tools/docker/linux-x64.Dockerfile`, `buk.ps1 linux-test`) runs the
native and corpus suites nightly and on demand, and failures block like Windows
failures.

## Scope

- Make `linux-test` run the corpus plus the native categories. Fix the failures
  it surfaces (Std.Sys linux sources, ABI differences) in follow-up slices filed
  by this one.
- Add the Linux results to NIGHTLY-001 and to the S3 profile once green.
- The container's authority grants are derived through the `grants` route by
  [ASYNC-PROTOCOL-001](ASYNC-PROTOCOL-001.md) M1, which deletes the hard-coded
  package list in `Invoke-LinuxLane` (decision AT8). That list was a second
  owner of what the compiler decides and went stale: it named `Buk.Std.Memory`,
  which Std.Runtime's graph no longer requests, so every `linux-test` failed at
  its grant step until STDIN-001 removed the entry. This slice keeps the rest of
  the Linux lane's scope. Two host facts still block the container's
  `-Manifest` route:
  - A tracked `buk.lock` records the host target and toolchain until
    LOCK-PORTABLE-001 (LP1), so a `-Manifest` grant against a
    Windows-written lock fails there with PRJ024.
  - The container's TRX storage (compared ignoring case, HG4) and
    `git rev-parse --show-toplevel` in `/workspace` (the one-root rule, HG3)
    are checked for the first time when this slice runs the lane.

## Acceptance

- A green Linux corpus run.
- A documented list of any excluded tests, each with an owning follow-up slice.

## Documents and ledgers to update

`development/validation-policy.md`, capability rows whose nonclaims mention Linux.
