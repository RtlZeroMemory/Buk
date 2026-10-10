# PERF-REDUNDANT-001 member MIRA: completion matrix

Member MIRA of [PERF-REDUNDANT-001](../../../slices/PERF-REDUNDANT-001.md):
T1.2, T1.3 and T1.5 (MIR repeated work). Branch `slice/perf-redundant-001-mira`,
base `5ee3fece` (compiler and Std sources identical to `8c1767cb`). Rulings:
plan §10.1 and §10.2. mirWork baseline 9,655,514 (`numeric-policy -Strict`).

Dispositions: `open`, `implemented-unverified`, `done`, `killed`,
`skipped-ruling`, `dependency(<member>)`, `out-of-scope(<reason>, <owner>)`.

## Tasks

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| T1.2 | Classify contracts from the final no-change pass; delete the confirmation `inferContract` | done | `MirSummaryScheduler.produceWithBudgetAndWork`: per-member results of the latest pass (`latest`) classify a converged component; the confirming `inferContract` calls are deleted. Focused suites (row EV-MIR) pass | The confirming branch's `functionsNow ()` also spent the shared constant budget of budget-sensitive catalogs (`SummaryProductionTests` "constant-sensitive applications retain visits after nonforwarding components" failed without it: 219 applications, 3 more completed). That visit is kept for `not constantFreeCatalog`, like `deriveReadyConformances` ~1501; it charges no MIR work |
| T1.2-INV | Identical contract states, `.bki`, diagnostics, objects | done | Row T1.2-PAR; `SummaryProductionTests` 29/29 | |
| T1.2-CNT | `summary-application-*` counters may fall; `SummaryProductionTests` ~747 updated | done | The `> 0L` elision assertion still holds unchanged (29/29) | No count is pinned exactly, so no edit was needed |
| T1.2-TEST | New test: two-function SCC with one `Unavailable` member, pinned states | done | `SummaryProductionTests."a component classifies an Unavailable member from its final pass"`: Pick Verified, Other Unavailable. The same states were observed on the base compiler (probe run at `5ee3fece`), and the test passes after the change | Other returns a call to a function the program lacks, so inference returns None in every pass |
| T1.2-PAR | Byte parity bsum, Rift, Weave, Kernel-only program, Std `.bki` | done | Local parity tool (base compiler snapshot vs T1.2 compiler): 111 entries, 0 differ. It covers `.obj`/`.exe` bytes and the `.bki` section-index digests of bsum, Rift, Weave, `tests/fixtures/native-spine/s18-o2/add-into-alias` (Kernel only) and an aggregator executable over all 20 Std packages. Two base runs: 0 differ | `.bki` comparison excludes the per-build `authority` digest and `signature` envelope, which differ between identical runs (R17) |
| T1.2-ACC | mirWork falls by exactly 602,934 | done | 9,655,514 -> 9,052,580 (−602,934, −6.24%) | `numeric-policy -Strict` |
| T1.5 | `materializeFunctionsWithWork` takes `precomputed`; three callers pass their own result, `MirMaterialization` ~3649 passes `None`; internal recomputation deleted for `Some` | done | `MaterializedApplications` record (types, applications, context, constant failures) from `materializedApplicationsWithWork`; `materializeFunctionsWithWork ... (precomputed: MaterializedApplications option)`. `MirVerification` and `MirAdmission` pass `Some`; `materializeFunctions` passes `None`. The instantiation site goes through `materializeExtendedFunctionsWithWork` (R20): `Some` when no application was interned, else today's re-materialization of the extended body. Failures are replayed where the recompute added them (R9) | Verification and Admission (R9 argument, accepted): same immutable body, builtins and `concreteOnly`, a fresh catalog and constant budget, and materialization only appends to `constantFailures`, never reads it, so the recompute is identical for every input |
| T1.5-KILL | The two contexts never differ for any input | done | Instrumentation (uncommitted probe): Std grants + numeric policy gave 168 probes; the full corpus (4,734/4,734 passed) gave 5,993 probes, 3,728 at Verification/Admission and 2,265 at instantiation. 0 differences in types, applications, context, failures or derived maps. The interned-application set A1 was empty in every probe | The instantiation site's equality is unproven only when A1 is non-empty. R20 keeps the recompute for that case; `MaterializationParityTests` constructs A1 non-empty synthetically (Inner[i32] removed by hand) and shows re-materialization adds its definition |
| T1.5-PAR | Instantiated-body fingerprint parity golden `tests/fixtures/perf-parity/t1-5.json` | done | `MaterializationParityTests."generic and instantiated fingerprints equal their pre-T1.5 goldens"`: 10 generic programs x {SemanticGeneric, Instantiated}. Goldens captured at `299198ea`; pass after T1.5. Byte parity via the local tool: 111 entries, 0 differ vs base (bsum, Rift, Weave, Kernel-only, all 20 Std packages; `.bki` compared without the authority digest and signature envelope, R17) | |
| T1.5-TEST | Materialization and generics suites | done | 656/656 passed (`MirVerifierTests`, `SharedWeakTests`, `BorrowRelationTests`, `MirBorrowTests`, `StructuralFingerprintTests`, `GenericCopyBoundTests`, `GenericCallbackContextTests`, `SemanticFoundationGenericTests`, `FactProducerGateTests`, `NativeGenericTests`, `MaterializationParityTests`, `SummaryProductionTests`), TRX `.buk/test-results/9e0c0801.../..._09_32_57_net10.0.trx` | The harness issued no evidence stamp because the matrix was edited during the run; rerun at READY (row EV-MIR) |
| T1.5-ACC | mirWork falls >= 2% | done; acceptance not met: −84,846 exact (−0.88% of baseline) vs ≥2% | 9,052,580 -> 8,967,734 | Ruling R22 keeps the cut (plan §4.1, exact for every input, both routes tested). The estimate priced the whole 10.5% "root targets + reachable materialization" share, but most of that work is function materialization and target walks, not the recomputed type materialization |
| T1.3 | One `MirFacts` traversal returns the capture map and calls a per-node callback; MIR015 check as the callback in `MirVerification`; no-op in `MirBorrow` and `MirSummaryScheduler` | done | `MirFacts.closureCaptureParameters checkWork visitFunction body functions`: one walk per function in list order. `visitFunction` runs at each function's start (`MirVerification` does the evidence lookup and `validSignatureConstants` there, as before) and returns the per-value callback (the scalar-recipe check). One charge per value. The separate recipe walk is deleted. `MirBorrow`, `MirSummaryScheduler`, `Pipeline.closureCaptureParameters` and two `BorrowRelationTests` sites pass `fun _ _ -> ()` | The fused walk runs at the former recipe-walk position, so the constant-budget order (signature check, then values, per function; `applicationSignatures` afterwards) is unchanged. The capture map is order-independent (set intersection and union) |
| T1.3-INV | Same results, rejection text, order and first-problem selection | done | Rows T1.3-TEST and T1.3-PAR; byte parity 111/111 vs base | |
| T1.3-TEST | Capture-map equality; MIR015 order parity; first problem in capture walk vs second in pending walk; `MirVerifierTests` hostile cases unchanged | done | `MirVerifierTests."the closure-capture walk visits each value once in the former recipe-walk order"`: the callback sequence equals the former walk's (function starts and values); charges = values; the capture map is the same with and without a callback and equals the pinned map. `MirVerifierTests."MIR recipe failures keep their order behind a function problem"`: three forged recipes give exactly three MIR015 lines, and with an initializer problem too the function problem is reported. Both texts were observed on the parent compiler (probe at `f0dacad7`) before the change | The capture walk itself reports no problem, so the spec's "first problem in the capture walk" is read as a function problem (reported first) against recipe failures (reported after) |
| T1.3-PAR | Byte parity | done | Local parity tool vs base: 111 entries, 0 differ | |
| T1.3-ACC | mirWork falls >= 4% | done | 8,967,734 -> 8,249,103 (−718,631, −7.44% of baseline) | |
| T1.10c-MIRA-flow | `MirFlowVerification.verifyFunction` per-local and per-terminator work amortized (computed once per function, indexed lookups); identical rejections, order and text; unit test pinning a chained function's results; exponent recorded | open | | ruling R15 |
| T1.10c-MIRA-instantiate | Price the `mir-instantiate` constant factor at 8,000 independent statements (2.56 s); fix only exact cuts | open | | ruling R15 |

