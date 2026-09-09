# Autonomous compiler refactor goal — CORE-ARCH-001

CORE-ARCH-001 follows the [parallel execution plan](compiler-modularization/parallel-execution-plan.md).
The user authorizes private implementation workers under ignored
`.buk/parallel-refactor/`; root remains the sole tracked integration writer
and harness publisher. R02–R11 ordering governs integration and qualification,
while independent private implementation may overlap. Formal reviewers remain
independent and read-only. Group coherent owner migrations before focused checks;
retain exactly the A/B/C publication gates and keep supervision off.

## Remaining execution schedule — 9 September 2026

Exactly three large implementation/publication batches govern this refactor. A and B are published; C remains. This supersedes
all older per-sub-slice schedules and publication-checkpoint suggestions below;
historical receipts remain evidence for their actual published trees.

- **A — Frontend and HIR:** preserve the uncommitted AtomicBinding work; complete
  all remaining R02 families, direct declaration demands, prepared body/initializer
  runners, summaries and Binding orchestration; delete BodyBindingServices. Close
  R02 before R03 schema/facts/lowering/normalization, independent verifiers and
  opaque VerifiedHir admission. Include these scheduling edits in A.
- **B — MIR, projection and compiler services:** R04 raw workers/materialization/
  borrow, R05 verification and opaque admission, R06 projection identity/source
  graph/bundle/trust/capsule/rehydration, then R07 imported adapters and host services.
- **C — Codegen, LLVM and final settlement:** R08 layout/ABI/runtime/link planning
  and native input admission; R09 LLVM module/function decomposition; R10 removal
  of backend semantic recovery with producer/verifier/consumer changes together;
  R11 all architecture/documentation obligations, empty header ratchet and current
  subset qualification. Publish, then stop without deferred feature work.

R00/R01 and R02a1/R02a2 are closed. R02–R11 are internal architecture milestones,
not individual release units. Work directly in the saved F:\Buk checkout with one
writer. Never reset, clean, autostash or replay applied extraction scripts.
Implement the WHOLE batch, then obtain at least three independent read-only reports
collectively covering required correctness/architecture/evidence/ergonomics and
maintainer-documentation lenses. Fix confirmed findings; obtain only targeted
rereview. Run one matching terminal S3 with actual triggered obligations, commit
and non-force push through the existing harness, then continue to the next batch.
No routine preview review, full-suite/verifier/native tower, S3, commit or push per
helper, file, owner or stage. Builds and focused existing regressions maintain
buildability internally; full towers belong at the batch terminal gate. Repair
failed checks; never skip or relabel them. Do not alter executable harness validation
semantics to reduce cycles. No LOC/time/token threshold creates another batch.


**Ready saved handoff, 8 September 2026.** Input compiler:
`b53f2ebc5b5e53ed1afef57ead526a8e9847bf3f`; the documentation publication may be a
later descendant. This replaces the prior executable five-product-group goal.
Constants/indexing remain unfinished. Refactoring comes first, then a separate
owner discussion before further functionality. This document launches nothing.
No token or time budget was requested.

## Ready-to-paste goal

