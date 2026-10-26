# 16. Development roadmap

**Principle.** Validate the riskiest decisions first, with the cheapest
artifact that can falsify them. Then build breadth-first, driven by real
programs, with each phase ending at a gate of measured criteria. Nothing in
Phases 2–6 starts until Phase 1's gate passes.

Durations are **estimates** for agent-heavy development at the pace and
concurrency the Buk project ran (several writers in parallel). They are not
commitments. The relative order is what matters.

## 16.1 Decisions to settle before any implementation (Phase 0)

The owner ratifies or amends these. Each one has a recommended default in this
proposal.

| ID | Decision | Default | Where argued |
| --- | --- | --- | --- |
| D1 | Boundary facts are declared or defaulted from signatures, never inferred from bodies | Yes | [02](02-philosophy.md) P3, [04](04-memory.md) §4.3 |
| D2 | Memory model: modes, plus non-escaping views with `from`, plus Std handles | Yes | [04](04-memory.md) |
| D3 | Error model: `fails` sets, mandatory `try`, exhaustive `catch`, no implicit conversion, panic aborts | Yes | [05](05-errors.md) |
| D4 | Concurrency: colourless, structured, stackful first runtime, cancellation as a typed failure | Yes, subject to the Phase 1 runtime gate | [07](07-concurrency.md) |
| D5 | Generics checked at definition; no higher-kinded types, specialization or overloading | Yes | [06](06-types.md) |
| D6 | Metaprogramming Model B: one compile-time language; derive and module splices only | Yes | [08](08-metaprogramming.md) |
| D7 | Directory modules, `export` plus `internal/`, MVS, no features | Yes | [09](09-modules-build.md) |
| D8 | Syntax: no semicolons, K&R braces, `(x) => e`, `func Name(x: T): R` | Yes | [03](03-language.md) §3.12 |
| D9 | Implementation language: Rust, subject to the Phase 0 spike | Rust | [11](11-compiler.md) §11.1 |
| D10 | Complexity budgets enforced by checks | Yes | [02](02-philosophy.md) §2.4 |
| D11 | Process rules (evidence out of git, risk-sized review, loop budgets) | Yes | [11](11-compiler.md) §11.10 |
| D12 | Relationship to Buk (§16.4) | Option A | §16.4 |

## 16.2 Phases

| Phase | Content | Exit gate | Estimate |
| --- | --- | --- | --- |
| **0. Decide and measure** | <ul><li>Owner review of this proposal; D1–D12</li><li>**Spike 1:** the Rust-versus-Go compiler prototype, lexer to typed IR, about 5K lines each, plus ZAB family 7</li><li>**Spike 2:** the census for Q2: view fields in owned structs in Buk's Std and dogfood and in three Rust codebases</li><li>The first draft of the semantics table</li></ul> | Decisions recorded; the spike and census give a go or no-go for D2 and D9 | 2–3 weeks |
| **1. Validate the core** | <ul><li>**Zaken-0**: the per-construct semantics table for modes, views, moves, drops, errors and scopes</li><li>**Borrow-checker prototype** over a toy IR, with the **generated lattice** and the **dynamic oracle**, run on H1–H15</li><li>**Runtime prototype**: stackful tasks on Windows and Linux</li><li>Error model in the toy IR: `try`, `catch`, drops on every exit, `@must_finish`</li></ul> | <ul><li>Zero unsound acceptances across the lattice under the oracle</li><li>Every hard case gets its designed verdict, or the design is amended in writing</li><li>The runtime meets the [07](07-concurrency.md) §7.11 criteria, or the fallback is chosen</li></ul> | 4–6 weeks |
| **2. Front end to interpreter** | <ul><li>Lossless parser and **formatter**, module index, signatures and `.zki`</li><li>Body checking, HIR, MIR</li><li>All MIR analyses, each the single owner of its facts, with the operation catalog</li><li>The MIR interpreter: `zaken run --interp` and `const`</li></ul> | <ul><li>Corpus of at least 1,000 cases</li><li>T1 and T3 met on generated 100K-line programs</li><li>AF-C1 to AF-C3 harness green</li><li>The reference is ≤ 35K tokens</li><li>Architecture tests green</li></ul> | 6–8 weeks |
| **3. Native code and Std core** | <ul><li>Cranelift debug backend and the link path</li><li>The task runtime written in Zaken in Std</li><li>Std layer 1: core, mem, collections, text, fmt, io, fs, os, test</li><li>**Flagship 1: bsum and wordfreq ported**</li></ul> | <ul><li>Flagship 1 output identical to Buk's bsum goldens</li><li>T4, T7 and T8 measured</li><li>Interpreter and native outputs agree</li></ul> | 6–8 weeks |
| **4. Metaprogramming, build, services** | <ul><li>Full compile-time evaluation, reflection, `quote`</li><li>Derive (Eq, Hash, Debug, Copy, json), module splices</li><li>`build.zk`, `CImport`</li><li>Std layer 2: task, time, TCP, log, cli, json</li><li>**Flagship 2: a TCP service**, such as an HTTP/1.1 static server like Buk's `showcase/serve.buk` sketch</li></ul> | <ul><li>Flagship 2 serves 10K concurrent connections</li><li>A JSON round trip through derive</li><li>First full ZAB run on families 1–3</li></ul> | 4–6 weeks |
| **5. Release backend, tools, Std breadth** | <ul><li>LLVM release backend</li><li>`zaken lsp`, `zaken mcp`, `zaken api diff`</li><li>Std layer 3: TLS, HTTP, crypto, compress, regex, math, time zones</li><li>**Flagship 3: a tool people use**: a build tool, a static site generator, or the Zaken formatter written in Zaken</li></ul> | <ul><li>Std hot paths within 10% of the named baselines</li><li>ZAB gates met</li><li>T1–T14 report published</li></ul> | 6–8 weeks |
| **6. Toward 1.0** | <ul><li>Mechanized Zaken-0 proof</li><li>Edition policy</li><li>Generated documentation</li><li>Registry with a checksum log</li><li>Extended packages</li><li>Leaf tools written in Zaken</li></ul> | 1.0 criteria: soundness proof done; ZAB parity gates; every budget met; three flagship programs in production use | open |

