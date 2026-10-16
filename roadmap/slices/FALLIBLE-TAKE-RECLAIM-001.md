# FALLIBLE-TAKE-RECLAIM-001: a fallible Take owner discarded before its failure points

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (published ownership contract, projection schema) |
| Depends on | ERA1-INTEGRATION-001 (the `_ =` owner move, FR1 C1) |
| Unblocks | `_ = owner` as the disposition of a concrete fallible Take owner |
| Decisions | K58 (`_ =` reclaims), the ERA1 final review ruling on FR1 C2 (9 October 2026); [BB1](../../development/decision-log.md#2026-10-13-sprint-1-ownership-proposals-borrow-baseline-001), ratified by ruling BP-R94 (owner delegation of 2026-10-15) |
| Profile | stdlib-core |
| Status | implemented on the BORROW-PRECISION-001 OWNERSHIP member branch (Sprint 4); lands with the sprint |
| Deferral verdict | NEW (published disposition vocabulary); ERA1 final review ruling on FR1 C2 (9 October 2026) |

> **Final Borrow Checker plan (accepted 13 October 2026):** member OWNERSHIP of [BORROW-PRECISION-001](BORROW-PRECISION-001.md) (Sprint 4). Its owner decision is prepared as a `proposed` row by [BORROW-BASELINE-001](BORROW-BASELINE-001.md) T1.10. If that row is still unratified when Sprint 4 integrates, this member is ejected (OR5); its census rows stay programme-owned and open, and it re-enters as plan §8 states.

## Goal

A fallible function may dispose of a Take owner whose type is a storage owner by
discarding it with `_ = name;` before its first later failure point:

```buk
func Save(v: i32, take items: List[i32]): i32 fails Problem
{
    _ = items;
    return try Store(v);
}
```

The discard reclaims the owner where its statement ends (ownership.md, the discard
rule), so on every later failure edge the owner is already gone: it is "Committed
before any later failure point" in the sense of the fallible Take law. Today the
function is SEM174, because the published disposition vocabulary has no entry for a
reclaim by the compiler.

## Why

`TakeFailureDisposition` is `Returned | Transferred | Discharged | EnvironmentDischarged
| Committed | Invoked`. Discharged and Committed name a cleanup or consuming function
that HIR re-derives and checks; a List, Box or storage struct has none. Transferred
means the owner survives, which is false here and would mislead the generative-carrier
check (SEM309). The ERA1 integration fixed the discard itself (FR1 C1: the owner moves
into the discard's hidden local and retires) and the generic form with a `fail e`
branch (FR1 C2), and pinned this concrete form at SEM174.

## Mechanism

1. `TakeFailureDisposition` gains `Reclaimed of TypeId`: the owner is a storage owner
   whose explicit `_ =` discard (a statement-end reclaim) completes before the first
   later failure point on that path.
2. Binder (`FunctionSummaries.analyzeParameter`): the discard's hidden-local
   declaration of a retiring whole-parameter transfer records `Reclaimed parameter.Type`.
   Only the discard counts: a move into a named local (`let x = p;`) keeps the owner
   alive at the later failure point and stays SEM174 (ruling FR1 C2, item 1).
3. HIR mirror (`HirCallContracts`): the same derivation and the validity check
   (`Reclaimed typeId` names the parameter's own type, a storage owner without a
   MustDrop root).
4. Imports and capsules: substitution of `Reclaimed` in imported templates, the `.bki`
   codec and the projection cohort.
5. The generative-carrier predicate counts `Reclaimed` as destroyed, like Discharged
   and Committed.
6. A decision row, proposed and flagged for the owner.

## Cases

| Case | Today | Acceptance |
| --- | --- | --- |
| fail/control/discard-take-parameter-before-failure | SEM174 @12:16 | moves to run/, exit 42 |
| fail/control/fallible-take-let-move-unreclaimed | SEM149, SEM174 x2 | unchanged (intended) |
| fail/control/discard-take-parameter-mixed-paths (the generic `fail e` + `_ = e` forms and the concrete `Eat(take l)` + `_ = l` form) | SEM174 x3 (ERA1 FR2 R2-4: an incomplete disposition rejects; FR1 C2 had admitted the generic form) | moves to run/ with a per-path `Reclaimed` beside `Returned`/`Committed`, exit 42 |
| run/control/take-parameter-committed-all-paths | 42 | unchanged |

### Join completeness (follow-up from the ERA1 final review)

BORROW-BASELINE-001 T1.1 replays or reconstructs row (a) as a suspected
soundness row; the table is historical evidence, not a current replay. Any
confirmed inexact disposition violates the existing every-failure-edge
contract and is repaired at the earliest landing, independently of the new
`Reclaimed` schema decision. Keep rows (b)–(d) and source-free publication as
regressions while repairing the single join owner.

`FunctionSummaries.analyzeParameter` joins the paths of a fallible Take owner by a union, so
one path's disposition can mask another's missing one; ERA1 FR2 R2-4 added a narrow
moved-into-local detector. The join must become ONE total rule (the published dispositions
hold on every path that reaches a failure edge, and only there) that handles all of these:

| Shape | Today | Required | Probes |
| --- | --- | --- | --- |
| (a) mixed paths: a move into a local struct or tuple and then `try` on one path, `Eat(take l)` (Committed) on the other (s3 N2) | accepted; Committed(Eat) is published inexactly | SEM174 | `.buk/product-workers/final-s3-r3/p-struct`, `p-tuple` (also `p-let`, `p-letty`, `p-var`, `p-match`, `p-nested`, `p-assign`) |
| (b) plain-local mixed paths: `let held = p;` then `fail` or `try` on one path, `fail p` or `Keep(take p)` on the other (s4 R4-1) | SEM174 | SEM174. The reverted ERA1 FR3 R3-1 attempt (a lost-move mark over the analysis) turned these into the internal error HIR046 | `.buk/product-workers/final-s4-r4/variants/tk2.buk`, `tk6.buk`, `tk7.buk`, `tk8.buk` (single-path `tk3`, `tk5`) |
| (c) an explicit `_ = p` on a path with no failure edge: `if v == 0 { _ = l; return 0; } Eat(take l); return try FA(v);` (s1 O1) | SEM174 (the implicit drop on that path is admitted) | admitted, exit 42 | `.buk/product-workers/final-s1-r3/variants/r4.buk` |
| (d) a commit sequenced before the failure point inside one expression: `return try FA(v + Count(take l));` (s1 F-R4-1, pre-existing) | internal error MIR057 "invalid fallible Take disposition" | a verified disposition or a located diagnostic, never an internal error | `.buk/product-workers/final-s1-r4/variants/r6.buk` (last case) |

Plus a source-free twin: a library exporting `Save` with the published `Reclaimed`
disposition, consumed from source and source-free, and an HIR test that forges a
`Reclaimed` disposition on a parameter the body does not discard (rejected).
