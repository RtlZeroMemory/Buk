# PERF-REDUNDANT-001: Sprint 1, measure right and delete repeated work

| Field | Value |
| --- | --- |
| Lane | C (compiler core); its `tools/` edits land with it, solo (validation-policy merge-train rule) |
| Sprint | 1 of 5 in the [compiler performance plan](../compiler-performance-plan.md) |
| Minimum review tier | C (MIR, borrow, LLVM and `tools/` gate code) |
| Pre-review | required after M2 |
| Depends on | ERA1-INTEGRATION-001 (landed at `8c1767cb`); owner acceptance of the plan |
| Unblocks | PERF-PRODUCTS-001 |
| Decisions | LK1, HS4, RA1, MW1 (decided; plan §7 and §10.2) |
| Profile | stdlib-core |
| Status | landed (Sprint 1 of the [compiler performance plan](../compiler-performance-plan.md); six members integrated on one branch; [sprint record](../assessments/perf-redundant-001/README.md)) |

Line numbers are those of `8c1767cb`; re-anchor by the named function before
editing. "Baseline" means the [baseline assessment](../assessments/compiler-performance-baseline-2026-10-09.md).

## Goal

Make every later gate measurable, then remove work the compiler repeats without
changing a single output byte or diagnostic (except where RA1 is ratified). This
sprint changes no identity, no cache key schema and no trust rule other than
LK1's lease.

## Entry criteria

- The plan is accepted. LK1, HS4 and RA1 are ratified before T1.12, T1.14 and
  T1.10 respectively; without a ruling those tasks are skipped and reported.
- The measurement protocol (plan §6, M0–M5) has been run on `8c1767cb` with the
  T1.1 fixes applied locally (the baseline assessment did this) and its numbers
  are in the sprint's working notes.

## Milestones

- **M1 (measurement path):** T1.1. Landable alone.
- **M2 (MIR work):** T1.2–T1.7. Mid-sprint adversarial pre-review after M2.
- **M3 (front end and pathologies):** T1.8–T1.10.
- **M4 (native path and harness):** T1.11–T1.15.

## Tasks

### T1.1 Repair the measurement path and make attribution permanent

- **WHERE.**
  - `tools/compile-scale.ps1` `New-DogfoodProgram` (~278-332): the bsum private
    edit recipe (`'.Bytes => "bytes"'`, no longer in `dogfood/bsum/src/output.buk`) and the
    public edit (`WriteRune`, no longer called by bsum) both fail at `8c1767cb`.
  - `tools/generate-scale.ps1`: the `list` step (~259-270), `Run$t` (~434) and
    `Total` (~499) call failing functions without `try` (SEM416 since TRY-MARKER-001).
  - `src/Buk.Compiler/NativeBuild.fs` measured build (`allocatedStarted` ~546,
    sample construction ~600-630): the `--report` sample has no JIT or GC counters.
  - `src/Buk.Compiler/NumericPolicyService.fs` report construction (~524-543): the
    report has no per-package attribution.
  - The ignored scripts `trx_analyze.py` and `trx_corpus.py` in the baseline's raw
    data directory.
