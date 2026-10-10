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
| 10.1 | Re-attribute `sf-hir-verify` allocation at 50k with T3.9 landed | open | | |
| 10.2 | Cut: memoized conformance selection per body and type key | open | | |
| 10.3 | Cut: ownership statement state without per-statement copies | open | | |
| 10.4 | Cut: ownership per-expression prologue built once per body | open | | |
| 10.5 | Each cut names the bytes it removes | open | | |
| 10.6 | Invariant: identical HIR results, first problems, diagnostics; hostile HIR rejected | open | | |
| 10.7 | Acceptance: allocation at 50k falls ≥ 40% against 1,349 MB (A/B N ≥ 5, within 1 MB) | open | | |
| 10.8 | KILL check per cut | open | | |

## READY evidence

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| R.1 | `Slice=architecture`, FactProducerGate, primitive inventory, PerfParity | open | | |
| R.2 | Whole corpus (`Category=Corpus`) | open | | |
| R.3 | `pwsh ./tools/buk.ps1 check` | open | | |
