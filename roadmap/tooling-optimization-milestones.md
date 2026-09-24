# Tooling and Optimization Milestones

This document owns delivery order for services, incrementality, semantic
optimization, LLVM policy, and performance evidence.

Current execution is owned by [the live roadmap](roadmap.md).
[PERF-DEV-001](history/development-throughput-plan.md) and its
[acceptance](history/perf-dev-001-acceptance.md) are published compiler-throughput work.
The [generated-program plan](generated-program-performance-plan.md) separately
schedules only bounded OPT-GEN-001 after the early-exit, numeric and range
feature publications: an ordinary optimized build, an unoptimized baseline,
semantic correctness and measurements. Then prioritize generic/static-opaque
and aggregate completion, package contracts, staged const/Meta/derive and
independently ready Runtime in their existing dependency order.

OPT-GEN-002 verified-fact/explanation work and deeper optimization campaigns
wait for relevant qualified language contracts, representative real consumers
and measured opportunities. They are not an automatic continuation of 001.
Full Meta does not become a global Runtime prerequisite. Correct feature-required
backend facts remain part of implementation; affected feature acceptance after
001 exercises both optimized/unoptimized profiles through existing focused
checks, not a duplicated full tower. Stable-identity/rehydration, invalidation
and trust gates still precede cross-snapshot reuse; persistent caching is not
required merely to measure generated code.

From Native Spine provide production-query emit hir/mir/llvm/asm and stable
diagnostics. Then add explain failure, allocation, storage, borrow, execution,
specialization, and optimization in semantic dependency order.

Formatter is lossless/idempotent/recovery-safe. Docs consume .bki and compile
examples. LSP incrementally adds diagnostics, hover, navigation, completion,
signature help, rename, semantic tokens, impact, and explain over immutable
snapshots.

## Phase-5R canonical source tooling

The mandatory post-Phase-5 ergonomics gate extends these same compiler services;
it does not create a separate linter/analyzer truth.

The service schema must support versioned structured check/explain/fix/test
responses suitable for CLI, LSP, IDEs, and coding agents. Exact CLI spelling may
evolve, but semantic capabilities include:

```text
check --json
explain allocation
explain borrow
explain iterator
explain ownership
source-fingerprint-bound machine fixes
test --json
```

Allocation explain renders the exact StorageDestination parameter, explicit or
forwarded source, forwarding chain, capture owner, auxiliary allocator
non-candidates, and the fact that runtime performs an ordinary argument pass
rather than lexical lookup.

Borrow explain renders the canonical relation presentation when one exists plus
the exact normalized atoms and source requirement. Iterator explain renders the
selected Next, inferred/explicit Item/Error/ItemRelation/execution and the proof
or minimum missing associated item. Ownership explain renders Change/Take
requirements, live conflicts, retirement, and fallible-Take disposition.

Canonical source diagnostics are emitted only for objective semantics-preserving
rules owned by `language/source-ergonomics.md`. Machine fixes are tied to the
exact source fingerprint/snapshot. First-party canonical validation may promote
stable canonical warnings to errors after formatter/fix support exists; external
user code should not be rejected merely for subjective style.

Examples of acceptable canonical rules include redundant forwarding catch,
terminal Unit return, exact Boolean Unit match -> if, fake mutable merge ->
immutable match result, repeated is ladder -> match, redundant body relation,
canonical relation presentation, inferable Iterator associated item, redundant
principal generic argument, allocator-specific using migration, and duplicate
first-party constructor aliases.

Explicitly forbidden tooling judgments include "too imperative", "prefer
functional style", "use a union" without a provable rewrite, or "Clone looks
unnecessary" without exact authority/relation proof.

Incremental maturity starts with snapshot-local dense IDs and separately
defined deterministic stable cache keys, real dependency edges, cutoff, cycles,
cancellation, and atomic publication. Persistence later rehydrates products
into fresh snapshot IDs and rejects corruption or cohort/schema/toolchain/target
mismatch. Phase-5R source shorthand must not change these stable semantic
identities when the normalized contract is equivalent; presentation-only edits
must not poison unrelated cache/projection identities.

Semantic passes land only with facts: Direct-await erasure, trivial
StorageReclaim/cleanup elimination, typed-failure folding, dead transfer,
exact-conformance devirtualization, and proven bounds. Iterator fusion,
nontrivial allocator specialization, semantic vector and parallel planning use
the generated-program plan's named benchmark campaigns and actual consumer
prerequisites. Every pass declares proof lifecycle; unsupported or losing
opportunities retain the correct path and an explicit result.

Only verifier facts produce LLVM noalias/nonnull/inbounds/nsw/nuw/range/
read-write/branch promises. LLVM owns general machine optimization. The
Normal-Buk source reconciliation adds no backend optimization requirement; the
same normalized HIR/MIR facts must reach LLVM for semantically equivalent
pre/post source.

SIMD matures scalar-first: portable logical Simd/Mask conformance and safe
tails, specialized-MIR proof plans and explanations, split/scalar fallback,
then hardware-exercised ISA modules with explicit feature guards. Bounded
byte/text kernel variants may be investigated earlier after their own proofs,
baseline and CPU/OS guard evidence; general multiversion syntax remains deferred.

Performance maturity adds representative compiler/application benchmarks,
allocation/frame/query/code-size reports, LTO, PGO, and measured SIMD.
Profile before low-level F# changes. Claims bind toolchain, platform, input,
variance, and binary identity. Phase-5R records parser/binder/query/build
regression separately so source ergonomics cannot hide a compiler-throughput
regression.

ABI carrier/passing/unwind changes follow measurements under the normal
optimized baseline, not speculative speedup claims. Check elimination uses
bounded actual ranges/extents and preserves first-failure, effects and cleanup;
storage optimization preserves observable allocation/error timing as well as
backing. Optimization reports may support a target/profile/body-bound regression
gate before considering any new checkfree/tail source contract. The
[Fable assessment](history/fable-performance-reassessment-2026-09-16.md) records the
accepted proposals and rejected shortcuts.

Concurrency tooling lands typed crossing/scope/guard/channel/atomic/deadline
relations and explain maps before lock-order cycle composition and explicit
parallel plans. Parallel performance claims require sequential semantic
equivalence, explicit capacity/storage, drain evidence, ordered/unordered
reduction identity, contention/allocation reports, and no ambient worker count.

## Independent CLion tooling delivery

The owner selected CLion and authorized a separate Grok formatter worktree.
The [tooling product plan](tooling-product-plan.md) records accepted design,
source-inspected starting state, owners and the qualification matrix. Deliver
TOOL-FORMAT-001, then workspace services and TOOL-EDITOR-001/002, followed by
proved dependency-aware refactoring. Native source-debug information and real
CLion stepping/locals are separate DEBUG-001/002 deliveries; Runtime/Meta and
optimized/remote debugging wait for their actual consumers. Installation,
capability reporting, restart recovery and tested IDE versions are part of each
editor delivery, not polish deferred after claiming completion.

The [editor service](../compiler/editor-services.md) and [debug information](../compiler/debug-information.md)
references specify accepted correctness boundaries. Tooling work does not
reorder S13/S14, require all language features, bring OPT-GEN-002 forward or make
full Meta block Runtime. One scoped writer owns the tooling worktree; main
retains one integration publisher under the [execution contract](autonomous-product-execution-goal.md).
Each integrated publication receives three reviews and matching strict harness
evidence. No capability is implemented merely because its design is accepted.
