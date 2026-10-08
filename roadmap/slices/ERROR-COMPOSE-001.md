# ERROR-COMPOSE-001: failure sets and adapter error composition

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C |
| Depends on | DERIVE-001 (derived `From` cases are the fix for a missing set member) |
| Unblocks | ITER-TERMINAL-001, ITER-ADAPT-001 (cross-lane, see the roadmap table) |
| Decisions | D6 (direction), IT1–IT5 (exact design, ratified by the owner on 24 September 2026), D1, D12 |
| Profile | stdlib-core |
| Status | landed (PR70, bundle ERROR-COMPOSE-001, with the [ERA1 integration](ERA1-INTEGRATION-001.md)) |

## Goal

Two different failure types meeting in one body form a failure set `A | B`
instead of a diagnostic, and generic adapters no longer carry
`Error: From[Self.Error], Error: From[CallbackError]` constraint pairs and an
extra `Error` type parameter. Today `MapIterator[I, Item, CallbackError, Error]`
has four parameters (`Iterator.Map` and `MapIterator` in
`lib/Std.Kernel/src/kernel.buk`).

## Why now

Every multi-stage pipeline and every function that calls two fallible APIs
needs either hand-written wrapper errors or constraint pairs. The design is
settled (IT1–IT5), and ITER-TERMINAL-001 and ITER-ADAPT-001 build their
failure signatures on it.

## Scope

Compiler:
- **Type form and normalization (IT1).** The type `A | B`, n-ary by flattening.
  Normalization flattens nested sets, drops `Never`, removes duplicates by type
  identity and orders members canonically by stable type identity; a singleton
  normalizes to its member, an all-`Never` set to `Never`. The existing strict
  `MergeFailure` becomes this normalization: `Never/E → E` and `E/E → E` are
  unchanged, and distinct pairs form a set instead of a diagnostic. There is no
  source constructor; `attempt` materializes a set into `Result[T, A | B]`.
- **Projection encoding (IT1).** `.bki` projects the canonical member order.
  Generic members normalize at instantiation, including in capsules and
  source-free consumers. Adding or removing a member of a public signature is an
  API break in the API diff.
- **Propagation (IT2).** `E` propagates into any set containing `E`. A set
  converts into a nominal `E` only if every member converts by identity,
  `Never`, or exactly one eligible direct `From`, using the existing per-member
  eligibility facts. A set converts into another set only if it is a subset. No
  chains and no `Into` search. A missing member is a diagnostic naming it, with
  a fix to add a derived `From` case.
- **Handling (IT3).** `catch` and `match` arms select set members by type with a
  type-ascribed arm (`error: ParseError => …`); exhaustiveness is checked over
  the members. A partial `catch` narrows the set: unhandled members keep
  propagating and still need `try` (D1, D12). The originating stage is not
  tracked.
- **Bare `fails` inference (IT4).** Private body-bearing functions, closures and
  private generators may write bare `fails`, inferring the normalized set of
  escaping failures (extending today's "one stable type" rule). Public,
  exported, bodyless, interface, trusted and foreign boundaries must spell `E`,
  which may be a spelled set; writing bare `fails` there is a diagnostic.
  Because IT4 extends today's rule, unsafe boundaries (which spell `E` under
  `language/failure.md` today) keep spelling it too.

Std:
- Migrate the error part of `Map`, `Filter`, `MapError` and `Collect` in
  `lib/Std.Kernel/src/kernel.buk`: `Map`/`Filter` compute
  `Self.Error | CallbackError`, `Collect` computes `Self.Error | AllocError`,
  and `MapError` stays the only adapter-level mapping (IT5). The adapters keep
  their current named result structs here; ITER-ADAPT-001 moves them to opaque
  results (IT6).
- Delete the explicit output-error selection `Map[Error = E]` and
  `Collect[…, Error = E]` (the gated S11 experiment) with its tests, fixtures
  and documentation (IT5). Migrate first-party uses to `MapError` or to sets.

## Out of scope

- New adapters and terminals (ITER-TERMINAL-001, ITER-ADAPT-001).
- Opaque adapter results (OPAQUE-RESULT-001, ITER-ADAPT-001).
- Callback parameter modes (IT10: Take for `Map`/`FilterMap`/`Fold`) and the
  fused Iterator contract (IT9); this slice migrates only the error part of
  the signatures.
- Generators (CORE-GENERATOR-001, IT8).
- Tracking which stage produced a failure (IT3: use `MapError` or wrapper
  errors).
