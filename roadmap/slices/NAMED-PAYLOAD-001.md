# NAMED-PAYLOAD-001: named union payloads

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | C (union declarations, construction, patterns and projection) |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; none across lanes otherwise |
| Unblocks | STD-CORE-001 M3 (the compare-exchange results, for example `Exchanged { Previous: T }`); STD-COLLECTIONS-001 M1; STD-PLATFORM-002 (for example `FlushAndClose { Flush: IoError, Close: IoError }`) |
| Decisions | SR2 (the E2 items the rewrite requires) |
| Profile | advanced-concurrency once ASYNC-PROTOCOL-001 M1 has landed (SR3), stdlib-core before |
| Status | queued (stub; readiness slice of the Std rewrite plan, split from DEFAULT-PARAM-001 by coordinator ruling BP-R70, because ERA1's SYNTAX-ERGO-001 bundle did not deliver this E2 item; bundle (e); design gate open) |

## Goal

A union case may name its payload fields. The syntax is already fixed by
`language/grammar.md`: `sum_case` admits a `variant_product`
(`{ name: type [= expression], … }`, field defaults included), and patterns use
`product_pattern` after a case path. No parser admits the declaration form
today, and no language owner states its semantics.

## Why now

STD-CORE-001 M3 writes the compare-exchange results with named payloads;
without them the public API would ship positional payloads the rewrite then
migrates.

## Scope

To be completed at the design gate, which settles semantics only (the
grammar is fixed): construction and matching by name, field defaults inside a
variant product, layout and projection into `.bki`, and the relation to
positional payloads (no second spelling for the same case).

## Out of scope

Named fields for tuple payloads; anonymous record types.

## Acceptance

To be numbered at the design gate. At minimum: a named payload is declared,
constructed and matched by name (`.Exchanged { Previous: p }`); a missing or
unknown field is rejected naming it; the form works source-free.

## Tests

COR run and fail cases; SF cases.

## Std use

STD-CORE-001 M3.

## Adoption list

None yet.

## Documents and ledgers to update

`language/types.md`, `language/control-patterns.md`,
`status/language-capabilities.json`.

## Flagship use

None required.
