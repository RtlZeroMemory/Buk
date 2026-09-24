# Analyses and Proof Facts

This document owns proof families, representation, freshness, invalidation,
and permitted backend consequences.

Analyses derive ranges/bounds, overflow, provenance/alias, alignment/nonnull,
read/write, capture/escape, storage identity, cleanup state, cold paths, and
execution/suspension disposition.
Vector legality adds canonical iteration domains, per-access bounds,
disjointness, backing generation, loop-carried dependence absence, logical-lane
legality, target capabilities, and dominating runtime-feature guards.

Each proof identifies exact subjects, producer, MIR generation, CFG
dependencies, storage generation, and scope. Sources include guards/dominance,
canonical loops, verified ownership/borrowing, disjoint places/ranges, concrete
storage, resolved calls/effects, typed failure, and explicit profile data.
Names and pointer-like shapes are not proof.

CFG rewrites, storage mutation, call replacement, transfer, unsafe escape,
foreign calls, suspension crossing, and target changes invalidate affected
facts unless preservation is proven.

Fresh proofs may authorize nonnull, inbounds, nsw/nuw, scoped alias/write,
readonly, alias scopes, range simplification, and cold marking. Shared
immutability never implies noalias by itself. LLVM verification creates no Buk
proof.

Every family has proof-present, absent, stale, and contradictory tests. Unsafe,
FFI, async, and storage invalidation prove facts are dropped at boundaries.

Foreign assertions never arise from names or LLVM attributes. Nullability,
extent, alignment, provenance, noalias, retention, ownership, and thread policy
require current treaty/solver facts. Error capture and packed access invalidate
reorder/alignment assumptions unless preservation is proved.
Vector/ISA plans also become stale on CFG, target/profile, call-graph, feature
policy, lane/mode, or fallback changes. Alignment assertions prove alignment
only; span shape never proves disjointness.

Concurrency proof families include child-scope lifetime, capture crossing,
partition/disjoint access, synchronized capability, guard ownership/release,
NoSuspend liveness, channel/permit transfer, atomic happens-before and order,
lock identity/order, deadline domain, and parallel partition/drain. CFG,
storage/backing, call/import summary, scope/join, lock generation, cancellation
state, target atomic plan, executor/capacity, or reduction changes invalidate
the affected fact. Optimizers consume these verifier-owned facts and never
infer them from names or source order.

## LLVM fact admission

This is the accepted emission contract, not a claim that all producers or
attributes are implemented. Each emitted fact belongs in the verified Codegen
plan with exact physical subjects, active lifetime and transitive dependencies.
LLVM verification checks IR structure, not the truth of these promises.

| Requested consequence | Required proof; insufficient shortcut |
| --- | --- |
| Memory read/write classification | Actual accesses through arguments, environments, globals, runtime state and calls. A pure accessor can read memory; pure does not mean memory(none). Classify physical accesses after ABI lowering. |
| nofree | No relevant transitive deallocation of pre-existing storage. Buk noalloc permits ordinary reclaim, so it is insufficient. Include implicit StorageReclaim and selected cleanup. |
| nosync | No prohibited transitive synchronization/observable communication, including audited foreign/runtime operations. Direct and nonblocking alone are insufficient. |
| willreturn / norecurse | Actual termination/call-graph facts with unknown/indirect callbacks handled. No Panic, no Trap or no syntactic self-call is insufficient. |
| nounwind / noreturn | Actual planned machine exits. Source Panic may machine-return a carrier; a source Never success can still machine-return failure. Foreign containment is separate from an assumed attribute. |
| speculatable | The operation remains valid and observationally equivalent at the new execution point, including memory/preconditions, termination, FP behavior and hidden runtime work. Do not derive it from an effect-name conjunction. |
| readonly/writeonly, capture restriction | Exact physical pointer access and escape/retention/returned-backing behavior. Look does not prohibit mutation through every reachable synchronized capability or prevent a result from retaining a view. |
| Parameter or scoped noalias | Complete applicable access footprints and lifetime, including reborrow, copied external backing, capture and foreign access. Shared immutability or Change/Take spelling alone does not prove the contract. |
| nonnull, align, dereferenceable, defined values | Each requires its own valid representation/extent/initialization proof. Empty/ZST sentinels can be non-dereferenceable. Inactive payloads and pointer-containing aggregates do not justify blanket attributes on every field. |
| range | The actual encoded value set, exact width and subject. Sparse represented enums, flags combinations and arbitrary usize values are not bounded by case count or signed pointer maximum. |
| inbounds and nsw/nuw | Object provenance/extent and exact signed/unsigned arithmetic proof respectively. A span shape or count bound alone does not establish scaled offset safety. |
| Branch frequency / cold layout | Observed profile or explicitly identified heuristic. Typed failure and ordinary cleanup need not be rare; hints supply no legality proof. |

Facts for a successful check remain local to dominated paths with the same
subject and generation; joins, mutations and unknown calls may remove them.
Duplicating/inlining/unrolling scoped alias facts preserves their declaration
and iteration lifetime, not just their metadata IDs. Lifetime markers must not
retire storage required by retained results or foreign callbacks.

Use actual object limits and authenticated guards for integer/extent proofs.
Never infer a maximum logical count from a presumed 47/48-bit user address
space, physical RAM, or a target triple. Count times stride and base plus offset
have separate obligations; ZST logical extent is not its physical byte extent.

Nominal TypeId inequality and absence of a local unsafe instruction do not
establish a type-based alias law. Imported pointers, overlapping subobjects and
audited reinterpretation must obey a coherent boundary model before TBAA can be
considered. Prefer existing place/allocation/disjointness proofs; TBAA needs a
separate soundness audit and measured benefit. No new strict-aliasing source law
is implied here.

The [assessment](../roadmap/history/fable-performance-reassessment-2026-09-16.md)
contains concrete counterexamples and pinned LLVM references. Each implemented
mapping requires present, absent, stale, contradictory and forged cases at its
owning boundary, plus native semantic evidence under optimization.
