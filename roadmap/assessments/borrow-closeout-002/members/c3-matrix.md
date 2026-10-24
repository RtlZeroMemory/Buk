# BORROW-CLOSEOUT-002 C3 completion matrix (template part flow, PLACES S2)

Writer C3-1, branch `slice/borrow-closeout-002-c3-001`, base `3cf422e1c`, MERGE-BASE integration
`dddb21eef` (1ca2b74e3). Rulings: BP-R221/BP-R222 (S2 is NEW: a value-flow pass over template
bodies), BP-R236 (provenance invariant, not a shape list), BP-R233 (relaxation reruns), CO-R67 (GO
with constraints 1-6). Design: `closeout/designs/places-survivors.md` (S2).

## Mechanism
- Owner: `src/Buk.Mir/MirTemplateResultFlow.fs` (`partFlows`, `narrow`, `complete`), called only from
  `MirSummaryScheduler.applicationRelations` through `completedReading`'s `narrow` argument (the
  failure reading, stated facts and `signatureCeiling` pass `id`). A split reading takes
  `BodylessReading.partBound` (bodyBound with the whole-result widening applied within each
  top-level part, so each part's atoms sit on its part root); an unsplit one keeps `bodyBound`.
  Per-part backing completion and the per-template whole-reading fallback (CO-R165) are stated in
  the wave-8 fix round below and in `designs/c3-template-part-flow.md`.
- Provenance invariant (one sentence): a parameter's value reaches a result part only through an
  operation the pass follows (copy, move, pass, field, payload, product, unary), or through an
  operation it does not model (call, invoke, non-arithmetic binary such as PointerWrite,
  ViewReplace and GetMut, field store, cleanup, await, closure), which joins every operand into
  one shared pool that every exposed local and every unmodeled result reads; a local is exposed
  wherever its place is lent, by address or exclusively (a mutable span of it), so a write
  through a derived view reaches the local it was lent from.
- Upper-bound invariant (rev-c3-2 F1): a split contract's shared/backing atoms sit on part
  roots, because body inference names a value carried into a part at the place that value
  occupies (the whole part or a sub-part), never at a signature leaf below it; a leaf atom
  (`Result.1.S`) does not cover an inferred whole-part atom (`Result.1`).
- Split only when every return exit returns a product literal of the template's result type
  (directly, or through one once-defined, never field-stored, never exposed local); a sum is
  never split; otherwise EL1's whole reading stays. Template `.bki` facts are unchanged; only
  application contracts narrow.
- Deviation recorded (design S2 point 5): `Give2[Holder, Holder]` is precise, because the flow
  comes from the body, not from parametricity.
- Defence in depth (CO-R67 1): the instance's export check `BorrowExports.verifyResultContract`
  compares each materialized application's body with its (narrowed) contract in the SemanticGeneric
  export verification, which runs in every mode including Production (MIR062 in-source, SEM358 for
  an Explicit capsule application); the Instantiated verifier re-verifies in Paranoid/Shadow
  (corrected in the rev-c3-2 fix round: Production builds do reach MIR062). Test
  `SummaryProductionTests.an application splits a product result per part and a mis-split contract is
  rejected` asserts the narrowed parts and that a contract with the parts' sources swapped is
  rejected with MIR062.
- Cache (CO-R67 3, architecture): one result per template body in a module-level `ConditionalWeakTable` keyed
  weakly on the immutable block list; the stored value is checked against every other input the
  computation reads (catalog by reference, result type, parameters, receiver flag), so no product
  outlives its body and the weak key alone never decides a hit.
- Determinism (CO-R67 3): the fixed point walks blocks and instructions in body order and exposed
  locals in LocalId order; every fact is a set union (order-independent).

## Rows
| Row | Verdict | Committed cases | Executed |
| --- | --- | --- | --- |
| `precision/tests/corpus/fail/relation-completion/parametric-tuple-swap-part-coarse.buk` | closed (NEW, implemented): moved to `tests/corpus/run/relation-completion/` | same file, run 42 | 42 Production, shadow-assert and oracle build (probe runs); corpus shadow-assert pass |
| `precision/tests/corpus/fail/relation-completion/parametric-tuple-swap-fresh-part-coarse.buk` | closed (NEW, implemented): moved to run | same file, run 42 | 42 Production, shadow-assert and oracle build (probe runs); corpus shadow-assert pass |
| `precision/tests/corpus/fail/relation-completion/parametric-method-part-coarse.buk` | closed (NEW, implemented): moved to run | same file, run 42 | 42 Production, shadow-assert and oracle build (probe runs); corpus shadow-assert pass |

## Cases
- Run pins (SEM202 before, 42 after in Production, shadow-assert and an oracle build):
  `tests/corpus/run/borrow-closeout/c3-v-{swap-part,swap-fresh,method-part,same-type,via-id,via-local}-valid.buk`
  and the three moved rows. Rev-c3-2 F1 shapes (MIR062 before the fix, 42 after):
  `c3-v-{array3-inline,array3-vialocal,array2-vialocal,nested-part}-valid.buk` (a returned `[T; 1]`
  part inline, via a local in a 3-product and in a 2-product, and a nested product part).
- Fail pins (SEM202 before and after): `tests/corpus/fail/borrow-closeout/c3-x-{swap-dying-part,swap-read-a,
  same-type-dying,method-dying,cross-call,callable-part,store-then,via-id-dying,loop-dying}.buk` (`callable-part`: the
  design's callable twin `f(take a, take b)` inside a split product); named precision limits `c3-x-callable-forward.buk`,
  `c3-x-outer-coarse.buk` (a template forwarding another application's result) and `c3-x-sum-unsplit.buk`
  (a sum result). The six `fail/relation-completion/parametric-*-outlived` twins stay SEM202.
  Rev-c3-2 F1 dying twins: `c3-x-{array-part-dying,nested-part-dying}.buk` (SEM202).
- Source-free pairs `tests/borrow-matrix/closeout-c3/` (lib.buk templates imported by main.buk):
  `sf-{swap-part,swap-fresh,method-part,via-id,same-type}-valid` accept 42, `sf-{swap-read-a,method-dying,store-then}`
  reject SEM202; the same verdict in `source-path` and `published-artifact`, Production and shadow-assert, oracle
  builds (`.buk/c3/matrix/sf1-*`: 32 ok + 2 pre-existing unsupported of `relation-completion`, Box admission).
  Rev-c3-2 F1 shapes: `sf-{array3,nested}-valid` accept 42 (SEM358 before the fix),
  `sf-{array-part,nested-part}-dying` reject SEM202, in both library modes.
- Probe-only (not pinned): `SwapC` concrete swap runs 42 before and after; a loop of long-lived parts runs 42 before
  and after. Fallible axis unreachable: a fallible template taking open values by `take` is SEM174 (no disposition).

## Evidence
- BP-R233: the PLACES S2 probe set (the ten `relation-completion/parametric-*` cells), `tests/borrow-matrix/places`
  and `tests/borrow-matrix/relation-completion` rerun with the cross product {swap, method, helper call, local
  product, call-produced part, view write, forwarding, sum, loop, same type} x {live part, dying part} x {in-source,
  source-free}: no verdict other than the rows' flips moved. Correction (rev-c3-2 F3): that cross
  product did not include a *returned* fixed-array part `[T; 1]` or a returned nested product part;
  on `c92327055` those shapes moved (base 42 to MIR062 in-source, SEM358 source-free). The fix round
  below adds them as pins and reruns the reviewer's probe sets.
- Forged test: `SummaryProductionTests.an application splits a product result per part and a mis-split contract is
  rejected` (shadow-assert 1/1).
- Focused under shadow-assert after the cache fix (SummaryProductionTests, relation-completion, c3 corpus): 102/102,
  TRX `.buk/test-results/2b7fc05dd73c46209ce5646c20d8574b/k3nig_NULLPTRXDE_2026-10-24_01_09_42_net10.0.trx`.
- Corpus shadow run (`Category=Corpus|BorrowParityTests|SummaryProductionTests`, shadow-assert, before the
  behaviour-preserving cache fix): 6088/6088, TRX
  `.buk/test-results/738f54b14d1c49e2b1497850830f78a9/k3nig_NULLPTRXDE_2026-10-23_23_26_31_net10.0.trx`.
- Determinism: `bukc explain borrow --json` of five probes identical across BUK_JOBS 1, 8, 1 (`.buk/c3/det.py`).
- Performance: the first sample run (blame-aborted at 20 min, 1580/3239 cases, 0 verdict diffs against C6's run)
  showed per-application recomputation (g12/generic-list-closure-dropped 1.7 s -> 259 s); fixed in 6a71014de
  (syntactic precheck, one cached result per template body): 5.7 s under load.
- Borrow-matrix sample (`Category=BorrowMatrixSample`, shadow-assert, after the cache fix): 4/4 shards, TRX
  `.buk/test-results/00c00aa2949840db8b72e2c41a5799cb/k3nig_NULLPTRXDE_2026-10-24_04_35_50_net10.0.trx`. The two
  earlier runs were aborted by the 20-minute blame limit under machine load (heavy slot waits of 29-55 min);
  their 1580 and 1669 completed cases show 0 verdict differences from C6's sample run. An A/B with the pass
  switched off by a temporary local switch (never committed) timed g1b/named-work-n-parent-local and
  g12/generic-list-closure-dropped equally (28-31 s off, 26-27 s on, one job): the remaining slowness is load.
- Output goldens: the ten golden families of the integration's wave-5 record plus ExplainBorrowGolden and
  MaterializationParity, shadow-assert: 313/392, TRX
  `.buk/test-results/18a039bdf8f24fb88cc2a7ff050ce35f/k3nig_NULLPTRXDE_2026-10-24_03_20_49_net10.0.trx`. The 79
  failures are by name exactly the integration's C6 set (`e24232bd...` TRX); 76 have identical messages. Three
  differ, and the pass-off A/B (TRX `.buk/test-results/5d2fd7e7fae0484e830fc0807c84a87c/`) reproduces the
  integration's values for all three, so these moves are C3's (precision only, no verdict): for
  `run/qualification/borrowed-iterator-storage` (Std `Filter`/`Map` adapters return struct literals, so their
  application contracts now split per field) the DeferPlanParity Primitive MIR fingerprint, the
  SpecializationResidual Specialized MIR, and the SealedShapeParity rows `t1-6/...` and `t3-2/...`. No `.bki`,
  ImportFacts, object, LLVM or diagnostics row moves. All go to CO-INT's single BP-R150 re-capture.

## Fix round rev-c3-2 r1 (writer C3-2)
- F1 [P1] fixed at the producers, two defects: (a) `BodylessReading.partBound` now widens within
  each top-level part (`widenedToParts`, same precondition as `widenedToResult`), so a split
  contract's atoms sit on part roots and cover the whole-part/sub-part atoms body inference states
  (upper-bound invariant above); a contract the precondition excludes keeps `bodyBound`'s paths
  exactly, so no verdict is coarser than the unsplit reading. (b) The flow pass now exposes a
  local wherever its place is lent exclusively or mutated (MirOperation loan table, e.g.
  `MirFixedArrayAsMutableSpan`), not only on `MirBorrowPlace`: a template returning an array it
  wrote through a mutable span (`PutG` shape) previously dropped the written parameter from that
  part's sources (declared `Result.0 <- {z}`, inferred `{x, z}`), which the cross-check caught
  fail-closed as MIR062. MIR062 itself is untouched (CO-R29).
- F1 evidence: the four new run pins fail MIR062 on `c92327055` and run 42 after (Production and
  oracle); reviewer probes `h2n`, `r12`, `r13`, `v2` (plus `v1`, `r14`) run 42 native and oracle;
  the invalid sibling `h2-arr-generic` is SEM351 at `main.buk:17:5` again (base verdict), not an
  ICE. Source-free `sf-{array3,nested}-valid` accept and `sf-{array-part,nested-part}-dying`
  reject SEM202 in both library modes (borrow-matrix run over `closeout-c3`: ok 12/12,
  `.buk/rev/sf-run/report.md`).
- BP-R233 rerun: all 32 reviewer in-source probes (rev-c3-2 set) plus my `h2a/h2b/h2c` variants,
  Production, and every accepted cell in an oracle build: verdicts identical to the base table in
  rev-c3-2 r1 except the five F1 cells above moving to their base verdicts. Focused selection
  (SummaryProductionTests, relation-completion, c3 corpus) under shadow-assert: 110/110, TRX
  `.buk/test-results/8b12d5dcdf9a42e89c6289c39856b251/`; the ten `c3-v-*` cells and the three rows
  run 42 in an oracle build (13/13, TRX `.buk/test-results/5687f163531341a195c43eeadd094b74/`).
- F3 [P2]: pins added as listed under Cases; the BP-R233 sentence above is corrected.
- F4 [P3]: the cache's stored value now carries and checks `Parameters` and `HasReceiver`
  (every input `computePartFlows`/`returnsProductLiterals` read is in the key or the check).
- F5 [P3]: the cross-check statements in this matrix and in `c3-template-part-flow.md` now state
  the SemanticGeneric stage (all modes, Production included) and the Paranoid/Shadow Instantiated
  re-verification; `compiler/borrow-solver.md` states the per-part widening.
- Discovered, pre-existing on base `1ca2b74e3`, not a C3 verdict move (for the coordinator's
  disposition, like F2): a template that returns the element a `Replace` moved out of a template
  local as a result part (`PutG` returning `old`) makes instance inference `Undescribed`, so both
  compilers ICE MIR062 "inference failed" on a valid program (my probes `h2a`/`h2b`, reviewer's
  `h2v-arr-generic-valid`; identical function and message on base and candidate, verified by
  A/B). Not pinned: the expected verdict needs its owner's ruling.
- Goldens: the per-part widening changes split contracts' atom paths (leaf to part root), so the
  four C3 golden rows recorded above move again in value (same rows/families); CO-INT re-capture
  takes the new values.
- `check` after the fix round: every step PASS (grants, truth, architecture, test-evidence 34,
  lock-check, scalars, fantomas) except the same inherited `git diff --check 3cf422e1c HEAD`
  failure on `gates/batch-{1,2,3}.md` recorded below; `git diff --check` on this round's diff is
  clean and the 24 c3 corpus pins pass after formatting (TRX
  `.buk/test-results/29b4182763c34b45ad922688f1a4b45a/`).

## CO-R165 wave-8 fix round (writer C3-3)
- Defect (wave-8 reds, CO-R162): `described-exit-beside-callable-result-generic-valid` and matrix
  `sf-container-pull-callable-valid` falsely rejected SEM358 at the `Pull` return; the escape twin
  reported SEM358 there instead of its pinned SEM351. Confirmed mechanism (temporary prints in
  `BorrowExports.verifyResultContract` and `MirSummaryScheduler.narrowParts`, removed after): body
  inference states `BackedBy(Result.Value <- make)`; the EL1 completion emits no `Value` atom at
  all (EL1 describes only borrowed paths, and `Resource` has none), so the split contract stated
  nothing for that part. The unsplit reading covered it only because `widenedToResult` merged a
  sibling part's backing sources into a whole-result `BackedBy`. The per-part flows were already
  exact (`Value={make}`, `Label={receiver}`); widening a flow cannot fix a missing atom, so the
  coordinator ruled option P (CO-R165) over candidate A (flow widening, a no-op here) and B
  (no split beside a callable call).
- Fix (option P): `MirTemplateResultFlow.complete` runs `narrow`, then for each part whose
  substituted type is allocation-backed, whose flow is non-empty and which has no atom at or
  below it, adds `BackedBy(Result.<part> <- the EL1 sources whose root lies in the part's flow)`,
  sources from the same owner `completedReading` uses (`BorrowClassifier.parameterSources`): a
  subset of the unsplit reading's sources on a finer target, never coarser than unsplit, never a
  second source rule. `applicationRelations` classifies each part by its substituted type and
  falls back to the whole-result reading per template when a part cannot be stated exactly (type
  does not resolve or is still open, allocation-backed part with empty flow, or unknown EL1
  sources while a part may need them). `BorrowExports.statedCovers` stays the backstop: an
  understated part still fails SEM358.
- Cases: the generic valid/escape pair is C2's (valid runs 42 again; escape keeps its pinned
  SEM351 @116:9, no re-pin). Direct-call variant of the same gap, pinned new:
  `tests/corpus/run/borrow-closeout/described-exit-beside-direct-call-result-generic-valid.buk`
  (SEM358 at the `PullDirect` return before the fix, 42 after) and
  `tests/corpus/fail/borrow-closeout/described-exit-beside-direct-call-result-generic-escape.buk`
  (SEM351 @64:9).
- Evidence (`.buk/rev/` logs): regression-before on this tree: described-exit family 10/12 and
  `sf-container-pull-callable-valid` false-rejection SEM358 (`repro162.log`); direct-call probe
  SEM358 before, 42 native + oracle + shadow after (`fix1.log`). After the fix: described-exit
  family 17/17 in Production, shadow-assert and oracle builds (`ev1.log`, TRX
  `.buk/test-results/2b3ce286212741fb91a4519ebc6836a2/`, `0edec7896963417ca6d3ec19c488e0a9/`,
  `c6b9f8d32333405180132dc741c52ae3/`); `sf-container-pull-callable` ok 2/2 both library modes,
  native (`sf165/`) and oracle (`sf165-oracle/`); borrow-matrix `closeout-b` ok 28/28 and
  `closeout-c3` ok 12/12 (`mx165-b/`, `mx165-c3/`); C3 focused selection (focused.ps1) 109/110 —
  the one failure is `SummaryProductionTests.an exhausted read-only component ... stays
  Unavailable`, the wave-8 red CO-R162 assigned to C4b, pre-existing on this MERGE-BASE and
  unreachable from this diff (no template application in that test body); rev-c3-2 probe sets
  (allprobes.ps1, prod + oracle) compared row by row against the previous writer's probe logs
  (`baseline-fe15.txt` vs `candidate-165.txt`): zero verdict moves (`ev2.log`).
- `check`: truth PASS, build PASS, lock-check PASS, scalars PASS, this diff's `git diff --check`
  clean; Fantomas stops on `src/Buk.Mir/BorrowExports.fs` and the ArchitectureGate selection is
  32/34 (`BorrowIssue.fs` catch-all ratchet, `MirBorrow.fs collectBoundaryLoans` size ratchet),
  all in files byte-identical to the MERGE-BASE `80ad38964` (inherited through the merge, not
  C3 paths; left for CO-INT's freeze formatting rather than touched here). `git diff --check
  3cf422e1c HEAD` fails only on `development/decision-log.md` (blank line at EOF, inherited).

## Records for CO-INT
- CO-R165: split application contracts may gain a part `BackedBy` atom where EL1 stated none, so
  golden rows in the same families as the four C3 rows below may move in value at the single
  re-capture (not measured in this round; no verdict moves in the sets above).
- Census: the three rows move from `tests/corpus/fail/relation-completion/` to `tests/corpus/run/relation-completion/`
  (same file names), verdict NEW implemented; apply by script.
- Golden re-capture adds the four C3 rows above (attributed by the pass-off A/B).
- After the callable twins (prelude grew, pins regenerated): c3 corpus pins + `relation-completion/parametric*`
  under shadow-assert 29/29, TRX `.buk/test-results/c7ec166cf85b48fa94d3f8cde35f4edb/k3nig_NULLPTRXDE_2026-10-24_06_43_31_net10.0.trx`;
  every valid cell and the three rows run 42 in an oracle build.
- `check`: every step PASS except `git diff --check 3cf422e1c HEAD`, which fails only on
  `roadmap/assessments/borrow-closeout-002/gates/batch-{1,2,3}.md` (blank line at EOF), integration records
  inherited through the MERGE-BASE; no C3 path fails it.
