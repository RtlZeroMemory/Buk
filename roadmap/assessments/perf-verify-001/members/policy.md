# PERF-VERIFY-001 member POLICY: completion matrix

Member POLICY of the Sprint 3 integration wave (T3.1, T3.5, T3.11, T3.6 pinned
test). Branch `slice/perf-verify-001-policy`, base `efbff990`. Spec:
[PERF-VERIFY-001](../../../slices/PERF-VERIFY-001.md); binding rulings:
[plan §10.1 and §10.4](../../../compiler-performance-plan.md#104-sprint-3-perf-verify-001)
and the coordinator journal rulings R5-R8, R16, R17. Decisions VC1, VC1-R and
CORPUS1 stay as written in the [decision log](../../../../development/decision-log.md).
Time numbers are indicative: seven writers share one 8-core machine (ruling R1).

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`,
`killed`, `skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`,
`out-of-scope(<reason>, <spec>)`.

## Design note (Phase A, written before any build)

### Owners and new types

- `src/Buk.Base/VerificationPolicy.fs` (new; fsproj after `Primitives.fs`;
  `status/compiler-architecture.json` row): `ShadowMode = ShadowRecord |
  ShadowAssert`; `VerificationPolicy = Production | Paranoid | Shadow of
  ShadowMode`; module `VerificationPolicy`: `ofSetting` (null/absent ->
  Production, `paranoid`, `shadow`, `shadow-assert`, anything else -> Error, fail
  closed), `name` (key text), `reusesProofs` (Production, Shadow),
  `runsSkippedChecks` (Paranoid, Shadow), `verifiesEachLlvmPass` (Paranoid only,
  R7).
- `BuildRequest` (the one reader, R6): `verification request : Result<_, string>`
  from `BUK_VERIFY`; `shadowDirectory request` from `BUK_VERIFY_SHADOW_DIR`
  (required for `shadow`, optional for `shadow-assert`). `verifyEachPass` is
  deleted.
- `CompilationWork.Verification` (set where the work is built; an invalid value
  refuses the request with a request error naming `BUK_VERIFY` at the entries that
  build works: CLI/host dispatch and the in-process `Service` builds).
  `CompilationHost.checkVerifyWork work ()` mirrors `checkMirWork` on the counter
  `verify-work`, capped at `MaxMirWork` (R7).
- `MirAdmission` (all transitions): explicit `policy` and `verifyWork` parameters
  on `lowerWithReuseWithWork`, `instantiateWithWork`, `specializeWithWork`,
  `primitiveWithWork`, `codegenReadyWithWork`, `verifiedContracts`,
  `checkedContracts`; `CompilationDriver` passes the work's policy. The test/tool
  conveniences (`lower`, `instantiate`, `specialize`, `primitive`,
  `codegenReady`) are Paranoid with no work (see QUESTION Q1).
  - Production: SemanticGeneric verifier (authority, refinement, structure,
    borrow, flow, cleanup) with SG reuse facts; later verifiers and P6
    re-derivation do not run.
  - Paranoid: all five verifiers fresh (no `previous` lowering/borrow/flow facts,
    no certificates), re-derivation, LLVM per-pass verification; skipped-check
    work charged to `verifyWork`; a rejection is the outcome (today's behaviour).
  - Shadow: Production's route, plus the skipped checks fresh, charged to
    `verifyWork`. A skipped-check rejection is recorded in the produced body's
    facts (`ShadowRejections: (MirPhase * MirRejection) list`, cumulative along
    the chain; Primitive ones after the kept relocation) and the chain continues
    with the unverified output; an SG rejection stops as in Production.
    `Pipeline.shadowRejections` exposes them.
- `MirSummaryScheduler.verifyVerifiedWithWork` (VC1-R call policy): split into
  the production part (state coverage, `Unavailable`, the capsule-template
  "published contract covers its body" check, which checks imported data) and the
  `Verified` re-derivation of relation and access contracts (Paranoid/Shadow
  only). See QUESTION Q2.
- `CompilationDriver`: takes the policy, `checkVerifyWork` and a shadow sink;
  after each phase it renders that phase's new shadow rejections through the same
  `failure generic` presentation (ID, file, offset) and hands them to the sink;
  under `ShadowAssert` any finding turns the request into
  `CompilerInvariantFailure "shadow-assert: ..."` (Q3); a phase failure after a
  recorded finding is recorded as its own `transform-failure` record (T3.1 KILL).
  At the T3.1 commit (Production still runs all five) the driver reports the first
  finding as the outcome, so the outcome is the ordinary one; T3.5 deletes that
  line (the outcome is Production's).
- `src/Buk.Compiler/VerificationShadow.fs` (new): the process's JSONL appender
  `<dir>/shadow-<pid>.jsonl`, lines `{case, phase, rule, id, file, offset}`
  under one process lock. `case` = the build's root package directory (Q4);
  `rule` = `borrow` | `suspension` | `rule:<kind>` | `invariant`; invariant
  findings carry their `MIR0xx` code as `id`, file `""`, offset `-1`.
- Test side: `CorpusTests` writes `{root, case}` labels to
  `<dir>/cases-<pid>.jsonl` when the shadow directory is set (helper in
  `TestHelpers`); `tools/buk.ps1 test -Filter <f> -VerifyShadow <out.json>` sets
  `BUK_VERIFY=shadow` and a fresh `BUK_VERIFY_SHADOW_DIR` for the run (subprocess
  compilers inherit it), tolerates a red run, joins records to labels, strips the
  artifact-root GUID from unlabeled roots, sorts and writes
  `{ programs: [{ case, phases, records }] }`. `validate`'s `tests` step runs under
  `BUK_VERIFY=shadow-assert` (scoped to that step); documented in
  `development/validation-policy.md`.
- `TestHelpers`: `Helpers.verification` (lazy, from `BuildRequest.ofProcess ()`,
  Production by default, shadow-assert under `validate`) drives the source MIR
  helpers (`codegenReady*`), which assert no shadow rejection in assert mode;
  in-process `Service` compilations read the same request snapshot.
- Forged-input entries `tryAdmitSpecializedUnchecked`, `tryAdmitPrimitiveUnchecked`
  (fresh, every check, as the Instantiated one).
- Keys (R6): `LibraryCompilationMemo.key` and `executableKey` replace the
  `llvm-verify-each` field by `verification` (`VerificationPolicy.name`), schema
  v4 -> v5; the `diagnosticVerification` bypasses of admissions, import reuse,
  executable reuse and link store are deleted (Paranoid bypasses MIR reuse facts
  and certificates only). Backend keeps its `verifyEachPass` bool (LLVM option),
  derived from the policy at the four call sites; comments in `LlvmModule`,
  `BackendApi` updated.

### Deleted (T3.5 item 5)

`MirReuseFacts` phase maps (it becomes SG borrow certificates, SG flow
certificates, lowered bodies); `MirPhaseFacts.BorrowCertificates`/the per-phase
`completedVerification`; later-phase `borrowReuse`/`flowReuse`; the physical
CodegenReady branch (`borrowReuse false facts.BorrowCertificates`);
`BuildRequest.verifyEachPass`, every `BUK_LLVM_VERIFY_EACH` reader (src, three
tests, `compile-scale.ps1` list -> `BUK_VERIFY`, docs in
`compiler/incremental-compilation.md`); counters `instantiated-|specialized-|
primitive-|codegen-ready-` `borrow-*`/`flow-*` and the tests pinning them
(`QueryTests` ~85-110, ~181-191, ~400-457 where they read later-phase counts;
`BorrowRelationTests` ~556-610; `CompilerCliTests` ~1650-1700
`codegen-ready-borrow-hits`). `instantiated-generic-*` (SG reuse) stays.

### T3.11

One owner `MirValueVerification.verifyShapes` (context-free shape rules: MIR021
case owner and payload arity, plus the arity siblings behind the unchecked
`List.zip` sites the BORROW matrix listed, found by a read-only helper), exposed
through `MirVerification.verifyShapes`, called first by admission's verification
in every mode (before `verifyRefinement`, which reads relations, and before
`verifyUncheckedWithStructures`' provenance, borrow, flow, cleanup and relation
producers). Precedence rule: malformed MIR reports MIR021 (or its sibling) first.
Tests: the forged `Choice.Some(41)` -> `[x; x]` probe with and without a `FromRaw`
reconstruction, Production and Paranoid, structured MIR021 and no exception.

### T3.6

`tests/Buk.Tests/ModeParityTests.fs` (Slice `PERF-VERIFY-001`, Category
`ModeParity`, affinity rule): 50 pinned corpus cases (run, fail, async, defer,
generics; no exclusion) and bsum, each built in-process twice (requests whose
environment differs only in `BUK_VERIFY`), comparing outcome, ordered diagnostics
(ID, file, offset), `.bki` bytes and object bytes. A full entry gated by
`BUK_MODE_PARITY_SCOPE` (corpus, matrix sample, dogfood, 50k, Std) for the
integration writer.

### Pricing and measurement

mirWork by `numeric-policy -Strict` at `efbff990` and at the head (Production;
expected drop ~11.5% + 6.2% of the baseline share). Indicative one-shot A/B
(`BUK_HOST=0`, N = 5): `scale -Workloads bsum,scale -Sizes 50000 -Repeat 5
-OrdinaryBuilds -SkipRust`, parent vs head.

### Risks

- The direct pipeline convenience default (Q1).
- A Shadow record of a Std finding is written once per process memo key (the
  first case that compiled Std); acceptable because findings name their file.
- Splitting `verifyVerifiedWithWork` must keep the capsule cover check in
  Production (import trust).
- Expected state on this branch alone (R5): Production accepts the shadow-list
  programs until PLANS and AWAIT merge.

## Matrix

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| T3.1-type | `VerificationPolicy` (Production, Paranoid, Shadow record/assert) in `Buk.Base` | done | `f39384a1` `src/Buk.Base/VerificationPolicy.fs`; `VerificationPolicyTests."BUK_VERIFY selects exactly the four policies and refuses any other value"`, `"an invalid BUK_VERIFY or shadow without a directory refuses the build"` (run `Category=VerificationPolicy\|FullyQualifiedName~QueryTests`, 64/64 passed) | R6: `BuildRequest.verification` is the one reader |
| T3.1-shadow | Shadow runs every later verifier, records (phase, rule, ID, location after relocation), continues only while SG accepted; outcome is the ordinary one | done | `f39384a1` `MirAdmission.laterCheck` + `CompilationDriver.transition`; `VerificationPolicyTests."shadow reports Production's outcome and records only what a skipped check rejects"` (records exist at `f39384a1`: assert branch taken), `"a shadow rejection renders one record per diagnostic with its location"`; smoke run `.buk/perf/shadow-smoke.json` | At T3.1 Production still runs all five, so the driver reports the first finding (`ordinary`); T3.5 deletes `ordinary` |
| T3.1-sink | JSONL `{case, phase, rule, id, file, offset}` per process under `BUK_VERIFY_SHADOW_DIR` | done | `f39384a1` `src/Buk.Compiler/VerificationShadow.fs` (`shadow-<pid>.jsonl`, case = build root directory, R26 Q4) | |
| T3.1-harness | `test -Filter <f> -VerifyShadow <out.json>` merges and sorts | done | `f39384a1` `tools/buk.ps1` `Invoke-VerifyShadowTests`, `Merge-VerifyShadow`, fixture `Test-VerifyShadowMerge`; `harness-test` PASS (harness-self-test, architecture, 46 rejection cases) | corpus labels via `Helpers.labelShadowCase` (`cases-<pid>.jsonl`, R26 Q4) |
| T3.1-invariant | Behaviour unchanged when the policy is not Shadow | done | `f39384a1`: shadow run below, every corpus/matrix/native test green except the base timing failure; probe run 1599/1599 | |
| T3.1-kill | A later transform failure on a later-only-rejected input is its own case and stops that input | done | review fix F2 (section below): `VerificationShadow.transition` (moved from the driver) records `transform-failure` after a recorded rejection; `VerificationPolicyTests."a driver transition reports recorded rejections, records a later transform failure and fails under assert"` drives it with stub steps (a throwing step and a non-user rejection after a recorded one; none before a record; cancellation not recorded) | no source program triggers it; the stub-step test is the regression |
| T3.1-list | List at the parent: corpus, `Category=BorrowMatrixSample`, MIR verifier, hostile, native suites; reported to `main` (R16) | done | `.buk/perf/shadow-t31-parent.json` at `f39384a1`, filter `Category=Corpus\|Category=BorrowMatrixSample\|FullyQualifiedName~MirVerifierTests\|FullyQualifiedName~Hostile\|Category=Native`: 6131 executed, 6130 passed, 1 failed (`CompilerClientTests` "HostLaunch starts the host detached in the image directory with server GC", base host timing under load, MEAS owns it). 47 programs, 119 records: the 21 corpus programs of §10.4, 6 corpus SEM349 async-planner cases (kept in Production, R38), 20 matrix-sample programs (16 mirrors + `g10b-sf-wrap-store-outer`, `rr15b-generic-iterator-pull`, `rr15b-pull-item-kept-across-write`, `rr15d-generic-iterator-first-item`). Direct pipeline (uncommitted probe, reverted): 1599/1599, 6 tests with later rejections, all MIR052 (5 Specialized planner conflicts; ThreadCrossingTests "lock guard bound with use across await names the binding" at Primitive) | reported to `main` (IMPLEMENTED T3.1, classification) |
| T3.5-1 | `BUK_VERIFY` read only by `BuildRequest`; `CompilationWork`; explicit `MirAdmission` parameter from the driver; memo and store keys | done | `29892f90`: `BuildRequest.verification` sole reader; `verifiesEachLlvmPass` from the policy; driver passes `verification.Policy` to every `MirAdmission` transition and `lowerWithReuseWithWork`; `CompilationHost.checkVerifyWork`; memo key field `verification` (schema v5), executable key v5; `diagnosticVerification` bypasses deleted; `PackageCompilation.projectPackageInterface` takes the request; `RequestInputTests` green (870/870 run, TRX `0d10cd66`) | R6, R26 |
| T3.5-2 | Production verifies SG only; `.bki` import fully verified; later verifiers and re-derivation Paranoid/Shadow; Paranoid fresh + re-derivation + LLVM per-pass | done | `29892f90`: `MirAdmission.skippedCheck` (Production skips, Paranoid rejects, Shadow records), `verifyFresh` (no reuse facts/certificates); SG ends with `verifyContractStates`; re-derivation `verifyRederivation` Paranoid/Shadow only; Specialized planner conflicts an Error in every policy (R38); `.bki` import unchanged (ImportAdmission/ImportFacts/Projection hostile green). corpus at `5341b9d7` (`test -Filter "Category=Corpus"`, 4746 rows): Production 4725 passed / 21 failed (TRX `.buk/test-results/9449557c.../...00_00_50`), Paranoid 4746/4746 (`2489b4cc.../...00_05_27`), shadow-assert 4725 / 21 failed (`7330cbce.../...00_11_40`) | Shadow follows Production in `verifiedContracts`/`checkedContracts` (no driver to record to; documented in the .fsi) |
| T3.5-3 | `verify-work` capped at `MaxMirWork`; mirWork and capacity outcomes identical across modes | done | `VerificationPolicyTests."skipped checks charge verify-work only, so mir-work and capacity outcomes match across policies"`: equal fingerprints and mir-work in Production and Paranoid, Production verify-work 0 (also with cap 0), Paranoid verify-work > 1, same mir-work capacity at mirWork-1, Paranoid bounded by `verify-work` capacity (Observed = cap+1) | R7 |
| T3.5-4 | Tests default Production; Paranoid for MIR verifier and hostile tests; `validate` tests step under `shadow-assert`; validation policy documented | done | `29892f90`: `Helpers.verification` (process request, Production default); `tools/buk.ps1` `Invoke-ShadowAssertTests` for the `tests` step; `development/validation-policy.md` "The verification policy of the `tests` step"; MIR verifier and hostile suites use the policy-less (Paranoid) forms and forged entries (R26), and pass with process `BUK_VERIFY=paranoid` (TRX `9cc2381d`: 602 passed; the 5 failures there are SG-reuse counter tests, see note) | Under a Paranoid process policy SG reuse is bypassed by design, so 5 session-reuse tests (QueryTests "a seeded candidate rejects...", "fresh candidate binding reuses only completed exact input function proofs"; CompilerCliTests "edited session measurement ... (valid: True)", both Copy-descriptor tests) observe 0 hits; they pass under Production and shadow-assert (Shadow reuses SG proofs). Paranoid is not an inner-loop or S3 configuration (CORPUS1). |
| T3.5-5 | Deletions (later-phase reuse facts, certificates, counters, physical CodegenReady branch, `BUK_LLVM_VERIFY_EACH`, pinned tests) | done | `29892f90`: `MirReuseFacts` SG-only; `MirPhaseFacts.BorrowCertificates`, `borrowReuse`/`flowReuse` per phase, `completedVerification`, the physical CodegenReady branch, `MirBorrow` `Collect` flag (no remaining false user), `BuildRequest.verifyEachPass` and every `BUK_LLVM_VERIFY_EACH` reader (src, 3 tests, `compile-scale.ps1` list, `compiler/incremental-compilation.md`) deleted; later-phase counters gone; pinned tests trimmed or retargeted to `instantiated-generic-*` (QueryTests candidate/flow-proof tests, BorrowRelationTests pipeline theory, CompilerCliTests 2 tests, FfiTests reuse test, ImportAdmission/ImportFacts branches, LibraryArtifactCacheTests rewritten as "Paranoid products are keyed apart from Production's and reused under Paranoid") | R2, R6 |
| T3.5-6 | Forged-input entries for Specialized and Primitive; hostile tests cover all five phases in Paranoid | done | `29892f90`: `tryAdmitSpecializedUnchecked`, `tryAdmitPrimitiveUnchecked` (fresh, every check, every policy); `VerificationPolicyTests."forged bodies are rejected by every phase's verifier in every policy"` (5 phases x Production/Paranoid) | |
| T3.5-7 | `VerifiedCodegenReady` doc (Production meaning) | done | `29892f90`: `VerifiedCodegenReady` doc comment in `MirAdmission.fs`; `compiler/borrow-solver.md` "Verification policy" | |
| T3.5-8 | Compiler docs and `status/` ledgers for the policy | done | `29892f90`: `compiler/borrow-solver.md` (P6, P8, P6 for access, verification policy), `compiler/incremental-compilation.md`, `development/validation-policy.md`, `status/compiler-architecture.json` MIR admission stateLifetime; VC1/VC1-R/CORPUS1 rows unchanged | |
| T3.5-inv | Paranoid and Production accept/reject identically with the same diagnostics; outputs identical; capacity identical | dependency(PLANS, AWAIT) | corpus at `5341b9d7` (`test -Filter "Category=Corpus"`, 4746 rows): Production 4725 passed / 21 failed (TRX `.buk/test-results/9449557c.../...00_00_50`), Paranoid 4746/4746 (`2489b4cc.../...00_05_27`), shadow-assert 4725 / 21 failed (`7330cbce.../...00_11_40`); the 21 Production failures are exactly the shadow list's corpus programs minus the six SEM349 cases (set equality with shadow-assert checked) | R5: Production accepts them until PLANS and AWAIT move the facts |
| T3.5-test-capacity | A capacity-limit program yields the same capacity diagnostic in both modes | done | same test as T3.5-3: `capacity Production = capacity Paranoid`, limit `mir-work` | |
| T3.5-test-verifywork | Bounded test of the `verify-work` cap (spec: "bounded forged-input test") | done | same test as T3.5-3: a valid program's Paranoid route with `verify-work` cap = observed-1 fails with `verify-work` capacity; the test comment says so (review fix F5) | the bounded input is a valid program, not forged MIR: the forged-input entries charge no work (`ignore`), so a forged body cannot exercise the cap |
| T3.5-acc-mirwork | mirWork <= 6.0M before M4 (Production) | done | `numeric-policy -Strict` at `5341b9d7`: mirWork 5,792,905 (`.buk/perf/np-policy-head.json`) vs 6,983,797 at `efbff990` (coordinator, R2): -1,190,892 (-17.05%) | <= 6.0M met on this branch alone |
| T3.5-acc-host | 50k private edit (host) <= 30 s with T3.6 | integration-only(post-landing gate, R15) | | member route is the indicative one-shot A/B |
| T3.5-kill | Any mode-parity difference keeps the differing verifier in Production | dependency(PLANS, AWAIT) | mode parity on this branch differs exactly by shadow members (T3.6-pinned) | integration decides with the empty shadow list (R5) |
| T3.11-order | Shape pre-pass before every fact producer, every mode | done | `3d35fa34`: `MirValueVerification.verifyShapes` (MIR021) called in `MirVerification.verifyUncheckedWithStructures` before `verifyProgramMetadata` and every flow, borrow, relation, provenance and cleanup producer, all policies (forged entries too) | every unguarded zip site found (Provenance 441, BorrowIssue 1536, BorrowRecovery 1671, BorrowCalls 623, BorrowExports 511, MirRelationInference 2199/2394) is a sum-case payload zip; products carry their field ids |
| T3.11-test | Forged-arity MIR with and without `FromRaw`: structured MIR021 in Production and Paranoid, no exception | done | `VerificationPolicyTests."a forged sum payload arity is a structured MIR021 rejection before any fact producer"(false|true)`: SG forged entry and Instantiated forged entry after Production and Paranoid instantiation -> `MIR021`; with the call disabled (uncommitted probe) both rows threw `ArgumentException` "The lists had different lengths" | |
| T3.11-precedence | Precedence rule recorded; no source program changes | done | rule as revised by review fix F3 (ruling R56): authority, then (SemanticGeneric) the P6 refinement check, then inside the structural verifier the header checks (MIR015 snapshot, MIR007, MIR008) and SemanticGeneric materialization, then MIR021 before program metadata and every flow, borrow, relation-inference and provenance producer (doc comment of `verifyShapes`, `compiler/borrow-solver.md` "P6 for access"); corpus unchanged in every policy (above); FactProducerGate allowlist row `sumShapeHolds, 1, accepts` | no source program produces MIR021; the r1 text "MIR021 before any other rejection" was wrong |
| T3.6-pinned | 50 corpus cases + dogfood, Production vs Paranoid: outcomes, diagnostics, `.bki`, objects | dependency(PLANS, AWAIT) | `5341b9d7` `ModeParityTests` (Category ModeParity): 50 corpus rows + bsum; 45 + bsum pass, 6 differ, exactly shadow members: `fail/borrow-fix-defer-alias/defer-alias-read-after-holder-write`, `fail/borrow-aliases/write-before-pending-defer`, `fail/memory-safety/split-source-defer-read`, `fail/memory-safety/await-result-loan-write-next-statement`, `fail/memory-safety/g10b-add-outer-loop`, `fail/borrow-fix-g1c2/runtime-spawn-direct-change-parent-write`; the SEM349 rows (`async-loop-copy`, `lock-guard-across-await`) are equal | compares outcome, ordered diagnostics (ID, file, range), object, executable, codegen identity, every `.bki` |
| T3.6-entry | Reusable full comparison entry | done | `ModeParityTests."Production and Paranoid build the selected scope identically"` (Category ModeParityFull): `BUK_MODE_PARITY_SCOPE=corpus,dogfood,std`, `BUK_MODE_PARITY_PACKAGES=<manifest;...>` (50k program, matrix sample packages); compares nothing when unset | R5: run by the integration writer |
| T3.6-full | Corpus, matrix sample, bsum, Rift, Weave, 50k, every Std package | integration-only(full mode-parity run, R5) | | |
| R5-paranoid | Corpus in Paranoid green; under shadow-assert failures = shadow list | done | corpus at `5341b9d7` (`test -Filter "Category=Corpus"`, 4746 rows): Production 4725 passed / 21 failed (TRX `.buk/test-results/9449557c.../...00_00_50`), Paranoid 4746/4746 (`2489b4cc.../...00_05_27`), shadow-assert 4725 / 21 failed (`7330cbce.../...00_11_40`) | shadow-assert failures = the same 21 programs (`CompilerInvariantFailure shadow-assert`) |
| R5-production | Corpus in Production fails exactly the shadow-list fail cases | dependency(PLANS, AWAIT) | corpus at `5341b9d7` (`test -Filter "Category=Corpus"`, 4746 rows): Production 4725 passed / 21 failed (TRX `.buk/test-results/9449557c.../...00_00_50`), Paranoid 4746/4746 (`2489b4cc.../...00_05_27`), shadow-assert 4725 / 21 failed (`7330cbce.../...00_11_40`) | shadow list minus the six SEM349 cases (R38): 8 defer, 9 reclaim, 3 await, runtime-spawn-direct-change-parent-write |
| M-mirwork | numeric policy at parent and head | done | parent 6,983,797 (`efbff990`, R2), head 5,792,905 (`5341b9d7`): -17.05% | |
| M-time | Indicative one-shot A/B, bsum and 50k private edit | done | **indicative** (shared machine, arms sequential about 1 h apart, not interleaved; `DOTNET_PROCESSOR_COUNT=2`; `scale -Workloads bsum,scale -Sizes 50000 -Repeat 5 -SkipRust`, one-shot `BUK_HOST=0`, N = 5 medians): parent `efbff990` (detached experiment worktree, removed) vs head `5d1be32d` (with R52). bsum private edit (client) 4.35 -> 3.49 s, mir column 1.0 -> 0.6 s, alloc 1.5 -> 1.3 GB; bsum private edit direct 3.65 -> 3.76 s (noise band); 50k edit 68.22 -> 43.56 s (-36%), mir 41.9 -> 21.1 s, alloc 41.8 -> 27.3 GB | raw: `.buk/perf/scale-ab-head/summary.txt`; parent summary copied in the session scratchpad log; the sprint gate is measured by the coordinator (R15) |
| BASE-CLIENT | `CompilerClientTests` "HostLaunch starts the host detached in the image directory with server GC" fails under load | out-of-scope(base timing test, MEAS owns the client test) | parent run at `f39384a1` (WaitForExit 10 s) | not caused by POLICY |
| HARNESS | `tools/buk.ps1` changes (`Invoke-ShadowAssertTests`, `-VerifyShadow`) | done | `harness-test` at `5341b9d7`: PASS harness-self-test, architecture-self-test (46 rejection cases) | |
| PRODUCTION-SELECTIONS | QueryTests, BorrowRelationTests, CompilerCliTests, PerfParity, `Slice=architecture`, FactProducerGate, primitive inventory, LibraryArtifactCache, ImportAdmission, ImportFacts, FfiTests, SummaryProduction | done | `5341b9d7`, Production: 870/870 passed (TRX `0d10cd66`) | |
| READY | `Slice=architecture`, FactProducerGate, `PerfParity`, MIR verifier/hostile in Paranoid, `QueryTests`, `BorrowRelationTests`, `CompilerCliTests`, `harness-test`, `check` | done | `check` PASS at the R52 head (truth, format, build, architecture 33/33, locks, scalars, diff-check); selections above (focused 870/875 with the 5 ModeParity shadow members; Production 870/870 before R52; Paranoid hostile/MIR verifier 602 + 5 noted; corpus three policies; harness-test PASS) | |


## Ruling R52 (Production keeps the Instantiated verifier)

Applied after `e1c26ad4`: `MirAdmission.verifyInstantiated` runs the Instantiated verifier in every
policy, charged to mir-work (the one seam where the integration narrows it to the functions whose
instantiated form differs; scope here: every function); Shadow records nothing there. Docs say "VC1
as amended by ruling R52" (`MirAdmission` header and .fsi, `compiler/borrow-solver.md`,
`development/validation-policy.md`, `status/compiler-architecture.json`). Evidence at the R52 commit:
- corpus Production 4726 passed / 20 failed (TRX `0bf92891.../...01_19_38`), shadow-assert 4726 / 20
  (`8966c2e5.../...01_24_22`), the same 20: the shadow list's corpus programs minus the six SEM349
  and minus `fail/borrow-fix-g1c2/runtime-spawn-direct-change-parent-write` (now rejected in
  Production, SEM125 at Instantiated); Paranoid unchanged (4746/4746 at `5341b9d7`; R52 changes
  only Production and Shadow).
- ModeParity: 5 failures, exactly `defer-alias-read-after-holder-write`, `write-before-pending-defer`,
  `split-source-defer-read`, `await-result-loan-write-next-statement`, `g10b-add-outer-loop`;
  focused selection 870/875 (VerificationPolicy, ModeParity, QueryTests, BorrowRelationTests,
  CompilerCliTests, FactProducerGate, `Slice=architecture`, PerfParity, MirVerifierTests, Hostile).
- mirWork (`numeric-policy -Strict`, `.buk/perf/np-policy-r52.json`): 5,992,394 vs 6,983,797 at
  `efbff990`: -991,403 (-14.20%); <= 6.0M still met. Before R52 it was 5,792,905 (-17.05%): the
  kept Instantiated verification costs 199,489.
Rows above that cite `5341b9d7` numbers are superseded by these where they differ (T3.5-inv,
R5-production, T3.6-pinned, M-mirwork, T3.5-acc-mirwork).
## Findings

- **SG certificates miss for Kernel/Std importers (ruling R44).** Probe at T3.5 (uncommitted,
  reverted) in `MirBorrow.compatibleCertificates`: the previous and current SemanticGeneric
  `BorrowEnvironment` differ in exactly `Applications`, `Definitions`, `Arrays`, `TypeParameters`
  and `CopyBound` (dense TypeIds), every other field equal; unchanged Kernel candidate:
  `instantiated-generic-borrow` attempts 16, captured 16, hits 0. At the base the later phases'
  hits hid it; no Production loss versus the base. Carried to PERF-IDENTITY-001 (R44). The
  invalidation property is tested where reuse hits: `CompilerCliTests."changed Copy descriptor
  callee forces a miss of the unchanged caller loan proof it reused"` (non-Kernel; hits = attempts
  > 0, edited candidate rejects SEM202 fresh = reused).
- **Removed counter assertion.** `CompilerCliTests."changed Copy descriptor source produces fresh
  and retained equivalent current relations"` asserted `codegen-ready-borrow-hits` > 0, which came
  from the deleted physical CodegenReady branch (certificates of the same compile), not retention.
- **Precedence change (forged MIR only).** Under Paranoid a forged SG body with both an
  Unavailable access contract and a differing Verified relation now reports the Unavailable
  first (contract states run before re-derivation).
