# ERROR-COMPOSE-001: adapter error composition without constraint pairs

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C |
| Depends on | DERIVE-001 (derived `From` makes the fallback cheap), ITER-ADAPT-001 (adapter consumers; cross-lane, see the roadmap table) |
| Unblocks | simpler Std adapter signatures |
| Decisions | D6 (direction ratified; exact design settled here) |
| Profile | stdlib-core |
| Status | queued (design gate first) |

## Goal

Generic adapters no longer carry `Error: From[Self.Error], Error: From[CallbackError]`
constraint pairs and an extra `Error` type parameter. Today
`MapIterator[I, Item, CallbackError, Error]` has four parameters
(`Iterator.Map` and `MapIterator` in `lib/Std.Kernel/src/kernel.buk`).

## Design gate (first deliverable, 48-hour default rule applies)

Compare, with written examples from `lib/Std.Kernel` and `lib/Std.IO`:

1. **Inferred error sets for private and generic adapter bodies** (Zig-style):
   the adapter's failure type is the closed union of its inputs' failure types,
   computed at instantiation. Public non-generic signatures still spell `E`.
2. **A standard two-error failure union** `Either[E1,E2]` (or
   `FailureUnion[E1,E2]`) produced automatically when two different error types
   meet in an adapter, with `Never` absorption and `E/E → E`.
3. **Status quo** plus derived `From` (DERIVE-001).

Recommendation: option 2, possibly with option 1 for private helpers. It keeps
nominal, projectable failure types and removes the constraint pairs. State the
effect on `.bki` projection, API diff (a failure union change is breaking) and
propagation eligibility (single direct `From`).

## Scope after the gate

Implement the chosen design, migrate Kernel/IO adapters, and update
`language/failure.md` and `language/iteration.md` (strict merge rules).

## Acceptance

- `Map`/`Filter`/`MapError`/`Collect` signatures lose the constraint pairs.
- The existing iterator tests pass unchanged in behavior.
- The failure type of `Never`-error sources stays `Never`-absorbed.
- A consumer matching on the composed failure can distinguish origins.

## Tests

Corpus run and fail cases; existing `IteratorTests`.

## Documents and ledgers to update

`language/failure.md`, `language/iteration.md`, `std/collections.md` if
affected, and the decision log (record the gate's outcome).
