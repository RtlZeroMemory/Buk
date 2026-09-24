# Inference-First Source Validation Gate

**Status:** active validation requirement for `ADV-CONC-003`.

The source migration is a correctness gate, not a documentation cleanup.
`Category=SourceErgonomics` is the focused harness category. The ordinary `tests`
step in the advanced-concurrency validation profile necessarily includes this
category; during migration it may be run directly with:

```powershell
pwsh ./tools/buk.ps1 test --filter "Category=SourceErgonomics"
```

## Harness obligations

The implementation must add/maintain executable tests for all of the following:

- body-bearing Direct/Suspending/Selectable inference without routine execution
  markers;
- explicit `await` admission/rejection and Direct specialization erasure;
- rare intentional bodyless/first-class/erased execution contracts;
- declaration-shaped callback parameter parsing/binding/inference;
- scoped+nonescaping default and source-free parity;
- explicit escaping/power-road callable forms where needed;
- callable effect ceilings inferred from body/use context when uniquely provable;
- explicit callable facts only where the body cannot supply the contract;
- principal closure parameter inference from the expected callable contract;
- principal closure capture inference with deterministic `Take > Change > Look` demand joining;
- nested closure demand propagation into the enclosing closure;
- exact equivalence between explicit and inferred closure capture semantics in Bound/HIR/MIR;
- rejection of inferred Change on immutable bindings or incompatible callable kinds;
- rejection of inferred Take for repeatable callables;
- no hidden Look->Take/Copy/Clone/Retain/Shared escalation at escaping or concurrent boundaries;
- explicit `[copy value]` only for proven-Copy snapshot semantics;
- explicit `[]` capture-none distinct from omitted capture-list inference;
- source-free generic specialization receives normalized capture semantics rather than rerunning source inference;
- `.bki` and API-diff equality between terse source and normalized semantic truth;
- malformed `.bki`/HIR/MIR rejection of altered execution/callable/capture facts;
- `try outcome` consuming Result ownership and rejection/removal of `try take`;
- no accidental `attempt`/`try` round trip for same-domain failure propagation;
- Std.Sync and Std.Runtime poison state on success, typed failure, Panic, and
  acquisition failure/cancellation where applicable;
- unlock/release on every controlled exit;
- first-party source audit for obsolete modifier stacks, redundant exact
  body-bearing execution spelling, and redundant closure capture/parameter authority.

The designed concurrency ergonomics regression has this closure-spelling core.
`values` is a MutableSpan; the complete test must add helper definitions,
fallible Scope/Spawn handling and outcome disposition omitted here:

```buk
let (left, right) = values.SplitAtMut(mid);

Thread.Scope(
    capacity: 2,
    |scope|
    {
        scope.Spawn(|| Sort(change left));
        scope.Spawn(|| Sort(change right));
    },
    in: arena,
);
```

It must normalize to the same semantic capture/parameter modes as the fully
explicit form while preserving every crossing/disjointness rejection.

Required negative neighbors include:

- same mutable half in two concurrent children;
- overlapping ranges without authenticated Disjoint proof;
- backing reset/rewind/drop while inferred borrowed child is live;
- escaping read-only borrow that cannot legally escape;
- mutable Copy value escaping without explicit `[copy ...]` snapshot;
- ordinary read-only closure being silently converted to Take ownership.

The harness must not implement semantics with text matching. Static repository
style checks may detect known obsolete first-party spellings, but semantic
admission belongs to parser/binder/HIR/projection tests.

Review orchestration follows
[Neutral Subagent Review Language Policy](../../development/review-language-policy.md). Reviewer
requests name the exact language/compiler invariant, changed paths, expected
behavior and finite negative cases. The wording policy changes no review depth or
negative-test requirement.

## Poison truth table

| API | success | typed failure | Panic |
| --- | --- | --- | --- |
| `WithLock` / `WithLockUntil` | healthy | healthy | poisoned |
| `Repair` | healthy | poisoned | poisoned |

All paths release the lock on controlled success/failure/Panic according to the
existing Panic cleanup model. Trap retains its existing fatal-domain semantics.

A regression in any cell is a synchronization correctness defect, not an
ergonomics-only failure.

## Settlement

Before the final `ADV-CONC-003` S3 receipt:

1. run focused `Category=SourceErgonomics`;
2. run Async, SourceSyntax, SemanticCore, Projection, HIR, MIR, Runtime,
   synchronization, and Dogfood focused suites affected by the migration;
3. run closure-inference concurrency regressions for Thread.Scope/Runtime Scope where implemented;
4. run the ordinary advanced-concurrency profile exactly once at S3 after
   tracked content is settled;
5. ensure no compatibility syntax/parser branch remains;
6. ensure canonical docs have absorbed the freeze and no older example remains
   normative.
