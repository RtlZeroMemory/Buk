# Standard Library Collections

This document owns collection taxonomy, construction, growth, access,
iteration, views, and resource discharge. Native fixed-array syntax/layout is
owned by [arrays](../language/arrays.md).

The canonical contiguous families are:

- `[T; N]`: inline exact compile-time length, no allocation;
- `SmallList[T,N]`: inline compile-time capacity with runtime Count, no fallback;
- `OwnedArray[T]`: separately owned runtime fixed length, no growth;
- `List[T]`: growable contiguous storage through captured storage;
- `Span[T]` / `MutableSpan[T]`: borrowed contiguous views.

`Span[T].Suffix(start)` returns the shared view after `start` elements in
constant time. It requires `start <= Count()`; equality returns an empty view
and a larger start causes invariant Panic before pointer arithmetic. It retains
the original backing and lifetime, including for empty partitions. Like Prefix,
it does not allocate or detach storage. Receiver evaluation is snapshotted
before evaluating the start argument.

There is no `Array[T,N]` compatibility type. Maps/sets/queues/deques/priority
queues/bitsets cover their named semantics. Pool/Handle owns generational
identity/removal.

## Native fixed arrays

`[T; N]` is a compiler-known value family rather than a nominal Std generic.
Its normal surface is:

```text
Count
checked indexing / GetChecked
GetMutChecked with Change authority
AsSpan / AsMutableSpan
Iter / Mut / IntoIter
```

