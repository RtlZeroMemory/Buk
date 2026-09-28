# BORROW-OWNERS-005: one definition of Copy, MoveOnly, MustDrop and the builtin ownership tables

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow and ownership) |
| Depends on | [BORROW-STORY-001](BORROW-STORY-001.md) slice B4 |
| Unblocks | the program exit criteria of BM1; see the audit section 10.5 |
| Decisions | BM1, BA3, BA4, greenfield one-owner rule |
| Profile | stdlib-core |
| Status | landed (BORROW-STORY-001 slice B4) |

## Goal

Copy, MoveOnly, MustDrop and storage-owner membership are decided by one builtin table and one shape interface per layer catalog, and every Copy or MustDrop query passes its proven bounds explicitly.

## Why now

Stage 4 of BM1. Eleven Copy adapters, nine builtin Copy lists, four MoveOnly tables and six MustDrop adapters drift; the binder's Copy-bound gate treats write tokens as Copy (H-17), declaration MustDrop misses fixed arrays (H-13), and empty-bound wrappers reach 62 verifier sites (H-21's family). ([audit](../assessments/borrow-audit-2026-09.md), sections 4, 5.6 and 9).

## Scope

- One builtin ownership table in `OwnershipObligations` (Copy scalars, MoveOnly builtins including write tokens, `Atomic`, `Out`, `OutPtr`, `Uninit`, storage owners); the adapters map their catalog to shapes and call it.
- The bound becomes a required argument; delete `HirTypes.dispositionCopyWithFacts`-style empty-bound wrappers and the discarded `_visiting` parameters.
- `findDefinition` for declaration MustDrop sees fixed arrays.
- The BA4 architecture gate for these predicates, with a shrinking allowlist.

## Acceptance

- `Dup[T](x: T): T requires T: Copy` with a `MutableSpan` is SEM095 at the call; `view struct V { Items: [Handle; 2]; }` with a MustDrop `Handle` is SEM158.
- The 147 `Set.empty` literals of the census are gone.
- The replaced producer is deleted in the same change (greenfield); a search
  shows no remaining caller.
- BORROW-MATRIX-001's snapshot changes only where this spec says; every change
  is listed in the review report.

## Closes

BR-82, BR-89; H-13, H-17; the D7 rows of section 9.1.

## Revised after the cross-check

From the [audit](../assessments/borrow-audit-2026-09.md), section 12.
- The revised BA4 applies: one canonical typed catalog; constructing an
  accepted Copy proof or authenticated fact is restricted to its owning
  admission mechanism; per-layer adapters are explicit and have shared
  agreement tests over representative shapes; unknown stays distinct from
  proven absence.
- A required bound argument is not enough on its own (a caller can pass the
  wrong empty set); concrete contexts may legitimately have no bounds.
- `[Handle; 0]` gets a deliberate rule instead of inheriting a positive-length
  array's obligation.
- MustDrop, StorageReclaim and cleanup eligibility stay distinct predicates.
- H-13 is a confirmed invalid declaration admission; its P1 consequence is not
  demonstrated. Slice B1 fixes it first; this spec keeps the structural fix.

## Closed by

BORROW-STORY-001 slice B4 (`4dd681fc`): one builtin ownership table and typed CopyBounds. Remaining CopyBounds.concrete sites and the take-failure summaries are in the [borrow backlog](../assessments/borrow-backlog-2026-09.md).
