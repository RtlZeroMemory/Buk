# BORROW-QUALIFY-001: Sprint 5, parity, trust inventory and the dated qualification

| Field | Value |
| --- | --- |
| Lane | C |
| Sprint | 5 of 5 in the [Final Borrow Checker plan](../borrow-final-plan.md) |
| Minimum review tier | C (verifier and trust base, publication evidence) |
| Depends on | [BORROW-PRECISION-001](BORROW-PRECISION-001.md) landed |
| Unblocks | [BORROW-CLOSEOUT-002](BORROW-CLOSEOUT-002.md), then the Std rewrite, which builds on the qualified checker (owner order, FN1; CLOSEOUT-NEXT2) |
| Decisions | FN1, FN6, FN7 (ratified) |
| Profile | stdlib-core (plus the recorded full parity run and qualifying fuzz soak) |
| Status | code landed at `819d2461c` ([PR #85](https://github.com/RtlZeroMemory/Buk/pull/85); [BORROW-FINAL-INTEGRATION-001](BORROW-FINAL-INTEGRATION-001.md), one integration of Sprints 3-5; S3 stdlib-core passed); the exit gates and the Std-rewrite readiness rows stay open in the [dated record](../assessments/borrow-qualify-001/README.md); no qualification claimed |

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
- **The named subset (fixed at assignment, 2026-10-16, ruling BP-R119).**
  `tools/borrow-matrix.ps1` (`Get-ParitySubset`) is its one definition. Each
  member case is built twice: from source (the normal build) and source-free
  (the scratch producer is published and deleted, then the consumer is admitted
  against the published `.bki` only).
  1. Every stored cross-package matrix pair: a directory under
     `tests/borrow-matrix` that holds `main.buk` and `lib.buk`. There are 81 at
     `6383be76b`.
  2. Every generated library cell, meaning every case with B=library of the
     `triples` selection with seed 1. There are 385 at `6383be76b`.
  3. Every library-shaped corpus case: a single-file corpus case with a
     non-empty `deps`. Its source-free side compiles the consumer against its
     dependencies' published `.bki`. There are 3,762 at `6383be76b`, as the
     runner counts them (`families.corpus.subset` of the plan). Multi-module
     package cases (77) are excluded because they cross no package boundary;
     the files inside them, entry files included, are never single-file cases.
     The subset holds 4,228 cases, so a full run plans 8,456 builds.

  Rationale (BP-R119): exit gate 5 is about borrow verdicts agreeing across a
  package boundary, and Std is the main published dependency. The corpus has no
  library packages, so its boundary is the one to Std. The count is recounted
  on the qualifying tree: later sprints add stored pairs and corpus cases, and
  the subset picks them up by shape.
- **Agreement.** Both sides must have the same verdict signature (accepted with
  its run exit, rejected, or internal error) and the same ordered list of
  diagnostic IDs. Pairs accepted on both sides must also print the same stdout.
  Pairs rejected on both sides must also report the same diagnostic lines,
  columns and messages, compared with file paths stripped (the two sides lay
  the program out under different package directories). The source-free side
  must reach its consumer stage (`execution.stage = consumer`) and record that
  the producer source was removed before the consumer was admitted
  (`sourceUnavailable`).
- **Not compared (library rejected).** A pair whose library both sides reject
  alike (same verdict, IDs, positions and messages) stops at the source-free
  producer stage, so no consumer is admitted from a `.bki`. It is reported and
  counted as its own category, never as an agreement. If the source side does
  not reject the same way, the pair is a divergence.
- **Fail closed.** The run fails on any of these:
  - a missing side;
  - a tool error;
  - an internal error or a runtime-oracle violation on either side;
  - a run timeout on either side (the exit is unknown, so nothing was
    compared);
  - a source-free side that stopped before its consumer, other than a library
    rejected alike;
  - a difference in verdict, diagnostic IDs, stdout, or diagnostic positions
    and path-stripped messages.
- **Judge-only route.** `borrow-matrix.ps1 parity-rejudge -Baseline <stored run>
  -Output <new directory>` judges a preserved run's stored outcomes again with
  the same judge (`Compare-ParitySides`), without rebuilding. The run's
  captured compiler, engine binary, source-free driver, Std input, generator
  and instrumentation must equal the current ones, or the route refuses and
  asks for a rerun of `parity`; only the runner may differ, and it is named
  as `judgeRevision`. The qualifying full run is the one on the final
  integrated tree (T5.5/T5.6, BP-R156).
- **S3 sampled form and cost ceiling (fixed at assignment).**
  `BorrowParitySampleTests` (`Category=BorrowParitySample`) runs in every full
  suite. It holds:
  - every stored pair (family 1);
  - 16 generated library cells and 32 library-shaped corpus cases, drawn from
    families 2 and 3 with the seed of the base commit (the matrix sample's
    rotating seed), so successive landings check different programs.

  The ceiling is 240 subset cases (480 builds), and the test asserts it (raised
  from 160 by decision PARITY-SAMPLE-CEIL1: the close-out pins added stored pairs,
  so the sample held 188; then from 200 by decision PARITY-CEIL2: the library pairs
  pinning BORROW-CLOSEOUT-002's soundness fixes took it to 201).
  Rationale: the stored pairs are the hand-written cross-package regressions
  and are cheap, while the rotating draw spreads coverage of the 4,174
  generated and corpus cases over landings. The ceiling keeps the sample to a
  few minutes beside the borrow-matrix sample. The full subset runs on demand
  (`pwsh ./tools/borrow-matrix.ps1 parity`) and is recorded as qualification
  evidence.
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
