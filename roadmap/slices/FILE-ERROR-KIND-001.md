# FILE-ERROR-KIND-001: portable classification of file failures

| Field | Value |
| --- | --- |
| Lane | M |
| Minimum review tier | C (Std.Platform public API) |
| Depends on | MEMORY-SAFETY-001 (MS1: the next wave starts after it lands) |
| Unblocks | readable, portable "cannot open" diagnostics (FLAGSHIP-001), tools that treat a missing file differently from a denied one |
| Decisions | P1 |
| Profile | stdlib-core |
| Status | queued |

## Goal

A program can tell "not found" from "permission denied" without knowing the
platform's native error numbers, and can print a readable reason.

## Why now

Found by FLAGSHIP-001. `FileError` is `Native(i32) | Allocation | UnsupportedReparsePoint`;
bsum can only print `bsum: cannot read 'missing.csv': native error 2`. The
number happens to be 2 for a missing file on both Windows
(`ERROR_FILE_NOT_FOUND`) and Linux (`ENOENT`), but a missing directory is 3 on
Windows and 2 on Linux, and "access denied" is 5 against 13.

## Scope

- A closed `FileErrorKind` enum (at least `NotFound`, `PermissionDenied`,
  `AlreadyExists`, `IsDirectory`, `Other`) and `FileError.Kind(self): FileErrorKind`,
  mapped per target in `Std.Platform` from the native code. The native code
  stays available for diagnostics.
- `conform FileErrorKind to DisplayFormat` with short lowercase machine text
  (`not found`, `permission denied`, …).
- Decide in the slice whether `FileError` keeps `Native(i32)` as its case and
  adds `Kind()`, or carries the kind in the case; the first keeps every
  existing `match` valid.

## Acceptance

- Windows and Linux native tests: a missing file, a missing parent directory,
  a directory opened as a file and (Linux) a file without read permission
  classify to the expected kinds; the native code is preserved.
- `Kind()` is `[noalloc]` and total (unknown codes are `Other`).

## Flagship use

bsum reports `bsum: cannot read 'missing.csv': not found` instead of the native
number (`ReportInputFailure` in `dogfood/bsum/src/output.buk`).
