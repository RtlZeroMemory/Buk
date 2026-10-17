# DIAG member design note (BORROW-WITNESS-001)

Owning functions (edits stay inside them):
- `MirSourceDiagnostics.fs`: `ruleDiagnosticsWith` (SEM350/351/352/397 texts, items 9-11),
  `conflictDiagnosticsWith` grouping and `conflictKey` (item 23 dedup, item 16 capture naming).
  WITNESS owns the rest of rendering (T3.2 spans, ordering) and `temporaryResultDiagnostic`.
- `BorrowDiagnostics.fs`: `sourcedRuleViolation` (new origins for items 9-11),
  `sourceOrigins` fallbacks (PLANNED-SITE, INLINE-ORIGIN 4). WITNESS owns `sourcedBorrowConflict`.
- `MirModel.fs`: new optional origin fields on `SourcedRuleViolation`; `MirRuleViolation` gains
  only producer facts the rule already computes (value local, failing call location).
- `MirLowering.fs`: source points for scope exits, `lowerCondition` terminators, `bindPattern`
  and inline-value origins (side table in the source points; no new locals/instructions).
- Binder recovery (`Binding.bindModuleCore`), `SemanticExplanations` + the `explain <code>`
  route in `Program.fs`, root-source failures (`CompilerSession`, `NativeBuild`,
  `CompilationHost`/`Service` re-read helpers deleted), `SemanticOperations` SVC011,
  qualifier resolution (D11), `FfiBindgen.explainMissingAuthority`, `Meta.fs` SEM325.

Data flow: producers (Relations/BorrowSolve, Provenance, CrossingRules, BorrowRecovery) emit
`MirRuleViolation`/`BorrowConflict` -> `BorrowDiagnostics` locates against SemanticGeneric
source points -> `MirSourceDiagnostics` renders. Diagnostics never feed admission: every change
here is rendering, source points or rule-to-text mapping, never a verdict.

Contracts needed from other members:
- WITNESS (T3.1): the extended `SourcedBorrowConflict` (loan identity, carrier chain, place
  projections). Item 23 dedup and item 16 capture naming key on it; until it lands I key on the
  existing fields and adapt at merge (integration order WITNESS, DIAG).
- WITNESS (T3.5): the related-span label DTO; DIAG adds no DTO fields.
- EXPLAIN: `explain <code>` vs `explain borrow` share the `explain` route in `Program.fs`;
  a code argument (`SEM\d{3}` etc.) is matched before subjects; EXPLAIN keeps `borrow`.
- SOLVER (Sprint 2 T2.3 tails, T2.6 located capacity failure): I render none of them.

Risks:
- Source-point additions move corpus positions (INLINE-ORIGIN measured 16 oracles): each move is
  listed old/new with its cause; the dedup rule is settled in the same commit.
- Binder recovery after syntax errors (item 1) can surface cascades; diagnostics depending on a
  broken region are suppressed by declaration, not by text.
- Shared files with WITNESS/EXPLAIN: conflicts resolved by the integration writer.

KILL plan: two failed approaches to one item stop it; it is carried with a REPAIR/NEW verdict and
the data. A position change outside the listed causes reverts that producer. Any verdict move on
the borrow-matrix sample or corpus stops the change (diagnostics never feed admission).

Evidence plan: per item a corpus case or focused F# test that fails before; focused selections in
Production and shadow-assert; corpus slices `fail/` + `run/` borrow dirs (heavy); borrow-matrix
sample with BP-R38 verdict report (expected zero moves); BUK_JOBS 1/2/8 parity on the changed
fixtures; `Slice=architecture`; `check`.
