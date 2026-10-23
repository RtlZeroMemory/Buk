# C6 completion matrix (BORROW-CLOSEOUT-002-C6-001)

Census rows are reported here; CO-INT applies census changes by script (CO-R4..CO-R8). State: A, C, D implemented
(C6-1, heads 1afbfc07e..f7d3f45dd); B1 implemented in part by C6-2 (564e966bb..), B2 carried NEW, B3 carried NEW per CO-R30. Executed results below are focused corpus runs on the
branch build (Production mode); the shadow-assert focused run, BP-R233 reruns and the matrix sample are E1-E3.

| Item | Census row | Disposition | Regression (failed before) | Unsafe twins | Executed result | State |
| --- | --- | --- | --- | --- | --- | --- |
| A | `false-rejection/BB2/partial-move-reclaim` | closed: admitted (CLOSEOUT-C6-SPLIT1) | `run/partial-move/field-take-{both-spellings,nested,exits,failure-edge,panic-edge,sibling-scope-owner,false-edge-whole,tuple,var-owner}`, `run/recursive-storage/is-take-field-storage-sibling` (was the fail pin), `OwnershipPrecisionTests` imported struct source + source-free | `fail/partial-move/*` (14: SEM422 whole take/read/return/change, moved field, second split, join; SEM123+SEM422 loop; SEM155 defer; SEM207 @cleanup, Change, Look; SEM124 use-armed; SEM117 closure capture); `fail/control/fallible-take-discard-field` SEM174 unchanged | run cells 42 native and under `BUK_RUNTIME_ORACLE=poison-quarantine-v1` (panic edge 101); recursive-storage 155/155, control 112/112, memory-safety 2707/2709 (the 2 = moved pins below) | implemented |
| A-moved | (no census row) BA10 pins `fail/memory-safety/g4br-c1-two-owner-fields-is-take`, `fail/memory-safety/g4b-n4-tuple-field-take`; CALLABLE-ENV-DROP-001 pin `fail/callable-env-drop/invoke-field-sibling` | rejected -> accepted (sound: the remaining field gets its own owner) | moved to `run/partial-move/{ba10-two-owner-fields-is-take,ba10-tuple-field-take,callable-field-sibling}` | - | 42 native + oracle | implemented |
| B1 | `false-rejection/BB1/fallible-take-sound-false-rejections` (+ rev-gates-3 `bb1-u4-generic-keep`) | partly closed: 7 of 10 shapes admitted by disposition carriers (CLOSEOUT-C6-CARRIER1): FailWrap, WrapThenCommit (hands-back carriers), UseCleanup (use of an aggregate), ChangeParam (parameter-reached store), ThenCommit, FailViaLocal, StoreThenReturn (named `let` carriers); bb1-u4 admitted. ClosureInvoke carried NEW: reason - an Invoked disposition names the callable type and the owner is captured into a local callable environment, so the true fact is a capture-environment disposition (new kind, encoding, HIR049/MIR057, law); twins that stay rejected: a closure capturing the owner kept live across a failure edge, a closure stored or returned; Std-rewrite impact: Std code that consumes a fallible Take owner through a local closure must call a consuming function directly | `run/fallible-take-routes/{hands-back-carrier,aggregate-use-and-parameter-store,named-carrier,bb1-u4-generic-keep}` (each shape rejected before; success and failure paths, invoke-lowered `P` forms) | `fail/fallible-take-routes/{hands-back-carrier-twins (StoredCarrier, KeptCarrier, KeptNested, LocalStore), named-carrier-twins (LiveAcross, OneBranch, VarCarrier, NestedTry SEM174; Changed SEM122, Overwritten SEM202, LoopOnly SEM123, FailingInitializer SEM173), bb1-u1, bb1-u5, bb1-u6}`; pin `fail/control/fallible-take-sound-false-rejections` thinned to the 3 open shapes | routes 15/15, pin 1/1; run routes under the oracle 8/8 (42 each) | implemented (partial; ClosureInvoke NEW) |
| B2 | (same row: ChangeLocalConsume, ThunkIntoResultCallee) | carried NEW: both need a callee fact the call site cannot show (Count never keeps `l`; Run returns fresh storage, not the thunk): a per-parameter TakeConsumption summary (Consumed/MayRetain), projected in `.bki`, refused when forged by HIR049/MIR057/import (CO-R17, Q3). Not REPAIR: no producer computes it today. Std-rewrite impact: Std helpers taking a `change` accumulator beside a fallible Take owner stay SEM174 until it lands | pinned in `fail/control/fallible-take-sound-false-rejections` (SEM174) | - | SEM174 as pinned | carried (NEW) |
| B3 | `false-rejection/keep3-aggregate-token-retention-sem174` + BP-R61 soundness row `integration-observation/BP-R61/mutable-alias-retention` | CO-R30: Keep3 is a residual FALSE rejection (sound program), carried NEW: the holder of the owner at the `try FA(v)` failure edge is the caller-local `arr` (reached through the MutView/aggregate token), reclaimed by the compiler there; that is none of the ownership.md dispositions, so admitting it needs a new disposition kind ("reclaimed with a caller-local holder at the failure edge") with its `.bki` encoding, import refusal, HIR049/MIR057 mirrors and a law change. Twins that must stay rejected: a root escaping past a failure edge, the SEM329 scratch form, the R3-1 mutable-alias retention channels (MutView/MutableSpan to caller-local storage by look/take/aggregate). Std-rewrite impact: Std code that hands a fallible Take owner to a callee beside a write token into caller-local storage stays SEM174; dispose of the owner first or pass parameter-reached storage. BP-R61 soundness row: closed, the retention gate (retainsLocally/retainedLocally) keeps the call from being a disposition, so no false Committed is published; executed evidence: both pins SEM174 | `fail/control/fallible-take-mutable-alias-aggregate-token`, `fail/control/fallible-take-retention-mutview` (unchanged) | same pins | SEM174 as pinned (E1 run) | carried (NEW) / soundness row closed |
| C1 | `false-rejection/generic-use-policy-discharged-list-SEM164` | re-verdict: SEM164 gone; now SEM165 exactly as `use` of a bare open T; admission = NEW (instantiation-dependent cleanup registration), carried as `residual/generic-use-open-obligation-cleanup-SEM165` (record below) | `fail/generic-policy-list/use-take-generic-list` (SEM165), twin `use-take-generic-bare-value` (SEM165 + SEM170) | concrete twins unchanged | SEM165 both | implemented (reclassified) |
| C2 | `diagnostic/generic-return-take-list-without-visible-take-SEM120` | closed: SEM120 (+ SEM170) like the concrete twin (CLOSEOUT-C6-LIST1) | `fail/generic-policy-list/return-generic-list-without-take` (accepted before) | `fail/generic-policy-list/return-concrete-list-without-take`; valid twin `run/generic-policy-list/return-take-generic-list`; `unconsumed-generic-take-list` SEM170 | as pinned; Std builds (grants PASS) | implemented |
| C3 | rev-final-s2 r2 N3 (SEM170 advice) | closed: advice offers `use` only for a registrable type | `OwnershipPrecisionTests` advice test | - | 2/2 | implemented |
| D | `false-rejection/free-function-generic-cleanup-lend-SEM095` | closed for the field form; the nested probe is a correct rejection (Cell[Cell[T]] needs Cell[T]: Lend; concrete twin SEM095 too) | `run/generic-cleanup/free-function-cleanup-lend-field` | `fail/generic-cleanup/free-function-cleanup-lend-{field-temp (SEM351), nest (SEM095), nest-temp (SEM095), missing-bound (SEM095)}` | generic-cleanup 6/6, generics 130/130, interfaces 38/38, memory-safety, callable-env-drop 354/355 (the 1 = moved pin), binder-facts, text, derive-container pass | implemented |
| E1 | - | focused selection once under `BUK_VERIFY=shadow-assert` | TRX dirs under `.buk/test-results/`: memory-safety 2693/2707 (`34a85894...`), recursive-storage 152/155 (`a0f21542...`), generics 137/137, OwnershipPrecisionTests 2/2, binder-facts 22/22, fallible-take 45/45 (`b16c0472...`), fail/control 55/55 and run/control 57/57 (after re-positioning), fallible 133/135, g4b2b4 60/60, generic-policy-list 13/13, MustDropUseTests 187/187, borrow-fix 1006/1014, callable-env-drop 354/354, partial-move 26/26, generic-cleanup 6/6, borrow-closeout 206/206, DeferPlanParityTests 114/122. Every remaining failure is a parity golden of the Iterator.Collect capsule (below), no verdict, internal error or runtime failure. One shadow-assert-only internal error found and fixed (discarded carrier at Primitive, MIR057) | | | as listed | done |
| E2 | - | BP-R233 rerun: OWNERSHIP, BF-G3, FALLIBLE-TAKE probe sets + axes | `c6-evidence/bp-r233-probes.{py,log}`: 65 probes (borrow-baseline-001 `fallible-probes` 16; rev-gates-3 reviewer set 49 incl. 3 source-free-route packages) built under shadow-assert, accepted ones run natively and in an oracle build. Verdict moves vs the probes' expectations: bb1-u2/u3 (expect reject) accepted, already accepted on the base and sound (parameter-reached storage), 42 native and oracle; bb1-u4 accepted (intended, B1); g10b2-p0 SEM351 vs expect accept (outside C6: G10B2 token rows, unchanged by this branch). No ICE, no unsafe probe accepted. Corpus `fail/control/fallible-take-*` + `run/control` + `fallible` + `fallible-take-routes` under shadow-assert (E1) | | | 65/65 as listed | done |
| E3 | - | borrow-matrix sample (heavy) once before READY | `Category=BorrowMatrixSample` under shadow-assert: first run (TRX `.buk/test-results/b2d4147597aa4e18a6ed01e0c842ca59`) 1/4 shards, three rows of item A's admitted partial moves still expected rejection (`g4br/c1-two-owner-fields-is-take`, `g4b/n4-tuple-field-take` SEM207; `g4b2b4/struct-field-let-noncopy-sibling` SEM124), now expect accept 42 (corpus mirrors run 42 native and oracle); rerun 4/4 (TRX `.buk/test-results/4e3f585f5a4246379a178d9b87783ecd`) | | | 4/4 | done |
| E4 | - | `pwsh ./tools/buk.ps1 check` | | | | open |

