# ERA1-INTEGRATION-001 integration record

Owner instruction (8 October 2026): integrate PR69, PR67, PR68 and PR70 on one
branch, `slice/era1-integration-001`, then review, validate (S3) and land the
combined candidate once. Writer: Claude integration writer (Opus 5.5, xhigh).
This record holds every meaningful conflict decision, the semantic merge fixes
that a clean textual merge did not show, and the runs that checked them.

## Merge sequence

| Step | Commit | Parent PR head | Result |
| --- | --- | --- | --- |
| Start | `1a694005` | origin/main (PR66 + HARNESS-S3-SPEED-001) | fast-forward |
| 1 | `1a897da1` | PR69 `cb1d1259` | no conflicts; tree identical to the PR69 head (PR69 already contained `1a694005`) |
| 2 | `c43039b7` | PR67 `27c97592` | 7 conflicted files, resolved below; one semantic merge fix (`ConstantBinding`, follow-up commit `2684c06c`) |
| 3 | `affd9ed3` | PR68 `81c2bac1` | 22 conflicted files, resolved below; gate reconciliation in `cefc82d0` |
| 4 | `a307e0c1` | origin/main `d3af066b` | docs only (OR1–OR5), no conflicts |
| 5 | `150c64dd` | PR70 `d3f6bbcc` | 24 conflicted files, resolved below |

## PR67 merge (step 2)

| Owner | Conflict | Decision |
| --- | --- | --- |
| `MirAdmission`, `Pipeline`, `CompilationDriver` | Both PRs threaded the check-work callback into MIR lowering under different names (PR69 `lowerWithReuse checkWork` and `Pipeline.lowerWithReuseAndWork`; PR67 `lowerWithReuseWithWork`). | One entry set: `lower`, `lowerWithWork`, `lowerWithReuse` (no callback) and `lowerWithReuseWithWork`. The auto-merged `lowerWithFacts` passes `checkWork` to both `MirLowering.lowerWithReuseWithWork` (PR67) and `MirSummaryScheduler.produceWithWork` (PR69), so one callback bounds lowering and summary scheduling. PR69's duplicate names were removed. |
| `BodyBinding` write-token projection | PR69 rewrote the BF-G4A comment (value position, whole-local store, exit reclaim); PR67 added `borrowedJoin`. | Both kept. |
| `BodyBinding` local initializer | PR69 made a `let` initializer's field transfer use `BindingInitializer`; PR67 extracted `bindLocalInitializer` (shared with the discard's hidden local). | `bindLocalInitializer` uses `bindOrdinaryTransferInto BindingInitializer`. Every current destination match groups `BindingInitializer` with `ValueDestination`, so the discard path keeps its behavior. |
| `BoundFlow` | PR69 added `freshProjection`; PR67 moved child enumeration to `BoundParts`. | `freshProjection` kept; `expressionChildren` and `statementExpressions` delegate to `BoundParts` (ours equalled base there). |
| Decision log | Both added sections at the same place. | Both kept, PR67 (7 October) before PR69 (8 October). No duplicate IDs introduced (CP1 duplicate predates both). |
| `ConstantBinding.evaluateLocalInitializer` (semantic merge fix) | PR67's `builtins.StringView` guard was inferred as PR69's `VirtualBorrowCatalog` (a later record type with a `StringView` field). | Annotated `builtins: BuiltinTypes`. |

Run after step 2: `3e06c758c502427d8c50e21a54d281a8` 732/0/732
(`FullyQualifiedName~QueryTests|FullyQualifiedName~FfiTests|FullyQualifiedName~BindingHirTests|DisplayName~borrow-fix-g4a/|DisplayName~control/|DisplayName~text/|DisplayName~borrow-precision/|DisplayName~patterns/|DisplayName~memory-safety-003/|DisplayName~memory-safety/write-token`).

## PR68 merge (step 3)

