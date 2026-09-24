# Execution contract history (superseded 24 September 2026)

Superseded by the lane contract in [autonomous-product-execution-goal.md](../autonomous-product-execution-goal.md). Preserved for history; relative links adjusted by one level.


## Current owner authority — 23 September 2026

S20 is published at `99bc432fbd53643eab2ea106cf905bff56297432`; its retained
verification, three reports and bounded Windows/same-process nonclaims remain
authoritative. The active order is BKI-CONTRACT-001, then D10, then
BKI-INFERENCE-001. COMPILER-PERF-001 may use its separate worktree and must not
block that order.

Every implementation slice receives a fresh managed worktree and branch. The
assigned worker is the sole tracked writer in that worktree, runs its focused
checks, and spawns three independent `gpt-6-sol / high` reviews inside the same
task. A reviewed committed branch is a worktree-ready handoff, not an
`origin/main` publication. The coordinator keeps main as the serial integration
checkout and chooses a safe integration boundary later. The `gpt-6-astra`
coordinator owns scope, difficult cross-cutting decisions, handoff
reconciliation and publication clearance; it does not become a competing
writer. The retained owner-policy copy is
`.buk/product-workers/parallel-worktree-policy-20260923.md` (SHA256
`D76BFE4BE7EF4614463FC0FCD0D7389986C8A110DE1AD34E1B22E585BE2CF7F4`).

## Current owner authority — 15 September 2026

S12 is published at `f5330a92782c546eb028dcbd69e5c21f0c9dd975` and its writer
has stopped. [Reconciliation](strategic-reconciliation-f5330a9.md) verifies S12
and PERF-DEV-001 receipts. The owner resumes serial continuation with
**gpt-5.6-luna / xhigh**, one fresh Codex task/session per substantial slice.
This supersedes the Sol/Grok model assignments and paused-dispatch wording in
historical plans. The executor is not an implementation subagent.

S13 and every later slice require [three independent deep reviews](../../development/slice-review-policy.md)
and strict harness publication. S12's deferred exemption remains historical.
GPT Pro Web review is still deferred. The original eight-slice queue and
CORE-ARCH-001 extraction schedules remain closed history.

## Coordinator contract

Coordinator task: `01a0c230-ecd9-7021-bfa1-8763b824628e`, host `local`.
Saved project: Buk, `F:\Buk`. Main remains the serial integration checkout; each
implementation slice is assigned a fresh managed worktree/branch with one
tracked writer and its in-task reviewers. Review subagents are subordinate to
the executor and never a second product writer. Branch readiness and later main
publication are separate evidence states.

1. On this owner request or a worker completion callback, inspect the ignored
   dispatch note, live task state and current published identities. Do not start
   a duplicate writer from a repeated message. The previous writer must have
   stopped before checkout ownership passes.
2. Verify the handoff's commit against fresh origin/main, clean checkout,
   receipt candidate tree/profile/required results, report and attestation
   hashes, actual review policy, three real reviews from S13 onward, resolved
   findings and bounded acceptance. Reuse retained passing evidence; do not
   rerun a complete tower merely to dispatch.
3. For the owner-authorized continuation, select the next eligible substantial
   slice from [the roadmap](../roadmap.md),
   reconcile its prerequisites, and prepare exact scope, canonical owners,
   acceptance, three distinct review surfaces, terminal profile and callback.
   Each task gets one complete slice, not a helper, a horizontal compiler phase
   or the whole future Runtime roadmap. Preserve uncompleted required work.
4. Launch a fresh gpt-5.6-luna/xhigh task with a managed worktree, record its
   actual thread ID, branch and base in the ignored slice handoff, then leave
   the worktree to that worker. Planning changes prepared before dispatch belong
   to the worker's candidate and receive its real reviews/gate; no standalone
   receipt is fabricated.
5. Wait for the worker's completion message or clarification. No periodic
   progress polling, sleep/recheck loop or status pings.
   A bounded event wait for initial setup or a completion callback still racing
   the worker's final return is allowed; do not repeatedly inspect unchanged
   work. A coordinator-only quiet hourly recovery heartbeat may inspect saved
   handoff records and dispatch an unprocessed verified completion; it never
   polls healthy worker progress. Never launch the next merely because a commit
   or partial report exists.
