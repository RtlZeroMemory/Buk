# GENERIC-FAILS-HEADER-ORDER-001: a generic bare-`fails` template applied before its inference completes was rejected

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | B |
| Depends on | PERF-IDENTITY-001 (landed) |
| Unblocks | declaration-order independence of bare `fails` inference |
| Decisions | R63 (defect fix, PERF-IDENTITY-001) |
| Profile | foundation |
| Status | fixed by PERF-IDENTITY-001 (FRONT, T4.7 phase 1) |

## Goal

Language semantics never depend on declaration order: `F() fails { try G(1, code) }` declared
before a generic bare-`fails` `G[T]` is admitted exactly as when `G` comes first.

## Problem and fix

Confirmed at `68061041` (ruling R63): a stale applied header of the generic bare-`fails`
template, recorded by the first, speculative inference request, made acceptance depend on
declaration order (SEM129 when `F` comes first). PERF-IDENTITY-001's FRONT member discards
speculative inference frames (overlay discard, T4.7 phase 1), which fixes it; the acceptance
change is a listed defect fix of the sprint. Regression: `BinderNodeTests` "a generic bare-fails
template applied before its inference completes is admitted" (red at `68061041`).
