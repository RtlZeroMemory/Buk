# SOLVER preliminary source and evidence consultation — original

Recorded 2026-10-13 21:35 UTC by `/root/solver_source_review`, a separate read-only reviewer dispatched with gpt-6.1-sol / xhigh. The coordinator owns actual rollout-setting verification. Ponytail full applies.

This is an early source/evidence consultation, not a final Tier-C review round, a member READY determination, a personal census-row/benchmark check, or S3 clearance. No compiler, F#, test, formatter, benchmark, check, grants or validation execution was performed. No member or integration source was edited. The former SOLVER writer remains retired.

## Frozen scope and authority

- Member commit `a269bfef0f9746bfd4e259628bbfe70f8805d3e8`, actual tree `0e5fbf48f151f52f5ed3b90a7523b93c6b44aee4`, in `C:/Users/k3nig/.codex/worktrees/ae84/Buk-worktrees/borrow-baseline-solver-evidence-001`. Its tracked worktree was clean before and after inspection.
- Base commit `f542889c50698bcf42873b74bb2dd5ba39918eeb`, actual tree `c01502c169d941a9742deec307f39015dfa36c8f`.
- Exact no-ff merge `c7492db382988fee81b27b00af3b7eeb887b428e`, actual tree `7240efa3eee5fef8edd7a359760c0b86c7afcb3d`, parents `4ed844647356000f0019ff97749812846bc46d55` and the exact member above. The four implementation/test blobs below and the three source-standard blobs are identical at member and merge; no inference from moving INT HEAD was used.
- INT I1 source commit `622f2baf76a01e35a99941799eaae9833978e7de`, actual tree `96b6b46b0eb1575344a7a069f234a7d2db87d713`; public retention inspected at `ec9b107e06ccebdf6ea8a75fe80f266b05bb4109`, actual tree `ac4a999ebf85daed4d00c5f25ca0175e0f8a09cf`.

| Source | Exact member/merge Git blob | Authored-file SHA-256 at frozen member |
| --- | --- | --- |
| `src/Buk.Mir/BorrowSolve.fs` | `8e87e8698628b302b960566a93d12b6a1ee05753` | `7b522b00b29600b45137341701ddb13d77483e0f8a12958c1d37f477b9b54821` |
| `tests/Buk.Tests/DenseParityTests.fs` | `d99fbcb5f4a80af868cd1985f8728ea2fab3458d` | `530dd2df7637fb567405a1964dad36942944c81265420cb020d662ea4518a51f` |
| `tests/Buk.Tests/BorrowBaselineProductionTests.fs` | `f8191b6fd8b02b3b038e7d240bf7e9706d1a1e7b` | `468fdb02db21b12172ffa21cc22189894e267197c454bb4ce9ea5bf060fb0c76` |
| `tests/Buk.Tests/BorrowRelationTests.fs` | `ef20c7f2bd52ea3c1426c6a78acf5afab0fe28fa` | execution source pin `30b188c4f62fe316e68e4d0cbc138f38b6c138c18491368b04c561d41a2fc44e` |

Git-object identity and authored-file SHA are distinct; ordinary source checkout line endings need not have the no-filter Git blob identity of normalized source. The raw evidence verification below compares actual retained bytes with actual committed no-filter blobs.

Canonical sources read: CONTEXT/AGENTS; BORROW-BASELINE-001 and SOLVER member specifications; final borrow plan and retained probes; compiler/borrow-solver.md, compiler/mir.md and the relevant borrowing/constitution contracts; language/Std capability ledgers and compiler architecture; the source standards, greenfield rules, agent workflow, testing strategy, review-language/tier policies and orchestration. BR14 expressly authorizes the one production input extraction. The post-PERF prerequisite and zero-verdict-change restriction remain in force.

## Findings

### SSR1 — P2: new baseline hashes omit the last 18 live-loan tuples

Location: `tests/Buk.Tests/DenseParityTests.fs:179–192`, consumed by the new baseline `relationHash` and `sensitivityHash`, together with the complete-solution claims in the every-field matrix and golden provenance.

