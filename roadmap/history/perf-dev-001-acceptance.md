# PERF-DEV-001 compiler throughput acceptance

PERF-DEV-001 measures the real native/package compiler path, repairs category
coverage completeness, and removes two families of repeated work on existing
owners. Base `6b728365364cd905e4fbf42101a56d560eec10ae`. Review remains
`deferred-combined`: this attestation is not independent review clearance. No
merged-tree S3 existed for `6b72836`; this candidate's `stdlib-core` receipt is
the qualification gate.

## Measurement

Opt-in `QueryExecutor` nested spans and `bukc measure native|session` write
`buk.measure.v1` JSON. Ordinary `bukc build` keeps measurement off. Isolated
compiler latency is `compiler.wallMilliseconds` on a quiet host, three serial
fresh processes, median compared. Host wrapping and F# rebuild are separate.
Managed GC bytes exclude LLVM/linker native memory.

Session mode is the retained CompilerSession path and is valid for the tiny
control; Kernel consumers require native package compilation.

Corpus recipe: [perf-dev-001-corpus.json](perf-dev-001-corpus.json). Oracles:
tiny 42, iterator Collect 6, generic echo 42, residual normal `42/BACFED`,
failure `42/HG`, panic `101/HG`.

The planning 20% target was replaced **before optimization** from the measured
cost mix. Rift/Weave spend most of 10–12 s in real compile/LLVM work; the
allowed within-build reuse cannot take 20% of those walls. Frozen gates are in
`.buk/product-workers/PERF-DEV-001/decision.md`.

## Interventions

1. Bounded MSVC `VC/Tools/MSVC/*/lib/x64/libcmt.lib` discovery replaces a
   Visual Studio `AllDirectories` walk. On this host both probes select
   `...\14.43.34808\lib\x64\libcmt.lib`. Link hash/verify of those bytes is
   unchanged.
2. Leaf package emission reuses already admitted HIR. Public
   `Service.projectPackageInterface` / `emitPackageInterface` still lower and
   verify raw bound input. Dependent libraries reuse the source-free
   `CodegenUnit` instead of planning ABI twice on the same MIR.

No persistent cache, daemon, parallel binding, extra assembly, or S12 syntax.

## Before/after median compiler wall (ms)

| Workload | Before | After | Saved | Percent | Frozen gate |
| --- | ---: | ---: | ---: | ---: | --- |
| tiny native | 1825 | 1282 | 543 | 29.8% | ≥25% |
| tiny session | 1171 | 1176 | −5 | −0.5% | no >5% regression |
| iterator-collect native | 4062 | 3594 | 468 | 11.5% | ≥12% and ≥300 ms |
| residual-normal native | 4362 | 3683 | 679 | 15.6% | ≥12% and ≥300 ms |
| residual-failure native | 4481 | 3657 | 824 | 18.4% | (oracle sibling) |
| residual-panic native | 4381 | 3664 | 716 | 16.4% | (oracle sibling) |
| generic-echo native | 2780 | 2238 | 542 | 19.5% | ≥15% |
| rift native | 12360 | 11381 | 979 | 7.9% | ≥500 ms, no >5% increase |
| weave native | 10394 | 9397 | 997 | 9.6% | ≥500 ms, no >5% increase |

`link-system-discover` median fell from 542–668 ms to ~9–54 ms. Dependent ABI
reuse is ~0.01 ms versus ~140 ms on Rift/Weave. Package-interface emission
dropped modestly. GC medians fell 2–9%. Iterator Collect is 11.5% (468 ms): it
beats the 300 ms and 267 ms-spread floors and is 0.5 pp under the 12% line,
inside the 6.6% before spread. Residual-normal is the second Std-heavy hit at
15.6%. No gain is claimed from xUnit scheduling, warmer caches, or weaker
validation.

## Correctness

Focused: QueryTests 30/30, IteratorTests 18/18, S04 default substitution, S04
source-deleted generic prefix, harness-self-test including completeness
negatives. Public raw-input projection tests remain the admission gate.
Category coverage now requires current discovery plus matching
build/toolchain identity; a passing TRX subset is not enough. Inventory
ratchet hashes LF-normalized UTF-8 so Windows autocrlf copies match the
committed blob.

## Author standards and ergonomics

Tracked edits are F# compiler/harness/docs. No production Buk/Std/dogfood
source changed. Public package-interface APIs still admit raw bound modules.
Author acknowledgements use the live hashes of
`development/buk-code-standards.md`, `development/buk-stdlib-code-standards.md`
and `development/fsharp-code-standards.md`.

## Remaining limitations

Fresh-process Windows CRT discovery is now bounded; Linux link discovery was
not the measured hotspot. Persistent product caching, a compiler daemon,
parallel binding, and generated-code SIMD/LTO/PGO remain out of scope.
Session measure does not compile package dependencies. Combined independent
review is still deferred. S12 is the next feature slice.
