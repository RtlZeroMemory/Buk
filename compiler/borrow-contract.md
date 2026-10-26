# The borrow contract: facts, judgments, operation catalog and soundness statement

| Field | Value |
| --- | --- |
| Status | **draft**, written by the borrow audit of 25 October 2026 ([assessment](../roadmap/assessments/borrow-audit-2026-10/README.md)); cemented, cross-linked from `language/` and made the reviewers' surface by BORROW-FOUNDATION-001 member CONTRACT ([sprint](../roadmap/slices/BORROW-FOUNDATION-001.md)) |
| Owns | the contract between the type system and the borrow checker: the fact vocabulary, the judgments the checker computes, the transfer rule of every operation class, summary semantics, the soundness statement, the operation and type-property catalogs and the semantics-change checklist |
| Does not own | user-facing semantics (the `language/` owners, [borrowing](../language/borrowing.md) first) and the solver's internals ([borrow solver](borrow-solver.md)); where this document and a `language/` owner disagree, the discrepancy list in §8 names the resolution and the sprint lands it |
| Decisions | FOUNDATION-1..FOUNDATION-9 and CONTRACT-1..CONTRACT-6 in the [decision log](../development/decision-log.md) (proposed 25 October 2026; owner decisions recorded 2026-10-26; no row auto-ratifies) |

## 0. Why this document exists

The checker answered one semantic question in several places, each with its own model of the IR, and nothing
required them to agree: of 14 questions it asks, 2 had one producer, 5 had two and 7 had three or more. Of the 22
accepted-wrong-code defects found in October 2026, by mechanism (audit W4): 8 were a single producer's hand-written
list of IR forms missing the next form, 7 were facts no producer carried, 6 were two producers answering one question
with different models, 1 was a phase-order bug; by the counterfactual "one owner would have prevented it" (audit
W3), 10 of the 22. This document fixes the questions, their vocabulary and their rules once. Code is derived from
it: an analysis reads the catalogs and the one owner of each judgment; it never re-derives them.

Rule form (decision BP-R236, binding): every rule below is a *provenance invariant* over the judgments of §2,
never a list of operation names or type shapes. "A value constructed from parts views the union of what its
token-carrying parts view" is a rule; "`MirProduct`, `MirSumCase` and `MirFixedArrayValue` root at their parts"
is an implementation of it and belongs in the catalog's columns, not in an analysis.

## 1. Fact vocabulary

### 1.1 Boundary atoms (projected into `.bki`)

