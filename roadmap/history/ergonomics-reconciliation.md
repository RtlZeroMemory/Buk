# Post-Phase-5 Ergonomics Reconciliation Gate

**Status:** validated and published by the Phase 5R `stdlib-core` receipt.
Phase 6 Async Core was not implemented by this gate and is activated only by a
later post-closure goal.

This gate exists because Phase-5 Rift dogfood and the independent ergonomics
review demonstrated that Buk's semantic core is substantially better than its
current normal-source boundary. The repair is source/semantic compression, not
feature deletion. The final target is owned by
[Normal-Source Ergonomics](../../language/source-ergonomics.md).

## Why this is a gate rather than Phase-5 scope

The active Phase-5 goal was admitted against the pre-reconciliation source
surface. Changing parser/binding/projection contracts underneath that running
goal would make Phase-5 evidence incoherent and would force CODEX to implement a
new language while simultaneously finishing Std and Rift.

Therefore:

1. Phase 5 finishes against its admitted surface and publishes its evidence;
2. the finished compiler/Std/Rift are reviewed as one product;
3. confirmed implementation findings and the cemented ergonomics delta are
   reconciled together;
4. the compiler and all existing Buk source migrate atomically;
5. the useful-core product is revalidated under final Normal Buk;
6. only then may Phase 6 begin.

This sequencing deliberately avoids Ktulu-style development where a moving
language, Std, runtime, and compiler are all debugged simultaneously.

## Inputs

The reconciliation consumes:

- the exact completed Phase-5 `origin/main` identity;
- the final Phase-5 validation receipt and alpha report;
- real Std and Rift source;
- the independent ergonomics review supplied during Phase 5;
- the accepted/corrected design in `language/source-ergonomics.md`;
- the compiler/Std/Rift implementation review performed after Phase 5;
- any additional adversarial GPT PRO findings confirmed against the finished
  repository.

The giant external review is evidence, not an implementation specification.
CODEX receives the reconciled canonical design and confirmed finding list, not
an instruction to interpret an external report independently.

## Final source changes to implement

### ERG-001 — StorageDestination vertical slice

Replace allocator-specific lexical `using` with the dedicated caller-selected
storage role:

```buk
func Build(
    Source source,
    in: Allocator storage,
): Artifact fails BuildError;
```

Required vertical work:

- grammar/source syntax and formatter;
- parameter-role semantic identity;
- binder forwarding rule;
- no ordinary/local allocator candidate search;
- explicit auxiliary allocator behavior;
- HIR forwarding witness/capture facts;
- `.bki` parameter-role encoding/import/API diff;
- diagnostics/explain;
- Clone/ToOwned/collections/builders/text/JSON/platform owner-return migration;
- source-free dependency proof;
- native/custom-allocator evidence;
- deletion of allocator `using` syntax with no compatibility route.

Generic `using` remains for non-storage capabilities.

### ERG-002 — Relation presentation vertical slice

Implement the normal finite boundary presentations:

```text
.SharedFrom(source)
.ExclusiveFrom(source)
.SharedUntilChange(source)
.ExclusiveUntilChange(source)
.RetainedBy(owner)
```

Requirements:

- exact normalization into the existing finite relation algebra;
- body-bearing relation omission when inference proves the boundary;
- bodyless/interface/foreign source-ready presentation;
- exact atoms remain the power road;
- optional exact additional atoms may coexist with one preset for facts such as
  generation binding;
- no preset composition operators/theorem language;
- semantic equality/API diff on normalized atoms;
- `buk explain borrow` presentation + atom output;
- hostile `.bki` tests cannot mint relation truth from presentation spelling.

### ERG-003 — Sealed Iterator conformance inference

For exact body-bearing Iterator conformances, admit:

```buk
conform X to Iterator;
```

when one exact `Next(change self)` permits a unique principal solution.
Infer/project:

- Item;
- Error/default Never;
- exact ItemRelation when it maps to a legal descriptor;
- selected Next execution;
- full conformance member identity.

Requirements:

- no general associated-item inference;
- minimum explicit item when only one conclusion is ambiguous;
- concrete `.Forwarded` normalizes before projection;
- generic symbolic forwarding projects the actual associated relation
  dependency/application;