6. On verified completion repeat with the next fresh task, while capacity and
   actual prerequisites permit. The sleeping owner is not a reason to pause
   routine authorized execution. A real owner decision/human gate or external
   blocker remains explicit; continue independently eligible scheduled work
   where possible. Do not weaken the design or manufacture missing evidence.

The ignored note is a small task/identity record, not another scheduler or
semantic truth system. Keep completed callback identities to reject duplicates.
The coordinator verifies publication and dispatches slices; implementation research remains with the worker.
it does not edit tracked files or run competing builds while the worker owns
integration. The owner can cancel or change this standing direction at any time.

## Worker contract

The launch prompt names one slice, its predecessor, full outcome and callback.
Use one goal for that whole slice if goal tools are available, without an
invented token/time budget. Continue through normal failures, reviewer findings,
context compaction and routine tool recovery. Do not settle for planning,
partial progress, a buildable helper or an instrumentation-only improvement.
Do not dispatch a later slice or create a supervision automation yourself.

Read AGENTS, current state/architecture/capability ledgers, the assigned scope,
workflow/validation/review policy, canonical semantic/compiler owners, and source
standards. Apply the Std skill for Std source/API work. Use the published
name-first syntax. Preserve eight assemblies, semantic ID ownership, opaque
admission, explicit authority/cleanup, no-shim law, FS1182, strict numeric policy,
source-free/trust/ABI behavior and measured compiler throughput.

