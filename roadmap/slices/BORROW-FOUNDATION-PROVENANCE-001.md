# BORROW-FOUNDATION-PROVENANCE-001: one owner for access, caller default, type-carry, environments and element backing (serial S4 P-1, S5 rest)

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C |
| Depends on | Stage 0 landed; CATALOG K-1/K-2; P-1 runs in S4 with VIEWED-STORAGE (callee-first access is soundness); the rest runs in S5 after VIEWED-STORAGE has landed; owns the sprint §4 file sequence (`MirSummaryScheduler.fs` with P-1 first, `BorrowRecovery.fs`, `MirRelationCatalog.fs`, `MirClosureEnvironments.fs`, `MirStoreRecovery.fs`, the reader edits of `MirRelationInference.fs`, `BorrowExports.fs`, `BorrowForwarding.fs`); an edit outside it is a QUESTION |
| Decisions | FOUNDATION-6 |
| Status | serial steps S4/S5 of [BORROW-FOUNDATION-001](BORROW-FOUNDATION-001.md) |

## Goal

Give the remaining multi-producer judgments one owner each (audit [w3](../assessments/borrow-audit-2026-10/findings/w3-fact-ownership.md):
Q2 caller default, Q3 access, Q6 element backing, Q9 type-carry predicates, Q11 closure walks, Q12 failure facts,
Q13 reaching definitions, Q14 described-result predicates), and remove the phase-order approximation behind #19
and CO-R172 by running a callee-first access phase before relation inference.

## Task cards

### P-1: a callee-first access phase before relations (FOUNDATION-6)
| Field | Value |
| --- | --- |
| Member / owner role | PROVENANCE / writer |
| Depends on | none |
| Size | M |
| Review tier / surface | C / summary scheduler phases |
| Files and functions | `src/Buk.Mir/MirSummaryScheduler.fs` (`inferAccess` (:1743 on main, :1879 on the integration; the P5 comment is :1318-1323) and the phase order; today P5 after P3, no fixed point), `src/Buk.Mir/BorrowCalls.fs` (`inferenceCall`'s `Access` field: `Some summary` for local callees once their access exists), `src/Buk.Mir/BorrowModel.fs` (`callWrites` reads the summary), `tests/Buk.Tests/ContractScheduleTests.fs`, `SummaryProductionTests.fs` |

**Invariant.** A callee's access summary exists before any caller's relation inference reads it; the access phase
reads parameter modes, token-copy paths, callable types' stated `AccessSummary` and the classifier's `BorrowShape`
(type facts), never a relation fact, so the order is well-founded without a cycle;
an absent summary (foreign, erased, bodyless) stays "written" (CO-R171).

**Design.** Run the access phase before P3 relation contracts; access is body-local, so no SCC order is needed (W2 B3.3;
re-check R2 F18: feasible today because it reads no relation fact). The design's "transitive narrowing through callee summaries" stays out of scope (a Change
pass stays a write) unless a ruling adds it; this card only moves the phase. CO-R172's REPAIR
`repair/local-callee-access-in-relation-phase` closes.

