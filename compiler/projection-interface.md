# Projection and Package Interfaces

This document owns public projection, .bki semantic content, redaction,
identity, validation, and separate compilation.

`.bki` means one logical Buk Package Interface bundle required to compile a
dependent package without dependency source. It is not one eagerly loaded
monolithic blob. Its independently content-addressed logical classes are:

```text
BukPackage/
  manifest/index
  declarations
  conformances
  relations/<RelationSummaryHash>
  generics/<GenericCapsuleHash>
  targets/<triple>/<TargetOverlayHash>
  native/<NativeClosureHash>
  tooling/<ToolingHash>
  meta/<MetaExecutableHash>       # reserved, implemented later
```

An indexed archive, directory, or content-addressed object graph may realize
this topology; physical encoding is schema/tool policy, not language semantics.
Ordinary binding and LSP load the lightweight declaration/conformance index and
only referenced relation or companion chunks. They never eagerly load generic
bodies, target overlays, tooling maps, or meta executables.

It publishes package/module/declaration/type identity, visibility, signatures,
interfaces/conformances/constraints and resolved member fulfillment, public typed
metadata, logical native requirements, failure, effects, allocation, backing,
finite public relation summaries, fallible-Take disposition, StorageReclaim and
MustDrop/cleanup, execution, crossing, safety, representation, public ABI facts, and
generic template/identity references required for separate compilation.
When downstream compilation needs it, `.bki` projects Direct, Selectable, or
Suspending as a semantic function/callable contract fact. Execution is never a
generic parameter, interface constraint, or `requires` entry.
Ordinary product fields and sum cases inherit the containing declaration's
visibility, so a public product/sum projects its fields/cases plus construction
and destructuring facts; opaque representations do not.
Exported inherent functions project as ordinary members of their single owning
type. No extension/reopening block identity is projected.

Native fixed-array `[T; N]` is a structural semantic type identity whose
canonical projection contains the projected canonical element type T and the
normalized compile-time `usize` N. Source aliases do not perturb that identity:
`[u8; 32]` and `[u8; DigestBytes]` project identically when the const evaluator
normalizes `DigestBytes` to 32. Native arrays are not a nominal `Array[T,N]`
constructor and project no such declaration or constructor-family identity.
Changing T or normalized N is an API type change. Default internal array layout
is not public ABI; target overlays carry realized layout only where a consumer
actually needs target-bound layout/ABI facts. Public relation summaries preserve
inline array element/place backing so source-free consumers can enforce live-view
relocation restrictions.

Constructor holes/aliases, associated constructors, Iterator Item/Error/
ItemRelation/Next,
callable kind/capture ceilings and erased-environment cleanup contract, error
merges, using-parameter markers/labels/types/constraints/dispositions and storage facts,
Eq/Hash/Ord/Clone/ToOwned, and Shared crossing/cleanup are projected when public.
Call-site candidate sets and selected local using bindings are private body facts.
Named static abstraction projects its explicit generic identity and nominal
constraint. `opaque Interface` returns project one fresh declaration-scoped
hidden static implementer identity, normalized associated items/contracts, and
the target overlay/layout token needed by caller codegen; consumers neither
learn nor reselect its concrete type. Explicit
erased-interface values project their verified runtime dispatch contract,
without implying allocation; `Box` storage remains a separate projected owner.
Callable projection uses only `func`, `func change`, and `func take` invocation
kinds, independently from outer ownership and parameter dispositions.

Boundary relations use only canonical finite places and Owned, SharedBorrow,
ExclusiveBorrow, BackedBy, InvalidatedBy, RetainedUntil, GenerationBound,
NoSuspendWhileLive, and CrossingRequirement facts. Associated relation
descriptors are projected/normalizable compile-time values. Local LoanId,
OriginId, RegionId, PointId, CFG, and arbitrary provenance residue are forbidden.

