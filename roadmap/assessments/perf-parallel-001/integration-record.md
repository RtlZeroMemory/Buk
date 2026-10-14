# PERF-PARALLEL-001 integration record

Sprint 5 integrates the worker budget, parallel front end and MIR, and stable native partitions
under the [sprint spec](../../slices/PERF-PARALLEL-001.md) and
[compiler performance plan](../../compiler-performance-plan.md).

## Setup (12 October 2026)

COORD-S5 verified a clean main checkout and fetched base
`2d5e2a3bb2a0c69fadfe7b52ebc1e71e1f47cc20`, the PR77 merge. The integration branch is
`slice/perf-parallel-001`; separate member worktrees start at that base. The owner reviews and
merges the final PR. Implementation, member reviews, integration checks, S3 and GT5 remain
pending.

The initial `slice-pr` attempt was refused because the new branch had no commits relative to
main. This setup record establishes the draft PR's first reviewable commit. No compiler build,
test, gate or capability qualification is claimed by it.

## BUDGET integration (13 October 2026)

The coordinator authorized exactly `e7e674b1eca02add64abb01ad9d612e47649ef80`,
tree `3137d9d93654a4dc6b46269c773d094fca785f99`, after the same independent
reviewer's third report cleared both BUDGET findings. INT merged it with
`--no-ff` at `9e1dd3f8b76c31df3b7d66932a3a6ec544fee1fb`, tree
`4b1d70739db4128e2f8d7721b03cc96a7090d19a`. Its parents are setup
`9b1bb567970fc4370e96de159835c9493a062298` and that exact reviewed member.
There were no conflicts. The coordinator named this merge as the other members'
single rebase target; subsequent record commits do not replace that target.

Fresh qualification ran in this integration worktree on the frozen merge tree.
All 331 reviewed production/compiler/Std/registration hashes matched; the current
Release test assembly and source manifests are recorded under `.buk/int-g1/`.
All tracked files stayed unchanged until each harness and heavy wrapper completed.
The completed Release build reported zero warnings and errors. Fresh grants used
the private `.buk/int-g1/private-numeric/cache` and `keys`, prepared 20 libraries,
and passed after one grant pass.

| Selection | Executed / passed | Actual TRX run directory |
| --- | --- | --- |
| `Slice=workers\|Slice=query\|Slice=architecture\|FullyQualifiedName~FactProducerGate\|Slice=cli` | 563 / 563 | `762d08c7ade74af9830ba7f89062d286` |
| `Category=Native\|Category=PerfParity\|Category=IncrementalParity` | 1,579 / 1,579 | `73e20564933d4de9a4102234859f7e61` |
| `Category=Corpus` | 4,819 / 4,819 | `bc680248490f49ef8266700817ac8131` |

Every selection had zero failures and skips. API coverage includes WorkerBudget (37),
WorkerFlightResolution (40), Query (92), recorder (2), configuration (6), emission (4),
worker architecture (1), CompilerCli (129), CompileHost (18), RequestInput (16)
and FactProducer (28).
The native/parity run executed the original controlling goldens without recapture.
The corpus executed all 4,791 cases in sixteen shards, CorpusHeader (27) and one
CompileHost case. These counts describe executions, not disjoint suite totals.
Actual summaries and the accepted execution logs are preserved in `.buk/int-g1/`;
each TRX names this worktree's own Release assembly.

API and native/parity selections used heavy Slots1 with `DOTNET_PROCESSOR_COUNT`
removed and `MSBUILDDISABLENODEREUSE=1`, preserving real explicit jobs 1/2/8 probes.
Grants, corpus and numeric policy used ordinary heavy slots and processor count 2.
Production verification was selected by absent `BUK_VERIFY`.

Fresh strict numeric policy passed: 39 sources, zero violations, all 40 target
qualifications passing, Production mirWork exactly **5,344,379**, distinct
**1,019,595**. The report is
`.buk/int-g1/private-numeric/production-strict.json`; its source identities and
SHA256 are retained in the integration evidence manifest. Target qualification
does not claim Linux native execution. The first-merge checkpoint `check` passed
truth, format, build reuse, architecture and its 33 executed gates, ten tracked
locks, scalars and diff-check. Its completed log is
`.buk/int-g1/budget-merge-check.log`; the final frozen-record check is retained
separately as `budget-merge-check-final.log`.

This qualifies the BUDGET merge. Other members, the combined jobs/fresh/incremental
matrix, metadata/native golden consolidation, the one authorized full pre-check,
final Tier C reviews, S3 and GT5 remain open. INT has changed no production code
outside the reviewed BUDGET merge and has run no full suite or S3.

## Integration preparation

The original Sprint4 S3 TRX has 11,067 passing rows. Source-class aggregation must
include dotted method names that appear under additional raw TRX class-name
buckets: IncrementalParity has **30 rows / 643.998 test-seconds**, BodyReuse has
**22 / 390.465**. The former main-bucket summaries (25 / 580.848 and18 / 378.166)
are incomplete class totals. Original raw names and intervals remain preserved in
`.buk/int-g1/s3-tail-original-pricing.json` with the authentic TRX SHA256.

The two 50k facts already overlap in separate classes (469.683 and 458.083 seconds);
each complete dependent edit/revert sequence stays intact. The sealed MIR parity
fact covers 515 rows in 363.378 seconds. S5-R12/R64 authorize splitting independent
script/package/MIR groups into distinct default collections through their shared
owning helpers, retaining every assertion and proving discovery and actual TRX
overlap. No timing gain or S3 wall result is inferred from these historical prices
or the focused integration selections.

