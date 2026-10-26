# Zaken engineering design: process (PROC)

Status: design for review. Nothing here is implemented or measured.

This document owns how Zaken is built: the milestones M0–M7 with their entry
and exit criteria, the per-milestone deliverables matrix across all
subsystems, module ownership and the one-writer rule, the review protocol, the
design-amendment procedure, failure handling, evidence storage, budgets as
gates, generated agent-context files, the flagship programs and their friction
logs, and the decision log. Its last section shows how each Buk process failure
is prevented.

Sources: [00-architecture](00-architecture.md) §9–11,
[../16-roadmap.md](../16-roadmap.md), [../11-compiler.md](../11-compiler.md)
§11.10, [../01-buk-assessment.md](../01-buk-assessment.md) §1.4 and
[../research/02-buk-compiler-process.md](../research/02-buk-compiler-process.md) §6, §8–10.

## 1. Purpose and scope

The process has one job: turn the design documents into working software at
the speed the design allows, without letting drift, ceremony or depth-first
work back in. It does this with a small number of mechanical gates and two
human ones (review and the owner's milestone decision).

**Non-goals:**
- No CI service, scheduled jobs or nightly runs. Gates are commands run at
  defined points ([13-testing](13-testing.md) §7.13).
- No receipts on every change. Receipts exist at milestone exits and releases
  only (01 §1.6).
- No per-change evidence in git. No slice specifications per change: the
  design IDs are the specification.
- No review tiers beyond two.
- No exact golden counts and no work replay.

## 2. Owner

| Path | Content |
| --- | --- |
| `design/14-process.md` | This document |
| `process/decisions.md` | The decision log (§4.5) |
| `process/defects.tsv` | The defect ledger (§4.5) |
| `process/milestones.md` | One record per milestone exit: date, gates, one-line results, links into the evidence store |
| `process/agent-rules.md` | The hand-written part of the agent context (≤ 120 lines, rules only) |
| `flagship/<name>/FRICTION.md` | Friction logs (§7.8) |
| `zaken_driver/src/dev/` | `zaken dev check`, `ids`, `context`, `evidence`, `exit-run` (harness code, ≤ 5,000 lines with the gates of [13-testing](13-testing.md) §7.10) |

The owner (the project's human decision maker) ratifies milestone exits and
any decision this document marks as the owner's. The coordinator runs waves
and decides routine ambiguities within a settled design, journaling each as a
one-line decision.

## 3. Interfaces

### 3.1 What every change carries

Every change (commit or merge request) ends with trailers that the change-ID
checker (`zaken dev ids`) validates against the design documents:

```text
Delivers: DEL-SYN-M2-3, DEL-DIAG-M2-1
Touches: INV-SYN-4, REQ-SYN-2, INV-X-6
Tests: tests/corpus/syntax/newline-dot-chain.zk, TEST-L1 (sample)
Tier: 1
Kind: feature | test | refactor | amendment | process
```

- A `feature` change must name at least one `DEL` or `REQ` ID.
- A `test` or `refactor` change may name none; a `refactor` asserts that it
  preserves every invariant, and its reviewer checks that claim.
- An `amendment` changes design documents only (§7.4).
- Unknown IDs, retired IDs and IDs of another milestone's deliverables fail
  the checker.

### 3.2 Tool contracts

```rust
// zaken_driver::dev (harness code)
pub fn check_ids(change: &ChangeTrailers, design: &DesignIndex) -> Result<(), Vec<IdError>>;
pub fn review_floor(paths: &[RepoPath], owners: &OwnerMap) -> Tier;        // Tier::One or Tier::Three
pub fn milestone_status(m: Milestone, design: &DesignIndex, merged: &[ChangeTrailers]) -> MilestoneStatus;
pub fn write_evidence(kind: EvidenceKind, id: &str, files: &[PathBuf]) -> EvidenceRef;  // outside git
pub fn generate_context(inputs: &ContextInputs) -> GeneratedFile;           // §7.9
pub struct DesignIndex { ids: BTreeMap<DesignId, DesignEntry> }              // parsed from design/*.md tables
pub struct DesignEntry { doc: DocId, kind: IdKind, milestone: Option<Milestone>, retired: bool }
```

`DesignIndex` is parsed from the ID columns of the design documents' tables.
An ID is never reused; retiring one marks it `retired` in its table.

### 3.3 Facts

PROC produces no compiler facts. It reads the counters and reports produced by
TEST and the trailers of merged changes.

## 4. Data structures

### 4.1 Milestones and roadmap phases

| Milestone | Roadmap phase ([16](../16-roadmap.md) §16.2) | Writers (U) | Calendar (E) | Writer-weeks (E) |
| --- | --- | ---: | --- | --- |
| M0 Foundations | 0, Foundations | 3 | 2–3 weeks | 6–9 |
| M1 Core validation | 1, Validate the core | 3 | 4–6 weeks | 12–18 |
| M2 Front end and first native code | 2a | 4 | 6–8 weeks | 24–32 |
| M3 Analyses | 2b | 4 | 4–6 weeks | 16–24 |
| M4 Native and Std core | 3 | 5 | 6–8 weeks | 30–40 |
| M5 Metaprogramming and services | 4 | 5 | 4–6 weeks | 20–30 |
| M6 Release and tools | 5 | 5 | 6–8 weeks | 30–40 |
| M7 1.0 | 6 | — | open | open |
| **M0–M6** | | | **32–45 weeks** | **138–193** |

**Capacity (R14-5, D-273).** The writer count is a planning assumption (**U**): three writers while only M0 and M1
work exists, four from M2 and five from M4, under the owner's cap of six parallel writers plus reviewers. Writer-weeks
are writers × calendar weeks (**E**). The cross-check is Buk's measured rates (**D**): Std at ≈ 1,450 lines per
lane-week ([12-std](12-std.md) §9), so the ≈ 116K-line Std needs ≈ 80 writer-weeks; the compiler grew by ≈ 161K
F# lines in the 7.5 weeks from 1 September to 23 October at up to six writers, ≈ 3.6K lines per writer-week (a
ceiling: six writers is the cap). At that rate the ≈ 155–230K-line compiler of
[../18-buk-heritage-and-guarantees.md](../18-buk-heritage-and-guarantees.md) §18.3 needs 43–64 writer-weeks, and
compiler, Std and the 15K lines of test infrastructure need ≈ 127–148: inside the 138–193 planned. At half the
compiler rate they need ≈ 170–212, which exceeds the plan by up to 19 writer-weeks. A lower rate moves the dates,
never the gates (§7.5). Nothing of M2–M7 starts before M1's exit, except the parser and formatter.

### 4.2 Entry and exit criteria

Every exit also requires the **standing exit checks**:
- the flagship (or, before M4, the interpreter program track) does something
  new;
- no red test, and the full suite within 10 minutes;
- every structural budget met (36 keywords, reference tokens, diagnostic codes,
  intrinsics, lang items, IR count, file and function sizes, harness lines),
  as recounted by `tools/zaken_check.py` until `zaken dev check` replaces it;
- every work-count invariant gated so far holds;
- every timed target gated at this milestone met, or handled by the
  failed-gate policy (§7.5): one iteration, then the pre-registered descope
  lever; never carried;
- every `DEL-*-M<k>-*` of the milestone merged, or moved by an amendment with
  a reason;
- from M2, the three Std co-evolution gates of D-219: Std builds with
  `--feature-ceiling M<k-1>` with zero violations, the lang-item rename corpus
  (DEL-STD-M2-2) and the same-change migration check;
- no friction-log entry older than two milestones;
- docs-only commits under 30% of the milestone's commits, and no tracked
  evidence;
- the evidence budget of §7.6 met;
- the agent context regenerated from measured numbers;
- the milestone record written (`process/milestones.md`) and the exit run's
  evidence stored.

**M0 entry is X-6, not approval alone (D-270).** M0 starts only when all of these hold:
1. the reconciliation pass (X-1 to X-5, X-7) is done and `python tools/zaken_check.py --quiet` reports zero errors;
2. every Blocker item of the review backlog is closed in the disposition matrix;
3. design/03 and 15-edge-cases.md have been read in full by one reviewer
   ([../reviews/fix-cycle/reader-a-design03-and-edge-cases.md](../reviews/fix-cycle/reader-a-design03-and-edge-cases.md)),
   with its findings dispositioned;
4. every subsystem, FFI and memory control included, has an owner row in §4.4;
5. the R10-1 fresh-agent test has passed and its result is recorded in
   [13-testing](13-testing.md) §7.14;
6. the owner has approved the proposal.

**M0 exit is four pass/fail gates (R14-1, D-271).** Each is a deliverable that already exists, and each can fail:
1. **G0-1, the synthetic-graph benchmark** (DEL-DRV-M0-3, D-166, [01-driver-query-cache](01-driver-query-cache.md)
   §7.13): the engine core and the persisted store over stub providers meet §7.13's work-count invariants exactly and
   its wall-time thresholds on all four 1.0 targets.
2. **G0-2, the workspace loop budget** (DEL-MIR-M0-2, D-197): on the ≈ 50K-line synthetic slice, `cargo check -p
   zaken_mir` ≤ 1.5 s and workspace `cargo check` ≤ 3 s after a one-file body edit, and one crate's tests ≤ 15 s.
3. **G0-3, the corpus harness** (DEL-TEST-M0-1, X-3): `tools/extract_corpus.py --check` extracts every marked
   block of the design set into cases (186 cases, 3,298 lines on 2026-10-27, **D**), and the runner parses every
   case's header under §4.1 of [13-testing](13-testing.md).
4. **G0-4, the budget and ID checker** (DEL-TEST-M0-2, DEL-PROC-M0-2, X-1, X-4): one failing fixture per budget
   and per ID rule is rejected, and the design set passes with zero errors.

M0 builds nothing else. LLVM is bundled at M2 (D-191), the clang bridge and header import at M3 (D-242), and the
LSP and MCP servers at M6. A gate that fails gets one iteration of at most one calendar week; its lever is in §7.5.

| Milestone | Entry | Exit (beyond the standing checks) |
| --- | --- | --- |
| **M0** | X-6, above | G0-1 to G0-4, above |
| **M1** | M0 exit | The Zaken-0 rule table frozen at ≤ 30 rules (review-notes, "Rule budget"); zero unsound acceptances across the generated lattice under the toy oracle; H1–H23 meet their designed verdicts or the design is amended in writing; the comptime `unsafe` fixture on the toy-IR oracle (DEL-INT-M1-3); the runtime prototype meets the criteria of [10-runtime](10-runtime.md) §7.14, including foreign stack depth (DEL-RT-M1-6), or fallback F1 is chosen and recorded; the engine of DEL-DRV-M1-1 over the toy pipeline |
| **M2** | M1 exit (parser and formatter may already be in progress) | Corpus ≥ 500; E0–E3 gated; AF-C1–AF-C3 harness green; the reference ≤ 35K tokens; `zaken run --interp` runs the corpus; native code for the M2 subset through LLVM `release` and both debug candidates, with the backend shoot-out decided (D-191, DEL-CG-M2-3..6); the release pipeline and its goldens; domains D1 and D8 and the benchmark regression gate (D-198); pointer types, `unsafe` and U1–U7 (DEL-FFI-M2-1) |
| **M3** | M2 exit | Zero unsound acceptances under the oracle on real MIR; corpus ≥ 1,000; **T1, T2, T3 met** on generated 100K-line programs; E0–E6 (and their b/c variants, E10, E14, locality) gated; zero unmodeled cells in lattices L1–L3; the C raw layer (bundled clang, bridge, CDT, `cimport::raw`, layout and ABI-record checks, no native call; DEL-FFI-M3-1); the 1.0 metaprogramming subset frozen by name (D-182) |
| **M4** | M3 exit | Flagship 1 (bsum and wordfreq) output identical to Buk's bsum goldens; the graph, zero-heap and freestanding flagships run, each with a `FRICTION.md` (D-219, D-223, DEL-MEM-M4-3); **T4, T7 (relink), T8, T14 met**; interpreter and native outputs agree; runtime budgets met natively (DEL-RT-M4-4); contract C10 with `task.Enter` (DEL-RT-M4-6, D-293); the FFI fixture gate F1–F3 (DEL-FFI-M4-3, D-98, D-242) passes, or 1.0 ships the raw layer only; ZAB smoke run |
| **M5** | M4 exit; Std layer 1 frozen (D-219) | Flagship 2 serves 10K concurrent connections; a JSON round trip through derive; type construction and collectors (D-95, D-106); **T6, T9 met**; E7, E8, E11–E13, E13b gated; the per-package compile-time budget measured on the R8-5 workspace; the export side and `b.CImport` (DEL-FFI-M5-1); ZAB smoke run |
| **M6** | M5 exit; Std layer 2 frozen | Std hot paths within 10% of their baselines or written exceptions; **T5, T10–T15 met**; LSP and MCP; the full ZAB run with controls meets its gates; flagship 3 runs |
| **M7** | M6 exit; Std layer 3 and the rest frozen (the 1.0 freeze) | The mechanized Zaken-0 proof done; the edition policy published; the registry with a checksum log; generated documentation; ZAB parity gates; every budget met; three flagship programs in production use |

### 4.3 The per-milestone deliverables matrix

Each cell names the deliverable family `DEL-<SUB>-M<k>-*` and its content. The
exact IDs and acceptance criteria are in each subsystem document; this matrix
is the cross-subsystem view the coordinator plans waves from. "—" means the
subsystem delivers nothing at that milestone beyond maintenance.

| Sub | M0 | M1 | M2 | M3 | M4 | M5 | M6 | M7 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **DRV** | Workspace of 00 §2 (13 library crates, 3 binaries; D-197), `zaken_base` (IDs, arenas, interner, BLAKE3, pool, counters), CLI skeleton; the engine core and the persisted store over stub providers with the synthetic-graph benchmark (DEL-DRV-M0-3, the M0 exit gate G0-1) | The engine over the toy pipeline (DEL-DRV-M1-1) | Providers for the real pipeline, `zaken check`, `run --interp`, `--timings` | Per-function parallelism tuned to T1–T3; early cutoff at every level | `zaken build`, object cache, relink path, path dependencies, lock file, `zaken cc` (with FFI) | Build program runner, `CImport`, `expand`, options and lazy dependencies; T6, T9 | Daemon with one shared graph (`zaken_server`); T10–T13, T15 | Registry client, checksum log, reproducible builds audited |
| **SYN** | Keyword and token tables under budget | Lexer, parser, lossless tree, formatter (may start here) | Full grammar, error recovery, foreign-idiom diagnostics and fixes | Parser throughput budget | — | — | Formatter in LSP; `zaken fix` integration | Edition-aware parsing and migrations (AF-D2) |
| **RES** | `.zki` section format draft | — | Module index, resolution, signatures, type properties (`zaken_sema::props`), coherence, the pure layout function `zaken_sema::layout` (D-56; rules in 09 §7.3), `.zki` writer and reader | Read-set recording for conformances and aliases (E5–E6c) | Package graph; MVS on path dependencies | Splice and collector registry keys (E13, E13b); signature fan-out (T9) | `zaken api diff` with witness programs | Edition policy in `.zki`; registry publication |
| **TYP** | — | — | Body checker, local inference, generics checked once, the HIR specification, desugaring; the `in` slot rules and `@noalloc`/`@no_panic` checks (DEL-MEM-M2-1, -2) | Lambda capture and error-set inference inside bodies | — | Checking of generated code and constructed declarations; `const if` per target (D-Q11) | Type and hover queries for tools | — |
| **MIR** | Crate skeleton and `gen_catalog` (DEL-MIR-M0-1); the 50K-line synthetic slice for gate G0-2 (DEL-MIR-M0-2) | `catalog.toml` format and the toy-IR rows | MIR structures, reader traits, lowering, the generated catalog, `zki_body` | Catalog complete for every language operation and the 25 intrinsics | Instances placed by hash for partitions | — | Release MIR passes (tiny inlining, dead drops, copy simplification) | — |
| **BCK** | First draft of the semantics table | Zaken-0 rule table frozen (≤ 30 rules); prototype checker on the toy IR; H1–H23 | Rule table as data (`rules.toml`) and the lattice expectations (`lattice/expect.toml`) | Loan analysis on real MIR; ownership diagnostics naming both operations | — | — | `loans-at` query | Mechanized Zaken-0 proof |
| **ANL** | — | Error model, drops on every exit and `@must_finish` in the toy IR | Moves, initialization and drop elaboration on real MIR (`zaken_mir::analysis::{moves, drops}`) | Must-finish, `try` and error sets, cancellation (ZK0419), task crossing; `expect-errors`, `expect-moves`, `expect-tasks` tables | Drop masking contract C7 live natively | — | `can-fail` query | — |
| **INT** | — | Toy-IR reference interpreter as oracle; the comptime `unsafe` fixture (DEL-INT-M1-3) | MIR interpreter, emulated heap, `run --interp`, minimal `const`, budgets | Checking (oracle) mode on real MIR; catalog conformance; seeded task model | Minimal reflection and **typed** `quote`; field-derived derive bounds; Std derivers `Eq`, `Hash`, `Ordered`, `Copy`, `Debug`, `Default` | Full reflection, module splices, **type construction and collectors** (D-95, D-106), json derive, build program, `embed`, `expand --debug` | — | — |
| **CG** | — | — | `mono` (DEL-CG-M2-1); native code for the M2 subset through LLVM `release` and both debug candidates (objects, link, entry, probes); the release pipeline and goldens; the backend shoot-out; domains D1 and D8 (DEL-CG-M2-3..6, D-191) | The four C classifiers; owned function values | Every catalog row in both backends, partitions, object cache, link, line tables, stack probes, intrinsic lowering, FFI calls; T4, T7, T8; domains D2–D4 | aarch64 Linux and macOS; callbacks; domains D5–D7 | PGO and the BOLT decision, full DWARF/PDB; T5; every domain at its band | — |
| **RT** | Runtime microbenchmark definitions | Prototype, measurements, Windows guard verification, foreign stack depth (DEL-RT-M1-6), decision, contracts C1–C11 frozen | Reference semantics for the interpreter | Cancellation and first-failure semantics verified (TEST-L5) | Runtime in Zaken on Windows and Linux x86-64; modes; budgets; panic protocol; **C10 and `task.Enter` (DEL-RT-M4-6, D-293)** | Network I/O, timers, pinning, task-local storage, aarch64; 100K tasks | io_uring decision; latency and scaling gates; stress suite | API freeze |
| **FFI** | — | — | Pointer types, `unsafe`, U1–U7 (DEL-FFI-M2-1) | The raw layer: bundled clang and bridge, CDT, `cimport::raw`, layout and ABI-record checks, no native call (DEL-FFI-M3-1) | Native calls, `zaken cc`, linking, debug checks, **the safe generator gated on fixtures F1–F3** (DEL-FFI-M4-1..3, D-242) | Export side and `b.CImport` (DEL-FFI-M5-1) | win32metadata, sanitizers, oracle shims, library outputs, audit (DEL-FFI-M6-1..5) | Frozen schemas (DEL-FFI-M7-1) |
| **MEM** | — | Toy-IR `Allocator` declarations and handle classes (DEL-MEM-M1-1) | The `in` slot and `@noalloc`/`@no_panic` with TYP; the bump-loop golden (DEL-MEM-M2-1..3) | `std/mem` core on the interpreter (DEL-MEM-M3-1) | The roster except `SharedArena` and `Logging`, stack-first types, `zaken audit memory`, zero-heap and freestanding flagships (DEL-MEM-M4-1..3) | `SharedArena`, `Logging`, acceptance programs (DEL-MEM-M5-1) | `GeneralPurpose` measured (DEL-MEM-M6-1) | — |
| **DIAG** | Diagnostic model, code registry, JSON schema v1, renderer | — | JSON contract, `explain` for every code, AF-C1–AF-C3 | Structured `facts` (AF-C4), cascade suppression (AF-C8) | — | Origin traces in generated code (AF-L5) | LSP code actions, MCP tools, SARIF mapping | Generated documentation and agent guide (AF-D1, AF-D3) |
| **STD** | `std/BUDGET.toml`, naming lint data | Lang items in the toy IR | Std seed `core` on the interpreter; the lang-item rename corpus (DEL-STD-M2-2) | `mem`, `List`, `Map` on the provenance heap | Layer 1; precompiled Std (T14); flagship 1 | Layer 1 frozen at entry; layer 2; derive migration; flagship 2 | Layer 2 frozen at entry; layer 3 with the D-218 cuts; baseline gate; API review; flagship 3 | Layer 3 frozen at entry (the 1.0 freeze); extended packages out of tree |
| **TEST** | Corpus runner and the X-3 extraction (`tools/extract_corpus.py`), `zaken dev check` with the X-4 recount, benchmark skeleton | Lattice, reference model and judge on the toy IR | Corpus ≥ 500; fix-it harness; first fuzz targets; E0–E3; LLVM and interpreter differential | Lattices L1–L5 on real MIR; corpus ≥ 1,000; E0–E6, E14; T1–T3; seeds | Differential across all backends; FFI families and TEST-LF; T4, T7, T8, T14; object and link counts gated; ZAB smoke | E7, E8, E11–E13, E13b; T6, T9; meta fuzzing | T5, T10–T15; full ZAB; layer review | 1.0 suite budgets |
| **PROC** | Decision log, defect ledger, evidence store, change-ID checker, review template, context generator | First milestone exit record | Review-floor computation from paths | — | Friction logs; first milestone receipt | — | — | Release receipt; edition process |

### 4.4 Owner modules

| Owner module (crate path or Std path) | Subsystem document | Review tier |
| --- | --- | --- |
| `zaken_base`; `zaken_driver::{engine, db, store, inputs, timings, genfiles, actions}`; `zaken_cli` | [01-driver-query-cache](01-driver-query-cache.md) | 1 |
| `zaken_server` (daemon, socket, watching) | [01-driver-query-cache](01-driver-query-cache.md) | 1 |
| `zaken_syntax` | [02-syntax](02-syntax.md) | 1 |
| `zaken_sema::{index, resolve, sig, props, coherence, layout, lang, zki}` | [03-resolve-interfaces](03-resolve-interfaces.md) (layout rules: [09-codegen](09-codegen.md) §7.3; lang-item table contents: [12-std](12-std.md)) | 1 |
| `zaken_sema::{check, hir, generics}` | [04-types-hir](04-types-hir.md) | 1 |
| `zaken_mir::{ir, read, lower, zki_body}` | [05-mir](05-mir.md) | 1 |
| `zaken_mir::mono` | [09-codegen](09-codegen.md) | 1 |
| `zaken_mir::catalog` (and `catalog.toml`), `gen_catalog` | [05-mir](05-mir.md) | **3** |
| `design/05a-mir-catalog.md` (the catalog rows) | MIR, [05-mir](05-mir.md) | **3** |
| `zaken_mir::analysis::borrow`, `rules.toml`, `lattice/expect.toml` | [06-borrowck](06-borrowck.md) | **3** |
| `zaken_mir::analysis::{moves, drops}` (moves, drops and drop elaboration), `lattice/expect-moves.toml` | [07-analyses](07-analyses.md) | **3** |
| `zaken_mir::analysis::{mustfinish, errors, tasks}`, `lattice/expect-errors.toml`, `lattice/expect-tasks.toml` (ANL with BCK) | [07-analyses](07-analyses.md) | 1 |
| `lattice/expect-cancel.toml` (RT with ANL) | [10-runtime](10-runtime.md) | 1 |
| `zaken_interp::heap` (the provenance model); the `unsafe`-class logic of `zaken_interp::comptime` | [08-interp-meta](08-interp-meta.md) | **3** |
| `zaken_interp` (rest) | [08-interp-meta](08-interp-meta.md) | 1 |
| `zaken_codegen::{abi, attrs}`, `rt/<target>.s`, the lowering of I19–I21 and of contracts C1–C5 and C9 | [09-codegen](09-codegen.md) | **3** |
| `zaken_codegen` (rest) | [09-codegen](09-codegen.md) | 1 |
| `zaken_llvm::sys` | [09-codegen](09-codegen.md) | **3** |
| `zaken_llvm` (rest) | [09-codegen](09-codegen.md) | 1 |
| `std/task`, including `std/task/rt/scratch.zk`, `slotless.zk`, `abort.zk` and `trace.zk`; runtime contracts C1–C11 of 10-runtime §3.3 | [10-runtime](10-runtime.md) | **3** |
| `zaken_diag`; `zaken_tools::{query, outline, api_diff, doc, explain}`; `zaken_server::{lsp, mcp}` | [11-diagnostics-tooling](11-diagnostics-tooling.md) | 1 |
| `std/*` modules with `unsafe` blocks; `std/BUDGET.toml` | [12-std](12-std.md) | **3** |
| `std/*` (rest) | [12-std](12-std.md) | 1 |
| `std/mem` (the allocator roster, the `in` slot's Std side, stack-first containers); `zaken_tools::audit` memory mode | [16-memory-control](16-memory-control.md) | **3** for `unsafe` blocks; 1 otherwise |
| `zaken_driver::cc` (including the `.pc` reader); `zaken_tools::audit` (FFI mode); `tools/winmd-gen` | [15-ffi-unsafe](15-ffi-unsafe.md) | 1 |
| `tools/zaken-clang-bridge`; `zaken_sema::cimport` (raw import and the safe generator); `zaken_sema::check::unsafe_ops`; `std/ffi`; generated `std/os/*` and `tools/winmd-gen` output | [15-ffi-unsafe](15-ffi-unsafe.md) | **3** |
| `zaken_lattice` (generator and reference model); `zaken_testkit::oracle` | [13-testing](13-testing.md) | **3** |
| `zaken_testkit` (rest, including `dev`), `fuzz/`, `tests/`, `tools/extract_corpus.py`, `tools/zaken_check.py` | [13-testing](13-testing.md), this document | 1 |
| `xtask` | this document | 1 |
| `design/*.md` | the document's own subsystem | the tier of the code it governs |

**No default tier (D-272).** `review_floor` fails on a changed path that no row matches; it never inherits the tier of
an enclosing crate. A new module gets its row in the change that creates it, so `zaken_sema::cimport` cannot be
reviewed at `zaken_sema`'s Tier 1. **Tier 3 explicitly covers** the borrow checker, the FFI safe generator and the
clang bridge, as well as the catalog, drops, provenance, `unsafe` Std, the runtime and its codegen contracts,
`attrs`, `zaken_llvm::sys` and the lattice model.

The review floor of a change is the highest tier of any owner module it
touches (`review_floor`, §3.2). A coordinator may raise it, never lower it.

### 4.5 Record formats

**Decision log** (`process/decisions.md`): one table row per ruling, at most
240 characters, rationale linked, never inlined.

```text
| R-0042 | 2027-02-11 | Map iterates in insertion order with a per-process random seed | STD §7.2, D-Q16 | amendment !312 |
```

**Defect ledger** (`process/defects.tsv`): one line per defect found after a
change was proposed for review. Defect IDs are `DEF-n`, never `D-n`, which
is the decision namespace (D-277).

```text
id  date  subsystem  class  mechanism  found_by  change  regression  seed
DEF-17  2027-03-02  BCK  wrong-code  missing-rule-row  lattice-L1  !355  tests/corpus/lattice/l1-0193.zk  tests/seeds/views-v12.patch
```

`class` is one of wrong-code, internal-error, false-rejection,
performance-cliff, process. `found_by` is one of writer, reviewer, corpus,
lattice, oracle, differential, fix-it, fuzz, bench, architecture, seeds, user.

**Review report** (`zaken.review.v1`, stored in the evidence store; one summary
line in the change's trailers):

```json
{ "schema": "zaken.review.v1", "change": "!355", "tier": 3, "surface": "soundness",
  "reviewer": "<model and effort>", "verdict": "blocked",
  "ids": [ { "id": "INV-BCK-4", "verdict": "violated", "evidence": "tests/corpus/lattice/l1-0193.zk" } ],
  "findings": [ { "severity": "P1", "class": "wrong-code", "summary": "…",
                  "mechanical_layer_that_should_have_found_it": "lattice-L1 holder=change-param" } ] }
```

**Milestone record** (`process/milestones.md`): one section per exit with the
gates, one line per result, and evidence references.

## 5. Invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-PROC-1 | Every change carries valid trailers (§3.1) | `zaken dev ids` |
| INV-PROC-2 | In a wave, at most one writer edits an owner module (§4.4) | The coordinator's wave registry; a merge that touches an owner module held by another writer is refused |
| INV-PROC-3 | Every change gets at least its computed review floor | `review_floor` against the review summary trailer |
| INV-PROC-4 | A change that breaks a design invariant is preceded by a merged amendment | Review checklist; the amendment ID appears in the change's `Touches` |
| INV-PROC-5 | A second defect of one class in one subsystem stops route fixes until an amendment or a new invariant with a test is merged (§7.5) | The defect ledger; the change-ID checker refuses a third fix of the class without the amendment ID |
| INV-PROC-6 | No evidence is tracked: no file under an `evidence/` path, no tracked log, no tracked text file over 256 KiB | `zaken dev check` |
| INV-PROC-7 | The decision log holds one-line rulings only | Line-length and column check |
| INV-PROC-8 | The agent-context files are generated and fresh | TEST-A10 |
| INV-PROC-9 | Every defect has a ledger line naming the layer that found it | Review checklist; milestone exit compares the ledger with merged fix changes |
| INV-PROC-10 | No milestone exits with an open standing check (§4.2) | `zaken dev exit-run` and the owner's sign-off |

## 6. Requirements

| ID | Requirement | Measure |
| --- | --- | --- |
| REQ-PROC-1 | Docs-only commits < 30% of a milestone's commits | Count at the milestone exit (Buk: 909 docs-only against 599 code-only) |
| REQ-PROC-2 | ≤ 2 review rounds per change; a change not clear after two rounds is split or redesigned | Review summaries |
| REQ-PROC-3 | A Tier 1 review completes within one working session of the change being ready | Coordinator log |
| REQ-PROC-4 | The hand-written agent rules are ≤ 120 lines; the generated context is ≤ 8K tokens | Line and token counts |
| REQ-PROC-5 | Harness and gate code ≤ 5,000 lines (11 §11.8) | TEST-A5 |
| REQ-PROC-6 | Tracked evidence 0 bytes | INV-PROC-6 |
| REQ-PROC-7 | The decision log stays under 100 KB until 1.0 | File size check |
| REQ-PROC-8 | The share of reviewer-found defects falls milestone over milestone after M3 (mechanical layers take over) | Defect ledger, per milestone |

## 7. Algorithms (procedures)

### 7.1 The change flow

1. The writer takes deliverables from the matrix (§4.3) for an owner module it
   holds in the current wave.
2. It implements against the design IDs, adding corpus cases, lattice axis
   values and rule rows **before** the checker code where a construct is new
   (11 §11.10 rule 2).
3. It runs the inner loop and then `zaken dev test --affected`
   ([13-testing](13-testing.md) §7.13). Before review, it runs the full suite
   once.
4. It adds the trailers; `zaken dev ids` and `zaken dev check` must pass.
5. Review at the computed floor (§7.2).
6. Merge. The coordinator records the delivered IDs. No per-change receipt.

### 7.2 The review protocol

**Tiers.**
- **Tier 1:** one reviewer. Every path that §4.4 marks 1.
- **Tier 3:** three independent reviewers on three distinct surfaces, for the
  soundness core only, exactly the **3** rows of §4.4: the catalog, the borrow
  checker, drops and drop elaboration, the interpreter's provenance model and
  compile-time `unsafe` class, `unsafe` Std, the runtime and its codegen
  contracts, the attribute table and `zaken_llvm::sys`, the FFI safe generator,
  the clang bridge, `cimport`, `unsafe_ops`, `std/ffi` and generated
  `std/os/*`, and the lattice reference model and oracle driver.
  The three surfaces are **soundness** (the change against the rule tables and
  invariants), **independence and tests** (do the lattice, oracle and seeds
  cover the change; does any layer now depend on the producer it checks), and
  **structure** (owners, budgets, one producer, catalog-only matching).

**Checking against IDs.** The reviewer receives the change, its trailers and
the cited design sections. For each cited ID it reports `met`, `violated` or
`not demonstrated` with evidence. A design ID the change affects but does not
cite is a finding. A reviewer may reject drift by citing an invariant: "breaks
INV-BCK-4" needs no further argument than a witness program.

**Subsystem checklists.** The reviewer runs section 11 of the owning subsystem
document, plus this generic list:
1. Do the trailers match what the change does?
2. Is every new fact produced by its registered producer only (INV-X-3)?
3. Is there a catch-all arm over a core enum (INV-X-4)?
4. Are budgets still met (INV-X-9)?
5. Does every fix come with a regression, and every internal-error fix with its
   valid twin (INV-TEST-2)?
6. Is the defect ledger updated with the finding layer?
7. Is anything tracked that belongs in the evidence store?

**Severity and blocking.**
- **P1:** wrong code, soundness, a violated invariant, or a gate failure.
  Blocks.
- **P2:** a missing test for a claimed ID, a behaviour gap, or a false
  rejection. Blocks only when it concerns a claimed ID.
- **P3:** style, naming or wording. Never blocks; fixed in the same change or
  in the next one.

**Rechecks.** The same reviewer, resumed, checks only the delta. After two
rounds the change is split or redesigned (REQ-PROC-2).

**Recording the finding layer.** Every finding in a review report names the
mechanical layer that should have found it. A reviewer-found defect whose
answer is "none" is a missing layer, and the next change adds the axis value,
seed or check. This is how review cost falls over time instead of becoming the
only defect finder, as it was in Buk (11 of 22).

### 7.3 One writer per owner module

- A **wave** is a set of changes developed in parallel between two integration
  points. The coordinator keeps a registry: owner module → current writer.
- A writer edits only modules it holds. An edit needed in another owner's
  module becomes a request to that writer, or waits for the next wave.
- Owner modules are small enough to hold in an agent's context: files ≤ 1,500
  lines and functions ≤ 200 lines (TEST-A4), so writers need no rotation inside
  one owner module.
- Parallel work happens across owners. Changes that share an owner are
  sequenced, not merged after the fact; Buk's merge-interaction defects came
  from parallel edits of one owner file.

### 7.4 The design-amendment procedure

1. The amendment changes the design document **before** the code: it adds,
   changes or retires IDs (retired IDs stay in their tables, marked retired,
   never reused).
2. It states the reason, the IDs affected, the deliverables moved, and the
   tests that will prove the new text.
3. It is reviewed at the tier of the code it enables. An amendment to the
   intrinsic or lang-item lists, the catalog, the rule tables or the runtime
   contracts is Tier 3 and needs sign-off from the subsystems named in the
   document.
4. The decision log gets one line.
5. Only then may code that depends on the amendment merge
   (INV-PROC-4).

An amendment that changes language semantics also updates
[../03-language.md](../03-language.md) and the reference token count, and
migrates Std and flagship code in the code change that follows
([12-std](12-std.md) §7.6 rule 3).

### 7.5 Failure handling

- **A defect class** is the triple (subsystem, failure class, mechanism class),
  as written in the defect ledger. Mechanism classes come from the subsystem's
  `FAIL` table and the Buk taxonomy (two producers, missing arm, missing fact,
  not enumerated, oracle-blind, masked by an internal error, phase order, merge
  interaction).
- **The first defect** of a class is fixed with a regression and, where it
  applies, a seed.
- **The second defect of the same class stops route fixes.** The subsystem
  owner writes an amendment or a new invariant with a mechanical test (a
  lattice axis, a seed or an architecture check) that makes the class
  impossible or detected. Fixes resume after that merges. This is 00 §10 and
  Buk lesson RC7 (six review rounds of widening lists).
- **A missed gate is never carried forward** (Buk carried its performance
  gates through GT1–GT5). What happens instead is fixed in advance below.
- **A missed budget during development** (file size, suite time) stops feature
  work in the affected owner until it is met.

#### 7.5.1 The failed-gate policy (R14-4, D-275)

1. **One iteration.** A gate that fails at a milestone exit gets one iteration:
   at most 25% of the milestone's calendar estimate (one week at M0), spent
   only on the failing gate's owner modules. The rest of the milestone's
   writers start nothing of the next milestone.
2. **Then the lever.** If the gate still fails, the coordinator pulls the gate's
   pre-registered lever from the table below, records it as one decision-log
   line, and the milestone exits under the lever's **degraded contract**. A
   lever never weakens a soundness gate: a soundness miss has no lever except
   the D-Q1 fallback.
3. **No second iteration, no new lever.** A gate with no row below gets a
   written redesign accepted by the owner before the exit, as before.

| Gate | Lever (pulled after one iteration) | Degraded contract |
| --- | --- | --- |
| G0-1 synthetic benchmark (D-166) | Coarsen the failing product's keys to module granularity for that product only | E2 and E3 read "bodies ≤ the bodies of the edited module"; re-gated at M2 with the item-level keys as the target |
| G0-2 loop budget (D-197) | D-291's structural fallback: split the slow crate | The crate count rises by the split; TEST-A3's order is amended |
| G0-3 corpus harness | Unmarked or unparseable blocks become `parse` cases | Those examples lose run evidence until their milestone |
| G0-4 budget and ID checker | None: the checker is the M0 product | Written redesign |
| M1 rule table ≤ 30 rules, zero unsound acceptances | The D-Q1 fallback (§7.5.2) | The rejected patterns and their Std alternatives of §7.5.2 |
| M1 runtime criteria (10 §7.14) | D-Q4 fallback F1 (§7.5.2) | 10-runtime §7.15 |
| M2 backend shoot-out (D-191) | Self-deciding: Cranelift is deleted | LLVM `O0` is the debug backend; T4 and T7 are re-derived for it |
| M3 T1–T3 | Defer the per-function parallelism of the slowest stage to M4 | M4's Std layer 1 shrinks to the modules flagship 1 imports until T1–T3 pass |
| M4 FFI fixtures F1–F3 (D-98, D-242) | 1.0 ships the raw layer only | The safe generator moves post-1.0; Std's generated `std/os/*` safe wrappers are hand-written for the Std surface only |
| M4 T4, T7, T8, T14 | Drop the platform-specific partition keying of D-165 for the failing target | That target's E1 and T7 rows read "per file" instead of "per partition" |
| M5 flagship 2 at 10K connections | Std's `net` serves on one poller thread per core with no work stealing for I/O tasks | Latency gates (M6) re-registered for the simpler runtime |
| M6 Std hot paths within 10% | Pre-approved D-74 (`MulWide`), else a written exception per path | The exception is listed in 12 §12.4 |
| M6 Std breadth | 12-std §9's order: `math` linear algebra, `time/zones`, `regex` compile-time patterns go to extended packages | Layer 3 for 1.0 shrinks |
| M6 ZAB gates (D-Q6) | Documentation and diagnostic work only; no language change | The ZAB report states the miss |
| Std freeze gates (D-219) | The failing item stays provisional and leaves the 1.0 freeze | It ships in an extended package |

#### 7.5.2 Fallbacks as degraded contracts (R14-3, D-274)

A fallback is a contract the user can read, with its cost, and it is agreed
now. Two are worked here; 17 §17.1 points every other fallback at a row of
this kind.

**D-Q1, the view model.** *Trigger:* the M1 lattice or oracle finds an unsound
acceptance that no local rule fixes, or the table needs a 31st rule. *Contract:*
the pattern that needs the rule is rejected with an existing code and a Std
alternative; a boundary fact is never inferred (P3). The pre-agreed answer to
"more than 30 rules are needed at M1" is this list, applied in order until the
table fits; each entry removes a rule clause:

| Order | Pattern rejected | Rule clause removed | Code | Std alternative | User-visible cost |
| ---: | --- | --- | --- | --- | --- |
| 1 | A view-kind `T` in `Cell`/`RefCell` | R13's view clause (R4's `Cell` exception) | ZK0113 | `Pool[T]` with `Handle[T]`, or an owned `RefCell[T]` | A generation check per handle access (**E**: one load and compare) |
| 2 | View-kind arena elements | R26's view-element clause | ZK0113 | Owned `NoDrop` nodes in the arena, linked by `Handle` | As row 1, plus one index per link |
| 3 | Two-phase `change` arguments (D-52) | R14's activation clause | ZK0120 | Bind the argument first: `let n = list.Len(); list.Push(n)` | One line per such call |

*Worked instance (row 1).* H23's arena graph links nodes through
`Cell[?view Node]` and is accepted today (06 R26). Under the fallback it is
rejected:

```zaken
// corpus: parse
// Accepted today (06 R13, H23). Under the D-Q1 fallback row 1 it is rejected with ZK0113.
view struct Node { next: Cell[?view Node]; value: int }
```

and the program is written with handles instead, which every version of the
design accepts:

```zaken
// corpus: parse
// The handle form, legal with or without the fallback (16-memory-control, Pool and Handle).
struct Node { next: ?mem.Handle[Node]; value: int }
func Link(change pool: mem.Pool[Node], a: mem.Handle[Node], b: mem.Handle[Node]) {
    pool.GetMut(a)!.next = b
}
```

The cost is the generation check on each `GetMut`, a panic on a stale handle
(`!` on `none`), and a `change pool` argument where the view version needed none. F8 and F9 of round 3 are fixed
in 06 (R14, R16), so D-Q1's fallback is not blocked on them.

**D-Q4, the runtime.** *Trigger:* the M1 prototype misses 10-runtime §7.14.
*Contract:* F1, an OS thread per task, with identical semantics
(10-runtime §7.15). *Worked instance:* flagship 2 still serves 10K
connections, but at the edge of F1's ≈ 10,000-task range instead of a tenth
of the 100K target; DEL-RT-M5-4 becomes 10K tasks; idle task memory is
≈ 20–40 KiB instead of ≤ 16 KiB and park-to-resume ≈ 1–5 µs instead of ≤ 1 µs
(all **E**). A server written one task per connection keeps compiling and
running unchanged; above ≈ 10,000 connections it must batch connections per
task. No language rule and no program changes.

### 7.6 Evidence storage

- All logs, measurement dumps, review reports, lattice and fuzz corpora,
  benchmark records and generated programs go to the **evidence store**:
  `.zaken-dev/evidence/<yyyy-mm-dd>/<change-or-milestone>/`, outside git
  (11 §11.10 rule 3), written by `zaken dev evidence`.
- Change-flow evidence is kept for 90 days. Milestone-exit evidence is
  archived (compressed) for the life of the project, outside the repository.
- What is committed: one-line summaries in the milestone record and the
  decision log, and the review summary trailer.
- `zaken dev check` rejects tracked evidence (INV-PROC-6).

**Zaken's evidence budget (R14-6, D-276).** All limits are targets (**E**) and checked at every milestone exit:

| Item | Budget | Checked by |
| --- | --- | --- |
| Tracked evidence (logs, dumps, review reports, receipts, generated programs) | 0 bytes | INV-PROC-6 |
| Tracked process text (`process/*.md`, `flagship/*/FRICTION.md`, `known-weaknesses.md`) | ≤ 5% of the compiler's lines | `zaken dev check` |
| The milestone record | ≤ 60 lines per milestone | Line count |
| The decision log | ≤ 100 KB until 1.0 (REQ-PROC-7) | File size |
| Review reports per change | One summary trailer line in git; the report in the store | INV-PROC-3 |
| Receipts | One per milestone exit and one per release, in the store; their hashes in the milestone record | DEL-PROC-M4-2 |
| Evidence store per milestone exit | ≤ 2 GB compressed | `zaken dev exit-run` |
| Change-flow evidence | 90 days, then deleted | `zaken dev evidence --prune` |

For scale, Buk's `roadmap/assessments` holds 6,029 files and 9.44M newline-separated "lines"; about 41% of those
lines are binaries (`.dll`, `.exe`, `.obj`). Its text alone is ≈ 5.57M lines, ≈ 21× the 259,305-line compiler:
1.30M lines of `.fs` copies, 2.19M of JSON and 55K of Markdown (reader-b fact check 3, **D**).

### 7.7 Budgets as gates

| Budget | Limit | Checked | When it fails |
| --- | --- | --- | --- |
| File / function size | 1,500 / 200 lines, no allowlist | every change | the change is rejected |
| Crates and direction | 13 library crates and 3 binaries (D-197); 00 §2 order | every change | rejected without an amendment |
| IRs | 2 | every change | rejected without an amendment |
| Intrinsics / lang items | ≤ 25 / ≤ 20 | every change | rejected without an amendment |
| Keywords / reference tokens / diagnostic codes | 36 reserved (owner budget; 41 counted like Buk's lexer, D-256) / ≤ 35K / ≤ 250 at 1.0 | every change | rejected |
| Verification code | ≤ 10% of the compiler | every change | rejected |
| Harness / test infrastructure | ≤ 5,000 / ≤ 15,000 lines | every change | rejected |
| `cargo check -p <crate>` / workspace `cargo check` / one crate's tests / edit to focused test / full suite | 1.5 s / 3 s / 15 s / 10 s / 10 min | measured each milestone; suite every run | feature work stops until met |
| Work-count invariants E0–E14 | [13-testing](13-testing.md) §7.8 | every compiler change, from their gating milestone | rejected |
| Allocation per scenario | ≤ +10% against the last milestone record | every compiler change | rejected |
| Timed targets T1–T15, runtime and Std baselines | at their gating milestone | milestone exit | the milestone does not exit |

Wall times outside their gating milestone are warnings (12 §12.5).

### 7.8 Flagship programs and friction logs

| Milestone | Program | What it proves |
| --- | --- | --- |
| M2–M3 | The interpreter program track: hard cases H1–H23 and bsum's pure modules under `zaken run --interp` | The front end and analyses on real code before native code exists |
| M4 | **Flagship 1:** bsum and wordfreq ported from Buk | Layer 1, native code, the runtime; output identical to Buk's bsum goldens |
| M5 | **Flagship 2:** a TCP service, an HTTP/1.1 static server like Buk's `showcase/serve.buk` sketch | Layer 2, 10K connections, derive and JSON |
| M6 | **Flagship 3:** a tool people use (a build tool, a static site generator, or the Zaken formatter in Zaken) | Layer 3, release builds, tools |
| M7 | All three in production use | 1.0 |

From M4, the current flagship does something new at least every two weeks
(11 §11.10 rule 1), and no milestone is spent only on precision or performance
while the flagship lacks a basic capability.

**Friction log format** (`flagship/<name>/FRICTION.md`), kept from Buk's
`PAIN-POINTS.md`:

```text
| ID | Opened | Symptom (one line) | Resolving item | Status |
| F-bsum-07 | M4 | Map has no Update with a default; three lines per count | STD: Map.Update (DEL-STD-M4-1) | resolved !241 |
```

Every entry names the Std or language item that resolves it. An entry still
open two milestones after it was opened fails the milestone exit (00 §11
rule 3, INV-STD-16).

### 7.9 Generated agent-context files

`AGENTS.md` (and any tool-specific copy) is generated by `zaken dev context`
from:
1. `process/agent-rules.md`, the hand-written rules (≤ 120 lines, no numbers,
   no status);
2. the design index: documents, owners, ID prefixes;
3. the current milestone and its open deliverables, from the matrix and the
   merged trailers;
4. measured numbers from the last records in the evidence store: compiler
   lines per crate, suite time, gate results, each with its date;
5. the language reference digest and the Std index (AF-L1).

The generated file embeds the hash of its inputs; TEST-A10 fails when it is
stale. A number in an agent-facing file that is not generated is a review
finding (11 §11.10 rule 6). Buk's context file quoted a 168K-line compiler
(it was 259K) and suite times two to three times below the measured ones.

### 7.10 The decision log

- One row per ruling (§4.5), appended, never rewritten. A superseding ruling
  names the one it replaces.
- The first rows record the owner's decisions D1–D12 (16 §16.1) and the
  decision record of [../17-open-questions.md](../17-open-questions.md)
  (D-Q1–D-Q27, D-28 onward), one row each.
- Rationale lives in the amendment that carried it or in the design section it
  cites, never in the log.
- Routine coordinator rulings within a settled design are logged the same way,
  so the owner can review them in one sitting.

### 7.11 How the process prevents each Buk process failure

| Buk failure (evidence) | Zaken rule | Mechanical check |
| --- | --- | --- |
| **Evidence bloat**: 6,029 assessment files; ≈ 5.57M text lines, ≈ 21× the compiler (9.44M including binaries); a 270K-line diff log in one week | Evidence store outside git; one-line summaries only (§7.6) | INV-PROC-6; REQ-PROC-1 |
| **Ceremony**: Tier C on nearly all compiler code; receipts binding exact hashes on every change; 15,684 lines of harness; 579 review reports | Two tiers, Tier 3 only for the soundness core (§7.2); receipts at milestone exits only; harness ≤ 5,000 lines; P3 never blocks | `review_floor`; TEST-A5 |
| **Depth before breadth**: 54% of commits BORROW or PERF; Std flat at 9.2K lines; dogfood 1.2K | Flagship per milestone; no precision-only or performance-only stretch while the flagship lacks a capability; balanced deliverables matrix (§4.3) | Standing exit check "the flagship does something new"; friction-log age |
| **Carried red tests**: 466 known golden reds in every wave run | No expected-failure mechanism; fix or delete in the same change | INV-TEST-1 |
| **Stale instruction files**: context file 35% below the real compiler size, suite times 2–3× too fast | Generated agent context with measured numbers (§7.9) | TEST-A10 |
| **Route-by-route fixing**: six review rounds of widening lists | Second defect of a class stops route fixes (§7.5) | INV-PROC-5 |
| **Missed gates carried** (GT1–GT5) | A missed gate is fixed or redesigned before the exit | INV-PROC-10 |
| **Exact golden counters** (mirWork rulings) | Work-count invariants, never exact goldens | INV-TEST-6 |
| **Decision log of 562 KB** | One-line rows, rationale linked | INV-PROC-7; REQ-PROC-7 |
| **Merge interaction in shared owner files**; 13K-line files; 31 writer rotations in one sprint | One writer per owner module per wave; small files | INV-PROC-2; TEST-A4 |
| **Slow inner loop**: 95.6 s self-build, 24–38 min suites | Loop budgets as gates | §7.7 |
| **Docs-only churn**: 909 docs-only commits against 599 code-only | Docs-only share under 30% per milestone | REQ-PROC-1 |
| **Reviews as the only defect finder** (11 of 22; tests 0) | Finding layer recorded; every reviewer finding names the missing mechanical layer, which is then added | INV-PROC-9; REQ-PROC-8 |

### 7.12 The Buk ceremony audit (R14-6)

Every Buk process artifact is kept, dropped or replaced. Nothing survives by rename alone: a kept artifact names the
Buk failure it prevented, and a replaced one names the cheaper mechanism. Buk's costs are from
[../01-buk-assessment.md](../01-buk-assessment.md) §1.1 and research/02 (**D**); Zaken's are budgets (**E**).

| Buk artifact | Buk evidence cost | Verdict | Zaken form and cost |
| --- | --- | --- | --- |
| Slice specifications (`roadmap/slices/`) | 373 specs | **Drop** | The design IDs are the specification; trailers name them (§3.1). Cost: one trailer block per change |
| Review tiers A/B/C, floor computed from paths | Tier C on most compiler code | **Replace** | Two tiers; Tier 3 only on the **3** rows of §4.4; no default tier (D-272). Cost: three reviews per soundness-core change |
| Review reports (`buk.review.v1`) | 579 reports, tracked | **Replace** | `zaken.review.v1` in the evidence store; one trailer line in git |
| S3 receipts binding exact hashes on every landing | One per landing | **Replace** | One receipt per milestone exit and release (DEL-PROC-M4-2) |
| `roadmap/assessments/` (gate records, logs, copies) | 6,029 files, ≈ 5.57M text lines | **Replace** | The evidence store outside git; ≤ 60-line milestone record (§7.6) |
| The decision log | 562 rows, 562 KB, rationale inline | **Keep, reshaped** | One-line rows, rationale linked, ≤ 100 KB (INV-PROC-7) |
| Status ledgers (`status/*.json`) separating designed from implemented | Hand-maintained JSON | **Replace** | `milestone_status` from the merged trailers (§3.2); no hand-written state |
| `CONTEXT.md` / `AGENTS.md`, hand-written | Stale by 35% on compiler size | **Replace** | Generated context with measured numbers (§7.9, TEST-A10) |
| The `buk.ps1` harness and its gates | 15,684 lines | **Replace** | `zaken dev`, harness ≤ 5,000 lines (REQ-PROC-5) |
| Test-affinity rules for `test -Affected` | One rule per test file | **Replace** | `--affected` from the query graph's read-sets; no hand rules |
| Worktree per slice, one writer per worktree | 31 rotations and 47 handoffs in one sprint | **Replace** | One writer per owner module per wave (§7.3); small files remove rotation |
| Integration branches and the merge train | Wave-wide S3 per integration | **Drop** | Owner modules do not overlap, so changes merge in order; no train |
| Rebase carry-over of reviews | A harness rule set | **Drop** | Review binds to IDs and the change, not to a hash |
| The docs profile (docs-only S3) | 909 docs-only commits | **Replace** | Docs-only share < 30% per milestone (REQ-PROC-1); amendments are ordinary changes |
| Authority grants (DPAPI-signed, per machine) | Every native build of a Std program | **Drop** | Std is trusted by package identity; no per-machine grant |
| Performance gate records (GT1–GT5) | Measured, missed, carried five times | **Keep, reshaped** | Gates at milestone exits with the failed-gate policy (§7.5.1); never carried |
| Completion matrix per wave | One per integration | **Keep, reshaped** | The deliverables matrix (§4.3) and `milestone_status` |
| `PAIN-POINTS.md` friction log | One file | **Keep** | `FRICTION.md` per flagship with an age gate (§7.8) |
| Header-driven corpus format | — (its best test asset) | **Keep** | [13-testing](13-testing.md) §4.1 |
| Greenfield rule (one owner, delete what you replace) | — | **Keep** | One producer per fact (INV-X-3) |

## 8. Failure modes

| ID | Class | What goes wrong | Detection | Response |
| --- | --- | --- | --- | --- |
| FAIL-PROC-1 | process | Trailers become boilerplate that cites IDs without delivering them | The reviewer's per-ID verdicts; milestone exit compares delivered IDs with tests | A false `met` is a P1 finding |
| FAIL-PROC-2 | process | Tier 3 creep: paths reclassified until everything is Tier 3 | The share of Tier 3 changes per milestone in the milestone record | The owner reviews the owner-module table if the share exceeds 30% |
| FAIL-PROC-3 | process | Amendments pile up faster than code | Docs-only share (REQ-PROC-1) | Owner review of the design churn |
| FAIL-PROC-4 | process | The evidence store is lost, and with it the raw data behind a gate | Milestone archives are copied to a second disk by the exit run | Re-run the exit run if needed |
| FAIL-PROC-5 | process | A wave assigns one owner module to two writers | Wave registry | The later change is refused at merge |
| FAIL-PROC-6 | process | Friction entries are closed by rewording, not by a merged item | Each `resolved` status names a change; the checker validates the change exists | P2 finding |

## 9. Deliverables

| ID | Milestone | Deliverable | Acceptance |
| --- | --- | --- | --- |
| DEL-PROC-M0-1 | M0 | `process/decisions.md` with D1–D12 and the decision record of chapter 17 | One row per ruling; line check passes |
| DEL-PROC-M0-2 | M0 | `zaken dev ids` (change-ID checker) and the `DesignIndex` parser | Rejects unknown, retired and wrong-milestone IDs in fixtures |
| DEL-PROC-M0-3 | M0 | The evidence store writer and INV-PROC-6 check | A tracked log in a fixture fails the check |
| DEL-PROC-M0-4 | M0 | The review report schema and summary trailer | Schema validation in `zaken dev check` |
| DEL-PROC-M0-5 | M0 | `zaken dev context` and `process/agent-rules.md` | The generated file carries its input hash; TEST-A10 detects a stale copy |
| DEL-PROC-M0-6 | M0 | The defect ledger and its format check | Fixture lines validate |
| DEL-PROC-M1-1 | M1 | The first milestone record, including the runtime decision and the rule-table freeze | Record written; owner sign-off |
| DEL-PROC-M2-1 | M2 | `review_floor` from the owner-module table | The computed floor matches the table on fixtures |
| DEL-PROC-M2-2 | M2 | `zaken dev exit-run` orchestrating the milestone-exit run | Runs every gate of the milestone and writes the record |
| DEL-PROC-M4-1 | M4 | Friction-log format check and the age gate | An entry older than two milestones fails the exit |
| DEL-PROC-M4-2 | M4 | The first milestone receipt binding the exit run's results to the candidate commit | Receipt stored in the evidence store; its hash in the milestone record |
| DEL-PROC-M6-1 | M6 | The layer review from the defect ledger (with TEST) | Report in the milestone record |
| DEL-PROC-M7-1 | M7 | The release receipt and the edition-change process | The 1.0 release carries a receipt |

## 10. Tests

- Fixtures for every check in `zaken_driver::dev` (trailers, floors, evidence,
  freshness, ledger and log formats).
- A dry-run of `zaken dev exit-run` at M2 against M1's gates, so the exit
  procedure is exercised before it matters.
- Process metrics (REQ-PROC-1, -2, -8) computed at every milestone exit.

## 11. Review checklist

1. Does a process change add a gate? Then name the defect class or Buk failure
   it prevents and its cost in suite or review time.
2. Does it add tracked files that grow with activity? Those belong in the
   evidence store.
3. Does it add a human step on every change? Prefer a mechanical check.
4. Does it keep the harness under 5,000 lines?
5. Are numbers in agent-facing text generated?

## 12. Open items

| ID | Item | Decision needed |
| --- | --- | --- |
| O-1 | **Milestone-exit run time.** 3 h ([13-testing](13-testing.md) REQ-TEST-4) is this design's figure | Owner accepts |
