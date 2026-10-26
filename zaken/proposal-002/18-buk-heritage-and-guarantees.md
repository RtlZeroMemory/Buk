# 18. Buk heritage and guarantees

**Summary.** This chapter answers three questions an owner should ask before
approving Zaken:
1. **What does Zaken keep from Buk?** Most of Buk's ordinary language and its
   best engineering practices (§18.1).
2. **What stops each Buk failure from coming back?** Every root cause, every
   borrow-defect class of the October audit and every process failure maps to a
   Zaken mechanism, a design ID, and a gate or test that catches a regression
   (§18.2).
3. **Can it be built?** Estimated line counts per crate, compared with Buk, the
   estimated Std size per layer, and the critical path (§18.3).

Status: Zaken proposal. **Every size in §18.3 is an estimate**, not a
measurement. Design IDs (`INV-…`, `REQ-…`, `DEL-…`, `TEST-…`) refer to the
engineering design in [design/](design/00-architecture.md). Where a subsystem
document was being written in parallel with this chapter, the reference names
the document and section rather than an ID.

## 18.1 What Zaken inherits from Buk

Buk's feature sources use the conventions of
[research/01-buk-language.md](research/01-buk-language.md): a ledger row name
(`status/language-capabilities.json`), a specification file, or a path in the
Buk repository.

### Language features

| Feature | Buk source | In Zaken | What changed |
| --- | --- | --- | --- |
| Look / Change / Take, with `change` and `take` visible at the call | ledger `lang.ownership-modes`; `language/ownership.md:14-19` | The three modes ([03](03-language.md) §3.5) | `take` on a Copy value just copies; argument passing depends only on the declared mode (04 §4.2) |
| Receiver modes `self`, `change self`, `take self` | `grammar.md:75` | Same | — |
| `take x with { … }`, the consuming product update | `grammar.md:224` | `take p with { … }`, desugared in HIR ([design/00](design/00-architecture.md) §4), plus `p with { … }` for Copy structs (D-30) | — |
| Name-first declarations (`value: T`) | ledger `lang.name-first-declarations` | `func Name(x: T): R`, `name: T` fields | Function shape respelled (03 §3.12) |
| Word operators `and`, `or`, `not` | `grammar.md:211-222` | Same | — |
| Value `if`, block arms, exhaustive `match`, `is`, or-patterns | ledger `lang.value-control`, `lang.pattern-alternatives` | Same | `match` arms use `=>` |
| Typed failure: `fails E`, `fail`, `try`, `catch`, `attempt` | ledger `lang.typed-failure`, `lang.try-marker`; `language/failure.md:42-80` | Same ([05](05-errors.md)) | No `From` conversion on propagation; errors are owned |
| Failure sets `fails A \| B` | ledger `lang.failure-sets` | Same | Bare private `fails` (set inference) removed: P3 |
| `try for` over a failing iterator | `TRYMARKER001.try-for-corpus` | Same (05 §5.6) | — |
| `$"…"` typed interpolation | ledger `lang.interpolation` (FLOAT-001/INTERP-001) | `$"…"` as a lazy `fmt.Text`, checked at compile time, lowered to one non-generic call (08 §8.6a) | No allocation until a `String` is requested |
| One forwarded allocator, `in storage: Allocator` and `in:` | ledger `lang.allocation-routing`; `dogfood/bsum/src/main.buk:22-24,95-113` | `in alloc` and `in: arena` (04 §4.6) | Containers store a counted handle |
| `scratch N as t { }` bounded storage | ledger rows S07 | `mem.Scratch(N)` in Std | A library type, not syntax |
| `@cleanup` (infallible) separate from fallible `Finish` | `language/ownership.md:109-171` | `Drop` plus `@must_finish` types with `Finish(take self)` (04 §4.2) | One attribute; no `use`, no five dispositions |
| `defer` | ledger `lang.lexical-defer-copy-actions` | Same | Must be `fails Never`; runs masked |
| Panic versus Trap; nothing unwinds across C | `language/failure.md:185-204` | `panic` aborts; nothing unwinds anywhere | Trap becomes an implementation detail |
| One Iterator protocol with `for` | `lib/Std.Kernel/src/kernel.buk:191-247` | `Iterator` plus `Cursor` for lending items | Cursor added for line readers (H10c) |
| `view struct` | `language/borrowing.md:11-37` | Same | One dependency set per view value |
| Borrow inference inside bodies, no lifetime syntax | `language/borrowing.md:42-67` | Same ([04](04-memory.md)) | Boundaries declared, not inferred |
| `Shared[T]` / `Weak[T]` | ledger `lang.shared-weak` | Std types ([design/12-std](design/12-std.md) §4.3) | Library code, not compiler intrinsics |
| `@derive(Eq, Hash, Ord)` | ledger `lang.derive` | `@derive(…)` with derivers written in Zaken (08 §8.5) | No compiler-known derive |
| Reasoned `unsafe "reason" { }` | ledger `lang.c-ffi-core`; 300 run files | Same (04 §4.10) | The formatter rejects filler reasons |
| `extern` FFI with link attributes | `lib/Std.Sys.Console/src/linux.buk:15-17` | `extern "C"` with `captures errno` / `captures LastError`; linking in the manifest | Error capture is part of the declaration |
| Literal text constants | PR67 (TEXT-CONST-001) | `const Greeting: str = "…"` | — |
| Explicit discard `_ =` | PR67 (SYNTAX-ERGO-001) | Rule R7 (05 §5.2) | — |
| Fallible `Main` with an exit code | PR67 | `Main(args, in alloc): int fails E` (05 §5.11) | `ExitCode` is a default method of `Error` |
| The `.bki` interface: sectioned, content-addressed, early cutoff | `roadmap/assessments/perf-parallel-001/gate.md:129-130` | `.zki` with `api`, `layout`, `inline`, `comptime`, `tooling` sections (09 §9.4) | Declared facts only; per-item hashes |