```text
/goal Execute CORE-ARCH-001 in F:\Buk: complete the comprehensive compiler
modularization and maintainer documentation in
roadmap/compiler-modularization/plan.md, R00 through R11, using its component
specifications, compiler-module-map.json and b53f2ebc reconciliation. Implement
every prescribed boundary, remove displaced implementations, document every
production compiler file/module and difficult algorithm, enforce the rules through
the existing harness, and qualify the current language/compiler subset. Work
through exactly the three batches above: implement a whole batch, obtain
at least three independent read-only reviews, fix confirmed findings, perform
targeted rereview, run one matching terminal S3 for the settled candidate, commit
and non-force push through the harness, then immediately pick the next batch.
Continue until R11 is complete; then stop and report. Do not start deferred
constants/indexing/inference or other product work. The owner will discuss the
next feature goal separately. Do not create another task or recurring automation.
No routine confirmation pauses are needed.

START AND AUTHORITIES

Read AGENTS.md, project state, compiler architecture and relevant capability
ledgers; roadmap/roadmap.md; development workflow, validation, goal-authoring,
review-language and F# standards. Apply both Buk code standards to preservation
and every review; use the Std skill if production Std is touched. Language owners
still define semantics. The goal changes compiler organization, not the freeze.

Read compiler-modularization/plan.md and reconciliation.md once, then the bounded
component specification needed for each checkpoint. The module map owns physical
paths and compile order. declaration-completion.md overrides the historical
frontend's older declaration/body-cycle descriptions. Its R01a/b/c and R02a/b
substeps are the prescribed buildable route. source-inventory.json records current
baseline bytes; source-anchor-map.json maps historical locations. Never copy
archived source over current code. Execute the settled architecture; inspect
current symbols/callers rather than restarting a general planning exercise.

Use pwsh ./tools/buk.ps1 ... as the only repository command entry point. Begin
with status and identity -Check. Reuse the handoff's verified publication receipt
and baseline inventory; do not rerun the unchanged compiler tower for R00. If
exact main is clean but behind, use sync. Follow the reviewed candidate sync
route otherwise; never reset, autostash, force or discard another writer's work.
Own the single writer role. Ask only for an actual conflict of authorization or
frozen design, or an indispensable external fact that cannot be recovered safely.
Routine implementation choices, compile errors, failed tests, review findings and
bounded plan corrections are work to resolve autonomously.

FIXED BOUNDARIES

Keep eight assemblies and one parser/loader/binder/HIR/MIR/backend/package route.
Use dependency-ordered F# modules, explicit compile items and concrete state.
Delete each replaced algorithm when its callers switch. No Old/New/V2/Compat
path, empty future module/project, service locator, visitor/pass framework or
replacement callback record. Coordinators sequence; owners decide. Relocating a
giant captured scope or wrapping it in CompilerContext is not a completed split.

Preserve semantic IDs, source evaluation/cleanup order, diagnostic identities and
precedence, phase admission timing/proof strength, projection identities, trust
and lazy loading, ABI facts and existing query work limits. HIR/MIR/Codegen checks
remain independent. Implement the exact .fsi boundaries and native physical-plan
moves in the component plans. Update actual ownership in the existing architecture
ledger as code moves; the target map is planning input, not another live ledger.

Preserve published declaration caches, lexical constant scope, actual-demand
application/body discovery, canonical application priority and idempotent late
cleanup. DeclarationCompletion sequences demand over real prepare/finish owners.
Its one typed ordinary-initializer callback closes genuine recursion with
BodyBinding; Binding wires it. It never imports BodyBinding. Family helpers do
not acquire arbitrary services. Preparation returns before recursive execution;
semantic context is synchronized on success and failure. Preserve constant
128/129 and type 256/257 depth boundaries without raising limits or stack size.
Use declaration-completion.md for exact state, request and buildable substeps.

Extract only functionality that exists. ExpressionInference gets current partial
inference, not deferred whole-call/defaulting work. Scratch and absent features
receive no stubs. Constants/indexing, IO, conversion, callables, storage, Std
modernization, Runtime and fresh-process qualification are not hidden objectives.
Retain their open acceptance and numeric debt; file moves promote no capability.

MAINTAINER DOCUMENTATION IS REQUIRED WORK

Apply the F# standard to every production compiler .fs/.fsi and top-level module.
Before the file's namespace/module, explain: What this file is; What it does;
Why and how. Name its actual responsibility, phase inputs/outputs, state lifetime
and dependency choice. A sole main module may share that overview when named
there; additional top-level modules need their own. Use // banners; attach ///
only to real declarations. Signatures explain contracts and hidden construction.

Document difficult/ambiguous code locally: recursive completion and stack shape,
caches/fixed points/cycle bounds, context fork/merge, ownership/cleanup joins,
trust/admission, ABI lowering and native failures. Explain the invariant and why
this approach works, including non-obvious failure behavior. Write for the
maintainer who has not read the session. Avoid copied generic banners, comments
that repeat the code, future promises and stronger claims than implementation.
Simple clear code needs no per-line narration. Documentation is part of each
implementation slice, not an optional final essay.

R00 adds the smallest header-presence ratchet to the existing architecture
checker/ledger: only byte-unchanged files from the fixed baseline may temporarily
await documentation. New/moved/edited .fs/.fsi files comply immediately. The
baseline path/hash set can only shrink. Use existing harness mutation tests;
no prose analyzer or analyzer dependency. Reviewers assess module coverage and
comment quality. R11 documents retained files too and empties the ratchet.

EXECUTION ORDER

R00: Adopt baseline; extend existing architecture inventory/checks, .fsi/ledger
checker fixtures and documentation ratchet. Capture only missing comparisons
needed for the next move. No compiler algorithm changes in this checkpoint.
R01: Shared type catalog/normalization with source AND imported callers;
declaration identities/state/preparation; concrete DeclarationCompletion.
Follow R01a/b/c. Remove both normalization duplicates. The existing body adapter
may remain only until R02 replaces it; do not claim its deletion early.
R02: Body state/families, prepared function/initializer runners, ordinary syntax
driver, summaries and Binding orchestration. Follow R02a/b; delete
BodyBindingServices. Both drivers contain sequencing, not relocated algorithms.
R03: HIR schema/facts, lowering, normalization, separate verification families and
opaque admission. Re-index facts after normalization.
R04: MIR facts/authority/relation inference/materialization and raw borrow owner;
remove verifier/transform/borrow cycles, preserving work counts.
R05: MIR contract/value/flow verification and explicit state, opaque phase
admission and callers; delete displaced Mir.fs/MirCore. Preserve trusted initial
lowering versus the actual later verifier proof strength.
R06: Projection identities/source graph, bundle/trust/capsule and rehydration.
Bundle owns authenticated capsule/selected-definition tokens; GenericVerify is
pure and earlier; Rehydration is later and cannot mint authority.
R07: Imported semantic adapters in Semantics; host package/request/report owners
in Compiler; one import path using R01's shared kernel.
R08: Codegen model/layout/ABI/runtime physical plans, backend admission token and
host SDK/link discovery boundary. Preserve one existing admission pass.
R09: LLVM module/function state and emission families; helper functions get
separate state. Native handles remain inside the LLVM assembly.
R10: Remove backend semantic recovery and unplanned shape decisions; consume
admitted Codegen facts, delete displaced helpers and enforce the boundary.
R11: Account for all original/new files and algorithms; close coordinator/state
boundaries, file/module/local documentation and its ratchet; update canonical
docs/ledger/checker ownership; qualify the current subset with triggered lanes.
No displaced-owner cleanup remains deferred. Preserve report-mode numeric policy
and unfinished feature/target claims. Stop after reviewed, validated publication.

REVIEW, VALIDATION AND PUBLICATION LOOP

Workstreams R02–R11 are internal milestones within A/B/C. Batch related
moves into the three required outcomes; neither one file per commit nor one giant
R00-R11 commit is required. Track completed and next substeps in existing
roadmap/state and handoff prose. Use focused S0/S1 builds and existing invariant
tests while editing. New tests must cover missing boundaries/defects, not mirror
moves. Exercise depth/context/cache/demand cases when that state/runner changes,
not after every unrelated edit. Reuse unchanged historical evidence honestly,
never as certification of changed code. Avoid redundant towers, benchmark suites
without a cost question, and compiler tests for prose-only handoffs.

Freeze the candidate and obtain at least three independent read-only reports.
Requests name local paths, the exact invariant and finite expected behavior per
the neutral review policy. Collectively cover correctness, architecture/state/
trust and evidence/harness. One existing reviewer also reads changed owners as a
fresh maintainer, checking comments against code. No fourth reviewer is needed.
All acknowledge exact current general Buk, Std and F# standard hashes. Buk source
or public API changes also get the required independent ergonomics review. Lenses
are not permanently tied to one reviewer identity. Fix findings and request
targeted rereview. Root opinion or unavailable review is not independent clearance.

Choose one root profile per the plan and actual changed invariants, plus required
conditional lanes. Foundation is for R00 only if compiler/executable semantics
are unchanged. F# implementation changes, signature/file moves and final compiler
comment sweeps use the matching compiler profile. R11 uses semantic-core with
actually triggered borrow/projection/native/platform checks, not the deferred
strict whole-Std gate. Preserve current configured obligations and numeric modes;
do not choose a cheaper profile to avoid an applicable failure.

Use identity, real reports and the existing attestation schema, then validate
-Profile <selected-profile> -ReviewReport <real-attestation>. One successful
terminal S3 certifies a settled publication. Record failures; fix the cause,
rereview affected content and settle a new candidate before retrying. Publish
with the emitted receipt and a concrete outcome message. Verify remote identity
through the harness, then continue directly. Never invent receipts, skip failed
tests, force push, silently commit a subset or request routine confirmation.

At completion report commits, ownership/state/constructor changes, documentation
and checker closure, actual tests/receipts and preserved limits. Remaining
CORE-CONST-001 then full CORE-INDEX-001 and CORE-INFERENCE-001 lead the next
product group. Report this follow-up without starting it.
```

The [main plan](compiler-modularization/plan.md) defines exact gates/completion;
[the reconciliation](compiler-modularization/reconciliation.md) records the
partial baseline. The [Std modernization plan](stdlib-modernization-plan.md),
role-named numeric constants and strict integration remain accepted later work.
