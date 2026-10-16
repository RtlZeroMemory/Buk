# Provisional gate-table contract (history)

> **Superseded.** The final, measured table is
> [borrow-baseline-001/gate-table.md](../borrow-baseline-001/gate-table.md) (D window, 15 October 2026, BP-R10/R11,
> decision GATE-CEIL1). This member schema is kept unchanged below as history.

This member supplies the schema and method for parent T1.2. INT publishes and
freezes `roadmap/assessments/borrow-baseline-001/gate-table.md` after actual
post-PERF-PARALLEL observations and review. Every `pending` cell below remains
open. No historical timing is a ceiling. A reviewed N/A needs reviewer, reason
and evidence; proposed N/A is not completeness clearance.

All rows record source input hashes, actual tree/commit/patch, exact command,
profile/route/jobs/GC, N, all outcomes, wall median/min/max, CPU and memory basis,
raw artifact hashes, ceiling rationale and reviewer. See [methodology](methodology.md).

| Workload / target | Inputs and exact command contract | Tree; N and spread | Time ceiling | Memory ceiling | Soak cases | Soak time | Negative-control detection budget |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Loan count | `scale -Workloads borrow -LoanCounts @(8,32,64) -SummaryMembers @(2,8,32) -Repeat 5 -Seed 1 -SkipRust -Output <fresh>`; three loan shapes, actual P/L/A/E and width separate from requested N | pending final tree; N5/min-max pending | pending measured ms | pending compiler peak bytes | pending review; proposed N/A deterministic finite fixtures | pending review; proposed N/A same reason | pending review; live-write twin plus zero/sequential/disjoint controls pending |
| Chained generics | `scale -Workloads pathology -PathologyGrowth -Repeat 5 -Seed 1 -SkipRust -Output <fresh>`; 1k/2k/4k/8k, source hashes and current refusal stage | pending final tree; N5/min-max/outcomes pending | pending measured ms; refusal distinct | pending compiler peak bytes | pending review; proposed N/A finite compile fixtures | pending review; proposed N/A same reason | pending review; same-count independent/chained controls and C11 trace |
| Large functions | Same command; chained/independent at 1k/2k/4k/8k and repeat-4096; outcomes per size | pending final tree; N5/min-max pending | pending measured ms | pending compiler peak bytes | pending review; proposed N/A finite compile fixtures | pending review; proposed N/A same reason | pending review; native42 and shape/growth controls |
| Summary SCCs | Same borrow command; rings 2/8/32 plus DAG controls, actual scheduler histograms/states/passes/evaluations/work | pending final tree; N5/min-max pending | pending measured ms | pending compiler peak bytes | pending review; proposed N/A finite compile fixtures | pending review; proposed N/A same reason | pending review; self-cycle/DAG and exhausted-pass controls |
| bsum | `scale -Workloads @('bsum','rift') -Repeat 5 -Seed 1 -OrdinaryBuilds -SkipRust [-ViaHost] -Output <fresh>`; pinned final package/Std closure and every existing scenario; route rows separate | pending final tree; N5/min-max pending | pending workflow ms with setup | pending observed footprint with host lifetime basis | pending review; proposed N/A deterministic workflows | pending review; proposed N/A same reason | pending review; existing cache/work/identity/runtime oracles |
| Rift | Same dogfood command and route separation; pinned package/Std closure and exact black-box oracle population | pending final tree; N5/min-max pending | pending workflow ms with setup | pending observed footprint with host lifetime basis | pending review; proposed N/A deterministic workflows | pending review; proposed N/A same reason | pending review; existing cache/work/identity/runtime oracles |
| relation fuzz | Current fixed calibration selections R1/R2 in [calibration](calibration.md); actual future target/independent reference delivered at T2.14 | pending final calibration tree; N5 fixed-test spread | pending reviewed resource ceiling informed by fixed prices | pending reviewed resource ceiling; missing raw footprint cannot become measured zero | pending reviewed required case count, set in S1 | pending reviewed wall bound/termination rule, set in S1 | pending reviewed case/time cap set in S1; exclusive-write and post-T2.2 liveness mutants qualify in S2 |
| borrow-program fuzz | Current fixed source/native selections P1/P2 in [calibration](calibration.md); future structure-aware generation delivered at T2.14 | pending final calibration tree; N5 fixed-source/native spread | pending reviewed resource ceiling informed by fixed prices | pending reviewed resource ceiling with actual observation basis | pending reviewed required case count, set in S1 | pending reviewed wall bound/termination rule, set in S1 | pending reviewed case/time cap set in S1; required exclusive-write mutant qualifies in S2; conditional C05 activation depends on affirmative production witness |
| bki-relation fuzz | Current fixed descriptor/source-free selections B1/B2 in [calibration](calibration.md); future mutation command delivered at T2.14 | pending final calibration tree; N5 fixed-admission/consumer spread | pending reviewed resource ceiling informed by fixed prices | pending reviewed resource ceiling with actual observation basis | pending reviewed required case count, set in S1 | pending reviewed wall bound/termination rule, set in S1 | pending reviewed case/time cap set in S1; named structural mutant qualifies in S2; FN7 producer-trusted truth outside guarantee |
| Memory-error oracle suite | Existing `test` route; identical named population and before/with policies; ORACLE supplies actual TRX/control identities | pending final tree; paired repetitions/spread pending | pending added aggregate suite wall ms | pending reviewed memory basis/ceiling or N/A | pending exact control/population count | pending reviewed control/soak duration or N/A | pending H08/raw heap/scratch controls; each must detect |

Supported CLI options above are the provisional source implementation. The
future fuzz commands deliberately stay pending; their numeric budgets must be
set by Sprint 1 review using the calibration/policy distinction, not deferred to
the command's implementation. The source-only fixture manifest
does not fill measured numerical cells. Gate adjudication must retain failing
and missing samples and refuse incomplete CPU/peak summaries as clearance.
