# Inference-First Source Validation Gate

**Status:** active validation requirement for `ADV-CONC-002`.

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
- `.bki` and API-diff equality between terse source and normalized semantic
  truth;
- hostile `.bki`/HIR/MIR rejection of forged execution/callable facts;
- `try outcome` consuming Result ownership and rejection/removal of `try take`;
- no accidental `attempt`/`try` round trip for same-domain failure propagation;
- Std.Sync and Std.Runtime poison state on success, typed failure, Panic, and
  acquisition failure/cancellation where applicable;
- unlock/release on every controlled exit;
- first-party source audit for obsolete modifier stacks and redundant exact
  body-bearing execution spelling.

The harness must not implement semantics with text matching. Static repository
style checks may detect known obsolete first-party spellings, but semantic
admission belongs to parser/binder/HIR/projection tests.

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

Before the final `ADV-CONC-002` S3 receipt:

1. run focused `Category=SourceErgonomics`;
2. run Async, SourceSyntax, SemanticCore, Projection, HIR, MIR, Runtime,
   synchronization, and Dogfood focused suites affected by the migration;
3. run the ordinary advanced-concurrency profile exactly once at S3 after
   tracked content is settled;
4. ensure no compatibility syntax/parser branch remains;
5. ensure canonical docs have absorbed the freeze and no older example remains
   normative.
