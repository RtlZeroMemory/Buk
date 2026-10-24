# BORROW-CLOSEOUT-002 C3 completion matrix (template part flow, PLACES S2)

Writer C3-1, branch `slice/borrow-closeout-002-c3-001`, base `3cf422e1c`, MERGE-BASE integration
`dddb21eef` (1ca2b74e3). Rulings: BP-R221/BP-R222 (S2 is NEW: a value-flow pass over template
bodies), BP-R236 (provenance invariant, not a shape list), BP-R233 (relaxation reruns), CO-R67 (GO
with constraints 1-6). Design: `closeout/designs/places-survivors.md` (S2).

## Mechanism
- Owner: `src/Buk.Mir/MirTemplateResultFlow.fs` (`partFlows`, `narrow`), called only from
  `MirSummaryScheduler.applicationRelations` through `completedReading`'s `narrow` argument (the
  failure reading, stated facts and `signatureCeiling` pass `id`). A split reading takes
  `BodylessReading.partBound` (bodyBound without the whole-result widening, which would join the
  parts again); an unsplit one keeps `bodyBound`.
- Provenance invariant (one sentence): a parameter's value reaches a result part only through an
  operation the pass follows (copy, move, pass, field, payload, product, unary), or through an
  operation it does not model (call, invoke, non-arithmetic binary such as PointerWrite,
  ViewReplace and GetMut, field store, cleanup, await, closure), which joins every operand into
  one shared pool that every exposed local and every unmodeled result reads.
- Split only when every return exit returns a product literal of the template's result type
  (directly, or through one once-defined, never field-stored, never exposed local); a sum is
  never split; otherwise EL1's whole reading stays. Template `.bki` facts are unchanged; only
  application contracts narrow.
- Deviation recorded (design S2 point 5): `Give2[Holder, Holder]` is precise, because the flow
  comes from the body, not from parametricity.
- Defence in depth (CO-R67 1): the instance's export check `BorrowExports.verifyResultContract`
  compares each materialized application's body with its (narrowed) contract; it runs in the
  Instantiated verifier (Paranoid/Shadow; Production skips it by decision VC1, as for every
  application). Test `SummaryProductionTests.an application splits a product result per part and
  a mis-split contract is rejected` asserts the narrowed parts and that a contract with the parts'
  sources swapped is rejected with MIR062.
- Cache (CO-R67 3, architecture): one result per template body in a module-level `ConditionalWeakTable` keyed
  weakly on the immutable block list; the value is a pure function of (body, catalog by reference, result type), so
  no product outlives its body; the key omits Parameters/HasReceiver because only template functions are read.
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
  and the three moved rows.
- Fail pins (SEM202 before and after): `tests/corpus/fail/borrow-closeout/c3-x-{swap-dying-part,swap-read-a,
  same-type-dying,method-dying,cross-call,callable-part,store-then,via-id-dying,loop-dying}.buk` (`callable-part`: the
  design's callable twin `f(take a, take b)` inside a split product); named precision limits `c3-x-callable-forward.buk`,
  `c3-x-outer-coarse.buk` (a template forwarding another application's result) and `c3-x-sum-unsplit.buk`
  (a sum result). The six `fail/relation-completion/parametric-*-outlived` twins stay SEM202.
- Source-free pairs `tests/borrow-matrix/closeout-c3/` (lib.buk templates imported by main.buk):
  `sf-{swap-part,swap-fresh,method-part,via-id,same-type}-valid` accept 42, `sf-{swap-read-a,method-dying,store-then}`
  reject SEM202; the same verdict in `source-path` and `published-artifact`, Production and shadow-assert, oracle
  builds (`.buk/c3/matrix/sf1-*`: 32 ok + 2 pre-existing unsupported of `relation-completion`, Box admission).
- Probe-only (not pinned): `SwapC` concrete swap runs 42 before and after; a loop of long-lived parts runs 42 before
  and after. Fallible axis unreachable: a fallible template taking open values by `take` is SEM174 (no disposition).

## Evidence
- BP-R233: the PLACES S2 probe set (the ten `relation-completion/parametric-*` cells), `tests/borrow-matrix/places`
  and `tests/borrow-matrix/relation-completion` rerun with the cross product {swap, method, helper call, local
  product, call-produced part, view write, forwarding, sum, loop, same type} x {live part, dying part} x {in-source,
  source-free}: no verdict other than the rows' flips moved.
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

## Records for CO-INT
- Census: the three rows move from `tests/corpus/fail/relation-completion/` to `tests/corpus/run/relation-completion/`
  (same file names), verdict NEW implemented; apply by script.
- Golden re-capture adds the four C3 rows above (attributed by the pass-off A/B).
- After the callable twins (prelude grew, pins regenerated): c3 corpus pins + `relation-completion/parametric*`
  under shadow-assert 29/29, TRX `.buk/test-results/c7ec166cf85b48fa94d3f8cde35f4edb/k3nig_NULLPTRXDE_2026-10-24_06_43_31_net10.0.trx`;
  every valid cell and the three rows run 42 in an oracle build.
- `check`: every step PASS except `git diff --check 3cf422e1c HEAD`, which fails only on
  `roadmap/assessments/borrow-closeout-002/gates/batch-{1,2,3}.md` (blank line at EOF), integration records
  inherited through the MERGE-BASE; no C3 path fails it.

