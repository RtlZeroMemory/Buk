# 16. Development roadmap

**Principle.** Validate the riskiest decisions first, with the cheapest
artifact that can falsify them. Then build breadth-first, driven by real
programs, with each phase ending at a gate of measured criteria. Nothing in
Phases 2–6 starts until Phase 1's gate passes, except the parser and formatter, which do not depend on view semantics.

**Labels.** Every number in this chapter is a target or an estimate, never a
measurement of Zaken: **D** derived from a cited measurement, **E** estimated,
**U** unanchored. Buk figures are measurements of Buk, cited.

Durations are **estimates (E)** at a stated writer count (**U**): three writers
in Phases 0–1, four in Phases 2a–2b, five from Phase 3, under the owner's cap
of six. The writer-week totals and their cross-check against Buk's measured
rates are in [design/14-process](design/14-process.md) §4.1. They are not
commitments. The relative order is what matters.

## 16.1 Decisions settled

Every design decision is recorded in the decision record,
[17-open-questions](17-open-questions.md) (D-Q1–D-Q27 and D-28 onward). The
decisions that carry the design (§17.1) state their verification and their
pre-agreed fallback; the others are decided, with the milestone that verifies
each. The summary rows below keep their numbers D1–D12, which other documents
cite.

| ID | Decision | Record | Where argued |
| --- | --- | --- | --- |
| D1 | Boundary facts are declared or defaulted from signatures, never inferred from bodies | D-Q1 | [02](02-philosophy.md) P3, [04](04-memory.md) §4.3 |
| D2 | Memory model: modes, plus non-escaping views with `from`, plus Std handles; stack as first-class as heap | D-Q1, D-Q2, D-96 | [04](04-memory.md), [design/06](design/06-borrowck.md), [design/16](design/16-memory-control.md) |
| D3 | Error model: `fails` sets, mandatory `try`, exhaustive `catch`, no implicit conversion, panic aborts without cleanup | D-Q7, D-Q8, D-136 | [05](05-errors.md) |
| D4 | Concurrency: colourless, structured, stackful first runtime, cancellation as a typed failure | D-Q4 (fallback: OS threads) | [07](07-concurrency.md) |
| D5 | Generics checked at definition; no higher-kinded types, specialization or overloading | D-Q13, D-Q15, D-100 | [06](06-types.md) |
| D6 | Metaprogramming is a headline capability: one compile-time language with six declared entry points (`const`, `@derive`, type construction, module splices, collectors, `build.zk`) | D-95, D-170 | [08](08-metaprogramming.md) |
| D7 | Directory modules, `export` plus `internal/`, MVS, no features | D-Q3 | [09](09-modules-build.md) |
| D8 | Syntax: no semicolons, K&R braces, `(x) => e`, `func Name(x: T): R`, postfix arrays `T[N]` and `T[]` | D-Q20, D-65, D-92 | [03](03-language.md) §3.12 |
| D9 | Implementation language: Rust | D-Q5 (owner decision) | [11](11-compiler.md) §11.1 |
| D10 | Complexity budgets enforced by checks | D-221 | [02](02-philosophy.md) §2.4 |
| D11 | Process rules (evidence out of git, risk-sized review, loop budgets, the failed-gate policy) | D-275, D-276 | [11](11-compiler.md) §11.10, [design/14](design/14-process.md) |
| D12 | Relationship to Buk (§16.4) | Option A | §16.4 |

The goal behind all twelve is OD-7 (D-94): Zig-class performance and memory
control, Rust-class safety and Go-class concurrency, with build speed and
runtime speed as equal priorities.

## 16.2 Phases

Each phase ends with one milestone of [design/00-architecture](design/00-architecture.md)
§9: Phase 0 is M0, 1 is M1, 2a is M2, 2b is M3, 3 is M4, 4 is M5, 5 is M6 and
6 is M7. The per-milestone deliverables, owners and review tiers are in
[design/14-process](design/14-process.md) §4.2–§4.4.

