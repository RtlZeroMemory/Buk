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

## 2. Merge log

### FUZZ `fede319f2` (READY, member tree `0b0e071b`; BP-R126 merge on READY)

- Merge commit `2e2ecbd21` (`--no-ff`), clean: no conflict. FUZZ carries SOLVER M1 `ff090932b`;
  SOLVER's later head arrives in its own merge.
- Build: full Release rebuild through `machine.ps1 -Class light`, 0 warnings, 0 errors. `grants` PASS.
- FUZZ notes carried here: (1) `check` fails on FUZZ's tree only on SOLVER's `solveBoundaryLoans`
  size (BP-R125); SOLVER's split arrives with its merge and the integrated `check` must pass.
  (2) `harness-test` failed in FUZZ's worktree with "Access is denied" starting pwsh after the
  S3-slot self-tests (infrastructure); rerun on this tree below.
- FUZZ rows left to the integration writers:
  - Gate-table rows (BP-R72): applied to the landed `borrow-baseline-001/gate-table.md` and
    measured once all Sprint 2 members are merged. The fuzz-policy sentence already names the
    borrow-program exception (200 of 500, 40 %, BP-R78); no correction needed.
  - L1-L3 coverage rows (`PriorBackedBy`, `Reclaimed of TypeId`, CRS1 Change-source `backed_by`)
    extend the targets with Sprint 4 facts (RELATIONS, OWNERSHIP, RESIDUALS). None of them exists
    on the Sprint 2 tree. **Moved (BP-R136)** to the Sprint 3/4 integration, which merges
    RELATIONS, OWNERSHIP and RESIDUALS; that integration writer owns them.
- Focused selection `Category=Fuzz|FullyQualifiedName~DenseParityTests` on the merged tree:
  28/28 Production (`.buk/test-results/e211e9025fa64318984c4ec3eff473a4/k3nig_NULLPTRXDE_2026-10-16_23_19_13_net10.0.trx`)
  and 28/28 under `BUK_VERIFY=shadow-assert`
  (`.buk/test-results/142e58ca9ffc48b99747330312306db6/k3nig_NULLPTRXDE_2026-10-16_23_22_31_net10.0.trx`);
  classes FuzzTests and DenseParityTests.
- `harness-test` (once, through `machine.ps1 -Class light`): **reproduces**. Every step through
  truth and the S3-slot acquisitions passes; it then fails in the Windows kill-on-close self-test
  (`tools/harness-state.ps1`, the `$bound = [Diagnostics.Process]::Start($start)` that starts pwsh
  with `-EncodedCommand`): "Access is denied" starting pwsh with the worktree as working
  directory. The same start (pwsh, `-NoProfile -NonInteractive -EncodedCommand`, no shell
  execute, redirected output) succeeds from an ordinary agent shell, so the denial depends on the
  harness-test process state at that point, not on pwsh or the encoding. `tools/` is unchanged by
  every member (last edit `767c1c407`). Log in the ignored `.buk/harness-test-int.log`.
  **Disposition (BP-R136): infrastructure.** The agent-launched process already sits in a job
  object, so the self-test's child cannot be started into the kill-on-close job. `harness-test`
  is a maintenance command that `validate` does not run, and `validate` binds kill-on-close with a
  non-fatal warning (`harness-state.ps1` `Enable-ProcessTreeKillOnExit`). Not a regression; not an
  integration owner; not fixed here. Reproduction: from an agent-launched shell in this worktree,
  `pwsh -NoProfile -File F:/Buk/.buk/orchestration/borrow-programme/tools/machine.ps1 -Class light -Command "pwsh ./tools/buk.ps1 harness-test"`.

### Successor CORE-INT-2 (BP-R138)

CORE-INT-1 stopped at the weekly usage limit. Its uncommitted record edits and the re-pin script
were committed unchanged as `8daef0c51`. Merge orders (coordinator, BP-R126 adjusted): the four
IMPLEMENTED heads below, in the int-c1 order; later READY or FIXED heads are re-merged.

### SOLVER `3e808359b`

- Merge commit `98f212808`, clean.
- Semantic conflict with FUZZ: SOLVER M2 (T2.6) makes `Relations.solve` return
  `Result<RelationSolution, RelationCapacity>`; FUZZ's `FuzzRelation.solveOnce` and the
  DenseParity reference test still read a bare solution. Resolution `45a2bf338`: both solve
  through `RelationSolve.admitted` (TestHelpers), which raises the refusal's BND001 text, so a
  budget refusal stays a fuzz finding exactly as the former throw was. FUZZ's semantics are
  unchanged; SOLVER's API stays the one owner.

### EXITS `728524c42` (T2.12b)

- Merge commit `339d92c2f`. Textual conflict: 23 hunks in `census.json`, all sha256 pins.
  The first resolution took HEAD's whole file and so dropped EXITS's non-conflicting census rows;
  `d9c767272` restores the three-way result with only the 23 pin hunks resolved to HEAD.
- `MirContracts`: EXITS added an Imports `targetShape` lookup for MIR027 ("TV-3's targetShape
  replaces this one at integration"); resolved in the TOTAL-VERIFY merge below.

### TOTAL-MIR `97a96f8fc`

- Merge commit `651e5b2f9`. `census.json` conflicted on inserted rows (EXITS's and TOTAL-MIR's
  new cases at the same position) and on the provisional accounting. Resolved by the recorded
  JSON three-way merge `integration-census-merge.py`: objects key by key, rows and cases by
  `id` (source files by `path`), a member's new entries after their predecessor, hash pins to
  HEAD (re-derived by the re-pin), provisional counts take both deltas (the ledger test
  re-derives them); any other disagreement stops it. Check: the result holds exactly
  HEAD's cases plus TOTAL-MIR's new ones minus the one case TOTAL-MIR retired, and every entry
  equals one side's.

### TOTAL-VERIFY `0bcbee785`

- Merge commit `21750b2cb`. `census.json` merged textually; the JSON merge script gives the
  identical document.
- `MirContracts` (MIR027): two hunks. Kept TV-3's side whole: one `targetShape` lookup (owned
  body or import), the shared `classifier`, and `refinesConformanceMember`. EXITS's
  `targetHoldsNoView` wrapper goes; EXITS's T2.12b intent (an imported member's shape) is
  TV-3's lookup verbatim. The file now equals TOTAL-VERIFY's.

