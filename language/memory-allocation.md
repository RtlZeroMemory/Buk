# Buk Memory, Allocation, and Storage

This document owns storage families, allocator capabilities, storage identity,
in:, into:, lexical storage, captured storage, arenas, scratch, fixed storage,
pools, and raw allocation.

Buk has no collector, implicit global allocator, hidden heap syntax, hidden
bounded-storage fallback, or allocator type parameter on ordinary collections.

A storage owner owns lifetime and backing. Allocator is a non-owning capability
over one policy. An allocating value captures its policy for future growth and
final `StorageReclaim`. Every allocation retains owner, region/generation,
policy, backing, operations, and crossing identity.

The compiler-owned captured representation is conceptually
`CapturedCapabilityRef[I]`: provider/context reference, verified operation table
or equivalent static plan, storage/backing lifetime relation, statically known
provider identity, and applicable crossing/affinity. Capture implies no heap
allocation. Static provider specialization may erase indirect dispatch, but
runtime instances, addresses, and Arena identities are not specialization keys
unless ordinary const rules prove them constant. This representation is not an
ambient lookup, provider graph, or dependency-injection mechanism.

The public storage families are:

- System for explicit process-root ownership;
- Arena for grouped regional lifetime;
- bounded lexical Scratch;
- Fixed/caller storage;
- Pool[T]/Handle[T] for stable generational identity.

Bump, slab, page, and size-class algorithms are not public families unless they
introduce a distinct ownership model.

New ownership uses in:

    let users = List[User].Create(capacity: 64, in: arena);

Omitted storage is legal only when the callee declares `in storage: Allocator`
and the caller has one StorageDestination parameter to forward, or when the
operation is fixed and nonallocating and therefore has no storage slot. It never
selects System implicitly.

Only the caller's one StorageDestination is omission-eligible. Ordinary
allocator locals, auxiliary parameters, imports, globals, and factories are
never implicit candidates. Explicit `in: allocatorValue` may select any
compatible allocator value and suppresses forwarding.

Existing destination uses into:

    Hex.Encode(bytes, into: output);

A repeated-allocation boundary declares `in storage: Allocator`. Forwarding is
deterministic, contract-visible, and explainable. Explicit `in:` overrides it.
Collections capture storage once; Add and Reserve do not request it again.

Arena supports bounded reservation, child regions, reset, mark/rewind, and
drop. Parent release invalidates every child and descendant generation; child
release invalidates only that child and its descendants. A mark is bound to
one arena/generation. Rewind invalidates all
post-mark dependents and is rejected while loans, obligations, or operations
require them.

Reset advances the Arena generation, invalidates every allocation, mark, child,
and descendant in the prior generation, and is rejected while a loan,
obligation, pending operation, or Shared/Weak claim requires that generation.

Scratch has fixed semantics: compile-time capacity, lexical lifetime, no
external allocator, no System fallback, no escape, no await crossing, and Panic
on capacity invariant violation. Its frozen block spelling accepts a
compile-time capacity expression:

    scratch 8192 as temp {
        BuildTemporaryData(in: temp);
    }

    scratch ScratchCapacity as temp {
        BuildTemporaryData(in: temp);
    }

The named allocator is explicit at each `in:` use and never becomes an implicit
`StorageDestination` candidate. Usable capacity excludes region metadata but
includes alignment padding. Reclaim is monotonic within one entry; leaving and
re-entering the lexical block resets the reservation.

`noalloc` permits this compiler-owned bounded reservation itself, inline value
storage, closure environments whose storage is already supplied, and ordinary
reclaim. It still rejects every allocator `Allocate` or `Resize`, including an
operation explicitly routed through a Scratch allocator. Inline means storage
within its semantic owner, not a promise that an optimizer emits one native
stack-frame slot. Native stack exhaustion is environmental fatal exhaustion:
there is no heap fallback and no controlled-Panic cleanup guarantee.

Storage explanation reports target layouts for known locals, temporary
environments, ABI values, and the usable bytes of each lexical Scratch
reservation. These are semantic bytes for one activation, not exact optimized
machine-frame bytes or total call-stack depth. Recursive depth, foreign
implementation storage, and unknown layouts remain explicitly unknown. A
bounded Scratch local in a loop denotes one reusable reservation that resets on
each lexical entry; it does not accumulate a new reservation per iteration.

Recoverable variable-sized temporary work uses Arena or another explicit owner.

Pool handles carry pool, slot, and generation identity. Remove returns
Option[T] and transfers ownership; stale or wrong-pool lookup returns None.

