# Projection and Package Interfaces

This document owns public projection, .bki semantic content, redaction,
identity, validation, and separate compilation.

`.bki` means one logical Buk Package Interface bundle required to compile a
dependent package without dependency source. It is not one eagerly loaded
monolithic blob. Its independently content-addressed logical classes are:

```text
BukPackage/
  manifest/index
  modules
  declarations
  conformances
  relations/<RelationSummaryHash>
  generics/<GenericCapsuleHash>
  compiletime/<CompileTimeExecutableHash>  # reserved, implemented with meta/CTFE
  targets/<triple>/<TargetOverlayHash>
  native/<NativeClosureHash>
  tooling/<ToolingHash>
```

An indexed archive, directory, or content-addressed object graph may realize
this topology; physical encoding is schema/tool policy, not language semantics.
Ordinary binding and LSP load the lightweight declaration/conformance index and
only referenced relation or companion chunks. They never eagerly load generic
bodies, compile-time executables, target overlays, tooling maps, or other heavy
companions.

The `modules` section lists every member module of the package after target
selection, as `<package>/<module>` names only, whether or not the module exports
anything. Import paths resolve against it, so it is part of the public contract
identity, and a source-free consumer resolves exactly the import paths a build
resolves. Verification rejects a list that names another package's module or
misses the module of one of the package's declarations.

It publishes package/module/declaration/type identity, visibility, signatures,
interfaces/conformances/constraints and resolved member fulfillment, public typed
metadata, logical native requirements, failure, effects, allocation, backing,
finite public relation summaries, public callable access summaries,
fallible-Take disposition, StorageReclaim and MustDrop/cleanup, execution,
crossing, safety, representation, public ABI facts, and generic
template/identity references required for separate compilation.
When downstream compilation needs it, `.bki` projects Direct, Selectable, or
Suspending as a semantic function/callable contract fact. Execution is never a
generic parameter, interface constraint, or `requires` entry.
Ordinary product fields and sum cases inherit the containing declaration's
visibility, so a public product/sum projects its fields/cases plus construction
and destructuring facts; opaque representations do not.
Exported inherent functions project as ordinary members of their single owning
type. No extension/reopening block identity is projected.

An exported provider's conformance may refer to an imported public interface.
Projection retains that interface's exact declaration identity with the conformance
and its method bindings. Imported Discharge selection follows those bindings to the
implementation; it does not require a reconstructed inherent-member owner or a
local conformance ID. Referenced external type applications participate in the same
canonical application pool and public reachability closure, including symbolic
interface results such as `Option[Self.Item]`. Local generic provider selection
retains ordinary inference. The final [local inference contract](../language/inference.md)
normalizes selected substitutions, callback contracts and numeric widths before
HIR/projection. Source-present and source-free callers solve the same admitted
equations from public contracts; omission spelling is not identity. If delayed
defaulting intentionally changes an inferred exported type, normal API diff and
invalidation apply rather than asserting old/new contract equality.

