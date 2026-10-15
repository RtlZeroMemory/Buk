# Buk Native Arrays and Bounded Contiguous Storage

This document owns the native fixed-array type, array literals, fixed-array
layout and indexing, array ownership/borrowing, and the semantic distinction
between native arrays, SmallList, OwnedArray, List, and Span. Std collection
method breadth remains owned by [collections](../std/collections.md).

Buk has one canonical native fixed-array type spelling:

```buk
[T; N]
```

There is no public `Array[T,N]` type, alias, compatibility spelling, or alternate
fixed-array delimiter. `Array[T,N]` is rejected and diagnostics point to
`[T; N]`.

## Collection/storage taxonomy

The contiguous families are deliberately distinct:

| Need | Canonical form | Storage | Length/capacity | Growth |
| --- | --- | --- | --- | --- |
| exact compile-time length | `[T; N]` | inline value storage | compile-time N | never |
| bounded runtime count | `SmallList[T,N]` | inline value storage | runtime Count <= compile-time N | never beyond N |
| exact runtime length | `OwnedArray[T]` | separately owned storage | runtime Count | never after construction |
| growable runtime length | `List[T]` | separately owned storage | runtime Count/Capacity | through captured storage |
| borrowed contiguous access | `Span[T]` / `MutableSpan[T]` | non-owning view | runtime Count | never |

Choosing among these families is ownership/cost semantics, not a performance
alias. Inline families never spill to Arena or System. OwnedArray never becomes
a List merely because a caller later wants growth.

## Native fixed-array type

`[T; N]` is a compiler-known structural value type containing exactly N logical
T element places inline. N is a compile-time `usize` expression evaluated by the
one const evaluator and normalized into type identity.

```buk
const DigestBytes: usize = 32;

type Digest = [u8; DigestBytes];
type Matrix4 = [[f32; 4]; 4];
```

`[u8; 32]` and `[u8; DigestBytes]` are the same type when `DigestBytes`
canonically evaluates to 32. A runtime value, non-usize const, stage-unstable
value, failed evaluation, or unrepresentable total layout diagnoses.

Native arrays are not nominal generic application. Constructor holes such as
an `Array[_]` family do not exist. If future constructor-level abstraction needs
"fixed N array of T", the already-reserved type-lambda mechanism can express
`type[T] => [T; N]`; no hidden `Array` nominal constructor is introduced.

## Literals

The element-list literal is:

```buk
let rgb: [u8; 3] = [255, 128, 0];
let inferred = [1, 2, 3]; // [i32; 3]
```

