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
| S1 | `soundness/nested-token-store-lands-at-outer-referent` (NEW, owner C78) | accepted wrong code on base and main: a store through `mv.B` (a token held in the referent of a local token) landed only at `mv`'s referent; fixed (rejection-only) by `BorrowIssue.heldTokenPlace`, `viewedStepsOf.referentSteps` and `nestedLanding` (an unresolved landing rejects at the store) | `fail/memory-safety/nested-token-store-{set,replace,helper,direct-box,generic,two-level,let-copy-set,let-copy-helper,body-plain}.buk` (SEM329; witness: accepted on `83af5feab` and main `3cf422e1c`, oracle build exit 0xDDDDDDDE) and `nested-token-store-frame-view.buk` (SEM202; witness: accepted, native exit 7) | the ten fail pins are the unsafe shapes; valid twins `run/memory-safety/nested-token-store-*-valid.buk` (42 native + oracle; landed with S2); `u-body-rebind` keeps SEM202 | probes `.buk/c78/pall` native + oracle (fix8): every unsafe shape rejected, every valid twin 42; corpus shadow runs 6030/6030 on `942e532d3` and 6040/6040 on `c4f8f3d06` (no valid case newly rejects); the ten fail pins pass under shadow-assert (10/10); BP-R233 `tests/borrow-matrix/closeout-c` 74/74 ok in both library modes (source-path, published-artifact), native + oracle | fixed |
| S2 | `internal-error/nested-token-store-codegenready-divergence` (NEW, owner C78, CO-R99) | pre-existing on main: a write through a token whose payload holds write tokens, moved out of an Option payload (`let mv = match vs.GetMutChecked(0) {..}`), was accepted at SemanticGeneric and rejected at CodegenReady (SEM202 at the shell drop `MirEvaluate(Transfer shell)` that only CodegenReady has): the shell's loan and the moved payload's loan were each expanded to the span's referent (`BorrowRecovery.expandLoanSources`) under the span's authority but not under each other's. Fixed at the owner: two loans of one authority split by source stay one authority per expanded source. Not a placeWith cause (the dumps show identical store places in both phases) | run pins `run/memory-safety/nested-token-store-codegen-*.buk` and the ten staged valid twins, Production and shadow-assert | `fail/memory-safety/nested-token-store-codegen-{two-element-views,reborrow-while-alias}.buk` (two independent element views of one token-holding element stay SEM202) | see executed results below | fixed |
| C7-D | `residual/joins-class-d-retention-into-token-referent` | pending (P) | | | | open |
| C7-B0 | B0-above | closed before this sprint: JOINS C1 (`InferredBorrowOrigin.accessRelationsOf`), pins `run/borrow-joins/b0-look-above-change*.buk`, `fail/borrow-joins/b0-look-above-change-*.buk` (CO-R63 accepted) | - | - | pins as landed | closed (prior) |
| C7-rr29 | rr29 | closed as a correct rejection by BP-R250 (BA12); pins `template-look-before-change-*` (CO-R63 accepted) | - | - | pins as landed | closed (prior) |
| C7-Look | class D through a Look aggregate holding a token | correct rejection by contract: SEM202 "write authority only through shared access" (authority owner) | - | - | probe `.buk/c78/p0/{u,v}-look-holder.buk` SEM202 | closed (by contract) |
| C8-z1/z2/z4 | (same as C7-D) | pending (P) | | | | open |
| C8-vB2 | CO-R63: C1-3 probe vB2 (Change view struct holding a token, store through an element token of `p.S`) | pending (P) | | | | open |
| U1 | `residual/token-allocator-or-look-claim-retained` | closed by execution in CLOSEOUT-C (q4, q5, r4 run 42 native + oracle); bookkeeping for CO-INT (CO-R63 accepted) | - | existing twins | as recorded in the row | closed (prior) |
| U2 | `residual/token-referent-buffer-backing` | closed by execution in CLOSEOUT-C (r3b 42 native + oracle); bookkeeping (CO-R63 accepted) | - | u1 two-token-swap | as recorded | closed (prior) |
| U3 | `residual/token-inside-aggregate-callee-store` | its remaining fail caseRefs are z1/z2/z4: closes with C8 | | | | open |

## Not this row (S1)

- Loop and closure forms of the nested store are rejected before and after the fix by other rules (SEM202 in loops, SEM299 for the closure capture): probes `.buk/c78/p4/{u,v}-nb-{loop,closure}.buk`.
- The two-level valid shape (`v2s` holding a token to `vws`, store through `m2.V.B`) was rejected by the first WIP (`942e532d3`: a definition at or above the first token on the path named the whole call argument); `viewedStepsOf` now keeps only definitions below the token when the referent walk names places, and every definition when it names none (fail closed). Pinned by `nested-token-store-two-level-valid`.
- Pre-existing on main (`BUK_VERIFY=paranoid`): a store through a token held in a local token's referent (`mv.B.Set(..)`) is accepted at SemanticGeneric and rejected at CodegenReady (SEM202 at the span's `GetMutChecked`), a later-only rejection: the valid twins fail under shadow-assert. Not a wrong-code case (CodegenReady is stricter); it is the first item of P (same store-place mechanism).
