# BORROW-PRECISION-CLOSEOUT-001 completion matrix

Tracked status of the PR69 takeover (Claude writer, 7 October 2026). Dispositions:
`open`, `implemented-unverified`, `done` (executed evidence), `invalid-input`,
`obsolete-oracle`, `dependency(...)`, `out-of-scope(...)`. Historical failures stay
recorded. Nothing here is final clearance: the tier-C reviews and S3 have not run.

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
| `9cab8c95` | EL1 increment 1 (1fcfc1c2) | corpus and the 291 F# rows | 4171/4190: the 18 plus the deliberately moved invariant-position oracle |
| `5e0ad500` | reconciliation, before the oracle update | corpus and the 291 F# rows | 4171/4191: the 18 plus the 2 rows of the pinned pre-EL1 recursive-merge test |
| `6931253c` | 504306e3 | corpus and the 291 F# rows | 4173/4191 (the same 18 sound rows) |
| `0164e9e9` | 9e365b76 (RE6) | corpus and the 291 F# rows | 4180/4198 (the same 18 sound rows) |
| `5d5db690` | the descriptor-copy hypothesis (carrier appended only) | corpus and the 291 F# rows | 4193/4199: accepted overwrite-kill-self-derived and g2a-hidden-change-result-loan unsoundly; replaced |
| `82f65098` | 1f6b1901 (before the new cases) | corpus and the 291 F# rows | 4195/4199: the 3 duplicate rows and api-replace-rebound remain |
| c30 (no id kept) | MIR032 fix applied to every value position | corpus and the 291 F# rows | about 60 g4b2b3/g4b2b4 argument and product rows regressed; narrowed to results |
| `1a428cc4` | the results-only version before the holder-storage condition | corpus and the 291 F# rows | 4201/4205: SEM124 added to g2a-wc15-n02 (a MutableSpan sibling owns no storage), so the condition became "the exit reclaims the holder" |
| `58e2118b` | b1c64ce9 | corpus and the 291 F# rows | 4205/4207: await-call-result-loan-write and shared-pointer-carriers-distinct-borrows (duplicates) |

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
| g10-rr11-scratch-escape-take-capture | historical: SEM351 became SEM329 @25:9 in run 87f0caf0. Corrected in generation 5: historical-reconciliation records rr11 as SEM351 with SEM329 only as raw history, and BORROW-FIX-ROUND-001 makes MIR the one owner, so BodyBinding.scratchBacking stops at a closure literal and the header is SEM351 @25:9 again (ScratchStorageTests take-capture row) | generation-5 full selection |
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
| g4b2b4-field-store-product-valid, -token-valid, carrier-change-rearranges-field, box-take-assign-field-valid (were run/borrow-precision) | gated(FIELD-STORE-LOAN-001). The PR66 bukc and HEAD both give SEM351 at the store, so these are not regressions. PR66's local field-store rule (BorrowForwarding.rejectEscapingStores) rejects them. Dropping it (run 6cf9642e) unsoundly accepts box-take/assign-field-write and g4b2b4-field-store-{product,token}-holder-live. They are re-homed to fail/borrow-precision and pin today's SEM351 (12:180, 11:180, 16:5, 16:5); each header names the follow-up, which flips them back to run/. Coordinator ruling, 8 October |
| fail/borrow-precision field-carrier-source-still-live, carrier-change-rearranges-field-live | gated(FIELD-STORE-LOAN-001): they pin today's SEM351 (13:5, 16:5) with the same note; the follow-up makes them SEM202 at the later conflict |
| run/memory-safety-003/api-replace-rebound | PR66-behaviour reversal (coordinator ruling, 8 October; decision BP-REPLACE-RECEIVER, proposed). PR69's computed-final-argument sequencing puts `Next(change slot, …)` inside the canonical receiver window, which gives SEM202 @19:28 (a header was added). PR66 accepted only because the inline argument retracted the window. `slot.Set(Next(change slot, …))` (api-receiver-rebound), `slot.Replace(Next(…) + 0)` and the call sibling `Put(slot, Next(change slot, …))` are SEM202/SEM125 on PR66 and HEAD alike. Moved to fail/memory-safety-003/api-replace-rebound; the control run/memory-safety-003/api-replace-rebound-sequenced observes old 0, a[0] 0, b[0] 42. compiler/mir.md is corrected, and the MEMORY-SAFETY-003 manifest has a superseding note |
| run/memory-safety/g3b3-a10-await-in-statement | fixed (group 3, nested scalar-call retention), 1f6b1901. MirLowering.snapshotValue left a finished Copy checked result inline in a sequenced statement, so MirAsync.pendingUses followed it back to its operands at a later await and revived a Span snapshot that `Sum` had consumed (SEM349). A sequenced checked result is now a frame value of its own. This also fixes a wrong result that PR66 shares: `Id(41) + 1 + (await Later(..))` returned 0. Regressions: run/memory-safety/await-checked-operand-span-snapshot and await-checked-result-frame-value (the PR66 bukc exits 3 on the latter) |
| fail/memory-safety/for-field-forward-conflict | fixed, b1c64ce9. PR69's `computed` rule gave a constant aggregate literal in final operand position its own sequenced point, and a loan issued there was located at the next instruction (22:33). MirLowering.lowerOperands now treats an aggregate constructor as a computation only when one of its parts runs code |
| fail/memory-safety/await-call-result-loan-write | open: an extra SEM202 @24:26. MirAsync inserts a MirSuspendPoint before the awaited result's initialization, which shifts Primitive-phase indices by one, and BorrowDiagnostics.locate maps Primitive block/index onto template source points as if the layouts matched. The same off-by-one already moves the "borrowed here" note on PR66; BA13's inline index exposes it. Proposed fix: MirAsync returns an index map, and MirAdmission.primitiveWithWork relocates rejections through it |
| fail/memory-safety/shared-pointer-carriers-distinct-borrows | open: an extra SEM202 @40:10 ('second') and the 40:5 carrier named 'Carrier'. The view-carrying `Carrier { … }` take argument is snapshotted, and the first/second conflict is detected again at that copy point |
| MIR032 internal error (`let k = KeepP(take p); return k.Span;`, and the non-generic `return p.Span` with a List sibling); PR66 and HEAD alike | fixed (group 5), b1c64ce9. The binder treated a returned write-token field of an owned holder as a reborrow, and MirLowering's direct-view-return fast path read the holder after its exit StorageReclaim. Under BF-G4A a returned token of a holder whose exit reclaims storage is a move: a whole-owner retirement, or SEM124. Let/var initializers and argument positions keep the reborrow (an earlier version applied it to every value position and regressed 60 g4b2b3/g4b2b4 rows, run 82f65098 → c30). Regressions: fail/memory-safety/write-token-return-partial-owner (SEM124 @9:51), write-token-return-partial-local (SEM124 @10:100). The MIR046 variant no longer reproduces on PR66 (it is MIR032 there too) |
| Nested extraction loop/Panic cells and FromList boundaries | implemented-unverified (2/2, 2/2 and 2/2 focused). RuntimeCancellationTests: `consumed storage extraction in a loop discharges each iteration once` (continue, then a caught typed failure; payload read; 2 cleanups; one free per carrier; referent live), `consumed storage FromList boundaries discharge every element once` (0 and 2), `consumed storage extraction discharges once on a controlled Panic` (RuntimeHost recovers the Panic; 1 cleanup; carrier and referent freed once) |
| fail/memory-safety/g1b-rv-carrier-reassigned-body-capture | obsolete-oracle (ruling 4): SEM351 becomes SEM202 at the same store (28:9 after the header edit). The child's live Look capture of `span` conflicts with the store, which is the more precise owner |
| fail/ownership-ice/span-of-nested-array-element | fixed (group 4, FR25): `a[i].AsSpan()` of a nested array borrows the element's place, as a span of a field of an indexed element does (BodyBinding array-unary place root through an index view read). Moved to run/borrow-precision/fr25-span-of-nested-array-element (42), with the negative fail/borrow-precision/fr25-span-of-nested-array-element-write (SEM202 @12:5) |
| fail/callable-result-backing/copy-environment | obsolete-oracle (ruling 4): SEM354, same line, column 5 to 19. The final computed argument has its own point, so the diagnostic names the argument (as take-copy-place-under-exclusive-loan) |
| fail/callable-result-backing/owned-environment | obsolete-oracle (ruling 4): SEM354 @10:5 becomes SEM351 @10:29, at the closure literal whose take body returns a view of the environment it destroys; this is the more precise owner on the same line |
| fail/borrow-fix-g4b2b4/g4b2b4-addreserved-view-temporary-source-dropped | obsolete-oracle (ruling 4): SEM351 (storing into a local List is no escape) becomes SEM202 @15:5, the move of `a` while `l` holds its view, which is what the case describes. Its valid twin run/borrow-precision/g4b2b4-addreserved-view-temporary-valid passes |
| fail/box-take/argument-keep-write | fixed oracle: the IntoInner Span carries `a`'s loan, so Keep's result borrows `a`; SEM202 at the write (16:5). This is consistent with the valid twin run/borrow-precision/box-take-argument-keep-valid; PR66's SEM354 claimed that a computed argument was outlived |
| fail/relations/g2a-wc15-result-field-after-change-pass | fixed (group 1, propagation), 1f6b1901. GetB's contract target moved from `result` to the more precise `result.X` (MirRelationInference.pointRead), which exposed an older caller defect that PR66 shares: a call result naming a read-only Copy descriptor held by value took a loan of the argument local's storage (`var h = hp; let s = GetBX(h); return s` is SEM351 on PR66 too). BorrowIssue.issueCallResultLoans now copies such a descriptor (Span, string view, view struct of descriptors): it re-issues the loans the source place carries for the new carrier. Regressions: run/borrow-precision/copied-descriptor-call-result (4 shapes; the PR66 bukc gives SEM351). Negatives: copied-descriptor-call-result-source-write (SEM202), copied-descriptor-local-array-escape (SEM351). overwrite-kill-self-derived and g2a-hidden-change-result-loan stay rejected; a first version that only appended the carrier accepted both, so loans are re-issued and a view struct that is itself the borrowed leaf is excluded |

