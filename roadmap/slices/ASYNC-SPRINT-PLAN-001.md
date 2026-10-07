# ASYNC-SPRINT-PLAN-001: cement the async review reconciliation and the sprint plan

| Field | Value |
| --- | --- |
| Lane | M (design reconciliation; no change to the current lane head) |
| Minimum review tier | C |
| Depends on | AT1; the GPT-6 Pro review, Claude's verdict and Astra's cross-check (7 October 2026) |
| Unblocks | ASYNC-PROTOCOL-001 and the rest of the [async sprint plan](../async-sprint-plan.md) |
| Decisions | AT2–AT8 |
| Profile | foundation (a ledger blocker string changes, so not every path is docs-eligible) |
| Status | landed |

## Goal

Reconcile the GPT-6 Pro review of the accepted async design, Claude's verdict
and Astra's cross-check into one final model, cement it in the canonical owners,
and restructure delivery into eight well-defined sprints. The owner instructed
this reconciliation and its publication on origin/main.

## Scope

Normative design, Foundation declarations, roadmap and slice specifications.
- AT2: per-task continuation regions.
- AT3: `Checkpoint` and the ready path.
- AT4: one-shot callbacks.
- AT5: child cancellation, the required adapters and failure precedence.
- AT6: `ChildSet[T,E]`.
- AT7: selection rotation.
- AT8: sprint execution.

It also includes:
- the reconciliation record, with the corrections of this slice's first review
  round;
- the eight sprint specs and the gated Darwin spec;
- the [GENERIC-SEND-BOUND-001](GENERIC-SEND-BOUND-001.md) spec, which gives the
  owner's BF-G1C2 ruling an implementation owner for the generic adapters;
- the ownership moves the plan needs: the container's grant derivation from
  LINUX-LANE-001 to Sprint 1, ATOMIC-SUB-001 before Sprint 2, and
  STD-PLATFORM-001's profile;
- the review policy's pointer to AT8;
- the absorption of the existing-surface callback change into STD-PLATFORM-001;
- the removal of the merged specs (ASYNC-OPERATIONS-001, ASYNC-SELECT-001,
  STD-SELECT-N-001);
- the matching roadmap, finishing-map and ledger-text updates.

No runtime implementation, model, test or capability state change.

## Acceptance

1. The machinery, Runtime, Foundation, synchronization, language and compiler
   owners agree with AT2–AT7, with no stale frame-slot, `RequireStarted` or
   repeatable-lock-callback text.
2. The decision log records AT2–AT8 with rationale and owners. The review notes
   record every correction and disposition.
3. The sprint plan and each sprint spec state entry criteria, milestones with
   technical design, numbered acceptance, a typed test plan with lanes, review
   surfaces, greenfield removals, evidence rules and stop conditions.
4. The roadmap lane M, the cross-lane prerequisite table, the finishing map and
   the slice index name the eight sprints in order. No link points to a removed
   spec.
5. `truth` and `diff-check` pass. Three independent tier-C reviews are clear.

## Greenfield owner report

- **Added owners:** the [async sprint plan](../async-sprint-plan.md), which
  replaces the ordered-slice implementation plan; the AT2–AT8 sections of the
  canonical owners; GENERIC-SEND-BOUND-001.
- **Deleted owners:** the separate ASYNC-OPERATIONS-001, ASYNC-SELECT-001 and
  STD-SELECT-N-001 specs, merged into Sprints 3 and 4 with every acceptance case;
  the previous plan file name; LINUX-LANE-001's container-grant scope.
- **Search proof:** no active owner mentions `frameCapacity`, `frameBytes`,
  `FrameDemand`, `MaxSlotBytes`, `FrameSlotsExhausted`, `FrameTooLarge`,
  `RootFrameBudget`, `rootFrames`, the removed slice IDs or the old plan path.
  Historical documents under `roadmap/history/` and the review notes' history
  sections are excluded.
