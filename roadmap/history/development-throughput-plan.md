# PERF-DEV-001 — compiler throughput before further features

**Current scope, 15 September 2026:** PERF-DEV-001 is settled in this candidate
on base `6b728365364cd905e4fbf42101a56d560eec10ae`. Results:
[acceptance](perf-dev-001-acceptance.md). Do not repeat the test-suite merge.
S12 follows publication. The [Grok prompt](perf-dev-001-grok-prompt.md) was this
worker's assignment.

## Outcome and scope

Make actual Buk compilation measurably faster on existing Std/generic/native
consumers, preserving diagnostics, ownership, emitted behavior and evidence.
Deliver measurement support plus one or two coherent, measured optimization
families through existing owners. Instrumentation alone does not complete this
lane. Test scheduling, F# rebuild time, compiler latency and generated-program
runtime are separate numbers.

The default direction is **remove repeated work within one compilation and
preserve already admitted immutable results**. Persistent caching, a daemon,
a second compiler, parallel binding, new assemblies, language changes, S12
syntax, broad Std rewrites and generated-code SIMD/LTO/PGO are outside this
assignment. A measured need can justify a small private helper extraction;
file length alone cannot justify a refactor.

Grok owns tracked integration and builds/tests. Reviews, GPT Pro and adversarial
review agents remain deferred. No routine confirmation or periodic supervision
is needed. Stop after verified publication and handoff.

## 0. Establish the candidate and repair the evidence boundary

Read AGENTS, project/architecture state, workflow/validation/F# standards,
[query semantics](../../compiler/query-engine.md), the reconciliation and this
plan. Read both Buk source standards before editing Buk fixtures or public
source. Retain type-first declarations until S12.

Record HEAD, remote main, changed paths, raw content/tree identity, OS/CPU/RAM,
SDK/LLVM/linker, target and runner cap. Reconciliation documents may be
uncommitted initial input; inspect and carry them into the final candidate.
Do not discard them, reset main or replay the old test-branch commit.

The merged suite has two retained 2,517/2,517 runs with zero skips/failures;
no merged S3 receipt was located. S11's receipt covers S11 only. Keep these
facts separate and qualify the actual combined candidate at the final gate.
Do not backdate an integration receipt or claim a later gate was the original
merge gate.

Repair `Assert-ReceiptTestEvidence`'s category-completeness gap using existing
discovery/evidence ownership. A saved claimed subset is not proof of current
discovery. Bind the selected filter, complete discovered case identities,
verified build/toolchain/target and passing TRX outcomes. Issuance and
publication revalidation must reject omitted, duplicate, wrong-category,
invented or stale cases, changed reports and inconsistent counts. Preserve
theory cases. If `--list-tests` cannot identify them unambiguously, retain the
existing filtered execution for that category rather than inventing matches.
Use the harness self-test and preserve a negative probe demonstrating the
original failure. This is a small integration prerequisite, not a harness
redesign. Compiler measurement can proceed independently of its repair.

## 1. Measure the actual compilation path

### Existing facilities and missing pieces

`SemanticOperations.queryBaseline`, exposed as `Service.queryBaseline`, already
times cold/retained session checks, explanations, CodegenUnit and release.
It does not measure dependency compilation, LLVM object emission or linking.
`QueryRecord` has no duration fields. NativeBuild creates separate
CompilationWork/QueryExecutor state, compiles dependencies through
`PackageCompilation.libraryCompiler`, then executes
`SourceFreeCompilationHost.compileSourceFreeModules`. Session-only profiling
would miss much of the work.

Extend existing Query/CompilationWork accounting with opt-in measurements and
explicit request propagation. Keep one accounting owner. Record nested phase
inclusive time and child/exclusive time, fingerprint time, call/work counts,
allocation where valid, and disposition. Accumulate repeated evaluations;
replacing the last record for a key must not erase prior work. Do not sum nested
inclusive times into a fake total. Close spans on failures/cancellation in
`finally`; record the actual outcome. Telemetry must not alter query keys,
IDs, diagnostic order, budgets, fingerprints or cache admission. Disabled
measurements should have negligible overhead.