| Owner | Conflict | Decision |
| --- | --- | --- |
| `Builtins` | PR67 added `ErrorOutputType` and `TextWriterProtocol`; PR68 added `FormatValueType`, `FormatPairType`, `FormatSpecValueType`; both added `DisplayFormatProtocol` with the same declaration path. | Union; one `DisplayFormatProtocol` row. |
| `DependencyImports.compilerKnownKeys` (PackageCompilation, SourceFreeCompilation) | PR69 moved the dependency's compiler-known keys into `compilerKnownKeys` (prelude plus the MN8 produced Range types, authenticated by contract key and the dependency's authenticated type keys); PR68 appended the interpolation products at both call sites with an equivalent per-route authentication. | One owner: `compilerKnownKeys` takes the consumer's syntax tree and supplies `producedTypes @ interpolationTypes tree` through PR69's single `produced` check. The formatting products stay demand-driven (only when the package interpolates); both call sites pass `tree`. |
| `BoundFlow` | PR68 added the float cases to the old `expressionChildren`; PR67 moved it to `BoundParts`. | `BoundParts` owns the split (the float cases live there); PR69's `freshProjection` kept. |
| `MirLowering` temporary materialization | PR69: `materializeTemporary anyOwned` (fresh token-projection products stored even without cleanup); PR68: `materializeOwnedTemporary requirePlace` (readonly address capture of a computed Copy or non-owning value). | One function `materializeTemporary anyOwned requirePlace`, condition = no terminator and (requirePlace and not a held place and not a view read, or produced in place, non-Copy and (anyOwned or needs cleanup)). `materializeOwnedTemporary requirePlace = materializeTemporary false requirePlace`; PR69's fresh-projection call passes `true false`. |
| `MirLowering.disarmedCleanups` | PR67 moved it (value blocks, statement sequences); PR68 added `HirFloatOperation` at the old place. | Moved version kept; `HirFloatOperation` added there. |
| `BodyBinding` | (a) PR68 re-added `bodyRequestNamedGenericApplication`, which PR67 removed with its owner. (b) PR67 `stringMember` vs PR68 `floatNamed`. (c) PR67 gave `NumericBinding.stringLiteral` a type-display argument. (d) Static-call guard: PR67 excluded module constants (`bodyConstantNames`), PR68 excluded every bindable constant (`tryBindConstant`). | (a) dropped (no owner, no use). (b) chain `floatNamed → integerNamed → flagsMember → hashMix → stringMember`. (c) PR68's interpolation text parts pass `describeType`. (d) both conditions, module constants first, so the side-effecting `tryBindConstant` (scope check) runs only for the other constant kinds. |
| `SyntaxParts.expression` (semantic merge fix) | PR67's exhaustive child split did not know PR68's `FloatExpression` and `InterpolationExpression`. | `FloatExpression` has no children; an interpolation yields its hole expressions in order (text parts have none), so every syntax walker (SE-W1 loop exits, marker and await walkers) sees expressions inside holes. |
| Std.Platform `linux.buk`/`windows.buk` | PR67 dropped the prelude `Option` import; PR68 imported `DisplayFormat`. | Both. |
| bsum `main.buk`/`output.buk`, Weave `main.buk` | PR67 replaced `Ignore()` arms with `{}` and passed the heading text; PR68 adopted `WriteFormat($"…")`. | PR68's interpolation adoption with PR67's `{}` arms and heading parameter; the unused `WriteRune` import goes (PR68). Explicit application catches and exit policy unchanged (D24). |
| CONTEXT.md, roadmap lane rows, slices README, project-state gaps | Both sides moved landed slices. | Union of the landed facts (PR67 and PR68); final reconciliation in the wave closeout. |
| `buk.lock` (Rift, Weave, bsum, four native-spine fixtures) | Lock hashes from both sides. | Regenerated with `locks -Apply` on the merged sources. |

Runs after step 3: `7f2c2de147214a1f9c174430faad0dd7` 744/4/748 (PR68 focused selection plus
EntryFailureNativeTests and control/text/patterns/failure corpora; the four failures are the
gate rows below), `fa8b62ddc9a24c86a78fad9d1e83c9d1` 1355/2/1357
(`Category=MIR|Category=Projection|Category=MemorySafety|Category=BorrowCore|MirVerifierTests|GenericCopyBoundTests` plus gates),
then `d76ffdd9ebf6401c83f05a75ebb4b555` 89/0/89 after the gate fixes (commit `cefc82d0`).

