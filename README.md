# Buk Design Corpus

Buk is a modern native systems programming language with human-first syntax,
algebraic control, explicit ownership/storage/cost, colorless execution,
projection-first contracts, and LLVM code generation.

This repository contains the normative design, the F# compiler, the Buk standard
library and runtime, native tests, dogfood and tooling.

**Working on Buk? Start with [CONTEXT.md](CONTEXT.md).** It gives the current
lanes, the slice workflow, the commands and the rules that bite. The
[roadmap](roadmap/roadmap.md) orders work into parallel lanes of slices, each
with a spec in [roadmap/slices/](roadmap/slices/README.md). Decisions are
recorded in the [decision log](development/decision-log.md), and the reasoning
behind the current order is in the
[24 September 2026 assessment](roadmap/assessments/buk-critical-analysis-2026-09-24.md).

[Project state](status/project-state.json) and the capability ledgers are the
canonical evidence truth. They distinguish implemented/validated surfaces from
accepted future design. Design completeness does not claim implementation. The
semantic core (ownership, borrowing, failure, resources, projection, raw FFI) is
mature. The ordinary-program surface (multi-file packages, floats, formatting,
collections, test framework, tooling) is the current focus (Era 1).
[AI.md](AI.md) gives coding-agent source guidance.

## Core promises

- no collector, hidden allocation, hidden dispatch, ambient service, source-level
  exception model, user catch/unwind system, foreign unwind, hidden async runtime,
  or hidden blocking pool; Panic remains compiler/runtime-owned internal control;
- explicit ownership, storage, capability, and unsafe boundaries;
- query-driven F# compiler with autonomous HIR and phase-typed MIR;
- relation-based borrow solving and proof-driven LLVM promises;
- maximal semantic power with deliberately low normal-source entropy;
- one production owner per subsystem and immediate deletion on replacement.

## Language

[Constitution](language/constitution.md) · [Syntax](language/syntax.md) ·
[Grammar](language/grammar.md) ·
[Normal-source ergonomics](language/source-ergonomics.md) ·
[Modules](language/modules-packages.md) · [Types](language/types.md) ·
[Arrays](language/arrays.md) ·
[Control](language/control-patterns.md) ·
[Generics](language/generics-interfaces.md) ·
[Callables](language/callables.md) · [Iteration](language/iteration.md) ·
[Metaprogramming](language/metaprogramming.md) ·
[Derivation](language/derivation.md) · [Failure](language/failure.md) ·
[Ownership](language/ownership.md) · [Borrowing](language/borrowing.md) ·
[Memory](language/memory-allocation.md) ·
[Effects](language/effects-capabilities.md) ·
[Concurrency](language/concurrency.md) ·
[Unsafe](language/unsafe-ffi.md) · [C ABI](language/c-abi.md) ·
[FFI treaties](language/ffi-treaties.md) ·
[Async](language/async-execution.md) · [Evolution](language/evolution.md)

## Compiler

[Architecture](compiler/architecture.md) · [F# host](compiler/fsharp-host.md) ·
[Source/syntax](compiler/source-syntax.md) ·
[Semantic context](compiler/semantic-context.md) ·
[Queries](compiler/query-engine.md) · [HIR](compiler/hir.md) ·
[MIR](compiler/mir.md) · [Borrow solver](compiler/borrow-solver.md) ·
[Projection/.bki](compiler/projection-interface.md) ·
[ABI/layout](compiler/abi-layout.md) ·
[Bindgen/FFI](compiler/ffi-bindgen.md) ·
[LLVM](compiler/llvm-backend.md) ·
[Diagnostics](compiler/diagnostics.md) ·
[Services](compiler/services-tooling.md) ·
[Incrementality](compiler/incremental-compilation.md)

[Meta evaluation](compiler/meta-evaluation.md)

## Standard library and optimization

[Std charter](std/charter.md) · [Std packages](std/package-architecture.md) ·
[Memory](std/memory-storage.md) · [Collections](std/collections.md) ·
[Text](std/text-unicode.md) · [Temporal](std/temporal.md) ·
[Platform/IO](std/platform-io.md) ·
[Formatting](std/formatting.md) · [Globalization](std/globalization.md) ·
[Serialization/JSON](std/serialization-json.md) ·
[Native threads](std/native-threading.md) ·
[Synchronization](std/synchronization.md) ·
[Runtime](std/runtime-async.md) · [Testing](std/testing.md)

[Foundation API](std/foundation-api.md)

[Optimization doctrine](optimization/doctrine.md) ·
[MIR passes](optimization/mir-passes.md) ·
[Proofs](optimization/analyses-proofs.md) ·
[Specialization](optimization/specialization.md) ·
[LLVM strategy](optimization/llvm-strategy.md) ·
[SIMD](optimization/simd.md) · [Parallelism](optimization/parallelism.md) ·
[Benchmarks](optimization/benchmarking.md)

## Development and roadmap

[Greenfield rules](development/greenfield-rules.md) ·
[Buk source standards](development/buk-code-standards.md) ·
[AI/Normal Buk guide](AI.md) ·
[F# standards](development/fsharp-code-standards.md) ·
[Testing strategy](development/testing-strategy.md) ·
[Validation](development/validation-policy.md) ·
[Agent workflow](development/agent-workflow.md) ·
[Slice review policy](development/slice-review-policy.md) ·
[Decision log](development/decision-log.md) ·
[Goal authoring](development/goal-authoring.md) ·
[Dogfood](development/dogfood.md)

[Roadmap](roadmap/roadmap.md) ·
[Slices](roadmap/slices/README.md) ·
[Strategic finishing map](roadmap/strategic-finishing-map.md) ·
[History](roadmap/history/) ·
[Project state](status/project-state.json) ·
[Design freeze](roadmap/design-freeze.md) ·
[Compiler milestones](roadmap/compiler-milestones.md) ·
[Std milestones](roadmap/stdlib-milestones.md) ·
[Tooling/optimization](roadmap/tooling-optimization-milestones.md) ·
[Alpha closure](roadmap/alpha-closure.md)

Start with [CONTEXT.md](CONTEXT.md). For the language itself read the
constitution, syntax/types/arrays, Normal-Source Ergonomics and
failure/ownership/borrowing/memory/async, then compiler architecture/query/HIR/
MIR and the Std charter.
Normative detail belongs to its linked owner; the finishing map is planning, not
normative semantic truth.
