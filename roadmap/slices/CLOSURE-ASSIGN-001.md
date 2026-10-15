# CLOSURE-ASSIGN-001: assignment as a closure expression body

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | C (expression grammar of closures) |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; VIEW-PLACES-001 for compound assignment through a write token |
| Unblocks | STD-SYSTEM-001 M3 (`counter.WithLock(\|count\| count += 1)`) |
| Decisions | SR2 (the E2 items the rewrite requires); SR35 (ratified by the owner on 15 October 2026: compound assignment through a write token) |
| Profile | advanced-concurrency once ASYNC-PROTOCOL-001 M1 has landed (SR3), stdlib-core before |
| Status | queued (stub; readiness slice of the Std rewrite plan, filed because ERA1's SYNTAX-ERGO-001 bundle did not deliver this E2 item; bundle (b); design gate open) |

## Goal

The grammar already admits an assignment or compound assignment as a closure's
expression body (`|n| count += n`), but the parser rejects it. This slice
admits it, with a Unit result, as plan §4 requires.

## Why now

STD-SYSTEM-001 M3's lock examples and tests use `WithLock(|count| count += 1)`.
Without this slice they need a block body for a one-statement closure.

## Scope

To be completed at the design gate: parser admission, the Unit type of the
body, and diagnostics for an assignment body where a value is expected.

## Out of scope

Assignment as a general expression outside closure bodies.

## Acceptance

To be numbered at the design gate. At minimum: `|n| count += n` and
`|v| slot = v` parse, bind and run; an assignment body where a non-Unit result
is expected is rejected with a located diagnostic.

## Tests

COR run and fail cases.

## Std use

STD-SYSTEM-001 M3.

## Adoption list

None yet.

## Documents and ledgers to update

`language/syntax.md`, `language/grammar.md` (if the admitted form needs a
note), `language/callables.md`, `status/language-capabilities.json`.

## Flagship use

None required.
