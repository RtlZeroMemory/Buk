# Preliminary measurements repair delta consultation

Reviewer `/root/measurements_source_review`, inherited `gpt-6.1-sol` / `xhigh` developer session; root verifies actual metadata. This source-only recheck uses **frozen Git commit** `eac47946a626829f97e21b3a62d45a51079802ea`, tree `1128d1591f072779d460be8dccfedf23c6ab2f29`, in the INT repository. Reads use `git show <exact commit>:<path>` and diffs against exact MEAS no-ff merge `6e573bb8841073f713eb65373ff18ab29e8565fc`; moving HEAD and worktree files are not evidence for this report.

Original consultation: SHA256 `495b6eda9a9548c1129ea36e36274a37fa56a827dd08cb16984de6795b4fe58a`. Counter provenance supplement: SHA256 `13d75209dc584b07b0b375841f991097f44083563da242e4fb7b59cff6561e9c`. Neither original is changed. This report is not a final Tier C attestation, review round, personal census-row proof, benchmark, numerical gate freeze or execution clearance.

## Dispositions

### MSR-1: source repair addresses the actual command boundary; execution pending

`tools/buk.ps1:1452` now receives an explicit `Collections.IDictionary` from the actual top-level scale dispatch at line 3789. Forwarding at 1461–1462 tests that outer command dictionary and preserves the existing script values, rather than reading a parameterless function's automatic dictionary. Default, zero and non-default array intent can reach the existing scale binder and generator.

The new `Test-ScaleParameterForwarding` at 2541–2619 selects the actual script parameter blocks, existing dispatch, wrapper and the two existing generation definitions from their ASTs. It replaces only compiler/build/identity operations, then runs those ordinary script/binder/dispatch/wrapper/generator paths. It checks custom loans 0/1 with summaries 3/5, zero-only, omitted defaults, explicit empty and null. The empty/null boundary is compared with the existing scale binder's admission and forwarded values; it does not invent a new public policy. Admitted cases check exact arrays, bound-versus-omitted status, generated identities/dimensions and actual source SHA. The wrapper regression now reaches the previously missed boundary instead of only calling the generator.

Verdict: **MSR-1 implementation defect addressed in source.** No new production CLI/generator/harness owner was introduced. Authentic compiler-free harness results are still required; none was executed by this reviewer.

### MSR-2: the live sibling consumer now shares complete-or-missing telemetry; execution pending

`tools/compile-scale.ps1:1452` retains the former completeness algorithm as the single `Get-TelemetrySummary` owner. `Get-ScaleCells` at 1460–1496 is the extracted live dogfood/generated projection; the real run calls it at line 2232. CPU, serving-host CPU, peak, allocation and end footprints each carry sample/observed/complete and median/minimum/maximum. Old scalar median columns derive from those same summaries. Existing pathology cells call that same owner at line 2260. Search against the frozen commit finds no remaining `Get-PathologyTelemetrySummary` production reference.

The actual-consumer selftest at 1528–1555 crosses four N5 populations with seven resource fields. Complete input contains a real zero and asserts observed=5, median=20, minimum=0 and maximum=40. Explicit null and absent-field populations assert observed=4 and every aggregate/scalar null; all-missing asserts observed=0. Raw route bases and sample fields are preserved, and readable allocation/peak output uses a dash for null at line 2304.

Verdict: **MSR-2 implementation defect addressed in source at one shared owner.** No survivor-only median or null-to-zero allocation path remains in the inspected live cells. Actual N5 compiler-free projection evidence and final numerical/route qualification remain pending. I did not execute the selftest.

### MSR-3 and provenance supplement: documented meaning repaired; regression source has two remaining qualifications

`methodology.md:49–80` now names actual `instantiated-summary-*` keys and precisely describes immutable generic-product construction snapshots, successful instantiation observer placement, old snapshots on Generic hits, no observation on Instantiate hits, ResetStatistics versus BeginRequest, counter deltas, failure-before-observer missingness, and separate physical inference versus charged request-work replay. Imported/support templates remain part of the complete actual owner population. No new generic observer, counter definition, admission route or work charge is introduced.

