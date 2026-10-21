# BORROW-CORE-001 member TOTAL-MIR: completion matrix

Task T2.13 (C34, internal-error census) for four member specs:
[MATCH-TAKE-TRANSFER-PLACEMENT-001](../../../slices/MATCH-TAKE-TRANSFER-PLACEMENT-001.md) (MTP),
[MUSTDROP-INLINE-TAKE-ARG-001](../../../slices/MUSTDROP-INLINE-TAKE-ARG-001.md) (MDI),
[CLEANUP-JOIN-TAKE-001](../../../slices/CLEANUP-JOIN-TAKE-001.md) (CJT),
[ASYNC-GENERIC-CLOSURE-FRAME-001](../../../slices/ASYNC-GENERIC-CLOSURE-FRAME-001.md) (AGC).
Design note: [total-mir-design.md](total-mir-design.md). Branch `slice/borrow-core-total-mir-001`,
base `ef13ad251` (Phase A); the soundness bundle tip `ffe430cce` merged `--no-ff` at `9601b3691`
(fast-track BP-R94; no conflicts).

Common acceptance for every internal-error row (BORROW-CORE-001 T2.13): the program is accepted
(and its runtime claim executed natively under the T1.4 oracle) or rejected with a located user
diagnostic named by the language owner; never an internal error or verifier failure; the owning
phase is fixed; no verifier is weakened. Verdict flips allowed: internal error → accepted or
located diagnostic, on these rows only (BP-R12 contract 5).

Base evidence (Sprint 1 INT, `replay-l6b/native`, executed): `cleanup-opposite-order` and
`cleanup-same-order` MIR049 (exit 5); `cleanup-single-branch` accepted 42; `returned-match-take`
(a reconstruction) accepted 42; `async-two-closures` CGN004 (exit 5). `md01` was not replayed.

