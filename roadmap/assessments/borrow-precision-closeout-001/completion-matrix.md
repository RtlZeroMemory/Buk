# BORROW-PRECISION-CLOSEOUT-001 completion matrix

Tracked status of the PR69 takeover (Claude writer, 7 October 2026). Dispositions:
`open`, `implemented-unverified`, `done` (executed evidence), `invalid-input`,
`obsolete-oracle`, `dependency(...)`, `out-of-scope(...)`. Historical failures stay
recorded. Nothing here is final clearance: no review, `check` or S3 has run.

## Baseline and runs

All runs used this worktree's harness with the process-local heavy-run variables.

| Run | Tree | Selection | Result |
| --- | --- | --- | --- |
| `d555304a` | afbba24a (handoff) | the 137 methods / 291 rows of `d16f4d14` plus the borrow corpus directories | 699/720 |
| `1de37b57` | afbba24a | `Category=Corpus` (whole corpus, not the full suite) | 3745/3887 (142 failures) |
| `c12b371b` (temporary worktree) | checkpoint 556a41dc | `Category=Corpus` | 3628/3781 (153); 133 of the 142 already failed there |
| `fd2087fa` (temporary worktree) | afbba24a with MIR, codegen, LLVM and driver reverted to PR66 | `Category=Corpus` | 3690/3887: 83 HEAD failures are MIR-owned and 59 binder-owned; a wholesale revert is not viable |
| `ae84ab52` | 32cd65ff | corpus and the 291 F# rows | 4092/4181 |
| `87f0caf0` | 998f25e2 | corpus and the 291 F# rows | 4101/4181 (79 corpus, 1 F#) |

The 291-row filter is the exact `FullyQualifiedName=` list of the 137 methods in
`d16f4d14`'s TRX. The original display-name filter is not recoverable, and it
selected no corpus rows.

## Repairs so far

Each repair fixed the listed rows and added no failure in the next corpus run.

| Commit | Owner | Defect | Fixed rows |
| --- | --- | --- | --- |
| f87d8870 | BodyState/BodyBinding loop rule | a continue or break edge escaped the checkpoint's restore exception, so SEM123 was lost | generics/move-then-continue(-nested), move-then-break, payload-storage/*-exit-binding |
| f87d8870 | LlvmPrimitives constant fixed-array projection | took an element address when the element itself is a view (wrong code) | run/match-join/nested-tuple-copy-view-components |
| f87d8870 | BorrowRecovery.originalSourcesCore | read carried loans after the store that replaced their carrier | memory-safety/overwrite-kill-self-derived |
| 17496336, 32cd65ff | MirRelationInference.factsAt | a point read lost in-place facts from retention calls, mutators, defers and Change writes | carried-loan-returned-local-list-*, g2a-wc15-o02 (MIR062), g2c-capture-view-store-field-valid |
| 70f97b22 | BorrowForwarding.forwardStores | checked reach at the store, after the producing call had consumed a Take argument | g10-rr05a/b/c, relation-completion/box-callable-write |
| ea3212b6 | BorrowRecovery.stableOwnerSources, MirStoreRecovery | lost stable storage through retiring moves, and re-sourced only after expansion | g10-selfref-aggregate-move-write, g10-self-view-owner-take-call, g4b-y13, g4b-y6, g10-stable-owner-union |
| 32cd65ff | BodylessReading.stated (Buk.Base) | a backed_by naming part of a Take input did not state its path, so P3c added a whole reading | memory-safety/aggregate-edges-copybound-sibling (MIR062) |
| 998f25e2 | MirLowering argument sequencing | snapshotted a closure literal into a temporary, so callee results borrowed the temporary | callable-result-backing live-look and finite-sources-live (unsafe acceptances), write-token-forward-closure-* duplicates, g2c-flow-closure-return-stored |

## Obsolete oracles, with evidence

