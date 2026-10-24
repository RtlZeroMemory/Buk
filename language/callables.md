# Buk Callables and Closures

Buk has three source callable kinds: `func`, `func change`, and `func take`.

```buk
func(i32): bool
func change(i32): bool fails ParseError
func take() suspends
type ChildWork[T,E] = scoped func take(): T fails E suspends;
```

A required `func` accepts only `func`; a required `func change` accepts `func` or
`func change`; a required `func take` accepts all three. Invocation of a `func take`
consumes the callable. Failure, effects, allocation, backing, execution, and
crossing are part of the callable contract and cannot be hidden by erasure.
Parameter disposition is independent and remains outside the callable type.
The unambiguous grouped form `take handler: (func take(Event): Result)` takes a
one-shot callable without conflating outer Take with invocation kind.

The first-class type spelling preserves its scope contract through aliases,
locals, generic arguments, fields and results:

| Spelling | Contract |
| --- | --- |
| `func(...)` | Unmarked first-class callable; neither `scoped` nor `escaping` is implied. Ordinary backing, ownership and storage checks still apply. |
| `scoped func(...)` | Nonescaping callable. Aliasing it does not permit durable storage or an ordinary function result containing it. |
| `escaping func(...)` | Explicit escaping requirement. A capturing closure needs independently supported stable storage; the current direct path rejects capturing closure conversion to this contract. |
| `must_drop func take(...)` | Obligation permission: the environment may own cleanup obligations, so the callable is MustDrop and every holder disposes of it explicitly. Only `func take` admits it, after the scope prefix: `scoped must_drop noalloc func take(): i32`. See [callable obligations](#callable-obligations). |

Declaration-shaped parameters such as `func change action(): i32` are scoped
by default and deliberately couple outer Change with Change invocation. The
expanded spelling is `change (scoped func change(): i32) action`. By contrast,
`change action: Action` names the outer mode independently of the alias's
invocation contract. Payload modes inside the signature are independent again.
An existing mutable callable requires `Run(change action)` for an outer Change
slot; omission, `take action`, and an immutable binding reject. A fresh lambda
gets its modes from the expected contract: `Run(|| Update(change state))`.
Invocation remains `action()`. A stored borrowed capture keeps its place loan
live through subsequent uses; passing its source with Change cannot bypass it.
Because the callee may store any value of the parameter's contract into an
outer Change slot, that slot is invariant like any mutable place: an existing
callable passed with `change` coerces only when its contract and the
parameter's admit each other in both directions (scope excepted, which the
borrow checker tracks), so a `noalloc no_panic` callable cannot be lent to a
plain `func change action()` parameter (SEM019).

Named functions coerce to matching no-capture callables. Normal closure syntax is
inference-first:

```buk
|value| value + 1
|item| Check(config, item)
|item| Update(change state, item)
|| Consume(take owner)
```

The closure body and expected callable contract determine the principal capture
and parameter authority whenever there is one unique valid result. Closure
scaffolding does not repeat authority already visible at the actual use site.

The semantic capture order is deliberately small:

```text
Look < Change < Take
```

A read-only free variable infers Look. A free variable used through explicit
`change` infers Change. A one-shot closure whose body visibly consumes a free
variable with `take` may infer Take. Nested closures propagate their capture
demand outward. Invocation kind is inferred/checked independently from capture
mode.

This is only source simplification. Bound/HIR/MIR closed thunks retain the exact
normalized capture set, PassingModes, backing, cleanup, crossing and ownership
facts. The ordinary borrow/concurrency solver sees no shorthand.

Designed closure-spelling fragment, with `values` a MutableSpan. Application
helpers, fallible Scope/Spawn handling and outcome disposition are omitted here;
this fragment is not a complete executable concurrency example:

```buk
import Std.Thread.{Scope};

let (left, right) = values.SplitAtMut(mid);

let outcome = Scope(
    capacity: 2,
    |scope|
    {
        scope.Spawn(|| Sort(change left));
        scope.Spawn(|| Sort(change right));
    },
    in: arena,
);
```

Binding normalizes this to a Change `scope` parameter, Change captures of
`left`/`right`, and the ordinary scope/crossing/disjointness facts. `change`
remains visible at the two real mutation-authority call sites; it is not repeated
in capture lists or on a contextually determined closure parameter.

## Principal closure parameter authority