### Engineering practices

| Practice | Buk source | In Zaken |
| --- | --- | --- |
| Header-driven corpus files (`// corpus: run`, `expect-error: … @ line:col`) with strict directive rules | `tests/corpus/README.md` | The same format and strictness ([design/13-testing](design/13-testing.md) §4.1), default exit 42 kept |
| Structured JSON diagnostics with stable codes, spans and machine-applicable fixes; `explain` | `src/Buk.Compiler/Program.fs:72-196` | `zaken.diagnostic.v1`, `explain` for every code (13 §13.3) |
| Distinct exit codes per outcome | AF-C9 ("Buk already does this") | Same |
| Phase-typed, sealed IRs | `MirAdmission.fsi` | Fact types constructible only by their producer, by Rust privacy (INV-X-3) |
| The greenfield rule: one owner, delete what you replace | `development/greenfield-rules.md` | One producer per fact; no parallel routes |
| Fail-closed budgets and typed outcomes | `compiler/query-engine.md:40-47` | Evaluation step and memory budgets (08 §8.2); typed exit codes |
| Structural fingerprints and stable identities | `StructuralFingerprint.fs` | BLAKE3 content keys over recorded read-sets (INV-X-2) |
| The partition object cache: a one-body edit re-emits 1 of 128 partitions | `gate.md:143` | Stable partitions by item hash (00 §3, S9) |
| Measured gates with raw data, reported honestly including misses | `gate.md:168-171` | Gates at milestone exits; a miss is fixed or redesigned, never carried ([design/14-process](design/14-process.md) §7.5) |
| Independent adversarial review, the layer that found Buk's wrong code | audit `10-diagnosis.md:107-108` | Tier 3 review for the soundness core, with the finding layer recorded (14 §7.2) |
| The flagship friction log | `dogfood/bsum/PAIN-POINTS.md` | `flagship/<name>/FRICTION.md`, with an age gate (14 §7.8) |
| bsum as the first real program | `dogfood/bsum/` | Flagship 1, gated on Buk's bsum goldens (M4) |

