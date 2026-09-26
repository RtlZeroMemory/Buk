# Semantic Context

This document owns semantic identity, interning, binding lifetime, and the
syntax-to-HIR boundary.

Each WorkspaceSnapshot owns one context containing canonical package, module,
declaration, body, symbol, scope, type, substitution, instance, constant,
interface, conformance, conformance-member binding, typed-metadata definition/instance,
using selection, call-target, public-contract, and target-independent
representation identities.

These dense typed handles are snapshot-local and are never persistent cache
keys. Cache boundaries use canonical `PackageKey`, `ModulePathKey`,
`DefPathKey`, `TypeShapeKey`, `ConformanceKey`, `BodyContentKey`, and content
hashes for public contracts, relation summaries, generic/meta capsules, target
overlays, tooling, and native closure. Reuse decodes a stable representation,
verifies it, and interns/rehydrates fresh handles in the current context. No
algorithm replaces typed handles with hash strings, and no handle from one
snapshot may enter another.

Constructor identities include arity, holes, partial application, transparent
aliases, type lambdas, associated constructors, and const/value arguments.
Native fixed arrays are a separate canonical structural type identity
`FixedArrayType(ElementTypeId, NormalizedConstUsize)` corresponding to source
`[T; N]`; they are not constructor application and have no hidden `Array`
declaration/DefPath. Alias and source const spelling disappear after canonical
T/N normalization, so equivalent `[u8; 32]` shapes intern to one TypeId. A
future `type[T] => [T; N]` has ordinary type-lambda constructor identity while
the applied fixed-array result remains the same structural TypeId.

Interface identities distinguish named explicit static generic parameters,
declaration-scoped `opaque Interface` static results, and runtime `erased
Interface` values;
each retains its nominal constraint and normalized associated facts.
The context also interns iterator protocol/adapter/error-merge, callable kind,
capture, execution join, using selection, derive-producer, ordinary function
executable, compile-time invocation/site, generated declaration and frozen-value
identities. Compile-time-only is an inferred fact of an ordinary function, not
a second declaration identity kind.
Callable identities record the canonical `func`, `func change`, or `func take`
invocation kind independently from the callable value's outer Look/Change/Take
disposition and independently from parameter dispositions. Runtime-erased
callables and interfaces carry compiler-owned environment/data, operation-table,
cleanup, representation, and crossing plans; opaque results carry a hidden
static type identity and target overlay token without revealing the type.

The context interns compiler-owned `CapturedCapabilityRef[I]` plans for an
already selected lexical capability. A plan records provider/context reference,
verified operation table or equivalent static plan, backing/lifetime relation,
known provider identity, and crossing/affinity. Capture performs no lookup and
implies no allocation. Runtime provider addresses and allocator/Arena instance
identities remain operands, never generic specialization keys unless ordinary
const rules prove them constant.

Public relation identities are canonical values in one small closed boundary
algebra: Owned, SharedBorrow from a finite stable-sorted source set,
ExclusiveBorrow, BackedBy, InvalidatedBy, RetainedUntil, GenerationBound,
NoSuspendWhileLive, and CrossingRequirement over finite boundary places.
Associated relation descriptors normalize compositions of that algebra and
include Iterator `ItemRelation`; local Origin/Loan/Region/Point graphs remain
snapshot-private. Fixed-array element projections carry `(array place,
normalized index)` identity independent of raw address equality, including for
zero-sized elements, and array/SmallList inline backing is owner-relative for
move/relocation invalidation.

