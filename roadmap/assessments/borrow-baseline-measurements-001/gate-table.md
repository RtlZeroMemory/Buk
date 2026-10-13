# Provisional gate-table contract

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
| relation fuzz | T2.14 command/seed/counting contract pending; small bounded RelationInput and independent exhaustive reference | pending calibration identities/repetitions/spread | pending calibrated ms | pending calibrated bytes | pending calibrated case count | pending calibrated duration/termination rule | pending cases/time for exclusive-write mutant; authority-liveness mutant after T2.2 |
| borrow-program fuzz | T2.14 command pending; structure-aware source/instance pairs, stage outcomes, native oracle and production witness | pending calibration identities/repetitions/spread | pending calibrated ms | pending calibrated bytes | pending calibrated case count | pending calibrated duration/termination rule | pending production-reachable exclusive-write mutant; C05 applicability waits experiment |
| bki-relation fuzz | T2.14 command pending; admitted descriptor, named structural mutation, source-deleted consumer/valid twin | pending calibration identities/repetitions/spread | pending calibrated ms | pending calibrated bytes | pending calibrated case count | pending calibrated duration/termination rule | pending named-admission-check mutant; FN7 producer-trusted truth outside guarantee |
| Memory-error oracle suite | Existing `test` route; identical named population and before/with policies; ORACLE supplies actual TRX/control identities | pending final tree; paired repetitions/spread pending | pending added aggregate suite wall ms | pending reviewed memory basis/ceiling or N/A | pending exact control/population count | pending reviewed control/soak duration or N/A | pending H08/raw heap/scratch controls; each must detect |

Supported CLI options above are the provisional source implementation. The
future fuzz commands deliberately stay pending. The source-only fixture manifest
does not fill measured numerical cells. Gate adjudication must retain failing
and missing samples and refuse incomplete CPU/peak summaries as clearance.
