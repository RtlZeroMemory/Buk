# BORROW-OWNERS-007: exhaustive fact producers and the architecture gates

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow and ownership) |
| Depends on | BORROW-OWNERS-001…006 |
| Unblocks | the program exit criteria of BM1; see the audit section 10.5 |
| Decisions | BM1, BA3, BA4, greenfield one-owner rule |
| Profile | stdlib-core |
| Status | queued |

## Goal

No fact producer of the borrow checker has a wildcard arm over MIR value, instruction or terminator kinds, or over bound expression kinds; the size ceiling and the one-definition gate run in `check`.

## Why now

Stage 4 of BM1. The audit classified the catch-alls of every fact producer; the unconfirmed SUSPECT arms (section 4.3) remain hypotheses that exhaustive matching turns into compile errors to resolve one by one. ([audit](../assessments/borrow-audit-2026-09.md), sections 4, 5.6 and 9).

## Scope

- Replace each wildcard arm in the producer modules with explicit arms; each arm that returns "no loan" or "no access" names why.
- The BA3 exhaustive-match test with an empty allowlist.
- Probe each formerly SUSPECT arm with a corpus case (thunks in aggregates, `MirScopeSpawn`, `MirAwait` over a borrowing call, same-call event conflicts).

## Acceptance

- The architecture tests (BA3, BA4) pass with empty allowlists for the borrow facts.
- The replaced producer is deleted in the same change (greenfield); a search
  shows no remaining caller.
- BORROW-MATRIX-001's snapshot changes only where this spec says; every change
  is listed in the review report.

## Closes

the D2 section 4.3 list; exit criteria 2-4 of the audit's section 10.5.
