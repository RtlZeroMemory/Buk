# LOOP-LOAN-KILL-001: a loan outlives the next iteration of its issuing statement

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow solver soundness) |
| Depends on | none |
| Unblocks | LENT-TEMPORARY-001 (MEMORY-SAFETY-001 M4: a lent temporary is sound only once loop loans are); any loop that keeps a view of a per-iteration local |
| Decisions | P1 (wrong code first), VS4 |
| Profile | stdlib-core |
| Status | landed |

Umbrella: [MEMORY-SAFETY-001](MEMORY-SAFETY-001.md) (item 1); lands only as part of it.

Landed residual (MS3): a closure that writes the outer carrier through a
`change` capture across the backedge is still admitted; it is pre-existing
and forwarded to MEMORY-SAFETY-002 as P1 (loans r2 F2).

## Goal

A view borrowed from a place that a loop body declares or rewrites stays
borrowed until its last use, across later iterations. Writing or redeclaring
that place in a later iteration while the view is live is rejected with a user
diagnostic. Today the program is accepted and the view reads a later
iteration's data.

## Why now

Found by VIEW-SELF-COPY-001's review (reviewer 1, probe s15; reviewer 3).
Wrong code outranks internal errors and false rejections. VIEW-SELF-COPY-001
withdrew VS4 (materializing a computed Copy argument into a tracked local)
because this defect turned an old internal error into silent wrong code.

## Problem and regression

Only Std.Kernel is needed (for `Option`). The program must be rejected with a
user diagnostic at the second iteration's declaration or store of `local`; on
the base compiler (`origin/main` at the time of writing, and VIEW-SELF-COPY-001)
it builds and exits 2, because `first` reads the bytes of iteration 2.

```buk
module Main;

export func Main(): i32
{
    let seed: [u8; 4] = [42; 4];
    var first = seed.AsSpan();
    var index: u8 = 0;
    while index < 3
    {
        let local: [u8; 4] = [index; 4];
        let current = local.AsSpan();
        if index == 0 { first = current; }
        index = index + 1;
    }
    let item: u8 = match first.GetChecked(1) { .None => 9, .Some(value) => value, };
    if item == 0 { return 42; }
    if item == 2 { return 2; }
    return 5;
}
```

Suspected owner (to confirm with phase facts first): the boundary borrow
solver kills a loan when its issuing point executes again on a backedge
(`loanKills` pairs each loan with its own issue point in `MirBorrow`), even
when the loan still flows through a carrier other than the one being
overwritten (`first` above). A kill must be carrier-specific, or the second
store to the loaned local must be seen as a write to a borrowed place.

## Scope

- Fix the owner in the borrow solver (`src/Buk.Mir/MirBorrow.fs`,
  `src/Buk.Mir/Relations.fs`); the regression above is the first test and must
  fail before the fix.
- Audit sibling paths that share the kill: compiler-known views
  (`AsSpan`, `Iter`), call results with relations (`buffer.Tail()` stored into
  an outer var in a loop), and closures stored across iterations.

## Out of scope

Lent temporaries (LENT-TEMPORARY-001) and views of a function's own local
escaping through its result (LOCAL-ESCAPE-001).

## Acceptance

- The regression is rejected with a user diagnostic (SEM202 or a more specific
  one) naming `local` and `first`; never accepted, never an internal error.
- A loop that reborrows and uses the view within the same iteration still
  builds (no false rejection), as do the existing loop-carried reborrow and
  lending-iterator corpus and native tests.
- The same shape with a call result (`let current = Make(index).Tail();` where
  `Tail(self): Span[u8]` borrows a by-reference receiver) is rejected too.

## Tests

Corpus fail cases in `tests/corpus/fail/memory-safety/`, the umbrella's shared
directory, for the named local, the compiler-known view and the call-result
shapes; corpus run cases for the within-iteration neighbours.

## Documents and ledgers to update

`compiler/borrow-solver.md`, `status/language-capabilities.json`
(`lang.borrow-core`).

## Adoption

None.
