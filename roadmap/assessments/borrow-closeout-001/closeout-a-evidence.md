# CLOSEOUT-A evidence (BORROW-CLOSEOUT-001, BP-R167..R169, BP-R173, BP-R177, BP-R180, BP-R196)

Branch `slice/borrow-closeout-a-001` from FINAL-INT `9d4f8c57f`. Probes ran with this worktree's compiler
(`bukc-host build --locked`, native run, then an oracle build made with `BUK_RUNTIME_ORACLE=poison-quarantine-v1`
in the build's environment, BP-R139) and, for "before", with a copy of the FINAL-INT `9d4f8c57f` binary.

| Row | Before (9d4f8c57f) | After (CLOSEOUT-A) | Cases |
| --- | --- | --- | --- |
| internal/var-holder-field-box-get-view-MIR070 | MIR070 (h1, `is` form, generic a2) | 42 native, oracle clean, both modes; twin SEM202 | run/borrow-closeout/var-holder-box-get-*; fail/borrow-closeout/var-holder-box-get-write-while-bound |
| internal-error/box-get-noncopy-payload-MIR061 | MIR061 | 42 native, oracle clean, both modes; twins SEM202 | run/borrow-closeout/box-get-noncopy-payload-span; fail/borrow-closeout/box-get-noncopy-payload-* |
| internal/view-replace-allocation-backed-holder-MIR062 (z8d) | already 42 (oracle clean); scratch SEM329 | same | run/borrow-closeout/two-token-nested-exchange; fail/.../two-token-nested-exchange-scratch |
| internal/imported-generic-pattern-lent-view-CMP001 (TV-19b) | CMP001 | 42 source-path and published-artifact; twin SEM202 (producer) | tests/borrow-matrix/total-verify/tv19b-sf-* |
| member-observation/SOLVER/C20-named-local-callable-MIR051 | MIR051 (fixture, c20s, c20r) | CodegenReady Direct Run; 42 native, oracle clean; pointer and boundary twins SEM421 located | BorrowBaselineProductionTests c20 pin; run/borrow-closeout/selectable-callable-field-*; fail/.../selectable-callable-field-pointer-contained; tests/borrow-matrix/closeout/selectable-callable-field-boundary |
| c20p (`take` of a function name) | CMP001 KeyNotFound | 42 native, oracle clean | run/borrow-closeout/take-function-name-argument |
| dg01b (audit b7) | HIR055 infrastructure | SEM202 located; Change/var/change-self twins 42 | fail/borrow-closeout/token-field-of-look-*; run/borrow-closeout/token-field-of-* |
| internal/closure-look-token-capture-HIR079 (h3) | HIR079 infrastructure | scratch form SEM329 (as the closure-free form); storage form 42 native, oracle clean | run/borrow-closeout/closure-look-token-replace; fail/.../closure-look-token-replace-scratch |
| internal/p17-map-collect-captured-claim-shadow-instantiated | adjudicated, not closed | wrong-code twin found (Production accepts, oracle 125) on main, Sprint 2 and FINAL-INT; routed by BP-R196 | roadmap/assessments/borrow-closeout-001/probes/p17-scratch-shared-retain-collect-*.buk |
| Mk (callable-owned-for-borrowing-reading body MIR061) | no MIR061 on 9d4f8c57f (direct call 42) | unchanged; the coercion verdict is JOINS class A | — |
| P3-2 (generic closure, Selectable template) | SEM229 | SEM229 kept (BP-R180; design note) | — |

## Executed runs
- Focused (corpus `borrow-closeout` + BorrowBaselineProductionTests), Production and `BUK_VERIFY=shadow-assert`:
  54/54 each at c7d90b91e (TRX `.buk/test-results/0ca83e1c20e64be0929f6cfcabbae8f1/...18_30_53...trx`,
  `.buk/test-results/972d5f669aa646239cf44b767731f351/...18_32_06...trx`); the final focused rerun on the READY head
  is recorded below.
- Heavy corpus under shadow-assert (BP-R142) at 655190eaa + census: 5274/5282
  (`.buk/test-results/e7f983479b1f4ac78e57c09f55cab4c1/...18_50_35...trx`). The 8 failures are identical on the
  base binary 9d4f8c57f (six ba11/g10r/from-union cases MIR027, fixed upstream by BP-R171; list-span-token-call-
  result-reserve accepted, restored upstream by c185f48d8); none comes from this branch.
- Full borrow-matrix snapshot compare (BP-R157): pending the coordinator's heavy-slot release.

## TV-19b unsafe-twin re-adjudication (CLOSEOUT-A-W2, 2026-10-21, FINAL-INT 2a8d607fd merged at a4eaae6b2)
FINAL-INT's full matrix found `total-verify/tv19b-sf-imported-generic-binding-write-while-bound` (pinned
producer SEM202) accepted 42. Verdict: sound; the pin was wrong. `Bag[T].F` lends `self.Item` by Change to
`Touch[T]`, whose body writes nothing; the inferred access summary (language/borrowing.md, access summaries) states
no change or invalidation of its parameter, so the live `is .Some(x)` binding is not invalidated. The concrete twin
agrees (Box[i32] payload, empty Touch: accepted 42; Touch clearing the Option: SEM202). No unbounded-T helper can
invalidate the payload: `o = .None` is SEM149 at the producer. Dangerous instances: T = Box[i32], Span[u8], i32 all
run 42 in source-path and published-artifact modes, Production and shadow-assert with a
`BUK_RUNTIME_ORACLE=poison-quarantine-v1` build (snapshots `.buk/tv19b/snap-b-*`, `snap-d-*`, `snap-e-*`).
The real unsafe twins, both rejected at the producer in both library modes and both verification modes:
`tv19b-sf-imported-generic-binding-callable-write-while-bound` (a caller-supplied callable receives the Change lend,
its summary unknown; SEM202) and `tv19b-sf-imported-generic-binding-discard-while-bound` (the discarding generic
helper; SEM149). The old case is re-pinned `accept 42` and moved to the row's valid cases; the census script now
re-projects changed existing case entries.

