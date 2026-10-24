# BORROW-REPLACE-RESULT-INFERENCE-001: An inferred Replace-result contract names the value the Replace moved in

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow semantics) |
| Depends on | [BORROW-CLOSEOUT-002](BORROW-CLOSEOUT-002.md) member C4b (BP-R255 recovery exemption) landed |
| Decisions | BP-R255 (a Replace's own write is no source of its moved-out value), CO-R77 (discovered NEW row recorded, not fixed in the sprint), CO-R134 (rev-c4b-2 P3-1 disposition) |
| Status | queued (follow-up stub; discovered by rev-c4b-2 C4b-2-1, verdict NEW) |

## Goal

BP-R255's exemption is recovery-side only: a stated contract and an in-body read no longer
name the spare a Replace moved in, but an *inferred* contract for a body that returns a
Replace's moved-out value still does. `Pick(change src, take spare)` returning
`e.Replace(take spare)` infers a result borrow of `spare`, so a caller that writes the
spare's backing while the result is live is rejected (SEM202) although the result is the
element `src` held at entry. Sound, but imprecise: valid programs are rejected.

## Rule

The Replace result is the value the token's referent held before the exchange, so the
replacing value is no source of it, exactly when recovery's exemption holds: the Replace
is the read's own write and its point is not on a flow cycle (on a cycle, a later
iteration's moved-out value may be an earlier iteration's replacing value). Inference's
flow-insensitive reader (`MirRelationInference.flowInsensitiveRetentionInputs`) names the
spare twice over: by recursing a Replace value's children, incoming included, and by the
Replace's payload flow into the token's element root in `derived`. Exempting one
Replace's incoming for its own result therefore needs the per-Replace, point-carrying
exemption recovery already computes (`BorrowRecovery.recoverPayloadRead`'s `exempt`,
guarded by `onFlowCycle`), read by inference instead of a second scanner with its own
cycle rule. Owners: the retention-inputs reader in `MirRelationInference`, reading the
exemption from the recovery-side site scan; no relation or `.bki` change expected.

## Verdict

NEW mechanism: a point-sensitive own-write exemption inside a flow-insensitive fixed
point is a fact that reader does not carry today. Recorded under CO-R77; no wrong-code
acceptance is involved (today's reading is conservative: the result names one source too
many).

## Rows

- `precision/inferred-replace-result-names-spare` (discovered, NEW): an inferred
  Replace-result contract borrows the replacing value. Probe: rev-c4b-2
  `probes2/c01o-replace-movedout-valid.buk`; pin below.

## Pinned today (named limit; must flip with this slice)

- `tests/corpus/fail/borrow-closeout/c4b-inferred-replace-result-names-spare-limit.buk`
  (valid program, SEM202 at the caller's write of the spare's backing).

## Pinned unsafe twins (must stay rejected)

- A Replace whose moved-out value an earlier write stored from the spare's backing
  (rev-c4b-2 c03), a Replace on a flow cycle (c04), and a caller writing the entry
  backing rather than the spare (c02o): all SEM202 today; corpus
  `tests/corpus/fail/borrow-closeout/replace-span-payload-{stored-before,token-write-before,explicit-contract}.buk`
  and the r5 twins must keep their verdicts.

## Acceptance

The limit pin flips to a `run` case (42 natively and in a `poison-quarantine-v1` build);
the unsafe twins stay rejected; BP-R233 rerun of the BP-R255/BP-R231 pin sets and the
rev-c4b-2 probe sets with no verdict move outside this row's cells; census row closed by
script.