Use `pwsh ./tools/buk.ps1 ...` as the repository entry point. Group coherent
implementation before focused checks; no full tower or review per helper.
After two similar or migrating failures, freeze edits, map the full
producer/consumer path and actual/expected facts, then choose a discriminating
experiment and change the hypothesis. Do not patch summaries blindly, broaden
verifier acceptance, repeatedly rewrite source around a compiler bug, or dump
entire IRs each attempt. Retain a finite repro and fix the owning boundary.
Every launch prompt must apply
[specification alignment and strategic fixes](../../development/agent-workflow.md#specification-alignment-and-strategic-fixes):
research ambiguity, obtain decisions for unresolved semantic choices, and repair
the smallest complete shared owner rather than adding a shim/misplaced intrinsic.
All three reviewers independently verify those obligations and include the exact
`spec-alignment`, `strategic-maintainability` and `test-adequacy` lenses with supporting evidence.
The worker/reviewer prompts require the [scenario matrix](../../development/testing-strategy.md#required-scenario-matrix),
negative injections and meaningful outcome assertions, including relevant cross-system cases.

After implementation/focused checks, freeze the candidate for three independent
surface reviews. Consolidate and verify every finding, repair confirmed defects
with regressions, obtain final acknowledgements/rechecks, and save a reviewed
committed `BUK WORKTREE READY` handoff. Do not run duplicate full S3 or publish
`origin/main` from the implementation worktree; the later integration writer
performs the matching strict terminal S3 and publication. Conditional lanes
follow actual changed invariants. Do not downgrade policy or pass missing review
off as clearance.

## Worker-owned research — owner update, 15 September 2026

The executor owns implementation research and debugging. Deep investigations use
its own gpt-5.6-luna subagents, normally xhigh, with bounded questions, canonical
sources, current facts and a concrete expected deliverable. The executor verifies
and integrates their evidence; it remains the sole tracked writer/harness runner.
Researchers do not clear their own implementation as independent reviewers.

Do not ask the coordinator to trace code, select implementation mechanisms or
run research subagents. The coordinator has handed over the completed S13
research and now concentrates on completed-slice verification and next dispatch.
Resolve ordinary implementation uncertainty locally. After local research, only
an actual owner-level semantic conflict/decision or an external blocker merits
an attention callback; it must identify the evidence and exact decision needed.
Do not replace research with an unsupported assumption or a compiler shim.

The worker manages the remaining independent reviews and fixes in its own task.
Preserve supplied original reports and all finding dispositions. If it appoints
replacement reviewers, they must actually review their complete assigned surface
and the original findings/repairs against the final candidate. Record their own
identities and reports; never attribute their acknowledgement to the originals.
Three real independent final reviews, exact standards and strict S3 still apply.
No coordinator progress polling or worker-created supervision loop is introduced.

## Required completion callback

Save `.buk/product-workers/<slice>/handoff.md`, then use the Codex app
`send_message_to_thread` tool targeting:

- threadId: `01a0c230-ecd9-7021-bfa1-8763b824628e`
- hostId: `local`

For an implementation worktree, the message begins `BUK WORKTREE READY —
<slice>` and gives base/final commit, tree identity, clean tracked state,
focused checks, three reviewer identities/report paths/hashes, findings
disposition, acceptance and platform limits, next eligible work, and handoff
path. State that all reviewers/commands are finished and that no further
checkout writes will occur; explicitly state that origin/main publication and
full S3 are deferred to serial integration. The later integration callback may
use `BUK SLICE PUBLISHED — <slice>` only after the strict publication gate.
Send a worktree-ready callback after the reviewed commit and focused checks,
then immediately finish the task; send the later publication callback only
after strict integration. Do not wait for acknowledgement or begin the next
slice.

Discover the callable message tool by name if it is deferred. Sending only a
local handoff file is not notification. If delivery is uncertain, inspect the
actual result and retry only as needed; do not claim success without delivery.
If the tool is unavailable, preserve the handoff and state the limitation in the
final answer. Background dispatch cannot be guaranteed without a callback;
do not compensate with a polling automation.

For a real clarification or blocker, send `BUK SLICE NEEDS ATTENTION — <slice>`
with the exact problem, attempted discriminating evidence and decision needed.
Keep incomplete work honest; a partial commit is not publication-complete.
Do not ask the sleeping owner for routine implementation preferences.


## Owner-authorized tooling worktree exception — 16 September 2026

The owner separately authorized Grok tooling work in its own worktree and
requested the complete TOOL-FORMAT-001 prompt. This is a scoped independent
branch assignment under the [tooling plan](../tooling-product-plan.md), not a
replacement for serial Luna language slices or evidence that a worker started.
One writer owns that isolated branch and worktree-local builds/evidence. It
must not edit the active main checkout, import dirty S13 sources, change the
language worker's state, merge/push main or publish a competing receipt.

Current owner standards, strategic fixes, spec research, the full test matrix
and three independent adversarial reviews still apply even if the branch base
predates their documentation. The branch returns commit/base identities,
actual checks, reviewer reports/dispositions and integration conflicts, then
stops. Main retains one integration publisher: reconcile published changes,
review the actual final candidate, run the matching strict terminal harness
and publish. Unfinished tooling does not automatically block S14; completed
branch evidence is not an origin/main publication. This exception grants no
blanket parallel scope, alternate semantic owner or relaxed validation rule.

## Owner S15 closure — 17 September 2026

S14 review closure is published at `42e8a135`. S15 is published at
`b64b89038d7a0a79527d0049810c759c10562be3`; its bounded HashState Mix observer
and F13 test-only oracle are closed within that publication. HashState remains
opaque and no public Bits window is claimed.

## Owner S16 assignment — 19 September 2026

The active worker is one gpt-5.6-luna/xhigh task for CORE-RANGE-001 with atomic
STD-STRUCTURAL-LITERALS-001. The preserved S16 candidate is recovered on the
published S15 base and has full-suite and Windows native/source-deleted
evidence; strict `stdlib-core` S3, three final independent reviews and harness
publication remain required in this task. Linux native is not claimed.
FOLLOWUP-RANGE-WINDOWS-CHUNKSMUT and SplitMut remain later. Do not start
OPT-GEN-001 or another slice from this task. See [S16 acceptance](s16-ranges-plan.md).

## Owner S17 assignment — 20 September 2026

The active worker is one gpt-5.6-luna/xhigh task for OPT-GEN-001 part A. The
worker preserves the baseline, adds one opt-in O2 profile through the existing
LLVM/backend/compiler/build owners, and records raw/optimized identity and
bounded native measurements. O3, size, default selection, ISA campaigns,
LTO/PGO and OPT-GEN-002 remain later. Strict `stdlib-core` S3, three independent
final reviews, harness publication and the S17 handoff are required; no Linux or
positive-speedup claim is implied without executed evidence. See [generated
program performance plan](../generated-program-performance-plan.md#s17-focused-split--opt-gen-001-part-a).

The S17 toolchain-admission closure is a bounded repair within OPT-GEN-001
part A: fresh host linker observations now bind baseline and opt-in O2 plans
through the existing opaque Codegen admission route. Qualification exercises
two distinct observed linker identities through the real host/loader/plan path;
the second identity is an isolated byte-difference observation fixture and is
never launched. Both profiles retain the same public semantic projection,
while source-backed and source-deleted baseline/O2 consumers execute with the
real installed linker. Malformed, missing, forged, stale and mismatched
observations remain rejected at the existing boundary. It does not complete
OPT-GEN-001. The predecessor's one-sample measurement remains retained but
not frozen/measured for the initial kernel corpus, assembly inspection,
comparison or default selection; that limitation is not semantic
"unsupported" evidence and remains for the next qualification task.

## Owner S18 assignment — 21 September 2026

The active worker is one gpt-5.6-luna/xhigh task for the retained C2
baseline/O2 measurement qualification. S18 freezes a finite Windows x64 corpus,
repeated cold-process/noise method, independent semantic oracles, raw and
optimized LLVM, object/disassembly evidence, and startup/compile/link/runtime
cost fields through the existing measurement/build/profile owners. Five
applicable consumers are measured under both preserved baseline and opt-in O2;
mutable AddInto aliasing, Arena and Unicode remain explicit open prerequisites
with canonical owner references. See [S18 inventory](s18-o2-measurement-inventory.md).

S18 does not select a default or add O3, size, ISA, LTO, PGO, a new ABI,
OPT-GEN-002, Linux qualification or unrelated language work. O3/size/default
qualification is the next focused optimization task. The inherited S17 P2 test
repair is included in S18's evidence and disposition, not treated as a second
publication.

## Owner S19 assignment — published 21 September 2026

The active worker is one gpt-5.6-luna/xhigh task for OPT-GEN-001's bounded O3,
size and default qualification. It extends the existing production route with
`o3`/`default<O3>`, `size`/`default<Os>` and
`size-aggressive`/`default<Oz>`, while preserving baseline as the omitted
profile/default and keeping generic CPU, empty features and the existing
target/toolchain policy. The retained five-consumer S18 corpus is measured in
125 serial cold samples with independent exit-42 oracles, exact identities,
raw/optimized LLVM, object/disassembly/executable evidence and separate
compiler/native cost fields. See [S19 acceptance](s19-o3-size-default-acceptance.md).

All 25 rows qualify on the Windows x64 host and toolchain. O3 fails the frozen
runtime-default threshold; both size candidates meet the executable-size
objective on four consumers but fail their complete runtime/p95 rules. Baseline
therefore remains the default and O2/O3/size/size-aggressive remain opt-in.
AddInto/SEM079, Arena and Unicode remain open canonical prerequisites. Linux,
source-deleted fresh-process behavior, stronger ISA, LTO/PGO and OPT-GEN-002
are not claimed. S19 is published at `e08d0bccbe499299947bf8959db13f160ff828ad`.

## Historical owner S20 assignment — completed 23 September 2026

The former active worker owned one bounded `CORE-OPAQUE-AGGREGATE-001` slice: sealed
struct/union authority, inline opaque projection, authenticated receiver-mode
facts, generic executable transport, owner-side View/MutView APIs and
source-deleted refusal. The canonical acceptance is
[S20 acceptance](s20-sealed-opaque-acceptance.md). Keep physical layout,
named static opaque storage, serialization, fresh-process distribution, Linux
native execution and failure/Panic/partial-construction lifecycle parity as
explicit nonclaims unless separately evidenced. One integration writer owned
tracked edits and publication; three independent reviews, one strict terminal
profile, coordinator clearance and the callback are required. The coordinator
then verifies the handoff and launches the next owner-authorized slice.

## Owner-authorized COMPILER-PERF-001 worktree exception — 23 September 2026

After S20 was published and its writer stopped, the coordinator launched
one fresh `gpt-5.6-luna / xhigh` task in a managed worktree based on the
verified S20 commit. It owns the bounded
[compiler rebuild performance plan](../compiler-rebuild-performance-plan.md) and
three independent `gpt-6-sol / high` review subagents. BKI-CONTRACT-001 is the
active isolated worktree slice; its D10 and BKI-INFERENCE successors retain their order.
The worktree writer uses isolated sources, outputs and evidence. Heavy builds
and timing windows require an acknowledged quiet window with the main writer.
It returns a reviewed branch-ready callback to the coordinator and stops; it
does not publish or merge main. The sole main integration writer reconciles the
branch at a safe boundary, obtains review of the actual integrated candidate,
runs one matching strict S3 and publishes through the harness to origin/main.
This exception does not grant a second main publisher or relax S20's review,
correctness and publication requirements.
