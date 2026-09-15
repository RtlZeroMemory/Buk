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

Omitted storage is legal only when the callee declares `in: Allocator storage`
and the caller has one StorageDestination parameter to forward, or when the
operation is fixed and nonallocating and therefore has no storage slot. It never
selects System implicitly.

Only the caller's one StorageDestination is omission-eligible. Ordinary
allocator locals, auxiliary parameters, imports, globals, and factories are
never implicit candidates. Explicit `in: allocatorValue` may select any
compatible allocator value and suppresses forwarding.

Existing destination uses into:

    Hex.Encode(bytes, into: output);

A repeated-allocation boundary declares `in: Allocator storage`. Forwarding is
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
    Source source,
    in: Allocator storage,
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

## Declaration spelling migration

CORE-DECLARATIONS-001 changes the StorageDestination declaration spelling from
`in: Allocator storage` to `in storage: Allocator` in S12. Call-site `in:`
and `into:`, captured storage identity, allocation effects, unique forwarding
and auxiliary allocator rules are unchanged. This is a role-bearing parameter,
not a new passing mode or allocator-specific using resolution.
[Current versus target syntax](../roadmap/name-first-declarations-plan.md)
remains explicit until the atomic migration publishes.
