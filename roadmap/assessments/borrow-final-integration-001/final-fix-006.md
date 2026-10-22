# BORROW-FINAL-FIX-006: projections of a borrowing call result (BP-R265, BP-R265a)

Fix branch `slice/borrow-final-fix-006`, cut at the frozen FINAL-INT candidate `f25c87075`.
Source: review rev-final-s1 r1 F1 (BP-R256 incomplete); rulings BP-R265 and BP-R265a.

## BP-R265: a stored projection of a call result (soundness)

**Defect.** A field (or deeper projection) of a borrowing call result, stored straight into a
Change input, escaped the callee's frame: `l.AddReserved(Pk(a.AsSpan()).X)`. It was accepted
wrong code on main `6560eba58` and on `f25c87075`: native and oracle builds exit 7 after a stack
Clobber. `BorrowForwarding.storesBorrowedResult` removed the passing form and then asked
`BorrowCalls.resolvedCall`, which resolves no `MirField(<call>, X)`.

**Repair.**
- The stored value is read to its call through `MirFacts.projectionChain`: field reads, view
  reads and Look passes. That chain is the one projection reading; `lentArgumentStorage`'s `lent`
  now reads it as well.
- The call's lending result paths that the field selection overlaps are checked
  (`BorrowCalls.resultBorrowTargets`, `selectCarrierPath`). A result path that names no place of
  the result type is kept, so the check fails closed.
- A projection that can hold no view keeps no borrow (BP-R254).

**Census.** Row `soundness/field-of-call-result-retention-escape` (added by FINAL-INT-11 with its red i01 pin), extended by
`bp-r265-census.py`. It is the sibling of `soundness/nested-call-argument-retention-escape`.

**Pins** (corpus, both verification modes):

| Pin | Probe | Expectation |
| --- | --- | --- |
| `fail/memory-safety/field-of-call-result-retention-escape` (FINAL-INT-11's red pin) | i01 | SEM351 |
| `fail/borrow-core/bp-r265-field-field-of-call-arg-escape` | i01d | SEM351 |
| `fail/borrow-core/bp-r265-field-of-call-store-escape` | i01e | SEM351 |
| `fail/borrow-core/bp-r265-single-field-of-call-arg-escape` | i01g | SEM351 |
| `fail/borrow-core/bp-r265-mixed-field-of-call-local-escape` | `Pm(keep, a.AsSpan()).Z`, base 7/7 | SEM351 |
| `run/borrow-core/bp-r265-field-of-call-caller-span-valid` | i01v | 42 |
| `run/borrow-core/bp-r265-field-of-call-store-caller-span-valid` | i01ev | 42 |
| `run/borrow-core/bp-r265-mixed-field-of-call-caller-valid` | `.X`, accepted on main | 42; field precision keeps it |
| `run/borrow-core/bp-r265-plain-field-of-call-store-valid` | plain `i32` field | 42 |

**Source-free pair.** `tests/borrow-matrix/bp-r265/`: `sf-field-of-call` is SEM351 at the
producer, and `-valid` runs 42. Both hold in the `source-path` and `published-artifact` modes.

**Probe moves** (Production, this fix against a build of `f25c87075`):
- 27 probes: the reviewer's i01–i09 and these twins. Only i01, i01d, i01e, i01g and the `.Z`
  twin move, each from 7/7 to SEM351.
- Shadow-assert gives the same results as Production.
- The rev-places-s3 x/y/z set (50 probes, covering the rev-exits-bpr256 r1/r2 probes) has no
  moves.

## BP-R265a: a Take pass of a scalar projection (false rejection)

`l.AddReserved(Pk(a.AsSpan()).Y)` into `List[i32]` was SEM351 on main, on `f25c87075` and with
the BP-R265 fix. So was its caller-span form, `Pk(keep).Y`. The `let` and `+ 0` forms ran 42.

The rejection came from `exactMaterialization`. `scalarProjectionOf` did not read through the
argument's passing form, so a Take pass of a scalar projection of the result never counted as an
exact consumption.

**Repair.** `scalarProjectionOf` reads a Take or Look pass of a value as the passed value. A
Change pass is unchanged. The callee receives a scalar copy, which keeps no borrow.

**Pins.**
- `run/borrow-core/bp-r265a-plain-field-of-call-arg-valid`: 42.
- `run/borrow-core/bp-r265a-plain-field-of-call-caller-span-valid`: 42.

These pins are in the row's case list.

## Evidence (final tree, after the merge of FINAL-INT `0b7024015`)

- **Probes.** 31 probes, one at a time, in Production and shadow-assert, with identical results.
  - y1 and its caller-span form run 42 natively and in the oracle build.
  - i01, i01d, i01e, i01g and the `.Z` twin are SEM351.
  - Every other probe gives the same result as on the `f25c87075` base.
- **rev-places-s3 x/y/z set.** All 50 probes give the same results as on `f25c87075`.
- **Source-free pair.** Both library modes give `ok`: SEM351 at the producer, and 42.
