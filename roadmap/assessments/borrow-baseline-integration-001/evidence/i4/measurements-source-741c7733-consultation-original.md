# Preliminary measurements source consultation

Reviewer: `/root/measurements_source_review`, inherited `gpt-6.1-sol` / `xhigh` developer session; coordinator verifies the actual session metadata. Date: 2026-10-13 UTC (2026-10-14 Asia/Tbilisi).

Reviewed frozen member commit `741c77339765422f9ca7152686afa6891da12a55`, tree `f560441d749c3c2ed2aa1024cab222a044c022fc`, in `C:/Users/k3nig/.codex/worktrees/ae84/Buk-worktrees/borrow-baseline-measurements-001`. Both opening and closing read-only Git checks returned that tuple and an empty tracked/untracked status. The starting main commit is `f542889c50698bcf42873b74bb2dd5ba39918eeb`. Explicit dependency merge `9628cbd3e7a662dbb67be9f81f5eaf587595345c` has parents that main commit and frozen SOLVER `a269bfef0f9746bfd4e259628bbfe70f8805d3e8`, and tree `0e5fbf48f151f52f5ed3b90a7523b93c6b44aee4`.

This is an independent PRELIMINARY source/specification/test-adequacy consultation. It is not a final Tier C report, attestation, review round, member clearance, executed benchmark, safety-row re-derivation, or S3 receipt. No final combined or post-PERF candidate was reviewed. The former MEAS writer remains retired; only INT may repair this member after integration.

## Findings

### MSR-1 [P1]: the harness wrapper silently discards requested borrow dimensions

Location: `tools/buk.ps1:1452`, especially lines 1461–1462. Consumer defaults: `tools/compile-scale.ps1:65–66`; fixture selection: lines 1287–1302.

The script declares `LoanCounts` and `SummaryMembers`, but parameterless `Invoke-Scale` tests its own automatic `$PSBoundParameters` dictionary before forwarding those outer script values. That dictionary describes the function invocation, which has no parameters. It does not describe the outer `buk.ps1` invocation. Both conditions are therefore false, so `compile-scale.ps1` receives neither supplied array and selects its defaults, loans 8/32/64 and summaries 2/8/32.

Concrete consequence: the documented supported request `scale -Workloads borrow -LoanCounts @(0,1) -SummaryMembers @(1,2)` generates the default sizes rather than the requested zero/one boundaries and one/two-member summary shapes. A command recorded in a gate row can consequently name different inputs from those actually measured. The default-looking methodology recipe masks this because its requested values equal those defaults.

Expected invariant: the sole repository entry point must preserve admitted argument boundaries and dimension values all the way into its existing generation owner. The wrapper, not `New-BorrowPrograms`, owns this defect. The current generator selftest at `tools/compile-scale.ps1:1744–1758` assigns arrays inside the scale script and calls `New-BorrowPrograms` directly, so it does not exercise the broken boundary.

REPAIR versus NEW: **REPAIR**. Use the existing script-input/forwarding mechanism, preserving its admitted null/empty behavior; do not introduce another CLI, generator, or public empty-input policy. Required regression: invoke the real wrapper selection/parameter-forwarding path with compiler/build operations replaced by bounded compiler-free fixtures. Check non-default loan arrays containing 0 and 1, non-default summary arrays, their exact forwarded values and generated fixture identities, and omitted options retaining existing defaults. Explicit empty/null handling must remain consistent with the existing generator contract. A direct generator-only regression is insufficient.

Evidence: source-scope analysis in this consultation. Separately, the coordinator reported an independently executed bounded generic PowerShell scope probe: the outer script dictionary contains `LoanCounts`, while its parameterless child's dictionary is empty. I did not execute that probe or any repository tests.

### MSR-2 [P2]: required dogfood summaries still accept incomplete telemetry populations

Location: `tools/compile-scale.ps1:2176–2185`; existing complete-or-missing owner at lines 1452–1455 and its checks at 1481–1484. Canonical member contract: `methodology.md:99–105`; required bsum/Rift rows in `gate-table.md` and `completion-matrix.md:16`.