| ID | Item | DONE WHEN | Test / acceptance | State |
| --- | --- | --- | --- | --- |
| MTP-1 | Reproduce MIR056 for a returned `match` whose arm takes its binding | A shape reproducing MIR056 at the merged base is pinned, or a bounded variant search (List payload, MustDrop payload, `in storage`, non-Main, value `if`) is recorded as not reproducing | corpus run case `tests/corpus/run/borrow-core/match-take-returned*.buk` | done: not reproducible at ffe430cce (BP-R15(3)). The spec line (internal probe returned-match-take), List, MustDrop, `in storage`, non-Main and value-if variants all run 42 natively and under poison-quarantine-v1 on ffe430cce and on this branch (.buk/tm/w3-batch1.txt) |
| MTP-2 | Fix the transfer-placement owner (lowering vs `MirCleanupVerification.invalidTransferPlacement`) | Reproductions accepted with their exit; MIR056 unchanged in strength | run case(s) exit 42 natively | done: no fix needed; run cases `run/borrow-core/match-take-returned-{list,mustdrop}.buk` pin 42 |
| MTP-3 | Negative neighbour | Using the binding after `take` in the arm is a located user diagnostic | `tests/corpus/fail/borrow-core/match-take-returned-reuse.buk` | done: `fail/borrow-core/match-take-returned-reuse.buk` SEM117 @ 10:62 (as at ffe430cce) |
| MTP-4 | Census row `internal/MATCH-TAKE-TRANSFER-PLACEMENT-001` closed | Variants `returned-match-take-binding`, `negative-neighbor` map to executed cases | census/matrix row cites cases | done: census row variants mapped by total-mir-census.py; `current-execution-in-ledger` stays for the integration |
| MDI-1 | `Eat(take Make(false)) + 32` (MIR046) | Builds, exits 42 | run case | done: not reproducible at ffe430cce; md1 42 on both compilers; pinned by `run/memory-safety/g3b1-md01-mustdrop-inline-take.buk` |
| MDI-2 | Panicking variant | Exits 101, no live cleanup runs | run case `expect-exit: 101` | done: md2 exit 101 on both, oracle clean; `run/memory-safety/g3b1-md01p-mustdrop-inline-take-panics.buk` |
| MDI-3 | `Plain().Value` on a MustDrop temporary (MIR046) | Builds with cleanup after the read, or located diagnostic (SEM166 family) | run or fail case | done: SEM166 located on both (md3); `fail/memory-safety/g3b1-md02-mustdrop-temp-field.buk` |
| MDI-4 | `(Make(false) catch { _ => Cell { Value: 1 }, }).Value` (MIR055) | As MDI-3 | run or fail case | done: SEM166 (md4); `fail/memory-safety/g3b1-md03-mustdrop-catch-temp-field.buk` |
| MDI-5 | `match flag { true => Plain(), false => panic, }.Value` (MIR055) | As MDI-3 | run or fail case | done: SEM166 (md5); `fail/memory-safety/g3b1-md04-mustdrop-match-temp-field.buk` |
| MDI-6 | `Keep(MakeL()) + 22` storage shape (IE-37) | Builds and runs, or located diagnostic | run case | done: md6 42 on both; `run/memory-safety/g3b1-ie37-keep-makel-binary.buk` |
| MDI-7 | IE-37 remainder: Look-passed aggregate temporaries, temporary field projections, discarded generic `T`/`Wrap[T]` (`Pass(take v);`), MIR052 awaited take of an aggregate temporary | Each shape accepted or located diagnostic; a generic shape that would decide GENERIC-PANIC-EDGE-001's gate goes to QUESTION first (BP-R12 contract 7) | one case per shape | done: md7a/b/f 42 on both (Look-passed temporaries, aggregate field reads); g3b1-p01/p02/s03/a02 pin them; the generic discard `_ = Pass(take l)` and `Wrap[T]` run 42 (`run/borrow-core/mustdrop-generic-take-discard.buk`); the bare statement is SEM149 on both (`fail/borrow-core/mustdrop-generic-take-statement.buk`). No generic shape reached GENERIC-PANIC-EDGE-001 |
| MDI-8 | Census row `internal/MUSTDROP-INLINE-TAKE-ARG-001` closed | Six required variants map to executed cases | census/matrix row cites cases | done: census variants mapped (script); execution recorded by the integration |
| CJT-1 | Establish the trigger | Opposite-order, same-order, single-branch outcomes re-run on the merged base and recorded | probe outcomes recorded here | done: base outcomes in .buk/tm/cjt-base.txt (MIR049 for opposite/same order) |
| CJT-2 | Repair the cleanup-join owner in lowering | Both probes compile; MIR049 / `MirCleanupVerification` / `MirDeferPlan` unchanged in strength | run cases | done: 63a1d7467 (MirLowering HirIf join stacks); verifiers unchanged |
| CJT-3 | Runtime claim | Exit 42 for both flag values; output shows each `Close` once, in `Consume`, `y` before `x` | `tests/corpus/run/borrow-core/cleanup-join-take*.buk` with `expect-output` | done: `run/borrow-core/cleanup-join-take-*-{true,false}.buk` with expect-stdout, native and oracle |
| CJT-4 | `fails E` variant on `Consume` | Same rule holds | run case | done: `cleanup-join-take-fails-{true,false}.buk` |
| CJT-5 | Three-owner variant | Same rule holds | run case | done: `cleanup-join-take-three-owners-{true,false}.buk` |
| CJT-6 | One-branch-only take (disagreeing branches) | Behaviour named by `language/ownership.md` (accepted with cleanup on the other path, or its diagnostic); never internal | run or fail case | done: real one-branch take is SEM169 (as at ffe430cce, language/ownership.md); `fail/borrow-core/cleanup-join-take-one-branch.buk`; owner taken on a branch: `cleanup-join-take-branch-owner-*` |
| CJT-7 | Census row `internal/CLEANUP-JOIN-TAKE-001` closed | Six required variants map to executed cases | census/matrix row cites cases | done: census variants mapped (script) |
| AGC-1 | s16: `Keep[C, T]` holds `Box1[T]` across an await, `T` a closure type | Accepted exit 42 in Production and Paranoid, or located diagnostic per BA12 | corpus run case; replaces the ModeParityTests ICE pin | done: 6fb26b46b; `run/borrow-core/async-closure-in-generic-box-across-await.buk` 42 Production/Paranoid/oracle |
| AGC-2 | Second repro: two closures, the second created between awaits | Accepted, exit 28 | corpus run case | done: `run/borrow-core/async-closure-created-between-awaits.buk` |
| AGC-3 | One owner traced for both (frame closure-site fact vs `MirAsync.emittedFrameClosureSitesValid` / `RuntimePlan.planFunction`) | Owner named with data; fixed once, no closure special case | design note + regression | done: owner MirAsync.primitive (FrameClosureSites relocation); unplaced site MIR051. The unplaceable-site MIR051 path has no source regression: neither this member nor REV-TOTAL-MIR (P3-2) found a source construction that reaches it; it is a fail-closed internal invariant |
| AGC-4 | Validity decision | Recorded against execution rules (closure held by value across await) | slice record | done: closure held by value across await is valid (execution rules); runs |
| AGC-5 | Replace `ModeParityTests` "a closure in a generic payload across an await is an internal compiler error in both policies" | Test removed; corpus case pins the outcome in both policies | ModeParity corpus scope | done: ModeParity ICE pin deleted; four corpus cases in ModeParityTests.Cases |
| AGC-6 | Borrow-matrix mirror | Mirror cell added/updated | borrow-matrix sample | done: covered by the ModeParity corpus scope (matrix sample run at READY) |
| AGC-7 | Census row `internal/ASYNC-GENERIC-CLOSURE-FRAME-001` closed | Variants `s16-generic-payload`, `second-two-await-two-closure` map to executed cases | census/matrix row cites cases | done: census variants mapped; the deleted test-method case removed by the script |
| X-1 | Verdict parity | Corpus verdicts (native) unchanged apart from these rows | corpus category TRX | done: the corpus category plus `BorrowMatrixSampleShard*` under `BUK_VERIFY=shadow-assert` (BP-R142) on 7b760e985: 5065/5065 passed, 22 classes (`.buk/test-results/c7dea2f27e8746f8bf9b4228f66a24e2/k3nig_NULLPTRXDE_2026-10-17_01_02_10_net10.0.trx`). No existing corpus case changed its expectation against ffe430cce (only added cases); the one verdict move is the deleted ModeParity internal-error pin (AGC-5), now accepted 42 |
| X-2 | Architecture | `Slice=architecture` passes | TRX | done: architecture-gate tests inside `check` (see X-7) |
| X-3 | Borrow-matrix sample | Unchanged apart from these rows | sample TRX | done: BorrowMatrixSampleShard0..3 passed in the X-1 run (4/4), no verdict move (BP-R38). BP-R157: the full `tests/borrow-matrix` snapshot of 4535e2e2d (3182 cases, in-process, shadow-assert, `.buk/tm/snap-cand/snapshot.json`) compared with the ffe430cce base snapshot (`borrow-precision-places-001/.buk/places/snap-base`): 0 differences |
| X-4 | Job-count parity | BUK_JOBS 1, 2, 8 identical on the new cases | recorded runs | done: `DisplayName~borrow-core/` (57 corpus cases with exact diagnostic and exit pins) passed 57/57 at BUK_JOBS 1, 2 and 8 (`.buk/test-results/{d32decc30afa4bc5b620be0e6a893431,0c3380a4bfa8434c89ec1ac31770128b,97267bec824146398dd0611aeb7db778}`) |
| X-5 | mirWork | Delta 0, or reported with attribution | numeric policy | done: `numeric-policy -Strict` compliant, 0 violations; mirWork 5,344,717, exactly the soundness-integration base value (delta 0) |
| X-6 | Records | Member specs marked landed-with-sprint; `roadmap/borrow-checker-finishing.md`; ledger blockers with evidence | `check` (truth) | done: the four member specs record their disposition on this branch and land with the sprint; no ledger names them as a blocker; roadmap and plan rows are the integration's |
| X-7 | Pre-review gate | `pwsh ./tools/buk.ps1 check` passes; branch pushed | check log | done: `check` PASS on the READY head (truth, format, build, architecture gate, locks, diff-check); branch pushed |

