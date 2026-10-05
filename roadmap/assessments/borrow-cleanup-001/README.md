# BORROW-CLEANUP-001 evidence

Implemented in this PR; owner review and merge remain pending. The base is
`9b15c9dc5f7655daeb11007c2eaa299cfd072c07`. No main push, merge or next slice
was performed.

## Result and owning repair

The native counter oracle confirmed the cancellation defect on the built
base: after replacing a Change parameter, the callee reclaimed replacement
allocation tag 2 as if it owned the caller's slot. The duplicate detector
terminated with exit 71, which requires old allocation tag 1 released once,
replacement/body reached and continuation absent. The normal sibling passed.

Primitive reclaim selection now uses the existing borrowed-local classifier
when storage becomes available. Change replacement cleanup still releases the
old value; final replacement backing remains caller-owned. Genuine callee Take
and local allocations, registered semantic cleanup and rollback ordering retain
their independent obligations. Both cancellation-plan forms have MIR coverage.

Untaken held-token pattern bindings are marked borrowed at PatternBinding.
Borrowed storage aliases carry no final backing reclaim obligation. The
admission verifier rejects an owned allocation stored into such a whole-body
borrowed alias (MIR056), and invalid borrowed transfers still fail MIR032. No
verifier rule, immutable-fact owner or reuse boundary was relaxed.

## Executed acceptance

| Scenario | Observation |
| --- | --- |
| Change replacement, normal completion | Exit 42; old backing released at replacement, new backing live in caller after callee return, all four tagged allocations finally released exactly once |
| Change replacement, forced cancellation | Exit 42; replacement reached, continuation absent, every allocation released once, no unknown/duplicate release |
| Callee Take/local owner and Resource | Both distinct callee backings released once; semantic cleanup counted independently exactly once |
| Nested generic OwnedArray/List, return and typed failure | Callback reads actual value 42; aliases release no backing while holder lives; holder finally releases each backing once |
| g4b r5/t1/t4 | Located SEM207 replaces internal MIR032 |
| g4b z11 and historical ib01 | Observation executes with exit 42 |
| Held token used in place | c01 writes through the token and returns observed 42 |
| Borrowed/owned mixed state and invalid MIR transfer | MIR056 and MIR032 respectively; injections asserted and checked through real admission |
| Live holder invalidation | Existing SEM202 rejection retained |

Native cancellation reaches Swap's pre-invocation Yield snapshot and pending
callers during terminal drain. The Swap pending-Yield plan is checked by the
narrow MIR regression; that particular plan is not claimed as natively
executed. All native claims here are Windows claims.

The `cleanup/source-free-generic` matrix spelling makes a separate published
library and application with library source available. Its generic capsule
observation executes at 42. The corpus twin is a source-present multi-module
executable package. Neither result establishes artifact-only/source-hidden
import behavior.

## Final verification

| Check | Result |
| --- | --- |
| Release build | Passed, zero warnings/errors |
| Combined whole corpus, borrow smoke, ArchitectureGate and slice classes | 5164/5164 passed, zero skips; 3504 corpus and 1660 other tests |
| Slice classes within that batch | RuntimeCancellation 10, MirAsync 28, MirVerifier 124, BindingHir 44, FactProducerGate 28, all passed |
| Whole matrix store | 2879 cases: 2769 ok, 54 unsupported, 56 preserved known failures; zero unexpected/stale failures |
| Candidate snapshot and comparison | 3063 matched base IDs; all 88 differences classified |
| Format and diff checks | Passed; format -Check and git diff --check exit 0 |

The [final filter](final-filter.txt) adds RuntimeCancellation, MirAsync,
MirVerifier and BindingHir to the prescribed smoke owners. Commands used:

```powershell
pwsh ./tools/buk.ps1 build
pwsh C:/Users/k3nig/buk-wt/coord/borrow/heavy.ps1 pwsh ./tools/buk.ps1 test -Filter (Get-Content roadmap/assessments/borrow-cleanup-001/final-filter.txt -Raw).Trim()
pwsh C:/Users/k3nig/buk-wt/coord/borrow/heavy.ps1 pwsh ./tools/borrow-matrix.ps1 run -Path tests/borrow-matrix -Output .buk/reviews/borrow-cleanup-001/final-store
pwsh ./tools/borrow-matrix.ps1 snapshot -Path tests/borrow-matrix,roadmap/assessments/borrow-backlog-2026-09-probes,roadmap/assessments/borrow-re-review-2026-09-probes,roadmap/assessments/borrow-re-review-2026-09-astra-probes -Output .buk/reviews/borrow-cleanup-001/candidate-snapshot
pwsh ./tools/borrow-matrix.ps1 compare -Baseline .buk/reviews/borrow-cleanup-001/combined-base.json -Output .buk/reviews/borrow-cleanup-001/candidate-snapshot/snapshot.json
pwsh ./tools/buk.ps1 format -Check
git diff --check
```

