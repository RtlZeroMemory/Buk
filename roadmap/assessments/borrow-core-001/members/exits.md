# BORROW-CORE-001 member EXITS: completion matrix

Member EXITS of [BORROW-CORE-001](../../../slices/BORROW-CORE-001.md) owns T2.8–T2.12,
including [SCRATCH-CLAIM-CONTAINER-ESCAPE-001](../../../slices/SCRATCH-CLAIM-CONTAINER-ESCAPE-001.md).
Branch `slice/borrow-core-exits-001`, base `ef13ad251`. Design: [exits-design.md](exits-design.md).
Every row is `open` until an executed test names it; designed is not implemented.

## Re-anchor on `ef13ad251` (plan §8 census refresh)

| Cited site (spec, `2d5e2a3b`) | Owner on `ef13ad251` | Moved? | Claim still holds? |
| --- | --- | --- | --- |
| `BorrowSolve.fs` ~415 resume policy | `BorrowSolve` raw-input assembly, line 415 `SuspensionResumePolicy = SameExecutionContextSameNativeThread`; consumed by `Relations` (`Relations.fs:998`) | no (file unchanged) | yes; no other production constructor of the policy |
| `runtime.buk` ~12 | `lib/Std.Runtime/src/runtime.buk:12` `MaximumSupportedWorkers: usize = 1`, enforced at `:135` (`UnsupportedWorkerCount`) | no | yes |
| `BorrowSolve.collectSharedClaims` ~250-337 | same function, `BorrowSolve.fs:250`, called from `MirBorrow.fs:306` | no | yes (per-local last-store-wins `addSharedClaim`) |
| `BorrowIssue` backing binding ~1794-1806 | `BorrowIssue.issueCompilerKnownLoans` (`retainedBackingByLocal`, `sharedLoanBackings`) | no (file unchanged) | yes |
| `BorrowAccesses.withPlannedPoints`; `MirReclaimPlan` | `BorrowAccesses.fs:2462`, `MirFacts.withPlannedPoints:664`, `MirReclaimPlan.plannedEvents`/`plannedInstructions` | no | yes: only defer executions and reclaims are planned; cancellation snapshots are not |
| `MirSummaryScheduler.fs` ~1281-1291 | `MirSummaryScheduler.witnessedAccesses` (from `:1021`), place-cleanup arm now `:1287-1288` | **moved** (+6 lines, PERF) | yes: `MirStatic/Intrinsic/CallablePlaceCleanup` registrations contribute no summary access |
| `BorrowAccesses.fs` ~1841-1891 | `BorrowAccesses.addInstructionAccesses` `MirStoreField` arm | no | yes |
| `BorrowAccesses.fs` ~530-543 | `BorrowAccesses.loanUses` carrier-reach guard (`carrierReaches`) | no | yes |
| C33 owner (stub: carried loans in containers, `BorrowRecovery`) | not yet localized; candidates in the design note | n/a | acceptance verified by Sprint 1 T1.4 (c3 ordinary run `0xC0000005`; c1 oracle 125 + marker) |

## Rows

