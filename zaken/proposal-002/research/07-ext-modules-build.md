# 07 — Modules, packages, dependencies, builds and build speed for Zaken

Research report for the Zaken design proposal. Date: 2026-10-26. Author: research agent (Opus 5.5).

**Evidence convention.** Every external claim carries a URL opened in this session. Claims I did not
open a source for are marked **[recalled, unverified]**. Numbers are labelled **measured** (a published
measurement), **projection** (a goal or estimate by the source), or **claim** (secondhand or
unverifiable). Buk numbers come from the tracked gate record
`F:\Buk\roadmap\assessments\perf-parallel-001\gate.md` (GT5, measured 2026-10-14, Ryzen 7 9800X3D,
8 cores / 16 threads).

---

## 0. Executive summary

1. **Rust's pain is mostly one coupling**: the crate is at the same time the compilation unit, the
   coherence (orphan-rule) unit, the macro-expansion unit, the feature-configuration unit and the
   version unit. Large crates compile serially in the front end, and tiny crates pay the orphan rule,
   duplicated monomorphization and Cargo features. Zaken should **decouple these units**:
   - the *module* (a directory) is the unit of namespace, visibility, interface and compilation;
   - the *package* (a manifest root) is the unit of versioning, coherence and distribution;
   - the *declaration* is the unit of incremental invalidation.
2. **Go's lessons carry over almost unchanged**:
   - package = directory, no import cycles, unused imports are errors;
   - one export-data read per import;
   - minimal version selection;
   - a content-keyed build cache;
   - `internal/`.
   Avoid Go's major-version import-path suffix and its separate `go.work` concept.
3. **The interface file is the build-speed contract.** Swift shows what happens when private edits
   leak into the module artifact: dependents rebuild needlessly. Buk shows the same with *inferred*
   public facts (borrow relations, effects, execution class). Zaken should make **every
   cross-module fact declared, or derivable from the signature alone**. Then a body edit cannot change
   an interface hash by construction. This is a language rule, not a tooling hope.
4. **No Cargo features.** Replace them with:
   - target-conditional file sets;
   - root-owned typed build options that may not change any public interface;
   - separate packages for optional functionality.
5. **Build scripts and macros are sandboxed, in-language and cached by content.** Use Zig's
   configurer/maker split, and replace proc-macros with comptime evaluated by an interpreter with fuel
   and no I/O.
6. **The build-speed architecture has four parts**:
   - a native, data-oriented, parallel compiler;
   - two-level invalidation (module interface hash, then declaration-level queries);
   - a fast non-LLVM debug backend that emits per-function code;
   - an incremental or patching linker, with the CLI and the daemon sharing one on-disk cache.
7. **Targets** (§3.7) and the benchmark suite (§3.8) gate the compiler from day one through
   deterministic work counters.

---

## 1. Problem catalogue of existing module, package and build systems

Cause columns: **L** = language design, **T** = compiler/tooling implementation, **E** =
ecosystem/historical. Several rows are mixed.

