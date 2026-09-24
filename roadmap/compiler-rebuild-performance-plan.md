# COMPILER-PERF-001 — faster compiler rebuilds

**Owner-authorized, 23 September 2026.** Start after S20 is published and its
writer has stopped, in one separate worktree alongside the next main slice,
BKI-CONTRACT-001. Primary outcome: materially faster F# compiler edit/build/test
cycles. Also measure the time Buk takes to compile Buk programs. These are
separate results; generated-program runtime is a correctness/regression control.

This is a new bounded implementation slice. It does not reopen the published
[PERF-DEV-001 work](history/perf-dev-001-acceptance.md), replace the
[language queue](roadmap.md), or authorize another whole-compiler audit.

## S20 acceptance disposition

The owner accepted finishing S20 with its measured harness gains and moving
the remaining compiler timing work here. Preserve the original targets and
misses as history: warm 4.664s versus 4.6s; Semantics body edit 52.801s versus
25.85s. They are accepted limitations of S20, not retroactive passes. All S20
correctness, scenario, genuine-review and strict publication requirements remain.

Retained S20 baseline: warm 4.154s; docs edit 54.722s; test edit 55.025s;
behavior-changing Semantics edit 51.710s. Latest reported docs/test medians are
4.497s/22.877s before the final ancestor-dedup refactor. The leaf measurement
25.484s is a single sample, not a median. Preserve candidate/probe differences.
Re-establish this slice's baseline on the actual published S20 commit.

Prior evidence lives under `.buk/product-workers/HARNESS-DEV-LOOP-001/` and
`.buk/product-workers/S20-SOL-HIGH/reviewers/R3/reference-identity.md` in the
main checkout. Copy only named evidence into the worktree's ignored evidence
directory, verifying hashes; never copy build stamps, bin/obj or receipts as
authorization to reuse a build.

## Execution and isolation

- One fresh `gpt-5.6-luna` / `xhigh` task owns this worktree. It spawns three
  independent `gpt-6-sol` / `high` review subagents inside the same task.
  Astra coordinates decisions and final reconciliation through callbacks.
- Start from the verified published S20 commit in a managed worktree of saved
  project `55cf5b66-b93b-45ec-b50f-3a3a1333a21d`. Record actual task, worktree,
  branch, base and candidate identities at dispatch. Use a `codex/` branch.
  Do not inherit dirty main sources or start this task before S20 completes.
- Main keeps its own sole writer and publisher. This task edits and builds
  only inside its worktree, with local bin/obj, fixtures, outputs and `.buk`.
  Do not change shared Git configuration/hooks, SDK installations, global caches
  or main's files. Resolve paths from the assigned worktree, never hard-code
  `F:/Buk` as an implementation root.
- Coordinate finite heavy-build and measurement windows with the main writer
  by request/release callbacks. A timing window requires acknowledgement that
  competing builds/native suites are idle. Main's settled publication has
  priority. Continue source analysis and review outside those windows. Keep
  evidence of host contention; no polling loop, new scheduler or benchmark
  daemon. Isolation of files does not isolate CPU, RAM or disk pressure.
- Only the coordinator launches successor tasks. Worktree completion is branch
  readiness, not publication to origin/main.

## Existing owners and constraints

