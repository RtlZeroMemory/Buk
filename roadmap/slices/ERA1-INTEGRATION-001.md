# ERA1-INTEGRATION-001: one integration branch for the Era-1 wave

| Field | Value |
| --- | --- |
| Lane | C (wave integration across L1, L2, S, C and F) |
| Minimum review tier | C (language semantics, borrow, MIR and LLVM owners, Std) |
| Depends on | PR66 and HARNESS-S3-SPEED-001 (landed) |
| Members | PR69 [BORROW-PRECISION-CLOSEOUT-001](BORROW-PRECISION-CLOSEOUT-001.md) with [EDGE-RECLAIM-001](EDGE-RECLAIM-001.md)'s SEM151 part and [CALLABLE-IDENTITY-EL1-001](CALLABLE-IDENTITY-EL1-001.md); PR67 [SYNTAX-ERGO-001](SYNTAX-ERGO-001.md) with [TEXT-CONST-001](TEXT-CONST-001.md), [PRELUDE-RESULT-001](PRELUDE-RESULT-001.md) and [PATTERN-ALTERNATIVE-001](PATTERN-ALTERNATIVE-001.md); PR68 [FLOAT-001](FLOAT-001.md) and [INTERP-001](INTERP-001.md); PR70 [ERROR-COMPOSE-001](ERROR-COMPOSE-001.md) with [DERIVE-001](DERIVE-001.md), [TRY-MARKER-001](TRY-MARKER-001.md) and [EXEC-ERGO-001](EXEC-ERGO-001.md); [RECURSIVE-STORAGE-001](RECURSIVE-STORAGE-001.md); [CALLABLE-ENV-DROP-001](CALLABLE-ENV-DROP-001.md) (PR74) |
| Decisions | the [2026-10-08 ERA1 integration decisions](../../development/decision-log.md#2026-10-08-era1-integration-001-integration-decisions); member decisions stay in their own sections |
| Profile | stdlib-core |
| Status | landed |

## Goal

The owner's instruction of 8 October 2026: integrate PR69, PR67, PR68 and PR70 on one
branch, test everything once and land once, instead of more hours of parallel per-PR
work and checks. RECURSIVE-STORAGE-001 and CALLABLE-ENV-DROP-001, implemented in
parallel against the integration branch, joined it before the final checks.

## What the integration did

- Merged each PR head as a real merge commit (`--no-ff`) in dependency order (PR69,
  PR67, PR68, PR70, then RS and CE), so every PR head is an ancestor of the landing.
  Conflicts were resolved at their semantic owners; every meaningful decision is a row
  of the [integration record](../assessments/era1-integration-001/integration-record.md).
- Finished the members' dependent work on the combined tree (the record's A-rows, the
  PR70 matrix C-rows, the PR68 merge-round minors) and fixed every bug the wave found
  at its owner, each with a regression; the coordinator ruled every disposition.
- Ran the one whole-repository `try` migration (C19) over the final sources: the
  corpus, the borrow matrix, `lib/`, `dogfood/` and the Buk programs embedded in the
  F# tests, keeping every negative test's original subject.
- Reconciled the docs, ledgers and status for the whole wave, and produced one
  combined [evidence-claims file](../assessments/era1-integration-001/evidence-claims.json)
  from the final full run.

## Acceptance

- Every member spec's acceptance holds on the combined tree, with the dispositions the
  member matrices and the integration record give (done, re-oracled with a reason,
  dependency or out of scope with an owning spec).
- One authorized full run of `test -Affected -AllowFullSuite` on the final candidate
  (counted, every failure fixed at its owner or dispositioned), `linux-test` for the
  float C bridges, the float and interpolation corpus and the fallible-Main startup
  scenarios, the strict whole-library numeric policy within its unchanged 10M MIR work
  limit, and `check`.
- Tier-C reviews of the whole candidate, then one S3 (`validate`) and one landing by
  the coordinator.

## Open owner decisions carried by the wave

BH1 (builtin-head coherence argument clause), FB6 (float literal overflow), SE-W1
(`break` in a `while` condition), PA-G1 (alternative guard evaluated once),
BP-REPLACE-RECEIVER, the REPLACE-RESULT-BACKING-001 relation atom, CE2, CE6 and the
AT4 amendment of CE7, the K64 surface rule (a MustDrop restore keeps its visible
`take`, decision row K64), and two new public rejections: EI-CANCEL-MUSTDROP (a
MustDrop owner live at a suspension is SEM170) and K61-GC4 (a moved-out `change`
parameter not restored at a suspension is SEM207). The follow-up specs
FIELD-STORE-LOAN-001, BORROW-PRECISION-SURVIVORS-001, DIAG-INLINE-ORIGIN-001,
REPLACE-RESULT-BACKING-001, FALLIBLE-TAKE-RECLAIM-001, CONST-SUBSTITUTION-001, PARTIAL-MOVE-RECLAIM-001,
EMPTY-CASE-EVIDENCE-001, RECURSIVE-TRAVERSAL-001 and RECURSIVE-RESOURCE-001 own the deferred work.

## Deferral verdicts (final review round 1, ruling D6)

Orchestration §5 does repairs in place and gives only new mechanisms a follow-up
spec. The verdicts:
- FIELD-STORE-LOAN-001: NEW (a field-store loan mechanism).
- REPLACE-RESULT-BACKING-001: NEW; it needs the owner's relation-atom decision.
- FALLIBLE-TAKE-RECLAIM-001: NEW (a `Reclaimed` entry in the published disposition
  vocabulary); the concrete `_ = p` form before a failure point stays SEM174, an
  over-rejection, not wrong code (ruling FR1 C2).
- DIAG-INLINE-ORIGIN-001: REPAIR, deferred by ruling because it needs the DIAG-003
  deduplication policy. **An exception, listed for the owner.**
- A27-P (ruling K45, exit facts of concrete-subject interface calls): REPAIR
  (precision), deferred by ruling because it changes published contracts. **An
  exception, listed for the owner.**
- CONST-SUBSTITUTION-001 (ruling K47): REPAIR, not bounded (it needs a simultaneous
  substitution design); it also owns the pre-existing HIR026. **An exception, listed
  for the owner.**
- PARTIAL-MOVE-RECLAIM-001 (FR1 S3): NEW (partial moves with remainder reclaim); the
  field spelling `node.Next is .Some(take b)` on a node with another storage field stays
  SEM207, an over-rejection, not wrong code; the whole-owner pattern is admitted.
- BORROW-PRECISION-SURVIVORS-001 Survivor 2 (FR1 B4-P1, the coarse generic transfer
  reading): REPAIR, deferred after a time-boxed attempt failed closed (MIR062) on
  admitted token-take cells; the reading is sound (SEM202). **An exception, listed for
  the owner.**
- BORROW-PRECISION-SURVIVORS-001 Survivor 3 (FR2 R2-11, the call-result span of an
  indexed element's field, `Items(arr[i].L)`): REPAIR at `MirRelationInference.placeLoan`,
  deferred by ruling; a false SEM351, pre-existing on main, sound. **An exception,
  listed for the owner.**
- EMPTY-CASE-EVIDENCE-001 (FR2 R2-10): REPAIR (flow-sensitive empty-case evidence in
  both the binder and the HIR verifier twins), deferred by ruling; a match guard, an
  intervening loop or block and the complement form are SEM203, located and sound.
  **An exception, listed for the owner.**