### Integration items done after the merges

- **P3-6** (`c9fb1ef80`): `BorrowCalls.deriveTerminatorCallReadings` reads every call through
  `BorrowForms.terminatorCall`, the one terminator call partition; owner creation keeps its
  storage relation and creation contract. `f05b853b3` is Fantomas over merged members' lines.
- **Census affinity gap** (`594ac9bd6`): three `development/test-affinity.json` rules select
  `Category=BorrowBaselineLedger` for every census-pinned tracked path (source files, case
  inputs, historical pins), and the ledger test `every census-pinned path selects the
  reconciliation tests` fails on any unselected pin.
- **Soundness record** (rev-sound-int round 3 N1): condition 3 reads "`CallerRetained` and
  Change targets".
- **BP-R77 re-pin** (`630977f90`): `integration-census-repin.py 6383be76b --apply`; every drift
  explained by a changed path; a second run reports no change. Output in
  `integration-evidence/census-repin.txt`.

### Focused evidence on the integrated tree (`1212b03d8`, code as of `630977f90`)

Full Release build through `machine.ps1` (0 errors), `grants` PASS. One combined selection of every
member's focus, both modes:
`FullyQualifiedName~BorrowRelation|Category=PerfParity|Category=BorrowCore|FullyQualifiedName~MirRenumberingDense|FullyQualifiedName~relation budget|Category=Fuzz|FullyQualifiedName~DenseParityTests|Category=BorrowBaselineLedger|DisplayName~borrow-core|DisplayName~view-replace-result|FullyQualifiedName~MirVerifierTests|FullyQualifiedName~MirBorrowTests`.
- Production 1422/1422 (`.buk/test-results/be617e945b3640ef8633bcaa46188eb9/k3nig_NULLPTRXDE_2026-10-17_00_23_50_net10.0.trx`).
- `BUK_VERIFY=shadow-assert` 1422/1422 (`.buk/test-results/f4e5f5eb553d43a89fb02d5df63e404b/k3nig_NULLPTRXDE_2026-10-17_00_33_48_net10.0.trx`).
- Classes include MirVerifierTests 217, BorrowRelationTests 157, BorrowRelationNativeTests 76,
  BorrowBaselineLedgerTests 93 (with the new affinity guard), FuzzTests 16, DenseParityTests 9,
  MirBorrowTests 53, the PerfParity families and 82 corpus cases over the 16 shards.
- `Slice=architecture` 192/192 (`.buk/test-results/d3c1dc7e2d624253856e8a0e8219e5ff/k3nig_NULLPTRXDE_2026-10-17_00_43_55_net10.0.trx`).

### x1-family pins (C33 x1 family with TV-1 HIR054 on one tree)

rev-c33-anchors F-b: on the soundness tree the x1 family stopped at HIR054; with C33 and
TOTAL-VERIFY's TV-1 together it reaches the borrow checker. The reviewer's probes
(`F:/rv1/allint/x1*`) are pinned as corpus cases:
- `fail/borrow-core/c33-x1-token-claim-returned-scratch.buk`: SEM351 @ 74:5;
- `fail/borrow-core/c33-x1c-shared-returned-scratch.buk`: SEM351 @ 73:5;
- `run/borrow-core/c33-x1-token-claim-returned-valid.buk` and
  `run/borrow-core/c33-x1c-shared-returned-valid.buk` (state in the caller's storage,
  `Reserve(2)`): exit 42.

All four pass in Production (`.buk/test-results/8d25127eeb2a4eb082c24ff830b9e861/k3nig_NULLPTRXDE_2026-10-17_01_26_58_net10.0.trx`),
under `BUK_VERIFY=shadow-assert` (`.buk/test-results/911302375248467d885ced2a90045c88/k3nig_NULLPTRXDE_2026-10-17_01_28_06_net10.0.trx`)
and with `BUK_RUNTIME_ORACLE=poison-quarantine-v1` in the test process, so the run cases are
oracle builds (BP-R139; `.buk/test-results/d5386bcb04844941ad945fb391e05179/k3nig_NULLPTRXDE_2026-10-17_01_29_15_net10.0.trx`).
The SEM351 text still names `'storage'` as the outliving region (F-b's region naming); that
wording belongs to WITNESS's diagnostics, not to this pin.

### EXITS `8a024e01a` (T2.12c)

- Merge commit `44f146ff0`. Conflict in `BorrowBaselineLedgerTests` (the BP-R28 probe block):
  EXITS turned the move-replace-slot MIR032 assertion into the located SEM351 (T2.12c: the Replace
  result keeps its referent's backing) inside the old internal-failure loop; TOTAL-VERIFY had
  already re-adjudicated the loop's other entries (BKI201 exports accepted and run 42, ABI002
  moved to RuntimeOracleTests). Kept EXITS's SEM351 assertion and TOTAL-VERIFY's loop; dropped
  HEAD's MIR032 assertion and EXITS's copy of the old loop.

### TM-34 side branch `ddfaf4acd` (BP-R123)

- Merge commit `0881120e0` (pushed only after the proof below). It adds the
  `MirLowering.freshResultOwner` MutView.Replace arm and the c2/q1 fail pins. In the same merge:
  EXITS's hand-over `fail/borrow-core/view-replace-result-into-list.buk` (SEM351 @ 62:26, a CRS1
  residual beside `fail/memory-safety/claim-change-to-change-store`, owner RESIDUALS) replaces
  the side branch's `run/borrow-core/view-replace-result-into-list.buk` (the same program, pinned
  42 before T2.12c), and `fail/borrow-core/view-replace-result-returned-scratch-escape.buk`
  (SEM351) is added. The run twin `view-replace-result-returned` is not added (MIR062 under EXITS
  triage).