Owner text: [borrowing, boundary relation algebra](../language/borrowing.md#boundary-relation-algebra); code:
`src/Buk.Base/BoundaryRelations.fs` (one type, one validation, one reading module). Every finite source set is an
upper bound (RE1). Caller reading: what a direct caller does with the fact; through a callable type or interface
slot the undescribed paths are first completed by EL1 and the caller default applies for allocation backing
(CALLER-DEFAULT1).

| Atom | Meaning | Stated by | Inferred by | Caller reading | State on main |
| --- | --- | --- | --- | --- | --- |
| `Owned(place)` | the result path owns its value; external backing is not erased | `owned(result)` | P3 relation inference, published by the summary scheduler | no loan | live |
| `SharedBorrow(place, S)` | backed by one of `S`; one shared loan per source until the value's last use | `borrows(result, s)`, `.SharedFrom` | P3; EL1 for read-only undescribed paths (every lending source) | one shared loan per source | live |
| `ExclusiveBorrow(place, X)` | exclusive from one of `X`; admitted sources are Change inputs and directly held Look write tokens only (a Take source is refused: only `BackedBy` may name one, `BoundaryRelations.fs:247-249`, `:975-982`); two atoms on one place conjoin | `.ExclusiveFrom` | P3; EL1 rule 1 for a writable path with one exclusive-capable source (when that source is a Take transfer, the path is only backed by it) | one exclusive loan per source | live |
| `BackedBy(result, S)` as backing | the result lives in `S`'s allocations; a non-transfer source issues a backing loan (CRS1: a view-free result holds only that) | `backed_by(result, storage)` | P3; the caller default supplies it for callable and slot calls | backing loan per source | live |
| `BackedBy(result, take-input)` as transfer | the result carries the supplied value's dependencies and loans nothing of the argument's storage (BA1, BA11) | `backed_by(result, input)` | P3; BA11 at conformances | compose dependencies, issue nothing | live |
| `BackedBy(change-input, S)` as retention | the Change input keeps the retained value's dependencies after the call (BA8); Change sources for allocation backing only (CRS1); plain data never (PLAIN-RETENTION1) | `backed_by(self, value)` | P3 from stores into the Change input's reachable storage; callee check SEM351 | the retained value's loans move onto the container | live; the target set admits a `func change` environment in code before its design landed (D-02) |
| `PriorBackedBy(result, slot)` | the result is the payload `slot` held at entry (a `Replace` move-out); borrows nothing of the token place (FN2) | `prior_backed_by(result, slot)` | `payloadObservation` for `MirViewReplace` with proven entry lineage only | apply the prior payload's loans; through a further call: the token's exclusive borrow | live |
| `InvalidatedBy(place, event)` | a boundary event (NextChange, Reset, Rewind, Release) invalidates the place (DG2) | `.SharedUntilChange`, `invalidated_by` | P3 per parameter invalidation event | invalidate at the event | live |
| `Disjoint(p, q)` | two public places cannot overlap under the contract; producer-authenticated (MIR061), consumer checked structurally (BKI255) | `disjoint(result.Left, result.Right)` | partitions | pairs every loan of one target with every loan of the other | live; the `.ExclusivePartition` preset states one that nobody proves (D-10) |
| `FailureRelation(inner)` | one `Owned`/`SharedBorrow`/`ExclusiveBorrow`/`BackedBy` of the typed failure payload (FR1); stated sets are a ceiling over every fail exit (FAIL-EXIT1); frame escape rejected at every fail exit | `borrows(failure, s)`, `backed_by(failure, s)` | P3 at fail exits | read for an invoke's failure value only | live |
| `NoSuspendWhileLive(place)` | not live across a suspension | `no_suspend` (stated only; `SignatureBinding.fs:373`, decoded `ProjectionEncoding.fs:341`) | nobody infers it; the `await` check (SEM349/SEM350) consumes the crossing fact `NoSuspendRequired` from `MirFacts.crossingFactsForType`, a different atom | liveness check | live, stated; never body-inferred |
| `CrossingRequirement(place, fact)` | Share/Send/Sync/ThreadLocal/NoSend/NoSuspend/StableAddress needed to cross a context | treaty and trusted declarations | derived from types (`MirFacts.crossingFactsForType`), never from bodies | crossing check at the edge | live, type-derived |
| `RetainedUntil(place, event)`, `GenerationBound(place, binder)` | (documented) retained until an owner's release; bound to a generation (`borrowing.md:687-696` is `GenerationBound`'s worked example) | `.RetainedBy`, `generation_bound` | **nobody**; a stated `generation_bound` is accepted vacuously (audit W1 probe p18) | treated as "describes the result" only | **dead vocabulary** (D-09; proposed CONTRACT-2: delete; the FFI treaty property `retained-until` in `Ffi.fs`/`FfiTreaty.fs` is not this atom) |
| Access summary `{Look, Change, Take, Invalidate, Retain}` | which public places a callable may touch; implementations may be narrower, never broader | `[access change self.Counter]` ceiling | P5 (the parameter-mode rule; no fixed point today) | per-argument accesses; an unknown summary is *written* (CO-R171) | live; `Invalidate`/`Retain` decoded, never produced |
| Take retention `{HandsBack; RetainedIn}` | where a fallible Take owner may end after the call (an ownership disposition fact; B2) | - | binder today, MIR re-derivation checks it (MIR057); **target: MIR derives, the binder consumes** (FOUNDATION-5) | SEM174 / Committed / carrier decisions | integration branch only (projection-22) |
| Callable environment facts | the environment as an input of every invocation with the invocation's mode: retention on `func change`, transfer on `func take`, FR1 facts on callable types | callable type facts | - | - | designed (CO-R9); main refuses `func take` environments and admits a Change environment as a retention target (D-02) |

Contract states: Unavailable, Verified, Explicit (`BoundaryRelations.fs:142-145`; Provisional is private to the
summary scheduler's fixed point). A stated result fact is read as exact by direct callers (CALLER-DEFAULT1,
CO-R96), so Verified and Explicit differ for callers and `.bki` carries the bit (projection-22); [borrow solver](borrow-solver.md)
"Contract states" says the opposite and is rewritten by the sprint (D-01). An unstated slot refines by its
caller-default reading; a stated-empty `.Independent` stays exact (CONFREF1-U).

