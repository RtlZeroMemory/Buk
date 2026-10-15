# COINCIDENT-USE-LIVENESS-001: a use at a loan's own kill point keeps the loan live

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow solver, memory safety) |
| Depends on | [BORROW-BASELINE-001](BORROW-BASELINE-001.md) (lands in the soundness bundle right after it) |
| Unblocks | [BORROW-CORE-001](BORROW-CORE-001.md) T2.3 (the coincident-point convention is then code truth) |
| Decisions | FN1; pre-empts the programme per plan §8, ruling BP-R32 |
| Profile | stdlib-core |
| Status | in progress (pre-emptive soundness slice) |

## Goal

The relation solver evaluates a loan's uses at a point before that point's kill, and the kill
before the point's own accesses, everywhere: in liveness, in the access checks and in the
witness search. A loan whose last use is at its own kill point is live on every point from its
issue up to that point. Then the use-after-free below is rejected.

## Problem

The Sprint 1 final review of the solver surface (REV-BB-SOLVER r1, F1 and F2) found that
`Relations.solve` treats a coincident use and kill inconsistently. The use check lets the use
come before the kill, but the liveness walk lets the kill come first. The backward walk from
a use stops at a kill point, including the use's own point, and the live set then removes
every kill point. So a loan whose only later use is at its kill point is never live, not even
at its issue point, and a conflicting access in between is accepted.

The raw probe `use2-kill2` issues an exclusive loan at p0 and uses and kills it at p2, with a
write to the borrowed place at p1. It gives no errors and an empty `LiveLoans`. Without the
kill, or with the kill at p3, the same write is a `ConflictingAccess`.

The production compiler reaches this when a view is passed through a call and stored back
into its own carrier. The call is the use; the store over the carrier kills the loan the
carrier held.

```buk
module Main;
import Std.Kernel.{Rejected};
func Head(values: Span[i32]): i32 { return match values.GetChecked(0) { .None => 0, .Some(value) => value, }; }
func Pass(values: Span[i32]): Span[i32] { return values; }
export func Main(in storage: Allocator): i32 {
    var list = List[i32].Create(1) catch { _ => trap, };
    list.AddReserved(42);
    var s = list.AsSpan();
    list.Add(7) catch { _ => trap, };
    list.Add(8) catch { _ => trap, };
    list.Add(9) catch { _ => trap, };
    s = Pass(s);
    return Head(s);
}
```

Results reported by the review:
- The program builds with exit 0 under Production and Paranoid and runs to exit 42.
- Under the T1.4 oracle (`poison-quarantine-v1`) it exits 0xDDDDDDDD, the poison pattern of a
  read of freed memory.
- The twins `let t = Pass(s); return Head(t);` and `s = s;` are already rejected with SEM202
  at `list.Add`.

Census: the claims register's C06 row ("correctly accepted in production") and the census
rows `member-observation/SOLVER/raw/C06-coincident` and `claim/C05/T2b` are soundness, not
controls.

## Scope

- Repair the loan-liveness rule in `Relations.solve`, its owner. A point that uses a loan is
  never a barrier to that use: the backward walk passes through it. The kill still ends the
  loan at its point, before the point's own accesses, so the point itself stays out of the
  live set (a store such as `cur = t` that overwrites the carrier of a loan it uses keeps
  compiling). The witness search (`nearestUseAmong`) finds a use at a kill point before
  stopping there.
