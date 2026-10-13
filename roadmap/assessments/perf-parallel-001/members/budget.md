# BUDGET: T5.1 completion matrix

Writer BUDGET-g5 (continuing BUDGET-g1/g2/g3/g4); branch `slice/perf-parallel-001-budget`; base
`2d5e2a3bb2a0c69fadfe7b52ebc1e71e1f47cc20`. GO received, 12 October 2026.
Authority: [T5.1](../../../slices/PERF-PARALLEL-001.md#t51-one-process-wide-worker-budget),
[plan §10.6](../../../compiler-performance-plan.md#106-sprint-5-perf-parallel-001),
the assigned BUDGET packet and S5-R1. Review tier C; worker budget and LLVM concurrency.

The [design note](budget-design.md) records the API accepted by S5-R6 and expanded by S5-R7.
Phase A ran no build/test/measurement. The ee07b2f5 member evidence is historical;
independent r2 resolved P1 BUDGET-R1-01 but found the required capacity fixture inadequate
(BUDGET-R2-01). Independent r3 subsequently cleared the corrected exact `e7e674b1`
source. S5-R77 opens a separate physical-LRU wait delta; its current 17/797-test,
numeric and check qualification is recorded below. Fresh independent review of this
delta remains pending; the earlier clearance and broad suites retain their source tags.
Independent review, the combined pre-check, S3 and sprint gate remain with the coordinator/INT.

| Item | Contract / scenario | Exact expected result / acceptance | Planned evidence | Disposition |
| --- | --- | --- | --- | --- |
| T5.1-01 | One `Buk.Base.WorkerBudget` owner; multiple simultaneous compilations and emissions | Active compiler workers never exceed the shared capacity, including nested phases; no independent backend pool | Controlled concurrent workers with active/peak counters and multiple requests | passed; R2A: shared injection and overlapping root scopes/batches, peak 2 and final active 0 |
| T5.1-02 | Capacity zero/negative, one, CPU count, above CPU count | Reject non-positive configuration; effective jobs = min(configured, logical CPUs); one and maximum both make progress | Pure resolution and bounded concurrency boundary rows | passed; R2A: resolution boundaries, configuration refusal and jobs 1/2/8 |
| T5.1-03 | Scoped acquisition on success, first/intermediate/final failure, repeated disposal | Every acquired permit released exactly once; subsequent work can acquire all permits; primary exception preserved | Permit release/failure/idempotence tests | passed; R2A: scoped disposal/exception, canonical map failures and retry |
| T5.1-04 | Cancellation before acquisition, while queued, and during owned work | Cancellation propagates as cancellation, acquires no leaked permit and publishes no successful partial result | Controlled cancellation and retry tests | passed; R2A: queued/batch/waiter/native cancellation and recovery |
| T5.1-05 | Re-entrant demanded query at jobs 1 and with all workers occupied | Pending demand runs on waiting worker; running demand wait releases its permit; canonical query owner retains cycle detection | Nested inline demand and saturated single-flight progress tests | passed; R2A: iterative demands, surrendered waits, original/reordered cycle oracles and canonical resolution |
| T5.1-06 | Ordered scheduling: empty/one/many tasks, nested batches, failure/cancellation | Results remain indexed by canonical input order; same scheduler at jobs 1/2/8; no executor mutation from workers | Ordered map and nested/failure progress tests | passed; R2A: canonical Map slots, suspension steps and drained canonical root resolution |
| T5.1-07 | Absent setting; `BUK_JOBS`; `bukc build --jobs`; conflicting values; invalid values | CLI/host default logical CPUs; test-host default 1; explicit option wins; invalid selected setting refuses work | Compiler CLI and request jobs resolution tests | passed; G4A: six configuration rows, CLI 129 and host 18 |
| T5.1-08 | Concurrent xUnit callers with explicit parity jobs | Test host injects the same process budget; per-request jobs cannot multiply its ceiling | Shared owner injection plus overlapping root scopes/batches at jobs 1/2/8 | passed; R2A: same injected owner plus overlapping root scopes at jobs 1/2/8 |
| T5.1-09 | LLVM target initialization and native handle lifetime | One thread-safe lazy initialization; each emission owns context/module/machine/options/buffer/builders and releases them | Named-owner inspection plus concurrent object emission tests | passed; named lifetime inspection plus G4A/G4P native emission parity and recovery |
| T5.1-10 | Sixteen programs emitted serially and concurrently in one process | Every program's concurrent object bytes equal its serial bytes for jobs 1/2/8; no corruption in repeated runs | Native object parity regression with real job counts | passed; G4A/G4P: three native rows, 288 object emissions per selection and exact bytes |
| T5.1-11 | Retire `nativeEmissionGate` | No process-wide backend lock remains; every emission acquires the shared worker permit | Architecture regression and zero-stale-owner search | passed; G4A/G4S: backend architecture assertion and zero production stale references |
| T5.1-12 | Jobs versus product identities, diagnostics, work and output | No jobs in a product key/output; fresh/incremental and policy behavior unchanged | PerfParity, IncrementalParity, native suites, corpus, numeric policy = 5,344,379 | passed; R2A/G4P/G4C/G4N: exact cycle/work/first-crossing, byte/diagnostic parity and unchanged strict numeric totals |
| T5.1-13 | Production owner registration and focused test registration | F# headers/dependency order/FS1182; architecture owner/files and narrowing test-affinity rule present | Format and `check`; Slice=architecture; FactProducerGate | passed; G4A/G4S: registration, narrowing affinity, format/build and architecture gates |
| T5.1-14 | Member qualification and kill criterion | All packet selections executed; byte mismatch stops concurrent LLVM and triggers coordinator ruling; no invented clearance | TRX class/count audit, matrix update, identity, branch push | passed; R2A current owning proof; G4P/G4C/G4N historical unchanged-production evidence; R2S final identity; same reviewer delta remains pending |
| S5-R7-01 | Extract the WorkCharge run collector once, retaining executor capture/replay | Existing charges, distinct observations, work totals and first crossings unchanged; Take flushes/drains | QueryWorkRecorderTests and all existing Slice=query tests | passed; R2A/G4N: recorder 2, existing query 92 and unchanged work totals |
| S5-R7-02 | Request-local single-flight under saturation, inline/child/cross-worker cycles, failure and cancellation | One compute per successful key; actual directed cycle canonically rotated; failed keys retry; canceled waiter preserves owner | WorkerBudgetTests, jobs 1/2/8 and controlled saturation | passed; R2A: original P1, 4,096-depth, exact disposal/work/receipt/scope/cancellation and retry matrix |

Shared contracts are settled by S5-R6/S5-R7: one shared ceiling with request width, explicit
test-host injection and one shared recorder/single-flight implementation. BUDGET owns no T5.8
carry under S5-R1. Full pre-check, S3, integration parity matrix and publication belong to INT
and the coordinator. Native concurrency corruption is the packet's KILL condition: report
the exact failing input/bytes and retain one emission slot only under that disposition.

T5.1 has no timing acceptance. This member proves exact bytes, work, peak widths and progress;
no timing saving is claimed. The sprint gate and partition prices remain with PARTS/INT.

## Executed evidence (BUDGET-g1 implementation checkpoint)

- Initial shared primitive/collector build: zero warnings/errors. Full wired candidate build:
  zero warnings/errors (95.1 s); grant rebuild also zero warnings/errors (103 s). Build failures
  before these clear runs were F# annotations/application/import repairs, not passing evidence.
- Grants passed: 39 sources, zero violations; 20 Std library packages prepared in a private
  store. The initial compliant=False grant scan was resolved by the one ordinary grant pass.
- First explicit jobs selection: 43/44 passed, zero skips. The collector oracle fixture charged
  stage work outside query evaluation and was correctly rejected by the unchanged guard.
  Corrected the fixture to use the existing evaluation owner; no production change for that failure.
- Corrected `Slice=workers|Category=QueryWorkRecorder|Slice=query`: **136/136**, zero skips,
  through heavy.ps1 -Slots 1 with DOTNET_PROCESSOR_COUNT removed. TRX:
  `.buk/test-results/ce9b65e194064fb8a2a7dabff00102f4/k3nig_NULLPTRXDE_2026-10-12_22_52_12_net10.0.trx`;
  harness class/count summary `.buk/budget-evidence/focused-query-summary.json`.
- This executed jobs 1/2/8, five concurrent repetitions of sixteen native programs per job
  count (288 total LLVM object emissions across the three parity rows), exact byte comparisons,
  peak widths 1/2/8, cancellation, saturated waits, retry, same/child/cross-worker cycles and
  12,000 request-local flight entries. Concurrent LLVM corruption KILL did not trigger.
- Root driver query-envelope accounting preserves the existing evaluator's cancellation and
  capacity handling; the root import permit/failure regression passed in the current selection.
- Current API proof `Slice=workers|Slice=query|Slice=architecture|FullyQualifiedName~FactProducerGate|Slice=cli`:
  **517/517**, zero skips, heavy.ps1 -Slots 1 and uncapped processors. TRX:
  `.buk/test-results/b5a85828314a48f4ac68081521856384/k3nig_NULLPTRXDE_2026-10-12_23_12_24_net10.0.trx`.
  Its prior 516/517 failed only the old CLI Flag-count pin (20 versus the added --jobs count21);
  updated that enumerated boundary without removing spelling/arity assertions, then reran exactly.

API seams for dependent writers: CompilationWork.Workers/Jobs and DriverInputs.Workers/Jobs;
BuildRequest.Workers/JobsOverride/DefaultJobs; backend methods take Workers and CancellationToken
before their former arguments. PackageCompilation.sessionFromSnapshot now returns a Result,
validating selected jobs before constructing a CompilerSession; every existing caller migrated.

At that checkpoint, numerical mirWork, native-suite, corpus, broad parity and check proof remained open.
BUDGET-g2 completed these member obligations below.

## Rotation checkpoint

Implementation is committed/pushed at `c694d1402b5e6524db638f4e2fb560fb19a71a97`, code tree
`74ec9ae459abb22da36e0e3eb6c4a00d85fdce12`, tracked content digest
`c17893247b7f2254758832cd21133241efddca965d30587576676fe07803af36`.
The coordinator ordered rotation after the clear 517 selection, before remaining packet proof.
Native context sample `2026-10-12T19:15:24.036Z`: 277,513/354,350 (cached input included).
No independent review, `check`, READY or integration clearance is implied by this checkpoint.

Executed class audit of the 517 TRX includes QueryTests92, QueryWorkRecorderTests2,
WorkerBudgetTests31, WorkerConfigurationTests6, WorkerEmissionTests4,
WorkerBudgetArchitectureTests1, FactProducerGateTests28, CompilerCliTests129,
RequestInputTests16 and CompileHostTests18. NumericPolicyTests143 are unit tests;
they do not establish the separate Production mirWork command's 5,344,379 requirement.

## BUDGET-g2 member completion

The table's evidence letters name these executed selections. All repository commands ran
from the assigned worktree and every admitted TRX names its own Release test assembly.
Explicit jobs probes used heavy.ps1 -Slots 1 with DOTNET_PROCESSOR_COUNT removed;
ordinary heavy runs used its default two slots and processor count 2. Production was
selected by an absent BUK_VERIFY setting. No full suite or S3 ran in this member.

- **A — final API selection:** `Slice=workers|Slice=query|Slice=architecture|FullyQualifiedName~FactProducerGate|Slice=cli`,
  **520/520**, zero skips. TRX `.buk/test-results/0b1bd6427e404babb4fb68eb2b0b65ea/k3nig_NULLPTRXDE_2026-10-12_23_35_47_net10.0.trx`;
  class audit `.buk/budget-evidence/api-proof-g2-summary.json`. Actual rows include
  WorkerBudget34, WorkerConfiguration6, WorkerEmission4, recorder2, Query92,
  FactProducerGate28, CompilerCli129, RequestInput16 and CompileHost18.
  The three added overlap rows hold two root permits simultaneously, then run nested
  batches at jobs 1/2/8 through the same capacity-2 owner: peak 2, canonical results,
  final active 0. The test-only rebuild passed with zero warnings/errors; formatting passed.
- **P — broader native and parity selection:** `Category=Native|Category=PerfParity|Category=IncrementalParity`,
  **1,579/1,579**, zero skips, 100 executed classes. TRX
  `.buk/test-results/22e20d15c6474c258562823837b3cfcf/k3nig_NULLPTRXDE_2026-10-12_23_28_17_net10.0.trx`;
  audit `.buk/budget-evidence/native-parity-g2-summary.json`. Includes WorkerEmission4,
  IncrementalParity25, BorrowRelationNative57, Backend15 and MaterializationParity1.
  It ran on c963537e before the overlap test addition; production compiler inputs are
  unchanged across A/C/N/S. A repeats the native emission rows on the final test assembly.
  No golden was recaptured and concurrent LLVM corruption KILL did not trigger.
- **C — whole corpus selection:** `Category=Corpus`, **4,819/4,819**, zero skips.
  Actual coverage is 4,791 corpus cases in all sixteen shards, CorpusHeader27 and
  CompileHost1. TRX `.buk/test-results/b7858faf13d74ca1b728787bcb22ff93/k3nig_NULLPTRXDE_2026-10-12_23_38_38_net10.0.trx`;
  audit `.buk/budget-evidence/corpus-g2-summary.json`. No parent timing comparison or
  corpus speedup is claimed.
- **N — fresh private numeric policy:** grants then `numeric-policy -Strict`, using
  newly created `.buk/budget-evidence/numeric-g2/cache` and `keys`. Grants prepared
  20 libraries; the durable report `.buk/budget-evidence/numeric-g2/production-strict.json`
  is strict/compliant, with 39 sources, zero violations/file diagnostics/unqualified
  sources, and all 40 target qualifications passing. Production mirWork is exactly
  **5,344,379**, distinct **1,019,595**: zero delta from the assigned baseline.
  SHA256 `9dc6a5a5f81abae20d549892b3fe17212927db681c0bbc26392002eae2745d59`;
  audit `.buk/budget-evidence/numeric-g2-summary.json`. Target qualification does
  not claim Linux native execution.
- **S — checkpoint:** `check` passed after the ledger-order repair, including truth,
  formatting, current build, architecture gates, all ten tracked locks, scalars and
  diff check. Log `.buk/budget-evidence/check-g2-reordered.log`; final matrix
  checkpoint repeats the command in `.buk/budget-evidence/check-g2-final.log`.
  Base changes require the coordinator's one authorized full pre-check;
  no member `test -Affected -AllowFullSuite` substitute was run.

The first P attempt mistakenly set unsupported `BUK_VERIFY=production`: **80 passed,
1,499 failed, zero skipped, 1,579 executed**. This was an evidence-authoring error,
not an infrastructure exemption or behavioral clearance. Failed TRX
`.buk/test-results/d01fbb1a93394322a2ec6fe0269434ea/k3nig_NULLPTRXDE_2026-10-12_23_25_31_net10.0.trx`,
full log and both summary/class audit are preserved in `.buk/budget-evidence/`.
P reran the exact selection with the variable absent. No policy/default or source change
was made for that failure.

The first `check` failed because the new worker/recorder ledger groups appeared before
their declared `base` dependency. Both groups now follow `base`; permissions and the
architecture verifier are unchanged. Initial failed log `check-g2-initial.log` is retained.
The only g2 tracked changes are the three overlap tests, this matrix and that ledger order.

The shared contracts are implemented with member evidence. Independent Tier C reviews,
combined jobs/fresh/incremental parity over bsum/50k, the full pre-check, S3, performance
gate and publication remain assigned to the coordinator/INT. No timing gain or final
integration clearance is inferred from this member-ready checkpoint.

## BUDGET-R1-01 repair checkpoint (13 October 2026)

Independent REV-BUDGET blocks ee07b2f5: canonical roots [0;2], 0/2 demand1,
query1 demands2 then0 and selects its first Error. Serial roots both return
[1;2;1]; controlled jobs2/8 incorrectly publish [0;1;0] for root0. Original
report/probe/log are copied unchanged under `.buk/budget-evidence/review-r1-original/`.
Own failing-before TRXs fee73db5c2f447d6a350b44ed286d3c1 and
99048a3941e0465e8e752ae91f6b7045 both executed3: one passed/two failed/zero skips.
The latter prints expected[1,2,1], actual[0,1,0]. No infrastructure exemption.

S5-R32 authorizes the exact corrected root protocol in the updated 59-line design
and QUERY-CYCLE-RESOLUTION1 decision. WorkerFlightResult.Complete/NeedsCanonicalResolution,
Capture/Resolve root scopes, dependency-only Demand, pending reverse closure and
scope-matched interruption replace naked-root Demand. Pending owners cannot publish
T even after swallowed interruption. Edges refer to actual flight generations.
Resolve uses the same registry/budget and inherited RunCanonical Map policy;
only the canonical caller supplies fresh private captures and publishes receipts.

Implementation/build/grants passed with zero warnings/errors. The first focused
Category=WorkerBudget proof is **37/37**, zero skips, TRX
`.buk/test-results/9e866b5b3c7040e098dd3c237dc0856e/k3nig_NULLPTRXDE_2026-10-13_00_55_11_net10.0.trx`;
summary `.buk/budget-evidence/budget-r1-01-core-summary.json`. Includes the original
controlled jobs1/2/8 multi-demand regression and all migrated legacy budget rows.
It is a bounded core checkpoint, not a FIXED or whole-contract clearance.

Registered WorkerFlightResolutionTests adds reordered/deep64/256 serial oracles,
both controlled owners, callback suppression, swallowed signal/disposal, root/mode
and escaped-child refusals, acyclic concurrency and completed shared work/read/diagnostic
receipts with Query first-crossing/terminal-work replay. Initial test compilation
failed only reserved F# identifier `parallel`; renamed to `useCaptures`, then full
rebuild passed zero warnings/errors (99.4 s), R2R published 11 assemblies (6.1 s).
Earlier formatter parse/authoring errors were corrected before the green builds.

**Expanded runtime remains failed:** the new run crashed with **Stack overflow**,
repeating110 synchronous demand/compute/Run frames inside the deep/reordered test.
Log `.buk/budget-evidence/budget-r1-01-resolution-tests-fixed.log`; aborted TRX
`.buk/test-results/bc3fb7b5a26c4015ba046137be1a75aa/k3nig_NULLPTRXDE_2026-10-13_01_05_05_net10.0.trx`
and its Sequence XML are preserved. Diagnostic summary lists27 passed legacy rows
before abortion; that is NOT a successful run or expanded48 clearance. The generic
inline callback stack is the owning next investigation; preserve the256-depth oracle,
never label this infrastructure or weaken depth coverage to claim success.

No post-R32 check, full delta API/native/query proof, fresh numeric, same-reviewer recheck,
FIXED, integration rebase, full suite or S3 clearance exists. Recent full compiler rebuild
requires grants before the next native/numeric proof. Five affected table rows stay open.
The next generation finishes the owning depth repair and all R32 work/lifetime/cancel
boundaries, then appropriate delta checks/check and FIXED candidate for REV-BUDGET.

## BUDGET-g3 bounded investigation (13 October 2026)

The R38 stack trace resolves to the synchronous `demand` -> `compute` -> `Run`
chain in WorkerBudget.fs: each unstarted dependency holds its parent's CLR frame.
The graph walks already iterate; changing them cannot remove that callback stack.
An explicit disposable continuation protocol was proposed to the coordinator
before any production API revision. No ruling or implementation is inferred here.

Existing nondeep WorkerFlightResolutionTests: **8/8**, zero skips, TRX
`.buk/test-results/9fe5fb34e77d441b82c94358cf30a519/k3nig_NULLPTRXDE_2026-10-13_01_18_53_net10.0.trx`.
Added two owned-dependency cancellation rows (Capture/Resolve) and an undrained
child refusal/recovery row. The same selection now executes **11/11**, zero skips,
TRX `.buk/test-results/b5f8d43d14f74664abb574bd853bac5a/k3nig_NULLPTRXDE_2026-10-13_01_22_08_net10.0.trx`.
Every canceled private prefix disposes once; rejected child publication drains
before a successful fresh retry; final active permits are zero. The test-only
incremental build reports zero warnings/errors; formatting passed. Both runs use
heavy.ps1 -Slots 1 with processor count uncapped and Production selected by absence
of BUK_VERIFY. Logs and actual TRX summaries are under `.buk/budget-evidence/`.

The deep/reordered rows were deliberately excluded to investigate independent
boundaries safely. Neither selection clears the preserved 256-depth stack failure,
the expanded contract, check, FIXED, review, integration, publication or S3.

## BUDGET-g3 R40/R43/R51 owning continuation proof

R40 replaces every opaque flight callback overload with WorkerFlightStep/Task and
opaque single-use Demand descriptors. One iterative frame stack drives the same
registry/graph; private factory, Advance and Dispose ownership never replay an
arbitrary callback. Parent edges remain through child disposal until resume.
Pending/cancel/live checks after disposal precede publication. R51 moves root entry
to one ambient guard across all registries/budget instances, preserving independent
external contexts. The 60-line design, decision row and existing architecture owner
record this contract; no new executor, cache, production file or generic Map route.

- Initial migrated source proof **51/51**, zero skips, TRX
  `.buk/test-results/b189a552b887486fb4bb93d40e523b63/k3nig_NULLPTRXDE_2026-10-13_01_43_40_net10.0.trx`:
  original P1, controlled/reversed roots, unchanged 64/256 oracle and all legacy rows.
- Expanded R40/R43 proof **72/72**, zero skips, TRX
  `.buk/test-results/86c3e669adcc4330a8b93b33e37ed53e/k3nig_NULLPTRXDE_2026-10-13_01_54_31_net10.0.trx`:
  jobs1/2/8 at 4,096-deep acyclic/cyclic duplicate roots with exact factory/step/disposal
  counts; factory/Advance/Dispose failure/cancel cleanup and retry; descriptor misuse;
  child construction; blocked cycle disposal, cancellation during disposal; throwing
  cleanup precedence; cycle-callback fail/cancel; distinct-token canceled waiter;
  full shared reads/diagnostics/work after private scratch disposal and first crossings.
- The sibling root guard's **failing-before 0/2**, zero skips, TRX
  `.buk/test-results/60d876681f054b999463222985628a1d/k3nig_NULLPTRXDE_2026-10-13_02_02_34_net10.0.trx`:
  changing registry or budget allowed nested root entry. Neither required refusal threw.
  This is an owning contract failure, not infrastructure; its full log/summary is kept.
- Final core **77/77**, zero skips, TRX
  `.buk/test-results/974d70ca39114acb92efd46ff452d35d/k3nig_NULLPTRXDE_2026-10-13_02_07_28_net10.0.trx`:
  includes repaired direct/child/cleanup roots across registries/budgets, stale child
  contexts with zero started factories, and external overlapping roots (peak2/active0).
- Final API selection **563/563**, zero skips, TRX
  `.buk/test-results/4e90f2f0446847dcb45518177569924a/k3nig_NULLPTRXDE_2026-10-13_02_15_21_net10.0.trx`:
  workers/query/architecture/FactProducerGate/CLI, real jobs1/2/8 emission rows,
  configuration and host/request neighbors. All compiler/test inputs match final core.
- Fresh `.buk/budget-evidence/numeric-g3/{cache,keys}` grants passed after one ordinary
  grant pass and prepared twenty libraries. Strict Production numeric remains pending.

All above runtime proofs name this worktree's Release assembly. Explicit job runs use
heavy.ps1 -Slots1 with processor count uncapped and Production by absent BUK_VERIFY.
Successful source/test builds report zero warnings/errors; format passed. TRX summaries
and raw logs are in `.buk/budget-evidence/`. Test-authoring parse, Assert delegate, let-order,
Task overload and lambda-indent failures are retained; they are compilation failures,
not runtime proof. The corrected scope fixture uses named callbacks. No stack tuning,
smaller depth fixture, generic delegate replay or golden update was used.

The source mechanism and owning API are qualified at this checkpoint; native/parity,
corpus, fresh strict numeric, final check and the same reviewer delta remain required.
Affected rows remain open pending those obligations; no FIXED or review clearance yet.

The subsequent native/parity run executed **1,579 passed / zero failed / zero skipped**
but is **INVALID publication evidence**: the writer edited this matrix while tests were
active, and the harness refused test evidence because tracked content changed. This is
an evidence-authoring failure, not infrastructure or native clearance. Preserve TRX
`.buk/test-results/5dddb1f36e1b48589aa1f0cac2e4c804/k3nig_NULLPTRXDE_2026-10-13_02_18_32_net10.0.trx`
and `.buk/budget-evidence/budget-g3-native-parity.log`. Rerun the same selection with
ALL tracked files frozen, including documents/records. The Release build stamp was
retained; no code/test input changed and no assertion/golden is relaxed. Corpus,
fresh strict numeric and final qualifying check remain open for the successor.

## BUDGET-g4 completed qualification (13 October 2026)

G4 continued qualification only under S5-R55. Source/test/contract inputs are unchanged
from `1d4cf72e59af874b20bdec44265dde42c77ce779`, Git tree
`35b6ce6ad6ed34e055d8920af2704089cad9039b`. G4 changes this evidence record only.
Every tracked file stayed frozen until each harness and wrapper returned completion;
no test, golden, budget, default, scheduler or production source was changed.

- **G4A — preserved authentic owning proof:** g3's final core **77/77** and API
  **563/563**, zero skips, remain the matching source/test proof. They were inspected,
  not rerun. Core classes are WorkerBudget 37 and WorkerFlightResolution 40; API includes
  those, configuration 6, emission 4, architecture 1, Query 92, recorder 2, FactProducerGate 28,
  CLI 129, request 16, host 18 and the recorded numeric/architecture neighbors.
  Their exact TRXs and summaries are listed in the g3 section above.
- **G4P — accepted exact native/parity rerun:**
  `Category=Native|Category=PerfParity|Category=IncrementalParity`, **1,579/1,579**,
  zero failures/skips, 100 executed classes. TRX
  `.buk/test-results/d51fc69441944ff186981ddf1bdba449/k3nig_NULLPTRXDE_2026-10-13_02_39_34_net10.0.trx`;
  log `.buk/budget-evidence/budget-g4-native-parity.log`, summary
  `.buk/budget-evidence/budget-g4-native-parity-summary.json`. Actual classes include
  WorkerEmission 4, IncrementalParity 25, BorrowRelationNative 57, Backend 15 and
  MaterializationParity 1. Harness explicitly issued `PASS test-evidence`; wrapper
  exited 0 at 02:45:44 local. Heavy Slots1, processor count uncapped,
  MSBUILDDISABLENODEREUSE=1 and BUK_VERIFY absent; private cache/key directories.
  The prior 5dddb1f3 run remains INVALID and does not supply this clearance.
- **G4C — accepted whole corpus:** `Category=Corpus`, **4,819/4,819**, zero
  failures/skips: all sixteen shards total 4,791, CorpusHeader 27 and CompileHost 1.
  TRX `.buk/test-results/f543fac25a2c4dbcb083e79947b3cb18/k3nig_NULLPTRXDE_2026-10-13_02_46_14_net10.0.trx`;
  log `.buk/budget-evidence/budget-g4-corpus.log`, accepted harness evidence
  `.buk/budget-evidence/budget-g4-corpus-evidence.json`, class summary
  `.buk/budget-evidence/budget-g4-corpus-summary.json`. Ordinary heavy default two
  slots, processor count 2, MSBUILDDISABLENODEREUSE=1 and BUK_VERIFY absent.
  Harness accepted evidence and wrapper exited 0 at 02:50:08 local.
- **G4N — fresh private strict Production numeric:** used the R55-authorized
  newly empty-before-grants g3 pair `.buk/budget-evidence/numeric-g3/{cache,keys}`.
  Its g3 grant pass prepared 20 libraries; authentic log
  `.buk/budget-evidence/budget-g3-grants.log`. Every subsequent build reports reuse;
  no compiler rebuild invalidated the grants. `numeric-policy -Strict` completed
  through ordinary heavy with the same processor/environment settings as G4C.
  Report `.buk/budget-evidence/numeric-g3/production-strict-g4.json`, SHA256
  `fda65335f9af88e363164e359098fd55d10e07f329e55402d4ee9c17e399389d`;
  log `.buk/budget-evidence/budget-g4-numeric.log`, summary
  `.buk/budget-evidence/budget-g4-numeric-summary.json`. Strict/compliant true,
  39 sources, zero violations/file diagnostics/unqualified sources, all 40 target
  qualifications pass. Exact mirWork **5,344,379**, distinct **1,019,595**; zero delta.
  Harness and wrapper exited 0 at 02:50:43 local. Target qualification supplies no
  Linux native execution claim.
- **G4S — completed owning check:** `.buk/budget-evidence/budget-g4-check-qualification.log`
  passes truth, format, buildreuse, architecture, architecture gates **33/33**,
  ten tracked locks, scalars and diff-check. TRX
  `.buk/test-results/88ac22fe936f4f6e98df8723be020761/k3nig_NULLPTRXDE_2026-10-13_02_52_21_net10.0.trx`.
  This record is frozen for a final check after its edit; the coordinator's FIXED
  event carries that final log and the exact clean, pushed commit/tree identity.

All runtime TRXs name this worktree's Release Buk.Tests assembly. Source provenance,
40 affected source/test/registration file hashes, test-assembly SHA256, standards hashes
and the copied Release stamp are preserved in
`.buk/budget-evidence/budget-g4-source-provenance.json` and `budget-g4-release-stamp.json`.
Original P1 failures, the real synchronous-depth crash, sibling-root failing-before
probes and invalid doc-edited native run remain preserved. T5.1 has no timing acceptance
and no speed claim is made. The repair is qualified for the same independent reviewer's
delta recheck; no self-clearance, integration/rebase, full-suite, S3 or publication occurred.

## BUDGET-R2-01 test-adequacy correction (13 October 2026)

Independent r2 resolved the production cycle defect with its 3,072 serial-DFS graph
comparisons and found no production defect. It blocked the receipt fixture's claimed
first-crossing proof: summing its root-0 amounts gives 12, but repeated distinct key 9
charges make the actual total 6. Old limits 11/12/13 never return Capacity. The original
fixture, report, independent probe/log, graph oracle and reviewer TRX remain unchanged
under `.buk/budget-evidence/review-r2-original/`; the former g3/g4 green counts do not
clear that missing regression. This section supersedes their first-crossing adequacy claim.

Only `WorkerFlightResolutionTests.fs` and this record change. The existing fixture pins
complete serial terminal products against explicit values, ordered work/read receipts
and diagnostics, then compares Capture/Resolve products at jobs 1/2/8. Root 0 retains
[(0,1);(9,3);(1,1);(9,3);(2,1);(9,3)] in order (raw 12, distinct 6); root 2 retains
[(2,1);(9,3)] (distinct 4). The single shared child's factory/disposal still execute once.
The real Query owner alone deduplicates request work; no duplicate accounting algorithm,
production mechanism, budget or verifier was added or changed.

Each row below runs against both serial and Capture/Resolve products at all three job
counts. Capacity equality asserts the complete Key=`cycle-terminal-work`, Limit=`mir-work`,
Maximum and Observed record, exact RequestWork and exact captured terminal receipt prefix.
The crossing charge stays in the terminal prefix, including any preceding repeated key 9;
later receipt charges and post-replay publication/diagnostics/counter effects are absent.
Noncapacity rows explicitly return Failed[1;2;1], retain the complete ordered receipt,
publish one sentinel with exact terminal diagnostics and increment its counter once.

| Root | Maximum | Exact outcome | Observed request work | Terminal receipt entries |
| --- | --- | --- | --- | --- |
| 0 | 0 | Capacity | 1 | 1 |
| 0 | 1 | Capacity | 4 | 2 |
| 0 | 3 | Capacity | 4 | 2 |
| 0 | 4 | Capacity | 5 | 3 |
| 0 | 5 | Capacity | 6 | 5 |
| 0 | 6 | Failed[1;2;1] | 6 | 6 |
| 0 | 7 | Failed[1;2;1] | 6 | 6 |
| 2 | 0 | Capacity | 1 | 1 |
| 2 | 1 | Capacity | 4 | 2 |
| 2 | 3 | Capacity | 4 | 2 |
| 2 | 4 / 5 / 6 / 7 | Failed[1;2;1] for each | 4 | 2 |

**R2A — authentic current owning proof:**
`Category=WorkerBudget|Category=QueryWorkRecorder|Slice=query`, **171/171**, zero failures
or skips. Actual classes: WorkerBudget 37, WorkerFlightResolution 40, Query 92, recorder 2.
All three amended receipt theory rows jobs 1/2/8 passed: 84 replay executions assert 48
complete Capacity records and 36 exact domain failures, with the prefix and suffix checks
above. TRX `.buk/test-results/0ea92426c6c948a39c3618fe2352e2c2/k3nig_NULLPTRXDE_2026-10-13_03_18_27_net10.0.trx`;
accepted harness evidence `.buk/budget-evidence/budget-r2-focused-evidence.json`, log
`budget-r2-focused.log`, class summary `budget-r2-focused-summary.json`. Explicit jobs
use heavy Slots1/uncapped processors/MSBUILDDISABLENODEREUSE=1/BUK_VERIFY absent/private
stores. All tracked files remained frozen through harness acceptance and wrapper exit 0.
Only Buk.Tests rebuilt incrementally, zero warnings/errors; the compiler and R2R reused.
Formatting changed only the owning test file; all 243 production F# files were unchanged.

**Historical unchanged-production evidence:** G4P 1,579 native/parity, G4C 4,819 corpus,
G4N strict Production mirWork 5,344,379/distinct1,019,595/zero violations, its private grants
and G4A 563 API remain historical evidence for unchanged production. They are not new
test-assembly qualification and do not substitute for R2A. Every one of 331 tracked
production compiler/Std/registration SHA256 entries still matches 663c8f47; mismatches 0.
No new grants/numeric or broad native/corpus rerun is needed under the exact test-only
repair authorization. Before-manifest `.buk/budget-evidence/budget-r2-unchanged-production-before.json`
and current `.buk/budget-evidence/budget-r2-provenance.json` bind that complete comparison
and version the changed test source/assembly explicitly:

- Test source old `b428649fccf8938f6af68cc8a376f7baf8fa923d56bf968105364b36ec22f84c`,
  new `085356c2bc73644c182ce31711f8e8f8bc614ec8365a61419224e03d2282582b`.
- Test assembly old `654eacdb47c5b2e28e71089b4c6275e244e7635abc4c5fc13d713b648998b9db`,
  new `137bf2809a7f77881d682de469f2cda1927fd08073e7766c071d888e6c8ba3dc`.

**R2S — frozen final check and identity:** the FIXED R2 event binds the completed
`.buk/budget-evidence/budget-r2-check-final.log`, its actual architecture-gate TRX and
the exact clean, pushed candidate identity after checking this frozen record. Same
REV-BUDGET recheck remains pending; no independent clearance, integration/rebase,
full suite, S3, publication or broader current-test-assembly claim is made.
## BUDGET-DELTA R77 source checkpoint (13 October 2026)

Independent r3 cleared e7e674b1 exactly. R77 unfreezes this separate scoped delta after
an independent actual-source LRU/budget inversion at capacities 1/2. The original
FRONT abort remains unattributed. No prior clearance applies to this new source.

| R77 item | Owning implementation / required proof | Disposition |
| --- | --- | --- |
| Synchronous wait owner | Both Await overloads share surrender and uncancelable restore; cancellation before/delegated wait only, never after resource acquisition | passed G5W/G5A; five exact synchronous scenarios plus existing Task/flight neighbors |
| Products wait | work.Workers.Await inside existing cache-wait measurement | passed G5W/G5A; capacities 1/2 success/owner failure/cancel, original exception identity, exact typed request cancellation and retry |
| Facts wait | Explicit Workers in source-free preparation/overlay and existing import-facts-wait measure | passed G5W/G5A; real dependencyOverlay injected-owner capacities 1/2 |
| Selection wait | Retained SelectionIndexes.Table pairs table and actual request Workers; computed None has neither gate nor budget | passed G5W/G5A; real prepareConsumerImports selection-index injected-owner capacities 1/2 |
| All callers | CompilationWork.Workers through PackageCompilation, NativeBuild and source-free process route; existing standalone fixture budgets explicit | passed G5A; driver 21, memo 10, imports 72, wire 37 and capsule 32 plus CLI/host/request neighbors |
| Failure/cancel/lifetime | Nested restore, waiter cancellation without retiring owner, acquired-gate cancel race, Active0/Peak bounded/miss once/retry | passed G5W/G5A; all 17 new rows, unchanged cleanup/retry/retention assertions |
| Qualification | Current focused workers/memo/facts/index/query/driver/source-free neighbors, new private grants, strict Production numeric and check | passed G5W/G5A/G5N/G5S; fresh independent delta review remains pending |

Raw evidence under `.buk/budget-evidence/lru-r77/`:
- Original independent report/probe/log copied unchanged; source-before.json binds
  the eight unchanged relevant source hashes to e7 and INT85b.
- Own warning-free actual-source before probe: capacity1 active1/peak1 and capacity2
  active2/peak2, both blocked before waiter cancellation, miss1/action0. Cancellation
  releases permits and owner completes once; final active0, miss1/action1, retry hit,
  retained1. lru-budget-before.fsx/log. Exit0 proves the counterexample, not a fix.
- build.log: all production projects compiled without warnings/errors; six test
  authoring errors (artifact/product type, callback result inference, list overload).
- build-02.log: four private artifact field-access errors, zero tests executed.
  Corrected the fixture through existing materialize, without widening private fields.
- format-03.log/build-03.log: ordinary `pwsh ./tools/buk.ps1 build` selected a full
  rebuild internally after failed stamp invalidation; 0 warnings/errors, 132.9s.
  No explicit -Full/-Rebuild, full suite or S3 was invoked. Current source builds.

The design remains 60 lines; JOBS1 and existing architecture lifetime record R77.
One scheduler/LRU/measurement owner remains, with no Task.Run wait adapter, global
fallback, request budget stored on a process memo, new pool, key/capacity/work/default
change, native R69 copy or second rebase. At the coordinator-approved context boundary,
BUDGET-g4 rotates before starting the whole runtime/neighbor/grants/numeric/check
qualification. Successor owns that complete proof and fresh medium review; no READY,
CLEAR, minimum source copy or integration action is authorized from this checkpoint.

## BUDGET-g5 R77 scoped qualification (13 October 2026)

G5 continued the already-written `fc69cd0c` wait repair without redesign. Its only
test-source correction places the product fixture inside the caller's existing Query
evaluation envelope. Query remains on each request's own caller; its replay guard is
unchanged. That envelope preserves the original ordinary exception and translates
the owner's cancellation to the exact `CompilationCancelled` result, as production
does. No additional production source changed during this qualification.

- **Preserved actual failures:** initial new17 TRX `ac91a1a946314af688719a35d4f2d933`
  executed 11 passed / 6 failed / zero skipped: product hits correctly refused stage
  replay outside Query evaluation. After adding the ordinary query envelope, TRX
  `5515589a7cd74b04962389dc3962783e` executed 15 passed / 2 failed / zero skipped:
  the old thrown-cancellation oracle mismatched Query's typed cancellation result.
  The corrected oracle pins that exact result and the original canceled request;
  no production guard, timeout, scenario, counter or retry assertion was relaxed.
  Raw logs and summaries remain under `.buk/budget-evidence/lru-r77-g5/`.
- **G5W — all new runtime rows:** **17/17**, zero failures/skips; own Release
  assembly, TRX `.buk/test-results/7bb40a34b7c84fdd899bd696947343f2/k3nig_NULLPTRXDE_2026-10-13_06_47_50_net10.0.trx`.
  WorkerBudget 7 (five synchronous outcomes and two physical waiter-cancel rows),
  import facts/index 4 and actual product memo 6. Successful inversion rows complete
  without canceling waiters, with one successful producer/action, exact hit/retry,
  retained count 1, final Active 0 and Peak bounded by the injected capacity 1/2.
  Owner failure/cancel retires that attempt and permits exactly one successful retry.
  Nested catch/finally restores its permit; acquired-gate cancellation releases the
  gate through the original LRU finally before retry. The product fixture materializes
  opaque artifacts through the existing API; its tiny payloads qualify coordination,
  while actual semantic/native admission is covered by G5A.
  Harness `PASS test-evidence` and wrapper exit 0 at 06:47:54 +04:00;
  `new17-03.log`, `new17-03-evidence.json`, `new17-03-summary.json`.
- **G5A — complete focused owning neighbors:** **797/797**, zero failures/skips,
  28 actual raw dotted classes; TRX
  `.buk/test-results/88da63e537264d51b780753eef8f4567/k3nig_NULLPTRXDE_2026-10-13_06_50_10_net10.0.trx`.
  Filter: `Slice=workers|Category=QueryWorkRecorder|Slice=query|Slice=architecture|FullyQualifiedName~FactProducerGate|Slice=cli|Category=LibraryCache|Category=ImportFacts|Category=Driver|FullyQualifiedName~LibraryCompilationMemoTests|FullyQualifiedName~ImportAdmissionTests|FullyQualifiedName~CapsuleDispatchTests|FullyQualifiedName~WireClosure`.
  Census: WorkerBudget 44, flight 40, configuration 6, emission 4, Query 92,
  recorder 2, library cache 55, library memo 10, ImportFacts 13 plus its T2 33
  (**46**), ImportAdmission 26, wire T3 33 plus hostile 4 (**37**), driver 21,
  capsule 32, CLI 129, host 18, request 16 and FactProducerGate 28, with the
  remaining architecture/numeric neighbors. Native jobs 1/2/8 emission, exact
  receipt first crossings and all 17 new rows run on the final test source here.
  Harness accepted evidence; wrapper exit 0 at 06:52:28 +04:00;
  `neighbors.log`, `neighbors-evidence.json`, `neighbors-summary.json` and
  `neighbors-census.json` (full raw class names/row outcomes/own assembly paths).
- **G5N — fresh private grants and strict Production numeric:** newly empty
  `.buk/budget-evidence/lru-r77-g5/numeric/{cache,keys}`, one grant pass and
  20 prepared Std libraries; `grants.log` accepted at 06:49:46 +04:00. Compiler
  and R2R reused thereafter. Strict report `numeric/production-strict.json`, SHA256
  `74795b4fdace1403ec8da972f7f7819ad1f9f88cb8f00924a1219d3adab9f740`,
  has 39 sources, zero violations/file diagnostics/unqualified sources and all
  40 qualifications passing. Actual mirWork **5,344,379**, distinct **1,019,595**;
  zero delta. `numeric.log` wrapper exit 0 at 06:53:07 +04:00;
  `numeric-summary.json`. Target qualification supplies no Linux native claim.
- **G5S — current qualification check:** `check-qualification.log` passes truth,
  formatting, Release/R2R reuse, architecture and its **33/33** gate tests,
  ten tracked locks, scalar generation and diff-check. TRX
  `.buk/test-results/d287979ffbb7415f8e51cc8ccbdf76be/k3nig_NULLPTRXDE_2026-10-13_06_55_25_net10.0.trx`;
  wrapper exit 0 at 06:55:49 +04:00. The frozen final records check and clean pushed
  identity are bound in the READY BUDGET-DELTA event and ignored final proof report.

Every run froze all tracked files until both harness and wrapper returned. G5W/G5A
used heavy Slots1 with DOTNET_PROCESSOR_COUNT and BUK_VERIFY absent; grants/numeric/check
used ordinary heavy slots with processor count 2 and BUK_VERIFY absent. The wrapper
kept MSBUILDDISABLENODEREUSE=1. No full suite, S3, publication, second rebase, native
authority or Meta change ran. No timing gain or FRONT-abort attribution is claimed.

`source-qualified.json` records 8,558 tracked proof paths before G5A/G5N/G5S; every
hash remained equal through that qualification, including all 300 compiler/Std
source/registration paths. IL compiler and its test-directory copy both SHA256
`a8ab1adb349e8ad8c990a0c6ba3c7716c0b5e38c37418e59cab8abf8eea32bac`;
test assembly `2f4cafeb3a945a29d0002d46a758a5e95ea4da5dd1ac398cbca274f2e2dd56e6`.
Final provenance versions subsequent record-only changes separately. Historic e7
563/API, 1,579 native, 4,819 corpus and r3 clearance remain exact-source history;
they do not substitute for this new delta's G5 proof or its fresh independent review.
