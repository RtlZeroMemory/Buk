# Preliminary Oracle OSR1/OSR2 source delta consultation

Reviewer: /root/oracle_source_review, Codex gpt-6.1-sol / xhigh (inherited; actual session configuration is coordinator-verified).
Candidate: dc67a3374d429ed02a71482d58489ebe4f4d8be8.
Actual Git tree: 980e19b1402502e8545722a082c471504d0e1b15.
Delta comparison: 0f78f23a.
Checkout: C:/Users/k3nig/.codex/worktrees/ae84/Buk-worktrees/borrow-baseline-oracle-001.
Earlier original: C:/Users/k3nig/.codex/worktrees/ae84/Buk/.buk/orchestration/2026-10-13/borrow-baseline-001/execution/oracle-source-34a03402-consultation-original.md.
Earlier original SHA256: 1f421fbadbefc727745f4f691a959796c78367a0f0adcb1663313e736819dbce.

This same-reviewer consultation is read-only and preliminary. Reads name the frozen Git commit, never moving HEAD. The writer owns L9d execution; I ran no compiler, format, build, test, check, benchmark, grants or S3 and made no tracked edits. The sole new write is this ignored coordinator artifact. No execution clearance, final Tier C, review-round credit, personal census/benchmark check or publication authority is supplied.

## Outcome and finding dispositions

| Finding | Source disposition at this exact candidate | Executed closure |
| --- | --- | --- |
| OSR1 / O12–O13 | Source repair accepted: same-activation live/post-inner reads distinguish fallthrough, break and continue from the function-exit fallback. No unresolved source issue found in this delta. | Pending authentic L9d result, identities and retained native records. |
| OSR2 / O25 | Source repair accepted: real captured-System allocate/reclaim operations and actual count01/00 observations distinguish logical leak priority from an actual canary collision. No unresolved source issue found in this delta. | Pending authentic L9d result, identities and retained native records. |

Both remain REPAIR of existing test adequacy. No production implementation or compiler-verdict defect was established in the original review, and this delta adds no such repair. No new runtime primitive, alternate storage owner, counter mutation or faulty compiler image is introduced.

## OSR1 source recheck

New controls are in tests/Buk.Tests/RuntimeOracleTests.fs:1396 onward. The shared helpers begin at :511 (nativeByteReporter), :516 (sourceNativeResult), :540 (sharedCellLayout), and :565 (lexicalBoundaryWitness); these are local test observations over the existing sourceWithNative build/identity owner.

The source constructs an inner Scratch allocation inside an enclosing Run/outer Scratch activation. It creates Shared[Cell] through the existing admitted route, binds the Get view, borrows the sole fixed-array field through AsSpan/AsPointer/Reinterpret, and passes that live payload pointer to an explicitly audited native boundary fixture. The fixture saves the raw address; it deliberately does not claim a legal Buk escape or general pointer-retention API.

Ordinary Shared.Release runs before oracle_lexical_live. In Scratch the owning reclaim operation remains cursor-preserving/no-op, so that volatile payload read must still report 42. The three theory cases then leave the inner lexical scope by fallthrough, break or continue. oracle_lexical_after is evaluated while the same enclosing Run remains active and the outer Scratch reservation remains live.

The unchanged LlvmTerminators.MirReturn implementation evaluates emitValue first and only then calls endOracleFunctionScratch. Therefore the native after-read is evaluated before that fallback can poison the still-active slot. The new expected pairs are ordinary live=2a/ended=2a/exit42 and oracle live=2a/ended=dd/exit221, with no violation marker. All native calls load through the saved volatile byte pointer. Missing live reporting, reporting failure, premature poisoning, an admission/build failure, or returning through the early error branch cannot satisfy both the complete stdout and exit assertions.

The break row exits its one while loop; the continue row increments iteration before continuing and reads after that one iteration finishes. The authored control does not infer correct cleanup merely from final process status. It samples the physical lifetime at the lexical boundary that the earlier rows could not isolate.

