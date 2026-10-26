# BORROW-FOUNDATION-CONTRACT-001: cement the borrow contract (serial S1, documents)

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (`language/`, `compiler/`, controlling policies) |
| Depends on | BORROW-FINISH-PLAN-001 landed (the draft [borrow contract](../../compiler/borrow-contract.md) and the audit findings) |
| Decisions | CONTRACT-1..CONTRACT-6 (CONTRACT-4/6 fail-closed defaults owner-directed; CONTRACT-1/2 ratified here only with explicit owner ratification, sprint §12), the amendment notes of D-15/D-17 |
| Status | serial step S1 of [BORROW-FOUNDATION-001](BORROW-FOUNDATION-001.md), before CATALOG and GENERATOR; its text is the review surface of every later member |

## Goal

Turn the draft contract into the normative owner of the type-system-to-borrow-checker boundary: every fact,
judgment and transfer rule stated once, every discrepancy of the audit's list resolved, the `language/` owners
aligned, and the process documents changed so a semantics change lands catalog and generator rows before checker
code and so reviewers judge against the contract.

## Task cards

### C-1: cement `compiler/borrow-contract.md`
| Field | Value |
| --- | --- |
| Member / owner role | CONTRACT / architect (writes), three reviewers |
| Depends on | none |
| Size | M |
| Review tier / surface | C / semantics (three surfaces: facts and summary semantics; transfer rules against the code of main and the Stage-0 tree; the soundness statement and trust assumptions) |
| Files and functions | `compiler/borrow-contract.md` |

**Invariant.** Every statement in the contract is either traceable to an owner document and a decision id or is
one of CONTRACT-1..6; no statement contradicts the Stage-0 code without a named task that changes the code.

**Design.** Resolve the routine D-items in place (D-01 contract states, D-02 retention targets with the CO-R9 text
or the narrowed predicate, D-04 after one `Box.Get` probe, D-06, D-08, D-14, D-16, D-22, D-23, D-24, D-25, D-26);
fill §2's rules where the audit left a bracket; add D-27 (the compiler-known `Mut()` iterator, CONTRACT-6) and D-28
(the FFI result default) from the re-check; mark the status cemented. CONTRACT-2's code (the deletion of the two
atoms and its `.bki` step) is VERIFIERS X-6; this member owns only the text. Rules stay provenance invariants: a
reviewer who finds a shape list in the contract blocks.

**Acceptance cells.** Each D-item has a resolution line and a pointer; each §2 rule names the catalog column it
reads; the W1 probe programs (`probes/W1/`, 32 programs) agree with the stated verdicts on the Stage-0 tree
(rerun natively and under the oracle: a disagreement is either a code task or a contract correction, recorded).

**Evidence commands.** `pwsh ./tools/buk.ps1 check`; the probe rerun through `probes/probe.ps1` against the
Stage-0 compiler. **Stop conditions.** A D-item whose resolution changes public semantics beyond CONTRACT-1..6:
new proposed row, continue. **Done when.** Three clear reviews; status cemented.

### C-2: the `language/` paragraphs
| Field | Value |
| --- | --- |
| Member / owner role | CONTRACT / architect (writes), three reviewers |
| Depends on | C-1 |
| Size | M |
| Review tier / surface | C / language owners |
| Files and functions | `language/borrowing.md` (the construct table as a normative section, CONTRACT-3; the loan-sources prose replaced; EL1's exclusive-capable set amended by BA11, D-15; TEMPLATE-RESULT1 amended by DEFER1, D-17; retention targets per D-02), `language/arrays.md` (the partition receiver rule: no partition of an rvalue, D-22), `language/iteration.md` (the `.ExclusivePartition` preset is refused until the proof exists, CONTRACT-4), `language/constitution.md` (the soundness promise (a)-(d), CONTRACT-1), `language/unsafe-ffi.md` (the raw-pointer carrier limit, D-14), `language/ownership.md` (defers to EL1 on callable result authority, D-16) |

**Invariant.** The `language/` owners state user-facing semantics once and point at the contract for the
checker-facing judgments; no sentence in `language/` enumerates MIR operations.

**Acceptance.** Every changed paragraph cites its decision id; `check` passes; the construct table's rows each
name a corpus pin that exists on the Stage-0 tree or a GENERATOR cell id; code cells executed, not prose only:
the `.ExclusivePartition` fail pin from LANDING L-4b is green and cited by the `iteration.md` paragraph, and
the D-27 two-live-`Next`-items cell is pinned with its CONTRACT-6 trusted verdict (documented as trusted with
an alarm, never as settled safe semantics). **Stop.** CONTRACT-1/CONTRACT-2 not explicitly ratified by the
owner: land the rest, keep those paragraphs proposed — nothing in this card auto-ratifies (sprint §12).
**Done when.** Three clear reviews.

### C-3: `compiler/borrow-solver.md` corrections
Owner: architect. The contract-states table (Verified and Explicit differ for callers; the `.bki` bit, D-01); the
atom list gains `FailureRelation` (D-25); the module map's deferral line is corrected (the fsproj reason is stale;
the real obstacle and the new `BorrowViewedStorage` slot are named); CO-R171/CO-R172 text (D-08); the phase table
states that "P4 passing finalization" does not exist and the access phase moves before relations (FOUNDATION-6).
**Size** S. **Review** C (one of C-1's surfaces may cover it).

### C-4: decision-log hygiene and the ledger row
Owner: architect. An index row for CALLER-DEFAULT1's prose section (D-11); index rows for every branch-only id
that landed in Stage 0 (CONFREF1-U, BA16b, TEMPLATE-PART1, CLOSEOUT-C6-RETENTION1, NESTED-TOKEN-RETENTION1,
CENV1/CENV2, PARITY-CEIL3; D-12); verify the CO-R import landed by BORROW-FINISH-PLAN-001 (every `CO-R*` cited
by a sprint card resolves to decision-log text on main; a dangling citation fails this card); amendment notes on EL1 and TEMPLATE-RESULT1; CONTRACT-5 for CO-R59a/CO-R96 (D-18);
`status/language-capabilities.json` `lang.borrow-core` downgraded from `validated` with the CLOSEOUT-002 census as
the blocker (D-05: an evidence-backed downgrade needs no new passing test, `truth` checks the shape). **Size** S.
**Review** A (ledger and log) unless the log row changes semantics (then C-1's surface).

### C-5: the process documents
Owner: architect. `development/agent-workflow.md`: the semantics-change checklist (contract §7) as a section the
lane executor contract points at; `development/slice-review-policy.md`: a borrow review names the contract sections
it checked and reports alignment with them (the "spec alignment" lens is defined as alignment with the contract);
`development/orchestration.md`: the FIXED definition of the sprint spec §5, the second-P1 recheck rule, and the
FOUNDATION-9 serial exemption recorded beside OR1 (the exemption is already applied by BORROW-FINISH-PLAN-001;
C-5 verifies the durable text matches the sprint as executed).
**Size** S. **Review** C (controlling policies). **Stop.** None.

## Done when

The contract's status is cemented, every `language/` paragraph landed with its ratified or proposed row, the
three process documents changed, `check` green, and the reviewers of every later serial step receive the contract as their surface.
