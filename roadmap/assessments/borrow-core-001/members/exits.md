# BORROW-CORE-001 member EXITS: completion matrix

Member EXITS of [BORROW-CORE-001](../../../slices/BORROW-CORE-001.md) owns T2.8–T2.12,
including [SCRATCH-CLAIM-CONTAINER-ESCAPE-001](../../../slices/SCRATCH-CLAIM-CONTAINER-ESCAPE-001.md).
Branch `slice/borrow-core-exits-001`, base `ef13ad251`, merged with the soundness bundle tip `ffe430cce` (BP-R94) at `b4c614a45`: no conflicts (the branch held only these two documents). Design: [exits-design.md](exits-design.md).
Every row is `open` until an executed test names it; designed is not implemented.

## Re-anchor on `ffe430cce` (plan §8 census refresh; first anchored on `ef13ad251`)

| Cited site (spec, `2d5e2a3b`) | Owner on `ffe430cce` | Claim still holds? |
| --- | --- | --- |
| `BorrowSolve.fs` ~415 resume policy | `BorrowSolve.relationInput` (`:374` before T2.8); T2.8 names it `BorrowSolve.productionResumePolicy`; consumed by `Relations.solve` (`Relations.fs:1003`) | yes; no other production constructor |
| `runtime.buk` ~12 | `lib/Std.Runtime/src/runtime.buk:12`, guard `:135` in `RuntimeConfig.Create` | yes |
| `BorrowSolve.collectSharedClaims` ~250-337 | same function `:250`, called from `MirBorrow.fs:306` | yes (per-local last-store-wins `addSharedClaim`) |
| `BorrowIssue` backing binding ~1794-1806 | `BorrowIssue.issueCompilerKnownLoans` | yes |
| `BorrowAccesses.withPlannedPoints`; `MirReclaimPlan` | `BorrowAccesses.fs:2497`; only defer executions and reclaims are planned | yes |
| `MirSummaryScheduler.fs` ~1281-1291 | `witnessedAccesses` (`:1028`), registration arm `:1294-1295` | yes: place-cleanup registrations add no summary access |
| `BorrowAccesses.fs` ~1841-1891 | `addInstructionAccesses` `MirStoreField` arm `:1876` | yes |
| `BorrowAccesses.fs` ~530-543 | `loanUses` (`:501`) carrier-reach guard | yes |
| Census C19/C20/C21 | no `claim/C19` row (claims register: REFUTED); `claim/C20/place-cleanup-summary` open, unresolved; no C21 row (register: VERIFIED dormant) | T2.9 pins only; T2.10 resolve |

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
| T2.12 | C33 SCRATCH-CLAIM-CONTAINER-ESCAPE-001 | delivered by the soundness bundle (C33 plus BP-R89–R93 hardening) | [integration record](../../borrow-soundness-integration-001/integration-record.md); not redone here | delivered (soundness bundle) |
| EV1 | Verdict parity | corpus and matrix-sample verdicts identical to `ffe430cce` (T2.12 flips already in the base; T2.9/T2.10 only if they repair) | corpus category, matrix sample (heavy wrapper) | open |
| EV2 | Determinism | job-count parity BUK_JOBS 1/2/8 on the new cases | parity run | open |
| EV3 | Work | numeric policy: mirWork delta, if any, reported with attribution | numeric-policy run | open |
| EV4 | Gate | `Slice=architecture` and `check` pass | TRX counted with `trx-summary` | open |
