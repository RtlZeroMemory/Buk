# W2 architecture: the borrow fact flow, its modules and its fail-open points (2026-10-25)

Workstream W2 of the borrow audit (charter: audit prompt §3 B1 and B3; hypotheses H5, H8, H9). Default tree is
origin/main `3cf422e1c`; `[int]` = integration `c02c84907`, `[c1]` = C1 `11692067a`, `[c12]` = C12 `53972e580`,
`[c6]` = the C6 member head. Companion files: `w2-fail-open.csv` (the fail-open inventory, one row per site),
`probes/W2/allowlist_census.py` with `probes/W2/allowlist-{main,int,c1}.csv` (the parsed FactProducerGate
allowlist per tree), `probes/W2/README.md` and `probes/W2/run-all.log` (the probe batch). "read" marks a claim
from reading code or records, "run" a claim from a probe I executed.

**Phase names.** The charter and rulings CO-R172/CO-R175 say "P4 inference, P5 access". The design and the code
number the phases differently: P3 relation contracts (P3b forwarded associated relations, P3c application
contracts), P4 passing finalization, which **does not exist** ("Passing is therefore final at lowering and P4 does
not exist", `compiler/borrow-solver.md:700-713`, coordinator decision 1), P5 access contracts, P6 verification,
P7 materialization, P8 projection (`compiler/borrow-solver.md:917-924`; `src/Buk.Mir/MirSummaryScheduler.fs:1-24`).
This file uses the design's numbers: the charter's "P4" is P3 here.

## Summary

1. **The flow has one producer per boundary fact on paper and two models per question in practice.** Boundary
   relations are produced once, by `MirSummaryScheduler` (P3, BA6) through `MirRelationInference.inferFrom`, a
   single 2,398-line function (`MirRelationInference.fs:1097-3494`, read). But the same question, "which storage
   does this value view", is answered a second time inside the loan check by `BorrowIssue.valueViews`
   (`BorrowIssue.fs:375-529`), and the two cannot share code because `MirRelationInference` compiles at slot 27 and
   `BorrowIssue` at 28 (`src/Buk.Mir/Buk.Mir.fsproj`; C1 design `c1-viewed-storage-unify.md:18-30` [c1]). Every one
   of #16-#22 is a cell where the slot-27 model was narrower than the slot-28 one (CO-R164, CO-R171, CO-R174).
2. **The design's stratification is the structural cause of #19.** `compiler/borrow-solver.md:956-958` makes "relation
   inference reads no access summary" the well-foundedness argument for P3 before P5. On main that is literally
   true (`grep AccessSummary MirRelationInference.fs` = 0 hits, read), so P3 had no way to ask "does this call write
   through its token argument"; `partialRetentionFlowsAt` (`MirRelationInference.fs:457-582`) models field stores,
   mutators, contract retentions and Change captures, and no call write at all (omission, not a catch-all). C1 adds
   the read (`tokenWriteFlows`, `MirRelationInference.fs:570-598` [c1]) but local callees have no access summary yet
   in P3, so `BorrowModel.callWrites` reads `None` as "writes" (`BorrowModel.fs:209-216` [c1]; CO-R172, fail closed,
   open REPAIR `repair/local-callee-access-in-relation-phase`). **H5 confirmed** for the P3/P5 order.
3. **Fail-open inventory (read).** The FactProducerGate allowlist holds 533 catch-all entries on main, **314 open**
   by the authors' own classification (`absent`, `leaves`, `accepts`, `successors`) and 219 closed, plus 126
   oversized-function entries; the integration tree has the identical 533/314/219 (two renames only), C1 534/313/221.
   The core borrow producers (Borrow*, MirBorrow, MirRelationInference) hold 64 open arms; the largest open counts
   are `MirTransforms` 33, `MirCleanupVerification` 23, `MirCallContracts` 22, `MirFacts` 21, `MirFlowVerification` 20.
   The gate is syntactic (`| _ ->` arms over guarded unions, `tests/Buk.Tests/FactProducerGateTests.fs:296-313`): it
   cannot see a fail-open **by omission** (a flow nobody modelled, #19) nor a **default in a predicate**
   (`undescribedIndependent`, `MirRelationInference.fs:1314`, used at `:2964` to return `Some []` = independent). The
   314 is a lower bound.
4. **Verify-once hides nothing because there is nothing to disagree with.** Production verifies MIR once at
   SemanticGeneric (VC1). The P6 re-derivation "Verified contract equals its body's re-inference" (MIR062) runs only
   under Paranoid and Shadow (`MirAdmission.fs:174-178`, "A check Production skips"; `MirSummaryScheduler.fs:2851-2854`)
   **and** re-derives with the same `inferContract` -> `MirRelationInference` (`MirSummaryScheduler.fs:2825-2836`), as
   does the Production-side result-contract check in `BorrowExports` (`BorrowExports.fs:336-339`). A scanner gap is
   therefore self-consistent in every mode: shadow-assert accepted p01 (rev-c1-4-r1.md:49, read). The only
   independent reconstructions are `MirCallContracts` (FN6; cleanup/exit/effect, not borrows), `MirTakeRetention`
   [int] (MIR057 binder-vs-MIR, whose first disagreement is the CO-R173 internal error) and `MirResultOrigins` [c12]
   (MIR090, Shadow-only until CO-R144, 9 Std shadow alarms untriaged). **H9 partial**: the modes do not hide
   disagreements; the mode architecture gives assurance that no second model backs.
5. **Size is where the gaps hide (H8 confirmed).** `inferFrom` 2,398 lines (allowlisted oversized at 4 nested paths);
   `elementRootOf` 66 lines with two `absent` arms allowlisted as open (`FactProducerGateAllowlist.fs:223`) was the
   #16-#22 hole; `MirRelationInference` keeps its own place walks (`rootLocal :81`, `elementRootOf :134`,
   `callValues :369`, `mayChangeLocal :646`, `retentionInputsAt :734`) and `MirFlowVerification` its own `place`
   (`:402`, 0 `BorrowPlaces` uses), the item the module map still lists as deferred (`compiler/borrow-solver.md:196-198`).
   One sprint grew `BorrowIssue` 3645 -> 4295, `BorrowRecovery` 4012 -> 4565, `MirRelationInference` 3655 -> 4075 [int].
6. **Two gate ratchets are owed on the integration tree (read):** `MirBorrow.collectBoundaryLoans` is 154 lines [int]
   (`MirBorrow.fs:369-522`) against the 150 ceiling (137 on main), and `BorrowIssue.inferredCallContract` [int]
   (`BorrowIssue.fs:3225-3244`) adds a `| _ -> None` arm with no allowlist entry; the int allowlist equals main's.
7. **Probes (run, §B3.4 and `probes/W2/README.md`):** nine reviewer cells rerun on the main compiler natively and
   under the poison-quarantine oracle, and on C1. All seven unsafe cells (#17, #18, #19, #20, #21, #22 and the
   `change`-parameter split) build with exit 0 on main and run to a stale value (b00 returns 42 natively and the
   0xDDDDDDDE = poison 0xDDDDDDDD + 1 under the oracle); C1 rejects all seven (SEM351 x6, SEM329) and keeps both valid twins
   at 42. The main compiler is origin/main `3cf422e1c`: these are landed, not branch, defects.

## B1. Architecture map

### B1(a). Modules that produce or consume a borrow fact

Slots are main's `src/Buk.Mir/Buk.Mir.fsproj` compile order; lines are main / [int]. "Produces" and "consumes"
name the fact artefacts (BorrowModel records, `MirFunction.Relations`, `AccessSummary`, loans, accesses). Entry
points are the non-private top-level bindings (read from the files; the list is abridged where long).

**New files and moved or renamed functions across the branches (read).** New files: `MirOperandOrigins.fs` [int, C9, slot 13], `MirTakeRetention.fs` [int/c6, slot 39] with `Binding/TakeRetention.fs` [int/c6, Semantics], `MirTemplateResultFlow.fs` [int, C3, slot 48], `MirResultOrigins.fs` [c12, after `MirTypeKeys`], and the proposed `BorrowViewedStorage.fs` [c1 design only; no fsproj change on `11692067a`]. Renames the allowlist diff shows: `BorrowRecovery.recoverValue/evaluated` -> `recoverExclusiveSubslice/evaluated` [int, c1]; `FunctionSummaries.analyze/analyzeTakeDisposition/*` -> `.../perBlock/*` [int]; `BorrowCalls.inferenceCall/isForeign` -> `inferenceCall/target` [c1]; `MirRelationInference.elementRootOf/elementRoots` -> `elementRootOf/edges` + `elementWriteSources` [c1]. New shared predicates: `BorrowForms.constructedParts` and `BorrowModel.callWrites` [c1]; `InferenceCallFacts` (the reading with `Access`) replaces the five-tuple of `inferenceCall` [c1].

| Module | Slot | Lines main / int | Produces | Consumes | Questions it answers | Public entry points |
| --- | --- | --- | --- | --- | --- | --- |
| `Buk.Base/BoundaryRelations.fs` | (Base) | 2067 | the fact vocabulary: `RelationDescriptor` atoms (SharedBorrow, ExclusiveBorrow, BackedBy, Owned, PriorBackedBy, InvalidatedBy, RetainedUntil, GenerationBound), `AccessSummary`, contract states Unavailable/Verified/Explicit (`:140-143`), `BodylessReading` (EL1, `:1730-1760`) | - | what a fact is; how an unstated boundary reads (EL1 caller default) | `RelationDescriptor.*`, `AccessSummary.*`, `BodylessReading.*` |
| `Relations` | 3 | 1285 | solve witnesses | loans, claims, reservations, crossings over MIR points | is any loan live at a conflicting access? (the engine) | `solve` family |
| `MirModel` | 5 | 2404 / 2715 | `MirOperation.valueClassification` (W7's seed), total child traversals | - | what kind of value/operation is this | `MirValue.children`, selectors |
| `MirParameterPassing` | 8 | 204 | passing modes per boundary; FFI relations = `independent` (`:173-178`) | import rows, signatures | by value or by address; what a foreign import lends (nothing) | `ofSignature`, `ofImported`, `undetermined`, `ofCallable`, `borrowCapable` |
| `MirFacts` | 9 | 3623 / 3693 | type/call/value observations, slot call relations (`slotCallRelationsFor :1718`), mutator retention | types, imports | what does this slot/callable state; is this a mutator | many (observation API) |
| `BorrowForms` | 10 | 306 / 349 | total classifiers of value forms (call, passing, parts) | MIR values | which call/passing form is this value (shared by every producer) | `call`, `passing`, `terminatorCall`, `invokeFailure`, `parts`, `passingMode`, `movedLocal` (+`constructedParts` [c1]) |
| `BorrowPlaces` | 17 | 547 / 586 | places, projections, carrier paths | MIR values | which place does this value name | `place`, `carries`, `elementProjection`, `selectedCarrier`, `affine*` |
| `MirStoreRecovery` | 18 | 184 | reaching definitions of places | blocks | which stores reach this read | `reaching`, `reachingThroughMoves`, `reachingFrom`, `originReaches`, `survivesExits` (readers: BorrowRecovery, BorrowForwarding, MirRelationInference) |
| `MirRelationCatalog` | 19 | 162 / 184 | type-only facts: carries relations, allocation-backed, lends shared | type catalog | can this type carry a borrow/backing | `carriesRelations`, `inPlaceSources`, `lendsShared`, `catalogWithWork` |
| `BorrowModel` | 22 | 690 / 735 | the typed records (`BoundaryLoanProgram`, contexts), `functionLookup`, `callWrites` [c1] | - | the stage interfaces; [c1] does this call write through argument i | `boundaryLoanProgram`, `build`, `functionLookup`, `callReadings`, `callableHolders` |
| `BorrowTokenReach` | 23 | 508 | first shared write through a downgraded token (SEM202, OD2b) | body, places | is this token's authority exclusive or a shared downgrade | `body`, `firstSharedWrite` |
| `BorrowCalls` | 24 | 1350 / 1548 | call readings: boundary, relations, result sources/targets, compiler-known loans, `inferenceCall` (`:1146`; the one reading P3 and P6 share) | imports, slots, callable contracts | what does this call borrow, back, transfer, retain; is it foreign | 30+ (`resolvedCall`, `inferenceCall`, `compilerKnownLoan`, `result*`, `retainingCalls`, ...) |
| `BorrowAffine` | 25 | 613 / 617 | affine index facts, changed roots | stores, calls | are two indices/ranges disjoint; what did this call change | `collectAffineFacts`, `changedRoots*`, `freshenAffineIndices` |
| `BorrowRecovery` | 26 | 4012 / 4565 | loan-origin recovery, store graphs, stable owners, allocation backing (`recoverAllocationBacking`) | MirStoreRecovery, BorrowCalls, BorrowPlaces | where did this value's borrow originate; what backs it; which stores reach | `recoverBorrowValues`, `recoverBoundaryValues`, `storesReaching*`, `stableOwner*`, `canCarryView/Loan`, `createFacts` |
| `MirRelationInference` | 27 | 3655 / 4075 | **boundary relation contracts** (result, retention, FR1 failure facts) for P3 and the P6 re-inference | BorrowCalls.inferenceCall, BorrowRecovery, MirStoreRecovery, MirRelationCatalog, BodylessReading ceiling; [c1] `callWrites` | what does this body's result/failure borrow or back; which storage does an element write root at (`elementRootOf`) | `infer`, `inferWithWork`, `inferWithCatalogAndOwnerBacking`, `inferFailure*`, `inferRetentions`, `everyReturnReaches`, `replaceExchangeToken` |
| `BorrowIssue` | 28 | 3645 / 4295 | **loans** per source form (held write tokens, views, call results, captures, retentions); `valueViews` (`:375-529`) | LoanIssueContext (recovery, calls, places) | which loans does this stored/retained value create; which storage does this value view; is this capture's authority ok | `collectLoans`, `viewedPlace`, `viewedAliases`, `callRetentions`, `captureDependencies`, `holdsWriteToken`, `carriesImportedLoan`, `elementStoreOwners` |
| `BorrowArguments` | 29 | 799 / 757 | argument-authority facts (MIR066) and SEM125 | BorrowIssue loans, BorrowCalls | may these arguments be passed together | `checker`, `viewWriteChecker`, `lentAuthority` |
| `BorrowForwarding` | 30 | 2779 / 3004 | forwarded loans along reaching stores and environments; unretained-store rejections | loans, store graphs | where does a borrowed value flow | `forwardLoans` |
| `BorrowExports` | 31 | 1507 / 1684 | **boundary export verification**: MIR062 result contract (re-inference via `MirRelationInference :336-339`), `statedCovers`, events, `callerDefaultCovers :493` | ExportContext, contract states | does what the function tells callers follow from its body | `verifyBoundaryExports`, `statedCovers`, `inferredEvents` |
| `BorrowAccesses` | 32 | 2653 / 2880 | accesses, kills, reservations, demands for the solve; (P5 access summaries read `inferAccess` in the scheduler) | AccessPass (loans, places) | what does each point read/write/kill | `generateAccesses`, `addReadAccesses`, `fixedArrayReadAccess` |
| `BorrowSolve` | 33 | 624 | the `Relations` input and solve; shared claims | accesses, demands | which loan conflicts where | `solveAccesses`, `solveBoundaryLoans`, `collectSharedClaims`, `relationInput` |
| `BorrowDiagnostics` | 34 | 529 / 639 | explanations, source origins, located rejections (the borrow modules name SEM351 x12, SEM358 x9, SEM202 x5, SEM125 x4, SEM359, SEM356, SEM329, SEM201 x3 each; MIR061/MIR062/MIR064/MIR066/MIR067 as invariants) | facts (never produces) | why was this rejected, where | `rejection`, `locate`, `sourceOrigins`, `borrowConflictOrigins` |
| `MirBorrow` | 35 | 735 / 764 | the facade: `collectBoundaryLoans` (137 / **154** lines), `verifyBoundaryLoans` (called from `MirFlowVerification.fs:1034` in every policy; runs `verifyBoundaryExports` at `:530`), `boundaryConflicts` | all Borrow* | the stage order; which suspension demands a template is checked for | `collectBoundaryLoans`, `verifyBoundaryLoans*`, `boundaryConflicts`, `boundaryFunctions` |
| `MirContracts` | 36 | 3982 / 4028 | metadata authentication; BKI202 (import conformance refinement, `:1216-1282`); MIR057 fallible Take disposition (`:3846`); [c6/int] calls `MirTakeRetention.report` | imports, HIR claims | is this program's metadata consistent; does an imported member refine its slot | `verify*` |
| `MirTakeRetention` [int] | 39 [int] | - / 449 | MIR057 Take-retention coverage (re-derives B2 may-flow from MIR) | binder `TakeRetention` summaries [c6] | does the binder's published retention cover what the body does (the one binder-vs-MIR agreement check) | `report` |
| `MirCallContracts` | 37 | 1727 / 2141 | FN6 re-solve: cleanup-safety, exit, effect, panic, fallible-Take dispositions | MIR bodies | may this call panic/trap; is cleanup safe (independent of binder/HIR) | `analyze`, `panicSummary`, `callableTargetSafe` |
| `MirFlowVerification` | 40 | 3875 / 3883 | flow state, MIR057 field store checks, own `place` walk (`:402`) | type/call facts | is this body well formed under flow (ownership state) | `verifyWellFormed` |
| `MirVerification` | 41 | 1630 | sequencing of contract, cleanup, function checks | all verifiers | the diagnostic order | `verify*` |
| `MirSummaryScheduler` | 44 | 3320 / 3525 | **P3/P3b/P3c/P5 contracts and states**; P6 state coverage (every policy), re-derivation (Paranoid/Shadow), BKI253 capsule check (`capsuleFactArms :3013` [int]) | MirRelationInference, inferAccess, BodylessReading, `MirTemplateResultFlow` [int] | what is each function's Verified/Explicit/Unavailable contract | `produceWithFamilies`, `produceWithWork`, `verifyContractStatesWithWork`, `verifyRederivationWithWork`, `capsuleContractProblem`, `refinementViolations`, `applicationRelations` |
| `MirTemplateResultFlow` [int] | 48 [int] | - / 490 | per-part parameter flow of a template's product result (TEMPLATE-PART1, C3) | template body | which parameters can each result part come from | read by MirSummaryScheduler [int] |
| `MirResultOrigins` [c12] | 22 [c12] (after MirTypeKeys) | - / 1409 [c12] | MIR090 result/failure/retention origins, independent of inference | published descriptors, bodies | does the published contract cover every origin the body can return | `verifyWithWork`, `problems` |
| `MirAdmission` | 46/47 | 961 | the verification policy routing (`skippedCheck :190-205`), contract tables for projection (`verifiedContracts`, `checkedContracts`) | everything above | which checks run in Production/Paranoid/Shadow | `lowerWithWork`, `verifiedContracts`, `checkedContracts`, `instantiateWithWork` |
| `MirAuthority` | 16 | 1425 / 1435 | `captureEventEffectAuthority` (`:101`): seals relations, access summaries, `ContractStates`, parameter roles, FFI authority | ProducedContracts | what the admitted body is allowed to claim | `captureEventEffectAuthority` |
| HIR `Binding/DeclarationContracts`, `DeclarationCompletion`, `SemanticModel` | (Semantics) | - | **Explicit** stated relations and access ceilings; EL1 `BodylessReading` completion of bodyless slots and imports; `BorrowClassifier.Lends` (`SemanticModel.fs:1658`) | source, `.bki` | what the source states; how a bodyless boundary reads | binder API |
| HIR `Binding/FunctionSummaries` | - | 2089 / 2651 | cleanup, exit, effect, dependency summaries (no access summaries: `prepareAccess` deleted, 0 hits) | bound bodies | may this body panic/fail; what does it depend on | summaries API |
| HIR `OwnershipObligations` | - | - | cleanup/copy obligations, Take-failure disposition dependencies | bound bodies | who cleans up; where is a taken owner on a failure edge | analysis API |
| HIR `Binding/TakeRetention` [c6/int] | - | - / 466 | **B2 Take retention summaries** (hand-back and retaining positions) | bound bodies | may a Take parameter come back in the result or into a storage position | producer API (verified by `MirTakeRetention`) |
| HIR `Hir/HirCallContracts` | - | 3612 / 4103 | call/application contract checks; `PublishedClaims` mode checks binder claims (`HirCallSummaries.fs:33`) | verified HIR | are the stated contracts well formed and consistent | `HirCallContracts.*` |
| HIR `Hir/HirTokenReach`, `Hir/HirOwnershipVerification` | - | 505 / 512; 2453 / 2458 | HIR086 on imported capsule HIR; owner transfer/cleanup capture checks | imported capsule HIR; HIR | downgrade authority of a capsule body; ownership flow | `HirTokenReach.*` |
| `Projection/*` (`Projection.fs:71-88`, `ProjectionEncoding.fs:2304-2330`, `ProjectionRehydration.fs`) | (Semantics) | 21748 total | the `.bki` encoding of the admitted contract table (BKI221 coverage) and its rehydration into imported HIR | `MirAdmission.verifiedContracts` | what the package publishes; what an import states | `projectModuleWithClosureAndSymbols` |

### B1(b). Data flow from source to `.bki` and back

Each arrow names the artefact passed and the phase that trusts it.

```
source .buk
  | P0 binder (Buk.Semantics/Binding): stated relations and access ceilings (Explicit), EL1 BodylessReading
  |    completion of bodyless slots and imports, callable contracts, FunctionSummaries (cleanup/exit/effect),
  |    OwnershipObligations (Take-failure dispositions), [c6/int] TakeRetention (B2 summaries)
  v artefact: bound module; every header carries an Explicit or Unavailable contract (never inferred)
P1 HIR (Hir/*): HirAuthority header agreement; HirCallContracts; HirOwnershipVerification;
  |    HirTokenReach only on imported capsule HIR (HIR086)            trusts: Explicit + Unavailable only
  v artefact: verified HIR, with ImportedFunctions carrying .bki Relations, AccessSummary, Ffi
P2 MirLowering.lower: passing is FINAL here (MirParameterPassing.ofSignature | ofImported (Ffi -> independent)
  |    | undetermined for local/unstated/application callees; "P4 does not exist")
  v artefact: UncheckedMir, MirImportedFunction rows (MirLowering.fs:6788-6800)
MirAdmission.lowerWithWork -> MirSummaryScheduler.produceWithFamilies      (Pipeline.lower; one producer, BA6)
  |  P3  relation contracts per SCC, callees first, fixed point from "no facts":
  |        MirRelationInference.inferFrom <- BorrowCalls.inferenceCall (callee signature+relations+isForeign;
  |        [c1] + Access, None for local callees), BorrowRecovery/MirStoreRecovery (reaching stores),
  |        MirRelationCatalog (type facts), BodylessReading ceiling on budget exhaustion
  |  P3b forwarded associated relations of conformance slots; P3c application contracts of templates
  |        ([int] MirTemplateResultFlow narrows per product part)
  |  P5  access summaries: inferAccess, the binder's MODE rule moved to MIR, no callee summary, NO fixed point
  |        (MirSummaryScheduler.fs:1318-1323); stated ceilings stay Explicit
  v artefact: ProducedContracts (Body with MirFunction.Relations/AccessSummary + ContractStates)
MirAuthority.captureEventEffectAuthority: seals relations, access, ContractStates, roles, FFI (MirAuthority.fs:101)
  v artefact: EventEffectAuthority (what P6 may trust the body to claim)
P6 verification at SemanticGeneric (Production: once; VC1)
  |  MirVerification -> MirContracts (metadata; BKI202 import refinement; MIR057; [int] MirTakeRetention.report),
  |    MirCallContracts.analyze (FN6 independent cleanup/exit/effect), MirValueVerification,
  |    MirFlowVerification (own place walk), MirCleanupVerification, Provenance
  |  MirBorrow.verifyBoundaryLoans: BorrowModel.boundaryLoanProgram -> BorrowRecovery (origins, stores)
  |    -> BorrowIssue.collectLoans (loans; valueViews) -> BorrowArguments (MIR066/SEM125)
  |    -> BorrowForwarding.forwardLoans -> BorrowExports.verifyBoundaryExports (MIR062 via the SAME
  |       MirRelationInference; statedCovers; callerDefaultCovers) -> BorrowAccesses.generateAccesses
  |    -> BorrowSolve.solveAccesses (Relations) -> BorrowDiagnostics (SEM329/SEM351/SEM202/...)
  |  MirSummaryScheduler.verifyContractStatesWithWork (every policy: coverage, no Unavailable access,
  |    capsule access cover) | verifyRederivationWithWork (PARANOID/SHADOW ONLY: Verified == re-inferred,
  |    same inference) | capsuleContractProblem (BKI253, every policy)
  |  [c12] MirResultOrigins.verifyWithWork (MIR090; a check Production skips until CO-R144)
  v artefact: MirBody<SemanticGenericState> + borrow/flow certificates (reused by the next candidate)
P7 MirTransforms instantiate / specialize / primitive / ready chain: TRUSTED in Production (trusted-base §2);
  |  Paranoid re-verifies; Shadow records a rejection only a skipped check produces
  v artefact: CodegenReady MIR -> AbiPlan reads MirFunction.Relations -> LLVM
P8 projection: MirAdmission.verifiedContracts (PackageCompilation.fs:62) -> Projection.projectModuleWithClosure
  |  AndSymbols (contract table replaces HIR body relations; BKI221: exactly the body-bearing functions,
  |  Explicit entries equal the declared facts; Projection.fs:71-88) -> ProjectionEncoding -> .bki
  v artefact: .bki (RelationDescriptor atoms, AccessSummary, capsule bodies, states folded: Verified == Explicit)
import (consumer package): ProjectionRehydration -> HIR ImportedFunctions -> P2 MirImportedFunction rows
  |  -> BKI202 (MirContracts: imported conformance members refine their slots, CONFREF1) and BKI253
  |     (MirSummaryScheduler.capsuleContractProblem: a shipped capsule body's re-derived result facts are
  |     covered by its published contract) -> every later phase trusts the import as Explicit
  v caller reading at a call site: stated -> exact facts; unstated slot -> caller default (EL1 BodylessReading;
     CONFREF1-U [c2]: unstated refines by its caller-default reading, stated-empty `.Independent` stays exact,
     CO-R139/CO-R143); foreign import -> independent and access = parameter modes; callable/erased ->
     MirParameterPassing.undetermined (lends every borrow-capable Look argument)
```

### B1(c). The scheduler phases: what exists at each, what does not

| Phase (design) | What exists | What does not exist yet | Consequence |
| --- | --- | --- | --- |
| P0/P1 binder, HIR | Explicit and Unavailable contracts; binder-side summaries (cleanup, exit, effect, Take dispositions, [c6] B2 retention) | any inferred borrow fact (`HirRelations.inferRelations` deleted; `prepareAccess` deleted) | HIR checks that need an inferred fact were moved to P6 (SEM356/358/359) |
| P2 lowering | final passing per callee kind; `MirImportedFunction` rows | local callees' contracts (unstated) | `undetermined` passing lends every borrow-capable Look argument; sound by the argument window (`borrow-solver.md:700-713`) |
| P3 relations | SCC fixed point over `MirRelationInference`; Provisional iterates private to the scheduler | **access summaries of local callees** (P5 runs after); [c1] reads `Access = None` -> `callWrites` true | CO-R172 precision loss (`repair/local-callee-access-in-relation-phase`); on main the question was never asked (#19) |
| P3b/P3c | forwarded slot relations; application contracts; [int] per-part template flow | - | a member whose slot relation arrived after it was final does not adopt it (`MirSummaryScheduler.fs:2822-2824`) |
| P4 | - | the phase itself (coordinator decision 1) | passing cannot change after P3; `AbiPlan` reads the final contract |
| P5 access | mode-based `inferAccess` per body, Explicit ceilings kept | the design's **fixed point over callee summaries** ("transitive narrowing through callee summaries is not part of it", `MirSummaryScheduler.fs:1318-1323`) | access summaries are the parameter modes plus token-copy paths: conservative, so a Change pass is a write even when the callee never writes; this is also why C1 cannot read a precise local-callee access in P3 |
| P6 verification | the borrow solve; MIR062 result re-inference in BorrowExports (Production); state coverage; BKI253 | **Production-side re-derivation of Verified contracts** (Paranoid/Shadow only, VC1-R); an independent result-origin model (MIR090 only on [c12], Shadow-only) | a producer gap reproduces in its own re-check; Shadow detects only "a skipped check rejects" |
| P7 transforms | Instantiated/Specialized/Primitive/Ready verifiers under Paranoid; resolved-Suspending functions verified at Specialized in every policy | Production checks (trusted) | the qualify record's open "VC1 trust boundary" row (`roadmap/assessments/borrow-qualify-001/README.md:52`) |
| P8 projection/import | BKI221 coverage; BKI202 slot refinement; BKI253 capsule cover; HIR086 capsule token reach | a tag between Verified and Explicit in `.bki` (by design) | an imported Verified contract is trusted exactly like a stated one; `.bki` is "always fully verified" only in the sense that the consumer re-runs P6 on capsule bodies it instantiates |

## B3. Fail-open points

Kinds: **catch-all** (a `| _ ->` arm over an IR form), **no-fact-as-independent** (absence of a fact read as the
permissive answer), **omission** (a flow the producer never modelled, so no arm exists), **phase-order
approximation**, **mode gap** (a check only some verification policy runs), **trust boundary** (by design). "Open"
means the permissive answer is produced; "closed" means the site rejects or is conservative.

### B3.1. The allowlist census (read; `probes/W2/allowlist_census.py`, counting rule: an entry whose reason list contains any of `absent`, `leaves`, `accepts`, `successors` is open; `all [closed; open]` counts open)

| Tree | Catch-all entries | Open | Closed | Oversized entries |
| --- | --- | --- | --- | --- |
| main `3cf422e1c` | 533 | 314 | 219 | 126 oversized function paths across 103 list rows (multi-name rows) |
| [int] `c02c84907` | 533 | 314 | 219 | same (two path renames: `recoverExclusiveSubslice/evaluated`, `analyzeTakeDisposition/perBlock/*`) |
| [c1] `11692067a` | 534 | 313 | 221 | same (`elementRootOf/elementRoots` 2 absent -> `elementRootOf/edges` selects; `elementWriteSources` fallsBack x2, "CO-R174 ... fail closed") |

Per file on main (open / closed entries): MirTransforms 33/4, MirCleanupVerification 23/20, MirCallContracts 22/2,
MirFacts 21/5, MirFlowVerification 20/19, HirOwnershipVerification 19/11, MirContracts 18/6, BoundFlow 13/13,
BorrowForwarding 12/3, MirValueVerification 11/12, FunctionSummaries 10/0, BorrowAccesses 9/8, MirDeferPlan 9/5,
BodyBinding 9/14, MirAuthority 9/0, BorrowIssue 8/5, MirRelationInference 8/26, MirSummaryScheduler 8/7,
BorrowAffine 6/2, Provenance 6/5, MirMaterialization 6/2, MirReclaimPlan 5/7, BorrowArguments 4/5, BorrowCalls 4/4,
BorrowExports 4/4, BorrowRecovery 3/21, BorrowTokenReach 3/3, MirModel 3/0, HirBorrowedFacts 3/0, BorrowSolve 2/0,
ClosureBinding 2/1, MirBorrow 1/4, BorrowPlaces 0/2. Core borrow producers (Borrow*, MirBorrow,
MirRelationInference): 64 open / 93 closed. Full rows: `probes/W2/allowlist-main.csv`.

Two observations on the census itself:
- The sprint did not shrink it. 30 merges left the integration allowlist at exactly main's counts; the ratchet
  "only shrinks" (`FactProducerGateAllowlist.fs:12-14`) but nothing forces it to shrink, so 314 authors'-own
  "open" defaults are a standing backlog ("a backlog item of the fix round", `:12`), not a gate.
- The gate is syntactic. `FactProducerGateTests` scans source text for `| _ ->` shapes over guarded unions
  (`FactProducerGateTests.fs:89-313`, the `arms`/`shape`/`catchAlls` scanners). Three fail-open classes are
  invisible to it: an **omitted flow** (no arm at all: main's `partialRetentionFlowsAt` has no call-write flow,
  `MirRelationInference.fs:457-582`, #19), a **predicate default** (`undescribedIndependent`,
  `MirRelationInference.fs:1314`), and a **Map/set lookup default** (`Map.ofList` "last store wins" that rev-c1-5
  F1 found, #20). The 314 is a lower bound of the fail-open surface.

### B3.2. Fail-open and approximation sites outside the allowlist (the CSV holds these rows with `source=hand`)

| Site | Kind | What falls through | Open/closed | Allowlist? | Defects it explains |
| --- | --- | --- | --- | --- | --- |
| `MirRelationInference.fs:457-582` `partialRetentionFlowsAt` (main) | omission | a call that writes through a token argument publishes no retention flow (only field stores, mutators, contract retentions, Change captures, `payloadWrites`) | open on main; [c1] `tokenWriteFlows :570-598` + `BorrowModel.callWrites` (`None -> true`, closed) | no (no arm exists) | #19 (CO-R171) |
| `BorrowCalls.inferenceCall :1146-1180` (main) | phase-order | the reading carries signature, relations, arguments, `isForeign` and **no access**; [c1] adds `Access`, `None` for every local callee because P5 has not run | [c1] closed (conservative); main n/a (question not asked) | - | CO-R172; open REPAIR `repair/local-callee-access-in-relation-phase` [c1 matrix] |
| `MirSummaryScheduler.fs:1318-1323` P5 `inferAccess` | phase-order | the design's SCC fixed point over callee access summaries is not implemented; access = parameter modes at passes + token-copy paths | closed (over-approximates writes) | - | the structural reason P3 cannot see a precise local-callee access |
| `MirRelationInference.fs:1314` `undescribedIndependent`, used `:2964` | no-fact-as-independent | a call whose contract states no result fact, whose result type carries no relation and is not StringView, reads `Some []` (independent), "G10B's assumption" | **open by design** | no (predicate) | the BP-R193/G10B template family; the `callerDefaultCovers` compensations in `BorrowExports :595,:656` exist because of it |
| `MirRelationInference.fs:2964` `isForeign -> Some []` | trust boundary | an FFI result borrows nothing | open (trusted) | no | none (unsafe-ffi contract) |
| `MirParameterPassing.fs:173-178` `ofImported` | trust boundary | `Ffi = Some _ -> RelationDescriptor.independent` | open (trusted) | no | none |
| `MirRelationInference.fs:134-199` `elementRootOf` (main), allowlist `elementRootOf/elementRoots` 2 `absent` | catch-all | a mutable view/token producer the scanner does not name roots nowhere, so an element write through it is unrecorded | open on main; [c1] `elementRootOf/edges` selects + `elementWriteSources` fail closed (CO-R174) | yes, `FactProducerGateAllowlist.fs:223` (main) | #16, #17, #18, #20, #21, #22 (CO-R135, CO-R164, CO-R174) |
| `BorrowRecovery` element origins through a literal-defined fixed array (main) | no-fact-as-independent | empty origins for a borrow-capable element read were accepted | open on main; [c1] UNRESOLVED (reject) unless the selection is followed (CO-R128) | partly (`BorrowRecovery` 3 open) | #10 (CO-R128) |
| `BorrowExports.fs:630-660` `verifyResultContract` skip arms | no-fact-as-independent | an Explicit contract with `declared.IsEmpty` whose result type cannot carry a borrow and is not callable is not compared; a non-Explicit, non-template contract whose body the caller default covers is not compared (TV-11) | open by the C2 census' own classification | no | `residual/export-check-skips-non-explicit-backing` (BP-R236h fact 3, open NEW, `BORROW-CLOSEOUT-002.md:256`) |
| `MirRelationInference` stated `backed_by(out, self)` on a Look source | no-fact-as-independent | an interface slot's stated backing on a Look source reads as an access borrow | open NEW row | no | `residual/stated-retention-look-source-read-as-access` (BP-R236h fact 2, `BORROW-CLOSEOUT-002.md:257`) |
| `MirSummaryScheduler.fs:2825-2836` re-derivation; `MirAdmission.fs:174-178` | mode gap | "Verified relation contract differs from its body" (MIR062) and the access twin (`:2805`) run only when `rederive` = Paranoid/Shadow; Production trusts the Verified table | open in Production (VC1-R) | - | none directly; it is why no mode could disagree on #16-#22 (same inference both sides) |
| [c12] `MirAdmission.fs:184-190` `verifyResultOrigins` | mode gap | MIR090 "A check Production skips until CO-R144's Production conditions are met" | open in Production, closed in Shadow/Paranoid [c12] | - | the C12 record: unseeded fire on #15; 9 Std shadow alarms untriaged (`members/c12.md`) |
| `compiler/borrow-solver.md:897-899` three no-Shadow entry points (`verifiedContracts`, `checkedContracts`, `suspensionConflictsWithWork`) | mode gap | interface-only projection and `explain` routes re-derive under Paranoid only | open under Shadow (documented) | - | none known |
| `BorrowCalls.fs:1155-1175` `inferenceCall/isForeign` catch-all (allowlist `:116`, `absent`) | catch-all | an unlisted call form is read as not foreign, which "keeps their declared relations, the conservative reading" | closed in effect (the allowlist's `absent` label over-reports it) | yes | none |
| CONFREF1 unstated slot vs stated-empty (`MirFacts.slotCallRelationsFor :1718`; BKI202; P6) | no-fact-as-default | an unstated slot reads by its caller default; a stated `.Independent` is exact; two exact behaviors kept side by side on [int] (CO-R145, "unified by C2-5") | closed (caller default is conservative), but two readers | - | CO-R139/CO-R143; the C2 R2-F1 false rejections |
| `MirBorrow.collectBoundaryLoans` [int] `MirBorrow.fs:369-522` = 154 lines | ratchet owed | over the 150-line ceiling the gate enforces for Borrow*/MirBorrow | - | not yet | handoff §6 "2 FactProducerGate ratchets" |
| `BorrowIssue.inferredCallContract` [int] `BorrowIssue.fs:3225-3244` | ratchet owed | new `| _ -> None` arm (an unlisted call form has no inferred contract) with no allowlist entry; the int allowlist equals main's | open (absent) | not yet | handoff §6 |

### B3.3. Phase-order approximations, summarized (CO-R172 and its siblings)

1. P3 before P5 with no access in P3 (main): the relation phase cannot ask whether a callee writes; it asked
   nothing (#19). [c1] asks and reads `None` for local callees (fail closed, imprecise). A callee-first SCC order
   that produces access summaries before the caller's relations would need access summaries that do not read
   relations, which is true today (P5 reads modes only), so the REPAIR is feasible without a cycle; it becomes a
   cycle only if P5 later reads relations (the design's "access projection needs final relations for loan
   recovery", `borrow-solver.md:957-958`).
2. P5 without a fixed point: the design's transitive narrowing is absent, so every Change pass is a write and the
   access summary of a function that forwards a `change` parameter untouched still says Change. Sound; it feeds
   the `callWrites` over-approximation.
3. P6 re-derivation outside Production (VC1-R) and MIR090 outside Production [c12]: the only checks that could
   catch an inference gap at S3 run under `shadow-assert`, and the one in Production shares the inference.
4. P3b adoption: a member finalized before its slot relation arrived does not adopt it; the re-derivation accepts
   either derivation (`MirSummaryScheduler.fs:2822-2836`, the `[ slots (); Map.empty ]` double check), a
   deliberate tolerance of order.

### B3.4. Probes (run)

Nine reviewer cells (rev-c1-4 `p01`, `p02b`, `p20`, `v05`; rev-c1-5 `b00`, `a01`, `a07`, `a11`, `v00`) copied
unchanged into `probes/W2/` and run through `probes/probe.ps1` on the main compiler
(`F:/Buk-worktrees/borrow-finish-plan-001`) natively and with `-Oracle`, and on C1 (`F:/Buk-worktrees/audit-c1`).
Results (run 2026-10-25, `probes/W2/run-all.log`; every main build exited 0):

| Cell | Defect / site | main native | main oracle | C1 native |
| --- | --- | --- | --- | --- |
| p01-splitat-iter | #17, `elementRootOf` roots no `SplitAtMut` half | run 1 | run 1 | SEM351 |
| p02b-splitat-token | #18, `GetMutChecked` token through a half | run 1 | run 1 | SEM351 |
| p20-split-param | split + iterator write into a `change` parameter array | run 64 | run 176 | SEM351 |
| v05-splitat-valid | valid twin | run 42 | run 42 | run 42 |
| b00-control | #19, no call-write flow in `partialRetentionFlowsAt` | run 42 | run 0xDDDDDDDE | SEM329 |
| a01-ifvalue-then | #20, one root per view local | run 1 | run 1 | SEM351 |
| a07-holder-pick | #21, aggregate holding a token never rooted | run 1 | run 1 | SEM351 |
| a11-helper-first | #22, helper-returned token rooted only via a single-source ExclusiveBorrow | run 1 | run 1 | SEM351 |
| v00-control-valid | valid twin | run 42 | run 42 | run 42 |

Reading: all seven unsafe cells are accepted wrong code on origin/main `3cf422e1c` and every one is rejected on C1
with both twins still 42. b00 is the cleanest witness of the omission class: natively it returns 42 by luck (the
freed heap storage still holds the value), under the poison-quarantine oracle it returns `0xDDDDDDDE`, the poison pattern
`0xDDDDDDDD` plus the program's own `+ 1` (`b00-control.buk:18`), so a native run alone would have hidden #19. p01/p02b/a01/a07/a11 read dead *stack* storage, which the
heap-only oracle cannot poison: they diverge from 42 only because the reviewers wrote a `[1; 4]` dead frame against a
live 42 (common brief §3). p20 shows two different stale values (64 native, 176 oracle), the signature of an
uninitialized read.

## H5 / H8 / H9 verdicts

**H5 (phase ordering forces approximations): confirmed for P3/P5, partial for verify-once.** The design chose
P3 before P5 on the premise that relation inference needs no access fact (`borrow-solver.md:956-958`). #19 is a
relation fact (a retention flow) that depends on an access fact (a call writes through its token argument). The
premise failed, and the fix had to read `None` (CO-R172) because P5 runs later and, as implemented, is not an
SCC fixed point at all (`MirSummaryScheduler.fs:1318-1323`). The verify-once half is a different mechanism: VC1
moved the Verified-equals-rederived check out of Production (VC1-R) and left the Production-side MIR062 in
`BorrowExports` on the same inference; that is an assurance gap (H9), not an approximation forced by order.
"P4 does not exist" is the one order decision that removed a phase without a soundness cost (argument window).

**H8 (size and complexity hide coverage gaps): confirmed.** Evidence: `inferFrom` is one 2,398-line function
(`MirRelationInference.fs:1097-3494`, 2,491 on [c1]) allowlisted oversized at four nested paths
(`FactProducerGateAllowlist.fs:713-717`), in the file whose 66-line `elementRootOf` carried two `absent` arms the
gate recorded as open and nobody closed until seven reviewer-found defects (#16-#22) forced it; the module keeps
five place walks of its own next to 10 `BorrowPlaces` uses, and `MirFlowVerification` keeps its own `place`
(`:402`) with 0 `BorrowPlaces` uses, the "deferred" item of the module map (`borrow-solver.md:196-198`); the
viewed-storage question has two implementations because of compile order (slot 27 vs 28), and the C1 writer priced
the unification at "about 1 day, highest-risk loan-check edit" (journal CO-R174 11:1x), which CO-R175 deferred and
CO-R176 reinstated. One sprint added +650 lines to `BorrowIssue`, +553 to `BorrowRecovery`, +420 to
`MirRelationInference` [int]. The 126 oversized entries outside Borrow* (27 in `BodyBinding`, 18 `MirContracts`,
15 `MirMaterialization`, 10 `MirTransforms`, 10 `MirCallContracts`, 9 `MirFlowVerification`) show the 150/60 ceiling
holds only where BORROW-SPLIT-002 enforced it.

**H9 (verify modes and VC1's single-pass assumptions hide disagreements): partial; refuted in its literal form.**
The three modes (`VerificationPolicy.fs:23-27`) differ only in which *skipped checks* run (`MirAdmission.skippedCheck
:190-205`); Shadow records "a rejection that only a skipped check produces". There is no second borrow model for
the modes to disagree with: the P6 re-derivation (`MirSummaryScheduler.fs:2825-2836`) and the P6 export check
(`BorrowExports.fs:336-339`) both call `MirRelationInference`, so #16-#22 passed shadow-assert (rev-c1-4-r1.md:49
"Shadow-assert also accepts p01") and rev-c1-5 could write "a mode disagreement (MIR062/VC1) is not possible by
construction" (rev-c1-5-r1.md:170). What the modes do hide is the *absence* of a check: Production trusts the
Verified table (VC1-R) and every post-SemanticGeneric transform (trusted-base §2), the qualify record lists "VC1
trust boundary" as an open named limit, and MIR090 [c12], the first independent result-origin model, is Shadow-only
and already shows 9 untriaged Std alarms. The one place a real disagreement surfaced, `MirTakeRetention` (binder B2
vs MIR, [c6]/[int]), surfaced as an internal error (CO-R173), which is the correct shape for a second model.

## Confidence and gaps

- **Verified by probe (run):** the nine cells of B3.4 on main (native and oracle) and C1, as recorded in
  `probes/W2/README.md` and `run-all.log`: seven accepted-wrong-code cells on main, all rejected on C1, twins 42.
  The programs are the reviewers', unchanged; I did not write new cells for `undescribedIndependent`, the
  `verifyResultContract` skip arms or the `stated-retention-look-source` row, so those stay read-only claims.
- **Read only:** every line count (`wc -l`), every function length (first `let` to the next top-level binding, by
  awk), the allowlist census (my parser; `all [..]` mixed entries counted open; one `inFile`-less edge may
  misattribute a file), the fsproj orders, the design documents, the rulings and review reports cited.
- **Not checked:** that the FactProducerGate test fails on [int] as the two owed ratchets imply (I ran no tests);
  the HIR side beyond headers and grep (which binder checks still read inferred facts); whether `inferAccess`'s
  token-copy paths cover the C1 `callWrites` cases; the exact Production/Paranoid split of `MirTakeRetention`
  [int]; the `.bki` encoding of Unavailable access summaries (CALL-ACCESS-001).
- **Next with more time:** run `FactProducerGateTests` on a detached [int] copy; diff `inferenceCall`'s five-tuple
  readers between P3 and P6 for any third consumer; measure how many of the 314 open arms sit on paths a
  borrow-capable value can take (a type-guarded subset may be closed in effect, as `inferenceCall/isForeign` is);
  probe `undescribedIndependent` with an allocation-backed, view-free result from an unstated template.
