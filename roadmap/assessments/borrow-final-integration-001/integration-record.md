# BORROW-FINAL-INTEGRATION-001: integration record

Integration branch `slice/borrow-final-integration-001` for Sprints 3 (WITNESS), 4 (PRECISION) and
5 (QUALIFY), ruling BP-R140. Stacked base: origin/main `6383be76b` plus the CORE-INT head
`8daef0c51`, merged at `22518a6cc`.

## 1. Conflict map (Phase 0 trial, 2026-10-17)

A sequential trial on the local branch `tmp/final-int-trial-seq` (from `c6f35cd3c`) merged the
members' pushed heads `--no-ff` in landing order, resolving at the owner where the resolution was
quick. An independent trial on `tmp/final-int-trial`, each member alone over the base, is kept
too. Several heads are WIP; the map is redone for real at each `MERGE` order, and every trial
resolution below is a plan, not yet built or tested.

| # | Member | Head | Sequential result |
| --- | --- | --- | --- |
| 1 | WITNESS | `b9e0b5958` | conflicts: BorrowSolve (3 hunks), census (9 pin-only) |
| 2 | DIAG | `706c383b9` (WIP, item 3) | conflicts: BorrowSolve (1), MirSourceDiagnostics (3), 3 corpus headers |
| 3 | EXPLAIN | `653e4bbbe` | clean after 1-2 (it already merges WITNESS `cdcd2e8f9`) |
| 4 | PLACES | `ff32bb0e0` | clean |
| 5 | RELATIONS | `eb3312073` (WIP) | conflicts: census (24 pin-only, 53 row additions), MirVerification (1), BorrowRelationNativeTests (2), ProjectionHostileTests (1) |
| 6 | OWNERSHIP | `17a63312c` | census only (identity merge, no real conflict) |
| 7 | RESIDUALS | `223045987` | conflicts: compiler/diagnostics.md (1), NativeConcurrencyTests (1), ProjectionHostileTests (3 interleaved) |
| 8 | JOINS | `75bd02c14` | **aborted**: MirSummaryScheduler (2), SemanticModel (1), BorrowRelationTests (1), BorrowRelationNativeTests (1), sem410 cli/service goldens, test-affinity (1), census (identity merge clean) |
| 9 | REPAIRS | `d28151c68` (WIP) | clean |
| 10 | PARITY | `9495732be` | test-affinity (1); aborted in the trial, trivial |
| 11 | FORGERY | `5387175c0` | MirVerification (1); aborted in the trial, trivial |
| 12 | TRUST | `70e4d2612` | clean |

Independent trial (each member alone over the base): WITNESS, DIAG and EXPLAIN each conflict in
BorrowSolve with CORE; RELATIONS, OWNERSHIP, RESIDUALS and JOINS conflict in the census;
RELATIONS also in ProjectionHostileTests; PLACES, REPAIRS, PARITY, FORGERY and TRUST are clean.

### Conflicts, intent and planned resolution

**C1. `src/Buk.Mir/BorrowSolve.fs` (CORE vs WITNESS, then DIAG).**
- CORE (T2.4, BP-R17.5): `inPointOrder` returns a location function that answers `None` for a
  point outside the point map; conflicts without both locations become an unlocated
  `UnwitnessedBorrowConflict`; unlocated suspension conflicts become an unlocated
  `UnprovenCrossingRequirement`; rules append the unlocated ones.
- WITNESS (T3.1, DIAG-003 item 8, BP-R98): `unwitnessedConflictPoints` and the `accounted` set
  replace `when conflicts.Count = 0`; reservation witnesses (`witnessOf`); new conflict fields
  `ConflictLoan`, `Carriers`, `ActivatedLocation`.
- DIAG (item 9): `UnprovenCrossingRequirement of CrossingFact` and `SourceLocal = Some place.Root`
  for a crossing; adds `InvalidatedLiveBacking` to the unwitnessed cases (as WITNESS does).
- Plan: CORE's `match location issue.Point, location point` shape carrying WITNESS's full record
  (`ActivatedLocation = activatedAt |> Option.bind location`); rules = DIAG's crossing triple @
  WITNESS's unwitnessed points, located through CORE's `location`, @ CORE's unlocated rules
  `(rule, None, None)`. Open choice: an unlocated suspension conflict now needs a `CrossingFact`.
  Plan: `ContextRequirement fact` maps to `UnprovenCrossingRequirement fact`; the other
  requirements (NoSuspend, RetainedSharedBacking, ClosureEnvironment) carry no crossing fact and
  map to `UnwitnessedBorrowConflict`, located at the enclosing function as BP-R17.5 requires
  (forged input only; fails closed either way). **Ruled BP-R144: accepted.** Pin one
  forged-input test per arm unless an existing test already reaches it; the pins and their
  TRX are recorded at the WITNESS/DIAG merges.

