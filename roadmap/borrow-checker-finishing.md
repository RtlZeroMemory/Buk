# Borrow Checker Finishing Story

This document owns the Phase-8 precision/expressivity finish for Buk borrowing.
The validated Phase-3 Borrow Core remains the foundation and is not reopened or
replaced. Normative user semantics live in `language/borrowing.md`; compiler
algorithm ownership lives in `compiler/borrow-solver.md`.

This is a design freeze, not an implementation receipt.

## Mission

Buk already has substantially more than lexical borrowing: one typed
least-fixed-point relation solver owns NLL last-use liveness, place-sensitive
loans, two-phase `Change`, shared-claim backing releases, resources,
fallible-Take disposition, pending operations, suspension crossing, FFI
retention, scoped children, guards, channels, and synchronization facts.
Region/generation backing invalidation, arena marks and rewinds and raw
place-disjointness inputs had no production producer; BORROW-CORE-001 T2.5
(decision FN4) deleted them from `Relations.solve`. Generation-bound loans and
the reset and rewind access kinds remain (`compiler/borrow-solver.md`,
"Implemented solver input").

The finishing goal is therefore **not "add Polonius"** and not a second borrow
checker. It is to finish the same solver along the remaining precision axes that
matter to real systems code:

1. full edge/path-sensitive conditional reborrowing;
2. public access/view summaries so disjoint places remain disjoint across calls;
3. bounded symbolic disjointness/partition proofs for fields, ranges, indices,
   splits, iterators, and parallel partitions;
4. discriminant-sensitive place refinement and strong updates for sums and
   partially initialized aggregates;
5. safe internal backing/self-reference only where address/backing stability
   makes it genuinely movable without `Pin`;
6. static provenance continuity through safe/raw boundaries, without pretending
   arbitrary unsafe pointers are proven;
7. source-free summaries, diagnostics, and performance/cutoff as first-class
   requirements.

The north star is:

> **Accept every program the finite Buk ownership/alias discipline can prove,
> without adding lifetime syntax, runtime borrow state, a general theorem
> language, or optimizer-sensitive semantics.**

## Strategic placement

This is a Phase-8 dependency gate named `BORROW-FINISH-001`.

Implementation order in Phase 8 is:

```text
HKT / constructor interfaces
  -> specialization
  -> BORROW-FINISH-001
  -> Shared / Weak
  -> broader concurrency / lock order
  -> semantic meta
  -> open sums / generative domains
  -> Smart FFI / temporal / SIMD / parallelism
```

HKT and specialization are not semantic prerequisites for the solver, but this
placement avoids interrupting the already-sequenced generic work and ensures
advanced ownership/concurrency/parallel features build on the finished borrow
model rather than forcing another checker migration later.

No later concurrency, Shared/Weak, retained-callback, or parallel-iteration
implementation may create a second alias/ownership analysis to compensate for a
missing rule here.

## 1. Full flow/path-sensitive conditional loans

The current solver already propagates liveness and subsets over CFG points. The
finish makes conditional origin/loan propagation **edge-sensitive** rather than
joining every conditional borrow as though it were simultaneously live.

Canonical internal facts may include:

```text
edge_reachable(Edge)
loan_live_on_edge(Loan, Edge)
origin_contains_on_edge(Origin, Loan, Edge)
subset_on_edge(Origin, Origin, Edge)
loan_killed_on_edge(Loan, Edge)
```

The exact physical representation is compiler policy. The semantic requirement
is that a borrow returned from one branch does not poison a mutually exclusive
branch where that borrow is absent.

Required accepted classes include:

- get-or-insert / lookup-or-mutate patterns;
- conditional mutable reborrowing;
- linked traversal with branch-local reborrows;
- lending-iterator filtering;
- loops whose prior-iteration loan is dead on the backedge that creates the
  next loan;
- branch-specific failure/Panic cleanup paths without false loan extension.

This remains least-fixed-point dataflow. Do not add user lifetime variables or
source-level path predicates.

## 2. Access/view summaries across calls