| Rows | Disposition | Evidence |
| --- | --- | --- |
| 13 `fail/borrow-fix-g10r2/*` SEM150 cases; memory-safety g10r2-actual-tuple-owner, g10r2-actual-union-owner, g10b-generic-closure-owner, g10r2/source-free-ownedarray | Box payloads that own storage are admitted; the cases moved to `run/` | RuntimeCancellationTests `Box payload storage owners reclaim payload and Box exactly once`: 7 of 8 shapes pass. `box-in-box` fails SEM351 on a temporary Box argument, the open g4b2b4 temporary-argument class |
| fail/borrow-fix-g10r2/nested-view-transfer | SEM150 becomes SEM356 @5:18, as in its default-view sibling | run 87f0caf0 |
| ownership-ice span-of-element-field and mutable-span-of-element-field; borrow-fix-g4b2b4 keep-span-take-argument-valid | FR25 and the fresh projection admit them; moved to run/borrow-precision, with distinct values | run 87f0caf0 |
| g1c2 index-read/write-mustdrop-param; capture-demand-defer-element-read/write | BA13: the negatives now use a runtime index; the positive is run/borrow-precision/constant-index-mustdrop-param | run 87f0caf0 |
| g10b-{box-in-box,add-outer-loop,nested-scratch-add,ownedarray-set,smalllist-add}-outer; g10-rr11b-scratch-list-retained-outer | SEM202 becomes SEM329 at the same point (the scratch region end) | run 87f0caf0 |
| g10-rr11-scratch-escape-take-capture | SEM351 becomes SEM329 @25:9 (binder region rule; historical-reconciliation rr11 admits this earlier rejection) | run 87f0caf0 |
| g10b-capture-store-outer | SEM329 becomes SEM351 @10:58 (a returned capturing closure; PR66 also rejects Capture with SEM351) | probe with the PR66 bukc |

## Remaining corpus failures at 998f25e2 (run 87f0caf0)

All rows are `open`.

