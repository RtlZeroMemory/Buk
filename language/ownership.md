# Buk Ownership and Resources

This document owns Look, Change, Take, Copy-aware transfer, MoveOnly, MustDrop,
StorageReclaim, use, cleanup, consuming finalization, defer, Discharge, and
resource obligations.

Look reads and creates a shared loan for non-Copy values. Change grants an
exclusive mutable loan without transfer. Take gives ownership to the callee.
For a directly held `MutView[T]` or `MutableSpan[T]` write token, Look instead
lends exclusive authority over its referent. The callee can write the referent
but cannot replace or consume the caller's token. A token reached through Look
access to a containing value is shared and cannot be upgraded by forwarding.

    func Observe(value: T) {}
    func Update(change value: T) {}
    func Consume(take value: T) {}

    Update(change value);
    Consume(take value);

A Look receiver or parameter that the callee's relations name as a borrow or
backing source is lent by reference when its own storage can back a view (an
aggregate with fields, cases or elements); a view, span or other handle is
passed as a copy, which lends the same storage. A view the callee derives from
a lent argument borrows the caller's place, and that loan lasts as long as the
view, for a Copy value as well: its Look is then a loan, not a copy. The loan
begins where the argument is evaluated, so no hidden copy of the borrowed
owner ever backs a returned borrow. Any other argument of the same call,
before or after it, that changes, moves or invalidates an overlapping part of
the lent place conflicts with that loan, and the call is rejected. Other
arguments that only read the lent place, or do not touch it, are unaffected.
A call whose only access to a place is one Change argument, and whose result
borrows that argument, is one exclusive access, not a conflict. A Look
argument that is not lent (the callee's relations do not name it), or that is
a handle, keeps ordinary Copy sequencing: its value is read before later
arguments are evaluated.

A call through a callable value or an erased interface lends every Look
argument whose own storage can back a view by reference. That is the
indirect-call passing rule only; what the result borrows comes from the
callable's result contract, never from how its arguments are passed. A result
contract keeps exclusive authority and every relevant backing source. When a
callable's contract states no ownership or borrow fact about its result, the
caller reads a result that can carry a borrow as depending on the callable's
environment, with the authority of the invocation (shared for a Look
invocation, exclusive for a Change invocation, none for a `take` invocation,
which destroys the environment), and on every Look or Change argument that
can be a borrow source, each with the authority of its mode;
where that reading is not sound for the result's shape, the call is rejected
until the contract states its facts ([callables](callables.md#borrowed-callable-results)).
A string literal or function address has static backing, so a result borrowing
it outlives the call. A computed Copy argument lent by reference is held in a
caller-owned place for as long as a result view uses it, including across a
suspension. A computed non-Copy argument may lend within its call statement;
to keep its view longer, bind the argument to a local first.

A bare proven-Copy value can satisfy Take and remain live. A named non-Copy or
unproven generic requires `take` and retires. Explicit `take` always retires,
including Copy. Temporaries enter Take directly. Consuming receivers use
`take self` and require no call-site marker. Storing a named value in a struct
field, tuple element, case payload or fixed-array element copies a Copy value
and moves any other value, retiring the binding; a MustDrop value still needs
`take`, and a Look parameter's ownership is never transferred. A move on a
path that leaves the function from inside a loop (return, failure, panic, a
`Never` call) does not retire the binding for the loop's next iteration; a move
on a path that breaks out of the loop is still counted against the loop,
conservatively. A `while` body that always leaves the function never reaches
its backedge, so the loop exits only where its condition first fails and a
binding the body moved is still available after the loop.

A non-Copy field leaves an owned local or Take parameter by itself (a partial
move, PARTIAL-MOVE-RECLAIM-001): `let next = node.Next;` or a pattern that takes
out of it, `node.Next is .Some(take b)`, nested to any depth (`o.B.C`). When
another field of the owner owns something, the owner is *split* on that path:
each remaining field lives on as its own owned local, still read, changed,
borrowed or moved as `node.Data`, and reclaimed exactly once on every exit;
the owner itself is gone, so a whole use of it (a read, `take`, `change`, a
borrow, a return or a second move of the same field) is SEM422. Where an `is`
pattern does not match, nothing moved and the owner stays whole; a split on one
path and a whole use after the join is SEM422 as well. Only a plain struct or
tuple declared in this package splits; an imported type, a type with an
`@cleanup` routine or a MustDrop obligation, a sealed type, a Look or Change
place, and an owner armed by `use` or required by a pending `defer` keep their
whole-owner rules (SEM124, SEM207, SEM155). An owner declared outside a loop
splits inside it only when the body gives it a whole value again before the
backedge (SEM123 otherwise). A whole assignment `o = ...` ends the split: `o.F`
names the new owner, while each remaining field's local keeps its old value
until its scope ends, so a borrow of it taken before (a closure, a span) still
reads the old value. A loop that gives a whole value to an owner split before
the loop cannot read a remaining field before that assignment (SEM123): from the
second iteration on the owner is whole. When every other field is Copy, the
field leaves with its retired single-field owner as before.

A `List[T]` whose payload is in MustDrop scope (`requires T: MustDrop`) is the
same owned MustDrop value as its concrete twin wherever source moves or
registers it: returning, storing or transferring it needs the visible `take`
(SEM120), and `use x = take a;` is judged as for any MustDrop value. Its
cleanup depends on the instantiation, so like `use` of a bare open `T` it has
no exact @cleanup to register (SEM165); such a list is disposed of by a
transfer. The policy-discharged reading of decision BF-G3 (ruling A) covers
only the compiler's own reclaim of a body-local list root (decision
CLOSEOUT-C6-LIST1).

A fallible Take owner's disposition (the rule for every fallible operation
accepting a Take owner, below) may be carried by a value that holds it
(decision CLOSEOUT-C6-CARRIER1, BB1). The value of an infallible call that
takes the owner and may hand it back (`Wrap(take incoming)`,
`Holder.Create(take incoming)`, a generic `Keep`), directly or through another
such call, and an aggregate literal holding the owner as a field carry it to
the site that value reaches: a consuming call (Committed), a propagated
failure payload (Returned), a `use` registration (Discharged) or a success
return. An immutable local initialized from the owner or from such a value,
with no failure point in its initializer, is the owner's one holder: the
recognised site that consumes that local before every later failure edge is
the owner's disposition. The local alone is still no disposition: a failure
edge while it is live, including one after a branch that consumed it on one
path only, publishes nothing (SEM174). The published disposition set for a
Take parameter holds only the dispositions a failure edge of the body follows
on their path: a disposition on a path that returns before any failure edge
is not part of the fact, and a body with no failure edge at all publishes
where the owner ends. A store of the owner into a place
reached through a parameter keeps it in the caller's storage, as a
parameter-reached container insertion does.
Beside a `change` argument or write authority reachable from any argument (the
owner's own included), the callee's Take retention summary decides (decision
CLOSEOUT-C6-RETENTION1, tightening CLOSEOUT-C6-HANDBACK1). For each non-Copy
Take parameter it states whether the callee may hand the value back in its
result and which argument positions' storage may receive it. A failure
payload is no hand-back: where the owner is at a callee's own failure edge is
that callee's failure disposition, read through the call. A callee that retains the owner nowhere is its
disposition, or a carrier when it may hand it back; one that retains it only
in storage reached through the caller's parameters commits it there
(Committed). One that may both hand it back and retain it, or that retains it
in a caller-local argument, is no disposition (SEM174). An argument's storage
is the storage its write authority reaches: a view or token held in a caller
local reaches the storage it was derived from, so one derived from a parameter
through immutable locals reaches the caller's storage, while a view of
caller-local storage, a view whose source the derivation cannot follow, and a
`change` place in a caller local stay caller-local, failing closed. The
compiler derives the summary from the body; MIR re-derives it and refuses a
summary that does not cover the body (MIR057), and a generic capsule's
published summary as an invalid imported fact (BKI253). A well-formed summary
of a source-free function without a capsule is trusted as its producer's
claim, like BackedBy facts. Compiler and concurrency primitives publish none,
so their callers keep the type-based rule: the value may come back when the
result can hold storage, and every write-capable argument may keep it.

A value of an unproven generic type `T` in Look storage (a Look parameter, a
field reached through Look `self` or another Look place, or a local bound to
one) is borrowed exactly like a concrete non-Copy value: copying or moving it
out is SEM207 at the use. `requires T: Copy` makes `T` proven-Copy in the body,
and a generic that returns or stores one of its inputs either declares that
bound or takes the input with `take` (decision GC4). A Change place lends the
caller's value: a value that is not proven Copy may be moved out of it only when
the place is restored before every exit, and an exit that leaves it moved out
(a return, a failure edge, the closing brace, an operation that may panic, or a
suspension, where a cancellation exits) is SEM207 at that exit. The place is
restored by an assignment. A storage owner's restore moves a named operand
without a marker, as for any non-Copy value; a MustDrop place is restored with
`h = take next;`, since a MustDrop value keeps its visible `take` in every store,
and its assignment is admitted only while the place is moved out, so no
obligation is overwritten. BORROW-DIAGNOSTICS-001 implements this source check for
an expression closure's synthesized return in this PR, while preserving the
independent HIR restoration invariant. A Take capture of a non-Copy Look
parameter likewise reports SEM207 at the capture.

MustDrop is a transitive semantic obligation, not destruction or memory
reclamation. A value must be transferred, returned, stored in another
obligation carrier, explicitly consumed, or bound with use. Plain scope exit
performs no semantic resource finalization; compiler-owned `StorageReclaim`
automatically reclaims a final storage owner's backing according to its captured
policy.

`StorageReclaim` is compiler-defined and not user implementable. It is Direct,
infallible, noalloc, panic-free, and trap-free; it may specialize to a no-op for
grouped Arena backing and never recursively discharges semantic obligations in
elements. String/List/map/OwnedBytes/Path/Box/builder backing therefore does not
make the nominal value MustDrop merely because System or fixed storage is
individually reclaimable. An owned unmarked `func take` callable is a storage
owner too: its obligation-free environment is reclaimed exactly once through the
callable descriptor's cleanup word wherever its holder dies without invoking it,
on every exit (CE1, [callables](callables.md#the-obligation-permission-must_drop)).
A `must_drop` callable is a MustDrop root instead, disposed of by invocation,
`use` or transfer.

A use-eligible type has one @cleanup role:

    @cleanup
    func Close(take self)
    {
        ...
    }

Cleanup is consuming, infallible, Direct, noalloc, panic-free, trap-free,
statically known, abandonment-safe, and may perform ordinary release effects.

    use file = File.OpenWrite(path);
    file.WriteAll(bytes);
    file.Finish();

Use arms only after acquisition succeeds. Take, return, storage, or a
take-self call disarms on that CFG path. Argument evaluation happens first.
After successful call entry the callee owns the resource on success, typed
failure, cancellation, and Panic. Before entry, every controlled exit leaves
ownership with the caller. Trap offers no resumption or ownership-return path.
A retryable finalizer returns ownership explicitly.

A callee receiving a MustDrop Take parameter may transfer it directly into a
new cleanup registration with `use retained = take incoming;`. The transfer
retires the parameter and the new binding owns the same value; it does not
clone, reconstruct, or pass through an identity function.

A MustDrop owner that no `use` or `defer` registration covers (a Take parameter
or a pattern-bound payload) must not be live across a Panic edge: an explicit
`panic`, or any operation whose effect facts do not prove it panic-free, such as
a call, a callable or interface invocation, or a checked operator. Nothing runs
for such an owner on Panic, so the program is rejected at that operation;
consuming the owner first or registering it with `use retained = take owner;`
admits it.

A suspension point is a cancellation exit by the same rule (decision
EI-CANCEL-MUSTDROP): cancellation is structured diverging control (see
[async execution](async-execution.md)), and only registrations run on it. Such
an owner must not be live at an `await` (an awaited call included) or an
`await for` step; the program is rejected at the suspension (SEM170). A value
with an exact `@cleanup` can be registered with `use retained = take owner;`;
one without (a Finish-only MustDrop value, a MustDrop-permitted generic `T`)
must be consumed before the suspension. A `take` argument of the awaited call
is not live there: the invocation's cancellation rollback owns it.

Defer registers an arbitrary synchronous infallible, noalloc, panic-free, trap-free Unit
action. It cannot await, fail, or transfer control. Use and defer share one
compile-time registration stack and run in reverse order on controlled exits,
including Panic. There is no
runtime armed flag, universal destructor, or destructor table.

A standalone expression cannot discard a known storage owner (a `Box`, `List`,
`OwnedArray` or unmarked `func take` callable) or an aggregate that holds one
without an owned disposition (SEM149). Bind it so statement/scope retirement has
a complete owner, discard it explicitly with `_ =`, or transfer it to an
ordinary consumer. A sum's
empty case still has its type's storage classification. This is a storage-owner
admission rule, distinct from MustDrop and from the generic fresh-value rule
below; it grants no implicit semantic cleanup.

Meaningful consuming `Finish`, `Commit`, `Stop`, `FlushAndClose`, and `Wait`
operations are distinct from `@cleanup`: they may fail and express domain
success. Cleanup is only the abandonment-safe semantic fallback.

Every fallible operation accepting a Take owner has one verified disposition
for that owner on every failure edge: Returned in failure data, Transferred to
a surviving returned/projected owner, Discharged by an explicit verified
policy, Committed before any later failure point, or Reclaimed: a storage
owner with no MustDrop root that an explicit `_ = owner;` discard reclaims
where its statement ends, before every later failure point on that path
(decision BB1; a move into a named local keeps the owner alive and is no
disposition). A cleanup registration
of the taken owner in the callee (`use retained = take incoming;`) discharges
it by its statically known `@cleanup` on every controlled exit the
registration covers, and counts as a verified Discharged disposition there.
So does the registration of the result of an infallible call that takes the
owner and may hand it back (`use h = Holder.Create(take incoming);`, `use lock
= Keep(take incoming);`): the callee consumed the owner or returns it inside
the registered value, whose cleanup discharges it on every later edge; beside a
caller-local `change` argument the callee may keep it elsewhere, so that call
is no disposition;
an API contract that requires returning the owner (fallible container
insertion) still applies, and a cleanup registration does not satisfy it. An
incomplete or merely assumed disposition rejects. This law applies equally to generic bodies,
foreign/generated wrappers, and imported capsules; public projection preserves
the disposition and diagnostics name the owner on each edge.

A generic body never disposes of a value by a disposal fixed only at
instantiation (decision BF-G3). A type parameter without a bound admits only
type arguments with no cleanup obligation (no MustDrop root, such as a
`must_drop` callable, no Shared or Weak claim, no member that carries one);
every application checks this from the
signature and reports SEM095 at the call, also where a generic caller forwards
its own parameter. `requires T: MustDrop` is a permission: `T` then admits
every argument, and the body treats `T` as a MustDrop root whose cleanup is
unknown, so it must pass every such value on (return, `take` argument, a
bounded generic) on every edge, including a Panic edge (SEM166, SEM167,
SEM170, MP1). A `Box[T]` or `Shared[T]` of a bounded `T` follows the payload
rules of a MustDrop payload without an exact `@cleanup` (SEM165, SEM166); the
implicit exact-`@cleanup` discharge of a Box reclaim or the last Shared
release applies to concrete payloads. An unbounded type parameter carries no
cleanup obligation, so a generic body may discard a fresh value of it (a call
result or a literal) as an implicit drop: where an instance makes it a storage
owner, the discarded temporary is reclaimed where its statement ends, like any
owned temporary. Change-based
`Allocator.Resize` preserves the old Allocation on failure. Inserting values
into fallible containers returns the rejected value or uses an explicitly
captured Discharge policy.

The one fallback capability is:

```buk
@default_noop export interface Discharge[T]
{
    func Discharge(take value: T) [noalloc, no_panic, no_trap];
}
```

`@default_noop` is a narrow declarative interface contract, not recognition of
the interface or method spelling. It is admitted only on an interface with one
declaration-only Direct, infallible, noalloc, no-panic, no-trap Unit method that
takes the interface's sole payload generic. After ordinary lexical selection
finds no typed candidate, the binder may instantiate that default as a typed
zero-state witness only when the concrete payload is obligation-free. The
marker and exact normalized method shape project through `.bki` and
hostile reconstruction revalidates them.
The witness uses the language's zero-state `Unit` value, but its concrete
`Unit -> marked Interface[Payload]` conformance is compiler-owned and exists
only for that obligation-free closed payload. Source declarations targeting
`Unit` for a marked interface reject, preventing collision or provider hijack;
explicit providers use their own nominal type and retain lexical precedence.

For a callable payload, the obligation permission decides
([callables](callables.md#the-obligation-permission-must_drop), decision CE5).
An unmarked callable type admits only obligation-free environments, so its
contract proves the condition by type: the default is admitted for every value
of the type, also for a mutable or not-yet-initialized slot, and the dropped
value's environment is reclaimed as storage (CE1). A `must_drop` callable type
may hold an ownership-bearing environment, and two values of it may close over
different environments, so its type proves nothing. At a one-shot boundary the
call site therefore authenticates the exact bound value: a capture-free value
is obligation-free, Look and Change captures borrow and transfer no cleanup
obligation, and each Take capture recursively contributes its owned cleanup
obligations; a value whose concrete environment is not available for
verification receives no default. This value-specific proof is repeated even
when the generic application or compiler-owned conformance was already
materialized, so an earlier capture-free call cannot authorize a later
ownership-bearing closure of the same type. The witness's compiler-owned body
disposes of its `must_drop` Take parameter through the callable's environment
cleanup, never by a silent fall-through.

A policy captured for a mutable or not-yet-initialized payload slot must remain
valid for every value that slot admits. No-op capture therefore requires
obligation-freedom stable under the payload's type contract. A `must_drop`
callable or another environment-dependent payload requires explicit Discharge
at construction; proof about an initial value cannot authorize later
resource-bearing replacements. Once captures policy before any initialization
attempt or retry. The value-specific proof above remains valid for a one-shot
boundary; it is not proof about unknown future contents. This rule belongs to
the existing ownership checker and applies uniformly to captured-policy owners.

The compiler may synthesize this no-op only for obligation-free T. A container
holding MustDrop elements is an obligation carrier and may resolve abandoned
elements only through the concrete `Discharge[T]` policy explicitly captured at
construction. Pop/Remove transfer ownership. `Drain` takes a repeatable
`func change consumer(take T)` that is Direct, infallible, panic-free, and
trap-free, and transfers every element exactly once. StorageReclaim never performs semantic discharge or resource cleanup of elements; reclaiming the backing of nested and recursive owned storage is storage reclaim, not element destruction.

Consuming iteration transfers the carrier obligation to `IntoIter`. Every loop
exit exhausts or explicitly discharges the residual iterator.

Cancellation drains children and pending operations before cleanup can close
their backing. Panic performs controlled frame cleanup and a surviving
containment owner drains its domain work before publishing `Panicked`. Trap
does not unwind and is not recoverable inside the process.

## StorageReclaim of recursive owners

StorageReclaim of an owner reclaims the backing of every storage owner it
transitively owns, nested owners and the owners of
[recursive types](types.md#recursive-types) alike. For a recursive structure it
keeps every StorageReclaim property:
- it is Direct, infallible, noalloc, panic-free and trap-free;
- it runs no code and discharges no semantic obligation, because recursive
  storage is obligation-free;
- it releases each backing allocation exactly once, through the allocator
  captured by the owner of that allocation;
- the order in which allocations are released is unspecified, and safe code
  cannot observe it.

Its cost is linear in the number of owned allocations, even when a provider's
per-allocation reclaim is a no-op, as with grouped Arena or Scratch backing,
because one structure may mix providers. Every exit reclaims the same way:
scope end, assignment over an occupied owned place, `Replace`, `MutView.Set`,
typed failure, Panic, cancellation, `break` and `continue`, allocation failure,
partial initialization and the last `Shared` release. `IntoInner` moves the
payload out and reclaims only that `Box`'s backing. The native stack the
reclaim uses is specified in
[memory](memory-allocation.md#recursive-storage-and-the-native-stack).

## Duplication and shared ownership

| Operation | Meaning |
| --- | --- |
| Copy | trivial structural duplication; no call |
| Clone | independent duplication of owned data, preserving copied external views' backing |
| ToOwned | detach a borrowed/view value into independent ownership |
| Retain | acquire another claim over the same shared object |

Prefer borrow, then transfer, before duplicating. `Clone(in: storage)` and
`ToOwned(in: storage)` use the normal explicit/forwarded destination.
`Shared[T].Retain()` preserves identity and never calls `T.Clone`.
The exact [duplication/backing contract](borrowing.md#duplication-and-surviving-backing)
survives aggregates and containers. Neither Clone nor Retain is an automatic
equivalent borrow repair.

`Shared[T]` and `Weak[T]` are explicit MoveOnly MustDrop ownership claims.
Strong cleanup decrements the strong count; final strong cleanup discharges the
payload, while final weak cleanup frees the control block after the payload is
gone. Both are Direct and infallible. Shared is an explicit single-payload
obligation carrier: a MustDrop T is admitted only with one Direct, infallible,
abandonment-safe `@cleanup`; graceful finalization occurs earlier explicitly.
`Weak.Upgrade` atomically increments a nonzero strong count or returns None.
Shared grants no mutation/locking and has no cycle collector.

```buk
let captured = config.Clone(in: jobs);
let job = [take captured] || Run(captured);

let snapshot = config.Clone(in: serviceArena);
values.Add(take value);
values.Add(other.Clone(in: valuesStorage));

func Snapshot(config: Config, in storage: Allocator): Config fails AllocError
{
    return config.Clone();
}

use state = Shared.Create(ServiceState.Create(), in: System);
use workerState = state.Retain();
use weak = state.Downgrade();
if weak.Upgrade() is .Some(owner)
{
    use strong = take owner;
    Use(strong);
}
```

Foreign adoption establishes one Buk owner only from treaty-proved transfer.
Consuming unsafe detach retires that owner and disarms cleanup. Domain handles
prefer static cleanup identity. Fallback abandonment cleanup is Direct,
infallible, noalloc, and ownership-resolving; meaningful fallible finalization
is a separate consuming operation. Registration owners discharge retained
foreign pointers/callback contexts exactly once.

StringBuilder.Build and ByteBuilder.Build consume and transfer the same
storage/backing identity and StorageReclaim responsibility into the result,
without copy or allocation and without losing a semantic obligation.
ByteBuilder's destination is immutable OwnedBytes; the nominal transfer removes
mutation authority. Clone duplicates an owner; ToOwned detaches a borrow. These
are distinct operations.

Native ThreadHandle is an obligation consumed by Join or transferred to a
structured surviving owner; cleanup never means detach. Channel pending send
owns its moved payload until enqueue commit, ownership-returning failure, or
terminal drained containment transfer plus the captured `Discharge[T]` policy.
Semaphore Permit is MustDrop and may
cross suspension; its Direct infallible noalloc cleanup returns capacity.

## Resource policy reassessment

The 2026-09-14 proposal assessment preserves this ownership law. There is no
automatic resource-release tier and no default Discharge for a MustDrop payload
merely because its type has one cleanup method. A unique abandonment operation
does not select the caller's policy or establish successful Finish/Join.

KEEP explicit resource disposition; COLLAPSE repeated policy forwarding through
the existing lexical using mechanism and verified obligation-free default.
Containers capture one real policy. Environment-dependent callable proofs and
the policy's validity across mutable-slot replacement remain required.
StorageReclaim never recursively discharges semantic payload obligations.

Direct, infallible and noalloc do not imply nonblocking or bounded recursive
cost. Future Runtime drains retain loser/result ownership until their proved
completion; no source ergonomics amendment may turn abandonment into success.

## Future generator ownership

[CORE-GENERATOR-001](generators.md#cleanup-and-abandonment) uses these exact
owners. Take captures need a complete abandonment plan at factory entry,
including before first Next; body use/defer cannot arm early. Explicit declared
using Discharge providers are captured and bound to semantic slots with exact
value/lifetime/replacement validation. No implicit payload cleanup or recursive
policy-for-policy search is permitted. Yield transfers the item and preserves
outer registrations; terminal completion discharges residual obligations once.
Every parked local resource needs a reached abandonment action. The generated
opaque owner exposes its verified concrete cleanup role through ordinary use,
without adding Iterator.Close or async destruction. These are future admission
requirements and do not widen current resource evidence.
