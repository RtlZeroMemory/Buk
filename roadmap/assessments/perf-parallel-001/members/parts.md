# PERF-PARALLEL-001 member PARTS completion matrix

Single writer: PARTS-g8. Worktree `F:/Buk-worktrees/perf-parallel-001-parts`,
branch `slice/perf-parallel-001-parts`, base `2d5e2a3b`. Tier C surface: LLVM
partitions, symbols, ABI and cleanup budget. Scope/order: T5.7, T5.4, T5.5.
[Phase A design](parts-design.md). Controlling contracts: the
[slice](../../../slices/PERF-PARALLEL-001.md), compiler performance plan 4/5/10.1/10.6,
CS-NATIVE1/CS-NATIVE2, DS1, Sprint 4 R73/R100/R121 and Sprint 5 S5-R1/R3/R4/R5.

Phase A is accepted; GO authorizes T5.7 then T5.4. T5.7 is measured below.
Current state is recorded by the latest generation section at the end of this
file (Muse PARTS-g5 review fixes); the obligations table below is kept reconciled
with those verified proof sections, and only rows whose remaining evidence is
owned outside this member (integration goldens/category runs, P5.16 timing, final
affected/READY gates) remain open.
Evidence will name this worktree's assemblies, exact commit, commands, TRX
executed counts and raw reports. Timings are indicative on a shared machine.

## Obligations

| Row | Contract or required evidence | Disposition | Evidence / acceptance |
| --- | --- | --- | --- |
| P7.1 | T5.7 baseline versus development, bsum private edit | done | Five alternating A/B host pairs at f9ebdf97; llvm-emit, object bytes, link below |
| P7.2 | T5.7 baseline versus development, 50k private edit | done | Same five pairs and exact runtime/input/host-route checks |
| P7.3 | T5.7 pricing acceptance | done | Priced table below; hashed raw records, CPU/allocation in summary.json |
| P7.4 | Default profile remains an owner decision | done | CODEGEN-DEFAULT1 proposed with prices; baseline unchanged pending explicit owner |
| P4.1 | Sealed EmissionPlan from admitted Codegen only | done | EmissionPlan Codegen owner seals from VerifiedCodegenUnit only; fsproj order and architecture ledger describe the final owner (g2/g3 sections, muse-g4 ledger wording) |
| P4.2 | Stable symbol names retain NativeSymbols ownership | done | NativeSymbols.functionTable remains the one symbol owner; public/export symbols and .bki unchanged across corpus/native executions; no dense/order keys |
| P4.3 | Fixed hash buckets from function count | done | R3 table/digest tests plus actual 65/71-function support+2-bucket emissions; g3 NativePartitions24/24 |
| P4.4 | Membership independent of jobs/declaration order | done | Declaration-order byte-parity fact (g3) plus muse-g4 jobs1/2/8 build census and insertion rows (P4.16); stable FunctionKeys only |
| P4.5 | Threshold crossing deliberately repartitions | done | NativePartitions count table covers zero/one,64/65, powers of two and overflow-safe256 clamp; g3 NativePartitions24/24 |
| P4.6 | One support partition owns startup | done | g4 actual Windows COFF support-only executable startup/library absence, cross-bucket native42, and muse-g4 jobs1/8 byte census; Linux execution is the integration lane, not member evidence |
| P4.7 | Support owns ABI anchors and llvm.used | done | g4 actual provided support-only definition/one deduplicated required external reference, plus stale/forged anchor link-failure rows in the 272/272 authority candidate and projection classes |
| P4.8 | Support owns runtime programs | done | Runtime programs emit only under ownsSupport (review REVPARTS-r1 check3 trace); async, native-thread and callable neighbors green in corpus/native-spine executions |
| P4.9 | Support owns allocator providers, globals and trap | done | g4 COFF facts: startup, trap and process globals defined only in support; allocator providers emit only under ownsSupport from the one sealed-plan scan (REVPARTS-03); Windows facts executed, Linux is the integration lane |
| P4.10 | Content-named literals/duplicable helpers use linkonce_odr | done | Content-named COMDAT reclaim/literal/helper facts (g2/g3) and same-name same-content neighbors green in native suites; target COMDAT selection from the admitted target |
| P4.11 | Original total cleanup work checked once in plan | done | Actual 16383/16384 admit and 16385 exact LLVM003 rows (g3); admitObjects re-checks the complete bound for cached/fresh/mixed sets before publication (muse-g4, REVPARTS-r1 check4) |
| P4.12 | Lowering consumes plan and partition | done | g4 actual71-function COFF every definition belongs only to its sealed bucket, cross-bucket callees external; sliced-read trace (REVPARTS-r1 check3) and jobs parity (muse-g4) close the row |
| P4.13 | Ordered multi-object LinkPlan | done | Stable support-then-bucket order asserted by the ordered filename/byte census across jobs1/2/8 fresh/cached/mixed builds (muse-g4 §3) |
| P4.14 | Library receipts carry an ordered object set | done | Package-v5 root entries carry ordered partition references with authenticated membership/work; LibraryArtifactCache 57 rows incl. evicted-leaf native-missing rebuild; no path pairing remains |
| P4.15 | Same-policy fresh/incremental/serial/parallel byte parity | done | Muse-g4 build-level census: jobs1/8 fresh and jobs2 cached byte-identical objects/.bki/exe with equal work; mixed edit equals fresh-edited byte for byte; independently re-censused by REVPARTS-r1 check4 |
| P4.16 | Insertion below a bucket threshold changes <=2 objects | done | Actual71->72 scalar functions: unchanged support,1..2 changed bucket images; body edit changes exactly1; g3 NativePartitions24/24. Sliced cache emission counters remain P5.15 |
| P4.17 | Public ABI/.bki and runtime/cleanup preserved | done | Corpus/native-spine 5,051/5,052 with the sole fixture migration green since (muse-g4 §2), ProjectionExecutionTests 24/24 (muse-g5), cleanup boundary rows P4.11 |
| P4.18 | T5.4 acceptance | open | Member parity rows P4.1–P4.17 are green; the R4 native-parent-output golden transition remains INT-owned final combined consolidation (E3), so member acceptance alone does not close T5.4 |
| P4.19 | Cross-partition behavior KILL | done | No inlining-dependent behavioral change observed across corpus/native-spine/projection executions; none to report, policy stays decided |
| P5.1 | Rebase once onto reviewed BUDGET integration | done | g6: exact9e1dd3f8/tree4b1d7073, ten commits replayed; worker/API/object-set migrations build, uncapped jobs1/2/8 and refusal proof35/35, exact resolver-lock architecture delta1/1, fresh strict numeric5344379. Final owning check recorded below; T5.5 remains open |
| P5.2 | Partition emissions take process budget slots | done | runPlan emits through WorkerBudget.Map at the request jobs width; jobs=1 takes the same production route (WorkerEmission jobs1/2/8 parity, muse-g4 build census) |
| P5.3 | Context/module per partition, target machine per worker pooled | done | One context/module per partition and one ThreadLocal pooled target machine per worker thread and target/policy key, creation failures unpooled (REVPARTS-r1 check4 firsthand census); no global emission lock |
| P5.4 | Fixed indexed results; first error in plan order | done | Canonical-index result slots with first failure rethrown in index order; executed first-error text agrees at jobs1/8 (muse-g4 §3) and LLVM003/cancel parity rows (WorkerEmission) |
| P5.5 | Cancel other workers without changing first error | done | Map throws on cancellation before returning results, so merge/publication never run on cancel; pre-cancelled build publishes no executable at jobs1/8 (muse-g4 §3, REVPARTS-r1 check4) |
| P5.6 | Existing authenticated store gains role partition | done | g3 cache seam (foreign-key/miss/hit rows) plus muse-g4 build-level store hit/mixed publication over private stores |
| P5.7 | Complete concrete-function/layout/ABI cache identity | done | muse-g4 identity-separation test (signature edit, target, profile separate all; support extras separate support only) plus source-traced layout/ABI/runtime components; see g4 proof §4 |
| P5.8 | Target/profile/toolchain lease/policy cache identity | done | R79 qualified native identity bound into buk.native-leaf.v2; target/profile executed rows and leaf component separation in muse-g4 identity test |
| P5.9 | Stable sliced identity avoids unrelated-root invalidation | done | g3 sliced stability rows plus muse-g4 build-level one-body edit publishing exactly one new partition entry |
| P5.10 | Cache publication only for complete success | done | admitObjects runs the exact-set and complete cleanup checks before any merge-side publication for cached/fresh/mixed sets; the memo publishObjects under memo-retain is the only leaf store writer; cancelled builds publish nothing (muse-g4 §3, REVPARTS-r1 checks3/4) |
| P5.11 | Link consumes ordered objects and completed-link receipt | done | Ordered object sets flow through LinkPlan and the completed-link receipt (LinkReceipt/store rows in the 272/272 candidate and LibraryArtifactCache 57); build-level ordered census is stable across jobs and cache state |
| P5.12 | Work/capacity, authority and backing policy preserved | done | R79 candidate 272/272 over every labelled current/publication gate (REVPARTS-r1 check2, no bypass found); fresh/reused work equality asserted in-test; workers write no QueryExecutor state (results merge on the caller) |
| P5.13 | Delete production single-module emission and .bki/object pairing | done | One emission route: render and object emission share runPlan (REVPARTS-r1 check7, no second emission path in the member diff); NativeBuild copies interfaces from explicit library records, extension-derived pairing deleted (g2 section) |
| P5.14 | Jobs 1/2/8 object/executable parity | done | Backend parity (g3) plus muse-g4 build-level jobs1/2/8 fresh/cached/mixed census, work and runtime parity |
| P5.15 | One-body edit re-emits one partition | done | Backend counter (g3 e9e14f9a) plus muse-g4 build-level partition-entry publication counter (exactly one observed, bound two) |
| P5.16 | T5.5 50k cold LLVM acceptance | open | <=2 s, measured same-policy; shared-machine indication distinguished |
| P5.17 | T5.5 edit acceptance | done | muse-g4 build-level edit publishes one new partition entry (bound two) with fresh-edited byte parity |
| P5.18 | Concurrent LLVM corruption KILL | done | No corruption observed: repeated jobs1/2/8 fresh/cached/mixed executions are byte-identical (muse-g4 census, REVPARTS-r1 firsthand census); nothing to stop or report |