| Case | Cluster |
| --- | --- |
| `run/borrow-fix-g10b2b/g10b2b-fill-span-scratch-inner-valid.buk` | false rejection |
| `run/borrow-fix-g1c2/field-change-nested.buk` | false rejection |
| `run/borrow-precision/box-take-assign-field-valid.buk` | false rejection |
| `run/borrow-precision/carrier-change-rearranges-field.buk` | false rejection |
| `run/borrow-precision/g4b2b4-field-store-product-valid.buk` | false rejection |
| `run/borrow-precision/g4b2b4-field-store-token-valid.buk` | false rejection |
| `run/memory-safety-003/api-replace-rebound.buk` | false rejection |
| `run/memory-safety-003/vt02b-match-select-look-field-token.buk` | false rejection |
| `run/memory-safety/argument-literal-loan-disjoint-created.buk` | false rejection |
| `run/memory-safety/capture-demand-closure-compound-element-write.buk` | false rejection |
| `run/memory-safety/g11c/carrier-final-order.buk` | false rejection |
| `run/memory-safety/g11c/carrier-final-propagates-failure.buk` | false rejection |
| `run/memory-safety/g11c/carrier-final-propagates-ok.buk` | false rejection |
| `run/memory-safety/g2c2-capture-look-param-valid.buk` | false rejection |
| `run/memory-safety/g2c2-capture-scope-body-valid.buk` | false rejection |
| `run/memory-safety/g2c2-capture-self-reslice-valid.buk` | false rejection |
| `run/memory-safety/g2c3-capture-helper-store-param-valid.buk` | false rejection |
| `run/memory-safety/g3b3-a10-await-in-statement.buk` | false rejection |
| `run/memory-safety/split-cursor-loop.buk` | false rejection |
| `run/memory-safety/split-cursor-reassign.buk` | false rejection |
| `run/relations/el1-composite-paths.buk` | false rejection |
| `fail/borrow-cleanup/n06-look-holder-assign-var.buk` | location/count diff: expected [SEM207 SEM151] actual [SEM207 @ src/main.buk] |
| `fail/borrow-cleanup/z8-look-holder-is-owner-take-out.buk` | location/count diff: expected [SEM207 SEM151] actual [SEM207 @ src/main.buk] |
| `fail/borrow-cleanup/z9-look-holder-is-owner-return.buk` | location/count diff: expected [SEM207 SEM151] actual [SEM207 @ src/main.buk] |
| `fail/borrow-fix-g10b2b/g10b2b-fill-span-scratch-outer-escapes.buk` | location/count diff: expected [SEM329 @ src/main.buk:12:5] actual [SEM351 @ src/main.buk] |
| `fail/borrow-fix-g2b1/default-result-call-argument.buk` | location/count diff: expected [SEM125 @ src/main.buk:15:57] actual [SEM125 @ src/main.buk] |
| `fail/borrow-fix-g4b2b4/g4b2b4-addreserved-view-temporary-source-dropped.buk` | location/count diff: expected [SEM351] actual [SEM202 @ src/main.buk] |
| `fail/borrow-fix-g7/d06-read-under-exclusive-view.buk` | location/count diff: expected [SEM202 @ src/main.buk:10:13] actual [SEM202 @ src/main.buk] |
| `fail/borrow-precision/carrier-change-rearranges-field-live.buk` | location/count diff: expected [SEM202 @ src/main.buk:15:5] actual [SEM351 @ src/main.buk] |
| `fail/borrow-precision/field-carrier-source-still-live.buk` | location/count diff: expected [SEM202] actual [SEM351 @ src/main.buk] |
| `fail/box-take/argument-keep-write.buk` | location/count diff: expected [SEM354 @ src/main.buk:13:5] actual [SEM202 @ src/main.buk] |
| `fail/callable-result-backing/copy-environment.buk` | location/count diff: expected [SEM354 @ src/main.buk:9:5] actual [SEM354 @ src/main.buk] |
| `fail/callable-result-backing/owned-environment.buk` | location/count diff: expected [SEM354 @ src/main.buk:10:5] actual [SEM351 @ src/main.buk] |
| `fail/memory-safety/argument-carried-view-let-bound-change.buk` | location/count diff: expected [SEM125 @ src/main.buk:13:13] actual [SEM125 @ src/main.buk] |
| `fail/memory-safety/argument-carried-view-match-join-change.buk` | location/count diff: expected [SEM125 @ src/main.buk:14:13] actual [SEM125 @ src/main.buk] |
| `fail/memory-safety/argument-literal-loan-change-and-view.buk` | location/count diff: expected [SEM125 @ src/main.buk:13:17] actual [SEM125 @ src/main.buk] |
| `fail/memory-safety/argument-literal-loan-view-and-change.buk` | location/count diff: expected [SEM125 @ src/main.buk:13:17] actual [SEM125 @ src/main.buk] |
| `fail/memory-safety/await-call-result-loan-write.buk` | location/count diff: expected [SEM202 @ src/main.buk:23:5] actual [SEM202 @ src/main.buk SEM202 @ src/main.buk] |
| `fail/memory-safety/call-access-element-of-field-pass.buk` | location/count diff: expected [SEM202 @ src/main.buk:20:13] actual [SEM202 @ src/main.buk] |
| `fail/memory-safety/call-access-nested-pass-only.buk` | location/count diff: expected [SEM202 @ src/main.buk:17:13] actual [SEM202 @ src/main.buk] |
| `fail/memory-safety/capture-loan-struct-change-capture-read.buk` | location/count diff: expected [SEM202 @ src/main.buk:13:18] actual [SEM202 @ src/main.buk] |
| `fail/memory-safety/for-field-forward-conflict.buk` | location/count diff: expected [SEM202 @ src/main.buk:22:9] actual [SEM202 @ src/main.buk SEM202 @ src/main.buk] |
| `fail/memory-safety/g11-rr06-kept-look-last-alias-write.buk` | location/count diff: expected [SEM202] actual [SEM202 @ src/main.buk SEM202 @ src/main.buk] |
| `fail/memory-safety/g11-rr06-kept-look-nested-call-write.buk` | location/count diff: expected [SEM202 @ src/main.buk:13:5 SEM202 @ src/main.buk:14:17] actual [SEM202 @ src/main.buk SEM202 @ src/main.buk] |
| `fail/memory-safety/g11-rr07-change-argument-last-alias-write-after-sequenced.buk` | location/count diff: expected [SEM125] actual [SEM202 @ src/main.buk SEM202 @ src/main.buk] |
| `fail/memory-safety/g11-rr07-change-argument-last-alias-write.buk` | location/count diff: expected [SEM125] actual [SEM202 @ src/main.buk SEM202 @ src/main.buk] |
| `fail/memory-safety/g11-rr07-lent-look-last-alias-write.buk` | location/count diff: expected [SEM125] actual [SEM202 @ src/main.buk SEM202 @ src/main.buk] |
| `fail/memory-safety/g11c/carrier-final-change-pass.buk` | location/count diff: expected [SEM202 @ src/main.buk:36:12] actual [SEM202 @ src/main.buk] |
| `fail/memory-safety/g11c/carrier-final-copy-view.buk` | location/count diff: expected [SEM202 @ src/main.buk:37:12 SEM202 @ src/main.buk:37:38] actual [SEM202 @ src/main.buk] |
| `fail/memory-safety/g11c/carrier-final-look-place.buk` | location/count diff: expected [SEM202 @ src/main.buk:36:12] actual [SEM202 @ src/main.buk] |
| `fail/memory-safety/g1b-rv-carrier-reassigned-body-capture.buk` | location/count diff: expected [SEM351 @ src/main.buk:27:9] actual [SEM202 @ src/main.buk] |
| `fail/memory-safety/g2c-carrier-overwrite-assigned-kept.buk` | location/count diff: expected [SEM202 @ src/main.buk:19:5 SEM202 @ src/main.buk:20:5 SEM202 @ src/main.buk:20:5 SEM202 @ src/main.buk:21:5 SEM202 @ src/main.buk:21:5] actual [SEM202 @ src/main.buk SEM202 @ src/main.buk] |
| `fail/memory-safety/g2c-carrier-overwrite-captured-kept.buk` | location/count diff: expected [SEM202 @ src/main.buk:19:5 SEM202 @ src/main.buk:20:5 SEM202 @ src/main.buk:20:5 SEM202 @ src/main.buk:21:5 SEM202 @ src/main.buk:21:5] actual [SEM202 @ src/main.buk SEM202 @ src/main.buk] |
| `fail/memory-safety/g2c-carrier-overwrite-copy-kept.buk` | location/count diff: expected [SEM202 @ src/main.buk:18:5 SEM202 @ src/main.buk:19:5 SEM202 @ src/main.buk:19:5 SEM202 @ src/main.buk:20:5 SEM202 @ src/main.buk:20:5] actual [SEM202 @ src/main.buk SEM202 @ src/main.buk] |
| `fail/memory-safety/g2c-carrier-overwrite-payload-kept.buk` | location/count diff: expected [SEM202 @ src/main.buk:18:5 SEM202 @ src/main.buk:19:5 SEM202 @ src/main.buk:19:5 SEM202 @ src/main.buk:20:5 SEM202 @ src/main.buk:20:5] actual [SEM202 @ src/main.buk SEM202 @ src/main.buk] |
| `fail/memory-safety/g2c2-capture-look-param-conflict.buk` | location/count diff: expected [SEM202] actual [SEM351 @ src/main.buk] |
| `fail/memory-safety/g2c3-capture-helper-store-param-conflict.buk` | location/count diff: expected [SEM202 @ src/main.buk:22:5] actual [SEM351 @ src/main.buk] |
| `fail/memory-safety/lent-temporary-move-receiver.buk` | location/count diff: expected [SEM354] actual [SEM202 @ src/main.buk] |
| `fail/memory-safety/owned-array-move-live-mutspan-read.buk` | location/count diff: expected [SEM202 @ src/main.buk:17:5] actual [SEM202 @ src/main.buk SEM202 @ src/main.buk] |
| `fail/memory-safety/relation-infer-counted-var.buk` | location/count diff: expected [SEM202 @ src/main.buk:19:13] actual [SEM202 @ src/main.buk] |
| `fail/memory-safety/shared-pointer-carriers-distinct-borrows.buk` | location/count diff: expected [SEM202 @ src/main.buk:39:5 SEM202 @ src/main.buk:40:5 SEM202 @ src/main.buk:40:33] actual [SEM202 @ src/main.buk SEM202 @ src/main.buk SEM202 @ src/main.buk SEM202 @ src/main.buk] |
| `fail/memory-safety/shared-pointer-carriers-owner-read.buk` | location/count diff: expected [SEM202 @ src/main.buk:39:16] actual [SEM202 @ src/main.buk] |
| `fail/memory-safety/snapshot-read-under-exclusive-loan.buk` | location/count diff: expected [SEM202 @ src/main.buk:13:13] actual [SEM202 @ src/main.buk] |
| `fail/memory-safety/split-source-alias-loop-read.buk` | location/count diff: expected [SEM202 @ src/main.buk:26:33] actual [SEM202 @ src/main.buk] |
| `fail/memory-safety/split-source-defer-read.buk` | location/count diff: expected [SEM202 @ src/main.buk:15:5] actual [SEM202 @ src/main.buk] |
| `fail/memory-safety/split-source-overwrite-overlap.buk` | location/count diff: expected [SEM202 @ src/main.buk:17:5 SEM202 @ src/main.buk:17:5 SEM202 @ src/main.buk:18:5] actual [SEM202 @ src/main.buk SEM202 @ src/main.buk] |
| `fail/memory-safety/split-source-read.buk` | location/count diff: expected [SEM202 @ src/main.buk:24:18] actual [SEM202 @ src/main.buk] |
| `fail/memory-safety/split-source-split-twice.buk` | location/count diff: expected [SEM202 @ src/main.buk:20:5 SEM202 @ src/main.buk:20:5 SEM202 @ src/main.buk:20:10 SEM202 @ src/main.buk:20:10 SEM202 @ src/main.buk:20:14 SEM202 @ src/main.buk:20:14 SEM202 @ src/main.buk:20:20 SEM202 @ src/main.buk:21:12 SEM202 @ src/main.buk:21:12] actual [SEM202 @ src/main.buk SEM202 @ src/main.buk SEM202 @ src/main.buk SEM202 @ src/main.buk SEM202 @ src/main.buk SEM202 @ src/main.buk SEM202 @ src/main.buk SEM202 @ src/main.buk SEM202 @ src/main.buk] |
| `fail/memory-safety/take-copy-place-under-exclusive-loan.buk` | location/count diff: expected [SEM202 @ src/main.buk:13:13] actual [SEM202 @ src/main.buk] |
| `fail/memory-safety/take-inline-view-under-exclusive-loan.buk` | location/count diff: expected [SEM202 @ src/main.buk:13:5] actual [SEM202 @ src/main.buk SEM202 @ src/main.buk] |
| `fail/ownership-ice/span-of-nested-array-element.buk` | location/count diff: expected [SEM124 @ src/main.buk:8:13] actual [SEM354 @ src/main.buk] |
| `fail/relations/access-callable-coercion-exceeds.buk` | location/count diff: expected [SEM359 @ src/main.buk:11:39] actual [SEM359 @ src/main.buk] |
| `fail/relations/access-ceiling-element-pass.buk` | location/count diff: expected [SEM201 @ src/main.buk:12:70] actual [SEM201 @ src/main.buk] |
| `fail/relations/el1-composite-consume-conflict.buk` | location/count diff: expected [SEM202 @ src/main.buk:33:20] actual [SEM202 @ src/main.buk] |
| `fail/relations/g2a-wc15-result-field-after-change-pass.buk` | location/count diff: expected [SEM202 @ src/main.buk:18:5] actual [SEM351 @ src/main.buk] |
| `fail/borrow-fix-g10b2/g10b2-raw-pointer-claim-retain-escapes.buk` | unsafe acceptance (or oracle change) |
| `fail/borrow-fix-g4b2b5/g4b2b5-arg-result-nested-field-change.buk` | unsafe acceptance (or oracle change) |
| `fail/box-take/temporary-receiver.buk` | unsafe acceptance (or oracle change) |
| `fail/memory-safety-003/replace-carrier-new-live.buk` | unsafe acceptance (or oracle change) |

