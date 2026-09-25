# TEXT-DEBUG-001: Debug formatting and its escaping policy

| Field | Value |
| --- | --- |
| Lane | S |
| Minimum review tier | B |
| Depends on | TEXT-001 (landed); STD-KERNEL-001 (landed); MEMORY-SAFETY-001 (MS1: the next wave starts after it lands) |
| Unblocks | TEST-001 failure messages that show values unambiguously, DERIVE-001 `Debug` derive |
| Decisions | P2, P5; the escaping policy is decided in this slice's design gate |
| Profile | stdlib-core |
| Status | queued |

## Goal

`Debug` (declared in `std/foundation-api.md`) writes an unambiguous,
developer-facing presentation of a value to a `TextWriter`, following the
direct-sink design in `std/formatting.md`: no allocation, only the writer's
error escapes.

## Why now

TEXT-001 implemented `DisplayFormat`, which writes a value's canonical text.
Display of text is the text itself, so a failing test cannot tell `"a b"`
from `"a"` followed by `" b"`, or show control characters. `Debug` needs its
own escaping policy, which TEXT-001 left out on purpose.

## Scope

- Design gate (record the options and the recommendation in the decision log):
  - quoting of `StringView`/`String` and `Rune` (`"…"` and `'…'`);
  - the escape set. Recommended default: the SC3 source escape set (`\"`,
    `\'`, `\\`, `\n`, `\r`, `\t`, `\0`, `\u{h}`), so Debug text of a literal
    reads back as the same Buk literal. Every other control character and
    every non-printable scalar uses `\u{h}`, and printable non-ASCII stays
    literal;
  - integers and bool: the same text as Display, or with a width suffix
    (recommended: same as Display);
  - Option/Result/Rejected and user structs: whether Std writes them now or
    waits for the DERIVE-001 derive.
- `Debug` conformances for bool, every integer width, Rune, StringView and
  String (String Display landed with CAPSULE-PRIVATE-DISPATCH-001).
- A free `WriteDebugEscaped`-style helper only if the gate needs one; it
  becomes an interface default when DEFAULT-WITNESS-IDENTITY-001 lands.

## Out of scope

`$"{value:?}"` specifiers (INTERP-001), locale-aware output, pretty-printing
of nested structures with indentation.

## Acceptance

- Every escape in the chosen set, a lone control character, a combining mark,
  a 4-byte scalar and the empty string produce the exact expected text.
- Debug of a string literal reads back as the same literal.
- Sink errors propagate as the writer's error type.
- No allocation for Debug into `Output`.

## Tests

Corpus run cases with `expect-stdout` under `tests/corpus/run/text/`.

## Capacity (SB15)

Record numeric-policy session imports before and after. If the slice would take
the session above 85% of the import limit, it stops and waits for the capacity
rule's prerequisites (CAPSULE-PRIVATE-DISPATCH-001 and IMPORT-ONCE-001,
landed). Debug conformances follow SB15's thin-shell structure.

## Documents and ledgers to update

`std/formatting.md` (implemented subset), `std/foundation-api.md`,
`status/stdlib-capabilities.json` (row `std.text-output`).

## Flagship use

Flagship diagnostics that echo user input.

## Adoption

- TEXT-001's formatting cores take the caller's stack buffer
  (`SignedText(value, change buffer)`) to avoid the by-value receiver bug that
  VIEW-SELF-COPY-001 fixed (VS1: a Look receiver whose result borrows it is
  lent by reference). Move them to the natural shape: a small `FormattedText`
  value with a `Text(self): StringView` method.
