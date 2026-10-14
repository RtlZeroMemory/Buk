# COINCIDENT-USE-LIVENESS-001 record

Slice [specification](../../slices/COINCIDENT-USE-LIVENESS-001.md). Pre-empts the Final Borrow
Checker programme per plan §8 (ruling BP-R32). Writer: SOLVER. Branch
`slice/coincident-use-liveness-001`, created at `ef13ad251`, with the Sprint 1 integration
branch merged at `5886b4a5c` (`origin/slice/borrow-baseline-integration-001` at `0dd24fc24`).
Every build used `NuGetAudit=false` for that command only (BP-R19 interim, disclosed); none is
final evidence.

## Source finding

REV-BB-SOLVER round 1:
- F1 (P1): a production use-after-free.
- F2 (P1): census row `claim/C05/T2b` mislabelled as a control.

The probes are kept under
`F:/Buk/.buk/product-workers/borrow-baseline-001/reviewers/rev-bb-solver/` (`l4`, `l5`, `l6`,
`raw.fsx`, `c06.fsx`). Copies and new probes (`p1`–`p4`) live in the ignored `.buk/repro/`.

## The repair

One point is one instruction. At a point, a loan's uses come first, then the point's kill,
then the point's own accesses. The rule is stated in `compiler/borrow-solver.md` under
"Coincident points".

- `Relations.solve`, loan liveness: a kill stops the backward walk from the uses only where it
  is not itself a use of the loan. A kill point stays out of the live set, and the forward walk
  still stops there. Change reservations are unchanged (C07).
- `Relations.solve`, witness search (`nearestUseAmong`): an ordinary loan's use at a kill point
  can be the witness; a reservation's cannot.
- `BorrowAccesses.loanUses`: at a point that also kills the loan, the solver input keeps only
  the read of the stored local's old value (`usesBeforeKill`, as in `s = Pass(s)`). A store
  kill means the stored local alone held the loan (`addStoreKills`), so that read is the only
  possible use before the kill. Access generation still reads every point use, so a MutView
  field store keeps its backing access.

The first form of the repair made every use at a kill point a use before the kill. It also
kept the kill point live. Corpus parity then flipped 17 sound loop cases (TRX
`187c19d9`, 4815/4832):
- with the kill point live, a store over a carrier conflicted with the loan it ends;
- a field store's implicit use, and an iterator `Next` reading a supporting carrier, kept the
  previous trip's loan live across the backedge.

The final form passes them all.

## Evidence

The before-fix rows ran on base `5886b4a5c`. The after-fix rows ran on commit `05e2191e1`
(sources equal to the READY commit).
The base-check row ran on the base sources rebuilt at that commit, restored afterwards.

| Item | Before the fix | After the fix |
| --- | --- | --- |
| l4 (`s = Pass(s)`) | build 0; native 42; oracle `0xDDDDDDDD` | SEM202 at the three `list.Add` (9:5, 10:5, 11:5), as l5/l6 |
| p4 (loop form) | build 0; native 42; oracle `0xDDDDDDDD` | SEM202 at `list.Add` (11:9) |
| l5, l6 twins | SEM202 ×3 | SEM202 ×3 (unchanged) |
| p3 (copy carrier) | SEM202 ×3 | SEM202 ×3 (unchanged) |
| p1, p2 (Change argument with the view) | not run on base | SEM125 (call authority) |
| Raw theory `a loan used at its own kill point ...` | `use-at-kill`, `no-access` failed (TRX `15ec10ab`) | 5/5 |
| C06 raw pin | old pin: loan never live | loan live at its issue; write at the coincident point accepted |
| C05 `killAtWrite` twin | accepted | accepted; the authority is now live from issue to the write and is used there (see below) |
| Focused selection (BorrowRelation, DenseParity, BorrowBaselineProduction, `borrow-solver/` corpus) | 4 of 9 new tests failed (`evidence/before-fix.trx`) | 186/186 (`evidence/focused-after.trx`) |
| Corpus-wide (all slices) | 4829 cases on the base | 4834/4834, 16 shard classes (TRX `59e9d2e7`, sha256 `f5bfb7e9216d416d…`, kept in `.buk/test-results`) |
| Borrow-matrix sample (base seed `5886b4a5c`; fails on false-rejection, wrong-diagnostic, wrong-code, internal-error, twin-mismatch) | — | 4/4 shards (`evidence/matrix-sample-after.trx`, TRX `5ab74ed6`) |
| Std grants; bsum, Rift, Weave grant builds | — | all pass |
| `Slice=architecture` | — | 192/192 (`evidence/architecture-after.trx`) |
| DenseParity | — | relations/4 and 89 moved (recorded delta), corpus rows unchanged |
| WireClosureParityTests (T3.13 exe hashes) | fails on the base sources too (`evidence/wire-closure-base.trx`, 2/2 sampled cases) | fails the same way; a pre-existing Sprint 1 golden gap (t3-13 was not in the BP-R8 recapture), not this slice's |

**C05 `killAtWrite`.** The authority loan is used and killed at the write-through point. Under
the corrected liveness it is live from its issue up to the write, and its use there is the
write through its own carrier. BORROW-CORE-001 T2.2 states that such a use authorizes the
write. So this twin is not the dead-authority shape, and no T2.2 case (a) arises. The
dead-alias twin (the authority's last use before the write) is unchanged and stays T2.2's.

**DenseParity.** 14 of the 100 historical seeds have an ordinary loan used at its own kill
point: 4, 19, 22, 45, 57, 58, 62, 66, 68, 78, 83, 85, 89 and 96. Only relations/4 and
relations/89 moved, in both `t3-7.json` and `t4-4.json`; the old hashes are in each file's
`#coincident-use-liveness` note. A seed without such a use cannot move, because the solver
change only affects kills that are also uses.

## Flip list

| Program | Base | After | Disposition |
| --- | --- | --- | --- |
| l4 / `fail/borrow-solver/coincident-use-kill-reallocation` | accepted, oracle UAF | SEM202 | the defect's own shape |
| p4 / `fail/borrow-solver/coincident-use-kill-loop` | accepted, oracle UAF | SEM202 | the defect's own shape |

Corpus, matrix sample and dogfood: no other flip.
