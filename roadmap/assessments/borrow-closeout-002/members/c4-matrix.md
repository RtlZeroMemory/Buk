# BORROW-CLOSEOUT-002 member C4: completion matrix

Member C4 (BA16b / rr23 / PP-04, token overwrite). Writers C4-1 (implementation, rev-c4-1 r1 fix) and C4-2
(Muse; r2 evidence completion), branch `slice/borrow-closeout-002-c4-001`,
MERGE-BASE integration `854a229e9` (commit `9840d4c74`). Rulings: BP-R167, BP-R184 (own-storage condition),
BP-R221, BP-R233, CO-R83 (GO; the transferred restriction keeps the SOURCE loan's kind; extra twins),
CO-R114 (rev-c4-1 r1 F1: no retirement when the reborrow is copied after the overwrite; fail closed).
Rows are applied to the census by CO-INT.

| Row | Verdict | Fix (owner) | Committed cases | Executed result |
| --- | --- | --- | --- | --- |
| `plan-disposition/Precision queue: overwritten-carrier/reassignment survivors (rr23/PP-04)` | closed: implemented (NEW, BA16b; CO-R114 fail-closed copy rule) | `BorrowAccesses.tokenOverwriteKills` (with `copiedAfter`) and `overwrittenTokenUses` (called from `generateAccesses` before `lifetimeKills`); `MirFacts.viewHoldingTypes`; decision row BA16b; `language/borrowing.md`; rationale `designs/ba16-token-overwrite.md` | `tests/corpus/run/closeout-c4/*.buk` (15), `tests/corpus/fail/closeout-c4/*.buk` (45), `tests/borrow-matrix/closeout-c4/*` (6 source-free pairs) | rr23 neighbour SEM202 -> runs 42 natively and in an oracle build; rev-c4-1 F1's seven copy-after-overwrite programs reject again; see Evidence |
| `qualification-historical/roadmap/assessments/borrow-re-review-2026-09-probes/rr23-token-var-reassigned-old-reborrow.buk` | closed: the original oracle (accept 42) now holds | as above | `tests/corpus/run/closeout-c4/token-overwrite-shared-reborrow-valid.buk` (the same program) | original probe and its reconciled successor: SEM202 -> 42 (native and oracle) |
| reconciled pin `roadmap/assessments/borrow-qualification-001/reconciled/rr23-token-var-reassigned-old-reborrow.buk` (`expect-verdict: reject SEM202`) | census-pinned file, not edited (CO-R6): CO-INT re-pins it to `accept 42` | none here | none | executes accept 42 on this branch |
| `precision/token-overwrite-derivation-after-overwrite` (discovered by rev-c4-1 F1 / rev-c4-2 R2-2) | recorded: NEW mechanism, not fixed here (CO-R77, CO-R137); for CO-INT's census | future: copied/derived loans record their derivation (`BorrowIssue` copied descriptors); stub `roadmap/slices/BORROW-TOKEN-DERIVATION-001.md` | `tests/corpus/fail/closeout-c4/token-overwrite-copy-after-overwrite-limit.buk`, `token-overwrite-iterate-after-overwrite-limit.buk` (x19v), `token-overwrite-derive-by-helper-after-overwrite-limit.buk` (`Front(r)`), all KNOWN FALSE REJECTION | valid programs reject SEM202 at the overwrite today (fail closed, same verdict as the base); unsafe F1 twins reject |

Stub `roadmap/slices/BORROW-TOKEN-OVERWRITE-001.md`: satisfied by this branch (CO-INT retires it at the freeze with the
census closure). Evidence: rr23 neighbour and the valid twins SEM202 -> 42 native and oracle (`c4-probes/results/compare-r2.txt`,
`r2-base.txt`/`r2-fix.txt`); every unsafe twin rejected, including rev-c4-1 F1's copy-after-overwrite set; `closeout-c4`
corpus 60/60 under shadow-assert; full corpus shadow run below (the s2v failures are not C4, see Evidence).

Precision note (CO-R83, not a row): a shared reborrow of an exclusive token keeps the exclusive restriction
of the referent while it lives (`v05`: reading `a` while `r` lives stays SEM202, exactly as without any
overwrite); a shared downgrade would be a new loan issue at the overwrite, outside BA16b.

## Invariant and rule
After a whole store to a body-declared write-token local `m` whose stored value does not read `m`, a loan of a
place rooted at `m` whose carriers cannot hold a view over `m`'s type only describes `m`'s old referent: it is
retired at the store when no copy of it is made after the store (CO-R114: a later copy re-resolves `m` and
would lose the old restriction), and the old referent stays restricted through `m`'s old loans (useCarriers)
for as long as the loan's carriers and the views derived from them before the store live; when a carrier is
used after the store, the store is the loan's use at its own kill point, so a write through `m` before the
overwrite still conflicts. Fail closed: parameters and closure captures, stores reading `m` (also through an
invoke), carriers rooted at `m` or able to view `m`'s type (opaque, type parameters, raw memory, callables,
erased values), guard/held-token/capture/raw/partition/allocation/structured loans, copies after the store.

