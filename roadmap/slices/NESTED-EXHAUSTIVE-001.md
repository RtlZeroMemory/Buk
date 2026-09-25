# NESTED-EXHAUSTIVE-001: exhaustiveness over nested case patterns

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C (pattern semantics) |
| Depends on | none |
| Unblocks | exhaustive matches over wrapped failures (`.Reader(.Unavailable)`), nested unions and Option/Result payloads |
| Decisions | P1 (correctness bugs first) |
| Profile | stdlib-core |
| Status | queued (correctness first, P1) |

## Goal

A `match` whose arms cover every case through nested case patterns is
exhaustive. [Control patterns](../../language/control-patterns.md) puts nested
cases in the pattern algebra, but coverage today looks only at the outer case,
so a complete nested match gets a false `SEM065 match is not exhaustive`.

## Why now

Found by STDIN-001: `catch { .Reader(.Unavailable) => …, .Reader(.Native(_)) =>
…, .TooLong => … }` over `LineError[InputError]` is rejected. The workaround, a
`_` arm, silently stops protecting the match when a case is added, which is
why this is a correctness item and not an ergonomic one.

## Problem and regression

No dependencies. The program must exit 42; today both matches are SEM065.

```buk
module Main;

union Inner { A, B(i32) }
union Outer[E] { Wrap(E), Other }
union Plain { Wrap(Inner), Other }

func G(value: Outer[Inner]): i32
{
    return match value { .Wrap(.A) => 1, .Wrap(.B(_)) => 2, .Other => 3, };
}

func P(value: Plain): i32
{
    return match value { .Wrap(.A) => 1, .Wrap(.B(_)) => 2, .Other => 3, };
}

export func Main(): i32
{
    return G(Outer[Inner].Wrap(Inner.B(3))) + P(Plain.Other) + 37;
}
```

## Scope

- Coverage becomes a usefulness check over the full pattern tree (cases,
  nested cases, tuples/products and, with SCALAR-PATTERN-001, scalar
  intervals). There is one coverage owner: nested case coverage composes with
  the interval coverage that SCALAR-PATTERN-001 introduces instead of adding a
  second checker.
- Missing coverage is reported once, naming an uncovered pattern
  (`.Wrap(.B(_))`); a redundant arm is reported as unreachable.
- The same rule applies to `catch` arms.

## Acceptance

- The program above exits 42 (corpus `run`).
- Dropping `.Wrap(.B(_))` is one SEM065 that names `.Wrap(.B(_))` (corpus `fail`).
- A duplicate `.Wrap(.A)` arm is one unreachable-arm diagnostic.
- Generic payloads (`Outer[Inner]`) and failure unions in `catch` behave the same.

## Flagship use

bsum's error reporting may match wrapped failures exhaustively.
