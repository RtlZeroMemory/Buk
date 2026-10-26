# 12. Performance and build speed

**Decision.** Build speed is designed in through rules that make most work
local, parallel and cacheable. A faster compiler applied to a language that
requires global work would not achieve it. The levers below are ranked by how
much work they remove. The targets are numbers, and every number is checked by
a benchmark suite that exists from the first month.

Status: Zaken proposal. **Nothing here is measured for Zaken.** Measured
numbers belong to Buk or to other languages and are cited. Research basis:
[research/07-ext-modules-build.md](research/07-ext-modules-build.md) §1.3 and §3,
and [research/06-ext-meta-types.md](research/06-ext-meta-types.md) §4.

## 12.1 Where Buk's time went

These measurements are from Buk's Sprint 5 gate (`roadmap/assessments/perf-parallel-001/gate.md`), on a Ryzen 7 9800X3D with 16 threads.

| Scenario | Buk measured | Buk's own target |
| --- | ---: | ---: |
| 50K-line program, cold build | 23.55 s | ≤ 8 s |
| 50K-line program, one private edit, via the compile host | 10.66 s (5.6 s of it in MIR) | ≤ 1 s |
| bsum, no-op build, via the host | 177.7 ms | ≤ 30 ms |
| Allocation for one 50K-line edit | 22.5–25.5 GB | ≤ 10 GB |
| Host heap growth over 50 edits | +27% | ≤ 5% |
| Parallel speedup on the host edit | −4% | — |

The gate's own explanation is that the remaining whole-program MIR and HIR work
is serial or conservative. The perf plan measured where it came from:
- contract inference was 24.7% of compile work;
- one interface pass ran twice, 18.9%;
- repeated value walks, about 15%;
- borrow solving about 0% (research/02 §2).

The cost was the language's inferred facts and the work of re-deriving them.
Solving and code generation were not the problem.

## 12.2 The levers, ranked

| # | Lever | Mechanism in Zaken | Evidence that it works elsewhere |
| --- | --- | --- | --- |
| 1 | **Bodies depend only on signatures** | No boundary inference ([02-philosophy](02-philosophy.md) P3); exported signatures are complete | Rust, Swift and Cyclone check bodies per function. Buk's 5.6 s MIR group on a one-body edit shows the cost when this rule is absent. |
| 2 | **Signature pass, then parallel bodies** | Only signature resolution follows the module graph | Go: no cycles, one export file per import (C++ fanned out about 2000× in 2007, Go about 40×). Carbon is bounded by its transitive API closure. |
| 3 | **Per-item interface hashes with early cutoff** | `.zki` `api` hashes per exported item | rustc red-green; Zig's `decl_val` dependencies (incremental reanalysis in 63 ms after a 14 s cold check of 500K lines) |
| 4 | **Checked generics, deduplicated instances** | Bodies checked once; instances keyed build-wide; thin generic shells | Carbon; Rust's per-crate duplication as the counterexample (matklad: 28,309 monomorphized copies, 533K LLVM IR lines) |
| 5 | **A fast debug backend** | Cranelift first; an owned backend if measured worthwhile | Zig's self-hosted backend is about 5× faster than LLVM at debug. TPDE is 8–24× faster than LLVM -O0. Cranelift gives only 5–12% for rustc, because rustc's front end dominates. |
| 6 | **Hermetic, content-keyed caching of everything** | One cache for check, build, test and the daemon; std precompiled | Go 1.10 content-keyed cache; Bazel requires hermeticity for remote caching |
| 7 | **A native, data-oriented compiler** | Rust, arenas, interning ([11-compiler](11-compiler.md) §11.5) | TypeScript's Go port: 9–13.5× (VS Code, 1.5M lines: 77.8 s → 7.5 s) |
| 8 | **Fast and incremental linking** | mold-class linker for cold builds; in-place patching by the daemon | mold links Chromium debug in 1.65 s against lld's 16.64 s (author's table). Zig rebuilds itself in 228–288 ms with in-place patching. |
| 9 | **Compile-time evaluation cached per key** | Generators run per declaration, never per instance | Roslyn incremental generators; Zig's comptime memoization |
| 10 | **Line tables, not full debug info, by default** | `debug` mode emits line tables; full DWARF or PDB on request | Rust survey: `line-tables-only` saves 2–30% |

## 12.3 Generics in debug builds

Release builds monomorphize every instance, with deduplication across the
whole build. Debug builds may instead share one body between instances of the
same **layout shape**: size, alignment and whether a drop is needed. Shared
bodies pass a small static dictionary for the remaining operations. This is
Go's GC-shape stenciling, applied to layout. It is limited to shapes known at
compile time, never to runtime-sized generics; that limit avoids Swift's
performance cliff. The mode ships only if measurement shows at least a 20%
gain on codegen time ([17-open-questions](17-open-questions.md) Q15).

## 12.4 Features that threaten build speed, and the rules that contain them