Every public conformance projects its explicit nominal identity, normalized head,
generics/constraints, explicit/defaulted associated items, specialization parent,
resolved member contracts, fulfillment kind, and exact existing bound-member
identity. A private inherent symbol may fulfill a public conformance when visible at
the conformance site; projection exposes the resolved contract and an identity-bound
private companion if needed, never the private name. Imports consume the
resolved result and never repeat shape search or manufacture wrappers.

Public metadata definitions project type identity, payload fields/types/defaults,
allowed targets, visibility, and stage-stable contract. Instances on projected
declarations/fields/variants project exact definition identity and fully
defaulted canonical typed value. Private metadata remains private; inaccessible
metadata cannot decorate a public surface. Metadata alone emits no runtime
table. Serialization is canonical by semantic identity, not source spelling.

The package interface projects the package-qualified symbolic native closure:
dependency/input identities, exact ordered occurrence/group/whole-archive
algebra, product boundary and derived propagation, and logical runtime
payload/loader/destination mapping. Shared products also project their
target-bound symbolic `ProductNativeOutputIdentity`. This is sufficient to rebuild transitive
closure without dependency source; exact target-resolved artifact locations,
SDK handles, and hashes remain lock facts.

Public FFI projection includes extern/symbol/logical native dependency identity,
the package-qualified requirement needed by dependents, convention,
representation, CAbiSafe, nullability, ownership on outcomes, cleanup,
borrowed backing/invalidators, retention, callback crossing/thread policy,
affinity, blocking, allocation/cost knowledge plus evidence identity, no-unwind,
unsafe callable obligation, required RawFfi authority, trusted authority
where externally relevant, export, and generated adapter identity/evidence.
Exported meta signatures reserve authority/schema requirements and an executable
companion identity; cross-package executable companions are a later meta stage,
not an initial implementation claim. Generated declarations project with a stable producer and
declaration identity. Range-bearing origin DAGs remain a tooling companion keyed
by MetaProvenanceIdentity and do not perturb public semantic bytes.

Private bodies, local spans, comments, timestamps, machine paths, private
optimization evidence, host-resolved native paths/SDK handles/artifact locations,
and local using selections are excluded. Symbolic runtime destinations and
loader identities needed by dependents remain projected.

    PublicContract(SymbolId)   -> PublicContract
    PackageInterface(PackageId)-> BkiBundleManifest

Projection consumes typed semantic/autonomous HIR facts, never token scans.
PublicContractIdentity hashes canonical published semantics. An ordinary
runtime-private body edit that preserves it produces byte-identical .bki and no
dependent semantic invalidation. An exported `meta func` body edit changes
MetaExecutableIdentity and its companion reference, invalidating executions
that consume it. BodyImplementationIdentity and CodegenIdentity remain separate.

If generics require a private companion artifact, its lazy GenericCapsule is
typed, identity-bound, validated, and never public API truth. It closes over
canonical verified SemanticGeneric/Generic MIR (or equivalent), parameters,
constraints, private helper/type/conformance/member closure, associated
normalization, relation inputs, failure/effect/execution contracts, capsule-local
private identities, IR/schema/compiler-language cohort, content hash, and
verifier receipt. Private helpers do not become public declarations.

The semantic core is target-neutral. Target overlays carry pointer/usize/C
scalar layout, native fixed-array realized layout where target-bound information
is required, C classification, repr(C), aggregates, atomics, ISA/native target
clauses, and hidden opaque layout tokens without duplicating the interface.
Native requirements and tooling/source-map/origin/display data are separate
companions. ToolingHash changes never alter PublicContractHash or trigger a
dependent semantic rebuild.

