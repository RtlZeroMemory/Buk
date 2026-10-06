# BORROW-USE-CONSTRUCTION-001 — independent semantic review

Reviewer: GPT-6.1 Sol, agent /root/use_semantics_review. Review date: 2026-10-06.
Reviewed base: 50b2396920a1473db36e40fa15c11174cfd71b37.
Reviewed head: aefe45aa1ee3be131cad6138381e3b106de5c1dc.
Reviewed treeIdentity: 3f9cd5a9bc8d81196ab57dfd909f25c46712fbd6.
Worktree: F:/Buk-worktrees/borrow-use-construction-001.
Required lenses independently applied: spec-alignment, strategic-maintainability, test-adequacy. Additional coverage: semantic consistency/correctness, ownership architecture, Buk source ergonomics.

Verdict on this identity: changes explain the recorded assigned outcomes, but the fresh-acquisition mechanism remains incomplete for an observing MustDrop match subject. Required standards banner correction also remains. The writer is already correcting these; this report is not clearance of the later modified tree.

## Read-only method and evidence limits

I read AGENTS.md, CONTEXT.md, the slice spec, the specific Sol assignment and adjacent sol-pr-contract.md; canonical ownership/control/failure/source-ergonomics clauses; relevant BA3/BA4/BA9/BA10/BA12/BA18 and BF-G3/BF-G4A/BF-G3B4 decisions; language, Std and compiler architecture ledger entries; source standards and neutral review policy; the exact base-to-head diff; and the original three source bodies at their preserved paths. The original SHA256 values match provenance.json: n10 550a348ff90c25de441dd11e30c423b41e0ae356545db38712c339ef2fe17dc1, p23 2cbc047554bbbca940ef04636dd1b8ae037390ab6950e5bca7644241649a744f, wildcard a60a78dbccba38a9a43bd0bea4a97ed0857fbbbf27ff41e3192a96a16f212101.

Commands were read-only git status/rev-parse/diff, rg searches, Get-Content/ConvertFrom-Json and Get-FileHash. No compiler, native program, harness test, broad audit, suite or triple generation was executed by this reviewer. Focused executions were queued to the single writer and their saved results inspected independently. My sole write is this report outside the worktree. The initial tracked tree was clean and HEAD/tree matched the identity above; subsequent writer changes are outside this initial review identity.

Inspected saved evidence:
- base-whole/snapshot.json: 3221 inputs, exact base binary digest db74002374bae31608ffc73ca13ab3305839b649ef6845ec62840465caf8404e; commit is the specified PR57 base with sourceChanges=false. Classes: 3084 ok, 60 unsupported, 41 known failures, 25 false rejections, seven wrong diagnostics, four internal errors including the copied original three.
- base-assigned/snapshot.json: the same preserved compiler digest, permanent ten inputs through CLI; seven internal errors and three correct verdicts.
- candidate-assigned/snapshot.json: candidate compiler digest c3a80b975d88c829b2569373d19a2c1763c950652dea99a04d0ebce70f135434, ten correct verdicts. comparison.json has seven differences and no comparison problems; passed=false because dispositions have not yet certified those differences, not a claim of final qualification.
- base-artifact/candidate-artifact snapshots and comparison: genuine published generic producer failure becomes consumer acceptance149. Candidate records sourceUnavailable=true and consumerImportReached=true, with Probe.Lib artifact cd59737342e527b41a9b906a897769d345aa9bd79629ac7b8b02761598ca303e and consumer object 405d36c58b011914a1811055b533df31b8a380ff327da6f3474850da35c1b45b.
- focused-correction-2.log: 78 non-native checks passed, four native fixture setup failures retained. native-correction.log then passes the corrected four counter fixtures. This is bounded evidence, not a passed full candidate corpus/whole comparison. Final candidate ladder remained pending at review dispatch.

## Blockers

### B1 [P1] Match observation is incorrectly classified as returned owner reuse

Locations on reviewed tree:
- src/Buk.Semantics/Binding/BoundFlow.fs:628-635, retainedOwnerLocals.
- src/Buk.Semantics/Binding/BodyBinding.fs:9980 and :10155-10158, use initializer retention/SEM171.
- src/Buk.Semantics/Hir/HirExpressionVerification.fs:103-105, freshUseInitializer match subject guard.

The immediate valid sibling is:
    use prior = MakeH(1, s);
    use r = match prior { _ => MakeH(42, s), };
    return take r;
A scalar subject sibling replaces prior with prior.N. The subject only observes prior; the selected arm acquires a separate Handle/Shared claim. Expected: accepted native142, with prior finalized at Make exit, returned r remaining live until its receiving owner is finalized, no implicit disarm of prior.

