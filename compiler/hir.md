# High-Level Intermediate Representation

This document owns autonomous body-keyed HIR, semantic content, source origins,
verification, and the MIR boundary.

HirBody is the first durable representation of an accepted body. It is typed,
desugared, semantic, independently queryable by BodyId, deterministic,
reclaimable, verified, and independent of binder/syntax storage.

HIR refers to the semantic context through typed IDs. It contains no syntax
node, binder table, token text, or numeric convention. Source correlation is a
structured origin DAG for source, generator, quotation, splice, expansion,
derive, and generated nodes. Semantic and provenance identities are separate.
The binder classifies every neutral postfix-bracket syntax node as generic
application or indexing before HIR construction; no neutral bracket node or
spelling heuristic survives into HIR. Native `[T; N]` has already become its
canonical structural fixed-array TypeId rather than a nominal `Array` call.

HIR preserves meaning needed downstream:

- resolved calls, receiver/capture and per-edge ownership disposition, including
  a complete Returned/Transferred/Discharged/Committed disposition for every
  fallible Take and the
  proven scope bound of inferred shared captures through lazy adapter carriers;
- callable erasure with exact Direct, Selectable, or Suspending invocation kind
  and verified concrete representation/capture-cleanup thunk identity;
- compiler-owned CapturedCapabilityRef operands and plans for selected
  allocator/capability capture, never ambient capability lookup;
- Fail, Catch, Attempt, TryResult;
- typed `not`/`and`/`or`, with one condition verifier for expressions, If,
  While and match-arm conditions. Only a successful conjunction exports fresh
  `is` bindings; disjunction and negation are proof barriers. Continuing
  short-circuit paths must agree on required incoming ownership and armed
  cleanup; a diverging RHS contributes no normal-successor state;
- ordinary signed negation and integer add/subtract/multiply/divide/remainder as checked semantic
  operators that contribute `MayPanic`; wrapping or saturating behavior requires
  a distinct named operation;
- nominal comparison as an ordinary authenticated Eq.Equals or Ord.Compare
  interface call, with Look operands evaluated once. Inequality negates Equals;
  relational operators test the one Compare result against canonical Ordering
  cases. Only exact nominal conformance or finite generic prerequisite evidence
  authorizes dispatch; same-name interfaces and opaque representations do not;
- contextual nullary `.Case` expressions as ordinary sum construction. A return,
  initializer or argument may supply its exact sum type; match subjects and
  receivers cannot inherit an unrelated enclosing result type;
- UseBinding and consuming finalization;
- collection Set replacement/rejection with an independently owned returned value.
  Rejected metadata must have exactly the authenticated value/error field pair;
  malformed field counts fail verification before either field is inspected;
- products, sums, native fixed-array construction/repeat/index/element places,
  patterns, typed Take product update with source retirement, unchanged-field
  transfer, replacement obligations and origins, If/Match, match-arm conditions,
  and surviving-edge CFG refinements after Never-producing branches;
- consistent incoming MustDrop/fallible-Take availability across continuing
  If/Match/Catch paths. Divergent arms contribute no normal successor; actual
  Panic/Fail checks retain their obligations without a synthetic post-exit return;
- fixed-array partial-initialization state/disposition sufficient to prove every
  initialized resource prefix on failure/Panic before publication; no raw
  MaybeUninit surface or hidden element destruction is introduced;
- places, loans, moves, transfers, backing and effects, including owner-relative
  inline array/SmallList backing and relocation invalidation;
- explicit Await, Scope, Spawn, Select, inferred body execution, and selected
  call execution facts. Await remains explicit through HIR until specialization.
- iterator creation/Next/adapters/Collect with ownership/failure/execution and
  normalized ItemRelation carry-through, including native-array Iter/Mut/
  IntoIter and next-change invalidation;
- inferred/asserted finite public boundary relations and associated relation
  descriptors, while local solver origins and loans remain private;
- constructor application/HKT binding, explicit nominal conformance/member binding,
  resolved ordinary using arguments, and callable satisfaction;
- resolved named static interface generics, declaration-scoped opaque static result
  identities, and verified runtime-erased interface dispatch;
- Copy/Clone/ToOwned/Retain and resolved Eq/Hash/Ord operations;
- derive/generated provenance.
- typed metadata facts only when consumed by public/compile-time semantics;
  decorative metadata creates no runtime HIR node.
- resolved extern symbol/logical native dependency/call-convention,
  conservative allocation/cost,
  strengthening evidence, treaty identity, and exact RawFfi graph grant;
