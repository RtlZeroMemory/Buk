# STDIN-001: standard input

| Field | Value |
| --- | --- |
| Lane | M |
| Minimum review tier | C (`lib/Std.Sys.*`) |
| Depends on | none across lanes |
| Unblocks | FLAGSHIP-001 reading from a pipe; interactive tools |
| Decisions | D9, SB4, SB7 |
| Profile | stdlib-core |
| Status | queued |

## Goal

A program can read standard input through an explicit Platform value, as bytes
and as lines of text, on Windows and Linux.

## Why now

The flagship needs to read piped input, and Std has only console output today
(`Std.Sys.Console` exports writers only). This is the first slice of lane M
because it has no cross-lane prerequisite; STD-SYS-001 later moves its externs
into the ABI base packages with everything else (SB7).

## Scope

- `Std.Sys.Console` reads from the standard input handle (Windows `ReadFile` on
  the standard input handle; POSIX `read` on descriptor 0).
- Std.Platform: an explicit `StandardInput` value (no ambient global, D9) that
  implements the Std.IO `Reader` protocol, plus a line reader that yields
  `StringView` lines into a caller-supplied buffer or `in:` storage.
- End of input, short reads and a closed input handle are reported honestly.

## Out of scope

Terminal modes and raw keyboard input.

## Acceptance

- Piped input is read completely, including a last line without a newline and
  CRLF input on Windows.
- Empty input reports end of input at once.
- The same program behaves the same on Windows and in the Linux lane (SB4).

## Tests

Native tests that run an executable with piped input on both targets.

## Std use

None.

## Adoption list

None.

## Documents and ledgers to update

`std/platform-io.md`, `status/stdlib-capabilities.json`.

## Flagship use

The flagship reads its input from standard input when no file is given.
