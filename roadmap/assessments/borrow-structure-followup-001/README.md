# BORROW-STRUCTURE-FOLLOWUP-001 reconciliation

Implemented in this PR against `31043166a1e78d624b212c4a3ba8056debcc6ca3`.
The [frozen manifest](manifest.md) bounds the five historical discovery leads.
No new public semantics, cached facts or qualification clearance are claimed.

| Row | Current disposition and controlling owners | Evidence boundary |
| --- | --- | --- |
| CS-28 | Repaired independent shell retirement access in BorrowAccesses.addInstructionAccesses. MirLowering.retirePatternOwner still chooses the retirement point; MirCleanupVerification.aggregateRetirementShape and MirFlowVerification.validAggregateRetirement still authenticate complete decomposition and availability. Payload MirTransfer accesses remain separate. | The empty-case seed is fully admitted. Rebinding its existing scoped capture to the actual retiring shell, with no later use, also admits. Adding a later carrier use wrongly admitted on the base; the new marker access rejects MIR061. The product payload neighbor already rejected on the base. Existing malformed decomposition and PR55 Result-to-Option controls remain required. |
| CS-18 | Retained distinct domains. MirFacts.typeParameters includes signatures, interface Self/method and conformance parameters for summary classification. genericParameterTypes describes executable function/type-template substitutions for Copy/ownership/flow. The executable conformance/default/method cases carry their parameters in those templates. | Four direct, conformance, interface Self/default and method-generic controls produce UnknownBorrow and no fabricated Take authority under the existing narrow context. Concrete conformance runtime and existing Copy-bound source/artifact rejection controls cover substitution. No union or MustDrop/cleanup inference change. |
| CS-19 | Retained distinct phase adapters. MIR033 checks syntactically admitted argument storage independently before availability, using the same lent-authority rule. BorrowAffine.argumentPlace supplies checked-predecessor, affine, snapshot and descriptor facts to BorrowPlaces for MIR066. Computed descriptor origins are loan/referent places, not necessarily the argument's own storage. | Different fixed-array elements accept42; identical and unknown indices reject SEM125. Existing ArgumentAuthorityTests cover nested argument windows and erased packs. callAuthority already unwraps erased packs and view reads; nested passing outside a real call is independently invalid MIR032. Mutable-place helpers already delegated before this PR. |
| CS-15 | Removed two equal-domain view-membership copies. BorrowPlaces.storedViewPaths receives BorrowRecovery.canCarryView; BorrowIssue.detachedScalar calls that owner directly. BorrowExports/Forwarding adapters already delegate. | View loan membership stays separate from canCarryLoan's allocation owners and carriesBacking's backing-only recovery. Scalar detachment keeps its Copy/expression boundary. Existing scalar, descriptor, aggregate, generic, storage-backed and source-free controls are in the finite final batch/store. |
| CS-26 | Delegated equivalent operand walks in MirFlowVerification, Provenance and MirTransforms to MirValue.children/MirInstruction.values/MirTerminator.blockValues. Callable and structured reconstruction operands now receive proof validation. | Three missing-proof malformed MIR operands wrongly admitted on the base; plain, checked binary and checked reference-count controls already rejected. Their proven neighbors pass. These are independent provenance-owner tests, not whole-MIR admission claims for synthetic CFGs. |

## Traversal boundaries

Provenance.validate keeps its raw-unary reconstruction stopping rule and the
raw-span proof-first, then pointer/count ordering. Provenance.collect walks
stored product/case pointer paths, which is a different domain from evaluating
all operands. MirFlowVerification.containsLoad excludes authenticated transfer
sources: they establish new ownership, whose cleanup/availability owners verify
it. The existing with-update test caught that boundary during development.
Interface panic recognition remains phase-specific; ordinary children use the
canonical walk. MirTransforms preserves short-circuit native-thread/await
recognition, per-node work checks and the existing argument-before-callable
retirement work order.

Checked binary/reference-count operands were already present in the current
flow and provenance terminator walks; this PR removes their duplicate lists.
MirTransforms' native-thread walk now also sees checked failure bounds/distinct
operands. MirMaterialization.collectInvokes already delegates evaluated operands.
MirBoxInitializerPlan contains a function ID and panic edge, not hidden MirValues;
MirFacts.terminatorFunctionTargetsWithCarrierIdentities already publishes its
initializer dependency. Neither owner needs a new implementation here.

SEM118 currently owns explicit-take assignment/with-update syntax restrictions.
It is not the consuming-pattern loan diagnostic: the source live-payload
neighbor rejects SEM202. The direct MIR shell gap is repaired without changing
source timing or claiming a new reachable SEM118 path.

## Execution and identity

Raw evidence is retained under
`F:/Buk-worktrees/borrow-structure-followup-001/.buk/reviews/borrow-structure-followup-001/`.
The initial Release build passed. The final exact-base owner probes had eight
passing controls and four expected regression failures: empty-shell late use
and the three nested reconstruction forms. Earlier invalid fixture/header
attempts are preserved and are not counted as clearance.

The first focused candidate batch found one valid with-update rejection from
crossing the transfer boundary in containsLoad. After restoring that stopping
rule, the same finite batch passed **197/197**, including all 12 structure
controls, MIR verifier, architecture and fact-producer gates. The allowlist
removes four entries/five catch-all sites and recategorizes canonical delegation;
no count, size allowance or scanner is widened.

One base whole run covers 3,216 inputs. Its new callable control initially used
a safe function that could not assert the missing raw extent: that exact result
is retained. A corrected unsafe-function input has an exact-base supplement
and accept42; the original safe shape is now an explicit SEM397 neighbor.
Two added inputs use the copied exact-base CLI compiler. The composite baseline
records the original run and each supplement separately; original historical
oracles stay unchanged. One existing generic descriptor case is also executed
in genuine published-artifact mode, with producer sources unavailable at import.

Final combined batch, strict store/assigned/artifact comparisons, whole
comparison and three independent reviews are pending at this review candidate.
Final counts, hashes and review conclusions will be recorded after execution.

## Residual owners

The 32 historical disagreements and i18/no-Std CMP001 remain
BORROW-QUALIFICATION-001 work. Whole qualification must explicitly refuse them;
this slice adds no disposition or blanket mark. LNK006 stays owned by
CALLABLE-THUNK-LINK-001. New failure relations, Send design, affine precision,
nested storage, View-write APIs and stable escaping closures remain excluded.
Language/Std capability statuses and immutable verification reuse contracts
remain at their existing claims; this PR adds no capability or cached dependency.
No full suite, generated triples, S3 receipt or merge is part of this evidence.
