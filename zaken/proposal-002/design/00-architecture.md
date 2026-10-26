# Zaken engineering design: master architecture

This is the engineering specification the Zaken compiler, runtime, standard
library and tools are built against. The proposal chapters
([../README.md](../README.md)) say **what** Zaken is and **why**. These design
documents say **how** it is built:
- which crate owns each fact;
- what each IR may and may not contain;
- which invariants hold at each boundary;
- what each milestone delivers, and how a reviewer checks it.

**Rule zero.** A change to the compiler, runtime or Std must name the design
IDs it delivers or touches. Reviewers check the change against those IDs. A
change that breaks an invariant without first amending this design is rejected,
whatever its tests say. Drift is caught at the point where it starts.

Status: final design for approval (decision record: [../17-open-questions.md](../17-open-questions.md)). Implementation language: **Rust**
(owner decision, 26 October 2026).

## 1. Goals and non-goals of the implementation

**Goals:**
- A compiler that is fast from the first commit, on the targets of
  [../12-performance.md](../12-performance.md).
- Code generated for Zaken programs that is competitive with Rust and C at
  release, and fast to produce at debug.
- One producer per fact.
- No IR that clones another IR.
- No library code inside the compiler.
- Every subsystem small enough for one agent to hold its owner module in
  context. That means files of at most 1,500 lines and functions of at most
  200 lines.
- A standard library written in Zaken from the first native milestone, which
  grows with the language and is never rewritten wholesale.

**Non-goals for 1.0:**
- Self-hosting.
- In-place binary patching.
- A custom code generator replacing LLVM for release builds.
- Cross-compilation beyond the four host targets: x86_64 Windows, x86_64 and
  aarch64 Linux, aarch64 macOS.
- Language-server features beyond those in [11-diagnostics-tooling](11-diagnostics-tooling.md).

## 2. Workspace layout

A Rust workspace of eight crates. The dependency direction is fixed and
checked: a crate may depend only on crates to its left.

```
zaken_base ← zaken_diag ← zaken_syntax ← zaken_sema ← zaken_mir ← zaken_codegen ← zaken_driver
                                                                   ↖ zaken_interp (depends on zaken_mir)
```

| Crate | Owns | Must not contain |
| --- | --- | --- |
| `zaken_base` | IDs (`u32` newtypes), arenas, the interner, `Span`/`FileId`, content hashing (BLAKE3), the parallel work pool, budgets and counters | Any language concept |
| `zaken_diag` | The diagnostic data model, codes, the JSON schema, renderers, the explain database | Analysis logic |
| `zaken_syntax` | Lexer, parser, lossless syntax tree, AST views, formatter | Name resolution or types |
| `zaken_sema` | Module index, name resolution, signatures, type properties (including `instance_props`), the `.zki` container with its `api` and `tooling` sections and hashing, the `.zki` reader, body type checking, generics checking, HIR | MIR or any flow analysis. The `layout` payload comes from `zaken_sema::layout`, the `inline`/`comptime` payloads from `zaken_mir::zki_body`, and `zaken_driver` assembles the file. |
| `zaken_mir` | MIR data structures, HIR→MIR lowering, the operation catalog (generated), every MIR analysis (moves, drops, borrows, must-finish, try, concurrency), monomorphization | Code generation, or the interpreter's execution |
| `zaken_interp` | The MIR interpreter (its `execute` matches every catalog operation), its emulated heap with provenance, compile-time evaluation, reflection, quote and splice materialization, the dynamic oracle mode | Static analysis |
| `zaken_codegen` | ABI and layout lowering, the Cranelift and LLVM backends, object writing, partitioning, linker invocation | Semantic decisions |
| `zaken_driver` | The query engine, the persisted cache, the CLI, the daemon, LSP and MCP servers, the test runner, the formatter command | Any semantic rule |

The runtime (scheduler, stacks, I/O poller, timers) is **Zaken code in Std**
([10-runtime](10-runtime.md)). The compiler contributes only intrinsics (stack switch, atomics, the thread slot) and the stack-probe codegen contract; the full list of 25 intrinsics and 20 lang items is in [12-std](12-std.md).

## 3. Pipeline, products and keys

