# Frozen consumer-owner source consultation

Original report prepared 2026-10-14 UTC by visible reviewer chat 01a1376a-8801-7bc3-b635-e8b4abb880bd, actual model gpt-6.1-sol, effort xhigh. This is an independent preliminary source consultation, not final Tier-C clearance, a review round, a personal census/benchmark check, an execution result or an S3 attestation.

**Disposition: four confirmed source findings remain.** Two prevent the test assembly from compiling; the other two affect the newly exposed evidence transport. The 78-row request is an unexecuted declaration, not evidence that these paths work. The sole writer must repair the owners and retain a new actual source/request tuple before an authorized execution. This reviewer made no repository, index, ref, source, evidence, expectation or golden changes.

## Exact scope and authority

Assigned repository: C:/Users/k3nig/.codex/worktrees/ae84/Buk-worktrees/borrow-baseline-integration-001. Source was read from frozen Git objects, never substituted from F:/Buk or from the moving writer checkout.

| Role | Commit | Actual Git tree |
| --- | --- | --- |
| Custody base | aced68769fe86f691b3291ccb679b3b08f1253bb | 9909bf7912d5bec558f20a589924061fcb16b67e |
| Reviewed SOURCE | 0cb5a27f30b714a1b35730d8c1a401c5bc088303 | eb0c54b79eed76dbc6c3fea9e054b88a66deb14e |
| Request-only retention | b2fc35e8c37516433f5f85d2f1317a6a1e16086b | ad061cdb064f5153b5505b6e1cea88ad4b2a7d80 |

The functional review is SOURCE versus custody base: 17 src/tests/tools paths, plus seven authored specification/assessment paths, 24 changed paths total. Surrounding unchanged owners were followed through BuildRequest, CompilationDriver, LibraryCompilationMemo, PackageCompilation, CompilationHost, ChildProcess, ToolchainFileLease, Buk.Codegen/LinkPlan, the receipt key/output consumer, canonical snapshot classification/rejudging, live census admission and the sole harness TRX evidence owner. This is not a fresh audit of all five Sprint 1 members.

I read the original human Sprint 1 request at C:/Users/k3nig/.codex/attachments/ccb912e8-2d24-4c2b-87be-2996500e6756/Pasted text.txt, the later provisional-implementation authority as recorded in the integration spec/common brief, and BR37/BR38 plus the reported L11-PREP failure and BR39. The requested endpoint remains a reviewed/validated integration PR, stopping before main and Sprint 2. Early implementation does not clear the post-PERF prerequisite. The reviewer dispatch contract requires five final surfaces when SOLVER and CONTRACT lack separate qualifying early review, with each final reviewer personally doing its census-row and benchmark obligations.

Ponytail full and ponytail-review informed this review: confirmed failures, connected owning mechanisms and the smallest complete repair. No subagent, other reviewer role, compiler process or simulated execution was used.

## Confirmed findings

### F1 — P1: remove the unmatched source-free closure

**Primary location:** tests/Buk.Tests/BorrowMatrixArtifact.fs:194, frozen SOURCE. Relevant producer/consumer region: lines 85-194; registration tests/Buk.Tests/Buk.Tests.fsproj:175.

The suffix on the withNativeLinkEvidence action has seven closing parentheses. Six scopes remain open: the producer Result.bind at 89, graph bind at 105, selected-target bind at 163, compiled bind at 172, verified bind at 192, and action at 194. The earlier graph-loading target bind closes at 104 and the source-import bind closes at 171. The seventh closing parenthesis is unmatched.

This is a syntax defect in a registered F# source file, blocking the whole test assembly and therefore the selected matrix/native/ledger evidence. Both real artifact engines share this source-free owner; neither can qualify by bypassing it.

**Smallest repair:** remove exactly the extra terminal closing parenthesis, preserving the captured request, canonical native inputs/order/runtime plan, retained bytes before deletion, canonical verification and Service.linkVerifiedFor chain. Do not replace the nested chain with a second artifact planner or direct process launch.

**Evidence distinction:** the scope count is this reviewer's static source proof. The coordinator's retained L11-PREP-001 observation independently reports the actual supported formatter failure on the same unmodified BorrowMatrixArtifact bytes: src exit 0, tests exit 1, diagnostic “Could not parse file,” eleven partially formatted paths, and no build/test/check/native execution. I did not execute Fantomas or an F# compiler and do not invent a compiler diagnostic.

**Necessary verification:** under a fresh granted window, the corrected file must pass the supported formatting/build stages before focus. Then the existing published-artifact engine test must actually reach consumer import/link/run after producer removal, preserving producer/consumer stage evidence and admitted policy. Compilation alone supplies no native or cleanup proof.

### F2 — P1: remove the obsolete list-valued witness call

