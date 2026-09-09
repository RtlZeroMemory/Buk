# CORE-ARCH-001 parallel execution plan — historical

**Completed:** all A/B/C publications and R00–R11 are closed. This document records
the refactor's implementation schedule; it no longer dispatches work. Current
product slices use the [single-slice dispatch contract](../autonomous-product-execution-goal.md)
and keep the architectural boundaries preserved here. The original instructions
below are retained as history, not current pending tasks.

Owner steering: 9 September 2026. This changes execution scheduling, not the
accepted compiler architecture or the three remaining publication batches.
Persist this document as `roadmap/compiler-modularization/parallel-execution-plan.md`
before relying on it across executor context resets. Include it in Batch A.

## Decision and scope

Use the current Astra Medium executor as the sole integration writer and harness
operator, plus up to three implementation subagents working on separate compiler
subsystems. Subagents must produce code, not another round of exploration or
review. Their private output lives under ignored `.buk/parallel-refactor/`.
The executor alone applies changes to tracked source, resolves shared contracts,
runs checks and publishes. No new user tasks, worktrees, orchestration software,
standing supervisor, extra assemblies or language features are needed.

The user explicitly authorized implementation delegation. This supersedes the
older restriction that all specialists must be read-only, only for the private
implementation work described here. Formal batch reviewers remain independent
and read-only. One writer still owns the actual candidate under validation.

Exactly A (remaining R02 + R03), B (R04-R07), and C (R08-R11) remain. Implementing
a later subsystem privately may overlap an earlier batch. Integration and
qualification retain the dependency order; no B source enters the publication
candidate before A publishes, and no C source before B publishes.

## Start now: four useful work streams

| Owner | Work now | Why it can run concurrently |
| --- | --- | --- |
| Executor | Finish all remaining R02: body families, direct declaration calls, body/initializer runners, FunctionSummaries, ExecutionBinding, thin Binding orchestration; delete BodyBindingServices | This is the tightly coupled source and state transition already in progress. Retain its current context and ownership. |
| HIR implementation subagent | Complete R03 in private staging | Current HIR consumes `ExecutableProgram`/`BoundModule` from SemanticModel and does not reference Binding, BodyBinding or FunctionSummaries. |
| MIR implementation subagent | Prepare complete R04-R05 in private staging for Batch B | The MIR monolith and raw workers are separate files with a stable public HIR input. Final adaptation waits for integrated A. |
| Projection implementation subagent | Prepare complete R06 in private staging for Batch B | Projection does not depend on MIR. Its schema, identity, codec and verification can be separated while the frontend changes. |

Do not divide the actively changing Binding closure among simultaneous workers.
Do not split a verifier closure among workers before its shared fact types exist.
After HIR is delivered, reassign that worker to the Batch B services/imports
package if useful; the executor continues integration rather than waiting idle.
Use available slots; a temporary slot limit changes dispatch timing, not the plan.
Inherit the executor's configured model/effort; no model migration is part of this.

## Exact ownership and integration contracts

`compiler-module-map.json` owns physical paths and compile order; audit documents
own invariants. Do not turn their logical module names into different paths.

### A: frontend and HIR

Executor owns existing `src/Buk.Semantics/Binding.fs` and `Binding/*`, eventual
`Binding/Binding.fs`, source model changes, all project files, call sites, tests,
architecture/status and scheduling documents. Keep the one initializer callback,
prepared-runner lifetime, semantic-context synchronization, ID allocation,
diagnostic order and existing query bounds intact.

HIR worker takes current `src/Buk.Semantics/Hir.fs` and delivers the prescribed
`src/Buk.Semantics/Hir/` owners: model, facts, authority, lowering, types,
relations, call contracts, expression and ownership checks, verification signature
and implementation, and public facade. Preserve externally used HIR type
identities and API. `HirVerification` alone constructs opaque `VerifiedHir`.
Preserve prepareTypes -> normalizeProgram -> indexNormalized -> summaries ->
checks -> admission. Do not make HIR facts retain binder state or callbacks.
The executor supplies the ordered project-file splice and any necessary external
caller adjustments. R02 closes before integrated R03 qualification, even though
both were authored concurrently.

