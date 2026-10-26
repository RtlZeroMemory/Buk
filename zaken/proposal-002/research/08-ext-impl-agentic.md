# 08 — Zaken: implementation language and agentic-first requirements

> **Errata (2026-10-27).** From the fix-cycle full read ([reviews/fix-cycle/reader-b-research-and-buk-facts.md](../reviews/fix-cycle/reader-b-research-and-buk-facts.md)).
> This report is not rewritten; these corrections take precedence (D-101).
> - **NEW-RS08-1.** The "GC heap that grew 27%" is attributed by Buk's own gate to its LibraryCompilationMemo
>   retention (`gate.md:217-218`), and the host's 25.49 GB per edit is "unattributed" (`gate.md:228`). Neither is
>   evidence against F#.
> - **NEW-RS08-2.** F# on NativeAOT is not "[unverified]": `F:\Buk\src\Buk.Client\*.fsproj:7` sets
>   `<PublishAot>true</PublishAot>`. That proves it for a 995-line client, not for the compiler.
> - **NEW-RS08-3.** §A.6's time-boxed dual Rust/Go prototype is not run: Rust is the owner's decision (D-Q5). Its
>   switch condition on `cargo check` survives as M0 gate G0-2, with D-291's crate split as the fallback.
> - **NEW-RS08-4.** TypeScript 7's speed-up in this report runs from 9.3× to 13.5×, not the "8–12×" of chapter 11.
> - **NEW-RS08-5.** AF-L1's budget is 35K + 15K tokens in chapter 13, not the 25K + 15K here.
> - **NEW-RS08-6 (recalled facts).** OCaml 5.3 restored the MSVC port, so the C5 = 2 score is outdated; the Zig
>   Windows self-hosted backend status dates from June 2025; the Odin and Jai rows stay recalled.
> - **NEW-RS08-7.** `gate.md:134` shows a 50K-line cold build through the host at 1.63 s against a 10.66 s one-body
>   edit: Buk's edit cost is invalidation and replay, not raw compile cost.

Research report for the Zaken proposal (a simpler derivative of Buk). Two questions:
(A) the language the Zaken compiler should be written in; (B) what "agentic-first" concretely
requires from the language, compiler and tooling.

**Evidence labels.** Every external claim cites a URL opened in this session. **M** = a number
measured and reported by the cited source (not by me). **J** = my judgment or interpretation.
**U** = **[recalled, unverified]**: from prior knowledge, not checked this session. Buk numbers
come from `F:\Buk\roadmap\assessments\perf-parallel-001\gate.md` (measured by the Buk project at
code candidate `62af509a0`). I measured nothing myself. **(search summary)** marks a URL that a
web search returned and summarised but that I did not open directly; such claims rank below M and
above U.

---

## 0. Executive summary

**(A) Recommendation: write the Zaken compiler in Rust**, with a mandatory architecture that
neutralises Rust's two real costs (slow compiler-developer builds and borrow-checker friction on
graph-shaped IR): a small number of crates, index-based arena IRs (the Carbon/Zig data-oriented
pattern), no lifetimes in IR types, a query/salsa layer only for the language server, LLVM via the
C API for release code and **Cranelift for Zaken debug builds**. Runner-up: **Go**, which wins
on build speed, simplicity and the TypeScript 7 precedent but lacks sum types and exhaustive
matching; it becomes the choice if a two-week Rust prototype shows an edit-build-test loop the
agents cannot live with (thresholds in §A.6). Zig, OCaml, Odin, F# and self-hosting are
rejected for now, for reasons that are specific (Windows backend status and churn for Zig;
Windows and low training-data volume for OCaml; startup, declaration order and heap behaviour
for F#). Self-hosting: not before Zaken 1.0 *and* not before Zaken passes its own agent benchmark
at parity with the Rust reference implementation.

**(B) Agentic-first means measurable contracts**, not slogans: a compact canonical reference
(≤ 40K tokens), one formatter with no options, stable diagnostic codes with one primary span and
at most one machine-applicable fix that the compiler itself proves, `zk check` fast enough to run
on every edit, a queryable compiler (LSP + MCP + CLI JSON with one schema), versioned docs
generated from the compiler that built them, semantic API diff, structured test output, and a
fixed agent benchmark (ZAB, §B.5) run against every prototype with Rust and Go controls.

---

## 1. Buk's measured baseline (what the F# implementation actually cost)

From `gate.md` (Sprint 5, PERF-PARALLEL-001, measured by the project):

| Row | Measured | Target | Status |
| --- | --- | --- | --- |
| CLI 50K-line cold build (Std prepared) | 23.551 s [22.80–24.63] | ≤ 8 s | missed |
| Host 50K private one-body edit | 10.657 s [10.46–11.84] | ≤ 1 s | missed |
| Host bsum unchanged rebuild | 177.7 ms | ≤ 30 ms | missed |
| Host bsum private edit | 0.494 s | ≤ 0.3 s | missed |
| 50K cold front end (parse..HIR verify), jobs 16 | 3.108 s | ≤ 1.5 s | missed |
| 50K cold MIR, jobs 16 | 9.495 s | ≤ 3.0 s | missed |
| 50K cold LLVM, jobs 16 | 4.649 s | ≤ 2.0 s | missed |
| Host 50K edit allocation | 25.49 GB per edit | none | informative |
| 50-cycle compacted heap after cycle 10 | +27.1% (653 MB → 831 MB) | ≤ 5% | missed |
| S3 full validation | 23.98 min | ≤ 16 min | missed |

Other Buk facts (given in the brief, consistent with the repository):
- .NET startup forced a long-lived compile host (`bukc-host`) plus a native client; the host
  serves one request at a time and restarts above a 4 GiB heap.
- F# compiles files in dependency order. `development/fsharp-code-standards.md` (line 115):
  "F# file order is dependency order; cycles are design defects", and every compile item is listed
  explicitly in semantic dependency order. In practice this forced module-placement workarounds
  (a borrow module could not be read by inference because of fsproj order).
- Positive: strong types, exhaustive matches and FS1182 (unused bindings as errors) helped agents.
- Buk already emits a structured diagnostic contract (`src/Buk.Compiler/Program.fs`):
  schema `buk.cli-diagnostics.v1`, per diagnostic `id`, `severity`, `category`, `stage`, location,
  `related[]`, `notes[]`, and `fixes[]` with `id`, `applicability`, `start`, `length`,
  `replacement`, `message`; failures are classified as diagnostics / infrastructure / internal /
  cancelled / capacity. Zaken should inherit and tighten this, not reinvent it.
- `AI.md` has to tell agents to "write the current admitted form" and not use
  "a ratified-but-unimplemented form". That is a doc/implementation skew hazard specific to agents
  (see requirement AF-D3).

**Interpretation (J).** The cold 50K build splits roughly 3.1 s front end, 9.5 s MIR and 4.6 s LLVM
(phase sums are indicative, not additive with wall time). The largest miss is MIR, i.e. the
compiler's own algorithms and allocation volume (25 GB allocated per 50K edit), not the
backend. That says the implementation language matters mostly through **memory layout and
allocation control**, and that a language change alone without a data-oriented IR would not fix
it. LLVM is about a fifth of cold time, so a fast debug backend (Cranelift) is a secondary but
real lever.

---

## Part A — Implementation language

### A.1 Precedents (what other compiler teams chose and measured)

**TypeScript 7 ("Corsa"), Go, 2025.** Microsoft's announcement reports measured `tsc` speedups:
VS Code 1,505K LOC 77.8 s → 7.5 s (10.4×), Playwright 11.1 → 1.1 s, TypeORM 17.5 → 1.3 s (13.5×),
date-fns 6.5 → 0.7 s; editor project load on VS Code ~9.6 s → ~1.2 s; memory "roughly half",
not yet optimised (M) — https://devblogs.microsoft.com/typescript/typescript-native-port/ .
The team's stated reasons (Ryan Cavanaugh) — https://github.com/microsoft/typescript-go/discussions/411 :
compatibility with the existing code is "By far the most important aspect" (a *port*, not a
rewrite); Go "offers excellent control of memory layout and allocation" without manual memory
management everywhere; GC downsides "aren't particularly salient" for batch compilation; tree
walks over polymorphic nodes are ergonomic. "Many languages would be suitable in a ground-up
rewrite." Press coverage of Hejlsberg's interview adds objections to C# (AOT maturity and
platform coverage) and to Rust (cyclic structures under ownership)
— https://thenewstack.io/microsoft-typescript-devs-explain-why-they-chose-go-over-rust-c/ (secondary).
**J:** the decisive argument (line-by-line portability from TypeScript) does not transfer to
Zaken, which is greenfield and would not be ported line-by-line from F#. The transferable lessons
are: (1) a native, GC'd language with value types got ~10× over a JIT runtime with no algorithmic
change, and (2) layout control matters more than manual memory management.

