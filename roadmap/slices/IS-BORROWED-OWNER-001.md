# IS-BORROWED-OWNER-001: an `is` binding of an owner from a borrowed subject

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C (ownership, pattern semantics) |
| Depends on | none |
| Unblocks | `if held is .Full(values)` over a Look parameter |
| Decisions | DG1 |
| Profile | stdlib-core |
| Status | implemented in BORROW-CLEANUP-001 PR; owner review/merge pending |

## Goal

An `is` pattern that binds a non-Copy payload of a borrowed (Look) subject gets
the same rule a `match` gets (SEM207 "partial non-Copy aggregate decomposition
has no residual owner", or a view binding), never the internal
`MIR032 borrowed non-Copy parameter cannot transfer ownership`.

## Why now

Found while writing the BOX-PAYLOAD-BINDING-001 tests in the MATCH-LITERAL-JOIN-001
bundle:

```buk
union Holder { Full(List[u32]), Empty }
func Returned(held: Holder): i32 { if held is .Full(values) { return Size(values); } return 0; }
```

The same shape with `match held { .Full(values) => …, .Empty => … }` reports
SEM207; the `is` form reaches MIR032.

## Scope

- A borrowed-subject owner check at the binder's `is` owner (or a view binding of
  the payload). The match's complete/partial decomposition rule does not carry
  over: an `is` tests one case, and over an owned `take` subject it legitimately
  moves a payload out (`if held is .Full(take values)` builds), so the two need
  one borrowed-subject rule, not the match's partial-decomposition SEM207.

## Acceptance

- The repro is one located diagnostic (or builds with a view binding), and the
  `take` parameter form keeps building.

## After the borrow story (BORROW-CLOSEOUT-001)

Still open on `3ebacc43` and on `f6db3b2d` (after story 2): the repro is MIR032 (probe ib01; backlog IE-14). See the [borrow backlog](../assessments/borrow-backlog-2026-09.md).

## BORROW-CLEANUP-001 PR evidence

The settled borrowed-pattern rule permits observing the borrowed List or
OwnedArray descriptor while its holder remains the final backing owner.
Transferring that descriptor is SEM207. The historical ib01 expectation is now
explicitly exit 42, verified against the built candidate; generic nested
return/failure fixtures additionally read real data and count exactly one
holder release. Malformed borrowed transfers remain MIR032 and mixed owning
stores into a borrowed alias are rejected by admission. See the
[implementation and evidence](../assessments/borrow-cleanup-001/README.md).
The related c03/u02/u03 alias joins remain excluded for BORROW-ALIASES-001.