Normal code uses String, collections, OwnedArray, Box where needed, arenas,
buffers, and pools. Raw Layout/allocate/resize/free belongs to advanced
Std.Memory and unsafe implementation code. Specialization may erase abstract
allocator dispatch but must preserve failure, backing, invalidation, and
ownership.

The compiler owns a typed, non-source-spellable machine-address primitive for
authenticated view and contiguous-storage lowering. It flows through HIR, MIR,
LayoutPlan, AbiPlan, and LLVM pointer representation, and cannot be forged from
`usize`. This is internal machinery, not the public Raw/FFI pointer family.

Retained callback contexts and CString conversions name stable storage. A
foreign allocator/free pair is treaty truth, not an interchangeable Allocator.
Retention of arena/scratch-backed pointers participates in normal backing rules;
scratch cannot escape and arena invalidation is blocked while retained.

Builders capture `in:` growth storage; Build transfers the same backing identity
and StorageReclaim plan into the result without copy/allocation. String.Format,
Unicode materialization, semantic text keys, Collator creation, and localized
owned output name `in:` storage. Existing sinks use direct methods or `into:`;
direct interpolation owns no temporary String allocation.

The one caller-selected forwarding destination is declared as:

```buk
func Build(
    source: Source,
    in storage: Allocator,
): Artifact fails BuildError;
```

- `StorageDestination` is a distinct parameter role from ordinary parameters and
  `UsingCapability`;
- Allocator is no longer eligible for generic lexical `using`;
- a callee destination may be omitted only by forwarding the caller's one
  StorageDestination;
- ordinary allocator locals/parameters/imports/globals are never implicit
  candidates;
- explicit `in: allocatorValue` may select any compatible allocator value and
  suppresses forwarding;
- auxiliary allocator domains remain ordinary explicit parameters;
- at most one default forwarded destination exists per function;
- binding inserts the ordinary allocator argument before verified HIR/MIR;
- `.bki` projects the destination parameter role and source-free callers apply
  the same rule;
- owner capture, allocator specialization, runtime allocator instances,
  backing/invalidation, allocation failure, and StorageReclaim are unchanged;
- no System/default allocator is synthesized;
- the replaced allocator-specific `using` path has no compatibility alias.

## Recursive storage and the native stack

StorageReclaim of a [recursive structure](types.md#recursive-types) walks every
owned allocation, so its cost is linear in their number, even for grouped Arena
or Scratch backing whose per-allocation reclaim is a no-op
([ownership](ownership.md#storagereclaim-of-recursive-owners)). Its native
stack use follows this model:
- **Visit order.** Within one node, the reclaim visits the recursive owners in a
  depth-first pre-order over the node's inline representation: struct fields in
  declaration order, the fields of the active union case, and the elements of a
  fixed array, `SmallList`, `List` or `OwnedArray` in index order, at that
  member's position.
- **Occupied owners.** An owner is *occupied* when it is in the active union
  case and is a `Box` with a payload, or a `List` or `OwnedArray` whose
  remaining count, from its cursor, is greater than zero. An allocated but empty
  collection, reserved or drained, is not occupied; its backing is reclaimed on
  the spot.
- **Iteration and recursion.** The reclaim follows the last occupied owner in
  that order iteratively, in constant native stack, and reclaims every other
  occupied owner through bounded native recursion. The stack used is
  proportional to the largest number of non-last occupied owners on any
  root-to-leaf path. Singly linked lists, cons lists, degenerate binary trees in
  either direction, chains whose nodes also hold empty child collections, and
  trees whose deep branch is the last child are reclaimed in constant stack.
- An implementation may use less stack, for example by pointer reversal; it
  may never use more.

Stack exhaustion stays environmental fatal exhaustion, as for any deep
recursion. A program that holds adversarially deep structures whose depth runs
through a non-last owner dismantles them explicitly before scope exit: it moves
the deep children out with `IntoInner` in a loop, so that no pending reclaim
remains on the stack.

Derived `Eq`, `Hash` and `Ord` ([derivation](derivation.md#recursive-targets))
are ordinary recursive code: the native stack grows with the compared depth, at
one or two frames per level, and each frame holds copies of both operands. They
are guaranteed to a depth of 150 levels for nodes of up to 128 bytes, mutually
recursive types included, on a 1 MiB main-thread stack under the default build
profile. An implementation may support more. Deeper structures are compared by
explicit code rather than a derived conformance.

## Declaration spelling migration

CORE-DECLARATIONS-001 changed the StorageDestination declaration spelling from
`in: Allocator storage` to `in storage: Allocator`. Call-site `in:`
and `into:`, captured storage identity, allocation effects, unique forwarding
and auxiliary allocator rules are unchanged. This is a role-bearing parameter,
not a new passing mode or allocator-specific using resolution.