**Primary location:** tests/Buk.Tests/RuntimeOracleTests.fs:403. Callee contract: tests/Buk.Tests/NativeSupport.fs:164. Owning paired execution capture: RuntimeOracleTests.fs:81-84 and 107; sibling sourceWithNative:443.

sourceObjects returns a string list at RuntimeOracleTests.fs:398. observeSource binds that list as objects at 402 and passes it as the second argument of recordRuntimeInstrumentation at 403. The changed helper explicitly requires a string evidence-file path in that position. This is a definite list-versus-string F# type mismatch, independent of F1. Once the syntax issue is removed, this registered test file still cannot type-check.

The new shared observe function already loads the correct native-link-evidence.json, captures its before witness and invokes the returned check after the actual source execution. sourceWithNative already removed the corresponding obsolete call and names this ownership at 443.

**Smallest repair:** delete the obsolete call at 403 and keep objects for the existing observe arguments. Let observe own the single actual execution's paired capture. Passing a fabricated evidence file, coercing the list or adding a second witness API would obscure the real producer/consumer contract.

**Necessary verification:** the supported build must compile RuntimeOracleTests. The selected normal/oracle/normal request-mode Fact must execute its actual source runs and retain one paired witness per run, using the observer-produced evidence and actual object order. Do not count an unused returned post-check or duplicate pre-capture as coverage.

**Evidence distinction:** static type/flow proof only. No compiler error code, passed test or native result was observed by this reviewer.

### F3 — P1: include canonical payload and resolved SDK files in native evidence

**Primary locations:** src/Buk.Compiler/NativeBuild.fs:395-403 and 222-230. Public record:70-84. Consumers: tests/Buk.Tests/NativeSupport.fs:176-195, tools/borrow-matrix.ps1:517-535, and the portable projection at NativeSupport.fs:96-128.

The observation exposes object files, logical NativeInputs and order, linker and executable, but drops two file-bearing parts of the existing canonical LinkPlan:

- Runtime.Payloads, including source bytes, destination and recorded identity. PackageCompilation.fs:823-833 deliberately produces this as a separate canonical plan. Ordinary NativeBuild copies the payload at 992-999; source-free linkVerifiedFor copies it at 462-466.
- SystemLibraryPaths/SystemLibraryHashes and resolved SdkLibraries. CompilationHost.fs:614-623 resolves a logical SystemLibrary input with Path=None to an actual SDK file and leased identity; 651-670 installs those selected system/SDK records in the canonical plan. Observing only NativeInputs.Path omits those actual files. NativeBuild's receipt owner already binds them at 307-315, demonstrating the available owning facts.

The omission has a concrete output-corruption path. Use the already supported packaged payload fixture in tests/Buk.Tests/LinkReceiptTests.fs:390-437, whose manifest deploys vendor/payload.dat as out/payload.dat at line 400. Set the evidence path to that absolute deployed path. The canonical plan admits it, the build/link succeeds and copies payload bytes, then withLinkEvidence writes JSON at NativeBuild.fs:235. Its protected paths have no payload source or destination, so it returns Ok after overwriting the payload. LinkPlan's existing runtime-destination disjointness check at Buk.Codegen/LinkPlan.fs:82-118 cannot prevent this: evidencePath is absent from that plan's executable/object/artifact collision set.

The same omission prevents either runtime witness from noticing a payload destination changed during native execution. The SDK branch is also missing: a logical SystemLibrary descriptor with Path=None contributes no selected SDK path to beforeInputs/Get-NativeRunWitness, despite their SDK integrity claim. Explicit evidence-path protection similarly omits the selected SDK files. These are source-visible gaps in the complete canonical native file projection, not a defect in the existing canonical plan verifier. LinkPlan verifies payload/SDK identities, and the receipt key retains them; the new observation/transport loses those facts.

**Smallest complete repair:** extend the existing immutable observation from the same canonical LinkPlan to carry runtime payload source/recorded identity and canonical deployed destination, plus selected system/SDK file identities and their logical occurrence association. Consume that one projection for evidence collision protection and pre/post native witnesses. Verify the deployed payload against its authenticated source identity after copying/before running, and recheck it after execution. Preserve actual linker completion timing and receipt-reused semantics; a reused receipt is not a fresh launch. Update the current portable projection/field assertions consistently, preserving every historical JSON/report/receipt byte.

Do not reconstruct missing inputs by scanning directories or parsing argv; do not flatten SDK occurrences into an ID-only dictionary, demand Buk poison anchors from opaque FFI/payload/SDK files, add another planner, or weaken LinkPlan admission. These are REPAIR obligations in existing supported native/runtime packaging, not new compiler semantics or a new primitive.

**Necessary behavioral/negative coverage:**

