# SCALAR-PATTERN-001: literal patterns for every integer width and Rune

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C |
| Depends on | SCALAR-001 |
| Unblocks | PARSE-001 (byte and Rune patterns), STRING-001 (Rune iteration and classification) |
| Decisions | SC8, SP1, SP2, SP3 |
| Profile | stdlib-core |
| Status | landed |

## Goal

`match` and `is` accept literal and range patterns for every ordinary integer
width and for `Rune`, including character and byte literals:

```buk
let kind = match byte
{
    b'0'..=b'9'               => .Digit,
    b'a'..=b'z' | b'A'..=b'Z' => .Letter,
    _                          => .Other,
};
```

## Why now

SCALAR-001 added i8, i16, isize, u64 and Rune plus the `'A'` and `b'A'`
literals. Integer patterns still bind only i32 subjects: `IntegerPattern` and
`IntegerRangePattern` in `src/Buk.Semantics/Binding/PatternBinding.fs` become
`BoundInt32Pattern` / `BoundInt32RangePattern`. The parser accepts only integer
tokens in pattern position. Parsing code (PARSE-001) and Rune classification
(STRING-001) need byte and Rune patterns. `language/control-patterns.md`
already shows the `b'0'..=b'9'` form as current design.

## Scope

- Pattern syntax accepts integer, Rune and byte literal tokens, and ranges
  between two literals of the subject's family (`..` exclusive, `..=` inclusive).
  Negative literal bounds for signed subjects.
- Binding checks each literal against the subject type with the same range
  rules as expressions: SEM006 for an out-of-range integer, SEM209 for an
  invalid character literal, a wrong-type diagnostic for a literal of the
  wrong family. Empty ranges are rejected.
- One width-generic bound, HIR, MIR and LLVM pattern form replaces the
  i32-only one (greenfield: delete `BoundInt32Pattern`/`BoundInt32RangePattern`
  and their HIR/MIR peers). Unsigned and Rune ranges compare unsigned; signed
  ranges compare signed.
- Exhaustiveness: integer and Rune subjects are open domains unless the arms
  cover the whole range. At least u8, i8 and bool-like full coverage must be
  recognised; wider types require a fallback arm. Overlapping or unreachable
  literal arms keep the existing diagnostics.
- Projection of generic bodies that contain the new patterns (source-free
  instantiation).

## Out of scope

Float patterns (FLOAT-001), string patterns, i128/u128 (SCALAR-002), pattern
alternatives such as the Goal's `b'a'..=b'z' | b'A'..=b'Z'`
([PATTERN-ALTERNATIVE-001](PATTERN-ALTERNATIVE-001.md), decision SP3).

## Acceptance

- Every width: literal and range arms at the minimum and maximum match; one
  past the bound is rejected with SEM006.
- `b'0'..=b'9'` over `u8` and `'a'..='z'` over `Rune` classify correctly,
  including the boundary characters.
- A u8 match that covers `0..=255` is exhaustive without a fallback; an i32
  match without a fallback is rejected.
- Mixing a Rune literal into a u8 match is rejected.
- Source-free generic use through `.bki`.

## Tests

Corpus run and fail cases under `tests/corpus/{run,fail}/scalars/`; HIR/MIR
verifier cases for forged pattern widths.

## Documents and ledgers to update

`language/control-patterns.md` (implemented subset), `language/types.md` if
needed, `status/language-capabilities.json` (`lang.complete-integers`
blocker).

## Flagship use

Byte classification in the flagship's parser.
