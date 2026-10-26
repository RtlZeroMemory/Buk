# 12. Performance and build speed

**Decision.** Build speed and runtime speed are equal top priorities (D-94).
Zaken targets Zig-class generated code and memory control, Rust-class safety
and Go-class concurrency, competitive in every domain of a pre-registered
benchmark suite. The two goals are separated by **build profiles**, not traded
against each other: `check` and `debug` optimize build latency, `release`
optimizes the binary within its own build-time budget (D-192). Build speed is
designed in through rules that make most work local, parallel and cacheable;
runtime speed through a frontend that preserves every fact the optimizer needs
and emits IR LLVM optimizes well (D-193). Work-count invariants and the domain
regression gate are gates from M2; wall-clock targets are gated at named
milestones.

Status: Zaken proposal. **Nothing here is measured for Zaken.** Every Zaken
number is a target and carries a label:
- **D**, derived: computed from a measured system or from other targets;
- **E**, estimated: extrapolated from a measured system;
- **U**, unanchored: a goal with no reference point.

Numbers about Buk and other systems are cited measurements with their source,
never Zaken results.

Research basis: [research/07-ext-modules-build.md](research/07-ext-modules-build.md) §1.3 and §3,
and [research/06-ext-meta-types.md](research/06-ext-meta-types.md) §4. The
engineering specification is [design/09-codegen](design/09-codegen.md) (backends,
profiles, attributes, the domain suite) and
[design/01-driver-query-cache](design/01-driver-query-cache.md) (the query
engine and the edit path); where this chapter and the design differ, the design
governs (D-101).

## 12.1 Where Buk's time went

All figures are cited from Buk's Sprint 5 gate,
`F:\Buk\roadmap\assessments\perf-parallel-001\gate.md`, on a Ryzen 7 9800X3D
with 16 threads.

| Scenario | Buk measured (gate.md line) | Buk's own target |
| --- | ---: | ---: |
| 50K-line program, cold build, CLI | 23.55 s (133) | ≤ 8 s |
| 50K-line program, cold build through the compile host | 1.63 s (134) | none |
| 50K-line program, one private edit, through the host | 10.66 s, 5.6 s of it MIR (312, 176) | ≤ 1 s |
| bsum, no-op build, through the host | 177.7 ms (189, 313) | ≤ 30 ms |
| Allocation for one 50K-line edit, CLI | 22.546 GB (135) | ≤ 10 GB |
| Allocation for one 50K-line edit, host | 25.488 GB (136); "unattributed" (228) | none |
| Host heap growth, cycle 10 to the maximum over cycles 11–50 | +27.1% (139), assigned to cache retention in Buk's library-compilation memo (217–218) | ≤ 5% |

The second and third rows carry the lesson. The same 50K-line program builds
cold through the host in 1.63 s, but one private edit takes 10.66 s: the edit
cost is invalidation and replay of whole-program work, not raw compile speed.
That is why Zaken gates work counts per edit scenario (§12.5) before wall times.
The perf plan measured where the work came from (research/02 §2):
- contract inference: 24.7% of compile work;
- one interface pass run twice: 18.9%;
- repeated value walks: about 15%;
- borrow solving: about 0%.

## 12.2 The levers, ranked

