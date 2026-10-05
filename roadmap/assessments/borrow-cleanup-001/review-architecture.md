# BORROW-CLEANUP-001 independent architecture review

Reviewer: GPT-6.1 Sol, `/root/architecture_review`. Worktree: `F:/Buk-worktrees/borrow-cleanup-001`. Base: `9b15c9dc5f7655daeb11007c2eaa299cfd072c07`. Review date: 2026-10-05.

Result: no confirmed production-code blocker in the inspected candidate. Final publication clearance is pending the writer's candidate identity and required final snapshot/comparison and ladder evidence. This report does not infer clearance from another reviewer. No builds, tests, native execution or production edits were performed by this reviewer; commands were read-only `Get-Content`, `rg`, `git diff/show/status`, `Get-FileHash` and source-span inspection. Only this report was written.

## Candidate binding

The five production files reviewed have SHA256:

- `src/Buk.Mir/MirCleanupVerification.fs`: `5dd3c99f07ea04bc9c2673d6dc5b3ec6b2704dea45593df670b51c707bef6001`
- `src/Buk.Mir/MirFlowVerification.fs`: `84031290b79b5aa9348f457a44f287a3cb41c07d7bb1b631502a10da1c057993`
- `src/Buk.Mir/MirTransforms.fs`: `39ca9d3fc721d905b605db9248279960499deb13d1e76a1d5f65e387d9852ade`
- `src/Buk.Semantics/Binding/BodyBinding.fs`: `19ef5b3f61dd195013e5ccfc63109ec9e86628f59d4c98b592f606e75e862907`
- `src/Buk.Semantics/Binding/PatternBinding.fs`: `4890dfce5d1fcf3e7867f7bba8c48957305a345da29098f92bcd7649b4165306`

The tracked diff, untracked cleanup matrix/corpus fixtures and manifest were inspected. A later production mutation requires the corresponding delta recheck.

## Blockers

No confirmed implementation blockers. Evidence completion remains a publication prerequisite: complete current-base supplement/candidate comparison, classified changed verdicts, required final ladder and settled tree identity. Existing excluded alias-join marks are not clearance for a new failure.

## spec-alignment

The ownership contract makes Change an exclusive loan without ownership transfer, while Take transfers responsibility after entry. StorageReclaim releases backing without recursive semantic discharge. BA10 and BF-G4A make untaken held-token pattern bindings reborrows and prohibit transferring a binding classified borrowed for the whole body.

The producer repair uses `MirCleanupVerification.borrowedLocals`, the existing shared classifier, rather than reconstructing a second syntax-specific reclaim policy. Primitive reclamation filters borrowed locals when stored values become available; replacement reclaim still explicitly includes Change roots, so the previous caller-owned value is released at replacement and the replacement remains caller-owned at final exit. Flow verification independently retains Change restoration availability and excludes borrowed aliases from final-storage obligations. These are separate facts, not a weakened ownership model.

The transferred-value admission checks remain intact. `invalidBorrowedStorageStores` rejects a storage-bearing owned value stored into a whole-body borrowed alias, preventing classification from silently discarding a genuine owner. Change roots are excluded from that rejection because replacement is their valid operation. The helper uses effective storage reachability, including aggregate/fixed-array types, rather than nominal name tests. Explicit borrowed transfer still fails through existing transfer/flow checks.

`PatternBinding.borrowBindings` only marks newly introduced binding IDs. Its held-token arm requires an untaken field path and the contextual write-token predicate; its general arm preserves the existing borrowed-subject rule. It neither grants referent authority nor invents an ID. The located SEM207 wording now describes borrowed bindings as well as Look parameters. Non-token observation and token mutation remain on the existing authority path. Scope exclusions, especially c03/u02/u03 alias joins, remain explicit.

## strategic-maintainability

The shared projection-root helper replaces the previous narrower duplicate projection walker. Cancellation reclaim extraction preserves the existing semantic-cleanup second phase, reverse declaration order, Await pre-invocation field rollback and Invoke post-handoff retirement. There is one algorithm after extraction, with no compatibility route or new intrinsic.

The raw transform remains before MirAdmission; it constructs no admitted phase value. Admission derives classification with the expected phase, generic domain, effective definitions and contextual Copy query. Primitive classification uses the specialized current body and its Copy bounds. Existing immutable type/call/source facts, proof/receipt keys and reuse boundaries are unchanged. New mutable sets are function-local and do not escape. Dependencies remain in existing file order: PatternBinding before BodyBinding, cleanup verification before flow verification/transforms. No file/project/semantic-ID owner is added.

Maintainer headers still describe the actual responsibilities. The new instruction classification explicitly enumerates non-store instructions; existing value-root absence classification is retained rather than widened into an acceptance default. No new exception handler or exception-to-source-diagnostic translation appears. FactProducerGateAllowlist relocates existing absence sites and removes one oversized block allowance; no new oversized permission is introduced.

