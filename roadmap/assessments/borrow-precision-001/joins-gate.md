# BORROW-PRECISION-001 T4.3: the boundary-join gate (FN3 stage 1; C12, C13)

Member JOINS. Base `ffe430cce` (the soundness bundle tip). This record replaces the truncated audit
file S4 for the boundary-inference surface. It lists every candidate class with a verdict and its
specimens, and drafts the FN3 stage-2 row. It changes no compiler code and no verdict: every
specimen is pinned at today's outcome.

Verdicts: **A PROVEN-FINITE**, **B PROVEN-FINITE**, **C REFUTED**, **D UNRESOLVED (not a join
class)**. The draft FN3 stage-2 row names only A and B.

## 1. Method and evidence

- Every specimen was built and, when accepted, run natively and under
  `BUK_RUNTIME_ORACLE=poison-quarantine-v1` with the base compiler (the `ffe430cce` Release build;
  probe runner `.buk/jp/run.sh`, ignored, kept in the worktree). Exits are read through pwsh.
- Pins: `tests/corpus/fail/borrow-joins/`, `tests/corpus/run/borrow-joins/` and the package case
  `tests/corpus/fail/modules-joins-opaque-mixed/`. Each header says which class it belongs to and
  what it must become if that class is ratified. Pins that already existed are cited, not copied.
- Where a claim rests on reading code, the function is named. Line numbers are not used.

## 2. The boundary-inference surface, re-derived from code

**G1. Descriptor canonicalisation** (`RelationDescriptor.create`, `BoundaryRelations.fs`).
Shared-borrow and backing source sets of one target are merged, deduplicated and sorted, so
splitting or reordering sources never changes identity. An `ExclusiveBorrow` conflicts
(`ConflictingBoundaryBorrow`, SEM201 at a declaration) with any `SharedBorrow` on an overlapping
place (ancestor, descendant or equal) and with an `ExclusiveBorrow` on an overlapping place with a
different source list: separate exclusive facts are conjunctive, and only one atom's list states
"any of these" (RE1). A `Disjoint` of overlapping places is contradictory.

**G1. Refinement** (`refinesWith`, shared by `refines` for callable types and
`refinesConformance` for conformance members, CONFREF1). Allocation backing is filtered by the
mode; a listed invalidation of a source the actual contract does not borrow is dropped; an EL1
shared ceiling met by a whole-path transfer is dropped (`transferredInstead`); retention is an
upper bound. The core then requires **equal canonical fact counts** and coverage **both ways**:
every actual atom is matched by an expected one, and every expected atom by an actual one (C12).
`matches` allows a narrower target and fewer sources, and a cross-kind match (shared requirement
met by an exclusive supply, and the reverse) that is sound only because no contract boundary admits
a shared borrow of a writable path (`BodylessReading.sharedOnWritable`).

**G1. EL1** (`BodylessReading`). `borrowedPaths` walks the result type's `BorrowShape`; opaque
types, storage owners (Box, List, OwnedArray, Shared, ...), fixed arrays and callables are one path
(`BorrowClassifier.createOver`: `carriedShape`). A type already on the walk stack reads as
borrowing nothing (the recursion cut, `Some [], false`). Each path is read by EL1 rules 1-3.

**G2. Inference joins** (`InferredBorrowOrigin.relationsOf` / `inferredRelations`,
`SemanticModel.fs`; `MirRelationInference.inferFrom` and `publicPath`). A body's per-path state is
the set of `(source, origin)` pairs over its boundary inputs, origin in {Look, Change, Backing,
Transfer, Take}; `publicPath` cuts a path at an opaque type, a storage owner or a fixed array.
`relationsOf` maps a path's set to atoms: all Look -> one `SharedBorrow`; all Change -> one
`ExclusiveBorrow` (RE1 alternatives); Take of a view-free value -> `Owned`; a **Look/Change mix ->
`MixedBorrowAuthorities` (SEM410, C13)**; other mixes -> unavailable. Backing and transfer sources
add `BackedBy`.

**G2. SCC budgets** (`MirSummaryScheduler`). Components are solved callees first from the bottom
state; passes re-infer members whose reads changed; inference is monotone in callee contracts, so
the fixed point is the least one. A component that exhausts its pass budget takes its
conservative ceiling (`ceiling` = the completed EL1 reading of its own signature), which is then
checked like a stated contract (fail closed).

