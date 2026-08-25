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
