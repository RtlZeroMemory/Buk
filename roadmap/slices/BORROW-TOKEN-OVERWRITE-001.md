# BORROW-TOKEN-OVERWRITE-001: Overwriting a write-token variable transfers its view restrictions

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow semantics) |
| Depends on | [BORROW-QUALIFY-001](BORROW-QUALIFY-001.md) landed |
| Decisions | BA16b (decided under the owner's delegation, BP-R167); BP-R221 (carried) |
| Status | queued (follow-up stub; residual of BORROW-PRECISION-001, verdict NEW) |

## Goal

`let r = m.AsSpan()` issues a shared loan of the token variable `m`, which itself carries the
exclusive loan of `a` it was created with. Overwriting `m` (`m = b.AsMutableSpan()`) and writing
through the new `m` then conflicts with the loan of `m` (SEM202), although `m` now names `b` and
`r` still reads `a`. Sound, but imprecise.

## Rule

At an overwrite of a whole write-token local `m` (a store or initialization of `m`, not a write
through `m`), for each live loan `L` of a place rooted at `m` whose carriers do not include `m`:
1. every carrier of `L` becomes a carrier of each loan `m` carried before the overwrite, keeping
   the source loan's kind, so `r` keeps `a` restricted while `r` lives;
2. `L` is retired at the overwrite point (a kill with its witness);
3. non-loan facts that `m` carried transfer the same way; a fact that cannot transfer (an unknown
   or imported carrier with no issue) keeps today's conflict (fail closed).
Unchanged: partial writes of `m`, writes through `m`, let-moves of `m` (BA16/BA9(6)), `m` captured
by a closure or held in an aggregate. Owners: `BorrowSolve` (the kill and transfer beside the
existing store kills) and the carrier sets of the collected loans; no relation or `.bki` change.

## Verdict

NEW mechanism: a dependency transfer at an overwrite is a new solver fact, not a repair of an
existing reading (BP-R221).

## Rows

- `plan-disposition/Precision queue: overwritten-carrier/reassignment survivors (rr23/PP-04)`
  (residual, NEW) and its probe `rr23-token-var-reassigned-old-reborrow.buk`.

## Pinned unsafe twins (must stay rejected, SEM202)

- Write `a` while `r` lives after the overwrite; overwrite `m` with a token of `a` itself and write
  through it while `r` lives; an exclusive reborrow `let r = m.AsMutableSpan()` then overwrite and
  read `a`; an overwrite inside a loop with `r` from the previous iteration. The let-move case
  `d5-p16` stays unchanged.

## Acceptance

The rr23 valid neighbour runs 42 natively and in a `poison-quarantine-v1` build; the twins above
are located rejections; full matrix snapshot compare; census rows closed by script.
