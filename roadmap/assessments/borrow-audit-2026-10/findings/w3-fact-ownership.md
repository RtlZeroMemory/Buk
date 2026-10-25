# W3: fact ownership audit (borrow audit 2026-10-25)

Trees: citations are origin/main `3cf422e1c` unless tagged; `[int]` = integration `c02c84907`; `[c1]` = C1
`11692067a`; `[c12]` = C12 `53972e580`. The exhaustive table is `w3-producers.csv` (one row per producer).
Probe programs, scripts and raw results are under `probes/W3/` (its README has the full verdict table); "run"
marks a claim I executed there, "read" a claim from code.

## Summary

- **Questions audited: 14**: the 13 seed questions (the access-summary pair P5/P6 is covered under Q3) plus
  the "described result" predicate family (Q14). Owners on main: **one owner: 2** (Q7 argument authority and
  token reach, one rule each with adapters; Q13 reaching definitions); **two producers: 5** (Q1 viewed
  storage, Q3 call writes, Q5 result contract and its dependent check, Q6 element backing, Q12 failure facts);
  **three or more: 7** (Q2 caller-default sources 3, Q4 Take retention 3, Q8 value-to-place 3 (+1 on C12),
  Q9 type-carry predicates 5+, Q10 partition children 3, Q11 closure walks 4, Q14 described-result predicates
  3). The integration turns caller-default sources into one predicate (CO-R78, CO-R143) and adds a second,
  independent Take-retention derivation; C1 shares `callWrites` (CO-R171) and the aggregate part selection
  (CO-R175) but still has two viewed-storage readers (design OPEN, CO-R176).