Native library emission consumes the function-symbol map produced by this same
verified projection pass after canonical conformance and application keys are
resolved. Advertised symbols and emitted symbols therefore share one identity
owner; emission does not reconstruct names or numeric suffixes. Imported
conformances retain their producer declaration keys through semantic rehydration
and subsequent projection, including private generic closure. A bundle publishes
only the conformances its package declares: an imported conformance, including
one whose head is a compiler-owned primitive type, stays in its declaring
package's bundle and is never republished, and a bundle whose public
conformances belong to another package is refused both when it is signed and
when it is loaded. Conformances that a package declares to public interfaces on
compiler-owned primitive types remain public despite those types having no
exported source declaration. So do conformances a package declares on another
package's public type (the package owns the interface): `conform Base.Pt to
Lib.Doubler` is published in Lib's bundle, whatever package owns the head.

The `conformance-index` section (decision MR5) keys each conformance the bundle
declares by its head type identity: one row per conformance names the head (the
template of an application head, a builtin, or another package's type), the
conformance, its interface and the member names a call can reach through it:
its interface's methods, read from its slot keys, and its associated
constants. It is derived from the `conformances` section by one function
that the producer and the verifier share, and it is part of the public contract
identity. Verification refuses an index that names a conformance the bundle
does not declare (BKI247) or that differs from the derived index (BKI248); a
malformed or noncanonical section is BKI162. Signing and loading also refuse a
bundle whose package root is the compiler-owned `buk.` (BKI251; manifests refuse
such a name, PRJ008).

A capsule is shared by owner reference and never copied. A bundle carries only
the capsules of generics its package declares. The owner of a member of a
structural type application is the owner of the application's nominal
template. An application of another package's generic stays an application row
in the referencing capsule, and a republished declaration of another package
names neither a capsule nor a native symbol. A bundle whose declaration names a
capsule of another package is refused both when it is signed and when it is
loaded (BKI243). A conformance that inherits another package's interface default
binds the member to the default's application
`[Self; interface arguments; associated types]`. That application key names its
arguments exactly, so consumers and verifiers reconstruct the row from the
conformance and the interface; a binding whose key does not match is refused.
The row of a generic conformance is not concrete: each package that
instantiates it applies it to its own arguments, and a capsule that reaches the
default through the conformance may name that row, which its key proves, but
references the default's published declaration instead of carrying a copy; a
capsule never repeats a declaration its bundle publishes. A consumer therefore loads its whole dependency closure. Loading a transitive
dependency's bundle confers no names: an import path still resolves only among
the package's own modules and its direct dependencies' exports (SEM211 is
unchanged), and a declaration owned by a package that is not a direct dependency
never enters source name resolution, even as a copy republished by a direct
dependency; compiler-authenticated identities (the prelude and canonical Std
semantics) are the only exception. A published source-free consumer treats a
bundle it imports no name from the same way. The transitive bundle exists only
to resolve owner-referenced capsules and conformances, and it is admitted with
its own authority facts from the resolved graph.

A capsule's private closure carries no public conformance of its bundle and no
conformance of another package: consumers resolve those through the owning
bundle's conformance table. A private conformance is carried when the closure
reaches both its interface and its target, or when its interface is a sealed
bound: a non-exported interface that bounds the capsule's own signature (the
consumer may then instantiate the generic with any conformance of that
interface). A member capsule therefore does not grow with
the number of sibling conformances. Consumer selection closes over every
identity the selected closures reach, across all dependencies (CP5), and
admits a dependency conformance on demand through the conformance index
(decisions MR5 and MR6): its head must be reached (a builtin head always is,
because every consumer can name it), and either its interface is reached or
the consumer's member demand names one of its members. The member demand is
fixed before binding from the consumer's syntax tree: every name written after
a dot (`value.M`, `Type.M`, `I.M`, `Type.C`), the members a `for` loop's
expansion calls (`Iter`, `IntoIter`, `Next`) when the package has a `for`, and,
for a static call on a builtin type (`i32.M`), that head with the name. A conformance whose member a declaration
or capsule reaches, or whose interface or target the imports name, is admitted
as before. Nothing is admitted for a head the consumer cannot reach or a
member it never names, and admission reads the lazy, hash-checked sections of
bundles already admitted once per session (IMPORT-ONCE-001). Dispatch inside an
imported generic never depends on the consumer's imports. A capsule definition
or private conformance of another package, and a republished generic of another
package that names a native symbol, are refused (BKI243). A consumer whose
dependencies lack the bundle that owns a reached generic is refused with the
owner named (BKI244). Exact member-owner and native-symbol verification still
applies to the package's own declarations.

Identity keys are read by position, never by keyword substring: a root, a
module segment for a package root, then (kind, name) steps and at most one
trailing leaf such as `Self`. A package declaration key is
`<package>/<module>/<kind>/<name>` for a `type`, `function`, `interface`,
`const`, `alias`, `conformance` or `ffi` declaration, followed only by
`member/<name>` or `default/<name>` steps; a member key's owner and name are
its last step. A closure or defer thunk is keyed by its parent's key (its
declaration's, or its enclosing closure's or defer's) followed by `closure/<n>`
or `defer/<n>`, `n` counting that kind from zero in depth-first source order
within the parent's body, and a closure's environment type by its closure's
key followed by the leaf `environment` (decision ID1); its display name is
`closure_<n>`, `defer_<n>` or `closure_<n>_environment`, on the producer and on
every consumer. An environment's name is unique within its closure, not its
module: its uniqueness is its origin, one environment per closure origin, and
every published environment has one (binding asserts both as a compiler invariant, BND004), so HIR's
per-module type-name check (HIR011) exempts environments. A generative domain is
keyed `<declaration key>/generative/<k>`, `k` its allocating call's source order
among that declaration's domains. A declaration key holds at most 240 characters;
a generated key (generated steps after a declaration key, or after a structural
member) holds at most 1024 (BKI101 at creation). Two projected functions with one key are refused
(BKI252). Semantic index verification refuses a package declaration key
outside this grammar (BKI249). Capsule positions (unsafe evidence and unsafe
call sites) are relative to their definition's origin, and take-failure
dispositions and conformance constraints are ordered by their stable spelling
(decision ID1b), so an edit elsewhere leaves a capsule's bytes unchanged; the
decoder refuses either list in another order (BKI154, BKI115).
Compiler-owned `buk.*` identities keep their compiler-produced spelling; no
package may take the `buk.` root.

Builtin bounds are ordinary constraint rows whose interface key is a
compiler-owned identity, not a declaration. Two exist: the Allocator protocol,
keyed `buk.builtin/Allocator`, and the structural Copy predicate, keyed
`buk.builtin/predicate/Copy` (decision GC4). Each reserves one session-local
interface ID (0 and 1; declared interfaces start at 2), and only the key is
projected, so the reservation changes no projected identity. One table
(`BuiltinBoundIdentity`) maps these IDs to keys for the projector and the
importers. A predicate row names one of its declaration's own generic
parameters and takes no arguments; verification refuses any other predicate row
(BKI201 for a conformance prerequisite, the declaration check for a function or
method constraint). No declaration, conformance (a derive projects as one) or capsule claim may
target a predicate key, and an interface's own constraints never name one: the keys are reserved identity claims, and a conformance
whose interface key has no interface declaration is refused. A capsule
application that instantiates a Copy-bound parameter with a type that is not
structurally Copy is refused (BKI250), and a consumer re-verifies an admitted capsule
body against its projected bounds, so a body that copies an unbound parameter
out of borrowed storage is refused rather than instantiated.

Behind a valid signature (decision FN7, BP-R170), a consumer refuses a capsule
template whose published relation contract omits a fact its shipped body
produces (BKI253, from P6's re-inference of the lowered capsule at SemanticGeneric,
naming the template's declaration key), and a function whose published
`Disjoint` names a place that is not one of its own exclusive result paths in
its declared result type (BKI255, at import beside BKI223). A contract published
for a native-only body stays producer-trusted
([trusted base](trusted-base.md#the-producer-signature-fn7)).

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

Tuples, callable types, C function pointers and scalar constant arguments are
structural: their declaration key is derived from their shape, and their module
key is the package-independent `buk.structural` (decision SI6). Every bundle that
projects the same structural type therefore projects one identical contract, so
a consumer of several such bundles sees one declaration. Verification rejects a
structural declaration whose key does not match its shape or whose module key
names a package module.

A callable type contract (`CallableShapeContract`) is a record with eight flags:
unsafe caller obligation, `scoped`, `escaping`, the `must_drop` obligation
permission, `noalloc`, `nonblocking`, `no_panic` and `no_trap`
([callables](../language/callables.md#the-obligation-permission-must_drop)).
The permission is part of the structural key, so a marked and an unmarked type
are distinct declarations. The declaration's root bits are derived from the
contract (`ProjectedCallableRoots`): MoveOnly for a `func take` or `must_drop`
type, MustDrop exactly for a `must_drop` type. Verification rejects a callable
declaration whose root bits disagree with its flag in either direction, and the
importer derives the roots from the contract rather than trusting the bits. The
eighth flag advanced the cohort to `projection-20`.

The Sprints 3-5 borrow integration (BORROW-FINAL-INTEGRATION-001) took one cohort
step for its format changes: the Reclaimed contract codec (tag `k:`, the
fallible-Take disposition) advanced the cohort to `projection-21`; the
`PriorBackedBy` relation atom (decision FN2) and the CRS1 retention source (a Change
input retained for its allocation backing) are relation-format changes and moved
`relation-2` to `relation-3`. A `.bki` of an earlier cohort is refused at admission
and rebuilt from source.

The borrow close-out (BORROW-CLOSEOUT-002) takes one cohort step, `projection-22`.
A function contract carries `StatedRelations`, whether its source states the
result relations (contract state Explicit). A direct caller reads a stated
contract exactly; it may read an inferred access atom whose concrete target holds
no view as that source's backing (CO-R59a, CO-R96). A generic capsule's definitions
carry no such bit, because each instantiation re-derives their relations. A
function row without the field is a malformed declaration (BKI113).

Constructor holes/aliases, associated constructors, Iterator Item/Error/
ItemRelation/Next, callable kind/capture ceilings and erased-environment cleanup
contract, error merges, using-parameter markers/labels/types/constraints/
dispositions and storage facts, Eq/Hash/Ord/Clone/ToOwned, and Shared
crossing/cleanup are projected when public. Call-site candidate sets and selected
local using bindings are private body facts. Named static abstraction projects
its explicit generic identity and nominal constraint. `opaque Interface` returns
project one fresh declaration-scoped hidden static implementer identity,
normalized associated items/contracts, and the target overlay/layout token
needed by caller codegen; consumers neither learn nor reselect its concrete type.
Explicit erased-interface values project their verified runtime dispatch
contract without implying allocation; `Box` storage remains a separate projected
owner. Callable projection uses only `func`, `func change`, and `func take`
invocation kinds, independently from outer ownership and parameter dispositions.

## Borrow/access projection

Boundary relations use only canonical finite places and:

```text
Owned
SharedBorrow
ExclusiveBorrow
BackedBy
InvalidatedBy
RetainedUntil
GenerationBound
NoSuspendWhileLive
CrossingRequirement
Disjoint
```

`Disjoint(place, place)` is the Phase-8 borrow-finish extension that lets two
public exclusive results remain provably non-overlapping across interfaces and
source-free packages. It is stable semantic contract truth, not a local range
proof encoding.

A bodyless interface slot whose result can carry a borrow projects its complete
relation facts: the stated ones plus the EL1 default reading of every
undescribed borrowed path, stored in the slot descriptor at the declaration
(decisions EL1 and RE3). An implied slot and its equivalent annotation
therefore project one relation identity. A slot path without a reading is
rejected at the declaration (SEM355); conformance members must refine the slot.
Projected callable types keep their stated facts only: their reading happens at
use, in the consumer, by the same owner, so a source-free consumer reads them
exactly as a source consumer does. Callable-type keys carry the completed EL1
reading ([CALLABLE-IDENTITY-EL1-001](../roadmap/slices/CALLABLE-IDENTITY-EL1-001.md),
[borrowing](../language/borrowing.md)): an implied reading and its equivalent
annotation project one key; a missing reading keeps spelling-based identity.

Relation rows encode finite source lists in canonical order (`exclusive|o|r,p0`);
a one-element list keeps the single-source row, so existing identities are
unchanged. A relation section is admitted only in its canonical spelling
(sorted and without duplicate sources), and its identity is the hash of that
spelling (BKI117 and BKI303 otherwise). A generic capsule whose shipped body
returns outside its declaration's published source set is refused when the
capsule is loaded.

Associated relation descriptors are projected/normalizable compile-time values.
Local LoanId, OriginId, RegionId, PointId, CFG edges, path predicates,
partition/proof identities, raw provenance IDs, and arbitrary provenance residue
are forbidden.

Public callable `AccessSummary` is projected separately from relations. It
contains normalized public place sets for:

```text
Look
Change
Take
Invalidate
Retain
```

A consumer uses the summary to preserve place precision across calls. Unknown or
unprojectable private access remains conservative. Narrowing an implementation
without changing the public summary is not an API change; widening a public
summary is API relevant because it may invalidate previously accepted borrowing.

Stable internal-backing facts for public types/views project only through the
existing backing/generation/invalidator relations and address-stability category.
The local construction proof, relocation proof, range state, and provenance
lineage do not project.

Every imported `Disjoint`, AccessSummary, or internal-backing claim is hostile
safety-critical input. Structural verification rejects impossible public-place
references, contradictory overlap/disjointness, access outside callable
parameter/receiver/result scope, invalid backing cycles, and facts unsupported
by the authenticated producer/cohort before local solving.

Every public conformance projects its explicit nominal identity, normalized head,
generics/constraints, explicit/defaulted associated items, specialization parent,
resolved member contracts, fulfillment kind, and exact existing bound-member
identity. A private inherent symbol may fulfill a public conformance when visible
at the conformance site; projection exposes the resolved contract and an
identity-bound private companion if needed, never the private name. Imports
consume the resolved result and never repeat shape search or manufacture
wrappers.

For each resolved member, independently verify the fully substituted selected
implementation against the required slot: signature/effects/execution facts,
boundary relation guarantees, and the public access ceiling are all obligations.
Signature and relation agreement alone is insufficient. Use the shared relation
and access refinement owners; selected access may be narrower but must not exceed
the slot's ceiling. Authenticate a semantic-negative fixture far enough to reach
this check; an unrelated hash or signer refusal is not evidence of conformance
verification. See the required [boundary repair](../roadmap/history/bki-contract-reconciliation-2026-09-23.md#bki-contract-001--required-boundary-repair).

Resolved conformance identity includes each slot's explicit/inherent/default
fulfillment kind and selected declaration. Complete this information through the
existing authenticated conformance contract, not a second dispatch table model.
API diff explains old/new selection separately from same-target body edits;
equal callable signatures do not erase a selection change or prove equivalent
behavior. Imports reject invalid slot/target/kind combinations before dispatch.

Implicit From eligibility additionally carries the selected consuming authority
and proved safe Direct/infallible/pure/noalloc/no_panic/no_trap facts. Authenticate
them against the selected nominal member and substituted contract, never merely
a same-signature function or unchecked serialized flags. Losing eligibility is
public conversion weakening; generic capsules retain their exact private edges.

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
target-bound symbolic `ProductNativeOutputIdentity`. This is sufficient to rebuild
transitive closure without dependency source; exact target-resolved artifact
locations, SDK handles, and hashes remain lock facts.

Public FFI projection includes extern/symbol/logical native dependency identity,
the package-qualified requirement needed by dependents, convention,
representation, CAbiSafe, nullability, ownership on outcomes, cleanup,
borrowed backing/invalidators, retention, callback crossing/thread policy,
affinity, blocking, allocation/cost knowledge plus evidence identity, no-unwind,
unsafe callable obligation, required RawFfi authority, trusted authority where
externally relevant, export, and generated adapter identity/evidence.

Public compile-time functions project typed signature, inferred stage and delegated authority ceiling,
required semantic-view/evaluator schemas, target dependence, declared budget
policy and a lazy `CompileTimeExecutable` companion identity. Exported ordinary
body-bearing functions also reserve a lazy `CompileTimeExecutable` companion so
a source-free consumer can perform the same ordinary dual-use CTFE as a source-
present consumer. Generated declarations project stable producer/invocation and
declaration identities. Range-bearing origin DAGs remain a tooling companion and
do not perturb public semantic bytes.

The compile-time companion closes over private execution-body dependencies needed
by the exported function/generator without turning those helpers into public
semantic declarations. Ordinary binding/LSP/API inspection does not load it. A
downstream const/meta invocation creates a dependency on the selected executable
companion only when execution actually occurs.

Private bodies, local spans, comments, timestamps, machine paths, private
optimization evidence, host-resolved native paths/SDK handles/artifact locations,
local using selections, local disjointness/partition proofs, local provenance
lineage, and borrow proof graphs are excluded. Symbolic runtime destinations and
loader identities needed by dependents remain projected.

    PublicContract(SymbolId)   -> PublicContract
    PackageInterface(PackageId)-> BkiBundleManifest

Projection consumes typed semantic/autonomous HIR facts, never token scans.
`PublicContractIdentity` hashes canonical published semantics. An ordinary body
edit that preserves the public contract therefore leaves the semantic public
contract hash unchanged. If the edited body has an exported
`CompileTimeExecutable`, its separate executable content identity/reference may
change; only consumers that execute/read that companion invalidate from that
edge. Runtime-only dependents do not rebuild merely because an executable
companion body changed. BodyImplementationIdentity and CodegenIdentity remain
separate again.

If generics require a private companion artifact, its lazy GenericCapsule is
typed, identity-bound, validated, and never public API truth. It closes over
canonical verified SemanticGeneric/Generic MIR (or equivalent), parameters,
constraints, private helper/type/conformance/member closure, associated
normalization, relation/access inputs, failure/effect/execution contracts,
capsule-local private identities, IR/schema/compiler-language cohort, content
hash, and verifier receipt. Private helpers do not become public declarations.

A compile-time executable companion similarly closes over versioned autonomous
typed HIR/evaluator semantics, private callable/type/conformance dependencies,
stage-stability contracts, authority requirements, evaluator/view schema,
content hash and verifier receipt. It never contains already-trusted generated
output and never bypasses generated declaration admission.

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
IDs, cycles/arity/associated-item errors, impossible relations/access summaries,
contradictory Disjoint/backing facts, cleanup or crossing contradictions,
wrong-target ABI/layout, path traversal, unauthorized native requirements, hash
mismatch, and stale references. Native array decode also rejects non-usize/
stage-unstable/unrepresentable N encodings, noncanonical const identities,
impossible element/extent layout, and forged inline-backing facts. Decoding,
semantic/ownership/relation verification, and trust/authentication are separate.

Safety-critical Send/Share/Sync/NoSuspend, Disjoint, trusted, safe-FFI ownership,
cleanup, ABI safety, no_panic, no_trap, and internal-backing facts require a
locally verified product, authenticated exact compiler/package receipt, or local
reverification; an arbitrary well-formed file cannot mint safety. Imported
executable capsules go through schema, semantic, relation/ownership/access, local
lowering, ABI, and backend verification and never directly emit native code.
Incompatible executable cohorts require rebuild. Source remains rebuild truth
when available.

These checks have distinct assurance limits. Content hashes identify bytes and
signatures authenticate an admitted producer. Semantic verification checks the
admitted contract obligations; executable-capsule verification checks its
supported executable obligations. Neither is a proof that arbitrary accompanying
native machine code obeys every declared contract. Admitted native producers and
explicit unsafe/FFI boundaries remain trust assumptions, and producer admission
does not grant separate execution or FFI authority.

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

A bundle is read once, bounded, into a private immutable image (`BundleImage`,
identified by the SHA-256 of its bytes). Parsing, authentication, verification
and every later lazy section read use that image and never reopen the file;
each section read still rechecks its content hash. Verification produces an
immutable `AdmittedBundle`, and each consumer holds its own `VerifiedBundle`
handle with its own record of observed sections. An admission is a function of
exactly one `AdmissionInputs` value: the image, the trust key, the expected
package and the cohort. Its content identity (`admissionIdentity`) hashes all of
these, so a compilation session may serve one admission, or one rejection, to
every consumer with an identical identity. The bounded process library memo may
also retain successful immutable admissions across requests; admission failures
remain request-local. Every current request charges its imported-byte budget
before either lookup and every consumer receives a fresh handle. Authority, target and profile are
not admission inputs. Each consumer applies them to its own handle
(grant-scoped authenticated keys and FFI/trusted checks, `loadTarget`'s
overlay-triple check), so a shared admission never lends one consumer's facts
to another. Sharing an admission never shares a consumer's grants and never
skips a consumer's target or authority checks. An admission likewise keeps the
outcome of each executable-capsule verification for actual generic-section keys
under the admitted cohort (every other verification input is part of the
admission). Both successful and rejected actual capsules may be retained.
Missing hashes and other cohorts run the same verifier without retention, so
arbitrary probes cannot grow that table. A later consumer receives the same
outcome and records the same observed sections as a fresh verification would.
An admission also retains its semantic declaration list (including admitted opaque
representations), immutable declaration/application/array maps, public nested
identity sets and associated slots. A capsule overlays private declarations and
arrays with last-row precedence; applications retain the first public row, then
the first private row for a missing key. Combined raw lists still drive duplicate,
scalar-budget and semantic-index checks. Graph state and traversal budgets are
fresh per capsule, and Copy resolution state is fresh per root. These stored
inputs do not certify any combined public/private outcome. Combined semantic-index,
Copy and scalar-evidence checks use these same immutable maps. Raw lists still own
duplicate checks and budget charging, and scalar normalization state remains fresh
per term. Scalar recipes are selected from raw declarations before indexing, retaining
their original precedence even for malformed duplicates.
Completed public conformance head comparisons are also retained by that admission.
Capsule verification reuses a pair only for its original public records and
unchanged application lookups, including recorded missing lookups. Pair order
is significant. Each verification replays the original matching visits within
its own work bound; private conformance interactions, parent selection and
associated-item contract substitution still run through the shared verifier.

The persistent build cache (implemented by COMPILER-CACHE-001) adds a per-user
local trust root for cached bundles and objects
([incremental compilation](incremental-compilation.md)). Its key is an
HMAC secret that authenticates whole cache entries, never a `ProjectionTrust`.
On a hit, the cached bundle is re-signed with the process's ephemeral signer
(`ProjectionBundle.reseal` keeps every section, the package, cohort and public
contract) and then passes this admission route like a freshly emitted bundle.
The cache authenticates reuse by the same user on the same machine only. It is
not a security boundary against same-user code, and local cache trust never
becomes distribution trust.

The same local cache owner also authenticates exact executable physical
products (COMPILE-SCALE-002). Such a receipt contains object bytes, the exact physical policy and
request-work evidence, with complete compiler/source/dependency/target/policy
identity; it contains no transferable semantic IDs or import authority. Current
dependency admission and grant checks still run before reuse. The executable key
also binds every direct and transitive admitted image's complete manifest fields
(except the ephemeral signer/signature), directory section names/lengths/expected
hashes and actual immutable section bytes. This digest neither loads nor verifies
lazy sections. Only an exact prior successful preparation can replace consumer
import preparation and its target checks; changed contents take the ordinary
checked route. Preparation runs inside captured compilation work on a miss.

LLVM text is an explicit inspection demand. The build captures managed sources,
admitted imports and authority; later inspection prepares the same sealed Codegen
plan and re-emits it through the ordinary native owner. The receipt stores no LLVM
text, and inspection closures retain no native handles or staging paths.
A requested semantic inspection takes that ordinary route once over captured
immutable inputs, with fresh work accounting. This does not change projection
admission inputs or grant distribution trust to a locally cached product.

The ratified distribution target replaces ephemeral-only producer signing
with persisted explicit public-key pins at this same ProjectionTrust boundary.
Pins are scoped to the expected package/producer identity and kept outside
artifacts and repository source. Signing keys remain protected producer-side
host/account state, never artifact payload. Reuse the current RSA-SHA256
PKCS#1 signature verification; the package transport inventory authenticates
existing semantic/native content identities, not a second trust system.
An embedded key or lockfile hash cannot grant trust. The lock binds the expected
signer fingerprint; local policy must independently admit it. Unknown or removed
authority fails closed on a fresh build. Producer authentication grants neither
RawFfi nor native/compile-time execution authority. No online registry or
certificate service is required.

Acceptance requires producer process exit, unavailable producer source and a
fresh consumer process with explicit public-key admission, compiling a generic,
borrowing and native consumer offline through the locked route. Clean-machine
evidence supplies the declared SDK/native inputs. Same-process source deletion
is insufficient. Process-local runtime/FFI grants remain nonexportable;
persistent producer pins do not turn them into transferable authority.

Language semantics, bundle manifest/container, type encoding, relation/access
summary, generic IR, compile-time executable IR, tooling, target/ABI overlay, and
native closure have independent versions. Serialization is deterministic and
stable-ordered and does not promise arbitrary compiler-version portability.

When source-free compile-time execution is implemented, companion import verifies
content address, signature/body and transitive executable identities,
evaluator/view schemas, consumer-context authority ceiling, closed private execution
closure and the exact `.bki` reference before evaluation. Source maps/origin DAGs
are separately addressed tooling companions and never affect semantic execution
identity.

Indexed package meta queries operate over projected semantic indexes rather than
loading dependency source. Explicit module/package handles can observe only
public projected declarations/metadata of dependencies; optional local-private
queries remain local-package authority. Handles revalidate access in the consumer; type identity is not authority.
Staged Code, generic binders, obligations and typed metadata share authenticated
projection. Companions use the generic capsule verified-body format, with bounded
decoding and no source/native fallback. Execute permission is separate from
permission to inspect a body. `Quoted[Sig]` conformance comes only from verified
quotation admission, never from a serialized assertion.

API diff, docs, hover, navigation, explain, and package-impact tooling consume
this model. API diff includes Look/Change/Take, failure and fallible-Take
disposition, From conformance, relations/backing/Disjoint, callable
AccessSummary, execution ceiling, allocation/storage/StorageReclaim,
MustDrop/cleanup, crossing/affinity, representation/layout/open-sum,
native-array element/extent identity, and FFI/native contract. Generated public
declarations are compared as ordinary semantic API with producer identity
available for explanation. Compile-time executable-body identity is not itself a
public semantic API break when the public generated/declaration contract is
unchanged. The exact container encoding is schema policy; semantic content and
identity boundaries are fixed.

C-header emission consumes this projection plus target-bound accepted ABI and
layout plans. It never scans source or invents a foreign representation.

Public text projection includes valid UTF-8, immutability, ordinal laws,
ByteLength, validation/boundary failure, iterator Error/Direct/backing, builder
captured storage and zero-copy consuming transfer, formatting sink/allocation/
capture ceilings, Unicode/globalization data dependencies, and explicit locale
contracts. Public ISA declarations project required target features; portable
Simd projects logical lanes/semantics, never register layout.

Public temporal projection includes nominal type/comparison law, parse/failure,
adjustment/resolver policy, clock effect, monotonic/deadline-domain relation,
wire/schema contract, public generative binder plus scope/nonescape restriction,
and observed TZDB/globalization identity. No invocation-created domain identity
or domain-bearing value is projected.

Public concurrency projection includes crossing/affinity/NoSuspend/Blocking,
heterogeneous `Scope[E]` plus per-spawn T/discharge identity, scope-capture/
spawn-rejection/observe/defer/outcome/discharge law, channel ownership return,
synchronization and atomic requirements, parallel reduction mode, callback
thread policy, public access/disjointness needed for scoped partitions, and only
downstream-relevant stable abstract lock partitions/order edges. Public runtime/
executor configuration constructors, fields, and callable contracts project.
Async companions also preserve closed/open target sets, symbolic task-byte
summaries, typed-root/nested layout requirements, operation kind and retained
producer/consumer/discharge authority and authenticated cancellation-entry
policies when downstream compilation needs them.
The selected native submit entry uses the existing Blocking fact; there is no
independent SubmissionEffect axis. Generic/source-free instantiation computes
the same demand and checks the exact target layout as source-present calls.
Missing, malformed or stale safety facts reject; they never imply finite demand
or nonblocking submission. See [runtime machinery](../std/runtime-machinery.md).
Body-derived task bytes and physical layout are digest-bound executable/async
companion facts. A private body edit invalidates downstream admission plans
without changing PublicContractHash if its public semantic contract is unchanged;
an explicit public bound does participate in that contract. Source-free
non-generic suspending exports need these companions too. Demand accounts for
generated suspending/drain adapters in the final specialized graph.
Scope/Child/event-consumer backing and access partitions use BackedBy,
RetainedUntil, GenerationBound and AccessSummary relations; no spelling-based
borrow-checker exemption is permitted. Hidden generative host relations on
Operation/Executor/IoAuthority survive aggregates and captures even without a
nominal C parameter. Host-exit noescape checks inspect those relations.

Private lock fields, realized worker identities/scheduling state/topology, OS
mutex layout, and runtime observations are excluded.

Adversarial projection tests delete dependency source and compile from the
bundle; lazily load generic private-helper closure, relation/access, target,
native, compile-time executable and tooling companions; prove ordinary hover
loads no generic/compile-time body; preserve PublicContractHash across tooling-
only and executable-body-only semantic-contract-preserving edits; invalidate
actual const/meta consumers when their executable companion changes; reject huge
or malformed counts, hash/reference/cohort mismatch, forged
safety/cleanup/treaty/meta/Disjoint/access facts, native-array const/backing
forgeries, and wrong-target overlays; and verify source-free synthesized
navigation.


## Editor and debugger consumers

The accepted [editor service contract](editor-services.md) consumes this
projection owner. Source-free navigation identifies authenticated public
declarations and visibly synthesized read-only source; it does not promise a
private-local or complete reference index. Display loads only required index,
relation and tooling chunks, never generic/Meta executable bodies merely to
show a signature. Tooling-companion changes may refresh presentation without
changing PublicContractHash. Missing source/index coverage stays explicit.

[Debug information](debug-information.md) requires additional build-matched
source/lexical/location data. Public .bki is not a runtime variable-location
map. Private debug data does not make hidden fields public or weaken artifact
verification. Missing/mismatched companions cannot justify invented source,
layout or live values. These are future consumer requirements, not a claim
that either editor or debugger delivery is already qualified.

## Designed generator projection

[CORE-GENERATOR-001](../language/generators.md) requires the normal authenticated
closure to carry producer factory/result/Next identities, Item/Error and
normalized relation, separate factory/Next effects, finite layout/backing,
exact capture policy and cleanup contracts, and all required resume capsules.
Imported consumers cannot rebind source or rediscover representations. Reject
forged associated values, continuation/cleanup identity and missing capsules;
API diff exposes contract changes. Qualify source-deleted fresh-process generic
and default-method consumers before claiming distribution support. Debug
companions retain generator source origins without making source a compilation
requirement. This is an accepted future schema obligation, not implemented
projection breadth.

## Literal text constants

An ordinary constant member may carry `TextConstantContract` with decoded,
strict UTF-8 bytes. The existing member record encodes those bytes as
`t:<base64>`; its authenticated owner/member key and visibility are unchanged.
Uses normalize to the existing static string expression in ordinary and generic
bodies. No separate text table or static-data lowering path exists.

An exported constant value participates in PublicContractHash. A private
constant reached only by an exported generic participates in that capsule's
hash and body identity, without changing the public contract. An unreached
private constant changes neither identity. Source-free consumers authenticate
and verify the same record and capsule before using the bytes.