| Stage | Owner | Input | Product | Unit and key | Parallel |
| --- | --- | --- | --- | --- | --- |
| S1 Parse | `zaken_syntax` | file bytes | syntax tree | file; content hash | per file |
| S2 Index | `zaken_sema::index` | syntax trees of a module | declaration table | module; hash of declaration headers | per module |
| S3 Signatures | `zaken_sema::sig` | declaration tables, imported `.zki` | resolved signatures, type properties, `.zki` sections | exported item; per-item `api`/`layout`/`inline`/`comptime` hashes | per module-graph wave |
| S4 Bodies | `zaken_sema::check` | signatures (read-set recorded) | HIR per function | function; syntax hash plus read-set hashes | per function |
| S5 Lower | `zaken_mir::lower` | HIR | MIR per function | function; HIR hash | per function |
| S6 Analyses | `zaken_mir::analysis::*` | MIR | facts plus diagnostics | function; MIR hash plus callee signature hashes plus the digest of type properties read (`props_digest`, carried from HIR) | per function |
| S7 Evaluate | `zaken_interp` | MIR of the callee closure | constants, generated declarations | evaluation; MIR hashes, facts read, inputs | per key |
| S8 Instantiate | `zaken_mir::mono` | checked MIR plus type arguments | specialized MIR | instance; body hash, type arguments, layout hashes read | per instance |
| S9 Codegen | `zaken_codegen` | specialized MIR | object code | partition (stable by item hash); its members' hashes plus options read | per partition |
| S10 Link | `zaken_codegen::link` | objects | executable | program | linker-parallel |

Two stages need more than syntax:
- **S3** runs compile-time evaluation (S7) only on **upstream** modules' checked
  MIR. Its type properties come from type definitions.
- **S7** can be demanded by S3 or S4.

No other stage depends on another body. `zaken_driver` schedules everything as
demand-driven queries over these keys
([01-driver-query-cache](01-driver-query-cache.md)).

## 4. The IRs

| IR | Owner | What it is | What it must not contain |
| --- | --- | --- | --- |
| **Syntax tree** | `zaken_syntax` | Lossless green tree, keeping trivia and error nodes, plus typed AST views over it | Resolution results |
| **HIR** (typed tree) | `zaken_sema` | One per function body. Every expression has a resolved type. Calls are resolved to declarations, method or interface members, and instances. Generic arguments are explicit. `for`, `if … is`, `try`, `?.`, `??`, `!`, `$"…"` and `take p with {}` are desugared; `match` stays a node, with exhaustiveness checked in S4. Temporaries are explicit. | Control-flow graphs, drops, loans, positions inside semantic data (spans live in a side table) |
| **MIR** | `zaken_mir` | One per function. A control-flow graph of basic blocks over **places** (local, field path, index, deref) and **operations** from the catalog, with explicit moves, copies, borrows, drops (after elaboration), failure edges, cancellation points, and calls with argument modes | Source syntax, unresolved names, implicit conversions |

Invariant classes for each IR are in its owner document:
- HIR: [04-types-hir](04-types-hir.md);
- MIR: [05-mir](05-mir.md).

**The budget is two IRs between syntax and the backend.** Adding a third needs
an amendment to this document that states what it lowers. Buk's HIR was a
47-case clone of its 47-case bound tree.

## 5. The fact registry (one producer per fact)

