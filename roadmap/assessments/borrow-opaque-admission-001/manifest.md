# Opaque result admission manifest

Base: `cb8b4891735f9141e6fdc45da104b3572bfddeb2` (PR52 merged).

Invariant: a body result with fully resolved provenance must produce a reducible
public summary. Distinct shared and exclusive authorities on one public path
cannot normalize in the settled algebra. Unknown facts are not a source proof.

The exact `relation-completion/mixed-opaque-valid.buk` and
`mixed-opaque-write.buk` currently fail MIR062: Make collapses Pair.A's shared
input and Pair.B's exclusive input onto opaque P's single path. Their historical
accept-42/SEM202 expectations remain historical, not supported-feature claims.
Both must instead reject at Make with a located unsupported-result diagnostic.

Trace: body origin production and public-path projection in MirRelationInference,
shared normalization in InferredBorrowOrigin, scheduler summary completion,
BorrowExports admission, and MirSourceDiagnostics. Preserve descriptor admission
and independent rederivation. A typed known normalization failure must stay
distinct from unresolved/missing summaries and malformed descriptors.

Finite controls: field-visible Pair observes both distinct inputs and blocks
each live backing write; all-shared/all-exclusive opaque results execute and
keep loans live; the parameter-only one-exclusive-source callable remains
admitted separately from mixed producer failure; artifact-only representable
consumer and producer-stage failure; existing valid-seed invariant fixtures.

Exclusions: new mixed-authority normal form, private representation publication,
failure relations, associated-item precision, Box/nested-storage repair, generic
Send, historical broad census, tooling/cache fixes, and whole-core qualification.
ce01/i01, i18/no-Std and CALLABLE-THUNK-LINK-001 keep their separate owners.

Canonical rule: language/borrowing.md, Boundary relation algebra: body-bearing
declarations infer reducible public summaries; an irreducible exported relation
requires ownership, a different API or an authenticated unsafe/trusted boundary.
BA1 retains every dependency; EL1/RE3 default readings apply to callable/slot
contracts and cannot replace a body's actual mixed origins.
