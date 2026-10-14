# Preliminary Oracle source and test-adequacy consultation

Reviewer: /root/oracle_source_review, Codex gpt-6.1-sol / xhigh (inherited dispatch; actual session configuration is verified by the coordinator).
Frozen source: 34a0340258aa860b07947c6bf5c9935a1b6e1fdc.
Frozen tree: 06aed2ecbf10185bab15ec256209eb98f452f1fa.
Parent: 5e7dfd19acd28024d13fdc00530c5abd38074c17.
Comparison base: f542889c50698bcf42873b74bb2dd5ba39918eeb.
Checkout: C:/Users/k3nig/.codex/worktrees/ae84/Buk-worktrees/borrow-baseline-oracle-001.

This is an independent PRELIMINARY read-only consultation, not a final Tier C review, attestation, review round, member clearance, S3 receipt or publication authorization. All implementation reads used the frozen Git object, not moving HEAD. No build, format, check, test, benchmark, grants or S3 was executed; no tracked file was edited. The only artifact write is this coordinator report. I applied the individual lenses spec-alignment, strategic-maintainability and test-adequacy.

Outcome: no confirmed production implementation or compiler-verdict defect was established. Two concrete test-adequacy gaps remain in T1.4/O12/O25. They are REPAIR of tests at the existing native fixture and owner boundaries, not NEW runtime/language mechanisms. The arguments below are source-derived; the proposed boundary controls and omission mutations were not executed by this reviewer.

## Finding OSR1 — P2: distinguish lexical Scratch retirement from the function-exit fallback

Location: tests/Buk.Tests/RuntimeOracleTests.fs:1178–1210 (the lexical-exit theory and its exit-only assertion), with the actual owning producer at src/Buk.Backend.Llvm/LlvmFunctions.fs:561–563 and the fallback at LlvmStorage.fs:848–873 and LlvmTerminators.fs:224–230.

Expected: T1.4 explicitly requires poisoning at Scratch's actual lexical exit. language/memory-allocation.md requires a lexical reservation and monotonic reclaim within an entry; language/failure.md requires armed cleanup before the controlled exit finishes. A regression must observe that boundary while the enclosing activation is still alive.

Actual evidence: the positive Scratch theory observes the final native exit (42, typed-failure 7 or controlled-Panic 101), and its helpers record identities. It does not read ended reservation bytes before the enclosing function returns. The C33 read-through control reads after Run has returned; the native region control calls the emitted end helper itself. Neither isolates the LLVM MirStorageDead consumer from the existing function-end fallback. The direct native helpers prove the poisoning mechanism, and the F# source presently contains the correct lexical hook, but that is a different proof.

Exact source argument: if the oracle-only MirStorageDead branch is omitted, its context slot remains active. A subsequent MirReturn, MirFail or MirPanic still calls endOracleFunctionScratch, which retires that slot. The existing exit-only rows continue to observe their same integer outcomes, and the C33 returned-claim control can still be poisoned by the function fallback. Repository sibling inspection found no test assertion naming the emitted region-end or scratch-end hook; ScratchStorageTests checks ordinary capacity/cleanup/escape, and PlannedUsesTests proves MIR use/reclaim planning, not the new emitted lexical poison boundary. This is an uncovered mutation, not an executed mutation result or a claim that the current hook is broken.

Smallest repair: add one source/native boundary control to RuntimeOracleTests using the existing sourceWithNative, captureLink, observeSource/observe and Shared Cell payload route already admitted for O09/O11. In an inner Scratch block, create a Shared Cell whose one-byte payload is 42, bind its Get view, and pass the existing AsSpan/AsPointer/Reinterpret pointer to a fixture-only native function that records that pointer. Release the Shared owner normally inside the block. Immediately after that inner block, before any enclosing return, a second fixture-only native function reads the saved payload through a volatile byte load. The helper deliberately retains a raw address under the explicit unsafe fixture contract; this is not a supported Buk escape, a verdict change, or a new allocator operation. Normal should read 42 in this bounded fixture; oracle must read 221 because the actual lexical end has poisoned the child. Record both native outcomes and all genuine generated/source/FFI/ordered-object/LLVM identities before asserting them. Reject unresolved/infrastructure outcomes rather than relaxing an expected value.

A before-end live-read neighbor can be combined with that same native fixture (expect 42 before exit) to detect premature retirement. A defer or typed-failure/catch variant may extend the same control when needed to establish cleanup ordering; do not invent a second faulty compiler image. A new fixture that fails admission remains an authentic failed construction, not evidence of a missing mechanism. The writer must get an actually admitted fixture and preserve the existing admissions.

