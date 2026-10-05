# BORROW-CLEANUP-001 independent semantic review

Reviewer: semantic behavior and specification subagent. Base: `9b15c9dc5f7655daeb11007c2eaa299cfd072c07`. Review performed read-only against the worktree diff and all added cleanup matrix/corpus sources; only this report is written by the reviewer. No build or test was run by this reviewer. Execution evidence is the writer's saved logs and snapshots, inspected independently.

Disposition: CLEAR for the semantic behavior/specification surface and acceptance guardrail on the reviewed production hashes below, tree identity `61719802c7bf3dc3c10f7c500eb155a52cf24a80`. Terminal evidence was subsequently inspected and is clear as recorded below.

## Blocking findings

None. The completed whole-snapshot comparison is independently classified below, and the terminal evidence follow-up is clear.

## Spec-alignment

Canonical contracts: `language/ownership.md` (Look/Change/Take, restoration and StorageReclaim versus semantic cleanup), `language/borrowing.md` (authority and surviving backing), `language/async-execution.md` (structured diverging cancellation and terminal drain), and decision-log BA1, BA10 and BF-G4A. The slice's invariant and exclusions agree with these contracts. G4 and the parent's hard rules require every newly admitted source to have a specific justification; compiling alone cannot prove ownership or cleanup.

The cancellation repair is at the existing final-storage owner selection in `MirTransforms.addReclaims`. A stored Change root remains available to restoration verification but is excluded from callee-owned final backing. Replacement still emits a reclaim for the previous contents because the separate `changedParameters` condition is retained. The caller's new contents survive normal return and both cancellation plans until the caller's final reclaim. Genuine Take parameters start in storage availability; genuine local stores enter it. Neither is excluded simply because other locals borrow. Pre-entry field rollback and post-entry final backing remain distinct in `cancellationStorageReclaims`.

`PatternBinding.borrowBindings` records the untaken held token's borrowed descriptor. This prevents subsequent explicit Take, product/tuple construction and field store from transferring its exclusive token. It leaves the existing referent authority/reborrow analysis in charge: the valid var-holder Look pass may write through the token; a let/Look holder does not acquire stronger authority. Explicit complete-owner field transfer remains guarded by the previous `takenFieldSubject`/residue proof; a moved subject does not gain the new held-token flag. Bare owned-subject ordinary decomposition retains its established ownership path. No BA10 read-only precision change or whole-slot alias-mutation permission is implied.

`MirCleanupVerification.borrowedLocals` computes aliases of non-Copy Look/Change storage and held-token lends to a fixed point. The projection root now has one owner reused by transfer-placement verification. `invalidBorrowedStorageStores` rejects a fresh storage-owning store into a whole-body borrowed alias; Change roots are excluded from that invalidity because replacement is their contract. This compensation matters: omitting final reclaims for an alias cannot discard an owner that was actually stored into it. `MirFlowVerification.hasUnreclaimedStorage` excludes exactly the independently inferred borrowed locals, while Change restoration, prohibited borrowed transfers and semantic obligations stay separate. Negative fixtures check admission rather than trusting producer plans.

Sibling consumers inspected: `MirCleanupVerification` transfer placement, `MirFlowVerification` ownership/controlled exits, `MirAsync` snapshot selection and cancellation-plan admission, and `LlvmAsyncFunctions.emitCancellationFunctions`. LLVM executes semantic actions before backing reclaims and completes cancellation afterward; the slice changes the plan producer, not that ordering or terminal drain protocol. No new primitive, alternate pipeline, synthetic relation or weakened transfer verifier was found.

## Strategic-maintainability

The diff reuses the existing borrowed-local facts instead of adding syntax-specific reclaim exceptions. It removes the duplicated projection-root walker and extracts the existing cancellation reclaim calculation, preserving one production owner for each concern. The held-token decision remains sourced from `MirFacts.lendsHeldWriteToken`; the binder flag complements rather than replaces the authority solver. No new dependencies, semantic ID allocations, persistent caches or phase constructors were added. The existing immutable facts and trust/admission boundaries remain in place.

