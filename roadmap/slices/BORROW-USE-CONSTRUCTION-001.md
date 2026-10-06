# BORROW-USE-CONSTRUCTION-001

Status: implemented in this PR on PR57 base
`50b2396920a1473db36e40fa15c11174cfd71b37`; not landed.
Executed implementation head:
`a935cbe85707ee76079a0a50e244b5eb0818e8b1`.
[Evidence and independent reviews](../assessments/borrow-use-construction-001/README.md).

Repair the finite construction/use-return prerequisite found by
BORROW-QUALIFICATION-001. Canonical contracts are
[ownership](../../language/ownership.md),
[control and patterns](../../language/control-patterns.md),
[typed failure](../../language/failure.md) and
[source ergonomics](../../language/source-ergonomics.md).

## Finite manifest

1. Nested product initialization of `use`, followed by a fresh product return:
   the preserved G6 `n10` program must execute 42. Successful acquisition arms
   one cleanup; nested claims and backing retire exactly once at their boundary.
2. Match initialization of `use` followed by `return take`:
   the preserved G6 `p23` program must execute 142. Both selected branches keep
   ownership, successful initialization precedes registration, and explicit
   transfer disarms the registration without finalizing the returned owner.
3. Wildcard match result returning an active `use` without consuming transfer:
   the preserved G6 wildcard program must receive located SEM120 with explicit
   take advice, retaining HIR047 as an independent malformed-input invariant.

Direct siblings cover direct/nested constructors, both match branches, direct
and nested active-use escape versus explicit take/whole-match transfer, and
controlled exits during initialization, observing subjects/guards and Copy
components with fresh claims. Instrumented native tests observe
cleanup and backing balance, beyond the original exit oracles. Generic or
published-artifact coverage is required where the repair crosses that boundary.

Producer owners: BodyBinding ordinary transfer/use/return/match binding,
BoundFlow retained-result ownership, ConstructionBinding and existing bound/HIR
normalization. Consumers:
HirLowering, HirExpressionVerification and HirOwnershipVerification, then MIR
cleanup lowering. Trace the malformed producer before changing admission.
Do not weaken verification, add an implicit disarm or a parallel construction
route, or change settled local/storage move semantics.

Exclude i18 layout (qualification), LNK006 (CALLABLE-THUNK-LINK-001), new failure
relations, nested storage, generic Send, View writes, affine precision and
escaping closure support. No full suite or generated triples. Preserve the exact
saved qualification baseline and supplement only new/changed inputs on the
preserved base compiler. Review with three independent semantic, architecture
and outcome reviewers, then publish one reviewed PR and hand off to the
orchestrator without merging.

The final bounded batch passed 5,800 tests with zero skips; strict matrix store
passed 3,048 cases. Exact assigned, unchanged-store and published-artifact
comparisons passed. The whole comparison preserves 33 historical failures and
the explicit input refusal for the separately reviewed G6a SEM171-to-SEM120
oracle migration. Original raw inputs and baseline records remain preserved;
the publication-only EOF normalization is mapped in the evidence carry-over
record, without claiming execution on the normalized fixtures.
Qualification must refresh its final compiler evidence after merge; no full
suite, generated triples, S3 receipt or whole-core qualification is claimed.
