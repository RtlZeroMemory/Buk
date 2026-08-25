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
