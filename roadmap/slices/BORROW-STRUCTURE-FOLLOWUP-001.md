# BORROW-STRUCTURE-FOLLOWUP-001

Status: implemented in this PR; final evidence and independent review are
recorded in the [reconciliation](../assessments/borrow-structure-followup-001/README.md).
Lane C, within the existing G8 structural backlog. CS-15/26/28 have bounded
owner repairs; CS-18/19 retain documented distinct domains. No new public
semantics or whole-core qualification is claimed.

Read language/ownership.md, language/borrowing.md, compiler/borrow-solver.md,
the current immutable MIR fact/reuse owners and the
[owner-integrity reconciliation](../assessments/borrow-owner-integrity-001/README.md).
Reproduce each remaining concern against its actual base before changing code.

| Item | Concrete owning surface and completion boundary |
| --- | --- |
| CS-15 residual carrier predicates | Audit BorrowPlaces carrier paths and BorrowIssue.detachedScalar against canonical BorrowFacts.canCarryView/carriesBacking and the BorrowExports/BorrowForwarding/BorrowRecovery adapters. Preserve the difference between carrying a loan and carrying backing. Remove a duplicate only after proving the consumer domains equal; no general predicate sweep. needsCarrierGuard is already shared. |
| CS-18 generic parameter domains | MirFacts.typeParameters already owns the broad template/conformance/interface/method/Self set used by MirSummaryScheduler. Compare the narrower MirFacts.genericParameterTypes callers for computed Take under conformance/interface parameters. Pin an actual mismatch or document distinct phase obligations; do not union the sets blindly. |
| CS-19 call-authority places | MirFlowVerification.callAuthority.place still walks its own subset. Compare against BorrowAffine.argumentPlace/BorrowPlaces with fixed-array elements, nested passing forms and erased packs. MirFlowVerification mutablePlace and mutablePlaceOrScopedCallable already delegate to MirFacts; do not record those as remaining duplicate implementations. Preserve MIR033's phase facts and borrowing obligations. |
| CS-26 remaining traversals | Audit the named MirFlowVerification, Provenance, MirTransforms and MirMaterialization walkers, including checked operands and initializer-plan operands, against MirValue/MirInstruction/MirTerminator canonical traversal. MirCleanupVerification transfer-presence and may-exit walkers are already delegated. Only change a walker with demonstrated domain equivalence or a pinned omission. |
| CS-28 retirement access | At the base, BorrowAccesses.addInstructionAccesses recorded no MoveAccess for MirRetireLocal. The repair records the shell move while preserving transferred stable payload backing, including the authenticated CodegenReady form. Pin direct-MIR and source boundaries; preserve existing SEM118 and availability ownership. |

For each item, require a finite behavioral/negative/boundary matrix, canonical
owner repair, unchanged unrelated acceptance, and exact comparison evidence.
Any added immutable fact must enter the existing verification dependency/reuse
contract. Do not weaken scanners or broaden allowlists. New failure relations,
Send bounds, affine/item precision and nested storage remain outside this slice.