## Generations 4 and 5 (8 October 2026)

Generation 4 commits: 68062770, 065271a5, fc122148, b5f1621e. Generation 5 commits:
37ed6941, the decision-log commit, 5452e1d7 and the rr31 and docs commits after it.
Broad run `99c6ff99` (b5f1621e) selected the corpus, the 291 rows, BorrowMatrixSample,
Category=BorrowMatrix and eight touched classes. It passed 4744 of 4747, and the three
failures are dispositioned below.

| Item | Owner | Disposition | Evidence |
| --- | --- | --- | --- |
| await-call-result-loan-write (duplicate SEM202) | MirAsync.primitive (moved-instruction origins), MirAdmission.primitiveWithWork | done (68062770) | fail/memory-safety/await-result-loan-write-*; run 99c6ff99 |
| shared-pointer-carriers-distinct-borrows (duplicate SEM202) | MirLowering: a whole pass of an aggregate of places stays inline | done (68062770) | run 99c6ff99 |
| g2c capture-view-store-shared-conflict (unsound acceptance) | BorrowRecovery.namedOrigins names the physical view | done (065271a5) | fail/borrow-precision/g2c-capture-view-store-*-conflict and their run twin |
| Scratch storage escaping through return or fail (unsound acceptance) | BorrowIssue.scratchBackingOwners, rejectExitScratchBacking; decision BP-SCRATCH-EXIT | done (065271a5) | fail/borrow-precision/scratch-exit-* (5 cases); rr11-unrelated stays accepted |
| Stable-array re-sourcing lost the descriptor place | BorrowForwarding descriptors, BorrowRecovery SourceExpansion.Descriptors | done (065271a5) | fail/borrow-precision/stable-array-loan-* (2), stringview-live-backing |
| A snapshot of a lending call result passed as a view argument | BorrowCalls.valueBoundaryAt | done (065271a5) | fail/borrow-precision/callable-result-snapshot-* (2); copy-environment returns to the PR66 oracle 9:5 |
| Capture forwarding through callable results (coordinator ruling) | computedResultOrigins, source expansion offers capture loans to shared loans only; decision BP-CAPTURE-INHERIT | done (b5f1621e) | fail/borrow-precision/callable-result-{stored-through-identity,field-through-identity,field-stored-through-identity,field-projected-by-call} with 3 run twins; CapsuleDispatchTests `imported borrowing identities keep closure capture loans source-free` |
| Matrix headers | probes only (no generated output) | done (065271a5) | 30 stale known-failure marks removed (27 false-rejection, 3 wrong-diagnostic; the count 22 was wrong, PR69 review A15); 27 wrong-diagnostic and 24 obsolete wrong-code oracles annotated `// Oracle (BORROW-PRECISION-CLOSEOUT-001)`; df01/h16 accept 42 (BA13) |
| Recursive inference charging | MirAdmission/Pipeline/MirSummaryScheduler work threading; BorrowExports.inferReturning MIR061 | done (065271a5) | SummaryProductionTests `recursive contract inference charges the owner budget and fails closed on exhaustion` |
| Callback counters, hostile Discharged, direct span index cells, index RHS, Weak/Upgrade order and source-free Upgrade | RuntimeCancellation, MustDropUse, MirVerifier, SharedWeak owners | done (fc122148 and earlier) | RuntimeCancellationTests callback theory (4 modes: 11/23/42 plus a preallocated replacement); MustDropUseTests hostile Discharged; MirVerifierTests span index; corpus span-index-compound-rhs-*, weak-upgrade-*; SharedWeakTests (2 facts); all passed in run 99c6ff99 |
| RuntimeCancellationTests `Box payload storage owners ... (shape: "box-in-box")` SEM351 | BorrowForwarding.materializedBorrowedCalls (backedOnlyByParameterAllocators) | done (0ed7e252) | run b7c605fa |
| BorrowRelationNativeTests `boundary return loans import into MIR NLL` | obsolete oracle (decision BP-FIELD-STORE-CALL) | done (37ed6941). The 556a41dc checkpoint carries a field-stored call result's loans. The test now asserts the acceptance plus two conflict twins (a later Edit, a copy of the holder) | corpus field-store-call-result-{valid, source-write, copy-source-write} |
| BorrowRelationNativeTests `source-free write token lends exclusive subviews and keeps shared downgrade` | BorrowIssue.callRetentions (all view aliases), viewedStep (a token from a case payload); decision BP-VIEW-ALIAS-RETENTION | done (37ed6941). Unsound acceptance introduced by 556a41dc, found by bisection (afbba24a already failed; PR66 passed) | corpus mutview-{retention-call-source-write, exchange-call-source-write, retention-call-holder-write, set-holder-source-write}, run mutview-retention-call-valid |
| `slot.Set(b.AsSpan()); b[0] = 0; holders[0][0]` and the call form | the same owner | done (37ed6941). An unsound acceptance that PR66 shares | mutview-set-holder-source-write, mutview-retention-call-holder-write |
| A taken token stored through `alias = slots.AsMutableSpan(); match alias.GetMutChecked(0)` into a Change parameter, after which its source is written (PR66 exit 7) | MirRelationInference.elementRootOf (case payload, GetMutChecked, AsMutableSpan, token copies) | done (37ed6941). An unsound acceptance that PR66 shares | fail view-alias-retention-source-write, element-token-retention-source-write, view-alias-index-retention-source-write; run element-token-retention-valid, view-alias-index-retention-valid; the matrix g4a take-owner row (exit 42) |
| exchange-old-payload-backing; BorrowRelationNativeTests exchange cell (mutateOld = false) | precision regression accepted for soundness (coordinator ruling, 8 October) | dependency(REPLACE-RESULT-BACKING-001) | moved to fail/borrow-precision (SEM202 @16:5); the F# cell asserts SEM202 at the write for both cells |
| K18 p7c: a Change-capture closure whose shared result passes through IdS | BorrowRecovery.originalSourcesCore/reborrowedSources/expandLoanSources (SameAuthorityLoans pairing) | done (37ed6941) | fail change-capture-{result-through-identity, result-through-two, inner-result-through-identity, result-reinvoke-live}; run change-capture-result-through-identity-valid |
| Failed hypothesis (generation 4) | | recorded | Exempting capture guards in the BorrowsSlot filter alone rejected the valid twin at `let v = IdS(r)`, where the inherited loan conflicted with the closure's own guard |
| Failed hypothesis (generation 5) | | recorded | Converting a Replace payload observation's access origins to backing in MirRelationInference.factsAt did not change the inferred ExclusiveBorrow(result, slot); the relation facility belongs to REPLACE-RESULT-BACKING-001 |

