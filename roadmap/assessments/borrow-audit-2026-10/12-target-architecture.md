# 12. Target checker architecture

Filled from W2 (module map, fail-open points), W3 (fact ownership), W7 (catalog) and the C1/C12 designs. The
plan's members implement it ([BORROW-FOUNDATION-001](../../slices/BORROW-FOUNDATION-001.md) §3).

## 1. Design goals (audit charter §3.E2; greenfield rules)

1. Exactly one producer per judgment; a question is answered by one module every analysis reads.
2. The shared viewed-storage and provenance analyses sit before inference, loans, exports and diagnostics in the
   dependency order, so none can carry a private model.
3. The catalogs (operation behavior, type properties) are data read by every analysis; no per-analysis match arms
   over IR forms for borrow purposes; an unlisted form is a compile error or a fail-closed refusal.
4. An independent verifier (MIR090) that shares the catalogs and the IR but none of the inference code gates every
   published contract.
5. Files split by mechanism as each owner lands (CO-R4 per mechanism), never once at the end.
6. Fail closed everywhere; never less permissive for implementation ease (plan §3).

## 2. Layering (fsproj order; today's slots in parentheses)

| Layer | Module(s) | Owns | Reads | Deletes or replaces |
| --- | --- | --- | --- | --- |
| 0 catalogs | `MirModel.valueClassification` extended (5), `BorrowTypeProperties` (new, before `MirParameterPassing` 8) | every operation's borrow behavior (contract §5); every type property (contract §6) | `MirModel` types | the eight hand lists; `MirOperationElements` as a second table; five `writeToken` definitions; three `canCarryBorrow` meanings under one name |
| 1 places | `BorrowPlaces` (17) | the one place algebra and value-to-place extraction | catalogs | the private walks in `MirRelationInference` (five), `MirFlowVerification.place`, `MirResultOrigins.placeOf` |
| 2 viewed storage and provenance | `BorrowViewedStorage` (new, after `BorrowCalls` 24, before `BorrowAffine` 25); the element-backing owner inside `BorrowRecovery` (26) and the `MirModel` element table; `BorrowEnvironments` (in `MirClosureEnvironments` 12 or beside it) | which places a value views (set-valued, fail-closed); backing and element backing EB(C); closure captures as one walk | layers 0-1, the call reader as an input | `MirRelationInference.elementWriteSources`/`elementRootOf`, `BorrowIssue.valueViews` family; the four closure walks; three element-storage readings |
| 3 access and inference | the access phase (callee-first, in `MirSummaryScheduler` 44 before P3), `MirRelationInference` (27, decomposed), `MirTakeRetention` (the one take-retention owner) | boundary facts from body judgments | layers 0-2 | `Access = None` for local callees; `undescribedIndependent`; the inference's own per-local join; the binder `TakeRetention` producer and the three disposition copies |
| 4 loans | `BorrowIssue` (28, after its split), `BorrowForwarding` (30), `BorrowAccesses` (32), `BorrowSolve` (33) | loans, forwarding, kills, conflicts | layers 0-3 | private viewed-storage, call-write and type-carry predicates |
| 5 export and verification | `BorrowExports` (31; MIR062 as self-consistency by ruling X-3), `MirResultOrigins` (MIR090, independent; slot after layer 2, before `BorrowRecovery`), the take-retention coverage check | contract admission | layers 0-2 and published contracts; MIR090 reads no layer-3/4 code | |
| 6 projection | `.bki` encode/decode, BKI202/BKI253/BKI255 | the trust boundary | layer 5 | |
| 7 diagnostics | `BorrowDiagnostics` (34), `explain` | located rejections | layers 0-5 | |

Phase numbering follows the design (`compiler/borrow-solver.md`): P3 relation contracts, P5 access contracts, P6
verification, P7 materialization, P8 projection; "P4 passing finalization" does not exist (coordinator decision 1).
The target moves the access phase before P3 for local callees (FOUNDATION-6).

## 3. Architecture decisions (proposed rows where public; otherwise the plan's rulings)

- **D-ARCH-1 (FOUNDATION-1 substance).** The viewed-storage owner is one module before inference (C1's design
  `c1-viewed-storage-unify.md`), read by the loan check with its repoint facts as explicit inputs and by inference
  flow-insensitively, fail closed. Interface: `viewedPlaces: ViewedStorageInputs -> PlaceProjection list -> MirValue
  -> Place list`; inputs are the type definitions, a definitions table built from the MIR body, a call reader and
  optional repoint facts.
- **D-ARCH-2 (FOUNDATION-5).** Take retention has one owner: MIR's derivation produces the fact; the binder-side
  diagnostics that need it move to the MIR verifier (the BORROW-OWNERS-001 pattern); MIR057 becomes the import-side
  forged-summary refusal and the consumer's self-check. The CO-R173 class is removed by construction.
- **D-ARCH-3 (X-3).** MIR062's re-inference is documented as self-consistency, not independence; it stays or
  retires by ruling once MIR090 covers its sinks.
- **D-ARCH-4 (FOUNDATION-3).** The operation catalog is exhaustive over `MirOperation` by F# match in one place and
  the only source of per-operation borrow behavior; an operator-name arm outside it fails the gate.
