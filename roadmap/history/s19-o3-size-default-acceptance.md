# S19 O3, size and default qualification

This is the bounded S19 acceptance and measurement record for OPT-GEN-001.
It extends the existing baseline/O2 route with ordinary LLVM O3 and size
pipeline candidates, then makes an explicit default decision from frozen
Windows x64 evidence. It does not create a benchmark framework or qualify
stronger ISA targets, LTO/PGO, Linux, fresh-process source-deleted behavior,
or OPT-GEN-002.

## Profile and binding authority

The single production owner remains `Buk.Codegen.Abi` and the existing opaque
`CodegenPolicy` admission. `Buk.Backend.Llvm.LlvmModule` creates the admitted
target machine, verifies raw LLVM, runs the admitted textual new-pass-manager
pipeline with `LLVM.RunPasses`, verifies again, and emits through the existing
object/link/package path.

| Public profile | Codegen profile | Pass pipeline | Target/codegen policy |
| --- | --- | --- | --- |
| `baseline` | `Baseline` | none | generic CPU, empty features, default codegen/relocation/section/code model |
| `o2` | `O2` | `default<O2>` | unchanged portable policy |
| `o3` | `O3` | `default<O3>` | unchanged portable policy |
| `size` | `Size` | `default<Os>` | unchanged portable policy |
| `size-aggressive` | `SizeAggressive` | `default<Oz>` | unchanged portable policy |

LLVMSharp and LLVM are pinned to 20.1.2. The interop binding already exposes
the textual `LLVM.RunPasses` entry point and verify-each pass-builder option;
the pinned LLVM parser accepts `default<O2>`, `default<O3>`, `default<Os>` and
`default<Oz>`. `Os` and `Oz` are distinct opt-in candidates, not aliases.
Baseline remains the omitted-profile/default route.

## Frozen corpus and independent oracles

The S18 corpus is retained without expansion:

| Consumer | Independent expected behavior |
| --- | --- |
| `span-sum` | rotating `B`, `u`, `k` windows sum to 290 and return 42 |
| `iterator-filter-map-fold` | filter/map/fold sum is 12 and returns 42 |
| `typed-failure-cleanup` | typed failure recovers, cleanup mutation is observed, and returns 42 |
| `package-consumer` | dependency export adds 20 and 22 and returns 42 |
| `file-read` | opens `records.txt`, reads exact `Buk` bytes/count, finalizes with `use`, and returns 42 |

Mutable AddInto aliasing remains the canonical SEM079 prerequisite, while
Arena allocate/reset and Unicode scan remain open design/ledger cells. They
are not substituted with scalar or Scratch evidence.

## Frozen measurement procedure

- Base candidate: `50833921982414390a3ffada00c5bb2a960a9b00`; measurements are
  recaptured after the S18 lock-byte owner repair and never silently replace
  the S18 historical files.
- Target: `x86_64-pc-windows-msvc`; Windows 10.0.26200.0; x64; .NET SDK
  `10.0.303`; LLVMSharp/LLVM `20.1.2`; current `lld-link.exe` SHA256
  `89c1209acd8d69b83d7c1a95173c59f036890de4cce713b508270ec4ac71c795`;
  generic CPU and empty feature string.
- Each row uses one fresh `tools/buk.ps1 measure` host/compiler process and
  one fresh generated native child. Five serial repetitions, zero warmups,
  fixed consumer/profile order, and the existing measurement command are
  used for all 25 profile/consumer rows. Every sample is retained, including
  failures and losses.
- Required outputs per sample are the independent exit/error/cleanup result,
  codegen identity, raw and optimized LLVM hashes, object/executable hashes,
  `llvm-objdump` disassembly hash/size, compiler wall/CPU/managed allocation/
  peak working set, linker/build phases, and separate startup-plus-execution
  native wall/CPU time. LLVM/linker/native-child memory remains unavailable
  and is reported as such.
- Compiler aggregate cost, host rebuild cost, and generated-child startup plus
  execution are separate metrics. Five cold startup-dominated samples do not
  establish a steady-state kernel claim.

## Frozen qualification and default criteria

Every applicable row must retain the expected independent result and exact
profile/toolchain/target identity. Any profile with a correctness, cleanup,
identity, verifier, or stale-reuse failure is not qualified. Unknown,
malformed, forged, mismatched and stale profile/target/toolchain facts must
remain rejected at their existing owners.

The current default may change only if one candidate satisfies all of these
predeclared rules against baseline:

1. no applicable row fails; native runtime median improves by at least 5% on
   at least three of five consumers;
2. no consumer's runtime p95 regresses by more than 10%;
3. executable size does not regress by more than 5% on any consumer; and
4. compiler wall and CPU medians do not regress by more than 15%.

A size candidate may instead qualify on the size objective when executable
size is at least 10% smaller on at least three consumers, runtime median does
not regress by more than 5% on any consumer, runtime p95 does not regress by
more than 10%, and compiler wall/CPU medians do not regress by more than 15%.
Ties, losses, failures and uncertainty remain in the report. If no candidate
meets a complete rule, baseline stays the explicit default and all other
profiles remain supported opt-in choices. Claims are limited to this corpus,
host, target, toolchain and cold-process method.

## Executed result and disposition

The retained capture completed 25 rows and 125 samples: every row has five
repetitions, exit 42, `ok` outcome and one exact profile/target/toolchain
identity. The aggregate report is
`.buk/product-workers/S19-O3-SIZE-DEFAULT/measurement-report.json`; its exact
SHA256 is retained in the review attestation and handoff.

O3 improves runtime median by at least 5% on none of five consumers, so it does
not satisfy the default rule. `size` and `size-aggressive` each reduce
executable size by at least 10% on four consumers; `size` exceeds the runtime
median and p95 bounds, while `size-aggressive` exceeds those bounds on the
fresh `span-sum` observations. Neither candidate
satisfies its complete rule.
Baseline therefore remains the explicit default. O2, O3, `size` and
`size-aggressive` are supported opt-in profiles, with no broader performance
claim.

## Evidence and nonclaims

S19 raw samples, retained artifacts, aggregate report, review reports,
attestation and handoff live under
`.buk/product-workers/S19-O3-SIZE-DEFAULT/`. S18 evidence remains historical
and comparable only for its original baseline/O2 capture. S19 does not claim
universal speedup, a steady-state kernel win, Linux or fresh-process
source-deleted distribution, stronger ISA, fast math, LTO/PGO, ABI redesign,
OPT-GEN-002 metadata/alias proofs, AddInto, Arena or Unicode support.
