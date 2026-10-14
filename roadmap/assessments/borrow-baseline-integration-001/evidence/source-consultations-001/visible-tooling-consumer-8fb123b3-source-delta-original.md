# Consumer source delta consultation — 8fb123b3

Prepared 14 October 2026 (Asia/Tbilisi), by the SAME visible reviewer chat 01a1376a-8801-7bc3-b635-e8b4abb880bd. Actual current turn-context model: gpt-6.1-sol; effort: xhigh; chat cwd: F:/Buk. All repository reads used the assigned integration repository through frozen Git objects, not that cwd or the moving writer checkout. This is a preliminary source delta consultation, with no final Tier-C, review-round, personal census-row/benchmark, native-execution or S3 credit.

**Disposition:** F1, F2 and F4 are repaired at their source owners. F3's native producer/protection and both witness consumers are repaired in source, but its updated test consumers still contain four confirmed failures below. No new production-mechanism defect was confirmed in the inspected delta. The current candidate cannot qualify its 95-row request until DG1–DG4 are corrected and the actual revised/formatted source is built and exercised under a separate authorized window.

This report is a new original. The prior 39,628-byte original 8d4392 report remains unchanged, both privately and in its public exact retained copy.

## Identity, authority and scope

| Role | Commit | Actual Git tree |
| --- | --- | --- |
| Prior clean preparation | de88c48d180c46d8a771693ed6a2e94e80780a6a | 52f91f50045bbf656b600033824f9b9350e84bb9 |
| Reviewed functional SOURCE | 8fb123b38cd98defbea31c937a36d58f76042247 | 468ba648850979a6f9e6b57d7826697ff1ada8b3 |
| Request-only retention | ee81cb5a1b6fd8400c4337eec2db16871992a432 | ddf6237ffb8c06d67d68d15af016f37a12a03789 |

Assigned repository: C:/Users/k3nig/.codex/worktrees/ae84/Buk-worktrees/borrow-baseline-integration-001.

I read BR40/BR41, the preserved original's findings/required owner traces, current consumer-repairs-002.md, consumer-repairs-002-retention.json, fixture-metadata amendment, prepared capture/execute/read-evidence wrappers and current 95 request/catalogues. The original human Sprint 1 endpoint and reviewer dispatch contract from the ongoing review remain applicable: provisional work does not clear PERF landing/re-anchoring or authorize main/Sprint 2; five final surfaces are required, each with its own personal evidence.

The functional delta relative to de88 is exactly six paths: NativeBuild.fs, LinkReceiptTests.fs, NativeSupport.fs, RuntimeOracleTests.fs, BorrowMatrixToolTests.fs and tools/borrow-matrix.ps1. I reviewed all six complete functional diffs and every new regression body. I also followed F1's actual retained one-byte repair 93bc66c4 repair through the current BorrowMatrixArtifact.fs, the unchanged Service/Program/CommandLine boundary, canonical native plan/SDK/runtime producers, ToolchainFileLease, shared ChildProcess, receipt reuse and the matrix/snapshot/census consumers. The 52-path overall delta includes retained source snapshots, source-edit preparation scripts/logs, wrappers, original review custody and authored claims; those are not 52 new production owners.

Ponytail full/review applies as in the original: confirmed defects, connected owning mechanisms, smallest complete repairs. No extra writer, subagent, simulated reviewer role or alternate compiler/verifier/runner was used.

## F1–F4 dispositions