The new borrow/pathology cells use `Get-PathologyTelemetrySummary`, which counts every sample and returns null aggregates when any observation is missing. The sibling ordinary dogfood cells still remove null CPU, host CPU and peak values before calculating their medians. End-memory observations are similarly reduced to surviving values. Their allocated-byte median passes the original sample values directly to `Get-Median`, whose `[double[]]` input can convert null to zero. None of these dogfood aggregate fields records the complete/observed population.

Concrete boundary argument: an N5 dogfood group with four observed peaks and one missing peak publishes a median over four samples alongside `samples = 5`. The corresponding incomplete allocation group can include an invented zero. A genuinely measured zero must be preserved, but absence must not contribute a zero or silently shrink the population. The new selftest proves this property only for the pathology helper, not the dogfood consumer that still bypasses it.

Expected invariant: every required workload's qualifying CPU/memory aggregate must be complete over the exact retained sample population, with measured zero distinct from missing. This is required before the final bsum/Rift rows can price a ceiling. The defect predates this member in those lines, but lies directly within assigned CM02 missing-telemetry work and the new methodology's every-sample contract; it is not unrelated numerical debt.

REPAIR versus NEW: **REPAIR**. Reuse the existing complete-or-missing aggregation owner for the sibling dogfood CPU/peak/allocation/footprint summaries, with route-specific missingness retained. Do not add a second median/completeness implementation or substitute client peak for compiler/serving-host peak. Keep raw samples and diagnostic envelope behavior unchanged.

Required regression: exercise actual cell projection for a complete group containing zero, a group with an explicit null, a group with an absent optional field, and an entirely missing route-specific measure. Assert sample/observed counts, incomplete state and null median/min/max where applicable; separately assert complete real-zero preservation. Include allocation as well as CPU and peak. One fixture must demonstrate the current dogfood consumer failure rather than only retesting the already-correct helper.

### MSR-3 [P3]: the measurement contract names counter fields that the report route does not emit

Location: `roadmap/assessments/borrow-baseline-measurements-001/methodology.md:49–55`. Producer: `src/Buk.Mir/MirSummaryScheduler.fs:2017–2027`. Transport: `src/Buk.Mir/MirAdmission.fs:257–267`, preservation at 394–399, and report observation in `src/Buk.Compiler/CompilationDriver.fs:662–664`, 691–704.

The methodology names `generic-summary-component-size-N`, `generic-summary-recursive-component-size-N`, and `generic-summary-inference-*` as report fields. The scheduler actually produces unprefixed `summary-*` values. `MirAdmission.lowerWithWork` stores those as `ReuseCounts`; instantiation preserves them. The driver observes that retained list after successful instantiation with `observeReuse "instantiated"`, whose sole field rule is `stage + "-" + name`. The resulting report keys are therefore `instantiated-summary-component-size-N`, `instantiated-summary-recursive-component-size-N`, and `instantiated-summary-inference-passes`, `-evaluations`, `-work`, `-reused-components`. The generic query at driver lines 670–677 contains no corresponding observer.

The counters are not absent by this argument. Their actual route and key names differ from the written measurement contract. The new SCC theory reads `produced.Counts` directly at `SummaryProductionTests.fs:586–613`, so it cannot catch a report-key mismatch. A final extraction following the methodology literally can treat genuine data as missing or choose the wrong stage label.

REPAIR versus NEW: **REPAIR** of the measurement contract and its real report-consumer regression. Name the actual frozen route and fields rather than inventing a second generic observer or renaming persisted telemetry casually. Re-anchor again after actual PERF landing because this driver is an overlapping owner. Required regression: one bounded genuine compiler-report observation of a ring and a DAG asserts the documented stage-qualified keys and actual histograms, and a retained/component-reuse sibling checks the stated distinction between performed inference and replayed request work. No production route duplication is needed.

## Ownership and semantic consistency checked

