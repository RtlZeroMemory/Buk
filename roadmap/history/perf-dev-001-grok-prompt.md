# Grok worker prompt — PERF-DEV-001

Finish PERF-DEV-001: make the Buk compiler measurably faster on real existing
Std/generic/native programs, validate the complete change, publish it and stop.
You are the sole integration writer. Work in `F:\Buk`; no `/goal` is needed.

S11 and the modular test suite are already integrated and pushed. The verified
starting point is main/origin/main `6b728365364cd905e4fbf42101a56d560eec10ae`,
after S11 `1ba59a9`. Do not repeat the merge. Inspect any newer state and the
initial documentation changes; preserve this reconciliation and plan in your
candidate. Automatic Codex dispatch and reviews/GPT Pro/adversarial review
agents remain paused. Continue autonomously through this assignment without
routine permission pauses; do not launch other workers or begin S12.

Read these first:

1. `AGENTS.md`, `status/project-state.json`, `status/compiler-architecture.json`.
2. `roadmap/history/strategic-reconciliation-6b72836.md` — verified evidence and source
   investigation, including an already reproduced harness issue.
3. `roadmap/history/development-throughput-plan.md` — your bounded execution and
   acceptance plan; follow its corpus, measurement rules and scope.
4. `compiler/query-engine.md`, `development/agent-workflow.md`,
   `development/validation-policy.md`, `development/fsharp-code-standards.md`;
   read both Buk source standards before changing Buk fixtures/source.

The investigation is already done far enough to avoid starting with a broad
repo survey. Follow the native path: NativeBuild creates CompilationWork,
PackageCompilation compiles dependencies, and SourceFreeCompilation compiles
the consumer. Service.queryBaseline alone stops at CodegenUnit and misses
package/object/link costs. QueryRecord has no duration fields yet.

Instrument those existing owners with opt-in, correctly nested measurements
and one small harness entry. Separate phase computation, fingerprint/rendering,
allocation, package repetition, linking, process startup and F# rebuild costs.
Use three comparable quiet-host samples and the plan's fixed corpus. Freeze
baseline, noise policy and concrete targets before optimization. More parallel
tests are not a compiler speedup.

Start by measuring visible repeated work: leaf HIR is lowered/verified again
during final package emission; dependent ABI planning repeats; import/header
discovery reparses sources; preliminary/final projections repeat normalization;
native results eagerly render HIR/MIR/LLVM text. The plan gives the exact
owners and safe repair boundaries. There is already a per-build dependency
dictionary. Do not add another or extend it across contexts. Select one or two
coherent measured improvements, reuse exact admitted immutable results, and
preserve public raw-input checks. Persistent caching, a daemon, parallel binding
and broad modularity work are outside this task.

One small integration repair is required: Assert-ReceiptTestEvidence accepts a
claimed category subset if its listed names passed in the full TRX. A synthetic
one-case MIR claim was accepted. Bind completeness to current discovery and
verified build/case identity; retain strict negative checks and filtered fallback
where theory discovery is ambiguous. The two saved merged suites passed all
2,517 cases, but no combined S3 receipt was located. Do not invent retrospective
clearance; the final gate must qualify your actual combined candidate.

Work in coherent batches. Keep a short progress.md recording facts, hypothesis,
next experiment and measured outcome. After two similar failures, a migrating
error, or about 30 minutes without new evidence, stop patching: trace the full
producer-to-consumer path and every caller, identify the earliest failing
contract, compare actual/expected identities and lifetimes, then choose one
discriminating experiment. Fix the owning boundary. Do not keep changing source
spelling, adding verifier exceptions, dumping entire IRs or rerunning full suites.
Remove an optimization that does not pay off. Raise a genuine blocker with its
evidence rather than cycling; continue independent work where possible.

Preserve exact generic/default selection, ownership/cleanup, source-free and
authority checks, target/ABI identity, deterministic diagnostics, cancellation,
work bounds, eight assemblies and FS1182. Use focused regressions while editing.
Retain every test scenario/oracle; report optional residual-matrix scheduling
gains separately from compiler latency. Do not hide losses with warmer caches,
different output requirements, higher parallelism or weaker validation.

Finish with reproducible before/after compiler results, a compact acceptance
report, truthful roadmap/status updates and the required author attestation.
Run triggered harness negatives and one successful settled stdlib-core S3,
repairing any required failures. Publish through `pwsh ./tools/buk.ps1 publish`,
verify fresh origin/main and clean state, and write
`.buk/product-workers/PERF-DEV-001/handoff.md` with identities, receipt hashes,
results and remaining limitations. Report completion and stop. S12 comes later.
