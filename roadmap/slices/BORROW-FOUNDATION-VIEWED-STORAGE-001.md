# BORROW-FOUNDATION-VIEWED-STORAGE-001: one owner of "which storage does this value view" (serial S4)

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow semantics; the loan check) |
| Depends on | Stage 0 landed (C1's CO-R174 scanner merged); CATALOG K-1 (the operation record's columns); GENERATOR G-1/G-2 (the escape family and the `wrong-contract` judge, which verify this member) |
| Decisions | FOUNDATION-1 (placement), CO-R176 (substance), CO-R175 superseded |
| Status | serial step S4 of [BORROW-FOUNDATION-001](BORROW-FOUNDATION-001.md); the critical path of the sprint |

## Goal

Build `BorrowViewedStorage`, the one module that answers which places a view, token, token-holding aggregate or
call result views at a path, and move every reader onto it: the loan check (`BorrowIssue.valueViews` family),
relation inference (`elementWriteSources`/`elementRootOf`), the exports and diagnostics that read either, and MIR090
(VERIFIERS X-2). Make `BorrowPlaces` the only place walk. Design: C1's
`roadmap/assessments/borrow-closeout-002/designs/c1-viewed-storage-unify.md` (on the Stage-0 tree), extended by
the contract §2 (R1-R11) and the architecture decision D-ARCH-7
([target architecture](../assessments/borrow-audit-2026-10/12-target-architecture.md)). Audit evidence: [w3 Q1, Q8, Q10, Q13](../assessments/borrow-audit-2026-10/findings/w3-fact-ownership.md),
[w2 B1/B3](../assessments/borrow-audit-2026-10/findings/w2-architecture.md).

## Invariant

One function answers which places a value views at a path; every borrow reader derives its answer from it, so a
new shape is handled once for all or rejected once for all; the answer is set-valued over every reaching
definition and aggregate part, follows the catalog's classification for every operation, and fails closed on an
unnamed write token.

## Task cards

### V-1: `BorrowViewedStorage.fs`
| Field | Value |
| --- | --- |
| Member / owner role | VIEWED-STORAGE / writer |
| Depends on | K-1 |
| Size | L |
| Review tier / surface | C / viewed storage (the new module alone, against the contract §2) |
| Files and functions | new `src/Buk.Mir/BorrowViewedStorage.fs` at fsproj slot after `BorrowCalls` (24) and before `BorrowAffine` (25): `viewedPlaces: ViewedStorageInputs -> PlaceProjection list -> MirValue -> Place list`, `ViewedStorageInputs` (type definitions and fixed arrays; a definitions table of each local's whole stores and field stores at a path, built from the MIR body alone; a call reader: `resolveCall` for inference, `resolvedCall` for the loan check; optional repoint facts: affine `Ineligible` and token retentions, empty in inference), maintainer header, `status/compiler-architecture.json` entry, `tests/Buk.Tests/ViewedStorageTests.fs` with an affinity rule |

**Design.** The rules are the contract's: R1 place, R2 view-create (catalog `creates_loan` with a place-preserving
operand), R3 partition (`result_views = set`), R4 project, R5 construct (`BorrowForms.constructedParts`), R6 pass
and transfer, R7 payload-preserving (`preserves_place`), R8 consuming iteration, R9 calls (`ExclusiveBorrow` sources
viewed, `BackedBy` sources continued), R10 unnamed token UNRESOLVED, R11 set union over every reaching definition.
Memoized per inputs; work charged to `checkWork` (mirWork stays exact unless a ruling changes it). No reader is
moved in this card. Three items the C1 note leaves open are settled by the architect in the design note before
this card starts (re-check R2 F6): the result carries a tag (`Views of Place | DerivedFrom of LocalId`) so
inference's fixed point keeps its derivation edges; `payloadTypeAt` and `unboxedType` move from
`BorrowRecovery.fs:1173-1180` (slot 26) to `BorrowPlaces` (type helpers, slot 17); one call-reader record
(`ViewedCallFacts`: signature, result relations, arguments, transfers) is built by `BorrowCalls.resolvedCall` for the
loan check and from `InferenceCallFacts` for inference; the repoint facts (`Affine.Ineligible`, whose type
`AffineScope` is in `BorrowModel`, `tokenRetentions`, `writeTokenPaths`) are inputs.

