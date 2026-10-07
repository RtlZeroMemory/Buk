# PATTERN-ALTERNATIVE-001: pattern alternatives

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C (pattern semantics) |
| Depends on | none (after MATCH-LITERAL-JOIN-001 in lane L2) |
| Unblocks | compact byte and Rune classification in PARSE-001, STRING-001 and the flagship (they do not wait for it) |
| Decisions | SP3 |
| Profile | stdlib-core |
| Status | implemented candidate; focused evidence, tier C review and S3 pending |

## Goal

`match` and `is` accept left-associative pattern alternatives, as
[control flow and patterns](../../language/control-patterns.md) already
specifies:

```buk
let kind = match byte
{
    b'0'..=b'9'               => .Digit,
    b'a'..=b'z' | b'A'..=b'Z' => .Letter,
    _                          => .Other,
};
```

## Why now

SCALAR-PATTERN-001 made byte, Rune and every integer width usable in literal
and range patterns, but the parser has no alternative production, so a class
of several ranges takes one arm per range. The split is recorded as decision
SP3: alternatives concern every pattern kind, not only scalars.

## Scope

- Syntax: `pattern | pattern` below `name @ pattern` in pattern precedence,
  left-associative, in match arms, `is`, `is not` and nested positions (case
  payloads, tuple and product fields).
- Binding: every alternative introduces the same names with the same binding
  modes (`take` or not) and compatible types; a mismatch is a diagnostic
  naming the missing or differing binding. Alternatives with bindings follow
  the ownership rules of the language document (an unmatched alternative may
  carry residual obligations; no implicit take).
- Coverage: an alternative contributes the union of its members to
  exhaustiveness (cases, Booleans and the scalar interval coverage of SP2). An
  alternative member already covered by earlier unconditioned arms or by an
  earlier member of the same alternative is unreachable (SEM062).
- One HIR form for alternatives, verified by the HIR verifier, projected in
  generic bodies (source-free instantiation) and lowered to MIR branches with
  one evaluation of the subject.
- Migrate first-party one-arm-per-member rewrites to alternatives, including
  the byte classification in `dogfood/bsum` (`Accept` and `IsDelimiter` in
  `src/aggregate.buk`) where an alternative reads better.

## Out of scope

Binding patterns `name @ pattern` if they are not yet implemented (they get
their own slice), or-patterns inside `for` loop patterns (loop patterns stay
irrefutable).

## Acceptance

- Scalar, Boolean, case, tuple and product alternatives select the right arm,
  at top level and nested.
- Alternatives that bind the same names in every member run; a missing name,
  a differing `take` mode or an incompatible type is rejected.
- A u8 match covered by alternatives is exhaustive without a fallback; an
  alternative member covered earlier is SEM062.
- The subject is evaluated once; cleanup and ownership of bound payloads are
  unchanged across members.
- Source-free generic use through `.bki`; forged HIR alternatives with
  mismatched bindings are rejected by the verifier.

## Tests

Corpus run and fail cases under `tests/corpus/{run,fail}/patterns/`; HIR
verifier and projection cases.

## Documents and ledgers to update

`language/control-patterns.md` (implemented subset),
`status/language-capabilities.json`.

## Flagship use

Byte classification in `dogfood/bsum`.
