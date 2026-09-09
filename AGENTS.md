# Buk Agent Guide

## Post-refactor product execution — 9 September 2026

CORE-ARCH-001 is complete through Batch C `95206bae` and cleanup `64e8614`.
Its A/B/C migration schedules and stop-after-R11 rule are historical. Preserve
its eight assemblies, semantic ownership, opaque admission, documentation and
FS1182 checks. Never replay the extraction scripts or regenerate the historical
source inventory to accommodate new features.

The owner authorizes [eight substantial publication slices](roadmap/post-refactor-slices.md)
across the roadmap's five product groups, **one fresh Astra Light task per slice**.
Follow the [completion-driven dispatch contract](roadmap/autonomous-product-execution-goal.md).
The assigned worker is the sole tracked integration writer and harness publisher.
It implements its whole slice, obtains at least three independent read-only reports,
repairs findings with targeted rereview, runs one matching terminal S3, publishes,
verifies origin/main, sends the coordinator its handoff and stops. The coordinator
launches the next fresh task after verifying completion; no periodic supervision.
Do not start another slice inside the same worker or pause for routine confirmation.

Group coherent implementation before focused checks; full towers/reviews/publication
belong at the substantial slice gate, not each helper or internal milestone. Failed
checks still require repair. Independent read-only work may overlap; concrete private
implementation helpers may stage under ignored `.buk/product-workers/<slice>/` with
exclusive paths and base hashes. Only the assigned worker integrates tracked files
or runs builds/tests/formatting. Implementation helpers cannot clear their own work.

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
Std numeric literals belong only in meaningful named const initializers. The current
CORE-CONST-001 and STD-MODERN-001 feature work completes missing const admission
and migrates the entire implemented Stdlib in S08. The refactor did not complete
that migration. Adoption alone does not mark existing numeric debt compliant.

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
uses one fresh worker per substantial reviewed, validated, committed and pushed
slice. The coordinator and current roadmap own the next eligible dispatch;
runtime obligations remain incomplete. The restricted-if candidate retains its
human evidence gate.

- Bound each implementation slice and preserve the ratified design. A long-running
  `/goal` continues through its whole assigned slice without routine confirmation pauses;
  the coordinator dispatches a fresh task after each verified publication.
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