- Proof: build, grants, `DisplayName~view-replace-result|DisplayName~borrow-core-exits|Category=BorrowBaselineLedger`:
  134/134 Production (`.buk/test-results/60248513428949a3a46e41afc93833cb/k3nig_NULLPTRXDE_2026-10-17_02_25_47_net10.0.trx`)
  and 134/134 shadow-assert (`.buk/test-results/43f42b546eb54514b3b08b2593277a38/k3nig_NULLPTRXDE_2026-10-17_02_34_10_net10.0.trx`).
  c2, q1, into-list and returned-scratch-escape are SEM351 in both modes; the reduced BP-R28
  move-replace-slot probe is SEM351 with TM-34 on the tree.
- **TM-34 positive pin (BP-R154).** `run/borrow-core/view-replace-result-local-owner.buk`: a
  List element's `slot.Replace(take e)` passed by take to a local consumer that reads and drops
  it (not stored, not returned). 42 in Production, shadow-assert and an oracle build
  (`.buk/test-results/{ad0bc1597ae64236880242a4bc45125d,c82148c0ffec4d738d7b92c430916209,189dbe1d98f24d3cb150b89313fc041b}/`).
  On origin/main (base worktree `core-int2-base-6383be76b`, borrow-matrix snapshot through its
  `bukc-host`) the same program is the internal error MIR032 "implicit Take requires Copy", so
  the case discriminates. Probe siblings (`.buk/int2/vr/`): the let-bound form already runs 42 on
  both compilers; `a.Replace(take e).Get()` and a match-arm `let old = …; old.Get()` are SEM202
  on both compilers alike (no move).

### SOLVER `b91c9efd7` (READY, tree `7a9a57a8`)

- Merge commit `d7fbecd8f`, clean; matrix only since `3e808359b`. Carried: the T2.6d/T2.7e
  pathology timing (coordinator, quiet window before S3, on this tree); SOLVER's goldens
  t3-7/t4-11d/t4-5/borrow-baseline-live are already re-captured on its branch and merged.

### Census adjudications on the integrated tree

`integration-census-adjudicate.py` (idempotent; its new case entries take identity and header from
`tools/borrow-matrix.ps1 census`): `integration-observation/BP-R28/move-replace-slot-MIR032`
(TOTAL-MIR; REPAIR, the four Replace pins cited) and SOLVER's member adjudications
(`claim/C05/T2b`, `member-observation/SOLVER/raw/C09-product` and `C09-ceiling`,
`plan-disposition/RELATION-BUDGET-CAPACITY-001`), each REPAIR, status open with the one gap
`current-execution-in-ledger`. The re-pin script reports no change afterwards. Ledger
93/93 under shadow-assert (`.buk/int2/ledger.log`); the Production rerun follows below.

### Re-merges of READY and FIXED heads

- SOLVER `c74685e69` (FIXED, CLEARED by rev-solver r2) -> `bb16811c8`: census pins only
  (JSON merge).
- TOTAL-MIR `e4208f41d` (READY) -> `4f504efee`, clean: it adds `7b760e985` (exhaustive matches
  replace catch-alls in `BorrowIssue.staticViewOperand` and `BorrowModel.elementStores`) and
  matrix records.
- FUZZ `b5a8d26a9` (FIXED) -> `ee31328be`, clean: re-sealed bki route, GenuineTwin counts, fuzz
  verdict fixes, the FuzzSoak category.
- TOTAL-VERIFY `540070a28` (READY) -> `c12689b11`. `BoundFlow.PatternProjections`: TOTAL-VERIFY's
  side (the pattern projections moved into the exhaustive site match; HEAD differed only by the
  Fantomas pass). `census.json`: JSON merge; TOTAL-VERIFY's deletion of the GeneratedNameTests
  known-defect case wins over HEAD's pin-only change of it (the merge script takes a member's
  deletion when HEAD changed only pins). The adjudication script and the re-pin were rerun.
- `BorrowCalls.readsContract` (EXITS T2.12b) matched invoke terminators with a catch-all, which
  `FactProducerGateTests` (core borrow producers keep only allowlisted catch-alls) refuses on the
  merged tree. Rewritten on `BorrowForms.terminatorCall`: a call through a callable value or an
  interface slot reads its contract, and an invoked result asks the same of its predecessor's
  terminator call (the same five terminators as before).

### Sprint 2 integration gate (BP-R73) and the OWNERSHIP probe classes

Borrow-matrix snapshots of the probe set (`.buk/int2/r73/`; TOTAL-VERIFY's probes, the matrix
valid twins, OWNERSHIP's w3 probes) in Production and `BUK_VERIFY=shadow-assert`, each in
source-path and published-artifact library modes, on `cd0eea0a5`:
- n1, n1b (two-package), wt-look, wt9, v6 and v6b: SEM351 in all four configurations.
- Valid twins wt-look, wt9 and v6b: accepted, exit 42 in an oracle build (the matrix engine
  captures the `poison-quarantine-v1` completion). n1b-valid is SEM351: the documented CRS1/CB1
  false rejection, RESIDUALS's row (TOTAL-VERIFY's matrix note; FINAL-INT rechecks it with CRS1).
