# LLVM Strategy

This document owns LLVM optimization policy, profiles, LTO/PGO sequencing,
remarks, and evidence. Backend mechanics are in
[compiler LLVM](../compiler/llvm-backend.md).

Buk supplies CodegenReady MIR, plans, and proven attributes. LLVM supplies
general optimization and machine lowering.

Profiles select pass pipeline, debug fidelity, remarks, emission, codegen-unit
policy, LTO, and PGO. Exact pass strings are pinned toolchain policy. A profile
cannot change safe semantics. Every selection contributes to CodegenIdentity.

The [generated-program plan](../roadmap/generated-program-performance-plan.md)
first delivers an actual ordinary IR pass pipeline and a preserved unoptimized
profile. At the 16 September 2026 source audit, object emission used a generic
CPU, empty features and default machine-codegen level without RunPasses; this
is not a measured claim that the entire compiler behaves like clang O0.
Start from pinned LLVM O2/O3/size pipelines, verify before and after, retain
raw/optimized inspection and remarks, and measure runtime/size/build costs
before choosing defaults. Keep pass policy in the existing plan owner.

CPU/features, data layout, codegen level, relocation/section policy, debug and
instrumentation settings are explicit identities. A native selection resolves
to recorded build inputs. Portable targets retain their admitted deployment
baseline; x86-64-v3 is an explicit stronger target or guarded variant, not a
silent portable default. Feature guards include required OS state. ISA access
does not authorize floating reassociation/contraction or speculative tails.

Introduce normal link/LTO with equivalence proof, then measured ThinLTO once
codegen/cache tradeoffs are understood, then PGO with workload/provenance,
stale-profile rejection, and deterministic non-PGO behavior. No input is
ambient.

Normal linking already exists. ThinLTO/PGO are later mechanisms, not implied by
ordinary LLVM object emission or private linkage. Exports, imported library
symbols and address-taken entries keep their exact linkage/ABI. fastcc/swiftcc
and native Panic unwind are target-aware ABI experiments under AbiPlan, not
global optimization flags or prerequisites to the first pass pipeline.

Cross-package optimizer bodies/bitcode use authenticated lazy implementation
companions with exact LLVM/cohort/target/ABI/profile/private-body identity,
separate from PublicContractHash. The consuming import/link pipeline must
actually use them; merely attaching bitcode does not enable inlining. Reuse
native ThinLTO cache machinery through declared inputs and existing lifetime
rules. Profile use binds training workload and build identities and rejects
stale/mismatched data, with deterministic non-PGO behavior retained.

Bounded byte/text multiversion experiments may precede general multiversion
syntax once proof and hardware gates exist. Keep a correct baseline and remove
losing permanent variants. Later post-link layout or private-layout experiments
also bind exact debug/unwind/tool identities and preserve representation and
backing contracts.

LLVM remarks join Buk reports where identities allow. They explain LLVM
behavior but never prove Buk safety.

Machine vectorization/legalization consumes Buk vector plans and may optimize
remaining scalar loops, but cannot infer checked-to-wrapping arithmetic,
fast-math, speculative tail access, alignment, aliasing, or ISA authorization.
Logical vectors may split/scalarize without semantic change.

Evidence binds source/workload, target/toolchain/profile, Buk report, optimized
LLVM/remarks, assembly when relevant, size, correctness/native run, benchmark
environment, and result. Unused or losing permanent variants are removed.
