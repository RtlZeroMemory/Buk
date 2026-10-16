# Preliminary Oracle carrier-boundary source delta and logical-evidence reconciliation

Reviewer: /root/oracle_source_review, Codex gpt-6.1-sol / xhigh (inherited; actual configuration verified by coordinator).
Prepared candidate: 74c28de1259e0dfe8c772d5f3b2e00e3aaab3ae1.
Prepared actual tree: b8523921890cdf2806bc8530d5e61339473ca094.
Reviewed formatted candidate: 126e894becf658c4ab0c9d500a0e0c35e55af881.
Reviewed actual tree: 8af9efb67f2eff23346fce5fce533410fdf83a13.
Delta base: failed002 retention 9423ab94.
Checkout: C:/Users/k3nig/.codex/worktrees/ae84/Buk-worktrees/borrow-baseline-oracle-001.

Earlier original reports remain unchanged:
- oracle-source-34a03402-consultation-original.md, SHA256 1f421fbadbefc727745f4f691a959796c78367a0f0adcb1663313e736819dbce.
- oracle-source-dc67a337-delta-consultation-original.md, SHA256 8273fa86ef440bc93a8d831ade6e1f204468b0a3139152ed42cea8ef3b4cd02b.

This is a same-reviewer PRELIMINARY read-only consultation. All implementation/retained-metadata reads name exact Git objects; moving HEAD supplies no source authority. I ran no format, compiler, build, test, check, benchmark, grants or S3 and edited no tracked file. Metadata-only SHA and Git blob comparisons are not executions. The sole new write is this ignored report in root execution metadata. No final Tier C, review-round credit, current all-scenario pass, member READY, personal census/benchmark check, S3 or publication clearance is supplied.

## Dispositions

| Item | Exact disposition |
| --- | --- |
| OSR1/O12–O13, changed helper design | Consistent bounded fixture REPAIR hypothesis; no new production mechanism or guessed scalar loan. All three lexical source rows are changed and require real admission/execution on a buildable successor. |
| OSR1 at formatted126e | OPEN: coordinator reports ordinary build FS0041 at RuntimeOracleTests.fs:594, before focus/TRX/Buk/native/check. No current runtime observation exists. |
| OSR2/O25 | Earlier bounded test-adequacy finding is resolved on its authentic dc67 executed tuple by independently reconciled three passing test rows/five native observations. It is not a new126e pass, complete O25 gate-table qualification or final review clearance. |
| dc67/e113 failed continue attempts | Failed and immutable. Neither admitted a native continue program. No source/tuple/image repinning or synthetic6/6 result. |

The coordinator reported explicit L9f RELEASE after the126e ordinary-build failure. The planned sole host assertion repair is Assert.False(String.Equals(captureActivation, activation, StringComparison.Ordinal), message). That repair was not part of the reviewed126e candidate. It needs a separately identified source delta; fixtures, native ABI and expected42/221 outcomes are intended to remain unchanged. The FS0041 is an actual test-host build failure, not a Buk verdict change or proof about the continue fixture.

## Carrier owner-gate trace

I read continue-carrier-trace.md and independently followed its named canonical gates.

BodylessReading.read in src/Buk.Base/BoundaryRelations.fs:1600 consumes borrowedPaths of the result type. Empty scalar result paths satisfy the stated-path condition and yield ReadingAdds []; a pointer-valued argument does not itself create a result borrowing path for i32.

BorrowRecovery.canCarryView/canCarryLoan at :577/:585 classifies views or loan-holding types, plus allocation-backed owner types for the latter. undescribedBacking at :1591–1647 further requires an allocation-backed result type before deriving undescribed backing from arguments. BorrowIssue.storedBorrowValues at :860 follows calls through BorrowCalls.borrowsResult; the latter at :909 requires an actual result-root relation. In issueCompilerKnownLoans at BorrowIssue.fs:1736–1815, a raw pointer does not issue a carrier loan into a target that cannot carry it.

These gates do not support asserting that the ordinary scalar before:i32 acquired payload backing merely because the native function received a pointer. The trace correctly rejects that explanation as a source argument. I did not inspect a rejected MIR dump, and do not assign a hidden loan/local/edge ID or certify which temporary was selected in either rejection.

The named view and derived pointer remain materially different from the scalar. issueCompilerKnownLoans connects Shared Get to retained backing and records raw-pointer loans when their carriers are eligible. BorrowAccesses.useCarriers at :305 follows derived lifetime loans using actual overlap and carrier reach; loanUses at :485 follows reachable CFG uses; addScopeKills at :551 requires storage end for every still-reaching derived root. BorrowRecovery.carrierReaches at :930 delegates actual reaching definitions/entered/forwarded edges to the shared MirStoreRecovery mechanism.

MirLowering's materializeTemporary at :995 registers an ordinary temporary in its current scope. snapshotValue at :1522 can emit hidden Copy declarations/snapshots without declareInScope. declareCopyArgument at :703 records a distinct iteration lifetime. Those source mechanisms show why ending only the named payload view does not establish that every derived temporary was ended. They do not prove that a particular hidden mechanism caused the rejected continue case. The trace states this limit.

