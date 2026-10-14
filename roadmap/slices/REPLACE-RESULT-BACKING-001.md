# REPLACE-RESULT-BACKING-001: a Replace result follows the token's prior payload

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (relation semantics, borrow solve, public contracts) |
| Depends on | BORROW-PRECISION-CLOSEOUT-001 (PR69); decision FN2 (ratified 13 October 2026); the Sprint-4 integration of BORROW-PRECISION-001 |
| Unblocks | two exchange rows pinned to SEM202 by PR69 |
| Decisions | BA1, BA8, OD2/OD2a/OD2b, the PR69 coordinator ruling of 8 October 2026 (precision regression accepted for soundness); FN2 (ratified) |
| Profile | stdlib-core |
| Status | queued (member of BORROW-PRECISION-001) |
| Deferral verdict | NEW; ERA1 final review ruling D6 (9 October 2026); the required relation-atom decision is now ratified as FN2 |

> **Final Borrow Checker plan (accepted 13 October 2026):** member RELATIONS of [BORROW-PRECISION-001](BORROW-PRECISION-001.md) (Sprint 4). Decision FN2 ratified option (a), the `prior_backed_by` atom, on 13 October 2026. Claim C16: until it lands, today's SEM202 is correct under canonical semantics as written.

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

## Needed relation facility (decision FN2, ratified)

FN2 ratified this shape on 13 October 2026 (option (a); option (b), amending BA1/BA8, is rejected). The atom is
`prior_backed_by(result, <Change input>)` — the result carries the
dependencies the Change input's payload had at entry and borrows nothing
from the token place; admitted only for the moved-out payload of
`MirViewReplace`, and only when the token provably still names its entry
referent and no store, Replace or write-through reaches that referent on any
path before the move-out. Descriptor rebinding, including through aliases or
calls, must preserve proven entry-referent identity; unknown lineage refuses
the atom. The rebind-then-Replace twin `slot = replacement; return slot.Replace(empty);`
must not claim the original slot's entry dependencies. The double-Replace twin
`slot.Replace(next); return slot.Replace(empty);` must be refused, from source
and source-free. Never EL1-default-read; refines only an identical atom;
new `.bki` atom kind with cohort advance and forged-input verification;
`status/compiler-primitives.json` entry. Its consumer is Std's MutView token API:
`Replace` on a token whose payload is a view.

The callee must be able to state, and inference must produce: "the result carries the
dependencies the Change input's payload had at entry, and borrows nothing". BA1 and
BA8 currently forbid this spelling:
- `backed_by(result, slot)` with `slot` a Change input is SEM351 in the body check;
- a Change source of a retention is SEM201.

FN2 selects the new atom and rejects reinterpreting `BackedBy(result, <Change
input>)`, because the new atom leaves existing meanings intact.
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
- A rebind-then-Replace body and a double-Replace body cannot state or infer
  `prior_backed_by(result, slot)` for the entry slot. Exercise direct, alias
  and call-mediated rebinding, joins with unknown lineage, and an unchanged-
  token positive. Source-free callers must retain the actual returned payload's
  backing; writing that source while the result is live stays rejected.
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
