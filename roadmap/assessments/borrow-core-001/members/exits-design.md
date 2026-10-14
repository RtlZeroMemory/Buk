# EXITS design note (T2.8–T2.12)

Base `ef13ad251`; Sprint 1 inputs read on `origin/slice/borrow-baseline-integration-001` (`4db75f56d`).
Re-anchoring is in [exits.md](exits.md); only `MirSummaryScheduler`'s place-cleanup arm moved (+6).

**Order at GO.** T2.12 first: Sprint 1 T1.4 already *demonstrated* C33 at runtime (original c3
ordinary run `0xC0000005`; c1 oracle exit 125 with the marker), so it is wrong code, not a suspicion.
Then T2.8 (small), T2.11 and T2.9 pins, then T2.10 (largest uncertainty).

**T2.12 C33 (SCRATCH-CLAIM-CONTAINER-ESCAPE-001).** Contract: `language/memory-allocation.md`
"scratch cannot escape", including retention into a longer-lived container. Data flow of c3:
`Shared.Create(in: temp)` → `Resources.Create(take state.Retain())` → `Step(change source, change items)`
→ `source.Next()` returns `Resource { State: self.State.Retain() }` → `AddItem(change items, take item)`
→ `return take items` out of the scratch block. The direct escape is SEM351 because
`BorrowRecovery.recoverAllocationBacking` follows `Retain` into its operand inside one body. Candidate
drop points, to be decided from executed phase facts (`explain`/facts dumps of c1/c3), never guessed:
1. `MirRelationInference` (`inferFrom`, `allocationFacts`/`readAllocationEntry`): `Next(change self)`
   may state an owned/independent result where it must state `BackedBy(result…State, [self.State])`
   (backing only, no loan of `self`, so `g10b-collect-shared-claim-valid` keeps no SEM125).
2. The Change-parameter retention inference (`retentionInputsAt`, `BackedBy(items, [source])` for
   `Step`, `BackedBy(items, [item])` for `AddItem`): a dropped transfer source there loses the chain.
3. `BorrowForwarding` retention into a local container (`storesLocalAllocation`, `RetentionCheck`)
   and `BorrowExports.scanLocalBacking` on the return: the container's received backing not scanned.
4. `BorrowIssue.issueCompilerKnownLoans` `retainedBackingByLocal` (per-local claim backing).
Fix the one owner the facts name; no `Collect` or container special case. c1 (generic `Collect`) and
c3 (hand loop) must both fall to it; the applicability probe (user struct, Box, Option, generic
carrier, Weak) only widens it. Verdict flips allowed: exactly these SEM351 rows (BP-R12 item 5).

**T2.8 tripwire.** Hoist the inline policy at `BorrowSolve.fs:415` into one internal binding
(`productionResumePolicy`); one-line edit next to SOLVER's T2.5 deletion — I keep it to that line.
Test in `BorrowRelationTests.fs` (existing affinity): assert the production policy, then parse
`lib/Std.Runtime/src/runtime.buk` with the compiler's own parser (not a regex) and require
`MaximumSupportedWorkers == 1` and the `workers > MaximumSupportedWorkers` guard; the same check over
fixture texts (bound 2; guard removed) must fail. No compiler↔Std.Runtime fact contract (rejected).

**T2.9 C19.** The census at `4db75f56d` has no claim-loss false-rejection row (C19 REFUTED in the
claims register; no `claim/C19` census row). Re-check at the GO base; if still none: pins only — the
two-allocation CE1 shape (reassigned `Shared` local, view of the first allocation used after the
second store: SEM202) plus a valid neighbour (native 42 under the oracle), and the per-local
identity argument in `compiler/borrow-solver.md`. `collectSharedClaims` untouched (no BorrowSolve
conflict with SOLVER).

**T2.10 C20.** Census `claim/C20/place-cleanup-summary` is unresolved; c20-static-field shows a
place cleanup *can* target a Take parameter (`holder` after `take holder.Value`). Plan:
(a) witness search: live structured child holding a loan overlapping a cancel-edge place cleanup's
write; (b) else a cannot-target proof by producer enumeration: place cleanups are registered only on
places the body owns (locals or Take parameters, whose summary is already `AccessTake`, a superset),
never on Look/Change parameter places (partial moves out of them are rejected earlier), and writes
through carried views stay covered by the carrier's exclusive loan, which conflicts with any child
loan at child start. The proof is pinned by an executed MIR test over every
`Mir*PlaceCleanup` registration in the corpus build plus negative corpus shapes;
(c) a witness ⇒ the spec's repair (cancellation snapshot executions as planned points through
`BorrowAccesses.withPlannedPoints`/`MirReclaimPlan`; place cleanups' accesses enter
`MirSummaryScheduler.witnessedAccesses`). If neither (a) nor (b) closes, explicit carry: verdict,
owner and bounded follow-up (QUESTION filed).

**T2.11 field carriers.** Document the reaching-definition argument (`addInstructionAccesses`
`MirStoreField`, `loanUses`/`carrierReaches`): a reassigned field carrier's old loans stay live only
while a reaching definition carries them. Pins: reassign while old view live (SEM202), reassign then
use only new (accepted), branch-only and loop reassign, through MutView. Kills only if a pin fails.

**Needs from others.** SOLVER: none beyond keeping `BorrowSolve.fs:415` region mergeable; if my fix
changes mirWork I report the delta (contract 2). FUZZ: c1/c3 shapes are good `borrow-program` seeds.
TOTAL-MIR: c20-take-callable-field is their MIR051 row; I do not touch it.

**Risks.** C33 fix may over-reject valid outer-storage claims (guarded by the g10b valid set and
matrix sample); recursion through generic `Collect` may need the template-application route; T2.10
may stay unresolved. **KILL:** two failed approaches on C33 → BLOCKED with data (it cannot be deferred);
any other verdict flip → BLOCKED with the case.

**Evidence.** Focused corpus (`fail/memory-safety`, `run/memory-safety`, new pins), `BorrowRelationTests`,
`Slice=architecture`, corpus verdict parity and matrix sample through the heavy wrapper, job parity
1/2/8 on new cases, numeric policy if work changes, native runs under the T1.4 oracle, `check`.
