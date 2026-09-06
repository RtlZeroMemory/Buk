# Autonomous Buk product execution goal

Saved for the owner; this document does not launch a task or schedule background
work. Use the bounded prompt below to resume the existing coder when the service
permits continuation. The full-program prompt requires later explicit authorization.
No fixed token/time budget is requested. A user instruction to finish one slice
and stop overrides the multi-slice loop below.

## Current bounded continuation — reviewed 2026-09-06

The coder published CORE-EXPR/NEG/BOOL/CMP and entered CORE-RESOURCE-001. Its user
then instructed it to finish, commit and push only the current slice and stop.
That remains the continuation scope. This prompt is saved, not dispatched:

```text
/goal Finish only the existing CORE-RESOURCE-001 work in the owner's F:\Buk
compiler repository, then stop after its reviewed commit and verified push.
Preserve all current edits. Read live status, the roadmap's resource acceptance,
and roadmap/coder-progress-review-2026-09-06.md. This is local compiler/standard
library correctness work: SmallList and OwnedArray Set replacement/rejection,
resource ownership, controlled cleanup, and consistency between binding and HIR.
Run the named finite local test fixtures through tools/buk.ps1, compare their
actual values and cleanup traces with the contracts, obtain three independent
read-only reviews of the changed compiler paths, fix confirmed findings, run
the selected semantic-panic-trap S3, and publish through the reviewed harness.
Follow development/agent-workflow.md for reviewer requests and failure recovery.
A failing or unexecuted test is not a pass; unavailable reviewers cannot clear
the change. Keep platform safeguards and repository checks intact. Preserve and
report any actual platform block through its supported recovery path. Do not
start another feature, broaden into the remaining roadmap or relaunch tasks.
```

At continuation entry, the fixture failed HIR verification before the new Set
traces executed. The bounded resource implementation now rejects the unsupported
OwnedArray-valued control at source admission and propagates fixture allocation
failure to a scalar boundary. The focused native fixture and five semantic cases
have passing evidence; the selected S3 and reviewed publication remain the terminal
gate. See the roadmap for exact scope and retained obligations. Source ergonomics
review still applies; the comparison receipt does not certify this resource work.

## Full-program goal for an explicitly authorized later run

```text
/goal Implement the ratified Buk product improvement program in F:\Buk, in the
current priority/dependency order in roadmap/roadmap.md. Start from the live
active/next goal; preserve published work and current edits. Work through
substantial coherent slices: implement, obtain at least three independent
read-only compiler correctness reviews, fix confirmed findings, targeted-rereview,
reconcile truth, run the selected terminal S3, commit and push through the
repository harness, verify publication, then immediately pick the next eligible
slice. Follow roadmap/autonomous-product-execution-goal.md in full. The owner
authorizes this repeated implementation/review/commit/push loop and routine
in-scope engineering decisions; do not pause for routine continuation permission.
Preserve the frozen design, existing user work and unfinished runtime obligations.
Use concrete local paths, bounded tests and expected semantics in review requests;
follow development/agent-workflow.md for platform/tool block classification.
Honor later user stop limits. Do not claim completion without the required evidence.
```

## Mission and success

Make Buk a credible native-tools/data-processing language with minimum total
reasoning burden and independently demonstrated correctness. The target is the
ratified [product plan](buk-long-term-design-improvements-plan.md), including
D01–D12 and its concrete acceptance tasks. “9/10” is a product aspiration, not
a test assertion or a reason to fabricate user evidence. Finished feature count
alone cannot establish adoption, maintainability or human usability.

The [roadmap](roadmap.md) owns current implementation order. Its historical
phase inventories retain obligations/evidence; thematic sprint numbers in the
product plan do not override priority. Canonical language/compiler/Std owners
define semantics. The restricted-if experiment remains gated by real human
readability evidence and is not admitted merely because an agent likes it.

Success is repeated useful, reviewed and verified publication followed by final
product qualification—not a large uncommitted rewrite, an endless audit or a
new agent orchestration framework. Start coding after bounded context selection.

## Enter or resume the checkout