Expected: the new T1.5 golden and its sensitivity hash cover the complete solution. A change confined to a later loan-state, witness or error row must be observable in the golden even when the prefix remains unchanged.

Actual: `inputHash` hashes nested `sprintf "%A"` formatting of the whole loan-state record and whole witness/error lists. Each actual new seed has 118 `LiveLoans` pairs: 23 ordinary loans are live at all five points (115), loan2's p1 kill separates its p4 use from its issue and contributes zero live points, and reservation loan3 contributes p0/p1/p2 (3). `Relations.solve` orders the pairs by numeric LoanId then PointId. The first 100 pairs end at loan28/p1, so loan28/p2–p4 and all five pairs of loans29/30/31 are omitted.

This is a source-derived bounded omission, not an executed F# reproduction. The retained test dependency is FSharp.Core 10.1.301. Its nuspec names repository commit `96856fd726ffd058fb3dfef0851dbafc7ef3b011`; the matching [structured-format source](https://github.com/dotnet/dotnet/blob/96856fd726ffd058fb3dfef0851dbafc7ef3b011/src/fsharp/src/Compiler/Utilities/sformat.fs) defaults PrintLength to 100 and caps F# list formatting at that length. The matching [printf owner](https://github.com/dotnet/dotnet/blob/96856fd726ffd058fb3dfef0851dbafc7ef3b011/src/fsharp/src/FSharp.Core/printf.fs) uses those default options for plain `%A`. Therefore two solution records with the same first 100 live-loan pairs and different later pairs, but the same other fields, yield the same formatted preimage. This is a formatter collision argument, not a claim of a cryptographic SHA collision or of a newly executed solver mutation.

The independent structural comparison and named assertions still establish the reported 1,900 live-field semantic deltas. They compare actual full loan states/witnesses/errors and do not accept telemetry-only movement. This finding narrows the claimed completeness of the new golden; it does not invalidate those assertions or invent a compiler verdict change. The older t3-7/t4-4 contracts retain their historical formatter and exact bytes.

Repair owner: the existing new-baseline encoder in DenseParityTests on INT. Serialize each solution field and every row with counts and untruncated atomic values, or otherwise provide a complete bounded encoding, while preserving historical hash behavior and fixtures. Record the new baseline-golden delta, algorithm/source/tree/image provenance and ordinary replay; keep the old execution packets and old golden provenance as history. No new production solver/observer, no verifier relaxation and no re-labeling the original hash as complete.

Required regression: baseline encoding must notice a change after row100 with unchanged prefix and telemetry; cover 99/100/101 and the actual 118-row state, the witness/error collections and every solution field. Retain all 19 semantic sensitivities and historical-golden checks. The serialization boundary must fail rather than silently truncate required values.

### SSR2 — P2: overlap-control assertion accepts unrelated CodegenReady errors

Location: `tests/Buk.Tests/BorrowBaselineProductionTests.fs:345–346`.

Expected: the permanent negative control establishes rejection by the relevant borrow owner, with the actual independent-admission and session-diagnostic surfaces kept distinct. Testing strategy's negative-injection rule requires the intended phase/diagnostic rather than any nonzero/error outcome.

Actual: the control only asserts `Result.isError ready`. Replacing the borrow rejection with an unrelated `CompilerInvariantFailure MIR051` would satisfy this assertion. The method checks determinism and writes facts, but does not assert the overlap's raw `ConflictingAccess`/`ConflictingLoans`, the independent Paranoid admission's MIR061, or the actual session's UserDiagnostics SEM202/borrow family. A source parser failure before MirGeneric would fail earlier, but a later unrelated compiler invariant would pass this particular negative assertion.

The retained current execution is more precise than this weak assertion: Run's input has 16 raw errors including the intended overlap, the independent admission returns `MIR061 conflicting imported boundary relation`, and actual CodegenReady returns eight SEM202 diagnostics at stage `borrow`. No claim is made that the current execution passed at the wrong phase.