**C2. `src/Buk.Compiler/MirSourceDiagnostics.fs` (WITNESS vs DIAG).** DIAG merged an older
WITNESS (`54fcf9e63`). Three hunks: two new helpers (WITNESS `allocatorDeclaration`, DIAG
`callNameIn`; keep both); the conflict message (WITNESS's structured-child reservation text
first, then DIAG item 16's call-named self borrow); the notes (WITNESS T3.3 `fact :: advice`,
then DIAG item 23's `oneReportPerBorrow`, BP-R135).

**C3. Corpus headers of `fail/memory-safety/{exclusive-subslice-overlap,
g9-rr02b-is-binding-twice-var-holder, structured-child-returned-work-beside-capture}.buk`.**
WITNESS T3.1 re-pinned per-holder SEM202 lists; DIAG item 23 collapses to one SEM202 per borrow.
Both are header-only (no verdict move). Plan: take DIAG's policy (BP-R135) and re-pin all three by
running them on the integrated tree, recorded; the same for any other header DIAG's
`diag-corpus-moves.md` script touched that WITNESS re-pinned.

**C4. Census `roadmap/assessments/borrow-baseline-001/census.json` (every Sprint 4 member).**
Pin-only conflicts plus row lists both sides appended at the same place. Plan: the recorded
three-way identity merge [`census-merge.py`](census-merge.py) at each merge (rows, cases,
sourceFiles and evidenceAnchors by identity; pins taken from ours; `provisionalAccounting`
recomputed by the ledger test's rules; any real field conflict stops it), then one integrated
re-pin with CORE-INT's `borrow-core-001/integration-census-repin.py` and the ledger tests. In the
trial every census conflict merged with no real conflict.

**C5. `src/Buk.Mir/MirVerification.fs` (CORE vs RELATIONS, then FORGERY).** CORE turned the
verifier's results into lists (`Error [ ... ]`); RELATIONS adds the MIR006 malformed-value gate
before snapshots; FORGERY adds the MIR019 builtin-identity check (BP-R130 b). Plan: all three,
in CORE's list shape: malformed, snapshots, phase, module name, builtin definition.

**C6. Tests in the root-failure shape (DIAG item 3, BP-R100).** RELATIONS' and others' new arms
match `UserDiagnostics`; the integrated tree matches `Helpers.Diagnosed`. Plan: rerun
`borrow-witness-001/members/diag-item3-rewrite.py` after every merge (idempotent), then fix the
rest by hand. DIAG's head is WIP on item 3, so its final script is taken from its READY head.
New diagnostic construction sites get `Fixes = []` (BP-R99) where the build says so.

**C7. `tests/Buk.Tests/BorrowRelationNativeTests.fs` (RELATIONS).** Both hunks: keep RELATIONS'
semantics (FN2: the `mutateOld = false` cell now runs 42) in the `Helpers.Diagnosed` shape.

**C8. `tests/Buk.Tests/ProjectionHostileTests.fs` (RELATIONS, RESIDUALS).** Additive: new test
methods inserted at the same place, interleaved by git. Plan: keep every method whole (a
method-level union, scripted in the trial); no test is dropped.

**C9. `compiler/diagnostics.md` (WITNESS vs RESIDUALS).** SEM353 takes RESIDUALS' T4.5 text
(stated contracts that omit an invalidation; DG2), SEM354 keeps WITNESS's CAN023 text.

**C10. `tests/Buk.Tests/NativeConcurrencyTests.fs` (RESIDUALS).** Take RESIDUALS: CRS1 restores
the native Collect discharge test (BP-R88), which runs 42.

**C11. JOINS (FN3 stage 2) against RELATIONS (T4.1, FN2): not resolved in the trial.**
- `MirSummaryScheduler.fs`: RELATIONS adds `refinesCompleted`/`memberSlotContract`
  (`BorrowClassifier.instantiatedSlotReading`, BA11); JOINS changes `refinesConformance`'s
  arguments (`BodylessReading.writableResultPlace`, class A of BP-R114) and the result check to
  `RelationDescriptor.satisfiesBy refine ... writable`. Plan: thread JOINS' writable place
  through RELATIONS' `refinesCompleted` (both the published and the completed contract are
  compared with class A's refinement), and keep JOINS' `satisfiesBy` with RELATIONS' places.
  Needs both members' focused selections on the merged tree; if the class-A refinement and the
  BA11 completion disagree on a member, that is a QUESTION, not a guess.
- `SemanticModel.fs`: RELATIONS adds `PriorPayloadOrigin` (FN2); JOINS rewrites and exposes
  `relationsOf` (classes B and B0). Plan: JOINS' function with RELATIONS' new origin handled in
  it (a prior payload is never a Look/Change mix member; it reads as the token's exclusive
  borrow when mixed, per its doc comment).
- `BorrowRelationTests.fs`, `BorrowRelationNativeTests.fs`: additive method unions.
- `sem410.cli.json`, `sem410.service.json`: WITNESS added `severity` and `fixes`; JOINS changed
  the message and program. Re-capture both by their recorded commands on the integrated tree
  (no hand edit).
- `development/test-affinity.json`: one pattern both sides extended; take the union.
- JOINS stays ejectable (OR5) if this does not converge.
- **Ruled BP-R145:** RELATIONS merges before JOINS. JOINS merges RELATIONS' READY head itself
  (MERGE-BASE) and resolves MirSummaryScheduler, SemanticModel and the sem410 re-capture on its
  branch with both focused selections; this integration then merges JOINS clean.

**C12. `development/test-affinity.json` (PARITY).** Adjacent rule lines; keep both rules.

### Clean merges to watch

PLACES, REPAIRS and TRUST merge clean textually; EXPLAIN is clean after WITNESS and DIAG. A clean
text merge proves nothing about the shared owners (BorrowRecovery, BorrowCalls,
BoundaryRelations, BorrowExports, Relations): each merge is built and its member's focused
selection rerun, and the interaction check runs every member's corpus and matrix pins together.

## 2. Intake items for this integration

| Item | Source | Disposition plan |
| --- | --- | --- |
| Rerun the DIAG item-3 rewrite script after merging | BP-R100 | after each member merge; record its diff |
| `Fixes = []` at member-added diagnostic sites | BP-R99 | compile errors fixed at merge |
| One `.bki` format step for PriorBackedBy (RELATIONS), Reclaimed (OWNERSHIP) and CRS1 (RESIDUALS) | BP-R101 note, resume | one version bump after the three merges; projection tests; CRS1 gets its own final-review surface |
| EXPLAIN/SOLVER perf-parity goldens t3-7, t4-11d, t4-5: one re-capture with the recorded commands | BP-R128 | after EXPLAIN merges over CORE's SOLVER; per-case old/new semantic comparison; any verdict move BLOCKED |
| VC1 boundary line into trusted-base.md | BP-R130 (d, e) | at the TRUST merge |
| trust.md row T5.4-8 wording | rev-trust r2 N1 | at the TRUST merge |
| §10 pending rows become data after the Sprint 2-4 merges | Sprint 5 intake | after the Sprint 4 merges |
| PARITY rows L1-L6 and FUZZ coverage rows L1-L3 as data (PriorBackedBy, Reclaimed, CRS1 backed_by) | BP-R116, BP-R136 | after RELATIONS, OWNERSHIP and RESIDUALS merge |
| Flip the 3 OWNERSHIP probe headers (TV-19, MIR022) to accept; close internal-error/generic-payload-projection-change-receiver-MIR022 | total-verify-4 note | after OWNERSHIP merges over CORE; run them |
| JOINS: the two BP-R129 internal-error rows replace the SEM410 pins | BP-R129 | check the census rows survive the merge |
| g1 is not pinned until REPAIRS R4 lands | BP-R137 | verify at the REPAIRS merge; pin only with R4 |
| IO-1/2 per-value origins of inline calls | diag-w3 (REPAIR carry) | taken only if cheap after Sprint 2 lands; otherwise stays carried, census row open |
| Census: keep every member's rows; one integrated re-pin with a recorded script; ledger tests | BP-R77 | after all merges |
| Numeric policy: integrated mirWork against main plus every ruled member delta | BP-R109 and member rulings; BP-R270 | the numeric-policy ceilings are checked at S3 (validate's numeric-policy step on the final tree); the integrated mirWork against main with its per-merge attribution is carried to BORROW-CLOSEOUT-002 C10 (BP-R270) |
| Borrow-matrix store snapshot against origin/main; every verdict move documented by a member | BP-R38 | interaction check, heavy, under `BUK_VERIFY=shadow-assert` (BP-R142) |
| T5.5 qualifying fuzz soak; T5.6 gate record and dated assessment | BORROW-QUALIFY-001, BP-R116 | on the final integrated tree, after the pre-check |
| Sprint 5 record names the heap-only oracle limit and RUNTIME-ORACLE-STACK-001 | BP-R121 | T5.6 |
| Sprint 5 qualification lists the MustDrop-walk exhaustion bound | BP-R83 | T5.6 |

## 3. Prepared intake text

**T5.6 dated record.** TRUST already ships the skeleton
`roadmap/assessments/borrow-qualify-001/README.md` (every gate `open`); T5.6 fills it on this
tree. No second skeleton is written.

**VC1 boundary line for `compiler/trusted-base.md` (BP-R130 d, e).** To add at the TRUST merge,
at the end of §2, after the TRUST text is on the tree; the wording of (e) is checked against
FORGERY's test before it is committed:

> **Forged input after SemanticGeneric (VC1 boundary).** Production admits MIR at
> SemanticGeneric; a CodegenReady (CR) body is produced only by the transforms above and is
> never admitted from input, so a forgery that is well formed at SemanticGeneric and wrong only
> at CR is outside Production's admission, not a verifier gap. The forgery suite pins the
> boundary as such: a CR-only forgery whose defect is visible at SemanticGeneric is refused
> there (MIR022), and the other is refused by the fingerprint check, which the test names as
> the refusing owner. Paranoid runs the CR verifier over both.

**trust.md row T5.4-8 (rev-trust r2 N1).** Replace its evidence cell with: "inventory §8: all
justified; the empty-slot class is the every-mode note of §2, owned by
VERIFIER-CONFORMANCE-EMPTY-SLOT-001 (pending in §10)". When TOTAL-VERIFY's TV-3 is on the tree
(through CORE-INT), the §10 empty-slot row and the §2 note are updated with the other §10 rows.

**Header flips after the OWNERSHIP merge (TV-19, total-verify-4 note).** TOTAL-VERIFY's TV-19
fix (MirLowering.patternProjectionType, `0bcbee785`) arrives through CORE-INT. The three
OWNERSHIP probes, pinned today as `unsupported` (current MIR022), become `run` cases with their
measured exits, executed natively and under an oracle build (BP-R139) in both verification
modes:

| Probe (OWNERSHIP branch) | Expected exit (TV-19 report) |
| --- | --- |
| `roadmap/assessments/borrow-precision-001/members/probes/mir022-is-binding.buk` | 42 |
| `roadmap/assessments/borrow-precision-001/members/probes/mir022-match-binding.buk` | 41 |
| `roadmap/assessments/borrow-precision-001/members/probes/mir022-nested-branch.buk` | 41 |

The exit-to-probe pairing is confirmed by running them; the report gives only "42/41/41". Then
census row `internal-error/generic-payload-projection-change-receiver-MIR022` (owner
BORROW-CORE-001 TOTAL-VERIFY) is closed with the run evidence, its three cases re-pinned, and
the ledger tests rerun.

## 4. Merge log

| Order | Merged | Merge commit | Conflicts | Build / checks |
| --- | --- | --- | --- | --- |
| stacked base | CORE-INT `8daef0c51` | `22518a6cc` | none | not built |
| MERGE 1 | CORE-INT `630977f90` (SOLVER, EXITS T2.12b, TOTAL-MIR, TOTAL-VERIFY; integrated census re-pin) | `7ed765394` | none (this branch had only docs) | full Release build through machine.ps1 light 0W/0E (226 s); grants PASS |
| MERGE 2 | WITNESS `b9e0b5958` | `bc0d8159e` | BorrowSolve (3 hunks) over SOLVER's split `solveBoundaryLoans` (BP-R125) and T2.4's unlocated rule: WITNESS's witness (`witnessOf`, use carriers, reservation activation) moved into `boundaryConflict`, its unwitnessed-point rule into `boundaryRules`; CORE's unlocated rule kept as is (BP-R144 applies at DIAG). Integration fix `818ad7bf6`: FN4 (SOLVER M1) deleted `InvalidatedLiveBacking` and `LoanIssue.Origin`, which WITNESS still named; the T2.4 test passes the new use-carrier argument. Census: identity merge | build 0W/0E |
| MERGE 3 | PLACES `ff32bb0e0` | `6c382e48d` | census only (identity merge) | |
| MERGE 4 | OWNERSHIP `17a63312c` | `f5bfaa856` | census only (identity merge) | |
| MERGE 5 | PARITY `9495732be` | `9af56cd81` | none | |
| MERGE 6 | FORGERY `5387175c0` | `2ed1108ed` | none (CORE-INT's MirVerification no longer conflicts) | |
| MERGE 7 | TRUST `70e4d2612` | `6f6be6696` | none | grants PASS |
| MERGE 8 | OWNERSHIP `5d1b987a9` (READY; records only since `17a63312c`) | see the commit after `b624c606b` | none | no rebuild needed (ownership.md only) |
| MERGE 9 | PARITY `b6b912bb9` (FIXED: judge timeouts, consumer stage, stdout and positions; `parity-rejudge`) | `ad2151bf6` | none (`tools/borrow-matrix.ps1` auto-merged) | `borrow-matrix.ps1 selftest` PASS; build 0 errors; `Category=BorrowParity` 2/2 Production (`.buk/test-results/c31dce00503343358ee8af57a413d517/`), 2/2 shadow-assert (`.buk/test-results/c20e4476f9084f79bad1505bdc090f0b/`) |
| MERGE 10 | PLACES `7ab4d80d2` (READY: F13 and records) | `db6b59bb5` | none; census re-pin reports no change | `Category=BorrowBaselineLedger` 93/93 Production (`.buk/test-results/2523611b9d0c412dac57ef9ed2114fbc/`), 93/93 shadow-assert (`.buk/test-results/dafce2facc884356960acca1db3ea74c/`; an earlier shadow run also passed 93/93 but got no evidence because I committed the record while it ran) |
| MERGE 11 | CORE-INT `c12689b11` (all four Sprint 2 members) | `7d71bf79a` | census (identity merge) | build 0W/0E |
| MERGE 12 | FORGERY `d61ef7c9d` (READY; a P1 fix is pending) | `e4de879ca` | census (identity merge); re-pin `18c1b55c6` | VC1 line rechecked against FORGERY's (d) and (e) tests: it still matches |
| MERGE 13 | PARITY `dd0283ef9` (FIXED R2-F1) | `0e0fbab8d` | none | borrow-matrix selftest PASS |
| intake | census affinity: `MirVerifierTests.fs`, which FORGERY now pins in the census, selects the ledger tests | `b2e5f7614` | integration-only, as ruled | |
| MERGE 14 | WITNESS `fc6462628` (includes `bcc33790f`; READY evidence pending) | `2390d1228` | BorrowSolve: WITNESS's own extraction (`conflictWitness`, `witnessItem`, `ruleViolations`) is a pure refactor of the code already ported into the integrated BP-R125 split, so the integrated file was kept. `nearestLaterRead` now reads through `MirValue.readsLocal` (BorrowDiagnostics, merged as is) | |
| MERGE 15 | CORE-INT `2e6490761` (p17 requiredVariants; `3d2c8af0c` readsContract form, BP-R165) | `e34522f9f` | none; re-pin no change | build 0 errors, grants PASS, borrow-matrix selftest PASS; focused 859/859 in both modes (below) |
| MERGE 16 | RELATIONS `9f8b73189` (READY) | `ab54437ab` | MirSummaryScheduler, ProjectionConformanceVerify: CORE's CONFREF1 member rule (TV-3) and RELATIONS's BA11 completion become one `RelationDescriptor.refinesConformanceSlot`, called by P6 and BKI202. MirVerification: malformed (BP-R93) plus MIR019. Tests: method unions. Census: identity merge | first focused run: 3 failures, fixed in `a065d6b8f` |
| intake | RELATIONS over CORE fixes | `a065d6b8f` | `recoverCallSources` extracted (size ceiling 152/150, no behaviour change); stale `readsContract` allowlist entry dropped; census affinity adds `check/` and `run/from-union-borrowed-case` | |
| MERGE 17 | EXPLAIN `c4a1ae1ec` (READY) | `9c9b5941d` | MirVerification in EXPLAIN's list shape `Error [ ... ]` carrying the BP-R93 and MIR019 checks; test-affinity: both rules; perf-parity t3-7/t4-11d/t4-5 kept from CORE, to be re-captured once (BP-R128/R150) | |
| MERGE 18 | WITNESS `df516b423` (READY; records only, WE-3) | `7c3e33e38` | none | |
| MERGE 19 | FORGERY `65824544f` (FIXED P1 F1) | `46b128fb4` | MirVerification: FORGERY's MIR019 over every minted TypeId in the list shape | VC1 line still matches (d) MIR022 and (e) MIR064 |
| fix | BP-R171: the MIR verifier evaluates CONFREF1's slot rule with the BA11 completion | `58c605da6`, `7588b7f0e` | `MirContracts.invalidConformanceTarget` applies `refinesConformanceSlot`. It re-derives the completion itself through `MirFacts.slotCallRelationsFor`, in the slot's coordinates and then `inMemberForm`, as P6 does. `refinesConformanceMember` is deleted, and the member-rule test covers the completion | see the BP-R171 proof below |
| intake | ProjectionExecutionTests source-free witness re-pinned to `'state.Config'` | `4fde350ff` | WITNESS T3.2 names the borrowed place, and PLACES's field loan is of `state.Config` (CENSUS-TRIAGE) | |
| MERGE 20 | PLACES `299f3a160` (FIXED: BP-R163 HIR086 deferral) | `c1e560209` (after the census merge and re-pin) | census only | SharedDowngrade, ledger, BA11 native and ProjectionExecution: 154/154 in both modes |
| intake | census re-pin | `ac06a883b` | BP-R77 script after merges 2-7 | |
| intake | TRUST: VC1 line, T5.4-8 row; BKI-CLEANUP-CONTRACT-001 stub and named limit (BP-R147) | `24fa628c7` | | |
| intake | TV-19 flips (`tv19-flip.py`), ledger pin, re-pin | `daf7d60c3` | the first focused run failed only on `soundness integration census probes retain today's outcome`: it pinned the MIR022 internal error, which TV-19 fixes on this tree | probes: see below |
| MERGE 21 | CORE-INT `68af6a411` (TOTAL-MIR revert `c185f48d8`; EXITS through `635aed6ac`) | `c66d55e0c` | MirRelationInference.factsAt: FN2's `priorPayloadToken` arm first, EXITS's `replacedBacking` (BackingOrigin upper bound) as the fallback for unproven lineage (BP-R174); census identity merge | see BP-R174/BP-R175 below |
| MERGE 22 | CENSUS-TRIAGE `385f9d848` (292 rows closed by `census-close.py`, `triage.md`) | `f83a3cedd` | census (identity merge); `census-close.py` rerun on the merged census only reorders the executed-case lists in reasons; re-pin no change | ledger + Contract 276/276 Production (`.buk/test-results/bb90502d4d1a4966bdf28a98fc7725c6/`), 276/276 shadow-assert (`.buk/test-results/0f788112466147ea9f7c875a62df3bed/`) |
| MERGE 23 | REPAIRS `f92764107` (READY) | `e09f8c042` | BorrowCalls: CORE-INT's terminatorCall form; ledger: PLACES bp-r53 + REPAIRS plus-chain; rr15b/rr15d rows: integrated closure with R1 text (`.buk/repairs-census-resolve.py`) | with merge 27 |
| MERGE 24 | DIAG `2d7a6650a`, then `5cce14076` (READY) | `22169c0cc`, `01150ae4b` | BorrowSolve: integrated split kept, DIAG's conflictWitness adopted, item 9 in boundaryRules, BP-R144 for unlocated suspensions; MirSourceDiagnostics per BP-R135; tests to Helpers.Diagnosed (BP-R100 rerun); census owner resolution (`.buk/diag-census-resolve.py`) | with merge 27 |
| MERGE 25 | RESIDUALS `b8cf1bddf` (READY) | `39704c52e` | diagnostics.md SEM353 (RESIDUALS) + SEM354 (WITNESS); decision-log CRS1 + TOKEN-REACH-DEFER1; NativeConcurrency RESIDUALS; ProjectionHostile method union; census (`.buk/residuals-census-resolve.py`) | with merge 27 |
| MERGE 26 | JOINS `bcc0338d7` (READY; carries RELATIONS) | `8a72bd3bd` | refinesConformanceSlot takes `writable` (P6 member result, verifier target result via targetShape, BKI202 `fun _ -> false`); contractMismatch refine mode with the integrated mismatch shape; sem410 goldens; ledger union | focused 2326/2373 both modes (`4ecbd74a...`, `312f5274...`), 47 failures triaged below |
| fix | wave interactions | see the commit after `8a72bd3bd` | census re-pin; gate allowlist `inferFrom/replacedBacking`; CompilerSession explanation reads `CompilerFailure.ownDiagnostics` (DIAG item 3 x EXPLAIN); bp-r28-move-replace-slot-mir032 accepted through CRS1 (42); item-23 re-pins (opaque-mixed-exclusive-source-twice, rr15b-exclusive-lend-read-cursor: one SEM202); sem410 service golden regenerated; BP-R192: DIAG's joins-o1/o5/o6 text specimens and CorpusDiagnosticTextTests removed | |
| MERGES 27-32 | RELATIONS `57d761b9a` (`c73e34a34`), PLACES `cb2731671` (`9f1f5a91a`), WITNESS `15347a984` (`4853ec103`), EXPLAIN `177085ef1` (`f4170af29`), CLOSEOUT-TRUST `96a4deb79` (`7709eeb70`) and its delta `47a684c62` | listed | fix commits `27cd5c66d`, `b78f3d34c` (BP-R190 split), `d5c99fef8` (BP-R195) | see the verification after merges 27-32 below |
| MERGE 33 | OWNERSHIP `442dde59c` (FIXED: r1 F1-F5, BP-R61 retention through write authority) | `d70e3f07d` | census only (identity merge, re-pin) | integration fix `fbd6547cd`: the census affinity selects `fail/recursive-storage/is-take-field-storage-sibling`, which OWNERSHIP r1 newly pins |
| MERGE 34 | CLOSEOUT-C `9b7dc3e19` (READY: BP-R176, callee write fact, held tokens of Take aggregates, BP-R198 ownStoreRoot, z1/z2/z4 NEW) | `4c8fcb92f` | Keep3 (`fallible-take-mutable-alias-aggregate-token`): OWNERSHIP moved it to SEM174, and CLOSEOUT-C moved the same program to `run/control/...-valid` (42). The binder's BP-R61 retention rule runs first, so the integrated verdict is SEM174 (BP-R200). The fail pin and the g10b mirror are kept; CLOSEOUT-C's `-valid` copies are not taken. open-row: OWNERSHIP's `fail/` header. Census: `.buk/closeoutc-census-resolve.py` (identity merge, moved pins theirs, Keep3 kept, then `closeout-c-census.py` without the Keep3 move and with the integrated Keep3 sentence) | with merge 36 |
| MERGE 35 | JOINS `6a0f45616` (READY-delta: B0-above, BP-R186) | `ac64cbcef` | sem410 cli/service goldens (regenerated here by the wave fix) removed with the fixture (BP-R186); census identity merge | with merge 36 |
| MERGE 36 | CLOSEOUT-A `c2de280ba` (IMPLEMENTED, rotated: BP-R180 SEM421, c20p, h3 HIR079, dg01b, TV-19b, Box.Get) | `9d90febe3` | census: ours, then `closeout-a-census.py 9d4f8c57f` on the integrated census | build FS0025, fixed in `ce42fe61f` |
| fix | CLOSEOUT-A over the wave | `ce42fe61f` | BorrowSolve: an unlocated `ErasedSelectableDispatchRequirement` joins BP-R144's `UnwitnessedBorrowConflict` arm (fail closed at the function). The 30 "malformed census: The given key was not present" ledger failures were not a row shape: the new row `internal/closure-look-token-capture-HIR079` was missing from the ledger test's `requiredVariants` registry (`requiredVariants.[memberName]`), now registered with `acceptance-runs` like its siblings | ledger 93/93 |
| fix | wave4 | `54b959aa9` | BP-R200 row `false-rejection/keep3-aggregate-token-retention-sem174` (`bp-r200-census.py`); CLOSEOUT-A's `var-holder-box-get-is` is MIR061 here: it needs the BP-R117 (b) relaxation TOTAL-MIR `c185f48d8` reverted as unsound (re-applying it locally made it run 42; not committed), so it moved to `roadmap/assessments/borrow-closeout-001/probes/var-holder-box-get-is-mir061.buk` under row `internal/list-span-box-token-call-MIR061` (BP-R185); `captureDemands` back under the 150-line ceiling (`raiseDemand` extracted); `b0-look-above-change-twice` one SEM202 (DIAG item 23) | see below |
| MERGE 37 | REPAIRS `50fc463ec` (FIXED rev-repairs P2, P3-1, P3-2) | `84cd85d14` | BorrowExports.authenticatesReturnedLoan: REPAIRS's `authenticatedWhere` over the returned call's result paths (`returnedCallPaths`, fail-closed), then the integrated FN2 prior-payload disjunct unchanged; census identity merge, the moved `r4-wrap-outer-list-valid` probe entry dropped (`.buk/repairs2-census-resolve.py`), re-pin | ledger, Contract, FactProducerGate, Trust, WitnessDiagnostic, ThreadBoundary and the ba11, r4, rr15, opaque-mixed, field-store, borrow-precision, g10b2 and g10r corpus: 597/597 Production (`.buk/test-results/1cf14b57bef6457994fb84f1cb6a6a62/`), 597/597 shadow-assert (`.buk/test-results/9bb56ba9dde64c25a9f760ee53d8142c/`) |
| MERGE 38 | REPAIRS `189b099b6` (FIXED: DQ-13, R4n moved-local returns, one `RelationDescriptor.resultSources` projection, pins) | `deaf5af0b` | census identity merge with no real conflict (`backlog/DQ-13` changed only on the REPAIRS side, adjudicated REPAIR), re-pin | the merge-37 selection plus the dq13 and ProjectionHostile cases: 610/610 Production (`.buk/test-results/fadd04575aad411794d4c4d619ec321a/`), 610/610 shadow-assert (`.buk/test-results/cfc2d6fe488a4916b2e6cb389db17ba8/`) |
| MERGE 39 | origin/main `6560eba58` (Sprint 2 landed) | `0fb5e805d` | BorrowIssue: BP-R176 is in both histories (main's cherry-pick `8f9660590` equals CLOSEOUT-C's `17b0778a6`); a 3-way merge over a base with `17b0778a6` applied leaves only EXITS's BP-R160 (b) `capturedStoreRetentions`, added beside RESIDUALS's `retentionKeeps`. BorrowCalls.retainingCalls: BP-R199's operand direct calls through CLOSEOUT-C's summary-carrying `retained`. BorrowRecovery: main's `statesResultFact` is the one definition, extended with RELATIONS's `PriorBackedBy` result atom; the local `describesResult` is deleted. MirRelationInference: TEMPLATE's `typeParameter` beside the BP-R174 comment. BP-R195: the local `openTemplateType` in BorrowExports is deleted; R4's skip calls `MirFacts.openTemplateType`. Census: `.buk/main-census-resolve.py` (template-empty-contract row from TEMPLATE; the MIR032 reason, the p17 owner and the MIR070 trigger ours), re-pin | see below |
| MERGE 40 | CHECKED-BINARY `e2b644f70` (BP-R199 already in main; EXITS-W6 BP-R202) | `c5f3c478e` | MirRelationInference.replacedBacking: EXITS-W6's `viewFreeOwner` over main's BP-R201 `replaceExchangeToken`; census identity merge, re-pin (census row `soundness/view-parameter-replace-result-backing` from `exits-census.py`) | see below |
| records | post-landing corrections (Sprint 2 reviews' P3s, BP-R204) | see the commit after `c5f3c478e` | borrow-core-001 record: final mirWork 5,466,796 at `e8e4661a2`/`6560eba58` and why the fuzz soaks carry over; gate-table soak wording and the BP-R204 pathology follow-up; solver.md T2.6d/T2.7e met; BORROW-CORE-001 status landed; borrowing.md "a result fact other than an owned result"; one-line specimens bp-r193-thread-join-payload and span-index-shared-field-{get,retain,steal} (steal re-pinned SEM206 @ 30:5); bp-r199 fail headers rewritten, v4's double expectation annotated, twins re-indented | |
| MERGE 41 | RESIDUALS `f1cee3880` (READY-delta: FR1 failure relation atom, BP-R205 g4b2d to run, b3/Writer/BP-R28 re-pins) | `2cd9f4e8a` | BoundaryRelations: FR1 beside `resultSources`; `refinesWith` keeps upperBound/writable and refines failure facts separately; `satisfiesBy` carries FR1's rule. applicationRelations: FR1 failure completion with `boundLendsShared`. Inference: `InferenceExit` beside BP-R201; BP-R175 only for the result exit. `statesResultFact` gains the FailureRelation arm. Ledger test ours (REPAIRS R3); ProjectionHostile ours plus the FR1 importer test. Census: `.buk/residuals2-census-resolve.py` (base eae8231d4, the recursive base is conflict-marked). BKI201 dedupe `7c0933985` through `trust-census.py` (BP-R28 row kept with TRUST's closure and both probes; RESIDUALS row removed). `13f68d719`: describe `InvalidFailureRelation`. **BP-R209: FR1 is not done** (a stated `borrows(failure, ...)` is never checked against fail exits, heap UAF probe f6c); FR1's accepted cells are not qualified until RESIDUALS-W4's FIXED head is merged | focused 1565/1742 both modes; see below |
| MERGE 42 | REPAIRS `58bcc8294` (R5 reachability-qualified `replacingParameter`, rev-repairs r3 pins) | `7d5b47784` | MirRelationInference: R5 helpers beside FR1 `InferenceExit` (both kept); census identity merge, re-pin (no change) | focused 1256/1259 in both modes (Production `.buk/test-results/f9b63658de0e448791dcdda15d24e7a2/`, shadow-assert `43f9b95a7f9346c58ed224d23c2a5e5d/`); the 3 are BP-R207 (2) and BP-R191 (1) |
| MERGE 43 | EXITS `eb69d5a10` (BP-R207 terminator-operand calls in `partialRetentionFlowsAt`) | `b5dd51761` | no conflict; re-pin no change | with merge 44's run |
| MERGE 44 | CLOSEOUT-B `db55dd0d7` (BP-R196 open-element template backing, CRS1 backing-only call retentions, the 7 BP-R191 Collect cases) | `c989e1308` | census identity merge (`census-merge.py`), re-pin no change; `67075189a` Fantomas over `MirRelationInference` | Production 1310/1312 (`.buk/test-results/c9265528de754b2a8528c0ad8051b003/`): DenseParity (BP-R210) and `fail/relations/el1-callable-coercion-without-reading` accepted (reported; BP-R224 restores SEM357 in merge 46). The Collect cases, NativeConcurrency Collect and borrow-closeout pass. The shadow-assert half died in a machine OOM (infrastructure) |
| fix | BP-R210 (BP-R223) | `f9fde258f`, `1b5d50fa4` (Text accessors) | parity hashes of a rejected case printed `DiagnosticSource.SourceFile`, the capture's fresh artifact directory, since DIAG item 3 (`b9cd82dbf`) localizes driver failures into `PackageDiagnostics`; one owner `PrimitiveParity.failureText` (diagnostics + each source's file id and content hash) for DenseParity and MirRenumbering t3-7 | regression `a rejected case hashes the same in two captures` fails before the fix (fi2-bisect, `c989e1308` + test only) and passes after; two process captures of the 100 t3-7 rows are byte-equal at `f9fde258f` (main `6560eba58` was already stable) |
| MERGE 45 | RESIDUALS `0b3fb14b8` (BP-R209 stated failure contract at every fail exit, SEM358 `FailOutsideStatedRelation`; P2-1 `try` propagation) | `07d5e40f2` | `compiler/diagnostics.md`: RESIDUALS's FR1 fail-exit SEM358 row, then HEAD's SEM410 row (JOINS wording); census identity merge, re-pin of `solver-evidence/raw/dense-every-live-field` | 1325/1327 in both modes (Production `.buk/test-results/2b3c4d77b4204c3485897d4dcea5d69a/`, shadow-assert `d1ac926dc2ae489c9baf2f44c0e2cc33/`): el1 and the DenseParity golden. rev-residuals-2 then BLOCKED P2-1 (BP-R228): FR1/try cells are not cited until its FIXED head |
| MERGE 46 | CLOSEOUT-B `8546f16de` (FIXED-1: BP-R219 container-path gate, BP-R224 el1 SEM357, Span s0 SEM358; WIP `40db525c2`, `7a4d31712` under it) | `277b3d507` | census identity merge, re-pin no change | with merge 47's run |
| MERGE 47 | RESIDUALS `2c2c11a88` (BP-R220/R220a: a body with no return exit publishes the ceiling contract) | `8d420ceb4` | MirSummaryScheduler: RESIDUALS moved `completedReading` above `inferContract`; the moved copy keeps CLOSEOUT-B's option-valued `BodylessReading.bodyBound`, HEAD's old copy removed; census identity merge, re-pin of `language/borrowing.md` | merge-45 set plus every `memory-safety/`, `borrow-*`, `relations/` and `relation-completion/` corpus case: 4408/4413 in both modes (Production `.buk/test-results/6b6e9e283b7d4623956949b658655375/`, shadow-assert `106787f6e83749bc9c5ad92112f95475/`); failures below |

### TV-19 probe runs (integrated tree after merge 7, `.buk/tv19/run-probes.ps1`)

One-shot `bukc-host build` with private caches; oracle builds set `BUK_RUNTIME_ORACLE=poison-quarantine-v1`
in the build request's environment (BP-R139; the oracle and native executables differ), and every
executable ran without it.

| Probe | Production native | Production oracle | shadow-assert native | shadow-assert oracle |
| --- | --- | --- | --- | --- |
| mir022-is-binding | 42 | 42 | 42 | 42 |
| mir022-match-binding | 41 | 41 | 41 | 41 |
| mir022-nested-branch | 41 | 41 | 41 | 41 |
| mir022-control-used-binding (control) | 41 | 41 | 41 | 41 |

### Focused selection after merges 2-7 (light, both modes)

Filter (`.buk/final-int-focused-filter.txt`): the test classes of the merged members' changed
tests (WitnessDiagnostic, BorrowDiagnostic, VerificationPolicy, MustDropUse, ClosureContext,
ProjectionConcurrency, BorrowParity, MirVerifier, PrimitiveMemory, MirBorrow,
BorrowBaselineLedger) plus the T2.4 test the WITNESS merge touched. Corpus and matrix are heavy
and wait for the coordinator.

| Mode | TRX | Result |
| --- | --- | --- |
| Production (first run, before the TV-19 flips) | `.buk/test-results/27a05a897c384f389a6beeaa1608b990/*.trx` | 707/708; the one failure is the TV-19 ledger pin, fixed in `daf7d60c3` |
| Production | `.buk/test-results/ce9eb24769ba44138bf2ce48df4e393a/k3nig_NULLPTRXDE_2026-10-17_02_06_16_net10.0.trx` | 708/708 passed |
| shadow-assert | `.buk/test-results/9ea1e3cff313421e8bcdf063a2da25db/k3nig_NULLPTRXDE_2026-10-17_02_15_31_net10.0.trx` | 708/708 passed |

## 5. Interaction check: full borrow-matrix snapshot (BP-R157)

The full `tests/borrow-matrix` snapshot ran at `db6b59bb5`, under `BUK_VERIFY=shadow-assert` with
`BUK_RUNTIME_ORACLE=poison-quarantine-v1`, in-process with 8 workers (16.4 min, heavy). That tree's
compiler and matrix equal `e22894ef2`'s; only PLACES' records came in between. The baseline is
CORE-INT's main snapshot `borrow-core-integration-001/.buk/int2/snap-base` (6383be76b, 3193
cases). The diff comes from CORE-INT's `snapdiff.py` (copy in `.buk/snap/`). The output is
`.buk/snap/diff.txt`, and the harness compare report is `.buk/snap/cand/comparison.json`. The
four new PLACES cases have no baseline, so the harness compare fails on them by design.

**Verdict moves: 22, all attributed and documented.**
- **Sprint 2 (13):** the same 13 as CORE-INT's own diff. EXITS is fixing two of them as known
  regressions: `g10b/g10b-sf-closure-owner` (accepted 42 → SEM358) and
  `g10b/sf-scratch-claim-token-put-valid` (accepted 42 → internal MIR062). The other 11 are
  `g1b/{fx02,runtime-v}` (tool-error → 42) and nine `total-verify/*` (internal → accept or a
  user rejection).
- **PLACES, FIELD-STORE-LOAN-001 (9), each named in `places.md`:**
  - SEM351 → SEM202: `audit/b5/lp03-view-carried-in-struct-across-backedge`,
    `box-take/assign-field-write`, `g4b/s7-product-holder-overwritten-live` and
    `g4b2b3|g4b2b4/field-store-product-holder-live`.
  - SEM351 (known-failure or unsupported) → accepted 42: `box-take/assign-field-valid`,
    `evidence/direct-local-field-store` and `g4b2b4/field-store-{product,token}-valid`.

**Diagnostic-only changes: 901 cases, verdicts unchanged.**
- 897 are text: messages, notes and related labels name the borrowed place path
  (`'h.Span'` instead of `'h'`), and notes add the `help:` line. This is WITNESS's T3.2/T3.3
  rendering, plus PLACES' place precision.
- 4 are positions or report counts, from WITNESS T3.1's per-holder reports:
  `audit/b7/ms01b`, `audit/b8/ms04`, `audit/b8/ms05` and `g9/rr02b`. The same programs' corpus
  twins were re-pinned by WITNESS.
- WITNESS's matrix-move table (its row WE-3) is still open. These text changes are documented
  once it records them.

### Focused run after merges 11-13 (32/739 failed in both modes; not a FORGERY defect)

Production: `.buk/test-results/1ab1b2d66a594c68ad9aaff564368351/`. shadow-assert: `.buk/test-results/dee84640d3f54580bb1b46b57ad1e362/`. Three causes:
1. 29 ledger cases: CORE-INT's row `internal/p17-map-collect-captured-claim-shadow-instantiated` has no entry in `requiredVariants`. CORE-INT fixes it on its branch.
2. The census affinity gap for `MirVerifierTests.fs`, fixed here in `b2e5f7614`.
3. FactProducerGate: `BorrowCalls.readsContract`, fixed by CORE-INT `3d2c8af0c` (BP-R165), and `BorrowDiagnostics.nearestLaterRead`, fixed by WITNESS `bcc33790f` (merge 14).

The selection reruns after CORE-INT's next head is merged. An earlier attempt hit the full disk: grants failed and no tests ran (BP-R161/R164).

### Focused run after merge 15 (green)

Filter `.buk/forgery-filter.txt`: FORGERY's classes (MirVerifier, PrimitiveMemory, MirBorrow,
PrimitiveForgeryBreadth, DisjointTrustBoundary), WITNESS's classes (WitnessDiagnostic,
BorrowDiagnostic, VerificationPolicy, FactPlan, ThreadCrossing, plus the T2.4 test),
FactProducerGate, `Category=BorrowBaselineLedger` and `Category=BorrowParity`.
BorrowRelationNativeTests is native and too heavy for a light run; it is left to the pre-check.

