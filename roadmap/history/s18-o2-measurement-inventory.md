# S18 baseline/O2 measurement inventory

This is the bounded S18 reference and evidence record for OPT-GEN-001. It is a
reference document for the frozen Windows x64 experiment, not a new benchmark
framework or a default-selection decision.

## Frozen procedure

- Base before S18 edits: `44413ab3d2feb5bf98ef54d1c46b08a33568f114`.
- Target: `x86_64-pc-windows-msvc`; OS: Windows 10.0.26200.0; architecture:
  x64; .NET SDK `10.0.303`; LLVM `20.1.2`; linker identity:
  `89c1209acd8d69b83d7c1a95173c59f036890de4cce713b508270ec4ac71c795`.
- Baseline is the preserved default (`PassPipeline = none`); O2 is opt-in
  `default<O2>`. Both retain generic CPU, empty features, default codegen,
  existing safety rules, allocator routing, ABI and linker path.
- Each sample is one fresh `tools/buk.ps1 measure` host and `bukc measure native`
  compiler process followed by one fresh native child process. The compiler
  sample retains aggregate compiler wall/CPU cost, while separate runtime
  fields start immediately before the compiler launches the generated child
  and stop after it exits. The runner independently times the retained
  executable from process start through exit as a cross-check. There are zero
  warmups and five serial repetitions per case/profile. The report retains
  every raw sample and gives median and p95; no speedup threshold was tuned
  from these results.
- Every applicable sample must exit `42` and report `ok`. Raw/optimized LLVM,
  object, executable and `llvm-objdump` disassembly are retained with SHA256.
  Managed GC allocation and process peak working set are recorded for the
  compiler; LLVM/linker and generated-child native allocation are excluded
  explicitly. Hardware identity is retained with each compiler sample.

Raw evidence:

- [measurement-report.json](../../.buk/product-workers/S18-O2-MEASUREMENT/measurement-report.json) and
  [measurement-raw-index.json](../../.buk/product-workers/S18-O2-MEASUREMENT/measurement-raw-index.json)
  are ignored retained evidence; their final SHA256 values are recorded in the
  S18 handoff after publication.

## Frozen corpus and outputs

Input SHA256 values are retained in every report row. The source-level oracle
is independent of the optimizer: the package consumer adds 20 and 22 to
return 42; the span consumer sums rotating `B`, `u`, `k` windows to 290 and
returns 42; the iterator
consumer checks its filter/map/fold sum is 12 and returns 42; the typed-failure
consumer checks both failure recovery and cleanup mutation before returning 42;
the file consumer opens `records.txt`, reads `Buk`, and returns 42 only after
checking the byte count and contents while `use` finalizes the file.

| Consumer | Baseline median/p95 ms | O2 median/p95 ms | Baseline object/exe/asm bytes | O2 object/exe/asm bytes |
| --- | ---: | ---: | ---: | ---: |
| span-sum | retained report row | retained report row | retained report row | retained report row |
| iterator-filter-map-fold | retained report row | retained report row | retained report row | retained report row |
| typed-failure-cleanup | retained report row | retained report row | retained report row | retained report row |
| package-consumer | retained report row | retained report row | retained report row | retained report row |
| file-read | retained report row | retained report row | retained report row | retained report row |

The report contains the frozen candidate identity, exact manifest/source/lock hashes, codegen identities,
sample exits, phase timings, allocation/peak fields and artifact hashes for
all ten summary rows and 50 raw samples (five consumers × two profiles × five
repetitions).

## Semantic and negative evidence

The inherited S17 P2 repair is closed at the test owner before this corpus:
`R2-supplement.md` SHA256 `43c158ded0559c99ed763ff94f8b446690bfb02e86f6a8c3f2837ea48a8ee3c7`
identified weak `Assert.Contains` checks in
`CheckedArithmeticSemanticTests.fs`; the repaired cases now assert exact
count, ID, stage, message and source witness. The focused semantic run passed
291/291. The R1 supplement remains clear (SHA256
`d05ad633656a1db149fde1308510e02fd26f999695b98a53d158b5bf2bfb64f4`).

Unchanged semantic/native oracles reused by this slice include:

- byte-span empty/short/out-of-bounds and UTF-8 behavior in
  `NativeCollectionTests.fs:423-472`;
- iterator Map, Filter, empty Collect, Map→Filter→Collect and explicit-loop
  equivalence in `IteratorTests.fs:48-70,352-406`;
- typed-failure cleanup, multiple-owner source order, LIFO cleanup,
  controlled Panic/Trap and source-free package consumption in
  `OptimizationTests.fs:188-237,321`;
- Scratch capacity/reset and one-over-capacity Panic boundaries in
  `ScratchStorageTests.fs:31-82`.

Focused checks passed: OptimizationTests 12/12; iterator Collect subset 6/6;
StringView subset 1/1; checked byte-span subset 6/6; Scratch subset 11/11.
The broader combined filter was stopped after it produced no progress; it is
not reported as a pass or failure.

## Initial six-kernel applicability

| Kernel class | S18 state | Canonical reason or evidence |
| --- | --- | --- |
| Span sum | measured | The admitted `span-sum` fixture uses the existing live byte-span pointer contract and an independent sum oracle. |
| Mutable add-into aliasing | open prerequisite | `optimization/simd.md:30-58`; the canonical `output[0] = 1` scalar `MutableSpan` witness in `tests/fixtures/native-spine/s18-o2/add-into-alias/src/main.buk` reaches the existing Binding index admission and is rejected with `SEM079` (`bracket suffix is neither a generic application nor an index`). |
| Iterator filter/map/fold | measured | The admitted Std.Kernel iterator consumer has five cold repetitions per profile and exact sum/exit oracle. |
| Typed-failure cold path | measured | The fixture exercises a real typed failure and cleanup mutation; existing Panic/Trap and source-order/LIFO checks are retained separately. |
| File read/finalization | measured | The admitted `Std.Platform.File.OpenRead` consumer reads meaningful fixture content through a mutable byte span and uses `use` finalization; wrong content, count or file failure returns the non-oracle result. |
| Arena allocate/reset | open prerequisite | `std/foundation-api.md:75-82` is design-only; Scratch evidence is not Arena evidence. |
| Unicode scan | open prerequisite | `std/text-unicode.md:1-20` and the language capability ledger do not admit a Rune/Grapheme production surface; UTF-8 byte scans are not substituted. |

The corpus includes a dependency library/application consumer with a
parameterized package `Add` export. It does not claim source-deleted or fresh-process
qualification for these measurements; the source-free parity checks cited
above remain same-process evidence.

## Disposition and nonclaims

S18 closes the frozen, applicable baseline/O2 measurement qualification with
observed Windows x64 distributions and binary/IR/assembly cost evidence. It
does not select a default, claim universal speedup, or qualify Linux, O3,
size, ISA features, LTO, PGO, OPT-GEN-002, a new ABI, or the three open
kernel prerequisites. O3/size/default qualification remains the next focused
optimization task.
