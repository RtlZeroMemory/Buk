# Optimization Doctrine

This document owns optimization law and the semantic-MIR/LLVM division.

Optimizations consume typed facts, never token spelling, names, or shape
guesses. HIR/MIR verifiers own preconditions. LLVM promises require fresh
verifier proofs. Optimized builds preserve safe semantics. Missing proof keeps
correct behavior and may report an exact blocker.

Semantic MIR owns transformations LLVM cannot reconstruct: concrete
dispatch/callables, allocator/storage and automatic StorageReclaim, semantic
MustDrop cleanup, iterator fusion, typed failure, Direct execution, and
Buk-specific bounds/provenance/ownership. Early work prioritizes Direct-await
erasure, trivial reclaim/cleanup removal, failure folding, dead transfers,
exact-conformance devirtualization, and simple proven bounds. The
[generated-program performance plan](../roadmap/generated-program-performance-plan.md)
schedules the ordinary LLVM pipeline and verified-fact bridge first, then
bounded benchmark campaigns for fusion, storage, checks, ABI and vectors.
Measured pressure is a selection gate, not an indefinite postponement: each
campaign has concrete workloads, experiments and acceptance. Parallel plans
still require their actual Runtime/partition consumer.

Buk owns semantic vector candidate recognition, legality proofs, vector/tail
plans, Primitive operations, and blockers. LLVM may additionally vectorize
remaining scalar IR and owns machine legalization plus general inlining, SCCP,
GVN, LICM, scheduling, register allocation, and instruction selection. Buk does
not build a second general optimizer or claim LLVM accidents as Buk proof.

Proof facts name producer, subjects, MIR/storage generation, and dependencies.
Passes declare preserved/invalidated families; stale facts are dropped or
recomputed. Only CodegenReady reaches planning.

Reports identify transformation/location, proof inputs, imports, semantic
before/after, invalidated facts, nearby blockers, and cost/code-size decision.

Bounds, overflow, cleanup, failure, allocation, cancellation, and suspension
cannot disappear without equivalent-behavior proof. Unsafe/foreign boundaries
invalidate facts they do not explicitly preserve.

The goal is leading measured generated-program performance without a weaker
release safety mode. Competitor rankings, universal speedups and architectural
exclusivity are not facts. Compare equal algorithms, storage/allocator choices,
arithmetic/float/error/cleanup semantics and deployment targets, retaining losses
and size/memory/compile-cost tradeoffs. Compiler throughput is a separate metric.

Existing semantic facts do not automatically imply LLVM attributes. The
[proof mapping rules](analyses-proofs.md#llvm-fact-admission) distinguish
allocation from deallocation, source execution from synchronization/termination,
and source exits from machine exits. ABI strategy, aggressive target features,
TBAA, checkfree/tail syntax and default LTO are not ratified by an optimization
wish list. See the [assessed proposals](../roadmap/history/fable-performance-reassessment-2026-09-16.md).
