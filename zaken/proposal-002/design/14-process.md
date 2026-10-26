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

```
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

| Milestone | Roadmap phase ([16](../16-roadmap.md) §16.2) | Estimate |
| --- | --- | --- |
| M0 Foundations | 0, Decide and measure | 2–3 weeks |
| M1 Core validation | 1, Validate the core | 4–6 weeks |
| M2 Front end | 2a, Front end to interpreter | 6–8 weeks |
| M3 Analyses | 2b, Analyses on real MIR | 4–6 weeks |
| M4 Native and Std core | 3, Native code and Std core | 6–8 weeks |
| M5 Metaprogramming and services | 4, Metaprogramming, build, services | 4–6 weeks |
| M6 Release and tools | 5, Release backend, tools, Std breadth | 6–8 weeks |
| M7 1.0 | 6, Toward 1.0 | open |

Durations are the roadmap's estimates, not commitments. Nothing of M2–M7
starts before M1's exit, except the parser and formatter.

### 4.2 Entry and exit criteria

Every exit also requires the **standing exit checks**:
- the flagship (or, before M4, the interpreter program track) does something
  new;
- no red test, and the full suite within 10 minutes;
- every structural budget met (keywords, reference tokens, diagnostic codes,
  intrinsics, lang items, IR count, file and function sizes, harness lines);
- every work-count invariant gated so far holds;
- every timed target gated at this milestone met, or answered by a written
  redesign that the owner accepts (never carried);
- every `DEL-*-M<k>-*` of the milestone merged, or moved by an amendment with
  a reason;
- no friction-log entry older than two milestones;
- docs-only commits under 30% of the milestone's commits, and no tracked
  evidence;
- the agent context regenerated from measured numbers;
- the milestone record written (`process/milestones.md`) and the exit run's
  evidence stored.

| Milestone | Entry | Exit (beyond the standing checks) |
| --- | --- | --- |
| **M0** | The owner has approved the proposal, which ratifies the decision record ([../17-open-questions.md](../17-open-questions.md)) | Decisions D1–D12 (16 §16.1) and D-Q1–D-64 entered in the decision log; implementation language Rust (D-Q5), with its loop budgets measured on a 50K-line synthetic crate (`cargo check` ≤ 3 s after a one-file edit; one crate's tests ≤ 15 s), or a written response; the workspace of 00 §2 builds; `zaken dev check` enforces the budgets; the corpus runner and benchmark skeleton run |
| **M1** | M0 exit | The Zaken-0 rule table frozen at ≤ 30 rules (review-notes, "Rule budget"); zero unsound acceptances across the generated lattice under the toy oracle; H1–H23 meet their designed verdicts or the design is amended in writing; the runtime prototype meets the criteria of [10-runtime](10-runtime.md) §7.14, or fallback F1 is chosen and recorded |
| **M2** | M1 exit (parser and formatter may already be in progress) | Corpus ≥ 500; E0–E3 gated; AF-C1–AF-C3 harness green; the reference ≤ 35K tokens; `zaken run --interp` runs the corpus |
| **M3** | M2 exit | Zero unsound acceptances under the oracle on real MIR; corpus ≥ 1,000; **T1, T2, T3 met** on generated 100K-line programs; E0–E6 (and their b/c variants, E10, locality) gated; zero unmodeled cells in lattices L1–L3 |
| **M4** | M3 exit | Flagship 1 (bsum and wordfreq) output identical to Buk's bsum goldens; **T4, T7 (relink), T8, T14 met**; interpreter and native outputs agree; runtime budgets met natively ([10-runtime](10-runtime.md) DEL-RT-M4-4); ZAB smoke run |
| **M5** | M4 exit | Flagship 2 serves 10K concurrent connections; a JSON round trip through derive; **T6, T9 met**; E7, E8, E11–E13 gated; ZAB smoke run |
| **M6** | M5 exit | Std hot paths within 10% of their baselines or written exceptions; **T5, T10–T15 met**; the full ZAB run with controls meets its gates; flagship 3 runs |
| **M7** | M6 exit | The mechanized Zaken-0 proof done; the edition policy published; the registry with a checksum log; generated documentation; ZAB parity gates; every budget met; three flagship programs in production use |

### 4.3 The per-milestone deliverables matrix

Each cell names the deliverable family `DEL-<SUB>-M<k>-*` and its content. The
exact IDs and acceptance criteria are in each subsystem document; this matrix
is the cross-subsystem view the coordinator plans waves from. "—" means the
subsystem delivers nothing at that milestone beyond maintenance.

| Sub | M0 | M1 | M2 | M3 | M4 | M5 | M6 | M7 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **DRV** | Workspace, `zaken_base` (IDs, arenas, interner, BLAKE3, pool, counters), CLI skeleton; loop budgets measured | — | Query engine with per-item read-set keys, persisted cache, `zaken check`, `run --interp`, `--timings` | Per-function parallelism tuned to T1–T3; early cutoff at every level | `zaken build`, object cache, relink path, path dependencies, lock file | Build program runner, `CImport`, `expand`, options and lazy dependencies; T6, T9 | Daemon with one shared graph; LSP and MCP hosting; T10–T13, T15 | Registry client, checksum log, reproducible builds audited |
| **SYN** | Keyword and token tables under budget | Lexer, parser, lossless tree, formatter (may start here) | Full grammar, error recovery, foreign-idiom diagnostics and fixes | Parser throughput budget | — | — | Formatter in LSP; `zaken fix` integration | Edition-aware parsing and migrations (AF-D2) |
| **RES** | `.zki` section format draft | — | Module index, resolution, signatures, type properties, coherence, the pure layout function `zaken_sema::layout` (D-56; rules in 09 §7.3), `.zki` writer and reader | Read-set recording for conformances and aliases (E5–E6c) | Package graph; MVS on path dependencies | Splice registry keys (E13); signature fan-out (T9) | `zaken api diff` with witness programs | Edition policy in `.zki`; registry publication |
| **TYP** | — | — | Body checker, local inference, generics checked once, the HIR specification, desugaring | Lambda capture and error-set inference inside bodies | — | Checking of generated code; `const if` per target (D-Q11) | Type and hover queries for tools | — |
| **MIR** | — | `catalog.toml` format and the toy-IR rows | MIR structures, lowering, the generated catalog | Catalog complete for every language operation and the 25 intrinsics | Instances placed by hash for partitions | — | Release MIR passes (tiny inlining, dead drops, copy simplification) | — |
| **BCK** | First draft of the semantics table | Zaken-0 rule table frozen (≤ 30 rules); prototype checker on the toy IR; H1–H23 | Rule table as data (`rules.toml`) and the lattice expectations (`lattice/expect.toml`) | Loan analysis on real MIR; ownership diagnostics naming both operations | — | — | `loans-at` query | Mechanized Zaken-0 proof |
| **ANL** | — | Error model, drops on every exit and `@must_finish` in the toy IR | Moves, initialization and drop elaboration on real MIR | Must-finish, `try` and error sets, cancellation (ZK0419), task crossing | Drop masking contract C7 live natively | — | `can-fail` query | — |
| **INT** | — | Toy-IR reference interpreter as oracle | MIR interpreter, emulated heap, `run --interp`, minimal `const` | Checking (oracle) mode on real MIR; catalog conformance; seeded task model | Reflection and `quote` subset for the four basic derivers | Full reflection, `quote`, splices, derive drivers, build program, `embed` | — | — |
| **CG** | — | — | `mono`: instance keys, the collector, `InstanceMir` (DEL-CG-M2-1) | ABI and the four C classifiers | Cranelift, partitions, objects, linking, line tables, FFI, stack probes, intrinsic lowering; T4, T7, T8 | aarch64 Linux and macOS | LLVM release per partition; full DWARF/PDB; T5 | — |
| **RT** | Runtime microbenchmark definitions | Prototype, measurements, Windows guard verification, decision, contracts C1–C9 | Reference semantics for the interpreter | Cancellation and first-failure semantics verified | Runtime in Zaken on Windows and Linux x86-64; modes; budgets | Network I/O, timers, pinning, task-local storage, aarch64; 100K tasks | io_uring decision; latency and scaling gates; stress suite | API freeze |
| **DIAG** | Diagnostic model, code registry, JSON schema v1, renderer | — | JSON contract, `explain` for every code, AF-C1–AF-C3 | Structured `facts` (AF-C4), cascade suppression (AF-C8) | — | Origin traces in generated code (AF-L5) | LSP code actions, MCP tools, SARIF mapping | Generated documentation and agent guide (AF-D1, AF-D3) |
| **STD** | `std/BUDGET.toml`, naming lint data | Lang items in the toy IR | Std seed `core` on the interpreter | `mem`, `List`, `Map` on the provenance heap | Layer 1; precompiled Std (T14); flagship 1 | Layer 2; derive migration; flagship 2 | Layer 3; baseline gate; API review; flagship 3 | 1.0 freeze; extended packages out of tree |
| **TEST** | Corpus runner, `zaken dev check`, benchmark skeleton | Lattice, reference model and judge on the toy IR | Corpus ≥ 500; fix-it harness; first fuzz targets; E0–E3 | Lattices L1–L5 on real MIR; corpus ≥ 1,000; E0–E6; T1–T3; seeds | Differential (interpreter and Cranelift); T4, T7, T8, T14; ZAB smoke | E7, E8, E11–E13; T6, T9; meta fuzzing | LLVM differential; T5, T10–T15; full ZAB; layer review | 1.0 suite budgets |
| **PROC** | Decision log, defect ledger, evidence store, change-ID checker, review template, context generator | First milestone exit record | Review-floor computation from paths | — | Friction logs; first milestone receipt | — | — | Release receipt; edition process |

### 4.4 Owner modules

| Owner module (crate path or Std path) | Subsystem document | Review tier |
| --- | --- | --- |
| `zaken_base`, `zaken_driver` (query engine, cache, CLI, daemon) | [01-driver-query-cache](01-driver-query-cache.md) | 1 |
| `zaken_syntax` | [02-syntax](02-syntax.md) | 1 |
| `zaken_sema::{index, resolve, sig, props, coherence, layout, lang, zki}` | [03-resolve-interfaces](03-resolve-interfaces.md) (layout rules: [09-codegen](09-codegen.md) §7.3; lang-item table contents: [12-std](12-std.md)) | 1 |
| `zaken_sema::{check, hir, generics}` | [04-types-hir](04-types-hir.md) | 1 |
| `zaken_mir::{mir, lower, zki_body}` | [05-mir](05-mir.md) | 1 |
| `zaken_mir::mono` | [09-codegen](09-codegen.md) | 1 |
| `zaken_mir::catalog` (and `catalog.toml`) | [05-mir](05-mir.md) | **3** |
| `zaken_mir::analysis::borrow`, `rules.toml`, `lattice/expect.toml` | [06-borrowck](06-borrowck.md) | **3** |
| `zaken_mir::analysis::moves` (drops and drop elaboration) | [07-analyses](07-analyses.md) | **3** |
| `zaken_mir::analysis::{musfinish, errors, tasks}` | [07-analyses](07-analyses.md) | 1 |
| `zaken_interp::heap` (the provenance model) | [08-interp-meta](08-interp-meta.md) | **3** |
| `zaken_interp` (rest) | [08-interp-meta](08-interp-meta.md) | 1 |
| `zaken_codegen` (`abi`, `llvm::sys`, `rt/<target>.s`, lowering of I19–I21 and contracts C1–C5, C9: **3**; rest: 1) | [09-codegen](09-codegen.md) | 1 / **3** |
| `std/task` | [10-runtime](10-runtime.md) | **3** |
| `zaken_diag`, `zaken_driver::{lsp, mcp, query}` | [11-diagnostics-tooling](11-diagnostics-tooling.md) | 1 |
| `std/*` modules with `unsafe` blocks; `std/BUDGET.toml` | [12-std](12-std.md) | **3** |
| `std/*` (rest) | [12-std](12-std.md) | 1 |
| `zaken_driver::testkit::{lattice::model, oracle}` | [13-testing](13-testing.md) | **3** |
| `zaken_driver::testkit` (rest), `zaken_driver::dev`, `fuzz/`, `tests/` | [13-testing](13-testing.md), this document | 1 |
| `design/*.md` | the document's own subsystem | the tier of the code it governs |

The review floor of a change is the highest tier of any owner module it
touches (`review_floor`, §3.2). A coordinator may raise it, never lower it.

### 4.5 Record formats

**Decision log** (`process/decisions.md`): one table row per ruling, at most
240 characters, rationale linked, never inlined.

```
| R-0042 | 2027-02-11 | Map iterates in insertion order with a per-process random seed | STD §7.2, D-Q16 | amendment !312 |
```

**Defect ledger** (`process/defects.tsv`): one line per defect found after a
change was proposed for review.

```
id  date  subsystem  class  mechanism  found_by  change  regression  seed
D-17  2027-03-02  BCK  wrong-code  missing-rule-row  lattice-L1  !355  tests/corpus/lattice/l1-0193.zk  tests/seeds/views-v12.patch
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
- **Tier 1:** one reviewer. The default.
- **Tier 3:** three independent reviewers on three distinct surfaces, for the
  soundness core only: the catalog, the borrow checker, drops and drop
  elaboration, the interpreter's provenance model, `unsafe` Std, the runtime
  and its codegen contracts, and the lattice reference model and oracle driver.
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
- **A missed gate** at a milestone exit is fixed, or answered by a written
  redesign accepted by the owner. It is never carried forward (Buk carried its
  performance gates through GT1–GT5).
- **A missed budget during development** (file size, suite time) stops feature
  work in the affected owner until it is met.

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

### 7.7 Budgets as gates

| Budget | Limit | Checked | When it fails |
| --- | --- | --- | --- |
| File / function size | 1,500 / 200 lines, no allowlist | every change | the change is rejected |
| Crates and direction | 8 crates; 00 §2 order | every change | rejected |
| IRs | 2 | every change | rejected without an amendment |
| Intrinsics / lang items | ≤ 25 / ≤ 20 | every change | rejected without an amendment |
| Keywords / reference tokens / diagnostic codes | ≤ 40 / ≤ 35K / ≤ 250 at 1.0 | every change | rejected |
| Verification code | ≤ 10% of the compiler | every change | rejected |
| Harness / test infrastructure | ≤ 5,000 / ≤ 15,000 lines | every change | rejected |
| `cargo check` / one crate's tests / edit to focused test / full suite | 3 s / 15 s / 10 s / 10 min | measured each milestone; suite every run | feature work stops until met |
| Work-count invariants E0–E13 | [13-testing](13-testing.md) §7.8 | every compiler change, from their gating milestone | rejected |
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

```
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
| **Evidence bloat**: 9.44M tracked assessment lines, 36× the compiler; a 270K-line diff log in one week | Evidence store outside git; one-line summaries only (§7.6) | INV-PROC-6; REQ-PROC-1 |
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
