# Standard Library Collections

This document owns collection taxonomy, construction, growth, access,
iteration, views, and resource discharge.

Array[T,N] is inline fixed length. SmallList[T,N] is inline fixed capacity with
no fallback. OwnedArray[T] is runtime-length fixed ownership. List[T] is
growable contiguous storage. Maps/sets/queues/deques/priority queues/bitsets
cover their named semantics. Pool/Handle owns generational identity/removal.

Allocating collections capture storage:

    var values = List[Value].Create(capacity: 64, in: arena);
    values.Add(take value) catch
    {
        rejected => Recover(take rejected.Value, rejected.Error),
    };
    values.Reserve(32);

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
views; receiver convenience is a thin forward.

Iter, Mut, and IntoIter implement the one Iterator protocol with shared
View[T], exclusive MutView[T], and owned T. Map, Filter, FilterMap, and FlatMap
are lazy; Collect is the sole materializer and names `in:`. Iterators preserve
source provenance and strict failure merging.

`Iter` uses `.StableShared`: multiple shared items may coexist until ordinary
backing invalidation. `Mut` uses `.ExclusiveLend`: NLL must end the current
MutView before the next conflicting `Next(change self)`. `IntoIter` uses
`.Independent`. Contiguous `AsSpan`/`AsMutableSpan` preserve the collection's
authenticated backing and invalidators.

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

    sockets.Drain(|take Socket socket|
    {
        socket.Close();
    });

Pop/Remove transfer ownership. Clear diagnoses if it would abandon obligations
without the captured Discharge policy. Partial Collect, resource-bearing
IntoIter, Map/Set/Queue/Deque, and Box follow the same policy law; their storage
still uses StorageReclaim.
Comparators use one func(T,T): Ordering signature. Priority queues preserve heap
invariants and expose no raw mutable entry.

Mutation is failure-atomic. `Add(take value)` returns
`Rejected[T,AllocError]` on allocation failure. `Set(take value)` returns
`Rejected[T,BoundsError]` while leaving the collection unchanged; success stores
the new value and returns the replaced owner. A domain API may instead consume
an explicitly captured Discharge[T] only where its contract names DISCHARGED as
the failure disposition. Maps
require coherent Eq+Hash; ordered collections default to Ord.Compare. Hash
strategy is not stable iteration order; observable order has its own contract.

```buk
let values = List[Value].Create(capacity: 16, in: System);
for value in values.Iter() { Observe(value); }
```

Pool/Handle is preferred for graph identity and cycles.