Necessary regression criterion: the after-inner-block assertion fails when only the lexical MirStorageDead emission is removed while function-end retirement remains. The before-end neighbor fails if retirement moves before the armed cleanup/live read. This directly tests the settled existing contract.

Owner/disposition: REPAIR test-adequacy, RuntimeOracleTests/ordinary emitted Scratch boundary, O12 (and relevant O15 cleanup ordering). Keep the sole storage mechanism and production verdicts unchanged.

## Finding OSR2 — P2: exercise a real nonzero logical storage count at teardown

Location: tests/Buk.Tests/RuntimeOracleTests.fs:1323–1342. The count producer/consumer chain is src/Buk.Backend.Llvm/LlvmStorage.fs:1097–1176 and :1510–1650, then LlvmStartup.fs:409–433.

Expected: the original logical storage_leaked trap stays active and precedes the oracle canary sweep. Oracle physical retention must not silently erase logical allocation accounting.

Actual evidence: the fact named “logical outstanding trap remains before oracle sweep” compiles an allocation-free Main with a StorageDestination, searches raw LLVM for storage_leaked and for a sweep call after storage_balanced, and expects exit 42. Its logical count is zero. The Shared/Weak/closure neighbor demonstrates a balanced real cleanup, but also ends at zero. Raw native alloc/release controls call the low-level heap/oracle helpers directly and do not increment the System provider's logical counter. Hostile provider tests terminate at authentication guards, before logical teardown. Sibling search found no other assertion of the storage_leaked path.

Exact source argument: a mutation replacing the startup count test by an always-balanced branch could preserve those raw text labels and the 42 result while admitting a real logical leak. Likewise the current positive fact cannot establish the claimed failure-priority behavior when both the count and a canary are bad. Current production source does retain the correct comparison, trap and ordering; this finding concerns its missing negative evidence.

Smallest repair: extend the existing O11 captured-System-provider native fixture shape, not the runtime ABI. Pass a bound Shared Cell Get-view payload pointer under the existing audited unsafe fixture route. Native code derives the already witnessed control/provider/context, calls the captured allocate operation for a small block, and deliberately leaves that one successful allocation unreclaimed. Normal Shared.Release still runs; this leaves exactly one logical count at Main teardown. Assert native exit 103 and no oracle marker in both modes. Retain the genuine source, native fixture, full outputs, canonical ordered main/Kernel/FFI objects and identities.

For direct priority proof, use the same fixture to allocate and reclaim a second small provider block. In the oracle variant only, write 7 into that second physically quarantined block after its successful reclaim. Now there is both one logical leak and a damaged retired canary. The teardown must still exit 103 without the violation marker, because the logical trap precedes the sweep. The ordinary variant must omit the stale write; writing into a genuinely freed Windows heap block would introduce unrelated undefined native behavior into the logical-count control. Record that exact per-mode native-source difference. The existing clean allocate/reclaim/null-resize neighbor should keep exit 42 and supplies the zero-count boundary. No altered count field, hidden semantic cleanup, wrapper allocator or new primitive is necessary.

Necessary regression criterion: removing logical accounting or the nonzero trap makes the leak control pass through teardown; moving the sweep ahead of the logical trap makes the oracle collision emit marker/125. Both must fail the new assertions. These criteria are proposed, not executed results.

Owner/disposition: REPAIR test-adequacy, existing RuntimeOracleTests and captured System allocator boundary, O25. No production or verdict repair is justified by this review.

## Source tracing and specification alignment

I read CONTEXT.md, AGENTS.md, BORROW-BASELINE-001 and BORROW-BASELINE-ORACLE-001, the relevant memory/allocation, borrowing and failure owners, the language/Std/architecture ledgers, agent-workflow strategic repair guidance, greenfield law, orchestration, review-tier and neutral review-language policies. No Std implementation is changed. The Buk Stdlib skill was not needed for production Std authoring or API changes; both Buk standards were nevertheless applied to the fixture/source surface.

BuildRequest is the only production process-environment reader of the mode. The accessor normalizes a captured immutable request; withRuntimeInstrumentation creates a new immutable environment snapshot. DriverInputs, CompilerSession and source-free consumer drivers carry that selected value explicitly. CompilationDriver's keys, CompilerSession's root identity, LibraryCompilationMemo's key fields, and NativeBuild's executable physical-policy lookup include it. The ordinary semantic owners and verification policy are not selected by this mode. Abi admits only none and poison-quarantine-v1; unknown mode lookup falls through to actual planning and CGN004 rather than ordinary artifact clearance.