| Fact | Sole producer | Representation | Readers |
| --- | --- | --- | --- |
| Declarations of a module | S2 `index` | `DeclTable` | S3, tools |
| Resolved signatures, modes, `from` sets, error sets | S3 `sig` | `Signature` per item | S4, S6, `.zki`, tools |
| Type properties of declared types: kind, `local`, needs-drop, must-finish | S3 `sig::props` | `TypeProps` per type | S4, S6, S8, S9, `.zki` |
| Type properties of generic **instances** (`?FileWriter` is must-finish, `List[str]` is a view kind), computed from the declared properties and the type arguments | `zaken_sema::props::instance_props`, a pure function of `TypeProps` and arguments; S4, S6 and S8 call it, and `mono` caches its results | `InstanceProps` | S4, S6, S8, S9 |
| Conformance index, per (type, interface). Only present conformances are stored; a lookup that finds nothing is recorded in the reader's read set. | S3 `sig::coherence` | `ConformanceIndex` | S4 |
| Expression types, resolved calls, instances | S4 `check` | HIR | S5, tools |
| Per-operation static semantics: reads, writes, loans, moves, may-fail, may-block, may-panic | the **operation catalog** (`zaken_mir::catalog`, generated from `catalog.toml`) | `OpRow` | every S6 analysis; `zaken_interp`'s oracle mode **checks** observed accesses against the rows (execution semantics live separately in `zaken_interp::execute`, so the check is not circular) |
| Initialization, moves, drop points | S6 `analysis::moves` | `MoveFacts` | `borrow`, `musfinish`, drop elaboration |
| Loans, conflicts, view dependencies of returned values | S6 `analysis::borrow` | `LoanFacts` | diagnostics, tools (`loans-at`) |
| Must-finish obligations | S6 `analysis::musfinish` | `FinishFacts` | diagnostics |
| `try` completeness, error-set flow | S6 `analysis::errors` | `ErrorFacts` | diagnostics |
| Task crossing (`local`, `Shareable`) | S6 `analysis::tasks` | `TaskFacts` | diagnostics |
| Scope regions (what a child task may borrow) | S6 `analysis::borrow` (a loan rule) | part of `LoanFacts` | diagnostics |
| Compile-time values and generated declarations | S7 | `EvalResult` keyed by `EvalKey` | S3, S4 |
| Layout of every type and instance | `zaken_sema::layout` (a pure function of types and target; S9 keeps the per-instance cache and all ABI lowering) | `Layout` | `zaken_interp` (emulated heap, `meta.SizeOf`), the `.zki` `layout` payload, S9 |

**Enforcement** has two parts. Each fact type's constructor is private to its
producer module, so only the producer can build it. The architecture test
(INV-X-3) checks that no other module names the producer's private builder.
Analyses never recompute a fact; they read it.

## 6. Cross-cutting invariants

Every subsystem must preserve these. Subsystem documents add their own,
numbered `INV-<SUB>-n`.

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-X-1 | **Determinism.** Same inputs, same outputs, byte for byte: diagnostics, `.zki`, objects. No hash-map iteration order, time, environment or thread scheduling leaks into a product. | A double-run test on the benchmark suite; a randomized-thread-count test |
| INV-X-2 | **Every product is keyed by the content it read.** No product depends on an input outside its key. | Key-completeness test: mutate each recorded input and check that the product's key changes |
| INV-X-3 | **One producer per fact** (§5) | Architecture test; Rust privacy |
| INV-X-4 | **No catch-all arm** over `HirExpr`, `MirOp`, `TypeKind` or `Decl` in any analysis. Only three places match on `MirOp`: the catalog generator, the interpreter's `execute` and code generation, each exhaustively. | A lint over the source; a review checklist item |
| INV-X-5 | **No body reads another body.** The exception is compile-time evaluation, keyed by MIR hash. | Query-dependency instrumentation |
| INV-X-6 | **Positions never enter semantic or code keys.** Spans live in side tables. | E1 invariant (whitespace edit re-checks 0 bodies) |
| INV-X-7 | **A compiler panic is a bug.** Every internal error gets a regression test in the same change. User errors are diagnostics, never panics. | Fuzzing; the corpus |
| INV-X-8 | **No global mutable state.** Work units receive inputs explicitly. | Code review; the parallel-determinism test |
| INV-X-9 | **Budgets hold:** file and function size, the IR count, the intrinsic count (≤ 25), keyword count, the reference token count, diagnostic codes | The repository check command |
| INV-X-10 | **Library code stays out of the compiler.** The compiler names no Std type except through `@lang` items. There are ≤ 20 lang items, listed in [12-std](12-std.md). | Architecture test |
| INV-X-11 | **Counters are exact.** Every stage counts its units of work (bodies checked, instances made, objects emitted), and the counts are the build-speed gates. | Benchmark invariants E0–E13 |

## 7. Performance by design

Performance is planned, not tuned later:
- **Data layout.**
  - IRs are flat arrays indexed by `u32` IDs, allocated per function or module
    in arenas, with no per-node heap allocation.
  - Names, paths and types are interned.
  - Hot tables are struct-of-arrays where profiling shows it matters.