Fallible Take identities record one verifier-proven Returned, Transferred,
Discharged, or Committed disposition for every owner on every failure edge.
Using selection records one formal,
explicit or lexical binding/place, disposition, direct satisfaction/conformance, and
origin, never a recursive lookup sequence. Typed metadata records definition, allowed
targets, canonical fully defaulted stage-stable value, attachment, and visibility.
The typed IDs are `ConformanceMemberBindingId`, `UsingResolutionIdentity`,
`AttributeDefinitionId`, and `AttributeInstanceId`; their names carry no
semantic meaning beyond the owning tables.
FFI identities include C scalar/type, foreign declaration/symbol/logical native dependency,
calling convention/classifier, raw binding, treaty/evidence, nullability,
ownership edge, retention/registration, foreign borrow/invalidator, callback
context, boundary operation, export, unsafe reason/operation/obligation,
trusted authority, and generated-wrapper origin.
Project identities include package-qualified `NativeDependencyId`,
`NativeInputId` (dependency + exact target clause + input key), target-bound
`NativeResolutionIdentity`, verified dynamic-deployment pairing, product
boundary, target-bound `ProductNativeOutputIdentity`, and normalized
`RuntimeDestinationIdentity`; FFI facts reference them
rather than creating a library identity.
Text/SIMD identities include valid-UTF8 admission, text backing/boundary,
builder storage/transfer, Rune/Grapheme iterator, UnicodeData, normalization/
fold/caseless, FormatExpr/formatter/sink, comparison/key, Locale/Collator/
GlobalizationData, logical vector/lane/mask/arithmetic mode, ISA operation,
feature requirement, and guarded-feature fact. Physical registers are absent.

IDs are opaque typed values. Numeric range, table slot, or name spelling never
has semantic meaning. Consumers cannot mix IDs from different snapshots.

Binding resolves modules/imports/visibility, names/calls/interfaces, types and
constraints, constants/patterns, typed failure and conversion, ownership,
borrowing, resources, backing/provenance, effects/allocation/execution/crossing,
and compiler primitive identity.

Binding recognizes the dedicated `[T; N]` type production before ordinary
nominal generic application, evaluates N through the one const evaluator to a
stage-stable `usize`, interns the structural fixed-array TypeId, and rejects the
legacy nominal `Array[T,N]` spelling. Array literals bind to that same identity;
repeat literals prove Copy and preserve one-evaluation semantics. Indexing a
fixed array creates an authenticated element place and direct element Take is
rejected when it would create an uninitialized hole.

Binding classifies each neutral postfix bracket once as `GenericApply` or
`Index` from the resolved base category; neutral syntax never enters HIR.
It resolves constructor application and associated bindings before
callable/iterator satisfaction. It records structural Copy, nominal Eq/Hash/Ord
coherence, Clone/ToOwned/Retain disposition, selected iteration mode,
CollectError identity, using/execution joins, and each explicit conformance's resolved
function target/default plus specialization parent. Matching inherent members
never create a conformance candidate by themselves. Inherent member identity is
the owning type plus ordinary function-declaration identity; no reopening or
extension-block identity exists.

Stable semantic-view schemas project canonical facts; they are not wrappers
over context tables. Meta receipts, executable blobs, generated sets, origin
DAGs, and artifacts remain independent query values.

A short-lived typed body may exist inside TypecheckBody. It is never serialized,
projected, imported by backend, or retained as a workspace IR. HirBody is the
first durable body product.

The context owns canonical identity, not every compiler artifact. HIR, MIR,
analyses, .bki, diagnostics, and target codegen plans are independent query
values referring to IDs or narrow immutable views. Target layouts and pass
proofs do not live in the context.

Mutable intern tables are permitted internally. Publication is deterministic
and atomic; cancellation/failure exposes no partial universe. Every retained
product carries the generation needed to validate its references.

Verification rejects unresolved accepted types, foreign-snapshot IDs,
contradictory facts, ambiguous calls/conformances represented as success, unsupported
success, malformed/noncanonical fixed-array T/N identity, and binder storage
escaping into durable products.

Temporal identities distinguish every exact/civil/offset/zoned type, TZDB
family/version/content/generator, resolver/adjustment, codec/schema, wall-clock
effect, scoped generative monotonic domain, and Deadline domain. Concurrency
identities distinguish execution context, Scope failure type, each Child result
type/discharge plan, Send/Share/Sync/ThreadLocal/NoSuspend, Lock and
abstract partition, Guard, pending synchronization, channel transfer, Permit,
AtomicPlan/order, happens-before edge, and LockOrderSummary. None is a string or
backend attribute.