**Zig self-hosted compiler.** Self-hosted compiler uses ~3× less memory than the C++ bootstrap
compiler (building itself: 9.6 GB → 2.8 GB) but was only ~7% faster at release; gains credited
largely to data-oriented design; compile time "dominated by LLVM", hence own backends
(M) — https://kristoff.it/blog/zig-self-hosted-now-what/ . The self-hosted x86_64 backend became
the Debug default during the 0.15 cycle on x86_64 ELF only: "The default is not changed on Windows yet, because more COFF
linker work needs to be done first" (post dated 8 June 2025; opened this session; later Windows
status not checked) — https://ziggit.dev/t/self-hosted-x86-backend-is-now-default-in-debug-mode/10447 .
0.14.0 shipped incremental compilation as experimental — https://ziglang.org/download/0.14.0/release-notes.html .

**Carbon toolchain (C++).** Phases produce whole output structures (tokens, parse tree, SemIR);
data lives in vectors addressed by lightweight `int32_t` handles rather than heap pointers;
parsing is iterative with explicit stacks; priorities: correctness, generated-code quality,
compilation performance, diagnostics — https://docs.carbon-lang.dev/toolchain/docs/ . **J:** this
is the design Zaken should copy in any implementation language; it is also the design that makes
Rust's borrow checker nearly irrelevant (indices, not references).

**Roc, Rust → Zig rewrite.** Primary source (Richard Feldman's gist):
https://gist.github.com/rtfeldman/77fb430ee57b42f5f2ca973a3992532f — a Rust parser change means
"20+ seconds to rebuild"; Zig's x86-64 backend gives recompile loops of "a few seconds" on a
similar-size codebase; Rust's memory safety "not a major advantage" because the compiler passes
allocators, interns strings early and keeps data stage-local; Zig's `MultiArrayList`, arbitrary-width
integers and untagged unions make struct-of-arrays easier; crate boundaries in Rust push structure
toward what compiles fast. Secondary figures (35 ms vs 3.4 s; 1.3 s) conflict with each other and
are not used here — https://weeklyrust.substack.com/p/why-roc-is-moving-away-from-rust . **J:** Roc is
the strongest counter-evidence to Rust; but Roc's developers are humans, the rewrite took a long time,
and their Windows/agent constraints differ from Zaken's.

**Gleam (Rust).** Prototypes were in Erlang; moved to Rust because "the lack of static types was
making refactoring a slow and error prone process"; will not self-host because it would take
"months or years" and likely be slower — https://gleam.run/frequently-asked-questions/ .

**Go 1.5 self-hosting.** Compiler and linker were moved "by automatic translation of the C code into
Go … in effect the same program"; builds became ~2× slower because the translated code was
unidiomatic; a Go toolchain is thereafter required to build Go — https://go.dev/doc/go1.5 .

**Rust's first compiler** was written in OCaml and abandoned; modern rustc builds only from a
slightly older rustc —
https://rust.googlesource.com/rust-lang/rustc-dev-guide/+/refs/heads/gh-pages/building/bootstrapping/intro.html .

**Swift.** Parts of the compiler are being reimplemented in Swift (the swift-syntax parser,
ASTGen); the team intends to remove the C++ parser, after which building Swift requires Swift —
https://forums.swift.org/t/update-on-the-new-swift-parser/60470 . Windows "officially supported
since 2020", Windows workgroup chartered to improve debugging/profiling there —
https://swift.org/blog/announcing-windows-workgroup/ .

**Cranelift.** README: designed mainly for WebAssembly; code about 2% slower than V8 TurboFan and
14% slower than LLVM-based WAVM, compiling roughly an order of magnitude faster than WAVM (for Wasm);
production-ready inside Wasmtime; APIs not stable; x86-64, aarch64, s390x, riscv64 —
https://github.com/bytecodealliance/wasmtime/tree/main/cranelift . For rustc specifically, the 2026
project goal reports Feb 2026 measurements: Zed incremental build, Cranelift 5% faster than LLVM
with no debug info, 12% faster with line-tables-only; per-crate 10–15% average, up to ~30% (M);
target 2× inside the backend — https://goals.rust-lang.org/2026/improve-cg_clif-performance.html .
**J:** the Wasm "order of magnitude" does not mean rustc gets 10×; rustc's front end dominates. For
Zaken, whose backend share is ~20% of cold build (Buk numbers), Cranelift would be a debug-build
lever, not a cure.

**Salsa / rust-analyzer / ty.** Salsa is a Rust library for incremental recomputation over a
database of pure queries with durability levels; rust-analyzer uses it extensively, rustc does not —
https://docs.rs/rust-analyzer-salsa/latest/salsa/ and the rustc dev guide. Astral's `ty` (Rust,
built on Salsa) reports 10–60× faster than mypy/Pyright on the CLI and 4.7 ms incremental
recheck after editing a load-bearing PyTorch file vs 386 ms (Pyright) and 2.38 s (Pyrefly) (M,
vendor-reported) — https://astral.sh/blog/ty . **J:** this is the strongest existing evidence that an
agent-facing "check after every edit" loop in single-digit milliseconds is achievable, and it
exists today only as Rust infrastructure.

