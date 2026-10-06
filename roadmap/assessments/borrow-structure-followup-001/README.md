# BORROW-STRUCTURE-FOLLOWUP-001 reconciliation

Implemented in this PR against `31043166a1e78d624b212c4a3ba8056debcc6ca3`.
The [frozen manifest](manifest.md) bounds the five historical discovery leads.
No new public semantics, cached facts or qualification clearance are claimed.

| Row | Current disposition and controlling owners | Evidence boundary |
| --- | --- | --- |
| CS-28 | Repaired independent shell retirement access in BorrowAccesses.addInstructionAccesses. MirInstruction.retiredLocal classifies the marker and its authenticated CodegenReady form. addStableOwnerAccesses retains that direct shell access while excluding its stable-source and iterator-backing expansion: decomposed payloads own those accesses. Lowering timing, complete decomposition and availability authentication remain unchanged. | The empty-shell late capture wrongly admitted on the base and now rejects MIR061; its dead neighbor admits. A span rebound to an inline payload of the actual shell also wrongly admitted on the base and now rejects MIR061. The heap payload preserves acceptance while its extracted owner remains live. Both payloads' dead neighbors admit. CodegenReady fresh verification preserves those borrow decisions before its separate sealed-content guard. Existing malformed decomposition and PR55 Result-to-Option controls remain required. |
| CS-18 | Retained distinct domains. MirFacts.typeParameters includes signatures, interface Self/method and conformance parameters for summary classification. genericParameterTypes describes executable function/type-template substitutions for Copy/ownership/flow. The executable conformance/default/method cases carry their parameters in those templates. | Four direct, conformance, interface Self/default and method-generic controls produce UnknownBorrow and no fabricated Take authority under the existing narrow context. Concrete conformance runtime and existing Copy-bound source/artifact rejection controls cover substitution. No union or MustDrop/cleanup inference change. |
| CS-19 | Retained distinct phase adapters. MIR033 checks syntactically admitted argument storage independently before availability, using the same lent-authority rule. BorrowAffine.argumentPlace supplies checked-predecessor, affine, snapshot and descriptor facts to BorrowPlaces for MIR066. Computed descriptor origins are loan/referent places, not necessarily the argument's own storage. | Different fixed-array elements accept42; identical and unknown indices reject SEM125. Existing ArgumentAuthorityTests cover nested argument windows and erased packs. callAuthority already unwraps erased packs and view reads; nested passing outside a real call is independently invalid MIR032. Mutable-place helpers already delegated before this PR. |
| CS-15 | Removed two equal-domain view-membership copies. BorrowPlaces.storedViewPaths receives BorrowRecovery.canCarryView; BorrowIssue.detachedScalar calls that owner directly. BorrowExports/Forwarding adapters already delegate. | View loan membership stays separate from canCarryLoan's allocation owners and carriesBacking's backing-only recovery. Scalar detachment keeps its Copy/expression boundary. Existing scalar, descriptor, aggregate, generic, storage-backed and source-free controls are in the finite final batch/store. |
| CS-26 | Delegated equivalent operand walks in MirFlowVerification, Provenance and MirTransforms to MirValue.children/MirInstruction.values/MirTerminator.blockValues. Callable and structured reconstruction operands now receive proof validation. | Three missing-proof malformed MIR operands wrongly admitted on the base; plain, checked binary and checked reference-count controls already rejected. Their proven neighbors pass. These are independent provenance-owner tests, not whole-MIR admission claims for synthetic CFGs. |

## Traversal boundaries

Provenance.validate keeps its raw-unary reconstruction stopping rule and the
raw-span proof-first, then pointer/count ordering. Provenance.collect walks
stored product/case pointer paths, which is a different domain from evaluating
all operands. MirFlowVerification.containsLoad retains its existing narrower
provenance domain: transfers and freshly owned callable captures establish new
ownership, whose cleanup/availability owners verify it. The existing with-update
test caught that boundary during development; no forced delegation remains there.
Interface panic recognition remains phase-specific; ordinary children use the
canonical walk. MirTransforms preserves short-circuit native-thread/await
recognition, per-node work checks and the existing argument-before-callable
retirement work order.

Checked binary/reference-count operands were already present in the current
flow and provenance terminator walks; this PR removes their duplicate lists.
MirTransforms' native-thread walk now also sees checked failure bounds/distinct
operands. MirMaterialization.collectInvokes already delegates evaluated operands.
MirInitializationPlan contains a function ID and panic edge, not hidden MirValues;
MirFacts.terminatorFunctionTargetsWithCarrierIdentities already publishes its
initializer dependency. Neither owner needs a new implementation here.

