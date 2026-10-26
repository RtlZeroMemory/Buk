# 11. Compiler architecture and implementation strategy

**Decision.** The compiler is written in **Rust**, with a data-oriented IR
design. It has two IRs between syntax and the backend: a typed tree and a MIR
control-flow graph. **Every semantic fact has exactly one producer**, and a
single operation catalog defines what each IR operation does. Function bodies
are checked in parallel against declared signatures. Debug builds use the
backend the M2 shoot-out picks; release builds use LLVM from M2, and the
frontend preserves every fact LLVM needs instead of reimplementing its
optimizations (D-193, [design/09](design/09-codegen.md) §7.6–§7.8). One process
serves the command line, the editor and agents.

Status: Zaken proposal. The normative engineering specification is the
[design/](design/00-architecture.md) set (00–16): crate ownership, the IR
specifications, the rule table, invariants and milestones. This chapter gives
the strategy and its reasons; where the two differ, the design set governs.
Research basis:
- [research/08-ext-impl-agentic.md](research/08-ext-impl-agentic.md) (implementation language)
- [research/02-buk-compiler-process.md](research/02-buk-compiler-process.md) (Buk's lessons)
- [research/07-ext-modules-build.md](research/07-ext-modules-build.md) §3 (build architecture)

## 11.1 Implementation language

The weighted comparison from research/08 favours authorship by agents. The
weights are:
- agent competence: 20;
- sum types and exhaustive matching: 15;
- memory and layout control: 12;
- the language's own build speed: 12;
- libraries: 10;
- Windows support and parallelism: 8 each;
- stability: 7;
- startup time: 5;
- freedom from declaration order: 3.

| Language | Score | Deciding facts |
| --- | ---: | --- |
| **Rust** | **87** | Sum types and exhaustive `match` (Buk's most useful F# property). Agents fix Rust compile errors in loops: top SWE-bench Multilingual resolve rate at 58.1%; RustAssistant fixes ≈74% of compile errors. Unique compiler infrastructure: Cranelift, rust-analyzer's architecture, salsa. Native startup, no GC. |
| Go | 77 | Builds itself fast; agents strong; the TypeScript 7 port measured 9.3–13.5× over JavaScript (research/08 §A.1). No sum types; LLVM only through cgo. |
| C# with NativeAOT | 76 | Good tooling and agents; fixes startup. Keeps a GC heap; sum types still arriving. |
| C++ | 67 | LLVM's native API. Memory bugs; slow builds; weaker agent repair rates (28.6% on SWE-bench Multilingual). |
| Swift | 67 | Good language. Smaller toolchain on Windows. |
| OCaml | 65 | Excellent for compilers. Declaration order like F#; little agent training data. (Windows: research/08 recorded mingw-only support for 5.0; OCaml 5.3 restored the MSVC port, so Windows is not scored against it.) |
| C | 65 | Total control. Everything by hand. |
| F# (status quo) | 64 | ≈1.3 s startup and JIT per compile, and file-order constraints that forced two producers of one fact. Buk's +27% host-heap growth is assigned to its own cache retention, not to the GC (gate.md:217–218), and its 25.49 GB per host edit is unattributed (gate.md:228), so neither counts against F#. NativeAOT works for F#, but it is proven only for Buk's 995-line client (`Buk.Client.fsproj:7`), not for a compiler. |
| Odin | 64 | Fast, data-oriented. Small ecosystem; little agent data. |
| Zig | 57 | Data-oriented and fast. Pre-1.0 churn ("Writergate"); stale agent training data; the self-hosted backend was not the Windows default (research/08, dated June 2025). |

**Why Rust despite the owner's dislike of Rust syntax.** That dislike is about
Zaken's surface, not about the tool that builds it. What the compiler needs is
exhaustive sum types, predictable performance without a GC, safe parallelism
and libraries such as Cranelift and LLVM bindings. Agents also need to be good
at the language. Rust is the only candidate with all of these.

**The real risk is Rust's own build time.** In the 2025 Rust survey, 55% of
respondents wait more than 10 s for a rebuild. Roc reported "20+ seconds"
after a parser change. The required mitigations:
- thirteen library crates and three binaries ([design/00](design/00-architecture.md) §2, D-197), with `cargo check -p <crate>` as the agents' inner loop;
- a data-oriented IR: `u32` indices into arenas, interned names, no lifetime
  parameters inside IR types, `unsafe` confined to the arena crate;
- generic code kept out of crate boundaries;
- **loop budgets as gates:** `cargo check -p <crate>` ≤ 1.5 s and workspace
  `cargo check` ≤ 3 s after a one-file edit in `zaken_mir` or `zaken_sema`
  (D-197), and one crate's tests ≤ 15 s (§11.8). Where Rust compile time and
  LLVM linking bite, with the mitigation per site, is design/00 §2.

**Rust is decided.** The choice is the owner's decision (D-Q5 in
[17-open-questions](17-open-questions.md)); no language spike precedes it.
M0 measures `cargo check` on a synthetic workspace of about 50K lines in the
target IR style (design/05 DEL-MIR-M0-2). A miss triggers D-291's structural
fallback (split crates further, move generated catalog tables into data files,
narrow dev-profile codegen), never a change of language.

**Self-hosting.** Not before 1.0, and not until Zaken reaches parity with Rust
on the project's own agent benchmark ([13-agent-tooling](13-agent-tooling.md)
§13.6). Zaken starts with zero training data. The leaf tools (formatter,
documentation generator, test runner) are written in Zaken first. The Rust code
avoids Rust-specific abstractions, so a mechanical translation stays possible
later, as Go 1.5 translated its C compiler to Go.

