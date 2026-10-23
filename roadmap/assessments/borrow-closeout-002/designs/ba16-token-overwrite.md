# BA16b / PP-04: overwriting a write-token local retires its through-token loans (C4, CO-R83)

Row: plan-disposition rr23/PP-04 (`reconciled/rr23-token-var-reassigned-old-reborrow.buk`, SEM202 before at
`m = b.AsMutableSpan()`). Decision row BA16b (decided by the coordinator under the owner's delegation; BA16's
"keep BA9(6)" stays for a let-move, this row only adds the overwrite rule).

## Before
`let r = m.AsSpan()` issues a shared loan `L` of the place `m` (the token variable), carried by `r`; `m`
carries the exclusive loan of `a` it was created with. Every later write of `m` (the overwrite, then `W(m)`)
conflicted with `L`, although after the overwrite `m` names `b` and `r` still reads `a`.

## Invariant
After a whole store to a body-declared write-token local `m` whose stored value does not read `m`, a loan of a
place rooted at `m` whose carriers cannot reach `m`'s own storage only describes `m`'s old referent: it is
retired at the store, and the old referent stays restricted through `m`'s old loans for as long as the
loan's carriers (and the views derived from them) live.

## Rule (`BorrowAccesses.tokenOverwriteKills`, `overwrittenTokenUses`)
1. Retire: for each Shared, Exclusive or Backing loan `L` of a place rooted at `m` whose every carrier is
   rooted elsewhere and has a type that cannot hold a view of a value of `m`'s type, each such store of `m` kills `L`.
2. Keep the old restriction: the derived-carrier walk (`useCarriers`) already makes `L`'s carriers use-carriers
   of every loan `m` held for its referent, from `L`'s issue on, whatever `m` holds later. Those loans keep
   their own kind: a shared reborrow of an exclusive token keeps the exclusive restriction of `a` (reading `a`
   while `r` lives stays SEM202, as without the overwrite; a shared downgrade is outside BA16b).
3. Keep `L` up to the overwrite: when a carrier use of `L` follows the store, the store is `L`'s use at its own
   kill point (read before the kill), so a write through `m` before the overwrite still conflicts.
4. Fail closed (today's conflict stays): `m` a parameter or closure capture (its old value is the caller's;
   a callee overwriting a Change token is not retired); a stored value that reads `m` (`m = Pass(take m)`:
   the new value may alias the old referent); a carrier rooted at `m` or whose type may hold a view over `m`'s type
   (a view of `m` itself: a View, MutView, Span or MutableSpan over `m`'s type; type parameters, raw memory, callables and erased values may hold anything); and
   carrier-guard, held-token, capture, raw-pointer, partition-guard, allocation and structured loans.

## Why sound
A carrier whose type cannot hold a view over `m`'s type holds no view of `m`'s storage (a whole local of that type): at most a descriptor
of `m`'s referent. After the store nothing it reads is `m`'s storage, so the store and later accesses to `m`'s
new value cannot change what it reads; the memory it does read is the old referent, still restricted by `m`'s
old loans through rule 2, exactly as through the old chain `r -> m -> a`. The new value of `m` does not derive
from the old one (rule 4), so writes through it reach the old referent only through a loan issued while those
restrictions are live, which conflicts. Before the store, `L` is unchanged (rule 3).

## Not covered (unchanged)
Partial writes of `m`, writes through `m`, let-moves of `m` (BA9(6), d5-p16), `m` captured by a closure or
held in an aggregate, generic templates whose carrier type mentions a type parameter.

## Evidence
`roadmap/assessments/borrow-closeout-002/members/c4-matrix.md`: valid neighbours native and oracle,
unsafe twins (write `a` or an alias of `a` while `r` or a copy lives; overwrite with a token of `a`; loops,
branches, defer, closures; Change repoint by a callee; a store reading `m`; write through `m` before the
overwrite, also in a loop), BP-R233 rerun, corpus shadow run.
