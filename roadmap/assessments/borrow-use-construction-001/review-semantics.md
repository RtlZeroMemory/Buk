# BORROW-USE-CONSTRUCTION-001 — settled semantic review

Reviewer: GPT-6.1 Sol, agent /root/use_semantics_review, 2026-10-06.
Base: 50b2396920a1473db36e40fa15c11174cfd71b37.
Final reviewed head: a935cbe85707ee76079a0a50e244b5eb0818e8b1.
Final reviewed treeIdentity: 12d41fac431248eeb347f3eb716b6505437bac03.
Worktree: F:/Buk-worktrees/borrow-use-construction-001.
Final trackedContentDigest: 581827fd25c08e41c923e7771127df6cb18dfe1bb5a2f21afb9b7fb02760debf.
Final executed compilerSha256: 59468f2127e0afea9981702dfd21f84f7a5e34284f83e0b1c2b215dd8a2849cb.
Lenses independently applied: spec-alignment, strategic-maintainability, test-adequacy, semantic consistency/correctness, ownership architecture and Buk source ergonomics.

Verdict: CLEAR for the code and finite semantic surface. No unresolved semantic blocker or missing regression within this surface. Final store, assigned, subject, Copy, oracle and artifact strict comparisons pass with zero problems. Whole qualification remains refused: its 35 problem lines are the unchanged 33 historical failures and two lines for the same preserved g6a input migration. This report does not claim whole qualification or publication clearance. The initial report is preserved at F:/Buk-worktrees/borrow-use-construction-001-scratch/review-semantics-initial.md; this is the current report, retaining the initial analysis and bounded correction recheck, followed by final evidence-only settlement.

## Review method and finding dispositions

Read AGENTS/CONTEXT, the slice and Sol assignment/contract, canonical ownership/control/failure/source-ergonomics clauses, relevant BA3/BA4/BA9/BA10/BA12/BA18 and BF-G3/BF-G4A/BF-G3B4 decisions, relevant language/Std/compiler-architecture rows, all three standards and review policies. Independently inspected the original three source bodies, initial base-to-aefe45aa diff and source/HIR/MIR producer/consumer paths. The bounded correction review inspected aefe45aa..d9074011 and then d9074011..a935cbe8, with their immediately affected cases; it did not restart other surfaces or use other reviewers' conclusions.

Commands run were read-only git status/rev-parse/diff/show, rg, Get-Content/ConvertFrom-Json and Get-FileHash. HEAD/tree matched the final identity above and tracked status was clean. No compiler/native/harness execution, broad audit, full suite or triples were run by this reviewer. All probes were queued to the single writer; their saved outputs were then read independently. Writes were restricted to reports outside the worktree.

| Finding | Disposition | Evidence |
| --- | --- | --- |
| B1: observing MustDrop match subject rejected as retained result owner | Resolved | Exact-base owner/scalar/guard-subject permanent inputs reject SEM171 at 21:74; corrected source/HIR result-owner classifications ignore observations while independently verifying their evaluation. All three native counter fixtures pass142, trace22/count2 in the 92-check run. |
| B1 immediate Copy-component/claim composition | Resolved | Exact-base copy-field input rejects SEM171 at 21:74. Source uses the existing contextual Copy query and recursive creating-operation classification; HIR uses contextual dispositionCopyUnderWithFacts. The Copy+Retain product fixture passes142 and trace22/count2. |
| B2: allegedly missing HIR header label | Rejected with evidence | git show aefe45aa1ee3be131cad6138381e3b106de5c1dc:src/Buk.Semantics/Hir/HirExpressionVerification.fs starts with “// What this file is:”. My earlier read began at line index1 and omitted that line. The original finding was a reviewer read-range error. The improved descriptive second line is optional documentation, not a mandatory missing-label repair. |

Optional notes: none requiring follow-up within this slice.

## Canonical contract and shared mechanism

language/ownership.md:7-11 permits Look observation without transfer. Its :85-89 distinguishes transitive semantic obligations from backing reclamation; :114-124 arms use only after acquisition succeeds and transfers/disarms explicitly; :126-153 owns unarmed MustDrop/Panic and fallible-Take disposition. language/control-patterns.md:224-240 distinguishes observing patterns, consuming binding leaves and whole-subject transfer, selecting one arm and preserving cleanup at joins. language/failure.md:152-157 states that a failed initializer arms nothing, typed failure/Panic perform controlled LIFO cleanup, and Trap has no cleanup/recovery path. language/source-ergonomics.md:198-249 keeps match as ordinary value selection. These clauses admit fresh acquisition while observing an existing MustDrop owner; neither subject observation nor a copied scalar component reuses the returned resource.

