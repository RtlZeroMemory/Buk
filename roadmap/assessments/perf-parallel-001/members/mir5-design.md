# MIR5 Phase A design note

Base: `2d5e2a3b`; binding order: stable translation, content substitution,
one BUDGET rebase, T5.3, then priced finer-product/scheduling/receipt carries.
This note is a proposal before GO; no implementation or execution is claimed.

1. `MirLocals.fs` / `MirIdentityRename` is the exhaustive MIR rewrite owner.
   Extend its walk to all semantic IDs and retained metadata. Function-local
   locals/blocks keep their existing numbering and identity ownership.
2. Derive dense-to-stable maps from `FunctionKeys`, semantic stable type keys,
   declaration/import owners and structural application content, never counters.
   A product retains its complete stable references and symbolic generated rows.
   Missing keys, unsupported sharing or unmapped references refuse that reuse.
3. `MirLowering.lowerProgram/lowerBody`, `MirSummaryScheduler.contractsProduct`
   and `MirFlowVerification.verifiedFunction` keep the QueryExecutor product route.
   Encode inputs/results through the same total map, translate at current demand,
   and validate complete per-function recorded positive/absent read slices.
4. Positions use `BodyReuse.encode/decode`, with source/body/declaration spans
   supplied at the existing front-end-to-MIR boundary. No second relativizer.
   Request FRONT5's descriptor seam; another body's range cannot be guessed.
5. Extend `MirMaterialization.substituteWithCatalog` with a content-keyed product
   containing a translated result, all generated type/application rows and exact
   work. Canonical publication owns dense IDs; normalization and associated-type
   guards remain invocation-owned unless explicitly captured in complete products.
   R95 transience stays until every shared access has exact replay evidence.
6. `MirSummaryScheduler.produceWithBudgetAndWork` schedules existing SCCs in
   topological waves. Wave tasks read frozen callee/own-SCC inputs and capture
   outputs. The canonical merge updates functions, states, application rows and
   ready conformances in the same semantic sequence as the serial owner.
   Jacobi iterates, empty-dirty passes, ceilings and pass budgets stay exact.
7. `MirVerification.verifyScopedWithStructures` prepares program facts once;
   each function task owns borrow logs, substitution, crossing and analysis scratch.
   Catalog-generated rows merge by stable key; no shared mutable verifier context.
8. `MirAdmission` retains typed transitions/authority; `MirPhaseChain` retains
   registered endomorphic passes, Paranoid hooks and SCC input/output reading.
   Prepare shared transform facts once, run function tasks, merge in input order.
9. `MirTransforms.instantiateWithWork` / `MirMaterialization` keep one iterative
   worklist. Stable application requests merge/sort per round; the owning merge
   decides GR1/SEM080 growth and failure precedence canonically.
10. Shared seam needed from BUDGET/GO: scoped budget slot, cancellation and
    re-entrant single-flight execution. QueryExecutor is only used at canonical
    preparation/merge, never from worker threads. Task envelopes carry ordered
    WorkCharge traces, counters, reads/results and terminal errors; replay decides
    capacity and drops later diagnostics exactly where the serial route does.
11. Optional carries preserve their owners: shape before refinement at admission;
    finer products at typed transforms; keyed dedup at receipt replay before any
    cross-target sharing. Receipt representation requires the coordinator seam.
12. Price one-shot transitions and M5 flow/reclaim costs before changing them.
    Retention-only recording may use existing `QueryExecutor.Retained`; required
    work/admission and semantic facts never disappear with recording disabled.
13. Proof: shifted re-commit=fresh, imported/generic/generated/cleanup neighbors,
    fail-closed maps, catalog hit/miss/normalization/cancellation, SCC exhaustion,
    deep chains, aggregate MIR capacity edit/retry/revert, jobs 1/2/8 parity,
    full corpus/sample/native/family/architecture selections and strict numeric.
14. Main risks: hidden environment reads, shared catalog hit-dependent work,
    conformance readiness across waves, structural sharing and source spans.
    No unsafe product becomes retained to meet a counter target.
15. KILL: any jobs-dependent result stops T5.3; two failed total-translation
    approaches stop that task. Preserve failures and price remaining cost.
    A/B N >=5 gives indicative host/M5 deltas; coordinator alone establishes GT5.
