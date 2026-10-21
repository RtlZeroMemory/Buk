# BORROW-TOKEN-REFERENT-RETENTION-001: Retention into a held token's referent

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow semantics, `.bki` admission) |
| Depends on | [BORROW-QUALIFY-001](BORROW-QUALIFY-001.md) landed |
| Decisions | FN3 (stage-2 classes A, B and B0 ratified, BP-R114), BP-R92, BP-R167 (design), BP-R221 (carried) |
| Status | queued (follow-up stub; residual of BORROW-PRECISION-001 JOINS class D and CLOSEOUT-C, verdict NEW) |

## Goal

A callee that stores a value through a write token held inside a Take or Look input
(`vh.V.Set(take Holder { L: take l })`) is rejected (SEM351), because no caller-side retention
reaches the token's referent. Nested-token shapes (z1, z2, z4: a token whose referent holds
tokens) stay fail-closed under BP-R92.

## Rule (the JOINS class D design)

A retention target `BackedBy(t, sources)` with `t.Root <> ResultRoot` may be a path `t` of an
input whose type at `t` is a write token: the token's referent retains `sources`.
`BoundarySignature.isRetentionTarget` admits it and `validateSignature` checks the token type. The
producer (`MirRelationInference.inferRetentions`) records a store reached through a token at an
input path, `BorrowExports` authenticates it, and `BorrowCalls` applies it at the caller to the
places the argument's token borrows (its loan origins). A token whose origins the caller does not
know propagates the retention to that input, or is SEM351. Nested tokens need retention into a
referent of a referent, decided after the single-level rule
([JOINS design](../assessments/borrow-precision-001/members/joins-d-b0.md)).

## Verdict

NEW mechanism: a retention target at a token path is a new admitted boundary fact (it widens what
a `.bki` admits), so it is not a repair inside today's contract (BP-R221).

## Rows

- `residual/token-inside-aggregate-callee-store` (residual, NEW): the 14 `-outer` valid forms of
  `tests/borrow-matrix/g10b/scratch-claim-container-token-aggregate-*`;
- the nested-token forms z1, z2 and z4 (CLOSEOUT-C).

## Pinned unsafe twins (must stay rejected)

The twelve C33 scratch pins j1, j2, x11, x8, n1, n3, n4, n5, z1, z2, z4 and z6, the rebinding
probes r1 and r2, and one source-free pair (a valid form and a twin) in both library modes.
