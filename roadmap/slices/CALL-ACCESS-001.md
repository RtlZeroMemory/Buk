# CALL-ACCESS-001: a call applies its callee's whole access

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow and ownership) |
| Depends on | [BORROW-STORY-001](BORROW-STORY-001.md) slice M2 |
| Unblocks | the BM1 exit criteria |
| Decisions | P1, DG1, OG1 |
| Profile | stdlib-core |
| Status | landed (BORROW-STORY-001 slice M2) |

## Goal

Every call applies everything its callee may change or take: nested and element passes inside the callee count, an imported empty summary is not "no access", and calls through callable values apply their Change and Take accesses.

## Why now

Found by [BORROW-AUDIT-001](../assessments/borrow-audit-2026-09.md) (hole H-06, H-07, H-08), run on `076f5c1b`; owned by no
spec. P1: it is wrong code, so it lands before BORROW-SPLIT-001 (BM1).

## Reproduction

```buk
module Main;
func ReadS(s: Span[u8]): u8 { return match s.GetChecked(0) { .None => 9, .Some(v) => v, }; }
func Inner(change x: [u8; 4]): i32 { x[0] = 7; return 0; }
func Outer(n: i32): i32 { return n; }
func F(change p: [u8; 4]): i32 { let k = p[1]; return Outer(Inner(change p)) + i32.From(k) - 42; }
export func Main(): i32
{
    var a: [u8; 4] = [42; 4];
    let v = a.AsSpan();
    let z = F(change a);
    return i32.From(ReadS(v)) + z;
}
```

## Likely owner

- `FunctionSummaries.inferAccessSummary` does not recurse into a Pass or Take operand that is not a place (991-997) and drops `ViewRead`-wrapped places (887); `MirBorrow.solveAccesses` 4541-4562 then uses the non-empty summary instead of the argument's Change.
- `MirBorrow.callable` 748-753 trusts an imported ordinary function's empty summary (H-07).
- `solveAccesses` 4795-4864 and `values` 3150-3169 give `MirCallableCall`/`MirCallableInvoke` reads only (H-08).

## Acceptance

| Case | Expected |
| --- | --- |
| the reproduction (exit 7 today); `Outer(p.Poke())`; `Bump(change arr[0])` in the callee; the same in a conformance member and from a loop | SEM202 at the call |
| `F(change p) { return Outer(Inner(change p)); }` from a library (exit 7 today; SEM202 in source) | SEM202, as in source |
| `let g: func(change l: List[u8]) = Grow; let v = list.AsSpan(); g(change list);` then a read of `v` (exit 42 after reallocation today); a closure literal; a callable parameter inside a helper holding its own view; from a library | SEM202 |
| the same programs without the later use of the view | build and run |
- Each case is a corpus case with its exact outcome, from source and, where the
  audit ran one, source-free; no case produces `internal compiler error` or
  `infrastructure:` text.

## Revised after the cross-check

From the [audit](../assessments/borrow-audit-2026-09.md), section 12.
- H-07 is fixed by keeping an unavailable summary distinct from a verified
  empty one everywhere a summary is read, not by special-casing imports: an
  unavailable summary falls back to the parameter modes.

## Closed by

BORROW-STORY-001 slice M2 (`559c4edb`, holes H-06, H-07, H-08, H-25), with the caller-read ruling implemented by CALL-ACCESS-002 (slice M6, `eb4881d7`). The MIR002, HIR027 and HIR058 edge shapes its writers found are in the [borrow backlog](../assessments/borrow-backlog-2026-09.md).
