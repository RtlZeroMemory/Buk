# MEMORY-SAFETY-003: view writes and the fail-closed borrow edge shapes

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (place semantics, MIR lowering, borrow solver, relation inference) |
| Depends on | MEMORY-SAFETY-002 (landed); REVIEW-TIERS-001 in the owner delivery order |
| Unblocks | writes through `MutView` and `MutableSpan` elements; `Std.IO.Buffered` span compaction; BYTES-001 |
| Decisions | MS1 (umbrella, drop rule and round cap), MS3, BM1, SX1, W4, OD2, OD2a (B) with OD2b, MS-VW1, SE1, P1, DG1, OG1 |
| Profile | stdlib-core |
| Status | landed (code on origin/main via PR66; it has no authentic S3 receipt of its own, which BORROW-BASELINE-001 T1.9 records against the later receipts whose trees contained it) |

Current reconciliation: [7 October 2026 member manifest](../assessments/memory-safety-003/manifest.md). Historical tables below retain their dated results; the manifest records the executed candidate outcomes and exact scope.

## Goal

Buk gains safe element writes through views, and the borrow edge shapes that
still stop with an internal compiler error build or get a located user
diagnostic.

## Why now

MEMORY-SAFETY-001 dropped item 10 (VIEW-WRITE-001) after its second review
round and forwarded its fail-closed findings (MS3). The owner's trim of
MEMORY-SAFETY-002 on 26 September 2026 kept only the wrong-code and P1 members
there and moved the rest here. That borrow program and its PR60 qualification have landed. The current
owner delivery order places this remainder after RR45 closeout, inference,
thunk linkage and review-tier implementation.

This is the existing fourth originally planned task. Begin by reconciling each
old member/finding with PR48–60 and qualification's dated evidence; remove
landed work and overlap before assigning implementation. The later precision
groups in the [roadmap](../roadmap.md#remaining-borrow-precision-queue) keep only
survivors outside this umbrella. No fresh broad borrow audit is implied.

## Members, in order

Each member keeps its own spec as the detailed owner of its problem and
acceptance, and lands only as part of this umbrella.

| Order | Member | Class |
| --- | --- | --- |
| 0 | (moved out) [SPLIT-SOURCE-WRITE-001](SPLIT-SOURCE-WRITE-001.md) | P1 wrong code: a live `SplitAtMut` half does not keep its source borrowed. Under decision BM1 the P1 fixes do not wait for the borrow-checker program, so it lands standalone with [TAKE-VIEW-RETURN-LOAN-001](TAKE-VIEW-RETURN-LOAN-001.md) ahead of this umbrella (WAVE3-CLOSE-001) |
| 1 | [VIEW-WRITE-001](VIEW-WRITE-001.md) | feature: `MutView` `Get`/`Set`/`Replace` and span index writes, with its round-2 findings (loans r2 F1b is closed by MEMORY-SAFETY-002's access-summary repair; ownership r2 N1–N5), the unobserved write-through in the source-free subviews test, and the missing negative corpus cells for `slot.Set` and `span[i] += 1` |
| 2 | [VIEW-TOKEN-EDGE-001](VIEW-TOKEN-EDGE-001.md) | internal errors on view and write-token edges, plus MEMORY-SAFETY-001's forwarded HIR053, MIR061 and MIR032 shapes |
| 3 | [RELATION-INFER-REASSIGN-001](RELATION-INFER-REASSIGN-001.md) | MIR062 on views narrowed or reassigned in place, plus the returned closure-mutated carrier |

The P3 remainders that MEMORY-SAFETY-001 forwarded (name pins in the
loop-loan-kill fail cases, a third-loan cell in the same-authority solver test,
the four borrow-source predicates and the inline SEM355 block, the SEQUENCED
wording cases) go to the member whose owner they touch, or to DIAG-003. So do
MEMORY-SAFETY-002's round-1 remainders: expressing MEMORY-SAFETY-001's
cyclic-redeclaration loan kill through `MirStorageDead`, a lowering-owned fact
for a scoped local's initializing store instead of instruction adjacency, scope
ends for the bindings of negated, `or`, guard and value-expression `is` tests,
source ranges for pattern bindings so their SEM202 names them, and binding a
Look payload of a non-Copy pattern as a place alias instead of a copy (or
confirming the copy semantics in `language/control-patterns.md`).

## Drop rule

MS1 and W4 apply per member: at most two review rounds; a member that is not
clear after round two stays queued as its own spec at the head of lane C.

## Acceptance

Each member's acceptance, as its spec states it.

## After the borrow story (BORROW-CLOSEOUT-001)

Re-checked on `3ebacc43` (story 1 and S1a landed) and again on `f6db3b2d` (story 2 through S4; no member verdict changed apart from VIEW-TOKEN-EDGE-001's hostile-HIR item, fixed by S3); probes in `roadmap/assessments/borrow-backlog-2026-09-probes/`, items in the [borrow backlog](../assessments/borrow-backlog-2026-09.md).

| Member | Verdict | What remains |
| --- | --- | --- |
| VIEW-WRITE-001 | open | the whole feature: `Set`, `Get`, `Replace`, span element writes and `Span` reads (backlog FR-17, DOC-10). The OD2b token lending it relies on landed with CALL-ACCESS-002 (M6) and WRITE-TOKEN-FORWARD-001 (M8); BORROW-OWNERS-003 (S3) made the downgrade a MIR place fact (TokenReach) |
| VIEW-TOKEN-EDGE-001 | partly fixed | rows 1 to 4 and 6, the MIR062 forwarding shape and the `let` use-after-move (see the table at the end of its spec) |
| RELATION-INFER-REASSIGN-001 | partly fixed | in-place narrowing, two-parameter selection, `var` reassignment and `Direct` still stop with MIR062; the loop form is a false SEM351 |

The P3 remainders from MEMORY-SAFETY-001 and MEMORY-SAFETY-002 listed above
were not re-checked item by item; the diagnostic ones are in DIAG-003 and the
backlog (DQ-01, DQ-02).
