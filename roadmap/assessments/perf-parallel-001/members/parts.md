# PERF-PARALLEL-001 member PARTS completion matrix

Single writer: PARTS-g1. Worktree `F:/Buk-worktrees/perf-parallel-001-parts`,
branch `slice/perf-parallel-001-parts`, base `2d5e2a3b`. Tier C surface: LLVM
partitions, symbols, ABI and cleanup budget. Scope/order: T5.7, T5.4, T5.5.
[Phase A design](parts-design.md). Controlling contracts: the
[slice](../../../slices/PERF-PARALLEL-001.md), compiler performance plan 4/5/10.1/10.6,
CS-NATIVE1/CS-NATIVE2, DS1, Sprint 4 R73/R100/R121 and Sprint 5 S5-R1/R3/R4/R5.

All rows are `open`: Phase A permits research and records only. No compiler
change, build, test, measurement, parity recapture or clearance is claimed.
Evidence will name this worktree's assemblies, exact commit, commands, TRX
executed counts and raw reports. Timings are indicative on a shared machine.

## Obligations

| Row | Contract or required evidence | Disposition | Evidence / acceptance |
| --- | --- | --- | --- |
| P7.1 | T5.7 baseline versus development, bsum private edit | open | Alternating A/B, N >= 5; llvm-emit, object size, link time |
| P7.2 | T5.7 baseline versus development, 50k private edit | open | Alternating A/B, N >= 5; same columns |
| P7.3 | T5.7 pricing acceptance | open | Priced table below, raw report identities, CPU/allocation |
| P7.4 | Default profile remains an owner decision | open | Report measured recommendation if justified; no unapproved default change |
| P4.1 | Sealed EmissionPlan from admitted Codegen only | open | New Codegen owner, fsproj dependency order, architecture ledger |
| P4.2 | Stable symbol names retain NativeSymbols ownership | open | Public/export symbols and .bki unchanged; no dense/order keys |
| P4.3 | Fixed hash buckets from function count | open | 1..256, power of two >= ceil(functions/64), exact hash spelling |
| P4.4 | Membership independent of jobs/declaration order | open | Jobs 1/2/8; unrelated insertion/reorder; stable keys |
| P4.5 | Threshold crossing deliberately repartitions | open | Zero/one functions, 64/65, power-of-two and 256-clamp boundaries |
| P4.6 | One support partition owns startup | open | Executable and library startup boundary |
| P4.7 | Support owns ABI anchors and llvm.used | open | Provided/required anchors, imported neighbors, symbol tables |
| P4.8 | Support owns runtime programs | open | Async, native-thread and callable runtime neighbors |
| P4.9 | Support owns allocator providers, globals and trap | open | No duplicate definitions; Windows/Linux IR facts |
| P4.10 | Content-named literals/duplicable helpers use linkonce_odr | open | Same-name same-content, target COMDAT, closure/reclaim neighbors |
| P4.11 | Original total cleanup work checked once in plan | open | Original 16,384 boundary, shared-helper dedup, cache-hit equivalence |
| P4.12 | Lowering consumes plan and partition | open | All unassigned callees external; only assigned bodies defined |
| P4.13 | Ordered multi-object LinkPlan | open | Stable support/bucket order across requests/jobs |
| P4.14 | Library receipts carry an ordered object set | open | Authenticated exact .bki/object membership and work; no path pairing |
| P4.15 | Same-policy fresh/incremental/serial/parallel byte parity | open | Ordered object hashes and executable bytes |
| P4.16 | Insertion below a bucket threshold changes <=2 objects | open | Unchanged neighboring function/helper/literal objects exact |
| P4.17 | Public ABI/.bki and runtime/cleanup preserved | open | Native execution, corpus, projection and cleanup assertions |
| P4.18 | T5.4 acceptance | open | Complete parity matrix green |
| P4.19 | Cross-partition behavior KILL | open | Report any inlining-dependent behavioral change; policy stays decided |
| P5.1 | Rebase once onto reviewed BUDGET integration | open | Coordinator-ordered commit and exact WorkerBudget API |
| P5.2 | Partition emissions take process budget slots | open | Peak active count <= budget; jobs=1 same production route |
| P5.3 | Context/module per partition, target machine per worker pooled | open | Disposal on success, error and cancellation; no global emission lock |
| P5.4 | Fixed indexed results; first error in plan order | open | Deliberately inverted completion order, earlier failing partitions |
| P5.5 | Cancel other workers without changing first error | open | Canonical-prefix settlement and caller-cancellation cleanup |
| P5.6 | Existing authenticated store gains role partition | open | Miss/hit, malformed/forged/wrong-role rejection; private stores only |
| P5.7 | Complete concrete-function/layout/ABI cache identity | open | One negative invalidation test per consumed identity input |
| P5.8 | Target/profile/toolchain lease/policy cache identity | open | Each changed field misses; same fields hit |
| P5.9 | Stable sliced identity avoids unrelated-root invalidation | open | Shifted IDs, imported/generic neighbors; one-body edit emits one bucket |
| P5.10 | Cache publication only for complete success | open | Failed/cancelled emission, interrupted publication and recovery |
| P5.11 | Link consumes ordered objects and completed-link receipt | open | Unchanged/missing/modified output; concurrent output-lock neighbors |
| P5.12 | Work/capacity, authority and backing policy preserved | open | Fresh/reused parity; no QueryExecutor writes from workers |
| P5.13 | Delete production single-module emission and .bki/object pairing | open | Added/deleted owner record and search proof; migrate all callers |
| P5.14 | Jobs 1/2/8 object/executable parity | open | Fresh and incremental for each job count, explicit job configuration |
| P5.15 | One-body edit re-emits one partition | open | partitions-emitted counter and ordered object comparison |
| P5.16 | T5.5 50k cold LLVM acceptance | open | <=2 s, measured same-policy; shared-machine indication distinguished |
| P5.17 | T5.5 edit acceptance | open | <=2 re-emitted partitions |
| P5.18 | Concurrent LLVM corruption KILL | open | Stop and report; two failed invariant approaches also stop |

