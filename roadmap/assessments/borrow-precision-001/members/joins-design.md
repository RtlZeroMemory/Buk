# JOINS design note (T4.3, then T4.4)

**Owning functions.** `RelationDescriptor.create` (conflict rule: a shared and an exclusive
borrow on overlapping places are `ConflictingBoundaryBorrow`), `RelationDescriptor.refinesWith`
(equal canonical fact count plus coverage both ways; C12), `BodylessReading.borrowedPaths` (EL1
paths; a recursive type on the walk stack reads as borrowing nothing), `InferredBorrowOrigin
.relationsOf` (`SemanticModel.fs`: a Look/Change origin mix on one path is
`MixedBorrowAuthorities`, SEM410; C13), `MirRelationInference.publicPath` (the opaque and
collection-owner prefix cut), the projection codec (`ProjectionEncoding.parseRelationAtom`),
and `SignatureBinding` (`borrows` with mixed source modes is refused).

**Data flow.** Body MIR -> origins per result path -> `publicPath` collapse -> `relationsOf`
-> descriptor (`create`) -> P6 export check -> `.bki` atoms -> consumer `lending`/loans.
Slots and callable types: EL1 reading -> descriptor; members/coercions -> `refinesWith`.

**T4.3 method.** For each class: read the owner, write specimens (rejected-today program with
its exact diagnostic, unsafe twin, proposed summary and `.bki` atoms, cross-package source-free
form for the opaque class), run them on the base compiler (natively and under the oracle when
accepted), pin them in `tests/corpus` with today's verdicts, and argue finiteness/decidability
or refute. The token-inside-aggregate shapes (coordinator addition) are assessed as a class
too; they concern retention through aggregate token fields, so the expected verdict is "not a
join class" (NEW caller-side retention), recorded with the bundle pins as specimens.

**Working hypotheses (to be proven or refuted, not assumed).**
- Class B: the normal form "one `SharedBorrow(p, S)` plus one `ExclusiveBorrow(p, X)` on one
  exact opaque public path, `S ∩ X = ∅`" is finite (bounded by the boundary's inputs), needs no
  new atom and no new `.bki` row kind; the consumer loans S shared and X exclusive, which is an
  upper bound of every access the producer API can make through the value. Risks: a writable
  leaf path (must not be reachable: the class is restricted to opaque/owner-collapsed paths),
  overlap of prefixes, refinement against slots, composition through a lending call.
- Class A: allowing several narrower actual atoms under one expected atom. Risk: guarantees
  (`Owned`, `Disjoint`) and invalidation must stay exact; loans read through the slot must
  equal the member's or be stronger.
- Class C: the cut is fail-open only if a borrowed path can lie under a recursive occurrence
  that is not behind an owner; first establish reachability.

**Contracts from other members.** None for T4.3 (no code change). T4.4 touches
`BoundaryRelations.fs`, `SemanticModel.fs` (`relationsOf`) and the codec; QUESTION before
editing shared owners (`BorrowForwarding.incomingDependencies`, `tokenStore` per coordinator).

**KILL plan.** A class with no finite normal form, or whose unsafe twin cannot be kept
rejected source-free, is REFUTED or UNRESOLVED and gets no T4.4 work. No class qualifies ->
the member is struck and recorded (plan §8). Two failed approaches to one invariant stop it.

**Evidence plan.** Specimens on the base compiler with exits (native, oracle); corpus pins;
for T4.4: focused selections in both verification modes, corpus slices, matrix sample with
BP-R38 moves, source-free native cases in `BorrowRelationNativeTests`, hostile descriptor tests,
soundness bundle unsafe sets on both compilers, `check`.