- **Parallelism.**
  - One work pool (`zaken_base::pool`, work-stealing).
  - Every per-file, per-function, per-instance and per-partition stage is a
    task.
  - Only S3 respects the module graph.
- **Allocation budgets per stage.** Allocation counts per scenario are reported
  by the benchmark harness, and a regression beyond 10% fails the gate. Buk
  allocated 22–25 GB for one 50K-line edit.
- **Self-profiling** is always on. Each stage times itself, and
  `zaken build --timings` prints a stage breakdown and the critical path.
- **Fast paths for debug builds:**
  - Cranelift with line tables only;
  - no MIR optimization passes;
  - instances shared by layout shape only as the post-1.0 optimization of D-Q15.
- **Generated-code quality:**
  - LLVM for release;
  - MIR passes before LLVM limited to the ones that pay: inlining of tiny
    functions, removal of dead drops, simplification of copies;
  - Std hot paths are benchmarked against Rust and C baselines
    ([12-std](12-std.md)).

## 8. Subsystem documents and the template

| File | Subsystem | ID prefix |
| --- | --- | --- |
| [01-driver-query-cache](01-driver-query-cache.md) | Query engine, persisted cache, CLI, daemon | DRV |
| [02-syntax](02-syntax.md) | Lexer, parser, syntax tree, formatter, **the full grammar** | SYN |
| [03-resolve-interfaces](03-resolve-interfaces.md) | Module index, resolution, signatures, type properties, coherence, `.zki` | RES |
| [04-types-hir](04-types-hir.md) | Type checker, inference, generics, **the HIR specification** | TYP |
| [05-mir](05-mir.md) | **The MIR specification**, the operation catalog, lowering | MIR |
| [06-borrowck](06-borrowck.md) | **The view semantics rule table** (≤ 30 rules), the loan analysis, diagnostics | BCK |
| [07-analyses](07-analyses.md) | Moves and drops, must-finish, `try` and error sets, cancellation, task crossing | ANL |
| [08-interp-meta](08-interp-meta.md) | The interpreter, emulated heap, oracle mode, compile-time evaluation, reflection, generators, the build program | INT |
| [09-codegen](09-codegen.md) | Monomorphization, ABI, Cranelift, LLVM, partitions, linking, debug info, FFI | CG |
| [10-runtime](10-runtime.md) | Scheduler, stacks, I/O, timers, cancellation mechanics, `scope` lowering | RT |
| [11-diagnostics-tooling](11-diagnostics-tooling.md) | Diagnostic model, codes, JSON, explain, query, LSP, MCP, formatter integration | DIAG |
| [12-std](12-std.md) | Std architecture, intrinsics and lang items, layer APIs, co-evolution | STD |
| [13-testing](13-testing.md) | Corpus, the lattice generator, oracle harness, fuzzing, benchmark harness | TEST |
| [14-process](14-process.md) | Milestones, the per-milestone deliverables matrix, the review protocol, ownership, failure handling | PROC |
| [15-ffi-unsafe](15-ffi-unsafe.md) | C interop: header import (raw and safe layers), `zaken cc`, the C ABI, linking, exporting to C, callbacks, Win32 metadata bindings; the unsafe operation set, debug checks, oracle mode for unsafe code, sanitizers, `audit` | FFI |

**Every subsystem document has these sections, in this order:**
1. **Purpose and scope**, with an explicit non-goals list.
2. **Owner**: crate and module paths; who may change it (§10).
3. **Interfaces**: inputs and outputs as Rust-level contracts (types and
   functions), plus the facts produced and read (§5).
4. **Data structures**: for IR owners, the complete node list.
5. **Invariants** `INV-<SUB>-n`: each testable, each naming how it is checked.
6. **Requirements** `REQ-<SUB>-n`: functional and performance, each with a
   measure.
7. **Algorithms**: the chosen algorithm for each job, with complexity, and the
   rejected alternatives.
8. **Failure modes** `FAIL-<SUB>-n`: what can go wrong, how it shows, how it is
   detected, and the response. Wrong code, internal error, false rejection and
   performance cliff are separate classes.