**G3. Reduction-failure channels.**

| Id | Producer | Meaning |
| --- | --- | --- |
| SEM355 | `DeclarationCompletion` | an interface slot path has no EL1 reading, or stated facts name no valid source |
| SEM356 | `MirSummaryScheduler` (`refinesConformance`), `MirSourceDiagnostics` | a conformance member does not refine its slot |
| SEM357 | `BodyBinding` | a call or coercion through a callable value whose result path has no reading |
| SEM358 | `BorrowExports` (P6) | a return borrows from a source outside the function's stated relation |
| SEM359 | `MirSummaryScheduler.callableMismatch` (`CallableContract.admits` -> `satisfies` -> `refines`) | a callable coercion does not refine the callable type |
| SEM410 | `relationsOf` (`MixedBorrowAuthorities`) | a fully resolved Look/Change mix on one public path (Unsupported) |

**G4. Unspecified versus independent in every `.bki` container.** A function contract is
projected admitted and complete (`ProjectionDeclarations`, `ProjectionSourceIndex`). A callable
type stores an unspecified descriptor as an empty relation-hash list and an independent one as the
hash of the empty descriptor (`ProjectionIndexVerify.relationFacts`, `ImportedTypeCatalog.resolve
Relations`, the callable identity recipe); the two never coincide. Imported generic applications
start unspecified and are completed at instantiation (`ImportedGenericHir`,
`ImportedDeclarations`). `refinesWith` refuses an unspecified side; `satisfies` lets an
unspecified requirement accept only a contract without retention. No container reads unspecified
as independent.

## 3. Class A: split-atom refinement

**Shape.** An implementation whose contract is covered by the required one but has a different
atom count: it borrows on fewer result paths (a field the implementation leaves `.None` or owned),
or splits a coarse atom into narrower ones. Today the equal-count and reverse-coverage rule refuses
it at callable coercion (SEM359). Conformance members are already accepted in the observed shapes
(`slot-fewer-atoms-member` runs 42).

| Specimen | Today | If ratified |
| --- | --- | --- |
| `fail/borrow-joins/callable-fewer-atoms` (named function to a typed local) | SEM359 | run 42 |
| `fail/borrow-joins/callable-fewer-atoms-closure` | SEM359 | run 42 |
| `fail/borrow-joins/callable-fewer-atoms-parameter` (callback parameter) | SEM359 | run 42 |
| `fail/borrow-joins/callable-owned-for-borrowing-reading` (borrows nothing) | SEM359 | run 42 |
| `fail/borrow-joins/recursive-type-callable-fewer-atoms` (Box-recursive result) | SEM359 | run 42 |
| `fail/borrow-joins/callable-fewer-atoms-twin` (unsafe twin: writes `x` while `t.B` is used) | SEM359 | SEM202 |
| `fail/borrow-joins/recursive-type-callable-fewer-atoms-twin` (unsafe twin) | SEM359 | SEM202 |
| `run/borrow-joins/callable-equal-count-accepted`, `callable-subset-sources`, `slot-fewer-atoms-member` | 42 | 42 |

**Safety argument** (`borrowing.md`, "Boundary relation algebra": every finite source set is an
upper bound and callers loan every listed source with the atom's authority; "Refinement and
joins": a supplied contract refines when it satisfies every required guarantee and stays within
the dependency ceilings). Callers through a callable type loan by the type's contract, never the
implementation's. So an implementation that borrows on fewer paths, or on narrower paths from
fewer sources, makes callers keep more loans than needed, never fewer. The reverse direction is
needed only for positive guarantees: `Disjoint` (callers rely on it to hold two exclusive views)
and `Owned`. Everything else in the algebra (`SharedBorrow`, `ExclusiveBorrow`, `BackedBy`,
`InvalidatedBy`, `RetainedUntil`, `GenerationBound`, `NoSuspendWhileLive`, `CrossingRequirement`)
only restricts callers or bounds dependencies.

