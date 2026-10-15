# TEXT-DEBUG-001: Debug formatting and its escaping policy

| Field | Value |
| --- | --- |
| Lane | S |
| Minimum review tier | B |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; TEXT-001 (landed); STD-KERNEL-001 (landed) |
| Unblocks | STD-CORE-001 M1 (failure rendering and Expect messages; TEST-001 is absorbed there); DERIVE-002's Debug derive (DERIVE-001 landed without it) |
| Decisions | OD7 (owner ruling, 2026-09-25, amendment 6: the Debug policy and deterministic escaping), OG1, SC3, P2, P5 |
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

## Decided policy (OD7)

The owner chose option (a) on 25 September 2026, with amendment 6:

- **Quoting.** `StringView` and `String` are written in double quotes
  (`"…"`), `Rune` in single quotes (`'…'`).
- **Round trip, text and Rune only.** Debug text of a `StringView`, `String`
  or `Rune`, parsed as a Buk string or Rune literal, yields the same value
  byte for byte. Debug makes no round-trip claim for other types: an integer's
  Debug text is its Display text (`5` does not say whether it was a `u8` or an
  `i64`), and bool is `true`/`false`.
- **Deterministic escaping.** Each scalar has exactly one written form, and
  the rule consults no Unicode data tables, so the output is the same on every
  toolchain and Unicode version:
  1. U+005C `\` is always written `\\`.
  2. In a string, U+0022 `"` is written `\"` and U+0027 `'` is written
     literally. In a Rune, U+0027 is written `\'` and U+0022 literally.
  3. U+0000 is `\0`, U+0009 `\t`, U+000A `\n`, U+000D `\r`.
  4. Every other scalar in these fixed sets is written `\u{h}`, with `h` the
     scalar value in lowercase hexadecimal without leading zeros (`\u{7}`,
     `\u{7f}`, `\u{200b}`):
     - the other C0 controls U+0001–U+0008, U+000B, U+000C, U+000E–U+001F;
     - DEL U+007F and the C1 controls U+0080–U+009F;
     - the invisible and bidirectional format scalars U+00AD, U+061C, U+180E,
       U+200B–U+200F, U+2028–U+202E, U+2060–U+2064, U+2066–U+206F, U+FEFF
       and U+FFF9–U+FFFB.
  5. Every other scalar, including printable non-ASCII, combining marks and
     4-byte scalars, is written literally as its UTF-8 bytes.
- **Integers and bool** write the same text as Display.
- **Option, Result, Rejected and user structs** wait for the DERIVE-001
  derive; Std does not hand-write them now.

## Scope

- `Debug` conformances for bool, every integer width, Rune, StringView and
  String (String Display landed with CAPSULE-PRIVATE-DISPATCH-001), following
  the policy above.
- One non-generic escaping core shared by the text and Rune conformances
  (SB15 thin shells); a free `WriteDebugEscaped`-style helper only if the
  implementation needs one, becoming an interface default when
  DEFAULT-WITNESS-IDENTITY-001 lands.

## Out of scope

`$"{value:?}"` specifiers (INTERP-001), locale-aware output, pretty-printing
of nested structures with indentation.

## Acceptance

Each row is a corpus `run` case with `expect-stdout`, executed natively.

| Input | Expected Debug text |
| --- | --- |
| empty string | `""` |
| `"a b"` | `"a b"` |
| a string holding U+0022, U+0027 and U+005C, in that order | `"\"'\\"` |
| Rune U+0027, Rune U+0022, Rune U+005C | `'\''`, `'"'`, `'\\'` |
| U+0000, U+0009, U+000A, U+000D in a string | `\0`, `\t`, `\n`, `\r` |
| a lone C0 control (U+0007), U+001F, DEL U+007F, a C1 control (U+0085) | `\u{7}`, `\u{1f}`, `\u{7f}`, `\u{85}` |
| one scalar from each fixed format range (U+00AD, U+061C, U+180E, U+200B, U+2028, U+202E, U+2060, U+2066, U+FEFF, U+FFF9) | `\u{ad}`, `\u{61c}`, `\u{180e}`, `\u{200b}`, `\u{2028}`, `\u{202e}`, `\u{2060}`, `\u{2066}`, `\u{feff}`, `\u{fff9}` |
| the scalars just outside those ranges (U+200A, U+2010, U+2065, U+2070, U+FFFC) | written literally |
| printable non-ASCII (`é`), a combining mark (U+0301 after `e`), a 4-byte scalar (U+1F600) | written literally |
| integers of every width, including the minimum of each signed width, and bool | the same text as Display |

- **Round trip:** for a set of strings and Runes covering every class above,
  the Debug text, compiled back as a Buk literal in a generated corpus case,
  yields the same value (compared byte for byte for strings, by scalar for
  Runes).
- Sink errors propagate as the writer's error type (a failing test writer).
- No allocation for Debug into `Output` (a `noalloc` caller where the route
  allows it, otherwise the allocation-count harness).

## Tests

Corpus run cases with `expect-stdout` under `tests/corpus/run/text/`.

## Capacity (SB15)

Record numeric-policy session imports before and after. If the slice would take
the session above 85% of the import limit, it stops and waits for the capacity
rule's prerequisites (CAPSULE-PRIVATE-DISPATCH-001 and IMPORT-ONCE-001,
landed). Debug conformances follow SB15's thin-shell structure.

## Documents and ledgers to update

`std/formatting.md` (the policy is stated as accepted design by
OWNER-RULINGS-001; move Debug into the implemented subset only with executed
evidence), `std/foundation-api.md`,
`status/stdlib-capabilities.json` (row `std.text-output`).

## Flagship use

Flagship diagnostics that echo user input.

## Adoption

- TEXT-001's formatting cores take the caller's stack buffer
  (`SignedText(value, change buffer)`) to avoid the by-value receiver bug that
  VIEW-SELF-COPY-001 fixed (VS1: a Look receiver whose result borrows it is
  lent by reference). Move them to the natural shape: a small `FormattedText`
  value with a `Text(self): StringView` method.
