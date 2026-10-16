# LOOP-CALL-RESULT-ORIGINS-001 record

Slice [specification](../../slices/LOOP-CALL-RESULT-ORIGINS-001.md). Pre-empts the Final Borrow
Checker programme per plan §8 (rulings BP-R32, BP-R45). Branch
`slice/loop-call-result-origins-001`, created at `ef13ad251`, with the Sprint 1 integration
branch merged at `a7010d238` (`origin/slice/borrow-baseline-integration-001` at `cf1f8a05a`).
Every build used `NuGetAudit=false` for that command only (BP-R19 interim, disclosed). Review
round 1 (REV-LOOP, `.buk/reviews/loop-call-result-origins-001/loop-r1.md`) was answered under
ruling BP-R56 (L1–L3).

## Source finding

C06-FIX1 found f9, f9b and f9c while repairing COINCIDENT-USE-LIVENESS-001 (BP-R45). Its debug
dump showed `s`'s loans 15, 16 and 23 on the list, last used by the `Pass(s)` call at p42, and
`v`'s loans 3–6 all on `other`. The probes are copied into the ignored `.buk/probes/` of this
worktree, together with:
- my own variants `x-*`, twins `t-*`, sibling probes `y-*` and read-point probes `z-*`;
- the reviewer's probes, as `r-*`.

## Cause

`collectLoans` walks the entries in order. A call result that copies a span argument of its
own type (`BorrowIssue.copiedDescriptor`) is issued again every loan whose carrier overlaps the
argument place (`forwardCopiedDescriptor`). Only loans already in `Issues` were copied, so a
loop-carried loan was missed: one that the backedge store `s = list.AsSpan()` (or
`s = Either(..)`) issues later in entry order. An instrumented build of f9c showed it:
- the store of `v` at p44 recovered the call `Pass(s)`, and no call-result loan was issued;
- only the entry view's loans 1 and 2, on `other`, were copied;
- the view loans 7 and 8 on `list`, issued at p84 for `s`, were never copied.

The same copy also took every earlier loan without asking whether it reached the call. An
earlier value of `s` that a store overwrote before the call was still copied (review q07, q08).

## The repair (final form after review round 1, BP-R56)

- **One rule (`copyReachingLoans`).** It is the only copy rule of a copied descriptor. It copies
  every loan (not a carrier guard) whose carrier overlaps the source and whose store reaches
  the call's read point (`carrierReaches`, which answers true where it has no store facts).
  Each (issue point, carrier, place, kind, allocation backing) is copied once, so chains of
  copies terminate. The round-1 unconditional copy of earlier loans is deleted (review F2).
- **Where it runs.**
  - `forwardCopiedDescriptor` records the descriptor (store, issue point, read point, source,
    carrier) and applies the rule to the loans already issued. Later source forms of the same
    collection read `Issues` in entry order (partition parents, aliases, scratch checks), so
    applying the rule there keeps the copies visible to them.
  - After collection, `issueCopiedDescriptorLoans` applies the same rule to every descriptor,
    to a fixpoint.
- **Memoization.** `carrierReaches` is memoized per (loan, carrier, read point). During
  collection the carrier origins hold only store facts, so each answer is fixed.
- **The read point (`callReadPoint`).** It is where the call read its arguments: the store, or
  the reaching definition the call was recovered through, moved to the producing terminator for
  a terminator call. The corpus case `run/borrow-loop-call-result/result-read-at-its-call` pins
  the reaching-definition branch. With that branch replaced by the store point, the case is
  rejected (`z-read-earlier-precise` on the mutant compiler); the base rejects it too.
- **Documentation.** `compiler/borrow-solver.md` states the single rule under the loop rules
  ("Copied descriptors").
- **Review F3.** `CopiedDescriptor` now sits above the `///` documentation of
  `LoanIssueContext`, which lists copied descriptors among its records.

## Sibling paths examined

