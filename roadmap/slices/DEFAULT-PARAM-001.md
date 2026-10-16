# DEFAULT-PARAM-001: default parameter values

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | C (declaration and call syntax; projection of defaults into `.bki`) |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; none across lanes otherwise |
| Unblocks | STD-MEMORY-001 M4 (P4.2: default parameter values in the owners' signatures); STD-SYSTEM-001 M4 (`Spawn`'s `stackBytes` and `name` defaults); STD-COLLECTIONS-001 M1 (`HashMap.Create(seed: HashSeed = HashSeed.Fresh(), …)`) |
| Decisions | SR2 (the E2 items the rewrite requires) |
| Profile | advanced-concurrency once ASYNC-PROTOCOL-001 M1 has landed (SR3), stdlib-core before |
| Status | queued (stub; readiness slice of the Std rewrite plan, filed because ERA1's SYNTAX-ERGO-001 bundle did not deliver this E2 item; bundle (e); design gate open) |

## Goal

Default parameter values, an E2 item of the plan's final source idiom (plan §4,
SR2) that ERA1 did not deliver. The syntax is already fixed by
`language/grammar.md`'s `parameter` production
(`[ passing_mode ], parameter_name, ":", type, [ "=", expression ]`); no parser
admits it today and no language owner states its semantics. A default is a
Direct, infallible, non-allocating expression, evaluated in the caller at each
call that omits the argument, so `seed: HashSeed = HashSeed.Fresh()` gives
every map its own seed. Named union payloads are a separate feature,
[NAMED-PAYLOAD-001](NAMED-PAYLOAD-001.md).

## Why now

STD-COLLECTIONS-001 M1, STD-MEMORY-001 M4 and STD-SYSTEM-001 M4 write their
public signatures with defaults. Without them those APIs would ship spellings
the rewrite then has to migrate.

## Scope

To be completed at the design gate, which settles semantics only (the
grammar is fixed):
- per-call evaluation in the caller, and the Direct, infallible,
  non-allocating rule;
- interaction with named arguments, `in:` storage parameters, generics and
  overload-free naming (SEM090);
- projection of a default into `.bki` and its re-evaluation by a source-free
  consumer.

## Out of scope

Defaults that allocate, fail or suspend; named arguments in general beyond what
defaults need.

## Acceptance

To be numbered at the design gate. At minimum: a call omitting a defaulted
argument evaluates the default once per call in the caller; a default that is
not Direct, infallible and non-allocating is rejected; defaults work
source-free.

## Tests

COR run and fail cases; SF cases for projected defaults.

## Std use

STD-COLLECTIONS-001 M1; STD-MEMORY-001 M4; STD-SYSTEM-001 M4.

## Adoption list

None yet.

## Documents and ledgers to update

`language/syntax.md`, `language/grammar.md`, `language/types.md`,
`status/language-capabilities.json`.

## Flagship use

None required; the Std APIs above are its use.