The layout witness checks actual emitted Shared/Cell/one-byte-array definitions and offset32/field0 under the existing x64 owner. The source argument is the one bound Cell payload route, with no copied array or fabricated semantic type ID. The actual activation substring contains capture/live/after calls. In oracle mode it requires actual retirement calls and slot clearing; ordinary mode requires none. The retained textual positions are expressly not CFG dominance proof. The volatile native phase pair provides the temporal observation; text positions are supplemental source evidence.

The existing sourceObjects route supplies canonical plan/start/completion or distinct receipt-reuse evidence. sourceWithNative retains actual generated main/manifest/LLVM, the C fixture and commands, and the ordered main/dependency/FFI objects. sourceNativeResult reads the ordinary observe record, including full native exit/stdout/stderr and pre/post identities. There is no separate linking, allocation or evidence-parser route.

OSR1's omission criterion remains explicitly proposed/unexecuted. Deleting only the MirStorageDead oracle hook while preserving the function fallback leaves the post-inner byte live at evaluation of oracle_lexical_after; expected ended=dd then fails. Moving retirement before the live neighbor fails live=2a. The new rows are capable of distinguishing these errors by source reasoning; I did not run either mutation.

Scope: these new controls isolate normal lexical fallthrough/break/continue. They do not newly establish an after-inner typed-failure/catch or containment-Panic observation. Existing failure/Panic/caller-owned controls retain their bounded historical coverage; do not extend these three new results into a new full cleanup matrix. No additional production change is required by this source recheck.

## OSR2 source recheck

New controls are at RuntimeOracleTests.fs:1577 onward. logicalNative, logicalSource and logicalCountWitness are test-local helpers beginning at :625, :646 and :651.

The C fixture receives the existing bound Shared Cell payload address, follows the actual control header to its captured provider table/context, and invokes that provider's allocate/reclaim functions. It never writes observed_context->outstanding. The SystemContext assertion follows the emitted {ptr,i64} layout; sharedCellLayout witnesses the exact payload layout. Existing System allocation/free owners still produce and decrement the real logical count.

For the plain-leak case, one successful small provider allocation is retained. Ordinary Shared.Release then cleans the original Shared allocation. Only after that cleanup does oracle_logical_count read the actual root context count and print count=01. The source also compares the observed count and preparation status, while the test requires exact stdout count=01, native trap103 and no marker in both modes. An allocation/retention/read/reporting failure or unrelated early trap cannot satisfy this full combination.

For the collision case, the same provider allocates and reclaims a second block. Only the poison-quarantine-v1 C source writes 7 through a volatile pointer into that physically quarantined block. The none variant omits this stale write entirely. The mode-specific fixture source hash and ordinary sibling source hash are retained; logicalCountWitness verifies the actual inclusion condition. No unsafe write into a genuinely freed ordinary Windows heap block is introduced.

The retained-leak collision must still print count=01 and trap103 without the oracle marker. The balanced sibling genuinely reclaims the pending block, prints count=00, and must end in125 with the exact standalone marker. That sibling demonstrates a real pending canary failure, so a dormant/circumvented sweep or a corruption that missed retired storage cannot make the priority control appear valid. The old clean balanced42 neighbor remains on its original tuple and is not relabeled as this new observation.

The unchanged startup owner compares system_outstanding with zero, branches nonzero to storage_leaked/buk.trap, and enters the sweep only at storage_balanced. The new raw-LLVM witness checks the actual count producer/consumer text and branch/trap/sweep shape. The runtime count and collision pair are essential behavioral observations; those textual assertions alone are not reported as executed logical-leak evidence.

No direct counter assignment, wrapper allocator, hand-written accounting algorithm, semantic cleanup substitution or new public ABI is added. The FFI prepare function makes no false noalloc promise; the count/report function is nonallocating with respect to Buk storage and returns reporting errors for the test to reject.