## 11.2 The pipeline

```
 source files (.zk)
      │  1. lex + parse (per file, parallel): lossless, error-tolerant syntax tree
      ▼
 syntax trees ──► 2. module index (per module): declarations and names, no bodies
      │
      ▼  3. signature resolution (module graph order; cheap)
 resolved signatures ──► .zki `api` + `layout` sections (per item hashes; layouts from zaken_sema::layout)
      │
      ▼  4. body checking (per function, all in parallel)
 typed tree (HIR): types resolved, calls resolved, desugared (design/04 §7.6), explicit temporaries
      │  5. lower to MIR
      ▼
 MIR: control-flow graph over places and catalogued operations
      │  6. MIR analyses (per function, parallel), each the single owner of its facts:
      │     • initialization, moves and drops (drop elaboration)
      │     • loans and views (borrow check, including scope regions)
      │     • must-finish obligations, error edges, `try` completeness
      │  7. compile-time evaluation: the MIR interpreter (also the dynamic borrow oracle)
      ▼
 checked MIR ──► 8. monomorphization (instances deduplicated build-wide; demand-driven)
      │
      ▼  9. code generation (per function or partition, parallel)
      ├── debug:   the backend the M2 shoot-out picks (Cranelift or LLVM O0, design/09 §7.5)
      └── release: LLVM via its C API from M2, per stable partition, ThinLTO (D-191, D-192)
      │
      ▼ 10. link (lld-link on Windows, mold or lld on ELF; relinking only; in-place patching is post-1.0, D-Q25)
 executable
```

| Phase | Input | Output | Granularity | Parallel? |
| --- | --- | --- | --- | --- |
| 1 Parse | text | syntax tree | file | yes |
| 2 Index | syntax trees | declaration table | module | yes |
| 3 Signatures | declaration tables, imports | resolved signatures, `.zki` | module (in graph order) | per graph wave |
| 4 Body check | signatures | HIR | function | yes |
| 5 Lower | HIR | MIR | function | yes |
| 6 Analyses | MIR | facts | function | yes |
| 7 Evaluate | MIR | constants, generated code | evaluation key | yes |
| 8 Instantiate | MIR + type arguments | specialized MIR | instance | yes |
| 9 Codegen | MIR | object code | function or partition | yes |
| 10 Link | objects | binary | program | the linker is parallel |

Only phase 3 follows the module graph, and it is not purely syntactic. It
computes type properties from type definitions: `local`, needs-drop and kind.
Layouts come from `zaken_sema::layout`, a pure function of types and target
that feeds the `.zki` `layout` section, compile-time evaluation and code
generation (D-56).
It also runs some compile-time evaluations on demand:
- constants used in types;
- type functions;
- `requires` predicates;
- the derive and module-splice generators.

**Every evaluation that phase 3 needs may call only functions of upstream
modules.** A generator, deriver or type function used in a signature lives in a
different module from its use, just as Rust's procedural macros live in a
different crate. The evaluator runs those upstream functions from their
already-checked MIR, so phase 3 never waits on a body of its own module and no
cycle can form. These evaluations are counted in the work counters
([12-performance](12-performance.md) §12.5).

Every phase after 3 works on one function, one instance or one key. The
pipeline is therefore a demand-driven query graph whose only ordering
constraint is phase 3's module graph.