One F# test is also open: `BorrowRelationTests.shared boundary-loan catalogs verify every
function as freshly built catalogs do` (expected `[TypeId 54]`, actual `[TypeId 14; TypeId 54]`).

## Handoff items and umbrella requirements

| Item | Disposition |
| --- | --- |
| Combined PR66 semantic merge (291 rows) | implemented-unverified: 290/291 pass in run 87f0caf0; the catalog row is open |
| Literal versus copied closure classification | implemented-unverified; the closure corpus rows pass in run 87f0caf0 |
| New corpus and older controls | done for closure-write-token-one-capture (7) and exchange-old-payload-backing (42) in run 87f0caf0 |
| Old-payload inference source-free counterpart | open |
| Normalization budget preservation | open (not rerun) |
| Formatting and check at the final snapshot | open |
| Six-group manifest census (74 rows) | open; corpus regressions come first, per the coordinator's ordering |
| EL1 barriers, migration, member recipes, future generic construction | open; the coordinator approved the design (recorded in the rotation handoff) |
| RE6 mutable callable adoption and the SB7 migration | open |
| Callback counters, extraction loop/Panic, hostile Discharged, Upgrade/Weak order, recursive reader charging, index sibling cells | open |
| Final truth and publication | open |
| Umbrella requirements: RELATION-ANY-SOURCE-002, EL1, EDGE-RECLAIM-001, FR07, FR08, FR25, BA13, DIAG-003 | open; FR25 and BA13 have the partial evidence above |

## Defects found on PR66 main

These are outside the regression set.

- The `let k = KeepP(take p); return k.Span;` variant of aggregate-edges-copybound-sibling
  fails MIR032 with the PR66 bukc.
- The same program without `requires T: Copy` fails MIR046 ("owned invoke result requires
  one immediate disposition") with the PR66 bukc.
