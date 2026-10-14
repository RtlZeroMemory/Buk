# PERF-PARALLEL-001 member MIR5: completion matrix

MIR5-g9 is the sole writer in `F:/Buk-worktrees/perf-parallel-001-mir5`,
branch `slice/perf-parallel-001-mir5`, starting at
`2d5e2a3bb2a0c69fadfe7b52ebc1e71e1f47cc20`. Tier C surface: MIR query
families, translation, verification and parallel MIR. The coordinator owns
integration, the final review, full pre-check, S3, gates and publication.

Contract: [Sprint 5 spec](../../../slices/PERF-PARALLEL-001.md), plan sections
4, 5, 6, 10.1 and 10.6; MIR5 packet and writer brief; Sprint 5 S5-R1/S5-R2;
Sprint 4 R92-R95, R100-R102 and R113-R124. The
[design note](mir5-design.md) records the Phase A owner map and shared seams.
Sprint 4 MIRQ, MIRID and SCC matrices are historical evidence, not this
member's executed clearance.

## State and evidence rules

Phase A planning checkpoint: `1c93b295`, accepted by coordinator GO under
S5-R1 through S5-R9. S5-R10 assigns the existing semantic identity leaf seam.
Every task, test and acceptance row started `open`. After GO, dispositions are
`done`, `implemented-unverified`, `measured-short`, `killed`,
`dependency(owner)`, `integration-only(owner)` or `skipped-ruling(ruling)`.
A deferral states REPAIR versus NEW, measured cost and a named destination.
Executed evidence records candidate, exact harness command, TRX/raw path,
executed count, result and any infrastructure retry. Timing indications use
interleaved A/B N >= 5 with median/range and allocation where available.

The current Production numeric-policy contract is mirWork **5,344,379**.
No golden, work limit, verifier, admission or product-capacity change is implied.
Each fresh/reused product replays exact recorded work; identities and counters
never depend on declaration, demand or job order. All compiler commands will
run in this worktree through `pwsh ./tools/buk.ps1`, with the inner-loop
processor count 2 and node reuse disabled. Heavy runs use the prescribed
two-slot wrapper, private stores and at most one heavy run from this member.

## Task rows

The authorized one-time BUDGET rebase onto exact integration commit
`9e1dd3f8b76c31df3b7d66932a3a6ec544fee1fb` completed without conflicts:
`d875d30d` became `2f614f36`; the assigned branch was force-with-lease pushed.
The first frozen post-rebase selection failed during test compilation (3 FS0039
errors, no tests): the inherited R31 raw fixture had not unwrapped the newly
fallible `PackageCompilation.sessionFromSnapshot`. The fixture now uses the
existing `Helpers.get`; no production route changed. Failed log
`.buk/perf/mir5-g8-post-rebase-focus-01.log` remains preserved.
Corrected frozen proof passed232/232,zero skips,TRX
`53e842799e3044d4b8e11079c7b29206`: bodyReuse23,catalog19,HIRwalk7,MIRtyped12,
Query92,recorder2,WorkerBudget37,flightResolution40. Builds0warnings/errors;
harness and heavy wrapper accepted completion before any tracked edits.
This establishes post-rebase compatibility, not actual retained MIR reuse,
parallel MIR, whole-member READY or publication clearance.

