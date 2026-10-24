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
retired at the store when no copy or derivation of it is made after the store, and the old referent stays restricted through
`m`'s old loans for as long as the loan's carriers (and the views derived from them before the store) live.

## Rule (`BorrowAccesses.tokenOverwriteKills`, `overwrittenTokenUses`)
1. Retire: a Shared, Exclusive or Backing loan `L` of a place rooted at `m` whose every carrier is rooted elsewhere
   and has a type that cannot hold a view over `m`'s type (`MirFacts.viewHoldingTypes`) is killed at each such store.
2. Keep the old restriction: the derived-carrier walk (`useCarriers`) makes `L`'s carriers, and the views derived
   from them, use-carriers of every loan `m` held for its referent, from `L`'s issue on, whatever `m` holds later.
   Those loans keep their own kind: a shared reborrow of an exclusive token keeps the exclusive restriction of
   `a` (reading `a` while `r` lives stays SEM202; a shared downgrade is outside BA16b, CO-R83).
3. No copy or derivation after the store (rev-c4-1 F1, CO-R137): a copy of `r` made after the store (`let r2 = r`,
   `r3 = r`, `h.S = r`, `Id(r)`) re-issues `r`'s loans by resolving the place `m`, which then names the new
   referent, so the copy would not keep the old referent restricted. A derivation after the store (`r.Prefix(2)`,
   a helper's `Front(r)`, iterating `r`) carries the old referent's loan exactly as a copy does, so it blocks the
   retirement the same way. `L` is therefore not retired at a store from which a point that reads one of the
   use-carriers of `L` issues a loan of any other place; such a program keeps today's conflict at the store.
4. Keep `L` up to the overwrite: when a carrier use of `L` follows the store, the store is `L`'s use at its own
   kill point (read before the kill), so a write through `m` before the overwrite still conflicts.
5. Fail closed (today's conflict stays): `m` a parameter or closure capture (its old value is the caller's; a
   callee overwriting a Change token is not retired); a stored value that reads `m`, also through an invoke
   (`m = Pass(take m)`: the new value may alias the old referent); a carrier rooted at `m` or whose type may hold
   a view over `m`'s type (a View, MutView, Span or MutableSpan over it, and every opaque, raw-memory, callable,
   erased or type-parameter type, which may hold anything); carrier-guard, held-token, capture, raw-pointer,
   partition-guard, allocation and structured loans.

## Why sound
A carrier whose type cannot hold a view over `m`'s type holds no view of `m`'s storage (a whole local of that
type): at most a descriptor of `m`'s referent. After the store nothing it reads is `m`'s storage, so the store
and later accesses to `m`'s new value cannot change what it reads; the memory it does read is the old referent,
still restricted by `m`'s old loans (rule 2) through the carriers that existed at the store, since no copy is
made after it (rule 3). The new value of `m` does not derive from the old one (rule 5), so writes through it
reach the old referent only through a loan issued while those restrictions are live, which conflicts. Before
the store, `L` is unchanged (rule 4).

## Not covered (unchanged, fail closed)
Partial writes of `m`, writes through `m`, let-moves of `m` (BA9(6), d5-p16), `m` captured by a closure or a
`defer`, the reborrow held by a closure or another callable, generic templates whose carrier type mentions a
type parameter, a copy or derivation of the reborrow made after the store — a new view of it or an iteration
over it (precision limit: copies and derived values would need to record their derivation;
BORROW-TOKEN-DERIVATION-001) — and the exit boundary: returning the old reborrow or storing a token into a Change
out-parameter stays SEM351.

## Evidence
`roadmap/assessments/borrow-closeout-002/members/c4-matrix.md`: valid neighbours native and oracle,
unsafe twins (write `a` or an alias of `a` while `r` or a copy lives; overwrite with a token of `a`; loops,
branches, defer, closures; Change repoint by a callee; a store reading `m`; write through `m` before the
overwrite, also in a loop), BP-R233 rerun, corpus shadow run.
