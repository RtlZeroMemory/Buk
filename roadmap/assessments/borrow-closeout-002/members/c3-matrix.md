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
| `precision/tests/corpus/fail/relation-completion/parametric-tuple-swap-part-coarse.buk` | closed (NEW, implemented): moved to `tests/corpus/run/relation-completion/` | same file, run 42 | open |
| `precision/tests/corpus/fail/relation-completion/parametric-tuple-swap-fresh-part-coarse.buk` | closed (NEW, implemented): moved to run | same file, run 42 | open |
| `precision/tests/corpus/fail/relation-completion/parametric-method-part-coarse.buk` | closed (NEW, implemented): moved to run | same file, run 42 | open |

## Evidence
(filled at READY)