9. **Deliverables** `DEL-<SUB>-M<k>-n` per milestone, with acceptance criteria.
10. **Tests**: which corpus families, lattice axes and benchmark scenarios cover
    this subsystem.
11. **Review checklist**: what a reviewer verifies in every change to this
    subsystem.
12. **Open items**: must be empty at approval, or each item names its decision
    in [../17-open-questions.md](../17-open-questions.md).

## 9. Milestones (summary; details in [14-process](14-process.md))

| Milestone | Roadmap phase | Ends with |
| --- | --- | --- |
| M0 Foundations | 0 | The workspace, `zaken_base`, `zaken_diag`, budgets and the repository check command; the benchmark harness skeleton; the corpus runner |
| M1 Core validation | 1 | Zaken-0 rule table frozen; borrow prototype plus lattice plus oracle on a toy IR; runtime prototype measured |
| M2 Front end | 2a | Parser, formatter, index, signatures, `.zki`, HIR, MIR, moves and drops, interpreter, minimal `const` |
| M3 Analyses | 2b | Borrow, must-finish, errors and task analyses on real MIR; lattice and oracle on real MIR; T1–T3 |
| M4 Native and Std core | 3 | Cranelift, link, runtime in Std, Std layer 1, minimal reflection and `quote`, basic derive (D-57); flagship 1 (bsum, wordfreq); T4/T7/T8/T14 |
| M5 Metaprogramming and services | 4 | Full reflection, module splices, json derive, the build program, Std layer 2; flagship 2 (TCP service); T6/T9 |
| M6 Release and tools | 5 | LLVM, LSP/MCP, `api diff`, Std layer 3; flagship 3; T5, T10–T15 |
| M7 1.0 | 6 | The mechanized Zaken-0 proof, the edition policy, the registry, generated docs |

## 10. Ownership, review and change control

- **Owner modules.** Each subsystem document names its owner modules. In a
  wave, only one writer edits an owner module. Parallel work happens across
  owners, never inside one.
- **Every change states:**
  - the `DEL` IDs it delivers;
  - the `INV` and `REQ` IDs it touches;
  - the tests that cover them.

  A change with no design ID is either a test, a refactor that preserves every
  invariant, or a design amendment first.
- **Review tiers** ([14-process](14-process.md)):
  - one reviewer by default;
  - three for the soundness core: catalog, borrow, drops, the interpreter's
    provenance model, `unsafe` Std and the runtime.

  Reviewers check the change against its IDs and run the subsystem's review
  checklist. They report which layer found each defect.
- **Design amendments** change a design document before the code. They need
  the same review tier as the code they enable. The decision log keeps one line
  per amendment.
- **Failure handling.** A second defect of the same class in a subsystem stops
  route fixes. The owner writes a design amendment or a new invariant with a
  test first (lesson RC7 from Buk's audit).

## 11. Std, dogfood and the compiler evolve together

These rules prevent Buk's pattern of a disposable Std over a moving language
with library code in the compiler:
1. **Std is written in Zaken from M4 and is never thrown away.** Every Std
   module is written only against language features frozen at an earlier
   milestone. A language change that affects existing Std code migrates that
   code in the same change.
2. **Containers, strings, the scheduler and I/O are library code from the
   start.** The compiler offers at most 25 intrinsics and at most 20 lang items
   (`Drop`, `Iterator`, `Cursor`, `Option`, `Result`, `Eq`, `Ordered`, `Add`…),
   each listed with its reason in [12-std](12-std.md). Adding one needs a design
   amendment with an irreducibility argument.
3. **Each milestone's flagship program is written against that milestone's Std
   and reports its friction.** A friction log entry names the Std or language
   item that resolves it (Buk's `PAIN-POINTS.md` practice, kept). An entry
   older than two milestones is a gate failure.
4. **Std APIs go through a naming and design review** before they become
   exported. Exported Std items are frozen at the milestone that publishes
   them; later changes go through `api diff` and the edition policy.
5. **Std is precompiled and shipped with the toolchain.** Its `.zki` and objects
   are part of the cache from the first native milestone, so programs never
   recompile Std (T14 ≤ 20 ms).