Expose a small opt-in service/CLI route through `tools/buk.ps1` that writes JSON
samples. There is no benchmark command today: add only the route needed,
reusing the compiler project, manifest/output handling and service build.
No benchmark framework or always-running timed unit suite. Fresh native build
and the existing retained-session baseline are distinct modes; reject unsupported
mode/input combinations explicitly.

Measure these boundaries:

1. Harness input/output discovery, F# Release preparation and compiler process
   startup, separately from the compiler request.
2. Manifest/source/dependency loading and authority resolution.
3. Dependency parse/bind, HIR lowering/admission, MIR instantiation,
   specialization, primitive/codegen admission, and ABI/layout planning.
4. Projection construction/serialization, authentication/decode and generic
   import completion; count repeated package and module work.
5. Consumer stages, LLVM lowering/verification/optimization/object emission,
   rendering/fingerprints, artifact writes, link planning/revalidation/linker.
6. Native executable run, separately as end-to-end correctness cost.

For an expensive broad phase, add a few spans/counters at its existing owner
before choosing a fix. Separate MIR transforms from admission inside Pipeline;
do not label either as binding. Record process CPU, peak working set,
GC/allocation totals and report sizes. Managed allocations exclude native
LLVM/linker memory; state the limitation.

### Fixed representative corpus

Reuse existing successful programs and oracles. Stage inputs under
`.buk/product-workers/PERF-DEV-001/` and retain a small tracked manifest/recipe
with source hashes so the corpus survives temp deletion. Do not copy whole
test classes or create a second fixture library.

| Workload | Existing owner / observation |
| --- | --- |
| Tiny control | `tests/fixtures/native-spine/basic/buk.toml`; native build and exit 42; retained-session baseline separately |
| Ordinary Std consumer | One Map/Filter/Collect Copy case from `tests/Buk.Tests/IteratorTests.fs`; Kernel/Memory, exact native result |
| Residual ownership | `NativeCollectionTests.fs`, `owned collections discharge residual resource payloads`; one success, one failure and one panic/cleanup case, retaining exact exit/stdout oracles before measuring the whole matrix |
| Generic source-free | `NativeGenericTests.fs`, `S04 generic default associated prefix survives source deletion`; time producer and consumer separately, preserve deletion and native result |
| Real programs | `dogfood/Rift/buk.toml` and `dogfood/Weave/buk.toml`; reuse `NativeDogfoodTests.fs` grants, inputs and output/failure oracles |

Isolated compiler latency is the primary measure. Selected source-free/residual
tests may also supply end-to-end fixture timing; label setup/link/process costs
rather than treating TRX duration as a compiler phase. Do not invent cached
cross-process coverage.

Use the same Release/target/toolchain on a quiet host with no competing build.
Hold the merged xUnit cap at eight for suite comparisons; run isolated compiler
requests serially. Report three comparable samples, median and min/max; extend
to five only if noise warrants. Identify excluded warm-up samples; never drop
slow valid samples to improve a median.

Distinguish these lifetimes:

- Fresh compiler process and output: cold compiler state, possibly warm OS
  filesystem cache. Do not claim a cold disk or flush system caches.
- Repeated fresh Service.build requests in one process: warm JIT/runtime,
  currently new compilation work each time; this is not a retained native cache.
- Retained session on one immutable snapshot: use the existing baseline.
- Private-body, public-signature and nonsemantic edits: new correct snapshots,
  actual recomputation. If cross-snapshot cutoff is absent, record it and
  improve useful cold work; do not build an incremental engine here.

Preserve unoptimized samples and measurement-code identity before optimization.
Check instrumentation on/off overhead on tiny and Std inputs. Do not compare a
diagnostic-heavy baseline with a diagnostics-disabled candidate. Record F#
rebuild and suite costs separately; a phase baseline does not require three
full-suite executions.

### Freeze budgets before optimization

Write `baseline.json` and `decision.md` under the worker directory with corpus,
samples, noise rule, dominant cost, maximum plausible gain, chosen intervention
and acceptance numbers. A useful initial target is 20% lower isolated compiler
latency on two representative Std-heavy inputs, without a material regression
elsewhere. Replace that planning target only **before optimization**, justified
by the measured cost and possible gain. Freeze an aggregate comparison and
memory/allocation/retention bounds too, so a fast selected case cannot conceal
other regressions. Gains must exceed noise. Ordinary unit tests have no
wall-clock assertions.

