# PERF-RECEIPT-DEDUP-001: keyed product-work receipt deduplication

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (work receipts and capacity) |
| Depends on | PERF-PARALLEL-001 |
| Decisions | S5-R101 |
| Profile | stdlib-core |
| Status | queued; priced carry from PERF-PARALLEL-001 (stub) |

## Goal

Deduplicate product-work receipts by key before target separation is removed.

## Priced scope

Owner: driver and work-receipt owner.

| Item | REPAIR or NEW | Price and evidence |
| --- | --- | --- |
| RECEIPT.1 | NEW | Keyed product-work receipt dedup (R101). Preserve exact per-package and per-target attribution and Production mirWork; coordinate the receipt format with its owner. |

## Acceptance

Production mirWork exact; capacity crossings identical at every job count.

Source: the [Sprint 5 record](../assessments/perf-parallel-001/README.md) and its member matrices. This is a stub; expand it
into a full specification before implementation.
