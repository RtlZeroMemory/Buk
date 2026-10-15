# Compiler performance plan

**Accepted, 9 October 2026 (COMPILER-PERF-PLAN-001); decisions in §7 decided under
the owner's delegation the same day. This is delivery step #1 in the
[roadmap](roadmap.md). Implementation rulings in §10 take precedence over any
sprint-spec text they touch.**

Language and Std development are paused until the compiler is fast and its
architecture is ready for the long term (owner direction, 9 October 2026). This
plan is that pass. It is measured first, attributed second and designed third:
every task names the measured cost it removes. The measurements, the attribution
and the sceptic reviews behind every number are in the
[baseline assessment](assessments/compiler-performance-baseline-2026-10-09.md).

This plan owns the target architecture, the sprint order, the gates, the
measurement protocol, the decisions and the risk register. Each sprint's spec
owns its tasks, acceptance and test plan:

| Sprint | Slice | Theme |
| --- | --- | --- |
| 1 | [PERF-REDUNDANT-001](slices/PERF-REDUNDANT-001.md) | Repair the measurement path; delete repeated work without changing any output |
| 2 | [PERF-PRODUCTS-001](slices/PERF-PRODUCTS-001.md) | Shared, prepared and persisted products; early cutoff; true no-op; the compile host |
| 3 | [PERF-VERIFY-001](slices/PERF-VERIFY-001.md) | Verify once at the fact-complete phase; dense analysis state |
| 4 | [PERF-IDENTITY-001](slices/PERF-IDENTITY-001.md) | Stable identities and query families: incremental at module and body granularity |
| 5 | [PERF-PARALLEL-001](slices/PERF-PARALLEL-001.md) | Parallel pipeline and native partitions |

```text
1 ── 2 ── 3 ── 4 ── 5
```

They run in sequence: each sprint's gate is measured on the landed result of the
one before. Nothing else takes the S3 slot or the compiler owners while they run
(ERA1 report §9); docs-only work may run alongside.

## 1. Where the compiler stands (baseline `8c1767cb`)

| Budget | Baseline |
| --- | --- |
| Compile work (strict numeric policy) | mirWork **9,655,514** of 10,000,000 (96.6%). Std.Kernel is 84.4% of it: its pipeline is charged 30 times. The work of compiling each package once is 1,582,076. |
| Suite and S3 | S3 **31.5 min**; tests step 29.3 min, 9,130 tests, 19,125 test-seconds, CPU-saturated at 12 xUnit threads. Corpus 8,819 test-s; depending on Std.Kernel costs ≈1.18 s per corpus case. |
| bsum (690 lines) | cold 10.17 s, unchanged 0.85 s, private edit 3.78 s, public dependency change 9.72 s |
| 50k generated program | cold 56.2 s, unchanged 1.46 s, private edit **67.4 s**, 47 GB allocated, 21% of wall in GC pauses |
| Std.Kernel private edit, then bsum | 9.94 s (no early cutoff: a cold build) |

The 50k edit is 2.0× slower than on 5 October, but even then it ran at 1,500
lines per second. Returning to that baseline is not the goal. The targets in §3
are what the architecture in §4 makes possible.

## 2. Where the time goes (measured shares)