| Original finding | Exact current source disposition | Qualification limit |
| --- | --- | --- |
| F1: unmatched source-free closure | REPAIRED IN SOURCE. BorrowMatrixArtifact.fs:194 has six terminal closes, the needed open scopes. Actual93bc66c43dbb3a4be4d72f039d4a4e7bd9b78b9f supplies the one-character repair; diff from original0cb shows only that functional closure change. | No formatter/build/artifact native result is claimed here. Current source-free positive Fact is authored, not executed. |
| F2: stale list argument to witness helper | REPAIRED IN SOURCE. RuntimeOracleTests.fs:412-419 keeps objects only for observe; obsolete recordRuntimeInstrumentation call is gone. observe at81-87 still owns the evidence-path-based before capture and its later post-check. | No F# compilation or selected normal/oracle/normal run was performed. |
| F3: omitted payload/system/SDK facts | PRODUCER/PROTECTION/WITNESS REPAIR PRESENT. NativeBuild.fs:469-496 projects the canonical system hashes, SDK occurrences and runtime source/deployed paths. Its protection includes those paths at273-279. NativeSupport.fs:173-181,214-229,249-255 and PS Get-NativeRunWitness consume/authenticate/recheck them. | Not source-complete test clearance: DG1–DG4 must be repaired; actual real-engine/receipt/source-free/deployment/negative execution remains absent. |
| F4: collision exception replaces typed result | REPAIRED IN SOURCE. NativeBuild.fs:241-300 validates/normalizes paths as typed failures, returns collision/IO failures through CompilerFailure and preserves an already failed action. The action's own exception is not blanket-caught; withLinkObserver restores its scope in finally. | Service/CLI collision, actual linker-failure and exception/scope regressions are authored but unexecuted. |

No historical observation, report, schema, receipt or native result is retroactively cleared by these source dispositions.

## Remaining confirmed findings

All four are source/control-flow proofs, not observed test failures. They require correction at the existing test owner before spending an execution window. They do not justify weakening the canonical runner, header grammar, cleanup or snapshot shape.

### DG1 — P2: update the remaining current-snapshot field count

**Primary location:** tests/Buk.Tests/RuntimeOracleTests.fs:969.

The selected Fact “native link observer restores nested failures and isolates concurrent siblings” still asserts that each serialized current observation has 14 properties. NativeLinkObservation now has17 public immutable getters at NativeBuild.fs:93-110. NativeSupport.portableLink now returns that owning record directly, and observer-scope.json serializes it for both observed and nested rows. Empty system/SDK/payload collections remain present fields; they do not reduce the property count.

RuntimeOracleTests.fs:328 was updated to17 in the other current-schema consumer, but969 was missed. The scope Fact therefore fails on its first retained observation even when the new producer/callback/isolation behavior is correct. It is an existing selected row in the95 request, so the request's original scope coverage cannot pass as written.

**Smallest repair:** change the current schema assertion at969 to17 and keep the exact-value, nested-row, object-hash, event/result and scope/isolation assertions. Include the current new nested shapes where the fixture actually supplies them; the existing new payload/SDK positive handles nonempty instances. Do not omit the new properties or rewrite any historical14-field JSON.

**Necessary verification:** actual selected scope Fact on the revised source, plus current17/4/6/2/3/6/8 serialization/roundtrip checks. A source-only property count is not executed JSON evidence.

### DG2 — P2: select the two real engines through the existing runner contract

**Primary location:** tests/Buk.Tests/BorrowMatrixToolTests.fs:1699-1700.

The new dual-engine payload/SDK Fact passes “-Engine” and either “in-process” or “command-line” to tools/borrow-matrix.ps1. That script is CmdletBinding and has no Engine parameter in its full parameter block (73-112). Resolve-Engine at722-732 and Invoke-MatrixRun at900-901 select the normal in-process engine when -Bukc is absent and the real CLI engine when -Bukc names the selected compiler.

Thus the first invocation is rejected by parameter binding before it can discover/build/run a case or write the witness. The Fact's Assert.True(code = 0) cannot succeed. This review did not invoke PowerShell binding or invent its actual diagnostic text.

**Smallest repair:** model the loop as name plus supported argument list, using no extra engine selector for the in-process leg and [“-Bukc”; Helpers.compilerPath()] for the CLI leg. The existing sibling test at1790-1791 already uses this exact canonical contract. Keep the current branch-specific plan.json/chunk-0.json reading. Do not add a redundant Engine flag or a third runner.

**Necessary verification:** both named legs must actually execute their one admitted case through the canonical engines, retain their own source/CLI/image/plan/request/native witness tuple and produce the expected snapshot outcome. One default-engine run cannot count twice.

### DG3 — P2: give the package a valid matrix verdict header