**Rust compile-time pain is real.** 2025 compiler performance survey (3,700+ responses): 55% wait
>10 s for a rebuild of their worst project; slow incremental rebuild is the top complaint; ~45% of
people who stopped using Rust cite compile times; `cargo check` is the most common per-change command
— https://blog.rust-lang.org/2025/09/10/rust-compiler-performance-survey-2025-results/ .

**.NET NativeAOT.** Faster startup, smaller memory footprint, no JIT; limitations: no dynamic loading,
no Reflection.Emit, trimming required, all generic instantiations pregenerated (disk size), partial
diagnostics support — https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/ . The page
says nothing about F#. **F#-on-NativeAOT viability for a 168K–259K-line compiler is [unverified].**

**OCaml 5.** Domains (shared-memory parallelism) and effect handlers; release called "more experimental
… than the usual"; Windows supported only via mingw64 in 5.0 —
https://ocaml.org/changelog/2022-12-16-ocaml-50 .

**Not verified this session (U):** Odin's compiler is written in C++ (U; Odin's GitHub page did not
expose the breakdown); Jai's compiler is C++ (U); Mojo is built on MLIR (C++) (U beyond Wikipedia's
MLIR mention); Hylo's compiler history (U); V and Nim are self-hosted, Nim via C codegen (U);
Vale's compiler started in Scala (U); Flow, Hack and Haxe are OCaml (U); ReScript is OCaml (U);
Rust's `inkwell`/`llvm-sys` provide safe/raw LLVM C-API bindings (U); C# lacks first-class
discriminated unions (U; a proposal exists).

### A.2 AI-agent competence by implementation language

Evidence, honestly stated:

- **SWE-bench Multilingual** (repo-level issue resolution, ~43 tasks per language, SWE-agent +
  Claude 3.7 Sonnet): Rust 58.1%, Java 53.5%, PHP 48.8%, Ruby 43.2%, JS/TS 34.9%, Go 31.0%,
  C/C++ 28.6% (M) — https://www.swebench.com/multilingual.html . The authors note task difficulty may
  differ by language and that N per language is small.
- **AutoCodeBench** (function-level, 20 languages, Claude Opus 4 reasoning): C++ 44.1, Rust 38.7,
  Go 37.2, Swift 50.0, Scala 50.3, Racket 68.9, Elixir 80.3 (M) —
  https://arxiv.org/html/2508.09101v1 . The authors themselves say their filter model is weaker on
  low-resource languages, which inflates those languages' scores.
- **Multi-SWE-bench** reports single-digit resolve rates for Go/Rust/C under 2025 agents
  (secondary summary via search; not used for ranking) — https://arxiv.org/pdf/2504.02605 .
- **MultiPL-E**: Codex "matches or even exceeds its performance on Python for several other
  languages" — https://arxiv.org/abs/2208.08227 . **MultiPL-T**: models struggle on low-resource
  languages such as OCaml and Racket; semi-synthetic data roughly doubled Racket/OCaml scores —
  https://arxiv.org/abs/2308.09895 .
- **Aider polyglot** covers exactly C++, Go, Java, JS, Python, Rust (225 Exercism problems) —
  https://aiwiki.ai/wiki/Aider_Polyglot (secondary).
- **Churn:** Zig 0.15 "Writergate" deprecated all `std.io` readers/writers, called "extremely
  breaking" by its author; Zig is pre-1.0 —
  https://devclass.com/2025/07/07/zig-lead-makes-extremely-breaking-change-to-std-io-ahead-of-async-and-awaits-return/ .
  A community agent skill for Zig 0.15.2 exists because "training data contains outdated patterns
  that cause compilation errors" — https://skills.sh/rudedogg/zig-skills/zig . LLMs use deprecated
  library APIs in completion often enough to warrant a 28,125-prompt study with mitigations
  (rates not retrieved) — https://arxiv.org/abs/2406.09834 .
- **Rust compile-error repair:** RustAssistant fixes ~74% of real Rust compile errors with an
  iterative compile-and-repair loop — https://arxiv.org/abs/2308.05177 ; CRUST-Bench reports borrow
  errors reduced 75% after compiler-guided repair, with deeper ownership problems still failing
  (search summary) — https://arxiv.org/pdf/2504.15254 .