BoundFlow.retainedOwnerLocals (Binding/BoundFlow.fs:595) is the sole source result-owner retention classifier used by BodyBinding's use initializer guard. It now receives the existing contextual isCopy query, prunes proven Copy components, recognizes the existing creating/consuming operations recursively, and reads only match arm results for result ownership. Match subjects and guards remain evaluated and independently checked; this is not an empty access/effect claim. The driver's old top-level operation list is deleted, so nested acquisition and direct acquisition have one source policy owner.

The latest delta replaces the three literal Shared/Weak acquisition patterns in BoundFlow with the existing BoundOperation.unaryEffect ClaimCount category. I independently read its exhaustive owner in SemanticModel.fs:810-879: ClaimCount maps exactly SharedRetain, SharedDowngrade and WeakUpgrade; SharedRelease and WeakRelease map Total. It therefore admits the same current shapes and keeps release distinct. Both gate baselines shrink (driver fact cases9 to8, literal operation occurrences13 to10); no verifier allowlist grows.

HirExpressionVerification.freshUseInitializer (:81) keeps an independent HIR shape admission check, uses dispositionCopyUnderWithFacts with context.CopyBoundTypes, and similarly composes aggregate components/arm results. Raw same-typed MustDrop aliases remain invalid. No new duplicated Copy/MustDrop table or loss of generic-bound context is introduced. The unchanged HIR ownership verifier still checks the actual subject, each guard and result, retirement/disarm identities, and cleanup joins (HirOwnershipVerification.fs:1102-1138, :1190-1224). A guard that conditionally disarms cleanup remains invalid. Source bindArmResult routes an actual active-use local result through ordinary explicit transfer admission, retaining pattern-owned results and existing field restrictions.

ConstructionBinding retains ordinary product/case/array completion and transfer-before-exit checks (:48-100). BodyState.bindUse (:720-740) allocates one SemanticContext cleanup identity after local/initializer admission. BodyState.transferStorageLocal (:374-383) retires the owner and attaches the exact disarm. HirLowering transports the existing BoundUse/transfer nodes. HIR cleanup admission checks initialization before registration and independently rejects active owner return escape (:1286-1309). MirLowering.fs:3762-3789 lowers acquisition first; a terminated initializer registers nothing, while successful result storage is immediately followed by cleanup registration before temporary retirement. No implicit disarm, cleanup pipeline, intrinsic, syntax wrapper, verifier-error translation, weakened proof or new primitive was added.

## Justification of every new acceptance

| Input/mode | Intended/observed result | Independent semantic justification |
| --- | --- | --- |
| nested-use-construction/source | 42 | Each Outer is a new product, with Copy N and a fresh MakeH result. Weak.Upgrade creates its own strong claim. Make's local Outer cleanup retires its nested Handle claim; the separately constructed return carries a separate obligation into the caller's use. |
| use-match-initializer/source | 142 | The true arm observes s and Retain creates a distinct claim. Successful selected acquisition precedes registration; return take r disarms that registration and transfers into Run's use. N42 and Weak live-before/dead-after parent release produce42+100+0. |
| match-false/source | 107 | Same law on the other finite branch, with N7 and unchanged liveness/disarm, giving7+100+0. |
| initializer-failure/source | 107 | prior is armed before the selected fail7; r does not exist and arms nothing. Controlled failure finalizes prior. Parent strong claim remains until explicit release, yielding7+100+0. No new failure relation is admitted. |
| generic-library/source | 149 | Copy-bound T adds no cleanup obligation. The template's concrete Handle alternatives are fresh and explicitly transferred; Read registers each owned result and finalizes it before the parent release. BA12 template checking and BF-G3 bounds remain intact;42+7+100+0=149. |
| generic-library/published artifact | 149 | Same contract through exported exact cleanup and an admitted generic capsule. Final actual consumer149 records sourceUnavailable=true and consumerImportReached=true on the final compiler, after producer source removal. |
| owner-subject/source | 142 | Wildcard only observes prior. MakeH creates a distinct result claim. prior remains armed and is finalized at Make exit; r transfers to Run and is finalized there. No subject disarm is implied. |
| scalar-subject/source | 142 | prior.N is a Copy observation, not retention of prior as result owner. Selected MakeH has the same separate claim/disarm/cleanup as owner-subject. |
| guard-subject/source | 142 | Subject and prior.N==1 guard only observe prior; both arm results are creating MakeH calls. Ordinary guard evaluation/retirement checks and cleanup joins remain active. |
| copy-field/source | 142 | N copies prior.N+41; S is a newly retained claim. Copy computation runs before the claim acquisition, so no fresh resource prefix crosses that checked operation. The product carries only its new obligation. prior and returned r are finalized separately, giving trace22/count2. |

