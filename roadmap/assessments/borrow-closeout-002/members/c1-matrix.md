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
| `soundness/element-move-out-drops-allocation-backing` (F2) | F2 | `fail/borrow-closeout/c1-f1-owned-array-initializer-temp-iter` + per-route pins (open) | `run/borrow-closeout/c1-f1-owned-array-initializer-storage-iter-valid` + per-route twins (open) | open | open |

F1 mechanism: `BorrowCalls.ownerBackingCall` states an initialized collection backed by its StorageDestination
and its initializer callable (the elements are the initializer's results); `BorrowRecovery.resultCall` reads an
initialized creation, which has no call reading, through that contract (`BorrowCalls.terminatorOwnerBacking`).

## Finding outside the rows (BLOCKED, accepted wrong code on base 3cf422e1c)

| Key | Case | Result on base | Owner proposal |
| --- | --- | --- | --- |
| `soundness/owned-array-initializer-element-backing` (proposed) | `roadmap/assessments/borrow-closeout-002/members/c1-probes/u-oa-storage-init-temp.buk` | accepted; native exit -572662266 (= 0xDDDDDDDD + 41: the moved-out temp Box read after the scratch release) | C1 (EB construction elements): an OwnedArray initializer's results join the element backing |
