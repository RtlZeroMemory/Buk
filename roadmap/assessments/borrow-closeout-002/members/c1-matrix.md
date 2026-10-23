# C1 completion matrix (BORROW-CLOSEOUT-002, element backing EB(C))

State: Phase A, 2026-10-23. Every acceptance line is `open` until executed evidence is named here.
The reviewer probe sets that named the pv/nv cases (`rev-core-s1-soundness/.buk/.../s1/{pv,nv}`) and
rev-exits-1 (`.buk/rv/p`) were removed with their worktrees; only pv r01 and r10 survive
(`roadmap/assessments/borrow-final-integration-001/probes/`). C1 regenerates the families from the
review records (final-core-soundness-r1.md: direct store, helper, generic, struct wrap, Option wrap,
outer field/var assignment, return from scratch, Replace into an outer slot, Change-to-Change helper,
interface slot, callable, generic wrap; rev-exits-r1.md: h/e/f/b/c forms) and commits them as corpus
cases.

| Census row | Verdict today | Twin set (must stay rejected) | Acceptance line | Committed case paths | Executed result | State |
| --- | --- | --- | --- | --- | --- | --- |
| `precision/element-backing-container-upper-bound` | NEW, fail-closed | bp-r211-* (12), bp-r238-{b3,e2,e8,f1,h1,h2}, bp-r179 q01-q10/w03-w05 pins, bp-r202-n05*, bp-r117b-rev-a1, fn2-a1-change, new element-temp twin per pv shape, `u-oa-init-temp` | regenerated pv r01-r21, a02-a04, c02, nv n01-n06 run 42 natively and in oracle builds as `run/borrow-closeout/eb-*` corpus cases; every twin located; BP-R233 rerun + cross product |  |  | open |
| `precision/is-bound-payload-reborrow-backing` | NEW, located SEM351 | `fail/borrow-closeout/var-holder-box-get-write-while-bound` (SEM202) | `bp-r232-var-holder-box-get-is` runs 42 natively and in an oracle build (moved to run/), or NEW record with REPAIR-vs-NEW verdict after a 2 h box |  |  | open |
| `precision/collect-into-list-template-iterator-backing` | NEW, coarse but sound | `fail/memory-safety/bp-r245-collect-view-items-write` | recommendation: route to C2 EL1 (own facts + deferred open paths lets CollectIntoList publish `BackedBy(result, storage)` with `I.Item` deferred); fallback carry with a one-line record (coarse contract is sound; applications narrow, CRS1); pending ruling |  |  | open |
| `residual/derived-write-scan-uncharged-capacity` | NEW, uncharged work | n/a (diagnostic-stage) | `derivedWriteSites` scan and `reaches`/`elementStorage`/`rawOrigin` walks charged to JoinWork; pe-n50/pe-n100/ps-n100 end accepted within budget or in the located capacity refusal, pinned |  |  | open |
| FN2 lift (BP-R178) | restriction active | a1 (`bp-r117b-rev-a1-scratch-old-into-outer`), `fn2-a1-change-token`, q/w pins | allocation-backed FN2 payloads admitted; a1, fn2-a1-change, q/w rejected through EB (located); FN2 storage twin 42/42 |  |  | open |
| Performance (BP-R238a/e carry) | ~4x on pathological inputs | n/a | N=15 stores / N=8 closures rows kept (both modes); N=50 refusal-or-accept row added; timings vs main recorded (indicative, machine.ps1); mirWork exact |  |  | open |

Evidence to fill: focused selection (shadow-assert, once) TRX path and counts; borrow-matrix sample
once before READY; oracle builds per accepted probe; `check`.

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
| `MirSmallListSet` terminator (SmallList and OwnedArray `Set`) | the success value is the replaced element (`terminatorElements`) | `c1-n1-*-set-out-*-temp` (6) | `c1-n1-small-set-{out,in-for-take}-storage-valid`; OwnedArray twins after F-4 |
| OwnedArray initializer (F1) | results join the element backing; at the boundary an undescribed callback result is backed by its captures (F-1c) | `c1-f1-*`, `c1-f1c-*-temp`, `tests/borrow-matrix/c1/sf-oainit-g` (both library modes; BorrowParitySampleTests red at 201 > 200 until CO-R34 raises the ceiling at merge) | `c1-f1c-*-storage-valid`, `sf-oainit-g-valid` |

Remove (BodyBinding.fs:8529/9870), Drain (:3772/:8535/:9821) and Set (StorageBinding.fs:715) all exist; the earlier
record that denied them was wrong (rev-c1-1 r1 F-2, r2 N-1). Commits: F1 ae5bf5fe5, F2 de78247fa, F-3/F-1a 957520309,
F-1b 482db1e27, F-1c/F-5 c7ca06273, N-1 (this commit). N-3 (rev-c1-1 r2): the soundness commits sit on the WIP precision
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
| v70 (temp `List[Span[u8]]` of static spans iterated out) | CARRIED, NEW (CO-R39, decision EB-SOUNDNESS-COST1): needs carrier-loan selection that keeps a buffer's backing loan off element paths (EB(C) separation) | `fail/borrow-closeout/c1-f4-temp-list-static-spans-iterated-out` (SEM329, flips with EB(C)) | SEM329 |

## Finding outside the rows (BLOCKED, accepted wrong code on base 3cf422e1c)

| Key | Case | Result on base | Owner proposal |
| --- | --- | --- | --- |
| `soundness/owned-array-initializer-element-backing` (proposed) | `roadmap/assessments/borrow-closeout-002/members/c1-probes/u-oa-storage-init-temp.buk` | accepted; native exit -572662266 (= 0xDDDDDDDD + 41: the moved-out temp Box read after the scratch release) | C1 (EB construction elements): an OwnedArray initializer's results join the element backing |