Closure parameters are target-typed. When a parameter modifier is omitted, it
uses the one parameter authority required by the expected callable contract.
Thus a callback expected as `func take(change scope: ThreadScope[E]) fails E` may be
written `|scope| { ... }`; the normalized closure parameter remains Change.

An explicitly written `change` or `take` parameter modifier remains a deliberate
constraint. If it conflicts with the expected callable contract, binding rejects
rather than silently changing it.

No global search or overload ranking is introduced. A closure without enough
context to obtain one principal callable contract diagnoses instead of guessing.

## Principal capture inference

When no capture list is written, binding discovers free variables after binding
the body and computes one demand per free variable:

- ordinary observation / Look passing -> Look;
- explicit mutation / Change passing -> Change;
- explicit ownership-consuming `take` use -> Take when the closure context is
  one-shot and otherwise permits it.

Demand joins are deterministic: Take dominates Change, Change dominates Look.
Repeated and nested use does not require repeated source annotation.

The inferred capture is validated exactly like an explicitly spelled capture:
availability, mutability, callable invocation kind, backing, borrow legality,
crossing, retirement, cleanup/disarm, and source-free specialization all remain
normal semantic checks.

Inference never escalates authority merely to make a program type-check. In
particular, an escaping, durable, retained or concurrent destination may not
silently cause:

```text
Look   -> Take
Look   -> Copy
Look   -> Clone
Look   -> Retain
Look   -> Shared
Change -> Take
```

If an inferred Look/Change capture cannot legally escape/cross, the program
rejects and the programmer expresses the real ownership/snapshot decision.
There is no hidden Clone, Retain, Shared creation, allocation, boxing or erasure.

Capture backing follows the actual environment lifetime. A closure formed in a
Scope child body cannot export a view of that body's frame merely because the
parent later joins the child: the child body frame has already ended (SEM351).
An allocator argument or a moved descriptor does not detach a captured view
from its backing. Explicit stable environment materialization is the designed
escape facility; it is not currently implemented for these escaping closures.

A Look capture of a directly held write token preserves the token's authority.
A token reached through a shared holder is downgraded to observation under OD2b.
BA10 pattern bindings preserve the borrowed place and its holder authority;
matching does not transfer ownership of a borrowed non-Copy payload.

Inferred Take is allowed only when the closure body itself contains visible
consuming intent. For example:

```buk
Spawn(
    || Run(take state),
    in: threadStorage,
);
```

still visibly communicates the ownership transfer at the meaningful use site.
A read-only `|| Inspect(state)` never silently becomes an owning closure merely
because the destination escapes.

## Explicit capture lists are the power road

Explicit capture lists remain for deliberate semantic choices:

```buk
[value] |item| Read(value, item)
[change state] |item| Update(change state, item)
[take owner] || Store(take owner)
[copy threshold] |item| item.Score >= threshold
[] || 42
```

They pin the exact capture set and authority. `[copy value]` is a contextual
capture modifier for proven-Copy values and requests snapshot semantics at
closure construction; it is never inferred where snapshot-vs-borrow is
observable. `[]` explicitly forbids free captures and remains distinct from
`|| ...`, which requests principal capture inference.

An explicit list is justified to audit/pin captures, deliberately transfer
ownership before an inner consuming use, request Copy snapshot semantics, or
state a durable ownership choice the compiler must not invent. First-party
Normal Buk omits the list when every capture has one principal solution and no
deliberate capture pin is intended.

