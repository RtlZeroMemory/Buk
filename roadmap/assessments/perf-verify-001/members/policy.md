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
| T3.1-kill | A later transform failure on a later-only-rejected input is its own case and stops that input | implemented-unverified | `CompilationDriver.transition` records `transform-failure` after a recorded rejection; no transform failure occurred in the parent run (only MIR051 *verifier* invariants at Primitive/CodegenReady after the six SEM349 cases) | no committed regression yet (no source program triggers it) |
| T3.1-list | List at the parent: corpus, `Category=BorrowMatrixSample`, MIR verifier, hostile, native suites; reported to `main` (R16) | done | `.buk/perf/shadow-t31-parent.json` at `f39384a1`, filter `Category=Corpus\|Category=BorrowMatrixSample\|FullyQualifiedName~MirVerifierTests\|FullyQualifiedName~Hostile\|Category=Native`: 6131 executed, 6130 passed, 1 failed (`CompilerClientTests` "HostLaunch starts the host detached in the image directory with server GC", base host timing under load, MEAS owns it). 47 programs, 119 records: the 21 corpus programs of §10.4, 6 corpus SEM349 async-planner cases (kept in Production, R38), 20 matrix-sample programs (16 mirrors + `g10b-sf-wrap-store-outer`, `rr15b-generic-iterator-pull`, `rr15b-pull-item-kept-across-write`, `rr15d-generic-iterator-first-item`). Direct pipeline (uncommitted probe, reverted): 1599/1599, 6 tests with later rejections, all MIR052 (5 Specialized planner conflicts; ThreadCrossingTests "lock guard bound with use across await names the binding" at Primitive) | reported to `main` (IMPLEMENTED T3.1, classification) |
| T3.5-1 | `BUK_VERIFY` read only by `BuildRequest`; `CompilationWork`; explicit `MirAdmission` parameter from the driver; memo and store keys | open | | |
| T3.5-2 | Production verifies SG only; `.bki` import fully verified; later verifiers and re-derivation Paranoid/Shadow; Paranoid fresh + re-derivation + LLVM per-pass | open | | |
| T3.5-3 | `verify-work` capped at `MaxMirWork`; mirWork and capacity outcomes identical across modes | open | | |
| T3.5-4 | Tests default Production; Paranoid for MIR verifier and hostile tests; `validate` tests step under `shadow-assert`; validation policy documented | open | | |
| T3.5-5 | Deletions (later-phase reuse facts, certificates, counters, physical CodegenReady branch, `BUK_LLVM_VERIFY_EACH`, pinned tests) | open | | |
| T3.5-6 | Forged-input entries for Specialized and Primitive; hostile tests cover all five phases in Paranoid | open | | |
| T3.5-7 | `VerifiedCodegenReady` doc (Production meaning) | open | | |
| T3.5-8 | Compiler docs and `status/` ledgers for the policy | open | | |
| T3.5-inv | Paranoid and Production accept/reject identically with the same diagnostics; outputs identical; capacity identical | open | | on this branch: differs exactly by the shadow list (R5) |
| T3.5-test-capacity | A capacity-limit program yields the same capacity diagnostic in both modes | open | | |
| T3.5-test-verifywork | Bounded forged-input test of the `verify-work` cap | open | | |
| T3.5-acc-mirwork | mirWork <= 6.0M before M4 (Production) | open | | parent 6,983,797 |
| T3.5-acc-host | 50k private edit (host) <= 30 s with T3.6 | integration-only(post-landing gate, R15) | | member route is the indicative one-shot A/B |
| T3.5-kill | Any mode-parity difference keeps the differing verifier in Production | open | | |
| T3.11-order | Shape pre-pass before every fact producer, every mode | open | | |
| T3.11-test | Forged-arity MIR with and without `FromRaw`: structured MIR021 in Production and Paranoid, no exception | open | | |
| T3.11-precedence | Precedence rule recorded; no source program changes | open | | |
| T3.6-pinned | 50 corpus cases + dogfood, Production vs Paranoid: outcomes, diagnostics, `.bki`, objects | open | | failures on this branch must be exactly shadow-list members |
| T3.6-entry | Reusable full comparison entry | open | | |
| T3.6-full | Corpus, matrix sample, bsum, Rift, Weave, 50k, every Std package | integration-only(full mode-parity run, R5) | | |
| R5-paranoid | Corpus in Paranoid green; under shadow-assert failures = shadow list | open | | |
| R5-production | Corpus in Production fails exactly the shadow-list fail cases | dependency(PLANS, AWAIT) | | the shadow list minus the six SEM349 cases (R38) |
| M-mirwork | numeric policy at parent and head | open | | |
| M-time | Indicative one-shot A/B, bsum and 50k private edit | open | | |
| BASE-CLIENT | `CompilerClientTests` "HostLaunch starts the host detached in the image directory with server GC" fails under load | out-of-scope(base timing test, MEAS owns the client test) | parent run at `f39384a1` (WaitForExit 10 s) | not caused by POLICY |
| READY | `Slice=architecture`, FactProducerGate, `PerfParity`, MIR verifier/hostile in Paranoid, `QueryTests`, `BorrowRelationTests`, `CompilerCliTests`, `harness-test`, `check` | open | | |
