# STDIN-001: standard input

| Field | Value |
| --- | --- |
| Lane | M |
| Minimum review tier | C (`lib/Std.Sys.*`) |
| Depends on | none across lanes |
| Unblocks | FLAGSHIP-001 reading from a pipe; interactive tools |
| Decisions | D9, SB3, SB4 |
| Profile | stdlib-core |
| Status | landed |

## Goal

A program can read standard input through an explicit Platform value, as bytes
and as lines of text, on Windows and Linux.

## Why now

The flagship needs to read piped input, and Std has only console output today
(`Std.Sys.Console` exports writers only). This is the first slice of lane M
because it has no cross-lane prerequisite; STD-SYS-001 later moves its externs
into the ABI base packages with everything else (SB3, SB4).

## Scope

- `Std.Sys.Console` reads from the standard input handle (Windows `ReadFile` on
  the standard input handle; POSIX `read` on descriptor 0).
- Std.Platform: an explicit `StandardInput` value (no ambient global, D9) that
  implements the Std.IO `Reader` protocol, plus a line reader that yields byte
  lines (`Span[u8]`) into a caller-supplied buffer or `in:` storage. Text lines
  (`StringView`) need checked UTF-8 admission and come with UNICODE-001's Std
  use; this slice writes no UTF-8 validator and asserts no validity.
- End of input, short reads and a closed input handle are reported honestly.

## Out of scope

Terminal modes and raw keyboard input.

## Acceptance

- Piped input is read completely, including a last line without a newline and
  CRLF input on Windows.
- Empty input reports end of input at once.
- Bytes that are not valid UTF-8 are returned unchanged as byte lines.
- The same program behaves the same on Windows and in the Linux lane (SB4).

## Tests

Native tests that run an executable with piped input on both targets.

## Std use

None.

## Adoption list

None.

## Documents and ledgers to update

`std/platform-io.md`, `std/package-architecture.md`, `compiler/projection-interface.md`, `status/stdlib-capabilities.json`.

## Flagship use

The flagship reads its input from standard input when no file is given.

## As landed

- `Std.Sys.Console.ReadStandardInput` (Windows `ReadFile` on the standard input
  handle, broken pipe as end of input; POSIX `read` on descriptor 0 with `EINTR`
  retry).
- `Std.Platform.Input.Standard` conforms to `Std.IO.Reader` with
  `InputError { Unavailable, Native(i32) }` (decisions SI1, SI2).
- The line reader is `Std.IO.Buffered.LineReader`, a fixed-capacity byte line
  reader over any Reader, in a new package so that `Std.IO` stays
  dependency-free (decisions SI3, SI3b, SI5). Growth to the longest line waits
  for [OWNER-REPLACE-001](OWNER-REPLACE-001.md).
- bsum reads standard input for `-` and when no input is named (decision SI4).
- Structural tuples project under one package-independent identity (decision
  SI6); without it a consumer of Std.IO and Std.IO.Buffered failed BKI217.
- Pre-existing defect fixed in-slice: the Linux lane was broken on main, since
  every `bukc authority grant` in the container crashed with exit 139 reading
  an exited child's processor time (`ChildProcess.run`). The processor time is
  now optional and absent where the platform cannot report it after exit.
- Bugs found and filed: [SPLIT-RELATION-001](SPLIT-RELATION-001.md),
  [OWNER-REPLACE-001](OWNER-REPLACE-001.md), [VIEW-WRITE-001](VIEW-WRITE-001.md),
  [LOOP-CATCH-LOAN-001](LOOP-CATCH-LOAN-001.md) (lane C) and
  [NESTED-EXHAUSTIVE-001](NESTED-EXHAUSTIVE-001.md) (lane L2); List API gaps
  are noted in [DECL-CONTAINERS-001](DECL-CONTAINERS-001.md).
