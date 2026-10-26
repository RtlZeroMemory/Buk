# W1 semantics: the borrow vocabulary, its type feed, the constructs, the soundness statement and the discrepancies

Workstream W1 of the borrow audit (2026-10-25), Fable 5.1 at high effort, read-only. Default tree: origin/main
`3cf422e1c` (read in `F:/Buk`, probed in the plan worktree). Branch citations carry `[int]` (`c02c84907`), `[c1]`
(`11692067a`), `[c2]`, `[c3]`, `[c4]`, `[c5]`, `[c6]`, `[c78]`. "read" = read-only claim; "run" = an executed probe,
recorded in `probes/W1/README.md` (32 programs, native and `poison-quarantine-v1` oracle, main / int / c1).
Companion tables: `w1-constructs.md` (the full A3 table).

## Summary

1. **The boundary vocabulary is specified once and the code matches it.** Twelve atom kinds (`Owned`, `SharedBorrow`,
   `ExclusiveBorrow`, `BackedBy` in its three readings, `PriorBackedBy`, `InvalidatedBy`, `RetainedUntil`,
   `GenerationBound`, `NoSuspendWhileLive`, `CrossingRequirement`, `Disjoint`, `FailureRelation`) plus the separate
   `AccessSummary` live in `language/borrowing.md:82-124` and in one F# type, `src/Buk.Base/BoundaryRelations.fs:39-65`;
   construction, validation, transfer, retention, prior-payload and lending readings are one module each
   (`RelationDescriptor`, :304-1153). Every validation rule I checked against the doc agrees (read), and 14 of 15
   boundary-level probes gave the documented verdict (run).
2. **Two atoms are dead vocabulary and two are never body-inferred.** `RetainedUntil` and `GenerationBound` have
   a decoder, a validator and a presentation, but no MIR producer constructs them (the only constructions are the
   source binder, the `.bki` decoder and place remapping; `MirRelationInference.fs:3641-3646` is a failure-fact
   filter that names them only to drop them), `lib/` states neither, and a stated `generation_bound` is accepted
   vacuously (run p18: 42; the export check at `BorrowExports.fs:873` expects a loan kind nothing issues).
   `NoSuspendWhileLive` (8 `no_suspend` uses in `lib/`) and `CrossingRequirement` are stated or type-derived facts
   that bodies never infer. The `.ExclusivePartition` preset is admitted without the partition proof
   `iteration.md:70-74` demands and then behaves as an exclusive lend (run p19h/p19i).
3. **The body-side semantics has no normative owner text.** `borrowing.md:7-9` says loans "arise from Look, Change,
   views, captures, iterators, returned backing, and pending operations" and never enumerates the constructs. The
   code has one declarative loan table for operators (`MirModel.fs:1310-1414`, RR-36) but partitions, `Replace`/`Set`
   stores, element writes, captures, aggregates and calls each have their own producer, and "which storage does this
   value view" had two implementations (`MirRelationInference.elementRootOf` :134 versus `BorrowIssue.valueViews`
   :375) until C1 (CO-R174/CO-R176; the unifying module `BorrowViewedStorage.fs` is designed, not on the C1 head).
   This is where #16-#22 lived: main accepts rev-c1-5 a07 (run r01: exit 1, a stale stack read) and b04 (run r02:
   native 42, oracle `0xDDDDDDDE`); c1 rejects both; int still accepts b04.
4. **Type properties are defined once as a rule and three times as adapters.** Copy, MustDrop/cleanup and the
   write-token test are one algorithm in `Buk.Base`/`OwnershipObligations` fed by binder, HIR and MIR type views;
   "holds a view" and the held-payload list are three hand-synchronized walks (`MirFacts.heldPayloads` :1465,
   `HirTypes.payloadViewTypes` :3070-3080 with `structuralChildren` :2940, `SemanticModel.BorrowTypeView`), kept
   equal by a comment, not by construction.
5. **The soundness promise is not written down as such.** No `language/*.md` sentence says "no use after the
   owner's end"; the promise is assembled from `constitution.md:18-29`, `borrowing.md:84` ("Backing asks which
   storage must remain valid"), `concurrency.md:9-11` (cross-context use-after-free) and the plan's gate 1 and
   invariants (`roadmap/borrow-final-plan.md:107-111, :153-166`). The trust assumptions are stated precisely
   (FN7 producer signature, VC1 single verification, unsafe obligations, the heap-only oracle).
