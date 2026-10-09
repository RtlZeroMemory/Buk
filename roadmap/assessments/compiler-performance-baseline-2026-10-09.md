# Compiler performance baseline and attribution (2026-10-09)

This assessment is the measured starting point of the
[compiler performance plan](../compiler-performance-plan.md). It records what the
compiler costs at the ERA1 landing, where the cost goes, and which claims the
plan's sceptic reviews confirmed, revised or refuted. Every number names its
command and raw-data location. Raw data is local and ignored, under
`F:/Buk/.buk/analysis/compiler-performance-2026-10-09/` (written `<raw>` below).

## 1. Identity, machine and method

- **Baseline.** Commit `8c1767cbc999af2cc026414b4685b34bec4d91f5`, tree
  `270a74d695ea0645dd6767f046f3f0c9fe04b550`: the ERA1 integration candidate,
  landed on origin/main as the identical commit. Its S3 receipt
  (`stdlib-core`, passed, 14:19:51Z–14:51:24Z) is copied to `<raw>/s3-receipt-era1.json`.
- **Machine.** AMD Ryzen 7 9800X3D (8 cores, 16 logical), 61.7 GB RAM, Windows 11
  Pro 26200, .NET SDK 10.0.303, NVMe disks. Windows Defender off; Bitdefender
  active. Commit limit 71.3 GB with a fixed 8.2 GB page file: with ordinary
  desktop applications open only about 7.9 GB of commit was free, and one
  12-way corpus run crashed its test host ("Failed to create RW mapping for RX
  memory"). The corpus probes therefore ran in two halves of eight shards
  (`<raw>/environment.md`).
- **Worktrees.** Measurements ran in a detached worktree at the baseline
  (`perf-baseline`). Instrumentation and experiments ran in separate detached
  worktrees (`perf-instr`, `perf-exp`) whose changes were never committed. No
  measurement ran while the S3 slot was held.
- **Compiler image.** The R2R user compiler from `pwsh ./tools/buk.ps1 build -UserCompiler`
  (full Release build 75 s; R2R publication of 11 assemblies 5.8 s).
- **Medians.** User-path numbers are medians of five interleaved rounds from
  `pwsh ./tools/buk.ps1 scale -Workloads bsum,scale -Sizes 50000 -Repeat 5 -OrdinaryBuilds -SkipRust`
  (`<raw>/scale-baseline/results.json`). At the baseline the tool's bsum edit
  recipes and the generator were stale (§6.1); the measurement used local fixes:
  bsum private edit `const BytesHeading: StringView = "bytes"` → `"octet"`; the
  public dependency change appends `export func PerfPublicProbe(): i32` to
  `lib/Std.Kernel/src/format.buk`; the generator marks failing calls with `try`.
- **Traces.** `dotnet-trace` (sampled thread time, GC and JIT events), analysed
  with a TraceEvent-based tool (`<raw>/tools/traceanalyze`). EventPipe samples
  managed code; time in LLVM and in the JIT is under-sampled, so wall time per
  phase comes from the compiler's own measurement spans (`--report`) and the
  trace is used for managed attribution, JIT and GC.

## 2. Budget 1: compile work (strict numeric policy)

`pwsh ./tools/buk.ps1 numeric-policy -Strict`, three runs: mirWork
**9,655,514** in every run (96.6% of `MaxMirWork` = 10,000,000), importedBytes
14,090,827, wall 25.9 / 26.1 / 27.4 s (`<raw>/numeric-policy/`).

A passive probe (local build, never committed) tagged every `mir-work` charge
with its qualification, package, replay status, phase and step. Its total
equals the report exactly (`<raw>/mirwork/probe3-8c1767cb.csv`).

**By package.** The report is one aggregate request over 20 packages × 2
targets = 40 qualifications. Each qualification charges its whole dependency
closure; a cached library replays its recorded charges, so a package is charged
once per qualification that contains it.

| Package | Own work (both targets) | Replayed | Charged | Share |
| --- | ---: | ---: | ---: | ---: |
| Std.Kernel | 543,344 | 7,606,816 | 8,150,160 | **84.4%** (charged 30 times) |
| Std.Runtime | 336,156 | 0 | 336,156 | 3.5% |
| Std.Platform | 285,155 | 0 | 285,155 | 3.0% |
| Std.Memory | 65,646 | 131,292 | 196,938 | 2.0% |
| 16 others | 351,775 | 335,330 | 687,105 | 7.1% |
| **Total** | **1,582,076** | 8,073,438 | 9,655,514 | 100% |

Consequences:
- one unit of work removed from Kernel's own pipeline removes 15 units from the
  gate (30 charges over 2 targets);
- every new Std package that depends on Kernel adds about two Kernel pipelines
  (~0.54M) to the gate even if it compiles nothing heavy itself;
- caching never lowers the number; only removing work does, or a change of what
  the gate counts (decision MW1 in the plan).

**By phase and step (share of the gate).**

| Owner | Step | Share | Notes |
| --- | --- | ---: | --- |
| `MirSummaryScheduler` contract inference | fixpoint passes | 12.3% | |
| | confirmation pass | 6.2% | re-infers with unchanged inputs; exactly removable (sceptic A) |
| | SemanticGeneric re-derivation (P6) | 6.2% | internal check of the scheduler's own output |
| `MirTransforms.addReclaims` (Primitive) | | 12.1% | re-walks values per liveness round; quadratic scope-end folds |
| `MirTransforms.resolveInterfaceCalls` | in instantiate | 9.6% | |
| | in specialize | 9.3% | phase-dependent second run; not exactly reusable (sceptic A) |
| SemanticGeneric verification | root targets + reachable materialization | 10.5% | repeats `materializeApplications` |
| | two value walks (pending, closure captures) | 4.2% | |
| Four post-SemanticGeneric verifications | mostly the same two value walks | 11.5% | the walks are fusible (−5%, exact) |
| `MirTransforms.expandDefers` (Primitive) | | 4.6% | same shape as addReclaims |
| Instantiate, other | interning, retained conformances | 4.9% | |
| Instantiate | materialize functions / types | 2.4% | |
| Codegen-ready transform | | 1.5% | |
| Lowering | | 0.1% | |

The borrow solver charges almost nothing to this counter (it uses private
counters), so verification changes save time far more than mirWork.

## 3. Budget 2: test suite and S3

**S3 of the landing.** 31.5 min end to end. The `tests` step ran 9,130 tests in
29.3 min, 19,125 test-seconds (TRX
`era1-integration-001/.buk/test-results/1fdd3184e1934d15910b4feb4740994b`,
`<raw>/trx/s3-1fdd3184.json`). Pre-checks on the same sources: `15c3d42c`
27.5 min / 18,940 test-s; `49a3e951` 30.6 min / 20,123 test-s. `numeric-policy`
(~26 s) and the other static steps run concurrently with the tests.

**Throughput-bound.** xUnit concurrency is a flat 12.0 for 23 of the 29 minutes
in S3 (25 of 27.5 in the pre-checks); the machine is CPU-saturated (sceptic B:
≈13.7 runnable threads on 16 logical CPUs once the borrow-matrix workers join).
Wall time therefore falls only when per-test CPU falls. The four borrow-matrix
sample shards (700–842 s each, sharing 8 workers) and two corpus shards form a
6-minute tail of lower xUnit concurrency in S3, but the matrix workers keep the
CPUs busy; only about 50 s at the end is truly under-filled.

**Composition.**

| Class | Tests | Test-seconds |
| --- | ---: | ---: |
| Corpus (16 shards) | 4,707 | 8,819 |
| Borrow-matrix sample (4 shards; plus ≈8,200 hidden worker-seconds) | 4 | 3,139 |
| Native/residual/runtime classes | ~1,500 | ~4,000 |
| Everything else | ~2,900 | ~3,200 |

Corpus per-case cost under load (S3; sceptic B's class model):

| Case class | Count | Mean (s) |
| --- | ---: | ---: |
| fail, no dependencies | 694 | 0.12 |
| fail, Std.Kernel only | 1,404 | 1.30 |
| run, no dependencies | 464 | 1.74 |
| run, Std.Kernel only | 1,149 | 3.13 |

Depending on Std.Kernel adds about 1.18 s per case (≈48% of corpus
test-seconds); compiling, emitting, linking and running adds about 1.46 s per
run case (≈36%). Capsule verification is already shared across cases (its memo
is keyed by the admitted bundle, which the process admission cache shares); what
scales with Std per case is the grant's full graph parse, the snapshot's Std
re-parse, the target overlay and ABI-key computation, type catalog and
declaration preparation, binding against the Std surface, and Kernel
instantiation in run mode. Between HARNESS-S3-SPEED-001's S3 (base `1a694005`)
and ERA1, the median corpus case went from 0.88 s to 1.73 s (×1.63 on 3,677
matched cases) while Std.Kernel grew from 1,830 to 3,038 lines.

**The two stalls.** At S3 minutes 10.0–10.8 and 10.8–11.4, about ten native
tests started within 50 ms of each other and ended together after 47 s and
37 s (925 test-seconds; the same pair appears in `49a3e951`). Cause (sceptic B,
confirmed by code and by measurement): `BackendTests` "constant fixed-array
repeats retain exact payloads and empty shape" row (4096, 42) holds the
process-wide `nativeEmissionGate` (`LlvmModule.fs:29-30`, lock at :238) twice:
once for the build and once more because reading `RawLlvmText` re-emits the
whole module for inspection. Compiling that one-line program alone takes 57.6 s,
56.7 s of it inside LLVM with 285 KB of managed allocation.

**The emission gate in steady state.** Instrumented corpus halves (8 shards
each): 1,116 and 1,108 gate acquisitions; total wait 7.2 s and 7.8 s; total hold
35.3 s and 36.2 s over ~265 s (≈13% utilization); maximum hold 0.70 s and 0.76 s
(`<raw>/probes/corpus-*-gate.tsv`). The gate is not a steady-state bottleneck.

**Harness.** `validate` performs its own full rebuild
(`tools/buk.ps1:1699` → `Invoke-FullReleaseBuild`), so the documented
"`build -Full`, then `grants`, then `validate`" order rebuilds twice (~1.5 min).

## 4. Budget 3: user build latency

`scale`, five rounds, R2R compiler, private caches, runtime oracles outside the
timer:

| Program | Cold | Unchanged | Private edit | Public dependency change |
| --- | ---: | ---: | ---: | ---: |
| bsum (690 lines + 9 Std packages) | 10.17 s (8.59–10.70) | 0.85 s (0.82–0.89) | 3.78 s (3.50–3.92) | 9.72 s (8.38–10.24) |
| 50k generated (49,641 lines, 201 modules) | 56.2 s (54.7–73.9) | 1.46 s (1.44–1.49) | 67.4 s (60.8–70.7) | — |

Against 5 October (R2R, three-sample medians: bsum 5.56 / 0.73 / 2.51 / 5.46 s;
50k 36.0 / 1.22 / 33.0 s) ERA1 made the 50k edit 2.0× slower and the bsum edit
1.5× slower. Even the 5 October numbers were 1,500 lines/s for a 50k edit; the
plan's targets are set by the architecture, not by that baseline.

**Std itself.** A private body edit in `Std.Kernel` (`PlanPadding`, unchanged
public contract) rebuilds bsum in 9.68–9.97 s (median 9.94 s, five rounds) plus
0.95 s of re-granting: the same as a cold build. Dependents are keyed by their
dependencies' input identities, not their produced interfaces, so nothing cuts
off (`<raw>/std-edit/`).

**bsum private edit, spans (3.78 s wall).**

| Span | ms |
| --- | ---: |
| outside spans: process start, workspace load, authority, hashing, RSA key | ~760 |
| dependency re-admission (9 bundles) | 211 |
| import preparation (target overlay 752) | 882 |
| bind / HIR verify / HIR lower | 262 / 183 / 45 |
| MIR lowering + contract inference | 135 |
| MIR phases (instantiate 574 exclusive) | 801 |
| LLVM emission | 512 |
| link plan / verify / execute | 18 / 109 / 84 |

Trace: 5,344 methods JIT-compiled despite R2R. 612 of the 910 dynamic methods
are F# tail-call helper stubs (crossgen2 cannot precompile methods that need
them), 78 are `StructuralFingerprint` readers; the rest are FSharp.Core and
BCL generic instantiations outside the R2R version bubble. Sceptic C puts JIT on
the critical path at 0.5–0.75 s of the edit (the traced 921 ms includes
background tier-1 work and tracing overhead). `RuntimeHelpers.DispatchTailCalls`
appears on 41% of sampled stacks. GC: 38 collections, 210 ms of pauses. The
target overlay verifies every generic capsule of every dependency, reached or
not, to compute the async ABI set (`SourceFreeCompilation.fs:81-108`).

**50k private edit, spans (67 s).** MIR phase chain 37.2 s (instantiate
21.0 exclusive, specialize 7.3, primitive 6.1, codegen-ready 2.8); MIR lowering
with contract inference 9.6 s (relation inference outweighs lowering); LLVM
emission 12.1 s for one whole-root module; bind 4.6 s; HIR 1.7 s; import
preparation 0.9 s; link 0.2 s. Allocation 47 GB; 969 GCs (554 gen0, 374 gen1,
41 gen2) with **14.0 s of pause** (21% of the traced wall); peak heap 1.27 GB.
Borrow-check reuse never hits at Instantiated and Specialized, so
`deriveBoundaryLoans` runs twice in full. GC policy matters but is secondary:
server GC took the edit from 61.7–68.9 s to 54.5 s (two runs each, +570 MB peak,
~10% more CPU); a larger gen0 budget did not help.

**Pathological inputs found while measuring.**
- `[42; 4096]` arrays: 57.6 s to compile, all inside LLVM (repeat initializers
  lowered so that LLVM's instruction selection explodes).
- One straight-line function of 1,000 `let` statements crashes the compiler
  with a stack overflow in `HirOwnershipVerification.ownershipExpressionWithFacts`;
  2,000/4,000/8,000 statements die with access violations after 3.4/13.1/43 s.
  `CheckedArithmeticSemanticTests` binding a 4,096-statement body takes 18–40 s.
  Statement sequences are processed by non-tail recursion with per-scope
  persistent-collection copies: superlinear and stack-bound.

## 5. Verification policy data (VC1)

The instrumented build logged every MIR rejection with the phase that produced
it, over the whole corpus (4,707 cases, `<raw>/probes/corpus-{a,b}-phase.tsv`):
1,494 rejections at SemanticGeneric, 20 at Primitive, 1 at Instantiated and 6
specialization-transform conflicts. **21 fail-corpus programs are rejected only
by a verifier after SemanticGeneric**: 3 await-result loan writes, 9 defer
cases (the defer-alias family, `write-before-pending-defer`,
`split-source-defer-read`), 8 storage-reclaim and scratch cases (g10, g10b,
g10b2b, `scratch-exit-panicking-store`) at Primitive, and
`runtime-spawn-direct-change-parent-write` at Instantiated. Defer expansion,
reclaim insertion and await lowering happen in the Primitive transform, so the
borrow facts of those programs exist only from Primitive on. "Verify once at
SemanticGeneric" as proposed on 5 October would accept them: it is unsound at
this baseline. The log records only the first rejecting phase; whether Primitive
would also reject the Instantiated-only case is not established.

## 6. Harness and tooling defects found

1. `tools/compile-scale.ps1` bsum private and public edit recipes and
   `tools/generate-scale.ps1` (missing `try` markers, SEM416) are stale: the
   `scale` command fails at the baseline.
2. `validate` rebuilds after the documented `build -Full` (§3).
3. The decision log uses the ID CP1 twice (capsule private dispatch, line ~293;
   executable reuse, line ~825); this assessment writes CP1 for the latter.
4. `MaxMirWork`'s comment in `src/Buk.Base/Primitives.fs` still says 2.8M.

## 7. Claim ledger

Researchers R1–R7 mapped each subsystem statically; sceptics A–D re-examined the
claims against code and the raw data. Outcomes the plan relies on:

| Claim | Outcome |
| --- | --- |
| Kernel dominates the gate (R1: 75–85%) | confirmed: 84.4%, charged 30 times |
| FB4's eager per-implementation requests are the next big lever | revised: 1–3% |
| Borrow solving is a large mirWork share | refuted: ≈0% (private counters) |
| infer-confirm can use the last pass's result | confirmed exact (−6.24%) |
| infer-rederive can move to paranoid | revised: internal-only, removes the only production detector of scheduler-order bugs; owner decision |
| Specialization can reuse instantiation's `resolveInterfaceCalls` | refuted as exact reuse; a residual-only pass needs an idempotence proof |
| add-reclaims cost is redundancy | confirmed; exact fix (cached read sets, backward liveness) |
| Verify once at SemanticGeneric is sound (VC1 as of 5 October) | refuted: 21 later-phase-only rejections |
| The emission gate throttles the suite | revised: 13% utilization; one pathological row causes both stalls |
| Half of corpus cost is toolchain work | refuted at this baseline: ≤10%; Std.Kernel preparation ≈48%, emit/link/run ≈36% |
| Per-case import overlay costs the CLI's 750 ms | refuted: capsule verification is shared in-process; other Std-scaled steps remain |
| `validate` rebuilds twice | confirmed |
| JIT residue ≈0.9 s per process | revised: 0.5–0.75 s on the edit path, 0.15–0.25 s on a no-op |
| The 910 dynamic methods come from fingerprint/JSON reflection | refuted: 612 are F# tail-call helper stubs |
| A shared R2R version bubble removes the generic JIT | revised: ~0.1–0.2 s; CoreLib generics stay outside |
| GC pauses are a policy problem | revised: allocation volume is the cause (47 GB); server GC −17% |
| RSA-2048 key generation runs eagerly in every process | confirmed (~0.1–0.2 s); needed by every cache hit's reseal |
| The two-pass parallel front end with frozen headers is feasible as stated | refuted as stated; restated in the plan (§4) |