1. Read AGENTS.md, AI.md, `status/project-state.json`, compiler architecture and
   the relevant capability ledgers, current roadmap, product-plan task, canonical
   semantic/compiler owners and development workflow/validation/F# standards.
   Read Buk source standards for any Buk/API/example work and arrays.md for any
   fixed/bounded contiguous-storage work. Read only other owners needed by the
   selected slice; do not reload the entire design corpus every iteration.
2. Use `pwsh ./tools/buk.ps1 status`, `diff` and `identity`. Establish actual HEAD,
   prospective content/tree and all changed paths. Keep pre-existing changes.
   Do not reset to an old checkpoint or discard files to obtain a clean build.
3. If this ratification/harness handoff is still uncommitted, inspect its review
   reports and foundation receipt under `.buk/`. Reuse only exact matching
   evidence; publish that already-reviewed handoff through `publish` before
   beginning compiler edits. If its identity has changed, review the delta and
   issue a new appropriate receipt. Never quietly mix unknown pre-existing work
   into a feature commit. Resolve scope from evidence; ask only if it cannot be
   established while preserving the user's work.
4. This plan was prepared with `ADV-CONC-003-S5` as the last entered checkpoint,
   Phase 8 active, and `CORE-EXPR-001` scheduled next. Read live state rather than
   assuming that snapshot remains current. Enter the scheduled slice by updating
   activeGoal/rootProfile and clearing/replacing nextGoal fields coherently;
   runtime completion remains open. Do not replay an already-published slice.
5. If resuming after a push failure, preserve the exact local reviewed commit
   and retry `publish` with its receipt before starting new edits. The harness
   confirms remote publication; neither a local commit nor a printed intent to
   push counts as that confirmation.

## Completed first-slice acceptance reference: CORE-EXPR-001

The roadmap records this slice as published. Retain these acceptance examples
for regressions; do not replay its implementation when resuming current work.

Mission: preserve source-order values and controlled-exit/resource disposition
in existing expression lowering; repair reservation overflow's Trap substitution.
Use `semantic-panic-trap` as the selected root profile, plus focused tests for
every touched source/IR/backend boundary. If actual scope triggers additional
lanes, select/extend the existing appropriate profile before settlement. Do not
claim Linux support or advanced-concurrency closure from this Windows host gate.

Existing owners to trace: binding/HIR checked-operation plans, `Buk.Mir` lowering
and transforms, ownership/disposition facts, `Buk.Backend.Llvm` emission, and
existing CheckedArithmetic/Native/MIR/projection tests. Find actual file/type
names in the checkout. Follow every caller of the shared representation changed.
Keep one final owner; delete the displaced route in the same slice.

Begin with independent native reproductions:

- `AddReserved` beyond established capacity must enter controlled Panic, run
  caller `use`/`defer` cleanup as specified, and preserve the incoming payload's
  correct disposition. A nonzero process exit alone is insufficient: Trap also
  produces one. Use an independently specified event trace and a real Trap
  negative neighbor. The audit located Trap-like behavior in HIR/backend;
  re-establish the current producer/consumer path before editing it.
- Operand sequencing is an **unproven audit hypothesis**, not an observed
  miscompile. With x initially 41, an ordinary helper that increments x and
  returns it followed by checked `x + 1` must produce 42 then 43:

  ```buk
  func Mark(change i32 x): i32
  {
      x = x + 1;
      return x;
  }
  // Inside the real fixture, with a mutable x initialized to 41:
  let values = [Mark(change x), x + 1];
  ```

  Adapt fixture declarations to the admitted surface; expected values are fixed.
  Compare against explicit temporaries and independently assert both values.
  Exercise arrays, tuples/products and call operands where they share lowering,
  plus a fallible later operand, controlled Panic and prior-resource cleanup.
  Earlier completed values must be snapshots, not deferred expressions re-read
  after subsequent mutation. Also assert `[x, Mark(change x)]` is `[41, 42]`
  with a fresh x of 41; this directly exposes a deferred reread of the first
  operand. Native execution is required; inspecting LLVM alone
  is not sufficient. If the hypothesis is false, keep the meaningful regression
  and avoid a speculative representation rewrite.
