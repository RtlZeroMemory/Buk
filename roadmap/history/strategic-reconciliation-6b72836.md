# S11 and test-suite reconciliation — 15 September 2026

## Verified starting point

Local `main` and a fresh `origin/main` query both resolve to
`6b728365364cd905e4fbf42101a56d560eec10ae`; the checkout was clean before this
documentation reconciliation. Its tree is
`0732299174fe9de6b9e6242227cc30521b6a67f3`. Its parent is S11
`1ba59a9604f7c220aa9c246ad5ed4e7c753f7bc0`, following S10 `bae6f173`.
The test-suite worktree also points to `6b72836`. Integration is complete;
do not merge the old `8444cd24` branch candidate again.

S11's `stdlib-core` receipt has SHA256
`1853195805ea90b5463b2d83bf376b68d2d5a206dcc9a81776fb78578e6b0a8a`.
Its candidate tree `dc3c8e108be9a2cac35ca49604c8c88d852266bd` equals the S11
commit tree. The receipt's test evidence was rechecked against the retained
TRX files and hashes: 2,516 full-suite cases, 218 HIR, 275 MIR and 39 LLVM,
all passing with zero skips. All recorded root steps passed. Its author
attestation hash is
`ebb699f3e6ee8e9932238c102a15035ca8274ec05a4eeeb5339c086a7bf21387`.
This is deferred-combined evidence, not independent review clearance.

[S11 acceptance](s11-iterator-collect-acceptance.md) remains the bounded
language/Std claim: Copy-item Map/Filter/MapError/List Collect and local Error
selection. This reconciliation does not promote resource/lending Collect,
general incremental compilation, fresh-process distribution or other designs.

## Merged test evidence and its limits

Two retained runs in the test-suite worktree report:

| TRX directory under `.buk/test-results/` | Passed / executed | Skips / failures | TRX start-to-finish | Largest residual-resource Fact |
| --- | --- | --- | --- | --- |
| `1b9979909ef749ebb2195951996cec07` | 2,517 / 2,517 | 0 / 0 | 689.457 s | 335.468 s |
| `5be888c6dc63495dba4745809e7070bd` | 2,517 / 2,517 | 0 / 0 | 709.915 s | 317.845 s |

These are saved executions, not a newly controlled performance experiment.
The worktree is `C:/Users/k3nig/.cursor/worktrees/Buk/test-suite-modular`.
The newer report's SHA256 is
`7a7ea581d8d53dc53d6b50696f1ef6f15048ca0b2030d928c2f85564c9cb356a`.
Comparing its executed display-name multiset with S11's full TRX, after removing
only the moved class prefix, finds no removed cases and exactly one addition:
`xunit runner bounds collection parallelism`. This supports preservation of
executed coverage; it does not prove byte-for-byte oracle equivalence or all
concurrency safety. [The mapping](../../development/test-suite-mapping.md) owns
the current classes. No compiler `src/` files changed in the integration commit.

No merged-tree terminal receipt was found in either checkout. The available
worktree build stamp also does not establish the exact current main raw-content
identity. Accordingly the facts are **integrated and pushed, with two green
saved suites; combined terminal qualification unverified**. Do not present S11's
receipt as covering the later test/harness change or manufacture a retrospective
receipt. The next worker retains this limitation and qualifies its actual
combined descendant through the required gate.

## One reproduced integration issue

The new full-suite category reuse discovers the selected names when generating
evidence (`tools/buk.ps1`, `Invoke-CategoryCoverageFromFullSuite`). However,
`tools/harness-state.ps1`, `Assert-ReceiptTestEvidence`, checks only that the
claimed list is contained in passing TRX names and agrees with its own counts.

A bounded call to that existing helper accepted a synthetic `mir-verifier`
coverage claim containing just one passing MIR name from a complete full-suite
report. No receipt was emitted or modified. This proves incomplete claimed
coverage is not independently rejected at that boundary. It does not say the
saved full runs omitted tests.

The performance worker must repair that small producer/consumer gap before
relying on reused category evidence: bind complete current filtered discovery
and case identity to the verified build and reject omitted, duplicate, stale,
wrong-category or invented claims. Reuse the existing harness helpers and
negative checks; retain filtered execution. This is a bounded integration
prerequisite, not a new validation framework or an invitation to reduce gates.