Three new SummaryProduction rows use authentic in-process Service/CompilerSession owners. The two real request-report rows at `SummaryProductionTests.fs:645–699` read cold and repeated operation counters, require hits/no new executed queries, compare replayed work, and derive the support-inclusive histogram from a genuinely loaded package's generic product. The third row at 702–761 creates a measured real session, demands Generic first, resets statistics/starts a new request, and demands Instantiate: it checks Generic Hit / Instantiate Recomputed, the unchanged saved list, no new physical `contracts-inferred`, and actual stage-qualified observations. It then repeats Instantiate after another reset and checks no new query execution or counter observation, unchanged saved list and equal charged work. The existing equal-contract MirFamily edit at `MirQueryFamilyTests.fs:371–382` checks a newly constructed snapshot's component reuse, lower physical pass population, whole histogram equality, admission fingerprint and charged-work parity alongside the original actual component-compute assertion.

Verdict: **MSR-3's prefix and construction-provenance claim repaired in source.** The semantic source seams are appropriate, but execution closure is unavailable and the two issues below remain.

## Remaining findings / qualifications

### I4 build qualification: the new generic histogram helper does not compile on this tuple

Frozen location: `tests/Buk.Tests/MirQueryFamilyTests.fs:377–380`. The partially applied `Map.filter` lambda calls `StartsWith` on an unconstrained `name` before F# establishes its string type. Root reported actual I4 ordinary-build FS0072 at lines 379/380 on this exact commit/tree. Compiler projects had zero warnings/errors; the new test helper failed compilation, so no focus/test/check ran. This is a reported executed result from the coordinator, not a build this reviewer performed.

REPAIR versus NEW: **REPAIR** at the existing test helper. Annotate its key as `string` (or the existing map argument as `Map<string,int64>`); preserve the predicate and all assertions. This requires no scheduler, counter, work or production change. A separately pinned typed fix must build before its tests can count as evidence. The failed I4 tuple and build outcome must remain distinct from any subsequent passing candidate.

### MSR-4 [P2]: the real report histogram assertion proves a subset, not exact whole-population equality

Frozen location: `tests/Buk.Tests/SummaryProductionTests.fs:676–685`, with weaker source-shape checks at 687–690. `histogram` correctly comes from the genuine generic product's complete owned population, but the loop checks only that each expected key has the right report value. It never refuses an additional stage-qualified report histogram key. A report with every expected field plus `instantiated-summary-component-size-999 = 1` can pass those assertions and the subsequent zero-repeat checks. The I4 request nevertheless describes comparing the whole genuine population.

Expected invariant: the real report's complete summary histogram equals the stage-prefixed genuine product histogram, including its key set. Unknown/additional histogram fields must not silently enlarge the measured owner population.

REPAIR versus NEW: **REPAIR** of the existing test assertion/consumer contract. Filter the actual report map to the component/recursive histogram families, prefix the expected genuine product keys and assert exact map equality. Retain the ring/chain source-shape and repeat-work assertions. This uses existing maps and producer facts, not another SCC algorithm or report route. The nearest negative neighbor is an extra actual histogram key; exact map equality naturally rejects it. I did not inject or execute it here.

MSR-4 is a test-adequacy gap, not a demonstrated extra histogram currently emitted by unchanged production code. It can be corrected alongside the explicit string annotation before the next bounded source/test candidate; the current I4 result cannot clear either. Root independently confirmed this gap. If exact equality fails, the real report/producer population and accumulated observation scopes must be traced rather than weakening the assertion back to a subset.

## Unchanged production semantics and preserved evidence

Exact Git blob comparisons against frozen MEAS `741c77339765422f9ca7152686afa6891da12a55` show these owners unchanged on the reviewed INT tuple:

| Owner | Exact unchanged Git blob |
| --- | --- |
| `src/Buk.Mir/MirSummaryScheduler.fs` | `dc6797bf73b1ccf0519ee86822fc6d6b090571f1` |
| `src/Buk.Mir/MirAdmission.fs` | `1958946cac6a2a11287ae8225430be91699b8f1d` |
| `src/Buk.Mir/MirWork.fs` | `81219a2f5f1a2017b19b3fb06a866bfb112998df` |
| `src/Buk.Compiler/CompilationDriver.fs` | `b45f34c8b739efab8b2e53cd330e065d565d92f7` |
| `src/Buk.Semantics/Query.fs` | `2bbcc4c7d5f4eab789b2254981a3b3658cbb348b` |

