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

Omitted storage is legal only when the callee declares `using Allocator
storage` and the general lexical `using` rule selects exactly one directly
satisfying caller binding, or when the operation is fixed and nonallocating and
therefore has no storage slot. It never selects System implicitly.

Only the callee's declared storage slot is omission-eligible. Same-name lexical
shadowing applies normally; multiple visible different-name candidates
diagnose, and imports/globals/factories never create implicit allocator
candidates. Explicit `in:` or the formal label supplies the ordinary argument
and suppresses lookup.

Existing destination uses into:

    Hex.Encode(bytes, into: output);

A repeated-allocation boundary may accept `using Allocator storage`. Resolution
is deterministic, contract-visible, and explainable. Explicit in: overrides it.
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

    scratch 8192
    {
        ...
    }

    scratch ScratchCapacity
    {
        ...
    }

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

## Design-cemented post-Phase-5 source migration

The semantic model above remains unchanged, but its allocator-forwarding source
surface is replaced by the mandatory Phase-5R migration in
[source-ergonomics.md](source-ergonomics.md).

Final source declares the one caller-selected forwarding destination as:

```buk
func Build(
    Source source,
    in: Allocator storage,
): Artifact fails BuildError;
```

After migration:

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
- the old `using Allocator storage` source path is deleted with no compatibility
  alias after Phase 5R.

The current `using Allocator storage` paragraphs above remain an explicit record
of the Phase-2/Phase-5 executable surface until the in-flight Phase-5 goal closes;
they are not the source contract for Phase 6 or later. Phase 5R must rewrite
this owner to contain only the final StorageDestination path once implementation
migration is complete.