- **WHAT.**
  1. bsum private edit: `const BytesHeading: StringView = "bytes";` →
     `"octet"` (the oracle already replaces `bytes` with `octet`). Public edit for
     bsum: append `export func PerfPublicProbe(): i32 { return 0; }` to
     `lib/Std.Kernel/src/format.buk`; keep rift/weave recipes; the
     "updated a consumer" check applies only to rename recipes.
  2. Generator: prefix `try` on `List[i64].Create` in the `list` step, on the
     `Step*` call of `list` steps inside `Run$t`, and on every `Run$t(...)` call in
     `Total`. Add a self-test that the generated 1k program builds and exits 42.
  3. New `scale` workload `std`: builds bsum, then edits a private Kernel body
     (`PlanPadding`: `if width > length` ↔ `if length < width`, plus a unique
     trailing comment per round), re-grants when PRJ032 says so (timed
     separately as setup) and times the rebuild. New fixtures workload
     `pathology`: one-line `[42; 4096]` program (from `BackendTests.fs:365-395`) and
     one function of 8,000 `let` statements (generator in the harness), each
     reporting wall time and outcome.
  4. `--report` sample gains `jitCompiledMethods`
     (`System.Runtime.JitInfo.GetCompiledMethodCount(false)`), `jitMilliseconds`
     (`JitInfo.GetCompilationTime(false)`), `gcCollections` (gen0/1/2 via
     `GC.CollectionCount`), `gcPauseMilliseconds` (`GC.GetTotalPauseDuration()`),
     each as a delta from process start. Schema version bumps; the scale tool
     reads them and prints them in `summary.txt`.
  5. Numeric-policy report gains `packages`: one row per (package, target) with
     `ownMirWork` and `replayedMirWork` and `charges` (how many qualifications
     charged it). Compute own work from the work traces that
     `LibraryCompilationMemo.compileAndPublish` already captures: a library's
     own work is its captured `mir-work` total minus the totals of the dependency
     traces replayed inside the capture. Add `distinctMirWork` (Σ own). The
     report hash changes (schema bump); `numeric-policy -Check` accepts the new
     schema only.
  6. Move the two TRX scripts into `tools/perf/` (Python is not a harness
     dependency today: rewrite them in PowerShell inside `tools/compile-scale.ps1`'s
     style as `pwsh ./tools/buk.ps1 trx-summary -Trx <path> -Output <json>`), so
     the protocol's M4 runs from the repository.
- **WHY.** At the baseline `scale` fails, so no gate of this plan can be measured;
  JIT (0.5–0.75 s of the bsum edit) and GC (21% of the 50k edit) are invisible
  in reports; the Kernel ×30 structure of the gate is invisible.
- **INVARIANTS.** No compiler output changes. The per-package table sums exactly
  to `mirWork` (Σ own × charges structure: Σ over rows of
  `ownMirWork + replayedMirWork` = `mirWork`).
- **TESTS.** Harness self-test for the new recipes and workloads
  (`pwsh ./tools/buk.ps1 harness-test`); an F# test in `NumericPolicyTests` that the
  package table sums to `mirWork` and that `distinctMirWork` equals the sum of own
  rows; a report-schema test for the new counters (`CompilerCliTests`).
  Commands: `pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~NumericPolicyTests|FullyQualifiedName~CompilerCliTests"`,
  `pwsh ./tools/buk.ps1 harness-test -WithCompiler`.
