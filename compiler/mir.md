# Mid-Level Intermediate Representation

Text literals share one private immutable byte owner from binding or capsule
decoding through HIR and MIR. Construction copies once; inspection cannot mutate
the retained payload. F# content equality and ordering and the canonical byte-array
fingerprint encoding stay unchanged. The private owner's debug display has its
own depth bound, so deeply nested `%A` inspection can truncate sooner; it does
not supply an admission identity or emitted literal bytes.

This document owns the single phase-typed MIR, semantic operations, phase
transitions, verification, and backend boundary.

    MirBody[SemanticGeneric]
      -> MirBody[Instantiated]
      -> MirBody[Specialized]
      -> MirBody[Primitive]
      -> MirBody[CodegenReady]

These are states of one schema. MIR has functions, locals, single-assignment
temporaries, places, basic blocks, and one terminator per block. LLVM owns
general SSA optimization.

Current verification shares immutable program facts within each existing
phase: an ordered conformance index, original application/conversion provenance
and per-function dominance bitsets. Borrow graph/recovery facts have the lifetime
defined by the [borrow owner](borrow-solver.md#performance-discipline).
Bodyless borrow-shape queries retain completed acyclic answers only for a frozen
resolver; the binder's growing semantic context remains demanding. Summary
iterations memoize relations only while the constant-normalization request
counter is unchanged and publish function-map snapshots without changing SCC
boundaries, duplicate-ID fallback, budget charging or diagnostic order. These
remain shared facts under the existing admissions.

A materialized generic application is verified with its template's source-local
facts at every phase (decision APPFACTS1). Lowering records each application's
template-to-copy local mapping in `ApplicationLocals`; instantiation drops the
application rows it no longer dispatches through but keeps the mapping (adding
the rows of the conformance methods it interns), no later transform changes it,
and the authority seals it (`EventEffectAuthority.ApplicationLocals`, MIR063
when a body's mapping differs). `BorrowModel.boundaryLoanProgram` reads only
this mapping, so SemanticGeneric, Instantiated, Specialized and Primitive map
the same declared and pattern locals onto an application.

`MirFacts` owns raw function structure and ordered source observations, shared
only for an identical immutable function through the opaque phase lineage.
Weak keys permit obsolete and failed descendants to be collected. Ordered
duplicate rows remain available to admission; lookup tables retain last-row
precedence. No-op argument-window and retirement transforms preserve the
original function and value graph while retaining every existing work charge.

`MirContracts` also shares raw source tables through that opaque phase lineage.
One bounded entry guards all six ordered block, local, pattern-local, point,
function-origin and local-origin tables. It retains duplicate and invalid-row
facts, not an admission result. Source-map authentication, current unsafe
observations and consumed unsafe origins, and the current SemanticGeneric
function domain are checked on every admission in their original diagnostic
order. Raw entry points derive fresh source facts.

## MIR query products and phase-chain registry

`MirWork.Families` demands MIR products through the existing query executor.
`MirLowered(function)` owns body lowering, `Contracts(scc)` owns inference for a
call-graph component, and `Verified(function)` owns Production verification at
SemanticGeneric. The certificate and candidate-lowering channels they replace
have been removed. Repair candidates currently lower and verify on a fresh
executor; sharing the parent's workspace executor needs the integration request
scope described in the [query owner](query-engine.md).

Function products use
`<Family>:<pkg>@<target>/<FunctionKey digest>@<input hash>`.
`Contracts` uses the digest of the sorted component member keys in the function
slot. The target identifies the compile unit because library work receipts are
per package and target. No demand-order counter enters a key. Input hashes bind
the current dense identities and source positions as well as the semantic
inputs: shifted IDs or positions cause safe misses. Stable payload translation
and declaration-relative MIR fingerprints remain carried work, so an edit
earlier in a file can miss otherwise unchanged later functions.

MIR local numbering belongs to `MirIdentityRename` in `MirLocals.fs`. Lowering
ranks each function's HIR declared, parameter and pattern locals from 1, then
numbers temporaries in allocation order. Application copies use their own
local space. `Context.NextLocal` remains the binder's package-wide frontier;
MIR does not advance it. A later transform allocates through
`MirFunctionLocals.next`. Blocks, points and loans keep their existing local
numbering; BlockIds are not densified because the async ABI digest reads them.

Contract inference records `ContractRow` and `BodyRow` reads separately. A
contract read includes the callee's header, relations and access summary; a body
read includes its blocks. Equal contracts cut off caller inference even when a
callee's body changed. Lowering and verification cache complete immutable
results; verification retains no mutable borrow solver or callback. The
`BorrowIssue` weak memo belongs to one `BorrowOriginFacts` value and does not
provide cross-request admission.

`MirPhaseChain` owns ordered, endomorphic passes at one phase. Specialization and
primitive lowering remain typed transitions because they change the admitted
phase and transport authority and relocation facts. The first registry slot is
the ready chain, applied by `MirAdmission.codegenReadyWithChain` after Primitive.
Its first pass is `codegen-ready`. That pass declares itself uncached: its cheap
per-function rewrite costs less than fingerprinting it. A Specialized or
SemanticGeneric slot uses the same registry, with one phase-local chain
declaration applied within its existing admission transition; those additional
slots are not currently instantiated.

To add an optimization at an existing slot, register one `MirChainPass`:

- `Name` names the pass and its query family; `Phase` names its output phase.
- `Check` names the verification hook run immediately after that pass.
- `ProgramPass` rewrites the program. `FunctionPass` supplies `Rewrite`,
  `Interprocedural`, `Cached` and `Reads`.
- `Reads` declares each callee row and its product kind: `ChainContract` strips
  blocks, while `ChainBody` reads the whole row at this pass's input or output.
  `Rewrite` obtains those rows through its supplied reader. The key hashes the
  input function and every declared read, including absent rows. An observed
  undeclared read makes the result transient.

Admission folds passes in registration order. Every pass runs in its named work
segment and is followed by its hook: Paranoid verifies fresh, Shadow records
rejections, and Production trusts the admitted transform. A cached per-function
pass publishes one executor product per function; a hit replays its captured
work. A change to a declared callee body invalidates body readers; an equal
callee contract keeps contract readers reusable. Program passes are not
independently cached per function.

Interprocedural function passes run bottom-up by call-graph SCC. Within the
reader's own SCC, including an already visited member, the reader sees the
pass's input. Across components it sees a completed callee's output of this
same pass. Reading an unfinished other component fails closed with `MIR089`.
Absent rows remain absent. This CGSCC rule gives recursive components a coherent
input and prevents demand cycles; it does not recursively nest family demands.
`Instances(package)` remains the `InstantiateMir` driver query over the existing
iterative FIFO materialization worklist in canonical request order. Per-instance
reuse awaits stable translation.

Shared-catalog access can make work depend on the invocation's mutable catalog.
`QueryTransience` has three declarations: `Refuse` rejects an escaping transient
child, `Propagate` makes its parent transient too, and `Scope` stops propagation
at the query owning that catalog's lifetime. `MarkTransient` returns the computed
result without retaining it and folds its work into the parent capture. MIR
family products declare `Propagate`; `MirGeneric` and `InstantiateMir` declare
`Scope`. A rejected verification, substitution/normalization/failure or crossing
catalog access, or uncovered callee read therefore recomputes when demanded
again. Content-keyed substitution interning is carried work; retaining a
catalog-dependent result without that mechanism would break exact work replay.

The executor owns capture and replay through `ReplayWorkOrRaise`. Deterministic
request counters such as `functions-lowered`, `contracts-inferred`,
`functions-verified` and `functions-verified-transient` count computations and
are separate from work charges and product identity. Dense-bound misses and
transient recomputations reduce reuse but preserve the fresh result and work.


Every MIR transition runs under the request's `MirWork` capability (`Check`,
`CheckVerify`, trace capture and replay through the query executor, ruling R52)
and records a `MirWorkTrace` beside its admitted body, never in a fingerprint:
the phase's whole charge sequence and its segments in canonical order, one per
function it lowers or verifies (`FunctionWork`) and one per named program-wide
product (`ProgramWork`: await planning, contract inference, the instantiate,
specialize, primitive and codegen-ready transforms). Attribution is outermost.
Work outside every segment (program-wide verification) is counted in the phase
trace only. BlockIds, program points and loans were already function-local
(blocks from 0 per function, points per body, loans per pipeline); BlockIds are
not densified because the async ABI digest reads them.

## Semantic operations and verification

Collection Add/Set cleanup flow follows its two dispositions. After receiver/index
evaluation, success consumes and disarms the incoming payload; rejection keeps
the pre-payload cleanup stack until construction of the rejected value transfers
the owner. Verification and cleanup elaboration use the same edge-specific rule,
including residual nested payload expressions and zero-sized logical owners.

Expression lowering preserves source-order evaluation and value snapshots
across later operands that create checked/failure/Panic control flow. A delayed
effectful value cannot be emitted after a subsequent operand merely because
it is represented as a MirValue. The shared lowering owner materializes the
necessary ordered values and verifies their edge/disposition facts. Arrays,
tuples, products and calls use this same invariant; the backend cannot repair
order or choose Panic versus Trap from a method name.

`MirSnapshotLocal` evaluates a compiler-created operand temporary once while
retaining its original argument place for boundary borrowing contracts. Ordinary
reads use the stored value; a source-authored binding uses `MirInitializeLocal`
and keeps its normal detached-value semantics. `MirStoreLocal` overwrites an
existing local. Lowering emits `MirInitializeLocal` only for fresh, declared
storage; independent flow admission rejects a second initialization before a
storage end or new declaration, including storage initialized on only one incoming
path. Borrow accesses read the incoming value but
do not infer an overwrite of prior storage from declaration adjacency. Immutable
snapshots likewise initialize fresh storage; their incoming values retain ordinary
read and borrowing accesses. Computed Copy arguments lent by address stay in the
caller-owned storage beyond their statement and nested blocks, including across
suspension; a loop iteration ends that backing before reusing its storage.
Condition-created backing lasts through that iteration's body, and ends on its
false edge or any body exit. Snapshot destinations are immutable
and have one definition after their declaration in the same block. An unresolved
generic snapshot is restricted to a local observation in SemanticGeneric. The existing instantiation owner retains storage
for Copy instantiations and removes the temporary for non-Copy Look aliases.
Every snapshot reaching CodegenReady has a proven Copy type.

`MirStorageDead` marks where a source local's scope ends. MIR lowering emits it,
in reverse declaration order, for the locals that a nested scope declares: an
`if` branch, a loop body, a block, a match arm (its bindings), and the branch
that a condition's `is` bindings guard. It is emitted at the scope's
fall-through end and at every `break` or `continue` that leaves it. Function-level locals end at
the function exit instead. The borrow solver treats it as the end of the
local's storage: every live loan of the local conflicts there (SEM202, "goes
out of scope"). The store that initializes the local's next declaration on a
loop's next trip begins new storage and is not a second write of the old one.
The event removes the local's available value and ends a loan whose every
carrier has left scope. A carrier that survives in an outer local keeps its
loan live; redeclaring an ID alone never kills it. Scope ends emit no code;
frame slots carry no lifetime markers yet. Pattern bindings retain their exact
name ranges through Bound/HIR and MIR local origins for source diagnostics;
synthetic and rehydrated bindings retain synthetic origins. Named bindings in
short-circuit operands belong to the enclosing source scope; only expression
temporaries end at the operand exits. For negated, `or`, guard and value tests,
a scope end stays at its actual lexical boundary, even when only some incoming
paths activated the local. MirFacts owns the settled possible-activation product:
whole definitions activate storage; declarations and storage ends reset it;
incoming paths union their active storage. Lowering omits an end only when no
activation can reach it. Independent admission rejects unknown storage, an end
before any reaching activation, repeated ends without reactivation and a fresh
initialization that overwrites storage active on any incoming path. Reads retain
definite-assignment and ownership checks; an inactive path needs no load or reclaim.
The same rule keeps conditional Copy backing alive through later uses in its loop
iteration instead of moving its end before an inner join.

`MirViewReplace` exchanges a `MutView[T]` payload and returns its previous
owner. It has no old-payload reclaim: the returned owner receives the ordinary
disposition. Replace's receiver is a held place under the canonical argument
window, as Set's is; a later argument that rebinds or writes it is SEM202
(decision BP-REPLACE-RECEIVER). Its result has a separate carrier. Set uses the existing authenticated empty-path field store
and StorageReclaim rule. Payload observations recover dependencies from the
reached storage; writes retain the incoming payload's dependencies there.
Parameter retention still follows the existing Change contract (BA8).

Source `and`/`or` lower through ordinary CFG branches, never eager binary
evaluation. The shared condition lowerer routes If, While, match-arm conditions
and Boolean values, carrying successful `is` bindings only to dominated edges.
Value expressions use ordinary result locals, assigned only on reachable normal
successors. A Never RHS creates no invented value or join assignment. Existing
ownership, cleanup, borrowing and async verification apply to these branches.

SemanticGeneric retains resolved generic operations, typed success/failure/
Panic continuations, logical use obligations, ownership/loans/provenance,
StorageReclaim plans, allocator/storage identity and CapturedCapabilityRef
operands, callable/dispatch representation identity, execution mode,
erased-environment cleanup thunk, fallible-Take dispositions, finite boundary
relations/associated descriptors, iterator/collection domain operations, and
native fixed-array semantic operations. It also retains resolved static-
interface identities and explicit erased-interface dispatch; erasure never
implies allocation or ownership storage.

Native fixed-array MIR uses the canonical structural `[T; N]` TypeId and keeps:

- normalized compile-time N;
- ordered element initialization and repeat evaluate-once/Copy semantics;
- element Place projections independent of raw address equality;
- checked/proven index semantics;
- partial initialization/disposition for resource-bearing construction;
- inline owner-relative backing and relocation invalidation;
- authenticated View/MutView/Span construction;
- Iter/Mut/IntoIter ownership and ItemRelation facts.

It never models `[T; N]` as a nominal `Array[T,N]` call or as pointer+length
runtime storage. Direct Take of one element that would leave a hole is not an
admitted operation.

The schema owns `BlockId`, ordered basic blocks, typed locals/places,
single-assignment temporaries, operations, and exactly one terminator. Core
terminators are Goto, Branch, Switch, Call with success/failure/Panic edges,
Return, Fail, Await, Cancel, Panic, and Trap. A verified no_panic Call omits the
Panic edge. Panic propagates through statically elaborated caller cleanup to its
caller or a declared containment boundary; it is never typed failure. Trap is
a fatal terminator with no frame-cleanup edge. Phase-indexed operation unions
make illegal semantic/primitive mixtures unrepresentable.

Iterator creation, Next, adapter composition, Collect, callable invocation,
constructor applications, fixed-array Iter/Mut/IntoIter, Copy/Clone/ToOwned/
Retain, and their static call/storage identities and Iterator ItemRelation remain
semantic operations through specialization. A Call carries a selected `using`
place as an ordinary argument operand; MIR has no implicit-resolution or
`using`-specific operation. Fusion preserves item order, strict failure merge,
execution, backing/relation descriptors, allocation, and residual discharge.
Lazy FlatMap is rejected unless an inner iterator's backing is external/stable,
the outer item has an independently stable address, or explicit stable storage
prevents a movable self-reference. Inline fixed-array/SmallList backing therefore
cannot be silently treated as independently stable after adapter movement.

Catch redirects a failure continuation. Attempt joins it into Result data. Try
branches Result data back to failure. Typed failure is not immediately lowered
to a tag.

Ordinary integer arithmetic remains `MirCheckedBinary` through CodegenReady.
Nominal comparisons reuse interface-call specialization and the existing
success/failure/Panic continuations; Ordering tests use ordinary sum tests and
Boolean negation. Primitive Boolean ordering uses unsigned i1 predicates, so
false precedes true. No comparison-specific call or backend dispatch route exists.

Signed negation uses same-width zero minus the operand, with the same checked
Panic continuation. A raw nested `MirNegate` is rejected by the shared admission
guard, including when nested inside another checked operation's operands.
Add/subtract/multiply lower through LLVM overflow intrinsics; divide and
remainder branch around zero and signed MIN/-1 before the raw operation. Every
invalid edge enters the ordinary Panic continuation and its expanded cleanup.
Only authenticated proof may remove a check; there is no parallel unchecked
lowering for an admitted ordinary operator.

`List.AddReserved` also uses `MirCheckedBinary`: exhausted reservation enters
controlled Panic, discharges an incoming resource payload once, and then follows
caller cleanup. It never substitutes Trap. Raw checked operations inside values,
missing snapshot initialization, and malformed success/Panic edges are rejected
before backend emission. Operand admission scans left to right: an exit before
an ownership transfer retains the original owner, while an owning prefix before
a later exiting operand requires an explicit disposition and otherwise fails
closed. This applies equally to call, product, sum and fixed-array operands.
Fresh invoke success/failure values with MustDrop or StorageReclaim obligations
must enter an owner or consuming operation exactly once in their result block.
The verifier indexes these obligations by continuation and does not let an
unmaterialized owner cross a later branch. Observation and discarded values are
not dispositions. Ownership-bearing IntoIter results must themselves be consumed;
terminal discharge remains a separate operation. Once materialized, the existing
local/place ownership and cleanup flow owns subsequent exits.

The existing storage-construction terminator carries an optional
`MirInitializationPlan`. Its initializer identity and dedicated Panic successor
are verified against the infallible Direct callback contract. Captures have
contiguous positional indices, matching nested types and valid Change places;
ordinary argument verification authenticates the signature prefix. Repeatable
captures use Look/Change or proven-Copy Take without retirement or cleanup
transfer. It commits exactly
one logical element after each successful callback and store, in ascending index
order. On controlled Panic, the explicit Discharge/StorageReclaim policy disposes
of precisely `[0, initializedCount)` in reverse and reclaims backing storage;
control then enters the ordinary MIR Panic continuation for enclosing cleanup.
Zero-sized elements remain distinct logical owners. Allocation rejection occurs
before any element is initialized. Success transfers the complete prefix into
the resulting owner. OwnedArray uses this plan; Box, Shared and empty List
construction have no element-initialization plan. LLVM consumes verified plan
truth rather than discovering an initializer from an owner or argument shape.
Specialization maps the initializer identity and removes a Panic edge only when
the same call-effect analysis proves the specialized target cannot panic.
Raw aggregates have no implicit recursive Discharge policy; unsupported partial
construction remains rejected before execution.

Owner replacement retires only the old place. Its verified StorageReclaim plan
names that local or field place, so assigning the new owner cannot reclaim the
new value or silently discard an obligated old value.

Ordinary Branch plus Return, Fail, Break/Continue CFG edges, Panic, Trap, and
other Never-producing terminators own divergence. MIR has no standalone Guard
operation. Compile-time metadata has already been consumed and creates no
runtime MIR operation or reflection table.

Instantiated fixes concrete generic/type identities. Specialized consumes
dispatch, callable, capture, allocator, execution, target-independent
representation or ModeledTypeLayout facts, ownership, target,
and profile facts while semantic fusion is still possible. Native-array N is
already part of structural type identity; specialization may use it for a real
semantic/optimization decision but must not manufacture a nominal array generic
instance family.
Specialization resolves Selectable calls. A Direct selection removes Await and
all frame/scheduler machinery; a Suspending selection retains the suspension
path. Unresolved or runtime-erased Selectable execution is rejected before
Primitive MIR.

One predicate names the storage owners (`MirStorageOwners` in `MirFacts`):
`Box`, `List`, `OwnedArray` and unmarked `func take` callable roots
(`CallableContract.storageRoot`, CE1) and every aggregate that reaches one
through a field, a case field, a SmallList payload or a non-empty fixed-array
element. `MirTransforms` reclaims by it (a callable root's reclaim discharges its
environment through the descriptor's cleanup word), the verifiers' storage-reachable
set (`MirFacts.storageReachableTypes`) and `LayoutPlan`'s storage and discharge
seeds read it, and `MIR042` checks over its reaching set that no such owner,
root or aggregate, survives a controlled exit unreclaimed. A closure plan
reclaims an unmarked callable Take capture (`Reclaims`) and keeps an action only
for an obligation-class one; `MIR079` rejects a semantic action (a static
`@cleanup`, a deferred thunk, an intrinsic discharge or a nested `must_drop`
callable cleanup) in the plan of a closure typed as an unmarked callable, and
accepts an unmarked callable capture either reclaimed or disposed of by a moved
`use` registration. A `must_drop` callable is a MustDrop root, so `MIR055`
covers it like any MustDrop owner. A `use`-bound Take callable on a failure edge
is disposed of by the expanded `MirCallableDischarge` that the call contracts
read (`EnvironmentDischarged`).

Primitive elaborates compiler-owned StorageReclaim at final storage-owner
death, static LIFO semantic cleanup for armed `use`/`defer` on normal,
typed-failure, cancellation, and Panic exits, failure/Panic ABI control,
Suspending state machines, runtime/domain/view operations, captured capability
representation, fixed-array address/index operations, and memory/control flow.
StorageReclaim is Direct, infallible, noalloc, no_panic, no_trap, may specialize
to no-op for grouped backing, and never recursively discharges semantic
elements. It reclaims the backing of every storage owner the final owner
transitively owns, nested and recursive owners included: a recursive owner's
reclaim is one per-component reclaim routine that the backend elaborates from the
layout plan's recursive components, so MIR adds no operation for it. A raw
`[T; N]` owns no separate StorageReclaim plan. Resource array
prefix cleanup/disposition is semantic ownership work proved before Primitive;
it is not converted into a universal destructor table. There is no runtime
semantic cleanup armed flag. Trap lowers as a fatal terminator without a cleanup
successor.

Suspending lowering uses one stackless resume ABI and a worker trampoline.
A verified frame holds the invocation state and at most one child continuation;
resume never recursively calls another resume. Root envelopes also contain
task/capture/result storage and exist even for Direct spawned work. Nested
completion copies its parent before release; root publication transfers its
envelope to the observation owner before reclamation. Direct specialization
deletes the suspension ABI for that call.

After specialization, the final graph (including generated suspending adapters
and exit-drain states) produces authenticated async-companion TaskBytes and
ChainBytes for closed acyclic calls. They cover the root envelope with its typed
output plus the largest live frame chain in bytes, with the per-target frame
unit and alignment charges. Cyclic/open dispatch requires an explicit byte
budget. Admission reserves one continuation region covering the logical size
before invocation, and nested frames are bump-allocated inside it. Bounded
tasks cannot exhaust storage in nested calls. Budget overrun drains and cancels
only that task with FrameBudget; root admission/overrun becomes host Capacity.
A terminal unobserved root retains its region. RuntimeHost preallocates aligned
pools; no hidden heap, native-stack retention or hostwide nested-capacity
cancellation remains in the accepted design.

Authenticated cancellation-entry plans establish Shield's mask before a poll
and invoke a committed root/deadline action before observing cancellation at
its first boundary. Caller-side eager cancellation cannot bypass those entries.
This uses the one continuation/cleanup route and is verified independent of
function spelling. FrameBudget still forces drain even inside Shield.

Exit-drain states retain all loan targets before Direct cleanup on return,
failure, cancellation and Panic. LeafLock regions and native producer rights are verified
before CodegenReady. The exact transition owner is
[runtime machinery](../std/runtime-machinery.md). These are accepted target
requirements; current bounded lowering evidence does not establish their full
implementation. ASYNC-FRAMES-001 replaces the old per-call route in one slice.

CodegenReady contains only verified primitive operations and fresh proof facts.
Only it reaches ABI/layout and backend. For fixed arrays it contains target-
valid element stride/layout, address computations, and any remaining checked
bounds branch; a proven bound may erase the check. N=0/ZST lowering may elide
physical storage while preserving typed logical place/ownership truth.

Parameter passing is a function of a verified signature, owned by
`MirParameterPassing`. Change is passed by address and Take by value. A Look
receiver or parameter is passed by address exactly when a shared-borrow or
backing relation of its signature names it as a source and its own storage
can back a view (an aggregate with fields, cases or elements), so a view the
callee derives from it addresses the caller's place rather than a copy in the
callee's frame; a handle (view, span, pointer, heap owner, callable) lends only
what it points to and stays by value. A dynamic boundary cannot rely on
relation facts, because an empty callable contract is no independence proof
and one callable type accepts many targets: callable values and erased
interface slots pass every Look parameter whose own storage can back a view by
address, and an erased slot's receiver is its data pointer. Foreign functions
keep the C convention, and a C export that would need a by-address Look
parameter is rejected (`ABI017`). The ABI plan records the passing of every
local and imported function, interface slot and callable type; declarations,
calls, callable adapters, closure and erased thunks, async entry ABIs and
runtime-host programs read that record, and an adapter loads the value for a
by-value target instead of lending a copy in its own frame. A computed Copy
argument lent by address is materialized as a caller-owned MIR local, so a
returned view retains that place across later statements and suspension. A
computed non-Copy argument has only statement lifetime unless the source binds
it to a local first. An async child may borrow only a place its caller's async
frame retains.

A caller applies `CallableContract.callerRelations` to a callable call. Stated
result facts retain their exact authority, backing sources and nested result
paths. With no result fact, a borrow-capable result depends on each possible
source: Look arguments lend shared authority, Change arguments exclusive
authority, and the surviving callable environment lends according to its
invocation mode. A `take` invocation cannot return a borrow of its destroyed
environment. An exclusive result with multiple alternative Change sources
requires explicit facts because conjunctive exclusive facts cannot represent
that choice. HIR relation inference, MIR relation inference and the borrow
solver use this one rule. The
borrow solver rejects a call whose result borrows a lent Look argument when
the same call receives any part of that argument's place as Change (`SEM125`), and issues no loan for a result that
borrows a string literal argument, whose backing is static.

No phase of runtime MIR contains unresolved Meta requests, derives, quotations
or splices. Generated code has already entered ordinary verified semantics.
Evaluator-target bodies use the same MIR operation meanings, with explicit
compile-time handle/host-operation admission and logical target memory. Such
bodies are not native `CodegenReady`; compile-time-only types/operations must be
eliminated before the runtime Primitive boundary. The driver request contract
distinguishes these uses without adding a parallel lowering or bypassing the
phase identity and verifier obligations below.

Primitive Shared operations are Create, Retain, ReleaseStrong, Downgrade,
Upgrade, and ReleaseWeak under SharedControlBlockPlan.

Foreign semantics retain raw-call identity, ownership edges, Out transitions,
detach, retained loans, callback/trampoline policy, and export provenance until
Primitive. `ForeignCallWithErrorCapture` is one ordered operation: lowering
cannot place a clobbering call between the foreign call and errno/GetLastError
capture. Primitive foreign calls, extern callbacks, exported entries,
packed/unaligned access, union copies, and completion adapters carry verified
plans. Generated wrappers are ordinary MIR, never pre-checked injected IR.
Native `[T; N]` receives a C fixed-array realization only from an authenticated
CAbiSafe/target plan; MIR never performs implicit C array decay.

Builder Build is a consuming owner transfer with identical storage identity,
cleanup disarm, and no copy/allocation operation. Text admission/slicing and
Rune/Grapheme iterators retain UTF-8/backing/data facts. Formatting remains
typed segments/placeholders and lowers directly to the chosen sink.

Specialized MIR preserves fused loop/range/provenance and checked arithmetic
through vector planning. Primitive introduces logical vectors, masks,
full/partial memory operations, gather/scatter, shuffle, reductions, tail
control, and target-constrained ISA operations. Native array/Span loops feed the
same range/bounds/vector analyses; exact N may strengthen proofs but does not
create a separate optimizer. CodegenReady verifies every
range/bounds/alias/alignment/overflow/dependence/lane/feature proof and fallback.

MIR verification covers phase legality, CFG, facts, generics, ownership,
complete per-failure Take disposition, relation descriptors, StorageReclaim,
cleanup, failure/Panic edges, fixed-array type/N/count/index/partial-init and
resource-disposition invariants, and backend readiness. Production verifies
functions at SemanticGeneric, and checks Selectable functions whose execution
resolves to Suspending at Specialized. Paranoid also checks each subsequent
transition; Shadow records those skipped checks beside Production. A sealed
input carries its exact phase and authority and is not verified again merely
because a consumer reads it.
Passes declare proof preservation or invalidation. Generic MIR is body-identity keyed; concrete
products include instance, target, profile, imported body, and optimizer policy.

The five phase identities remain even when Instantiated or Specialized has no
transforming work for an early feature. Such a transition validates identity
and records no fake pass. Imported capsule admission, HIR, relation import,
SemanticGeneric, ABI/Layout and LinkPlan retain their trust boundaries;
only verified CodegenReady reaches the backend.

Semantic MIR retains TemporalConstruct/ExactArithmetic/CalendarArithmetic,
ZoneLookup/Map/Resolve, ClockRead, DeadlineCreate/Wait, NativeThreadScope/
Spawn/Join, heterogeneous ScopeSpawnAccept/Reject with concrete result/`Discharge[T]`
plan, ChildObserve/Defer, ScopeOutcome/Discharge,
LockAcquire/CriticalSection/Release/Poison/Repair, ChannelSend/
Receive commit, PermitAcquire/Release, OncePublish, Atomic operations with exact
orders, and explicit ParallelPlan/reduction mode. Primitive lowering preserves
terminal cancellation/drain ownership and the selected platform/runtime plan.
CodegenReady verifies temporal overflow/domain, generative-domain nonescape,
exactly one accepted/rejected Scope spawn and child observe/defer/outcome/
discharge path for every heterogeneous slot, crossing/disjointness, guard
release, exactly-one pending acquisition/transfer outcome, atomic representation
and order, happens-before generations, and parallel drain.


Borrowed non-Copy Look roots cannot retire through transfers, calls, consuming
matches or result extraction. Change roots may retire during strong reconstruction
but must be restored at controlled exits. Declared naked generic parameter types
defer unresolved classification to concrete MIR; this grants no Copy authority.
Non-Copy union field replacement requires current empty-case evidence and no
independent exact cleanup owner. Proofs respect evaluation order and invalidate
on authority-changing effects; the destination must survive the replacement RHS.
Eligibility is HIR's `EmptyCaseUpdateEligible` fact, copied to
`MirTypeDefinition` (MIR's `MoveOnlyRoot` is verified HIR's closure over members);
MIR019 checks that the fact is admissible for those roots (an eligible type is a
union with a fieldless case and no MustDrop root, and a type that is not MoveOnly
here has exactly the rule's answer). An evidenced empty-case update needs no `MirStorageReclaim` before
it, and the primitive transform emits none before a store of a MustDrop value,
whose only admitted field store is this update (R2-5).


Explicit Copy captures normalize to nonretiring Take values with no cleanup
transfer. Repeated callable admission requires Copy proof; OwnedArray and Drain
captures also authenticate positional/type/place metadata. Lowering materializes
Copy callback values with the existing snapshot operation before repetition,
including the final capture, so backend loops cannot reload the original binding.

Retained Thread.Spawn independently checks Copy/retirement, cleanup, Send and
capture field/index/type identity. The existing crossing analysis still demands
backing/provenance evidence. Fallible Take disposition reconstruction recognizes
authenticated direct cleanup calls on transferred use locals after primitive
cleanup expansion, alongside registration/cancellation metadata. A surviving
cleanup on one exit cannot excuse missing cleanup on another; ordinary ownership
verification still checks every controlled exit.

## Designed generator continuation extension

[CORE-GENERATOR-001](../language/generators.md) must authenticate iterator
continuations and state-indexed live/cleanup plans through specialization.
NotStarted owns captures, parked states retain reached scopes, pending Next
retains operation loans, and Done is empty. A forwarded yield-next error/None
publishes an outcome and saves the successor; it is not an ordinary terminal
Return/Fail cleanup edge. Validate transfers, one outcome per advancement,
backing/partition facts and finite inline layout before lowering.

Reuse ordinary ownership/cleanup and the existing async resume ABI only where
Next actually awaits. Direct erasure removes async machinery, never required
persistent iterator state. Do not add universal runtime armed flags, hidden
allocation, a second scheduler or weaker MIR contracts. Source maps preserve
yield/capture/cleanup origins. These are future requirements, not new MIR/native
evidence.