| # | Lever | Mechanism in Zaken | Evidence that it works elsewhere (cited) |
| --- | --- | --- | --- |
| 1 | **Bodies depend only on what they read from interfaces** | No boundary inference ([02](02-philosophy.md) P3). Exported signatures are complete. Type properties visible at a boundary are computed from type definitions and hashed into `api` ([09](09-modules-build.md) §9.4). | Rust, Swift and Cyclone check bodies per function. Buk's 5.6 s MIR group on a one-body edit shows what happens without this rule. |
| 2 | **Signature pass, then parallel bodies** | Only the signature pass follows the module graph. The compile-time evaluations it needs may call only upstream modules ([08](08-metaprogramming.md) §8.2). Importers start after upstream signatures, not upstream bodies (D-200). | Go: no cycles, one export file per import. Carbon: parallelism bounded by the transitive API closure. |
| 3 | **Per-item interface hashes, read-set keys, early cutoff** | `.zki` hashes each exported item and each (type, interface) conformance separately. A body's key includes every item it *read*. | rustc red-green. Zig's `decl_val` dependencies: 63 ms incremental reanalysis after a 14 s cold check of 500K lines. |
| 4 | **Checked generics with deduplicated, stably placed instances** | Bodies are checked once. Instances are keyed build-wide and placed by hash in instance-owned partitions (COMDAT). Generic functions are thin shells, enforced in Std by ZK0804 ([design/09](design/09-codegen.md) REQ-CG-16). | Carbon. Rust's per-crate duplication is the counterexample: matklad counted 28,309 monomorphized copies, 533K LLVM IR lines. |
| 5 | **A fast debug backend** | The M2 shoot-out between Cranelift and LLVM at `O0`, with criteria registered now (design/09 §7.5, D-191). | Zig's self-hosted backend is about 5× faster than LLVM at debug. TPDE is 8–24× faster than LLVM `-O0`. Cranelift gives only 5–15% for rustc, so its gain for Zaken is unknown (research/07 §1.1, §3.3). |
| 6 | **One hermetic, content-keyed cache** | One persisted query graph for check, build, test and the daemon. Std is precompiled. Native actions hash their toolchain and include roots. | Go 1.10's content-keyed cache. Bazel needs hermeticity for remote caching. |
| 7 | **A native, data-oriented compiler** | Rust, arenas, interning ([11](11-compiler.md) §11.5) | TypeScript's Go port: 9.3–13.5× faster (VS Code, 1.5M lines: 77.8 s → 7.5 s; research/08 §A.1) |
| 8 | **Fast linking** | A parallel linker (lld-link on Windows, mold or lld on ELF). In-place patching is a post-1.0 optimization (D-Q25), not a commitment. | mold links Chromium debug in 1.65 s against lld's 16.64 s (author's table). Zig's ELF patcher rebuilds Zig in 228–288 ms, opt-in and without DWARF. |
| 9 | **Compile-time evaluation cached per key** | Generators run per declaration, never per instance. Formatting lowers to a non-generic call (§12.4). | Roslyn incremental generators; Zig's comptime memoization |
| 10 | **Positions kept out of semantic keys; line tables by default** | Relative spans in keys. On ELF, line tables are a separate per-file product, so a line shift re-emits no code; on PE/COFF and Mach-O, partitions are per file, so it re-emits only the touched file's partitions (D-62, D-202). Full DWARF or PDB on request. | rust-analyzer's position-free trees; Rust survey: `line-tables-only` saves 2–30% |

## 12.3 Generics in debug builds

Every build monomorphizes every instance and deduplicates build-wide. Each
instance lives in a partition chosen by its hash, independent of which code
first used it, so a change in users never moves it. Sharing one body between
instances of the same layout shape is a post-1.0 optimization (D-Q15); 1.0
neither ships nor prototypes it.

## 12.4 Features that threaten build speed, and the rules that contain them

| Threat | Rule |
| --- | --- |
| Inferred public facts | Forbidden from bodies. Facts computed from type definitions (`local`, needs-drop, kind) are hashed into `api`, so a flip is a visible interface change ([09](09-modules-build.md) §9.4). |
| Compile-time evaluation in signatures | Calls only functions of upstream modules (a generator lives in another module, as Rust proc macros live in another crate). Evaluated on demand and counted. |
| Generics | Checked once (D-157); thin shells; global deduplication; termination by structure plus instance budgets, not a depth cap (D-156); one instance per allocator type, reported by the size report (D-105) |
| Per-call-site generic instances (format strings) | `$"…"` and `Print` are checked at the call site, then lowered to one non-generic call taking a static plan and a slice of `any Display` |
| Generators and module splices | Per declaration. `meta.Module().Decls()` sees source-written and derived declarations, never splice outputs, so there is no fixpoint. A registry splice is keyed by declaration names and attributes only. Collectors are keyed by their `collect` sub-hashes (E13b). |
| Compile-time evaluation at cache-miss scale | Budgets per evaluation (10⁷ steps) and per package on a clean build (2×10⁸ steps, `[comptime] steps`); interpretation is planned at ≤ 5% of T3's CPU on the R8-5 workspace (**E**, design/08 §7.14, D-179) |
| Whole-program analyses | Never used to accept or reject a program; allowed only as release optimizations and reports |
| Coherence lookup | One `api` entry per present (type, interface) conformance; a lookup that finds nothing is recorded in the reader's read set ([design/03](design/03-resolve-interfaces.md) §4.5) |
| Type inference | Local only; no overloading, so no search |
| Target and option variance | A compile-time value that reads `build.Target` or `build.Options` is tainted. A tainted value in an exported signature, constant or layout is an error outside a platform-named module. |
| Cycles between modules | Forbidden |

