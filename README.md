# Buk Design Corpus

Buk is a modern native systems programming language with human-first syntax,
algebraic control, explicit ownership/storage/cost, colorless execution,
projection-first contracts, and LLVM code generation.

This repository contains the normative design, F# compiler, Std/runtime, native
tests, dogfood and tooling. Historical implementation is in Phase 8, but phase
numbers are not completion percentages: the
[strategic finishing map](roadmap/strategic-finishing-map.md) reconciles actual
compiler/Std/runtime code maturity with the final frozen product vision.
[Project state](status/project-state.json) and capability ledgers remain the
canonical evidence truth and distinguish implemented/validated bounded surfaces
from accepted future work. Design completeness does not claim implementation or
validation. The admitted design is frozen; bounded lexical scratch is frozen as
`scratch CAP { ... }` and native fixed arrays are frozen as `[T; N]`. Deferred
advanced capabilities remain accepted and architecture-reserved.

The Phase 5R [normal-source target](language/source-ergonomics.md) is validated;
[AI.md](AI.md) gives coding-agent guidance. The ratified
[product improvement plan](roadmap/buk-long-term-design-improvements-plan.md)
targets native tools and data processing with minimum total reasoning burden.
The [roadmap](roadmap/roadmap.md) owns precise vertical implementation order; the
[strategic finishing map](roadmap/strategic-finishing-map.md) groups that order
into compiler-product, ordinary-Buk, runtime/concurrency and advanced-power eras
and prevents deep semantic milestones from being mistaken for broad product
completion. The [autonomous executor goal](roadmap/autonomous-product-execution-goal.md)
implements, reviews, validates and publishes one coherent slice at a time; the
strategic map does not authorize work beyond an explicit owner-issued goal.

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
[Goal authoring](development/goal-authoring.md) ·
[Dogfood](development/dogfood.md)

[Roadmap](roadmap/roadmap.md) ·
[Strategic finishing map](roadmap/strategic-finishing-map.md) ·
[Ergonomics reconciliation](roadmap/ergonomics-reconciliation.md) ·
[Project state](status/project-state.json) ·
[Design freeze](roadmap/design-freeze.md) ·
[Compiler milestones](roadmap/compiler-milestones.md) ·
[Std milestones](roadmap/stdlib-milestones.md) ·
[Tooling/optimization](roadmap/tooling-optimization-milestones.md) ·
[Alpha closure](roadmap/alpha-closure.md)

Start with the constitution, syntax/types/arrays, Normal-Source Ergonomics,
failure/ownership/borrowing/memory/async, then compiler architecture/query/HIR/
MIR, Std charter, development law, the strategic finishing map and the roadmap.
Normative detail belongs to its linked owner; the finishing map is planning, not
normative semantic truth.