1. A packaged payload survives normal cold build, receipt reuse and source-free link with separate evidence; choosing its source or deployed path for evidence refuses safely and leaves bytes intact.
2. Changing the payload source or destination invalidates the appropriate existing plan/receipt; changing a deployed payload between native before/after boundaries is detected.
3. Source-free retention includes producer-private native and runtime bytes before producer deletion and the consumer uses the retained authenticated identities.
4. A resolved SDK/system file appears with its actual selected path/hash, remains opaque to Buk anchor checks and is rechecked; an identity change or evidence-path collision cannot silently qualify.
5. Preserve real native occurrence/order, groups/whole-archive/duplicates, ordinary FFI inputs and receipt-reuse distinction.

The existing payload-relink receipt Fact is not selected in the 78-row request. The observer scope Fact and current schema-count checks also do not exercise payload-bearing evidence transport or SDK resolution. The current marker/control packages have no packaged runtime payload. Do not claim their passing executions, when eventually run, cover these missing dimensions.

**Evidence distinction:** source/control-flow proof plus an existing supported fixture; this reviewer did not execute the overwrite or mutation cases.

### F4 — P2: return a typed evidence collision failure and preserve the build result

**Primary location:** src/Buk.Compiler/NativeBuild.fs:231-239; result precedence at 241-247. CLI consumer: src/Buk.Compiler/Program.fs:331-334, exception transport/rethrow at 552-569.

The evidence writer's collision guard raises invalidArg inside its write block, but that block catches only IOException and UnauthorizedAccessException. A valid absolute evidence path equal to the actual linked executable/object/linker path therefore throws ArgumentException after the action has run.

Concrete public path: build a supported package with --native-link-evidence set to the same absolute executable path selected by --out. After a successful link, collision detection throws rather than returning CompilerFailure; Program therefore skips its normal printLine/diagnostics-JSON failure rendering and rethrows on the entry thread. The bytes are protected, but the new normal user-facing error case escapes the typed API.

There is also a failure-precedence violation: written is evaluated before matching result. If an observed action returns a linker/infrastructure failure and the evidence path collides with an observed input/output, the thrown collision exception replaces that original result. The later Error failure -> Error failure clause cannot restore it. This contradicts the observer/result isolation contract and the otherwise careful IO-failure precedence in this function.

**Smallest repair:** make a collision a typed validation/write result at this owner, so a successful build reports the evidence failure normally and an already failed build keeps its original failure. Preserve the action's own exception and scope restoration. Do not blanket-catch compiler exceptions, change diagnostics, defer the guard to a second CLI implementation or weaken collision protection.

**Necessary behavioral/negative coverage:** direct Service and actual CLI successful-build collisions with executable and object paths; a failed linker action plus a collision; successful build plus denied/unwritable evidence destination; failed action plus evidence IO failure; JSON rendering and request-relative path resolution; no mutation of protected bytes. Public DTO serialization/deserialization should be checked on real cold-link and receipt-reuse rows. The current observer callback sentinel test calls withLinkObserver, not withLinkEvidence; the new grammar/path tests prove accepted spelling and resolution, not these transport/error behaviors.

**Evidence distinction:** static control-flow and exception-type proof only; no CLI failure was executed by this reviewer.

## All 17 functional paths reviewed

Every row received specification-alignment, owning-mechanism/greenfield and test-adequacy consideration; the columns below record each path's particular evidence. “No additional finding” means no confirmed source defect found in the inspected delta, not executed clearance.

