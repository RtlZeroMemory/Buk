# TEXT-001: text writers and number-to-text

| Field | Value |
| --- | --- |
| Lane | S |
| Minimum review tier | B (C if compiler files change) |
| Depends on | [IFACE-GENERIC-001](IFACE-GENERIC-001.md) (generic interface methods), [IFACE-GENERIC-002](IFACE-GENERIC-002.md) (generic-slot conformances through intermediate libraries), SCALAR-001 (all integer widths) |
| Unblocks | INTERP-001, TEST-001 messages, PARSE-001 round trips, fallible `Main` error text, FLAGSHIP-001 output |
| Decisions | P2, P5, T1, T2, T3, T4, T5 |
| Profile | stdlib-core |
| Status | landed |

## Outcome

Landed: `TextWriter` (one `Write`), `WriteRune`, `DisplayFormat` for bool,
StringView, Rune and all ten integer widths, `Hex`/`Binary`
(decisions T1, T2), a non-generic formatting core with thin generic shells
(T4), `Output`/`ErrorOutput`/`StringBuilder` as text sinks, `WriteLine`,
Weave's `WriteNode` through `WriteRune`, and the deletion of
`Output.WriteBoolean` (decision T3). T2 also repaired the compiler owner so
that `u64.From(take value)` in a generic body binds through an in-scope
`u64: From[T]` (or `TryFrom`) bound.

Deferred, each with its owner:

- `conform String to DisplayFormat` in Std.Memory:
  [CAPSULE-PRIVATE-DISPATCH-001](CAPSULE-PRIVATE-DISPATCH-001.md). When a
  library conforms its own type to an imported interface with a generic
  method, a consumer that does not import that interface fails with an
  internal error (`HIR023 invalid generic type application metadata`); with
  String Display every Std.Memory user would need to import `DisplayFormat`.

- The natural `FormattedText.Text()` method shape for the formatting cores:
  [VIEW-SELF-COPY-001](VIEW-SELF-COPY-001.md). A method returning a view of
  a by-value `self` miscompiles today, so the cores take the caller's buffer.
- `noalloc` through generic writers and Rift's move to `DisplayFormat`:
  [GENERIC-EFFECT-001](GENERIC-EFFECT-001.md) (decision GE1). Rift writes its
  two fixed JSON documents directly until then.
- `WriteRune` and later convenience writers as `TextWriter` defaults:
  [DEFAULT-WITNESS-IDENTITY-001](DEFAULT-WITNESS-IDENTITY-001.md).
- `Debug` and its escaping policy: [TEXT-DEBUG-001](TEXT-DEBUG-001.md).
- Format expressions: [INTERP-001](INTERP-001.md).

Import-budget measurements (2026-09-24; strict numeric-policy qualification
of `lib/` after the Std grants, limit 134,217,728 bytes).

Final, with the landed [IFACE-GENERIC-002](IFACE-GENERIC-002.md) compiler:

| Library | Session imports |
| --- | --- |
| Baseline (origin/main before TEXT-001) | 78,354,814 (58.4%) |
| TEXT-001 as landed (without String Display) | 99,128,198 (73.9%) |
| TEXT-001 with String Display (not landed, see Deferred) | 100,705,484 (75.0%) |

Structure comparison, measured earlier against the IFACE-GENERIC-002 branch
(Kernel-only application for the `.bki` sizes, no String Display):

| Structure | Kernel.bki | Session imports | Display member capsule |
| --- | --- | --- | --- |
| Baseline (before TEXT-001) | 566 KB | 62,485,976 (46.6%) | — |
| Generic writers inside each member | 1,023 KB | 101.8 MB (75.9%) | about 27.6 KB |
| T4: non-generic cores, thin shells | 927 KB | 93,616,386 (69.8%) | about 20 KB |

With T4 the shells sit at the compiler's floor: bool's Display (no helper)
is 19.5 KB and StringView's (`W.Write(change writer, self)`) is 14.5 KB;
`WriteRune` is 10.6 KB and `Hex`/`Binary` 3.9 KB each. The remaining cost is
capsule encoding and sibling type applications (CAPSULE-PRIVATE-DISPATCH-001)
and per-qualification re-imports (COMPILER-CACHE-001). Further Std slices
that add generic code wait for [CAPSULE-PRIVATE-DISPATCH-001](CAPSULE-PRIVATE-DISPATCH-001.md)
(capsule sharing, CP2) and the COMPILER-CACHE-001 import-once item.

Acceptance status: the exact-stdout cells, sink-error propagation and the
builder cell are met. "No allocation for Output writes" is met for the console
routes (`Write`, `WriteLine`, run under `[noalloc]`); through a generic writer
it is not, and such a `[noalloc]` body currently fails with an internal
verifier error (GENERIC-EFFECT-001). A rejected `Hex(value)` reports SEM095
without a source location when the callee is imported; anchoring it belongs to
[DIAG-003](DIAG-003.md).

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
