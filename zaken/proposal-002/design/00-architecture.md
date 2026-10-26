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
(owner decision, 26 October 2026; fallback D-291).

## 1. Goals and non-goals of the implementation

**Goals:**
- A compiler that is fast from the first commit, on the targets of
  [../12-performance.md](../12-performance.md).
- Generated code competitive with Zig and Rust in every domain of the
  pre-registered suite ([09-codegen](09-codegen.md) §10.2) at release, and fast
  to produce at debug (D-94). Build speed and runtime speed are equal
  priorities, separated by build profiles instead of traded against each other.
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

A Rust workspace of thirteen library crates and three binaries (D-197). The
allowed dependency edges are fixed and checked (TEST-A3); no other edge
exists.

```text
zaken_base ← zaken_diag ← zaken_syntax ← zaken_sema ← zaken_mir ← zaken_interp
                                                              ↖ zaken_codegen ← zaken_llvm
zaken_driver  ← depends on zaken_sema, zaken_mir, zaken_interp, zaken_codegen, zaken_llvm
zaken_tools, zaken_server, zaken_testkit  ← each depends on zaken_driver
zaken_lattice ← depends only on zaken_base and zaken_diag; zaken_testkit depends on it
binaries:  zaken (crate zaken_cli: tools, server, testkit)   gen_catalog (none)   xtask (none)
```

| Crate | Owns | Must not contain |
| --- | --- | --- |
| `zaken_base` | IDs (`u32` newtypes, `IdxVec`), arenas, the interner, `Span`/`FileId`, content hashing (BLAKE3: `Hash128`, `Hash256`), the parallel work pool, budgets and counters | Any language concept |
| `zaken_diag` | The diagnostic data model, codes, the JSON schema, renderers, the explain database | Analysis logic |
| `zaken_syntax` | Lexer, parser, lossless syntax tree, AST views, formatter | Name resolution or types |
| `zaken_sema` | Module index, name resolution, signatures, type properties (`zaken_sema::props`, including `instance_props`), coherence (`zaken_sema::coherence`), layout (`zaken_sema::layout`), lang items, the `.zki` container with its `api`, `layout`, `collect` and `tooling` sections and hashing, the `.zki` reader, body type checking, generics checking, HIR | MIR or any flow analysis |
| `zaken_mir` | MIR data structures, the reader traits, HIR→MIR lowering, the operation catalog (generated), every MIR analysis (moves, drops, borrows, must-finish, errors, tasks), `zki_body` (the `inline`/`comptime` payloads), monomorphization and the release MIR passes | Code generation, or the interpreter's execution |
| `zaken_interp` | The MIR interpreter (its `execute` matches every catalog operation), its emulated heap with provenance, compile-time evaluation, reflection, quote and splice materialization, the dynamic oracle mode | Static analysis |
| `zaken_codegen` | ABI and layout lowering, the attribute table, partitioning, symbols, the debug backend if the M2 shoot-out keeps Cranelift (D-191), debug information, object writing, linking | Semantic decisions; LLVM |
| `zaken_llvm` | The LLVM backend over the C API, the release pipelines, ThinLTO, PGO; `zaken_llvm::sys` is the only `unsafe` FFI wrapper | Semantic decisions |
| `zaken_driver` | The query engine (`engine`), provider implementations (`db`), the persisted cache (`store`), inputs, timings, generated files, build actions and the bundled-clang bridge (`cc`) | Any semantic rule; commands and servers |
| `zaken_tools` | `zaken query`, `outline`, `api diff`, `audit`, `doc`, `explain` and the formatter command | Query-engine internals |
| `zaken_server` | The daemon, local socket and CLI forwarding, file watching, the LSP and MCP servers | Commands other than serving |
| `zaken_testkit` | The test runner, the corpus runner, the oracle, differential and fix-it drivers, the benchmark harness and generator, the repository gates (`zaken dev`) | The lattice reference model |
| `zaken_lattice` | The lattice generator and its independent reference model (13 INV-TEST-3, enforced by the crate boundary) | Any compiler crate dependency beyond `zaken_base` and `zaken_diag` |
| `zaken_cli` (binary `zaken`) | Argument parsing and command dispatch | Logic of any command |
| `gen_catalog` (binary) | Generates the catalog's Rust files from `catalog.toml` (05 §4.8.2) | A dependency on any compiler crate |
| `xtask` (binary) | Repository automation: syntax code generation (02), running `gen_catalog` and the repository check | A dependency on any compiler crate |

