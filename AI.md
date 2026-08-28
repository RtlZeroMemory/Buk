# Canonical Buk for Coding Agents

**Status:** target doctrine for the mandatory post-Phase-5 ergonomics
reconciliation. While Phase 5 STD/Rift is active, follow `AGENTS.md` and the
currently implemented source surface; do not introduce post-reconciliation
syntax into the active goal. After the reconciliation gate lands, this becomes
the default source doctrine for repository-authored Buk and AI agents.

Normative semantics remain in the language/compiler/Std owners. The cross-cutting
final source target is [Normal-Source Ergonomics](language/source-ergonomics.md),
and repository style remains owned by
[development/buk-code-standards.md](development/buk-code-standards.md).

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
- Do not write repeated `is` ladders over one closed subject; use one match.
- Do not use a Boolean-complete Unit match when an equivalent `if` is clearer.
- Do not simulate a value expression by assigning the same temporary in both
  branches; bind one immutable match result.
- Do not invent `if let`, `while let`, `let else`, guard, extractor, or optional
  control syntax.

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

After the post-Phase-5 migration:

- write `in:` at the first ownership/materialization boundary;
- declare `in: Allocator storage` only when the function forwards one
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
  `conform X to Iterator;` after the reconciliation lands.
- Add explicit Item/Error/ItemRelation only when `buk explain iterator` proves
  one conclusion cannot be inferred.
- Do not introduce generator/yield or a second async/lending iterator protocol.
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
  them after the reconciliation lands.
- Keep public `requires` constraints explicit.
- Keep explicit nominal `conform`.
- Keep static generic, `opaque`, and `erased` boundaries distinct.
- Use erased dispatch only for real runtime heterogeneity.
- Do not infer general associated items; Iterator is the narrowly sealed
  protocol-specific exception.
- Do not reach for HKT/type lambdas until a first-order abstraction genuinely
  cannot express the API.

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

## Escalation levels

### Level 0 — Normal Buk

Ordinary data, functions, let/limited var, if/match/is, loops, ordinary generics,
views, change/take, typed failure, use, one storage destination, one Iterator,
and direct/await calls.

### Level 1 — Boundary Buk

One explicit relation presentation, explicit generic argument, explicit
Iterator associated value, opaque static return, or multiple storage domains.

### Level 2 — Power-road Buk

Exact relation atoms, associated relation application, erased dispatch,
selectable operations, retained buffers, specialized execution contracts, and
advanced structured concurrency.

### Level 3 — Treaty/generative Buk

Unsafe, C/FFI treaties, ABI/layout authority, HKT/type lambdas, typed meta, and
generative domains.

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
forwarding, Iterator associated values, or ownership repairs when the compiler
can explain them.
