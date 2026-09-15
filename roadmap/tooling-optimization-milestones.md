# Tooling and Optimization Milestones

This document owns delivery order for services, incrementality, semantic
optimization, LLVM policy, and performance evidence.

Current execution is owned by [the live roadmap](roadmap.md). The owner now
places [PERF-DEV-001](development-throughput-plan.md) after S11/test-suite
integration and before further features. Profile the actual compiler/native
pipeline and fix measured costs using existing owners. Do not wait for full
editor or generated-code optimization breadth, and do not assume persistent
caching is necessary before measuring. Existing stable-identity/rehydration,
invalidation and trust gates still precede any cross-snapshot reuse.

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
nontrivial allocator specialization, semantic vector and parallel planning wait
for benchmarks. Every pass declares proof lifecycle.

Only verifier facts produce LLVM noalias/nonnull/inbounds/nsw/nuw/range/
read-write/branch promises. LLVM owns general machine optimization. The
Normal-Buk source reconciliation adds no backend optimization requirement; the
same normalized HIR/MIR facts must reach LLVM for semantically equivalent
pre/post source.

SIMD matures scalar-first: portable logical Simd/Mask conformance and safe
tails, specialized-MIR proof plans and explanations, split/scalar fallback,
then hardware-exercised ISA modules with explicit feature guards. Automatic
multiversion syntax remains deferred until measured demand.

Performance maturity adds representative compiler/application benchmarks,
allocation/frame/query/code-size reports, LTO, PGO, and measured SIMD.
Profile before low-level F# changes. Claims bind toolchain, platform, input,
variance, and binary identity. Phase-5R records parser/binder/query/build
regression separately so source ergonomics cannot hide a compiler-throughput
regression.

Concurrency tooling lands typed crossing/scope/guard/channel/atomic/deadline
relations and explain maps before lock-order cycle composition and explicit
parallel plans. Parallel performance claims require sequential semantic
equivalence, explicit capacity/storage, drain evidence, ordered/unordered
reduction identity, contention/allocation reports, and no ambient worker count.