Place sensitivity should survive a function boundary when the public contract
actually guarantees it. A `change self` receiver is not forever equivalent to
"may mutate every byte of self" when the implementation/public contract proves
it changes only one stable place.

Each callable may therefore infer/project a finite **AccessSummary** over public
places:

```text
Look(place)
Change(place)
Take(place)
Invalidate(place or backing)
Retain(place)
```

Body-bearing code normally writes nothing. The compiler infers the smallest
stable summary needed by callers. Bodyless/interface/foreign boundaries provide
a sufficient explicit summary only when coarse whole-parameter access would
reject legitimate composition.

Normal source should stay rare and compact, for example through the existing
fact-clause family rather than a new lifetime language:

```buk
func Bump(change self)
    [access change self.Counter];
```

Exact spelling may be implemented only when a bodyless/public case needs it;
inferred/projected normalized facts are semantic truth.

This enables cases such as one live borrow of `self.Config` while calling a
method that changes only `self.Counter`.

Access summaries are conservative contracts, API-diff relevant when public,
and source-free projectable. A specialization/implementation may be narrower
than its published ceiling but never broader.

## 3. Finite disjointness and partition proofs

Field sensitivity alone is not enough for slices, arrays, chunks, SoA columns,
and parallel partitions. Extend the same solver with a bounded compiler-owned
**Disjointness/Partition** proof domain.

Stable local/projection truth may include:

```text
Disjoint(place, place)
PartitionMember(place, partition)
PartitionOf(partition, source)
```

Only `Disjoint` need become a public boundary relation when a source-free caller
must know two returned exclusive views do not overlap. Partition identities are
normally local witnesses/tooling facts unless an abstract API genuinely needs
one.

Accepted proof sources are finite and auditable:

- distinct non-overlapping struct fields;
- distinct active sum payload projections under a proven discriminant;
- constant distinct fixed-array indices;
- compiler-proven non-overlapping half-open ranges;
- `SplitAt`/split-view APIs whose implementation proves the split point and
  source extent;
- chunk/window APIs with compiler-known stride/extent contracts;
- iterator items whose protocol publishes an authenticated unique-partition
  relation;
- structured parallel partitions created by the standard partition owner;
- trusted/FFI facts only when authenticated at the boundary.

The arithmetic proof domain is intentionally small: constants, checked
`usize` affine bounds/intervals, inequalities already proven by control flow,
and canonical range relations. There is **no general SMT solver**, nonlinear
arithmetic theorem proving, user proof script, or arbitrary proposition syntax.
When the finite domain cannot prove separation, the user restructures through a
split/partition API or an explicit unsafe/trusted boundary.

Example target:

```buk
let (left, right) = values.SplitAtMut(mid);
Use(change left);
Use(change right); // accepted: authenticated Disjoint(left, right)
```

A forged `Disjoint` in HIR/MIR/`.bki` rejects.

## 4. Discriminant-sensitive places and strong updates

The solver tracks sum-case refinement as a typed control-flow fact. A place
inside case `A` exists only on paths where the discriminant proves `A`; case
transition invalidates every live dependent place from the old payload.

Canonical internal facts may include:

```text
variant_active_at(Place, Case, Point)
variant_refined_on_edge(Place, Case, Edge)
strong_update_at(Place, OldCase, NewCase, Point)
place_initialized_at(Place, Point)
place_uninitialized_at(Place, Point)
```

This precision applies to:

- pattern matching and `is` refinement;
- conditional initialization;
- partial moves followed by reinitialization;
- union/enum state machines;
- fallible construction/cleanup;
- protocol/state owners generated by meta.

Strong update is admitted only under exclusive authority and when every loan or
resource obligation tied to the old state is dead/transferred/discharged. It
never silently discards a MustDrop obligation.

## 5. Safe internal backing without `Pin`

Buk should support useful internal references where its existing backing model
can prove them, rather than adding a universal `Pin` type or lifetime glyphs.

The rule is **backing stability, not self-reference syntax**.

A stored view may be backed by another place owned by the same logical object
when all of the following hold:

1. the backing is initialized before the internal view is created;
2. the view's `BackedBy`/generation/invalidator facts are explicit compiler
   truth;