The initial five source acceptances and artifact acceptance were recorded on compiler c3a80b975d88c829b2569373d19a2c1763c950652dea99a04d0ebce70f135434. The corrected focused fixtures observe the original nested/match/failure behaviors and four new source siblings at native42/107/142; the four new exact-base supplements use preserved compiler db74002374bae31608ffc73ca13ab3305839b649ef6845ec62840465caf8404e. Final strict comparisons independently refresh all of these on compiler59468f2127e0afea9981702dfd21f84f7a5e34284f83e0b1c2b215dd8a2849cb. Preserved original n10/p23 copies express the same first two shapes and retain their source provenance, rather than becoming separate semantic allowances. There are nine distinct newly admitted source cases and one artifact-mode admission.

Two diagnostic changes remain distinct from acceptances: wildcard-returns-use changes HIR047 to located SEM120 at16:79; nested-active-use changes HIR047 to SEM120 at16:100. The actual returned h is still armed and no transfer occurred, so explicit take advice is appropriate. Direct-active-use stays SEM120 at16:64. Existing explicit consuming-call arm and consuming binding-pattern neighbors stay native42. The HIR047 mutation still replaces two proper consuming-call arm operands with raw h and asserts exact active-cleanup-owner escape.

## Direct catch-handler diagnostic/oracle migration

The existing g6a input contains an armed a and the handler result a:
    use b = Shared[i32].Create(41 + a.Get()) catch { _ => a, };

SEM120 is the justified earlier source diagnostic. language/failure.md:87-99 explicitly makes catch handlers match arms and joins their result with the operand's success value. language/ownership.md:57-63 requires explicit take of a named non-Copy/MustDrop owner. BodyBinding:6089-6212 lowers those handlers through the ordinary match arm binder. Thus the actual violation is an unmarked transfer of the active owner at a, prior to the completed use initializer's freshness admission. No canonical clause requires SEM171 precedence. SEM120 provides the correct explicit take advice at corpus9:59 (matrix7:59), retaining independent use freshness and cleanup-state checks; it does not make the invalid program accepted or implicitly disarm a.

Both matrix/corpus oracles migrate171 to120, with corpus location9:59. Body text is unchanged. Preserved originals in .buk/reviews/borrow-use-construction-001/original-inputs/ have file SHA256 matrix300bdf4d9a45c5915b13bd7a9ad4a24388529aec9d75f77f18bb6638657684a2 and corpus0dad5fb8383dbffabceff160dcaf26f0ac21348d88f7c8c4f773e7f1ae39d139. New files have matrix5d21a475f18148a46cf5a95aec447b9193fe42e35ee45625c7e06a547e78463d and corpusb92622cc8f160bba6c229636a1f0ef750eca6b21a4c7adfa626349452ffb9b65.

The unchanged whole3221 snapshot retains old matrix inputSha25671d485a37501c09833e0c56c456bd9c5bf74b6acd6cb84b0227bd3ec169049ea, expected171, actual171, classok. New-header base-oracle-supplement independently uses the preserved exact base binary digestdb74002374bae31608ffc73ca13ab3305839b649ef6845ec62840465caf8404e: inputSha2569a585b2a8ecff4d71227e642ca6397df5071139d6dd34d0329df1c2cb9c05a65, expected120, actual171, classwrong-diagnostic. This deliberately visible baseline mismatch documents the oracle migration; the old snapshot is not relabeled. Final compare-oracle has one reviewed rejection171-to-rejection120 difference and passes. Final compare-whole deliberately preserves both “scope input/mode differs” and “input/mode differs” for that same g6a path; it refuses old/new input identity instead of rewriting baseline metadata. This is an additional direct shared arm-result path, not a new accepted shape.

## Test adequacy and evidence

Independently read exact base-whole3221 evidence (base commit, sourceChanges=false, digestdb7400...), the immutable permanent-ten CLI base/candidate snapshots and seven-difference comparison, original source/hash provenance, and initial genuine artifact snapshots/comparison. Original hashes match provenance: n10 550a348ff90c25de441dd11e30c423b41e0ae356545db38712c339ef2fe17dc1; p23 2cbc047554bbbca940ef04636dd1b8ae037390ab6950e5bca7644241649a744f; wildcard a60a78dbccba38a9a43bd0bea4a97ed0857fbbbf27ff41e3192a96a16f212101. The baseline includes copied originals and preserves its unresolved historic classes.

The latest claim-correction-focused.log records92 executed,92 passed,zero skipped, build0 warnings/errors. This includes same-typed raw product/match alias injection asserting HIR004 and raw active-return injection asserting HIR047; the match alias control now starts from an observing MustDrop subject and guard. Positive observation tests therefore cannot be cleared merely by rejecting their sources.

