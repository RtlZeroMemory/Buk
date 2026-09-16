# Semantic Specialization

This document owns concrete semantic specialization before primitive lowering.

A specialization key includes canonical body, type/value arguments, selected
conformances/calls, callable/captures, allocator/storage, execution, target and
authorized ModeledTypeLayout facts,
profile/runtime policy, and imported bodies.

Static conformances and callable kinds become direct calls only with identity.
Captures specialize under Look/Copy/Take and escape facts.

An abstract Allocator operation may become concrete System, Arena, Fixed, or
another proven policy, erasing operation-table dispatch for that instance
without changing failure/backing/ownership.

Iterator/callable pipelines fuse only when state, backing, effects, failure,
allocation, capture, and ownership prove equivalence. Materialization remains
visible.

The proof also preserves Item/Error identity, `MergeFailure`, Next call order,
Direct/Suspending join, early-exit residual discharge, CollectError, target
storage, and callable-kind invocation count. HKT constructor variables and type
lambdas are compile-time identities and leave no runtime witnesses.

Typed failure conversions/impossible edges may fold while semantic
continuations remain. Logical cleanup may simplify only when an owner
transferred, never armed, or needs no cleanup. Direct execution erases await,
frames, cancellation registration, and scheduler interaction.

Body import is allowed only for a named Buk-semantic transform. Each import has
a cost budget, report, and BodyImplementationIdentity edge. General inlining
belongs to LLVM.

Absent proof retains the correct general path and reports a blocker. The
compiler never guesses allocator, dispatch, or execution.

Shared retain/release is effectful unless `SharedClaimElisionProof` proves the
same control block, no escaping claim or intervening strong/weak observation,
no possible final release, and identical overflow and atomic synchronization.

## Measured storage and pipeline campaigns

The [generated-program plan](../roadmap/generated-program-performance-plan.md)
schedules concrete fusion/allocator experiments against the optimized LLVM
baseline. Reuse the existing semantic owner and report a correct non-fire path;
there is no 100% fusion promise for arbitrary effects, suspension or user code.
Specialize by authenticated static provider policy/body, never runtime provider
address or Arena instance. Variant count and instance work use measured budgets.

Escape alone does not authorize heap-to-stack promotion: preserve allocation
failure, provider callbacks/accounting, pointer identity/backing, alignment,
bounded stack use and cleanup timing. Similarly, an exact Iterator count does
not by itself authorize eager capacity allocation before callbacks or Next.
Exact-capacity Collect must preserve the target's capacity/error and observable
allocation/iteration order, including empty and failing paths.

Arena-backed outer storage does not prove every nested owner has no-op reclaim.
Retain nested provider policies, semantic payload discharge, claim/generation
accounting and reset invalidation. Grow-last-allocation is a provider-specific
optimization only with actual last-allocation, capacity/alignment, preservation
and invalidator proof; it grants no wider source authority.

Non-atomic Shared/Weak operations remain a candidate until complete control-block
confinement is proved across all strong/weak claims, Upgrade, foreign escape,
thread transfer and suspension/resume. NoSend on the payload or absence of a
single observed Send call is insufficient. Preserve overflow, synchronization,
weak observations and final cleanup; never mix plain and atomic accesses to a
concurrently reachable counter. Pair elision retains the existing proof above.