### Census (74 rows; approved verdict table)

Census `census-g6-head` with the 1074ae46 bukc: 45 of 74 rows match their canonical
expectation (41 at 37ed6941 in `census-g5-head`, 36 at b5f1621e, 8 on PR66). There is no
regression against PR66. The binder repairs after the generation-5 census (r9, t2, z5, z6,
rr31) all match now. rr11 moved the other way on purpose: its census input names SEM329,
which historical-reconciliation keeps only as raw history; it is rejected with SEM351, the
recorded oracle (obsolete-oracle). The other 28 mismatches are the gated and
obsolete-oracle rows below; each is still rejected. Each row's disposition is in
`manifest.json`.

| Rows | Disposition |
| --- | --- |
| r9, t2 | done (5452e1d7): BodyBinding held-token reborrow in match, MirLowering observes a field subject in place. Corpus held-token-match{,-nested} (exit 7: the write through the reborrowed token reaches `a`); twins held-token-match-source-write (SEM202), held-token-match-take-consumes (SEM207). Fail-before: the PR66 bukc rejects both regressions (SEM207), as did the pre-fix 37ed6941 census |
| z5, z6 | done (5452e1d7): PlaceBinding.mutableReceiver accepts an available BA10 alias root; HIR and MIR verify the receiver in place. Corpus field-alias-storage-set (exit 5: the holder observes the write) and field-alias-list-add (exit 6: the holder observes the added element); twins field-alias-holder-replaced-live and field-alias-list-holder-replaced-live (SEM202). Fail-before: the PR66 bukc rejects both regressions (SEM202, "Set requires a mutable collection", "List.Add requires a mutable list"), as did the pre-fix census |
| rr11 | obsolete-oracle: the census input's SEM329 is raw history; SEM351 @25:9 is the recorded oracle (historical-reconciliation rr11; MIR is the one owner under BORROW-FIX-ROUND-001) |
| i3v2 | done (37ed6941): BorrowForwarding.ownReferent compares the exact destination place. Corpus i3v2-change-param-{field-narrow-in-place, narrow-in-place} plus 5 negatives |
| rr26 | done (37ed6941): BorrowPlaces.affineValueFor folds constant plus constant, with a u64 overflow guard. Corpus affine-constant-local-pair, plus the twin affine-constant-local-same-element (SEM125) |
| f18 | done (37ed6941): DependencyImports supplies Range/RangeInclusive/RangeIter nameless (MN8; decision BP-PRODUCED-RANGE). Corpus f18-* (4 run, 2 fail) |
| rr31 | done: BodyBinding.letInitializerProblem. A write token read out of a View field is a shared downgrade (OD2b); MEMORY-SAFETY-003 records no rr31 disposition. Corpus view-item-token-field-alias (4), and view-item-token-field-alias-write (SEM202) |
| capture-view-store-transitive-{valid,conflict} | stale oracle, respelled with a local view `right` (approved). Re-pointing a Change parameter inside a closure stays fail-closed SEM351 |
| f03, c04 (x2), fr03 (x2), ie40 (x2) | gated (excluded public failure-root algebra; BA8: failures have no relation slot). Pinned at SEM351 |
| rr15b, rr15d (x2 each) | gated (RR15: excluded opaque associated ItemRelation). Pinned at SEM202 |
| rr19a, rr19b, box-take assign-field-valid, g4b2b4 field-store-{product,token}-valid | gated(FIELD-STORE-LOAN-001). Pinned at SEM351; FIELD-STORE-LOAN-001 lists exactly these rows plus its two live-source fail rows |
| g10b2-overwritten-in-block-valid | invalid-input (ruling A3, ERA1 integration): a scratch-backed owner retained into a Change parameter and overwritten inside the scratch block is still dropped through the region's allocator under the G10B2 drop-after-region rule, so its `accept 42` expectation is not a valid program; it keeps its SEM351 rejection. The dated manifest row still says dependency(FIELD-STORE-LOAN-001); this row supersedes it (K34: dated JSON inputs are not rewritten) |
| rr21 | dependency(BORROW-PRECISION-SURVIVORS-001), flow-sensitive token reach. Pinned at SEM202 @12:77 |
| rr23 | obsolete-oracle (BA16, ratified by the owner: a let-move of a write token is a move access). SEM202 |
| md02 (SEM166), fx03 (SEM095, BF-G3), vt04 (SEM031/SEM205; malformed, superseded by corpus borrow-fix-g6b vt04-*), ra02b (SEM019), rr29 (SEM125, BA12), rr30b (SEM117, PR56), fx06/w05/rr12 (SEM351, BF-G12) | obsolete-oracle. Each is rejected, with the diagnostic its later decision names |
| t1/closure-in-both-packages | harness: a package-directory case that census.py cannot build; it is covered by its BorrowMatrix row |