| Mode | TRX | Result |
| --- | --- | --- |
| Production | `.buk/test-results/8551e5eb1a9946a5a48f345e436e044f/k3nig_NULLPTRXDE_2026-10-17_06_09_01_net10.0.trx` | 859/859 |
| shadow-assert | `.buk/test-results/4f41a9c508ff4a0aa910eeb332a461ba/k3nig_NULLPTRXDE_2026-10-17_06_19_57_net10.0.trx` | 859/859 |

### Focused run after merges 16-19

The filter covers RELATIONS, EXPLAIN and FORGERY classes plus FactProducerGate, the ledger, BorrowParity and the
parity goldens. Production `.buk/test-results/73e2b66e4c4a4047bea74adab20a6283/`: 1501/1540. shadow-assert
`.buk/test-results/76e1fee4e34b4abf9fcf1833ac54ae3e/`: 1501/1540. The 39 failures are the same in both modes,
and all are golden hashes awaiting the single BP-R150 re-capture:
- PrimitiveParity: 37 fingerprints;
- DenseParityTests: 1, with t3-7 rows;
- PathologyParityTests: 1, with t4-11d rows.
Each moved row still has to be shown identity-only or explained at the re-capture.

### BP-R171 proof (integrated tree `7588b7f0e`; PLACES FIXED on top for the last row)

| Selection | Production | shadow-assert |
| --- | --- | --- |
| 5 BA11 cases (run/from-union-borrowed-case; run/borrow-precision/ba11-generic-from-{transfer,owned-member}; unsafe twins fail/borrow-precision/ba11-generic-from-{source-write (SEM202), take-self-leak (SEM351)}) + BorrowRelation, MirVerifier, ProjectionHostile, FactProducerGate, ledger | 576/576 `.buk/test-results/b4978d151688405499acca464116d379/` | 576/576 `.buk/test-results/dac089d5aec44b0188a10f1a75a891bc/` |
| unsafe twin fail/memory-safety/g10r-from-take-ownedarray-of-span (SEM202) + from-union | 2/2 `.buk/test-results/0c6863d31cf6425caf373f8bbd46bcfb/` | 2/2 `.buk/test-results/1a8b98b8216a4b6dac500018ceac09908/` |
| RELATIONS corpus pins (borrow-precision, relations, borrow-core-exits) | (heavy evidence once, BP-R142) | 492/492 `.buk/test-results/3fadbb4d643e4060ae524054f61e008c/` |
| BorrowRelationNativeTests `source-free consumers read BA11 transfers of slots over Self` (+ SharedDowngrade, ledger, ProjectionExecution) | 154/154 `.buk/test-results/d4c01ab5a95d4f018f27e6af030dc708/` | 154/154 `.buk/test-results/3d812d0beea046709b375c4fc2ec8839/` |

Every unsafe twin is still rejected with its user diagnostic (the corpus headers assert SEM202/SEM351), not MIR027.

### BP-R174 / BP-R175 (CORE-INT `68af6a411` merge)

- FN2-first ordering does not flip `g10b/sf-scratch-claim-token-put-valid`: the matrix runner (oracle build)
  still reports SEM358 in both modes (`.buk/r174/matrix2-production/`, `.buk/r174/matrix2-shadow-assert/`);
  the escape twin `sf-generic-replace-result-escape` stays rejected (SEM358). The FN2 arm requires
  `mayCarryRelation` of the result type, and in SwapG's template that type is the parameter T, which carries
  nothing, so the template projects no result relation (`bukc explain borrow` on the library: access only).
- BP-R175: the case stays `reject SEM358` (fail closed). Census row
  `residual/generic-replace-template-empty-contract` stays open REPAIR, owner CLOSEOUT-B (its template item).
  The template rule is not implemented in the integration.
- Focused after merge 21 (`1eeea24d2`; focused filter + NativeCallableTests + BorrowRelationTests): 945/945
  Production (`.buk/test-results/ca0d4676652e440da2d99b7256a66de2/`), 945/945 shadow-assert
  (`.buk/test-results/393f410acc3d4ae6b5664844bc9f2f46/`). Corpus borrow-core-exits, borrow-core,
  borrow-precision, relations: 551/551 Production (`.buk/test-results/ef836f9cb94a47d7b793100e9f354940/`),
  551/551 shadow-assert (`.buk/test-results/7987c1226abd4acf87d2f20df8de0264/`); the nine
  `fail/borrow-core-exits/t212b-*` cases (a04, a10, a12, a13, a14, g6, g7) keep their SEM351/SEM358 headers.

### BP-R178 / BP-R179 probe checks on `f83a3cedd` (light, both modes, native and oracle build)

- BP-R178: RELATIONS's fwd probes `bp-r117b-rev-a1-scratch-old-into-outer` and `a1-change-token` are rejected
  with the located SEM329 in all 8 cells (`.buk/r178/results.txt`).
- BP-R179: the reviewer's T2.12c probes q01, q02, q03 and q06 are ACCEPTED wrong code on this tree: native 42,
  oracle build poison read (-572662266) in all 16 cells (`.buk/r179/results.txt`). EXITS-W5 fixes them;
  this branch re-merges the CORE-INT head that carries the fix, and no dependent heavy run starts before.

### BP-R191: Collect false rejections (T2.12b x CRS1)

Seven cases are SEM358 at `Std.Kernel.CollectIntoList` on the integrated tree (collect-fail-path-closes-valid,
collect-claim-retaining-resources-discharge, g10b-collect-shared-claim-valid, g3c-default-collect-fail-path-closes,
crs1-collect-async-carrier-valid, confref-collect-forwarded-item-field, NativeConcurrency "Iterator Collect
discharges each materialized resource"). Fail closed: the template's result type `I.Item` carries no relation, so
the template projects no CRS1 backing while the instance infers `backed_by(result, iterator)`. Routed to the
template rule (BP-R187, Sprint 2) including associated-type projections; no Std contract line (SB8); not marked as
known failures. They must pass after the landed CORE-INT is re-merged.

### BP-R190: one owner for RR-15b/d


BP-R190 (FINAL-INT, integrated tree 27cd5c66d, `.buk/r190/no-r1`): with REPAIRS R1's associated-relation read
(`MirSummaryScheduler.copyForwarded` `forwardsAssociated`) disabled, the matrix cells rr15b-generic-iterator-pull
and rr15d-generic-iterator-first-item still accept 42 (RELATIONS T4.1 admits them on its own, as on its branch) and
the twin rr15b-pull-item-kept-across-write stays SEM202; but `run/borrow-fix-g2b2/rr15b-read-cursor-while-item`
becomes SEM202 (reading the cursor while the shared item lives). R1 alone admits both cells (REPAIRS branch). Split:
R1 owns RR-15's associated-relation reading of a bound's Change input (the cursor stays readable while the item
lives); RELATIONS's general T4.1 completion also admits the two cells as a side effect and serves its own pins.
Both mechanisms stay.

### BP-R195: R4 skip only for concrete types


BP-R195 (FINAL-INT, integration fix): R4's BorrowExports skip (`backing && not (canCarryBorrow ...)`) made the
BA11 unsafe twin `fail/borrow-precision/ba11-generic-from-take-self-leak` an internal MIR062 on the integrated tree
(bisected to the REPAIRS merge e09f8c042 in `F:/Buk-worktrees/fi2-bisect`): in the generic template `Leak[T]`, `t: T`
is a type parameter, which `canCarryBorrow` reads as borrow-free, so the template read `t.Get()` as owned while the
instance inferred `backed_by`. The skip now applies only to a concrete type: a template type parameter or a type
with no layout here (an associated projection such as I.Item) counts as possibly borrow-carrying (local
`openTemplateType`). When the landed CORE-INT (Sprint 2, TEMPLATE) is re-merged, R4's condition calls
`MirFacts.openTemplateType` and the local test is deleted, so one definition remains.

### Verification after merges 27-32 and the BP-R195 fix (`d5c99fef8`, light, both modes)

- Wave2 focused on `7709eeb70`: 2906/2918 in both modes (`.buk/test-results/6b00d136.../`); the 12 failures are the 7
  BP-R191 Collect cases plus 4 re-pins and the BP-R195 internal error, all fixed except BP-R191.
- r178b: a1 and a1-change MIR061 in all 8 cells (fail closed, BP-R185 row); the three TV-20 programs run 42 natively and
  in oracle builds in both modes. r179: q01/q02/q03/q06 still accepted wrong code (EXITS-W5 via CORE-INT pending).
- Ledger, Contract, gate, Trust, WitnessDiagnostic, ThreadBoundary and the BA11, R4, rr15, joins, field-store,
  borrow-precision, g10b2 and g10r corpus: 592/592 Production (`.buk/test-results/ba8568f4548844e29e8d6d599d9749cb/`),
  592/592 shadow-assert (`.buk/test-results/b716f4aa4843421fa0e195f66589d621/`).

### Verification after merges 33-36 (`54b959aa9`, light, both modes)

- After merge 33 (`d70e3f07d`): ledger, Contract, FactProducerGate, MustDropUse, ClosureContext, OwnershipAgreement,
  MirVerifier and the corpus `control/`, `memory-safety/c10-*` and `fallible-take*` cases: 781/782 in both modes
  (`.buk/test-results/aac0e872.../` Production). The one failure was the census affinity, fixed in `fbd6547cd`:
  ledger 93/93 Production (`53dc6c3c.../`) and 93/93 shadow-assert (`c9520d08.../`). The full `memory-safety/` slice
  (2,221 cases, heavy) waits for heavy runs.
- After merges 34-36 and the two fixes: ledger, Contract, BorrowBaselineProduction, FactProducerGate,
  BorrowDiagnostic, TryMarker, ClosureContext and the corpus `scratch-claim-container`, `fallible-take`,
  `view-write-landing`, `borrow-closeout/`, `borrow-joins/`, `control/` and `memory-safety/c10-*` cases: 743/743
  Production (`.buk/test-results/fbdfdd1df7104d0cbeb5a5648e5c40c7/`), 743/743 shadow-assert
  (`.buk/test-results/cbe141d469de4d199601ed2016bfd210/`). The g10b Keep3 mirror (`reject SEM174`) is `ok` in
  `borrow-matrix run` in both modes.
- Census (BP-R200): the census row for Keep3 is precision (a false rejection): both members ran it 42 with no oracle
  violation. Owner is the OWNERSHIP successor (PARTIAL-MOVE part B); it stays pinned at SEM174 until part B decides it.

### Verification after the Sprint 2 re-merge (merges 39-40, `a41e58cf3`, light, both modes)

- Probes (native and oracle builds, both modes): r178's a1 and fn2-a1-change are the located SEM329 in all 8 cells
  (MIR061 before the re-merge; BP-R185 still owns the element-backing row); TV-20's three programs run 42 in every cell;
  r179's q01, q02, q03 and q06 are SEM329 in all 16 cells (EXITS's BP-R179 fix arrived with main).
- Interaction fixes: `150db1efd` (verifyResultContract under the ceiling, the stale `inferFrom/replacedBacking`
  allowlist entry removed; `view-replace-result-into-list` accepted on this tree, 42 natively and in oracle builds in
  both modes, moved to `run/borrow-core/view-replace-result-into-list-valid` by `remerge-census.py`; re-pins: bp-r199-v6
  SEM202 x2 at the block, list-span-split-half-alias-read one SEM202 (DIAG item 23), opaque-call-result-field-return
  SEM354 (BP-R186); MIR070 row twin mechanism) and `a41e58cf3` (relationProgram and inferFrom/factsAt under the ceiling).
- Focused selection (ledger, Contract, BorrowBaselineProduction, FactProducerGate, BorrowDiagnostic, Trust,
  WitnessDiagnostic, ThreadBoundary, ThreadCapture, NativeConcurrency Collect, and the corpus collect, borrow-core,
  ba11, r4, rr15, field-store, borrow-precision, g10b2, g10r, scratch-claim-container, fallible-take, borrow-closeout,
  borrow-joins, control, dq13 and span-index-shared-field cases): 1112/1121 in Production
  (`.buk/test-results/4f9e5e4f9b124bc69c753edf86a5f729/`) and 1112/1121 under shadow-assert
  (`.buk/test-results/0c950aaf7652430abc41f668952d9e3a/`). The 9 failures, unmarked:
  - the 7 BP-R191 Collect false rejections (SEM358 at `Std.Kernel.CollectIntoList`): TEMPLATE's open-type rule does not
    fix them; they go with the BP-R196 generalization to the CLOSEOUT-B successor;
  - `run/borrow-precision/fn2-forward-change-token` (SEM351) and its twin `fail/borrow-precision/fn2-forward-old-payload-write`
    (SEM351 instead of SEM202): BP-R199's retention of a call inside a return operand (`return Swap(change slot, next)`)
    is checked as a callee escape, while `let r = Swap(change slot, next); return r;` runs 42; main's compiler also
    rejects the return-operand form. A false rejection reported to the coordinator.

### Verification after the RESIDUALS merge (`13f68d719`, light, both modes)

- The merge-40 selection plus ProjectionHostile, ReclaimPlanParity, TrustBoundary and the corpus fr1, g4b2d, relations and
  carried-loan cases: 1565/1742 in Production (`.buk/test-results/cf11d1e9c1ff482cae99b24c0944ff38/`) and 1565/1742 under
  shadow-assert. Failures: the 9 known ones (7 BP-R191 Collect, 2 fn2-forward BP-R199) and 168 ReclaimPlanParity fingerprint
  goldens (first run of that class on this branch; identity-only differences, owed to the single BP-R150 re-capture, which must
  show every moved fingerprint is explained). FR1 stays unqualified under BP-R209 until RESIDUALS-W4's fix is merged.