- source-free use sees the same fully explicit conformance;
- no yield/generator/second Iterator protocol;
- mutable collection iteration remains `for item in values.Mut()`.

### ERG-004 — Principal local generic application inference

Infer uniquely determined generic call arguments from receiver, arguments,
explicit partial generic arguments, expected result, and already-resolved
associated projections.

Restrictions:

- constraints validate; they do not globally invent candidates;
- no overload ranking or conversion graph;
- no implementation-body call-site inference;
- no open-ended HKT constructor-hole guessing;
- ambiguity requires explicit generic arguments;
- source-free `.bki` callers solve the same equations;
- HIR/MIR always record the full selected instantiation.

### ERG-005 — Canonical source diagnostics and structured agent APIs

Cement objective semantics-preserving canonical repairs. Initial candidates:

- forwarding catch removal;
- final Unit `return;` removal;
- Boolean-complete Unit match -> if;
- fake mutable merge -> immutable match result;
- repeated `is` ladder on one closed subject -> match;
- relation equal to inferred body truth -> omit;
- exact atoms with canonical presentation -> preset form;
- redundant Iterator associated item -> protocol inference;
- redundant generic call argument -> local inference;
- old allocator using -> StorageDestination migration;
- missing/ambiguous destination forwarding;
- duplicate first-party constructor alias.

The service layer must have one versioned structured schema usable by CLI/LSP/
agents for check/explain/fix/test. Exact final CLI names may evolve, but the
semantic payload must support allocation, borrow, Iterator, ownership, failure,
and canonical-source witnesses.

Machine fixes require source fingerprints and exact equivalence. No subjective
"prefer functional style" diagnostics.

### ERG-006 — Std and Rift Normal-Buk migration

After compiler support exists:

- migrate all repository Buk source to the final storage role;
- delete allocator-specific `using` from canonical Buk source;
- remove forwarding catches and redundant terminal Unit returns;
- apply sealed Iterator inference where exact;
- remove redundant generic applications where principal;
- use algebraic data/match where the domain is genuinely closed;
- preserve straightforward early-return `if` when it is clearer control;
- replace manually reimplemented common Span/collection algorithms with named
  Std algorithms where that improves domain meaning;
- keep `.Collect(...)` as the one Iterator materializer;
- keep storage-only builders as ordinary owners and preserve `Build` for
  ownership transfer;
- keep `use` only for semantic MustDrop obligations;
- do not add `for change` or another mutable-iteration syntax;
- do not invent a compatibility layer for old source.

Real Rift-specific evidence to pressure-test includes:

- allocator forwarding readability;
- nested independent Option matching;
- repetitive direct From case wrappers;
- empty Ignore-style helpers used only to swallow a failure;
- redundant final Unit returns;
- hand-written Span byte comparison;
- DirectoryEntry domain modeling currently expressed through correlated Boolean
  queries.

Not every item requires a language change: classify each as grammar/inference,
Std API, code-standard, diagnostics, or later derive-stage work.

## Derive-stage follow-up already cemented

Rift demonstrated direct case-wrapper `From` boilerplate. The language design
reserves compiler-known `@derive(From)` for the existing derive stage rather than
inventing a one-off pre-derive syntax. It is not a prerequisite for Phase 6
unless implementation evidence shows the derive substrate is already cheap to
admit during this gate.

The derive must generate only direct pure/noalloc/infallible From conformances
for eligible unique unary payload cases and reject ambiguous duplicate source
types. It may not create conversion chains.

## Future-phase recement matrix

Before Phase 6 admission, future design owners/examples must be reconciled to the
new normal source doctrine.

### Phase 6 — Async Core

- Runtime/Scope/Operation APIs that create ownership use StorageDestination, not
  allocator `using`;
- `using Runtime`, `using IoAuthority`, `using Discharge`, and other genuine
  lexical capabilities remain distinct where their semantics require them;
- suspending Iterators receive the same sealed Iterator inference;
- retained buffers/Operations use inferred relations or finite presentations at
  bodyless boundaries;
- normal async APIs return semantic results and use explicit await exactly as
  already frozen;
- no Future/Task/generator additions are introduced by this migration.

### Phase 7 — C/FFI Core