## Required member evidence

| Row | Selection / acceptance | Disposition | Evidence |
| --- | --- | --- | --- |
| E1 | Native suites, runtime and cleanup outcomes | open | TRX executed classes/counts and exact assembly |
| E2 | Whole corpus | open | Through heavy wrapper; no edited inputs during run |
| E3 | Category=PerfParity | open | Goldens change only under attributed partition ruling |
| E4 | Category=IncrementalParity | open | Fresh oracle, exact outputs/work/capacity |
| E5 | Slice=architecture and FactProducerGate | open | New owner/sealed boundary assertions |
| E6 | Strict numeric policy | open | Grants after rebuild; Production mirWork 5,344,379 unless ruled work removal |
| E7 | Relevant M5 pathology fixtures | open | Native-phase price and no-regression evidence; known failures retained |
| E8 | Host bsum/50k private-edit before/after | open | scale -ViaHost, A/B N >=5, one heavy run at a time |
| E9 | check | open | Harness from assigned worktree; capped inner-loop environment |
| E10 | Final affected evidence | open | test -Affected or coordinator-authorized integration pre-check |
| E11 | READY identity and pushed branch | open | Every row evidence-backed; tree identity; branch then frozen |

## T5.7 pricing table

| Program / private edit | Profile | N | llvm-emit ms, median [min-max] | Object bytes | link-execute ms | CPU / allocated bytes | Disposition |
| --- | --- | --- | --- | --- | --- | --- | --- |
| bsum | baseline | 0 | unmeasured | unmeasured | unmeasured | unmeasured | open |
| bsum | development | 0 | unmeasured | unmeasured | unmeasured | unmeasured | open |
| 50k | baseline | 0 | unmeasured | unmeasured | unmeasured | unmeasured | open |
| 50k | development | 0 | unmeasured | unmeasured | unmeasured | unmeasured | open |

Historical input only: Sprint 4's packet reports host 50k private edit 18.1 s,
of which llvm-emit is 9.3 s. This is neither a T5.7 profile comparison nor a
Sprint 5 result. Sprint 4 symbol work changed objects under CS-NATIVE2's symbol
half; partition emission needs its own explicitly attributed golden transition.

## Phase A questions and recommendations

1. Fix the WorkerBudget emission API and policy spelling in GO. Keep one budget
   acquisition per emission worker and merge observations on the caller only.
2. Resolved by S5-R3: `FunctionKeys.digest`, first eight raw bytes interpreted
   unsigned big-endian modulo bucket count; policy `buk.native.partition.v1`.
   Count concrete emitted functions excluding support; support first, numeric
   buckets next, ordinal `FunctionKeys.text` within each bucket. Record decided
   CS-NATIVE2-PARTITION1 in the decision log with the owning T5.4 change.
3. Resolved by S5-R4: one attributed CS-NATIVE2 partition-byte transition;
   recapture affected goldens once on the settled combined implementation.
   PARTS supplies reviewed old/new hash proof; INT consolidates. Public ABI,
   .bki, runtime/cleanup, work/capacity and jobs/fresh/reused parity stay exact.
4. S5-R5: each explicit jobs probe uses existing heavy.ps1 with `-Slots 1` and
   uncapped child DOTNET_PROCESSOR_COUNT, preserving MSBUILDDISABLENODEREUSE=1.
   Ordinary heavy runs retain two slots; do not run two jobs probes concurrently.

No hypothesis has been tried or rejected; no task is killed or deferred.