## Required member evidence

| Row | Selection / acceptance | Disposition | Evidence |
| --- | --- | --- | --- |
| E1 | Native suites, runtime and cleanup outcomes | done | Own-assembly TRXs: R79 candidate 272/272 (00f1af89), muse-g4 corpus/native-spine (b0bd9f7a) and partitions (b620277f), muse-g5 focused re-proof 306/306 over projection/partition/cache/native classes; runtime 42/7 and cleanup outcomes asserted in-test |
| E2 | Whole corpus | done | g3-corpus-01:4820/4820,0skips (4791corpus+27headers+host+native-library count), TRX4b53cb969a734ad1bc5fb6ff7e48306e, own assembly/heavy wrapper |
| E3 | Category=PerfParity | open | Goldens change only under the attributed R4 partition ruling; recapture/consolidation is INT-owned on the combined tree, not member evidence |
| E4 | Category=IncrementalParity | open | Member mechanism proof is the muse-g4 fresh-oracle build census (exact outputs/work, cached and mixed); the category run itself is integration evidence and has not been executed by this member |
| E5 | Slice=architecture and FactProducerGate | done | check passes the architecture facts (34 in muse-g4, re-run by muse-g5 check) incl. sealed-owner/budget assertions; FactProducerGate rows green in the g4-expanded 290/290 selection |
| E6 | Strict numeric policy | done | Fresh private grants then strict/compliant true,39sources,0violations, mirWork5344379/distinct1019595 at every generation gate; latest muse-g5 `.buk/parts-g5/g5-numeric.json` SHA256 aa32180927b490a925f5d407ddfc8b129a040ec4afcf3f92971518492fc86dfc |
| E7 | Relevant M5 pathology fixtures | open | Native-phase price and no-regression evidence; known failures retained |
| E8 | Host bsum/50k private-edit before/after | open | scale -ViaHost, A/B N >=5, one heavy run at a time |
| E9 | check | done | g3-check-01/02.log pass truth, format, build,33 architecture facts, architecture/locks/scalars/diff;02 includes all final fixture deltas |
| E10 | Final affected evidence | open | test -Affected or coordinator-authorized integration pre-check |
| E11 | READY identity and pushed branch | open | Every row evidence-backed; tree identity; branch then frozen |

## T5.7 pricing table

| Program / private edit | Profile | N | llvm-emit ms, median [min-max] | Object bytes | link-execute ms | CPU / allocated bytes | Disposition |
| --- | --- | --- | --- | --- | --- | --- | --- |
| bsum | baseline | 5 | 126.8587 [118.8209-145.8594] | 47,986 | 67.5072 [64.1759-94.0352] | 546.875 ms / 488,990,888 | done |
| bsum | development | 5 | 45.4183 [44.4674-58.7480] | 73,401 | 83.4776 [64.8016-96.7150] | 562.500 ms / 489,120,200 | done |
| 50k | baseline | 5 | 9,064.6275 [9,022.9415-9,664.5998] | 2,750,223 | 70.9658 [68.2484-131.6441] | 21,859.375 ms / 12,756,569,496 | done |
| 50k | development | 5 | 2,990.8112 [2,823.5592-3,377.9534] | 4,433,850 | 88.2368 [77.9582-103.7166] | 16,093.750 ms / 12,765,005,200 | done |

The CPU and managed-allocation columns cover the compiler report's full build
interval. Object sizes are the root object's bytes, constant in each group;
each group has one object hash across its five independent runs. All 20 timed
edit cells are valid, host-served, and perform exactly one llvm-emit. This is
profile pricing on unchanged compiler code at f9ebdf97, not a compiler speedup
or a quiet-machine gate. Host wall medians: bsum 618.8399 -> 603.1005 ms; 50k
19,093.5063 -> 14,047.6430 ms. Root executable sizes: bsum 229,376 -> 527,360;
50k 2,140,160 -> 3,992,576 bytes. Runtime output/exit checks pass per sample;
generated-program performance has not been priced.

Recommendation CODEGEN-DEFAULT1: consider development for the CLI/host default
under R73's build-speed priority, subject to explicit owner decision. LLVM
medians fall 64.20%/67.01%; objects grow 52.96%/61.22%, executables also grow,
and link medians rise about 16/17 ms. The baseline/development meanings and
current defaults are unchanged. Partitioning must still be priced separately.

Raw evidence: this worktree's `.buk/parts/t5-7/summary.json` holds exact rows,
object hashes/counters and SHA-256 of all ten `host-<profile>-r<1..5>/results.json`
reports; each report retains invocation, compiler hashes, input/output hashes,
route/PID and validation results. `resources-before.json`/`resources-after.json`
record machine noise: free physical memory 15,542,836 -> 14,773,232 KiB, free
virtual memory 7,442,764 -> 7,949,572 KiB. Shared-machine pricing used
DOTNET_PROCESSOR_COUNT=2, MSBUILDDISABLENODEREUSE=1, default heavy wrapper slots.
Release/user-image build passed with zero warnings/errors; grants passed.

Command, from this worktree, alternating baseline then development for five
pairs through the existing heavy wrapper (each invocation discards round 0):

```powershell
& ./tools/buk.ps1 scale -Workloads @('bsum','scale') -Sizes 50000 -Repeat 1 -Seed 1 -OrdinaryBuilds -SkipRust -ViaHost -Optimization <profile> -Output <absolute-run-directory>
```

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

S5-R6/R7 settle the shared WorkerBudget/recorder/single-flight API. S5-R11
replaces the Phase A pre-emission cleanup-trace hypothesis with actual-emission
operation receipts and one `EmissionPlan.checkCleanupWork` before publication.
S5-R13 fixes physical object-set/payload ownership; S5-R17 accepts the exact seam
in [parts-native-schema.md](parts-native-schema.md). Source implementation remains
open. T5.5 awaits the coordinator's exact BUDGET merge.

No task is killed or deferred; T5.4 implementation is in progress and T5.5
follows complete native qualification. The one reviewed BUDGET rebase is done.

## Generation 2 implementation checkpoint (WIP)

The new NativeObjects and EmissionPlan owners fix immutable images, structural
set admission, R3 buckets/symbols and R11 cleanup admission. LlvmLowering takes
the sealed plan/partition: support defines storage/runtime programs and anchors,
buckets define only assigned bodies and async companions, cross-partition callees
are external and duplicable helpers use COMDAT. LlvmCleanup records each original
charged occurrence by stable native definition/type; global receipt admission
retains 16,384 and the exact LLVM003 message. Inspection links complete LLVM
modules in a fresh context and verifies the resulting IR.

BackendArtifact, LibraryProduct and PackageProduct carry NativeObjectSet;
compiled libraries and BuildArtifact carry ordered ObjectPaths. NativeBuild
stages/links root support then buckets and copies interfaces from explicit
library records, removing extension-derived interface/object pairing. Store WIP
adds the Partition role, full authenticated cleanup receipts and ordered root
references (entry v4, directory package-v5, one reader). Root receipts have no
single native payload; the memo resolves every authenticated referenced image
and checks complete membership/global work before serving it. Work/Shares and
retention capacities are unchanged; immutable payload interning remains FRONT5.

The current emission identities conservatively cover the whole admitted unit.
Compiler/toolchain lease binding, stable sliced identities, actual per-partition
reuse, WorkerBudget scheduling/pooling and the one BUDGET rebase remain T5.5.
No cache-edit, jobs, runtime, cleanup or performance acceptance is claimed here.

Executed builds (processor cap2, MSBUILDDISABLENODEREUSE1): initial syntax and
pointer conversion failures were repaired; build03 reached compiler typing
errors. Build04 compiled all production projects and failed on79 test consumer
migration errors,0 warnings. Its raw log is `.buk/parts/t5-4-build-04.log`.
Build05 reduced these errors to4, all repaired; build06 passed all projects with
0 warnings/errors (109.9s). Format passes. Smoke01 executed19,18pass/1fail/0skip:
the failing warm-materialization fixture expected the removed `memo-base.obj`.
Its byte-file list now includes every ordered partition and preserves all work,
native and byte assertions. Smoke02 passed20/20,0skip; a traced sibling structured
event-discharge helper now shares the same COMDAT owner. Inspection render
accounting was corrected to include both linked-module renders; final smoke03
passed20/20,0skip on an incremental rebuild,0 warnings/errors.

Exact final selection: `Category=NativePartitions|FullyQualifiedName~warm build
reuses both libraries|FullyQualifiedName~tuple storage fields reclaim on ordinary
scope exit|FullyQualifiedName~LLVM verifies and emits object from CodegenReady`.
The17 NativePartitionTests exercise pure bucket/membership/image/work boundaries;
the other3 facts exercise materialization/warm/unmemoized byte/work/native parity,
actual tuple cleanup and valid linked LLVM inspection. All use this worktree's
`tests/Buk.Tests/bin/Release/net10.0/win-x64/Buk.Tests.dll`. Raw final log is
`.buk/parts/t5-4-smoke-03.log`; TRX directory `a8393608cb6e4d45be2e24a92bb6cb48`
under `.buk/test-results`. Smoke01 failure and all summaries remain preserved.

