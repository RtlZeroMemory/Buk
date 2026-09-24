# STRING-001: everyday text operations

| Field | Value |
| --- | --- |
| Lane | S |
| Minimum review tier | B |
| Depends on | TEXT-001; SCALAR-001 for `Rune` and SCALAR-PATTERN-001 for Rune patterns (cross-lane, see the roadmap table) |
| Unblocks | FLAGSHIP-001 text processing, JSON, PARSE-001 inputs |
| Decisions | P2, P5 |
| Profile | stdlib-core |
| Status | queued |

## Goal

`StringView`/`String` have the operations real tools use, as methods and not free
functions (today there are free functions such as `TextEquals(a, b)` in Kernel).

## Scope

- Views:
  - `Count` in bytes and `IsEmpty`;
  - `Find`/`Contains`/`StartsWith`/`EndsWith`;
  - `Split(separator)` as a lazy Iterator over views, and `Lines()` accepting
    `\n` and `\r\n`;
  - `Trim`/`TrimStart`/`TrimEnd` (ASCII whitespace; Unicode after the gate);
  - `Slice(range)` with UTF-8 boundary checking (fails or panics per the
    doctrine: decide and document);
  - `Runes()` iterator (UTF-8 decode) and `Bytes()`.
- Owned: `String.Create(capacity, in:)`, `Append(view)`, and
  `ToOwned(in:)` / `AsView()` (existing).
- Replace Kernel's free text functions with methods (greenfield: delete the free
  functions).

## Acceptance

- UTF-8 boundary cases (multi-byte, invalid boundary slice).
- Empty separators rejected.
- `Lines` handles a trailing newline and CRLF.
- Iterators are lending with the correct relation (views borrow the source; the
  borrow checker rejects mutating the source while a view is live).

## Tests

Corpus run cases; a borrow-negative fail case.

## Documents and ledgers to update

`std/text-unicode.md`, `std/foundation-api.md`, `status/stdlib-capabilities.json`.

## Flagship use

Line and field splitting.
