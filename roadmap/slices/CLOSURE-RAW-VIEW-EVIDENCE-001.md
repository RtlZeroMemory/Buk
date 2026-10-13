# CLOSURE-RAW-VIEW-EVIDENCE-001: a raw view reconstructed inside a closure fails HIR verification

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (unsafe evidence) |
| Depends on | PERF-IDENTITY-001 (landed) |
| Unblocks | raw-view reconstruction in closures |
| Decisions | none yet |
| Profile | foundation |
| Status | queued (bug stub) |

> **Final Borrow Checker plan (accepted 13 October 2026):** member TOTAL of [BORROW-CORE-001](BORROW-CORE-001.md) (Sprint 2, task T2.13). Its internal-error census row (claim C34) closes with an executed regression; the acceptance below is unchanged.

## Goal

A valid program that reconstructs a raw view (`View.FromRaw`) inside a closure builds and runs:
the unsafe-evidence site names the function whose body HIR verification checks.

## Problem

Confirmed pre-existing at `68061041` by PERF-IDENTITY-001 member SYNTAX (rulings R59, R78):
`bukc build` fails with infrastructure `HIR083 unsafe evidence does not authenticate this raw view
reconstruction site`. The reconstruction site records its enclosing declaration's name, while HIR
verification checks the closure body under its thunk's name. ID1 changed the thunk's name, not
the mismatch. Pinned by `GeneratedNameTests` "known defect: a raw view reconstructed inside a
closure fails verification" (its program is the repro).

## Scope

- Record the site under the thunk that owns the body (one owner of site naming; no special case
  in the verifier); keep the authentication strict.
- Regression: the pinned test becomes a build-and-run case (exit 42); a hostile case where the
  evidence names another function stays refused.
