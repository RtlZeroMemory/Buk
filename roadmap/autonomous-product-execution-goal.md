# Autonomous Buk compiler and complete Stdlib modernization goal

**Updated:** 2026-09-08 after inspecting clean fetched `origin/main` at
`526344542471df63b00ac434035d8f6071f4281c`.
[Current reconciliation and reproduced repairs](strategic-reconciliation-52634454.md)
supplement the accepted [composition amendments](abstraction-composition-plan.md).
**Delivery:** saved for dev CODEX; this document does not launch a task.
**Scope:** all current authorized roadmap outcomes, followed by the entire
implemented-Stdlib modernization, each independently reviewed, validated and
published. The former five-outcome stop is superseded. No token/time budget was requested.
The owner's later instructions override this checkpoint, including stop limits.

## Ready-to-paste goal

```text
/goal Complete all implementation outcomes in roadmap/roadmap.md under
"Current authorized implementation outcomes", starting with the confirmed
repairs in roadmap/strategic-reconciliation-52634454.md. Use
roadmap/strategic-reconciliation-6bf09679.md for original acceptance and
roadmap/stdlib-modernization-plan.md for the added
compiler work and mandatory entire implemented-Stdlib modernization. Also apply
roadmap/abstraction-composition-plan.md for the newly accepted
conformance, consuming conversion and callable-context work. The previous coder
published 52634454 and stopped; inspect live evidence before selecting work. Work in
F:\Buk. The owner authorizes routine in-scope engineering decisions and repeated
implement, independent review, terminal validation, commit and non-force push to
origin/main. Save no work merely as a proposal when its implementation is in scope.
Do not launch another task or recurring automation.

Begin by inspecting current checkout, fetched main, canonical state and receipts.
Read AGENTS.md and development workflow/validation/goal-authoring/F# standards.
Every writer and every reviewer applies development/buk-code-standards.md and
development/buk-stdlib-code-standards.md. For Std work also load
.agents/skills/buk-stdlib/SKILL.md. Apply language/arrays.md where
relevant, normal-source ergonomics and the closure inference freeze. Use only
pwsh ./tools/buk.ps1 for repository operations; ordinary read/edit tools are allowed.
The roadmap and actual capability evidence own the next unfinished outcome.
Never replay an old startup paragraph from conversation or this file if the live
checkpoint has moved. Verify whether this strategic handoff has itself published.
If it is still a docs-only candidate, finish its reviewed foundation publication
first. If another writer has since begun a compiler candidate, coordinate at its
next complete review/validation or a separately settled subsequent publication.
Never publish the mixed tree under a docs-only receipt, discard active edits or
claim these read-only design reports clear the compiler candidate. A docs
publication does not count as an implementation outcome.

CORE-BORROW-002, CORE-PROCESS-001 and CORE-GENERICS-002 are published within
their recorded acceptance. The remaining outcomes are CORE-NATIVE-HANDLE-001,
CORE-CONST-001, CORE-IO-002, CORE-IO-003, CORE-INDEX-001,
CORE-CONFORMANCE-001, CORE-NUMERIC-001, CORE-CLOSURE-002, CORE-STORAGE-001, CORE-SCRATCH-001 and
STD-MODERN-001, in roadmap order. Pull a minimal complete prerequisite forward
when needed, including const admission for new numeric Std uses; do not delay a
P1 repair for unrelated breadth. Preserve every original process/IO acceptance
group. The MustDrop, plain whole Change-store, returned/store, bounded closure
and generic-owner repairs have published. Reuse their passing bounded
evidence. The new native handle authority flaw is distinct from completed child
release. Do not
claim the broader closure, runtime, artifact or Linux lanes complete.

Begin with these owner-specific repair checkpoints, then resume full features:
1. CORE-NATIVE-HANDLE-001 / REC-5263-01: eliminate safe destruction through Look
   in native File/Find/Process close APIs and all consumers. Use exact consuming
   owners or the justified unsafe in-place destructor contract where cleanup
   holds Change. No runtime registry or ceremonial public wrappers. Compile-only
   duplicate-close/use-after-close negatives; execute valid native lifecycle
   traces with exactly one disposition across success/failure/Panic. Cover both
   target sources, source-free contracts and real native/FFI lanes; stdlib-core.
2. CORE-CONST-001 / REC-5263-02 and 03: protect every resolved dependency input
   from report/strict output replacement, including failed qualifications; retain
   lexical Self/conformance parameters in associated initializer binding.
   Preserve uniform constants; reject unsupported dependent values coherently.
   Use existing Service/Loader, Binding/Meta and projection owners; prove input
   bytes unchanged, valid output neighbors, lexical collisions/absence/aliases
   and source-free parity; semantic-generics-interfaces with harness as triggered.
   Split the two repairs into complete publications if needed; do not conflate
   independent input-integrity and semantic clearance.
3. CORE-INDEX-001 / REC-5263-04: fix source type/place admission before new index
   consumers. bool/i32 named indices and rvalue receivers must not leak HIR058
   infrastructure failures. Enforce the owning source contract, preserve the
   independent verifier and valid usize neighbors. Allowed rvalue indexing needs
   single-evaluation materialization/cleanup. Use semantic-panic-trap. This does
   not complete the later ordinary-expression index feature.
Preserve the original failing cases and turn them into permanent regression
checks. The reconciliation's ignored probes are evidence and examples; check
them in through the existing test owners, not as a second ad hoc harness.

Then complete the remaining required const/static positions, Writer/WriteAll,
caller-buffer Copy and general index expressions in roadmap order. The near-term
five-outcome view in the reconciliation is not a five-publication stopping rule.
Named fixed extents require real declaration completion, including own-type
capacities without false cycles. Keep nominal identity separate from completed
shape. Finish the exact static-position inventory required by current Std and
these features through the existing Meta owner; no general meta rewrite.

For each outcome, establish its finite mission, actual prerequisite evidence,
semantic/compiler owners, relevant interaction cases, binary expected results,
non-scope and selected existing profile before editing. Then implement a complete
vertical behavior. Trace the actual producer and every relevant consumer before
changing representation. Fix root causes in existing owners and delete replaced
paths. No compatibility routes, parser/backend duplicates, future projects,
wrapper protocols, redundant constraints or silent authority escalation.
The owner authorizes the concrete design directions in the modernization plan.
Reconcile precise grammar/topic/Std/projection owners before implementation;
ordinary detail choices do not require routine confirmation. Do not reopen
unrelated freezes or count a contract-only publication as implementation.

CORE-CONFORMANCE-001 settles explicit/inherent/default fulfillment, mismatch
diagnostics and producer-resolved dispatch evolution before conversion/callable
migration. CORE-NUMERIC-001 has two ordered complete parts: consuming From and
verified implicit eligibility first (including owned errors), then numeric
matrix/native bridges. Pure/noalloc alone does not prove no_panic/no_trap;
keep explicitly called otherwise valid conversions distinct from implicit
eligibility. Preserve backing and resource-bearing error owners throughout.
CORE-CLOSURE-002 additionally completes expected context through aliases,
returns and ordinary generic substitution on admitted paths. These are required
before final Std clearance. The later ITER-ERROR-001 experiment and
CORE-ERASURE-001 owned/advanced representation gate remain outside this saved
program unless an actually introduced consumer needs a minimal complete
prerequisite. Never call absent Iterator/CallableBox/Suspending erasure complete.

Writer/Copy also prove later MoveOnly/MustDrop errors after earlier IO progress,
exact partial bytes and one final error disposition. An immediate owned failure
does not substitute for this interaction. Drain one read chunk before the next
read, reject empty work buffers before IO, and compare raw binary File-to-Output
bytes including NUL/0xff. Preserve failure side when both errors have the same
type; that catch is meaningful. Reuse Output.WriteBytes through its authorized
Writer conformance; no OutputWriter type or hidden buffering.

Numeric literals in Std belong only inside meaningful named const initializers,
including zero/one, capacities, indexes, tags, defaults and native values.
Computed runtime data remains ordinary code. Existing unmigrated literals remain
explicit debt, never compliance. CORE-CONST-001 completes the one ordinary const
road and repairs/extends the existing compiler-backed numeric-policy check;
do not write a PowerShell/regex
Buk parser. The final whole-Std strict check must report zero violations and
become a permanent terminal gate. Reject Zero/One catalogs, digit-based names,
per-use aliases, suppressions and tables of unrelated magic values.

Use one writer and at least three real independent read-only reviewers for each
settled slice. Follow development/review-language-policy.md: give local paths,
exact semantic invariants, finite inputs and expected outcomes. Collectively
cover semantic consistency/ownership, architecture/projection, evidence/product,
and Buk-source ergonomics; include harness/FFI/startup/runtime lenses when
triggered. Reviewers inspect independently, including sibling spellings and
return-plus-mutation or completion-plus-release interactions. Root alone edits
and runs tests. Required lenses are collective; an unavailable reviewer identity
may be replaced by another real independent reviewer, never invented clearance.
Every reviewer explicitly acknowledges application of both source standards by
exact path/hash and applied=true in the harness attestation; F# changes also
require its standard. A specialist never exempts other reviewers from standards.
An unavoidable-looking source workaround requires a concrete semantic reason,
not merely "the compiler currently requires it". Fix the prerequisite otherwise.

Run meaningful focused checks while editing. Negative source/IR cases must
reject at the declared phase; native outcomes require execution. Keep independent
byte/count/cleanup oracles, original failed logs and valid neighboring cases.
Do not turn equal implementations or package success into an independent native
oracle. After two similar or migrating failures, stop speculative edits, inspect
typed stage facts, revise the hypothesis and resume the smallest affected check.
Fix confirmed review findings and obtain targeted rereview.

Before terminal validation, reconcile inventories, capability evidence, project
state and next checkpoint. Update activeGoal/rootProfile when actually entering
a slice; nextGoal schedules a later outcome without claiming it began. Settle
all tracked changes and real reviewer reports, obtain harness identity and write
the required attestation. No invented reviewer reports, passing receipts or
capability evidence. Historical waivers and failed S3 runs grant no authority.

Run exactly one selected S3 per settled candidate. A failed candidate needs a
corrected, rereviewed candidate and a fresh S3; never waive or skip the failure.
Do not edit tracked input during S3. Publish through the harness with its emitted
receipt, committing the complete reviewed tree and pushing non-force. Verify
remote identity. If push fails after commit, preserve and retry that exact
receipt-created commit. If origin moves, use supported synchronization and
refresh affected evidence. Never reset, force-push, autostash or overwrite
unrelated work to make publication convenient.

After each verified publication immediately pick the next unfinished outcome.
No routine confirmation after a feature, review, commit, push or compaction.
Resolve ordinary naming, decomposition, tests and implementation choices from
the approved contracts. If a necessary root-cause repair warrants its own complete
sub-publication, record the dependency and continue; count completed named
outcomes, not commits or test-count growth. Never replace an unfinished product
outcome with a documentation-only or trivial publication to reach a count.

After the prerequisite compiler/product outcomes, execute STD-MODERN-001 over
the ENTIRE implemented Stdlib, not only files touched earlier. Rediscover all
manifests, source roots, generated production sources and target variants. The
current 19-package/30-file inventory is a minimum, not an allowlist. Include
every implemented Thread/Sync/Runtime body and public declaration. Modernize in
dependency-ordered package batches, each reviewed, validated, committed and
pushed. Update affected examples, generators, tests and dogfood consumers and
delete obsolete alternatives in the same publication.

The final Stdlib demonstrates clean Buk available through this goal: semantic
constants everywhere, principal inference, direct failure/storage composition,
appropriate data/opaque/view types and no unjustified aliases, adapters, casts,
cleanup or low-level ceremony. Preserve necessary semantic mechanisms. Track
every source/API as modernized or inspected clear with rationale, source hash
and prior batch evidence. A blocker is unfinished. A compiler prerequisite found
during modernization is a complete repair slice followed by a revisit of every
sibling pattern and affected prior batch.

Finish with a rediscovered complete inventory, zero numeric-policy violations,
zero unresolved standards findings, migrated consumers, source-free/native
evidence and one selected final integration S3 on the settled source. Final tree
identity belongs in the ignored attestation/receipt, not the tracked coverage
table. Reuse unchanged evidence rather than repeating historical towers. Windows
and Linux source coverage are both mandatory; actual execution qualification is
reported separately. Required unavailable acceptance stays explicitly unfinished.

A missing optional convenience, difficult code path or unavailable reviewer
identity is not a reason to ask the owner. Use actual alternative reviewers and
safe authorized implementation routes. Respect real tool/platform restrictions;
do not retry a policy denial unchanged, disguise an operation or weaken gates.
A missing external target keeps its evidence open; a failing available target
check is a defect to repair. Do not let full Runtime, all closure cases, a human
readability experiment or optional Linux qualification block independent host
work that does not claim them.

Ask only for indispensable external input, destructive reconciliation of
unrelated work, or an actual conflict between frozen contracts that no authorized
choice resolves, after independent eligible work and safe alternatives are
exhausted. Preserve the exact blocker and unfinished candidate. Do not start a
second unrelated implementation in a dirty failed candidate.

Continue across context compaction until all named outcomes, including the full
Stdlib modernization and integration closure, satisfy their
acceptance and are published, the user stops the run, execution is terminated,
or an indispensable external impasse remains. The former fifth-outcome stop no
longer applies. After full modernization do not enter the following unrelated
path/writable-file/Iterator/full-runtime lanes.
Keep the later Map/Collect Error experiment and owned/advanced erasure gates in
the handoff, with their actual prerequisites, admission criteria and nonclaims.
Report exact published commits, executed targets/counts, review dispositions,
remaining defects/nonclaims and the next eligible lane. An externally interrupted
run is incomplete, never falsely complete.
Include complete Std coverage, numeric-policy results, standards review outcomes
and retained necessary mechanisms. Do not certify compliance from hashes alone.
```