**Finding (J).** There is **no stable ordering among Rust, Go, C++ and C#**: the two multi-language
agent benchmarks disagree (repo-level favours Rust, function-level favours C++). The robust
signals are different: (1) **Zig, Odin and OCaml appear in neither benchmark** and the MultiPL-T
line of work shows low-resource languages underperform; (2) **pre-1.0 churn** actively produces
wrong code (Zig); (3) Rust's notorious borrow errors are **compiler-repairable** at high rates when
the loop is tight, and agents resolve Rust repo tasks at least as well as any other language in the
larger repo-level per-language dataset (SWE-bench Multilingual; Multi-SWE-bench's single-digit
per-language rates are too close together to order). F# is a low-resource language in the same class as OCaml
(J; no benchmark includes it), consistent with Buk's long review/fix cycles, though Buk's cycles
are confounded by language-semantics complexity.

### A.3 Criteria, weights and rationale

The compiler will be written almost entirely by agents (brief). That moves weight toward agent
competence, typed fast feedback and language stability, and away from human ergonomics.

| # | Criterion | Weight | Why this weight |
| --- | --- | --- | --- |
| C1 | Agent competence (benchmarks, data volume, stability of idioms) | 20 | Primary authors are agents |
| C2 | Sum types + exhaustive match + expressiveness for compilers | 15 | Buk: exhaustive matches helped most; every phase is a match over IR |
| C3 | Runtime perf and memory/layout control (arenas, SoA, interning) | 12 | Buk's biggest miss is MIR allocation (25 GB/edit) |
| C4 | Implementation-language build speed / compiler-dev edit loop | 12 | Agents iterate on compile errors; Rust survey and Roc gist |
| C5 | Windows-first development + Linux/macOS | 8 | Owner develops on Windows 11 |
| C6 | Parallelism and data-race safety | 8 | Buk Sprint 5 parallelised binding/MIR/emission |
| C7 | Libraries: LLVM, Cranelift, LSP, incremental framework | 10 | Avoids building infrastructure |
| C8 | Startup / single native binary (no host process) | 5 | Buk needed `bukc-host` |
| C9 | Declaration-order freedom within a project | 3 | Buk's fsproj-order workaround |
| C10 | Long-term stability and maintenance | 7 | Pre-1.0 implementation languages break the compiler |

### A.4 Scored matrix (1–5; weighted total out of 100)

Cell tags: M = supported by a measured source above; J = judgment; U = unverified.

| Lang | C1 (20) | C2 (15) | C3 (12) | C4 (12) | C5 (8) | C6 (8) | C7 (10) | C8 (5) | C9 (3) | C10 (7) | **Total** |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **Rust** | 4 M | 5 J | 5 J | 2 M | 4 J | 5 J | 5 M/U | 5 J | 5 J | 5 J | **87** |
| **Go** | 4 M | 2 M | 4 M | 5 J | 5 J | 3 J | 3 J/U | 5 J | 5 J | 5 J | **77** |
| **C#/.NET NativeAOT** | 4 J | 3 U | 4 J | 4 J | 5 J | 3 J | 3 U | 4 M | 5 J | 4 J | **76** |
| **C++** | 3 M | 2 J | 5 J | 2 J | 4 J | 2 J | 5 J | 5 J | 3 J | 4 J | **67** |
| **Swift** | 3 M | 5 J | 3 J | 2 U | 2 M | 4 U | 3 U | 5 J | 5 J | 3 J | **67** |
| **OCaml** | 2 M | 5 J | 3 J | 4 U | 2 M | 3 M | 3 U | 5 J | 1 J | 4 J | **65** |
| **C** | 2 M | 1 J | 5 J | 5 J | 4 J | 1 J | 4 M | 5 J | 3 J | 5 J | **65** |
| **F# (status quo)** | 2 J | 5 J | 3 J | 3 J | 5 J | 3 J | 3 J | 2 M (Buk) | 1 M (Buk) | 4 J | **64** |
| **Odin** | 1 J | 4 U | 5 J | 4 U | 5 U | 2 J | 2 U | 5 J | 5 J | 2 J | **64** |
| **Zig** | 1 M | 4 J | 5 M | 3 M | 3 M | 2 J | 2 J | 5 J | 5 J | 1 M | **57** |
| **Self-hosted Zaken** | 0 J | ? | ? | ? | ? | ? | 1 J | 5 J | ? | 1 J | n/a now |

Key justifications:

- **Rust.** C1: highest SWE-bench Multilingual rate; borrow errors are repairable in loops
  (RustAssistant 74%, CRUST-Bench −75%). C2: enums + exhaustive `match` are native. C3: full
  control (arenas, SoA, `u32` indices, interning). C4 = 2 because the survey (55% wait >10 s) and
  Roc (20+ s parser rebuild) both document slow incremental builds. C7 = 5: the only language where
  Cranelift, salsa, rust-analyzer's LSP stack and mature LLVM bindings coexist (bindings U).
