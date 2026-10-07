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
| `fb6b7521` | 35802c3d (generation 2) | corpus and the 291 F# rows | 4129/4188 (59 corpus, 0 F#) |
| `e4cc8f48` | 379fbef0 | corpus and the 291 F# rows | 4152/4188 (36) |
| `2eecb8b8`, `6cf9642e`, `df85afa2`, `ec7cf79c` | uncommitted hypotheses (see "Failed hypotheses") | corpus and the 291 F# rows | 4008/4188, 4131/4188, 4141/4188, 4161/4190 |
| `0f310742` | 9f675487 | corpus and the 291 F# rows | 4172/4190 (18 corpus, 0 F#) |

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

Generation 2 repairs (each with its regressions; all evidenced in run `0f310742`):

| Commit | Owner | Defect | Fixed rows |
| --- | --- | --- | --- |
| 35802c3d | BorrowArguments.createdFacts | a component the lowering sequenced into its own temporary (`MkO(change b).In`) lost the call's created borrows: unsafe acceptance | g4b2b5-arg-result-nested-field-change |
| 35802c3d | BorrowIssue.viewedAliases (payload writes) | a Replace/Set payload went only to the view's root origin, and the checkpoint's point-sensitive StoreAt no longer forwarded it to the aliases: unsafe acceptance | replace-carrier-new-live; new borrow-precision replace-alias-named-payload-live, set-alias-payload-live, replace-alias-payload-dead-valid |
| 35802c3d | MirRelationInference.placeLoan | a view of a Change parameter's place lost its place loan after a store replaced the content: unsafe acceptance (new probe) and a false SEM351 | g10b2b-fill-span-scratch-inner-valid, -outer-escapes (SEM329 @12:5); new overwritten-param-view-reassigned, overwritten-param-mutable-view-read, overwritten-param-view-valid |
| 35802c3d | BorrowRecovery.recoverValues | the allocation backing read a Take argument after the producing terminator moved it: unsafe acceptance | g10b2-raw-pointer-claim-retain-escapes; new g10b2-shared-scratch-owner-escapes, g10b2-claim-retain-scratch-payload-escapes |
| 35802c3d | BorrowIssue.issuePartitionAliases | the guard test had its `carries` arguments reversed (checkpoint) | split-cursor-reassign, split-cursor-loop |
| 35802c3d | BorrowAccesses.indexedConsumer | the two-phase indexed reservation ignored a BA13 inline index | g11c carrier-final-order, -propagates-ok, -propagates-failure |
| 35802c3d | MirLowering `computed` | a compiler-known view of a place was snapshotted as a computed argument (a duplicate SEM202) | take-inline-view-under-exclusive-loan, owned-array-move-live-mutspan-read |
| 35802c3d | BorrowRelationTests | the shared catalog states StringView as a relation type (MirRelationCatalog) | `shared boundary-loan catalogs ...` |
| 379fbef0 | BorrowRecovery (producers-only arm) | a shared span partition was named as a caller view, not as its operand's origin | g2c2-capture-look-param/scope-body/self-reslice-valid, g2c3-capture-helper-store-param-valid, g2c2/g2c3 *-conflict |
| 9f675487 | BorrowAccesses.addEntryAccesses | a BA13 inline element read, or a span formed only for its Count, formed an exclusive view | capture-demand-closure-compound-element-write, argument-literal-loan-disjoint-created |
| 9f675487 | MirLowering.materializeTemporary | the checkpoint stored every produced owned temporary; PR66's cleanup condition is restored, and a fresh token projection still stores its product | (precision; no row lost) |

