# BORROW-CORE-001 member FUZZ: completion matrix (T2.14)

Member of [BORROW-CORE-001](../../../slices/BORROW-CORE-001.md), task
[T2.14](../../../slices/BORROW-CORE-001.md#t214-borrow-fuzz-targets-fuzz-001-borrow-realization)
(the borrow targets of [FUZZ-001](../../../slices/FUZZ-001.md); FUZZ-001's general
parser/bki/mir targets stay lane H). Design: [fuzz-design.md](fuzz-design.md).
Phase A base: `ef13ad251`. Rulings: BP-R14 (control mechanism (a), reference fragment, `notCovered` oracle, BKI201 control, exclusive-write mutant), BP-R59, BP-R60, BP-R64, BP-R72, BP-R94. Every row is `open` until executed evidence exists.

| ID | Item | DONE WHEN | Test and acceptance | State |
| --- | --- | --- | --- | --- |
| F1 | `pwsh ./tools/buk.ps1 fuzz` command | `fuzz -Target relation\|borrow-program\|bki-relation [-Seed] [-Cases] [-Seconds] [-Control <name>] [-Output]` exists, refuses an unknown target or control, reuses the verified build, writes a run record (command, tree identity, budgets, cases completed, findings, control outcome) and is listed in `help` | `harness-test` covers argument refusal and the run-record shape; one recorded run per target | implemented (`8c13a4227`..; harness-test PASS with Test-FuzzCommand) |
| F2 | `tests/fuzz/` layout and the fuzz test class | `tests/fuzz/README.md`, `seeds/`, `regressions/`, `controls/`; `FuzzTests.fs` (Category=Fuzz) in the fsproj order with a narrowing `development/test-affinity.json` rule; the ordinary suite runs a small fixed-seed budget per target plus every stored regression | `truth`/`check` accept the affinity rule; `test -Filter "Category=Fuzz"` TRX counted | implemented (Category=Fuzz; affinity rule) |
| F3 | Relation-input mutation target | Generator and mutator over the post-T2.5 `RelationInput` ("Kept" fields only), seeded from DenseParity's `relationInput` and the promoted raw probes; oracles: no exception (after T2.1), every error located, two solves byte-identical, accept/reject equal to the reference on the reference fragment | Fixed-seed facts in `FuzzTests`; soak record | done after SOLVER M1 (`ff090932b`, merged `7c5e23d96`): `FuzzRelation.empty`/`issue` on the post-T2.5 record; C05 shapes (reserved-not-active and dead-alias carrier writes) drawn in 8% of cases; case seeds are process-independent (SplitMix64, `45bd890c5`: `HashCode.Combine` had made replays meet other cases); suite budget green |
| F4 | Independent naive reference checker | Test-only exhaustive path enumeration of liveness (issue to use over kill-free paths), loan/loan and loan/access conflicts and the write-through authority rule (post-T2.2 contract, authority live at the write); shares no code with `Relations.solve` (only the input types) | Hand-written reference self-tests (each conflict rule, kill, join, C04 duplicate, C05 dead alias and reserved-not-active); agreement on every DenseParity seed and every BorrowRelationTests fixture inside the fragment | done; pins pass, agrees on every DenseParity seed in its fragment. Post-M1 fix: the backward liveness walk passes through a kill that is also a use (COINCIDENT-USE-LIVENESS-001, stated in `compiler/borrow-solver.md`); found at cases 1104/1723/2393 of the suite budget, pinned in `reference ends a loan at its last use and at its kill` |
| F5 | Structure-aware Buk program target | Generator over the borrow-matrix dimensions (C K W X U B) plus the manifest's `notCovered` families; oracles: never an internal error or unlocated failure, deterministic verdict and diagnostics, the matrix model's verdict where it is defined, a rejected case has a located user diagnostic, an accepted case runs natively under the T1.4 oracle with the expected exit and no `BUK_RUNTIME_ORACLE_VIOLATION_V1` marker | Fixed-seed facts; soak record; coverage table of dimension values and `notCovered` families hit | implemented (fuzz:/families: selections, unmodeled verdict); smoke fuzz:60 clean, families:200 all ok |
| F6 | `.bki`/descriptor mutation target | A genuine library `.bki` and its relation descriptors mutated (row, byte and structural mutations); a forgery is rejected or admitted with semantic facts identical to the genuine descriptor; the genuine twin still admits, its consumer runs (oracle-clean), and a consumer violating the genuine contract is still rejected | Fixed-seed facts; soak record | implemented; finding BP-R64 (decodeRows BKI104) fixed with regressions |
| F7a | Control `relation/exclusive-write` | Removing the exclusive-write conflict check (the `ExclusiveLoan` disjunct of the `WriteAccess` arm in `Relations.solve`) is detected by the raw target against the reference within the gate-table detection budget | Control run record (image hashes, case of first detection) | detected at case 456 of 10,000, seed 1 (`verdict`; within the 10,000-input / 5-min gate budget; 3.6 min wall including the image and the replay); production replay of cases 0-456 clean, identical coverage ([fuzz-runs/ctl-rel-ew-3.json](fuzz-runs/ctl-rel-ew-3.json), head `5506ef6b4`). The patch was refreshed against M1: the old one refused to apply, as designed |
| F7b | Control `relation/authority-liveness` | After SOLVER's T2.2 commit is merged: removing the authority-liveness conjunct is detected by the raw target within budget | Control run record | detected at case 744 of 10,000, seed 1 (`verdict`, a dead/not-holding authority's carrier write; 3.3 min wall); production replay clean, identical coverage ([fuzz-runs/ctl-rel-al-3.json](fuzz-runs/ctl-rel-al-3.json), head `5506ef6b4`). Patch `relation-authority-liveness.patch` keeps `(authorityHolds authority \|\| true)` so the image compiles under FS1182 |
| F7c | Control `borrow-program/exclusive-write` | The same removed check is detected through a production-reachable generated program (model verdict and native oracle run) within budget | Control run record | detected at the gate budget: `fuzz -Control borrow-program-exclusive-write -Cases 200 -Seconds 2160 -Seed 1` (selection `fuzz:200`, 502 generated cases with twins), first finding case 150 (m-fnexcl-generic-callable-match-after-library accepted, wrong-code exit 7), 28 wrong-code findings at both widths; production replay of the whole selection clean (ok 502 at 4 and 1 workers); 31.0 min wall including the replay, within 200 programs / 36 min ([fuzz-runs/ctl-bp-3.json](fuzz-runs/ctl-bp-3.json), head `5506ef6b4`). Earlier fuzz:120 run (case 88) superseded |
| F7d | Control `borrow-program/c05` | Present only if T1.8 proves a production-reachable C05 witness; otherwise recorded as inapplicable with the T1.8 evidence | Control run record or inapplicability record | inapplicable pending T1.8's C05 production-reachability verdict (census rows `claim/C05/pipeline-kill-at-write`, `claim/C05/pipeline-divergent-kill`); Sprint 2 INT re-evaluates, and a producible verdict makes it a required control (BP-R72) |
| F7e | Control `bki-relation/<named check>` | Removing the named structural/admission check (proposed: the `RelationDescriptor.create` impossible-summary admission behind BKI201 in `decodeRelation`) is detected with an otherwise valid violating descriptor, plus the genuine twin and the violating consumer | Control run record | detected at case 0 of 2,000, seed 1 (admitted-invalid; 3.5 min wall), production replay clean ([fuzz-runs/ctl-bki-3.json](fuzz-runs/ctl-bki-3.json), head `5506ef6b4`) |
| F7f | H08 control migration (BP-R14 1) | After the GO merge of the Sprint 1 tip: Sprint 1's H08 control moves from the `BUK_ORACLE_CALL_ACCESS_CONTROL` `#if` in `BorrowAccesses.fs` to a tracked patch under the fuzz control mechanism (private `git archive` export, private output, image cached by patch hash and source tree); the define is deleted | The control still exits 42 without the oracle and is caught with it; zero control defines remain in production files | done: define deleted; control passes (42 without, caught with oracle); production sibling runs |
| F7g | BKI117 inapplicability (BP-R14 4) | BKI117's canonical-bytes check is recorded as inapplicable to a fail-closed oracle, with its evidence, never as a passed detection | Inapplicability record | recorded: `FuzzTests` 'bki-relation BKI117 spellings normalize to the canonical descriptor' (each refused spelling normalizes to the canonical descriptor, so removal admits identical facts) |
| F8 | Control matrix and budgets frozen | The target-specific control matrix and the detection, case and time budgets are recorded in the gate table (Sprint 1 numbers consumed; any change only by a decision-log row, FN1); cross-target mutants recorded applicable or inapplicable with evidence | Gate-table rows reviewed | done (rows below, for Sprint 2 INT under BP-R72; FUZZ does not edit the table). Budgets consumed unchanged from `roadmap/assessments/borrow-baseline-001/gate-table.md` (no decision-log change, FN1): relation 100,000 unique inputs / 30 min, controls detected within 10,000 inputs / 5 min; borrow-program 500 programs / 90 min (BP-R78: 10,800 ms per program), control within 200 programs / 36 min; bki-relation 20,000 mutated descriptors plus 100 source-deleted consumer runs / 30 min, control within 2,000 descriptors / 5 min. Cross-target mutants: exclusive-write applies to relation and borrow-program (F7a, F7c); authority-liveness to relation (F7b); C05 inapplicable pending T1.8 (F7d); BKI201 admission to bki-relation (F7e); BKI117 inapplicable (F7g) |
| F9 | Landing soak | One recorded manual soak per target at this sprint's landing (command, tree, gate-table budgets) completes with 0 unresolved crashes | Soak records under `roadmap/assessments/borrow-core-001/` | done, 0 findings, records in [fuzz-runs/](fuzz-runs/): relation `-Cases 100000 -Seconds 1800 -Seed 1` clean, 100,000/100,000 in 14.4 s (soak-relation-2, head `5506ef6b4`); bki-relation `-Cases 20000 -Seconds 1800 -Seed 1` clean, 20,000/20,000 mutated descriptors, 4.6 min wall ([fuzz-runs/soak-bki-4.json](fuzz-runs/soak-bki-4.json), head `950356f16`, tree `e19844094c64`, run 2026-10-16T23:51Z-23:55Z through `machine.ps1 -Class heavy`). Its genuine twin (`run.genuineTwin`): the genuine source-free consumer ran 42 natively and in the oracle build, its violation refused SEM202; 200 damaged `.bki` copies, **0 admitted** (154 BKI301, 16 BKI131, 9 BKI302, 7 BKI104, 6 BKI132, 3 BKI133, 3 BKI201, 1 BKI129, 1 BKI130: the section seal), none admitting the violation; 400 re-sealed descriptor variants (58 add-row, 58 drop-row, 55 drawn, 51 drop-source, 49 section-flip, 47 kind-swap, 45 move-place, 37 add-source; 13 equal to the genuine bytes): **131 admitted**, each structurally valid, each consumer run natively (131 runs, exit 42) and in an oracle build (131 runs, exit 42, no violation marker); 256 refused with a code (114 BKI223, 91 BKI201, 27 MIR061, 22 SEM354, 1 SEM350, 1 SEM202); the violating consumer refused in 346 (184 SEM202, 91 BKI201, 44 BKI223, 14 SEM354, 12 MIR061, 1 SEM350) and admitted in 41, every one under a variant that removed Pick's exclusive result fact over parameter 1 (a weaker signed contract, FN7); 0 problems. **Gate row: 131 source-deleted consumer runs of the required 100, met.** The first run at `15e2720e8` (soak-bki-3, n/100 variants) admitted 65 of 200 and is kept as [fuzz-runs/soak-bki-3.json](fuzz-runs/soak-bki-3.json); the variant budget became n/50. **Correction (member review r1, P2-1):** the earlier record (soak-bki-2, `5506ef6b4`) said the 100 runs were met by damaged copies "proven identical by CodegenIdentity"; no damaged copy was admitted, so at that candidate the row stood at 1 of 100. borrow-program `-Cases 500 -Seconds 5400 -Seed 1` clean, selection `fuzz:500` = 1,257 cases (757 twins) ok at 4 workers (10.1 min) and 1 worker (24 min), 34.6 min wall (soak-bp-1, head `1fe561df4`, code-identical to `5506ef6b4`: the delta is this matrix). The INT re-measures the rows under BP-R72 |
| F10 | Findings landed as regressions | Every minimised finding is a stored regression (raw fixture, corpus case or descriptor fixture); an accepted-unsound finding is reported `BLOCKED` at once | Regression replay in `FuzzTests`; finding list | done; no accepted-unsound finding. Findings: (1) BP-R64 `decodeRows` threw on invalid UTF-8, fixed (BKI104) with two regressions; (2) the pre-M1 C04 KeyNotFound and C05 reserved-not-active disagreements, fixed by SOLVER M1, held by the green suite budget and the reference pins; (3) a reference-checker defect (backward walk stopped at a kill that is also a use), fixed and pinned; (4) harness defect: per-process case seeds, fixed and pinned (`case seeds are the same in every process`) |
| F11 | Documents | `tests/fuzz/README.md`; FUZZ-001 spec notes the delivered borrow targets; `development/testing-strategy.md` fuzz paragraph; ledgers only with passing evidence | `check` (truth, links) | done: `tests/fuzz/README.md` (controls table incl. authority-liveness); `development/testing-strategy.md` borrow-target paragraph; FUZZ-001 already names T2.14 as the borrow-target owner; no ledger state changed |
| F12 | Member evidence | `Category=Fuzz` TRX counted, `Slice=architecture`, `harness-test` for the command, `check` passing, every control and soak record named | READY message | done at fix round r1 (FUZZ-W4; scope: coordinator ruling 2026-10-16, below). Code head `15e2720e8` (`950356f16` changes only the FuzzSoak variant budget and documents): Category=Fuzz + DenseParityTests + ProjectionHostileTests 92/92 Production (`.buk/test-results/77fed7eaa93d48d2b5b568a1e1f0934d/k3nig_NULLPTRXDE_2026-10-17_02_29_27_net10.0.trx`) and 92/92 under `BUK_VERIFY=shadow-assert` (`.buk/test-results/ad0f1f3dab7840fdb03cd4bfef1d6731/k3nig_NULLPTRXDE_2026-10-17_02_40_46_net10.0.trx`); classes by trx-summary: FuzzTests 17, DenseParityTests 9, ProjectionHostileTests 66 (the soak entries moved out, P3-3). Slice=architecture 192/192 (`.buk/test-results/16f7fc5ee0f54f1cb3c583d94b7c68db/k3nig_NULLPTRXDE_2026-10-17_02_49_48_net10.0.trx`). Genuine twin fact alone 1/1 (`.buk/test-results/119457eeed35437db0e3c334f6483676/`). `check`: truth, format and architecture PASS; its test step fails only on `FactProducerGateTests.borrow functions stay within the size ceiling` for SOLVER's `solveBoundaryLoans` (BP-R125: this branch does not hold SOLVER's split, which is in CORE-INT); `git diff --check` PASS. `harness-test` still stops at the recorded "Access is denied" infrastructure failure; the new Test-FuzzCommand verdict cases PASS when run from the script's AST (P3-2). Controls and soaks: F7a-F7e, F9 |