The retained admitted old fallthrough LLVM local_10/load_10 pointer chain is evidence only for that old admitted activation. It cannot be substituted for rejected continue MIR. Exact SEM329 source spans are observed; rejected MIR carrier identities remain unobserved.

The referenced existing ordinary Shared Look/Get precedent exists at tests/corpus/run/relations/shared-get-inferred-relation.buk (not check/). It admits a body-bearing helper taking Shared[Cell] by ordinary Look and deriving its Get view. This supplies an existing source pattern; it does not attest the new helper or continue execution.

## Changed Capture helper and witness

The new source is an ordinary body-bearing Capture(owner: Shared[Cell]):i32. It computes Get/view/AsSpan/AsPointer/Reinterpret inside its own activation and returns only the native scalar result. No Scratch block, storage destination, new allocation, Retain, Take transfer or cleanup obligation is introduced in this helper. Run keeps the actual Scratch lifetime, ordinary Shared.Release and the live/post-inner probes.

Consequently returning from Capture cannot legitimately retire Run's inner Scratch reservation. The after-inner observation remains in Run, and LlvmTerminators.MirReturn evaluates its native scalar read before function-terminal Scratch retirement. The original distinction required by OSR1 is maintained; the helper is not a substitute region owner or a weakened admission route.

The new lexicalBoundaryWitness obtains and records the actual helper activation/symbol containing oracle_lexical_capture. It requires the emitted scalar signature and rejects Scratch/region-end/reference-decrement evidence in that helper. Separately it locates the Run activation containing oracle_lexical_live, requires the actual helper call, and retains Run's live/after calls, end calls and context clear. This permits the capture computation to move while preserving both relevant lifetime observations in the enclosing activation.

A witness missing admission, a helper symbol/call, the expected emitted shape or the genuine runtime pair fails the test. The native capture/live/after ABI and volatile fixture body, exact stdout/exit/marker expectations are unchanged from dc67. Text offsets are still supplemental text, not CFG dominance or an executed temporal proof.

The source interpretation is a plausible fixture-lifetime hypothesis. It is not a confirmed compiler repair, accepted continue program or actual post-inner poison result. The first attempt dc67 exact6/5/1 and scoped-view attempt e113 exact1/0/1 remain failed on their actual tuples. Moving the Get computation into a separate ordinary activation changes all three lexical source inputs and their witness; exact3 with predicted six native observations is the affected selection. Actual result counts are authoritative.

I independently inspected74c→126e. Only RuntimeOracleTests.fs changed: Fantomas wraps captureHeader, liveCall and captureTextOffset expressions and inserts blank lines. It changes no fixture/native string contents, expectation, owner mechanism or control flow. The126e build then exposed the ambiguous Assert.NotEqual<string> scalar/sequence overload. Runtime acceptance remains unavailable until the host assertion binds and a separately identified successor executes.

The omission criterion remains proposed/unexecuted: deleting only MirStorageDead retirement while retaining function fallback must leave the post-inner read unpoisoned; premature retirement must break live=2a. No faulty-image seam or omission mutation was executed in this consultation.

## OSR2 authentic metadata reconciliation

I independently read frozen boundaries-001/index.json and textual full TRX result/counter lines. Its whole authentic focus is6 attempted,5 passed,1 failed,0 skipped; the sole failed row is continue. The three logical rows are actually Passed: the nonzero System-count fact and collision theory retainLeak True/False. Check was withheld for this failed overall attempt. Five relevant native observations retain their original source dc67a3374d429ed02a71482d58489ebe4f4d8be8 / tree980e19b1402502e8545722a082c471504d0e1b15.

| Native case | Mode | Exit | Exact stdout | Stderr |
| --- | --- | --- | --- | --- |
| O25-nonzero-count | none | 103 | count=01 followed by newline | empty |
| O25-nonzero-count | poison-quarantine-v1 | 103 | count=01 followed by newline | empty |
| O25-leak-collision | none | 103 | count=01 followed by newline | empty |
| O25-leak-collision | poison-quarantine-v1 | 103 | count=01 followed by newline | empty |
| O25-balanced-collision | poison-quarantine-v1 | 125 | count=00 followed by newline | BUK_RUNTIME_ORACLE_VIOLATION_V1 followed by newline |

Each observation's identityBefore equals identityAfter, objects equal objectsAfter and executable hash equals its after hash. The embedded source/image identities agree with the original tuple. Compiler composite is d72dce623995e8567e85cd593eec6cd264e3bbeb3f84b736c1bf18bb59edd305, test assembly f5e472eae5535a47d7e84b598817d5da4e9f204977627a5fe7948a69329c03ab and executed driver0d85fac86053bddf016c8b05a27f18fe847083c723bd3571d7e6aec02073894a. The whole packet pre/post snapshots also compare equal.

All five actual launch vectors contain three main/Kernel/FFI objects in their actual argument order. Independently comparing each object's LinkedPath vector to its selected actual Arguments vector gives equality. All published/staged object hashes match. There are15 ordered logical object copies.