Failed hypotheses, reverted:
- removing the local field-store rule in BorrowForwarding: 3 unsafe acceptances (run `6cf9642e`);
- disabling the `computed` final-argument sequencing: 19 g11c and box-take regressions (run `df85afa2`);
- carried loans of nested passes in transient argument facts: 12 regressions, including scalar-nested-argument;
- locating every ConflictingLoans at the issuing instruction: 29 oracles changed. The conflict dedup key collapsed distinct conflicts; these were not only BA13 columns moving back.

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
| fail/box-take/temporary-receiver (SEM207) | deleted. IntoInner on a temporary Box is owned. The run twin run/borrow-precision/box-take-temporary-receiver (42) and RuntimeCancellationTests `temporary-receiver` count exactly one Box reclaim | run 0f310742 |
| borrow-cleanup z8, z9, n06 (SEM151) | the SEM151 was a cascade of the SEM207 transfer of a borrowed pattern binding, and SEM207 remains. Owned and Look holders without a transfer are accepted on PR66 and HEAD alike | run 0f310742 |
| 17 BA13 column rows: g2b1 default-result-call-argument, g7 d06, argument-carried-view-let-bound/match-join, argument-literal-loan x2, call-access-element-of-field-pass, call-access-nested-pass-only, capture-loan-struct-change-capture-read, g11c carrier-final-change-pass, relation-infer-counted-var, shared-pointer-carriers-owner-read, snapshot-read-under-exclusive-loan, split-source-read, split-source-alias-loop-read, el1-composite-consume-conflict, access-ceiling-element-pass | same ID, line and count. The column moves to the evaluating statement because BA13 (rr28) lowers the panic-free call or index inline (coordinator ruling B). DIAG-INLINE-ORIGIN-001 restores the columns | run 0f310742 |
| g2c-carrier-overwrite-{assigned,captured,copy,payload}-kept, split-source-overwrite-overlap, split-source-defer-read | PR66's extra reports were false conflicts through copies taken before the overwrite; point-sensitive reaching stores remove them. The controls g2c-carrier-overwrite-assigned-kept-read-control and split-source-overwrite-overlap-cur-reused keep the real conflicts | run 0f310742 |
| g11-rr07 change-argument-last-alias-write(-after-sequenced), lent-look-last-alias-write; g11-rr06 kept-look x2; split-source-split-twice (21:12 to 21:21) | the final computed Copy argument now has its own point, which g11c and scalar-nested-argument need. The alias write therefore meets the Change reservation, exactly as PR66 reports rr07a (2 SEM202), and the use is reported at the inner call | run 0f310742 |
| take-copy-place-under-exclusive-loan (13:13 to 13:17), access-callable-coercion-exceeds (11:39 to 11:55) | the argument has its own point, so the diagnostic names the argument | run 0f310742 |

## Remaining corpus failures at 9f675487 (run 0f310742)

The 79 rows of run 87f0caf0 are dispositioned above, and 18 remain. All are sound: rejected
programs, or false rejections.

| Case | Disposition |
| --- | --- |
| run/borrow-precision g4b2b4-field-store-product-valid, -token-valid, carrier-change-rearranges-field, box-take-assign-field-valid | open (group 4). PR66's local field-store rule (BorrowForwarding.rejectEscapingStores) rejects them. Dropping the rule accepts box-take/assign-field-write and the g4b2b3/g4b2b4 holder-live negatives, so the borrow solve must first carry loans through local field stores |
| fail/borrow-precision field-carrier-source-still-live, carrier-change-rearranges-field-live | open: SEM202 expected; the same field-store rule gives SEM351 |
| run/memory-safety-003/api-replace-rebound | open: the computed final argument of Replace is now sequenced after the receiver's reservation |
| run/memory-safety/g3b3-a10-await-in-statement | open: SEM349 across an await |
| fail/memory-safety for-field-forward-conflict, await-call-result-loan-write, shared-pointer-carriers-distinct-borrows | open: one extra duplicate each. A loan that a BA13 inline instruction issues is located at the next instruction's origin |
| fail g1b-rv-carrier-reassigned-body-capture (SEM351 to SEM202 @27:9), ownership-ice span-of-nested-array-element (SEM124 to SEM354 @8:13) | open: ID change at the same point; decide a relabel under ruling 4 |
| fail callable-result-backing owned-environment, copy-environment; box-take argument-keep-write; g4b2b4-addreserved-view-temporary-source-dropped; relations g2a-wc15-result-field-after-change-pass | open: ID or point change |

## Handoff items and umbrella requirements

| Item | Disposition |
| --- | --- |
| Combined PR66 semantic merge (291 rows) | implemented-unverified: 291/291 pass in run 0f310742 |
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