- **Go.** C2 = 2: the Go FAQ confirms no variant/sum types ("they overlap in confusing ways with
  interfaces"); type switches over interfaces are not exhaustive —
  https://go.dev/doc/faq . C3 = 4: TS7 shows layout control and halved memory with GC. C4 = 5:
  fast builds (J; widely known, not measured here). C7 = 3: LLVM only via cgo + C API; no
  Cranelift; no salsa equivalent (J). C6 = 3: goroutines are excellent, but data races are caught
  only dynamically (race detector, U).
- **C#/NativeAOT.** Strong Windows story and large training corpus (J). NativeAOT addresses startup
  but has trimming and reflection limits (M, Microsoft Learn). Closed discriminated unions are not
  in shipped C# (U); records + switch expressions are good but not exhaustive over open hierarchies (U).
  Moving from F# to C# keeps .NET's GC heap behaviour that produced Buk's +27% heap growth (J).
- **Zig.** Data-oriented strength is proven (3× memory reduction, M). But on the owner's Windows
  machine the fast self-hosted backend was "not changed on Windows yet" (M, Ziggit), so Windows dev
  builds still go through LLVM; Zig is pre-1.0 with "extremely breaking" std changes (M) and models
  emit outdated Zig (community evidence). For an agent-authored compiler those three facts
  together are disqualifying, independent of Zig's design quality.
- **OCaml.** Excellent for compilers (C2), but F#-like declaration order (C9 = 1), Windows via mingw
  only at 5.0 (M), and low-resource for LLMs (MultiPL-T names OCaml, M).
- **F#.** Keeps what helped (C2) but carries every measured Buk cost: host process (C8), file order
  (C9), GC heap growth, 25 GB allocated per 50K edit. NativeAOT for F# is unverified.
- **C++.** Best LLVM/MLIR access (native C++ API; the LLVM C API is only "best effort" stable,
  and no stability is promised for the C++ API — https://llvm.org/docs/DeveloperPolicy.html).
  But C/C++ was lowest in SWE-bench Multilingual (M), UB and data races are invisible to the
  agent's compile loop, and `std::variant` matching is clumsy (J).
- **Swift.** Good enums and Swift 6 concurrency checking (U), but Windows tooling is still being
  worked on by a workgroup chartered to improve debugging and profiling there (M), and ARC costs on
  IR-heavy code (J).

**Sensitivity (J).** Rust stays first unless C4 is weighted ≥ 25 and C2 ≤ 8 simultaneously;
then Go overtakes. Zig would need C1 and C10 to fall below 5 each (i.e. "humans write it") to
reach the top three.

### A.5 Recommendation: Rust, with a mandatory architecture

1. **Data-oriented IR from day one** (Carbon/Zig pattern): each phase produces a whole store;
   nodes are `u32` newtype indices into `Vec`s (struct-of-arrays where hot); strings interned
   early; no `&'a` references inside IR types; per-phase arenas freed wholesale. This makes the
   borrow checker nearly silent (Feldman's own observation about arenas and simple lifetimes) and
   directly attacks Buk's MIR allocation problem.
2. **Few, coarse crates** (5–8: `syntax`, `sema`, `mir`, `codegen-llvm`, `codegen-clif`, `driver`,
   `server`, `testkit`). Do not split for compile speed at the expense of structure; instead keep
   generic-heavy code and proc-macros out of hot crates (J).
3. **Compiler-developer loop:** `cargo check` as the agent's inner loop; a fast linker; optional
   `rustc_codegen_cranelift` for dev builds of the compiler itself (5–12% measured on Zed; modest).
4. **Zaken backends:** LLVM for release through the C API (stable-ish, M) and **Cranelift for Zaken
   debug builds** (order-of-magnitude faster code generation for Wasm, M; expect less on native
   rustc-like workloads). This is a capability only Rust gets for free.
5. **Server:** one long-lived process with a salsa-style query layer for LSP/MCP only; the batch
   CLI starts natively in milliseconds, so no `bukc-host` equivalent is needed for batch builds.
6. **Parallelism:** rayon-style work stealing over functions/partitions; `Send`/`Sync` make data
   races compile errors, which the agent loop can see (J).
7. **Error budget for agents:** `#![deny(warnings)]`-equivalents in CI, clippy pedantic subset,
   `unsafe` forbidden outside one audited crate (mirrors Buk's FS1182 success).

### A.6 Conditions that would change the recommendation

Switch to **Go** if a time-boxed prototype (lexer → parser → name resolution → typed IR for a
5K-line Zaken subset, built by agents in both Rust and Go from the same spec) shows any of:
- Rust incremental `cargo check` after a one-file change > 3 s, or `cargo test` of one IR crate
  > 15 s, on the owner's Windows machine, with the architecture above;
- agent compile-rounds-to-green per task more than 1.5× Go's on the ZAB tasks (§B.5);
- the Rust prototype needs `unsafe` or `Rc<RefCell<…>>` in IR to be workable.
Choose **C#/NativeAOT** only if the team decides to keep a .NET skill base and a NativeAOT spike of
a compiler-sized program shows startup < 50 ms and no trimming blockers (unverified today).
Reconsider **Zig** only after Zig 1.0, a default self-hosted Windows backend, and Zig appearing in a
multi-language agent benchmark at parity with Go.

### A.7 Bootstrapping and self-hosting stance

Precedents: Rust abandoned its OCaml compiler; Go 1.5 self-hosted by **machine translation** at a
2× build slowdown; Zig self-hosted and gained 3× memory but only 7% speed; Gleam refuses because it
would pause the project for "months or years" and be slower.

Stance:
- **No self-hosting before Zaken 1.0**, and not until Zaken passes ZAB at ≥ parity with the Rust
  reference implementation (agents must be as competent writing Zaken as Rust — today they cannot be,
  as Zaken has zero training data).
- Keep the Rust implementation **data-oriented and low on Rust-specific abstractions** (no trait
  objects in IR, no macros in phase logic) so that a Go-1.5-style mechanical translation remains
  possible later.
- First self-hosted artefacts should be **leaf tools** (formatter, doc generator, test runner) in
  Zaken, which dogfood the language without putting the compiler's correctness at risk (J).
- Always keep a "stage0" binary pinned in the repository's release process, as Rust does.

---

## Part B — Agentic-first: what agents need

### B.1 Evidence base

1. **Feedback loops beat one-shot generation.** Self-Debugging: up to 12% accuracy gain with
   execution feedback; matches baselines that sample 10× more — https://arxiv.org/abs/2304.05128 .
   RustAssistant ~74% compile-error repair via iterative loop — https://arxiv.org/abs/2308.05177 .
2. **The interface matters as much as the model.** SWE-agent ablations (GPT-4 Turbo, SWE-bench Lite):
   edit command with linting guardrail 18.0% vs 15.0% without; summarized search 18.0% vs iterative
   12.0%; 100-line file window 18.0% vs full file 12.7% and 30-line 14.3% (M) —
   https://arxiv.org/html/2405.15793v3 .
3. **Type errors dominate LLM compile failures, and types can constrain generation.** Type-constrained
   decoding "reduces compilation errors by more than half" and improves functional correctness
   (PLDI 2025) — https://arxiv.org/abs/2504.09246 .
4. **Hallucinated dependencies are common.** ≥5.2% (commercial) and 21.7% (open-source) of generated
   packages do not exist; 576K samples, 16 models — https://arxiv.org/abs/2406.10279 .
5. **Stale knowledge** produces deprecated or removed API use (Zig Writergate; the deprecated-API
   study) — sources in §A.2.
6. **Structured diagnostics already exist in mature toolchains.** rustc JSON: `code` + `explanation`,
   spans with `is_primary`, `suggested_replacement` and `suggestion_applicability`
   (`MachineApplicable`, `MaybeIncorrect`, `HasPlaceholders`, `Unspecified`), children, `rendered`;
   consumers must tolerate new fields — https://doc.rust-lang.org/rustc/json.html . Clang: fix-its only
   when they very likely match intent; "Clang must recover from errors as if the fix-it had been
   applied"; otherwise put the fix-it on a note — https://clang.llvm.org/docs/InternalsManual.html .
   SARIF 2.1.0: `result`, `reportingDescriptor` rules, `location`, `fix` →
   `artifactChange` → `replacement` — https://docs.oasis-open.org/sarif/sarif/v2.1.0/sarif-v2.1.0.html .
   LSP 3.17: pull diagnostics, inlay hints, type hierarchy, inline values; `Diagnostic.code`,
   `codeDescription` (URI), `relatedInformation`, `tags`, `data` round-tripped to code actions —
   https://microsoft.github.io/language-server-protocol/specifications/lsp/3.17/specification/ .
7. **One canonical toolchain and format.** Go: no warnings ("if it's worth complaining about, it's worth
   fixing"); gofmt "replaces the usual compendium of dos and don'ts"; options must not change
   semantics — https://go.dev/doc/faq .
8. **Compilers as agent services.** gopls ships an experimental MCP server, attached (shares the LSP
   session, sees unsaved buffers) or detached (`gopls mcp`, disk only), with model instructions via
   `gopls mcp -instructions` — https://go.dev/gopls/features/mcp . MCP: JSON-RPC, tools/resources/prompts,
   inspired by LSP — https://modelcontextprotocol.io/specification/2025-06-18 . Claude Code has an LSP
   tool (definition, references, hover, diagnostics) — third-party sources only
   (https://www.amazingcto.com/lsp-in-claude/), plus direct observation that this agent environment
   lists an `LSP` tool (J).
9. **Semantic API diff.** cargo-semver-checks compares rustdoc JSON against a baseline, lints written as
   queries, and for some lints generates a witness program that must compile against the old version
   and fail against the new — https://github.com/obi1kenobi/cargo-semver-checks .
10. **Content addressing** (design option): Unison identifies definitions by hash of the syntax tree,
    names are metadata; caches never invalidate; renames are non-breaking —
    https://www.unison-lang.org/docs/the-big-idea/ .
11. **Incremental checking at agent speed** is demonstrated: ty rechecks after a load-bearing edit in
    4.7 ms — https://astral.sh/blog/ty .

### B.2 Agent failure modes and what prevents them

| Failure mode | Evidence | Preventing property |
| --- | --- | --- |
| Hallucinated APIs/packages | 5.2–21.7% packages | Closed, small std with one namespace; unresolved-name diagnostics with ranked "did you mean" from the actual index; `zk doc --symbol` queryable offline |
| Stale knowledge of a changing language | Zig Writergate, deprecated-API study, Buk AI.md "admitted form" | Edition-pinned docs generated from the compiler binary; every removed form has a dedicated diagnostic with a machine-applicable migration; `zk version --capabilities` |
| Type-error churn | PLDI 2025 | Strong static types, local inference only, precise expected/found in diagnostics; JSON with expected type |
| Ownership/borrow loops | RustAssistant, CRUST-Bench | Simpler ownership model; every ownership diagnostic names the conflicting operations (two spans) and the minimal legal change |
| Edit loops without feedback | SWE-agent lint ablation | `zk check` fast enough to run after every edit; MCP/LSP pull diagnostics |
| Context overflow | SWE-agent window ablation | Compact reference; per-module interface summaries; `zk outline` |
| Macro/codegen opacity | rustc `expansion` field exists because spans land in macros | No user macros in Zaken v1 (or: every generated span maps to source with expansion trace) |
| Ambiguous syntax / many ways | Go gofmt rationale | One formatter, no options; one canonical form per construct; formatter is idempotent |
| Inconsistent std naming | (J) | Naming lint over std; `zk std-audit` |
| Silent behavioural change | cargo-semver-checks | `zk api diff` with witnesses |
| Flaky / unparsable test output | (J) | Structured test events (JSON lines), deterministic ordering, stable test IDs |

### B.3 Concrete, testable requirements for Zaken

Format: **ID — requirement.** *Prevents:* … *Measure:* …

**Language properties**

- **AF-L1 — Compact canonical reference.** The whole normative language reference plus the std
  index fits in ≤ 40K tokens (reference ≤ 25K, std index ≤ 15K). *Prevents:* context overflow,
  invented syntax. *Measure:* tokenizer count in CI; fails the build when exceeded.
- **AF-L2 — One way per construct.** For each semantic construct there is one canonical surface
  form; alternatives are compile errors with a machine-applicable rewrite. *Prevents:* style drift,
  ambiguous edits. *Measure:* the formatter round-trips 100% of corpus; a "canonicality" test
  rewrites a mutated corpus and expects zero diffs after `zk fix`.
- **AF-L3 — Order-independent declarations.** Declarations within a package may appear in any
  file/order. *Prevents:* the F# file-order workaround class. *Measure:* shuffle-test: randomly permute
  files and declarations in corpus programs; results bit-identical.
- **AF-L4 — Local reasoning.** A function's meaning depends only on its signature, its body and the
  signatures of what it names (no global inference across bodies, no ambient implicit conversions).
  *Prevents:* long-context needs. *Measure:* `zk check` of one body consults only signatures
  (verified by query-dependency instrumentation).
- **AF-L5 — No user macros in v1;** metaprogramming, if any, produces source-mapped, inspectable
  output (`zk expand`). *Prevents:* opacity. *Measure:* 100% of diagnostics in generated code carry an
  expansion trace to a user span.
- **AF-L6 — Errors as values with visible propagation** (inherits Buk's visible `try`). *Prevents:*
  hidden control flow. *Measure:* every call that can fail is syntactically marked; corpus check.

**Compiler output contracts**

- **AF-C1 — Stable diagnostic codes.** Every diagnostic has a stable code (`ZK####`), never reused or
  renumbered; a code index file is versioned. *Measure:* CI diff on the index; removing a code fails.
- **AF-C2 — Exactly one primary span** per diagnostic; secondary spans labelled. *Measure:* schema
  validation over the whole corpus of compile-fail tests.
- **AF-C3 — At most one machine-applicable fix, and it is proven.** Applicability enum as rustc's;
  a `MachineApplicable` fix must, when applied, (a) remove that diagnostic, (b) introduce no new
  error, (c) be idempotent (clang's "recover as if applied" rule). *Prevents:* fix ping-pong.
  *Measure:* test harness applies every MachineApplicable fix in the compile-fail corpus and asserts
  (a)–(c): target 100%. Buk's `fixes[]` already has the shape; Zaken adds the proof obligation.
- **AF-C4 — Expected/found payload.** Type and ownership diagnostics carry structured `expected`,
  `found`, and for ownership the conflicting operations with spans. *Measure:* field presence in
  ≥ 95% of type/ownership diagnostics.
- **AF-C5 — Explain database.** `zk explain ZK####` returns a ≤ 300-token explanation with one wrong
  and one right example, both compiled in CI. *Measure:* every code has an entry; examples tested.
- **AF-C6 — One schema, three transports.** The same diagnostic JSON object is emitted by CLI
  (`--format json`, one JSON object per line), LSP (`Diagnostic.data` carrying the full object and
  `codeDescription` pointing at the explain entry) and MCP. SARIF export is a mechanical mapping.
  *Measure:* golden tests assert byte-identical payloads across transports.
- **AF-C7 — No warnings.** Diagnostics are errors or are not emitted (Go). Lints live in `zk lint`
  with fixed severities. *Prevents:* noise masking errors. *Measure:* the compiler has no warning level.
- **AF-C8 — Error recovery and ordering.** Diagnostics are deterministically ordered and capped
  (first N per file, default 20) with root-cause-first ordering; cascades suppressed.
  *Measure:* ratio of cascade diagnostics in a mutation corpus ≤ 10%.
- **AF-C9 — Failure classes.** Distinguish user diagnostic / infrastructure / internal compiler error
  / cancelled / capacity with distinct exit codes (Buk already does). *Measure:* exit-code tests.

**Tooling commands and performance**

- **AF-T1 — One binary, one toolchain:** `zk build | check | run | test | fmt | fix | lint | doc |
  explain | api | expand | outline | serve`. No external formatter, no plugin system in v1.
- **AF-T2 — `zk check` latency.** Warm (server) recheck after a one-function edit ≤ 50 ms p95 on a
  100K-line project; cold `zk check` of 100K lines ≤ 3 s on 16 cores; cold `zk build` (debug,
  Cranelift) of 100K lines ≤ 8 s. (Compare: Buk host 50K private edit 10.7 s; ty 4.7 ms.)
  *Prevents:* agents skipping verification. *Measure:* ZAB perf rows on a generated 100K corpus.
- **AF-T3 — `zk fmt`** has no options, is idempotent and total (formats any parseable file).
  *Measure:* fuzz round-trip; idempotence 100%.
- **AF-T4 — `zk test` structured output:** JSON-lines events (`test-start`, `test-pass`,
  `test-fail` with assertion expected/actual and span), stable test IDs, deterministic order,
  `--filter`, built-in snapshot tests (`zk test --update-snapshots`) and property tests with
  printed reproducible seeds. *Measure:* schema validation; a rerun with the printed seed reproduces.
- **AF-T5 — `zk api diff <old> <new>`:** semantic public-API diff with breaking/non-breaking
  classification and witness programs (cargo-semver-checks model). *Measure:* corpus of known breaking
  changes detected ≥ 95%.
- **AF-T6 — `zk serve`:** LSP 3.17 (pull diagnostics, code actions from AF-C3 fixes, inlay hints for
  inferred types and ownership modes, call hierarchy, rename) and an MCP endpoint exposing
  `check`, `diagnostics`, `explain`, `definition`, `references`, `outline`, `signature`, `doc`,
  `api_diff`, `test`. Attached and detached modes as in gopls. *Measure:* conformance tests per tool.
- **AF-T7 — `zk outline <module>`:** the module's public interface (signatures + doc first lines) in
  ≤ 1/10th the tokens of its source. *Prevents:* reading whole files (SWE-agent window result).
- **AF-T8 — Reproducible builds.** Same inputs → byte-identical artifacts; build receipt lists input
  hashes. *Measure:* double-build CI check.

**Docs and std conventions**

- **AF-D1 — Docs generated from the compiler that runs.** `zk doc` emits the reference and std docs
  matching the exact compiler version; examples are compiled tests. *Prevents:* stale knowledge.
- **AF-D2 — Removed forms are diagnosed, not forgotten.** Every syntax or API removed since the first
  public release keeps a diagnostic with a machine-applicable migration for ≥ 2 editions.
  *Measure:* a corpus of old-form programs must reach green via `zk fix` alone.
- **AF-D3 — No "designed but not implemented" in agent-facing docs.** The agent guide is generated from
  the implemented capability ledger; future syntax lives elsewhere (Buk's AI.md hazard).
- **AF-D4 — Std naming grammar.** Verb-first functions, one name per concept, a published naming
  table; `zk lint --std` enforces it. *Measure:* zero naming-lint violations in std.
- **AF-D5 — Suggestions from the real index.** Unresolved names produce ranked suggestions from the
  imported scope and std index (edit distance + type fit), never invented names.
  *Measure:* on a hallucination corpus (plausible-but-absent std calls), top-1 suggestion is the
  intended API ≥ 70%.

### B.4 What not to require (J)

- Content-addressed code storage (Unison) is attractive but changes the editing model agents are
  trained on (text files, git). Adopt its benefit indirectly: per-definition hashing in the
  incremental cache, not as the source format.
- Type-constrained decoding is a model-side technique; Zaken can enable it by publishing a grammar
  and a type-query API (MCP `signature`, `expected_type_at`) but should not depend on it.

### B.5 ZAB — the Zaken Agent Benchmark (to run against prototypes)

**Purpose:** decide implementation-language and language-design questions with agent data, and gate
self-hosting.

**Task families (initial 120 tasks, each with hidden tests):**
1. **Spec-to-code (30):** implement a function/module from a prose spec in Zaken (small std use).
2. **Repair-from-diagnostic (25):** given a failing program and its JSON diagnostics, reach green.
   Includes type, ownership, failure-set, unresolved-name and removed-form errors.
3. **Cross-module feature (20):** add a feature touching ≥ 3 modules in a 10K-line Zaken project.
4. **Refactor with API gate (15):** rename/restructure while `zk api diff` must report no breaking change.
5. **Std-rename migration (10):** std API renamed between editions; agent must migrate using diagnostics only.
6. **Bug localisation (10):** failing test, unknown cause, in a 20K-line project.
7. **Compiler tasks (10, for the implementation-language decision):** add a diagnostic, a lowering
   rule, or an IR pass to the Zaken compiler prototype — run identically on the Rust and Go prototypes.

**Metrics:** pass@1 (hidden tests); compiler rounds-to-green; tokens consumed; wall time; number of
invented identifiers (names in the agent's edits that resolve nowhere); fix-application rate
(share of `MachineApplicable` fixes the agent applied that succeeded); regression rate (previously
passing tests broken).

**Controls:** the same task families written for Rust and Go in parallel (same specs), run with the
same agents and prompts, so Zaken's language design is compared against known-language baselines.
Report medians and per-family results; N ≥ 3 runs per task; pin model versions.

**Gates (proposed):** Zaken pass@1 ≥ 0.9 × the Go control on families 1–3; rounds-to-green ≤ the Rust
control on family 2; invented identifiers ≤ 1 per 10 tasks; self-hosting considered only when
family 7 on a Zaken-written compiler slice reaches parity with the Rust prototype.

---

## Appendix: sources opened this session

1. https://devblogs.microsoft.com/typescript/typescript-native-port/
2. https://github.com/microsoft/typescript-go/discussions/411
3. https://thenewstack.io/microsoft-typescript-devs-explain-why-they-chose-go-over-rust-c/ (search summary, secondary)
4. https://kristoff.it/blog/zig-self-hosted-now-what/
5. https://ziggit.dev/t/self-hosted-x86-backend-is-now-default-in-debug-mode/10447
6. https://ziglang.org/download/0.14.0/release-notes.html (search summary)
7. https://devclass.com/2025/07/07/zig-lead-makes-extremely-breaking-change-to-std-io-ahead-of-async-and-awaits-return/
8. https://skills.sh/rudedogg/zig-skills/zig
9. https://docs.carbon-lang.dev/toolchain/docs/
10. https://gist.github.com/rtfeldman/77fb430ee57b42f5f2ca973a3992532f
11. https://weeklyrust.substack.com/p/why-roc-is-moving-away-from-rust
12. https://gleam.run/frequently-asked-questions/
13. https://go.dev/doc/go1.5
14. https://go.dev/doc/faq
15. https://rust.googlesource.com/rust-lang/rustc-dev-guide/+/refs/heads/gh-pages/building/bootstrapping/intro.html (search summary)
16. https://forums.swift.org/t/update-on-the-new-swift-parser/60470 (search summary)
17. https://swift.org/blog/announcing-windows-workgroup/ (search summary)
18. https://github.com/bytecodealliance/wasmtime/tree/main/cranelift
19. https://goals.rust-lang.org/2026/improve-cg_clif-performance.html
20. https://blog.rust-lang.org/2025/09/10/rust-compiler-performance-survey-2025-results/
21. https://docs.rs/rust-analyzer-salsa/latest/salsa/ (search summary)
22. https://astral.sh/blog/ty
23. https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/
24. https://ocaml.org/changelog/2022-12-16-ocaml-50
25. https://llvm.org/docs/DeveloperPolicy.html
26. https://www.swebench.com/multilingual.html
27. https://arxiv.org/html/2508.09101v1 (AutoCodeBench)
28. https://arxiv.org/abs/2208.08227 (MultiPL-E)
29. https://arxiv.org/abs/2308.09895 (MultiPL-T)
30. https://arxiv.org/abs/2308.05177 (RustAssistant)
31. https://arxiv.org/pdf/2504.15254 (CRUST-Bench, search summary)
32. https://arxiv.org/abs/2304.05128 (Self-Debugging)
33. https://arxiv.org/html/2405.15793v3 (SWE-agent)
34. https://arxiv.org/abs/2504.09246 (type-constrained decoding)
35. https://arxiv.org/abs/2406.10279 (package hallucinations)
36. https://arxiv.org/abs/2406.09834 (deprecated APIs; metadata only)
37. https://doc.rust-lang.org/rustc/json.html
38. https://clang.llvm.org/docs/InternalsManual.html
39. https://docs.oasis-open.org/sarif/sarif/v2.1.0/sarif-v2.1.0.html
40. https://microsoft.github.io/language-server-protocol/specifications/lsp/3.17/specification/
41. https://go.dev/gopls/features/mcp
42. https://modelcontextprotocol.io/specification/2025-06-18
43. https://github.com/obi1kenobi/cargo-semver-checks
44. https://www.unison-lang.org/docs/the-big-idea/
45. https://www.amazingcto.com/lsp-in-claude/ (search summary, third-party)

Local: `F:\Buk\roadmap\assessments\perf-parallel-001\gate.md`, `F:\Buk\src\Buk.Compiler\Program.fs`,
`F:\Buk\development\fsharp-code-standards.md`, `F:\Buk\AI.md`.