OSR2 omission criteria are source-derived proposals with omissionExecuted=false. Removing count increments or the nonzero trap breaks the actual count/exit pair; moving the sweep ahead of the logical count branch changes a retained-leak collision into marker/125. These are not executed mutant results.

## Counted scope and evidence conditions

The authored focus contains exactly six xUnit/TRX rows: three lexical theory rows, one plain logical-leak fact, and two collision/balanced-sibling theory rows. Expected native observations are eleven: six lexical, two plain-leak, two retained-leak collision, one balanced oracle collision. These are preparation counts, not observed TRX or native results.

Runtime closure requires the real six-row TRX/counters and row identities, not a wrapper-only success. It also requires all eleven exact native observations on the executed candidate, stable source/compiler/test/driver/tool identities, genuine generated inputs/native fixtures/layout witnesses, canonical ordered object identities and authentic bytes. Any failed or missing observation remains a failed attempt; no partial outcome can replace a complete pair. Both modes are collected before outcome assertions in each paired control.

The new native controls are Windows-only. A conditional return on another platform is not native execution proof; six nominal test passes on such a host cannot establish the eleven expected observations or Linux runtime behavior. This consultation does not run or certify Linux.

The preparation document still records its before-execution state. The writer's later evidence-only checkpoint must reconcile actual formatted source/attempt/result status, preserving older failed/unexecuted states and their tuples. At this review time no L9d execution result was supplied. The coordinator will supply that result and retained metadata for a separate bounded supplement; this original report stays immutable.

## Standards and strategic maintainability

The changed implementation surface versus 0f78f23a is exactly RuntimeOracleTests.fs plus README, completion matrix and boundary-controls-preparation.md. No production src path changed in this delta. Git diff against the earlier reviewed candidate shows no changes to any of the four standards/policy files below. Their previously independently observed frozen raw-blob SHA256s therefore remain applicable:

- development/fsharp-code-standards.md: d1ae30f00eaa7c0d63a7a4f3ded8e582b62a0fdc3ab0fc5aade14b85a0fef03d.
- development/buk-code-standards.md: 2f4cdfb579f6d8d721ee6e39f950d5ad37aa6e684b848a54d8ccbfbdd5b04a23.
- development/buk-stdlib-code-standards.md: af0fc14b4e73b30fa99e3a0ce3ec06529fd25376d64abbd892caeeb2921b309b.
- development/review-language-policy.md: 6140b55c8c692cf5d712d269668fbf6361a14cfc45eb32c1a5ef232a75e85953.

I applied spec-alignment, strategic-maintainability and test-adequacy individually. T1.4, the memory/Scratch lexical owner and logical storage balance remain the expected contract. The source controls observe those existing mechanisms at real native boundaries rather than altering their contracts. Fixture Buk keeps name-first declarations, ordinary fixed-array/view composition, meaningful explicit unsafe reasons and settled Shared consumption. No Std API/implementation, Std numeric-policy surface or language verdict changes. Both Buk standards are applied; production Std authoring does not arise and no new Std skill workflow is needed.

The local byte reporter is fixed-purpose stdout reporting over fixed literal labels; its bounded stack buffer serves only the three short labels. It neither simulates storage nor changes accounting. Shared fixture helpers reduce repeated source/native observation code without creating another owner. Raw LLVM regexes are fixture/layout witnesses, not a production parser or phase admission shortcut.

No new finding was identified in this bounded delta. The original O18/R3 Arena applicability question, pending INT consumer adoption, actual PERF landing/reconciliation, measurement gates, final affected/pre-check, final independent Tier C/personal census and benchmark obligations, grants and authentic S3 remain outside this source delta and unresolved where previously recorded. C33 classification and all original evidence remain unchanged.

Commands performed were frozen Git identity/diff/show reads and one read of the earlier original report. No previously blocked child-process/XML-stream pattern was retried.

Not checked: actual L9d results or byte-copy retention, omission mutations, benchmarks, the final integrated/post-PERF tree or S3. Risk: accepted source repairs remain execution-pending until the authentic bounded evidence is reconciled.