| Path | Probe | Base | After | Note |
| --- | --- | --- | --- | --- |
| `retainCarriedLoans`, callable guard | `y-callable` (loop), `y-callable-noloop` | SEM202 (`f` changed while `v` lives; `list` changed) | same | the overwrite of the guarded carrier is already rejected, so the order cannot be exploited |
| callback store into the argument | `y-callback` | SEM202 (`s` live) | same | callback-stored views are retained carriers |
| generic Take transfer `PassT(s)` | `x-gtake` | SEM202 | SEM202 | recovered through the transfer's reaching definitions |
| subslice argument `Pass(s[0..1])` | `x-slice` | SEM202 | SEM202 | |
| field carrier `Pass(h.S)`, `h.S = list.AsSpan()` | `x-field` | SEM351 | SEM351 | pre-existing false rejection; routed to the Sprint 1 census (BP-R53) |
| `x-cond`, `x-nested` (my round-1 probes) | | SEM202 (`s` live) | same | these never reach this mechanism, because `s` itself is live at the change; the conditional and nested shapes that do reach it are the review's p08, p09, p04b and p04c, pinned below |

## Review shapes (REV-LOOP round 1, F1)

Both compilers ran the reviewer's probes natively and under the oracle
(`evidence/review-probes-base.txt`, `evidence/review-probes-after.txt`). Each shape the fix
closes now has a fail case and a read-first twin under `borrow-loop-call-result/`. Every twin
builds and gives the same exit natively and under the oracle (`evidence/twins-oracle-after.txt`).

| Probe | Corpus case or test | Base: native / oracle | After |
| --- | --- | --- | --- |
| p01 | `backedge-local-copy` | 89 / `0xDDDDDE0C` | SEM202 |
| p04b | `nested-inner-change` | 89 / `0xDDDDDE0C` | SEM202 |
| p04c | `nested-inner-call` | 215 / `0xBBBBBC3D` | SEM202 |
| p05 | `continue-store` | 89 / `0xDDDDDE0C` | SEM202 |
| p06b | `aggregate-result` | 89 / `0xDDDDDE0C` | SEM202 |
| p07b | `closure-reads-result` | 89 / `0xDDDDDE0C` | SEM202 |
| p08 | `if-merge-store` | 52 / `0xDDDDDDE7` | SEM202 |
| p09 | `match-merge-store` | 52 / `0xDDDDDDE7` | SEM202 |
| p10 | `escape-after-loop` | 42 / `0xDDDDDDDD` | SEM202 |
| p11 | `loop-break` | 89 / `0xDDDDDE0C` | SEM202 |
| p12 | `result-through-call-argument` | 15 / 15 | SEM202 |
| p15 | `copy-of-result` | 89 / `0xDDDDDE0C` | SEM202 |
| p19 | `if-value-call` | 89 / `0xDDDDDE0C` | SEM202 |
| p20 | `change-argument-result` | 89 / `0xDDDDDE0C` | SEM202 |
| p18 (cross-package) | `BorrowRelationNativeTests`: "a loop-carried copied descriptor from another package keeps its backedge loans" (source build and source-free consumer) | 89 / `0xDDDDDE0C` | SEM202 |
| `z-read-earlier` | `copy-through-earlier-result` | 89 / `0xDDDDDE0C` | SEM202 |

The other review probes give the same result on both compilers:
- rejected on both: p00, p02, p03, p04, p16;
- not compiled on either (unrelated binding errors): p06, p07, p13, p13b, p21;
- accepted on both with equal native and oracle exits: q01–q06, q09.

p17 (async) was not rerun here. The reviewer recorded it as rejected on both.

## Evidence

| Item | Before the fix | After the fix |
| --- | --- | --- |
| f9, f9b | build 0; native 42; oracle `0xDDDDDDDD` | SEM202 at `list.Add` (18:9) |
| f9c | build 0; native 89; oracle `0xDDDDDE0C` | SEM202 at `list.Add` (14:9) |
| Round-1 corpus cases, native and oracle (`evidence/oracle-base.txt`, `oracle-after.txt`) | 9 fail shapes accepted (native 89; oracle `0xDDDDDE0C`, `backedge-call-store` `0xBBBBBBBF`); 13 run cases 42 / 42 | SEM202; 42 / 42 |
| New selection (`DisplayName~borrow-loop-call-result/` plus the cross-package test, 55 tests) | 28 failed (`evidence/before-fix.trx`): the 24 fail cases accepted, the cross-package test, and the 3 precision run cases rejected | 55/55 |
| Focused selection (BorrowRelation, DenseParity, BorrowBaselineProduction and the new selection) | — | 231/231 (`evidence/focused-after.trx`); DenseParity goldens unchanged |
| `Slice=architecture` | — | 192/192 (`evidence/architecture-after.trx`) |
| Corpus-wide (all slices, 16 shard classes) | not rerun on the base (4831 existing cases) | 4885/4885 (TRX `7afcd060`, sha256 `a9f201a57318aff8…`, kept in `.buk/test-results`; the 54 new cases included) |
| Borrow-matrix sample (base seed `a7010d238`) | — | 4/4 shards (`evidence/matrix-sample-after.trx`) |
| Std grants; bsum, Rift, Weave grant builds | — | all pass (Std grants 152 s wall) |