What Zaken does **not** inherit is listed mechanism by mechanism in
[01-buk-assessment](01-buk-assessment.md) §1.6.

## 18.2 The traceability matrix

Each row names a Buk failure, the Zaken mechanism that prevents it, the design
IDs that state the mechanism, and the gate or test that catches a regression.

### 18.2.1 Buk's twelve root causes ([01](01-buk-assessment.md) §1.4)

| # | Buk root cause | Zaken mechanism | Design IDs | Gate or test that catches a regression |
| --- | --- | --- | --- | --- |
| 1 | Rich public contracts inferred from bodies | Declared boundaries: modes, `from` (or its default), error sets in signatures; facts computed from type definitions are hashed into `api`; nothing body-derived crosses a module | P3; INV-X-5; INV-X-2; `.zki` sections (09 §9.4) | TEST-A7 (no body reads another body); invariants E2, E3, E6 ([13-testing](design/13-testing.md) §7.8); TEST-A9 key completeness |
| 2 | The same facts re-derived by many phases and producers | One producer per fact, registered; fact types constructible only in the producer | INV-X-3; fact registry ([00](design/00-architecture.md) §5) | TEST-A1 (registry versus constructors); Rust privacy at compile time |
| 3 | Rules written as lists over IR forms | One generated operation catalog; analyses ask the catalog; no catch-all arm | INV-X-4; catalog ([05-mir](design/05-mir.md)) | TEST-A2 (`clippy::wildcard_enum_match_arm`, MIR matching outside three places); TEST-O1 checks catalog rows against observed accesses |
| 4 | Depth before breadth | A flagship per milestone; no precision-only or performance-only milestone while the flagship lacks a capability; a balanced deliverables matrix | INV-PROC-10; [14-process](design/14-process.md) §4.3, §7.8; INV-STD-16 | Standing exit check "the flagship does something new"; friction-log age gate |
| 5 | Verification as a second copy of inference | Independence by a different algorithm: the interpreter's provenance oracle and a reference model that shares no compiler code; verification code ≤ 10% | INV-TEST-3; REQ-TEST-10 | TEST-A2 import check on the model; TEST-A5 verification share; seeded-defect suite TEST-S1 |
| 6 | Review and evidence ceremony on nearly every change | Two tiers, Tier 3 only for the soundness core; receipts at milestone exits only; evidence outside git | INV-PROC-3; INV-PROC-6; 14 §7.2, §7.6 | `review_floor`; `zaken dev check` rejects tracked evidence; REQ-PROC-1 docs-only share |
| 7 | Semantics specified at the boundary, silent in the body | A per-construct rule table (≤ 30 rules for views) written before the checker; rule rows before checker code for any new construct | [06-borrowck](design/06-borrowck.md) rule table; 14 §7.1 step 2; INV-TEST-4 | Lattice `Unmodeled` count = 0 in L1–L3 at M3; reviewers check rule rows exist |
| 8 | No generator over the semantic lattice | Lattices L1–L5 with verdicts derived from the rule tables, the `wrong-contract` judge, value-discriminating cells | INV-TEST-4; INV-TEST-5; DEL-TEST-M1-1; DEL-TEST-M3-1 | The lattice sample in every suite run; the full lattice at milestone exits; TEST-S1 |
| 9 | Slow inner loop (95.6 s self-build; 24–38 min suites; 1.3 s .NET start) | A natively compiled compiler in Rust; loop budgets as gates | REQ-TEST-1..3; 14 §7.7; 11 §11.8 | Suite wall time in every run; loop budgets measured at each milestone exit, and feature work stops on a miss |
| 10 | Std inside the compiler and written against a moving language | ≤ 25 intrinsics and ≤ 20 lang items, each with a reason; resolution by declared identity; Std compiled under a feature ceiling | INV-X-10; INV-STD-2; INV-STD-3; INV-STD-12 | TEST-A5 counts; the `--feature-ceiling` build of Std; the architecture test for Std path strings |
| 11 | Deterministic work-budget replay as a caching invariant | Budgets bound inputs and evaluation steps per key; cached products need no replay; work counts are exact counters, gated as invariants | INV-X-11; INV-TEST-6; 11 §11.6 | E9 (switch back = cache hits); TEST-A9; review rejects exact goldens |
| 12 | Monolithic files, file order and agent context limits | Files ≤ 1,500 lines, functions ≤ 200, no allowlist; Rust has no file order; one writer per owner module | INV-X-9; INV-PROC-2 | TEST-A4; the wave registry refuses a second writer |

