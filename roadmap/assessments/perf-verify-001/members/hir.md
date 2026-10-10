# PERF-VERIFY-001 member HIR: completion matrix

Member HIR of the Sprint 3 integration wave of
[PERF-VERIFY-001](../../../slices/PERF-VERIFY-001.md): T3.9, then T3.10 (priced
after T3.9), on branch `slice/perf-verify-001-hir`, base `efbff990`. Rulings:
plan §10.1/§10.4 and the coordinator journal (R1, R8, R11, R15). Numbers are
task evidence on a shared machine (seven writers on one host), labelled
indicative; sprint gates are measured by the coordinator.

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`,
`killed`, `skipped-ruling`, `dependency(<member>)`,
`integration-only(<what>)`, `out-of-scope(<reason>, <spec>)`.

## Design note (Phase A, before GO)

### What re-solves today (base `efbff990`)

- `HirCallContracts.analyzeCalls` builds the call graph of every body and
  application (`summaryDependencies`, which calls `effectiveBody` on every
  call target only to test that it exists) and runs seven greatest-fixpoint
  solves over all of them: infallible, non-blocking, exit-safe
  (no-panic/no-trap/both) and effect-safe (pure/noalloc). Every evaluation
  re-substitutes an application's template header (`effectiveBodyWithFacts`,
  not memoized) and rebuilds its partial-application closures.
- The four walkers (`infallibleBodyCoreWithFacts`, `bodyExitSafeCoreWithFacts`,
  `bodyNonBlockingCoreWithFacts`, `effectBodySafeCoreWithFacts`) mirror the
  binder's `FunctionSummaries` walkers (`infallibleCore`, `bodyExitSafeCore`,
  `effectSafeCore`; non-blocking is published as `Blocking`), which already
  solved the same summaries before HIR existed.
- The binder publishes `Pure`, `NoAlloc`, `NonBlocking`, `Effects`/`Blocking`
  on every finalized function (`FunctionSummaries.finalizeFunction`), but not
  infallibility nor the no-panic/no-trap exits, so HIR cannot check those
  today; it re-solves them.
- Two Panic-edge classifications (VERIFY-CONSOLIDATE-001 item 4): the binder's
  MP1 check reads `FunctionSummaries.bodyExitSafe state true false`, HIR046
  re-solves `HirCallContracts.bodyExitSafeWithFacts true false`.
- Effects (`bodyEffectFactsWithFacts`) already read callees' published facts,
  but still call `effectiveBody` on each callee (a template substitution) only
  to read its header.

### Consumers of the summaries (each is a decision: `false` rejects)

HIR051 effect ceilings (`HirVerification`, `body.Pure/NoAlloc/NonBlocking`
claims); interface/conformance slot ceilings (`analyzeCalls`
`invalidInterfaceMetadata`, `method'.NoAlloc/NonBlocking/NoPanic/NoTrap`);
function-address and closed-thunk callable ceilings
(`HirExpressionVerification`, `not contract.X || ...`); the cleanup-action
predicate (`cleanupActionSafe`: defer targets, `@cleanup` bodies, SmallList
discharge targets); `drainBodySafe`; the From-conversion selection
(`selectedConversionWithFacts`, made lazy behind `selected`); HIR046 Panic
edges (`ownershipExpressionWithFacts`, made lazy behind `liveMustDrop`).

### Target design

