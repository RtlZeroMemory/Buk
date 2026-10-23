# FIX-1 completion matrix (BORROW-CLOSEOUT-002-FIX-001)

Branch `slice/borrow-closeout-002-fix-001`, base `3cf422e1c`. Design: [designs/fix-1.md](../designs/fix-1.md).
Rulings: CO-R23 (Initializers fact, routes), CO-R27 (WC-15 at the caller, routes x reads).
Commits: `317206d51` (Initializers), `108739455` (WC-15 first form), `c13c3483e` (WC-15 final form, re-copy, pins),
`ad736c80d` (gate fixes only: the collection widening moved into its own function, the token visit names both passing forms),
`6568c7cfa` (review r1: P1 closure-body exemption, P2 MIR061, P3 headers, 7 pins).

## Rows

| Row | Verdict | Evidence |
| --- | --- | --- |
| rev-gates-1 F1: field store into a local view-struct holder loses its loan through a call result | fixed (REPAIR of the Initializers fact) | 12 fail pins `tests/corpus/fail/borrow-closeout-fix1/view-*.buk`, SEM202 at the write; all accepted on base (native exit 7, or 42 with oracle poison for the two reallocating cases, see Oracle) |
| CO-R23 partial-write routes: direct, nested field store, `change` pass (function, method) | fixed | `view-field-store-nested-field`, `view-change-helper-store-look-helper`, `view-change-method-store-self-method` (base exit 7) |
| CO-R23 route: write through a token or view of the local | fixed by CO-R27 (token route below) | `change-field-rearrange-token-*` |
| CO-R23 route: by-change match / `is` binding | no separate route: a binding of a Look subject cannot be written (SEM202 binding "field assignment requires a mutable root"); a writable binding comes from a token (`GetMutChecked`), which is the token route | probe `.buk/fix1/own/w4-option-change-match.buk` |
| CO-R23 route: `take` of a field | not a write of the remaining parts; CO-INT re-checks against C6's partial moves at merge | design note, Limits |
| precision side (CO-R23 pin): the overwritten initial source is no longer borrowed | fixed (base SEM202, now accepts 42) | `tests/corpus/run/borrow-closeout-fix1/view-field-store-old-source-write.buk` |
| w3 class (CO-R27): a Change call moves one part's view into another part; the read of that part lost the loan | fixed (REPAIR: caller-side WC-15 widening + copied-descriptor re-run in forwarding) | 31 fail pins `change-field-rearrange-*.buk` (7 routes x 4 reads + plain struct, field-store source, retention-then-shift); 24 accepted on base (exit 7), 7 already rejected on base (closure direct/copy, passed direct/copy, generic identity, token helper/identity) |
| rev-fix-1 r1 P1: a direct closure literal whose body makes a Change call, change-self call or token pass on its capture | fixed | `change-field-rearrange-closure-body-{change-call,change-method,list-realloc}.buk` (base and `c13c3483e`: exit 7, 7, oracle 221), valid `change-field-rearrange-closure-body-change-call-valid.buk` |
| rev-fix-1 r1 P2: MIR061 internal error on a nested token shift followed by a store (introduced by `c13c3483e`) | fixed at the owner (no whole-array carrier) | `change-field-rearrange-token-nested-later-store.buk` (SEM202 as on base), `change-field-rearrange-token-nested.buk`, valid `change-field-rearrange-token-nested-later-store-valid.buk` (42 as on base) |
| rev-fix-1 r1 P3: maintainer headers | fixed | BorrowIssue.fs, BorrowForwarding.fs, BorrowRecovery.fs |
| rev-fix-1 r1 F4: fixpoint cost not measured | carried to the performance lane (one line in the READY/FIXED report) | - |
| valid neighbours (no stale write) | run 42 | 44 run pins `tests/corpus/run/borrow-closeout-fix1/*.buk` |
| library callee, source-path and published-artifact | fixed | `tests/borrow-matrix/places/sf-view-field-store-helper-{write,valid}`, `sf-change-field-rearrange-{write,valid}` |
| corpus moves of valid verdicts | none on the final form | corpus 5962/5962 on `c13c3483e` and 5969/5969 on `6568c7cfa` (TRX below); the whole-root draft moved 3 valid cases, none explainable as WC-15, so the rule was narrowed (design note) |
| BP-R233 rerun: FIELD-STORE-LOAN-001 negatives and the reviewer's probes | unchanged except the defects | 196-case probe run, `.buk/fix1/everything-wc5.txt` (ignored), classification `.buk/fix1/check.py`; the reviewer's invalid probes (SEM206/SEM207/SEM105/SEM299/SEM354/SYN035) fail identically on base |

## Census (for CO-INT)

- `soundness/view-struct-field-store-call-result-loan`: fixed; cases `tests/corpus/fail/borrow-closeout-fix1/view-*.buk`,
  twins `tests/corpus/run/borrow-closeout-fix1/view-*-valid.buk`, library `tests/borrow-matrix/places/sf-view-field-store-helper-*`.
- `soundness/change-call-field-rearrangement-carrier`: fixed; cases `tests/corpus/fail/borrow-closeout-fix1/change-field-rearrange-*.buk`,
  twins `...-valid.buk`, library `tests/borrow-matrix/places/sf-change-field-rearrange-*`.
- Gate batch 1 rows 1, 5, 6, 7: attach `view-field-store-look-helper` (row 5), `view-field-store-box-helper-copy` and
  `view-field-store-box-list-realloc` (rows 1, 6), `view-field-store-carrier-helper` (row 7) as unsafe twins.