**Proposed rule (no new atom, no `.bki` change).** `refines` (callable types, P7 instance checks)
drops the equal-count rule and the reverse coverage for upper-bound atoms: every actual atom must
still be matched by an expected one (existing `matches`), and every expected `Disjoint` and
`Owned` must still be matched exactly. The `transferredInstead` and invalidation exemptions become
special cases of the rule and are deleted (one owner). `refinesConformance` keeps CONFREF1's
same-loans reading unless T4.4 shows the same argument applies; the class is ratified for callable
coercion first.

**Finiteness and decidability.** Descriptors are finite canonical lists; the check is a pairwise
`covers` test over them (quadratic in the atom count, bounded by the result paths times the
boundary inputs). No fixed point, lattice or new normal form is involved; identity is untouched
(callable-type identity keeps the completed EL1 reading).

**Unsafe twins that must stay rejected.** An actual atom outside the ceiling (another source, a
wider path, exclusive where only a read-only shared ceiling exists on a writable path) stays
SEM359; under EL1 every lending input is already in the reading, so these are reached only through
stated callable facts and are covered by raw descriptor tests in T4.4 (`BorrowRelationTests`). A
missing `Disjoint` or `Owned` stays refused. The consumer twins above become SEM202.

**Verdict: PROVEN-FINITE.**

## 4. Class B: mixed shared/exclusive authority on one public path

**Shape.** One result path whose origins are Look from some inputs and Change from others. It
arises only where `publicPath` collapses a composite: an opaque type, a storage owner, a fixed
array, or a generic Take transfer that collapses a field-visible value onto the whole result.
On a leaf path it cannot arise: a `Span` derived from a Change input reads as Look (EL1a), and a
write token derived through shared access cannot leave a function as a result.

| Specimen | Today | If ratified |
| --- | --- | --- |
| `fail/opaque-admission/mixed-opaque-valid` (existing; worked example) | SEM410 | run 42 |
| `fail/opaque-admission/mixed-opaque-write` (existing; unsafe twin: writes the shared source) | SEM410 | **SEM202** |
| `fail/borrow-joins/opaque-mixed-exclusive-source-read-live` (unsafe twin: reads the exclusive source) | SEM410 | SEM202 |
| `fail/borrow-joins/opaque-mixed-exclusive-source-twice` (unsafe twin: second exclusive pass) | SEM410 | SEM202 |
| `fail/borrow-joins/opaque-mixed-write-through` | SEM410 | run 42 |
| `fail/borrow-joins/opaque-mixed-forwarded` (composition) | SEM410 | run 42 |
| `fail/borrow-joins/array-mixed` (fixed-array collapse) | SEM410 | run 42 |
| `fail/borrow-joins/generic-transfer-mixed` (generic Take identity) | SEM410 | run 42 |
| `fail/borrow-joins/opaque-same-source-mixed` (one Change input both ways) | SEM351 | run 42 (normal form: exclusive from it) |
| `fail/borrow-joins/opaque-mixed-stated-pair` (the proposed summary, hand-written) | SEM201 | run 42 |
| `fail/modules-joins-opaque-mixed` (cross-module, public-prefix rule) | SEM410 | run 42 |
| existing `fail/opaque-admission/mixed-{explicit,generic,nested}-producer`, `mixed-callable-coercion`, `fail/diagnostics/ds1-irreducible-return-loop-before-tail` | SEM410 | per T4.4 (the callable coercion stays SEM359: the EL1 reading differs) |
| `run/borrow-joins/visible-pair-separate-paths` (field-visible spelling) | 42 | 42 |
| `fail/borrow-joins/visible-pair-{shared-source-write,exclusive-source-read-live}` | SEM202 | SEM202 |
| `run/borrow-joins/{opaque-exclusive-only,opaque-change-source-shared-only,union-payload-separate-paths}` | 42 | 42 |
| `fail/borrow-joins/leaf-token-look-change` (leaf argument: a Look token cannot be returned) | SEM207 | SEM207 |
| `run/borrow-joins/leaf-span-look-change` (leaf argument: a read-only leaf reads shared from both) | 42 | 42 |

Cross-package and source-free: `BorrowRelationNativeTests` "artifact-only opaque shared result
preserves both sources and mixed producer rejects before publication" runs the honest two-shared
opaque producer source-free (43, and SEM202 on each source) and pins the mixed producer's
pre-publication SEM410. T4.4 adds the mixed producer's source-free consumer and its twins there.