Actual: the writer's preserved base and candidate probes both reject SEM171 at pkg/src/main.buk:21:74. Read F:/Buk-worktrees/borrow-use-construction-001-scratch/subject-base/snapshot.json and subject-candidate/snapshot.json, cases owner-subject.buk and scalar-subject.buk. Source freshness collects prior from the subject into the returned-owner candidates. Correcting this source producer alone would still encounter HIR004 because the new independent freshness helper also requires the subject to contain no MustDrop local.

Contract: language/ownership.md:7-11 defines Look observation without transfer; :85-89 separates obligation from storage and :114-124 permits acquisition before registration and explicit transfer afterward. language/control-patterns.md:224-240 makes wildcard observation different from consuming bindings, selects only one arm, and preserves cleanup at joins. language/source-ergonomics.md:198-224 names match as ordinary value selection. None makes observing an already armed MustDrop owner into reuse of the result owner. Existing HirOwnershipVerification.fs:1190-1224 separately visits subject, guards, selected-result cleanup and joins, so observation is not permission to drop a cleanup invariant.

Repair owner: result-owner retention in BoundFlow plus independent HIR acquisition shape admission, preserving all actual subject/guard evaluation, argument, alias, transfer and cleanup checks. Add permanent positive subject/scalar-observation cases and preserve the raw-owner-arm mutation control. A fresh product that copies prior.N into a scalar component is another immediate composition probe queued to the writer; its result was not yet available when this report was written, so it is not reported as an additional confirmed finding.

### B2 [P2] Edited HIR verifier does not have its required first header label

Location: src/Buk.Semantics/Hir/HirExpressionVerification.fs:1. It starts with “// The HirExpressionVerification typed body checker.”, then What it does and Why and how; What this file is is missing. development/fsharp-code-standards.md:32-60 requires the three explicit labels in every edited compiler file and a useful module overview. BodyBinding's header already complies. Restore the label and retain an accurate ownership/admission description. This is a source standards correction; it creates no runtime retest need by itself.

## Spec alignment and justification of every recorded acceptance

These are justified from the canonical contract, independently of the verdicts:

| Newly accepted input/mode | Recorded result | Semantic reason |
| --- | --- | --- |
| nested-use-construction.buk/source | 42 | Outer product contains Copy N and a separately created Handle. MakeH acquires a fresh strong claim through Weak.Upgrade; it does not alias the borrowed Weak input. Make's local Outer use is finalized at Make exit. The returned separately constructed Outer carries its own Handle and gets one receiving cleanup registration. Both nested cleanup obligations are explicit and backing survives the claims. |
| use-match-initializer.buk/source | 142 | Boolean match chooses one creating MakeH arm; s is observed and Retain creates a distinct strong claim. use r arms only after the selected result exists. return take r retires/disarms that registration and moves the owner into Run's use. N=42, Weak is live before releasing s and dead after, giving 42+100+0. |
| match-false.buk/source | 107 | Same invariant on the other finite branch. The selected false arm produces N=7, with identical claim/disarm and Weak liveness, giving 7+100+0. |
| initializer-failure.buk/source | 107 | prior is already armed. The selected false arm fails7 before r exists, so r arms nothing; prior is finalized during controlled failure. The caller observes its still-live s, then releases it; Weak fails afterward, giving 7+100+0. This does not grant a new failure relation. |
| generic-library/source | 149 | Copy-bounded tag T adds no cleanup obligation. The template uses concrete Handle/Shared cleanup, fresh alternatives and explicit take. Read transfers each result into use own. Both results are released before the parent strong owner is released; 42+7+100+0=149. BA12 checks the template and BF-G3's unbounded-MustDrop issue is not exercised. |
| generic-library/published-artifact | 149 | Same template/cleanup contract reaches the actual source-free consumer after producer source removal. Exported exact cleanup and admitted generic capsule transport preserve ownership; the saved execution metadata confirms consumer import, so this is not merely a successful producer build. |

The two internal-to-source transitions are separate from acceptances:
- wildcard-returns-use.buk: HIR047 becomes located SEM120 at 16:79.
- nested-active-use.buk: HIR047 becomes located SEM120 at 16:100.
The arm result is the active h itself and no consuming transfer occurred. Routing it through ordinary transfer reports explicit take advice. The unchanged direct-active-use remains SEM120 at 16:64. The malformed-HIR mutation in ResourceConstructionTests replaces two properly consuming call-arm operands with raw h and still asserts exact HIR047 active cleanup owner escapes return. Thus source diagnosis does not translate arbitrary HIR errors or certify their absence.