- Add focused zero-repeat/zero-sized or partial-construction neighbors only when
  the same changed owner requires them. Preserve evaluate-once and logical-place
  identity. Do not start the full const evaluator or runtime scheduler here.

Acceptance: exact values/traces on success, typed failure and Panic; deliberate
Trap retains its frozen fatal semantics; incoming and previously constructed
resources have one justified disposition; HIR/MIR/CodegenReady verifiers reject
malformed ordering/control facts; optimized execution and source-free boundaries
agree where touched. Negative tests distinguish the actual failure mode.

## Select subsequent slices

At each checkpoint take the earliest unfinished eligible obligation in the
roadmap's current priority table. A substantial slice is one complete useful
behavior with its required boundaries—not a parser-only milestone and not an
entire subsystem because its file is large. The expected sequence is:

1. Finish ordinary operators in separate verticals: signed-width negation,
   Boolean short-circuit/dominance, nominal equality/order. Keep named/computed
   array extents for the one ordinary const evaluator.
2. Close partial/resource construction and bounded layout/emission. Independently
   bound oversized repeat/generic test inputs before running them; a compiler hang or
   allocation spike is not an acceptable “stress test.”
3. Stabilize public contract/source identities, root-cause diagnostics and safe
   single-file repair transactions; expose real compiler/test facts through the
   existing service. A test adapter must run tests, not report compilation as tests.
4. Establish request/work/memory baselines, enforce cumulative budgets and
   cancellation, then improve measured incremental behavior in existing owners.
5. Complete path owner/view and short IO/direct output, lazy Copy materialization,
   then resource/lending materialization. Simplify Rift/Weave using the paved
   APIs and retain feature-specific compiler evidence in focused fixtures.
6. Implement source-free library artifact/trust/import as soon as its identity
   and budget dependencies hold. It may interleave with everyday Std or runtime
   work; do not wait for unrelated concurrency. Use the one resolver/writer,
   persisted explicit trust, bounded invalid-input decoding and fresh-process native,
   generic and borrowing consumers with producer source unavailable.
7. Resume remaining Thread/synchronization and runtime obligations from the
   [concurrency inventory](advanced-concurrency-production-completion-plan.md).
   Reuse accepted Thread evidence. Complete explicit storage/discharge, Look
   access, poison-before-unlock, Once failure/retry and guard facts; then actual
   suspension/containment/cancellation, Channel waiter ownership and Beacon.
   Finish Linux native obligations before target/whole-gate promotion.
8. Run the restricted-if readability experiment when real sites and participants
   exist. Record missing human evidence and continue independent work; subagent
   votes cannot replace the required human cohort.
9. Follow the frozen meta sequence: one reusable ordinary const evaluator,
   named/computed extents, eligible From derive, typed JSON and remaining typed
   meta/Smart FFI. Preserve ownership eligibility and authority boundaries.
10. Deliver remaining accepted advanced capabilities against named workloads;
    build the qualification corpus as dependencies permit and run independent
    product/human/AI qualification under the frozen scoring protocol.

For each choice, write its mission, dependency evidence, production owner,
falsifiable acceptance, non-scope and selected profile in the existing roadmap/
status context. Do not add a parallel task database. If a prerequisite is blocked,
record the exact blocker and choose another independent eligible slice. Missing
participants, credentials, platform or authority must remain explicit nonclaims.

## The mandatory loop for every slice

1. **Implement.** Trace producer and consumers before changing a shared path.
   Prefer the smallest coherent final owner; no alternate parser, binder, HIR,
   MIR, backend, evaluator, package route, legacy adapter or speculative assembly.
   Use public-only native/data-processing fixtures where practical. Keep normal
   Buk free of forwarding catches, routine Operation wrappers, unnecessary
   relations/clones/erasure/allocator plumbing and resource ceremony.