| Frozen changed path | Specification and owner trace | Test adequacy / disposition |
| --- | --- | --- |
| src/Buk.Compiler/CommandLine.fs | Closed Flag spelling/arity/command table includes the new build-only option; resolvePaths treats it as a path under the captured request. | New accepted form, current 21-flag count and path test are source coverage; transport/error cases remain F4. |
| src/Buk.Compiler/CompilationHost.fs | Existing verifyLinkPlanWith becomes internal for the source-free caller; canonical discovery/admission order is retained. | No alternate verifier added; SDK/payload evidence loss is in F3, not this verifier. |
| src/Buk.Compiler/NativeBuild.fs | Same AsyncLocal scoped producer, atomic single claim, lazy snapshots, original plan/receipt owner and single ChildProcess launch; source-free verified launch uses a held file lease and re-verifies the plan. | F3/F4. Existing scope and key tests do not cover the new complete evidence writer contract. |
| src/Buk.Compiler/Program.fs | Builds remain under the captured BuildRequest and existing locked/reported routes; optional evidence wraps that action and normal result rendering. | Public accepted spelling is covered; uncaught collision bypasses normal rendering under F4. |
| src/Buk.Compiler/Service.fs | Exposes aliases to the sole observer/evidence/verified-launch and resolved-native-plan owners; immutable DTO facts stay producer-owned. | No duplicate planner/runner/environment reader; actual public transport/schema tests required. |
| tests/Buk.Tests/BorrowBaselineLedgerTests.fs | collectedObservationFacts/problems consumes canonically judged raw cases; live validator calls it and derives raw failure independently of optional tags. | Marker deletion/pass/closure negatives added through the reusable live consumer; anchored hash/judge/TRX checks retained. No new classifier. |
| tests/Buk.Tests/BorrowBaselineReplayTests.fs | Real safe/corrupt native control packages go through both engines, original snapshot/judge and census projection; fixed25 remains collection with separate replay status. | Source assertions cover expected125, genuine marker, projection and rejudge mutations. Runs remain zero; payload/SDK/writer IO missing. |
| tests/Buk.Tests/BorrowMatrixArtifact.fs | Captures producer request/plan, retains private native/runtime/BKI/object bytes before deletion, then canonical source-free compilation/verification/shared launch. | F1 blocks this path; F3 applies to the resulting evidence. Existing dual-engine source-removal/stage test must actually execute. |
| tests/Buk.Tests/BorrowMatrixToolTests.fs | Real in-process engine requires evidence and captured poison request; synthetic/command-boundary fixtures explicitly do not qualify as native witnesses. Preserves stderr and timeout; marker failure prevents success cleanup. | Real engine parity/source-free selections retained; exact marker end-to-end Fact is authored. Shared test file blocked by F1/F2 assembly issues. |
| tests/Buk.Tests/CompilationDriverTests.fs | Adds the admitted instrumentation variant to the existing phase-key matrix; one executor and owning key path remain. | Eight static InlineData rows, including instrumentation; must show physical key separation, not only compilation. |
| tests/Buk.Tests/CompilerCliTests.fs | Adds the accepted evidence command form and updates the closed flag inventory to 21. | Selected new Theory row is one of 64 declarations, narrowed by DisplayName. No new writer collision or JSON error test. |
| tests/Buk.Tests/CorpusTests.fs | Direct corpus build uses the captured oracle request and observer; run consumes the shared before/after witness, replacing directory-sorted object discovery. | Three exact dynamic MemberData rows requested; actual canonical discovery must confirm one each. F3 applies to payload/SDK cases. |
| tests/Buk.Tests/LibraryCompilationMemoTests.fs | Admitted poison mode joins the existing memo-key input variants. Existing memo/executable/codegen owners already bind policy. | New key separation assertion is source-only and belongs in the existing matrix; no independent cache mechanism. |
| tests/Buk.Tests/NativeSupport.fs | Single moved portable projection/capture and canonical completed/reused observation consumer; distinguishes opaque native ObjectFile inputs from emitted Buk anchor obligations; returned closure checks actual after bytes. | F2 caller mismatch and F3 incomplete canonical file set. No arbitrary directory ordering reintroduced. |
| tests/Buk.Tests/RequestInputTests.fs | Keeps BuildRequest as sole process input reader; adds resolution of the new path-valued option without treating profile/module/format strings as paths. | Source reader/path assertions retained; no new backend environment read. |
| tests/Buk.Tests/RuntimeOracleTests.fs | Shared observe owns paired source/source-free execution checks; prepared Buk instrumentation guard uses actual normal/poison objects; original request/unknown-policy/H08 controls remain. | F2. Existing scope test covers callback failure, nested exception restoration, concurrent other roots, later unobserved build and actual link events; not F3/F4. |
| tools/borrow-matrix.ps1 | Existing native runner/CLI/source-free wrapper and canonical classifier retained; exact stderr line yields raw failure before expected125 comparison; snapshot/rejudge stays at the same owner. | Self-test includes ordinary125 vs marker125; full engine regression authored. F3 affects native witness completeness. No runtime self-test executed here. |

The seven authored document changes were also read: integration slice spec, completion-matrix.md, consumer-repairs-001.md, execution-claims.md, integration-record.md, journal.md and truth-reconciliation.md. They distinguish source implementation from execution and retain the pending five-surface/post-PERF/final evidence gates. Their checkpoint's “true input preposts” description is not sufficient for the omitted payload/SDK facts in F3; revise current projections/claims with the owner repair, without rewriting historical observations.

## Connected invariants and bounded positive source conclusions

**Scoped observation and default behavior.** withLinkObserver restores the previous scope in finally, contains snapshot/callback failures in its ConcurrentQueue, and returns them separately. An absolute normalized output root and Interlocked claim prevent other output roots from consuming a request's observer. recordObservation passes a lazy thunk through Option.iter, so an absent observer does not hash snapshot files or write evidence. Same-root concurrent writers are not an admitted ownership scenario. The selected scope Fact checks nested failure, callback failure and different-root concurrency through the real producer. This is static architecture plus authored test coverage; no measured overhead or executed concurrency/IO result is claimed.