**Safety argument** (`borrowing.md`: callers loan every listed source with the atom's authority
until the value's last use; nested paths of an opaque collection normalize at its public prefix
while preserving every distinct backing origin). The consumer cannot see inside the collapsed
path; everything reachable through it lives in the referents of the shared sources or of the
exclusive sources. Loaning the shared sources shared and the exclusive sources exclusive for the
value's life therefore covers every access the producer's API can make through it, whichever source
backs which hidden part. A write token reached through the value is one the producer built from an
exclusive source, since a downgraded token cannot leave a function. The two atoms are a conjunctive
claim about distinct sources, which is what separate atoms already mean; they are not alternatives.

**Proposed summary and `.bki` form (no new atom kind, no codec change).** The canonical normal form
of one path `p` is `SharedBorrow(p, S)` plus `ExclusiveBorrow(p, X)` with `S` and `X` non-empty,
sorted and disjoint (`S := S \ X`: exclusive subsumes shared for one source), beside the usual
`BackedBy(p, S ∪ X ∪ backing)`. For `Make(change s: Impl, a: Span[u8]): P` the `.bki` atoms are
`shared|o|p1`, `exclusive|o|p0` and `backed|o|p0,p1`. The source spelling is the existing pair
`[borrows(result, a), borrows(result, s)]`, today refused as `ConflictingBoundaryBorrow`.

**Finiteness and decidability.** The per-path state is a pair of subsets of the boundary inputs, so
the lattice has finite height (at most `2n` additions for `n` inputs); joins are unions followed by
the normalization above, which is idempotent and order-independent. Inference stays monotone, so
the SCC least fixed point exists and is reached within the existing pass budget; budget exhaustion
keeps today's EL1 ceiling, which never states the mix, so an exhausted mixed component stays
rejected (fail closed). EL1 is unchanged: no slot or callable type is ever read as mixed; it can
only be stated.

**Obligations for T4.4** (each found by this gate, each a forged or twin test):
1. `create` admits the pair only on one exact place with disjoint, non-empty sets; an ancestor or
   descendant overlap, a shared source repeated as exclusive, and two exclusive atoms stay
   `ConflictingBoundaryBorrow`; the `.bki` reader refuses the same forged forms.
2. `sharedOnWritable` and `CallableContract.admits` accept a shared atom on a writable path only when
   the same descriptor has the exclusive partner on that exact place.
3. Refinement on a mixed path matches atoms kind for kind. The cross-kind match is unsound there:
   a supplied `ExclusiveBorrow(p, [t])` from a Look write token `t` would otherwise meet a required
   `SharedBorrow(p, [t])`, so callers would loan `t` shared while the value holds its referent
   exclusively.
4. `lending` and the caller's loan issue keep one loan per atom (shared for `S`, exclusive for `X`);
   `resultOrigins` composes the pair as Look and Change origins, so forwarding stays exact.
5. Failure and panic exits of a mixed producer and consumer keep their verdicts; generic, capsule
   and callable forms agree.

**Verdict: PROVEN-FINITE.**

## 5. Class C: the EL1 recursion-cut repair

**Claim examined.** `borrowedPaths` reads a recursive occurrence as borrowing nothing; if a
borrowed path could lie under it, EL1 would under-describe the result (fail open), and a cut type
could hide a false rejection.

| Specimen | Today |
| --- | --- |
| a struct, view struct or Option holding itself inline (probes c01, c02) | SEM044 "recursive value layout" |
| an enum carrying a payload (probe c03) | SEM068 |
| `fail/borrow-joins/recursive-type-slot-source-write` (Box-recursive result, slot) | SEM202 (correct) |
| `run/borrow-joins/recursive-type-slot-valid` | 42 |
| `fail/borrow-joins/recursive-type-callable-fewer-atoms` | SEM359: class A, not the cut |

**Refutation.** A type can reach itself only through an owner (Box, List, OwnedArray) or a pointer,
because inline recursion is SEM044 from source and ABI003 at layout planning for any imported
graph. Owners, pointers, opaque types and fixed arrays are one EL1 path (`carriedShape`), so the
walk never re-enters a type through composites alone, and the cut is unreachable in any program
that produces code. No program is rejected because of it, and no reading is weakened by it.
The one rejection in its neighbourhood belongs to class A.

**Verdict: REFUTED** (no repair, no T4.4 work).