**Acceptance cells.** C1's r2 probe (same-package read-only token helper `PeekB(a: MutView[Pair], take t)`, local
array returned, scratch Box) runs 42 natively and under the oracle in both modes; every `tokenWriteFlows` cell
(#19 pins, rev-c1-5 b-set) unchanged; `ContractScheduleTests` work charges re-pinned once; a relation contract may change only where a local callee's
Look parameter stops reading as written (each such move recorded with its program; any other contract change is a
stop); `SummaryProductionTests` unchanged. **Evidence.** E-A; the
matrix sample. **Stop conditions.** Access needs a relation fact to be precise (cycle): keep the mode rule, record
the limit, QUESTION. **Done when.** The REPAIR row closes; the phase table in the solver doc is updated (CONTRACT C-3).

### P-2: one caller-default and one described-result predicate
Owner: writer. Verify on the Stage-0 tree that every reader (`MirRelationInference` :1223, `BorrowRecovery.callerDefaultFollows`,
`BorrowExports.callerDefaultBacks`, `MirContracts`, `MirFlowVerification`, the scheduler) reads
`MirRelationCatalog.callerDefaultSource`, including the C1 code merged in Stage 0 (C1 branched before C2's
unification); delete `undescribedIndependent` (`MirRelationInference.fs:1314`, the `Some []` = independent default,
W2 B3.2) in favor of the predicate or a located fail-closed answer; the three `describesResult` predicates
(`MirSummaryScheduler.describesResult`, `BorrowCalls.describesResult`, `BoundaryRelations.describesResult`) and
`BorrowRecovery.statesResultFact` become one question each with distinct names, and the `Owned` difference is
pinned by a test or removed (Q14). **Acceptance.** Zero moved verdicts; the BP-R193/G10B template family's pins
unchanged; `confref*` suites unchanged. **Size** M. **Review** C.

### P-3: type-carry predicates, one per meaning
Owner: writer (K-2 defines the three predicates; this card moves the readers). `BorrowRecovery.canCarryView`/`canCarryLoan`/`carriesBacking`
and the wrappers `BorrowExports.canCarryBorrow`, `BorrowForwarding.canCarryBorrow` (two bindings), `BorrowAccesses.canCarry`,
`MirSummaryScheduler.resultNeedsContract`, inference's `mayCarryRelation`/`callableOnly`/`viewFreeOwner` read the
three named predicates of the type-property catalog. **Acceptance.** Zero moved verdicts; the agreement test of
K-2 covers the three. **Size** S-M. **Review** C.

### P-4: one closure-environment walk
Owner: writer. `BorrowIssue.closureCaptureDependencies`/`captureDependencies`, `BorrowForwarding.closureSources`/
`forwardClosureSources`/`forwardInvokedCaptures`, `BorrowRecovery.graphEnvironments`/`changedCapturePlaces`,
`MirRelationInference.captureFlows`/`closureFlows`/`uncalledClosures` become readers of one owner (`BorrowEnvironments`
in `MirClosureEnvironments.fs` or a new file at its slot) that yields each capture's place, mode, backing and the
environment place; this is the carrier RESIDUALS R-1 (CO-R9 (b)) needs. **Invariant.** A callable value's
environment is one input of its invocation; every analysis reads its captures from one walk. **Acceptance.**
Zero moved verdicts; the C5 probe sets (rev-c5-1 r1-r3, 78 + the P3 pins) unchanged; #6/#11 pins stay rejected.
**Size** M. **Review** C. V-2 has landed before this card (S4); P-4 owns the `BorrowIssue.fs` capture readers in S5.

### P-5: one element-backing owner
Owner: writer. One element-storage reading for recovery (`BorrowRecovery.elementStorage` :1709, `derivedWriteSites`
:2176, `parameterElementsWritten` :2279, `recoverDerivedWrites` :3444), inference (the `elementStorage` reading at
:2504, through V-3's module) and `MirFacts.isElementAddress`/`elementStorage`/`lentArgumentStorage` (:2064-2324):
the `MirModel` element table (C1, construction and move-out) plus C4b's one derived-write scanner with its
`RetainedValue` sites, charged (the uncharged scan row `residual/derived-write-scan-uncharged-capacity`), with
EB(C)'s fail-closed rule (container backing when a derived view reaches an untracked alias). **Acceptance.**
Zero moved verdicts; the C1 matrix's EB rows (pv r01..r21, a02-a04, c02; nv n01-n06) as recorded; the capacity
rows (N=15, N=50 field stores through one token; 10 closures) within the ruled ceilings. **Size** M-L. **Review** C.

### P-6: one model of "what does this local hold"
Owner: writer. Inference's per-local join (`wholeStores` :1823, `joinedOrigin` :1958) reads `MirStoreRecovery`'s
reaching stores instead of its own flow-insensitive table (Q13; the #20 last-store-wins map was an inference-side
table). **Acceptance.** Zero moved verdicts; the G2a pins unchanged. **Size** M. **Review** C.

### P-7: failure facts on the one predicate
Owner: writer. `inferFailureFactsWithCatalogAndOwnerBacking`/`failurePayloadCall` and the caller reading
`BorrowRecovery.failureBacking` read `callerDefaultSource` (already on the Stage-0 tree by CO-R78; verify, pin a
divergence test); C4b's one landing per `(local, fallback)` stays. **Size** S.

## Done when

Q2, Q3, Q6, Q9, Q11, Q12, Q13 and Q14 of the audit's fact-ownership table each have one owner on the S5 head;
the CO-R172 REPAIR is closed by P-1; zero moved verdicts over E-B; the one-owner gate names each owner.