**Actual order and opaque inputs.** Object observations follow actual ProcessStartInfo.ArgumentList, mapping canonical published/staged pairs plus native ObjectFile occurrences. NativeOrder retains input/group/whole-archive forms; it is not replaced by sorted directory inventory. NativeSupport and PS distinguish FFI object entries before enforcing poison anchors on emitted Buk objects. The prepared-dependency guard at NativeBuild.fs:540-548 stays Buk-only and at its original call phase at 803; the hostile test at RuntimeOracleTests.fs:986-998 uses actual ordinary/poison producer objects and separately admits an empty object. No policy exception for native FFI is a weakening of a Buk guard. SDK/payload file completeness still needs F3.

**Verification and execution.** Ordinary and source-free routes now share executeLink -> ChildProcess.run and its captured linker environment. linkVerifiedFor does not trust a previously verified token indefinitely: it holds ToolchainFileLease, calls the canonical verifyLinkPlanWith, then launches and copies runtime payloads. Existing LinkPlan refusal/order/file freshness rules and receipt payload/source identity remain. This reviewer found no alternate source-free planner, runner or verifier. Successful actual execution, payload deployment and source removal remain unproved on this candidate because F1/F2 and the unexecuted request block them.

**Policy keys/refusals.** Library memo fields include captured instrumentation; driver phase inputs include instrumentation; executable/codegen identity flows into the receipt key. The new tests extend the same key matrices rather than add another cache. Existing unknown policy CGN004, incompatible published-source policy refusal, prepared physical ORC002 and ordinary H08 SEM202 remain source-visible. No modified producer relaxes those refusals. The ordinary H08 selected Fact requires BUK_ORACLE_CONTROL_EXPECTED absent. A genuine H08 faulty control still needs a separate explicit compiler DefineConstants delta BUK_ORACLE_CALL_ACCESS_CONTROL and true source/image/run tuple; an environment value cannot substitute for that compiler image. Historical control results do not qualify this request.

**Marker and live census consumers.** NativeSupport.hasRuntimeOracleViolation checks an exact stderr line after CRLF normalization, not a bare numeric 125 or substring. Both real engine boundaries retain full stderr and timeout, then project the marker as outcome.failure. Get-MatrixClass at tools/borrow-matrix.ps1:618 gives an accepted marker precedence over expected125/no-verdict/unsupported handling. Snapshot serialization at 1237-1256 retains failure; canonical Read-ComparisonSnapshot rebuilds the outcome/header and rejects a recorded class differing from the judge at 1329-1335. The ledger pins snapshot bytes, matches authentic raw cases, calls this same judge at BorrowBaselineLedgerTests.fs:383-392, and uses authentic TRX counts at 406-419. Live observation admission at 1282-1298 consumes raw failure/status through the extracted helper. NativeFailure deletion, changed class and closure are refused; missing old optional class/replay tags do not erase raw failure. Existing ordinary historical optional-tag behavior remains. Wrong-code/internal-error known-failure marks remain prohibited. The fixed25 Fact may pass collection while every raw wrong-code/ICE case stays failed/open; outer TRX pass is not native replay pass.

## Request identity, finite cardinality and outstanding pins

Request path: roadmap/assessments/borrow-baseline-integration-001/consumer-repairs-001-request.json, read from b2fc35e8. Raw Git bytes: 44,901; SHA256 ec3ab138c562acd289510365014238f90ae783138777adb3e0c497b8644b18d5.

Source inventory: consumer-repairs-001-source-inventory.json, same retention commit. Raw bytes: 79,742; SHA256 149ee97cd016c4dab1789b4c5963934162785ef48fcbdf3f7194edc051ac92ce. All 13 listed file SHA256 and Git blob IDs match SOURCE. All explicit selected definition line/name anchors checked match the frozen files. Selected source hashes in the request match SOURCE.

| Group | Declared selected harness rows |
| --- | ---: |
| oracle-combined-interactions | 6 |
| request-cache-key-owners | 11 |
| matrix-shared-consumers | 3 |
| ssr1-ssr3-current-guards | 21 |
| census-consumer-guards | 24 |
| changed-native-collection | 1 |
| summary-and-msr-siblings | 4 |
| corpus-direct-consumer | 3 |
| new-seam-and-current-grammar | 5 |
| Total | 78 |

The driver input Theory has eight static rows. The DenseParity selected group has nine. C05's single production row is narrowed by its exact DisplayName, retaining eight overlap-neighbor rows separately. The new CLI accepted-command Theory has 64 declarations but the filter selects only its native-link-evidence row. Corpus paths are three explicit existing MemberData targets, expected one each; no dynamic discovery was run. Inherited/dynamic selections and Windows skips must be reconciled from actual harness output, without broadening the filter to manufacture counts. Read-TestRunEvidence, not arithmetic or a local XML parser, is the authoritative future count owner.