| Phase | Content | Exit gate | Estimate (E) |
| --- | --- | --- | --- |
| **0. M0 foundations** | <ul><li>**Entry (X-6):** the reconciliation pass done and checked; every Blocker closed; design/03 and 15-edge-cases.md read in full; every subsystem owned in design/14 §4.4; the R10-1 fresh-agent test passed; the owner's approval</li><li>The workspace of design/00 §2 (13 library crates, 3 binaries; D-197), `zaken_base`, `zaken_diag`</li><li>The query engine core and persisted store over stub providers, with the synthetic-graph benchmark (D-166)</li><li>The corpus harness: `tools/extract_corpus.py` over the `// corpus:` markers, and the header-driven runner (X-3)</li><li>The budget and ID checker (`tools/zaken_check.py`, then `zaken dev check`; X-1, X-4, X-7)</li><li>Not in M0: LLVM (Phase 2a), clang and header import (Phase 2b), the LSP and MCP (Phase 5)</li></ul> | Four pass/fail gates (design/14 §4.2): G0-1 the synthetic benchmark on all four targets; G0-2 `cargo check -p` ≤ 1.5 s and workspace ≤ 3 s after a one-file edit; G0-3 every marked block extracts and its header parses; G0-4 one failing fixture per budget and ID rule is rejected | 2–3 weeks, 3 writers |
| **1. Validate the core** | <ul><li>**Zaken-0**: the per-construct semantics table for modes, views, moves, drops, errors and scopes</li><li>**Borrow-checker prototype** over a toy IR, written in Rust, with the **generated lattice** and the **dynamic oracle**, run on H1–H23</li><li>The comptime `unsafe` fixture on the toy-IR oracle (DEL-INT-M1-3)</li><li>**Runtime prototype**: stackful tasks on Windows and Linux; it also measures foreign stack depth (sqlite3, zlib, libcurl) and the Linux mappings per task (DEL-RT-M1-6)</li><li>Error model in the toy IR: `try`, `catch`, drops on every non-panic exit, `@must_finish`</li><li>The parser and formatter may start here, because they do not depend on view semantics</li></ul> | <ul><li>Zero unsound acceptances across the lattice under the oracle</li><li>The rule table frozen at ≤ 30 rules, or the D-Q1 fallback list applied (design/14 §7.5.2)</li><li>Every hard case gets its designed verdict, or the design is amended in writing</li><li>The runtime meets the [07](07-concurrency.md) §7.11 criteria, or fallback F1 is chosen</li></ul> | 4–6 weeks, 3 writers |
| **2a. Front end, interpreter and first native code** | <ul><li>Lossless parser and **formatter**, module index, signatures, type properties and `.zki`</li><li>Body checking, HIR, MIR; move and drop analysis</li><li>The MIR interpreter: `zaken run --interp`</li><li>**Minimal compile time**: `const` parameters, `requires` predicates, scalar `const`, budgets</li><li>**Native code for the M2 language subset** through LLVM `release` and both debug candidates; the release pipeline and its goldens; the backend shoot-out (D-191); domains D1 and D8 and the benchmark regression gate (D-198)</li><li>Raw pointer types, `unsafe`, U1–U7</li><li>The JSON diagnostic contract and the fix-it harness</li></ul> | <ul><li>Corpus of at least 500 cases</li><li>Work-count invariants E0–E3 gated</li><li>AF-C1 to AF-C3 harness green</li><li>The reference is ≤ 35K tokens</li><li>The shoot-out decides the debug backend</li></ul> | 6–8 weeks, 4 writers |
| **2b. Analyses on real MIR; the C raw layer** | <ul><li>Borrow check, must-finish and `try` analyses, each the single owner of its facts, over the operation catalog</li><li>The lattice generator and the dynamic oracle ported from Phase 1 to real MIR</li><li>The C raw layer: the bundled clang and bridge, header import to generated text, layout and ABI-record checks; no native call (D-242)</li><li>The 1.0 metaprogramming subset frozen by name (D-182)</li></ul> | <ul><li>Zero unsound acceptances under the oracle on real MIR</li><li>Corpus of at least 1,000 cases</li><li>**T1, T2 and T3 met** on generated 100K-line programs</li><li>Invariants E0–E6 and E14 gated</li></ul> | 4–6 weeks, 4 writers |
| **3. Native code for the whole language, Std core, FFI calls** | <ul><li>The shoot-out's debug backend and LLVM for the whole language, the link path, partitions and the object cache</li><li>The task runtime written in Zaken in Std, with contract C10 and `task.Enter` (D-293)</li><li>Std layer 1: core, mem (the allocator roster and stack-first containers), collections, text, fmt, io, fs, os, test</li><li>Minimal reflection and **typed** `quote`; field-derived derive bounds; Std derivers `Eq`, `Hash`, `Ordered`, `Copy`, `Debug`, `Default`</li><li>**Native C calls and the safe binding generator**</li><li>**Flagship 1: bsum and wordfreq ported**; the graph, zero-heap and freestanding flagships (D-219, D-223)</li></ul> | <ul><li>Flagship 1 output identical to Buk's bsum goldens</li><li>The three further flagships run, each with a `FRICTION.md`</li><li>**T4, T7 (by relinking), T8 and T14 met** on the generated 100K-line program</li><li>Interpreter and native outputs agree</li><li>FFI fixtures F1 (sqlite), F2 (callback-heavy) and F3 (ODBC-shaped) pass natively, under ASan and with the ledger, or the generator moves post-1.0 (D-98)</li><li>ZAB smoke run</li></ul> | 6–8 weeks, 5 writers |
| **4. Metaprogramming, build, services** | <ul><li>Std layer 1 frozen at entry (D-219)</li><li>Module splices, json derive, **type construction** (constructed declarations) and **collectors** (D-95, D-106); `expand --debug`</li><li>`build.zk`, `b.CImport` and the export side of FFI</li><li>Std layer 2: task, time, TCP, log, cli, json</li><li>**Flagship 2: a TCP service**, such as an HTTP/1.1 static server like Buk's `showcase/serve.buk` sketch</li></ul> | <ul><li>Flagship 2 serves 10K concurrent connections</li><li>A JSON round trip through derive</li><li>**T6 and T9 met**</li><li>The per-package compile-time budget measured on the R8-5 workspace</li><li>ZAB smoke run</li></ul> | 4–6 weeks, 5 writers |
| **5. Release breadth, tools, Std breadth** | <ul><li>Std layer 2 frozen at entry</li><li>PGO and the BOLT decision, full DWARF/PDB</li><li>`zaken lsp`, `zaken mcp`, `zaken api diff`</li><li>Std layer 3 within the D-218 cuts: HTTP/1.1 client and server, `url`, hashing and AEAD without AES, `compress` (deflate and gzip both ways, zstd decoding), `regex`, `math`, `time/zones`, public `ffi`</li><li>**Flagship 3: a tool people use**: a build tool, a static site generator, or the Zaken formatter written in Zaken</li></ul> | <ul><li>Std hot paths within 10% of the named baselines</li><li>**T5 and T10–T15 met**</li><li>The first full ZAB run, with controls; its gates met</li></ul> | 6–8 weeks, 5 writers |
| **6. Toward 1.0** | <ul><li>Std layer 3 and the rest frozen at entry (the 1.0 freeze)</li><li>Mechanized Zaken-0 proof</li><li>Edition policy</li><li>Generated documentation</li><li>Registry with a checksum log</li><li>Extended packages, out of tree: TLS, HTTP/2, zstd encoding, Unicode normalization, AES-GCM and X25519 (D-218)</li><li>Leaf tools written in Zaken</li></ul> | 1.0 criteria: soundness proof done; ZAB parity gates; every budget met; three flagship programs in production use | open |