## Soundness item n9 (BP-R67; highest priority)

| ID | Item | DONE WHEN | Test / acceptance | State |
| --- | --- | --- | --- | --- |
| N9-1 | `n9-list-token-for-take.buk` (a MutView token stored by `List.AddReserved`, consumed by `for x in take xs`, written with a span of a dead stack array) is rejected | Located SEM202 at the owning mechanism (the view walk's definitions of element places), census row `soundness/era1-n9-list-token-for-take` flipped, ledger pin updated | corpus fail case `tests/corpus/fail/view-write-landing/list-token-for-take-set-outlived.buk` | done: 6e46d137d; SEM202; census row adjudicated by script |
| N9-2 | Valid twin (the written span outlives the token's referent) stays accepted | Native exit 42, also under the poison-quarantine oracle | corpus run case `tests/corpus/run/view-write-landing/list-token-for-take-set-valid.buk` | done: valid twins 42 natively and under the oracle |
| N9-3 | Runtime evidence for the unsafe twin (the heap oracle is blind to stack storage) | Method recorded (a stack-overwrite probe showing the dangling read observes clobbered stack) | recorded run | done: value-tagged storage overwrite probe (n9-overwrite.buk), recorded in the census reason (BP-R121) |
| N9-4 | Sibling container stores (SmallList Add/Set) with the same walk gap | Each probed; any accepted-unsound shape fixed by the same owner with a case | corpus cases | done: SmallList Add/Set and iterator-next siblings fixed by the same owner, corpus fail/run pairs |

## Rulings received (BP-R15)

1. MDI-7: fix the non-generic MustDrop temporary disposition; a generic shape still internal after
   that fix is a QUESTION first; if it needs GENERIC-PANIC-EDGE-001's gate it moves there with a
   REPAIR/NEW verdict and the row stays programme-owned.
2. CJT-6: the join fix keeps accepted shapes accepted with each cleanup run exactly once on the
   not-taken path, verified natively under the T1.4 oracle; reuse the existing mechanism; a
   disagreeing-stack internal error that needs a new drop-flag mechanism is reported with data and a
   QUESTION. Note: probe `cleanup-single-branch` has no `if` (an unconditional `Consume`), so a
   one-branch-only take is a separate case to be executed at GO.
3. MTP: the spec's exact program is the primary regression, run as written; then the bounded
   variant search; if nothing reproduces, close on executed accept regressions plus the negative
   neighbour, recorded "not reproducible at base", no further search.
4. AGC-5: delete the ModeParityTests ICE pin; replace it with a corpus run case under the
   ModeParity corpus scope.

### BP-R15 amendment (both corrections accepted)

- (a) CJT-6 runs a real one-branch-only take (`if Flag() { Consume(take a, take b); }`).
  - Accepted with its cleanup run once on the not-taken path: a must-stay-accepted regression.
  - An internal error that needs a drop flag: data and a QUESTION.
  - Accepted with wrong cleanup (run twice, never, or on the taken path): wrong code, reported
    `BLOCKED` immediately with the reproduction. It is never deferred.
- (b) MTP's primary regression is the spec's exact `return match Make() {...}` line with the
  minimal `Make`/`Drop` the spec text implies. The exact source used is recorded here at GO.

## Added scope (BP-R28)

| ID | Item | DONE WHEN | Test / acceptance | State |
| --- | --- | --- | --- | --- |
| TM-34 | `internal: MIR032 implicit Take requires Copy` (bukc exit 5) from `Move(change from: List[Resource], change into: List[Resource], take spare: Resource)`, which calls `GetMutChecked(0)` and `slot.Replace(take spare)`, with `spare` built from a `Shared` created in `storage` before a `scratch` block (reviewer rev-c33-sound probes `cases/c2-replace-move-out-outer-spare.buk` and `extra/q1.buk`, copied to the ignored `.buk/bp-r28-probes/`) | Both probes give the outcome the language owners specify, never an internal error. The probes declare `expect-verdict: reject SEM351` (the scratch-backed element escapes into `items`), so the expected outcome is that located rejection (EXITS T2.12/C33), not acceptance. A scratch-free twin of the `Move` helper is accepted and runs natively. | Fail cases for c2 and q1 (SEM351 once EXITS lands; until then the located MIR032 owner fix is checked against the twin); run case for the valid twin | parked (BP-R123): side branch slice/borrow-core-tm34-001 ddfaf4acd; census row open, lands with EXITS T2.12c |

Check site re-anchored: `MirFlowVerification` call-argument passing check (~466, `implicit Take
requires Copy`). The producer, the lowering of `slot.Replace(take spare)` through a `GetMutChecked`
match binding, is confirmed from a MIR dump at GO.

## Added scope (rulings after BP-R28)

| ID | Item | Test / acceptance | State |
| --- | --- | --- | --- |
| TM-35 | BP-R104: List SplitAtMut cursor loop, MIR061 | `run/borrow-core/list-span-split-*.buk`, `fail/borrow-core/list-span-split-{cursor-loop-add,half-alias-read}.buk` (SEM202) | done 6cd5e72ea (BorrowRecovery.forwardedSources: a backing-only upstream grants no authority); census row `internal/splitatmut-list-cursor-forwarded-weaken` |
| TM-36 | BP-R106: static bytes view struct field, MIR061 | `run/borrow-core/view-struct-static-bytes-field.buk` | done 6cd5e72ea (BorrowIssue.issueCompilerKnownLoans); census row `internal/static-bytes-view-struct-MIR061` |
| SEQ | BP-R107: sequence-end cleanup after an outer take (accepted wrong code) | `run/borrow-core/sequence-end-*.buk` (expect-stdout; block-storage reader native 95 / oracle 127 on ffe430cce, 42/42 here), `fail/borrow-core/sequence-end-outer-take-{break,continue}.buk` (SEM123+SEM169) | done 63a1d7467 (MirLowering.lowerStatements membership rule); census row `soundness/sequence-end-cleanup-after-outer-take` |
| BL0 | BP-R113: field-visible call-result return, MIR032 | `run/borrow-core/view-struct-call-result-field-return.buk` 42; twin `fail/borrow-core/view-struct-call-result-field-alias.buk` SEM202 | done (MirLowering.consumesWholeOwner, MirCleanupVerification.exactRetirementCover); census row `internal/field-visible-call-result-return-MIR032` |
| X1 | BP-R115: WITNESS x1 match arm move-or-close, MIR049 | `run/borrow-core/match-arm-move-or-close-in-scratch.buk` 42; `fail/borrow-core/match-arm-move-or-close-escape.buk` SEM351 | done by the SEQ fix; census row `internal/match-arm-move-or-close-MIR049` |
| TV16B | BP-R117 (b): MutView[Box] tokens of List spans passed to a call whose result reborrows the token, MIR061 | probes in [probes/](probes/README.md) (the corpus cannot pin an internal error) | open, REPAIR (reverted fail-closed). ddea82ea2 dropped a covered upstream backing loan; REV-TOTAL-MIR P1-1 showed it accepted a scratch use-after-free (a1: native 42, oracle 127). Forwarding the covered backing loan through the inherited sources did not close a1 (also on integration 3d2c8af0c), so the FIX fallback reverted the relaxation: every shape is MIR061 again, as on ffe430cce. Census row `internal/list-span-box-token-call-MIR061` open; a sound acceptance needs the call result to carry the token referent backing (EXITS T2.12c Replace-result backing at the call boundary). The nested probe stays MIR056 (TV-16) |
