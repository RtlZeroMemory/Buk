# DEFAULT-PARAM-001: default parameter values and named union payloads

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | C (declaration and call syntax; projection of defaults into `.bki`) |
| Depends on | E0 of the [Std rewrite plan](../stdlib-rewrite-plan.md) (BORROW-QUALIFY-001); none across lanes otherwise |
| Unblocks | STD-CORE-001 M3 (compare-exchange results with named payloads); STD-MEMORY-001 M4 (P4.2: default parameter values in the owners' signatures); STD-SYSTEM-001 M4 (`Spawn`'s `stackBytes` and `name` defaults); STD-COLLECTIONS-001 M1 (`HashMap.Create(seed: HashSeed = HashSeed.Fresh(), …)`) |
| Decisions | SR2 (the E2 items the rewrite requires) |
| Profile | advanced-concurrency once ASYNC-PROTOCOL-001 M1 has landed (SR3), stdlib-core before |
| Status | queued (stub; readiness slice of the Std rewrite plan, filed because ERA1's SYNTAX-ERGO-001 bundle did not deliver these E2 items; design gate open) |

## Goal

Two E2 items of the plan's final source idiom (plan §4, SR2) that ERA1 did not
deliver:
- **Default parameter values.** A parameter may declare `name: T = expression`.
  The default is a Direct, infallible, non-allocating expression, evaluated in
  the caller at each call that omits the argument, so
  `seed: HashSeed = HashSeed.Fresh()` gives every map its own seed.
- **Named union payloads.** A union case may name its payload fields, as
  STD-CORE-001 M3's compare-exchange results are written, instead of
  positional tuple payloads.

## Why now

STD-CORE-001 M3 and STD-COLLECTIONS-001 M1 write their public signatures with
these forms. Without them those APIs would ship spellings the rewrite then has
to migrate.

## Scope

To be completed at the design gate, which settles:
- default-value grammar and its interaction with named arguments, `in:`
  storage parameters, generics and overload-free naming (SEM090);
- how a default is projected into `.bki` and re-evaluated by a source-free
  consumer;
- named payload syntax in declarations, construction and patterns, and its
  relation to tuple payloads.

## Out of scope

Defaults that allocate, fail or suspend; named arguments in general beyond what
defaults need.

## Acceptance

To be numbered at the design gate. At minimum: a call omitting a defaulted
argument evaluates the default once per call in the caller; a default that is
not Direct, infallible and non-allocating is rejected; a named payload is
constructed and matched by name; both forms work source-free.

## Tests

COR run and fail cases; SF cases for projected defaults.

## Std use

STD-CORE-001 M3; STD-COLLECTIONS-001 M1.

## Adoption list

None yet.

## Documents and ledgers to update

`language/syntax.md`, `language/grammar.md`, `language/types.md`,
`status/language-capabilities.json`.

## Flagship use

None required; the Std APIs above are its use.