S5-R64 assigns INT the request-boundary `ParentHasConsole` snapshot and
ChildProcess launch repair. The first merge itself contains neither integration-only
repair. S3 partitioning remains pending.

## Console transport checkpoint (13 October 2026)

CONSOLE-CHILD-PROCESS1 is implemented at the existing owners: BuildRequest captures
Windows console association once (non-Windows and missing DLL/entry point default
to false), CompileHost carries the serving parent's snapshot, and ChildProcess
uses its inverse for CreateNoWindow. Streams/environment/error/cancellation remain
with the same launcher. No client flag, phase process read, product key input,
new production owner or language primitive is added.

The genuine failing-before regression is TRX `029f595553da46e79728cfa127b9352c`:
the detached row passed and the captured-associated row failed because the original
launcher still forced CreateNoWindow=true. The completed current focus is
**23/23**, zero skips, TRX `7725551f116f41b1beec19b70f636f1f`, with a clean
test rebuild. It exercises both flags, unchanged redirected streams/working
directory/environment/closed stdin, unavailable API guards, unrelated exception
propagation and both host snapshot values against conflicting client input.

Three actual Windows process observations additionally cover an associated hidden
console parent with redirected output, a detached parent, and detachment after
capture. The isolated observer invokes the same compiled BuildRequest/ChildProcess
owners and obtains exact internal result properties without widening production
visibility. A hidden console shell establishes genuine association; every child
stays hidden or inherits that hidden console, drains both pipes and sees empty
stdin. The late-detachment row pins the unchanged request snapshot and launch
flag, current changed parent association and no popup; it does not assume an
unpromised child association after external parent detachment. Raw observations
are retained under `.buk/test-artifacts/console-observation-*/observed.json`.

Failed formatter/parser attempts and invalid fixture runs remain preserved:
native apphost passed to a managed loader (`16e08a62`), inaccessible internal
record properties (`bc8bb1bd`), and requested-associated PowerShell that was
actually detached (`94176165`, 21/23). These are not passing Windows evidence.
The hidden-shell fixture fixes the precondition without changing the console
producer/launch policy or weakening their controlling assertions.

Current qualification on this settled console source completed:

- Fresh private grants prepared 20 libraries in one pass. Strict Production numeric
  policy passed all 40 target qualifications with zero violations and exact
  mirWork **5,344,379**, distinct **1,019,595**. Report
  `.buk/int-g1/console-private/production-strict.json`, SHA256
  `f94ae3fbd3c36c7206ecd195c545e0a77641776ff627a85a5c545c60b6ad7793`.
- Current owning/neighbor selection passed **646/646**, no skips. It includes
  `Slice=workers|Slice=query|Slice=architecture|FullyQualifiedName~FactProducerGate|Slice=cli`
  and NativeExecution, NativeIo and NativeWriteFailure classes. Actual class census
  includes RequestInput (21), CompileHost (20), CompilerCli (129), NativeExecution
  (43), NativeIo (10), NativeWriteFailure (23), Query (92), WorkerBudget (37),
  WorkerFlightResolution (40), configuration (6), emission (4), recorder (2) and
  FactProducer (28). TRX `b924693f02d44b3e96a430041c7e0f0b`; accepted log and
  complete class summary are `console-neighbors.log` and
  `console-neighbors-summary.json` under `.buk/int-g1/`. Explicit jobs used heavy
  Slots1 with the processor cap removed. All tracked files stayed frozen until
  harness acceptance and wrapper completion.
- The completed checkpoint `check` passed truth, format, build reuse, architecture
  and its **33/33** executed gates, ten tracked locks, scalars and diff-check.
  TRX `7bcfb326ff4b4a8680cba13f41d1311f`, log `console-check-final.log`.
  The final frozen-record recheck and source/test/assembly identities are retained
  separately in the console handoff manifest.

This is console owning/neighbor qualification, including native error, cleanup,
handle and host cancellation/recovery coverage. The earlier whole native/corpus
qualification stays explicitly versioned to the first BUDGET merge; it is not
claimed as a rerun on console source. No full suite, S3, golden recapture, timing
gain or S3 class split has run. The coordinator directs writer rotation at this
complete console checkpoint, before the larger S3 mechanism.

## S3 composition checkpoint (13 October 2026)

S5-R12/R64 is implemented in the existing IncrementalParityTests,
BodyReuseParityTests and MirRenumberingParityTests files. Independent corpus
packages, declaration scripts and cross-body fact scripts use separate default
xUnit classes and their existing shared comparator. Each complete edit, retry,
revert, capacity and recovery sequence stays together. Independent BodyReuse
facts also have separate classes. The two 50k dependent facts and every fixture
remain unchanged. Runner configuration, framework version, traits, project
registration, S3 coverage and all goldens are unchanged.

The sealed MIR comparison runs in eleven disjoint groups: reclaim (50 rows),
defer (61 + 61), edge reclaim (56 + 56 + 56), specialized (50), materialization
(20), the sealed phase chain (5), and dense borrow (50 + 50). The ten
materialization source builds still produce their paired generic/instantiated
rows together, and the sealed phase chain still compiles once. The existing
renderer, complete decided/position-free hashes, DS1/C5 exceptions, exact row-set
equality, scoped-local assertions and C5 alternate hash checks are retained.
An additional census asserts complete and duplicate-free coverage of the same
515 original rows. No metadata golden transition is included here; original
R23/R46 controlling failures remain preserved for final combined consolidation.

