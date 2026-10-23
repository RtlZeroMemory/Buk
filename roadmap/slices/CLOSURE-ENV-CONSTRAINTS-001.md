# CLOSURE-ENV-CONSTRAINTS-001: a closure environment of a generic body carries its associated constraints

| Field | Value |
| --- | --- |
| Lane | G |
| Owner | lane G (closure environment templates, generic type application metadata) |
| Minimum review tier | B |
| Depends on | [BORROW-QUALIFY-001](BORROW-QUALIFY-001.md) landed |
| Decisions | rulings BP-R257 (c), BP-R257f (21 October 2026) |
| Profile | stdlib-core |
| Status | absorbed into [BORROW-CLOSEOUT-002](BORROW-CLOSEOUT-002.md) as member C11 (decision CLOSEOUT-NEXT3, 23 October 2026); this file keeps the goal, evidence and done-when |

## Goal

A closure inside a generic body that captures a value of an associated type (`take item: I.Item`
under `requires I: Iterator`) produces generic metadata HIR verification accepts.

## Why

`let put: scoped func take() = [change items, take item] || items.AddReserved(take item)` inside
`GatherStep[I]` fails in both verification modes with the internal invariant `HIR023 invalid generic
type application metadata: associated constraint #235 slot=#120 subject=#234 interface=#11`
(`HirTypes` application metadata check). It reproduces identically on landed main 6560eba58.
Suspected site (a reading, not a reproduction): `ClosureBinding.environmentHeader` builds the
environment template with `Constraints = []`, so the environment parameter's `.Item` application has
no `Iterator` constraint. The programme's seven `ClosureBinding.fs` commits touch only the capture
demand walker and capture origins, not this site (BP-R257f). Fail-closed; no wrong code. Census row
`internal-error/closure-env-associated-constraint-HIR023` (unassigned); probe
`roadmap/assessments/borrow-final-ice-001/probes/closure-env-associated-constraint.buk`.

## Done when

The probe reaches its borrow verdict (SEM351 at the store, as the closure-free `lend-mutate` form);
a valid twin runs 42 natively and in an oracle build; both verification modes agree.
