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

Native Spine compiles one real package rooted by `buk.toml` and `src/main.buk`;
it does not expose a file-to-LLVM route. The source is:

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

## Post-Phase-5 Normal-Source Reconciliation

Before Runtime lowering begins, the compiler must execute the mandatory Phase 5R
vertical migration described by
[ergonomics-reconciliation.md](history/ergonomics-reconciliation.md). This is compiler
work, not a parser-only syntax patch.

### StorageDestination

Deliver one final parameter-role model:

```text
Ordinary
UsingCapability
StorageDestination
```

The final source spelling is `in: Allocator storage`. Binding resolves an
explicit destination or forwards the caller's one StorageDestination. Ordinary
allocator parameters/locals/imports/globals never become omission candidates.
Allocator-specific `using` is deleted atomically after migration; generic using
survives for non-storage capabilities.

Semantic/HIR/projection evidence covers:

- exact source/parameter role identity;
- inserted ordinary allocator argument;
- forwarding witness and capture boundary;
- source-free `.bki` role import;
- auxiliary allocator non-selection;
- custom generic allocator specialization;
- no System/default synthesis;
- API diff and hostile projection validation;
- no MIR/backend semantic delta beyond already-existing explicit arguments and
  storage facts.

### Relation presentation

Add the finite normal source presentations owned by
`language/source-ergonomics.md`, normalize them to the existing exact relation
algebra, and keep normalized atoms as projection/trust identity. Body-bearing
functions omit inferred relations; bodyless boundaries receive source-ready
presentation or exact atoms. No second solver/theorem language is introduced.

### Sealed Iterator inference

An exact body-bearing `conform X to Iterator;` may derive Item, Error,
ItemRelation, and selected Next execution only when the existing semantic facts
produce a unique authenticated principal solution. General associated-item
inference remains absent. Source-free `.bki` emits the same full explicit
conformance as handwritten source. Concrete forwarding must normalize; generic
symbolic forwarding projects the actual associated relation dependency.

### Principal local generic application inference

The selected declaration may infer generic arguments from receiver, arguments,
explicit partial arguments, expected result, and already-resolved projections.
Constraints validate but do not discover candidates through global search.
Ambiguity stays explicit. The selected full instantiation is recorded before HIR
and is identical for source and source-free dependencies.

### Canonical diagnostic/service layer

The compiler service gains objective canonical-source facts and structured
check/explain/fix/test schemas. Required explain families include allocation,
borrow, Iterator, and ownership. Machine fixes are source-fingerprint-bound and
prove semantic equivalence; subjective style advice does not become a compiler
error.

Representative canonical fixes include redundant forwarding catch/final Unit
return, Boolean Unit match -> if, fake mutable merge -> immutable match result,
repeated is ladder -> match, redundant inferred relation/Iterator item/generic
argument, and allocator-specific using migration.

### Revalidation

Phase 5R recompiles/migrates Std and Rift, proves source-free packages under the
new shorthand, runs native/negative/hostile evidence, compares equivalent
pre/post programs for the same semantic HIR/MIR truth, and records compiler
performance regression. Runtime lowering is blocked until this receipt exists.

Before Runtime lowering, the validated pre-Async hardening gate additionally
requires checked integer Panic semantics and cleanup, authenticated asymmetric
`.bki` provenance, canonical compiler-known and trusted-primitive identities,
generic/custom StorageDestination preservation, typed query keys, logical
mega-owner decomposition inside the same eight-assembly DAG, hostile MIR/ABI
review, source-free Rift evidence, and one terminal receipt. Completion makes a
Phase 6 admission goal possible; it did not itself activate or implement Async.
The later Phase-6 receipt validates execution inference, await/await-for,
source-free execution contracts, async MIR/frame verification, native lowering,
and Direct erasure.

## Phase-8 Borrow Precision Closure

After HKT/constructor identity and sealed specialization land, execute the
mandatory `BORROW-FINISH-001` gate before Shared/Weak and broader concurrency.
The frozen plan is [Borrow Checker Finishing Story](borrow-checker-finishing.md),
implemented by the existing relation owner in
[`compiler/borrow-solver.md`](../compiler/borrow-solver.md).

This is not a migration from one checker to another. The existing validated
Polonius-family typed least-fixed-point engine remains authoritative and gains
six precision strata:

1. edge/path-sensitive conditional origin/loan propagation;
2. inferred/projected public callable AccessSummary so field/place precision
   survives calls;
3. bounded finite Disjoint/partition proof over fields, constants, checked
   `usize` ranges/intervals, split/chunk APIs, iterator partitions and later
   structured parallel partitions;
4. discriminant-sensitive sum payload places plus obligation-safe strong
   updates/partial reinitialization;
5. internal backing verification using existing BackedBy/generation/relocation
   semantics, admitting stable separately allocated self-backing without `Pin`;
6. static provenance continuity for supported raw transformations, with safe
   view reconstruction requiring provenance + live backing + extent +
   initialization + alignment + authority.

The public relation algebra gains only `Disjoint(place,place)`. AccessSummary is
separate callable-contract truth. No local edge predicate, partition/provenance
identity, range proof state, LoanId/PointId, proof graph, SMT theorem language,
fractional permission syntax, `Pin`, or place-lifetime notation projects.

