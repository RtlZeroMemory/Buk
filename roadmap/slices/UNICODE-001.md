# UNICODE-001: validated text admission, Rune and Grapheme iteration, ASCII algorithms

| Field | Value |
| --- | --- |
| Lane | S |
| Minimum review tier | B |
| Depends on | DECL-VIEWS-001 (StringView methods in Kernel; cross-lane, see the roadmap table); STRING-001; follows PARSE-001 in lane S |
| Unblocks | NATIVE-TEXT-001 (`StringView.FromBytes` admission; cross-lane, see the roadmap table), JSON string parsing, byte input decoding, Unicode-aware trimming and case folding |
| Decisions | SB1, P5 |
| Profile | stdlib-core |
| Status | queued |

## Goal

The text-admission and Unicode surface of [text and Unicode](../../std/text-unicode.md)
exists: `StringView.FromBytes(bytes): StringView fails Utf8Error`, `Rune` and
`Grapheme` iteration with indices, and ASCII and Unicode caseless algorithms,
bound to an explicit Unicode data identity.

## Why now

No slice owns `Utf8Error` today. Any program that reads bytes and treats them
as text needs checked admission, and the flagship reads files.

## Scope

- `Utf8Error` and `StringView.FromBytes`: validates one complete range exactly
  once, rejecting invalid leaders and continuations, overlong forms,
  surrogates, truncation and values above U+10FFFF.
- `Runes`/`RuneIndices`, `Graphemes`/`GraphemeIndices` (extended grapheme
  clusters with pinned Unicode data).
- ASCII case folding and comparison; Unicode case folding into a
  `StringBuilder` as the doc specifies.
- Unicode whitespace for `Trim` (STRING-001 ships ASCII).

## Out of scope

Locale-dependent behavior (globalization package).

## Acceptance

- The invalid-UTF-8 matrix is rejected with the right error position.
- Grapheme boundaries pass the Unicode test data for the pinned version.
- ASCII and Unicode caseless comparisons follow the doc's laws.

## Tests

Table-driven native tests; corpus run cases.

## Std use

Platform's `ToText` conversions and Json's string handling use `FromBytes`, and
STDIN-001's line reader gains text lines (`StringView`) on top of its byte
lines.

## Adoption list

None yet.

## Documents and ledgers to update

`std/text-unicode.md`, `status/stdlib-capabilities.json`.

## Flagship use

Decoding file contents as text.
