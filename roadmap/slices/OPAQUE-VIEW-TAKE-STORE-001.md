# OPAQUE-VIEW-TAKE-STORE-001: a store through a taken opaque view is lowered with a valid transfer placement

| Field | Value |
| --- | --- |
| Lane | L2 |
| Owner | lane L2 (opaque types over views: lowering of a Take parameter whose representation is a MutView) |
| Minimum review tier | B |
| Depends on | [BORROW-QUALIFY-001](BORROW-QUALIFY-001.md) landed |
| Decisions | rulings BP-R257 (c), BP-R257f (22 October 2026) |
| Profile | stdlib-core |
| Status | absorbed into [BORROW-CLOSEOUT-002](BORROW-CLOSEOUT-002.md) as member C11 (decision CLOSEOUT-NEXT3, 23 October 2026); this file keeps the goal, evidence and done-when |

## Goal

`opaque Slot: MutView[Pair]; func Put(take s: Slot, take t: Box[i32]) { s.Value.B = take t; }` compiles and
runs. A store through the view an opaque Take parameter holds is a token write, as it is for a plain
`s: MutView[Pair]` parameter, and the lowered body passes the cleanup verifier.

## Why

The valid probe `roadmap/assessments/borrow-final-integration-001/probes/mir056-opaque-mutview-take-store-valid.buk`
fails with the internal error `MIR056 invalid storage transfer placement` at `Put`, in both verification modes.
The same happens through an interface method (the FINAL-FIX tw-r1 pair). It reproduces identically on landed main
6560eba58. Without the opaque (`s: MutView[Pair]`) the program runs 42 natively and in an oracle build. The check
that refuses it, `MirCleanupVerification.invalidTransferPlacement`, is byte-unchanged by the borrow programme, and
no programme hunk in `MirLowering.fs` touches opaque, transfer or retirement lowering (BP-R257f). It fails closed,
with no wrong code. Census row `internal-error/opaque-mutview-take-store-MIR056` (unassigned).

## Done when

The valid probes run 42 natively and in an oracle build. The scratch twin
(`mir056-tw-r1-opaque-mutview-interface-scratch.buk`) is a located rejection. Both verification modes agree,
and the probes become corpus pins.

## Outcome (C11, 23 October 2026)

The internal error is closed: `MirFacts.lendsHeldWriteToken` treats an opaque holder like a struct, so every
opaque probe matches its struct twin. The valid-probe clause of the done-when is not met here and is transferred
(coordinator journal 23 October 14:25 and ruling CO-R40): the two valid probes,
`mir056-opaque-mutview-take-store-valid.buk` and `tw-r1-opaque-mutview-interface-valid.buk`, are now a located,
fail-closed SEM351 (retention through an opaque representation path). Member C2 owns them under its row
`precision/opaque-holder-mutview-take-slot-SEM351`, together with its own probe `tw-r2-opaque-struct-mutview-valid`; C2 carries the row as NEW (a path-precise retention
mechanism), with these two probes as its cases.
The scratch twins stay rejected and are pinned in `tests/corpus/fail/closeout-c11/`.
