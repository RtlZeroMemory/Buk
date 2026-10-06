# CALLABLE-THUNK-LINK-001: link closure thunks from independent packages

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (LLVM callable lowering and package linkage) |
| Depends on | INFER-MATCH-TUPLE-JOIN-001, INFER-CALL-ANCHOR-001 and its required array-discovery remainder (pending owner below); CALLABLE-RESULT-BACKING-001, BORROW-FIX-ROUND-001 and BOX-TAKE-PAYLOAD-001 landed; strict harness restored |
| Unblocks | closure literals in a library and its consumer |
| Decisions | BA18 requires the existing OOS-01 exception to be explicitly scheduled before closeout |
| Profile | stdlib-core |
| Status | queued after tuple-join, call-anchor and array discovery, before REVIEW-TIERS-001 |

INFER-ARRAY-DISCOVERY-001 is the required remainder whose unchanged specification
is preserved in the held INFER-CALL-ANCHOR-001 branch at
`399688f2796e1f042dbbf43400b5e213800a162f`. This is a pending specification
reference, not a claim that the remainder has landed.

## Problem and owner

The permanent `tests/borrow-matrix/t1/closure-in-both-packages/` case
expects exit 42 but links two definitions of `buk_callable_1` and reports
LNK006. This is [OOS-01](../assessments/borrow-backlog-2026-09.md#out-of-borrow-scope),
an existing exception to the borrow round, not a completed fix.

Trace thunk declarations, references and linkage through
`src/Buk.Backend.Llvm/LlvmCallables.fs` and the existing LLVM symbol owners.
Apply the same ownership rule to invocation adapters and cleanup thunks.
Reuse the existing package identity or local-linkage mechanism as appropriate;
do not change callable-type identity or borrowing rules.

## Acceptance and publication

- The original two-package matrix case builds and returns 42. Remove its
  `known-failure` mark only after that result is executed on the candidate.
- Permanent tests cover a consumer with two independently compiled libraries
  containing closures, and a source-free library consumer. Each callable must
  invoke its own body; cleanup-bearing closures must clean up exactly once.
- Existing native callable, projection and callable-cleanup tests pass, along
  with the full matrix store. Record any other existing failure explicitly.
- Use the restored strict process: `check`, tier-C reviews, `validate` with
  the matching S3 receipt, and `land -Rebase`. Close OOS-01 only after its
  permanent case passes on landed `main`.