| Threat | Rule |
| --- | --- |
| Inferred public facts | Forbidden. Exported interfaces are a function of signature text ([04](04-memory.md), [05](05-errors.md), [09](09-modules-build.md)). |
| Generics | Checked once; thin shells over non-generic cores (Std rule); global deduplication; capped instantiation depth |
| Compile-time execution | Hermetic, budgeted, keyed by content; generators per declaration, never per instance ([08](08-metaprogramming.md) §8.10) |
| Whole-program analyses | Never used to accept or reject a program; allowed only as release-mode optimizations |
| Coherence lookup | Keyed by (the type's package, the interface's package); no global search |
| Type inference | Local only; no overloading, so no search |
| Target and option variance | Exported interfaces are identical across targets and options; options change only bodies |
| Cycles between modules | Forbidden |

## 12.5 Targets

The reference machine has 8 cores, the class of Buk's gate machine. Each
target is justified against a measured system in research/07 §3.7.

| # | Metric | Target | Reference point |
| --- | --- | --- | --- |
| T1 | Front end (parse to checked MIR), one core | ≥ 50K lines/s | Zig error-only check ≈36K lines/s |
| T2 | Front end, 8 cores | ≥ 300K lines/s | TypeScript in Go ≈200K lines/s |
| T3 | `zaken check`, 100K lines, cold | ≤ 0.5 s | — |
| T4 | Cold debug build to a runnable binary, 100K lines | ≤ 2 s (stretch: 1 s) | Buk: 23.55 s for 50K |
| T5 | Cold release build, 100K lines | ≤ 30 s | LLVM-bound |
| T6 | No-op build | ≤ 50 ms CLI, ≤ 10 ms daemon | Buk host: 177.7 ms |
| T7 | Private-function edit to a runnable binary, daemon | ≤ 100 ms p50, ≤ 250 ms p95 | Zig self-rebuild 228–288 ms; Buk 10.66 s |
| T8 | Same edit, CLI | ≤ 1 s | Buk 3.1 s for bsum |
| T9 | Exported signature edit used by *k* modules | ≤ 0.3 s + 20 ms·*k* | — |
| T10 | One-function edit in a 1M-line program, daemon | ≤ 300 ms | — |
| T11 | Editor diagnostics after a keystroke | ≤ 100 ms p95 | — |
| T12 | Std import overhead | ≤ 20 ms | — |
| T13 | Daemon memory | ≤ 1 GiB at 1M lines; ≤ 5% growth after edit 10 | Buk host: +27% over 50 edits |
| T14 | Work counters per edit scenario | exact golden values | Buk's mirWork counter (met at GT5) |

T14 is the **primary gate**. Wall times vary by machine and load; counts of
functions checked, instances generated and objects emitted per scenario do not.
A change that makes a one-body edit re-check two bodies fails the gate, even
when the wall time still looks fine. Buk's perf programme showed that work
counters are reliable gates and wall times are noisy.

## 12.6 Benchmark suite (from the first month)

**Programs:**
- A seeded generator produces synthetic programs in five shapes: wide, chain,
  diamond with generics, compile-time heavy, and one huge module. Each shape
  comes at 10K, 100K and 1M lines.
- The flagship program, which grows each milestone ([16-roadmap](16-roadmap.md)).
- Std itself.
- Pathology fixtures:
  - a 10,000-statement function (Buk crashed at 1,000);
  - deep generic chains (Buk's `chained-generic-8000` exceeded its budget);
  - large constant tables;
  - a 4,096-element array literal (one Buk test spent 57 s in LLVM).

**Edit scenarios**, each with expected work counts:

| ID | Edit |
| --- | --- |
| E0 | Nothing changed |
| E1 | Whitespace or a comment |
| E2 | A private function body |
| E3 | An exported non-generic function body |
| E4 | An exported generic function body |
| E5 | A private field added to an exported struct (layout section only) |
| E6 | An exported signature changed |
| E7 | A build option toggled |
| E8 | A dependency version bumped |
| E9 | A branch switch |
| E10 | A file renamed within its module |
| E11 | A generator's body changed |
| E12 | An embedded asset changed |

**Every run reports** wall time, CPU time, peak memory, bytes allocated and
work counters. It also checks that debug and release outputs agree.

## 12.7 Runtime performance

Runtime performance comes from:
- native code generated by LLVM in release builds;
- no GC;
- no hidden allocation;
- monomorphized generics;
- value types with predictable layout;
- `@repr(C)` for interoperability.

The costs Zaken accepts, all explicit:

| Cost | Size | Where to opt out |
| --- | --- | --- |
| Bounds checks | A compare and branch; often removed by LLVM | `unsafe` unchecked access |
| Overflow traps | A branch on the overflow flag | `+%` (wrapping) or `+\|` (saturating) operators |
| Stackful tasks | At least one page per task | Freestanding mode, or fewer tasks |
| Arena handle counts | Per container, not per allocation | Direct arena views (static) |
| Generational handle checks | ≈4–6 instructions | Views where the static rules fit |

The Std benchmark rule ([10-stdlib](10-stdlib.md) §10.3) keeps library hot
paths within 10% of a named Rust or C baseline.