- **D-ARCH-5 (FOUNDATION-6).** A callee-first access phase runs before relation inference. Feasible without a
  cycle today because the access phase reads parameter modes, token-copy paths, callable types' stated
  `AccessSummary` and the classifier's `BorrowShape` (type facts), never a relation fact (W2 B3.3; re-check R2 F18);
  access is body-local, so no callee-first SCC order is needed: the phase simply runs before P3; it becomes a cycle
  only if access ever reads relations, which the design forbids.
- **D-ARCH-6.** The file split (CO-R4) is done per mechanism as each owner module lands, as pure moves with the
  pure-move verification, never once at the end.
- **D-ARCH-7 (FOUNDATION-7).** Where independence lives: MIR090's independence is its origin dataflow, which calls
  no inference, recovery or loan-issue code; the operation catalog and the one viewed-storage map are shared data,
  like `MirModel`'s types. MIR090 gains the token-write sink by reading the shared map, never by a third model of
  it. Honest residual (C12 design §2): a defect in the shared data or in lowering hides from every reader; the
  generated cells' runtime witnesses (native value twins, heap and stack oracles) remain the cover for that class. Stated plainly (re-check R2 F14): for the viewed-storage class MIR090 is not
  independent after unification; that class is covered by the one owner, the enumerated escape lattice with value
  twins and the `wrong-contract` judge; MIR090 is the independent gate for the forwarding, storage-backing, retention
  and stated-empty classes.
- **Stale reason, corrected.** The module map's deferral "needs `BorrowPlaces` moved above `MirRelationInference`"
  no longer holds on main: `BorrowPlaces` is slot 17, `MirRelationInference` slot 27, and the latter already calls
  `BorrowPlaces` at 10 sites (W2). The private walks remain because nobody replaced them. The one real order
  obstacle is `BorrowIssue` (28) after `MirRelationInference` (27), which is why `valueViews` could not be read by
  inference; hence the new module's slot.

## 4. Migration path (one evidence rule: zero moved verdicts outside the documented, pinned rejections of newly caught wrong code)

| Step | Member | Evidence |
| --- | --- | --- |
| 0 freeze the behavior: the full matrix snapshot, the corpus, every BP-R233 probe set and the audit witnesses on the Stage-0 tree are the reference verdict set | LANDING L-12, GENERATOR G-6 | the snapshot manifest |
| 1 catalogs as data with the exhaustiveness and agreement tests; readers unchanged | CATALOG K-1, K-2 | zero moves (E-A + sample) |
| 2 the generated families and the `wrong-contract` judge exist and are green on the frozen tree | GENERATOR G-1..G-4 | the families' counts; wrong-code 0 |
| 3 `BorrowViewedStorage` before inference; both readers moved; BorrowIssue split; `BorrowPlaces` the only walk | VIEWED-STORAGE V-1..V-4 | zero moves over step 0's set plus the escape family |
| 4 access before relations; one caller default; one predicate per type-carry meaning; one environment walk; one element-backing owner; one reaching-definitions model | PROVENANCE P-1..P-7 | zero moves; the CO-R172 REPAIR closes |
| 5 take retention one owner; MIR090 with the token-write sink, Production by criterion; MIR062 disposition | VERIFIERS X-1..X-3 | the seeded suite fires; zero alarms |
| 5b the dead atoms `RetainedUntil` and `GenerationBound` deleted from the algebra and `.bki` (CONTRACT-2; one format step, CO-R98) | VERIFIERS X-6 | the decoder refuses them; zero verdict moves |
| 6 the hand lists deleted with set-difference evidence; the gates' floors lowered | CATALOG K-3, GATES A-2, A-4 | each list's differing operations decided and probed |
| 7 the carried rows implemented on the foundation | RESIDUALS | each row's cells and twins; its generator cells |
| 8 per-mechanism pure-move splits; `inferFrom` decomposed | GATES A-3, A-5 | `--color-moved`, concatenation checks, snapshot identity |
| 9 the dated qualification | QUALIFY | G1-G15 executed |

## 5. What is deleted (greenfield)

The viewed-storage duplicates (`elementWriteSources`, the private `elementRootOf` walk, the `valueViews` family
inside `BorrowIssue`), the nine lists CATALOG K-3 names (the eight hand lists and the partition name lists, W7 §3), `undescribedIndependent`,
the three readings of the caller default where any survive, the duplicate `describesResult`/`statesResultFact`
predicates (one question each), the five `writeToken` definitions and the three meanings of `canCarryBorrow`
(one rule, named predicates), the four closure walks, the three element-storage readings, the private place walks
(`MirRelationInference` x5, `MirFlowVerification.place`, `MirResultOrigins.placeOf`), the binder `TakeRetention`
producer and the three disposition copies, the inference's own per-local origin join, `HirRelations.inferRetentions`
if still present, every `open:` allowlist entry in the core producers, and `RetainedUntil`/`GenerationBound` as
atoms (CONTRACT-2).

## 6. Risks

Precision loss when both readers move onto one model (measured with the valid halves first; a moved valid verdict
is fixed in the shared module); mirWork exactness and the GT gates when memoized shared analyses replace local
scans (charged, measured, ruled); merge conflicts with unlanded Stage-0 members (the migration starts after Stage
0 lands, and wave 2 runs in two file-disjoint halves, 2a and 2b); the binder-to-MIR move of take-retention diagnostics
changing locations (re-pinned where they move, never silently).