- I isolated MEAS changes with `git diff 9628cbd3 HEAD`; the SOLVER relation-input extraction, raw probe promotion, DenseParity field population and full evidence renderer are explicit dependency content, not MEAS algorithm changes.
- `Get-BorrowWorkloadSource` and `New-BorrowPrograms` extend the existing scale owner. Borrow fixtures reuse its ordinary cold build/run loop and private-cache machinery. There is no separate borrow harness, solver or SCC algorithm. Borrow fixture `shape`/`statements` are null while requested source dimensions are explicit, preventing statement-growth fitting from treating source view counts as measured loans.
- The loan observer at `BorrowBaselineProductionTests.fs:390–481` reuses the frozen production helper. That helper goes through real materialization, canonical boundary collection, forwarding, export verification and `BorrowSolve.relationInput` once, then solves the captured input. Ordinary Paranoid phase admission remains separate. The observer does not inject raw solver facts into production admission.
- The loan theory asserts actual loan count, schedule prerequisite, conflicts, root distribution and maximum solved point liveness. Zero, one and 8/32/64 pins distinguish simultaneous, sequential and distinct-root shapes. The live-write sibling requires SEM202 rather than arbitrary failure. Observed SameAuthorityLoans and DisjointLoans are zero; the member correctly calls the third shape distinct-root and does not claim explicit Disjoint contracts. Branch/loop/suspension coverage is explicitly not claimed.
- The ring generator has a genuine last-to-first edge, with a singleton self-cycle at N=1. The chain's last node has no backedge. Scheduler histogramming uses the actual canonical `GraphComponents.components` result, including self-cycles. The added theory distinguishes recursive rings from all-singleton DAGs and checks each named node's Verified state plus ordinary instantiation. It does not equate execution SCCs with boundary-summary SCCs.
- `componentPass` preserves the original ordered member fold and read-elision rule; the new evaluation increment is next to the actual `inferRecorded` call. `checkWork` calls the existing `work.Check()` first and increments a local statistic only after success. `inferPass` preserves the former functions/slots snapshots, component pass, updates and budget loop order. No extra work charge, admitted-state constructor, budget widening, fact fabrication or verifier weakening was found in this delta.
- Component reuse still belongs to `MirWork.Families`/QueryExecutor. The new reused-component count is local and the existing work replay owner is untouched. Performed inference statistics are distinct from replayed `mir-work`; their end-to-end report/reuse interpretation still needs the bounded MSR-3 regression and post-PERF re-anchoring.
- `NativeBuild.reportBuild` remains the authentic process CPU/peak/managed-allocation producer; `ServiceModel` carries its fields. Client child CPU/peak is left null by `Get-CompilerProcessMeasure` outside the direct route, and the pathology consumer replaces it only with actual compiler-reported CPU and peak. Host lifetime high-water and managed allocation exclusions are documented. This does not make MSR-2's aggregate missingness acceptable.
- Borrow/pathology reject hosted and traced scale routes at the owning selection boundary. C11 attribution uses the separate supported `measure -Trace` command. `Invoke-Measure` now calls the existing trace validator regardless of nonzero exit and retains its fresh raw-sample/command/exit/failure envelope. Source supports that change; no traced refusal was executed here, so complete trace production and child/tool exit interpretation remain execution questions.
- Generator/pin equality uses the existing scale selftest and ordinary pinned corpus headers. The reserved `View` repair changes generator and all pins to `BorrowScaleView`. The child-scope mock repair confines the entire throwing input-hash mock, assertions and cleanup block, so later genuine input hashing can reach its actual owner. Negative route/generation/input-drift and telemetry-helper checks exist; MSR-1 and MSR-2 expose boundary coverage that those checks omit.
- Generated Buk uses ordinary name-first fields/parameters, inferred local types, unmarked Look, explicit mutable bindings only where needed, and normal view structs. The explicit `borrows(result, source)` on the fixture's `Borrow` boundary deliberately guarantees the counted input contract; it is not a production workaround or claimed new inference feature. No Std source or public Std API changed, and the Std-only D5 literal rule does not require converting test-program values into a library constants catalog.

## Assignment crosswalk and remaining acceptance