S5-R26 orders rotation now at this coupled migration/smoke checkpoint. No
T5.5/cache/parallel milestone, golden refresh or default switch begins in g2.
Remaining synthetic store fixtures and filename/IR expectations need broader
contract migration/proof; these have not been hidden by the focused smoke.
`check`, broad native/corpus/parity/numeric evidence and READY remain open.

## Generation 3 owning proof checkpoint (WIP)

The first broader store/index/Backend selection executed102,75passed/27failed,
0skipped (TRX11e52b6144f44f07a67409595b5b6649). Failures exposed remaining
package-v4 fixture paths, embedded root Object payloads, single-entry/render
counts and private reclaim assertions. Fixtures now use the store directory
owner, empty root payloads with ordered references, actual partition payloads
for byte substitution, binary UTF-8 receipt bounds and content-named COMDAT
reclaim definitions. Index eviction/atomicity assertions remain; cache rotation
counts and removes every physical role. A surviving root receipt whose leaf was
evicted is explicitly rejected as native-missing and rebuilt. The new partition
protocol fact covers authenticated bytes/work, exact16384 receipt encoding,
over-bound/conflicting-owner refusal, old-schema/role rejection, image mismatch
and ordered reference round-trip/refusal.

A new controlling declaration-order fact failed on the original migration:
70 scalar functions plus Main produce support+2buckets, but reversing source
declarations changed an image from2a8bbfc4.. to09f03295.. (TRX23a62b5e).
LlvmDeclarations followed the original MIR list even though plan bodies were
sorted. EmissionPlan now owns one ordinal FunctionKeys.text OrderedFunctions
list, fills buckets from it, and LlvmLowering uses it for all local declarations
and async signatures. This removes the per-bucket sort and fixes the actual
LLVM definition order at its producer. No verifier, public ABI or default is
changed; final named R4 golden classification/consolidation remains open.

After that owner repair, the expanded store/index/Backend/LinkReceipt/partition/
architecture selection executed328,327passed/1failed,0skipped (TRX2c54cf95).
The sole failure was a mistaken test-only symbol prefix. That assertion now
checks the exact sealed plan symbol. The final NativePartitions selection
executed24,24passed/0failed/0skipped (TRXf377d507), including declaration-order
byte/work parity, a one-body edit changing exactly one image, insertion71->72
changing at most two images with unchanged support, and exact actual cleanup
definition/type owners. Three real emitted programs spread work across two
buckets:16383 and16384 actual charges admit;16385 returns the exact original
LLVM003, followed by successful unrelated emission. Each successful boundary
has64 distinct charged function owners and no support work. This is serial
actual-emission admission proof; cached/mixed/jobs/cancellation/error-order
proof remains open. No runtime claim is inferred from these static probes.

All runs use this worktree's Release/net10.0/win-x64/Buk.Tests.dll, processor
cap2 and MSBUILDDISABLENODEREUSE1; owning heavy runs use the existing wrapper.
Raw logs and harness TRX summaries are under `.buk/parts/g3-*`; original failures
remain. Initial fixture additions also exposed two F# overload annotations,
repaired before executing their probes; failed build logs are preserved. Every
successful rebuild reports0warnings/errors. Final native/parity qualification and READY
remain open. The g3 check checkpoint passes truth/format/build,33
architecture facts, architecture/locks/scalars/diff; its raw log is preserved.
T5.5 still awaits the exact reviewed BUDGET
integration commit; whole-unit codegen identities are conservative, not sliced
cache completion. FRONT5 retains immutable payload sharing/lifecycle ownership.
No KILL, deferral, independent cache mechanism, golden refresh or default switch.

The subsequent broad native/LLVM/store/architecture selection at13bdb4ca ran
1455,1382passed/73failed/0skipped (TRX0dba95aa). Failures comprise69 controlling
parent-output goldens (NativeOutput23,ImportFacts27,WireClosure17,InterfaceRequest2)
and4 remaining fixture assumptions. Goldens remain unchanged and require complete
R4 classification/final combined consolidation; their failure is not clearance.
The4 fixtures now enumerate/copy complete ordered library partitions, retain exact
two-object counts for the small model/adapter libraries, recognize external native
function definitions in the HashState seed oracle, and permit an identified-type
numeric suffix while preserving exact StringView layout/literal bytes/runtime.
Captured ignored IR proves `%buk_string_view.0 = type { ptr, i64 }`. The original
StringView assertion remained controlling during capture;5/6 passed in that run
(TRX1435a02d). Final focused fixture recheck6/6,0skips (TRX5c845a82) passes the
seed-policy native oracle, source-free nested Thread handle consumption and UTF-8
execution. No production change followed13bdb4ca; these are consumer assertions.

Whole corpus plus the strengthened small-library count fact then passed4820/4820,
0skips (TRX4b53cb96):4791 corpus cases,27 header cases,1 corpus-host fact and1
native library fact. Inputs stayed frozen throughout every run. Exact failed-test
names/messages are preserved in `.buk/parts/g3-native-broad-01-failures.json`,
with harness summaries/raw logs alongside. `.buk/parts/g3-native-key-research.md`
records actual current identity reads and required compiler/native-toolchain lease
and MIR5 slice seams without adding a cache or retention mechanism. LiveR30-R32
are read; no BUDGET integration rebase or naked-root flight API was adopted.

Fresh private grants passed after the compiler rebuild (one grant pass,20 prepared
lib packages). Strict Production numeric policy then passed39 sources,0 violations,
mirWork5344379 and distinct1019595 exactly unchanged. `.buk/parts/g3-numeric.json`
SHA256 is cb7fb0d76c29adfed057cac2f53b9915aa49a41a816717feb54f738e79500c70.
The raw grants/numeric log is preserved; BUK_VERIFY was absent, and cache/key
directories are private under this worktree. LiveR33-R34 are also read; retained
MIR maps/current-validity remain MIR5's owners, with no copied or competing seam.

LiveR35-R42 are read and recorded verbatim in the successor handoff. R42 orders
rotation after this current proof/check/record boundary: no next sliced-cache/T5.5
task or rebase starts here. Final check02 passes all cheap gates and33 architecture
facts; branch is committed/pushed before ROTATED. Current69 native parent golden
failures remain preserved until final combined INT proof/consolidation. All other
open rows keep their explicit contract/evidence requirements; this checkpoint is
not READY, completed T5.4/T5.5, or clearance.

## Generation 4 independent native ownership proof (WIP)

R43-R53 are read; no clean catalog/normalization seam or reviewed BUDGET
integration merge has been named. Whole-unit codegen identity remains
conservative. No sliced-cache/parallel claim, rebase, native golden recapture,
default change or READY is made.

NativePartitions26/26 passed,0skipped on this worktree's
Release/net10.0/win-x64/Buk.Tests.dll (TRXff2344f67880455e90c5e7d1a6ebd3dd,
raw `.buk/parts/g4-native-ownership-02.log`). The two added facts read actual
COFF symbol sections to prove every concrete function is defined only in its
sealed bucket and called functions in another bucket remain external.
Executable startup, trap and process globals are defined only in support;
library support alone defines the supplied ABI anchor, retains one required
external reference despite duplicate/self requirements, and has no startup.
The cross-bucket program also builds/links and executes42. These are Windows
object/runtime facts, not Linux or cache/jobs evidence. All previous24 actual
image/work/boundary facts remain. The one COFF reader moved from
NativeSymbolFixture to NativeSupport and now uses an iterative scan; the
displaced reader is deleted and its two callers migrated.

The first new-fixture build failed on index-call precedence and an assumed
MirFunction.Name field; both test-only mistakes were repaired, with the raw
`.buk/parts/g4-native-ownership-01.log` preserved. Final build/test reports
0warnings/errors. Check and owning reader-neighbor proof remain pending.

R44/R49/R50/R52 authorize actual native image observation through the existing loader and
ToolchainFileLease. Pinned LLVMSharp's explicit alternative resolver precedes
the original logical libLLVM runtime fallback; this checkout ships/loads
libLLVM.dll. Its actual PE imports include MSVCP140/VCRUNTIME140/VCRUNTIME140_1
plus Windows system/API-set contracts. Matching names/MVID alone cannot bind
old mapped code to replaced path bytes. R49's existing-scope comparison is now
implemented: Scope.LoadedIdentity(path,loadedAddress) uses its SAME held
FileStream, maps a temporary read-only view, accepts only
NtAreMappedFilesTheSame status0, then uses the existing observe/hash/tuple
owner. Missing/empty/non-image/different backing, a missing base, unavailable
primitive or unsupported platform refuses. Windows proof accepts actual mapped
assemblies and rejects identical copies, including renamed originals whose
former paths have been replaced. CompilerBuildIdentity.physicalImageFor uses
that owner instead of separate assembly-image ReadAllBytes hashing. Authority
identity is unchanged by this representation repair; native root/leaf
publication scopes remain open.

Initial loaded backing3/3 (TRX4bb277ff), original owning lease18/18
(TRXd9add72f) and expanded cache/architecture/fact-producer selection290/290
(TRX99f072bd) all pass,0skips. Actual broad census is51 LibraryArtifactCache,
21 ToolchainFileLease,28 FactProducerGate,143 NumericPolicy,18 inventory,
13 ergonomics,12 TestArtifact and4 single neighbors. Raw logs/summaries are
`.buk/parts/g4-loaded-*`. Positive all-compiler-image backing, concurrent8
observations, missing/refused/disposed cases, original cancellation/failure
preservation and scope release pass. The subsequent empty-file guard rejects
before creating a zero-capacity mapping; final23/23 (TRX0766b393) covers all21
lease cases and the located/unlocated compiler-image oracles,0skips.

