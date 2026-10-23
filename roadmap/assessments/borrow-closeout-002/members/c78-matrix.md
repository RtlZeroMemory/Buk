# C7+C8 completion matrix (BORROW-CLOSEOUT-002-C78-001)

Writer C78-1. Branch `slice/borrow-closeout-002-c78-001`, MERGE-BASE integration `f275c0b8d` (commit `83af5feab`).
Census rows are reported here; CO-INT applies census changes by script (CO-R4..CO-R8).

## Invariants (BP-R236)

- **S (soundness, CO-R66).** A store through a write token reached by a path lands at that token's referent,
  following every token step to its referent (a referent of a referent); a step whose referent this body cannot
  resolve makes the landing unknown, and the store is rejected (fail closed).
- **P (precision, C7/C8).** A store through a chain of write tokens reachable from an input retains the stored
  value's dependencies into the referent of the innermost token, at that referent's own place, resolved by the
  caller through the same landing walk (S); a referent whose type is open or erased stays fail-closed.

## Rows

| Item | Census row | Disposition | Regression (failed before) | Unsafe twins | Executed result | State |
| --- | --- | --- | --- | --- | --- | --- |
| S1 | `soundness/nested-token-store-lands-at-outer-referent` (NEW, owner C78) | accepted wrong code on base and main: a store through `mv.B` (a token held in the referent of a local token) landed at `mv`'s referent; fixed by `BorrowIssue.nestedLanding` | pending | pending | pending | in progress |
| C7-D | `residual/joins-class-d-retention-into-token-referent` | pending (P) | | | | open |
| C7-B0 | B0-above | closed before this sprint: JOINS C1 (`InferredBorrowOrigin.accessRelationsOf`), pins `run/borrow-joins/b0-look-above-change*.buk`, `fail/borrow-joins/b0-look-above-change-*.buk` (CO-R63 accepted) | - | - | pins as landed | closed (prior) |
| C7-rr29 | rr29 | closed as a correct rejection by BP-R250 (BA12); pins `template-look-before-change-*` (CO-R63 accepted) | - | - | pins as landed | closed (prior) |
| C7-Look | class D through a Look aggregate holding a token | correct rejection by contract: SEM202 "write authority only through shared access" (authority owner) | - | - | probe `.buk/c78/p0/{u,v}-look-holder.buk` SEM202 | closed (by contract) |
| C8-z1/z2/z4 | (same as C7-D) | pending (P) | | | | open |
| C8-vB2 | CO-R63: C1-3 probe vB2 (Change view struct holding a token, store through an element token of `p.S`) | pending (P) | | | | open |
| U1 | `residual/token-allocator-or-look-claim-retained` | closed by execution in CLOSEOUT-C (q4, q5, r4 run 42 native + oracle); bookkeeping for CO-INT (CO-R63 accepted) | - | existing twins | as recorded in the row | closed (prior) |
| U2 | `residual/token-referent-buffer-backing` | closed by execution in CLOSEOUT-C (r3b 42 native + oracle); bookkeeping (CO-R63 accepted) | - | u1 two-token-swap | as recorded | closed (prior) |
| U3 | `residual/token-inside-aggregate-callee-store` | its remaining fail caseRefs are z1/z2/z4: closes with C8 | | | | open |