- OWNERSHIP c33-sound-sf n1/n1b (MIR019 on ffe430cce and on OWNERSHIP's branch): SEM351 in all
  four configurations here; no internal error.
- OWNERSHIP c33-precision p17-map-collect-captured-claim: Production accepts, 42 oracle-clean;
  shadow-assert fails closed at Instantiated (`rule:BorrowedResultEscape`, SEM351). Census row
  `internal/p17-map-collect-captured-claim-shadow-instantiated` (REPAIR, open, owner
  BORROW-PRECISION-001 REPAIRS) with the probe at `probes/p17-map-collect-captured-claim.buk`.

### Numeric policy

`numeric-policy -Strict` on `cd0eea0a5` (heavy wrapper): production mirWork **5,466,510** =
origin/main 5,344,379 + SOLVER's ruled delta +122,131 (BP-R109) exactly; no other member merged by
then moved it. The later soundness fixes do (solver-evidence review F3): see "Final candidate
evidence" below. The final value, measured at `e8e4661a2` and landed unchanged at `6560eba58`, is
5,466,796: BP-R201 removed the +14,672 the final candidate `77cfc6e42` measured (5,481,468).

### Interaction check against origin/main (BP-R38)

`tools/borrow-matrix.ps1 snapshot -Path tests/borrow-matrix` under `BUK_VERIFY=shadow-assert`,
3,193 cases on both compilers: origin/main through the base worktree's `bukc-host`
(`F:/Buk-worktrees/core-int2-base-6383be76b`, left for the owner's cleanup) and the candidate
in-process (`cd0eea0a5`). 13 verdict moves, no text-only change:
- 9 in TOTAL-VERIFY's new `total-verify/` cells: internal errors on origin/main that the member
  fixed (c33-wt-look-valid and c33-wt9-valid 42; tv11-sf-iterator-generic-count, tv12-sf-cleanup-
  owner-holds-shared 42, tv12b-sf-returned-committed-take 41; tv11-n1b-sf-generic-step-export
  SEM351; tv4-sf-default-live-after-write SEM202; tv4-sf-default-stated-violated SEM358;
  tv11-sf-iterator-generic-step SEM358, TOTAL-VERIFY's documented source-free false rejection).
- 2 base tool-errors that run 42 on the candidate (`g1b/fx02-n-parent-local-change`,
  `g1b/runtime-v-body-look-write-after-spawn`): the base's command-line route, not a verdict.
- **2 undocumented regressions** on main cases (both fail closed, no wrong code):
  `g10b/g10b-sf-closure-owner` accepted 42 -> SEM358, and
  `g10b/sf-scratch-claim-token-put-valid` accepted 42 -> MIR062 "invalid inferred relation
  summary ... inference failed". Bisect (each point built in the base worktree, both cases
  snapshotted through its `bukc-host`, shadow-assert): accepted at `d9c767272` (SOLVER, FUZZ,
  EXITS T2.12b), at `651e5b2f9` (+ TOTAL-MIR) and at TOTAL-VERIFY's head alone; regressed at the
  TOTAL-VERIFY merge `21750b2cb`, also with EXITS's side of `MirContracts`. So it is the
  interaction of EXITS T2.12b with TOTAL-VERIFY, not the MIR027 resolution and not P3-6. Routed to
  EXITS (BP-R157/BP-R158).

### Fuzz controls on the integrated tree (gate rows, BP-R72)

On `cd0eea0a5` (tree `4601ba20`), heavy wrapper, records in `integration-evidence/fuzz/`:
relation-exclusive-write case 456 and authority-liveness case 744 (of 10,000, verdict),
bki-relation-boundary-admission case 0 (of 2,000, admitted-invalid), h08-call-access detected,
borrow-program-exclusive-write case 150 (of 200, wrong-code; the production replay of all 502
cases is clean). The first attempt failed before running: Git's `tar` was first in the shell's
PATH (infrastructure; rerun with `C:\Windows\System32` first). The rows are applied to
`borrow-baseline-001/gate-table.md` ("Fuzz target rows"), citing FUZZ's soak records, including
`soak-bki-4.json` (131 of 100 source-deleted consumer runs).

### Disk (infrastructure)

The combined focused run and `check` on `c12689b11` failed with "There is not enough space on
the disk" (F: 1.3 GB free, machine-wide). Not a code result; rerun after the coordinator's
prune (BP-R161).

### EXITS `72793eafb` (BP-R158/BP-R159 step 1)

- Merge commit `24bf6b081`. `BorrowCalls.readsContract`: kept the integration form (one terminator
  partition through `BorrowForms.terminatorCall`, BP-R165) over EXITS's exhaustive terminator
  match. `census.json`: JSON merge.
- The two g10b regressions are now documented moves: `g10b-sf-closure-owner` runs 42 again (the
  closure-only export skip) and `sf-scratch-claim-token-put-valid` is EXITS's SEM358 REPAIR re-pin.
  EXITS's new two-package fail pin `g10b/sf-generic-replace-result-escape` (SEM358) is wrong code
  on origin/main; census row `residual/generic-replace-template-empty-contract`.
- `fail/borrow-core/view-replace-result-returned-scratch-escape` (EXITS's hand-over case, not on
  EXITS's branch) moves from the caller's SEM351 to Swap's stated relation SEM358 @ 58:5: still
  rejected. A rebuild without P3-1 gives the same, so it is EXITS's step 1; re-pinned with a note.
- `members/tv20-entryprojection-experiment.diff` (TOTAL-VERIFY's record) had whitespace-only
  lines that fail `git diff --check`; those lines are now empty.

### rev-total-verify P3s (`448c4fa9d`)

- P3-1: TV-16's exchange special case in the HirViewSet/Replace arm of `MirLowering` is deleted;
  the nested exchange's old payload is a fresh result owner (TM-34), so `transferredArgument`
  moves its carrier. tv16-nested-exchange-{generic,uncalled} run 42 natively and in an oracle
  build; the scratch twins stay rejected; `run/borrow-core/view-replace-result-sink-take`
  (`Sink(b.Replace(take e))`) runs 42 in Production, shadow-assert and an oracle build.
- P3-3: comment references TV-19 and `patternProjectionType`.
- P3-5: census row `internal/var-holder-field-box-get-view-MIR070` (REPAIR, open, owner
  BORROW-CORE-001 TOTAL-VERIFY follow-up) with its probe `probes/var-holder-field-box-get-view-MIR070.buk`
  (MIR070 in both modes, as is the generic form a2-tv19-box-unused) and its ledger required variant.
- Census counters: the JSON merges summed deltas; the adjudication script now re-derives the kind
  histogram (`507217f8c`) and every row counter by the ledger's definitions (`36fd136ab`).

### TOTAL-MIR `c185f48d8` (FIXED P1-1) and EXITS `635aed6ac` (BP-R160a)

- `a93da09fa`: BP-R117(b) reverted fail-closed (no `coveredBacking`); the four list-span-token run
  cases became member probes (MIR061, census row reopened). `272f134ae`: EXITS's
  `recoverLoadedLocal`/`recoverCallRetentions` fix with the pins
  `fail/borrow-core/view-replace-result-inline-local-store` (SEM329) and
  `run/borrow-core/view-replace-result-inline-local-close` (42), census row
  `soundness/replace-result-retained-referent-backing`.

### Candidate verification (`272f134ae`, census counters `36fd136ab`)

Production and `BUK_VERIFY=shadow-assert`:
- t3 (REV-TOTAL-MIR `t3-inline-replace-local-then-store`): SEM329. a1
  (`a1-scratch-old-into-outer`): the internal error MIR061 (fail-closed, never accepted), as are
  TOTAL-MIR's member probes.
- BP-R73 gate, both library modes: unchanged (n1, n1b, wt-look, wt9, v6, v6b SEM351; valid twins
  42 with the oracle; n1b-valid the CRS1 residual; p17 the open REPAIRS row).
- REV-TOTAL-MIR b2 (`b2-closure-capture`) is accepted with a poison exit (wrong code): the general
  closure-capture hole that exists on origin/main, routed by the coordinator to FINAL-INT (EXITS).
- Corpus `DisplayName~borrow-core|tv16-|c33-x1|view-replace` passes in both modes; the run cases
  pass in an oracle build (71/71, `.buk/test-results/1a064d158c99456296f782c492c0eaf3/k3nig_NULLPTRXDE_2026-10-17_08_47_55_net10.0.trx`).
- BorrowBaselineLedger 93/93 Production (`.buk/test-results/ffdaa73554bf4ed39f2d10158bad4d88/k3nig_NULLPTRXDE_2026-10-17_09_45_54_net10.0.trx`)
  and 93/93 shadow-assert (`.buk/test-results/9e825888794f402b9f86f8a43683f177/k3nig_NULLPTRXDE_2026-10-17_09_50_08_net10.0.trx`).
- Still to run (CORE-INT-3): the full borrow-matrix compare against `.buk/int2/snap-base`, `check`,
  then the pre-check after PRECHECK GO.

### EXITS `dabe5587b` (BP-R160b, BP-R172) and the gate fix (CORE-INT-3)

- `89a0a5b2a`: `--no-ff` merge of EXITS `dabe5587b`, the general closure-capture rule in
  `BorrowIssue.capturedStoreRetentions` (since `f8f43f2e2`; first in `callRetentions`) (a closure's store of a captured value keeps its allocation
  backing). It fixes the scratch-escape miscompile on origin/main that REV-TOTAL-MIR's b2 showed:
  b2 and b2x become SEM329; pins `fail/borrow-core/closure-take-capture-{replace-result-escape,scratch-box-escape}`
  and `run/borrow-core/closure-take-capture-{scratch-local-valid,storage-valid}`; census row
  `soundness/closure-take-capture-scratch-backing`. Only the census conflicted: resolved by
  `integration-census-merge.py dabe5587b`, `integration-census-adjudicate.py` and
  `integration-census-repin.py 6383be76b --apply` (no pin change).
- `check` on `68af6a411` and `89a0a5b2a` failed two `FactProducerGateTests` ratchets in EXITS's code:
  the catch-all in `MirRelationInference` `inferFrom/replacedBacking` (BP-R158 step 1, merged at
  `24bf6b081`) and `BorrowIssue.callRetentions` over the 150-line ceiling after `dabe5587b`. On the
  coordinator's order the owner fixes them: EXITS's behaviour-preserving fix head is merged below.
  (The two integration patches `1e2ec997a` and `8d0bb4c64` are reverted at `f10dc121c`.)
- `27057c5bb`: `--no-ff` merge of EXITS `f8f43f2e2` (no conflict): `replacedBacking` reads through the
  exhaustive `MirOperation.payloadWrites`, and the b2 rule is `BorrowIssue.capturedStoreRetentions`.
  `check` PASS (FactProducerGate 34/34).

### Diagnostic evidence on `27057c5bb` (superseded by the final candidate)

- Full borrow-matrix snapshot (BP-R157), `BUK_VERIFY=shadow-assert`, 3193 cases, against the stored
  `.buk/int2/snap-base` (origin/main `6383be76b`; the base worktree's bukc-host has since moved to
  `21750b2cb`, so the stored snapshot is the base, never a re-run). 12 verdict moves, all documented:
  the nine TOTAL-VERIFY cells (c33-wt-look-valid, c33-wt9-valid and tv12-sf-cleanup-owner-holds-shared
  42, tv12b-sf-returned-committed-take 41, tv11-sf-iterator-generic-count 42, tv11-n1b-sf-generic-step-export
  SEM351, tv4-sf-default-live-after-write SEM202, tv4-sf-default-stated-violated SEM358, and
  tv11-sf-iterator-generic-step SEM358, TOTAL-VERIFY's documented false rejection); g1b fx02 and
  runtime-v-body-look-write-after-spawn from base tool-error to 42; and g10b/sf-scratch-claim-token-put-valid
  42 to SEM358 (`residual/generic-replace-template-empty-contract`). New cell
  g10b/sf-generic-replace-result-escape SEM358 (the same row; main accepted it); tv19-sf-generic-change-receiver-unused-binding
  left the matrix for a member probe (`internal/var-holder-field-box-get-view-MIR070`). 0 text-only moves.
  `.buk/int2/snapdiff-int3.txt`.
- numeric-policy -Strict: mirWork 5,466,796 (5,466,510 + 286: EXITS BP-R160a), compliant.
- FullSuite under shadow-assert: 12,261 of 12,271
  (`.buk/test-results/9b696989b0b14fd7af1352f1ec461e0a/k3nig_NULLPTRXDE_2026-10-17_11_08_49_net10.0.trx`).
  Six load-timing failures pass alone (`.buk/test-results/68661afe6ea14f4d9739263927b40205/`): three
  CompileHostTests, WorkerEmission jobs 8, RuntimeOracle linearity, the 50-cycle heap plateau. Real:
  FfiTests SwapSlot[T] SEM358 (BP-R187, TEMPLATE); ThreadCaptureCleanupNativeTests "joining
  ThreadHandle…" MIR062 in both modes (routed to the coordinator); DenseParity t3-7 (solver-evidence
  F2); BorrowMatrixSampleShard2 on tv11-sf-iterator-generic-step's unmarked false rejection.

### Core-integration review r1 and BP-R188 (records)

- **CLOSEOUT-C `17b0778a6`** cherry-picked with `-x` (BP-R176, BP-R188; no conflict):
  `BorrowIssue.writeTokenRetentions.keeps` keeps a token-holding aggregate's other parts' allocation
  backing. Pins `fail/memory-safety/scratch-claim-container-token-pair-{literal,local}-sibling` (SEM329)
  and `run/memory-safety/scratch-claim-container-token-pair-literal-sibling-outer-valid` (42), 3/3 in
  both modes with the returned-scratch-escape pin (`.buk/test-results/eb5df0c8…`, `f7903e5a…`). Census
  row `soundness/token-aggregate-sibling-allocation-backing`.
- **P2-2** re-owning, by `integration-census-adjudicate.py`: `residual/generic-replace-template-empty-contract`
  to BORROW-PRECISION-001 CLOSEOUT-B; `internal/var-holder-field-box-get-view-MIR070`,
  `internal/p17-map-collect-captured-claim-shadow-instantiated` and
  `internal-error/replace-return-explicit-contract-MIR062` to BORROW-PRECISION-001 CLOSEOUT-A.
  `roadmap/slices/BORROW-PRECISION-001.md` § Members now names REPAIRS and CLOSEOUT-A/B/C/TRUST.
- **P3-1** the BP-R28 reason text names the real pins. **P3-2** returned-scratch-escape's `Swap` states
  `backed_by(result, from, spare)`, so the pin is the caller-side T2.12c SEM351 @ 86:9 again; the
  two-atom imprecision is `precision/replace-result-upper-bound-includes-replacing-value`
  (BORROW-PRECISION-001 RELATIONS, BP-R185). **P3-3** the ledger test is "BP-R28 census probes keep
  their adjudicated verdicts". **P3-4** the closure-capture row, pin header and this record name
  `capturedStoreRetentions`; its valid twins are the pins and the two escapes its `unsafeTwinRefs`.
  **P3-5** decision-log CALLER-DEFAULT1. **P3-6** `integration-census-merge.py` reports an entry HEAD
  deleted and the member changed as a conflict.
- **FUZZ review P3 notes (rev-fuzz-2 r2):** P3-A `violationMustBeRefused` classes an exclusive `p1`
  source on a narrower path as weakened (0 occurrences at seed 1); P3-B `Invoke-BorrowProgramFuzz`
  kept `matrixExits` out of the verdict and counted records with twins (FUZZ `db81e19b7` moves the
  gate row to program units and records `runSeconds`); P3-C the new `Test-FuzzCommand` verdict cases
  run only inside `harness-test`, which stops at its recorded "Access is denied" infrastructure
  failure; the solver-evidence reviewer ran the verdict block by AST extraction (PASS).

### EXITS `1df309950` (BP-R179) and the probe check

- `0aea302a5`: `--no-ff` merge of EXITS `1df309950` (code `6cee43b7f`): `BorrowRecovery.recoverValue`
  follows a compiler-known view into its operand when the root holds no view (FollowsViewedBacking);
  pins `bp-r179-*`, census row `soundness/replace-result-token-lineage-backing`. Only the census
  conflicted (merge, adjudicate and repin scripts; no pin change). EXITS's DenseParity adjudication:
  across the 100 golden rows no admission or conflict set changed; g10b2b differs only in one LoanId
  number (26 to 30) and in work, so t3-7 is re-captured on the final tree.
- Probes on the merged tree, in Production and shadow-assert, native and in an oracle build
  (`.buk/int3-probes/snap-*`): a1 (`bp-r117b-rev-a1-scratch-old-into-outer`) and RELATIONS's
  `fn2-a1-change-token` are the internal error MIR061 in all four cells (fail-closed; the open REPAIR
  row `internal/list-span-box-token-call-MIR061`); the core-soundness reviewer's q01-q03, q04, q06,
  q09, q10, a04, c02 and w04 are SEM329, w05 SEM351, w03 SEM202, and the controls q05 SEM130, q07
  SEM152, q08 SYN013 and w06 SEM164, in all four cells. Nothing is accepted.

### TEMPLATE `8412dc3ce` (BP-R187, BP-R175, BP-R191)

- `--no-ff` merge, no conflict. `MirFacts.openTemplateType` (a type parameter, or an application with
  no layout such as `I.Item`) lets a Replace-returning template infer ExclusiveBorrow plus
  BackedBy(result, token): FfiTests SwapSlot[T] and g10b/sf-scratch-claim-token-put-valid run 42 again,
  total-verify/tv11-sf-iterator-generic-step runs 42 (CLOSEOUT-B's TV-11 port), and
  g10b/sf-generic-replace-result-escape is SEM351 at the caller. New pairs g10b/sf-assoc-item-replace-{valid,escape}
  and closeout-b/sf-iterator-generic-step-scratch-escape. The census row
  `residual/generic-replace-template-empty-contract` is now TEMPLATE's repair in this sprint
  (adjudication script), no longer re-owned to CLOSEOUT-B.

### EXITS `de15973fd` (BP-R193) and the size-ceiling lift

- `d262c2ea7`: `--no-ff` merge of EXITS `de15973fd`. In `BorrowExports.verifyResultContract`, an
  Explicit contract stating no relation, for an allocation-backed result with no view or callable and
  an undetermined reading, goes to the caller default; a determined reading is still compared (SEM358).
  Pin `run/borrow-core/bp-r193-thread-join-payload` (42). Conflicts: the census (scripts) and the
  header of `g10b/sf-generic-replace-result-escape`, where both TEMPLATE and EXITS re-pinned SEM351 at
  the caller; TEMPLATE's text is kept with one line naming BP-R193. TEMPLATE's
  `sf-scratch-claim-token-put-valid` pin (accept 42) is kept.
- `check` then failed "borrow functions stay within the size ceiling": TEMPLATE's TV-11
  `callerDefaultCovers` plus EXITS's BP-R193 arm put `verifyResultContract` over 150 lines. As an
  integration fix (the coordinator's standing order), `callerDefaultCovers` moves unchanged to a
  module-level private function taking the recovery, `canCarryBorrow`, the function and the lazy
  inference; it is still evaluated only at the same `&&` operand.
- With the lift: `check` PASS; the focused selection (BorrowBaselineLedger, FfiTests generic Replace,
  ThreadCaptureCleanupNativeTests, the bp-r193, bp-r179, closure-take-capture, view-replace-result and
  token-pair corpus pins) 142/142 in Production
  (`.buk/test-results/e06c2926338849d194b367e1fa2a78a2/k3nig_NULLPTRXDE_2026-10-17_18_47_39_net10.0.trx`) and
  142/142 under shadow-assert (`.buk/test-results/4e06ff9f63184ff99a8adabcd3a645a4/k3nig_NULLPTRXDE_2026-10-17_18_51_25_net10.0.trx`):
  FfiTests SwapSlot[T] and the ThreadCapture "joining ThreadHandle" test pass again.

### Known main holes; one newly reachable instance (p17u)

- **BP-R196, `soundness/template-open-item-backing-production`** (open, owner BORROW-PRECISION-001
  CLOSEOUT-B; a landing blocker of FINAL-INT, the programme's final landing). A scratch-backed Shared
  retained into Map items whose `Collect(in: storage)` result leaves the region: the
  CollectIntoList/CollectStep templates see `I.Item` as opaque at SemanticGeneric, so their published
  backing omits the item's captured backing.
  - `probes/p17w-scratch-shared-retain-collect-count.buk` is wrong code on main too: Production
    accepts it on main and on Sprint 2 alike.
  - `probes/p17u-scratch-shared-retain-collect.buk` was main's fail-closed HIR054, an unrelated earlier
    internal error. Sprint 2 removes that error, so p17u is now Production wrong code through the same
    hole: the one instance this sprint makes newly reachable.
  - On this candidate both are accepted in Production with exit 125 (oracle violation) and fail closed
    with an internal error under shadow-assert at Instantiated (`.buk/int3-probes2/snap-*`).
  - Sprint 2 lands without it (coordinator ruling, the r3-pair-sibling-list policy): main stays exposed
    to the same class through p17w either way, while Sprint 2 closes many main miscompiles (T2.12b/c,
    BP-R160a/b, BP-R176, BP-R179). The fix generalizes TEMPLATE's open-type rule (BP-R196(b)) on FINAL-INT.

### DenseParity t3-7 (solver-evidence review F2)

- `tests/fixtures/perf-parity/t3-7.json`: only the moved row is replaced, under the note `#bp-r160a-r179`.
  `BUK_PERF_PARITY_CAPTURE=1` rewrites the file from a fresh selection (it would have replaced 96 corpus
  keys and dropped the notes), so it was not kept; the actual hash came from the test's own failure.
  EXITS's adjudication over all 100 rows: no admission or conflict set changed; g10b2b keeps SEM329 and
  differs only in one LoanId number (26 to 30) and in work. DenseParity then passes
  (`.buk/int2/int3-parity3.log`).

### Final candidate evidence (`77cfc6e42`, tree `dff48441`)

- **Full borrow-matrix compare (BP-R157)**, `BUK_VERIFY=shadow-assert`, 3,197 cases against the stored
  `.buk/int2/snap-base` (origin/main `6383be76b`; never a re-run of the moved base worktree),
  `.buk/int2/snapdiff-final.txt`. 11 verdict moves, all documented:
  - nine TOTAL-VERIFY cells, from internal-error: c33-wt-look-valid, c33-wt9-valid,
    tv12-sf-cleanup-owner-holds-shared, tv11-sf-iterator-generic-count and (with TEMPLATE's TV-11
    port, BP-R191) tv11-sf-iterator-generic-step accept 42; tv12b-sf-returned-committed-take accepts
    41 (its expectation); tv11-n1b-sf-generic-step-export SEM351; tv4-sf-default-live-after-write
    SEM202; tv4-sf-default-stated-violated SEM358 (census rows of TOTAL-VERIFY's TV-4/TV-11/TV-12 and
    C33's wt rows);
  - g1b fx02-n-parent-local-change and runtime-v-body-look-write-after-spawn, base tool-errors, accept 42.
  - g10b/sf-scratch-claim-token-put-valid keeps accept 42; only its header moved (TEMPLATE re-pin).
  - New cells (TEMPLATE, `residual/generic-replace-template-empty-contract`): g10b/sf-generic-replace-result-escape
    SEM351 (main accepted it, wrong code), g10b/sf-assoc-item-replace-escape SEM351 and -valid 42,
    closeout-b/sf-iterator-generic-step-scratch-escape and closeout-b/sf-default-backing-token-escape
    SEM351. tv19-sf-generic-change-receiver-unused-binding left the matrix for a probe
    (`internal/var-holder-field-box-get-view-MIR070`). 0 text-only moves; no undocumented move.
- **mirWork** (`numeric-policy -Strict`, `.buk/int2/numeric-policy-final.json`): **5,481,468** on this candidate,
  compliant. Superseded: the landed value is 5,466,796 (`e8e4661a2`, `6560eba58`; see BP-R201 below).
  Attribution: 5,466,510 (main + SOLVER, BP-R109) + 286 (EXITS BP-R160a, measured at `68af6a411`
  and again at `27057c5bb`, so BP-R160b adds 0) + 14,672 for the soundness fixes merged after
  `27057c5bb` together (CLOSEOUT-C BP-R176, EXITS BP-R179 and BP-R193, TEMPLATE BP-R187), not measured
  one by one. Each is a soundness or false-rejection repair charge, not a performance change.
- **Landing soaks and controls** (records copied to `integration-evidence/fuzz/final/`, run
  sequentially on the heavy slots; the gate table cites them): relation 100,000 of 100,000 clean;
  bki-relation 20,000 of 20,000 clean with the genuine twin (131 re-sealed variants admitted, 131
  native and 131 oracle runs, 0 problems); borrow-program 500 of 500 programs (1,257 records) clean,
  matrix exits 0. Controls all `detected`: relation-exclusive-write case 456,
  relation-authority-liveness case 744, bki-relation-boundary-admission case 0, h08-call-access, and
  borrow-program-exclusive-write program 112 of 200 (wrong-code, within the 36 min cap), each with a
  clean production replay.
- **Why these soaks carry over to the landed tree** (post-landing note, 2026-10-17). They ran on `77cfc6e42`.
  The code after it changed the borrow checker in two ways only. BP-R201 runs the open-result template
  inference only for templates whose every return is a Replace, which moves no verdict (the g10b,
  closeout-b and total-verify matrix directories equal the final snapshot). BP-R199/BP-R203 add retentions
  for calls inside a terminator operand, which only adds rejections. The full borrow-matrix snapshot on
  the BP-R199 merge shows 0 moves of any kind against the final snapshot. `6560eba58` changed documents
  and a census pin only. No fuzz target's admitted set grows, so the clean soak outcomes and the
  detected controls still hold for the landed tree. The core-solver-evidence r3 review checked this
  carry-over.

### BP-R201: the open-result inference only for Replace templates (integration fix)

- The final pre-check on `c3776807f` (`test -FullSuite` under shadow-assert, 12,294 of 12,295,
  `.buk/test-results/5baebc1e1e27482585680e2db520ba85/k3nig_NULLPTRXDE_2026-10-17_20_04_29_net10.0.trx`)
  failed only QueryTests "MIR materialization capacity interrupts the existing codegen request": the
  plain `Identity[T]` package stopped at `MirGeneric:` instead of `BorrowDiagnostics:`. TEMPLATE's
  scheduler path ran the charged relation inference for every template with an open result type,
  although inference describes only a template whose every return is a Replace of it.
- Fix (coordinator ruling BP-R201; TEMPLATE had rotated): `MirRelationInference.everyReturnReaches`
  is the structural, uncharged every-return reading (through transfers, passes and locals stored once),
  and `replaceExchangeToken` the Replace-exchange reading. `MirSummaryScheduler.inferContract` asks
  `everyReturnReaches replaceExchangeToken` before it runs any inference of an open-result template;
  `inferFrom.typeParameterReplaceResult` and `replacedBacking` use the same two functions, so the
  reading has one owner. The FactProducerGate selectors move with it (allowlist: `everyReturnReaches/*`).
- Evidence: `check` PASS; focused selection (QueryTests, FfiTests generic Replace, ThreadCapture,
  BorrowBaselineLedger, DenseParity, FactProducerGate, the bp-r193/bp-r179/closure-take-capture/
  view-replace-result/token-pair/iterator-generic pins) 286/286 in Production
  (`.buk/test-results/d3e95fd61713431fb4109da06acb6cad/`) and 286/286 under shadow-assert
  (`.buk/test-results/339ababfa0464d2b8766f42fe43d2e4e/`); the matrix directories g10b, closeout-b and
  total-verify (176 cases) in both modes equal the final snapshot (sf-assoc-item pair, put-valid 42,
  sf-generic-replace-result-escape SEM351, tv11-step 42). mirWork **5,466,796**: the whole +14,672 of
  the final candidate was this over-broad inference; CLOSEOUT-C, BP-R179, BP-R193 and TEMPLATE's
  Replace rule charge nothing measurable.

### EXITS `d5e3b37cf` (BP-R199, BP-R203)

- `0873d6562`: `--no-ff` merge, no conflict (git merge and a rebuild here; no binary copied).
  `BorrowCalls.retainingCalls` yields the direct calls in a terminator's operands (checked binary,
  comparisons, branch conditions, nested arithmetic), fixing the main miscompile
  `1 + Put(change h, l.AsSpan())` (UAF). Pins `bp-r199-*` (fail v3, v4, v6, v10, x1-x4; run twins),
  census row `soundness/terminator-operand-call-retention`; census scripts: no change.
- Evidence on the merged tree: `check` PASS; focused selection (the BP-R201 selection plus
  Category=PerfParity, BorrowRelationTests and the bp-r199 pins) 906/906 in Production
  (`.buk/test-results/e27f242d037542cd80fc26c4a08f285b/`) and 906/906 under shadow-assert
  (`.buk/test-results/0dcd2122509a411d809b0197f958bf28/`); DenseParity unchanged. mirWork **5,466,796**
  (`.buk/int2/numeric-policy-r203.json`), compliant.
- Full borrow-matrix snapshot under shadow-assert (3,197 cases, `.buk/int2/snap-r203`): against the
  stored base, the same 11 documented verdict moves, the put-valid header-only move and the same new
  TEMPLATE cells as the final-candidate compare above; against that final snapshot, 0 moves of any kind.
  The bp-r199 programs are corpus pins, not matrix cells, so their rejections show in the focused runs.

### Post-landing follow-ups (recorded on BORROW-FINAL-INTEGRATION-001, 2026-10-17)

- BP-R202 (core-soundness r3 P2-1, a main miscompile identical on main): a direct non-generic call returning
  `MutView.Replace` let a temp-backed old element escape (n05, n05b, n06). EXITS-W6 fixed it after the landing in
  `e2b644f70` (`MirRelationInference`: the access a view-free owner's recovery reaches reads as backing). The fix carries its
  census row `soundness/view-parameter-replace-result-backing` (`members/exits-census.py`), pins `bp-r202-*` and the
  source-free matrix pair `g10b/sf-nongeneric-replace-leak-{escape,valid}`. It reaches main with the Sprint 3-5 integration
  (merge `c5f3c478e` there), not through this sprint's tree.
- BP-R204: the T2.6d/T2.7e pathology timing on the landed `6560eba58` met both gates
  (`integration-evidence/pathology/`, `members/solver.md`, gate table "Chained generics and large functions").
