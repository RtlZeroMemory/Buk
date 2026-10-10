# PERF-REDUNDANT-001 member BORROW: completion matrix

Member BORROW of [PERF-REDUNDANT-001](../../../slices/PERF-REDUNDANT-001.md)
(task T1.8, plan [§10.2](../../../compiler-performance-plan.md#102-sprint-1-perf-redundant-001)).
Branch `slice/perf-redundant-001-borrow`, base `5ee3fece`. Tier C; review
surface: borrow analyses (memo exactness, charge replay, diagnostic and witness
identity).

Dispositions: `open`, `implemented-unverified`, `done`, `killed`,
`skipped-ruling`, `dependency(<member>)`, `out-of-scope(<reason>, <spec>)`.

## Tasks

| Item | Disposition | Evidence | Notes |
| --- | --- | --- | --- |
| T1.8(a) `Relations.orderedLoans` becomes an array | open | | |
| T1.8(b) `LiveLoans`/`ReservedChanges`/`ActiveChanges` become a lazy result the tests force | open | | |
| T1.8(c) Provenance runs only for functions with `MirViewFromRaw`, `MirMutViewFromRaw`, `MirSpanFromRaw`, `MirMutableSpanFromRaw` | open | | ruling §10.2 |
| T1.8(d) per-function memos: `tokenRetentions`, `viewedSteps`, `viewedAliases` by (repoints, place); `recursionCut` by place; the two unmemoized reaching variants | open | | |
| T1.8(e) `loanUses`: reachability before per-point places; issue-independent places once per function | open | | |
| T1.8(f) borrow-check reuse at Instantiated/Specialized | skipped-ruling | ruling §10.2, journal R6 | Sprint 3 deletes those certificates |

## Invariants

| Item | Disposition | Evidence | Notes |
| --- | --- | --- | --- |
| mirWork bit-exact (`numeric-policy -Strict` at parent and each task commit) | open | | |
| Work counters deciding MIR061/BND001 replay identical charges | open | | |
| Identical diagnostics and witnesses (Relations error sort by text kept) | open | | |
| Identical outputs | open | | |

## Tests

| Item | Disposition | Evidence | Notes |
| --- | --- | --- | --- |
| `BorrowRelationTests` (reads switched to the lazy result) | open | | |
| `MirBorrowTests` | open | | |
| Borrow-matrix sample (`Category=BorrowMatrixSample`) | open | | |
| Corpus `fail/memory-safety`, `run/memory-safety` | open | | |
| Corpus `fail/borrow-*`, `run/borrow-*` | open | | |
| `FactProducerGateTests` (Borrow* size limits, Provenance ratchet) | open | | |

## Acceptance

| Item | Disposition | Evidence | Notes |
| --- | --- | --- | --- |
| 50k edit MIR chain (`sf-mir-codegen-ready` inclusive) falls >= 15% (A/B, N >= 5, indicative, shared machine) | open | | |
| KILL: no diagnostic, witness or work-limit outcome change | open | | |