### BP-R210: parity hashes of rejected cases (`f9fde258f`, `1b5d50fa4`)

- Symptom: DenseParity t3-7 differed between two captures of one binary on all 50 `fail/*` rows.
- Cause: DIAG item 3 (`b9cd82dbf`) has the session localize its own driver failures into
  `PackageDiagnostics(sources, diagnostics)`. The t3-7 hashes printed that failure with `%A`, which includes each
  `DiagnosticSource.SourceFile`: the absolute path of the capture's fresh artifact directory. Main `6560eba58` still printed
  `UserDiagnostics` and was stable: two process captures are byte-equal.
- Fix (ruling BP-R223): one owner, `PrimitiveParity.failureText`. It renders the diagnostics and each source's file id and
  content hash, never the path. DenseParity and MirRenumbering t3-7 use it. No other parity class hashes a `CompilerFailure`.
- Evidence:
  - The regression `a rejected case hashes the same in two captures` fails before the fix (fi2-bisect, `c989e1308` plus the
    test only) and passes after it.
  - At `f9fde258f` plus the accessor fix, two process captures of the 100 corpus rows are byte-equal.
  - Scripts: `scripts/bp-r210/` (`applydump.py`, `rankdump.ps1`, `rankdump.fs.txt`).

### ReclaimPlanParity: 168 t3-3 fingerprint goldens, adjudicated identity-only

- Method: a rank dump (`scripts/bp-r210/rankdump.ps1`) records each t3-3 row's Primitive render (authority, body) and its
  fingerprint. It ran on main `6560eba58` (168/168 equal the golden, `cmpgold.py`) and on `f9fde258f`, and the two dumps were
  compared field by field (`rkfields.py`, `rkstrip.py`, `rkmulti.py`).
- Results:
  - **Authority, 168/168.** The new `ParameterRoles` authority field (BP-R170, CLOSEOUT-TRUST).
  - **Source map, 167.** The source-map and origin fields (`SourceBlocks`, `SourceLocals`, `SourcePoints`,
    `SourcePatternLocals`, `LocalOrigins`, `FunctionOrigins`, `SourceMapProof`). Std.Kernel's Collect contract edit
    (`backed_by(result, storage, self)`, RESIDUALS CRS1) moves kernel source positions.
  - **Equal after stripping, 156.** Without those fields, 156 renders are byte-equal.
  - **FunctionId numbering, 2 rows.** `g10b2-stringmap-key-inner|outer-valid` also number application FunctionIds
    differently. Their token multiset is equal up to FunctionIds.
  - **Async digest, 10 rows.** callable-env-drop `async-*`, `runtime-host-policy` and change-restore
    `restored-before-await` also differ in the imported `AsyncAbiDigest`. Its descriptor includes `ProjectionCohort.current`,
    which moved from `relation-2` to `relation-3` (FN2, RELATIONS).
- Conclusion: no body instruction, reclaim or defer differs. The goldens wait for the single BP-R150 re-capture.

### Failures after merges 46-47 (`8d420ceb4`, both modes, 4408/4413)

1. DenseParity t3-7 golden: owed to BP-R150.
2. `FactProducerGate` size ceiling: `BorrowForwarding.incomingDependencies` is over the ceiling. It comes from CLOSEOUT-B's
   WIP `7a4d31712` (`storesOnlyBacking`).
3. `fail/borrow-precision/r5-replace-spare-used-before` (expects SEM358) compiles.
4. `fail/memory-safety/g4b2b3-fail-change-param-aggregate` reports SEM202 instead of SEM351, and is still rejected.
5. `fail/borrow-closeout/open-element-pair-field-scratch-escape`: fails by design. It is the open soundness row
   `soundness/template-open-field-beside-allocation`.

Items 2 and 3 first fail at the CLOSEOUT-B merge `277b3d507` (they pass at `1b5d50fa4`) and are reported to CLOSEOUT-B.
Item 4 already fails at `1b5d50fa4`, after RESIDUALS `0b3fb14b8` (BP-R209: fail exits checked). It is a
diagnostic-only move: the program stays rejected. It is reported to RESIDUALS.

### Merges 48-49 and the BP-R214 matrix snapshot

- **MERGE 48** CLOSEOUT-B `1c9ef085b` (FIXED-2: BP-R227, BP-R229 `storesOnlyBacking` extracted) at `8571f776a`.
  MirRelationInference.inferFrom: CLOSEOUT-B's `deferredToApplications` guards the result exit only. It sits beside
  RESIDUALS's per-exit `exitType`/`ResultExit` form (FR1), and the failure exit keeps its own reading. The census went
  through an identity merge.
- **MERGE 49** EXITS `981720910` (READY: BP-R232, BP-R230 records, twin pins) at `ebeb68a6b`. EXITS's regenerated
  `buk.lock` files were taken, and `locks` passes (10 current).
- **Re-pin `BorrowDiagnosticTests`.** EXITS BP-R211 (`recoverDerivedWrites`) joins the element backing through the
  derived write token at the escaping return, so the report on `scratch-claim-container-token-claim-call` lost its
  note "retained through write token 'slot' here" at the `Move` call. Verdict and message are unchanged (SEM351 at
  77:5). The related spans are now `'temp' is declared here` (the scratch block) and `'Run' is declared here`. The test
  is renamed and pinned to what the report names. This is a diagnostic precision loss, carried as a follow-up for the
  witness owner.
- **BP-R150 follow-up (BP-R234a).** The replay-path-repair collection is re-captured on the final tree as a new run.
  BorrowBaselineReplayConsumerTests consumes a retained collection whose inputs bind the library tree, and the
  kernel.buk CRS1 edit moved `libraryInputSha256` from `5187444e` to `387cef52`. The ledger's staleness gate rightly
  refuses the old observations. Follow-up: the replay consumer design breaks on any Std edit; a library-versioned
  collection would avoid the per-change re-capture.

**BP-R214 full matrix snapshot.**
- Run on `2a8d607fd` (EXITS BP-R211 merged), with `BUK_VERIFY=shadow-assert` and oracle builds
  (`.buk/snap/snap3.ps1`), against `snap-r203` (`0873d6562`, the same src and lib as main `6560eba58`).
- 3276 cases, 3178 of them common to both snapshots.
- Verdict moves: 42 in all, none of them accepted to rejected. 24 change diagnostic IDs only, 1 goes from internal to
  rejected, and 17 go from rejected to accepted, each exit 42 in an oracle build.
- The rest: 1071 diagnostic text or position changes (919 text, 152 position), and `inputSha256` on every case (the
  library change).
- Non-ok classes:
  - unchanged from main: 5 `aw*` SEM416, `gi02` MIR032, `ie40` x2;
  - `g4b2b3/fail-change-param-aggregate`: adjudicated by RESIDUALS;
  - `m7/i2-std-stringmap-add-span-valid`: FR1, with a stale header;
  - the new `total-verify/tv19b-sf-imported-generic-binding-write-while-bound`, accepted against its `reject SEM202`
    header in both library modes. It went to CLOSEOUT-A-W2 for a blocking adjudication.

**WITNESS WE-3 matrix-move table** (the verdict moves of Sprints 3-5 against main):

| Case (tests/borrow-matrix/) | main `0873d6562` | `2a8d607fd` | Move | Owner |
| --- | --- | --- | --- | --- |
| `audit/b2/a23-interface-view.buk` | rejected SYN009,SYN071,SYN072,SYN073 (unsupported) | rejected SEM105,SYN009,SYN071,SYN072,SYN073 (unsupported) | diagnostic IDs | WITNESS/DIAG additional located report |
| `audit/b5/ct03-failure-payload-borrows-arg.buk` | rejected SEM351 (unsupported) | rejected SEM202 (unsupported) | diagnostic IDs | PLACES FIELD-STORE-LOAN-001 / WITNESS place paths |
| `audit/b5/ct04-failure-payload-borrows-arg-expr.buk` | rejected SEM351 | rejected SEM202 | diagnostic IDs | PLACES FIELD-STORE-LOAN-001 / WITNESS place paths |
| `audit/b5/lp03-view-carried-in-struct-across-backedge.buk` | rejected SEM351 | rejected SEM202 | diagnostic IDs | PLACES FIELD-STORE-LOAN-001 / WITNESS place paths |
| `audit/b6/dg01-mutview-array-in-look-container-getmut.buk` | rejected SYN019,SYN035 (unsupported) | rejected SEM202,SYN019,SYN035 (unsupported) | diagnostic IDs | CLOSEOUT-A dg01b |
| `audit/b6/dg02-mutview-array-in-look-container-asmutablespan.buk` | rejected SYN019,SYN035 (unsupported) | rejected SEM202,SYN019,SYN035 (unsupported) | diagnostic IDs | CLOSEOUT-A dg01b |
| `audit/b7/dg01b-mutview-array-in-look-container-getmut.buk` | internal (internal-error) | rejected SEM202 (unsupported) | internal to rejected | CLOSEOUT-A dg01b |
| `audit/b7/dg02b-mutview-array-in-look-container-asmutablespan.buk` | rejected SEM354 (unsupported) | rejected SEM202 (unsupported) | diagnostic IDs | CLOSEOUT-A dg01b |
| `box-take/assign-field-valid.buk` | rejected SEM351 (known-failure) | accepted 42 | rejected to accepted | PLACES FIELD-STORE-LOAN-001 |
| `box-take/assign-field-write.buk` | rejected SEM351 | rejected SEM202 | diagnostic IDs | PLACES FIELD-STORE-LOAN-001 / WITNESS place paths |
| `evidence/direct-local-field-store.buk` | rejected SEM351 (unsupported) | accepted 42 | rejected to accepted | PLACES FIELD-STORE-LOAN-001 |
| `g10b/collect-claim-retaining-resources-discharge.buk` | rejected SEM351 | accepted 42 | rejected to accepted | RESIDUALS CB1/CRS1 |
| `g10b/fallible-take-mutable-alias-aggregate-token.buk` | rejected SEM351 | rejected SEM174 | diagnostic IDs | OWNERSHIP BP-R61 retention (BP-R200, Keep3) |
| `g10b/scratch-claim-container-token-aggregate-scratch.buk` | rejected SEM351 | rejected SEM329 | diagnostic IDs | CLOSEOUT-C held-token store (SEM329) |
| `g10b/scratch-claim-container-token-aggregate-self-field.buk` | rejected SEM351 | rejected SEM329 | diagnostic IDs | CLOSEOUT-C held-token store (SEM329) |
| `g10b/scratch-claim-container-token-aggregate-token-allocator.buk` | rejected SEM351 | rejected SEM329 | diagnostic IDs | CLOSEOUT-C held-token store (SEM329) |
| `g10b/scratch-claim-container-token-aggregate-two-tokens.buk` | rejected SEM351 | rejected SEM329 | diagnostic IDs | CLOSEOUT-C held-token store (SEM329) |
| `g10b/scratch-claim-container-token-tuple-self-field-forward.buk` | rejected SEM351 | rejected SEM329 | diagnostic IDs | CLOSEOUT-C held-token store (SEM329) |
| `g10b/scratch-claim-container-token-tuple-self-field.buk` | rejected SEM351 | rejected SEM329 | diagnostic IDs | CLOSEOUT-C held-token store (SEM329) |
| `g10r/g10r-from-take-ownedarray-of-span.buk` | rejected SEM356 | rejected SEM202 | diagnostic IDs | RELATIONS T4.1 slot reading |
| `g10r/g10r-iface-take-list-of-span.buk` | rejected SEM356 | rejected SEM202 | diagnostic IDs | RELATIONS T4.1 slot reading |
| `g10r/g10r-iface-take-ownedarray-of-span.buk` | rejected SEM356 | rejected SEM202 | diagnostic IDs | RELATIONS T4.1 slot reading |
| `g10r/g10r-sf-from-take-span` | rejected SEM356 | rejected SEM202 | diagnostic IDs | RELATIONS T4.1 slot reading |
| `g10r2/default-view.buk` | rejected SEM356 | accepted 42 | rejected to accepted | RELATIONS BA11/T4.1 |
| `g10r2/nested-view-transfer.buk` | rejected SEM356 | accepted 42 | rejected to accepted | RELATIONS BA11/T4.1 |
| `g2b2/rr15b-generic-iterator-pull.buk` | rejected SEM202 (known-failure) | accepted 42 | rejected to accepted | REPAIRS R1 (BP-R190) |
| `g2b2/rr15d-generic-iterator-first-item.buk` | rejected SEM202 (known-failure) | accepted 42 | rejected to accepted | REPAIRS R1 (BP-R190) |
| `g2b3/fr03-c04-p51-stringmap-failure-payload.buk` | rejected SEM351 (known-failure) | accepted 42 | rejected to accepted | RESIDUALS FR1 (not cited until BP-R233) |
| `g2b3/fr03-failure-payload-take.buk` | rejected SEM351 (known-failure) | accepted 42 | rejected to accepted | RESIDUALS FR1 (not cited until BP-R233) |
| `g4b/s7-product-holder-overwritten-live.buk` | rejected SEM351 | rejected SEM202 | diagnostic IDs | PLACES FIELD-STORE-LOAN-001 / WITNESS place paths |
| `g4b2b3/fail-change-param-aggregate.buk` | rejected SEM351 | rejected SEM202 (wrong-diagnostic) | diagnostic IDs | RESIDUALS P2-1 (adjudicated: SEM202 is the first diagnosis) |
| `g4b2b3/field-store-product-holder-live.buk` | rejected SEM351 | rejected SEM202 | diagnostic IDs | PLACES FIELD-STORE-LOAN-001 / WITNESS place paths |
| `g4b2b4/field-store-product-holder-live.buk` | rejected SEM351 | rejected SEM202 | diagnostic IDs | PLACES FIELD-STORE-LOAN-001 / WITNESS place paths |
| `g4b2b4/field-store-product-valid.buk` | rejected SEM351 (known-failure) | accepted 42 | rejected to accepted | PLACES FIELD-STORE-LOAN-001 |
| `g4b2b4/field-store-token-valid.buk` | rejected SEM351 (known-failure) | accepted 42 | rejected to accepted | PLACES FIELD-STORE-LOAN-001 |
| `m7/i2-std-stringmap-add-span-valid.buk` | rejected SEM351 | accepted 42 (wrong-code) | rejected to accepted | RESIDUALS FR1 (not cited until BP-R233; stale `reject SEM351` header) |
| `opaque-admission/mixed-callable-coercion.buk` | rejected SEM410 | rejected SEM359 | diagnostic IDs | JOINS B0-above (BP-R186) |
| `opaque-admission/mixed-explicit-producer.buk` | rejected SEM410 | rejected SEM358 | diagnostic IDs | JOINS B0-above (BP-R186) |
| `opaque-admission/mixed-generic-producer.buk` | rejected SEM410 | accepted 42 | rejected to accepted | JOINS B0-above (BP-R186) |
| `opaque-admission/mixed-nested-producer.buk` | rejected SEM410 | accepted 42 | rejected to accepted | JOINS B0-above (BP-R186) |
| `relation-completion/mixed-opaque-valid.buk` | rejected SEM410 | accepted 42 | rejected to accepted | JOINS B0-above (BP-R186) |
| `relation-completion/mixed-opaque-write.buk` | rejected SEM410 | rejected SEM202 | diagnostic IDs | JOINS B0-above (BP-R186) |

**Verification on `508fa3800` (merges 48-49 and the re-pin).**
- Selection: the merge-47 set, plus BorrowDiagnosticTests and EXITS's bounded-budget native test.
- Results: 4458/4461 in both modes. Production: `.buk/test-results/c20fc37faf2045eaa8e206f65c716217/`.
  shadow-assert: `4a9e03cbc5244761bb4902cd18163c22/`; this half was rerun alone after an app crash broke the first
  wrapper's console pipe (infrastructure).
- The three failures are all expected:
  - the DenseParity golden (BP-R150);
  - `r5-replace-spare-used-before`, which stays accepted under BP-R231 (re-pinned by CLOSEOUT-B s1);
  - `g4b2b3/fail-change-param-aggregate`, adjudicated by RESIDUALS, with its pin in RESIDUALS's next commit.
- These now pass: the size ceiling, the open-element-pair pin, the el1 pin, the Collect cases and the BP-R210
  regression.
- Infrastructure: the rep7 wrapper had hung since the 10:47 OOM (lld-link children stuck), and its process tree was
  stopped.

### Merges 50-52, the intake records and the final-review fixes (FINAL-INT-6)

- **MERGE 50** CLOSEOUT-A `6d5786d4f` (BP-R239: `tv19b-sf-imported-generic-binding-write-while-bound` is sound, re-pinned
  accept 42; unsafe twins callable-write SEM202 and discard SEM149) at `accbd0da8`. Census: identity merge.
- **MERGE 51** RESIDUALS `97be3c294` (BP-R233: the stated ceiling and the frame-escape check at every fail exit; g4b2b3
  re-pinned SEM202 with twins) at `247fef7ed`. Census: identity merge. rev-residuals-2 r4 is CLEAR on it, so the FR1/try
  cells are citable and the FR-03 family closed by `bp-r221-census.py` item 3.
- **MERGE 52** CLOSEOUT-B `03e206594` (FIXED-3: Span s1 MIR062 now a located SEM358; BP-R231 twins
  `replace-span-payload-{stored,put,token-write}-before`) at `3d2333efa`. One real census conflict: row
  `internal-error/replace-return-explicit-contract-MIR062` was adjudicated on both sides. `census-merge.py` gained
  `--take-theirs <row>`; `bp-r231-census.py` keeps the integration branch's R5 refs and reason, and moves
  `fail/borrow-precision/r5-replace-spare-used-before` to `run/` (accepted, 42, BP-R231), so it is no longer an unsafe twin.
- **Verification.**
  - rep15 (`247fef7ed`: merges 50-51): Production 4467/4469 (`.buk/test-results/703374ee6f6847b9be0a39c7c40aebd1/`),
    shadow-assert 4466/4469 (`e55a317437a846cea9fa18365526c1c7/`). The expected failures: the DenseParity golden (BP-R150) and
    r5 (re-pinned at merge 52). One shadow-only test race: EXITS's bounded-budget native test read `PrivateMemorySize64`
    after the child exited. Fixed in the test (`df1907fc6`); it is not a compiler failure. tv19b matrix 5/5 ok in both
    modes and both library modes.
  - rep16 (`3cfb7c21d`: merge 52 and the records) surfaced three things:
    - census drift from this writer's own edits (repaired in `0a561deba`);
    - fuzz case 190 (below);
    - `g10b2b-readline-scratch-inner-reader-valid` accepted to rejected (SEM358 in `LineReader.ReadLine`) after merge 52.
      This precision regression went to CLOSEOUT-B-W4.
    The g2b3 FR-03 matrix cases were ok in both modes and both library modes.
- **Oracle correction (BP-R247a).** The bki-relation fixed-budget run (seed 1) reported case 190 as admitted-invalid. The two rows are an exclusive and a shared fact on the exact same receiver place, with disjoint sources. That is the ratified FN3 stage-2 class-B pair (BP-R114, borrowing.md), which `RelationDescriptor.createPlain` admits by design. `FuzzBki.violation` predated class B. It now admits that pair and still reports every other overlap. No check was removed. The regressions cover both sides: the case-190 bytes are admitted; for the receiver, a parameter and the result, a shared source overlapping the exclusive source and a shared fact on a descendant place are refused BKI201.
- **FUZZ rows L1 and L3 (test-only, `4d4c65907`).**
  - The descriptor stream now draws PriorBackedBy rows.
  - The FN2/CRS1 exchange twin runs the re-sealed variant oracles: the prior payload retargeted to a Look input, a path or a non-result target; the prior payload dropped (FN7 weakening); forged Change-source retentions over a write token.
  - `GenuineTwin` and `ExchangeTwin` share `ResealedTwin`, and the soak records both.
  - Not covered here: L2 (Reclaimed, in the declarations section) and the borrow-program generator parts (`tools/generate-borrow-matrix.ps1`, not test-only). Both are carried to BORROW-CLOSEOUT-002 C10.