Repair owner: this existing production experiment method on INT. Assert the relevant raw conflicts and both actual result surfaces for the intended Run function using canonical function identity. Keep source spans/witnesses relevant to the overlap. A wrong-ID/wrong-stage/compiler-invariant neighbor must not satisfy the negative control. No source or compiler-verdict workaround is needed.

### SSR3 — P2: consumer observations conflate admission MIR061 with session SEM202

Location: the two `solver-evidence/production/c05-overlap-control` observations in `roadmap/assessments/borrow-baseline-solver-evidence-001/consumer-records.json`, and its `experiments.md` overlap-control row.

Expected: records name the actual route/stage/result they summarize, as required by probe-contract.md and the census observation contract. Independent verification strings and user diagnostics must remain separate.

Actual: both observations set `stage: CodegenReady` and `diagnosticIds: [MIR061]`; the classification argument and experiment table attribute MIR061 to the actual session. Their own pinned phase excerpt at `4432c81e`/tree `16b2fc66` instead retains independent `admission=Error MIR061`, followed by actual `CodegenReady=Error (UserDiagnostics … SEM202 … Stage=borrow)`. This is a concrete metadata mismatch against authentic retained bytes, not a hypothetical later regression. The separate callable-local MIR051 observation is correctly distinct and must remain so.

Repair owners: INT's designated evidence/CENSUS consumers, with the SOLVER method repair above. Retain the original packet, original observations and exact execution tuples; add an explicit provenance-preserving correction/reconciliation separating Paranoid-admission MIR061 from session SEM202. Propagate that corrected interpretation to the combined ledger and current presentation through their existing owners. Do not fabricate execution, overwrite raw bytes, drop an open row or repin the old execution to a later tree. A consumer regression should reject the conflated stage/ID record when the authentic two surfaces differ.

## Individual lenses and reviewed mechanisms

`spec-alignment`: T1.5 and T1.8 require evidence, not a solver fix. The production diff mechanically relocates the same 27-field input construction to internal BorrowSolve.relationInput. solveAccesses still generates accesses once, uses the same recovery prerequisite and conditional solve boundary, then uses the existing solveBoundaryLoans, recovery problem and witness routing. The reserved-loan filtering, Seq.distinct ordering, structuredSharedLoanUses, same-authority/carrier facts, policy and planned synthetic points are preserved. Relations.fs and production admission owners are unchanged. C04's exact exception and C05's raw acceptance remain intentionally pinned for Sprint2. No unapproved primitive, public contract, Std change or verdict relaxation was found.

`strategic-maintainability`: the input stays at its sole BorrowSolve owner, rather than a test-owned recreated RelationInput algorithm. The observer calls existing materialization, retirement, boundary collection, forwarding, export verification and access owners, with real package/session Std.Kernel authentication. It reconstructs inputs for inspection and may force a raw solve; the emitted scheduling flag and independent Paranoid admission/session results are separate. No forced solve certifies production admission. Production headers remain accurate and the added owner is a small internal function, with no new dependencies or stale alternate production owner. The two distinct seed contracts are test history, not parallel production algorithms.

`test-adequacy`: all 100 new seeds are deterministic identity shifts of a five-point witness family; they are not 100 independent CFG shapes. All 19 live fields have clear-one-collection or explicit scalar-policy perturbations, named semantic outcomes and full structural comparisons; all nine AccessKind and twelve LoanKind cases are present. SyntheticPoints uniquely checks witness movement with equal errors and loan states. All eight FN4-dead fields remain asserted empty. Existing historical random parity remains separate and unchanged. Raw C04 distinguishes duplicate Loans/reservation, empty-access and distinct-ID controls; C05 distinguishes unrelated authority and live-self, including same-point kill; C06/C07 distinguish coincident and later-use boundaries; C09 pins 32,768 points, 64 singleton states, exact work and a 65th-loan BND001 refusal without a timing gate. SSR1–SSR3 are the remaining evidence/negative-assertion gaps identified in this surface.