Compare returns 1 because the intended 88 records differ; that exit is not
semantic clearance. All records were independently classified by all three
reviewers. The base snapshot has 3036 cases and the copied-base supplement 27;
their assembly digests match exactly. The supplement's `sourceChanges: true`
describes the checkout, not a rebuilt base binary.

| Identity | Value |
| --- | --- |
| Base compiler assembly digest | `30ea6b49cafc8028358d3f31212b1f94dbecf202af430f6955be5dc5e50408f2` |
| Candidate compiler assembly digest | `3e6ba4c59ed4e1c24bc4773d1396ab85edc23d4107267a0ee48f3b9b5ddfe4e8` |
| Reviewed implementation tree | `61719802c7bf3dc3c10f7c500eb155a52cf24a80` |
| Combined base snapshot SHA256 | `5d3d1c7266cd1b366b040c53e3372903a53e74f56c17c1060378c996141d482a` |
| Candidate snapshot SHA256 | `e1b3fca20cfe720c2654b30a645e385fb83ac01fa7e8dfe63734af329e419332` |

[Verified source/test hashes](verified-content.json) bind execution and review
to the implementation. Later slice-status, capability-evidence and report
additions are documentation only. Raw snapshots, native logs and the TRX are
retained in `F:/Buk-worktrees/borrow-cleanup-001/.buk/reviews/borrow-cleanup-001/`
and `.buk/test-results/784e8ccd162549028f35f9b395b95c1b/`.

## Complete comparison classification

[All 88 changed records](comparison.json) are accounted for:

- 15 internal-to-accepted observations, each executed at exit 42 and justified
  individually in the [semantic review](review-semantic.md).
- Three internal-to-SEM207: g4b r5/t1/t4 now reject invalid borrowed transfer at
  the binder producer.
- Four remaining rejections (cleanup c04/c06/c11/c17) change SEM202/SEM351 to
  located SEM207 for the same invalid transfer contract.
- 66 remaining rejections change only SEM207 wording from Look parameter to
  borrowed value; IDs, positions, related notes and other contents are equal.

No accepted program is lost, no accepted exit changes and no new internal/tool
error appears. Candidate snapshot totals are 1180 accepted, 1864 rejected and
19 preserved internal outcomes. Preserved findings are not counted as repaired.

## Independent reviews and ratchets

Three GPT-6.1 Sol agents independently applied spec-alignment,
strategic-maintainability and test-adequacy:

- [Semantic behavior and specification](review-semantic.md): CLEAR.
- [Architecture and code standards](review-architecture.md): CLEAR.
- [Tests and observable outcomes](review-evidence.md): CLEAR.

There are no unresolved confirmed blockers. Standard hashes, the inspected
surfaces and evidence limits are recorded in each report. Direct function
spans shrink: bindCondition 241 to 236, primitiveWithWork 1804 to 1770,
addReclaims 436 to 402. An obsolete oversized-block allowance is removed;
existing absence classifications are relocated without widening the gate.

Optional body-level Copy-query staging in primitiveWithWork is deferred; no
measured performance defect was reported. It is not a correctness blocker.

Excluded findings remain visible: small1's three match-result MIR032 cases;
INTERNAL1 c03/u02/u03 alias joins (BORROW-ALIASES-001); BA10 read-only precision;
whole-slot mutation through aliases; new failure relations; nested Box payload
support; diagnostic redesign. The three cleanup alias-join cases retain their
existing known-failure marks. No full suite or generated triples were run.

## Capability evidence IDs

- `BORROWCLEANUP001.borrowed-pattern-owner-windows`: nested/generic return and
  typed failure allocation oracle plus corpus/matrix observations.
- `BORROWCLEANUP001.located-token-transfer`: located SEM207 controls and named
  matrix cases; malformed MIR transfer remains rejected independently.
- `BORROWCLEANUP001.change-replacement-cancellation-windows`: actual forced
  pre-invocation cancellation, normal sibling, exact backing and cleanup counts.
- `BORROWCLEANUP001.both-cancellation-plans-mir`: independent pre-invocation and
  pending-invocation reclaim plans exclude Change and preserve Take/local owners.

The corresponding capability states are unchanged; these IDs record executed
evidence in this PR and do not mark the slice landed.
