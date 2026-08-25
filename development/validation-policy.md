# Validation Policy

This document owns validation stages, conditional lanes, receipts, reuse, and
stopping.

Use cheap checks while editing, one root profile on settled tracked input, and
never rerun unchanged evidence for confidence.

S0 edit loop: formatter, affected project build, focused tests/fixture.
Dotnet format is the planned F# baseline.

The format lane includes an `.fs` input/output fixture. A pinned F# formatter is
admitted only if that fixture proves the baseline tool insufficient.

S1 checkpoint: affected Release projects, relevant tests, focused architecture/
dependency checks, and git diff --check.

S2 conditional: only triggered truth/docs, borrow soundness, projection/import/
API diff, ABI/native, LLVM, benchmark, async/runtime, unsafe/FFI, package graph,
query invalidation, fuzz/adversarial, and platform lanes.

Meta/derive changes trigger evaluator equivalence, stage stability, authority,
dynamic invalidation, hygiene, expansion cycles, cross-package executables,
artifact conflicts, generated-source maps, and derive-imitability evidence.

S3 terminal: exactly one selected root profile after adversarial review, root
fixes, targeted rereview, and truth reconciliation have settled the tracked
identity. The receipt follows that run; then the writer commits and publishes
by pushing `origin/main`. Bootstrap uses no PR, merge queue, or CI gate. Later CI
must consume these same profiles and receipts rather than becoming another
truth system.

The ignored JSON receipt binds the settled tracked-content digest, base commit,
SDK/toolchain, profile, commands, platform, conditional evidence, timestamps,
and results. Foundation truth settles before S3 and is checked unchanged after;
only ignored receipt bytes are currently outside the digest. A future profile
may permit an exact truth-output set only after declaring and implementing that
digest rule; it may not broadly exclude compiler/test inputs.

A green receipt is reusable only while tracked content, toolchain, platform
requirements, profile definition, and relevant external inputs are unchanged.
Docs-only edits do not invalidate unrelated native evidence unless they change
executable inputs or validation policy.

After two similar failures, stop repetition, classify the stage, trace
producer/consumer typed facts, change hypothesis or invoke bounded read-only
recovery, then run only the smallest invalidated check.

Reviewers inspect independently and do not run broad cold towers. The writer
fixes confirmed findings with focused checks, then runs S3 once.

Handoff reports profile, commands/results, receipt identity, triggered lanes,
reused evidence, blockers/nonclaims, and diff-check status.

Unsafe/FFI changes trigger reason/trust, treaty/bindgen/meta, resource/borrow,
callback/completion, projection/header, target C-ABI, bidirectional Clang-oracle,
LLVM/native-library, and one-backend lanes as applicable. A call convention or
target is supported only with matching classifier and cross-language evidence.

SIMD/text changes trigger scalar-equivalence, SIMD memory safety, target/ISA,
UTF-8, Unicode iterator/data, builder ownership/backing, native path/C-string,
ordinal/ASCII/Unicode comparison, formatting direct-sink, explicit
globalization/ambient-state, query cutoff, MIR/proof/LLVM, and fresh-reader
lanes. Performance claims additionally require hardware-exercised benchmarks.

Temporal/concurrency changes additionally trigger TMV concept/DST/TZDB/clock/
Period lanes; crossing, Mutex, async synchronization, lock-order, atomic,
native-thread, Polonius, data-race, parallelism, and fresh-reader lanes. Target
atomics/native threading require platform execution. Timeout/cancellation tests
use fake monotonic time. Public contract changes verify `.bki`, API diff,
incremental cutoff, HIR/MIR/CodegenReady, LLVM order, and explain parity.
