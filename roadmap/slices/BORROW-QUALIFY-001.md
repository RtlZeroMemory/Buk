# BORROW-QUALIFY-001: Sprint 5, parity, trust inventory and the dated qualification

| Field | Value |
| --- | --- |
| Lane | C |
| Sprint | 5 of 5 in the [Final Borrow Checker plan](../borrow-final-plan.md) |
| Minimum review tier | C (verifier and trust base, publication evidence) |
| Depends on | [BORROW-PRECISION-001](BORROW-PRECISION-001.md) landed |
| Unblocks | the Std rewrite, which builds on the qualified checker (owner order, FN1) |
| Decisions | FN1, FN6, FN7 (ratified) |
| Profile | stdlib-core (plus the recorded full parity run and qualifying fuzz soak) |
| Status | queued (sprint of the accepted [Final Borrow Checker plan](../borrow-final-plan.md)) |

## Goal

Prove mechanically that source and source-free compilation agree on borrow
verdicts over a named subset. Prove that forged inputs fail closed across the
whole primitive inventory. Inventory the trusted code base in one place. Then
record, on one dated tree, that every exit gate of the plan holds, with a
bounded qualification that replaces BORROW-QUALIFICATION-001's assessment.

## Milestones

- **M1 (parity and forgery):** T5.1–T5.3.
- **M2 (trust inventory):** T5.4.
- **M3 (qualification):** T5.5–T5.6.

## Tasks

### T5.1 Source-free parity oracle (exit gate 5)

- **WHERE.** A new parity test class (with a test-affinity rule). It reuses the
  matrix twin machinery's source-free route, not a second pipeline.
- **WHAT.**
  - The oracle compiles every case of its **named subset** from source and from
    `.bki` only, and requires identical verdicts and diagnostic IDs. The subset
    is every library-shaped corpus case plus every cross-package matrix pair.
  - The subset definition and its count are published.
  - The full run is recorded as qualification evidence. S3 runs a sampled form,
    and that form and its cost ceiling are fixed in this spec at assignment, not
    chosen at landing.
- **DONE WHEN.** The oracle is green, and a deliberately introduced source-only
  fact (a test fixture) is caught as a negative control.

### T5.2 Forgery breadth

- **WHAT.** Every borrow-relevant primitive family in
  `status/compiler-primitives.json` gets per-identity forged HIR, MIR and
  descriptor tests, not representative samples. A family may instead carry a
  cannot-forge argument, but only where a decision-log row ratifies it.
  - Forgery entries go through the `tryAdmit*Unchecked` probes.
  - CodegenReady fingerprint equality does not count as verifier evidence.
  - Each `.bki` mutation names the structural or authentication invariant it
    violates and is paired with its genuine twin's native run. Those invariant
    violations must be refused; the genuine twin must still run and still
    reject its violation. A well-formed change to a producer-trusted conclusion
    is not universally detectable by the consumer (FN7); record that trust
    boundary rather than require a new consumer proof.
- **DONE WHEN.** Families without evidence = 0, and the count of ratified
  cannot-forge rows is published.

### T5.3 `Disjoint` evidence (FN7)

- **WHAT.** `Disjoint` stays producer-trusted, as documented
  (`borrowing.md:247-248`, and `:307-309` on stable exported conclusions).
  Pin two cases:
  - **positive:** a source-deleted SplitBoth case. Both results are published
    from the same source place with `disjoint(result.Left, result.Right)`, and it
    must stay accepted source-free;
  - **negative:** an overlapping-result producer that must be refused by
    producer-side authentication (`BorrowExports.disjointAuthenticated`).

  No consumer-side place check is added. Any future consumer evidence design
  needs its own research gate and decision.
- **DONE WHEN.** Both cases pass, and the trust-boundary text in
  `language/borrowing.md` cites them.

### T5.4 Trusted-base inventory

- **WHERE.** A new document under `compiler/`.
- **WHAT.** List the trusted code base:
  - the three admission owners (HIR, MIR, projection);
  - Production's post-SemanticGeneric transforms (VC1);
  - the authority roots (`FfiBindgen` DPAPI/HMAC, the ephemeral RSA host key,
    the library-cache `reseal` path);
  - the platform;
  - the Production, Paranoid and Shadow contract.

  This task must choose a **disposition** for `MirCallContracts`' re-solve,
  which is the MIR half of VERIFY-CONSOLIDATE-001 item 4 (FN6): remove it, or
  accept it with this inventory as its record. Any Production-only trust the
  inventory cannot justify becomes a named follow-up slice.
- **DONE WHEN.** The inventory is reviewed against `Get-ReviewTier`'s C paths,
  with no trusted owner missing from both lists without a note.

### T5.5 Qualifying fuzz soak