## Evidence
- Probes: `members/c4-probes/probes/` (41 files; `v*` valid, `u*` unsafe twins), runner `c4-probes/probe.ps1`,
  comparator `c4-probes/compare.py`, results in `c4-probes/results/`.
- Fail before the fix: `results/base-all.txt` (integration base binary): rr23 and every valid neighbour SEM202.
- An intermediate build without `overwrittenTokenUses` accepted `u12` (a write through `m` before the overwrite
  while `r` is used after it; runs 7): caught by the twin set before any commit; the committed rule rejects it.
- BP-R233: base vs fix over this member's 40 probes, the 33 reconciled qualification probes and the 62 original
  re-review probes (`results/compare-base-fix2.txt`): flips are exactly rr23 (both copies), v01, v02b, v03, v04,
  v06, v07 (SEM202 -> 42); twins u01, u03b, u06, u14, u15, u25 and v05 move their SEM202 from the overwrite to
  the write or read of the referent / the Change reborrow; 120 unchanged; no new acceptance elsewhere.
- Cross product (CO-R83 included): overwrite in branches (both / one / one with a token of `a`), loops (every
  turn, previous-turn reborrow, write through `m` in the first turn), closures (capture of `m` by Look and by
  change, `r` held by a closure, overwrite inside a closure), `defer`, a token passed by change then overwritten,
  a callee overwriting a Change token (stays rejected, body-local rule), a Change parameter overwritten in a
  callee (stays rejected), moved-then-overwritten (valid) and with `r` alive (rejected at the move), stores that
  read `m` (`Pass(take m)`, `Half(change m)`: rejected), copies of `r` after the overwrite (rejected at the write).
- Source-storage axis and derivations (`c4-probes/probes2/`, results `p2-base.txt` / `p2-fix.txt`): a List-backed
  old token (valid, 42), with the List moved out or out of scope while `r` lives (rejected at the move / scope
  end: the backing restriction is kept), a scratch-backed List whose view escapes the block through the old
  reborrow (SEM202 + SEM329 kept), a let-held List with retained backing beside it (valid), a view derived from the
  reborrow (`r.Prefix(2)`: valid; write of `a` and write through `m` before the overwrite rejected), two reborrows
  retired by one overwrite (valid; write of `a` while the second lives rejected), an affine prefix whose index
  changes before the overwrite (valid, no staleness rejection). Every valid one rejected SEM202 on base, 42 native
  and oracle on the fix.
- Oracle: every accepted program of the probe sets runs natively and in an oracle build
  (`BUK_RUNTIME_ORACLE=poison-quarantine-v1` at build) with the same exit: 56 programs, `results/accepted-oracle.txt`; the 24 corpus cases: `results/corpusgen-run.txt`.
- Corpus `DisplayName~closeout-c4` under `BUK_VERIFY=shadow-assert`: 24/24
  (`.buk/test-results/de0fd4f31a044b61929affba6b16d49e/k3nig_NULLPTRXDE_2026-10-24_00_26_26_net10.0.trx`).
- Final build (after the fact-producer gate fix, `readsLocal` without an IR catch-all; same behaviour): all 35
  `closeout-c4` corpus cases under shadow-assert 35/35 (trx-summary: 35 tests;
  `.buk/test-results/abaa4a50d3714ed288ca44414a22581f/k3nig_NULLPTRXDE_2026-10-24_02_26_36_net10.0.trx`); `check` PASS.