**Compile work.** Contract inference 24.7% (of which a confirmation pass with
unchanged inputs 6.2% and a re-derivation of the scheduler's own results 6.2%);
reclaim insertion 12.1% (quadratic walks); `resolveInterfaceCalls` run twice
18.9%; SemanticGeneric reachable materialization 10.5%; two value walks
repeated in all five verifications ≈15%; defer expansion 4.6%. Borrow solving
charges ≈0%.

**Suite.** Per corpus case, Std.Kernel preparation ≈48% of corpus test-seconds
(grant graph parse, Std re-parse, target overlay, catalogs, declarations,
binding against Std, Kernel instantiation) and compile+emit+link+run of the case
≈36%. One pathological test (`[x; 4096]` arrays: 57 s inside LLVM, emitted twice
for inspection) stalls every native test twice through the process-wide LLVM
gate (925 test-s). Toolchain hashing ≤10%. `validate` rebuilds after the
documented `build -Full`.

**bsum edit (3.78 s).** Process start, load, authority and hashing ≈0.76 s; JIT
on the critical path 0.5–0.75 s (spread over spans; 5,344 methods despite R2R);
dependency re-admission 0.21 s; import preparation 0.88 s (target overlay
verifying every Std capsule); root bind+HIR 0.49 s; MIR 0.94 s; LLVM 0.51 s;
link 0.21 s.

**50k edit (67 s).** MIR phases 37 s and contract inference ≈8 s (the five
verifications, reclaim/defer walks, inference re-runs); LLVM 12 s in one serial
whole-root module; bind 4.6 s; GC pauses 14 s from 47 GB of allocation; borrow
reuse never hits at two phases. Pathological: one function of 1,000 statements
crashes the compiler (non-tail recursion over statement sequences).

## 3. Targets

Targets are physical CLI wall clock on the recorded machine (median of five
interleaved rounds, §6), except where "host" names the retained compile host.

| Scenario | Baseline | Sprint gates (sprint number) | End state (confidence) |
| --- | ---: | --- | ---: |
| bsum unchanged (no-op) | 0.85 s | ≤0.75 s CLI (1); ≤0.60 s CLI, ≤60 ms host (2); ≤30 ms host (5) | **≤30 ms host** (high) |
| bsum private edit | 3.78 s | ≤3.4 s (1); ≤2.9 s CLI, ≤1.3 s host (2); ≤0.8 s host (3); ≤0.5 s host (4); ≤0.3 s host (5) | **≤0.3 s host** (medium) |
| bsum first build with prepared Std | 10.17 s (Std from source) | ≤2.9 s CLI, ≤1.3 s host (2) | **≤1.0 s host** (medium) |
| Std.Kernel private edit → bsum | 9.94 s | ≤4.0 s CLI, ≤3.0 s host (2) | **≤1.5 s host** (medium) |
| 50k private edit | 67.4 s | ≤55 s (1); ≤45 s host (2); ≤25 s host (3); ≤4 s host (4); ≤1 s host (5) | **≤1 s host** (medium-low) |
| 50k cold (Std prepared) | 56.2 s | — (1–4); ≤8 s (5) | **≤8 s; aspiration 5 s** (medium-low) |
| S3 end to end | 31.5 min | ≤27 min (1); ≤22 min (2); ≤19 min (3); ≤16 min (5) | **≤16 min** (medium) |
| mirWork, current metric | 9,655,514 | ≤7.6M (1); ≤5.5M (3) | **≤5.5M** (medium-high) |
| managed allocation, 50k edit | 47 GB | ≤20 GB (3) | **≤10 GB** (medium) |

This table owns the gates; each sprint spec's Acceptance repeats them and must
match. Expected values, as opposed to gates, are in each sprint spec. Confidence is
"high" where the mechanism is already measured end to end (a no-op through a
warm process), "medium" where each component is measured but the composition is
not, and "medium-low" where the result depends on Sprint 4's replay exactness.

"Sub-millisecond edit to executable" stays out of scope: `lld-link` alone takes
about 70 ms for bsum. Sub-millisecond applies to the host's no-op detection and
single-body diagnostics (COMPILE-SCALE-003).

**Std rewrite headroom.** Under the current metric the gate charges Kernel 30
times and each new Kernel-dependent Std package about 0.54M. After this plan
(≈5.5M) the Std rewrite has room for roughly eight more such packages at today's
Kernel size, or a Kernel about 1.7 times larger. Decision MW1 (§7) offers a
metric that counts compile work once and keeps a meaningful cap; this plan's
gates do not depend on it.

## 4. Target architecture

### 4.1 Four multipliers, applied in order

1. **Do the work once.** No phase re-derives what an earlier phase in the same
   process proved; no process re-verifies an immutable input that an
   authenticated record already admitted; no build rewrites an output whose
   inputs did not change. (Sprints 1–3.)
2. **Make the remaining work cheap.** Dense per-function analysis state, indexed
   lookups, explicit fingerprints, no superlinear walks, allocation tracked per
   source line. (Sprints 1 and 3.)
3. **Make an edit cost its own unit.** The cache unit is the module and the
   compute and dependency-recording unit is the body, keyed by stable content
   identities, so an edit costs its body, its changed-interface fan-out and one
   relink. (Sprint 4.)
4. **Use every core.** Bodies bind in parallel against a frozen declaration
   layer; functions run their MIR phases in parallel by SCC wave; partitions emit
   LLVM in parallel; every merge is deterministic. (Sprint 5.)

Each multiplier multiplies the next. Parallelizing redundant, allocation-bound
work on a commit-limited machine buys little, and incremental reuse is
impossible while identities are dense and allocation-ordered. That is why the
order is fixed.

### 4.2 Layers of the end state

| Layer | Unit and identity | One owner | Reused across |
| --- | --- | --- | --- |
| Process | Compile host per (user, compiler image, environment fingerprint) behind a NativeAOT client; every other entry (CLI fallback, xUnit, `measure`) calls the same driver in process | `Buk.Compiler` driver | requests |
| Workspace | File content hash; manifest | `Buk.Project.Loader` | requests |
| Package | Library product keyed by own inputs and each dependency's **interface vector** (public contract, consumed implementation, companion, tooling and codegen channel hashes) | `LibraryCompilationMemo` + `LibraryArtifactStore` | processes |
| Import environment | Sprint 2: per-bundle verified facts shared in a process; after Sprint 4: a frozen whole-closure environment keyed by ordered admitted bundle identities, cohort, target and compiler identity | `LibraryCompilationMemo` role `import-facts`, later a module beside `SourceFreeCompilation` | compiles in a process (host: across requests) |
| Front end | Module (cache) and body (compute, dependency recording) query families: parse → declaration headers → header-affecting bodies as SCC nodes → frozen declaration layer → bodies against it with an overlay interner | binder (`DeclarationCompletion`, `BodyBinding`) under the query driver | edits |
| MIR | Function with function-local IDs: lowering → contract inference by SCC → **one production verification at the fact-complete phase** → transforms | `MirAdmission` | edits |
| Native | Partition (hash bucket of stable keys: module bodies or template instances); stable package-qualified symbols; one object per partition | `EmissionPlan` (Buk.Codegen) + `LlvmModule` | edits |
| Link | Completed-link receipt keyed by ordered object identities and leased toolchain identities | `NativeBuild` + `LinkPlan` | builds |

### 4.3 Invariants every layer keeps

- **One route.** Host, CLI, test host, serial and parallel builds run the same
  driver functions. A reused product returns exactly what recomputation returns;
  its recorded work replays, so budgets and capacity outcomes are identical.
- **Stable identity across boundaries.** Dense IDs never cross a product
  boundary, never name a symbol and never select a diagnostic. They are assigned
  in the canonical order of stable keys inside one snapshot: bodies commit in
  canonical body order (a pure function of the source, never demand or scheduling
  order), each contributing its ordered first touches of interned keys (ruling R67
  of PERF-IDENTITY-001; a fresh bind that allocates serially from the frontier
  equals that merge).
- **Determinism.** Parallel stages write into slots fixed by stable-key order
  before work starts. Diagnostics merge in canonical source order (decision DS1).
  Output bytes do not depend on job count, cache state or host versus CLI.
- **Work and capacity.** Each parallel task captures its own work; capacity is
  decided at the merge in canonical order, so the first crossing is the same as
  the serial one.
- **Trust boundaries unchanged.** `.bki` import is always verified; admissions are
  shared only within a process (CC1; CC1a is not adopted). Consumer authority,
  grant and target checks run fresh on every request (OC12). Every S3 runs all
  verifiers under Shadow-assert (VC1, CORPUS1).
- **Bounded memory.** Immutable products, per-worker pooled scratch, a host
  memory ceiling with self-restart, one process-wide worker budget shared by
  compile parallelism, LLVM and xUnit.

### 4.4 Why it will not need rewriting

- The query families are demand-driven and re-entrant (QUERY-DRIVER-001's
  design), so Meta's in-binding evaluation, generated declarations and
  staged generics (`compiler/meta-evaluation.md`,
  [meta architecture](meta-architecture-freeze.md)) are new query kinds, not a
  new scheduler. Waves are a scheduling policy over the same graph.
- The body is the compute unit from the start, so an LSP needs per-body products
  (including bodies with errors) that already exist; it adds no second front end.
- Package keys are a vector of channel hashes from day one, so finer channels
  later change values, not the key schema.
- Partition policy is a codegen-identity input, so a later ThinLTO or
  optimization-profile policy is a new value of the same input.
- Generated declarations and closures are named from their origins, never from
  counters or offsets, so Meta output can be cached like source.
- Optimization passes are query kinds (ruling R73 of PERF-IDENTITY-001). The MIR
  phase chain is an ordered set of registered transform queries, each an admitted
  transform with its Paranoid verification hook, so a new pass is one
  registration; dependency recording is generic (stable function key × product
  kind), so a function's product may depend on another function's body or
  optimized MIR (inlining, constant propagation, devirtualization) with cutoff by
  fingerprint; per-body HIR and front-end passes work the same way; work and
  capacity follow the same per-query trace. No new scheduler. Interprocedural
  optimization at MIR level also keeps Sprint 5's LLVM partitions free of the
  cross-partition inlining loss.

### 4.5 What it rules out

- Writing to shared mutable catalogs while binding a body (bodies use an overlay
  interner merged by stable key).
- Dense IDs, counters, first-use order or package-space offsets in symbol names,
  product keys, `.bki` bytes or diagnostic selection.
- A process-wide lock around the backend; a fixed thread pool whose tasks block
  on each other.
- Re-verifying, in production, MIR that the compiler itself produced from an
  admitted body in the same process.
- Reading the environment, current directory, `PATH` or the console in the
  middle of a build: they are request inputs.
- Caches keyed by the object identity of a request-scoped value; caches that
  retain a cancellation or capacity failure.

### 4.6 Hypotheses confirmed or rejected

| Hypothesis | Verdict | Where |
| --- | --- | --- |
| Query and incremental granularity at body level | adopted: module cache unit, body compute unit (Sprint 4) | SK-D |
| Retained host with true no-op | adopted (Sprint 2); same driver; NativeAOT client | R5, SK-C |
| Prepared, cached Std artifacts | adopted: prepared Std plus early cutoff (Sprint 2) | Std edit measurement |
| Verify once in production, paranoid in tests and S3 | adopted **after** the fact producers move to SemanticGeneric (Sprint 3); unsound before (21 programs) | VC1 data |
| Toolchain lease, in-memory objects, single LLVM verify | adopted (Sprint 1); small for users, ≤10% of the suite | R3, SK-B |
| Native partitions and parallel emission | adopted (Sprint 5) on stable symbols (Sprint 4) | R3, SK-D |
| Allocation and data-structure redesign | adopted where measured (Sprints 1, 3) | R7, SK-C |
| Deterministic parallelism | adopted (Sprint 5) | SK-D |
| Remove work rather than cache it | the rule of Sprints 1 and 3 | R1, SK-A |
| Per-test toolchain amortization | revised: toolchain ≤10%; Std preparation is the per-test cost (Sprint 2) | SK-B |
| Removing the LLVM gate speeds the suite | rejected now (13% utilization); replaced by the worker budget in Sprint 5 | probe |
| Turning F# tail calls off | rejected: bsum −6%, 50k +9% | A/B |
| Server GC | adopted for the host (Sprint 2): 50k edit −17%; not for the CLI until measured on small programs | GC study |
| Composite / input-bubble R2R | deferred: ~0.1–0.2 s; the host removes JIT on the edit path | SK-C |

## 5. Definition of done (every sprint)

1. **Entry.** The previous sprint has landed and its gate was measured on the
   landed tree by the protocol in §6. The decisions the sprint names are
   ratified; a sprint never implements an unratified irreversible decision.
2. **Price first.** Every task whose spec says "price" starts with a throwaway
   local experiment (never committed) that measures its ceiling on the physical
   CLI. The task proceeds only if the ceiling clears its stated minimum.
3. **One owner.** One production route per mechanism. Replaced code, its tests,
   counters, configuration and docs are deleted in the same sprint (greenfield).
   New F# files go into the fsproj compile order and
   `status/compiler-architecture.json`; F# standards (headers, FS1182, Fantomas,
   NR1) hold.