## Compiler investigation already completed

These are source observations, not ranked timing results:

| Existing owner | Observation | Consequence for PERF-DEV-001 |
| --- | --- | --- |
| `Query.fs:60`, `SemanticOperations.fs:879–916` | QueryRecord has disposition/dependencies/fingerprint/generation, but no duration. `queryBaseline` times retained session operations and stops at CodegenUnit. | Extend existing accounting. That baseline does not measure package compilation, object emission or linking. |
| `NativeBuild.fs:32–80`, `CompilationHost.fs:34` | Native builds create a separate CompilationWork/QueryExecutor and compile dependencies plus the consumer through the source-free pipeline. | Instrument this real path; session-only timing misses important work. |
| `PackageCompilation.fs:771–849` | A build-local completed-artifact dictionary already compiles each dependency once within that build. Each new Service.build creates new work and a new dictionary. | Do not invent another per-build dependency cache. Across-build repetition is plausible, but persistent reuse is a separate correctness commitment. |
| `PackageCompilation.fs:30–39,406–499` | Leaf compilation already lowers/verifies HIR; final emission calls a wrapper that lowers/verifies the same bound module again. | Measure this first; reuse the exact admitted HIR at an internal boundary while keeping public raw-input admission. |
| `SourceFreeCompilation.fs:325`, `PackageCompilation.fs:724` | Dependent compilation plans ABI during consumer compilation and plans that MIR again for its target projection. | Measure and carry the exact immutable admitted plan forward if material; do not remove raw-boundary checks. |
| `PackageCompilation.fs:513,559–617` | Import membership/module-name discovery reparses immutable source snapshots. | Count repeated parses; reuse parse/header facts within their existing snapshot lifetime if useful. |
| `PackageCompilation.fs:446,706,747` | Preliminary and final projections are constructed around target metadata. | Measure repeated normalization; final target/native/closure authentication still has to occur. Do not equate the two products blindly. |
| `NativeBuild.fs:162`, `LlvmModule.fs:160` | Native build results eagerly render HIR/MIR/LLVM text. | Separate rendering cost from compilation; preserve existing text APIs and their callers if demand-based rendering wins. |
| `CompilerSession.fs:265`, `Hir/Hir.fs:33`, `MirAdmission.fs:113` | Several fingerprints allocate formatted structural dumps. | Measure separately from computation. Do not replace exact fingerprints with object identity, unstable hashes or truncated formatting. |
| `harness-state.ps1:98–147` | Build validation recursively inventories and hashes Release outputs; changed inputs trigger a verified Release Rebuild. | Separate F# rebuild and harness costs from bukc latency. Keep content/toolchain/output integrity. |

The slow Fact at `NativeCollectionTests.fs:558` creates many serial programs;
each calls `Service.build` against Kernel/Memory. Its 318–335 seconds includes
compiler work, authority setup, linking and native execution under collection
contention. Measure representative individual scenarios before considering a
split. More xUnit parallelism is not evidence of a faster compiler.

## Strategic disposition

- **Complete:** S11 publication; test-suite integration. Preserve historical
  reports and old class names in them.
- **Next:** [PERF-DEV-001](development-throughput-plan.md), including the bounded
  category-evidence repair and honest combined-tree qualification. The
  [Grok prompt](perf-dev-001-grok-prompt.md) is the dispatch text; no worker is
  launched by this reconciliation.
- **Retain:** eight compiler assemblies, existing semantic owners, opaque
  admission, source-free/authority checks, deterministic output, cancellation,
  work limits, and strict Std numeric policy. No broad modularity refactor is
  a prerequisite to measuring the compiler.
- **After measured throughput publication:** S12 name-first declarations, then
  S13 callable contracts/partition/disjoint/resource and lending work, then the
  remaining ratified feature order. A concrete broad Stdlib rewrite remains a
  separately drafted, later subsystem-by-subsystem roadmap.
- **Still deferred:** reviews/GPT Pro/adversarial review agents, automatic
  Codex dispatch, full persistent caching and generated-program optimization.

The compact audit is retained locally at
`.buk/product-workers/PERF-DEV-001/reconciliation-evidence.json`.
No compiler benchmark or new full-suite run was performed for this planning
assessment. The next plan defines the missing measurements explicitly.