## 12.5 Targets

The reference machine has 8 cores. This is the one table of build targets;
design/09 §6 and design/01 §7.8 decompose them per stage. "Profile" names the
profile that the target binds; "Gate" names the milestone whose exit requires
it ([design/14-process](design/14-process.md)). A target whose mechanism
differs per platform is stated per platform: ELF relinks and re-emits by hash
bucket, while PE/COFF and Mach-O keep line rows in code objects and therefore
partition per file (D-62, D-165, D-202). The per-platform numbers are D-304.

| # | Metric | Profile | Target | Label and basis | Gate |
| --- | --- | --- | --- | --- | --- |
| T1 | Front end (parse to checked MIR, borrow check included), one core | `check` | ≥ 50K lines/s | **E**, ambitious. Zig's error-only check runs at ≈36K lines/s *without* a borrow checker (cited). | M3 |
| T2 | Front end, 8 cores | `check` | ≥ 300K lines/s | **E**. TypeScript in Go: ≈200K lines/s (cited). | M3 |
| T3 | `zaken check`, 100K lines, cold | `check` | ≤ 0.5 s | **D** from T2 | M3 |
| T4 | Cold debug build to a runnable binary, 100K lines | `debug` | Linux and macOS ≤ 2 s; Windows ≤ 2.5 s | **U**. The debug backend's factor over LLVM `O0` is unknown until the M2 shoot-out; if it misses, the backend changes, not the target (design/09 §7.5). Windows adds the PDB merge in the link (design/09 FAIL-CG-9). | M4 |
| T5 | Cold release build, 100K lines | `release` | ≤ 45 s | **E**: LLVM `O3` ≈ 26 s and ThinLTO ≈ 15 s on 8 cores, decomposed in design/09 REQ-CG-4 | M6 (measured from M2) |
| T5b | Release rebuild after a one-body edit | `release` | ≤ 10 s | **U**; ThinLTO's cache re-optimizes only invalidated modules | M6 |
| T6 | No-op build | `debug` | Linux and macOS ≤ 50 ms CLI; Windows ≤ 70 ms | **D** from the **E** rows of the persistence budget below (sum 27 ms, Windows 42 ms; design/01 REQ-DRV-P1). Buk's host: 177.7 ms against its own 30 ms target (cited). | M5 |
| T7 | Private-function edit to a runnable binary | `debug` | ELF ≤ 500 ms p50; Mach-O ≤ 600 ms; PE/COFF ≤ 800 ms | ELF **E**, decomposed in design/01 §7.8 (one partition re-emitted, relink ≤ 400 ms). Mach-O **E**: the touched file's partitions re-emitted (D-202). PE/COFF **U**: per-file partitions plus the PDB merge. Zig's ELF patcher: 228–288 ms; Buk: 10.66 s (cited). | M4 |
| T8 | Same edit, CLI, cold process | `debug` | Linux and macOS ≤ 1 s; Windows ≤ 1.3 s | **D** from T7 plus process start and graph load (01 §7.8, REQ-DRV-P1) | M4 |
| T9 | Exported signature edit used by *k* modules | `check` | ≤ 0.3 s + 20 ms·*k* | **U** | M5 |
| T10 | One-function edit in a 1M-line program, daemon | `debug` | ELF ≤ 300 ms; Mach-O ≤ 400 ms; PE/COFF ≤ 600 ms (relink-bound) | **U** | M6 |
| T11 | Editor diagnostics after a keystroke | `check` | ≤ 100 ms p95 | **U** (common LSP practice) | M6 |
| T12 | Completion, hover and go-to-definition | `check` | ≤ 50, 30 and 20 ms | **U** (recalled thresholds) | M6 |
| T13 | Editor cold open, 100K lines | `check` | ≤ 1.5 s | **U** | M6 |
| T14 | Std import overhead | `debug` | ≤ 20 ms | **U** | M4 |
| T15 | Daemon memory | — | ≤ 1 GiB at 100K lines; growth ≤ 5% from cycle 10 to cycle 100 | **U**. Buk's host grew 27.1% (cited). | M6 |

