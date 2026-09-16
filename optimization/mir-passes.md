# MIR Passes

This document owns final pass order, phase transitions, pass contracts, and
verification.

    SemanticGeneric verification
      -> target-neutral generic canonicalization
      -> Instantiated
      -> bounded semantic import
      -> devirtualization and specialization
      -> iterator/callable/allocator/execution/failure/cleanup transforms
      -> Specialized
      -> canonical fused loop exposure
      -> range/bounds/dependence/provenance/alignment/overflow analysis
      -> vector opportunity and cost selection
      -> controlled-exit cleanup elaboration (including Panic; excluding Trap)
      -> failure ABI legalization
      -> async state-machine lowering
      -> domain/view primitive legalization
      -> explicit vector/mask/tail legalization
      -> Primitive
      -> proof refresh and Buk-specific scalar simplification
      -> CodegenReady
      -> ABI/layout/runtime planning

Implementation may build substrate early; compiler execution preserves this
information-rich-to-primitive order.

Every pass declares input/output phase, invariant, consumed/preserved/
invalidated proofs, imports/cost budget, deterministic report, and verifier.
It cannot retain a fact after changing its subject/dependencies.
Vector passes additionally declare range, bounds, alias/provenance, alignment,
overflow, loop dependence, lane legality, target, and fallback facts.

Iterator fusion has explicit fire/non-fire tests for error precedence,
cancellation, resource-bearing IntoIter, backing, allocation, and execution.
Provider/HKT/callable specialization must prove identical public contracts and
cannot synthesize hidden allocation or conversion.

Target-neutral work runs once on generic MIR. Concrete layout, allocator,
dispatch, capture, target, and profile wait for specialization.

Primitive legalization makes cleanup, failure, async, domain, view, memory,
and control operations explicit. LLVM is never their first semantic owner.

Buk scalar simplification is limited to proof-enabled transformations and
backend exposure. General scalar optimization remains LLVM work.

`ForeignCallWithErrorCapture` is an ordering barrier against clobbering calls.
Passes preserve or invalidate foreign ownership, retention, callback context,
packed alignment, unsafe origin, and treaty evidence explicitly. They cannot
split adapters into hidden ABI paths or erase required containment.

Concurrency planning follows semantic verification: derive crossing/scope/
lock/atomic/deadline/parallel facts, form typed plans in Specialized MIR,
elaborate platform/runtime operations in Primitive, then verify CodegenReady.
Passes declare preservation or invalidate child disjointness, guard ownership,
lock order, happens-before, atomic order, pending transfer, timeout domain,
parallel partition, reduction order, and drain. No transform hoists ordinary
memory across spawn/join or acquire/release without an applicable proof.

The [generated-program plan](../roadmap/generated-program-performance-plan.md)
adds bounded interval/symbolic-extent analysis at the existing Specialized proof
point, not a second general optimizer. Exact loop domains, guards, conversions,
storage extents and reservation facts may prove no overflow or no bounds failure.
Use finite work budgets; unknown facts keep the checked path.

Loop versioning may use an overflow-safe, non-observing preheader condition to
select a proved fast loop and the original checked fallback. It must not hoist
an observable Panic ahead of prior writes/callbacks, make a zero-trip/early-exit
path fail, or change cleanup order. Common cold blocks merge only equivalent
disposition/diagnostic states, subject to cost; not every failure is cold.

Reports distinguish eliminated checks, required guards/input validation and
residual compiler checks with exact target/profile/body/proof dependencies.
Tooling may gate a measured optimization regression; no `[checkfree]` source or
public compatibility contract is implied by the report. Metadata cloned during
later LLVM transforms must retain the scope/iteration/lifetime of its proof.
