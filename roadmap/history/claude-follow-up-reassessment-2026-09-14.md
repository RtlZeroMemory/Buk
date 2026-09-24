# Claude follow-up assessment — N1–N12

Accepted corrections and delivery requirements, 14 September 2026. This extends
the [P1–P16 assessment](fable-design-reassessment-2026-09-14.md); it is an author
design assessment, not independent review or implementation evidence.
[The roadmap](../roadmap.md) remains the sole execution order. S11 stays on its
existing scope; S12 remains the atomic name-first migration. Reviews, GPT Pro
and review subagents remain deferred by the owner.

The owner's subsequent [throughput priority](development-throughput-plan.md)
places test-suite integration and measured compiler speed work after S11 and
before S12. All feature timing below is relative to that preceding gate; no
accepted N-proposal bypasses it.

Submitted text SHA256:
`8d9d01d7cbbb5d240b70f292a38643b8a0709db5edf4c6b29179cb124197d7d6`.
Assessment used the canonical language/Std documents, capability ledgers and
bounded inspection of current conversion, comparison and conformance owners.
The S11 checkout is unfinished; no new compiler execution is claimed.

## Disposition and acceptance matrix

| Proposal | Decision and canonical owner | Delivery and required evidence |
| --- | --- | --- |
| N1 finite scalar enums | Accept corrected intrinsic nominal Eq/Hash, representation and case tables; [types](../../language/types.md#finite-scalar-enums); CORE-ENUM-001 | With the numeric/flags lane after S13. Constant/discriminant boundaries, generic Eq/Hash, table/order identity, conversions, invalid native input and source-free parity |
| N2 sealed and inline opaque | Replace P6 spelling with sealed aggregates; accept hidden inline opaque representation; [modules](../../language/modules-packages.md#restricted-construction-aggregates); CORE-OPAQUE-AGGREGATE-001 | First validated-header/hidden-owner consumer after early-exit patterns, before serialization breadth. External Look positives and construction/Change/Take refusals, including source-free consumers |
| N3 nameable hidden static representation | Accept bounded nominal composition; reject unconstrained module-wide hidden-type search; [generics](../../language/generics-interfaces.md#named-opaque-static-representations); CORE-NAMED-OPAQUE-001 | After static opaque results and N2, before the first stored hidden-adapter consumer. One representation per generic application, backing, layout, cycles and source-free tests |
| N4 Clone/backing | Accept relation correction and bounded rebase-or-reject; reject blanket struct/view-struct reclassification; [borrowing](../../language/borrowing.md#duplication-and-surviving-backing), [derive](../../language/derivation.md#clone-backing-acceptance); CORE-CLONE-BACKING-001 | Contract correction now; borrowing consumer checks in S13; derive-specific implementation before Clone derivation ships, after ordinary generated-code/meta support |
| N5 retained mutable items | Accept authenticated ExclusivePartition; [iteration](../../language/iteration.md#exclusive-partition-iteration); CORE-ITER-PARTITION-001 | S13 after callable relation completion, before declaring mutable materialization complete. Retain two items; reject duplicate yield, reconstruction and source invalidation; preserve real lending refusals |
| N6 checked disjoint access | Accept finite checked API using existing Disjoint authority; [collections](../../std/collections.md#checked-disjoint-access); STD-DISJOINT-001 | S13's contiguous partition consumer, then Pool handle variant with N10. Zero/one/many requests, duplicates, bounds, zero-sized elements, failure atomicity and source-free facts |
| N7 flags invariant | Complete P1 with strict declared bits; [types](../../language/types.md#flags-values-and-admission); CORE-BITS-001 | Same numeric/flags publication as N1. All/complement, atomic/composite enumeration, unknown-bit input, FFI and eventual serializer validation |
| N8 coherence | Existing rule, consolidate and correct its justification; [generics](../../language/generics-interfaces.md#package-ownership-and-coherence); existing CORE-CONFORMANCE-001 | Documentation now; source-free package qualification checks owners, aliases, overlap, specialization and forged producer identities |
| N9 repair policy | Strengthen existing D08; [services](../../compiler/services-tooling.md#borrow-repair-policy); existing CORE-FAILURE-SITES-001/D08 | With contract/failure service, then shared LSP rendering. Snapshot/precondition checks, observable reorder counterexamples and explicit duplication costs |
| N10 Pool/Handle road | Accept completion and examples, not a new storage family; [collections](../../std/collections.md#graphs-lists-and-handles); STD-POOL-001 | After contiguous partition/disjoint support, at the first graph/list consumer before broader graph/ECS APIs. Stale/foreign handles, generation exhaustion, resource recovery and retained-item tests |
| N11 scattered laws | Consolidate existing view authority and sum strong-update rules; reject N4(a) as purported existing law; [types](../../language/types.md#products-and-views), [borrowing](../../language/borrowing.md#discriminant-sensitive-places-and-strong-updates) | Documentation now; relevant S13 malformed HIR/MIR and source-free tests, without relabeling historical evidence |
| N12 consuming names | Accept semantic naming standard; reject closed whitelist and name-based authority; [source standard](../../development/buk-code-standards.md#consuming-receiver-names) | Author checks now; semantic advisory tooling with D08. No API-renaming sweep in S11/S12 and no compiler name-based consumption rule |

New capability rows remain designed-implement-later with empty evidence. Existing
IDs are reused when a proposal completes their contract; no second truth matrix
or implementation owner is introduced.

## N1 and N7 — finite values, with real boundary work

The ergonomics gap is real. Current comparison binding selects canonical Eq/Ord;
the docs require explicit nominal Eq/Hash. Intrinsic enum conformances are a
deliberate finite built-in exception, not structural interface satisfaction and
not the same mechanism as structural Copy. Payload unions retain ordinary
explicit/derived conformances. This distinction is useful, but synthesizing Eq
for a payload sum whose fields satisfy Eq would not itself be unsound.

Explicit integer representation does not authenticate a value received from C.
Both ordinary closed enums and flags validate raw ingress before producing a
safe value. Layout, constant evaluation, HIR/MIR verification, ABI/backend,
projection, hashing and API evolution all participate; this is not binder-local
or reliably a small change. Cases requires a finite constant aggregate and may
occupy static storage; no per-call allocation does not mean zero space cost.

The proposed ConversionError does not exist: current TryFrom fixes
NumericConversionError.OutOfRange. The enum lane extends that existing error
with InvalidDiscriminant and UndeclaredBits, migrating affected exhaustive uses
and projected contracts together. No parallel conversion protocol is added.
Ord on represented enums uses discriminants; without explicit representation
it uses declaration order, never an unstable physical tag. Flags have no
implicit order. Their Cases/Count enumerate atomic bits, not all combinations;
an exhaustive matcher cannot mistake that list for the whole value domain.

Swift does provide automatic Hashable for payload-free enums, supporting the
ergonomic comparison. It does not prove a universal ranking of languages.
[Swift Hashable](https://developer.apple.com/documentation/swift/hashable).

## N2 — separate readable invariants from hidden representation

Use sealed struct/sealed union for the accepted P6 public Look shape. Retire
the proposed opaque struct/opaque union spelling rather than keep two roads.
Use opaque Name: Repr or opaque Name { fields; members } when representation is
hidden. Inline fields are an anonymous hidden product under the same nominal
opaque owner; no auxiliary public representation type or mixed field visibility.

Whole-value transfer remains legal. Sealed does not promise deep immutability:
a public shared-capable field may still authorize interior mutation. Invariants
that forbid that need a narrower exposed contract. Sealing payload extraction
must cover patterns, with-updates, mutable views and imported constructors, not
just literal syntax. New examples use S12's final named-slot grammar when this
later feature is admitted; S12 does not implement these type forms.

## N3 — real naming need, bounded inference

A named opaque wrapper can provide one static representation without allocation
or dispatch. The proposed syntax composes existing concepts, but choosing that
representation across bodies, generics and separately generated code is new
implementation work. A single normalized representation must be determined at
the producer, with every construction checked against it. Ambiguity, recursion
without a finite anchor, unresolved parameters and distinct closure identities
do not justify whole-program inference or consumer-side discovery.

No inherent methods/conformances forward automatically. A layout token alone
does not close a source-free generic executable: its capsule must also carry the
required code, associated facts, backing, cleanup and authority. Named generics
and a concrete opaque representation remain usable until this gate lands.

## N4 — soundness correction, not a new classification doctrine

The unconditional claim that Clone removes source backing is wrong for copied
external views. Preserve every external source, invalidator and retention fact;
only successfully duplicated owned storage becomes destination-backed.
ToOwned must establish its declared owning result's actual detachment.

The proposed struct rule is not already Buk's law. Existing collections may own
storage while containing borrowed elements, and view struct is currently a
non-owning product: an owned String field is not justified merely by adding
view. Ownership of fields and independence from external backing are different
facts. Preserve the existing categories and propagate backing through every
admitted product, sum, generic container and opaque representation. Do not
force a source-wide category migration to fix a relation summary.

Stable internal backing is not limited to contiguous siblings; the current
contract lists authenticated lifecycle conditions, not that exclusive shape.
Contiguous owned siblings are a useful bounded *derive* case. Rebase only with
proved origin/extent/offset and an ordinary expressible reconstruction; reject
unsupported internal graphs rather than copy pointers into the old owner.
Even a hand-written Clone must prove its backing and partial-failure cleanup.
Compiler derives cannot acquire inaccessible OffsetOf/provenance powers: the
existing user-derive imitability gate still applies.

## N5 and N6 — useful partitioning requires persistent authority proof

Accept the capability before parallel execution: pairwise updates and retaining
two mutable items are sufficient sequential consumers. The current unique-
partition hook is a foundation, not evidence of completed retained iteration.
Disjointness of one returned pair is insufficient to prove all successive
yields. Next must transfer a fresh part, retain only the complement and never
recover surrendered authority across backedges, failures, resets or adapters.
HIR/MIR and producer projection must authenticate that persistent invariant.

GetDisjointMut validates the entire finite request before returning authority.
Its implementation can share the existing split/view owner and use a simple
quadratic distinctness check without allocation for small request counts.
Bounds/duplicates are typed failures; there is no allocation hidden in checking.
Distinct logical zero-sized elements must not be compared merely by address.
The generated array of results retains the exact source backing and all
pairwise facts through destructuring, storage and source-free import.

No Clone dependency blocks partition iteration. Both depend on correct backing,
but implementing derived Clone is not a prerequisite. Likewise N6 can establish
its finite split proof alongside N5 rather than depend on a new iterator family.
Rust's checked multi-borrow is a useful precedent, not proof of Buk's solver.
[Rust slice API](https://doc.rust-lang.org/std/primitive.slice.html#method.get_disjoint_mut).

## N8 — orphan legality does not establish coherence alone

modules-packages.md already states the package-owns-type-or-interface rule and
rejects duplicate normalized heads. Consolidate this at conformance lookup.
Keep overlap and sealed-specialization checks: two generic declarations can
overlap within the same legal package without any dependency cycle. Aliases
confer no ownership; a local opaque wrapper does. Consumer imports still verify
producer identities and conflicts even though they do not rediscover methods.

The proposed rule is a deliberate simpler outermost-head rule, not the complete
Rust orphan rule, which also covers trait parameters and uncovered parameters.
Rust explicitly distinguishes orphan and overlap checks.
[Rust coherence](https://doc.rust-lang.org/reference/items/implementations.html#trait-implementation-coherence).

## N9 — guidance is not proof of equivalent behavior

Keep the proposed repair order, but none of its first five classes is
automatically intent-preserving. Moving last use can reorder IO, Panic, typed
failure, observation or cleanup; a dead source does not prove that introducing
Take preserves policy. Access narrowing must be proved by the callee, and a
handle rewrite changes lookup/invalidation behavior. Only individually proved,
snapshot-bound edits qualify as equivalent fixes. Duplication/Retain remain
explicit intent changes, never automatic borrow repairs. Describe the actual
operation: Retain preserves identity and may not allocate; Clone can preserve
external backing; ToOwned does not outlive its destination automatically.

## N10 — retain the existing Pool owner and repair the examples

The existing collection and memory documents already prefer Pool/Handle for
graph identity and cycles. Complete that road with a coherent API and an
executable linked-list/graph example. Pool identity, generation exhaustion,
mutation invalidation, resource policy and rejected-owner recovery are required,
not optional details to leave until after the tutorial.

The submitted sample is not valid acceptance code: Insert returns a rejected
owned Node on failure, so PushBack cannot simply discard it into AllocError.
Pool[Node[T]].Remove returns Option[Node[T]], not Option[T], and an infallible
Option result needs no catch. Unlink must transfer Value and resolve the rest
of the removed Node. Record these cases in real source tests rather than copy
the illustrative code into Foundation as a promised API.

## N11 and N12 — consolidate truth, avoid naming semantics

Shared/exclusive view authority and sum strong updates are already explicit in
borrowing.md. Add convenient cross-references and the corrected N4 contract;
do not mark new compiler behavior validated from prose.

Consumption should be apparent from semantic operation names. A closed list
would outlaw Abandon, DischargeRemaining, CancelAndDrain, Await, Unregister,
DeferToScope, Stop and consuming adapters. Keep those meaningful actions; do
not rename them into misleading Finish/Close aliases. Compiler authority comes
from take self, and future advisory tooling reads that semantic contract.

## Discarded alternatives and deletion decisions

KEEP one enum/union distinction, ordinary nominal conform, no automatic method
forwarding, one Iterator, explicit ownership and typed public failure.
COLLAPSE P6's readable aggregate proposal into sealed and N2's hidden inline
form into the existing opaque owner. DELETE the superseded opaque-aggregate
spelling at admission; no compatibility parser or wrapper family.

Do not add properties, mixed field visibility, reopening blocks, extensions,
UFCS, header conformance lists, inferred public error sets, a short catch
operator, implicit duplication or runtime heterogeneity under static opaque.
The proposed typeof alternative is unnecessary for this need; typeof does not
inherently leak every private type, so that absolute justification is rejected.
Reusable-buffer lending remains valid and retains next-conflicting-call
invalidation. A proven partition is a stronger contract, not a weakening of it.