### 1.2 Body judgments (never projected)

The checker computes, for a body, the judgments below. Each has exactly one owner module (§5 and the
[target architecture](../roadmap/assessments/borrow-audit-2026-10/12-target-architecture.md)); every other
analysis reads that owner.

| Judgment | Written | Meaning | Owner (target) | Owners today (main) |
| --- | --- | --- | --- | --- |
| place | `place(v)` | root local plus projection path; distinct roots never overlap; aliasing across roots travels only through loans | `BorrowPlaces` | `BorrowPlaces` plus three private walks (`MirRelationInference`, `MirFlowVerification`, C12) |
| viewed storage | `V(v, path)` | the set of places a view, token, token-holding aggregate or call result views at a path; **set-valued**, never last-store-wins; an unresolvable write token is UNRESOLVED and rejects | `BorrowViewedStorage` (new, before inference) | `MirRelationInference.elementRootOf` and `BorrowIssue.valueViews` (two models; the #16-#22 class) |
| carried loans | `L(v)` | the loans a value carries, each with source place, authority and holder | `BorrowIssue` (issue), `BorrowForwarding` (flow) | same |
| backing | `B(v)` | the allocations and transfer sources the value depends on; element backing `EB(C)` for a container place | provenance owner (`BorrowRecovery` + the element table) | recovery scan, inference reading, element table (three readings) |
| written-through | `W(call, i)` | whether the call writes through operand `i`: a non-Look access in the callee's summary, or no summary (unknown = written) | `BorrowModel.callWrites` | one private rule on main; shared on C1 |
| element effect | `E(o)` | read, write, move-out, drain or replace of a container place's elements | the operation catalog | per-site arms; C1's `kindElements` table |
| hands back / take retention | `H(callee)` | whether a Take input may come back in the result or land in a storage position | `MirTakeRetention` (MIR derivation) | three hand-maintained disposition copies plus the binder producer |
| caller default | `D(callee, path)` | the sources an undescribed result path may live in | `MirRelationCatalog.callerDefaultSource` | three readings on main, one on the integration |
| access | `A(body)` | Look/Change/Take per public place | the access phase (callee-first, before relations: FOUNDATION-6) | the mode rule without a fixed point; P3 reads `None` for local callees |
| kills | `K(o)` | a whole-place definition is a strong update; partial projections, aggregate fields, element and token writes are weak updates | `BorrowAccesses` | same (plus the inference's own per-local join) |

## 2. Transfer rules per operation class

The rules state, for every class of MIR operation `o` with operands `a_i` producing `v`, how `V`, `L`, `B`, `W`,
`E`, `H` and `K` change. The catalog (§5) says which class every concrete operation belongs to; nothing else does.

- **R1 place.** A place stands for itself below the path: `V(load p, path) = {p ++ path}` when `p` holds a view or
  token; `V` of a plain-data place is empty.
- **R2 view-create.** An operation classified `Loan(authority, backing)` with a place-preserving operand views the
  operand's storage: `V(v) = storage(a)`, `L(v)` gains one loan of `storage(a)` with the classified authority at the
  classified result path (direct, or an Option payload), and `B(v)` gains the operand's backing when the
  classification says `HasBacking`. Which operations are view-creating is the catalog's `creates_loan` column, not
  this rule.
- **R3 partition.** An operation classified `ExclusivePartitionUse` (today `SplitAtMut` and `GetDisjointMut`,
  `MirModel.fs:1450-1451`) produces children that each view the parent's storage (`V(child) = V(a)`), carry an
  exclusive loan of it, keep the parent borrowed while any child lives, and are pairwise `Disjoint`. The
  compiler-known mutable-span iterator's `Next` is classified as an exclusive loan with an Option-payload result
  (`MirModel.fs:1339`), not a partition; two of its items live at once are accepted today on every tree without a
  proof (audit re-check probe r3), which is discrepancy D-27 and proposed row CONTRACT-6 (§8).
- **R4 project.** A field, case-payload or checked-index projection prepends its step to the path:
  `V(a.f, path) = V(a, f :: path)`; `L` and `B` are inherited.
- **R5 construct.** A constructed value (a product, a sum case, a fixed array, a closure literal: the catalog's
  `construct` kind) views the union of what its parts that view or hold a view view: `V(construct parts) = ∪
  V(part_i)`; `L` and `B` are the unions.
- **R6 pass and transfer.** A by-reference pass or a `take` transfer continues into its operand: `V(pass a) = V(a)`,
  `L`, `B` inherited; a move transfers the descriptor's backing and carried loans and erases nothing.
- **R7 payload-preserving operations.** An operation classified `PreservesPlace` continues into its operand for
  `V`, `L` and `B` (origin transparency is a catalog column, not a per-analysis list).
- **R8 consuming iteration.** A consuming iterator and its items view the source: `V(IntoIter a) = V(a)`; an item
  moved out carries the element's backing `EB(C)`, never the container's whole backing (BP-R230).
- **R9 calls.** `V(result)` is the union of `storage(arg_i)` for every `i` named by any lending (`SharedBorrow`,
  `ExclusiveBorrow`) or backing (`BackedBy`) result fact, continuing into `V(arg_j)` for a transfer source (as C1's
  CO-R174 fix reads them); an undescribed path reads by EL1 and the caller default `D`; a path with no reading
  loans every exclusive-capable source and is never independence. `L(result)` is one loan per listed source with
  the atom's authority until the result's last use (RE1).
- **R10 token write.** A store of `x` through a write token `t` (any operation whose catalog `writes_through_token`
  or `element_effect` says so, and any call with `W(call, i)` on the token argument) adds `L(x)` and `B(x)` to every
  place in `V(t)`: a retention when the place is an input's storage (published as `BackedBy(input, sources)`), an
  escape when the place is frame-local or region-local and reaches an exit. An unnamed or UNRESOLVED token rejects
  (CO-R128).
- **R11 definitions.** `V(local)` is the union over every reaching definition of the local; a reassignment is a
  strong update of the local itself, never of what earlier definitions' views were stored into. Inference may be
  flow-insensitive and fail closed; the loan check uses place definitions with repoint facts (affine `Ineligible`,
  token retentions) as explicit inputs of the same owner.
- **R12 exits.** At a return, a fail exit or a retention sink (a Change input at exit), the reaching `L` and `B` of
  the exit value must lie within the published facts of the exit's path (RE1 upper bound; fail exits under
  FAIL-EXIT1; a frame-local or region-local origin at any exit is rejected). Mixed shared and exclusive origins on
  one path reduce to the FN3 pair.
- **R13 closures.** A closure literal's `V`, `L` and `B` are its captures' by capture mode; an invocation applies
  the callable type's facts (or, for an adopted literal, the body's) with the environment as an input of the
  invocation's mode (CO-R9: retention on `func change`, transfer on `func take`, FR1 facts); a stated environment
  fact the type cannot carry is refused, never read as independence.