| Row | Item | DONE WHEN | Test / acceptance | State |
| --- | --- | --- | --- | --- |
| T2.8a | Production resume policy has one named owner | the policy BorrowSolve passes is one internal binding the test can read (no behavior change) | `BorrowRelationTests` asserts the production value is `SameExecutionContextSameNativeThread` | open |
| T2.8b | Tripwire on `MaximumSupportedWorkers` | test passes at `MaximumSupportedWorkers = 1` with the enforcing `workers > MaximumSupportedWorkers` guard present | tripwire test over the parsed `lib/Std.Runtime/src/runtime.buk` | open |
| T2.8c | Tripwire is sensitive | the same check fails on a fixture text raising the bound to 2 (and on a fixture without the guard) | negative fixture rows in the same test | open |
| T2.8d | Documentation | `compiler/borrow-solver.md` states the dormant assumption and that derivation belongs to the multi-worker async sprint | doc diff; `check` truth/links | open |
| T2.9a | Census check for a claim-loss false rejection | the Sprint 1 census (INT tip at GO) is searched and the result recorded with row ids | sprint record line naming the census tree | open |
| T2.9b | Repair (only if a row exists) | the row flips to accepted and its unsafe twin stays SEM202; producer repaired, not the solver | corpus run + fail twin | open (conditional) |
| T2.9c | Adversarial pins (two-allocation CE1 shape) | a reassigned `Shared` local's view across two allocations is pinned (unsafe SEM202; valid neighbour accepted, native 42 under the T1.4 oracle) | corpus fail + run cases, matrix mirrors | open |
| T2.9d | Documentation | `compiler/borrow-solver.md` records per-local claim identity, why it is sound today (co-issued SharedLoan) and why no repair | doc diff | open |
| T2.10a | C20 witness attempt | a program with a reachable cancel edge whose place cleanup writes a place overlapping a live structured child's loan is constructed, or the attempt is recorded with phase facts | focused production-experiment test | open |
| T2.10b | C20 cannot-target proof (if no witness) | the proof that a place cleanup cannot target a non-Take parameter place (or a place a live child holds) is pinned by an executed test over every place-cleanup producer | MIR-level pin test + corpus negative/positive | open |
| T2.10c | C20 repair (if witness) | cancellation snapshot executions become planned points and place cleanups' accesses enter summaries; witness rejected | witness fail case; summary test | open (conditional) |
| T2.10d | C20 census disposition | `claim/C20/place-cleanup-summary` closed by T2.10b or T2.10c evidence; otherwise an explicit carry with REPAIR/NEW verdict, owner and bounded follow-up (blocks qualification) | census/matrix record | open |
| T2.11a | Reaching-definition argument | argument for field-carrier reassignment without kills is in `compiler/borrow-solver.md` | doc diff | open |
| T2.11b | Adversarial reassignment pins | pins (field carrier reassigned while old loan live, reassigned in a loop, on one branch, through MutView) pass with SEM202 on the unsafe and acceptance on the valid twins | corpus fail/run + matrix mirrors | open |
| T2.11c | Carrier kills (only if a pin fails) | path-keyed carrier kills land and every pin passes | same pins | open (conditional) |
| T2.12a | Localize the C33 owner | the dropped fact (relation of `Next`, `Collect`, `Step`/`AddItem` retention, or the return scan) is named from executed phase facts | design note update | open |
| T2.12b | c1 and c3 rejected | both are SEM351 at the owning mechanism; no `Collect` special case | `fail/memory-safety` corpus cases + matrix mirrors | open |
| T2.12c | General neighbours rejected | user struct, Box, Option, generic carrier and Weak neighbours of the container shape are SEM351 | corpus fail cases | open |
| T2.12d | Valid neighbours stay accepted | claim kept inside the region; `g10b-collect-shared-claim-valid`, `g10b-loop-shared-claim-valid` and outer-storage neighbours accepted and run 42 | corpus run cases (native, oracle) | open |
| T2.12e | Existing escapes unchanged | `g10-scratch-claim-direct-escape` and the generic-`Next` escape (p6) stay SEM351 | corpus | open |
| T2.12f | T1.4 control | scratch-escape control caught by the oracle before the fix and rejected at compile time after it | oracle test row before/after | open |
| T2.12g | Census and stub | `claim/C33/c1`, `c3`, `read-through-control` closed by executed SEM351 regressions; stub marked landed; Std rewrite must-pass note | census/matrix, stub | open |
| EV1 | Verdict parity | corpus and matrix-sample verdicts identical apart from T2.12 (and T2.9/T2.10 if they repair) | corpus category, matrix sample (heavy wrapper) | open |
| EV2 | Determinism | job-count parity BUK_JOBS 1/2/8 on the new cases | parity run | open |
| EV3 | Work | numeric policy: mirWork delta, if any, reported with attribution | numeric-policy run | open |
| EV4 | Gate | `Slice=architecture` and `check` pass | TRX counted with `trx-summary` | open |