A rough total to a usable preview, the end of Phase 4, is 26–37 calendar weeks
(**E**), and 32–45 weeks to the end of Phase 5. That is an estimate with wide
error bars. It depends on the writer count and on how often a gate needs its
one iteration.

**A missed target at its gate gets one iteration, then its pre-registered
descope lever ([design/14](design/14-process.md) §7.5.1). It is never carried
forward.** Buk's performance gates were measured, missed and carried five
sprints in a row (GT1–GT5).

**ZAB load.** Each phase from 3 runs a smoke subset: about 20 tasks, one run
each, with cached controls. The full benchmark (120 tasks × 3 languages × 3
runs) runs only at Phase 5 and at 1.0, so agent benchmarking does not become a
ceremony of its own.

**The deck.** [presentation.html](presentation.html) has the lowest authority
(D-101). Its upkeep is frozen (D-280): it is corrected only where it repeats a claim the
record withdrew, and it is not extended.

## 16.3 Dependencies

```text
Phase 0 ── X-6 entry ─► workspace, engine core + store, synthetic benchmark, corpus harness, budget checker ──┐
                                                                                                             ▼
Phase 1 ── semantics table ──► borrow prototype + lattice + oracle ──┐
        ├─ runtime prototype (+ foreign stack depth) ─────────────────┤
        └─ parser + formatter (no view semantics needed) ──────────┐   │
                                                                   ▼   ▼
Phase 2a ── index ─► signatures/.zki ─► bodies ─► MIR ─► interpreter + minimal const
                                                    └─► LLVM release + debug candidates ─► shoot-out
                                                                     │
Phase 2b ── borrow/must-finish/try on real MIR ─► lattice + oracle on real MIR;  clang bridge ─► C raw layer
                                                                     │
Phase 3 ── whole-language backends ─► link ─► runtime in Std (C10) ─► typed quote + basic derive ─► Std layer 1
           ─► native C calls + safe generator (F1–F3) ─► Flagship 1 + graph, zero-heap, freestanding flagships
                                                                     │
Phase 4 ── splices, type construction, collectors ─► json derive ─► build.zk + b.CImport ─► Std layer 2 ─► Flagship 2
                                                                     │
Phase 5 ── PGO, DWARF/PDB ─► LSP/MCP/api diff ─► Std layer 3 ─► Flagship 3
```

