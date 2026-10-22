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

## FINAL-FIX-8: review rev-fix-36 r1 F4 and F5

Same branch after the merge of FINAL-INT `378fe3969` (which carries FINAL-FIX-6's merge).

### F4: the other base miscompiles BP-R265 closed (tests)

Each probe below was `native 7 / oracle 7` on `f25c87075` (rev-fix-36's base run) and is SEM351
with the repair. They are now pins in `fail/borrow-core/`, and the row's case list names them.

| Pin | Probe | What it stores |
| --- | --- | --- |
| `bp-r265-tuple-elem-of-call-arg-escape` | e01 | a tuple element of a call result, retained by `AddReserved` |
| `bp-r265-tuple-elem-of-call-store-escape` | e02 | a tuple element of a call result, field-stored |
| `bp-r265-lending-field-of-call-escape` | e07 | the field that lends the callee's local (field precision) |
| `bp-r265-crossed-field-of-call-escape` | e08 | the same through crossed sources |
| `bp-r265-nested-view-struct-field-of-call-escape` | e11 | `.I.S`, a field of a view-struct field |
| `bp-r265-view-struct-field-of-call-whole-escape` | e12 | `.I`, a selection shorter than its lending path `.I.S` (`selectCarrierPath`'s `_, [] -> Some []` arm) |
| `bp-r265-union-field-of-call-escape` | e13 | `.V`, a union field: a FieldProjection selection checked against a CaseFieldProjection path |
| `bp-r265-method-result-field-escape` | e15 | a field of a method result |
| `bp-r265-forwarded-call-field-escape` | e21 | a field of a call that forwards its argument through two helpers |
| `bp-r265-tuple-elem-of-field-of-call-escape` | e24 | `.T.0`, a tuple element of a field |
| `bp-r265-view-struct-result-field-escape` | e26 | the lending field of a view-struct result |

The valid twin `run/borrow-core/bp-r265-view-struct-result-disjoint-field-valid` (e27, 42 on
the base and here) stores the field that lends only the caller's span.

### F5: a nested scalar projection (false rejection, REPAIR)

`l.AddReserved(Pq(a.AsSpan()).P.Y)` (e33) was SEM351 on `f25c87075` and after BP-R265a.
`scalarProjectionOf` required every projection in the chain to hold no view, so the `Pair`-typed
`.P` stopped it.

**Repair.** Only the projected leaf (after a Take or Look pass) must hold no view. The field and
case-payload reads under it only need to reach the call result. They are read, not kept.
`MirFacts.projectionChain` is not reused here because it reads no case payloads, which this
reading accepts already. The change is monotone: it accepts every case the old reading accepted,
and a leaf that can hold a view stays rejected.

**Pins** (`run/borrow-core/`, each 42; each SEM351 before this fix on `378fe3969`):
- `bp-r265a-nested-scalar-projection-of-call-valid` (e33);
- `bp-r265a-nested-scalar-projection-caller-span-valid` (`Pq(keep).P.Y`);
- `bp-r265a-three-deep-scalar-projection-of-call-valid` (`.Q.P.Y`);
- `bp-r265a-tuple-scalar-projection-of-call-valid` (`.T.1`).

The view-leaf twins stay SEM351: e31 (Take of `.X` to a retaining user function), e01, the
nested `.P.X` probe f4, and the i01d pin.

### Evidence

- **Probes.** 114 probes (rev-fix-36's e set, its BP-R233 set listrr: rev-final-s1 i01*/i02/i03/i09/fr-*
  and rev-places-s3 x/y/z, plus five F5 twins), one at a time. They ran before the fix
  (Production) and after it in both modes, using the runner at `.buk/ff8/run.sh`.
  - Before the fix, every probe that compiles matches rev-fix-36's h4 table.
  - After the fix, only e33, f2, f3 and f5 move, each from SEM351 to 42 natively and in the
    oracle build.
  - Shadow-assert gives the same results as Production.
  - Oracle violations: 0.
- **Pins.** `DisplayName~bp-r265|field-of-call`: 27/27 in both modes.
- **Focused.** `Category=BorrowBaselineLedger`, plus the corpus `borrow-`, `forwarded-lending` and
  `memory-safety` cases: 4095/4098 in both modes.
  - Production TRX: `.buk/test-results/cebf947a551a4add913b70cbdace5d33`.
  - Shadow-assert TRX: `.buk/test-results/d70e6a216f9d4093bc98899006c502e1`.
  - The 3 failures are FINAL-FIX-5's red `generic-interface-retention-open-input-*` pins.
- **Fact-producer gate.** The one catch-all arm of `scalarProjectionOf` moved into its nested
  `reaches`. Its allowlist entry is renamed to `scalarProjectionOf/reaches`, with count 1 and the
  reason unchanged. `check` passes.
