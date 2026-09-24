# NATIVE-TEXT-001: native strings as text, and arguments as a sequence

| Field | Value |
| --- | --- |
| Lane | M |
| Minimum review tier | C (Std.Platform public API) |
| Depends on | UNICODE-001 (`StringView.FromBytes` admission; cross-lane, see the roadmap table); STD-PLATFORM-001 (earlier in lane M) |
| Unblocks | readable file names in diagnostics and tables (FLAGSHIP-001), option parsing without code-unit loops |
| Decisions | P1, P5 |
| Profile | stdlib-core |
| Status | queued |

## Goal

A program can print a file name it was given and compare an argument with text
without walking UTF-16 code units, as `std/platform-io.md` already designs.

## Why now

Found by FLAGSHIP-001. `OsStringView`/`PathView` expose only `CodeUnitCount`,
`CodeUnit` and `EqualsAscii`. bsum prints every file name by walking code
units, writing ASCII units as runes and every other unit as `?`
(`WriteName` in `dogfood/bsum/src/output.buk`); a non-ASCII name prints
differently on Windows (`donn?es.csv`) and Linux (`donn??es.csv`). Argument
loops repeat `match arguments.Get(index) { .None => panic, .Some(value) => value }`
for an index that is known to be in range.

## Scope

- `OsStringView.ToText(): StringView fails NativeTextError` and the same on
  `PathView`, returning a backed view only when the native data is valid UTF-8
  (the designed contract in `std/platform-io.md`), admitted through UNICODE-001's
  `StringView.FromBytes` rather than a second validator. On Windows the native
  form is UTF-16, so decide in the slice whether `ToText` needs a caller buffer or
  storage (`in storage:`), and record the choice.
- A separately named lossy presentation that implements `DisplayFormat`, for
  example `name.Lossy()`, writing U+FFFD for each invalid sequence on both
  targets. It cannot reopen, compare or hash a path.
- `Args` iteration: `for argument in arguments` over `OsStringView` values
  (the one Iterator protocol), so ordinary loops need no index and no
  `Option` handling.

## Out of scope

Path manipulation (join, parent, extension), environment variables, globbing.

## Acceptance

- Windows and Linux tests with ASCII, non-ASCII, unpaired-surrogate (Windows)
  and invalid-UTF-8 (Linux) names: `ToText` succeeds exactly for valid text,
  lossy display writes the same text for the same Unicode name on both
  targets.
- `Args` iteration yields every argument in order, including empty ones.
- No allocation on the `ToText` Linux path and on lossy display.

## Flagship use

bsum prints file names with the lossy presentation and parses options by
iterating `Args`; `WriteName` and the index loops in `dogfood/bsum/src/cli.buk`
and `dogfood/bsum/src/main.buk` are deleted.