1. **Published claims (binder, one owner).** `BoundFunction` and `HirBody`
   gain `Infallible`, `NoPanic`, `NoTrap`; `FunctionSummaries.finalizeFunction`
   publishes them from the caches it already solved (`infallible`,
   `bodyExitSafe true false`, `bodyExitSafe false true`), like `NoAlloc`
   (`declared || solved`). `HirLowering.lowerBody` copies them. Capsule
   (imported generic) bodies take them from the projected template contract
   (`FailureType.IsNone`, `not MayPanic`, `not MayTrap`), exactly the facts the
   importing binder's `importedSummary` reads. No `.bki`, MIR or object byte
   changes (projection reads MIR's panic set, not these fields).
2. **One local rule per summary, two drivers.** The four HIR walkers become
   top-level walkers over one body parameterized by a callee predicate
   (`callee: FunctionId -> bool`); the 22-tuple `*WithFacts` wrappers are
   deleted. Claims driver (Production): the callee predicate reads the
   callee's published claim. Solver driver (Paranoid/Shadow only): the same
   walkers inside today's worklist fixpoint (the comparator). No duplicated
   local rule.
3. **Checked claims (`HirContractClaims`, new top-level helpers).** The answer
   for (contract, function) = published claim AND the body's local walk under
   callee claims AND every relied-on callee's answer: a greatest fixpoint over
   the claimed subgraph, resolved on demand in regions (iterative DFS collecting
   relied-on callees, then backward failure propagation; no recursion depth, no
   repeated evaluation). Applications resolve to their template's body (same
   statements, same claims) with no substitution; imported functions, interface
   slots and callable contracts answer their declared contract, as the walkers
   do today. A body is walked at most once per contract.
4. **Soundness.** A claim that holds is a post-fixpoint of the HIR local rule,
   so it is contained in the greatest fixpoint the solver computes: the claims
   route never accepts what the solver rejects. It can only be stricter where a
   published claim under-approximates HIR's own solution (claim false, solver
   true); on binder-produced HIR the binder has already enforced the same
   claim at every such decision (SEM309, SEM170/MP1, cleanup-action checks),
   so this is a forged-input or mirror-drift case, which Paranoid reports.
5. **One Panic-edge classification.** HIR046 reads the callee's published
   `NoPanic` (checked), i.e. the binder's `bodyExitSafe true false` decision;
   primitives keep the shared `PrimitiveEffect` table; interface slots and
   callables keep their declared `NoPanic`.
