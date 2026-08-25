# LLVM Backend

This document owns the LLVMSharp firewall, translation, verification, emission,
and the permitted native mechanics boundary.

    MirBody[CodegenReady]
      + AbiPlan + LayoutPlan + RuntimePrimitivePlan
      -> Buk.Backend.Llvm
      -> LLVMSharp
      -> LLVM

LLVMSharp types never leave Buk.Backend.Llvm. Source, syntax, semantics, HIR,
services, and adapters cannot import LLVMSharp.

The backend creates modules/functions/blocks/values/debug locations, translates
verified primitive MIR, applies explicit plans, emits proof-backed
attributes/metadata, invokes verification and profile-selected passes, and
emits object, assembly, or inspection LLVM.

It does not resolve names/types, choose failure behavior, elaborate cleanup,
lower async semantics, rediscover allocators, or infer aliasing from shapes.

It never sees HKT witnesses, iterator adapters, Collect semantics, callables,
derives, or meta execution: specialization and primitive lowering have already
proved and erased those semantic forms.

Noalias, nonnull, dereferenceable, inbounds, nsw/nuw, range, alignment,
read/write, and branch promises require fresh verifier-owned facts. LLVM
verification alone does not prove Buk semantics.

Buk MIR owns semantic vector plans, including transformations that depend on
facts not faithfully represented in ordinary LLVM IR and any promised
target/guard/fallback plan. LLVM may ordinary-vectorize truthful remaining
scalar IR and owns general inlining, SCCP, GVN, LICM, vector legalization/
splitting/scalarization, scheduling, register allocation, instruction
selection, and faithful machine combines. It cannot invent arithmetic,
fast-math, alias, alignment, range, tail-safety, or ISA facts, nor claim an LLVM
choice as a Buk semantic plan or canonical explanation.

A tiny Buk.Native.LlvmBridge is permitted only after an actual LLVMSharp gap is
demonstrated. Until then it does not exist. A bridge may expose mechanics but
cannot know Buk typed IDs, HIR/MIR semantics, failure, ownership, ABI/layout, or
optimization policy.

Object emission is normal. Text LLVM/assembly are inspection artifacts, never
fallbacks. Toolchain failures remain infrastructure results.

Buk.Backend.Llvm emits objects only. The terminal linker adapter mechanically
executes the verified LinkPlan and the packager executes RuntimePackagePlan;
neither searches for libraries, reorders/deduplicates inputs, interprets FFI
annotations, or creates another native-dependency model.

Extern calls, callbacks, exports, aggregates, and libraries consume explicit
AbiPlan/LayoutPlan pieces. Clang is an import tool and test oracle only. A
general C emitter, C-source backend, transpile-to-C production route, or
alternate native codegen path is forbidden.

Vector lowering consumes typed logical lane/mask/arithmetic modes, full/partial
extent, gather/scatter atomicity, shuffle/reduction order, alignment, target
requirements, and fallback plans. It may split across registers or scalarize.
ISA mapping uses per-function/region feature facts; no inlining/hoisting/merge
moves an instruction outside its verified baseline or runtime guard. LLVM
cannot introduce fast math or wrapping semantics absent from MIR.

Thread, lock, channel, Once, runtime-completion, and atomic lowering consumes
verified synchronization/ABI plans. Every Buk order maps to the exact compatible
LLVM/native order; CodegenReady rejects weaker/stronger accidental substitution,
unsupported representation/alignment, or stale target capability. LLVM cannot
invent happens-before, crossing, lock ownership, timeout clock choice, or
parallel disjointness. Temporal values retain their verified target layout but
their semantic identity never collapses to a generic timestamp.
