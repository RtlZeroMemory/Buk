# Critical design assessment: verified gaps and closure

Owner-approved on 17 September 2026 after comparing the supplied final-design
assessment Part 2 with canonical owners, implementation records and Git history.
This is a disposition/acceptance plan, not implementation evidence for future
language, runtime or tooling capabilities. S14 remains the active language lane.

## Immediate repair

S12 commit `f5330a9` scrambled normative prose in borrowing's Clone, suspension/
FFI and provenance sections and metaprogramming's metadata/derive sections.
The preceding revision contains coherent prose. Restore only regions unchanged
since that migration and preserve subsequent accepted amendments and name-first
code. Finish remaining Period parameters and named union payload declarations
in the canonical Foundation API. Audit sibling migration changes.

Extend the existing reference-integrity lane with heading-target and fence
validation plus injected harness regressions. Protect prose during syntax
migrations and require semantic review; no mechanical prose-meaning guarantee
is claimed. The complete parser-backed example corpus remains an explicit
[formatter/source-service obligation](../tooling-product-plan.md#documentation-example-qualification).

The integration writer includes this coherent change before candidate freeze if
possible; an already frozen/published slice stays immutable and this work is
the next bounded integration. Final review includes harness correctness and
restoration against the historical source. Use the selected existing profile;
do not create a parallel publisher or repeat unchanged compiler evidence.

## Dispositions and timing

| Assessment concern | Verified disposition | Owner, completion evidence and timing |
| --- | --- | --- |
| Repetitive error wrapping | Ordinary identity/Never/one eligible direct From already propagates without forwarding catch. Ambiguous meaning still requires an explicit choice. | [Failure](../../language/failure.md#why-ordinary-propagation-is-implicit); preserve existing law. Derive removes conversion declarations. |
| Basic derives scheduled behind all Meta | Existing META-003 precedes provider META-007 and expand META-008. Delivery risk is real; the suggested dependency ordering already exists. | [Early derive milestone](../meta-architecture-freeze.md#early-useful-derive-delivery): real From consumer, normal admission, payload/cleanup/duplicate-source/generic/import evidence and user-imitability at the first eligible Meta vertical. Enum intrinsic Eq/Hash stays independent; Clone stays gated by backing reconstruction. |
| Every function body is public API | Published normalized inferred facts are API; equal facts preserve the contract. Additional LastBumped access need not affect unrelated Config. A Counter-only ceiling rejects the added access. | [Contract stability](../../language/borrowing.md#public-contract-stability) and [service acceptance](../../compiler/services-tooling.md#contract-and-explanation-acceptance); baseline-linked comparison with the already-planned package/service lane, before third-party stability claims. |
| Diagnostic quality and solver cost | Important qualification risks already owned by the solver and explanation services; no evidence proves a universally heaviest analysis or universal superiority. | [Solver](../../compiler/borrow-solver.md#diagnostics): nearest valid/invalid cases, plain-language source witnesses, reproducible stress families, honest unknown/cancelled/limit outcomes. CLI/JSON first; no second editor checker. |
| Provider vocabulary growth | Versioned domains and bounded admission already exist; extension acceptance needs a concrete policy. | [Vocabulary evolution](../../language/metaprogramming.md#provider-vocabulary-evolution) at META-007: real consumer, independent semantic oracle, unsupported-neighbor/schema/cache/authority checks. No HIR exposure or arbitrary operator quota. |
| Pin-shaped programs | Deliberate backing/lifecycle constraints; fixed storage alone does not prove safe replacement, destruction or reuse. Intrusive/foreign-address uses are legitimate consumers. | [Backing](../../language/borrowing.md#backing-generations-and-internal-backing) and [solver acceptance](../../compiler/borrow-solver.md#performance-discipline): actual stable-backed/inline/FFI/runtime consumers at their owning lanes. No new Pin or blanket rejection of all internal references. |
| Restricted if expressions | A defined candidate with an existing human readability gate, not an admitted feature or established safety hole. | [Control patterns](../../language/control-patterns.md#conditional-expressions-and-value-blocks): conduct the planned real-site comparison and record a separate decision. S14 early-exit bindings do not depend on it. |
| Comparative grades and novelty claims | Ratings under assumed full implementation do not prove correctness, performance, uniqueness or implementation status. | Keep capability/receipt evidence authoritative. No roadmap expansion follows from rankings or unmeasured cross-language assertions. |

## Closure obligations

Immediate documentation repairs and the executable reference check close only
their own defects. Parser-backed examples, complete explanation/API-diff,
general derives, providers and runtime/address-sensitive consumers remain
planned until their finite acceptance is executed. Do not promote capability
states from this design amendment or reopen S14's language scope.

Three final slice reviewers cover historical/spec alignment, migration/example
integrity and harness/negative cases within the normal review process. Check the
restored meaning against subsequent amendments, and reject broad whole-file
reverts, invented proofs, parser approximations and fake passing evidence.