3. moving the public owner does not move the addressed backing, **or** the owner
   is itself prevented from relocation while the internal view is live;
4. cleanup destroys dependents before backing;
5. partial construction/failure cannot expose an incompletely bound object;
6. Take/field replacement/strong update cannot invalidate the backing while the
   internal view remains live.

The paved case is an owner handle whose separately allocated payload has a
stable address. Moving the small owner handle is fine because the backing
allocation does not move.

Inline self-references inside a freely movable aggregate remain rejected unless
the compiler can prove owner-relative relocation cannot occur. There is no
"trust me, pinned" safe API.

Existing `BackedBy`, `GenerationBound`, invalidator, place-relocation, and
cleanup rules remain the semantic vocabulary; this feature adds construction
and closure verification rather than a second reference kind.

## 6. Static provenance continuity

Borrow checking and unsafe aliasing should share one compile-time provenance
story even though unsafe code can still violate its contract.

Add an internal `Provenance` identity and verified lineage facts for addresses
created from authenticated places/backings:

```text
place_provenance(Place, Provenance)
raw_pointer_provenance(RawValue, Provenance)
provenance_derived(Provenance, Provenance)
provenance_exposed(Provenance, Point)
provenance_lost(RawValue, Point)
```

Supported pointer projection/arithmetic/reinterpretation preserves lineage only
when the operation's semantics justify it. Safe reconstruction of `View`/
`MutView` from a raw value still requires all ordinary facts:

```text
provenance
+ live backing
+ extent
+ initialization
+ alignment
+ access authority
```

Integer/opaque-foreign round trips or unsupported transformations lose static
provenance. They do not become safe merely because the numeric address happens
to match. Re-establishing a claim then requires the existing explicit unsafe or
authenticated foreign/trusted contract.

This is a compile-time proof model, not a promise that arbitrary unsafe code is
memory safe. Dynamic alias/provenance checking belongs to the separately
considered paranoid/runtime-safety mode and is **not** specified by this gate.

## 7. One permission model, not separation-logic syntax

Buk already has the user-facing permission model it needs:

```text
Look
Change
Take
ownership/resource obligations
shared/exclusive loans
```

The solver may internally use ideas equivalent to permissions/separation logic,
but the language does not add fractional permission syntax, user predicates,
proof terms, theorem tactics, or another effect system.

Shared observation is ordinary compatible shared borrowing. Exclusive mutation
is `Change`. Ownership transfer is `Take`. Disjointness proves that multiple
exclusive capabilities target separate places. Resource/typestate obligations
remain the existing `MustDrop`/`Discharge`/fallible-Take machinery.

This keeps the extra power in the compiler instead of normal source.

## 8. Projection and public boundary algebra

The public finite relation algebra remains closed and small. The only required
extension for this finishing gate is:

```text
Disjoint(place, place)
```

so independently returned exclusive views can remain provably non-overlapping
through `.bki` and interfaces.

Access summaries are a separate callable-contract class, not relation atoms.
Internal edge predicates, partitions, provenance IDs, discriminant facts, loan
ancestry, and arithmetic range state never cross the public boundary.

`.bki` projects only normalized stable summaries:

- existing ownership/backing/invalidation/generation/retention/crossing atoms;
- `Disjoint` when caller correctness requires it;
- callable AccessSummary;
- stable internal-backing relations for public types/views;
- no local provenance/loan/point IDs.

Hostile import must reject impossible or contradictory disjointness/access/
internal-backing facts before they enter local solving.

## 9. Interaction with meta

Semantic meta may inspect **stable public summaries**, not borrow-checker proof
graphs.

Allowed meta-facing facts include:

- ownership category;
- `MustDrop`/Discharge support;
- public boundary relations including `Disjoint`;
- public AccessSummary;
- stable backing/address category;
- crossing/NoSuspend contract.

Meta never sees `LoanId`, path predicates, partition worklists, internal
provenance IDs, solver points, or proof traces. Generated code is admitted
normally and the finished solver proves its local borrowing.

This lets generators select safe API shapes without turning them into borrow
checker authors.