**Primary location:** tests/Buk.Tests/BorrowMatrixToolTests.fs:1695.

The same new fixture writes “// expect-verdict: accept” and a separate “// expect-exit: 42”. The canonical matrix grammar requires “accept N”; tools/borrow-matrix.ps1:169-173 rejects bare accept. expect-exit is deliberately a CorpusTests-owned key ignored by the matrix header parser at149-152 and190.

This package's entry is the header source (New-MatrixCase at272-279). The invalid verdict becomes header.problems. New-PlanEntries at811-816 writes a tool-error and leaves manifest null for in-process execution; the CLI case boundary at569 also returns tool-error before build. Fixing DG2 alone therefore still cannot yield the expected accepted42 row.

**Smallest repair:** write “// expect-verdict: accept 42” for this matrix fixture; retain any separate corpus directive only for a real corpus-specific need. Keep the canonical parser's rejection of malformed input. Do not accept bare accept or reinterpret expect-exit in the matrix owner to accommodate this fixture.

**Necessary verification:** each real snapshot has exactly one case with no header problem, genuine accepted runtime42 and canonical expected/class projection. The existing runner grammar/self-test continues to refuse malformed verdicts. No new classifier or parser is necessary.

### DG4 — P2: assert retained deployment evidence after successful-case cleanup

**Primary location:** tests/Buk.Tests/BorrowMatrixToolTests.fs:1719. Producer/cleanup trace: same file460,662-671; tools/borrow-matrix.ps1:572,942-962.

After snapshot returns, the new Fact reads payload.SourcePath and payload.DeployedPath with File.ReadAllText to compare payload bytes. The deployed file is under the case's out directory. Both real engines intentionally delete successful-case child directories after writing the outcome and retained before/after evidence. In-process buildCaseWith deletes those children at666-668; the CLI worker does likewise at962. Native pre/post JSON files remain in the case root, but out/payload.dat does not.

After DG2/DG3 are fixed and the case succeeds, this post-snapshot deployed-file read fails because the runner has already removed it. This is a distinct later failure: a correct real deployment/witness would still not let the Fact pass.

**Smallest repair:** check the retained native before/after evidence that the Fact already reads. Match source/deployed path entries and their captured hashes to payload.RecordedSha256/SourceSha256 in both boundaries, using the existing nativeFiles tuple shape in-process and files path/sha256 shape for CLI. Preserve the row's completion-versus-reuse timing; ordinary completed.DeployedSha256 may be null or describe prior bytes, so it is not the post-copy deployment proof. Assert the real accepted exit and the two actual witness boundaries as well.

Do not retain every successful case's output just for this test, move a second byte/hash algorithm into the runner, skip the assertion when the file is absent or claim deployment from path presence alone. The existing witnesses already validate deployed bytes against authenticated source immediately before run and recheck afterward, before cleanup.

**Necessary verification:** both legs pass while their successful output children have actually been cleaned up, and the retained evidence still proves the intended source/deployed identity. Keep direct receipt/native witness mutation tests, where outputs are intentionally alive, to prove changed source/destination bytes are refused.

## Owning-mechanism and sibling review

**One canonical immutable projection.** NativeBuild projects existing LinkPlan facts, not filesystem order or guessed argv inputs. Public shape is17 top fields,4object,6native-input,2order,3system-library,6SDK-occurrence and8payload. The portable helper is now the identity function on this public record rather than a second anonymous field-copy algorithm. SourceObjects' current-schema path checks the new nested property counts. Direct cold-link/reuse regression serializes/deserializes the actual row arrays and compares complete serialization; these are useful source assertions, still not executed. DG1 shows why every current consumer must be checked rather than treating one updated schema count as global coverage.

System libraries pair canonical paths and recorded hashes without sorting. SDK rows use List.mapi over the canonical resolved occurrences, retain InputId/SdkName/path/recorded/current identity and do not collapse repeated logical IDs. The fixture selects user32.lib separately from default system kernel32/shell32 and requests input/group/whole-archive occurrences. Its positive assertions require indexes0/1/2 and the same logical ID three times; source-free comparison keeps producer/consumer logical order and recorded identities.