## Checkpoint-specific implementation boundaries

The [current reconciliation](strategic-reconciliation-52634454.md) owns the four
new reproduced repair groups, evidence limits and next-outcome view. The
[earlier reconciliation](strategic-reconciliation-6bf09679.md) retains original
acceptance. The [modernization plan](stdlib-modernization-plan.md)
owns added finite outcomes and the final complete inventory. These reminders
do not create a second queue:

- Returned view relationships do not authorize stores into other parameters.
  Preserve incoming parameter origins and verify each destination independently.
  Keep pure echo and independent changes valid; retain conservative refusals
  outside the repaired boundary.
- Startup owns the argument backing before normal Buk execution. Args.Current
  borrows it; explicit snapshots allocate. Remove per-acquisition cleanup/copy
  ceremony as the frozen public contract becomes real. On Windows a completed
  child still owns a handle until its exact close; preserve cached Wait behavior.
- Interface prerequisites are guaranteed nominal facts, proved with exact scope
  and substitution. Cycles and cached applications cannot manufacture evidence.
- Writer/WriteAll use the existing byte sink and preserve text-output semantics.
  Empty input, no progress, excessive counts, partial output and owned error
  payloads have explicit, tested outcomes. No hidden buffering or sink family.
- Copy drains each successful read chunk before the next read. Empty work buffers
  fail before IO; failures retain their original reader/writer payload and side.
  The product consumer reads real files to stdout. File creation, append and
  consuming Finish are subsequent work, not implied by this Copy milestone.

