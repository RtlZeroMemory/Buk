# PLANNED-SITE-ORIGIN-001: true source positions for planned cleanup and reclaim sites

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | B |
| Depends on | PERF-VERIFY-001 (landed) |
| Unblocks | exact positions for every borrow witness at a scope exit or an empty join block |
| Decisions | VC1-L (location corrections), PERF-VERIFY-001 ruling R57 F3 |
| Profile | foundation |
| Status | queued (bug stub) |

> **Final Borrow Checker plan (accepted 13 October 2026):** member DIAG of [BORROW-WITNESS-001](BORROW-WITNESS-001.md) (Sprint 3). It renders on the witnesses of that sprint's T3.1; the acceptance below is unchanged.

## Goal

A borrow witness at a planned cleanup execution or storage reclaim reports where the
conflicting move happens, never the function's signature.

## Problem

`BorrowDiagnostics.sourceOrigins` locates a witness at the nearest source point at or before
it in its block, and falls back to the function head when that point is synthetic or absent.
Planned sites are the scope-exit `MirRunCleanups` sites and the end reclaims of goto and exit
blocks. Their blocks can have no real source point at all, so the witness is reported at the
function head. Primitive's relocated rendering gives the same positions. Pinned corpus rows:

- `fail/memory-safety/g4b-y13-option-is-take-read`: SEM202 @ 23:1 (function head);
- `fail/memory-safety/g4b-y16-option-conditional-store-drop-read`: SEM202 @ 25:1;
- their base siblings `g4b-y14-option-in-struct-drop-read` and
  `g10-stable-owner-union-payload-take`: SEM202 @ 22:1.

The reviewer's probes p06, p13, p60, p63, p66 and p68 (PERF-VERIFY-001 PLANS review r1) show the
same fallback.

## Measured attempt (PERF-VERIFY-001, ruling R57 F3)

A fallback only in `sourceOrigins` was tried, applied to every phase's rendering. When the
nearest point was synthetic, it took the block's preceding real point; failing that, the first
real point after it (the terminator's). Results:

- y13 and y16 did not move: their site blocks have no real source point at all.
- `g4b-y14` moved from 22:1 to 22:207, and `g10-stable-owner-union-payload-take` from 22:1 to
  22:187. These are rows outside the ruling's allowance.

So the attempt was not adopted (reverted, never committed).

## Scope

- Lowering records a real source point for each scope exit (the closing brace, or the statement
  that leaves the scope: `return`, `break`, `continue`, the end of an `if` arm). Planned sites
  then resolve through the ordinary nearest-point rule, in every phase.
- Decide per row with the owner whether the siblings' 22:1 positions move to the scope exit
  (a VC1-L-class location correction, listed case by case).

## Acceptance

- y13, y16, y14 and g10-stable-owner report the scope exit or the conflicting statement, with
  the headers updated and each change listed with its cause.
- No other corpus position changes.
