# BORROW-TYPED-EDGES-001: preserve callable conversions and typed control-flow edges

Implement supported callable refinements, semantic Never match arms and typed
Scope/MapError outcome edges through binding, HIR, MIR and native execution.
This is the third owner-reviewed PR in the borrow-core completion work.

## Contract and owners

The owner's Sol prompt 3 and shared `sol-pr-contract.md` define the finite
acceptance/admission matrix and sequential PR workflow. Canonical semantics:
[callables](../../language/callables.md), [types](../../language/types.md),
[control patterns](../../language/control-patterns.md),
[failure](../../language/failure.md), [async execution](../../language/async-execution.md),
[generics](../../language/generics-interfaces.md), and BF-G3/BF-G1C2 decisions.
Follow [fix-round hard rules](BORROW-FIX-ROUND-001.md).

Production owners: BodyBinding/PatternBinding/ExecutionBinding;
HirExpressionVerification/HirCallContracts; MirLowering and its outcome
specialization consumers; MirValueVerification; LlvmCallables. Std's
MapErrorIterator is evidence of the contract, not a workaround target.

## Required evidence

Preserve/reproduce the six named g1c2/g3c matrix programs, add semantic Never
arms in both orders, and execute their native outcomes. Add distinguishable
callable branch/catch oracles, Scope success/real failure observations,
MapError conversion and exactly-once item cleanup counters, narrow malformed
HIR/MIR controls, and source-present plus actual artifact-only consumers.
Retain #48/#49 ownership and loan controls. Record exact base/candidate
snapshots, classifications and changed verdicts; run one bounded final batch.
Obtain three independent reviews covering semantics, architecture and tests.

## Exclusions and delivery

No new conversion framework, bottom semantics, primitive, generic Send design,
failure-borrow relations, associated-type/MustDrop redesign, RR14, Box changes,
linker-symbol work, matrix artifact-only redesign or broad cleanup. One writer,
frozen worktree during execution, reviewed PR via `slice-pr`; owner merges.

Status: implemented in this PR; three independent reviews clear, final evidence complete.
Owner review and merge remain.
See the [repair evidence](../assessments/borrow-typed-edges-001/manifest.md).
