# BORROW-PRECISION-001 OWNERSHIP member: completion matrix

Member of [BORROW-PRECISION-001](../../../slices/BORROW-PRECISION-001.md) (Sprint 4). Branch
`slice/borrow-precision-ownership-001`, base `ffe430cce` (soundness bundle tip, BP-R94 fast track).
Design note: [ownership-design.md](ownership-design.md). Verdict moves are reported against
`ffe430cce` (BP-R38).

| # | Task item | Evidence | State |
| --- | --- | --- | --- |
| O0.1 | BB1, BB2, BB3 decision-log status set to ratified (BP-R94 item 1) with the rationale | `development/decision-log.md` (BB1 and BB3 also name the member that implemented them) | done |
| E1 | EMPTY-CASE: match guard refines its arm on the guard's true edge (binder and HIR twins) | run cell `c10-evidence-limit-match-guard` 42; twins `c10-empty-case-guard-other-place`, `-guard-change` SEM203 | done |
| E2 | EMPTY-CASE: a loop or block that does not store, move or change the root keeps the facts | run cells `...-intervening-loop`, `...-intervening-block`, `c10-empty-case-loop-break-keeps`, `-loop-look-callable` 42 | done |
| E3 | EMPTY-CASE: complement form (false edge of an irrefutable `is` of a two-case union proves the other case; binder, HIR and the MIR case-test edge, BP-R103) | run cell `...-complement` 42 (uses `.Some(_)`: an unused generic payload binding through `change self` is MIR022, census row `internal-error/generic-payload-projection-change-receiver-MIR022`, owner TOTAL-VERIFY, BP-R112) | done |
| E4 | EMPTY-CASE fail twins stay SEM203 | `c10-empty-case-{loop-store-end,loop-store-break,loop-store-continue,loop-change,block-store,guard-other-place,guard-change,complement-three-case,complement-refutable,complement-no-divergence}` | done |
| E5 | EMPTY-CASE binder/HIR agreement and MIR agreement | corpus run cells verify in HIR and MIR (no HIR044/MIR057); forged-HIR theory `ClosureContextTests` "empty case evidence through a loop and a complement is re-derived in HIR verification" (loop and complement forms; the evidence removed is HIR044) | done |
| E6 | EMPTY-CASE: SEM203 advice names the new forms; `lang.algebraic-core` blocker removed | `SemanticExplanations`/diagnostic text, `status/language-capabilities.json` (evidence `PRECISION.empty-case-evidence-forms-corpus`), `compiler/hir.md` | done |
| F1 | FALLIBLE-TAKE (BB1): `Reclaimed of TypeId`; binder derivation for the `_ = parameter;` discard | `discard-take-parameter-before-failure` run 42; twins `discard-after-failure`, `discard-field`, `discard-mustdrop` | done |
| F2 | FALLIBLE-TAKE: HIR mirror derivation and validity; forged `Reclaimed` refused (HIR049) | `MustDropUseTests` Reclaimed published/re-derived and HIR forgeries | done |
| F3 | FALLIBLE-TAKE: MIR validity (MIR057 reads `Reclaimed`); join (d) never MIR057 | `fallible-take-join-d-commit-in-expression` run 42 (MIR reads checked-operation operands; Committed(Count)) | done |
| F4 | FALLIBLE-TAKE: substitution, imports, `.bki` codec `k:`, source-free twin | `MustDropUseTests` imported Reclaimed theory and the source-free test. **Format step:** the codec gains tag `k:` (`ReclaimedContract`); the projection cohort is left at `projection-20` on this branch for the integration's one cohort step (BP-R103) | done (cohort step: integration) |
| F5 | FALLIBLE-TAKE: generative-carrier predicate counts `Reclaimed` as destroyed | `SemanticOperations`, `BorrowForwarding` (false) | done |
| F6 | FALLIBLE-TAKE: mixed paths run 42; `fallible-take-let-move-unreclaimed` unchanged; join (c) `r4` admitted | `discard-take-parameter-mixed-paths`, `fallible-take-join-c-discard-without-failure-edge` run 42 | done |
| F7 | FALLIBLE-TAKE: constructor-result and handed-back-owner idioms with unsafe twins | `fallible-take-use-{handed-back-owner,handed-back-owner-mutex,constructor-result-owner}` run 42, `reclaimed-forwarded`, `use-hand-back-forwarded`; twins `use-hand-back-{fallible-callee,local-change,let,late}` SEM174 | done |
| F8 | FALLIBLE-TAKE census rows adjudicated | `ownership-census.py` (REPAIR, review pending); `fallible-take-sound-false-rejections` and `BP-R61/mutable-alias-retention` noted: they need the owner-location analysis, recommended NEW | done |
| G1 | GENERIC-PANIC (BB3): gp01/gp02 SEM095 at the call (source, capsule, source-free), never MIR055 | `fail/generics/generic-panic-edge-unbounded-{pass,drop}`; source-free `MustDropUseTests` | done (held on `ffe430cce`; pinned) |
| G2 | GENERIC-PANIC: `requires T: MustDrop` panic-free transfer runs 42; root across a Panic edge SEM170 at the definition | `run/generics/generic-panic-edge-permitted-transfer`, `fail/generics/generic-panic-edge-permitted-panic` | done |
| G3 | GENERIC-PANIC: generic Set/span/place overwrite keeps the located diagnostic | existing SEM203/SEM149 cells | done |
| G4 | GENERIC-PANIC census rows adjudicated | `internal/GENERIC-PANIC-EDGE-001` REPAIR | done |
| P1–P4 | PARTIAL-MOVE (BB2) | carried under BP-R103/BP-R141, not started on this branch (no unfinished code on it). Verdict **NEW**: it needs a path-sensitive partially-moved state in the binder and HIR, the per-field hidden-local split in lowering (BP-R103 design, accepted with conditions) and exact field-wise reclaim in MIR; no existing mechanism repairs it. Not wrong code: today a move of one storage field out of an owner whose other fields own storage is rejected (the FR1 S3 limitation); the spec `PARTIAL-MOVE-RECLAIM-001` already records the NEW deferral verdict. Census row `false-rejection/BB2/partial-move-reclaim` (open, verdict NEW, owner BORROW-PRECISION-001, successor PARTIAL-MOVE-RECLAIM-001; review r1 F3) | open (carried, NEW) |
| R1-F1 | Review r1 F1 [P1]: a `defer` or `use` at a block or loop exit ends the empty-case facts (wrong code in Production on 5d1b987a9: e1b/e2b ran 42 with a MustDrop payload overwritten) | Shared owner `OwnershipObligations.EmptyCaseLoopFrames`: `RegisterExitAction` (a `defer` or `use` statement, `registersExitAction` in both twins), `Scope`/`ScopeFacts`/`ScopeValue`/`ScopeOutcome` (a block, branch, value block or loop body that registered one ends with no facts) and `Break`/`Continue` (a jump past an action registered inside its loop carries none). Binder `BoundFlow.unprovenEmptyCaseUpdates` and HIR `verifyEmptyCaseUpdatesWithFacts` call it identically (the HIR catch-all over statements is gone). Pins `fail/memory-safety/c10-empty-case-{block-defer,loop-defer,loop-continue-defer}` SEM203 and the conservative `c10-empty-case-block-use` SEM203; forged-HIR row `defer` in the `ClosureContextTests` E5 theory (HIR044). e1b/e2b: SEM203 in Production, shadow-assert and paranoid | done |
| R1-F2 | Review r1 F2 [P2]: hand-back `use` through a callee that may panic (f7: MIR057 internal error) | Root cause: a callee in `panicFunctions` lowers to `MirInvokePanic` and the `use` initializes from `MirInvokeSuccess`, which `MirCallContracts.handBackDischarge` did not read (f7's Keep, unlike f7d's, calls `Make`, which can trap, so it is a panicking callee). MIR now reads the predecessor's `MirInvokePanic`/`MirInvokeNoPanic` with the same gates (exhaustive terminator match, MIR057 unchanged). Run cells `control/fallible-take-use-hand-back-param-change-store` (f7) and `-param-change` (f7d) 42 in Production, shadow-assert, paranoid and an oracle build | done |
| R1-F3 | Review r1 F3 [P2]: honest PARTIAL-MOVE census row | `ownership-census.py`: new row `false-rejection/BB2/partial-move-reclaim` (programme-owned, owner BORROW-PRECISION-001, successor PARTIAL-MOVE-RECLAIM-001, verdict NEW, open, applicability pending) with the FR1 S3 pin `fail/recursive-storage/is-take-field-storage-sibling.buk` as a new census case; spec Decisions (BB2 ratified, BP-R94) and Status updated | done |
| R1-F4 | Review r1 F4 [P3]: EMPTY-CASE run cells with an obligation- and storage-bearing payload | `run/memory-safety/c10-empty-case-mustdrop-{guard,loop,block,complement}` (a MustDrop `Res` owning a `List[i32]`), 42 natively and in an oracle build | done |
| R1-F5 | Review r1 F5 [P3]: an imported `ReclaimedContract` key must name the parameter's own type | `ImportedDeclarations`: the three import sites compare the key with the parameter's type key and refuse a mismatch (no disposition, or BKI229 for a generic definition). No byte-level `.bki` forgery test (no fixture rewrites take-failure contracts in a published file); the MIR import theory still refuses another type | done (code; test limitation recorded) |
| R1-R61 | CENSUS-TRIAGE P1 (FINAL-INT 9d4f8c57f): BP-R61 mutable-alias retention accepted with a false Committed | Shared `OwnershipObligations.carriesWriteAuthority` (write-authority shape per definition in the binder, HIR and MIR): an argument of any mode that carries a MutView, MutableSpan, Out slot, mutable pointer or callable (or an aggregate holding one), is not rooted at a parameter and is not a thunk capturing the owner is a local retention in `FunctionSummaries.retainsLocally`, `HirCallContracts.retainsLocally` and `MirCallContracts.retainedLocally`. Pins `fail/control/fallible-take-retention-{mutview,mutviewtake,mutviewstruct,spanalias}` and the probe SEM174; `fail/control/fallible-take-mutable-alias-open-row` (moved from run/, SEM174 x3) and `-aggregate-token` (SEM351 -> SEM174, matrix mirror g10b likewise); valid twin `run/control/fallible-take-retention-parameter-view` 42 natively and in an oracle build. On `ffe430cce` the probe's failure path (`Save(1)`, `try FA(1)` fails) ran 42 natively and in a bukc oracle build with no violation: a false fact, the owner reclaimed once with `arr`. Census row adjudicated by `ownership-census.py` | done |
| X1 | Every flip: unsafe twin rejected, native 42 and under `poison-quarantine-v1`, same verdict source-free | Evidence: 17 flipped/new run cells 42 natively (heavy) and in oracle builds; twins rejected; source-free in `MustDropUseTests` | done |
| X2 | Focused selections in both modes; corpus slices; borrow-matrix sample; `Slice=architecture`; `check` | Evidence: heavy shadow-assert 5630/5630, focused Production 585/585, architecture 192/192, `check` PASS, bundle probes 276 | done |
| X3 | Census re-pin (BP-R77) by recorded script; `BorrowBaselineLedgerTests` | `ownership-census.py ffe430cce` (idempotent); ledger 92/92 `.buk/test-results/49cdc51072c04327b32b8c8daa6db8cd/*.trx` | done |
| X4 | Docs: ownership rows, member specs, decision rows | `language/ownership.md`, `constitution.md`, `compiler/diagnostics.md`, `compiler/hir.md`, three member specs, roadmap rows | done |