- **R14 suspension, allocators, FFI.** A value live across `await` needs no `NoSuspendWhileLive`; an explicit
  allocator destination is a backing source of every allocation-backed result; FFI and runtime links read
  conservatively for retention (every Change input retains every Take and Look input) and, as a named trust
  assumption rather than a rule, a foreign result without stated relations borrows nothing
  (`BorrowCalls.fs:1140-1143`; discrepancy D-28: it reads an unknown foreign result as independent against BA1's
  "unknown is not independence", and `unsafe-ffi.md` must say so); raw pointers carry no loan (the unsafe code's
  obligation).

## 3. Summary semantics

- Inference at exits produces the finite upper bound of §2 R12; a body with no return publishes the ceiling
  (NORETURN-CEIL1); a template whose open-typed result value has no nameable source is deferred and completed per
  application by the caller default (TEMPLATE-RESULT1/PATTERN1/DEFER1/DROP1; per-part narrowing TEMPLATE-PART1).
- Stated facts are exact ceilings (CO-R96); unstated paths are read by EL1; an unstated slot refines by its
  caller-default reading (CONFREF1-U); conformances refine their slots (SEM356), callable coercions their types
  (SEM359), retention refinement likewise.
- Published contracts are self-consistent (the re-inference check) **and** independently covered: an origin
  dataflow that calls no inference code (MIR090) must find every origin the body can make reachable at a sink
  covered by a contract fact of compatible kind (FOUNDATION-7).
