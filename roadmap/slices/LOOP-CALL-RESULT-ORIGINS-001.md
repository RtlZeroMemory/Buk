# LOOP-CALL-RESULT-ORIGINS-001: a copied call result keeps the loans a loop carries into its argument

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow loan issue, memory safety) |
| Depends on | [BORROW-BASELINE-001](BORROW-BASELINE-001.md) (lands in the soundness bundle right after it) |
| Unblocks | the Sprint 1 open soundness row for f9 (ruling BP-R45) |
| Decisions | FN1; pre-empts the programme per plan §8, rulings BP-R32 and BP-R45 |
| Profile | stdlib-core |
| Status | in progress (pre-emptive soundness slice) |

## Goal

Inside a loop, the result of a call that copies a span or view argument (`let v = Pass(s)`)
carries every loan the argument holds when the call reads it, including the loans a later
store in the loop body gives the argument on the backedge. Then the use-after-free below is
rejected.

## Problem

C06-FIX1 found it while repairing COINCIDENT-USE-LIVENESS-001 (ruling BP-R45: a different
mechanism, split into this slice). Probes f9, f9b and f9c (kept in the ignored
`.buk/probes/` of this worktree, copied from the C06 writer's `.buk/r2/`):

```buk
module Main;
import Std.Kernel.{Rejected};
func Head(values: Span[i32]): i32 { return match values.GetChecked(0) { .None => 0, .Some(value) => value, }; }
func Pass(values: Span[i32]): Span[i32] { return values; }
export func Main(in storage: Allocator): i32 {
    var list = List[i32].Create(1) catch { _ => trap, };
    list.AddReserved(42);
    var other: [i32; 1] = [5; 1];
    var n = 0;
    var total = 0;
    var s = other.AsSpan();
    while n < 3 {
        let v = Pass(s);
        list.Add(7) catch { _ => trap, };
        total = total + Head(v);
        s = list.AsSpan();
        n = n + 1;
    }
    return total;
}
```

On the base the program is accepted and exits 89 natively. Under the T1.4 oracle
(`poison-quarantine-v1`) it exits 0xDDDDDE0C, a read of freed memory. f9 and f9b, where the
backedge stores a call result (`s = Either(n == 0, list.AsSpan(), v)`), exit 42 natively and
0xDDDDDDDD under the oracle.

The owner is `BorrowIssue.forwardCopiedDescriptor`. `Pass`'s result shares its argument, a span
of the result's own type, so `issueCallResultLoans` does not borrow the local `s`. It copies the
descriptor: every loan whose carrier overlaps `s` is issued again for `v` at the call's store.
`collectLoans` issues loans in entry order, so the copy saw only the loans already issued:
those of `s`'s entry value (`other`). The backedge store `s = list.AsSpan()` comes later in
entry order, so its loans on `list` were never copied, and `v` did not keep `list` borrowed
across `list.Add`.

## Scope

- `BorrowIssue`: one copy rule, `copyReachingLoans`. A copied descriptor's carrier is issued
  again every loan (not a carrier guard) whose carrier overlaps the source and whose store
  reaches the call's read point (`carrierReaches`, the reaching relation that forwarding and
  copied captures already use). The read point is where the call read its arguments: its store,
  the reaching definition it was recovered through, or its producing terminator.
  `forwardCopiedDescriptor` records the descriptor and applies the rule to the loans already
  issued. `issueCopiedDescriptorLoans` applies it again after collection, to a fixpoint. Each
  (issue point, carrier, place, kind, allocation backing) is copied once, and reach is memoized.
  The unconditional copy of earlier loans is deleted (review F2, ruling BP-R56). Programs that
  copy an overwritten earlier value of the source become accepted; each is a recorded precision
  gain.
- `compiler/borrow-solver.md`: the copied-descriptor rule among the loop rules.
- Checked and out of scope: `retainCarriedLoans`, which carries callable and held-token guards,
  has the same ordering. Its loop form is already rejected, because overwriting the guarded
  carrier while the result lives is SEM202 (probe `y-callable`). A callback store into the
  argument is a retained carrier and is already rejected (`y-callback`). A generic Take
  transfer and a subslice argument were already rejected on the base (`x-gtake`, `x-slice`).

## Acceptance

- f9, f9b and f9c, and their loop variants, are rejected with SEM202 at the conflicting
  `list.Add`. The variants are a straight call, a method, a generic Look call, a callable, a
  call chain, a nested call, a `for` loop and a mutable result carrier.
- Valid twins are accepted and run 42 natively and under the oracle. They read `v` before the
  reallocation, let `v` die before it, take a fresh view after it, store an unrelated view on
  the backedge, or store the view after the call with no loop.
- Verdict parity with the merged base everywhere else: the full corpus, the borrow-matrix
  sample, Std grants and dogfood (bsum, Rift, Weave). Any other flip is either the defect's own
  shape, recorded with its unsafe-run evidence, or `BLOCKED`.

## Tests

- Corpus `fail/borrow-loop-call-result/` (24 shapes, SEM202 at the `list.Add`, including every
  reviewer shape the fix closes), each with a valid twin
  `run/borrow-loop-call-result/<shape>-read-first.buk`.
- Precision run cases `overwritten-source-before-call`, `overwritten-source-each-trip` and
  `result-read-at-its-call` (the read point through a reaching definition).
- `BorrowRelationNativeTests`: a cross-package callee, in the source build and in the
  source-free consumer.
- Boundary run cases `result-dead-before-change`, `fresh-view-each-trip`,
  `unrelated-backedge-view` and `later-store-outside-loop`.
- Before-fix evidence: the same selection on the base sources fails on every fail case, the
  cross-package test and the precision run cases.
  Oracle runs of every case on the base and the fix are in the record.
- `Slice=architecture`, the corpus, the borrow-matrix sample, job-count parity, strict numeric
  policy and `check`.

## Review surfaces (Tier C, final review shared with the soundness bundle)

1. Loan-issue soundness: the copied-descriptor completion, its read point and its reach
   filter, and the sibling paths named above.
2. Verdict parity and the flip list, with oracle runs of the twins.
3. Census and claims truth: the f9 soundness row from BP-R45.

## Documents and ledgers

- `compiler/borrow-solver.md` (copied descriptors);
- `roadmap/assessments/loop-call-result-origins-001/README.md` (record);
- the Sprint 1 census row for f9, through the coordinator.
