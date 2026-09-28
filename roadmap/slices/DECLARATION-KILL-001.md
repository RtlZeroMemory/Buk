# DECLARATION-KILL-001: the cyclic-redeclaration kill follows its rule

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow and ownership) |
| Depends on | [BORROW-STORY-001](BORROW-STORY-001.md) slice M1 |
| Unblocks | the BM1 exit criteria |
| Decisions | P1, DG1, OG1 |
| Profile | stdlib-core |
| Status | landed (BORROW-STORY-001 slice M1) |

## Goal

A loan is killed at a redeclaration on a cycle through its issue only when every carrier root of the loan is redeclared on that cycle (compiler/borrow-solver.md, "Declaration kill").

## Why now

Found by [BORROW-AUDIT-001](../assessments/borrow-audit-2026-09.md) (hole H-03), run on `076f5c1b`; owned by no
spec. P1: it is wrong code, so it lands before BORROW-SPLIT-001 (BM1).

## Reproduction

```buk
module Main;
import Std.Kernel.{Option};
func ReadX(s: MutableSpan[u8]): u8 { return match s.GetChecked(0) { .None => 9, .Some(v) => v, }; }
export func Main(): i32
{
    var data: [u8; 4] = [42; 4];
    var saved: Option[MutableSpan[u8]] = .None;
    var i: usize = 0;
    while i < 2
    {
        var j: usize = 0;
        while j < 2
        {
            if i == 0 and j == 0
            {
                var cur = data.AsMutableSpan();
                let (h, t) = cur.SplitAtMut(1);
                saved = .Some(h);
            }
            else
            {
                data[0] = 7;
            }
            j = j + 1;
        }
        i = i + 1;
    }
    return match saved { .None => 1, .Some(h) => i32.From(ReadX(h)), };
}
```

## Likely owner

`MirBorrow.solveAccesses` 4356-4398 requires only that each carrier root have some dominating cyclic declaration, not a redeclaration on the cycle in question. MEMORY-SAFETY-003 lists expressing this kill through `MirStorageDead` as a remainder; that is the preferred repair if it closes this case.

## Acceptance

| Case | Expected |
| --- | --- |
| the reproduction (exit 7 today) | SEM202 at `data[0] = 7` |
| the `loop-loan-kill-*` and `overwrite-kill-*` corpus cases | unchanged |
- Each case is a corpus case with its exact outcome, from source and, where the
  audit ran one, source-free; no case produces `internal compiler error` or
  `infrastructure:` text.

## Closed by

BORROW-STORY-001 slice M1 (`903f7d29`, hole H-03): the declaration kill needs every carrier root redeclared.