F# standards apply to all five edited compiler files and the edited F# tests. Existing maintainer headers remain; new comments explain borrowed-slot final ownership and the mixed-store admission invariant. The extraction reduces the oversized cancellation block and the allowlist removes its obsolete size exemption. The writer's `verifier-gate3.log` records 30/30 after earlier fixture/ratchet failures were corrected; earlier failed logs are not used as clearance. No broader maintainability rewrite is needed for this bounded repair. Ponytail's minimal-owner/reuse guidance was applied without simplifying away trust-boundary validation.

Buk source standards apply to the added matrix/corpus files and embedded native-test Buk: name-first values, visible Change/Take, inferred ordinary borrowing and execution, and `use` only for the semantic Resource. Storage arrays/lists use ordinary captured allocation and observation; no Clone, alternate owner wrapper or explicit relation workaround is added. Native FFI is narrowly used to observe allocation and cleanup effects; it does not bypass a safe-language acceptance rule. Std standards/skill are not triggered: there are no changes to `lib/` or public Std APIs.

## Test-adequacy

The runtime replacement theory is meaningful outcome evidence: distinct tags identify the original slot, replacement, Take parameter and callee local. Before suspension it checks that tag 1 was freed once and tag 2 remains live; the normal caller checks the replacement remains live after return. At terminal drain the oracle checks every allocation was released once, rejects duplicate/unknown frees and demands all four tags exist. Three frame slots force the cancellation path; the continuation counter must remain zero, while eight slots require continuation exactly once. Semantic Resource cleanup is counted independently and must occur once in both modes. The saved base-runtime3 log reproduces exit 71 for the cancelled replacement after replacement and before continuation, while the normal sibling passes. The repaired-runtime log records both variants passing.

The borrowed generic nested runtime tests exercise both OwnedArray and List through generic union payloads, nested holder fields and a callback on ordinary return and typed failure. While the holder remains live, frees for both tags must remain zero; after its owner exits, allocation accounting requires one release each, no duplicate release and no semantic cleanup. This supports the final-backing claim beyond plain exit 42. The cleanup corpus/matrix controls add unused bindings, Look pass, immediate and local span observation, repeated reads, match, same-function holder ownership, an independent fresh owner, and negative Take/return/local assignment/live-holder overwrite. The three c03/u02/u03 alias joins remain explicitly marked exclusions.

The located SEM207 BindingHir theory checks a single positioned diagnostic, both direct token Take and a let-rebound token Take. Added corpus cases pin the named r5/t1/t4 regressions. The malformed MIR fixture starts with an admitted borrowed-payload function and injects either an owned store into the alias or an explicit transfer out of it, requiring rejection. The MIR async fixture inspects both pre-invoke and await cancellation plans, checking Change is absent and Take plus local owners remain, with matching reclaim origins.

Evidence read: `base-runtime3.log`, `repaired-runtime.log`, `verifier-gate3.log`, `cleanup-outcomes/report.md`, base snapshot and base supplement metadata. Cleanup outcomes currently report 24 ok and the three explicitly excluded known failures. Earlier `named-outcomes.log` predates mark removal and includes stale marks; it is not terminal clearance. Whole corpus, smoke/classes/gates, whole store and comparison results remain to be added from the authorized writer's final run. No independent test execution was requested.

## Optional observations and explicit limitations

`tests/borrow-matrix/cleanup/source-free-generic` is constructed by `tools/borrow-matrix.ps1:316` as separate library/application packages, with library source available; it covers published generic/capsule behavior. Corpus `published-generic` contains source modules in one executable package. Neither establishes source-hidden artifact-only import behavior. No artifact-only claim is established here.

