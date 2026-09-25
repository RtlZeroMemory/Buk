# WAVE3-DELEGATION-001: the owner's delegation to the wave-3 orchestrator

| Field | Value |
| --- | --- |
| Lane | none (orchestrator documentation slice) |
| Minimum review tier | A (decision log only) |
| Depends on | WAVE3-START-001 (landed) |
| Unblocks | the wave-3 decision entries recorded as "decided under the owner's delegation (2026-09-25); owner notified" |
| Decisions | none new (records the owner's delegation) |
| Profile | docs |
| Status | landed |

## Goal

Record in the decision log that on 25 September 2026 the owner gave the wave-3
orchestrator session full architectural authority under the delegation rule
of "How decisions are made", including public semantics. The authority carries
four instructions: decide ambiguous design questions without waiting for the
owner, choose the variant that fits Buk best, correct slice scope where
needed, and report every decision at the end of the wave. It carries the same limit as every delegation: it never
covers weakening a gate, verifier or test, claiming evidence that did not run,
or bypassing the harness. The rule already
names the wave-1 and wave-2 coordinators; without this record, a wave-3
entry that fixes public semantics would read as `proposed`.

## Scope

- `development/decision-log.md`: one addition to "How decisions are made".

## Acceptance

`truth` and `diff-check` pass (docs profile). The tier-A review confirms that
the sentence matches the owner's instruction and changes no other rule.
