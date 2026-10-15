# COINCIDENT-USE-LIVENESS-001 record

Slice [specification](../../slices/COINCIDENT-USE-LIVENESS-001.md). Pre-empts the Final Borrow
Checker programme per plan §8 (ruling BP-R32). Writer: SOLVER (round 1), C06-FIX1 (round 2). Branch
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
- `BorrowAccesses.loanUses`: at a point that also kills the loan, the uses before the kill are
  the instruction's value operands, through any carrier of the loan (`usesBeforeKill`), for
  every kill kind (`lifetimeKills`). Only the implicit use (a field store's target local, a
  reclaim's backing) follows the kill. Access generation still reads every point use, so a
  MutView field store keeps its backing access. (Round 2, ruling BP-R44; round 1 kept only the
  stored local's old-value read, review F1.)
- `Relations.solve`, access check: a write through a carrier holding a live exclusive authority
  that an authenticated `DisjointLoans` fact proves disjoint from a live loan does not conflict
  with it (round 2, ruling BP-R47). The coincident rule keeps a partition cursor's remainder
  live up to the next `Next` that reads it; the write through an earlier item lands in the
  item's part.

The first form of the repair made every use at a kill point a use before the kill. It also
kept the kill point live. Corpus parity then flipped 17 sound loop cases (TRX
`187c19d9`, 4815/4832):
- with the kill point live, a store over a carrier conflicted with the loan it ends;
- a field store's implicit use, and an iterator `Next` reading a supporting carrier, kept the
  previous trip's loan live across the backedge.

The round-1 form passed them all by keeping only the stored local's old-value read at a kill
point. Review round 1 (REV-LIVENESS, F1) showed that this narrowing left field-store,
method-receiver and copy-carrier shapes accepted with an oracle use-after-free (f1, f6, f8).

## Round 2 (rulings BP-R44, BP-R45, BP-R47)

- **F1.** The uses before a kill are all value operands, through any carrier of the loan. f1,
  f6 and f8 are now SEM202 at the conflicting `list.Add`. Two of the 17 cases came back:
  `run/memory-safety/partition-next-items-across-trips` and
  `run/borrow-fix-g4b2b2b/g4b2b2b-ownedarray-mut-loop-after-next`. The cause is not a
  supporting carrier attributed to the item loan. It is the cursor's own remainder loan (carrier
  `it`), which `it.Next()` really reads at the point where the partition kills it and issues it
  again. With that read counted, the remainder is live while the program writes through an
  earlier item, and the base accepted these cases only because kill-first liveness dropped that
  read. The item and the remainder are already proven disjoint (`partitionNext` publishes
  `DisjointLoans`). The loan-against-loan check already honours that fact, but the
  write-through access check did not. The access check now honours it, under the conditions in
  `compiler/borrow-solver.md` ("Disjoint sibling authority"). No read is dropped.
- **f9 → LOOP-CALL-RESULT-ORIGINS-001 (BP-R45).** f9 (`let v = Pass(s)` in a loop) is not a
  coincident-point defect. The call result `v` never receives the list loans that `s` carries
  around the backedge. The same gap accepts f9c, which has no coincident point (native 89,
  oracle `0xDDDDDE0C`). It is handed over with f9, f9b and f9c, and is outside this slice's
  acceptance.
- **c1.** Its second SEM202 (`'n' is changed here while 's' ... is still live`, 19:9) is not
  new: the base sources give both diagnostics as well. The closure's capture of `n` reaches `s`
  through the call result.
- **F2.** The parameter is now `lifetimeKills`, and the comment and the spec Scope bullet
  state the corrected premise.
- **F3 (BP-R47).** The order at a point is: issues, then uses, then the kill, then the point's
  own accesses. A loan issued and killed at one point is live nowhere. Pinned by the raw theory
  `an issue at its own kill point precedes the kill`. With the issue at p2, live is [] and there
  are no errors, matching the reviewer's probe. With the issue at p0, the write at p1
  conflicts.

## Round 2 follow-up (ruling BP-R52, review r2 clear)

- **N1.** `disjointByCarrier` accepts a Change reservation as the authority only while it is
  active at the write (`state`), never while it is only reserved (BORROW-CORE-001 T2.2). An
  ordinary loan must be live there. Raw rows `reserved-only` (conflicts; the reviewer's
  `raw2.fsx` gave `errors=[]` before) and `active-reservation` (accepted).
- **N2.** New raw rows `shared-authority` (conflicts with both loans), `authority-place-excludes-write`
  (authority on `a.f`, write on `a.g`: conflicts) and `authority-place-contains-write` (write on
  `a.f`: accepted).
- **m5, m6.** Added as run cases. On the base sources (rebuilt at `e0ab2192e`, then restored)
  both are rejected. Now both are accepted and run 42 natively and under the oracle.
- **Focused.** 331/332 (`evidence/focused-after.trx`, replacing round 2's 324/325). The one
  failure is WireClosureParity T3.13, pre-existing. This includes the `borrow-solver/` corpus
  slice. No full corpus rerun (BP-R52: the bundle integration runs the next one).

## Evidence (round 2, commit `d5a93f651` sources)

Builds use `NuGetAudit=false` per command (BP-R19, disclosed). The rows marked "base" ran on
the base sources of `Relations.fs` and `BorrowAccesses.fs` (`5886b4a5c`), rebuilt in this
worktree at `d2ac0ef92` and restored afterwards.

| Item | Base | Round 2 |
| --- | --- | --- |
| f1 field store (`fail/borrow-solver/coincident-field-store-loop`) | build 0; native 42; oracle `0xDDDDDDDD` | SEM202 at `list.Add` |
| f6 method reads `self.S` (`coincident-method-self-loop`) | build 0; native 42; oracle `0xDDDDDDDD` | SEM202 at `list.Add` |
| f8 copy carrier (`coincident-copy-carrier-loop`) | build 0; native 42; oracle `0xDDDDDDDD` | SEM202 at `list.Add` |
| Valid twins (`run/borrow-solver/coincident-{field-store,method-self}-loop-unborrowed`, `coincident-copy-carrier-loop-reborrowed`) | — | native 42; oracle 42 |
| `run/borrow-solver/coincident-next-remainder` (pn2) | SEM202 at `first.X = 7` (a sound program the base rejected) | native 42; oracle 42 |
| Reviewer controls f2, f8b, f3, f4, f10, i1, i2, ch1, l4 | — | rejected (unchanged) |
| c1 | SEM202 at 17:9 and 19:9 | same two diagnostics |
| Before-fix selection: the new corpus cases, the two flipped run cases, the new raw theories | 6 of 22 fail (`evidence/before-fix-r2.trx`): the three fail cases, `coincident-next-remainder`, raw `disjoint`, raw `issueAtKill=false` | — |
| Focused (BorrowRelation, DenseParity, BorrowBaselineProduction, `borrow-solver/`, the 17-case smoke) | — | 324/325 (TRX `dc8d80a65dc7558f…`, since replaced by the follow-up's run); the one failure is WireClosureParity T3.13, pre-existing (below) |
| DenseParity | — | all pass; no further golden moved |
| Corpus-wide | 4834/4834 at round 1 | 4841/4841, 16 shard classes (TRX `ff879a287b0d77f5…`, `.buk/test-results/9f47ead1…`, kept locally) |
| Borrow-matrix sample (base seed `5886b4a5c`) | — | 4/4 (`evidence/matrix-sample-after.trx`) |
| Std grants; bsum, Rift, Weave | — | all pass |
| `Slice=architecture` | — | 192/192 (`evidence/architecture-after.trx`) |

The round-2 TRX files replace the round-1 after-files of the same names. Round-1 hashes:
focused `1177f831`, matrix `5ab74ed6`, architecture `32563e03`.

## Evidence (round 1)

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
| f1 / `fail/borrow-solver/coincident-field-store-loop` | accepted, oracle UAF | SEM202 | the defect's own shape (review F1) |
| f6 / `fail/borrow-solver/coincident-method-self-loop` | accepted, oracle UAF | SEM202 | the defect's own shape (review F1) |
| f8 / `fail/borrow-solver/coincident-copy-carrier-loop` | accepted, oracle UAF | SEM202 | the defect's own shape (review F1) |
| pn2 / `run/borrow-solver/coincident-next-remainder` | rejected (SEM202) | accepted, native 42, oracle 42 | base-rejected, now accepted: the disjoint sibling rule (BP-R47) |

| m5 / `run/borrow-solver/coincident-next-remainder-generic` | rejected (SEM202) | accepted, native 42, oracle 42 | recorded precision gain (BP-R52): a generic function writes through an earlier cursor item |
| m6 / `run/borrow-solver/coincident-next-remainder-split` | rejected (SEM202 ×4) | accepted, native 42, oracle 42 | recorded precision gain (BP-R52): two split halves, each with its own cursor |

f9 is not on the list: it moved to LOOP-CALL-RESULT-ORIGINS-001 (BP-R45) and is still accepted.

**Safety argument for pn2.** `first` is the item that the first `Next` yields. The cursor's
remainder after the second `Next` lies inside the remainder after the first `Next`, and
`partitionNext` publishes that remainder as disjoint from the first item. `inheritAuthority`
carries the fact to the child remainder. Writing `first.X` therefore stays inside the first
item's part, which no later remainder covers. The program also runs under the oracle.

The 17 cases of round 1's first form (TRX `187c19d9`) all pass with their base verdicts. They
are inside the focused 17-case smoke and the corpus-wide run.

Corpus, matrix sample and dogfood: no other flip in either direction.
