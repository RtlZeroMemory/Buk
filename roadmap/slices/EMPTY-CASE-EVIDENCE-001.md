# EMPTY-CASE-EVIDENCE-001: flow-sensitive empty-case evidence

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (ownership semantics, two verifier twins) |
| Depends on | ERA1-INTEGRATION-001 (FR1 C10 evidence facts, FR2 R2-5 eligibility fact, FR2 R2-10 limitation cells) |
| Unblocks | guarded union field updates written as a match guard, after a loop or block, or in the complement form |
| Decisions | the ERA1 final review round 2 ruling on R2-10 (9 October 2026) |
| Profile | stdlib-core |
| Status | queued |
| Deferral verdict | REPAIR (precision of an existing fact owner), deferred by ruling. **An exception, listed for the owner.** |

> **Final Borrow Checker plan (accepted 13 October 2026):** member OWNERSHIP of [BORROW-PRECISION-001](BORROW-PRECISION-001.md) (Sprint 4). Its owner decision is prepared as a `proposed` row by [BORROW-BASELINE-001](BORROW-BASELINE-001.md) T1.10. If that row is still unratified when Sprint 4 integrates, this member is ejected (OR5) and its census rows become residuals.

## Goal

An update of a union field that replaces an old value on its type alone (the
empty-case update exception, `language/ownership.md` and `compiler/hir.md`) needs
current evidence that the field holds a fieldless case. Today that evidence is
coarser than the program's control flow. Each of these valid updates is a located
SEM203:

```buk
// a match guard
return match k { 1 if self.Item is .None => { self.Item = .Some(take t); 1 }, _ => 0, };

// a loop or a plain block between the test and the update
if self.Item is .None { while i < n { i = i + 1; } self.Item = .Some(take t); }
if self.Item is .None { { let k = 1; } self.Item = .Some(take t); }

// the complement of a two-case union
if self.Item is .Some(x) { return 0; }
self.Item = .Some(take t);
```

The binder and the HIR verifier agree on every one of them, so nothing fails closed
later; on main they were the infrastructure error HIR044. The SEM203 advice states
what is implemented: an `is` test of the field in an enclosing `if`, with no loop,
block or call that can change the field between the test and the update.

## Why it is a repair

The facts exist and have one meaning: a place's known case, added by an `is` test on
its true edge and by an update to a constructed case, removed by a store or move of
the place's root and by every authority-changing effect. Two twins compute them:
`BoundFlow.unprovenEmptyCaseUpdates` (the binder's SEM203) and
`HirOwnershipVerification.verifyEmptyCaseUpdatesWithFacts` (HIR044). What is missing
is precision in both, together:
- a match guard refines its arm on the guard's true edge (today guards are folded as
  effects, never refined);
- a loop or a block that does not store, move or change the place's root keeps the
  facts it does not touch (today a loop body starts with none and a block clears them);
- the false edge of an `is` test of a two-case union, or of a union whose other cases
  are all excluded, proves the remaining case when the true edge diverges (the
  complement form).

The MIR flow verifier (`MirFlowVerification`, MIR057) reads facts from the CFG and
must keep agreeing; no MIR change is expected, and a forged MIR test proves it. The
eligibility of a type for the exception is the R2-5 fact
(`OwnershipObligations.emptyCaseUpdateEligible`, `EmptyCaseUpdateEligible` on HIR and
MIR type definitions) and is out of scope here.

## Acceptance

- The four R2-10 cells become run cells (42) with the same shapes:
  `fail/memory-safety/c10-evidence-limit-{match-guard,intervening-loop,intervening-block,complement}`.
- Fail twins stay SEM203: a loop or block that stores the field or moves its root
  between the test and the update; a guard on another place; a complement over a
  three-case union with one case excluded.
- The binder and HIR twins refine identically: a test that applies one twin's rule to
  the other's IR finds no disagreement over the corpus.
- The SEM203 advice names the new forms, and the EMPTY-CASE-EVIDENCE-001 blocker of
  `lang.algebraic-core` is removed.