Excluded small1 match-result MIR032, c03/u02/u03 alias joins, BA10 read-only precision, whole-slot alias mutation, new failure relations, nested Box payloads and diagnostic redesign remain outside clearance. Existing marks must remain visible; this review closes none of those findings.

## Exact identity and standards acknowledgement

All paths below are relative to `F:/Buk-worktrees/borrow-cleanup-001/`; hashes are SHA-256. Standards were read and applied within the scope stated above.

| Path | SHA-256 |
| --- | --- |
| `development/fsharp-code-standards.md` | `8a359aa0729ad6fe008be99343c5e3dcbcfce82f7286a3bc9271eff073ca722a` |
| `development/buk-code-standards.md` | `2749ea2ecd4177902f1bc3ca181cbb3628ee6260da23a1c8dee7354f1df8f205` |
| `development/greenfield-rules.md` | `6599f3026ee326e7936ac809f80a6725ea1fcbd11c583e972820eb623e25129d` |
| `development/review-language-policy.md` | `6140b55c8c692cf5d712d269668fbf6361a14cfc45eb32c1a5ef232a75e85953` |
| `language/ownership.md` | `78845b308f73507e35a6fffa19051d85a13ae142b2eb42c8addb898ae46d5b4f` |
| `language/borrowing.md` | `8655a608612ae5ec67de4fecf317eb2bb5e89870be0b45359e3fa25e1fbf53c8` |
| `language/async-execution.md` | `3e3557579b1d6c0d1c0aeb562b7661e67335e9250abb676b93ed4575779fdd5d` |
| `development/decision-log.md` (BA1/BA10/BF-G4A read) | `d7b47d2c6702b1a36e388b1cf1b82abedbf5c3e58b2e4b6298a69d3cc52c7d83` |
| `roadmap/slices/BORROW-CLEANUP-001.md` | `62b6c98e53109a7875a4e3ae55e32a04b3c3776331bd388bb119ac31d63b8304` |
| `roadmap/slices/BORROW-FIX-ROUND-001.md` (G4/hard rules read) | `9da934371039e7a7b3f58a902241d2e62b720d16eedc06640b61c84480465660` |
| `.buk/reviews/borrow-cleanup-001/manifest.md` | `012c844825ee8560d992143abefa59d467127d50a79bfe5ed7f757940efc93e7` |
| `src/Buk.Semantics/Binding/PatternBinding.fs` | `4890dfce5d1fcf3e7867f7bba8c48957305a345da29098f92bcd7649b4165306` |
| `src/Buk.Semantics/Binding/BodyBinding.fs` | `19ef5b3f61dd195013e5ccfc63109ec9e86628f59d4c98b592f606e75e862907` |
| `src/Buk.Mir/MirCleanupVerification.fs` | `5dd3c99f07ea04bc9c2673d6dc5b3ec6b2704dea45593df670b51c707bef6001` |
| `src/Buk.Mir/MirFlowVerification.fs` | `84031290b79b5aa9348f457a44f287a3cb41c07d7bb1b631502a10da1c057993` |
| `src/Buk.Mir/MirTransforms.fs` | `39ca9d3fc721d905b605db9248279960499deb13d1e76a1d5f65e387d9852ade` |

The owner PR workflow at `F:/Buk-worktrees/coord-20261002/astra-reconciliation-2026-10-05/sol-pr-contract.md` was read; SHA-256 `e49743cc292ea6a6de275397e8de1fa3860c7ed785e38eb3a23ff59ce5b2021f`. The main `F:/Buk/AGENTS.md` and `CONTEXT.md` were read before review. Relevant language/Std ledgers and compiler architecture were inspected without inferring validated status from accepted design.

## Acceptance guardrail