## Evidence

All runs on this branch's build (head `17a63312c` code; the evidence commit changes only this
record), through `tools/machine.ps1`. Counts are from the TRX files (`trx-summary`).

| Run | Mode | TRX | Result |
| --- | --- | --- | --- |
| Heavy (BP-R142): `Category=Corpus` (whole corpus, 16 classes), `BorrowMatrixSampleShard0..3`, and the focused classes `FactProducerGate`, `MustDropUse`, `ClosureContext`, `BorrowBaselineLedger`, `ProjectionConcurrency`, `MirVerifier` | `BUK_VERIFY=shadow-assert` | `.buk/test-results/5eb12cef999c4e7e8affab99a354c3fb/k3nig_NULLPTRXDE_2026-10-17_00_47_40_net10.0.trx` | 5630/5630 (CorpusTests* 5013, CorpusHeaderTests 27, BorrowMatrixSampleShard* 4, MirVerifierTests 214, MustDropUseTests 188, BorrowBaselineLedgerTests 92, ClosureContextTests 56, FactProducerGateTests 28, ProjectionConcurrencyTests 7, CompileHostTests 1) |
| Focused classes (same six) | Production (`BUK_VERIFY` unset) | `.buk/test-results/004528b9663e40a8a227945de989d5b9/k3nig_NULLPTRXDE_2026-10-17_00_03_33_net10.0.trx` | 585/585 |
| Oracle build (BP-R139): every run cell this branch adds or moves (17), in-process with `BUK_RUNTIME_ORACLE=poison-quarantine-v1` in the test process | Production | `.buk/test-results/df271ce7efe541dca641e55a0ba37e08/k3nig_NULLPTRXDE_2026-10-17_00_16_33_net10.0.trx` (11) and `.buk/test-results/256e5087da60418b86710fd7eae7e313/k3nig_NULLPTRXDE_2026-10-17_00_33_05_net10.0.trx` (6) | 17/17 (each exits 42, no violation marker) |
| `test -Slice architecture` | Production | `.buk/test-results/1894990240be4140bbec8ddcb1db58e3/k3nig_NULLPTRXDE_2026-10-17_00_45_37_net10.0.trx` | 192/192 |
| Census ledger after the re-pin | Production | `.buk/test-results/49cdc51072c04327b32b8c8daa6db8cd/*.trx` | 92/92 |
| `pwsh ./tools/buk.ps1 check` | | `.buk/w3-check.log` | PASS |

