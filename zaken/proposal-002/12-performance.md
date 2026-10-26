# 12. Performance and build speed

**Decision.** Build speed is designed in through rules that make most work
local, parallel and cacheable. It is not left to a faster compiler applied to a
language that requires global work. The levers below are ranked by how much
work they remove. The targets are numbers, and the work-count invariants behind
them are **gates from Phase 2 onward**. Wall-clock targets are gated at named
phase exits ([16-roadmap](16-roadmap.md)). They are not merely reported.

Status: Zaken proposal. **Nothing here is measured for Zaken.** Every measured
number belongs to Buk or to another language and is cited. Each target is
labelled:
- **derived**: computed from a measured system;
- **extrapolated**: scaled from one;
- **unanchored**: a goal with no reference point.

Research basis: [research/07-ext-modules-build.md](research/07-ext-modules-build.md) §1.3 and §3,
and [research/06-ext-meta-types.md](research/06-ext-meta-types.md) §4. The
adversarial review's build-speed findings are folded in (see
[review-notes.md](review-notes.md)).

## 12.1 Where Buk's time went

All figures are from Buk's Sprint 5 gate (`roadmap/assessments/perf-parallel-001/gate.md`), on a Ryzen 7 9800X3D with 16 threads.

| Scenario | Buk measured | Buk's own target |
| --- | ---: | ---: |
| 50K-line program, cold build | 23.55 s | ≤ 8 s |
| 50K-line program, one private edit, via the compile host | 10.66 s, 5.6 s of it MIR | ≤ 1 s |
| bsum, no-op build, via the host | 177.7 ms | ≤ 30 ms |
| Allocation for one 50K-line edit | 22.5–25.5 GB | ≤ 10 GB |
| Host heap growth over 50 edits | +27% | ≤ 5% |
| Parallel speedup on the host edit | −4% | — |

The gate's own explanation is that the remaining whole-program MIR/HIR work is
serial or conservative. The perf plan measured where it came from (research/02 §2):
- contract inference: 24.7% of compile work;
- one interface pass run twice: 18.9%;
- repeated value walks: about 15%;
- borrow solving: about 0%.

## 12.2 The levers, ranked

| # | Lever | Mechanism in Zaken | Evidence that it works elsewhere |
| --- | --- | --- | --- |
| 1 | **Bodies depend only on what they read from interfaces** | No boundary inference ([02](02-philosophy.md) P3). Exported signatures are complete. Type properties visible at a boundary are computed from type definitions and hashed into `api` ([09](09-modules-build.md) §9.4). | Rust, Swift and Cyclone check bodies per function. Buk's 5.6 s MIR group on a one-body edit shows what happens without this rule. |
| 2 | **Signature pass, then parallel bodies** | Only the signature pass follows the module graph. The compile-time evaluations it needs may call only upstream modules ([08](08-metaprogramming.md) §8.2). | Go: no cycles, one export file per import. Carbon: parallelism bounded by the transitive API closure. |
| 3 | **Per-item interface hashes, read-set keys, early cutoff** | `.zki` hashes each exported item and each (type, interface) conformance separately. A body's key includes every item it *read*. | rustc red-green. Zig's `decl_val` dependencies: 63 ms incremental reanalysis after a 14 s cold check of 500K lines. |
| 4 | **Checked generics with deduplicated, stably placed instances** | Bodies are checked once. Instances are keyed build-wide and placed by hash in instance-owned partitions (COMDAT). Generic functions are thin shells. | Carbon. Rust's per-crate duplication is the counterexample: matklad counted 28,309 monomorphized copies, 533K LLVM IR lines. |
| 5 | **A fast debug backend** | Cranelift first. The backend is a measured Phase 3 question with T4 as its criterion (§12.5). | Zig's self-hosted backend is about 5× faster than LLVM at debug. TPDE is 8–24× faster than LLVM -O0. Cranelift gives only 5–15% for rustc, so its gain for Zaken is unknown. |
| 6 | **One hermetic, content-keyed cache** | One persisted query graph for check, build, test and the daemon. Std is precompiled. Native actions hash their toolchain and include roots. | Go 1.10's content-keyed cache. Bazel needs hermeticity for remote caching. |
| 7 | **A native, data-oriented compiler** | Rust, arenas, interning ([11](11-compiler.md) §11.5) | TypeScript's Go port: 9–13.5× faster (VS Code, 1.5M lines: 77.8 s → 7.5 s) |
| 8 | **Fast linking** | A parallel linker (lld-link on Windows, mold or lld on ELF). In-place patching is a post-1.0 optimization (D-Q25), not a commitment. | mold links Chromium debug in 1.65 s against lld's 16.64 s (author's table). Zig's ELF patcher rebuilds Zig in 228–288 ms, opt-in and without DWARF. |
| 9 | **Compile-time evaluation cached per key** | Generators run per declaration, never per instance. Formatting lowers to a non-generic call (§12.4). | Roslyn incremental generators; Zig's comptime memoization |
| 10 | **Positions kept out of semantic keys; line tables by default** | Relative spans in keys. Line tables are a separate per-file product, so a line shift re-emits no code. Full DWARF or PDB on request. | rust-analyzer's position-free trees; Rust survey: `line-tables-only` saves 2–30% |