The native counter matrix retains original Shared/Weak liveness calculations, instruments exact Handle/Outer cleanup roles, and requires one allocation/one free with duplicate/foreign free detection. Two Outers/Handles require trace1212/count4; direct match/failure requires trace2/count1; the subject/Copy siblings require trace22/count2. Selected initializer Panic observes complete cleanup/backing balance at final reclaim before termination; a leaked claim or extra cleanup fails. Selected Trap must terminate and any unexpected Handle cleanup forces the distinct44 failure exit; it makes no reclaim promise. Existing prefix-before-call/Panic SEM173 checks remain in ResourceConstructionTests. Thus success, transfer, typed failure, controlled Panic and Trap's distinct boundary are covered without new failure, async, platform or precision semantics.

Final evidence-only settlement independently read final-execution-identity.json, final-whole/snapshot.json, final-artifact/snapshot.json, comparison-summary.json, each scope's comparison.json/dispositions.json, the final ladder and supporting check logs, and scratch/derive-comparisons.log. The snapshots identify head a935cbe8, sourceChanges=false and compiler59468f2 above. Every changed verdict has exactly one disposition whose before/after hashes match; every change is substantively justified by this review's canonical analysis, not inferred from the disposition's owner label.

| Strict comparison scope | Cases | Changed verdicts | Actual result |
| --- | ---: | ---: | --- |
| compare-store | 3033 | 0 | PASS, complete=true, problems0 |
| compare-assigned | 10 | 7 | PASS: five fresh source admissions and two internal-to-SEM120 transitions; problems0 |
| compare-subjects | 3 | 3 | PASS: observing owner/scalar/guard subjects each142; problems0 |
| compare-copy | 1 | 1 | PASS: Copy-component plus fresh claim142; problems0 |
| compare-oracle | 1 | 1 | PASS: g6a still rejected, diagnostic171 to120; problems0 |
| final-artifact | 1 | 1 | PASS: producer internal failure to actual source-free consumer149; problems0 |
| compare-whole | 3221 | 3 | FAILED, complete=false: the original nested42/match142/wildcardSEM120 differences are reviewed; problems35 remain visible |

The whole comparison's 33 historical qualification failures are unchanged:25 false-rejections,7 wrong-diagnostics and1 internal error at roadmap/assessments/borrow-backlog-2026-09-probes/i18-llvm-ownedarray-stringview-nostd.buk. The other two refusal lines name the single g6a input/oracle migration documented above. No new false acceptance, changed unreviewed verdict or baseline relabeling is shown in these exact finite comparisons. The final full3235 snapshot records3101 ok,60 unsupported,41 known-failure,25 false-rejection,7 wrong-diagnostic and1 internal-error; these counts are evidence of actual results, not a whole pass.

The final ladder logs build PASS,5800/5800 tests passed with zero skipped, store3048=2950 ok+57 unsupported+41 known-failure, and format PASS. Saved architecture checks pass, including46 rejection self-test cases; truth structure,10 tracked locks and scalar generation pass. The source-free final Probe.Lib artifact SHA256 is df07631f0d0857b51b67fa5199678459fb83f3333afa206162589ea3761556fb and consumer object SHA256 is405d36c58b011914a1811055b533df31b8a380ff327da6f3474850da35c1b45b. Native outcome149 is actual consumer-stage execution, not producer compilation or a source-path twin.

The ladder's subsequent raw git diff --check failed on22 blank-at-EOF lines in preserved original/derived input copies, as retained in final-diff.log. The writer reports a bounded check disabling only blank-at-EOF passed; final-diff-preserved-inputs.log is empty. This is separately recorded from the successful ladder and does not erase the raw failure or trim bytes that establish input provenance. No repository configuration was changed by this reviewer. This semantic report remains a finite review, not an S3 receipt or full qualification clearance.

## Exact standards acknowledgement

| Required path | Current SHA256 | Applied meaning |
| --- | --- | --- |
| development/fsharp-code-standards.md | 8a359aa0729ad6fe008be99343c5e3dcbcfce82f7286a3bc9271eff073ca722a | Shared producer/consumer repair, contextual facts/ID owners, independent admission, useful actual headers, typed source/invariant errors, bounded helpers, meaningful negative/outcome tests. No source policy list remains duplicated in the driver. |
| development/buk-code-standards.md | 2749ea2ecd4177902f1bc3ca181cbb3628ee6260da23a1c8dee7354f1df8f205 | Ordinary products/match, explicit actual Take, use for semantic obligations, Retain for a real extra claim, typed failure/catch for recovery; no ownership-erasing wrapper or source workaround. Preserved fixture Make/Wrap names are test originals, not new production constructor aliases. |
| development/buk-stdlib-code-standards.md | c9830aede3bc56750c8e1d2b73b373439a10c67981360050170f1fa765fcda30 | Resource cleanup versus backing reclaim, explicit storage/authority, actual source-free parity and no implicit duplication/finalization. Std/lib APIs and target sources are unedited; D5 Std numeric migration is not triggered by non-Std test oracle numbers. |

Hashes were reread on the frozen correction. No inference of clearance was taken from any other review report.
