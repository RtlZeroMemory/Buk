# PARTS Phase A design

Scope: [PERF-PARALLEL-001](../../../slices/PERF-PARALLEL-001.md) T5.7/T5.4/T5.5,
in order, at `2d5e2a3b`; proposed for coordinator/LLVM review, with no evidence yet.
1. **Price first.** Use the existing `scale -ViaHost` route with private stores
   and keys, `baseline`/`development`, alternating A/B, N >= 5, on bsum and the
   50k private edit. Record llvm-emit, object bytes, link-execute, CPU and managed
   allocation; keep raw reports under ignored `.buk/`. Defaults stay unchanged.
2. **Plan owner.** Add the sealed `EmissionPlan` after Codegen admission in
   `Buk.Codegen`'s compile order and architecture ledger. Its only producer
   consumes `VerifiedCodegenUnit`, export symbols and provided/required ABI
   anchors. `NativeSymbols.functionTable` remains the symbol-name owner.
3. **Partition order.** Support first, then numeric bucket order; functions
   within a bucket sorted by `FunctionKeys.text` ordinally. Bucket count follows
   plan 10.6, including full repartition at thresholds. S5-R3 fixes the first
   eight FunctionKeys.digest bytes as unsigned big-endian; jobs never enter it.
4. **Physical dependencies.** Each partition binds concrete functions, referenced
   callee ABI, reachable layout/cleanup/runtime facts, native symbols, target,
   profile, leased toolchain identities and plan policy. Stable keys replace
   snapshot-local IDs at this boundary. Do not key an unchanged partition on the
   complete root MIR/ABI, or an edit would invalidate every object; every actual
   read must nevertheless be covered. Support binds its own consumed facts.
5. **Lowering owner.** `LlvmModule.withModuleCore` and `LlvmLowering.emit` consume
   the plan and one partition. `LlvmDeclarations.declareFunctions` declares
   cross-partition functions external; `LlvmFunctions.emitFunctions` emits only
   assigned bodies. Storage, runtime programs, startup, process globals, trap,
   ABI anchors and llvm.used definitions belong to support. Literals and truly
   duplicable helpers retain content/stable names with linkonce_odr/COMDAT.
6. **Cleanup (S5-R11).** Record actual `LlvmCleanup.reclaimValueWith` operations
   per stable content owner. Fresh/cached receipts contribute to the original
   16,384 bound through `EmissionPlan.checkCleanupWork` before any publication.
   Dedup helpers only for identical operation receipts; incomplete early stops
   stay private. No per-partition reset, raised bound or duplicated estimator.
7. **Artifact flow.** Replace `BackendModel`/driver/library product single-object
   fields with ordered partition objects. `NativeBuild` materializes and leases
   that order; `LinkPlan.createManyWithNativeForToolchain` already accepts lists.
   Library receipts authenticate the ordered object set alongside exact .bki
   and work. Replace the path-derived .bki-to-one-object pairing and store wire
   representation together; migrate every caller, inspection path and test.
8. **Budget seam.** Rebase once when ordered onto reviewed BUDGET integration.
   Use its exact API; one context/module per partition, pooled target machine
   per worker, exception-safe disposal. QueryExecutor mutation and counters
   merge only on the caller in plan order. Jobs=1 uses this same route.
9. **Failures.** Result slots have fixed plan indices. Resolve the first error
   only after preceding slots settle; cancel work strictly after the known
   failing prefix, preserving earlier failures and caller cancellation. Cache
   only complete successes; failed/cancelled emission publishes no product.
10. **Store/link.** Add role partition to the existing authenticated store.
    Key order is codegen identity, toolchain leases, policy version (plan 10.6).
    Keep authority brackets, physical-hit policy, work replay and completed-link
    receipts. Remove the production single-module emission route.
11. **Evidence/KILL.** Jobs 1/2/8 x fresh/incremental byte parity; insertion below
    thresholds, edit counters, invalidation matrix, cleanup boundaries, first
    error/cancellation; native/corpus/parity/architecture/numeric-policy/check.
    Price host edits/50k cold LLVM; stop for concurrency corruption, behavioral
    drift or two failed approaches to one invariant.

S5-R6/R7 settle WorkerBudget/capture APIs; S5-R3 fixes buk.native.partition.v1;
S5-R4 permits attributed final golden recapture; S5-R5 requires uncapped jobs
probes via heavy.ps1 -Slots 1. T5.7 is priced; defaults await explicit owner.
