# BORROW-CLEANUP-001 independent observable-evidence review

Reviewer: evidence_review. Base: 9b15c9dc5f7655daeb11007c2eaa299cfd072c07. Worktree: F:/Buk-worktrees/borrow-cleanup-001. Read-only review of the working diff, new cleanup matrix/corpus fixtures and execution records; no independent heavy execution.

## Status and blockers

No confirmed implementation/test blocker. Terminal clearance is recorded at the end of this report after inspecting the full comparison and final execution records; earlier progress notes remain as evidence chronology. The initial named-outcomes report predates expectation/mark correction and is not final evidence; controls.log's 5/7 result is superseded for the malformed fixture by verifier-gate3.log, not silently treated as passing.

## Independently derived finite acceptance matrix

| Contract cell | Exact required observation | Inspected evidence |
| --- | --- | --- |
| Change replacement, normal | old tag1 released before body marker; tag2 caller-owned after callee; tag3 Take and tag4 local released in callee; continuation once; semantic cleanup once; terminal all allocations once | replacementSource, allocationOracle; repaired-runtime 2/2 |
| Change replacement, forced capacity cancellation | replacement/body reached once, continuation zero; tags1–4 each allocated once/released once; unknown/duplicate zero; registered Resource cleanup once | slots3/after0 source and repaired-runtime; base-runtime3 cancellation exits71 |
| True callee ownership | incoming tag3 and local tag4 live through await, then reclaimed on both paths | normal intermediate assertion plus terminal exact allocation oracle and MIR cancellation test |
| Both cancellation plans | Change root absent; Take and distinct local present; origins exactly match reclaims | MirAsyncTests iterates both Cancellation and InvokeCancellation on each point |
| Borrowed array/List, nested/generic normal and typed failure | observations42, releases zero while holder lives; terminal exactly one allocation/release per tag1/2; zero semantic cleanup | borrowedSource two variants, controls5 passing include native observations; final broad rerun pending |
| Borrowed binding storage observations | used/unused, view/direct Look, repeated read, local holder, match, separate owned local | cleanup matrix24 ok/3 excluded; focused corpus29/29 |
| Untaken held token | in-place Look write exits42; nested/direct/let-rebound Take and aggregate/field/tuple storage reject located SEM207 | BindingHir exact ID/range/message; cleanup corpus negative fixtures and r5/t1/t4 |
| Storage move/invalidation negatives | cannot return/Take/store borrowed payload; overwrite live holder remains SEM202 | cleanup negative cases plus existing g4b live-write controls, full comparison pending |
| Malformed ownership boundary | owned transfer into borrowed alias rejects MIR056; transfer out rejects MIR032 | injected=true assertion and Pipeline.tryAdmitUnchecked; verifier-gate3 30/30 |
| Excluded alias joins / match-result | c03/u02/u03 and small1 remain marked, no claim closed | cleanup report 3 known failures; full comparison pending |

The native allocation oracle uses a monotonic 16-aligned backing buffer, so pointer reuse cannot conflate identities. Every tracked allocation (including tag0 Runtime allocations) must have exactly one release; tagged owner identities must occur exactly once. Unknown frees are counted. Duplicate frees terminate immediately, before continuation can obscure their origin. Base exit71 checks tag2, body=1, after=0 and old-tag1 release=1, establishing the pre-edit defect after actual replacement. It is not merely an early capacity failure. The Resource counter tests semantic cleanup separately from backing release; borrowed observation explicitly expects zero semantic cleanup.

Cancellation reachability must remain stated narrowly: capacity failure natively executes Swap's pre-invocation cancellation at Yield and its callers' pending invocation plans. Swap's pending Yield plan is structural MIR coverage, not a natively executed pending Yield claim. The normal source additionally asserts tag2 remains unreleased at caller continuation and tags3/4 already released. Terminal totals catch leaks and duplicate ownership even when normal intermediate assertions do not execute on cancellation.

## Three mandatory lenses

Spec-alignment: ownership.md states Change is an exclusive loan without transfer, Take owns after entry, StorageReclaim is separate from MustDrop cleanup, and cancellation drains pending work before cleanup. BA10/OD2b prohibit untaken held-token transfer; BF-G4A preserves complete owner transfer. The matrix derives from these laws, rather than current compiler acceptance. ib01 observation exit42 is semantically justified, while r5/t1/t4 Take remain SEM207. Full newly accepted program list is still required by BORROW-FIX-ROUND hard rule1.