The resolver event is insufficient: earlier conditional custom handlers can
select later P/Invoke symbols without being observed. Private-event reflection
was rejected under NR1; no such code was added. R52 settles one fixed assembly
resolver through the existing initialization. Preserve public GetData, set the
exact DisableResolveLibraryHook data true, force the pinned LLVM initializer
BEFORE registering Buk's resolver, then initialize targets. Original-disable
mode keeps original runtime fallback only; normal mode keeps pinned alternatives
plus fallback. Return one actual handle for all P/Invokes; ownership/prior/custom
refusal preserves fresh execution. Actual IAT-selected dependency handles, full
managed/native backing and publication scope lifetime are successor work.
The exact approved trace is `.buk/parts/g4-native-loader-research.md`.

Final fresh private grants passed after the final compiler rebuild (one pass,
20 prepared libraries). Strict Production `.buk/parts/g4-final-numeric.json`
passes39 sources,0 violations, mirWork5344379 and distinct1019595 unchanged;
SHA25654886269b7edd8e80a2b6e25759a6aa73d59b6461748bc2f673dfe8ed0302b1c.
BUK_VERIFY was absent and cache/key directories were private g4-final-numeric
paths; raw `.buk/parts/g4-grants-numeric-02.log` and prior run are preserved.

R53 orders rotation after the current green backing/COFF owner proof, fresh
private numeric/check and records. No R52 source, copied catalog, new native
cache lookup/publication, WorkerBudget scheduling or rebase starts in g4.
Owning check01 passes truth/format/build,33 architecture facts,
architecture/locks/scalars/diff; raw `.buk/parts/g4-check-01.log`. Final
record-only check02 follows this matrix update. No broad/full/S3, publication
or new performance acceptance is inferred. The branch is committed/pushed,
all owned processes are stopped, and the <=250-line all-ruling handoff is
`.buk/rotation/handoff-g5.md` before ROTATED.

## Generation 5 partial native refusal/lifetime checkpoint

R52/R62/R63 are binding; R63 orders rotation before the remaining coupled
delay-import/binding/current mechanism. The fixed resolver and ordinary actual-IAT
closure are written. One NativeBuild scope reaches dependency/root emission,
global admission, linking and complete receipt publication; nested memo/Emit/
ObjectFile consumers and original linker observations borrow that same scope.
Unqualified native status keeps semantic preparation/demand/work, emits fresh,
and serves/publishes no native query, memo, disk or link receipt.

The native image owner deliberately refuses **all** physical native authority
until R63's total typed binding/current witness is implemented: file hashes
cannot identify a same-provider export rebind. This is a fail-closed partial
boundary, not a completed cache or a retention-policy change. No capacities,
default profile, original native goldens, MIR catalog or WorkerBudget were changed.

Actual default libLLVM.dll has delay directory RVA106388180,size96, attributes1:
SHELL32.dll/SHGetKnownFolderPath and ole32.dll/CoTaskMemFree. The focused controlling
default failure is TRXe9adf4a2. R62 authorizes documented actual-parent delay
completion, then R63 requires actual source-image/IAT-RVA to provider-image/
target-RVA identity and current checks through every native consumer/publication.
Neither mechanism was started here. P5.8 and all complete native/cache/job rows
remain open; no R52 complete, T5.4/T5.5 or READY is claimed.

Final-source NativeImages refusal04 passes4/4,0skips on this worktree's
Release/net10.0/win-x64/Buk.Tests.dll, TRX82578beba1c3490daa73b551f4e97856.
The prior/owner/handler/conditional modes each build cold/warm root+library,
perform2 fresh LLVM emissions per build, preserve equal MIR work, retain
Products0 and publish .entry0 including root/link receipts, then execute42.
The held scope blocks writes and releases on typed refusal, identical original
IOException and OperationCanceledException; state clears and disposed reuse
refuses. Earlier accepted4/4 TRXs5242e0c0 and54835b5f remain historical.

NativeImages03's0/14 FSI-reference failures and NativeImages04's4/14 with10
positive qualification failures remain preserved. Native-refusal01's0/4
TRX0f3ed709 is INVALID: a fixture lacked package.entry and wrote under a managed
binary directory, so the harness rejected input drift. The fixture now uses
absolute private artifacts and cloned actual toolchain assemblies. All tracked
files, including documents, stayed frozen until every harness/wrapper completed.

Fresh private grants pass one grant round/20prepared packages, followed through
the heavy wrapper by strict Production numeric39sources/0violations and exact
mirWork5344379. distinctMirWork is5344379 versus g4's1019595: deliberately refused
physical products recompile, so no unchanged execution-cost/performance claim is
made. BUK_VERIFY was absent; stores/keys are private g5-final-numeric
directories. Report .buk/parts/g5-final-numeric.json SHA256
07345ad3be150eb3e2f719f5035f8174b06f071d5342151fe40f34d7bc933fe2;
raw .buk/parts/g5-final-grants-numeric.log. All original failures/build logs and
accepted summaries are under .buk/parts/g5-*. Check01 fully returned pass on all
cheap gates and33/33 architecture facts,0skips, TRXa5bb186abedb42368a87c3104383f93f;
raw .buk/parts/g5-check-01.log. Final record-only check02 follows this update.

R63 successor disposition is REPAIR of physical-image/cache admission, with
the irreducible Windows delay-loader observation approved by R62. No wrong-code
acceptance is deferred: incomplete binding observations have no physical cache
authority. Full binding/current hostile proof precedes sliced keys or T5.5;
rebase still requires the coordinator's named reviewed BUDGET integration.

## Generation 6 reviewed BUDGET rebase checkpoint

The coordinator authorized exactly one clean-start rebase from40f37391/tree78a059a1
onto reviewed first BUDGET integration9e1dd3f8b76c31df3b7d66932a3a6ec544fee1fb,
tree4b1d70739db4128e2f8d7721b03cc96a7090d19a, parents9b1bb567/e7e674b1.
Ten PARTS commits replayed to84891af4. Eight file-conflict occurrences at two
stops involved seven unique paths; `.buk/parts/g6-rebase-range-diff.txt` preserves
the replay comparison. No second rebase, peer merge or origin/main rebase ran.

Conflict dispositions retain both owning mechanisms:

- `decision-log.md`: retain BUDGET cycle/JOBS1 and PARTS partition/cleanup decisions.
- `LlvmModule.fs`: retain PARTS ordered plan, receipts and native image owner;
  replace the displaced emission lock with the existing WorkerBudget.Run permit
  through the entire current serial plan and linked inspection. T5.5 Map/pooling
  and sliced cache work remain open.
- `CompilerSession.fs` at both stops: retain BUDGET request/jobs constructors and
  worker arguments, plus PARTS ordered-object identity and native refusal scope.
- `SemanticOperations.fs`: retain BUDGET's fallible session construction and
  PARTS full ordered-object comparison through NativeObjects.identity.
- `CompilationDriver.fs`: retain BUDGET parse/phase scheduling and worker
  parameters, plus PARTS native status envelope and semantic preparation on refusal.
- `BackendTests.fs`/`FfiTests.fs`: preserve assertions while combining worker
  parameters with complete object-set consumers.

The final owning migration also updates new PARTS fixtures and BUDGET's
WorkerEmissionTests to the same backend API and complete ordered Objects.
NativeSupport.assertObjects compares every partition key and byte array.
The architecture assertion exempts only the exact R52 resolver initialization
`lock gate` site, proves its lexical scope ends before target initialization,
and scans ALL remaining text in ALL backend files for locks/Monitor/Semaphore.
The initial broader prelude exemption was replaced after coordinator feedback.

Build01 failed66 parameter-cascade errors; build02 failed9 remaining fixture
errors; both raw logs are preserved. Build03 passed0warnings/errors. All tracked
files stayed frozen through each harness/wrapper completion. Focus01 accepted
35/35,0skip on the own Release/net10.0/win-x64/Buk.Tests.dll, TRX
b0c24b4ad5a5423ca45afc53e727379c: NativePartitionTests25, NativeImageTests4,
WorkerEmissionTests4 and LibraryArtifactCacheTests1, WorkerBudgetArchitectureTests1.
The real jobs1/2/8 run used heavy.ps1 Slots1 with DOTNET_PROCESSOR_COUNT removed;
it proves concurrent whole-program emission, not per-plan T5.5 parallel partitions.
The four refusal modes still execute42 with equal cold/warm work, fresh2+2
emissions, memo0/store0 and exact scope/failure/cancellation release.

After the stronger full-rest architecture assertion, its separate final1/1,
0skip delta passed, TRX220e45f198684272ac7dccedaa01ea32; only test source/assembly
changed after the35 proof. Production sources are unchanged across these runs.
Two initial positional trx-summary invocations were rejected; corrected -Trx
commands produced the actual summaries and exact class census above.

Fresh private g6-rebase-numeric stores/keys passed one grant round/20prepared
packages, then strict Production39sources/0violations, compliant=true,
mirWork5344379 and distinctMirWork5344379. BUK_VERIFY was absent. Report
`.buk/parts/g6-rebase-numeric.json` SHA256
1424a5a876cccc43a35da9388e6358d103f20e1b3147aa292e10975893f09385;
raw `.buk/parts/g6-rebase-grants-numeric.log`, wrapper fully released.
The increased distinct computation versus g4's1019595 remains the deliberate
native-refusal cost; no physical-hit/performance-policy clearance is claimed.

S5-R67 approves the concrete opaque NativeImageObservation API and exact
callback lifetime, with the semantic action executing exactly once. Its full
R62/R63 delay/binding/current and ALL physical-consumer/publication qualification
is successor work. The conservative native guard remains intact, original
14-mode4pass/10fail and focused default failure remain controlling, and original
native goldens/defaults remain unchanged. This checkpoint is a REPAIR of the
reviewed budget/API seam, not native identity, cache, T5.5 or whole-member READY.
The coordinator orders rotation after current owning check/records and clean
push, before that next complete mechanism. Check01 fully returned all cheap
gates and33/33 architecture facts,0skip, TRX66c6758c6b0440aa91f376a6653109ae;
raw `.buk/parts/g6-rebase-check-01.log`. Final record-only check02 follows this
update; compiler/test source is unchanged from the accepted proofs above.

