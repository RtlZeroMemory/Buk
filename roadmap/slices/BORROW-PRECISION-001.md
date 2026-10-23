# BORROW-PRECISION-001: Sprint 4, no avoidable false rejection

| Field | Value |
| --- | --- |
| Lane | C |
| Sprint | 4 of 5 in the [Final Borrow Checker plan](../borrow-final-plan.md) |
| Minimum review tier | C (language semantics, borrow relations, projection, ownership) |
| Pre-review | the T4.3 gate record (it is the evidence FN3 stage 2 cites) |
| Depends on | [BORROW-WITNESS-001](BORROW-WITNESS-001.md) landed |
| Unblocks | [BORROW-QUALIFY-001](BORROW-QUALIFY-001.md) |
| Decisions | BA11 (ratified 2026-09-28); FN2, FN3 stage 1 (ratified); FN3 stage 2 (owner checkpoint in this sprint); the three Sprint-1 T1.10 rows (owner) |
| Profile | stdlib-core |
| Status | code landed at `819d2461c` ([PR #85](https://github.com/RtlZeroMemory/Buk/pull/85); [BORROW-FINAL-INTEGRATION-001](BORROW-FINAL-INTEGRATION-001.md), one integration of Sprints 3-5; S3 stdlib-core passed); the exit gates and the Std-rewrite readiness rows stay open in the [dated record](../assessments/borrow-qualify-001/README.md); no qualification claimed |

Line numbers are those of `2d5e2a3b`; re-anchor by function name.

## Goal

Every programme-owned false rejection assigned to a retained member is
accepted, and every unsafe twin stays rejected. Ejected rows stay open and
block Sprint-5 qualification. Ratified-but-unimplemented BA11 is
implemented. Replace results follow the prior payload (FN2). Each
out-of-programme census row gets a REPAIR-versus-NEW verdict, and REPAIR rows
are repaired here. Boundary summaries join only for the classes the owner
ratifies at FN3 stage 2.

## Members (integrated onto `slice/borrow-precision-integration-001`)

| Member | Tasks / member specs |
| --- | --- |
| PLACES | [FIELD-STORE-LOAN-001](FIELD-STORE-LOAN-001.md), then [BORROW-PRECISION-SURVIVORS-001](BORROW-PRECISION-SURVIVORS-001.md) |
| RELATIONS | T4.1 (BA11), [REPLACE-RESULT-BACKING-001](REPLACE-RESULT-BACKING-001.md) (FN2), [RELATION-ANY-SOURCE-002](RELATION-ANY-SOURCE-002.md) (whole remainder, including MIR006) |
| OWNERSHIP | [EMPTY-CASE-EVIDENCE-001](EMPTY-CASE-EVIDENCE-001.md), [PARTIAL-MOVE-RECLAIM-001](PARTIAL-MOVE-RECLAIM-001.md), [FALLIBLE-TAKE-RECLAIM-001](FALLIBLE-TAKE-RECLAIM-001.md) (MIR057), [GENERIC-PANIC-EDGE-001](GENERIC-PANIC-EDGE-001.md) (MIR055) |
| RESIDUALS | T4.2, T4.5 (DIAG-003 item 12's invalidation-event inference) |
| JOINS | T4.3, the owner checkpoint, then T4.4. This member is ejectable without blocking the sprint |
| REPAIRS | T4.2 REPAIR rows routed out of RESIDUALS (coordinator ruling BP-R133): associated-relation forwarding, flow-sensitive `storesLocalAllocation`, temporary liveness, and the Instantiated generic-slot disagreements |
| CLOSEOUT-A | MIR internal errors on valid programs (BP-R169, BP-R173, BP-R177): MIR051/MIR061/MIR062/MIR070 rows, the TV-14 Selectable-closures precision row and the Sprint 2 carries `internal/var-holder-field-box-get-view-MIR070`, `internal/p17-map-collect-captured-claim-shadow-instantiated` and `internal-error/replace-return-explicit-contract-MIR062` |
| CLOSEOUT-B | Relation and backing facts (BP-R169, BP-R173, BP-R175): FR-04 to FR-06. Its writer also delivered the generic Replace template rule into BORROW-CORE-001 as TEMPLATE (BP-R187) |
| CLOSEOUT-C | Token residuals (BP-R173, BP-R176): allocator and Look claims retained through a token, referent-buffer backing, and tokens inside aggregates |
| CLOSEOUT-TRUST | Bounded `.bki` trust hardening and the trusted-signer structural rows (BP-R162, BP-R170) |

Integration order: PLACES, RELATIONS, OWNERSHIP, RESIDUALS, JOINS.

The closeout members (owner directive of 17 October 2026, BP-R167 to BP-R173) land with the
Sprints 3-5 integration (`slice/borrow-final-integration-001`), and REPAIR rows are repaired there,
not carried (BP-R167). BORROW-CORE-001's open REPAIR rows are re-owned to these members.

Every OWNERSHIP member that has a T1.10 decision row (PARTIAL-MOVE-RECLAIM-001,
FALLIBLE-TAKE-RECLAIM-001, GENERIC-PANIC-EDGE-001) and whose row is still
unratified when the sprint integrates is ejected (OR5); the other members land.
EMPTY-CASE-EVIDENCE-001 implements an existing ruling (ERA1 R2-10) and needs no
new row. An ejected member's rows stay programme-owned and open (they never
become residuals), and the member re-enters the next sprint's integration as
plan §8 states.

## Milestones

- **M1 (small recoveries):** PLACES, T4.1, REPLACE.
- **M2 (relations and ownership):** RELATION-ANY-SOURCE-002 and the OWNERSHIP
  members.
- **M3 (residual verdicts and event inference):** T4.2, T4.5.
- **M4 (joins):** T4.3, the FN3 stage-2 checkpoint, then T4.4.

## Tasks

### T4.1 BA11: Take inputs of bodyless slots read as transfer sources (C17)

- **WHERE.**
  - `CallableContract` completion and `admits` in `SemanticModel.fs` (Take maps
    to TransferSource at ~1934-1936, gated on `BorrowClassifier.Carries`);
  - `BodylessReading` in `BoundaryRelations.fs` (~1571-1596, which already
    reads a lone transfer source as `BackedBy`).
- **WHAT.** A published slot's completion admits the transfer reading for Take
  inputs, under BA11's three guards stated as invariants:
  1. the input's type can carry borrows;
  2. the result type can hold them;
  3. EL1's annotation requirement stays when several exclusive-capable sources
     exist. No reading is invented there.

  The `take self` receiver form is in scope. There is no new atom and no
  projection change: `BackedBy` already round-trips. Body checking still forbids
  returning a view of the Take input's own storage (~117-120).

  Rejected alternative: Take as a lending source. That contradicts BA1, because a
  lent result would let the caller write storage the result still views.
- **DONE WHEN.**
  - `fail/from-union-borrowed-case` becomes a run case.
  - The two `g10r-` neighbours flip from SEM356 to **SEM202 at the caller
    write**, not to run.
  - `From[Wrap]` returning a view of the input's own storage stays SEM351.
  - Each guard has a negative case: a writable result path with two or more
    EL1 exclusive-capable sources (`change` parameters, write tokens passed by
    Look, a Change environment, or a Take input transferring writable
    authority) keeps no reading without an annotation, and a non-carrying Take
    type gains no transfer. Take does not lend its own storage, but
    `TransferSource true` is exclusive-capable: pin a lone writable transfer
    positive and transfer-plus-lending and two-writable-transfer negatives.
  - Source-free consumers agree.
  - A forged descriptor claiming a transfer for a Look input is refused.
  - `language/borrowing.md` EL1 text gains the transfer source, and the BA11
    decision row is marked implemented.

### T4.2 REPAIR versus NEW for the out-of-programme census rows

- **WHAT.** For each residual candidate in plan §5, decide REPAIR (a defect in
  an existing mechanism) or NEW (a missing mechanism), with a pinned argument:
  - `g2b2/rr15b-*` and `rr15d-*`: generic `Pull` forwarding a conformance's
    associated item relation;
  - `g10b2/g10b2-overwritten-in-block-valid`: flow-sensitive
    `storesLocalAllocation`;
  - `g2b3/fr03-*` and `g1c/ie40-scope-fail-span-read-after`: caller-side failure
    relation;
  - the f09/FR08, i13/FR25 and rr23/PP-04 queue rows.

  REPAIR rows are repaired in this member, each with its unsafe twin. NEW rows
  stay residuals, each with an owner (an existing design-gated slice or decision
  row), a trigger and a Std-impact statement. RR-15's high Std impact is stated
  explicitly in the Sprint-5 assessment. A REPAIR that changes any published
  contract or `.bki` atom needs a ratified decision row, or goes through T4.3
  and FN3 stage 2.
- **DONE WHEN.** Every row has a verdict; the REPAIR rows are accepted; the
  census partition is updated.

### T4.3 The boundary-join gate (FN3 stage 1; C12, C13)

- **WHAT.** Re-derive the boundary-inference surface from code, replacing the
  truncated audit file S4:
  - descriptor canonicalisation, refinement (`refinesWith` ~603-608) and EL1,
    including its recursion cut (~1477-1478);
  - inference joins and SCC budgets;
  - every reduction-failure channel (SEM356/358/359/410);
  - unspecified-versus-independent in every `.bki` container.

  For each candidate class, build a specimen set:
  - a program rejected today, with its exact diagnostic;
  - a safety argument tied to `language/borrowing.md`;
  - the nearest unsafe twin;
  - the proposed summary and its `.bki` form;
  - a cross-package specimen for the opaque class (the public-prefix rule,
    `borrowing.md:101-103,165-166`).

  Then give a finiteness/decidability argument or a refutation. The candidates
  are:
  - split-atom refinement;
  - mixed shared/exclusive authority on one opaque path through a two-part
    public summary (worked example: `visible-pair` runs 43 while its opaque
    collapse is SEM410, and the twin `mixed-opaque-write` must stay SEM202);
  - the EL1 recursion-cut repair.
- **OUTPUT.** A gate record under `roadmap/assessments/borrow-precision-001/`
  that lists each class as PROVEN-FINITE, REFUTED or UNRESOLVED. Specimens land
  as corpus pins with today's verdicts. A draft FN3 stage-2 row names only the
  PROVEN-FINITE classes.
- **CHECKPOINT.** The gate record gets a Tier-C pre-review, then goes to the
  owner for FN3 stage 2. Stage 2 fixes irreversible public semantics, so it
  needs explicit ratification and never auto-ratifies.
- **DONE WHEN.** the gate record lists every candidate class with a verdict and specimens, its Tier-C pre-review is clear, and the draft FN3 stage-2 row is with the owner.

### T4.4 Joins for the ratified classes only

- **WHERE.** `RelationDescriptor` (`BoundaryRelations.fs`),
  `MirRelationInference`, `CallableContract` (`SemanticModel.fs`), and the
  projection codec.
- **WHAT.** Implement exactly the classes FN3 stage 2 ratified, with:
  - caller loaning;
  - `.bki` canonicalisation;
  - refusal of forged descriptors;
  - a `compiler-primitives.json` entry for any ratified atom.

  A joined summary never loans less than every joined branch requires.
  Unspecified never equals independent.
- **DONE WHEN.** For each ratified class:
  - the specimen runs natively;
  - its unsafe twin is rejected, both from source and source-free;
  - a forged joined descriptor is refused;
  - generic, capsule and callable forms agree;
  - failure and panic exits keep their verdicts.

  If the owner ratifies no class, or the checkpoint has not resolved when the
  rest of the sprint integrates, this member is struck or ejected and recorded.
  The sprint lands without it.

### T4.5 Invalidation-event inference (DIAG-003 item 12, DG2)

- **WHERE.** Boundary event authentication and body-bearing contract inference
  named by [DIAG-003 item 12](DIAG-003.md); no diagnostic-path inference.
- **WHAT.** Infer a parameter's invalidation event into its body-bearing
  contract under DG2. This task owns the verdict change formerly assigned to
  the diagnostics sprint; DIAG-003 retains the problem description only.
- **DONE WHEN.** `fail/diagnostics/undeclared-parameter-invalidation.buk` moves
  from SEM353 to an executed run case, with an unsafe caller twin rejected
  when it uses a loan after the inferred invalidation. Source and source-free
  callers agree, and stated contracts still authenticate their upper bounds.

## Member notes

- **PLACES.** FIELD-STORE-LOAN-001's acceptance holds, including its
  correction: `fail/box-take/assign-field-write` reports SEM202 at the later
  write. BORROW-PRECISION-SURVIVORS-001 follows it, and its parametric row holds
  only under the type-mention reading with both carve-outs (C15). The outlived
  twin stays rejected.
- **RELATIONS.** REPLACE-RESULT-BACKING-001 implements FN2's atom exactly as
  ratified. RELATION-ANY-SOURCE-002 closes its whole remainder, including the
  MIR006 internal error; its BA11 item is T4.1.
- **OWNERSHIP.** Each member implements its ratified Sprint-1 decision row.
  FALLIBLE-TAKE-RECLAIM-001 and GENERIC-PANIC-EDGE-001 close their MIR057 and
  MIR055 internal-error census rows.

## Out of scope

- A general lattice or principal-summary redesign (explicitly not promised).
- Path-sensitive branch correlation inside bodies.
- New atoms beyond FN2 and what FN3 stage 2 ratifies.
- Pending-Operation containment (BA15, deferred).

## Invariants

- Accepted programs stay accepted, except the named flips.
- Stated contracts remain upper bounds.
- Source and source-free readings are identical.
- Every flip has an unsafe twin that stays rejected.
- A newly accepted program without a canonical-semantics argument stops the
  sprint.

## Acceptance

- The census: retained members' programme-owned rows accepted; residual rows
  each with a NEW verdict, an owner and a trigger; shrinkage reported. Ejected
  rows stay visibly open with their next integration owner.
- Every retained member spec's own acceptance passes.
- The MIR006, MIR055 and MIR057 internal-error rows are closed, or their member
  is ejected and the row stays programme-owned and open; the member re-enters
  the next sprint's integration (plan §8).
- Source-free (`.bki`-only) consumers agree for every new reading.
- Failure, panic and suspension edges of every flipped shape keep their
  verdicts.

## Tests

- Corpus run/fail pairs per flip and per twin.
- `.bki`-only native cases in `BorrowRelationNativeTests.fs`.
- Raw descriptor tests in `BorrowRelationTests.fs`.
- Hostile descriptor tests in the `ProjectionHostileTests.fs` style.
- Matrix additions for new shapes.
- The members' own tests.
- A fuzz soak at landing (T2.14).

Commands: `test -Affected`, the corpus category, the matrix sample, then S3
stdlib-core.

## Metrics gates

- False-rejection census: retained members' programme-owned open rows = 0 at
  this sprint's landing. Publish the total open count including ejected rows;
  Sprint 5 cannot qualify until that total is 0.
- Accepted-program regressions = 0.
- Inference work within the gate table.

## Review plan

Final Tier-C review on three surfaces:
1. relation soundness (BA11, FN2, the joins), each against the exact ratified
   text;
2. ownership semantics (the OWNERSHIP members) against their ratified rows;
3. census honesty, covering the REPAIR/NEW verdicts and the twins.

Each reviewer traces one flip and one non-flip from decision text to verdict.

## Failure / split criteria

- **BA11 and refinement.** If BA11 requires relaxing the `refines` shape rules,
  stop T4.1 and record the counter-program. The relaxation belongs to T4.3's
  class list.
- **A member without consensus.** Any member that does not clear two rounds is
  ejected (OR5).
- **The joins kill rule.** The joins member's kill rule is its reason to exist.
  Do not soften it into best-effort widening.

## Std use

Std `From` conformances over borrowed payloads are BA11's first consumers.
Std's MutView token API is FN2's consumer. Opaque Std results with mixed
backing are the joins' consumers. Any stand-in found in `lib/` is listed here at
implementation time (SB8).

## Adoption list

None at planning time.

## Flagship use

None required.

## Documents and ledgers to update

- `language/borrowing.md` (EL1 transfer source, the FN2 atom, joined summaries
  per FN3);
- `language/ownership.md` (OWNERSHIP rows);
- `compiler/borrow-solver.md`;
- `status/language-capabilities.json` and `status/compiler-primitives.json`,
  with evidence;
- `development/decision-log.md` (BA11 and the member rows marked implemented);
- each member spec, marked landed.
