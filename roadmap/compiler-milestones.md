# Compiler Milestones

This document owns compiler delivery order and acceptance.

Foundation begins with roughly eight physical F# assemblies: `Buk.Base`,
`Buk.SourceSyntax`, `Buk.Project`, `Buk.Semantics`, `Buk.Mir`, `Buk.Codegen`,
`Buk.Backend.Llvm`, and `Buk.Compiler`. Query, HIR, Analysis, Projection, Meta,
FFI, ABI, and Diagnostics remain distinct logical owners inside that acyclic
DAG; split another assembly only after measured build/ownership pressure.
Foundation also creates typed IDs, immutable sources, a serial in-memory query
executor with real edges/cycles/cancellation/cutoff, diagnostics, toolchain
discovery, the LLVMSharp firewall, validation entry, and machine truth.

Native Spine compiles one real package rooted by `buk.toml` and
`src/main.buk`; it does not expose a file-to-LLVM route. The source is:

    module Main;

    export func Main(): i32
    {
        return 42;
    }

through lossless syntax, semantic context, autonomous HIR, every verified MIR
phase, ABI/layout, LLVM, object, link, run. Evidence covers recovery,
diagnostics, IR goldens/adversaries, verifier, native run, and query identity.

Algebraic Core delivers complete slices: products, tag-only sums, payloads,
match, is, match-arm conditions, ordinary CFG refinement after diverging
branches, Never, Option/Result. Each includes projection, layout/native, and
negatives. Standalone guard is not a language production.

Ownership/Failure/Memory delivers passing/transfers, automatic StorageReclaim,
semantic MustDrop/use, explicit graceful finalization, typed failure, complete
fallible-Take disposition, captured capability representation, provenance,
relations, arena/storage identity, cleanup/failure MIR, diagnostics, and explain.
The useful-core memory/collection lane also delivers the compiler-known native
`[T; N]` structural type and literals, const-N identity/layout, checked element
places, inline-backing relocation facts, partial-init ownership verification,
Span/Iterator integration, and the runtime support needed by SmallList and
OwnedArray. It does not introduce a nominal `Array[T,N]` compatibility owner.

Packages/Generics/Interfaces delivers dependency/native graph resolution,
target-aware LinkPlan, authenticated logical `.bki` bundle generation/import,
stable cache keys, lazy relation/generic/target/tooling companions,
square-bracket generic identity plus dedicated structural `[T; N]` identity,
coherent nominal conformance with exact inherent-member binding, source-free
compilation, API diff, and hostile-import rejection. Source-free array identity
carries canonical T and normalized N rather than source alias spelling.

Typed Metaprogramming is staged over one evaluator: const evaluation, then
compiler-known derives, typed metadata, restricted user derive over TypeView,
typed quote/expand and general meta, and finally ProgramView, artifacts, and
cross-package meta executables. Each admitted stage uses typed generated-input
admission at the common semantic boundary without reparsing, with the matching
authority, budgets, diagnostics, provenance, HIR erasure, and deterministic
invalidation. Later stages are not prerequisites for earlier ones.

Unsafe/C Interop delivers reasoned unsafe and trusted authority, C declarations
and call conventions, Clang-based import/oracle evidence, bindgen normalization,
Smart FFI treaties, resource/callback ownership, Raw bindgen source admission
through the ordinary syntax frontend,
HIR/MIR/projection, ABI/layout/header emission, LLVM lowering, diagnostics, and
native cross-language validation. It adds no second backend. Native `[T; N]`
participates in C layout only through explicit CAbiSafe/classifier evidence and
does not inherit C array-to-pointer decay.

Callables/iteration delivers function pointers, nonescaping/escaping/scoped
closures, kinds, provenance, iterators/adapters, and fusion-ready facts. Native
arrays, SmallList, OwnedArray, and List use the same Iterator relation doctrine;
no collection-specific iterator protocol is added.

Runtime lowering delivers execution inference, await, frames, scopes/children,
Operation, cancellation/drain/select, services, crossing, IO, and Direct
erasure with zero-link Direct evidence.

Service maturity completes snapshot-isolated formatter, LSP, docs, explain,
debug maps, and persistent query reuse without alternate semantics.
