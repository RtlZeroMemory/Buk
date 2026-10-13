# REPLACE-RESULT-BACKING-001: a Replace result follows the token's prior payload

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (relation semantics, borrow solve, public contracts) |
| Depends on | BORROW-PRECISION-CLOSEOUT-001 (PR69); decision FN2 (proposed) |
| Unblocks | two exchange rows pinned to SEM202 by PR69 |
| Decisions | BA1, BA8, OD2/OD2a/OD2b, the PR69 coordinator ruling of 8 October 2026 (precision regression accepted for soundness); needs a new owner decision (below) |
| Profile | stdlib-core |
| Status | queued |
| Deferral verdict | NEW; needs the owner's relation-atom decision; ERA1 final review ruling D6 (9 October 2026) |

> **Programme (proposed, BORROW-FINAL-PLAN-001):** Proposed Final Borrow Checker Sprint 5; its owner relation-atom decision is proposed as FN2 in the [decision log](../../development/decision-log.md) (explicit owner ratification). Programme order places it after BORROW-PRECISION-SURVIVORS-001 (order, not a code dependency). Audit claim C16: under canonical semantics as written, today's SEM202 is correct until FN2 lands.

## Problem

`slot.Replace(take incoming)` moves the old payload out of the token's referent and
stores `incoming` there. The returned value depends on what the referent held
*before* the exchange. It is not a view of the token or of its referent.

Today a body such as

```
func Swap(change slot: MutView[Span[u8]], next: Span[u8]): Span[u8] { return slot.Replace(next); }
```

infers `ExclusiveBorrow(result, slot)` plus `BackedBy(result, slot)`. PR66 inferred
`SharedBorrow(result, slot)`. At the caller, the result therefore keeps a loan of the
token. Through derived liveness (`BorrowAccesses.useCarriers`) it then keeps every loan
the token carries live, including the loan that the same call retained into it.

PR69 fixed the retention carriers (`BorrowIssue.callRetentions` targets every view
alias, and `viewedStep` follows a token taken from a case payload). Before that fix,
the retained loan sat on a dead local, which was unsound: a source write while the
slot or its array was read later was accepted. With the fix, this valid program is
rejected:

```
let old = Swap(change slot, second.AsSpan());
second[0] = 1;              // SEM202 today: 'second' changed while 'holders' borrows it
return i32.From(old[0]);    // old holds `first`'s view, not `second`'s
```

## Needed relation facility (proposed as decision FN2)

FN2 proposes the concrete shape to ratify: atom
`prior_backed_by(result, <Change input>)` — the result carries the
dependencies the Change input's payload had at entry and borrows nothing
from the token place; admitted only for the moved-out payload of
`MirViewReplace`; never EL1-default-read; refines only an identical atom;
new `.bki` atom kind with cohort advance and forged-input verification;
`status/compiler-primitives.json` entry. Until FN2 ratifies, options (a)/(b)
below remain the open alternatives and this slice does not start.

The callee must be able to state, and inference must produce: "the result carries the
dependencies the Change input's payload had at entry, and borrows nothing". BA1 and
BA8 currently forbid this spelling:
- `backed_by(result, slot)` with `slot` a Change input is SEM351 in the body check;
- a Change source of a retention is SEM201.

So the slice needs an owner decision on one of:
- (a) a new relation atom, for example a prior-payload backing of a Change input,
  projected in `.bki` and verified source-free; or
- (b) admitting `BackedBy(result, <Change input>)` with the meaning "the input's
  dependencies at entry", with BA1/BA8 amended.

The recommended default is (a), because it leaves the existing atoms' meanings intact.
The callee check must prove that the result is the moved-out payload, not a view of
the referent: `MirRelationInference.payloadObservation` for `MirViewReplace`. The
caller must then issue the result only the prior payload's loans, and no loan of the
token place.

## Rows to re-admit

| Row | PR69 pin | Acceptance |
| --- | --- | --- |
| tests/corpus/fail/borrow-precision/exchange-old-payload-backing | SEM202 @16:5 | back to run/, exit 42 |
| BorrowRelationNativeTests `concrete view exchange returns old backing separately from incoming retention` (mutateOld = false) | SEM202 at `second[0] = 1;` | accepted, native 42 |

## Unsound twins that must stay rejected

- The same test with mutateOld = true: writing `first` while `old` is live (SEM202).
- fail/borrow-precision/mutview-exchange-call-source-write: writing the incoming
  source while the slot is read later (SEM202).
- fail/borrow-precision/mutview-retention-call-source-write,
  mutview-retention-call-holder-write and mutview-set-holder-source-write (SEM202).
- A body that returns a view of the referent after the exchange (`slot.Replace(x);
  return slot.Get();`) keeps borrowing the token.
- Source-free: the BorrowRelationNativeTests source-free exchange cells stay SEM202.

## Documents and ledgers to update

`language/borrowing.md` (atom list and Replace rule, per FN2),
`compiler/borrow-solver.md`, `status/compiler-primitives.json`,
`status/language-capabilities.json` (`lang.borrow-core`, with evidence).

## Acceptance

- The owner decision is recorded in the decision log.
- The two rows are re-admitted with native output, and every twin above stays rejected
  from source and source-free.
- The borrow corpus, `Category=BorrowMatrixSample` and `Category=BorrowMatrix` show
  no other change.
