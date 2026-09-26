# PARSE-001: number parsing and float formatting

| Field | Value |
| --- | --- |
| Lane | S |
| Minimum review tier | B |
| Depends on | TEXT-001 (landed); SCALAR-PATTERN-001 (landed) for byte and Rune literal patterns; IMPORTED-STATIC-MEMBER-001 (landed in MEMBER-RESOLUTION-001; `<int>.Parse` is a static member reached across packages); MEMBER-RESOLUTION-002 (landed; a builtin-head conformance member is a candidate without an import of its interface only with on-demand admission, MR5); CAPSULE-PRIVATE-DISPATCH-001 and IMPORT-ONCE-001 (landed) (capacity rule, SB15); FLOAT-001 for the float half (split into a follow-up spec if FLOAT-001 is late). The cross-lane items are in the roadmap table. |
| Unblocks | argument/config parsing, JSON numbers, FLAGSHIP-001 input handling |
| Decisions | P2, P5, SB15 |
| Profile | stdlib-core |
| Status | queued |

## Goal

Parse integers and floats from text and format floats, all in Buk, exactly and
without allocation.

## Scope

- `<int>.Parse(text: StringView): T fails NumberParseError`:
  - optional sign (signed types), decimal digits and `_` separators (decide in
    the gate);
  - `ParseRadix(text, radix)`;
  - errors `Empty`, `InvalidDigit(index)`, `OutOfRange`.
- Float parsing with a correct algorithm (Eisel-Lemire fast path plus big-decimal
  fallback) that returns the correctly rounded value, plus `inf`/`nan` spellings
  if the gate admits them.
- Float formatting: shortest round-trip (Ryu or Grisu-exact/Dragon4 fallback)
  and fixed precision (`Format` with precision).

## Open question for the design gate

Does generic numeric code (`Parse[T]`, `Sum`) need designed numeric-category
interfaces (for example "unsigned integer" or "integer"), or do `From`/`TryFrom`
bounds suffice? TEXT-001's `Hex[T](take value: T) requires u64: From[T]` uses a
conversion bound on purpose, so that no category hierarchy starts by accident.
Decide the question here, with its own decision entry.

## Acceptance

- Integer parse at every width boundary.
- Invalid inputs are rejected with the right error and index.
- Float parse matches the correctly rounded result on a corpus of hard cases
  (halfway cases, subnormals, 17-digit values), and formatting round-trips.

## Tests

Table-driven native tests; corpus run cases.

## Std use

Std's own digit loops (for example argument and environment parsing in
Std.Platform, and Json numbers) use the parsers.

## Adoption list

None yet.

## Documents and ledgers to update

`std/text-unicode.md` / `std/formatting.md`, `status/stdlib-capabilities.json`.

## Flagship use

Parsing numeric input fields.