- **H1 is partial, not "dominant".** Of the 22 CLOSEOUT-002 soundness defects, **10** are explained by two
  producers answering one question with different models (#2, #7, #8, #12, #14, #16, #19, #20, #21, #22), **6**
  by a single producer with a missing or fail-open arm (#4, #5, #9, #10, #13, #15), **2** by the same arm
  missing from both producers at once (#17, #18: C1 added `partitionOperand` to `valueViews` and the scanner
  alike), **3** by a fact that did not exist (#1 element backing at construction, #6 and #11 the callable
  environment carrier), and **1** is not a borrow-fact defect at all (#3, exit reclaim order in
  `MirTransforms.addReclaims`). Disagreement is the largest class (45%) and explains 5 of the 7 in #16-#22,
  but a majority of the 22 come from missing arms, shared gaps and missing facts. Probe evidence
  (run): on main `PutS` in `a01`/`a02`/`a11`/`n1` publishes `SharedBorrow(result,[z]); BackedBy(result,[z])`
  while the body writes `x` into the returned array through a token; on C1 the same contract names `x` and `z`
  and every one of the 12 unsafe programs is rejected; the valid twins run 42 on all three trees.
- **The inverse of H1 also bit:** #15 published `Owned` over a borrowing body and no verifier fired, because
  `BorrowExports.verifyResultContract` re-runs the same inference (`BorrowExports.fs:320`, `:554`); C12's
  `MirResultOrigins` [c12] exists to make the check independent (its header, lines 16-24).
- **Live disagreements today (run):** `[int]` `a11-helper-first` and `gates-c1-i01` are MIR057 internal errors
  (binder `TakeRetention` publishes `handsBack=False`, MIR derives `True`); `[int]` `a07-holder-pick` is rejected
  by a loan conflict at `m.Mut()` while main accepts it and C1 rejects it at the return; `b04` runs 42 natively
  and 0xDDDDDDDE under the oracle on main and int.
- **H2 is confirmed for the producers that failed, partial overall.** Main's `elementRootOf` is a literal
  operation list with a last-store-wins map (`MirRelationInference.fs:155-190`, `:175`); `#4` and `#10` were
  fail-open `[]`/empty-origin arms; the FactProducerGate allowlist still records **432 open (fail-open)
  catch-all arms on main and int, 430 on C1** (`probes/W3/allow.py` over the three allowlists), 24 of 28 in
  `MirFacts`, 37 of 63 in `MirFlowVerification`, 12 of 16 in `BorrowIssue`. Against that, the operator loans already go through one classifier
  (`BorrowCalls.compilerKnownLoan:558`, RR-36), `TokenReach`, `ArgumentAuthority` and C1's
  `elementWriteSources` are written as provenance rules, and BP-R236 (2026-10-21) post-dates most of the code.
- **Why "one owner per fact" stopped:** the programme unified the four Sept-2026 duplications it named
  (relations, access, argument authority, token reach, Copy/MustDrop, panic lists) and the fine split made
  every `Borrow*` function fit 150 lines, but (a) the split left `MirRelationInference.inferFrom` as one
  2,400-line function with four oversized-ratchet rows, outside the `Borrow*` size gate; (b) the "place
  extraction and type predicates" rows were deferred by fsproj order (`compiler/borrow-solver.md:196-200`);
  (c) new facts (element backing, token writes, caller default) were added on both sides of the P3/P6 seam by
  different writers, so the seam re-grew duplicates the Sept audit never had; (d) the gate that exists
  (catch-all ratchet) counts arms but does not say who owns a question.

## Questions

### Q1. Which storage does this value view?

Producers on main: the loan check's `BorrowIssue.valueViews` (`:375-530`, with `viewedSteps:609`,
`viewedAliases:640`, `collapsedPlace:530`) and relation inference's `elementRootOf`
(`MirRelationInference.fs:134-198`). They answer the same question with different models (read):
- `valueViews` is place-based and per path: it walks `Views.Definitions`, selects aggregate parts
  (`fieldParts`/`elementParts`/`payloadParts`), follows transfers (`transferredViews`), reads a call's
  `ExclusiveBorrow` sources (`callSteps`) and sends every operator through the one classifier
  (`MirUnary _ | MirBinary _ -> ... compilerKnownLoan`, `:498-503`).
- `elementRootOf` is a local-root map, single-valued (`Map.ofList`, `:175`: the last store wins), with a
  literal arm list: `MirFixedArrayIndex` address, `GetMutChecked`, `AsMutableSpan` x3, a token `LoadLocal`, a
  token case payload (`:155-190`). It has no aggregate, no call-result and no iterator arm.

Disagreements and defects: #16 (iterator token: `MirMutableSpanMut`/`Next` are exclusive loans in the one
classifier, `MirModel.fs:1335,1339`, so `valueViews` roots them and the scanner's list did not), #20
(single-valued vs set-valued), #21 (no aggregate parts vs `fieldParts`), #22 (no `BackedBy`/multi-source call
results vs `callSteps` + `transferredViews`). #17/#18 are different: neither reader had a partition arm; C1's
diff adds `partitionOperand` to `valueViews` (`[c1] BorrowIssue.fs`, `| None, None -> partitionOperand ...`)
and classifies by `ExclusivePartitionUse` in the scanner (`[c1] MirRelationInference.fs:199`).

Probe evidence (run, `probes/W3`): the 12 unsafe programs (`a01`-`c09`, `m6`, `n1`) are accepted on main and
int (exit 1, or 42/0xDDDDDDDE for `b04`/`b13`) and rejected on C1 (SEM351/SEM329); the valid twins run 42 on
all three. `explain borrow` on exported copies (`probes/W3/x/explain-main-x-a01-ifvalue-then.txt`) shows main's
`PutS` contract `SharedBorrow(result,[param 1]); BackedBy(result,[param 1])`: parameter 0 (`x`, written into the
returned array through `v.Replace(x)`) is missing, so the caller's loan check, which trusts the contract,
lets `Make` return a view of its dead frame. `explain-c1-x-a01-ifvalue-then.txt` names parameters 0 and 1.
The a01/a02 twins differ only in which array is returned and get the same contract on main (both wrong);
on the C1 head the reviewer saw a02 rejected and a01 accepted (rev-c1-5-r1 F1), the signature of a
last-store-wins map.

State: main and int two producers, open; C1 two producers converging (set-valued, aggregate-aware,
provenance, fail closed; `BorrowForms.constructedParts:265` shared, CO-R175); the one owner
(`BorrowViewedStorage.fs`, `[c1] designs/c1-viewed-storage-unify.md`) is designed, not built, and the owner
ruled it in-sprint (CO-R176). The design names the remaining model gap honestly: repoint facts (affine,
token retentions) exist only on the loan-check side.

### Q2. Caller-default sources of an unstated slot or callee

