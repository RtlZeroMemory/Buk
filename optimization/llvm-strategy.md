# LLVM Strategy

This document owns LLVM optimization policy, profiles, LTO/PGO sequencing,
remarks, and evidence. Backend mechanics are in
[compiler LLVM](../compiler/llvm-backend.md).

Buk supplies CodegenReady MIR, plans, and proven attributes. LLVM supplies
general optimization and machine lowering.

Profiles select pass pipeline, debug fidelity, remarks, emission, codegen-unit
policy, LTO, and PGO. Exact pass strings are pinned toolchain policy. A profile
cannot change safe semantics. Every selection contributes to CodegenIdentity.

Introduce normal link/LTO with equivalence proof, then measured ThinLTO once
codegen/cache tradeoffs are understood, then PGO with workload/provenance,
stale-profile rejection, and deterministic non-PGO behavior. No input is
ambient.

LLVM remarks join Buk reports where identities allow. They explain LLVM
behavior but never prove Buk safety.

Machine vectorization/legalization consumes Buk vector plans and may optimize
remaining scalar loops, but cannot infer checked-to-wrapping arithmetic,
fast-math, speculative tail access, alignment, aliasing, or ISA authorization.
Logical vectors may split/scalarize without semantic change.

Evidence binds source/workload, target/toolchain/profile, Buk report, optimized
LLVM/remarks, assembly when relevant, size, correctness/native run, benchmark
environment, and result. Unused or losing permanent variants are removed.