## Generation 1 rotation

S5-R18 orders rotation at the completed T5.7/schema checkpoint, about 236k of
354,350 native context tokens. PARTS-g2 receives the same worktree/branch; no
native schema migration or new run starts in generation 1. The ignored handoff
is `.buk/rotation/handoff-g2.md`, with exact commit/tree, full rulings, raw N5
pricing, API/owner boundaries and next steps. The branch is clean and pushed at
handoff; owned build/pricing processes completed and no owned host remains.
`truth` passed at the pricing/schema checkpoint; native implementation checks,
member `check`, native suites and READY remain pending for generation 2.

Generated benchmark outputs are retained. Automatic approval review rejected
their cleanup with `blocked by policy`, including bounded directory cleanup,
file-only cleanup and one exact literal file deletion; none ran or deleted a
file. S5-R18 records this as nonblocking and forbids retry/bypass. All raw reports,
source fixtures, output copies and the benchmark compiler image remain available.

## Generation 7 guarded native observation checkpoint (WIP)

Source commit `50c422e47f2d68f2c9067b71f2add73bce8bf67d`, tree
`13d25cf65c2f67880b4d29acd6f40da93f4acf53`, contains the R67/R71 opaque
callback-scoped observation, one initial/current PE/IAT census, actual delay
completion and typed import/module-slot identity. The SAME held lease and
CompilerBuildIdentity fingerprint bind every mapped backing and relative row.
Current never repairs and refusal is sticky after restore or callback closure.
The native action stays inside the observation through link/root/leaf publication;
only initial refusal enters fresh execution, and entered domain Error/throw/cancel
preserve the original outcome exactly once. R69 late publication uses existing
Query cacheability, then rechecks cancellation and latched capacity. R75's
unconditional authority refusal remains; no native physical hit is authorized.

Final build12 selected a full rebuild itself and passed with zero warnings/errors;
`.buk/parts/g7-build-12.log` preserves the actual command decision. The accepted
final guarded selection executed45/45,0skips, TRX942e583c under the uncapped
Slots1 wrapper, fully released at 2026-10-13T05:52:43.211+04:00. Counts:
NativePartitions25, NativeImages4 refusal modes, WorkerEmission4, architecture2,
LibraryArtifactCache1, Query9. Evidence includes runtime42, fresh cold/warm2+2,
equal MIR work, memo/store0, actual jobs1/2/8, callback/lifetime cleanup and exact
Query7 work/first crossing/cancellation/IO/capacity/retry. Logs and parsed census:
`.buk/parts/g7-guarded-focus-01.log` and `-summary.json`. This is guarded fresh/
refusal proof, not the positive native cache or complete T5.5 matrix.

Fresh private grants prepared20 packages in one pass after final rebuild, then
strict Production numeric passed39 sources/0violations, compliant/strict true,
mirWork=distinctMirWork=5344379 with BUK_VERIFY absent. Report
`.buk/parts/g7-guarded-numeric.json` SHA256
`2f286263ff41c28f0b8d348bb99d62d0b8e1da400d08270f81b20a31f0fa652c`;
wrapper log `.buk/parts/g7-guarded-grants-numeric-01.log` fully returned exit0 at
2026-10-13T05:58:14.3660920+04:00. The deliberate refusal cost remains explicit.

Historical unguarded22/22 at source08 (original14 startup rows, Query6,
architecture2; TRXd03aa686) is WIP ONLY. No prospective Git tree was saved for
that uncommitted run. `.buk/parts/g7-wip22-provenance.json` preserves frozen test/
compiler/native images and old R2R input67213104; those do not establish final-tree
authority. Smoke01's8/1 shipped allocated-empty-BIAT refusal, repaired9/9,
Query10/10 and failed builds01/02/03/06/07/10/11 remain preserved; original
positive14 assertions and all69 native goldens are unchanged and controlling.

The app compacted after guarded45 while grants/numeric was active. PARTS-g7
only drained it and committed/pushed existing13 WIP files, then stopped. Its final
check and record reconciliation were NOT RUN. PARTS-g8 reconciles this matrix,
NATIVE-LLVM-IMAGE1, compiler docs and architecture against that actual source.
Owning `.buk/parts/g8-check-01.log` fully returned exit0; wrapper released at
2026-10-13T06:11:08.1833537+04:00. Truth, format, reused build, architecture,
33/33 architecture facts (TRX6da754c0), lock-check, scalar generation and
diff-check passed. Compiler/test source remains the exact predecessor source.
The completion text records the returned result; final member affected evidence,
native qualification and READY remain open.

R52/R62/R63/R67/R71 hostile-input and ALL physical-consumer qualification is OPEN:
populated/short/malformed BIAT, timestamp/unload/attributes, unavailable API and
delay failure, mapped replacement/current, unsupported hooks/rebinding, memo/
disk/after-wait/work replay/link/root/leaf publication, and original positive14
on final source. Existing same/other-provider/unresolved IAT and same-Files phmod
mutation code remains unqualified under this final guard. T5.5 sliced-key/object
cache/parallel-worker/pooling and the complete cleanup/job/cache matrix remain
OPEN. This is REPAIR of physical admission, with R62's irreducible platform
observation; no wrong-code acceptance is deferred and no READY is claimed.

## Generation 8 guarded native owner checkpoint (WIP)

R80/R81 close two traced existing-owner boundaries with R75 still installed.
The SAME delay reader rejects NULL/-1/self module handles before Windows module
APIs can treat NULL as the process executable. The SAME outer physical
LibraryCompilation query now checks nativeCurrent before hits/work replay and
publication, including refused memo bypass with no native child query; independent
semantic LibraryImports/Bind retain their original gates. No observer API, second
walker/loader/hasher, dispatch, budget/default change or positive assertion was added.

An actual refused/prior-cohort library fixture with a fresh build-local table
and SAME outer query key failed before the fix: expected2 LLVM emissions,
observed1 physical hit (TRX9bca1e05). After repair it emits2, retains no physical
memo/outer hit, preserves .bki and every ordered object byte, replays exact positive
aggregate mirWork71/71, keeps an actual semantic Bind hit and closes the scope.
The initial nonaggregate work-positivity premise and incorrect Bound-prefix probe
were fixture failures, preserved; the final oracle uses the existing explicit
aggregate measurement mode and canonical driver phase Bind. Narrow final1/1,
0skip is TRX482d2ded before final runner logging; final guarded67 requalifies it.

The new mapped-hostile matrix covers populated BIAT first/terminator slots,
short/out-of-range/unreadable BIAT, attributes/timestamp/unload, invalid module
slot/self module, invalid lookup bounds/ordinal, IAT/directory termination,
same-provider export/unresolved/local-stub targets, same-Files phmod swap,
unavailable required native API, and unresolved delay module. Each isolated
child restores mapped bytes/protection before fresh emission and compares the
complete ordered object set; applicable current failures stay sticky after restore.
Required API unavailability exercises real EntryPointNotFound for
GetModuleFileNameW, not specifically an unavailable delay-resolution entry point.

First21 froze prospective tree57607f8 and passed20/failed1, TRX94ca3449. Its NEW
never-qualified delay-status oracle expected non-success status, but actual
platform behavior was STATUS0 with PHMOD0 and then null-as-dotnet PE refusal.
Diagnostic failures01fcfcfe/9bca1e05 are preserved. S5-R81 explicitly classifies
only that oracle invalid. Original source Git blob900cbfca is byte-exact at
`.buk/parts/g8-status-oracle-original.fs`, rooted by saved prospective tree.
Corrected delay-unresolved-module asserts exact no-valid-mapped-module-handle
refusal, callback0, current/sticky/restore and fresh ordered bytes. A genuine
non-success loader status branch remains OPEN/unexecuted; no status was faked.
Original14 startup and all69 controlling goldens/assertions remain unchanged.

Final `.buk/parts/g8-guarded-focus-02.log`/`-summary.json` passed67/67,0skip,
TRXb221a018, own Release/net10.0/win-x64/Buk.Tests.dll. Classes: NativeImages26
(4 original refusal +21 hostile +1 physical-query), NativePartitions25,
WorkerEmission4, WorkerBudgetArchitecture2, LibraryArtifactCache1, Query9.
Real jobs1/2/8 used Slots1 with DOTNET_PROCESSOR_COUNT absent. Wrapper fully
returned/released2026-10-13T07:08:28.9540381+04:00. Exact tested prospective tree
cbf5d05b and test/compiler/native source/image hashes are preserved in
`.buk/parts/g8-final-input-identity.json` and `g8-final-provenance.json`; every
tracked file stayed frozen until harness AND wrapper returned. Earlier valid66/66
TRX2ac402ca is the pre-rename source tag, not final67 authority. Failed builds,
fixture runs, diagnostic logs and the rejected missing-Output trx-summary command
remain preserved in `.buk/parts/g8-*`.

Fresh private grants after production rebuild prepared20 packages in one pass;
strict Production numeric39sources/0violations, compliant/strict true,
mirWork=distinctMirWork=5344379. BUK_VERIFY absent; stores/keys private. Report
`.buk/parts/g8-guarded-numeric.json` SHA256
738ac6bcadfce3ed9831e1ef444afb6636c5d5b2adb9689e431cb4ccb86a0d92;
wrapper `.buk/parts/g8-guarded-grants-numeric-01.log` fully returned exit0/released
2026-10-13T06:59:03.3204578+04:00. Final test-only rename/logging did not change
production source/assembly; final owning check runs after these records.