6. **R11 parameter.** `HirVerification.verify/verifyLibrary` take a small DU
   `HirContractCheck` = `PublishedClaims` (Production) | `ResolvedComparison`
   (Paranoid: the solver also runs; every oracle query whose claim answer
   differs from the solver's is an invariant violation, reported as a new
   `HIR088 published call contract disagrees with its re-solved summary`) |
   `ResolvedReport of (HirContractDifference -> unit)` (Shadow: same
   comparison, each difference reported, Production's outcome kept). All
   queries are made only where their answer decides an outcome, so a
   difference is never an irrelevant one. Buk.Compiler call sites pass
   `PublishedClaims`; the integration writer maps `VerificationPolicy`.
7. **Deleted from Production:** the seven solves, `summaryDependencies`, the
   four `*Cache` fields of `HirCallFacts`/`HirBodyVerificationContext`, the
   `*WithFacts` summary wrappers and their per-call closures, and the
   `effectiveBody` substitutions made only to read a header or test existence.

### Tests (planned)

- Forged HIR (both parameter values): (a) MustDrop Take parameter across a
  call whose callee's forged body panics while its claim stays `NoPanic`
  → HIR046 (VERIFY-CONSOLIDATE-001 item 4); (b) a forged over-claim (a body
  claims `NoAlloc`/`NoPanic`/`Infallible` but calls a callee whose claim is
  false) → rejected with today's ID; (c) exact claims pass; (d) a forged
  under-claim (claim false where the solver says true) → Production rejects at
  the decision, Paranoid reports HIR088.
- Region resolution: a recursive cycle of claimed bodies passes; one failing
  member fails every dependent; deep call chain (10k) without stack growth.
- Parity: claims route vs solver over the corpus (uncommitted instrumentation
  run with `ResolvedComparison` at the call sites: zero HIR088), the whole
  corpus, HIR/hostile suites, borrow-matrix sample, dogfood builds.
- Pricing: `sf-hir-verify` at 50k (one-shot CLI, `BUK_HOST=0`, A/B N ≥ 5
  interleaved, medians/ranges) and its allocation, parent vs task commit.

### Risks

- Binder/HIR mirror drift (for example HIR walks closed-thunk captures, the
  binder does not) can make a published claim weaker than HIR's solution; the
  Paranoid comparison over the corpus finds every queried case before READY.
- Some HIR bodies may be built outside `finalizeFunction` (synthetic or
  completion-generated bodies): their claims would default to `false`. Found
  by the same comparison; fixed at the publisher.
- Fewer `effectiveBody` substitutions mean fewer calls into the substitution
  state (`HirSubstitutionState.Failures`, constant budget): in an already
  failing program the joined failure text could lose duplicates. Checked
  against the HIR014 and budget tests; KILL T3.9 applies to any acceptance or
  first-problem change.

### T3.10 plan (after T3.9 lands on the branch)

Allocation-tick attribution of `sf-hir-verify` at 50k (dotnet-trace +
`traceanalyze`, as FRONT rows 9.5/9.6/9.F), then cut the largest remaining
owners at their mechanism: memoized conformance selection per body and type
key (`HirTypes.selectExactConformanceIn`/`matchConformance`), ownership
statement state without per-statement copies, the ownership per-expression
prologue built once per body (like T1.9's `HirExpressionBodyFacts`), and the
remaining `effectiveBody` substitutions (memoized per function) if they
attribute. Each cut names the bytes it removes; KILL per cut.

## T3.9 HIR call contracts: check published claims

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| 9.1 | Binder publishes `Infallible`, `NoPanic`, `NoTrap`; HIR carries them (local, template, capsule bodies) | done | 48d94284: SemanticModel.BoundFunction, FunctionSummaries.finalizeFunction, HirModel.HirBody, HirLowering, ImportedDeclarations (capsule: FailureType.IsNone, not MayPanic, not MayTrap); no under-claim in the Paranoid runs of 9.13 | |
| 9.2 | One local rule per summary, walkers take a callee predicate; `*WithFacts` wrappers deleted | done | 48d94284: `HirCallSummaries.{infallible,exitSafe,nonBlocking,effectSafe}Walk`; infallible/exit/nonblocking/effect `*WithFacts`, drainBodySafe, cleanupActionSafe deleted from HirCallContracts | |
| 9.3 | Claims checked in one pass per body and contract (region resolution, no substitution) | done | 48d94284: `resolveRegion` (iterative DFS + backward failure propagation), `target` reads template body without substitution; HirCallSummaryTests recursive-cycle fact; timing 9.15 | |
| 9.4 | Consumers read the checked claims (HIR051, slot ceilings, callable ceilings, cleanup action, drain, conversion, HIR046) | done | 48d94284: all consumers query `HirCallSummaryOracle`; HirCallSummaryTests 7/7 (TRX .buk/test-results/f5ae…/…22_08_14 rerun 7/7 after fixes) | |
| 9.5 | One Panic-edge classification shared by binder facts and HIR046 (VERIFY-CONSOLIDATE-001 item 4) | done | 48d94284: HIR046 `mayPanic ()` reads the callee's checked published NoPanic (binder bodyExitSafe true false); VERIFY-CONSOLIDATE-001 item 4 note | MirCallContracts still re-solves (out of T3.9) |
| 9.6 | Re-solving routes deleted from Production; solver kept only as the Paranoid/Shadow comparator (R11 DU) | done | 48d94284: `HirContractCheck` (R11/R30); 5 Buk.Compiler sites pass PublishedClaims; `Hir.verify` facade = ResolvedComparison; architecture fact passes | |
| 9.7 | `effectiveBody` no longer substitutes to read a header or to test that a target exists | done | 48d94284: summaryDependencies deleted; effect facts read headers via `HirCallSummaries.target` | HIR014 joined text (R30 risk): ruling R37 (accepted, no code change). Evidence: probe build logging every non-empty `HirSubstitutionState.Failures` (uncommitted, reverted): Paranoid corpus 4746/4746 with 0 programs carrying substitution failures; Slice=semantics/HIR 1541/1541 with no HIR014 join reached (one program had a failure but was rejected earlier by another check). Acceptance unchanged; the deleted substitutions repeated application headers that `analyzeCalls`' `dispositionBodies` still substitutes once, so only duplicate-line multiplicity/order of that internal text could differ, on forged or inconsistent HIR only |
| 9.8 | Test: forged MustDrop Take parameter across a Panic edge → HIR046, both parameter values | done | HirCallSummaryTests "a MustDrop Take parameter across a forged Panic edge…" passed | |
| 9.9 | Test: forged over-claim rejected (claim does not cover callee facts); exact claim passes; both values | done | HirCallSummaryTests: exact claims, over-claim on callee claim, over-claim on own facts, recursive cycle passed | |
| 9.10 | Test: forged under-claim → Production rejects at the decision, Paranoid HIR088 | done | HirCallSummaryTests "an under-claim…" passed (Shadow returns the same differences as data) | |
| 9.11 | Invariant: same acceptance and diagnostics (IDs, positions, order; HIR046 included): whole corpus | done | `test -Filter "Category=Corpus"` at 48d94284: 4746/4746 passed (TRX .buk/test-results/080ec37d…/k3nig_NULLPTRXDE_2026-10-10_22_14_42) | Production route |
| 9.12 | Invariant: HIR verifier and hostile suites pass under both parameter values | done | `Slice=semantics\|Category=HIR\|Category=HirVerifier\|Category=HirContracts` 1541/1541 under the Paranoid probe build (5 sites ResolvedComparison; TRX 87c8e58c…/22_34_25); tests calling `Hir.verify` run ResolvedComparison by construction; HirCallSummaryTests cover PublishedClaims, ResolvedComparison and ResolvedReport | Production value: corpus 9.11 and 252/252 selection R.1 |
| 9.13 | Invariant: claims route equals the solver on every queried decision over the corpus (Paranoid run, zero HIR088) | done | uncommitted Paranoid build (the 5 Buk.Compiler sites -> `ResolvedComparison`, probe logging every difference; reverted with `git checkout`): corpus 4746/4746 (TRX e890e4b8…/22_27_14), borrow-matrix sample 4/4 (TRX 449d9f96…/22_43_22), `grants` over lib (20 packages) and dogfood Rift/Weave/bsum builds PASS, semantics/HIR 1541/1541: 0 differences except the forged under-claim test's own (2 entries: Paranoid and Shadow, expected) | zero differences means Production's outcome equals Paranoid's on all of these |
| 9.14 | Borrow-matrix sample and dogfood builds unchanged | done | under the Paranoid build with 0 differences (so Production identical): borrow-matrix sample 4/4 passed; `grants -Manifest` dogfood/Rift, dogfood/Weave, dogfood/bsum PASS (each builds the program) | |
| 9.15 | Acceptance: `sf-hir-verify` at 50k falls ≥ 10% against Sprint 2 (indicative, A/B N ≥ 5) | done | `scale -Workloads scale -Sizes 50000 -Repeat 5 -SkipRust -SkipBsum -BaselineCompiler <efbff990 bukc-host>` (one-shot, interleaved, shared machine, `.buk/perf/scale-t3-9/results.json`), commit a63efcce: sf-hir-verify edit (1 call) median 1,995 ms (1,745–2,077) → 1,744 ms (1,236–2,015), −12.6%; cold (6 calls) 1,666 (1,343–1,886) → 1,357 (1,229–1,496), −18.5%. Allocation (deterministic): edit 1,348.7 → 1,192.8 MB (−11.6%), cold 1,442.8 → 1,273.1 MB (−11.8%) | indicative; ranges overlap on a loaded machine |
| 9.16 | mirWork unchanged (numeric policy, base 6,983,797) | done | `numeric-policy -Strict -Output .buk/perf/np-t3-9.json` at a63efcce: mirWork 6,983,797, 0 violations (base 6,983,797) | HIR change, MIR untouched |
| 9.17 | KILL check: no claim needs re-solving in Production | done | 9.13: zero under-claims over corpus, borrow-matrix sample, Std and dogfood; every Production consumer reads checked claims | no claim kept re-solved |
| 9.18 | Docs/status: `status/compiler-architecture.json` rows, VERIFY-CONSOLIDATE-001 item 4 closure note | done | 48d94284 (architecture row for HirCallSummaries.fs), 15fb6796 (compiler/hir.md HIR088 and claim checking; VERIFY-CONSOLIDATE-001 item 4 note) | |
| 9.19 | Integration: map `VerificationPolicy` to `HirContractCheck` at the call sites | integration-only(R11 mapping) | | |

## T3.10 HIR verification allocation (priced)

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| 10.1 | Re-attribute `sf-hir-verify` allocation at 50k with T3.9 landed | done | allocation-tick trace (dotnet-trace `Microsoft-Windows-DotNETRuntime:0x1:5`, one cold one-shot `bukc-host measure native` of the 50k scale program, throwaway analyser under the scratchpad, stacks under `HirVerification.`) at a63efcce: 1,302.6 MiB sampled (phase 1,273.1 MB): ownership `verifyBody` 504 (statement sequences 186, expression verifier 122, required owners 87), `checkExecution` 247 (execution equations 155, conformance selection 92), `analyzeCalls` 222 (conformance metadata → `HirTypes.prerequisitesSatisfied` → `TypeNormalization` prove/matchHead 143), `matchConformance` 182 inclusive (154 self: a parameter set per candidate), `prepareTypes` 110, `FfiBinding.tryScalar` 43 (a fresh table per call), Span `Next` view scan 80 | the Sprint 1 owners shifted: T3.9 removed the summary solves; analyzeCalls' remaining cost is the metadata proof |
| 10.2 | Cut: memoized conformance selection per body and type key | done (as pre-check; memo killed) | edbbce8e: `matchConformance` rejects on interface and arity before building the candidate's parameter set: `matchConformance@568` 181.7 → 59.3 MiB (−122.4). A request-scoped selection memo keyed by (available, subject, interface, arguments) in `checkExecution` was built and measured: 0 MiB saved (keys do not recur at 50k), so it was removed (failed hypothesis kept here) | exact: a mismatched interface returned `None` before too |
| 10.3 | Cut: ownership statement state without per-statement copies | done | edbbce8e: statement sequences read the per-body `HirOwnershipBody` (10.4) instead of rebuilding predicates, borrowed owners and the condition verifier per sequence; `verifyOwnershipStatements` 185.9 → 69.1 MiB (−116.8, with 10.4) | the per-statement `locals`/`available` values are the verifier's state, kept |
| 10.4 | Cut: ownership per-expression prologue built once per body | done | edbbce8e: `HirOwnershipBody` (predicates, consumes-complete-owner, captured failure, borrowed owners, capsule flag, write-token classifier, condition verifier) built once per body in `verifyBody`; exit/MustDrop sets and escaping captured owners built only on the branches that read them. `ownershipExpressionCoreWithFacts` self 46.4 + `borrowClassifier` 36.5 MiB → 19.4 MiB self, classifier once per body | exact: same pure functions, same evaluation results |
| 10.5 | Each cut names the bytes it removes | done | cold trace MiB (sampled, t3.9 → edbbce8e): conformance pre-check −122.4; ownership per-body facts −112 net (statements −116.8, `ownershipBody` +65.2 now holds the borrowed-owner facts formerly under required owners 86.6 → 26.0); Span/MutableSpan `Next` view index (first `HirView`/`HirMutView` per payload in TypeId order, `HirTypes.firstViewByPayload`, built once in the context) −56 (expression verifier 122.1 → 65.7); `FfiBinding.tryScalar` as an allocation-free chain in table order (R47) −36.1 → 0; total 1,302.6 → 988.7 MiB. Not kept: execution-dependency memo per template body (−2 MiB), selection memo (0) | |
| 10.6 | Invariant: identical HIR results, first problems, diagnostics; hostile HIR rejected | done | at edbbce8e: corpus 4746/4746 (TRX 4bf30154…/00_27_27); `Slice=semantics\|Category=HIR\|HirVerifier\|HirContracts` + PerfParity/InterfaceRequest/NativeOutputParity/`Slice=architecture`/FactProducerGate/PrimitiveInventory/`~Ffi` 1957/1957 (TRX e494c0ca…/00_24_56); borrow-matrix sample and dogfood: see 10.9 | |
| 10.7 | Acceptance: allocation at 50k falls ≥ 40% against 1,349 MB (A/B N ≥ 5, within 1 MB) | measured-short | `scale -Workloads scale -Sizes 50000 -Repeat 5 -SkipRust -SkipBsum -BaselineCompiler <efbff990 bukc-host>` (one-shot, interleaved, `.buk/perf/scale-t3-10/results.json`), edbbce8e: sf-hir-verify allocation edit 1,348.4 (1,347.1–1,349.0) → 939.9 MB (939.0–940.2), −30.3% against 1,349 (T3.10 alone vs T3.9 1,192.8: −21.2%); cold 1,442.8 → 986.5 MB (−31.6%); leaf-hir-lower-verify 101.5 → 53.1 MB. Time (indicative): edit 1,996 ms (1,837–3,304) → 1,300 (1,270–2,085), cold 1,401 → 1,278 | remainder owner: `TypeNormalization` prove/matchHead under `HirTypes.prerequisitesSatisfied` (analyzeCalls conformance metadata: a same-interface rule scan per prerequisite, O(rules²), with budget/MatchWork charging) 143.4 MiB ≈ 150 MB, which alone would reach ≈ 790 MB (−41%); left in place and carried to PERF-IDENTITY-001 as a priced task (R47). Smaller owners: `checkApplications` 69, execution dependencies 67 (body walks shared by four walkers ≈ 61), `indexNormalized` 42, `checkTransfers` 42 |
| 10.8 | KILL check per cut | done | no cut changed an outcome, first problem or diagnostic (10.6); two non-attributing variants removed (10.5) | |
| 10.9 | Borrow-matrix sample, dogfood builds, mirWork at the T3.10 commit | done | edbbce8e (tree unchanged since, docs only): borrow-matrix sample 4/4 (TRX a6d11798…/01_25_10; rerun with evidence after a matrix edit voided the first run's evidence, which had also passed 4/4); `grants -Manifest` dogfood Rift/Weave/bsum PASS; `numeric-policy -Strict -Output .buk/perf/np-t3-10.json` mirWork 6,983,797, 0 violations (= base) | |

## READY evidence

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| R.1 | `Slice=architecture`, FactProducerGate, primitive inventory, PerfParity | done | at edbbce8e within the 1957/1957 selection of 10.6 (also 252/252 at a63efcce) | |
| R.2 | Whole corpus (`Category=Corpus`) | done | edbbce8e 4746/4746 (TRX 4bf30154…/00_27_27); 48d94284 4746/4746; Paranoid build 4746/4746 (9.13) | |
| R.3 | `pwsh ./tools/buk.ps1 check` | done | PASS at cb3c8b7b (truth, links, format -Check, build, architecture gate, locks, scalars, diff-check) and at this commit | |

## Early review r1 fixes (report `hir-r1.md`: CLEAR, one P2, three P3)

| Row | Finding | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| F1 | P2: HIR046 under-claim case of the Panic-edge fact | done | HirCallSummaryTests "an under-claimed NoPanic is a Panic edge in Production and HIR088 in the comparison": Probe's `NoPanic = false`, body unchanged → `HIR046 MustDrop owner escapes a Panic edge` (PublishedClaims), HIR088 with difference (`Main.Probe`, `no_panic`, claimed false, solved true) (ResolvedComparison). Fails before: with `mayPanic ()` temporarily classifying the callee's own body (uncommitted, reverted), the fact failed at the HIR046 assertion (forged HIR admitted) | |
| F2 | P3: dead `HirCallContracts.tryImportedFunctionWithFacts` | done | deleted (no caller; `HirCallSummaries.target` owns the lookup) | |
| F3 | P3: three stale comments | done | `HirCallContracts.fs` header (summaries it still solves vs the checked claims), `HirExpressionVerification` conversion comment (checked published claims), `HirCallSummaries` header (slot-ceiling queries of `invalidInterfaceMetadata` are eager) | |
| F4 | P3: oracle threading constraint | done | `HirCallSummaryOracle` doc: request-scoped, single-threaded, unsynchronized memos, not shareable across parallel body verification | note for PERF-PARALLEL-001 carried by INT |
| F.E | Evidence after the fixes | done | `Slice=semantics\|Category=HIR\|HirVerifier\|HirContracts\|Slice=architecture` + PerfParity/FactProducerGate/PrimitiveInventory 1720/1720 (TRX 52750176…/01_56_18); `check` PASS | |

