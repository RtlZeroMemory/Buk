# BORROW-FINAL-FIX-010: closure retention from enclosing-frame storage (BP-R271)

Fix branch `slice/borrow-final-fix-010`, cut at the FINAL-INT head `6b12fb819` (code-identical to
`3ef4d764c`). Source: review rev-final-s1 r2 N1; ruling BP-R271.

## Defect (soundness, also on main)

A closure passed to a structured callback stored a borrow of the enclosing frame's storage into a
Change capture, and the store escaped the frame:

```
func Apply(func change action(): i32): i32 { return action(); }
func Fill(change l: List[Span[i32]]) { var a: [i32; 2] = [42, 1]; Apply(|| { l.AddReserved(a.AsSpan()); return 0; }); }
```

This was accepted on main `6560eba58` and on `3ef4d764c`: native and oracle builds exited 7 after
a stack Clobber, in both verification modes. The same held for `Id(a.AsSpan())`, `Pk(a.AsSpan()).X`,
a user retaining call `Hold(change l, a.AsSpan())`, a token `e.Set(a.AsSpan())` and a nested
closure. The heap case x8f ran native 42 while the oracle build exited 127. The `let` form, the
direct field store `h.S = a.AsSpan()` and a Look-parameter source were already rejected (SEM351).

## Cause

The body that invokes the closure (the creator) names what the closure stored into each Change
capture (`BorrowRecovery.callbackStores`). It then checks a view of a capture
(`issueCallbackStoredViews`) or a captured value (`rejectInvokedCaptureStores`) as its own store.
Three readings missed the stores:

1. `callbackNamedOrigins` read a retained or borrowed argument with its passing form still on it
   (`MirPass(Take, a.AsSpan())`). `callbackNamed` then named it as the capture `a`'s own value.
   An array value carries no loan, so nothing was checked. A direct store has no passing form,
   which is why `h.S = a.AsSpan()` was caught.
2. A projection of a call result (`MirField(Pk(..), X)`) resolved no call, so it was unnamed in the
   views recovery and never followed.
3. A write through a token derived from the capture (`e.Set(..)`) is joined only by the backing
   recovery (`recoverDerivedWrites`). `callbackStoredCaptures` drops views there, leaving them to
   `callbackStoredViews`, and the views recovery never sees the write.

## Repair (one owner: the creator's reading of a closure's stored values)

- `callbackNamedOrigins` reads an origin without its passing form, so a passed view of a capture
  is that view (`callbackViewOrigins`).
- `callbackNamedOrigins` reads a projection of a borrowing call result through
  `MirFacts.projectionChain`. The lent paths are filtered by
  `BorrowCalls.projectedResultBorrowSources`, the one lent-path filter, now shared with
  `BorrowForwarding.storesBorrowedResult` (BP-R265; its private `lends` is removed).
- `rejectInvokedCaptureStores` checks every value the closure stores into an outliving Change
  capture with the direct-store check `rejectUnretainedStore`. That includes a view of a capture,
  rebuilt over the captured value (`BorrowRecovery.callbackStoredValues`).
  `callbackStoredCaptures` keeps its contract for its loan-forwarding consumers. Both are
  projections of one `callbackStoredOrigins`.

No verifier is weakened and no rule is added: the stored values reach the existing frame-escape
check.

## Pins (corpus, both verification modes)

| Pin | Probe | Expectation |
| --- | --- | --- |
| `fail/borrow-core/bp-r271-closure-container-mutator-escape` | x8c | SEM351 |
| `fail/borrow-core/bp-r271-closure-borrowing-call-arg-escape` | x8d | SEM351 |
| `fail/borrow-core/bp-r271-closure-field-of-call-escape` | x8 | SEM351 |
| `fail/borrow-core/bp-r271-closure-user-retaining-call-escape` | x8i | SEM351 |
| `fail/borrow-core/bp-r271-closure-token-set-escape` | x8j | SEM351 |
| `fail/borrow-core/bp-r271-closure-nested-escape` | x8k | SEM351 |
| `fail/borrow-core/bp-r271-closure-heap-span-escape` | x8f (oracle witness 127 vs native 42) | SEM351 |
| `fail/borrow-core/bp-r271-closure-scratch-span-escape` | scratch-region twin of x8f (new) | SEM351 |
| `run/borrow-core/bp-r271-closure-field-of-caller-span-valid` | x8v | 42 |
| `run/borrow-core/bp-r271-closure-*-param-valid` (6) | the same forms with a caller span | 42 |
| `run/borrow-core/bp-r271-closure-local-*-valid`, `-scratch-local-valid` (4) | frame storage kept in frame-local storage | 42 |

Every run twin also runs 42 in the oracle build. The census row is
`soundness/closure-retention-frame-escape` (`bp-r271-census.py`).

## Evidence (fix `26b60bcd1` plus this record; compiler built from that tree)

- **Base.** A temporary worktree at `6b12fb819`, the unchanged FINAL-INT head:
  - every fail pin is accepted: native and oracle 7, and native 42 vs oracle build 127 for the
    heap and scratch cases;
  - every run twin runs 42, native and oracle.
- **Fix.**
  - Every fail pin gives SEM351, located at the invoking `Apply` call, in Production and
    shadow-assert.
  - Every run twin runs 42, native and oracle.
  - Corpus `DisplayName~bp-r271`: 19/19 in both modes (TRX `c13a083bf88e413fa8eafeb28f108400`,
    `9dbbe27db2204105ba8d8f2db939df21`).
- **Focused.** `Category=BorrowBaselineLedger` plus the corpus `borrow-`, `forwarded-lending`,
  `memory-safety`, `closure`, `callback` and `capture` cases: 4220/4250 in both modes (TRX
  `9797674bc1c841dcbb895f7155b0d017`, `f585cce5f8a042e8b077f1151433576e`).
  - The 30 failures are BorrowBaselineLedger self-twin faults of `6b12fb819`'s census.
  - They are identical on the base worktree (63/93) and are fixed by FINAL-INT's FROZEN-2.
- **BP-R233 reruns.** 207 probes, one at a time, in Production: rev-final-s1 my/my2/my3/my4,
  rsn, rsp7, and rev-closeout-b p/p5/pq.
  - Against rev-final-s1's r2 results (on code-identical `3ef4d764c`) and r1 results (on
    `f25c87075`), only x8 moves (7/7 to SEM351).
  - Two closeout-b differences from the r1 baseline are identical on the base worktree, so they
    are not from this fix: cb-boxopt-storage is now accepted 42/42 with no oracle violation, and
    cb-boxopt-temp is located at 90:9.
  - Oracle violations: 0.
- **Shadow-assert** on the reviewer's x8 set and the scratch pair matches Production.
- **Location change.** The `let` form x8b (already SEM351) is now located at the invoking call
  (13:67) rather than inside the closure (13:102): the creator's check runs first.