This checkpoint is REPAIR, with native authority unconditionally refused. R79's
complete original14+hostile+ALL-consumer unguarded qualification, true loader
status/unavailable-delay-API proof, and R80 observer/full hit/after-wait/work/
leaf/root/disk/link/error/cancel/lifetime matrix remain OPEN. Root additionally
identified a shared-scope sticky-latch race in CompilerBuildIdentity.CheckCurrent;
successor must make SAME check/latch/lifetime linearizable and prove actual
concurrent failure/restoration/closure before eventual worker calls. No concurrent
dispatch or partial observer was installed here. Root approved early rotation
before that WHOLE mechanism/matrix. Exact reported observer storage/lifetime and
call-point plan are `.buk/parts/g8-consumer-plan.md`. R80 proposal stays unimplemented.
T5.4 broader cleanup/job/cache and primary T5.5 sliced cache/parallel workers/pooling
remain OPEN; no READY, complete native identity, cache, golden or performance
clearance is claimed. Final affected/full pre-check remains coordinator-owned.

Owning final check02 fully returned exit0 and wrapper released at
2026-10-13T07:11:28.8972412+04:00: truth/format/reused build, architecture,
33/33 architecture facts, locks/scalars/diff passed. Final record-only check03
follows this result paragraph; no compiler/test source changes follow guarded67.
Early rotation preserves guarded WIP, all81 live rulings, exact identities and
open requirements; it is not READY or publication clearance.

Check03 also fully passed, released2026-10-13T07:15:33.8939397+04:00. A final
architecture wording correction names the existing package-v5 store directory
and ordered serial partition plan honestly; per-partition parallelism/pooling
remain open. Record-only check04 qualifies that inert correction before push.

## Muse PARTS-g3 native authority qualification (R79 complete)

Worktree `F:/Buk-worktrees/perf-parallel-001-muse-parts`, branch
`slice/perf-parallel-001-muse-parts`. READY PARTS-AUTH commit
`cc8d0aab3384b0bfbf9c8bd6feeab11d9711a371`, tree
`fcb66a91c4b98ca83dcb8958ea981ae803c36cbf`, removes only the R75 refusal in
`CompilerBuildIdentity.withNativeImages` (authority is now exactly the observed
identity). Single frozen private-store/key candidate: 272/272 passed, TRX
`00f1af8973c44c2bb9ba4c6e583d5e2c` (sha256 `96d31780…`): NativeImageTests 73
(original14 startup, hostile21, consumer24 incl. new `cold-retain`,
query6, session4, after-wait2, concurrent linearizability1, library-query1),
LibraryCompilationMemoTests 10, LibraryArtifactCacheTests 57 — REV77-02's exact
16 retention rows green — NativePartitionTests 25, QueryTests 101,
WorkerEmissionTests 4, WorkerBudgetArchitectureTests 2. Fresh private grants
(1 pass, 20 packages) and strict Production numeric on the same frozen tree:
39 sources, 0 violations, mirWork 5344379, distinctMirWork 1019595
(`.buk/parts-g3/r79-numeric.json` sha256 `1906b446…`); `check` PASS.

Repair path (all guarded, each failed candidate restored before checkpoint):
candidates `44d9afb9` 262/272, `3425f018` 268/272, `696b2d28` 271/272,
`4d723436` 271/272. One production owner bug: `libraryCompiler` now holds the
native scope for the whole library compile (key derivation and outer
predicates previously read an unheld scope on the consumerImports route,
missing the memo and clobbering the single wire receipt). Inherited g2 diff
audited: session unqualified-native emit converts a requested cancellation to
CompilationCancelled (Query owner parity). Remaining dispositions are traced
qualified-mode oracle corrections in the new consumer/query probes (Demand
query records sweep at completion; publish latches land after memo/Emit
retention under then-current checks; completion sweep recomputes Bind
fail-closed with identical charged work; cross-request executable serve is
gated by memo-replay). OPEN honestly: genuine non-success
`ResolveDelayLoadsFromDll` status and unavailable-delay-API branches remain
unexecuted (R81); no status was faked. T5.5 follows.

## Muse PARTS-g3 T5.5 (parallel emission + per-partition cache)

Commits `daf237f2` (parallel emission), `121a9ca8` (sliced identity v2),
`55a89472` (cache seam), `5afc33fe` (format). `LlvmModule.runPlan` emits
partitions through `WorkerBudget.Map` at request jobs (threaded through
BackendApi from driver/session/leaf/semantic callers); one LLVM
context/module per partition, one pooled target machine per worker thread and
target/policy identity; outcomes merge canonically in plan order (cleanup
prefix check, first failure wins) and admission runs only after the complete
16384/LLVM003 check, so cached/fresh/mixed sets are checked before any
publication. Partition identity is read-complete sliced: seal-time declaration
digest (MirAdmission, independently lazy) + partition bodies; support also
binds startup/anchors/system-allocator. `NativePartitionCache` load at
`partition-load` validates key/identity/image; the memo's `publishObjects`
under `memo-retain` remains the only store writer, and stored leaf identity
binds native+sliced only (`buk.native-leaf.v2`), reusable across roots.

Evidence: WorkerEmissionTests jobs1/2/8 ordered-object/text/receipt parity and
LLVM003/cancel parity; NativePartitionTests sliced-identity stability and
cache reuse with an actual fresh-emission counter (one-body edit publishes
≤2, TRX `e9e14f9a` 35/35 with WorkerEmission); consumer modes 24/24
(`cd4b33da`); caller classes 296/296 passed (`8a0898b6`) before an
environmental host timeout in ProjectionExecutionTests that reproduces
identically at parent `b87f2bd2` (pre-existing, not a regression — that class
remains to be re-run when the machine is uncontended). Strict numeric
mirWork 5344379 / distinct 1019595, `check` PASS on `5afc33fe`.

Remaining for READY PARTS-T55: complete ProjectionExecutionTests green,
corpus/native-spine parity run, full-stack jobs1/2/8 × cached/fresh/mixed
parity at build level (backend-level parity exists), and architecture-ledger
wording for parallel emission/pooling if the reviewer requires it.

## Muse PARTS-g4 T5.5 completion proof

Commits `ce83b27e` (projection pipe repair), `d895ad4b` (build-level parity +
identity separation tests, measure fixture, architecture wording),
`ead6e1a1` (format). Evidence under `.buk/parts-g4/`; no production file
changed after `1275d79c` (tests and the architecture ledger only).

1. **ProjectionExecutionTests.** The 20-minute blame abort is a pre-existing
   test-harness pipe deadlock, not contention and not candidate code: the
   class's `linkAndRun`/`linkFails`/negated-is spawns waited on lld-link
   without draining redirected pipes, and the expected duplicate-symbol
   stderr is 5,316 bytes against the 4,096-byte anonymous pipe buffer
   (traced live: testhost blocked, linker child at 0.03 s CPU; identical
   hang signature at detached parent `b87f2bd2`). All three spawns now use
   the one `ChildProcess.run` owner, assertions unchanged. The class
   completes 23/24 in 85 s (TRX `dbf22650`). The one failure,
   `negated is flags`, links the same unit twice (consumer plus its library
   re-emission as anchor provider), which only ever worked under
   pre-partition private linkage; detached `b87f2bd2` produces the identical
   15 duplicate symbols (manual link replay, `.buk/parts-g4/parent-negated-probe`),
   so it is base-identical since the decided T5.4 external cross-partition
   linkage, not a T5.5 regression. Its test construction still needs an
   anchor source that is not a second copy of the consumer unit.
2. **Corpus/native-spine parity** (TRX `b0bd9f7a`, Slots1): 5,051/5,052 —
   corpus 4,791 + headers 27, NativePartitions 28, WorkerEmission 7,
   LibraryArtifactCache 57, LibraryCompilationMemo 10, CompilerCli 111/112,
   NativeSpine classes green. The sole failure was the measure fixture's
   pre-partition `app.obj` assumption, migrated to ordered partition
   objects in `d895ad4b` and green since (partitions run 33/33, TRX
   `b620277f`).
3. **Build-level parity** (new `NativePartitionTests` rows, private stores):
   jobs1/8 fresh and jobs2 cached builds are byte-identical across the whole
   output census (ordered objects, `.bki`, exe) with equal request work,
   fewer cached `llvm-emit` calls and runtime 42; a one-body edit's mixed
   build matches a fresh edited build byte for byte, publishes at most two
   new `partition-*` store entries (exactly one observed) and runs 7;
   first error text and the pre-cancelled outcome (no exe published) agree
   at jobs1/8.
4. **Cache invalidation completeness.** Executed rows (new identity test):
   signature/declaration edit, foreign target and loader-profile change
   separate every partition identity; startup/provided/required support
   extras separate support only; `leafStoreIdentity` separates on both its
   native and sliced components and never equals the bare sliced identity.
   Source-traced rows (sealed units admit no isolated mutation): layouts,
   ABI, runtime and builtins are literal components of the shared sliced
   fingerprint (`EmissionPlan.create`), the declaration digest binds
   module/package/catalog and body-stripped declarations, bucket identity
   adds the partition's full function bodies, support adds the
   system-allocator scan result, and `CodegenPolicy.identity` binds
   profile, target triple/data layout/linker, pipeline, CPU/features,
   opt/relocation/section/code model, debug/instrumentation and the
   toolchain observation identity. Backend reads were traced one by one
   (`LlvmLowering`/`LlvmModule`): cross-partition reads are declarations,
   layout/ABI/runtime facts and symbols only; `verifyEachPass` only adds
   verifier runs and cannot change emitted bytes, and inspection captures
   bypass the cache entirely. No missing input was found; no identity-owner
   change was needed.