- **WHAT.** Run each T2.14 target to its gate-table case and time budgets under
  the memory-error oracle, as a recorded manual run (command, tree, budget,
  counts).
- **DONE WHEN.** There are 0 unresolved crashes, and every minimised finding has
  landed as a regression.

### T5.6 Gate record, dated assessment and truth reconciliation

- **WHERE.** `roadmap/assessments/borrow-qualify-001/`.
- **WHAT.**
  - **Gate record.** Each exit gate of the plan (§2) names the executed
    artefact on this tree (TRX, receipt, soak log, benchmark output, census
    ledger). No gate is satisfied by a summary another sprint wrote.
  - **Dated assessment.** It replaces, and does not extend,
    BORROW-QUALIFICATION-001's assessment, keeping its evidence conventions so
    the two are comparable. It records:
    - the supported scope, stated exactly;
    - the residuals, each with its REPAIR/NEW verdict, owner and trigger;
    - the deferred facilities (BA15 pending Abandon, stable escaping closures,
      Arena/Pool, ExclusivePartition publication, generators), each with its
      trigger;
    - failed executions, preserved.
  - **Std-rewrite readiness.** For each borrow facility the Std rewrite relies
    on, the assessment says whether it is qualified. Examples are place lending,
    views as places, owner indexing and generic iterator item relations.
  - **BA15 premise.** At this tree, either no genuinely pending Operation
    facility exists (evidenced), or BA15's rejecting counterpart runs. A
    qualification over an unenforced ratified safety law does not issue.
  - **Truth reconciliation.**
    - The remaining decision statuses are set.
    - `status/language-capabilities.json` rows are updated only with executed
      evidence IDs from the sprints' own S3 runs.
    - BORROW-QUALIFICATION-001 is marked superseded.
    - CONTEXT and the roadmap record programme completion and hand the order to
      the Std rewrite.
- **DONE WHEN.** All plan exit gates are evidenced on one commit, and the
  residual register and the live census ledger agree (the Sprint-1 ledger test).

## Out of scope

- Distribution signing and the hostile-`.bki` threat model (DIST-001
  territory).
- Changing VC1, unless the inventory produces a reproduction; then this sprint
  stops and returns to the owner.
- New semantic fixes are implemented by their owning member or a dedicated
  slice before qualification. Previously ejected members re-enter this
  integration under plan §8. Soundness, internal-error and precision REPAIR
  rows remain programme-owned and block qualification until closed. Only a
  precision NEW-mechanism row may become a residual, with its argued verdict,
  owner, trigger and Std impact; no repair is deferred by relabelling it.

## Invariants

- No verifier is weakened to make parity pass. A divergence is a bug in a
  producer or a verifier, fixed at its owner or split out.
- Designed, implemented and evidenced stay distinct.
- A failed or missing run is recorded as failed, never relabelled.

## Acceptance

- Parity oracle green over its named subset, with the negative control caught.
- Forgery evidence for every primitive family, or a ratified cannot-forge row.
- The FN7 pins pass.
- The TCB inventory is reviewed, with the `MirCallContracts` disposition made.
- The qualifying soak meets its budgets.
- Every plan exit gate is evidenced on this slice's tree, with authentic S3.
- The residual register and the live store agree.
- No capability row claims more than its named tests executed.

## Tests

The new parity class; forgery tests beside `ProjectionHostileTests.fs` and
`MirBorrowTests.fs`; the recorded full parity run; the recorded soak. Commands:
`test -Affected`, the hostile filters, then S3 stdlib-core.

## Metrics gates

The plan's exit gates (§2), verbatim. Parity divergences = 0. Families without
forgery evidence = 0.

## Review plan

Final Tier-C review on three surfaces:
1. gate-evidence authenticity: each reviewer re-executes one gate's artefact;
2. supported-scope honesty: try to find an overclaim;
3. oracle independence and TCB honesty: does the oracle share the bug it tests?

Reviewers are rewarded for finding a gate that passed on paper only.

## Failure / split criteria

Any gate shortfall stops the qualification. The assessment is then published as
*not qualified*, with the shortfall named, or the sprint waits for the owning
fix slice. It never narrows a gate to fit the evidence.

## Std use

None. Dogfood builds (`bsum`, Rift, Weave) are regression subjects, unchanged.

## Adoption list

None.

## Flagship use

None.

## Documents and ledgers to update

- The assessment directory and the new TCB document under `compiler/`;
- `language/borrowing.md` (trust-boundary text);
- `status/compiler-primitives.json`, `status/language-capabilities.json` and
  `status/project-state.json` (with CONTEXT in the same candidate);
- `CONTEXT.md` and `roadmap/roadmap.md`;
- `development/decision-log.md` (status closures);
- `roadmap/slices/BORROW-QUALIFICATION-001.md` (superseded).
