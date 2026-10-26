# Zaken: a proposal

**Zaken is a native, memory-safe systems language derived from Buk.** It keeps
Buk's good ordinary language: three passing modes, typed failure, explicit
allocation, readable syntax. It removes the idea that made Buk heavy: proving
every fact statically and inferring public facts from function bodies.

Zaken aims to be as simple to use as Go, as safe as Rust without a single
lifetime annotation, as fast to build as Zig at its best, and designed for AI
agents to write, read and repair. Generative AI helped design it, but it is not
designed only for AI.

| | |
| --- | --- |
| Status | **Proposal for review. Nothing is implemented.** No soundness or performance claim is made for Zaken. Every number about Zaken is a target. |
| Branch | `slice/zaken-proposal-002` (slice spec: [roadmap/slices/ZAKEN-PROPOSAL-002.md](../../roadmap/slices/ZAKEN-PROPOSAL-002.md)) |
| Presentation | [presentation.html](presentation.html): self-contained, works offline |
| Written | 26 October 2026, against Buk `main` at `e6e83b743` (analysis at `3cf422e1c`) |
| Authors | Claude Opus 5.5, in the role the owner called "Muse", with Claude Fable 5.1 as advisor; eight research agents (Opus 5.5) and three adversarial reviewers (§ "How this proposal was made") |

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
- a 50K-line program that takes 10.7 s to rebuild after a one-function edit;
- 75% of 5,944 test programs devoted to one subsystem;
- 9.4 million lines of tracked evidence.

The full diagnosis is in [01-buk-assessment](01-buk-assessment.md).

**Why a separate language, not a Buk revision.** The central fix is to declare
public facts and stop inferring them. That changes the borrow model, the
execution model, the interface format and the compiler's architecture all at
once. Making that change in place would mean rewriting most of Buk's compiler
under a moving specification, which is exactly the situation that made Buk
tedious. A fresh implementation with Buk as the reference is cheaper. Its
Phases 0–1, which test the model, cost less than Buk's next borrow sprint
(BORROW-FOUNDATION-001) ([16-roadmap](16-roadmap.md) §16.4).

**How it differs from Buk.**

| | Buk | Zaken |
| --- | --- | --- |
| Public facts | Inferred from bodies (about 10 dimensions) | Declared, or defaulted from the signature alone |
| Borrows at boundaries | A 12-atom relation algebra, 5 presets and 6 iterator presets | `from(...)` when the default rule does not apply |
| Views in structs | Anywhere | Only in `view struct`s |
| Resources | MustDrop, `use`, `@cleanup`, Finish, five failure dispositions, Discharge | Destructors on every exit, plus `@must_finish` |
| Errors | `fails`, `try`, `catch`, `From`, borrowed payloads | `fails` sets, `try`, exhaustive `catch`; owned errors; no implicit conversion |
| Bugs | Panic with cleanup, plus Trap | Panic aborts |
| Concurrency | Inferred Direct / Suspending / Selectable, `await`; runtime mostly designed | Stackful tasks, no `await`, structured `scope` |
| Generics | Checked; higher-kinded types; specialization | Checked once; neither |
| Metaprogramming | Scalar `const` and 4 derives run; Eras 2–4 designed | One compile-time language, derive and module splices, in Phase 4 |
| Modules | File modules, three visibility levels, cycles within packages | Directory modules, two levels, no cycles between modules |
| Compiler | F# on .NET, 4 IRs, verifiers re-derive facts, library in the compiler | Rust, 2 IRs, one producer per fact, library in Std |
| Size | 58 keywords, 892 diagnostic codes, 10.6K-line specification | 36 keywords (40 counted like Buk's lexer, which also reserves `true`, `false`, `as` and `view`), ≤ 250 codes at 1.0, ≤ 35K-token reference |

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
- A standard library meant to make third-party packages optional for common
  programs: collections, text, I/O, networking, TLS and HTTP, JSON, crypto,
  compression, testing, logging and CLI parsing.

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

Chapters 14 and 15 list these, and 17 lists the experiments that could
overturn them.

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
| R. Unresolved questions | [17-open-questions](17-open-questions.md) |
| Research reports | [research/](research/) |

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
   [review-notes.md](review-notes.md).
5. **Independence from PR #87.** Another proposal for Zaken
   (ZAKEN-PROPOSAL-001, PR #87) was opened earlier the same day. This proposal
   was written without reading it, so that the owner gets two independent
   designs. [14-comparison](14-comparison.md) §14.5 compares the two after the
   fact.