### Generation 5 full affected selection (8 October 2026)

`test -Affected -AllowFullSuite` was authorized once by the coordinator. Two runs:

| Run | Tree | Result |
| --- | --- | --- |
| `5dd0dd70` | 9dc70a37 | 7998/8021. 23 failures; all pass on PR66 (5b05b3e5: 90/90 of the same rows); 19 already failed at b5f1621e |
| `b7c605fa` | 0ed7e252 merged with origin/main 1a694005 (HS3), build -Full, grants | 8026/8029. The 3 failures were fixed in 6831f39f (matrix probe header, gate allowlists), which has NOT been rerun |

Dispositions of the 23 rows of run 5dd0dd70 (all pass in b7c605fa):

| Rows | Disposition |
| --- | --- |
| FfiTests x3 (MIR083 / SEM397) | regression fixed: Provenance resolves sequenced snapshot extents (a computed Copy argument has its own point since PR69) |
| NativeCallableTests source-free environment result (MIR061) | regression fixed: a capture guard inherited by a shared read skips the sibling-weakening check, and only capture loans a shared loan preserves are upstream; corpus callable-environment-shared-result (+ source-write twin) |
| PrimitiveMemoryTests view layouts (SEM019) | regression fixed: the rr31 downgrade tests the declared field type |
| ScratchStorageTests take capture (SEM329) | regression fixed: the binder's scratch backing stops at closure literals; MIR owns SEM351 (rr11 headers restored) |
| corpus api-receiver-rebound, api-replace-rebound (2x SEM202) | regression fixed: alias retention only for token payloads that can hold a borrow; corpus rebound-token-retention-valid, rebound-token-source-read-live |
| ThreadCrossingTests recursive Box (LLVM003) | regression fixed: TypeDefinitions reports recursive storage as a located SEM150; corpus recursive-{box,list,array-box}-storage |
| RuntimeCancellationTests box-in-box (SEM351) | fixed: a call result backed only by this body's allocator parameters needs no exact materialization |
| CheckedArithmetic nominal x2, SemanticFoundationGeneric using x3, SemanticFoundation OwnedArray SEM151 | obsolete-oracle: SEM150 (Box type argument) and SEM151 retired by EDGE-RECLAIM-001 in 556a41dc (decision BP-NESTED-STORAGE); rows removed; positive corpus generic-holder-of-box, nested-let-box-in-loop; native RuntimeCancellation nested-if-let |
| QueryTests source-free Box ownedarray x2 | obsolete-oracle: the fixture accepts 42 since 065271a5 |
| QueryTests MIR materialization capacity | obsolete-oracle: lowering's relation inference charges mir-work since 065271a5, so the request stops at MirGeneric (the explain request too); the sibling test keeps InstantiateMir |
| CompilerPrimitiveInventory minting | fixed: DependencyImports produced-type admission |
| FactProducerGate x3 | fixed: unretained, recoverValue, callbackStores (callbackNamed, callbackNamedOrigins, callbackViewOrigins) and issueCallResultLoans/add split under the ceiling; catch-all allowlists follow renamed/new selection sites; three MirRelationInference functions grown by PR69 are allowlisted with an explicit "grown" reason (split is a code-structure follow-up) |

## Generation 6 (8 October 2026)

| Item | Owner | Disposition | Evidence |
| --- | --- | --- | --- |
| The three b7c605fa failures (g10-rr11 matrix header, FactProducerGate catch-all and size lists) | 6831f39f | done | run `7403b6ec`: 56/56 (BorrowMatrixSampleShard0-3Tests 4/4, FactProducerGateTests 28/28, 24 corpus rows: every g10-rr11*, held-token-*, field-alias-*, view-item-token-*) |
| r9/t2 and z5/z6 regressions observe the effect, with a twin each | corpus (6a039ba4) | done | field-alias-storage-set exit 5 and field-alias-list-add exit 6 (were exit 0, which observed nothing); new twin field-alias-list-holder-replaced-live (SEM202 @15:165); run `7403b6ec`. Fail-before: the PR66 bukc rejects all four regressions |
| QueryTests lost the direct BorrowDiagnostics capacity stop (generation 5 relabelled it to MirGeneric) | QueryTests `MIR materialization capacity interrupts the existing codegen request` | done (1074ae46) | a second program, whose lowering infers no relations, stops at `BorrowDiagnostics:` with mir-work 0, beside the Echo program's MirGeneric stop; run `a42f4c23` |
| MirRelationInference functions PR69 grew over the FactProducerGate ceiling (inferRetentions 98 to 273 lines, inferRetentions/inputsAt, inferFrom/callFacts), allowlisted as "grown" | MirRelationInference | done (1074ae46): a behaviour-preserving split into flowInsensitiveRetentionInputs, mayChangeLocal, retentionChangedAt, retentionConstantIndex and retentionInputsAt over a RetentionReach context, and callBoundaryOrigins out of callFacts; the "grown" entries are deleted, and the catch-all sites follow their new names. The MirBorrowPlace classification is unchanged | run `a42f4c23`: 3374/3374 (FactProducerGateTests 28, SummaryProductionTests 28, BorrowRelationNativeTests 71, the QueryTests row, and 3246 corpus rows matching borrow, relations or memory-safety) |
| Census refresh | manifest.json | done | `census-g6-head` (1074ae46 bukc): 45/74 match; rr11 re-dispositioned (obsolete-oracle, SEM351) |
| Evidence claims for the four new ledger evidence IDs | `evidence-claims.json` | done | F# test names only (corpus names move with the shard index); each passed in b7c605fa and in a0761998 |
| Final full affected selection (`test -Affected -AllowFullSuite`, authorized once; stack-size variables, no DOTNET_PROCESSOR_COUNT) | b123f2c1 | done | run `a0761998`: 8030/8030 passed, 0 failed, in 14 m 53 s: 3977 corpus rows (CorpusTests0-15), BorrowMatrixSampleShard0-3Tests 4/4, the BorrowMatrix tool, engine and snapshot tests, and every evidence-claims test |
| `check` on d5b66c8a failed: "implementation group compile order differs for src/Buk.Mir/MirMaterialization.fs". The 556a41dc checkpoint reordered Buk.Mir.fsproj (MirRelationInference after BorrowRecovery; BorrowPlaces and MirStoreRecovery first) and added MirRelationCatalog.fs without updating the mir group of status/compiler-architecture.json | status/compiler-architecture.json | done (24384c13): the group follows the compile order, classifies MirRelationCatalog and names both new owners in its state lifetime. No F# test reads the ledger (test-affinity), so run a0761998 stands | `check` on the final candidate |