### 18.2.2 The October audit's borrow-defect classes

Counts are from the audit's taxonomy (`10-diagnosis.md` §3); one defect can
belong to several classes.

| Class (count in Buk) | What happened in Buk | Zaken mechanism | Design IDs | Gate or test |
| --- | --- | --- | --- | --- |
| **Two producers disagree** (13) | 12 of 14 borrow questions had two or more producers | One producer per fact | INV-X-3 | TEST-A1 |
| **Single producer missing an arm** (8) | 88 functions enumerated operators; 6 consulted the classifier | Exhaustive catalog; no catch-all arms | INV-X-4 | TEST-A2; TEST-O1 catalog conformance |
| **Missing fact** (7) | No fact carried the information a rule needed | Every lattice cell must be decided by the rule table, or it is counted as a gap | INV-TEST-4 | Lattice `Unmodeled` report; amendment required before M3 exits |
| **Not enumerated by any test layer** (22) | The only generator covered loan overlap in one frame | Lattices over backing × producer × holder × route × passing × multiplicity × declared contract × scope × drop × exit, with model-derived verdicts and the `wrong-contract` judge | INV-TEST-4; DEL-TEST-M3-1 | TEST-L1–L5 in every suite (sample) and at exits (full) |
| **Oracle-blind** (4 frame-local stale reads) | The heap oracle could not see stack reads that returned plausible values | Value-discriminating cells; the interpreter oracle tracks provenance for stack and heap alike | INV-TEST-5; TEST-O1 | Template stale-read injection tests |
| **Internal error masking wrong code** (2) | A fail-closed internal error hid wrong code beneath it | Every internal-error regression gets a nearest valid run twin, run under the oracle | INV-TEST-2; INV-X-7 | Review checklist; defect ledger links both cases |
| **Phase-order approximation** (1, plus one repair) | Relation inference ran before the access summaries it needed existed | No inferred boundary facts, so no inter-procedural phase order; each analysis reads only signatures and its own body's MIR | P3; INV-X-5 | TEST-A7 |
| **Merge interaction** (2 internal errors, several false rejections) | Parallel writers edited one owner file | One writer per owner module per wave; small owner files | INV-PROC-2 | Wave registry; TEST-A4 |

### 18.2.3 Buk's process failures

| Failure (Buk evidence) | Zaken mechanism | Design IDs | Gate or test |
| --- | --- | --- | --- |
| **Evidence bloat**: 9.44M tracked assessment lines, 36× the compiler | Evidence store outside git; one-line summaries | INV-PROC-6; REQ-PROC-6 | `zaken dev check` |
| **Ceremony**: Tier C on most compiler code; receipts on every landing; 15,684 lines of harness | Two tiers; milestone receipts only; harness ≤ 5,000 lines; P3 findings never block | INV-PROC-3; REQ-PROC-5; 14 §7.2 | `review_floor`; TEST-A5 |
| **Depth before breadth**: 54% of commits BORROW or PERF, Std flat | Flagships and the deliverables matrix | INV-PROC-10; 14 §4.3 | Standing exit checks |
| **Carried red tests**: 466 known golden reds per wave run | No expected-failure mechanism | INV-TEST-1 | The runner; `zaken dev check` |
| **Stale instruction files**: a 168K-line claim for a 259K-line compiler | Generated agent context from measured numbers | INV-PROC-8; 14 §7.9 | TEST-A10 |
| **Route-by-route fixing**: six review rounds of widening lists | The second defect of a class stops route fixes | INV-PROC-5 | Defect ledger plus change-ID checker |
| **Missed gates carried** through GT1–GT5 | Fix or written redesign before a milestone exits | INV-PROC-10 | `zaken dev exit-run` |
| **Exact golden counters** (mirWork rulings) | Invariants, never exact goldens | INV-TEST-6 | Review of scenario definitions |
| **A 562 KB decision log** | One-line rulings, rationale linked | INV-PROC-7; REQ-PROC-7 | Line and size checks |
| **Docs-only churn**: 909 docs-only commits against 599 code-only | Docs-only share under 30% per milestone | REQ-PROC-1 | Milestone metrics |
| **Writer rotations**: 31 rotations and 47 handoffs in one sprint | Owner modules small enough for one agent's context | INV-X-9; 14 §7.3 | TEST-A4 |
| **Reviews as the only defect finder** (11 of 22; test layers 0) | Each finding names the mechanical layer that should have caught it, which is then added | INV-PROC-9; REQ-PROC-8 | Defect ledger per milestone |