## Executed evidence

All on `c13c3483e` unless named; text summaries under [fix-1-evidence/](fix-1-evidence/).

| Run | Result |
| --- | --- |
| Corpus, `test -Filter Category=Corpus`, `BUK_VERIFY=shadow-assert` | 5962/5962 passed, `.buk/test-results/7e5ce8502e4c428d8e7437a9f84d873e/k3nig_NULLPTRXDE_2026-10-23_15_20_22_net10.0.trx` (CorpusTests0-15, CorpusHeaderTests) |
| Borrow-matrix sample, `Category=BorrowMatrixSample`, shadow-assert | 4/4 passed, `.buk/test-results/ccb6349a011f4a1a84b1cb0a31a71f6f/k3nig_NULLPTRXDE_2026-10-23_16_12_12_net10.0.trx` |
| `Slice=architecture` | 192/192 passed, `.buk/test-results/3a4c79a6d2894e0aa929f4601922218d/k3nig_NULLPTRXDE_2026-10-23_16_12_59_net10.0.trx` |
| Oracle snapshot (`poison-quarantine-v1`), fix, source-path: 43 fail pins, 44 run pins, the 3 corpus cases the draft moved, 4 library cases | 45 rejected SEM202 at the write, 49 accepted exit 42, no oracle violation (`oracle-fix-source-path.txt`) |
| Oracle snapshot, fix, published-artifact: 4 library cases | write SEM202 @ 14:5, valid exit 42 (`oracle-fix-published-artifact.txt`) |
| Oracle snapshot, base `1aaf00252` compiler (no `src/Buk.Mir` change from `3cf422e1c`), source-path: 43 fail pins + 2 library writes | 36 accepted exit 7, 2 accepted exit 221 (0xDD quarantine poison: `view-field-store-list-realloc`, `view-field-store-box-list-realloc`), 7 rejected (`oracle-base-source-path.txt`) |
| Oracle snapshot, base, published-artifact: 2 library writes | both accepted exit 7 (`oracle-base-published-artifact.txt`) |
| Oracle snapshot, fix, the FIELD-STORE-LOAN-001 valid rows (gate batch 1 rows 1, 5, 6, 7 and their neighbours: rr19a, rr19b, box-take/assign-field-valid, g4b2b4 product/token, corpus box-take-assign-field-valid, carrier-change-rearranges-field) | all 9 accepted exit 42, no oracle violation (`oracle-fix-field-store-valid-rows.txt`) |
| `Category=BorrowMatrix|Category=BorrowBaselineLedger`, shadow-assert | 115/115 passed, `.buk/test-results/769d9f811d3846ee9c23a4f82eefd62a/k3nig_NULLPTRXDE_2026-10-23_16_15_11_net10.0.trx` |
| `pwsh ./tools/buk.ps1 check` on `ad736c80d` | passed (truth, architecture 34/34, lock-check, scalars, diff-check) |
| Native, fix `ad736c80d`, 146 cases (43 fail pins, 44 run pins, 3 moved corpus cases, 56-case w3 matrix) | 146/146 as expected (`.buk/fix1/final-native.txt`, ignored); confirms the gate-fix refactor is behaviour-identical |
| Native, base, 43 fail pins | 36 exit 7, 2 exit 42 (the reallocating pair), 7 rejected (`native-base-fail-pins.txt`) |
| Native, fix, 196 probes (reviewer probes3/4/5 and earlier, own routes, w3 matrix) | `native-fix-probes.txt`; only mismatches are the reviewer's invalid probes, identical on base |
| Review r1 reruns on `6568c7cfa` (Release build of it, `BUK_VERIFY=shadow-assert`, oracle `poison-quarantine-v1`) | |
| Corpus, `test -Filter Category=Corpus`, shadow-assert | 5969/5969 passed (5962 + the 7 r1 pins), `.buk/test-results/6811b7a3f3674007a78196cd71faf328/k3nig_NULLPTRXDE_2026-10-23_18_31_23_net10.0.trx` |
| BP-R233 rerun of the reviewer's s1 set (119 cases: 33 batch, 51 earlier probes, 35 recheck probes), oracle, source-path, compared with the reviewer's `b31e69a43` snapshot | 2 changed, both the r1 defects (`n1a` accepted exit 7 -> SEM202; `n2e-token-nested` internal MIR061 -> SEM202); 0 oracle violations (`r1-s1-rerun-vs-b31e69a43.txt`) |
| Pins, oracle, source-path: 48 fail pins, 46 run pins, 4 library cases, 3 draft-moved corpus cases (101) | 50 rejected, all SEM202; 51 accepted exit 42; 0 oracle violations (`r1-oracle-fix-pins-source-path.txt`) |
| Pins, oracle, published-artifact: 4 library cases | the 2 writes SEM202@14:5, the 2 valid cases exit 42 (`r1-oracle-fix-pins-published-artifact.txt`) |
| Native, the reviewer's rc/rc2/rc3 probes (38) | as expected; `n2b`, `n2c` (SEM351 in the callee) and `n5d` (SEM105) are identical on base (`.buk/fix1/r1-native.txt`, `.buk/fix1/r1x.txt`, ignored) |
| `pwsh ./tools/buk.ps1 check` on `6568c7cfa` plus these records | passed (truth, format, build reuse, architecture 34/34, lock-check, scalars, diff-check); no helper extraction needed |
