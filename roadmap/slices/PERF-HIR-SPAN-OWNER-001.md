# PERF-HIR-SPAN-OWNER-001: retained HIR lowering for span iteration and imported Std bodies

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (HIR identity catalog) |
| Depends on | PERF-PARALLEL-001 |
| Decisions | S5-R115, S5-R116; decision row HIR-IDENTITY-CATALOG1 |
| Profile | stdlib-core |
| Status | queued; priced carry from PERF-PARALLEL-001 (stub) |

## Goal

Remove the retained HIR lowering refusals that force a fresh HIR lowering per edit.

## Priced scope

Owner: FRONT/HIR catalog owner (`HirIdentityCatalog.prepareBound`, `HirLowering`).

| Item | REPAIR or NEW | Price and evidence |
| --- | --- | --- |
| MissingOwner | REPAIR | Span iteration (`for value in values` over `Span[i64]`) references an owner absent from `HirIdentityCatalog.prepareBound`: 2 x 199 = 398 refusals per 50k edit plus Std bodies; host 50k edit `sf-hir-lower` 786-931 ms vs GT4 332 ms (about 0.46 s, members/parts.md INT-4 section). |
| InvalidSource | REPAIR | Imported Std bodies without source coordinates (Write, WriteFormat, Equals, Compare) refuse retained lowering. |

## Acceptance

Host 50k edit binds and lowers only the edited body; retained = fresh HIR and MIR fingerprints; refusals counted and zero on the 50k edit.

Source: the [Sprint 5 record](../assessments/perf-parallel-001/README.md) and its member matrices. This is a stub; expand it
into a full specification before implementation.