**Moves from the earlier single driver crate.** Documents that name a former
`zaken_driver` module mean the crate in this table:
`zaken_driver::{engine, db, store, inputs, timings, genfiles, actions, cc}`
stay in `zaken_driver`; `cli` is `zaken_cli`; `daemon`, `lsp` and `mcp` are
`zaken_server`; `query`, `outline`, `api_diff`, `audit` and `doc` are
`zaken_tools`; `test_runner`, `testkit` and `dev` are `zaken_testkit`, except
`testkit::lattice`, which is `zaken_lattice`; `zaken_codegen::llvm` is
`zaken_llvm`.

**Rebuild scope (D-197).** Cargo re-checks an edited crate and every crate
downstream of it; rustc's incremental cache makes each downstream re-check
mostly a cache load. The number of crates re-checked after an edit, N,
including the edited crate:

| Edited crate | N | Edited crate | N |
| --- | ---: | --- | ---: |
| `zaken_base` | 14 | `zaken_codegen` | 7 |
| `zaken_diag` | 13 | `zaken_interp`, `zaken_llvm` | 6 |
| `zaken_syntax` | 11 | `zaken_driver` | 5 |
| `zaken_sema` | 10 | `zaken_lattice` | 3 |
| `zaken_mir` | 9 | `zaken_tools`, `zaken_server`, `zaken_testkit` | 2 |