5. **Final gates** on `ead6e1a1` (tree `740b7a9a`): fresh private grants
   (1 pass, 20 packages), strict Production numeric compliant/strict true,
   39 sources, 0 violations, mirWork 5,344,379 / distinct 1,019,595
   (`.buk/parts-g4/g4-numeric.json` sha256 `fa464433…`), `check` PASS
   (truth, format, build, 34 architecture facts, locks, scalars, diff).
   Architecture ledger now describes parallel emission/pooling, the sliced
   identity and the qualified leaf cache.

Open items for whole-member review: the base-identical `negated is flags`
test construction above; P5.16's 50k cold-LLVM timing acceptance was not
re-measured in this proof (no quiet-machine gate was claimed by g3 either);
genuine non-success `ResolveDelayLoadsFromDll` status and unavailable
delay-API branches remain OPEN/unexecuted from PARTS-AUTH (R81).

## Muse PARTS-g5 review fixes (REVPARTS-01..05)

Whole-member review REVPARTS-r1 passed decisive checks 1–4 and returned
findings REVPARTS-01/02 (P2) and 03/04/05 (P3); coordinator journal S5-R106
dispositioned all five FIX. Succeeds muse-g4 at `dea87db86`. Evidence under
`.buk/parts-g5/`; authority, cache read-completeness and determinism
mechanisms untouched except as itemized.

1. **REVPARTS-02** (`2f464cb6`, test only): the `negated is flags` anchor
   provider is now a distinct minimal library unit (`Anchor.Core`) compiled
   through the same admitted pipeline — bind, HIR library verification, MIR
   pipeline, ABI plan — and emitted as a library object providing the async
   ABI anchor, instead of a second library re-emission of the consumer unit
   (`compiled.Abi`). Production T5.4 external linkage is unchanged and the
   row still proves negated-`is` flag forwarding (capsule flags, forged-flag
   BKI229 refusals, linked runtime 42). ProjectionExecutionTests completes
   24/24 in 86 s (TRX `afb4fcb3`), up from 23/24.
2. **REVPARTS-01** (`1218fcbb`, tests only): the surviving undrained
   wait-first linker spawns (both pipes redirected, `WaitForExit()` before
   any read) now route through the one `ChildProcess.run` owner exactly as
   `ce83b27e`, assertions unchanged (`ExitCode` checks and
   stdout+stderr failure messages read the pre-drained strings):
   ComparisonTests ×2 (including the second site, audited — same pattern),
   NativeCallableTests, NativeGenericTests. The grep audit over every
   `Process.Start` binding in the test tree (`.buk/parts-g5/wait_audit2.py`,
   classification in `wait-audit2.json`: drain-before-wait 59,
   no-output-redirect 21) found two further instances of the same linker
   class beyond the reviewer's list — NativeResidualPayloadTests and
   OptimizationTests — migrated in the same commit. After the migration the
   only flagged bindings are not wait-first: ClientHostEndToEndTests
   `Running` drains both pipes via `CopyToAsync` from construction before
   any wait, and RequestInputTests' hit is a string literal. Remaining
   helpers either drain before waiting (NativeSupport reads both pipes
   before `WaitForExit`; ThreadResultNativeTests reads via
   `ReadToEndAsync`) or do not redirect output/error (stdin-only redirects
   close stdin before waiting). No wait-first redirected spawn remains.
3. **REVPARTS-03** (`f571a9f3`, production): the system-allocator scan has
   one owner. `EmissionPlan.create` computes it once, the sealed plan
   carries it (`UsesSystemAllocator`, accessor
   `EmissionPlan.usesSystemAllocator`), the support identity binds that
   value and `LlvmLowering` consumes the same plan value; the duplicated
   scan in LlvmLowering is deleted. No behavior change: the computation is
   textually the one previously duplicated, over the same admitted unit, so
   the bound identity bit for every existing row is identical; the
   partition identity tests and byte-parity census re-pass unchanged
   (run 6 below).
4. **REVPARTS-05** (`f571a9f3`, production): the raw `functionSymbols` map
   is now a direct component of the shared sliced fingerprint in
   `EmissionPlan.create` (beside the derived symbols table), replacing the
   previous transitive-only binding; the architecture ledger component list
   says so. Identity-format consequence, recorded honestly: every sliced
   partition identity (and therefore every `buk.native-leaf.v2` store key)
   changes value versus the pre-g5 format, so partition leaves stored under
   the old sliced identities simply miss and re-emit. The slice is pre-land
   and no shipped cache compatibility exists or is promised; emitted object
   bytes are unaffected (identity is a key, not an input to lowering),
   proven by the fresh/cached/mixed byte census re-passing in run 6.
5. **REVPARTS-04** (this commit, matrix only): obligation dispositions are
   reconciled with the verified proof sections — P4.1/P4.2/P4.4/P4.6–P4.15/
   P4.17/P4.19, P5.2–P5.5, P5.10–P5.13, P5.18 and E1/E5/E6 now read done
   with their evidence; no section over-states another. Rows that stay
   open say exactly who owns the remainder: P4.18/E3 (INT R4 golden
   consolidation), E4 (integration category run), E7/E8 (unrun member
   pricing rows), E10/E11 (coordinator final gates). P5.16 (50k cold-LLVM
   ≤ 2 s) stays unmeasured/open exactly as recorded; no quiet-machine
   claim is made.
6. **Re-proof** (own Release assembly, private `BUK_CACHE_DIR`/
   `BUK_CACHE_KEY_DIR` under `.buk/parts-g5/`, `BUK_VERIFY` absent for
   numeric): ProjectionExecutionTests 24/24 (TRX `afb4fcb3`);
   NativePartitionTests 31 + WorkerEmissionTests 7 +
   LibraryArtifactCacheTests 57 + LibraryCompilationMemoTests 10 = 105/105
   (TRX `dd8afa58`, includes the partition identity-separation rows and the
   build-level jobs1/8 fresh, jobs2 cached, mixed-edit byte census);
   ComparisonTests 45 + NativeCallableTests 77 + NativeGenericTests 53 =
   175/175 (TRX `69714b6a`); the two audit-found spawn rows
   (ResidualSourceFreeNativeTests, OptimizationTests O2 source-free) 2/2
   (TRX `a5a3ad2b`). Total focused re-proof 306/306, 0 skips. Fresh grants
   (1 pass, 20 packages) and strict Production numeric on the same tree:
   39 sources, 0 violations, compliant/strict true, mirWork 5,344,379 /
   distinct 1,019,595 (`.buk/parts-g5/g5-numeric.json` sha256
   `aa321809…`). Final `check` PASS on the tree of commit `d89050a3`
   (truth, format, build, 34 architecture facts TRX `26c3d104`, locks,
   scalars, diff; raw `.buk/parts-g5/g5-check-01.log`); this recording
   amendment is the only later change and is re-verified by truth and
   format -Check.
7. **Corpus impact**: a full corpus re-run is not required for this delta,
   and was not run. The production delta is identity-internal — item 3 is a
   same-value refactor (one computation, carried by the plan) and item 4
   changes only cache-key values; neither changes any input lowering
   reads, so emitted bytes cannot change. The failure modes an identity
   mistake could actually produce are exactly what the executed subset
   observes: a too-weak identity would serve stale objects (identity-
   separation rows and the mixed-edit byte census catch it), a
   nondeterministic fingerprint would break fresh-versus-cached byte/work
   parity (build-level census catches it), and a wrong system-allocator
   bit would break the support definitions allocator-using programs link
   against (the 306 executed native link/run rows and the numeric lib
   builds catch it). A corpus pass would only re-observe fresh-emission
   program semantics already proven on production-identical emission code
   at muse-g4 (5,051/5,052, sole fixture failure since migrated green).

Open items unchanged for the landing record: P5.16 unmeasured; genuine
non-success `ResolveDelayLoadsFromDll` status and unavailable delay-API
branches OPEN/unexecuted (R81); INT-owned R4 golden consolidation (E3) and
final affected/READY gates (E10/E11) remain with the coordinator.

## INT-4: host-route publish and dependency-route regressions (S5-R124)

Writer MIR-INT2-C1 (reassigned), branch `slice/perf-parallel-001-parts-int4` from `10615f5a9`.

- **Attribution.** A temporary, uncommitted probe timed every `CompilerBuildIdentity.nativeCurrent`
  gate on host 1k/bsum rows: each check cost ~54 ms (650 checks, 24 sites), ~35 ms of it in the
  import-table walk (`nativeClosure`, 14 files, 547 bindings). Per library in-memory hit four
  gates run (`memo-key`, `memo-serve`, `memo-replay`, `memo-publish-served`): 9 libraries x 4 x
  54 ms = the 50k `library-cache-hit` 1,434 + `library-cache-key` 495 ms. Executable publication
  ran `memo-publish-leaf` plus an fsync'd write for each of the 128 unchanged leaves (128 x 54 ms
  = the 6,966 ms `executable-store-publish`), and each `partition-load` gate sat inside
  `llvm-emit`.
- **Root cause 1 (check cost, owner `LlvmModule.importedImages`).** The walk queried committed
  memory (`VirtualQuery`) before every import-name byte and table slot: 13,476 queries per check.
  It also re-read the provider path (a 64 KB buffer) and extent (a `Process` object) for every slot.
  Fix: a read inside the region the walk last validated (committed, readable, owned by the
  image) needs no second query; a provider's path and extent are read once per walk; ordinary
  paths use a small buffer first (long-path capacity and truncation refusal unchanged); the
  extent uses the current-process pseudo handle. Same observation, bindings and refusals; every
  gate still runs at its site (R79/R80 sites unchanged). Check ~54 -> ~3.5 ms (closure ~1.4 ms).