- Full corpus under `BUK_VERIFY=shadow-assert` (one run): 6091/6093
  (`.buk/test-results/e5019adb54be4e668b94ba893fb49e30/k3nig_NULLPTRXDE_2026-10-24_00_33_50_net10.0.trx`); the 2
  failures are `fail/borrow-closeout-gates/gates-template-fixed-array-t-retention-s2v.buk` in two shards, a
  known-false-rejection pin that the integration base binary also accepts (runs 42 natively and in an oracle
  build): stale on the integration head, reported to the coordinator for CO-INT, not caused by C4.
- Focused selection under `BUK_VERIFY=shadow-assert` (`Slice=borrow|Category=BorrowBaselineLedger|Slice=architecture|
  Category=OwnershipPrecision|Category=MIR`): 1614/1618
  (`.buk/test-results/f91422eb8487410a87847845e02ed486/k3nig_NULLPTRXDE_2026-10-24_00_55_17_net10.0.trx`), run beside
  a heavy corpus run. The 4 failures were rerun alone under shadow-assert: 5/7
  (`.buk/test-results/eac7aab6795047a791a6b901676d5971/k3nig_NULLPTRXDE_2026-10-24_01_41_49_net10.0.trx`): the
  derived-write 60 s bound (closures, 6, storage) and the numeric-policy cancellation pass alone (load timeouts);
  `MaterializationParityTests` pre-T1.5 goldens and `StructuralFingerprintTests` canonical roots still differ: these
  are the integration's pending fingerprint re-capture (CO-R43: MirFunction.ExitSpills moves every MIR fingerprint;
  CO-R60), not C4: the new keep-copy/generic hash `ad1ee982ba37...` is the one the integration's own run printed
  (`F:/Buk-worktrees/borrow-closeout-002-integration-001/.buk/test-results/07eecc3b78cf47f5ac7f8f2aa9c76907/...00_14_28...trx`),
  and C4 changes only borrow access generation. TRX counts by `trx-summary`: corpus 6093, focused 1618, rerun 7.

## Evidence, r2 (rev-c4-1 r1 fix, CO-R114; completed by C4-2 after the session-3 stop)
Fix commit `a2e636258`: fail-closed route (b) of CO-R114 (`BorrowAccesses.copiedAfter`: no retirement when a
point reachable from the store reads a use-carrier of the loan and issues a loan of another place), P3-1
(`MirFacts.viewHoldingTypes` over `typesHoldingWith`; opaque/raw/callable/erased/type-parameter fail closed),
P3-2 (`readsLocal` resolves invoke-lowered reads), P3-3 (`language/borrowing.md` carrier/copy/exit limits),
P3-4 (corpus cells + 6 source-free pairs). Two r1 corpus pins moved with the intended fail-closed diagnostics
(C4-2): `token-overwrite-copied-reborrow-write-source` now also conflicts at the overwrite (`let r2 = r` is a
copy after the store), and `token-overwrite-store-reborrows-local` conflicts at the store alone (the stored
value reads `m` through the invoke).
- BP-R233 rerun, base (`854a229e9` binary, native) vs fix (native + oracle `poison-quarantine-v1` at build),
  142 probes (52 author + 90 rev-c4-1; sources `.buk/c4/probes*`, `.buk/c4/rev/probes*`, originals in
  `F:/Buk-worktrees/rev-c4-1/.buk/rev/`): results `c4-probes/results/r2-base.txt` (142), `r2-fix.txt` (284 =
  142 native + 142 oracle), `compare-r2.txt`. Verdicts: 92 unchanged; 21 REJECT -> ACCEPT run=42 (rr23, v01,
  v02b, v03, v04, v06, v07, v20, v23, v24, v25, v26, x01v, x03v, x04v, x05v, x21v, y04v, y06v, y15v, z09v: the
  intended BA16b set); 29 REJECT -> REJECT with the diagnostic moved from the overwrite to the write/read of
  the old referent (every unsafe twin still rejected); no ACCEPT -> REJECT; no other new acceptance.