4. **Identical outputs** unless a ratified decision row says otherwise: the same
   diagnostics (IDs, positions, order), `.bki` bytes, objects and executables,
   StructuralFingerprint goldens, and byte-identical rebuilds of the compiler
   (HS3). Every sprint adds parity tests for what it touches.
5. **Never weaken a verifier, never raise a budget.** Verification moves only
   under VC1 with paranoid mode still running every verifier in tests and S3.
6. **Tests.** Every changed mechanism gets a failing-before regression or a
   parity test; every new test file gets a `development/test-affinity.json`
   rule.
7. **Evidence.** Final evidence is `test -Affected` or one authorized full
   pre-check, then S3: `grants`, then `validate` (decision HS4), with no
   `DOTNET_PROCESSOR_COUNT` cap, then `land -Rebase`. Strict numeric policy runs
   in every S3. The measurement protocol (§6) runs on the landed tree and its
   numbers go into the sprint report.
8. **Review.** Tier C (MIR, borrow, LLVM, publication gates): three reviewers on
   the sprint's named surfaces, plus the mid-sprint pre-review the spec requires.
9. **Stop.** A task stops at its kill criterion and reports with data; the
   sprint lands its landable milestones (W4) and the rest becomes a follow-up
   spec. Two failed approaches to one invariant stop the task.

## 6. Measurement protocol (re-run after every sprint)

Run on a quiet machine: `pwsh ./tools/buk.ps1 slot` prints `free`, no other
build or suite runs, CPU load under 10%, and at least 16 GB of commit free
(close desktop applications if needed; record free commit before and after).

