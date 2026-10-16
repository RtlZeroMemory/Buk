# BORROW-SOUNDNESS-INTEGRATION-001: one integration branch for the soundness bundle

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow solver, retention and recovery owners, memory safety) |
| Depends on | [BORROW-BASELINE-001](BORROW-BASELINE-001.md) (landed) |
| Members | [SCRATCH-CLAIM-CONTAINER-ESCAPE-001](SCRATCH-CLAIM-CONTAINER-ESCAPE-001.md) (C33), [COINCIDENT-USE-LIVENESS-001](COINCIDENT-USE-LIVENESS-001.md) (C06), [FALLIBLE-JOIN-DISPOSITION-001](FALLIBLE-JOIN-DISPOSITION-001.md) (Join(a)), [LOOP-CALL-RESULT-ORIGINS-001](LOOP-CALL-RESULT-ORIGINS-001.md) |
| Unblocks | [BORROW-CORE-001](BORROW-CORE-001.md) (Sprint 2 integrates on top of the landed bundle) |
| Decisions | FN1; plan §8 pre-emption of confirmed soundness defects |
| Profile | stdlib-core |
| Status | in progress (integration) |

## Goal

Land the four pre-emptive soundness slices of the Final Borrow Checker programme as one
candidate, right after Sprint 1: one integration branch, one final Tier C review, one S3 and
one landing. Each member closes a confirmed accepted-unsound class (scratch claims escaping
into containers, coincident use and kill points, false Committed dispositions at fallible joins,
loop-carried call-result origins). Each member was reviewed and settled at Tier C on its own
branch.

## What the integration does

- Merges each settled member head with `git merge --no-ff`, in the order above, so every
  member head is an ancestor of the landing. Conflicts are resolved at their owners, keeping
  each member's semantics.
- Re-pins the Sprint 1 census source hashes once on the integrated tree with a recorded
  script, keeping every member's rows and adjudications.
- Checks the members' interactions on the shared retention and recovery owners: every
  member's corpus and matrix pins, the reviewers' soundness probe sets and a borrow-matrix
  store snapshot against origin/main. Every verdict move against main is executed on both
  compilers.
- Triages the era1 n9 program (List.AddReserved token consumed by `for x in take`) on the
  merged tree.

## Acceptance

- Every member's acceptance holds on the combined tree, with the dispositions of the member
  records.
- Each member's documented verdict moves reproduce against main; no undocumented move.
- The census ledger tests pass on the re-pinned census.
- One authorized full pre-check under `BUK_VERIFY=shadow-assert` and `check` pass; then one
  final review, one S3 and one landing.

## Record

The [integration record](../assessments/borrow-soundness-integration-001/integration-record.md)
owns the merge provenance, the conflict resolutions, the verdict-move table and the
pre-check evidence. The member records own their slices' detail.
