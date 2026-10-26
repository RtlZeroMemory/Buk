# Zaken engineering design: testing (TEST)

Status: design for review. Nothing here is implemented, and no number in this
document is a measurement.

This document owns every test layer of the toolchain: the corpus and its file
format, the corpus families, the lattice generator and its `wrong-contract`
judge, the oracle harness, differential testing, the fix-it harness, fuzzing,
the benchmark harness with scenarios E0–E13, the architecture tests, and the
test-time budgets. The proposal sources are
[../11-compiler.md](../11-compiler.md) §11.7–11.8,
[../12-performance.md](../12-performance.md) §12.5–12.6,
[../13-agent-tooling.md](../13-agent-tooling.md) and the Buk audit's test
diagnosis ([../01-buk-assessment.md](../01-buk-assessment.md) §1.4,
[../research/02-buk-compiler-process.md](../research/02-buk-compiler-process.md) §8–10).

**The claim this design must make good.** In Buk's borrow sprint, writers
found 11 of the 22 wrong-code defects, reviewers found 11, and every test layer
found none. In Zaken each defect class of the Buk audit is either impossible by
construction or detected by a mechanical layer before a reviewer sees the
change (§7.12). Reviews stay, but a review is not the first line of defence.

## 1. Purpose and scope

- Prove behaviour end to end with a file-based corpus.
- Prove that rules hold on programs nobody wrote by hand: generated lattices
  with expected verdicts derived from the rule tables.
- Prove soundness independently of the checker: a dynamic oracle with a
  different algorithm.
- Prove backend correctness: differential runs.
- Prove agent-facing fixes: the fix-it harness.
- Prove robustness: fuzzing.
- Prove build speed: work-count invariants and timed targets.
- Prove structure: architecture tests.
- Keep all of it inside its time budgets.

**Non-goals:**
- No CI service and no scheduled runs. Every layer is a command
  (`zaken dev …`) run in the change flow or at a milestone exit (owner rule:
  Buk has no CI or nightly runs).
