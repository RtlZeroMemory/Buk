# BORROW-CLOSEOUT-002 member C4b: completion matrix

Member C4b (flow-sensitive element writes, BP-R255 exemption, budget ceilings, landing order; soundness defect #13,
CO-R85). Writers C4b-1 and C4b-2, branch `slice/borrow-closeout-002-c4b-001`, base `3cf422e1c` plus MERGE-BASE
`f275c0b8d` (CO-R56). Rows are applied to the census by CO-INT. No public-semantics change: items 1-4 and defect #13
are precision and soundness inside today's contract (BP-R211, BP-R252, BP-R255, BA6 decision 2, CRS1); no
`language/` text changes, no design rationale or decision-log row is needed. Std contracts: `explain borrow --json`
over the 20 `lib/` packages is byte-identical between the MERGE-BASE image and the final head, after the ceiling retention too (`.buk/c4b/stddiff-d/`).

| Row | Verdict | Fix (owner) | Committed cases | Executed result |
| --- | --- | --- | --- | --- |
| `soundness/param-mutator-store-element-copied-retention` (new, defect #13, CO-R85) | closed: rejected (SEM202 / SEM202+SEM329 at the caller); valid twins run 42 | `MirRelationInference.flowInsensitiveRetentionInputs` (a parameter's value carries what the body stores into it, `derived[param]`, mutators and retaining calls included); `BorrowRecovery.derivedWriteSites` RetainedValue sites (`retainedSites`, from `BorrowCalls.retainingCalls`) read by `parameterElementWrites` / `recoverPayloadRead` | `tests/corpus/fail/borrow-closeout/c4b-param-mutator-store-{param,scratch,generic}.buk`, `tests/corpus/run/borrow-closeout/c4b-param-mutator-store-{valid,read-first-valid,generic-valid}.buk`, `tests/borrow-matrix/c4b/sf-mutator-store{,-valid}` | see defect #13 below |
| `soundness/fr04-element-read-after-in-body-write` (BP-R252 pins) | kept rejected, re-pinned: the stored value now reaches the contract, so the rejection moves to the caller (SEM202, or SEM202+SEM329 for the scratch pin) | item 1 below | `tests/corpus/fail/memory-safety/carried-loan-look-list-element-stored-{set-before-iter-scratch,index-store-before-iter,set-before-iter,set-before-getchecked,set-before-mutable-span-iter}.buk` | focused run below: all pass |
| n6c-valid / BP-R252 precision (rev-residuals r7 P3-1) | closed: runs 42 (was SEM351 in Copy) | item 1 | `tests/corpus/run/borrow-closeout/c4b-param-element-{write-then-read,read-before-write,loop-back-edge}-valid.buk`; fail pins q6 (closure) and q8 (back edge) `tests/corpus/fail/borrow-closeout/c4b-param-element-{closure-write,closure-write-read-first,loop-back-edge-write,frame-local-stored}.buk` | repro-5: n6c-valid 42 native + oracle |
| BP-R255 `r5-replace-spare-used-before` | closed: runs 42 (was SEM358 @59:5); BP-R231 twins kept rejected (SEM358) | item 2: `exempt` in `recoverValue` (Replace) and `recoverCallSources` (prior-payload calls), dropped on a flow cycle (`onFlowCycle`) | `tests/corpus/run/borrow-precision/r5-replace-spare-used-before.buk`; `tests/corpus/fail/borrow-closeout/replace-span-payload-{stored-before,token-write-before,explicit-contract}.buk` | repro-5: r5 42; replace-span-payload-stored-before SEM358 |
| `residual/budget-ceiling-mixed-change-look-drops-contract` | closed: an exhausted component's member keeps the plain reading plus the conservative retention (Explicit), never Unavailable | item 3: `MirSummaryScheduler.ceiling` (one rule, no-return bodies and exhaustion) + `ceilingRetentions` | `ContractScheduleTests.an exhausted mixed Change and Look signature keeps the plain ceiling` | passes (Save: SharedBorrow(result,[P0;P1]), BackedBy(P0,[P1]), BackedBy(result,[P0;P1]), Explicit; Plain unchanged). No unsafe twin: no budget knob reaches a native or corpus build (the budget is the scheduler's internal one); the Explicit ceiling is checked against the body like a stated contract (P6), and the ceiling retention excludes Change sources as `conservativeRetentions` does (CRS1), so a body storing more stays a located rejection |
| `precision/fail-exit-moved-take-input-landing-order` | closed by construction: one derived-write join per `(local, fallback)` | item 4: `DerivedWrites` keyed `(local, fallback)` in `recoverDerivedWrites` / `joinDerivedWrites` | `tests/corpus/run/memory-safety/carried-loan-std-stringmap-add-failure-payload.buk`, `fr1-generic-failure-payload-kept-valid.buk` (existing) | both 42 before and after; no order-dependent reproduction was found (a trace showed each key met once), so no new pin |
| `false-rejection/template-fixed-array-T-retention-not-inferred` | not C4b (role card item 5: C1's REPAIR set, CO-INT re-owns) | none | none | not executed here |

## Defect #13 (CO-R85, CO-R86)

- Invariant: a parameter's value carries every value the body stores into it on any path (token write, Change pass,
  or a retaining call on the parameter itself); the element read (recovery) and the inferred retention inputs
  (inference) read the same stored set: the scanner's RetainedValue sites are `BorrowCalls.retainingCalls`' pairs,
  the same container-mutator and contract retentions `partialRetentionFlows` gives inference.