Native 42 is the corpus `run` expectation of each cell (exit code checked by the corpus runner in
both the heavy shadow-assert run and the oracle runs). Source-free verdicts: the `MustDropUseTests`
source-free test (Reclaimed and the GENERIC-PANIC SEM095 at the call through `.bki`) ran in both
modes above.

### Verdict moves against `ffe430cce` (BP-R38)

Reject to accept (each runs 42 natively and in an oracle build; each keeps an unsafe twin rejected):

| Cell (`tests/corpus/run/...`) | Base verdict | Soundness argument | Unsafe twins (still rejected) |
| --- | --- | --- | --- |
| `memory-safety/c10-evidence-limit-match-guard` | SEM203 | the guard's true edge proves the arm's case for the same unchanged place | `c10-empty-case-guard-other-place`, `-guard-change` SEM203 |
| `memory-safety/c10-evidence-limit-intervening-loop`, `-intervening-block` | SEM203 | the loop/block stores, moves and changes nothing reachable from the root; the facts are a fixpoint over break/continue frames | `c10-empty-case-loop-store-{end,break,continue}`, `-loop-change`, `-block-store` SEM203 |
| `memory-safety/c10-evidence-limit-complement` | SEM203 | the false edge of an irrefutable `is` on a two-case union proves the other case (binder, HIR, MIR case-test edge) | `c10-empty-case-complement-{three-case,refutable,no-divergence}` SEM203 |
| `control/discard-take-parameter-before-failure`, `-mixed-paths` | SEM174 | `_ = p;` at statement end retires a storage owner with no MustDrop root before every later failure edge (`Reclaimed`, BB1); HIR and MIR re-derive it | `fallible-take-discard-{after-failure,field,mustdrop}` SEM174 |
| `control/fallible-take-use-handed-back-owner`, `-mutex`, `-use-constructor-result-owner` | SEM174 | `use x = Callee(take owner)` with an infallible callee that hands the owner back and no caller-local change argument discharges by the `use` cleanup | `fallible-take-use-hand-back-{fallible-callee,local-change,let,late}` SEM174 |