## Flip list

| Program | Base | After | Disposition |
| --- | --- | --- | --- |
| f9, f9b, f9c, the 24 `fail/borrow-loop-call-result/` cases and the cross-package test | accepted (oracle use after free, except p12) | SEM202 | the defect's own shape; see the p12 note below |
| q07 `overwritten-source-before-call` | SEM202 | accepted; native 42, oracle 42 | recorded precision gain: the deleted unconditional copy gave `v` the overwritten earlier view of `list` |
| q08 `overwritten-source-each-trip` | SEM202 | accepted; native 42, oracle 42 | recorded precision gain, with the same cause in a loop |
| `result-read-at-its-call` | SEM202 | accepted; native 42, oracle 42 | recorded precision gain: the call reads `s` at `w`'s definition, before `list`'s view is stored |

p12 is `Both(Pass(s), other.AsSpan())`. It returns `other` at run time, but by `Both`'s
signature `v` may be the loop-carried view of `list`. The base accepted it only because it lost
that loan.

No accepted program became rejected apart from the defect's shapes. Corpus, matrix sample,
Std and dogfood show no other flip.

## Cost (indicative; shared machine, not the gate protocol)

| Measurement | Fix | Base |
| --- | --- | --- |
| bsum cold build, `--jobs 1`, measure-report wall (ms), 3 alternating runs | 11071, 11044, 11135 (median 11071) | 11042, 11109, 10972 (median 11042) |
| bsum cold build, default jobs, wall (s), 5 alternating runs | 11.21, 10.96, 10.27, 11.41, 9.71 | 10.93, 10.43, 9.80, 9.60, 9.88 |

The `--jobs 1` medians differ by 0.3 %. The default-jobs runs vary by up to 1.7 s between runs
on this shared machine. Production `mirWork` is unchanged (below).

## Job-count parity and numeric policy (rulings BP-R53, BP-R56)

The runs used the BP-R56 sources, with the compiler rebuilt from them. `.buk/probes/jobs.sh`
makes cold builds at `--jobs` 1, 2 and 8. Every build uses one private cache path and one output
path, both wiped before it. `evidence/jobs/<case>-j<n>/` holds the diagnostics, the SHA-256 of
every output and the measure-report counters.

| Case | Diagnostics | Outputs | Work counters |
| --- | --- | --- | --- |
| p04c (nested fail shape) | identical at 1/2/8: SEM202 | none (rejected) | none (rejected build) |
| p04c read-first twin | identical | every non-`.bki` output identical | identical, except `functions-verified-speculative`, reported only at 2 and 8 |
| dogfood bsum | identical | every non-`.bki` output identical | identical, except `functions-verified-speculative`, `functions-materialized-speculative` and `contracts-precomputed`, reported only at 2 and 8 |

- **The `.bki` files.** They differ only in their `manifest` section. That section holds the
  DPAPI-signed authority record (`authority`, `signature`). It also differs between two runs at
  `--jobs 1`, so it is not a job-count effect.
- **The speculative counters.** They come from the PERF-PARALLEL-001 speculative scheduler, and
  the base compiler reports the same counters.
- **Round 1.** The BP-R53 run on `00675ecee` checked f9c, the straight-call twin and bsum the
  same way and gave the same result.

Strict numeric policy, after `grants`: 39 sources, 0 violations, compliant. Production
`mirWork` is 5,344,379, exactly the reference (`evidence/numeric-policy.json`).
