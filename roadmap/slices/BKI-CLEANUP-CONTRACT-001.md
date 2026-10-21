# BKI-CLEANUP-CONTRACT-001: an exported cleanup function without `@must_drop` imports source-free

| Field | Value |
| --- | --- |
| Lane | C |
| Owner | lane C (projection of callable contracts, `.bki` import admission) |
| Minimum review tier | C (projection and import admission) |
| Depends on | [BORROW-QUALIFY-001](BORROW-QUALIFY-001.md) landed |
| Unblocks | source-free consumers of libraries that export a `@cleanup` function on a type without `@must_drop` |
| Decisions | ruling BP-R147 (RESIDUALS finding, 17 October 2026; carried under BP-R141) |
| Profile | stdlib-core |
| Status | superseded: fixed by BP-R183 (`CleanupExportTrustTests` "an exported cleanup of a type MustDrop by its fields imports and runs" passes; final-review surface 3 F2); census row `integration-observation/BP-R28/export-cleanup-without-mustdrop-BKI201` stays open only for its S3 observation anchor |

## Goal

A library that exports `@cleanup export func X(take self)` on a type without `@must_drop` is
consumed source-free exactly as it is consumed from source: the importer admits the projected
callable contract, or the producer refuses the declaration with a located user diagnostic. Never
an internal failure.

## Why

Today the source-free consumer fails with
`infrastructure: VerificationFailed "BKI201 invalid callable contract: X"` in both library modes.
It already happens on main `6383be76b`. It fails closed, so it is not wrong code, but it is an
internal error a valid program reaches. The census row
`internal-error/cleanup-export-without-must-drop-BKI201` (REPAIR, open, owner this slice) and its
probe, committed by BORROW-PRECISION-001 RESIDUALS, record it. It is not pinned: an internal error
is never a pin (BP-R129).

## Work (outline)

- Find which side disagrees: the producer's projection of the cleanup function's callable
  contract, or the importer's BKI201 check of that contract (`ProjectionConformanceVerify` /
  callable-contract verification). Repair the one that departs from the source route's reading.
- If the declaration is meant to be invalid without `@must_drop`, the producer reports a located
  user diagnostic before projection instead.

## Acceptance

- The RESIDUALS probe compiles and runs source-free in both library modes with the same result as
  from source, or is refused at the declaration with a located user diagnostic.
- A forged contract of the same shape is still refused (BKI201).
- The census row closes with the executed evidence.
