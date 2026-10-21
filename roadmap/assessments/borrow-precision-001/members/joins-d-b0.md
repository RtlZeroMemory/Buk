# JOINS closeout design: B0-above and class D (BP-R167)

Written by JOINS in its worktree (the coordination directory is read-only for writers); the
coordinator may copy it to `closeout/designs/joins-d-b0.md`.

## 1. B0-above: widen the exclusive half to the ancestor

**Shape.** One result place `p` with a Look source place `P` that is an ancestor of a Change source
place `Q` (`P` covers `Q`, `P <> Q`): c4 (`G(s)` borrows `s` shared, `s.Y.AsMutableSpan()` borrows
`s.Y` exclusive), c4t and r2-b0-above. Today `accessRelationsOf` reports `MixedBorrowAuthorities`
(SEM410).

**Rule.** For each Look place `P` above a Change place, when an exclusive borrow of `P` is authorised
by the signature (`validateSignature` reports no `BoundaryAuthorityMismatch` for
`ExclusiveBorrow(p, [P])`): drop `P` from `S` and add `P` to `X`. `X` is then folded by the existing
canonical source folding (a covered `Q` folds into `P`, RELATION-ANY-SOURCE-002). Any Look place
still above a Change place after this step, an unauthorised ancestor, stays SEM410. Then B0
(on/under) and B apply unchanged. The predicate is passed into `InferredBorrowOrigin.inferredRelations`
by its one caller, `MirRelationInference`, which already authorises the reading
(`authorized`, BoundaryAuthorityMismatch).

**Safety.** `ExclusiveBorrow(p, [P])` makes every caller loan `P` exclusively for the value's life.
Every access the value can make through its sources lies in `P`'s subtree (reads of `P`'s parts,
writes of `Q` under `P`), so an exclusive loan of `P` covers both halves. This is an
over-approximation of the precise pair (shared `P`, exclusive `Q`): callers lose reads of `P`'s
other parts while the value lives, never gain an access. Authority: an exclusive loan of `P` is
only issued when the signature authorises it, so `P` is in a Change input (or is a write token),
the same authority every `ExclusiveBorrow` atom already needs. No new atom, no `.bki` change; the
join stays monotone (it moves a place from `S` to `X`, both finite).

**Pins.** c4 (`b0-look-above-change`), r2-b0-above (`b0-look-above-change-field`) and the
`modules-joins` / ds1 B0-above forms move from SEM410 to run 42, natively and in an oracle build.
c4t (`b0-look-above-change-twin`) and new twins (write of `s.X`, read of `s.Y`, a second `Make`
while the value lives) are SEM202. An unauthorised ancestor (a Look view struct holding the
token) stays SEM410 (new pin). The sem410 contract fixture moves to an unauthorised ancestor.

## 2. Class D: retention into a token's referent

**Shape.** A callee stores a value through a write token held inside a Take (or Look) input
(`vh.V.Set(take Holder { L: take l })`). The valid forms are SEM351 because no caller-side
retention reaches the token's referent (gate §6).

**Rule (no new atom).** A retention target (`BackedBy(t, sources)` with `t.Root <> ResultRoot`) may be
a path `t` of any input whose type at `t` is a write token (MutView, MutableSpan): it states that
the token's referent retains `sources`. `BoundarySignature.isRetentionTarget` admits it;
`validateSignature` checks the token type through the existing `writeTokens`/field types.

**Producer.** `MirRelationInference.inferRetentions` already records a store whose destination is
reached through a Change input. It gains the destination reached through a write token at an input
path: the store's root input and token path become the retention target. `BorrowExports`
authenticates it like any retention; without it the store stays SEM351.

**Caller.** `BorrowCalls` resolves a retention target to the argument's place. For a token-path
target it resolves the argument's sub-value at `t` and applies the retention to the places that
value borrows (its loan origins in the caller: `w` borrows `arr`), exactly as a Change-input
retention applies to the argument place. A scratch-backed source then makes `arr` hold scratch
backing (SEM351 at the scratch exit), the outer-storage form runs.

**Safety.** The referent is reachable to the caller only through the token's loan origins, and
the caller already tracks those. Retaining into them is the same caller-side fact as a Change
retention into `arr`. A token whose origins are unknown to the caller (a Look-passed token of the
caller's own input) propagates the retention to that input, which is a Change-retention target in
the caller's own contract, or SEM351 otherwise.

**Pins.** The 14 `-outer` valid forms move to run 42 (native and oracle build); the 12 unsafe
twins (j1, j2, x11, x8, n1, n3-n5, z1, z2, z4, z6) stay rejected; source-free pair for one valid
form and one twin. Census row `residual/token-inside-aggregate-callee-store` closed.

**Order.** B0-above first (small, one function plus one predicate), then D.

## 3. rr29: a template Look before a Change of the same place (BP-R173)

**Shape.** `func Update[T](change state: T) { Step(state, change state); }` with `Step[T](old: T,
change next: T)` and an unbounded `T`, never instantiated: SEM125 at the template. Ruling PP-16:
a template over an unbounded `T` is checked per instance, not at the template.

**Rule.** The argument-aliasing check (BorrowArguments) at a template reads a Look argument whose
type is an unbounded type parameter as unknown, not as a borrow, and leaves the conflict to each
instance. Every instance, local or a consumer's capsule instance, runs the same check with the
concrete type: a Copy `T` passes a copy (accepted), any other `T` is SEM125 at the instance,
located at the template's call.

**Safety condition (checked before implementing).** Every instance must actually be borrow-checked:
local applications and source-free capsule instances at the consumer. If a capsule instance is not
re-checked at the consumer, deferring is unsound and the row is argued as a residual instead.

**Pins.** rr29 runs (no instance); a twin instantiating it with a non-Copy `T` (List[u8]) is SEM125
at the instance, from source and source-free; a Copy instance (i32) runs 42.