2. **Check while editing.** Use verified actual test filters through the harness.
   Reproduce the bug before its fix when possible; assert independent semantics,
   invalid-input/verifier cases and resource/failure behavior. Run affected checks;
   do not repeatedly run cold broad towers. After two similar/migrating failures,
   stop guessing, trace typed stage facts, change hypothesis and resume focused.
3. **Deep independent correctness review.** Freeze production edits and give at least three
   distinct read-only subagents the exact changed paths, canonical owners,
   acceptance and focused evidence. One checks semantics/correctness/ownership;
   one checks architecture, projections, invalidation and backend contracts;
   one checks Buk-source ergonomics, public API and product assumptions. Add
   harness/security/runtime lenses when triggered, within the same bounded team
   where practical. Reviewers construct counterexamples and inspect sibling
   callers; they do not merely summarize the diff, edit or run broad towers.
4. **Resolve.** Fix confirmed findings. Record rejected findings with concrete
   evidence, duplicates by reference and only genuinely future design questions
   as such. Targeted-rereview each correction with the relevant reviewer. An
   implementation-blocking design contradiction is not deferred by renaming it.
   If subagent tools are unavailable, independent review is blocked; do not
   impersonate three reviewers or self-certify independence.
5. **Settle all inputs.** Reconcile capability/evidence/owner truth and the next
   checkpoint before validation. Keep real review reports in `.buk/reviews/`.
   Obtain `identity`, verify all paths including pre-existing changes, and write
   its exact review attestation under the validation policy. New state/evidence
   claims include mappings to exact test names that must pass in S3; reviewers
   verify their meaning. Do not promote all of a broad capability from one slice.
6. **Run terminal S3.** Use `validate -Profile <selected> -ReviewReport <JSON>`
   once the candidate is settled. No tracked edits while it runs. Its successful
   receipt binds content/tree/base/profile/toolchain, review and actual tests.
   Failure emits no green receipt: fix the cause, review the new candidate and
   run its required S3. A budget never permits skipping a required check.
7. **Commit and push.** Use `publish -Receipt <emitted JSON> -Message <outcome>`.
   It stages the complete reviewed tree, commits on local main, verifies the
   immutable commit, pushes without force and confirms the destination tip.
   The owner explicitly authorizes these per-slice pushes to origin/main. Do
   not bypass receipt checks with raw Git. If the remote moved, no sync/merge
   command is currently exposed: implement and independently review a narrowly
   bounded harness reconciliation route before using it, preserving all work
   without destructive reset/force. Review/revalidate the reconciled candidate.
   If push fails after commit, preserve/retry the same commit and receipt.
8. **Apply the current stop rule.** Verify publication and report the outcome.
   If the user limited work to this slice, stop. Otherwise, when the multi-slice
   loop remains authorized, enter the next eligible slice. Do not mutate tracked handoff
   notes after S3 and pretend the old receipt covers them; those notes belong
   before settlement or to the next candidate.

## Continuity and stopping

Keep concise progress updates at meaningful findings and at least once a minute
while actively working. Apply user steering, including a narrower scope or a
stop-after-this-slice limit. Avoid routine permission questions; when
one is required, explain the exact restriction and finish independent work first.

Use the existing status, roadmap, commits and receipts as durable checkpoints.
After context compaction, inspect them and resume; do not repeat completed work
or reopen frozen choices. Temporary investigations and actual review reports stay
under `.buk/`; only useful acceptance/implementation facts enter canonical owners.

Stop only when the objective is achieved, the user stops it, a platform limit
ends execution, or no authorized eligible work remains without external change.
If blocked, name the exact missing input/authority, attempted safe alternatives,
last verified commit/receipt and next action. Platform exhaustion is not product
completion. An unconfirmed push is not publication. The explicitly bounded
resource goal completes when that slice's acceptance and verified publication
are met; then stop. For the full-program goal, one finished feature does not
complete the program. A desired score or ending budget is never completion proof.

The final handoff states published slices/commit IDs, actual tests/targets,
review dispositions, unresolved blockers/nonclaims and the next eligible task.
Do not claim universal soundness, a competitive win or a 9/10 product from
internal agent agreement alone.