Every companion is hostile bytes. Bounded decoding limits total/section/string
sizes, counts, nesting/recursion, decompression, arithmetic, and allocation from
encoded counts; it rejects invalid UTF-8, duplicates/noncanonical order, forged
IDs, cycles/arity/associated-item errors, impossible relations, cleanup or
crossing contradictions, wrong-target ABI/layout, path traversal, unauthorized
native requirements, hash mismatch, and stale references. Native array decode
also rejects non-usize/stage-unstable/unrepresentable N encodings, noncanonical
const identities, impossible element/extent layout, and forged inline-backing
facts. Decoding, semantic/ownership/relation verification, and
trust/authentication are separate.
Safety-critical Send/Share/Sync/NoSuspend, trusted, safe-FFI ownership, cleanup,
ABI safety, no_panic, and no_trap facts require a locally verified product,
authenticated exact compiler/package receipt, or local reverification; an
arbitrary well-formed file cannot mint safety. Imported executable capsules go
through schema, semantic, relation/ownership, local lowering, ABI, and backend
verification and never directly emit native code. Incompatible executable
cohorts require rebuild. Source remains rebuild truth when available.

The alpha implementation makes the trust pipeline explicit: bytes decode to a
bounded `ParsedBundle`, an admitted `ProjectionTrust` verifies an RSA-SHA256
signature over the canonical manifest and yields `AuthenticatedBundle`, and
structural/semantic verification alone yields `VerifiedBundle`. The matching
private key is process-local compiler authority and is never derived from public
compiler, LLVM, linker, or cohort metadata. Section hashes provide integrity;
schema/cohort and package identity provide compatibility; the signature provides
producer authentication. A new compiler process therefore cannot trust arbitrary
filesystem bundles from an unrelated process without an admitted authority or
local source reverification.

Language semantics, bundle manifest/container, type encoding, relation summary,
generic IR, later meta IR, tooling, target/ABI overlay, and native closure have
independent versions. Serialization is deterministic and stable-ordered and
does not promise arbitrary compiler-version portability.

When the cross-package meta stage is implemented, Meta companion import verifies content address, signature/body and transitive
executable identities, evaluator/view schemas, authority ceiling, and the exact
`.bki` reference before evaluation. Source maps are a separately addressed
tooling companion and never affect semantic execution identity.

API diff, docs, hover, navigation, explain, and package-impact tooling consume
this model. API diff includes Look/Change/Take, failure and fallible-Take
disposition, From conformance, relations/backing, execution ceiling,
allocation/storage/StorageReclaim, MustDrop/cleanup, crossing/affinity,
representation/layout/open-sum, native-array element/extent identity, and
FFI/native contract. The exact container encoding is schema policy; semantic
content and identity boundaries are fixed.

C-header emission consumes this projection plus target-bound accepted ABI and
layout plans. It never scans source or invents a foreign representation.

Public text projection includes valid UTF-8, immutability, ordinal laws,
ByteLength, validation/boundary failure, iterator Error/Direct/backing,
builder captured storage and zero-copy consuming transfer, formatting sink/
allocation/capture ceilings, Unicode/globalization data dependencies, and
explicit locale contracts. Public ISA declarations project required target
features; portable Simd projects logical lanes/semantics, never register layout.

Public temporal projection includes nominal type/comparison law, parse/failure,
adjustment/resolver policy, clock effect, monotonic/deadline-domain relation,
wire/schema contract, public generative binder plus scope/nonescape restriction,
and observed TZDB/globalization identity. No invocation-created domain identity
or domain-bearing value is projected. Public
concurrency projection includes crossing/affinity/NoSuspend/Blocking,
heterogeneous `Scope[E]` plus per-spawn T/discharge identity, scope-capture/
spawn-rejection/observe/defer/outcome/discharge law, channel ownership return, synchronization and
atomic requirements, parallel reduction mode, callback thread policy, and only
downstream-relevant stable abstract lock partitions/order edges. Public runtime/
executor configuration constructors, fields, and callable contracts project.
Private lock fields, realized worker identities/scheduling state/topology, OS
mutex layout, and runtime observations are excluded.

Adversarial projection tests delete dependency source and compile from the
bundle; lazily load generic private-helper closure, relation, target, native,
and tooling companions; prove ordinary hover loads no generic body; preserve
PublicContractHash across tooling-only edits; reject huge/malformed counts,
hash/reference/cohort mismatch, forged safety/cleanup/treaty facts, native-array
const/backing forgeries, and wrong-target overlays; and verify source-free
synthesized navigation.
