# PERF-IDENTITY-001 member MIRQ: completion matrix

MIRQ owns T4.8 MIR query families, T4.11(b) certificate replacement, and the
priced T4.11(e)/explain-borrow carries of
[PERF-IDENTITY-001](../../../slices/PERF-IDENTITY-001.md). Single-writer worktree:
`F:/Buk-worktrees/perf-identity-001-mirq`, branch `slice/perf-identity-001-mirq`.
Base is PHASE1 BASELINE `11252dda` (the one authorized rebase is complete).
Tier C; final review surface `FINAL-QUERY` covers this member explicitly; R104
skips a separate early member review. Binding rulings: R10/R11/R17/R20,
R73/R74/R79/R84, R92-R95, R97, R100-R102, R104 and R107-R109.

## Current implementation

Stages 1, 3a, 3b and 4 are implemented. `MirWork.Families` uses the existing
QueryExecutor for `MirLowered(function)`, `Contracts(scc)` and `Verified(function)`;
keys contain compile unit, stable function/component identity and complete input
fingerprint. The old candidate-lowering, borrow-certificate, flow-reuse and
Occurrence owners are deleted. Dense identities and absolute ranges remain
inside conservative fingerprints: shifts recompute, never serve stale results.
R95 transient propagation preserves exact work when a function enters shared
catalogs. The original staged design and intermediate occurrence-key workaround
remain in Git history; they are superseded by this matrix.

`MirPhaseChain` registers endomorphic passes and declared Contract/Body reads;
MirAdmission folds the ready chain and its Paranoid hooks. Specialize/primitive
remain typed transitions. `c29926d7` fixes the discovered own-SCC read defect:
earlier members' outputs no longer leak into the recursive component's input
view. The regression fails 4/4 before the repair and passes afterward, covering
both declaration orders, both row kinds and completed external callers.