There is no `src/` delta from the MEAS no-ff merge to this repair candidate. The existing scheduler/phase admission/query/observer/counter/work semantics described by the provenance supplement therefore remain the reviewed source basis, rather than a new measurement interpretation encoded in production.

The exact Git diff of the MEAS assessment `evidence/` subtree and `source-fixtures.json` against frozen 741 reports no changed path, so original committed artifact blobs and the fixture manifest remain unchanged. This is a Git preservation check, not a new 63-file runtime/working-image qualification. The census diff from 6e573bb8 changes only two current source-file hashes and the corresponding eight current method file/input hashes (plus final newline spelling); no historical observation/classification/source-record content changes appear in that diff. Current reconciliation metadata retains 549 rows, 279 cases, 38 historical observations and zero current observations. These numbers are catalogue dispositions, not current accepted-program or benchmark evidence.

`measurements-assignment-crosswalk.md` now explicitly retains every original CM01–CM16 assignment, distinguishes repurposed member labels, and leaves each final native/numerical/oracle/receipt/review obligation pending with its owning member or INT. Current claims are source implementation, not newly executed measurement. Final actual PERF landing reconciliation, all numerical cells, native42, C11 attribution/refutation, personal reviewer row/benchmark executions and S3 remain open.

## Applied lenses and standards

**Spec alignment:** rechecked actual custom command values, exact sample-population completeness, real report key/provenance semantics and original assignment preservation against T1.2/T1.6 and BR29. MSR-1/2 source repairs address their owning contracts; MSR-3 now avoids fresh-inference attribution from saved products. No absent future generator/control or unresolved numerical value is treated as clearance.

**Strategic maintainability:** one explicit outer dictionary reaches the existing wrapper; one completeness owner serves the actual sibling cell projections; source/test/doc changes retain the existing real Service/session/family mechanisms. No counter/work/admission/graph/harness production owner is duplicated. The exact unchanged production blobs substantiate this bound.

**Test adequacy:** authentic binders/dispatch/wrapper/generator source and actual N5 consumer projections cover the original missing boundaries. Report/cache/component-reuse seams target the original provenance distinction. FS0072 prevents their execution on this tuple; exact whole-histogram key-set equality is still missing. These qualifications prevent a source-only test review from becoming execution clearance.

The three required standards have unchanged exact Git blobs versus 741 and retain their previously read/applied SHA256 identities:

| Path | SHA256 |
| --- | --- |
| `development/fsharp-code-standards.md` | `d1ae30f00eaa7c0d63a7a4f3ded8e582b62a0fdc3ab0fc5aade14b85a0fef03d` |
| `development/buk-code-standards.md` | `2f4cdfb579f6d8d721ee6e39f950d5ad37aa6e684b848a54d8ccbfbdd5b04a23` |
| `development/buk-stdlib-code-standards.md` | `af0fc14b4e73b30fa99e3a0ce3ec06529fd25376d64abbd892caeeb2921b309b` |

F# application covers explicit type ownership, preserved semantic/work order and real failure/boundary assertions. Buk application preserves ordinary generated source and deliberate fixture relations. Std source/API/numeric-policy changes are absent, and no Std compliance claim is made. Original greenfield, orchestration, risk-tier, neutral review-language and ponytail requirements remain applied.

Only bounded frozen `git show`, exact `git diff`, `git rev-parse` blob comparisons and `git grep` reads were performed. No compiler, test, benchmark, heavy command, merge, tracked/member edit or writer message was executed by this reviewer. Only this new original report is written in ROOT's ignored execution directory. INT owns all repairs. I4 outcomes belong to their actual candidate and lease; any typed/assertion fix and subsequent run requires a separate source identity and recheck.

Skipped: actual execution, final census-row proof, personal benchmark and post-PERF final review. Risk: this exact tuple has the actual reported build failure and incomplete histogram key-set assertion; original implementation findings are only provisionally addressed until those repairs and bounded evidence settle.
