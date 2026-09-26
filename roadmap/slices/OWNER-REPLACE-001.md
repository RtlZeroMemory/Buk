# OWNER-REPLACE-001: replacing an obligation-free owner by assignment

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (ownership and MIR semantics) |
| Depends on | none |
| Unblocks | owners that grow by reallocation (`LineReader`, buffered writers, user collections); ordinary field and parameter updates of owned values |
| Decisions | OC8 (owner ruling, 2026-09-25, amendment 9: the growing LineReader is the target), OG1, P1 (correctness bugs first), DG1 |
| Profile | stdlib-core |
| Status | landed |

Umbrella: [MEMORY-SAFETY-001](MEMORY-SAFETY-001.md) (item 9); lands only as part of it.

## Goal

Assignment may replace an owner whose old value carries no semantic obligation,
as [arrays](../../language/arrays.md#indexing-mutation-and-ownership) already
specifies: "Direct assignment/replacement may retire an old obligation-free
value." The old value's storage is reclaimed (StorageReclaim) at the
assignment. Owners with a MustDrop or resource obligation keep the explicit
replacement rule.

## Why now

Found by STDIN-001: `Std.IO.Buffered.LineReader` cannot grow its buffer, because
every way to swap in a larger buffer is rejected or crashes the compiler. The
reader therefore has a fixed capacity and a `TooLong` failure (decision SI3b).

## Problem and regressions

Dependencies: `Std.Kernel`, `Std.Memory`.

```buk
module Main;

struct State { Bytes: OwnedArray[u8]; Filled: usize; }

func Make(count: usize, in storage: Allocator): OwnedArray[u8] fails AllocError
{
    var bytes = List[u8].Create(count);
    while bytes.Count() < count { bytes.AddReserved(7); }
    return OwnedArray[u8].FromList(take bytes);
}

// 1. Field replacement: SEM203 "field owner replacement is not admitted for non-Copy values".
func GrowField(change state: State, in storage: Allocator) fails AllocError
{
    let grown = Make(state.Bytes.Count() * 2);
    state.Bytes = grown;
}

// 2. Parameter replacement: SEM149 "Box assignment is not admitted before owner replacement".
func GrowParameter(change bytes: OwnedArray[u8], in storage: Allocator) fails AllocError
{
    let grown = Make(bytes.Count() * 2);
    bytes = grown;
}

// 3. Whole-struct replacement of a change parameter: internal compiler error
//    "MIR032 borrowed non-Copy parameter requires restoration before return".
func GrowWhole(change state: State, in storage: Allocator) fails AllocError
{
    let filled = state.Filled;
    let grown = Make(state.Bytes.Count() * 2);
    state = State { Bytes: take grown, Filled: filled };
}

export func Main(in storage: Allocator): i32
{
    var state = State { Bytes: Make(2) catch { _ => panic, }, Filled: 0 };
    GrowField(change state) catch { _ => panic, };
    GrowParameter(change state.Bytes) catch { _ => panic, };
    GrowWhole(change state) catch { _ => panic, };
    return i32.Truncate(state.Bytes.Count()) + 26;
}
```

All three functions must build and the program must exit 42. Case 3 is a
correctness bug under DG1 even before the feature is admitted: an ICE must
become either success or a user diagnostic.

## Scope

- Admit assignment that replaces an obligation-free owner in a local, a field
  (through Change) and a change parameter, reclaiming the old storage at the
  assignment, on every exit path.
- Keep rejecting replacement of a MustDrop/resource owner, with a diagnostic
  that points to the explicit replacement API.
- Loans on the old value end before the assignment (SEM202 otherwise).

## Acceptance

- The program above exits 42 (corpus `run`), from source and source-free.
- Replacing a `@must_drop` field by assignment is rejected with one user
  diagnostic (corpus `fail`).
- A live span of the old buffer across the replacement is SEM202 (corpus `fail`).
- No MIR032 on any of the three shapes.

## Adoption list

- `Std.IO.Buffered.LineReader` grows to the longest line: `TooLong` disappears
  and `Create` keeps `in storage` (decision SI3b). The owner ruled on
  25 September 2026 that the fixed-capacity reader is the landed bounded stage
  and must not be cemented as the final design; this growing reader is the
  target (OC8). Acceptance for the adoption: a line longer than the initial
  capacity is returned whole (native run, including a CR LF line and a final
  unterminated line), the buffer is reclaimed once when replaced, a reader
  failure during growth keeps the buffered bytes as `Reader(error)` does today,
  an allocation failure during growth is a typed failure of `ReadLine` (its
  failure set gains `AllocError`) that loses no buffered bytes, and `std/platform-io.md` and
  ERROR-COMPOSE-001's adoption entry drop `TooLong`.

## Flagship use

None directly.
