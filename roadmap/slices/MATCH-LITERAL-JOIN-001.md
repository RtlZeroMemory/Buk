# MATCH-LITERAL-JOIN-001: integer literals in match arms join with their sibling arms

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C (inference semantics) |
| Depends on | none |
| Unblocks | ordinary value `match` over counts and sizes (FLAGSHIP-001); SYNTAX-ERGO-001's value `if`, whose branches "anchor exactly as match arms do" |
| Decisions | P1 (correctness bugs first) |
| Profile | stdlib-core |
| Status | landed |

## Goal

A value `match` whose first arm is an integer literal and whose later arm has a
concrete integer type takes that type, as
[delayed integer defaulting](../../language/inference.md#delayed-integer-defaulting--separate-semantic-amendment)
already specifies ("Source order and candidate enumeration cannot choose
different numeric types"). Today the result depends on arm order, and the
rejection carries a false exhaustiveness diagnostic.

## Why now

Found by FLAGSHIP-001 (bsum stage 0) in `EndLine`
(`dogfood/bsum/src/aggregate.buk`), which now carries an explicit
`let fields: usize` annotation as the workaround.

## Problem and regression

No dependencies are needed. The program must exit 42; today it is rejected
with `SEM065 match is not exhaustive` at the `match` and
`SEM014 operator operands must have the same type` at `delimiters + 1`.
Swapping the two arms (`.B` first) builds and exits 42.

```buk
module Main;

enum Mode { A, B }

func Count(mode: Mode, delimiters: usize): usize
{
    let fields = match mode
    {
        .A => 0,
        .B => delimiters + 1,
    };
    return fields;
}

export func Main(): i32
{
    if Count(Mode.B, 41) == 42 { return 42; }
    return 1;
}
```

## Scope

- Match-arm results take part in the region's integer-literal equations before
  the default batch, exactly as array elements do (`[0, byte]` is `[u8; 2]`).
- A genuine conflict (`.A => typedI32, .B => delimiters`) stays an exact type
  conflict, reported once at the arm, without the SEM065 cascade (see also
  DIAG-003 item 17, match-coverage cascades).
- The same join applies to `catch` arms that produce values.

## Acceptance

- The program above exits 42 in both arm orders (corpus `run` cases).
- `.A => 256` against a `u8` sibling is a literal range diagnostic; a typed
  `i32` against a `usize` sibling is one exact conflict diagnostic with no SEM065.
- `catch { _ => 0, }` on a `usize` call result types as `usize`.
- The bsum annotation in `dogfood/bsum/src/aggregate.buk` is removed.

## Flagship use

bsum's per-line field count in `EndLine`.

## Landed

Landed as one bundle with [NESTED-EXHAUSTIVE-001](NESTED-EXHAUSTIVE-001.md)
and, by the owner's directive (MJ5), the review-found defects
[CATCH-DISCOVERY-001](CATCH-DISCOVERY-001.md),
[LET-PATTERN-PARSE-001](LET-PATTERN-PARSE-001.md),
[BOX-PAYLOAD-BINDING-001](BOX-PAYLOAD-BINDING-001.md),
[MUSTDROP-PANIC-EDGE-001](MUSTDROP-PANIC-EDGE-001.md) and
[CLOSURE-TAKE-CAPTURE-PANIC-001](CLOSURE-TAKE-CAPTURE-PANIC-001.md) (decisions
MJ1–MJ6, NE1–NE4, LB1, MP1). Match and `catch` arm results join before integer
defaulting: the first arm with a concrete type anchors every arm in either
order, a conflicting arm is one SEM064 at that arm, and a failed arm value still
covers its pattern (DIAG-003 item 17). Corpus: `tests/corpus/run/match-join/`
and `tests/corpus/fail/match-join/`. bsum's `EndLine` annotation is gone and its
pain point 3 is closed. [NEVER-VALUE-001](NEVER-VALUE-001.md) and
[NEVER-COERCE-001](NEVER-COERCE-001.md) were part of the bundle and were dropped
together under its drop rule after the final review (MJ4, MJ5); they stay
queued in L2.
