# Five-slice autonomous Buk implementation goal

**Updated:** 2026-09-08, regrouped from the published strategic checkpoint
`3627f5e6005a90262478ae60e68592040e1f3c55`; the reviewed implementation is `52634454`.
[Current reconciliation and reproduced repairs](strategic-reconciliation-52634454.md)
supplement the accepted [composition amendments](abstraction-composition-plan.md)
and [expression-local inference amendment](expression-local-inference-plan.md).
**Delivery:** saved for dev CODEX; this document does not launch a task.
**Scope:** the four confirmed prerequisite repairs, then five broad implementation
slices from the roadmap. Slice 5 ends with the entire implemented-Stdlib
modernization. Each group may require several complete reviewed and published
constituents; five groups does not mean five commits. No token/time budget was requested.
The owner's later instructions override this checkpoint, including stop limits.

## Ready-to-paste goal

```text
/goal Repair all four confirmed defects in roadmap/strategic-reconciliation-52634454.md,
then deliver the five broad implementation slices in roadmap/roadmap.md:
ordinary constants/indexing/local inference; end-to-end synchronous streaming IO;
interface fulfillment/numeric coherence; direct callable contracts/ergonomics; explicit
storage and complete Std modernization. Finish all five, including slice 5's
entire-Std integration, then stop and report the next roadmap lane. Use
roadmap/strategic-reconciliation-6bf09679.md for original acceptance and
roadmap/stdlib-modernization-plan.md for the added
compiler work and mandatory entire implemented-Stdlib modernization. Also apply
roadmap/abstraction-composition-plan.md for the newly accepted
conformance, consuming conversion and callable-context work, and
roadmap/expression-local-inference-plan.md plus language/inference.md for the
accepted whole-call, callback-result, selected-constructor and numeric-defaulting
amendment. Finish the currently active repair before adopting this schedule;
do not restart published work or change an in-flight candidate's mission. The
shared ordinary inference constituents precede IO in group 1; delayed integer
defaulting follows consuming From and precedes the numeric matrix in group 3.
The five groups and complete final Std sweep remain the stop boundary.
Inspect live evidence before selecting work. Work in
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
CORE-CONST-001, CORE-INDEX-001, CORE-INFERENCE-001, CORE-IO-002, CORE-IO-003,
CORE-CONFORMANCE-001, CORE-NUMERIC-001, CORE-INFERENCE-002, CORE-CLOSURE-002,
CORE-STORAGE-001, CORE-SCRATCH-001 and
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

After the repair publications, execute these five broad slices in order. They
group existing outcomes; they add no duplicate owners or capability IDs. Reuse
completed constituent evidence, but never claim a group from only its first part.

SLICE 1 — ORDINARY SOURCE FOUNDATIONS
Finish CORE-CONST-001, then the full CORE-INDEX-001, then CORE-INFERENCE-001 A/B. Enumerate and complete the
remaining required static positions: named fixed extents, SmallList/const
arguments, associated selection and the accepted defaults/attribute/enum uses
needed by current Std. Fixed extents require real declaration completion,
including own-type capacities without false cycles; keep nominal identity
separate from completed shape. Reuse Meta and ordinary typed expression binding.
Then finish ordinary index expressions across both receiver paths, reads and
existing Change/place uses. Preserve usize typing, single evaluation in source
order, checked bounds, typed failure and Panic cleanup, and generic brackets.
Prove actual Std-shaped layouts/capacities and generic/source-deleted/native
consumers, invalid values, overflow, cycles and malformed projected facts. No
general meta execution, second array type/index protocol or unchecked-mode road.
Use semantic-generics-interfaces for const constituents and semantic-panic-trap
for indexing; trigger layout/projection/native/harness checks where touched.

Then CORE-INFERENCE-001 A completes one expected-context path through structure,
all mapped arguments and fresh callbacks with known inputs and open results.
Use one bounded readiness worklist and existing binding/ownership owners; type
discovery cannot reorder runtime arguments, create captures or retire owners.
Cover expression and block callback outputs/chains, reversed named arguments,
later contradictions, native callback errors, Take-before-borrow rejection,
failure/Panic cleanup, source-free identity and aggregate limits/cancellation.
Preserve current integer literal commitments here; retargeting from later numeric
evidence is CORE-INFERENCE-002, not a hidden side effect of argument discovery.
Then B reuses the same mechanism for already-selected nominal product/case/factory
arguments and explicit solved nominal match-arm anchors. No global case search,
Result error invention, later-statement inference or stronger authority/storage.
Prove inferred/explicit behavior and diagnostics through native and source-free
consumers. Implement canonical evidence/default provenance and explanation facts
with the owner, without requiring a new editor UI. Select semantic-generics-
interfaces and actual triggered lanes; both A and B must publish before IO.

SLICE 2 — END-TO-END SYNCHRONOUS STREAMING IO
Complete CORE-IO-002 then CORE-IO-003: Writer/WriteAll, the real Output byte sink,
and Reader-to-Writer Copy using a caller-owned buffer. Short writes must progress;
empty input makes no call, zero progress has its typed outcome, overcounts Panic.
Drain each successful read chunk before the next Read. Reject an empty work
buffer before either side runs. Preserve exact successful counts, checked total
accumulation, partial bytes and failure side even for equal error types.
Prove late Copy/MoveOnly/MustDrop failures after earlier progress with one final
disposition, sentinels/parent reuse, source-deleted generic consumers and a real
binary File-to-Output program checked as raw bytes including NUL/0xff.
Use explicit Output conformance over WriteBytes, retaining Output.Write text
behavior. No hidden buffering, OutputWriter family or gratuitous dependency on
default bodies/consuming From. Select stdlib-core with actual native/FFI lanes.

SLICE 3 — INTERFACE FULFILLMENT AND NUMERIC COHERENCE
Complete CORE-CONFORMANCE-001, CORE-NUMERIC-001 A, CORE-INFERENCE-002, then
CORE-NUMERIC-001 B in that order.
First explicit > unique fully compatible inherent > default fulfillment, exact
mismatch diagnostics, bounded default bodies and producer-resolved target/kind
projection and API diff. Then consuming From and proven implicit eligibility,
including resource-bearing errors and required backing. Next implement delayed
integer defaulting through the existing local evidence and Meta/operator owners.
Concrete anchors precede defaults; fixed locals/consts never retype. Prove array
and argument permutations, all-literal i32 fallback, out-of-range literals,
default-enabled callbacks, bounded unresolved cycles and exact checked intermediate
widths. With byte: u8, [250 + 10, byte] has u8 runtime overflow Panic; a required-
const counterpart diagnoses overflow. No wider computation followed by a cast,
numeric backtracking, implicit conversion or float admission. Finally complete the
finite exact/checked/truncating integer matrix and target-aware C bridges used
by implemented Std. Direct primitives and constrained nominal use share identity.
Test explicit/inherent/default behavior with distinct native outputs, source-free
dispatch/API changes, exact numeric boundaries, negative sentinels, evaluation
once and failure cleanup. Preserve explicitly callable conversions that are not
eligible for implicit failure propagation; no conversion chains or candidate
search. Migrate Kernel and affected Std/FFI consumers, deleting observing From
and displaced reinterpretation workarounds. Select semantic-generics-interfaces
with actual ownership/Panic/projection/native/FFI constituents as triggered.

SLICE 4 — DIRECT CALLABLE CONTRACTS AND ERGONOMICS
Complete CORE-CLOSURE-002 across aliases, returns and generic expected context
at full Thread/Discharge boundaries, reusing CORE-INFERENCE-001 rather than
reimplementing its ordinary solver. Preserve scoped/escaping distinctions,
invocation kind, outer argument authority and payload modes; infer only the one
principal contract and retain explicit change/take at real authority-use sites.
Deliver selected Discharge directly through structured Thread admission; prove
one discharge for rejected start and none again after accepted transfer, custom
selection, ceilings and source-free/native parity. Remove ThreadScopeBodyDischarge
and the displaced adapter path. Replace artificial opaque namespace carriers
with their actual module owner and migrate imports/consumers. Public source uses
declaration-shaped callbacks or an alias with a real semantic/readability purpose.
No standalone lambda search, blanket escape default, or ownership escalation.
Owned/advanced erasure remains gated by its actual first consumer. Use the
advanced-concurrency profile for the Thread boundary and appropriate existing
profiles for separately complete compiler prerequisites; source/native ownership
and source-free evidence must cover the exercised boundary.

SLICE 5 — EXPLICIT STORAGE AND COMPLETE STDLIB MODERNIZATION
Complete CORE-STORAGE-001, then CORE-SCRATCH-001, then STD-MODERN-001.
Establish inline/noalloc semantics, honest target footprint explanations,
bounded reuse of loop/callback/native temporaries and existing Offset contracts.
Implement constant-capacity explicit lexical Scratch: alignment consumes usable
capacity, no escape/suspension/fallback, exact resource-before-backing cleanup,
distinct nested identities, and defined capacity-exhaustion Panic. An explicit
Scratch allocator never changes the enclosing StorageDestination implicitly.
Use semantic-panic-trap and semantic-storage-reclaim respectively with the
required native/LLVM/borrow/projection checks. Then rediscover and modernize the
ENTIRE implemented Stdlib in dependency-ordered batches, including public APIs,
all manifest roots, generated production source and both target variants.
Apply both completed inference amendments and retain deliberate type/generic/
parameter/capture assertions when they have real contract/readability purpose.
Do not auto-erase pins based only on current normalized equality or demand a
comment on every annotation. Remove compiler-only staging locals and displaced
aliases after proving the clean form; every numeric use still needs its meaningful
named const. A named const never retypes from later use or receives an exemption.
The final constituent is whole-Std integration: complete all source/API
dispositions and migrated consumers, zero unresolved standards findings, both
applicable profile modes settled to strict, and a passing selected integration
S3 with zero numeric violations and complete target qualification. Use stdlib-core
for integration and appropriate actual runtime/native/FFI batch gates. Do not
mark slice 5 complete merely because Scratch works or touched files are clean.

Each broad slice can contain multiple complete vertical publications. Select
one finite constituent/profile, implement it, review it, validate it, commit and
push it, then immediately select its next required constituent. Do not accumulate
a giant unreviewed cross-owner diff until a whole broad slice is finished. Finish
the group's required outcomes before moving to the next broad slice, except for
an explicit minimal prerequisite or urgent confirmed repair. Modernize affected
Std/examples/dogfood as each capability lands; retain the exhaustive final sweep.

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
matrix/native bridges after CORE-INFERENCE-002. CORE-INFERENCE-001's shared
ordinary context work has already published in group 1; reuse it. Pure/noalloc alone does not prove no_panic/no_trap;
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

Continue across context compaction until the four prerequisite repairs and all
five broad slices, including full Stdlib modernization and integration, satisfy their
acceptance and are published, the user stops the run, execution is terminated,
or an indispensable external impasse remains. Stop after the fifth broad slice's
complete integration, not after the fifth publication. Do not enter the following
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
reproduced repair groups and evidence limits; [the roadmap](roadmap.md) owns the
updated five-slice grouping and order. The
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

The preceding investigation and reconciliation reviews are under
`.buk/reviews/reconciliation-52634454/`; this five-slice handoff's reviews are under
`.buk/reviews/five-slice-handoff-3627f5e6/`. Foundation receipts belong under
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
