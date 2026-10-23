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
  same-type-dying,method-dying,cross-call,store-then,via-id-dying,loop-dying}.buk`; named precision limits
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