CodegenPolicy owns the admitted mode and protocol; LlvmDeclarations retains each library's required mode anchor through llvm.used and only the matching startup object defines its anchor. NativeBuild's dependency check rejects missing oracle identity with ORC002. The source-deleted test explicitly uses the request-taking published consumer route and records a mixed-mode link refusal. This is physical identity separation, not an alternate parser/binder/MIR/verifier route.

LlvmStorage is the sole native implementation. Its node metadata precedes a 64-byte usable offset, with front/tail canaries and retained raw reservations. Size-plus-overhead admission prevents unsigned overflow. Published list insertion and retirement flags use atomics; exact-pointer lookup plus live-state checks refuse unknown/double retirement. Allocation failure returns null without a node. Successful resize allocates new storage, copies the bounded common prefix, preserves the parent metadata link, retires the old storage, and leaves the original live on failure. System outstanding accounting remains in its original provider owner. Provider presence, context, ABI and operation guards remain ahead of captured provider calls; the new O09 controls reach those actual guards.

Scratch preserves the existing monotonic cursor/alignment/capacity admission and no-op per-allocation reclaim. The instrumented physical child reservation is distinct from that logical cursor. Slot initialization is inactive, actual entry obtains a retained reservation, StorageDead ends it and clears the slot, and all function exits end still-active local slots. Return and typed-failure payloads are emitted before function-end retirement. Controlled Panic has its own retirement path; abrupt Trap retains fatal semantics. Parameters using caller-owned Scratch are not entries in the callee's local ScratchSlots. Scratch-await crossing remains rejected by the canonical contract and an existing ScratchStorageTests negative; no resumable live-Scratch support is claimed.

The same emitted enter/child/end helpers implement parent-child invalidation and preserve independent siblings. This is bounded proof of that native region mechanism. It is not execution of the unavailable public Arena API, reset, mark/rewind or generation admission.

The reserved standalone stderr line and exit 125 are coherent in NativeSupport's consumer and runtime fixture assertions. Clean expected exit 125 is distinguished from a marker collision. Corpus's current member code rejects the exact marker before ordinary expected-exit comparison. INT's pending shared matrix/corpus/compile-host consumer patch remains an integration dependency; this consultation does not certify its adoption.

NativeBuild's observer is internal and opt-in, captured once for the explicit output root and claimed with Interlocked. AsyncLocal isolates nested execution contexts; finally restores the previous scope. A callback/snapshot failure is recorded separately and cannot replace a successful build result. With no observer, the snapshot thunk is not invoked, so no extra snapshot hashing/IO occurs. Plan, actual staged launch, completion and receipt reuse are distinct immutable DTO states. Objects are selected in actual argument order from published/staged mappings and resolved ObjectFile inputs, not sorted directory inventory. The typed NativeOrder projection preserves the closed canonical cases and duplicate input IDs. Synthetic DTO roundtrips are explicitly separated from real observed link plans.

The tests inspect connected c1 Resource/Shared/State/List/span/FFI pointer facts rather than assigning a semantic type ID. The same source recipe is preserved and the native observer is a test-only physical-boundary probe; no production intrinsic or permissive admission is added. The H08 preprocessor seam suppresses only callable-site addArgumentAccesses. Its normal branch still executes the original call access plus boundary logic; direct/interface application, operand handling and boundary/crossing handling remain intact. No optional production environment/MSBuild seam is shipped.

## Evidence inspected and limits

Frozen Git TRX Counter lines were read directly. They agree with the retained packet boundaries: L2-001 50/44/6/0, L5-001 14/9/5/0, L8-002 27/26/1/0, L8-003 1/1/0/0, L8-004 7/7/0/0, and H08-window-002 normal 1/1/0/0. No error/timeout/abort flags were present in those inspected Counter lines. These are authentic historical tuples, not all-scenario success at 34a03402. L2/L5 failures and missing identity facts are not cleared by later packets.

L8c's retained source is 9cc804d57a5fd9f1a3c227c33df5d6f7175df023 / 8c15655781ac163cc5c0d608e89d77f66f65f7ee, index SHA256 8fc912a1671422661447fe893c00e238c8a91f623ab6b620191688bb56deaf86. The seven-row result, twelve actual native observations and separate scoped linker proof remain distinct; the 20 unchanged passing rows retain their L8-002 tuple. I did not independently rehash all retained binary copies.

