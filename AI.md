# Canonical Buk for Coding Agents

**Status:** canonical repository source doctrine after the validated Phase-5R
Normal-Buk reconciliation. Follow the currently implemented capability surface;
future-phase syntax/design examples in docs are not implementation claims.

The [roadmap](roadmap/roadmap.md) owns execution order through parallel lanes;
each slice has a spec in [roadmap/slices/](roadmap/slices/README.md). Start every
session with [CONTEXT.md](CONTEXT.md). Follow the [agent workflow](development/agent-workflow.md)
and the risk-tiered [review policy](development/slice-review-policy.md).
Ratified language decisions are listed in the [decision log](development/decision-log.md).
Value `if`, scoped arm blocks, `_ =` and fallible `Main` are implemented under
D3/D7/D18; visible `try` (D1), `await` elision (D2) and compiler-known derives
(D4) follow their separate owning slices. **Until the owning slice lands, write the current admitted form**
described below. Do not use a ratified-but-unimplemented form in source.

Normative semantics remain in the language/compiler/Std owners. The cross-cutting
source target is [Normal-Source Ergonomics](language/source-ergonomics.md),
metaprogramming is owned by
[Metaprogramming](language/metaprogramming.md), and repository style remains
owned by [development/buk-code-standards.md](development/buk-code-standards.md).
Std source additionally follows [Buk Stdlib code standards](development/buk-stdlib-code-standards.md)
and [the repository Stdlib skill](.agents/skills/buk-stdlib/SKILL.md). In Std
source, numeric literals other than 0, 1 and 2 are named constants (D5). Every
independent reviewer applies the standards within their lens and acknowledges
their exact hashes through the harness.

The governing rule is:

> **Write Normal Buk by default. Escalate only for a unique semantic capability
> or when the compiler/API requires it.**

## Values and state

- Use `let` unless the binding genuinely changes.
- Use `var` for real loops, state machines, builders, counters, and in-place
  algorithms.
- Model genuinely closed/correlated state with enums/unions and exhaustive
  `match` rather than several correlated Boolean fields.
- Independent Boolean facts remain ordinary Booleans.

## Branching

- Use `if` for arbitrary Boolean control, side effects, and direct early exits.
- Use `match` for algebraic data and for constructing/selecting one value from
  alternatives.
- Use `is` when exactly one refutable case matters.
- For early exit on a missing case, use the admitted negated form instead of
  nested matches: `if args.Get(1) is not .Some(mode) { return Usage(); }` binds
  `mode` after the statement.
- Do not write repeated `is` ladders over one closed subject; use one match.
- Do not use a Boolean-complete Unit match when an equivalent `if` is clearer.
- Do not simulate a value expression by assigning the same temporary in both
  branches; bind one immutable `if` or `match` result.
- Do not invent `if let`, `while let`, `let else`, guard, extractor, or optional
  control syntax. Use value `if` for Boolean policy and `match` for algebraic
  partitioning. Arm blocks may end with a tail only in value position.

Name reusable text with `const Name: StringView = "literal";` at module or
inherent scope. Omit imports of canonical prelude `Option` and `Result`. Use
`_ = expression;` for obligation-free discarded results and `{}` for empty
Unit arms; preserve errors and MustDrop cleanup.

## Ownership

- Preserve explicit `change` and `take`; never infer them away at call sites.
- Look remains the ordinary unmarked mode.
- Never insert Clone merely to silence a borrow/authority diagnostic unless the
  domain genuinely requires independent ownership.
- Never introduce Shared/erased ownership implicitly.
- `use` is for semantic MustDrop obligations, not ordinary storage reclamation.

## Failure

- Let same-domain `fails` propagate automatically.
- Use `catch` only for recovery, translation, enrichment, or deliberate policy.
- Do not write forwarding catches.
- Use Option for normal absence and Result only when outcome must be stored/data.
- Use `attempt` and `try` only at deliberate failure-control/Result-data
  boundaries.
- Do not merge typed failure, Option, Result, Panic, Trap, cancellation, or
  fallible-Take semantics behind one punctuation operator.

## Storage

- write `in:` at the first ownership/materialization boundary;
- declare `in storage: Allocator` only when the function forwards one
  caller-selected ownership destination;
- omit nested `in:` only through that one authenticated destination role;
- an auxiliary allocator is an ordinary parameter and is selected explicitly;
- never infer an allocator from a local/name/import/global;
- never assume System or another global/default allocator;
- once an owner captures storage, ordinary mutation uses that policy without
  another allocator argument.