- **ACCEPTANCE.** `scale -Workloads bsum,std,scale,pathology -Sizes 50000 -Repeat 1`
  completes; numeric-policy shows Kernel `ownMirWork` 543,344 and charges 30 at
  `8c1767cb` content (the baseline probe's values).
- **KILL.** If own/replayed cannot be separated exactly from the existing traces,
  ship only `mirWork` per qualification and report; do not add a second work
  capture.
- **DEPENDS / TIER / SURFACES.** none / C (tools gate code, numeric policy) /
  harness, measurement.

### T1.2 Classify contracts from the last inference pass

- **WHERE.** `src/Buk.Mir/MirSummaryScheduler.fs`, SCC loop ~1558-1601: after a
  pass with no change, `inferContract` runs again per function (~1590) to
  classify `Verified`/`Unavailable`.
- **WHAT.** Keep each function's result from the final (no-change) pass and
  classify from it: `Some r when r = function'.Relations -> Verified`, otherwise
  `Unavailable`. Delete the confirmation call. Keep the pass budget logic
  (~1645-1651) unchanged: it already counts the final no-change pass.
- **WHY.** 602,934 mirWork (6.24%), measured; sceptic A proved the confirmation
  re-runs inference with identical inputs (own relations, frozen
  functions/slots map, conformances that change only after classification at ~1601).
- **INVARIANTS.** Identical contract states, `.bki` bytes, diagnostics and
  objects. Only the `summary-application-elisions` counter changes (fewer
  evaluations); update its assertions.
- **TESTS.** `SummaryProductionTests` (existing) plus a new test that the
  classification of a two-function SCC with one `Unavailable` member equals the
  pre-change classification (pin the states). Byte parity: build bsum, Rift,
  Weave and a Kernel-only program before/after and compare `.bki` sections,
  objects and executables (`scale` artifact parity already checks bsum).
- **ACCEPTANCE.** mirWork falls by 602,934 ± 0 at `8c1767cb` Std content.
- **KILL.** Any contract-state or `.bki` difference: stop and report.
- **DEPENDS / TIER / SURFACES.** T1.1 / C / MIR summaries.

### T1.3 Fuse the two value walks of MIR verification

- **WHERE.** `src/Buk.Mir/MirVerification.fs` `verifyUncheckedWithStructures`:
  the walk preceding `closureCaptures` (~709, "pending") and `closureCaptures`
  (~912) each visit every value node of the same functions with one charge per
  node, in all five verifications.
- **WHAT.** One traversal per function computing both results, charging once per
  node. Keep each result's ordering and first-problem selection exactly.
- **WHY.** The two walks are ≈15% of the gate across five phases (pending +
  closure captures: 4.2% at SemanticGeneric, 10.7% in the later four); fusing
  removes about half: −5% (sceptic A, exact).
- **INVARIANTS.** Same verification results and rejection text; same
  diagnostics; same outputs. Only `mir-work` falls.
- **TESTS.** `MirVerifierTests` (hostile cases for both checks must still reject
  with the same message); a new test with a function whose first problem is in
  the capture walk and a second in the pending walk, asserting the reported one.
- **ACCEPTANCE.** mirWork falls ≥4%; MirVerifierTests unchanged.
- **KILL.** If a rejection message or order changes, stop.
- **DEPENDS / TIER / SURFACES.** T1.1 / C / MIR verification.

### T1.4 Linear reclaim insertion and defer expansion

- **WHERE.** `src/Buk.Mir/MirTransforms.fs` `primitiveWithWork` (~1958):
  `addReclaims` (~3146; liveness loop ~3223-3238 re-walks every value tree each
  round; `reclaimedAtScopeEnd` ~3240-3248 re-folds the rest of the block per
  `StorageDead`, on every forward visit and again in the rewrite) and
  `expandDefers` (~2116), same shape.
- **WHAT.** Per function: compute each instruction's and terminator's read set
  once (array indexed by instruction position); run liveness to its fixpoint over
  the cached sets; after convergence, one backward sweep per block yields
  live-after per instruction; answer `reclaimedAtScopeEnd` from that table.
  Apply the same scheme to `expandDefers`. Charge per cached set built and per
  fixpoint visit, never per re-walk.
- **WHY.** addReclaims 12.1% + expandDefers 4.6% of the gate (measured); stack
  samples put ≈58% of addReclaims in repeated `reads`; estimate −6% to −10%
  of the gate, and a matching share of Primitive's 6.1 s at 50k.
- **INVARIANTS.** Identical Primitive MIR (StructuralFingerprint of the Primitive
  body before/after must be equal for corpus inputs), identical objects.
- **TESTS.** A parity test that fingerprints the Primitive phase of every corpus
  `run/` case before and after (run once as a local experiment, then pin a
  representative 50 cases in `MirTransformsTests` style); the existing
  `StorageReclaim`/defer suites.
- **ACCEPTANCE.** mirWork falls ≥5%; Primitive exclusive time at 50k falls ≥20%
  (span `sf-mir-primitive`).
- **KILL.** Any fingerprint difference that is not a pure reordering proven
  equivalent: stop.
- **DEPENDS / TIER / SURFACES.** T1.1 / C / MIR transforms.

### T1.5 Materialize applications once

- **WHERE.** `src/Buk.Mir/MirVerification.fs` ~146 (`materializeApplicationsWithWork`)
  and ~231 (`materializeFunctionsWithWork`, which recomputes
  `materializeApplications` at `MirMaterialization.fs` ~1984-1991); the same pair
  in `MirTransforms.instantiateWithWork` (~965 and ~976).
- **WHAT.** Add a parameter to `materializeFunctionsWithWork` carrying the
  already computed (types, applications, context); both callers pass it; delete
  the internal recomputation. One owner computes the applications per phase.
- **WHY.** SemanticGeneric root targets + reachable materialization is 10.5% of
  the gate and repeats `materializeApplications`; estimate −3% to −6%.
- **INVARIANTS.** Same `body.Context` is used for both (sceptic A: deterministic);
  identical MIR, IDs and outputs.
- **TESTS.** Existing materialization and generics suites; fingerprint parity as
  in T1.4 for Instantiated bodies.
- **ACCEPTANCE.** mirWork falls ≥2%; no fingerprint difference.
- **KILL.** If the two contexts can differ for any input, stop and report the input.
- **DEPENDS / TIER / SURFACES.** T1.1 / C / MIR materialization.

### T1.6 Price a residual-only second interface resolution

- **WHERE.** `src/Buk.Mir/MirTransforms.fs` `resolveInterfaceCalls` (~20-800,
  Panic fixpoint ~704-726, prune ~727-794); first call in instantiation (~1298),
  second in `prepareSpecializationWithWork` (~1731). The second run sees phase
  Instantiated (`keepInterfaceDispatch` ~105-107; discharge addresses ~224-234)
  and feeds `MirAsync.prepareSpecialization` (`MirAsync.fs` ~1322-1330) and
  `SpecializationSelections` (~1867).
- **WHAT.** Price first (local, uncommitted): instrument which selections the
  second run produces that the first did not, over the corpus. If, and only if,
  the second run's only new outputs are the Discharge/residual selections, write
  a residual-only pass that computes exactly those, and prove the Panic fixpoint
  and prune are idempotent over instantiation's output (a test asserting the
  second full run changes nothing on every corpus input).