One current pin limitation must be resolved at the already mandated current-only refresh: the corpus-direct-consumer group still labels its CorpusTests.fs sourceCommit c00aee7275ff13c7e6694911c4e8982a4d905496 and has no selections/source hash in that group, while the actual changed current consumer is SOURCE (SHA256 513aaa59ae9878ecb796e5ed395b27e936d2086ba3bdcc882846d2d0f360c5f2). The declaration is useful for selection/lineage, but cannot authenticate a future current executable consumer. Capture the actual current source/fixtures/drivers/request at the refreshed clean execution checkpoint; preserve this original unexecuted ec3 request. The 13-file definition inventory is not a complete execution input inventory and does not include the changed helper/tool/Corpus owner bytes.

The request explicitly has executed=false, qualifyingEvidence=false, heavyGoGranted=false, sourceCompiled=false and actualNativeExecutions=0. Its formatExecuted=false describes the original request's preparation point; retain the later failed formatter attempt separately, not as a mutation of this original tuple. The minimum selected Windows native declaration is 17 (13 existing selected programs plus four new marker programs), with two marker layout builds and two C compiler/archive pairs separately declared. Six snapshot cases per engine, eight artifact cases per engine and fixed25 collection are additional declared route cardinalities, not this reviewer's actual run counts. Platform-guard passes cannot count as native execution. New F3/F4 regression selections will require an honestly revised source-linked request/count, not a silent claim that 78 already covers them.

No requested heavy command ran in this reviewer session. Future format/build/exact-filter/check commands must enter through pwsh ./tools/buk.ps1 under fresh root authorization and stop at the first actual failure, retain all partial tuples/counts and explicitly release owned processes. The preliminary focus remains distinct from required final -Affected (or the one explicitly authorized full pre-check).

## Preservation, standards and acceptance limits

The SOURCE delta changes no status, language, development policy, Std source, corpus fixture or perf-parity golden. DenseParityTests.fs, SummaryProductionTests.fs, MirQueryFamilyTests.fs, LinkReceiptTests.fs, Buk.Tests.fsproj and tools/harness-state.ps1 are unchanged from custody base. The existing project registrations remain, including NativeSupport before consumers and BorrowMatrixArtifact before replay tests. DenseParity's t3-7/t4-4 and borrow-baseline-live goldens and counted encoder are untouched; neither capture flag was set by this review. SSR/MSR provenance, the genuine MIR051/current-behavior producers and retained historical execution/report bytes are not repinned.

The canonical census.json is byte-identical to custody base, SHA256 b08c806d04f2c7a1fec8c98a5a51519003a76a6d693797d812d96612d1d35698, with 549 retained rows, 279 cases and its explicitly provisional source-accounting meaning. These are source counts, not newly discovered diagnoses or executed safety arguments. C33 remains contract-unsound; Join(a) remains suspected; unresolved global C05/C20 reach and unsupported platform/source-free claims are not closed by this consultation.

Applicable standards/owners were read in this ongoing review series and their exact frozen bytes were re-hashed here. All entries below except the current integration slice spec are unchanged from custody base; its changed final-review wording was read in full.