The accepted focused run is **64/64**, zero failures/skips, TRX
`9dacb06efc344eb69bac18c55aba9015`. All 52 original incremental/body-reuse
scenario discovery names and arguments match exactly after the class prefix
changes. MIR contributes eleven group executions and one coverage census in
place of its single original fact: **eleven additional discovered tests**, with
the same 515 comparisons. Actual test intervals overlap within each owner:
MIR edge-reclaim groups overlap 117.089 seconds, incremental corpus groups
67.222 seconds, and BodyReuse depth/fact groups 13.247 seconds. The complete
discovered rows and interval evidence are in `.buk/int-g2/composition-proof.json`.

| Owner | Current executed tests / default classes | Original S3 test-seconds | Current focused test-seconds | Largest current class test-seconds |
| --- | --- | --- | --- | --- |
| Incremental parity | 30 / 17 | 643.998 | 612.841 | 93.762 |
| Body reuse | 22 / 17 | 390.465 | 211.265 | 41.078 |
| MIR rank parity | 12 / 12 | 363.378 | 828.021 | 125.489 |

These are composition prices, not a timing gain: the original authentic S3 ran
Shadow-assert, this focused run used Production, and both share the machine.
The higher summed MIR duration includes overlapping execution; no S3 wall or
gate result is inferred. Current focused tests took 166.6 seconds through the
harness. Setup creates the same private package/session builds; the split adds
small golden reads and xUnit class dispatch, with no duplicate source build or
smaller fixture substituted.

The preserved first attempt failed during the test build: moving two bodies
into BodyReuseParity left their module-qualified self references unavailable
inside that module. Correcting those calls to the existing local functions
fixed the owning test organization; no tests ran in the failed attempt.
`focused-01-testbuild-failed.log` preserves its sixteen cascading errors.
The current harness rebuild passed with zero warnings/errors. All tracked
files stayed frozen until the harness and heavy wrapper fully returned.

The preservation audit matches 23 existing scenario/hash bodies, including both
50k facts; every one is unchanged apart from the necessary local call spelling.
All 340 compiler/Std/parity-fixture/runner/project/package-pin paths in the
before manifest are byte-identical. The rebuilt compiler DLL retains SHA256
`d351edaf9a6b3e3cdfbe5c1ce556167b82abb77ae6eb5b84623e23ebad4fef4f`.
Production/numeric evidence therefore remains the separately versioned console
checkpoint; no new numeric, whole-native, corpus, full-suite or S3 execution is
claimed. Check acceptance, test/source/assembly hashes and the clean checkpoint
identity are recorded separately in `.buk/int-g2/composition-report.json`.

The composition checkpoint check passed truth, format, build reuse, all 33
executed architecture gates, ten tracked locks, scalars and diff-check. Its
final frozen-record recheck is versioned in the same manifest.

This completes the preparation owner. Later member merges still require exact
coordinator MERGE messages; combined goldens, jobs/fresh/incremental proof,
T5.6 documentation, pre-check, final reviews, S3 and GT5 remain open.

## Human-requested WIP consolidation (13 October 2026)

The human stopped sprint implementation and requested consolidation for a
MUSE SPARK coordinator handoff. The coordinator verified these exact clean,
pushed member heads and authorized the following `--no-ff` merges in dependency
order. This authorization permits **unreviewed WIP consolidation only**; it is
not member clearance, combined qualification, PR readiness or publication.

| Member | Exact member head | Merge commit | Exact parents |
| --- | --- | --- | --- |
| BUDGET | `d97f69499df5a092c0c802476a4e503d4fd41af8` | `a8c4b6bd0f622bc047249c8fa01b0216b7fedaf8` | `85b554948bf13cce51adee8b3ef716d2ff8f10d7`, `d97f69499df5a092c0c802476a4e503d4fd41af8` |
| FRONT5 | `a6dad71d73d13940e4f3bae73871b54a9d0d22b6` | `bff1bcc828523d6a5fdac8cf5ece46db5d5561a7` | `a8c4b6bd0f622bc047249c8fa01b0216b7fedaf8`, `a6dad71d73d13940e4f3bae73871b54a9d0d22b6` |
| MIR5 | `764328f2dee03113bd6f59fbe328794899169777` | `e63b9c254ad042ff00be9491d801c3c09f8b60c1` | `bff1bcc828523d6a5fdac8cf5ece46db5d5561a7`, `764328f2dee03113bd6f59fbe328794899169777` |
| PARTS | `a7cb3e0709dd1035ef54aee9f43b6d22fcae3da2` | `6b26c0a065a6e84fe900a643ebb6e31c7966c0ed` | `e63b9c254ad042ff00be9491d801c3c09f8b60c1`, `a7cb3e0709dd1035ef54aee9f43b6d22fcae3da2` |

BUDGET had no conflicts. FRONT's three conflicts combined request Workers with
authority inputs in PackageCompilation/SourceFreeCompilation and retained both
ImportFacts test additions. MIR's eleven conflicted paths retained the shared
materialized-member catalog and alternative declaration observations, FRONT's
lowering/current preparations, both sets of metadata tests, the exact CopyBounds
transport caller and INT's independent parity classes. Registrations and decision
evidence were combined; MIR's additional mir-work capacity row was retained.
PARTS' four conflicts retained its held native scope/object-set/refusal envelope,
FRONT's Layers fields/authority inputs, BUDGET's worker wait and all owner records.
The **R75 unconditional native refusal guard remains intact**.

Only the minimal conflict-resolution build was authorized. Its first attempt
compiled production projects but failed test compilation with fourteen cascading
errors from old single-object fixture fields, a missing authority tuple and a
duplicate metadata test type. Mechanical migrations preserve every test case and
assertion: the existing synthetic object-set helper, exact ordered materialized
object-byte comparisons, explicit authority inputs, the ordered backend object
set and the distinct MIR metadata test class name. The repeat Release build
completed with **zero warnings/errors** (96.6 seconds). Logs are
`.buk/consolidation/build-01.log` and `build-02.log`; the failed attempt remains.
Compilation is not runtime, work/capacity, cleanup or native authority proof.