- F1 set: q01, q02, q03, q04, z02, z04, z06 REJECT SEM202 at the overwrite in both modes (were oracle 221 /
  native+oracle 7 on the r1 candidate); q06 (a valid copy) stays rejected as the named precision limit
  (corpus `token-overwrite-copy-after-overwrite-limit`, KNOWN FALSE REJECTION); z09v runs 42/42. Copies made
  BEFORE the store still retire and restrict (x39, x40 reject at the write of `a`). Derivations after the
  store block the retirement the same way (rev-c4-2 R2-2, CO-R137): x19v (iterate `r`) and a helper
  `Front(r)` reject at the overwrite; both are pinned as named limits and recorded as the NEW row
  `precision/token-overwrite-derivation-after-overwrite` (stub BORROW-TOKEN-DERIVATION-001).
- Oracle parity: all 27 accepted probes run the same exit natively and in an oracle build (42); 0 mismatches
  over the 142 native/oracle verdict pairs.
- Source-free pairs (`tests/borrow-matrix/closeout-c4`, Look `View` / Change `Head` / Look `Front`, valid +
  write-`a` twins): 6/6 ok in `source-path`, `source-path` under the oracle, and `published-artifact`
  (`.buk/c4/matrix-sp{,-oracle}`, `.buk/c4/matrix-pa` reports).
- Corpus `DisplayName~closeout-c4` under `BUK_VERIFY=shadow-assert`: 58/58 (15 run + 43 fail; TRX counters
  total=58 passed=58,
  `.buk/test-results/e1fac7ed002c4b828e5cb0e736dc93f6/k3nig_NULLPTRXDE_2026-10-24_10_35_07_net10.0.trx`).
- `check` then failed once on the borrow size ceiling (`tokenOverwriteKills` span 152 > 150 after the fix);
  C4-2 lifted its nested `callArguments`/`readsLocal` to private `valueCallArguments`/`valueReadsLocal`
  (behavior-neutral code move), after which `check` passes. At that final head: closeout-c4 shadow 58/58
  again (`.buk/test-results/c96f955fb9334e2591190b29f9338d28/k3nig_NULLPTRXDE_2026-10-24_11_24_25_net10.0.trx`)
  and the F1/valid spot set (rr23, v01, q01-q04, q06, z02, z04, z06, z09v) unchanged native + oracle
  (`.buk/c4/r2-spot.txt`). The full corpus run below is at `a2e636258`, before the lift.
- Full corpus under `BUK_VERIFY=shadow-assert` (`Category=Corpus|Category=BorrowMatrix|FullyQualifiedName~allowlisted
  catch-alls`, one run at the fix head): 6149/6151 (TRX counters total=6151 passed=6149 failed=2,
  `.buk/test-results/9b04686735bb4cf1a49fa94cb9e8d476/k3nig_NULLPTRXDE_2026-10-24_10_36_51_net10.0.trx`); the 2
  failures are `fail/borrow-closeout-gates/gates-template-fixed-array-t-retention-s2v.buk` in two shards, the
  stale known-false-rejection pin the integration base also accepts (CO-INT's, not C4).
- rev-c4-2 r2 fix round: R2-1 trailing whitespace stripped from `results/r2-base.txt` / `r2-fix.txt` (30
  lines, content otherwise unchanged; `git diff --check 854a229e9` clean; `check` PASS at the committed
  tree). R2-2 (CO-R137): the named limit widened to copies and derivations in `language/borrowing.md`,
  decision BA16b, the design note and the `copiedAfter` comment; two named-limit pins added
  (`token-overwrite-iterate-after-overwrite-limit` = x19v, SEM202 @12:5;
  `token-overwrite-derive-by-helper-after-overwrite-limit` = `Front(r)`, SEM202 @14:5; single diagnostic
  each, verified before pinning); NEW row + stub BORROW-TOKEN-DERIVATION-001 recorded (CO-R77).
  Corpus `DisplayName~closeout-c4` under shadow-assert with the pins: 60/60 (TRX counters total=60
  passed=60, `.buk/test-results/dac3417444104b8bb5ff1101fec4864a/k3nig_NULLPTRXDE_2026-10-24_12_24_06_net10.0.trx`).