**Two IRs, both of which lower something.**
- The typed tree (HIR) resolves names, types, calls and generic arguments, and
  performs the desugarings listed in design/04 §7.6.
- MIR makes control flow, temporaries, moves and drops explicit.

Buk had four IRs, and its HIR was a 47-case clone of a 47-case bound tree,
checked at about 4.9 lines of verification per production line (research/02
§2). Zaken's budget is two IRs ([02-philosophy](02-philosophy.md) §2.4). A
third needs a written reason.

## 11.3 One producer per fact

Buk's borrow audit found 14 borrow questions, 12 of them answered by two or
more producers; 10 of the 22 wrong-code defects were producers disagreeing
(audit RC1). Zaken fixes the owner of every fact before code exists:

| Fact | Sole producer | Readers |
| --- | --- | --- |
| Names and declarations of a module | Module index | Everyone |
| Resolved signatures: types, modes, view kinds, `from` sets, error sets | Signature resolution | Body checking, `.zki`, tools |
| Type of every expression, resolved calls | Body checking (HIR) | MIR lowering, tools |
| Control flow, places, temporaries | MIR lowering | All MIR analyses |
| Per-operation static semantics (reads, writes, loans created, moves, may fail, may block, may panic) | **The operation catalog** (§11.4) | All MIR analyses; the oracle checks its rows |
| Initialized, moved and dropped state at every point | Move and drop analysis | Borrow check, codegen |
| Live loans and conflicts, including scope regions (what a child task may borrow) | Borrow check | Diagnostics, tools |
| Layout of every type and instance | `zaken_sema::layout` | `.zki`, the interpreter, codegen |
| `local` and view kind of a type | Type definitions (signature phase) | Borrow check, concurrency checks |
| Compile-time values and generated code | The evaluator, keyed by content | Body checking (via `.zaken/gen`) |

The rule is enforced by Rust's privacy rules. Each fact is a typed table that
only its producer module can construct, and analyses see MIR operations only
through the catalog's API. A second producer would have to construct a type it
cannot name. Only the catalog generator, the interpreter's `execute` and code
generation match on operations (INV-X-4). Analyses read facts and never
recompute them. Buk's "verified equals re-derived" checks cost 24.7% of compile
work and could not disagree by construction (research/02 §2). Zaken does not
have them.

## 11.4 The operation catalog

Every MIR operation has one row in one table:
- the places it reads;
- the places it writes;
- the loans it creates, and their kind;
- whether it moves or consumes an operand;
- whether it can fail, panic or block.

The catalog holds these static columns only (D-56). Execution semantics live
in `zaken_interp::execute`, which matches every catalog operation. The oracle
checks the accesses it observes against the catalog's rows, so the check is
not circular. The catalog is one data file, with one row per operation, from which the
Rust code is generated. That keeps it within the 1,500-line file budget and
makes the rows reviewable as a table. Analyses ask the catalog; they never match on operation
names themselves. A gate rejects a semantic analysis that pattern-matches an
operation outside the catalog, and a catch-all arm in an analysis is a build
error.

This answers Buk's second root cause:
- 88 Buk functions enumerated operator names;
- only 6 of them consulted the one classifier;
- eight hand-written lists disagreed with it by 1–22 operations;
- 314 allowlisted catch-all arms were known to fail open.

Because Std is not in the compiler, the catalog is small. It covers the
language's operations and the ≤ 25 intrinsics, not containers.

## 11.5 Data-oriented implementation

- IR nodes live in per-function arenas and are addressed by `u32` indices.
  Names, types and paths are interned. A function's MIR is a few contiguous
  arrays (blocks, statements, places, operands), not a pointer graph.
- Hot data is laid out struct-of-arrays where profiling shows it matters.
  Carbon's toolchain and Zig's self-hosted compiler both report memory and
  speed gains from this. Zig's figure is about 3× less memory when compiling
  itself, though only 7% faster.
- No global mutable state. Work units receive their inputs explicitly, so the
  scheduler can run them on any thread.
- The compiler is designed to stay cheap per function. Buk allocated about 25
  GB for one 50K-line edit, and 21% of that edit's time was GC pauses. Zaken
  sets per-scenario allocation budgets and treats them as gates (§11.8).

## 11.6 Incrementality and the daemon

- **One query graph, persisted on disk.** The CLI loads it, runs and saves it.
  The daemon (`zaken lsp`, `zaken mcp`, `zaken watch`) keeps the same graph
  resident. The CLI is a cold daemon, so there is one producer of "is this
  stale", not two.
