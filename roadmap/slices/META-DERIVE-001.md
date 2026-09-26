# META-DERIVE-001: ordinary user derives and compiler derive retirement

| Field | Value |
| --- | --- |
| Lane | L2 |
| Era / milestone | Era 2 / M3 |
| Minimum review tier | C |
| Depends on | META-QUOTE-001; DERIVE-001; HASH-001; TEXT-DEBUG-001 |
| Decisions | MV2 (accepted Meta architecture) |
| Profile | stdlib-core |
| Status | queued for Era 2; prerequisite-gated |

## Goal and scope

Implement typed @Meta.DerivedBy/@Meta.Derives selection and target-local @derive
attachments, including finite module snapshots. Expose checked binder/requirement
fragments sufficient for ordinary Derive.Conformance. Reserve exact candidate heads or
finite target/interface-family producers early, but publish witnesses only after
requirements/coherence/body checks. Unapplied From runs once to emit exact From[S]
heads for eligible payload sources; it never supplies a wildcard witness. Move
Eq/Hash/Ord/From generators to Buk and add Debug using its owning protocol. Close
requirements from symbolic semantic uses, with declared-only subsumption. Preserve the
separate Clone-backing gate; do not implement Clone by unproved field copying.

## Canonical owners

- [language/derivation.md](../../language/derivation.md)
- [language/metaprogramming.md](../../language/metaprogramming.md)
- [compiler/projection-interface.md](../../compiler/projection-interface.md)
- [Meta delivery and shared acceptance](../meta-architecture-freeze.md)

## Acceptance

Compare user and former compiler derives for nested/generic/empty/recursive/mutually
recursive structures and native results. Test skipped/phantom requirements,
conditional Box[NoEq], disjoint Eq queried by Debug, conflicting defaults, duplicate
conformance and failed derive cache refusal. From preserves move-only/resource
payloads and rejects duplicate normalized sources without conversion chains. Cover
unapplied family vs exact selector admission, waiting on pending family producers,
aliases/generic substitutions, multiple finite emitted From[S] heads and source-free
family-index replay; no missing application becomes provisionally true. Verify
private-target access without package-wide authority, exact origins and source-deleted
use. If Clone is included, first satisfy CORE-CLONE-BACKING-001 and every
clone-backing-acceptance scenario; otherwise leave it explicitly designed.

## Replacement and non-goals

Delete DERIVE-001 compiler generators and special generated admission; keep ordinary
conformance solver.

## Validation and completion

Before coding, map the acceptance above to behavioral, negative, boundary,
ownership/cleanup and source-free cases using the canonical owners. Freeze performance
workloads/budgets before collecting candidate samples; retain raw input/configuration
hashes and output measurements. Compile-only results never prove runtime, cleanup or
zero-cost claims. A blocked prerequisite is repaired at its owner or recorded
explicitly; do not add a shim or reduce a contract.

Use one slice worktree and the harness. Focused checks precede three independent
tier-C reviews on language/behavior, compiler/trust and consumers/evidence. Fix and
recheck confirmed findings, validate `stdlib-core`, then land with the matching
receipt. Update only evidenced capability states and architecture ownership; remaining
milestone scope stays designed. No path remains permanently duplicated after its
replacement is admitted. This spec authorizes no interruption of an active slice; the
roadmap owns dispatch.