| Canonical file | Frozen SHA256 |
| --- | --- |
| AGENTS.md | 276411b20165c0c51d5a85d3e22029dc6e3cf32770c1435500d84cfe37111dac |
| CONTEXT.md | 6d255c831ee333ef92397143f89aebe8e45b92bd9c5c978c6a633281482850d9 |
| development/fsharp-code-standards.md | d1ae30f00eaa7c0d63a7a4f3ded8e582b62a0fdc3ab0fc5aade14b85a0fef03d |
| development/buk-code-standards.md | 2f4cdfb579f6d8d721ee6e39f950d5ad37aa6e684b848a54d8ccbfbdd5b04a23 |
| development/buk-stdlib-code-standards.md | af0fc14b4e73b30fa99e3a0ce3ec06529fd25376d64abbd892caeeb2921b309b |
| development/slice-review-policy.md | 0f14b843ca600dc07e26b2d52b18fcc7fd5d7c5699dadfe98bdb12b361f78995 |
| development/review-language-policy.md | 6140b55c8c692cf5d712d269668fbf6361a14cfc45eb32c1a5ef232a75e85953 |
| development/validation-policy.md | 1e250c86901ccec79630b12e47918e964bd3ce21b2a7b1f7d5196a20d01a7391 |
| development/orchestration.md | e74ad3d28eee8ce9f523c336efec0ec205ebdad0c6c94e6b324b8675cfa6e806 |
| development/greenfield-rules.md | 6599f3026ee326e7936ac809f80a6725ea1fcbd11c583e972820eb623e25129d |
| development/agent-workflow.md | 81d3680e8917953fc5287a1c3bf63b6fbf705c701b1623ca4c927d9c4e81a900 |
| development/testing-strategy.md | cce34ee9cc2176a12423d69a4b8c93defec20b4e1e6dd11f424d0a68d561622b |
| status/language-capabilities.json | de1093053075508ea163234122f0c6336b1d390682c901c409119af472ea5f8d |
| status/stdlib-capabilities.json | f720925020a1d2bcb368b92c105601e964297b337b02985c765e3856eb51c44a |
| status/compiler-architecture.json | f71b3b31338e90755b44b5866742067e2cca6a4d943c5622760704d34067bda6 |
| language/arrays.md | b37204dd02a9a9ba8036177c71db4ef5caa78b8d608ec4285ee545d5131fc674 |
| language/source-ergonomics.md | 4f488a89b1b91e379edcde8a9e101ff2a71f9d3ad2612c8bdc2d685196566e5a |
| roadmap/borrow-final-plan.md | 492c2f99c16e73e5616f2535251bbee3453206382a9261b5188c66d3307e3225 |
| roadmap/slices/BORROW-BASELINE-001.md | 80e66550899b5139d3dda5d290ac91095f1283ead0c7a8bb9142f22ed6369ba7 |
| roadmap/slices/BORROW-BASELINE-INTEGRATION-001.md | 7c599ea3baba3142e362c6f0d13aff3e2020af06e9ba82350b58d90ad473af69 |

No Std implementation/public API change occurred; both Buk standards were still considered. Maintainer/dependency ordering, semantic ownership and warnings remain applicable to the writer's correction/build. No irreversible public semantic choice, proposed-decision ratification or primitive is supplied by these source repairs.

Individually applied lenses:

- Specification alignment: the shared request/observer/classifier architecture follows BR37 and the unchanged parent contract, but F1/F2 prevent evidence and F3/F4 leave required consumer/error invariants incomplete.
- Strategic maintainability/greenfield: repair the existing snapshot, typed evidence writer and stale consumers. Canonical native plan, lease, ChildProcess, TRX reader and judge stay sole owners. Do not add alternate planner/runner/classifier/codec, compatibility shim or FFI anchor exception to a Buk guard.
- Actual test adequacy: the authored scope/mode/marker/key tests are useful but unexecuted. They do not cover payload/SDK projection or evidence IO/collision precedence. Actual negative/boundary runs are necessary; formatting/compilation supplies no runtime, quarantine, cleanup, deployment or non-detection safety result.

Five final surfaces remain required: core borrow/summary/admission; core runtime/request/native/cache/sourcefree; core harness/census/measurements/publication; dedicated SOLVER current behavior; dedicated CONTRACT diagnostic/truth. Each must clear the same settled post-PERF candidate with its own required personal evidence. This original report cannot be credited to any of them. Actual PERF landing/re-anchoring, authoritative prices, final -Affected/required other evidence/check, grants then stdlib-core validate/authentic receipt and readiness remain pending. The latest PERF status here is coordinator-supplied, not a new remote API observation. No land, publish, main merge or Sprint 2 work is authorized by this report.

## Frozen functional source byte manifest