No combined tests, check, grants, numeric policy, full suite, review, S3, GT5,
golden recapture or publication ran. Prior evidence stays tied to its original
source/tree, including INT's `85b55494` composition checkpoint and the members'
individual reports. Primary T5.2/T5.3/T5.5, R125 heap repair, final native consumer
qualification, combined parity/goldens and final documentation/gates remain open.
Member branches and histories are preserved. The final clean pushed identity,
build/source provenance and unresolved work are recorded in
`.buk/rotation/muse-spark-integration-handoff.md`; INT stops after that handoff.

## Cleared-member merges (14 October 2026, S5-R108/R109)

After all three members were cleared by independent member reviews, the coordinator merged the
cleared heads `--no-ff` in FRONT -> MIR -> PARTS order over the consolidation tip `591789fcc`:

| Member | Cleared head | Merge commit | Conflicts and resolution | Executed proof (coordinator) |
| --- | --- | --- | --- | --- |
| FRONT5 | `2b0e1164c9d6d0bb59918bdf3202320f5d1ce09d` | `d0a9fd9c6` | none | build 0/0; focused 76/76 (TRX `62d8f94a`) |
| MIR5 | `c2087fac9192c412694911b92c41c29c7594e709` | `5e02ac17b` | `SemanticTypeCatalog.fs`, `TypeNormalization.fs`: both members defined `fork`; FRONT's scope fork kept, MIR's speculative fork renamed `forkSpeculative` at its four call sites | build 0/0; format pass; focused 81/81 (TRX `f3e1e64d`) |
| PARTS | `3393eadb3c610e15732abfbdb6bd72ad34aaae41` | `6b1727aa0` | none | build 0/0 |

**INT-1 (open):** the combined focused run passed 47/48 (TRX `5f299508`).
`NativePartitionTests` build-level parity failed: fresh jobs1 `RequestWork {inference-work:2}`
against jobs8 `{inference-work:2, mir-work:3772}`. The MIR owner fixed it at `9eb9f6cce`
(workers record only what the serial check charges); that fix is under independent recheck and
is merged here only on the coordinator's order. Until then this tip is not a candidate.

### Shared-ownership audit (INT-C1, before the INT-1 fix merge)

Read-only audit of the combined tree `6b1727aa0` against the sprint base and every member head
(BUDGET `591789fc`, FRONT `2b0e1164`, MIR `c2087fac`, PARTS `3393eadb3`, MIR fix `9eb9f6cce`):

- **Registrations are the exact union.** For the decision-log row IDs, the test-affinity
  patterns, the architecture-ledger owner IDs and implementation-group files, the
  FactProducerGate allowlist entries and every project's `Compile Include` list, each entry a
  member added is present here and each entry a member removed stays removed (0 missing,
  0 resurrected). No duplicate affinity pattern, owner ID, ledger file or compile entry. Every
  project compile entry is in the ledger and the reverse (0/0). The one repeated decision ID
  (`CP1`, two rows) already exists twice at the base and is not this sprint's.
- **One worker owner.** `Buk.Base.WorkerBudget` holds the only semaphore and the only task
  dispatch in production (`Map`); `WorkerBudget.shared` is the one production instance
  (BuildRequest, CompileHost, MirWork, BodyReuse). The parallel routes all go through
  `Workers.Map`: body binding (`BinderNodes`), MIR stages (`MirWork`) and partition emission
  (`LlvmModule`). No `Parallel.*`, `Task.Run` dispatch, `ThreadPool` or processor-count read
  exists outside it (CompileHost's two pre-existing `Task.Run` calls are its frame read and
  per-connection serving, not compilation work).
- **One flight owner per concept.** `WorkerBudget.SingleFlight` is the in-request flight owner;
  `SingleFlightLru` (pre-existing, Sprint 2) owns the bounded cross-request process memo and
  waits through the same budget. They are different lifetimes, not two owners of one concept.
  **Finding:** `WorkerSingleFlight` has no production caller. FRONT bound bodies on `Map`
  roots without a flight adapter (S5-R87, P5), and MIR workers are demand-free (PAR.8). Only
  tests use the flight API. S5-R112 rules that it is deleted in one commit after the INT-1
  merge and before the golden recapture.
- **One recorder and one replay owner.** `QueryWorkRecorder` is the only work collector
  (QueryExecutor capture, BodyReuse, MirWork); every captured trace replays through
  `QueryExecutor.ReplayWork`/`ReplayWorkOrRaise` in canonical order.
- **`fork` and `forkSpeculative` are distinct concepts.** FRONT's `fork` (catalog,
  normalization and every binder store) forks each store inside the body's `LayerScope`, so the
  worker's writes journal at canonical locators and the canonical merge replays them.
  MIR's `forkSpeculative` builds an independent scope over shared frozen backing whose only
  contract is hit-only speculation: any write makes the caller discard the fork whole and
  re-materialize serially. Neither replaces the other; no duplicate was found, so no source
  changed in this audit.

## MIR INT-1 fix merge (14 October 2026, S5-R114)

REVMIR-r3 cleared the MIR owner's INT-1 fix (`mir-claude-r3.md`). INT-C1 merged
`9eb9f6cce27f4fdbe428a6daf03a9dc99262b72a` `--no-ff` as `276567d55`, without conflicts
(`CompilationDriver.fs`, `MirWork.fs`, two test files, the MIR matrix). On the combined tree:

- `build`: zero warnings and zero errors. `grants`: 20 lib packages, one grant pass.
- Focused selection, run through the heavy wrapper with `-Slots 1` and no processor-count cap
  so that jobs 1/2/8 are real. Filter: `NativePartitionTests`, `LibraryCompilationMemoTests`,
  `CompilationDriverTests`, `MirWorkTests` and `Slice=architecture`. Result: **266/266**, zero
  skips, TRX `10214133714b40f89644859474ef2700`.
  - NativePartitionTests 31, including the build-level jobs parity that failed at INT-1.
  - LibraryCompilationMemoTests 11, including the INT-1 jobs 1/8 RequestWork fact. The 10
    memo rows that failed on the MIR tree only because of the R75 guard are green here.
  - CompilationDriverTests 21, including the 2 rows that failed only because of the R75 guard.
  - MirWorkTests 11, including the INT-1 cancellation-only fact.
  - Architecture classes: WorkerBudgetArchitecture 2, NumericPolicy 143, primitive
    inventory 18, and others.
- `Category=IncrementalParity`: **31/31**, TRX `cfa7e8b92461489f8bc0dfe59555965f`. These are the
  partitioned corpus/ordinary rows; the Scale rows run in Step 3.
- `Category=PerfParity`: 21 passed, **427 failed**, TRX `7efe5b8e8cab49a7a87d65e10a9a2014`.
  Every failure is a golden or sprint-base comparison: DeferPlan 122, ReclaimPlan 168,
  Primitive 50, SpecializationResidual 50, T1 24, MirRenumbering groups 9, SealedShape 2, and
  2 others. These are the rows awaiting the one attributed recapture (S5-R4/R23/R46). They are
  not cleared here; Step 3.4 classifies every row against the named transitions before any
  golden changes.

### REVMIR-r3 P3 fixes and the S5-R112 flight removal

- `b4c0ea53f`: three fixes from REVMIR-r3.
  - F3: `MirWork.ofExecutor` now takes `chargesWork` as an explicit argument; the session
    passes `true` and the driver passes `BoundAggregateWork`.
  - F2: the INT-1 lib+app fixture is now shared, and a sibling fact pins equal, non-empty
    aggregate `mir-work` at jobs 1 and 8.
  - F1: the MIR matrix citation is corrected.
  - Proof (uncapped, Slots 1): MirWork 11, MirQueryFamily 35, LibraryCompilationMemo 12,
    CompilationDriver 21, Query 101 and NativePartition 31, **211/211**, TRX
    `93ddff7db0db443f81d1ab83e0a7fece`. Format and build are clean.
- `c8524bec4`: S5-R112 removes `WorkerSingleFlight`, its types, the cycle-interrupt and
  flight-root machinery, `RunCanonical`, the Task `Await` overload and the flight-only tests
  (2,303 lines deleted). The project, affinity rule, ledger text and the
  QUERY-CYCLE-RESOLUTION1 status line are updated. `WorkerBudget` keeps `Acquire`, `Run`,
  `Map` and `Await(wait)`, all on production routes.
  - Proof (uncapped, Slots 1): `Slice=workers`, `Slice=architecture`, FRONT (BinderNode 36,
    BodyReplay 20, HirBodyReuse 15, ImportFacts 21) and MIR (MirWork 11, MirQueryFamily 35,
    ContractSchedule 5) plus WorkerEmission 7. Result: 386 passed and 27 failed of 413, TRX
    `2c43abb10a28458884daea8e808b493a`.
  - The 27 failures are exactly the known `T2` import-facts goldens (S5-R86), which wait for
    the Step 3.4 recapture. WorkerBudgetTests runs 32 rows, WorkerConfiguration 6 and
    WorkerBudgetArchitecture 2.

## Step 3.1/3.2: combined integration-only rows and parity matrix (14 October 2026)

All runs are on `e84bca6c0` (combined tree plus the scale-harness store-version fix). Each run
went through the heavy wrapper. Job-count runs used `-Slots 1` with no processor-count cap and
`BUK_JOBS` set. Evidence is in the ignored `.buk/int-c1/`.

| Run | Result | Evidence |
| --- | --- | --- |
| Corpus, `BUK_JOBS=1` | 4,819/4,819, 0 skips | TRX `fdd2cbb230bd457187162b62a2c1d20d` |
| Corpus, `BUK_JOBS=2` | 4,819/4,819, 0 skips | TRX `208ab5c2adc14f719d41e65ccc99699e` |
| Corpus, `BUK_JOBS=8` | 4,819/4,819, 0 skips | TRX `2810eaff017f46a09c2bf8eae0eddb58` |
| `Category=BorrowMatrixSample` (MIR guard-blocked cell, S5-R96) | 4/4 shards | TRX `cbda3b0abd504223aa83d3872107ce33` |
| `scale` CLI one-shot, bsum + 50k, jobs 1/2/8 | every row valid; 15 samples × 3 runs, **0 differences** | `scale-cli-jobs{1,2,8}-b/results.json`, `compare_scale.py` |
| `scale -ViaHost -OrdinaryBuilds`, bsum + 50k, jobs 1 and 8 | every row valid; no CMP001 (host 50k route repaired, FRONT P2c) | `scale-host-jobs{1,8}-b/results.json` |

- **What the comparison covers.** Non-`.bki` output hashes (support/bucket objects and
  executables), `.bki` section hashes (`bkiContents`), compiler counters, runtime check exits and
  stdout/stderr, and cache hit/miss events. `.bki` container file hashes differ between every
  sample, even inside one run, because of per-run private signing keys, so the section hashes
  are the comparison. Work totals are compared by numeric policy and the test oracles, not by
  `scale`.
