# BORROW-BA11-TRANSFER-001: Final Borrow Checker Sprint 4 — implement ratified BA11

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C |
| Depends on | BORROW-SOLVER-HARDEN-001 |
| Unblocks | BORROW-BOUNDARY-JOIN-001 |
| Decisions | BA11 (ratified 2026-09-28); absorbs the BA11/SEM356 item of RELATION-ANY-SOURCE-002 |
| Profile | stdlib-core |
| Status | queued (proposal) |

## Goal

A bodyless slot's Take input reads as a BA1 transfer source
(`backed_by(result, input)`), so the canonical `From[Span]` member form
admission-checks instead of rejecting SEM356.

## Why now / position in order

BA11 is the longest-standing ratified-but-unimplemented borrow decision and
has no slice (C17). It follows Sprint 1 because it touches the same
descriptor-completion owners the hardening stabilises; transitively it
follows PERF-PARALLEL-001 via Sprint 0. It may run in parallel with
Sprints 2–3 only if their owners prove path-disjoint at assignment time
(default: sequential).

## Baseline evidence

C17: pin `tests/corpus/fail/from-union-borrowed-case.buk` (SEM356) executed
as still-rejected; `BorrowClassifier.authority` already maps Take →
TransferSource (`SemanticModel.fs:1934-1936`) and `BodylessReading` already
reads a lone transfer source as `BackedBy` (`BoundaryRelations.fs:1571-1589`)
— the gap is the published slot's completion admitting the member's
transfer. `borrowing.md:127-147` lists only lending sources (doc and code
agree with each other, both behind the decision).

## Scope

1. Slot completion admits the transfer reading for Take inputs (owners:
   `CallableContract` completion/`admits` in `SemanticModel.fs`,
   `BodylessReading` in `BoundaryRelations.fs`). Completion: the canonical
   `From[Span]` form refines; no new atom (BA1 `BackedBy` is the spelling).
2. Caller-side loaning of the completed contract verified end-to-end,
   including source-free (`.bki`) publication of the same reading.
3. `language/borrowing.md` EL1 text gains the transfer source; decision log
   BA11 row updated to implemented.

## Out of scope

RELATION-ANY-SOURCE-002's other remainders (MIR006 ICE, multi-field union
payload, `sourceLends` unification — that slice keeps them); any-source
exclusive breadth beyond BA11's row.

## Design notes and known code sites

No new descriptor atom and no projection format change: `BackedBy` already
round-trips. Rejected alternative: treating Take as a lending source —
refuted by BA1 (a lent result of a Take input would let the caller write
storage the result still views). Body checking still forbids returning a
view of the Take input's own storage (`SemanticModel.fs:117-120`); transfer
admits only carrying the supplied value onward.

## Invariants

Accepted-program compatibility except the BA11 flips named below; stated
contracts remain upper bounds; source and source-free readings identical.

## Acceptance

- Currently-rejected sound program accepted: `from-union-borrowed-case`
  (member stored, no conflicting caller use) compiles and runs.
- Unsafe twins still rejected: the two `g10r-` neighbours flip from SEM356
  to **SEM202 at the caller write** (not to run); `From[Wrap]` returning a
  view of the input's own storage stays SEM351 in the body.
- Generic/capsule and `.bki`-only consumers of the same member agree;
  forged descriptor claiming transfer for a Look input is refused.
- Failure/panic edges of a transferring call keep today's verdicts.

## Tests

Corpus: flip the pin to run, add the two SEM202 neighbours and the SEM351
body twin; `.bki`-only native case in `BorrowRelationNativeTests.fs`;
raw descriptor tests in `BorrowRelationTests.fs`. Commands:
`test -Affected`, corpus category, S3 stdlib-core.

## Metrics gates

False-rejection census: BA11 rows leave the census (member-shaped cases
only, per C17's narrower flip set); accepted-program regressions = 0.

## Review plan

Tier C, three surfaces: descriptor/refinement soundness, caller loaning +
source-free parity, test adequacy against BA11's exact ratified text. Each
reviewer traces one flip and one non-flip from decision text to verdict.

## Failure / split criteria

If admitting transfer requires relaxing `refines` shape rules (C12), stop:
that belongs to BORROW-BOUNDARY-JOIN-001/FN3, and this Sprint splits.

## Std use / Adoption list / Flagship use

Std `From` conformances over borrowed payloads are the first consumers;
any stand-in found in `lib/` is listed here at implementation time.
Flagship: none required.

## Documents and ledgers to update

`language/borrowing.md`, `development/decision-log.md` (BA11 status),
`roadmap/slices/RELATION-ANY-SOURCE-002.md` (item moved),
`status/language-capabilities.json` (`lang.borrow-core` blockers, with
evidence).
