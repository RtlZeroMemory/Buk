# WARM-BUILD-002: the remaining verification floor of a warm root compile

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (projection verification and codegen admission) |
| Depends on | WARM-BUILD-001 |
| Unblocks | warm builds of larger programs; the Era-1 5 s criterion with margin |
| Decisions | WB1, WB3; P2; OG1 |
| Profile | stdlib-core |
| Status | queued |

## Goal

Remove the verification work that WARM-BUILD-001 left because removing it
needs a proof, not a memo: the public semantic index re-verified inside every
distinct capsule verification, and the re-planned codegen unit.

## Why now

A warm-build trace of bsum after WARM-BUILD-001 (JIT, tiered PGO off, warm
scratch cache; thread-time samples of the build thread, 2,681 samples for the
whole run, about 5.4 s) attributes:

| Work | Samples | Share of the run |
| --- | --- | --- |
| root package compile (`querySourceFree`) | 2,000 | 75% |
| MIR verification (the five remaining verifications, borrow solves included) | 446 | 17% |
| LLVM emission | 412 | 15% |
| capsule verification (`verifySemanticIndex` inside `verifyCapsuleCore`) | 309 | 12% |
| binding | 262 | 10% |
| HIR verification | 184 | 7% |
| codegen planning and `Abi.admit` re-planning | about 120 | 4% |
| `RuntimePlan` identity strings formatted by reflection | 45 | 2% |
| `MirFlowVerification.functionFacts` (reachability and dominators by repeated `Map`/`Set` rebuilds; 10% of a 20,000-line build; rewritten over bitsets in WARM-BUILD-001's review round) | 45 | 2% |

The rest is spread thin; JIT warm-up is hidden inside every row (a cold build
runs the same root compile in about 2 s), and R2R-BUILD-001 addresses it.

## Scope

1. **Public index once per admission.** `ProjectionGenericVerify.verifyCapsule`
   verifies the combined index (the bundle's public declarations, applications,
   fixed arrays and conformances plus the capsule's private rows) with
   `verifySemanticIndex`, so every distinct capsule re-verifies the whole public
   index (32 distinct capsules in bsum). The public index is already verified
   at admission. Establish, check by check (identity, relation, declaration,
   application, fixed-array, specialization, cyclic structural type,
   conformance), which results of public rows cannot change when private rows
   and the capsule's additional types and callables are added, and verify only
   the checks and rows that can. The first reported problem, its message, and
   every work bound (the specialization budget is global today) must stay
   exactly as a full verification reports them; the proof goes in the code and
   in `compiler/projection-interface.md`.
2. **A planned codegen unit is admitted where it is planned.**
   `Abi.planForLoaderProfile` returns a `CodegenUnit` that the backend admits by
   re-planning and comparing (`Abi.admit`). The planner constructs the sealed
   `VerifiedCodegenUnit` directly; `Abi.admit` stays the verifier for a unit
   that did not come from the planner (hostile tests keep their coverage).
3. **Hot-path cleanups the profile shows**, each with its own measurement:
   the identity strings in `RuntimePlan` built without reflection only if every
   identity stays byte-identical, and whatever the compile-scale programs
   (COMPILE-SCALE-001) show next at 20,000 lines. The ranked list in the
   [compile-scale assessment](../assessments/compile-scale-2026-09-26.md#6-ranked-structural-fixes)
   routes ranks 1, 3, 4, 5, 7 and 8 here until the owner rules on a
   consolidated optimization slice. Those ranks are:
   - per-program `verifyBoundaryExports` maps;
   - one type-reachability product per MIR program;
   - lazy HIR/MIR/LLVM text dumps;
   - reflection-free union names;
   - binding candidate indexes;
   - arrays instead of persistent maps in per-function verification.

## Out of scope

Weakening any verifier. The loan-certificate redesign (VERIFY-CONSOLIDATE-001
item 1).

## Acceptance

| Case | Expected |
| --- | --- |
| hostile capsule tests | every existing forged-capsule test rejects with the same code and message; new tests forge a private row that conflicts with a public row for each check family |
| warm bsum | the capsule-verification and codegen-admission rows fall by at least half, interleaved 3x on scratch caches |
| every change | byte-identical objects, executables and `.bki` sections; identical diagnostics |

## Documents and ledgers to update

`compiler/projection-interface.md` (which capsule checks run per capsule),
`compiler/llvm-backend.md` or the codegen owner (admission of planned units),
the decision log.