**Persistence budget per command class** (100K lines, ≈ 80K nodes and ≈ 3M
edges; snapshot plus append-only journal, D-151; the table is design/01
§7.5, all **E**):

| Command class | Journal bytes written | Persist | Load of the next command |
| --- | ---: | ---: | ---: |
| No-op (E0) | 0 (no fsync) | 0 ms | ≤ 2 ms replay of ≤ 2 MiB |
| Whitespace (E1) | ≈ 3 KiB | < 1 ms | + 0.003 ms |
| Private body (E2) | ≈ 6 KiB; ≤ 64 KiB with 10 instances | < 1 ms | + 0.006 ms |
| Exported signature, 200 bodies (E6) | ≈ 600 KiB | ≈ 4 ms | + 0.6 ms |
| Cold build | the snapshot, ≈ 41 MB | ≈ 41 ms after output | ≤ 0.1 ms map |
| Compaction (journal > 2 MiB or 25% of the snapshot) | rewrites ≈ 41 MB | background | — |

Compaction amortizes to ≈ 0.12 ms per E2 edit (**E**). **T6 is derived from
these rows** (design/01 REQ-DRV-P1): process start 5 ms (Windows 10); lock,
map and replay 4 ms; parallel stat of ≈ 1,000 files 15 ms (Windows 25); root
verification 2 ms; output check 1 ms; persistence 0 ms. The sum is 27 ms
(Windows 42), inside T6 with 23 ms (28 ms) of margin.

**The M0 synthetic-graph benchmark is the M0 exit gate** (D-166, design/01
§7.13). The engine, the store and the counters run over a generated
workspace with stub providers (five shapes, 100K and 1M lines, power-law
fan-out). It passes when the executed and backdated queries equal the
generator's predicted cone for every edit, E0 writes 0 bytes, E9's return
executes no body stub, and the wall times at 100K lines hold on every 1.0
target (**E**):

| Edit (stubs, no codegen) | Linux | macOS | Windows |
| --- | ---: | ---: | ---: |
| E0 | ≤ 30 ms | ≤ 30 ms | ≤ 45 ms |
| E2 | ≤ 40 ms | ≤ 40 ms | ≤ 55 ms |
| E6, k = 10 | ≤ 60 ms | ≤ 60 ms | ≤ 80 ms |

**Compile-time evaluation on a clean build** (D-179, design/08 §7.14; all
**E**). T3 and T4 are measured on the R8-5 workspace with its comptime load
and its generated lines:

| Row | Target |
| --- | --- |
| Planning rate | 5×10⁷ steps/s per core; a step is one executed MIR statement or terminator |
| Load per 100K lines (3,000 derives, 10 splices, 20 constructed types, 2 table builders) | ≈ 1.05×10⁷ steps ≈ 0.21 core-seconds |
| Share of T3's CPU (≈ 4 core-seconds) | ≤ 5% |
| Share of T4's CPU (≈ 16 core-seconds) | ≤ 1.3% |
| One evaluation | default budget 10⁷ steps (≈ 0.1–0.2 s); no signature-demanded evaluation above 0.2 s |
| One package, clean build | `[comptime] steps`, default 2×10⁸ (≈ 4 core-seconds); ZK0625 beyond |
| Generated code | ≈ 30K lines for 3,000 conformances, counted as lines in T1 and T2 |

**The primary gates are work-count invariants, not wall times or exact
goldens.** Exact golden counts would bring back Buk's mirWork ceremony: every
structural change needs a golden update and a ruling. Zaken instead gates on
statements that survive refactoring. The full scenario table and the
milestone that gates each row are owned by
[design/13-testing](design/13-testing.md) §7.8; its core:

