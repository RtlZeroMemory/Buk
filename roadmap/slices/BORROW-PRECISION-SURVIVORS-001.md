# BORROW-PRECISION-SURVIVORS-001: flow-sensitive write-token reach

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow solve, memory safety) |
| Depends on | BORROW-PRECISION-CLOSEOUT-001 (PR69), FIELD-STORE-LOAN-001 |
| Unblocks | the last false rejection of the PR69 census (rr21) |
| Decisions | BA10, OD2b, the PR69 census verdict table approved by the coordinator (8 October 2026) |
| Profile | stdlib-core |
| Status | queued |

## Goal

A `var` that first holds a directly held write token and is later reassigned to a
token reached only through shared access keeps write authority for the uses its
first value reaches. Only a write through the downgraded value is SEM202.

## Why

The PR69 census found one surviving false rejection that needs a new mechanism:
`roadmap/assessments/borrow-re-review-2026-09-probes/rr21-token-reach-flow-insensitive.buk`.

```
func F(h: Holder, change own: [u8; 4]): u8
{
    var cur = own.AsMutableSpan();
    W(cur);              // writes through the direct token
    cur = h.Span;        // a token reached through the Look parameter `h`
    return ReadS(cur.AsSpan());
}
```

The PR66 bukc and PR69 HEAD both give SEM202 at `W(cur)` (12:77): "this use needs
write authority, but 'F' reaches the write token only through shared access: a Look
parameter". The rejection is sound but imprecise. `TokenReach.solve`
(`src/Buk.Mir/BorrowTokenReach.fs`, with `HirTokenReach` on the HIR side) joins every
value a local is ever assigned into one reach fact for the whole body, so the later
downgraded assignment taints the earlier write.

## Mechanism

1. `TokenReach.solve` computes reach per definition, not per local: each store of a
   token-typed local starts a new fact, and a use reads the join of the definitions
   that reach it. The reaching-definitions query is `MirStoreRecovery.reaching` (the
   same owner the borrow solve uses); no second dataflow is added.
2. The HIR token-reach check (`HirTokenReach`) applies the same rule, or defers the
   reassigned-local case to MIR, so HIR and MIR agree on one verdict.
3. A join at a control-flow merge keeps the weakest authority of the incoming
   definitions (unknown stays shared), so a branch that may hold the downgraded token
   is still SEM202 at a write.

## Cases

| Case | Today | Acceptance |
| --- | --- | --- |
| rr21-token-reach-flow-insensitive (census probe) | SEM202 @12:77 | accept, exit 7 |
| a write through `cur` after `cur = h.Span` | SEM202 | SEM202 at that write (unchanged) |
| a write after `if c { cur = h.Span; }` | SEM202 | SEM202 at that write (unchanged) |
| a loop that reassigns `cur` to the downgraded token and writes at the loop head | SEM202 | SEM202 (the back edge reaches the write) |

## Acceptance

- The census probe accepts with exit 7, and a corpus pair (run plus the three
  negatives above) pins it.
- The borrow corpus, `Category=BorrowMatrixSample`, `Category=BorrowMatrix` and the
  PR69 291 F# rows show no other change.