Its length is N and there is no Capacity distinct from Count. It allocates
nothing and owns no separate StorageReclaim plan. A live view into its inline
storage blocks relocation of the array or a containing owner until NLL ends the
view. `Iter` uses `.StableShared`, and `IntoIter` uses `.Independent`. The
accepted Mut target is `.ExclusivePartition` after its
[S13 proof gate](../language/iteration.md#exclusive-partition-iteration);
existing ExclusiveLend evidence does not admit multiple retained items.

Direct indexing is checked. `GetChecked` returns Option. Direct Take of one
array element is not an element-removal operation because `[T; N]` cannot acquire
an uninitialized hole; transfer elements through consuming iteration or an
explicit invariant-preserving operation.

A native array never captures `Discharge[T]` because that would change its
inline layout. If T carries MustDrop obligations, the array is an obligation
carrier and every initialized element must be disposition-proven; there is no
hidden recursive element destruction. General resource collections needing a
fallback policy should normally use SmallList/OwnedArray/List.

## SmallList[T,N]

SmallList has inline capacity N and runtime Count. Only `[0, Count)` is
initialized. It accepts no Allocator and never spills to Arena/System when full.
The implementation may keep trusted uninitialized tail storage internally, but
safe Buk never receives a public uninitialized-element surface.

The canonical capacity failure identity is:

```buk
export enum CapacityError
{
    Full,
}
```

Insertion takes ownership and returns it on failure:

```buk
values.Add(take value) catch
{
    rejected => Recover(take rejected.Value, rejected.Error),
};
```

with failure `Rejected[T,CapacityError]`. This is capacity policy, not
allocation failure. SmallList exposes Count/Capacity/IsEmpty, checked Get/Set,
Remove, spans over only the initialized prefix, and the ordinary
Iter/Mut/IntoIter modes. No Reserve/Grow operation can increase N.

A resource-bearing SmallList captures the explicit `Discharge[T]` fallback at
construction and is conditionally MustDrop because of initialized elements. For
obligation-free T the compiler supplies the canonical no-op policy and
specialization may erase it. Clear/abandonment/Panic/residual iteration use only
that authenticated policy. Storage itself requires no StorageReclaim.

Because SmallList backing is inline, a live element/span view blocks owner
relocation exactly like `[T; N]`.

## OwnedArray[T]

OwnedArray has one runtime Count chosen at construction/materialization and then
fixed forever. It has no public Capacity distinct from Count and no
Add/Reserve/Grow behavior.

Construction/materialization names `in:` storage, captures the resulting
storage policy and compiler-owned StorageReclaim plan, and publishes only after
every element is initialized. Safe APIs never expose an uninitialized
OwnedArray. The core initialization route may use an infallible per-index
initializer after allocation; resource-bearing construction already owns a
`Discharge[T]` policy so an initialized prefix can be resolved on controlled
Panic before publication. A more general fallible initializer is not added
unless it can preserve the same partial-init ownership law.

OwnedArray exposes Count/IsEmpty, checked Get/Set/Remove only where the operation
preserves fixed length, spans, and Iter/Mut/IntoIter. Ordinary element removal
that would shrink Count is not part of the fixed-array abstraction; owned
transfer of elements is through Set replacement, consuming iteration, or a
separate whole-owner conversion. `Set(take value)` returns the replaced owner on
success and the rejected incoming owner on a bounds failure.

A resource-bearing OwnedArray captures `Discharge[T]` exactly like other dynamic
containers and is conditionally MustDrop because of its elements. StorageReclaim
releases only backing bytes and never recursively discharges T. Since OwnedArray
never grows, moving the small owner does not relocate separately allocated
backing and ordinary element views are invalidated only by actual backing/lifetime
events such as owner release or Arena reset/rewind/release.

## List[T] and allocating collections

Allocating collections capture storage:

```buk
var values = List[Value].Create(capacity: 64, in: arena);
values.Add(take value) catch
{
    rejected => Recover(take rejected.Value, rejected.Error),
};
values.Reserve(32);
```

Growth uses captured policy. Inline collections never spill to System.
AddReserved is noalloc under a proven reservation invariant.

Construction captures a compiler-owned StorageReclaim plan. System/fixed
backing is reclaimed automatically when the final storage owner dies; Arena
backing specializes to grouped reclaim through the Arena owner. Allocator choice
never makes a collection semantic MustDrop or requires `use`. Resource element
obligations remain separate under every storage policy.

Programmer-invalid indexing panics; GetChecked returns Option. Lookup, Pop,
and Remove use Option. Duplicate insertion or capacity failure uses typed
failure. Maps share Get/GetMut/Add/Set/GetOrInsertWith/Remove meanings.

Contiguous collections expose AsSpan, AsMutableSpan when sound, Count,
Capacity where meaningful, and IsEmpty. Algorithms are implemented once on
views; receiver convenience is a thin forward. Algorithms whose semantics do
not depend on a compile-time N should prefer Span/MutableSpan so `[T; N]`,
SmallList, OwnedArray, and List share one implementation without gratuitous
const-generic specialization.

Iter, Mut, and IntoIter implement the one Iterator protocol with shared
View[T], exclusive MutView[T], and owned T. Map, Filter, FilterMap, and FlatMap
are lazy; Collect is the sole general materializer and names `in:` for allocating
targets. Iterators preserve source provenance and strict failure merging.
Today's Kernel `Iterator.Collect(change self, using discharge, in storage)`
returns a `List` allocated in `storage` and states that backing on its slot
(`backed_by(result, storage)`, decision CONFREF1), so a call through the
interface and the default body it resolves to keep `storage` live alike.
`Collect(take self)` requires the target `C: FromIterator[Self.Item]`; the
destination owns its construction and captures any item `Discharge` policy.
Ownership of the source, the partial destination and every item follows the
[iteration](../language/iteration.md#collection) contract: a `use`-bound source
may be collected, and after call entry the callee disposes the residual source
and any partial destination exactly once through verified cleanup or
`Discharge` mechanisms.

The optional per-operation Error target is an explicitly gated experiment in
[iteration](../language/iteration.md), scheduled with the first real Map/Collect
delivery. It changes no unannotated contract. Its collection target converts the
actual declared failure after preserving incoming/partial/residual ownership;
it must not discard Rejected payloads to pretend every target fails AllocError.
It adds no absent Iterator requirement to the current implemented-Std sweep.

`Iter` uses `.StableShared`: multiple shared items may coexist until ordinary
backing invalidation. The accepted contiguous `Mut` target uses
`.ExclusivePartition`, with fresh yielded authority and only the complement
retained in state. A reusable-buffer producer remains `.ExclusiveLend`: NLL
ends the current item before conflicting Next. `IntoIter` uses
`.Independent`. Contiguous `AsSpan`/`AsMutableSpan` preserve the collection's
authenticated backing and invalidators.

A native `[T; N]` is not required to be a general unknown-cardinality Collect
target in the core surface. Any future iterator-to-fixed-array materializer must
name exact-cardinality failure/disposition and cannot hide a growable List or
lose a partial/extra MustDrop item. SmallList/OwnedArray materialization follows
their capacity/allocation and partial-target discharge laws.

Collections of borrowed values carry collection and element/key/value backing.
StringMap does not silently own borrowed key bytes.

The single generic `Discharge[T]` capability supplies a statically verified
Direct/infallible/noalloc/no-panic/no-trap fallback. The compiler synthesizes a
no-op only for obligation-free T. A resource-bearing container captures the
explicit policy at construction and is conditionally MustDrop because of its
elements, not its backing:

```buk
use files = List[File].Create(
    capacity: 16,
    in: arena,
    discharge: abandonFile,
);
```

This is not hidden recursive destruction: the programmer selected the exact
fallback used on applicable failure, Panic, and abandonment paths. Successful
processing may use a different explicit operation:

```buk
sockets.Drain(|take socket: Socket|
{
    socket.Close();
});
```

Pop/Remove transfer ownership. Clear diagnoses if it would abandon obligations
without the captured Discharge policy. Partial Collect, resource-bearing
IntoIter, Map/Set/Queue/Deque, SmallList, OwnedArray, and Box follow the same
policy law where they capture a fallback; their storage remains separate from
semantic element cleanup.

Comparators use one `func(T,T): Ordering` signature. Priority queues preserve
heap invariants and expose no raw mutable entry.

Mutation is failure-atomic. `List.Add(take value)` returns
`Rejected[T,AllocError]` on allocation failure. `Set(take value)` returns
`Rejected[T,BoundsError]` while leaving the collection unchanged; success stores
the new value and returns the replaced owner. SmallList uses the same owner-
returning law with `CapacityError`. A domain API may instead consume an
explicitly captured Discharge[T] only where its contract names DISCHARGED as the
failure disposition.

Maps require coherent Eq+Hash; ordered collections default to Ord.Compare. Hash
strategy is not stable iteration order; observable order has its own contract.

```buk
let values = List[Value].Create(capacity: 16, in: System);
for value in values.Iter() { Observe(value); }
```

Pool/Handle is preferred for graph identity and cycles.

## Checked disjoint access

STD-DISJOINT-001 accepts GetDisjointMut for a fixed array of indices, returning
an equally sized native array of MutView[T] in request order. The receiver
requires Change; the request length is a const usize, independent of the
container's extent. MutableSpan owns the contiguous algorithm; native arrays,
SmallList, OwnedArray and List forward their authenticated initialized region.
No collection-specific duplicate checker or new proof API is required.

Validate all bounds and distinct logical indices before publishing any result.
Failure is DisjointIndexError (OutOfBounds or Duplicate), leaves collection
contents unchanged and leaks no authority. For small request counts a checked
O(K squared) comparison loop is sufficient, without allocation. K zero returns
the empty array without minting element loans; K one remains checked. Logical
indices, not physical addresses, distinguish zero-sized elements.

Successful results carry exact backing/invalidators and pairwise Disjoint facts
through indexing, destructuring, storage and source-free import. They grant
mutation, not ownership transfer or removal. HIR/MIR independently validate the
authenticated operation and result facts. Runtime checks are the proof source;
the proposal's `disjoint(result)` shorthand adds no new surface theorem syntax.

## Graphs, lists and handles

STD-POOL-001 completes the existing Pool[T]/Handle[T] storage family as the paved
road for mutable graph identity, linked structures and component stores. This
is a designed completion target, not implemented Foundation breadth.

Create selects capacity and explicit/forwarded storage; growth uses captured
storage. Resource-bearing elements require the existing captured Discharge[T]
policy, with no-op only for proved obligation-free T. Insert consumes T and
returns a Handle[T], or Rejected[T,AllocError] preserving the incoming owner.
Get/GetMut return Option[View[T]]/Option[MutView[T]]; Remove returns Option[T],
transferring the stored value and invalidating the removed identity. Stale or
foreign-pool handles yield None. Outstanding views still restrict mutation;
storing a handle does not itself borrow or retain an element.

Handle identity contains authenticated pool identity, slot and generation.
Pool movement preserves identity; release/reuse cannot resurrect old handles.
Generation/identity exhaustion must not wrap into aliasing: retire exhausted
slots or fail allocation under a documented bounded policy. Raw integers cannot
forge safe handles. Handle equality/hash use the full logical identity.

The handle GetDisjointMut variant checks pool, generation, occupancy and distinct
slots before returning any authority. It fails DisjointHandleError with
InvalidHandle or Duplicate, preserving state. Iter yields (Handle[T], View[T]);
Mut yields (Handle[T], MutView[T]) under the proved ExclusivePartition contract,
with no slot revisits and all source invalidators preserved.

Deliver executable linked-list and graph examples with this API. PushBack must
return/recover rejected input and commit links only after successful insertion.
Unlink extracts T from the removed Node[T] and resolves residual ownership;
Remove is Option-returning and needs no forwarding catch. Stale/foreign handles,
slot reuse/exhaustion, two-node updates, failure recovery and resource payloads
are acceptance cases. Shared/Weak remains the road for actual shared ownership,
not the default encoding of cyclic topology.
