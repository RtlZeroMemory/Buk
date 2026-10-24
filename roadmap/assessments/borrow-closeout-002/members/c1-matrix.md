# C1 completion matrix (BORROW-CLOSEOUT-002, element backing EB(C))

State: READY candidate (C1-3), 2026-10-23. Soundness items and REPAIRs done; precision rows carried with NEW records (CO-R32(4), CO-R39).
The reviewer probe sets that named the pv/nv cases (`rev-core-s1-soundness/.buk/.../s1/{pv,nv}`) and
rev-exits-1 (`.buk/rv/p`) were removed with their worktrees; only pv r01 and r10 survive
(`roadmap/assessments/borrow-final-integration-001/probes/`). C1 regenerates the families from the
review records (final-core-soundness-r1.md: direct store, helper, generic, struct wrap, Option wrap,
outer field/var assignment, return from scratch, Replace into an outer slot, Change-to-Change helper,
interface slot, callable, generic wrap; rev-exits-r1.md: h/e/f/b/c forms) and commits them as corpus
cases.

| Census row | Verdict today | Twin set (must stay rejected) | Acceptance line | Committed case paths | Executed result | State |
| --- | --- | --- | --- | --- | --- | --- |
| `precision/element-backing-container-upper-bound` | NEW, fail-closed | bp-r211-* (12), bp-r238-{b3,e2,e8,f1,h1,h2}, bp-r179 q01-q10/w03-w05 pins, bp-r202-n05*, bp-r117b-rev-a1, fn2-a1-change, new element-temp twin per pv shape, `u-oa-init-temp` | regenerated pv r01-r21, a02-a04, c02, nv n01-n06 run 42 natively and in oracle builds as `run/borrow-closeout/eb-*` corpus cases; every twin located; BP-R233 rerun + cross product | `roadmap/assessments/borrow-final-integration-001/probes/eb-pv-r{01,10}-*-valid.buk` (census caseRefs); `fail/borrow-closeout/c1-f4-temp-list-static-spans-iterated-out` (v70, names this row); twins as listed | REPAIR-vs-NEW: **NEW** (BP-R230, CO-R39). Mechanism: EB(C), an element backing tracked apart from the buffer carrier, so a buffer's scratch BackingLoan (`BorrowIssue.issueScratchBackingLoans`, carrier path []) no longer covers element paths and a moved-out or replaced element is read through EB(C) instead of the container upper bound. Today: pv r01/r10 and v70 rejected (located), every twin rejected; sound | carried (CO-R32(4), CO-R39, decision EB-SOUNDNESS-COST1) |
| `precision/is-bound-payload-reborrow-backing` | NEW, located SEM351 | `fail/borrow-closeout/var-holder-box-get-write-while-bound` (SEM202) | `bp-r232-var-holder-box-get-is` runs 42 natively and in an oracle build (moved to run/), or NEW record with REPAIR-vs-NEW verdict after a 2 h box | `fail/borrow-core/bp-r232-var-holder-box-get-is` (SEM351 located), twin `fail/borrow-closeout/var-holder-box-get-write-while-bound` (SEM202); storage forms `run/borrow-closeout/var-holder-box-get-{generic,match,reassigned}` | REPAIR-vs-NEW: **NEW** (BP-R232). Mechanism: the payload of an `is` binding on a var holder's Option field needs its own backing (the binding's reborrow read through the payload, not the holder's SharedLoan weakened by `BorrowRecovery.forwardedSources`); same element-backing fact family as EB(C). Today: located SEM351, twin SEM202; sound | carried (CO-R32(4)) |
| `precision/collect-into-list-template-iterator-backing` | NEW, coarse but sound | `fail/memory-safety/bp-r245-collect-view-items-write` | recommendation: route to C2 EL1 (own facts + deferred open paths lets CollectIntoList publish `BackedBy(result, storage)` with `I.Item` deferred); fallback carry with a one-line record (coarse contract is sound; applications narrow, CRS1); pending ruling | `fail/memory-safety/bp-r245-collect-view-items-write` (twin, rejected) | Routed to C2 (CO-R12 Q1); no C1 change. Census verdict NEW stands; coarse contract sound | routed to C2 |
| `residual/derived-write-scan-uncharged-capacity` | NEW, uncharged work | n/a (diagnostic-stage) | `derivedWriteSites` scan and `reaches`/`elementStorage`/`rawOrigin` walks charged to JoinWork; pe-n50/pe-n100/ps-n100 end accepted within budget or in the located capacity refusal, pinned | none (diagnostic-stage; probes pe-n50/pe-n100/ps-n100 recorded in the census row) | REPAIR-vs-NEW: **NEW** (rev-final-s4 r2 F5). Mechanism: charge `BorrowRecovery.parameterElementsWritten`'s derivedWriteSites scan and the reaches/elementStorage/rawOrigin walks to JoinWork with a located capacity refusal. Sound and terminating today (uncharged time only); not started under the CO-R32 budget | carried (CO-R32(4)) |
| FN2 lift (BP-R178) | restriction active | a1 (`bp-r117b-rev-a1-scratch-old-into-outer`), `fn2-a1-change-token`, q/w pins | allocation-backed FN2 payloads admitted; a1, fn2-a1-change, q/w rejected through EB (located); FN2 storage twin 42/42 | pins unchanged: `bp-r117b-rev-a1-scratch-old-into-outer`, `fn2-a1-change-token`, bp-r179 q/w pins | REPAIR-vs-NEW: **NEW** (BP-R185/BP-R230): lifting the FN2 restriction to allocation-backed payloads needs EB(C) (the prior payload read through the element backing). Restriction stays active (fail-closed); a1, fn2-a1-change and q/w stay rejected | carried (CO-R32(4)) |
| Performance (BP-R238a/e carry) | ~4x on pathological inputs | n/a | N=15 stores / N=8 closures rows kept (both modes); N=50 refusal-or-accept row added; timings vs main recorded (indicative, machine.ps1); mirWork exact | none new (BP-R238 rows unchanged) | REPAIR-vs-NEW: **NEW**: the ~4x on pathological inputs belongs to the EB(C) separation (the carrier walks it replaces); no timing claim made. mirWork unchanged by C1 (recovery pushes only into metered work, rev-c1-1 r2) | carried (CO-R32(4)) |