**Payload timing and deployment.** Payload rows preserve canonical source, destination, loader, recorded source identity and derived absolute deployed path. A normal child linker “completed” event precedes copying; it may observe no deployed file or preexisting stale deployed bytes. The producer does not relabel that event as deployment success. Receipt reuse sees an already authenticated existing destination and is not a new launch. The F# and PS runtime consumers validate actual current source and deployed bytes against recorded source before running, require reuse's recorded deployed hash when applicable, and include both paths in before/after records. They do not demand that a pre-copy cold completion's optional deployed hash already match the final output.

The cold/reuse positive Fact at LinkReceiptTests.fs:451-499 uses two real ChildProcess executions, checks no launch on reuse, DTO roundtrip, before/after witness and source/destination refusal mutations. Existing payload-relink/recopy Fact at422-447 is now selected and retains its old behavior; its fixture setup was lifted unchanged into createPayload at58-83.

**Opaque domains and actual order.** Existing argument-derived object order and native order remain. Buk poison anchors apply only to emitted nonempty Buk objects. Native ObjectFile inputs are identified as opaque FFI; payload, system and SDK files get byte-identity checks, not Buk anchor obligations. No new environment reader, allocator, codec, intrinsic, parser, verdict or primitive was introduced.

**Scope/default/error behavior.** Same output-root claim, AsyncLocal restoration and callback failure containment remain. recordObservation at520-522 retains the lazy snapshot; no observer means the expanded file/payload hashing thunk is not evaluated, and ordinary callers do not invoke evidence IO. No measured “zero overhead” is claimed.

withLinkEvidence validates absolute output/evidence paths as typed infrastructure errors before invoking the action; normalization failures are typed. The observed protected set now includes published/staged executable/object/linker/native paths plus system/SDK paths and both payload endpoints. Collision is a typed result, not invalidArg. Missing/incomplete snapshots on an already failed action cannot cause an evidence write; a successful action with observer failures reports that typed observer failure instead of writing incomplete evidence. When a complete snapshot exists after an action failure, attempted evidence IO/collision failures cannot replace the original Error. An action exception propagates unchanged, and the scope's finally still runs. Program's existing JSON renderer/request-relative resolver remains the only CLI implementation.

Coverage is now authored for six Service collision domains, relative Service rejection before action, success plus unwritable evidence, synthetic early/post-observation cancellation precedence, an action exception sentinel/outer scope restoration, and actual linker failure. The latter copies this real producer's emitted object into an admitted opaque native input to induce duplicate strong symbols through the canonical linker; the expected LNK006 is not fabricated by a fake runner or verifier relaxation. Its two failing action paths must preserve the original link failure and protected executable bytes. These are genuine production-path *test intentions*, not yet genuine observed failures.

Four CLI Theory rows build through the selected actual bukc helper, capture stderr/stdout, check executable/object/directory typed JSON failures, protected bytes and relative-path success/reuse. The existing command table and path resolver are unchanged; tests do not invent a second in-process CLI renderer. No actual CLI output or denial was obtained here.

**Source-free path.** F1's chain retains native/runtime bytes at BorrowMatrixArtifact.fs:112-120, copies package/object facts, then removes producer lib/app/out at157 and marks source unavailable before consumer import. It consumes the original canonical native/order/runtime plan rather than sorted outputs as native order. Service.createLinkPlanManyWithNative/verifyLinkPlan then Service.linkVerifiedFor stays the single route.

The new source-free Fact at BorrowMatrixToolTests.fs:1729-1761 introduces a private library, imports its Read from the consumer, requires producer directories gone, checks private retained native/runtime paths, producer/consumer recorded payload and SDK identities and an actual expected42 execution with shared before/after witness. It reuses the held ToolchainFileLease and canonical re-verification at NativeBuild.fs:547-556 plus ChildProcess.run; no stale verified token or alternate launch owner is introduced. Its actual BKI/object/private-copy bytes and source removal must still be proven under execution. This review does not infer cleanup from the Directory.Exists source assertions.

