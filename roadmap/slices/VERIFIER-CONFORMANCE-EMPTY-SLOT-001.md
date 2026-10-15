# VERIFIER-CONFORMANCE-EMPTY-SLOT-001: the MIR verifier enforces CONFREF1 for empty slots

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (MIR verification, conformance refinement) |
| Depends on | PERF-VERIFY-001 (landed) |
| Unblocks | a verifier backstop for the Independent-slot class of CONFREF1 |
| Decisions | none yet |
| Profile | foundation |
| Status | queued (bug stub) |

> **Final Borrow Checker plan (accepted 13 October 2026):** member TOTAL of [BORROW-CORE-001](BORROW-CORE-001.md) (Sprint 2, task T2.13). Its internal-error census row (claim C34) closes with an executed regression; the acceptance below is unchanged.

## Goal

The MIR verifier's conformance invariant (`MirContracts.invalidConformanceTarget`) checks a
member against an empty slot reading as P6 (SEM356) and BKI202 do, through one shared rule,
and a tripwire test proves it.

## Problem

`invalidConformanceTarget` skips every slot whose effective relations are empty (the comment:
Map's default moves take-self into `MapIterator.Source`, an Owned fact the slot cannot name).
CONFREF1's motivating class, a member that backs its result under `ItemRelation =
.Independent`, instantiates to an empty slot, so only P6 and, for imports, BKI202 enforce it
(FINAL-CONFREF r1 F3). P6 drops only Owned facts for an empty slot (`refinesContract`).

PERF-VERIFY-001 tried the shared carve-out at integration (`RelationDescriptor`
helper used by P6 and the verifier, the verifier no longer skipping empty slots). The
borrow-matrix sample then failed three accepted cases with `MIR027 invalid interface or
conformance identity (phase=SemanticGeneric)`: `g10b/g10b-sf-from-take-generic-wrapper`,
`g10b/g10b-sf-from-take-list-u8`, `g10r/g10r-sf-from-take-string` (`From` conformances whose
member transfers its Take input into the result). The verifier's transfer exemption
(`targetHoldsNoView`) and P6's (`BorrowClassifier.holdsNoView`) classify those inputs
differently, so the carve-out is not small; it was reverted and this stub records it.

## Scope

- One holds-no-view classification for P6, the verifier and BKI202 (or one shared
  refinement entry taking the member's facts), then the verifier compares empty slots with
  only the Owned carve-out.
- Tripwire: a hand-built MIR conformance with an empty slot and a member that backs its result
  (`BackedBy(result.Some.State <- self.State)`), past P6, rejected by the verifier.
- The three matrix cases above stay accepted.