## 12.3 Generics in debug builds

Release builds monomorphize every instance and deduplicate build-wide. Each
instance lives in a partition chosen by its hash, independent of which code
first used it, so a change in users never moves it.

Debug builds may also share one body between instances with the same **layout
shape**: size, alignment and needs-drop. A small static dictionary carries
the remaining operations. This is Go's GC-shape stenciling applied to layout.
It is limited to shapes known at compile time, which avoids Swift's
performance cliff, and it ships only if it saves at least 20% of codegen time
(D-Q15: a later optimization, not a language feature).

## 12.4 Features that threaten build speed, and the rules that contain them

| Threat | Rule |
| --- | --- |
| Inferred public facts | Forbidden from bodies. Facts computed from type definitions (`local`, needs-drop, kind) are hashed into `api`, so a flip is a visible interface change ([09](09-modules-build.md) §9.4). |
| Compile-time evaluation in signatures | Calls only functions of upstream modules (a generator lives in another module, as Rust proc macros live in another crate). Evaluated on demand and counted. |
| Generics | Checked once; thin shells; global deduplication; capped instantiation depth |
| Per-call-site generic instances (format strings) | `$"…"` and `Print` are checked at the call site, then lowered to one non-generic call taking a static plan and a slice of `any Display` |
| Generators and module splices | Per declaration. `meta.Module().Decls()` sees source-written and derived declarations, never splice outputs, so there is no fixpoint. A registry splice is keyed by declaration names and attributes only. |
| Whole-program analyses | Never used to accept or reject a program; allowed only as release optimizations |
| Coherence lookup | One `api` entry per (type, interface) conformance, positive or absent, read by the bodies that looked it up |
| Type inference | Local only; no overloading, so no search |
| Target and option variance | A compile-time value that reads `build.Target` or `build.Options` is tainted. A tainted value in an exported signature, constant or layout is an error outside a platform-named module. |
| Cycles between modules | Forbidden |

## 12.5 Targets

The reference machine has 8 cores. Labels: **D** derived, **E** extrapolated,
**U** unanchored. "Gate" names the phase whose exit requires the target
([16-roadmap](16-roadmap.md)).

| # | Metric | Target | Label and basis | Gate |
| --- | --- | --- | --- | --- |
| T1 | Front end (parse to checked MIR, borrow check included), one core | ≥ 50K lines/s | **E**, ambitious. Zig's error-only check runs at ≈36K lines/s *without* a borrow checker. | 2b |
| T2 | Front end, 8 cores | ≥ 300K lines/s | **E**. TypeScript in Go: ≈200K lines/s. | 2b |
| T3 | `zaken check`, 100K lines, cold | ≤ 0.5 s | **E** from T2 | 2b |
| T4 | Cold debug build to a runnable binary, 100K lines | ≤ 2 s | **E**. Assumes a backend 8–24× faster than LLVM -O0 (TPDE-class). Cranelift's factor for Zaken is unknown; if it misses, the backend changes, not the target. | 3 |
| T5 | Cold release build, 100K lines | ≤ 30 s | **E**, LLVM-bound | 5 |
| T6 | No-op build | ≤ 50 ms CLI | **D**. Buk's host: 177.7 ms; its own target was 30 ms. | 4 |
| T7 | Private-function edit to a runnable binary | ≤ 500 ms p50 by relinking; in-place patching is a post-1.0 optimization (D-Q25) | **E**. Zig's ELF patcher: 228–288 ms. Buk: 10.66 s. | 3 (relink) |
| T8 | Same edit, CLI, cold process | ≤ 1 s | **D**. Buk: 3.1 s for bsum. | 3 |
| T9 | Exported signature edit used by *k* modules | ≤ 0.3 s + 20 ms·*k* | **U** | 4 |
| T10 | One-function edit in a 1M-line program, daemon | ≤ 300 ms (relink-bound) | **U** | 5 |
| T11 | Editor diagnostics after a keystroke | ≤ 100 ms p95 | **U** (common LSP practice) | 5 |
| T12 | Completion, hover and go-to-definition | ≤ 50, 30 and 20 ms | **U** (recalled thresholds) | 5 |
| T13 | Editor cold open, 100K lines | ≤ 1.5 s | **U** | 5 |
| T14 | Std import overhead | ≤ 20 ms | **U** | 3 |
| T15 | Daemon memory | ≤ 1 GiB at 100K lines; growth ≤ 5% from cycle 10 to cycle 100 | **D**. Buk's host grew 27% over 50 cycles. | 5 |

