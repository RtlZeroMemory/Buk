# BORROW-CLOSEOUT-001 CLOSEOUT-C record: token-referent retention precision

Writer CLOSEOUT-C, branch `slice/borrow-closeout-c-001`, from FINAL-INT `a8c896787`. Design:
coordination `closeout/designs/token-residuals.md` (BP-R167, BP-R173, BP-R176). Census rows are
closed by `closeout-c-census.py` in this directory (re-runnable, idempotent).

## BP-R176: a token-holding literal aggregate's other parts (main miscompile), `17b0778a6`

- Program: `K(slot, take Pair { T: w2, L: take l2 })`, K moving `p.L` into `slot`, `l2` in scratch.
  Accepted on main `6383be76b` and FINAL-INT `9d4f8c57f` (oracle build: exit 0xDDDDDDDE).
- Fix: `BorrowIssue.writeTokenRetentions.keeps` returns every dependency kept; an aggregate that
  holds a token also keeps its value's allocation backing. Cherry-picked into Sprint 2 (BP-R188).
- Pins: `fail/memory-safety/scratch-claim-container-token-pair-literal-sibling` (SEM329),
  `-pair-local-sibling` (SEM329, unchanged), `run/.../token-pair-literal-sibling-outer-valid` (42).

## Rows 1 and 2: the callee write fact

- `residual/token-allocator-or-look-claim-retained` (q4, q5, r4) and
  `residual/token-referent-buffer-backing` (r3b).
- Rule: a write-token argument keeps nothing in its referent when the call's applied access summary
  exists and has no non-Look access of that parameter's root (`BorrowIssue.callWrites`, threaded
  through `BorrowCalls.retainingCalls`). The summary's producer records every write, Take, Look pass,
  capture and local copy of a Look token as a Change, and the access check already relies on it.
  No new `.bki` fact: the access summary is projected and authenticated today.
- Pins moved from `fail/` to `run/`: `scratch-claim-container-token-{allocator,look,referent,buffer}-unstored-valid`
  (and their `tests/borrow-matrix/g10b` mirrors). New unsafe twins:
  `fail/.../scratch-claim-container-token-copy-written` and `-token-forwarded-written` (SEM329).
  Source-free pairs: `tests/borrow-matrix/closeout-c/sf-token-*` (four valid, one writing twin).
- Limit kept: a Look pass of the token to a read-only callee is still a Change (summary
  transitivity, PP-05). r3b's variant whose callee moves contents into `a` keeps the whole referent
  backing (BP-R82).

## Evidence (rows 1, 2 and BP-R176)

| Run | Result |
| --- | --- |
| Corpus `DisplayName~scratch-claim-container`, Production | 95/95, TRX `.buk/test-results/675069e0de454a2aa0998410670fedbd/` |
| Same, `BUK_VERIFY=shadow-assert` | 95/95, TRX `.buk/test-results/2620ff6c3c3441aa9b989af6eddbf52a/` |
| Oracle-build matrix snapshot (shadow-assert) of the 95 corpus pins, `tests/borrow-matrix/g10b`, probes | 0 header mismatches; every g10b case `ok` except two pre-existing SEM358 false rejections (`g10b-sf-closure-owner`, `sf-scratch-claim-token-put-valid`, same on the base compiler) |
| `tests/borrow-matrix/closeout-c`, source-path and published-artifact, oracle builds | four valid 42, writing twin SEM329, in both modes |
| `BorrowBaselineLedgerTests` after the census script | 93/93, TRX `.buk/test-results/ed27aa1224a0491eb3831cf49e9c2306/` |

Pre-existing finding (not in this lane): a closure literal capturing a Look token
(`var f: func change() = || { slot.Replace(...) }`) is an internal `HIR079 invalid callable capture`
on the base compiler too (probe `.buk/cc/probes/h3-closure.buk`, reported to the coordinator).
