> **Migrated (2026-10-27).** The frozen design now lives in https://github.com/RtlZeroMemory/Zaken (migrated from this branch at `af418a508`). This directory is archival; read and change the design there.

# Zaken: a proposal

**Zaken is a native, memory-safe systems language derived from Buk.** It keeps
Buk's good ordinary language: three passing modes, typed failure, explicit
allocation, readable syntax. It removes the idea that made Buk heavy: proving
every fact statically and inferring public facts from function bodies.

Zaken aims to be as simple to use as Go, as safe as Rust without a single
lifetime annotation, as fast to build as Zig at its best, and designed for AI
agents to write, read and repair. Generative AI helped design it, but it is not
designed only for AI.

- **The goal (OD-7, D-94):** Zig-class performance and memory control,
  Rust-class safety and Go-class concurrency, with build speed and runtime
  speed as equal top priorities.
- **Metaprogramming is a headline capability (D-95):** one compile-time
  language, ordinary Zaken run by the MIR interpreter, with type construction
  and collectors, aimed to be as powerful as Jai and easy to reason about.
- **Stack first (D-96):** stack allocation is as first-class as heap
  allocation; a program with no heap allocation is fully functional, and no
  language feature allocates implicitly.

| | |
| --- | --- |
| Status | **Design candidate, pre-M0. Nothing is implemented.** The review-and-fix cycle of 26–27 October 2026 answers the external review (Muse Wonder, [reviews/muse-wonder-review-prompt.md](reviews/muse-wonder-review-prompt.md)) and the open round-3 findings ([review-notes](review-notes.md), Round 3). M0 starts only when the X-6 entry criteria hold ([design/14-process](design/14-process.md) §4.2), not on approval alone. Every design decision is recorded in [17-open-questions](17-open-questions.md). The compiler is written in Rust (owner decision, D-Q5). No soundness or performance claim is made for Zaken: every number about Zaken is a budget, target or estimate, labelled **D** (derived), **E** (estimated) or **U** (unanchored) where it is a performance or size figure; every Buk number is a cited measurement of Buk. Tracked debt: [known-weaknesses.md](known-weaknesses.md). |
| Authority | **Decision record > `design/` > chapters > `research/` > the deck** (D-101). A contradiction is fixed in the losing document. |
| Branch | `slice/zaken-proposal-002` (slice spec: [roadmap/slices/ZAKEN-PROPOSAL-002.md](../../roadmap/slices/ZAKEN-PROPOSAL-002.md)) |
| Presentation | [presentation.html](presentation.html): self-contained, works offline |
| Written | 26 October 2026, against Buk `main` at `e6e83b743` (analysis at `3cf422e1c`) |
| Authors | Claude Opus 5.5, in the role the owner called "Muse", with Claude Fable 5.1 as advisor; research agents and a census agent (Opus 5.5), adversarial reviewers in two rounds, and design writers for the `design/` set (§ "How this proposal was made") |

## A. Executive summary

**What Zaken is.** A compiled, garbage-collector-free language for tools,
services, compilers and data processing:
- values, not references;
- three ownership modes;
- lifetime-free views;
- typed errors;
- colourless structured concurrency;
- one compile-time language;
- directory modules;
- a large standard library written in Zaken.

**What problem it solves.** Buk proved that ownership without lifetime syntax
is pleasant to *write*. It did not prove the approach can be built simply. Buk
infers about ten kinds of public fact from function bodies: borrow relations,
execution class, effects, failure sets and more. Each of those facts must
travel through every abstraction (generics, closures, interfaces and
source-free `.bki` files) and be re-verified at each step.

The result after two months:
- a 259K-line F# compiler;
- a 9K-line standard library;
- 22 known wrong-code borrow defects on `main`;
- a 50K-line program that takes 10.7 s to rebuild after a one-function edit
  through its compile host;
- 75% of 5,944 test programs devoted to one subsystem;
- 6,029 evidence files under `roadmap/assessments`: about 5.6 million lines
  of text, about 21 times the compiler (9.4 million "lines" counting binaries).

The full diagnosis is in [01-buk-assessment](01-buk-assessment.md).