**The primary gates are work-count invariants, not wall times or exact
goldens.** Exact golden counts would bring back Buk's mirWork ceremony: every
structural change needs a golden update and a ruling. Zaken instead gates on
statements that survive refactoring:

| Scenario | Invariant |
| --- | --- |
| E0 nothing changed, E1 whitespace or comment | 0 bodies re-checked, 0 objects emitted |
| E2 private body | 1 body re-checked, 1 object emitted, 0 dependents re-checked |
| E3 exported non-generic body | As E2, plus only the compile-time evaluations that called it |
| E6 exported signature | Re-checked bodies ≤ the bodies that read the item |
| All scenarios | No phase does work proportional to the program when the edit is local |

These invariants are gates from Phase 2. Wall-time targets are warnings until
the phase exit that gates them. A miss at a gate is either fixed or answered
by a written redesign. It is never carried forward.

## 12.6 Benchmark suite (from Phase 2)

**Programs:**
- A seeded generator producing five shapes (wide, chain, diamond with generics,
  compile-time heavy, one huge module), each at 10K, 100K and 1M lines.
- The flagship programs.
- Std itself.
- Pathology fixtures:
  - a 10,000-statement function (Buk crashed at 1,000);
  - deep generic chains (Buk's `chained-generic-8000` exceeded its budget);
  - large constant tables;
  - a 4,096-element array literal (one Buk test spent 57 s in LLVM).

**Edit scenarios**, each with its invariant:

| ID | Edit |
| --- | --- |
| E0 | Nothing |
| E1 | Whitespace, a comment, or a line inserted above a function |
| E2 | Private function body |
| E3 | Exported non-generic body |
| E3b | Exported body that importers evaluate at compile time |
| E4 | Exported generic body |
| E4b | A private generic helper or type function reached from an exported generic |
| E5a | Private field added, layout only |
| E5b | Private field added that flips `local` or needs-drop |
| E6 | Exported signature |
| E6b | The target of an exported type alias |
| E6c | A conformance `extend T: I` added or removed |
| E7 | Option toggled |
| E8 | Dependency bumped |
| E9 | Branch switch |
| E10 | File renamed within its module |
| E11 | Generator body |
| E12 | Embedded asset |
| E13 | A declaration added to a module that has a registry splice |

**Every run reports** wall time, CPU time, peak memory, bytes allocated and
work counters, and checks that debug and release outputs agree.

## 12.7 Runtime performance

Runtime performance comes from:
- native code from LLVM in release builds;
- no garbage collector;
- no hidden allocation;
- monomorphized generics;
- value types with predictable layout;
- `@repr(C)` for interoperability.

The accepted costs are explicit:

| Cost | Size | Where to opt out |
| --- | --- | --- |
| Bounds checks | Compare and branch, often removed by LLVM | `unsafe` unchecked access |
| Overflow traps | A branch on the overflow flag | `+%` and `+\|` |
| Stackful tasks | At least one page per task | Freestanding mode; fewer tasks |
| Arena handle counts | Per container, not per allocation | Direct arena views |
| Generational handle checks | ≈4–6 instructions | Views where the static rules fit |

Std's benchmark rule ([10-stdlib](10-stdlib.md) §10.3) keeps library hot paths
within 10% of a named Rust or C baseline.
