# CALLABLE-ENV-DROP-001: callable environments are reclaimed or disposed of on every exit

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (language semantics of callable types and MustDrop, ownership classification, MIR reclaim and verifiers, LLVM cleanup emission, projection identity, trusted Std headers) |
| Depends on | The ERA1 integration (landing with PR69/PR70), including: the integration must-fixes **A23** (closure environments are dynamic `alloca`s without stack restore, so the stack grows per loop iteration) and **A24** (a closure environment across an `await` that is not bound to a local gets a resume-stack `alloca`: wrong code), designed together; A20 (the closure-storage rule this slice replaces); EDGE-RECLAIM-001's nested storage reclaim; CALLABLE-IDENTITY-EL1-001's callable identity, which the new contract component joins. [RECURSIVE-STORAGE-001](RECURSIVE-STORAGE-001.md) shares owners (`OwnershipObligations`, `MirTransforms.addReclaims`, `LayoutPlan`, `LlvmCleanup`), so it lands first or the two writers coordinate. See [Prerequisites](#prerequisites). |
| Unblocks | Passing, storing and dropping closures that own storage without leaks; closures that own resources across function boundaries with a checked disposal; [RECURSIVE-RESOURCE-001](RECURSIVE-RESOURCE-001.md) item 6 (callable members in recursive storage); the AT4 one-shot lock and once callbacks of [STD-PLATFORM-001](STD-PLATFORM-001.md) and [ASYNC-WAITABLES-001](ASYNC-WAITABLES-001.md) |
| Decisions | CE1–CE10 (accepted by the coordinator under owner delegation, 8 October 2026; CE2, CE6 and CE7's AT4 amendment are flagged for owner ratification; the owner ratified CE7's AT4 amendment on 15 October 2026 with the Std rewrite plan). Builds on MustDrop and StorageReclaim ([ownership](../../language/ownership.md)), BF-G3, MP1, BA12, AT4 (amended by CE7), RE3/RE6 and BF-G12. Replaces the A20 rule (ERA1 integration, landing with PR69). |
| Profile | stdlib-core |
| Status | landed (PR74, with the [ERA1 integration](ERA1-INTEGRATION-001.md)). Implemented 8 October 2026: Phase A and Phase B per amendments 1–4, K43a, K44, K58; evidence in the [completion matrix](../assessments/callable-env-drop-001/completion-matrix.md). O22 was added at the ERA1 merge, after the integration fix A35. CE2 and CE6 are flagged for owner ratification; the AT4 amendment of CE7 was ratified by the owner on 15 October 2026 ([STD-REWRITE-RATIFY-001](STD-REWRITE-RATIFY-001.md)). |

## Goal

Every owned callable value that is dropped without being invoked has its
captured environment taken care of, exactly once, on every exit:

- **Storage.** A closure that takes ownership of storage owners (`List`,
  `String`, `Box`, `OwnedArray`, another such closure) is a storage owner. When
  the callable dies un-invoked, its environment is reclaimed by
  `StorageReclaim`, the same compiler-owned reclaim that `List` and `Box`
  already get. No annotation is needed.
- **Resources.** A closure that takes ownership of a cleanup obligation (a
  `@must_drop` or `@cleanup` value, an obligation-carrying container, a
  `Shared` claim, another resource-owning closure) is a MustDrop value. Its
  callable type says so with the new `must_drop` contract component, so every
  holder, including a callee that receives it, follows the MustDrop law:
  invoke it, pass it on, return it, store it in an obligation carrier, or bind
  it with `use`. Nothing runs implicitly.

Today neither holds. The defect K39 (pre-existing; also on main 1a694005):

```buk
type Work = func take(): i32;
func Drop(take w: Work): i32 { return 1; }    // never invokes w
Drop([take xs] || Sum(take xs));              // the closure owns List xs
```

compiles and exits 103 at run time: the List leaks. `Keep(take w: Work): Holder`
that stores `w` in a struct leaks the same way, and so do a generic template
that drops a callable `T`, a call result holding a closure that is never used,
and a reassigned `var` (appendix A). When the closure takes a `@must_drop`
resource instead, its `@cleanup` is skipped silently, which breaks Buk's
linear-resource guarantee.

## Why now

- It is a soundness hole in the ownership law: a resource obligation
  disappears without any diagnostic, and storage leaks.
- The A20 fix in the ERA1 integration closes only the aggregate-store route,
  by rejecting every ownership-bearing closure in a field or element (SEM321),
  storage-only ones included. The call boundary, generic templates, call
  results and reassignments stay open. A20 is a stopgap.
- [RECURSIVE-RESOURCE-001](RECURSIVE-RESOURCE-001.md) and the AT4 Std
  callbacks need a type-level answer to "can this callable carry an
  obligation?", which today only a closure literal's capture list can answer.

## Prerequisites

1. **A23 and A24 (ERA1 integration must-fixes, owned by the integration
   writer).** CE1 reads an environment through its descriptor when the last
   holder dies, so it is sound only under the environment-lifetime invariant
   of section 0. In suspending functions that invariant is broken today: a
   closure that reaches a field, a union payload, a `List` element or a call
   result, or that is created in a loop, across an `await`, gets a
   resume-stack `alloca` or shares one per-site frame slot (appendix A,
   A-1 to A-5; pre-existing wrong code for Copy captures). A24 repairs the
   placement or rejects such shapes with a located diagnostic; A23 bounds the
   per-iteration stack growth of loop closures while keeping distinct
   environments for values that live across iterations (appendix A, P15 and
   P16). This slice must not retire SEM321/A20 or reclaim owned callables
   until both hold on its base: those changes are Phase B of
   [the two phases](#two-phases-coordinator-approved-amendment-round-2-s2-n1n2).
2. **A20** is on the base, so this slice replaces it rather than racing it.
3. **CALLABLE-IDENTITY-EL1-001** (callable identity is the completed reading)
   is on the base; the new contract component joins that identity.
4. **RECURSIVE-STORAGE-001** lands first, or its writer and this slice's writer
   agree on the order of edits in the shared owners.
5. **Lane M's slot** for `lib/Std.Thread` and `lib/Std.Runtime` while CE7
   lands.

## Contract

### 0. The environment-lifetime invariant

**Invariant.** The memory of a closure environment outlives every holder of a
callable value that refers to it, on every path, including suspension,
resumption, cancellation and loop iteration.

Owners:
- **Synchronous code:** BF-G12. A capturing closure's value carries a
  frame-environment loan (`BorrowIssue` `FrameEnvironment`), and SEM351
  rejects every return, failure or store that outlives the frame
  (`BorrowExports.authenticateReturn`, `rejectFailedFrameEnvironment`,
  `BorrowForwarding.rejectUnretainedStore`). The design review confirmed it for
  struct, union, Option, generic `Wrap[T]`, `change`-parameter and
  retaining-callee escapes.
- **Suspending code:** `MirAsync` frame placement (`closureFlows`,
  `FrameClosureStores`, the frame field role `ClosureEnvironment` in
  `RuntimePlan`) with its emission in `LlvmFunctions` and `LlvmCallables`. A24
  makes every environment that may be live across a suspension a frame field
  (or rejects the shape), whatever carrier holds the closure.
- **Loops:** the environment placement repaired by A23: an environment whose
  value dies within the iteration may reuse or restore its stack slot; one
  whose value survives the iteration keeps distinct storage.

CE1 adds a reader of the environment at holder death; it relies on the
invariant and never repairs it. Retiring SEM321/A20 admits owning closures in
every carrier, in suspending functions too. Without A24 the new reclaim would
there free pointers read from a dead or shared environment (memory corruption,
not just a wrong value), which is why A24 is a prerequisite
([Prerequisites](#prerequisites), item 1).

### 1. Environment classes (CE4)

A callable value's environment is the set of its captures. Look and Change
captures borrow; a Copy capture snapshots a Copy value; a Take capture owns the
captured value. Only Take captures matter here. Every Take capture is
classified by its captured value's **type**, never by the captured value:

| Captured type | Class |
| --- | --- |
| Copy, view, span, pointer, `Allocator` capability, capture-free or borrow-only callable | none |
| A MoveOnly value that owns no storage and carries no obligation (for example `@move_only struct Token { Value: i32; }`), and is neither MustDrop nor `@cleanup` (coordinator-approved amendment, round-2 s3-N3) | none; storage if a member reaches a storage owner. Never "exhausted walk": a completed walk that met no storage owner and no obligation root is none |
| A storage owner whose members carry no obligation (`List[i32]`, `Box[Point]`, `String`, `OwnedArray[u8]`), or an aggregate of them | storage |
| An unmarked callable type (section 3) | storage |
| A MustDrop root, an exact `@cleanup` type, an obligation carrier (`List[Resource]` with its captured Discharge policy), `Shared`/`Weak`, an aggregate containing one | obligation |
| A `must_drop` callable type | obligation |
| A type parameter without a bound, in a template | storage (BF-G3: its arguments carry no obligation; an instance reclaims what the instance owns) |
| A MustDrop-permitted type parameter (`requires T: MustDrop`) | obligation |
| A missing definition or an exhausted classification walk | obligation (fail closed) |

An environment is **obligation-free** when no Take capture is in the
obligation class, and **obligation-carrying** otherwise. An obligation-free
environment is *borrow-only* when no capture is in the storage class either; its
descriptor's cleanup word is null today.

An obligation-class capture must have one canonical Direct, infallible,
noalloc, no_panic and no_trap cleanup: an exact `@cleanup`, the captured
Discharge policy of an obligation carrier, or a nested `must_drop` callable's
own environment cleanup ([callables](../../language/callables.md), the erasure
rule). A capture without one cannot be held by any callable type: SEM418 with
the "no canonical cleanup" variant (section 8).

Classification by type keeps the answer stable across specialization: a
template is checked once, at the template (BA12), and an instance never adds a
diagnostic.

### 2. Storage reclaim of owned callables (CE1)

An owned callable value whose environment is obligation-free is a **storage
owner**. Its death is the death of a storage owner:

- A Take invocation (`w()` on a `func take` value) consumes the environment:
  the body receives the captures as owned parameters and disposes of them under
  the ordinary rules. Nothing is reclaimed afterwards, on the invocation's
  success, failure or Panic edge (`MirCallableInvoke` merges its retired set
  into every edge).
- Every other end of ownership runs `StorageReclaim` of the environment,
  exactly once, through the callable descriptor's cleanup word:
  - the end of the scope of a parameter, `let`/`var` local, or pattern binding
    (a match, catch or `is` arm binding, a tuple destructure) that still owns
    it;
  - a reassigned `var` slot, field or `MutView.Set`/`Replace` target (the old
    value);
  - a temporary discarded explicitly (`_ = Pass(closure);`) and an unused call
    result that is bound (`let w = Pass(closure);`); a bare statement discard
    (`Pass(closure);`) of an owned result is SEM149, as for every storage owner
    (coordinator-approved amendment K58);
  - the reclaim of an aggregate, union case, tuple, fixed array, `Box`, `List`,
    `OwnedArray` or `SmallList` that holds it;
  - a generic template's implicit drop of a `T` that an instance makes a
    callable;
  - every controlled exit: `return`, typed failure, `break`/`continue` out of
    its scope, controlled Panic, and cancellation of a suspended frame.
- Before call entry the caller still owns an argument; after entry the callee
  owns it on every outcome ([ownership](../../language/ownership.md)). A later
  argument that fails or panics therefore makes the caller reclaim the
  constructed closure, and the callee never does.

This is `StorageReclaim`, not hidden resource destruction: by section 3, a
value that any holder may drop implicitly has an obligation-free environment,
so its cleanup word reclaims storage and runs no user code (MIR079 enforces
this by type, section 8). The word is Direct, infallible, noalloc, no_panic
and no_trap, as `StorageReclaim` must be. It reclaims what the environment
owns. It never frees the environment's own memory, whose placement belongs to
the owners of section 0: a stack slot in the creating frame for synchronous
code, a frame field for suspending code (after A24), a structured child slot,
or the heap block that `Thread.Spawn` allocates for retained work.

**Dynamic dispatch.** The constitution excludes hidden dynamic dispatch.
The reclaim of a callable owner is an indirect call through the descriptor
because a callable type is visibly dynamic: one type admits many bodies and
environments, and the descriptor already carries the cleanup word that `use`
calls today. [Callables](../../language/callables.md) already states the
precedent for erased callables ("Box.Release invokes it before releasing
backing"). The dispatch is compiler-owned and bounded by type:
- for an unmarked callable it runs only verified storage reclaim (MIR079);
- for a `must_drop` callable it runs only at an explicit disposal (`use`, a
  Discharge provider written by the user), in the compiler-owned default
  witness for a value proven obligation-free (section 5), or at the existing
  implicit discharge of a `Box` or `Shared` payload (CE3).

`use` of an unmarked callable stays admitted (AT4's `use pending = take action;`).
It registers the same cleanup word for every controlled exit and is redundant
for an obligation-free value, but harmless: `MirCallableCleanup` lowers to a
retiring `MirCallableDischarge`, so `addReclaims` does not reclaim the local
again. The implementer must not route callable reclaim through the
non-retiring `MirIntrinsicCleanup` path that storage owners use (WC-18).

Fallible functions keep the Take-failure law unchanged: an un-invoked callable
Take parameter needs a disposition on each failure edge (`Invoked`,
`EnvironmentDischarged` through `use`, `Transferred` or `Returned`), exactly as
a `List` parameter does (SEM174). Storage reclaim does not count as a failure
disposition for any storage owner, and this slice does not change that.

### 3. The `must_drop` contract component (CE2, CE3, CE9)

A `func take` callable type gains one contract component, the **obligation
permission**, spelled with the prefix `must_drop`:

```buk
type Work = func take(): i32;                    // obligation-free environments only
type Job  = must_drop func take(): i32;          // may carry cleanup obligations
func Run(must_drop func take job(): i32): i32 { ... }          // declaration-shaped
func Hold(take job: scoped must_drop func take(): i32) { ... } // grouped
```

Rules:
1. **Admission of values.** Where a closure literal, or a known body adopted
   under RE6/EL1a, is converted to a callable type, the binder classifies its
   environment (section 1). An obligation-carrying environment converted to an
   unmarked type is **SEM418** at the first obligation-carrying capture. One
   owner applies it at every conversion site: arguments, `let`/`var`/`use`
   annotations, returns, field and element initializers and stores, case
   payloads, tuple elements, `Box`/`List` payloads, generic arguments (rule 8),
   `Discharge` payloads, and the Std concurrency entry points
   (`ConcurrencyBinding`, which retypes work with `{ work with Type = expectedWork }`).
2. **Coercion between callable types.** The coercion owner is
   `CallableContract.satisfies` (`SemanticModel`), which gains
   `(required.MustDrop || not actual.MustDrop)`: an unmarked value satisfies a
   `must_drop` requirement with an otherwise compatible contract (widening, like
   a capture-free value into any contract), and a `must_drop` value never
   satisfies an unmarked requirement. `argumentAdmits`' `writesBack` reversal
   then makes an outer `change` slot invariant
   ([callables](../../language/callables.md): an outer Change slot must admit
   both directions), so passing `change w` of an unmarked slot to a
   `change action: must_drop ...` parameter is rejected (SEM019). The MIR twin
   is the `symbolicCallable` field comparison in `MirValueVerification`, which
   gains the same widening clause. A rejected existing value gets the site's
   mismatch (SEM019 for an argument, SEM025 for an assignment) with a note that
   the target admits only obligation-free environments. Inside an invariant
   position (`List[Job]` against `List[Work]`) the two are distinct types.
3. **Adopted `var` locals (RE6).** A `var` callable local initialized from a
   known body has its adopted contract as its type, and a reassignment binds
   any other value without coercion. Reassigning a value whose permission
   differs is therefore SEM025, also in the widening direction (and SEM149
   first if the old value is a live `must_drop` owner).
4. **Identity.** The permission is part of the callable contract and therefore
   of callable identity (RE3, CALLABLE-IDENTITY-EL1-001; `CallableContract.identity`
   is the completed record, so the field joins it structurally), of interface
   and conformance signature equality, of generic substitution, and of the
   `.bki` callable type contract (section 6).
5. **MustDrop.** A `must_drop` callable type is a MustDrop root and MoveOnly.
   Every holder follows the existing law with the existing diagnostics: a `let`
   of it is SEM166, falling out of scope un-disposed is SEM166, a live owner
   across a Panic edge without a covering registration is SEM170 (MP1),
   overwriting a live one is SEM149 (locals) or SEM203 (fields and
   `MutView.Set`), and a fallible Take parameter needs a failure disposition
   (SEM174). An unbounded type parameter rejects it as an argument (SEM095);
   `requires T: MustDrop` admits it (BF-G3).
6. **Its cleanup.** The exact cleanup of a `must_drop` callable is its verified
   environment cleanup, the descriptor's cleanup word: each obligation-class
   capture's `@cleanup`, captured Discharge policy or nested callable cleanup,
   then the reclaim of its storage captures. It is what `use` runs today
   (`MirCallableCleanup`). It counts as the payload's exact cleanup for BF-G3's
   implicit discharge of a `Box[T]` reclaim and of the last `Shared[T]`
   release.
7. **Aggregates.** A struct, union, tuple or array with a `must_drop` callable
   member is MustDrop transitively, as with any MustDrop member. Disposal
   destructures it and disposes of the member, or transfers it whole.
8. **Closures at type-parameter targets** (coordinator-approved amendments,
   round-2 s1-N1 and K44). A closure literal can be typed at a type-parameter
   target only where a binding surface supplies the callable contract, and no
   surface supplies one today. A closure literal at a type-parameter target
   (a user `func Hold[W](take w: W)`) stays SEM299 "closure requires an
   expected callable type" everywhere: this slice adds no generic
   closure-typing route (see the non-goals). An explicit type argument
   (`Hold[Job](...)`) gives the literal a concrete expected type, so rule 1
   applies. An existing `must_drop` value at an unbounded `W` is SEM095.

   Std.Runtime `Scope.Spawn[T,W]` (`@trusted(runtime-scope-spawn)`,
   `ConcurrencyBinding.runtimeSpawn`) keeps its unbounded `W`: it binds `W`
   to the closure's environment type, not to a callable type, so work
   returned in `Capacity(work)` could not be invoked, bound by `use` or
   forwarded, and a MustDrop-permitted `W` would admit only programs that
   cannot compile. A resource-owning runtime child therefore stays SEM095
   at the call, as on the base. Typing that work as a callable belongs to
   [ASYNC-SCOPES-001](ASYNC-SCOPES-001.md), whose designed `ScopeSpawn[T,E]`
   carries `ChildWork[T,E]` and removes `W` (coordinator-approved amendment
   K44; deferral verdict NEW).
9. **Kinds (CE9, restricted).** `must_drop` applies only to `func take`
   types. On `func` and `func change`, which cannot take captures (SEM227) and
   so are always borrow-only, it is **SEM419** at the `must_drop` token.
   Admitting it there later is backward compatible; RECURSIVE-RESOURCE-001 or
   the owning-repeatable-closure work owns that. The `extern("c")` function
   pointer grammar does not admit it (SYN106, as for `scoped` today).

Invocation, scope (`scoped`/`escaping`), ceilings (`noalloc`, `nonblocking`,
`no_panic`, `no_trap`), failure and execution are unchanged and independent of
the permission. Parameter disposition stays outside the callable type.

Grammar ([grammar](../../language/grammar.md)):

```ebnf
callable_signature = [ "scoped" | "escaping" ], [ "must_drop" ], [ "noalloc" ],
                     [ "nonblocking" ], [ "no_panic" ], [ "no_trap" ],
                     "func", [ passing_mode ], ... ;
callback_parameter = [ "must_drop" ], "func", [ passing_mode ], parameter_name, ... ;
resource_binding   = "use", name, [ ":", type ], "=", expression, ";" ;
```

`must_drop` is a contextual keyword in these positions only, so it stays usable
as an identifier elsewhere. A misordered or repeated prefix is the parser's
existing SYN179 ("expected 'func' in callable type"). Printing, `explain` and
hover show the prefixes in the canonical order above.

### 4. `use` with a type annotation (CE6)

`use name: Type = expression;` binds like `use name = expression;` and gives
the initializer its expected type, as `let name: Type = expression;` does. It
is needed because a closure literal requires an expected callable type
(SEM299), and a `must_drop` closure local cannot be bound with `let` (SEM166):

```buk
use job: must_drop func take(): i32 = [take file] || Flush(take file);
if ready { return job(); }   // invocation consumes and disarms
return 0;                    // otherwise `use` runs the environment cleanup
```

The annotation follows `let`'s rules: a mismatched initializer is the ordinary
binding mismatch (SEM022, as for `let`; the design text said SEM025, the
assignment code, and the implementation follows `let`), and a non-callable annotation binds as `use` of that type
does today (a non-MustDrop, non-callable type is SEM164, as `use x = 42;` is today).

### 5. Discharge defaults (CE5)

The `@default_noop` rule ([ownership](../../language/ownership.md)) becomes
type-based for unmarked callable payloads:

- An unmarked callable payload is obligation-free **by its type contract**. The
  zero-state no-op witness is admitted for it at one-shot boundaries and for
  mutable or not-yet-initialized slots alike, because every value the slot
  admits is obligation-free. Its compiler-owned body reclaims its Take
  parameter like any storage owner (section 2).
- A `must_drop` callable payload keeps today's value-specific proof at a
  one-shot boundary: the exact bound value must have an obligation-free
  environment, and storage-class captures now count as obligation-free because
  they are reclaimed. A slot of a `must_drop` payload needs an explicit
  Discharge at construction, as today.
- **Witness disposal for a `must_drop` payload.** The witness's Take
  parameter has a MustDrop type, so its compiler-owned body
  (`ConformanceBinding.defaultNoopImplementation`) disposes of it through the
  descriptor's cleanup word: a retiring `MirCallableDischarge`, never a silent
  fall-through. For a value admitted by the proof this is storage reclaim. MIR
  expectations: MIR055 accepts the witness body (the parameter is discharged);
  MIR079 is unaffected (the witness creates no closure).
- The existing explicit policies keep working: Thread.Scope's and
  RuntimeHost.Run's `using bodyDischarge` and every user provider such as
  RuntimeCancellationTests' `RejectedBodyDischarge` (`use owned = take rejected;`).

### 6. Generics, erasure, interfaces, recursion and source-free use

- **Generic `T`.** An unmarked callable is an ordinary storage-owning type
  argument for an unbounded `T`; an instance's implicit drop of it reclaims the
  environment (appendix A, P19). A `must_drop` callable needs
  `requires T: MustDrop` (SEM095 at the call otherwise). Callable types written
  inside a template (`func take(): T fails E`) carry the permission as spelled;
  substitution never adds or removes it. A closure in a template that takes a
  MustDrop-permitted `T` is obligation-carrying, so converting it to an
  unmarked type is SEM418 at the template. Closure literals at type-parameter
  targets follow section 3, rule 8: no binding surface supplies a contract
  today (amendment K44), so they stay SEM299.
- **Erased callables.** The "environment cleanup contract" that
  [callables](../../language/callables.md) requires `Box[erased ...]` to fix is
  this permission: `Box[erased func take(...)]` holds obligation-free
  environments and is a storage owner; `Box[erased must_drop func take(...)]`
  is MustDrop. `CallableBox` is unimplemented (non-goal), so the erased-box
  disposition is not testable here: the slice tests only that the spelling
  parses and that the permission is part of the erased type's identity, if
  `erased` callable types parse today.
- **Interface values.** An erased interface owner whose concrete value holds an
  unmarked callable reclaims it through the concrete type's reclaim; a concrete
  type with a `must_drop` member is MustDrop and follows the existing erasure
  rules for MustDrop concrete types. Interface methods that take or return
  callables carry the permission in their signatures (trap T11).
- **Recursive storage.** RECURSIVE-STORAGE-001's RS2 makes every `CallableType`
  member an obligation root, Copy callables included. This slice does not
  change RS2 (CE10). It makes the relaxation a type question that
  [RECURSIVE-RESOURCE-001](RECURSIVE-RESOURCE-001.md) item 6 can decide:
  repeatable callables are borrow-only and unmarked `func take` members are
  storage leaves reclaimed through their cleanup word, while `must_drop`
  members stay roots. That slice must also settle the stack model, because the
  RS4 routine would call a dynamic cleanup word that can reclaim another
  recursive owner captured by the closure.
- **Source-free consumers.** Closure literals are always compiled in the
  consumer's own source, so SEM418 is a consumer diagnostic against the
  producer's projected parameter or field type. The native reclaim runs through
  the descriptor's cleanup word, whose layout and calling convention do not
  change, so no body is needed. A capsule body is re-verified with the
  permission in its callable types.
- **Projection.** The `.bki` `CallableTypeContract` gains the permission as
  an eighth flag beside UnsafeCallerObligation, Scoped, Escaping, NoAlloc,
  NonBlocking, NoPanic and NoTrap. The projection cohort advances (from
  `projection-19`, or whatever the cohort is when the slice lands), so stale
  interfaces rebuild. The root bits must agree with the flag:
  `ProjectionIndexVerify` requires `MoveOnlyRoot = (Invocation = Take || MustDrop)`
  and `MustDropRoot = MustDrop` for a callable type (it checks only
  `MoveOnlyRoot <> (invocation = Take)` today), and `ImportedTypeCatalog`
  derives both roots from the contract instead of trusting the shape. A hostile
  `.bki` whose flag and root bits disagree is rejected. The 16-field
  `CallableTypeContract` tuple is destructured at 44 sites in 14 files
  (appendix B); the slice turns it into a record, so the eighth flag is one
  field and the next change is not another 44-site edit.

### 7. Std one-shot callbacks (CE7)

Std APIs that accept resource-owning work declare `must_drop`. Callers that
pass closures **into** Std are unaffected, because an unmarked closure widens.
Code that **receives** work Std hands back (`failure.Work` of a
`ThreadStartFailure` or `ScopedStartFailure`, a Runtime `Capacity(work)`, the
work of a not-started spawn) or **provides** a body Discharge (a
`Discharge[scoped func take(change ThreadScope[E]) fails E]` conformance) now
holds or names a `must_drop` callable, so it must spell `must_drop`: a
helper parameter that receives returned work becomes `must_drop func take ...`,
and the provider conforms to `Discharge[scoped must_drop func take(...)]`
(coordinator-approved amendment, round-2 s3-N1; see the
[migration table](#migration-table)). The callee disposes of the callable by
invocation, by return in failure data, by a selected Discharge, or by AT4's
`use pending = take action;`.

Implemented headers (the slice changes them):

| Declaration | Change |
| --- | --- |
| `lib/Std.Thread`: `type ThreadWork[T,E] = scoped func take(): T fails E;` | `scoped must_drop func take(): T fails E` |
| `Spawn[T,E](func take work(): T fails E, ...)` (`@trusted(retained-callback-start)`) | `must_drop func take work()` |
| `Scope[E](..., func take body(change ThreadScope[E]) fails E, using bodyDischarge: Discharge[scoped func take(change ThreadScope[E]) fails E], ...)` (`@trusted(structured-callback-scope)`) | both callable types gain `must_drop` |
| `type ThreadScopeWork[E] = scoped func take() fails E;` | `scoped must_drop func take() fails E` |
| `ThreadScope.Spawn(change self, func take work() fails E)` (`@trusted(structured-child-start)`) | `must_drop func take work()` |
| `lib/Std.Runtime`: `type RuntimeHostBody[C,R,E] = scoped func take(Runtime[C]): R fails E suspends;` | `scoped must_drop func take(...)` |
| `RuntimeHost.Run[C,R,E](config, func take body(Runtime[C]): R fails E suspends, ...)` (`@trusted(runtime-host-entry)`) | `must_drop func take body(...)` |
| `Scope.Spawn[T,W](change self, take work: W): ScopeSpawn[T,E,W]` (`@trusted(runtime-scope-spawn)`) | unchanged (coordinator-approved amendment K44): `W` binds the closure's environment type, so a resource-owning child stays SEM095 at the call; [ASYNC-SCOPES-001](ASYNC-SCOPES-001.md) types the work as `ChildWork[T,E]`, `must_drop` when the child may own resources |

The failure structs that return uncommitted Thread work
(`ThreadStartFailure`, `ScopedStartFailure`, `ScopedCapacityFailure`) are
already `@must_drop`.

**Trusted headers.** The canonical trusted header of each role must
carry the permission: `DeclarationContracts.trustedContract` checks that the
work or body parameter of `RetainedCallbackStart`, `StructuredCallbackScope`,
`StructuredChildStart` and `RuntimeHostEntry` is a `must_drop func take`
callable type, and that `RuntimeScopeSpawn`'s work type parameter is
MustDrop-permitted. A forged unmarked header is SEM306 ("trusted declaration
requires exact resolved-graph authority and primitive shape"). The binding
entry points in `ConcurrencyBinding` (`retainedStart`, `structuredCallback`,
`structuredSpawn`, `runtimeSpawn`, `runtimeCallback`) are conversion sites of
section 3, rule 1. The bodies under MP1: `RuntimeHost.Run`'s source body
(`let runtime = Runtime[C] { ... }; return (await body(runtime)) catch ...`)
invokes its now MustDrop body before any panicking operation; the Thread
headers are bodyless. Trap T15.

Designed signatures (the slice updates their text in
[foundation API](../../std/foundation-api.md), which is the single carrier of
the `must_drop` spelling for them; their implementing slices are
[STD-PLATFORM-001](STD-PLATFORM-001.md) and
[ASYNC-WAITABLES-001](ASYNC-WAITABLES-001.md) for the AT4 lock and once
callbacks, [ASYNC-SCOPES-001](ASYNC-SCOPES-001.md) for `ChildWork`, the
`ScopeSpawn` work and `Shield`, and [ASYNC-WORKERS-001](ASYNC-WORKERS-001.md)
for `BlockingExecutor.Run`/`RunRequired`, `workDischarge` and `BlockingSubmit`;
coordinator-approved amendment, round-2 s3-N4):
- `ChildWork[T,E]`, `ScopeSpawn[T,E]`'s `Capacity`/`Closed` work, `ServiceWork[E]`,
  `RuntimeHostBody`, `FakeMonotonic.Body`;
- `Shield` and `WithDeadline` actions;
- `BlockingExecutor.Run`/`RunRequired` work and `workDischarge` payloads, and
  `BlockingSubmit`'s `Capacity { Work }` and `Disabled { Work }`
  (`BlockingSubmit` is already `@must_drop`, so its MustDrop status does not
  change);
- AT4's callbacks: `Std.Sync.Mutex.WithLock`/`Repair`,
  `RwLock.WithRead`/`WithWrite`/`Repair`, `Once.GetOrInit`'s `init`, and
  `Std.Runtime.Mutex.WithLock`/`WithLockUntil`/`Repair`.

The owner-ratified and canonical texts this amends are listed verbatim in
[Documents and ledgers to update](#documents-and-ledgers-to-update).

### 8. Diagnostics (CE8)

| Code | Where | Message (located) |
| --- | --- | --- |
| **SEM418** (new; the next free code at implementation if another lane has taken it; RECURSIVE-STORAGE-001 reserves SEM417) | at the first obligation-carrying capture: the explicit capture-list entry, or for an inferred capture its first consuming `take` use in the body | "closure environment takes 'items' (List[Resource]), which carries a cleanup obligation; the expected callable type 'Work' admits only obligation-free environments". Note at the expected type's origin (the callee's parameter, the struct field, a `let`/`use` annotation or a declared result): "the expected type is declared here". Amended at implementation (early review s1 F2): an alias declaration or a type parameter gives no origin, because callable type identities are structural and the binder holds no such origin for an expected type; an imported callee or field has none either. Help: "declare it `must_drop` (for example `type Work = must_drop func take(): i32;`) so every holder disposes of the callable explicitly; or invoke the closure here; or keep 'items' outside the closure" (the example is the expected type itself, with `must_drop` after its scope, when its display is source text; otherwise this generic one). A nested root names the path: "through field 'File' (Handle)", "through callable 'job' (must_drop func take(): i32)". Variant: "... 'b' (Bare) has no canonical cleanup, so no callable type can hold it", with the help "consume 'b' before creating the closure, or pass it to the closure as an argument" |
| **SEM419** (new; the next free code after SEM418) | at the `must_drop` token on a `func` or `func change` type | "must_drop applies only to a `func take` callable type: a repeatable callable cannot take ownership of its environment" |
| SEM019 / SEM025 (existing) | an existing `must_drop` value coerced to an unmarked callable type; an outer `change` slot of a different permission; a reassignment under RE6 | the existing mismatch text, plus "note: a must_drop callable may carry cleanup obligations; 'func take(): i32' admits only obligation-free environments" |
| SEM166, SEM170, SEM149, SEM203, SEM174, SEM095, SEM144, SEM306 (existing) | holders of `must_drop` callables; forged trusted headers | existing texts; the fix hints name `use <name> = take <name>;` or `use <name>: <Type> = ...;` |
| **SEM321** | retired | all three forms (the `let` "requires immediate discharge or use", the assignment "requires an explicit use binding", and the A20 aggregate store) are subsumed: a storage-only closure is admitted everywhere, and an obligation-carrying one is SEM418 at its conversion or the MustDrop law at its holder |

**Precedence** (SEM299 added by the coordinator-approved amendment, round-2
s1-N1). A closure literal is checked in this order, and only the first
applicable diagnostic is reported for it: SEM299 (no expected callable type,
for example a closure literal at a plain type-parameter target), then SEM227
(a repeatable expected type with a Take capture), then the escaping-contract
rejection (a capturing closure to `escaping`, B5), then SEM418, then SEM351
(frame escape, reported by MIR boundary checks after binding). SEM019/SEM025 apply to existing
values, never to closure literals.

`compiler/diagnostics.md` gains a "Callable environments" table with the
SEM418 and SEM419 rows and the retirement of SEM321.

Verifier tripwires (internal; a source program never reaches them; each has a
forged-input test):
- **HIR:** a closed thunk typed as an unmarked callable has no
  obligation-class Take capture (the HIR twin of SEM418, in the closure
  verification of `HirExpressionVerification`).
- **MIR042:** no storage owner survives a controlled exit unreclaimed, over the
  shared storage-owner reaching set of Step 4 (`Box`, `List`, `OwnedArray`,
  unmarked `func take` callables, and every aggregate that reaches one), not
  only over root kinds.
- **MIR055:** covers `must_drop` callables through `isMustDrop`.
- **MIR079 (closure cleanup plan):** a closure typed as an unmarked callable has
  a plan without semantic actions (no static `@cleanup`, deferred thunk or
  semantic intrinsic action, and no nested `must_drop` callable cleanup).

### 9. Verdict, primitives and performance

- **REPAIR** for storage (section 2): the descriptor's cleanup word, the
  `MirCallableDischarge` lowering and `StorageReclaim` exist; owned callables
  were never reclaimed outside `use`.
- **NEW** for the permission (section 3): a contract component, its grammar,
  identity, projection flag and the SEM418/SEM419 checks. No compiler
  primitive, MIR operation or runtime representation is added;
  `status/compiler-primitives.json` does not change. The descriptor stays three
  words (invoke, environment, cleanup). The trusted Std headers keep their
  roles; only their callable parameter types change.
- **Cost.** A reclaim is a load of the cleanup word, a null check and an
  indirect call; LLVM folds the check for a known closure literal whose word is
  null. The binder classifies each closure conversion once (the A20 and SEM321
  candidate walks are deleted). `addReclaims` tracks callable owners alongside
  storage owners, linear in the function. The mir-work numeric policy must not
  move beyond its noise band; report bsum's native size before and after (bsum
  has no closures, so no change is expected).

## Alternatives considered

For obligation-carrying environments:

1. **An inferred callee fact, "consumes on every path"**, published per
   parameter in `.bki`, with call-site rejection of resource closures passed to
   a non-consuming callee. Rejected:
   - It infers a public contract from a body, so a library edit that adds an
     early return silently breaks its callers in other packages. EL1 refuses
     to guess public contracts for the same reason.
   - MP1 makes almost every callee non-consuming: `return f(x + 1);` evaluates
     a checked operator before the invocation, so the owner is live across a
     Panic edge. The promised benefit disappears in practice.
   - It cannot cover fields, generic arguments, returns or interface values,
     whose types say nothing; A20-style confinement would stay forever.
   - The diagnostic lands at the caller, away from the fix in the callee.
2. **An explicit Discharge policy at every Take-callable boundary** (the
   Thread.Scope pattern, generalized). Rejected as the default: every API pays
   for the rare case, and a policy for an opaque callable can only run that
   callable's own cleanup, which `use` already does. It stays available, and
   Std keeps it where it already exists.
3. **Drop glue:** the holder runs the environment cleanup, `@cleanup` included,
   at plain scope exit. Rejected: it is the implicit resource-release tier that
   [ownership](../../language/ownership.md) excludes, it contradicts SEM166 and
   MP1 (nothing runs on Panic for an unregistered owner), and the resource
   would close at a point the source does not show. BF-G3 rejected the same
   option for generics.
4. **Every owned callable whose environment is unknown is a MustDrop root.**
   Rejected: every function that takes a `func take` parameter and does not
   invoke it on some path, or evaluates a panicking operand first, would need
   `use`, although almost all closures own at most storage.
5. **Call-site rejection of every obligation-carrying closure at a boundary.**
   Sound but too weak: it forbids moving a socket into `Thread.Spawn` and AT4's
   resource-owning lock callbacks, which existing tests and accepted decisions
   rely on.
6. **A runtime armed flag** so the caller reclaims after the call if the
   callee did not consume. Rejected: Buk has no runtime armed flags
   ([ownership](../../language/ownership.md)).

For the permission's spelling, default and scope:

7. **Default "may carry obligations"** with an opt-out ceiling such as
   `obligation_free`: alternative 4 again.
8. **`@must_drop` on a type alias:** cannot mark an inline type such as
   `Box[erased func take()]` or a declaration-shaped parameter.
9. **Other words** (`owning`, `resource`, `linear`): `owning` also describes
   storage-only closures; `resource` and `linear` are new vocabulary. `must_drop`
   reuses the language's MustDrop vocabulary (`@must_drop`,
   `requires T: MustDrop`) and states the holder's duty.
10. **Admitting `must_drop` on every invocation kind** (the first draft of
   CE9): a repeatable callable cannot own its environment, so the marker would
   only make a Copy type MoveOnly; greenfield rejects speculative surface.

Precedent, as input only: ATS distinguishes linear closures (`cloptr1`) from
shareable ones by type, and Linear Haskell admits a closure over a linear
variable only where the receiving arrow is linear. Rust's `FnOnce` drop glue
and C++ lambdas destroy captures implicitly, which Buk's resource law excludes;
Swift's consuming captures are destroyed by `deinit`, the same tier.

For storage-only environments, the caller cannot reclaim after the call (it
does not know whether the callee invoked), and confinement (A20 extended to
call boundaries) needs the rejected callee fact. Reclaim at owner death through
the descriptor is the only route without a runtime flag.

## Design by owner, in order of work

### Two phases (coordinator-approved amendment, round-2 s2-N1/N2)

The work runs in two phases, so that implementation can start before A23 and
A24 land without widening what reaches suspending code.

- **Phase A, allowed before A23 and A24 land on the base:**
  - Step 1: the syntax, the contract field, `satisfies`, SEM419 and the
    catalog roots;
  - Step 2's environment classifier, used **only** by SEM418;
  - SEM418 itself, beside the still-present SEM321 (it only adds
    restrictions);
  - the `MirFacts` storage-owner predicate refactor of Step 4 **without** the
    callable root;
  - Step 6: the projection record, the root-bit rule and the cohort;
  - the corpus cells and migration rows, recorded as "before".
- **Phase B, only after Step 0 item 1 passes on a base that contains A23 and
  A24:**
  - Step 2's `classifyType` change and the deletion of
    `CallableEnvironmentObligation`;
  - Step 3's SEM321/A20 deletion and `canImplicitlyRetire`;
  - adding the callable root to the shared predicate (this turns on
    `addReclaims` and the `LayoutPlan` seeding);
  - Step 5's `reclaimValueWith` callable case.
  (Step 7's Std `must_drop` migration moved to Phase A by the ced-final F1
  amendment below.)

Without reclaim, the Phase B classification and `canImplicitlyRetire` changes
alone would give leaks and wrong values in suspending code; with reclaim on,
the same shapes would free through a dead or shared environment. Step 0's
BLOCKED rule gates Phase B only.

**Coordinator-approved amendment (ced-final F1).** SEM418 in Phase A would
reject every resource-owning closure that today's thread tests pass to the
still-unmarked Std concurrency headers. So the following move into **Phase
A**, because they need only Phase A mechanics (the contract field,
`MustDropRoot`, the trusted-header rule and the existing
`use`/`MirCallableDischarge` witness route):
- Step 7's Std header marking (CE7) (Runtime `Scope.Spawn` stays unmarked:
  amendment K44 below);
- the trusted-header rule (SEM306, `DeclarationContracts.trustedContract`);
- the `ConcurrencyBinding` conversion sites of section 3, rule 1;
- the mirror fixtures (AsyncExecutionTests, ProjectionConcurrencyTests,
  FfiTests);
- the [Std-returned work and body Discharge providers](#std-returned-work-and-body-discharge-providers-ce7-coordinator-approved-amendment-round-2-s3-n1)
  migration.

Every Phase A state that is pushed, checkpoints included, keeps the existing
suite green apart from the known C19 SEM416 debt. Every migration row is
assigned to a phase: the panic-edge, g12 and F# rows need only Phase A's
syntax, roots and annotated `use`, and are Phase A; the rows that depend on
storage reclaim or on the SEM321/A20 retirement (the moved A20 cells, the
SEM321 carve-out, the `Reclaims` plan assertions, CE5's by-type default for
unmarked payloads) are Phase B. If the Std marking meets a real Phase B
dependency, the implementer sends a QUESTION with the evidence.

**Coordinator-approved amendment K43a.** SEM418 makes the resource rows of
four F# tests fail in Phase A, so their `must_drop` marking moves from
Phase B (the CE5 rows) to Phase A: ResidualCaptureNativeTests "owned
collections discharge residual resource payloads" (group `captures`), the
default-noop rows of SemanticFoundationNativeTests and
ProjectionExecutionTests, and SemanticFoundationTests "generic lexical
conformance matches nested callable contracts exactly". The
[F# migration rows](#f-tests) give the targets; only CE5's by-type row
("add a row where an unmarked library type admits a storage closure by
type") stays in Phase B.

**Coordinator-approved amendment K44.** Std.Runtime `Scope.Spawn` binds
`W` to the closure's environment type, not to a callable type. With
`requires W: MustDrop` a resource-owning child would be admitted while its
`Capacity(work)` could not be disposed of (not callable: SEM031; dropped:
SEM170; bound by `use`: SEM165). The runtime surface therefore stays
unmarked: no `requires W: MustDrop`, no RuntimeScopeSpawn half of the
trusted-header rule and no SEM418 "requires W: MustDrop" help. A
resource-owning runtime child stays SEM095 at the call, pinned by the fail
cell `runtime-scope-resource-child`. Rule 8's runtime surface, the cells
`runtime-scope-child` and `runtime-scope-capacity`, and oracle O24 move to
[ASYNC-SCOPES-001](ASYNC-SCOPES-001.md): deferral verdict NEW, owned by the
`ScopeSpawn`/`ChildWork` redesign, which types that work as a callable and
removes `W`.

**Coordinator-approved amendment K58** (section 2 clarification: an unused call
result is reclaimed when bound or explicitly discarded; a bare statement discard
of an owned result is SEM149, as for every storage owner). The READY review
(surface s1, N1) found that a statement-position discard of an owned callable
result, such as `Pass(|| 1);`, reached MIR as the internal MIR046 "owned invoke
result requires one immediate disposition", because the binder's
expression-statement rule kept its own Box/List/OwnedArray root list. That rule
now asks the shared storage-owner root rule (`OwnershipObligations.storageOwnerRoot`,
the twin of `MirStorageOwners.isRoot`: Box, List, OwnedArray, an unmarked
`func take` callable, and the aggregates that reach one), so the statement form is
SEM149 for `Work`, a `Holder` with a `Work` field and `Ident[Work](...)`, and
`_ = ...` reclaims (cells `discard-statement-*` and `discard-explicit-*`;
OwnershipAgreementTests "the storage-owner root rule agrees between the binder and
MIR"). A template's discard of an unbounded `T` result is unchanged (BF-G3).

### Step 0: prerequisites and corpus first

1. Merge the latest ERA1 integration head (or main after PR69/PR70 land).
   Confirm that A23 and A24 are in: build and run the prerequisite shapes of
   appendix A (A-1 to A-5, P15, P16). Each must give 42, or the located
   rejection A24 chose. If any still gives a wrong exit, MIR051 or an
   internal error, report BLOCKED to the coordinator; do not work around it.
   This gates Phase B only. A-6 cannot pass before Phase B (it stays SEM321
   until then); it is a Phase B acceptance check, the same as the storage
   variants of the async placement cells.
2. Write the corpus cells of the acceptance matrix first. Run them on the
   unchanged compiler and record each "before" result in the completion
   matrix: the K39 shapes exit 103, the A20 shapes are SEM321, and the
   `discharge-default` baseline is recorded as observed (SEM144 by code
   reading).
3. Write the migration rows of Step 7 into the completion matrix with their
   before and after expectations.

### Step 1: the contract component (`Buk.SourceSyntax`, `SemanticModel.fs`, type catalogs)

- Parse `must_drop` in `callable_signature` and `callback_parameter`, and the
  optional `use` annotation (CE6). Syntax tree, printer and canonical
  formatting. SEM419 for `must_drop` on a repeatable kind.
- `CallableContract` gains `MustDrop: bool`. Every constructor, the interning
  key, substitution, `satisfies` (section 3, rule 2) and the completed reading
  of CALLABLE-IDENTITY-EL1-001 include it.
- `SemanticTypeCatalog.requestCallable`: `MustDropRoot = contract.MustDrop`;
  `MoveOnlyRoot = (Invocation = Take) || contract.MustDrop`.
- The HIR and MIR type kinds (`MirCallable contract`) carry the flag; the
  `HirTypeDefinition` and `MirFacts` ownership adapters stay the twins of the
  binder's (OwnershipAgreementTests). `MirValueVerification.symbolicCallable`
  gains the widening clause.

### Step 2: ownership classification (`OwnershipObligations.fs` and its HIR/MIR twins)

- `classifyType` of a callable type: a repeatable kind is
  `NoDispositionObligation`; an unmarked `func take` is
  `StorageReclaimObligation`; a `must_drop` callable is `CleanupObligation`.
  `CallableEnvironmentObligation` is deleted.
- One environment classifier, `environmentObligations` (section 1), used by the
  binder's SEM418 check, the HIR tripwire, the MIR079 plan check and the
  Discharge value proof. It reads type parameters through BF-G3's
  `isMustDropUnder`, never through `classifyType`'s `UnknownObligation` (trap
  T5).
- `expressionIsNoopSafe` becomes "the value's environment is obligation-free"
  (storage captures are safe), and unmarked callable payloads are
  obligation-free by type in `ensureDefaultNoopConformance` (CE5).

### Step 3: binder (`BodyBinding.fs`, `ClosureBinding.fs`, `BoundFlow.fs`, `BodyState.fs`, `DeclarationCompletion.fs`, `ConcurrencyBinding.fs`, `DeclarationContracts.fs`, `ConformanceBinding.fs`)

- One conversion owner applies SEM418 wherever a closed thunk receives its
  callable type: the expected-type replacement in `BodyBinding`, the
  repeated-callback binder (no type-parameter surface supplies a contract:
  section 3, rule 8 and amendment K44; no generic closure-typing route), and
  the Std concurrency entry points in `ConcurrencyBinding`. It applies the
  section 8 precedence.
- Delete the SEM321 machinery: the `let` "next statement" rule
  (`bindStatementSequence.requireDischarge`), the assignment rule,
  `storedClosureProblem`/`storedClosureResult`, `BoundFlow.storedComponents`
  and `BoundFlow.movedLocal` if nothing else uses them, `owningClosureCandidates`
  and `LocalBinding.CallableEnvironmentObligation`. Pattern-exit consistency
  that read the flag reads the type instead.
- `canImplicitlyRetire` (binder and `HirTypes` twin): true for an unmarked
  callable, false for `must_drop`. Reassignment, field stores and
  `MutView.Set`/`Replace` of unmarked callables become ordinary storage
  replacement; SEM351 still guards their frame escapes.
- The MustDrop checks (SEM166, SEM170, SEM149, SEM203, SEM174, SEM095) apply to
  `must_drop` callables through the type's `MustDropRoot`; no callable special
  case is added.
- `use` admits any Take callable as today, and the annotated form.
- `DeclarationContracts.trustedContract`: the trusted-header rule (section 7).
- `ConformanceBinding.defaultNoopImplementation`: the witness disposal (section 5) for a
  `must_drop` payload.

### Step 4: MIR (`MirFacts.fs`, `MirTransforms.fs`, `MirFlowVerification.fs`, `MirValueVerification.fs`, `MirAsync.fs`)

- **One storage-owner predicate.** A single root predicate in `MirFacts`
  (`MirBox`, `MirList`, `MirOwnedArray`, and `MirCallable c` with
  `c.Invocation = Take && not c.MustDrop`) and one reaching closure over it
  (`SemanticTypeGraph.typesReachingWithWork`, as `primitiveWithWork` computes
  `storageTypes` today) serve `MirTransforms` (`storageTypes`/`boxTypes`, renamed
  `storageOwnerTypes`), `LayoutPlan` (step 5) and MIR042. No layer keeps its own
  root list.
- `addReclaims` then reclaims callable owners where it reclaims `Box`/`List`
  owners: Take parameters, locals, overwritten slots, discarded temporaries and
  every controlled exit, Panic included. Its retirement sets already treat a
  Take invocation (`MirCallableInvoke` with a retiring pass) as a move, so an
  invoked callable is not reclaimed.
- **Partial moves.** `retirements` retires the whole root local for
  `MirPass(Take, MirField(local))` (around `MirTransforms` lines 1980–1985).
  Invoking `h.W()` on `Holder { W: Work, Items: List[i32] }` must leave `Items`
  reclaimed exactly once: either the field-qualified retirement keeps the
  siblings owned, or the binder rejects the partial move as it does for other
  non-Copy fields (BF-G4A). Pin which with the `invoke-field-sibling` cells.
- The closure cleanup plan in `expandDefers` keeps its shape: a Take capture of
  an unmarked callable is a `MirClosureCallableCleanup` action today and becomes
  a `Reclaims` entry of a storage owner; a `must_drop` capture stays an action.
- `verifyControlledExit`: MIR042 over the shared reaching set; MIR055 covers
  `must_drop` callables.
- `MirValueVerification`'s closure plan check adds the MIR079 rule of section 8.
- `MirAsync` cancellation plans reclaim callable owners held in frame slots;
  `canonicalRollbackOrigins` keeps its callable rollback for a taken operand of
  an awaited invoke. Each owner is reclaimed exactly once (trap T9).

### Step 5: LLVM and layout (`LlvmCleanup.fs`, `LlvmCallables.fs`, `LayoutPlan.fs`)

- `LlvmCleanup.dischargeCallableEnvironment` is the one native route: null-check
  the cleanup word and call it with the environment pointer. It serves:
  - `MirCallableDischarge` (`use`, as today);
  - `reclaimValueWith` of a callable-typed owner or member (new case);
  - a nested callable capture in `emitClosureCleanup`, whose inline copy of the
    same sequence (`MirClosureCallableCleanup` branch) is deleted.
- `LayoutPlan` takes its storage roots from the shared predicate of Step 4, so
  callable roots and the aggregates that reach them are in `StorageTypes`
  (which `ownsStorage` and `dischargeElement` route by) and in the seeds of
  `DischargeTypes`. A `List[Work]` or `Holder` reclaim then takes the storage
  route.

### Step 6: projection and import

- `ProjectionContracts.fs`: `CallableTypeContract` becomes a record with the
  eighth flag; the cohort advances.
- Every destructuring site moves to the record (appendix B lists the 14 files).
- `ProjectionIndexVerify`: the root-bit rule of section 6.
- `ImportedTypeCatalog`: derive `MoveOnlyRoot` and `MustDropRoot` of an imported
  callable type from its contract (around its lines 999–1000 and 1621–1622).
- `ProjectionConformanceVerify`: signature equality includes the flag (T11).

### Step 7: Std, tests and migration (CE7)

- Std: the table of section 7, through lane M's slot. Then `locks -Apply`,
  `grants` and the numeric policy.
- Migration: every row of the [migration table](#migration-table). Each
  migrated test that backs a ledger evidence ID keeps or re-binds its claim in
  the completion matrix.
- `dogfood/` has no closures (checked), so it needs no migration.

### Step 8: documents, ledgers and evidence (see below)

## Migration table

"Intent kept" says whether the migrated cell still tests what it tested, by
marking the type `must_drop` where the original captured a resource.

### Corpus

| Site | Today | Target | Intent kept |
| --- | --- | --- | --- |
| `fail/closure-obligation/a20-box-payload.buk`, `a20-let-control.buk`, `a20-let-into-field.buk`, `a20-list-element.buk`, `a20-tuple-element.buk`, `a20-union-payload.buk` (ERA1 integration) | SEM321 | **moved** to `run/callable-env-drop/a20-*.buk`, exit 42: their `Box[i32]` captures are storage-class, so they now run and double as leak detectors | yes (storage in each carrier) |
| `fail/closure-obligation/a20-struct-field.buk` | SEM321 | moved to `fail/callable-env-drop/a20-struct-field.buk`: SEM418 at the `take items` capture entry | yes |
| `run/closure-obligation/a20-field-without-obligation.buk` | 42 | moved to `run/callable-env-drop/`, unchanged, comment updated (storage-owning closures are now admitted too) | yes |
| `closure-obligation/` directory | — | deleted after the moves (greenfield: one home for the rule) | — |
| `run/panic-edge/implicit-take-capture-consumed-first.buk` | 42 | `let action: scoped func take(): i32 = ...` becomes `use action: scoped must_drop func take(): i32 = ...` in both functions; 42 | yes (MP1 inside the body) |
| `fail/panic-edge/implicit-take-capture-across-call.buk` | SEM170 @ 22:59 | same rewrite; SEM170 at the `PanicBefore(flag)` call inside the closure body, location recomputed | yes |
| `run/borrow-fix-g12/generic-list-closure-dropped.buk`, `generic-ownedarray-closure-dropped.buk` | 42 | `type Work = must_drop func take(): i32;` (`Pass` keeps forwarding, now with `return take work;` as the MustDrop return law requires; `use f = Pass(...)` stays); 42 | yes (the G12 reclaim of a List/OwnedArray of Resource) |
| `fail/borrow-fix-g12/return-mustdrop-ownedarray-capture.buk` | SEM351 @ 27:5 | `type Work = must_drop func take(): i32;` and `use w: Work = [take items] || ...; return w;`; SEM351 at the return, location recomputed (marking alone gives SEM166 at the `let`) | yes |
| the three `tests/borrow-matrix/g12/` mirrors of the three g12 cells | as above | the same rewrite (mirrors stay byte-identical to their corpus twins apart from their headers) | yes |
| the SEM321 next-statement carve-out (`let x: Work = [take r] ...; x()` was accepted) | 42 | new `fail/callable-env-drop/let-immediate-invoke.buk`: SEM418 | — |
| a bare statement discard of an owned callable result, or of an aggregate reaching one (`Pass(closure);`; amendment K58) | accepted and leaked on the base; the internal MIR046 after Phase B | SEM149 at the statement; spell `_ = Pass(closure);` or bind the result. No first-party program uses the form (Std, `dogfood/` and the broad READY selection show no MIR046) | — |
| `fail/memory-safety/view-write-callable-obligation-set.buk` (found by the READY broad selection) | SEM203: `MutView[Action].Set` over an unmarked `scoped func take` | `type Action = scoped must_drop func take(): i32;`: SEM203 @ 12:5 and the cascade SEM170 @ 10:35 for the unconsumed `next` (positions pinned). Unmarked, the old payload is reclaimed (CE1) and the cell reports only the scoped escape SEM351 | yes (only a `must_drop` callable can hide an obligation) |
| `fail/memory-safety/g1b-rv-body-take-list-child-look.buk` and its `tests/borrow-matrix/g1b/` mirror (found by the READY broad selection) | SEM206, SEM144 | SEM144 (no `@default_noop` for the storage-capturing Thread `Scope` body) is gone by CE5's value proof; the cell keeps SEM206 @ 22:5 and now reports the ERA1 C19 debt SEM416 @ 23:18 at the `Scope` call, which SEM144 had masked; the mirror's verdict is `reject SEM206\|SEM416` | yes (a boundary rejection; the C19 migration owns SEM416) |

### Std-returned work and body Discharge providers (CE7; coordinator-approved amendment, round-2 s3-N1)

A mechanical migration, in Phase A with the Std headers (ced-final F1). Callers that pass a
closure into Std need nothing; code that receives work Std hands back, or that
provides a body Discharge, must spell `must_drop`.

| Sites | Today | Target | Intent kept |
| --- | --- | --- | --- |
| every helper parameter that receives Std-returned work (`func Discard[T,E](func take work(): T fails E) { use rejected = take work; return; }` called as `Discard(take failure.Work)`, and the `Consume`, `Invoke`, `InvokeWork` and `Dispatch(func take ...)` helpers): about 183 files by `git grep -E "take [a-z]+\.Work\)"` at 71d18a8d, namely 54 fail and 45 run corpus cells (mostly `memory-safety/g1a*`, `g1b*`, `scope-child-*`, `structured-child-*` and `borrow-fix-g1c*`), 73 borrow-matrix mirrors (g1a, g1b, g1c, g1c2, g2c2, g5b, evidence) and the F# files FfiTests, RuntimeScopeNativeTests, RuntimeScopeTests, ThreadBoundaryTests, ThreadCaptureCleanupNativeTests, ThreadCrossingTests, ThreadNativeFixtureTests, ThreadResultNativeTests, ThreadScopeCaptureNativeTests, ThreadScopeNativeTests and ThreadSpawnNativeTests | an unmarked `func take` helper parameter | `must_drop func take ...` (otherwise the narrowing coercion is SEM019) | yes |
| every `Discharge[scoped func take(change ThreadScope[...]) ...]` conformance (16 sites: ThreadNativeFixtureTests, 7 g1b borrow-matrix cells, 7 corpus g1b cells and `lib/Std.Thread` itself) | unmarked payload | `Discharge[scoped must_drop func take(change ThreadScope[...]) ...]` | yes |

Rules for these rows:
- The borrow-matrix mirrors stay byte-identical to their corpus twins (apart
  from their headers).
- The expected diagnostics and their locations of every migrated fail cell
  must not move. A cell whose first error becomes SEM019 instead of its
  original borrow diagnostic is a failed migration.
- The completion matrix records a grep-to-zero check: after the migration, no
  unmarked helper receives Std-returned work and no unmarked body Discharge
  provider remains (the grep patterns and their zero results are recorded).
- The counts come from a grep; helper spellings other than `take x.Work)` may
  add sites, and each found site joins these rows.

### F# tests

| File and exact test name | Today | Target | Intent kept |
| --- | --- | --- | --- |
| CheckedArithmeticNativeTests "erased constants preserve immediate closure discharge" | `return action();` row runs 42; the other two rows SEM321 | renamed "erased constants preserve closure use registration": `type Work = scoped must_drop func take(): i32;` and `use action: Work = ...`; all three rows build and run 42 (`use` cleans the un-invoked action in rows 2 and 3) | partly: the next-statement rule it guarded is retired; the erased-constant interaction with the registration stays tested |
| MirVerifierTests "ownership-bearing closure environments require use on every terminal path" | SEM321 on four exits | rename "must_drop closure locals require use on every terminal path": `type Work = scoped must_drop func take(): i32;`, `let action: Work = ...`: SEM166 on all four exits; a twin with `use action: Work = ...` binds | yes |
| MirVerifierTests "constructor storage transfer must follow call operands" | comment says source can no longer store a storage-capturing closure (A20) | the comment returns to the closure form: a storage-capturing closure in a field is admitted again, so the forged MIR may use it | yes |
| MirAsyncTests "repeatable retained closure generations reject before aliasing cleanup or frame reuse" | scalar SEM320, owned SEM321 | scalar row unchanged (SEM320); owned row: `type Work = scoped must_drop func take(): i32;`, so the loop's `let current: Work = [take resource] ...` is SEM166 and the expected ID changes from SEM321 to SEM166; a storage-capture twin of the owned row is added and expects the retained-generation rule A23/A24 defines (42 with distinct environments, or its rejection) | yes (the owned shape is still rejected before aliasing) |
| MirAsyncTests "Take nested closures across await retain every environment" | plan with a nested `MirClosureCallableCleanup` | the inner `Work` capture is storage-class, so the outer plan has a `Reclaims` entry instead of an action; update the plan assertion | yes |
| MirBorrowTests "Take capture disarms caller cleanup only at construction" | runs both rows | `let actionValue: scoped must_drop func take(): i32 = ...` is SEM166; rewrite as `use action: scoped must_drop func take(): i32 = {captures} \|\| Consume(take resource);` (the explicit `take actionValue` hop is gone) | yes |
| MirBorrowTests "CodegenReady authenticates closure environment cleanup plans" | resource captures through `scoped func take` | mark the action type `must_drop`; the plan's action list is unchanged; add a storage-capture variant whose plan has `Reclaims` only | yes |
| SemanticFoundationNativeTests "default noop callable evidence is exact owned environment evidence" (Phase A, amendment K43a) | value-specific rows over unmarked `Work` | mark `Work` `must_drop` (the value proof applies only to `must_drop` payloads under CE5); `let first`/`let second`/`let work` locals become `use` (`use second: Work = take first;`; a `use` binding records its initializer for the value proof as a `let` does); capture-free and Look rows 42; `freeThenOwned`, `ownedThenFree`, `ownedAlias` SEM144; `doubleTake` SEM117; `explicitRoot` 42 | yes |
| ResidualCaptureNativeTests "owned collections discharge residual resource payloads" (group `captures`; Phase A, amendment K43a) | `let actionValue: scoped func take(): i32 = ... ; use action = take actionValue;` over Resource and `List[Resource]` captures | `use action: scoped must_drop func take(): i32 = ...;` (the `take actionValue` hop is gone); the nested row's `Invoke` takes `must_drop func take action(): i32`; exits and markers unchanged | yes |
| SemanticFoundationTests "generic lexical conformance matches nested callable contracts exactly" (Phase A, amendment K43a) | rejected rows SEM144 | mark every `Work` alias `must_drop` except the repeatable `LookWork` of the invocation-mode row, which cannot carry it (SEM419) (otherwise CE5 admits the default by type and the rows stop testing provider matching); provider bodies use `use discard: scoped must_drop noalloc no_panic no_trap func take(): i32 = [take value] \|\| 0; discard();`; `ownedDefault` uses `use work: Work = ...`; SEM144 as today; `storedDefaults` stay on an unmarked `Work` and bind | yes |
| SemanticFoundationTests "default noop rejects storage and reference-count obligations" | storage owners SEM144 | unchanged (non-callable payloads) | yes |
| ProjectionExecutionTests "default noop capability is authenticated and equal source free" (Phase A, amendment K43a; the by-type row is Phase B) | SEM144 rows | the library's `Work` becomes `must_drop` and its `Resource` cleanup is exported (a capture of an imported type whose `@cleanup` the importer cannot see has no canonical cleanup there: SEM418's variant, the same law as `use`'s SEM165); SEM144 rows unchanged; the SEM299 row (a scoped callable escaping through `Forward`'s result) uses a local unmarked callable type, because the `must_drop` `Work` at `Forward`'s unbounded `T` is SEM095 first; add a row where an unmarked library type admits a storage closure by type | yes |
| NativeCallableTests "transferred callable captures preserve backing and cleanup once" | runs | `Call[T](take f: scoped must_drop noalloc no_panic no_trap func take(): T)` | yes |
| AsyncExecutionTests (the embedded `module Std.Kernel` mirrors around lines 303 and 546) and ProjectionConcurrencyTests (around line 554) | mirror `RuntimeHost.Run`/`RuntimeHostBody` | mirror the CE7 header (`must_drop`); a forged unmarked mirror is SEM306 | yes |
| FfiTests (the `module Trusted.Thread` mirror around line 3589) | mirrors Thread headers | mirror the CE7 headers | yes |
| RuntimeCancellationTests "Change replacement has one final caller owner on completion and cancellation" (`RejectedBodyDischarge`) | runs | verify only: its provider over `RuntimeHostBody` keeps working | yes |
| ClosureContextTests "principal Take capture transfers a custom cleanup owner whole" (amendment s3-N2) | `let actionValue: scoped func take(): i32 = {captures} \|\| ConsumeWrapper(take owner)` over a `@must_drop` owner runs | the action type becomes `scoped must_drop func take(): i32`, bound by `use` (a `let` of it is SEM166); otherwise SEM418 | yes |
| SemanticExplanationTests "nested Take explanations distinguish construction cleanup from inner transfer" (amendment s3-N2) | `Invoke(func take action())` given `\|\| Consume(take owner)` | the parameter becomes `must_drop func take action()`; otherwise SEM418 | yes |
| SemanticExplanationTests "closure explanations preserve source authority choices and witnesses" (amendment s3-N2) | the same shape | the same rewrite; the expected explain text prints `must_drop` | yes |
| catch-all (amendment s3-N2) | any other test that newly fails with SEM418, SEM419 or SEM019 because of this slice | gets its own row in the completion matrix with its before and after results | — |

Evidence bindings: `lang.ownership-modes` cites
`MUSTDROPPANICEDGE001.take-parameter-panic-edge-corpus`, and
`lang.mustdrop-use-static-cleanup` cites `CORECLOSURE001.capture-cleanup-windows`
and `CORECLOSURE001.deferred-take-exits-windows`. Any migrated test that backs
one of these IDs keeps its TRX name or gets its claim re-bound in the completion
matrix.

## Known traps

- **T1. `func take` admits repeatable values.** A `func take` slot may hold a
  converted `func` or `func change` closure whose word is null. Never assume a
  non-null word from the type; always null-check.
- **T2. The environment's memory is not this slice's.** Reclaim runs the word
  on the environment's contents only. Where the memory lives is owned by
  section 0's owners: the creating frame's stack slot (synchronous), a frame
  field (suspending, after A24), a structured child slot, or Thread.Spawn's
  heap `thread_environment`. If a reclaim ever reads an environment that is
  not alive, the bug is in placement (A23/A24), not in the reclaim.
- **T3. Invocation consumes.** Reclaim follows retirement: a Take invocation
  retires the callable, so no reclaim follows it, also on the invocation's
  failure and Panic edges, where the callee already owned the captures.
- **T4. Moved registrations.** `appendExplicitCapture` moves an armed `use`
  registration into the closure. Such a capture is obligation-class by its type
  already; never classify by "was it registered".
- **T5. Generic parameters.** `classifyType` maps a type parameter to
  `UnknownObligation`. The environment classifier must read BF-G3's bound:
  unbounded is storage, MustDrop-permitted is obligation. Reading Unknown as an
  obligation would reject every generic Take capture; reading it as storage for
  a permitted `T` would be unsound.
- **T6. One predicate, three layers.** The binder, the HIR tripwire and the
  MIR079 plan check call the same classifier over their own catalogs, and
  OwnershipAgreementTests pins their agreement. The storage-owner predicate of
  Step 4 is likewise shared by MirTransforms, LayoutPlan and MIR042.
- **T7. Failure edges.** Do not relax SEM174: an un-invoked callable Take
  parameter on a failure edge still needs a disposition, like a `List`.
- **T8. Copy.** `must_drop` makes a `func take` type MustDrop; it was MoveOnly
  already. Check that every MustDrop predicate (binder, HIR, MIR, projection)
  reads `MustDropRoot`.
- **T9. Async rollback.** A taken `func take` operand of an awaited invoke has
  a rollback `MirCallableCleanup` in the cancellation snapshot. The frame-slot
  reclaim must not also reclaim it: one owner per path.
- **T10. Discharge of a slot.** CE5's by-type no-op for unmarked payloads is
  valid for slots only because the type proves it for every future value; a
  `must_drop` slot still needs an explicit policy.
- **T11. Interfaces and conformances.** Signature equality must include the
  permission (binder and `ProjectionConformanceVerify`), or a conformance could
  drop it.
- **T12. Lane M paths.** `lib/Std.Thread` and `lib/Std.Runtime` belong to lane
  M; coordinate the slot and re-lock.
- **T13. Placement is a prerequisite, not a step.** Do not change environment
  placement here; A23 and A24 own it. If a prerequisite shape fails on the
  base, stop (Step 0).
- **T14. RS2.** Do not relax RECURSIVE-STORAGE-001's callable roots in this
  slice (CE10).
- **T15. Std bodies under MP1.** Once Std's work and body parameters are
  `must_drop`, a Std body that performs a panic-capable operation before
  invoking, returning or registering its work is SEM170. Check
  `RuntimeHost.Run`'s source body and every Std helper that forwards work.
- **T16. WC-18.** Do not reclaim callable owners through the non-retiring
  `MirIntrinsicCleanup` path; `use` plus reclaim stays single only because
  `MirCallableDischarge` retires.

## Acceptance matrix

Corpus cells live in `tests/corpus/run/callable-env-drop/` and
`tests/corpus/fail/callable-env-drop/`. Dependencies: `Std.Kernel`, plus
`Std.Memory` where a List is built, and `Std.Thread`, `Std.Sync` and
`Std.Runtime` for the concurrency cells. Run cells exit 42; the process exit
check reports a storage leak as 103, so every storage cell is also a leak
detector. Exact counts come from the native rows.

### Storage reclaim (run)

| Cell | Program | Expect |
| --- | --- | --- |
| `param-drop` | K39 `Drop(take w: Work)` never invokes a closure that took a `List[i32]` (appendix A, P1) | 42 (today 103) |
| `param-drop-nested` | `Drop` receives `[take w] \|\| w() + 1`, whose `w` itself took a List | 42 |
| `param-invoke` | `Invoke(take w: Work)` invokes | 42 |
| `param-conditional` | `if c { return w(); } return 0;` for `c` true and false (two cells) | 42 |
| `holder-field` | P12: `Keep(take w: Work): Holder` stores a closure that took a `List[i32]`; the Holder is dropped | 42 (today 103) |
| `holder-field-literal` | `Holder { W: [take xs] \|\| Sum(take xs), Id: 1 }` dropped (today SEM321 under A20) | 42 |
| `a20-*` (six moved cells) | the A20 Box-capture shapes (migration table) | 42 |
| `union-tuple-array` | the closure in a union payload, a tuple and a `[Work; 2]`, each dropped | 42 |
| `box-list-elements` | `Box[Work]`, `List[Work]` (reserved) and `Option[Work]` holding owning closures, dropped | 42 |
| `local-let` | `let w: Work = [take xs] \|\| Sum(take xs);` never invoked (today SEM321) | 42 |
| `call-result-unused` | P20: `let w = Pass(closure);` never used | 42 (today 103) |
| `discard-explicit-work`, `-holder`, `-ident` | `_ = Pass(...)`, `_ = Keep(...)` (a `Holder { W: Work }`) and `_ = Ident[Work](...)`, each capture-free and storage-capturing (amendment K58) | 42 |
| `discard` | `_ = Pass(closure);` | 42 |
| `var-overwrite` | P21: `var w = Pass(a); w = Pass(b); return 41 + w();` | 42 (today 103) |
| `field-overwrite` | `h.W = Pass(b);` on a local Holder, and `MutView.Set` of a Work slot | 42 |
| `pattern-binding` | `match s { .Full(w) => 0, .Empty => 0, }` and `let (w, n) = t;`, `w` never invoked | 42 |
| `invoke-field-sibling` | `h.W()` on `Holder { W: Work, Items: List[i32] }` | 42, `Items` reclaimed once (or the located partial-move rejection pinned in Step 4, as a fail cell) |
| `generic-drop` | P19: `G[Work](closure)` where `G[T](take t: T)` drops `t` | 42 (today 103) |
| `generic-container` | a generic `Wrap[T] { V: T }` instantiated with Work and dropped | 42 |
| `return-early-break` | an owned Work local left by `return`, `break` and `continue` | 42 |
| `failure-edge-use` | a fallible callee does `use held = take w;` and fails | 42 |
| `failure-before-entry` | `F(closure, try Next())` where `Next` fails: the caller reclaims | 42 |
| `copy-borrow-captures` | Look, Change and `[copy k]` closures stored, dropped and invoked | 42 |
| `capture-free` | `\|\| 42` passed, stored and dropped | 42 |
| `move-only-capture` | a closure that took a `@move_only struct Token { Value: i32; }` (MoveOnly, no storage, no obligation), converted to an unmarked `Work`, dropped and invoked (amendment s3-N3; class none, never SEM418) | 42 |
| `erased-interface-owner` | an erased interface value whose concrete struct holds an unmarked `Work` that took a List, dropped | 42 |

### Async placement (run)

Each cell exists twice, once with a Copy capture (`[copy k] || Twice(k)`) and
once with a storage capture (`[take xs] || Sum(take xs)`), in a suspending
function under `RuntimeHost.Run` with a `Fill`-style clobber after the
`await` (appendix A, A-1 to A-5):

| Cell | Shape across `await` | Expect |
| --- | --- | --- |
| `async-field` | closure in a struct field | 42, or the located rejection A24 chose |
| `async-union` | closure in a union payload | same |
| `async-list` | closure pushed into a reserved `List` | same |
| `async-call-result` | `let w = Pass(closure);` | same |
| `async-loop` | a closure per iteration kept in a `List` across an `await` in the loop | 42 with distinct environments, or the rejection |

### Obligation-carrying environments (run)

| Cell | Program | Expect |
| --- | --- | --- |
| `must-drop-use-param` | `func Run(take job: must_drop func take(): i32, go: bool)` with `use held = take job;`; the closure took a `@must_drop` Resource; both `go` values | 42; the resource closes once (oracle row O12) |
| `must-drop-invoke-first` | `return job();` with no earlier panicking operation (MP1 satisfied without `use`) | 42 |
| `must-drop-forward` | `job` forwarded through two `must_drop` parameters, then invoked | 42 |
| `must-drop-use-local` | `use job: must_drop func take(): i32 = [take r] \|\| Close(take r);` invoked on one path, cleaned up on the other | 42 |
| `must-drop-aggregate` | `struct Task { Job: must_drop func take(): i32; }`, built, destructured, then `use` | 42 |
| `must-drop-generic` | `func Keep[T](take t: T): T requires T: MustDrop` returns a `must_drop` callable, then `use` | 42 |
| `must-drop-widening` | an unmarked closure passed to a `must_drop` parameter and cleaned up by `use` | 42 |
| `obligation-carrier-capture` | the K39 `calldrop` closure (a `List[Resource]` with its policy) passed to a `must_drop` parameter and `use`d | 42; the policy discharges the element once |
| `type-parameter-permitted` | a closure that took a Resource passed with an explicit type argument, `Hold[Job](...)`, to `func Hold[W](take w: W): W requires W: MustDrop`, returned and `use`d (amended, round-2 s1-N1) | 42 |
| `thread-spawn-resource` | `Thread.Spawn` of a closure that took a Resource, joined | 42 |
| `thread-spawn-not-started` | `Spawn` returns `NotStarted(ThreadStartFailure)` (the native fixture's start failure); the caller disposes of the `must_drop` work by `use` | 42; cleanup once |
| `thread-scope-child-resource` | `ThreadScope.Spawn` of a child closure that took a Resource | 42 |
| `runtime-scope-child`, `runtime-scope-capacity` | moved to [ASYNC-SCOPES-001](ASYNC-SCOPES-001.md) (amendment K44) | — |
| `discharge-default` | `Thread.Scope` with a storage-only body and no `bodyDischarge` argument (the no-op default is admitted by value; the Step 0 baseline records today's result) | 42 |
| `runtime-host-policy` | the existing `RejectedBodyDischarge` provider pattern against the marked `RuntimeHostBody` | 42 |

### Rejections (fail)

| Cell | Program | Expect |
| --- | --- | --- |
| `param-obligation` | K39 `calldrop`: the `List[Resource]` closure passed to `Drop(take w: Work)` | SEM418 at the `take items` capture |
| `param-resource-explicit` | P4: `[take r]` of a `use`-bound Resource into `Drop(take w: Work)` | SEM418 |
| `callkeep-obligation` | K39 `callkeep` (`Keep` with the `List[Resource]` closure) | SEM418 |
| `a20-struct-field` | the moved A20 cell | SEM418 |
| `payload-element-obligation` | new Resource-capturing variants (not conversions of the A20 cells) in a union payload, a tuple element, a Box payload and a List element (four cells) | SEM418 each |
| `let-obligation` | `let w: Work = [take r] \|\| Close(take r);` | SEM418 |
| `let-immediate-invoke` | the removed SEM321 carve-out: `let x: Work = [take r] ...; return x();` | SEM418 |
| `inferred-capture` | `Drop(\|\| Close(take r))` with inferred Take capture | SEM418 at `take r` in the body |
| `nested-must-drop-capture` | `[take job] \|\| job()` where `job: must_drop ...`, converted to Work | SEM418, message names "through callable 'job'" |
| `shared-capture` | a closure that took a `Shared[Config]`, to Work | SEM418 |
| `no-canonical-cleanup` | a closure that took a `@must_drop` value without `@cleanup`, to a `must_drop` type | SEM418, "no canonical cleanup" variant |
| `type-parameter-unbounded` | a closure that took a Resource passed with an explicit type argument, `Hold[Work](...)`, to `func Hold[W](take w: W)` without a bound (amended, round-2 s1-N1) | SEM418 (the concrete `Work` target) |
| `type-parameter-literal` | a closure literal passed to `func Hold[W](take w: W)` without a type argument | SEM299 (rule 8: no generic closure-typing route) |
| `runtime-scope-resource-child` | a closure that took a `@must_drop` Resource passed to Std.Runtime `scope.Spawn` (amendment K44) | SEM095 at the `Spawn` call, as on the base |
| `narrowing-coercion` | a `must_drop` parameter passed to an unmarked parameter | SEM019 with the permission note |
| `narrowing-assignment` | `var w: Work = ...; w = job;` with `job: must_drop ...` | SEM025 with the note |
| `var-widening` | an adopted `var w = <unmarked closure literal>;` reassigned a `must_drop` value (RE6) | SEM025 |
| `change-slot-invariance` | `change w` of an unmarked `var` slot passed to `func Run(change action: must_drop func take(): i32)` | SEM019 |
| `invariant-list` | `List[Job]` passed where `List[Work]` is expected | SEM019 |
| `let-must-drop` | `let job: must_drop func take(): i32 = ...;` | SEM166 |
| `must-drop-falls-through` | `func Drop(take job: must_drop func take(): i32): i32 { return 1; }` | SEM170 at the parameter, the existing MustDrop parameter law (the design text said SEM166, which is the local-binding code) |
| `must-drop-panic-edge` | `return job(x + 1);`, where `x + 1` may panic before the invocation | SEM170 at `x + 1` |
| `must-drop-overwrite` | reassigning a live `must_drop` var; storing over a `must_drop` field | SEM149; SEM203 |
| `discard-statement-work`, `-holder`, `-ident` | the bare statements `Pass(...);`, `Keep(...);` and `Ident[Work](...);`, each capture-free and storage-capturing (amendment K58) | SEM149 at each statement |
| `must-drop-unbounded-generic` | `G[Job](job)` with an unbounded `G[T]` | SEM095 |
| `must-drop-fallible` | a fallible callee fails before invoking a `must_drop` parameter | SEM174 |
| `discharge-must-drop-slot` | a `Discharge[Job]` default for a mutable slot | SEM144 |
| `template-permitted-capture` | in `func F[T](take t: T) requires T: MustDrop`, `Drop([take t] \|\| 1)` | SEM418 at the template, with no instance |
| `conformance-drops-permission` | an interface method `func Run(take job: must_drop func take(): i32)` implemented with an unmarked parameter | the existing conformance-signature mismatch |
| `repeatable-must-drop` | `type F = must_drop func(): i32;` and `must_drop func change(): i32` | SEM419 at `must_drop` (two cells) |
| `extern-must-drop` | `extern("c") unsafe must_drop func(): C.Int` | SYN106 |
| `prefix-order` | `noalloc must_drop func take(): i32` and `must_drop must_drop func take(): i32` | SYN179 (two cells) |
| `use-annotation-mismatch` | `use x: Work = [take r] \|\| Close(take r);`; `use x: Job = 42;`; `use x: i32 = 42;` | SEM418 (cell `use-annotation-obligation`); SEM022 (as for `let`); SEM164 \"use requires a MustDrop initializer\" (cell `use-annotation-scalar`, as `use x = 42;` is today) |
| `escape-change-field` | an owning closure stored into a `change` parameter's field | SEM351 |
| `escape-mutview-set` | an owning closure stored through `MutView.Set` into a caller's slot | SEM351 |
| `escape-returned-payload` | an owning closure in a returned `Box`, union and `Option` payload (three cells) | SEM351 |
| `escape-returned-wrap` | an owning closure in a returned generic `Wrap[T]` | SEM351 |
| `precedence` | one closure literal that is SEM227, escaping, SEM418 and SEM351 candidate at once, reduced step by step (four cells) | SEM227; then the escaping rejection; then SEM418; then SEM351 |
| `trusted-header-unmarked` | a forged Std-shaped trusted `Spawn` header with an unmarked work type (test-graph authority, as the existing trusted-header fail cells do) | SEM306 |

### Boundaries and grammar (run unless noted)

- B1. A capture-free closure into Work has a null cleanup word: the
  BackendTests IR check finds no indirect cleanup call for it after the
  null-check folds.
- B2. A closure whose Take capture is an unmarked callable parameter with a
  capture-free value is storage-only (today "not no-op safe").
- B3. Unbounded generic Take capture: `func F[T](take t: T) { Drop([take t] \|\| 1); }`
  instantiated with `List[i32]` and with `i32`: 42, no leak.
- B4. Zero-iteration loop and `break` before the first invocation of an owned
  callable local.
- B5. An `escaping` unmarked parameter type is unaffected: capturing closures
  are still rejected by the existing escaping rule (part of `precedence`).
- B6. A user `Spawn`-like function with an unmarked parameter receiving the
  `thread-spawn-resource` closure: SEM418 (fail cell).
- B7. `must_drop` as an identifier: `let must_drop = 1; return must_drop + 41;`
  runs 42.
- B8. Printing: `bukc` check output, `explain` and hover of a declaration
  `type T = scoped must_drop noalloc no_panic no_trap func take(): i32;` print
  the prefixes in canonical order (F# test in an existing explain/hover test
  file, named by the implementer).
- B9. `Box[erased must_drop func take(): i32]`: parse and identity only (a
  distinct type from the unmarked spelling), if erased callable types parse
  today; otherwise N/A, recorded in the completion matrix.

### Exactly-once native oracles (F#)

Rows in `tests/Buk.Tests/RuntimeCancellationTests.fs` (an existing file, so no
new test-affinity rule), using `allocationOracle`'s tags, `frees(tag)`,
`duplicate_frees()`, `allocation_errors()` (adjusting the tag count as
`borrowedSource` does) and `mark_cleanup`/`cleanup_count` for semantic cleanup.
Lists reserve their capacity up front, because the oracle's `HeapReAlloc`
returns null. Each row asserts one release per tag, no duplicates and no
allocation errors, and the semantic cleanup count shown.

- **Theory "callable environments reclaim their storage exactly once on every exit"**,
  one InlineData per exit (each `cleanup_count() == 0`):
  - O1 parameter dropped un-invoked;
  - O2 parameter invoked (the body frees; the drop path does not);
  - O3 conditional invoke, both branches;
  - O4 `var` overwrite, then invoke of the second;
  - O5 stored in a struct field, a union payload, a `Box` and a reserved `List`,
    each dropped;
  - O6 nested capture of a callable, dropped and invoked;
  - O7 generic template drop;
  - O8 typed failure: a fallible callee's `use held = take w;` on its failure
    edge, and a later argument failing before entry (the caller reclaims);
  - O9 controlled Panic in the callee before invocation, observed with the
    must-drop guard pattern of "Box storage reclaims once on failure panic and
    loop exits and in user values" (the guard's cleanup on the caller's panic
    edge checks the counts and exits 42);
  - O10 `break` and `continue` out of the owning scope;
  - O15 (T3) the closure body consumes its captures and then fails (a
    `func take(): i32 fails E` body) or panics: the body's disposal frees once,
    nothing after the invocation;
  - O16 a caller-local, un-invoked storage closure live across a controlled
    Panic in the caller;
  - O17 `MutView.Replace` (the old value is returned, then dropped) and a field
    overwrite;
  - O18 a pattern binding (`match` arm and tuple destructure) leaving `w`
    un-invoked;
  - O19 `h.W()` beside a storage sibling (`invoke-field-sibling`).
- **Theory "must_drop callable environments clean up exactly once"**:
  - O11 not invoked, cleaned by `use` in the callee; O12 invoked (the body
    closes the resource); O13 forwarded twice then `use`d; O14 a `use`-covered
    parameter across a controlled Panic. Each: `cleanup_count()` is exactly 1,
    and the storage capture beside the resource is freed once.
- **Default witness:** O20 `Thread.Scope` with a List-owning body, the
  default `bodyDischarge`, and a capacity so large that the oracle refuses the
  scope's backing allocation, so the body is rejected before entry: the List is
  freed exactly once.
- **Async:** O21 the five async placement shapes with a storage capture
  (field, union, List, call result, loop), each freed once on completion; and
  in the style of "Change replacement has one final caller owner on completion
  and cancellation" (`FRAME_SLOTS` 3 and 8), an unmarked callable local that
  took an `OwnedArray` across `await runtime.Yield()`, freed once on completion
  and on cancellation, plus the same with a `must_drop` local bound by `use`,
  whose cleanup counts once.
- **Cancellation inside an awaited invocation (T9):** O22 cancellation while
  suspended inside an awaited `w()` of a `suspends` Take callable: the rollback
  `MirCallableCleanup` and the frame-slot reclaim produce exactly one release.
- **Thread and Runtime:** O23 `Thread.Spawn` of a storage-owning closure,
  joined (the thread's invocation frees once), and of a resource-owning closure
  (cleanup once). O24 (a Runtime `Scope.Spawn` capacity failure returning a
  storage-owning work that the caller drops) moved to ASYNC-SCOPES-001 with
  amendment K44.

### Verifier tripwires (F#)

- `MirVerifierTests`: forged MIR in which an unmarked callable owner is left
  unreclaimed at a controlled exit (MIR042); a `must_drop` owner is dropped
  (MIR055); a static `@cleanup` action appears in an unmarked closure plan
  (MIR079); a `Holder` with a callable field left unreclaimed (MIR042 over the
  reaching set).
- A forged HIR closed thunk with an obligation-class capture typed as an
  unmarked callable is rejected by HIR verification.
- `OwnershipAgreementTests`: classification rows that agree in all three
  layers: unmarked `func take` → StorageReclaim; `must_drop` → Cleanup;
  repeatable → none; an unbounded `T` capture → storage; a MustDrop-permitted
  `T` capture → obligation.

### Projection and source-free (F#)

- `ProjectionFormatTests`: the `must_drop` flag round-trips in the
  `CallableTypeContract` record and is part of the type key (a marked and an
  unmarked parameter type are distinct).
- `ProjectionHostileTests`: a `.bki` whose flag and root bits disagree
  (`must_drop` with `MustDropRoot = false`, and the reverse) is rejected; a
  `.bki` that flips the flag changes the identity the consumer binds against.
- `ProjectionExecutionTests`: a producer exports `Drop(take w: Work)`,
  `Hold(take job: must_drop func take(): i32)` and a generic `G[T]`; the
  consumer deletes the producer source and compiles `param-drop`,
  `param-obligation` (SEM418 at the consumer's capture) and
  `must-drop-use-param` against the `.bki` only, with the same results.

### Message texts (F#)

In `tests/Buk.Tests/SemanticClosureTests.fs` (existing): one test pins
SEM418's primary text, its note at the expected type's declaration, its help
(including the type-parameter help), the nested-path wording and the "no
canonical cleanup" variant; one pins SEM419; one pins the coercion note.

## Evidence plan

1. **Corpus** as above, with `test -Filter` on the new directories, then
   `test -Affected`.
2. **Native oracles, verifier tripwires, projection and messages** as above.
3. **Ledgers and evidence claims.** Every new evidence ID needs one
   `evidenceClaims` entry in the S3 attestation, with exact TRX test names
   (corpus shard theory names as the S3 TRX reports them; F# theory names with
   their InlineData values).

   | Evidence ID | Tests |
   | --- | --- |
   | `CALLABLEENVDROP001.storage-reclaim-corpus` | the storage reclaim run cells, the async placement run cells and the boundary run cells |
   | `CALLABLEENVDROP001.must-drop-corpus` | the obligation-carrying run cells |
   | `CALLABLEENVDROP001.rejections-corpus` | the fail cells and the message-text tests |
   | `CALLABLEENVDROP001.exactly-once-exits-windows` | the storage theory (O1–O10, O15–O19), O20–O23 |
   | `CALLABLEENVDROP001.must-drop-cleanup-windows` | the must_drop theory (O11–O14) |
   | `CALLABLEENVDROP001.verifier-tripwires` | the MirVerifierTests forgeries, the HIR forgery and the OwnershipAgreementTests rows |
   | `CALLABLEENVDROP001.source-free-permission-windows` | the ProjectionFormatTests, ProjectionHostileTests and ProjectionExecutionTests cells |

   Ledger rows:
   - `status/language-capabilities.json` gains `lang.callable-environment-disposal`
     (owner `Buk.Semantics.Binding`, depends on
     `lang.mustdrop-use-static-cleanup` and `lang.ownership-modes`), with the
     seven evidence IDs and one `state:implemented` claim.
   - `lang.mustdrop-use-static-cleanup` names the slice in its notes only; its
     state does not change.
   - `status/stdlib-capabilities.json`: `std.advanced-concurrency` (Std.Thread)
     receives `CALLABLEENVDROP001.must-drop-corpus` for the
     `thread-spawn-resource`, `thread-spawn-not-started`,
     `thread-scope-child-resource` and `discharge-default` cells;
     `std.async-core` (RuntimeHost) receives it for `runtime-host-policy`
     (the Runtime Scope cells moved to ASYNC-SCOPES-001, amendment K44).
     Their states do not change.
   - `status/compiler-architecture.json` changes only if a file is added (none
     is planned). `status/compiler-primitives.json` does not change.
4. **Performance.** mir-work numeric policy within its band; bsum native size
   before and after.

## Definition of done

- Every acceptance cell passes, and every migration row is applied, in the
  completion matrix with its before and after result and a disposition
  (REPAIR or NEW for any deferral, with its owner).
- The flagship check of [Flagship use](#flagship-use) is recorded.
- The spec's status is `landed`; CE1–CE10 move to their final status, with any
  owner ruling on CE2, CE6 and CE7's AT4 amendment recorded.
- The S3 attestation carries the evidenceClaims of the evidence plan,
  including the `state:implemented` claim.
- `locks -Apply`, `grants` and the numeric policy ran after the Std edits; the
  bsum size report is in the completion matrix.
- The documents and ledgers below are updated.

## Documents and ledgers to update

- [callables](../../language/callables.md): the type-spelling table gains
  `must_drop` (for `func take` types); "Callable obligations" states sections
  0–3, the environment-lifetime invariant and the erased cleanup contract;
  one-shot invocation consumes; storage reclaim of un-invoked owners.
- [ownership](../../language/ownership.md): the callable-payload paragraphs of
  the Discharge section (CE5); MustDrop includes `must_drop` callables; storage
  reclaim of owned callables.
- [grammar](../../language/grammar.md) and [syntax](../../language/syntax.md):
  `callable_signature`, `callback_parameter`, the annotated `use`, and the
  extern function-pointer production without `must_drop`.
- [generics and interfaces](../../language/generics-interfaces.md): a
  `must_drop` callable is a cleanup-carrying argument under BF-G3; closure
  literals at type-parameter targets.
- [memory and storage](../../std/memory-storage.md): the `Box[erased ...]`
  cleanup contract is the permission.
- [native threading](../../std/native-threading.md),
  [runtime async](../../std/runtime-async.md),
  [synchronization](../../std/synchronization.md) and
  [foundation API](../../std/foundation-api.md): the section 7 signatures.
- `compiler/diagnostics.md`: the SEM418 and SEM419 rows, and SEM321 retired.
- [MIR](../../compiler/mir.md), [HIR](../../compiler/hir.md),
  [LLVM backend](../../compiler/llvm-backend.md) and
  [projection interface](../../compiler/projection-interface.md): callable
  storage owners, the shared storage-owner predicate, the tripwires, the flag,
  the root-bit rule and the cohort.
- [STD-PLATFORM-001](STD-PLATFORM-001.md) and
  [ASYNC-WAITABLES-001](ASYNC-WAITABLES-001.md): each AT4 callback item gains
  "declared `must_drop func take`; an unmarked closure widens" (the design
  commit adds this note).
- [Decision log](../../development/decision-log.md): CE1–CE10 to their final
  status; AT4 gains the CE7 amendment note.
- Ledgers per the evidence plan; this spec's status to `landed`; the roadmap
  and slices README rows.

**Owner-ratified and canonical texts that CE7 and CE2 amend,** verbatim
before and after:

1. **AT4, decision clause** (decision log, owner-ratified 2026-10-07). Before:
   "A callback the callee invokes at most once is a `func take` parameter,
   which accepts `func`, `func change` and `func take` closures." After: "A
   callback the callee invokes at most once is a `must_drop func take`
   parameter, which accepts `func`, `func change` and `func take` closures,
   resource-owning ones included."
2. **AT4, rationale.** Before: "Registering the callable follows the existing
   Take-parameter law and the existing evidence for cleaning up
   resource-owning callables, so no new policy parameter is needed." After:
   "... resource-owning callables, which the `must_drop` permission (CE2) makes
   part of the parameter's type, so no new policy parameter is needed."
3. **Foundation API, Runtime section** ("A callback invoked at most once is a
   `func take` parameter that the callee registers for ordinary cleanup at
   entry; ..."). After: "A callback invoked at most once is a
   `must_drop func take` parameter that the callee registers ...".
4. **Foundation API signatures:** `Std.Sync.Mutex.WithLock`/`Repair`,
   `RwLock.WithRead`/`WithWrite`/`Repair` and `Once.GetOrInit` (`func take action(...)`,
   `func take init()` become `must_drop func take ...`); `Std.Runtime.Mutex.WithLock`/`WithLockUntil`/`Repair`
   likewise; the Runtime designed types and parameters of section 7.
5. **Callables, "Callable obligations":** "Capture-bearing values carry their
   backing and become `MustDrop` when they own a resource obligation." After:
   "A capture-bearing value carries its backing. A closure whose environment
   owns a resource obligation can be held only by a `must_drop` callable type,
   which is MustDrop; an unmarked callable type admits only obligation-free
   environments, which are storage owners."
6. **Ownership, the callable-payload paragraphs** ("For a callable payload, its
   contract type alone cannot prove this condition ..." through "... applies
   uniformly to captured-policy owners."). After: an unmarked callable payload
   is obligation-free by its type contract, so the default is admitted by type,
   also for slots; a `must_drop` payload keeps the value-specific proof at a
   one-shot boundary and needs explicit Discharge for a slot (CE5).
7. **Foundation API, `BlockingSubmit`:** `Capacity { Work: func take(): R fails E }`
   and `Disabled { Work: ... }` become `must_drop func take(): R fails E`;
   `BlockingSubmit` is already `@must_drop`, so its MustDrop status is
   unchanged.

## Std use

- Std.Thread and Std.Runtime accept resource-owning work with a checked
  disposal (`must_drop`), and storage-owning work without leaks.
- Std.Runtime `Scope.Spawn` keeps rejecting resource-owning children
  (SEM095) until ASYNC-SCOPES-001 types its work as `ChildWork[T,E]`
  (amendment K44).
- A `Thread.Scope` body that owns storage needs no explicit `bodyDischarge`
  (CE5).

## Adoption list

- The designed AT4 lock and once callbacks
  ([STD-PLATFORM-001](STD-PLATFORM-001.md),
  [ASYNC-WAITABLES-001](ASYNC-WAITABLES-001.md)) declare `must_drop` actions
  when they land; the foundation API text is updated here.
- `CallableBox` (unimplemented) uses the permission as its cleanup contract.

## Flagship use

P3 asks for a flagship use. At design time `dogfood/bsum`, `dogfood/Rift` and
`dogfood/Weave` contain no closures at all, so there is no owning closure to
repair or to adopt. The implementer checks again on the landing base:
1. If one of the three programs has a natural one-shot callback that owns
   storage or a resource (a deferred report action, a per-file task), adopt it
   and drop any workaround.
2. Otherwise the waiver "no natural use in flagship/dogfood" stands. Record it
   in the completion matrix with what was checked. The Std concurrency
   migration (CE7) is then the first real use.

## Non-goals and follow-ups

- Stable closure storage (`CallableBox`, escaping capturing closures): BF-G12
  and SEM351 are unchanged.
- Repeatable closures that own captures (SEM227 is unchanged); `must_drop` on
  repeatable kinds waits for them (CE9).
- RS2's callable roots (CE10): [RECURSIVE-RESOURCE-001](RECURSIVE-RESOURCE-001.md).
- Closure environment placement (loop stack growth and suspension): the ERA1
  integration must-fixes A23 and A24, which are prerequisites, not part of
  this slice.
- Inferring a closure's callable type without an expected type (SEM299).

## Appendix A: probe findings (8 October 2026)

The design probes ran on the ERA1 integration head `ee40e906` (A20 included)
merged with main `f47f690f`, with the compiler built from that tree, as scratch
packages against `lib/Std.Kernel`. The review probes (A-1 to A-5) ran on the
same tree. Common prelude (`Std.Kernel`; `Std.Memory` where a List is built):

```buk
module Main;
import Std.Kernel.{Discharge};
@must_drop struct Resource
{
    Marker: i32;
    @cleanup func Close(take self) { return; }
}
type Work = func take(): i32;
type Look = func(): i32;
func Sum(take xs: List[i32]): i32 { return i32.Truncate(xs.AsSpan().Count()); }
func Peek(xs: List[i32]): i32 { return i32.Truncate(xs.AsSpan().Count()); }
func Close(take r: Resource): i32 { r.Close(); return 1; }
```

| Probe | Shape | Result today |
| --- | --- | --- |
| P1 | K39: `Drop(take w: Work)` with a closure that took `List[i32]` | exit 103 (leak) |
| P2 | `let w = [take xs] \|\| Peek(xs);` without a type | SEM299 "closure requires an expected callable type" |
| P4 | `Drop` with a closure that took a `use`-bound Resource | exit 42, but `Close` never runs (silent skip; no counter in a corpus run) |
| P5 | `let w: Work = [take xs] \|\| Sum(take xs);` | SEM321 "ownership-bearing closure environment requires immediate discharge or use" |
| P6/P7/P10 | `use w: Work = ...;` / `use w = <closure>;` | SYN078 (no annotation in `use`) / SEM299 |
| P8/P9 | callee `use held = take w;`, Resource / List closure | exit 42 (AT4 route works) |
| P11 | `let w: Look = [take xs] \|\| Peek(xs);` | SEM227 "repeatable callback cannot take its environment" |
| P12 | `Keep(take w: Work): Holder` with a `List[i32]` closure | exit 103 |
| P13/P14 | fallible callee fails before invoking `take w: Work`, or before consuming `take ys: List[i32]` | SEM174 for both (failure-edge law, unchanged) |
| P15 | 200,000 loop iterations of `Invoke(\|\| Twice(seed))` | exit 127; 40,000 iterations exit 42 (A23) |
| P16 | three `[copy k] \|\| k` closures from a loop kept in a `List[Look]` | exit 42 (each iteration has its own environment) |
| P17/P18 | returning a closure through `Keep`/`Pass` out of its frame | SEM351 (BF-G12 holds) |
| P19 | `G[Work](closure)` where `G[T](take t: T)` drops `t` | exit 103 |
| P20 | `let w = Pass(closure);` never used | exit 103 |
| P21 | `var w = Pass(a); w = Pass(b); w()` | exit 103 (the first environment leaks) |
| P22 | `take w: Work` passed to `no_panic func take(): i32` | SEM019 "argument 1 ... expected 'func take(): i32 [nopanic]', found 'func take(): i32'" |
| G1/G2 | `noalloc scoped func take()`, `scoped scoped func take()` | SYN179 |
| G3 | `extern("c") unsafe scoped func(): i32` | SYN106 |

The integration writer's K39 probes `calldrop` (a `List[Resource]` closure into
`Drop`), `calldrop-storage` (a `List[i32]` closure) and `callkeep` (a
`List[Resource]` closure stored by `Keep`) exit 103 as well.

**Prerequisite shapes (A23, A24).** Each runs under
`RuntimeHost.Run(Config(), |runtime| await Serve(runtime), in: storage)` with
`Std.Runtime`, where `Config()` is `RuntimeConfig.Create(1, 8, 8, 4096)` and
`Clobber`/`Fill` overwrite the stack after the `await`. Expected 42.

```buk
// A-1 (review s2 a1): a Copy closure in a struct field across await; today exit 0.
struct HolderL { W: Look; Id: i32; }
func Serve[C](runtime: Runtime[C], seed: i32): i32
{
    let k = seed + 1;
    let h = HolderL { W: [copy k] || Twice(k), Id: 1 };
    await runtime.Yield();
    let z = Clobber(1000, 2000, 3000);
    await runtime.Yield();
    let f = h.W;
    return f() + z - 6000;
}

// A-2 (review s2 a3): a Copy closure through a call result; today exit 0.
func PassL(take w: Look): Look { return w; }
//   let w = PassL([copy k] || Twice(k)); await ...; return w() + z - 6000;

// A-3 (review s2 a4): a storage closure through a call result; today exit 103.
//   var xs = List[i32].Create(2) catch { _ => trap, }; xs.AddReserved(1); xs.AddReserved(2);
//   let w = Pass([take xs] || Sum(take xs)); await ...; return w() + z - 6000 + 40;

// A-4 (review s2 a5): one closure per iteration kept in a List across await; today exit 62.
//   var fs = List[Look].Create(3) catch { _ => trap, };
//   while i < 3 { let k = i * 10; let c: Look = [copy k] || k; fs.AddReserved(c);
//                 await runtime.Yield(); i = i + 1; }
//   return fs.AsSpan()[0]() + fs.AsSpan()[2]() + 22;   // via locals f0, f2

// A-5 (review s1 a9): a Copy closure in a struct field across await, then a deep
// recursive Fill(300, 7); today exit 64 (baseline profile) or 127 (default).

// A-6: A-1 and A-4 with `[take xs] || Sum(take xs)` (today SEM321 under A20);
// they must give 42 once this slice admits them (a Phase B acceptance check,
// not part of the Step 0 prerequisite re-run).
```

Without the `await`, A-1 to A-4 exit 42 (review probes a3s, a4s, a5s), and a
closure bound directly to a local across an `await` is correct today (a2, a10).

## Appendix B: code sites (ERA1 integration head)

- Closure lowering: `ClosureBinding.environmentDefinition` (synthetic MoveOnly
  `Closure{N}`), `ClosureBinding.capture` (SEM227),
  `BodyBinding.bindRepeatedCallback`, `DeclarationCompletion.allocateClosureEnvironment`,
  `MirLowering` (`MirClosedThunk` with an empty plan),
  `MirTransforms.expandDefers` (plan: `MirClosureStaticCleanup`,
  `MirClosureCallableCleanup`, `MirClosureIntrinsicCleanup`,
  `MirClosureDeferredThunk`, `Reclaims`).
- Representation: three words (invoke, environment, cleanup);
  `LlvmCallables.emitClosureCleanup` emits `buk_callable_cleanup_N` or null;
  `LlvmCleanup.dischargeCallableEnvironment`.
- Placement: `LlvmCallables.emit` (`ClosureEnvironment` or an `alloca`),
  `LlvmFunctions` (frame closure stores), `MirAsync` (`transferClosureFlow`,
  `closureFlows`, `repeatableStoresRejected`), `LlvmConcurrency`
  (structured child slots, `thread_environment`).
- `use`: `BodyState.bindUse` (`CallableEnvironmentCleanupTarget`),
  `MirLowering` (`MirRegisterCleanup(MirCallableCleanup)`),
  `MirTransforms.emitCleanup` (`MirCallableDischarge`).
- Reclaim: `MirTransforms.primitiveWithWork` (`storageTypes`, `boxTypes`,
  `takeCallableTypes`, `retirements`), `addReclaims`;
  `LlvmCleanup.reclaimValueWith` (no callable case), `ownsStorage`,
  `dischargeElement`; `LayoutPlan` (`storageRoots`, `StorageTypes`,
  `DischargeTypes`).
- Classification: `OwnershipObligations.classifyType`
  (`CallableType -> CallableEnvironmentObligation`),
  `expressionIsNoopSafe`; `SemanticTypeCatalog.requestCallable`
  (`MoveOnlyRoot = Invocation = Take`, `MustDropRoot = false`).
- Coercion: `CallableContract.satisfies` and `argumentAdmits` (`SemanticModel`);
  MIR twin `MirValueVerification` `symbolicCallable`.
- SEM321: `BodyBinding.bindStatementSequence.requireDischarge`, the assignment
  rule, `storedClosureProblem` with `BoundFlow.storedComponents` and
  `BoundFlow.movedLocal` (A20).
- Discharge default: `DeclarationCompletion.ensureDefaultNoopConformance`,
  `ConformanceDeclarations.admitDefault`,
  `FunctionApplications.defaultNoopPayloadEvidence`,
  `ConformanceBinding.defaultNoopImplementation`.
- Std entry points: `ConcurrencyBinding` (`retainedStart`, `structuredCallback`,
  `structuredSpawn`, `runtimeSpawn`, `runtimeCallback`);
  `DeclarationContracts.trustedContract` (SEM306); `Ffi` trusted roles.
- Verifiers: `MirFlowVerification.verifyControlledExit` (MIR042 for
  `Box`/`List`, MIR055 for MustDrop, MIR057), `MirValueVerification` closure
  plan (MIR079).
- Projection: `CallableTypeContract` (16 fields, seven flags) is destructured at
  44 sites in 14 files: `ProjectionContracts`, `ProjectionDeclarations`,
  `ProjectionEncoding`, `ProjectionIndexVerify` (13 sites; the root-bit check),
  `ProjectionGenericVerify`, `ProjectionTypeIndex`, `ProjectionConformanceVerify`,
  `ProjectionClosure`, `ProjectionCompanions`, `ProjectionPresentation`,
  `ProjectionSourceIndex`, `ImportedTypeCatalog` (root bits from the shape),
  `SourceFreeDependencies` and `PackageCompilation`; cohort `projection-19`.
