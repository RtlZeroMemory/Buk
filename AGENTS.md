# Buk Agent Guide

CORE-ARCH-001 follows the [parallel execution plan](roadmap/compiler-modularization/parallel-execution-plan.md).
The user authorizes private implementation workers under ignored
`.buk/parallel-refactor/`; root remains the sole tracked integration writer
and harness publisher. R02–R11 ordering governs integration and qualification,
while independent private implementation may overlap. Formal reviewers remain
independent and read-only. Group coherent owner migrations before focused checks;
retain exactly the A/B/C publication gates and keep supervision off.

## CORE-ARCH-001 execution policy — 9 September 2026

Exactly three remaining formal review/S3/publication batches govern this goal:
A completes remaining R02 frontend/body binding, then R03 HIR; B completes
R04 raw MIR/borrow, R05 MIR admission, R06 projection, then R07 imports/services;
C completes R08 Codegen plans, R09 LLVM, R10 semantic recovery removal and R11
documentation/qualification. R00/R01 and published R02a1/R02a2 stay closed.
Preserve the uncommitted AtomicBinding candidate in Batch A in the saved checkout.
R02–R11 and their helper substeps are internal architecture milestones, not
individual release units. This policy supersedes older per-sub-slice schedules.

Implement the whole batch before at least three independent read-only reports;
fix findings with targeted rereview, run one matching terminal S3, and publish
through the harness. During implementation use builds and focused existing
regressions; reserve the full suite/verifier/native tower for the batch gate.
No routine preview review, full tower, S3, commit or push per helper or stage.
Failed checks still require repair. Keep one tracked writer, eight assemblies and the
ratified architecture. Continue A → B → C autonomously, then stop without starting
deferred features, another tracked writer or supervision automations.

Read `status/project-state.json`, `status/compiler-architecture.json`, the
relevant language/Std capability ledger, `roadmap/roadmap.md`, the development
workflow/validation/F# standards, and the canonical semantic/compiler owners
for the active `/goal`.

When writing, reviewing, generating, or designing repository-owned Buk source,
Std, Runtime, dogfood, examples, or public Buk APIs, also read and apply
[Buk source code standards](development/buk-code-standards.md). Language owners
define semantics; the source standard defines the paved low-ceremony way
first-party Buk uses them. Native fixed-array or bounded contiguous-storage work
must also read [arrays](language/arrays.md); do not reconstruct old Ktulu
`Array[T,N]` semantics or invent a compatibility type.

Std source/API work also applies [Buk Stdlib code standards](development/buk-stdlib-code-standards.md)
and the repository [Buk Stdlib skill](.agents/skills/buk-stdlib/SKILL.md).
Every slice reviewer reads both source standards and acknowledges their exact
hashes in the harness attestation; F# edits additionally require the F# standard.
Std numeric literals belong only in meaningful named const initializers. The later
CORE-CONST-001 and STD-MODERN-001 feature work completes missing const admission
and migrates the entire implemented Stdlib; the active CORE-ARCH-001 goal stops
after refactor/documentation qualification. Adoption alone does not mark existing
numeric debt compliant.

The final post-Phase-5 normal-source target is cemented in
[Normal-Source Ergonomics](language/source-ergonomics.md). Principal closure
capture/parameter authority inference is frozen in
[`roadmap/principal-closure-authority-inference-freeze.md`](roadmap/principal-closure-authority-inference-freeze.md):
keep `change`/`take` visible at real authority-use sites, but do not repeat them
in closure capture lists or closure parameters when body + expected callable
contract have one principal result. Never silently escalate a borrow to
Take/Copy/Clone/Retain/Shared merely to satisfy escape/crossing.

Phase 5/5R are closed checkpoints. Follow current capability evidence and the
ratified [compiler-first order](roadmap/roadmap.md), with rationale in
[the product plan](roadmap/buk-long-term-design-improvements-plan.md).
The [autonomous executor goal](roadmap/autonomous-product-execution-goal.md)
is a series of bounded slices, each reviewed, validated, committed and pushed
before selecting the next. The roadmap and project state own the next slice;
runtime obligations remain incomplete. The restricted-if candidate retains its
human evidence gate.