### B: MIR, projection, services

MIR worker owns staged replacements for `src/Buk.Mir/Mir.fs`, `MirModel.fs`,
`MirTransforms.fs`, `MirBorrow.fs` and new MIR owners in the module map.
Internal order: facts/authority -> relation inference -> materialization/borrow
-> verifier families -> opaque admission. Delete displaced MirCore ownership;
raw workers never construct admitted phase values. Executor owns `Pipeline.fs`
integration and external call sites. Preserve diagnostics, loan checking,
relation/work bounds and initial versus transformed authority provenance.

Projection worker owns staged replacements for `src/Buk.Semantics/Projection.fs`,
`ProjectionContracts.fs`, `ProjectionEncoding.fs`, `ProjectionApiDiff.fs` and
prescribed `Projection/*` owners. Deliver identities/index verification, source
graph, declarations/generic bodies, bundle authentication, rehydration and facade.
Pure generic verification returns checked raw data; only bundle authentication
constructs the accepted capsule/selected-definition values. Preserve serialized
identities, trust decisions and lazy loading. Share the exact capsule-selection
API with the services worker as soon as it is concrete.

Services worker, once a slot is free, owns staged extraction from
`src/Buk.Compiler/Service.fs`, `ServiceModel.fs`, `CanonicalFixes.fs` into the
planned Compiler host/package/operation owners and Semantics `Imports/*`.
It consumes agreed public HIR and authenticated projection APIs. Executor owns
all shared models/caller integration and `.fsproj` changes. Do not invent a
temporary raw-generic-body bypass to avoid waiting for authenticated selection.

Integrate MIR R04 then R05, Projection R06, then import/host R07. Share concrete
API declarations early without creating empty tracked stubs. Source inspection
and staging can overlap; this integration order does not require serial authoring.

### C: physical plans, LLVM, documentation

Executor owns ABI/layout/link/admission integration from `src/Buk.Codegen/Codegen.fs`
and `CodegenModel.fs`, `Codegen.fsi`, `LinkPlan.fsi`, project files, BackendApi,
LlvmModule and host discovery placement in CompilationHost.

One worker owns `RuntimePlan.fs`/`RuntimePlanModel.fs` extraction into actual
runtime programs, independent program verification and remaining physical plans.
Another owns existing `src/Buk.Backend.Llvm/Backend.fs` decomposition into the
prescribed state/types/storage/cleanup/emission/function/lowering owners.
Establish module/function state and the two value-recursion signatures before
further splitting LLVM family work. Keep one owner for each shared schema;
explicitly transfer ownership when a later step needs to change it.

The executor and workers agree the concrete physical-plan fields, their producer,
verifier and consumer before removing LLVM semantic recovery. Do not delete real
ABI, scope, slot or cleanup behavior merely because its old owner is displaced.
Admission still precedes LLVM context creation. Integrate R08 -> R09 -> R10.

A spare worker can document genuinely retained, unclaimed production files in
private staging, following the maintainer what/does/why-and-how requirements.
Do not edit files another lane is still extracting. R11 then closes the actual
architecture inventory, header ratchet and complete documentation, followed by
C's qualification and publication. Stop before deferred product features.

## Minimal staging and handoff protocol

Each worker uses `.buk/parallel-refactor/<batch>/<lane>/` with a source snapshot,
candidate files and one short `handoff.md`. This is temporary working material,
not an alternate compiler route or a new tracked framework. It is never included
in project compile items or independently passed off as a validated compiler.

At dispatch, record source paths and SHA-256 hashes from the actual current
checkout, including applicable uncommitted work; do not use a stale HEAD copy.
Workers edit only their own ignored directory. They may inspect callers and
contracts read-only, but run no builds, tests, formatter, Git operation or harness
command. No whole-repository snapshots are required.