A rough total to a usable preview, the end of Phase 4, is 5–7 months. That is
an estimate with wide error bars. It depends on how many agents run in
parallel and how often a gate fails.

## 16.3 Dependencies

```
Phase 0 ── decisions D1–D12, spikes ──┐
                                      ▼
Phase 1 ── semantics table ──► borrow prototype + lattice + oracle ──┐
        └─ runtime prototype ─────────────────────────────────────────┤
                                                                       ▼
Phase 2 ── parser/formatter ─► index ─► signatures/.zki ─► bodies ─► MIR ─► analyses ─► interpreter
                                                                                         │
Phase 3 ── Cranelift ─► link ─► runtime in Std ─► Std layer 1 ─► Flagship 1 ◄────────────┘
                                                                     │
Phase 4 ── const eval + reflection + quote ─► derive/splices ─► build.zk ─► Std layer 2 ─► Flagship 2
                                                                                              │
Phase 5 ── LLVM ─► LSP/MCP/api diff ─► Std layer 3 ─► Flagship 3 ◄────────────────────────────┘
```

**What can run in parallel:**
- In Phase 1, the runtime prototype and the borrow prototype.
- In Phase 2, the parser and formatter alongside the semantics work.
- From Phase 3 on, Std layers alongside the backends.

**What cannot:**
- Anything that depends on the meaning of views before the Phase 1 gate.
- Std code before the language features it uses are frozen at a milestone.
  Buk's Std was rewritten against a moving language.

## 16.4 Relationship to ongoing Buk work

Buk has a plan in flight:
- BORROW-FOUNDATION-001, staged after landing the CLOSEOUT-002 integration;
- the Std rewrite, which waits on it.

The owner has two coherent choices:

| Option | What happens to Buk | What happens to Zaken | When it fits |
| --- | --- | --- | --- |
| **A. Zaken succeeds Buk** (recommended if Phase 1 passes) | Land Stage 0 (the reviewed soundness fixes) so `main` carries no known wrong code. Then **freeze** Buk's borrow-depth work and the Std rewrite. Buk stays the reference for semantics and tests: its corpus is a source of test ideas, and bsum is the first port target. | Phases 0–6 | Phase 1 confirms the view model and the runtime |
| **B. Buk continues; Zaken stays a design study** | BORROW-FOUNDATION and the Std rewrite go ahead | Phase 0–1 prototypes only, as research | Phase 1 fails, or the owner prefers to finish Buk |

**What A does not do:**
- It does not delete Buk.
- It does not port Buk's compiler. Zaken is a fresh implementation with
  different IR rules.
- It does not try to keep Buk source compatible. Translating Buk to Zaken is
  mostly mechanical for ordinary code: modes, failures and match carry over;
  semicolons, brackets and lambdas change. A translator for the corpus is
  optional tooling, not a promise.

**Why A is cheaper than finishing Buk's current plan.** The BORROW-FOUNDATION
estimate is five to seven weeks of calendar time at a six-writer cap, about
three Claude weekly quotas. That buys a qualified checker for a boundary algebra
that Zaken removes. Async Sprints 3–8 and Meta Eras 2–4 are not yet started and
are larger again. Zaken's Phases 0–1 cost less than BORROW-FOUNDATION alone, and
they answer whether the simpler model holds.

## 16.5 Milestone checklist for every phase

These checks stop Zaken from drifting back into Buk's process. Each phase ends
with all of them:
- [ ] The flagship program does something new.
- [ ] No red test is carried across the phase boundary.
- [ ] The complexity budgets are met: keywords, reference tokens, diagnostic
      codes, intrinsics, IR count, file sizes.
- [ ] The work-counter performance gates are met on the benchmark suite.
- [ ] The decision log grew by one-line rulings only.
- [ ] Docs-only commits are under 30% of the phase's commits, and no evidence
      files are tracked.
- [ ] The agent guide was regenerated from the measured state.
