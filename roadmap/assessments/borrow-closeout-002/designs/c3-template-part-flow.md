# C3: template part flow (PLACES S2, decision TEMPLATE-PART1)

Member C3 of BORROW-CLOSEOUT-002; design source [places-survivors.md](places-survivors.md) (S2);
rulings BP-R221, BP-R222, BP-R236, CO-R67.

## Problem
A template whose result type mentions its type parameters states no result fact, so each
application completes its contract by the EL1 reading of the substituted signature
(`MirSummaryScheduler.applicationRelations`). That reading backs every result path by every
input that can back it, so `Give2[A, B](take a: A, take b: B): (B, A)` keeps the loan of `a` on
the `B` part and a sound caller is rejected (SEM202; the three census rows).

## Rule
When every return exit of the template returns a product literal of its result type (directly,
or through one local defined once, never field-stored and never lent), each top-level part's
EL1 completion keeps only the inputs whose values the body can carry into that part. A sum
result, or any other return, keeps the whole reading. Stated facts and the failure reading are
unchanged, and so are the template's own published facts: only application contracts narrow.

Provenance invariant (BP-R236): a parameter's value reaches a result part only through an
operation the pass follows (copy, move, pass, field, payload, product, unary), or through an
operation it does not model (call, invoke, non-arithmetic binary such as `PointerWrite`,
`ViewReplace` and `GetMut`, field store, cleanup, await, closure), which joins every operand
into one shared pool that every lent local and every unmodeled result reads. A local is lent
wherever its place is lent (by address, or exclusively as a mutable span of it, per
`MirOperation`'s loan table) or passed to an unmodeled operation, so a write through a
derived view reaches the local it was lent from. The flow is
read from the body, never from type mention, so two parameters of one type stay distinct
(`Give2[Holder, Holder]` is precise; design S2 point 5 records this deviation from the spec
table).

## Mechanism
- `src/Buk.Mir/MirTemplateResultFlow.fs`: `partFlows` (flow-insensitive fixed point over finite
  root sets; blocks in body order, lent locals in LocalId order) and `narrow` (drops a part
  atom's parameter sources outside the part's flow; an atom left without sources is dropped).
- `applicationRelations` passes the split completion (`complete`: `narrow`, then the backing
  below) into `completedReading`; a split reading is bounded by
  `BodylessReading.partBound` (bodyBound with the whole-result widening applied within each
  top-level part instead, which would join the parts again if applied to the whole result).
- Per-part backing completion (CO-R165, wave-8): EL1 describes only borrowed paths, so an
  allocation-backed part without one (a callable or direct call's owned result beside a
  described part, `Entry.Value` of `Bag.Pull`) has no EL1 atom at all; the unsplit reading
  stated its backing only through the whole-result widening of a sibling part's backing
  sources. The split states it on the part: `BackedBy(Result.<part> <- )` the EL1 sources
  (the same `BorrowClassifier.parameterSources` list `completedReading` reads) whose root
  lies in the part's flow — a subset of the unsplit sources on a finer target, never a second
  source rule. A template falls back to the whole reading per template when a part cannot be
  stated exactly (its substituted type does not resolve or is still open, an
  allocation-backed part's flow is empty, or the EL1 sources are unknown while a part may
  need them); the export cross-check below stays the backstop, so an understated part fails
  SEM358 and never passes.
  Upper-bound invariant: a split contract's shared/backing atoms sit on part roots, because
  body inference names a value the body carried into a part at the place that value occupies
  (the whole part, or a sub-part of it), never at a signature leaf below it; only a part-root
  atom covers every atom inference can state for that part (rev-c3-2 F1: leaf atoms such as
  `Result.1.S` do not cover an inferred `Result.1`). The per-part widening carries
  `widenedToResult`'s precondition, so a contract with any other atom keeps its paths exactly
  as `bodyBound` leaves it: a split contract is never coarser than the unsplit one.
- One result per template body: a module-level `ConditionalWeakTable` keyed weakly on the
  immutable block list; the value is a pure function of (body, type catalog, result type,
  parameters, receiver flag), the catalog is compared by reference and the rest by value, and
  the entry dies with the body, so no product outlives its request.
- The return test also admits a product literal returned through one once-defined, never
  field-stored, never lent local (a deliberate extension of S2 point 4; pinned by `v-via-local`).
- The instance's export check (`BorrowExports.verifyResultContract`) compares each materialized
  application with its narrowed contract in the SemanticGeneric export verification, which runs
  in every mode including Production (a mis-split contract is MIR062 in-source and SEM358
  through the stated witness for an Explicit capsule application); the Instantiated verifier
  re-verifies in Paranoid/Shadow. Pinned by `SummaryProductionTests` (forged swap).

## Limits (named)
- A template returning another call's result (`Outer` forwarding `Give2`) is not a product
  literal and keeps EL1's whole reading (`fail/borrow-closeout/c3-x-outer-coarse`).
- A sum (`Option[Two[B, A]]`) is never split (`fail/borrow-closeout/c3-x-sum-unsplit`).
- A part produced by a call draws from every operand of that call and from the pool.

## Why sound
The pass over-approximates every path by which a parameter's value can reach a part: followed
operations carry their operand's flow, and every operation whose effect the pass does not see
joins the pool, which every lent place and unmodeled result reads. The instance body is the same
code: its inference names each carried value inside the part the pass assigned it to, under the
part-root atom the bound states, with sources the part's flow contains; the export check rejects
otherwise.