I verified75 logical-case authentic files selected from the immutable index. For every one, its working-byte SHA256 equals the declared original SHA and git hash-object --no-filters equals the exact frozen Git blob at74c28de1. Zero mismatches. This covers the selected O25 observations, generated inputs/native fixtures, count/ABI witnesses, link records and ordered object bytes in that index. The five observation hashes separately match their evidenceSha256 anchors. This is a read-only byte/provenance check, not native execution or a rebuild.

The count witnesses record actual Shared/Cell/array layout, System {ptr,i64} and provider/cleanup/count route. Their expectedCountAfterSharedRelease is1 for retained leak and0 for genuine balanced reclaim. Native source hashes separately record the per-mode retired write and ordinary sibling. Current code's logicalNative/logicalSource/countWitness and all three logical test bodies are unchanged; the source diff and retained compiler-free rendering proof support carrying the unchanged mechanism while preserving the original execution tuple.

The real count01/103/no-marker collision and count00/125/marker sibling establish the bounded test-adequacy repair that the allocation-free original fact lacked. They do not claim a complete current suite, current126e runtime evidence, a performance gate, Arena behavior or safety of any C33 row.

The original full TRX SHA named by the coordinator is451d8ea0ee64bc2cbb18a849c8b42dcd175b82b348f4ff95ec78de9a691b10e4. This report directly inspected its committed textual result/counter lines; I did not rehash the full TRX in the selected75 O25 file loop. No count is reconstructed from a guessed current image.

## Preserved failure boundaries

Frozen boundaries-002 TRX is1 attempted/0 passed/1 failed/0 skipped, matching e11353d42f743c624065a8cf403283e7be810aa1 / tree42cd5ae216d25be7e7e5d1c38547f25c5cf24a1e. Its rejected-input index names SEM329 file1:1088+9, no ordinary continue program, and no oracle sibling attempt. A retained C probe object is explicitly compiled-native-fixture-only, not a Buk program object, canonical program link or native guard reach.

The trace's payload618+26 and pointer-expression808+56 spans come from that rejection record and source trace. No rejected MIR dump exists in the material inspected. The earlier and later legitimate failures remain failures even when their native fixture bytes or current source helper are retained. A new metadata/image copy does not create an execution.

The126e FS0041 result is coordinator-supplied actual execution status at this original report's creation; its public retention is owned by the writer. No new focus/TRX/Buk/native/check was attempted. A future buildable assertion repair and its native results require a new bounded report/supplement, not modification of this original.

## Standards and review scope

I applied all three individual lenses: spec-alignment, strategic-maintainability and test-adequacy. The continuation uses the previously read CONTEXT/AGENTS, BORROW-BASELINE/Oracle slice, memory/borrowing/failure owners, strategic-repair, greenfield, orchestration and tier/language review policies. No production semantic admission or storage owner is changed. The ordinary source helper confines test observation, keeps actual Look/Get authority and cleanup with Run, and adds no source API alias, fabricated lending fact or special-case intrinsic.

Standards remain unchanged by dc67→74c and74c→126e Git diffs. Their previously independently read raw-blob SHA256s remain:

- development/fsharp-code-standards.md: d1ae30f00eaa7c0d63a7a4f3ded8e582b62a0fdc3ab0fc5aade14b85a0fef03d.
- development/buk-code-standards.md: 2f4cdfb579f6d8d721ee6e39f950d5ad37aa6e684b848a54d8ccbfbdd5b04a23.
- development/buk-stdlib-code-standards.md: af0fc14b4e73b30fa99e3a0ce3ec06529fd25376d64abbd892caeeb2921b309b.
- development/review-language-policy.md: 6140b55c8c692cf5d712d269668fbf6361a14cfc45eb32c1a5ef232a75e85953.

Both Buk standards were applied to fixture authority, ordinary source composition and resource policy. No Std implementation/API/numeric-policy change exercises a production Std skill workflow. F# scope uses existing helpers and explicit immutable evidence projections; the actual overload build failure remains open at126e rather than being treated as source clearance.

No further production defect was established. This helper construction does not adjudicate the programme's original source SEM329 false-rejection census or permit a compiler-verdict change. O18/R3 region/Arena applicability, INT activation adoption, actual PERF landing/owner reconciliation, measurement gates, final affected/pre-check, final independent reviews/personal checks, grants and authentic S3 remain distinct required work. C33 remains contract-unsound irrespective of detected or recorded runtime outcomes.

Metadata-only commands: exact Git rev-parse/diff/show/grep, textual TRX reads, JSON metadata selection/comparison, SHA256 file reads and no-filter Git blob comparison. No blocked child-process/XML-stream pattern was retried. One JavaScript quoting error occurred before a metadata command executed; the corrected ordinary metadata read supplied the results above.

Not checked: a126e native program or successor result, omission mutations, new compiler verdicts, benchmarks, final integration/post-PERF/S3. Risk: OSR1 is still open until all three changed lexical rows are actually admitted and observed; OSR2 remains tied to its original bounded dc67 evidence.