## Gate-table rows (for Sprint 2 INT)

BP-R72: the Sprint 2 integration applies these rows to the landed
`roadmap/assessments/borrow-baseline-001/gate-table.md` (the landed table; the measurements-001 copy is Sprint 1's draft) and measures their numbers.
Budgets are policy (BP-R10(b)). Every command runs from the candidate's worktree. A control
command needs a committed candidate: its image is HEAD plus the tracked patch, cached under
`.buk/fuzz/images/`.

| Target | Soak command | Required controls (command; detection kind) | Oracles | Detection evidence (this member) |
| --- | --- | --- | --- | --- |
| relation fuzz | `pwsh ./tools/buk.ps1 fuzz -Target relation -Cases <case budget> -Seconds <time budget> -Seed <s>` | `fuzz -Control relation-exclusive-write -Cases <detection budget> -Seconds <s>` (removes the `kind = ExclusiveLoan` disjunct of the WriteAccess arm in `Relations.solve`; `verdict`); after SOLVER T2.2, `relation-authority-liveness` (removes the authority-liveness conjunct; `verdict`) | Verdicts are compared against the independent `FuzzReference` on the **modeled fragment**: Points; Edges; shared and exclusive Loans; ChangeReservations; LoanUses; LoanKills; Accesses Read/Write/WriteThrough/Move/ScopeEnd/Invalidate; LoanCarriers; SameAuthorityLoans; DisjointLoans; field and constant-index projections. **Unmodeled fields** get the weaker oracles only (no exception, located point errors, two identical solves): AffineFacts, SharedStrongClaims, SharedLoanBackings, SharedBackingReleases, CrossingEvidence, CrossingDemands, SuspensionDemands, SyntheticPoints, the passive loan kinds, the Reset/Rewind/Release accesses, and range/affine projections | exclusive-write: case 456 of 10,000, seed 1; authority-liveness: case 744 of 10,000, seed 1 (both `verdict`, under the 10,000-input / 5-min budget; production replays clean, identical coverage; head `5506ef6b4`). Gate-table budgets (borrow-baseline-001): 100,000 unique inputs, 30 min, 100 ms per input |
| borrow-program fuzz | `pwsh ./tools/buk.ps1 fuzz -Target borrow-program -Cases <n> -Seconds <s> -Seed <s>` (`fuzz:<n>`: half model rows with twins, half notCovered family cases; two runs, with 4 workers and 1, under `BUK_RUNTIME_ORACLE=poison-quarantine-v1`) | `fuzz -Control borrow-program-exclusive-write -Cases <n>` (same patch as relation-exclusive-write; `wrong-code`). C05 mutant: inapplicable pending T1.8's C05 production-reachability verdict (census rows `claim/C05/pipeline-kill-at-write`, `claim/C05/pipeline-divergent-kill`) | Model rows must give the model verdict (`reject`, `accept 42`, `either`). Family cases (`unmodeled accept 42`): no internal or unlocated error, a located diagnostic for every rejection, and an oracle-clean native run exiting 42 for every acceptance. The two runs must agree case by case. Findings are wrong-code, internal-error, tool-error, unlocated-rejection and nondeterministic; model-row precision classes are observations | detected at case 150 of `fuzz:200` (502 cases), seed 1 (m-fnexcl-generic-callable-match-after-library accepted, exit 7), 31.0 min wall with the replay. The production replay of the whole selection was clean |
| bki-relation fuzz | `pwsh ./tools/buk.ps1 fuzz -Target bki-relation -Cases <n> -Seconds <s> -Seed <s>` (also runs the genuine twin with max(12, n/100) damaged copies and max(12, n/50) re-sealed descriptor variants; its counts land in the record as `run.genuineTwin`) | `fuzz -Control bki-relation-boundary-admission -Cases <n>` (removes the `RelationDescriptor.create` admission that `decodeRelation` reports as BKI201; `admitted-invalid`). BKI117 is inapplicable to a fail-closed oracle (F7g) | `decodeRelation` never throws. An admitted descriptor meets the independently stated invariants (no empty source list, no overlapping disjoint places, no exclusive fact beside an overlapping shared fact or a differently sourced exclusive fact, no negative parameter) and round-trips through the canonical encoding. The genuine twin admits and runs 42, and its violation is rejected (SEM202). A damaged `.bki` (one bit flipped in the whole archive) is refused by the section seal (BKI301 and kin) or admits an identical CodegenIdentity, and never admits the violation; it proves the seal, not descriptor admission. A re-sealed descriptor variant (one relation section mutated, renamed by its new hash, its references, public contract and manifest re-sealed by the trusted signer) reaches structural admission: an admitted variant is a structurally valid descriptor whose consumer runs 42 natively and in an oracle build without a violation marker, a refusal names its code, and the violation stays refused while Pick keeps its exclusive fact over parameter 1. The gate's source-deleted consumer runs are the admitted re-sealed variants' native runs. FN7 producer-trusted conclusions stay outside the guarantee | detected at case 0 of 2,000, seed 1 (admitted-invalid), head `5506ef6b4` |
| runtime-oracle control (i) | none | `fuzz -Control h08-call-access -Cases 1 -Seconds <s>` (removes the callable call's summary/mode application; the image test must pass and the production sibling must reject) | `RuntimeOracleTests` H08: the image exits 42 without the oracle and is caught with it | passes on 528ead240's image |


## Coverage the later sprints add (rows for the integration writer)

These come from members running in parallel. FUZZ does not implement them in Sprint 2; the
integration writer that merges each member extends the named target and its reference.

| ID | Source (member, sprint) | Fact | Target extension | State |
| --- | --- | --- | --- | --- |
| L1 | RELATIONS, Sprint 4 | the new `.bki` relation atom `PriorBackedBy` | bki-relation: row, byte and structural mutations of the new atom; the independent admission invariants and the canonical round trip cover it; a genuine twin with a `PriorBackedBy` fact and its violating consumer | open (integration writer) |
| L2 | OWNERSHIP, Sprint 4 | `Reclaimed of TypeId` (BB1) | bki-relation (if projected) and borrow-program: a family for the explicit statement-end `_ = parameter;` retirement and its unsafe twin (a MustDrop root or a later failure edge) | open (integration writer) |
| L3 | RESIDUALS, Sprint 4 | CRS1 Change-source `backed_by` | bki-relation: a forged Change-source `backed_by` must be rejected by the importer; borrow-program: Collect over a claim-retaining iterator (accept 42 under the oracle) and the c1/c3/change-shared-helper unsafe twins (SEM351) | open (integration writer) |

## Fuzz-oracle corrections (post-M1, FUZZ-W2)

- **Reference uses-before-kill.** `FuzzReference`'s backward liveness walk stopped at a kill that
  is also a use; the stated contract (COINCIDENT-USE-LIVENESS-001, `compiler/borrow-solver.md`)
  passes through it. Found by the suite budget after M1 (cases 1104, 1723, 2393, all reference
  accepts / solver rejects). Fixed in `350740f63`, pinned in `FuzzTests` "reference ends a loan at
  its last use and at its kill".
- **Process-independent case seeds.** `FuzzCore.caseRandom` seeded with `HashCode.Combine`, which
  .NET randomizes per process, so a control's production replay, a soak seed and a stored finding
  met other cases. `caseSeed` is a SplitMix64 finalizer (`45bd890c5`), pinned by literal values.
  Relation and bki-relation runs recorded before `45bd890c5` (the pre-M1 20,000-case soak and the
  first control runs) met different cases and are not cited as evidence. The borrow-program
  target draws its selection from a seeded `[Random]` in `generate-borrow-matrix.ps1` and was not
  affected.

## Evidence scope (coordinator ruling, 2026-10-16)

`test -Affected` is skipped: on this branch it selects nearly the whole suite, because the diff
against main includes SOLVER M1 and the soundness tip. This member's own diff since the M1 merge
is `tests/Buk.Tests/Fuzz*.fs`, `tests/fuzz/**` and documents. Its evidence is Category=Fuzz (with
DenseParity) in Production and under `BUK_VERIFY=shadow-assert`, `Slice=architecture`,
`borrow-matrix selftest`, `harness-test` and `check`; the integration pre-check covers the rest.

## Member review r1 (REV-FUZZ-2, candidate `fede319f2`): dispositions (FUZZ-W4)

- **P2-1, record (fixed).** Row F9 claimed that the gate's 100 source-deleted consumer runs were
  met by compiles of damaged `.bki` copies "proven identical by CodegenIdentity". That was false:
  the reviewer replayed 60 copies of the same damage stream and none was admitted (45 BKI301, 4
  BKI131, 3 BKI302, 3 BKI104, 2 BKI132, 2 BKI201, 1 BKI130), so the identical-code branch never
  ran. At the member candidate the row stood at 1 source-free native run of the 100 required.
  Byte damage to a whole archive tests the section seal, not structural descriptor admission. F9
  and the bki-relation gate row now say so.
- **P2-1, mechanism (fixed).** `FuzzTests.GenuineTwin(damaged, variants, seed)` returns outcome
  counts by name and its problems; the soak writes them to `genuine-twin.json`, and `buk.ps1 fuzz`
  attaches that file to the run record as `run.genuineTwin`. The new re-sealed route
  (`FuzzBki.reseal`, `FuzzBki.variant`) replaces one relation section of the genuine library with
  a mutated descriptor (drop or add a source, swap shared and exclusive, drop or add a row, move a
  place, a drawn hostile row set, or a flipped bit), renames it by its new content hash, rewrites
  every reference to the old relation identity, recomputes the public contract and re-signs the
  manifest with the process's projection signer, which the in-process consumer trusts. The
  source-free consumer then reaches the production decoder, the relation identity check and
  declaration admission. Oracles per variant: an admitted descriptor passes the independent
  structural invariants and round-trips (`FuzzBki.checkBytes`); its consumer runs 42 natively and
  in an oracle build without a violation marker (the library and the consumer built with the
  `poison-quarantine-v1` request, BP-R139); a refusal names its code; production and oracle builds
  agree on the verdict; the violating consumer stays refused while the variant keeps Pick's
  exclusive result fact over parameter 1. Gate measurement: row F9 (soak-bki-4: 131 admitted variants, each run natively and in an oracle build, of the 100 required).
- **P3-2 (fixed).** `tools/buk.ps1`: `Get-FuzzVerdict` fails a soak that completed fewer cases than
  its budget (`incomplete`), a control whose production replay has any finding
  (`production-findings`) or completed fewer cases than replayed (`production-incomplete`);
  `Get-BorrowProgramFindingKind` makes `twin-mismatch` and `no-verdict` findings, and the run
  records the exit code of each `borrow-matrix.ps1` run (`matrixExits`). `Test-FuzzCommand` (part
  of `harness-test`) has one regression per verdict and finding kind. `harness-test` as a whole
  still stops at the recorded "Access is denied" infrastructure failure (F12), so the new cases
  were executed by extracting `Get-FuzzVerdict`, `Get-BorrowProgramFindingKind` and the cases
  block from the script's AST: PASS.
- **P3-3 (fixed).** The two soak entries moved to `FuzzSoakTests` (Category=FuzzSoak), outside the
  counted Category=Fuzz selection; `buk.ps1 fuzz` selects `FuzzSoakTests.soak`. xUnit skips were
  tried first and refused: the harness's TRX evidence check rejects a run whose skipped results
  vstest leaves out of its `notExecuted` counter (`TRX test results disagree with counters`). In
  a full-suite run the two entries still execute as no-ops; that residue is recorded here.
- **P3-1 (follow-up, not fixed now; REPAIR, owner: FUZZ / the Sprint 3 integration writer).**
  The relation target compares only accept/reject, and about 42% of its budget draws inputs that
  a well-formedness problem rejects before any conflict rule matters. Repair: compare conflict
  presence (the reference returns its well-formedness and conflict problem sets, matched against
  production's `Conflicting*` presence), bias the base draws toward well-formed uses and
  activations (keeping hostile inputs in the mutation share), and add a coverage cell for verdicts
  the disjoint-sibling rule decides. The required controls are still detected well inside budget
  (cases 456 and 744 of 10,000).

## Sprint 2 final review (core-solver-evidence r1): FUZZ dispositions (FUZZ-W4)

- **P1-1 (fixed).** Since `a5153a3fc` the bki-relation soak entry ran the genuine twin under a
  control too. The control image removes the BKI201 admission on purpose, so the twin's strict
  oracle failed the selection (`variant-5-drop-source`, `variant-28-drop-source` admitted
  invalid) and `fuzz -Control bki-relation-boundary-admission` wrote no verdict. The twin now runs
  only in a soak (`FuzzSoakTests.RunsGenuineTwin`: no control), so the soak oracle stays strict and
  a control's detection is the descriptor stream's own finding. Regression: the Fuzz fact "a
  bki-relation control run skips the genuine twin so its verdict is recorded"; the end-to-end
  evidence is `fuzz -Control bki-relation-boundary-admission -Seed 1 -Cases 2000 -Seconds 300`
  at head `3582d60ec` (tree `6367d7a6533b`, heavy slot, 3.2 min): verdict `detected` at case 0
  (`admitted-invalid`, an exclusive fact beside an overlapping shared fact), production replay 1 of
  1 clean, image `outputsSha256` `6aba28c4` ([fuzz-runs/ctl-bki-5.json](fuzz-runs/ctl-bki-5.json)).
- **P3-6 (fixed).** A control image's `compilerSha256` hashed the `bukc-host` apphost, which every
  patch leaves identical. The image record now carries `outputsSha256`: the identity of every
  `Buk.*.dll` and `bukc*` file (relative path and SHA-256) under the compiler's and the test
  project's output directories, and `Invoke-FuzzTests` refuses a run after which it changed.
  The image cache key gained `image = outputs-v2`, so older markers without the field are rebuilt.
  `Test-FuzzCommand` checks that a differently patched assembly beside an identical apphost
  changes the identity and an unrelated file does not.
- **P3-7 (fixed).** Borrow-program findings and `completed` count generated programs (a twin
  belongs to the program named by its `twinOf`); each finding keeps its matrix `record` index.
  The run record carries `records` and `runSeconds` (wall time of the 4- and 1-worker runs). The
  selection is drawn and built whole, so a detection is evidenced within the first run's wall
  time. In program units, ctl-bp-3's detection (record 150) is program 112 of 200.
- **P3-5 (recorded, not fixed).** (a) The borrow-program target never enforces `secondsBudget`:
  `borrow-matrix.ps1 run` takes no time budget, so a run longer than its budget is visible only in
  `runSeconds` (follow-up: refuse the verdict when the first run exceeds the budget; owner FUZZ /
  lane H). (b) `matrixExits` is recorded but not used in the verdict: the matrix exits nonzero
  whenever a case is in a failing class, which the findings already classify; a nonzero exit with
  no finding is not yet a verdict (same follow-up). (c) `completed` counted matrix records
  including twins, so the `incomplete` check was trivially met; it now counts programs (P3-7).
