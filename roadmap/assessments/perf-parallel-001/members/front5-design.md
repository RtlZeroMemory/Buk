# FRONT5 Phase A design

12 October 2026 (Asia/Tbilisi), base `2d5e2a3b`; proposals await coordinator GO.
Audience: the front-end maintainer, MIR5 and integration reviewer. No executed evidence yet.
1. **Import bottom layer (NEW).** `SourceFreeCompilationHost.prepareConsumerImports`
   owns current overlay → wire closure → catalog → declarations → generic inventory.
   Extend that preparation's product, keyed by the complete ordered admitted closure,
   cohort, target, compiler and captured root authority. Current admission/authority and
   work checks remain outside lookup. Consumer handles and request state never enter it.
   `ConsumerBinding.bind` → `Binding.bindModuleCore` → `LayerScope` consumes the frozen
   stores as its real bottom layer. Declaration/body writes go to overlays of that layer;
   delete replaced preparation/storage routes; keep no unused ImportLayer façade.
2. **Per-body HIR (REPAIR).** `CompilationDriver.hirLowered`/`hirVerified` currently
   call whole-program `HirLowering.lower`/`HirVerification.verifyCore`.
   Lowering consumes final callee effects, unsafe sites, generated/imported applications;
   those facts finish after `BinderNodes.ordinaryBodies`. Propose dependent body-kind
   HIR queries after these fact producers, with one program preparation/check boundary.
   `HirVerification` remains the sole constructor of admitted HIR; no body self-admission.
   Query validity records stable body × product-kind reads. `BodyReuse.encode/decode`
   remains the sole position owner; total identity translation refuses unmapped values.
3. **Fine dependencies (REPAIR).** `BinderNodes.demandBody`/`BodyReuse.layerFingerprint`
   currently bind the complete layer. Record observed name/member answers (present/absent),
   candidate buckets, constants, callee signatures and consumed generic bodies at read APIs.
   Resolve frozen IDs by their existing stable owners, including `FunctionKeys`, on replay;
   ranges in edited headers need declared-owner coordinates, not an unchanged-layer guess.
   Keep the fresh comparator and unsupported-shape miss accounting; retire broad validity
   only when the complete behavioral/negative/boundary read matrix is exact.
4. **Heap (REPAIR).** `LibraryCompilationMemo.retain` copies physical object/receipt arrays;
   its Products LRU and workspace completion own retention. R125's warming explanation
   is a hypothesis. Census product payloads, work recipes, admissions and query backing on
   the actual 50k/50-cycle workload first; repair the attributed representation/owner.
   Preserve product capacity 64, workspace capacity 4, exact physical hits and cleanup.
   Repeat the original ≤5% post-cycle-10 gate and beyond-capacity/failure/cancel neighbors.
5. **Parallel Body (REPAIR, after BUDGET rebase).** `ordinaryBodies` creates one frozen
   declaration snapshot. Each body receives an isolated LayerScope/store overlay, cursor,
   diagnostics, module facts, constant budget and work recorder; no shared mutable catalog.
   The scheduler uses the process WorkerBudget at every jobs value. Results occupy canonical
   body slots. `replayCommit`/`BoundRewrite`/`ValueRewrite` form the existing sole commit:
   merge touch-order IDs, writes, local/cleanup cursors, facts and diagnostics in body order.
   Only that merge touches QueryExecutor; replay captured ordered work there so the first
   crossing, phase owner and accepted diagnostic prefix match serial (R11/R123, DS1).
   Re-entrant single-flight demands run on the waiting worker; cycles remain current failures.
   Worker HIR verification gets its own `HirCallSummaryOracle`. Scheduling stays iterative.
6. **Remaining repairs.** Price lazy touches/claims and one-shot parse/bind/HIR overhead;
   retention-only capture/keys/logs are gated on `QueryExecutor.Retained`. Transient parallel
   merge data is owned by the request, not retained query machinery. Handle sharing extends
   the existing total rewriter only after shifted re-commit proof; otherwise price the miss.
7. **Shared contracts.** GO must name WorkerBudget acquire/run/re-entrancy/cancel API and
   the work recorder → canonical merge → single-flight API/owner shared with MIR5.
   Coordinate CompilationDriver/Query edits by owning functions, not concurrent file copies;
   keep MIR5's use of `BodyReuse.encode/decode` and the checked HIR boundary explicit.
8. **Risks/KILL.** Shared imported or lazy completion state, constant-budget history,
   header-range/identity shifts and after-failure partial writes can invalidate isolated binds.
   Preserve failed hypotheses: any jobs-dependent outcome stops T5.2; two failed exact-carry
   approaches stop that task. Soundness defects get owning repairs before clearance.
9. **Pricing/proof.** After GO, private stores and the heavy wrapper: parent/candidate phase,
   allocation and replay counters; indicative interleaved A/B N≥5; original heap protocol.
   Jobs 1/2/8 across bsum, 50k and corpus, exact capacity/deep-demand/failed-publication cases,
   existing BodyReplay/BodyReuse/Query/Host suites, numeric policy, full diagnostics, M5,
   architecture, FactProducerGate, PerfParity and check. INT owns combined S3 and quiet gates.
