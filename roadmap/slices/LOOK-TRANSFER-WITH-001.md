# LOOK-TRANSFER-WITH-001: `take … with` of borrowed storage is SEM207

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow and ownership) |
| Depends on | [BORROW-STORY-001](BORROW-STORY-001.md) slice B1 |
| Unblocks | the BM1 exit criteria |
| Decisions | P1, DG1, OG1 |
| Profile | stdlib-core |
| Status | landed (BORROW-STORY-001 slice B1) |

## Goal

A Look parameter or a binding borrowed from one is never transferred, including through `take p with {…}`, as the ownership document says.

## Why now

Found by [BORROW-AUDIT-001](../assessments/borrow-audit-2026-09.md) (hole H-12), run on `076f5c1b`; owned by no
spec. P1: it is wrong code, so it lands before BORROW-SPLIT-001 (BM1).

## Reproduction

```buk
module Main;
@move_only struct Token { Value: i32; }
func Own(take t: Token): i32 { return t.Value; }
func Steal(t: Token): i32 { return Own(take t with { Value: 1 }); }
export func Main(): i32 { let t = Token { Value: 41 }; let r = Steal(t); return r + t.Value; }
```

## Likely owner

`StorageBinding.transferOwner` (reached from `BodyBinding.fs:5339`) and `BodyState.transferStorageLocal` (reached from `BodyBinding.fs` 6126, 6175, 6228) do not consult `LookParameters`, unlike `ArgumentBinding.fs` 218-223; the consuming match at `BodyBinding.fs` 8758-8791 checks parameter modes but not `local.Borrowed`.

## Acceptance

| Case | Expected |
| --- | --- |
| the reproduction (exit 42 today: a duplicated `@move_only` value) | SEM207 |
| the same with a `@must_drop` handle (accepted today: discharged twice) | SEM207 |
| `take … with` of an owned local | builds and runs |
- Each case is a corpus case with its exact outcome, from source and, where the
  audit ran one, source-free; no case produces `internal compiler error` or
  `infrastructure:` text.

## Closed by

BORROW-STORY-001 slice B1 (`7cadb8f8`, holes H-12, H-13, H-17, H-19, H-24). The `try r`, `[take t]` capture and non-aggregate consuming-match routes that still reach HIR027 are in the [borrow backlog](../assessments/borrow-backlog-2026-09.md).
