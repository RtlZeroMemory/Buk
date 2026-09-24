# TEXT-001: text writers and number-to-text

| Field | Value |
| --- | --- |
| Lane | S |
| Minimum review tier | B (C if compiler files change) |
| Depends on | IFACE-GENERIC-001 (generic interface methods), IFACE-GENERIC-002 (generic-slot conformances through intermediate libraries); SCALAR-001 adds `u64`/`i8`/`i16` formatters when it lands |
| Unblocks | INTERP-001, TEST-001 messages, PARSE-001 round trips, fallible `Main` error text, FLAGSHIP-001 output |
| Decisions | P2, P5 |
| Profile | stdlib-core |
| Status | queued |

## Goal

Buk programs can print numbers and compose text output without allocation,
following the direct-sink design in `std/formatting.md`
(`TextWriter`, `DisplayFormat`, `Debug`).

## Why now

Std cannot turn an integer into text. `Output.WriteBoolean` is the only typed
printer, and Weave prints node ids with an 8-way `if` ladder
(`WriteNode` in `dogfood/Weave/src/main.buk`).

## Scope (Buk code in `lib/`, no compiler change expected)

- `TextWriter` interface: `Write(change self, text: StringView) fails Self.Error`,
  plus a `WriteByte`/`WriteRune` convenience if cheap.
- `DisplayFormat` interface: `Format[W](self, change writer: W) fails W.Error requires W: TextWriter`.
  Adjust the exact spelling to the Std standard and `std/formatting.md`.
- Implementations:
  - `bool`, all admitted integers (decimal; radix 16 and 2 through named
    functions such as `Hex(value)`), `StringView`, and Std text owners;
  - integer formatting uses a fixed stack buffer (`[u8; N]`) with no allocation.
- `Output`/`ErrorOutput` implement `TextWriter`; add `WriteLine`.
- `StringBuilder` implements `TextWriter` (growth uses captured storage).
- Tests: every integer boundary (MIN/MAX per width) formats correctly; radix
  variants.

## Out of scope

`$"…"` compiler lowering (INTERP-001), floats (PARSE-001 after FLOAT-001),
locale-aware formatting.

## Acceptance

- Printing `i32.MIN`, `i64.MIN`, `usize.MAX` and zero gives the exact expected
  stdout.
- No allocation for Output writes; a noalloc fact is published where applicable.
- Sink errors propagate as the writer's error type.
- A StringBuilder writer accumulates and `Build` returns the text.

## Tests

Corpus run cases with `expect-stdout`; Kernel/Memory native tests.

## Documents and ledgers to update

`std/formatting.md` (the implemented subset), `std/foundation-api.md`,
`status/stdlib-capabilities.json` (row `std.text-output`).

## Flagship use

All flagship output. Rewrite Weave's `WriteNode` ladder.
