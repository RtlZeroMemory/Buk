# S14 review-closure correction

This report corrects the acceptance provenance for S14 without editing or
deleting the original S14 reports, receipt, attestation, or history.

## Published-candidate correction

The published candidate is `384b77fd171dc47b1c684af4c82b09560474fd5a`, based
on `8435aa33a972e04d3b48094584f1273c429523f9`. Its retained receipt and test
evidence are genuine, but the three published `final-recheck.md` files were
writer-authored summaries rather than independent reviewer reports. They are
therefore not strict three-review clearance for the published digest.

The original findings and later review messages remain preserved under
`.buk/product-workers/S14` and `.buk/product-workers/S14-REVIEW-CLOSURE`.
Historical clearance is not inherited by this closure.

## Closure findings and owner repairs

- The fresh review reproduced a valid plain `@move_only` residual union case
  crashing in MIR cleanup elaboration. `MirLowering` now admits a residual
  field without an exact cleanup owner only when the canonical transitive HIR
  cleanup walk proves that field has no nested cleanup obligation. Plain
  move-only fields remain ordinary ownership/storage-reclaim values, while a
  non-root `MustDrop` wrapper is rejected instead of entering an incomplete
  cleanup plan. The MIR lowering shape adapter now maps every unresolved or
  missing nested member to a blocking cleanup obligation while preserving
  known Copy leaves. SemanticCore and native regressions cover plain, mixed,
  transitive, unconstrained generic-wrapper, and concrete-copy residual cases.
- `Change` roots are now included in both canonical HIR and reconstructed MIR
  borrowed-local pattern facts, preserving borrowed pattern projections through
  the verifier boundary. HIR and MIR ownership-retirement facts subtract
  `Change` roots so valid strong reconstruction remains transferable.
- MIR cleanup placement now receives the actual semantic-generic parameter set
  instead of `Set.empty`, preserving generic authority at the malformed-MIR
  boundary. The direct MIR regression covers generic `Look` and `Change` roots,
  a forged projection rejection, and a concrete borrowed projection positive
  control.

The current candidate's focused checks pass: `BooleanTests` 86/86,
`MirVerifierTests` 60/60, the strong `Change` restoration theory 2/2, the
plain and mixed residual checks 1/1 each, the transitive-wrapper rejection
1/1, the unresolved generic-wrapper rejection 1/1, the concrete-copy
specialization control 1/1, and the direct semantic-generic authority check
1/1. These are
pre-publication checks; they do not replace the required strict S3 receipt.

The earlier projection, HIR trust-boundary, divergence, nonbinding-value, and
test-build findings were rechecked during closure. Sartre's unsupported
one-line P1 is not accepted as a finding because it supplied no reproducible
case and conflicts with the canonical all-exiting negative-body rule.

## Bounded status

This correction report is not itself publication clearance. Final clearance
requires three independent reports for the exact post-repair candidate, all
required lenses and standards, one successful `stdlib-core` S3 receipt, and a
clean harness publication. The closure remains Windows/x64-bounded; Linux and
fresh-machine claims are not implied. S15 remains held until those conditions
are met.