The source observer's scheduling flag is a reconstructed solve-condition indicator, not an authenticated general pipeline trace. In particular, production deriveBoundaryLoans also applies BorrowTokenReach.firstSharedWrite before solveAccesses; RecoveryProblem.setRule can populate Problem. The observer does not duplicate that stage. This review does not establish an incorrect flag on any of the eight retained fixtures, nor infer an accepted-program proof from the indicator. Any future extension or post-PERF claim must respect the actual upstream prerequisites and independent admission. This is a stated limit, not an invented executed failure or a fourth confirmed finding.

Source-free, intrinsic/generic and structured-child runtime coverage is explicitly incomplete for C05/C20; no all-producer unproducible argument is supported. The fixtures use ordinary visible Change/Take/await and real semantic cleanup. Their erased Waiter boundary is a deliberate phase-production experiment, and the callable local is explicitly a distinct sibling of unsupported direct-field syntax. It does not claim runtime cancellation reach. Std numeric/public-API modernization is not exercised: no Std or generated production Buk is changed. No avoidable unsafe bypass or new ownership/cleanup ceremony was found in these fixtures.

## Retained evidence checks and limits

Read-only metadata verification recomputed SHA-256 and exact committed no-filter Git blob identity for 25 public member references comprising 17 unique files, including both anchor packets, their retained artifacts and all eight phase excerpts: zero mismatches. Each excerpt's retained byte count also matched its manifest. The original full-output and excerpt hashes are different and explicitly named; a member excerpt is not represented as the full original output.

- Member ordinary focus at `c019911a14750484416b92df562d95cf7e0e9693`/tree `4af6fda2ba279050f2bd61710d1dd2b9e71a6562`: authentic TRX has 146 total/executed/passed, zero failed/notExecuted. TRX SHA `c2ddd046de7a5f1b651193e70293f1fa47aedbc150c1099b670193da233bddfa`. The source/input/29 captured assembly-image records before and after are semantically identical. No execution was repinned to the later retained member head.
- Changed complete recorder replay at `4432c81ef5384dcbf377bd33061b83c3a4ee4aff`/tree `16b2fc66bd2ba308d4608427e13ba4513494f657`: authentic TRX has 8/8/0/0; SHA `3f96c6f4da72dfd1096905f109e67d0011b6e67143b92cd307176df5802e9351`. Before/after image/input records match. It uses a different test assembly than the 146-row member focus and qualifies the complete atomic recorder, not the earlier truncated context.
- Member check's authentic architecture TRX has 33/33/0/0; SHA `10a18cf6480c3fdb177899fde0da0be7d3a6cc9bfc962e670560321738ea4705`. This is retained member evidence, not a check run performed by this reviewer.
- Member compiler composite `969ac64e2581a7804f9c3c0a852928e2ebce60247907c72825d9a705b597e388` and driver `ce2c9efe4f401946cf152f78042470831a205c310dc21d71154219e21fdc10d1` are shared by those two member tuples; test assemblies are respectively `9a4b8242e303a8fe7fe04a25c517b02eabae77c0f2397dbb153b3c3e5e21a1a8` and `d9422efc8dfd486762833d375563f9482d46f0c48dff21a4b18d41289b2dd66f`.
- INT I1's 14 declared raw artifacts all matched SHA/byte count and exact no-filter blobs at ec9b107e. Its authentic TRX has 146/146/0/0 including eight experiment rows and the actual INT Buk.Tests.dll assembly route. TRX SHA `d04158224d76f0309dfa997eb4f645e219dd713c84b3766f737065f11bf3ea04`. Both identity captures share SHA `6e178212985364e83fb7ab3b5cce32b4b92a90fab8fccd0bbbb1d66b9e4e345d`, 128 images, 22 inputs and absent capture flags. Its loaded IL compiler composite `25d6ea2169b6fd94f780592a237c752202411848e773bed0bb99b91740609b15` and test assembly `660620dd32d8fbf8d7e43658626de7535145e09c3e4d8d0ab2a41f00c3cdd1f0` differ from member execution. No equality with a selected CLI/R2R image was assumed.

