# BORROW-FOUNDATION-VERIFIERS-001: one owner for take retention; MIR090 as the Shadow/S3 gate (serial S6)

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (verifiers, projection, trust) |
| Depends on | Stage 0 landed (C6's B2 and, if L-8 merged it, C12's Shadow station); CATALOG K-1; VIEWED-STORAGE V-1 (the shared viewed-storage map MIR090 reads); GENERATOR G-3/G-5a (G-5b follows X-2) |
| Decisions | FOUNDATION-5, FOUNDATION-7 |
| Status | serial step S6 of [BORROW-FOUNDATION-001](BORROW-FOUNDATION-001.md); owner files `src/Buk.Mir/MirResultOrigins.fs`, `MirTakeRetention.fs`, `MirCallContracts.fs`, `src/Buk.Semantics/Binding/TakeRetention.fs`, `MirAdmission.fs`'s station table |

## Goal

Every published borrow contract is checked by a model that shares no inference code (audit [w2 §B3.2, H9](../assessments/borrow-audit-2026-10/findings/w2-architecture.md):
every re-derivation today re-runs `MirRelationInference`, so no mode can disagree and #15 passed every verifier),
and the one fact two layers derive differently today (take retention; the live MIR057 interaction) has one owner.

## Task cards

### X-1: take retention has one owner (FOUNDATION-5)
| Field | Value |
| --- | --- |
| Member / owner role | VERIFIERS / writer |
| Depends on | Stage 0 L-3 (the interaction removed) |
| Size | L |
| Review tier / surface | C / ownership dispositions and projection |
| Files and functions | `src/Buk.Mir/MirTakeRetention.fs` (the derivation becomes the producer of `{HandsBack; RetainedIn}`, published through `MirSummaryScheduler` into the contract table and projection-22), `src/Buk.Semantics/Binding/TakeRetention.fs` (deleted as a producer; its diagnostics that need the fact move to the MIR verifier, the BORROW-OWNERS-001 pattern that moved SEM356/SEM358/SEM359 to P6), `src/Buk.Semantics/Binding/FunctionSummaries.fs` (`analyzeTake*`), `src/Buk.Semantics/Hir/HirCallContracts.fs` (the hand-maintained mirror, its header lines 7-9), `src/Buk.Mir/MirCallContracts.fs` (`takeHandsBack` :236) collapse to one reading of the MIR fact; `MirContracts.fs` MIR057 becomes the import-side forged-summary check (BKI) and the consumer's self-check |

**Invariant.** The disposition of a fallible Take input (hands back, retained in a storage position, consumed) is
derived once from the MIR body and read everywhere; a stated or imported summary is a ceiling checked against
that derivation; no second walk computes it.

**Design.** MIR's derivation is already the reference (CO-R173). Make it the producer: the scheduler publishes it
with the relation contract; the binder-side users (SEM174, Committed, the carrier decisions) become MIR
verifier checks at SemanticGeneric with the same diagnostic ids and texts (re-pinned only where the location
moves); the three disposition copies read the published fact. Imports keep MIR057 as the forged-summary refusal.

**Acceptance cells.** `TakeRetentionTests`, `MustDropUseTests`, the `take-retention`, `fallible-take` and
`borrow-closeout-gates` corpus, the BB1 twins (`hands-back-carrier-false-discharged` stays rejected, the Committed
facts stay), `gates-c1-i01` and `a11-helper-first`, in both modes and both library modes; a forged
`handsBack=False` in a `.bki` is refused; the one-walk test (one derivation, every reader) in the gate. Zero moved
verdicts elsewhere (E-B with the C6 probe sets).

**Evidence.** E-A; E-B. **Stop conditions.** A binder diagnostic that cannot move to MIR without losing its
location (QUESTION with the case); a `.bki` format change beyond projection-22's existing field (one step,
CO-R98). **Done when.** `Binding/TakeRetention.fs` publishes nothing; one derivation; the gate names it.

