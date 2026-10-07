# REVIEW-TIERS-001 assessment — 7 October 2026

Base: `0cbfa430f99d99785c2aa35963a9ba7008d99e4f` (PR63). One writer owns
`F:/Buk-worktrees/review-tiers-001` and one PR. The parallel assignment gives
semantic repairs to other workers. This branch owns review classification,
report admission, harness fixtures and policy guidance only.

## Finite finding-to-owner manifest

| Requirement | Production owner | Evidence owner |
| --- | --- | --- |
| RT1 highest risk floor, mixed tools, safe/unsafe Std | `Get-ReviewTier`, `Get-ReviewChangeSources`, `Get-EffectiveReviewTier` in `tools/harness-state.ps1` | `Test-ReviewRiskFixture`, `Test-ReviewFixture` |
| Published-base isolation and self-lowering refusal | `Get-BaseReviewTier`, `Invoke-IsolatedReviewTier` | isolated-base/rollout and existing shadow/redefinition fixtures |
| One final A/B reviewer, three C reviewers/surfaces, optional preliminary evidence | `Read-ReviewEvidence` | admission/refusal/hash mutation fixtures |
| Current policy, context, agent/skill instructions | `development/slice-review-policy.md` and named guides | truth, agent self-tests and independent reviews |

## Decisions and conservative boundaries

RT1 is ratified process; RT2 records routine implementation granularity. No new
semantic primitive, compiler repair or parallel harness owner is added. Existing
published-base protection, receipts, truth, locking and W4 remain. Paths and
content facts come from the exact candidate tree, never an author's exemption.

A mixed script becomes A only when an ordinal comparison proves its complete
text outside uniquely named top-level non-gate definitions unchanged. Added/
deleted/renamed definitions, dispatch, parameters, mode changes and parse errors
stay C. `Assert-CleanTarget` stays C because publication also calls it. Unknown
tools stay C; standalone compile-scale/generate-scale measurement scripts are A.

MIR and mixed ownership-bearing binder/type/trust owners stay C. Ordinary binder
features and diagnostics are B. Byte-identical evidence cannot lower a critical
owner. Safe Std requires before/after whole-file absence of unsafe/trust markers;
comments/strings count conservatively. Std manifests/locks stay C for authority,
native and imported graphs. Ordinary package/source/tool README files are A.
Missing facts cannot establish a safe-Std or non-gate exemption.

C requires three reviewer names and distinct `surface` strings. Existing C
attestations lacking surfaces need genuine current acknowledgements. A/B reports
without surface fields retain their snapshot shape. Supplied pre-review evidence
remains hash-bound. Standards, individual/collective lenses, paths, identities,
zero unresolved findings, authentic receipts and execution truth stay enforced.

## Execution and publication state

Implementation-active; `harness-test` passed (exit 0) on 7 October. The complete
log is `.buk/reviews/review-tiers-001/harness-test-r4.log`; it includes RT1
classification/admission, identity/TRX/numeric-policy, publication/rebase/train,
S3-slot and architecture fixtures. `check` passed (exit 0): Release build with zero warnings/errors, architecture
gate tests, current locks/scalars and diff-check. Independent review and final
integration/S3 remain pending. Logs and
reports are retained under ignored `.buk/reviews/review-tiers-001/`.
The first self-test caught an edit-script encoding error in existing Unicode
fixtures; original text was restored. The next run reached S3-slot fixtures and
stopped on a PowerShell child-spawn permission error. Neither failed run is a pass. A subsequent mode-fixture failure was corrected
using the existing private Git-tree helper; the corrected complete run passed. Earlier
automatic approval denials and the direct human permission grant are retained
privately. Final `foundation` S3 waits for orchestrator-directed upstream
integration. This worker does not merge or start a successor. Language/Std
capability and executed evidence claims are unchanged.
