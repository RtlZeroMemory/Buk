# MATCH-BORROWED-MOVE-OUT-001: moving a non-Copy payload out of a Look-matched value is a located error

| Field | Value |
| --- | --- |
| Lane | L2 |
| Owner | lane L2 (pattern binding and moves out of borrowed scrutinees) |
| Minimum review tier | B |
| Depends on | [BORROW-QUALIFY-001](BORROW-QUALIFY-001.md) landed |
| Decisions | rulings BP-R257 (c), BP-R257f (22 October 2026) |
| Profile | stdlib-core |
| Status | absorbed into [BORROW-CLOSEOUT-002](BORROW-CLOSEOUT-002.md) as member C11 (decision CLOSEOUT-NEXT3, 23 October 2026); this file keeps the goal, evidence and done-when |

## Goal

`match x { .Some(v) => v, .None => trap, }` over a Look parameter `x: Option[T]` whose payload is not Copy
(a `@move_only` struct, concretely or as a generic `T`) is rejected by the binder with a located diagnostic
(the matrix header expects SEM207), not by the MIR flow verifier.

## Why

`tests/borrow-matrix/audit/b6/gi02-generic-match-move-out-of-look.buk` and its concrete twin fail in both
verification modes with the internal invariant `MIR032 borrowed non-Copy parameter cannot transfer ownership`
(`MirFlowVerification.retireOwnedLocal`). It reproduces identically on landed main 6560eba58. The binder's
match arm (`BodyBinding`, the borrowed-subject check that gives SEM207 only for an explicit pattern `take`)
and `MirFlowVerification.retireOwnedLocal` are byte-unchanged by the borrow programme (BP-R257f); the
programme's `PatternBinding.fs` change is one message. Fail-closed; no wrong code. Census row
`internal-error/gi02-match-move-out-of-look-MIR032` (unassigned); probes in the matrix file above and
`roadmap/assessments/borrow-final-integration-001/probes/gi02-concrete-match-move-out-of-look.buk`.

## Done when

Both forms report a located binder diagnostic; the matrix case's header holds; a valid twin (`match x {
.Some(v) => v.Value, ... }` reading a Copy field) runs 42 natively and in an oracle build; both verification
modes agree.
