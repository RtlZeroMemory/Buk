# .bki contract reconciliation — 23 September 2026

This record reconciles the owner-supplied GPT-6 Pro analysis, “Buk’s .bki bet
is viable—but I would not sign off on the contract boundary yet”, with the
canonical contracts and current implementation. It records the repair,
qualification gates and current disposition; strict S3 and origin publication
remain separate gates. The [roadmap](../roadmap.md) alone owns live order. The
owner's 23 September continuation authorizes coordinator dispatch after S20
publication and verified handoff.

## Provenance and evidence limits

The supplied review inspected published commit
`e08d0bccbe499299947bf8959db13f160ff828ad` and ran no compiler or native tests.
Its exact attachment SHA-256 is
`cd999787f82b14c335ca7d9a18d85869e22bc529881988a8386f81aec242d31b`.
The coordinator independently inspected the current S20 working candidate on
23 September and confirmed the two predicates below. A finite mathematical
countermodel confirms A's false implication. Neither that calculation nor the
static checks establish an end-to-end accepted invalid program. The ignored
`.buk/product-workers/BKI-RECONCILIATION-20260923/` record retains the attachment,
inspected-file hashes and countermodel; the findings and acceptance below are
self-contained tracked truth.

S20 is published at `99bc432fbd53643eab2ea106cf905bff56297432` under the
retained verification record, with bounded Windows/same-process evidence and
warm/body timing misses transferred to COMPILER-PERF-001. Its final evidence
does not close the BKI inference cells below; reconcile by scenario and result
rather than rerunning or discounting valid evidence. No fresh-process result or
new language primitive is inferred from this review.

## Architectural decision

Keep the finite public boundary algebra, separate access summaries, detailed
local proofs, authenticated source-free contracts and private executable
companions. Keep body inference as the ordinary path and optional public ceilings
as an API-stability tool. Existing whole-call local inference, Iterator contract
inference and destination propagation remain requirements. Do not export private
loan/CFG/provenance graphs, add user lifetime formulas, or require routine source
annotations to compensate for a missing compiler mechanism. Explicit Change,
Take, allocation, finalization and authority still convey real semantics.

Canonical meaning stays in [borrowing](../../language/borrowing.md),
[projection](../../compiler/projection-interface.md),
[package distribution](../../language/modules-packages.md),
[iteration](../../language/iteration.md) and
[the borrow solver](../../compiler/borrow-solver.md). This record supplies a repair
and qualification inventory, not a second semantic owner.

## BKI-CONTRACT-001 — required boundary repair

Both findings below must close before claiming renewed boundary qualification or
qualifying the D10 source-free distribution product. Preserve existing evidence
IDs and receipts as historical bounded results; reopen `projection-core` and
`borrow-finish` qualification in the status ledgers until the new evidence exists.

## Current integrated disposition — strict publication pending

The integrated candidate now contains the smallest owning repairs and their
affected-consumer evidence. `BoundaryRelations.refines` uses the contract
direction for `Owned`/`NoSuspend` and exact unordered endpoint equality for
`Disjoint`; `ProjectionConformanceVerify` compares the normalized selected
access ceiling and proves default-member prerequisites; malformed negative roots
are rejected at both projection admission points. The test-only finite oracle
remains independent of the production relation helper.

Scenario-linked acceptance is bounded and executed: 133/133 focused cases pass
(BorrowRelationTests 63, ProjectionFormatTests 69, and the source-present then
source-deleted generic `Change` consumer 1); the consumer returns 42 in both
states. The semantic-negative fixture reaches authenticated projection
admission, while the generic/default and malformed-root checks preserve the
nearest invalid neighbors. The exact combined TRX and executable witness remain
retained branch-ready evidence in the worker checkout; this integration checkout
records the bounded counts and test names but does not copy those ignored files.

This closes the two implementation defects for the bounded BKI scope, but does
not claim a production CFG lattice that synthesizes `Disjoint`, an end-to-end
accepted invalid program, D10 fresh-process distribution, or a receiver
`change` syntax observation as an `AccessChange` mutation summary. Three fresh
integrated-candidate reviews, strict `stdlib-core` S3, and harness publication
to `origin/main` are still pending; until those gates pass, the ledgers remain
`implemented` rather than `validated`.

| Finding | Verified observation and disposition | Production owner and required result |
| --- | --- | --- |
| A: Disjoint refinement | `RelationDescriptor.refines` accepts actual child/child disjointness for an expected parent/parent guarantee. Equal fact counts and the two existence passes do not make that implication valid. Confirmed logical defect; end-to-end impact remains to be measured. | [BoundaryRelations.fs](../../src/Buk.Base/BoundaryRelations.fs): define refinement per relation constructor as actual contract satisfying required contract. Exact unordered endpoint equality is a sound conservative initial rule; any containment weakening needs a proved region interpretation. Do not reverse every prefix comparison. |
| B: projected access ceiling | The selected-member check in [ProjectionConformanceVerify.fs](../../src/Buk.Semantics/Projection/ProjectionConformanceVerify.fs) accepts `signatureMatches && relationsMatch` without comparing required and actual `Accesses`. Other compiler paths already check access refinement. Confirmed missing obligation at this gate; whole-pipeline acceptance has not been executed. | Compare fully substituted selected-member access with the required slot ceiling using the existing `AccessSummary.refines` owner, alongside signature and relation checks. Trace imports, conformance selection and specialization rather than adding a second access checker. |