With an expected `[T; N]`, T target-types every element and the literal must
contain exactly N elements. Under the accepted [local inference amendment](inference.md#delayed-integer-defaulting--separate-semantic-amendment),
without an expected type all available concrete element anchors must agree on T;
unresolved integer literals take that type before remaining literals default to
i32. There is no widening, user conversion search or synthesized common-base
type. The literal count becomes N. Empty `[]` requires an expected `[T; 0]`
because it cannot infer T.

The implementation inspected at `52634454` instead commits the first element's
inferred/defaulted type. That existing behavior remains the delivery baseline
until CORE-INFERENCE-002; the preceding paragraph specifies the final rule.

Elements are evaluated exactly once, left-to-right, and each successful result
initializes its corresponding place. Failure/Panic during initialization obeys
the ordinary ownership/resource law for the already-initialized prefix; the
compiler may not forget partially initialized obligations.

The repeat literal is:

```buk
let zeroes: [u8; 64] = [0; 64];
```

Its count is a compile-time `usize` expression and becomes the array N. The
repeated expression is evaluated exactly once, including when N is zero, and is
structurally copied into every logical element. Therefore repeat literals
require T: Copy. They never hide Clone, Retain, allocation, or resource
duplication. If an expected `[T; M]` exists, N must normalize to M.

Current repeat-count admission uses ordinary checked scalar expressions, including
module/inherent constants and earlier lexical local constants of exact `usize`
type. Runtime dependencies reject through the shared const evaluator. Counts
share the body constant-work budget. Named and dependent dimensions in type
annotations, repeats and SmallList capacities use the same typed const owner.
HIR, MIR and generic projection retain dependent recipes; exact substitution
must supply normalized lengths before executable layout. See the
[S01 acceptance inventory](../roadmap/history/s01-const-index-acceptance.md).

Trailing commas are accepted on element-list literals. There is no array-pattern
or array-destructuring grammar in the core surface; adding one later requires a
separate semantic decision rather than borrowing tuple/slice pattern behavior.

## Layout and value semantics

For a sized non-zero-sized T, `[T; N]` has no header, pointer, allocator,
length field, or hidden cleanup policy. Its InternalAbi layout is N contiguous T
slots using the target T stride/alignment. Total size/stride arithmetic is
checked during layout and unrepresentable types diagnose before backend codegen.

N = 0 is valid. Zero-sized T is valid when T itself has an admitted layout. The
semantic model still contains N distinct logical element places even when
machine addresses may alias; ownership/borrow identity uses typed places, never
raw pointer-bit equality. A zero-length array carries no initialized element
obligation.

Inline recursion through `[T; N]` or `SmallList[T, N]`, of any extent including
zero, has no finite size: a type that contains itself through such elements
alone is rejected, and recursion goes through `Box`, `List` or `OwnedArray`
([recursive types](types.md#recursive-types)).

Copy/MoveOnly/MustDrop facts are structural and account for both T and N. For a
nonempty array, Copy requires T: Copy; MoveOnly/semantic resource obligations
propagate from the contained elements. Moving an array moves its inline element
storage and every carried owner/obligation exactly once.

## Resource elements and partial initialization

A raw `[T; N]` has no captured `Discharge[T]` field because doing so would
change its native inline layout. Storage reclamation is irrelevant to the array
itself: it owns no separate backing allocation.

Therefore an array containing MustDrop elements is an explicit obligation
carrier, not a hidden destructor loop. Buk does not recursively finalize its
elements on scope exit. Every initialized obligation must be transferred,
returned, explicitly consumed, or transferred into a surviving/discharging
owner on every controlled exit. Safe construction of resource arrays is admitted
only when the compiler can prove the disposition of every initialized prefix on
every typed-failure, cancellation, and Panic edge; unsupported partial-init
shapes fail closed rather than invent cleanup.

The raw fixed array acquires no implicit `@cleanup` merely because T is
MustDrop. General resource collections that need abandonment/Panic fallback
normally use SmallList/OwnedArray/List and explicitly capture `Discharge[T]`.
A tightly controlled fixed resource array may instead be exhaustively consumed;
its consuming Iterator owns the residual elements and follows the ordinary
resource-Iterator discharge law.

## Indexing, mutation, and ownership

`array[index]` is a checked element-place projection. If the compiler proves a
constant index is outside `[0, N)`, it diagnoses at compile time. A compile-time
constant proven inside a fixed array's `[0, N)` makes the element projection
panic-free in the effect table (BA13), as well as permitting the runtime bounds
check to be erased. This does not remove effects of evaluating the receiver,
index or value. A runtime index retains a checked, may-Panic projection;
out-of-range access Panics as a programmer invariant failure. It remains SEM168
where panic-free execution is required, such as a defer action. The
`constant-index-defer` native case and runtime-index SEM168 boundary are mapped
in the [executed evidence and limits](../roadmap/assessments/borrow-baseline-integration-001/truth-reconciliation.md#ba13-fixed-array-index-effects).

The place then participates in ordinary Look/Change/Take rules. Look borrows a
non-Copy T and reads a Copy T by ordinary Copy semantics. Change mutates the
place when the array owner is mutable. A direct `take array[index]` is rejected
because it would leave an uninitialized hole in a fully initialized `[T; N]`.
Owned element transfer uses whole-array consuming iteration or a later explicit
operation whose result preserves the array invariant.

Direct assignment/replacement may retire an old obligation-free value. If the
old T carries a semantic obligation, assignment cannot silently destroy it; use
a replacement API that returns the old owner or otherwise proves its explicit
disposition. A failed replacement must return/preserve the incoming taken owner
under the ordinary fallible-Take law. Inside a generic body, an old value of an
unproven type parameter is not known to be obligation-free, so a direct
assignment over it is rejected with a located diagnostic.

`span[index]` on a `MutableSpan[T]` is the same checked element place, with
the span's runtime count as its extent. A directly held token lends exclusive
referent authority, including a `let` binding or Look parameter (OD2b), so
`span[index] = value` and every compound assignment write the element under
the same obligation rule as fixed-array elements. Shared access to a containing
holder downgrades its token and cannot write. Replacing or consuming the span
descriptor still requires Change or Take. A compound assignment
evaluates its destination once: the span place and the index are each
evaluated exactly once, left to right, before the element is read, combined
and written. A constant out-of-range index is a compile-time diagnostic only
where the relevant extent is fixed by the type (a fixed array's N); a span's
count is a runtime value, so an out-of-range index into a span Panics.
Acceptance never depends on what an optimizer proves. Indices have type `usize`.

`span[index]` on `Span[T]` uses this same checked place with read-only authority
(SX1). Copy elements are copied, including under `requires T: Copy`; non-Copy
elements remain places for member reads and Look passing and cannot be taken
out. Reads through `MutableSpan[T]` follow the same rule. A write through
`Span[T]` is a located error naming `MutableSpan[T]`.

`MutView[T].Get()` copies a proven Copy payload. `Set(take value)` retires an
obligation-free old payload and reclaims its storage. An unproven generic payload
cannot be retired by `Set` or span assignment. `Replace(take value)` accepts any
admitted payload and returns the old owner for its caller to dispose; it does
not reclaim that returned owner's storage. These operations borrow the token
by Look and preserve its descriptor.

Native `[T; N]` has the following compiler-known minimum member surface; it is
not implemented by inventing a nominal `Array` declaration:

```buk
func Count(self): usize [pure, noalloc];                 // exactly N
func GetChecked(self, index: usize): Option[View[T]] [pure, noalloc];
func GetMutChecked(change self, index: usize): Option[MutView[T]] [noalloc];
func AsSpan(self): Span[T] [pure, noalloc];
func AsMutableSpan(change self): MutableSpan[T] [noalloc];
func Iter(self): opaque Iterator;
func Mut(change self): opaque Iterator;
func IntoIter(take self): opaque Iterator;
```

`GetChecked`, `GetMutChecked`, `AsSpan`, and `AsMutableSpan` are authenticated
place/view construction operations. They do not allocate or copy T. Count is a
runtime value of type `usize` but is compile-time-foldable to N.

## Backing and movement

Views into `[T; N]` are backed by the array's inline storage. Inline backing is
owner-relative: physically moving the array or a containing owner would relocate
that storage. A live View/MutView/Span/MutableSpan therefore blocks a move,
rebind, or other relocation that would change its addressed place until ordinary
NLL proves the view dead.

This is intentionally different from separately allocated OwnedArray/List/Box
backing, whose allocation may remain address-stable when the small owner value
moves. The same distinction feeds the frozen FlatMap self-reference rule; Buk
adds no Pin-like escape hatch.

## Iteration

Native arrays use the one Iterator protocol:

```text
Iter()     Item = View[T]     ItemRelation = .StableShared   Error = Never   Direct
Mut()      Item = MutView[T]  ItemRelation = .ExclusivePartition  Error = Never   Direct
IntoIter() Item = T           ItemRelation = .Independent    Error = Never   Direct
```

ExclusivePartition is the accepted CORE-ITER-PARTITION-001 target, not a claim
that existing lending evidence admits retained items. Its
[persistent authority proof](iteration.md#exclusive-partition-iteration) must
land before the stronger descriptor is published. The accepted finite
[GetDisjointMut](../std/collections.md#checked-disjoint-access) surface reuses
the same authenticated views; no nominal Array compatibility owner is added.

Direct `for item in array` is compiler-known shared-iteration sugar. Mutable
iteration is explicit through `.Mut()`. `for item in take array` consumes the
whole array and transfers elements one by one. Copy never silently changes the
chosen iteration ownership mode.

A resource-bearing IntoIter is MustDrop and owns every unconsumed element.
Early/fallible exit must exhaust, transfer, return, or explicitly discharge the
residual according to the existing Iterator/Discharge doctrine.

## SmallList[T,N]

SmallList is a nominal representation-hidden Std collection with inline capacity
N and runtime Count. Only the prefix `[0, Count)` is initialized and accessible.
Its uninitialized tail is trusted implementation state and never a safe public
`MaybeUninit` surface. The `opaque` boundary hides fields while projection/layout
still provides the compiler cohort with the layout token needed to store the
value inline.

SmallList allocates nothing and accepts no Allocator. It never spills when full.
The canonical capacity failure is `CapacityError.Full`; insertion returns the
taken value on failure through `Rejected[T,CapacityError]`.

The minimum public surface is:

```buk
export enum CapacityError { Full }

export opaque SmallList[T, const N: usize]
{
    export func Create(using discharge: Discharge[T]): SmallList[T,N];
    export func Count(self): usize;
    export func Capacity(self): usize;                    // exactly N
    export func IsEmpty(self): bool;
    export func GetChecked(self, index: usize): Option[View[T]];
    export func GetMutChecked(change self, index: usize): Option[MutView[T]];
    export func Set(change self, index: usize, take value: T): T
        fails Rejected[T,BoundsError];
    export func Add(change self, take value: T)
        fails Rejected[T,CapacityError];
    export func Remove(change self, index: usize): Option[T];
    export func Clear(change self);
    export func Drain(change self,
        func change consumer(take T) [no_panic, no_trap]);
    export func AsSpan(self): Span[T];
    export func AsMutableSpan(change self): MutableSpan[T];
    export func Iter(self): opaque Iterator;
    export func Mut(change self): opaque Iterator;
    export func IntoIter(take self): opaque Iterator;
    @cleanup export func DischargeRemaining(take self);
}
```

For obligation-free T the compiler supplies the canonical no-op
`Discharge[T]`; ordinary `SmallList[i32,N].Create()` therefore needs no visible
policy argument. Resource-bearing construction must supply or lexically resolve
the explicit fallback. The cleanup role activates only when payload obligations
make the instance MustDrop.

A resource-bearing SmallList is conditionally MustDrop because of initialized
elements, not because of storage. Clear, abandonment, partial consuming
iteration, and Panic use only the authenticated captured policy; there is no
hidden recursive destructor.

Because SmallList backing is inline, a live element/span view blocks relocation
of the SmallList owner exactly like a native array.

## OwnedArray[T]

OwnedArray is the canonical representation-hidden runtime-length fixed contiguous
owner. Its Count is chosen at construction/materialization time and never changes
afterward. It has no public Capacity distinct from Count and no
Add/Reserve/Grow operations. Its `opaque` boundary hides pointer/count/captured
policy representation without changing those semantic guarantees.

Its minimum construction/access surface is:

```buk
export opaque OwnedArray[T]
{
    export func Create(
        count: usize,
        func initialize(usize): T,
        in storage: Allocator,
        using discharge: Discharge[T],
    ): OwnedArray[T] fails AllocError;

    export func Count(self): usize;
    export func IsEmpty(self): bool;
    export func GetChecked(self, index: usize): Option[View[T]];
    export func GetMutChecked(change self, index: usize): Option[MutView[T]];
    export func Set(change self, index: usize, take value: T): T
        fails Rejected[T,BoundsError];
    export func AsSpan(self): Span[T];
    export func AsMutableSpan(change self): MutableSpan[T];
    export func Iter(self): opaque Iterator;
    export func Mut(change self): opaque Iterator;
    export func IntoIter(take self): opaque Iterator;
    @cleanup export func DischargeRemaining(take self);
}
```

The initializer is Direct and has no typed-failure edge. It is invoked exactly
once for each index in ascending order `0 .. count-1`; for count zero it is not
invoked. Allocation occurs before publication. If initialization Panics,
initialized payload obligations are discharged by the already-selected
`Discharge[T]` policy, then backing StorageReclaim runs. The initializer cannot
observe an incompletely published OwnedArray.

For obligation-free T the compiler supplies the no-op Discharge. More elaborate
fallible initialization is a later API only if it can preserve the same
partial-init ownership law without hidden destruction.

OwnedArray allocates its backing in one explicit/lexical `in:` destination and
captures the resulting storage/StorageReclaim plan. Moving the small OwnedArray
owner does not by itself relocate separately allocated backing. Views are
invalidated by real backing invalidators such as owner release, Arena
reset/rewind/release, or other storage-family events—not by nonexistent growth.

StorageReclaim releases only backing bytes; it never recursively discharges
elements. Set, spans, Iter/Mut/IntoIter and residual ownership follow the same
rules as List without any growth path. There is no Remove/Clear operation that
would change the fixed Count.

## List[T] and algorithms

List remains the growable contiguous owner. It captures allocator/storage at
construction and later growth may invalidate borrowed backing. Do not use List
as a hidden substitute for a genuinely fixed or bounded shape merely to avoid
implementing `[T; N]`, SmallList, or OwnedArray.

Algorithms that do not semantically depend on N should generally accept
`Span[T]`/`MutableSpan[T]` so `[T; N]`, SmallList, OwnedArray, and List share one
implementation without code-size specialization. A generic/const N belongs in
an API only when the exact compile-time length changes semantics or enables a
real compile-time contract.

`Collect` remains the general iterator materialization boundary, but a native
fixed array is not required to accept arbitrary unknown-cardinality Collect in
the core surface. Any future iterator-to-`[T; N]` materializer must expose an
exact-cardinality failure/disposition contract and may not hide a growable List
or lose an extra/partial MustDrop item. SmallList/OwnedArray collection targets
likewise obey their capacity/allocation and partial-target discharge laws.

## Bytes, unsafe, and C ABI

`[u8; N]` is ordinary byte value storage; `AsSpan()` gives `Span[u8]`
semantics without reinterpretation. A general `[T; N]` does not acquire a safe
`AsBytes` merely because its machine layout is contiguous. Byte reinterpretation
requires the existing layout/initialization/padding/provenance proof and must
not expose uninitialized padding.

Default Buk array layout is InternalAbi, not a stable foreign ABI. In an
explicit supported C representation, `[T; N]` may realize a fixed C array only
when T and the containing shape satisfy `CAbiSafe` and target layout evidence.
Buk never performs C array-to-pointer decay in ordinary source. Raw C parameters
whose C type adjusts to a pointer remain pointers in the exact Raw model.

## Projection, diagnostics, and optimization

Public `.bki` type identity for `[T; N]` includes the canonical element type and
normalized const N. API diff treats either change as a type/contract change.
Target overlays carry realized layout where required; ordinary public semantic
identity is target-neutral when T/N are.

Diagnostics distinguish malformed array type/literal syntax, non-const or
non-usize N, count mismatch, empty-literal inference failure, non-Copy repeat,
layout overflow/unsupported T, checked bounds, illegal element Take, unresolved
resource partial initialization, inline-backing relocation with a live view,
SmallList capacity, and accidental `Array[T,N]` legacy spelling.

Optimization may erase proven bounds checks, scalarize small arrays, vectorize
Span/array loops, eliminate zero-sized storage, and specialize exact-N algorithms
only when semantics are preserved. It may not turn SmallList overflow into a
heap fallback, silently grow OwnedArray, elide resource dispositions, or infer C
ABI from the internal fixed-array layout.

## Range values and slice expressions

Range values and slices are implemented (ledger row `lang.range-values-slices`).
Range[T] stores Start/End for a half-open interval; RangeInclusive[T] stores
Start/Last. They are Copy when T is Copy and are separate from iterator state.
The initial consumer is the admitted integer subset, including usize indices.

Both endpoint forms evaluate each endpoint once, left to right, and use the
existing delayed integer inference. Incomparable/mismatched endpoint types
diagnose. End below Start denotes an empty value interval. Contains/IsEmpty
are ordinary pure operations; TryLength returns Option[usize] so a full inclusive
domain cannot overflow a claimed infallible cardinality.

In index position, [start..end], [..end], [start..] and [..] classify through the
existing neutral brackets into the one slice operation. The initial slice forms
are half-open only. Omitted bounds mean the first index/current Count, without
introducing RangeFrom/RangeTo/RangeFull types. Count/source/endpoints are observed
once in source order under ordinary place reservation. Invalid bounds, including
start greater than end, Panic; the empty-value-range rule does not make invalid
slices legal. Inclusive slicing is not admitted by this amendment.

Shared slicing is the default even from a mutable binding. An exclusive result
requires explicit Change use and ordinary MutableSpan authority, backing,
invalidation and disjointness proof. Native [T; N], Span/MutableSpan and admitted
contiguous owners reuse the same route. No allocation, implicit cloning,
compatibility array type or separate alias checker is introduced.