- The soundness hunks (CO-R86, evidence instead of commit order): `MirRelationInference.flowInsensitiveRetentionInputs`
  (`Set.add root derived[param]`, ec199e067) and the RetainedValue site kind (`retainedSites`, `derivedWriteSites`,
  the `storedValues` kind test, the locals' filter in `derivedWriteInputs`, c809ccee9). A local's join filters
  RetainedValue: its store recovery follows its own mutations flow-sensitively.
- Main (rev-gates-1 binary) accepted all three unsafe forms; this head rejects them:
  | Probe | Main | This head |
  | --- | --- | --- |
  | param (`.buk/c4b/x9`) | accepted, native+oracle exit 1 | SEM202 @ caller |
  | scratch | accepted, exit 221 | SEM202 + SEM329 |
  | generic `CopyG[T]` (`.buk/c4b/x9g`) | accepted, exit 1 | SEM202 |
  | source-free `sf-mutator-store`, published-artifact | accepted, exit 1 | SEM202 |
  Runs: `.buk/c4b/runs/{x6-main,x9-cur,x9g2-main,x9g2-cur,sf-pub-main,sf-src,sf-pub}` (borrow-matrix oracle builds,
  `BUK_RUNTIME_ORACLE=poison-quarantine-v1`). Valid twins (other in storage; read before write; generic) run 42 on both.
- x1/x2 (a closure stores a frame-local span into a Change parameter, wrong code on main) belong to C5-2 (coordinator
  ruling); x7/x8 (result return, outer scratch) are rejected on main and here.

## BP-R233 rerun (CO-R5, CO-R77)

- Cross product {index store, token Set/Replace/Swap, GetMutChecked, MutView/MutableSpan to a call, Change pass,
  closure, back edge, branch} x {read before, after, both} x {param-backed, scratch, frame local, storage}, with r7's
  q-set folded in (generator `.buk/c4b/tools/gen_p1.py`, 183 probes): 124 ok, 59 false rejection, **0 wrong code**
  (`.buk/c4b/runs/p1-5.txt`); against the MERGE-BASE image 16 false rejections became ok, 0 moved the other way.
  Library-mode axis: the fr04 and c4b source-free pairs, source-path and published-artifact, all ok.
- repro set 7/7 ok, x7/x8 5/5 ok, identical to C4b-1's runs (`.buk/c4b/runs/{repro-5,x7-5,x8-5}.txt`).
- The 59 fail-closed false rejections, classified:
  | Class | Count | Verdict |
  | --- | --- | --- |
  | scratch-valid SEM329 (set-list, replace-list, idx-list, branch) | 15 | not C4b: the caller's scratch-in-outer-list policy (control x3, a scratch span stored in an outer list without Copy, is SEM329 too) |
  | idx-ms / idx-msc: elements of a write-token MutableSpan parameter | 12 | NEW: a token parameter is no retention source by design; making it one is a new mechanism |
  | call-ms / call-mv / closure / struct-token / mut-iter: a call or closure that receives a token of the storage | 30 | NEW: what a callee stores into the elements is not named by its inputs (OperationInputs fail closed, as ruled); a callee element-write fact is a new mechanism |
  | q9 swap (`ws[0] = ws[1]` through a MutableSpan of src) | 2 | NEW, store side: SEM351 at the store of src's own element back into src (same on the MERGE-BASE image), not the element read |

## Focused evidence

- `BUK_VERIFY=shadow-assert`, filter ContractScheduleTests | corpus carried-loan, replace-span, r5-replace, c4b-,
  bp-r211, bp-r238, bp-r254, bp-r264, derived, fr1-generic, stringmap, fr04 | Category=Architecture: 288/290
  (`.buk/test-results/da45c6b6cc8942c2b440b72b703f7373/k3nig_NULLPTRXDE_2026-10-24_02_07_21_net10.0.trx`). The two
  failures are pre-existing on the integration line, not C4b:
  - `ImportFactsTests.T2.1 ... carried-loan-stated-retention-no-store`: the `Buk.Std.Kernel.bki#payload` hash
    `f79754d7...`; the integration worktree's own run (00:14, without C4b) produces the same actual hash, so it is
    the CO-INT golden recapture (CO-R60 note), not a C4b delta.
  - `derived-write joins stay bounded ... (closures, 6, storage)`: 60 s bound under 12 test threads; it fails the
    same way in the integration and C4 worktrees, passes alone here (39.6 s); warm compile of the probe base 3 s vs
    head 5 s, closures-10 base 61 s vs head 63 s (both hit the located derived-write-work capacity).
- `test -Slice architecture`: 192/192 (`.buk/test-results/e09ede2c111b4dc3877d69c9295c22ad/...`).
- After the FactProducerGate refactor of the two `exempt` reads (ac9fc8ccd, behavior-preserving), the focused
  selection again with FactProducerGate and `DisplayName~replace`: 395/396 under shadow-assert, the one failure the
  T2.1 golden above (`.buk/test-results/442f1aa21d494754ab4c95d7d818b50d/k3nig_NULLPTRXDE_2026-10-24_04_02_13_net10.0.trx`). Its actual Kernel payload hash is still `f79754d7...`, the integration's.
- The two known-failure marks of `bm-hand` (`g1c/ie40-scope-fail-span-{escape,read-after}`, IE-40) are existing marks; C4b does not touch `g1c/` and both still fail as marked (not stale).
- `check`: truth, architecture, test-evidence (34/34), locks and scalars pass; `git diff --check 3cf422e1c HEAD`
  flags only blank lines at EOF in `roadmap/assessments/borrow-closeout-002/gates/batch-{1,2,3}.md`, which came in
  with the MERGE-BASE of the integration, not from C4b.

- Corpus under `BUK_VERIFY=shadow-assert` (`test -Filter Category=Corpus`, heavy): 6043/6043 passed
  (`.buk/test-results/99b6b2bcb7a34967809840712e52b60f/k3nig_NULLPTRXDE_2026-10-24_06_43_11_net10.0.trx`).

## Borrow-matrix sample (heavy, once)

- `test -Filter Category=BorrowMatrixSample` was aborted twice by the harness's 20-minute blame-hang timeout
  (`.buk/test-results/8c2323cba3c845cd8c2b7e9e7d3a990a`, shadow-assert; `.buk/test-results/10716b46636a4e04b2f280a7fa0a0ef3`,
  Production) while the machine ran other members' heavy runs: trivial hand-written cases took 80-150 s in the four
  shards (about 1 s alone). No shard completed, so no test verdict. Its plan (3233 cases: 2786 hand-written, 314
  generated, 133 audit store) is covered instead by the tool, oracle builds, this head:
  - every hand-written directory outside `audit/`: 2786 cases, ok 2782, unsupported 2, known-failure 2, 0 internal
    error or wrong code (`.buk/c4b/runs/bm-hand/`, 7.8 min);
  - the sample's generated programs (`pairs`, seeded `sample`) and `tests/borrow-matrix/audit`: 832 cases, ok 778,
    unsupported 54 (the audit's snapshot-only probes), 0 bad (`.buk/c4b/runs/bm-gen/`);
  - the aborted shard run itself had recorded 1913 outcomes, every one accepted or rejected (no internal error).
