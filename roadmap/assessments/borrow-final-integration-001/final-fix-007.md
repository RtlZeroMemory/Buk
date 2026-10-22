# BORROW-FINAL-FIX-007: one result reading for never-returning bodies (BP-R264a)

Fix branch `slice/borrow-final-fix-003` (writer FINAL-FIX-7, after FINAL-FIX-3), merged with FINAL-INT at
`378fe3969` first. Source: review rev-fix-36 r1, Branch 1, findings F1 to F3. Rulings: BP-R264, BP-R264a, BP-R257(b).

## Defects

- **F1 (false rejection, generic class of BP-R264).** A generic never-returning body whose signature mixes a Change
  and a Look source was still SEM351 at its store into the Change input. An example is
  `func Save[T](change d: Holder, b: Span[u8], x: T): Span[u8] fails i32 { d.Saved = b; fail 7; }`. It failed on
  f25c87075, on FINAL-FIX-3 and on FINAL-INT `378fe3969`, in both verification modes.
  - FINAL-FIX-3 had repaired the concrete ceiling. The generic failure came from another place:
    `MirSummaryScheduler.applicationRelations`.
  - An application re-completes its substituted signature, and it still did that with `BodylessReading.bodyBound`.
  - At `T = i32` the reading is the mixed pair, which `bodyBound` refuses. The application then fell back to
    relations that do not hold the retention `backed_by(d, b)`.
  - The open-result form (`: T` at `T = Span[u8]`), the generic method, the generic failure-payload form and the
    generic view-struct result form fail the same way.
- **F2 (internal error, BP-R257(b)).** A valid never-returning body with only a Change source and a borrowed result
  was an internal error. The example is `func Save(change d: Holder, x: i32): Span[u8] fails i32 { d.Count = 1; fail 7; }`
  (probe n24c, with its generic twin n24).
  - The error text was `internal compiler error: MIR061 forwarded relation cannot weaken its source loan`, with build
    exit 5.
  - `bodyBound` promoted the ceiling's read-only result to an exclusive borrow of `d`. The caller's `catch` join then
    weakened that loan.
  - The returning twin n26 runs 42.

## Repair: one rule (BP-R264a)

`MirSummaryScheduler.resultBound function'` is the one owner of the bound that a body's result reading is made.

- **A body with a return exit:** `BodylessReading.bodyBound`, unchanged. A return can reach the result through an
  exclusive-capable source, so the promotion is required.
- **A body without a return exit** (every path fails, traps or diverges): the plain conservative signature reading.
- Both readers use it:
  - the no-return ceiling (`noReturnCeiling`), which also loses FINAL-FIX-3's `Option.orElse` fallback;
  - an application's result completion in `applicationRelations`.
- The failure completion keeps `bodyBound`, because fail exits do hand their payload to callers.
- A reading that is not canonical (`RelationDescriptor.create` refuses it) still yields no contract, so it fails
  closed.
- `hasReturnExit` is the one predicate that says whether a body has a return exit. `describesResult` reads it too.

**Soundness.**
- No return reaches the result of such a body, so any result contract holds of it vacuously.
- The plain reading differs from `bodyBound` in one way only: a shared rather than an exclusive borrow of an
  exclusive-capable source. Callers apply exactly this reading to a bodyless boundary of the same signature.
- A source-free consumer that reads it from a `.bki` therefore trusts nothing that a bodyless declaration would not
  already give it. This is BP-R220a's "a forged ceiling weakens nothing", restated for the plain reading.
- Retention and failure facts still come from `inferRetentions` and the fail exits, and this change does not touch
  them.

**Budget exhaustion (residual stays).**
- The one rule does not cover `residual/budget-ceiling-mixed-change-look-drops-contract`.
- A budget-exhausted body may return, and its ceiling is checked against its returns like a stated contract. So it
  keeps `bodyBound` and its exclusive promotion.
- The row stays carried to BORROW-CLOSEOUT-002, and `bp-r264a-census.py` records why.

## Probe evidence

Runner: a copy of rev-fix-36's runner. Each probe runs one at a time with timeout 120, in Production and
`shadow-assert`, natively and as an oracle build (`BUK_RUNTIME_ORACLE=poison-quarantine-v1`).

The probe set has 149 probes:
- rev-fix-36's 31 n-probes;
- the 118 probes of FINAL-FIX-3's tables, which cover the BP-R220a n-set, rev-residuals r2/r3/r4 and the ff3 cases.

Three source directories (`rev-residuals-1`, `borrow-precision-residuals-001`) were removed during the run. Their
sources were recovered from the run copies into `.buk/ff7/pall` and are listed in
[probe-list.txt](evidence/ff7/probe-list.txt).

