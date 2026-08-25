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
Measured SIMD/text candidates include ByteSpan equality/search/copy/fill,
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

Profilers, traces, flame graphs, remarks, and disassembly are used only for a
named question. Claims are limited to measured workload, environment,
configuration, and uncertainty.

Parallel evidence records explicit executor/capacity, partition and reduction
mode, worker storage/allocation contention, cancellation/drain, deterministic
equivalence where promised, and ambient-worker rejection. Lock/contention and
timeout measurements use monotonic clocks; wall clock and sleeps are not
correctness evidence.