- **The dependency-cache scenarios now run on the CLI.** The MIR member recorded them as
  guard-blocked (S5-R96).
- **Scheduling counters.** `functions-verified-speculative`, `functions-materialized-speculative`
  and `contracts-precomputed` appear only at jobs > 1. They count dispatch decisions, not work
  or outputs, and are reported separately.
- **Host route, jobs 8 vs 1.** Outputs and `.bki` sections are equal. One counter pair differs on
  the 50k edit: `bodies-bound` 1 vs 1,035 and `bodies-replayed` 4,215 vs 3,181. This is FRONT P8's
  recorded REPAIR remainder (retained body reuse degrades at width, outputs equal). It goes to
  the coordinator as a job-dependent reuse counter.
- **INT-2 (blocking, S5-R115).** The host 50k private edit takes **131.2 s at jobs 1** and
  **167.8 s at jobs 8**; GT4 measured 18.1 s. `sf-mir-lower` is 111.1 s and 142.3 s exclusive.
  At jobs 1: functions-lowered 36, mir-lowered-refused 35, application elisions 5,316,610. The
  CLI edit's MIR total is 11.5 s. The MIR owner repairs this in
  `slice/perf-parallel-001-mir-int2`; INT merges it on order, before the single recapture and
  the final parity/comparator re-proof.

## Step 3.3: REV77-02 on the combined tree

This reruns REV77-02's exact r1 selection, minus the WorkerFlightResolutionTests class that
S5-R112 deleted. Result: 116 passed and 27 failed of 143, TRX
`c304ce35ea304b9681659a1912273d19`.

- **The exact 16 retention rows are green.** These are the 6 `actual product memo waits` rows in
  LibraryArtifactCacheTests and the 10 original LibraryCompilationMemoTests rows. The memo
  class now has 12 rows, including both INT-1 facts.
- Also green: WorkerBudget 32, ImportFacts 21, HirIdentityCatalog 25, HirIdentityMetadata 4,
  MirIdentityMetadata 4 and MirFunctionKeyTransport 6.
- **The 27 failures** are `ImportFactsTests.T2.1`: corpus 24 and dogfood 3, all
  "Collections differ" against parent goldens. These are r1's 27 attributed T2 golden rows,
  which wait for the single Step 3.4 recapture.
- So every one of r1's 43 classified failures is now either green (16) or a row in the
  pending recapture (27).

## Step 3.4 classification (before the recapture, INT-C2)

Executed on `ffacbf061`-equivalent sources with uncommitted, restored hooks; no golden changed.

- **MIR families (S5-R23/R46).** A rank-text hook over all eleven MirRenumbering groups
  (PerfParity TRX `b0811613`, 21 passed / 427 failed, the same 427 as `7efe5b8e`) compared
  with the golden-era capture `e5cc0dda`: 515/515 rows, 0 missing/added/unscoped. 415 complete
  hashes changed (t1-4 50, t1-5 20, t1-6 50, t3-2 122, t3-3 168, sealed-phase 5); the 100 t3-7
  rows are text-identical. Every changed row carries exactly one `StableFunctionKeys=` span and
  exactly one (empty) `SourceCoordinates=` span; with only those removed, the text equals the
  golden-era text byte for byte. No row changed its hash with an equal text. The failing tests'
  actual/golden pairs equal the new/old hashes for DeferPlan 122, ReclaimPlan 168, Primitive 50,
  SpecializationResidual 50 and Materialization 20; SealedShape lists exactly the 410 sealed rows.
- **Native families (S5-R4).** Each test's own `BUK_PARITY_CAPTURE` mode, with the t4-6 decided
  LLVM assertion kept running: t1-11 (NativeOutputParity), t2-1 (ImportFacts), t1-7
  (InterfaceRequest) and t3-13 (WireClosure). Every `.bki` payload, selection, closure and
  diagnostic row is unchanged (95, 156, 21, 72 rows). Every single `<name>.obj` is replaced by
  `<name>.support.obj` plus `<name>.bucket-NNN.obj` (118, 144, 22, 40 objects); executables
  (23, 27, 17) and both inspection LLVM texts (22 cases) change. Two captures were identical.
- **LLVM texts.** Base `2d5e2a3bb` and head texts of the 22 inspected cases, compared entity by
  entity (every define, global and used declaration): 0 unmatched entities in all 44 texts after
  only the partition transforms. These are: the 10 module-private runtime helpers and 2
  allocator providers named `__buk_helper_<64 hex>` with external linkage, plus 12 closure
  helpers whose helper discriminator now includes the codegen policy identity (the injective
  rename has 540 entries); private functions made object-external; COMDAT spelling; the
  linker's merging of structurally equal named types; unused declarations dropped by the link;
  entity order; and `; preds` comments.
- **Objects.** `llvm-nm` over the 22 cases (108 package object sets) and the t1-7 files (22
  sets): the union of a package's partition objects defines exactly the base object's external
  symbols, plus the shared `__buk_helper_*` support helpers and the formerly private
  `__buk_<pkg8>_<fn64>` functions. There are no duplicate definitions apart from the MSVC
  `__real@` constant-pool COMDATs, and undefined external references are unchanged.
- **Base check.** The base worktree passes NativeOutputParity 24/24, and its t1-7 capture
  equals the golden. Scripts and outputs are in the ignored `.buk/int-c2/`.

## Step 3.7: full diagnostics against the sprint base (INT-C2)