Seven new twins (probes `g1`–`g4` and `w1`–`w3`) are in [twin-probes.txt](evidence/ff7/twin-probes.txt).

The base is `378fe3969` (copied binaries); the candidate is this branch.

- **Production equals shadow-assert** on both trees, for all 149 + 7 probes.
- **Oracle violations: 0.**
- **Only the intended moves**, listed below. The other 142 of the 149 are identical.

| Probe | Base 378fe3969 | Candidate |
| --- | --- | --- |
| n08 generic valid | SEM351 @10:73 (in Save) | 42 / oracle 42 |
| n09 generic kept-write | SEM351 @10:73 | SEM202 @17:5 (the caller's write) |
| n10 generic callee-local | SEM351 @10:73 | SEM351 @14:13 (the caller's call) |
| n11 open result kept-write | SEM351 @10:66 | SEM202 @17:5 |
| n11v open result valid | SEM351 @10:66 | 42 / 42 |
| n24 generic Change-only | MIR061 internal (exit 5) | 42 / 42 |
| n24c concrete Change-only | MIR061 internal (exit 5) | 42 / 42 |
| g1 generic failure payload valid | SEM351 | 42 / 42 |
| g2 generic failure payload write | SEM351 | SEM202 @11:5 |
| g3 generic method valid | SEM351 | 42 / 42 |
| g4 generic method kept-write | SEM351 | SEM202 @12:5 |
| w2 generic view-struct result valid | SEM351 | 42 / 42 |
| w3 generic view-struct result kept-write | SEM351 | SEM202 @10:5 |
| w1 concrete view-struct result valid | 42 | 42 (unchanged) |

Notes on the table:
- n27 is a syntax error in the probe itself (SYN013), the same on both trees.
- n13 stays the conservative SEM351 that rev-fix-36 recorded as not a defect.

Tables: [base-prod](evidence/ff7/base-prod.txt), [base-shadow-assert](evidence/ff7/base-shadow-assert.txt),
[cand-prod](evidence/ff7/cand-prod.txt), [cand-shadow-assert](evidence/ff7/cand-shadow-assert.txt) and the
`twins-*` files.

## Pins

**Run cases (42)** in `tests/corpus/run/relations/`:
- `never-returns-mixed-generic-valid` (n08)
- `-generic-open-result-valid` (n11v)
- `-generic-method-valid` (g3)
- `-generic-failure-valid` (g1)
- `-generic-view-struct-result-valid` (w2)
- `-view-struct-result-valid` (w1)
- `never-returns-change-only-result-valid` (n24c)
- `never-returns-change-only-generic-result-valid` (n24)

**Fail twins** in `tests/corpus/fail/relations/`:
- `never-returns-mixed-generic-kept-write` (SEM202)
- `-generic-open-result-kept-write` (SEM202)
- `-generic-callee-local` (SEM351)
- `-generic-method-kept-write` (SEM202)
- `-generic-failure-write` (SEM202)
- `-generic-view-struct-result-kept-write` (SEM202)
- `never-returns-mixed-retention-failure-write` (FINAL-FIX-3's ff3-c2, SEM202)
- `never-returns-mixed-retention-method-kept-write` (ff3-c4, SEM202)

Every fail pin carries an `@ line:col` position.

**Source-free pairs** in `tests/borrow-matrix/bp-r264/`:
- `sf-never-returns-mixed-valid` and `sf-never-returns-mixed-generic-valid` run 42.
- `sf-never-returns-mixed-kept-write` and `sf-never-returns-mixed-generic-kept-write` are SEM202.
- All four are `ok` in both library modes; see [sf-pairs.txt](evidence/ff7/sf-pairs.txt).
- On FINAL-FIX-3, rev-fix-36 recorded `generic-kept-write` as SEM351 inside the library.

**Parity sample headroom.** The store now holds 147 pairs. With the 48 seeded draws that is 195 of the ceiling of
200.

**Census** (`bp-r264a-census.py`, idempotent):
- `false-rejection/never-returning-mixed-change-look-ceiling-SEM351` gains the generic class, the twins and the pairs.
  Its owner is now `resultBound`.
- `internal-error/never-returning-result-contract-MIR062` gains the n24c route. Its message differs from the row's
  historical MIR062 text, so it is a distinct route. It also gains the two Change-only pins.
- The budget residual gains the note that the one rule does not cover it.

## Std

`explain borrow --json` over all 20 Std packages (base `378fe3969` and candidate): 0 moves over 1176 subjects
([std-contract-diff.txt](evidence/ff7/std-contract-diff.txt)).
