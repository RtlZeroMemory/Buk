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
exact-conformance devirtualization, and simple proven bounds; fusion,
nontrivial allocator specialization, vector plans, and parallel plans wait for
measured pressure.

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