Independently read `changed-records.json`, `changed-records.txt`, `comparison-full.log`, the base/supplement snapshots and candidate metadata. The supplement's assembly digest matches the original base exactly (`30ea6b49cafc8028358d3f31212b1f94dbecf202af430f6955be5dc5e50408f2`); its `sourceChanges: true` describes the checkout in which the preserved compiler was invoked, not a different base compiler. Candidate digest: `3e6ba4c59ed4e1c24bc4773d1396ab85edc23d4107267a0ee48f3b9b5ddfe4e8`. The combined scope contains 3,063 unique programs, including all 27 new cleanup programs with base outcomes. I independently checked no missing baseline/duplicate ID, no lost acceptance and no new internal error in this scope. Exactly 88 records change: 15 internal to accepted exit 42, three internal to SEM207, and 70 rejection to rejection. Of the latter, four change diagnostic IDs; the other 66 are exactly the message substitution from `Look parameter ownership cannot be transferred` to `borrowed value ownership cannot be transferred`, with all other serialized record contents unchanged.

Every new acceptance is justified individually:

| Path | Contract justification |
| --- | --- |
| `roadmap/assessments/borrow-backlog-2026-09-probes/ib01-is-borrowed-owner.buk` | Look union payload is observed by Look; the caller's List holder retains and finally reclaims backing (ownership/BA10). |
| `tests/borrow-matrix/g4b/z11-look-param-field-is-asspan.buk` | A Look holder's field payload lends a read-only span; no payload ownership leaves the holder (BA10). |
| `tests/borrow-matrix/cleanup/generic-nested-failure.buk` | An unbounded generic Look payload is borrowed through a nested field; the typed failure carries only the scalar observation, leaving List/OwnedArray backing with the original holder. |
| `tests/borrow-matrix/cleanup/generic-nested-return.buk` | Same generic borrowed payload contract on success: scalar observation returns, storage ownership does not. |
| `tests/borrow-matrix/cleanup/n29-look-holder-is-with-owned-local.buk` | Borrowed payload observation and an independently owned local coexist; only the fresh local has callee final backing responsibility. |
| `tests/borrow-matrix/cleanup/source-free-generic` | The generic Observe body performs a Look callback observation of its Look payload and returns a scalar; it neither transfers the caller's payload nor drops its backing. The package transport spelling does not strengthen authority. |
| `tests/borrow-matrix/cleanup/w1-look-param-is-owner-asspan.buk` | Direct Look union payload AsSpan observes the caller-owned array. |
| `tests/borrow-matrix/cleanup/w3-look-param-is-owner-unused.buk` | An unused binding into caller-owned union storage has no final reclaim obligation. |
| `tests/borrow-matrix/cleanup/y3-look-holder-is-list-unused.buk` | An unused List payload bound through a Look holder borrows its descriptor; the holder owns final backing. |
| `tests/borrow-matrix/cleanup/y4-look-holder-is-list-asspan.buk` | List AsSpan observation through that borrowed descriptor retains the holder's final backing owner. |
| `tests/borrow-matrix/cleanup/z1-look-holder-is-owner-unused.buk` | Unused OwnedArray field payload binding is a borrow, not a new owner. |
| `tests/borrow-matrix/cleanup/z2-look-holder-is-owner-look-pass.buk` | Forwarding the borrowed OwnedArray by Look observes it without transfer or additional final reclaim. |
| `tests/borrow-matrix/cleanup/z3-look-holder-is-owner-asspan.buk` | Immediate span observation preserves the borrowed payload's storage owner. |
| `tests/borrow-matrix/cleanup/z4-look-holder-is-owner-asspan-let.buk` | Binding the derived span locally remains within the payload borrow's live range and does not own its backing. |
| `tests/borrow-matrix/cleanup/z7-look-holder-is-owner-count.buk` | Repeated scalar observations through one borrowed array descriptor do not duplicate backing ownership. |

All diagnostic-ID transitions are justified: g4b r5/t1/t4 go from internal MIR032 to located SEM207 because untaken held-token bindings (including nested extraction and let rebinding) cannot transfer descriptor ownership under BA10/OD2b. Cleanup c04 and c11 move such a binding into a struct or tuple (SEM202 to SEM207); c06 stores it into another holder's field (SEM351 to SEM207); c17 explicitly Takes it from a let holder (SEM202 to SEM207). Each now rejects the prohibited ownership transfer at its producer rather than reaching a later authority/backing rejection. No supported acceptance is lost.

