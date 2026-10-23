# FIX-1 completion matrix (BORROW-CLOSEOUT-002-FIX-001)

Branch `slice/borrow-closeout-002-fix-001`, base `3cf422e1c`. Design: [designs/fix-1.md](../designs/fix-1.md).
Rulings: CO-R23 (Initializers fact, routes), CO-R27 (WC-15 at the caller, routes x reads).
Commits: `317206d51` (Initializers), `108739455` (WC-15 first form), `c13c3483e` (WC-15 final form, re-copy, pins),
`ad736c80d` (gate fixes only: the collection widening moved into its own function, the token visit names both passing forms),
`6568c7cfa` (review r1: P1 closure-body exemption, P2 MIR061, P3 headers, 7 pins),
`e9937b2f9` (recheck r1 F1-F3: exemption only for a body with no opaque change, no deferred Change capture, no token pass; 15 pins),
`6f4cd2e67` (CO-R52: view-struct slot loans, pre-existing MIR061; 13 pins), `adc58489e` (F4-F6: one parts walk, comment, handoff untracked).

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
| rev-fix-1 r1 P2: MIR061 internal error on a nested token shift followed by a store (introduced by `c13c3483e`) | fixed at the owner (no whole-array carrier) | `change-field-rearrange-token-nested-later-store.buk` (a regression pin for `c13c3483e`'s MIR061; base already rejects it SEM202), `change-field-rearrange-token-nested.buk`, valid `change-field-rearrange-token-nested-later-store-valid.buk` (42 as on base) |
| rev-fix-1 r1 P3: maintainer headers | fixed | BorrowIssue.fs, BorrowForwarding.fs, BorrowRecovery.fs |
| rev-fix-1 r1 F4: fixpoint cost not measured | carried to the performance lane (one line in the READY/FIXED report) | - |
| recheck r1 F1 [P1]: a direct literal changes a body local opaquely and stores it back into its capture | fixed (REPAIR, `bodyChangesCaptures`: any opaque root, not only capture parameters) | `change-field-rearrange-closure-body-{local-store-back,local-field-store-back,nested-local-store-back}.buk` (t08, t08b, t08d; base and `6568c7cfa` exit 7), valid `...-local-store-back-valid.buk` (t08v) |
| recheck r1 F2 [P1]: a deferred Change inside a direct literal (and the production/shadow divergence) | fixed (REPAIR: `BorrowAffine.deferredChangedRoots` reused; `defersChange` in `bodyChangesCaptures` and `callbackReplaces`) | `change-field-rearrange-closure-body-{defer-change-call,defer-store,defer-local-store-back}.buk` (q08, q09, t08e; base exit 7; `6568c7cfa` exit 7 in production, Primitive SEM202 under shadow-assert), own `...-replace-then-defer.buk` (base exit 7), valid `...-defer-store-valid.buk` (q09v); identical SEM202 in production and shadow-assert |
| recheck r1 F3: unpinned branches | nested-literal branch pinned and shown load-bearing; token-pass branch pinned, not shown load-bearing | `...-nested-literal.buk` (q01): with the nested recursion disabled q01 and t08d run exit 7. `...-token-pass.buk` (q13), `...-token-pass-fallible.buk` (t03), own `...-captured-token-pass.buk` (t16): with the token test disabled every token probe (q10-q23, t03, t06, t07, t14-t16) keeps its verdict: deriving a token from a capture is itself an opaque change, and a captured token is widened at the invocation (`changeAuthorityRoots`). The test stays as the fail-closed guard. Probe `.buk/fix1/revert-results.txt` (debug build, ignored) |
| recheck r1 F4, F5, F6 | fixed | comment (`BorrowIssue.changeAuthorityRoots`); the parts walk is `BorrowPlaces.storedViewPaths` with the fixed arrays (`None` keeps the backing recovery's walk); the handoff is untracked |
| CO-R52: internal error MIR061 on valid programs: a constant-index field store into an array of view structs (with or without an earlier Change call, token Set or swap) | fixed (REPAIR, `BorrowForwarding.borrowsSlot`: an exclusive loan of a view-struct slot holding no write token borrows the slot) | valid `tests/corpus/run/borrow-closeout-fix1/view-struct-array-*-valid.buk` (m3, q22v, p01v, p02v, p03v, own k1, k4v); twins `tests/corpus/fail/borrow-closeout-fix1/view-struct-array-*.buk` (p01, p02, p03, own k1, k2, k3, k4). Base: MIR061 on every valid case and on the no-call minimum `.buk/fix1/own2/m3nc.buk` in both modes |
| CO-R52: p01..p06 array shapes the reviewer could not judge | judged | p01 SEM202@22:5, p02 SEM202@19:5, p03 SEM202@21:5, p04 SEM202@21:5, p05 SEM202@20:5, p06 SEM202@21:5; p01v, p02v, p03v exit 42 (production, shadow-assert, oracle) |
| CO-R52: q14v SEM351 over-rejection (base) | NEW, recorded (not FIX-1's mechanism): the callee/closure escape check attributes a value read through a token derived from a MutableSpan local (`sp.GetMutChecked(0)` -> `slot.Right`) to that local, so storing it back into the root reports SEM351 | `.buk/fix1/own2/q14f` (function form) is SEM351 on base too; `q14d` (direct `hs.GetMutChecked`) and `q14c` (via ShiftV) run 42. Owner: the escape relation of `BorrowExports`; stub row `precision/token-from-span-local-field-read-escape-SEM351` for CO-INT |
| precision limits found, not fixed (over-rejection, no wrong code) | recorded | a constant-index refresh does not clear a loan the array literal gave every element (`.buk/fix1/own2/k3v`, `k4w`: SEM202; k4w identical on base); a deferred store of a Look capture's view into a Change capture is SEM351 (`w9`, `w9v`, identical on base) |
| valid neighbours (no stale write) | run 42 | 56 run pins `tests/corpus/run/borrow-closeout-fix1/*.buk` (66 fail pins beside them) |
| library callee, source-path and published-artifact | fixed | `tests/borrow-matrix/places/sf-view-field-store-helper-{write,valid}`, `sf-change-field-rearrange-{write,valid}` |
| corpus moves of valid verdicts | none on the final form | corpus 5962/5962 on `c13c3483e` and 5969/5969 on `6568c7cfa` (TRX below); the whole-root draft moved 3 valid cases, none explainable as WC-15, so the rule was narrowed (design note) |
| BP-R233 rerun: FIELD-STORE-LOAN-001 negatives and the reviewer's probes | unchanged except the defects | 196-case probe run, `.buk/fix1/everything-wc5.txt` (ignored), classification `.buk/fix1/check.py`; the reviewer's invalid probes (SEM206/SEM207/SEM105/SEM299/SEM354/SYN035) fail identically on base |

## Census (for CO-INT)

- `soundness/view-struct-field-store-call-result-loan`: fixed; cases `tests/corpus/fail/borrow-closeout-fix1/view-{field-store,change}-*.buk`,
  twins `tests/corpus/run/borrow-closeout-fix1/view-{field-store,change}-*-valid.buk`, library `tests/borrow-matrix/places/sf-view-field-store-helper-*`.
- `soundness/change-call-field-rearrangement-carrier`: fixed; cases `tests/corpus/fail/borrow-closeout-fix1/change-field-rearrange-*.buk`,
  twins `...-valid.buk`, library `tests/borrow-matrix/places/sf-change-field-rearrange-*`.
- `internal-error/change-call-const-index-field-store-MIR061` (new): fixed; valid cases
  `tests/corpus/run/borrow-closeout-fix1/view-struct-array-*-valid.buk`, twins `tests/corpus/fail/borrow-closeout-fix1/view-struct-array-*.buk`.
- `precision/token-from-span-local-field-read-escape-SEM351` (new, open): q14v, `.buk/fix1/own2/q14f` (see the rows).
- C6 merge (CO-INT): re-check the `take`-of-a-field route and the r1 note that an immutable owner with a field taken
  out keeps its initializer for the remaining fields (sound only if C6 forbids re-initializing a moved field of a `let`).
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
| Recheck r1 reruns on `adc58489e` (Release build of it; oracle `poison-quarantine-v1` in the snapshots) | |
| Corpus, `test -Filter Category=Corpus`, shadow-assert | 5997/5997 passed (5969 + the 28 recheck pins), `.buk/test-results/4463732d4afc47a49223e82cfd673d44/k3nig_NULLPTRXDE_2026-10-23_21_42_18_net10.0.trx` |
| BP-R233 rerun, oracle snapshots in shadow-assert and production: the reviewer's s1 (119), s2 (5, published-artifact), s3 (3), s4 (2), r2+r2lib (61), r5+r3+r4+r5lib (38), r5lib published-artifact (3), r6 (4), r7+r8+r9 (7), the pins (126 source-path, 4 published-artifact), own probes (19: 6 accepted, `m3nc` exits 1 by design; 13 rejected, the over-rejections `k3v`, `k4w`, `w9v` and `q14f` recorded in the rows) | 0 oracle violations, 0 internal errors, 0 production-versus-shadow differences; against the reviewer's `46503d010` snapshots s1-s4, r5lib-pa: 0 moved; r2: 3 moved, r5: 12 moved, r6: 3 moved, each an internal error or a stale-read acceptance now SEM202 at the write, or MIR061 now exit 42 (q22v, p01v, p02v, p03v) (`r2-bpr233-rerun.txt`) |
| Native, the 28 recheck pins, production and shadow-assert, and base production | fix: 10 exit 42 and 18 SEM202 at the pinned location in both modes; base: 8 accepted exit 7 (the F1/F2 and replace-then-defer pins), 12 MIR061, 4 rejected SEM202 as on the fix (token-pass cells, write-token twin), 4 valid exit 42 (`r2-new-pins-native.txt`) |
| Native, CO-R52 shapes (m1-m4, p01-p06, q22, q22b, q22v, own k1-k4), production, shadow-assert and production oracle | as in the rows above; `.buk/fix1/k-results.txt` (ignored) |