- **WHY.** 9.3% of the gate (measured). Sceptic A refuted exact reuse of the
  first run's selections.
- **INVARIANTS.** Identical Specialized MIR and outputs.
- **TESTS.** The idempotence test above; `MirAsyncTests`; specialization suites.
- **ACCEPTANCE.** mirWork falls ≥5% with no fingerprint difference.
- **KILL.** If pricing shows the second run changes more than residual selections,
  or idempotence fails on any input: drop the task and record the counterexample.
- **DEPENDS / TIER / SURFACES.** T1.1 / C / MIR transforms.

### T1.7 Remove the binder's eager per-implementation requests (FB4)

- **WHERE.** `src/Buk.Semantics/Binding/DeclarationCompletion.fs` ~6314-6333
  (`applySelected`) via `MemberBinding.interfaceImplementationRequests`
  (`MemberBinding.fs` ~421-443).
- **WHAT.** Delete the loop requesting every local conformance's same-named
  member; keep the slot request. The post-pass `completeInterfaceDependencies`
  (~7182-7320) already requests exactly the selected implementation.
- **WHY.** FB4's named lever; measured share 1–3% (Kernel `DisplayFormat.Display[W]`).
- **INVARIANTS.** Identical `.bki` bytes, diagnostics (IDs and positions) and
  objects. Residual applications must not reach projection keys
  (`ProjectionSourceIndex.fs` ~1046-1080).
- **TESTS.** Byte comparison of every Std `.bki` before/after; a corpus case where
  the method-generic slot's implementation is chosen at the post-pass; a
  source-free consumer test through a Std generic (`Display.Format`).
- **ACCEPTANCE.** mirWork falls ≥1%; `.bki` bytes identical.
- **KILL.** Any `.bki` or diagnostic change: stop, keep the loop, record the
  difference (a decision row would be needed).
- **DEPENDS / TIER / SURFACES.** T1.1 / B (binder) / binder.

### T1.8 Exact memos in the borrow and relation analyses

- **WHERE.** `src/Buk.Mir/Relations.fs` (`orderedLoans[i]` on an F# list ~705,
  ~1015-1020; `LiveLoans`/`ReservedChanges`/`ActiveChanges` built every solve but
  read only by tests); `Provenance.fs` (full fixpoint per function although only
  four raw-reconstruction operators can reject, ~359-388, ~455-540);
  `BorrowIssue.fs` view walks (`tokenRetentions` ~536, `viewedSteps` callers ~645,
  ~660, ~676, ~2746); `BorrowForwarding.recursionCut` (~138-162);
  `BorrowRecovery.fs` reaching variants (~857-880); `BorrowAccesses.loanUses`
  (~519-522); borrow-check reuse that never hits at Instantiated and Specialized
  (`deriveBoundaryLoans` runs twice in full at 50k: 662 samples).
