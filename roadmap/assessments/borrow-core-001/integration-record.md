# BORROW-CORE-001 integration record

Integration branch `slice/borrow-core-integration-001`, created at origin/main `6383be76b`
(soundness bundle). Writer: CORE-INT-1. Merge order (int-c1, BP-R123): SOLVER, EXITS, TOTAL-MIR,
TOTAL-VERIFY, FUZZ, then the TM-34 side branch `ddfaf4acd`.

## 1. Phase 0 conflict map (trial merge, 2026-10-16)

A trial merge of the members' pushed heads ran on the local branch `tmp/core-int-trial`
(tip `57d30b9e2`, left in place, not pushed). Several heads were WIP; the map shows where the real
merges will need work. No build ran.

| Order | Member | Head merged | Textual result |
| --- | --- | --- | --- |
| 1 | SOLVER | `033d57772` (WIP, M2) | clean |
| 2 | EXITS | `f1a69fbe2` (WIP, T2.12b) | 1 file: `roadmap/assessments/borrow-baseline-001/census.json` |
| 3 | TOTAL-MIR | `544ef6353` (WIP) | clean |
| 4 | TOTAL-VERIFY | `9cbd7f19b` | clean |
| 5 | FUZZ | `5506ef6b4` | clean |
| 6 | TM-34 | `ddfaf4acd` | clean |

### Textual conflicts

- **`census.json` (EXITS onto SOLVER).** 23 hunks, all `sha256` / `inputSha256` /
  `sourceSha256` pins only, for `compiler/borrow-solver.md`,
  `tests/Buk.Tests/BorrowRelationTests.fs` and `tests/Buk.Tests/BorrowBaselineProductionTests.fs`
  (and the `solver-evidence/raw/C04-*` rows that pin BorrowRelationTests). Each side pinned its own
  edit of the same file; neither hash matches the merged file. Rows, adjudications and method
  names do not conflict (the C04 rename to "is DuplicateLoan and never throws" is SOLVER's and
  merges cleanly). Planned resolution: take either side at the merge, then the one integrated
  re-pin (BP-R77) recomputes every pin from the merged files with a recorded script. No row is
  dropped.

### Auto-merged files that two independent members edit (semantic watch list)

Shared ancestry is excluded (FUZZ holds SOLVER M1 `ff090932b`; TOTAL-VERIFY holds TOTAL-MIR AGC
`6fb26b46b`; TM-34 sits on TOTAL-MIR). Git merged these without conflict; each needs a read of the
merged function and the focused selections of both members after the real merge.

| File | Members (commits) | What to check |
| --- | --- | --- |
| `BorrowCalls.fs` | EXITS `69754cd7b` (T2.12b contract readings, `CarriesBacking` filter), TOTAL-VERIFY `2b86bfa00`/`15ecea65e` (TV-4/TV-5 BorrowForms classification) | both edit call-reading derivation; P3-6 (rebuild `deriveTerminatorCallReadings` on `BorrowForms.terminatorCall`) is still open on the merged tree and lands after both |
| `BorrowModel.fs` | EXITS (`AllocationBacked`, `CarriesBacking` on `BorrowBoundaryFacts`), TOTAL-MIR n9/AGC, TOTAL-VERIFY TV-4 | the record gains fields; the two construction sites (`MirBorrow.fs`, `MirSummaryScheduler.fs`) both carry EXITS's fields on the trial tree; recheck any construction a later member commit adds |
| `MirSummaryScheduler.fs` | EXITS (boundary facts fields), TOTAL-VERIFY TV-3 `8d8139842` (CONFREF1 `refinesConformanceMember`, MIR027) | EXITS's WIP fails MIR027 in the multi-package build (BP-R124); TV-3 rewrites the MIR027 member rule. Triage MIR027 on the merged tree, not on EXITS alone |
| `BorrowExports.fs` | EXITS T2.12b export gate, TOTAL-VERIFY TV-4/TV-11/TV-13 | export backing rule (BP-R105/R111) against TV's interface-Self and body-free-package changes |
| `BorrowRecovery.fs` | SOLVER FN4 one-liners, EXITS T2.12b, TOTAL-MIR TM-35 `forwardedSources`, TM-34 | three distinct functions per the int-c1 overlap table; read the merged `forwardedSources` |
| `BorrowIssue.fs` | SOLVER FN4, TOTAL-MIR n9/TM-35/TM-36 | distinct hunks |
| `BorrowSolve.fs` | SOLVER M1/M2 (`solveBoundaryLoans` split, BP-R125), EXITS T2.8–T2.10 (`collectSharedClaims`) | SOLVER's split must keep EXITS's claims collection; integrated `check` must pass (BP-R125) |
| `MirBorrow.fs` | SOLVER M2, EXITS, TOTAL-MIR, TOTAL-VERIFY | distinct hunks on the trial tree |
| `ProjectionEncoding.fs`, `ProjectionHostileTests.fs` | TOTAL-VERIFY TV-5/TV-11/TV-13, FUZZ (`decodeR...` relation targets) | FUZZ's bki-relation decoding against TV's projection changes |
| `BorrowRelationTests.fs`, `BorrowBaselineProductionTests.fs`, `compiler/borrow-solver.md` | SOLVER, EXITS, TOTAL-VERIFY, FUZZ | census pins (see above); test names stay distinct |
| `MirLowering.fs`, `MirAsync.fs`, `BorrowBaselineLedgerTests.fs`, `ModeParityTests.fs` | TOTAL-MIR and TOTAL-VERIFY/TM-34 only through shared ancestry | no independent overlap |

### Census

`census.json` is edited by all six heads; five merged textually. Every pinned file edited by more
than one member carries one side's hash after the merge, so the integrated re-pin (BP-R77) is
mandatory, not cosmetic. Member scripts exist (`solver-evidence/census-repin.py`,
`exits-census.py`, `total-mir-census.py`, `total-verify-census.py`); the integration re-pin uses
one recorded script over the merged tree, then `BorrowBaselineLedgerTests`.

### Not resolved in the trial

Nothing was aborted. The trial resolves census pins by taking HEAD's side only; the real merges
take the members' cleared heads as the coordinator orders them.