A capture-bearing value carries its backing. A closure whose environment owns a
resource obligation can be held only by a `must_drop` callable type, which is
MustDrop; an unmarked callable type admits only obligation-free environments,
which are storage owners ([callable obligations](#callable-obligations)).
Erasure is admitted only when every obligation-bearing capture has one canonical
Direct/noalloc/no-panic/no-trap cleanup. The compiler
stores that concrete, statically verified environment-cleanup thunk beside the
erased callable; Box.Release invokes it before releasing backing. Projection and
explain record the cleanup contract; it is never guessed from the erased type.

Callable parameters are scoped and nonescaping unless the contract says
`escaping`. `CallableBox.Erase(take callable, in: storage)` is one target-typed
operation. Its expected `Box[erased ...]` type fixes invocation kind, execution,
failure, arguments/results, and the environment cleanup contract, which is the
obligation permission: `Box[erased func take(...)]` holds obligation-free
environments and `Box[erased must_drop func take(...)]` is MustDrop; insufficient
context diagnoses instead of overload-ranking. A one-shot callable never becomes
repeatable. Erasure fixes execution as Direct or Suspending; unresolved Selectable
erasure is rejected.

Expected callable information flows through transparent aliases, return
expressions and ordinary uniquely solved generic substitution into fresh
closures. A typed intermediate local is not required solely to relay an already
known contract. The expected result selects signature/representation; concrete
capture facts and the selected policy prove environment cleanup. Owning captured
data does not imply one-shot invocation when the body only observes it, and
allocating an environment does not detach borrowed captures from their backing.
[Expression-local inference](inference.md) completes this flow with evidence from
any mapped call argument and ready callback results, including expression and
block callbacks. It preserves source-order capture/argument validation and the
existing native callback-error rule. The admitted Thread and RuntimeHost direct-contract paths reuse this same
mechanism and selected Discharge policy. Explicit or inferred generic Spawn
arguments obey the same result/failure equations.

The specified CallableBox factory uses Discharge[F] on allocation rejection and
therefore can honestly fail with AllocError. A separate retaining API that
promises ownership return must return the intact uncommitted owner. Never change
one policy into the other for shorter error syntax. Successful handoff disarms
caller cleanup. Environment cleanup, backing reclamation and policy validity
after mutable-slot replacement remain distinct checks.

Explanations present invocation authority, capture ownership/backing, storage,
failure, execution, dispatch and cleanup from existing semantic facts. Admitted
context completion and later owned/advanced erasure delivery are scheduled in
[the composition plan](../roadmap/abstraction-composition-plan.md); these final
contracts are not a claim that CallableBox is implemented.

```buk
let callback: Box[erased func take(event: Event): Result suspends always] =
    CallableBox.Erase(take handler, in: storage);
```

The designed retained one-shot foreign callback facility (not implemented)
materializes its concrete target,
environment fields, and static cleanup plan into explicitly selected stable
storage before the retaining call returns. The public callable parameter remains
nonescaping; retention is an authenticated operation performed by the callee.
The materialized environment never points at the caller's temporary closure
object, and allocation failure returns the uncommitted callable owner when the
retaining API promises ownership return.

Foreign function pointers are explicit and capture-free:

```buk
let callback: extern("c") unsafe func(
    context: Ptr[C.Void],
    value: C.Int,
): C.Int = NativeCallback;
```

An ABI pointer never acquires closure capture, typed-failure, allocation, or
unwind behavior implicitly.

## Quoted closures and providers

`quote |user| user.Age >= minimumAge` is an ordinary callable value whose
verified per-site type also conforms to `Quoted[Sig]`. The interface exposes
invocation and associated compile-time `Code`. Only quotation admission may
mint it. The type depends on lexical site and generic substitution, not capture
values; two bodies of the same signature remain distinct.

One uniquely resolved expected `Quoted[Sig]` supplies principal closure context;
unknown or conflicting context requires an annotation, not conformance search.
Capture modes, moves, storage, cleanup and backing remain ordinary closure laws.
Look observes the referent when read; explicit Copy takes a snapshot. Taking the
environment cannot extend a referent's lifetime. An escaping provider query must
prove those relations.

Providers inspect approved Code operations and translate exact width, overflow,
nullability, text, short-circuit and failure semantics, or reject. The Code and
its explicit inspection authority survive projection without exposing arbitrary
imported function bodies. See [quoted closures](metaprogramming.md#quoted-closures)
and [examples](meta-examples.md#h-quoted-closures).

## Callable obligations

An unsafe caller obligation is part of callable identity and survives indirect
and generic use. Raw ABI pointers are capture-free `extern("c") unsafe func`.
Treaty-proved synchronous non-retained callbacks adapt scoped closures through
monomorphized noalloc trampolines. Retained closures name stable storage and a
MustDrop Registration; any-thread captures use normal crossing facts.
Callback treaties also state once/many, reentrancy, and serialized/concurrent
invocation. Concurrent callbacks cannot use mutable unsynchronized captures and
must satisfy their Share/Sync contract.

`nonblocking`, `no_panic`, and `no_trap` are callable ceilings used by
synchronization and ownership-discharge boundaries. `no_panic` excludes the
controlled safe-language exit; `no_trap` excludes abrupt fatal termination.
They participate in satisfaction, inference, projection, and diagnostics;
ordinary Direct alone implies none of them.

The detailed implementation/acceptance freeze for this inference is
[`roadmap/principal-closure-authority-inference-freeze.md`](../roadmap/principal-closure-authority-inference-freeze.md).

### The obligation permission (`must_drop`)

A `func take` callable type has one obligation component, spelled with the
prefix `must_drop` after the scope prefix
([CALLABLE-ENV-DROP-001](../roadmap/slices/CALLABLE-ENV-DROP-001.md), decisions
CE2–CE9):

```buk
type Work = func take(): i32;                    // obligation-free environments only
type Job  = must_drop func take(): i32;          // may carry cleanup obligations
func Run(must_drop func take job(): i32): i32 { return job(); }  // declaration-shaped
func Hold(take job: scoped must_drop func take(): i32) { use held = take job; }
```

- **Environment lifetime.** The memory of a closure environment outlives every
  holder of a callable value that refers to it, on every path, including
  suspension, resumption, cancellation and loop iteration. BF-G12 owns it in
  synchronous code (SEM351 rejects every return, failure or store that outlives
  the creating frame), the async frame placement in suspending code (an
  environment that may be live across a suspension is a frame field, or the
  shape is rejected), and the loop placement across iterations. Storage reclaim
  (below) reads an environment at its holder's death and relies on this
  invariant; it never frees the environment's own memory.
- **Environment classes.** Only Take captures matter, and each is classified by
  its captured **type**. Copy, view, span, pointer and `Allocator` captures,
  borrow-only callables and a MoveOnly value that owns no storage and carries no
  obligation are class none. Storage owners whose members carry no obligation
  (`List[i32]`, `Box[Point]`, `String`), unmarked callables and an unbounded
  type parameter are class storage. A MustDrop root, an exact `@cleanup` type,
  an obligation carrier (`List[Resource]` with its captured Discharge policy),
  `Shared`/`Weak`, a `must_drop` callable, a MustDrop-permitted type parameter
  and any aggregate containing one are class obligation; a missing definition or
  an exhausted classification walk fails closed as obligation.
- **Storage reclaim (CE1).** An owned unmarked `func take` value holds an
  obligation-free environment and is a storage owner. A Take invocation
  consumes the environment: the body receives the captures as owned parameters
  and disposes of them, and nothing is reclaimed afterwards on any edge. Every
  other end of ownership reclaims the environment exactly once through the
  callable descriptor's cleanup word: the end of a parameter, local or pattern
  binding that still owns it, the old value of a reassigned `var`, field or
  `MutView.Set`/`Replace` slot, a temporary discarded with `_ =` or bound and
  never used (a bare statement discard is SEM149, as for every storage owner),
  the reclaim of an aggregate, union case, tuple, fixed array, `Box`, `List`,
  `OwnedArray` or `SmallList` holding it, a template's drop of a `T` that an
  instance makes a callable, and every controlled exit (`return`, typed
  failure, `break`/`continue`, controlled Panic, cancellation of a suspended
  frame).
  Before call entry the caller owns an argument, after entry the callee does,
  so a later argument that fails makes the caller reclaim the closure. The word
  runs only verified storage reclaim (no user code; MIR079 enforces it by type),
  is Direct, infallible, noalloc, no_panic and no_trap, and is null for a
  borrow-only or capture-free environment. The reclaim is an indirect call
  because a callable type is visibly dynamic (one type, many bodies), as the
  erased cleanup above already is. `use` of an unmarked callable stays admitted
  and registers the same word. A fallible function still owes each un-invoked
  callable Take parameter a failure disposition (SEM174), as for a `List`.
- **Admission.** Where a closure literal (or an adopted known body) is converted
  to a callable type, an environment with an obligation-class capture needs a
  `must_drop` type: converting it to an unmarked type is SEM418 at the first
  such capture (the capture-list entry, or an inferred capture's first
  consuming `take`). Every obligation-class capture needs one canonical cleanup
  (an exact `@cleanup` the binding package can see, a captured Discharge policy,
  or a nested `must_drop` callable's own environment cleanup); without one no
  callable type can hold it (SEM418's "no canonical cleanup" variant). The
  check is by type, so a template is checked once and an instance never adds a
  diagnostic.
- **Coercion.** An unmarked value widens into a `must_drop` requirement with an
  otherwise compatible contract. A `must_drop` value never narrows to an
  unmarked type (SEM019 for an argument, SEM025 for an assignment, each with a
  note naming the permission). An outer `change` slot stays invariant, and an
  adopted `var` keeps its exact contract, so their permission cannot change
  either way. The permission is part of callable identity, of interface and
  conformance signature equality, of generic substitution and of the projected
  callable type.
- **MustDrop.** A `must_drop` callable is a MustDrop root and MoveOnly. Its
  holders follow the ordinary law: a `let` of it is SEM166 (bind it with `use`,
  which may carry a type annotation: `use job: Job = [take file] || Flush(take file);`),
  an undisposed parameter is SEM170, a live owner across a Panic edge without a
  covering registration is SEM170, overwriting a live one is SEM149 (locals) or
  SEM203 (fields), and a fallible callee needs a failure disposition (SEM174).
  It is disposed of by invocation, by `use`, or by transfer. Its exact cleanup
  is its verified environment cleanup, which `use` runs. A struct, union, tuple
  or array with a `must_drop` member is MustDrop transitively.
- **Generics.** A `must_drop` callable is a cleanup-carrying argument under
  BF-G3: an unbounded type parameter rejects it (SEM095), and
  `requires T: MustDrop` admits it. A closure literal at a type-parameter target
  has no expected callable type and stays SEM299; an explicit type argument
  (`Hold[Job](...)`) gives it one.
- **Kinds.** `must_drop` applies only to `func take`: on `func` or
  `func change`, which cannot take captures, it is SEM419. The `extern("c")`
  function-pointer grammar does not admit it (SYN106). A misordered or repeated
  prefix is SYN179. `must_drop` is a contextual keyword and stays an ordinary
  identifier elsewhere.

Std callbacks the callee invokes at most once are declared `must_drop func take`
(CE7), so a resource-owning closure passes into them and an unmarked closure
widens. Code that receives work Std hands back, or provides a body Discharge,
spells `must_drop`.

## Borrowed callable results

A callable type's identity carries the same normalized boundary facts as a
function: its relations, including result relations over named inputs and
nested result paths, and its access summary. Empty relations mean that no
result contract was supplied or inferred; they are never an independence
proof.

Two rules meet at a call through a callable value or an erased interface slot,
and they stay separate. The indirect-call passing rule lends every Look
argument whose own storage can back a view by reference, whatever the
contract says, so one callable type admits every target and coercion between
callable types never changes the ABI. The result-borrow contract alone says
what the result borrows; the passing rule never stands in for it.

Erased interface slots admit Look receiver dispatch only. A slot whose
exclusive-result contract needs Change authority cannot be erased: its
declaration or erasure is rejected with a user diagnostic. Shared result
facts cannot stand in for the missing exclusive authority.

Callable signatures may publish the existing finite relation presentations for
named input and nested result paths. Store normalized relation and relevant
AccessSummary truth in callable identity; parameter names are presentation,
with canonical slots used for equality/substitution. Preserve these facts through
aliases, expected types, closure conversion, generic specialization, projection,
erasure, HIR/MIR verification and source-free import.

Body plus expected context may infer one principal complete contract. A
callable type without stated result facts is read by the one default reading
for bodyless boundaries (decision EL1, owned by
[borrowing](borrowing.md#boundary-relation-algebra)), applied to each borrowed
result path, nested result paths included. The sources are the environment by
invocation mode (shared for a Look invocation, exclusive for a Change
invocation, none for a `take` invocation, which destroys it) and every
parameter that can lend. A writable path with exactly one exclusive-capable
source (a `change` parameter, a directly held write token passed by Look, or a
Change invocation's environment) is exclusive from it. A read-only path is
shared from every source, `change` sources included (EL1a). Refinement checks
include backing, invalidation, retention and exclusive authority, not only
input-name subsets.

A result that is backed by the environment resolves, where the closure was
created, to what the environment holds (decision CENV1). That is the union of
its captures' backing. A borrowed (Look or Change) capture contributes its
place, and a view of that place's own storage borrows the storage itself, so
it cannot outlive the captured owner. A by-value span or view contributes what
it views. Any other by-value capture (a copied scalar, array or aggregate)
keeps the callable value as the backing, so such a result cannot outlive the
callable. So the result of `let f: func(): Span[i32] = || Id(s); l.AddReserved(f())`
is backed by what `s` views when the call is made in the body that created
the closure. The creating literal is known only for the literal itself and
for an immutable (`let`) local whose single initializer reaches it.

These are named limits, each fail-closed: the result keeps the callable value
as its backing. That covers a `var` callable, a callable read from a field, a
callable passed by `change`, and a callable captured by another closure. It
also covers a result returned from the creating function. When a callable is
passed to a helper that retains its result (`backed_by(l, f)`, stated or
inferred), the caller keeps what invoking it returns: the captures of its known
creation, each under its capture mode. A callable whose creation is not known
keeps its own loans, its frame environment included.

A stored call result keeps what its result relations lend (decision CENV2). A
relation whose source path reaches a span or view inside an owner (`FieldOf(v)`
returning `v.S`) lends that leaf's referent, not the owner's storage. A
relation that names the owner itself lends its storage. Contracts name no
element path, so a result read from an element (`FirstOf(x)` returning `x[0]`
of an array of spans) is read as a view of the array's storage and cannot be
stored where the array dies first (named fail-closed limit).

A closure body that stores through a captured write token, or through a token a
captured aggregate holds, stores at each invocation as if inlined: the token's
referent keeps each by-reference capture's storage. A view of an owner captured
by value (`copy c`) points into the closure's environment, so storing it through
a captured token is refused. A copied span or view stores what it views.

A caller applies a stated result contract exactly: an exclusive borrow stays
exclusive, and every backing source, including the environment and each nested
result path, stays a dependency of the result.

A caller never reads missing facts as independence. A write token reached
through a Look containing value is a shared downgrade and only ever a shared
source. A path without a reading
(two or more exclusive-capable sources for a writable path, or no source that
could back it) is rejected at the call through a callable value whose origin is
unknown, such as a callable parameter, and at a coercion of such a value to a
callable type with stated facts (SEM357). The diagnostic lists the fixing
annotations as hints and applies none. A callable local, immutable or
mutable, initialized from a known body (a named function or a closure literal)
is adopted: calling it needs no stated facts, and the call loans every
exclusive-capable source of a path without a reading, which is sound but
conservative. A mutable adopted local takes only a value of its own contract: a
reassignment of a value of another contract is a type mismatch, not a coercion
(decision RE6). A Change-invocation closure literal, which must be held in a
`var`, is therefore adopted too.

A shared relation never describes a result path that can write: callers of a
shared contract keep reading its sources. A callable type that states one
admits no value by coercion, and an interface slot that states one is rejected
(SEM355) (decision RE5). The one exception is the shared half of a
mixed-authority pair: a shared and an exclusive borrow of the same exact place,
with non-overlapping sources (decision FN3 stage 2, class B). Refinement then
matches the pair kind for kind.

A callable type's identity is its completed reading (decision RE3, amended, and
[CALLABLE-IDENTITY-EL1-001](../roadmap/slices/CALLABLE-IDENTITY-EL1-001.md)): an
unannotated callable type and its equivalent explicit spelling are one type, in
the compiler and in `.bki`, also inside an invariant position such as
`List[func(A): Span[u8]]`, and a generic contract substituted with concrete types
is the concrete spelling's type. A narrower spelling (for example one that omits
the environment of a Look callable) is a distinct type; coercion and refinement
compare completed readings, so values still coerce between compatible spellings
outside invariant positions. A contract whose reading is missing keeps its
spelling-based identity, and a call through it needs stated facts (SEM357).

A borrowed result from a callable environment must be backed by the surviving
environment and its invocation loan. A func take invocation cannot return a view
into an environment that it destroys; SharedFrom(self) is not an escape waiver.
Captures never silently acquire Take/Copy/Clone/Retain/Shared to make a result
escape. Public explanation identifies the actual source and invalidator.

Passing a directly held write token by Look to a callable lends exclusive
referent authority. A token obtained through Look access to a containing value
remains a shared downgrade through callable capture or forwarding.

## Named input spelling

Named callable inputs use `item: T`; anonymous `func(T): U` inputs stay
type-only. Declaration-shaped `func key(item: T): U` is the normal
callback parameter. Expanded callable-valued parameters put their name before
the grouped type and preserve their actual scope and invocation contract.

Explicit typed closures `|item: T| ...` constrain the same principal inference
and may not change capture authority. Ordinary `|item| ...` remains inferred.
S13's result-relation completion builds on these names and their canonical
parameter slots; the declaration rewrite does not itself implement relations.