| Step | Command (from a detached worktree at the landed commit) | Record |
| --- | --- | --- |
| M0 | `git -C F:/Buk worktree add --detach F:/Buk-worktrees/perf-<sprint> <commit>`; `pwsh ./tools/buk.ps1 build`; `pwsh ./tools/buk.ps1 build -UserCompiler` | durations; image path; environment (CPU, RAM, commit, OS, .NET, antivirus, processes) |
| M1 | `pwsh ./tools/buk.ps1 grants`; then three times `pwsh ./tools/buk.ps1 numeric-policy -Strict -Output .buk/perf/np-<n>.json` | mirWork (must be equal in all three), the per-package own/replayed table (Sprint 1 adds it to the report), wall median |
| M2 | `pwsh ./tools/buk.ps1 scale -Workloads bsum,std,scale -Sizes 50000 -Repeat 5 -OrdinaryBuilds -SkipRust -Output .buk/perf/scale-<sprint>` (inside a pwsh session: `& ./tools/buk.ps1 scale -Workloads @('bsum','std','scale') ...`) | medians and ranges per scenario, allocation, peak memory, JIT and GC counters (Sprint 1 adds them to `--report`); from Sprint 2 the rows run the image client `bukc` one-shot (`BUK_HOST=0`), with direct `bukc-host` bsum rows beside them (informative) |
| M3 | From Sprint 2: `pwsh ./tools/buk.ps1 scale -Workloads bsum,std,scale -Sizes 50000 -Repeat 5 -OrdinaryBuilds -SkipRust -ViaHost -Output .buk/perf/scale-<sprint>-host` (no compile host of the image may run before it; the run starts and stops its own) | host medians and ranges per scenario; the discarded warm-up round (`warmupSamples`); per sample the serving host's PID (`hostProcessId`); a sample whose host did no work fails the run |
| M4 | The sprint's S3 TRX: `pwsh ./tools/buk.ps1 trx-summary -Trx <S3 trx> -Output <json>` (added by Sprint 1) | S3 wall, test-seconds, concurrency, tail, corpus class means |
| M5 | Pathology fixtures (Sprint 1 adds them to `scale`): `[x; 4096]` arrays, one function of 8,000 statements | wall; must not regress |

Report every number with its commit, command and raw-data path, as medians with
range over N ≥ 5 (N = 3 for M1 wall, which is deterministic in work). A gate is
met only by the M2/M3/M4 medians, never by a traced or retained-API number.

## 7. Decisions

Decided under the owner's delegation on 9 October 2026 ("I trust you with good
decisions") and recorded in the [decision log](../development/decision-log.md).
The owner may revisit any row before the sprint that implements it.