SEM118 currently owns explicit-take assignment/with-update syntax restrictions.
It is not the consuming-pattern loan diagnostic: the source live-payload
neighbor rejects SEM202. The direct MIR shell gap is repaired without changing
source timing or claiming a new reachable SEM118 path.

## Execution and identity

Raw evidence is retained under
`F:/Buk-worktrees/borrow-structure-followup-001/.buk/reviews/borrow-structure-followup-001/`.
The initial Release build passed. The first twelve exact-base owner probes had
eight passing controls and four expected regression failures: empty-shell late
use and the three nested reconstruction forms. The two added payload controls
preserved heap acceptance and exposed inline late-use admission on the base;
both dead neighbors admitted. Earlier invalid fixture/header attempts are
preserved and are not counted as clearance.

The first focused candidate batch found one valid with-update rejection from
crossing the transfer boundary in containsLoad. The recognizer was restored
exactly to its base domain. Review then found stable-backing expansion of the
new shell access; the heap/inline and CodegenReady controls pin its correction.
The final focused batch passed **286/286**, including all 14 structure controls,
MIR verifier, argument authority, collection/iterator, architecture and
fact-producer gates. The allowlist
removes four entries/five catch-all sites and recategorizes canonical delegation;
no count, size allowance or scanner is widened.

One base whole run covers 3,216 inputs. Its new callable control initially used
a safe function that could not assert the missing raw extent: that exact result
is retained. A corrected unsafe-function input has an exact-base supplement
and accept42; the original safe shape is now an explicit SEM397 neighbor.
Two added inputs use the copied exact-base CLI compiler. The
[execution identity](execution-identity.json) and [evidence](evidence.json)
record each component's actual compiler/engine identity separately; the
composite snapshot's header describes its primary run only. The copied compiler
is authenticated by 204 PDB source checksums matching exact-base Git blobs, with
zero mismatches. Original historical oracles stay unchanged.

The final frozen candidate is `d4403bb23eef82faf5c6aa7b3a421a7ded1bcffd`,
tree `45b089fa8ecfc8e4f8dc79563e02d1827bf8fbfa`. The Release build, final
combined **6,333/6,333** tests (zero skipped), formatting, architecture and
46 architecture rejection self-controls passed. Ten tracked locks and generated
scalars are current. Final documentation and base-to-head diff checks accompany
publication; every executed compiler/test source and explicit final-filter hash
is preserved. The final truth check corrected the new test-affinity entry from
a name filter to the existing Slice=mir trait rule. This changes future affected
selection only; it does not change the already executed explicit filter.

The final [3,218-input verdict record](final-verdicts.json) has **3,084 ok,
60 unsupported, 41 known failures, 25 false rejections, seven wrong diagnostics
and one internal error**. Strict [store](comparison-store.json) (3,034 inputs),
[assigned](comparison-assigned.json) (nine) and [artifact](comparison-artifact.json)
(one) comparisons pass with zero differences or problems. The
[artifact record](artifact-verdicts.json) confirms producer sources unavailable,
consumer import reached and expected SEM202; it makes no runtime cleanup claim.
The [whole comparison](comparison-whole.json) has zero differences and explicitly
refuses qualification for the same 33 unresolved records. These expected whole
run/comparison exits are 1; other final stage exits are 0.

Three independent GPT-6.1 Sol XHIGH reports cover
[semantics](review-semantics.md), [architecture](review-architecture.md) and
[tests/outcomes](review-testing.md). The confirmed review blocker was shell
access expansion into transferred heap backing; its correction preserves the
direct shell conflict, stable payloads and authenticated CodegenReady boundary.
All three reports clear their assigned surfaces with no remaining confirmed
findings or optional notes. Exact report/standard hashes are in
[the tier-C attestation](review.json).

## Residual owners

The 32 historical disagreements and i18/no-Std CMP001 remain
BORROW-QUALIFICATION-001 work. Whole qualification must explicitly refuse them;
this slice adds no disposition or blanket mark. LNK006 stays owned by
CALLABLE-THUNK-LINK-001. New failure relations, Send design, affine precision,
nested storage, View-write APIs and stable escaping closures remain excluded.
Language/Std capability statuses and immutable verification reuse contracts
remain at their existing claims; this PR adds no capability or cached dependency.
No full suite, generated triples, S3 receipt or merge is part of this evidence.