## 18.3 The implementability budget (estimates)

### 18.3.1 Compiler and tools, per crate

Lines of Rust at 1.0, excluding tests, generated code (the catalog rows,
AST views where generated) and data files (the `explain` database). **These
are estimates.** The reasoning column gives the basis for each.

| Crate | Estimate | Reasoning |
| --- | ---: | --- |
| `zaken_base` | 4–6K | IDs, arenas and the interner (≈ 1.5K), spans and files, wrappers over the `blake3` crate, the work pool (1–2K), budgets and counters |
| `zaken_diag` | 6–9K | Data model, code registry (≤ 250 codes), JSON schema and serialization, the human renderer, SARIF mapping. The `explain` entries are data, not code |
| `zaken_syntax` | 12–18K | Lexer with the newline rule (≈ 2K); a recursive-descent parser for a grammar with 36 keywords (6–8K; rust-analyzer's parser for a larger grammar is of the same order); lossless tree (≈ 1.5K); formatter (3–5K; gofmt is of this size); foreign-idiom recovery (≈ 1K) |
| `zaken_sema` | 30–45K | Index and resolution (6–8K); signatures, type properties and coherence (5–7K); `.zki` writer and reader with verification (3–5K, against Buk's ≈ 32K of projection code, because `.zki` holds declared facts only); body checking with local inference and no overloading (10–14K); generics checked once (3–4K); HIR and desugaring (3–5K) |
| `zaken_mir` | 25–38K | MIR structures (≈ 3K); catalog generator (≈ 1.5K); lowering (7–10K); moves, drops and elaboration (4–5K); **borrow analysis 5–8K** against Buk's ≈ 33.5K, because the rule table has at most 30 rules and nothing is inferred across functions; must-finish, errors and task analyses (4–5K together); monomorphization (4–6K); release passes (2–3K) |
| `zaken_interp` | 22–32K | The interpreter with an emulated provenance heap, shared with the oracle (15–25K, a Miri-class subset, [08](08-metaprogramming.md) §8.11); reflection (≈ 2K); `quote` and splices (3–4K); derive and splice drivers (1–2K) |
| `zaken_codegen` | 25–40K | ABI and layout for three operating systems and two architectures (4–6K); Cranelift lowering (8–12K); LLVM lowering through its C API (9–13K); partitions, objects and linking (3–4K); debug information beyond what the backends emit (2–4K); intrinsic lowering and contracts C1–C5 (≈ 2K) |
| `zaken_driver` | 30–45K | Query engine and persisted cache (7–9K); CLI and daemon (4–5K); LSP (5–7K) and MCP (≈ 2K); `query`, `outline`, `expand` (2–3K); build-program runner and `CImport` (4–6K, libclang-based); documentation generator (2–3K); `api diff` (2–3K); harness and gates (≤ 5K) |
| **Total, compiler and tools** | **≈ 155–230K** | |
| Test infrastructure (in `zaken_driver::testkit`) | ≤ 15K | Capped by [13-testing](design/13-testing.md) REQ-TEST-9 |

### 18.3.2 Compared with Buk

- **Buk today:** 259,305 lines of F# (tracked, excluding 176K lines of F#
  tests), for a front end, a bound tree, HIR, MIR with five phases, the borrow
  machinery, `.bki` projection, one LLVM backend and a compile host.
- **What Buk does not have**, which Zaken's estimate includes: a formatter,
  an LSP server, an MCP server, a MIR interpreter with a provenance oracle,
  compile-time execution beyond scalar `const`, reflection, `quote` and
  splices, a second backend, `api diff`, a test runner and a documentation
  generator. Together these are roughly 55–80K of the Zaken estimate.
- **The like-for-like comparison** is Zaken's base, diagnostics, syntax,
  semantics, MIR, the LLVM half of code generation, and the query engine with
  the CLI: about **100–150K lines, roughly 0.4–0.6× of Buk's 259K**. This is
  an estimate against a measurement. Rust is also usually more verbose per line
  than F#, which, if anything, understates the difference in design size.
- **Where the difference comes from:** borrow code 5–8K against ≈ 33.5K;
  verification held to ≤ 10% (at most 15–23K) against ≈ 43.6K; two IRs against
  four; no projection of inferred facts; no containers or intrinsic dispatch in
  the compiler (25 intrinsics against 72 unary MIR operators).

### 18.3.3 Standard library, per layer

| Layer | Modules | Estimate (lines of Zaken) | Milestone |
| --- | --- | ---: | --- |
| Std seed | `core` lang items and basics | 3–5K (part of layer 1) | M2–M3 |
| Layer 1 | `core mem collections text fmt io fs os test`, plus the runtime core of `std/task` (≈ 6–9K of it) | 25–35K | M4 |
| Layer 2 | `task time net log cli encoding/json hash meta build` | 20–30K | M5 |
| Layer 3 | `net/tls net/http crypto compress regex math time/zones`, the rest of `encoding`, `collections`, `text`, `fs`, `ffi` | 35–55K | M6 |
| **Total** | | **80–120K** | |

These follow the proposal's own estimate ([10-stdlib](10-stdlib.md) §10.7),
which is derived from Go's and Zig's libraries for similar coverage. Buk's Std
is 9,167 lines today.

### 18.3.4 The critical path

```
M1  BCK rule table ─► BCK prototype + TEST lattice + INT toy oracle ─┐      RT prototype (parallel) ─┐
                     SYN parser/formatter (may start) ───────────────┼──────────────────────────────┤
M2  RES index/signatures/.zki ─► TYP bodies/HIR ─► MIR lowering + catalog ─► ANL moves/drops ─► INT interpreter
M3  BCK loans on real MIR ─► ANL must-finish/errors/tasks ─► TEST lattices + INT oracle on real MIR ─► T1–T3
M4  CG Cranelift + link ─► RT runtime in Std ─► STD layer 1 ─► flagship 1 (T4, T7, T8, T14)
M5  INT reflection/quote/splices ─► STD layer 2 ─► flagship 2 (T6, T9)
M6  CG LLVM ─► STD layer 3 ─► flagship 3 (T5, T10–T15)
```

- **On the critical path:** BCK (the M1 gate decides whether the language
  stands), RES and TYP (every later stage reads their products), MIR (the
  catalog), INT (oracle at M3, derive subset at M4, metaprogramming at M5), CG
  (native code at M4), RT (the M1 decision and the M4 runtime) and STD (every
  flagship).
- **Off the critical path, in parallel:** the formatter after M1, DIAG's LSP
  and MCP work (M6), the daemon, `api diff`, the documentation generator, and
  the io_uring backend.
- **The largest schedule risk** is the M1 gate itself. If the view model needs
  more than 30 rules, or the lattice finds unsound acceptances that the rule
  table cannot close, the fallbacks in [review-notes.md](review-notes.md)
  ("Rule budget") apply before any compiler code is written. The second largest
  is the runtime prototype; its fallback (an OS thread per task,
  [design/10-runtime](design/10-runtime.md) §7.14) changes no program.