A's smallest countermodel is concrete: `Left = {0,1}`, `Right = {1,2}`,
`Left.Inner = {0}`, `Right.Inner = {2}`. Disjoint inner regions do not establish
disjoint parents because both parents contain 1. Conversely, proven disjoint
whole regions imply disjoint contained regions under that same region model.
Symmetry does not change this implication direction.

The repair must inventory all callers of the shared relation owner, including
projection conformance, HIR calls/relations and MIR contracts. Audit each admitted
constructor's implication, multiplicity and normalization; permission/dependency
ceilings and positive guarantees need their own rules. A count check or a shared
prefix helper is not itself a proof. Keep one production algebra/checker.

Required acceptance:

1. A small test-only denotational oracle derives meaning from finite regions,
   permissions and events independently of the production comparison helper.
   Exhaust a bounded declared domain for the affected rules. Include symmetry,
   equality, parent/child in both directions, siblings, distinct roots, repeated
   facts, normalization, unknown information and relevant constructor interaction.
   An unsupported implication may reject conservatively; a supported implication
   must never grant a stronger guarantee than the actual contract.
2. Preserve a known-valid projected conformance, change only the selected member's
   access so it exceeds the declared slot ceiling, and preserve/recompute unrelated
   identities, references, hashes and authentication. Require the intended semantic
   conformance diagnostic. A stale hash, malformed container or unknown signer
   refusal does not test B. Cover Look/Change/Take, invalidate/retain, empty/equal
   ceilings, narrower access, sibling places and generic substitution as applicable.
3. Carry the repaired obligations through direct/interface/generic/default or
   specialized calls where applicable, source-present and authenticated source-free
   consumers, and independently malformed HIR/MIR/projection states at their own
   admission boundaries. Reordered declarations and freshly allocated semantic IDs
   must preserve decisions. Record legitimate non-applicability, not a blanket
   cross-product of unrelated mechanisms.
4. Run positive consumers and nearest invalid neighbors. Assert actual values,
   mutations, reuse/overlap decisions and intended errors; compilation alone proves
   admission. Retain a failing-before or targeted-mutation witness for each defect.
   Join guarantees only when every relevant path establishes them; a disjoint branch
   joined with an unknown branch must not publish unconditional Disjoint.
5. Obtain the configured three independent reviews and strict harness publication.
   Cross-process cases depend on D10 and remain open there; same-process source
   deletion cannot close them or be required to masquerade as fresh-process proof.

### Retained source-free diagnostic boundary

The S20 borrowed-owner case remains a source-present `SEM202` diagnostic and a
source-free `MIR061` verification result. That split is owned by the compiler
diagnostic boundary: `CompilerSession` has the source snapshot and maps the MIR
conflict to `SEM202`, while `SourceFreeCompilationHost` has no source snapshot
or diagnostic callback and intentionally preserves the MIR verification text.
It is not a BKI boundary-fact defect and is not an acceptance claim for this
slice. BKI source-free semantic coverage is instead the authenticated decoded
projection fixture, which reaches `Projection.verifyConformanceSemantics` and
asserts the access-ceiling `BKI202` result. Any future source-free diagnostic
improvement belongs to the compiler diagnostic owner and must add its own
source-free evidence.

The Disjoint/unknown wording is likewise a qualification oracle, not an
uncovered production CFG lattice in this slice. The audited HIR/MIR paths join
borrow-origin or affine facts; they do not infer `BoundaryRelation.Disjoint`
across branches. Disjoint enters the production boundary as an explicit
contract fact and is consumed by `RelationDescriptor.refines` and the existing
HIR/MIR boundary verifiers. Consequently the finite join witness is the
smallest applicable evidence for the rule, while adding a new Disjoint CFG
join owner would be semantic expansion beyond BKI-CONTRACT-001.

## D10 — finish the existing distribution contract

The accepted [D10 decision](../buk-long-term-design-improvements-plan.md) already
owns transport and trust. Implement it through the existing package, lock and
ProjectionTrust routes; do not introduce a competing package manifest, resolver,
signature scheme, registry requirement or trust store model.

After the contract repair, qualification must terminate the producer process,
make producer source unavailable, independently admit its expected
package/producer public-key pin, and build and run offline locked consumers in
a fresh process. Exercise native linking, generic executable companions and
borrowing/access contracts together, with declared SDK/native inputs on a clean
consumer environment. Include wrong/unknown/removed signer, incompatible cohort,
missing/mismatched companions, tampered inventory, and unavailable source without
fallback; authenticate valid semantic-negative fixtures far enough to reach the
semantic check. Retain the existing bounded decode, atomic package replacement
and exact-inventory requirements rather than repeating their implementation here.