| Owner | Finding on the combined tree | Decision |
| --- | --- | --- |
| `status/compiler-primitives.json` | PR67 added `TextWriterProtocol` and `ErrorOutputType` to the code registries but not to the inventory families; PR67's startup keys and PR69's single compiler-known owner changed the identity-minting sites. | TextWriter joins `protocols`, ErrorOutput joins `semantic-support-types` (reasons extended); the DependencyImports admission covers range and formatting products; three EntryFailureReports admissions for the startup keys; PR68's two per-route admissions are gone with their sites. |
| `MirTransforms.resolveInterfaceCalls` | PR69's scratch-allocator check plus PR68's reachable-panic walk pushed `reachesPanic` over the 60-line ceiling. | The self-panicking block predicate is its own helper `blockPanics`; catch-all allowlist moves one site from `reachesPanic` to `blockPanics`. No size allowlist growth. |
| `StructuralFingerprintTests` | Sealed phase goldens. | Recaptured from the combined roots (comment says why). |
| `ProjectionExecutionTests` (PR67 migration defect) | PR67's import migration turned `.Replace("import Std.Kernel.{Option}; ", "")` into `.Replace(" ", "")`, stripping every space from the shared consumer header (SYN001). | The replace is gone; the header has no Option import to strip. |

## Base merge (step 4)

`a307e0c1`: origin/main `d3af066b` (OR1–OR5 orchestration guidance, docs only), no conflicts.

## PR70 merge (step 5)