**Acceptance cells.** Unit tests per rule over hand-built MIR (one per R-rule, plus the catch-all-free
exhaustiveness: the module matches `operationOf`'s classification, never an operator constructor); the W3 and
W2 witness programs as a parity check: for each of a01, a02, a07, a10, a11, b00, b04, c06, p01, p02b, p20 the
module's answer equals `valueViews`'s answer on the loan side and the set-valued scanner's on the inference side
(a test that runs both old readers and the new module and asserts equality on the Stage-0 corpus of C1 pins).

**Evidence.** E-A. **Stop conditions.** A rule needs a fact the inputs record cannot carry without reading a
later module (fsproj order): QUESTION with the dependency; never move the module after inference. **Done when.**
Tests green, parity equal on every C1 pin.

### V-2: the loan check reads it (BorrowIssue split)
| Field | Value |
| --- | --- |
| Member / owner role | VIEWED-STORAGE / writer |
| Depends on | V-1 |
| Size | L (the highest-risk loan-check edit of the sprint) |
| Review tier / surface | C / loan issue |
| Files and functions | `src/Buk.Mir/BorrowIssue.fs` (`valueViews`, `viewed`, `viewedSteps`, `viewedAliases`, `standingPlace`, `transferredViews`, `callSteps`, `partitionOperand`, `collapsedPlace` leave; `viewedSteps`/`viewedAliases` keep their memo and walk the returned places; `viewedPlace`, `elementStoreOwners`, `writeTokenRetentions`, `heldTokenPlace` read the module), the BorrowIssue split (CO-R4/CO-R55: `BorrowIssue` loses the viewed-storage family; a second pure-move split by GATES A-5 later), `src/Buk.Mir/BorrowForwarding.fs` (5 reader sites) and `src/Buk.Mir/BorrowAccesses.fs` (3), the external readers of `viewedPlace`/`viewedAliases`/`elementStoreOwners` (re-check R2 F5: `BorrowExports.fs` and `BorrowDiagnostics.fs` have none) |

**Design.** (This card owns CATALOG K-3's former sub-task 8: the `valueViews` deletion happens here, once.)
Replace `valueViews` by `viewedPlaces` with the origin-facts inputs (place definitions from
`BorrowOriginFacts`, the repoint facts as explicit inputs). Measure the valid halves first: run the escape family's
`accept` cells, the corpus run cases and the matrix store's valid programs before touching unsafe cells; a moved
valid verdict is a unification defect fixed in the shared module, never a reader-side exception.

**Acceptance cells.** Zero moved verdicts over: the full borrow-matrix snapshot against the Stage-0 tree, the corpus
(shadow and Production), the BP-R233 sets rev-c1-1..rev-c1-5 (169 + 139 + 118 + 38 + 56 + 9 twins; rev-c1-1..3 live under
`F:/Buk/.buk/orchestration/borrow-closeout-002/archive/review-probes/<name>/.buk/rev/`, rev-c1-4/5 under the same archive path (`rev-c1-4/.buk/rev/`, `rev-c1-5/.buk/rev/`, copied from the live review
worktrees on 25 October 2026); all pinned by GENERATOR G-6), the C78 p12
set, the escape family (`escape:full`), the #16-#22 pins and every other Stage-0 pin; `wrong-contract` count zero;
mirWork within the ruled bound.

**Evidence.** E-B with the full matrix snapshot; `explain borrow` goldens re-captured only for classified moves.
**Stop conditions.** Any moved verdict the shared module cannot absorb without a shape list; a precision loss on a
valid half (QUESTION with the program and both verdicts). **Done when.** `valueViews` is deleted; one reader.

### V-3: inference reads it
Owner: writer. `src/Buk.Mir/MirRelationInference.fs`: `elementRootOf` becomes `Place.Root` of `viewedPlaces [] value`
per store with the set union and fixed point it has; `elementWriteSources` is deleted (greenfield); `tokenWriteFlows`
and `payloadFlows`/`changeWriteFlows` yield one flow per returned root. Inference stays flow-insensitive and
fails closed (no repoint facts). **Acceptance.** As V-2's cells, plus the inference-side witnesses: `PutS`'s
contract names both parameters (W3's explain output) on a01/a02/a11/n1; the `wrong-contract` judge reports zero
on the escape family. **Size** M. **Review** C.

### V-4: `BorrowPlaces` is the only place walk
Owner: writer. Replace `MirRelationInference`'s private walks (`rootLocal` :81, the element root walk, `callValues`
:369, `mayChangeLocal` :646, `retentionInputsAt` :734, `inferFrom/place` :1449) and `MirFlowVerification.callAuthority/place`
(:402; 0 `BorrowPlaces` uses today) by `BorrowPlaces.place`/`placeWith`; MIR090's `placeOf` is VERIFIERS X-2's
(coordinate). The module map's "deferred" line closes (CONTRACT C-3 edits the text). **Acceptance.** Zero moved
verdicts (E-B); `MirFlowVerification`'s MIR033 pins unchanged. **Size** M. **Review** C.

### V-5: the unification evidence and the mirWork measurement
Owner: writer. One record in the member matrix: every probe set's before/after table (zero moves), the full
snapshot comparison, the escape family's counts, the `wrong-contract` count, mirWork on the Std numeric-policy
workload against the Stage-0 tree (the ruled bound: exact; a change needs a decision row), the GT gate rows that
touch inference. **Size** S.

## Done when

`BorrowViewedStorage` is the one reader of viewed storage for the loan check, inference, exports, diagnostics and
(with X-2) MIR090; `valueViews` and `elementWriteSources` are deleted; `BorrowPlaces` is the only place walk; zero
moved verdicts over the named sets; the one-owner gate (GATES A-1) names the module and passes.