| Scenario | Invariant | Gated from |
| --- | --- | --- |
| E0 nothing changed | 0 bodies re-checked, 0 objects emitted | M2 (objects from M4) |
| E1 whitespace or comment | 0 bodies re-checked; on ELF 0 code objects, on PE/COFF and Mach-O only the touched file's partitions (D-62, D-202) | M2 (objects from M4) |
| E2 private body | 1 body re-checked, 1 object emitted, 0 dependents re-checked | M2 (objects from M4) |
| E3 exported non-generic body | As E2, plus only the compile-time evaluations that called it | M2 |
| E6 exported signature | Re-checked bodies ≤ the bodies that read the item | M3 |
| All scenarios | No phase does work proportional to the program when the edit is local | M3 |

A wall-time target is a warning until the milestone that gates it. A miss at a
gate is either fixed or answered by a written redesign. It is never carried
forward.

## 12.6 Build-speed benchmark suite (from M2)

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

**Edit scenarios** E0–E13, each with its invariant, are defined in design/13
§7.8 (E0 nothing; E1 whitespace, a comment or a line insertion; E2 a private
body; E3 and E3b exported bodies; E4 and E4b generics; E5a and E5b private
fields; E6, E6b and E6c signatures, aliases and conformances; E7 an option;
E8 a dependency bump; E9 a branch switch; E10 a file rename; E11 a generator
body; E12 an embedded asset; E13 a registration added for a collector, with E13b its scope rule, D-177).

**Every run reports** wall time, CPU time, peak memory, bytes allocated and
work counters, and checks that debug and release outputs agree. The runtime
benchmark suite is separate (§12.8).

## 12.7 Runtime performance and its accepted costs

Runtime performance comes from:
- LLVM `O3` with ThinLTO and a target CPU in `release` from M2 (D-192);
- borrow facts emitted as LLVM attributes, each proved by a view rule
  ([design/09](design/09-codegen.md) §7.8);
- IR in the shape LLVM optimizes (promotable locals, canonical loops, cold
  failure paths, constants as data; design/09 §7.7);
- no garbage collector and no hidden allocation (05 INV-MIR-20);
- allocation monomorphized on the allocator type, so a bump allocation in a
  loop is pointer arithmetic and one compare (design/09 §7.9);
- monomorphized generics and value types with predictable layout;
- guaranteed result placement, so large values are built in place (D-195);
- `@repr(C)` for interoperability.

The accepted costs are explicit; each is either elided by proof or priced, with
an audited escape:

| Cost | Size | Where to opt out |
| --- | --- | --- |
| **Fallible-call ABI** (D-190) | On success, one `xor` in the callee and one fused test-and-branch in the caller (one `cbnz` on AArch64), the value returned in the second register with no memory traffic, for values and payloads up to one word (**E**). Above one word: one `SRet` store and reload, or one `ErrSlot` address per call. `try` propagation is a plain return, because tags are stable. The instruction-level comparison is in design/09 §7.3 | `fails Never` costs nothing |
| Bounds checks | A compare and a cold branch; removed by LLVM when the loop bound or the index range proves them (design/09 §7.11) | `std/core/unchecked` access in `unsafe` |
| Overflow traps | A flag test and a cold branch per surviving operation; per-iteration traps prevent vectorizing integer reductions (D-194, if ratified, defers them inside pure loops). The joint price on one loop and REQ-CG-8's gate (≤ 1.05×, **U**) are in design/09 §7.11 and §6 | `+%`, `+\|` and wrapping `std/core/unchecked` arithmetic |
| Stackful tasks | At least one committed page per task, ≤ 16 KiB idle (10-runtime REQ-RT-1, **E**) | Freestanding mode; fewer tasks |
| Allocator handles (D-104, D-114, D-210; the price list of [design/16](design/16-memory-control.md) §6.2) | Static: 0 bytes, 0 instructions (**D**). Counted `local`: +8 bytes per container, one non-atomic increment and one decrement-and-branch per container lifetime, never per allocation (**D**). Counted `Shareable`: the same, atomic, ≈ 20 cycles uncontended per operation (**E**). Borrowed: +8 bytes, no instructions (**D**). The `in` argument: 0 words for a zero-size allocator, 1 word otherwise (**D**) | Static or borrowed allocators |
| Erased allocators (`mem.AnyAlloc`) | +16 bytes; one indirect call per allocator operation, ≈ 1–3 ns (**E**, REQ-MEM-23) | Any concrete allocator type, or LLVM devirtualizes |
| Untyped-slot adaptation (`mem.Aborting`, D-210) | 0 bytes; one branch on the inner failure, which was already there (**D**) | — |
| `SharedArena` contention (R9-3, REQ-MEM-24) | ≈ 20 cycles per allocation uncontended (one `lock xadd`, **E**); ≈ 50–200 ns at 16 tasks (**U**) | `Arena.WithCapacity(n, in: shared)`: one CAS per chunk, then local bumps |
| Task scratch instead of `alloca` (D-141) | A bump, a limit compare and a depth compare, ≤ 8 instructions (**D**) | — |
| Runtime-checked alternatives (D-Q1 fallback) | `RefCell` flag, `Pool`/`Handle` generation check, `Mutex`, `AtomicShared` counts; task costs and these prices are [design/10-runtime](design/10-runtime.md) §7.15 | The static view rules where they fit |
| Generational handle checks | ≈4–6 instructions (**E**) | Views where the static rules fit |
| FFI bracket | Two release-store increments per `extern` call, ≤ 5 ns (10-runtime REQ-RT-5, **E**) | Batch work per call |
| Frame pointers | One register on x86_64 Linux, low single-digit percent on register-bound kernels (**E**) | none in 1.0 |
| **Binary size** (M-6, D-199) | Stripped `release` hello world ≤ 256 KiB with the task runtime, ≤ 16 KiB under `--runtime none`; `small` ≤ 160 KiB and ≤ 8 KiB (**U**) | `small`; `--runtime none` |