| # | Problem | System | Cause | Evidence |
|---|---|---|---|---|
| 1 | The crate is the unit of compilation. A change anywhere in it recompiles the whole crate (modulo incremental queries). Smaller crates mainly improve *perceived* rebuild time, not total work. | Rust | L+T | Brian Anderson, PingCAP, https://pingcap.com/blog/rust-huge-compilation-units |
| 2 | The front end is single-threaded per crate. Cargo's inter-crate parallelism falls away toward the end of a build ("much less parallel execution happening towards the end"). The experimental parallel front end gives up to 50% wall-time reduction (measured), costs 0–2% when single-threaded and up to 35% more memory. It is still not stable. | Rust | T (and L via #1) | https://blog.rust-lang.org/2023/11/09/parallel-rustc/ ; "frontend remains largely single-threaded despite CI machines having 16+ cores": https://goals.rust-lang.org/2026/roadmap-fast-builds.html |
| 3 | Workspace edits force downstream crate rebuilds even for purely internal changes. "Relink, don't rebuild" is a 2026 proposal; its 5–10x is a **projection**. | Rust/Cargo | T | https://blog.rust-lang.org/2025/09/10/rust-compiler-performance-survey-2025-results ; https://goals.rust-lang.org/2026/roadmap-fast-builds.html |
| 4 | The orphan rule: an impl is legal only if the trait or a (first uncovered) type is local *to the crate*. Coherence and the compilation unit are the same thing, so splitting a crate costs boilerplate and projects stay monolithic ("New Rust projects tend to turn into monoliths"). Servo and TiKV are cited. | Rust | L | https://doc.rust-lang.org/reference/items/implementations.html#orphan-rules ; https://pingcap.com/blog/rust-huge-compilation-units |
| 5 | Feature unification: "Cargo will use the union of all features enabled on that dependency". Features must be additive, and mutually exclusive features "should be avoided". Resolver v2 un-unifies some cases, which "can increase build times because the dependency is built multiple times". Feature flags can silently pull in proc-macro dependencies (serde `derive` → `syn`). | Cargo | T+E | https://doc.rust-lang.org/cargo/reference/features.html ; https://matklad.github.io/2021/09/04/fast-rust-builds.html |
| 6 | Proc-macros are separately compiled host crates. Crates that use them cannot be pipelined until the macro crate is built. Parsing with `syn` is expensive, and derive expansion is not cached incrementally. One Bevy derive trim cut `cargo check` for a crate by 16% (measured). | Rust | L+T | https://matklad.github.io/2021/09/04/fast-rust-builds.html ; survey (above) ; https://nnethercote.github.io/2025/12/05/how-to-speed-up-the-rust-compiler-in-december-2025.html |
| 7 | `build.rs` and proc-macros run arbitrary unsandboxed host code. Sandboxing (WASI, Cackle) is still at the goal or prototype stage. | Rust/Cargo | L+T | https://goals.rust-lang.org/2024h2/sandboxed-build-script.html ; https://internals.rust-lang.org/t/pre-rfc-sandboxed-deterministic-reproducible-efficient-wasm-compilation-of-proc-macros/19359?page=2 |
| 8 | Monomorphization happens per crate. The same instance is compiled in sibling crates ("accidentally-quadratic"). One crate example has 533,069 LLVM IR lines from 28,309 monomorphized copies. Guidance: "do not put generic code at the boundaries between the crates". | Rust | L+T | https://matklad.github.io/2021/09/04/fast-rust-builds.html |
| 9 | `cargo check` and `cargo build` do not share a cache. More than 35% of survey respondents say rust-analyzer and Cargo blocking each other is a big problem. 87% read errors as inline editor annotations. | Rust tooling | T | https://blog.rust-lang.org/2025/09/10/rust-compiler-performance-survey-2025-results |
| 10 | The default dev profile emits full debuginfo. `line-tables-only` improves cycles by 2–30% (measured). | Cargo defaults | T | survey (above) |
| 11 | Linking always runs from scratch. An alternative linker is the most common workaround. Incremental linking (wild) is a long-term goal; wild says incremental "isn't yet implemented". | Rust (and C/C++) | T | survey ; https://github.com/davidlattimore/wild |
| 12 | Auto-trait leakage: `impl Trait` and `async fn` futures expose the hidden type's `Send`/`Sync`. A body edit or a private field can silently break semver (clap 3.2.x; core `ChunksMut`). "Each auto trait represents a semver compatibility hazard." | Rust | L | https://lang-team.rust-lang.org/design_notes/auto_traits.html ; https://github.com/rust-lang/rust/issues/147927 ; https://predr.ag/blog/toward-fearless-cargo-update/ |
| 13 | Module tree declared by `mod` items, separate from the file system. The 2018 edition relaxed `mod.rs`, but declarations remain. Visibility has many forms (`pub`, `pub(crate)`, `pub(super)`, `pub(in path)`). | Rust | L (historical) | **[recalled, unverified]** |
| 14 | "55% of respondents wait more than ten seconds" for an incremental rebuild. Average satisfaction is 6/10. About 20% call clean builds a significant blocker. | Rust | mixed | survey (above) |
| 15 | Major version ≥ 2 must change the module path (`/v2`) and every import. Pre-module v2+ releases become `+incompatible`. | Go | T+E | https://go.dev/ref/mod |
| 16 | Only two language visibility levels. "Not exported to the world" needed a *tooling* rule (`internal/`), not a language rule. | Go | L (gap) → T fix | https://go.dev/doc/go1.4#internalpackages |
| 17 | No generics for a decade. When they came, the implementation chose GC-shape stenciling plus dictionaries to limit compiled copies (compile time, binary size). Non-monomorphisable programs are rejected. | Go | L+E | https://go.googlesource.com/proposal/+/refs/heads/master/design/generics-implementation-dictionaries-go1.18.md |
| 18 | Two workspace concepts (`go.mod`, `go.work`). The docs advise against committing `go.work` because it can make CI test the wrong versions. | Go | T | https://go.dev/ref/mod |
| 19 | Go linker memory and speed became pain points as codebases grew ("fire drill" after releases); this led to a rewrite design (2019). | Go | T | secondhand snippet of golang.org/s/better-linker via https://techfeed.io/entries/5ebb9000a9c758015189b138 (design body not read) |
| 20 | Textual inclusion: in 2007 one Google C++ binary expanded about 4.2 MB of source into more than 8 GB at the compiler, about 2000x. Go's fan-out was about 40x. | C/C++ | L | https://go.dev/talks/2012/splash.article |
| 21 | C++20 modules impose compile ordering. Build systems need dependency scanning (P1689), external module dependencies are an open problem, and `import std` needs recent toolchains. One tracker counts 107 of 2,587 popular projects complete (about 4%, library-level measure). | C++ | L (late retrofit) + T + E | https://cmake.org/cmake/help/v4.2/_sources/manual/cmake-cxxmodules.7.rst.txt ; https://isocpp.org/blog/category/news/P180 ; https://arewemodulesyet.org/ |
| 22 | A `.swiftmodule` changes on private edits to constants, stored properties or lazy vars, so dependents rebuild in Bazel and Xcode. `.swiftinterface` is stable but requires library evolution (resilient layout). | Swift | T + L (layout) | https://forums.swift.org/t/many-private-changes-cause-swiftmodule-to-change/80271 ; https://forums.swift.org/t/update-on-module-stability-and-module-interface-files/23337 |
| 23 | Swift implicit module discovery makes builds wait while imported modules compile on demand. Scanning `.swiftinterface` parses unneeded declarations. | Swift | T | https://llvm.org/devmtg/2024-10/slides/techtalk/Chikin-Swift-Explicitly-Built-Modules.pdf ; https://forums.swift.org/t/explicit-module-builds-the-new-swift-driver-and-swiftpm/36990?page=2 |
| 24 | OCaml compilation units are `.ml`/`.mli` pairs, and the link order is set by hand. A 2020 dune thread reports that identical `.cmi` output did not stop downstream rebuilds because "new CRC digests" propagate (a question, not a confirmed design). | OCaml/dune | T | https://ocaml.org/manual/5.3/moduleexamples.html ; https://lists.dune-project.org/pipermail/dune-devel/2020-February/002549.html |
| 25 | Incremental compilation is years in the making and still not the default. Under LLVM it does not speed object emission. The new ELF linker is opt-in and has no DWARF for Zig code yet. | Zig | T | https://ziglang.org/download/0.15.1/release-notes.html ; https://ziglang.org/devlog/2026/ |
| 26 | `build.zig` must itself be compiled. Ghostty's `zig build --help` took 7.2 s in 0.14 and 1.7 s in 0.15 (measured). After the 2026 configurer/maker split, `zig build -h` went from 150 ms to 14.3 ms (measured). | Zig | T | https://mitchellh.com/writing/zig-builds-getting-faster ; https://ziglang.org/devlog/2026/ |
| 27 | No package manager by design. Dependency resolution is left to vendoring or distributions. Reproducibility and versioning then live outside the language. | Odin, Hare | E (deliberate) | https://www.gingerbill.org/article/2025/09/08/package-managers-are-evil/ ; https://harelang.org/documentation/install/packaging.html ; https://lwn.net/Articles/893445/ |
| 28 | The JS-hosted compiler was slow. A Go port gave 9–13.5x on `tsc` (measured), for example VS Code 1.505M LOC from 77.8 s to 7.5 s, editor load from 9.6 to 1.2 s, and about half the memory. | TypeScript | T (implementation language) | https://devblogs.microsoft.com/typescript/typescript-native-port/ |
| 29 | Remote caching is safe only if the build is hermetic. Untracked env vars (`$PATH`) and tools outside the workspace break hits or give wrong results. | Bazel | T | https://bazel.build/remote/caching |
| 30 | Content addressing per definition removes "builds" in Unison but requires a codebase database instead of text files. The claims of no builds and no conflicts are vendor claims. | Unison | L+T | https://www.unison-lang.org/docs/the-big-idea/ |
| 31 | The very fast (250K LOC/s) compiler is a closed beta. Its numbers are all secondhand claims. | Jai | — | https://github-wiki-see.page/m/Jai-Community/Jai-Community-Library/wiki/Overview ; https://en.wikipedia.org/wiki/Jai_(programming_language) |
| 32 | Buk: a 50K-line cold build takes 23.55 s (target 8 s). A daemon private edit takes 10.66 s (target 1 s), of which 5.6 s is MIR and 2.35 s front end. Parallel dispatch buys nothing on the edit because "the remaining whole-program MIR/HIR work is serial or conservative". The host heap grows 27% over 50 cycles. A 50K-line edit allocates 25 GB. | Buk | L (inferred public facts, whole-program instantiation) + T (.NET, retention) | `F:\Buk\roadmap\assessments\perf-parallel-001\gate.md` |

### 1.1 Separating causes for Rust (research question 1)

