# STD-REWRITE-RATIFY-001: owner ratification of the Std rewrite plan

| Field | Value |
| --- | --- |
| Lane | S (documents only) |
| Minimum review tier | A (documents; the harness computes the floor from the paths) |
| Depends on | [STD-REWRITE-PLAN-001](STD-REWRITE-PLAN-001.md) (the cemented plan, landed at `92b77b247`) |
| Unblocks | the Std rewrite starting straight up once BORROW-QUALIFY-001 has landed (plan §4: E0, then E0b and R0) |
| Decisions | SR1–SR39 (ratified here); CE7's amendment of AT4; coordinator ruling BP-R76 (15 October 2026), which interprets the owner's instruction |
| Profile | docs |
| Status | active |

## Goal

The owner approved the whole Std rewrite plan on 15 October 2026:

> "I approve all std plans so edit the cemented one so we can start straight up rewrite once borrow is odne"

This slice records that approval in the cemented documents, so that no
sprint of the rewrite waits on a ratification of the plan's decisions. The
start condition is unchanged: no slice of the plan starts before
BORROW-QUALIFY-001 has landed (FN1).

## Scope

1. **SR1–SR39.** Every SR row of the
   [decision log](../../development/decision-log.md#2026-10-07-std-rewrite-program-std-rewrite-plan-001-ratified)
   is "ratified by the owner, 2026-10-15 (blanket approval of the Std rewrite
   plan)", with its text unchanged, including its amendments of earlier rows.
   SR35 loses its stale sentence on what the owner had said about it. Each
   earlier row an SR entry amends or adopts (P3, P6, SB2, SB3, SB4, SB9, SB11,
   SB12, SB13, SB14, SB15, T1, T2, IB1, FB5, IT2, IT4, SI1, SI2, SI3, SI4,
   BF-G3) gets a short note naming the SR entry.
2. **Other prerequisites.** CE7's amendment of AT4, which the plan applies to
   every Std one-shot callback and flagged as pending owner ratification, is
   ratified the same way. No other proposed row is touched.
3. **Design gates.** Every design gate in the plan, the sprint specs and the
   readiness specs that names a recommended default has that default approved
   by the owner (2026-10-15); deviating needs a recorded decision. The plan
   says so in §3 and §4. The stub gates with no default
   (DEFAULT-PARAM-001, NAMED-PAYLOAD-001, CLOSURE-ASSIGN-001 and
   CORE-CLONE-BACKING-001) are settled by their readiness slices under the
   coordinator's delegation (§4). The six readiness specs whose design gate
   is a proposed entry (CONST-TABLE-001, FFI-VARIADIC-001,
   SEALED-INTERFACE-001, INLINE-CAPSULE-001, PLACE-LOAN-001 and
   TEST-POINTS-001) point to that approval in their Decisions row.
4. **Start condition.** The plan header, §4 and §13 say the per-sprint
   "ratified before M1" gate is met for SR1–SR39; a later amendment still
   needs ratification. STD-REWRITE-PLAN-001, STD-REWRITE-OWNERS-001, the staged
   source profile and every spec that called an SR entry proposed or pending
   ratification follow.

## Out of scope

Any change of scope, design, schedule or wording beyond what the ratification
requires; any other proposed decision row; implementation of any kind.

## Acceptance

1. Every SR row's status is ratified, and SR38 keeps its earlier record.
2. No document claims an SR entry is proposed or waits for ratification.
3. Nothing else changed: the diff touches only status cells, ratification
   notes and the sentences that described the entries as unratified.
4. `truth` and `git diff --check` pass, and every changed path is
   docs-eligible.

## Documents and ledgers to update

`development/decision-log.md`; `roadmap/stdlib-rewrite-plan.md`;
`roadmap/std-rewrite-source-profile.md`; the slice specs STD-REWRITE-PLAN-001,
STD-REWRITE-OWNERS-001, ALLOC-PROTOCOL-001, CLOSURE-ASSIGN-001, INTERP-002,
STD-CORE-001, CALLABLE-ENV-DROP-001, CONST-TABLE-001, FFI-VARIADIC-001,
SEALED-INTERFACE-001, INLINE-CAPSULE-001, PLACE-LOAN-001 and TEST-POINTS-001;
this spec.