The member's completion matrix changes the names associated with CM01–CM04: e.g. its CM02 is now SCC work, whereas original preparation CM02 is median/spread/memory. All original tasks have visible material, but INT should retain original IDs in its joined disposition crosswalk rather than silently relying on repurposed labels.

| Original assigned item | Source/evidence disposition checked here |
| --- | --- |
| CM01 workload sizes/commands | Existing pathology/large-function/dogfood routes plus new loan/SCC pins and genuine observer. MSR-1 blocks accurate custom-command selection; native42 and final N5 remain pending. |
| CM02 median/spread/memory | Authentic producer/route distinctions and borrow/pathology completeness implemented. MSR-2 leaves sibling dogfood completeness unresolved; all actual final prices remain pending. |
| CM03 fuzz soak/detection | Three target rows and exact supported fixed-calibration selections are present. BR29 distinguishes S1 numeric resource/effort policy from T2.14 target/reference/mutant/soak execution. Every required numeric budget remains open, not blanket N/A. |
| CM04 oracle suite ceiling | Method requires identical counted population, policy, images, paired raw TRX identities and aggregate suite wall. Actual controls/regions/resize/overhead depend on ORACLE and final INT. No measured ceiling or detected-control clearance is claimed by MEAS. |
| CM05 92-second claim | Equivalent current 1k/2k/4k/8k generator and supported trace method are retained. Attribution/refutation is unresolved; T1.6 stays incomplete if neither succeeds. |
| CM06 diagnostic families | CONTRACT-owned; this source consultation does not re-review or clear its three-route before-images. |
| CM07 C28 probes | CONTRACT-owned; MEAS does not replace its classification evidence. |
| CM08 BA13 truth | CONTRACT research/INT truth owner; no MEAS capability promotion. |
| CM09 EDGE-RECLAIM truth | CONTRACT research/INT truth owner; no MEAS capability promotion. |
| CM10 MS003/receipt truth | CONTRACT research/INT ancestry/receipt owner; no MEAS receipt manufactured. |
| CM11 EL1/liveness truth | CONTRACT research/INT canonical-doc owner; original frozen language text is not a new MEAS semantic claim. |
| CM12 Reclaimed proposal | CONTRACT research/INT proposed-row owner; no owner ratification inferred. |
| CM13 remainder-reclaim proposal | CONTRACT research/INT proposed-row owner; no owner ratification inferred. |
| CM14 generic-Panic proposal | CONTRACT research/INT proposed-row owner; no semantic amendment inferred. |
| CM15 performance impacts | Actual landing reconciliation and owner re-anchoring remain INT obligations. A byte-unchanged solver is insufficient for reachable-input/cache/native parity. |
| CM16 reviewer executions | Mandatory final personal census safety-row proof and bounded benchmark remain unperformed. This consultation supplies neither. |

Other final acceptance questions remain explicit: select only genuinely evidenced dimensions; retain generator limit boundary coverage when those limits are relied upon; run native42 for every selected source workload; keep refusals/timeouts/crashes as outcomes; qualify actual CPU/peak/allocation routes and all N5 populations; complete all gate cells or reviewed evidence-backed inapplicability; prove the oracle's required controls and overhead; retain actual post-PERF source/tree/image/driver/dependency/authority identities and pre/post drift checks; pause only the coordinator's own verified watcher/metadata writers during quiet measurements. No S2 generator, future independent reference, exclusive-write mutant or first-detection result exists merely because current finite controls run.

In particular, fixed DenseParity/golden/field-erasure facts use the production solver and are not an independent reference. H08 callable-access omission and raw heap/scratch observations are different faults from exclusive-write check removal. BKI codec rows and a valid source-deleted consumer are bounded sibling evidence, not a single malformed-descriptor end-to-end or FN7 producer-conclusion proof. `calibration.md` states these limitations correctly.

## Retained execution honesty