Implementation is demand-driven: ordinary point/place liveness remains the fast
path; edge-sensitive solving runs only when coarse joining causes an unresolved
conflict; partition/range solving runs only after an overlap conflict; public
summary inference/cache/cutoff is independent from local proof state. Source-
free packages consume verified Disjoint/AccessSummary/internal-backing summaries
without dependency-body re-solving.

Acceptance includes conditional reborrow/linked traversal, split mutable views,
source-free disjoint-field method composition, discriminant strong update,
fallible partial construction, stable internal backing, rejected movable inline
self-reference, raw provenance preservation/loss, hostile forged proof facts,
zero regression across arenas/Iterator/async/FFI, and measured bounded solver
cost.

Runtime alias/UAF/provenance instrumentation and any paranoid mode remain a
separate optional design; this gate is compile-time and zero-runtime-cost.

## Typed Semantic Metaprogramming

The final architecture is frozen in
[Semantic Metaprogramming Architecture Freeze](meta-architecture-freeze.md) and
implemented through the one evaluator owned by
[`compiler/meta-evaluation.md`](../compiler/meta-evaluation.md).

Delivery is vertical:

```text
ordinary dual-use const evaluation
  -> lazy source-free CompileTimeExecutable companions
  -> request/receipt/origin/budget + immutable declaration-elaboration rounds
  -> typed metadata + compiler-known derives
  -> restricted DeriveInput/TypeView user derive + typed quote + Declarations
  -> generated admission/projection/structured diagnostics
  -> BinaryCodec/@derive(From) dogfood
  -> provider expression V1
  -> explicit expand + PackageSet + indexed semantic queries
  -> logical Artifacts + MetaInput/build mapping
  -> Smart FFI generation
  -> exported/cross-package meta closure
```

The compiler must preserve one semantic evaluator and one generated-input
admission boundary. Ordinary deterministic functions execute at compile time
without a `const func` marker when the actual invocation fits const authority;
there is no `__ctfe`-style stage branch. `meta func` is reserved for semantic or
generation authority.

Public reflection exposes stable language facts—nominal identity, generic/HKT
shape, declared fields/variants/metadata, ownership/resource category, failure,
execution, public relations including Disjoint, public AccessSummary/crossing,
selected semantic conformance identity and authenticated FFI treaty facts—but
never syntax AST, arbitrary normal bodies, HIR/MIR/CFG, solver IDs, partition/
provenance proof internals or backend plans.

There is no public `MetaValue[T]`, root `DeriveView`, broad `ProgramView`,
`DeclSet`, mirrored builder-AST surface, arbitrary rewrite pass, or ambient build
script. Typed quotation is the primary generated-code construction road; small
semantic fragments are allowed where they are not AST duplication. Provider
`expr` is the deliberate bounded code-reification road.

Whole-package generation uses explicit `PackageSet` values and indexed lazy
semantic queries whose result lists and subsequent exact property reads become
separate query dependencies. Expansion emits only into the invoking package and
runs in immutable dependency-driven declaration-elaboration rounds; sibling
outputs are same-round invisible, generated names may satisfy later source
signatures after admission, and generation cycles diagnose ancestry.

Source-present and source-free CTFE/meta have identical semantics. Exported
body-bearing functions and exported meta functions use lazy authenticated
`CompileTimeExecutable` companions closed over required private execution
bodies. Ordinary binding/LSP never loads them.

Every meta request is hard-budgeted/cancellation-safe, records exact reads,
output/public/artifact fingerprints and an origin DAG, and supports layered
same-result cutoff. No-meta packages execute no evaluator/generator work beyond
negligible request discovery. These performance/invalidation laws are part of
the first implementation slice, not postponed until persistent/parallel caches.

Compiler-known derive breadth includes the design-cemented unambiguous
unary-case `@derive(From)` target from Rift evidence; it generates ordinary
nominal direct From conformances and never conversion chains. Compiler-known and
user derives have the same observable semantic view/output/admission contract.

Unsafe/C Interop delivers reasoned unsafe and trusted authority, C declarations
and call conventions, Clang-based import/oracle evidence, bindgen normalization,
Smart FFI treaties, resource/callback ownership, Raw bindgen source admission
through the ordinary syntax frontend, HIR/MIR/projection, ABI/layout/header
emission, LLVM lowering, diagnostics, and native cross-language validation. It
adds no second backend. Native `[T; N]` participates in C layout only through
explicit CAbiSafe/classifier evidence and does not inherit C array-to-pointer
decay. FFI work consumes the final StorageDestination/relation-presentation
source model; no foreign shortcut can restore the old allocator path or bypass
normalized relations.

Callables/iteration delivers function pointers, nonescaping/escaping/scoped
closures, kinds, provenance, iterators/adapters, and fusion-ready facts. Native
arrays, SmallList, OwnedArray, and List use the same Iterator relation doctrine;
no collection-specific iterator protocol is added. Sealed Iterator conformance
inference is only source compression: all downstream HIR/MIR/projection facts
remain explicit.

Runtime lowering begins only after validated Phase 5R and delivers execution
inference, await, frames, scopes/children, Operation, cancellation/drain/select,
services, crossing, IO, and Direct erasure with zero-link Direct evidence. New
runtime APIs use the final StorageDestination role for ownership creation and
retain generic `using` only for genuine non-storage capabilities such as
runtime/discharge/authority selection.

Service maturity completes snapshot-isolated formatter, LSP, docs, explain,
debug maps, and persistent query reuse without alternate semantics. Normal-Buk
canonicality is served by these same compiler facts rather than a second style
analyzer.
