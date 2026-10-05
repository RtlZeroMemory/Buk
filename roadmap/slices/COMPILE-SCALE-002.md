# COMPILE-SCALE-002: measured compiler and corpus throughput

| Field | Value |
| --- | --- |
| Lane | C (compiler throughput) |
| Minimum review tier | C |
| Depends on | COMPILE-SCALE-001; WARM-BUILD-001 (landed) |
| Profile | stdlib-core |
| Status | landed (5 October 2026): the delivered scope in [Landing](#landing-5-october-2026); the unmet throughput and latency targets moved to [COMPILE-SCALE-003](COMPILE-SCALE-003.md) |

## Goal

The owner requested this work on 4 October 2026: start from `origin/main`,
measure compilation and its bottlenecks before optimizing, pursue at least a
20x compilation speedup, make the test corpus significantly faster, and open a
PR with the results. This authorization advances the consolidated performance
work previously awaiting an owner decision. It concerns compiler throughput,
not generated-program performance.

The owner also explicitly authorized broad architectural corrections and independent
skeptical verification. Follow the designed semantic owners: consolidate repeated
facts and analyses when measurements and preservation evidence justify it; retain
independent admission checks against hostile inputs.

## Owners and constraints

Use the existing `buk.ps1 scale`, `measure` and `test` paths. Measure native
cold, warm and edited builds separately; cache hits never count as a cold
compilation. Start with the ranked work in
[COMPILE-SCALE-001](COMPILE-SCALE-001.md),
[WARM-BUILD-002](WARM-BUILD-002.md),
[VERIFY-CONSOLIDATE-001](VERIFY-CONSOLIDATE-001.md) and
[R2R-BUILD-001](R2R-BUILD-001.md). Implement only changes supported by current
profiles, retaining one production owner and every verification boundary.

[Borrow contracts and scheduler](../../compiler/borrow-solver.md),
[MIR](../../compiler/mir.md),
[projection admission](../../compiler/projection-interface.md) and
[LLVM emission](../../compiler/llvm-backend.md) own their semantics. Internal
tables retain their current snapshot, authority and work-budget lifetimes;
iteration snapshots and diagnostic order stay unchanged.

## Measurement and acceptance

- Baseline: `5ae17dfc8ef7db29c92004c53c55c7c9b37ea497` on the shared Windows
  development machine; preserve raw samples, compiler binaries and stack traces
  under `.buk/perf/`.
- Benchmark bsum and the existing seeded 1k, 5k, 20k and 50k scaling programs;
  retain output/model checks and private compiler/key caches. Compare base and
  candidate in at least three interleaved rounds, reporting wall time, CPU,
  allocation, peak memory and phases. Exclude profiled samples from speed ratios.
- Run the identical corpus filter before and after; report executed counts,
  failures and elapsed time. Do not remove, weaken, skip or rewrite expectations
  to improve throughput.
- For each algorithm change, cover changed-input invalidation, recursion,
  generics and negative neighbors at the owning tests. Keep malformed
  HIR/MIR/projection rejection coverage.
- Compare object bytes, executable bytes, `.bki` section content and diagnostic
  results. Process signatures are independently nondeterministic.
- The report must distinguish total compilation from individual phase gains,
  cold compilation from reuse, and achieved results from the 20x target.
- Finish focused tests, `check`, independent tiered review and the required
  terminal validation before claiming clearance. Open the PR through `slice-pr`;
  the owner's request ends at a reviewable PR, without landing it.

## Implementation and qualification surface

- Share completed immutable MIR conformance/provenance/dominance and borrow graph
  facts; keep frozen versus demanding borrow queries distinct. Preserve SCC
  snapshots, duplicate-ID overwrite behavior, constant-sensitive budget schedules,
  call order, phase verification and malformed-input rejection.
- Extend the existing authenticated package store with exact physical executable
  receipts. Qualify cold miss, unchanged hit, source/dependency/policy/grant
  invalidation, corruption, role substitution, UTF-8 encoded size boundaries,
  work replay and diagnostic verification bypass. Captured lazy semantic
  inspections must survive subsequent source edits and staging deletion.
- Remove repeated native discovery processes and content hashing where live file
  sharing/identity proves equality. Qualify PATH ordering, replacement with equal
  size/timestamp, junction retargeting, named streams, failed opens, parallel
  lookups, disposal and absolute idle lease expiry. Retain fresh prelaunch hashes.
- Preserve completed benchmark samples before evidence guards can fail; reject
  mixed warm dependency hits/misses and failed cache publication. Compare complete
  non-BKI filenames/bytes and bounded canonical BKI sections. Name-aggregated
  phase groups may overlap inclusive dependency/root spans; do not claim an exact
  wall-time partition from them.

Profiles before these changes located repeated MIR verification/materialization
and rendering in the large root, and native tool discovery/hashing and projection
admission in the actual corpus. The retained LLVM gate accounted for only about
1.4 seconds of managed wait in a 60-second corpus trace; removing it was not
supported. Guarded admission-owned public conformance comparisons and immutable public
capsule inputs now avoid repeated preparation while preserving combined checks
and work budgets. ABI planning seals its completed product directly; hostile
raw plans still pass full replanning admission. The shared MIR driver and query
work recipes are incremental foundations; stable per-body rehydration, persistent
queries and R2R remain unfinished.

The latest qualified single-round 50k sample, with adjacent Primitive borrow
certificates, is `.buk/perf/scale-50k-borrow-certificates-001/results.json`:
all six artifact/runtime checks passed. Compiler original/candidate cold is
84.46/41.57 seconds; edited 80.50/39.24 seconds. Candidate cold/edit allocations
are 42.21/40.60 GB versus 117.04/114.54 GB. Cold peak is 1362 MB versus 1047 MB;
edit peak is 1381 MB versus 1046 MB. Peak retention still needs qualification.
The warm ratio measures exact physical root reuse. Cold/edit gains remain
approximately 2.0x/2.1x; three frozen paired rounds and the unchanged corpus
must replace these provisional ratios before the PR is presented as ready.

Weak-key lineage facts now consolidate raw function structure and ordered source
observations. Primitive-to-CodegenReady borrow certificates are implemented
with exact root/callee observations, immutable environment guards, fresh root
call memos and zero crossing-owner invocation eligibility. Full admission
publishes proofs; raw/hostile entry always derives them afresh. Counter and
strengthened invalidation qualification passed 150 focused tests. Every eligible
Ready root reused its proof in that 50k pair; its allocation tail fell from
4.97 to 2.52 GB against the preceding shared-structure sample. A broader exact-input
proof collection across phases and fresh candidate sessions is now being
qualified, including shared-value graph guards and edited-object parity.
Stable payload relocation, shifted-ID reuse and physical-process edited reuse
remain unfinished. The 20x target and sub-millisecond edited builds
have not been achieved.

The wider exact-input proof implementation passed 329 focused borrow/query/CLI/
architecture tests. `.buk/perf/scale-50k-portable-phases-001/results.json` passed
all six native artifact/runtime cells: compiler cold original/candidate
84.63/41.12 seconds, edited 78.75/38.46 seconds. Candidate allocation is
40.32/38.79 GB; peak 1329/1380 MB versus original 1021/1017 MB. This remains a
single-round provisional comparison and retains the peak-memory regression.
Primitive proof hits are 5230/5640 cold and 4965/5361 edited; Ready reuses all
5640/5361 roots. Physical processes still carry no previous edited session.

Real retained edits exposed the ratified GRANT-SCOPE-001 blocker: an ordinary
application source edit staled its Std grant. Its current worktree repair moves
the sole scope owner into Buk.Project, shares compiler build identity with the
memo, recomputes all requests and downward closures, and signs strict v5 records.
Numeric-policy authority state now shares one bounded image capture. Focused
authority/native memo qualification and real 50k/bsum edited-session measurement
are in progress. This is not landed GRANT-SCOPE evidence or final slice clearance.

Scope qualification passed 641 focused tests and the harness self-tests. Real
edited-session runs passed all work/object identity and input/grant brackets in
`.buk/perf/scale-50k-retained-scope-001` and `bsum-retained-scope-001`: 50k edited
codegen planning fresh/reused 29.44/24.76 seconds and 43.17/35.33 GB allocation;
bsum 929/643 milliseconds and 871/760 MB. Objects are separate (50k 8.92/9.38
seconds; bsum 323/327 milliseconds). These candidate-only, fixed-fresh-first
single samples establish correctness, not qualified causal speed ratios.

The next architectural step is same-phase complete function verification reuse
in retained candidates. Immutable full flow catalogs, ordered body-free headers,
root constants/protected-owner facts and the borrow owner's joint graph guard
protect successful receipts. First-root shared preparation remains fresh; the
initial subset excludes any work/substitution/normalization/failure/crossing
entry. Raw entry keeps the full verifier. The wider flow qualification passed
521 tests. Candidate-only fixed-fresh-first runs in `scale-50k-retained-flow-001`
and `bsum-retained-flow-001` measured edited planning fresh/reused 28.13/20.44
seconds and 867/590 milliseconds, allocating 43.22/29.42 GB and 871/703 MB.
Native objects remain separate: 50k 8.96/8.85 seconds, bsum 322/324 milliseconds,
with exact edited-object parity and valid input/work/authority brackets. These
single samples are not qualified causal speed ratios. Over 99% of unchanged
concrete function flow checks reused their accepted proof in the 50k edit.

Per-body lowering reuse now guards exact current verified HIR and its complete
resolved catalog/callback inputs, and records/replays actual hidden-local
allocation through SemanticContext. Global preparation, current source proofs,
application snapshot allocations, cleanup contracts and summaries remain fresh;
only successful whole SemanticGeneric admission publishes the pending products.
Conformance lookup now indexes ordered local/import headers once per fulfillment,
observing newly appended declarations before each lookup and preserving its
materialized candidate snapshots. Broader focused qualification passed 561 tests
(`167cef0a1dc64dfba0c2e8f502e61a50`), including generic snapshot allocator parity,
moved frontiers/origins, imported provenance-only rejection and dispatch neighbors.
Lowering/index candidate-only runs passed all native/runtime and edited-session
input/authority/work/object checks in `scale-50k-retained-lowering-001` and
`bsum-retained-lowering-001`: 50k fresh/reused edited planning 27.80/18.32 seconds,
41.89/26.99 GB; bsum 869/575 milliseconds, 870/696 MB. Objects remain separate:
50k 8.99/8.97 seconds and bsum 308/329 milliseconds. Lowering reused 5025/5026
and 73/74 bodies respectively, replaying 15296/155 hidden-local allocations.
These are single candidate samples, with fixed fresh-first controls.

The retained 50k diagnostic trace has zero lost events and all 12 compiler
operations completed. Its host envelope is invalid: post-conversion full JSON
validation exhausted memory. All 255 frozen input/image hashes still match on
recovery; raw reports and traces are retained in
`scale-50k-retained-lowering-profile-001`, with no speed ratio from that run.
The profiling harness now targets both native and session compiler invocations
through one command plan and validates converted traces by bounded streaming.
Whole-lifecycle CPU samples located repeated `functionsNow` application visits;
access inference was a small fraction. Exact existing application memos now
elide snapshot visits without skipping first publication or normalization work.
Focused borrow/query/FFI/CLI/architecture qualification passed 524 tests
(`0039226a29474153a0f3fd89df182e4f`), plus 21 summary tests after extending
recursive bottom/ceiling coverage to a dependent-extent catalog
(`e7a63c4c1b5b441c8dced7b71900b470`). The final profiler harness self-test
passed. Candidate-only `scale-50k-application-schedule-001` passed its three
native scenarios and retained edit controls: physical edit 36.11 seconds;
fresh/reused edited planning 25.65/16.90 seconds, 41.64/26.73 GB. The reused
summary sweep omitted 5,286,763 application visits; its 1052 application calls
include memo hits and final publication. `bsum-application-schedule-001` passed
all six native scenarios and retained edit controls, with reused planning 586 ms
and private native edit 4.07 seconds. These are single samples; no causal median
speedup or sub-ms edited build is established.

The diagnostic profile also located repeated ownership graph walks. Current-pass
complete-root Copy and cleanup classification sharing is implemented over frozen
actual catalogs, with separate concrete/body-bound Copy families and unchanged
miss traversal, cycle handling and capacity limits. Focused ownership, MIR,
borrow, query, FFI, summary, CLI and architecture qualification passed 666 tests
(`8d2773314ba94359a6a16361a4c4bb3a`), with zero failures or skips. Frozen
ownership runs passed all controls in `scale-50k-ownership-roots-001` and
`bsum-ownership-roots-001`: 50k physical edit 35.59 seconds, fresh/reused edited
planning 25.14/16.62 seconds, 40.64/26.70 GB; bsum reused planning 572 ms and
private native edit 4.10 seconds. These are single samples, with no isolated
causal speedup. A bounded-streaming bsum diagnostic trace passed all host and
input/image brackets in `bsum-ownership-profile-001` with zero lost events.

The canonical fingerprint owner now streams collections and reads generated
record fields directly, preserving tags, lengths, node limits and walk-local
type order. Six exact pre-change digest fixtures were captured from the old
owner with source/assembly hashes and TRX provenance in ignored performance
artifacts, covering heterogeneous collections, empty/null values, length
boundaries, UTF-16 and numeric encodings, and 200,000 nested options and singleton
lists. The compatibility/artifact/cache/borrow/query/CLI/architecture matrix
passed 615 tests (`556f28715d024571b51ae06d7999d318`). Frozen performance
qualification passed all frozen 50k and bsum controls in
`scale-50k-streaming-fingerprint-001` and `bsum-streaming-fingerprint-001`.
These single samples show lower retained-edit allocation (25.97 GB and 682 MB),
but no clear latency improvement: 50k reused planning 16.91 seconds and bsum
585 ms, with object emission separately 9.07 seconds and 305 ms.
Session timing now separates actual lazy import preparation from source binding
through existing diagnostic spans; focused query/CLI qualification passed 171
tests (`096e6eb9ef1746fdb83b5290d84ad9f1`). The bsum reused edit spends 365 ms
preparing imports and 20 ms binding source; the 50k edit spends 963 ms and
2751 ms respectively. No causal median or edited sub-ms speed is established.

Raw source metadata construction now shares one bounded six-table product through
opaque MIR phase facts, retaining duplicates and invalid flags while keeping
authentication, unsafe observations/consumption and the current generic function
domain fresh. Focused qualification passed 659 tests
(`cb7e922c1b7d4519a53c54527ea5a074`); expanded unsafe target/consumption,
ordered-row and current-executor import attribution coverage passed 538 tests
(`68b2657ed2bb44f195b1adc37238973b`). Performance measurement is pending.
CS-NATIVE1 was explicitly owner-ratified on 5 October 2026 after presentation
of its concrete artifact contract. Native partitioning is still unimplemented;
historical artifact parity remains enforced for the existing layout/policies.

## Owner-requested checkpoint, 5 October 2026

The owner requested that optimization stop and the current worktree be committed.
This checkpoint preserves implementation work; it is not final qualification or
permission to land. The 20x target and sub-millisecond edited builds remain unmet.

The latest qualified version passed 1,086 focused tests, with zero failures or
skips (`adea7a1a1ab7474fa979077b83a36aaf`). Its completed immutable-product work
includes shared authenticated import and dependency preparation, sealed MIR
fingerprints, reverse-dependency panic summaries, weak conformance indexes,
per-body HIR borrowed-local facts and persistent module-scope preparation.

Frozen candidate samples in `scale-50k-module-scope-shared-base-001` passed all
artifact, runtime and retained-session controls. The generated program has
49,641 lines: physical cold/unchanged/edit builds took 35.21/1.74/33.21 seconds.
Fresh/retained edited planning took 21.10/13.00 seconds and allocated
28.81/14.87 GB. Native object emission remains separate at 8.90/9.26 seconds;
the edited object's exact content identity remains unchanged. Cold/edit peak
working sets were 1,326/1,340 MB, so the existing retention regression remains
open. These are single candidate samples, not repeated paired speed ratios.

`bsum-module-scope-shared-base-001` also passed its controls: fresh/retained
edited planning took 494/270 milliseconds, object emission 293/295 milliseconds,
and the physical private edit 4.06 seconds. No sub-millisecond edited build is
established. A valid separate diagnostic trace, with zero lost events, is
retained in `scale-50k-current-architecture-profile-003`; profiled timings do not
enter speed ratios.

The final code changes move pure ordered block catalogs, CFG shape and dominance
to one weak exact-block-list owner with independent lazy demands, preserving
current function headers and fresh borrow analyses. Async observers now visit
original value occurrences in postorder without rebuilding trees; actual
transforms retain the canonical rebuild owner. The old graph and dominance
producers and redundant root point cache are removed.

Production assemblies built with zero warnings after these final changes.
Pre-change async and graph boundary suites passed 27 and 103 tests respectively.
The subsequent focused run stopped at test compilation: four calls retained a
removed argument and two assertions needed explicit types. Those test migration
errors are fixed and formatting passes, but tests were not rerun before the
owner's stop request. Three subagents completed static review without finding a
production defect; this is not executed or tiered clearance. The final CFG/async
changes have no qualified latency, allocation or live-version retention result.

Raw samples, captures, traces, TRXs and the detailed restart note remain locally
under `.buk/perf/` and `.buk/test-results/`, including
`.buk/perf/resume-architecture-research.md`. Final focused qualification,
50k retention measurement, repeated equivalent real-app comparisons, the
unchanged complete corpus, `check`, tiered review, S3 and a results PR remain
unfinished at that checkpoint. CS-NATIVE1 was subsequently owner-ratified on
5 October 2026; native partitioning is unimplemented and the branch is not landed.

## Ordinary-build continuation and feature stop, 5 October 2026

The owner requested continuation from `6ceef025f473e99d0e2461e4aa8079c9357b5067`
through the staged user-path plan, then requested a stop after the feature in
progress. This session stops at ReadyToRun delivery (Stage 2.1). Completed scoped
evidence is recorded separately:

- [Final CFG/async and ordinary baseline](../assessments/compiler-performance-user-path-2026-10-05.md): 1,115 focused passes and runnable ordinary-build telemetry; baseline cold/unchanged/private/public cells, work and memory. One baseline round overlapped self-tests; no causal historical ratios.
- [Object-only builds and receipts](../assessments/compiler-performance-object-only-2026-10-05.md): zero compulsory LLVM text, private schema v3, strict same-profile artifact/runtime parity, 216 focused passes and three interleaved rounds. 50k unchanged allocation fell to 466 MB; whole-root edits remain expensive.
- [Explicit development policy and lock owner](../assessments/compiler-performance-development-2026-10-05.md): machine `none` is an explicit profile, with exact cache policy and artifact-size prices; Windows concurrent lock verification/publication repaired at Loader. 254 focused passes and strengthened isolated regressions; three frozen cross-policy rounds, not same-policy speedup ratios.
- [ReadyToRun user compiler](../assessments/compiler-performance-r2r-2026-10-05.md): separate SDK publisher, guarded per-assembly/catalog reuse, pinned native Windows/Linux graphs and physical-image cache isolation. Windows 441 focused passes, harness self-tests, locked build, three same-source JIT/R2R ordinary rounds, actual compiler edits and concurrent cold/no-op publication. Nine GC runs do not justify changing defaults.

Latest R2R bsum cold/unchanged/private/public medians are
5.564/0.729/2.508/5.456 s; 50k cold/unchanged/private are 36.022/1.220/33.030 s.
The linked reports retain allocation, approximate managed live, private/peak
memory, package/borrow/emission counts, output publication and setup scope.
Unchanged requests still link and rewrite outputs; affected-body work is not
yet stable or bounded. No retained native host, true completed-product reuse,
body-query scheduling, native partitions or live-memory plateau is delivered.

Linux R2R execution is blocked before container build by the unavailable Docker
Linux engine. The throughput/latency targets remain unmet.

## Landing, 5 October 2026

The owner asked for this work to be reviewed, repaired and landed, and for the
remaining throughput work to wait until after the borrow fix round. The branch was
rebased onto the fix round's `258e6069`. Its reconciliation keeps the fix round's
borrow semantics where both changed one owner: `BodylessReading.borrowedPaths`
keeps PERF-DIAMOND's per-walk memo for every resolver, and the frozen/demanding
`BorrowShapeQuery` wrapper, whose only purpose was a narrower cache, is removed. The
fact-producer allowlist follows the moved owners without growing. Landing requires
`check`, a Tier C review and a `stdlib-core` S3 receipt for the rebased candidate.

**Landed.** The shared compilation driver, the authenticated executable and
library receipts (schema v3, object-only, no LLVM text), the shared admission,
wire and dependency preparation products, the MIR proof and receipt reuse
across phases and retained candidates, the shared CFG/dominance, ownership,
conformance and source-metadata products, the panic-summary worklist, streaming
fingerprints, the explicit `development` codegen profile, the Windows lock
publication repair, GRANT-SCOPE-001's scope owner (decision F3, strict v5 grant
records), native tool discovery and identity leases, and the ReadyToRun user
compiler ([R2R-BUILD-001](R2R-BUILD-001.md)) for Windows.

**Not achieved.** The 20x target, the faster corpus (no identical before/after
corpus comparison was run), sub-second bsum edits, a retained native host,
completed-link reuse for unchanged builds, body-level incremental work, native
partitions, Linux R2R execution and a retained-memory plateau. These are
[COMPILE-SCALE-003](COMPILE-SCALE-003.md), with the bottleneck analysis that
orders them. GRANT-SCOPE-001's hostile-matrix acceptance is not claimed here: it
still lacks an end-to-end application edit over a real Std graph, the bsum dogfood
row, an extern-without-request row and a grant copied from another target, and an
application that declares a builtin protocol name (for example `Option`) counts as
a requester, so its edits still stale the grant (fail-closed).