H08's distinct control tuple is 32f9f51e090aec560c1cbb24996497803f90f80b / 6a8073c005ba31357008d3dc82c36ceebb5af3ad; its restored ordinary tuple is b5a3162c0c92ae3c5a5ab3e1746b4b06a23d03a4 / accabeeae7251ab5708a5b9117e3b4a6c565abea. The index records actual restored tree/source/project/image equality and control/restore completion. Root independently verified control 1/1 with ordinary42/oracle221 and normal1/1 with two-mode SEM202. I inspected the index, source seam, control protocol descriptions and committed normal TRX. The known 25 H08 nested artifact files ignored by artifacts/ are a coordinator/writer retention gap being repaired after lease release; they are not a new finding and I do not claim independent frozen-Git inspection of those absent control artifacts.

The coordinator reported L9c release on the exact frozen source/tree, original theory rows 2/2 and check33/33 with ten locks, four record-only c1/c3 outcomes and eight canonical ordered objects. Those newly retained public files were not part of my frozen Git evidence inspection. Treat that as coordinator-supplied execution evidence, pending its exact public checkpoint; it does not alter the findings or reclassify C33.

Original c1/c3 remain contract-unsound even when marker detection is present or native results are recorded. Poison-dependent output and marker/canary detection are different result classes. Unobserved, self-compared and optimizer-elided stale reads remain known non-detection limits. A clean native outcome is not a reachability or safety proof.

The historical supplement preserves 94 raw-native object copies and 47 original executables against the original verified link vectors. It executes no program and cannot repair a missing historical source-program plan/start witness. No current replay is inferred from inventory.

## Remaining acceptance questions

- O18/R3: bounded native reservation/child/end proof versus the mandatory region requirement remains a final-review acceptance question while public Arena is absent. Do not report Arena execution or reset/rewind/generation coverage.
- INT must adopt and verify the shared consumer patch, including actual CLI compile-host/request activation and source-deleted/matrix verdict handling. Corpus currently receives sorted inventory in its member path; do not describe that as canonical actual link order. The pending shared owner repair is already known, not a novel finding here.
- PERF PR78 is unmerged. Its support ownership/HelperNaming/emission partitions/native object sets collide with these owners. Re-anchor to the actual landed tree and prove one process-wide oracle definition, mode/cache/source-free parity and final object identity. This source review grants no carry-over to that future tree.
- Suite overhead/time/memory ceilings and gate-table prices remain post-performance measurement obligations. endRegion currently sweeps the retained global list and recursively visits children; repeated regions can incur increasing scan cost. That is a measurement/review question, not a measured gate miss or confirmed implementation defect from this consultation.
- Linux native instrumentation and process-error/Trap outcomes were not executed by this reviewer. The Windows paired controls do not establish Linux runtime behavior.
- Final affected selection/pre-check, independent final Tier C surfaces, each reviewer's own census-row and bounded-benchmark rederivation, grants and authentic stdlib-core S3 remain mandatory. This consultation satisfies none of those terminal obligations.

## Standards acknowledged

Applied development/fsharp-code-standards.md, frozen raw-blob SHA256 d1ae30f00eaa7c0d63a7a4f3ded8e582b62a0fdc3ab0fc5aade14b85a0fef03d: one owning storage/link mechanism, explicit immutable request inputs, closed matches, dependency direction, accurate touched maintainer headers, no new reflected semantic owner, no relaxed admission.

Applied development/buk-code-standards.md, SHA256 2f4cdfb579f6d8d721ee6e39f950d5ad37aa6e684b848a54d8ccbfbdd5b04a23: name-first fixtures, explicit actual authority/unsafe reason, ordinary captured allocator and Shared view paths, no copied array/Clone/workaround API, real observation boundaries.

Applied development/buk-stdlib-code-standards.md, SHA256 af0fc14b4e73b30fa99e3a0ce3ec06529fd25376d64abbd892caeeb2921b309b: no Std/public API edits or numeric-policy change; fixture source is outside Std numeric-token enforcement. Existing semantic/resource/provider ownership remains applicable and was traced.

Read development/review-language-policy.md, SHA256 6140b55c8c692cf5d712d269668fbf6361a14cfc45eb32c1a5ef232a75e85953. Source reads, Git diff/grep/object identity reads, bounded textual TRX Counter reads, and metadata-only hashes were performed. The exact standards hashes came from successfully read frozen raw Git blobs.

One read-only XML cast attempt failed on a UTF-8 BOM; it created no file and supplies no evidence. A subsequent Git-child-process/MemoryStream/XML metadata composition was rejected by tool policy, whose only stated reason was “blocked by policy.” That exact pattern was not retried. Simple permitted Git/textual Counter reads then supplied the counts above. The platform rejection is not a compiler finding or semantic evidence.

Not checked: executed omission mutations/new controls, benchmarks, full binary-copy rehash, final integrated/post-PERF candidate or S3. Risk: final qualification still needs the two boundary regressions and the explicitly dependent acceptance work.