Docs in branch: `language/ownership.md` (added section; census-pinned, CO-R22: no cited line edited; BorrowBaselineLedger
hash failures on it are expected in-branch, resolved by CO-R10 at merge), decision rows CLOSEOUT-C6-SPLIT1 and
CLOSEOUT-C6-LIST1, `designs/c6-generic-list-visible-transfer.md`, RS A21 text, `lang.recursive-storage` limitation
removed, `PARTIAL-MOVE-RECLAIM-001` status.

Output change to attribute (BP-R263 re-pin rule; NOT re-pinned in this branch, CO-INT re-pins): `ImportFactsTests` T2.1
goldens of `run/borrow-fix-g1c/generic-consume-outcome`, `run/borrow-fix-g1c2/thread-scope-send-failure` and
`run/borrow-fix-g1c2/runtime-spawn-direct-view-parent-write` differ only in `Buk.Std.Kernel.bki#payload` (objects identical).
Bisected to item C (`bindOrdinaryTransferInto` reading `transferIsMustDrop`; with that one line reverted the cases pass).
**Kernel function: the default template `Iterator.Collect` (`lib/Std.Kernel/src/kernel.buk:238`), statement
`return try await CollectIntoList[Self, D](change self, discharge: discharge, in: storage);`.** Its result type
`List[Self.Item]` has a MustDrop-scope payload (a default template's associated type, BF-G3). Before C the binder read the
returned call value as policy-discharged (not MustDrop) and bound it as the plain call; after C it reads it as the concrete
MustDrop twin does and wraps it in `BoundTransfer(false, None, call)` (the `else` branch of `bindOrdinaryTransferInto`,
operand neither a name nor a member), so the capsule body of `Collect` in the `.bki` payload changes. Every other List
transfer in Std.Kernel is unchanged (`CollectIntoList`'s `return take items;` takes the explicit-take name path in both
readings; the `List[T]` Eq/Hash/Ord conformances only read). Classification: **intended** (CLOSEOUT-C6-LIST1: a source
transfer reads the value's own MustDrop classification; the concrete twin already binds a returned MustDrop call result
this way). Representation only: no verdict, diagnostic, object or executable changes (objects identical in all three cases).
Re-pin list for CO-INT: `tests/fixtures/perf-parity/t2-1.json` rows of the three cases above (and any other T2.1 row whose
graph includes Std.Kernel's payload hash), attributed to CLOSEOUT-C6-LIST1.

Residual record (carried NEW), key `residual/generic-use-open-obligation-cleanup-SEM165` (successor of census row
`false-rejection/generic-use-policy-discharged-list-SEM164`, member C6):
- Program: `use x = take a;` of a generic Take `List[T]` with `T` in MustDrop scope (and of a bare open `T`) is SEM165,
  while the concrete `List[Resource]` twin runs 42. Fail-closed false rejection; no accepted wrong code.
- Reason: `use` registers the type's exact `@cleanup` at the binding. An open-obligation value has none: the list's
  discharge (`DischargeRemaining`) exists only for a MustDrop payload, and a bare `T`'s cleanup is unknown until
  instantiation. Admitting it needs an instantiation-dependent cleanup registration (a cleanup slot resolved per
  instance, checked by HIR/MIR cleanup verification and projected in capsules), which no producer has today.
- Verdict: **NEW** (not a REPAIR: no existing mechanism computes a per-instance registered cleanup; the binder fix C
  only made the classification one rule). Admitted dispositions meanwhile: the visible transfers (`return take a;`,
  a store, a Take call), pinned by `run/generic-policy-list/return-take-generic-list`.
- Std-rewrite impact: generic Std code (containers, iterator adapters, resource helpers over `T: MustDrop`) cannot
  scope a generic MustDrop-payload container or open value with `use`; it disposes of it by a visible transfer or by
  a concrete instantiation's `use`. STD-REWRITE-OWNERS-001 should design generic resource scoping on transfer, not on
  generic `use`, until this NEW mechanism lands.

Other executed results: oracle `run/partial-move` 12/12, `run/generic-policy-list` 3/3, `run/generic-cleanup` 1/1,
`is-take-field-storage-sibling` 1/1; native generics 130/130, borrow-closeout 206/206, borrow-fix-g5 44/44, control 112/112,
borrow-fix-g1c* 85/88 (the 3 parity goldens above); `OwnershipPrecisionTests` 2/2; grants PASS.

Parity goldens (BP-R263; CO-INT re-pins at integration, attributed to CLOSEOUT-C6-LIST1): every failing T1.11/T1.7/T2.1/T3.13
row differs only in `Buk.Std.Kernel.bki#payload`, hash `a09e65bb6f26...` -> `f79754d7846d...` (the Iterator.Collect capsule
above); rows of that hash: `t1-11.json` 17, `t1-7.json` 1, `t2-1.json` 27, `t3-13.json` 14. Objects and executables are
unchanged in every observed failure (position 0 is the only differing tuple). `DeferPlanParityTests` (Primitive MIR fingerprints)
differ for 8 cases that instantiate Std.Kernel's Iterator defaults (`run/qualification/borrowed-iterator-storage`,
`run/memory-safety/{collect-fail-path-closes-valid, g3c-loc-user-generic-map-plain-control, g3c-assoc-item-plain-control,
g3c-map-produces-handles}`, `run/try-await-for-failing-iterator`, `run/borrow-typed-edges/maperror-handles`,
`run/iterator-map-filter-collect`): attributed to the same line by experiment (reverting `bindOrdinaryTransferInto`'s
`transferIsMustDrop` reading makes all 122 DeferPlan cases pass; restoring it brings back exactly these 8). Re-pin at CO-INT.

Findings outside C6 (one line each): `g10b2-p0-trap-replacement` (rev-gates-3) is SEM351 where its probe expects accept (G10B2
token rows, not touched here). A fallible Take owner (or carrier) passed by `take` beside a later argument with a propagating
`try` publishes the callee's disposition although the argument temporary is reclaimed on that failure (pre-existing for the
owner itself; carriers are gated: a call carrier needs a failure-free argument list); memory-safe, a precision of the fact only.