- No exact golden work counts (Buk's mirWork ceremony). Gates are invariants.
- No expected-failure lists, no quarantine and no `#[ignore]`.
- No test layer that re-runs the producer it checks (Buk's audit RC4).
- The mechanized Zaken-0 proof is owned by BCK and INT, not here.

## 2. Owner

| Path | Content |
| --- | --- |
| `zaken_testkit/src/corpus/` | Header parser, corpus runner, JSON-lines events |
| `zaken_lattice/` (crate) | Generator, the independent reference model, the `wrong-contract` judge, shrinking (00 §2: the model's independence is a crate boundary) |
| `zaken_testkit/src/{oracle, diff, fixit, trace}.rs` | Oracle, differential and fix-it drivers; the trace comparator (§7.5.1) |
| `zaken_testkit/src/bench/` | Program generator (5 shapes), edit scenarios, counters, invariant checks, `zaken dev bench --gate` |
| `zaken_testkit/src/dev/check/` | Architecture tests and budgets (`zaken dev check`) |
| `tools/extract_corpus.py`, `tools/zaken_check.py` | The design-set corpus extractor (X-3) and the budget and ID checker (X-1, X-4, X-7), until `zaken dev check` absorbs them |
| `fuzz/` | `cargo fuzz` targets (one file each) |
| `tests/corpus/` | Corpus cases |
| `tests/seeds/` | Seeded-defect patches (§7.11) |

The rule tables, lattice axes and expectation tables that the lattice reads
are owned by their subsystems: [06-borrowck](06-borrowck.md) (views, ≤ 30
rules), [07-analyses](07-analyses.md) (moves and drops, must-finish,
errors, task crossing) and [10-runtime](10-runtime.md) (cancellation). TEST
owns the generator, the reference model that evaluates the expectation
tables, and the judge (§3.3).

**Writers.** One writer per `zaken_testkit` subdirectory, and one for
`zaken_lattice`, per wave. Tier 1 review, except `zaken_lattice` and the oracle
driver, which are Tier 3 because a bug there hides soundness bugs
([14-process](14-process.md) §4.4).

## 3. Interfaces

### 3.1 Commands

| Command | Runs | Used |
| --- | --- | --- |
| `zaken test` | User tests in a package (Std's test runner) | Everyone |
| `zaken dev test [--affected] [--filter F]` | The suite of §7.13: unit tests, corpus, lattice sample, oracle sample, architecture tests | Every change |
| `zaken dev lattice --family L1 [--full \| --pairwise \| --sample N --seed S]` | Lattice families | Change flow (sample), milestone exit (full) |
| `zaken dev oracle [--all]` | Oracle over accepted corpus and lattice programs | Change flow (affected), milestone exit (all) |
| `zaken dev diff [--backends interp,cranelift,llvm]` | Differential runs | Change flow (affected), milestone exit (all) |
| `zaken dev fixit` | The fix-it harness | Change flow when diagnostics change |
| `zaken dev fuzz --target T --minutes M` | One fuzz target | Owner crate changes (smoke), milestone exit (campaign) |
| `zaken dev bench [--scenario E2] [--size 100k]` | Benchmark harness | Change flow on compiler changes (invariants), milestone exit (timed targets) |
| `zaken dev check` | Architecture tests and budgets | Every change |
| `zaken dev seeds` | The seeded-defect suite | Milestone exit |

All commands write JSON-lines events (AF-T4) to stdout and full logs to the
evidence store ([14-process](14-process.md) §7.6), never into the repository.

### 3.2 Rust-level contracts

```rust
// zaken_driver::testkit::corpus
pub enum Mode { Run, Fail, Check, Fix }
pub enum Backend { Interp, Cranelift, Llvm }
pub enum RuntimeMode { Multi, Single, None }
pub struct Expectations {
    pub mode: Mode,
    pub exit: i32,                         // default 42
    pub stdout: Option<String>,            // exact, joined with '\n'
    pub stderr_contains: Vec<String>,
    pub panic: Option<String>,             // exit 101 and a message substring
    pub errors: Vec<ExpectedDiag>,         // a multiset
    pub fixes: Vec<DiagCode>,              // Fix mode: codes whose fixes must apply cleanly
    pub backends: BackendSet,              // default: every backend available at the current milestone
    pub runtime: RuntimeMode,
    pub sched_seed: Option<u64>,
    pub targets: TargetSet,
    pub differential: bool,                // default true
    pub origin: Option<LatticeOrigin>,     // for promoted lattice cells
}
pub struct ExpectedDiag { pub code: DiagCode, pub at: Option<(FileRel, u32, u32)> }
pub fn parse_header(src: &str) -> Result<Expectations, HeaderError>;
pub fn run_case(case: &CaseId, exp: &Expectations, env: &RunEnv) -> CaseOutcome;

pub enum CaseOutcome {
    Pass,
    Fail(Mismatch),                        // carries actual diagnostics or exit/stdout
    InternalError(Ice),                    // always a failure (INV-X-7)
    OracleViolation(Violation),
    Timeout,
}
pub struct TestEvent { pub schema: &'static str /* "zaken.test.v1" */, pub id: StableTestId,
                       pub outcome: OutcomeKind, pub ms: u32, pub detail: Option<serde_json::Value> }
```

```rust
// zaken_driver::testkit::lattice
pub struct Family { pub id: FamilyId, pub axes: Vec<Axis>, pub template: TemplateId }
pub struct Axis { pub name: &'static str, pub values: Vec<AxisValue> }
pub struct Cell { pub family: FamilyId, pub point: Vec<AxisValueId> }
pub enum Verdict {
    Accept { value: i32, contract: Contract },          // expected exit value and published facts
    Reject { codes: Vec<DiagCode>, rules: Vec<RuleId> },
    Unmodeled,                                          // the rule table does not settle the cell
}
pub struct Contract { pub result_deps: BTreeSet<ParamName>,   // the view dependency set
                      pub error_set: BTreeSet<TypeName>,
                      pub must_finish_discharged: bool }
pub trait ReferenceModel { fn decide(&self, cell: &Cell, table: &ExpectationTable) -> Verdict; }
pub fn generate(cell: &Cell) -> GeneratedProgram;      // Zaken source text plus Expectations
pub fn judge(cell: &Cell, expected: &Verdict, actual: &CompileAndRun) -> Judgement;
pub enum Judgement { Pass, WrongVerdict, WrongContract(Understated), WrongValue, OracleViolation(Violation), Unmodeled }
```

### 3.3 Interface to the rule tables and expectation tables

Each family's axes and expected verdicts are owned by the subsystem whose rules
it tests; TEST owns the generator, the templates, the evaluator of the
expectation tables (the **reference model**) and the judge.

| Family | Axes owned by | Rule table | Expectation table (declarative, never generated from the checker) |
| --- | --- | --- | --- |
| TEST-L1 views | [06-borrowck](06-borrowck.md) §10.2 | `rules.toml` (R1–R27) | `lattice/expect.toml` (BCK): per (producer, holder, route) the dependency mode (borrow or inherit) and the protected place; per conflict-op the conflict class; "abort" for R26's dynamic cells |
| TEST-L2 errors | [07-analyses](07-analyses.md) §10 | the errors rules of 07 | `lattice/expect-errors.toml` (ANL) |
| TEST-L3 moves, drops, must-finish | 07-analyses §10 | the moves, drops and must-finish rules of 07 | `lattice/expect-moves.toml` (ANL), including the expected drop order |
| TEST-L4 task crossing | 07-analyses §10 and 06-borrowck R27 | 07's tasks rules; R27 | `lattice/expect-tasks.toml` (ANL with BCK) |
| TEST-L5 cancellation | [10-runtime](10-runtime.md) §7.7 with 07-analyses (ZK0419) | RT §7.7 rules; INV-ANL-9 | `lattice/expect-cancel.toml` (RT with ANL) |

- **The reference model** is the evaluator of these tables: given a cell, it
  derives the expected verdict, the expected contract (dependency set, error
  set, must-finish discharge), the expected exit value and the expected drop
  order. It is a small decision procedure over the tables' columns, written
  in `testkit::lattice::model`, and documented next to its code.
- **Independence.** The model links no compiler crate except `zaken_base` and
  `zaken_diag` (for codes). TEST-A2 fails if `testkit::lattice::model` imports
  `zaken_sema`, `zaken_mir` or `zaken_interp`.
- **Agreement.** Every `RuleId` the compiler cites in a diagnostic's `facts`
  must exist in its table; a rule that no cell exercises is reported as
  uncovered; an expectation row that names an unknown rule fails the
  generator.
- **Triage** of a disagreement follows 06-borrowck §10.2: the oracle decides
  between a soundness bug, a wrong expectation or template, and a false
  rejection.

### 3.4 Facts read

Tests read compiler facts only through public tool surfaces: diagnostics JSON,
`zaken query` (signature, `loans-at`, `can-fail`), and the counters of
`--timings --json`. No test reaches into a compiler data structure, so a
refactor never breaks a test that checks behaviour.

## 4. Data structures

### 4.1 The corpus header

The header is the comment block before the first code line. The format keeps
Buk's rules, which were its best test asset (research/02 §9), and renames them
for Zaken:

```text
// corpus: fail
// expect-error: ZK0120 @ 14:13
// expect-error: ZK0416
// backends: interp llvm

// Zaken proposal — a list mutated while its iterator is live (H3)
export func Main(args: str[], in alloc): int {
    var list = List[int].New()
    …
}
```

| Directive | Modes | Meaning |
| --- | --- | --- |
| `corpus: run \| fail \| check \| fix` | all; required, once | `run` builds and runs; `fail` must be rejected with exactly the listed diagnostics; `check` must check clean and is not run; `fix` must fail as listed and reach clean through `zaken fix` alone |
| `expect-exit: N` | run; once | Default 42, so an accidental 0 never passes |
| `expect-stdout: text` | run; repeatable | Exact; lines joined with `\n`; an empty directive ends the output with a newline |
| `expect-stderr-contains: text` | run; repeatable | Substring |
| `expect-panic: text` | run; once | Exit 101 and the message substring; implies a subprocess |
| `expect-error: ZK#### [@ [file:]line:col]` | fail, fix; repeatable | The reported codes equal the listed codes as a multiset; a position needs a diagnostic of that code starting there |
| `expect-fix: ZK####` | fix; repeatable | That code's machine-applicable fix must apply; the result must check clean, re-applying must change nothing, and the formatter must not change it |
| `backends: interp cranelift llvm` | run; once | Default: every backend available at the milestone |
| `runtime: multi \| single \| none` | run, check; once | Default `multi` |
| `sched-seed: N` | run; repeatable | Run once per seed in the seeded single-thread runtime |
| `target: windows \| linux \| macos` | all; repeatable | Restrict to targets |
| `differential: off — reason` | run; once | Excluded from TEST-D1; the reason is required, and at most 1% of run cases may use it |
| `lattice-origin: L1 cell-id` | any; once | Set on promoted lattice cells |

**Strictness** (all from Buk):
- A comment beginning with a lowercase `key:` is a directive. An unknown key,
  a duplicate single-use key, or an expectation that does not apply to the mode
  fails the case.
- A comment that starts like a known key in any letter case or separator style
  (`// Expect-exit 3`, `// expect_stdout: x`) is a malformed directive and fails
  the case.
- A directive-like comment after the first code line fails the case.
- Diagnostic text must name source entities. A message that shows an internal
  identity (`DefId(…)`, `local#3`) fails the case.
- An internal error or an infrastructure failure always fails the case, in
  every mode.

**Package cases.** A directory with a `zaken.toml` is one case; its header is
at the top of the file holding `Main`; positions may name a file relative to
the package root.

### 4.2 Generated cells

A generated cell is a program plus `Expectations` plus its `Verdict`. It is
written to the evidence store, not to the repository, unless it fails, in which
case its shrunk form is promoted to `tests/corpus/lattice/` with a
`lattice-origin` header (§7.3.6).

### 4.3 Benchmark records

```rust
pub struct BenchRecord {
    pub scenario: ScenarioId,             // E0..E14, M0 synthetic, T1..T15, R1..R6, S-<std requirement>
    pub shape: Shape, pub size: Size,     // wide, chain, diamond, comptime, huge; 10k, 100k, 1m
    pub counters: Counters,               // exact work counts (INV-X-11)
    pub wall_ms: f64, pub cpu_ms: f64, pub peak_rss: u64, pub bytes_allocated: u64,
    pub outputs_agree: bool,              // debug versus release outputs
    pub toolchain: ToolchainId,
}
pub struct Counters { pub files_parsed: u32, pub modules_indexed: u32, pub signatures_resolved: u32,
    pub bodies_checked: u32, pub bodies_lowered: u32, pub analyses_run: u32, pub evaluations: u32,
    pub instances: u32, pub partitions_emitted: u32, pub line_tables_emitted: u32, pub links: u32 }
```

## 5. Invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-TEST-1 | No red test is carried: the runner has no expected-failure mechanism, and a change that leaves a red test is rejected | The runner; `zaken dev check` rejects `#[ignore]` and any skip list |
| INV-TEST-2 | Every internal compiler error found by any layer gets a corpus regression in the fixing change, plus a **nearest valid run twin**: the closest accepted program on the same route, which must run correctly under the oracle | Review checklist; the defect ledger links both cases |
| INV-TEST-3 | The lattice reference model shares no code with the compiler's analyses | TEST-A2 import check |
| INV-TEST-4 | Every lattice cell has a decided verdict, or is counted as `Unmodeled`; at the exit of M3 there are zero unmodeled cells in L1–L3, or each is answered by a rule-table amendment | Lattice report |
| INV-TEST-5 | Every accepted generated program is value-discriminating: a stale or dangling read changes its exit value | Generator templates; a template unit test injects a stale read and checks the value changes |
| INV-TEST-6 | Gates are invariants and targets, never exact golden counts | Review of `bench/scenarios.toml`; no field stores an expected absolute count |
| INV-TEST-7 | A test reads compiler facts only through public tool surfaces (§3.4) | TEST-A2 import check: `testkit` imports no compiler crate except through `zaken_driver`'s public API |
| INV-TEST-8 | Every test layer's findings are recorded in the defect ledger with the finding layer; a layer is retired only after three milestones with zero findings | Defect ledger ([14-process](14-process.md) §4.5); retirement is a design amendment |
| INV-TEST-9 | Test outputs are deterministic: stable IDs, stable order, printed seeds | Double-run of `zaken dev test`; property-test reruns with the printed seed reproduce failures |
| INV-TEST-10 | Each fixed defect class has a seeded defect that its named gate detects | `zaken dev seeds` at milestone exits |

## 6. Requirements

| ID | Requirement | Measure |
| --- | --- | --- |
| REQ-TEST-1 | The full suite (`zaken dev test`) runs in ≤ 10 min on the 8-core reference machine | Wall time reported by the runner; exceeding it blocks feature work until fixed (11 §11.8) |
| REQ-TEST-2 | Edit to focused test ≤ 10 s | `zaken dev test --filter` after a one-file edit; the corpus runs through one prebuilt driver binary |
| REQ-TEST-3 | One crate's unit tests ≤ 15 s; `cargo check` after a one-file edit ≤ 3 s | Measured per crate |
| REQ-TEST-4 | The milestone-exit run (full lattice, all oracle, all differential, fuzz campaign, timed benchmarks, seeds) ≤ 3 h on the reference machine | Wall time of `zaken dev exit-run` |
| REQ-TEST-5 | Corpus size: ≥ 500 cases at M2, ≥ 1,000 at M3 (16 §16.2) | Count |
| REQ-TEST-6 | Fix-it harness: 100% of machine-applicable fixes in the compile-fail corpus pass (AF-C3) | Harness report |
| REQ-TEST-7 | Foreign-idiom corpus reaches green through `zaken fix` alone (AF-L7) | Fix-mode cases |
| REQ-TEST-8 | Fuzzing finds no crash, hang or internal error in one CPU-hour per target at each milestone exit | Campaign report |
| REQ-TEST-9 | Harness and gate code ≤ 5,000 lines; test infrastructure ≤ 15,000 lines, of which the lattice generator and reference model ≤ 6,000 | Line counts in `zaken dev check` (§7.10) |
| REQ-TEST-10 | Zero oracle violations on accepted programs; zero unsound acceptances in the lattice | Oracle and lattice reports; gate at M1 (toy IR) and M3 (real MIR), then every milestone |

## 7. Algorithms

### 7.1 The corpus runner

- Cases are discovered at run time; a new case needs no Rust change.
- The runner shards cases over all cores. Each case is compiled by the
  prebuilt driver in a fresh temporary package, using the precompiled Std.
- `run` cases execute with empty stdin and a 30 s limit (60 s for
  `runtime/` stress cases).
- Every case runs on each backend in its `backends` set; a disagreement is a
  TEST-D1 failure.
- Events are emitted as JSON lines with stable IDs (the case path plus
  backend plus seed) in a deterministic order.

### 7.2 Corpus families per subsystem

| Family | Subsystem | Content |
| --- | --- | --- |
| `syntax/`, `syntax/foreign/` | SYN | Grammar, newline rules, recovery; foreign idioms with fixes (AF-L7) |
| `format/` | SYN | Formatter idempotence (`check` cases whose source is already canonical) |
| `resolve/`, `modules/` | RES | Names, imports, visibility, cycles, `.zki` round trips (package cases) |
| `types/`, `generics/`, `interfaces/` | TYP | Inference, generics checked once, conformance, orphan rule, `any I` |
| `memory/moves/`, `memory/drops/` | ANL | Initialization, moves, drop order on every exit |
| `memory/views/` | BCK | H1–H23 (04 §4.11), each with its designed verdict |
| `errors/` | ANL | `fails`, `try`, `catch`, `attempt`, ZK0416–ZK0421 |
| `mustfinish/` | ANL | `@must_finish` on every path |
| `concurrency/` | ANL, RT | `scope`, `spawn`, crossing, cancellation, first failure |
| `runtime/` | RT | Stacks, overflow, entry, pinning, task-local storage, monitor |
| `ffi/import` (including `ffi/import/roots/`), `ffi/bind`, `ffi/callback`, `ffi/export`, `ffi/link`, `ffi/ledger`, `ffi/examples` | FFI, CG, RT | Header import and its roots, binding facts, callbacks (C10 cases from M4, D-293), export to C, linking and the `.pc` reader, the ledger, every example of 20-ffi-unsafe (A10) |
| `ffi/fixtures/{sqlite,zkcb,zkodbc}` | FFI | The R12-9 fixtures F1 (sqlite: borrowed text, parent and child handles), F2 (`zkcb`, callback-heavy, plus the Win32 thread-pool waits) and F3 (`zkodbc`, ODBC-shaped). Each runs natively, under ASan and with the ledger; the M4 gate DEL-FFI-M4-3 (D-98, D-242) |
| `unsafe/`, `oracle/seeded/ffi-*` | FFI, INT | The unsafe operations U1–U7 and their debug checks; seeded FFI bugs that the oracle must find |
| `meta/` | INT | `const`, budgets, reflection, derive, splices, `embed` |
| `comptime/unsafe/`, `comptime/budget/package/`, `meta/construct/`, `meta/collect/` (with `trace/`), `meta/quote/typed/`, `meta/derive/bounds/`, `meta/derive/skip/`, `incr/e5a/` | INT | Compile-time `unsafe` (D-174), the per-package budget, type construction, collectors, typed quote, derive bounds and skips, and the enum-shape matrix for every Std deriver (RQ-meta-9) |
| `codegen/` | CG | ABI, layout, `@repr(C)`, partitions, large literals |
| `diag/` | DIAG | Root cause first, cascades suppressed, JSON schema (AF-C2, AF-C8) |
| `std/<module>/` | STD | Behaviour beyond documentation examples |
| `perf/` | DRV, CG | Pathology fixtures: a 10,000-statement function, deep generic chains, large constant tables, a 4,096-element array literal (12 §12.6) |
| `lattice/` | BCK, ANL | Promoted shrunk lattice cells |
| `reference/` | all | Every code block of 03-language and every Std documentation example (11 §11.7) |
| `design/` | all | **Every Zaken block of the design set** (X-3): `tools/extract_corpus.py` extracts each block after its `// corpus: accept`, `// corpus: reject ZKnnnn` or `// corpus: parse` marker into one case, named by file and line. A block without a marker fails `zaken_check.py --strict`. On 2026-10-27 the extractor writes 186 cases, 3,298 lines (**D**) |

**Corpus-size budget (R14-5).** The corpus is bounded by suite time, not by a
line count: the full suite stays ≤ 10 min (REQ-TEST-1), and FAIL-TEST-4's
response deletes redundant cases. Counts are floors: ≥ 500 cases at M2,
≥ 1,000 at M3. The extracted design corpus (≈ 190 cases) is part of the M2
floor. Generated lattice cells are not counted and are not tracked; only
shrunk failures are promoted (§7.3.6). For scale, Buk's corpus is 5,944 cases,
75.6% of them for one subsystem.

### 7.3 The lattice generator

#### 7.3.1 Families and axes

The axes are those fixed by the owning documents (§3.3). TEST adds the axes
marked **(TEST)**, which come from the Buk audit's missing dimensions
(research/02 §8, cause 8). The owning documents have accepted them and named
their expectation tables (O-1, closed).

| Family | Axes (values) |
| --- | --- |
| **TEST-L1 views** | From 06-borrowck §10.2: **backing** (local, parameter, arena, static); **producer** (slice, method, lambda, split, generic instance, view-struct method over a `change` field, call through a function value); **holder** (local, view struct, view struct with owned fields, list, lambda, task, `change` parameter written by the callee, interior cell); **route** (direct, helper, `any I`, generic); **conflict-op** (none, read, write, move, drop, reset or clear); **timing** (before or after the view's last use); **exit** (return, failure, cancellation, scope end); **passing**; **scope**; **drop**; **interior**; **dynamic**; **static**. Added: **multiplicity (TEST)** (one definition, two-path definition through `if`, `match`, reassignment or a loop) and **declared contract (TEST)** (default rule, explicit `from`, a `from` narrower than the body needs, `like`) |
| **TEST-L2 errors** | From 07-analyses §10: **set** (one member, several, generic `E`, cancel-carrying); **handler** (`try`, full catch, partial catch, wildcard, member-type arm, `attempt`); **path** (success, failure, cancellation). Added: **route (TEST)** (direct, helper, lambda, generic instantiated with `Never`, `try for`, interface method) |
| **TEST-L3 moves, drops, must-finish** | From 07-analyses §10: moves (value kind × move site × control shape × later use); drops (exit × holder × nesting 0–3); must-finish (holder × discharge × exit). The expected value includes the **drop trace** |
| **TEST-L4 task crossing** | From 07-analyses §10: **crossing type** (owned, view, function value, `local`, generic with and without `Shareable`) × **capture mode** × **owner placement** (inside or outside the scope expression) × **exit** (normal, child failure consumed, child failure unconsumed, early exit by `return` or `break`, parent cancellation, explicit `Cancel`), accepted in 07-analyses §10 |
| **TEST-L5 cancellation** | From 10-runtime §7.7: **operation** (`Recv`, `Send`, `Select`, `Lock`, `Read`, `Sleep`, `Wait`, `WaitAll`, `Check`, `Blocking`); **catch shape** (propagate, explicit `.Cancelled`, wildcard, member-type arm, `attempt`); **mask context** (none, `Shield` guard, `Drop`, `defer`); **trigger** (cancelled before entry, during the park, scope failure exit, `Leave` by `return` or `break`, `Within` deadline including over a masked join, explicit `Cancel` of the waited task); **exit**. Under collect-all a sibling's failure is not a cancellation (D-130) |
| **TEST-LF FFI** | From [15-ffi-unsafe](15-ffi-unsafe.md) §10: the binding-fact axes, including `preserves`, `parent`, `threads` and the callback keys (reentrancy, retention, quiescence, foreign thread), each over the fixtures F1–F3 |

#### 7.3.2 Expected verdicts

1. The generator instantiates the family's per-axis templates at the cell's
   point, producing a program of 30–80 lines (06-borrowck §10.2).
2. The reference model reads the cell's axis values and the family's
   expectation table and decides `Accept` (with the expected exit value, drop
   trace and contract), `Reject` (with the codes and the rule IDs that
   reject), or `Unmodeled` when no row covers the cell.
3. The compiler checks the program; accepted programs run on the interpreter
   in oracle mode and on each native backend.
4. The judge compares (§7.3.3).

#### 7.3.3 The judge, including `wrong-contract`

| Outcome | Condition | Class |
| --- | --- | --- |
| Pass | Verdicts agree; for `Accept`, exit value, drop trace and contract agree | — |
| `WrongVerdict` (unsound) | Model rejects, compiler accepts | wrong code; the change is blocked |
| `WrongVerdict` (too strict) | Model accepts, compiler rejects | false rejection |
| `WrongValue` | Both accept, run value differs | wrong code |
| `OracleViolation` | The oracle flags an accepted program | wrong code |
| **`WrongContract`** | Both accept and the run is correct, but the facts the compiler *publishes* understate what the model derives: the result's actual origins are not a subset of the dependency set reported by `zaken query signature`/`loans-at`; or an error reachable in the model is missing from `can-fail`; or a must-finish obligation is reported discharged when the model says it is not | wrong code (latent): an understated contract is unsound for some caller, even when this program happens to run |
| `Unmodeled` | The rule table does not settle the cell | a rule-table gap, counted (INV-TEST-4) |

`WrongContract` is the class Buk could not see: its probe a01 exited 42 with
a contract naming only one source (audit RC3). In Zaken the published contract
is the declared or defaulted signature plus the checker's loan facts, so the
judge compares the model's origins with those.

#### 7.3.4 Value discrimination

Every `Accept` template stores a distinct sentinel in the backing, overwrites
the backing with a different sentinel at the point where a stale view would
read it, and computes the exit value from the read. A correct program exits 42;
a stale read exits with another value even when no memory-safety oracle
notices. This turns Buk's four oracle-blind frame-local stale reads into value
failures (research/02 §8; audit class "oracle-blind").

#### 7.3.5 Sampling

- **Change flow:** pairwise coverage (every pair of axis values at least once,
  generated by a greedy covering-array algorithm) plus a seeded random draw of
  500 cells per family touched by the change; ≤ 90 s per family on 8 cores.
- **Milestone exit:** the full product where it is under 10⁶ cells per family;
  otherwise 3-wise coverage plus 10⁵ seeded cells. The seed is printed.

#### 7.3.6 Shrinking and promotion

A failing cell is minimized axis by axis (each axis moved toward its simplest
value while the failure persists), then written to `tests/corpus/lattice/` as a
normal corpus case with a `lattice-origin` header and the model's expectations.
The fixing change keeps it.

**Rejected alternatives:** hand-written matrices only (Buk: 191,100 rows in
one frame found 0 of the 22 defects); verdicts recorded from the compiler's
current output (that is a golden of the checker, which confirms the checker
agrees with itself); random program generation without a model (no expected
verdict, so only crashes are found).

### 7.4 The oracle harness (TEST-O1)

- Every accepted `run` program of the corpus and of the lattice runs on the
  interpreter in checking mode ([08-interp-meta](08-interp-meta.md)): MIR before
  drop elaboration, dynamic drop flags, concrete provenance on every read and
  write (Tree Borrows style).
- The oracle also checks each operation's observed reads, writes and loans
  against the operation catalog's row (11 §11.7), so a wrong catalog row is
  found by running programs.
- A violation is reported with the operation, the place, the tag history and
  the catalog row, and fails the case.
- **Blind spot, stated:** a lowering bug that both the checker and the
  interpreter see identically. TEST-D1 covers it by comparing against native
  code.
- **Cost:** the interpreter is expected to be 30–100× slower than debug native
  code; in the change flow the oracle runs on affected families and the lattice
  sample; at milestone exits on everything.

### 7.5 Differential testing (TEST-D1)

- Every `run` case and accepted lattice cell runs on each available backend:
  from M2, the interpreter, LLVM `release` and both debug candidates for the
  M2 language subset; after the M2 shoot-out, the one debug backend it keeps
  (D-191); from M4, the whole language.
- Compared: exit code, stdout, stderr after path and address normalization,
  and the **drop trace and side-effect trace** (§7.5.1) of every case, not
  only its output (R10-6).
- Floating point: no fast-math in any backend; formatting is Std code, so it is
  identical by construction.
- A disagreement is wrong code in one backend. The interpreter is not presumed
  right: the case is triaged against the semantics tables.

#### 7.5.1 Traces and the shared-lowering classes (R10-6, D-279)

A shared lowering bug is one that every backend inherits from MIR, so outputs
agree and are all wrong. Traces catch the classes whose effect is not in the
output.

**Trace format** (`zaken.trace.v1`, one JSON line per event, written by the
interpreter and by native code built with `--trace`):

```json
{ "seq": 17, "ev": "drop", "ty": "File", "place": "main::f", "site": "a.zk:12:5" }
{ "seq": 18, "ev": "effect", "op": "io.Write", "arg_hash": "9f2c…", "site": "a.zk:13:9" }
{ "seq": 19, "ev": "finish", "ty": "BufWriter", "outcome": "ok", "site": "a.zk:14:1" }
```

- `ev` is `drop`, `finish`, `defer`, `effect` (every call of a Std function
  that the catalog marks as observable: I/O, time, the allocator's `Allocate`
  and `Release`), `spawn`, `join` or `cancel`.
- `seq` is per task; a run with `sched-seed` also orders tasks. Comparison is
  exact on (`ev`, `ty`, `op`, `arg_hash`) per task, and ignores `place` and
  `site` text.
- The M1 oracle is an **independent implementation** of the rule table, by a
  different writer than the borrow checker's (INV-TEST-3); its expected trace
  comes from the reference model's drop order (TEST-L3), not from any
  backend.

**Three seeded-bug classes** that TEST-S1 (§7.11) must catch through traces,
each with a seed from M2:

| Class | Seed | Caught by |
| --- | --- | --- |
| A drop elided or duplicated in drop elaboration (a partial-enum drop on one `Switch` arm) | `tests/seeds/elab-drop.patch` | The drop trace against the TEST-L3 model |
| A side effect reordered by lowering (argument evaluation order of D-290 reversed for one call form) | `tests/seeds/eval-order.patch` | The side-effect trace |
| A `defer` or `Finish` skipped on a failure edge (one `try` exit misses the cleanup block) | `tests/seeds/fail-edge-cleanup.patch` | The drop and finish trace on the failure path of TEST-L2 |

### 7.6 The fix-it harness (TEST-F1, AF-C3)

For every diagnostic with a machine-applicable `fix` in every `fail` and `fix`
case:
1. apply the fix with `zaken fix --only <code>@<position>`;
2. re-check: the diagnostic is gone, and no diagnostic is added (the remaining
   multiset is a subset of the original);
3. apply again: nothing changes (idempotence);
4. format: nothing changes.

`fix` mode cases also require the whole file to reach a clean check through
`zaken fix` alone; this is the AF-L7 foreign-idiom corpus and the AF-D2
old-form corpus.

### 7.7 Fuzzing

| Target | Input | Property |
| --- | --- | --- |
| `lex_parse` | arbitrary bytes | no panic or hang; lossless round trip of the syntax tree |
| `format` | programs that parse | idempotent; the formatted program parses to the same tree minus trivia |
| `zki_read` | mutated `.zki` bytes | rejected with a diagnostic, never a panic |
| `typeck` | grammar-generated well-scoped programs | no panic; diagnostics validate against the schema |
| `borrow_mutate` | corpus programs with mutations (swap statements, insert a use after `take`, duplicate a `change`, move a drop) | either a diagnostic, or accepted and oracle-clean |
| `interp` | accepted generated programs | no interpreter panic; budget exhaustion is a diagnostic |
| `incremental` | random edit sequences over a generated package | the incremental build's products equal a clean build's, byte for byte (INV-X-1, INV-X-2) |
| `diag_json` | all of the above | every emitted diagnostic validates against `zaken.diagnostic.v1` |

Every crash becomes a corpus regression in the fixing change. Fuzz corpora are
kept in the evidence store; only minimized seeds below 4 KiB each are tracked.
Runs are commands at defined points, not scheduled jobs: a 60 s smoke run of
the targets whose owner crate a change touches, and a one-CPU-hour campaign per
target at each milestone exit.

### 7.8 The benchmark harness and scenarios E0–E13

**Programs** (12 §12.6): a seeded generator producing five shapes (wide,
chain, diamond with generics, compile-time heavy, one huge module) at 10K,
100K and 1M lines; the flagship programs; Std; the pathology fixtures.

**Every run reports** wall time, CPU time, peak memory, bytes allocated and the
`Counters` of §4.3, and checks that debug and release outputs agree.

**Invariants per scenario.** "Bodies" counts S4 body checks; "objects" counts
S9 partitions emitted.

| ID | Edit | Invariant | Gated from |
| --- | --- | --- | --- |
| E0 | Nothing | 0 files parsed, 0 bodies, 0 evaluations, 0 instances, 0 objects, 0 links | M2 |
| E1 | Whitespace, a comment, or a line inserted above a function | As E0, except 1 file parsed. Per target (D-62): on ELF, ≤ 1 line-table product and 0 code objects; on PE/COFF and Mach-O, where line tables live in code objects, objects ≤ the partitions of the touched file | M2 |
| E2 | Private function body | 1 body, ≤ 1 object, 0 dependent bodies, 1 link | M2 |
| E3 | Exported non-generic body | As E2, plus exactly the compile-time evaluations that called it | M2 |
| E3b | Exported body that importers evaluate at compile time | Evaluations = callers of the item's `comptime` entry; if their results are unchanged, 0 further bodies (early cutoff) | M3 |
| E4 | Exported generic body | 1 body; instances re-made = instances of that generic; objects ≤ partitions holding them; 0 importer bodies | M3 |
| E4b | Private generic helper or type function reached from an exported generic | As E4, over the generics whose `inline` section includes the helper | M3 |
| E5a | Private field added, layout only | 0 importer bodies except readers of evaluations whose read-set contains the type's shape or layout hash; objects ≤ partitions that read the type's `layout` hash. Two required fixtures (design/08 §7.9): a stale `Eq` (a private field added to a `@derive(Eq)` type: evaluations 1, bodies 1, importer bodies 0) and a stale `meta.SizeOf` (importer bodies ≤ readers of the constant) | M3 |
| E5b | Private field that flips `local` or needs-drop | Importer bodies ≤ bodies that read the type's properties | M3 |
| E6 | Exported signature | Bodies ≤ bodies that read the item | M3 |
| E6b | Target of an exported alias | Bodies ≤ bodies that read the alias | M3 |
| E6c | Conformance `extend T: I` added or removed | Bodies ≤ bodies that looked up the pair (present or absent) | M3 |
| E7 | Option toggled | Bodies and evaluations ≤ declarations that read the option | M5 |
| E8 | Dependency bumped | Work ≤ items whose read-sets contain changed `api` hashes of the dependency; unchanged packages' objects reused | M5 |
| E9 | Branch switch, then switch back | Forward: as applying the diff; back: 0 bodies, 0 objects (cache hits) | M4 |
| E10 | File renamed within its module | 0 bodies; objects as E1 for the renamed file (D-62) | M3 |
| E11 | Generator or constructor body | The generator runs once per annotated or constructed declaration; identical outputs stop invalidation; otherwise only the emitted conformances and their readers | M5 |
| E12 | Embedded asset | The `const` that embedded it, then its readers | M5 |
| E13 | Declaration added to a module with a registry splice | The splice runs once (keyed by declaration names and attributes); bodies ≤ the new declaration plus readers of the splice output | M5 |
| E13b | Registration added for collector `R` in any package of the closure | Only collections of `R` whose scope contains it re-run; bodies ≤ the new declaration plus readers of the collector's output (design/08 §7.15: 1 evaluation, 2 bodies, ≤ 2 objects) | M5 |
| E14 | Private body behind a body-graded constant (the R8-1 chain, 01 §7.12, REQ-DRV-E14) | 1 body re-checked; the constant's evaluation re-runs; 0 `api` hashes change; importer bodies ≤ readers of the constant | M3 |
| all | — | **Locality:** for every local edit, each counter at 1M lines is ≤ 1.1 × its value at 100K lines + 10 | M3 |

**When each E-gate binds.** The "Gated from" column is the milestone from which
a scenario's invariant rejects a change (14 §7.7). Before that it is reported
only. At M0 the same harness runs over the synthetic workspace with stub
providers (01 §7.13, D-166, M0 gate G0-1). **Object and link counts** in every
scenario are gated from M4, when partitions and linking exist; before M4 they
are reported.

**Compile-time load of the R8-5 workspace** (per 100K source lines; RQ-meta-9):
1,000 types with `@derive(Eq, Hash, Debug)`, 10 schema-driven module splices,
20 constructed declarations and two body-demanded 64K-entry table builders
(design/08 §7.14). The per-package budget is measured on it at M5.

**Commands.** `zaken dev bench --gate` compares a run against the last
milestone record and fails on a regression beyond REQ-CG-14's threshold (from
M2). `zaken dev bench --checks off` builds with overflow and bounds checks off
for REQ-CG-8's ratio only; it is a measurement mode and never ships.

**Timed targets** T1–T15 (12 §12.5) are measured on the generated 100K-line
program (T10 at 1M) and gated at the milestones of
[14-process](14-process.md) §4.2. **Allocation budget:** a regression of more
than 10% in bytes allocated against the last milestone's recorded value fails
the gate (00 §7). Wall times outside their gating milestone are warnings.

### 7.9 ZAB runs

The agent benchmark ([../13-agent-tooling.md](../13-agent-tooling.md) §13.6)
is a benchmark kind of this harness: a smoke subset (about 20 tasks, one run
each, cached controls) at the exits of M4 and M5, and the full benchmark (120
tasks × 3 languages × 3 runs) at M6 and M7. Results go to the evidence store;
one summary line goes to the decision log.

### 7.10 Architecture tests (`zaken dev check`)

| ID | Check | Method |
| --- | --- | --- |
| TEST-A1 | **One producer per fact** (INV-X-3) | `design/facts.toml` lists each fact type and its producer module. Rust privacy makes the constructor visible only there; the check parses the workspace (`syn`) and fails if any other module constructs or names the private builder |
| TEST-A2 | **Catalog-only matching** (INV-X-4) and import rules | `clippy::wildcard_enum_match_arm` denied in all analysis modules; a `syn` visitor fails on any `match` over `MirOp` outside the catalog generator, `zaken_interp::execute` and `zaken_codegen`; import rules: the lattice model and `testkit` (INV-TEST-3, INV-TEST-7), and the compiler naming Std paths (INV-STD-3) |
| TEST-A3 | **Crate direction** (00 §2) | `cargo metadata` edges compared with the allowed order |
| TEST-A4 | **Size budgets** | Rust files ≤ 1,500 lines, functions ≤ 200 lines, no allowlist |
| TEST-A5 | **Count budgets** (INV-X-9) | Intrinsics ≤ 25 and lang items ≤ 20 ([12-std](12-std.md) §3); 36 keywords; reference ≤ 35K tokens; Std index ≤ 15K tokens; user-facing diagnostic codes ≤ 250; IR count = 2; harness ≤ 5,000 lines; test infrastructure ≤ 15,000 lines; verification code ≤ 10% of the compiler |
| TEST-A6 | **No global mutable state** (INV-X-8) | No `static mut`, `thread_local!`, or `static` of a type with interior mutability, except the one process-wide work-pool handle in `zaken_driver::main`, which is passed explicitly from there |
| TEST-A7 | **No body reads another body** (INV-X-5) | Query-dependency instrumentation over the benchmark programs: a body query whose recorded reads include another body's product (other than an evaluation keyed by MIR hash) fails |
| TEST-A8 | **Determinism** (INV-X-1) | Build twice, and once with a random thread count; diagnostics, `.zki` and objects byte-identical |
| TEST-A9 | **Key completeness** (INV-X-2) | For a sample of products, mutate each recorded input and check the product key changes |
| TEST-A10 | **Generated files are fresh** | Agent-context files and the catalog's generated Rust match their inputs' hashes ([14-process](14-process.md) §7.9) |

**What counts as harness and as test infrastructure** (resolving 11 §11.8):
- **Harness and gate code** (≤ 5,000 lines): `zaken dev check`, the bench
  gate comparison, the evidence writer, the context generator, and the
  change-ID checker.
- **Test infrastructure** (≤ 15,000 lines): the corpus runner and header
  parser, the lattice generator and reference model (≤ 6,000), the oracle,
  differential and fix-it drivers, the fuzz targets, and the benchmark program
  generator.

### 7.11 The seeded-defect suite (TEST-S1)

Each defect class fixed during development gets a seed: a small patch in
`tests/seeds/<class>.patch` that re-introduces the class behind a build flag.
`zaken dev seeds` applies each seed in a scratch worktree, builds, runs the
gate named in the seed's header, and fails if the gate stays green. This proves
that the gates still see the classes they claim to see (Buk audit, test
strategy §2). Two seed families are fixed in advance: the three
shared-lowering classes of §7.5.1 (from M2), and one seeded misattribution per
row of the attribute table of [09-codegen](09-codegen.md) §7.8, each caught by
that row's differential test (REQ-CG-18, from M2).

### 7.12 What catches each Buk defect class

| Buk class (audit taxonomy) | Count in Buk | Zaken layer that catches it first |
| --- | ---: | --- |
| Two producers disagree | 13 | Impossible by construction (INV-X-3); TEST-A1 |
| Single producer, missing arm | 8 | Impossible by construction (INV-X-4); TEST-A2 |
| Missing fact | 7 | The rule table must decide every lattice cell: `Unmodeled` cells (INV-TEST-4) |
| Not enumerated by any test layer | 22 | TEST-L1–L5 with model-derived verdicts |
| Oracle-blind frame-local stale read | 4 | Value-discriminating cells (INV-TEST-5) |
| Internal error masking wrong code | 2 | Nearest valid run twin (INV-TEST-2) |
| Phase-order approximation | 1 | No inferred boundary facts (P3); TEST-A7 |
| Merge interaction | 2+ | One writer per owner module ([14-process](14-process.md) §7.3); TEST-A4 keeps owner files small |

### 7.13 Test-time budgets and what runs when

| Stage | Contents | Budget |
| --- | --- | --- |
| Inner loop | `cargo check`; one crate's tests; `zaken dev test --filter` | 3 s; 15 s; 10 s |
| Change flow (`zaken dev test --affected`, then the full suite before review) | Unit tests; full corpus on the milestone's backends; lattice pairwise plus sample for touched families; oracle on affected families; fix-it harness; architecture tests; bench invariants on 10K and 100K shapes when the compiler changed; fuzz smoke for touched crates | Full suite ≤ 10 min |
| Milestone exit (`zaken dev exit-run`) | Everything at full size: lattice, oracle, differential, fuzz campaign, timed targets, seeds, ZAB | ≤ 3 h |

**No carried red** (INV-TEST-1): a failing test is fixed or deleted in the change
that made it fail. Deleting a test needs a defect-ledger line saying why. A
flaky test is a defect of the test or the code, never a known failure.

**Retiring a layer** needs three milestones with zero findings in the defect
ledger, then a design amendment (11 §11.10 rule 4).

### 7.14 The R10-1 fresh-agent test (record)

The test (05 REQ-MIR-12, DEL-MIR-M1-3): a writer agent given only design/00
and design/05 declares the MIR types and passes TEST-A2 without inventing a
name. It is X-6 entry item 5 for M0.

| Date | Agent and effort | Inputs | Result | Names invented | Evidence |
| --- | --- | --- | --- | --- | --- |
| 2026-10-27 | Opus 5.5, medium effort, fresh context, restricted to the three inputs | design/00, design/05, design/05a (the catalog moved to 05a) | **PASS**: the full MIR type set and reader traits declared in 872 lines of Rust; `cargo check` passed on the first run | **0** (25 opaque placeholders for types the documents define elsewhere, all cited from 05 §4.0) | [reviews/fix-cycle/r10-1/](../reviews/fix-cycle/r10-1/fresh_mir_lib.rs); nine spec gaps it reported are tracked in [reviews/fix-cycle/r10-1-findings.md](../reviews/fix-cycle/r10-1-findings.md) |

## 8. Failure modes

| ID | Class | What goes wrong | Detection | Response |
| --- | --- | --- | --- | --- |
| FAIL-TEST-1 | wrong code (hidden) | The reference model encodes the same mistake as the checker | Independence (INV-TEST-3) makes it a coincidence rather than a dependency; the oracle and value discrimination still see the run | A second instance of a shared mistake triggers a rule-table review with BCK |
| FAIL-TEST-2 | wrong code (hidden) | A lowering bug that both the checker and the interpreter share | TEST-D1 against native code | Fix in MIR lowering; add a differential case |
| FAIL-TEST-3 | false confidence | A lattice axis value is missing, so a route is never generated | Rule IDs uncovered by any cell are reported; reviewers check new constructs for axis entries | Add the axis value in the change that adds the construct |
| FAIL-TEST-4 | performance cliff | The suite exceeds 10 min | Runner wall time | Feature work stops until fixed: shard better, move work to the exit run, or delete redundant cases |
| FAIL-TEST-5 | flakiness | A test passes and fails on the same input | Double runs; seeded scheduling | Treated as a defect; never quarantined |
| FAIL-TEST-6 | ceremony | Benchmarks drift into exact goldens | INV-TEST-6 review | Rewrite the gate as an invariant |
| FAIL-TEST-7 | internal error | The harness itself crashes | Its own unit tests; the harness reports infrastructure exit codes (AF-C9) | Fix; never counted as a test pass |

## 9. Deliverables

| ID | Milestone | Deliverable | Acceptance |
| --- | --- | --- | --- |
| DEL-TEST-M0-1 | M0 | Header parser and corpus runner with Buk's strictness rules and JSON-lines events | Header unit tests for every directive rule of §4.1; 20 seed cases run |
| DEL-TEST-M0-2 | M0 | `zaken dev check` with TEST-A3, A4, A5 (counts available at M0), A6, A10 | A fixture violating each budget fails |
| DEL-TEST-M0-3 | M0 | Benchmark harness skeleton: program generator for the five shapes, `Counters` schema, record format | Generates 10K/100K/1M programs deterministically from a seed |
| DEL-TEST-M1-1 | M1 | Lattice generator and reference model for TEST-L1 on the Phase 1 toy IR; the expectation-table format (`lattice/expect.toml`) agreed with BCK | Zero unsound acceptances across the full L1 lattice under the toy oracle (16 Phase 1 gate) |
| DEL-TEST-M1-2 | M1 | Toy-IR oracle driver; the `wrong-contract` judge | H1–H23 judged; seeded understated contracts are caught |
| DEL-TEST-M2-1 | M2 | Corpus ≥ 500 cases across the M2 families | REQ-TEST-5 |
| DEL-TEST-M2-2 | M2 | Fix-it harness (AF-C1–AF-C3 green) | REQ-TEST-6 |
| DEL-TEST-M2-3 | M2 | Fuzz targets `lex_parse`, `format`, `zki_read`, `diag_json` | One-hour campaign clean |
| DEL-TEST-M2-4 | M2 | Benchmark invariants E0–E3 gated; TEST-A1, A2, A7, A8, A9 live | The scenarios pass on 10K and 100K shapes |
| DEL-TEST-M2-5 | M2 | Interpreter differential baseline (`backends: interp`) and the TEST-L3 family on moves and drops | L3 lattice green under the interpreter |
| DEL-TEST-M3-1 | M3 | TEST-L1, L2, L4 and L5 on real MIR, with the oracle and the judge | Zero unsound acceptances; INV-TEST-4 met |
| DEL-TEST-M3-2 | M3 | Corpus ≥ 1,000 cases | REQ-TEST-5 |
| DEL-TEST-M3-3 | M3 | Invariants E0–E6, E3b, E4b, E5a, E5b, E6b, E6c, E10 and locality gated; T1–T3 measured and gated | 16 Phase 2b exit |
| DEL-TEST-M3-4 | M3 | Fuzz targets `typeck`, `borrow_mutate`, `interp`, `incremental` | Campaigns clean |
| DEL-TEST-M3-5 | M3 | Seeded-defect suite with seeds for the classes found so far | `zaken dev seeds` green |
| DEL-TEST-M4-1 | M4 | TEST-D1 across the interpreter, LLVM `release` and the kept debug backend on the whole language, the corpus and the lattice, with traces (§7.5.1); the FFI families and TEST-LF | No disagreements |
| DEL-TEST-M4-2 | M4 | Timed targets T4, T7 (relink), T8, T14; E9; runtime microbenchmarks R1–R6; Std baseline harness for [12-std](12-std.md) §6.2 | Targets met or written redesign |
| DEL-TEST-M4-3 | M4 | ZAB smoke runner | One smoke run recorded |
| DEL-TEST-M5-1 | M5 | Invariants E7, E8, E11, E12, E13; T6, T9 | 16 Phase 4 exit |
| DEL-TEST-M5-2 | M5 | Meta fuzzing: generators and evaluator budgets; `meta/` lattice cells for reflection read-sets | Campaign clean |
| DEL-TEST-M6-1 | M6 | TEST-D1 with LLVM PGO builds and full debug information | No disagreements |
| DEL-TEST-M6-2 | M6 | T5, T10–T15; full ZAB with controls | 16 Phase 5 exit |
| DEL-TEST-M6-3 | M6 | Layer review: the defect ledger's finder counts per layer reported; retirement candidates named (none retired before three milestones) | Report in the evidence store, one line in the decision log |
| DEL-TEST-M7-1 | M7 | The 1.0 suite: every budget of §7.13 met; the exit run on the release candidate | REQ-TEST-1, REQ-TEST-4 |

## 10. Tests

The test system tests itself:
- the header parser has unit tests for every rule in §4.1;
- each lattice template has a stale-read injection test (INV-TEST-5);
- the reference model has golden verdicts for H1–H23, written by hand from the
  rule tables and reviewed by BCK;
- the seeded-defect suite (§7.11) checks that each gate detects its class;
- the benchmark generator is deterministic for a seed (double generation
  compared byte for byte).

## 11. Review checklist

1. Does a new language construct come with lattice axis values and rule-table
   rows **before** the checker code (11 §11.10 rule 2)?
2. Does every new internal-error regression have its nearest valid run twin
   (INV-TEST-2)?
3. Are expected values in new cases derived from the semantics, not copied from
   current output?
4. Does any change add a skip, an ignore or a golden count (INV-TEST-1,
   INV-TEST-6)?
5. Does the reference model still import nothing from the compiler (INV-TEST-3)?
6. Does the change keep the suite within 10 min (REQ-TEST-1)? If it adds cost,
   where does it come from?
7. Are new tests reading compiler facts only through public surfaces
   (INV-TEST-7)?
8. Does the defect ledger record the finding layer for every defect the change
   fixes?

## 12. Open items

| ID | Item | Decision needed |
| --- | --- | --- |
| O-1 | **Closed.** 07-analyses §10 names `lattice/expect-errors.toml`, `expect-moves.toml` and `expect-tasks.toml` and accepts the route (L2) and exit (L4) axes; 10-runtime §10 names `lattice/expect-cancel.toml` and accepts the L5 axes except the sibling-failure trigger, which collect-all replaces | — |
| O-2 | **Milestone-exit run budget.** REQ-TEST-4 sets 3 h, which no proposal chapter fixes | Owner accepts or sets another bound |
