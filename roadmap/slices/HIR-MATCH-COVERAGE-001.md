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
  products, tuples, scalar intervals; nested patterns once NESTED-EXHAUSTIVE-001
  lands), so the verifier and the binder cannot disagree. The binder's coverage
  and the HIR re-proof are one algorithm in one shared module, never two
  implementations; the scalar part already is (`ScalarPattern.covers` and
  `ScalarPattern.exhausts` in `src/Buk.Semantics/SemanticModel.fs`, used by the
  binder and by HIR085).
- The HIR verifier rejects a match without an unconditioned fallback whose
  unconditioned arms do not cover the subject; conditioned arms never count.
- Hostile projection tests: a rehashed capsule that removes a case arm, flips a
  Boolean arm or narrows a product/tuple arm is refused at the consumer.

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