The mental model is:

```text
choose with in: -> forward -> owner remembers
```

## Borrowing

- Omit relation syntax from ordinary body-bearing code.
- At a bodyless/interface/foreign boundary, use the compiler-proposed finite
  relation presentation when one fits.
- Use exact relation atoms only when no normal presentation expresses the full
  contract.
- Never invent lifetime parameters or Pin-like wrappers to silence a borrow
  error.
- Prefer ending the view, transferring ownership, or using genuinely stable
  backing.

## Iteration

- Use the one Iterator.
- Direct shared collection traversal: `for item in values`.
- Mutable collection traversal: `for item in values.Mut()`.
- Consuming traversal: `for item in take values`.
- Possible-suspension traversal: `await for`.
- For a body-bearing custom iterator, normally write state + exact `Next` +
  `conform X to Iterator;`.
- Add explicit Item/Error/ItemRelation only when `buk explain iterator` proves
  one conclusion cannot be inferred.
- Generator/yield is accepted future design under
  [CORE-GENERATOR-001](language/generators.md), not currently executable source.
  Keep manual Iterator until that complete gate qualifies. Never introduce a
  second async/lending iterator protocol.
- Use lazy adapters for transformations and the Iterator `.Collect(...)`
  terminal for ordinary materialization.
- Do not create a free `Collect(source, ...)` alternate.

## Collections and construction

Use the semantic shape:

```text
known exact compile-time N -> [T; N]
bounded runtime Count      -> SmallList[T,N]
exact runtime Count        -> OwnedArray[T]
needs general growth       -> List[T]
needs only borrowed access -> Span / MutableSpan / StringView
lazy sequence              -> Iterator
iterator to owned target   -> iterator.Collect(in: ...)
```

Use one canonical `Create` family per owner. Do not invent New/Make/Alloc/
WithCapacity aliases without a genuinely different semantic operation.
SmallList never spills. OwnedArray never grows. List owns general growth.
Storage-only builders are not `use` resources merely because they allocate;
consuming owner transfer remains `Build` unless the domain has meaningful
Finish/Commit/Stop semantics.

## Generics and interfaces

- Omit generic call arguments when principal local inference uniquely determines
  them.
- Keep public `requires` constraints explicit.
- Keep explicit nominal `conform`.
- Keep static generic, `opaque`, and `erased` boundaries distinct.
- Use erased dispatch only for real runtime heterogeneity.
- Do not infer general associated items; Iterator is the narrowly sealed
  protocol-specific exception.
- For HKT, preserve exact constructor identity/arity; do not fake higher kinds
  with wrappers or erased dictionaries.
- Type lambdas remain evidence-gated; use partial constructors/named aliases when
  they express the abstraction cleanly.

## Metaprogramming

The final design principle is:

> **Metaprogram against meaning, not syntax.**

Keep the public escalation small:

```text
ordinary value computation -> normal function in const-required context
common generated behavior  -> @derive(...)
custom target-local derive  -> meta func(DeriveInput, ...) -> Declarations
staged domain expression    -> expr |...| ...
package generation          -> expand + explicit PackageSet indexed queries
```

Rules for agents:

- Do not mark ordinary table/hash/parser/static-value functions `meta`; ordinary
  deterministic functions are dual-use compile-time functions when the current
  implemented evaluator admits them.
- Do not invent `const func`, `IsCompileTime()`, public `MetaValue[T]`, root
  `DeriveView`, `ProgramView`, `DeclSet`, `ArtifactSet`, or a mirrored builder
  AST. These are explicitly rejected by the frozen design.
- User derives receive `DeriveInput`; semantic type information lives in
  `TypeView`/nested stable views; output is `Declarations` built primarily by
  typed `quote` and small semantic fragments.
- Derives are add-only. Never generate hidden fields/layout/state, replace an
  existing body, reopen another type, or emit into another package.
- Use stable semantic facts (ownership/resource, failure, execution, public
  relations/crossing, HKT/conformance identity, authenticated FFI treaty facts)
  to choose generated source shape; do not attempt to reproduce local borrow/
  cleanup analysis in the generator.
- Generated Buk must pass the ordinary compiler. Never add a generator-only API
  that asserts Copy, Send/Share/Sync, backing, cleanup, execution, no_panic, or
  FFI safety.
