# Single-slice executor and completion-driven Luna dispatch

## Current owner authority — 15 September 2026

S12 is published at `f5330a92782c546eb028dcbd69e5c21f0c9dd975` and its writer
has stopped. [Reconciliation](strategic-reconciliation-f5330a9.md) verifies S12
and PERF-DEV-001 receipts. The owner resumes serial continuation with
**gpt-5.6-luna / xhigh**, one fresh Codex task/session per substantial slice.
This supersedes the Sol/Grok model assignments and paused-dispatch wording in
historical plans. The executor is not an implementation subagent.

S13 and every later slice require [three independent deep reviews](../development/slice-review-policy.md)
and strict harness publication. S12's deferred exemption remains historical.
GPT Pro Web review is still deferred. The original eight-slice queue and
CORE-ARCH-001 extraction schedules remain closed history.

## Coordinator contract

Coordinator task: `01a0c230-ecd9-7021-bfa1-8763b824628e`, host `local`.
Saved project: Buk, `F:\Buk`. Preserve the established direct-checkout workflow:
one tracked writer/harness runner on main, with no competing worktree publisher.
Each executor is a fresh **task** in that project using Luna XHigh. Review
subagents are subordinate to the executor and never a second product writer.

1. On this owner request or a worker completion callback, inspect the ignored
   dispatch note, live task state and current published identities. Do not start
   a duplicate writer from a repeated message. The previous writer must have
   stopped before checkout ownership passes.
2. Verify the handoff's commit against fresh origin/main, clean checkout,
   receipt candidate tree/profile/required results, report and attestation
   hashes, actual review policy, three real reviews from S13 onward, resolved
   findings and bounded acceptance. Reuse retained passing evidence; do not
   rerun a complete tower merely to dispatch.
3. Select the next eligible substantial slice from [the roadmap](roadmap.md),
   reconcile its prerequisites, and prepare exact scope, canonical owners,
   acceptance, three distinct review surfaces, terminal profile and callback.
   Each task gets one complete slice, not a helper, a horizontal compiler phase
   or the whole future Runtime roadmap. Preserve uncompleted required work.
4. Launch a fresh gpt-5.6-luna/xhigh task, record its actual thread ID and base
   in `.buk/product-workers/luna-dispatch.json`, then leave the checkout alone.
   Planning changes prepared before dispatch belong to the worker's candidate
   and receive its real reviews/gate; no standalone receipt is fabricated.
5. Wait for the worker's completion message or clarification. No periodic
   polling, heartbeat, sleep/recheck loop, status pings or supervision automation.
   A bounded event wait for initial setup or a completion callback still racing
   the worker's final return is allowed; do not repeatedly inspect unchanged
   work. Never launch the next merely because a commit or partial report exists.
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
[specification alignment and strategic fixes](../development/agent-workflow.md#specification-alignment-and-strategic-fixes):
research ambiguity, obtain decisions for unresolved semantic choices, and repair
the smallest complete shared owner rather than adding a shim/misplaced intrinsic.
All three reviewers independently verify those obligations and include the exact
`spec-alignment`, `strategic-maintainability` and `test-adequacy` lenses with supporting evidence.
The worker/reviewer prompts require the [scenario matrix](../development/testing-strategy.md#required-scenario-matrix),
negative injections and meaningful outcome assertions, including relevant cross-system cases.

After implementation/focused checks, freeze the candidate for three independent
surface reviews. Consolidate and verify every finding, repair confirmed defects
with regressions, obtain final acknowledgements/rechecks, reconcile truth, and
construct the existing strict attestation. Run the matching successful terminal
S3, repair failed required checks, publish through the harness, verify fresh
origin/main and clean state. Conditional lanes follow actual changed invariants.
Do not downgrade policy or pass missing review off as clearance.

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
No coordinator polling or additional supervision loop is introduced.

## Required completion callback

Save `.buk/product-workers/<slice>/handoff.md`, then use the Codex app
`send_message_to_thread` tool targeting:

- threadId: `01a0c230-ecd9-7021-bfa1-8763b824628e`
- hostId: `local`

The message begins `BUK SLICE PUBLISHED — <slice>` and gives predecessor/final
commit, fresh origin/main, clean state, receipt/attestation paths and SHA256,
three reviewer identities/report paths/hashes, findings disposition, acceptance
and platform limits, next eligible work, and handoff path. State that all
reviewers/commands are finished and that no further checkout writes will occur.
Send this callback only after all publication work, then immediately finish the
task. Do not wait for acknowledgement or begin the next slice.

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
branch assignment under the [tooling plan](tooling-product-plan.md), not a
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
program performance plan](generated-program-performance-plan.md#s17-focused-split--opt-gen-001-part-a).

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

## Owner S19 assignment — 21 September 2026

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
are not claimed. The next roadmap boundary is sealed validated aggregates and
hidden inline opaque representation; strict `stdlib-core` S3, three final
independent reviews, harness publication and callback remain required before
this assignment is closed.