| Owner | Conflict | Decision |
| --- | --- | --- |
| Two `SemanticIdentity` modules | PR69's `SemanticIdentity.fs` (representative maps after EL1 completion) and PR70's `StableIdentity.fs` (stable-key builders, module also named `SemanticIdentity`). | PR70's module is renamed `StableIdentity` after its file (52 call sites, mechanical); PR69's keeps its name. `StableIdentity.fs` compiles first and is registered in `status/compiler-architecture.json` (it was missing). |
| `SemanticTypeCatalog` (C07 remainder) | PR69's `completeIdentities` and PR70's stable keys and failure-set catalog both appended at the end. | PR70's block moves before `completeIdentities`, which now owns failure-set identities: it groups sets by mapped member lists, rewrites `FailureSetsById`, `FailureSetsByShape` and `FailureSets`, drops the memoized stable keys of structural identities (callable, tuple, array, constructor, application, constant, failure set, C function pointer) so they are recomputed from completed readings, and fails closed when completion would merge two members of one set or change a set's member order. `SemanticIdentity.kind` maps `FailureSetType` members. |
| `Syntax.PatternSyntax` | PR70 moved it into the recursive type group (TypeAscribedPattern carries a type); PR67 added `AlternativePattern` and the `PatternSyntax.range` module. | Both cases in one union; `PatternSyntax.range` after the group covers both. |
| `PatternBinding`, `BodyBinding` pattern walkers | Alternative and typed patterns added independently. | Every walker handles both; PR67's alternative evidence passes PR70's annotation resolver. |
| `BodyBinding` match arms | PR69 marks held-token bindings borrowed (`(false, heldToken)` against the outer locals); PR70 marks every binding of a borrowed subject (`(borrowedBound subject, false)` against per-arm locals). | One call `(borrowedBound subject, heldToken)` against the outer locals (equivalent sets: earlier arms' bindings are already marked). PR67's value-if arm start state kept. |
| `ExecutionBinding`, `HirCallContracts` | PR70 replaced the per-form execution walkers with `BoundFlow/HirFacts.executionDependencies`; PR67/PR68 had added value blocks and float operations to the old walkers. | PR70's mechanism (it walks the shared child splits, so value blocks and float operations are covered). The await validators (binder SEM230/231 and the HIR re-proof) had wildcard fallbacks that skipped float and integer-named operations, closure captures, callback scopes and disjoint access; they now visit those operands through the child split. Regression in C17 below. |
| `CanonicalFixes` | PR70 hoisted `expressionRange` and added `rejectedSourceFixes` (CAN019/CAN022); PR67/PR68 added arm-block, float and interpolation ranges and `PatternSyntax.range`. | Module-level `expressionRange` with every form; the CAN019 walker recurses through `SyntaxParts` (value blocks and interpolation holes included), keeping PR70's await insertion point and closure/statement resets. |
| `DeclarationCompletion` conformances | PR68 SEM381 (float Eq/Ord) and PR70 SEM414 (builtin-head ownership) at the same point. | SEM381 first, SEM414 otherwise: one diagnostic per declaration. |
| `MirContracts` | PR69 made `InvalidTransferPlacement` a located `FunctionId option`; PR70 added `InvalidFailureSetNarrowing` (MIR086). | Both fields; PR67's MIR009 startup report check first, then MIR056 located, then MIR086. |
| `MirRelationInference.TransparentBorrow` | PR68 added `MirBorrowPlace` (C4 contract); PR70 added `MirBoxGet`/`MirBoxGetMut`. | Both. |
| `MirValueVerification` element index | PR69 and PR70 made the same View-of-Copy fix. | PR69's form (identical predicate). |
| `MirLowering` match subject | PR69 kept field places in place (OD2b); PR70 matched a subject rooted in a borrowed pattern local in place. | Both disjuncts. |
| `HirModel`, `HirFacts`, `BoundFlow` | PR70 added `failureDisposition`/`conversionTargets`; PR67 moved child enumeration to `parts`. | PR70's helpers on PR67's parts. |
| `HirExpressionVerification` | PR69 `freshProjection`; PR70 made `patternHasTake` public and removed the local copy; PR67 added alternatives. | One public `patternHasTake` with alternatives. |
| `HirTypes.patternSpaceWithFacts` (semantic merge fix) | PR67/PR69's HIR coverage space lacked PR70's `CoverageCase.Member` and treated failure sets as open. | Failure sets are case spaces (`Member = None`; the member label is a binder diagnostic concern). |
| `StableIdentity.scalarNodeTokens` (semantic merge fix) | PR70's shared builder did not know PR68's float bits. | `Value(Some(ScalarFloatBits bits))` keeps PR68's `f` token; projection maps `FloatBitsConstantContract` to it. |
| Kernel `CollectStep` | PR67 replaced `CollectAddItem` with a block arm; PR70 dropped the explicit `Error` parameter. | `CollectStep[I]` with the block arm; the helper stays deleted. |
| Ledgers, grammar, corpus | Both sides' rows and paragraphs. | Union; `concern-module-imports` takes PR70's `try` markers with PR67's `{}` arm. |

Run after step 5: `7141a566ab964c0694251c16357de0e5` 589/271/860 over the PR70 focused
selection with pattern, control, float, interpolation and text corpora. 263 failures are
SEM410 marker debt (C19), and Std.Kernel's new float-text source (PR68) fails SEM410 too, so
every Std-dependent case fails until the C19 library pass. The rest are gate rows of PR70
code (catch-all and size ratchets, synthetic origins, identity-minting admissions) and the
fingerprint goldens; they are handled with the PR70 remainder below.

## PR69 review round 1 fixes (on this branch)

Consolidation: the coordinator's `consolidation-r1.md` (A1–A15) of the PR69 tier-C review.
Each behavioural fix has a regression that fails before the fix, plus its valid twin.

| Item | Commit | Owner and decision | Evidence |
| --- | --- | --- | --- |
| A1 | d30f078c | `BorrowRecovery.retiredBeforeRepeat`: an allocation retired by a lexical `MirStorageDead` inside its loop has one identity per iteration (was MIR061). | run nested-let-array-in-while/for, loop-temporary-array, loop-boxed-array; fail nested-let-array-loop-escape (SEM202) |
| A2 | 5e7d6d1c | `MirLowering.freshResultOwner`: one rule for transfers and Take passes; IntoInner on a catch/match/try temporary places the transfer after the join (was MIR056). | run box-into-inner-computed-receivers; fail box-into-inner-match-receiver (SEM152); RuntimeCancellationTests loop-storage theory (6 cells) |
| A3 | b8f57181 | Ruling REJECT: `BorrowIssue.rejectExitScratchHolders` and `ScratchRegionExitHolder` give SEM329 at a return/fail/panic exit for a scratch-backed holder; g10b2b-param-allocator-overwritten-valid moves to fail. The exit selection is exhaustive over `MirTerminator` (662cd057). | fail scratch-exit-{return,fail,panic}-outer-holder, scratch-exit-panicking-store; run scratch-exit-holders-valid |
| A4 | 21136a26 | `BorrowIssue.ordinaryAllocatorArguments` gated by the carrier classification: a scalar result keeps no scratch backing. | run scratch-scalar-result-valid |
| A5 | 662cd057 | K31 probe first: no accepted form read or wrote a copy (Change-parameter writes, local writes and non-escaping Look reads exited 42 at 21136a26). Fix: `MirRelationInference.placeLoan` names the array's place for a view of an indexed element, a field of one or an element read in place; `MirFacts.elementAddressLocals` lets the inference and `BorrowExports.scanLocalBacking` read through a nested index's element-address local. The Look argument is then passed by address. Accepting through the export scan alone had returned spans into the callee's copy (they read 0). | run fr25-indexed-element-span-return; fail fr25-indexed-element-span-caller-write, fr25-indexed-element-mutspan-caller-write (SEM202), fr25-local-array-element-span-escape, fr25-local-nested-element-span-escape (SEM351) |
| A6 | 21136a26 | `BodyBinding` binds GetChecked/GetMutChecked receivers as places; checked element access on nested arrays (was MIR071). | run fr25-checked-element-access; fail fr25-checked-element-immutable |
| A7 | 5351a4f2, 44221003 | Ruling K33: 9 of PR69's 17 `absent` rows are closed as deriveBoundaryLoans/originFacts selects, recoverValue [byOther; fallsBack; selects; delegates; typeGuarded], callbackViewOrigins/view fallsBack, invokedClosure/callable [fallsBack; selects], invokedClosure/literal fallsBack, inferFrom/allocationFactsAt delegates, retentionInputsAt [fallsBack; delegates], freshProjection/root rejects and bindStatement/scratchBacking delegates. The other 8 were pre-existing at 1a694005 and are kept with citations in the allowlist: passedLocalRoot, viewedStep/viewed (viewedPlace/viewed), placeWith, affineValueFor (moved from BorrowAffine), storeChangedAt/unknownCaptures (storesReaching/unknownCaptures), rootLocal, knownBody (adoptsKnownBody/known), and the Provenance verifyFunction absent arm; PR69's added `Map.empty` arm there fails closed. PR69 adds 0 new open rows. Ruling K36 then closed the eight pre-existing rows too, after an independent audit (`.buk/reviews/era1-integration-001/fpg-audit-a-h.md`). Made exhaustive: passedLocalRoot, affineValueFor, storeChangedAt/unknownCaptures, rootLocal (now also SameOrigin, transfers, packs and case payloads), MirFlowVerification invokeValues and the Provenance instruction match. Relabelled: placeWith delegates, knownBody fallsBack, resolvedByCopyOnlyCase rejects. The open backlog of rows a–h is 0. | FactProducerGateTests 28/28 |
| A18 | 44221003 | **Soundness regression introduced by PR69** (main rejects with SEM351). Site b `viewedStep/viewed` stopped at a view local initialized by a borrowing call, so `v.Set(...)` through `let v = First(change arr)` did not reach `arr`, and the program read dead storage (exit 1). `BorrowIssue.viewedSteps` now follows the callee's exclusive result relation to the argument places (`boundaryPlaces`, the facts call-result loans use) for call, interface, callable and invoke results. `viewedAliases` walks every step and `viewedPlace` follows single steps; the other forms are explicit. | fail a18-call-result-view-set-outlived, a18-interface-result-view-set-outlived (SEM202); run a18-call-result-view-set-valid (42) |
| A19 | 44221003 | **Soundness regression introduced by PR69.** A field store through a GetMutChecked or call-result MutView landed only on the view local, because `elementStoreOwners` maps only one-step element temporaries. Field stores now issue their loans on every `viewedAliases` place; an element temporary keeps its element-precise owner. | fail a19-checked-view-field-store-outlived, a19-call-result-view-field-store-outlived (SEM202); run a19-view-field-store-valid (42) |

C06 consequence (662cd057, decision EI-FORWARDED-DERIVES, rulings K34 and K34 amended):
`refinesContract` now reads an Owned member against an empty preset, so P3b derives
`.Independent` for a `.Forwarded` conformance whose member result is Owned. G2B1 had pinned
SEM356 there only because P3b could not derive it. The corpus and matrix twins
`generic-forwarded-owned-next` and `nongeneric-forwarded-owned-next` now run natively and exit
42; the g2b1 matrix directory is ok 48/48. Contract twins:
- a generic caller `Keep[I]` that keeps an item across the next `Next` runs with the
  `.Forwarded` conformance, generic and non-generic;
- a stated `.SharedLend` preset stays the ceiling, and the same caller is SEM202;
- the published conformance contract is the normalized `.Independent`, never a bare
  `.Forwarded` (BorrowRelationTests).

## K35 and K37 wave must-fixes

| Item | Commit | Owner and decision | Evidence |
| --- | --- | --- | --- |
| A9 | 8dadc962, ab89b57a | Native counters: a Box whose payload owns storage reclaims payload and Box once on typed failure, Panic, break and continue, and as a struct field or union payload, including overwrite. Pattern-bound storage reclaims once in owned arms and never in borrowed ones. | RuntimeCancellationTests 12/12 and 11/11 |
| A16 | 8dadc962, ab89b57a | The MIR043 join check (`MirFlowVerification.mergeIncoming`) compares only storage-owning locals that are not borrowed pattern locals (`MirCleanupVerification.borrowedOwnershipLocals`), as the exit check and the reclaim transform already do. PR69 admitted Box payloads in unions (main: SEM150), so a match over a Look-borrowed union with a Box, List or Box-holding struct payload ICEd. | run a16-borrowed-union-storage-payload-arms; fail a16-borrowed-payload-take |
| A17 | 6e6fa7ad, e329ff0b | `MirLowering` HirListAdd: a Take argument that holds an invoke result is moved into a temporary before the capacity reserve, so the owned result is disposed in its success block. Main rejects the only main spelling with SEM129, so this is ERROR-COMPOSE territory. | RuntimeCancellationTests List.Add argument 3/3; run failure-set-list-add-fallible-argument; run 61129163 |
| A17b | e329ff0b | Found by the A17 reserve-fails cell: `LlvmCleanup.reclaimValueWith` reclaimed union members but not failure-set members, so a caught set value holding storage leaked (exit check trap 103). The union arm now covers `MirFailureSet` (same layout). | run failure-set-storage-member-reclaim (fails before the fix with 103); A17 reserve-fails cell; run 61129163 |
| A22 | 20fc5c46 | PR70 regression found by ClosureContextTests: a match on a borrowed (Look) union subject with a @move_only payload retired the parameter (SEM117 on a second match). The retiring non-aggregate branch of the match subject disposition now skips borrowed subjects. | ClosureContextTests; run a22-borrowed-union-match-keeps-owner; fail a22-owned-union-match-retires; run f6d7f015 |
| A20 | ee40e906 | K37: the binder's SEM321 rule now covers every store of an ownership-bearing closure into an aggregate or storage owner (`BoundFlow.storedComponents` + `bindExpression`, and field/element stores), and a `let` local flagged CallableEnvironmentObligation. Pre-existing on main. | corpus fail/closure-obligation (7 cells) and run/closure-obligation/a20-field-without-obligation; runs dace7e10 and 6d20ce4d |
| A21 | 24ca951d | K37: Box.IntoInner on a BA10 field alias (the payload binding of an `is` or `match` over a field of a taken struct) reached HIR as a non-retiring transfer of a view read (infrastructure HIR054). The computed-owner route now rejects a read through a local's view with SEM207, as for a View local; the moving spellings (`is .Some(take b)`, a field transfer then a match) run. | fail/box-take/a21-is- and a21-match-field-payload-into-inner; run/box-take/a21-taken-field-payload-into-inner; run 03853352 |
| A10 | 9ad7a70a | Source-free alias-retention cell: BorrowRelationNativeTests "source-free alias-retaining Store keeps its token loan on the array" (42, and one SEM202 at the write). Bound to BORROWPRECISIONCLOSEOUT001.view-alias-retention in the combined evidence claims. | run f8572e05 |
| A8, A15 | 4c4147f4 | Truth and oracle records: BP-NESTED-STORAGE full retirement and BF-G10R2 superseded; BOX-TAKE-PAYLOAD-001 status; roadmap nested-storage row; RELATION-ANY-SOURCE-002 PR69 section; FIELD-STORE-LOAN-001 adds rr19a/rr19b; g10b2-overwritten-in-block-valid is invalid-input (A3); compiler/diagnostics.md documents the MIR SEM329 producers; the PR69 matrix records the SEM329, W05 SEM125, SEM354 and column relabels, the manifest note and capture-view rows, EL1 statuses and the stale-mark count; stale corpus and matrix headers fixed. Also: narrowing rules for four PR70 test files (BoxParameter, ExecutionErgonomics, FailureSet, TryMarker) that `truth` required. | truth passes; touched corpus 59/60 (the one failure is SEM416 C19 debt) |
| A11 | 978c20c8 | Minimal (K32): a storage cycle through a generic wrapper is reported once at the declaring type that closes it; a recursive template once at the template; a normalization failure once (SEM080). The GR1 cell fail/derive-growing-recipe is pinned exactly (SEM080 and SEM150 once each). | fail a11-generic-wrapper-recursive-storage, a11-recursive-template-storage, derive-growing-recipe; run 47af9af1 |
| A12 | 5e2df5c4 | PR69 review s2-F5/s1-F8. EL1 tripwire evidence: the catalog test reaches both fail-closed conditions (an unsettled callable and a spelling merge), and reconciliation settles them. The narrower stated reading keeps a distinct `.bki` key. A non-generic exported implied alias is the explicit one in an invariant position from source and source-free. Nits: the MirRelationCatalog header now names the shared recovery owner; the duplicate `callableClassifier` comment is gone; the test-only wrappers `MirSummaryScheduler.produce`, `produceWithBudget` and `verifyVerified` are deleted (tests call the work-taking owners); the hostile Discharged test asserts HIR049 and MIR057 (the re-derived disposition, not the leak check) for both mutations. | CallableIdentityTests 7/7, MustDropUseTests hostile Discharged 4/4, SummaryProductionTests 28/28 (run 33616c58; that selection's other 14 failures are SEM416 debt) |
| A23 | 2e2aaff8, 933c48fe | K40, decision EI-CLOSURE-ENV: closure environment placement owner MirClosureEnvironments + LLVM entry slots; statement temporaries in entry slots (LlvmState.entryAlloca). p15m/scoped1 1M loops 42 (were 127). The five other failures of run 507b4e39 are base (PR69 matrix A23). | run/closure-environment and fail/closure-environment (13 cells) in runs 507b4e39 and dcbb3981; PR69 matrix A23 |
| A24 | 2e2aaff8, 933c48fe | K41, decision EI-CLOSURE-ENV: frame field per closure site that may cross an await (any carrier); repeated crossing site is SEM349 (ClosureEnvironmentRequirement). a1/a3/a4 42 (were 0, 0, 103), a5 SEM349. | MirAsyncTests 28/28 run 67cbda4f; async closure-environment cells in dcbb3981; PR69 matrix A24 |
| A25 | done | K41: PR69 admits retire-then-restore of an outer binding in a loop body (decided, 556a41dc); the ICE was MIR's. Root cause (pre-existing on main without a loop: `x = Bump(take x)` and `x = Pick(x, take y)` were MIR032 on 1a694005 and PR69 alike): the storage-reclaim pass reclaims a storage owner immediately before its store, so a store value that still reads its destination (a panic-free call lowered inline, BA13) read reclaimed storage. Owner MirLowering: a store whose value reads a destination root and has a cleanup obligation is evaluated into a statement temporary first (`completedStoreValue`; whole-local and field stores). The verifier now rejects a field reclaim whose adjacent store reads the reclaimed root (it would have read freed storage: `h.B = Pick(h.B, take y)` ran on main by luck). | PR69 matrix A25; run 0f0d1c20 |
| A26 | open | K41: possible false SEM202 for `chain = Prepend(i, take chain)` (Box payload built with the callee allocator). | PR69 matrix A26 |
| A27 | 957f4451 | K45, decision EI-PUBLISHED-PANIC. Pre-existing wrong code on main 1a694005: a library function's projected MayPanic (HIR exit facts, where an interface call counts every conformance of its slot) and its emitted ABI (MIR-refined panic) disagreed, so a consumer called a plain-returning export as a Panic exit and read garbage (the Calm/Loud probe exited 2, not 42, on main, PR70 and this branch). Exposed in FiniteScalarNativeTests "derived generic protocols survive source-deleted import" by the PR70 Kernel Box/List comparison conformances (the test last passed in PR70 at 7 October 16:34). Fix, option (b): `MirFunction.PublishedPanic` seeds MirTransforms, MirCallContracts.panicSummary and AbiPlan; `PackageCompilation.publishedExitProblem` (BKI505) pairs projection and ABI in both directions. Audit of the other facts that both the projection and the library ABI use: the failure type, the result type (Never included) and the actual execution each come from one binder fact on both sides. Parameter passing derives from relations that MirSummaryScheduler produces once and the projection publishes as the admitted contracts. The async ABI digest is already paired in `projectionTarget`. Trap has no ABI effect (A27-P). No second disagreement of the A27 kind was found. | PublishedExitNativeTests 2/2, FiniteScalarNativeTests 19/19; run 6ca37264 |
| A27-P | follow-up (REPAIR, precision; not this wave, ruling K45) | `HirFacts.exitFacts` counts every conformance bound to an interface slot, so a concrete-subject interface call (`a != b` on a struct whose `Eq` cannot panic) publishes MayPanic whenever any conformance of the slot can panic, and consumers then see a Panic exit that cannot happen. Resolving such a call to its one conformance would publish the precise fact, but it changes published contracts, so it waits for its own slice. MayTrap has the same slot-conservative shape; it has no ABI effect and only makes consumers' no_trap admission conservative. | probes .buk/probe/g6/derive |
| A31 | ee36904b | K50: `BoundFlow.storedComponents` (A20) named the List add and MutView write operators directly; the new exhaustive `BoundOperation.binaryStoresOperand` states each binary operator's answer, with no allowlist change. | gate tests 33/33, closure-obligation cells 8/8 |
| A32 | ac91e25d | K50: the C19 lib/dogfood edits left seven tracked locks stale (dogfood Rift, Weave, bsum; four native-spine s18-o2 fixtures); `locks -Apply` regenerated them and `scalars` is current. C19's later lib edits need another relock. | `locks` 10/10 current |
| A13 | 471f559b (WIP, implemented-unverified) | K27: a MutView Set (`MirInstruction.viewPayloadStore`) and Replace (`MirOperation.payloadWrites`) run the one argument rule (`BorrowArguments.viewWriteChecker` from `BorrowExports.checkCallBoundaries`): the receiver is lent by Look as argument 0. `slot.Set(Touch(change slot))` with a no-op callee is SEM125 like `PutL(slot, Touch(change slot))`. A Look pass of the receiver inside the value (`slot.Set(Touch(slot))`, accepted by PR69) is now SEM125 as well, matching `PutL(slot, Touch(slot))`, which PR69 already rejects. | probes .buk/probe/a25/variants/a13*; corpus not yet run |
| A33 | open (K51, high priority, next after A13) | Pre-existing on base 384a0288: a `use`-bound callable followed by any operation that may panic is ICE MIR015 "invalid Primitive terminator Some(MirCheckedBinary ...)" (MirFlowVerification). Owner: the Panic-edge expansion of the MirCallableCleanup registration in MirTransforms. | probes in callable-env-drop-001/.buk/product-workers/ce-impl-s2/ |
| A28 | open (K47) | PR70 regression: a growing constant instantiation (`Arr[N + 1]`) gives an extra SEM325 "cyclic constant parameter substitution" (Meta.fs) and SEM385 renders [Arr[2]] after [Arr[1]] instead of [2] after [1] (CapsuleDispatchTests growing instantiation). | probe .buk/probe/g6/grow |
| A29, A30 | open (K48) | A29: HIR048 when a `func take` parameter is invoked with an argument that may panic (`job(x + 1)`); diagnose with K38's HIR048. A30: MIR079 for a closure that takes an imported @must_drop type with an exported @cleanup, across packages. | callable-env-drop-001/.buk/impl-evidence and impl-probes |
| MIR063 (K38) | open | Pre-existing on main 1a694005: a call to an extern unsafe function in dead code after `return` inside an unsafe block is ICE MIR063 "boundary event effect authority mismatch" (fail-closed). Timeboxed with HIR048 under K38. | probe .buk/probe/mir063 |

Pre-existing defect reported, not fixed: `==` on storage-owning struct temporaries (user or derived Eq) is an
infrastructure HIR048 error on main 1a694005 too.

Pre-existing defect (also on main 1a694005), K39: a callee that drops or stores a Take callable parameter
leaks the environment of the ownership-bearing closure passed to it (`Drop([take xs] || Sum(take xs))` exits 103; a
`@cleanup` capture would be skipped silently). Only invocation or a `use` binding runs a closure environment's
cleanup today. Disposition: being fixed in CALLABLE-ENV-DROP-001 (parallel slice, its own design writer). Probes:
`.buk/probe/k39/` (calldrop, calldrop-storage, callkeep; README.txt).

Numeric policy (strict whole-lib, all 40 qualifications passed; measured 8 October). A figure of
4,892,715 mirWork / 6,938,532 importedBytes recorded earlier for e478e8dc was a partial
measurement (packages failed to load) and is withdrawn. e478e8dc: 9,762,119 / 13,516,679;
bca74555: 9,757,663 / 13,500,167; 8ce6c44e: 9,441,660 / 13,500,167 (A23/A24/A27 lowered it).
Each PR head alone: PR66 4,519,379; PR69 5,341,539; PR67 4,255,981; PR68 7,184,962; PR70 4,740,732.
The individual deltas sum to 7.97M; the remaining ~1.8M is interaction, most plausibly PR69's
borrow work over PR68's float Std code. The limit (10M) is unchanged.