| Row | Obligation / owning mechanism | Disposition | Evidence / required result |
| --- | --- | --- | --- |
| A.1 | Phase A matrix and <=60-line design note committed and branch pushed | done | `1c93b295` pushed; coordinator GO received; no execution claimed at that checkpoint |
| ID.0 | REPAIR prerequisite: extend the existing exhaustive MIR walk to semantic/function/block/header/cleanup/constant/unsafe/source identities | implemented-unverified | One MirIdentityRename owner, used by existing lowering/local allocation; shared BoundRewrite scalar/atomic/unsafe/extent/take leaves (S5-R10), exact FRONT5 BodyReuse visibility diff from `6defc961` (S5-R8). Focused 58/58; expanded identity/family/work/body-replay/PerfParity/architecture/FactProducer 707/707. Whole-corpus/numeric/final checks remain |
| ID.transport | S5-R15 complete declaration FunctionKey transport through HIR/MIR and imported completion | implemented-unverified | Formatted/build PASS; own focused key/walk/family/work/BodyReuse/Std-key/architecture/FactProducer run 302/302, zero skips (TRX `c0881173019e40f08699e79f0c60a620`). Five new key facts cover distinct admitted import keys with equal name/LinkName, repeated/conflicting claims, generated/template/slot/shifted transport, actual generic source-deleted native42 and colliding-application relocation. The last failed before the owning repair (TRX `f515123c9a8945918cee0efd07190bc5`): application aliases must not relocate declaration keys. Raw metadata fingerprint classification remains under S5-R20; no golden recapture |
| ID.metadata | S5-R20 exact e5cc0dda/current old-new root hashes and field classification | done (S5-R23 classification only) | Same 515 programs/rows at exact `e5cc0dda` and `c0b2beb0`: 415 complete authority/body hashes change, 100 unchanged, 0 missing/added/unmatched/unscoped. Every existing rank text matches after removal of exactly one added StableFunctionKeys field; complete added-field texts and all old/new hashes saved. All 410 baseline file goldens equal the canonical authority/body pair. Original controlling test baseline 1/1 pass, candidate 0/1 pass remains; broad 395 failures preserved. S5-R23 permits this attributed metadata transition, defers one consolidated refresh until the S5-R21 coordinate feature is separately classified. No current golden recapture or whole-member clearance |
| ID.1 | NEW: total dense-to-stable maps, extending MirIdentityRename | implemented-unverified (phase products open) | S5-R39/R41/R48/R54 shared immutable HirIdentityCatalog and existing Bound/HIR declaration observations implemented. Catalog19/HIRwalk7, actual FunctionKeyParity20 and inventory/typed-leaf requalification69/69 pass; prior owning544=543/1 exact inventory admission failure preserved/corrected. Shared-source check and fresh private strict Production numeric pass; actual retained MIR products/read slices remain open |
| ID.hir | S5-R25 sole typed raw-HIR identity/range walker | implemented-unverified (product integration open) | `HirIdentityRewrite.body` uses IdentityMapping and BoundRewrite leaves with one explicit work stack. Six facts assert exact semantic/header/pattern/cleanup/unsafe/await operands, observing/refusing callbacks, bound-to-HIR commuting and 20,000-node mixed trees/patterns. Final owning selection 409/409, zero skips, TRX `3ebd6077d813493598dc0fb342c49940`; includes existing HIR verification, body/store replay, MIR identity/families/work, Std keys and architecture/FactProducer. FRONT5 retains HIR scheduling/admission; stable normalization/replay wiring remains open |
| ID.value | S5-R59 iterative MIR value core, scoped aliases and one sharing-fingerprint owner | implemented-unverified (source qualified; actual products open) | One iterative exhaustive `MirIdentityRename` core preserves ordinary mapping order/counts, with no ordinary sharing dictionaries; retained whole-function context preserves aliases/distinct-equal nodes and rejects cycles. Crossing function aliases remain unsupported. Exact sharing digest moved to MirFacts; Flow delegates. Focus12/12 and frozen owning847/847,0skip,TRX9a598cdb42374317b28d648122152e02 qualify20k mixed depth, actual combined lower/generic/use/closure graphs, admission and work/query/native neighbors. Fresh private strict Production numeric5344379/distinct1019595 exact. [Scoped allocation/time cost and source proof](mir5-value-proof.md). R61/full read/current/work/admission remains open |
| ID.metadata | NEW S5-R61/R65 complete typed HIR metadata and opaque Copy-bound identity transport | implemented-unverified (source qualified; actual product open) | Five existing-owner HIR helpers, sole moved callable leaf/exact old API delegation, runtimeHost visibility and total/injective CopyBounds.map with original proof guards unchanged. Focus49/49,owning874/874,zero skips; fresh private strict Production numeric5344379/distinct1019595 exact,check34. [Exact source/evidence/failures](mir5-metadata-proof.md). S5-R68/R73/R76 actual MirLowered owner is now qualified; other phase products remain open |
| ID.2 | Stable translation back into the current snapshot for lowering, contracts and verification | MirLowered owner qualified; other phase products open | S5-R68/R73/R76 complete actual prepared members, ordered conservative input/numbering/reference keys, declared output/current recommit and unchanged admission. Focus88/Query180/EXACT owning5755 all pass; current check34 and private Production5344379/distinct1019595 exact. ALL original family/work/Query assertions and failed attempts preserved. Unsupported origins still refuse. [Exact scope/evidence](mir5-lowered-wip.md) |
| ID.3 | NEW: function-local environment slices at `MirLowering`, `MirSummaryScheduler`, `MirFlowVerification` | open | Record all positive/absent reads and preserve fail-closed uncovered-read handling |
| ID.4 | Declaration/body-relative positions through the existing `BodyReuse.encode/decode` owner (R94-a) | open | Imported/source/generated metadata shifts exactly; unsupported positions refuse reuse |
| ID.coordinates | S5-R21/R37 guarded SourceCoordinates transport and S5-R46 exact field classification | done (metadata prerequisite only; product integration open) | Exact FRONT guard from 70284232 preserves mandatory keys and MIR/current owners; own focus60/60. Frozen ALL src+tests bbc289ef..ee5e0939:515 rows,415 complete hash changes,100 unchanged; exactly one new SourceCoordinates field,0 other/missing/added/unmatched/unscoped and prior c0b2 baseline mismatches. Original assertions0/1 on both captures remain. [Complete record and per-row hashes](mir5-coordinate-classification.md). No provisional recapture: final INT owns one consolidated update |
| ID.retention | S5-R16/R29 one-shot metadata and local-walk cost | guard done; pricing open | Copied settled R37 retained-only Binding SourceBodies producer and HIR/import empty-map short circuit. One-shot raw maps/records and actual native/interface/work/diagnostic/admission parity pass; full fresh retained comparator uses an empty executor. Mandatory complete FunctionKeys producer remains. Incremental imported-key and extra local-only typed-walk prices remain open; no measured saving claimed |
| ID.capability | S5-R33 expose the existing MIR family retention decision before identity preparation | implemented-unverified (product integration open) | `IMirFamilies.Retained` mirrors the existing `QueryExecutor.Retained` branch; in-place/unmetered false; all seven implementations migrated. Positive coordinate fixtures use independently empty retained observing binders and release them. Own focused 322/322, zero skips, TRX `20de8bf145e14eadb49ee237f4000cd7` includes explicit one-shot/retained/unmetered state assertions, six key/coordinate facts and existing query/family/work/FFI/raw-HIR neighbors. This does not implement stable products, certify the pending FRONT guard or claim zero metadata work |
| ID.validity | S5-R34 forward the existing Query current-value validity callback through MIR families | implemented-unverified (actual maps/slices open) | Optional `current` forwarded only through `IMirFamilies.Product` and `QueryExecutor.EvaluateOrRaise` to existing `Evaluate.current`; no new validity algorithm or product table. Four adapter facts pass 4/4, no skips, TRX `0febaf89be2c4e52b396f35c6fe827c8`: one-shot/unmetered invoke no retained callbacks; positive/absent reads and unsupported-owner transience; dependency invalidation/cancellation/exception/retry; valid/refused fresh capacity owner and partial work. These synthetic captures qualify forwarding, not complete actual HIR/MIR environment slices or recommit |
| ID.5 | Refuse reuse on absent stable keys, unmapped IDs, unsupported sharing or incomplete slices | implemented-unverified (MirLowered WIP) | Input/output typed refusal uses SAME fresh/transient lower; unowned generated cleanup and shared output refuse. Current resolves/recommits before work replay. All complete negative/candidate/publication tests remain open; original retained-family/capacity assertions preserved |
| SUB.1 | NEW: content-keyed substitution products at `MirMaterialization.substituteWithCatalog` | open | Total symbolic identities and complete normalization/catalog inputs; exact result and work |
| SUB.2 | Deterministic publication of substitution-generated applications, callables, tuples and structural types | open | Canonical replay reproduces catalogs and current-context IDs; hit/miss/access work exact |
| SUB.3 | Preserve R95 Refuse/Propagate/Scope until content-keyed replay proves total | open | No premature removal of transience; failure/cancellation never retained |
| PAR.0 | Rebase once onto the coordinator-specified integration commit containing BUDGET | dependency(BUDGET corrected cycle protocol/review) | S5-R32 supersedes R7 naked-root Demand after the reproduced job-dependent cycle diagnostic. Capture returns unfinished work, all captures drain, affected closure resolves canonically through the same registry and Query owner with fresh private factories/complete receipts. No reviewed integration commit or rebase authorization supplied |
| PAR.1 | T5.3: contract SCC topological waves at `MirSummaryScheduler.produceWithBudgetAndWork` | implemented-unverified (isolated-component speculative batches; jobs matrix open) | One `solve` over a `SolveEnv`: consecutive `reusable` components with no forwarded conformance solve speculatively over one caller-frozen snapshot (private rows/copy-query recovery, refusing substitute), each outcome's `ContractReads` validate by reference against merged current + current slots/conformances before its charges replay inside the caller `contractsProduct`; any mismatch discards (charges never replayed) and re-solves serially. Jobs 1/2/8 body+work facts incl. application-template and forwarded-conformance exclusions pass in the audited 401/401 selection (TRX `450de82ec91048978ff443953542a6f9`). Non-reusable components keep the serial schedule |
| PAR.2 | Production verification per function at `MirVerification.verifyScopedWithStructures` | implemented-unverified (g5, Proposal A rulings S5-R92; jobs facts + CLI byte parity green) | Each function verifies against a private context: copy-on-write `SemanticTypeCatalog.fork`/`TypeNormalization.fork` (journaled writes incl. stable-key Offer invalidate), fresh recorded crossing facts, private constant budget + R78 receipt, fresh read log/copy/cleanup/planned-uses queries. Caller validates in canonical order inside the `Verified` product (receipt current, crossing roots replayed in recorded order, charges replayed, counters/failures advanced by deltas, transience from the same before/after read) or discards whole and verifies serially; a serial catalog write (watchWrites journals) invalidates outstanding speculations. Jobs 1 keeps the serial loop. Evidence: MirQueryFamily jobs/rejection/retained-edit/capacity facts, bsum+50k byte-identical (below) |
| PAR.3 | Specialize, primitive and codegen-ready per function under existing typed transitions and `MirPhaseChain` | implemented-unverified (primitive + codegen-ready waves; specialize audited serial) | `MirTransforms.primitiveWithWork` runs its disjoint-validation, defer-expansion and reclaim stages as three `mapCanonical` waves (serial stage order and barrier preserved, per-task cleanup/copy queries, `MirAsync.primitive` caller-serial); codegen-ready waves landed in stage 1. `prepareSpecializationWithWork` stays serial by trace: one selections list and one constant-failure list in function order plus `MirAsync.prepareSpecialization` whole-program fixpoint under one cumulative budget. Jobs 1/2/8 suspending/defer fact passes (TRX `450de82e`) |
| PAR.4 | Instantiation worklist over stable application keys at `MirTransforms`/`MirMaterialization` | implemented-unverified as speculative rounds (g5; MECHANISM DEVIATION from Proposal B recorded for coordinator: allocation order stays the serial demand order, not sorted stable keys, so dense IDs/fingerprints/mirWork are byte-preserved) | Eligible applications materialize against private `FunctionMaterializationState` forks (catalog forks, snapshotted interned tables/identities, private budget); hit-only outcomes validate at their canonical point (receipt, charge replay, deltas), anything that interns/allocates/queues a demand is discarded and materialized serially in demand order; interned extras stay serial. Conformance-method interning was sequenced after the main materializer per S5-R92 on a g5 measurement (≈8% of a synthetic instantiation's checkWork, 0 methods interned) whose raw data was not preserved — UNVERIFIED sequencing rationale only (RM-3, REVMIR-r1); conformance entries ride the same driver in both the approved and the implemented mechanism, so nothing rests on the figure. Evidence: instantiation + deep-chain jobs facts, bsum+50k byte-identical (355 speculative materializations at 50k) |
| PAR.5 | Canonical GR1/SEM080 growth-chain decision, including a crossing within a wave | implemented-unverified on the MIR side; the SEM080 decision itself is binder-owned (FRONT T5.2) | MIR consumes only admitted applications; a 40-deep admitted generic chain materializes identically (body+work) at jobs 1/2/8, interning levels falling back serially in demand order. A program whose SEM080 limit is *crossed* never reaches MIR instantiation, so the in-wave crossing proof belongs to the front-end member; no MIR-side growth decision exists to parallelize |
| PAR.6 | Task-local work capture outside QueryExecutor; work/counters/products merge canonically | implemented-unverified | Stage 1 `MirWork.mapCanonical` plus stage 2 `MirWorkSpeculation.map` (capture without replay; caller validates then replays in canonical order). Jobs 1/2/8 facts: canonical charges/segments, capacity crossing inside a batch and inside accepted-speculation replay at the serial unit, captured failure charged nothing (TRX `3f5bc122`, `dc6db80b`). QueryExecutor stays caller-only |
| PAR.7 | Canonical diagnostic ordering, failure precedence, cancellation and failed-publication cleanup | implemented-unverified for the MIR waves (g5) | Verification rejection fact: canonical DS1 first problem + serial work at jobs 1/2/8; capacity fact: a mir-work cap one unit under the serial lower+instantiate total crosses at the same unit/capacity/terminal work at jobs 1/2/8 (charges replay only on the caller); stage 1/2 transport facts cover cancellation and captured-failure discard. Constant-budget crossings inside a wave are covered by construction (R78 receipt `Current` revalidates every spend sign) plus the R78 receipt unit tests. Crossing node/edge ceilings crossed by validation replay discard to the serial verification, which raises the serial BND001 at its own query with its own prefix charges, so failed-request terminal work is job-identical (RM-1 fix `7e3d958d`, MUSE-MIR-g6): both ceilings raise before the staged batch commits, leaving the shared state clean, while a probe re-query re-raises the original error if a batch ever committed (the fixed-point work ceiling is unreachable under the node/edge ceilings — each node's facts change at most six times, bounding cumulative dequeues at 16,384 + 6·65,536 = 409,600 < 1,048,576). No source program reaches these ceilings inside MIR verification; the executed rows are unit-level at the validation owner over synthetic chains (MirQueryFamilyTests node/edge ceiling facts), recorded honestly as such |
| PAR.8 | Re-entrant demands run on the waiting worker and await single-flight results | done (demand-free by construction; REVMIR-r1 check 6, RM-4) | No MIR worker task can demand a not-yet-canonical result: every task runs under `MirWork.workerWork`, whose families `Product`/`MarkTransient`/`Count` refuse as caller-only, all four production `families.Product` call sites are caller-side, and `src/Buk.Mir` contains no SingleFlight/Demand/Task.Run — dispatch is `WorkerBudget.Map` through `mapCanonical`/`MirWorkSpeculation.map` and the caller joins, so tasks never wait on each other and no fixed-pool deadlock or re-entrant demand arises; existing cycle and completed-external/own-SCC rules are the unchanged caller code. Existing long-chain facts (without nesting family demands) green in the reviewer's re-run. Closed on the REVMIR-r1 check-6 trace |
| FINE.1 | NEW: per-instance/finer transform products over existing transitions | open | Stable application/translation prerequisite; otherwise priced follow-up |
| SHAPE.1 | REPAIR: existing shape check before P6 refinement at `MirAdmission`/`MirVerification` | open | Every shape/refinement pair preserves source-error precedence and full admission strength |
| RECEIPT.1 | NEW: keyed product-work receipt dedup before removing target separation (R101) | open | Preserve exact per-package/target attribution and Production mirWork; coordinate receipt-format owner or price |
| ONCE.1 | REPAIR: reprice remaining one-shot MIR transition overhead after PR77's family fix | open | Attribute specialize/ready/trace costs; retention-only recording gated only where exact |
| PATH.1 | REPAIR: reprice remaining flow verification work on pathology fixtures | open | Existing flow owner, exact diagnostics/work/runtime; measured-short cost if no justified repair |
| PATH.2 | REPAIR: reprice remaining addReclaims work on pathology fixtures | open | Existing reclaim owner and explicit backing/cleanup; no alternative borrow solver |
| TESTFIX.1 | PR77 P3: aggregate mir-work row in ordinary retained/fresh capacity theory | implemented-unverified | Added the third theory row using the same comparator and complete limits. Original/edited MIR work 508/1,049; limits 507/508/1,048/1,049. Focused 3/3 pass; final owning selection/check outstanding |

## Behavioral, negative and boundary tests

| Row | Required test / entry point | Disposition | Evidence / exact oracle |
| --- | --- | --- | --- |
| T.1 | Shifted re-commit oracle for all retained MIR products | open | Unrelated insertion/reorder and interning shifts; exact fresh MIR, ranges, work and admission |
| T.2 | Stable maps: missing ID/key and unsupported metadata/sharing neighbors | open | Refusal with no stale product; covered imported, generic, closure, cleanup and generated neighbors |
| T.3 | Function-slice positive/negative type, function, contract/body and conformance reads | open | Relevant changes invalidate; irrelevant shifts reuse; absent-to-present changes never alias |
| T.4 | Substitution hit/miss and edited-fresh versus edited-reused work | open | Entire work map and complete catalog/MIR parity, including shared requests |
| T.5 | Substitution normalization failure, capacity/cancellation and retry | open | No retained failure or poisoned/partial publication; R95 undeclared-parent neighbors preserved |
| T.6 | SCC wave contracts, recursive members and exhaustion (`ContractScheduleTests`, `SummaryProductionTests`) | open | Same iterates, contracts, states, ceilings, budgets and diagnostics |
| T.7 | Deep ordinary call chain and deep generic instance chain | open | Iterative product/worklist traversal; no stack or nesting-depth dependence |
| T.8 | Registered function-pass own-SCC inputs and completed-callee outputs (`MirQueryFamilyTests`) | open | Both member orders and ContractRow/BodyRow; MIR089 for unfinished external components |
| T.9 | Jobs 1/2/8, fresh/incremental, bsum | open | Diagnostics, MIR, .bki/object/executable bytes, work, counters and capacity identical |
| T.10 | Jobs 1/2/8, fresh/incremental, 50k | open | Same complete parity oracle; explicit jobs under the process-wide budget |
| T.11 | Jobs 1/2/8 over corpus | open | No result/diagnostic/runtime difference; member or coordinator parity composition recorded |
| T.12 | Work limit crossed within parallel MIR functions/SCCs | done (owner level) | MirWork batch cap 7 crossing inside input 4, observed 8, terminal work 8; speculation-replay crossing identical (limit/maximum/observed/work) at jobs 1/2/8 (TRX `3f5bc122`, `dc6db80b`) |
| T.13 | SEM080 growth limit crossed within an instantiation round/wave | dependency(FRONT T5.2 binder SEM080 owner) | Binder-owned per PAR.5 / REVMIR-r1 check 3 (RM-4): `SEM080`/`InstantiationGrowth` have zero hits in `src/Buk.Mir`, the diagnostic emits only in `DeclarationCompletion` from the `InstantiationGrowth` ledger, and a crossed program never reaches MIR, so no MIR-side growth decision exists to cross in a wave. MIR-side neighbor executed: the 40-deep admitted generic chain materializes with identical body+work at jobs 1/2/8. The in-wave crossing proof (exact canonical divergence outcome and work across jobs/cache states) belongs to the front-end member |
| T.14 | Re-entrant single-flight, cycle and cancellation neighbors | done (MIR waves; binder single-flight is FRONT-owned) | Demand-free by construction (PAR.8): worker families refuse products, dispatched tasks never wait on each other, products publish only on the caller in canonical order, and captured task failures publish nothing (MirWorkSpeculation transport facts). Cancellation inside a dispatched verification wave surfaces as the request's Cancelled with no partial body — RM-2 wave-cancellation fact (MirQueryFamilyTests), token cancelled deterministically at the first consumed speculative outcome. No deadlock, duplicate publication or failure retention in the MIR waves (RM-4) |
| T.15 | Ordinary capacity theory aggregate mir-work boundary (`IncrementalParityTests`) | done | Baseline `1c93b295` 2/2, TRX `a467dc9d842643929b72b9034de16de1`; third row 3/3, TRX `8a468d96041848899f00d0f80beeb559`, summary `.buk/perf/mir5-capacity-trx.json`. Limit508 edit crosses InstantiateMir/Observed509; retry/revert/recovery, first/last-unit limits, exact typed key/partial work, native42 and output/failed-workspace preservation pass |
| T.16 | Shape/refinement hostile pair matrix | open | Preserve the canonical source error and reject every hostile malformed shape |
| T.17 | Keyed receipts Windows/Linux replay (if implemented) | open | `WorkAttribution.Exact=true`, exact per-target totals and complete request work |

## Required member evidence and acceptance

| Row | Obligation | Disposition | Evidence / criterion |
| --- | --- | --- | --- |
| E.1 | `MirQueryFamilyTests`, `MirWorkTests`, `QueryTests` and owned regressions | open | Count executed tests from this worktree's TRX |
| E.2 | `Category=IncrementalParity` | open | Retained/fresh output, diagnostics, work/capacity and cleanup evidence |
| E.3 | `Category=PerfParity` | open | Existing goldens unchanged absent a coordinator ruling |
| E.4 | `Slice=architecture`, `FactProducerGate` | open | New source compile order/architecture and narrowing test-affinity rules if needed |
| E.5 | Whole `Category=Corpus` | done | 4819/4819, 0 skipped, TRX `3b93aad1af3e4876a49175816cb3a7db` (Production, this tree, heavy wrapper) |
| E.6 | `Category=BorrowMatrixSample` | open | Heavy wrapper; exact executed sample and cleanup/borrow results |
| E.7 | MIR verifier, hostile and native owning suites | open | `MirVerifierTests`, hostile admission/projection, `VerificationPolicyTests`, native borrowing/generic/cleanup cases |
| E.8 | Grants after rebuild, strict numeric policy | done | Fresh private grants (20 packages) + strict Production numeric on `84e1ed5f`: 39 sources, 0 violations, compliant, mirWork 5,344,379 exact, distinct 5,344,379 (the base's R75-guard refusal cost; `.buk/mir-t53-g4-production-numeric.json` sha256 `9a8ab54a`) |
| E.9 | M5 repeat-4096, flat/chained 8000 and chained-generic fixtures | open | Base/candidate A/B N >= 5; wall and phase/allocation attribution; no regression |
| E.10 | Indicative ordinary-host A/B over bsum and 50k edits | open | Private stores, owned host starts/stops, counters and median/range N >= 5 |
| E.11 | `pwsh ./tools/buk.ps1 check` | done | PASS on `84e1ed5f` (truth, format, build, architecture, locks, scalars, diff) |
| E.12 | Matrix current; commit, push and `identity`; READY report | open | Every assigned row has an evidence-backed disposition, changed paths and test entry points |
| AC.1 | 50k cold MIR <=3 seconds at jobs 8 | open | Indicative member price; protocol gate owned by coordinator |
| AC.2 | Equal-contract body edit re-verifies only its function | open | Functions-verified counter plus exact fresh work/MIR/admission |
| AC.3 | bsum private edit reuses Std-instance MIR | open | Stable-product counters; complete fresh/reused parity |
| AC.4 | One phase registration or query kind for a future optimization | open | Existing MirPhaseChain registry and typed transitions retained; no second ladder |
| K.1 | Stop T5.3 on any job-count-dependent result | open | Report first observed divergence with exact jobs/input/results |
| K.2 | Two failed exact-translation approaches stop that task and price it | open | Preserve attempts, failed invariant and measured cost; no weaker oracle |
| INT.1 | Final affected/full pre-check, Tier C reviews, S3 and GT5 | open | Integration-only coordinator responsibility; member never claims this clearance |

## Phase A observations and shared questions

At the base, `MirIdentityRename` rewrote local/cleanup IDs, not the complete
semantic identity graph. `MirLowered` binds a whole lowering environment;
`Verified` binds a whole flow/borrow environment plus per-function slices.
`MirMaterialization` owns mutable substitution catalogs, counters and interning.
`MirSummaryScheduler` already owns SCC fixed points, kinded reads, transient
coverage and finalized/conformance updates. `MirPhaseChain` owns the exact
own-SCC input versus completed-external output rule. The ordinary capacity
theory currently crosses inference-work; aggregate MIR failure remains a test
obligation. No new implementation or execution result is claimed here.

Questions to settle in GO: the shared canonical task/result/work merge
interface; FRONT5's source-coordinate descriptor seam into MIR using the one
BodyReuse owner; and the receipt-format seam/priority for optional keyed dedup.

## Execution log

- MUSE-MIR g1 (S5-R82/R84/R85, worktree `perf-parallel-001-muse-mir`, start
  `591789fc`): T5.3 stage 1 — request execution transport at the `MirWork` owner
  (`Workers`/`Jobs`/`Cancellation`/exact mir+verify limits on both executor routes and
  `unmetered`; production wiring in `CompilationDriver.ofCompilation` and
  `CompilerSession`), private per-worker `QueryWorkRecorder` captures with caller-only
  executor/families, and `MirWork.mapCanonical` canonical charge replay/first-failure merge.
  `MirPhaseChain.applyFunctions` rewrites one SCC as one wave in parallel for uncached
  passes (the ready chain's codegen-ready today), preserving own-SCC input reads, completed
  outputs and MIR089; cached passes stay on the caller as executor products. Proof: build
  0 warnings/errors; focused heavy Slots1 selection `MirWorkTests|Category=MirFamily`
  37/37, TRX `3f5bc12258b8434f930aa8bee75815ca`, including new jobs 1/2/8 facts (canonical
  batch charges/segments, capacity crossing inside a batch at cap 7 observed 8, SCC-wave
  body+work parity); `check` PASS; fresh private grants (20 packages) + strict Production
  numeric compliant, mirWork 5,344,379 exact (`.buk/mir-t53-g1-production-numeric.json`).
  PAR.1 (contract waves), PAR.2 (parallel verification), PAR.4/PAR.5 (instantiation
  worklist/SEM080) and the remaining PAR.3 transforms stay OPEN: the traced shared
  substitution/Context/ConstantBudget/Crossing/BorrowReads effects and contract-scheduler
  application/conformance effects are recorded in the g1 handoff with next steps. No
  whole-member READY, speedup or jobs-matrix (bsum/50k/corpus) claim.
- MUSE-MIR g4 (S5-R91, same worktree): audited the inherited uncommitted 8-file diff
  (+491/-112 over `1b5e63a5`, diff hash `1db59413`) hunk by hunk against R74 and the g1
  handoff designs; kept every hunk, no repair needed. TRX selection identity re-derived
  from the files: `1c03aab6` (399/401) and `e6053b07` (401/401) hold the identical 401
  test names in the identical classes; the only outcome differences are the two failures
  the later diff state fixes (the speculative-batches fixture's SEM100, corrected to the
  actual forwarded-conformance corpus program, and the FactProducerGate size ceiling,
  met by the `solveStates` extraction and the `specializeFunction` allowlist rename).
  Independent rerun on the exact inherited diff (heavy Slots 1, same filter): 401/401,
  0 skipped, TRX `450de82ec91048978ff443953542a6f9`; format clean. Content: contract
  isolated-component speculative batches (PAR.1), primitive per-function waves (PAR.3),
  `MirWorkSpeculation` charge capture without replay, three jobs 1/2/8 facts. Audit notes:
  `contracts-precomputed`/`contracts-speculative-discarded` are deliberate job-width
  statistics counters (semantic evaluation/elision/shared counters stay exact); any
  speculative failure discards and re-solves serially; per-function fresh cleanup queries
  also run at jobs 1 (pure uncharged answers, wall cost only). Verification dispatch
  (PAR.2) and instantiation canonical rounds (PAR.4/PAR.5) remain OPEN pending the
  coordinator rulings requested in [mir5-t53-designs.md](mir5-t53-designs.md); no
  whole-member READY, speedup or full jobs-matrix claim.
- MUSE-MIR g4 proof on `84e1ed5f`: `MirWorkSpeculation` jobs/capacity/failure facts
  10/10 (TRX `dc6db80b`); broader owning selection (MirFamily, MirWork, Query 101,
  ContractSchedule, SummaryProduction, FactPlan, AwaitFact, FactProducerGate,
  MirVerifier 214, IncrementalParityTests, Slice=architecture incl. NumericPolicy 143)
  916 = 914 pass / 2 fail (TRX `138a36ce`): both failures (`QueryTests` fresh-candidate
  comparator; `NumericPolicyTests` package-table replay) reproduce identically at base
  `591789fc` in a detached check (TRX `fa56be1c`) — pre-existing R75-guard effects of
  the REV77-02 class, not stage 1/2 regressions. Whole corpus 4819/4819 (TRX
  `3b93aad1`); fresh private grants + strict Production numeric compliant, mirWork
  5,344,379 exact; `check` PASS. CLI jobs parity, fresh cold builds at BUK_JOBS 1/2/8
  through `scale` (its cache-count validity is guard-blocked on this base at 0/9/9, so
  runs stop after the cold scenario; cold outcome ok): bsum — exe + 26 objects
  byte-identical, 170 canonical `.bki` sections identical, counters identical except
  `contracts-precomputed=5` at jobs > 1 (elisions 19,888 equal); 50k — 152 native
  files byte-identical, 170 canonical `.bki` sections identical, counters identical
  except `contracts-precomputed=5` (elisions 5,325,378 equal). Raw `.bki` bytes differ
  run to run only in the manifest authority/signature rows scale itself strips.
  Indicative shared-machine wall (no speedup claimed): 50k cold 42.6s jobs1 / 45.6s
  jobs2 / 46.8s jobs8 — dispatched stages are not yet the 50k bottleneck. Still OPEN:
  PAR.2/PAR.4/PAR.5 implementations (designs above, ruling pending), SEM080-in-round
  (T.13, with PAR.4), incremental CLI scale scenarios and borrow-matrix sample on an
  unguarded base, M5/host pricing (E.9/E.10), AC.1 timing. Any job-dependent result
  would stop T5.3; none was observed.
- MUSE-MIR g5 (T5.3 stages 3+, S5-R92 designs approved): Proposal A verification
  dispatch (`ec14a3e6`), state threading (`7fd9ae09`), speculative instantiation
  (`bef3de1a`), wave capacity fact (`7c63f271`). Proof: focused selection
  (MirWork/MirFamily/MirVerifier/CheckedArithmetic) 570/570 (TRX `fb8cd768`);
  widened (+MaterializationParity/FactPlan/AwaitFact) 870/871, sole failure the
  pre-recorded S5-R23 keep-copy golden (TRX `e0720bb7`); `Slice=mir` 1321/1723 with
  all 402 failures in parity-golden classes (PrimitiveParity 50/50 matches the
  S5-R23 baseline recorded above; zero non-golden failures, TRX `1903273c`).
  Fresh private grants + strict Production numeric compliant, mirWork 5,344,379
  exact. CLI one-shot (`BUK_HOST=0`, the scale route) byte parity: bsum exe
  `9b808e10…` + obj `f54f30eb…` + stdout `0cd753f4…` identical at jobs 1/2/8
  (verified-speculative 201/204 run-dependent through client route counts;
  materialized-speculative 40; transient 201 everywhere); 50k exe `b819a7c0…`
  identical at 1/2/8 (obj 3,601,088, transient 517, verified-speculative 5,920,
  materialized-speculative 355 at width). The `scale` harness itself still stops
  at its dependency-cache validity count (0/9/9, guard-blocked on this base as g4
  recorded) after an ok cold build — manual one-shot builds above are the byte
  evidence. Indicative shared-machine wall (no speedup claimed): 50k build
  42.0/40.8/39.3 s at jobs 1/2/8, MIR-exclusive phases 13.3/12.1/10.2 s,
  instantiate 8.1/7.2/5.3 s — T5.3 ACCEPTANCE (50k cold MIR ≤3 s) NOT met; most
  MIR time remains outside these waves. PAR.4 mechanism deviation and PAR.5
  front-end ownership recorded in their rows for coordinator disposition.
  Observed, not fixed (outside one-shot T5.3 scope, S5-R96 territory): the same
  50k build through the resident compile HOST route fails CMP001
  (StructuralFingerprint >100M nodes at EmissionPlan) at every job width incl. 1,
  where dispatch is inactive — recorded for INT/host owners. Incremental CLI
  cells remain guard-blocked integration-only items per S5-R96. Any
  job-dependent result would stop T5.3; none was observed.
- MUSE-MIR g6 (REVMIR-r1 fix round, S5-R101; from frozen `040c88e6`): RM-1
  production repair `7e3d958d` — in `MirFlowVerification.applySpeculation`, a
  BND001 crossing ceiling raised during validation replay is treated as a discard
  when a probe re-query of the same root raises identically (the node/edge
  ceilings raise before the staged batch commits, leaving the shared crossing
  state clean), so the caller's serial verification raises at its own query with
  its own prefix charges and failed-request terminal work is job-identical; if the
  probe answers (a committed batch — the fixed-point work ceiling, unreachable
  under the node/edge ceilings by the ≤409,600-dequeue bound recorded in PAR.7),
  the original raise is re-thrown unchanged. Outcome, BND001 identity and the
  cumulative shared crossing state of roots replayed before the raise are
  preserved (completed roots stay validly memoized; serial re-queries answer from
  that memo at the serial marginal cost, which carries no mir charge of its own).
  RM-2 facts `d8ab8298` (MirQueryFamilyTests): node- and edge-ceiling discard
  facts at the validation owner over synthetic definition chains (no source
  program reaches these ceilings inside MIR verification — unit-level by
  necessity, as RM-1 directed); a wrote-outcome discard fact at the same owner
  (accepted twin spends receipt + advances counters, wrote twin spends and
  advances nothing) after nine candidate source programs probed at jobs 8 all
  read every `*-speculative-discarded` counter 0 (binder-closed, hit-only;
  `.buk/mir-t53-g6-probe7.log`); and a mid-wave cancellation fact (token cancelled
  deterministically at the first consumed speculative verification outcome
  through a dispatched wave at jobs 8 → request `Cancelled`, no partial body;
  jobs 1 completes). RM-3 `f7faee04`: the ~8% conformance-share figure is marked
  UNVERIFIED sequencing rationale in PAR.4, the design record and the source
  comment (no raw measurement exists in any tree; re-searched g6). RM-4: PAR.8,
  T.13 and T.14 closed with the r1 dispositions; the ≤3 s acceptance remains
  recorded NOT met. Gate debt found by the widened selection and closed
  `11e98f94`: FactProducerGate size ceiling on stage-4 `speculateMaterialize`
  (Slice=semantics, outside every g5 selection) fails base-identically at
  `040c88e6` (detached probe TRX `1d8a64ad`, preserved at
  `.buk/mir-t53-g6-gatebase-trx-1d8a64ad`); g6 adds the missing sizes-allowlist
  entry so `check` passes — no production behavior change. Re-proof on the final
  tree: new facts 4/4 (TRX `7daaff58`); widened selection (MirWork 10, MirFamily
  classes 43, MirVerifier 214, CheckedArithmetic 308, MaterializationParity,
  FactPlan 19, AwaitFact 279, FactProducerGate 28, Slice=architecture incl.
  NumericPolicy 143) 1092/1095, 0 skipped (TRX `fb00c67b`, summary
  `.buk/mir-t53-g6-focus-trx.json`): the three failures are the pre-recorded
  MaterializationParity S5-R23 golden, the base R75-guard NumericPolicy
  package-table failure (g4 `138a36ce`/`fa56be1c`), and the gate debt above
  (closed after that run; the delta's own classes are all green). Fresh private
  grants (20 packages) + strict Production numeric compliant, 39 sources,
  0 violations, mirWork 5,344,379 exact, distinct 5,344,379 (guarded base, as
  recorded; `.buk/mir-t53-g6-production-numeric.json` sha256 `6a20a8b2`).
  `check` PASS (architecture 34/34, TRX `be78ddf1`). Corpus not re-run: the only
  behavior change is the ceiling-raise path itself, unreachable by corpus
  programs; all currently-green rows are covered by the widened selection above.
  Any job-dependent result would stop T5.3; none was observed.


- MIR5-g7 took sole ownership at clean18bf8a56, with shared catalog source
  immutable for root-authorized consumers. S5-R59 assigns the one iterative MIR
  value core and scoped physical aliases; the exact old sharing digest moved to
  MirFacts and Flow delegates. Ordinary entries preserve callback order/count and
  prepare no reference dictionaries. Cross-function aliases remain explicitly
  unsupported by a function-local context; complete consuming-phase proof is open.
- Frozen R59 focus12/12,0skip,TRX39a487fd5aee4956a26b9a580661c6c2;
  expanded actual owning847/847,0skip,TRX9a598cdb42374317b28d648122152e02,
  test wall53.4s/default heavy wrapper. Actual MIRtyped12/HIRcatalog19/HIRwalk7/
  key6/local7/family20/work5/Query92/verifier214/Borrow53/Async28/NativeCallable77/
  Generic53/Output24/inventory18/ownership5/FactProducer28 and scalar/policy/artifact
  neighbors passed. Complete census .buk/perf/mir5-g7-value-owning-classes.json.
  Compiler/test builds0warnings/errors; all tracked files frozen through accepted
  harness/wrapper completion. Initial test compilation failures01/02 and corrected
  trx-summary parameter/reporting errors remain preserved; no failed translation
  assertion or weakened oracle followed them.
- R16 indicative local-only owner price,N5 interleaved same-process exact18bf
  recursive owner versus current iterative owner:6 actual generic/use/closure
  functions,106 value occurrences,100 repetitions/sample. Medians2.0659ms to
  3.8063ms; allocation3,389,600 to8,299,200bytes. Full hashes/sharing equal;
  temporary probe1/1,TRX633db92b471a452ca64eec34dd88ed8f. Hook removed, frozen
  test SHA936e0903053f0843d1e6b69873270bead7244e48f0690bbea969ef2b8d75fab6
  restored before owning qualification. This safety cost is not a whole-phase/M5
  price or speed gain; the remaining one-shot/pathology pricing stays open.
- Fresh private grants/strict Production numeric passed after rebuild,verification
  variables absent,20packages/one grant pass,39sources/0violations/compliant,true,
  mirWork5344379/distinct1019595 exact. Report mir5-g7-production-numeric.json,
  SHA256d1280b30aa49f2553fe6913915b90958474b92c86943e011a6d9c22afa225320;
  log mir5-g7-grants-numeric-01.log. User store/keys unchanged.
- Final frozen R59 check PASS:truth/format/verified Release reuse/architecture33,
  TRX083c3f5644f64874b73ef8a7fbfd9ebb,10locks/scalars/diff; log
  .buk/perf/mir5-g7-final-check-01.log. Later edits only record completed results;
  source/test inputs match owning/check evidence. Coordinator orders rotation
  before the larger S5-R61 helpers/CopyBounds transport and actual MirLowered
  complete input/output/reads/current/recommit/work/admission owner. No actual
  retained MIR reuse, R95 transience removal, READY, golden refresh, rebase,
  full suite/S3/PR/publication is claimed. [Exact supported/refused scope](mir5-value-proof.md).

- MIR5-g5 S5-R37: copied the exact R29 guard at FRONT `70284232` in
  Binding.SourceBodies, HirLowering source-map construction and ImportedGenericHir
  empty-map maintenance. The complete mandatory FunctionKeys producer, MIR
  metadata and Query/current APIs remain at their existing owners. Copied the
  matching retained coordinate fixtures and independently empty full-field fresh
  oracle, plus the actual one-shot native/interface/work/diagnostic/admission
  comparison. Focused run passes 60/60, no skips, TRX
  `5118ccdf1d814cf78cde8c1f86ee6725`, test wall78.8s. All changed projects build
  with zero warnings/errors; format passes. Log `.buk/perf/mir5-g5-guard-focus.log`.
  A combined patch check refused two absent FRONT-only test contexts and applied
  nothing; the exact source/body fixtures and coordinate additions then applied
  separately. Classification, broader owning proof and check remain pending.
- S5-R39 names the sole shared `HirIdentityCatalog` owner in Semantics for
  bound/HIR/MIR stable references. Concrete opaque catalog/scope/observed-reference
  and MIR adapter signatures have been sent to the coordinator before any new
  implementation. No duplicate resolver, global canonical-ID table or semantic-ID
  reuse claim is present. Parallel MIR still awaits the reviewed BUDGET rebase.

- `1c93b295` ordinary capacity baseline: 2/2 passed, TRX
  `a467dc9d842643929b72b9034de16de1`.
- `44a215ac` aggregate capacity addition: 3/3 passed, TRX
  `8a468d96041848899f00d0f80beeb559`; summary
  `.buk/perf/mir5-capacity-trx.json`. Work 508/1,049; maxima
  507/508/1,048/1,049. No output/work policy changed.
- Typed walk's first build failed because F# selected `SemanticField` for an
  unannotated recursive `mapping` argument. Explicit `IdentityMapping` types
  repair inference; this was a compile failure, not an exactness attempt.
- Typed walk focused selection: 58/58 passed, own TRX
  `47dae416c20e4a19bd7b53c31d8b13c7`: BodyReuseParity (22),
  MirIdentityTranslation (4), MirLocalNumbering (7), MirQueryFamily (20),
  MirWork (5). No filter-only claim.
- Expanded typed-walk selection after runtime/await/coordinate cases and unused
  semantic-leaf alias removal: 707/707 passed, own TRX
  `ba2256d9338545b78a17ca92efbcf5ec`, through the default heavy wrapper with
  inner-loop processor count 2. Filter:
  `Category=MirIdentity|Category=MirFamily|FullyQualifiedName~MirWorkTests|FullyQualifiedName~BodyReuseParityTests|Category=PerfParity|Slice=architecture|FullyQualifiedName~FactProducerGate`.
  Existing goldens unchanged; stable-product key/slice/replay wiring is pending.
- `check` passes on this typed-walk candidate: truth, format, build, architecture,
  33/33 architecture-gate tests (TRX `b2818da6c33e4232b8f637974ade288e`), locks,
  scalars and diff-check. No whole-member/full-suite clearance is claimed.
- `git diff 6defc961 -- src/Buk.Semantics/Binding/BodyReuse.fs` is empty:
  FRONT5's approved coordinate visibility seam is identical. Search finds no
  displaced `SemanticIdentity.unary/binary/associatedSelection` references.
- Typed-walk checkpoint committed/pushed as `e5cc0dda89cb4a6c1727c7428fe5aa0d4db6b652`.
  The 707/707 and check evidence applies to that checkpoint only.
- S5-R15 metadata transport started after it, with seven source/decision files
  changed. No command has built/tested/formatted that delta; the attempted
  key-transport test addition failed patch-context validation and applied no
  test change. S5-R16 orders rotation now; WIP and exact remaining proof go to
  `.buk/rotation/handoff-g2.md`. No rebase has occurred.
- S5-R16: successor must price extra semantic/range metadata reconstruction
  on the local-only renumbering path within the same total walker, preserving
  the one-shot retention-only rule and exact work/output/admission/cleanup.
- MIR5-g2: formatted and built the metadata WIP with zero warnings/errors. The
  three root constructors compile without further migrations. Initial test build
  failed on xUnit Map overload ambiguity and incorrect fixture accessor names;
  those fixture compile errors were repaired before execution, not counted as
  failed exact-translation approaches.
- First key/materialization selection: 6 executed, 5 passed, 1 failed, zero skips,
  TRX `7c3967a5b36f4700bf3807fc055d1dc8`. All four key facts and materialization
  handover pass, including generic source-deleted native42. The old complete
  keep-copy/generic hash `7d50bbfe...` changes to `74189481...` when the new root
  StableFunctionKeys field participates in StructuralFingerprint. Materialization
  diagnostics now report every mismatch, retaining the exact equality assertion.
- Broad metadata classification selection, default heavy wrapper:
  `Category=MirIdentity|FullyQualifiedName~FunctionKeyParityTests|FullyQualifiedName~MaterializationParityTests|Category=PerfParity|FullyQualifiedName~StructuralFingerprintTests`.
  TRX `79f08d4f76de4087832b3056871d01a5`, 486/91 pass/395 fail/0 skip, 234.4s.
  Failed classes: Primitive50, Defer122, Reclaim168, Specialization50,
  Materialization1, StructuralFingerprint1, SealedShape2, MirRenumbering1.
  Complete diagnostics are preserved; no tracked golden changed. Summary:
  `.buk/perf/mir5-g2-metadata-parity-trx.json`.
- The new application/declaration collision test fails 0/1 before repair, TRX
  `f515123c9a8945918cee0efd07190bc5`. ImportedGenericHir relocates application
  requests on collisions but preserves declaration headers. The added all-ID key
  remap incorrectly moved Main's key; removed that remap, retaining the one final
  imported-template extension through withFunctionKeys. No identity fallback.
- After repair: `Category=MirIdentity|FullyQualifiedName~FunctionKeyParityTests|Category=MirFamily|FullyQualifiedName~MirWorkTests|FullyQualifiedName~BodyReuseParityTests|Slice=architecture|FullyQualifiedName~FactProducerGate`,
  own TRX `c0881173019e40f08699e79f0c60a620`, 302/302, zero skips, 79.1s. Native
  context sample 2026-10-12T19:08:00Z: 236,480/354,350 (input+output including
  cached input), no compaction. S5-R19 is binding; earlier task-only estimates
  are superseded by actual native samples. S5-R20/R21 now govern classification
  and the pending coordinate transport. No rebase or whole-member clearance.
- Metadata transport checkpoint `check` passes: truth, format, build,
  architecture 33/33 (TRX `94080f2e093a45a7ac3c29a283b948b8`), ten locks,
  scalars and diff-check. This is not clearance of the still-failing metadata
  goldens. Log `.buk/perf/mir5-g2-transport-check.log`; source frozen for the
  S5-R20 ignored classification against `e5cc0dda`.
- S5-R20/R23 exact classification (all paths under this worktree's ignored
  `.buk/perf/mir5-g2-classification/`): temporarily restore production `src/`
  exactly to `e5cc0dda`, assert empty source diff, apply diagnostic hooks only
  to the existing MirRenumbering test. Its original assertions stay controlling.
  Baseline TRX `d6768eda42ff49d787c64d616cc41bd7` 1/1 pass, 0 skips, 150.2s;
  candidate restored to `c0b2beb0`, same hooks, TRX
  `20f650706243420da00db50ce12274e8` 0/1 pass, 1 failed, 0 skips, 157.6s.
  Both captures have exactly 515 rows; all source/test hooks are restored.
- `summary.json`, `all-rows.json`, `changed-rows.json`, `complete-field-diff.json`
  and `provenance.json` preserve complete hashes, bare-body hashes, rank texts,
  the added field contents and source/assembly/image identities. Changed rows:
  t1-4 50, t1-5 20, t1-6 50, t3-2 122, t3-3 168, sealed-phase 5; t3-7 100
  unchanged. Every pre-existing rendered field is exactly equal after removal
  of the new field; 0 mismatches, missing/added rows or unscoped locals. The
  existing rank owner normalizes function locals and omits binder NextLocal
  equally on both sides; it is classification, never a production exclusion.
- `baseline-golden-coverage.json` matches all 410 file goldens to baseline
  complete `(EventEffectAuthority, UncheckedMir)` hashes. The first diagnostic
  mistakenly compared the bare body, producing 410 differences; that attempted
  comparison is preserved in `baseline-golden-bare-body-mismatch.json`. Correct
  root ownership is MirAdmission.createBody's canonical pair; its comparison has
  zero differences. No compiler/test oracle changed to correct that diagnostic.
- Baseline R2R input identity `f6507036f0b2f36db157d7c49054e5d2b1d1007431b242e9b0e1720cc253e47b`;
  candidate `4daf8147e40b12201ccd2b1e369c28c6c84ab8f92244585e9e41a9fbe58da449`.
  `baseline-image.json`, `candidate-image.json` bind actual input/output assembly
  hashes; exact hook patch and test-assembly hashes are preserved separately.
  An initial saved-patch check failed before execution because PowerShell added
  CRLF patch line endings; normalizing only the ignored patch to LF repaired it.
  That context miss made no source change and was not an exactness attempt.
- Exact restored-candidate native/work/admission refresh: 61/61, 0 skipped,
  TRX `32f7c90b69de42caac4af1989977174a`, 39.8s, through heavy wrapper.
  NativeOutputParity24, InterfaceRequest4, MirWork5, function-key transport5,
  MirQueryFamily20, ContractScheduleParity1 and DenseParity2 all pass.
  Byte/diagnostic/work/retained-capacity/source-free native42 neighbors stay exact.
- S5-R23 accepts only the 415 classified internal metadata hash changes. No
  tracked golden has changed; all original hash assertions remain controlling.
  S5-R22 orders clean checkpoint rotation before total stable-product work.
  S5-R24 reserves the sibling coordinate alias repair to FRONT5-g3 before seam
  copying; no provisional coordinate plumbing is present in this worktree.
- Final generation checkpoint `check` passes after diagnostic hooks/source
  restoration and S5-R23 decision records: architecture 33/33, TRX
  `8977f89b6da84892bfb375926b983a54`, plus truth, format, build, ten locks,
  scalars and diff-check. Log `.buk/perf/mir5-g2-final-check.log`.
  Native sample 2026-10-12T19:36:09Z is 291,835/354,350, no compaction.
  No owned run remains. Rotation handoff `.buk/rotation/handoff-g3.md`
  preserves all S5-R1 through S5-R24 and exact remaining work. READY, whole
  corpus/sample/numeric/M5/host/S3 and stable-product/parallel-MIR clearance
  remain unclaimed.
- MIR5-g3 S5-R25: one new `HirIdentityRewrite.body` raw-tree owner after
  HirModel, registered in compile order/architecture. Explicit local work stack
  rewrites mixed expression/statement/pattern trees; BoundRewrite owns semantic
  leaves. No opaque admission, retained-product wiring or one-shot call is added.
  Initial production build corrected my CleanupTarget spelling; test build
  needed explicit HIR record types. These were compilation errors, not failed
  exact-translation approaches.
- First four raw HIR facts passed 4/4, no skips, TRX
  `02547ab3989a4a348586060d6c116fd4`. Added commuting/targeted-refusal selection
  executed six, passed five and failed one, TRX
  `493a0ae073fb49829f738f56e502d100`: the fixture translated ordinary bound
  functions but omitted its generic template. Corrected that test producer;
  no production walker change followed the failed comparison.
- Final frozen HIR/MIR/store/admission neighbors, default heavy wrapper:
  409/409, no skips, TRX `3ebd6077d813493598dc0fb342c49940`. Actual six HIR
  walker facts, BindingHir63, HIR verifier17/call-summary9, BodyReplay13,
  BodyReuse22, MIR key5/typed5/local7/family20/work5, Std keys20, Numeric143,
  FactProducer28 and architecture neighbors passed. Exact classes are in
  `.buk/perf/mir5-g3-hir-neighbor-classes.json`; no strict numeric-policy claim.
- S5-R25 checkpoint `check` PASS: truth, format, reused Release build,
  architecture33/33 (TRX `b2cc168ed89c44868b72739786df48d2`), ten locks,
  scalars and diff-check. Log `.buk/perf/mir5-g3-hir-check.log`.
  Native sample 2026-10-12T20:02:54.372Z is 210,716/354,350, no compaction.
  Six-field coordinate source patch from FRONT5 `94b67785` checks cleanly but
  is not yet applied; S5-R27 authorizes only those exact source regions.
- ImportedGenericHir's application-only alias traversal deliberately keeps
  declaration/slot/primitive/unsafe identities separate. The proposed uniform
  Function callback replacement was withdrawn after reading those exclusions;
  coordinator confirms it stays unchanged. R25's active consumers belong to the
  assigned retained HIR/MIR product work, not an unrelated alias refactor.
- S5-R27 transport: the six-region `0dd12965..94b67785` coordinate patch
  applies verbatim; BodyReuse is identical to the named FRONT5 source. Added
  only matching UncheckedMir.SourceCoordinates/MirLowering transport. Kept
  StableFunctionKeys producer and declaration/application domain repair.
  Updated existing actual key fixtures plus a fresh shifted HIR/MIR-sourcepoint
  oracle. Focus 12/12, no skips, TRX `b2273f9a600b44c5be87a4d98b7b73d4`;
  log `.buk/perf/mir5-g3-coordinate-focus.log`.
- Frozen coordinate owning neighbors: 529/529, no skips, TRX
  `ea16331b90464ed7a66ea7f05254c197`, default heavy wrapper. Actual NativeOutput24,
  Query92, Dense2, ContractSchedule1, HIR walker6, MIR key/coordinate6 and the
  preceding HIR/binder/store/MIR/work/architecture neighbors passed. Exact class
  census `.buk/perf/mir5-g3-coordinate-neighbor-classes.json`. The filter named
  a nonexistent InterfaceRequestContractParityTests class, so it established no
  interface-request evidence; corrected with the actual InterfaceRequestTests
  alone: 4/4, no skips, TRX `be52144df69843688fe479f1bc5edede`, log
  `.buk/perf/mir5-g3-coordinate-interface-neighbors.log`. No broad repeat.
- Coordinate checkpoint `check` passes: truth, format, reused Release build,
  architecture33/33 (TRX `52dea668677c4f3bb4a558ce2bc5fd5a`), ten locks,
  scalars and diff-check. Log `.buk/perf/mir5-g3-coordinate-check.log`.
- S5-R29 accepts the traced retained-only source producer guard. It remains
  FRONT5-owned and unimplemented in this member checkpoint; do not duplicate
  it or weaken mandatory same-producer function-key validation. Standalone
  positive coordinate tests must use existing retained observing-binding inputs
  once that seam is copied; default one-shot source maps must be empty.
- Ignored `.buk/perf/mir5-g3-classification/capture.patch` and `compare.ps1`
  are prepared, not executed. Hook aggregates the original 515-row rank owner,
  keeps every original assertion and complete authority/body hash, and compares
  only diagnostic omission of the new SourceCoordinates field. Planned baseline
  is exact `bbc289ef` with its own source/test assembly; it must also match the
  accepted c0b2 metadata rows. No source restore, capture or golden edit started.
  S5-R30 orders rotation here before unsettled-guard classification or the next
  whole stable-map/slice/substitution mechanism. Native sample
  2026-10-12T20:17:44.113Z is 256,498/354,350, no compaction. R25 is separately
  proved; current whole member, corpus/sample/numeric/M5/host/parallel scope
  remains open. No READY or publication clearance is claimed.
- MIR5-g4 took sole ownership at clean `ba22947f`. Read live S5-R1–R33;
  no rebase, source-coordinate classification or golden change. S5-R32 corrects
  the unfinished-flight/canonical-resolution contract; BUDGET review/integration
  remains a prerequisite for T5.3. The [stable-product owner trace](mir5-stable-products.md)
  records the existing `QueryExecutor.Evaluate.current` validity seam, complete
  positive/absent read surfaces and remaining map/sharing/source proof.
- S5-R33 retention capability and positive coordinate fixture migration:
  `format` passes; build has zero warnings/errors; focused selection
  `FullyQualifiedName~MirFunctionKeyTransportTests|FullyQualifiedName~HirIdentityRewriteTests|FullyQualifiedName~MirWorkTests|FullyQualifiedName~MirQueryFamilyTests|FullyQualifiedName~QueryTests|FullyQualifiedName~FfiTests`
  passes 322/322, zero skips, TRX
  `20de8bf145e14eadb49ee237f4000cd7/2026-10-13_00_44_17_net10.0.trx`.
  Test wall 42.4 seconds; log `.buk/perf/mir5-g4-retention-capability-focus.log`;
  executed class census `.buk/perf/mir5-g4-retention-capability-classes.json`.
  This qualifies the exposed existing decision and fixture mode, not retained
  normalization/refusal or the still-pending FRONT source guard.
- R33 checkpoint `check` passes: truth, format, reused Release build,
  architecture33/33 (TRX `7eeb4f7af5bc4ba2b5cb34d54383154b`), ten locks,
  scalars and diff-check. Log `.buk/perf/mir5-g4-retention-capability-check.log`.
  The first `trx-summary` call used the context document's positional spelling
  and was rejected by parameter binding; corrected to `-Trx` and saved
  `.buk/perf/mir5-g4-retention-capability-trx.json`. This was a reporting-command
  error, not a failed compiler/test execution. S5-R34 forwarding is approved
  for the existing Query/MIR family methods and remains the next source change.
- S5-R34 forwarding implemented only at the existing Query/MIR family methods;
  all custom implementations forward the optional predicate. Production and
  test builds pass with zero warnings/errors. Four focused adapter facts pass
  4/4, no skips, TRX `0febaf89be2c4e52b396f35c6fe827c8`; test wall5.3s.
  The valid/refused capacity oracle preserves the canonical phase key,
  maximum2/observed3 and exact partial mir-work3; exception/cancellation and
  dependency invalidation/retry pass without publishing unsupported captures.
- Frozen R34 owning neighbors through the default heavy wrapper pass 579/579,
  zero skips, TRX `47c4759ebbba4614b6b50ff019c70bc3`, test wall118.7s. The
  four new adapter facts and existing query/FFI/HIR/key-coordinate/MIR-family/
  work/body-replay/body-reuse/native-output/interface/architecture surfaces
  executed. Raw summary and complete class census are
  `.buk/perf/mir5-g4-current-neighbors-trx.json` and
  `.buk/perf/mir5-g4-current-neighbor-classes.json`; log
  `.buk/perf/mir5-g4-current-neighbors.log`. S5-R36 orders finalcheck and
  checkpoint rotation before the full stable-map/slice/substitution owner.
  No guarded seam, classification, stable-ID hit, timing saving or READY is
  claimed by this API proof.
- Final R34 checkpoint `check` passes: truth, format, reused Release build,
  architecture33/33 (TRX `1df19a854bc44b6fb28f2e236069fa89`), ten locks,
  scalars and diff-check. Log `.buk/perf/mir5-g4-current-check.log`.
  S5-R36 rotation preserves all open member obligations. Current production
  metadata remains the unguarded R27 transport; no R29 seam has been copied.
  The new APIs qualify existing retention/validity owners only. Whole-member
  corpus/sample/strict numeric/M5/host/jobs and stable products remain open.

- MIR5-g5 S5-R46 accepts only the exact source-coordinate metadata attribution:
  515 rows,415 complete hash changes,100 unchanged,0 unrelated differences and
  0 accepted c0b2 baseline mismatches. The complete record and all per-row hashes
  are in mir5-coordinate-classification.md and mir5-coordinate-hashes.json.
  Baseline TRX2f8f6b005d3544609df73fef96c52803 and candidate74f893a39147447cb90dbeba39fc7a37
  each preserve the original controlling0/1 failure. No golden changed.
- The first baseline attempt TRX849234eceab74c98ba43fe83e3eae832 captured515 but
  is INVALID: tracked API-proposal docs changed during the test. The harness
  rejected evidence. Entire attempt preserved in .buk/perf/mir5-g5-classification-invalid-doc-edit.
  Frozen replacement and candidate changed no tracked content during execution;
  both restored exact clean source/hooks. Source/test/assembly/image provenance
  and complete rank/field comparison remain in .buk/perf/mir5-g5-classification.
- Restored frozen guard owning neighbors:733 executed,732pass/1fail/0skip,
  TRXba8c3941425c4638be831abd66539b3e,121.8s. Sole failure is QueryTests' fresh
  candidate comparator using an unretained cold executor against retained
  WithCandidate. Under R31, only the cold oracle now uses a newly empty retained
  executor, with initial entries/hits0, all4 MIR functions freshly lowered,
  demanded bodies=bound bodies and body replays0. Every original complete
  fingerprint/work/native/capacity/retry/revert/diagnostic assertion remains.
- Query92/BodyReplay13/actual-oneShot1 pass106/106, no skips, TRX258ca3ac5084407f9734c2312e4bacbf,
 89.8s. Final extra explicit initial-hit/demanded=bound assertions pass1/1,
  TRX3b2576ad5eb3456a9376e7b523c2989d,8.6s. The valid original732 results are
  preserved; no compiler change followed the mode-oracle failure. Logs and class
  censuses are .buk/perf/mir5-g5-guard-neighbors* and -fresh-query-oracle*.
- S5-R39/R41 approve the shared immutable catalog API; R48 approves optional
  declaration observations on the existing typed walkers. R40/R43 settle the
  iterative flight continuation/disposal boundary. R47 orders rotation at this
  complete classification checkpoint before any catalog/walker production source.
  The successor owns that complete implementation/proof, then MIR products and
  substitution. No new dormant owner, total-reuse, READY or BUDGET rebase claim.
- Final frozen g5 owning check PASS: truth, format, verified Release build,
  architecture33/33 (TRX7e10b6a61b1148629453434069a9a18a),10locks,scalars,diff.
  Log .buk/perf/mir5-g5-final-check.log. All final compiler/test inputs match
  this checked candidate; subsequent edits only record results in documents.
  Source/test capture hooks are restored; no owned compiler/host/test process
  remains. Native sample2026-10-12T21:56:48Z=271379/window354350, no compaction.
  S5-R47 rotation is ordered before the shared catalog source. No READY,
  full-member, corpus/sample/strict numeric/M5/host/jobs/S3/rebase clearance.
- MIR5-g6 took sole ownership at clean004413da. The shared catalog freezes typed
  forward/reverse indexes on the caller via the existing semantic key walker and
  LayerScope.Speculate. Workers read immutable maps; duplicate/reverse claims
  refuse. Body slots carry actual declaration roles, and complete product-local
  reference receipts include BodyReuse endpoint pairs. R54 referenceFingerprint
  binds those references; consuming phase fingerprints/read/current/admission
  integration remains open. No MIR hit, work replay or whole-member claim.
- Initial catalog focus passes14/14, zero skips, TRX3f74f370025e4139a567b99b87c1ebfc,
  test wall6.3s. Full project rebuild and R2R preparation pass with0warnings/errors.
  Raw log .buk/perf/mir5-g6-catalog-focus-03.log. Earlier format/build01 parse,
  build02 type inference, focus01 coordinate-record annotation and focus02
  namespace union-case collision failures are preserved; those were build
  failures with no executed test clearance. Role unions now require qualification.
- Existing guarded coordinate construction moved verbatim from HirLowering into
  BodyReuse.coordinates; both lowering and prepareBound delegate. No second
  span/position owner or ordinary preparation was added. Shared source descriptors
  are privately frozen once per shared table; unsupported endpoints refuse.

- Expanded actual generic/closure/defer/pattern/template and callee/member-slot
  collision focus passes17/17, zero skips, TRX59f03709205e48d297aadd037bb9de82,
  .buk/perf/mir5-g6-catalog-focus-04.log. Actual bound and raw-HIR bodies
  normalize/recommit exactly; normal HIR verifier admits the fresh program.
  Demanded HIR conformance metadata without its admitted origin refuses as
  UnsupportedOwner. No transported conformance key or guessed owner was added.
  Full declaration-role observation coverage is added to the existing typed
  HIR walker fixture; its owning run and final check are next.

- Frozen shared-catalog owning selection executed544, passed543/failed1/skip0,
  TRXc4307774c1b24c998bc65d4ad8acd07b, wall116.9s, default heavy wrapper.
  All17 catalog and all7 HIR-walker facts (including all16 local definition
  roles and Use/Defer cleanup roles) passed. Actual class census is
  .buk/perf/mir5-g6-catalog-neighbor-classes.json. Sole failure was the exact
  semanticDecisionAdmissions census: the new builtin key observation site
  lacked its inventory admission. Added its precise existing-owner rationale
  to compiler-primitives.json; the gate is unchanged. Original543 results stand;
  a focused inventory/new-failure/associated-scalar requalification follows.
  The filter StdKeyParityTests matched no class and established no Std key
  evidence; corrected to the actual FunctionKeyParityTests for the next run.

- Inventory/actual Std key/new declaration-leaf requalification passes69/69,
  zero skips, TRX0675bf09f4a248bbbc2fa3eca5e29aed, test wall49.7s. Actual classes:
  catalog19, HIRwalk7, primitiveInventory18, FunctionKeyParity20, MIRtyped5.
  Source implementation unchanged since the preceding owning run; the exact
  inventory admission and two additional test facts account for this delta.
  The gate preserves deny-by-default matching; no verifier/golden weakened.
  Log .buk/perf/mir5-g6-catalog-requalification-01.log; actual class census
  .buk/perf/mir5-g6-catalog-requalification-classes.json. The original543 passing
  owning results and failed544 attempt remain recorded, not relabeled green.

- First frozen catalog check PASS: truth/format/verified Release reuse/architecture33
  (TRXa7700afa11c94ca890c8f6851f0cb1b9),10locks/scalars/diff. Log
  .buk/perf/mir5-g6-catalog-check-01.log. R56 then orders fresh private grants/
  strict Production numeric, complete records/finalcheck/clean source seam push
  and rotation before the next MIR product/slice/substitution mechanism.

- R56 fresh private grants/strict Production numeric PASS after the current
  compiler rebuild, default heavy wrapper, verification variables absent:
 39sources/0violations/compliant,true mirWork5344379/distinct1019595 exact.
  Private stores/keys .buk/perf/mir5-g6-private-numeric;20libpackages prepared,
  one grant pass. Raw report .buk/perf/mir5-g6-production-numeric.json,
  SHA2568a5cd5456e99d40384af1142dc63005e539f4e957989eaa92bda7679759a57f2;
  log .buk/perf/mir5-g6-grants-numeric-01.log. HIR-IDENTITY-CATALOG1 records
  R39/R41/R48/R54 at the existing decision owner. All code/tests were frozen
  through harness/wrapper completion; record edits follow completed runs.
- Exact native2026-10-12T22:52:18.670Z input294333+output3224=297557 of354350,
  including cached input, no compaction. R56 orders final records/check/clean
  push and <=250-line handoff before any next MIR source. Shared catalog
  consumers receive only root-authorized exact source; no member READY.

- Final frozen R56 check PASS: truth/format/verified Release reuse/architecture33,
  TRX58568e3cc8a643feb50b198b91a95ed4,10locks/scalars/diff; log
  .buk/perf/mir5-g6-final-check.log. All final compiler/test inputs match this
  check and the prior valid owning/requalification evidence. Subsequent tracked
  edits only record completed results; truth reruns before the clean checkpoint.
  Shared-source seam is complete for coordinator-controlled consumption. Actual
  MIR products/read slices/recommit/sharing/admission/substitution and T5.3, the
  remaining packet prices/tests and whole-member READY remain open. No rebase,
  source-golden refresh, full suite/S3/PR/publication was performed.

- INT-1 (integration defect, S5-R109; g7): FIXED at bc6b37d2b. Root cause:
  a physical compile outside an aggregate session checks cancellation only
  (CompilationHost.checkMirWork/checkVerifyWork), so serial execution charges
  no mir-work into Statistics().RequestWork; MirWork.workerWork nevertheless
  recorded one mir-work/verify-work unit per check into each worker's
  QueryWorkRecorder, and the caller's canonical replay accumulated them — a
  fresh measured-session build therefore reported {inference-work: 2} at
  jobs1 but {inference-work: 2, mir-work: 3772} at jobs8. Fix at the
  accounting owner: MirWork.ChargesWork states whether the unit checks charge
  at all (true for ofExecutor/unmetered; DriverWork.ofCompilation binds it to
  BoundAggregateWork, the same condition the serial checks read), and a
  worker records a unit exactly when the serial check charges one. Serial
  charges unchanged; MirVerificationSpeculation.Charges=[] is a placeholder
  overwritten from the speculation outcome at merge and is sound.
  Repro/regression: LibraryCompilationMemoTests INT-1 measured-session fact
  (jobs1 vs jobs8 RequestWork equality; failed before at TRX5a4dfe96 with the
  exact integrated values) plus MirWorkTests INT-1 cancellation-only fact
  (mapCanonical + speculation at jobs1/2/8 charge nothing). Evidence:
  INT-1 facts 2/2 TRXda3dac31; MirWork+MirQueryFamily 46/46 TRXa5dc2e6c;
  corpus shard0 300/300 TRX6da5ba93; fresh private grants + strict
  Production numeric compliant, 39 sources/0 violations, mirWork5344379
  exact (corrected citation, REVMIR-r3 F1: the cited int1-production-numeric.json was never
  persisted; the controlling evidence is REVMIR-r3's independent strict jobs8 run, mirWork
  5,344,379, report mir-claude-r3.md, plus INT's combined-tree Step 3.6 numeric run recorded in
  the integration record); check PASS
  (architecture34 TRX5d76ee26). The 10 LibraryCompilationMemoTests and 2
  CompilationDriverTests failures under R75's unconditional native-authority
  refusal are base-identical at c2087fac (TRX676eb5ca, TRXb8ff6001 in a
  scratch worktree, removed) and are not INT-1 regressions.

## INT-2: host 50k private-edit MirLowered regression (S5-R115)

Writer MIR-INT2-C1, branch `slice/perf-parallel-001-mir-int2` from `e84bca6c0`.

- **Root cause.** The retained `MirLowered` input bound the complete lowering environment
  (types, applications, fields, cases, function passing incl. imported Std functions, interface
  methods, runtime-host roles) by capturing `(body, numbering, environment)` together, once per
  body. Every one of the 5,012 retained bodies re-walked, re-normalized and SHA-256-hashed the
  whole environment: O(bodies x environment), ~102 GB allocated inside `sf-mir-lower`. It is
  not the refusal path: the same cost appears on the host cold build (`sf-mir-lower` 151.6 s,
  6 calls) and on hits. The CLI route was unaffected (`families.Retained` false, no capture).
- **The 35 refusals** are stable, correct preparation refusals (`InvalidSource`): imported Std
  generic instantiations without source coordinates (conformance members Display/Compare/
  Equals/Hash, WriteFormat, GetDisjointMut, Padding), diagnosed with a temporary, uncommitted
  probe on a host 1k row. They are MIR-LOWERED-TRANSPORT1's "unsupported source origins still
  refuse"; each costs one fresh lowering of that function (unchanged by INT-2).
- **Fix (owner: HirIdentityCatalog + MirLowering).** `HirIdentityCatalog.captureShared` captures
  a body-independent read set once per lowering (catalog domains only; local/cleanup/range
  refuse). `captureWithin` captures a body read together with it: when each catalog-domain
  reference of the body is a shared reference, or the shared capture has none in that domain,
  the joint dense ranks equal the shared (resp. own) ranks, so the body's normalized value is
  exactly the one `capture` gives the pair, and the shared part enters only through its
  fingerprint (`buk.hir.references.joint.v1`, `buk.mir.lowered.input.joint.v1`). Otherwise it
  returns None and MirLowering captures the pair jointly (old `v1` key). A shared refusal is
  every joint capture's refusal (the environment names no local/cleanup/range), so the refusal
  set is unchanged. The key still binds the complete environment; no verifier, admission,
  budget or work changes. Counter `mir-lowered-environment-captures` (retained route only).
- **Regression.** `retained MirLowered captures the lowering environment once per lowering not
  per body` (MirLoweredIdentityProductTests): 9-body program, one-body edit relowers 1, equal
  work to a clean compile, environment change relowers all, one capture per lowering. Failed
  before the fix with the counter applied to the base path (Expected 1, Actual 9; TRX
  `.buk/test-results/fe82284c0f4842c6a8925267f70b3a7c`). Catalog fact `shared capture gives each
  body the ranks of capturing it with the shared reads` (HirIdentityCatalogTests): covered and
  own-ranked domains equal the joint capture's normalized body, the shared fingerprint
  discriminates, an uncovered body declines. Both pass at fa4772c00 (TRX
  `.buk/test-results/41a1847adaa144db8c924c35c161d908`, 2/2).
- **Focused proof** at fa4772c00: MirQueryFamily, MirLoweredIdentityProduct, MirWork,
  HirIdentityCatalog, MirIdentity, NativePartition, LibraryCompilationMemo, CompilationDriver and
  `Slice=architecture`: 349/349 (TRX `.buk/test-results/c2bc1a7f4aed4fe6ad63db2f1ba23131`).
- **Host 50k row** (`scale -Workloads scale[,bsum] -Sizes 50000 -Repeat 1 -SkipRust -ViaHost
  -OrdinaryBuilds`, heavy wrapper, indicative N=2 edits per width, machine shared with other
  sessions' heavy slot):

  | Tree | jobs | edit wall s | sf-mir-lower s | lowered / refused / env captures |
  | --- | ---: | --- | --- | --- |
  | base e84bca6c0 | 1 | 139.0, 166.7 | 117.2, 138.7 | 36 / 35 / - |
  | fa4772c00 | 1 | 30.4, 29.8 | 2.35, 2.42 | 36 / 35 / 1 |
  | fa4772c00 | 8 | 30.7, 30.7 | 2.49, 2.43 | 36 / 35 / 1 |

  Outputs, hashes, checks and cache events identical across jobs 1/8 and to INT's base run
  (only the new counter differs); the sole jobs counter difference (`bodies-bound` 1 vs 1035)
  is pre-existing on base and routed as INT-3 (S5-R116). Evidence `.buk/int2/base-host-jobs1`,
  `fix-host-jobs1`, `fix-host-jobs8`.
- **Attribution vs GT4** (fixed jobs1 edit r1, exclusive ms; GT4 `perf-identity-001/.buk/int/
  g6-viahost` medians N=5, wall median 20.2 s, gate 18.1 s): five MIR spans 6,390 vs 6,200
  (lower 2,419 vs 1,774, instantiate 2,837 vs 3,239, specialize 281 vs 324, primitive 764 vs
  739, codegen-ready 87 vs 131); front end (parse+bind+HIR lower/verify) 2,957 vs 2,364
  (`sf-hir-lower` 931 vs 332, 398 HirLowered refusals); `llvm-emit` 8,048 vs 9,754;
  `executable-store-publish` 6,966 vs 7; dependency route (`compile-dependencies` inclusive,
  library-cache-hit 1,434 + key 495) 2,663 vs 10; link 244 vs 70. The remaining ~10-12 s are
  non-MIR: executable store publish (+7.0 s) and the library-memo dependency route (+2.7 s),
  HIR lower (+0.6 s). MIR's +0.65 s in `sf-mir-lower` is the retained transport per hit
  (scope, joint capture, recommit) plus 35 refused fresh lowerings; a memo of the double
  `restore` per product showed no measurable change (N=4, 2.27-2.53 s) and was not kept.
- **PerfParity** at fa4772c00: 21/448 pass, 427 fail (TRX `.buk/test-results/6d2effef19c046428fb95ed1b6d07bda`);
  the failed-name multiset and every failure message (paths normalized) equal INT's pre-INT-2
  PerfParity TRX `7efe5b8e8cab49a7a87d65e10a9a2014` (integration tree 276567d55; no PerfParity
  run exists at e84bca6c0). Strict numeric, `check`, corpus and IncrementalParity were skipped
  under S5-R119 (INT runs them once on the merged tree).