## Internal-error rows (CLOSEOUT-A-W2, 2026-10-21)
| Row | Before | Cause and fix | Now | Cases |
| --- | --- | --- | --- | --- |
| internal-error/generic-struct-list-var-mustdrop-MIR025 | MIR025 invalid parameters (instance) | BodyBinding granted the policy-discharged List permission (BF-G3 ruling A) to every List the MustDrop walk reached, so `Bag[I.Item] { Items: List[I.Item] }` read as non-MustDrop in the template while its instance needs a registered cleanup. The permission now covers only the queried List value (`ownedDispositionQuery`), mirroring MIR's registered-cleanup rule, which exempts only a storage-owner root. | SEM166 at `var bag`, as the concrete twin; valid twin 42 native and oracle build | fail/borrow-closeout/generic-struct-list-var-mustdrop; run/borrow-closeout/generic-struct-list-var-mustdrop-valid |
| internal-error/nested-list-create-without-discharge-MIR037 | MIR037 invalid List.Create discharge (instance) | `bindDischarge` asked the exempted MustDrop query of the payload `List[I.Item]`; a container payload is stored, never the queried local, so it now asks `payloadRequiresDischarge` (no policy permission). | SEM227 at the Create, as the concrete twin; unbounded-payload twin 42 native and oracle build | fail/borrow-closeout/nested-list-create-without-discharge; run/borrow-closeout/nested-list-create-unbounded-payload-valid |
| internal-error/struct-tuple-generic-list-MIR018 (new row) | MIR018 invalid field projection | `MirLowering.substitute` materialized applications, callables and fixed arrays but left structural tuples alone, so the materialized `Wrap[i32].P` kept the template tuple `(List[T], i32)` while the verifier's definition was `(List[i32], i32)`. It now substitutes a tuple's elements and resolves the interned instance tuple. | accepted, 42 native and oracle build (Production and shadow-assert; concrete-struct form also 42); scratch twin SEM351 | run/borrow-closeout/generic-struct-tuple-list-field{,-concrete-use}; fail/borrow-closeout/generic-struct-tuple-list-field-scratch |

Every probe ran through machine.ps1 one at a time, Production and `BUK_VERIFY=shadow-assert`, oracle builds with
`BUK_RUNTIME_ORACLE=poison-quarantine-v1` in the build environment (`.buk/probes/w2*`, `w3m*`).