Native process ownership has separate argv and child-handle acceptance groups.
Both must be complete for its named outcome. If an actual dependency requires a
bounded preparatory publication, preserve both acceptance groups and resume them;
neither a successful process exit nor a compiler build proves cleanup.

## Harness routes and evidence

```powershell
pwsh ./tools/buk.ps1 status
pwsh ./tools/buk.ps1 diff
pwsh ./tools/buk.ps1 identity -Check
pwsh ./tools/buk.ps1 test -Filter '<verified existing filter>'
pwsh ./tools/buk.ps1 identity
pwsh ./tools/buk.ps1 validate -Profile <selected-profile> -ReviewReport .buk/reviews/<slice>/review.json
pwsh ./tools/buk.ps1 publish -Receipt <emitted-receipt.json> -Message '<concrete outcome>'
```

Replace placeholders with actual verified values. Native handle and IO slices
select stdlib-core; const/scope/policy selects semantic-generics-interfaces;
index admission/expansion selects semantic-panic-trap, with actual conditional lanes added
when required. Foundation covers the strategic docs handoff only.

The current investigation and settled docs-review reports are under
`.buk/reviews/reconciliation-52634454/`; foundation receipts belong under
`.buk/receipts/foundation/`. Reuse only an intact exact match. Foundation and
the retained 1,894-test baseline do not certify these four defects as repaired
or the Stdlib modernized. The 331 new focused passes and finite reproduced
failures are explicitly distinguished in the current reconciliation.

Clean checkouts use the existing no-review sync route. Dirty transport uses the
reviewed route. Capability promotions/evidence additions need exact passing test
names in the selected S3 attestation; prose and a truth-structure pass are not
execution. Source deletion in the same compiler process remains explicitly
separate from fresh-process artifact/trust qualification. Keep target and failure
limits in the final handoff, including checks that could not execute.