- At a point that also kills a loan, the use producer (`BorrowAccesses.loanUses`) gives the
  solver the uses before that kill: the instruction's value operands, through any carrier of
  the loan (`usesBeforeKill`). This covers every kill kind (`lifetimeKills`: stores, a loop
  store's repeated issue, scope ends, partition copies, forwarding, argument windows), because
  the instruction reads its operands before it ends any loan. The stored local, a field's old
  value, a method's receiver and a copy carrier all count (review F1). Only the instruction's
  implicit use (a field store's target local, a reclaim) follows the kill. Access generation
  keeps reading every point use.
- In the access check (`Relations.solve`), a write through a carrier that holds a live
  exclusive authority proven disjoint (`DisjointLoans`, authenticated producers only, FN7) from
  a live loan does not conflict with it (ruling BP-R47). A partition cursor's remainder is now
  live up to the next `Next` that reads it, and the write through an earlier item lands in a
  disjoint part.
- Change reservations keep their decided asymmetry (C07): a reservation used at its own kill
  point is rejected with `DeadLoanUse`.
- State the convention in `compiler/borrow-solver.md`: one point is one instruction; its
  issues come first, then its uses, then its kill, then its own accesses, in liveness, checks
  and witnesses alike (ruling BP-R47 on review F3).
- Out of scope: the C05 authority-liveness conjunct (BORROW-CORE-001 T2.2), the C04 crash
  (T2.1), and every other precision or diagnostics change.

## Acceptance

- The program above is rejected with SEM202 at each conflicting `list.Add`, exactly as its
  twins are.
- The review F1 shapes are rejected with SEM202 at the conflicting `list.Add`: a field store
  (f1), a method reading `self.S` (f6) and a copy carrier (f8). f9 (a call result of a loop
  carried view) is not a coincident-point defect and moved to LOOP-CALL-RESULT-ORIGINS-001
  (ruling BP-R45).
- The raw probe `use2-kill2` with a write at p1 gives `ConflictingAccess`, and the loan is
  live at p0 and p1.
- C06's raw pin is rewritten to the corrected convention: the loan is live at its issue point,
  and a write at the coincident use and kill point stays accepted.
- C05's `killAtWrite` twin is re-examined under the corrected liveness and its outcome is
  recorded. If it becomes rejected, that is T2.2's soundness case (a).
- Every other verdict is unchanged: corpus slices the solver touches, the borrow-matrix
  sample, Std grants and dogfood (bsum, Rift, Weave). Any flip is either the defect's own shape
  (recorded with its unsafe-run evidence) or `BLOCKED`.

## Tests

- A raw liveness theory in `BorrowRelationTests.fs`: use and kill at one point, without a kill,
  kill after the use, an access between issue and use, the witness at a kill point, and the
  reservation asymmetry.
- Corpus `fail/borrow-solver/coincident-use-kill-loop.buk` (the loop form, also accepted with
  an oracle use-after-free on the base) and its valid twin
  `run/borrow-solver/coincident-use-kill-loop-reborrowed.buk`.
- Corpus `fail/borrow-solver/coincident-use-kill-reallocation.buk` (SEM202 at each of the
  three `list.Add` calls), with valid twins in `run/borrow-solver/` that run natively under the oracle.
- Corpus `fail/borrow-solver/coincident-field-store-loop.buk`,
  `coincident-method-self-loop.buk` and `coincident-copy-carrier-loop.buk`, with valid twins
  `run/borrow-solver/coincident-field-store-loop-unborrowed.buk`,
  `coincident-method-self-loop-unborrowed.buk` and `coincident-copy-carrier-loop-reborrowed.buk`;
  `run/borrow-solver/coincident-next-remainder.buk` (writes through earlier `Next` items while
  the remainder is live).
- Raw theories: an issue at its own kill point (review F3), and a write through a disjoint
  sibling authority (disjoint, overlapping, forged fact, dead authority, other carrier).
- `Slice=architecture`, the affected corpus slices, the borrow-matrix sample and `check`.

## Review surfaces (Tier C, final review shared with the soundness bundle)

1. Solver soundness: the liveness convention and its consistency across liveness, checks and
   witnesses.
2. Verdict parity and the flip list: corpus, matrix and dogfood, with oracle runs of the twins.
3. Census and claims truth: C06, C05/T2b and the new soundness row.

## Documents and ledgers

- `compiler/borrow-solver.md` (the convention);
- `tests/fixtures/perf-parity/t3-7.json` and `t4-4.json` (seeded rows with a coincident use and
  kill, recorded delta);
- `roadmap/assessments/coincident-use-liveness-001/README.md` (record);
- the Sprint 1 census rows and the claims register (C06, C05/T2b) through the coordinator.
