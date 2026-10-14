# BORROW-PRECISION-SURVIVORS-001: flow-sensitive write-token reach

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow solve, memory safety) |
| Depends on | BORROW-PRECISION-CLOSEOUT-001 (PR69), FIELD-STORE-LOAN-001 |
| Unblocks | the last false rejection of the PR69 census (rr21) |
| Decisions | BA10, OD2b, the PR69 census verdict table approved by the coordinator (8 October 2026) |
| Profile | stdlib-core |
| Status | queued (member of BORROW-PRECISION-001) |

> **Final Borrow Checker plan (accepted 13 October 2026):** member PLACES of [BORROW-PRECISION-001](BORROW-PRECISION-001.md) (Sprint 4), after FIELD-STORE-LOAN-001. Claim C15: the parametric row holds only under the type-mention reading with both carve-outs; the outlived twin stays rejected.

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

## Survivor 2: parametric transfer readings (FR1 B4-P1, REPAIR exception)

ERA1 FR1 B4 made a coarse transfer contract land its sources' loans on the selected
result part as a whole (`BorrowRecovery.recoverCoarseTransfer`), which fixed wrong code
(a generic wrapper of a `take` input lost its loans) and is sound. A template
application's contract is the EL1 reading of its substituted signature, which backs the
whole result by every `take` input, so a part that holds only one input is also charged
the others'. The PR69 tip accepted three such programs (and ran 42) through the loss B4
fixed; they are SEM202 now (the s5 recheck at `4377f921`, `.buk/reviews/era1-integration-001/final/s5-adversarial-fr1e.md`).
Verdict: REPAIR of the summary owner, a precision limitation that stays sound until then.

Mechanism (required): a template body cannot make a value of a type parameter `X` out of
an input whose type does not mention `X`, so a result part whose template type mentions
only parameters `P` can carry only what the inputs mentioning one of `P` transfer, unless
a bound other than Copy relates the parameters or two parameters are instantiated to one
type. The narrowed reading must be the template's own contract (P3 on the symbolic
body, with parameters as relation carriers), so that P7's check that each materialized
body's inferred summary refines it still holds. The FR1 attempt that split the
application contract at P3c (`MirSummaryScheduler.applicationRelations`) was withdrawn:
an instance body that returns a whole `Option[T]` field (`Bag[T].Take`: inferred
`result <- self.Item`) does not structurally refine a per-case split (`result.Some <- self`,
MIR062), and an instance that forwards to a coarse callee would infer a whole-result
relation no split contract admits. The same attempt found that carrier forwarding
(`BorrowForwarding`) grows a carrier path that leaves its root's type on every turn of
a loop through a precise and a coarse transfer (`o = Give(take h); h = Back(take o, ..)`
hung); the narrowed reading needs a typed-prefix cut of such carriers beside the
recursion cut.

| Case | Today | Acceptance |
| --- | --- | --- |
| `fail/relation-completion/parametric-tuple-swap-part-coarse` (s5 g1ok) | SEM202 (precision limitation, sound) | run, exit 42 |
| `fail/relation-completion/parametric-tuple-swap-fresh-part-coarse` (s5 g9) | SEM202 | run, exit 42 |
| `fail/relation-completion/parametric-method-part-coarse` (s5 g6ok) | SEM202 | run, exit 42 |
| `parametric-{tuple-swap-part,pair-first,two-right,method-into,method-part,swap-generic-and-concrete,wrap-across-await}-outlived` (s5 g1, g2, g4, g5, g6, h2, aw3) and every `generic-*-wrap-take-*` cell of B4 | SEM202 / 42 | unchanged |
| `Give2[Holder, Holder]` (both parameters one type) | SEM202 | SEM202 (ambiguous: stays whole) |
| the `b4_loop` shape (`relation-completion/generic-wrap-take-loop-*`) | SEM202 / 42 | unchanged, and the check ends |

## Survivor 3: call-result spans of indexed-element arguments (ERA1 FR2 R2-11, REPAIR exception)

A function that returns a call result viewing an indexed element's field is a false
SEM351 ("a borrowed value in 'Elem' escapes into storage, a result or a failure that
outlives what it borrows from"):

```buk
struct Inner { A: [i32; 2]; }
func Items(i: Inner): Span[i32] { return i.A.AsSpan(); }
struct B { L: Inner; }
func Elem(arr: [B; 2], i: usize): Span[i32] { return Items(arr[i].L); }
```

The in-place span `arr[i].L.A.AsSpan()` and the non-indexed call `Items(b.L)` are both
admitted with a relation to the parameter, so the result can carry its relation; only
the call on an indexed element's field loses it. Pre-existing on main (the main `bukc`
reports the same SEM351); found by the ERA1 final review round 2 (s2 N3, probes `c6x`,
`c6w` for the method form, `c6y` for the twin). It is a precision gap, located and
sound, not wrong code, and it is not container-only: the C6 crash through a List field
is superseded by the Std rewrite
(`roadmap/assessments/era1-integration-001/std-rewrite-regressions/`).

Owner: `MirRelationInference.placeLoan` and the call-result relation for an argument
that is an indexed element's field: the argument's place must name the element of the
parameter's array (as the in-place projection does), so the callee's `result <- i`
relation maps to `result <- arr` at the call. Verdict: REPAIR, deferred by ruling.

| Case | Today | Acceptance |
| --- | --- | --- |
| `fail/borrow-precision/call-result-span-of-indexed-element-field` (s2 c6x) | SEM351 (precision limitation, sound) | run, exit 42 |
| `run/borrow-precision/call-result-span-of-field-non-indexed` (s2 c6y) | 42 | unchanged |
| the method form `arr[i].L.Items()` (s2 c6w) | SEM351 | run, exit 42 (new cell) |
| a write to `arr[i]` while the returned span is live | SEM202 | SEM202 (new fail cell) |