Strategic-maintainability: producer marks borrowed bindings in PatternBinding/BodyBinding; MirCleanupVerification supplies one borrowed-local classification and rejects mixed owned stores at admission; MirTransforms filters final ownership availability before cancellation planning; MirFlowVerification excludes actual borrowed locals from final backing obligations. No test-only production intrinsic, weaker transfer admission or second cleanup route was introduced in the inspected diff. The C interposer is isolated native test instrumentation, required to measure release identity without introducing application ownership bypasses. Reclaim helper extraction holds the original ordering/semantic-cleanup separation.

Test-adequacy: counter assertions prevent pass-for-wrong-reason outcomes (premature callee free, no replacement, no cancellation, continuation after failed demand, leak, duplicate release, or conflated semantic cleanup). Native runtime execution supplements plan inspection. Malformed tests assert injection occurred and use phase admission, not only helper output. SEM207 tests require located diagnostics. Controlled typed failure and generic/nested storage are included. Broad outcomes and preserved live-write rejections are pending verification. No clearance inferred from another reviewer.

## Standards acknowledgement

- F:/Buk-worktrees/borrow-cleanup-001/development/fsharp-code-standards.md SHA256 8A359AA0729AD6FE008BE99343C5E3DCBCFCE82F7286A3BC9271EFF073CA722A: applicable to compiler/F# tests, phase ownership, malformed admission and exact behavioral assertions.
- F:/Buk-worktrees/borrow-cleanup-001/development/buk-code-standards.md SHA256 2749EA2ECD4177902F1BC3CA181CBB3628EE6260DA23A1C8DEE7354F1DF8F205: applicable to embedded/test Buk; ordinary borrowed views, explicit Take/Change and allocator destinations retained; unsafe instrumentation is scoped to measurement.
- F:/Buk-worktrees/borrow-cleanup-001/development/buk-stdlib-code-standards.md SHA256 C9830AEDE3BC56750C8E1D2B73B373439A10C67981360050170F1FA765FCDA30: no production Std edits, so Std public API/numeric policy is not triggered. Test-only sentinel/tag literals are outside Std numeric policy.

Read AGENTS/CONTEXT, assigned spec, Sol PR contract, fix-round hard rules, ownership/borrowing/async owners, relevant ledgers/architecture, review-language policy and greenfield rules. Reviewed independently under all three lenses.

## Optional findings

manifest.md retains initial runtime hypothesis/current-failure and running-base wording; refresh this review brief before PR publication so it describes completed evidence and the pre-invocation/pending boundary precisely. This is documentation accuracy, not an additional compiler repair or review round.

## Independent snapshot comparison (completed)

Read base-snapshot/snapshot.json (3036), base-supplement/snapshot.json (27 preserved-base compiler runs), and candidate-snapshot/snapshot.json (3063). Candidate compiler SHA256: 3e6ba4c59ed4e1c24bc4773d1396ab85edc23d4107267a0ee48f3b9b5ddfe4e8. All IDs have baseline entries. There are exactly 18 outcome transitions: 15 internal-to-accepted, all exit42, and three internal-to-rejected. No accepted outcome/exit changed; existing SEM202 live-write controls retain their rejection. Candidate totals:1180 accepted,1864 rejected,19 internal; remaining internal outcomes require preserved marked-classification accounting rather than being called green without qualification.

Every new acceptance justification:

- ib01-is-borrowed-owner: observes a Look holder's payload through AsSpan; ownership remains with holder, so SEM207 is not warranted.
- generic-nested-failure: generic nested borrowed array/List observations and typed failure do not transfer their payloads.
- generic-nested-return: same generic borrowed observations on normal return preserve holder ownership.
- n29-look-holder-is-with-owned-local: borrowed alias and separate true local owner retain distinct reclaim duties.
- source-free-generic: generic/module observation calls read(value) with Look; no owning transfer. This directory is source-present module/capsule coverage, not artifact-only evidence.
- w1-look-param-is-owner-asspan: reading a view from borrowed parameter payload does not transfer storage.
- w3-look-param-is-owner-unused: unused borrowed payload owes no callee reclaim.
- y3-look-holder-is-list-unused: unused List alias leaves backing with holder.
- y4-look-holder-is-list-asspan: List AsSpan observation retains backing owner.
- z1-look-holder-is-owner-unused: unused field payload is borrowed, not a fresh owner.
- z2-look-holder-is-owner-look-pass: passing payload by Look preserves owner.
- z3-look-holder-is-owner-asspan: deriving/read-only span preserves owner.
- z4-look-holder-is-owner-asspan-let: local span keeps loan and does not own/reclaim backing.
- z7-look-holder-is-owner-count: repeated reads keep one borrowed payload and one holder owner.
- g4b/z11-look-param-field-is-asspan: compiler-known member observation through borrowed field payload is allowed by BA10 and ownership law.