The Sprint 4 dump instrumentation (corpus, borrow matrix with the pinned seed `2d5e2a3bb`,
dogfood and Std packages) ran on a throwaway detached base worktree at `2d5e2a3bb` (4,824/4,824)
and on the combined tree at `9165ae141`-equivalent sources (4,824/4,824 passed). The harness
issued no evidence for the head run because a records-only commit landed during it, so the
counts come from the log. The dumps are byte-identical: 4,791/4,791 corpus, 3,005/3,005 matrix
and 23/23 packages, with no case missing or added on either side. Diagnostics, outcomes,
positions, related spans and notes are therefore unchanged.

## MIR-INT2 merge (S5-R115, INT-C2)

`10615f5a9` merged `--no-ff` at `e490d89d0` with no conflicts. Build: 0 errors. Focused
MirLoweredIdentityProduct, MirQueryFamily and HirIdentityCatalog: 66/66, TRX `43083f38`.

## FIX-C1 merge (S5-R121/R122, INT-C2)

`690b3c665` (final-review code findings SCHED-F1/F2/F4/F5, LLVM-F1/F2/F6, DET-F3) merged
`--no-ff` at `ce70bf2ec` with no conflicts. Build: 0 warnings. WorkerBudget, TargetMachinePool,
NativePartition, WorkerEmission and `Slice=architecture`: 273/273, TRX `1ed971b1`. The
REV-SCHEDULER recheck N1 (P3) fix restores the `"\n"` separator of the target-machine pool key
in `LlvmModule.withTargetMachine`. The value is unchanged; the edit is for readability only.

Before these merges, the staged recapture was applied as a dry run on `bb56fa52e` and then
restored. `Category=PerfParity`, ImportFacts and WireClosure passed 536/536, TRX `5d1cfeed`.

## PARTS-INT4 merge and REV-LLVM recheck items (INT-C2)

PARTS-INT4 `c248795c3` (cheap native observation checks; current leaves are not rewritten)
merged `--no-ff` at `68ae96d05` with no conflicts; it carries the already merged INT-2
commits. Build: 0 warnings. NativeImage, NativePartition, LibraryArtifactStore/Cache and
CompilerBuildIdentity: 169/169, TRX `4c1b7813`.

REV-LLVM's INT-4 recheck (P3, `final-llvm-recheck2.md`) is applied in one commit:
- N1: every non-hit `LibraryArtifactStore.lookup` outcome forgets the entry, including the
  role mismatch and a failed bounded read.
- N3: the `current` table is keyed by the store's key ID plus the entry path.
- N2: `compiler/llvm-backend.md` lists the labelled memo sites. `memo-publish-leaf` runs only
  for a leaf that is actually written, and `cold-publish-leaf` is the executing matrix row.

Build: 0 warnings. LibraryArtifactStore/Cache and NativePartition: 95/95, TRX `7893f1d7`.

## FRONT-INT3 merge, the one recapture and the post-merge proof (INT-C2)

FRONT-INT3 `12594972d` (INT-3, INT-3b and DET-F2) merged `--no-ff` at `3b9fe1133` with no
conflicts, and the build passed with 0 warnings. That was the last merge.

The staged recapture was applied to the settled tree, which then passed `Category=PerfParity`,
ImportFacts and WireClosure 536/536 (TRX `f7276bc2`) before anything was committed. It was
committed as one commit, `1c1d79082`. See the [golden transition](golden-transition/README.md).

The post-merge driver (`.buk/int-c2/post-merge.ps1`) ran every stage serially through the heavy
wrapper:

| Stage | Width | Result | TRX / output |
| --- | --- | --- | --- |
| `Buk.Tests.Incremental*` + BodyReuse + MirRenumbering | jobs 1 | 68/68 | `cd4be69a` |
| `Buk.Tests.Incremental*` | jobs 2 | 32/32 | `30853bd6` |
| `Buk.Tests.Incremental*` | jobs 8 | 32/32 | `937a954a` |
| BodyReplay*, BodyReuse*, HostRetention* | jobs 8 | 49/49 | `06058bcc` |
| Corpus | jobs 8 | 4,819/4,819 (jobs 1 and 2 were already on record) | `72866d37` |
| Scale CLI, 50k + bsum | jobs 1 vs 8 | 15 samples each, all valid, 0 differences (`compare_scale.py`) | `.buk/int-c2/post/scale-cli-j*` |
| Scale host (`-OrdinaryBuilds -ViaHost`) | jobs 1 vs 8 | 11 samples each, all valid, 0 differences; the 50k edit binds 1 body and replays 4,215 at both widths | `.buk/int-c2/post/scale-host-j*` |
| Grants, then strict Production numeric policy (`BUK_VERIFY` absent) | default | 39 sources, 0 violations, mirWork **5,344,379**, distinct 1,019,595 | `.buk/int-c2/post/numeric.json` |

**S3 composition (3.8).** The jobs-1 TRX discovers 67 composition rows, all passed, with no
duplicates. All 52 original scenarios are present.
- One scenario was split by MIR5 `7b1453d1d`: the capacity-boundary fact gained a `limit`
  argument, so its two rows (aggregate false/true) became three, with `inference-work` and
  `mir-work` limits.
- One fact was added by MIR5 `a61c231f6`: "one shot source coordinates stay empty".
- MirRenumbering has the 11 disjoint groups, the census, and the S5-R118 anti-vacuity fact.

**S5-R117 screen (indicative; Repeat 1, quiet-check-free).** These are GT4's M2
(`-OrdinaryBuilds`) and M3 (`-OrdinaryBuilds -ViaHost`) shapes, using workloads bsum, std and
scale at size 50000, default jobs, run uncapped through the wrapper. The phase attribution
compares exclusive times with the GT4 raw samples (`r117-phases.py`).