## Handoff items and umbrella requirements

Updated by generation 6 (8 October 2026). The full affected selection `b7c605fa`
(HS3 merged) and the generation-6 runs below are the executed evidence; the eight
umbrella requirements are reconciled in `manifest.json` `requirementDispositions`.

| Item | Disposition |
| --- | --- |
| Combined PR66 semantic merge (291 rows) | done: the 291 rows pass in run 0f310742 and in the full affected selection b7c605fa |
| Literal versus copied closure classification | done: SharedDowngradeTests `copied prior closure and fresh closure keep distinct capture authorities` and the closure controls (scope-body-captures-view-and-change-source, structured-callback-scope-view-and-change-source, two-closures-capture-view-and-change-source, argument-closure-consumed-by-inner-call, closure-copy-capture-snapshot) pass in b7c605fa |
| New corpus and older controls | done: closure-write-token-one-capture (7) passes. exchange-old-payload-backing moved to fail/borrow-precision (SEM202 @16:5) under the 8 October ruling (K22); see the next row |
| Old-payload inference source-free counterpart | dependency(REPLACE-RESULT-BACKING-001): the concrete borrowed-payload inference it would mirror is now conservative SEM202 (BP-VIEW-ALIAS-RETENTION); the follow-up owns the precise relation and its source-free cell. BorrowRelationNativeTests `concrete view exchange returns old backing separately from incoming retention` (mutateOld True and False) pass in b7c605fa with the pinned SEM202 |
| Normalization budget preservation | done: SummaryProductionTests `constant-sensitive applications retain visits after nonforwarding components` passes in b7c605fa; no limit was raised |
| Formatting and check at the final snapshot | done at the final candidate (generation 6): `format`, then one `check` |
| Six-group manifest census (74 rows) | done: every row carries a disposition and evidence in `manifest.json`; census-g6-head below |
| EL1 barriers, migration, member recipes, future generic construction | done: see "EL1 (CALLABLE-IDENTITY-EL1-001)"; Category=CallableIdentity (4 facts), BorrowRelationTests `callable identity completion merges recursive readings and every structural parent` (both orders) and the el1-* corpus pass in b7c605fa |
| RE6 mutable callable adoption and the SB7 migration | done: the RE6 corpus (el1-callable-mutable-local-adopted, el1-callable-var-adopts-change-closure, el1-callable-var-adopted-other-contract, el1-callable-var-adopted-loans-sources) passes in b7c605fa. SB7: lib/ and dogfood/ carry no relation annotation on a callable type. The 14 callable-type annotations in tests/corpus are each the subject of their case (explicit-spelling controls, generic contracts with no reading, shared-on-writable negatives), so none was removed. The callables.md limitation paragraph is replaced by the identity rule |
| Callback counters, extraction loop/Panic, hostile Discharged, Upgrade/Weak order, recursive reader charging, index sibling cells | done: RuntimeCancellationTests `callback stored view keeps its source through every completion and frees each owner once` (modes 0-3), `consumed storage extraction in a loop discharges each iteration once` and `... discharges once on a controlled Panic` (fromList True/False); MustDropUseTests `an advertised Discharged disposition without its exact cleanup registration is rejected` (4 cells); SharedWeakTests `source-free Upgrade publishes Parameter0 backing that every consumer phase reads`; SummaryProductionTests `recursive contract inference charges the owner budget and fails closed on exhaustion`; all pass in b7c605fa |
| Final truth and publication | truth: the four new ledger evidence IDs map to exact passing test names in `evidence-claims.json`; publication (reviews, S3, land) belongs to the coordinator |
| Umbrella requirements: RELATION-ANY-SOURCE-002, EL1, EDGE-RECLAIM-001, FR07, FR08, FR25, BA13, DIAG-003 | done or gated as recorded in `manifest.json` `requirementDispositions`: RELATION-ANY-SOURCE-002 done for the PR69 rows, with dependency(FIELD-STORE-LOAN-001) and dependency(REPLACE-RESULT-BACKING-001); EL1 done; EDGE-RECLAIM-001 done (pattern-arm native counters remain an evidence gap); FR07, FR08, FR25 and BA13 done; DIAG-003 done for the duplicate-location rows, with the columns owned by DIAG-INLINE-ORIGIN-001 |

## Review round 1 and ERA1 integration fixes (8 October 2026)

Fixed on the ERA1 integration branch (`slice/era1-integration-001`); the integration record
(`roadmap/assessments/era1-integration-001/integration-record.md`) maps each item to its
commit and owner.