Existing explicit-arm-take and whole-match-transfer both retain native42 before/after. The former calls Transfer(take h), disarming h before successful call entry; the latter is an already accepted consuming binding-pattern owner transfer. The new activeUse arm guard is confined to an actual active use local and preserves the existing pattern-owned result path. No new semantics for unarmed locals, partial fields, nested storage or failure relations are assumed.

## Strategic maintainability and producer/consumer trace

ConstructionBinding.fs:48-100 owns ordinary case/product/array shape completion and transfer-before-exit admission; it is unchanged. BodyBinding binds each component through ordinary storage transfer, binds match results once through bindArmResult and joins availability/ArmedUses. BodyState.fs:720-740 admits the use local and allocates one SemanticContext cleanup ID. BodyState.fs:374-383 retires explicit transfer and attaches its exact disarm. HirLowering.fs:321-322 transports this same BoundUse/transfer state without an alternate route.

HirExpressionVerification independently checks origin, type, cleanup target and acquisition ownership. Expanding its aggregate compositions is appropriate when components acquire fresh owners, while raw owner aliases remain invalid; the added product/match mutation test starts from verified HIR and injects same-typed raw seed rather than relying on a type mismatch. The subject exclusion is the incompleteness named B1.

HirOwnershipVerification.fs:1102-1138 enforces exact disarm identities; :1286-1309 checks initializer before registering cleanup and rejects active owner escape after transfer processing. MirLowering.fs:3762-3789 lowers the initializer first; a terminated action block registers nothing; successful result storage is immediately followed by MirRegisterCleanup before statement temporaries end. Thus cleanup and backing reclamation have distinct owners and successful acquisition precedes registration. No new primitive, duplicated cleanup pipeline, source-spelling intrinsic, verifier-error translation, cache ownership or weakened phase witness was introduced.

## Test adequacy and boundaries

The finite matrix has good coverage for the original nested product, both Boolean match branches, explicit returned transfer, wildcard/nested/direct invalid escape, typed failure during initialization, and genuine generic artifact transport. The counter test instruments exact Handle and Outer cleanup roles, keeps original liveness computations, waits until OriginalMain has returned, and requires one allocation/one free with duplicate/foreign free detection. Expected traces are 1212 with four cleanups for the two Outers/Handles and 2 with one Handle cleanup for each direct match/failure case. This supports the claimed exactly-once cleanup/backing observation beyond exit codes.

The raw product/match aliases independently retain HIR004; raw active return arms independently retain HIR047. Existing ResourceConstructionTests:463-486 retain SEM173 for fresh storage prefixes before later calls/controlled exits. Existing broader Panic/Trap cleanup evidence is in the validated resource ledger; this report does not claim newly executed Panic/cancellation/Trap traces for this slice. Those mechanisms are not changed by the diff. No async/new-platform claim, full-suite claim or numeric path-correlation precision claim is made.

Missing permanent subject/scalar-observation matrix cells exposed B1; those must join the positive acquisition/negative alias cells before completion. The full final corpus/borrow/architecture/comparison evidence must be inspected on the corrected candidate identity before publication. Historical unresolved baseline classes must remain visible.

## Standards acknowledgement

| Exact required repository path | Current SHA256 | Applied meaning |
| --- | --- | --- |
| development/fsharp-code-standards.md | 8a359aa0729ad6fe008be99343c5e3dcbcfce82f7286a3bc9271eff073ca722a | Shared owner repair, typed source/invariant separation, semantic IDs and phase admission, useful maintainer headers, focused malformed-input/observable outcome tests; B1 and B2 identified above. |
| development/buk-code-standards.md | 2749ea2ecd4177902f1bc3ca181cbb3628ee6260da23a1c8dee7354f1df8f205 | Ordinary products/match, explicit take at real transfers, use for semantic obligations, Retain for a real new Shared claim, typed failure/catch for actual recovery, no ownership-erasing ceremony or source workaround. Fixture MakeH/Wrap names are test originals, not new production constructor aliases. |
| development/buk-stdlib-code-standards.md | c9830aede3bc56750c8e1d2b73b373439a10c67981360050170f1fa765fcda30 | Cleanup/resource/backing distinction, explicit allocator/authority, source-free parity, no implicit Clone/Shared or hidden finalization. lib/ and production Std APIs are unedited, so D5 Std numeric constant migration and target-source migration are not triggered by non-Std test oracles42/107/142/149. |

Optional notes: no additional confirmed semantic or source-ergonomics finding in the assigned surface. The report is independent of other reviewers' reports.