## 2. Choose the smallest complete optimization

Inspect callers and measure the following candidates. This orders investigation
by safety and visible repetition; timing rank is not established. Select one
or two coherent families rather than applying every candidate speculatively.

| Candidate / owner | Minimal design | Preserved invariant |
| --- | --- | --- |
| Leaf HIR repetition: `compileLeafLibrary` → `emitPackageInterface` → `projectPackageInterface` | Pass existing admitted HIR at the internal boundary; keep public raw-input admission. | Exact BoundModule/context/HIR correspondence; hostile public inputs still verify. |
| ABI/projection repetition: `compileSourceFreeModules`, `compileDependentLibrary`, `projectionTarget` | Carry the exact immutable admitted CodegenUnit/ABI plan; reuse target-independent projection facts if material. | Final target/native/generic/closure contracts authenticate; preliminary and final products are distinct. |
| Import/header reparsing: `importedDeclarations`, `sourceFreeImports` | Reuse parse/header facts for the exact immutable snapshot within this build. | No foreign IDs, stale source, authority/target aliasing or changed diagnostics. |
| Measured Binding/ImportedGenericHir/MIR scans | One local index/worklist at the existing owner, with typed IDs and deterministic order. | Exact selection/ambiguity/rejection, cancellation and cumulative work accounting. |
| Dumps/fingerprints: NativeBuild, CompilerSession, Hir, MirAdmission, LlvmModule | Remove duplicate rendering or use demand-based text where callers allow; reuse a complete canonical representation if hashing is hot. | Requested text and fingerprint completeness remain; no mutable/native lifetime escape, identity hashing or verifier bypass. |
| Harness discovery / native launch | Remove measured redundant enumeration or launches, preserving verified source/output/toolchain/native closure. | No timestamp-only stamp refresh, missing output reuse or stale grants/link inputs. |

`libraryCompiler` already deduplicates dependencies within one build. Do not
add another dictionary to solve repetition between builds. SemanticContext,
imported catalogs, HIR/MIR and LLVM objects cannot cross new contexts simply
by extending cache lifetime.

Preserve S11's default dispatch repair: complete arguments include owner,
associated slots and method arguments; exact template/fulfillment/owner and
Instantiated-versus-Specialized contracts remain. Faster lookup cannot use
signature similarity or first-witness matching.

For each selected family, state measured cost and expected reduced work.
Implement one coherent change, run the affected correctness tests, then repeat
relevant corpus samples. Remove an optimization that gives no end-to-end gain
or unacceptable memory growth. Do not retain speculative plumbing as future
work merely because it was written.

### Persistent reuse boundary

Persistent/cross-snapshot typed-product caching is not the default deliverable.
It requires stable serialization, authenticated decode/rehydration into fresh
IDs, complete dependency/implementation/target/toolchain/authority keys, current
grant checks, atomic cancellation-safe writes, hostile-input rejection and
bounded retention. Process-local signer/trust and imported catalogs do not
satisfy fresh-process product admission. If this dominates the profile, first
deliver an independently useful within-build improvement and record the larger
cache task for a fresh assignment. Do not expand this worker into that product
lane or present a cache sketch as a speedup.

### Test critical path

The merged suite has one assembly and an eight-thread collection cap. Its
318–335 second residual Fact contains serial programs; splitting it does not
subtract that amount from suite wall because collections overlap. Split
independent scenarios only if timeline/CPU/memory measurements show remaining
critical-path gain after compiler changes. Preserve every scenario, diagnostic,
cleanup marker, authority setup and native/source-free oracle in the domain.
Report test-throughput gains separately. Do not change concurrency during the
primary compiler comparison.

## 3. Debugging and progress rules

Progress means an explained, measured bottleneck or repaired invariant, not an
edit/test iteration. Keep one short `progress.md` with facts, current hypothesis,
exact failing command, latest experiment and next discriminating check.

