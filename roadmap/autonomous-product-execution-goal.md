# Single-slice product executor and completion dispatch

**Current owner override — 14 September 2026:** Sol is stopped; S11 completion
is assigned to external Grok 4.6. Automatic Codex/Sol dispatch is paused. The
Grok handoff is an ordinary scoped prompt, with no /goal or Codex callback
requirement. The separately authorized test-suite worktree stops at a committed
branch for later integration. The model/task-launch directions below describe
the earlier Codex loop and do not authorize restarting it. Semantic acceptance,
honest author attestation and publication validation remain in force.
After S11 publishes and stops, [the revised order](development-throughput-plan.md)
is test-branch integration with a combined-tree gate, then PERF-DEV-001 compiler
throughput, then S12/S13 features. A former S11 callback cannot dispatch S12
directly. Worker/model assignment still follows the owner; this plan does not
resume the paused Codex loop.

**Historical eight-slice contract — 12 September 2026.** CORE-ARCH-001 and its unused-binding cleanup are published. The owner now authorizes the [eight substantial slices](post-refactor-slices.md) across the roadmap's five product groups, with **one fresh task per publication slice**. S05 used gpt-5.6-sol/high. The current owner override assigns S06 gpt-6-astra/low and S07-S08 gpt-5.6-sol/medium. This replaces the former one-worker cross-slice goal and refactor A/B/C stop rules. The architectural boundaries and all required semantic acceptance remain.

## Coordinator protocol

The current coordinating task is `01a09924-89fc-7940-8004-c61ebda768ed` on the local host. It launches only the earliest eligible unfinished slice with the current owner assignment of gpt-5.6-sol/medium in the saved `F:\Buk` checkout. The previous writer must have stopped before the next starts. Do not create a worktree or another tracked writer merely to coordinate this queue.

There is no periodic supervisor, heartbeat, live polling loop or extra review of every intermediate change. A worker sends one completion handoff to this coordinating task after verified publication. That message wakes the coordinator for a bounded dispatch turn: independently verify actual remote identity, clean state, receipt/attestation provenance and the assigned slice's completed acceptance, then launch the next fresh task with its exact scoped goal. Reuse retained terminal evidence; do not rerun a successful compiler tower merely to dispatch.

Before launching, check existing task/dispatch state so a duplicated handoff cannot launch a second writer. If an ordinary completion message is delivered before the previous task becomes idle, finish that bounded handoff check before granting the checkout to the next writer. Update lifecycle/next-goal facts in the publishing worker's candidate; the coordinator must not mutate the checkout while a worker owns it. A brief local ignored dispatch note may retain task IDs and publications; no new scheduler or repository status framework is required.

S01 through S08 are authorized without routine owner confirmation. A real missing prerequisite is reconciled before the dependent slice; do not waive an acceptance criterion. The owner renewed continuation after S08 on 13 September: continue the current
roadmap while usage permits. The 14 September design assessment preserves S11
and inserts the dedicated CORE-DECLARATIONS-001 name-first migration as S12;
callable relations/resource lending moves to S13. Do not reuse the historical
stop-after-S08 rule. If a callback cannot be delivered, the worker saves the handoff and reports that limitation in its final response. There is no guarantee of background dispatch without a successfully delivered callback; do not claim the coordinator was notified unless the tool confirms delivery.

## Goal given to each fresh worker

The launch prompt supplies exactly one slice ID, its named semantic outcomes, the required predecessor publication, and this callback task ID. The worker creates a local `/goal` for **that slice only**, with no invented token/time budget, and begins implementation. Read this common contract, the assigned section of `post-refactor-slices.md`, AGENTS, project state, current architecture and relevant capability ledgers, workflow/validation/goal-authoring/review-language policies, both Buk standards and F# standards. Apply the Std skill to Std source/API work. Read the bounded canonical language/compiler owners identified by the slice; the historical refactor migration diary is not a new execution checklist.

The mission is end-to-end implementation and publication, not planning alone. Continue autonomously through normal build/test failures, reviewer findings, tool transients and context compactions. Choose ordinary implementation details within the ratified design without questions. A buildable helper, one package, or one internal semantic stage does not complete the slice. Do not start another slice, select later features, launch another product worker or create a supervision automation.

## Implementation discipline

- Use `pwsh ./tools/buk.ps1 ...` for every repository command. Start with status/identity and safe harness sync when the checkout is clean; verify origin/main ancestry. Never reset/clean/autostash, force-push or discard unknown work. Use the documented harness recovery route for a real remote race or failed push.
- Keep exactly one tracked integration writer: this worker. Independent analysis and read-only reviewers may run concurrently. A concrete bounded implementation helper may stage only under ignored `.buk/product-workers/<slice>/`, with a base hash and exact ownership manifest; the worker alone integrates. No competing builds/tests/formatting or shared-file editing. Implementation helpers are not independent reviewers of their own work. Delegate only when the dependency boundary saves work; no mandatory helper bureaucracy.
- Follow current semantic owners and the eight-assembly dependency graph. BodyBinding coordinates ordered demands; leaf algorithms belong in the extracted owners. Preserve opaque verification/admission and producer/verifier/consumer boundaries. Delete displaced implementations and callers atomically. No Legacy/New/V2/Compat route, backend semantic recovery, generic service record for unrelated dependencies or empty future file.
- The historical `source-inventory.json` and anchor map remain historical. Feature changes may add justified owner files/update current module map, compile order and architecture inventory; never regenerate historical hashes to evade checks. Keep documentation exemptions empty and FS1182 enabled. Every file/module explains what it is, what it does and why/how. Explain difficult invariants, ordering and failure mechanisms for the maintainer; avoid comments that merely restate simple code.
- Production Buk follows the final source/Std conventions using actually implemented features. All new/touched Std numeric uses have meaningful named const initializers. Do not replace ergonomic gaps with adapters, typed staging locals, duplicate authority annotations or numeric suppression when this slice is meant to repair their compiler cause. Preserve genuine explicit authority and semantic power-road choices.
- Follow root causes across all callers and neighboring producer/consumer paths. Use finite interaction cases for applicable authority, cleanup/failure/Panic, allocation/backing, execution/crossing, FFI, projection/public identity and bounded work. Do not add a giant Cartesian matrix or test every pure refactoring detail.

