# HIR-COLLAPSE-001: one semantic tree instead of two

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C |
| Depends on | VERIFY-CONSOLIDATE-001 |
| Unblocks | cheaper feature slices; BINDER-SPLIT-001 |
| Decisions | P2 |
| Profile | stdlib-core |
| Status | queued (design gate) |

> **Programme (proposed, BORROW-FINAL-PLAN-001):** Dependency note (BORROW-FINAL-PLAN-001): proposed FN6 retires VERIFY-CONSOLIDATE-001 from the lane order and repoints this slice's dependency to PERF-VERIFY-001 (landed); until FN6 ratifies, the header dependency stands.

## Goal

Stop maintaining the bound tree and HIR as parallel structures. Today
`BoundExpressionKind` and `HirExpressionKind` have the same 44 cases
(in `src/Buk.Semantics/SemanticModel.fs` and `src/Buk.Semantics/Hir/HirModel.fs`),
HIR production is 1.7K lines and HIR verification is about 17K lines.

## Design gate

Choose one:
- **(a)** Delete HIR and make MIR lowering consume the bound tree, keeping HIR's
  admission facts as bound-tree annotations checked once.
- **(b)** Make HIR a genuinely lowered IR (desugared control, explicit
  temporaries, explicit cleanup/obligation operations, explicit conversions) so
  its verifier checks something the bound tree does not already guarantee.

Recommendation: (b) only if MIR lowering gets materially simpler; otherwise (a).
Measure lines and feature cost on a sample change (for example: what would
SYNTAX-ERGO-001's value `if` touch under each option).

## Acceptance

- All tests pass.
- Net line reduction is reported.
- The phase-forgery tests are re-targeted to the surviving boundary.

## Documents and ledgers to update

`compiler/hir.md`, `compiler/architecture.md`, `status/compiler-architecture.json`.

## Meta portable-body decision

The design gate must name the single portable verified-body owner shared by
generic capsules and compile-time companions, and its per-function MIR lowering
boundary. META-EVAL-001 waits for that decision; META-COMPANION-001 supplies the
actual companion implementation/tests. Do not retain a redundant IR just because
an older Meta document named it.