- safe wrappers that materialize ownership use StorageDestination;
- retained foreign views use relation presentation/exact atoms and still require
  treaty evidence;
- generic inference may remove redundant type applications but cannot weaken
  exact C type identity;
- no unsafe operation gains power from source shortening.

### Phase 8+ Generics / HKT / Meta

- first-order principal inference remains the normal road;
- HKT/type-lambda ambiguity stays explicit rather than using open-ended search;
- generated Buk must satisfy Normal-Buk source standards;
- compiler-known/user derives generate ordinary nominal conformances and may use
  the reserved From derive law;
- meta does not manufacture alternate storage, failure, or relation syntax.

### Shared/Weak and broader concurrency

- owner construction uses StorageDestination;
- Shared/Get and guard views infer/present ordinary relations;
- `using` remains valid for genuine runtime/discharge/capability selection;
- no implicit Shared/Arc or allocator fallback is introduced.

### SIMD / optimization / parallelism

- semantic source changes are neutral to vector/parallel proof power;
- exact generic arguments remain available where lane/count/ISA identity is
  genuinely ambiguous or part of a public contract;
- canonical source diagnostics never trade away alias/alignment/overflow facts.

## Review sequence after Phase 5

The manager workflow is:

```text
Phase 5 + Rift published
        |
        v
independent compiler/Std/Rift code review
        |
        v
GPT PRO implementation review of exact finished repo
        |
        v
reconcile confirmed bugs + ergonomic design delta
        |
        v
CODEX ergonomics/core-alpha reconciliation goal
        |
        v
targeted rereview and regression proof
        |
        v
final Normal-Buk useful-core alpha baseline
        |
        v
Phase 6 Async Core admission
```

Do not open/start the Phase-6 implementation goal before the reconciliation
receipt exists.

## Required owner reconciliation during implementation

The post-Phase-5 goal must update every affected final owner, including at least:

```text
language/constitution.md
language/grammar.md
language/syntax.md
language/control-patterns.md
language/memory-allocation.md
language/ownership.md
language/borrowing.md
language/generics-interfaces.md
language/iteration.md
language/failure.md
language/derivation.md
language/async-execution.md
language/unsafe-ffi.md
compiler/source-syntax.md
compiler/semantic-context.md
compiler/hir.md
compiler/mir.md
compiler/borrow-solver.md
compiler/projection-interface.md
compiler/diagnostics.md
compiler/services-tooling.md
std/foundation-api.md
std/memory-storage.md
std/collections.md
std/text-unicode.md
std/platform-io.md
std/formatting.md
std/serialization-json.md
std/runtime-async.md
development/buk-code-standards.md
AGENTS.md
AI.md
roadmap/design-freeze.md
roadmap/roadmap.md
roadmap/alpha-closure.md
status/project-state.json only from executable evidence
```

When a future-only owner already contains old allocator examples, it must be
reconciled before that future phase is admitted. No future phase may copy the
pre-migration `using Allocator` teaching shape.

## Acceptance

The gate is complete only when all of the following are true:

1. the compiler accepts the final StorageDestination role end-to-end;
2. canonical Std/Rift contain zero allocator-specific `using` spellings;
3. no compatibility/legacy allocator forwarding route survives;
4. auxiliary allocators never become implicit forwarding candidates;
5. relation presentations round-trip to exact authenticated atoms;
6. ordinary body-bearing code does not restate inferred relations;
7. simple custom Iterators are state + Next + one explicit conformance line;
8. generic arguments disappear only under a unique principal proof;
9. `.bki` remains complete/source-free for every shorthand;
10. old/new equivalent programs have the same semantic HIR/MIR truth modulo
    source-origin/presentation metadata;
11. objective canonical fixes are source-fingerprint-bound;
12. Rift is migrated and remains black-box behaviorally equivalent;
13. Std/Rift pass a fresh Buk-source ergonomics review;
14. compiler performance/regression remains acceptable;
15. all confirmed implementation review findings are fixed or explicitly
    rejected with evidence;
16. future Phase-6+ design examples/owners have been reconciled to the final
    source doctrine;
17. machine truth is updated only after executable validation;
18. one final reconciliation receipt is published;
19. `origin/main` is clean;
20. only then is Phase 6 marked ready/implementation-active.