Direct source spans relative to the named base shrink: bindCondition 241 to 236 lines; primitiveWithWork 1804 to 1770; addReclaims 436 to 402. These spans include blank/comment lines and are independent of the gate's parser measure. The latest `verifier-gate3.log` records 30/30 passing checks; earlier failed gate logs are historical and do not establish final failure or clearance themselves.

Optional improvement, not a confirmed behavior blocker: `MirTransforms.fs:3146` rebuilds `copyBoundTypes body` and creates `copyQueries` for each `addReclaims` invocation. Stage this body-only context once in primitiveWithWork and share its Bound query across functions, as the F# hot-path standard recommends. No measured regression is claimed. This does not justify a broader cache/refactor project.

## test-adequacy

Independently inspected the new cancellation/native allocation oracle, MIR cancellation-plan assertions, malformed MIR fixture, binding diagnostic test, cleanup matrix and corpus twins. The native oracle tags the old/replacement/Take/local allocations independently, requires one release of each tagged allocation, detects duplicate and unknown releases, proves old backing released before await and proves replacement backing still live on normal caller continuation. Forced cancellation verifies body entry and absence of continuation, while Resource cleanup is counted independently. This distinguishes final backing entitlement from semantic cleanup.

The generic nested return/failure oracle checks both OwnedArray and List holder backing remains live through observations and is released once by the actual holder, with no semantic cleanup. The malformed MIR fixture asserts injection occurred and admits the forged body through the real unchecked admission boundary; it distinguishes mixed owned stores (MIR056) from borrowed transfers (MIR032). The binding test requires one located SEM207 and the proper borrowed-binding description. Matrix/corpus neighbors include unused/read/repeated-read/Look-pass observations, owned-local coexistence, return/Take/store rejection and live-holder invalidation rejection.

The published-generic corpus project is source-present and must not alone be described as artifact-only evidence. Final source-free claims depend on the writer's separately executed source-free probe and artifact provenance. This architecture review has not executed those probes. Existing c03/u02/u03 marks are named excluded alias joins and remain visible. The writer supplied focused result summaries; inspected logs corroborate the latest focused gate and repaired cancellation outcomes, but the final whole comparison remains pending.

## Standards and applicability

Paths below are relative to the worktree and SHA256 hashes are exact:

| Standard/owner | SHA256 | Application |
| --- | --- | --- |
| `development/fsharp-code-standards.md` | `8a359aa0729ad6fe008be99343c5e3dcbcfce82f7286a3bc9271eff073ca722a` | Production/test F#, headers, dependency order, IDs, local mutation, phase/error ownership, size and exception ratchets |
| `development/buk-code-standards.md` | `2749ea2ecd4177902f1bc3ca181cbb3628ee6260da23a1c8dee7354f1df8f205` | Corpus, matrix and embedded Buk source; visible authority, observation and explicit cleanup/backing instrumentation |
| `development/buk-stdlib-code-standards.md` | `c9830aede3bc56750c8e1d2b73b373439a10c67981360050170f1fa765fcda30` | Reviewed applicability; no production Std/public API/target variant edits, so Std numeric-policy migration is not triggered |
| `development/greenfield-rules.md` | `6599f3026ee326e7936ac809f80a6725ea1fcbd11c583e972820eb623e25129d` | One classification owner; removed duplicate walker and replaced cancellation block |
| `development/review-language-policy.md` | `6140b55c8c692cf5d712d269668fbf6361a14cfc45eb32c1a5ef232a75e85953` | Independent neutral review and explicit evidence limits |
| `development/slice-review-policy.md` | `52516415cf5be1c9e3f822378ba41bc9eb73cda9e9c4e8135974a4ccd02042c0` | Individual spec-alignment, strategic-maintainability and test-adequacy lenses |
| `status/compiler-architecture.json` | `65df84dd2672a6d0078344a3919537af50b34984bf3acce45398a00ea2d92271` | Existing binder/MIR owner order, immutable facts and admitted phase construction |
| `language/ownership.md` | `78845b308f73507e35a6fffa19051d85a13ae142b2eb42c8addb898ae46d5b4f` | Change/Take, final backing and separate cleanup |
| `language/borrowing.md` | `8655a608612ae5ec67de4fecf317eb2bb5e89870be0b45359e3fa25e1fbf53c8` | Loan authority, view ownership and held token rules |
| `language/async-execution.md` | `3e3557579b1d6c0d1c0aeb562b7661e67335e9250abb676b93ed4575779fdd5d` | Terminal drain and cancellation ownership |

AGENTS.md, CONTEXT.md, Sol PR contract, slice, manifest, relevant ledgers, BA1/BA10/BF-G4A and existing phase consumers were read. The ponytail skill was applied to check that the repair reuses the shared owner and removes duplicated policy. This report permits no merge or main push.