- **WHAT.** (a) `orderedLoans` becomes an array. (b) The test-only tables become
  a lazily computed result that the tests force. (c) Provenance runs only for
  functions containing one of the four rejecting operators; others get the
  empty result. (d) Per-function memos keyed by (repoints, place) for
  `tokenRetentions`, `viewedSteps`, `viewedAliases`, and by place for
  `recursionCut`; memoize the two unmemoized reaching variants. (e) In
  `loanUses`, test reachability before computing per-point places and compute
  the issue-independent places once per function. (f) Find why borrow reuse
  never hits at Instantiated/Specialized (compare the certificate environments
  at those phases); if the environments differ only in fields the solver does not
  read, narrow the key; otherwise record why and leave it.
- **WHY.** MIR flow and borrow verification are the largest sampled managed
  owners of the 50k edit (MirFlowVerification 26.7%, MirBorrow 14.6% inclusive);
  these are exact constant- and complexity-factor cuts (R7, sceptic C).
- **INVARIANTS.** Work counters stay bit-exact where they decide MIR061/BND001
  (memos of charged work replay the same charge); identical diagnostics and
  witnesses (Relations sorts errors by text: keep it); identical outputs.
- **TESTS.** `BorrowRelationTests` (switch its reads to the lazy result),
  `MirBorrowTests`, the borrow-matrix sample (`Category=BorrowMatrixSample`),
  corpus `fail/memory-safety` and `run/memory-safety`.
- **ACCEPTANCE.** 50k edit MIR chain (`sf-mir-codegen-ready` inclusive) falls ≥15%.
- **KILL.** Any change in a diagnostic, witness or work-limit outcome.
- **DEPENDS / TIER / SURFACES.** T1.1 / C / borrow analyses.

### T1.9 Build the HIR verifier's per-expression prologue once per body

- **WHERE.** `src/Buk.Semantics/Hir/HirExpressionVerification.fs`
  `verifyExpressionWithFacts` (~828-1245) re-runs ~83 bindings (~40 field reads,
  ~40 closures wrapping 18-20-argument `HirCallContracts` functions) for every
  sub-expression; `verifyStatementsWithFacts` (~3873) repeats a smaller version.
- **WHAT.** Hoist the bindings that depend only on the body's facts into one
  record built once per body and passed down; per-expression code reads from it.
- **WHY.** Estimated 40–60% of HIR verification time and most of its allocation
  (1.5 s and 1.6 GB at 50k).
- **INVARIANTS.** Identical HIR verification results and diagnostics.
- **TESTS.** `HirVerifierTests` and the HIR suites; corpus.
- **ACCEPTANCE.** `sf-hir-verify` at 50k falls ≥30%; its allocation ≥40%.
- **KILL.** none expected; if a closure captured per-expression state, keep it
  per expression.
- **DEPENDS / TIER / SURFACES.** T1.1 / B / HIR.

### T1.10 Linear, constant-stack statement sequences and large repeat arrays

