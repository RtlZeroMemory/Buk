# Benchmarking

This document owns runtime/compiler benchmark method, baselines, comparison,
profiling, and performance claims.

Benchmarks are explicit evidence, not ordinary correctness gates. Regular
validation contains deterministic smoke checks, never fragile wall-clock
thresholds.

Each run records source/content identity, target/profile, SDK/LLVM/linker,
OS/architecture/hardware, workload/input, warmup/iteration/process policy,
elapsed distribution, allocation, correctness identity, required IR/report/
assembly, optional-tool skips, interpretation, and nonclaims.

Initial runtime kernels cover span sum, mutable add-into aliasing, iterator
filter/map/fold, typed-failure cold path, arena allocate/reset, and Unicode
scan. Each has a simple reference and edge cases.
Measured SIMD/text candidates include byte-span (`Span[u8]`) equality/search/copy/fill,
UTF-8 validation, ordinal text, ASCII classification, newline/lexer/JSON scans,
hashing, and control bytes. Evidence includes scalar equivalence, zero/short/
tail cases, IR/assembly, allocation/size, portable fallback, and actually
executed target hardware; unexercised ISA is not supported evidence.

Compiler cases cover clean, warm no-op, private body, public contract, .bki
fan-out, query cutoff, project load, editor p50/p95, instances/MIR/LLVM size,
codegen hits, peak memory, and retained generations.

Candidate/baseline comparisons bind exact identities and a noise policy. The
first implementation may publish a baseline. A faster median does not excuse
correctness, tail, allocation, size, or high-percentile regressions.

Freeze corpus/hardware/noise and release budgets from a preserved unoptimized
baseline before optimizing or measuring a candidate. Keep negative results.

## Native-tool productivity qualification

Initially use 24 public tasks and at least 12 held-out variants spanning
parsing, native IO, transforms, failure/borrow repair, bounded concurrency and
dependency evolution. Independently author reference behavior and hidden tests.
Pin model/tool versions, task mix and budgets before runs; compare competent
maintained Rust references under equal safety/resource/quality constraints.

For each task freeze a common wall-clock budget B. Success scores time through
independent acceptance, including review/correction. Every failed, abandoned,
disqualified or timed-out trial scores B as a penalty, never completion. Use
equal total weight per task and matched trial counts. Report human and agent
cohorts separately, success fractions, paired task differences, successful times
and uncertainty clustered by task/participant. Never discard failed trials.

The target is at least 20% lower median capped completion score with no lower
success or worse reviewed safety/quality. Uncertain evidence supports no
superiority claim. Begin with a counterbalanced human pilot of at least 12
engineers stratified by experience, and at least three available models with
three independent trials per task/language. Separate first-use and learned-use.
Enlarge studies when uncertainty requires it; pilot size is not a statistical
guarantee. Record repairs, human correction, unnecessary ownership machinery,
unsafe/capability changes and runtime/build regressions. Tokens/cost are
operational data. Repeat after material product changes.

Profilers, traces, flame graphs, remarks, and disassembly are used only for a
named question. Claims are limited to measured workload, environment,
configuration, and uncertainty.

## Generated-program competitive program

The [performance plan](../roadmap/generated-program-performance-plan.md) owns
staged experiments; the [proposal assessment](../roadmap/history/fable-performance-reassessment-2026-09-16.md)
retains all 22 submitted scenarios as a workload backlog. Unsupported language,
Std, target or Runtime cells remain unsupported, not inferred performance.
Initial pipeline evidence uses the available six kernels above and real admitted
file/iterator/collection programs; add the rest with their concrete consumers.

Separate three comparisons: current Buk versus optimized Buk; safety/behavior-
equivalent maintained competitors; and explicitly different-policy alternatives.
Match algorithm/data layout where relevant, input distribution, allocator family,
resource disposal, arithmetic/float law, failure/Panic handling, ISA and observable
output. An arena versus per-node malloc result is a storage-policy comparison;
an Arc versus confined Rc result is an atomicity-policy comparison. Neither alone
establishes superior compiler optimization. Competitor authors may use their
normal expert techniques under the same constraints.

Record per-scenario latency/throughput distributions, tails, allocation and peak
memory, code/data/unwind size, startup and compile/link time. Preserve independent
output/error/cleanup oracles and invalid/boundary inputs. Keep failure-heavy,
short/tail, unseen-target and adversarial cases alongside favorable hot loops.
Use representative hardware actually exercising each ISA, including dispatch
overhead and wider-vector losses; cross-compilation is not native execution.

Freeze weights, applicability, safety configuration, thresholds and noise method
before candidate runs. Retain ties/losses and uncertainty; no universal 'faster
than every language', fixed multi-X expectation, guessed check overhead or
unmeasured personality/code-size percentage enters acceptance. Ratify a useful
performance improvement only with its actual domain and tradeoffs. Equal code
quality at stronger semantics is also a valid result.

Optimization-regression gates use stable structured reports tied to exact
body/target/profile/proofs and distinguish input validation, fast-path guards and
residual checks. They are tooling requirements, not automatically new public
source effects. Losing permanent optimization variants are removed. Compiler
build-cost budgets continue to protect the development throughput already won.

Parallel evidence records explicit executor/capacity, partition and reduction
mode, worker storage/allocation contention, cancellation/drain, deterministic
equivalence where promised, and ambient-worker rejection. Lock/contention and
timeout measurements use monotonic clocks; wall clock and sleeps are not
correctness evidence.