I read the public assessment and validation manifest as historical records; I did not replay them or infer fresh results from them. They retain 53/29/24 with SEM041 at `243f6f42`, 24/24 after the sole generator/type repair at `542a04d0`, the separate harness pass at `127a9f70`, the first 32/33 failed size gate at `48d197b6`, and the later changed-summary 37/37 plus 33/33 check at `bb83a774`. Their newer retention commit is not mislabeled as an execution tuple. There is no invented current 53/53 claim. Native workload exit42, C11 attribution/refutation, quiet N5 prices, memory ceilings, final review and S3 remain pending. The coordinator's earlier 63-file exact-byte audit is an input, not a byte audit performed by this reviewer.

## Individual review lenses and standards

**Spec alignment:** applied parent T1.2/T1.6, the MEASUREMENTS member, original CM01–CM16 assignments, FN1/BR29 calibration order, language borrowing and canonical MIR summary production. Findings MSR-1/2/3 arise from concrete supported-command, every-sample and actual-report contract violations. No verdict, future mechanism or invented numerical policy was accepted as evidence.

**Strategic maintainability:** traced the sole wrapper, generator/runner, report DTO/native measurement producer, production loan-input helper, scheduler, MirAdmission transport, CompilationDriver observer and QueryExecutor work/counter owner. Repairs should reuse those owners. The bookkeeping extraction preserves the original loop and no new graph/harness/solver route was found. Std changes are absent.

**Test adequacy:** independently checked zero/one/many loan roots/liveness, live-write negative, true ring/self-cycle/DAG state assertions, generator equality/malformed input, source drift, missing/zero telemetry and mock failure-scope repair. The wrapper forwarding, dogfood aggregate projection and report-qualified counter consumer lack the required seam regressions. Runtime, quiet benchmark, final affected selection and final reviewer execution are not replaced by source analysis or prior passing focused tests.

Required exact standard identities read/applied at the frozen checkout:

| Standard path | SHA256 | Application |
| --- | --- | --- |
| `development/fsharp-code-standards.md` | `d1ae30f00eaa7c0d63a7a4f3ded8e582b62a0fdc3ab0fc5aade14b85a0fef03d` | Owning mechanisms, ordered mutation, work/counter separation, headers, no reflective production semantics, meaningful negative/boundary tests. |
| `development/buk-code-standards.md` | `2f4cdfb579f6d8d721ee6e39f950d5ad37aa6e684b848a54d8ccbfbdd5b04a23` | Ordinary generated/test Buk, visible authority/backing, deliberate fixture contract, no cleanup/ownership weakening or redundant compatibility forms. |
| `development/buk-stdlib-code-standards.md` | `af0fc14b4e73b30fa99e3a0ce3ec06529fd25376d64abbd892caeeb2921b309b` | No Std source/public API changes; no hidden allocator/ownership substitute, no Std compliance or numeric-policy promotion claimed. |

Additional read policies: review-language `6140b55c8c692cf5d712d269668fbf6361a14cfc45eb32c1a5ef232a75e85953`; slice-review `0f14b843ca600dc07e26b2d52b18fcc7fd5d7c5699dadfe98bdb12b361f78995`; greenfield `6599f3026ee326e7936ac809f80a6725ea1fcbd11c583e972820eb623e25129d`; orchestration `e74ad3d28eee8ce9f523c336efec0ec205ebdad0c6c94e6b324b8675cfa6e806`. Read AGENTS, CONTEXT, relevant language/Std/architecture ledger owners, source standards, canonical borrow-summary schedule, testing scenario matrix, and ponytail full skill. The actual standard hashes do not certify unperformed behavior.

Commands performed were bounded read-only `Get-Content`/text selection, `rg`, `git diff`, `git log`, `git show`, `git status`, `git rev-parse`, SHA256 reads, and current-time metadata. A few initial wildcard/path searches failed or large text outputs truncated; they were replaced with ordinary directory-scoped/line-bounded reads. No build, format, test, check, benchmark, grants, S3, merge, writer message, tracked edit or member-worktree write occurred. Only this original report is written in the coordinator's ignored execution directory.

Skipped by explicit scope: execution, final safety-row proof, personal benchmark and post-PERF review. Risk: the frozen member has the three source findings above; all final measurement/publication obligations remain open until authentic integration evidence and independent final review settle them.
