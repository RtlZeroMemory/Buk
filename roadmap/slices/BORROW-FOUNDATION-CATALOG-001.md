# BORROW-FOUNDATION-CATALOG-001: one operation catalog and one type-property catalog (serial S2 subset, S3 deletions, S6 completion)

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (MIR owners) |
| Depends on | Stage 0 landed (the catalog is built on the Stage-0 tree); the draft contract §5-§6 |
| Decisions | FOUNDATION-3 |
| Status | serial steps S2/S3/S7 of [BORROW-FOUNDATION-001](BORROW-FOUNDATION-001.md) §4 |

## Goal

Make `MirOperation.valueClassification` the single source of every operation's borrow behavior, with the columns
the eight hand-written operator lists encode today, and make every type property one definition with
cross-layer agreement tests; then delete the lists with set-difference evidence. Audit evidence:
[w7-catalog](../assessments/borrow-audit-2026-10/findings/w7-catalog.md) (117 operator cases classified once;
88 functions enumerate operator names and 6 consult the classifier; eight lists differ from it by 1-22 operations;
`writeToken` has five definitions and no agreement test), seed table
[w7-operation-catalog](../assessments/borrow-audit-2026-10/findings/w7-operation-catalog.md).

## Invariant (BP-R236)

An analysis asks the catalog what an operation does and the type-property catalog what a type is; it never
enumerates operator constructors or type kinds for a borrow or ownership fact.

## Task cards

