# COPY-BOUND-VIEW-READ-001: a Copy-bounded generic reads through a View

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (language semantics, HIR verification) |
| Depends on | GENERIC-COPY-BOUND-001 (landed; decision GC4) |
| Unblocks | generic span and view algorithms over `requires T: Copy` (a `Largest[T]` over `Span[T]`) |
| Decisions | GC4, P1 (an internal error on a valid program comes first), OG1 |
| Profile | stdlib-core |
| Status | landed (BORROW-STORY-001 slice B3) |

## Goal

A generic body whose type parameter carries `requires T: Copy` can copy a `T`
out of a view (a `Span[T]` element in a `for` loop, a `View[T]` read), exactly
as a concrete Copy type can. Today the binder admits the program, and the HIR
verifier then rejects it with an internal error.

## Reproduction

```buk
module Main;

func Last[T](values: Span[T], floor: T): T requires T: Copy
{
    var best = floor;
    for value in values { best = value; }
    return best;
}

export func Main(in storage: Allocator): i32
{
    var values = List[i32].Create(4) catch { _ => panic, };
    values.AddReserved(42);
    return Last(values.AsSpan(), 0);
}
```

The package depends on Std.Kernel (the `for` loop needs its Iterator protocol;
without the dependency the loop is SEM206). `bukc build` fails with `infrastructure: ConsumerVerification "HIR054 invalid
Copy read through View"`. The same function over `Span[i64]`, without the type
parameter, builds and returns 42. The binder accepted the program, so this is
an internal error on a valid program, not a user diagnostic.

## Likely owner

`HirExpressionVerification` (the `HirViewRead` case near
`src/Buk.Semantics/Hir/HirExpressionVerification.fs:1869`) checks
`dispositionCopy Set.empty payload`. The proven-Copy set is empty there, so a
type parameter proven Copy by its `requires T: Copy` bound (GC4) is not
recognized. The binder's check and the verifier's check must agree on one
proven-Copy fact. Thread the body's proven Copy bounds into this check (and
into any sibling `dispositionCopy Set.empty` call on a generic body) rather
than weakening the verifier. Check whether generic MIR has the same gap once
HIR accepts.

## Acceptance

| Case | Expected |
| --- | --- |
| The reproduction, source build | builds; exit 42 |
| The same generic in a library, used from a source-free consumer (capsule instantiation) | builds; exit 42 |
| A concrete `Span[i32]` loop and a `View[T]` read under `requires T: Copy` | builds and runs |
| The same body without `requires T: Copy` (unbound `T`) | still a user diagnostic (the GC4 borrow/copy rule), never HIR054 |
| A `@move_only` argument to the Copy-bounded generic | still rejected at the call |
| A forged HIR or capsule that copies an unbound `T` through a view | still rejected by the verifier |

Corpus cases for the run and fail rows; F# tests for the forged rows.

## Documents and ledgers to update

`status/language-capabilities.json` (remove the `lang.generics-static-interfaces`
blocker this slice owns; add evidence), `language/generics-interfaces.md` if the
rule text needs the view case stated.

## Adoption

`tools/generate-scale.ps1` (COMPILE-SCALE-001) works around this bug. Each
module emits its own concrete `Largest`/`Sum` over `Span[i64]` and calls the
generic `Larger` per element, instead of one generic
`Largest[T](values: Span[T]) requires T: Ord + Copy` in `Scale.Core`. Move
that helper back to the generic form in the core module. The change alters the
scaling corpus, so rerun `pwsh ./tools/buk.ps1 scale` and record the new
baseline next to the old one.

## Added by BORROW-AUDIT-001

H-21 of the [audit](../assessments/borrow-audit-2026-09.md): the same HIR054 through a `for` loop,
`func Sum[T](s: Span[T], zero: T): T requires T: Copy { var last = zero; for x in s { let y: T = x; last = y; } return last; }`
(valid; expected exit 42 over `[42; 4]`). The audit's census (section 9.1)
lists the 62 verifier sites that evaluate Copy under an empty bound; the ones
this slice does not reach go to BORROW-OWNERS-005.

Runs as [BORROW-STORY-001](BORROW-STORY-001.md) slice B3.

## Closed by

BORROW-STORY-001 slice B3 (`3d690cd4`, hole H-21). The follow-up MIR018 (a Copy-bounded field read through a view of a generic struct) no longer reproduces on `9d2d934c` (probe in the [borrow backlog](../assessments/borrow-backlog-2026-09.md)).
