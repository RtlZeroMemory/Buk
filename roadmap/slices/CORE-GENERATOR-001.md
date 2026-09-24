# CORE-GENERATOR-001: generator iterators

| Field | Value |
| --- | --- |
| Lane | G (Era 2, first item) |
| Minimum review tier | C |
| Depends on | OPAQUE-RESULT-001, ITER-ADAPT-001 (the adapter implementers it migrates; cross-lane, see the roadmap table) |
| Unblocks | generator-bodied Std adapters (migration of the ITER-ADAPT-001 implementers) |
| Decisions | IT8, IT9, IT4, IT6, IT10 |
| Profile | stdlib-core |
| Status | queued (Era 2) |

## Goal

Implement the accepted generator design, as amended by IT8 and IT9:
`yields T` declarations with `yield` bodies produce an ordinary static opaque
Iterator.

The canonical semantics are [generators](../../language/generators.md); the
implementation order, ownership and prospective Std source are in the
[generator iterators plan](../generator-iterators-plan.md). This spec does not
restate them; it records the amendments and the placement.

## Why now

It is the first item of Era 2. Once ITER-ADAPT-001 has landed, Std adapters
return opaque results (IT6), so their implementers can become generator bodies
with no API change.

## Amendments to the accepted design (IT8, IT9)

- **No `yield next`.** `yield next` is removed from the design entirely, with
  its rules, the nonterminal-failure boundary, the parked-candidate abandonment
  for forwarded failures and the related matrix rows. Iteration is fused (IT9),
  so it is unnecessary; greenfield rules remove it.
- **Fused by construction.** Ordinary unhandled failure terminates the
  generator; after it returns `None` or fails, every later `Next` returns
  `None` (IT9).
- **Std adapter bodies** are ordinary `for`/`yield` loops with `try` where a
  callback fails, for example `for item in source { yield transform(take item); }`
  (with `try` before the call when `transform` fails). Transforming callbacks
  take the item (IT10).
- **Bare `fails`.** Private generators may write bare `fails`, which infers the
  normalized failure set of escaping failures (IT4). Public and exported
  generators spell `E`, which may be a spelled set.
- **Error composition** follows IT1–IT5: the constraint-pair signatures in the
  plan's prospective source (`requires Error: From[Self.Error], …`) are
  superseded by `Self.Error | CallbackError`, and the generators.md sentence
  excluding error unions and inference is replaced.

## Scope

- Rewrite `language/generators.md`, `roadmap/generator-iterators-plan.md` and
  the generator parts of `language/grammar.md` and `language/failure.md` for
  the amendments above (remove `yield next`, the nonterminal-failure
  boundary, forwarded-failure parking and the related matrix rows).
- Implement as in the plan's "Implementation order and ownership": typed
  source contract, state and ownership, projection/execution/tooling, and one
  equivalent consumer migration.
- Migrate the Std adapter implementers from ITER-ADAPT-001 to generator bodies
  and delete the replaced implementer structs in the same change.

## Out of scope

Anything the plan marks out of scope; named opaque syntax
(CORE-NAMED-OPAQUE-001).

## Design notes and known code sites

- The superseded normative passages are the `yield next` rows and paragraphs of
  `language/generators.md`, the `yield_statement` production and the contextual
  `next` rule of `language/grammar.md`, "Future generator failure boundary"
  in `language/failure.md`, the forwarded-step and forwarded-failure parts of
  "Designed generator extension" in `compiler/hir.md` and the forwarded
  yield-next outcome in `compiler/mir.md`.
- Opaque-result owners are completed by OPAQUE-RESULT-001; do not add
  generator-specific bypasses of their refusals.

## Acceptance

The plan's acceptance (as amended) and the `lang.generator-iterators` ledger
blocker, plus:
- `yield next` does not parse;
- a generator whose body fails returns that error once and `None` on every
  later `Next`; a generator that returned `None` returns `None` again;
- a private generator with bare `fails` infers the normalized set; a public
  generator with bare `fails` is rejected;
- a migrated Std adapter keeps its public opaque signature, its behavior tables
  and the fused-contract check (differential outcome, callback and cleanup
  evidence).

## Tests

Corpus run, compile-fail and check cases; source-free and native evidence as
the plan requires.

## Documents and ledgers to update

`language/generators.md` and `roadmap/generator-iterators-plan.md` (rewritten
per IT8/IT9; normative text semantics only, D8), `language/grammar.md` (the
generator grammar: remove the `yield next` production, the contextual `next`
rule and the sentence excluding bare `fails` for generators),
`language/failure.md` ("Future generator failure boundary": remove `yield next`
forwarding and the error-union exclusion), `language/iteration.md`,
`compiler/hir.md` ("Designed generator extension": remove forwarded-step
continuations and terminal-versus-forwarded failure), `compiler/mir.md` (the
designed generator continuation: remove the forwarded yield-next outcome),
`status/language-capabilities.json` (`lang.generator-iterators`),
`status/stdlib-capabilities.json` (`std.generator-iterator-adapters`: drop
"local Error selection" (IT5) and restate callback modes per IT10),
`status/compiler-architecture.json`.

## Flagship use

Replace a hand-written iterator struct in the flagship with a generator.
