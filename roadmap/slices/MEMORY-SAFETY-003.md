# MEMORY-SAFETY-003: view writes and the fail-closed borrow edge shapes

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (place semantics, MIR lowering, borrow solver, relation inference) |
| Depends on | MEMORY-SAFETY-002 |
| Unblocks | writes through `MutView` and `MutableSpan` elements; `Std.IO.Buffered` span compaction; BYTES-001 |
| Decisions | MS1 (umbrella, drop rule and round cap), MS3, W4, OD2, OD2a (B) with OD2b, MS-VW1, SE1, P1, DG1, OG1 |
| Profile | stdlib-core |
| Status | queued |

## Goal

Buk gains safe element writes through views, and the borrow edge shapes that
still stop with an internal compiler error build or get a located user
diagnostic.

## Why now

MEMORY-SAFETY-001 dropped item 10 (VIEW-WRITE-001) after its second review
round and forwarded its fail-closed findings (MS3). The owner's trim of
MEMORY-SAFETY-002 on 26 September 2026 kept only the wrong-code and P1 members
there and moved the rest here, to land right after it.

## Members, in order

Each member keeps its own spec as the detailed owner of its problem and
acceptance, and lands only as part of this umbrella.

| Order | Member | Class |
| --- | --- | --- |
| 1 | [VIEW-WRITE-001](VIEW-WRITE-001.md) | feature: `MutView` `Get`/`Set`/`Replace` and span index writes, with its round-2 findings (loans r2 F1b is closed by MEMORY-SAFETY-002's access-summary repair; ownership r2 N1–N5), the unobserved write-through in the source-free subviews test, and the missing negative corpus cells for `slot.Set` and `span[i] += 1` |
| 2 | [VIEW-TOKEN-EDGE-001](VIEW-TOKEN-EDGE-001.md) | internal errors on view and write-token edges, plus MEMORY-SAFETY-001's forwarded HIR053, MIR061 and MIR032 shapes |
| 3 | [RELATION-INFER-REASSIGN-001](RELATION-INFER-REASSIGN-001.md) | MIR062 on views narrowed or reassigned in place, plus the returned closure-mutated carrier |

The P3 remainders that MEMORY-SAFETY-001 forwarded (name pins in the
loop-loan-kill fail cases, a third-loan cell in the same-authority solver test,
the four borrow-source predicates and the inline SEM355 block, the SEQUENCED
wording cases) go to the member whose owner they touch, or to DIAG-003.

## Drop rule

MS1 and W4 apply per member: at most two review rounds; a member that is not
clear after round two stays queued as its own spec at the head of lane C.

## Acceptance

Each member's acceptance, as its spec states it.