New run cells with no base file (`c10-empty-case-loop-break-keeps`, `-loop-look-callable`,
`fallible-take-join-c-...`, `-join-d-...` (base: MIR057 internal error on the same program),
`-reclaimed-forwarded`, `-use-hand-back-forwarded`, `-discard-storage-struct`,
`generics/generic-panic-edge-permitted-transfer`) are covered by the same runs. No accept-to-reject
move: every other existing corpus cell keeps its verdict (whole corpus 5013/5013 under shadow-assert).

### Soundness bundle unsafe sets (fast-track member rule)

The bundle's reviewer probe store (`int-s1/rprobes`, 234 cases: C33 sound, precision and
source-free; C06; JOIN; LOOP) and the int-s2 sets (`probes` j1-j6, `probes-n` n1-n6, `probes-x` x1-x11
and the fallible-take/join/scratch probes; a `// deps: Std.Kernel, Std.Memory` header added to the
copies), 276 cases, copied to the ignored `.buk/w3-probes`, snapshotted under
`BUK_VERIFY=shadow-assert` on both compilers (`tools/borrow-matrix.ps1 snapshot`: this branch in
process, `ffe430cce` through its `bukc-host`) and compared (`.buk/w3-psnap-cand/comparison.json`,
log `.buk/w3-psnap.log`). The z1-z10 twins and the bundle's corpus fail pins are corpus cells and
pass in the heavy run above.
- One verdict move: `probes-x/fallible-take-use-constructor-result-owner` SEM174 -> accepted, exit 42
  (the BB1 constructor-result gain, the same program as the corpus cell above).