- **Language-design causes:**
  - the crate as the single unit of coherence, macro expansion and compilation (#1, #4, #6);
  - monomorphization semantics at crate boundaries (#8);
  - auto-trait leakage (#12);
  - item-level `mod` declarations (#13);
  - intra-crate module cycles, which make a crate one strongly connected component and limit how
    far the front end can be split (Anderson's `storage` ↔ `network` example, #1).
- **Compiler/tooling causes:**
  - a serial front end (#2);
  - imprecise incremental dependency tracking that skips name resolution (fast-builds roadmap);
  - no relink-only path (#3);
  - no check/build cache sharing (#9);
  - the debuginfo default (#10);
  - external, non-incremental linkers (#11).
  The working group itself says "Trait resolution and type checking dominate compile time"
  (roadmap). The December 2025 status post reports mean wall-time gains of only about 3% per
  period (https://nnethercote.github.io/2025/12/05/how-to-speed-up-the-rust-compiler-in-december-2025.html):
  micro-optimisation of a mature compiler is near its limit. The remaining wins are structural.
- **Ecosystem/historical causes:**
  - features as a de-facto configuration language (#5);
  - `syn`-heavy proc-macro culture;
  - deep dependency trees ("Reducing dependencies and their features" is the top workaround in the
    survey).
- **The backend is not the dominant debug cost.** Cranelift beats LLVM by 5% (no debuginfo) and 12%
  (`line-tables-only`) end to end on an incremental Zed build (measured, Feb 2026), and by 10–15% on
  average per crate (https://goals.rust-lang.org/2026/improve-cg_clif-performance.html). In Rust's
  architecture, codegen-backend speed alone is a 5–15% lever, not 5x. Zig's own backend gives about 5x
  on debug compilation (https://ziglang.org/download/0.15.1/release-notes.html) because Zig's front
  end is comparatively cheap and LLVM dominated. Whether a fast backend pays depends on the front
  end. **For Buk today, LLVM is 4.65 s of 23.55 s cold; MIR (9.5 s) is the bigger cost.**

### 1.2 Why Go builds fast (research question 2)

From the 2012 design talk (https://go.dev/talks/2012/splash.article):

1. Unused imports are compile errors, so the graph has no extraneous edges.
2. Each import opens exactly one file, with export data at its start; the compiler can stop reading
   early.
3. No import cycles.
4. Adding an exported name cannot break a client.
5. "Dependency hygiene trumps code reuse."

Later additions:

- Go 1.10 made staleness "purely based on the content of source files, specified build flags, and
  metadata", added a content-keyed build cache and cached test results (https://go.dev/doc/go1.10).
- MVS replaces SAT solving with a linear-time graph walk that has a unique minimal answer and
  reproducibility "without lock files" (https://research.swtch.com/vgo-mvs).
- Integrity comes from `go.sum` plus a transparent-log checksum database
  (https://go.googlesource.com/proposal/+/refs/heads/master/design/25530-sumdb.md).
- Before modules (Go 1.11), GOPATH had no versions, and vendoring plus third-party tools (godep,
  glide, dep) filled the gap **[recalled, unverified]**. Today `go mod vendor` is optional
  (https://go.dev/ref/mod).

### 1.3 Ranked architectural levers for compiler speed (research question 5)

| # | Lever | Evidence | Zaken |
|---|---|---|---|
| 1 | Signature-local checking; no inference of facts across interface units | Swift private-layout rebuilds (#22); Rust auto-trait leakage (#12); Buk 10.7 s private edit (#32) | §4.1 |
| 2 | Acyclic interface units with explicit summaries | Go: one export-data read per import, no cycles; Carbon: parallelism bounded by API closure | §2.2, §2.10 |
| 3 | Native, data-oriented implementation | TS-Go 9–13.5x (measured); esbuild | §3.6 |
| 4 | Declaration-level incremental granularity with early cutoff | Zig 63 ms reanalysis at 500K LOC; salsa cutoff and durability | §3.1 |
| 5 | Function-parallel front end | Parallel rustc up to 50% even inside the crate barrier | §3.2 |
| 6 | Fast debug backend, *when the front end is cheap* | Zig about 5x; cg_clif only 5–15% in rustc; TPDE 8–24x | §3.3 |
| 7 | Incremental or patching link | Zig 244 ms rebuilds; mold about 10x lld on cold links | §3.4 |
| 8 | Content-keyed cache shared by every command | Go 1.10; Rust check/build split (#9) | §3.5 |
| 9 | Monomorphization containment | Go GC-shape dictionaries; matklad's quadratic instances | §4.2 |
| 10 | Sandboxed, memoised comptime instead of compiled plugins | Proc-macro pipeline stalls; Zig configurer 90% faster | §4.3 |

### 1.4 Zig (research question 3)

- **Build system in the language.** `build.zig` is ordinary Zig that builds a DAG of steps, and
  `.zig-cache` is disposable (https://ziglang.org/learn/build-system/). In 2026 the build logic was
  split into a small *configurer* process whose serialized graph is cached, and a release-built
  *maker* that executes it. `zig build -h` dropped 90% (measured, https://ziglang.org/devlog/2026/).
- **Package manager.**
  - `build.zig.zon` has `name`, `fingerprint`, `version`, `dependencies` (`url`+`hash` or `path`,
    optional `lazy`) and `paths`.
  - The hash "is the source of truth"; the URL is just a mirror.
  - Lazy dependencies are fetched only when used.
  - Source: https://raw.githubusercontent.com/ziglang/zig/master/doc/build.zig.zon.md.
  - The 0.14 hash format embeds name, version, fingerprint id and unpacked size, so tools could do
    version selection without fetching. That tooling "is not yet implemented"
    (https://ziglang.org/download/0.14.0/release-notes.html).
- **Incremental compilation.**
  - 0.14: a 500K-line codebase took 14 s for an error-only check, then 63 ms to reanalyse after an
    edit with `--watch -fincremental` (measured, 0.14 notes).
  - 0.15: incremental is reliable only with `-fno-emit-bin`. Semantic analysis, codegen and linking
    run in parallel, with "upwards of 50%" wall gains (measured).
  - 2026: incremental works with LLVM (it saves front-end time only). The new ELF linker (opt-in)
    gives rebuilds of the Zig compiler of 244–288 ms after a 36 s first build, and about 30 ms for a
    Tetris clone (measured, https://ziglang.org/devlog/2026/). It has no DWARF for Zig code yet.
- **Data-oriented design.** The 2021 AST rework uses 5-byte tokens in struct-of-arrays form
  (https://git.jakstys.lt/motiejus/zig/src/commit/4dca99d3f6b732c415d270f0c97def144ed6d3b7). Its
  measured memory effect is modest (std AST 93.9 → 88.5 MiB). The talk's overall speedup is
  **[recalled, unverified]**.

### 1.5 Others (research question 4), short

- **OCaml.** The `.mli` file is an explicit interface, compiled to `.cmi`. Dependents need only the
  `.cmi`, so implementation edits never re-typecheck dependents (manual, above). Cutoff depends on
  `.cmi` digest stability (row 24).
- **Swift and C++20 modules** (rows 21–23). Lessons: the artifact dependents read must contain
  *only* what they consume, with layout as a separate channel; and a module system retrofitted onto
  textual inclusion needs scanning before ordering, so ecosystems adopt it slowly.
- **Carbon.**
  - Package = distribution unit and root namespace. Library = "basic unit of dependency" with exactly
    one API file and any number of `impl` files.
  - Impl files cannot import each other. "Parallelization of compilation is then limited by how large
    that transitive closure is" (https://docs.carbon-lang.dev/docs/design/code_and_name_organization/).
  - The opened page states only "A library must never import itself", not a general no-cycle rule.
  - The toolchain stores data in vectors indexed by 32-bit handles, which "minimizes memory
    allocation overhead and enables better read caching" (https://docs.carbon-lang.dev/toolchain/docs/).
  - No official throughput target appeared on the pages I opened.
- **Jai, Hare, Unison, Bazel:** rows 27–31. Jai's numbers are an aspiration, not evidence.
- **Odin.** A package is a directory, with one package per directory. Imports use paths and
  collections (`core:`). Declarations are public by default, with `@(private)` and
  `@(private="file")`. Subdirectories do not imply a dependency
  (https://odin-lang.org/docs/overview/#packages). The page portion I read did not state the
  no-cycle rule.
- **D.** Modules, no preprocessor and a fast dmd backend; secondhand only
  (https://lists.puremagic.com/pipermail/digitalmars-d/2012-June/135286.html).
- **Linkers.**
  - mold "owes its speed to pervasive parallelism and to efficient data structures and algorithms".
    Its README table (measured by the author) has Chromium debug at 16.64 s (lld), 3.98 s (wild) and
    1.65 s (mold) on a Threadripper 7980X (https://github.com/rui314/mold).
  - The page cites an ASPLOS 2027 paper (arXiv 2608.23228) that I did not open.
- **Fast backends.**
  - TPDE compiles LLVM IR 8–24x faster than LLVM -O0 on SPECint 2017 (measured, paper abstract
    https://arxiv.org/abs/2505.22610), with run-time performance claimed "on-par".
  - Cranelift in rustc: §1.1.
- **TypeScript in Go.**
  - Row 28. Reasons from the team: Go's control of memory layout and allocation, structural
    similarity that permits a *port* (not a rewrite), and GC that is irrelevant for batch compiles
    (https://github.com/microsoft/typescript-go/discussions/411).
  - The split of "~3x native, ~3x parallelism" is a commenter's recollection, i.e. a **claim**.
- **esbuild.** Native code, shared-memory parallelism (parsing and codegen fully parallel, linking
  mostly serial), only three AST passes, and cache-friendly compact data. The three.js benchmark gives
  0.39 s against 14.9–41.2 s for the others (measured by the author, https://esbuild.github.io/faq/).
- **Not researched this session:** Nim, Roc, sccache, TCC and Buck2. No design argument here
  depends on them.

---

## 2. Recommended Zaken module, package and build design

### 2.1 Design principles (each traceable to §1)

| Principle | Root problem it addresses |
|---|---|
| P1. Each concern gets its own unit, at the right size. Separate the compilation/interface unit (module), the version/coherence/distribution unit (package) and the invalidation unit (declaration). | #1, #4, #6, #8 |
| P2. No cycles between interface units; cycles allowed only inside one. | #1, Go splash, Carbon closure argument |
| P3. A dependent sees only the declared interface. Body edits cannot change it. | #3, #12, #22, #32 |
| P4. Configuration never forks a library's interface. | #5, #17 |
| P5. Every build input is declared and content-hashed: no ambient environment, no unsandboxed code. | #7, #29 |
| P6. One cache serves check, build, test, IDE and CLI. | #9 |
| P7. Prefer one concept with a default over two concepts. | #13, #18 |

### 2.2 Module: a directory

**Decision: a module is a directory of `.zk` files. All files in it share one namespace. A module
is the unit of import, visibility, interface and compilation. A file is only an organisational unit
inside the module.**

There are three candidates:

| Option | Precedent | Merit | Cost |
|---|---|---|---|
| A. File = module (Buk today) | Buk, Python, Zig `@import` | Fine-grained; the file is self-describing | Many tiny interfaces. Cross-file helper sharing needs `internal` or cycles. Buk allows intra-package cycles, so a whole package is one SCC for checking. Lots of imports between sibling files. |
| B. Directory = module | Go, Odin | Files split freely with no import lines between them. The interface unit is coarse enough to amortise interface reading, and fine enough for parallelism. No `mod` declarations. | A large directory is one interface unit; mitigated by declaration-level incrementality inside it. |
| C. One API file per library (Carbon) | Carbon, OCaml `.mli` | Explicit interface, which is the best for early cutoff | Writing interfaces twice. Carbon pairs this with separate impl files. |

B wins for Zaken when it is combined with C's *effect* (an explicit interface) produced
mechanically. The interface is extracted from `pub` declarations, which must be **signature-complete**
(§4.1), so nobody writes a second file. This gives OCaml/Carbon-quality cutoff without the
duplication.

**Cycle rules:**

- Imports between modules must form a DAG; the compiler rejects cycles, as Go does.
- Inside a module, declarations may refer to each other in any order and cyclically.
- Order independence inside a module is cheap because the module's declarations are indexed
  before any body is checked.
- The rationale is P2. A cycle between interface units forces them to be checked together, which
  destroys separate compilation and parallelism (Carbon: parallelism is "limited by how large that
  transitive closure is"; Go: cycles "slow incremental builds"; Anderson: intra-crate cycles create
  monoliths).
- Allowing cycles *within* a module gives the escape hatch: if two things are mutually dependent,
  they belong in one directory.

**Rules within a module:**

- Every file in a module directory belongs to it. There is no per-file module header (Odin requires
  `package x` lines, which carry no information when directory = module).
- Subdirectories are separate modules. Nesting implies nothing about dependency (Odin).
- Target-specific files use a suffix: `socket.linux.zk`, `socket.windows.zk`,
  `socket.posix.zk` (§2.8).
- Test files `*_test.zk` belong to the module but are compiled only for `zaken test`. They see
  module-private names. External black-box tests live in a sibling `tests/` module.

### 2.3 Namespaces and imports

- **The namespace is the module path.** A module is addressed as
  `<package-alias>/<relative directory path>`, for example `std/io`, `json/decode` or
  `app/server/http`. In code, an import binds the last path segment (or an explicit alias) as a
  qualifier.
- **Imports are per file**, so each file is self-describing for tools and readers, and unused
  imports are errors (Go). Example:

```zaken-draft
import std/io
import std/collections { HashMap, Vec }   // named items, brought in unqualified
import json/decode as jd                  // alias
```

- **No wildcards and no re-exports** (kept from Buk). A re-export creates a second name for one
  entity, and interface hashes would then depend on other modules' interfaces transitively. Facades
  are written as thin `pub fn` wrappers or `pub type X = other.X` aliases. An alias is a declared
  interface entry with its own hash.
- **No `mod` declarations and no path attributes.** The file system is the module tree (avoids #13).
- **Within-package imports** use the package's own name (`app/server/http`). There are no relative
  `../` imports, so moving a file never changes the meaning of an import.

### 2.4 Visibility: two keywords and one directory rule

| Level | Spelling | Who sees it |
|---|---|---|
| Module-private | (default) | All files of the same module |
| Public | `pub` | Any module that may import this module |
| Package-internal | a module under an `internal/` directory | Modules within the parent tree of `internal/`; Go 1.4 rule, enforced by the compiler, not a tool |

Excluded:

- **File-private.** Odin has it. A directory module makes it unnecessary, and it adds a third keyword.
- **Rust-style `pub(crate)`, `pub(super)` and `pub(in path)`.** The `internal/` directory rule
  expresses "shared inside my package, not exported" structurally. That keeps one keyword (`pub`),
  and visibility stays readable from the path alone.

Why not Buk's `internal` keyword (package-wide)? With directory modules, the usual need ("helper used
by several modules of my package") becomes "put the helper in `internal/helpers`". That module has a
real interface, early cutoff and DAG position. A keyword would create a second, hidden interface per
module (its package-internal surface) with its own invalidation channel. Buk already runs more than
ten identity channels (`F:\Buk\compiler\incremental-compilation.md`). Zaken should not.

### 2.5 Packages, libraries, applications and workspaces as one concept

**Decision: a package is a directory tree with a `zaken.toml`. It is the unit of naming, versioning,
coherence and distribution.** Libraries, applications and workspaces are not separate kinds:

- A package whose root module has `pub fn main` *also* produces an executable. Every directory
  `cmd/<name>/` with a `main` produces an executable `<name>`. One package can be library and
  applications at once. There are no `[lib]`/`[[bin]]` sections.
- **A workspace is just the root package.** A monorepo root has a `zaken.toml` that lists local
  member packages as `path` dependencies (or with `members = ["libs/*", "services/*"]`). Exactly one
  `zaken.lock` sits at the outermost root. Building from any member directory walks up to the
  outermost manifest that includes it, the way Go finds `go.work`, but there is no second file type.
  This avoids Go's `go.mod`/`go.work` split (#18) and Cargo's `[workspace]` special case.

**Coherence is per package, not per module.** If Zaken has protocol/trait implementations, the
orphan rule is "the impl lives in the package of the type or of the protocol". Splitting a package
into many modules then costs nothing for coherence (avoids #4), while packages keep global
uniqueness of impls.

Example tree:

```
acme/                         # root package (also the workspace)
├── zaken.toml
├── zaken.lock
├── cmd/
│   ├── acme-server/main.zk   # executable "acme-server"
│   └── acme-cli/main.zk      # executable "acme-cli"
├── server/                   # module acme/server
│   ├── server.zk
│   ├── routing.zk
│   ├── routing_test.zk
│   └── http/                 # module acme/server/http
│       ├── request.zk
│       ├── socket.linux.zk
│       └── socket.windows.zk
├── internal/
│   └── pool/                 # module acme/internal/pool (importable only under acme/)
│       └── pool.zk
├── libs/
│   └── wire/                 # member package "wire" (own manifest, own version)
│       ├── zaken.toml
│       └── codec/codec.zk    # module wire/codec
└── tests/
    └── e2e/e2e_test.zk       # black-box tests, module acme/tests/e2e
```

### 2.6 Manifest: `zaken.toml`, minimal

```toml
[package]
name    = "acme"              # import root; globally unique when published (e.g. "acme" or "github.com/acme/acme")
version = "1.4.0"
zaken   = "2027.1"            # language edition / minimum toolchain; changes semantics only at edition boundaries

[dependencies]
json   = { url = "https://pkgs.zaken.dev/json", version = "2.3.1" }   # minimum version (MVS)
json1  = { url = "https://pkgs.zaken.dev/json", version = "1.9.0" }   # second major, separate alias
wire   = { path = "libs/wire" }                                       # local member, no version
sqlite = { url = "https://pkgs.zaken.dev/sqlite", version = "0.8.0", lazy = true }

[options]                     # typed, root-owned build options (replaces features; §2.8)
log_level = { type = "enum", values = ["off", "error", "info", "debug"], default = "info" }

[native]                      # declarative native inputs (replaces most build scripts; §2.9)
c_sources = ["native/*.c"]
link      = ["sqlite3"]       # system library, recorded in the lock as an observed input
embed     = ["assets/**"]     # files available to comptime `embed`
```

That is the whole format: `package`, `dependencies`, `options`, `native` and optionally `members`.
There is no `[features]`, `[build-dependencies]`, `[dev-dependencies]`, `[profile.*]` sprawl, or
`[target.cfg(...)]` dependency tables:

- Test-only dependencies are ordinary dependencies, reachable only from `*_test.zk`. Laziness means
  they are not fetched for non-test builds.
- Profiles are three fixed modes (`debug`, `release`, `release-small`), each with a tiny fixed set of
  overrides allowed only in the root.

### 2.7 Dependency resolution, lock and integrity

- **Resolution: MVS.**
  - Each package declares *minimum* versions, and the build uses, for each (package, major), the
    maximum of the minimums reachable from the root.
  - The algorithm is linear, gives one unique answer, and upgrades only when a developer asks
    (https://research.swtch.com/vgo-mvs).
  - `replace` and `exclude` exist only in the root manifest, as in Go.
- **Majors are separate packages, named by alias.** Two majors of one package may coexist under
  different aliases (`json`, `json1`). The import path uses the alias (`import json/decode`), so a
  major upgrade changes one manifest line, not every import (avoids #15). The registry enforces that a
  semver-minor release does not change the *declared* interface incompatibly, using the interface
  file (§2.10). This is feasible precisely because interfaces are declared and canonical (contrast
  #12).
- **Lock: `zaken.lock`.** For every resolved package it records the version, a **content hash of the
  package source tree** (Zig's "hash is the source of truth"; the URL is a mirror) and the hash of
  each `[native]` observed input. MVS makes versions reproducible without a lock, so the lock exists
  for *integrity and offline builds*. It is committed for every package; libraries' locks are ignored
  when they are dependencies.
- **Integrity.**
  - The default registry runs a transparent checksum log, as in Go's sumdb
    (https://go.googlesource.com/proposal/+/refs/heads/master/design/25530-sumdb.md).
  - Private mirrors are supported.
  - Builds are `--locked` by default in CI mode, and a hash mismatch is a hard error.
- **Vendoring.** `zaken vendor` copies sources into `vendor/` keyed by hash. Odin/Hare users who want
  "no package manager" can depend only on `path` and vendored packages; the tool does not force a
  registry.

### 2.8 Build configuration without feature hell

Cargo features fail because (a) they are unified by union across the graph, (b) they can change
public APIs, and (c) they are the only configuration channel (#5). Zaken has three mechanisms, none
of which unify:

1. **Target file sets.** The suffix is the condition. `foo.linux.zk`, `foo.windows.zk`,
   `foo.posix.zk` and `foo.x86_64.zk` are included only for matching targets. The rule is that **the
   module's `pub` interface must be identical across all targets the package supports**. The checker
   verifies this by computing the interface for each declared target. Platform-specific APIs go into
   platform-named modules (`std/os/linux`).
2. **Root-owned typed options.**
   - A package declares options with types and defaults.
   - **Only the root package may set them** (CLI `-Dlog_level=debug` or the root manifest's
     `[dependencies.json.options]`). Libraries cannot set their dependencies' options, so there is
     nothing to unify; conflicting requests are impossible by construction.
   - Code reads an option as a comptime constant (`option.log_level`).
   - **Language rule: an option may not influence any `pub` signature or type layout.** The interface
     extractor rejects a `pub` item whose shape depends on an option. Options therefore change only
     bodies, so a dependent never re-checks because of a dependency's option; only codegen of that
     package changes.
   - Each option assignment is part of that package's codegen key.
3. **Optional functionality = separate package or module.** "JSON with derive" is `json` plus
   `json-derive`. "Library with async support" is `lib` plus a `lib/async` module that imports the
   async runtime only there. Lazy dependencies (Zig) mean unused optional packages are never fetched,
   and module-level granularity means they are never compiled.

**Deliberately excluded:** feature flags, `cfg` attributes on arbitrary items, conditional
dependencies by feature, and `no_std` features. Freestanding versus hosted is a *target* property:
`std/core` modules are available everywhere, and `std/os` only on hosted targets.

### 2.9 Build scripts: declarative first, then sandboxed and in-language

- **Default: no build script.** `[native]` covers C sources, system libs, embeds, and generated
  bindings via `zaken bindgen` (an invocation recorded in the lock).
- **Escape hatch: `build.zk`.** It is written in Zaken, runs in the **comptime interpreter** (not a
  compiled host binary), and follows Zig's configurer pattern: it *returns a declarative graph* of
  steps (run tool X on inputs Y producing outputs Z). The graph is serialized and cached by the hash
  of `build.zk` plus its declared inputs (https://ziglang.org/devlog/2026/ shows this cuts
  `zig build` startup by 90%).
- **Sandbox rules:**
  - no network;
  - file reads only of declared inputs inside the package tree;
  - writes only to its output directory;
  - external tools only if declared in the manifest, and the tool's binary hash is recorded in the
    lock.
  This is what Bazel needs for safe caching (#29) and what Rust still lacks (#7).
- **Dependency build scripts** run under the same sandbox. A package with a `build.zk` is flagged in
  `zaken tree` and in the registry.

### 2.10 Interface files: `.zki`

Each module compiles to a **`.zki`** (interface) plus per-function object products. The `.zki` is
canonical (sorted, no spans/comments/paths/timestamps; Buk's `.bki` already does this) and has
**separately hashed sections**:

| Section | Contents | Who depends on its hash |
|---|---|---|
| `api` | `pub` names; full signatures including declared effects, failure sets, borrow summaries and execution class; protocol requirements and impls; constants' values; doc-free | Type-checking of every importing module |
| `layout` | Size, alignment and field offsets of `pub` value types whose fields are private, plus enum tags | Codegen of importing modules only (they re-emit but do not re-check). This splits Swift's problem (#22) into the right channel. |
| `inline` | Bodies of `pub` generic functions and of functions marked `inline`, as a typed IR | Instantiation and codegen of importers that *use* those items (per-item hashes, not per-section) |
| `comptime` | Bodies of `pub` comptime-callable functions | Comptime evaluations in importers that call them (per-item hashes) |
| `tooling` | Doc comments, source spans, parameter names for IDE | IDE only; never a build input |

**How it gives early cutoff:** a module is re-checked only if the `api` hash of something it imports
changes, and the hash is **per imported item**, not per module (Zig and salsa granularity), so
touching an unrelated `pub fn` does not re-check an importer that does not name it. A body edit to a
non-generic, non-inline function changes no section, so dependents do nothing; only the object for
that function and the link step rerun.

**How it gives parallelism:**

- A module's `api` section can be produced **from signatures alone**, before any body is checked,
  because `pub` signatures are complete (§4.1).
- Interface extraction is a fast pass over the whole graph (parse plus signature resolution). After
  it, **every function body in the program can be checked in parallel**. The module DAG constrains
  only the cheap signature pass.
- Rust's crate-serial front end and Carbon's transitive-closure limit apply only to signature
  resolution, not to body checking.

### 2.11 Monorepo support

- One root manifest, one lock, one cache (§2.5).
- `zaken build ./...`, `zaken test ./services/...` and `zaken affected --since <rev>` use the module
  DAG and `api` hashes to list the modules whose results can change.
- The content-keyed cache makes branch switches cheap (Go 1.10: "switching between different copies
  of source code").
- An optional remote cache (§3.5) works because inputs are hermetic (§2.9).

### 2.12 LSP and IDE integration

- **The LSP is the compiler daemon**, the same process, query engine and cache (avoids #9's split and
  rust-analyzer/Cargo blocking).
- The parser is error-tolerant, with lossless green trees in the Roslyn style: immutable, width-only
  nodes, reused across edits with about O(log n) rebuilt
  (https://ericlippert.com/2012/06/08/red-green-trees/). Absolute positions live in a façade, so a
  newline edit does not invalidate semantic queries (salsa early cutoff on position-free trees:
  https://rust-analyzer.github.io/blog/2023/07/24/durable-incrementality.html).
- **Durability levels.** Std and registry dependencies are "durable", workspace files "volatile". An
  edit never revalidates the std subgraph; rust-analyzer measured about 300 ms of std rechecking per
  edit before this (same post).
- Diagnostics for the edited function come first; whole-module diagnostics stream after.

### 2.13 Deliberately excluded, and why

| Excluded | Reason |
|---|---|
| Cargo-style features | Union unification, API forking, duplicate builds (#5) |
| Proc-macro crates / compiled host plugins | Pipeline stalls, no caching, unsandboxed (#6, #7). Replaced by sandboxed comptime with reflection (§4.3). |
| Arbitrary `build.rs` | Unsandboxed, uncacheable (#7, #29) |
| Import cycles, wildcards, re-exports, `mod` declarations, extra visibility levels | §2.2–2.4 |
| Major version in import paths | Import churn (#15) |
| SAT-based version solving, `^`/`~` ranges | MVS gives unique minimal answers in linear time |
| Separate workspace file type | One concept: the root package (#18) |
| Inferred cross-module public facts | Body edits would change interfaces (#12, #22, #32); see §4.1 |
| Textual inclusion, preprocessor | 2000x fan-out (#20) |
| Global "cfg" on items | Interface must be target-invariant; use file sets |

---

## 3. Build-speed architecture for Zaken

### 3.1 Invalidation model

There are two levels. Both are keyed by content hashes, never mtimes (Go 1.10). Mtimes are only a
fast-path hint for "probably unchanged; re-hash if suspicious".

**Level 1, module/package (CLI and cache, cheap and coarse):**

- Key of a module's check product = H(compiler id, edition, target, module source token-hashes,
  per-item `api` hashes of the imported items actually referenced).
- Key of a function's object = H(compiler id, target, mode, function's typed-IR hash, `layout` hashes
  of types it touches, `inline` hashes of the generic/inline items it instantiates, option values it
  reads).
- Early cutoff: if a re-checked module's `api` section hashes equal the old ones, nothing downstream
  re-checks.

**Level 2, declaration queries (daemon and LSP):**

- A salsa/rustc-style red-green query graph (https://rustc-dev-guide.rust-lang.org/queries/incremental-compilation.html)
  whose **unit is the declaration**: parse(file) → item-tree(module) → signature(item) → body-check(fn)
  → lower(fn) → codegen(fn).
- Inputs are file contents (durable or volatile). Positions are excluded from semantic queries.
- Unlike rustc's incremental system, which the 2026 roadmap says "covers HIR and later phases but not
  earlier work like name resolution", **name resolution is a per-item query**.

**What is deliberately not tracked:** dependency edges from a body to *other bodies*. A body may
depend only on signatures, `layout`, `inline` and `comptime` items, which are all interface sections.
This is the property that makes a body edit O(1 function) (§4.1). Buk's GT5 shows the cost of not
having it: one private edit triggers 3.0 s of MIR instantiation, 2.1 s of MIR lowering, and 1.3 s of
binding against 4,215 replayed bodies.

### 3.2 Parallelism plan per stage

| Stage | Unit | Parallelism | Notes |
|---|---|---|---|
| Read + hash | file | all files | memory-mapped; hash tokens, not bytes, for cutoff on whitespace |
| Lex + parse | file | all files | data-oriented token/node arrays (Zig, Carbon) |
| Item index + imports | module | all modules | builds the module DAG; rejects cycles |
| Signature resolution | item, in module-DAG waves | wide within a wave | the only DAG-ordered stage; cheap because signatures are complete |
| Interface emission (`.zki`) | module | parallel | before any body is checked, so dependents can start early (Rust's "pipelining", made total) |
| Body check (types, borrows, effects against declared summaries) | function | all functions in the program | needs only signatures; the main parallel win (Rust's parallel front end gives up to 50%; ours avoids the crate barrier) |
| Comptime evaluation | call site | parallel, memoised by input hash | fuel-limited (§4.3) |
| Generic instantiation | (generic item hash, type args) | parallel, deduplicated program-wide | §4.2 |
| Lowering + debug codegen | function | all functions | fast backend, one object section per function |
| Release codegen | partition (call-graph-clustered) | per partition, LLVM | stable partitioning so an edit re-emits about 1 partition (Buk GT5 already achieves "1 of 128") |
| Link | program | parallel linker | mold-class for cold; incremental or patching for debug edits |

### 3.3 Debug versus release backends

- **Debug: a native fast backend owned by the compiler.**
  - Single-pass instruction selection and register allocation (TPDE-class: 8–24x faster than LLVM
    -O0 on SPECint, measured).
  - Per-function machine code with fixups, x86-64 and AArch64 first.
  - Line tables by default, full DWARF/PDB on request (row 10: full debuginfo costs 2–30%).
  - Zig's experience: the self-hosted debug backend gave about 5x over LLVM (measured) and passes
    *more* behavior tests than its LLVM backend.
- **Release: LLVM**, per stable partition, optional ThinLTO. Release speed is a secondary target.
- **Why the fast backend is a priority for Zaken and not for Rust:** Rust gets only 5–15% from
  Cranelift because its front end dominates. Zaken's front end is designed (§3.2, §4) to be cheap, so
  LLVM becomes the dominant debug cost, as in Zig. Buk already spends 4.65 s of 23.55 s in LLVM at 50K
  LOC, and that share will grow as MIR is fixed.
- **Parity rule:** both backends consume the same verified IR. Differential tests (debug vs release
  output) run in the benchmark suite (§3.7).

### 3.4 Linking

- **Cold builds:** ship or embed a parallel linker. mold or wild-class results: Chromium debug 1.65 s
  (mold) vs 16.64 s (lld) on the author's Threadripper (measured, mold README).
- **Debug edit loop:** the daemon keeps the linked image layout. A function edit patches the code in
  place (Zig-style in-place binary patching; Zig's new ELF linker rebuilds the Zig compiler in about
  250 ms, measured), padding function slots and using a GOT/trampoline for size changes. Hot reload
  into a running process is an *optional* later feature.
- **Avoid m×n link fan-out** (matklad): one test binary per package.

### 3.5 Caching

- **Local cache:** content-addressed store `~/.cache/zaken/` holding `.zki`, per-function objects,
  comptime results and instantiations. The keys are those of §3.1. It is shared by `check`, `build`,
  `test`, `run`, the daemon and the LSP (P6).
- Garbage collection by LRU with a size cap. Cargo is only now adding `target` GC, per the survey.
- **Std ships precompiled:** `.zki` plus debug and release objects for tier-1 targets. Importing std
  costs reading the interfaces, not compiling.
- **Remote cache (optional):** the same keys, Bazel's action-cache/CAS protocol shape. It is safe
  because all inputs, including tool hashes, are declared (§2.9).
- **Determinism:** identical inputs give bit-identical `.zki` and objects. Equal output hashes enable
  cutoff and remote-cache hits. A CI check rebuilds twice and compares.

### 3.6 Compiler daemon: yes, but never required

- `zaken` (CLI) works standalone from the on-disk cache. The **daemon** (`zaken watch`, the LSP) adds
  in-memory query state for the sub-100 ms loop.
- Correctness rule: CLI and daemon must produce identical outputs for identical inputs (Buk's
  "warm and clean answers must match").
- The daemon must hold a bounded heap. Buk's .NET host grows 27% over 50 edit cycles and restarts
  above 4 GiB (gate.md), so memory is a gated target (§3.7).

**Implementation language.** Use an AOT-compiled language with value types and explicit layout
control (Zaken eventually; Rust/Zig/C++ for bootstrap), data-oriented IR (struct-of-arrays, 32-bit
indices, interned names) and arenas per query lifetime. Evidence: TS-Go's about 10x (measured);
esbuild's reasons (native, parallel, three passes, compact data); and Buk's 25 GB allocated for one
50K-line edit, which is a data-layout problem as much as an algorithmic one.

### 3.7 Measurable targets

The reference machine is an 8-core/16-thread desktop of the Ryzen 7 9800X3D class (Buk's gate
machine), with a warm OS file cache and std precompiled. LOC means non-blank, non-comment Zaken
lines.

| # | Metric | Target (p50; p95 where given) | Justification |
|---|---|---|---|
| T1 | Front end (parse → body check incl. borrow/effect checks), single core | ≥ 50K LOC/s/core | Zig error-only check of 500K LOC in 14 s is about 36K LOC/s, with comptime and without assuming full parallelism (measured, 0.14). The `do` compiler, a Carbon-inspired project, aims at 1 µs/line for semantic analysis, about 1M LOC/s (a **goal**, not Carbon's). Zaken adds borrow checking, so 50K/s/core is ambitious but below these. |
| T2 | Front end, 8 cores | ≥ 300K LOC/s (≥ 6x scaling) | Body checks are function-parallel (§3.2). TS-Go checks VS Code's 1.505M LOC in 7.5 s, about 200K LOC/s on an unspecified machine (measured) in a GC'd implementation. |
| T3 | `zaken check` cold, 100K LOC + precompiled std | ≤ 0.5 s | T2 plus I/O and interface load |
| T4 | Cold debug build to runnable binary, 100K LOC | ≤ 2.0 s (stretch 1.0 s) | Front end 0.33 s (T2). Debug codegen: Buk's LLVM is about 4.6 s per 50K LOC, so about 9 s at 100K; a TPDE-class backend at 8–24x gives about 0.4–1.2 s. Link about 0.1–0.3 s for a binary of this size (mold release-mode rows: 0.08–0.2 s for 0.15–0.24 GiB outputs, measured). Today Buk takes 23.55 s at 50K LOC. |
| T5 | Cold release build, 100K LOC | ≤ 30 s | LLVM-bound; per-partition parallel |
| T6 | No-op build (nothing changed), 100K LOC, CLI | ≤ 50 ms; daemon ≤ 10 ms | Content-hash check with mtime fast path. Buk's host no-op is 178 ms against a 30 ms target. |
| T7 | Edit one private function body → runnable binary, daemon, 100K LOC | ≤ 100 ms p50, ≤ 250 ms p95 | Zig compiler rebuilds at 228–288 ms and a Tetris clone at about 30 ms (measured, new linker). Zaken's rule that bodies depend only on interfaces makes the work O(1 function). Buk today: 10.66 s at 50K. |
| T8 | Same edit, CLI without daemon | ≤ 1.0 s at 100K | Cache load plus one function plus relink |
| T9 | Edit a `pub` signature used by k modules | ≤ 0.3 s + 20 ms·k (daemon) | Re-check is item-granular (§2.10) |
| T10 | 1M LOC program: one-function edit (daemon) | ≤ 300 ms p50 | Scale independence is the point of O(1) invalidation |
| T11 | LSP: diagnostics for the edited function after a keystroke | ≤ 100 ms p95 | 87% of Rust users read errors inline; a third call waiting for them a blocker (survey) |
| T12 | LSP: completion / hover / go-to-definition | ≤ 50 / 30 / 20 ms p95 | Interactive thresholds **[recalled, unverified]** |
| T13 | LSP: cold project open to first diagnostics, 100K LOC | ≤ 1.5 s | TS-Go opens VS Code (1.5M LOC) in about 1.2 s (measured) |
| T14 | Std import overhead | ≤ 20 ms per build | Precompiled `.zki`; durable inputs |
| T15 | Daemon memory: resident at 100K LOC; growth over 100 edit cycles | ≤ 1 GiB; ≤ 5% after cycle 10 | Buk's R125 criterion, missed today (+27%) |
| T16 | Deterministic work per edit (functions re-checked, re-emitted, bytes relinked) | exact, golden per scenario | Buk's `mirWork` approach: wall time is noisy, work counters are exact gates |

Targets are **gates from the first compiler commit**. The rule is CI-free (Buk has no CI): the
benchmark runs as a harness profile before landing a compiler change, and a wall-time regression
above 5%, or *any* work-counter increase without a recorded ruling, blocks landing.

### 3.8 Benchmark suite (from day one)

**Programs:**

1. **Synthetic generator** (seeded, like Buk's `scale`). It emits 10K, 100K and 1M LOC programs with
   controlled graph shapes:
   - *wide* (many independent modules);
   - *chain* (deep module DAG);
   - *diamond with generics* (shared generic types instantiated in siblings; Rust's "accidentally
     quadratic" case);
   - *comptime-heavy* (derive-like reflection on 1,000 types);
   - *one-huge-module* (10K functions in one directory).
2. **The compiler itself** once self-hosted, which is the most honest workload.
3. **The flagship app** (Buk's `bsum` successor), plus **std** built from source.
4. **Pathology fixtures**: deep generic recursion, a 50K-line single function, a 10K-arm `match`,
   10K-element constant tables, and long import chains (Buk's M5 fixtures carried over).

**Edit scenarios** (each applied to each program, N ≥ 5, reported as median [min–max]):

| ID | Edit | Expected work (golden) |
|---|---|---|
| E0 | No change (touch the file only) | 0 checks, 0 emits |
| E1 | Whitespace or comment in a body | 0 checks (token hash cutoff) |
| E2 | Private function body | 1 check, 1 emit, 1 patch |
| E3 | Add a private function | 1 check, 1 emit |
| E4 | Exported non-generic function body | 1 check, 1 emit, 0 dependent checks |
| E5 | Exported generic function body | 1 check, re-instantiate its users' instances only |
| E6 | Add a private field to a `pub` struct | 0 dependent checks; re-emit functions touching that layout |
| E7 | Change a `pub` signature | dependents that reference that item only |
| E8 | Add an import / remove an unused import | module-local |
| E9 | Change a root option value | re-emit functions that read it; 0 checks |
| E10 | Bump a dependency minor version | that package plus dependents whose referenced `api` items changed |
| E11 | Branch switch to a previously built revision | all cache hits |
| E12 | Rename a file within a module | 0 checks (the module is a directory) |

**Measured per run:** wall, CPU time, peak RSS, allocated bytes, work counters (items re-resolved,
bodies checked, instances created, functions emitted, bytes linked), and cache hit/miss.

**Debug/release parity:** every run-mode corpus test executes under both backends and compares
output.

---

## 4. Features that threaten build speed, and the rules that contain them

### 4.1 Inferred public facts (the largest threat for a Buk derivative)

**Threat.** Buk infers borrow relations, effects and execution class in bodies and projects them into
`.bki`, so "some body edits change dependents" (task brief, and
`F:\Buk\compiler\incremental-compilation.md`, which needs "public ceilings" and many identity
channels to manage it). Rust's auto-trait leakage (#12) is the same mistake on a smaller scale, and
it is also a semver hazard. Swift's private-layout leakage (#22) is the layout variant.

**Rule (language, not tooling):**

- **A `pub` declaration's interface is a function of its signature text only.**
  - Exported functions *declare* their effects/execution class, failure set and borrow relations
    between parameters and result.
  - Omitted annotations default to the most conservative contract, or to the most permissive one
    where that is sound for callers, chosen per fact.
  - The body is *checked against* the declaration, never *summarised into* it.
- Inside a module, private functions may keep full inference. Private bodies are module-local queries
  and never reach `.zki`.
- An exported `async`-like or opaque return type exposes only declared capabilities (no auto-trait
  leakage).
- The compiler offers a fix-it, "the body proves a tighter contract; tighten the signature?", so the
  ergonomic cost is one accepted suggestion, not hand-written annotations.

**Effect:** a body edit can never change any `.zki` section except `inline`/`comptime` items, so E2
and E4 are O(1). This one rule removes most of Buk's identity channels.

### 4.2 Generics and monomorphization

**Threat.** Instance explosion, duplicate instances across modules and packages (matklad's
quadratic case), whole-program instantiation on edit (Buk GT5: 3.0 s `sf-mir-instantiate` per
private edit), and generic bodies in interfaces making body edits interface edits.

**Rules:**

1. **Program-wide instance dedup.** An instance's identity is (generic item's `inline` hash,
   canonical type args), and it is stored once in the cache, not per module. A body edit of a
   generic re-instantiates only its existing instances.
2. **Debug mode uses shape-sharing with dictionaries** (Go's GC-shape stenciling: one copy per
   layout/shape plus a dictionary of type-specific operations). The instance count in debug is
   bounded by the number of distinct shapes, not types. Release monomorphizes fully. The parity
   corpus guards semantic equality.
3. **Generic signatures are complete**: bounds and declared facts are in the signature, so callers
   check against the signature without the body. The body is needed only to instantiate.
4. **Instantiation depth limit** (an error, not a hang) and a polymorphic-recursion ban, which Go
   also rejects for "non-monomorphisable" programs.
5. **Std style rule (Buk SB15 carried over):** generic shells over non-generic cores, matching
   matklad's "keep generic interfaces thin".

### 4.3 Compile-time execution (comptime) and macro replacement

**Threat.** Unbounded evaluation, hidden I/O, non-determinism, and every evaluation re-running on
every build (proc-macro derive "isn't cached").

**Rules:**

- Comptime runs in an **interpreter** (no host compilation of plugins), with **fuel** (instruction
  and allocation budgets, raised explicitly per call site) and **no I/O** except `embed` of files
  declared in `[native].embed` (hashed).
- Results are **memoised** by H(callee `comptime` hash, argument values, embedded file hashes) in the
  shared cache.
- Code generation by comptime (derive, serialization) produces typed declarations through a
  reflection API, not token streams, so it needs no re-parsing (`syn`).
- **Generated declarations that become `pub` are part of the `api` section, and their hash is the
  hash of the generated output** (equal output cuts off; Buk already states this).
- No ad hoc syntax macros. If a real need appears, add a hygienic, declarative macro form expanded
  at parse time, with per-file caching.

### 4.4 Whole-program analyses

**Threat.** Any analysis that needs all bodies at once (global escape analysis, whole-program
effect inference, devirtualization, global borrow solving, Buk's "relation budget") serialises the
pipeline and defeats O(1) edits. Buk's GT5 pathology `chained-generic-8000` fails with "relation
solving exceeds the admitted input/fact budget".

**Rules:**

- **Semantics may not depend on whole-program analysis.** Every accepted or rejected program is
  decided by per-function checks against interfaces.
- Whole-program passes are allowed only as **release-mode optimisations** (LTO, devirtualisation)
  and never in `check` or `debug`.
- Per-function analyses have **declared complexity budgets**, reported as diagnostics, not as
  internal errors.

### 4.5 Coherence and impl search

**Threat.** Global impl search (Rust: "trait resolution and type checking dominate") and orphan rules
that couple to the compilation unit.

**Rules:**

- Impls are found by **(type's package, protocol's package)** lookup. The orphan rule is at
  package granularity (§2.5).
- No specialization and no negative reasoning across packages in the first edition.
- Protocol resolution results are per-item queries with early cutoff.

### 4.6 Type inference scope

**Threat.** Global or bidirectional inference across items makes signatures depend on bodies (Swift
type-checker blow-ups are a known example **[recalled, unverified]**).

**Rules:**

- Inference is local to function bodies.
- Top-level `pub` items must have explicit types. Private items may infer only return types, and
  only within the module.
- Literal and overload resolution is bounded: no exponential operator-overload search.

### 4.7 Target and option variance

**Rule:** the `pub` interface is invariant across targets and options (§2.8), so the interface is
computed once and per-target work is codegen only.

---

## 5. Open questions and experiments

1. **Directory module versus file module.** Port two Buk packages (`bsum` and one Std package) to
   directory modules and measure the import lines removed, the interface count, and E2/E7 work.
   Risk: very large directories. The experiment is a 10K-function module (benchmark program 1e) to
   confirm that declaration-level queries make module size irrelevant.
2. **Declared-fact ergonomics (§4.1).** How many annotations do exported functions in today's Buk
   Std need if inference stops at `pub`? Run Buk's facts dump over `lib/`, count `pub` functions
   whose inferred borrow, effect or failure facts differ from the conservative default, and design
   defaults that minimise that count. This is the decisive experiment for the whole build-speed plan.
3. **Shape-sharing in debug versus full monomorphization.** Measure instance counts and debug codegen
   time on the diamond-generics workload. Also measure the runtime slowdown of dictionaries in debug
   builds; it must stay tolerable (target ≤ 3x on the benchmark programs).
4. **Fast backend build or adopt?** The options are to write a TPDE-style backend over Zaken IR,
   embed Cranelift (5–15% in rustc, but Zaken's front-end mix differs), or use TPDE's LLVM-IR
   back-end. Prototype on 50K LOC and compare codegen seconds and debugger usability.
5. **Patching linker scope.** Decide whether to own an incremental linker (Zig's route: years of
   work; DWARF still missing in 2026) or use mold/wild cold plus a daemon-side code patcher. The
   first milestone is a relink-only path for E2 that uses an external linker, measured against T7.
6. **Layout section granularity.** Should private-field layout changes be per type or per module?
   Measure E6 on the synthetic program.
7. **Package-level coherence (§4.5).** Confirm it does not reintroduce monoliths at package scale.
   Survey whether real Buk/Std code needs impls outside both the type's and the protocol's package.
8. **MVS and registry semver enforcement.** Is checking `api` sections for compatibility on publish
   enough, given that `layout` and `inline` changes are not semver breaks but can change behaviour?
   Prototype `zaken publish --check`.
9. **Options never touching interfaces (§2.8).** Find real cases that need option-dependent public
   APIs (allocator choice, logging sinks), and confirm they can be modelled as separate modules or
   runtime values.
10. **Compiler implementation language for the bootstrap.** Decide between F# AOT (Native AOT,
    ReadyToRun) and a rewrite. Measure the startup and GC overhead of the current .NET image on the
    no-op scenario (Buk: 178 ms host no-op, 891 ms CLI no-op) before deciding; TS-Go suggests a
    native port pays about 10x on its own workloads.
11. **Follow-up research:** Nim IC, Roc's linker, sccache, TCC, Buck2 DICE, and the Go linker
    rewrite's outcome.

---

### Sources

URLs are cited inline. Pages known only from search-result summaries (not opened in full) are the
auto-trait note and issue, sandboxed-build-script goal, rustc-dev-guide, sumdb, Zig AST commit, Swift
module-stability and explicit-modules material, dune, CMake, arewemodulesyet, gingerBill, Hare,
Roslyn, Unison, Jai and D. They are used as context, never as measurements.