**Matrix/classifier/census siblings.** Both runtime witness implementations now authenticate payload/system/SDK bytes; exact marker/stderr/timeout/outcome handling, canonical snapshot serializer/rejudge and live census projection admission are unchanged in this delta. The original marker125 versus ordinary125 controls, deletion/pass/closure refusals, wrong-code/ICE mark prohibition and complete25 collection/replay distinction remain selected. No passing outer collection or synthetic metadata mutation closes an accepted-unsound row. C33 stays contract-unsound; Join(a) remains suspected; unresolved C05/C20/global/platform claims stay open.

**Controls versus structural negatives.** The isolated SDK mutation Fact at LinkReceiptTests.fs:587-610 starts from a genuine captured selected SDK file, copies its exact bytes privately and redirects only the structural negative DTO's SDK paths. It does not mutate installed SDKs and never runs that edited witness as a native/link result. It calls the same before/post consumer and requires the isolated byte change to fail. The selected existing BackendTests Fact at937-1017 is also structural: one-byte fake linker/object/library files exercise the canonical plan verifier and recorded occurrence/hash admission, without a compiler/native launch. These cannot add native program counts. Positive user32/collision/real-engine paths must supply the actual platform/link evidence separately.

## New regression coverage and test adequacy

| Owner / selected source surface | Rows | Evidence intent and limit |
| --- | ---: | --- |
| LinkReceiptTests: cold/reuse payload+SDK observation | 1 new | Real captured link/reuse, DTO roundtrips, two actual program runs, authentic deployment and both source/destination before/post mutation refusal. Source only. |
| LinkReceiptTests: protected Service domains | 6 new | Executable/object/payload source/payload destination/system/SDK collision typed refusals with original bytes intact. No program run count. |
| LinkReceiptTests: error/exception/scope | 1 new | Early error, observed error plus IO/collision, success plus unwritable path, actual action exception and restored outer scope, real duplicate-object linker failure. Source only. |
| LinkReceiptTests: isolated SDK negative | 1 new | Shared witness consumer on exact private copy; no installed SDK write or native result. |
| LinkReceiptTests: actual CLI paths | 4 new | Executable/object/directory JSON failures and relative-path success/reuse. Source only. |
| BorrowMatrixToolTests: both real engine deployment witnesses | 1 new | Intended two actual42 cases. Blocked by DG2/DG3/DG4. |
| BorrowMatrixToolTests: private source-free bytes | 1 new | Producer deletion, retained native/runtime identities, canonical consumer and one actual42 run. Source only. |
| Existing payload-relink/recopy Fact | 1 existing | Five already authored native executions when actually run; no old pass reused as this candidate's result. |
| Existing Backend resolved SDK occurrence/hash Fact | 1 existing | Canonical structural verifier admission; no native execution. |
| Total supporting | 17 | 15 new +2 existing; no executed rows. |

The regression matrix is materially closer to the required behavioral/negative boundaries than the earlier78 declaration. It covers the formerly missing deployment/SDK/error owners rather than merely mirror field assignments. It is still not test-adequate clearance: DG1–DG4 prevent selected positives/scope checks, F# compilation remains unexecuted, and every asserted invocation/outcome/cleanup must be authenticated from the future actual run. No new tests are needed to “prove” the known wrong flag/header/count; correct those fixture/consumer contracts and use the existing registered selections.

## Current request, catalogue and wrapper review

All artifacts below were read from exact frozen objects; no script was executed.

| Artifact | Raw bytes | SHA256 |
| --- | ---: | --- |
| consumer-repairs-001-request.json at ee81 | 60,877 | 4aad8a89fd6dc48882a9be1278904a7ca7bf3831b4d398c6be95aced24084bb9 |
| consumer-repairs-002-source-inventory.json at ee81 | 102,065 | 656125d027e4f5829321a72e1a507db7458d3513ad88b8ae051bb9471eee0a03 |
| consumer-repairs-002-input-inventory.json at ee81 | 2,501,917 | adca69d1c97cb79f80115b8e83f6bb026c671ee164c99255ba46257d6831fa74 |

