# F# Compiler Host

This document owns the compiler host, physical projects, file ordering, and
host error/performance discipline. Source style is owned by
[F# standards](../development/fsharp-code-standards.md).

The Buk compiler host is specified in F#. The repository pins its .NET SDK when
implementation starts; host versions are toolchain policy, not language
semantics.

| Project | Owner |
| --- | --- |
| Buk.Base | typed IDs, hashes, shared primitives |
| Buk.SourceSyntax | immutable text, line maps, lexer, lossless tree, parser, recovery |
| Buk.Project | manifests, modules, imports, targets |
| Buk.Semantics | query executor, symbols/types/binding, autonomous HIR, analysis, projection, diagnostics, and logical Meta/FFI owners |
| Buk.Mir | phase MIR, relation solving, and verifiers |
| Buk.Codegen | ABI/layout/runtime/codegen-unit plans and object orchestration |
| Buk.Backend.Llvm | LLVMSharp translation |
| Buk.Compiler | workspace/compiler services plus CLI/LSP terminal adapters |

A project exists only for a real dependency firewall; empty future projects are
forbidden.

Logical modules remain `Query`, `HIR`, `Analysis`, `Projection`, `Meta`, `FFI`,
`ABI`, `Diagnostics`, services, and CLI. They preserve the documented owner and
dependency boundaries even while physically colocated. Physical extraction is
allowed only after measured build, reuse, deployment, or dependency pressure.

Buk.Mir owns the CFG representation and verification. The logical Analysis
module derives facts over that immutable model and never creates a competing
control-flow IR.

Stable generated-input and semantic-view contracts live in Buk.Semantics.
The logical Meta owner depends on Query, semantic contracts, and HIR;
Buk.Compiler orchestrates PreBind -> Hir -> Meta -> FinalBind. Binding and HIR
never depend on the evaluator implementation. The logical FFI owner emits
ordinary generated Buk and semantic views; it cannot emit HIR,
MIR, LLVM, or bypass the frontend.

Within a project, files order IDs/primitives, immutable models, genuinely
shared boundaries, algorithms, verification, and assembly. Earlier files
cannot depend on later files. Recursive modules require a focused proof that
the domain is irreducibly recursive.

DUs model cases/phases, records carry facts/results, modules own behavior, and
typed IDs hide representation. Arrays and standard mutable collections serve
compiler algorithms. Mutation is local.

Source errors, unsupported cases, cancellation, capacity, infrastructure, and
invariants stay distinct. Exceptions are reserved for broken invariants or
exceptional host/tool failures and are classified at the owner boundary.

Warnings are errors. Builds are deterministic. Struct conversion, ValueOption,
pooling, unsafe, SIMD, and aggressive inline require a measured hot path.

Repository policy pins stable .NET SDK 10.0.303 and `net10.0`, with no preview
language features. NS-001 reserves the tested backend pair LLVMSharp 20.1.2,
LLVMSharp.Interop 20.1.2, and exact libLLVM 20.1.2. Only Buk.Backend.Llvm may
reference those packages; central package versions and lock state arrive with
the first real backend project. ClangSharp remains absent until the later FFI
slice.
