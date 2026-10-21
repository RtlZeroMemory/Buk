# CLOSURE-RAW-VIEW-EVIDENCE-001: a raw view reconstructed inside a closure fails HIR verification

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (unsafe evidence) |
| Depends on | PERF-IDENTITY-001 (landed) |
| Unblocks | raw-view reconstruction in closures |
| Decisions | none yet |
| Profile | foundation |
| Status | implemented (TV-2, TV-2b, TV-2c: the generated thunk is the unsafe-evidence site) on the TOTAL-VERIFY member branch of [BORROW-CORE-001](BORROW-CORE-001.md); lands with that sprint ([member matrix](../assessments/borrow-core-001/members/total-verify.md)) |

> **Final Borrow Checker plan (accepted 13 October 2026):** member TOTAL of [BORROW-CORE-001](BORROW-CORE-001.md) (Sprint 2, task T2.13). Its internal-error census row (claim C34) closes with an executed regression; the acceptance below is unchanged.

## Goal

A program that reconstructs a raw view (`View.FromRaw`) inside a closure or defer gets an ordinary
outcome, never the infrastructure HIR083: the unsafe-evidence site names the generated thunk
whose body HIR verification checks, with that thunk's caller obligation. A closure body is not
implicitly unsafe ([unsafe and FFI](../../language/unsafe-ffi.md): an `unsafe func`'s "body is not
implicitly unsafe"), and an escaping closure can run after its enclosing call's precondition
window has closed, so it never inherits the enclosing `unsafe func`'s assertions (ruling BP-R62,
amending this goal's earlier "builds and runs"). The pinned program is therefore a located
SEM397 at the closure.

## Problem

Confirmed pre-existing at `68061041` by PERF-IDENTITY-001 member SYNTAX (rulings R59, R78):
`bukc build` fails with infrastructure `HIR083 unsafe evidence does not authenticate this raw view
reconstruction site`. The reconstruction site records its enclosing declaration's name, while HIR
verification checks the closure body under its thunk's name. ID1 changed the thunk's name, not
the mismatch. Pinned by `GeneratedNameTests` "known defect: a raw view reconstructed inside a
closure fails verification" (its program is the repro).

## Scope

- Record the site under the thunk that owns the body (one owner of site naming; no special case
  in the verifier); keep the authentication strict. The asserted proof classes follow the same
  owner (a thunk asserts none).
- Regressions (BP-R62): the pinned test becomes compile-fail SEM397 for a nested closure and for a
  defer; a HIR test pins that each site names its thunk; forged evidence naming the enclosing
  declaration or a sibling thunk, or asserting the declaration's proof classes, stays HIR083;
  corpus `tests/corpus/fail/closure-raw-view-sem397.buk`.