The current 95 population is the earlier78 plus17 supporting rows above. Independent group sum is 95; all 15 declaration-file SHA256/Git blobs match SOURCE, and 48 selected definition line/name anchors match current source. The two Theory matrices contribute six and four rows respectively. The added Backend selection matches its one existing Fact. The new/remaining filter terms include each supporting method without widening the old C05/CLI/Corpus display-name constraints.

The current Corpus group now labels SOURCE and its actual CorpusTests.fs hash 958e76adccc57ca4678409066f16b62107e93c2945d97d2c96a97bcd99525cda. c00 remains explicitly lineageOriginalConsumerCommit. Its three exact MemberData subsets retain five concrete file pins (two standalone sources and the source-free package's manifest/lib/main). Relevant fixture bytes/Git blobs match; canonical dynamic discovery must still prove one row each.

I verified the8,799 catalogue's unique path/blob/size metadata against the source tree: 8,761 files under its declared compiler/lib/tools/development/status/language/test scopes plus 38 explicit canonical-owner inputs (AGENTS/CONTEXT, compiler borrow owner, plan/spec/census/historical assessment inputs). All metadata matched, with no missing or duplicate entries in that comparison. I checked actual byte SHA256 for the six functional paths, artifact/Corpus helpers and the five direct Corpus fixture files; all match the catalogue. I did not replay SHA256 reads for all 8,799 files or infer loaded images/generator output/native inputs from a sorted catalogue.

The catalogue explicitly distinguishes tracked factory source from future generated manifest/native/payload/BKI/object bytes. Generated outputs and actual selected SDKs must be captured by their owning build/link/runner intervals; a Git inventory cannot supply those facts. In particular, a planned input list is not actual loaded-assembly evidence.

Prepared current wrappers are under roadmap/assessments/borrow-baseline-integration-001/evidence/br40-consumer-repairs-002/:

| Wrapper | Frozen SHA256 | Static review |
| --- | --- | --- |
| capture-identity.ps1 | 9d686441b1fefe1e676d0cd85cf74ce08c84d05a270b164f14d17e52056bee6c | Complete body read. Checks clean actual HEAD/tree against the execution pin, rejects capture/control/processor flags, inventories current tracked/census inputs, physical Release outputs and selected CLI pointer, records PowerShell/parser/script/request data. Pre-build missing/stale outputs are labeled honestly; after successful build it requires named current outputs. |
| execute-l11.ps1 | 317b19f5e92b391aacde45fe02e6ed439ef54b773e4f8f8293ce8b60bf3fd6ee | Complete body read. Requires matching explicit ROOT execution GO and exact request hash; fixes95 rows/five surfaces/Production policy; fresh output directory and exact used-script copies; runs only named buk.ps1 build/exact-filter test/check, captures pre/post and full logs, records original exit and CLI setup transition, stops on failure, retains partial/raw TRX evidence and reports cleanup/release. |
| read-run-evidence.ps1 | a6668e4b55471960ed68e3934a576d6d6c13df29fcbea2e92b8632d19a29d954 | Complete body read. Thin adapter to the existing tools/harness-state.ps1 Read-TestRunEvidence with actual TRX/filter/assembly; no local XML/count parser and no compiler load. |

Hashes match the request's three prepared wrapper records. These scripts are orchestration/capture around the existing harness, not a replacement compiler/native runner/classifier. The execute wrapper preserves CLI/R2R selection as an outer setup transition and points stable loaded/test/native identity claims back to the canonical interval owners. It refuses no TRX, failed/skipped results or actual count different from95 rather than widen selection or repredict it. Rejected count evidence remains raw retained material, not clearance.

No wrapper has been executed by this reviewer; wrapperExecuted/executed/qualifyingEvidence remain false and actualNativeExecutions remains0. Process polling/cleanup, rejected partial run admission, IO failure handling and actual file/CLI identity transitions are static implementation intentions until a real granted invocation proves them. Do not treat this source read as a successful cleanup window or benchmark.

The request's currentSourceFullyFormatted=false is explicit. ROOT's execution GO schema requires the true clean execution HEAD/tree and refreshed exact request hash after any separately authorized formatting/current-pin checkpoint. Current source/input/fixture/method pins must be refreshed through the existing canonical owner after the correction/formatter changes; preserve original b4/ec3/4aad requests and failed/prepared wrappers under their actual old identities. No old observation may be repinned to the new source.

The additional supporting native declaration is10 programs (2 cold/reuse +1 private source-free +2 dual-engine +5 existing payload runs), beyond the earlier17 minimum, with0 SDK-copy native executions. Fixed25 and earlier snapshot/artifact routes remain separate. These are planned lower bounds, not observed program counts. Platform-guard passes and both structural SDK Facts cannot fill a native count. A failing DG2/DG3 invocation executes no case; a DG4 failure after a real run would need authentic partial outcome retention and still does not qualify the outer Fact.

## Individual lenses and preserved owners

**Specification alignment.** F1/F2/F4 repairs follow BR40 at the assigned owners. F3 uses canonical system/SDK/runtime facts, preserves occurrence/order and pre-copy/reuse meanings, and rejects opaque-file identity changes without inappropriate anchors. Source-free capture remains before deletion and launch re-verifies under lease. Existing marker/census/solver/summary policies do not change. DG1–DG4 instead violate current schema/runner/header/cleanup contracts in the tests; all are repair obligations, not semantic choices.

**Smallest complete owning/greenfield repair.** Production additions remain one NativeBuild projection/protection, identity portable transport and the two existing witness consumers. No directory/argv input reconstruction, new planner/verifier/process runner/parser/classifier, environment reader or primitive is added. Lifted identical receipt fixture avoids duplication. Correct the four consumers/fixture expectations directly; preserve runner grammar, successful cleanup and canonical count/evidence owners. No compatibility path or broader known-failure acceptance is justified.

**Behavioral/negative/boundary adequacy.** All new supporting bodies and both existing supporting Facts were read, including synthetic-vs-real domains and actual exception/error/scope flow. Meaningful negatives are authored for payload endpoints, six protection domains, errors/IO/exception precedence, actual link failure, schema roundtrip, selected SDK bytes and producer removal. The report neither invents compilation nor promotes source assertions to executed outcomes. DG1–DG4 must be fixed before the registered intended evidence can become useful; after that, actual build/filter/check, complete physical/request/native tuples and genuine route counts remain necessary.

The source delta changes no language/Std semantics, capability/architecture ledger, DenseParity counted encoder/golden, SummaryProduction/MirQueryFamily/SSR/MSR producer or canonical census bytes relative to de88. Census remains SHA256 b08c806d04f2c7a1fec8c98a5a51519003a76a6d693797d812d96612d1d35698,549rows/279cases with its provisional source meaning. Existing project dependency order puts NativeSupport at26, LinkReceiptTests at133, RuntimeOracleTests at144, BorrowMatrixArtifact at175 and BorrowMatrixToolTests at176; the new fixture consumer therefore follows its owner. No new production file or primitive requires registration.

Current standards/ledgers were re-hashed and are unchanged from de88. They remain the canonical standards read and applied in this ongoing review; no original full-review replay is claimed.

| Canonical file | Current frozen SHA256 |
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
| roadmap/slices/BORROW-BASELINE-INTEGRATION-001.md | 7c599ea3baba3142e362c6f0d13aff3e2020af06e9ba82350b58d90ad473af69 |

Both Buk standards, F# maintainer/dependency/FS1182 rules, semantic ownership, explicit authority/backing/cleanup and greenfield constraints were considered. This is no Std/API-semantic redesign or public-decision ratification. The actual compiler must still enforce warnings during the later build.

## Current functional and relevant helper hashes

| Path | SOURCE SHA256 |
| --- | --- |
| src/Buk.Compiler/NativeBuild.fs | b24996a249f53b39dccfbb2908827533e365608a2bfadb0c8b083593ffaf67e7 |
| tests/Buk.Tests/LinkReceiptTests.fs | 40b5c7416e6e8ce90ad5faea760eaa2d89056040a8f67bead52537034010c7c0 |
| tests/Buk.Tests/NativeSupport.fs | 9d85b80f8aa44579f5b1783d172d119f40e7e0569c43602526715ed3aabc7d4a |
| tests/Buk.Tests/RuntimeOracleTests.fs | 1b008b6a130e2895881dfa92d6608bfcdcc11e367db4be350bd5e9e0dcff54e4 |
| tests/Buk.Tests/BorrowMatrixToolTests.fs | 35fe4098fbfcf6daceb60d209191ac83d1d3e01bbb301cbb170a7384c597fa2a |
| tools/borrow-matrix.ps1 | c636cfdc5de34f81b0ad51d19d78a4a1896eb83e63e0d5639f6233547e54d18d |
| tests/Buk.Tests/BorrowMatrixArtifact.fs | 47117bd760d092c54c8f9cd6aaf5e7a4d658bc83699d8225b06cf281c65585f4 |
| tests/Buk.Tests/CorpusTests.fs | 958e76adccc57ca4678409066f16b62107e93c2945d97d2c96a97bcd99525cda |
| tests/Buk.Tests/BackendTests.fs | 1c80424fd825878004cfddb203e7e5a03e1da7fddc53ec178b4fd13b540e97cd |

## Commands, original custody and limits

Actual reviewer commands were read-only Git object/metadata reads and source-line/text/JSON/SHA256 analysis: git show <SOURCE/base/retention>:<path>, git diff --stat/--name-only/--numstat/--unified on the named frozen commits/paths, git show --stat --oneline93bc66c4, git rev-parse for true trees and selected blobs, git ls-tree -r --name-only/-l for named scopes and38 additional canonical paths; rg -n for BR40/41; PowerShell raw redirected Git stdout/hash/JSON/line reads and group/anchor/catalogue metadata comparisons; original private report raw read/hash and exact public object read/hash; own turn_context model/effort metadata. No harness function, wrapper, source discovery, PowerShell lexical parser, F# parser/compiler, formatter or test was invoked.

One intermediate tree-scope comparison had8761 rows versus8,799 catalogue entries; the38 additional explicit canonical-owner paths were then inspected and all their blob/size metadata matched. This was a resolved scope explanation, not an input-missing defect or a full byte-hash qualification. Tool-output truncation was addressed with narrower source ranges before relying on the relevant findings.

Private and public original both remain 39,628 bytes / SHA256 8d4392c99e7795f5d4b10e3c219941c5dae25819967d240aeeadcdf424f16145. The public frozen path is roadmap/assessments/borrow-baseline-integration-001/evidence/source-consultations-001/visible-tooling-consumer-0cb5a27f-source-consultation-original.md, recorded raw Git blob 4248edb56e933b6fd2347d270a064515d1b91af1. Original storage/54-commit/2199-file transport, earlier passing selections and old reports were not rescanned or rewritten. New claim/source snapshots do not change old failed or open evidence.

No formatter, F#, build/test/check/harness/discovery/native/benchmark/grants/S3/remote, index/ref/source mutation, wrapper execution, loaded-image probe or process-cleanup window was run. The sole authorized write is this new original report, once, UTF8 without BOM, exactly one final LF. Moving-tree formatting and any later candidate are outside this frozen consultation.

Before any execution GO, the sole writer should correct DG1–DG4 as one coherent test-consumer delta, retain actual preparation/formatter outcomes and refresh current pins/request/wrappers on a clean true tuple. Resume this same reviewer only for that necessary functional/formatted delta. Failed or missing execution is not clearance and selection must not widen.

Five final surfaces remain: core borrow/summary/admission; core runtime/request/native/cache/sourcefree; core harness/census/measurements/publication; dedicated SOLVER current behavior; dedicated CONTRACT diagnostic/truth. This source report fulfills none of their personal row/benchmark or attestation obligations. Actual PERF landing/re-anchoring, authoritative measurements, final -Affected or the one authorized full pre-check, required platform/corpus/matrix/dogfood/numeric evidence, settled check, grants then stdlib-core validate/authentic receipt and ready PR remain pending. Latest PERF status is coordinator-provided, not a fresh remote observation. No main landing/publication or Sprint 2 is authorized by this consultation.