- Import: `.bki` atoms are trusted under the producer signature (FN7); capsules are cross-checked against their
  shipped bodies (BKI253); an imported Verified contract is trusted exactly like a stated one (trusted, not read
  alike: the stated/inferred bit still decides the caller's exactness reading).

## 4. The soundness statement

For every accepted Safe Buk program and every execution: (a) no read or write through a view, token, span,
iterator item or captured place after the storage it is backed by is reclaimed, moved, reset, rewound, released or
has left scope; (b) no two live accesses with incompatible authority to overlapping places, within one context or across
contexts (`concurrency.md:9-11`); (c) no read through a view whose referent an intervening operation has
invalidated (an element write under a live view, a container growth under a span); (d) every obligation discharged exactly once and every backing allocation released exactly once. Verdicts
are deterministic and identical from source and from `.bki`.

Trust assumptions: imported `.bki` contracts are as trusted as the producer's signing key (FN7), with BKI253/BKI255
as the structural backstops; the authority roots (DPAPI-signed grants for Std.Kernel's trusted primitives,
`trusted-base.md`) are trusted as issued; FFI treaties and `@trusted` facts are producer-stated, and a foreign result
without stated relations borrows nothing (D-28); raw-pointer provenance is the
unsafe code's obligation; Production verifies MIR once at SemanticGeneric and trusts later transforms (VC1), which
Paranoid and Shadow re-check; the runtime oracle is heap-only, so stack stale reads are judged by discriminating
values. Proposed CONTRACT-1 adds this paragraph's promise (a)-(d) to the constitution (D-13).

## 5. The operation catalog

One record per MIR operation (the 117 operator cases of `MirUnaryOperator`/`MirBinaryOperator`, the terminator
operations `MirSmallListSet`/`Add`, `MirListReserve`, `MirBoxCreate`, `MirCheckedBinary`, and the compiler-known Std
surface), owned by `MirOperation.valueClassification` in `src/Buk.Mir/MirModel.fs` extended to these columns; an
operation with a missing column does not compile (exhaustive match) and a catalog test fails on an empty cell.

| Column | Values | Rule it feeds |
| --- | --- | --- |
| the existing fields stay | `Loan` (authority, `HasBacking`, `ResultPath` direct or Option payload), `ExclusiveUse`, `Backing` (result path, `PreservePayloadDependencies`), `ReceiverChange`, `PreservesPlace` (`MirModel.fs:1211-1243`) | R2 (`HasBacking`, `ResultPath`), R3, R10 (`ReceiverChange`) |
| `kind` | view-create, partition, token-write, element-read, element-write, element-move, store, hand-back, pass, transfer, consume, construct, project, call, exit, other | which §2 rule applies |
| `creates_loan` | none, shared, exclusive, partition-child, backing | R2, R3 |
| `origin_transparency` | the result's origin reads through to the operand's origin: yes, no | R7; a separate column from `PreservesPlace` because `TransparentBorrow` (+7 over `PreservesPlace`), `storageView` (-11) and `derivedMode` (-4) encode three different sets today (W7 §3.2); each difference is decided in CATALOG K-3, never folded into one bit |
| `operand_authority` | the operation's authority depends on the operand's type: `mutablePlace`'s `MirViewRead` is mutable iff the operand is a `MutView`; `derivedMode` tests the operand's `SharedCopyTypes` before its operator list | a join of this row with the §6 property of the operand; the catalog names the property, the type-property catalog answers it |
| `writes_through_token` | yes, no, unknown | R10 |
| `hands_back` | yes, no, n/a | H |
| `stores_into` | none, receiver, argument i, result | R10 |
| `element_effect` | none, read, write, move-out, drain, replace | E (replaces C1's second table `kindElements`) |
| `consumes_operand` | yes, no | R8 |
| `result_views` | operand, receiver, none, set (partition children) | R3, R9 |
| `operand_is_storage_owner` | type predicate on the operand (array, List, SmallList, OwnedArray, Box, Shared) | R2 (replaces `storageView`'s predicate) |

The audit's seed table (136 rows parsed from `valueClassification` and the eight hand lists, with every set
difference named) is [operation-catalog](../roadmap/assessments/borrow-audit-2026-10/findings/w7-operation-catalog.md).
Gaps the seed exposes: the pointer family, `MirSpanUtf8View`, `MirStringAsBytes`, `MirRangeIter*`, the
scope/callback operations and the `Discharge*`/`Release` family have no owner-document paragraph; `hands_back` for
operators, `consumes_operand`, `stores_into` beyond `MirViewReplace` and `result_views` as a set are filled by no
analysis today. A FactProducerGate rule forbids an arm naming an operator constructor outside `MirModel.fs`
(FOUNDATION-3).

## 6. The type-property catalog

One definition per property, in one module (`BorrowTypeProperties`, Buk.Base or Buk.Mir), fed by the binder, HIR
and MIR type views as `BodylessReading` already is; cross-layer agreement tests pin every property, not two of
fourteen.

| Property | Definition | Definitions today | Readers |
| --- | --- | --- | --- |
| write token | a directly held `MutView`/`MutableSpan` that lends exclusive referent authority by Look (OD2b) | five (binder `writeToken`, MIR `writeTokenDefinition`, HIR kind match, `HirBorrowedFacts` x2) plus the distinct `writeAuthorityIdentities` | argument authority, token reach, EL1 sources, FN2 |
| write authority | can carry a write into storage it does not own: write tokens, Out/OutPtr/MutPtr, callables, erased values, aggregates holding one | `OwnershipObligations.writeAuthorityShape`, `MirFacts.writeTokenHolderTypes` (no Out/pointers), `MirFacts.indirectWriteTypes` (adds Shared/Weak/Atomic/RawPointer), `HirOperation.writeAuthorityShape` | summaries, call contracts, take retention |
| view descriptor | View, MutView, Span, MutableSpan | `MirFacts.isViewDescriptor`, `borrowView`, `HirTokenReach.sharedView/mutView`, `BorrowRecovery.elementType` | accesses, exports, forwarding |
| can carry a borrow (relation type) | views, view structs, StringView and every type holding one | `MirFacts.borrowReachableTypes`, `RelationInferenceCatalog.RelationTypes`, `BorrowRecovery.canCarryView/canCarryLoan`, three `canCarryBorrow` wrappers bound to two meanings | inference, recovery, exports, forwarding |
| holds no view (CRS1) | neither a view carrier nor a callable | `BorrowIssue.holdsNoView`, `BorrowClassifier.HoldsNoView` | call-result backing loans, refinement |
| allocation-backed | owns or claims allocator storage or holds one | `MirFacts.allocationBackedTypes`, `RelationInferenceCatalog.AllocationBackedTypes`, binder `BorrowTypeView` | CRS1, caller default, CONFREF1 |
| storage-owner root | Box, List, OwnedArray, unmarked `func take` callable (CE1) | `MirStorageOwners.isRoot`, `OwnershipObligations.storageOwnerRoot`, binder K58 (pinned by an agreement test) | reclaim, cleanup |
| held payloads (child relation) | fields, case payloads and container payloads through which a value holds another | `MirFacts.heldPayloads`/`typesHolding`, `MirStorageOwners.members`, HIR `payloadViewTypes`/`structuralChildren`, `OwnershipObligations` stored members (synchronized by comment) | every `*Types` set |
| Copy | duplicable without obligation | one rule, three adapters (pinned) | everywhere |
| MustDrop / cleanup | transitive obligation | one rule, three adapters | obligations, `Set`/`Replace` admission |
| open / generic | holds a template type parameter | `MirFacts.openTemplateType`/`holdsOpenTemplateType`, `BorrowShape.UnknownBorrow` | TEMPLATE-*, CRS1 |
| callable holder / environment | callables and every aggregate, container or view holding one (BA2) | `MirFacts.callableReachableTypes`, `typesHoldingCallable`, `MirClosureEnvironments` | inference, recovery |
| retention holder | callable holders plus holders of a type parameter (BA8) | `MirFacts.retentionHolderTypes` | retentions |
| lends shared | a Copy view whose borrowed paths are all read-only | `MirRelationCatalog.lendsShared` | `derivedMode`, completion |
| in-place view-struct sources | a view struct lends its carried fields, not aggregate storage | `MirRelationCatalog.inPlaceSources` | inference, completion |
| element type / storage | the payload a descriptor or container's elements have | `BorrowRecovery.elementType`, `MirFacts.elementStorage` (fixed arrays only) | recovery |
| mutable place | a Change argument names writable storage | `MirFacts.mutablePlace` (a list that omits `MirMutableSpanMut`, `MirBoxGetMut`) | flow verification |

## 7. The semantics-change checklist

A language or Std feature that creates, moves, splits, joins, stores, retains or drops a borrow lands in this
order, and the checker is touched last:

1. The owner `language/*.md` paragraph and the decision-log row (public semantics wait for ratification).
2. Catalog rows: every new MIR operation or compiler-known operation gets its §5 record with every column filled;
   every new type gets its §6 property rows.
3. The §2 transfer rule it changes or adds, as a provenance invariant; the §1 fact it needs, if any (a new atom is
   one `.bki` format step with forged-input refusal).
4. Generator axes: the construct joins the spec-derived lattice (backing x producer x multiplicity x holder x route
   x exit x contract state x library mode x verify mode) with expected verdicts derived from §2, including the
   `wrong-contract` class; its cells and value twins are generated before the checker changes.
5. Pins: corpus cases for the behavioral, negative and boundary matrix, each with its unsafe twin.
6. Verifier coverage: MIR090 sees the new sink or source; a seeded-defect proof for the construct's class exists.
7. Only then: checker code, in the owner module of the judgment the construct affects, read by every other analysis.

The checklist is enforced by the architecture gates (one owner per judgment, catalog exhaustiveness, the
operator-name rule) and by the review surface: a reviewer of a borrow change checks the change against this
document's sections, named in the review report.

## 8. Discrepancies carried from the audit

The audit's semantics workstream lists 25 discrepancies between `language/*.md`, the decision log, the plan
invariants and the code, each with a recommended resolution and who decides
([w1-semantics](../roadmap/assessments/borrow-audit-2026-10/findings/w1-semantics.md), section A5). The sprint's
CONTRACT member resolves every routine item and lands the proposed rows: D-01 contract states (rewrite the solver
doc's table), D-02 retention target set (land CO-R9's text or narrow the predicate), D-03 the construct table
(§2 and [w1-constructs](../roadmap/assessments/borrow-audit-2026-10/findings/w1-constructs.md) become normative:
CONTRACT-3), D-04 `Box.Get` backing (probe, then document or add the loan), D-05 the `lang.borrow-core` ledger row
(downgrade with the census as blocker), D-06 the CALLER-DEFAULT1 note wording, D-07 one held-payload walk, D-08
CO-R171/CO-R172 text, D-09 dead atoms (CONTRACT-2: delete `RetainedUntil` and `GenerationBound`; keep `NoSuspendWhileLive`,
stated only, and `CrossingRequirement`, type-derived, and say so), D-10 `.ExclusivePartition` (CONTRACT-4: refuse the preset at a conformance until
the partition proof exists), D-11/D-12 decision-log hygiene, D-13 the soundness paragraph (CONTRACT-1), D-14 unsafe
wording, D-15/D-17 amendment notes, D-16 `ownership.md` defers to EL1, D-18 a row for CO-R59a/CO-R96 (CONTRACT-5),
D-19 the compiler-owned mutator list (`List.AddReserved` retention confirmed by the re-check's probe d19; still to
probe: `List.Add`, `OwnedArray.Set`), D-21 the unification status, D-22 the partition receiver rule text (an owner
row, not routine: the binder's refusal of a temporary receiver narrows owner-ratified OD2b), D-23 the two deciders of
the shared downgrade, D-24 SEM100 wording, D-25 the solver doc's atom list, D-26 `RetainedUntil`'s argument (moot
under CONTRACT-2).

Added by the re-check (R1): **D-27** the compiler-known mutable-span iterator: `iteration.md:63-66` says an
`.ExclusiveLend` item is invalidated at the next `Next` and `:80-84` withholds partition semantics for `Mut()` until
the proof lands; the catalog classifies `MirMutableSpanNext` as an exclusive loan; main, the integration and C1 accept
two items live across a second `Next` (probe r3 runs 42) while a source write under a live item is SEM202 (r3b):
the compiler-known iterator behaves as an unproven partition, sound only because the compiler owns its
implementation. Owner item (public iteration semantics); proposed CONTRACT-6 default: classify the compiler-known
`Next` as a compiler-owned partition in the catalog, document it in `iteration.md` beside CONTRACT-4's refusal of the
user-stated preset, and let the partition proof (CORE-ITER-PARTITION-001) replace the trust. **D-28** a foreign
result without stated relations borrows nothing (R14): a named trust assumption that `unsafe-ffi.md` must state;
routine (documentation) with a proposed row only if the owner wants the default changed.