- **Records.**
  - Eight decision-log rows for the closeout rulings.
  - Trusted-base §10 rows.
  - Forgery F11-F15, parity L1-L6 and trust T5.4-10 as data.
  - The T5.6 named limits (VC1, FN7, BP-R70) and the residual register, filled with census ids.
  - Follow-up stubs in lanes C, H and L1.
  - Final review: surface 2 F2/F3/F5/F6/F8-F10 and surface 3 F2/F6 (`29b898287`), with census by `final-s3-census.py`.
- **MERGE 53** CLOSEOUT-A `e1f9df0b9` (MIR025 -> SEM166, MIR037 -> SEM227, MIR018 -> accepted 42; pins under
  borrow-closeout). Census: identity merge.
- **Whitespace.** Four CLOSEOUT-B `lib.buk` files ended in a blank line, which `git diff --check` refuses: the
  `sf-open-element-{option-escape,option-valid,pair-escape}` matrix pairs and the `sf-open-element-pair-valid` probe.
  The blank line was removed (whitespace only), and the two census cases were re-pinned by
  `integration-census-repin.py`.
- **rep18** (`29b898287`, the explain, driver, ledger, fuzz, projection and trust classes plus the g4b2b3 corpus):
  452/485 in both modes (Production `.buk/test-results/697bbcd9bbc544c8aae6dcf7794af3b6/`, shadow-assert
  `798e64cc19024a13a6a6735c271b1cfe/`). The 33 failures are the ImportFacts T2.1 goldens of the BP-R150 re-capture.
- **MERGE 54** CLOSEOUT-TRUST `53cb0a522` (rev-final-s3 F1/F3/F4/F5/F7: BP-R244a `capsuleContractProblem` drops
  FailureRelation like retention; forged-capsule cells for retention and FR1 failure; FN7 narrowed to result facts;
  §10 rows; forgery F16-F19, parity L7-L10; MIR063 cells) at `b9d54cf23`. Census auto-merged; re-pin no change.
- **rep19** (`b9d54cf23`: the rep16 focused set plus recursive-storage, fuzz, explain, driver, ImportFacts and
  MirVerifier): 4980/5016 in both modes (Production `.buk/test-results/34f053686a4d433d8ac902117226ae98/`, shadow-assert
  `2fb2d131b64f49749ee0d9f93aa6f3bb/`). Failures, each owned:
  - the DenseParity golden and 33 ImportFacts T2.1 goldens (BP-R150 re-capture);
  - `g10b2b-readline-scratch-inner-reader-valid` (merge 52, CLOSEOUT-B-W4);
  - `run/recursive-storage/derive-generic-option`: SEM354 at 20:5, a REPAIR regression.
- **derive-generic-option bisect.** The case runs on main `6560eba58` and at merge `c989e1308`. It fails at `277b3d507` (CLOSEOUT-B `8546f16de`, the BP-R219 container-path gate) and at every later head. One commit in that range is still untested: `07d5e40f2` (RESIDUALS `0b3fb14b8`), whose bisect build failed. The likely cause is the open-element gate: an allocating `Chain[T]` result that holds a Copy `T` taken from a parameter. The exact merge is still to be confirmed.
- **To verify (final-review surface 4): build cache keys include compiler identity.** RESIDUALS-W6 saw a probe build in
  a reused `BUK_CACHE_DIR` print none of a rebuilt compiler's debug output, as if served from cache. Tests use fresh
  caches, so test evidence is unaffected.

### Queue item 0: the BP-R245 cherry-pick and rep20 (FINAL-INT-7)

- **CHERRY-PICK 55** RESIDUALS `73641c0b0` (BP-R245 caller-side CRS1 narrowing: a view leaf of loan-free elements
  contributes nothing to a view-free result; F4 input payload under the empty failure ceiling is SEM358 with the
  failure-facts advice) as `2bd025cbb` (`git cherry-pick -x`, clean; mapping `73641c0b0 -> 2bd025cbb`). The RESIDUALS
  branch was not merged: `73641c0b0` sat on FR-04 WIP `39bf8763e`, unreviewed at the time. Census: no conflict;
  `integration-census-repin.py 6383be76b --apply` no change. Member review: rev-residuals-2 r5 CLEAR
  (`.buk/reviews/rev-residuals-r5-bpr245.md`).
- **rep20** (`2bd025cbb`: the rep19 focused set plus the bp-r245, iterator and Collect corpus), both modes: 4991/5027
  (Production `.buk/test-results/7cd622c0a26448f0b061ca75c98edf1f/`, shadow-assert
  `.buk/test-results/c1d0251a76da42a8ad7a4cba47f808fe/`). The 36 failures are identical in both modes and identical to
  rep19's: DenseParity and 33 ImportFacts T2.1 goldens (BP-R150), `g10b2b-readline-scratch-inner-reader-valid`
  (CLOSEOUT-B-W4), `run/recursive-storage/derive-generic-option` (bisect open). The bp-r245 pins and
  `fr1-stated-contract-omits-failure` (SEM358) pass. Matrix pairs `tests/borrow-matrix/bp-r245` ok 2/2 in source-path
  and published-artifact, in Production and under shadow-assert (`.buk/rep20/matrix-*`, `.buk/bpr245/matrix-shadow-*`).
- **No FR-04 underneath (coordinator caveat).** The reviewer's probes ran over FR-04 WIP; on this tree, without FR-04,
  every one stays rejected, in both modes, with a fresh cache per compiler (BP-R249; `.buk/bpr245/all.sh`):
  a10 (`fail/memory-safety/bp-r245-collect-view-items-write`, a main miscompile) SEM202; m1d (struct-of-view items,
  StableShared) SEM202; m7w (generic Collect over View items) SEM202; the matrix pair `sf-collect-view-items-write`
  SEM202 in both library modes.
- **DIAG row** `diagnostic/bp-r245-collect-view-items-write-published-unlocated` (by `bp-r245-diag-census.py`): in
  published-artifact mode that pair's SEM202 and its related spans carry no position (source-path: 12:5). REPAIR,
  carried to BORROW-CLOSEOUT-002 C9 (BORROW-DIAG-REPORT-SPANS-001). BorrowBaselineLedger 93/93.

### Merges 56-57 (JOINS, RESIDUALS FR-04), rep21 and two open soundness rows (FINAL-INT-7)

- **MERGE 56** JOINS `880a6a112` (rr29 carried as a correct rejection by contract, BP-R250/BA12; no compiler change;
  `template-look-before-change-*` pins) at `a994ff86d`. Census identity merge; `joins-rr29-census.py` unchanged;
  re-pin no change.
- **MERGE 57** RESIDUALS `1a266cfee` (FR-04: `BorrowRecovery.elementStorageCore` Next/Iter arms; includes BP-R245
  `73641c0b0`, already present as `2bd025cbb`) at `523718994`. Census identity merge; `tests/borrow-matrix/README.md`
  conflict resolved by keeping both the bp-r245 and the fr04 bullets; re-pin no change.
- **rep21** (`523718994`: the rep20 set plus the carried-loan and borrow-joins corpus), both modes: 5005/5041
  (Production `.buk/test-results/ea5370ef1f89435f8ce56cc6b43ecb9a/`, shadow-assert
  `.buk/test-results/d9558eb2710c4a3dada77e598c23ddc0/`), the same 36 owned failures as rep19/rep20 in both modes.
  Matrix `bp-r245` and `fr04` pairs ok 2/2 in source-path and published-artifact. a10, m1d and m7w stay SEM202 in both
  modes on this head.
- **Open soundness rows (nothing lands while either is open)**, by `integration-soundness-census.py`:
  - `soundness/collect-lending-spans-source-mutate` (CLOSEOUT-B-W4, FIXED-4): `fail/memory-safety/collect-lending-spans-source-mutate`
    (Collect of lending spans through a generic helper, then `source.Buf.Reserve` while the list lives). Main
    `6560eba58` rejects it SEM351 at 28:26 (`items.AddReserved(take item)` in `GatherStep`); on `523718994` it is
    accepted in both modes, native 42, oracle build exit 0xDDDDDDDD (poison read). The pin is red until FIXED-4.
  - `soundness/fr04-element-read-after-in-body-write` (RESIDUALS-W7, BP-R252; rev-residuals-2 r6 P1-1): the pins
    `carried-loan-look-list-element-stored-set-before-iter-scratch` (n6c2, SEM351 @ 13:40),
    `-index-store-before-iter` (n6g) and `-set-before-iter` (n6h) (SEM351 @ 14:29), the base `97be3c294` positions.
    All three are accepted on `523718994` (red until the fix); the FR-04 pins themselves pass (10/10).