## 10. Interaction with concurrency and parallelism

`BORROW-FINISH-001` is a prerequisite for the advanced concurrency lane.

Scoped threads/channels/locks continue using the same solver. The new
partition/disjointness facts allow:

- disjoint mutable fields across scoped children;
- array/slice chunk partitioning;
- ownership-safe SoA/ECS partitions;
- parallel Iterator items only when the iterator/partition owner proves unique
  non-overlap;
- locks guarding one abstract partition without conservatively blocking an
  unrelated partition.

Parallel iteration remains later and uses the one Iterator. The finish does not
itself create a thread pool, ParallelIterator, atomics, or synchronization API.

## 11. Diagnostics

Every rejection should identify the first missing proof class rather than say
only "borrowed value does not live long enough".

Examples:

```text
borrow is live only on branch A, but branch separation was lost here
```

```text
cannot prove `values[i]` and `values[j]` are disjoint
known: i < Count, j < Count
missing: i != j
help: use SplitAtMut / a partition API when separation is structural
```

```text
method call conflicts with `configView`
call may Change: self.Config, self.Counter
live loan: self.Config
```

```text
internal view prevents owner relocation
backing: self.Buffer (inline owner-relative)
help: materialize stable backing or end the view before Take
```

Diagnostics keep shortest source-linked witnesses and may render the projected
AccessSummary/Disjoint relation. Solver implementation IDs remain hidden.

## 12. Performance architecture

Precision must be demand-driven.

- cheap place/liveness/access checks run first;
- edge-sensitive origin propagation is evaluated only for bodies that need it;
- disjointness/range proof is queried only for an actual overlap conflict;
- summary inference caches by body/public-contract identity;
- source-free imports reuse verified summaries instead of re-solving dependency
  bodies;
- equal public summaries cut off dependent invalidation;
- relation/error worklists remain bounded and deterministic.

No "full theorem prover on every body" is acceptable. Compiler telemetry records
relation count, edge-sensitive fallback count, partition queries, proof depth,
and time. Adversarial tests include pathological CFGs/ranges to enforce bounded
behavior.

## 13. Acceptance

`BORROW-FINISH-001` validates only when executable evidence proves:

1. conditional mutable reborrows no longer suffer coarse branch joins;
2. linked/loop traversal cases exercise full edge-sensitive precision;
3. public AccessSummary permits disjoint-field composition across calls;
4. bodyless/interface access summaries round-trip source-free;
5. split mutable views preserve authenticated `Disjoint` through `.bki`;
6. constant/range/index disjointness works only inside the bounded proof domain;
7. forged/contradictory disjointness rejects;
8. discriminant-sensitive payload loans and case transitions are correct;
9. partial move/reinitialize and fallible cleanup preserve obligations;
10. stable separately allocated internal backing can support internal views;
11. movable inline self-reference remains rejected when relocation is possible;
12. static raw-pointer provenance continuity is preserved/lost honestly;
13. safe view reconstruction requires provenance + backing + extent + init +
    alignment + authority;
14. async crossing, FFI retention, arenas, Iterator lending, and existing
    Phase-3 behavior regress zero;
15. meta sees only stable summaries, never solver internals;
16. source/source-free decisions match;
17. hostile HIR/MIR/`.bki` cannot mint proof facts;
18. diagnostic witnesses name the missing proof class;
19. no normal-source lifetime/Pin/fractional-permission syntax was added;
20. measured compiler cost is bounded and explainable.

## Explicit non-goals

This gate does **not** add:

- runtime borrow counters;
- runtime bounds/UAF instrumentation beyond existing normal checks;
- Tree-Borrows/Stacked-Borrows-style dynamic checking;
- AddressSanitizer-like instrumentation;
- a paranoid runtime mode;
- lifetime glyphs or place-lifetime syntax;
- `Pin`;
- general SMT/theorem proving;
- user separation-logic predicates;
- arbitrary unsafe-code proof;
- a second concurrency/race checker;
- a second borrow checker.

Those runtime/debugging questions are intentionally separated so the static
finish remains zero-runtime-cost and can be reviewed independently.
