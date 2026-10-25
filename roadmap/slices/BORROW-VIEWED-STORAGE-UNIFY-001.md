# BORROW-VIEWED-STORAGE-UNIFY-001: One owner of the storage a value views

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow semantics) |
| Depends on | [BORROW-CLOSEOUT-002](BORROW-CLOSEOUT-002.md) member C1 landed; pairs with the BorrowIssue split the integration writer performs after the last merge (CO-R4, CO-R55) |
| Decisions | CO-R174 (F4), CO-R175 (deferral: maintainability, not soundness) |
| Status | queued (follow-up stub) |

## Goal

One function answers "which storage does this token or view value view", read by both of its
current readers:

- `BorrowIssue.valueViews` (the loan check): place-based. It reads a `Place` with projections over
  `BorrowOriginFacts`: the per-path definitions in `Views.Definitions`, affine repoints and token
  retentions, `transferredViews`, and `callSteps` through `boundaryPlaces`.
- `MirRelationInference.elementWriteSources` / `elementRootOf` (relation inference's element
  roots): local-root sets, built while the summary scheduler infers relations, with only the call
  reader `resolveCall`.

CO-R174 already shares the part selection (`BorrowForms.constructedParts`). It also makes
inference as wide as `valueViews` on every axis the reviewer named: set-valued roots, aggregate
parts, every lending or backing result relation, and fail closed for an unnamed write token. The
two walks are still separate.

## Shape

- A pre-inference module (about 250 to 350 lines), placed before `MirRelationInference` in the
  fsproj order.
- It is parameterized by a definitions table (the stores and field stores of each local, at a path)
  and a call reader (relations and arguments).
- It returns the viewed places of a value at a path. Inference reads their roots; the loan check
  reads the places.
- Both consumers are rewritten onto it, and the duplicated walk is deleted (greenfield).

## Cost and evidence

- About one working day, done together with the BorrowIssue split, when `valueViews` moves to its
  own file anyway.
- Evidence: the borrow-matrix sample, the BP-R233 reruns of every C1 probe set (rev-c1-1 through
  rev-c1-5), one corpus shadow run and `check`.
- No verdict may move. A moved verdict is a defect of the unification, not a precision change.
