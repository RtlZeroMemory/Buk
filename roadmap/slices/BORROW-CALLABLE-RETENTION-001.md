# BORROW-CALLABLE-RETENTION-001: Retention and failure facts on callable types

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow semantics, callable identity, `.bki`) |
| Depends on | [BORROW-QUALIFY-001](BORROW-QUALIFY-001.md) landed |
| Decisions | FR1, EL1, CALLABLE-WIDEN1 (BP-R224); BP-R221 (carried) |
| Status | queued (follow-up stub; residuals of BORROW-PRECISION-001, verdict NEW) |

## Goal

A callable type states result relations (EL1) but no retention into its environment and no
failure facts. Three sound programs are rejected for that reason:
- FR-05: a closure storing its Take input into a list it captures by Change (SEM359): the call
  site cannot see the retention into the captured environment;
- FR-06: a consumed `func take` environment as a transfer source (SEM357): callers cannot follow
  the captures into the result;
- IE-40: a closure that fails with a borrow (`fail a.AsSpan()` inside a `Scope[Span[u8]]` body):
  callable types state no failure facts, so the borrowed payload stays rejected.

## Verdict

NEW mechanism: callable types gain retention facts (the environment as a retention target and as
a transfer source) and failure facts, carried in callable-type identity and `.bki`, with
forged-input refusal at the importer and the coercion rule of CALLABLE-WIDEN1 extended to them.
No existing relation reading expresses them (BP-R221).

## Rows

- `backlog/FR-05`, `backlog/FR-06`;
- `backlog/IE-40`, `live-matrix-mark/tests/borrow-matrix/g1c/ie40-scope-fail-span-read-after.buk`
  and its `qualification-residual` twin (residual, NEW).

## Pinned unsafe twins (must stay rejected)

`tests/borrow-matrix/g1c/ie40-scope-fail-span-escape.buk`; the CALLABLE-WIDEN1 pins (`el1` and
the readingless closure-environment twin, SEM357); a closure retaining a scratch-region value into
its Change-captured environment (rejected at the scratch exit).

## Acceptance

Each valid row runs 42 natively and in a `poison-quarantine-v1` build, from source and
source-free; an implied callable reading and its equivalent annotation keep one type and `.bki`
key.
