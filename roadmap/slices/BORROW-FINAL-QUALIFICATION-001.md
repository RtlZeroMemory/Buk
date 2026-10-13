# BORROW-FINAL-QUALIFICATION-001: Final Borrow Checker Sprint 12 — dated qualification

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C |
| Depends on | BORROW-VERIFY-PARITY-001; FUZZ-001 borrow soak; all prior Sprints |
| Unblocks | the Std rewrite's assumption of a finished borrow checker |
| Decisions | FN6 |
| Profile | stdlib-core (plus recorded full-profile runs named below) |
| Status | queued (proposal) |

## Goal

Replace BORROW-QUALIFICATION-001's dated assessment with a new dated
supported-scope qualification that records, on one tree, that every
production-ready gate in the programme plan holds — and reconcile every
stale truth the audit found.

## Why now / position in order

Last, by construction: it certifies the other Sprints' executed evidence
and adds none of its own semantics. Transitively after PERF-PARALLEL-001.

## Baseline evidence

Programme exit gates (plan); C18/C29/C30/C31 truth defects; the prior
qualification's honest limits (no single green full suite, no authentic
S3, frozen residuals now stale).

## Scope

1. **Gate execution record**: censuses before/after (false-rejection delta
   = every Sprint-0 row accepted or kept by reproduction + ratified
   decision; soundness census = 0 open), accepted-program regression
   report vs Sprint-0 baseline, parity-oracle full run, fuzz soak record
   (case counts, unresolved crashes = 0), benchmark families vs Sprint-0
   bounds, diagnostic/fix metrics.
2. **Dated assessment** under
   `roadmap/assessments/borrow-final-qualification-001/`: supported scope
   stated exactly, deferred facilities named with owners and triggers,
   failed executions preserved as the prior qualification preserved its
   own. It replaces — does not extend — the 2026 assessment.
3. **Truth reconciliation**: MEMORY-SAFETY-003 and member status fields
   (landed, receipt truth stated); EDGE-RECLAIM ledger row (C30); BA11/BA13
   decision statuses; `borrowing.md` finished-solver wording (C28) and
   callable-identity text; VERIFY-CONSOLIDATE-001 lane retirement per FN6;
   capability ledgers updated only with executed evidence IDs from the
   Sprints' own S3 runs.
4. **Residual register**: every remaining known limitation with a slice
   owner or an explicit nowhere-by-decision row; the live known-failure
   store and the register agree by the Sprint-0 ledger test.

## Out of scope

Any semantic fix discovered while qualifying — it becomes its own slice
and this qualification waits for it (wrong-code) or records it as a
deferred precision row with the REPAIR-vs-NEW verdict (precision only).

## Design notes and known code sites

Follows the prior qualification's evidence conventions (manifest, executed
inputs, residual scope) so the two assessments are comparable. No gate is
satisfied by a summary another Sprint wrote: each gate names the executed
artifact (TRX, receipt, soak log, benchmark output) on this tree.

## Invariants

Designed ≠ implemented ≠ evidenced, in the assessment's own words; a
failed or missing run is recorded as failed, never relabelled.

## Acceptance

All programme exit gates evidenced on one commit, plus the BA15 premise
check: at this tree, either no genuinely pending Operation facility exists
(evidenced), or BA15's rejecting counterpart (SEM202 on owner access
after Abandon) runs — a qualification over an unenforced ratified safety
law does not issue. S3 authentic for
this slice's tree; the residual register and live store agree; no
capability row claims more than its named tests executed.

## Tests

Full required profiles as recorded (stdlib-core S3 for this slice; the
full parity and broad-matrix runs as qualification evidence under their
own harnesses). Compilation-only evidence is not accepted for any
runtime/cleanup row.

## Metrics gates

The programme plan's production-ready definition, verbatim.

## Review plan

Tier C, three surfaces: gate-evidence authenticity (each reviewer
re-executes one gate's artifact), supported-scope honesty (try to find an
overclaim), ledger/decision truth. Reviewers are rewarded for finding a
gate that passed on paper only.

## Failure / split criteria

Any gate shortfall stops the qualification; the assessment is published
as *not qualified* with the shortfall named, or the Sprint waits for the
owning fix slice. It never narrows a gate to fit the evidence.

## Std use

Dogfood (`bsum`, Rift, Weave) builds are regression subjects, unchanged.

## Adoption list

None, beyond anything named under Std use above.

## Flagship use

None, beyond anything named under Std use above.

## Documents and ledgers to update

The assessment directory; `CONTEXT.md` (borrow closeout note + lane C
head), `roadmap/roadmap.md` (programme completion, lane heads),
`status/project-state.json` (`nextGoal`, with CONTEXT in the same
candidate), `status/language-capabilities.json`,
`development/decision-log.md` (status closures).