- unsafe reason/category and caller obligation, trusted authority, Out/Uninit state;
- foreign ownership/retention/backing/invalidators, callback policy, blocking,
  affinity, export adapter and generated-trampoline provenance.
- UTF-8 admission/boundary slice, builder borrow/mutation/Build transfer,
  Rune/Grapheme iterators, Unicode comparison/transform/data identity;
- typed formatting segments/placeholders/captures/formatter/sink and explicit
  globalization operations;
- canonical scalar iteration/range/effect facts, explicit logical SIMD
  operations, and target-feature requirements without physical-register facts.

Fixed-array HIR stores canonical element TypeId and normalized N through the
fixed-array TypeId, exact literal/source element ordering, checked index place,
and whether a bounds result is compile-time proven. It never stores array length
as a runtime header field merely because later code asks for Count. `Count()` is
semantic constant N. `GetChecked`/`GetMutChecked`/Span construction are ordinary
authenticated place/view operations over array backing, not pointer fabrication.
Direct element Take that would leave a hole cannot reach accepted HIR.

Every node is keyed by snapshot-local `HirNodeId`; retained cross-snapshot
caches use stable body/content keys and rehydrate fresh IDs. Blocks own ordered statements and a
terminator, expressions name result `TypeId`, and calls name target, argument
ownership, success/failure/Panic continuations, facts, storage, backing, and
origin. A verified no_panic call omits its Panic continuation. Panic is not a
third source failure channel.
An omitted using argument is already an ordinary argument naming its formal,
selected lexical place, disposition, direct satisfaction identity, and inserted
origin. No implicit lookup survives HIR. An auto-bound conformance call names
the explicit nominal conformance identity and existing inherent declaration;
no forwarding body is synthesized.

Compiler-known types, special protocols, and trusted Std primitives enter HIR by
their canonical `BuiltinTypeIdentity`, `BuiltinProtocolIdentity`, or
`TrustedPrimitiveId`. Source spelling is diagnostic data only and cannot select
compiler semantics after binding.

HIR bodies are Runtime or CompileTimeOnly. The latter may use versioned
semantic-view/output primitives and normalize to MetaExecutable. Runtime HIR
admits only frozen constants and validated generated expressions; unresolved
meta operations are rejected.

Spelling-only sugar is canonicalized. Meaning needed by MIR, projection,
diagnostics, ownership, or optimization is not erased early. In particular the
surface `[a,b]` and `[value; N]` forms may lower to canonical array-construction
operations, but left-to-right/evaluate-once/Copy-repeat/partial-init semantics
remain explicit until verified.

    TypecheckBody(BodyId) -> query-local typed body
    HirBody(BodyId)       -> HirBody + origin map
    VerifyHir(BodyId)     -> VerifiedHirBody

Verification rejects unresolved/error types in accepted nodes, missing typed
identities, syntax/binder storage, malformed control, contradictory contracts,
unsupported success, invalid origins, malformed/noncanonical fixed-array N,
array literal count/type mismatch, unproved Copy repeat, direct element-hole
Take, and incomplete resource-prefix disposition. Adversarial tests build illegal
HIR.

Repeatable OwnedArray initializer captures authenticate positional indices,
matching wrapper/value types and mutable places for Change. Look/Change and
proven-Copy value captures (normalized Take) require no retirement or cleanup
transfer; the initializer
has the exact payload result and infallible callback signature.

Projection consumes only public semantic/HIR facts. MIR consumes only verified
HIR. HIR has no optimization framework.

HIR preserves nominal temporal construction/conversion, exact/calendar
arithmetic, zone lookup/mapping/resolution, scoped generative clock/deadline
domain binders and nonescape boundaries, timeout,
temporal format/schema, native spawn/join, lock/guard/poison/repair, runtime
heterogeneous Scope[E] spawn accepted/rejected with returned work and concrete
`Discharge[T]` plan identity, child observe/defer, ScopeOutcome[E]/
`Discharge[ScopeEvent[E]]` ownership, wait/commit, channel ownership, semaphore
permit, Once publication, atomic operation/order, happens-before and explicit
parallel/reduction mode. It does not lower these to generic integers, calls, or
target intrinsics before semantic verification.