- **WHERE.** `src/Buk.Semantics/Hir/HirOwnershipVerification.fs`
  `ownershipExpressionWithFacts` (~298, recursion per statement; stack overflow
  at 1,000 `let` statements); body binding of long statement sequences
  (`CheckedArithmeticSemanticTests` "constant repeat counts share the local
  constant work budget", 18–40 s for 4,096 statements); every other phase that
  the `pathology` workload shows superlinear (price first with 1k/2k/4k/8k
  statements and record each phase's growth exponent from `--report` spans);
  `src/Buk.Backend.Llvm/LlvmValues.fs` repeat initializers (~545-560: a constant
  repeat becomes a first-class `[N x T]` aggregate SSA value inserted into a
  struct and stored; LLVM instruction selection takes 56.7 s at N = 4,096).
- **WHAT.** (a) Rewrite statement-sequence processing in each superlinear phase
  as a loop over the sequence with explicit scope state, so stack depth is
  independent of statement count and per-statement work does not copy
  whole-scope persistent collections. (b) Under RA1: a repeat initializer whose
  element count exceeds 64 lowers to memory instead of an aggregate value: a
  `private unnamed_addr constant` global copied with `memcpy` when the item is
  constant, `memset` when every byte is equal, and a counted store loop
  otherwise; the destination is the value's storage slot. Aggregates of ≤64
  elements keep today's lowering, so their object bytes do not change.
- **WHY.** Compiler crash on valid programs; the 4,096-statement test costs
  18–40 s; the 4,096-element array costs 57 s and, held under the LLVM gate in
  the test host, stalls every native test twice per suite (925 test-s in S3).
- **INVARIANTS.** Diagnostics and HIR/MIR unchanged for all inputs (a); object
  bytes unchanged for repeats of ≤64 elements and for every program without
  larger repeats (b).
- **TESTS.** Corpus `run/` cases: an 8,000-statement function (expect 42), a
  `[42; 4096]` u8 and i32 repeat and a `[Cell{..}; 4096]` struct repeat
  (expect exact element reads); keep `BackendTests` rows (their `[4096 x i32]`
  text assertion changes to the new form; update it under RA1).
- **ACCEPTANCE.** The pathology workload: 8,000 statements compile and run in
  ≤3 s; growth exponent ≤1.2 per phase; `[42; 4096]` compiles in ≤2 s.
- **KILL.** If (b) changes bytes of a program without large repeats, stop.
- **DEPENDS / TIER / SURFACES.** T1.1, RA1 for (b) / C (LLVM) / HIR, LLVM.

### T1.11 Single LLVM verify without a pipeline; in-memory objects; one emission for inspection

- **WHERE.** `src/Buk.Backend.Llvm/LlvmModule.fs`: verify before the pipeline
  (~171-178) and after it (~197-207, also when `PassPipeline = None`, i.e. the
  baseline and development profiles); object round trip through a temp
  directory, `TryEmitToFile`, `ReadAllBytes`, delete (~277-317).
  `src/Buk.Compiler/NativeBuild.fs` ~241-244, ~359-360 and
  `SourceFreeCompilation.fs` ~380-393: reading `RawLlvmText` after a build
  re-runs the whole emission under the gate.
- **WHAT.** (a) Skip the post-pipeline verify when no pass pipeline ran (the
  module is unchanged); keep it when a pipeline ran. (b) Emit the object with
  `LLVM.TargetMachineEmitToMemoryBuffer` (LLVMSharp.Interop 20.1.2 raw API),
  copy from `GetBufferStart`/`GetBufferSize`, dispose the buffer; delete the
  temp-file route. (c) A build that will need inspection text (the
  `RawLlvmText`/`LlvmText` lazies) renders both strings during the one emission
  when requested by the caller up front; tests that read them request inspection
  at build time through the existing inspected-emission entry; delete the lazy
  re-emission path if no caller remains, otherwise keep exactly one route.
- **WHY.** Removes a redundant whole-module verify per emission, a file round
  trip per emission (scanned by antivirus), and the second 30–57 s emission of
  the pathological test.
- **INVARIANTS.** Identical object bytes (prove memory vs file with a byte-parity
  test over bsum, Rift, Weave and a corpus sample); identical inspection text.
- **TESTS.** `BackendTests` (object bytes equal across routes, inspection text
  equal); `LibraryArtifactCacheTests`.
- **ACCEPTANCE.** `llvm-emit` for bsum falls ≥10%; no byte difference.
- **KILL.** Any byte difference between memory and file emission: keep the file
  route and report.
- **DEPENDS / TIER / SURFACES.** T1.1 / C / LLVM.

### T1.12 Toolchain identity lease (LK1)

- **WHERE.** `src/Buk.Compiler/CompilationHost.fs` `PinnedToolchainFingerprints`
  (~237-304, 1-second absolute lease ~252-255), `toolchainIdentity` (~166-173),
  system libraries `ReadAllBytes` + hash (~563-564), SDK libraries per occurrence
  (~524-528); `src/Buk.Codegen/LinkPlan.fs` linker re-hash in `verify` (~311-316),
  plan creation hash (~224-229), SDK (~341-350) and system libraries (~375-379);
  grant route `SemanticOperations.fs` ~34-45; source-free routes
  `SourceFreeCompilation.fs` ~576-591, ~608-612. Linux: `findLinker` spawns
  `which clang` (~156) on every call.
- **WHAT.** One owner `ToolchainFileLease` (in `Buk.Compiler`, new file, added to
  the fsproj after `ChildProcess.fs` and to `status/compiler-architecture.json`):
  per canonical path it records SHA-256, volume serial, 128-bit file ID, size,
  last-write and change time, and holds a `FileShare.Read` handle until the
  process (or host) releases it. `identity path` returns the recorded hash after
  revalidating the identity tuple against the held handle; any difference
  rehashes. Every route above uses it; `LinkPlan` receives identities from it
  instead of hashing. SDK libraries are deduplicated by canonical path. Linux
  linker discovery runs once per process. Delete the 1-second lease,
  `toolchainIdentity` and LinkPlan's own hashing.
- **WHY.** A bsum CLI build hashes 161 MB (69 MB `lld-link.exe` twice, system
  libraries twice); a corpus run case 160–230 MB; ≤10% of the suite (700–1,200
  test-s) and ~0.1 s per CLI build.
- **INVARIANTS.** Identical link plans, receipts and outputs; a changed or
  replaced toolchain file (same size and time but different content is detected
  through the held handle and file ID) always rehashes; trust of timestamps is
  limited to revalidating a held, already hashed file (LK1 text).
- **TESTS.** Lease tests: replace the file (new file ID) → rehash; modify in place
  while not held → rehash; held handle prevents write; equal tuple → no rehash
  (counter). Run on Linux too (`pwsh ./tools/buk.ps1 linux-test -Slice native`).
- **ACCEPTANCE.** `link-verify` span ≤15 ms for bsum; corpus test-seconds fall
  ≥600 in the sprint's S3.
- **KILL.** If a hostile replacement test cannot be made to rehash, stop.
- **DEPENDS / TIER / SURFACES.** LK1 / C (publication-adjacent link trust) /
  native toolchain.

### T1.13 Write outputs only when they change

- **WHERE.** `src/Buk.Compiler/NativeBuild.fs` ~262 (root object write) and
  ~264-276 (copies of 9 objects and 9 `.bki` files); staging materialization
  `PackageCompilation.fs` ~1153-1163.
- **WHAT.** Compare the existing destination's bytes (length, then SHA-256 of the
  existing file against the in-memory bytes' hash) before writing; skip equal
  files. Keep the link unconditional in this sprint (XR1 is Sprint 2).
- **WHY.** Removes 18–36 file writes per build (antivirus-scanned) on every
  unchanged and edited build.
- **INVARIANTS.** Destination contents identical to today after every build.
- **TESTS.** Build twice, assert unchanged files' last-write times did not move
  and contents are equal; corrupted destination is rewritten.
- **ACCEPTANCE.** bsum unchanged build ≤0.75 s together with T1.12.
- **KILL.** none.
- **DEPENDS / TIER / SURFACES.** none / B / native build.

### T1.14 Harness: one rebuild in S3, one compile per matrix case, linear gate scan

- **WHERE.** `tools/buk.ps1` ~1699 (`validate` runs `Invoke-FullReleaseBuild`);
  the documented S3 order in `CLAUDE.md`, `CONTEXT.md`,
  `development/orchestration.md`, `development/validation-policy.md`;
  borrow-matrix accepted cases compile twice (build, then `explain borrow`:
  `BorrowMatrixToolTests.fs` ~213-228 and the engine in `tools/borrow-matrix.ps1`);
  `FactProducerGateTests.fs` ~255-276, ~293-334 (quadratic text scan, 82–92 s).
- **WHAT.** (a) Under HS4, the documented order becomes `grants`, then
  `validate`; update the four documents and the durations they state (use the
  sprint's measured S3). (b) The matrix engine takes the borrow explanation from
  the build's own compilation result (the compiler exposes the conflicts it
  already computed) instead of a second compile; one compile per accepted case.
  (c) The gate scan indexes function boundaries once per file (linear).
- **WHY.** ~1.5 min of S3; 1,000–2,000 hidden matrix worker-seconds; ~90 test-s.
- **INVARIANTS.** The sample's plan, cases, classification and verdicts are
  identical (`BUK_BORROW_MATRIX_BASE` reproduces it); the gate's findings equal.
- **TESTS.** The matrix determinism Fact ("outcomes are identical") and runner
  self-test; `FactProducerGateTests` itself.
- **ACCEPTANCE.** Sample shards' summed wall falls ≥25%; S3 has one full rebuild.
- **KILL.** If the explanation from the build differs from `explain borrow` for
  any case, keep the second compile and report the case.
- **DEPENDS / TIER / SURFACES.** HS4 for (a) / C (S3 evidence, `tools/`) /
  harness.

### T1.15 Content-keyed authority facts and one load per corpus case

- **WHERE.** `src/Buk.Compiler/FfiBindgen.fs` ~265-279 (authority facts cached
  per snapshot object, so every new load re-parses every package);
  `tests/Buk.Tests/CorpusTests.fs` ~406-408 (grant: full workspace load + linker
  hash) and ~515 (build: second load).
- **WHAT.** Key the authority-fact cache by the package's content identity
  (manifest hash + source hashes, which the loader already computes), bounded
  LRU in the process. The corpus runner's grant and build share the snapshot the
  grant loaded (pass it, or let the build's load hit the content-keyed cache).
- **WHY.** Std is parsed twice per corpus case; 200–500 test-s.
- **INVARIANTS.** Authority decisions identical; a changed source changes the key.
- **TESTS.** A test that editing one Std source invalidates only that package's
  facts; the corpus.
- **ACCEPTANCE.** Corpus test-seconds fall ≥150.
- **KILL.** none.
- **DEPENDS / TIER / SURFACES.** none / B / authority, tests infrastructure.

## Out of scope

Anything that changes identities, cache key schemas, trust rules (except LK1),
verification policy, the process model or parallelism: Sprints 2–5.

## Acceptance (sprint gate)

Measured by plan §6 on the landed tree, against the baseline:
1. mirWork ≤ 7,600,000 (expected 7.0–7.5M).
2. S3 end to end ≤ 27 min (expected 24–26).
3. bsum private edit ≤ 3.4 s; bsum unchanged ≤ 0.75 s; 50k private edit ≤ 55 s.
4. Pathology: 8,000-statement function ≤ 3 s, `[42; 4096]` ≤ 2 s.
5. Byte parity of `.bki`, objects and executables for bsum, Rift, Weave, the 50k
   program and every Std package, except programs with repeat arrays of more than
   64 elements (RA1).
6. Every test passes; S3 receipt.

## Test plan

| Test | Type | Expectation |
| --- | --- | --- |
| Numeric-policy package table sums to mirWork | UNIT | exact |
| Contract classification parity (T1.2) | UNIT | identical states |
| Fused walk rejection order (T1.3) | UNIT | same reported problem |
| Primitive fingerprint parity, 50 pinned corpus cases (T1.4) | UNIT | equal |
| Std `.bki` byte parity (T1.7) | UNIT | equal |
| Toolchain lease hostile replacement (T1.12) | UNIT, Linux | rehash |
| 8,000-statement function; 4,096-element repeats (T1.10) | COR | exit 42, exact reads |
| Object bytes memory vs file (T1.11) | UNIT | equal |
| Matrix determinism with single compile (T1.14) | HAR | identical outcomes |

## Review surfaces

1. MIR work removal (T1.2–T1.6, T1.8): equivalence proofs and parity evidence.
2. LLVM and native path (T1.10b, T1.11–T1.13) and LK1 trust.
3. Harness and measurement (T1.1, T1.14, T1.15): evidence semantics unchanged.

## Greenfield

Deleted: the confirmation pass, the duplicate walk, the internal
`materializeApplications` recomputation, the temp-file object route, the
post-pipeline verify without a pipeline, the 1-second lease and LinkPlan's own
hashing, the double matrix compile, the stale scale recipes. No flag keeps an old
route.

## Exit and stop conditions

A task's KILL stops that task, never the sprint. The sprint lands when M1–M4's
completed tasks meet the gate; a missed gate with all tasks done is reported with
data and the owner decides whether Sprint 2 starts.