| Path | SHA256 |
| --- | --- |
| src/Buk.Compiler/CommandLine.fs | 0e8d20a6888f17ce30be9da0b5d2fa0d54fdf5c123abe418999e6506d47dd32b |
| src/Buk.Compiler/CompilationHost.fs | aabcdcc14afaa498af1725c531c8b5518514a0874010f31fa7100f2f803c50a6 |
| src/Buk.Compiler/NativeBuild.fs | 86219d043b298660c8fcc9fd798d4b5ac6db52c37356b5297e1f6c8e1c14db1e |
| src/Buk.Compiler/Program.fs | ece9da658ef16f97d2d23ea9e7c609fb7bd6a3e760c2b89571a6dcf4e9992620 |
| src/Buk.Compiler/Service.fs | 3d4c0bf2d8d4f91ce8dd2e44ccd07367e9067ef0aadbfec45528179213198504 |
| tests/Buk.Tests/BorrowBaselineLedgerTests.fs | c87764b3a0782d0b3398fb22ddd22c36c02c2fa67bc485f617c61bf5a3995463 |
| tests/Buk.Tests/BorrowBaselineReplayTests.fs | eb4250b05559e75cb1535927f900aebf7fc041f8911c94b6ebbbca749e29a963 |
| tests/Buk.Tests/BorrowMatrixArtifact.fs | 40c5740d56173829fa27bd7253a6416e488deaeb3f53753e2186525a3a321e6f |
| tests/Buk.Tests/BorrowMatrixToolTests.fs | 197a6bd257d31e183ee36079b606274c11e21be401c163737f76936ac86e1a14 |
| tests/Buk.Tests/CompilationDriverTests.fs | f316ee621b99814630231f1c95427dac695f906701fb8a66ed7faed34b2c36dd |
| tests/Buk.Tests/CompilerCliTests.fs | 2354ceb287bf66156fe1f827648b33f5867c62c0e6df05c82c06be9905862844 |
| tests/Buk.Tests/CorpusTests.fs | 513aaa59ae9878ecb796e5ed395b27e936d2086ba3bdcc882846d2d0f360c5f2 |
| tests/Buk.Tests/LibraryCompilationMemoTests.fs | 4f84bddd1471852244260352e26343f9448dcc7237eb43c74ee287db587ceb44 |
| tests/Buk.Tests/NativeSupport.fs | 690313e39de53dc2b3048432fb6c1c7f6f0bb4cdb982e1cdbe9f0dfea9c192dc |
| tests/Buk.Tests/RequestInputTests.fs | 4a7d816559a782f2ed4cdb4cf520f28ce75654df1eae8c592b22cdda8188a3a9 |
| tests/Buk.Tests/RuntimeOracleTests.fs | ae7c3da1edbc17646bf9f84d22edb0dda183cdf6e75f3d1e92b730456e908147 |
| tools/borrow-matrix.ps1 | a5f757b9ef9c4f7b6e9425f4cd3a8c366775382df3d4d6fb1ec28fe3e746e627 |

## Commands, custody and execution honesty

Actual reviewer operations were read-only Git/status/metadata and text/JSON/hash reads: git status --short; git show <frozen>:<path>; git diff --stat/--name-only/--numstat/--unified <base> <SOURCE> -- <named paths>; git ls-tree -r --name-only <SOURCE> -- <named roots>; git rev-parse <SOURCE>:<inventory path>; git show --format=fuller --no-patch on SOURCE/request commits; rg --files for the named original session; rg -n for common-brief boundaries; PowerShell UTF8 raw Git stdout capture plus SHA256, frozen source-line reads and declaration anchor/group arithmetic; read-only own turn_context identity, original human request and coordinator contracts/failure observation. No production script/function or test discovery was invoked.

One read-only inline PowerShell metadata command had an extra closing parenthesis and did not run its body; it was corrected and re-run successfully. Two guessed Git paths (LinkPlan under Buk.Compiler and NativeLinkStore.fs) did not exist; actual LinkPlan/receipt owners were then located/read. Reading an active coordinator log with File.ReadLines hit a sharing denial; a read-only FileShare.ReadWrite stream retrieved only the requested initial human messages/attachment path. These are reviewer read-command failures, not formatter, compiler, native, test or harness findings.

The independently read root failure observation names L11-PREP-001, attempted request retention b2fc35e8/ad061cdb, actual formatter exit 1 and formatter-result SHA256 96069112e09f7891b3da18bd27b58b0e8ad379379a47fa286649b454482f6109; it reports zero scoped owned heavy processes at its snapshot and buildTestCheckNativeExecuted=false. This is attributed supplied execution evidence, not a reviewer-owned command/run. Moving partial-format source and any later writer repairs are outside this frozen original; the same reviewer must recheck their exact functional delta afterward.

No formatter, F#/compiler, ordinary build, test, check, harness self-test, dynamic discovery, native executable, benchmark/timing, grant, validation/S3, merge, push, ref/index mutation or source write ran in this review. The only write authorized for this reviewer is this new original report, once, UTF8 without BOM and exactly one final LF.

An initial attempt to pass this report as one shell-command argument was rejected by Windows process creation with error 206 (command/argument length); its body never ran and no report file was created. The permitted original was then written once through Node filesystem exclusive creation, with no shell interpolation or source mutation.

The five earlier originals were re-hashed and remain byte-identical: storage 15,344 bytes / 0d0ded960fb3a541f6387cbebc9df35a8d7ee64dc898d77a7a31af3a39964a37; delivery addendum 3,887 / ad0a1927bebdf260c97a91c9115c3b441307d6f0121c04e1448c9e415e0ab288; MSR5/upload provenance 16,060 / 7204e6cf28cfe0c9384814d74b4f7e1f86217b4e36342841c78237ae4c8fe6aa; fd53 custody 10,749 / 44d7f9be382e5c23cad7e05e0ae48ba26e96cbe5cf056f21fdbb4f88c9093b39; gzip 17,445 / bb30f523cda47c26444086903129ceea03ba329123b4f11c1b0db00e94b60397. Their prior storage results were not re-scanned or requalified, and no original was rewritten.