- **Keys are content hashes over what was read.**
  - A function body is keyed by its syntax hash, which contains no positions
    (spans are token-relative, D-67), plus the `api` hashes of every item and every (type, interface)
    conformance the checker **read**. The checker records:
    - the conformances it found;
    - the conformances it looked up and did not find;
    - the type properties it used;
    - the items it reached through result types.
  - An exported alias hashes its own text together with its target's `api` hash.
  - An instance is keyed by its body hash, its normalized type arguments, and
    the `layout` and `comptime` hashes it read.
  - An object is keyed by its inputs, including the build options it read.
  - A compile-time evaluation is keyed by its inputs
    ([08-metaprogramming](08-metaprogramming.md) §8.10).
- **Positions stay out of semantic and code keys.** Line tables are a separate
  per-file product, so inserting a line above a function re-emits no code
  (scenario E1).
- **Early cutoff at every level.** An unchanged output stops invalidation even
  when its inputs changed: the red-green rule of rustc and salsa.
- **Relinking, not patching, is the 1.0 path.** A body edit re-emits one object
  and relinks: lld-link on Windows, mold or lld on ELF.
  - In-place binary patching is a post-1.0 optimization (D-Q25). Zig's patcher is ELF-only,
    opt-in and has no DWARF yet, and no PE/COFF precedent was found.
  - The daemon must produce the same program behaviour and the same objects as
    the CLI. Byte-identical images are not required.
  - A memory cap and a growth test from cycle 10 to cycle 100 are gates. Buk's
    host grew 27% over 50 edits.
- **The daemon is never required.** Native startup makes the CLI fast on its
  own. Buk needed its host to hide .NET startup and JIT.
- **No work replay.** Buk required cached products to replay their work traces
  so that budgets matched exactly (research/02 §8, cause 11). Zaken's budgets
  bound input sizes and evaluation steps per key, so a cached result is valid
  without replay.

## 11.7 Testing strategy

| Layer | What it proves | Kept from Buk? |
| --- | --- | --- |
| **Corpus** of `.zk` programs with header expectations (`// corpus: run`, `// expect-error: ZK0416 @ 7:16`; the format is design/13 §3) | Language behaviour, end to end | Yes; Buk's best test asset format |
| **Reference examples**: every code block in [03-language](03-language.md) and every Std documentation example | The reference cannot drift from the compiler | New |
| **Generated lattices**: programs enumerated over backing × producer × holder × route × exit for views, and over set × handler × path for errors | That rules hold on programs nobody wrote by hand; each cell has an expected verdict | New; Buk's absence of it is audit RC3 |
| **Dynamic oracle**: the MIR interpreter in checking mode runs every accepted corpus and lattice program. It tracks **concrete provenance** from actual reads and writes (the Stacked/Tree Borrows style) on MIR taken *before* drop elaboration, with dynamic drop flags. The catalog's declared reads, writes and loans are checked against the accesses it observes. | That the static checker accepted nothing unsound and that the catalog's rows are true. Independent of the checker's algorithm. The remaining blind spot is a lowering bug both see; differential testing against native code covers it. | New; Buk's verifiers re-ran the producer and could not disagree (audit RC4) |
| **Differential codegen**: interpreter, debug backend and release backend must produce the same output | Backend correctness | New |
| **Fix-it tests**: apply every machine-applicable fix in the compile-fail corpus; the diagnostic must disappear, no new error may appear, and the fix must be idempotent | Agent-facing fixes are correct | New (AF-C3) |
| **Fuzzing**: parser, type checker and borrow checker on generated and mutated input | No crashes, no hangs, no internal errors | Partly |
| **Performance gates**: work-count invariants per edit scenario, plus wall-time targets at named phase exits ([12](12-performance.md) §12.5) | Build speed does not regress | Yes, as invariants instead of exact goldens |
| **Architecture tests**: one producer per fact, the catalog-only rule, file and function size limits, the dependency direction between crates | The structure that prevents Buk's defect classes | New |

**A golden failure is never carried.** A red test is fixed or deleted within
the change that caused it. Buk ran every wave against 466 known golden reds,
which turned each run into a bisection exercise.

## 11.8 Structural budgets (enforced from the first commit)

