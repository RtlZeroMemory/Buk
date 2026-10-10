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
| T1.5 | `materializeFunctionsWithWork` takes `precomputed`; three callers pass their own result, `MirMaterialization` ~3649 passes `None`; internal recomputation deleted for `Some` | open | | ruling §10.2 |
| T1.5-KILL | The two contexts never differ for any input | open | | |
| T1.5-PAR | Instantiated-body fingerprint parity golden `tests/fixtures/perf-parity/t1-5.json` | open | | |
| T1.5-TEST | Materialization and generics suites | open | | |
| T1.5-ACC | mirWork falls >= 2% | open | | |
| T1.3 | One `MirFacts` traversal returns the capture map and calls a per-node callback; MIR015 check as the callback in `MirVerification`; no-op in `MirBorrow` and `MirSummaryScheduler` | open | | ruling §10.2 |
| T1.3-INV | Same results, rejection text, order and first-problem selection | open | | |
| T1.3-TEST | Capture-map equality; MIR015 order parity; first problem in capture walk vs second in pending walk; `MirVerifierTests` hostile cases unchanged | open | | |
| T1.3-ACC | mirWork falls >= 4% | open | | |
| T1.10c-MIRA-flow | `MirFlowVerification.verifyFunction` per-local and per-terminator work amortized (computed once per function, indexed lookups); identical rejections, order and text; unit test pinning a chained function's results; exponent recorded | open | | ruling R15 |
| T1.10c-MIRA-instantiate | Price the `mir-instantiate` constant factor at 8,000 independent statements (2.56 s); fix only exact cuts | open | | ruling R15 |

## Member evidence

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| EV-MIR | `MirVerifierTests`, `SummaryProductionTests`, materialization and generics suites, `MirBorrowTests` | open | | |
| EV-COR | Corpus `run/` and `fail/` reachable directories | open | | |
| EV-PAR | Byte parity: bsum, Rift, Weave, Kernel-only program, every Std `.bki` | open | | |
| EV-CHK | `pwsh ./tools/buk.ps1 check` | open | | |

## Measurements

| Commit | Label | mirWork | Command |
| --- | --- | --- | --- |
| `5ee3fece` | base | 9,655,514 | `pwsh ./tools/buk.ps1 numeric-policy -Strict -Output .buk/perf/np-base.json` |
| T1.2 commit | t12 | 9,052,580 | `... -Output .buk/perf/np-t12.json` |

## Failed hypotheses and notes

- T1.2: "the confirmation call has no effect beyond its inference" was false. Its
  `functionsNow ()` visit spends the constant budget shared by the applications of
  a budget-sensitive catalog, which decides how many applications complete before
  exhaustion. The visit is retained for budget-sensitive catalogs, and only the
  inference calls (all the MIR work) are removed.
