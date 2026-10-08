# Standard Library Memory and Storage

This document owns public memory owners, Allocator, region operations, and
destination conventions. Language validity is in
[memory](../language/memory-allocation.md) and
[borrowing](../language/borrowing.md).

Storage owner, non-owning Allocator capability, captured storage policy, and
semantic resource cleanup are distinct. Public families are System, Arena,
bounded scratch, fixed/caller storage, and Pool/Handle. StorageReclaim is the
compiler-owned Direct/infallible/noalloc/no-panic/no-trap plan that releases the
final backing owner; it is not user-implementable and never recursively
finalizes semantic resources.

StorageReclaim of an owner also reclaims the backing of every storage owner it
transitively owns: nested owners (a `List[List[u8]]`, a struct holding a
`Box`) and the owners of [recursive types](../language/types.md#recursive-types)
(`Option[Box[Node]]` lists, `List[Tree]` trees, mutually recursive forests).
Each backing allocation is released exactly once through the allocator its
owner captured, in an unspecified order. The cost is linear in the number of
owned allocations, grouped Arena or Scratch backing included, because one
structure may mix providers; the native stack model is in
[memory](../language/memory-allocation.md#recursive-storage-and-the-native-stack).
Recursive storage is obligation-free, so this reclaim never runs code.

The remaining elements of a collection whose payload owns storage are reclaimed
the same way. When `DischargeRemaining` on `List` or `OwnedArray`, the implicit
discharge of a `SmallList` or of a dropped `SmallList` iterator, or
`SmallList.Clear` disposes of an obligation-free payload (the no-op policy), the
storage of each remaining element, from the cursor on, is reclaimed before the
count is cleared; a partially consumed collection reclaims only its live
elements. A failed `AddReserved` reclaims its storage-bearing payload before
the Panic. A MustDrop payload is consumed only by the collection's captured
`Discharge[T]` policy, and its element storage is never reclaimed implicitly.

Allocator carries provider identity and checked allocate/resize/free behavior.
Raw Layout operations are advanced trusted infrastructure. Ordinary users use
typed owners. Provider identity survives MIR for specialization.
An allocating owner captures a compiler-owned capability reference containing
the selected provider/context, verified operation plan, backing lifetime,
identity when known, and crossing/affinity facts. Capture implies no heap and
does not create an ambient provider graph. A statically known provider may
specialize away dispatch; runtime allocator identity is not a generic key.

    let name = input.ToOwned(in: arena);
    Hex.Encode(bytes, into: output);

Repeated allocation uses a storage destination, `in storage: Allocator`. The
role remains in the public contract and explanations; explicit `in:` overrides
forwarding.

System is explicit process-root policy and never fallback.

Arena owns grouped lifetime, aligned allocation, child regions, reset,
mark/rewind, and cleanup. Platform VM mechanics are implementation strategy.
Child lifetime cannot exceed parent. Marks bind one arena/generation; rewind
invalidates later dependents and is rejected while loans/obligations/operations
require them.

Scratch is compile-time-bounded, lexical, no external allocator, no System
fallback, nonescaping, non-await-crossing, and panics on capacity invariant
violation. Its frozen spelling is:

```buk
scratch 8192 as temp {
    BuildTemporaryData(in: temp);
}
```

The capacity may be any permitted compile-time expression, for example
`scratch ScratchCapacity as temp { ... }`. The name is an ordinary explicit
`Allocator` value; it does not replace an enclosing `StorageDestination` and
cannot leave the block. Zero capacity is legal. Allocation payloads and their
alignment padding consume usable capacity; region metadata is separate.
Reclaim does not move the monotonic cursor. Resize reuses sufficient existing
backing, otherwise consumes a newly aligned region allocation. Capacity
exhaustion is controlled Panic; environmental native-stack exhaustion remains
fatal and is not recoverable through this contract. Block exit resets the
reservation only after armed resource cleanup has run while its backing is
valid.

Fixed storage is caller-owned and bounded. Callees cannot retain, replace,
grow, or free it.

`View[T]` and `MutView[T]` are compiler-known non-owning place capabilities,
not user-constructible storage owners. Their one-address representation is
InternalAbi truth only. Safe constructors such as Box/List checked access and
view projection are trusted place operations and preserve the exact backing and
invalidators; Std exposes no raw-address constructor.

`Span[T]` is the canonical contiguous shared view with compiler-cohort
`address + usize count` representation. It is trivially duplicable and owns no
allocator, retention, or runtime provenance. `MutableSpan[T]` has the same
shape, is MoveOnly, owns no backing, and carries exclusive authority over its
region. Empty or zero-sized cases may use a compiler-owned non-dereferenceable
sentinel; safe source cannot observe that address. These shapes are not a C ABI
promise.

For non-empty non-zero-sized `T`, Span's address denotes aligned readable
contiguous initialized storage for `count` elements; MutableSpan additionally
authenticates exclusive mutable authority for the same region. Zero count or a
zero-sized element creates no dereference requirement.

Checked span access returns `None` when `index >= Count`; otherwise trusted
internal address arithmetic authenticates and returns an element `View[T]` or
`MutView[T]` with the source's exact backing relation. Shared iteration yields
`View[T]` with `.StableShared`; mutable iteration yields `MutView[T]` with
the accepted `.ExclusivePartition` target after its
[persistent authority gate](../language/iteration.md#exclusive-partition-iteration).
Before that admission, retained mutable items are not justified by existing
lending evidence. Both `Span.Iter` and `MutableSpan.Iter` use stable shared
borrowing; reusable buffers retain their actual lending contract.

Pool handles carry pool, slot, and generation:

    let handle = pool.Insert(take entity);
    let removed: Option[Entity] = pool.Remove(handle);
    let stale = pool.Get(handle); // None

Remove transfers ownership. Resource T remains an explicit obligation.

Box[T] is an explicit single-value storage owner with visible backing, not an
object model. Its backing uses StorageReclaim. `Box.Create` captures the one
generic `Discharge[T]` payload fallback; the compiler supplies a no-op only for
obligation-free T. Resource-bearing Box is conditionally MustDrop because of
T, never because of allocator choice. `IntoInner` reclaims the box backing and
transfers T. Target-typed `CallableBox.Erase` is the sole allocation-bearing
route to an erased callable box: the expected `Box[erased func ...]` fixes
invocation kind, execution, failure, arguments/results, and cleanup contract.
Insufficient target context diagnoses; no overload ranking or six-method
Direct/Suspending × invocation-kind family remains. The box stores the
compiler-verified capture-discharge thunk before erasing the environment.

Expected target information also flows through transparent aliases, return
positions and ordinary generic substitution. The foundation factory's selected
The erased type's environment cleanup contract is the callable obligation
permission: `Box[erased func take(...)]` holds obligation-free environments,
and `Box[erased must_drop func take(...)]` is MustDrop
([callables](../language/callables.md#the-obligation-permission-must_drop)).
Discharge[F] consumes an uncommitted callable on allocation rejection; its
AllocError contract does not promise ownership return. A retaining API that does
promise return preserves that callable in its declared rejected payload instead.
On success the original owner cannot discharge again. Boxed environment backing
does not extend the lifetime of borrowed captures. See the accepted
[completion gates](../roadmap/abstraction-composition-plan.md).

```buk
let callback: Box[erased func take(Event): Result suspends always] =
    CallableBox.Erase(take handler, in: storage);
```

`OwnedBytes` is the canonical immutable owned-byte value. `OwnedBuffer`,
`ByteReader`, and `ByteWriter` are the canonical mutable byte owner and cursors.
OwnedBuffer captures storage and exposes Count/Capacity/AsSpan, AsMutableSpan,
Reserve, and Clear. ByteReader checks bounds and advances only on success.
ByteWriter writes existing capacity or grows through captured storage; partial
sink failure reports the committed count. Views name backing and invalidators.

StringBuilder and ByteBuilder capture growth storage and use automatic
StorageReclaim rather than semantic MustDrop. Their consuming Build transfers
the existing allocation/backing identity and StorageReclaim responsibility into
String or immutable OwnedBytes and is Direct/noalloc/no-copy. The
nominal transfer removes mutation authority without copying. Builder views
block Build; mutation invalidates them. A retained-builder snapshot explicitly
copies through the borrowed view's ToOwned.

```buk
interface ByteReader
{
    func Position(self): usize;
    func Remaining(self): usize;
    func Peek(self): Option[u8];
    func ReadByte(change self): u8 fails EndOfInput;
    func ReadSpan(change self, count: usize): Span[u8] fails EndOfInput;
}

interface ByteWriter
{
    type Error;
    func Position(self): usize;
    func WriteByte(change self, value: u8) fails Self.Error;
    func Write(change self, value: Span[u8]) fails Self.Error;
}
```

Failed reads do not advance. A returned span is backed by the reader's buffer
and blocks its invalidation through last use.

`MutCell[T]` accepts only Copy T and provides noalloc `Get(self): T` and
`Set(self,T)` without a view or runtime borrow flag. It is single-context,
NoSend, and never Share/Sync. Unsynchronized `CacheCell[T]` is likewise
single-context, storage-fixed, write-once/idempotent, and failure-atomic.
Recursive GetOrInit panics as a programmer invariant violation; typed initializer
failure leaves the cell uninitialized and a later call may retry.

`Shared[T]` is preserved as designed but implemented after raw ownership,
borrowing, and semantic cleanup mature. It captures explicit control-block storage. Create consumes T, Retain
adds a strong MustDrop claim, Downgrade creates Weak, and Weak.Upgrade returns
Option[Shared[T]] by atomic increment-if-nonzero. Every strong and weak claim is
MustDrop. Final strong release runs the admitted payload cleanup; final weak
release frees the control block. Shared exposes View only; mutation requires
an explicitly synchronized wrapper such as Std.Sync/Std.Runtime Mutex. Shared
does not synchronize T. There is no cycle collector. System is the normal
destination.

Projection records family, identity, owner, backing, StorageReclaim plan,
captured capability, semantic cleanup, growth, escape, and invalidators.
Optimization can erase dispatch but not obligations. System/fixed storage
reclaims the final backing automatically; Arena specializes reclaim to grouped
owner/no-op behavior. Neither policy makes the value semantic MustDrop. Nested
resource payload obligations remain separate and require the captured generic
Discharge policy on fallback paths.

```buk
func ReadToken(change reader: ByteReader, in storage: Allocator): String fails ParseError
{
    let length = usize.From(reader.ReadByte());
    let token = reader.ReadSpan(length);
    let text = StringView.FromBytes(token) catch
    {
        error => fail ParseError.InvalidUtf8(error),
    };
    return text.ToOwned() catch
    {
        error => fail ParseError.Storage(error),
    };
}
```