Comparison artifact SHA-256: `combined-base.json` = `5d3d1c7266cd1b366b040c53e3372903a53e74f56c17c1060378c996141d482a`; `candidate-snapshot/snapshot.json` = `e1b3fca20cfe720c2654b30a645e385fb83ac01fa7e8dfe63734af329e419332`; `changed-records.json` = `9ffc84822ad2d38b509feae649df2b0d1a0a12f57b25e9ae4decf8210d457872`. No clearance is inferred from another reviewer's report.

## Terminal evidence follow-up

Inspected `final-tests.log` and its TRX: the combined authorized run executed 5,164 tests, all passed, zero skips. It used this worktree's Release `Buk.Tests.dll`; result file `.buk/test-results/784e8ccd162549028f35f9b395b95c1b/k3nig_NULLPTRXDE_2026-10-05_17_23_19_net10.0.trx`. Independently counted 3,504 corpus cases (438 in each of eight shards), plus 1,660 smoke/gate cases, including RuntimeCancellation 10, MirAsync 28, MirVerifier 124, BindingHir 44 and FactProducer 28.

Inspected `final-store.log` and `final-store/report.md`: 2,879 programs on candidate digest `3e6ba4c59ed4e1c2`, with 2,769 ok, 54 unsupported and 56 explicitly marked known failures; no unmarked wrong code, new internal/tool error or stale mark. The three excluded cleanup alias joins remain marked. `final-ladder.ps1` confirms `final-format.log` comes from the repository `format -Check` invocation; both source and test Fantomas checks exited zero. An independent read-only `git diff --check` passed. All five reviewed production SHA-256 hashes were rechecked after these runs and are unchanged. No rerun requested. Semantic/evidence follow-up remains CLEAR; documentation/status publication claims must describe implementation in this PR, without claiming landing or artifact-only coverage.

## Narrow documentation acknowledgement

Reviewed the documentation/evidence-only delta at tree `af9cc228b26e9b0e6c6acbec4d8995450e2a2e09`, without additional execution or restarting implementation review. `BORROW-CLEANUP-001.md` correctly says implemented in this PR with owner merge pending. `IS-BORROWED-OWNER-001.md` preserves the historical failure description and explicitly resolves it with borrowed descriptor observation, while retaining SEM207 for transfer and excluded alias joins. The new evidence IDs in `status/language-capabilities.json` append only executed Windows borrowed-owner/located-transfer and cancellation-plan evidence; borrow-core remains validated and async-core remains implemented. No capability-state promotion or landing claim is introduced.

The assessment README preserves the native pre-invocation versus callee pending-Yield MIR evidence distinction and the source-available package versus artifact-only distinction. Its comparison/evidence counts and remaining exclusions agree with the inspected results. Compared committed comparison/filter copies to their originals and verified all ten listed production/F#-test hashes against `verified-content.json`; they match. Added report copies are evidence material, not independent new reviews. This narrow delta remains CLEAR.

Documentation SHA-256: `roadmap/slices/BORROW-CLEANUP-001.md` = `e7f5d36424a92c0f8062e690df5a694d6052524483c387b4009d341040e75717`; `roadmap/slices/IS-BORROWED-OWNER-001.md` = `de80398d88b6a426e3ff5cf95fc4457c723012b1ddfeb82cb706c7f2b50f5c69`; `status/language-capabilities.json` = `01526af36835da87677bed3a87e8c9919b28cc083fe3b48c8b202734a5c07eaa`; `roadmap/assessments/borrow-cleanup-001/README.md` = `c0855779e49849a7d988e2f41070170364907ce276340b9931c758fd26688fcb`.