Borrowed non-Copy Look roots cannot retire through transfers, calls, consuming
matches or result extraction. Change roots may retire during strong reconstruction
but must be restored at controlled exits. Declared naked generic parameter types
defer unresolved classification to concrete MIR; this grants no Copy authority.
Non-Copy union field replacement requires current empty-case evidence and no
independent exact cleanup owner. Proofs respect evaluation order and invalidate
on authority-changing effects; the destination must survive the replacement RHS.
The evidence is a place's known case (EMPTY-CASE-EVIDENCE-001): an `is` test's
true edge (an `if` condition or a match guard, whose arm also starts from the
earlier guards' false edges), the other case of a two-case union on the false
edge of an irrefutable test, and an update to a constructed case. A block keeps
its facts; a loop's head keeps what every back edge keeps (a fixpoint), and after
it every exit's facts are joined. The binder (SEM203), this verifier (HIR044) and
MIR's CFG facts (MIR057) apply the same rules (`OwnershipObligations.emptyCase*`).
Whether a union may take this exception at all is one fact,
`HirTypeDefinition.EmptyCaseUpdateEligible`: lowering records the binder's answer
(`OwnershipObligations.emptyCaseUpdateEligible`: a union with a fieldless case that
is not a declared MoveOnly or MustDrop root), the verifier checks that the fact is
admissible for the roots before it closes `MoveOnlyRoot` over members (HIR012:
exact over declared roots), and the field-assignment check reads the fact, never
that closure (R2-5).


Explicit Copy capture is a source-only choice normalized to Take without retirement
or cleanup transfer. Repeatable callable admission authenticates Copy proof for
this value capture; ordinary generated parameters retain their normalized modes.
Drain captures authenticate positional index, wrapper/value type, Change place
and nonretiring Copy proof independently of the callback signature.

A closed thunk typed as an unmarked callable has no obligation-class Take
capture: `HIR079` rejects one (the HIR twin of SEM418, over the shared MustDrop
predicate, which treats a type parameter at its instantiation as the binder
does), so a binder gap fails closed instead of reaching codegen.

Scoped closure environment classification is derived from actual HirClosedThunk
field owners, using the shared expression-child traversal and statement bodies,
including AwaitFor. Applications sharing that environment's exact template inherit
its role. Unrelated durable structures remain forbidden from containing scoped
callables; capture fields, application mappings and result escapes are independently
verified. Imported binding may consume the same collected template identities as
provisional classification, but combined HIR reconstructs and verifies them again.

Call contracts (PERF-VERIFY-001 T3.9). The binder solves infallibility, effect
safety (pure/noalloc), non-blocking and exit safety (no_panic/no_trap) once, in
`FunctionSummaries`, and publishes them on every function (`Infallible`, `Pure`,
`NoAlloc`, `NonBlocking`, `NoPanic`, `NoTrap`; capsule bodies take the projected
contract). `HirCallSummaries` checks each queried claim: the body's own operations
satisfy the summary's local rule and every callee it relies on holds its claim too
(the greatest fixed point over the claimed subgraph, resolved on demand, one walk
per body and contract, no substitution). HIR046's Panic edges read the callee's
checked `NoPanic`, the binder's MP1 decision. `HirContractCheck` selects the
admission (ruling R11): `PublishedClaims` in production; `ResolvedComparison`
(Paranoid, and the policy-less `Hir.verify` test facade) also re-solves every
queried summary and reports a difference as `HIR088 published call contract
disagrees with its re-solved summary`; `ResolvedReport` (Shadow) returns the
differences as data in canonical order and keeps the production outcome.

The ownership verifier derives each body's facts once (`HirOwnershipBody`:
predicates, borrowed owners, the write-token classifier, the condition verifier)
and shares them across the body's expressions and statement sequences; Span and
MutableSpan `Next` read one first-view-by-payload index of the program's
definitions (PERF-VERIFY-001 T3.10).

Retained Thread.Spawn admits only retiring Take or nonretiring, cleanup-free
proven Copy captures. Each independently proves Send. Field-owner/order, argument
index, wrapper/payload type and target signature are authenticated; existing
outcome and backing checks remain independent of Copy.

## Designed generator extension

[CORE-GENERATOR-001](../language/generators.md) extends existing typed bodies
with generator origin, separate factory/Next contracts and yield/forwarded-step
continuations. Preserve exact capture/policy identity, yielded ownership and
result relations. Ordinary sealed Iterator inference constructs the generated
conformance; generic/default/opaque identity uses current owners. HIR verifies
lazy construction, valid yield scope, principal Item/Error, terminal versus
forwarded failure, and cleanup/backing before later lowering. No parallel HIR
pipeline or adapter-name special case is admitted. This extension is design
only until its [full acceptance](../roadmap/generator-iterators-plan.md).