## Member evidence

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| EV-MIR | `MirVerifierTests`, `SummaryProductionTests`, materialization and generics suites, `MirBorrowTests` | done at `06108ba5` | 793/793 passed with a harness evidence stamp (`MirVerifierTests`, `SummaryProductionTests`, `BorrowRelationTests`, `MirBorrowTests`, `BorrowRelationNativeTests`, `MaterializationParityTests`, `StructuralFingerprintTests`, `SharedWeakTests`, `GenericCopyBoundTests`, `GenericCallbackContextTests`, `SemanticFoundationGenericTests`, `FactProducerGateTests`, `NativeGenericTests`, `QueryTests`), TRX `.buk/test-results/4a4e764b.../..._09_57_33_net10.0.trx` | Rerun after any R15 change |
| EV-COR | Corpus `run/` and `fail/` reachable directories | open | `Category=Corpus` 4,734/4,734 passed at the T1.5 state with the probe (before the T1.3 commit); not yet rerun at `06108ba5` | Run once more at the final member commit |
| EV-PAR | Byte parity: bsum, Rift, Weave, Kernel-only program, every Std `.bki` | open | | |
| EV-CHK | `pwsh ./tools/buk.ps1 check` | open | | |

## Measurements

| Commit | Label | mirWork | Command |
| --- | --- | --- | --- |
| `5ee3fece` | base | 9,655,514 | `pwsh ./tools/buk.ps1 numeric-policy -Strict -Output .buk/perf/np-base.json` |
| `299198ea` (T1.2) | t12 | 9,052,580 | `... -Output .buk/perf/np-t12.json` |
| `f0dacad7` (T1.5) | t15 | 8,967,734 | `... -Output .buk/perf/np-t15.json` |
| T1.3 commit | t13 | 8,249,103 | `... -Output .buk/perf/np-t13.json` |

## Failed hypotheses and notes

- T1.2: "the confirmation call has no effect beyond its inference" was false. Its
  `functionsNow ()` visit spends the constant budget shared by the applications of
  a budget-sensitive catalog, which decides how many applications complete before
  exhaustion. The visit is retained for budget-sensitive catalogs, and only the
  inference calls (all the MIR work) are removed.