Std's benchmark rule ([10-stdlib](10-stdlib.md) §10.3) keeps library hot paths
within 10% of a named Rust or C baseline (design/09 REQ-CG-7).

## 12.8 Competitive expectations

The pre-registered domain suite, its kernels, references, parity bands and
milestones are design/09 §10.2 (D-198). This table states, per domain, where
Zaken expects parity, a win or a loss against each reference, and why. Every
entry is a **U** target until its domain runs; the suite's gates check it.
"Competitive in every domain" means the bands hold or a named loss below is
priced and accepted.

| Domain | vs Zig | vs Rust | vs Go | Why |
| --- | --- | --- | --- | --- |
| D1 Compute | Parity with `ReleaseSafe`; a loss against `ReleaseFast` on integer kernels, bounded by REQ-CG-8 | Parity on float kernels; a small loss on integer reductions, where Rust's release build wraps and Zaken traps | Win | Same LLVM; overflow traps in every build (D-Q9) are the price |
| D2 Parsing and formatting | Parity | Parity | Win | The same algorithms (Eisel–Lemire, Ryu); bounds checks fall to the loop shape |
| D3 Allocation-heavy | Parity: allocators monomorphize as in Zig (D-104) | Win on arena-shaped work against the default allocator; parity against `bumpalo` | Throughput parity; tail-latency win | No GC pause; counted handles cost per container, not per allocation |
| D4 Strings and bytes | Parity | Parity | Win | `simd` and `BitOp` kernels in Std |
| D5 Concurrency | Parity on thread-pool work | Throughput parity with `rayon`; more memory per task than `tokio`'s state machines | **Expected loss** on spawn cost and idle memory: Zaken tasks commit at least one page (≤ 16 KiB), Go starts goroutines at 2 KiB and grows them by copying (research/05 §2.1); switch cost within 1.5× | Stacks never move, because views point into them (D-96); the price is accepted |
| D6 I/O | Parity | Parity | p99 latency win | No GC pause |
| D7 FFI | **Expected small loss** per trivial call: the FFI bracket (two increments, ≤ 5 ns, **E**) | Same small loss | Win: no stack switch per call, unlike cgo (research/05) | The bracket lets the scheduler detect blocked foreign calls |
| D8 Startup and size | Loss with the task runtime linked; parity under `--runtime none` | Parity | Win: no GC runtime | The runtime is Std code and starts with `Main` |

**Priced exceptions** (a domain may sit outside its band only with a row
here): none yet. A row names the domain, the measured ratio, the cause, the
price and the escape. The two expected losses above (D5 idle memory, D7
trivial-call overhead) are stated in advance; D5's idle-memory figure has no
band for that reason.
