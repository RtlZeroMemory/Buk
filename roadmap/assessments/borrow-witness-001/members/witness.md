# BORROW-WITNESS-001 member WITNESS: completion matrix

Member WITNESS of [BORROW-WITNESS-001](../../../slices/BORROW-WITNESS-001.md) (Sprint 3). Base
`ffe430cce`. Scope: T3.1–T3.5 (including DIAG-003 items 7 and 8), the soundness-bundle intake
(R3-1, the allocator naming nit, rev-c33-sound F-b), the census rows owned by WITNESS, and the
stack-scope oracle question. Design note: [witness-design.md](witness-design.md).

States: `open`, `done` (evidence named), `carried` (REPAIR/NEW verdict, owner), `obsolete`, `MERGE-BASE` (needs the integrated Sprint 2 tree; done after the coordinator's MERGE-BASE).

| Row | Item | State | Evidence / disposition |
| --- | --- | --- | --- |
| W1-1 | T3.1 `BorrowConflict` carries the loan identity and the full carrier chain (place projections) | done (fields) | 485b0b038: `BorrowConflict.ConflictLoan`, `Carriers`, `ActivatedLocation`; `Item` = carrier read at the witness use (`GeneratedAccesses.UseCarriers`, lazy). |
| W1-2 | T3.1 / DIAG-003 8: each distinct unwitnessed conflict is reported beside witnessed ones | done | 030ab1d71: `BorrowSolve.unwitnessedConflictPoints` replaces `conflicts.Count = 0`; unit test `an unwitnessed conflict is reported beside a witnessed one`. |
| W1-3 | T3.1 reservation conflicts are structured, not the coarse MIR061 text | done | BP-R98: child reservations (`reserveStructuredChild`) witnessed through Borrows; indexed reservations were already issues. Pinned by `a structured child's reservation is a witnessed conflict`. Spans of the reservation point are absent (synthetic planned points, DIAG PLANNED-SITE-ORIGIN-001); naming of the reserved capture is DIAG item 16. |
| W1-4 | T3.1 DONE: one witnessed + one unwitnessed conflict both reported; verdicts unchanged | done | `an unwitnessed conflict is reported beside a witnessed one` (WitnessDiagnosticTests, focused run WE-1); verdict moves: WE-2/WE-3. |
| W2-1 | T3.2 field-path place names | done | `BorrowConflictOrigins.SourcePath`/`ItemPath` from unique field names. |
| W2-2 | T3.2 issued, invalidated and last-use spans for every family; SEM349 shows the later use | done | temporary origin (BP-R108 six call sites), activation span, SEM349 later use (`LaterUseOrigin`). |
| W2-3 | T3.2 soundness facts separate from suggestions | done | facts note first, advice as `help:` notes, `no automatic fix:` note. |
| W2-4 | T3.2 total order with a message tiebreak | done | `Diagnostics.order` message tiebreak; test `diagnostic order is total`. |
| W2-5 | T3.2 DONE: snapshot corpus re-pinned, before/after diff reviewed line by line | done | cdcd2e8f9 by `witness-repin-goldens.py` from the attributed capture (fresh/fresh/retained identical); 9 snapshot families, diff reviewed and reported under BP-R38. |
| W3-1 | T3.3 advice derived from the case, not a per-kind template | done | advice per conflict kind (change/read/move/scope end/scratch/reservation/temporary). |
| W3-2 | T3.3 / C25 SEM354 names the actual temporary (the receiver whose result dies) | done | SEM354 names `Make(a.AsSpan())`. |
| W3-3 | T3.3 every snapshot advice string has an executed-repair test | done | tests/corpus/run/borrow-witness/: one executed repair per snapshot advice (9 cases, 42 or 7 natively). |
| W4-1 | T3.4 bind-the-temporary fix built from witness facts, applicability per candidate | done | CAN023 in `MirSourceDiagnostics.bindTemporaryFix`; `FixApplicability` per candidate; carried on `Diagnostic.Fixes` (BP-R99). |
| W4-2 | T3.4 ambiguous shapes (SEM202 A/B, C26) offer no fix and say why | done | SEM202 change conflicts: no fix, note says why (C26). |
| W4-3 | T3.4 DONE: every offered fix applies, recompiles and keeps its runtime result | done | `the bind-the-temporary fix names the receiver, applies and runs` (42). |
| W5-1 | T3.5 / DIAG-003 7: `SemanticDiagnosticV1` carries related labels and true severity | done | `SemanticRelatedV1` labels; `Diagnostics.severity` on both routes; CLI JSON `fixes`. |
| W5-2 | T3.5 DONE: DTO and CLI JSON parity test over the snapshot corpus | done | `the service DTO and the CLI JSON carry identical facts` over the re-pinned goldens. |
| WI-1 | R3-1: ThroughWriteToken top-level-token text states the source token's cause (n5) | done | ThroughWriteToken top-level arm states the held-token cause; BorrowDiagnosticTests rows for both corpus files. |
| WI-2 | R3-1 nit: an allocator source is named "allocator 'storage'" | done | `allocator 'storage'` (InKeyword declaration). |
| WI-3 | rev-c33-sound F-b: hand-back escape names the scratch region, not "storage" | carried (MERGE-BASE) | REPAIR, BP-R115: rev-c33-sound x1/x1c now stop at HIR054 (TOTAL-VERIFY census row); re-probe after MERGE-BASE. |
| WI-4 | stack-scope extension of the T1.4 oracle: QUESTION with a recommendation | done | BP-R121: NEW follow-up stub roadmap/slices/RUNTIME-ORACLE-STACK-001.md (lane H), roadmap lane H row. |
| WC-1 | census `diagnostic/scope-end-first-carrier-name` (SEM329 names the first carrier) | done | REPAIR adjudicated in census.json by `witness-census-repin.py` (e740195df); pinned by `a scope-end conflict names the holder live at the witness use`; openGap `current-execution-in-ledger` stays for the integrated ledger. |
| WC-2 | census `diagnostic/sf-default-body-application-unlocated` (Sprint 2 TOTAL-VERIFY row) | MERGE-BASE | Needs TOTAL-VERIFY's located default-body application from Sprint 2; done after `MERGE-BASE`. |
| WC-3 | census `integration-observation/BP-R55/x-field-wrong-diagnostic` (BP-R95: WITNESS) | re-owned | BP-R115: moved to PLACES (FIELD-STORE-LOAN-001); the SEM351 is rejectEscapingStores' field-store rule (safe twins also SEM351). |
| WC-4 | matrix `g1c/ie40-scope-fail-span-escape` wrong-diagnostic mark: repaired or adjudicated | re-owned | BP-R115: RESIDUALS owns the ie40 family (BP-R96); mark and header unchanged. |
| WE-1 | evidence: focused selections, Production and shadow-assert | done | b9e0b5958 (src identical to aea05897b): 251/251 Production `.buk/test-results/ee066848514a49aeb5b09234e56ffcb0`, 251/251 shadow-assert `3622c647271541889509cf694bbbc7ac` (BorrowDiagnostic 63, BorrowBaselineLedger 92, BorrowBaselineContract 45, WitnessDiagnostic 8, TryMarker 29, DiagnosticSelection 12, ReflectionText 2); CLI/explanation/numeric-policy batch on aea05897b 455/455 Production `33403af274eb4d46b3e9ee6e2d5ab6e5`, 455/455 shadow-assert `6a8fdd94b315410c92f56490398ed3e2` (CompilerCli 130, NumericPolicy 143, SemanticExplanation 101, BorrowBaselineProduction 32, others). |
| WE-2 | evidence: corpus slices of the touched owners (heavy) | done | Whole corpus once under shadow-assert (BP-R142): 5024/5024 `.buk/test-results/53f2dfab1998437591a62ee01e28cfba` (CorpusTests0-15 4992, CorpusHeader 27, BorrowMatrixSampleShard0-3 4, CompileHost 1). Diagnostic moves vs `ffe430cce` (BP-R38, verdicts unchanged): exclusive-subslice-overlap 4 -> 6 SEM202 (one per live holder), g9-rr02b-is-binding-twice-var-holder 5:x -> 3 at 15:1 (holder at the witness use), structured-child-returned-work-beside-capture (reservation reported once, DS1); captured against the ffe430cce-equivalent compiler 6383be76b (b9e0b5958 message). 13 new cases (borrow-witness run cases, second-arm twin). |
| WE-3 | evidence: borrow-matrix sample, verdict moves against `ffe430cce` (BP-R38) | done | BorrowMatrixSampleShard0-3 4/4 in the WE-2 run under shadow-assert; no verdict move. |
| WE-4 | evidence: BUK_JOBS 1/2/8 and fresh vs incremental diagnostic determinism | open | |
| WE-5 | evidence: census re-pin (BP-R77), `BorrowBaselineLedgerTests` | done | `witness-census-repin.py` (e740195df); BorrowBaselineLedgerTests 92/92 in both WE-1 runs. |
| WE-6 | evidence: `Slice=architecture`, `check` | open | |
| WD-1 | docs: `compiler/diagnostics.md`, `language/borrowing.md` examples, ledger rows | done | `compiler/diagnostics.md` rule-family rows and the fix-it paragraph (e740195df); `language/borrowing.md` shows no diagnostic text, so nothing moves; no capability state changes in this member (evidence state moves at BORROW-QUALIFY-001). |

Follow-up (BP-R99): migrate CAN022 (label parsing in `CanonicalFixes.rejectedSourceFixes`) onto `Diagnostic.Fixes`; not in this member's scope.
