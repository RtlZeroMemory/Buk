# REVIEW-TIERS-001: reviewer counts follow risk

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | C (harness gate code: the tier computation and the review-report check) |
| Depends on | none |
| Unblocks | faster landings for every later slice below tier C |
| Decisions | RT1 (owner, 2026-09-26), W4, P1 |
| Profile | foundation |
| Status | implemented; PR64 integrated; exact-tree reviews and foundation receipt required before orchestrator publication |

## Goal

The number of reviewers follows the risk of what changed (RT1). Three reviewers
on distinct surfaces stay for the code where errors are silent and costly.
Ordinary compiler work, safe Std code, measurement tooling and documents get
one reviewer.

## Why now

In wave 3 every slice that touched `tools/` or the compiler needed three
reviewers, including measurement-only work (COMPILE-SCALE-001) whose errors are
visible and cheap to catch. The owner agreed that this wastes time. The same
wave showed why tier C must stay for core code: three distinct surfaces each
found different P1 bugs in MEMORY-SAFETY-001.

## Rule (RT1)

- **Tier C (three reviewers, distinct surfaces):**
  - language semantics;
  - borrow and ownership;
  - compiler verifiers;
  - `.bki`, trust and cache keys;
  - ABI and LLVM;
  - unsafe Std;
  - harness gate code: `validate`, `land`, receipts, grants, `truth`,
    `doctor`, `train` and `identity`.
- **Tier B (one reviewer, no mandatory pre-review):**
  - ordinary compiler features and fixes;
  - safe Std code;
  - diagnostics;
  - performance refactors proven byte-identical by a differential test.
- **Tier A (one reviewer):**
  - documents and the roadmap;
  - tests only;
  - measurement and benchmark tooling;
  - harness commands that are not gates: `measure`, `scale`, `clean` and
    `help`.
- The harness keeps computing a floor from the changed paths, made
  finer-grained. A coordinator may raise the tier, never lower it. The
  two-round cap and the W4 split stay.

## Scope

- The tier computation in `tools/` and its self-tests (`harness-test`), with a
  path table fine enough for the rule above. For example, `tools/compile-scale.ps1` and
  `tools/generate-scale.ps1` are tier A, while `tools/buk.ps1`'s gate functions
  are tier C.
- The review-report check accepts one reviewer for tiers A and B.
- The documents: `development/slice-review-policy.md`, `AGENTS.md`,
  `CLAUDE.md`, `CONTEXT.md`, the `buk-review` skill and the `buk-lane-writer`
  agent.

## Acceptance

| Case | Expected |
| --- | --- |
| A change only to `roadmap/` or ordinary Markdown outside canonical semantics and controlling gate policies | floor A; one reviewer accepted |
| A change to `language/*.md` or `std/*.md` | floor C |
| A change to a measurement tool | floor A |
| A change to an ordinary binder feature file | floor B; one reviewer accepted, no pre-review required |
| A change to `MirBorrow`, a verifier, `.bki` projection, the cache key, LLVM lowering, or unsafe Std | floor C; three distinct surfaces required |
| A change to a `tools/buk.ps1` gate function | floor C |
| A mixed change | the highest floor of its paths |
| A review report below the floor | refused by `validate` |
| A coordinator-raised tier | accepted; a lowered one is refused |

## Implementation ownership

The [dated assessment](../assessments/review-tiers-001/README.md) records the
finite owner manifest, classifier granularity, conservative cases and evidence.
RT2 records the implementation choices. This gate slice is C against its
published base and lands alone through the normal receipt workflow.