After **two similar failures**, a migrating error, or roughly 30 minutes without
new evidence, stop editing and widen the investigation:

1. Preserve candidate/input, earliest typed failure and bounded log. Separate
   syntax, semantics, admission, artifact, native/tooling and test-oracle errors.
   A summary MIR code alone does not identify the failing predicate.
2. Trace the full path and all callers of the changed owner. Compare producer
   facts with consumer expectations: owner/type IDs, substituted arguments,
   phase, target, authority and lifetime. Mark hypotheses separately.
3. Choose one experiment that separates the remaining explanations. Add bounded
   structured diagnostics at that boundary; avoid full HIR/MIR/BKI dumps per
   attempt. Change the hypothesis when evidence contradicts it.
4. Repair the owning boundary and sibling callers, then return to focused
   checks. Never weaken contracts, work limits, trust, diagnostics or test
   assertions to make an optimization pass.

Group coherent edits before builds. No full suite/profile per helper, unchanged
reruns for confidence, or source-rewriting dodge for a compiler bug. For a
semantic defect, preserve a finite repro and fix a minimal prerequisite only
when essential to the selected optimization. Otherwise remove that candidate
and select the next measured opportunity. Two failed approaches to one
optimization require a fresh design comparison, not a third local patch.
Escalate only an actual missing decision/external blocker with evidence while
continuing independent work.

## 4. Correctness, publication and stopping

Focused checks follow the changed invariant:

- Query accounting/reuse: hit/cutoff/release, nested/repeated timing, failure,
  cancellation/capacity, unchanged fingerprints and bounded retention.
- Package/HIR/ABI/projection reuse: exact input correspondence, body/public and
  transitive-dependency edits, source-deleted S04/S11 generics, target/authority
  distinction and malformed-input refusal.
- MIR/lookup: S04 explicit/inherent/default selection and default-identity
  mutations; S11 Iterator and streaming/native cleanup cases.
- Harness: completeness, staleness, duplicates, theory identity and independent
  filtered execution using existing negative checks.

Existing commands, checked against merged owners:

```powershell
pwsh ./tools/buk.ps1 identity
pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~Buk.Tests.QueryTests'
pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~Buk.Tests.IteratorTests'
pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~S04 defaults substitute associated slots and method parameters'
pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~S04 generic default associated prefix survives source deletion'
pwsh ./tools/buk.ps1 harness-test
```

Run only affected focused commands during development. Zero selected tests is
failure. Add targeted regressions, not one test per helper. Keep 2,517 as the
baseline inventory, not a permanent total that prevents real additions or
preserved-case decomposition.

Before settlement, repeat the frozen corpus with matching instrumentation and
normal output semantics. Save before/after medians/spread, phase/work-count
deltas, memory, cold/warm distinctions and remaining costs. Actual compiler
benefit is required; harness/xUnit gains cannot substitute. Investigate a
missed budget or choose the next measured candidate; do not move targets to
results or claim instrumentation-only completion.

Update execution state, a compact PERF acceptance report, project nextGoal and
affected owners only from real results. Record author standards/ergonomics
attestation with exact hashes. The default terminal profile is **stdlib-core**:
full suite, HIR/MIR/LLVM, native exit 42, architecture and strict numeric checks
cover this pipeline scope. Run triggered harness negatives too; that profile
does not implicitly run them. Do not substitute foundation for compiler changes.

Run one successful terminal S3 on the settled candidate, repairing/repeating
failed gates when required; then harness publish and fresh origin/main check:

```powershell
pwsh ./tools/buk.ps1 validate -Profile stdlib-core -ReviewReport .buk/product-workers/PERF-DEV-001/attestation.json
pwsh ./tools/buk.ps1 publish -Receipt <actual-emitted-receipt> -Message '<measured compiler outcome>'
```

No fabricated receipt, backdated merge clearance or independent-review claim.
Preserve the measurement artifact before/after publication. Write
`.buk/product-workers/PERF-DEV-001/handoff.md` with base/final identities,
receipt/attestation hashes, exact benchmark results and correctness cases,
remaining costs/nonclaims, clean state and next eligible S12. Report completion
and stop. Do not start S12 or another tuning lane.