- `quote` is the primary code-construction road. Small `Requirement`, `Name`,
  `TypeRef`, metadata/source-anchor fragments are fine; a complete parallel AST
  builder hierarchy is not.
- `expr |...| ...` is the explicit code-reification road for providers such as
  SQL/shaders/validation/compute. Never expose arbitrary normal bodies/HIR/MIR
  to make a DSL easier.
- Package-level generation uses an explicit `PackageSet` and indexed queries
  such as `Types().WithMetadata[T]().PublicOnly()`. Never scan an implicit whole
  workspace.
- Meta artifacts are logical name/content outputs and inputs are declared
  `MetaInput` values. Never grant ambient filesystem/environment/network/process
  authority to ordinary meta.
- Respect immutable generation rounds: same-round sibling output is invisible;
  outputs admit atomically; generation cycles are errors.
- Preserve exact query-read granularity and source-free semantics. Do not make a
  broad package/type read merely because implementation is easier.

The source grammar may reserve a future meta form before it is implemented. Do
not use a designed-only form in production Buk until the capability ledger and
compiler actually validate it.

## Execution and resources

- Preserve `await` at every possible suspension site.
- Ordinary suspending functions return semantic results, not Task/Future.
- Operation is only for real already-started split-phase work.
- Arbitrary concurrent computation belongs in structured Scope/Child ownership.
- Cancellation request is not terminal drain.
- Do not await inside a Direct/NoSuspend critical section.

## Unsafe and FFI

- Safe Buk is the default.
- Every unsafe block states a concrete reason tied to bounds, initialization,
  backing, ownership, alignment, calling convention, or foreign evidence.
- Unsafe does not mean "make the compiler accept this".
- Retained foreign borrowing uses the same ordinary relation/backing truth.
- Do not replace safe ownership with raw pointers to bypass diagnostics.
- Smart FFI meta, when implemented, consumes authenticated Phase-7 Raw/treaty
  facts; never infer safe ownership/nullability/cleanup from symbol names or
  pointer shape.

## Escalation levels

### Level 0 — Normal Buk

Ordinary data, functions, let/limited var, if/match/is, loops, ordinary generics,
views, change/take, typed failure, use, one storage destination, one Iterator,
direct/await calls, and ordinary functions used in const contexts.

### Level 1 — Boundary Buk

One explicit relation presentation, explicit generic argument, explicit
Iterator associated value, opaque static return, multiple storage domains, or a
common `@derive`.

### Level 2 — Power-road Buk

Exact relation atoms, associated relation application, erased dispatch,
selectable operations, retained buffers, specialized execution contracts,
advanced structured concurrency, custom `DeriveInput` meta and provider `expr`.

### Level 3 — Treaty/generative/package-meta Buk

Unsafe, C/FFI treaties, ABI/layout authority, HKT/type lambdas, explicit
`PackageSet`/`expand`, logical meta artifacts, target-bound meta, and generative
domains.

Do not escalate because a lower level feels verbose. Escalate only when the API,
compiler, public/bodyless boundary, or domain genuinely requires the capability.

## Agent repair loop

Prefer the compiler as semantic authority:

```text
write Normal Buk
  -> buk check
  -> read structured diagnostic/explain facts
  -> apply a machine-proven canonical fix or the minimum required escalation
  -> test
```

When available, use the structured check/explain/fix/test forms specified by
`language/source-ergonomics.md`. Do not guess relation atoms, allocator
forwarding, Iterator associated values, ownership repairs, meta authority, or
FFI treaty facts when the compiler can explain them.

## Programmer entry reference

Start ordinary source work with [Normal Buk](language/normal-buk.md), then the
exact topic owner and implemented capability evidence. Ranges and slices,
negated-pattern early exit (`is not`), integer bit operations, finite scalar
enums, sealed restricted-construction aggregates and name-first declarations are
admitted source; their capability ledger rows state the bounded evidence (for
example, Linux native is not claimed). Callable result relations and named
opaque representations remain designed: do not emit them. The
[2026-09-14 proposal matrix](roadmap/history/fable-design-reassessment-2026-09-14.md)
records the history of these additions. Preserve principal expected-type .Case
inference.

Named slots are `name: Type`, including `in storage: Allocator`; old type-first
named slots are rejected (the
[name-first amendment](roadmap/history/name-first-declarations-plan.md) records
the migration). Keep inferred types/modes concise.