| Item | Disposition | Evidence |
| --- | --- | --- |
| A1 nested storage `let` in loops (MIR061) | done (d30f078c) | run nested-let-array-in-while/for, loop-temporary-array, loop-boxed-array; fail nested-let-array-loop-escape; RuntimeCancellationTests loop-storage theory |
| A2 IntoInner on computed receivers (MIR056) | done (5e7d6d1c) | run box-into-inner-computed-receivers; fail box-into-inner-match-receiver (SEM152) |
| A3 scratch-backed holder on an exit edge (ruling REJECT) | done (b8f57181, 662cd057) | fail scratch-exit-*; g10b2b-param-allocator-overwritten-valid is a fail case |
| A4 scalar scratch results | done (21136a26) | run scratch-scalar-result-valid |
| A5 indexed-element views of parameters | done (662cd057) | run fr25-indexed-element-span-return; fail fr25-*-caller-write, fr25-local-*-escape |
| A6 checked access on nested arrays (MIR071) | done (21136a26) | run fr25-checked-element-access; fail fr25-checked-element-immutable |
| A7 FactProducerGate rows | done (5351a4f2, 44221003): 0 open rows from PR69 | FactProducerGateTests 28/28 |
| A18 **soundness regression (PR69)**: a value Set through a MutView returned by a borrowing call landed only on the view local | done (44221003, `BorrowIssue.viewedSteps` follows the callee's exclusive result relation) | Repro (FPG audit b6): `let v = First(change arr); v.Set(take Holder { S: a.AsSpan() });` in a block where `a` dies, then `arr` is read. Main (1a694005) SEM351; PR69 cb1d1259 accepted it and exited 1 (dead storage). Now fail a18-call-result-view-set-outlived and a18-interface-result-view-set-outlived (SEM202); run a18-call-result-view-set-valid (42) |
| A19 **soundness regression (PR69)**: a field store through a GetMutChecked or call-result MutView (`v.S = a.AsSpan()`) landed only on the view local | done (44221003, field stores land on every `viewedAliases` place; element temporaries keep their element owner) | Repro (FPG audit b2): main SEM351; PR69 accepted it and read dead storage. Now fail a19-checked-view-field-store-outlived and a19-call-result-view-field-store-outlived (SEM202); run a19-view-field-store-valid (42) |
| A16 (K35) MIR043 on a match over a Look-borrowed union binding a storage payload (PR69 admitted Box payloads; main gave SEM150) | done (8dadc962 fix: the MIR043 join check skips borrowed pattern locals, as the exit check and the reclaim transform do; ab89b57a tests) | run a16-borrowed-union-storage-payload-arms (Box, List, Box-holding struct, `is`, derived Eq; 42); fail a16-borrowed-payload-take (SEM207); RuntimeCancellationTests "pattern-bound storage reclaims once in owned arms and never in borrowed arms" 11/11 |
| A9 native counters for Box storage exits and pattern arms | done (8dadc962, ab89b57a) | RuntimeCancellationTests "Box storage reclaims once on failure panic and loop exits and in user values" 12/12 (typed failure, Panic via a caller's guard cleanup, break, continue, struct field drop and overwrite, union payload drop and overwrite; OwnedArray and List payloads) and the 11 pattern-arm cells above |
| A10 source-free cell for BP-VIEW-ALIAS-RETENTION | done | BorrowRelationNativeTests "source-free alias-retaining Store keeps its token loan on the array": an exported Store retains its taken token through a match-bound GetMutChecked element token of a local MutableSpan alias; with the library source deleted the consumer runs (42) and a write of the token's source before the array is read is exactly one SEM202 at the write. Run f8572e05 (1/1). Bound to evidence BORROWPRECISIONCLOSEOUT001.view-alias-retention in the combined era1 evidence-claims (the PR69 claims file is left as recorded). |
| A11 (K32 minimal) SEM150 recursive storage via a generic wrapper reported on the wrapper and duplicated | done | Owner TypeDefinitions.storageProblems (kept minimal and local: RECURSIVE-STORAGE-001 reworks this path). An application in a storage cycle that is used inside a declared type reporting the same cycle is not reported again (`TypeDefinitions.reportedByDeclaration`, from the application use origins); other applications report at their template, deduplicated per origin. DeclarationCompletion.finishNormalization reports one normalization failure once (SEM080 was duplicated). Evidence (run 47af9af1, 111/112; the failure is SEM416 C19 debt): fail/borrow-precision/a11-generic-wrapper-recursive-storage (one SEM150 at Node, was two incl. Wrap), a11-recursive-template-storage (one SEM150 at G with two applications), fail/derive-growing-recipe pinned at SEM080 @12:1 and SEM150 @12:1 once each (was SEM080 x2 + SEM150 x3), recursive-*-storage and g10r2 cells unchanged, FactProducerGate 28/28 |
| A20 (K37) obligation-carrying closure stored in a struct field bypasses SEM321 (pre-existing on main) | done | Owner: the binder's SEM321 rule (BodyBinding). `BoundFlow.storedComponents` names the values a construction stores (product fields, case payloads, fixed-array elements, a Box payload, a List/SmallList element, a MutView Set/Replace value); `bindExpression` rejects an ownership-bearing closure among them, or a `let` local flagged CallableEnvironmentObligation, with SEM321 at the component, and a field or element store gets the same check. Evidence (run dace7e10, 1193/1370, and run 6d20ce4d on the final form: FactProducerGate 28/28, the 8 closure-obligation cells and the verifier test, 37/37; every failure is SEM416 C19 debt except 3 assertion-only failures and the PR70 SEM117 regression A22, none from this change): corpus fail/closure-obligation a20-struct-field (the coordinator's repro, exit 103 before), a20-union-payload, a20-tuple-element, a20-box-payload, a20-list-element, a20-let-into-field, a20-let-control (the unchanged let rule); run/closure-obligation/a20-field-without-obligation (capture-free and Look-capture closures in a field, a case payload and a tuple, plus an ownership-bearing closure handed straight to an invoking call: 42). MirVerifierTests "constructor storage transfer must follow call operands" replaces the capture form, which source can no longer build. The call boundary stays open (K39): CALLABLE-ENV-DROP-001. |
| A21 (K37) HIR054 "invalid Box.IntoInner" for `if node.Next is .Some(b) { b.IntoInner() }` on a taken struct (Box in a user struct was SEM150 on main) | done (diagnosed; moving spellings run) | Cause: an `is` or `match` over a field of a taken struct borrows the field (BA10; `takenFieldSubject`: only `is .Some(take b)` moves it, a match keeps borrowing), so `b` is a BA10 exclusive field alias whose name use is a view read. The computed-owner route of Box.IntoInner (BodyBinding) treated that read as a fresh owner and wrapped it in a non-retiring transfer, which HIR054 rejected. Fix at the owner: that route now rejects a read through a local's view (`PlaceBinding.viewReadOfLocal`) with SEM207 "Box.IntoInner cannot take a Box through a view", the diagnostic a View local already gets. Evidence (run 03853352, 414/440; all 26 failures are SEM416 C19 debt): corpus fail/box-take/a21-is-field-payload-into-inner (SEM207 @ 12:100) and a21-match-field-payload-into-inner (SEM207 @ 13:69), both HIR054 before; run/box-take/a21-taken-field-payload-into-inner (`is .Some(take b)` in a function and in a loop over fresh nodes, and a field transfer then a match: 42, no leak at the exit check); FactProducerGate 28/28. The direct `match node.Next` with a consuming arm stays SEM207 by the BA10 rule (its moving spelling is a field transfer, then a match). |
| A23 (K40, pre-existing PD-1; main 1a694005 p15m exit 127 too) closure environment stack growth per loop iteration | implemented-unverified (uncommitted at g5 start, WIP commit at rotation) | New owner src/Buk.Mir/MirClosureEnvironments.fs (sites numbered by occurrence: block, position, preorder ordinal; forward may-flow of closures through every carrier incl. call results, Change arguments, List adds, field stores; escape on writes through MutView/Shared/raw pointers/Change parameters; backward liveness; a site is Repeated when an earlier environment may be used after it runs again). Codegen: a single-instance site gets one entry slot (LlvmFunctions builds ClosureEnvironmentSlots keyed by reference; LlvmCallables.closureEnvironmentSlot), a repeated site keeps a per-execution alloca; statement temporaries (look/scoped-callable/mutable-span/lent arguments, FFI coercions, reclaim cursors) use LlvmState.entryAlloca. Async: MirAsync.plan keeps every site whose environment may cross an await in a frame field (MirAwaitPoint.FrameClosureSites, RuntimePlan ClosureEnvironment of MirClosureSite); a repeated crossing site is SEM349 (new SuspensionRequirement ClosureEnvironmentRequirement, MirAsync.repeatedFrameClosures); frameValid re-derives the sites and rejects repeated/shared frame sites and returned capturing closures. Probes: p15m 200k 42 (was 127), p16 42, scoped1 (change closure argument, 1M) 42 (was 127). Corpus run/closure-environment (8 run cells incl. 1M-iteration, nested 1000x1000, break/continue, kept-across-iterations, retained-in-list, change-closure-argument) pass in run 507b4e39. Open: triage of 5 non-SEM416 failures in run 507b4e39 (see handoff-g6) before marking done |
| A24 (K41, wrong code) closure environments across an await outside a directly stored local | implemented-unverified (WIP commit at rotation) | Same owner as A23. a1/a3 exit 42 (were 0), a4 42 (was 103), a5 SEM349 at the await naming 'fs' (was 62). Corpus run/closure-environment async-* (field, call result, take call result, loop with await) 42; fail/closure-environment (loop-closures-retained-across-await SEM349 @20:9, closures-retained-across-later-await SEM349 @22:5). MirAsyncTests rewritten: 'CodegenReady rejects closure frame plans that disagree with the closure flow', 'a frame closure site may run again only after its earlier environment is no longer used' (pass). Doc: language/async-execution.md paragraph. Decision-log row still to write (EI-CLOSURE-ENV) |
| A25 (K41, PR69 regression, blocks RECURSIVE-STORAGE-001) retire-then-restore of an outer List binding in a loop body (`chain = Bump(take chain)`) is the ICE MIR032 "use of retired local" | done | Acceptance is the decided PR69 rule (BodyState.finishLoop admits a retirement restored before the body's end and not on a continue/break edge). The MIR032 was pre-existing for any `x = F(take x)` or `x = F(x, ...)` of a storage owner whose call is lowered inline (main 1a694005 too, without a loop): MirTransforms.addReclaims reclaims the old owner immediately before the store, inside which the value still read it. Fix at the evaluation-order owner (MirLowering.completedStoreValue: the value is completed in a statement temporary before the store) plus a fail-closed verifier rule for field reclaims (MirFlowVerification: the adjacent store may not read the reclaimed root; without the lowering fix `h.B = Pick(h.B, take y)` is an ICE instead of a read of freed storage). Run 0f0d1c20 (whole corpus + MirVerifier/MirLowering/FactProducerGate, 4524 rows): 4234 passed, 290 failed, every failure SEM416 C19 debt (nondebt.py); new cells all pass: run/store-reclaim/{loop-retire-restore-take-call (repro A verbatim), take-call-self-store, take-with-self-store-loop, look-read-self-store, field-look-read-self-store, loop-restore-then-break}, fail/store-reclaim/{loop-retire-without-restore SEM123 @ 9:3, loop-break-before-restore SEM123 @ 12:5}; FactProducerGate 28/28 |
| A26 (K41) possible false SEM202 at `chain = Prepend(i, take chain)` for a union with a Box payload built in an allocator-taking callee | open (queue: after A14) | main result still to be recorded |
| Pre-existing defect found while testing A16: `Make(1) == Make(1)` on a storage-owning struct (user or derived Eq) is an infrastructure error, ConsumerVerification HIR048 "invalid storage transfer placement" | reported to the coordinator; reproduces on main 1a694005 with a user Eq on an OwnedArray-holding struct | probe `.buk/probe/a16/equser` (current) and `equsermain` (main compiler) |

## Defects found on PR66 main

These are outside the regression set.

- The `let k = KeepP(take p); return k.Span;` variant of aggregate-edges-copybound-sibling
  fails MIR032 with the PR66 bukc. Fixed in PR69 (group 5, b1c64ce9): a returned write
  token of a holder whose exit reclaims storage is a move (BF-G4A); regressions
  fail/memory-safety/write-token-return-partial-owner and -partial-local.
- The same program without `requires T: Copy` failed MIR046 ("owned invoke result requires
  one immediate disposition") with an earlier PR66 bukc; it no longer reproduces there (it
  is MIR032 too) and is covered by the same fix.
- A generic type that is recursive through its value layout (SEM044) or through owned
  storage (SEM150) is reported twice at its declaration, once for the template and once
  for an application such as `Node[i32]`. The PR66 bukc does the same for both IDs, so the
  new recursive-storage SEM150 follows the existing reporting; deduplicating template and
  application reports belongs to DIAG-003.

## ERA1 integration: review A8 and A15 (truth and oracle records)

| Item | Disposition | Record |
| --- | --- | --- |
| A8 decision and spec truth | done | BP-NESTED-STORAGE states the full retirement (Box storage in user structs and unions, `Box[Box]`, `Box[List]`, other finite nested owners, temporary IntoInner receivers) and BF-G10R2 is marked superseded; BOX-TAKE-PAYLOAD-001's status, the roadmap's nested-storage group row and RELATION-ANY-SOURCE-002 ("After BORROW-PRECISION-CLOSEOUT-001") record what PR69 closed. Stale corpus comments fixed: run/memory-safety/g10b-generic-closure-owner, the repeated "(point-sensitive reaching stores...)" lines of fail/memory-safety/g2c-carrier-overwrite-{assigned,captured,copy,payload}-kept (expected lines shifted by 2), run/borrow-precision/pattern-catch-arm-binding |
| SEM329 relabels (12 corpus, 10 matrix) | obsolete-oracle: the same rejection, reported by the MIR scope-end rule for a scratch backing loan (`MirSourceDiagnostics`: a `ScopeEndAccess` conflict on a scratch backing loan is SEM329; A3's `ScratchRegionExitHolder` too), now documented in compiler/diagnostics.md (MIR rejection classification) | corpus fail/borrow-fix-g10b2/g10b2-{helper-store-outer-local-escapes, stringmap-scratch-key-outer, temp-aggregate-escapes, temp-case-escapes, temp-direct-escapes, temp-let-result-escapes, temp-tuple-escapes} and fail/borrow-fix-g10b2b/g10b2b-{fill-span-scratch-outer-escapes, param-allocator-forwarded-escapes, param-allocator-read-after-escapes, param-allocator-store-change-param, readline-scratch-outer-reader-escapes}: SEM202 to SEM329 at the same position. Matrix tests/borrow-matrix/g10b2/{the six g10b2-*-escapes} and g10b2b/{fill-span-scratch-outer, param-allocator-forwarded, param-allocator-read-after, readline-scratch-outer-reader}-escapes: `reject SEM329`; their headers now name the MIR rule instead of "binder region rule" |
| W05 SEM125 relabels (10 corpus) | obsolete-oracle: the one argument rule (`ArgumentAuthority`, BORROW-OWNERS-002; compiler/diagnostics.md "Conflicting call authority"): both arguments of the call lend overlapping element places, so the call's own authority conflict is reported once, SEM125 at the call, instead of two SEM202 | fail/borrow-fix-w05/w05-fixed-array-element-{affine-index, alias-of-alias, change-pass, field-alias, field-path-holder, loop-redeclared, same-nonzero-index, tuple-holder, write-while-live} and w05-whole-alias-fixed-array-holder |
| fail/box-element-access/array-temporary-outlives | obsolete-oracle: SEM202 to SEM354 @ 9:5, the rule "a borrowed result of a computed argument has no caller-owned place to keep it alive" (compiler/diagnostics.md) | the same rejection with the more specific code |
| fail/memory-safety/carried-loan-erased-argument-let-bound-span | obsolete-oracle, reason "BA13 removed the terminator point": SEM125 moved from 19:12 to 19:5 (the statement) | restored by DIAG-INLINE-ORIGIN-001 with the other BA13 column relabels |
| manifest.json `note` | corrected here (K34: the dated JSON stays as recorded) | the note still opens with "all 74 finding rows remain pending reconciliation"; generations 5 and 6 reconciled every row, as its later sentences say |
| capture-view-store-transitive-{valid,conflict} | corrected here | the manifest rows keep the pre-respelling `qualificationOutcome` rejected / SEM351 and mechanism text; the respelled matrix files run 42 (valid) and reject with SEM202 (conflict), matching canonical in census-g6-head. The corpus copy fail/borrow-precision/g2c-capture-view-store-transitive-valid is the pre-respelling form (the Change parameter itself re-pointed, SEM351); its header now says so instead of "Exact surviving probe" |
| EL1 table statuses | done | the obligations below cite the PR69 final selection; K4(a) waits for A12's tripwire tests |
| Stale known-failure marks | corrected | 30 removed (27 false-rejection, 3 wrong-diagnostic), not 22 |

## EL1 (CALLABLE-IDENTITY-EL1-001)

Entry points for PR70, which adopts the completed catalog:
- `CallableContract.identity` / `identityPending` (SemanticModel.fs);
- `BorrowClassifier.createVirtual`, `VirtualSubstitutionBudget` and `SemanticBorrowTypes.virtualCatalog`;
- `SemanticTypeCatalog.completedCallable`, `registerTemplateParameters` and `unsettledCallables`;
- `DeclarationCompletion.reconcileCallableIdentities`;
- `HirCallableIdentities.tryFind`.

| Obligation | Disposition | Evidence |
| --- | --- | --- |
| Every interning funnel keys by the completed reading (binder, TypeNormalization, HIR substitution, MIR materialization and authority, imports and projection catalogs) | done (PR69 final selection run a0761998, 8030/8030 at b123f2c1; PR69 review A15) | run 9cab8c95: the 38 HIR026 generic-callable rows pass. The cause was the HIR substitution, a fifth funnel that keyed by spelling and fell back to the template |
| `List[func(A): Span[u8]]` equals the `.SharedFrom(self, a)` spelling (spec erratum) | done (PR69 final selection run a0761998, 8030/8030 at b123f2c1; PR69 review A15) | run/relations/el1-callable-identity-invariant-position (List and array). The PR66 bukc rejects it (SEM019) |
| `.SharedFrom(a)` stays a narrower, distinct type in an invariant position, and an argument still coerces | done (PR69 final selection run a0761998, 8030/8030 at b123f2c1; PR69 review A15) | fail/relations/el1-callable-identity-narrower-invariant (SEM022 @23:5) |
| `struct S { cb: func(S): Span[u8] }` binds without SEM325 and carries the reading | done (PR69 final selection run a0761998, 8030/8030 at b123f2c1; PR69 review A15) | run/relations/el1-callable-identity-recursive-nominal. The PR66 bukc gives SEM022; F# `callable identity completion merges recursive readings and every structural parent` (both orders) |
| Order independence: both declaration orders, one and two modules, by value, alias pair and Box cycle; the same `.bki` key | done (PR69 final selection run a0761998, 8030/8030 at b123f2c1; PR69 review A15) | `Category=CallableIdentity` (4/4). The coordinator's three shapes are its first three facts |
| `func(x: T, s: Span[u8]): Span[u8]` with T = Span[u8] is the concrete spelling through a generic caller, from source and source-free | done (PR69 final selection run a0761998, 8030/8030 at b123f2c1; PR69 review A15) | run/relations/el1-callable-identity-generic-substitution and -generic-field (the PR66 bukc gives SEM019/SEM022); source-free: `a substituted generic callable is the concrete spelling from source and source-free` |
| A missing reading keeps spelling identity, and SEM357 applies | done (PR69 final selection run a0761998, 8030/8030 at b123f2c1; PR69 review A15) | fail/relations/el1-callable-identity-missing-reading (SEM022 @19:5, SEM357 @20:12) |
| RE6: a var initialized from a known body is adopted; a mismatched reassignment is rejected; a Change closure in a var is adopted | done (PR69 final selection run a0761998, 8030/8030 at b123f2c1; PR69 review A15) | run/relations/el1-callable-mutable-local-adopted (moved from fail/), el1-callable-var-adopts-change-closure; fail/relations/el1-callable-var-adopted-other-contract (SEM025), el1-callable-var-adopted-loans-sources (SEM202). The PR66 bukc rejects the closure case with SEM357 and coerces the other-contract case |
| K4(a) fail-closed check | implemented-unverified (tripwire tests: PR69 review A12) | `reconcileCallableIdentities` and the binding seal raise an invariant failure on a provisional or retired identity; no corpus row trips it (run 0164e9e9) |
| K4(e) G[T] -> G[Box[T]] | done (PR69 final selection run a0761998, 8030/8030 at b123f2c1; PR69 review A15) | the virtual walk spends `VirtualSubstitutionBudget` and reads as unknown; GR1 rejects the program |
| Failed hypothesis | recorded | Demand-completing a not-started nominal before interning gave a false SEM292 for an alias pair over a by-value cycle, so it was dropped for provisional interning plus reconciliation |