**Why a separate language, not a Buk revision.** The central fix is to declare
public facts and stop inferring them. That changes the borrow model, the
execution model, the interface format and the compiler's architecture all at
once. Making that change in place would mean rewriting most of Buk's compiler
under a moving specification, which is exactly the situation that made Buk
tedious. A fresh implementation with Buk as the reference is cheaper. Its
Phases 0–1, which test the model, take one to two weeks longer in calendar
time than Buk's next borrow sprint (BORROW-FOUNDATION-001) and about a third
less writer time, at a writer count that is an assumption (**E**, **U**;
[16-roadmap](16-roadmap.md) §16.4).

**How it differs from Buk.**

| | Buk | Zaken |
| --- | --- | --- |
| Public facts | Inferred from bodies (about 10 dimensions) | Declared, or defaulted from the signature alone |
| Borrows at boundaries | A 12-atom relation algebra, 5 presets and 6 iterator presets | `from(...)` when the default rule does not apply |
| Views in structs | Anywhere | Only in `view struct`s |
| Resources | MustDrop, `use`, `@cleanup`, Finish, five failure dispositions, Discharge | Destructors on every non-panic exit, plus `@must_finish` |
| Errors | `fails`, `try`, `catch`, `From`, borrowed payloads | `fails` sets, `try`, exhaustive `catch`; owned errors; no implicit conversion |
| Bugs | Panic with cleanup, plus Trap | Panic aborts and runs no cleanup (D-136) |
| Concurrency | Inferred Direct / Suspending / Selectable, `await`; runtime mostly designed | Stackful tasks, no `await`, structured `scope` |
| Generics | Checked; higher-kinded types; specialization | Checked once; neither |
| Metaprogramming | Scalar `const` and 4 derives run; Eras 2–4 designed | One compile-time language with six entry points: typed `quote` and basic derive as Std code in Phase 3; module splices, type construction, collectors and the build program in Phase 4 |
| Modules | File modules, three visibility levels, cycles within packages | Directory modules, two levels, no cycles between modules |
| Compiler | F# on .NET, 4 IRs, verifiers re-derive facts, library in the compiler | Rust, 2 IRs, one producer per fact, library in Std |
| Size | 58 keywords, ≈ 892 diagnostic codes, 10.6K-line specification | Budgets: 36 reserved keywords and 52 meaningful spellings (41 counted like Buk's lexer, which also reserves `true`, `false`, `as`, `view` and `requires`; D-256), ≤ 250 codes at 1.0, ≤ 35K-token reference |

**What makes it simpler.**
- One rule removes most of Buk's machinery: declared boundaries, inferred
  bodies.
- One mechanism per concept: one loop protocol per kind, one error edge, one
  concurrency construct, one compile-time language.
- A small, closed vocabulary.
- Runtime checks wherever a static proof would need new language vocabulary.
- Every such check is listed in [04-memory](04-memory.md) §4.7.

**What makes it powerful.**
- Memory safety and data-race freedom with no GC and no lifetime syntax.
- Typed errors with payloads, error-return traces and exhaustive handling.
- Go-like concurrency with Rust-like safety.
- Code generators (derive, module splices) and reflection written in Zaken; there are no `yield` generators in 1.0.
- C interop as a first-class subsystem: the toolchain ships clang, so `zaken cc` compiles C and header import
  produces a raw binding; a generated safe binding (views, owned handles, `?T`, error sets) ships in 1.0 only for
  libraries that pass the protocol fixtures at M4 (D-98, D-242). Unsafe code is a closed list of operations,
  checked by audit, targeted debug checks, a built-in Miri-style oracle and sanitizers
  ([20-ffi-unsafe](20-ffi-unsafe.md)).
- A standard library meant to make third-party packages optional for common
  programs: collections, text, I/O, networking, HTTP/1.1, JSON, crypto,
  compression, testing, logging and CLI parsing. TLS, HTTP/2, zstd encoding
  and Unicode normalization are extended packages after 1.0 (D-218).

**Why the architecture lasts.** Every semantic fact has one producer. One
operation catalog defines what each IR operation does. Function bodies are
checked in parallel against signatures, and a body edit invalidates one
function. The borrow checker is tested by generated programs and by an
independent dynamic oracle, not by re-running itself. Complexity budgets fail
the build when the language grows.

**Why it suits the agentic era.**
- An agent changing a function needs only that function and the signatures it
  calls.
- Every consequence of a line is visible in the line: `change`, `take`, `try`,
  `in alloc`, `spawn`, `unsafe "reason"`.
- Diagnostics are structured data with proven fixes.
- The compiler answers questions (`zaken query`) instead of making answers part
  of the language.
- The reference fits in an agent's context.
- A benchmark of agent tasks (ZAB) gates the design.

**What it costs.** These trade-offs are stated, not hidden:
- No references in owned structs, and one dependency set per view.
- A panic cannot be recovered.
- A page of memory per task.
- An arena misuse in one rare case aborts at run time.
- No async story for embedded targets.
- No ecosystem and no training data at the start.

Chapters 14 and 15 list these. Chapter 17 records each decision: the decisions
that carry the design with their verification and a pre-agreed fallback, the
rest with the milestone that verifies them. Chapter 19 measures what the view
rules cost in real code, and [known-weaknesses.md](known-weaknesses.md) lists
the tracked debt.

## Reading guide

The chapters follow the sections the brief asked for:

| Section | Chapter |
| --- | --- |
| A. Executive summary | this page |
| B. Buk assessment | [01-buk-assessment](01-buk-assessment.md) |
| C. Design philosophy | [02-philosophy](02-philosophy.md) |
| D. Language specification | [03-language](03-language.md): the compact reference that the token budget measures |
| E. Memory safety and borrow checking | [04-memory](04-memory.md) |
| F. Error handling | [05-errors](05-errors.md) |
| G. Type system | [06-types](06-types.md) |
| H. Async and concurrency | [07-concurrency](07-concurrency.md) |
| I. Metaprogramming | [08-metaprogramming](08-metaprogramming.md) |
| J. Modules, libraries and build system | [09-modules-build](09-modules-build.md) |
| K. Standard library | [10-stdlib](10-stdlib.md) |
| L. Compiler architecture | [11-compiler](11-compiler.md) |
| M. Performance and build speed | [12-performance](12-performance.md) |
| N. Agent-first tooling | [13-agent-tooling](13-agent-tooling.md) |
| O. Comparison with existing languages | [14-comparison](14-comparison.md) |
| P. Edge cases and failure analysis | [15-edge-cases](15-edge-cases.md) |
| Q. Development roadmap | [16-roadmap](16-roadmap.md) |
| R. Decision record | [17-open-questions](17-open-questions.md): every decision; 226 rows on 27 October 2026, with about 130 more from this cycle being merged into §17.5 |
| Buk heritage and guarantees | [18-buk-heritage-and-guarantees](18-buk-heritage-and-guarantees.md): what Zaken keeps from Buk, and which guarantees it gives |
| Borrowing impact | [19-borrowing-impact](19-borrowing-impact.md): the census of what the view rules cost in real code |
| C interop and unsafe code | [20-ffi-unsafe](20-ffi-unsafe.md): header import, generated safe bindings, `zaken cc`, linking, exporting to C, the unsafe operation set and its checking tools |
| Engineering design | [design/](design/00-architecture.md) 00–16 and 05a: the normative specification the compiler, runtime, Std and tools are built against |
| Known weaknesses | [known-weaknesses.md](known-weaknesses.md): tracked debt, each item with an owner and a gate |
| Reviews | [reviews/](reviews/): round 3, the FFI amendments and the fix-cycle readers' reports |
| Research reports | [research/](research/); 03, 05 and 08 carry errata of 27 October 2026 |

The engineering design set, one line each:

| File | Subject |
| --- | --- |
| [00-architecture](design/00-architecture.md) | Master architecture: crates, pipeline, IRs, fact registry, invariants, milestones M0–M7 |
| [01-driver-query-cache](design/01-driver-query-cache.md) | Query engine, persisted cache, CLI and daemon |
| [02-syntax](design/02-syntax.md) | Lexer, parser, syntax tree, formatter and the full grammar |
| [03-resolve-interfaces](design/03-resolve-interfaces.md) | Module index, resolution, signatures, type properties, coherence, `.zki` |
| [04-types-hir](design/04-types-hir.md) | Type checker, inference, generics and the HIR |
| [05-mir](design/05-mir.md) | MIR, the operation catalog and lowering |
| [05a-mir-catalog](design/05a-mir-catalog.md) | The operation catalog's rows |
| [06-borrowck](design/06-borrowck.md) | The view-semantics rule table R1–R27 and the borrow checker |
| [07-analyses](design/07-analyses.md) | Moves and drops, must-finish, errors, cancellation, task crossing |
| [08-interp-meta](design/08-interp-meta.md) | Interpreter, dynamic oracle, compile-time evaluation and metaprogramming |
| [09-codegen](design/09-codegen.md) | Monomorphization, ABI, Cranelift and LLVM, partitions, linking |
| [10-runtime](design/10-runtime.md) | Scheduler, stacks, I/O, timers and cancellation mechanics |
| [11-diagnostics-tooling](design/11-diagnostics-tooling.md) | Diagnostic model, codes, JSON, explain, query, LSP, MCP |
| [12-std](design/12-std.md) | Std architecture, intrinsics, lang items and layer APIs |
| [13-testing](design/13-testing.md) | Corpus, lattice generator, oracle harness, fuzzing, benchmarks |
| [14-process](design/14-process.md) | Milestones, deliverables, review protocol and failure handling |
| [15-ffi-unsafe](design/15-ffi-unsafe.md) | C interop (header import, binding generation, `zaken cc`, ABI, linking, export to C, callbacks) and unsafe code (operations, checks, oracle, sanitizers, audit) |
| [16-memory-control](design/16-memory-control.md) | Memory control (MEM): allocators, the `in` slot, stack-first containers, zero-heap audit |

**Code labels.** Every code block says what it is:
- *Zaken proposal*: not implemented anywhere;
- *Buk — compiles today*, with a path;
- *Buk — cemented design*: specified, not implemented;
- or the name of another language.

## How this proposal was made

1. **Repository investigation.** Three research agents audited Buk's language,
   compiler and process, and standard library and modules, from source and
   records with `path:line` citations. Prior assessments were reused as
   established findings: the September 2026 critical analysis and the October
   2026 borrow audit. Fable's 23 October design review could not be read from
   this session (it is a Claude Doc not shared with it), so it is not used.
2. **External research.** Five agents produced decision reports, each with
   two or three candidate designs developed against a fixed list of hard
   cases:
   - memory safety;
   - errors and concurrency;
   - metaprogramming and types;
   - modules and build speed;
   - the compiler's implementation language and agent tooling.

   Every external claim is cited or marked as recalled. The reports are in
   [research/](research/).
3. **Adjudication.** Fable reviewed the core hypothesis before writing and
   changed four memory-model rules:
   - the order of the elision defaults;
   - the "kind decides `from`" rule;
   - mutual disjointness of one call's results;
   - read-only downgrade through a look access.

   It also adjudicated the one disagreement between research and proposal: the
   concurrency runtime ([07-concurrency](07-concurrency.md) §7.9).
4. **Adversarial review.** Three independent reviewers attacked the written
   proposal on separate surfaces:
   - semantics and the memory model;
   - build speed and invalidation;
   - agent usability and syntax.

   Their findings and the changes made are summarized in
   [review-notes.md](review-notes.md). The semantics reviewer then re-attacked
   the rewritten memory rules in a second round. A third round reviewed the final
   rule table, the consistency of the whole design set, and the FFI design
   (review-notes, "Round 3").
5. **The borrowing census.** A census agent measured what the view rules would
   cost in real code: about 1.23 million lines of Rust and all of Buk's Std,
   dogfood and showcase code ([research/09](research/09-borrow-impact-census.md), summarized in
   [19-borrowing-impact](19-borrowing-impact.md)). Its result led to static
   views and to view structs that own fields (D-29, D-36).
6. **Fable consults.** Besides the adjudication in step 3, Fable was
   consulted again on design questions while the proposal was finalized.
7. **Design writers.** Writer agents produced the engineering design set
   [design/](design/00-architecture.md) (00–15, later 05a and 16) against the master
   architecture, and folded every remaining question into the decision record
   ([17-open-questions](17-open-questions.md), D-28–D-91).
   C interop and unsafe code were made a first-class subsystem at the owner's
   request (D-77–D-85, [20-ffi-unsafe](20-ffi-unsafe.md)).
8. **Independence from PR #87.** Another proposal for Zaken
   (ZAKEN-PROPOSAL-001, PR #87) was opened earlier the same day. This proposal
   was written without reading it, so that the owner gets two independent
   designs. [14-comparison](14-comparison.md) §14.5 compares the two after the
   fact.