## 6. Class D: write tokens held inside an aggregate (coordinator addition)

**Shape.** The soundness bundle's `residual/token-inside-aggregate-callee-store`: a callee stores a
value through a write token held inside a taken aggregate (or reached through another token's
referent). The valid twins are rejected fail closed (SEM351) because no caller-side retention
reaches that referent (BP-R89 to BP-R92).

Specimens (existing pins, `tests/corpus/fail/memory-safety/scratch-claim-container-token-*`): the
valid twins `aggregate-self-field-outer`, `aggregate-two-tokens-outer`, `tuple-self-field-outer`,
`tuple-self-field-forward-outer`, `aggregate-claim-{sibling-token,token-input,span-input}-outer`,
`held-token-claim-source-outer`, `aggregate-nested-token-outer`, `nested-token-referent-outer`,
`nested-token-other-input-outer`, `aggregate-token-allocator-outer` (all SEM351 today, sound),
and their unsafe twins j1, j2, x11, x8, n1, n3, n4, n5, z1, z2, z4, z6 (the same names without
`-outer`; wrong code on `62e65c837`, SEM351 now).

**Assessment.** Admitting a valid twin needs a retention whose target is the referent of a token
at a path inside a Take input. The algebra has no such place: retention targets are whole Change
inputs (SEM201 otherwise), and places name paths, not referents. The summary would need a new place
kind plus caller-side tracking of each aggregate token's origin. That is a NEW mechanism about
retention, not a joined result summary, so it is outside FN3. Its finiteness is plausible (paths
are bounded by the type), but its caller-side authentication is undesigned.

**Verdict: UNRESOLVED; not a join class.** The row stays the census residual (NEW, T4.2).

## 7. Observations outside the classes (for the owners named)

- **O1** (diagnostics, BORROW-WITNESS-001): SEM201 for a conflicting stated pair prints the internal
  record, `[ConflictingBoundaryBorrow { Root = ResultRoot Path = [] }]`
  (`fail/borrow-joins/opaque-mixed-stated-pair`).
- **O2** (RESIDUALS T4.2 or diagnostics): a stated `borrows(result, ...)` without `backed_by` makes
  every return SEM358 "borrows from a source outside the function's stated result relation", even
  when the source is listed; with `backed_by` the same bodies run 42 (probes a01, a11, a12 and their
  `b` forms). Either the message is wrong or the borrow atom should imply its backing.
- **O3** (SEM410 owner): the same-source opaque mix is SEM351, not SEM410
  (`fail/borrow-joins/opaque-same-source-mixed`).
- **O4** (PLACES, BORROW-PRECISION-SURVIVORS-001 survivor 2): a generic Take identity collapses a
  field-visible result (`fail/borrow-joins/generic-transfer-mixed`). A field-precise transfer
  reading would accept it without class B.
- **O5** (diagnostics): the SEM359 text for a named function lists "the captured environment",
  which a named function does not have.
- **O6** (diagnostics): in the package case `fail/modules-joins-opaque-mixed`, SEM410 at the
  `internal func Make` of module `Parts.Api` names the producer "a closure" instead of `'Make'`
  (the single-module form names `'Make'`).

## 8. Draft FN3 stage-2 row (for the coordinator's ruling under BP-R94 item 2)

> FN3 stage 2: joined boundary summaries are ratified for exactly two classes. **(A) Upper-bound
> refinement for callable types:** a supplied contract refines a callable type's contract when every
> supplied atom is covered by a required one; the equal-count rule is removed, and required `Disjoint`
> and `Owned` guarantees still need an exact supplied match. **(B) Mixed authority on one public
> path:** one `SharedBorrow(p, S)` and one `ExclusiveBorrow(p, X)` on the same place, `S` and `X`
> non-empty, disjoint and canonical, inferred where a path's origins mix and accepted when stated;
> callers loan `S` shared and `X` exclusive; overlapping places and repeated sources stay
> conflicting; refinement on such a path matches kind for kind; EL1 never reads it. Both use existing
> atoms and `.bki` rows. The EL1 recursion cut (C) is refuted, and write tokens inside aggregates (D)
> are a NEW retention mechanism outside FN3. There is no general principal-summary promise.
> Evidence: `roadmap/assessments/borrow-precision-001/joins-gate.md`.