The handoff contains actual candidate files, original hashes, final path/deletion
list, ordered compile items, public API/caller changes and relevant existing test
selectors. State what remains unvalidated. Preserve existing regressions and
maintainer comments. Return one complete subsystem or a coherent buildable owner
group if compiler feedback is needed, never dozens of helper-sized publications.

The executor checks original source hashes before applying replacements. For a
changed shared input, reconcile the specific contract or return that bounded
repair to its worker; never overwrite current work with a stale full-file copy.
For any snippet in a shared monolith, require a unique source anchor and matching
original text, and apply only the intended region. Reconcile rather than replay
a stale extraction script. Delete displaced code as its callers switch.

Workers continue private implementation while the executor validates a fixed
tracked candidate. The executor performs no tracked edits, formatting or
integration during build/test execution or while review/S3 identity is frozen.
No extra process, lock service or runner is needed for this discipline.

## Check cadence: spend time on changed behavior

Observed executor records show repeated approximately 44-47 second Release
rebuilds, overlapping 100-400-test selections, and truth/format cycles after small
extractions. The harness deliberately hashes the prospective input set and uses
`-t:Rebuild` when that set changes. Its `test` command already calls
`Ensure-ReleaseBuild` and then runs `--no-build`. Do not weaken this evidence rule
or introduce direct dotnet routes as a speed shortcut.

- Finish a coherent owner group and its callers before a focused checkpoint.
  A helper or small source move alone does not require a test cycle.
- Settle necessary source, project-list and ownership-ledger updates together;
  format before building. Keep scratch progress in `.buk/core-arch-progress.md`.
  Avoid rewriting tracked roadmap prose after every helper: even documentation
  changes invalidate the conservative build input stamp.
- Invoke the harness test with the union of relevant existing selectors once;
  it builds when needed. Use build alone for useful compile feedback, then reuse
  that unchanged build for tests. Do not separately force a second build.
- Trigger the declaration plan's small preservation set when runner/state
  representation changes: 128/129 constants, 256/257 source-type limits,
  lexical masking, cached failures, body-only discovery, late cleanup and
  bounded ownership queries. Do not run it after every mechanical relocation.
- For new HIR/MIR/admission, projection or native boundaries, run the affected
  existing verifier/negative-path/native checks at coherent integration points.
  Choose cases for the actual invariant; do not repeatedly select every generic
  or cleanup test simply because those words occur somewhere in the compiler.
- Repair real failures and rerun invalidated checks. Stale binaries, skipped
  failures and unexecuted reports are not evidence. Keep harness execution serial.
- At whole-batch settlement, finish required independent reviews, targeted
  repairs/rereview and truth reconciliation, then run one matching terminal S3
  and harness publish. A failed or invalidated terminal run must be repaired;
  “one S3” forbids redundant successful cycles, not necessary failure recovery.

At least three independent read-only reports still cover the integrated batch
and all required lenses/standard hashes. Implementers do not clear their own
work or count their handoffs as independent review. When slots are occupied,
finish/pause implementation workers and dispatch fresh reviewers at the batch
gate. No preview-review loop is introduced.

## Persist and continue

Executor installs this plan and links it from AGENTS.md, the saved executor goal,
the modularization plan and roadmap, and agent-workflow.md. Clarify that the
single writer is the tracked integration writer and the previous strictly serial
R02-R11 wording governs integration/qualification, not private authoring. Include
these documentation edits in A, with no separate docs publication.

Keep a short dispatch list in existing `.buk/core-arch-progress.md`: lane, agent,
exclusive paths, source snapshot, current output and next integration boundary.
Use bounded follow-ups and ready notifications; do useful implementation while
waiting. If a worker blocks on a specific contract, resolve that contract or
reassign an independent package instead of repeatedly rediscovering the plan.

Success is more completed compiler ownership with less serial waiting. Four
agents do not imply a fourfold speedup: binder recursion, shared contract
integration and terminal validation remain serial. Judge progress by integrated
owners and accepted boundaries, not commits, helper counts or guessed LOC ratios.