The [MIR owner section](../../../../compiler/mir.md#mir-query-products-and-phase-chain-registry)
describes registration, phase slots, key format, transients, replay and MIR089.
`status/compiler-architecture.json` registers `MirPhaseChain.fs` in the project
compile order and describes the current state lifetimes. Remaining work has an
explicit disposition below; R104 carries stage 2 and stage 5. Integration completed
R97 request-scope wiring after the mandatory R113 budget/publication repair;
its evidence is in integration-record sections 15/16. No output golden or budget changed.

Dispositions: `done`, `measured-short`, `carried`, `dependency(owner)`,
`integration-only(owner)`, `skipped-ruling(reason)`, `implemented-unverified(gate)`.
## Rows

`HEAVY` below is the counted stage-4 selection at `b0f9b8cb`; `DELTA` is the
registry repair selection on the final code tree. Both name this worktree's
Release test assembly. The full pre-check, tier-C final reviews, S3, combined
host indication and GT4 remain integration responsibilities under R104/R108/R109.

| Row | Obligation | Disposition | Evidence / price | Limit or destination |
| --- | --- | --- | --- | --- |
| P.1 | Price MIR share of 50k private edit | done | `737476b3`, reverted Stopwatch instrumentation: three one-shot private leaf edits, median total exclusive spans 32.7 s; MIR about 13.9 s (42%); SemanticGeneric verification about 8.4 s; lowering 3.19 s; instantiate transform about 1.1 s; primitive 1.12 s; specialize 0.55 s; ready 0.38 s; LLVM 10.85 s | Indicative on a loaded shared machine; no historical host comparison |
| P.2 | Price dense-bound hits after an edit | done | Same pricing: 50k lowering HIR 5,046/5,047 and verification functions 5,398/5,399 equal. bsum `bytes` to `octets`: lowering HIR 63/82 equal (19 later Output bodies have shifted absolute ranges); MIR 80/82 equal; verification rows 87/125 equal (36 imported Std instances shift IDs, two actual edits); whole flow environment 0/125 equal | R94 stage 2, priced carry below |
| F.1 | `MirLowered(function)`; delete candidate lowering channel | done | `77a4cc2b`; HEAVY MirFamily contract/body edit: equal-contract edit lowers 1 function; clean/reused fingerprints and work equal. MirWork pattern-bearing lowering and capacity-crossing cases pass | Dense IDs and absolute ranges remain bound by hashes |
| F.2 | `Contracts(scc)`, product-kind reads and equal-contract cutoff | done | `d8d35c6e`; HEAVY `an equal-contract body edit infers one component and a contract edit reaches its callers`: body edit infers 1 SCC, changed contract 3; complete MIR and work equal clean. `ContractRow` versus `BodyRow` observations at the shared lookup owner | Application visits/shared-catalog access/uncovered reads make a component transient |
| F.3 | `Verified(function)`; delete borrow/flow certificates | done | Stage 1 `27b7f286`, final key corrected by `77a4cc2b` (R100/R101); HEAVY MirFamily verification, work, environment, crossing, Shadow and Paranoid cases | Key `<Family>:<pkg>@<target>/<FunctionKey digest>@<hash>`; no occurrence counter |
| F.4 | `Instances(package)` worklist and canonical order | measured-short | `b0f9b8cb`; InstantiateMir is the driver query; existing FIFO worklist preserved. HEAVY `a long chain of generic instances instantiates without nesting demands` uses 100 instances; request work equal on repeat; parity pins cover materialization output/order | Per-instance products need stable translation; `PERF-PARALLEL-001` (R102e) |
| F.5 | Registered phase-chain passes, declared reads, Paranoid hooks | done | `b0f9b8cb`; HEAVY order/hook proof and kinded-read theory. Unchanged cached pass computes 0 functions; callee body edit computes 2 for Body versus 1 for Contract; exact work replay. DELTA mutual SCC input reads for both member orders and both kinds, completed callers read outputs; MIR089 test stays passing | Added owner `MirPhaseChain`; ready slot first; Specialized/SemanticGeneric slots are future declarations, not instantiated routes |
| F.6 | Iterative families; CGSCC cycle rule | done | HEAVY 2,000-function call chain; 100-instance chain; MIR089 rejects unfinished external SCC. DELTA records own-SCC input-read defect and its owning reader repair, proven failing before fix | No recursive family-demand scheduler |
| F.7 | FunctionWork owner by stable FunctionKey | done | HEAVY MirWork composition/trace tests and strict numeric policy | Segment owners never enter product fingerprints |
| W.1 | R11 exact trace replay; fresh mirWork | done | Stage 1 and stage 3b strict numeric policy 5,344,379; stage 4 and final NUMERIC = 5,344,379, distinct 1,019,595; 39 sources, 0 violations. R100 removed demand-order Occurrence; R101 compile-unit target key repairs per-target receipt attribution | Cross-target sharing priced below; budget/goldens unchanged |
| W.2 | R84 full function charges, cleanup/defer cases | done | HEAVY MirFamily `an edited program reused charges exactly what its clean compile charges` (use-cleanup and generic-defer), transient-catalog test; exact entire work map and MIR fingerprint | Removed certificate skip that omitted deriveBoundaryLoans charges |
| W.3 | Shared program facts charge exactly once | done | HEAVY MirWork phase/segment/request composition; exact fresh/reused work; NUMERIC exact retained-share attribution | Existing outermost segment attribution retained; no second replay owner |
| W.4 | Aggregate comparator (B6a/R65) | done (INT) | HEAVY `an aggregate-mode edit script charges every step's mir-work exactly as a clean build`: argument edit, body edit, revert; nonzero mir-work and exact clean work/output comparison. `WorkMeasure.Aggregate` is one existing build-entry seam **Final combined disposition:** IncrementalParity.runAggregate now uses FRONT2 retained workspace checkout. The aggregate-mode edit script passes on the combined tree; this closes the member-only fresh-executor limitation ([integration record](../integration-record.md#17-final-integration-only-dispositions)). | This member comparator still creates a new executor per request. INT uses FRONT2's retained workspace executor; member test proves parity, not cross-request MIR hits |
| W.5 | Std.Kernel/library trace composition | done | NUMERIC qualifies 40 package/target products with exact own+replayed retained-share attribution; HEAVY MirWork bsum and corpus composition tests (5 tests total) | No library-receipt weakening |
| W.6 | R74 replay clamp | done (INT) | R93 shares only equal QueryLimits in workspace key; own MirWork capacity-crossing test compares fresh/reused Limit, Key and Observed **Final combined disposition:** BodyReuse large-to-small, R113 finite demand retention matrix and R97 equal/fallback MaxMirWork boundaries all pass; complete QueryLimits remain in the typed workspace key ([integration record](../integration-record.md#17-final-integration-only-dispositions)). | Large-to-small workspace regression and combined scope owned by FRONT2/INT |
| Q.1 | R95 transient scope and charges | done | HEAVY QueryTests transient propagation/undeclared-parent/parent-hit cases; MirFamily substitution and crossing cases: transient recomputes count in functions-verified and charge exactly once | Refuse/Propagate/Scope; content-keyed substitution interning carried below |
| Q.2 | R97 candidate executor route | done (INT) | R113 old15rows11pass/4fail; final17 scope rows,80 Query and expanded2,954/2,954 pass. R97 four production regions use CompilerSession.WithCandidate; focused499/499 proves actual MirLowered/Verified hits, exact work/object/diagnostic parity, equal/fallback limits and parent isolation | Integration-record sections15/16 name exact TRXs. Parent releases after candidates; old release-first pattern and retired borrow/flow counters remain deleted |
| B.1 | Stable certificate/query identities | measured-short | Old BorrowEnvironment/FlowEnvironment certificate-key owners deleted. Current Verified keys use stable FunctionKey plus complete dense-bound input hash; P.2 prices shifted misses | Stable rewriter and sliced verification environment carried to `PERF-PARALLEL-001` |
| B.2 | I2 BorrowIssue weak memo lifetime | done | Static owner trace: `BorrowIssue.viewMemos` keys fresh `BorrowOriginFacts`, constructed per function in `MirBorrow.runPipeline`; Verified retains only immutable result, not origins/solver. HEAVY borrower/hostile/family suites pass | Weak object memo is an intra-analysis optimization, never cross-request admission |
| E.1 | T4.11(e) shapes before P6 refinement | carried | REPAIR of verification scheduling/forged-input precedence; existing verifier and hostile suites pass; no wrong acceptance observed. Shape pre-pass remains after P6 and before fact producers | `PERF-PARALLEL-001`, R104; price below |
| X.1 | Explain as Verified-product query (second carry) | carried | REPAIR of duplicate explain computation, requires new witnesses on Verified products. Build selects reachable applications; explain scans all materialized applications, so domain parity must be proved first. HEAVY existing explain tests unchanged | `EXPLAIN-BORROW-QUERY-001`, stub owned by INT; golden of today's output before implementation |
| X.2 | Explain labels use stable keys/source names | carried | REPAIR of AUDIT F4/F5 dense-number presentation; same domain/golden prerequisite as X.1; existing explain tests pass | Same explain slice, R17/R104; no label changes in this sprint |
| C.1 | Deterministic verification/family counters | done | MirWork delegates counters to QueryExecutor; HEAVY family tests inspect functions-lowered/contracts-inferred/functions-verified/functions-verified-transient; cached pass counter proves 0 recomputes on repeat | Compute counts include transients; counters are neither charges nor key inputs |
| A.1 | 50k host edit verifies edited module + changed-contract callers | measured-short (combined host) | Dedicated retained-family tests prove 1 changed-body verification plus transients; P.2 dense-stable 50k verification 5,398/5,399. HOST candidate-only timing has no FRONT2 workspace retention **Final combined disposition:** Combined candidate-only ordinary ViaHost N=5 at 3911f37b: every 50k edit lowers 1 function and verifies 389 (388 transient). Bind 1/replay 4,215; exact work/output oracles pass. Remaining transient/shared-catalog and dense/range misses are priced NEW mechanisms in PERF-PARALLEL-001 T5.8; quiet-machine GT4 is pending ([integration record](../integration-record.md#17-final-integration-only-dispositions)). | Combined host counters and timings remain INT/GT4 evidence; no member acceptance claim |
| A.2 | Contract propagation versus equal-contract cutoff | done | HEAVY named contract/body edit tests: 1 SCC versus 3 SCCs, unchanged repeats only transient verification; exact work and whole MIR equality | Body fixtures avoid unrelated range shifts, which are separately priced |
| A.3 | Identical contract output | done | HEAVY ContractScheduleParityTests pins `t4-11a`, ContractScheduleTests and MirFamily whole-MIR fingerprints, PerfParity goldens unchanged | No phase-2 golden edits |
| I.1 | Diagnostic/interface/object/exit parity | done (INT) | HEAVY all IncrementalParity corpus, bsum, path-library, T4.7 and 50k pins; PerfParity and Native evidence. Within-step clean/reused outputs equal; stable-query tests compare complete MIR/work **Final combined disposition:** Final complete diagnostics at 3911f37b match phase1 11252dda: corpus 4,791, matrix 3,005, packages 23, zero differences/missing/extra. Against 68061041 exactly 45 corpus plus 48 matrix DS1 changes and no package change; section 19 has raw provenance and head-only classifications ([integration record](../integration-record.md#17-final-integration-only-dispositions)). | Full phase-2 parent/candidate diagnostic comparison on combined tree belongs to INT; tests here do not claim that unexecuted scan |
| T.1 | Indicative host measurement | measured-short | HOST candidate-only `scale -ViaHost`, N=5 plus discarded warm-up; like-route medians/ranges and allocations recorded below | Historical host A/B not executed (R109); no verified parent image; no SessionEdits or BaselineCompiler combined with ViaHost |
| K.1 | KILL after two failed replay approaches | skipped-ruling(not triggered) | Families have exact replay evidence; conservative shifts and transient recomputations are measured carries permitted by R93/R94/R104 | No fallback module family or alternate route added |
| R.1 | READY selection and check | done | HEAVY + DELTA + NUMERIC + HOST; CHECK; all selected classes pass. No S3 or tiered final review performed by member | Integration owns full pre-check/final reviews/S3; owner merges PR77 |

## Priced carried work

| Carry | Verdict, owning change and evidence | Observed cost and destination |
| --- | --- | --- |
| Dense-to-stable MIR translation (stage 2) | NEW mechanism: fail-closed total identity rewriter, per-function environment slices, current dense-ID maps and shifted re-commit oracle. Declaration-relative positions must reuse FRONT2's `BodyReuse.encode/decode` owner (R94-a); no parallel range rewriter | P.2: 36/125 bsum verification rows shift imported IDs; whole environment matches 0/125; 19/82 HIR bodies miss after an earlier range shift. 50k 5,398/5,399 function rows are stable. `PERF-PARALLEL-001`, MIR/FRONT2 seam |
| Substitution interning (R95e) | NEW query family keyed by content; removes invocation-dependent shared catalog and transient verification products. Existing exact scope rule remains until this mechanism proves replay | Reverted `pricing-shared-effects.patch`, `s50k-r.tsv`: root 352/5,362 = 6.56% transient candidates, 2,826 substitution requests and 6,708 verifier callback charges per priced edit; all packages 517/5,921, 5,532 requests and 14,958 charges. No isolated wall-time claim; the enclosing SG verification cost was about 8.4 s. `PERF-PARALLEL-001`, substitution/catalog owner |
| Explain borrow and stable labels (stage 5, second carry) | REPAIR of duplicate work/rendered identity; Verified product gains witnesses. Route today: `SemanticOperations.explainBorrowRequest` → `CompilerSession.BorrowDiagnostics` → `Pipeline.borrowConflictsWithWork` over all materialized applications, whereas build's SemanticGeneric verification selects reachable applications. Capture today's explain-output golden first, then reconcile domains and demand witnesses from Verified | Cost: a separate boundary traversal after build, rather than 0 Verified recomputes; existing explain tests exercise current output. No isolated timing or parity golden captured. `EXPLAIN-BORROW-QUERY-001` (INT creates stub), R17/R104 |
| Shape pre-pass (T4.11e) | REPAIR of ordering within the existing verifier: move shapes before P6 and derive hostile precedence tests from each shape/refinement pair; admission strength unchanged | Remaining cost is forged-input precedence/verification restructuring, no measured normal-source performance win claimed. `PERF-PARALLEL-001`, MirVerification |
| Per-product work receipt dedup (R101) | NEW receipt representation: keyed product entries deduplicated during replay, permitting target-independent MIR sharing. Receipt/DRIVER owner, not a new MIR cache | Numeric-policy repeats IO 4 MirLowered + 6 Verified and Testing 2 + 2 across Windows/Linux. Removing target keys prematurely made IO Linux attribution 2,898 versus 2,889 (Exact=false). Target-qualified keys retain exact 5,344,379 but forgo those 14 cross-target products; host is single-target. `PERF-PARALLEL-001` |

## Final evidence and indication

Evidence date: 12 October 2026 (Asia/Tbilisi). Tests use
`tests/Buk.Tests/bin/Release/net10.0/win-x64/Buk.Tests.dll` in this worktree.

- **HEAVY** — `.buk/mirq-heavy2.ps1`, completed at unchanged `b0f9b8cb`:
  7,723 executed/passed, 0 skipped; TRX
  `.buk/test-results/17c75d04456d417aadcc8ca9f02cc9f1/k3nig_NULLPTRXDE_2026-10-12_08_48_44_net10.0.trx`.
  `trx-summary`: wall 867.41 s; dotnet test interval 874.1 s, exit 0.
  Selection: Corpus, BorrowMatrixSample, MirVerifier, Hostile, Native, PerfParity,
  Slice=architecture, FactProducerGate, MirFamily, QueryTests, FfiTests,
  MirWorkTests, AwaitFactTests, all IncrementalParity pins, BorrowRelationTests,
  CompilerCliTests, ContractScheduleTests and SummaryProductionTests.
  Counted classes include MirFamily 15 (the handoff's 16 was not the executed
  count), IncrementalParity 23 plus 50k 1, MirVerifier 214, QueryTests 61,
  BorrowRelationTests 128, CompilerCliTests 129, MirWork 5,
  FactProducerGate 28, SummaryProduction 29, ContractSchedule 5 plus parity 1.
- **DELTA** — fixed registry and candidate/explain selections: 602/602, 0 skipped,
  50.6 s test interval; TRX
  `.buk/test-results/9fb27c1040c840f098ac4eac4deaece4/k3nig_NULLPTRXDE_2026-10-12_09_12_15_net10.0.trx`.
  Counts: MirFamily 19, QueryTests 61, BorrowRelationTests 128,
  CompilerCliTests 129, MirWork 5, FactProducerGate 28,
  SummaryProduction 29 and VerificationPolicy 14, plus architecture classes.
  Command: `test -Filter 'Category=MirFamily|Slice=architecture|FullyQualifiedName~FactProducerGate|FullyQualifiedName~SummaryProductionTests|FullyQualifiedName~VerificationPolicyTests|FullyQualifiedName~QueryTests|FullyQualifiedName~BorrowRelationTests|FullyQualifiedName~CompilerCliTests|FullyQualifiedName~MirWorkTests'`.
  At exact code checkpoint `c29926d70a17adf69b6a7202a808cd8e7c31d304`, after the
  last stale-comment correction, QueryTests plus the recursive theory rechecked
  65/65, 0 skipped (TRX `2de7e5c51f5b49c2953de361202a2f12`).
  Regression before fix: 0/4 passed, all failed at the own-SCC marker assertion
  (TRX `e97cd2722d8d4e27a8ae51b4217c7554`). Two initial fixture-accessor builds
  failed before the test ran; the fixture now uses the existing ready pipeline.
- **NUMERIC** — `grants` after compiler rebuild, then heavy-wrapped
  `numeric-policy -Strict -Output .buk/perf/np-mirq-final.json` at `c29926d7`:
  compliant, 39 sources, 0 violations, mirWork **5,344,379**, distinct **1,019,595**.
  Forty qualified package/target products have exact retained-share attribution.
  Kernel per target: own 143,497, replayed 2,008,958, 15 charges (Windows and
  Linux); combined Kernel contribution 4,304,910. Stage 4 numeric policy had
  the same totals. No budget or accepted output changed.
- **HOST** — heavy-wrapped
  `scale -ViaHost -OrdinaryBuilds -Workloads scale -Sizes 50000 -Repeat 5 -SkipRust -SkipBsum -Output .buk/perf/mirq-host-g3`, exit 0.
  Raw: `.buk/perf/mirq-host-g3/results.json`; code checkpoint `c29926d7`, observed
  candidate tree `33d9b012d0f0a97ae2be4802728f57444e86886b` (compiler docs and
  architecture update present, final matrix not yet written). Compiler image
  `211dd9e1db642d5e88f8d234613548082cccfca13be9a86f205591dbded06566-9bace12a85cb460cb85ffaab9efda44e`.
  Private stores, baseline profile, server-GC host, DOTNET_PROCESSOR_COUNT=2;
  MSBuild node reuse disabled. Five measured rounds plus discarded round 0,
  fixed cold/warm/missing-output/edit order, 20/20 valid host-routed samples,
  five distinct measured edit identities; fixture/runtime/work oracles pass.
  No host PID remains after the harness finally block.
- **CHECK** — `pwsh ./tools/buk.ps1 check` passed on the final code/doc content before this record-only result update: truth/links, format, build reuse, architecture and 33/33 architecture-gate tests, 10 current locks, scalars and diff-check. TRX `6648d50ca0e4404f92bddb38288f15c7`; exit 0. The result-record update is checked with truth and diff-check before committing.

| Host cell (49,641 actual lines, 199 feature modules) | Median | Range | Median managed allocation |
| --- | --- | --- | --- |
| cold (warmed host, memory hits permitted) | 0.388 s | 0.369–0.439 s | 0.272 GB |
| warm | 0.309 s | 0.251–0.398 s | 0.257 GB |
| missing output | 0.380 s | 0.292–0.426 s | 0.257 GB |
| distinct private edit | **26.671 s** | **26.052–28.352 s** | **21.185 GB** |

Each measured edit lowered 5,047 and verified 5,399 functions, with 388 transient
results (all causes, 7.19%); median build-interval CPU 29.406 s and peak working
set 1.597 GB. The member host has no FRONT2 retained workspace executor, so
these are full-root compute counts. Host timing is indicative on the shared
machine, not a quiet-machine M3 gate, historical speedup or proof of the one-body
acceptance target. Historical host A/B was not executed: no verified parent image
was established, and R109 forbids rebuilding one for this lean finish. The
optional SessionEdits API comparison was not run; the retained-family tests
supply this member's reuse evidence, while INT/GT4 own combined-tree indication
and the quiet-machine gate.

Greenfield search at final code checkpoint: no references in `src`, `compiler`
or `tests/Buk.Tests` to `MirReuseFacts`, `DriverRoute.MirReuse`, `LoweredBodies`,
`BorrowCertificates`, `FlowCertificates`, `compatibleCertificates`,
`compatibleFlow`, `FlowReuse`, `QueryExecutor.Occurrence` or `lowerWithReuse`.
Added owner: MirPhaseChain; deleted owners: candidate lowering and certificate
reuse. Obsolete owner-only tests/assertions were removed with those routes;
QueryTests retain identical-output/work checks. No helper session/subagent,
historical build, golden recapture, full-suite/S3 run or publication was done by
this member. R104/R108 leave final review/S3 and owner PR77 merge with integration.