- 47 rejected probes change only the SEM174 message text, which now lists `Reclaimed`; same
  outcome, codes and locations.
- 3 internal errors are identical on both compilers (pre-existing under shadow-assert, not this
  member's owners): `c33-precision/p17-map-collect-captured-claim` (shadow-assert disagreement on
  SEM351) and `c33-sound-sf/n1`, `n1b` (MIR019; the census BP-R28/TV-11 rows).
- No probe accepted on base is rejected here; no unsafe probe moves to accepted; no wrong-code class.

### Review r1 and BP-R61 round (head after this record)

| Run | Mode | TRX / report | Result |
| --- | --- | --- | --- |
| Focused classes (FactProducerGate, MustDropUse, ClosureContext, BorrowBaselineLedger, ProjectionConcurrency, MirVerifier, OwnershipAgreement) | Production | `.buk/test-results/983317b1e5e84942bffa6ee19e44f286/*.trx` | 609/609 |
| Same | `BUK_VERIFY=shadow-assert` | `.buk/test-results/320e19c4be864339bc14254f2ce07b46/*.trx` | 609/609 |
| Corpus memory-safety and control | shadow-assert (heavy) | `.buk/test-results/e42b46ab814c43148efc1aba548badac/*.trx` | 2348/2348 |
| Full `tests/borrow-matrix` snapshot (3182 cases), this branch in process vs `ffe430cce` through its `bukc-host` | shadow-assert | `.buk/w3-msnap-cand3/comparison.json` | 0 accept/reject moves; g10b `fallible-take-mutable-alias-aggregate-token` SEM351 -> SEM174 (its expectation updated, BP-R181 accepted); 3 SEM174 message-text changes |
| Probes (bukc build, native and oracle build) | Production, shadow-assert, paranoid | `.buk/w3-probes{3,4}.log` | e1b/e2b SEM203 in every mode; f7/f7d 42; the new EMPTY-CASE MustDrop cells 42; BP-R61 family SEM174; parameter-view twin 42 |