Read current state, architecture/capability ledgers, AGENTS, the execution
contract, workflow, validation/review policies and both source standards.
Use the [F# standards](../development/fsharp-code-standards.md),
[query contract](../compiler/query-engine.md) and
[existing throughput methodology](history/development-throughput-plan.md).
Historical model, syntax and deferred-review directions in older plans do
not override today's execution contract.

Rebuild ownership is [buk.ps1](../tools/buk.ps1) and
[harness-state.ps1](../tools/harness-state.ps1), the solution/project graph,
Directory.Build/Packages inputs and actual SDK/compiler inputs. Compiler runtime
measurement already exists in `measure native|session`, CompilationHost,
SemanticOperations, NativeBuild and their existing measurement DTOs. Reuse it.
Keep one production compiler path, phase ownership and strict evidence model.

Do not start with a cache, PE normalizer, extra project, daemon or toolchain
upgrade. Do not treat public API similarity or an unchanged timestamp as a
compile identity. Never trade ownership/trust/diagnostic checks for speed.

## Phase 1 — one comparable baseline and one selected mechanism

1. Record published base, hardware, SDK/F# versions, build flags, target,
   process/concurrency settings, outputs and input identities. Keep restore,
   MSBuild evaluation, F# compilation, copying/hashing and test execution costs
   separate. Use phase/build timing available from the actual tools before
   adding instrumentation. Do not sum nested inclusive spans.
2. Freeze fixed probes: unchanged focused test; docs edit; test-source edit;
   a real private-body change in Semantics; a real MIR-body change; and a
   public/internal-friend or inline change that must invalidate consumers.
   Body probes must affect an observable test result. Include the retained
   ProjectionGenericVerify probe and another owner, rather than optimizing
   only the known fixture. Expected mutation failures are not passing tests.
3. Establish original source/output/stamp state untimed between probe classes.
   Use three serial samples for the relevant before/after comparisons, median
   and range; allow five only for demonstrated noise. Retain every valid sample.
   Record one clean-build control separately; do not repeat full suites merely
   for timing. New before/after samples use the same fixtures and conditions.
4. Reuse the [existing corpus recipe](history/perf-dev-001-corpus.json) for Buk runtime
   controls: tiny, one Std consumer, generic source-free producer/consumer and
   Rift or Weave. Use existing native outcomes. Separate compiler request wall,
   startup, link and executable runtime, cold processes and retained sessions.
   Measurement alone satisfies this secondary inventory; a runtime speedup is
   not required unless the chosen intervention changes that path.
5. Choose one measured owning mechanism, with at most one evidence-backed
   alternative. Record removed work, plausible lower bound, tradeoffs and exact
   acceptance before implementation. First investigate actual F# compile cost,
   repeated graph work and dependency/interface boundaries. A module/project
   layout change needs measured benefit and preserved semantic ownership;
   avoid broad extraction or splitting projects merely to improve one probe.

Aim for 2x faster representative compiler-body edit loops, carrying forward
S20's ambition. Set credible release gates from the fresh phase-cost baseline
before optimizing: the initial planning floor is at least 30% lower combined
geometric-mean wall for the fixed Semantics and MIR body probes, with both
improving beyond measured noise. Docs/test wins alone cannot complete this lane.
Freeze warm, clean-build, memory and actual Buk compiler-runtime regression
bounds at the same time; initial runtime guidance is no more than 5% median
regression beyond the measured noise band. If these are physically inconsistent
with the measured opportunity, send the concrete pre-implementation decision to
the coordinator. Never move a frozen target after seeing the result.

## Phase 2 — implement the smallest sound improvement

Preserve S20's explicit test selection, content-based invalidation, complete
implicit/explicit inputs, fresh output verification and honest evidence.
Reduce work where actual dependencies permit it. Compilation dependencies and
runtime copy dependencies remain distinct. Reused consumers must execute the
new producer implementation, including downstream copied artifacts.

The S20 investigation already rejected these as sufficient fixes:

- A full-chain single-process Rebuild measured 50.945s median.
- `NoOptimizationData=true` measured 55.591s and still changed references;
  the option was reverted.
- One new ProjectionGenericVerify `.fsi` cannot remove generated-name changes
  found in other modules, including an existing `.fsi` owner.

R3's retained pair had equal F# signature/optimization payloads and equal
`#~`, `#Blob`, `#US` streams, but 14 internal generated method names, the MVID
and PE header fields changed. Semantics grants friend access to Buk.Tests.
These observations identify an opportunity, not a safe general equivalence rule.

If considering a consumed-reference identity, first prove the exact boundary
against F# binding, internal/friend access, already compiled consumers and
inline/optimization dependencies. Reuse a supported producer/toolchain facility
if one meets it. A custom identity requires a separate concrete coordinator
design disposition before implementation, a small admitted input domain and
conservative fallback for unknown metadata, resources, graph or toolchain.
Source searches and generated-looking names alone cannot establish irrelevance.
No stripping metadata or approving only the known 14 names to pass the probe.

An implementation that reduces actual compilation cost without changing this
identity boundary is equally eligible. Remove failed experiments completely.
No generated-program optimizer campaign, language change, persistence engine,
new .bki format or broad compiler rewrite belongs in this slice.

## Phase 3 — qualify and review

Use the existing harness fixtures and focused tests; add cases for changed
invariants rather than a second validation framework. Applicable controls:

- Same-mtime body changes and original restoration; added/deleted inputs;
  transitive compile/reference and implicit ancestor/import/response inputs.
- Public API, internal/friend API, inline/optimization body, attributes, generic
  constraints and referenced resources invalidate exactly the relevant reuse.
  Unknown or unsupported forms rebuild/reject reuse conservatively.
- Missing/corrupt native/config/managed outputs and runtime copies; failed or
  interrupted builds; stale restore, SDK and build settings; mid-run changes.
- Source-free generic/opaque and native behavior, ownership/cleanup and
  diagnostics remain correct. A changed producer must be observed by reused
  consumer execution. Test discovery/counts and numeric/review/receipt gates
  remain intact. Normal builds keep FS1182 and warnings-as-errors.
- If optimizing actual Buk compiler work, add the matching Query/admission/
  lifetime checks at its owner; preserve raw-input verification and .bki trust.

Repeat only the affected fixed benchmarks after the candidate settles. Show
phase/work-count changes, medians/ranges, exact identities, all misses and
memory/runtime tradeoffs. Instrumentation alone is not delivery.

Three independent Sol High subagents review the final candidate:

1. Dependency/reference correctness, F# interface/inline/friend contracts and
   compiler semantic preservation.
2. Harness inputs, copied outputs, failure/recovery, test/receipt integrity and
   worktree isolation.
3. Measurement validity, representative coverage, performance bounds, runtime
   regressions and architectural cost of the proposed mechanism.

Each uses `spec-alignment`, `strategic-maintainability` and `test-adequacy`, with
real reports, standards hashes, findings dispositions and final rechecks.
Researchers do not independently clear their own implementation proposals.

## Handoff and integration

When the branch is complete, save a handoff with base/commit/content identities,
changed paths, raw measurements, actual tests, three reviewer identities/reports,
remaining limits and overlap with current main. Send
`BUK WORKTREE READY — COMPILER-PERF-001` to coordinator
`01a0c230-ecd9-7021-bfa1-8763b824628e`, then stop all writes/builds. Do not push
or merge main or label this callback `BUK SLICE PUBLISHED`.

The coordinator integrates the ready branch at the next safe main boundary.
BKI-CONTRACT-001 retains its order and ownership; if performance work is not
ready, ordinary eligible product work continues. Reconcile conflicts through
the sole assigned main writer, recheck affected correctness/measurements and
obtain genuine acknowledgements for the actual integrated candidate. Branch
evidence never authorizes an unreviewed merged tree.

Run one matching strict `stdlib-core` S3 on the settled integrated candidate,
including triggered harness checks, then publish through the harness to
origin/main. Avoid a duplicate full terminal tower on the worktree solely for
branch readiness; focused branch evidence and final main qualification have
different roles. Preserve all receipt and reviewed-identity requirements.
Only verified main publication completes this slice.

Keep progress callback-driven. After repeated failed approaches, return a
measured limitation and concrete scope decision; do not extend into an endless
benchmark loop. Preserve the owner-accepted S20 gains and the product queue.
