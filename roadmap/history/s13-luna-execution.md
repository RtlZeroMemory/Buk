# S13 — callable contracts, partitioned authority and resource materialization

**Assigned executor:** one fresh gpt-5.6-luna / xhigh task, after published S12
`f5330a92782c546eb028dcbd69e5c21f0c9dd975`. One substantial publication includes
the prerequisite contract work and its concrete collection consumers. Follow
[the completion contract](../autonomous-product-execution-goal.md); the executor
publishes, reports to the coordinator and stops. This scope is prepared, not
new implementation evidence.

## Read and preserve

Read current project/architecture and language/Std capability ledgers; workflow,
validation, [three-review policy](../../development/slice-review-policy.md), F# and
both Buk source standards; apply the repository Std skill to Std work.
Canonical acceptance is in:

- [Borrowed callable results](../../language/callables.md#borrowed-callable-results)
  and [closure authority freeze](../principal-closure-authority-inference-freeze.md).
- [Iteration and Collect](../../language/iteration.md), especially exclusive
  partition iteration and current S11 Error selection.
- [Borrowing](../../language/borrowing.md), [ownership](../../language/ownership.md),
  [native arrays](../../language/arrays.md), [failure](../../language/failure.md),
  [collections](../../std/collections.md#checked-disjoint-access) and
  [memory/storage](../../std/memory-storage.md).
- [Product task 2.4](../buk-long-term-design-improvements-plan.md),
  [ITER-ERROR-001](../abstraction-composition-plan.md#iter-error-001-deliberate-pipeline-error-selection),
  [P9](fable-design-reassessment-2026-09-14.md) and
  [N4/N5/N6](claude-follow-up-reassessment-2026-09-14.md).

S12's name-first declaration form is the baseline. Preserve S11's ordinary
Iterator/adapters and local Error selection; do not add a free Collect, another
Iterator family, hidden cloning, automatic resource destruction, or public
provenance/theorem syntax. N4 backing plus N5/N6 partition/disjoint are explicit
S13 prerequisites despite older blanket N1–N12 exclusions. Derived Clone, Pool,
range adapters, general Meta, enums/bits breadth and later Runtime are not here.

## A. Complete callable result contracts

Extend the existing CallableContract owner in `src/Buk.Semantics/SemanticModel.fs`
with normalized result relations/relevant access truth. Use canonical argument
slots for identity; parameter names remain presentation. Reuse the finite
relation/access owners rather than a second solver or blanket
SharedFrom(all Look inputs) default.

Trace construction/substitution/comparison through Binding (especially
ClosureBinding and ExpressionInference), HIR, MIR, generic specialization,
projection/import/erasure and explanations. A missing relation is not an
independence proof. Body plus expected type may infer one principal complete
contract; an ambiguous bodyless contract states the finite relation. Retention,
invalidation, backing and exclusive authority participate in refinement.

Prove useful callback-returned views with arguments and surviving environments.
Reject a view into an environment destroyed by a consuming callable invocation;
never infer Take/Copy/Clone/Retain/Shared to make escape legal. Include aliases,
nested result paths, contextual/generic callables, changed relation identities,
source-deleted consumers and independently malformed HIR/MIR/import facts.

First map producers and consumers of CallableContract and current independent
AccessSummary defaults. Add the complete normalized field/transport invariant
before fixing individual call-site diagnostics. Do not merely decorate the
source signature while later phases silently drop the facts.

## B. Deliver contiguous partition and checked disjoint access

Complete CORE-ITER-PARTITION-001 at the existing authenticated split/partition
hook. Next returns a fresh part and retains only the remaining complement.
Successive yields, backedges, None, errors and adapters cannot revisit yielded
storage or rebuild its original authority. Retained items remain mutually
disjoint and separate from future iterator access; destroying the iterator does
not release their backing. Source growth/removal/reset/release conflicts until
the relevant loans end. Reusable-buffer sources remain genuinely lending.

Use the common contiguous proof for native arrays, SmallList, OwnedArray, List
and MutableSpan Mut. A mutable return type alone is insufficient proof. Carry
the descriptor and finite Disjoint facts through HIR/MIR, substitution, import,
invalidation and API diff. Preserve actual weaker adapter contracts where the
stronger proof does not hold. No Send/Share or parallel-runtime claim follows.

STD-DISJOINT-001: MutableSpan owns GetDisjointMut's no-allocation checked
algorithm; containers forward their authenticated initialized region. A fixed
array of K indices yields K mutable views in request order. Validate every
bound and duplicate before publishing any authority; failure is atomic.
Use logical indices for zero-sized elements. K=0/K=1, arbitrary request order,
duplicate/out-of-bounds requests, backing/invalidators and forged descriptors
need finite evidence. A simple checked O(K squared) comparison is the accepted
small-K algorithm; no collection-specific duplicate checkers or hash machinery.

## C. Complete resource/lending materialization

Extend the sole Iterator Collect terminal through the existing Kernel/Memory
owners to the resource/owned-item cases in product task 2.4. Establish explicit
captured Direct, infallible, panic-free/trap-free policies for the partial target
and residual source. Keep incoming rejected owners intact or discharge them
through the selected policy. Do not drop a MoveOnly/ MustDrop payload to get a
fallible branch to typecheck. Ordinary owned loops remain the diagnostic route
when a required policy or backing proof is unavailable.

Preserve iteration order, callback counts, failure precedence, construction
versus Next timing, source/destination backing and cleanup across success,
empty input, callback/upstream/target failure and early exit. Explicit
`Error = E` uses Never, identity or one direct consuming From per contributor;
the target's declared error is not assumed always AllocError. Omitted Error
keeps current strict MergeFailure reductions; CollectError in older plans is a
design name for that merge, not a mandate for a new wrapper. Enclosing fails,
expected adapter type and later adapters do not choose the local error target.

Permit materializing proved partitioned items only with retained source and
destination backing. Reject storing next-call-invalidated lending views. Prove
this distinction using real iterator/callback/collection consumers; no hidden
clone, generator family or compiler-recognized replacement algorithm.

Use a complete file/read/parse/materialize program and equivalent explicit loop
and MapError/catch form to compare values, error payloads and cleanup. Reuse
S11's tests and current domain split. Deliver source-present, same-process
source-deleted and native evidence as actually available; do not label
same-process producer state as fresh-process distribution or compilation as
Linux native execution.

## Execution and debugging

These are coherent implementation stages, not separate releases. Build/test
after a meaningful contract/transport/consumer change, using actual focused
test names. Keep compiler throughput measurement support and the existing
benchmark corpus; investigate material regression in representative native work.
Do not run a full tower for each helper or recheck unchanged passing work.

Keep `.buk/product-workers/S13/progress.md` with scope, facts, current hypothesis,
exact failing command and next discriminating experiment. After two similar or
migrating failures, stop editing and trace the full producer/consumer path,
including exact identities, modes, relations, owner, phase and lifetime. Compare
actual/expected facts and choose one experiment that distinguishes causes.
Fix the shared owner and sibling callers. No verifier widening, source spelling
dodges, blanket fallbacks or full IR dumps per attempt. Reconcile a real minimal
prerequisite centrally; do not silently shrink required slice acceptance.

## Research and review ownership update

The owner directs this Luna task to finish S13 autonomously and use its own Luna
subagents for deep research. The coordinator's finished original reviews,
consolidation and disjoint-owner clarification are handed over under
`.buk/product-workers/S13/reviewers/`. Those reports require changes and remain
immutable; they are not final clearance. The worker researches the remaining
mechanisms, verifies/fixes every finding and manages its independent final
reviews locally. Follow the updated worker-owned research section of the
[completion contract](../autonomous-product-execution-goal.md); request coordinator
attention only for a researched owner-level decision or external blocker.

## Three final review surfaces

After implementation and focused checks freeze one candidate. Launch three
independent deep reviewers, preferably with fresh narrowly scoped context:

1. Callable/source semantics and ergonomics: principal inference, complete
   relations/access, refinements, ambiguity, aliases and environment escape.
2. Authority/resource lifecycle: successive partition/disjoint safety, rejected
   incoming items, partial targets/residual sources, exact cleanup and lending.
3. Contract transport/native/architecture: exact HIR/MIR/import facts, malformed
   payload rejection, source-free/native parity, performance and the policy/
   harness changes included from reconciliation.

All inspect sibling paths and code/test quality. The executor runs proposed
repros as the sole writer/harness runner, consolidates and independently verifies
findings, fixes confirmed defects with meaningful regressions, and obtains
targeted rechecks/final-candidate acknowledgement. Follow the existing strict
three-report gate; collectively cover correctness, architecture, Buk-source
ergonomics and harness. Preserve original findings and evidence, no invented
clearance or undocumented deferral.

## Gate and handoff

No S13 completion until A/B/C acceptance is implemented and supported by actual
tests and the three final reviews. Reconcile the capability ledgers and a compact
S13 acceptance report only from that evidence. Preserve incomplete Runtime and
other future claims. Carry the coordinator's initial uncommitted reconciliation
and strict-policy edits into this candidate and its review scope.

Default terminal profile: `stdlib-core`, plus actual triggered lanes and the
existing harness self-test for the policy change. Apply/hash both Buk standards
and F#; record all changed paths, three distinct reviewer reports, evidence
claims and zero unresolved confirmed findings in strict `buk.review.v1`.
Run the real S3, repair failures, publish through the harness and verify fresh
origin/main and clean state. Never downgrade to deferred mode for convenience.

Save `.buk/product-workers/S13/handoff.md`, then send
`BUK SLICE PUBLISHED — S13` to coordinator task
`01a0b937-a7ed-79b2-8f0d-1d062b950b88` on `local` using
`send_message_to_thread`, with full publication/review/evidence identities and
remaining limits. State that all commands/reviewers are finished and no further
writes will occur; immediately finish. Use an attention callback only for a real
decision/blocker. The coordinator, not this worker, launches the next fresh slice.
