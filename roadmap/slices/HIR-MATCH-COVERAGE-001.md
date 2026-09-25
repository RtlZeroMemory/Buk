# HIR-MATCH-COVERAGE-001: the HIR verifier re-proves match coverage

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (verifier and projection trust) |
| Depends on | none |
| Unblocks | trusted source-free matches over unions and nested patterns |
| Decisions | SP2 |
| Profile | stdlib-core |
| Status | queued |

## Goal

A `match` that reaches MIR lowering without an unconditioned fallback lowers its
last failed test to an unreachable edge. The binder proves coverage for source,
but a rehydrated generic capsule is admitted by the HIR verifier alone. The HIR
verifier must therefore re-prove coverage for every match it admits, so a forged
capsule cannot turn a missing case into undefined behavior.

## Why now

SCALAR-PATTERN-001 (decision SP2) made scalar matches exhaustive without a
fallback and added the scalar part of this check to the HIR verifier (HIR085).
Case, Boolean, tuple and product coverage is still proven only by the binder:
a rehashed capsule that drops a union case arm, or rewrites a Boolean arm, is
admitted and reaches `MirUnreachable` for the missing value. This is a
pre-existing class found in the SCALAR-PATTERN-001 review.

## Scope

- One coverage owner shared by the binder and the HIR verifier (cases, Booleans,
  products, tuples, scalar intervals, nested patterns), so the verifier and the
  binder cannot disagree. The owner exists: NESTED-EXHAUSTIVE-001 added
  `PatternCoverage` (`src/Buk.Semantics/PatternCoverage.fs`), a type-directed
  usefulness check that the binder uses for SEM062/SEM065 and HIR085 uses for
  its scalar re-proof (`PatternCoverage.scalarSpace`). This slice gives the
  verifier a space function built from the HIR type definitions (the binder's
  `PatternCoverage.definitionSpace` reads semantic definitions) and calls
  `PatternCoverage.missing` for every match, not a second algorithm.
- The HIR verifier rejects a match without an unconditioned fallback whose
  unconditioned arms do not cover the subject; conditioned arms never count.
- Hostile projection tests: a rehashed capsule that removes a case arm, flips a
  Boolean arm, narrows a product/tuple arm, or drops or narrows a nested payload
  arm (for example removes `.Wrap(.B(_))` from a match that is exhaustive only
  through nested cases) is refused at the consumer. Since NESTED-EXHAUSTIVE-001,
  such nested matches lower without a fallback, so the binder alone guards their
  unreachable edge until this slice lands.

## Out of scope

New source diagnostics (the binder's SEM065/SEM062 are unchanged).

## Acceptance

- Every forged-capsule mutation above is refused; the unforged capsule loads.
- All first-party matches (lib, dogfood, corpus) still verify.

## Tests

`tests/Buk.Tests/ProjectionHostileTests.fs` and HIR verifier cases.

## Documents and ledgers to update

`compiler/projection-interface.md` (verification of capsule bodies),
`status/compiler-architecture.json` if a module moves.