The three new rejections are g4b/r5, t1 and t4. They transfer an untaken borrowed held token; located SEM207 replaces internal MIR032. No supported observation is lost.

Full record comparison classification: comparison-full.log/changed-records.json contain 88 differences, not only the18 outcome transitions. Independently normalized and compared rejected records:66 changes are exactly the SEM207 wording substitution, with IDs, positions, related notes and other diagnostics unchanged. Four cleanup rejected neighbors c04/c06/c11/c17 change former SEM202/SEM351 to located SEM207 because borrowed held-token transfer is rejected at its binder producer; these stay rejected and are justified by the same BA10 transfer restriction. Together15+3+66+4 account for all 88. Native base/compiler provenance is digest30ea6b49cafc8028 versus candidate3e6ba4c59ed4e1c2; the base supplement sourceChanges flag records working source status while executing copied base assemblies, not a rebuilt candidate compiler. Reviewed worktree treeIdentity61719802c7bf3dc3c10f7c500eb155a52cf24a80.

This completes the acceptance/diagnostic guardrail review. Broad execution clearance remains pending final-tests/final-store/final-format records. Source-present published generic/module tests establish capsule coverage only; no source-hidden artifact-only claim is cleared.

## Final execution update

Inspected final-tests.log and the named TRX directly:5164 executed/passed, zero failed/skipped. The final filter covers the whole corpus plus required smoke, architecture/fact-producer gates and slice-specific classes. The worktree assembly path is exact. Whole-store/format terminal records remain pending.

Packaging precision: tools/borrow-matrix.ps1 New-CasePackage `source-free` arm creates separate Probe.Lib library and consuming app packages with a path dependency; library source remains available. Thus matrix source-free-generic is published-library/capsule coverage, not source-hidden artifact-only proof. Its corpus published-generic twin is one executable package. No artifact-only claim is made.

## Terminal clearance

CLEAR within assigned tests/observable-outcomes surface on reviewed tree 61719802c7bf3dc3c10f7c500eb155a52cf24a80 and candidate compiler 3e6ba4c59ed4e1c24bc4773d1396ab85edc23d4107267a0ee48f3b9b5ddfe4e8. This supersedes all earlier pending-evidence statuses. No confirmed blockers; all 15 new acceptances and all 88 record changes independently classified above.

Directly inspected final-store.log, report.md/results.json: 2879 cases, 2769 ok, 54 unsupported, 56 known-failure; no wrong-code, stale-known-failure or new internal/tool class. Remaining exclusions/marks are visible and unchanged against exact baseline comparison; this is bounded slice clearance, not closure of those findings. final-tests.log/TRX prove 5164/5164 including 3504 corpus and 1660 other required tests, zero skipped. final-format.log records Fantomas source/tests exit 0; read-only git diff --check also exited0. No reruns launched. Manifest now accurately states compiler identities, completed focused/comparison evidence and native/capsule scope; optional stale-manifest wording finding resolved.

Native runtime evidence clears actual normal and pre-invocation capacity-cancellation replacement with exact allocator identity/release and independent semantic-cleanup counters. Pending Swap Yield and source-hidden artifact-only imports remain explicitly unclaimed. No merge or next-slice clearance is implied.



## Documentation-only carry-over acknowledgement

Inspected the narrow documentation delta for documentary tree af9cc228b26e9b0e6c6acbec4d8995450e2a2e09: BORROW-CLEANUP-001 status/evidence, IS-BORROWED-OWNER-001 PR status/resolution, four appended capability evidence IDs (two borrow-core/two async-core, capability states unchanged), and assessment README with copies of reviews/comparison/filter/source hashes. These describe implemented-in-PR rather than landed behavior and accurately distinguish native pre-invocation cancellation, structural pending-plan coverage, and source-present published capsule coverage. Counts/identities/exclusions match inspected execution and classification. No production/test delta; evidence and terminal CLEAR carry over. No probes or implementation re-review performed or needed for this documentary change.