Main has three readings of "which arguments may an undescribed result live in" (read):
`MirRelationInference.fs:1336` (`mayCarryRelation || AllocationBackedTypes`, plus `undescribedIndependent:1314`
and `callableOnly:1303`), `BorrowRecovery.undescribedBacking:1983` over `carriesBacking:1913` (view or
allocation-backed or callable when backing-only, plus `Allocator`), and `BorrowExports.callerDefaultBacks:480`
(allocation-backed **and not** `canCarryBorrow`, or `Allocator`): the export check's set is strictly narrower
than the recovery's. Defects: #7 (C2 N-2, journal `:133-144`: inference published only the described facts,
fixed by "a unified predicate `BorrowRecovery.callerDefaultFollows` (recovery + export check)") and #12
(journal `:369`: "one caller-default predicate `MirRelationCatalog.callerDefaultSource` read by every
inference/recovery/export reader").

Integration: one predicate `MirRelationCatalog.callerDefaultSourceOf:47` / `callerDefaultSource:60` [int]
(StringView, relation, allocation-backed, callable types, `Allocator`), read by inference (`:1223`), recovery
(`callerDefaultFollows:2100`), the export check (`callerDefaultBacks:496`), `MirContracts:2310`,
`MirFlowVerification:655` and the scheduler (`:1234`); the unstated-slot half is one rule
`RelationDescriptor.refinesConformanceSlot` parameterized by that predicate and `slotUnstated:1241` over
`BoundaryRelations.describesResult:622` (CO-R143, `[int] designs/c2-confref-unstated.md` "One rule, every
reader": SEM356 at P6, the MIR verifier, BKI202 at import). C1 branched at `f928aa9ce`, before C2's merge
(row 20 of the integration record), so it still carries main's three readings. Residual: two "states a result
fact" tests coexist on int, `statesResultFact` (`BorrowRecovery.fs:2128`, excludes `Owned`) and
`describesResult` (includes it); the comments say the difference is intended (TV-11 vs CO-R143), but it is a
drift point with no test naming it. Verdict: duplicated on main (3), unified on int (1), open on C1.

### Q3. Does a call write through argument i?

Main: one rule, `BorrowIssue.callWrites:661` (a non-Look access of that parameter in the applied summary, or
no summary), but private to the loan check's `writeTokenRetentions:834`; inference had no token-write flow at
all, so a call writing a token argument published nothing (#19, CO-R171, journal `:587-593`). C1 moves it to
`BorrowModel.callWrites:209` [c1], read by `BorrowIssue:821` and `MirRelationInference.tokenWriteFlows:575-598`
through `BorrowCalls.inferenceCall`'s `Access` field (CO-R172 notes the cost: local callees read
`Access=None`, fail closed, until a callee-first P4 access exists). Int still has the private copy
(`[int] BorrowIssue.fs:984`) and a blind inference: `b04` runs 42 natively and 0xDDDDDDDE under the oracle on
main and int (run), SEM329 on C1.

Behind it sit two notions of "what does a body access": P5's `MirSummaryScheduler.witnessedAccesses:1404-1742`
(the binder's mode rule ported to MIR, no callee summaries, no fixed point) and P6's
`BorrowAccesses.generateAccesses:2596` (the solver's own accesses). This is Sept D2 row 1 unchanged and is a
documented deviation (`compiler/borrow-solver.md:766-790`, coordinator decision 3). The summary `callWrites`
reads is P5's; the conflicts the solver finds are P6's.

### Q4. What does a result hand back / retain (Take retention)?

Main: three hand-maintained copies of the fallible-Take disposition walk, the binder's `FunctionSummaries`
(`:1544` `HandsBack`, `:1591`), `HirCallContracts` (its header, lines 7-9: "a hand-maintained mirror of the
binder's FunctionSummaries walk ... any rule change goes into both copies (and MirCallContracts) together")
and `MirCallContracts.takeHandsBack:236`. Integration (C6 B2): a binder producer `Binding/TakeRetention.fs`
[int] (466 lines, flow-insensitive may-flow by name steps, type fallback for unsummarized callees) and a MIR
re-derivation `MirTakeRetention.fs` [int] (449 lines, taint through moves, aggregates, call results and stores,
coverage not equality, MIR057). Live disagreement (run): `g01-c1-i01-smalllist-next` and `a11-helper-first`
are MIR057 on int ("published Some(handsBack=False) derived Some(handsBack=True)"); the record's merge row 28
attributes it to C1/C11 element facts meeting C6's binder walk, MIR's derivation being the reference
(CO-R173). `a11` is a one-line witness the gate did not have: `take m: MutableSpan[...]` returning
`m.GetMutChecked(0)`. Verdict: two producers by design (V), and the binder one is the weaker model; the
three-copy disposition walk is still on every tree.

### Q5. What does a result borrow / what backs it (result contract)?

Main has one producer, `MirRelationInference.inferFrom:1097-3495`, run by `MirSummaryScheduler.produce` (P3;
BA6; `HirRelations.fs` header: "HIR produces no body-derived contract"). That function is 2,400 lines, holds
its own place walk (`:1449`), its own caller-default reading (Q2), its own element storage (`:2501-2504`) and a
per-local origin join (`joinedOrigin:1958`, G2a), and is carried by four oversized-ratchet rows
(`FactProducerGateAllowlist.fs:712-716`). The checks are not independent: `BorrowExports.inferReturning:320`
and `verifyResultContract:554` re-run `MirRelationInference.ExitInference` on the live returns, and
`MirSummaryScheduler.verifyRederivationWithWork:2853` re-runs the scheduler (VC1-R, Paranoid/Shadow). So #15
(journal `:401`, CO-R133: a forwarded call result dropped a parameter-storage origin reached through a
projection; `Owned` published over a borrowing body) passed every verifier, because every verifier is the
producer. C12's `MirResultOrigins` [c12] (1,409 lines, MIR090) is the deliberate second model: a forward
origin dataflow composing callee contracts, with the caller default as `Top`, compiled before recovery and
inference so it cannot call them (`[c12] designs/c12-result-contract-verifier.md` §2). Sept 2026 had two
algorithms (HIR published, MIR authenticated); S1a made MIR the only producer (BORROW-OWNERS-001); the
programme then had zero independent checks until C12. The HIR side (`HirCallContracts`, `FunctionSummaries`)
no longer answers this question (read: no `inferRelations` caller remains in `src/Buk.Semantics`).

### Q6. What is an element's backing (EB(C))?

A fact that did not exist as such before CLOSEOUT-002 (BP-R230 "a new body fact"; member C1,
`roadmap/slices/BORROW-CLOSEOUT-002.md:54-62`). On main it is answered by the recovery's store graph and
derived-write scan (`BorrowRecovery.elementStorage:1709`, `derivedWriteSites:2176`,
`parameterElementsWritten:2279`, `recoverDerivedWrites:3444`) and read by inference through
`elementStorage` (`MirRelationInference.fs:2504`) plus `BorrowCalls.ownerBackingCall` for initialized owners.
Defects: #1 (construction: initializer results not in the container's backing; C1 F1 `ae5bf5fe5`), #2
(move-out: `MirListNext`/`SmallList Next`/`IntoIter` had no recovery arms while inference read `Next` as
derived, journal `:83`; C1 F2 `de78247fa`), #10 (CO-R128: empty origins for an element read the recovery could
not follow were fail-open; now UNRESOLVED), #13 (C4b: retention-call sites were missing from the derived-write
scan; the fix added a `RetainedValue` site kind "in the one scanner, read by recovery and inference", journal
`:373`, `[int] BorrowRecovery.fs:2368`). CO-R12 names the intended owner (the `MirModel` element table:
`MirModel.elements`/`elementCallbacks`, integration record row 5) and C1's `elementWriteSources` reads the
container's element storage by provenance. Verdict: one scanner on int for derived writes (C4b), one element
table for construction/move-out (C1), but inference and recovery still each hold an element-storage reading;
the fact is young and its owner is still being assembled.

### Q7. Argument authority (SEM125) and write-token reach (OD2b)

Rule: `src/Buk.Base/ArgumentAuthority.fs` (`firstConflict`, `lent`), one definition. Adapters: `BorrowArguments`
(MIR066, every fact: transient, created, carried, lent; `:675`, `:747`, `:787`), `MirFlowVerification.callAuthority`
(MIR033, lent facts only, its own six-arm place walk `:402-411`), `HirOwnershipVerification:648-660` (HIR027, lent
facts, imported capsules). Sept 2026 had four independent implementations (audit §4.1 row "Call argument
authority"); BORROW-OWNERS-002 made it one rule with three fact adapters, and the adapters differ by
construction (`compiler/borrow-solver.md:1241-1299`): the verifier's walk admits `ViewRead` and `ErasedPack`
and nothing else. Token reach: `src/Buk.Base/TokenReach.fs` one definition, `BorrowTokenReach` (SEM202) and
`HirTokenReach` (HIR086) step views, and an explicit, tested split for reassigned locals (TOKEN-REACH-DEFER1).
Verdict: one owner each; the residual duplication is the place extraction in the adapters (Q8). No CLOSEOUT-002
defect is in this family.

### Q8. Value-to-place extraction

`BorrowPlaces.place:317` is the owner named by the module map, but `MirRelationInference.inferFrom/place:1449`,
`MirFlowVerification.callAuthority/place:402` and `[c12] MirResultOrigins.placeOf:404` are private walks
(read). The module map records the deferral and its cause: "`MirRelationInference` and `MirFlowVerification`
using `BorrowPlaces` instead of their own place walks (which needs `BorrowPlaces` moved above
`MirRelationInference` in the fsproj)" (`compiler/borrow-solver.md:196-200`). The C1 design's `viewedPlaces`
needs the same move. No defect in the 22 is attributed to this family directly, but #20's last-store-wins root
map is exactly what a shared place-with-definitions walk would have made impossible.

### Q9. Which types hold a view / can carry a loan / are write tokens / are MustDrop

The type sets are built once (`MirFacts.allocationBackedTypes:1495`, `borrowReachableTypes:1535`,
`callableReachableTypes:1566`, `writeTokenHolderTypes:1585`; `MirRelationCatalog.catalogWithWork`), but the
predicates over them are many and local (read): `MirRelationCatalog.carriesRelations:36`;
`BorrowRecovery.canCarryView:600` (view only), `canCarryLoan:607` (view + allocation), `carriesBacking:1913`
(+ callable when backing-only); `BorrowExports.canCarryBorrow:112` and `BorrowForwarding.canCarryBorrow:54,:863`
(= `canCarryView`) against `BorrowRecovery.fs:2844,:3102` where the same name `canCarryBorrow` is bound to
`carriesBacking`; `BorrowAccesses.canCarry:688` (view + callable); `MirSummaryScheduler.resultNeedsContract:290`
(view + allocation + callable); and inference's own `mayCarryRelation`/`callableOnly`/`viewFreeOwner`
(`:1194`, `:1303`, `:1216`). Three meanings, one name reused for two of them. The caller-default use of these
sets caused #12 and was unified on int (Q2); the rest is open. Write tokens have one definition
(`MirParameterPassing.writeToken:111`). Copy, MustDrop and storage owners are binder/MIR twins kept in step by
an agreement test (`MirFacts.fs:166-169` "The MIR twin of `OwnershipObligations.storageOwnerRoot` ...
`OwnershipAgreementTests` checks they agree"; BORROW-OWNERS-005).

### Q10. Partition children and their source loan

The loan issue knows a partition child's source by construction (`BorrowIssue.partitionParents:1285`,
`issuePartitionChild:1354`, `partitionSplitAt:1451`, `partitionGetDisjointMut:1505`, `partitionNext:1563`), and
`MirModel` classifies the operations once (`ExclusivePartitionUse`, `:1231`, `:1305`). Neither viewed-storage
reader consulted that classification on main: `valueViews` reaches `compilerKnownLoan`, which returns no loan
for a partition, and the scanner's list had no arm, so a write through a `SplitAtMut` half or a
`GetDisjointMut` token into a local array was never rooted (#17, #18; rev-c1-4-r1 F1/F2, "base too"). The MIR
side also keeps partition operations in three literal name lists (`MirRelationInference.fs:38`, `:1732`,
`:2238`) on every tree, beside the classifier. CO-R164 fixed both readers by reading the classification
(`[c1] BorrowIssue.partitionOperand`, `[c1] MirRelationInference.fs:199`); the name lists remain.

### Q11. Closure environments

Four modules each walk captures with their own code: `BorrowIssue.closureCaptureDependencies:76` /
`captureDependencies:163`; `BorrowForwarding.closureSources:291`, `forwardClosureSources:307`,
`forwardInvokedCaptures:621`; `BorrowRecovery.graphEnvironments:442`, `changedCapturePlaces:614`;
`MirRelationInference.captureFlows:284`, `closureFlows:305`, `uncalledClosures:377`; `MirClosureEnvironments`
owns only placement (its header). The missing fact is a callable value's environment as a carrier at its
creation site: #6 (journal `:157`: a callable type stating `backed_by(self, s)` on `func change(take s)` was
admitted by `isRetentionTarget` while the caller's retention targeted the callable value, never its Change
captures) and #11 (journal `:274`: a closure body's store through a captured token applied at no invocation).
Both are refused fail-closed today (SEM311/BKI223, CO-R41) pending `[int] designs/c5-callable-env-facts.md`
("environment facts on callable types"). Verdict: missing fact, with a contract-admission/consumer
disagreement on top.

### Q12. Failure-exit facts (FR1)

One atom (`FailureRelation`, FR1). Producer `MirRelationInference.inferFailureFactsWithCatalogAndOwnerBacking:3562`
with `failurePayloadCall:1324`; caller reading `BorrowRecovery.failureBacking:1938` (backing-only); the
export check's `inferReturning failure=true` re-runs inference. On main the producer and the caller reading
filter the arguments by different local type lists (Q2's class); on int both read `callerDefaultFollows`
(CO-R78). The fail-exit landing of moved Take inputs is C4b's row `precision/fail-exit-moved-take-input-landing-order`
(`[int] members/c4b-matrix.md:17`), "closed by construction: one derived-write join per `(local, fallback)`".
No one of the 22 is attributed here; the family shares #12's root.

### Q13. Store recovery / reaching stores

One owner: `MirStoreRecovery` (reaching definitions; header lines 1-8), read by `BorrowRecovery` (8 call sites;
`storesReaching:903` family over `graphFor:528`), `BorrowForwarding` (3) and `MirRelationInference` (3) (read,
`grep -c`). The duplication is one level up: inference keeps its own flow-insensitive per-local join
(`wholeStores:1823`, `joinedOrigin:1958`, G2a) rather than reading the recovery's reaching stores, and the
#20 last-store-wins map was an inference-side root table, not a recovery result. Verdict: one owner for the
primitive, two models for "what does this local hold" above it.

### Q14. "Described result" predicates (added)

Three same-named predicates answer three questions: `MirSummaryScheduler.describesResult:308` (does this body's
result need a contract: result type in the catalog sets and a return exit), `BorrowCalls.describesResult:1205`
(do a call's facts describe its result: owns, borrows or transfers), and `[int] BoundaryRelations.describesResult:622`
(do relations state any result fact, `Owned` included; CO-R143's slot test); beside them
`BorrowRecovery.statesResultFact:1959` (any result fact except `Owned`). The last two differ on `Owned` by
intent (comments at `BorrowRecovery.fs:1955-1958` and `BoundaryRelations.fs:618-622` [int]) and nothing pins
the difference.

## History: why "one owner per fact" stopped where it did

| Question | Sept 2026 (BORROW-AUDIT-001 D2/D7) | Main `3cf422e1c` | Int / C1 | What unified it |
| --- | --- | --- | --- | --- |
| Result relations (Q5) | two algorithms, HIR published and MIR authenticated (§4.1 "Result relation summary", §9.4) | one producer; checks re-run it | C12 adds an independent verifier | BORROW-OWNERS-001 S1a (BA6), `HirRelations.inferRelations` deleted |
| Access summary (Q3/Q14) | binder producer plus a second MIR notion (§4.1 row 1) | P5 `witnessedAccesses` plus P6 `generateAccesses` | unchanged | S1b moved the producer to MIR; the two notions stay by decision 3 |
| Argument authority (Q7) | four implementations (§4.1, §9.7 item 1) | one rule, three adapters | unchanged | BORROW-OWNERS-002 |
| Token reach (Q7) | binder only, HIR admitted writes (§4.1) | one definition, MIR + HIR views | unchanged | BORROW-OWNERS-003 |
| Copy / MustDrop / panic lists (Q9) | 11 + 6 adapters, seven panic lists (§9.1, §9.4) | twins with agreement tests | unchanged | BORROW-OWNERS-005/006 (B4) |
| Place extraction (Q8) | §9.8 rank 5 | owner `BorrowPlaces` plus three private walks | C12 adds a fourth | deferred (`borrow-solver.md:196-200`) |
| Viewed storage (Q1) | not a row: inference had no element roots in Sept | two readers | C1: converging, owner designed | CO-R164/CO-R171/CO-R174/CO-R175; CO-R176 keeps it in-sprint |
| Caller default (Q2) | not a row: G10B was one reading inside recovery | three readings | int: one predicate | CO-R78, CO-R143 |
| Call writes (Q3) | not a row | one private rule, inference blind | C1: shared | CO-R171 |
| Take retention (Q4) | three disposition copies (`HirCallContracts` header) | same | int: producer plus re-derivation | C6 B2; the three copies remain |
| Element backing (Q6) | not a fact | recovery scan + inference reading | one derived-write scanner (C4b), element table (C1) | CO-R12, CO-R85 |

What the record says about the stop (read):
- BORROW-OWNERS-001..007 and BORROW-SPLIT-001/002 are all "done"/"landed" (their Status rows). The fine split
  put every `Borrow*` function under 150 lines and installed the catch-all ratchet (BORROW-OWNERS-007). The
  size gate covers `Borrow*` and `MirBorrow` only; `MirRelationInference.inferFrom` (2,400 lines),
  `witnessedAccesses` (339 lines) and `verifyWellFormed` are allowlisted oversized rows
  (`FactProducerGateAllowlist.fs:709-730`). The producer that owns the hardest question is the one the gate
  exempts.
- The final plan's disposition matrix (`roadmap/borrow-final-plan.md:276-327`) absorbs, retires or defers every
  prior slice and names no fact-ownership item: VERIFY-CONSOLIDATE-001 is retired (FN6) with its MIR half
  pushed to Sprint 5 T5.4. Ownership stopped being a tracked goal after story 2.
- The catch-all ratchet measures arms, not owners: 432 open arms are "allowed" on main, the same 432 on int,
  430 on C1 (`probes/W3/allow.py` over the three allowlists); the ratchet proved its worth as a diff tool
  (rev-c1-5-r1 F4 found the two-owner spot through an allowlist rename) but cannot fail a second producer.
- The programme created duplications as it removed them: element roots, token writes and the caller default
  were each added first on one side of the P3/P6 seam by one member, then on the other side by another, with
  the ruling coming after a reviewer's wrong-code witness (CO-R78, CO-R164, CO-R171, CO-R174 are all reactive).
- The remaining unifications are blocked by compile order (`BorrowPlaces` after `MirRelationInference`;
  C1's `BorrowViewedStorage.fs` must sit before it) and by the BorrowIssue split that CO-INT owns
  (`[c1] designs/c1-viewed-storage-unify.md` "BorrowIssue split it needs").

## H1 and H2 verdicts

**H1 (several analyses answer the same question with different models; dominant defect source): partial.**
Classification criterion: A = at the defect's time one producer already answered the shape and another did
not, so one owner would have prevented it; B = no producer handled the shape (missing or fail-open arm) in
the only producer that answers the question there; B2 = both producers lacked the same arm; C = the fact did
not exist; X = not a borrow-fact defect. Numbers (defect list: `takeover-prompt.md:90-98` for #1-#14, the
journal and `handoff-coordinator-2026-10-25.md:70` for #15-#22):

| Class | Count | Defects and the evidence line |
| --- | --- | --- |
| A two producers disagree | 10 | #2 (journal `:83` recovery no arm, inference reads Next), #7 (`:133-144` unified predicate), #8/#14 (`:225`, `:359` `ownerStorageBacking`, `lendsFromBorrowLeaf` shared with C5), #12 (`:369` CO-R78), #16 (`MirModel.fs:1335,1339` vs `elementRootOf` list), #19 (CO-R171), #20, #21, #22 (rev-c1-5-r1 F1-F3 vs `valueViews:375-530`) |
| B single producer, missing or fail-open arm | 6 | #4 (`rejectEscapingStores` `[]` arm, CO-R21), #5 (WC-15 widening), #9 (nested landing, CO-R66), #10 (CO-R128 empty origins fail-open), #13 (one scanner lacked retention sites), #15 (CO-R133 projection arm; verifier same model) |
| B2 same arm missing from both producers | 2 | #17, #18 (`[c1]` diff adds `partitionOperand` to `valueViews` and the classification arm to the scanner) |
| C missing fact | 3 | #1 (EB at construction, BP-R230), #6, #11 (callable environment carrier, C5 design) |
| X not a borrow fact | 1 | #3 (`MirTransforms.addReclaims` exit order, CO-R18) |

So A is the largest class and covers 5 of the 7 defects named in the audit prompt's §0 (#16, #19-#22), but
10/22 is not dominance; the other 12 come from arms, shared gaps and facts, and the two-producer structure
also **hid** #15. Probe evidence for A (run): main vs C1 contract of `PutS`, and the int's MIR057 on `a11`.

**H2 (rules written as shape lists rather than provenance invariants, against BP-R236): partial, confirmed
where it failed.** Confirmed: `elementRootOf:155-190` is a name list and a last-store map; `valueViews` has
explicit `MirBinary(_, (GetChecked | GetMutChecked | FixedArrayIndex), _)` and `IntoIter` arms beside the
classifier arm; three partition name lists at `MirRelationInference.fs:38,:1732,:2238`; #4 and #10 were
fail-open arms; the allowlist's 432 open arms. Refuted in part: operator loans (`compilerKnownLoan:558`,
RR-36 "Every operator loan comes from the one operation classifier"), `TokenReach`, `ArgumentAuthority` and
the C1 scanner (`[c1] elementWriteSources:150`: `ExclusiveLoanUse`, `ExclusivePartitionUse`,
`PreservesPlace`, fail closed) are provenance rules; CO-R164 and CO-R174 explicitly order "not a name list"
and "fail closed". BP-R236 is dated 2026-10-21; most of the listed shape arms predate it, so the honest
statement is: the rule is adopted in the newest code and not yet applied to the standing lists.

## Confidence and gaps

Verified by probe (run, `probes/W3`, 16 programs x 3 trees x 2 modes plus 6 exported twins on main and C1):
the acceptance of the 12 unsafe programs on main and int and their rejection on C1; the main-vs-C1 contract
difference for `PutS`; the int's MIR057 on `a11` and `gates-c1-i01`; the int's SEM202 on `a07`; the oracle
poison on `b04`/`b13`; the valid twins. `g01` runs 103 on C1: attributed to C11's missing exit-spill fix
(`ExitSpills` absent from `[c1] MirModel.fs`), not probed further.

Read only: every producer location and model line in `w3-producers.csv`; the Sept audit rows; the design
notes of C1, C2, C5, C12; the classification of #1-#15 from journal lines (each cited), not from re-running
their witnesses. The A/B split for #2, #8 and #14 rests on one journal sentence each and could move to B on
a closer read of the fix commits (`de78247fa`, `d3de10ae8`); #16's A rests on the classifier read
(`MirModel.fs:1335,1339`), since `valueViews`' answer is unobservable inside `PutC` (nothing to flag locally).
The `[int]` `a07` verdict's mechanism (which merged member rejects it) is not identified.

Method notes: `explain.ps1` and `x/run-x.ps1` call `bukc-host explain borrow` directly on the packages
`probe.ps1` created under the audit worktrees' `.buk/audit/` (a compiler query, no build); the `x/` exported
twins were built natively only, since they duplicate programs already run in both modes.

Not checked: whether int's `witnessedAccesses` and `generateAccesses` disagree on any program (no probe);
whether the two `Owned` treatments in Q14 ever change a verdict; the HIR adapters' behavior on capsules
(no two-package probe was run; the reviewers' library-mode scripts were not re-targeted for lack of time);
`explain borrow` on int and C1 for `b04` and `a07`.

Next with more time: (1) a two-package (library-mode) rerun of `a01`/`a11` to see the published `.bki`
contract and BKI202's reading on int; (2) a differential run of `witnessedAccesses` vs `generateAccesses`
over the corpus (dump both access sets per function and diff); (3) a source-scan count of operation name
lists (`MirMutableSpanSplitAt | ...`) outside `MirModel` as a candidate architecture gate; (4) reading C12's
`MirResultOrigins` against #16-#22's programs to see whether an independent verifier would have fired.
