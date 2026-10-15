# LOOP-CALL-RESULT-ORIGINS-001 record

Slice [specification](../../slices/LOOP-CALL-RESULT-ORIGINS-001.md). Pre-empts the Final Borrow
Checker programme per plan §8 (rulings BP-R32, BP-R45). Branch
`slice/loop-call-result-origins-001`, created at `ef13ad251`, with the Sprint 1 integration
branch merged at `a7010d238` (`origin/slice/borrow-baseline-integration-001` at `cf1f8a05a`).
Every build used `NuGetAudit=false` for that command only (BP-R19 interim, disclosed).

## Source finding

C06-FIX1 found f9, f9b and f9c while repairing COINCIDENT-USE-LIVENESS-001 (BP-R45). Its debug
dump showed `s`'s loans 15, 16 and 23 on the list, last used by the `Pass(s)` call at p42, and
`v`'s loans 3–6 all on `other`. The probes are copied into the ignored `.buk/probes/` of this
worktree, together with the variants `x-*`, the twins `t-*` and the sibling probes `y-*`.

## Cause

`collectLoans` walks the entries in order. A call result that copies a span argument of its
own type (`BorrowIssue.copiedDescriptor`) is issued again every loan whose carrier overlaps the
argument place (`forwardCopiedDescriptor`). Only loans already in `Issues` were copied, so a
loop-carried loan was missed: one that the backedge store `s = list.AsSpan()` (or
`s = Either(..)`) issues later in entry order. An instrumented build of f9c showed it. The
store of `v` at p44 recovered the call `Pass(s)`, no call-result loan was issued, and only the
entry view's loans 1 and 2 on `other` were copied. The view loans 7 and 8 on `list`, issued at
p84 for `s`, were never copied.

## The repair

- `forwardCopiedDescriptor` records each copied descriptor: store, issue point, read point,
  source and carrier. It still copies the loans issued before it, unchanged.
- The read point is where the call read its arguments (`callReadPoint`). That is the store,
  or the reaching definition it was recovered through, moved to the producing terminator for a
  terminator call.
- After the collection pass, `issueCopiedDescriptorLoans` runs to a fixpoint. It copies every
  other loan, except carrier guards as before, whose carrier overlaps the source and whose
  store reaches the read point (`carrierReaches`). Each (issue point, carrier, place, kind,
  allocation backing) is copied once, so chains of copies terminate. This follows the existing
  `issueCopiedCaptureLoans` pattern.
- The rule is stated in `compiler/borrow-solver.md` under the loop rules ("Copied
  descriptors").

Because the copies made during collection are unchanged, no program becomes more permissive.
A loan is newly copied only when its store reaches the call's read.

## Sibling paths examined

| Path | Probe | Base | After | Note |
| --- | --- | --- | --- | --- |
| `retainCarriedLoans`, callable guard | `y-callable` (loop), `y-callable-noloop` | SEM202 (`f` changed while `v` lives; `list` changed) | same | the overwrite of the guarded carrier is already rejected, so the order cannot be exploited |
| callback store into the argument | `y-callback` | SEM202 (`s` live) | same | callback-stored views are retained carriers |
| generic Take transfer `PassT(s)` | `x-gtake` | SEM202 | SEM202 | recovered through the transfer's reaching definitions |
| subslice argument `Pass(s[0..1])` | `x-slice` | SEM202 | SEM202 | |
| field carrier `Pass(h.S)`, `h.S = list.AsSpan()` | `x-field` | SEM351 | SEM351 | pre-existing rejection; unchanged |
| conditional backedge store, nested loops | `x-cond`, `x-nested` | SEM202 (`s` live) | same | genuine conflicts through `s` itself |

## Evidence

| Item | Before the fix | After the fix |
| --- | --- | --- |
| f9, f9b | build 0; native 42; oracle `0xDDDDDDDD` | SEM202 at `list.Add` (18:9) |
| f9c | build 0; native 89; oracle `0xDDDDDE0C` | SEM202 at `list.Add` (14:9) |
| 9 corpus fail shapes, native and oracle (`evidence/oracle-base.txt`, `oracle-after.txt`) | all accepted; native 89; oracle `0xDDDDDE0C`, `backedge-call-store` `0xBBBBBBBF` | SEM202 at the `list.Add` |
| 13 corpus run cases, native and oracle | 42 / 42 | 42 / 42 |
| New corpus selection (`DisplayName~borrow-loop-call-result/`) | 9 of 22 failed, every fail case accepted (`evidence/before-fix.trx`) | 22/22 |
| Focused selection (BorrowRelation, DenseParity, BorrowBaselineProduction, new corpus) | — | 198/198 (`evidence/focused-after.trx`); DenseParity goldens unchanged |
| `Slice=architecture` | — | 192/192 (`evidence/architecture-after.trx`) |
| Corpus-wide (all slices, 16 shard classes) | not rerun on the base (4831 existing cases) | 4853/4853 (TRX `881e8c15`, kept in `.buk/test-results`; the 22 new cases included) |
| Borrow-matrix sample (base seed `a7010d238`) | — | 4/4 shards (`evidence/matrix-sample-after.trx`) |
| Std grants; bsum, Rift, Weave grant builds | — | all pass |

## Flip list

| Program | Base | After | Disposition |
| --- | --- | --- | --- |
| f9, f9b, f9c and the 9 `fail/borrow-loop-call-result/` shapes | accepted, oracle UAF | SEM202 | the defect's own shape |

Corpus, matrix sample, Std and dogfood: no other flip.

## Job-count parity and numeric policy (ruling BP-R53)

Run on the READY sources (`00675ecee`, compiler rebuilt from them).
`.buk/probes/jobs.sh` makes cold builds at `--jobs` 1, 2 and 8. Every build uses one private
cache path and one output path, both wiped before it. Evidence: `evidence/jobs/<case>-j<n>/`
holds the diagnostics, the SHA-256 of every output and the measure-report counters.

| Case | Diagnostics | Objects and executable | Work counters |
| --- | --- | --- | --- |
| f9c (fail shape) | identical at 1/2/8: SEM202 at 14:9 | none (rejected) | none (rejected build) |
| straight-call-read-first (run twin) | identical | every `.obj` and the `.exe` identical; `measuredObjectBytes` 6544 | identical, except `functions-verified-speculative`, reported only at 2 and 8 |
| dogfood bsum | identical | every `.obj` and the `.exe` identical; `measuredObjectBytes` 54864 | identical, except `functions-verified-speculative`, `functions-materialized-speculative` and `contracts-precomputed`, reported only at 2 and 8 |

- **The `.bki` files.** They differ only in their `manifest` section. That section holds the
  DPAPI-signed authority record (`authority`, `signature`). It also differs between two runs
  at `--jobs 1` (checked on the twin), so it is not a job-count effect.
- **The speculative counters.** They come from the PERF-PARALLEL-001 speculative scheduler.
  The base compiler reports the same counters for the twin at every job count, with no
  difference from the fix.
- **Base comparison.** The twin's non-`.bki` outputs equal the base compiler's. The base bsum
  build did not run: its grant does not cover the base compiler identity.

Strict numeric policy, after `grants`: 39 sources, 0 violations, compliant. Production
`mirWork` is 5,344,379, exactly the reference (`evidence/numeric-policy.json`).
