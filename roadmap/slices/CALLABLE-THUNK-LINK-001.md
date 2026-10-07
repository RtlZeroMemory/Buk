# CALLABLE-THUNK-LINK-001: link closure thunks from independent packages

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (LLVM callable lowering and package linkage) |
| Depends on | CALLABLE-RESULT-BACKING-001 and INFER-MATCH-TUPLE-JOIN-001 landed as PR61/PR62; INFER-CALL-ANCHOR-001 including the absorbed INFER-ARRAY-DISCOVERY-001 contract landed as PR63 at `0cbfa430`; BORROW-FIX-ROUND-001 and BOX-TAKE-PAYLOAD-001 landed; strict harness restored |
| Unblocks | closure literals in a library and its consumer |
| Decisions | BA18 requires the existing OOS-01 exception to be explicitly scheduled before closeout |
| Profile | stdlib-core |
| Status | landed as PR64 at `a1a919b3` under delegated D07 no-rerun disposition; original landed-main case is `ok`, compile0/native42; OOS-01 closed on 7 October 2026 |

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

## Candidate ownership and evidence (7 October 2026)

Canonical owners are [callables](../../language/callables.md),
[package identity](../../language/modules-packages.md),
[projection](../../compiler/projection-interface.md) and
[ABI/layout](../../compiler/abi-layout.md). `LlvmModule` emits one unit;
`LlvmDeclarations` consumes the projection-owned public symbol map. Callable
invocation, initializer, cleanup and erased-interface dispatch helpers in
`LlvmCallables` are reached through descriptor pointers, including descriptors
passed through a published wrapper. No importer refers to their local names.
They therefore use the existing private-linkage policy, as the async named
function adapter already does. Public wrappers and genuine imported target
references retain their existing external symbols. No symbol mangling, semantic
identity, authority, lifetime or cleanup-plan changes are required.

The [candidate acceptance record](../assessments/callable-thunk-link-001/README.md)
owns the finite scenario matrix, executed outcomes and limitations. Historical
borrow qualification and OOS-01 reports retain their original dated conclusions.
The orchestrator executed the original permanent case on landed PR64 main:
`sourceChanges=false`, `ok`, compile exit 0 and native exit 42. The linked
assessment retains that actual report, closing OOS-01 under the explicitly
delegated D07 publication disposition; it claims no passing S3 receipt.
