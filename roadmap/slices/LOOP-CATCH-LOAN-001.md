# LOOP-CATCH-LOAN-001: a borrowed result joined with a catch arm keeps its loan across a loop backedge

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow checker) |
| Depends on | none |
| Unblocks | reading lines in a loop with typed-failure recovery (`LineReader.ReadLine` with `catch` or `attempt`) |
| Decisions | P1 (correctness bugs first) |
| Profile | stdlib-core |
| Status | queued (correctness first, P1) |

Umbrella: [MEMORY-SAFETY-001](MEMORY-SAFETY-001.md) (item 2); lands only as part of it.

## Goal

A value that borrows from a receiver stays live only until its last use, even
when it is the join of a borrowed success value and a `catch` arm value, or the
payload of `attempt`. The next loop iteration may then change the receiver.

## Why now

Found by STDIN-001. Its tests read each line through a helper function, so each
line's borrow ends inside the helper
(`tests/corpus/run/io-lines/*.buk`, `Step` in the NativeIoTests stdin program).

## Problem and regression

Dependencies: `Std.IO`, `Std.IO.Buffered`, `Std.Kernel`, `Std.Platform`. The
program must build and exit 42; today the call inside the loop is rejected with
`SEM202 'lines' is changed here while the borrowed value, which borrows from it,
is still live`, the later use being the `let` itself.

```buk
module Main;

import Std.IO.Buffered.{LineReader};
import Std.Kernel.{Option};
import Std.Platform.{Input};

func Fallback(change failed: bool): Option[Span[u8]]
{
    failed = true;
    return .None;
}

export func Main(in storage: Allocator): i32
{
    var input = Input.Standard;
    var lines = LineReader.Create(64) catch { _ => panic, };
    var count = 0;
    loop
    {
        var failed = false;
        let next = lines.ReadLine(change input) catch { _ => Fallback(change failed), };
        if failed or next is .None { break; }
        count += 1;
    }
    return 42 + count;
}
```

The same loop is accepted when the catch arm is `_ => panic`, and two
straight-line calls with the same catch are accepted. `let next = attempt
lines.ReadLine(change input);` in the loop is rejected the same way.

## Scope

- The value produced by a `catch` join or by `attempt` carries only the loans
  of its operands, and its liveness ends at its last use; the loop backedge
  does not keep a dead binding's loan.
- Fix it where the join's loan set is computed, for `catch`, `attempt` and
  value `match`/`if` joins alike.

## Acceptance

- The program above builds and exits 42 with empty standard input (corpus `run`).
- The `attempt` form builds (corpus `run`).
- Keeping `next` alive into the next iteration (using it after the next call)
  is still SEM202 (corpus `fail`).

## Flagship use

None directly; bsum reads through `Reader` chunks.
