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

## Binder nodes, layers and body frames (PERF-IDENTITY-001 T4.7 phase 1)

`Binding.bindModuleCore` demands the binder's cross-body steps as nodes
(`Binding/BinderNodes.fs`), in canonical order:
- the `Headers` and `DeclarationConformances` prefix (one package node, R46);
- `HeaderBodyScc`: today's global bare-`fails` round loop (R44); each inference bind runs
  in a speculative `LayerScope` frame that is discarded, so it leaves no orphan state (R45, R63);
- `DeclarationLayer`: the frontier freezes after `HeaderBodyScc`;
- `Body(declaration key)` for every ordinary body in header order, each committed in that order;
- `DefaultWitnesses`, `Conformances`, `ApplicationClosure` (canonical request order, R34),
  `RecursiveStorage` and the function-fact nodes (`Exits`, `Effects`, `Take`, `Execution`),
  each with its own diagnostic slice;
- the `Publish` suffix.

`Types/LayerTable.fs` owns the frames over every shared binder store:
- `LayerMap`, `LayerSet` and `LayerList` journal their writes only while a speculative frame
  is open. A discarded frame undoes them in reverse order. For a frame that only adds, this
  keeps every store's enumeration order (removals refill the freed slots in insertion order);
  undoing a `Remove` restores the entry but may move it to a new slot, so a store with removals
  keeps its contents, not necessarily its enumeration order. The cursor is never rewound, so
  no identity is reused. The binder's module-state lists (synthetic type templates, pattern
  call checks, fixes, inference and authority facts, unsafe operations, suspension holds,
  cancellation edges) are `LayerList`s of the same scope: one rollback mechanism (R83).
- A body frame (`BeginBody`/`EndBody`) journals nothing. It records the body's **touch
  sequence**: in order, every keyed overlay entry the body creates and every one it reads that
  an earlier body created (R67 i). An entry (`OverlayEntry`) lists the identities it claims
  and the entries its creation created or read, so a hit re-emits the whole entry.
- Keys (`OverlayKey`): a structural shape is keyed by its content (`stableTypeKey`); a
  derived entry by its role and subjects (a function or interface application by template
  and arguments, a materialization or representation by its application, a collection
  cleanup by its owner, a default-noop conformance by interface and payload, an erased
  boundary by interface and arguments); an owned entry (closure or thunk function, closure
  environment, generative domain, constant initializer, opaque boundary) by its role and
  ordinal within the body. Locals and cleanups are body ordinals.
- At `EndBody` every identity the frame allocated, locals and cleanups excepted, must be
  claimed by an entry the frame created; otherwise the bind fails closed (`BND002`).
- Every read API of the shared stores records its hit at the read site: the catalog's
  `try*` lookups (by identity and by shape), the materialized field and case lookups of
  `TypeDefinitions` (the application's shape, then its `materialization` entry), and the
  representation read. After `EndBody`, `BinderNodes.body` enumerates the product's function
  and thunks through `BoundRewrite` and fails closed (`BND003`) on any overlay identity that
  the touch closure (every claim of every entry touched, transitively) does not claim, its
  own locals and cleanups excepted (R83).

Dense identities are assigned in canonical commit order (R67): bodies commit in header order
and each contributes its touch sequence, skipping entries already assigned. A fresh bind
allocates serially from the frontier, which equals that merge, so outputs are unchanged.
`BinderNodes.replayCommit` is the commit itself: it maps a product's identities into a target
snapshot, reusing the identities of entries the target already holds (by spelled key,
`spellEntries`) and allocating the rest in the product's order. `BoundRewrite` is the one total
identity rewriter over bound functions; the commit translates a product through it. Sprint 5
binds bodies isolated against the frozen layer with provisional identities and merges them
through the same commit (R67 iv).

## Cross-request body replay

`BinderNodes.ordinaryBodies` demands the `Body` family on the workspace executor
only when that executor is retained. A fresh one-shot compile captures no body
write log or claim walk. Header-affecting inference remains the global
`HeaderBodyScc` node (R44/R93); retained bindings measure its per-request cost as
`binder-header-body-scc`. HIR lowering and verification remain whole-package
operations, carried with fine-grained dependency recording to PERF-PARALLEL-001.
`CompilationDriver.Imports`, `DriverImportProduct` and `ConsumerBinding` own the
active import preparation. A frozen whole-closure import bottom layer is carried
to PERF-PARALLEL-001 (R104/R114). The current exact key binds its import environment
and the post-header frontier.

Ordinary Body declaration prefixes come from FunctionKeys at completed headers,
using the same module/type/conformance/default rule as bound functions (R121).
Header key derivation runs in the existing discarded LayerScope frame: structural
type-key memo offers cannot alter the declaration catalog before body write
capture (R124). Generated functions remain part of their parent Body product.

For a retained body, layered-store writes are typed `StoreMutation` values with
locators: root registration ordinals or child-store keys. An entry owns its
consequent writes; replay applies them only when that entry is newly allocated,
and always applies the body's own writes. Touches record local and cleanup
cursors so a replayed shared entry interleaves its allocations exactly as a
fresh bind does. Mutable records are copied once per replay and shared references
resolve to that copy. Frozen declaration headers and syntax references resolve
against the current layer. `ModuleScope.Reported`, body-local inference facts
and keyed lazy declaration completions participate in the same write log.

`BodyReuse.encode`/`decode` own all declaration-relative positions (R94-a).
`BoundRewrite` translates identities and every source range in bound trees.
`ValueRewrite` translates the store values through cached per-type plans;
NR1-REPLAY1 permits reflection only at this owner. Its reentrant metadata-plan
lock covers construction and lookup, including recursive placeholders; value
traversal runs after the lock is released. Construction failure clears all cached
plans and their schema dependencies, so a descendant cannot retain an abandoned
placeholder. An unresolved placeholder or unsupported value fails closed with
BND006. Coverage follows only the requested inventory's schema dependencies,
including absent union cases, independently of earlier unsupported-value probes.
BND002 still rejects unclaimed allocations; BND003 checks
the claimed identities of kept products through `BoundRewrite` before capture and fails on unmapped
replay identities. The registered-store plan coverage, package-state audit,
range-shift oracle and replay-versus-fresh corpus sweeps in `BodyReplayTests`
exercise those contracts. `BodyReuseParityTests` uses the full incremental
comparator for imported programs, cross-body fact edits, generic requests and
work/capacity outcomes. Requested applications replay in canonical body/touch
order, including entries read from a preceding body; speculative inference
rounds contribute no requests (R34/R83).