**What can run in parallel:**
- In Phase 1, the runtime prototype and the borrow prototype.
- In Phase 1, the parser and formatter alongside the semantics work.
- In Phase 2b, the clang bridge alongside the analyses.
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

**What Phases 0–1 cost against BORROW-FOUNDATION (R14-5).** The comparison is
in writer-weeks, because calendar weeks favour Buk:

| | Calendar weeks | Writers | Writer-weeks |
| --- | --- | ---: | --- |
| BORROW-FOUNDATION-001 (Buk's estimate) | 5–7 | up to 6 (the cap) | ≤ 30–42 (**E**, if every writer is busy throughout) |
| Zaken Phases 0–1 | 6–9 | 3 (**U**) | 18–27 (**E**) |

Phases 0–1 take one to two weeks **longer** in calendar time and about a third
less writer time, if the writer counts hold. They buy an answer to whether the
simpler model holds; BORROW-FOUNDATION buys a qualified checker for a boundary
algebra that Zaken removes. Async Sprints 3–8 and Meta Eras 2–4 are not started
and are larger again.

## 16.5 Milestone checklist for every phase

These checks stop Zaken from drifting back into Buk's process. Each phase ends
with all of them:
- [ ] The flagship program does something new.
- [ ] No red test is carried across the phase boundary.
- [ ] The complexity budgets are met: 36 keywords, reference tokens, diagnostic
      codes, intrinsics, lang items, IR count, file sizes.
- [ ] The work-count invariants hold on the benchmark suite, and every wall-time target gated at this phase is met or handled by the failed-gate policy.
- [ ] From Phase 2a, Std builds under `--feature-ceiling M<k-1>` with zero violations.
- [ ] The decision log grew by one-line rulings only.
- [ ] Docs-only commits are under 30% of the phase's commits, and no evidence
      files are tracked; the evidence budget of design/14 §7.6 is met.
- [ ] [known-weaknesses.md](known-weaknesses.md) has no item whose gate is this phase still open.
- [ ] The agent guide was regenerated from the measured state.