| ID | Decision | Sprint |
| --- | --- | --- |
| VC1 | Production verifies MIR once, at SemanticGeneric, **only after** Sprint 3 moves the defer, reclaim and await facts there and the Shadow run is empty. The four later verifiers, LLVM per-pass verification and P6 re-derivation run in Paranoid. `.bki` import is always fully verified. Paranoid-only work is charged to `verify-work`, capped at `MaxMirWork` (never uncapped). Multi-error programs may report a different first error once when a fact moves earlier; single-error programs never change. First proposed in COMPILE-SCALE-003; this row supersedes that text and amends WB3. | 3 |
| VC1-R | P6 re-derivation of the scheduler's own contracts runs in Paranoid only. | 3 |
| CORPUS1 | Inner-loop runs use Production. The S3 `tests` step runs every test under **Shadow-assert**: all five verifiers run, the reported outcome is Production's, and any rejection that only a later verifier produces fails the test, so S3 catches a Production-only unsoundness. MIR verifier and hostile tests force Paranoid by trait. | 3 |
| CC1a | **Not adopted now.** Cross-process admission records need a new trust root that would amend OD4, PC1 and PC4; the compile host keeps admissions in memory (CC1 already permits sharing within a process), which removes re-admission from the edit loop. Revisit only if the one-shot path matters after Sprint 2. | — |
| XR1 | After dependency admission and authority brackets run exactly as today, a completed-link receipt lets an unchanged build skip link verification, linking and output rewrites when the existing outputs hash equal to the receipt. No bundle is trusted from the store without admission (OD4 unchanged); only CP1's "fresh link verification and linking follow it" is amended. | 2 |
| ECUT1 | Library and executable compile keys bind the physical content identity of **every admitted image in the transitive closure** plus the authority scopes, instead of dependency input keys (early cutoff). | 2 |
| LK1 | Toolchain identity by lease: hashed once, revalidated before each use by volume serial, file ID, size, last-write and change time (Windows `GetFileInformationByHandleEx`; Linux `fstat` dev/ino/size/mtime/ctime); on Windows a read-share handle is held for the duration of a link and released afterwards (no indefinite pins); any difference rehashes. | 1 |
| MW1 | **Keep today's metric** (no budget change). Sprint 1 adds per-package own/replayed work and the distinct total to the report so the Std rewrite can budget Kernel growth; a metric change is a separate future decision. | 1 |
| HS4 | S3 order: `grants`, then `validate` (which performs the full locked rebuild). | 1 |
| RA1 | A repeat initializer whose flattened element count exceeds 64 lowers to memory: a constant item becomes a private constant global plus `memcpy`; equal bytes become `memset`; anything else a counted store loop. A repeat with no storage destination first gets a fresh entry-block slot. Object bytes change only for such programs. | 1 |
| ID1 | Closure and defer names derive from the enclosing declaration's stable key and a body-relative ordinal. | 4 |
| DS1 | Diagnostic selection is canonical: first failing function by (file path, start offset, stable key); within an analysis by an explicit comparator; instantiation-limit sites (SEM080, SEM385) by canonical request order. Some multi-error programs change their first error once. | 4 |
| FP1 | StructuralFingerprint goldens of sealed MIR phases are re-captured once in each of Sprints 3 and 4, with a diff showing only the decided change. | 3, 4 |
| CS-NATIVE2 | Private symbols from full SHA-256 stable keys; literals and duplicable helpers content-named with the profile and codegen identity in the name and `comdat exactmatch`; partitions are hash buckets (§10.6); same-policy byte parity replaces historical parity for this change. Extends CS-NATIVE1. | 4, 5 |
| HOST1 | `bukc build` uses a per-user compile host by default (named pipe, current user only, keyed by the compiler image's content identity, idle exit 10 min, memory ceiling with self-restart, same store; `cache clean` drops its memory); `BUK_HOST=0` disables it; tests use the in-process route. | 2 |
| SGC1 | The host runs server GC (the client sets `DOTNET_gcServer=1` when it starts the host). Amended in Sprint 2 (ruling R47, priced under T2.8's adoption rule): the client's one effective environment carries `DOTNET_gcServer=1` unless the user set it, so its one-shot child runs server GC too; `bukc-host`'s runtimeconfig stays workstation. **Re-check 2026-10-10 (interleaved quiet A/B, PERF-VERIFY-001 R19):** direct bsum `unchanged` +8.1% under server GC (cold −5.4%, private edit −6.1%, public-dependent −7.7%; peaks ≤ 1.34×), so by the adoption rule the one-shot part reverted in PERF-VERIFY-001 T3.16(b): the client starts the host with `DOTNET_gcServer=1` and leaves the one-shot child and the forwarded request environment as the user's. | 2, 3 |

The owner's question on **Opus versus Astra ordering** is resolved by this plan:
process-level reuse first (Sprint 2), verify-once after its facts move (Sprint 3),
body-level incrementality on stable identities (Sprint 4), parallelism last.

## 8. Risk register

| # | Risk | Likelihood / impact | Mitigation |
| --- | --- | --- | --- |
| K1 | A verification move accepts an unsound program | medium / critical | VC1 gates on an empty Shadow run over corpus, matrix and hostile tests; every S3 runs Shadow-assert, which fails on any later-only rejection; adversarial pre-review in Sprint 3 |
| K2 | Caching or parallelism changes output bytes or diagnostics | medium / high | fresh = incremental = serial = parallel parity tests per sprint; DS1/ID1/CS-NATIVE2 rows for the intended one-time changes; StructuralFingerprint goldens |
| K3 | Work accounting or capacity outcomes diverge between serial, parallel, host and CLI | medium / high | per-task work capture, merge-time capacity in canonical order; capacity cases run in parallel tests |
| K4 | Commit pressure on the S3 machine (7.9 GB free observed) crashes test hosts | high / high | record free commit in M0; one process-wide worker budget; host memory ceiling; recommend the owner enlarge the page file (a system setting this plan does not change) |
| K5 | Std rewrite erodes mirWork headroom | high / high | Sprint 1 adds per-package own/replayed work to the report; MW1; the Std rewrite plan gets a mirWork gate |
| K6 | Hidden dense-ID leaks surface late | medium / medium | Sprint 4 starts with the leak audit (closure names, private symbols, error selection, relation error sort, MemberDemand, parse keys) |
| K7 | A literal implementer guesses at an under-specified step | medium / medium | every task has WHERE/WHAT/INVARIANTS/KILL; a cold-read review of every sprint spec before it starts |
| K8 | Tier C review load per sprint | high / medium | milestones with landable boundaries; early pre-review after M1 of each sprint |
| K9 | Linux regresses (Linux linker discovery spawns `which clang`; LK1 must lease it) | medium / medium | `linux-test` lane on every sprint that touches `LinkPlan`, `CompilationHost` or the backend |
| K10 | FactProducerGate size ceilings block refactors | medium / low | new logic in small top-level helpers; the allowlist ratchet updated in the same change |
| K11 | Host security or staleness | low / high | per-user pipe, image-bound, fresh authority per request, no timestamp trust except LK1's held-handle revalidation |
| K12 | Machine noise (Bitdefender, desktop load) distorts gates | high / medium | §6 quiet-machine rules, interleaved rounds, N ≥ 5, ranges reported |

## 9. Verification log

How the plan's claims were checked. Researchers R1–R7 mapped one subsystem each,
statically. Sceptics A–D re-examined the claims against code and raw data. The
coordinator ran every measurement. An adversarial correctness review and a
cold-read implementer review then examined the sprint specs. The per-claim
ledger is in the [assessment](assessments/compiler-performance-baseline-2026-10-09.md#7-claim-ledger).

| Claim (source) | Verdict | Plan consequence |
| --- | --- | --- |
| VC1 as of 5 October (Opus plan) | refuted (21 later-phase-only rejections measured) | VC1 restated; fact producers first (Sprint 3) |
| FB4 binder lever is the next big mirWork lever | revised: 1–3% | a small Sprint 1 task with a `.bki` kill criterion |
| Kernel dominates mirWork | confirmed, 84.4% (30 charges) | Sprint 1 targets Kernel's pipeline; MW1 |
| Reuse of `resolveInterfaceCalls` selections | refuted as exact | priced, proof-gated task in Sprint 1 |
| Emission gate throttles the suite | revised | gate replaced only by the Sprint 5 worker budget |
| 4096 BackendTests causes both S3 stalls | confirmed (one row, emitted twice) | RA1 + single inspection emission (Sprint 1) |
| Half of corpus cost is toolchain | refuted at this baseline | Std preparation per process is the suite lever (Sprint 2) |
| `validate` rebuilds twice | confirmed | HS4 |
| JIT 0.9 s per process | revised: 0.5–0.75 s on the edit path | the host removes it (Sprint 2) |
| Dynamic methods from fingerprint/JSON reflection | refuted: 612 of 910 are tail-call stubs | tail calls off measured and rejected |
| Tail calls off speeds the compiler | refuted (50k +9%) | not adopted |
| GC pauses are a policy problem | revised: allocation volume | allocation gates (Sprint 3); server GC in host (Sprint 2) |
| Two-pass parallel front end with frozen headers | refuted as stated; restated | Sprint 4 query families with SCC nodes and overlay interners |
| Early cutoff exists for private Std edits | refuted (Kernel private edit = cold build) | interface-vector keys (Sprint 2) |
| Cold-read implementer review of the five specs | 68 guess points, 10 dangerous | resolved in §10 |
| Adversarial correctness review of the five specs | blocked: 6 blocking, 18 should-fix | blocking items resolved in §7 (ECUT1, CC1a deferred, Shadow-assert, capped `verify-work`) and §10 (per-bundle sharing only, cross-body fact inventory) |
| Partitioned parallel emission removes the edit's LLVM cost (Sprint 5, T5.4/T5.5) | confirmed at GT5: host 50k edit `llvm-emit` 9.31 → 0.83 s; one partition of 128 re-emitted | done; cold LLVM 5.13 s at jobs 8 still misses ≤ 2 s (LLVM-F5) |
| Parallel bind/MIR/emission reach the 50k targets on 8 cores (Sprint 5) | revised at GT5: CLI 50k cold 37.60 s at jobs 1 → 23.55 s at jobs 16 (37% parallel share), jobs 8 ≈ jobs 16; the retained host edit gains nothing (10.22 → 10.66 s) | remaining serial/whole-program front end and MIR carried to PERF-MIR-COLD-001, PERF-HIR-BODY-001, PERF-FINE-READS-001 and siblings |
| Sprint 5 gate (GT5, [record](assessments/perf-parallel-001/gate.md)) | measured on code candidate `62af509a0`, N=5: mirWork 5,344,379 exact; host 50k edit 10.66 s (≤ 1 s), host bsum edit 0.494 s (≤ 0.3 s), host bsum unchanged 177.7 ms (≤ 30 ms, regressed), CLI 50k cold 23.55 s (≤ 8 s), S3 23.98 min (≤ 16), heap +27.1% (≤ 5%) | end-state targets not reached; misses carried under §5.9 to the follow-up slices; no target raised |

## 10. Implementation rulings (binding; they override spec text)

The reviews behind these rulings are in the local raw-data directory
(`F:/Buk/.buk/analysis/compiler-performance-2026-10-09/reviews/`). Every row is a
decision for the implementer; nothing here is left to guess.

### 10.1 Process (all sprints)

- **Gate timing.** Measure the sprint gate (§6 M1–M4) on the frozen candidate in a
  detached worktree before `land`; re-run M1–M2 after `land -Rebase` only if the
  rebase changed a non-docs path.
- **Task deltas.** A task's mirWork or time delta is measured at its parent commit
  and at the task commit; percentages are of the baseline (9,655,514 and the
  assessment's medians). Task-level corpus claims use
  `pwsh ./tools/buk.ps1 test -Filter "Category=Corpus"` once at the parent and once
  at the task commit on a quiet machine; S3 wall is a sprint gate only.
- **Parity goldens.** Before/after parity tests compare against goldens captured
  at the parent commit and committed as `tests/fixtures/perf-parity/<task>.json`
  (`{ case: sha256 }` of fingerprint, `.bki` or object bytes), re-captured only
  under a decided change (FP1, RA1, ID1, DS1, CS-NATIVE2).
- **New test files** carry `Slice` and `Category` traits and a
  `development/test-affinity.json` rule in the same commit (pattern
  `^tests/Buk\.Tests/<File>\.fs$`, filters naming its Slice). Test types are those
  of the [async sprint plan](async-sprint-plan.md#4-test-taxonomy).
- **Landable milestones.** A sprint is one slice. If W4 trips, completed
  milestones land under the sprint's ID and the remainder becomes a follow-up spec
  `<ID>-002`.
- **Capacity near limits.** Removing work can change MIR061/BND001 outcomes only
  for programs near a limit; tests that pin exact work counts are updated with the
  measured new counts; no corpus case may change outcome (KILL otherwise).
- **Final evidence** for tasks touching `src/Buk.Base/` or `src/Buk.SourceSyntax/`
  (fullSuite in test-affinity) is one coordinator-authorized full pre-check.
- **Pre-review** in Sprint 1 is after M2 (the header's "after M1" is superseded).

### 10.2 Sprint 1 (PERF-REDUNDANT-001)

- **T1.1.** Weave's public edit appends `PerfPublicProbe` like bsum; only Rift keeps
  a rename. Add `std` and `pathology` to both `Workloads` ValidateSets
  (`tools/buk.ps1` ~48, `tools/compile-scale.ps1` ~32); port the PRJ032 regrant loop
  of the raw-data `scripts/std-edit.ps1`. Report fields are absolute process values
  `jitCompiledMethods`, `jitMilliseconds`, `gcGen0Collections`, `gcGen1Collections`,
  `gcGen2Collections`, `gcPauseMilliseconds` in the record at `ServiceModel.fs`
  ~142, schema `buk.measure.v2`, emitted by both producers (`NativeBuild.fs` ~624,
  `SemanticOperations.fs` ~1062). Kernel per (package, target) row: own 271,672,
  charges 15. Own/replayed separation: the memo's capture is tagged with
  (package, target) and replay re-enters that tag; if that cannot be exact, KILL
  applies. The TRX tools become `tools/perf/trx-summary.ps1` behind
  `pwsh ./tools/buk.ps1 trx-summary -Trx <path> -Output <json>` (fields
  `wallSeconds`, `testSeconds`, `concurrencyPerMinute`,
  `classes[{name,count,seconds}]`, `corpusByMode`).
- **T1.2.** Both `summary-application-*` counters may fall; update
  `SummaryProductionTests.fs` ~747.
- **T1.3.** The fused walk is one `MirFacts` traversal (owner
  `MirFacts.closureCaptureParameters`, ~2243) that returns the capture map and
  calls a per-node callback; `MirVerification` passes the MIR015 check as the
  callback; `MirBorrow` (~614) and `MirSummaryScheduler` (~132) pass a no-op. Test:
  capture-map equality and MIR015 order parity.
- **T1.4.** Charge one unit per value node visited while building a read set (once
  per node) plus one per block visit in the fixpoint. `expandDefers` is priced
  separately (its cost is the cleanup-stack worklist ~2857, not liveness) and
  changed only if a redundancy is shown. Tests: new `PrimitiveParityTests.fs`
  (Slice=mir) plus `MirVerifierTests`, `BorrowRelationTests`, `MirBorrowTests`.
- **T1.5.** `materializeFunctionsWithWork` has four callers (`MirVerification`
  ~231, `MirTransforms` ~976, `MirAdmission` ~500 with its pair at ~490,
  `MirMaterialization` ~3649); add `precomputed: (types * applications * context) option`;
  the first three pass their own result, the last passes `None`.
- **T1.6.** Pricing passes only if, on 100% of the corpus (local run), the second
  run's extra outputs are a subset of the residual selections; the committed test
  pins 50 cases and asserts the residual-only pass equals the second full run.
- **T1.7.** Also delete `MemberBinding.interfaceImplementationRequests`. The
  governing decision is the existing GC1 (decision-log line ~715).
- **T1.8.** The rejecting operators are `MirViewFromRaw`, `MirMutViewFromRaw`,
  `MirSpanFromRaw`, `MirMutableSpanFromRaw` (Provenance rejects only MIR083 and
  charges no work). **Part (f) is dropped**: Sprint 3 deletes those certificates.
- **T1.10.** Split: (a) the `HirOwnershipVerification` crash and the binder's
  statement superlinearity; (c) any other phase the pathology workload shows
  superlinear, after pricing. Growth exponent = least-squares slope of
  log(exclusive span ms) over log(statement count) at 1k/2k/4k/8k. (b) follows RA1.
- **T1.11(c).** Add `Inspect: bool` to the build options of `Service.build` and
  `NativeBuild`; when set, the one emission captures both texts; the lazies become
  `Result<string,_> option`; migrate every reader (tests, `bukc emit`, `measure`).
- **T1.12.** `which clang` lives in `CompilationHost.discoverLinker` (~152-162).
  Native inputs and payloads are in scope. Reuse the private `FileIdentity`
  (`CompilationHost.fs` ~179). Linux discovery is memoized per `PATH` value; the
  held-handle test runs on Windows only.
- **T1.13.** For copies: equal length and SHA-256(source) = SHA-256(destination),
  then skip.
- **T1.14(b).** Add `bukc build --explain-borrow <file>` writing exactly the
  `explain borrow` text; the matrix engine and `BorrowMatrixToolTests` use it.
- **T1.15.** LRU of 64 entries keyed by manifest hash plus ordered (relative path,
  content hash) of sources; the corpus build relies on a cache hit rather than
  receiving the grant's snapshot.

### 10.3 Sprint 2 (PERF-PRODUCTS-001)

- **T2.1 is narrowed (adversarial A2).** Share only per-bundle,
  consumer-independent facts: decoded target sections, ABI type keys (computed
  once), the async ABI set, capsule verification outcomes (already shared). Keep
  per-root catalog, declaration and wire preparation in today's allocation order
  (dense IDs feed `buk_fn_{FunctionId}` symbols and the `Relations` error sort).
  The whole-closure shared environment waits for Sprint 4's stable identities.
  Memo role `import-facts` in `LibraryCompilationMemo.shared`, keyed by
  `ProjectionBundle.admissionIdentity` and `CompilerBuildIdentity`. Acceptance:
  full byte parity of corpus, Std and dogfood outputs; corpus test-seconds fall
  ≥800.
- **T2.2 is the lazy projection signer** (CC1a is not adopted, §7); store hits are still resealed and admitted as today.
- **T2.3 (ECUT1, adversarial A1).** Keys bind every admitted image in the transitive
  closure by physical content identity plus authority scopes. Tests: a transitive
  capsule edit, a transitive grant-scope change, and one offset-shifting private
  edit (until ID1 lands, closure keys carry package offsets, so it is expected to
  miss; report it).
- **T2.4.** `scale` gains a `prepared` scenario: publish Std into the run's private
  store, then time the first bsum build.
- **T2.5 (XR1).** Dependency admission and authority brackets run before the
  receipt check, exactly as today; the executable key is computed from the admitted
  images. Tests: a revoked grant makes an unchanged build fail; a substituted
  dependency bundle in the store changes the key and is never served the old
  executable.
- **T2.6.** Median publish at 10,000 entries ≤1.2× the median at 100 entries
  (20 runs).
- **T2.7 is split.** (a) `BuildRequest`: the client's entire environment snapshot,
  argv, cwd and stdio are request inputs; compiler code reads the environment only
  through the request; child processes (linker, clang, bindgen) receive exactly
  that environment. (b) Host: pipe `buk-<user SID>-<first 16 hex of SHA-256 of the
  image's ready-to-run.json>`; IL development builds use the host only with
  `BUK_HOST=1`. (c) Client: NativeAOT `bukc.exe`; the compiler executable becomes
  `bukc-host.exe`; update every reference (search proof in the PR). Protocol:
  length-prefixed UTF-8 JSON request `{argv, cwd, env}`, then frames
  `{stream: "stdout"|"stderr", data}`, then `{exit}`; stdin is not forwarded.
  (d) Harness: `scale -ViaHost` (`-Host` is a PowerShell automatic variable).
- **T2.8.** The client starts the host with `DOTNET_gcServer=1`; runtimeconfig
  stays workstation. Priced under the adoption rule (ruling R47, decision SGC1): the
  client's one effective environment (its own plus `DOTNET_gcServer=1` unless the
  user set it) serves the host start, the request `env` and the one-shot child.

### 10.4 Sprint 3 (PERF-VERIFY-001)

- **T3.1.** The harness sets `BUK_VERIFY=shadow` and `BUK_VERIFY_SHADOW_DIR`; each
  process appends JSONL `{case, phase, rule, id, file, offset}`;
  `test -VerifyShadow <out>` merges and sorts. The 21 baseline cases (all `.buk`):
  `fail/memory-safety/{await-call-result-loan-write, await-result-loan-write-later-statement, await-result-loan-write-next-statement, g10-rr11b-scratch-list-retained-outer, g10-scratch-helper-owner-escape-store, g10b-add-outer-loop, g10b-box-in-box-outer, g10b-helper-wrap-store-outer, g10b-ownedarray-set-outer, g10b-smalllist-add-outer, split-source-defer-read}`;
  `fail/borrow-fix-defer-alias/defer-alias-{early-return-holder-write, holder-read-while-pending, loop-body-holder-write, nested-scope-holder-write, read-after-holder-write, write-after-holder-write}`;
  `fail/borrow-fix-g10b2b/g10b2b-param-allocator-store-change-param`;
  `fail/borrow-fix-g1c2/runtime-spawn-direct-change-parent-write`;
  `fail/borrow-precision/scratch-exit-panicking-store`;
  `fail/borrow-aliases/write-before-pending-defer`.
- **T3.2 (adversarial B2).** The SemanticGeneric solver models a planned defer
  execution as a **call of the deferred thunk at the exit edge with the thunk's
  contract** (the call form Primitive MIR has after expansion), not as raw place
  accesses. Insertion point: the exit-edge access events of `BorrowAccesses`.
  Shape: `MirDeferPlan = Map<(BlockId * successor), DeferExecution list>` with
  `DeferExecution = { Thunk; Captures; Order }`.
  **Amended (PERF-VERIFY-001 rulings R29, R32, R39):** the principle stands
  (Primitive's call form with the action's contract, never raw place accesses; one
  producer, consumed by `expandDefers`), the representation changed: `MirDeferPlan`
  plans every registered cleanup action (thunk, static, intrinsic, callable) at its
  real SemanticGeneric sites (`RunAt idx` for `MirRunCleanups`, `Unwind` for
  `MirFail`/`MirPanic` terminators), and the solve sees each planned execution, and
  each planned reclaim (T3.3), at its own synthetic flow point
  (`MirFacts.withPlannedPoints`: one point per planned instruction, in Primitive's
  order before its site or on its edge, mapped to its site for diagnostics), added
  once in `MirBorrow.deriveBoundaryLoans` and only for bodies before Primitive.
  Appending the executions to the roots of the site's point (the first approach)
  rejected accepted programs and was abandoned (R39).
- **T3.3.** A planned reclaim is a kill/write access event of the reclaimed
  storage at its program point in `BorrowAccesses`; `MirReclaimPlan` is, per
  block, a list of (instruction index, local).
- **T3.4.** New `MirFunction.AwaitPlan` set at lowering; `Frame.AwaitPoints` is
  deleted; `MirAwait` carries the awaited call's result relation.
  **Amended (rulings R20, R28, R52, R53):** `MirAwait` stores no relation: the
  SemanticGeneric solver analyses the await-stripped body (`MirAsync.awaitStripped`,
  the one strip Primitive uses), so an await's loans are the awaited call's, read
  from the callee contract by the one shared classification (R20, R28). Production
  keeps the Instantiated verifier, narrowed to the functions whose instantiated form
  or verification facts differ from their SemanticGeneric form (every materialized
  application and every function the instantiation rewrote), a set instantiation
  reports (R52, R53). The owner ratified APPFACTS1 and CONFREF1 (ruling R61) and both
  join this sprint; after they merge, the integration shadow-runs an empty
  Instantiated scope: if nothing differs, Production verifies once at SemanticGeneric
  and the narrowed scope is deleted, otherwise it keeps exactly the remaining
  rewrite classes, each named (outcome recorded in the sprint report).
- **KILL for T3.2–T3.4.** A single-error fail-corpus case whose ID or position
  changes stops the task; multi-error first-error changes are allowed under VC1
  and listed in the report.
- **T3.5.** Paranoid bypasses MIR reuse facts and certificates only; library
  products compiled under Paranoid are memoized under Paranoid-keyed entries and
  shared within the process. `TestHelpers` defaults to Production; a
  `Verify=Paranoid` trait forces Paranoid; `validate` sets `BUK_VERIFY=shadow-assert`
  for the whole tests step (CORPUS1). The policy reaches `Buk.Mir` as a parameter
  of the `MirAdmission` entry points, passed by `CompilationDriver`. Migrate the
  `BUK_LLVM_VERIFY_EACH` readers in `ImportAdmissionTests.fs` ~612,
  `LibraryArtifactCacheTests.fs` ~452 and `tools/compile-scale.ps1` ~1051. **Keep
  the Primitive rejection relocation** (Paranoid and Shadow render with it).
  `verify-work` is capped at `MaxMirWork` (bounded forged-input test).
  `VerifiedCodegenReady` documents that in Production it means "produced by
  admitted transforms from a verified SemanticGeneric body".
- **T3.8.** Memo keyed by (point, value, target, pass number), cleared at each pass
  start; a result is stored only if no read in its subtree hit the cycle guard.
  **Amended (rulings R27 Q3, R34):** the key's pass number became a generation
  counter bumped on every write to the inference fact tables plus a reader tag
  (finer than per-pass clearing, so at least as exact). The memo was priced at
  under 0.2% of wall and not committed (R34); the remaining charge volume is carried
  to PERF-IDENTITY-001 T4.11(a).

### 10.5 Sprint 4 (PERF-IDENTITY-001)

- **T4.2.** `TextRange` keeps no file: parse products are cached file-relative and
  rebased into package space on retrieval, by one function next to the `Syntax.fs`
  rebase; nothing downstream changes. Parse key = (relative path, content hash,
  parser identity).
- **T4.3.** Grammar (ruling R55 of PERF-IDENTITY-001; `::closure.<n>` is not a
  valid `StableKey`): nested steps `<declaration stable key>/closure/<n>` and
  `/defer/<n>`; `n` counts from 0 per kind in depth-first source order within the
  innermost enclosing declaration; a nested closure is
  `<enclosing closure key>/closure/<m>`. Display names are `closure_<n>` and
  `defer_<n>` (ruling R58).
- **T4.4.** A block's source position is its first instruction's range, else the
  function's start.
- **T4.6.** Package key = first 8 hex of SHA-256(package StableKey); function key =
  full SHA-256 of (stable key + instance argument keys).
- **T4.7 is split (adversarial A6).** (a) Inventory every function fact inferred
  from one body and read by another (execution in `ExecutionBinding`, panic exits,
  effects, failure sets, bare-`fails` inference, constant values) and make each an
  explicit query node with its own cutoff; (b) the overlay interner; (c) dependency
  recording; (d) replay and parity. Each fact gets a comparator edit script (for
  example, private `f` gains an `await`: `g()` must get its diagnostic or async
  lowering). One counter: `bodies-bound`. "Persisted" means host memory in this
  sprint. Parity is checked incremental-versus-clean and before/after the sprint.
- **T4.9.** Plateau = managed heap after a forced compacting gen-2 GC at each cycle
  end, ≤5% growth after cycle 10; test in new `HostTests.fs` (Slice=driver).

### 10.6 Sprint 5 (PERF-PARALLEL-001)

- **T5.1.** Knob `BUK_JOBS` and `bukc build --jobs`; default = logical CPUs in the
  host and CLI, **1 in the test host** (xUnit already runs 12 threads); parity tests
  set jobs explicitly; borrow-matrix worker processes are out of scope.
- **T5.2/T5.3.** "8 cores" means jobs = 8 with no affinity mask. Cycles among
  demanded queries are detected and reported as today; diagnostics after the
  capacity crossing are dropped exactly as the serial route drops them.
- **T5.4.** Buckets = smallest power of two ≥ ceil(functions / 64), clamped to
  [1, 256]; a function's bucket = first 8 bytes of its key hash modulo the bucket
  count. Crossing a power-of-two threshold re-partitions everything (a full
  re-emit, by design); the "at most two partitions" test stays below a threshold.
- **T5.5.** Store role `partition`; key fields in order: partition codegen identity
  (concrete MIR hash of its functions, layouts, ABI, target, profile), toolchain
  lease identities, plan policy version.
- **T5.6.** Acceptance: docs updated, `truth` passes, final numbers recorded in §9.