6. **A5 lists 25 discrepancies**; 6 are doc-versus-code contradictions (D-01 contract states versus
   CALLER-DEFAULT1/CO-R96, D-02 environment retention admitted by code, D-09 dead atoms, D-19 mutator list,
   D-10 `.ExclusivePartition`, D-25 the solver doc's atom list lacking `FailureRelation`), 5 are doc-versus-doc,
   the rest are gaps or bookkeeping. One ledger row (`lang.borrow-core` = `validated`) overstates the state.
7. **H3 partial, H4 partial** (section below): the algebra is specified and readers agree on it; the in-body
   construct semantics is decided by writers per shape (BP-R236: "three shape-based rules each left a
   use-after-free"), and the algebra grew by five atoms/readings in four weeks, each closing an over-conservative
   case, with fail-closed workarounds; the fail-open defects came from two body-side readers, not from the algebra.

## A1. The vocabulary of borrow facts

Readers: "caller reading" is what a direct caller does with the fact; a call through a callable type or slot
first completes undescribed paths by EL1 (`BodylessReading.read`, `BoundaryRelations.fs:1920-1952`) and applies the
caller default for allocation backing (CALLER-DEFAULT1, `decision-log.md:9-33`). `.bki` rows are the decoder
arms of `ProjectionEncoding.fs:300-361` (relation cohort `relation-3`, `compiler/projection-interface.md:240-246`).

| Fact | Meaning | Who may state | Who infers | Caller reading | `.bki` | Owner doc:line | Code owner (file:function) |
| --- | --- | --- | --- | --- | --- | --- | --- |
| `Owned(place)` | the result path owns its value; external backing is not erased | any boundary (`owned(result)`) | MIR P3/P5 (`MirRelationInference`, published by `MirSummaryScheduler`) | no loan | `owned \| place` | borrowing.md:91, :332-333 | `BoundaryRelations.fs:40`; `BorrowCalls.describes` :248 |
| `SharedBorrow(place, S)` | upper-bound set: backed by one of S; shared loan on every source until last use | `.SharedFrom(a, b)`, `borrows(result, s)` | MIR; EL1 for read-only undescribed paths (every source) | one shared loan per source (`BorrowIssue`) | `shared \| place \| s1,s2` | borrowing.md:92, :171-179, :221-222 | `BoundaryRelations.fs:42`; `BodylessReading.sharedFrom` :1888 |
| `ExclusiveBorrow(place, X)` | upper-bound set of exclusive-capable sources (Change inputs, Look write tokens, writable Take transfers) | `.ExclusiveFrom(a, b)` | MIR (an exclusive list when paths borrow different Change sources); EL1 rule 1 for a writable path with one exclusive-capable source | one exclusive loan per source | `exclusive \| place \| ...` | borrowing.md:93, :176-200 | `BoundaryRelations.fs:43-45`; validation :1040-1043 |
| `BackedBy(result, S)` as backing | the result lives in S's allocations; a non-transfer source issues a backing loan (CRS1: a view-free result holds only that) | `backed_by(result, storage)` | MIR; the caller default supplies it for callable/slot calls | backing loan per source (`RelationDescriptor.lending` :1130) | `backed \| place \| ...` | borrowing.md:94, :126-132, :287-300 | `BoundarySignature.isTransferSource` :249; `BorrowIssue.holdsNoView` :2473 |
| `BackedBy(result, take-input)` as transfer | the result carries the supplied value's dependencies; no loan of the argument's storage (BA1) | `backed_by(result, input)` | MIR; BA11 at conformances for Take inputs that can carry borrows | compose dependencies, issue nothing (`transfers` :1081) | same row kind | borrowing.md:209-215, :232-236 | `BoundarySignature.isTransferSource` :249; `BodylessReading.readPath` :1900-1910 |
| `BackedBy(change-input, S)` as retention | the Change input keeps the retained value's dependencies after the call (BA8); Change sources for allocation backing only (CRS1); plain data never (PLAIN-RETENTION1) | `backed_by(self, value)` on bodyless boundaries | MIR from stores into the Change input's reachable storage; callee check SEM351 (`BorrowForwarding.rejectUnretainedStore`) | `BorrowIssue.callRetentions`/`issueStoredLoans` put the loans on the container | same row kind, non-result target | borrowing.md:336-393 | `BoundarySignature.isRetentionTarget/Source` :255-276; `RelationDescriptor.retentions` :1106; validation :1012-1032. run p05 SEM202, p06 42, p08 SEM351 |
| `PriorBackedBy(result, slot)` | the result is the payload `slot` held at entry (Replace move-out); borrows nothing of the token place | `prior_backed_by(result, slot)` | only `MirRelationInference.payloadObservation` :1197 for `MirViewReplace` with proven entry lineage; never EL1 | apply only the prior payload's loans (`priorPayloads` :1093); through a further call: the token's exclusive borrow | `prior \| place \| source` (relation-3) | borrowing.md:95-96, :134-145 | `BoundaryRelations.fs:47-53`; validation :1044-1061. run p02c 42/42, p03c SEM202 |
| `InvalidatedBy(place, event)` | a boundary event (NextChange/Reset/Rewind on a Change input, Release on a Take input) invalidates the place | `.SharedUntilChange`/`.ExclusiveUntilChange`, `invalidated_by` | MIR for each parameter invalidation event its calls cause (DG2, borrow-solver.md:118-122) | invalidate access at the event | `invalidated \| place \| event` | borrowing.md:97, :658-664 | `BoundaryRelations.fs:43`; validation :1062-1071 |
| `RetainedUntil(place, event)` | retained until an owner's Release (the doc says "owner or operation") | `.RetainedBy(owner)` (one owner) | nobody (filtered at `MirRelationInference.fs:3641`) | `BorrowCalls` :257-266 treats it as describing the result; export check expects a `retentionLoanKind` issue (`BorrowExports.fs:872`) | `retained \| place \| event` | borrowing.md:98, :655-668 | `SignatureBinding.fs:474` maps `.RetainedBy(o)` to `RetainedUntil(target, Release o)` |
| `GenerationBound(place, binder)` | the place is bound to a generation of its binder | `generation_bound(result, self)` | nobody (:3642) | described-result test only (`BorrowCalls.fs:258`) | `generation \| place \| source` | borrowing.md:99, :690-696 | `BorrowExports.fs:873` expects a `GenerationBoundLoan`; run p18 accepts it vacuously |
| `NoSuspendWhileLive(place)` | the value must not be live across a suspension | `no_suspend` (8 uses in `lib/`) | nobody; checked by `BorrowAccesses` at `await` (SEM349/SEM350) | NoSuspend liveness check | `nosuspend \| place` | borrowing.md:100, :564-571 | `BoundaryRelations.fs:54` |
| `CrossingRequirement(place, fact)` | Share/Send/Sync/ThreadLocal/NoSend/NoSuspend/StableAddress required to cross a context | treaty and trusted declarations | from types (`MirFacts.crossingFactsForType` :2433), not from bodies | crossing check at the edge | `crossing \| place \| fact` | borrowing.md:101; concurrency.md:15-52 | `BoundaryRelations.fs:55` |
| `Disjoint(place, place)` | two public places cannot overlap; producer-trusted (FN7) | `disjoint(result.Left, result.Right)` | MIR partitions; export authenticates (MIR061 `BorrowExports.disjointAuthenticated`) | pairs every loan of one target with every loan of the other | `disjoint \| left \| right`; consumer BKI255 structural check | borrowing.md:102, :166-169, :419-466 | `BoundaryRelations.fs:53`; `hasOverlappingExclusiveWithoutDisjoint` :1153. The `.ExclusivePartition` preset states one unproven (D-10) |
| `FailureRelation(inner)` | one `Owned`/`SharedBorrow`/`ExclusiveBorrow`/`BackedBy` of the typed failure payload, the second exit value | `borrows(failure, s)`, `backed_by(failure, s)` | MIR at fail exits; a stated set is a ceiling (SEM358); frame escape SEM351 at every fail exit | read only for an invoke's failure value (`RelationDescriptor.failure` :525) | `failure:<atom>` | borrowing.md:103-124; failure.md:39-40 | `BoundaryRelations.fs:56-65`; `BorrowExports.verifyStatedFailureExit`. run p14 SEM351, p15b SEM202 |
| `AccessSummary {Look, Change, Take, Invalidate, Retain}` | which public places a callable may touch; an implementation may use fewer, never more | `[access change self.Counter]` | MIR (BA6); Invalidate/Retain kinds are decoded and rendered but no producer emits them (`BorrowAccesses.fs:1010-1017`, `MirSummaryScheduler.fs:1541-1543` consume) | per-argument place accesses; unknown summary = written (CO-R171); a local callee reads Access = None at P4 inference (CO-R172) | projected (`ProjectionEncoding.fs:717-718`) | borrowing.md:395-417, :729-736 | `BoundaryRelations.fs:71-82`, module `AccessSummary` :1591. run p16 SEM201 |
| EL1 reading and the caller default (not an atom) | per result path: writable with one exclusive-capable source = exclusive from it; read-only = shared from every source (EL1a); otherwise no reading (rule 3, SEM355/SEM357); callable/slot calls assume allocation backing by every argument that can hold it, the `in` allocator included | - | `BodylessReading` (stored in the slot descriptor; part of callable identity) | conservative fallback `BodylessReading.conservative` :1955 | the completed reading is the identity | borrowing.md:201-259, :287-300; callables.md:434-461 | `BoundaryRelations.fs:1751-2067`; `callerDefaultSource` [int] (CO-R78). run p04 SEM202 |
| Contract state (Unavailable / Provisional / Verified / Explicit) | whether facts exist, are being computed, were inferred, or were stated | - | `MirSummaryScheduler` | "Consumers treat Verified and Explicit alike" (borrow-solver.md:862-866) versus "a stated contract is read as exact" (CALLER-DEFAULT1) and the `RelationState` bit [int] (CO-R96) | no tag on main; one bit [int] | borrow-solver.md:848-868 | D-01 |
| Take retention summary `{HandsBack; RetainedIn}` [c6/int] | where a fallible Take owner may end after the call (an ownership disposition fact) | - | binder `Binding/TakeRetention.fs` [c6]; HIR/MIR re-derive (MIR057) | callers decide SEM174/Committed/carrier by it | projection-22 [int] | ownership.md [int] (+77 lines) | CLOSEOUT-C6-RETENTION1 [int]; not in borrowing.md's list |
| Callable environment facts [c5] | the environment as an input: retention on `func change`, transfer on `func take`, FR1 on callable types | callable type facts [c5] | - | - | callable identity [c5] | callables.md/borrowing.md [c5] | CO-R9, CENV1/CENV2 [int]; main refuses `Take` environments (`BoundaryRelations.fs:980-983`) and admits a Change environment as a retention target (:255, D-02) |

## A2. How the type system feeds the checker

| Property | Definition site(s) | Defined once? | Readers |
| --- | --- | --- | --- |
| holds a view / borrow-reachable | MIR `MirFacts.borrowReachableTypes` :1535 over `heldPayloads` :1465 (Tuple, View, MutView, Span, MutableSpan, List, SmallList, SmallListIterator, OwnedArray, Box, Shared, Weak, Atomic; opaque through its representation); HIR `HirTypes.payloadViewTypes` :3070-3080 over `structuralChildren` :2940 (fields, cases, SmallList payload, fixed-array element) plus its own list (List, SmallListIterator, OwnedArray, Box, Shared, Weak, Atomic; Tuple elements); binder `BorrowClassifier.Lends/Carries` built from `BorrowTypeView` (`SemanticModel.fs:1655-1680`) | **No**: three walks, synchronized by comment (`HirTypes.fs:3066` "MIR's MirFacts.borrowReachableTypes follows the same payload list"); opaque representations are followed by MIR (`typesHolding` :1426) and only through `Fields` by HIR | relation inference, loan issue, EL1 shape, retention holders |
| can carry a loan (`Carries`) / relation-carrying | `MirRelationCatalog.carriesRelations` :37 (RelationTypes or AllocationBacked or Callable); `BorrowClassifier.Carries`; `BorrowIssue.canCarryView` | No (MIR catalog and classifier field) | template deferral (TEMPLATE-DROP1), CRS1 narrowing, retention |
| holds no view (CRS1 predicate) | `BorrowIssue.holdsNoView` :2473 (`not canCarryView && not callable`); `BorrowClassifier.HoldsNoView` (`SemanticModel.fs:1664`) read by `RelationDescriptor.refines*` (:867-956), `MirContracts`, `MirSummaryScheduler`, `ProjectionConformanceVerify` | No: one local predicate and one classifier field with the same intent (CO-R59a names the former as "CRS1's predicate") | call-result backing loans (CO-R59a), refinement |
| allocation-backed | `MirFacts.allocationBackedTypes` :1495 (owners and claims and everything holding them); HIR/binder: through `BorrowTypeView` "owns or captures storage it can lend" (`SemanticModel.fs:1670-1679`) | Partially (two shapes) | CRS1, caller default, CONFREF1 |
| Copy | rule: `OwnershipObligations.DispositionCopyShape`/copy queries (:20-40, :300-330); adapters `MirFacts.copyShape` :1214, `concreteCopyQuery` :1300, HIR `HirTypes`, binder `DeclarationCompletion.isStructurallyCopy` (28 files reference Copy queries) | Rule once, adapters thrice (BORROW-OWNERS-005) | GC4, argument passing, `SharedCopyTypes` (`MirRelationCatalog.lendsShared` :99) |
| write token (directly held `MutView`/`MutableSpan`) | binder `SemanticModel.writeToken` :3336 (`describe = BorrowLeaf true`); MIR `MirParameterPassing.writeTokenDefinition` :109 (`borrowView = BorrowLeaf true`); HIR `HirTypeDefinition.writeToken` (`HirModel.fs:838`, a kind match); binder `DeclarationCompletion.isWriteToken` :252 (a `BuiltinTemplate` match) | **No**: four spellings of one fact (two structural, two by kind/template) | OD2b everywhere: `ArgumentAuthority`, `TokenReach`, EL1 sources, FN2 validation |
| MustDrop / cleanup | rule: `OwnershipObligations.cleanupShape` :301, `requiresCleanup` :612; adapters `MirFacts.cleanupShape` :1224/`requiresCleanup` :1230, `HirModel.cleanupShape` :805, binder `DeclarationCompletion.isMustDrop` | Rule once, adapters thrice | obligations, `Set`/`Replace` admission, SEM149/SEM170 |
| open / generic type | `MirFacts.openTemplateType` :988, `holdsOpenTemplateType` :1043; `BorrowShape.UnknownBorrow` (`BoundaryRelations.fs:1706`); `typesHoldingAny` :1655 (fail closed) | Yes in intent (one MIR owner, one classifier shape) | TEMPLATE-*, `holdsNoView` never true for an open type (CO-R59a) |
| callable environments | `MirFacts.callableReachableTypes` :1566, `typesHoldingCallable` :1692; `MirClosureEnvironments`; `heldPayloads` returns `[]` for `MirCallable` (hidden captures) | MIR only; HIR/binder read `BorrowTypeView.held = None` | BA2, CENV1/CENV2 [int] |
| write-token holder (derived write sites) | `MirFacts.writeTokenHolderTypes` :1585 (BP-R211/R262c; unknown opaque representations fail closed) | MIR only | `derivedWriteSites`, CO-R128 |
| indirect write (shared storage reachable through a value) | `MirFacts.indirectWriteTypes` :1602 | MIR only | closure environment tracking |
| retention holder | `MirFacts.retentionHolderTypes` :1637 (callables and open types) | MIR only | BA8 inference |
| element containers / in-place view-struct sources | `MirRelationCatalog.inPlaceSources` :48 (a view struct lends its carried fields); `BorrowForms.constructedParts` :218 | Once each | inference and completion; aggregate part selection (shared by both viewed-storage readers since CO-R174) |
| MoveOnly | HIR `moveOnlyTypes` (`HirTypes.fs:2954-2975`: Box, MutView, MutableSpan, List, OwnedArray, `func take`, roots) | HIR root; binder/MIR consume `MoveOnlyRoot` | BR-82 ("tokens never Copy") now holds structurally (read) |

## A3. Constructs (changed or contradicted rows; the full table is `w1-constructs.md`)

| Construct | Borrow effect | Owner doc:line | Decision ids | Code site | Notes |
| --- | --- | --- | --- | --- | --- |
| Element write through a token (`span[i] = v`, `arr[i] = v`, `v.Replace(x)` on an iterator item) into an input's or a returned local's storage | the written value's loans land in the viewed storage: retention when it is an input, escape when it is the frame | arrays.md:181-190; borrowing.md:371-377 | OD2b, CO-R128, CO-R164, CO-R171, CO-R174, CO-R176 | inference `MirRelationInference.elementRootOf` :134; loan check `BorrowIssue.valueViews` :375; shared `BorrowForms.constructedParts` | BR-83 "missing" is landed; but two models of "viewed storage" produced #16-#22. run r01 (main exit 1, c1 SEM351), r02 (main and int oracle poison, c1 SEM329) |
| `Replace` through a Look write token with a borrow-carrying value | a store into the token's referent with no retention target | borrowing.md:34-35 (Replace is "the route for a payload that may carry an obligation") | FN2, NESTED-TOKEN-RETENTION1 [c78] | `BorrowForwarding.rejectUnretainedStore` | run p02 SEM351 on main: FN2's paved Std case (MutView token API) works only with a `change` token (run p02c 42/42) until c78 lands |
| `Replace` result through a generic template | read as the token's exclusive borrow | borrowing.md:143-145 | FN2; CALLER-DEFAULT1 note "backed by the token" (BP-R175/R187/R201) | `MirRelationInference` Replace reading | run p03c SEM202 on main and int: the doc's conservative reading holds; the decision-log note's wording is imprecise (D-06) |
| `SplitAtMut`/`GetDisjointMut` on a temporary receiver | binder refusal "MutableSpan partitioning requires a mutable span" | OD2b: sub-view methods take the token by Look | OD2b | binder | run p12 refused, p12c (`let` token) 42: the rule is "no partition of an rvalue", the text says otherwise (D-22) |
| `.ExclusivePartition` iterator preset | `ExclusiveBorrow(item, it) + BackedBy + Disjoint(item, it)` admitted without a proof; behaves as an exclusive lend | iteration.md:44-47 ("accepted future addition"), :70-74 ("admission is governed by the partition proof") | CORE-ITER-PARTITION-001 (future) | `RelationDescriptor.exclusivePartition` :1255 | run p19h 42 on main/int/c1, p19i SEM202 at the second Next (D-10) |
| Stated `generation_bound` / `.RetainedBy` | accepted and projected; produced by nothing; consumed as "describes the result" only | borrowing.md:98-99, :655-668, :690-696 | - | `BorrowCalls.fs:257-266`, `BorrowExports.fs:872-873` | run p18 42/42 vacuous (D-09) |
| Closure with a `change` capture storing its argument | SEM359 (coercion retains beyond the contract) | callables.md:414-430 (empty relations are never independence) | BA2, CO-R9 [c5] | `CallableContract.admits` | run p17 SEM359 on main and int: sound, conservative; nothing can state the retention on main (H4) |
| Shared downgrade written directly (`h.M[0] = v` with Look `h`) | refused by the binder's mutable-root rule, not by `TokenReach` | borrow-solver.md:1711-1712 ("the binder no longer decides it") | OD2b, BORROW-OWNERS-003 | binder SEM202 [binding]; MIR SEM202 [borrow] for the forwarded form | run p10 (binder), p10b (MIR): two deciders for one rule class, different texts (D-23) |
| Token local overwritten while a view of its old referent lives | main: SEM202 (BA16); int: accepted (BA16b) | borrowing.md:73-77; [int] borrowing.md BA16b paragraph | BA16, BA16b [int] | [int] `BorrowAccesses` | run p11: main/c1 SEM202, int 42/42 |

## A4. The soundness statement and its trust assumptions

**What is promised, assembled from the owners (no single sentence states it).** `constitution.md:18-29` promises
explicit ownership transfer and mutation authority, deterministic resource obligations and projection-first
contracts; `borrowing.md:84` defines backing as "which storage must remain valid"; `borrowing.md:38-41` makes one
exclusive loan conflict with overlapping reads, writes, moves and invalidations; `borrowing.md:42-57` ends loans at
the last reachable use; `ownership.md` makes MustDrop a transitive obligation with exactly one disposition per
owner per edge and StorageReclaim release each backing allocation exactly once (`ownership.md:208-222`);
`concurrency.md:9-11` names cross-context use-after-free among the things Safe Buk prevents. The plan turns this
into the operational definition the programme is held to: gate 1 "no accepted-unsound program and no forged
acceptance" and the invariants "soundness first", "unknown facts fail closed", "no borrow fact is trusted from a
producer the same sprint does not authenticate", "compilation alone never proves a runtime or cleanup claim"
(`roadmap/borrow-final-plan.md:107-111, :153-166`). Read together, "no wrong code" means, for safe code: (a) no
read or write through a view, token, span, iterator item or captured place after the storage it is backed by is
reclaimed, moved, reset, rewound, released or has left scope (use after the owner's end); (b) no two live accesses
with incompatible authority to overlapping places (conflicting access); (c) no observation of storage a later
operation has already invalidated (stale read: an element write under a live view, a container growth under a
span); (d) every obligation discharged exactly once and every backing allocation released exactly once (no double
cleanup, no leak of an obligation). Verdicts are deterministic and identical from source and from `.bki`
(gate 5, parity).

**Under which trust assumptions.**
- *Imported `.bki`.* Always fully verified structurally (VC1, `trusted-base.md:43`); its borrow contracts for
  native-only bodies are read as published: "a party holding the producer signing key can ship arbitrary native
  code; borrow contracts are as trusted as that code" (FN7, `trusted-base.md:89-96`, `borrowing.md:448-466`).
  Behind the signature the consumer still refuses a capsule contract weaker than its re-derived result facts
  (BKI253, result facts only; retention/failure/Disjoint extensions are CLOSEOUT-002 C10), a `Disjoint` place
  outside the function's exclusive results (BKI255) and a contract moved to another function (BKI302/BKI404).
- *FFI and runtime links.* Unverifiable boundaries read conservatively: every Change input retains every Take and
  Look input (`BoundarySignature.conservativeRetentions` :278-296); treaty facts are producer-stated.
- *Unsafe and trusted.* Unsafe disables no check (`unsafe-ffi.md:19-25`) but raw-pointer provenance is the unsafe
  code's obligation: a raw pointer stored in a collection, owner or claim carries no loan (`borrowing.md:391-393`,
  D-14); `FromRaw` reconstruction demands the six proof classes (`borrowing.md:591-619`); `trusted` admits facts
  only under a signed authority receipt (`unsafe-ffi.md:54-61`).
- *Verification depth.* Production verifies MIR once at SemanticGeneric; later transforms are trusted in
  Production and checked only in Paranoid/Shadow (VC1; `borrow-qualify-001/README.md` named limit).
- *Oracle blind spots.* The runtime oracle is heap-only: a stale read of dead stack storage shows only as a wrong
  value (run r01: exit 1 natively and under the oracle), while a heap stale read poisons (run r02: `0xDDDDDDDE`).
- *Inference assumptions the checker itself makes.* Unknown callee access = written (CO-R171); a same-package
  callee's access is unknown at P4 (CO-R172); an unresolved write-token root fails closed (CO-R128); a path without
  an EL1 reading loans every exclusive-capable source (borrow-solver.md:60-64).

## A5. Discrepancies, gaps and underspecified points

Format: claim A / claim B or code / evidence / recommended resolution / who decides (routine = the writer; row =
a proposed decision-log row with a default; owner = irreversible public semantics).

- **D-01** Contract states. `compiler/borrow-solver.md:862-866`: "Consumers treat Verified and Explicit alike, so
  `.bki` needs no tag between them." Versus CALLER-DEFAULT1 (`decision-log.md:9-33`): a stated result fact is read
  as exact by direct callers, so `Verified` and `Explicit` differ for callers; CO-R96 [int] projects a one-bit
  `RelationState` per relation (`BoundaryRelations.fs` [int]). Evidence: read. Resolution: rewrite the
  contract-states table (readers differ; `.bki` carries the bit). Routine, at the integration landing.
- **D-02** Retention target set. `borrowing.md:346-348` and BA8: the target is "a Change input (the receiver or a
  parameter)". Code: `BoundarySignature.isRetentionTarget` :255-258 admits any `EnvironmentRoot` with mode Change
  ("receiver, parameter or `func change` environment"), since `modeOf` :243 returns the environment mode; the
  comment predates CO-R9 [c5], which designs exactly this. Evidence: read; run p17 shows no source can spell it on
  main (SEM359). Resolution: land CO-R9's text with its code, or narrow the predicate until then. Routine.
- **D-03** No normative list of loan-creating constructs. `borrowing.md:7-9` names seven sources of loans in prose;
  BORROW-AUDIT-001 BA2/BR-52 asked for the list; the code has one operator table (`MirModel.fs:1310-1414`) and six
  other producers (partitions `BorrowIssue` :1133, `Replace`/`Set` stores, element roots `MirRelationInference`
  :134, captures, aggregates `BorrowForms.constructedParts`, calls). Evidence: read; #16-#22 arose where the
  prose is silent. Resolution: adopt the A3 table (`w1-constructs.md`) as a normative section of `borrowing.md`
  and make one code catalog own it (W7's E1). Row (recommended default: the table as written).
- **D-04** `Box.Get` loan without backing. `MirModel.fs:1316` gives `MirBoxGet` a shared loan with
  `HasBacking = false`, unlike `MirBoxGetMut` and `MirSharedGet`; `borrowing.md:514-536` says Box views borrow
  their owner. Evidence: run p01b SEM202 on a move, so the asymmetry is not a hole for moves; a Box reclaim or
  `IntoInner` while the view lives is unprobed. Resolution: either document the asymmetry (Box backing is
  address-stable) or add the backing loan. Routine after one more probe.
- **D-05** Ledger overstatement. `status/language-capabilities.json:23` has `lang.borrow-core` = `validated`
  while the qualification record leaves gates 1-9 open (`borrow-qualify-001/README.md:25-33`) and CLOSEOUT-002
  found 22 accepted-wrong-code defects, two reproduced here on main (run r01, r02). Evidence: read and run.
  Resolution: downgrade to `implemented` with a blocker naming the CLOSEOUT-002 census, or add the census as a
  blocker; the truth rule forbids claiming what did not run. Routine (evidence-backed downgrade).
- **D-06** Replace through a template. `borrowing.md:143-145`: "through a further call it reads as the token's
  exclusive borrow". CALLER-DEFAULT1's note (`decision-log.md:30-33`): "TEMPLATE now infers a template whose every
  return is a Replace of its open result type as backed by the token". Evidence: run p03c SEM202 on main and int
  (exclusive borrow). Resolution: the doc is right; fix the note's wording ("exclusive from the token"). Routine.
- **D-07** Held-payload lists. MIR `MirFacts.heldPayloads` :1465 and HIR `HirTypes.fs:3076` plus
  `structuralChildren` :2940 are two hand-kept lists (HIR's comment :3066 asserts equality); opaque types are read
  through their representation at MIR (`typesHolding` :1426) and through `Fields` at HIR. Evidence: read.
  Resolution: one `BorrowTypeView`-based walk in `Buk.Base` fed by each layer, as `BodylessReading` already is.
  Routine (architecture; W2/W3 own the plan).
- **D-08** Undocumented access assumptions. CO-R171 (unknown callee access = written) and CO-R172 (a local
  callee reads Access = None at P4 inference) are implemented on c1 and absent from `compiler/borrow-solver.md` on
  main (the c1 diff adds 11 lines there). Evidence: read. Resolution: land the text with the fix. Routine.
- **D-09** Dead atoms. `RetainedUntil`, `GenerationBound`, `NoSuspendWhileLive`, `CrossingRequirement` are in the
  algebra (`borrowing.md:97-101`), decoded (`ProjectionEncoding.fs:325-357`), validated and presented, but no
  inference produces them (`MirRelationInference.fs:3641-3646`), `lib/` states only `no_suspend` (8 uses), and a
  stated `generation_bound` is accepted and ignored (run p18 42/42; `BorrowExports.fs:873` expects a loan kind no
  producer issues). Evidence: read and run. Resolution: either give each a producer and a consumer with corpus
  evidence, or delete it from the algebra and `.bki` (greenfield). Row (default: delete `RetainedUntil` and
  `GenerationBound`; keep `NoSuspendWhileLive` and `CrossingRequirement` as type-derived facts and say so).
- **D-10** `.ExclusivePartition` is not "future". `iteration.md:44-47`: "an accepted future addition under
  CORE-ITER-PARTITION-001"; `:70-74`: "Admission is governed by the partition proof". Code: the preset exists
  (`BoundaryRelations.fs:1255`, with `Disjoint(item, iterator)`) and a conformance using it is admitted with no
  proof (run p19h: 42 on main, int, c1); the item then reads as an exclusive lend (run p19i SEM202), so the stated
  `Disjoint` is neither authenticated (FN7 requires producer proof, MIR061) nor used. Evidence: run. Resolution:
  refuse the preset at a conformance until the partition proof exists (SEM-located), or implement it. Row
  (default: refuse). Whether the unproven `Disjoint` is projected and trusted source-free is unverified (two-package).
- **D-11** Decision-log form. CALLER-DEFAULT1 is a prose section (`decision-log.md:9-33`), not a `| ID |` row; the
  log's own header and the audit tooling (`grep "^| ID "`) assume rows. Resolution: add a row that points at the
  section. Routine.
- **D-12** Id hygiene. The audit charter cites `RETENTION1` and "B2 take retention"; the log has
  `NESTED-ARG-RETENTION1` (:1582), `PLAIN-RETENTION1` (:1581), `CLOSEOUT-C6-RETENTION1` [c6/int] and
  `NESTED-TOKEN-RETENTION1` [c78]; B2 is C6's member id. Six ids exist only on branches (`_brief-common.md:79-81`).
  Resolution: one id per decision, landed with the branch; the log gets an index row per branch-only id at
  integration. Routine.
- **D-13** No written soundness promise. No `language/*.md` sentence states "no use after the owner's end / no
  conflicting access"; A4 assembles it from five documents and the plan. Evidence: `grep -rin "use-after|dangling|
  stale" language/*.md` hits only `concurrency.md:10`. Resolution: add one paragraph to `constitution.md` "Safe Buk
  guarantees" naming (a)-(d) of A4 and pointing at `borrowing.md`. Owner (constitution change), proposed row with
  A4's text as the default.
- **D-14** Unsafe wording. `unsafe-ffi.md:19-25`: "Unsafe never disables ... borrowing ... checks" versus
  `borrowing.md:391-393`: collections, owners and claims do not carry a raw pointer's loan ("its provenance is the
  unsafe code's obligation"). Both are true but the first reads as complete coverage. Resolution: `unsafe-ffi.md`
  names the raw-pointer carrier limit. Routine.
- **D-15** EL1 exclusive-capable set. EL1's row (`decision-log.md:1181`) names `change` parameters, Look write
  tokens and a Change environment; BA11 (:1253) and `borrowing.md:216-217` add Take inputs that can carry a writable
  borrow (`TransferSource true`, `BoundaryRelations.fs:1721`, `exclusiveCapable` :1877). EL1's row is not marked
  amended by BA11. Resolution: amendment note. Routine.
- **D-16** Callable result authority. `ownership.md:50-51`: a callable's result depends "on every Look or Change
  argument that can be a borrow source, each with the authority of its mode"; EL1a (`borrowing.md:221-222`,
  `callables.md:447-449`): a read-only path is shared from every source, change sources included. Evidence: run
  p04 (shared loan on the change source: SEM202 at its write, as EL1a says). Resolution: `ownership.md` defers to
  EL1 ("with the authority of the path's reading"). Routine.
- **D-17** TEMPLATE-RESULT1 superseded in part. `decision-log.md:1565`: an unnamed source means "the function
  publishes no result contract and every use falls back to the conservative reading"; TEMPLATE-DEFER1 (:1573) and
  `borrowing.md:152-158` make it a deferred exit completed per application by the caller default. RESULT1's row
  carries no amendment note. Resolution: mark it amended. Routine.
- **D-18** Verified/Explicit and the view-free relaxation. CO-R59a relaxed call-result access atoms on view-free
  concrete results to backing loans and recorded "no public semantics move"; CO-R96 then limited it to inferred
  relations because reading stated borrows that way "would silently narrow borrowing.md:296-297/:733-736". A
  semantic choice was made, reclassified and re-scoped within one sprint without a decision-log row on main.
  Resolution: a row for CO-R59a/CO-R96 at the integration landing (it is public: the `.bki` bit). Row.
- **D-19** Compiler-owned mutators. `borrowing.md:386-390` and BA8 name `List.AddReserved` and `Add`,
  `SmallList.Add` and `Set`, `OwnedArray.Set`; `MirFacts.mutatorRetention` :2561 has three intrinsic arms
  (checked-capacity insert, `SmallListAdd`, `SmallListSet`). `List.Add` and `OwnedArray.Set` are not intrinsics on
  main (no `MirOwnedArraySet` form; `lib/Std.Kernel` has no `func Add(` on List), so their retention comes from
  another route or not at all. Evidence: read; unprobed. Resolution: probe `OwnedArray.Set`/`List.Add` with a span
  element and a source write; align the list. Routine, after the probe.
- **D-21** Viewed storage has one design and two implementations. `compiler/borrow-solver.md:194-198` lists as
  deferred "MirRelationInference and MirFlowVerification using BorrowPlaces instead of their own place walks";
  CO-R174 widened the inference scanner to the loan check's model, CO-R176 made full unification in-sprint, the
  design (`c1-viewed-storage-unify.md` [c1]) names `BorrowViewedStorage.fs`, and the C1 head has no such file
  (`git diff --name-status 3cf422e1c 11692067a -- src/Buk.Mir`: modified files only). Evidence: read; run r01/r02
  (main wrong code, c1 rejects). Resolution: the unification is the mechanism that removes the class; it is not
  landed anywhere. Routine (status statement for the plan).
- **D-22** Partition receiver rule. OD2b (`decision-log.md:1015`): sub-view methods "take the token by Look";
  the binder refuses `a.AsMutableSpan().SplitAtMut(2)` with "MutableSpan partitioning requires a mutable span"
  while a `let` token is admitted (run p12 versus p12c). The rule is "no partition of an rvalue", the text says
  "mutable". Resolution: fix the text; document the rvalue rule in `arrays.md`. Routine.
- **D-23** Two deciders of the shared downgrade. `borrow-solver.md:1711-1712`: MIR reports SEM202 "on every body
  ...; the binder no longer decides it". The binder still refuses a direct write through a downgraded token first
  ("SEM202 [binding] field assignment requires a mutable root", run p10), MIR decides the forwarded form (run
  p10b). Same code, two owners, two texts. Resolution: either the binder's mutable-root rule is documented as a
  distinct, earlier rule, or it is removed for token places. Routine.
- **D-24** SEM100 names no reason. A conformance whose members are declared inside the `conform` block fails
  with "accessible member contract does not satisfy 'Next'" and nothing else (run p19b-f); the same text would
  cover a relation mismatch. Resolution: the diagnostic names the unmet contract part (W5/diagnostics). Routine.
- **D-25** Solver doc atom list. `compiler/borrow-solver.md:31-42` lists eleven atoms without `FailureRelation`;
  `borrowing.md:103` and `BoundaryRelations.fs:56-65` have it (FR1). Resolution: add it. Routine.
- **D-26** `RetainedUntil`'s second argument. `borrowing.md:98`: "owner or operation"; code:
  `RetainedUntil of BoundaryPlace * BoundaryEvent` (:44) and `.RetainedBy(o)` maps to `Release o`
  (`SignatureBinding.fs:474`). Consistent in intent, different in shape; moot if D-09 deletes it. Routine.

## H3 and H4

**H3 (semantics underspecified; writers decide locally; reviewers disagree): partial.**
- *Refuted for the boundary algebra.* The atoms, their validation and their readings are one text
  (`borrowing.md:82-334`) and one module (`BoundaryRelations.fs`), and 14 of 15 boundary probes gave the documented
  verdict (run p04-p08, p11, p13b-p16, p20; the exception p19h is D-10). Reviewer reports do not dispute readings:
  across 37 reports the word "disagree" appears 7 times, all about mode or route disagreement, never reviewer versus
  spec (`reviews/*.md`); reports cite owner docs 65 times and probes 471 times (grep counts).
- *Confirmed for in-body construct semantics.* Nothing normative enumerates what creates or views a loan (D-03),
  so writers decided by shape: BP-R236 records that "three shape-based rules each left a use-after-free" before a
  provenance rule was written; CO-R164 had to rule that rooting follows "the operation's loan semantics, not a list
  of operation names"; CO-R174 that roots are set-valued and aggregate-aware. The sprint logged 26 QUESTIONs and 24
  decision-row mentions in its journal, added 14 decision ids on the integration branch and 6 that exist only on
  branches, and changed `language/borrowing.md` 52 times and the decision log 345 times since 2026-09-24
  (`git log --since`). The integration branch carries 193 lines of owner-doc change main does not have.
- *Reviewer disagreement is really reader disagreement.* The 22 defects were two code readers answering one question
  differently (`elementRootOf` versus `valueViews`), found by reviewers' probes, not by interpretation disputes.
  Where semantics were decided locally they were re-decided later in the same sprint (CO-R59a "no public semantics
  move" reclassified by CO-R96, D-18).

**H4 (boundary summaries cannot express needed facts; fail-open or over-conservative workarounds): partial.**
- *Confirmed for over-conservative.* The algebra grew by five atoms or readings in four weeks, each closing a case
  the previous algebra rejected: BA1 transfer, BA8 retention, CRS1 Change-source backing, FN2 `PriorBackedBy`,
  FR1 failure facts; three more are designed on branches (CENV1/CENV2 and CO-R9 environment facts, the Take
  retention summary). Named expressiveness limits, each a fail-closed rejection of a sound program: no fact may
  name a `func take` environment (`BoundaryRelations.fs:980-983`); retention names whole inputs only (SEM201 on a
  path, `borrowing.md:346-350`); a store through a token held in a Change input is published as the whole-input
  `backed_by` and read conservatively (NESTED-TOKEN-RETENTION1 [c78]); contracts name no element path, so an
  element getter reads as a view of the whole array (CENV2 [int]); a deferred template rejects every precompiled
  consumer (TEMPLATE-DEFER1, CO-R31); a scope helper's child borrow is SEM351 because "no boundary relation yet
  says that a scope retains a helper's parameter" (`borrow-solver.md:1568-1570`); a borrowed failure payload has
  no presentation (CLOSEOUT-C9-FAILREL1); a `change`-capturing closure that stores its argument is SEM359 with
  nothing to state (run p17); Replace through a Look token is SEM351 (run p02).
- *Refuted for fail-open as a consequence of the algebra.* Every fail-open defect of the sprint (#16-#22, CO-R128
  empty origins, #19 missing access flow) came from body-side scanners and a missing P4 access read, not from an
  atom that could not say something; the workaround style the rulings chose was fail-closed (CO-R128, CO-R171
  "unknown = written", CO-R172 "Access = None"). The one algebra-level unsoundness I found is D-10: a preset that
  states a `Disjoint` nobody proves (today harmless because nobody consumes it).

## Confidence and gaps

- **Verified by probe (run):** the boundary verdicts of EL1a, BA8 retention, PLAIN-RETENTION1, RE1 upper bounds,
  STORE-ESCAPE1, OD2b (direct, downgraded, forwarded), BA16 versus BA16b (main/c1 versus int), SplitAtMut halves
  and their source-write twin, FAIL-EXIT1, FR1, access ceilings, SE1 scope ends, FN2 direct (change token) and
  through a template, Replace through a Look token (SEM351), `.ExclusiveLend` and `.ExclusivePartition` presets,
  a vacuous `generation_bound`, the conservative closure-retention SEM359, Box.Get-then-move; and the wrong-code
  reproductions a07 (main exit 1; int SEM202; c1 SEM351) and b04 (main and int oracle poison; c1 SEM329). Every
  accepted program also ran under the oracle (`probes/W1/results-*-oracle.txt`).
- **Read only:** the A1 table's inference and `.bki` columns (from `MirRelationInference`, `BorrowExports`,
  `ProjectionEncoding`), the A2 definition sites, the branch-only decisions (CONFREF1-U, BA16b, TEMPLATE-PART1,
  CLOSEOUT-C6-*, NESTED-TOKEN-RETENTION1, CENV1/2, CO-R9), the C1 design and matrices, and the trust text.
- **Not checked:** whether the unproven `Disjoint` of `.ExclusivePartition` reaches `.bki` and is trusted
  source-free (needs a two-package probe); `List.Add`/`OwnedArray.Set` retention routes (D-19); Box reclaim or
  `IntoInner` under a live `Get` view (D-04); the HIR versus MIR held-payload lists for an opaque wrapper over a
  view (D-07) by probe; CONFREF1-U on int by probe (the corpus moves listed in its row stand in); the two
  borrowed-local producers (`HirBorrowedFacts`, `MirCleanupVerification.borrowedLocals`) for agreement; the
  P4 Access = None precision loss (CO-R172's open REPAIR) by probe; any Std (`lib/`) contract beyond grep counts.
- **Next with more time:** two-package probes for D-10 and for the FN7 Disjoint path; an opaque-over-view probe for
  D-07; a `Shared.Get` across `await` probe for the NoSuspend/crossing atoms (A1 rows read only); a check that every
  `.bki` atom kind has at least one producing corpus case (the decoder admits more than the producers emit, D-09);
  and a diff of `language/borrowing.md` on c1/c5/c78 against int to list every semantics sentence that exists on
  exactly one branch.