## Publication evidence addendum: settled identity and comparison

The writer supplied treeIdentity `61719802c7bf3dc3c10f7c500eb155a52cf24a80`; the production hashes above remain unchanged. Base assembly digest prefix `30ea6b49cafc8028` matches the supplement's copied base compiler; candidate assembly digest prefix is `3e6ba4c59ed4e1c2`. These identities were supplied by the writer and checked against the unchanged inspected production surface; this reviewer did not run the identity/build commands.

I independently parsed `changed-records.json` and the full before/after records in `comparison-full.log`: 88 differences comprise 15 internal-to-accepted outcomes, all exit 42; three internal-to-rejected outcomes, all located SEM207; and 70 still-rejected outcomes. Four rejected cases change diagnostic ID to SEM207 (c04, c06, c11, c17), consistently rejecting attempted ownership transfer of an untaken token pattern binding before a later authority error. For the other 66 rejected cases I normalized only the exact old/new SEM207 message text and compared complete records; zero unexplained differences remained. There is no lost acceptance, new internal/tool error, newly accepted transfer or unexpected same-ID diagnostic change in these differing records.

The 15 acceptances are observation cases from the reviewed owner classification: ib01, z11, borrowed storage unused/read/Look-pass/repeated observation, owned-local coexistence, nested generic return/failure and a published generic library/capsule observation. These admissions agree with the spec-derived distinction between borrowing a descriptor and owning final backing. The 3 changed internal outcomes are r5/t1/t4, whose transfer attempt correctly becomes the source diagnostic. The compare command's generic `FAIL compare: 88 case(s) differ` reports differences and is not treated as a pass; the classification above is the actual assessment.

The fixture named `source-free-generic` supplies separately published library/capsule coverage while sources remain available. No artifact-only or source-deleted qualification claim is made. The optional Copy-fact staging suggestion is deferred and is not a blocker or a measured regression.

Identity/comparison prerequisites in the original report are now satisfied for this unchanged production surface. The final combined corpus/smoke/architecture/cancellation/async/verifier/binding run, whole-store result and format check remain pending; this addendum does not claim results for those running checks.

## Final test-batch evidence

Inspected `final-tests.log`: 5,164 executed, 5,164 passed, zero skipped, exit 0; worktree-local test assembly and TRX `784e8ccd162549028f35f9b395b95c1b/k3nig_NULLPTRXDE_2026-10-05_17_23_19_net10.0.trx`. The writer reports the split as 3,504 corpus and 1,660 smoke/gate checks, including RuntimeCancellation 10, MirAsync 28, MirVerifier 124, BindingHir 44 and FactProducer 28. The log independently corroborates the total and no skips. No rerun was requested or performed. Whole-store and format results remain pending.

The `source-free-generic` matrix case uses separate library and application packages under the existing New-CasePackage owner with source available; coverage is separate-library/capsule, not artifact-only.

## Terminal clearance and documentation-only delta

CLEAR for this architecture/code-standards surface. Inspected terminal store report: candidate compiler `3e6ba4c59ed4e1c2`, 2,879 cases comprising 2,769 ok, 54 unsupported and 56 known-failure, with no other classes. Existing c03/u02/u03 exclusions remain explicitly visible. Inspected final format log: source and test Fantomas checks exit 0. The writer reports final ladder and diff check exit 0. Together with the independently classified comparison and 5,164 passing tests, the evidence prerequisites previously pending in this report are complete. No rerun or new implementation review was performed.

Documentation-only treeIdentity supplied by the writer: `af9cc228b26e9b0e6c6acbec4d8995450e2a2e09`. I rehashed all 10 rows in `roadmap/assessments/borrow-cleanup-001/verified-content.json`; zero production/test hash mismatches. Thus the settled implementation review carries to this documentary delta.

Inspected BORROW-CLEANUP-001 status/evidence, IS-BORROWED-OWNER-001 status and descriptor-observation clarification, the compact assessment README/report/comparison/filter/hash artifacts and structured capability-ledger delta. Only lang.borrow-core and lang.async-core rows change, each appending two executed evidence IDs; states remain validated and implemented respectively. The text distinguishes implemented-in-PR from landed, keeps owner review/merge pending, excludes alias joins, limits native claims to Windows and distinguishes actual pre-invocation/pending-caller cancellation from the callee pending-Yield plan's MIR-only coverage. The separate published generic library/capsule test is correctly described with sources available, without artifact-only qualification.

No new blocker in this documentation delta. The optional body-level Copy-query staging suggestion remains deferred without a measured performance defect. This final clearance covers the assigned architecture, spec-alignment, strategic-maintainability and test-adequacy review; it grants no merge or main push.
