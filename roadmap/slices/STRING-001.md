# STRING-001: everyday text operations

| Field | Value |
| --- | --- |
| Lane | S |
| Minimum review tier | B |
| Depends on | STD-KERNEL-001 (lane order); DECL-VIEWS-001 (StringView methods are declared in Kernel); SCALAR-PATTERN-001 (Rune patterns for iteration); CAPSULE-PRIVATE-DISPATCH-001 and the import-once part of COMPILER-CACHE-001 (capacity rule, SB15). The cross-lane items are in the roadmap table. |
| Unblocks | FLAGSHIP-001 text processing, JSON, PARSE-001 inputs |
| Decisions | P2, P5, SB1, SB15 |
| Profile | stdlib-core |
| Status | queued |

## Goal

`StringView`, `String` and `StringBuilder` have the operations real tools use,
with the names and contracts of [text and Unicode](../../std/text-unicode.md)
and the [foundation API](../../std/foundation-api.md). Operations are methods
declared with their types (SB1), never free functions.

## Why now

The flagship splits lines and fields. DECL-VIEWS-001 gives StringView a Std
declaration, so the operations can be ordinary Kernel source instead of new
intrinsics.

## Scope

- Views (`StringView`, declared in Std.Kernel):
  - `ByteLength` and `IsEmpty`. Text exposes `ByteLength`, never `Count` or
    `Length`;
  - `Find`, `Contains`, `StartsWith` and `EndsWith`;
  - `Split(separator)` as a lazy Iterator over views, and `Lines()` accepting
    `\n` and `\r\n`;
  - `Trim`, `TrimStart` and `TrimEnd` (ASCII whitespace; Unicode whitespace
    belongs to [UNICODE-001](UNICODE-001.md));
  - `SliceBytes(start, end): StringView fails TextBoundaryError`, a half-open
    byte range that fails unless the range and both scalar boundaries are valid;
  - `Runes()` (UTF-8 decode) and `AsBytes()`.
- Owned text (`String`, Std.Memory): String is immutable. It has
  `ByteLength`, `AsView`, `AsBytes`, `Clone` and the view operations above by
  forwarding to `AsView()`. Detaching a view uses `view.ToOwned(in: storage)`,
  whose conformance DECL-VIEWS-001 owns.
- Construction (`StringBuilder`, Std.Memory): `Create(capacity, in: storage)`,
  `Append(text)`, `AppendRune(rune)`, `ByteLength`, `AsView`, the consuming
  `Build(take self): String` (no copy) and `Abandon`. There is no `String.Append`.
- Thin generic shells over non-generic cores wherever the generic part is only
  dispatch (SB15).

## Out of scope

- Unicode segmentation, case mapping and Unicode whitespace
  ([UNICODE-001](UNICODE-001.md)).
- Formatted append (`AppendFormat`) and `String.Format` ([INTERP-001](INTERP-001.md)).

## Acceptance

- UTF-8 boundary cases: multi-byte text, and `SliceBytes` at an invalid scalar
  boundary fails with `TextBoundaryError`; an out-of-range byte index fails the
  same way.
- An empty separator is rejected.
- `Lines` handles a trailing newline and CRLF.
- Iterators are lending with the correct relation: views borrow the source, and
  the borrow checker rejects mutating the source while a view is live.
- A live `AsView` of a builder blocks `Append` and `Build` (borrow-negative).
- `Build` transfers the builder's storage without copying.

## Tests

Corpus run cases; borrow-negative fail cases.

## Std use

Replaces the byte loops in Std.Memory (`AppendText`) and the Platform text
conversions that walk bytes by hand with the new view operations.

## Adoption list

None yet. Stand-ins written before this slice for text operations are listed
here by the slice that writes them.

## Documents and ledgers to update

`std/text-unicode.md`, `std/foundation-api.md`, `status/stdlib-capabilities.json`.

## Flagship use

Line and field splitting.

Flagship feedback (FLAGSHIP-001, bsum pain point 17), for this slice and
DECL-VIEWS-001, which declares the view methods: view members must work on any
receiver expression. Today `"lines".ByteLength()` is rejected with
`SEM105 type has no constrained interface method 'ByteLength'` (the intrinsic
members bind only on a local). `StringView.FromBytes` (pain point 8) is owned
by UNICODE-001.
