# PARTIAL-MOVE-RECLAIM-001: move one storage field out of an owner that has others

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (ownership semantics, cleanup lowering) |
| Depends on | ERA1-INTEGRATION-001 (the RS A21 spelling and the FR1 S3 limitation) |
| Unblocks | `node.Next is .Some(take b)` and `let next = take node.Next;` on a node whose other fields own storage |
| Decisions | the ERA1 final review ruling on FR1 S3 (9 October 2026); [BB2](../../development/decision-log.md#2026-10-13-sprint-1-ownership-proposals-borrow-baseline-001), ratified by ruling BP-R94 (owner delegation of 2026-10-15) |
| Profile | stdlib-core |
| Status | implemented by [BORROW-CLOSEOUT-002](BORROW-CLOSEOUT-002.md) member C6 (decision CLOSEOUT-C6-SPLIT1): binder split, SEM422, HIR aggregate binding retirement for plain structs; evidence `tests/corpus/run/partial-move/`, `tests/corpus/fail/partial-move/`, `run/recursive-storage/is-take-field-storage-sibling`, `PartialMoveNativeTests` (census row `false-rejection/BB2/partial-move-reclaim`) |
| Deferral verdict | NEW (partial moves with remainder reclaim); ERA1 final review ruling on FR1 S3 (9 October 2026) |

> **Final Borrow Checker plan (accepted 13 October 2026):** member OWNERSHIP of [BORROW-PRECISION-001](BORROW-PRECISION-001.md) (Sprint 4). Its owner decision is prepared as a `proposed` row by [BORROW-BASELINE-001](BORROW-BASELINE-001.md) T1.10. If that row is still unratified when Sprint 4 integrates, this member is ejected (OR5); its census rows stay programme-owned and open, and it re-enters as plan §8 states.

## Goal

A taken owner may give up one storage-owning field while its other storage-owning
fields stay with it and are reclaimed when the owner's remainder ends:

```buk
struct Node { Data: List[u8]; Next: Option[Box[Node]]; }
func Tail(take head: Node): i32
{
    if head.Next is .Some(take b)
    {
        let inner = b.IntoInner();
        return i32.Truncate(inner.Data.AsSpan().Count());
    }
    return 0;
}
```

Today a field leaves only with its single-field owner: when every other field of the
owner owns no storage. The pattern above is SEM207 ("explicit pattern take requires an
owned scrutinee") and the field transfer `let next = head.Next;` is SEM124. The
whole-owner pattern `head is Node { Data: take d, Next: .Some(take b) }` moves every
storage field and is the admitted spelling (cells
`fail/recursive-storage/is-take-field-storage-sibling`,
`run/recursive-storage/destructure-node-take-next`).

## Why it is a new mechanism

The binder's field-transfer rule, the HIR ownership facts and the MIR cleanup plan treat
an owner as whole or moved. Admitting the move needs:
- a partially moved state for the owner in the binder's place analysis (which fields
  left, on which paths);
- remainder cleanup: HIR and MIR reclaim exactly the fields that stayed, on every exit,
  including failure and panic edges, once each;
- the same rule for nested projections (`a.B.C`) and for owners reached through a Take
  parameter, a match binding or an `is` binding;
- LLVM cleanup of a remainder (field-wise reclaim instead of the owner's routine).

## Acceptance

- The two RS cells above become one run cell (both spellings, 42) with native reclaim
  counters showing every storage field freed exactly once on the success, the
  no-match, a failure and a panic path.
- Fail cells: a use of the moved field, a use of the whole owner after the move, a
  second move of the same field.
- The `lang.recursive-storage` limitation row for the field spelling is removed; RS
  A21 and `language/ownership.md` state the rule.
