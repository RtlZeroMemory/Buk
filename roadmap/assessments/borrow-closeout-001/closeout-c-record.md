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

## Row 3: write tokens held inside Take aggregates

- `residual/token-inside-aggregate-callee-store`: i3, j1, j2, x11, x8, n1, n3, n4, n5, z6 and the
  JOIN Keep3 shape (`run/control/fallible-take-mutable-alias-aggregate-token-valid`).
- Caller (`BorrowIssue.writeTokenRetentions`): the targets are every top-level token the call may
  write and every token a Take argument holds at a plain field path (struct, view struct or tuple
  fields; a token whose referent can hold a token is left out). The value passed there is the
  literal's field operand or the field of the named argument; an unnamed one is rejected as for a
  top-level token. Each target keeps every other input (`keeps`), the other parts of its own holder
  (the holder's allocation backing, BP-R176) and the referent backing of every token a Take input
  holds at a plain path.
- Callee (`BorrowForwarding.retainedHeldToken`): a store through such a token, or a source read
  through one, is treated as through a top-level token only when all of these hold (the soundness
  core, BP-R194):
  1. the holder is a Take parameter that is not itself a token;
  2. the place has exactly one token prefix, reached through struct, view struct or tuple fields only;
  3. no token below it whose referent can hold a token (BP-R92 nested shapes stay fail-closed);
  4. the body never rebinds the path: no `MirInitializeLocal`/`MirStoreLocal` of the holder, no
     `MirStoreField` of the holder at or above the path, no Change pass of the holder or of a place
     at or above the path, no closure capture of the holder, no deferred-thunk capture of it;
  5. the body is not a cleanup (`IsCleanup`: an implicit call that no caller retention covers) and
     not a closure body (its captures are not passed through a call).
  Every other held-token store keeps the BP-R89 to BP-R92 fail-closed rule.
- Pins: the ten `-outer` twins and the Keep3 shape moved to `run/` as `-valid` (with their g10b
  mirrors); the ten unsafe twins are now rejected at the caller (SEM329, or SEM351 for a claim);
  `fail/memory-safety/scratch-claim-container-token-held-token-change-source` pins n5 with a
  Change holder (still fail-closed). Member probes `tests/borrow-matrix/closeout-c/agg-*` (20):
  rebinding by a Change pass (a4), by a field store (r2), by a top-level reassignment (r1), a var
  holder rebuilt or its field reassigned (b13, b15), a picked token (b14), a token moved into a
  local (b16), a nested holder (b17), a tuple literal (b18), forwarding (b19), two holders (b20),
  a call-result holder (a3), a callable value (a10), a closure body (a6), a cleanup body (a7), and
  their valid twins.
- Open, NEW (dated 2026-10-17, attempted under BP-R194): z1, z2 and z4, a token inside another
  token's referent (gap `nested-token-referent-retention`). All three reach the outer token through a
  span over a fixed-array element (`vws[0]`), the only way to lend a local struct by token. A sound
  caller retention must name the tokens that element holds at the call, which depends on every write
  into that storage through any alias before the call (span element writes, Set or Replace through
  other tokens, Change passes of the array, span or token); the view-origin facts
  (`BorrowIssue.viewedSteps`) name only local initializers and field stores. Admitting the store on
  the initializer alone would misdirect the retention after such a write, so it needs a
  flow-sensitive alias-write fact for view-holding storage, a new mechanism; the callee keeps the
  BP-R92 fail-closed rule and the unsafe twins stay pinned.

## Row-3 hardening and the sibling-part miscompile (BP-R196)

- Self-review probe c1 found that the first row-3 commit `6ce3f4b7b` admitted a closure moved from
  one held token's referent to a sibling held token (the base rejected it). The cause also hid a
  main miscompile: the callee skipped every source rooted at the target parameter, so a sibling
  part of a Take aggregate (a span of a scratch list, a span of a block-local, a callable) stored
  through the token it holds was never checked (main `6383be76b`: oracle build exit 0xDDDDDDDE).
- Fix: `BorrowForwarding.ownStoreRoot`: for a store through a token a Take aggregate holds, only
  that token's own referent is the store's own root; the holder's other parts are inputs like any
  other (backing retained by the caller, views and callables SEM351 at the callee). The caller keeps
  the holder parts' backing only for non-token parts (`nonTokenParts`), and a token input's referent
  backing (ReferentBacking) forwards no closure capture loans (`closureSources`), so a holder of
  only tokens keeps no loan of its own token in its referent.
- Pins: `fail/.../scratch-claim-container-token-held-sibling-{span,span-local,closure}` (SEM351 at the
  callee) with valid twins `run/.../-held-sibling-span-read-valid`, `-held-sibling-closure-valid`,
  `-held-scalar-field-valid` (42, oracle-clean); census row `soundness/held-token-sibling-part-store`.
- Limit: a view or callable moved from a sibling part through the held token is SEM351 even when
  it would outlive the referent, as for a top-level token (no contract names a token's referent).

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