Rows within 20% of GT4 or better:
- CLI 50k cold 23.25 s (GT4 35.95 s) and CLI 50k edit 18.89 s (32.78 s);
- host 50k edit 10.62 s (18.15 s);
- the bsum CLI build rows, host bsum private edit 0.546 s (0.652 s) and host Kernel edit.

Rows more than 20% worse than GT4 are all no-compile reuse rows:
- CLI: bsum unchanged ×1.45, bsum missing-output ×1.38, 50k warm ×1.62, 50k missing-output ×1.56.
- Host: bsum unchanged ×2.97, bsum cold ×1.90, bsum dependency-warm ×1.52, bsum missing-output
  ×1.37, 50k cold ×2.19, 50k warm ×1.34, 50k missing-output ×1.21, std cold ×2.07, std
  prepared ×1.69.

The attribution points at the product-reuse paths, not at route, warm-up or Repeat. CLI rows
are fresh processes, so warm-up does not apply to them.
- `library-store-hit` rises from about 2 ms to 67-95 ms and `library-store-admit` from about
  60 ms to 120-137 ms. `loadObjects` authenticates the partition object set per package, and
  this sprint added the observation checks.
- `executable-store-admit` is new and costs about 435 ms on the 50k CLI warm and missing-output
  rows.
- On the host, `library-cache-hit` rises from about 2 ms to 54-92 ms. It runs `publishServed`
  with a per-partition `contains` probe and the `memo-publish-served` check. `library-cache-key`
  rises from about 0.2 ms to 18 ms.
- `executable-store-publish` on the host 50k cold row rises from 7 ms to 644 ms, and
  `library-store-publish` from 35 ms to 152 ms.

Reported to the coordinator as an S5-R117 finding. The owner is the PARTS store and memo
reuse path.

## Full pre-check and fixes PC-1 to PC-5 (S5-R129, INT-C2)

The pre-check ran on `d15a0666b` (shadow-assert, through the wrapper, no cap). Result: 11,465 of
11,471 passed, TRX `d03350d1`. Six rows failed. The focused and category runs did not cover
any of them. Each one is repaired in its own commit:
- **PC-1** `edf8af426`: StructuralFingerprintTests holds a sixth inline set of complete
  sealed-phase roots, outside `Category=PerfParity`. Its old and new hashes are exactly the
  classified sealed-phase rows, which completes the one recapture.
- **PC-2** `81d7980c0`: the queue-wrap test looked up the runtime helpers by their old private
  names. `NativeSymbols.keyedHelper` is now the one owner of the keyed-helper formula; names are
  byte-identical. The test computes the symbols from the program's identity package and its
  codegen policy.
- **PC-3** `c108c237c`: the prepared-Std store now holds exactly two library entries plus
  exactly the partition entries their receipts reference.
- **PC-4** `3572c7789`: the session measurement now asserts the FRONT5 I1 whole-closure import
  layer route. Each operation either prepares (miss or bypass: the three preparation phases run
  once) or is served (hit: none of them run), never both. No production phase record was lost.
- **PC-5** `0cd27e303`: the command-line borrow-matrix engine compiles
  `BorrowMatrixArtifact.fs` in `dotnet fsi`, and that driver called the test-only
  `NativeSupport.writeObjects`. `NativeObjects.partitionPath` and `write` now own the partition
  object file naming, which existed three times before; the test copy is deleted.

Proof: all six rows plus their classes and the native consumers of the moved helper pass
906/906 (TRX `53a9b561`). `check` passes.

## PARTS-INT5 merge (S5-R128, S5-R131, INT-C2)

`e64546217` merged `--no-ff` at `69a9b3334` with no conflicts. It carries the INT-5 fix for
the gate costs of the reuse path, the R117 finding. It also carries the S5-R131 F1 fix, which
re-reads the native image tuple on a cached hit. REV-LLVM's recheck4 cleared it.

Build: 0 warnings. NativeImage, ToolchainFileLease, CompilerBuildIdentity,
LibraryArtifactStore/Cache, NativePartition and `Slice=architecture`: 384/384, TRX `a57aa6ea`.

## S5-R132: the loaded identity stores the validated tuple (INT-C2)

REV-LLVM final N1 (P3, trust) is fixed. On the first observation, `LoadedIdentity` re-read the
file tuple after `observe` had hashed the file, so a write between the two reads could pair a
post-write tuple with a pre-write hash.
- `observeValidated` now returns the hash together with the tuple it was validated under: the
  tuple a trusted record matched, or the one that held across this hashing.
- The scope stores exactly that tuple, and stores nothing when the tuple was unstable or
  unavailable.

A unit test pins the returned tuple. NativeImage, ToolchainFileLease, CompilerBuildIdentity and
`Slice=architecture` pass 290/290 (TRX `47e3509d`).

## NR-1: native-run checks the partition set (S5-R133, INT-C2)

S3 passed the suite, 11,474/11,474 (TRX `ea59d2c5`). Its `native-run` step then failed, because
`Invoke-NativeRun` still expected the single object `native-spine-basic.obj`. Under CS-NATIVE2
the build emits `native-spine-basic.support.obj` plus `.bucket-000.obj`.

The step now checks the partition set strictly: exactly one support object, contiguous buckets
`000..N-1` with N a power of two, and no other `native-spine-basic*` object (so no plain stem
object). The executable and exit-42 checks are unchanged. No other tool in `tools/` assumes a
single `<stem>.obj` or `.o`.

Proof: the step, invoked as `validate` invokes it, passed with exit 42 and the set
`support` + `bucket-000`. `harness-test` and `check` also pass.