- **Weave (coordinator check).** `grants -Manifest dogfood/Weave/buk.toml` fails on `6d7992173` with two SEM356 ("'Push' does
  not refine its contract: it retains 'frontier', 'value'"; main.buk:72 and 90); main `6560eba58` passes; bsum and Rift
  pass. Minimal probe `.buk/weave/p/w1-frontier-push.buk`. `git bisect --first-parent 6383be76b..b5dd51761` (scratch
  `fi2-bisect`, fresh cache per build): first bad `39704c52e` (merge RESIDUALS `b8cf1bddf`, CRS1/v11), its first parent
  `01150ae4b` good. REPAIR, owner RESIDUALS (BP-R254).
- **derive-generic-option bisect closed.** At `07d5e40f2` the case runs 42 (oracle 42; bukc-host probe, since that
  commit's test project does not compile), so the first bad merge is `277b3d507` (CLOSEOUT-B `8546f16de`, BP-R219).
- **MERGE 58** PLACES `429b6980c` (S3 REPAIR, BP-R248 `soundness/look-indexed-element-copy-dangling-stack`, BP-R243)
  at `130c8f4ca`. Census identity merge, re-pin no change. **rep22** (rep21 set plus every `run/` corpus case, `array`
  and `borrow-witness`), both modes: 5692/5747 (Production `.buk/test-results/ada5569529b24a25be1b1845f76d2c49/`,
  shadow-assert `d6deb3995169428aaa59afd09684d483/`), identical sets: the 36 owned failures, the 4 red soundness pins
  and 15 `run/io-lines/*`, all SEM358 in `Std.IO.Buffered.LineReader.ReadLine`, the diagnostic `g10b2b-readline` already
  showed before this merge (CLOSEOUT-B-W4's item).
- **MERGE 59** RESIDUALS `253c43d16` (BP-R252 fix) at `2159655cd`. Census: the row
  `soundness/fr04-element-read-after-in-body-write` conflicted with this integration's own copy; `census-merge.py
  --take-theirs` takes the member's adjudication. **rep23**, both modes: 5020/5062 (Production
  `.buk/test-results/165467fbd93b408293af140513cd3971/`, shadow-assert `74c461da06cb4b1c874a236b658b1212/`). The five
  BP-R252 pins pass; a10, m1d and m7w stay SEM202. New failures from this merge: `run/borrow-precision/r5-replace-spare-used-before`
  (SEM358 @ 59:5 in `Swap`, a false rejection) and four `fail/borrow-closeout/replace-span-payload-*` (an extra
  SEM351); owner RESIDUALS-W7.
- **Open soundness row** `soundness/look-indexed-element-view-stored-into-change-param` (PLACES-W5, BP-R253;
  rev-places-s3 r1): pins `fail/borrow-precision/look-indexed-element-view-stored-into-change-param` (s1, SEM351 @ 11:54)
  and `look-indexed-element-local-view-stored-into-change-param` (t3w, SEM351 @ 14:5), main's positions; red until
  the fix. Added by `integration-soundness-census.py`.
- **BP-R255 (integration fixes; RESIDUALS-W7 retired).** (a) `r5-replace-spare-used-before` returns to REPAIRS's original
  pin `fail/borrow-precision/r5-replace-spare-used-before` (SEM358 @ 59:5; header cites BP-R252/BP-R255): BP-R252's
  flow-insensitive guard sees the Replace's own write into `from`'s element, so the BP-R231 precision gain is lost
  (a precision loss, not a REPAIR; main has no R5). The precise exemption is BORROW-CLOSEOUT-002 C4b. Its BP-R231 unsafe
  twins stay. (b) `fail/borrow-closeout/replace-span-payload-{put-before,token-write-before,stored-before,explicit-contract}`
  are re-pinned SEM358 -> SEM351 @ 13:5 ("a borrowed value in 'Swap' escapes through this return, which outlives
  'span'"), still rejected, diagnostic only. Census by `bp-r255-census.py`, then the re-pin.
- **MERGE 60** EXITS `5ea82fe70` (BP-R238/BP-R238c/BP-R238d) at `9acf36615`. Real conflict in `BorrowRecovery`: BP-R252
  had extracted BP-R211's write scan as `derivedWriteSites` (also read by `parameterElementsWritten`), and EXITS rewrote
  the same scan as `scanDerivedWriteInputs` with `tokenMayWriteLocal` in `reaches`' fail-closed branch. One scan stays:
  `derivedWriteSites` takes the BP-R238c branch, `derivedWriteInputs` flattens it, and `scanDerivedWriteInputs` and the
  second `viewLocal` are gone (`tokenMayWriteLocal` moves before the scan). BP-R238c's exclusion therefore also feeds
  BP-R252's guard. `BorrowRelationNativeTests` takes EXITS's `boundedBuild`, which carries the exited-child fix.
- **MERGE 61** RESIDUALS `95bb35cdc` (BP-R254, Weave) at `e1490c3a6`. **rep24**, both modes: 5052/5106 (Production
  `.buk/test-results/f1940c34e67e4262867b99358421c78d/`, shadow-assert `d634d1ad90da4e218e4cb1be656fb0df/`), identical
  sets: the 34 BP-R150 goldens, 15 `run/io-lines/*` and `g10b2b-readline` (CLOSEOUT-B-W4), `derive-generic-option`
  (CLOSEOUT-B), and the red pins `collect-lending-spans-source-mutate` (CLOSEOUT-B) and the two BP-R253 pins. The
  BP-R255 pins, `bp-r238*`, `bp-r254*` and the derived-write theory pass; a10/m1d/m7w SEM202. `grants -Manifest`
  passes for Weave, bsum and Rift.
- **MERGE 62** PLACES `eaff65688` (BP-R253 fix: one `MirFacts.lentArgumentStorage` owner). PLACES pins the same s1 and
  t3w programs as `fail/borrow-precision/look-indexed-element-store-change-field{,-local-array}` (identical below the
  header) with the row `soundness/look-indexed-element-store-sink`, so the integration's two pins are removed and its
  row folded away by `bp-r253-dedup-census.py`. The BP-R133 adjudication of
  `integration-observation/BP-R53/x-field-loop-view-SEM351` is identical to this branch's after the merge.
- **rep25** (`a760a170b`: the rep24 set plus every `run/` corpus case, `array` and `borrow-witness`), both modes: 5734/5786
  (Production `.buk/test-results/70cebf37a9bc4b0f95fbb5a3009932a8/`, shadow-assert `9b2606dfcf0444a1afb1c54b345cdc86/`),
  identical sets: the 34 BP-R150 goldens, 15 `run/io-lines/*` and `g10b2b-readline` (CLOSEOUT-B-W4),
  `derive-generic-option` and the red pin `collect-lending-spans-source-mutate` (CLOSEOUT-B). PLACES's BP-R253 pins pass.
  a10/m1d/m7w SEM202 in both modes; Weave, bsum and Rift `grants -Manifest` pass. rev-places-s3 r2 CLEAR.
- **Open soundness row** `soundness/nested-call-argument-retention-escape` (BP-R256, a defect on main too; EXITS-W9;
  rev-places-s3 r2): pins `fail/borrow-core/bp-r256-nested-call-arg-escape-local` (x9, `l.AddReserved(Id(b.AsSpan()))`,
  SEM351 @ 17:77) and `-non-indexed` (x2b, `l.AddReserved(ItemsB(b))`, SEM351 @ 17:89), at the AddReserved call where
  the direct form `l.AddReserved(b.AsSpan())` and the let-bound form are located today; both accepted then (red until the
  fix). Added by `integration-soundness-census.py`; ledger 93/93. Closed by EXITS-W9 `c862d8eb3` (BP-R256, merge 64:
  EXITS's pins and census row replace the integration's).
- **MERGE 63** CLOSEOUT-B `c2694f939` (FIXED-4: BP-R236 provenance rule, BP-R251a, readline and io-lines,
  derive-generic-option, GetOrInit, CPair MIR062, forwarded-lending, the destructure escapes) at `5e1bc8cce`. Census
  identity merge, re-pin no change. **rep26** (rep25 set plus forwarded-lending, scope and thread corpus), both modes:
  5783/5819 (Production `.buk/test-results/9d4cf9f49a8a449b9dee6b455863644b/`, shadow-assert
  `d47ff5b9a4044f70a754e8b345325f19/`), identical sets: DenseParity and 33 ImportFacts T2.1 goldens (BP-R150) and the two
  red BP-R256 pins. `collect-lending-spans-source-mutate`, the io-lines cases, `g10b2b-readline` and
  `derive-generic-option` pass; the lend-mutate probe is SEM351 in both modes. Weave, bsum and Rift pass.
- **MERGE 64** EXITS `9262eeaa1` (BP-R256 fix `c862d8eb3`, `BorrowForwarding.storesBorrowedResult`): the integration's
  two same-named pins take EXITS's files (`git checkout --theirs`), and its row
  `soundness/nested-call-argument-retention-escape` takes EXITS's adjudication (`census-merge.py --take-theirs`).
- **lend-mutate row** (`bp-r251a-census.py`): `soundness/collect-lending-spans-source-mutate` drops `accepted-unsound`
  for `integration-executed-observation`, with the FIXED-4 fix and the rep26 evidence in its reason. The ledger closes a
  soundness row only on an anchored executed observation that rejects its program (BP-R90), which the PRECHECK re-triage
  executor records, so it stays open like the other fixed programme rows until then. No other programme-owned
  soundness row carries `accepted-unsound`.
- **rep27** (`8675e2c85`: the 9 bp-r256 cases, every `fail/` and `run/borrow-core` case, BorrowBaselineLedger,
  DenseParity, ImportFacts and the probes), both modes: 282/316 (Production
  `.buk/test-results/7876df3c8ab74a98abc0fac30049bc0e/`, shadow-assert `3602520954fe4ecf8864c82cdb35b517/`). The 34
  failures are the DenseParity golden and 33 ImportFacts T2.1 goldens (BP-R150 re-capture). The bp-r256 pins pass;
  a10/m1d/m7w SEM202 and lend-mutate SEM351 in both modes.
- **MERGE 65** EXITS `f5a7b9c98` (EXITS-W10: BP-R256 review r1 F1/F2 pins, eight new
  `bp-r256-nested-call-arg-escape-*` corpus cases, tests and records only) at `883eebeb0`. Git merged the census
  textually; `census-merge.py` over the three synthesized index stages (`--take-theirs
  soundness/nested-call-argument-retention-escape`) reports no real conflict and is byte-identical to the textual
  result; integration re-pin: no change. `Category=BorrowBaselineLedger|(Category=Corpus&DisplayName~bp-r256)`, both
  modes: 110/110 (Production `.buk/test-results/4709444dd3074f5fa72c99bd7e4ab1b9/`, shadow-assert
  `23a21542725b4563b59d7576afbd0a45/`; script `.buk/m65-both.ps1`, logs `.buk/m65/`).
- **PerfParity census for BP-R150** (pp28, 883eebeb0): `Category=PerfParity` plus the 13 ReplayConsumer tests, both
  modes: 439/478, the same 39 red in both modes (Production `77343a4e9eda4e76997fc99ddee730a2`, shadow-assert
  `007b3af5f392413b8362bfb9647007e4`; lists `.buk/pp28/{prod,shadow}-failed.txt`); also red outside PerfParity: the
  33 ImportFacts T2.1 and 27 WireClosure T3.13 goldens. All are the BP-R150 capture list. The BP-R258 render hook
  (`e92c1fa8a`, `tests/Buk.Tests/ParityRender.fs`, off unless `BUK_PARITY_RENDER` is set) and `classify-parity.py`
  (`014e4ad48`) classify every moved golden field by field against the base `6560eba58` render before any capture.
- **BP-R259 attribution** (`classify-parity.py`, render-at-merge in the scratch tree `F:/Buk-worktrees/fi9-r`, never
  committed from): (a) the dense work counts are the BP-R128 producer plus the BP-R109 charge, and the two rows that go
  to 0 (`contract-generic-retention`, `wc07-nongeneric-control`) reject at P6 `verifyRefinement` (MIR062) before the
  work-ticking verification, codes unchanged (`KNOWN_WORK_ZERO`); (b) 109 imported-template SourcePoints rows are
  absent at `e09f8c042` and present at the DIAG merge `22169c0cc` (A); (c) 16 rows are a one-to-one CleanupId
  renumbering in one generated Std function, bisected to the RELATIONS merge `ab54437ab` (A, BP-R259c amended); the
  13 cases pass natively (`.buk/test-results/e1e28d600aee4e5e9c03ebeb927410a5/`) and in an oracle build
  (`ab8f16f88cf64d2ca84adb3292284fed/`); (d) the element-place row's points are absent at `6d7992173` and present at
  the PLACES merge `130c8f4ca` (B); (e) RwLock[T].Create gains the BP-R236g BackedBy facts (B; Mutex[T].Create
  publishes none, its native storage carries no own facts); (f) the render hook covers the T2.1 selection and T3.13
  closure texts (`94fb3fc20`): identity modulo hashes except one closure failure text gaining `Diagnostic.Fixes`
  (WITNESS T3.4, B). The classifier exits 0 on 107b48b8d's dump. ReclaimPlanParity 168 rows: all A.
- **MERGE 66** FINAL-ICE `14f1ec260` (BP-R257e, BP-R257g, census rows, stubs BINDER-PARALLEL-REPLAY-001 and
  CLOSURE-ENV-CONSTRAINTS-001) at `32e60f262`: roadmap and slices README take both sides; census identity merge
  (`census-merge.py --apply`); BORROW-CLOSEOUT-002 C6 gains the generic-use SEM164 row and C2 the rev-final-ice P3-1
  lines. Census re-pin `107b48b8d` (DenseParityTests.fs, moved by the render hook). **rep28** (rep26 set plus
  `ownership-ice/` and the `closeout-b` matrix), both modes: 5830/5864 (Production
  `.buk/test-results/ddb0398970ef4d828a8ca61b5473c97b/`, shadow-assert `4424df2af4da48abaf5dce58bd8c4eb0/`), identical
  sets: DenseParity and the 33 ImportFacts T2.1 goldens (BP-R150). Matrix bp-r245, fr04 and closeout-b in both library
  modes, the probes, and Weave, bsum and Rift grants pass.

- **MERGE 67** FINAL-ICE `ef625c158` (BP-R257h BodyBinding CancellationEdge parameter disposition, ownership-ice pins,
  census row diagnostic/generic-return-take-list-without-visible-take-SEM120) at `da676f98f`: census identity merge,
  re-pin no change; BORROW-CLOSEOUT-002 C6 gains the SEM120 row. **rep29** (rep28 set), both modes: 5833/5867
  (Production `.buk/test-results/ec20284644f94cc0b46c1da4456f7b05/`, shadow-assert `03dffe4535eb44e28a8b818add8d34c2/`),
  identical sets: DenseParity and the 33 ImportFacts T2.1 goldens; matrices, probes and Weave/bsum/Rift grants pass.
  Evidence classification on `da676f98f` (`ba55add49`, `bp-r150/`): exit 0, the one extra B is Once[T].GetOrInit gaining
  init (BP-R257e).

### FREEZE (FINAL-INT-9)

- **Item 1, BP-R150 re-capture** (`95299466b`, rulings BP-R258-R260). PERF-PARALLEL's `prepare-recapture.py` reads that
  sprint's own staged tables, so it cannot be reused. The parity tests gained a test-only `BUK_PARITY_RECAPTURE` writer
  (`ParityRender.recapture`), called with the value each complete-hash assertion computes. `apply-recapture.py`
  rewrites every fixture from those rows and from the `BUK_PARITY_CAPTURE` dumps of the native, interface, parse, import
  and wire classes. It checks that every rewritten row is in the classifier's moved set with its class, that no other row
  changes, and that the counts match. Four rows that WITNESS DIAG had already re-captured on the branch are listed. The
  C5 row keeps its decided hash. The pinned case is re-keyed to run/ (BP-R248). The log is
  `bp-r150/apply-recapture.log`. Afterwards `Category=PerfParity|ImportFacts|WireClosure` + DenseParity +
  StructuralFingerprint + ApplicationLocals pass, both modes: 571/571 (Production
  `.buk/test-results/3ecfcc43dc6840ea8d38e28792fbd046/`, shadow-assert `434ffbe8f9804b92b3d234a9f99e37ca/`).
- **BP-R234a/BP-R234b replay re-capture** (dedicated commits `097695f64` and `81d78429d`; **final-review surface 4**,
  harness/evidence gate code, Tier C). The collection was re-captured on `b56ee21b2` as run `replay-final-integration`.
  `replay-final-integration-faults` is its synthetic fault fixture: two wrong-code and two internal-error raw cases
  injected, with the TRX recorded as failed. The manifest is `replay-run-manifest-eaece913.json`: the historical
  manifest (kept) plus both runs. Producer: `replay-recapture.py`. The staleness gate is untouched. The 13 consumer tests
  take their counts and classes from the runs. Closure refusal is checked per failure class, on a row whose every failed
  observation has that class. BorrowBaselineReplay + Ledger, both modes: 119/119 (Production
  `.buk/test-results/ec98b0e4604a48aaa1523ab2120506b1/`, shadow-assert `050de96462164d0b9e6c3bc3998fe68b/`).
  **Non-vacuity** (scratch tree `F:/Buk-worktrees/fi9-r` at `81d78429d`, not committed): each weakening of the consumer
  makes its test fail, with `BorrowBaselineReplayConsumerTests` reaching 21/21 unweakened:
  - wrong-code closure exemption (both closure checks): 7 red;
  - internal-error closure exemption: 2 red;
  - wrong-diagnostic closure exemption: 1 red;
  - unsupported counted as a failure: 13 red;
  - verdictFailures ignoring wrong-diagnostic: 1 red;
  - the strict TRX gate reading retained: 1 red.
- **Replay outcomes for the re-triage** (run `replay-final-integration` against the historical `replay-path-repair`).
  The 7 historical wrong-code and 7 internal-error probes no longer reproduce. join-a-p-let stays wrong-diagnostic.
  Every row stays open until the re-triage executor records it (BP-R90):

| Case | Historical | Final integration | Census row |
| --- | --- | --- | --- |
| `join-a-p-assign.buk` | wrong-code | ok (rejected) | `fallible-join/a/p-assign` (open) |
| `join-a-p-let.buk` | wrong-diagnostic | wrong-diagnostic (rejected) | `fallible-join/a/p-let` (open) |
| `join-a-p-letty.buk` | wrong-code | ok (rejected) | `fallible-join/a/p-letty` (open) |
| `join-a-p-match.buk` | wrong-code | ok (rejected) | `fallible-join/a/p-match` (open) |
| `join-a-p-nested.buk` | wrong-code | ok (rejected) | `fallible-join/a/p-nested` (open) |
| `join-a-p-struct.buk` | wrong-code | ok (rejected) | `fallible-join/a/p-struct` (open) |
| `join-a-p-tuple.buk` | wrong-code | ok (rejected) | `fallible-join/a/p-tuple` (open) |
| `join-a-p-var.buk` | wrong-code | ok (rejected) | `fallible-join/a/p-var` (open) |
| `join-b-tk2.buk` | ok | ok (rejected) | `fallible-join/b/tk2` (open) |
| `join-b-tk3.buk` | ok | ok (rejected) | `fallible-join/b/tk3` (open) |
| `join-b-tk5.buk` | ok | ok (rejected) | `fallible-join/b/tk5` (open) |
| `join-b-tk6.buk` | ok | ok (rejected) | `fallible-join/b/tk6` (open) |
| `join-b-tk7.buk` | ok | ok (rejected) | `fallible-join/b/tk7` (open) |
| `join-b-tk8.buk` | ok | ok (rejected) | `fallible-join/b/tk8` (open) |
| `join-c-r4.buk` | false-rejection | ok (accepted, exit 42) | `fallible-join/c/r4` (open) |
| `join-d-r6.buk` | internal-error | unsupported (accepted, exit 42) | `fallible-join/d/r6` (open) |
| `async-two-closures.buk` | internal-error | ok (accepted, exit 28) | `internal/ASYNC-GENERIC-CLOSURE-FRAME-001` (open) |
| `cleanup-opposite-order.buk` | internal-error | ok (accepted, exit 42) | `internal/CLEANUP-JOIN-TAKE-001` (open) |
| `cleanup-same-order.buk` | internal-error | ok (accepted, exit 42) | `internal/CLEANUP-JOIN-TAKE-001` (open) |
| `cleanup-single-branch.buk` | ok | ok (accepted, exit 42) | `internal/CLEANUP-JOIN-TAKE-001` (open) |
| `forwarded-live-after-write.buk` | ok | ok (rejected) | `internal/FORWARDED-LENDING-DEFAULT-ICE-001` (open) |
| `forwarded-q1.buk` | internal-error | unsupported (accepted, exit 42) | `internal/FORWARDED-LENDING-DEFAULT-ICE-001` (open) |
| `forwarded-q1d.buk` | internal-error | unsupported (accepted, exit 39) | `internal/FORWARDED-LENDING-DEFAULT-ICE-001` (open) |
| `returned-match-take.buk` | ok | ok (accepted, exit 42) | `internal/MATCH-TAKE-TRANSFER-PLACEMENT-001` (open) |
| `span-index-shared-field.buk` | internal-error | unsupported (accepted, exit 42) | `internal/SPAN-INDEX-VIEW-COPY-001` (open) |

- **Item 2** census re-pin (`ad3f02a08`: DenseParityTests.fs); BorrowBaselineLedger green (in the 119/119 runs above).
- **Item 3** `diag-item3-rewrite.py`: no change (already applied by DIAG).
- **Item 4** format (two recapture-writer files, the replay test file).

### PRECHECK and fix round (FINAL-INT-10)

PRECHECK GO on the frozen candidate `f25c87075` (tree `f7aa49e7`). Rebuilt and granted first.

- **Item 1, FullSuite** under `BUK_VERIFY=shadow-assert`: 13,476 of 13,505 passed, 29 failed, 0 skipped
  (`.buk/test-results/79d55b3042ad49e097bff44d57ad2e8b/`, 39.6 min). No corpus case failed. The 23 failing
  methods (284 tests) all pass on main in both modes (`fi8-base`, which is `6560eba58` plus the test-only render
  hook). The same 29 fail in Production on the candidate. Each red test is classified in the coordinator's
  fix-round table (rulings BP-R262, BP-R263). The code rows went to the FINAL-FIX writers. The test, record and
  census rows are this section's.
- **Item 2, full matrix snapshot** (shadow-assert, oracle builds, 3,287 cases; `.buk/snap/cand4/`): against
  `snap-r203` (`0873d6562`, the same src and lib as main) there are 42 verdict-record moves, exactly the
  attributed BP-R214 set (see "Merges 48-49 and the BP-R214 matrix snapshot"). The only change is that
  `g4b2b3/fail-change-param-aggregate` is now judged `ok`, since its header was re-pinned (P2-1). Nothing moved
  from accepted to rejected. Against `2a8d607fd` (3,276 common cases) there are 0 verdict moves and 3 text or
  position changes. The 11 new cases are all `ok`. `gi02-generic-match-move-out-of-look` is a MIR032 internal
  error, identical on main and with no census row. BP-R257f: the binder's match arm and
  `MirFlowVerification.retireOwnedLocal` are unchanged by the programme, so this is BP-R257(c): an unassigned row
  and the stub MATCH-BORROWED-MOVE-OUT-001.
- **Re-triage dry run** on the frozen tree (1,267 census case paths, 4.8 min): 0 internal outcomes. It is
  applied on the fixed tree's re-run, so that the anchor names the final commit.
- **Fix round, records and re-pins (FINAL-INT-10):**
  - `NativeWriteFailureTests` "From result cannot borrow storage from its consumed source" (ownsStorage
    false): a stale pin. RELATIONS T4.1 BA11 reads a consumed view's carried span as a transfer at the slot.
    Main rejected even the valid use with SEM356. The cell now runs 42, and its twins are pinned:
    `fail/borrow-precision/ba11-from-view-carrier-transfer-{source-write SEM202, heap-escape SEM351,
    generic-escape SEM351}` and `run/.../ba11-from-view-carrier-transfer` (native 42 and an oracle build 42).
    No clobber witness exists, because every unsafe use is rejected.
  - `CapsuleContractTrustTests` failure cell (rev-final-s3 r2 N1): the consumer's code is SEM358, not SEM351.
    BP-R245 `2bd025cbb` made the stated FR1 fail-exit check report it, and that merge landed after
    CLOSEOUT-TRUST `b9d54cf23`. The cell is re-pinned. `compiler/trusted-base.md` (FN7 and the FR1 row) and
    `members/forgery.md` F17 are corrected. **Miss (BP-R233 lesson):** TrustBoundary was not re-run after that
    BorrowExports merge.
  - `m7/i2-std-stringmap-add-span-valid` (rev-final-s4 F2): accepted 42 since FR1 (BP-R209). It is re-pinned
    to `accept 42`. Its unsafe twin `m7/i2-std-stringmap-add-span-write` (a write while the map is still read)
    is SEM202 @ 19:5, in both modes and in an oracle run.
  - The T5.1 parity-sample ceiling is raised from 160 to 200 (BP-R263a, decision PARITY-SAMPLE-CEIL1). The
    sample holds 188 cases (140 stored pairs, 16 library cells, 32 corpus cases; 376 builds) and ran in 2 m 22 s
    (Production) and 2 m 5 s (shadow-assert). It still fails for the source-free position loss (91
    divergences, all "diagnostic positions or messages"), which FINAL-FIX-4 owns.
  - `members/residuals-census.py` no longer writes or re-gaps the BKI201 row (rev-final-s3 r2 N2).
    `members/residuals.md` now records it as fixed by CLOSEOUT-TRUST BP-R183. The row is closed by the
    re-triage executor.

- **MERGE 68** FINAL-FIX-4 `8bd07d7c3` at `cc40bd8dd`. It holds two commits:
  - `03a5ca0d4`: the guarded or-pattern in `MirSummaryScheduler` becomes an inner `if`, with the same
    semantics. This fixes CompilerCli "compiler assemblies embed no checkout path".
  - `ace009db4`: `tests/Buk.Tests/BorrowMatrixArtifact.fs:279` matches `UserDiagnostics` directly again,
    undoing DIAG's `Helpers.Diagnosed` rewrite from `7bbaea4bc`. The file stays self-contained for
    `borrow-matrix.ps1`'s `#load`.

  `ace009db4` fixes the BorrowMatrixArtifactEngine "stage package" failure, the 91 parity-sample divergences, the
  genuine-fixture divergence, and the published-artifact unlocated SEM202 of `sf-collect-view-items-write`. That
  row closes at the re-triage. Of the 22 files `7bbaea4bc` touched, no other is `#load`-ed standalone. After a
  rebuild and grants, ArtifactEngine, SnapshotEngine, ParityControl, ParitySample and CompilerCli pass in both
  modes: 140/140 (Production `.buk/test-results/53c9a1bdcc53487484cc5160465d65cd/`, shadow-assert
  `229efc3d3512403eb08f631980b991d9/`). The parity sample (188 planned) now passes. The census rows of the fix round
  are in `fixround-census.py` (`12b70e846`).
- **MERGE 69** FINAL-FIX-2 `b63a2aa64` (tree `ef95dcd3`) at `41904987d` (tree `bbda05a3`). Tests only:
  - `AwaitFactTests.fs`: the R20 helper materializes borrow inputs only at SemanticGeneric, as `MirVerification.fs`
    does. The SemanticGeneric-versus-Primitive loan property is the BP-R266 coverage relation: every Primitive loan
    has a SemanticGeneric loan of the same kind and root whose projections are a prefix of its own.
  - `RuntimeOracleTests.fs`: `bp-r61-mutview-retention` is re-pinned to rejected SEM174 (BP-R61 is closed
    soundness; OWNERSHIP's `carriesWriteAuthority`).

  After a rebuild and grants, AwaitFactTests and RuntimeOracleTests pass in both modes: 552/552 (Production
  `.buk/test-results/3778324bcbe44e45a45245c4960fe30b/`, shadow-assert `0eabfaf67c8546d1b84737d1a960bd12/`). The i2
  matrix pair exits 0 in both modes. The run was anchored (`BUK_ORACLE_ANCHOR=final-int-m69-41904987d`, commit and
  tree of `41904987d`). Its BP-R61 observation records rejected SEM174 in both native modes and no failure facts:
  [evidence/m69/bp-r61-mutview-retention-observation.json](evidence/m69/bp-r61-mutview-retention-observation.json).
  It replaces the `int-b4-final` reading (accepted 42/42) as the current anchor. The final re-triage takes it again
  on the final commit and closes the row there (BP-R90).
- **Surface-1 extras and BP-R263b (FINAL-INT-11, BP-R265 F2/F3/F5).** Probes from `rev-final-s1` r1, each run on the
  candidate and on main `6560eba58` (`.buk/probe-s1/`):
  - BA11 fail twins `fail/borrow-precision/ba11-fr-{generic,concrete}-{write,scratch,return}`: the transferred
    view's loan is kept by the From result, so the source write is SEM202, the store past a scratch region SEM202 +
    SEM329 and the return past a local SEM351, each located at the consumer. Main refuses the From conformance
    itself (SEM356 "does not refine its contract"). This is a fail-closed relaxation under BA11 (T4.1): main's
    refusal moves from the conformance to each misuse. The pair `tests/borrow-matrix/g10r2/sf-ba11-from-view-carrier-write`
    (imported generic `Conv[High]`) is SEM202 at the consumer in both library modes and both verification modes
    (oracle build). The seven are unsafe twins of `precision/BA11-unnamed-neighbor/g10r-generic-from-take-t-span-write`.
  - BP-R254 twin `fail/memory-safety/bp-r254-fixed-array-span-inferred-scratch` (a fixed array of a scratch span
    stored by inference into a Change field): SEM202 + SEM329, candidate and main alike; an unsafe twin of
    `false-rejection/bp-r254-generic-member-scalar-retention-SEM356`.
  - Row `soundness/field-of-call-result-retention-escape` (programme-owned, REPAIR, accepted-unsound, owner
    FINAL-FIX-6) with the red pin `fail/memory-safety/field-of-call-result-retention-escape` (expects SEM351;
    accepted today, native 7 and oracle 7 on candidate and main: the read sees a clobbered frame and the oracle
    reports nothing).
  - The tw-b row `soundness/generic-interface-retention-open-input-escape` gains the red pins
    `generic-interface-retention-open-input-{nested-helper,forward-generic}` (a4 and a7: native 42, oracle 125
    violation, candidate and main alike; expect SEM329).
  - Row `internal-error/generic-span-retention-MIR062` (programme-owned, REPAIR, BP-R257 (b), owner FINAL-FIX-5) on
    the probe `probes/a9-span-retention-generic.buk`: MIR062 on candidate and main; the program is unsafe, so a
    located rejection is expected.
  - BP-R263b: FfiTests "generic Replace frees one old owner in-package and is SEM358 across packages". The
    cross-package cell is pinned to the located SEM358 at `SwapSlot[OwnedArray[u8]](slot, take next)` and joins the
    C2 row `false-rejection/source-free-undescribed-template-own-backing`. The in-package cell (the same `SwapSlot[T]`
    in the consumer) frees one old owner and exits 42, from source and source-free; the probe
    `.buk/probe-ffi/swapslot-inpkg.buk` runs 42 natively and in an oracle build on candidate and main.

  Census by `fixround-census.py`. Focused evidence on the tree of this commit, both modes: 12 cases, 8 pass; the 4
  reds are the intentional red pins (i01, a4, a7 and the existing tw-b escape: "expected compilation to fail, but it
  succeeded"). Ledger 93/93 in both modes.
- **MERGE 70** FINAL-FIX-3 `8db3f96da` (tree `41a31a94`) at `5713d1fbe` (tree `01dc621e`). BP-R264: a never-returning
  body whose signature mixes a Change and a Look source published the no-return ceiling through `bodyBound`, which
  refuses the mixed pair, so the stored Look parameter was SEM351 at the fail exit (the SemanticExplanation failure
  cell; MIR061 at a caller on main). `MirSummaryScheduler` now publishes the plain conservative reading for such a
  body and keeps its retention and failure facts; Std contract diff 0 over 1176 subjects. Seven pins: run
  `relations/never-returns-mixed-retention-{valid,failure-valid,method-valid}` and fail
  `relations/never-returns-mixed-{retention-kept-write,retention-callee-local,local-store,change-origin-store}`.
  After a rebuild and grants (SemanticExplanation, NativePublishedReader, ContractSchedule, BorrowRelationNative, corpus
  `relations/`, `fr1-`, `never-returns`), 476/479 pass in both modes (Production
  `.buk/test-results/7cf23ad1564e485991d4c5eafc006df6/`, shadow-assert `2a1654dcd9c74a8682b5fd9a7e82c4cd/`); the i2
  matrix pair exits 0 in both modes. The three reds are the ContractSchedule charge counts, unchanged by this merge.
  The multi-test bisect attributes all three to `5e1bc8cce` (the CLOSEOUT-B FIXED-4 merge, BP-R236 provenance rule):
  1,172 -> 1,180, 1,980 -> 1,998 and 3,453 -> 3,483 appear there and stay unchanged to `f25c87075`. They are re-pinned
  with that attribution; ContractSchedule + ledger then pass 98/98 in both modes (Production
  `.buk/test-results/feb6e847365f4ff696b16cda17151a0f/`, shadow-assert `a1247806f5ee4a65b48895d097c5193d/`). Census (`fixround-census.py`): row
  `false-rejection/never-returning-mixed-change-look-ceiling-SEM351` (programme-owned, REPAIR, closed by the
  re-triage) holds the SemanticExplanation cell and the three run pins, with the four fail pins as unsafe twins; NEW
  residual `residual/budget-ceiling-mixed-change-look-drops-contract` (BORROW-CLOSEOUT-002 C4b): the
  budget-exhaustion ceiling still drops the whole contract for a mixed Change+Look signature and holds no retention, so an
  exhausted retaining body is always rejected at its store; evidence
  [evidence/m70/budget-probe.log](evidence/m70/budget-probe.log).
- **Bisect-attributed re-pin: NativeIoCopy S03.** The multi-test first-parent bisect (`.buk/precheck/multibis.py`)
  finds the S03 failure cells first failing at `13f68d719`; its two predecessors `2cd9f4e8a` (the RESIDUALS merge with
  the FR1 failure relation atom) and `7c0933985` do not build (the new `InvalidFailureRelation` case had no message
  until `13f68d719`), and `6765b2112` passes. The change is FR1's: a failure payload is the second exit value with its
  own relation facts, so `fail Fault { Saved: bytes }` in `Write` is a failure fact the Writer slot does not state,
  SEM356 on the conformance (fail-closed) where it was SEM351. The three cells are re-pinned to SEM356 naming
  `'Write'`, from source and source-free; NativeIoCopy S03 passes 20/20 in both modes (Production
  `.buk/test-results/4b1508065ea0475f9f4bbb1603bc8969/`, shadow-assert `6f807ac4c2ba470483996224f0dc449a/`).
- **MERGE 71** FINAL-FIX-6 `98b2b9a58` (tree `854e3d6d`; it contains `0b7024015`) at `f1f8b3c8a` (tree `d0b4eef8`).
  BP-R265: `storesBorrowedResult` reads a stored projection of a call result through `MirFacts.projectionChain` (shared
  with `lentArgumentStorage`) back to its call and keeps the result's lending sources at the paths the selection
  overlaps. BP-R265a: a Take or Look pass of a scalar projection is exact (`l.AddReserved(Pk(a.AsSpan()).Y)` into a
  `List[i32]` runs 42). FINAL-FIX-6 extends the row `soundness/field-of-call-result-retention-escape` with its pins,
  twins and the source-free pair `tests/borrow-matrix/bp-r265/` (`bp-r265-census.py`), and turns the i01 pin green.
  The census conflict merged by identity with no real conflict (`census-merge.py --apply`); the BP-R77 re-pin against
  `6560eba58` reports no change. Record: [final-fix-006.md](final-fix-006.md). After a rebuild and grants, the
  ledger and the corpus `borrow-*`, `memory-safety` and `forwarded-lending` cases pass 4011/4014 in both modes
  (Production `.buk/test-results/3748ff910df444cd8ef9234b55539275/`, shadow-assert
  `b6ac24ba8fed4952aa44851df24d84d9/`). The three reds are the red tw-b pins owned by FINAL-FIX-5. The bp-r265
  matrix pair is ok 2/2 in both library modes and both verification modes (oracle builds).
- **Bisect attributions of the final pre-check reds (BP-R263, BP-R268).** The multi-test first-parent bisect
  (`.buk/precheck/multibis.py`, results `.buk/precheck/mb-red/results.json`) gives every one of the 29 FullSuite reds a
  first failing first-parent commit:
  - ContractSchedule x3 and SummaryProduction: `5e1bc8cce` (CLOSEOUT-B FIXED-4, BP-R236 provenance rule).
    ContractSchedule is re-pinned (MERGE 70 entry). SummaryProduction is not only a count: see below.
  - SharedWeak "storage destination backing survives List reserve": `c989e1308` (CLOSEOUT-B: BP-R196 open-element
    template backing, CRS1). `CollectIntoList[I, D]` now publishes `BackedBy(result, iterator, storage)`, coarser and
    sound (an open `I.Item` may carry the iterator's backing; a concrete application narrows it). Re-pinned; NEW
    precision row `precision/collect-into-list-template-iterator-backing` (C1).
  - ThreadScope(Capture)Native SplitAtMut x4 and WitnessUse x2: `818ad7bf6` (WITNESS over the FN4 solver, which removed
    `LoanIssue.Origin`). The verdicts are unchanged (located SEM202). ThreadScope no longer names "the borrow taken by
    the call to 'Spawn'"; it is re-pinned to the structured-child text, with the C9 row
    `diagnostic/thread-scope-spawn-loan-origin-unnamed`. WitnessUse names the changed field `'h.A'` (more precise);
    it is re-pinned with no row.
  - NativeIoCopy S03: `13f68d719`, whose predecessors do not build, so the FR1 RESIDUALS merge `2cd9f4e8a` (entry above).
  - Already resolved: NativePublishedReader and SemanticExplanation `8d420ceb4` (BP-R220a; FINAL-FIX-3),
    NativeWriteFailure `ab54437ab` (RELATIONS T4.1, BA11; re-pinned at `90b12ae0d`), RuntimeOracle bp-r61 `d70e3f07d`
    (OWNERSHIP BP-R61; FINAL-FIX-2), AwaitFact x4 (FINAL-FIX-2), ArtifactEngine/ParityControl `22169c0cc` and
    ParitySample `818ad7bf6` (FINAL-FIX-4), CompilerCli `5e1bc8cce` (FINAL-FIX-4), CapsuleContractTrust `2bd025cbb`
    (s3 N1), FfiTests `7ed765394` (BP-R263b), NativeCollection `2a8d607fd` (FINAL-FIX), AsyncExecution `ce42fe61f`.

  SharedWeak, ThreadScope SplitAtMut and WitnessUse pass 37/37 in both modes (Production
  `.buk/test-results/f084435c4358492ca29df2c8484bf512/`, shadow-assert `d8becbdb3dd942468ed58e00db9a0a41/`); ledger 93/93 in
  both modes after the census rows.
- **MERGE 72** FINAL-FIX `6c9da2f2e` (tree `83071a74`) at `e2668e000` (tree `f9745301`). BP-R262c: the write-token
  holder types are one catalog set (`MirFacts.writeTokenHolderTypes` over `typesHolding`); an opaque is read through its
  representation, and an opaque with no defined representation may hold a token. `BorrowRecovery.mayHoldWriteToken`
  is deleted, along with the BP-R262a/b input filter. The String.Format family runs 42; Std contract diff 0. After a
  rebuild and grants, NativeCollectionTests and the corpus `borrow-core`, `borrow-core-exits`, `borrow-closeout`,
  `borrow-precision`, `memory-safety`, `interpolation`, `floats`, `text`, `generics`, `relations` and `borrow-joins`
  pass 3541/3544 in both modes (Production `.buk/test-results/5f3b4e74e0644c8aa3536f3fe7c75bb3/`, shadow-assert
  `9e8d3f1349fb4f109888849ea0a8f079/`). The three reds are the red tw-b pins owned by FINAL-FIX-5. The i2 matrix pair
  exits 0 in both modes. Census (`fixround-census.py`):
  - `precision/fail-exit-moved-take-input-landing-order` (C4b) for the order-dependent fail-exit landing;
  - `precision/opaque-holder-mutview-take-slot-SEM351` (C2) for tw-r2;
  - `internal-error/opaque-mutview-take-store-MIR056` (unassigned, BP-R257 (c), stub OPAQUE-VIEW-TAKE-STORE-001,
    lane L2). The BP-R257f test: the refusing check `MirCleanupVerification.invalidTransferPlacement` is byte-unchanged
    in `6560eba58..HEAD`, and no programme hunk of `MirLowering.fs` touches opaque, transfer or retirement lowering.
    The minimal form `func Put(take s: Slot, take t: Box[i32]) { s.Value.B = take t; }` over `opaque Slot:
    MutView[Pair]` is MIR056 identically on main (cb3-bisect) and on the candidate. The opaque-free twin runs 42
    natively and in an oracle build. Probes are in `probes/mir056-*`.
  The BP-R77 re-pin (`integration-census-repin.py 6560eba58 --apply`) re-pins `BorrowRelationTests.fs`, which
  FINAL-FIX changed; every census method body in it is identical. Ledger 93/93 in both modes.
- **s4 F7: the type-containment exclusion on parameter roots (merge 60, `BorrowRecovery.fs` `reaches`).** Since the
  single `derivedWriteSites` scan, BP-R238c's exclusion (`tokenMayWriteLocal`, only in `reaches`' unresolved branch)
  also feeds BP-R252's guard (`parameterElementsWritten`).
  - **Argument (rev-final-s4).** `mayOwnType` is true for every view, span and MutView type and for every
    non-aggregate target. So only a token over a concrete aggregate that the parameter's type cannot contain is
    excluded, and `rawOrigin` keeps every reinterpreting, foreign, callable, interface or unresolved-call provenance
    conservative. BP-R262c (MERGE 72) leaves `reaches` and `tokenMayWriteLocal` unchanged; it only replaces the holder
    walk with `MirFacts.writeTokenHolderTypes`.
  - **Probes** (`.buk/probe-f7/`, candidate after MERGE 72, both modes):
    - Unrelated-type token writes whose storage resolves (direct `cs.AsMutableSpan().GetMutChecked(0)`, one write;
      a tuple-held list) are accepted, 42 natively and in an oracle build. This is BP-R252 resolution, not the
      exclusion: the token's storage resolves to another storage-owning input.
    - Every route that reaches the unresolved branch is SEM351 (fail-closed) for an unrelated element type too,
      because `rawOrigin` fires. The routes tried: a token through a call result (`Pick(change w)`, a function or a
      generic), a Change pass of the token's local, a second path store through the same token local, a token held in
      a view struct. No source program was found in which the exclusion admits a write, so the exclusion appears
      unreachable from source today. It can only accept less than the other branch.
  - **Pins.** Accepted: `run/borrow-core/f7-param-root-unrelated-token-write-valid` (an unrelated Counter token, one
    write; 42 natively and in an oracle build; main SEM351). Rejected, with the same token shape over the same element
    type: the existing `fail/memory-safety/carried-loan-look-list-element-stored-set-before-getchecked` (SEM351).
- **MERGE 73** FINAL-FIX-8 `7cff3ff3c` (tree `0c12f519`; branch `slice/borrow-final-fix-006`, which contains
  `378fe3969`) at `333abae4a` (tree `43fa1808`). It holds the rev-fix-36 r1 F4 pins (11 fail SEM351 and the e27 run
  pins) and F5: `BorrowForwarding.scalarProjectionOf` requires only the leaf after a Take or Look pass to fail
  `canCarryBorrow`, and nested field and case-payload reads only have to reach the call. The census row
  `soundness/field-of-call-result-retention-escape` gains 16 cases, and the FactProducerGateAllowlist key becomes
  "scalarProjectionOf/reaches". The census conflict merged by identity with no real conflict; the BP-R77 re-pin
  reports no change. After a rebuild and grants, the ledger and the corpus `borrow-*`, `memory-safety` and
  `forwarded-lending` cases (with the F7 pin above) pass 4039/4042 in both modes (Production
  `.buk/test-results/7f901d86bf624427911a3392bf344810/`, shadow-assert `8aa0930d6bd442fabefdad89e968fb7e/`). The
  three reds are FINAL-FIX-5's red tw-b pins. The bp-r265 matrix pair is ok 2/2 in both library modes and both
  verification modes.
- **MERGE 74** FINAL-FIX-7 `3d3af8186` (tree `4217a0e3`) at `15b819145` (tree `e47c3874`). BP-R264a:
  `MirSummaryScheduler.resultBound` is `bodyBound` when the body has a return exit, and otherwise the plain conservative
  reading; both `noReturnCeiling` and `applicationRelations`' result completion read it. This fixes the generic and
  the Change-only never-returning cases, including the n24c MIR061. It adds 8 run and 8 fail pins in `relations/` and
  the source-free pairs `tests/borrow-matrix/bp-r264` (census by `bp-r264a-census.py`). Record:
  [final-fix-007.md](final-fix-007.md). The census conflict merged by identity with no real conflict; the BP-R77
  re-pin reports no change. After a rebuild and grants, the focused set passes 629/630 in both modes (Production
  `.buk/test-results/9b629de5b6c546e383a94a23835a8014/`, shadow-assert `fad4cdd73ce34ad7a40a88faca381e52/`). The set:
  SemanticExplanation, NativePublishedReader, ContractSchedule, BorrowRelationNative, SummaryProduction, the ledger,
  the parity sample, and the corpus `relations/`, `fr1-` and `never-returns` cases. The one red is SummaryProduction,
  kept red under BP-R268b (FINAL-FIX-9). The parity sample passes; FINAL-FIX-7 counts the store at 147 pairs, 195
  with the draws, against the 200 ceiling. The bp-r264 pairs are ok 4/4 in both library modes and both verification
  modes.
- **FINAL-FIX member review (rev-fix-1 r1, CLEAR) minor items.**
  - F1: the holder shapes are pinned in `borrow-core`. Each pin `bp-r262c-{generic-opaque-struct,nested-opaque,opaque-in-struct}-scratch`
    is SEM329, and each `-storage-valid` twin runs 42 natively and in an oracle build.
    **Limitation:** two cells have no passing pin. The undefined-representation arm (an opaque whose representation
    has no definition may hold a token) has none: deleting it leaves nothing red. The borrow-level callable cell has
    none either, because `bp-r262a-callable-input-writes-token` and tw-d, tw-d2 and tw-d3 are binder rejections
    (`SEM329 [binding]`), not joins.
  - F2: the comment in `MirFacts.writeTokenHolderTypes` now names the builtin scalar and unit representations that
    also fall into the fail-closed arm (comment only).
  - F3: f2, f5, f6 and f7 (field stores through opaques over a MutView, plain, generic and inline) join the row
    `internal-error/opaque-mutview-take-store-MIR056` as probes `probes/mir056-revfix1-*`. They are MIR056 on main and
    on the candidate, scratch and storage twins alike.
  - F4 (design note): raw-pointer opaques are no longer write-token holders. This follows `heldPayloads`' design: raw
    memory is outside the checker, and its provenance is the obligation of the unsafe code. `borrowView` already
    classes a raw pointer as `BorrowLeaf false`. No Std opaque relies on the old blanket rule.
  Evidence after a rebuild: the `bp-r262*` corpus pins pass 17/17 in both modes (Production
  `.buk/test-results/a67500f40b394e5ba3aa0659183724c4/`, shadow-assert `52003eb4c7ff4cef8daf6f1e472989a6/`). The ledger
  and the FactProducerGate tests pass in both modes (`.buk/test-results/e67b0e2cf13742b9a65d1c6668d6beb9/`,
  `6821bf19852744afa4e5a50025fa6429/`). The bp-r264 pairs stay ok.
- **MERGE 75** FINAL-FIX-9 `390c07587` (tree `0da2fa6c`; code `2cdeef1a7`, branch `slice/borrow-final-fix-009`) at
  `50a8aea7d`. BP-R268b: `MirSummaryScheduler.applicationRelations`' completed reading reuses `substitutedResult`
  instead of substituting the result type a second time, so each application visit charges the constant budget three
  normalization requests again. **Attribution correction:** the red SummaryProduction case ("constant-sensitive
  applications…") was caused by the duplicate substitution that 5e1bc8cce's BP-R236b `holdsBorrow` filter added (a
  budget charge that moved the fixture's exhaustion cutoff from 218/219 to 163/164), not by a contract change; the
  earlier reading "every Keep[T] application is RelationDescriptor []" was applications past the cutoff keeping their
  seed, as designed. SummaryProduction passes with its original 218/216 cutoffs and a real view-carrier fixture. No
  accepted wrong code: the real-program twins (Keep[T, const N] over [T; N] and Keep2 over [T; N + 1] at a Span-carrying
  view struct, same-package and two-package) are escapes SEM351, write-while-live SEM202 and valid 42 native and
  oracle, identically on FINAL-INT, main 6560eba58 and FINAL-FIX-5, both modes. Pins: corpus `borrow-core/bp-r268b-*`
  (1 run, 3 fail) and the source-free pairs `tests/borrow-matrix/bp-r268b` (4). The merge had no
  conflict; the BP-R77 re-pin reports no change. After a rebuild (fresh cache) and grants, the focused set passes
  1602/1602 in both modes (Production `.buk/test-results/259f9e86fc494c46a83a925b274bf804/`, shadow-assert
  `d58a995efb5344699ba8c9e05b5fb570/`): SummaryProduction, ContractSchedule, WitnessUse, ThreadScope, SharedWeak,
  NativeIoCopy, AwaitFact, BorrowRelationNative, `Category=BorrowCore`, the ledger (93), and the corpus `generics/`,
  `relations/` and `bp-r268b` cases. The bp-r268b pairs are ok 4/4 in both library modes and both verification modes
  (oracle builds).
- **MERGE 76** FINAL-FIX-5 `0a26e5c67` (tree `bc77df60`; branch `slice/borrow-final-fix-005`, which contains
  `b34b6dc23` and FINAL-FIX-9) at `aa1ba81d5` (tree `a9be8855`), the last code merge. BP-R236h/i/j: part 1's gate is on
  when any parameter's type holds an open type; the BP-R236i instance filter keeps a dependency on a path that cannot
  hold a borrow as backing instead of dropping it; `MirFacts.holdsOpenTemplateType` uses one global explored set (a
  hang fix). The member's evidence: corpus 5844/5844 and focused 523/523 in both modes, Std contract diff 0 moves.
  `census.json` conflicted; FINAL-INT's side was taken and `bp-r236h-census.py --apply` rerun (rows
  `soundness/generic-interface-retention-open-input-escape`, `internal-error/generic-opaque-views-retention-MIR062`,
  the three BP-R236j residual and false-rejection rows); the BP-R77 re-pin reports no change. Taking FINAL-INT's side
  keeps `false-rejection/never-returning-mixed-change-look-ceiling-SEM351`'s open gap as
  `fixed-by-FINAL-FIX-3-pending-re-triage` (the branch carried FINAL-FIX-7's label); the re-triage settles it. After a
  rebuild (fresh cache) and grants, the focused set passes 3043/3043 in both modes (Production
  `.buk/test-results/62a83c1bf4254817a0cb4e8daf96a3cd/`, shadow-assert `0cdfc9090da44cdca65d4c13320c89c4/`): the ledger
  (93), the parity sample, and the corpus `borrow-closeout/`, `relations/`, `memory-safety/` (all 9
  `generic-interface-retention-*` cases, so the 3 tw-b pins are green), `generics/`, `interpolation/` and
  `recursive-storage/` cases. `run/interpolation/all-scalar-displays` compiles and runs in 7.0 s and 9.9 s. The parity
  sample's store holds 151 pairs; with the 48 seeded draws that is 199 of the ceiling of 200 (FINAL-FIX-9 added the 4 bp-r268b pairs; the ceiling is unchanged).

### Post-merge pre-check (FINAL-INT-12, final code tree `eb2f40fee`)

- **Item 1, FullSuite under shadow-assert:** 13587/13597 (`.buk/test-results/2fea324a248e4fd4b611ae5a3f3c180b/`). The same
  10 are red in Production (`.buk/fi12/red-prod.log`); none is a verdict, wrong-code or internal-error failure.
  - AsyncExecutionTests "fails closed for function-address ingress" expected MIR051 and gets the located SEM421
    (CLOSEOUT-A BP-R180, bisect `ce42fe61f`; one of the f25c87075 reds, its re-pin was owed). Re-pinned to SEM421.
  - 9 parity goldens (SealedShape, DeferPlanParity x3, SpecializationResidual, MirRenumbering Defer2, Specialized1 and
    Dense1, DenseParity) moved after `f25c87075`; see item 3.
- **Item 2, full matrix snapshot** (`.buk/snap/cand5`, 3299 cases, shadow-assert and oracle builds): 0 verdict and 0
  text moves against `cand4` (`f25c87075`) on the 3287 common cases. `m7/i2-std-stringmap-add-span-valid` changed only
  its expectation (reject SEM351 to accept 42, `90b12ae0d`; accepted 42 on both). The 12 new cases are all ok: bp-r264
  x4 (MERGE 74), bp-r265 x2 (MERGE 73), bp-r268b x4 (MERGE 75), the g10r2 BA11 twin and the i2 write twin. Against
  snap-r203 the 42 verdict moves are the attributed BP-R214 set, the same ids as cand4.
- **Item 3, BP-R150:** the render dump of the final tree (`.buk/pr5`) against the first re-capture's dump (`.buk/pr`)
  moved exactly 5 renders; bisected in scratch `F:/Buk-worktrees/fi12-bisect`.
  - Four t4-5 rows (t3-2 `runtime-spawn-direct-view-parent-write`, `g1b-runtime-v-helper-span-param-look`,
    `runtime-scope-child-look-outer-span`; t1-6 `runtime-spawn-direct-view-parent-write`): the Std.Runtime
    `Scope.Spawn[T,W](change self, take work)` instance relation `result.Capacity.capture0` moved from ExclusiveBorrow
    to SharedBorrow. MERGE 74 (FINAL-FIX-7, BP-R264a; green at `c3a8dbc60`, moved at `123513466`). Ruling **BP-R269**
    (rev-fix-36): Scope.Spawn is a @trusted stub whose body only traps, so `resultBound` gives it the plain
    conservative signature reading, the bodyless boundary reading (EL1). It is sound: writes stay rejected and the work
    cannot run after Spawn returns. The `resultBound`/`hasReturnExit` comments now say so (comment only).
  - DenseParity `g10b2b-readline-scratch-outer-reader-escapes`: work 23475 to 23639, admission and diagnostics
    identical. MERGE 76 (FINAL-FIX-5; green at `84e4999c7`).
  - `classify-parity.py` gains the tags `spawn-capacity-shared` and `dense-work-fix5` and a `--prev` check (a row moved
    since the first re-capture needs one of them). It exits 0 with 0 unattributed tags
    ([classification-postmerge.json](bp-r150/classification-postmerge.json), `8e8bdb37e`). `apply-recapture.py
    --round2 --apply` rewrote exactly those 14 rows in 5 fixtures (t1-6 1, t3-2 3, t3-7 1, t3-fp1 4, t4-5 5; log
    [apply-recapture-round2.log](bp-r150/apply-recapture-round2.log)); every other moved row already held its captured value. After a rebuild and grants, the parity classes, PerfParity,
    AsyncExecution, the ledger and the `generic-interface-retention` corpus pass 619/619 in both modes (Production
    `.buk/test-results/f28df10b2cbc4bbdbe2c994b924573a1/`, shadow-assert `7673a28da57e440d9c20ae8d48dcf019/`);
    `format -Check` passes.
- **Item 4, memory-safety corpus** (shadow-assert): 2273/2273 (`.buk/test-results/68cd679a8c3f412f8d66e4df1e82b5fe/`).
- **Item 5, T5.5 soak** (seed 1, tree `a7a7d4f0`, code as `eb2f40fee`; `.buk/soak/<target>/fuzz-record.json`):
  `relation` 100000/100000 clean; `bki-relation` 20000/20000 clean, its native-only genuine twin admitted 41 weakened
  re-signed contracts of 400 resealed variants (the FN7 figure, equal to soak-bki-4.json's 41), the exchange twin none;
  `borrow-program` 500/500, 1257 records, matrix ok in jobs4 and jobs1, no findings.
- **Item 6, BP-R156 parity** (shadow-assert): PASS, 5058/5058 subset cases (stored-pair 151, library-cell 385, corpus
  4522), 10116 builds, 16 not compared (library rejected), 0 divergences, 0 source-free acceptances of a source
  rejection (`.buk/parity/full/parity.md`).
- **Review follow-ups** (rev-final-fix-5 r1 and rev-fix-36), census by `postmerge-census.py`:
  - pins for the receiver-only, associated-item and opaque-over-Shared routes: each `-escape` is SEM351 at Make's
    return and each `-storage-valid` twin runs 42 natively and in an oracle build. They join
    `soundness/generic-interface-retention-open-input-escape`;
  - `false-rejection/free-function-generic-cleanup-lend-SEM095` (C6): a free function taking `Cell[T]` with a generic
    `@cleanup ... requires T: Lend` is SEM095, while its receiver form compiles. It is pre-existing (main and candidate
    alike);
  - `residual/trusted-stub-trap-body-plain-reading` (C2, BP-R269) and the Std-rewrite note
    `residual/std-runtime-scope-spawn-contract-revisit` (pre-existing; probes `fi12-spawn-s1..s4` accepted and sound).
- **Item 7, final re-triage (BP-R168, BP-R257(d)) on the final commit `6b12fb819`.** Inputs by script before the
  run (the census rebuilt from `3ef4d764c`): `postmerge-census.py` (also the gi02 row
  `internal-error/gi02-match-move-out-of-look-MIR032`, unassigned, lane L2, stub MATCH-BORROWED-MOVE-OUT-001);
  `retriage-gaps.py` gives required variants the existing pins that execute them (a `variant:` gap closes only so;
  an absent historical pin keeps its `missing-pin:` gap) and closes gaps whose evidence is a cited review (fr04:
  rev-residuals r6/r7; BP-R28 MIR032: rev-residuals r3/r4; never-returning MIR062: rev-fix-36 r2) or a merged repair
  (FINAL-FIX-5, CLOSEOUT-TRUST BP-R183, FINAL-FIX-6/8); `frozen2-census.py` (rev-final-s3 r3 N7/N8, rev-final-s4 r2
  F5). One snapshot of every non-test-method census case path (1376, shadow-assert, oracle builds; 739 rejected, 622
  accepted, 13 internal, 2 tool-error), then [retriage-analyze.py](retriage-analyze.py) and the executor
  [retriage-census.py](retriage-census.py) `--apply`: anchor `final-int-retriage-6b12fb819`, evidence
  `evidence/retriage-6b12fb819/` (snapshot and report; the earlier `7b55b3377` run, which closed ledger-guarded gaps,
  is kept as `evidence/superseded-retriage-7b55b3377/`). A row whose defect reproduces gets
  `retriage-6b12fb819-still-reproduces`; an executed row that cannot be judged fixed (no verdict header, a different
  located diagnostic, a soundness row whose references are only valid controls) gets `…-executed-not-judged-fixed`.
  - 116 rows adjudicated, among them both former accepted-unsound rows (generic-interface-retention-open-input-escape,
    field-of-call-result-retention-escape), fr04, the three BKI201 rows, the FINAL-FIX-5 MIR062 rows and
    move-replace-slot MIR032. A fixed row whose unsafe twins are not yet reviewed (never-returning-result-contract
    MIR062 among them) keeps the gap `unsafe-twin` (ledger: an adjudicated row's twins are reviewed).
    `false-rejection/never-returning-mixed-change-look-ceiling-SEM351` (fixed by FINAL-FIX-3 and FINAL-FIX-7) stays
    open only for its test-method reference and its false-rejection structure (safety argument, unsafe twins).
    `diagnostic/bp-r245-collect-view-items-write-published-unlocated` stays open (located-diagnostic).
  - Every internal outcome is one of the 11 MIR056 probes or the 2 gi02 cases; the 2 tool errors are the ICE-1/ICE-2
    probes, whose headers carry unknown directives (`pin`, `metadata`), as at `f25c87075`. The BLOCKER-candidate list
    equals the `f25c87075` dry run's. No soundness row reproduces.
  - **BP-R257(d) listing** (95 internal-error rows): programme-owned 22 closed, 0 still reproduce, 27 open with no
    internal error (3 test-method only; 12 fixed with unreviewed unsafe twins; 12 for evidence gaps, each with a T5.6 line: r6's absent historical pin,
    FALLIBLE-TAKE-RECLAIM, GENERIC-PANIC-EDGE, RAW-RECONSTRUCTION, RELATION-ANY-SOURCE-002, SPAN-INDEX-VIEW-COPY,
    TEMPLATE-SUSPENSION-FACTS, VERIFIER-CONFORMANCE-EMPTY-SLOT, closure-await HIR079 and the three
    missing-executable-pin MIR061/MIR027/MIR079 rows); residual 1 open with no internal error; unassigned 34 closed,
    2 still reproduce (BP-R257 (c): opaque-mutview-take-store MIR056, gi02 MIR032), 9 open with no internal error or
    not executed (ICE-1/ICE-2 among them).
  - Gate rows 1-3 and 7, the C4b and derived-write register cells and the FN7 figure are filled in
    [BORROW-QUALIFY-001](../borrow-qualify-001/README.md); BORROW-CLOSEOUT-002 "Census list at landing" lists the 45
    carried residual rows (46 with the non-census rr23/PP-04 plan-disposition row, surface 3 r4 P3-2).

### MERGE 77 and FROZEN-3 (FINAL-INT-13)

- **MERGE 77** FINAL-FIX-10 `69ffbbbab` (tree `dba11180`; branch `slice/borrow-final-fix-010`, cut at `6b12fb819`; fix
  `26b60bcd1`, BP-R271: a closure passed to a structured callback stored a borrow of the enclosing frame into a Change
  capture) at `b2c71795a`. `census.json` conflict: our side taken, `bp-r271-census.py 6b12fb819` reapplied (the
  branch's one row and 19 cases equal ours byte for byte); `integration-census-repin.py 6560eba58`: no change.
- **Census** (`bb28e6935`, by script): `soundness/closure-retention-frame-escape` adjudicated by `retriage-census.py`
  on a partial snapshot of its 19 cases at `b2c71795a` (anchor `final-int-retriage-b2c71795a`, evidence
  `evidence/retriage-b2c71795a/`, LF): the 8 `-escape` pins rejected SEM351, the 11 `-valid` twins accepted, exit 42
  in oracle builds (poison-quarantine-v1), shadow-assert. The executor gained `--scope`/`--command` so a partial
  snapshot names its own path set; rows without an executed reference are skipped unchanged (its closure note keeps
  the fixed "FINAL-INT-12" executor label).
- **Surface 3 r4 P3 items** (FROZEN-2 cleared): P3-1 `diagnostic/bp-r245-collect-view-items-write-published-unlocated`
  pins the matrix pair `tests/borrow-matrix/bp-r245/sf-collect-view-items-write` (census kind source-path, as the
  ledger re-projects it) and closes on anchor `final-int-p3-1-b2c71795a` (`p3-1-census.py`; evidence
  `evidence/p3-1-b2c71795a/`): in published-artifact mode (source unavailable) it is rejected SEM202 at
  `consumer/main.buk` 12:5, every related span positioned. P3-2: the CLOSEOUT-002 census list carries the rr23/PP-04
  plan-disposition row (46 residuals). P3-3: T5.6 gates 5 and 6 Result cells filled (BP-R156 parity, T5.5 soak).
- **Focused run** at `bb28e6935` (fresh cache, rebuild, grants; filter `Category=BorrowBaselineLedger` and the corpus
  `/borrow-*`, `/forwarded-lending/`, `/memory-safety*`, closure, callback, capture and bp-r271 cases): Production
  4242/4242 (`.buk/test-results/d3f5202843f84b98956626317bbd6200/`), shadow-assert 4242/4242
  (`.buk/test-results/d6860fa3988f43f9b8419744cd19e5c8/`).
- **Clean-worktree acceptance** at FROZEN-3 `55aede480` (clean detached worktree fi12-clean, fresh cache, build,
  grants): BorrowBaselineLedger + BorrowBaselineReplay 119/119 Production, 119/119 shadow-assert.
- **FROZEN-4** (surface 2 r3): residual row `diagnostic/sem351-heap-local-names-allocator-as-source` (NEW, C9) by
  `s2r3-census.py`: the BorrowedResultEscape SEM351 text names the allocator for a heap-owned local's store
  ("'t' in 'Fill' escapes into 'l', which outlives 'storage'"; main: "outlives what it borrows from"). Cases:
  `fail/borrow-core/bp-r271-closure-heap-span-escape`, the direct-store probe `probes/sem351-heap-local-direct-store.buk`
  (same text, snapshot at `55aede480`, shadow-assert) and `fail/memory-safety/carried-loan-look-list-element-stored-callee-local`
  (same rendering for `m`). CLOSEOUT-002 C9 and its census list (47 residual rows) and the T5.6 diagnostic register
  name it. Clean-worktree acceptance at the FROZEN-4 commit: reported with the FROZEN-4 event.

### Pre-freeze records (FINAL-INT-7)

- **Decision-log rows** (`841f72132`): TEMPLATE-DEFER1, TEMPLATE-DROP1, TEMPLATE-PATTERN1, DERIVED-WRITE1, RR29-TEMPLATE1,
  STORE-ESCAPE1, PARAM-ELEMENT-WRITE1, LENT-PLACE1, PLAIN-RETENTION1, NESTED-ARG-RETENTION1 and ICE-SCOPE1 (rulings
  BP-R236a-g, BP-R238-R238e, BP-R243, BP-R245, BP-R248, BP-R250-R257); SPARE-REPLACE1 marked superseded. `borrowing.md`
  states the generic-result provenance rule (TEMPLATE-RESULT1 and its three refinements), STORE-ESCAPE1 and
  PLAIN-RETENTION1. The card's earlier owed rows were written at `7f9415bae`.
- **`.bki` format step.** `ProjectionCohort.current` moves `projection-20` to `projection-21` (the Reclaimed codec `k:`);
  `PriorBackedBy` and the CRS1 retention source are the relation-format step already taken (`relation-2` to
  `relation-3`); `compiler/projection-interface.md` records both. Focused projection and import classes
  (Projection, ImportFacts, LibraryArtifact, TrustBoundary, MustDropUse, SourceFree, Bki, PackageCache,
  CompilationHost), both modes: 527/561 (Production `.buk/test-results/08c15af55e6045e08b3c6a839f9f6db3/`,
  shadow-assert `bf8c1c7481b64c8380fd582c86d75308/`), identical sets: the 33 ImportFacts T2.1 goldens and the PerfParity
  golden `InterfaceRequestTests` "T1.7 every Std .bki payload and object equals the golden" (the cohort is part of every
  Std `.bki`), all re-captured at BP-R150.
- **BORROW-CLOSEOUT-002** committed as `roadmap/slices/BORROW-CLOSEOUT-002.md` from the coordinator's draft (BP-R242): a
  header table, the member stubs linked, C2's test-adequacy note (rev-closeout-b r4: `lendh-mutate`, `dl1`/`dl2`, and
  the CMP001/HIR023 internal errors if BP-R257 leaves them as rows), C4b's q6/q8 pins (rev-residuals r7), and the
  "Census list at landing" section left for the PRECHECK re-triage. Decision row CLOSEOUT-NEXT1; the roadmap's Delivery
  order gains it as "next (2b)", and lane C and the slices README name it before its member stubs. The T5.6 register
  links it and gains the C4b and derived-write capacity rows and two diagnostic entries. `borrowing.md`'s edit
  re-pinned in the census by `integration-census-repin.py` (ledger 93/93).