- **Root cause 2 (leaf republication, owner `LibraryCompilationMemo.publishObjects` /
  `LibraryArtifactStore`).** Every leaf was republished although the store had just served it.
  `LibraryArtifactStore` now remembers entry files this process authenticated (lookup hit) or wrote
  (publication), with length and last-write time; any other lookup outcome forgets the path.
  `publishObjects` skips a content-addressed leaf that `isCurrent` (counter
  `partition-store-current`) and counts real writes (`partition-store-published`). It serves
  and admits nothing from this table; a damaged entry is rejected by its next lookup, forgotten,
  re-emitted and rewritten.
- **Regressions** (both failed on the base code with only the counters added, TRX
  `.buk/test-results/155b35e66ccd4b0cb1188fc42774979a`: "13476 region queries for 547
  bindings"; "no unchanged leaf was recognized as current"; both pass on 33f290e2c, TRX
  `75a8771b7b5543b5878e5ea9ef575879`): NativeImageTests `one native observation check queries
  readable regions not every import table byte`; NativePartitionTests `build level jobs and cache
  states ... bounded edit publication` (one-body edit: current >= 1, published <= 2).
- **S5-R125 add-ons:** HirIdentityCatalog header describes captureShared/captureWithin/fallback;
  the INT-2 fact asserts the recommitted retained lowering equals a fresh lowering
  (`Pipeline.fingerprint`).
- **Focused proof** 447/447 (LibraryCompilationMemo, LibraryArtifactCache/Store, NativePartition,
  NativeImage, CompilerBuildIdentity, LinkReceipt, MirQueryFamily, MirLoweredIdentityProduct,
  HirIdentityCatalog, `Slice=architecture`; TRX `.buk/test-results/2934b36344df4ed29b91bd4249017b6e`).
- **Host jobs1 row** (`scale -Workloads scale,bsum -Sizes 50000 -Repeat 1 -SkipRust -ViaHost
  -OrdinaryBuilds`, heavy wrapper, indicative N=2 edits; `.buk/int4/fix-host-jobs1`), exclusive ms
  vs INT-2 (`fix-host-jobs1` of mir-int2) and GT4 (g6-viahost medians N=5):

  | Phase | INT-2 | INT-4 | GT4 |
  | --- | ---: | ---: | ---: |
  | 50k edit wall | 29,819 | 13,686 / 13,407 | 20,239 (gate 18,145) |
  | executable-store-publish | 6,966 | 20 | 7 |
  | compile-dependencies (incl.) | 2,663 | 183 / 198 | 10 |
  | library-cache-hit / key | 1,434 / 495 | 83-114 / 28-30 | 2 / 0 |
  | llvm-emit | 8,048 | 1,546 / 1,504 | 9,754 |
  | five MIR spans | 6,390 | 7,073 / 6,735 | 6,200 |
  | front end (parse, bind, HIR lower/verify) | 2,957 | 2,902 / 2,841 | 2,364 |
  | bsum unchanged wall | 3,410 | 270 / 255 | 125 |

  Outputs, hashes, checks and cache events equal INT-2's run; only the two new counters differ
  (50k edit: 128 current, 1 published). Remaining dependency-route gap (~0.17 s vs 0.01 s) is
  four ~3.5 ms gates per library hit plus keys; reducing the gate count is a trust-design
  question (R79/R80 sites), not attempted.
- **HirLowered refusals (report only).** Probe on a host 1k row: all are preparation refusals
  in `HirLowering` (`boundScope`/`capture` of the bound function): `MissingOwner` for the
  generated `Largest####`/`Sum####` functions (two per module, `for value in values` over
  `Span[i64]`; 2 x 199 = 398 at 50k) and Std bodies (Next, Display, Get, ...), `InvalidSource`
  for imported Std bodies without source coordinates (Write/WriteFormat/Equals/Compare, ...).
  The `MissingOwner` class is a catalog coverage gap for span iteration (a referenced owner absent
  from `HirIdentityCatalog.prepareBound`), not the InvalidSource class of the 35 MIR refusals;
  each costs one fresh HIR lowering per edit (`sf-hir-lower` 786-931 vs GT4 332 ms). FRONT/HIR
  catalog owner; not changed here.
- **PerfParity** at 33f290e2c: 21/448, 427 fail (TRX `.buk/test-results/7111c286ad69495498cec063b128afcc`),
  failed-name multiset and every message identical to INT-2's `6d2effef` (run time 3 m 12 s vs
  24 m 18 s there). Strict numeric, `check` and corpus skipped under S5-R119.

## INT-5: reuse-row costs (S5-R128)

Branch `slice/perf-parallel-001-parts-int5` from READY INT `d15a0666b`.

- **Attribution.** The reuse rows are dominated by the R79/R80 gate checks that run where
  each object is served or published (5 per in-memory library hit: entry, memo-key, serve,
  replay, publish-served; one per leaf in `loadObjects` and `publishObjects`). A temporary probe
  (not committed) measured one check at ~2.9 ms: the import-table walk 1.2-1.5 ms; the
  re-observation of every held compiler/native file (map, NtAreMappedFilesTheSame and a
  file-tuple read: about 45 us each across 23 files); and rebuilding plus SHA-256 hashing the
  identity string.
- **Fix (CompilerBuildIdentity, ToolchainFileLease, LlvmModule).** A held scope keeps one
  read-only view per held stream. It reuses the content identity it first observed, because a
  held stream cannot be written, renamed or deleted until Dispose. NtAreMappedFilesTheSame still
  compares every loaded base on every check. A check compares the re-observed per-file rows with
  the entry rows instead of rebuilding and hashing the identity: IsCurrent compares the bindings,
  so equal rows mean an equal identity. Bindings sort with an ordinal comparer (same order as F#
  structural comparison) and import names are validated without building their text.
  Probe: check ~2.9 -> ~1.5 ms (walk ~1.0 ms). No gate site, lookup authentication or refusal changed.
- **Regression.** NativeImageTests `native gate checks in a held scope reobserve no held file`
  (per-thread observation counter). It failed with the identity reuse removed (55 -> 124
  observations, TRX `.buk/test-results/8ad11b203786470685b46f8cc3b5fff7`) and passes at 7c097934e.
- **Proof.** Focused store/memo/partition/image/lease/link classes + `Slice=architecture`
  410/410 (TRX `.buk/test-results/a6e5e506128f4a5c93de0bab3cc6c054`); PerfParity 449/449, 0
  failures (TRX `.buk/test-results/a8925802bb92401dbb14a58fd54f4017`).
- **M2/M3 rows** (Repeat 1, indicative, run while INT's full pre-check loaded the machine;
  `.buk/int5/m2`, `.buk/int5/m3`). External wall in seconds; in-host compiler wall in ms for host rows:

  | Row | GT4 | R117 | INT-5 |
  | --- | ---: | ---: | ---: |
  | CLI bsum unchanged | 0.678 | 0.982 | 0.862 |
  | CLI bsum missing-output | 0.752 | 1.040 | 0.974 |
  | CLI 50k warm | 1.240 | 2.007 | 1.774 |
  | CLI 50k missing-output | 1.359 | 2.112 | 1.867 |
  | host bsum unchanged (compiler ms) | 0.125 (46) | 0.373 (313) | 0.312 (137) |
  | host bsum cold (compiler ms) | 0.249 (178) | 0.474 (411) | 0.465 (379) |
  | host bsum dependency-warm | 0.202 (125) | 0.307 (248) | 0.300 (215) |
  | host 50k cold | 0.756 (318) | 1.659 (1200) | 1.847 (1213) |
  | host 50k warm | 0.634 (170) | 0.852 (276) | 1.056 (400) |
  | host 50k missing-output | 0.698 (264) | 0.843 (387) | 1.343 (425) |
  | host std cold / prepared | 0.209 / 0.159 | 0.432 / 0.270 | 0.414 / 0.252 |

  Reuse rows are not yet at GT4. Host 50k warm/missing-output moved up under the load, so it is
  not a measured regression of this change (N=1 under load; R117 was also N=1).
- **Priced remainder (carry), host bsum unchanged exclusive ms vs GT4:**
  - `library-cache-hit` 31.6 vs 2.2: 9 hits x 3 gates of ~1.2 ms.
  - `library-cache-key` 9.4 vs 0.2: one `memo-key` gate per library.
  - executable-cache-hit/key 3.7 vs 0.2.
  - About 80 ms of the 137 ms compiler wall is outside phases: request scope entry (the native
    observation with delay completion plus the first file observations, once per request).
  - 50k host cold: `executable-store-publish` 571 vs 7 (151 leaves x (gate ~1.5 ms + an
    fsync'd entry write + index lock/journal append)) and `library-store-publish` 142 vs 37.
  - Next mechanisms, not done in the timebox: (a) batch leaf publication under one index lock
    and journal append; (b) a cheaper loaded-image binding walk (~1.0 ms per gate, 547 bindings);
    (c) a decision on gate granularity per batch of served objects (R79/R80 owner; trust design).
- **REV-LLVM F1 (S5-R131), fixed.** A reused held-file identity in `LoadedIdentity` re-reads the
  file tuple (file ID, size, times, update sequence) and refuses one that differs from the tuple
  recorded at first observation. This restores the pre-INT-5 detection of a write made through a
  writable mapping created before the scope; an unchanged tuple still skips rehashing.
  Regression: NativeImageTests `a held loaded image whose file tuple changed is refused`
  (test seam `Scope.PerturbRecordedTuple`). Focused NativeImage, ToolchainFileLease,
  CompilerBuildIdentity and `Slice=architecture`: 289/289 (TRX
  `.buk/test-results/8b9eba986f644438bee4514ce64cf2ac`). Check cost with the tuple re-read:
  1.43–1.50 ms (probe, 300 checks, two runs), unchanged from ~1.5 ms.
