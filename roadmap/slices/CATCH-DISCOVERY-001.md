# CATCH-DISCOVERY-001: expression discovery sees `catch` expressions

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C (inference semantics) |
| Depends on | none |
| Unblocks | the full match and catch result join of delayed integer defaulting |
| Decisions | MJ1 (its documented limit) |
| Profile | stdlib-core |
| Status | landed |

## Goal

Local type discovery (`ExpressionInference`) types a `catch` expression as its
handled expression's success type (or its expected type), so a match arm that is
a `catch` supplies its anchor before the default batch, as
[delayed integer defaulting](../../language/inference.md#delayed-integer-defaulting--separate-semantic-amendment)
requires.

## Why now

Found by the MATCH-LITERAL-JOIN-001 review. Decision MJ1 takes a nominal arm
solved through the default batch (`Maybe.Some(0)`, Maybe[i32]) as the anchor
before an arm whose type is known only once bound, such as
`Wrap(count) catch { _ => .None, }` with `Wrap` returning `Maybe[usize]`. The
match is then rejected (SEM130) in either arm order, although the catch arm
fixes the type.

## Scope

- Discovery of `CatchExpression` in `ExpressionInference` (one owner; no
  binder-side special case), then drop MJ1's limit sentence and the matching
  sentence in `language/inference.md`.
- Coordinate with GENERIC-CATCH-ARGUMENT-001 (lane G), which changes how a
  `catch` argument reaches generic inference.

## Acceptance

- `tests/corpus/fail/match-join/defaulted-nominal-before-bound-arm.buk` becomes
  a `run` case: both orders build and the match is `Maybe[usize]`.
- The other `match-join` corpus cases are unchanged.

## Landed

Landed inside the [MATCH-LITERAL-JOIN-001](MATCH-LITERAL-JOIN-001.md) bundle
by the owner's directive (MJ5). `ExpressionInference` types a `catch` as its
handled expression's success type, else its first concretely typed non-Never
arm; the binder's catch operand join reuses that rule (one owner). MJ1's limit
is closed. Corpus: `run/match-join/defaulted-nominal-joins-catch-arm.buk`
(replacing the former fail case) and `catch-literal-joins-array-elements.buk`
(both element orders and a generic body); F#: the source-deleted consumer in
`PatternCoverageTests.fs`.
