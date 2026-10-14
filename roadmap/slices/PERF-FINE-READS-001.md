# PERF-FINE-READS-001: fine lookup answers and signature fan-out

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (binder dependencies and body validity) |
| Depends on | PERF-PARALLEL-001 |
| Decisions | S5-R73..S5-R77 |
| Profile | stdlib-core |
| Status | queued; priced carry from PERF-PARALLEL-001 (stub) |

## Goal

Record lookup answers by stable identity and product kind so that a header edit rebinds only its actual dependents (FRONT5 F1-F5, G1).

## Priced scope

Owner: body validity owner (binder lookup and `BodyReuse`).

| Item | REPAIR or NEW | Price and evidence |
| --- | --- | --- |
| F1/F2 | REPAIR | Positive and negative name/member lookup answers, candidate buckets, constants, selected generic bodies and header answers recorded. |
| F3 | acceptance | Price: the bsum ViaHost private header edit binds all 45 bodies, lowers 82 and verifies 125. |
| F4/F5 | test | Shadowing and absence, fan-out negatives, total frozen-layer identity translation and fail-closed replay. |
| G1 | REPAIR | Generic Handle sharing refusal: shifted re-commit oracle before any translator extension. |

## Acceptance

Fresh = incremental field by field; added/removed name, member and conformance scripts; job-count parity.

Source: the [Sprint 5 record](../assessments/perf-parallel-001/README.md) and its member matrices. This is a stub; expand it
into a full specification before implementation.
