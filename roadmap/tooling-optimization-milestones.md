# Tooling and Optimization Milestones

This document owns delivery order for services, incrementality, semantic
optimization, LLVM policy, and performance evidence.

From Native Spine provide production-query emit hir/mir/llvm/asm and stable
diagnostics. Then add explain failure, allocation, storage, borrow, execution,
specialization, and optimization in semantic dependency order.

Formatter is lossless/idempotent/recovery-safe. Docs consume .bki and compile
examples. LSP incrementally adds diagnostics, hover, navigation, completion,
signature help, rename, semantic tokens, impact, and explain over immutable
snapshots.

Incremental maturity starts with snapshot-local dense IDs and separately
defined deterministic stable cache keys, real dependency edges, cutoff, cycles,
cancellation, and atomic publication. Persistence later rehydrates products
into fresh snapshot IDs and rejects corruption or cohort/schema/toolchain/target
mismatch.

Semantic passes land only with facts: Direct-await erasure, trivial
StorageReclaim/cleanup elimination, typed-failure folding, dead transfer,
exact-conformance devirtualization, and proven bounds. Iterator fusion,
nontrivial allocator specialization, semantic vector and parallel planning wait
for benchmarks. Every pass declares proof lifecycle.

Only verifier facts produce LLVM noalias/nonnull/inbounds/nsw/nuw/range/
read-write/branch promises. LLVM owns general machine optimization.

SIMD matures scalar-first: portable logical Simd/Mask conformance and safe
tails, specialized-MIR proof plans and explanations, split/scalar fallback,
then hardware-exercised ISA modules with explicit feature guards. Automatic
multiversion syntax remains deferred until measured demand.

Performance maturity adds representative compiler/application benchmarks,
allocation/frame/query/code-size reports, LTO, PGO, and measured SIMD.
Profile before low-level F# changes. Claims bind toolchain, platform, input,
variance, and binary identity.

Concurrency tooling lands typed crossing/scope/guard/channel/atomic/deadline
relations and explain maps before lock-order cycle composition and explicit
parallel plans. Parallel performance claims require sequential semantic
equivalence, explicit capacity/storage, drain evidence, ordered/unordered
reduction identity, contention/allocation reports, and no ambient worker count.