| Budget | Limit |
| --- | --- |
| Rust source file | ≤ 1,500 lines, no allowlist |
| Function | ≤ 200 lines |
| Crates | 13 libraries and 3 binaries ([design/00](design/00-architecture.md) §2, D-197): `base`, `diag`, `syntax`, `sema`, `mir`, `interp`, `codegen`, `llvm`, `driver` (query engine and cache), `tools`, `server` (daemon, LSP, MCP), `testkit`, `lattice` (the independent reference model); binaries `zaken`, `gen_catalog`, `xtask`. The re-check count per edited crate is in design/00 §2 |
| Verification code | ≤ 10% of the compiler, independent algorithms only |
| Compiler self-build | `cargo check -p <crate>` ≤ 1.5 s and workspace `cargo check` ≤ 3 s after a one-file body edit (D-197); rebuilding the `zaken` binary in the dev profile after a one-crate edit ≤ 20 s (**U**), with LLVM linked dynamically (design/00 §2) |
| Edit to focused test | ≤ 10 s. The corpus runs through one prebuilt driver binary, not through per-crate test binaries. |
| Full test suite | ≤ 10 min on the development machine |
| Harness and gate code | ≤ 5,000 lines in total, with no allowlist. Buk's harness is 15,684 lines of PowerShell plus 3,727 lines of policy. |

Structural budgets and work-count invariants stop feature work until they are
met. Wall-time budgets on a noisy development machine are warnings, except at
the phase exits that gate them.

## 11.9 Order of construction

The order is designed so that each step validates the riskiest assumption
before anything depends on it. [16-roadmap](16-roadmap.md) has the phases and
their exit gates; [design/14-process](design/14-process.md) has the milestones.

0. **M0 foundations (Phase 0).** The workspace, `zaken_base`, `zaken_diag`,
   the budgets and the repository check command, the benchmark harness
   skeleton and the corpus runner. The `cargo check` measurement of §11.1 on a
   synthetic workspace of about 50K lines checks the loop budgets (D-197).
1. **Semantics before code.** The Zaken-0 core calculus and the per-construct
   semantics table for views, modes, moves, drops, errors and scopes
   ([04-memory](04-memory.md) §4.13).
2. **The borrow-checker prototype, with the generator and the dynamic oracle
   in the same phase.** A toy IR is enough. This is the gate for the whole
   language.
3. **The runtime prototype**: stackful tasks, measured on Windows and Linux
   ([07-concurrency](07-concurrency.md) §7.11).
4. **Front end through MIR and the interpreter, with first native code**:
   `zaken check` and `zaken run` via the interpreter; the M2 language subset
   through LLVM `release` and both debug candidates; the backend shoot-out;
   the first domain benchmarks and their regression gate (M2, D-191). Release
   is LLVM from here on, so MIR and codegen mistakes surface while cheap.
5. **The debug backend and the linker path for the whole language**: native
   executables with the runtime.
6. **Std breadth**, driven by a flagship program that grows every milestone.
7. **Generators and the build program.**
8. **Release completion**: PGO, full debug information, every domain at its
   band.
9. **LSP and MCP servers** over the same cache. The JSON diagnostic contract
   exists from step 4.

## 11.10 Process rules

These rules come from Buk's history (research/02 §10.2).

1. **Breadth first, with a program milestone every two weeks.** No
   precision-only or performance-only sprint while the flagship program lacks a
   basic capability.
2. **Write the semantics table before the checker**, and derive the generator
   from the same table.
3. **Keep evidence out of git.** Logs, measurement dumps and review transcripts
   go to a local evidence store outside the repository (`.zaken-dev/evidence/`,
   kept for 90 days). Only a one-line summary is committed. Buk's `roadmap/assessments` holds
   6,029 files; its text alone is about 5.57M lines (about 21 times the
   compiler), of which 1.30M are `.fs` copies and 2.19M JSON, besides binaries.
4. **Review proportional to risk, measured by defects found.** One reviewer by
   default. Three only for the soundness core: the catalog, the borrow checker,
   `unsafe` Std code and the runtime. Record which layer found each defect. A
   test layer can be retired only after it has run for at least three phases
   and found nothing; new layers take time to mature, and in Buk the reviewers
   found the defects.
5. **When a second defect of the same class appears, stop fixing routes and
   redesign.** Buk fixed one borrow member route by route through six review
   rounds (audit RC7).
6. **Instruction files carry measured numbers or none.** Buk's context file
   quotes a 168K-line compiler (it is 259K) and suite times two to three times
   below the measured ones.
7. **One writer per owner module per wave**, so parallel agents never edit the
   same 3,000-line file.
8. **The decision log stays short.** One line per ruling, with a link to its
   rationale. Buk's is one 562 KB file.