The gates are: `cargo check -p <crate>` ≤ 1.5 s after a one-file body edit
(the writer's inner loop, which re-checks one crate), and workspace
`cargo check` ≤ 3 s after a one-file body edit in `zaken_mir` or `zaken_sema`,
the most frequently edited crates (**E**; measured at M0 on the synthetic
workspace, DEL-MIR-M0-2). A miss triggers D-291's structural fallback, never a
language switch.

**Where Rust compile time and LLVM costs bite** (R8-8):

| Site | Cost | Mitigation |
| --- | --- | --- |
| Downstream re-checks | N rustc invocations after an edit low in the DAG | Agents check one crate (`cargo check -p`); crates stay below about 40K lines (**U**); crate interfaces are `dyn` reader traits, so downstream crates instantiate no upstream generics (11 §11.1) |
| Relinking the `zaken` binary | A statically linked LLVM dominates the link of every driver rebuild | The dev profile links LLVM as a shared library and uses lld (mold on Linux) as Rust's linker, with `debug = "line-tables-only"` and unpacked split debug info; shipped toolchains link statically |
| Test binaries | Every integration-test file is a separate binary and link | One integration-test binary per crate; the corpus runs through the one prebuilt `zaken` binary (11 §11.8) |
| Proc macros and build scripts | They run on clean builds and serialize the build graph | None in compiler crates; generated code (catalog, syntax kinds) is committed and checked fresh (05 §4.8.2, TEST-A10) |
| LLVM and Cranelift dependency builds | Minutes on a cold build | Built once per toolchain pin; one shared Cargo target directory per machine across worktrees |
| Release builds of the toolchain | Whole-program LTO of the compiler | Only for shipped toolchains (`codegen-units = 1`, thin LTO); never in the development loop |

## 3. Pipeline, products and keys

| Stage | Owner | Input | Product | Unit and key | Parallel |
| --- | --- | --- | --- | --- | --- |
| S1 Parse | `zaken_syntax` | file bytes | syntax tree | file; content hash | per file |
| S2 Index | `zaken_sema::index` | syntax trees of a module | declaration table | module; hash of declaration headers | per module |
| S3 Signatures | `zaken_sema::sig` | declaration tables, imported `.zki` interfaces | resolved signatures, type properties, layouts, the `.zki` `api`/`layout`/`collect`/`tooling` sections (`ModuleInterface`), generated declarations (`GenDecls`) | exported item; per-item `api` and `layout` hashes | per module-graph wave |
| S4 Bodies | `zaken_sema::check` | signatures (read set recorded) | HIR per function | function; syntax hash plus read-set hashes | per function |
| S5 Lower | `zaken_mir::lower` | HIR | Built MIR per function | function; HIR hash (which includes `props_digest`), the reader calls recorded, `LowerOptions` | per function |
| S6 Analyses | `zaken_mir::analysis::*` | MIR | facts plus diagnostics; Elaborated MIR (`analysis::drops`) | function; MIR hash plus callee signature hashes plus `props_digest` | per function |
| S6b Interface bodies | `zaken_mir::zki_body` | Elaborated MIR of the `inline` and `comptime` closure members | the `.zki` `inline`/`comptime` sections (`ModuleBodies`, D-200) | exported item; per-item `inline`/`comptime` hashes | per module |
| S7 Evaluate | `zaken_interp` | MIR of the callee closure | constants, generated declarations | evaluation; MIR hashes, facts read, inputs | per key |
| S8 Instantiate | `zaken_mir::mono` | checked MIR plus type arguments | specialized MIR | instance; body hash, type arguments, layout and props hashes read (D-205) | per instance |
| S9 Codegen | `zaken_codegen`, `zaken_llvm` | specialized MIR | object code or bitcode | partition (stable by item hash); its members' hashes plus options read | per partition |
| S10 Link | `zaken_codegen::link` | objects | executable | program; `LinkKey` (linker identity, arguments, input hashes) | linker-parallel |

Three stages need more than syntax:
- **S3** runs compile-time evaluation (S7) only on **upstream** modules' checked
  MIR (their `comptime` sections). Its type properties come from type
  definitions.
- **S7** can be demanded by S3 or S4.
- **S6b** waits for S6 of the closure members only. Importers' S4 reads only
  `ModuleInterface`, so importers start as soon as S3 of their imports is done;
  their S7 waits for `comptime` and their S8 for `inline` (D-200).

No other stage depends on another body. `zaken_driver` schedules everything as
demand-driven queries over these keys
([01-driver-query-cache](01-driver-query-cache.md)).

## 4. The IRs

| IR | Owner | What it is | What it must not contain |
| --- | --- | --- | --- |
| **Syntax tree** | `zaken_syntax` | Lossless green tree, keeping trivia and error nodes, plus typed AST views over it | Resolution results |
| **HIR** (typed tree) | `zaken_sema` | One per function body. Every expression has a resolved type. Calls are resolved to declarations, method or interface members, and instances. Generic arguments are explicit. The desugarings are listed once, in [04-types-hir](04-types-hir.md) §7.6; `match` stays a node, with exhaustiveness checked in S4. Temporaries are explicit. | Control-flow graphs, drops, loans, positions inside semantic data (spans live in a side table) |
| **MIR** | `zaken_mir` | One per function. A control-flow graph of basic blocks over **places** (local, field path, index, deref) and **operations** from the catalog, with explicit moves, copies, borrows, drops (after elaboration), failure edges, cancellation points, and calls with argument modes. It preserves every fact the optimizer needs (D-193). | Source syntax, unresolved names, implicit conversions |

Invariant classes for each IR are in its owner document:
- HIR: [04-types-hir](04-types-hir.md);
- MIR: [05-mir](05-mir.md), which also defines every MIR type in Rust form.

**The budget is two IRs between syntax and the backend.** Adding a third needs
an amendment to this document that states what it lowers. Buk's HIR was a
47-case clone of its 47-case bound tree.

## 5. The fact registry (one producer per fact)

Each row names the fact's type, its sole producer, its consumers, the key that
identifies it, and whether the persisted cache keeps it (01 §4). "Memory"
means recomputed or held in memory only.

| Fact | Type | Sole producer | Consumers | Key | Persistence |
| --- | --- | --- | --- | --- | --- |
| Syntax tree of a file | `GreenTree` | S1 `zaken_syntax::parse` | S2, S4 (through the item subtree), tools | file content hash | memory (reparsing is cheaper than decoding) |
| Declarations of a module | `DeclTable` | S2 `zaken_sema::index` | S3, tools | hash of the module's declaration headers | persisted |
| Resolved signatures, modes, `from` sets, error sets | `Signature` | S3 `zaken_sema::sig` | S4 (`SigEnv`), S5 and S6 (`SigReader`), `.zki` `api`, tools | item header hash and the imported `api` hashes read | persisted |
| Type properties of declared types: kind, `local`, needs-drop, must-finish, `Interior`, cancellation case | `TypeProps`, `PropsScheme` | S3 `zaken_sema::props` | S4, S5, S6 (`PropsReader`), S8, S9, `.zki` `api` | type definition and its field types' props | persisted |
| Type properties of generic **instances** | `InstanceProps` | the pure function `zaken_sema::props::instance_props` of `PropsScheme` and arguments; `zaken_mir::mono` caches it | S4, S6, S8, S9 | (props scheme hash, normalized type arguments) | memory |
| **The props digest of a body** | `Hash256`, the field `props_digest` of `HirBody` and of `MirBody` | S4 `zaken_sema::check`, computed when the `HirBody` is finished (04 INV-TYP-13); copied unchanged by S5 | S5 and S6 keys (a needs-drop, `local` or kind flip of any type the body mentions re-lowers and re-analyses it); `zaken_mir::mono` does not read it: instances record their own `props_read` (D-205) | itself a key: BLAKE3 over the sorted (`StableItemKey`, props hash) pairs of every nominal type in the body's expression, pattern and local types, including types nested in type arguments | inside MIR, persisted |
| Conformance index, per (type, interface); only present conformances are stored, and a lookup that finds nothing is recorded in the reader's read set | `ConformanceIndex` | S3 `zaken_sema::coherence` | S4 | the coherence entries of the owning packages | persisted |
| Layout of every type and instance | `Layout` | `zaken_sema::layout`, a pure function of types and target (D-56) | `zaken_interp` (emulated heap, `meta.SizeOf`), the `.zki` `layout` payload, S8, S9 (`abi` caches per instance) | type definition, target | persisted for exported types (`.zki`); memory otherwise |
| Expression types, resolved calls, instances | `HirBody` | S4 `zaken_sema::check` | S5, tools | syntax hash, owner signature hash, read-set digest | memory |
| Control flow, places, temporaries | `MirBody` (phase `Built`) | S5 `zaken_mir::lower` | S6 analyses, the oracle | the S5 key (§3) | memory |
| Per-operation static semantics | `OpRow` | the **operation catalog** (`zaken_mir::catalog`, generated from `catalog.toml`) | every S6 analysis; `zaken_interp`'s oracle **checks** observed accesses against the rows (execution lives in `zaken_interp::execute`, so the check is not circular); code generation | the catalog file's hash, fixed per compiler build | compiled into the compiler |
| Initialization, moves, drop points | `MoveFacts` | S6 `analysis::moves` | `borrow`, `musfinish`, `drops` | the S6 key | memory |
| Elaborated MIR | `MirBody` (phase `Elaborated`) | S6 `analysis::drops` (07 §2, §7.2) | the interpreter's run mode, S6b, S8, S9 | MIR hash, `MoveFacts` | persisted (checked MIR) |
| Loans, conflicts, view dependencies of returned values, scope regions | `LoanFacts` | S6 `analysis::borrow` | diagnostics, tools (`loans-at`) | the S6 key | memory |
| Must-finish obligations | `FinishFacts` | S6 `analysis::musfinish` | diagnostics | the S6 key | memory |
| `try` completeness, error-set flow | `ErrorFacts` | S6 `analysis::errors` | diagnostics | the S6 key | memory |
| Task crossing (`local`, `Shareable`) | `TaskFacts` | S6 `analysis::tasks` | diagnostics | the S6 key | memory |
| Compile-time values | `EvalResult` | S7 `zaken_interp` | S3, S4 | `EvalKey` | persisted |
| Generated declarations (splice outputs, members of constructed declarations) | `GenOutput`, `GenDecls` | S3 `zaken_sema::sig`, from `EvalResult`s (03 §4.3, D-178) | S3, S4, tools (`zaken expand`) | the site's result hash; the module's header hash and evaluator version | persisted |
| `.zki` interface sections | `ModuleInterface` | S3, assembled by `zaken_driver` from `zaken_sema` and `zaken_sema::layout` payloads | importers' S3 and S4 | per-item `api` and `layout` hashes | persisted |
| `.zki` body sections | `ModuleBodies` | S6b `zaken_mir::zki_body` | importers' S7 (`comptime`) and S8 (`inline`), release `inline_tiny` | per-item `inline`/`comptime` hashes (03 §4.7) | persisted |
| The instance set | `InstanceSet` | S8 `zaken_mir::mono` | S9 | roots, body hashes, type arguments, `props_read`, layouts read | memory |
| Allocation sites per instance (site, allocator type, operation) | `AllocSites` | S8 `zaken_mir::mono` (16 §3.8, INV-MEM-10) | `zaken audit memory`, `zaken query alloc-sites` | the instance key | memory |
| Objects and bitcode | `EmittedObject` | S9 `zaken_codegen`, `zaken_llvm` | S10 | `ObjectKeyInputs` (09 §4) | persisted |
| Line objects | `EmittedObject` | S9 `zaken_codegen::debuginfo` | S10 | the file's line starts and its functions' line maps | persisted |
| Executable | file | S10 `zaken_codegen::link` | the user | `LinkKey` (09 §4) | the output file |
| Diagnostics | `Diagnostic` | the stage that detects them (one reporter per code, D-63) | renderers, LSP, MCP | the producing stage's key | persisted per module |

**Enforcement** has two parts. Each fact type's constructor is private to its
producer module, so only the producer can build it. The architecture test
(INV-X-3, TEST-A1 over `design/facts.toml`, which mirrors this table) checks
that no other module names the producer's private builder, and that every row
has a producer, at least one consumer and a key. Analyses never recompute a
fact; they read it.

### 5.1 Subsystem interfaces

For each arrow of the pipeline, the types that cross it and the invariants that
hold at the crossing. This table is the anti-drift contract between writers:
a change to a row's types is a design amendment to both owners.

| From → to | Types exchanged | Invariants at the boundary |
| --- | --- | --- |
| S1 → S2, S4 | `GreenTree`, per-item `header_hash` and `semantic_hash` (02 §3.3) | Lossless; positions excluded from every hash (INV-X-6) |
| S2 → S3 | `DeclTable` | Complete for the module; no bodies read |
| S3 → S4 | `Signature`, `TypeDef`, `PropsScheme`, `ConformanceIndex`, `LangItemTable`, through `SigEnv` (04 §3.3) | Every call recorded in the `ReadRecorder` (04 §3.4); absent members and conformances recorded too |
| S3 → importers | `ModuleInterface` (`.zki` `api`, `layout`, `collect`, `tooling`) | Per-item hashes; no MIR (D-200); only present conformances stored |
| S4 → S5 | `HirBody` (and `HirSpans`, not hashed) | Fully typed (INV-TYP-1); desugared per 04 §7.6; one `FailSite` per fallible call with its `FailHandling`; `props_digest` set; arguments in declaration order |
| S5 → S6 | `MirBody` (`Built`), `MirSpans` | Verifier-clean (INV-MIR-1 to 21); no positions in the body |
| S6 → S8, S9, the interpreter | `MirBody` (`Elaborated`), facts | INV-MIR-8 phase rules; facts built only by their producers (INV-X-3) |
| S6b → importers | `ModuleBodies` (`.zki` `inline`, `comptime`) | Stable keys only; `decode ∘ encode` is the identity (05 §4.9) |
| S3, S4 ↔ S7 | `EvalRequest`, `EvalResult` | `EvalKey` complete; evaluation hermetic (08 §8.10); only upstream modules' MIR |
| S8 → S9 | `InstanceSet`, `InstanceMir` | Only the changes INV-MIR-16 allows; `props_read` and layouts read recorded |
| S9 → S10 | `EmittedObject`, line objects | Keyed by what they read (INV-CG-6); deterministic (INV-CG-8) |
| S10 → user | the executable and its debug file | Keyed by `LinkKey`; written atomically (INV-CG-26) |
| catalog → S6, interpreter, codegen | `OpRow`, `MirOp`, the generated `InterpOps` and `CodegenOps` traits | Every node maps to one row and every row to both traits (INV-MIR-13) |
| `zaken_driver` ↔ every stage | `SigEnv`, `EvalEnv` (04); `SigReader`, `PropsReader`, `TypeReader`, `MirQuery` (05 §3.4); `CodegenQuery` (09 §3.1) | Every call is a recorded read that enters the caller's key (INV-X-2) |

## 6. Cross-cutting invariants

Every subsystem must preserve these. Subsystem documents add their own,
numbered `INV-<SUB>-n`.

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-X-1 | **Determinism.** Same inputs, same outputs, byte for byte: diagnostics, `.zki`, objects. No hash-map iteration order, time, environment or thread scheduling leaks into a product. | A double-run test on the benchmark suite; a randomized-thread-count test |
| INV-X-2 | **Every product is keyed by the content it read.** No product depends on an input outside its key. | Key-completeness test: mutate each recorded input and check that the product's key changes |
| INV-X-3 | **One producer per fact** (§5) | Architecture test; Rust privacy |
| INV-X-4 | **No catch-all arm** over `HirExpr`, `MirOp`, `TypeKind` or `Decl` in any analysis. Only three places match on `MirOp`: the catalog generator's output, the interpreter's `execute` and code generation, each exhaustively. | A lint over the source (TEST-A2); a review checklist item |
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
  allocated 22.5 GB for one 50K-line CLI edit (its gate, row 135).
- **Self-profiling** is always on. Each stage times itself, and
  `zaken build --timings` prints a stage breakdown and the critical path.
- **Debug builds optimize build latency:** the debug backend chosen at M2
  (D-191) with line tables only, and no MIR optimization passes.
- **Release builds optimize the binary (D-94, D-193):**
  - LLVM from M2, with ThinLTO, `O3` and a target CPU (D-192);
  - the frontend preserves facts and emits optimizable IR: four MIR passes
    that each do what LLVM cannot recover, the IR-shape invariants, and borrow
    facts as LLVM attributes ([09-codegen](09-codegen.md) §7.6–§7.8);
  - the domain suite and its regression gate from M2 (09 §10.2).
- Sharing instances by layout shape is a post-1.0 optimization (D-Q15).

## 8. Subsystem documents and the template

| File | Subsystem | ID prefix |
| --- | --- | --- |
| [01-driver-query-cache](01-driver-query-cache.md) | Query engine, persisted cache, CLI, daemon | DRV |
| [02-syntax](02-syntax.md) | Lexer, parser, syntax tree, formatter, **the full grammar** | SYN |
| [03-resolve-interfaces](03-resolve-interfaces.md) | Module index, resolution, signatures, type properties, coherence, `.zki` | RES |
| [04-types-hir](04-types-hir.md) | Type checker, inference, generics, **the HIR specification** and the desugarings | TYP |
| [05-mir](05-mir.md) | **The MIR specification** (every MIR type in Rust form), the reader traits, lowering, `zki_body` | MIR |
| [05a-mir-catalog](05a-mir-catalog.md) | The operation catalog of 05 (schema, generation, rows, intrinsics, lang items); same ID space as 05 | MIR |
| [06-borrowck](06-borrowck.md) | **The view semantics rule table** (≤ 30 rules), the loan analysis, diagnostics | BCK |
| [07-analyses](07-analyses.md) | Moves and drops, must-finish, `try` and error sets, cancellation, task crossing | ANL |
| [08-interp-meta](08-interp-meta.md) | The interpreter, emulated heap, oracle mode, compile-time evaluation, reflection, generators, the build program | INT |
| [09-codegen](09-codegen.md) | Monomorphization, ABI, the attribute table, the backends and profiles, partitions, linking, debug info, FFI codegen, the domain benchmark suite | CG |
| [10-runtime](10-runtime.md) | Scheduler, stacks, I/O, timers, cancellation mechanics, `scope` lowering | RT |
| [11-diagnostics-tooling](11-diagnostics-tooling.md) | Diagnostic model, codes, JSON, explain, query, LSP, MCP, formatter integration | DIAG |
| [12-std](12-std.md) | Std architecture, intrinsics and lang items, layer APIs, co-evolution | STD |
| [13-testing](13-testing.md) | Corpus, the lattice generator, oracle harness, fuzzing, benchmark harness | TEST |
| [14-process](14-process.md) | Milestones, the per-milestone deliverables matrix, the review protocol, ownership, failure handling | PROC |
| [15-ffi-unsafe](15-ffi-unsafe.md) | C interop: header import (raw and safe layers), `zaken cc`, the C ABI, linking, exporting to C, callbacks, Win32 metadata bindings; the unsafe operation set, debug checks, oracle mode for unsafe code, sanitizers, `audit` | FFI |
| [16-memory-control](16-memory-control.md) | Memory control: the `in` slot, allocator handle classes, the allocator roster, stack-first containers, task scratch, the zero-heap audit (D-93, D-96, D-104, D-105) | MEM |

**Every subsystem document has these sections, in this order:**
1. **Purpose and scope**, with an explicit non-goals list.
2. **Owner**: crate and module paths; who may change it (§10).
3. **Interfaces**: inputs and outputs as Rust-level contracts (types and
   functions), plus the facts produced and read (§5).
4. **Data structures**: for IR owners, the complete node list, every type
   declared once in Rust form.
5. **Invariants** `INV-<SUB>-n`: each testable, each naming how it is checked.
6. **Requirements** `REQ-<SUB>-n`: functional and performance, each with a
   measure that can fail.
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
12. **Resolved contradictions**: no open item at approval (D-89); each former
    item names the decision in [../17-open-questions.md](../17-open-questions.md)
    that closed it.

## 9. Milestones (summary; details in [14-process](14-process.md))

| Milestone | Roadmap phase | Ends with |
| --- | --- | --- |
| M0 Foundations | 0 | The workspace of §2, `zaken_base`, `zaken_diag`, budgets and the repository check command; the `cargo check` gates measured (D-197); the benchmark harness skeleton; the corpus runner |
| M1 Core validation | 1 | Zaken-0 rule table frozen; borrow prototype plus lattice plus oracle on a toy IR; runtime prototype measured, with the D5 microbenchmarks; the R10-1 fresh-agent test (05 REQ-MIR-12) |
| M2 Front end and first native code | 2a | Parser, formatter, index, signatures, `.zki`, HIR, MIR, moves and drops, interpreter, minimal `const`; native code for the M2 subset through LLVM `release` and both debug candidates; the backend shoot-out; the release pipeline and its goldens; domains D1 and D8 and the regression gate (D-191, D-198) |
| M3 Analyses | 2b | Borrow, must-finish, errors and task analyses on real MIR; lattice and oracle on real MIR; the C classifiers; owned function values; T1–T3 |
| M4 Native and Std core | 3 | The debug backend and LLVM for every catalog row, partitions and the object cache, link, runtime in Std, Std layer 1, minimal reflection and `quote`, basic derive (D-57); flagship 1 (bsum, wordfreq); T4/T7/T8/T14; domains D2–D4 |
| M5 Metaprogramming and services | 4 | Full reflection, module splices, json derive, the build program, Std layer 2; callbacks; flagship 2 (TCP service); T6/T9; domains D5–D7 |
| M6 Release and tools | 5 | PGO and the BOLT decision, full DWARF/PDB, LSP/MCP, `api diff`, Std layer 3; flagship 3; T5, T10–T15; every domain at its band |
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
    provenance model, ABI and the attribute table, `unsafe` Std and the
    runtime.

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
   (`Drop`, `Iterator`, `Cursor`, `Option`, `Result`, `Eq`, `Ordered`,
   `Additive`…), each listed with its reason in [12-std](12-std.md). Adding one
   needs a design amendment with an irreducibility argument.
3. **Each milestone's flagship program is written against that milestone's Std
   and reports its friction.** A friction log entry names the Std or language
   item that resolves it (Buk's `PAIN-POINTS.md` practice, kept). An entry
   older than two milestones is a gate failure.
4. **Std APIs go through a naming and design review** before they become
   exported. Exported Std items are frozen at the milestone that publishes
   them; later changes go through `api diff` and the edition policy.
5. **Std is precompiled and shipped with the toolchain.** Its `.zki`, objects
   and release bitcode are part of the cache from the first native milestone,
   so programs never recompile Std (T14 ≤ 20 ms).
