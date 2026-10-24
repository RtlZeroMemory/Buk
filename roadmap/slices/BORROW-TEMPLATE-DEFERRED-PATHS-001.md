# BORROW-TEMPLATE-DEFERRED-PATHS-001: a template contract that states its own facts and defers open paths

| Field | Value |
| --- | --- |
| Lane | C |
| Owner | lane C (relation inference, `.bki` contract projection and import) |
| Minimum review tier | C (borrow semantics, projection) |
| Depends on | [BORROW-QUALIFY-001](BORROW-QUALIFY-001.md) landed |
| Decisions | ruling BP-R235 (21 October 2026), from BP-R227; closed by CO-R31, CO-R63, CO-R65 and CO-R78 (BORROW-CLOSEOUT-002 C2) |
| Profile | stdlib-core |
| Status | closed: no defect (BORROW-CLOSEOUT-002 C2); the mixed contract form is recorded as a future need |

## Goal (as filed)

A generic template whose result carries its own backing and also holds an open-typed value read
through an associated relation no conformance selects would publish a mixed contract: its own facts,
plus the open paths deferred to each application's reading.

## Outcome

BORROW-CLOSEOUT-002 C2 re-verified the row (CO-R65 (1)). No program is rejected or miscompiled for want
of the mixed form:
- The filed probe `sf-open-element-pair-valid` runs 42 in both library modes. The SwapSlot cell was
  repaired by the spilled-exchange reading, and its source-free pair is pinned
  (`tests/borrow-matrix/closeout-b/sf-generic-replace-slot-*`).
- A Std-rewrite-shaped generic container was run in both library modes (element views, two borrowed
  fields, insert-or-get through a callable, generic callers with a non-view type argument):
  `closeout-b/sf-container-element-views-valid` and `sf-container-pull-callable-valid` run 42.
- The one defect the re-verification found is soundness #12: a result described through one path while
  an invoked callable's result is published as unbacked. It is not a missing contract form. C2 fixed it
  at the caller-default owner (one predicate, `MirRelationCatalog.callerDefaultSource`) and in BP-R236
  part 2. Its pins are `closeout-b/sf-container-pull-callable-escape` and `sf-callable-mixed-exit-*`, plus
  `fail/borrow-closeout/described-exit-beside-*` and `callable-exit-beside-*`.

A deferring template publishes no result fact, and its applications read the caller default. That
reading is fail-closed. A mixed described/deferred contract (its `.bki` atom and cohort step were
prototyped and stripped under CO-R31) is a future need: build it when a Std-rewrite template with
own facts and an unnamed open origin is falsely rejected.