Historical goldens remain exact base/member blobs: t3-7 SHA `d3dcb707e0c8de56d1e42a55a24238d0b5377fe46e0962bd4419dadd67386c51`, blob `655f0e9034741fd5811777b501f3cebfdecce6a9`; t4-4 SHA `841b5586f1ad8dcfda2ec2be9f3e06710722c1ec93394fc3b04ece1d88bff831`, blob `b4b5ad551402b9eecaf5988280d5056e628271b9`. The dedicated new golden SHA `2cc6aa1e5e29e526e4e59c16cbca9591de6604c916410bc1acb9c2da661f5fd3` has 100 rows but, under SSR1, its current hashes cover truncated formatted state. The initial capture's unavailable image tuple remains non-qualifying history.

C05 kill-at-write's retained Run write p33 through Local5 has carrier loan2 live there; replacement kill/write p44 comes later. Divergent-kill's joined write p38 through Local6 has both carrier loans2/10 live, with replacement kill p43. These candidates do not establish the requested dead-authority production predicate and do not cover all emitters/forwarding/loop paths. C05 remains unresolved in production while the raw contract gap remains pinned.

C20 static-field retains the canonical Local2 `(Type137,Field23)` place cancellation action and Close's write-bearing summary/instructions; whole-local and deferred thunk retain their distinct cancellation constructions. Main returns 42 and supplies no live child/overlapping backing/cancellation execution. C20 remains unresolved. The named-local callable sibling independently retains SemanticGeneric admission Ok and later actual MIR051 for unresolved Selectable execution with callables=[136], separate from historical MIR061 and unsupported direct-field spellings.

Nothing in these passing collection assertions closes C33's contract-unsound acceptance or suspected fallible-Take Join(a). No native, Linux, source-free runtime, oracle detection, time ceiling, post-PERF baseline or final qualification claim is supplied by this consultation.

## Standards acknowledged

| Exact repository standard/policy | SHA-256 |
| --- | --- |
| development/fsharp-code-standards.md | `d1ae30f00eaa7c0d63a7a4f3ded8e582b62a0fdc3ab0fc5aade14b85a0fef03d` |
| development/buk-code-standards.md | `2f4cdfb579f6d8d721ee6e39f950d5ad37aa6e684b848a54d8ccbfbdd5b04a23` |
| development/buk-stdlib-code-standards.md | `af0fc14b4e73b30fa99e3a0ce3ec06529fd25376d64abbd892caeeb2921b309b` |
| development/review-language-policy.md | `6140b55c8c692cf5d712d269668fbf6361a14cfc45eb32c1a5ef232a75e85953` |
| development/slice-review-policy.md | `0f14b843ca600dc07e26b2d52b18fcc7fd5d7c5699dadfe98bdb12b361f78995` |
| development/agent-workflow.md | `81d3680e8917953fc5287a1c3bf63b6fbf705c701b1623ca4c927d9c4e81a900` |
| development/greenfield-rules.md | `6599f3026ee326e7936ac809f80a6725ea1fcbd11c583e972820eb623e25129d` |
| development/orchestration.md | `e74ad3d28eee8ce9f523c336efec0ec205ebdad0c6c94e6b324b8675cfa6e806` |

Commands performed: Git status/log/rev-parse/show/diff/ls-tree/hash-object against the frozen objects; bounded rg/Get-Content discovery and owner reads; PowerShell JSON/XML parsing, Get-FileHash and byte-count comparisons; read-only official FSharp.Core source lookup bound to the retained package's nuspec commit. No repository entry-point mutation or heavy operation occurred. Initial discovery included two nonexistent rg paths and an initial phase-manifest scan used `path` instead of `retainedPath`, producing null-path read errors; the corrected retainedPath verification completed with zero mismatches. Those failed reads do not supply clearance. The focus snapshot files differ in outer text bytes but their complete parsed fields are equal; this is not source/image drift.

Disposition: SSR1, SSR2 and SSR3 require bounded existing-owner repairs on INT and this same reviewer's delta recheck. All earlier evidence remains historical and authentic with the limitations above. Final post-PERF review, personal row/benchmark checks, combined affected pre-check and S3 remain unperformed and required.