## Efficient validation and publication

During implementation, build and run focused regressions after coherent changes. Retain passing evidence unless code or a new finding makes it stale. Keep full-suite/verifier/native towers and formal clearance at the whole slice's terminal boundary. No routine preview review, full tower, S3 or publication per helper/internal milestone. Never reduce executable harness checks to make a slice pass.

The temporary global `deferred-combined` review policy disables per-slice reviewers and rereviews through the owner-authorized continuation. The writer applies both Buk standards and the F# standard when applicable, records exact hashes and the complete candidate paths in the attestation, and repairs every known confirmed finding. Preserve existing real reports without representing missing or incomplete review as clearance. Combined GPT Pro Web review remains deferred until the owner resumes it. Restoring `reviewPolicy.mode` to `strict` re-enables the retained independent-report gate.

Select the root profile from the assigned slice and carry every triggered obligation of its constituent outcomes. Record exact acceptance/test/artifact mappings in the appropriate existing capability ledger and handoff, distinguishing designed, implemented and qualified scope. Reconcile project activeGoal/rootProfile/nextGoal and remove stale blockers only on real evidence. Internal outcome order need not create another publication. A parent outcome with later required parts stays incomplete (for example NUMERIC after S04).

Run one matching terminal S3 on the settled candidate with the real publication attestation:

```powershell
pwsh ./tools/buk.ps1 identity
pwsh ./tools/buk.ps1 validate -Profile <slice-profile> -ReviewReport <actual-attestation.json>
pwsh ./tools/buk.ps1 publish -Receipt <emitted-receipt.json> -Message '<concrete implemented outcome>'
pwsh ./tools/buk.ps1 identity -Check
```

“One terminal S3” means one successful final gate, not permission to ignore a failed attempt. Repair failures and rerun what the harness requires; never skip, relabel or hand-author a receipt. No foundation profile for compiler work. If an available platform check fails it needs repair; unavailable target evidence remains explicitly open and cannot support full acceptance. Publication does not automatically mean every broader capability is finished.

## Completion handoff and stop

Only after the slice's required acceptance and harness publication are complete, verify origin/main and clean checkout. Preserve these fields in a concise ignored handoff file and send them to the coordinating task using `send_message_to_thread` (explicitly authorized by the owner):

```text
BUK SLICE PUBLISHED — Sxx
Task ID and slice goal:
Predecessor/base -> published commit and verified origin/main:
Clean checkout / remaining processes and writers:
Receipt path, SHA256, candidate tree/digest and profile:
Review-policy mode and attestation path/hash:
Each required outcome: criteria -> tests/native/source-free evidence:
Changed/deleted owners and relevant public/API changes:
Confirmed bugs fixed, or suspected finding disproved with evidence:
Updated lifecycle/next scheduled slice:
Remaining nonclaims/platform gaps and handoff-file path:
The assigned slice is complete. I will make no further repository changes.
Please verify this publication and dispatch only the next scoped worker.
```

Mark only this assigned goal complete and stop. The callback must not ask the user for routine permission or instruct the coordinator to skip verification. If required acceptance is incomplete, use `BUK SLICE NEEDS ATTENTION` with exact remaining work and reproducible blocker; do not send a publication-complete callback simply because a partial commit exists. Continue independent authorized work first where possible. If a platform approval/review rejects an action, report the actual reason and action; do not disguise it or treat a policy denial as a transient transport retry.

The coordinator verifies the report against actual state, carries only relevant remaining facts into the next fresh goal, and does not inherit the finished worker's exploratory context. This completion-driven handoff is the entire supervision mechanism.

## Current design reconciliation

[The 14 September assessment](fable-design-reassessment-2026-09-14.md) records
the fifteen proposal dispositions; [the live roadmap](roadmap.md) owns the
revised order. S11 remains the sole tracked writer for its assigned implementation.
A coordinator may prepare ignored, base-hashed documentation candidates; only
the worker integrates and attests them. No review agent or second tracked writer
is introduced. Source/standard edits join the worker's real settled candidate
and matching gate; they receive no invented standalone success receipt.

The subsequent owner declaration-consistency request is accepted in
[CORE-DECLARATIONS-001](name-first-declarations-plan.md). Dispatch fresh S12 for
the complete name-first migration after S11's verified publication/stopped
writer; dispatch fresh S13 for callable relations/resource lending afterward.
Both use gpt-5.6-sol/medium and the same completion-driven contract.
