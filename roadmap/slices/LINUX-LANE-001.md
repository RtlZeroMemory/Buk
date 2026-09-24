# LINUX-LANE-001: Linux native as a first-class lane

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | B |
| Depends on | none |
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

## Acceptance

- A green Linux corpus run.
- A documented list of any excluded tests, each with an owning follow-up slice.

## Documents and ledgers to update

`development/validation-policy.md`, capability rows whose nonclaims mention Linux.