- Open sums or source-level construction of set values.

## Design notes and known code sites

- The strict merge lives with the Iterator failure rules; `language/iteration.md`
  ("Failure composition is the strict `MergeFailure[A,B]` relation") and the
  "Gated explicit output-error selection" section describe today's behavior.
- Per-member conversion reuses the single direct `From` eligibility of
  `language/failure.md`; do not add a second conversion search.
- The S11 acceptance record `roadmap/history/s11-iterator-collect-acceptance.md`
  stays as history; the tests and fixtures it names for explicit selection are
  deleted or migrated.

## Acceptance

- **Existing-program identity.** A regression over existing programs (the
  iterator tests and corpus) shows every previously valid program keeps
  identical failure types.
- **Normalization.** Nested sets flatten; `Never` drops; duplicates collapse by
  type identity; member order is canonical regardless of source order; a
  singleton is its member; all-`Never` is `Never`; generic members normalize at
  instantiation (for example `E | ParseError` with `E = ParseError` is
  `ParseError`, and a `catch` written with two type arms for it reports the
  now-duplicate arm).
- **Injection.** A call failing `A` inside a body spelled `fails A | B`
  propagates without conversion; a call failing `C` there is rejected unless
  `C` converts per IT2.
- **Source-free sets.** A public generic signature with a set projects to
  `.bki` in canonical order and a source-free consumer instantiates it with the
  same identity; the API diff reports an added or removed member as breaking.
- **Boundary conversion.** A set converts into a nominal `E` when every member
  has identity, `Never` or one eligible direct `From`; a missing member is
  rejected with a diagnostic naming that member and offering a derived `From`
  fix; set-to-set conversion succeeds for a subset and is rejected otherwise;
  a `From` chain is not followed.
- **Partial-catch narrowing.** A `catch` handling one member leaves the rest
  propagating (the remaining call needs `try` once TRY-MARKER-001 has landed;
  before that, the current propagation rules apply); a `catch` that handles all
  members is exhaustive; a type-ascribed arm for a non-member, and a duplicate
  or unreachable member arm, are rejected; `match` over `Result[T, A | B]`
  selects members with the same type-ascribed arms.
- **Bare `fails` inference.** A private function and a closure infer the
  normalized set; bare `fails` on a public (including public but not exported),
  exported, bodyless, interface, trusted, foreign or unsafe boundary is
  rejected.
- **Pipeline example.** A pipeline with an IO source, a parsing `Map` and a
  `Collect` has failure `IoError | ParseError | AllocError`, is handled by
  member arms, and runs natively with the same outcome as the hand-written
  wrapper-error version.
- `Map`/`Filter`/`MapError`/`Collect` signatures have no constraint pairs and no
  extra `Error` parameter; `Map[Error = E]` and `Collect[…, Error = E]` no
  longer parse or bind.

## Tests

Corpus run, compile-fail and check cases for every acceptance bullet; existing
`IteratorTests` and projection/source-free tests extended for sets.

## Adoption list

- `Std.IO.Buffered.LineError[E] { Reader(E), Allocation(AllocError) }` is a
  stand-in for the failure set `R.Error | AllocError` of `LineReader.ReadLine`
  (decisions SI3 and SI3b).

## Documents and ledgers to update

- `language/grammar.md` (the `A | B` failure type form and the type-ascribed
  arm `error: ParseError =>`, kept distinct from the existing or-pattern `|`).
- `language/failure.md` (replace "no … anonymous union" with the set rules, and
  the "Adapter errors obey the strict merge rules" paragraph that refers to the
  deleted explicit selection),
  `language/iteration.md` (replace the strict merge and remove the gated
  explicit selection section), `language/generators.md` (the error-union
  sentence).
- `language/generics-interfaces.md` (the sentences saying unannotated iterator
  merging and Collect retain their strict contracts and that the explicit
  error-target experiment needs its own admission gate).
- `status/stdlib-capabilities.json` (`std.generator-iterator-adapters`: drop
  "local Error selection" from its blocker, IT5).
- `development/buk-stdlib-code-standards.md`: the IT4 Std standard (exported
  non-generic Std APIs spell a small nominal error; exported generic signatures
  may use sets computed from their type parameters).
- `std/collections.md` if affected, `status/language-capabilities.json` and
  `status/stdlib-capabilities.json` with passing evidence.

## Flagship use

Replace a hand-written wrapper error in the flagship's parsing pipeline with a
failure set handled by member arms.
