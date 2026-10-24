# ELEMENT-READ-VIEW-PROVENANCE-001: referent provenance through an element read of token storage

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (ownership semantics) |
| Depends on | BORROW-CLOSEOUT-002 member C6 (TakeRetention, CO-R125 referent-root provenance) |
| Unblocks | a retaining call beside a write token read out of a parameter span (or fixed array or list) of views |
| Decisions | CLOSEOUT-C6-RETENTION1 (CO-R64, CO-R125); rev-c6-3 r1 R1-5 (CO-R159), recorded in member C6's matrix as `residual/element-read-view-provenance` |
| Profile | stdlib-core |
| Status | stub: the shape is fail-closed today (SEM174, pinned in `tests/corpus/fail/fallible-take-routes/take-retention-element-read.buk`); the three derivation tables state element reads are not derivations |
| Deferral verdict | NEW (element-token provenance) |

## Goal

A token read from parameter-reached aggregate storage should count as parameter-reached
when the storage it writes is, on every path, storage of a parameter:

```buk
func SaveElem(vs: MutableSpan[MutView[Holder]], v: i32, take l: List[i32]): i32 fails A
{
    let w = match vs.AsSpan().GetChecked(0) { .Some(x) => x, .None => trap, };
    Keep(w, take l); return try FA(v);
}
```

Today this is SEM174 at the `Keep` call: write authority carried by the element token
reaches that token's own referent, not the receiver's storage, so CO-R125 provenance
(stated over the argument's referent root) does not follow an element read.

## Why it is a new mechanism

Provenance would have to be a property of the token *values stored in* a place, not of
the place itself: the reader must show that everything the parameter span's elements may
hold is parameter storage of the current function. That needs:
- a stored-value provenance fact for places (which token referents may be read back), in
  the binder, HIR and MIR retention readers alike;
- the same fact summary-projected for imported functions whose bodies read token elements
  of a parameter (the retention row alone cannot see it);
- re-seat soundness: an element rewritten through any alias between the store that
  established provenance and the read must lose it (the SEM202/SEM351 borrow-layer cases).

## Acceptance

- The program above (and its fixed-array and list spellings) runs 42 on success and
  failure paths, native and under the runtime oracle, with the disposition fact
  `Committed(Keep)`.
- Fail cells stay SEM174: a token reseated from caller-local storage, an element joined
  from a caller-local branch, a token read from a caller-local span.
- `language/ownership.md` and the C6 design note state the element-read rule; the three
  derivation tables agree (`OwnershipAgreementTests`).