Evidence (code at ecd3c9474; TRX counts taken from the TRX files by the writer):
- Heavy, `BUK_VERIFY=shadow-assert`, filter `FullyQualifiedName~BorrowMatrixSample|Category=Corpus`: 5943/5943 passed
  (4 BorrowMatrixSample shards passed), `.buk/test-results/daaf84142584410e81d2052f1bec1f17` (worktree-local). The
  harness withheld its evidence stamp only because this matrix (docs) was edited during the run; no code changed.
- Focused, shadow-assert, filter `DisplayName~borrow-closeout/c1-|FullyQualifiedName~FactProducerGate|FullyQualifiedName~BorrowRelationTests`:
  254/254 (FactProducerGate 28, c1 pins 64, BorrowRelation 162), `.buk/test-results/b657abe73138462ca13ccbf4b76d6b48`, PASS test-evidence.
- Known red outside these filters: BorrowParitySampleTests 201 > 200 on this branch alone; resolved by CO-R34 (ceiling 240,
  PARITY-CEIL2) on the integration branch.

## BP-R233 rerun (C1-3, ecd3c9474; reviewer sets rev-c1-1 r1+r2, 169 flat probes + sf/sf2 in both library modes; native and oracle builds)

| Result | Probes |
| --- | --- |
| Every u* rejected, every other v* 42 native and in oracle builds (no VIOLATION) | all but the rows below; pv r01/r10 (`borrow-final-integration-001/probes/eb-pv-r{01,10}-*-valid`) 42 native and oracle |
| Carried (CO-R39) | v70 SEM329 |
| Same verdict on base 3cf422e1c (language exclusions or probe errors, not C1 regressions) | v02 SEM227, v40 SEM330, v41 SEM299, v06 SEM078, v09 SEM118, v09b SEM152, vA-oa-set-{for-take,replace-out} SEM149 (the probe drops Set's result) |
| Same verdict on base, helper-boundary contract (located SEM351 at the callee) | vB2, vB3, vS5, sfB-swaps-ts-valid (both modes); not created by C1 |
| Accepted wrong code, same on base: N-2 (CO-R33, owner C2-2, fixed in C2 2b1accb3d: uM1-3 SEM329) | uM1, uM2, uM3 (-572662266 native and oracle) |
| Crash, routed to C11 (O-2, CO-R18) | v30, sf-first-g-valid (both modes) 0xC0000005 |
| Fixed by C1 (wrong code on base) | sfA-putg-tt, sfD-drains-tt, sfP-pourfixed-tt: base accepted -572662266; now SEM329 in both modes |

Logs: `.buk/c1/runs/r233all-c13.log`, base comparison `.buk/c1/runs/basecmp`, `.buk/c1/runs/r233-sf2-base`.

## Soundness items (CO-R12, CO-R16; rejection-only, before any precision change)

Class map on base 3cf422e1c (runs `.buk/c1/runs/m0..m4`, every borrow-matrix run is an oracle build; native by
`.buk/c1/tools/nb.ps1`): the wrong-code rows give native 42 and oracle -572662266 (0xDDDDDDDD + 41: the
moved-out temp Box payload read after the scratch release; no VIOLATION line, detection by exit divergence).
Wrong code on base: OwnedArray initializer x {Replace-out, C moved out, iterate}; IntoIter/Next items of List
or OwnedArray from every construction route (AddReserved, user generic Make[T], FromList, initializer).
Rejected on base: Replace-out / C moved out / C read after the region for AddReserved, generic Make and FromList;
frame-local views returned from a helper (SEM351); Std Collect copy-out (SEM351).

| Census key | Commit | Fail pins (located) | Storage twins | Executed result | State |
| --- | --- | --- | --- | --- | --- |
| `soundness/owned-array-initializer-element-backing` (F1) | F1 | `fail/borrow-closeout/c1-owned-array-initializer-temp-element-escape` (Replace-out), `fail/borrow-closeout/c1-f1-owned-array-initializer-temp-move` (C moved out); both SEM329 @ 10:5 | `run/borrow-closeout/c1-owned-array-initializer-storage-element-valid`, `run/borrow-closeout/c1-f1-owned-array-initializer-storage-move-valid` | pins SEM329 native and oracle builds; twins 42 native, 42 oracle; focused `DisplayName~c1-owned-array|DisplayName~c1-f1-` 5/6 under shadow-assert (the sixth is the F2 iterate pin) | implemented |
| `soundness/element-move-out-drops-allocation-backing` (F2) | F2 | `fail/borrow-closeout/c1-f1-owned-array-initializer-temp-iter`, `fail/borrow-closeout/c1-f2-{list-add-iter-next,generic-make-iter-next,owned-array-from-list-iter-next,list-for-take,owned-array-for-take,small-list-for-take,small-list-iter-next,list-struct-element-field}-temp`; all SEM329 at the scratch statement | `run/borrow-closeout/c1-f1-owned-array-initializer-storage-iter-valid`, `run/borrow-closeout/c1-f2-*-storage-valid` (8), PLAIN-RETENTION1 twins `c1-f2-plain-i32-list-temp-iterated-out-valid`, `c1-f2-list-storage-box-iterated-after-region-valid`; existing Std Collect twin `run/borrow-closeout/collect-storage-claims` | pins SEM329 native and oracle builds (base: accepted, native 42, oracle 0xDDDDDDDD+41); twins 42 native and 42 oracle; focused `DisplayName~borrow-closeout/c1-` 24/24 under shadow-assert (TRX .buk/test-results/0902b3a6578142358786a0e5dfca001e) | implemented |

F1 mechanism: `BorrowCalls.ownerBackingCall` states an initialized collection backed by its StorageDestination
and its initializer callable (the elements are the initializer's results); `BorrowRecovery.resultCall` reads an
initialized creation, which has no call reading, through that contract (`BorrowCalls.terminatorOwnerBacking`).
F2 mechanism, restated once (F-3): the element flow of every compiler-known primitive lives in `MirModel`
`MirOperation.elements` / `terminatorElements` / `kindElements` and is read by `BorrowRecovery.recoverAggregate`
and by `MirRelationInference` (`TransparentBorrow`, `DerivedView`, retention flows). Class map (F-2, from that table):

| Primitive | Element flow | Fail pins | Twins |
| --- | --- | --- | --- |
| `MirListIntoIter`, `MirSmallListIntoIter`, `MirFixedArrayIntoIter` (IntoIter, consuming `for`) | result holds the elements | `c1-f2-*-for-take-temp`, `c1-f2-*-iter-next-temp`, `c1-f1a-fixed-array-{for-take,iter-next}-temp` | `c1-f2-*-storage-valid`, `c1-f1a-*-storage-valid` |
| `MirListNext`, `MirSmallListRemove` (a step, SmallList `Remove`) | Some payload is one element | as above, plus `c1-mir062-*` run pins (MIR062 on base) | as above |
| `MirSmallListDrain` (SmallList `Drain`) | the callback's trailing Take parameter is one element (`callbackArguments`) | `c1-f1b-{small-list-drain-slot,drain-helper-slot}-temp` | `c1-f1b-*-storage-valid`, `c1-f1b-drain-plain-i32-valid` |
| `MirSmallListSet` terminator (SmallList and OwnedArray `Set`) | the success value is the replaced element (`terminatorElements`) | `c1-n1-*-set-out-*-temp` (6) | `c1-n1-small-set-{out,in-for-take}-storage-valid`; OwnedArray twins `c1-n1-oa-{init,fromlist}-set-out-storage-valid`, `c1-n1-oa-set-in-for-take-storage-valid` |
| OwnedArray initializer (F1) | results join the element backing; at the boundary an undescribed callback result is backed by its captures (F-1c) | `c1-f1-*`, `c1-f1c-*-temp`, `tests/borrow-matrix/c1/sf-oainit-g` (both library modes; BorrowParitySampleTests red at 201 > 200 until CO-R34 raises the ceiling at merge) | `c1-f1c-*-storage-valid`, `sf-oainit-g-valid` |

Remove (BodyBinding.fs:8529/9870), Drain (:3772/:8535/:9821) and Set (StorageBinding.fs:715) all exist; the earlier
record that denied them was wrong (rev-c1-1 r1 F-2, r2 N-1). Commits: F1 ae5bf5fe5, F2 de78247fa, F-3/F-1a 957520309,
F-1b 482db1e27, F-1c/F-5 c7ca06273, N-1 c05d42b1f, FactProducerGate fix 092e7c1ea, REPAIRs ab0ace134 + backing-recovery fix ecd3c9474 (ecd3c9474 is titled "WIP:" but is the required soundness counterpart of ab0ace134, final as committed; merge these two together only: ab0ace134 alone accepts `tests/borrow-matrix/qualification/stringview-live-backing`, which ecd3c9474 rejects again with SEM202). N-3 (rev-c1-1 r2): the soundness commits sit on the WIP precision
commit 4760502dc (Change A/B, judged not weakening); no history rewrite (already merged). N-2 (mixed described and
template-application exits) is C2-2's; `initializerCallbackDefault` stays until C2-2's fix subsumes it. Out of C1:
valid `.buk/c1/m6/v-concrete-first-option.buk` crashes (native 0xC0000374, oracle 0xC0000005), routed to C11 (CO-R18).

## REPAIRs created by the soundness fixes (rev-c1-1 F-4, rev-gates-2 F6; CO-R28, CO-R32, CO-R39)

| Case | Mechanism | Pin | Result |
| --- | --- | --- | --- |
| v13a, v13b, v13c, v13d (temp collection of storage elements, consumed or Replace-out) | EB(C) change A: a creation is no origin of its elements (`BorrowRecovery.creationBufferAllocator`, folded into the transfers arm) | `run/borrow-closeout/c1-f4-*-valid` (4) | 42 native and oracle; v13d was SEM329 on base too |
| vSts-oa-{init,fromlist}-set-out, vSts-oa-set-in-for-take | same | `run/borrow-closeout/c1-n1-oa-*-storage-valid` (3) | 42 (borrow-matrix oracle builds) |
| v50 (initializer uses temp internally, returns a storage Box) | `MirRelationInference.callBoundaryOrigins` applies FR1 S2: a transferred Copy scalar hands no backing (the closure's contract read `Box.Create(t.Get(), in: storage)` as backed by temp) | `run/borrow-closeout/c1-f4-owned-array-init-captures-temp-returns-storage-box-valid` | 42 native and oracle |
| v20 (PourFixedG), s7, s2v (rev-gates-2 F6, census `false-rejection/template-fixed-array-T-retention-not-inferred`) | `MirFacts.typesHoldingWith`: a fixed array directly over a type-parameter root is a retention holder (also `typesHoldingAny`) | `run/borrow-closeout/c1-f1a-pour-fixed-generic-storage-valid`, `c1-f6-*-valid`; unsafe twins `fail/.../c1-f1a-pour-fixed-generic-temp` (now SEM329), `c1-f6-template-fixed-array-addreserved-write` (SEM202), `tests/borrow-matrix/c1/sf-s9*` (both modes) | 42; PourFixedG publishes `BackedBy(p1, [p0])` |
| v70 (temp `List[Span[u8]]` of static spans iterated out); same class: vF2z (temp OwnedArray of storage `Box[Span]` elements moved out; 42 on base, SEM329 now, rev-c1-2 F4) | CARRIED, NEW (CO-R39, decision EB-SOUNDNESS-COST1): needs carrier-loan selection that keeps a buffer's backing loan off element paths (EB(C) separation) | `fail/borrow-closeout/c1-f4-temp-list-static-spans-iterated-out` (SEM329, flips with EB(C)) | SEM329 |

## Finding outside the rows (BLOCKED, accepted wrong code on base 3cf422e1c)

| Key | Case | Result on base | Owner proposal |
| --- | --- | --- | --- |
| `soundness/owned-array-initializer-element-backing` (proposed) | `roadmap/assessments/borrow-closeout-002/members/c1-probes/u-oa-storage-init-temp.buk` | accepted; native exit -572662266 (= 0xDDDDDDDD + 41: the moved-out temp Box read after the scratch release) | C1 (EB construction elements): an OwnedArray initializer's results join the element backing |

## rev-c1-2 r1 fix round (CO-R69)

| Item | Owner and mechanism | Pins (fail before the fix) | Result |
| --- | --- | --- | --- |
| F1 [P1] `soundness/element-moved-out-view-escapes-into-change-input` (proposed census row; accepted wrong code on base 3cf422e1c and af07b7157: uC12/uC12n/uC12o/uC13/uC16b native 47 and oracle 47, a view of a dead frame; uC15 native 47 and oracle 261, 0xDD poison + 40 use after free; uC2/uC5/uC8-uC11 accepted) | `BorrowForwarding.storesFilledElements`, a delimited arm of `unretained` (STORE-ESCAPE1 through the element route). A stored value that recovery reached as an element of a body-local collection is checked against what filled that collection: each retention into it, flow-insensitively, and an initialized creation's initializer (its captures). Borrow route only. | fail `c1-r2f1-*` (15: the reviewer's 12 plus helper-filled, loop-filled and token-replaced twins); run `c1-r2f1-*-valid` (4) | All u rejected with SEM351 (native and oracle builds). vC12, vC17, vF1h and vF1l run 42 native and oracle. vC1 and vC5 (closure stores into a co-captured Change capture) are now SEM351. They ran 42 on base only through this hole; their direct-form twin vC4 is SEM351 on base. |
| F3 [P2] MIR062 on vN1, and vS5 (CO-R63) | `MirRelationInference` `factsComposite` and `sourceFactsComposite`: a terminator success value that `MirOperation.kindElements` marks as an element move-out (a Set's old element) falls through to `DerivedView` instead of `checkedPredecessorValue` (which is None for a Set), so the result is described and the inferred retention survives. No retention change. | run `c1-r2f3-set-out-direct-return-storage-valid` (MIR062 before), `c1-r2f3-helper-set-out-inferred-retention-valid` (SEM351 before), `c1-r2f3-helper-set-drop-valid` (control); fail `c1-r2f3-helper-set-out-inferred-temp-element`, `c1-r2f3-set-out-direct-return-temp` | vN1, vS5 42 native and oracle; the temp twins are rejected (SEM329 and SEM351) |
| F2 [P2] REPAIR | `BorrowRecovery.recoverCallRetentions`: a retention that adds a value as one element of the destination (the head of storeSelection is an element projection and the destination's element type is the value's type) pushes the selection after that projection instead of `[]`. Not folded into phase 2. | run `c1-r2f2-*-valid` (3); fail `c1-r2f2-nested-temp-lists-temp-boxes` (uA4, wrong code on base), `c1-r2f2-nested-storage-outer-temp-inner-temp-boxes`, `c1-r2f2-storage-list-keeps-temp-inner-list` | vA4, vA4b, vN2b 42 native and oracle; uA4, uA4e, uA4w SEM329 |
| F4 [P3] | records: ecd3c9474's "WIP" title recorded as final (commit list above); line 71 twins named; vF2z added to EB-SOUNDNESS-COST1; DerivedView doc comment moved | fail `c1-r2f4-*` (6): uA10, uA13b, uS1, uS2, uS3, uF3 | rejected. uA11b is not pinned (SYN001 in the probe itself) |
| vB2 (CO-R63 (2)) | routed to C78-1 (class D, `residual/joins-class-d-retention-into-token-referent`) | | cross-reference only |

BP-R233 note (rev-c1-2 set plus the 169-probe set, native and oracle builds, at the fix head): all deviations except the following are the same as at af07b7157 and on base. vN6 and `sf3-v-setoa*-storage` (OwnedArray Set-out through a helper) move from SEM351 at the callee (base and af07b7157) to SEM329 at the caller. F3 describes the helper's result now, and the caller reads `backed_by(result, a)` as the temp array's whole backing: that is the EB(C) boundary class, phase 2 (CO-R68). vS5 now runs 42.

## rev-c1-3 r1 fix round (CO-R100, CO-R101)

| Item | Owner and mechanism | Pins (fail before the fix) | Result |
| --- | --- | --- | --- |
| F2 [P1] `soundness/take-helper-moved-out-element-loses-element-backing` (proposed census row; C1-introduced before af07b7157: uR13/uR13s 47, uS13 oracle 261, `sf-u-first-take` wrong code in both library modes; base rejected it in the callee) | Caller side, rejection-only (CO-R101: vR13 shares `First`, so a callee rejection would cost a valid program). `BorrowForwarding.storesRetainedValue` reads the retentions into a stored local through that local's moves (`BorrowRecovery.storesReachingWithEntriesThroughMoves`, the reaching walk with moves followed): a value derived from a Take pass of the local (`slot = .Some(First(take vs))`, `backed_by(result, vs)`) is checked against what was retained into `vs` before the pass consumed it. | fail `c1-r3f2-*` (7: uR13, uR13s, uS13, and the CO-R101 fill routes: Change helper, loop, token Replace, change closure); run `c1-r3f2-*-valid` (6: vR13 and a Look-parameter twin per route) and `c1-r3f1-helper-returned-list-look-param-valid` (vFC10); matrix `c1/r3f2-sf-u-first-take` (SEM351) and `-valid` (42), both library modes | every u SEM351 native and oracle; every v 42 native and oracle; matrix c1 6/6 ok in both modes, native and oracle; focused shadow-assert `borrow-closeout/c1-` + FactProducerGate + BorrowRelationTests 304/304; `g3c/collect-fail-path-closes-valid` 41 under shadow-assert |
| F2 open cell (CO-R101 fail-closed): a List returned by a helper and then moved into `First(take vs)` (uR13h) | F1's helper-returned cell (uR01-b class): still 47 at this commit; fixed with F1's reader | held | open (F1) |
| F1 [P1] (pre-existing on main) | open at this commit: fixed-array literal, repeat, index store, index copy, token Replace, struct-held fixed array, helper-returned List, OwnedArray, `[T;1]`, `Option[List]` (uR06, uR06n, uR06w, uFA1, uFA4-uFA7, uFB1, uFB6, uS06, uR01-b, uS01-b, uFC1, uFC3, uFC4, uFC5, uFC8, `sf-u-makelist`). A carrier reach through moves in `storesCarriedLoan` closed the helper-returned cells but made `g3c/collect-fail-path-closes-valid` a shadow-assert internal error (SEM351 at CodegenReady only), so it was not kept | next | open |
| F3 [P3] | the "All u rejected" line above holds for the probed shapes only; the open cells are the F1 rows of this table. vD1 and vD6 (Change SmallList or OwnedArray of views, Set-out through a helper) join the EB(C) phase-2 list beside vN6 and `sf3-v-setoa*` | | recorded |
