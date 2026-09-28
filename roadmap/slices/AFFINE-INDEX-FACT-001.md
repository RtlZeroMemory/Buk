# AFFINE-INDEX-FACT-001: affine index facts stay valid for their index locals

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

A disjointness proof about indices holds only while the index locals it names are unchanged: a reassigned local, a `change` argument and a closure's `change` capture end its facts.

## Why now

Found by [BORROW-AUDIT-001](../assessments/borrow-audit-2026-09.md) (hole H-09), run on `076f5c1b`; owned by no
spec. P1: it is wrong code, so it lands before BORROW-SPLIT-001 (BM1).

## Reproduction

```buk
module Main;
struct P { X: u8; }
func Bump(change n: usize) { n = n + 1; }
export func Main(): i32
{
    var arr: [P; 4] = [P { X: 42 }; 4];
    var i: usize = 0;
    Bump(change i);
    let a = match arr.GetMutChecked(i) { .Some(s) => s, .None => trap, };
    let b = match arr.GetMutChecked(1) { .Some(s) => s, .None => trap, };
    a.X = 7;
    let seen: u8 = b.X;
    return i32.From(seen);
}
```

## Likely owner

`MirBorrow.affineValueFor` (202-225) reads a local with one MIR store as its initializer (187-198); `collectAffineFacts` (339-494) never ends a fact when its local changes, and the changed-roots walk (255-338) misses closure captures; `MirDisjointness.proveDistinct` then proves `i` and `1` distinct.

## Acceptance

| Case | Expected |
| --- | --- |
| the reproduction (exit 7 today) | SEM202 |
| `GetMutChecked(i + 1)`, then `i = i + 1; GetMutChecked(i)` (exit 7 today) | SEM202 |
| `i` changed by a closure's `change` capture (exit 7 today) | SEM202 |
| constant indices 0 and 1; `i` and `i + 1` with `i` unchanged | build and run (exit 49 for the audit's `ai03`) |
- Each case is a corpus case with its exact outcome, from source and, where the
  audit ran one, source-free; no case produces `internal compiler error` or
  `infrastructure:` text.

## Revised after the cross-check

From the [audit](../assessments/borrow-audit-2026-09.md), section 12.
- Temporal identity: a proof uses facts about the values actually used when
  each borrow is created. Test index reassignment, loop iterations, closure
  mutations, backing replacement and partition reuse.

## Closed by

BORROW-STORY-001 slice M1 (`903f7d29`, hole H-09): one affine-index owner; a loan's affine index is dropped when a store of its index can happen between creation and use. The per-pair creation-epoch rule (stricter today than this spec's creation-time rule) is a precision proposal in the [borrow backlog](../assessments/borrow-backlog-2026-09.md).