Hashes establish content identity. Signatures establish the admitted producer.
Semantic verification establishes supported contract obligations. Capsule
verification establishes its checked executable obligations. None alone proves
arbitrary native machine code implements a claimed contract. Admitted native
producers and explicit unsafe/FFI boundaries remain part of the trust assumptions;
producer pins do not grant execution, RawFfi or compile-time authority.

## Ordinary inference and opaque API qualification

These are product gaps or design questions, not additional demonstrated soundness
defects. Reuse the existing callable/borrow/opaque owners and acceptance records.

| Work item | Required decision or implementation | Acceptance and limit |
| --- | --- | --- |
| BKI-INFERENCE-001A: exclusive alternatives | Qualify an ordinary conditional that returns an exclusive view from either of two owners. Current single-source `ExclusiveBorrow` plus rejection of conflicting same-target facts does not itself express one-of-source alternatives. Before adding representation, settle a finite public normal form or prove an existing equivalent in the canonical algebra and projection schema. | Exercise conditional selection, subsequent calls and both possible source owners through direct/generic/interface/source-free paths. Safe reuse after release and conflicts while live must be observable. Never reinterpret two conjunctive exclusive facts as alternatives; no new constructor or spelling is ratified by this record. |
| BKI-INFERENCE-001B: mutate then lend | Infer a valid returned exclusive view after an earlier completed mutation when ordering and retention permit it. Inspect the existing HIR/MIR function-wide mutation guards and final S20 repairs; repair shared inference/proof transport if the ordinary case still fails. | Include mutation of the returned region and siblings, conditional mutations, stored/retained aliases, callbacks and invalid escapes. Preserve independent returned/store checks from [CORE-BORROW-002](core-borrow-002.md). Removing a mutation veto without the replacement proof is not a fix. |
| Opaque precision at its consumers | Public owner projection may correctly collapse hidden paths and conservatively conflict. Qualify representative sealed/opaque View/MutView composition and disjoint independent regions without revealing private fields. | Reuse actual S20 consumers/evidence. When useful composition fails, choose an already-public semantic associated path, an evidence-backed design proposal for a finite abstract footprint, or a documented conservative API limit. Hidden field names and local proof graphs must not leak. New abstract-path machinery requires a concrete consumer and a semantic decision first. |

Schedule this finite inference work before claiming ordinary lending ergonomics
complete or proceeding to optimization campaigns that rely on those contracts.
It does not require arbitrary theorem proving, and it does not block unrelated
Runtime work whose own prerequisites are already qualified.

## Temporal obligations stay with their consumers

These clauses sharpen existing acceptance; they are not findings that the named
implementations currently violate them, nor a demand to complete all Runtime in
the boundary-repair slice.

| Existing owner | Required adversarial neighbor and positive evidence |
| --- | --- |
| Borrow inference and solver joins | Potential access/backing dependencies account for every incoming path; unconditional guarantees survive every relevant path. Unknown information cannot create Disjoint, ownership or quiescence. |
| CORE-ITER-PARTITION-001; [iteration](../../language/iteration.md#exclusive-partition-iteration) | Pre-step remaining authority is accounted for by yielded authority and the post-step complement, with no overlap, duplication or resurrection. Retain multiple items across repeated visits to one yield site; exercise loops, moves, adapters, abandonment, exhaustion and source reset/invalidation. S13's bounded Disjoint evidence is not this full temporal proof. |
| CORE-CLONE-BACKING-001; [backing](../../language/borrowing.md#duplication-and-surviving-backing) | Owned/Clone does not erase transitive external backing, generation or invalidator dependencies. Rebase admissible internal references into the new owner or reject; prove the original owner can be disposed only where independence is established. Derived Clone remains gated by its existing Meta prerequisites. |
| Stable internal backing; sealed/opaque and later storage consumers | A type's ownership or absence of a pin marker does not establish relocation safety. Qualify moves, embedding, return, reconstruction and invalidation against the canonical address/backing contract; retain explicit refusal where the proof is absent. |
| Structured Runtime, Operation/ExternalCompleter and Select/DrainSet | Cancellation request is not drain or quiescence. Retained loans and cleanup obligations end only at their specified completion/discharge event; execute cancellation/completion orderings at the relevant Runtime consumer. |

## Public API identity and closure

Inferred public relation/access summaries are API contracts. The existing
D02/D08/CORE-FAILURE-SITES-001 explanation and baseline-diff work must distinguish
public-contract drift, private executable changes and tooling-only identity.
Equivalent normalized facts and declaration ordering stay stable; widened access,
lost guarantees, changed invalidation/retention and changed resolved conformance
selection receive explicit explanations. A pinned broader ceiling is allowed
only when inferred implementation facts refine it. Do not silently pin every API
or treat a body hash change as public contract drift.

Closure requires scenario-linked evidence, exact reviewed content, terminal S3
and harness publication. The coordinator reconciles retained historical receipts
and new results without broad claims such as “all .bki boundaries are safe”.
Current source-free evidence stays bounded to its actual process, platform,
consumer and authority conditions. A new requirement is planned work until its
named acceptance executes.
