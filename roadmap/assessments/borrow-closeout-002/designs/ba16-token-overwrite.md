# BA16 / PP-04: overwriting a write-token variable transfers its view restrictions (RESIDUALS, BP-R167)

Row: plan-disposition rr23/PP-04 (`reconciled/rr23-token-var-reassigned-old-reborrow.buk`, SEM202 today
at `m = b.AsMutableSpan()` and at `W(m)`). Decision row: BA16b (decided under the delegation; BA16's
"keep BA9(6)" stays for a let-move, this row only adds the overwrite transfer).

## Today
`let r = m.AsSpan()` issues a shared loan of the place `m` (the token variable) carried by `r`; `m`
itself carries the exclusive loan of `a` it was created with. Any write of `m` (the overwrite
`m = b.AsMutableSpan()`, then `W(m)`) conflicts with the loan of `m`, although after the overwrite
`m` names `b` and `r` still reads `a`. The rule is sound but imprecise: the loan of `m` is the only
thing keeping `a`'s exclusive loan reachable from `r`.

## Rule (precise and still sound)
At an overwrite of a whole write-token local `m` (store or initialize of `m`, not a write through
`m`), for each live loan `L` of a place rooted at `m` whose kind is Shared or Exclusive and whose
carriers do not include `m` itself:
1. Dependency transfer: every carrier of `L` becomes a carrier of each loan `m` carried before the
   overwrite (here the exclusive loan of `a`), so `r` keeps `a` restricted for as long as `r` lives.
   An exclusive reborrow keeps exclusive restrictions; a shared reborrow keeps the source loan's
   kind (writes to `a` still conflict with `r`, reads do not).
2. `L` is retired at the overwrite point (as a kill of `L`, recorded with its witness): the
   overwrite and every later access through the new `m` no longer conflict with it.
3. Anything `m` carried that is not a loan (allocation backing, retained backing, generation and
   event facts) transfers the same way; if `m` carried a fact this rule cannot transfer (an
   unknown or imported carrier with no issue), the overwrite keeps today's conflict (fail closed).
Not covered (unchanged): partial writes of `m`, writes through `m` (`W(m)` before the overwrite),
let-moves of `m` (BA16/BA9(6) keep the move access), `m` captured by a closure or held in an
aggregate.

## Why sound
After the overwrite no path from `r` reaches `m`'s storage: `r` holds its own descriptor copy
(Span value) of `a`'s range. The only memory `r` reads is `a`'s, and the transferred carriers keep
exactly the loans that protected it. A later access to `a` (directly or through another alias)
conflicts with the transferred loan as it conflicted with the old chain `r -> m -> a`.

## Owners
`BorrowSolve` (the kill/transfer at the overwrite point, beside the existing store kills) and the
carrier sets of `BorrowCollectedLoans`; no relation or `.bki` change.

## Evidence
- rr23 valid neighbour runs 42 natively and in an oracle build.
- Unsafe twins: write `a` while `r` lives after the overwrite (SEM202); overwrite `m` with a token of
  `a` itself and write through it while `r` lives (SEM202); exclusive reborrow `let r = m.AsMutableSpan()`
  then overwrite and read `a` (SEM202); overwrite inside a loop with `r` from the previous iteration.
- d5-p16 (let-move) unchanged; matrix snapshot compare; census rows closed by script.
