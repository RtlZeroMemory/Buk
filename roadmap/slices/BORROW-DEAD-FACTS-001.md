# BORROW-DEAD-FACTS-001: Final Borrow Checker Sprint 8 — dead solver machinery disposition

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C |
| Depends on | BORROW-EXITS-CLAIMS-001; decision FN4 ratified |
| Unblocks | BORROW-VERIFY-PARITY-001 |
| Decisions | FN4 (proposed) |
| Profile | stdlib-core |
| Status | queued (proposal) |

## Goal

Every field of `RelationInput` is either produced, authenticated and tested
in production, or deleted — and the documents stop describing machinery
that does not run.

## Why now / position in order

After Sprint 6 settles which claim/backing facts are live, and before final
verification (Sprint 11 must inventory a truthful trusted base).
Transitively after PERF-PARALLEL-001.

## Baseline evidence

C02/C03: `Backings/PlaceBackings/Invalidations/RegionChildren/Marks/
BackingsAfterMarks/Rewinds/DisjointPlaces` are `[]` at the only production
solve (`BorrowSolve.fs:400,417-423`); `DisjointPlaces` is empty in every
literal in the repository including tests; the backing/region/mark solver
(`Relations.fs:1205-1422`) is test-only; reset/rewind accesses need a
self-`InvalidatedBy` atom no producer mints; scratch uses scope-end
instead. `compiler/borrow-solver.md:1295-1308` describes partition
witnesses and hostile authentication beyond what code does.

## Scope

Per FN4's ratified choice, one of two complete shapes — never a mixture:

- **Delete (recommended default):** remove the dead input fields, the
  region/mark/generation solver section, `DisjointPlaces` validation, and
  their test-only producers; keep the access kinds (`ResetAccess` etc.)
  only if a ratified future producer is named, else delete them too.
  Owners: `Relations.fs`, `BorrowSolve.fs`, raw tests, DenseParity fields.
  Report per greenfield law: added owner (none — the access-based encoding
  is already the owner), deleted owners/tests/docs, zero-reference search.
- **Wire:** land the minting side (source presentation + inference +
  export authentication) for a real consumer that exists by then, with
  forged-input verification per field. At proposal time no such consumer
  can have landed (ARENA-001 itself presupposes generation machinery), so
  Wire is available only if FN4's ratification names a landed consumer;
  otherwise Delete is the only shape and this alternative is struck at
  assignment, not carried as an illusory second acceptance.

Both shapes include: `compiler/borrow-solver.md` and
`roadmap/borrow-checker-finishing.md` corrected to code truth;
`OriginId` degeneracy resolved (real origin grouping or the wrapper
deleted). Explicitly out of the deletion: the live `GenerationBound`
boundary atom and `GenerationBoundLoan` (`BorrowIssue.fs:2096`,
`BorrowExports.fs:634`) and the canonical generation *design* in
`language/borrowing.md` — unimplemented design is marked unimplemented
there if needed, never deleted to match one dead solver encoding.

## Out of scope

Building Arena/Pool itself (ARENA-001/STD-POOL-001); any new invalidation
semantics under the Delete shape.

## Design notes and known code sites

Greenfield law decides the default: one production owner (access-based
invalidation) already exists; the parallel region system is a second owner
with no consumer. Keeping it "for Arena" is the speculative-retention the
rules forbid — Arena can reintroduce a designed mechanism with its own
slice and evidence. Migration under Delete is mechanical except raw-test
removal, which must preserve the *access-kind* coverage that is live.

## Invariants

Identical verdicts on the Sprint-0 baseline (Delete) — proven by the same
parity method as Sprint 1. No accepted program changes meaning.

## Acceptance

Delete shape: full corpus + matrix verdict parity; zero references to
deleted fields (search proof in the review); budget/admission arithmetic
updated and re-pinned. Wire shape: per-field forged tests (unknown
backing, cyclic region, stale mark, contradictory disjoint) reject as
data; the named consumer runs natively source and source-free.

## Tests

Parity: corpus category, matrix sample, DenseParity (goldens re-captured
only under recorded field-removal delta). Wire shape adds the hostile rows
above. S3 stdlib-core.

## Metrics gates

Verdict delta = 0 (Delete). Solver input fact count and code size deltas
recorded; wall time within Sprint-0 bounds.

## Review plan

Tier C, three surfaces: deletion completeness (zero stale references),
verdict parity evidence, doc truth. Each reviewer runs the zero-reference
search personally.

## Failure / split criteria

If FN4 is not ratified, the Sprint does not start (the machinery stays,
labelled). If parity shows a verdict flip under Delete, a hidden producer
exists — stop and inventory it; that finding outranks the Sprint.

## Std use

None under Delete. Under Wire, the consuming Std facility named by FN4.

## Adoption list

None, beyond anything named under Std use above.

## Flagship use

None, beyond anything named under Std use above.

## Documents and ledgers to update

`compiler/borrow-solver.md`, `roadmap/borrow-checker-finishing.md`,
`language/borrowing.md` (status marking only), `status/compiler-architecture.json`
if modules change, `status/language-capabilities.json` (`lang.borrow-finish`).
