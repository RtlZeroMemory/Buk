# BORROW-BASELINE-SOLVER-EVIDENCE-001

Member of [BORROW-BASELINE-001](BORROW-BASELINE-001.md), T1.5 and T1.8.
Provisional implementation is authorized by BR8–BR13 on fetched main
`f542889c50698bcf42873b74bb2dd5ba39918eeb`; authoritative replay, review,
measurements, S3 and landing depend on PERF-PARALLEL-001. Minimum review tier C.

This member populates every live RelationInput field in 100 deterministic
bounded seeds. Each clear-one-field solve must change both a named semantic
observable and its complete-solution hash. The resume policy is perturbed
explicitly because a scalar has no empty value. Every access case and loan kind
is present in every seed. Eight FN4 production-dead fields remain empty.
Historical t3-7/t4-4 own their original seeded algorithm; the new
`borrow-baseline-live.json` fixture owns this distinct T1.5 input contract.

Raw C04/C05/C06/C07/C09 tests pin current behavior and their true controls,
including C04's KeyNotFoundException and C09's shape/work with no time gate.
Pinned C05 kill-at-write/divergent-kill and C20 place-cleanup source experiments
collect actual lowering, input, liveness, access/cleanup and admission facts.
The only permitted outcomes are producible, unproducible and unresolved;
unproducible needs an affirmative invariant covering the relevant producers.
No missing witness or runtime non-detection proves safety.

BR14 authorizes one production delta: extract the existing RelationInput
construction into internal `BorrowSolve.relationInput`, consumed once at the
same conditional solve boundary. The input remains owned by BorrowSolve.
Relations, checks and verdicts are unchanged. Tests call the existing collected,
forwarded, export-checked access producers; they do not inject a raw input into
a production admission. The existing Paranoid admission remains an independent
prerequisite for attributing a produced unsafe shape to an accepted program.

Executed provisionally: 146/146 settled raw/DenseParity/experiment focus;
complete phase recorder repair replayed only the eight changed experiments,
8/8. Member check passed. C05/C20 unsafe production reach remains unresolved;
the materialized callable-local sibling independently reports CodegenReady
MIR051. Exact execution trees/images and every open predicate are retained in
the member assessment; no source-level unsoundness or unreachability clearance
is inferred from a passing probe test.

Owners: [borrow solver](../../compiler/borrow-solver.md),
[borrowing](../../language/borrowing.md),
[final plan](../borrow-final-plan.md),
[retained probes](../assessments/borrow-final-plan-001/probes.md).
The [assessment](../assessments/borrow-baseline-solver-evidence-001/README.md)
and [matrix](../assessments/borrow-baseline-solver-evidence-001/completion-matrix.md)
retain provisional evidence and every outstanding post-performance obligation.

Acceptance: focused DenseParity/BorrowRelation/experiment tests and member
check pass under the coordinator's host lease; every field has semantic
sensitivity, raw probes have exact controls, experiments end in a stated
classification backed by phase facts. INT owns the combined affected test run,
final reviews/S3 and reconciliation. No member full suite/S3, verdict fix,
fuzz/Std/status/decision change or publication is authorized.
