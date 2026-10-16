# BORROW-CORE-001 member SOLVER: completion matrix

Member of [BORROW-CORE-001](../../../slices/BORROW-CORE-001.md) (tasks T2.1–T2.7, milestones
M1 and M2). Branch `slice/borrow-core-solver-001`. Base: `ef13ad251`, then the soundness bundle tip `ffe430cce`
(Sprint 1 plus C33, C06, JOIN and LOOP; BP-R94 fast track) merged `--no-ff` at `708069c04` with no
textual conflict (only this member's own files differed). Writer SOLVER-W2 from that merge on.
Design: [solver-design.md](solver-design.md).
Every row is `open` until it has executed evidence (TRX path and counted classes).
Rulings: BP-R17 (1–5) accepted phase A; metering unit and mirWork value are ruled after measurement. BP-R98: the
structured reservations have two production producers (BorrowAccesses indexed-reservation recovery and
`reserveStructuredChild`), reported to the coordinator; nothing deleted. Census re-pin: script
`solver-evidence/census-repin.py`, output `solver-evidence/census-repin-m1.txt`.

## Re-anchoring on `ef13ad251` (census refresh, plan §8)

| Spec site (`2d5e2a3b`) | Now | Claim still holds |
| --- | --- | --- |
| `Relations.fs` access loop ~1141, `orderedLoans` ~766 | `Relations.solve` access loop 1132–1201 (`kinds[loan]` at 1141 before `isLive` 1142); `orderedLoans` 766 = `allLoanIds`, which keeps duplicate ids that never enter `kinds`/`live` | yes (C04 throw reproduced by INT probe `C04 raw duplicate loan with access throws today's exact exception`) |
| `authorizedByCarrier` ~1159-1170 | 1160–1170; no liveness/activity conjunct on `authority` | yes (INT probe `C05 raw dead alias ...`) |
| `BorrowSolve.fs` `location` ~152, tails ~172 | `solveBoundaryLoans` 102–248: `location` 152–153 (`Seq.find`), `addConflict` 170–208, `rules` 228–242; ordering in `inPointOrder` 60–96 (stable `List.sortWith` on the point key only) | yes |
| `Relations.fs` dead machinery ~1205-1422, record ~181-214 | sections 1203–1421 (backings, marks, regions, invalidations, rewinds), `DisjointPlaces` 524–551, record 181–216 | yes |
| `BorrowSolve.fs` ~400, ~417-423 | `solveAccesses` input literal 400, 416–423; on the INT branch moved to `BorrowSolve.relationInput` (BR14) | moved; re-anchor after the `GO` merge |
| `BorrowIssue.fs` ~1027 `OriginId` | 1027 and ten more producers (`BorrowIssue`, `BorrowAccesses`, `BorrowForwarding`, `BorrowRecovery`), all `OriginId.create (LoanId.value _)` | yes |
| `BorrowAccesses.fs` ~1014-1031 boundary-event route | `BorrowCalls.fs` 1031–1033 (`Reset`/`Rewind`/`Release` → access kinds) | moved, claim holds |
| `Relations.fs` `invalidOp BND001` ~466, ~479 | 466 (input/fact), 479 (work) | yes |
| `NativeBuild.fs` ~838, `Program.fs` ~66/~543, `CompileHost.fs` ~175/~307, `CompilerSession.fs` | capacity outcome already exists: `QueryWorkCapacityExceeded` → `QueryError.Capacity` → `CompilationCapacity` (exit 4, `Program.fs` 68); BND001 is an `InvalidOperationException` outside it | yes (stub RELATION-BUDGET-CAPACITY-001) |
| `BorrowSolve.fs` ~114, `RelationTelemetry` ~262 | solve call 114; `RelationTelemetry` 262; no production reader of `Telemetry` (tests only) | yes |
| `compiler/borrow-solver.md` ~1295-1308 | layer C 1281–1310 (`DisjointPlaces`) and baseline semantics 279–300 (region/rewind/reset) | moved |

## Rows

| Row | Item | DONE WHEN | Test / acceptance | State |
| --- | --- | --- | --- | --- |
| T2.1a | Access loop (and every loan loop) iterates only loans in `kinds`/`live` | no `Dictionary` read on an id outside them | C04 probe theory, both variants: `DuplicateLoan`, no throw | implemented (M1 `ff090932b`; focused 723/723 Production (TRX `.buk/test-results/10de7ff0c19a466fa91eac9f61009fb5/`)); `orderedLoans` = `kinds` keys |
| T2.1b | Duplicate id across `Loans` and `ChangeReservations` always yields `DuplicateLoan` | both variants of the C04 probe and a triple-duplicate case | raw tests in `BorrowRelationTests.fs` | implemented (M1 `ff090932b`; focused 723/723 Production (TRX `.buk/test-results/10de7ff0c19a466fa91eac9f61009fb5/`)): `C04 raw duplicate loan with access is DuplicateLoan and never throws` (both variants, triple copy) |
| T2.1c | Hostile raw suite: duplicates, alien points, oversize facts, also through `tryAdmit*Unchecked` | located errors, never exceptions | raw + forged-input tests (`MirBorrowTests.fs`) | implemented for the raw API (duplicates, alien point, absent point via `solveBoundaryLoans`); oversize via T2.6 typed refusal; forged-MIR route pending |
| T2.2a | Reservation authority authorizes write-through only while active | reserved-but-not-active probe rejected | new raw probe (none promoted by Sprint 1) | implemented: `C05 raw reserved but not active authority authorizes no write through` (reserved-only conflicts, active admitted) |
| T2.2b | Ordinary-loan authority authorizes only while live, uses before kills at the write point | dead-alias probe rejected; kill-at-write twin and live-self stay accepted | INT C05 theory flipped to the contract, plus controls | implemented: `C05 raw dead alias authorizes no write through` (dead alias conflicts; kill-at-write and live-self accepted) |
| T2.2c | T1.8 outcome (c) unresolved: conjunct is defence in depth | corpus, matrix sample and dogfood verdict parity with no flip, or each flip adjudicated | corpus + matrix sample + native execution parity | pending corpus + matrix parity (heavy, after QUIET) |
| T2.3a | Convention: one point = one instruction, uses before kills | stated in `compiler/borrow-solver.md`; use-at-kill pin passes | C06 pin | delivered by COINCIDENT-USE-LIVENESS-001 in the soundness bundle ([integration record](../../borrow-soundness-integration-001/integration-record.md), merge `19d02df7f`): `compiler/borrow-solver.md` "Coincident points" and the raw pin `C06 raw use at its own kill point ...` |
| T2.3b | Convention: reservation used at its kill point is rejected (asymmetry) | stated; reservation-use-at-kill pin passes | C07 pin | stated (`compiler/borrow-solver.md` "Coincident points", C07 bullet); pins `C07 raw reservation own use ...` and new `C07 raw reservation used at its kill point after activation is dead unlike a loan` |
| T2.4a | Reverse point map built once; absent point never throws (BP-R17.5) | absent-point test: rejection located at the enclosing function's span, no exception; `None` only on the raw API | raw test through `solveBoundaryLoans` | implemented: `boundary solve tails locate an absent point at the function and keep a total order` |
| T2.4b | Total tiebreak on equal sort keys | equal-key fixture byte-identical over repeated runs and BUK_JOBS 1/2/8 | fixture + job-count parity | implemented: (point key, RelationError.compare, witness loan, witness use); permutation and repeat fixture in the same test; BUK_JOBS parity pending |
| T2.5a | Delete `Backings`, `PlaceBackings`, `Invalidations`, `RegionChildren`, `Marks`, `BackingsAfterMarks`, `Rewinds`, `DisjointPlaces` and their sections | fields, sections and error cases gone | build + zero-reference search | implemented; zero-reference proof `solver-evidence/zero-reference-m1.txt` |
| T2.5b | Delete test-only producers and the `OriginId` wrapper | zero references in `src`/`tests` | zero-reference search recorded | implemented (OriginId and LoanIssue.Origin removed from 13 producers); same proof |
| T2.5c | Keep `GenerationBound`, `InvalidatedBy`, `GenerationBoundLoan`, `ResetAccess`, `RewindAccess` | kept; `GenerationBoundLoan`'s only dedicated conflict (`ResetAccess`, no current producer) recorded | doc + architecture | kept; recorded in `compiler/borrow-solver.md` "Implemented solver input" |
| T2.5d | Docs to code truth | `compiler/borrow-solver.md`, `roadmap/borrow-checker-finishing.md` corrected | `check` (truth, links) | done (`compiler/borrow-solver.md`, `roadmap/borrow-checker-finishing.md`); `check` pending |
| T2.5e | DenseParity re-captured under the field-removal delta | delta table: only removed fields differ | DenseParity tests | DenseParity goldens unchanged by M1 (no production solve output moved): 0-row delta |
| T2.5f | Verdict parity | corpus + matrix unchanged | corpus + matrix sample | pending corpus + matrix parity |
| T2.6a | One typed capacity failure with the function location | solver refusal is a value, mapped once to the capacity outcome | raw + route tests | open |
| T2.6b | One-over-the-cap fails located on build, session, explain and host routes | four route tests: exit 4 / capacity with function and location | route tests | open |
| T2.6c | Exactly-at-the-cap behaves as today | at-cap fixture unchanged | raw test | open |
| T2.6d | Refusal time within the gate table (C11 row) | measured under the gate protocol | gate-table row (BP-R10a) | open |
| T2.6e | RELATION-BUDGET-CAPACITY-001 marked landed with the sprint | stub status updated | `check` | open |
| T2.7a | Solver work enters `checkWork`/`mirWork` via `MirWork` | non-zero solver component; job-count independent | numeric policy + BUK_JOBS 1/2/8 | open |
| T2.7b | Charge proportional to pair-loop traffic | C09 probe charge tracks its word operations | C09 pin updated | open |
| T2.7c | `RelationTelemetry` consumed or deleted in production | decided and done | build + tests | open |
| T2.7d | mirWork delta attributed (old 5,344,379 → new) | coordinator rules the numeric-policy value | numeric policy | open |
| T2.7e | Gate-table time ceilings hold | measured | gate table | open |
| EV | Member evidence | `Slice=architecture`, BorrowRelation/MirBorrow focus, corpus slices, matrix sample, job-count parity, numeric policy, `check` | counted TRX | open |