- Bound each implementation slice and preserve the ratified design. A long-running
  `/goal` continues across published slices without routine confirmation pauses.
- Follow one-owner greenfield law. Delete replacements; never retain
  Legacy/Old/New/V2/Compat paths or alternate parser, binder, HIR, MIR,
  backend, or package routes.
- Use `pwsh ./tools/buk.ps1 ...` as the only repository command entry point.
- Keep F# boring and dependency ordered. Create no empty future projects.
- Write compiler source for its maintainer: each file/module explains what it
  is, what it does, and why/how; difficult code explains its invariant and
  mechanism. Apply the maintainer-documentation section of
  [F# compiler standards](development/fsharp-code-standards.md) in every review.
- Keep binding language-generic inside the active subset: bind modules,
  declarations, signatures, primitive types, and bodies before executable-entry
  policy selects `Main`. IDs come only from their semantic-context owner; no
  numeric ID convention or impossible-state user diagnostic belongs in binding.
- First-party Buk must expose semantic intent, not compiler ceremony. Same-domain
  failure propagates without forwarding catches; ordinary suspension returns the
  semantic result rather than an Operation wrapper; relations, erasure,
  allocation plumbing, cloning, resource machinery, and closure capture
  annotations appear only when their unique semantics are actually required.
- Closure inference uses one principal normalized capture result. Omitted capture
  list means infer; explicit `[]` pins no captures. Omitted closure-parameter mode
  is contextual from the expected callable contract. Explicit capture lists remain
  the power road for pinned Look/Change/Take/Copy choices.
- Native fixed arrays use only `[T; N]`; SmallList is inline/no-spill,
  OwnedArray is fixed runtime length, and List is the growable owner. Prefer
  Span/MutableSpan when exact N is not semantic. Never hide recursive resource
  destruction or allocator fallback inside a fixed/bounded collection.
- After Phase 5R, allocator propagation uses the dedicated StorageDestination
  role (`in: Allocator storage`), not allocator-specific lexical `using`.
  Generic `using` remains for genuine non-storage capabilities. Auxiliary
  allocators are ordinary explicit values and never implicit candidates.
- After Phase 5R, ordinary body-bearing code omits solver-proven relation facts;
  rare bodyless boundaries use the finite source presentation or exact atoms.
  Simple body-bearing custom Iterators normally use state + exact `Next` +
  `conform X to Iterator;`; do not add yield/generator or a second Iterator
  family.
- After Phase 5R, omit generic call arguments only when the principal local
  inference rules prove a unique instantiation. Constraints validate rather than
  perform open-ended candidate search.
- Mutable collection iteration remains `for item in values.Mut()`; do not invent
  `for change` syntax. Iterator materialization remains `.Collect(...)`; do not
  add a free Collect alternate. Storage-only builders remain ordinary owners and
  use `Build` for ownership transfer rather than `use`/`Finish` ceremony.
- Every settled change containing production Buk/Std/Runtime/dogfood source or
  public Buk API work gets an independent read-only **Buk-source ergonomics**
  review using the checklist in the code standard. Avoidable ceremony is a
  confirmed finding, not a stylistic preference.
- Review requests identify local Buk paths, compiler behavior, finite test cases
  and expected results. Follow
  [Neutral Subagent Review Language Policy](development/review-language-policy.md):
  name the exact semantic invariant, phase boundary, malformed-input case,
  ownership/resource transition, performance bound, or source-ergonomics question.
  Keep technical identifiers exact when they are the actual subject.
- `origin/main` is the bootstrap publication boundary. Broad work uses one
  writer and at least three independent read-only reviewer reports, then exactly
  one S3 per settled slice. Required review lenses are collective properties of
  the review set; do not create a single point of failure by permanently tying
  one reviewer identity to one lens. A semantic-consistency reviewer may also
  cover architecture when that is the clearest bounded review; its attestation
  may populate the machine `correctness` lens only if the report actually checks
  the corresponding semantic behavior. Use the harness identity/review/receipt
  and publish routes; do not hand-author successful receipts or skip failed tests.
- Reconcile machine truth only from real implementation and evidence. Deferred
  design remains accepted, and implementation inconvenience never reopens the
  freeze.