### K-1: extend the operation record (data only)
| Field | Value |
| --- | --- |
| Member / owner role | CATALOG / writer |
| Depends on | none |
| Size | M |
| Review tier / surface | C / MIR model |
| Files and functions | `src/Buk.Mir/MirModel.fs` (`MirOperationClassification` :1235-1243, `classifyUnary` :1313, `binaryClassification` :1415, `valueClassification` :1530; C1's `MirOperationElements` tables if landed in Stage 0), `tests/Buk.Tests/` new `OperationCatalogTests.fs` with a `development/test-affinity.json` rule |

**Invariant (S2 subset).** Every operation yielding a MutView, a token or an element-view — the subset K-3's
lists and V-1's rules read, named exhaustively in the card's design note — has one record with every column of
the contract §5 filled; a *new* operation in that subset without a record fails `check`; a subset record with
an empty cell fails the catalog test. Operations outside the subset carry `undecided` under a counted budget
(the count is a gate floor, lowered per checkpoint under GATES A-4; the full 136-row exhaustive catalog is
K-7's exit in S6, G11 — the subset never claims it early). The iterator `Next` row is in the subset and names the CONTRACT-6 trust
(compiler-owned partition, alarm) explicitly.

**Design.** Add the columns `kind`, `preserves_place` (origin transparency: today's `PreservesPlace` plus the
`TransparentBorrow` extras `MirBoxGet`, `MirBoxGetMut`, `MirSharedGet`, `MirSpanFromRaw`, `MirMutableSpanFromRaw`,
`MirPointerNullable`, `MirAssumeNonNull`, each as a *decided* value with a note), `writes_through_token`,
`hands_back`, `stores_into` (today `payloadWrites` names only `MirViewReplace`), `element_effect` (merge C1's
`kindElements`/`terminatorElements` into the record; delete the second table), `consumes_operand`, `result_views`
(partition children as a set), `operand_is_storage_owner`. Add `operationOf: typeDefinitions -> MirValue ->
(operand, classification) option` that unwraps `MirInvokeSuccess` itself (the checked operations `MirSmallListSet`/
`Add`, `MirListReserve`, `MirBoxCreate`, `MirCheckedBinary` become first-class rows), so the seven callers that
unwrap by hand (`MirFacts.checkedPredecessorValue` at `BorrowArguments.fs:380`, `BorrowForwarding.fs:107`,
`BorrowIssue.fs:3465`, `BorrowRecovery.fs:2865,3127,3679`, `MirRelationInference.fs:1432`) and the seven that do
not can be made uniform in K-3. Readers unchanged in this card: zero verdict moves.

**Acceptance cells.** `OperationCatalogTests`: every subset operation has a record (reflection over the union
cases against the table, subset membership itself generated from the value's type/effect, not a hand list); no
subset cell is `Unknown`; the `undecided` count equals the recorded budget; the seed table's subset rows agree
with the code's rows column by column (a generated comparison, differences listed and each decided); a seeded
new subset operation without a row fails `check`. The borrow-matrix sample and the corpus shadow run show zero
moved verdicts (readers unchanged).

**Evidence commands.** E-A; the matrix sample once. **Stop conditions.** A subset column whose value is not
decidable from the owner documents: QUESTION (a subset row may not stay `undecided`); outside the subset,
record `undecided` inside the budget and continue. **Done when.** The test passes, zero moved verdicts.

### K-2: the type-property catalog with agreement tests
| Field | Value |
| --- | --- |
| Member / owner role | CATALOG / writer |
| Depends on | K-1 (serial) |
| Size | M |
| Review tier / surface | C / semantic type machinery |
| Files and functions | new `src/Buk.Base/BorrowTypeProperties.fs` (or `src/Buk.Mir/` if a MIR type view is needed; fsproj slot before `MirParameterPassing`; architecture-ledger entry); adapters in `src/Buk.Mir/MirFacts.fs` (`borrowReachableTypes`, `allocationBackedTypes`, `writeTokenHolderTypes`, `indirectWriteTypes`, `callableReachableTypes`, `retentionHolderTypes`, `heldPayloads`, `isViewDescriptor`, `mutablePlace`), `src/Buk.Mir/MirParameterPassing.fs` (`writeTokenDefinition`), `src/Buk.Mir/MirRelationCatalog.fs`, `src/Buk.Semantics/SemanticModel.fs` (`writeToken` :3336, `BorrowTypeView`), `src/Buk.Semantics/Hir/HirModel.fs` (`writeToken` :838, `writeAuthorityShape` :801), `src/Buk.Semantics/Hir/HirBorrowedFacts.fs` (:95, :131), `src/Buk.Semantics/Hir/HirTypes.fs` (`payloadViewTypes`, `structuralChildren`), `src/Buk.Semantics/OwnershipObligations.fs` (`writeAuthorityShape`), `tests/Buk.Tests/OwnershipAgreementTests.fs` |

**Invariant.** Each property of the contract §6 has one rule in one module; every layer's adapter feeds that
rule its type view (as `BodylessReading` already does), and an agreement test pins every adapter pair, not two of
seventeen.

**Design.** Start with the properties that have five or more definitions: write token, write authority, view
descriptor, can-carry-borrow (split into three named predicates: `carriesView`, `carriesLoan` (view or allocation),
`carriesBacking` (plus callable when backing-only); the name `canCarryBorrow` disappears), held payloads (one walk
over `BorrowTypeView` fed by binder, HIR and MIR). Keep `Copy`, MustDrop and storage-owner root as they are
(already one rule, pinned). Each adapter becomes a call into the one rule; the agreement test enumerates every
type definition of the corpus and Std and asserts binder = HIR = MIR for every property.

**Acceptance cells.** `OwnershipAgreementTests` extended: every §6 property, every layer pair, over the Std
packages and the corpus type definitions; zero disagreements. Zero moved verdicts (E-A plus the matrix sample).
The W7 observed set differences for type-based lists (`mutablePlace` omits `MirMutableSpanMut`/`MirBoxGetMut`;
`elementStorageCore` omits SmallList span producers) are decided in K-3, not here.

**Evidence.** E-A; the sample. **Stop.** Two layers disagree on a property for a Std type today: record the
program, decide the rule from the owner doc (QUESTION with the recommended value), fix the adapter that is wrong,
pin. **Done when.** The agreement test covers §6 and passes.

### K-3: delete the hand lists with set-difference evidence
| Field | Value |
| --- | --- |
| Member / owner role | CATALOG / writer |
| Depends on | K-1 |
| Size | L in total; per sub-task: (1) M, (2) M, (3) S, (4) M, (5) S, (6) M, (7) S, (9) S; landed in three batches [K-3.1 K-3.2], [K-3.3 K-3.4 K-3.5], [K-3.6 K-3.7 K-3.9] (sprint §4 budget) |
| Review tier / surface | C / inference and recovery |
| Files and functions | `src/Buk.Mir/MirRelationInference.fs` (`(|TransparentBorrow|_|)` :1414-1426, `storageView` :974-978, `derivedMode` :1696, `operandOrigin` :31-40 and the pointer-wrapper triples :1726-1734, :2833, :3040, `splitResult` :1642, `payloadObservation` :1197, the partition name lists :38, :1732, :2238), `src/Buk.Mir/BorrowRecovery.fs` (`elementStorageCore` :1737-1850, :2889-2890), `src/Buk.Mir/MirFacts.fs` (`mutablePlace` :1335-1339, `isElementAddress`/`elementStorage` :2064-2324), `src/Buk.Mir/BorrowIssue.fs` (`valueViews` override arms :478-492 and the partition fallback :493-499; `partitionSplitAt`/`partitionGetDisjointMut`/`partitionNext` :2050-2085 stay as issuance but read the catalog's `result_views`), `src/Buk.Mir/BorrowForwarding.fs` (:1810 partition names), `src/Buk.Mir/BorrowCalls.fs` (`compilerKnownLoanSource` :566-569) |

**Invariant.** After each sub-task, the list is gone and its readers consult one catalog column; every operation
on which the list and the catalog differed has a recorded decision (intended: a catalog column value with a pin;
gap: a fix with a regression that failed before) and a probe.

**Design.** For each list, in this order: (1) `TransparentBorrow` versus `preserves_place` (+7); (2) `storageView`
versus place-preserving loans and `operand_is_storage_owner` (-11, +3); (3) `derivedMode` versus shared
place-preserving loans (-4, +1); (4) `elementStorageCore` versus loan-creating operations (-22, +4 pointer
wrappers); (5) `mutablePlace` (-4, +1); (6) the four partition name lists versus `ExclusivePartitionUse` and
`result_views`; (7) the `payloadObservation`/recovery payload-read triple; (8) `valueViews` override arms —
not a K-3 landing: owned by V-2 in S4 (the K-3.x tokens are 1-7 and 9, eight sub-tasks in three batches); (9) `compilerKnownLoanSource`'s narrowing (a span element token borrows the
whole span: a precision decision, pinned). Each sub-task: regenerate the set difference with `probes/W7/w7gen.py`
(copied into `tests/` tooling or re-implemented as a test), write one probe per differing operation (an element
whose backing is a parameter's scoped region reaches the recovery or inference list without the store-side rule
firing first, the W7 note), run native and oracle on the pre-change tree, decide, replace the list, rerun.

**Acceptance cells.** Per sub-task: the differing operations' probes with recorded verdicts before and after;
zero moved verdicts elsewhere (E-B per batch, measured at each sub-task's commit; E-A per sub-task); the W7 inventory count of functions
enumerating operator names outside `MirModel.fs` drops by the list's functions (the K-4 gate's ratchet).

**Evidence.** E-A per sub-task; E-B per batch (matrix sample, corpus shadow, BP-R233 sets of C1/C2/FIX-1 and
the rev-c1-* probes). **Stop conditions.** A difference whose correct value is not derivable from the owner
documents (QUESTION with both verdicts and the probe); a sub-task that moves a verdict outside its differing set
(stop, do not widen). **Done when.** The nine lists are gone and the K-4 ratchet is at zero for these files.

### K-4: the operator-name gate rule
Owner: writer (GATES shares the file). `tests/Buk.Tests/FactProducerGateTests.fs` gains a scan: an arm naming a
`MirUnaryOperator`/`MirBinaryOperator` constructor outside `src/Buk.Mir/MirModel.fs` (and the catalog module if
split out) is a gate failure; the allowlist starts at the W7 inventory's 88 functions with their nesting paths and
only shrinks (K-3 lowers it; GATES A-2 drives it to zero). **Acceptance.** The gate fails on a seeded new arm (a
seeded-defect proof); the allowlist equals the inventory on the Stage-0 tree. **Size** S. **Review** A (gate
test) with the policy's "measurement tools and proven non-gate harness edits are A" clause; the coordinator may
raise it.

### K-5: the catalog is the document
Owner: writer. A test renders the code's catalog as the contract's §5 table shape and compares it with the
checked-in table (`roadmap/assessments/borrow-foundation-001/operation-catalog.md`, generated and committed by the
same tool); a drift fails `check`. The contract §5 links the generated table. **Size** S. **Review** A.

### K-6: the HIR side
Owner: writer. `src/Buk.Semantics/Hir/HirTokenReach.fs` (`step` :64-123: `binaryStep` reads only
`HirMutableSpanGetChecked`, `elementView` three fixed-array accesses), `HirCallContracts.ownerStep` (:107-162),
`Binding/FunctionSummaries.ownerStep` (:1456), `MirCallContracts.fs:708-710`: map HIR operations to the catalog rows
(one `HirOperation -> MirOperation` correspondence, or the HIR twin reads a HIR-side projection of the same table
with an agreement test), so the three `ownerStep` triplets collapse to one reading. K-6 is the HIR mapping
only; VERIFIERS X-1 (next in the serial order) deletes the disposition copies. **Size** M. **Review** C.

### K-7: catalog completion (the undecided budget to zero)
Owner: writer. Depends on K-6. Decide every operation K-1 left outside the subset: fill every column of the
contract §5 from the owner documents (an undecidable column is a QUESTION to CONTRACT, never a guess), drive
the `undecided` count to exactly zero, and remove the budget mechanism itself. **Acceptance.**
`OperationCatalogTests`: every union case has a record (reflection-generated), no cell is `Unknown` or
`undecided`; the seed table's 136 rows agree column by column; zero moved verdicts (readers unchanged).
**Evidence.** E-A + matrix sample. **Size** M. **Review** C.

## Done when

G11 holds on the S6 head (K-7 landed): every operator case has every column, no operator-name arm outside the
catalog (gate at zero for the K-3 files, ratchet for the rest), the eight lists deleted, the type-property
agreement test covers §6; zero moved verdicts outside the decided differences.