### X-2: MIR090 as the Shadow/S3 gate with the token-write sink (FOUNDATION-7 as amended)
| Field | Value |
| --- | --- |
| Member / owner role | VERIFIERS / writer (C12's successor) |
| Depends on | V-1; G-3, G-5a; L-8's state (merged Shadow station, or the carried branch `53972e580`). G-5b (MIR090 seeds) follows this card |
| Size | L |
| Review tier / surface | C / independent verification |
| Files and functions | `src/Buk.Mir/MirResultOrigins.fs` (`evalValue` :539-642, `callRetentionEffects` :779-842, `valueEffects` :843-860, `transferInstruction` :875-897, `placeOf` :404), `src/Buk.Mir/MirAdmission.fs` (the `SemanticGeneric-result-contracts` station and its Production gate), `development/validation-policy.md` (the checks-Production-skips list), `compiler/trusted-base.md` (VC1 table), `tests/Buk.Tests/ResultContractVerifierTests.fs` |

**Invariant.** MIR090 recomputes, by an origin dataflow that calls no inference, recovery or loan-issue code,
every storage origin a body can make reachable at a return, fail or retention sink, including origins written
through a token into viewed storage, and fails when the published contract does not cover one; the catalog and the
viewed-storage map are shared data, never a third model (D-ARCH-7).

**Design.** (1) The token-write sink: a store through a token weak-updates every place the shared
`BorrowViewedStorage.viewedPlaces` returns for the token (read as data; MIR090 may compile after the module and
before inference: slot between V-1's module and `BorrowRecovery`), so an element write into a returned local
aggregate or a Change input is seen at the sink (the design's §2 promise, unimplemented today per W5). (2) `placeOf`
reads `BorrowPlaces`. (3) Steps 2 and 4 of C12's design with GENERATOR: the seeded suite (G-5b lands its
MIR090 seeds immediately after this card) and the forwarding-chain axis (G-3). (4) Step 5: MIR090 stays in
Shadow with the S3 `tests` step (shadow-assert, CORPUS1) as the gate; measure the Std numeric-policy mirWork
delta and record it — enabling Production is a new decision row with that measurement and zero untriaged
alarms over corpus, matrix store (all families), Std and dogfood as its evidence, never a default inside
this card. (5) Every alarm
is closed as a verifier precision rule with a pin or as a true inference defect (BLOCKED, census row); never an
exemption. (6) The C12 design's open question is ruled here: an imported-capsule template miss surfaces as MIR090
with provenance text, not as a BKI253 arm (absorption ledger A30).

**Acceptance cells.** Seeded (executed by G-5b, the next card): MIR090 fires on the #15 witnesses with inference's fix reverted in a test seam (G-5b
`DropForwardedProjection`), on #14's (`DropStorageBacking`), #12's (`StatedEmptyForUndescribed`) and #8/#13's
(`DropRetention`); it is NOT the detector for the #16-#22 class (re-check R2 F2: a seed in the shared viewed-storage
map is invisible to a reader of that map), so for `DropScannerArm`, `LastStoreWins`, `DropAggregateParts` and
`SingleExclusiveRoot` the suite asserts that the escape family and the `wrong-contract` judge fire and records
MIR090's silence; silent on the valid twins; zero
alarms on the Stage-0 corpus, the matrix store, Std and dogfood in Shadow; the `wrong-contract` judge and MIR090
agree on every generated cell (a disagreement is a finding, recorded). **Evidence.** E-B plus the Std shadow
run; the mirWork measurement under the gate protocol. **Stop conditions.** An alarm class that needs a shape
exemption (QUESTION); mirWork above the threshold (record, keep Shadow, propose the row). **Done when.** G13's
criterion holds and the decision row is applied.

### X-3: the P6 re-inference (MIR062) disposition
Owner: architect, then writer. With MIR090 covering result, fail, retention and token-write sinks, decide by
ruling whether `MirSummaryScheduler.verifyRederivationWithWork` and `BorrowExports`' re-inference stay as a cheap
self-consistency check (documented as such, not as independence: D-01's family) or retire; if kept, name the
modes they run in; if retired, delete (greenfield) with zero verdict moves. **Acceptance.** The decision row;
`trusted-base.md` and `borrow-solver.md` state which checks are independent of inference and which are
self-consistency. **Size** S-M.

### X-4: internal errors as masks
Owner: writer. For every internal error of the audit's inventory (IE-01..IE-16 in [defects](../assessments/borrow-audit-2026-10/findings/defects.md)):
its fix is on the Stage-0 tree (verify each with the W4 `ie*` witnesses); the valid program behind each gets a
`run` pin whose exit discriminates (the #3 lesson: removing an ICE exposed wrong code); every remaining ICE on a
valid program is a census row with an owner. **Acceptance.** Zero internal errors over corpus, matrix store, Std,
dogfood and the generated families on the S6 head; every former ICE pin has a run twin. **Size** M. **Review** B/C.

### X-5: the verifier mode table
Owner: writer. `compiler/trusted-base.md` §2's VC1 table and `development/validation-policy.md`'s
checks-Production-skips list state, per verifier (MIR057 consumer check, MIR061, MIR062 per X-3, MIR090, BKI253,
BKI255, MIR066/SEM125 adapters), which modes run it and whether it is independent of inference; `ModeParity`'s
sampled rotation (G-4) covers the generated families. **Size** S. **Review** C (controlling policy).

### X-6: delete the dead atoms (CONTRACT-2's code)
Owner: writer, after CONTRACT-2 is ratified. `RetainedUntil` and `GenerationBound` leave the algebra: the type and
its 23 sites in `src/Buk.Base/BoundaryRelations.fs`, the stated attributes in `src/Buk.Semantics/SignatureBinding.fs:354-361`
(`.RetainedBy`, `generation_bound` become located refusals, SEM201 family), the `.bki` decoder arms in
`src/Buk.Semantics/Projection/ProjectionEncoding.fs:329-333` (one relation-cohort format step, CO-R98, shared with
the one `.bki` format step this card shares with X-1/R-1/R-3/R-5 (each card states its step; sprint §4)), `src/Buk.Compiler/CanonicalFixes.fs:202,589`, `src/Buk.Compiler/MirSourceDiagnostics.fs`,
the `BorrowCalls`/`BorrowExports` arms that treat them as describing a result; the FFI treaty property
`retained-until` (`Ffi.fs`, `FfiTreaty.fs`) is a different thing and stays. **Acceptance.** No producer, decoder or
validator mentions them; an old `.bki` with one is refused with the format diagnostic; zero verdict moves (the
atoms were never produced); corpus and Std unchanged. **Size** M. **Review** C.

## Done when

G13 holds; take retention has one derivation and one reader set; the mode table is true; every ICE pin has a
valid run twin; the seeded suite's MIR090 seeds are detected.
