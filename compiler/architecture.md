# Compiler Architecture

This document owns the compiler pipeline, layer boundaries, project direction,
and one-owner rules.

The accepted [CORE-ARCH-001 refactor plan](../roadmap/compiler-modularization/plan.md)
records the owner boundaries and migration sequence from the published b53f2ebc subset.
[Its reconciliation](../roadmap/compiler-modularization/reconciliation.md) and
[declaration-completion contract](../roadmap/compiler-modularization/declaration-completion.md)
define the source and declaration-completion contracts. The architecture ledger
distinguishes actual owners from planned capabilities; moving an owner does not
complete those later capabilities. Every production file/module and difficult
algorithm follows the maintainer documentation required by
[the F# standard](../development/fsharp-code-standards.md).

The [trusted base](trusted-base.md) inventories the owners and platform that
safety verdicts rest on without an independent check, and the Production,
Paranoid and Shadow verification contract.

The authoritative compiler is an F# library/service core. CLI, LSP, formatter,
docs, debugger, explain, maps, and tests are adapters over the same facts.

    WorkspaceSnapshot
      -> Query Engine
      -> Source / Lexer / Lossless Syntax
      -> package/native manifest resolution
      -> declaration headers and demand-driven fact completion
      -> ordinary Binding and Typechecking (per function)
         <-> driver requests: verified per-function MIR -> Meta evaluator
         <-> generated Code through ordinary input admission
      -> autonomous HirBody
      -> VerifyHIR
      -> MirBody[SemanticGeneric]
      -> MirBody[Instantiated]
      -> MirBody[Specialized]
      -> MirBody[Primitive]
      -> MirBody[CodegenReady]
      -> ABI / Layout / Runtime plans
      -> LLVMSharp
      -> LLVM verifier and passes
      -> object and linker

The Meta portion is accepted target architecture, not a claim about today's
bounded scalar evaluator. Const evaluation and generation are requests made
during ordinary typing; the driver supplies dependency-closed verified MIR
through a dependency-neutral request contract. The one fact-completion DAG
distinguishes source headers, generated declarations, checked conformance proofs
and final body facts. Cycles diagnose rather than exposing partial answers.
Generated Code re-enters the ordinary binder and verifier. Evaluator admission
does not grant native CodegenReady: the runtime pipeline below it retains every
phase check. There is no second HIR interpreter, plugin binder or runtime Meta IR.
The detailed contract and feasibility gate are in [meta evaluation](meta-evaluation.md).

C header import is a declared build input to Clang semantic import and the
typed FFI model. It emits inspectable Raw Buk source, which enters this same
Source/Lexer/Syntax path. Treaty/meta safe wrappers and C-export adapters enter
the same generated-input boundary. Clang never produces HIR/MIR/native code.

The first executable uses this path. A phase may initially be an identity
transition, but no parser-to-LLVM, AST-to-LLVM, interpreter-authority, fake IR,
or backend semantic recovery route exists.

Native Spine begins with one host target and the real source-to-object path.
The query engine, diagnostics, HIR/MIR verification, ABI planning, and LLVM
admission are active from that first slice, although the executor may be
serial/in-memory and Instantiated/Specialized may initially be identity-like.
Current owner status is in the architecture ledger: HKT, sealed specialization
and Raw FFI have actual owners; broader runtime/concurrency remains incomplete.
MetaExecutable import, persistent cache and Smart FFI wrapper automation remain
later capabilities. This pipeline is not a universal implementation claim.

Production has one source/package loader, lexer/parser, semantic context and
binder, HIR lowerer, MIR schema, borrow solver, projector, query executor,
ABI/layout planner, LLVM backend, and diagnostic model.
Within the existing assemblies, semantic records/signature/entry policy,
projection contracts/codec/API diff, MIR model/transforms/borrow/pipeline,
compiler session/trusted Std/semantic services/canonical fixes, and LLVM model/
lowering/module emission are separate file owners.
`status/compiler-architecture.json` marks each owner as actual or planned.

The current Codegen file owners separate raw models, layout and cleanup
dependencies, native-thread ABI facts, physical ABI planning, executable runtime
program construction, independent runtime-program verification, and runtime-plan
assembly. `Codegen.fsi`/`Codegen.fs` expose `Abi.plan`, exact-plan verification and
opaque `VerifiedCodegenUnit` admission. LLVM's public adapter admits the raw unit;
`EmissionPlan` seals native partition membership and checks the complete object
set's cleanup work, and `NativeObjects` holds the immutable ordered object set.
`LlvmLowering` composes the native workers for one partition and `LlvmModule`
owns native module and object-emission lifetimes. Module/type tables, function state and helper caches
remain distinct records in `LlvmState`.

`LinkPlanModel.fs` owns resolved link-input and runtime-package records. The raw
`LinkPlan` record is co-located with its same-named module in `LinkPlan.fsi` and
`LinkPlan.fs`, which also hide `VerifiedLinkPlan` construction. `CompilationHost`
performs host library discovery; Codegen constructs canonical arguments and
verifies the supplied observations before `NativeBuild` launches the linker and
copies runtime payloads. See [ABI/layout](abi-layout.md) and
[LLVM backend](llvm-backend.md) for the current admission and lifetime mechanics.

Async state-machine lowering and the bounded RuntimeHost owner are actual;
broader Runtime, Meta, globalization, SIMD, and parallel owners remain incomplete
and are not production claims.
The package loader also owns one target-resolved native dependency graph;
Codegen owns one typed LinkPlan/RuntimePackagePlan and the terminal linker or
packager only executes those plans. FFI and bindgen attach symbols to that
identity but never resolve libraries independently.
Every LinkPlan and RuntimePackagePlan passes its adversarial verifier before a
terminal adapter may consume it.

## Dependency direction

The physical assemblies remain deliberately collapsed to `Buk.Base`,
`Buk.SourceSyntax`, `Buk.Project`, `Buk.Semantics`, `Buk.Mir`, `Buk.Codegen`,
`Buk.Backend.Llvm`, and `Buk.Compiler`. Query, HIR, Analysis, Projection,
ABI, Diagnostics, services, and CLI remain distinct logical modules and owners
inside those assemblies. FFI and the bounded scalar Meta evaluator are actual;
general meta execution remains planned.
A measured dependency or deployment boundary,
not a planned feature name, justifies a later physical split.

Base is lowest. SourceSyntax depends only on Base. Project depends on
SourceSyntax; Semantics owns Query plus binding, HIR, analysis, projection, and
diagnostics, actual FFI and the scalar Meta owner over Project/SourceSyntax.
The accepted general evaluator is a later `Buk.Meta` owner after Mir, integrated
by driver requests rather than a Semantics-to-Mir reference cycle. M1 proves that
dependency and bootstrap boundary; concrete scalar folding moves to the evaluator
after parity while finite symbolic normalization remains in Semantics. Mir
owns CFG and lowering. Codegen consumes verified MIR/analysis and owns ABI and
layout plans. Backend.Llvm depends on Codegen. Compiler assembles services and
terminal CLI/LSP adapters.

Project references and F# file order enforce this direction. Query remains
language-agnostic. Backend cannot import frontend, semantic, or service code.

Syntax preserves source. Binding resolves truth in a query-local typed body.
[HIR](hir.md) is the first durable semantic body. [MIR](mir.md) is the only
legalization/optimization IR. [Projection](projection-interface.md) publishes
contracts. [ABI/layout](abi-layout.md) plans target representation. The
[LLVM backend](llvm-backend.md) translates verified plans.
[FFI import](ffi-bindgen.md) owns only Raw generation, treaty views, and wrapper
receipts; C native calls/exports still converge on the same MIR, plans, and LLVM.

Every durable boundary has an adversarial verifier. Unsupported shapes fail
closed. Retained products are complete-identity keyed, atomically published,
and backed by reclaimable generations.

## Sprint 4 implementation boundary

CompilationDriver is the one phase driver for sessions, roots, source-free
consumers and libraries. File-relative parse, stable declaration/function keys,
canonical diagnostic order, function-local MIR identities, content-addressed
Body products and the MirLowered/Contracts/Verified families are implemented.
The query executor owns both fresh accounting and retained replay, including
nested repair candidates; no certificate or alternate lowering route remains.

The [Sprint 4 record](../roadmap/assessments/perf-identity-001/README.md) names
executed scope and priced carries. HIR remains package-wide; Body dependencies
bind the complete declaration environment; MIR dense/range shifts miss safely;
shared-catalog verification is transient; frozen import-bottom-layer wiring and
per-instance reuse remain later work. MirPhaseChain registers endomorphic passes;
specialize/primitive remain typed phase transitions. Execution was serial.
These limits do not relax authentication, authority, work/capacity or admission.

## Sprint 5 implementation boundary

PERF-PARALLEL-001 makes execution parallel while keeping one route per phase
for every job count; jobs 1 runs the same code.

- `Buk.Base.WorkerBudget` is the single worker owner: one process-wide counting
  ceiling, request widths under it, ordered `Map` dispatch and permit-surrendering
  waits. No other pool, `Parallel.*` dispatch or backend lock exists; the old
  `nativeEmissionGate` is deleted.
- `Buk.Semantics.QueryWorkRecorder` is the single work collector for the query
  executor and every worker. The `QueryExecutor` remains single-threaded and the
  only replay owner.
- Body binding (`BinderNodes.ordinaryBodies`) binds on private forks of the
  frozen declaration layer and merges in header order. MIR dispatches through
  `MirWork.mapCanonical` and hit-only `MirWorkSpeculation.map`; MirPhaseChain
  remains the one registration point for an optimization pass (R73).
- `HirIdentityCatalog` and `HirIdentityRewrite` (Buk.Semantics) are the immutable
  stable-reference boundary and the sole typed raw-HIR identity walker; MIR
  identity transport extends `MirIdentityRename`.
- Native code is emitted per sealed `EmissionPlan` partition in parallel, cached
  per partition and linked as an ordered object set.

The [sprint record](../roadmap/assessments/perf-parallel-001/README.md) holds
executed evidence, gate results and the priced remainders: package-wide HIR,
complete-layer Body validity, contract/verification translation, substitution
and per-instance products, keyed receipts and compile-host heap retention.
