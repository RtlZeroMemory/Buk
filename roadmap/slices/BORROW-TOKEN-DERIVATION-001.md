# BORROW-TOKEN-DERIVATION-001: Copies and derivations of a reborrow after a token overwrite keep the old restriction

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow semantics) |
| Depends on | [BORROW-CLOSEOUT-002](BORROW-CLOSEOUT-002.md) member C4 (BA16b) landed |
| Decisions | BA16b, CO-R114 (fail-closed copy rule), CO-R137 (derivations carry the old loan as copies do), CO-R77 (discovered NEW row recorded, not fixed in the sprint) |
| Status | queued (follow-up stub; discovered by rev-c4-1 F1 / rev-c4-2 R2-2, verdict NEW) |

## Goal

BA16b retires a reborrow's loan of a token local `m` when `m` is overwritten, but only when no copy
or derivation of the reborrow is made after the store. A copy (`r3 = r`, `h.S = r`, `Id(r)`) or a
derivation (`r.Prefix(2)`, a helper's `Front(r)`, iterating `r`) made later re-issues the reborrow's
loans by resolving the place `m`, which then names the new referent, so the new value would not keep
the old referent restricted. Today such programs keep the conflict at the overwrite (fail closed,
same verdict as without BA16b). Sound, but imprecise: valid programs are rejected.

## Rule

A copied, forwarded or derived loan inherits the derivation of the loan it copies or derives from:
following the re-issue edge from the copied loan (the `BorrowIssue` copied-descriptor rule,
`copyReachingLoans` / `forwardCopiedDescriptor`) instead of re-resolving the place `m` at the copy
point, `m`'s old loans reach every later copy and derived view. `BorrowAccesses.copiedAfter` then
no longer needs to block the BA16b retirement for a copy or derivation after the store, and an
unsafe use through the copy conflicts at the referent access (the write of `a`, the move, the
reallocation), not at the overwrite. Owners: the copied/derived descriptor rule in `BorrowIssue`
and the derived-carrier walk (`useCarriers`); no relation or `.bki` change expected.

## Verdict

NEW mechanism: derivation edges for copied and derived loans are facts the solver does not record
today (rev-c4-1 fix route (a), deferred under CO-R114's two-hour bound in favour of fail-closed
route (b)). Recorded under CO-R77; wrong-code acceptances are not involved (today's reading is
fail closed).

## Rows

- `precision/token-overwrite-derivation-after-overwrite` (discovered, NEW): copies and derivations
  of the old reborrow after a BA16b overwrite keep the overwrite's conflict. Probes: rev-c4-1
  q06/x19v, rev-c4-2 n23v/n24/sf2; pins below.

## Pinned today (named limits; must flip with this slice)

- `tests/corpus/fail/closeout-c4/token-overwrite-copy-after-overwrite-limit.buk` (q06: valid copy).
- `tests/corpus/fail/closeout-c4/token-overwrite-iterate-after-overwrite-limit.buk` (x19v: iterate).
- `tests/corpus/fail/closeout-c4/token-overwrite-derive-by-helper-after-overwrite-limit.buk`
  (`Front(r)` through a helper).

## Pinned unsafe twins (must stay rejected, SEM202 at the referent access)

- rev-c4-1 F1 set: copy into an existing local, field store and call result, then write the old
  referent, move its owner (`EatList(take xs)`) or reallocate it (`xs.Reserve`): corpus
  `token-overwrite-copy-into-var-*`, `token-overwrite-copy-into-field-*`,
  `token-overwrite-copy-by-call-*`, `token-overwrite-copy-frame-array-escape`,
  `token-overwrite-exclusive-copy-write-source`. These reject at the overwrite today; with
  derivation tracking they must reject at the write/move/reallocation instead.

## Acceptance

The three limit pins flip to `run` cases (42 natively and in a `poison-quarantine-v1` build); the
F1 twins stay rejected with their diagnostics relocated to the referent access; BP-R233 rerun of
the BA16/rr23 probe sets (142 probes) plus the rev-c4-2 copy-route set; `language/borrowing.md`
and decision BA16b drop the copy/derivation limit; census row closed by script.
