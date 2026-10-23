# C6 design: ownership precision (BORROW-CLOSEOUT-002-C6-001)

Base `3cf422e1c`. Extends BP-R181 (`closeout/designs/ownership-partial-move-and-disposition.md`). Matrix: `c6-matrix.md`.
## Invariants (one sentence each)
- **A, PARTIAL-MOVE (BB2).** On the path where a `take` of field `F` out of a plain owned struct `o` happens
  (owned local or Take parameter of a struct of this package: field visibility, not a shape rule; no `@cleanup`,
  no MustDrop root, not sealed), `o` becomes its remaining fields as ordinary owned locals, each reclaimed exactly
  once on every exit, and `o` is never usable whole on that path (the `is` false edge leaves `o` whole).
- **B1, disposition carriers (BB1, ten shapes).** On every failure edge a Take owner's disposition is the
  disposition of the one place holding it at that edge (the owner, or the carrier local it was moved into by an
  aggregate, a hands-back call result or a closure capture), and a path where a live, undisposed holder reaches a
  failure edge publishes nothing (SEM174).
- **B2, TakeConsumption.** A Take parameter is `Consumed` only when the same walk proves it disposed of on every
  path and never stored where it outlives the call; anything else is `MayRetain`, and every consumer (binder,
  HIR049, MIR057, source-free import) re-derives or verifies the fact, never trusts it.
- **B3, Keep3 (BP-R200).** A Take owner kept by a callee (`MayRetain`) through a write-authority argument rooted
  at caller-local storage is held by that root local, so its disposition is that local's (B1), never the callee's
  Committed. This does not separate Keep3 from the BP-R61 pin `Keep(w, take l)`: see Q1.
- **C, generic policy-discharged List (BP-R261a/b).** A `List[T]` whose payload is in MustDrop scope is the same
  owned MustDrop value as its concrete twin wherever source moves or registers it (visible `take`, `use`, incoming
  Take disposition); the BF-G3 ruling-A policy-discharged reading covers only the compiler's own registered reclaim
  of a body-local root.
- **D, generic cleanup instantiation (SEM095).** An implicit cleanup instantiated in a generic body is checked
  under that body's constraints, so a free function and a method with the same `requires` admit the same cleanup.

## Owners
- A: `BodyBinding` (`bindCondition` IsExpression, SEM124 field-transfer site, `o.G` rewrite in `bindPlace`/
  `bindExpression`), `BodyState.Splits` keyed by LocalId (the WIP f63e60871 keyed by text: a shadowing `o` would
  misroute), SEM422. No HIR/MIR/`.bki` fact; HIR ownership, MIR cleanup plan and MIR057 check the split locals.
- B: `FunctionSummaries` owner walk (ordered, carrier-aware; new file if over ~150 lines, CO-R4), its mirrors
  `HirCallContracts.analyzeCalls` (HIR049) and `MirCallContracts` (MIR057); `TakeConsumption` beside
  `TakeFailureDispositions` (model, `ProjectionEncoding`, `ImportedDeclarations`, `SourceFreeDependencies`).
- C: `BodyBinding.ownedDispositionQuery` callers: visible-take (ArgumentBinding SEM120, return sites) and `use`
  (SEM164) ask the unexempted query; SEM170 advice (`PatternBinding`) offers `use` only where admissible.
- D: the implicit-cleanup request behind `FunctionApplications.constraintProblem` gets the body's constraints.

## Unsafe twins (stay rejected; source-free in both modes where a fact crosses `.bki`)
A: moved-field use; whole read/take/return/change/borrow after split; split then whole use after a join; outer
owner split in a loop; `@cleanup`/MustDrop owner (SEM207); pending `defer` reading `o`; second split; discard of
a field (SEM174). B: every `fail/control/fallible-take-*` pin; failure edge between carrier creation and disposal;
carrier into a local container or escaping past a failure edge; forged `.bki` `Consumed`; SEM329 scratch form.
C: concrete twins unchanged, unconsumed generic Take List SEM170. D: the `fi12-*-temp` escape forms.

## Open questions (each with a recommendation)
- Q1 (B3): nothing sound separates Keep3 from the BP-R61 twin (both keep the owner in caller-local `arr` via a
  MutView). Recommend one rule: both accepted with the true fact (held by `arr`, no false Committed), the BP-R61
  pin moves to run/ with oracle evidence; twins: a retaining root escaping past a failure edge, the SEM329 form.
  Fallback: both stay SEM174, the Keep3 row re-argued as a correct conservative rejection.
- Q2 (C2): generic `return a;` of a Take `List[T]` (T: MustDrop) becomes SEM120, a public tightening (BP-R261b
  already calls it a false acceptance). Recommend: ship it with the rationale, decision row and ownership.md;
  fix any Std site in-branch (SB7). Rough grep: no Std generic Take List[T] under MustDrop; build will confirm.
- Q3 (B2): `TakeConsumption` is a new `.bki` field: C6 adds field, encoding, import refusal; CO-INT does the one
  format/identity step. Q4: SEM422 (reserved) for a whole use of a split owner. Recommend yes to both.

## Order, evidence, KILL
Order A (WIP, ~3 h) -> D (~1 h) -> C (~1.5 h) -> B1/B2 -> B3: deviates from BP-R181's A-then-B on purpose (D, C small
and independent; B is the risk). Box: prompt's 12 h from GO (CO-R7: 10 h). Each item: regression failing first,
twins, oracle builds (reclaim counters for A), focused once under shadow-assert, BP-R233 rerun of the OWNERSHIP/
BF-G3/FALLIBLE-TAKE probe sets; matrix sample once before READY. KILL: if B1 has not converged 3 h before the box
ends, B carries with NEW verdicts and A/C/D go READY; two refuted designs of one invariant stop that item.
