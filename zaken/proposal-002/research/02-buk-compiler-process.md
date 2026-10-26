# 02. Buk compiler architecture, performance and process audit

> **Errata (2026-10-27).** This report is not rewritten; these corrections take precedence (D-101).
> - §0: "≈36× the compiler" is literal but misleading. About 41% of the 9,439,276 "lines" are binaries (`.dll`,
>   `.exe`, `.obj`); text alone is ≈ 5.57M lines, ≈ 21× the compiler (reader-b fact check 3).
> - The host no-op anchor (177.7 ms) is `gate.md` lines 124, 189 and 313; the 22.5 GB figure is the CLI row (135);
>   the host row is 25.488 GB (136) and unattributed (228); the +27% heap growth is attributed to Buk's
>   LibraryCompilationMemo retention (217–218), not to the GC.

Research input for the Zaken proposal. The repository is `F:\Buk` on `main` at `3cf422e1c`, read-only. The audit was written 2026-10-26.

The question is why compiler development became tedious, and what Zaken's architecture and process must do differently.

**Conventions.** Every fact cites `path:line` or a command that was run. **[Interp]** marks interpretation. "Sept" means `roadmap/assessments/buk-critical-analysis-2026-09-24.md`. "Audit" means `.buk/orchestration/borrow-audit-2026-10/`. "GT5" means `roadmap/assessments/perf-parallel-001/gate.md`. Line counts are raw `wc -l` (comments and blank lines included). "Tracked" means `git ls-files`.

---

## 0. Headline numbers

| Quantity | Value | Source |
|---|---:|---|
| F# compiler (tracked `src/**/*.fs[i]`) | **259,305 lines** (≈260K with untracked) | `git ls-files src \| grep -E '\.fsi?$' \| xargs cat \| wc -l` |
| Compiler F# lines over time | 97.7K (Sep 1) → 172.5K (Sep 24) → 222.4K (Oct 9) → 246.9K (Oct 14) → 259.3K (Oct 26) | `git show <rev-list -1 --before=date>:file \| wc -l`, summed |
| Buk.Mir over time | 24.5K → 40.6K → 62.5K → 68.9K → 76.1K (3.1× since Sep 1) | same |
| Std (`lib/**/*.buk`, tracked) | 7,229 (Sep 24) → 9,167 (Oct 9) → **9,167 (today, flat)**. Tracked files: 39 `.buk` (the brief's 56 files presumably counts other file types; the line count matches). | same |
| Dogfood Buk (`dogfood/**/*.buk`) | **1,246 lines** | `git ls-files dogfood \| grep .buk$ \| xargs cat \| wc -l` |
| F# tests | 73.6K (Sep 24) → 118.5K (Oct 9) → **175.8K** (182 files) | same |
| Corpus cases | 5,944 (run 2,756 / fail 3,170 / check 18); **1,775 (30%) under `*borrow*` paths** | `find tests/corpus -name '*.buk'` |
| Tracked `roadmap/assessments` | **6,029 files, 9,439,276 lines** (≈36× the compiler) | `git ls-files roadmap/assessments \| xargs cat \| wc -l` |
| Tracked Markdown | 169,723 lines. The brief's ≈230K presumably includes untracked files; this audit uses the tracked figure. | `git ls-files '*.md' \| xargs cat \| wc -l` |
| Decision log | 636 table rows, **562 KB in one file**, 331 commits since Sep 24 | `grep -c '^\| '`, `wc -c`, `git log -- development/decision-log.md` |
| Commits | 2,770 total; per ISO week: 121, 56, 82, 15, 319, 84, **724, 1,135**, 234 (W35–W43) | `git log --date=format:%G-W%V` |
| Commit subjects since Sep 25 (2,074 non-merge commits on main) | **BORROW 602, PERF 515**, WIP 103, SCRATCH 30, STD 14, MODULES 6 | `git log --since=2026-09-25 --format=%s`, prefix count |
| Harness | 15,684 lines of PowerShell (buk.ps1 4,503; harness-state.ps1 3,423; compile-scale 2,434; borrow-matrix 2,415; train 843 …); **32 commands** | `wc -l tools/*.ps1`; `tools/buk.ps1:10-12` |

**[Interp]** The compiler grew by 87K lines (+50%) in the month after the Sept analysis, and MIR nearly doubled. Std grew 1.9K lines and then stopped. The tracked "evidence" corpus is 36× the size of the compiler.

---

## 1. Pipeline and IRs

### 1.1 Phases in order (diagram-ready)

| # | Phase | Owner (file, fsproj order) | IR produced | LOC (dir/file) |
|---|---|---|---|---:|
| 1 | Lex/parse (hand-written recursive descent, lossless claim) | `Buk.SourceSyntax` (Text, PackageSource, Syntax) | SyntaxTree + lexemes | 5,424 (Syntax.fs 5,178) |
| 2 | Package/module loading, authority scope | `Buk.Project/Project.fs` (single file) | package graph | 2,344 |
| 3 | Declarations, signatures, type catalog | `Buk.Semantics`: SignatureBinding, Types/*, Binding/Declaration* | declaration layer | Types 4,521; DeclarationCompletion 8,529 |
| 4 | Body binding/type check, moves, const eval, function summaries | `Binding/BodyBinding.fs` (13,340), FunctionSummaries (2,089), … | **Bound tree** (`BoundExpressionKind`, 47 cases) | Binding/ 52,450 |
| 5 | HIR lower + HIR verify | `Hir/HirLowering.fs` (1,003); verification files (below) | **HIR** (`HirExpressionKind`, **47 cases**) | Hir/ 23,030 |
| 6 | Projection (.bki encode/decode/verify), imports | `Projection/*`, `Imports/*` | `.bki` bundle | 21,991 + 4,630 |
| 7 | MIR lowering | `Buk.Mir/MirLowering.fs` (7,003) | **MIR<SemanticGeneric>** | — |
| 8 | Borrow/contract inference P2–P6 (see §3) | MirSummaryScheduler, MirRelationInference, Borrow* | contracts on MIR | ≈33K |
| 9 | MIR phases SemanticGeneric → Instantiated → Specialized → Primitive → CodegenReady | `MirModel.fs:13-24`, MirTransforms (3,337), MirMaterialization (4,120), MirAdmission (961+138 fsi) | **MIR<'phase>** (phantom typed, sealed) | Buk.Mir 76,087 |
| 10 | Codegen plans (layout, ABI, runtime, link, emission partitions) | `Buk.Codegen` | plans | 7,079 |
| 11 | LLVM emission (LLVMSharp in-process) | `Buk.Backend.Llvm` (20 files) | LLVM IR → objects | 18,099 |
| 12 | Link (lld-link), caches, host | `Buk.Compiler` (NativeBuild 1,802; LibraryArtifactStore 1,678; CompileHost) | exe | 23,051 |
| — | Client (NativeAOT `bukc` → `bukc-host`) | `Buk.Client` | — | 995 |

The compiler has **4 IRs**: syntax tree, bound tree, HIR and MIR (5 sub-phases). Codegen plans and LLVM IR come after those. The bound tree and HIR still have identical case counts: 47/47, measured with an awk count over `SemanticModel.fs` and `Hir/HirModel.fs`. Sept counted 44/44 (Sept:1009). The clone persisted and grew in lockstep.

**Drivers.** Sept named three hand-sequenced drivers (Sept:1022-1027). Today `CompilationDriver.fs:1-14` declares itself "the compiler's one package driver": root, library, source-free and session compiles are demands on it. `SourceFreeCompilation` calls `CompilationDriver`. `PackageCompilation` is called from `CompilerSession` and `Service` (grep of `<Module>.` callers). **[Interp]** R6 ("one driver") is largely delivered. Four driver-shaped files (≈3.9K lines) still remain.

### 1.2 Who owns which facts (selected)

| Fact | Producer(s) | Evidence |
|---|---|---|
| Types, moves, failure members | binder | `BodyBinding.fs`, `FunctionSummaries.fs` |
| Fallible-Take disposition | binder **and** a "hand-maintained mirror" in HIR **and** MIR re-derivation | `Hir/HirCallContracts.fs` header lines 5-8; audit RC1 Q4 (three copies + MIR) |
| Cleanup/exit/effect summaries | HirCallContracts/HirCallSummaries (HIR), **independently re-solved** in MirCallContracts | `MirCallContracts.fs` header ("independently reconstructed") |
| Relation (borrow boundary) contracts | MIR P3 (`MirRelationInference`) | `compiler/borrow-solver.md:918` |
| Access summaries | MIR P5 (`BorrowAccesses` generation) | `borrow-solver.md:920` |
| "Which storage a value views" | `MirRelationInference.elementRootOf` **and** `BorrowIssue.valueViews` (two models, fsproj slots 27/28) | audit 10-diagnosis.md:41-44 |
| Per-operation borrow behavior | 1 classifier (`MirModel.valueClassification`) plus **88 functions enumerating operator names, 6 of which consult it** | audit 10-diagnosis.md:74-80 |

### 1.3 Verifiers and admission checks

- **Verification modes.** `Buk.Base/VerificationPolicy.fs` defines Production, Paranoid and Shadow (record/assert). Production verifies MIR once at SemanticGeneric. Functions that resolved Suspending are also verified at Specialized (`MirAdmission.fs:49-52`). Paranoid runs every phase verifier plus the P6 re-derivation and per-pass LLVM verification. Sept had "8 full MIR verifications per package, each running a full borrow solve" (Sept:1012-1013). That was cut by PERF-VERIFY-001 (CONTEXT.md, Sprint 3).
- **Every S3 runs all verifiers under Shadow-assert** (`compiler-performance-plan.md:169-170`). The test-suite cost of verification therefore remains.
- **Verifier and admission files** (by name):
  - HIR: HirExpressionVerification, HirOwnershipVerification, HirVerification(.fsi).
  - MIR: MirFlowVerification, MirValueVerification, MirCleanupVerification, MirVerification, MirAdmission(.fsi).
  - Projection: ProjectionIndexVerify(.fsi), ProjectionGenericVerify, ProjectionConformanceVerify.
  - Other: RuntimeProgramVerify, VerificationShadow, ImportAdmission, FfiTreaty, VerificationPolicy.
  - That is **19 files**. Add 3 "authority seal" owners (HirAuthority, MirAuthority, plus `ArgumentAuthority` in Base) and the "authentication and rejection" owner MirContracts (`MirContracts.fs:1-6`).
- **Test-side gates.** FactProducerGate, OwnershipDefinitionGate, LinkReceipt, the architecture self-test and BorrowBaselineLedger (2,594 lines) all live in `tests/Buk.Tests/`. The audit reports the FactProducerGate allowlist at 533 catch-all entries, 314 of them fail-open (audit 10-diagnosis.md:81-84). The allowlist file has 856 lines; the entry count was not re-verified here.

### 1.4 Query engine: how real is it now?

| Sept claim | Today | Evidence |
|---|---|---|
| ~16 whole-program keys | Phase queries are keyed per package, `<Phase>:<package>@<sha256>`. A `Body:<stable key>@<input hash>` family exists on retained executors. MIR query families exist. | `query-engine.md:85-99, 156-160` |
| `Invalidate` never called in production | **Still true of the public API.** The only definition is `Query.fs:958`, and no caller exists in `src/`. Reuse is content-addressed keying plus replay, with dirty entries and stale backing released internally at completion (`query-engine.md:119-120`). It is not dependency-driven invalidation. | `grep -rn "\.Invalidate" src` → only the definition |
| `%A` fingerprints unsound | **Fixed.** `ContentHash.ofString (sprintf` occurs 0 times. `StructuralFingerprint.fs` (430 lines) owns hashing. The remaining 13 `sprintf "%A"` uses are error-message text, e.g. `PackageCompilation.fs:541`. | grep |
| Fresh executor per build | The host keeps a 4-workspace LRU of retained executors. One-shot CLI "retain nothing". | `query-engine.md:103-107` |
| — | MIR families keyed in non-retaining executors made the sprint *slower*: "10,446 family queries in one 50k edit, zero hits" | `perf-identity-001/README.md:126-131` |
| — | Fine-grained lookup answers and **signature-edit fan-out "were not delivered"** | `query-engine.md:167-168` |
| — | Each cached product carries an **ordered work trace that is replayed**, so budgets and first-crossings match recomputation exactly | `query-engine.md:44-62` |

**[Interp]** The executor is now a real memo for whole package phases and for body binding inside the long-lived host. It is not a Salsa-style fine-grained dependency graph: there is no invalidation, no lookup-level dependencies, and HIR remains a package phase.

The deterministic-budget requirement ("capacity depends on the program, never on how finely the compiler partitions its work", `query-engine.md:59-62`) forced work-trace capture/replay into every cached product. **[Interp]** This is a self-imposed constraint that makes caching far harder than in mainstream compilers.

---

## 2. Verification share today

The fraction depends on the classification method, so three methods are given here.

| Method | Lines | Share of 259.3K |
|---|---:|---:|
| A. **Name-only lower bound**: the 19 files whose names contain verif/verify/admission/shadow/treaty (§1.3) | 26,882 | **10.4%** |
| B. **Header-classified**: A, plus files whose maintainer headers say "checker", "authentication and rejection", "independently reconstructed" or "seal". These are HirTypes 3,938; HirCallContracts 3,612; HirCallSummaries 998; MirContracts 3,982; MirCallContracts 1,727; HirAuthority 1,082; MirAuthority 1,425 (headers read at line 1-8 of each). | ≈43,600 | **≈16.8%** |
| C. B, plus the re-derivation embedded in production files: P6 "Verified equals re-derived" via `MirRelationInference`/`MirSummaryScheduler`/`BorrowExports` (audit RC4, `MirSummaryScheduler.fs:2825-2836`, `BorrowExports.fs:336-339`). This code has no file boundary and cannot be separated by line count. | not measurable by files | >16.8% |

**Comparison with Sept.** Sept counted ≈40K "pure re-verification" lines, 24% of ≈168K (Sept:1046-1058).

**[Interp]** The absolute volume of checking code is flat-to-up at ≈43K lines. The share fell to ≈17% because production code (MIR, borrow) grew faster, not because checking shrank.

**HIR is the sharpest case.** HIR production is HirLowering 1,003 + HirModel 1,304 + identity rewrite/catalog 1,557 = ≈3.9K lines. HIR checking and analysis (expression/ownership verification, types, call contracts/summaries, authority, facts, token reach, borrowed facts) is ≈18.9K lines. The ratio is **≈4.9:1 for a 47-case clone of the bound tree**. Sept found it ≈10:1 using a narrower production count.

**Cost evidence from the perf plan** (`compiler-performance-plan.md:51-56`), measured at baseline `8c1767cb`:
- contract inference was 24.7% of compile work, including "a confirmation pass with unchanged inputs 6.2%" and "a re-derivation of the scheduler's own results 6.2%";
- `resolveInterfaceCalls` "run twice" was 18.9%;
- "two value walks repeated in all five verifications ≈15%";
- **"Borrow solving charges ≈0%."**

**[Interp]** The solver itself was never the cost. Re-deriving and re-checking facts was.

---

## 3. The borrow checker

### 3.1 Location and size (raw lines)

| Component | Lines |
|---|---:|
| `Borrow*.fs` in Buk.Mir: Recovery 4,012; Issue 3,645; Forwarding 2,779; Accesses 2,653; Exports 1,507; Calls 1,350; Arguments 799; Model 690; Solve 624; Affine 613; Places 547; Diagnostics 529; TokenReach 508; Forms 306 | 20,562 |
| MirBorrow.fs | 735 |
| MirRelationInference.fs | 3,655 |
| MirSummaryScheduler.fs | 3,320 |
| Relations.fs, Provenance.fs, MirRelationCatalog.fs, MirStoreRecovery.fs | 2,231 |
| Buk.Base/BoundaryRelations.fs (+ TokenReach, ArgumentAuthority in Base) | 2,067+ |
| HIR borrow facts (HirBorrowedFacts, HirTokenReach, HirRelations) | 917 |
| **Total borrow-specific** | **≈33.5K** (Sept: 10.1K, Sept:1054) |
| F# test files named `*Borrow*` (13 files) | 23,023 |
| Borrow corpus cases | 1,775 of 5,944 |
| `compiler/borrow-solver.md` | 1,855 lines (the largest compiler doc) |

### 3.2 Phase numbering (design `compiler/borrow-solver.md:915-923`)

| Phase | Role |
|---|---|
| P0 | Binding reads Explicit/Unavailable contracts only |
| P1 | HIR admission of explicit contracts |
| P2 | Symbolic MIR lowering, with **pending** arguments for callees whose contract is not final |
| P3 | Relation contracts by SCC of the local call graph, fixed point (`MirRelationInference`) |
| P4 | "Passing finalization": **does not exist** (coordinator decision 1, `borrow-solver.md:700-713`; audit 10-diagnosis.md:134-135) |
| P5 | Access contracts by SCC. As implemented it is the binder's mode rule *without* the design's fixed point (`MirSummaryScheduler.fs:1318-1323`, audit RC5) |
| P6 | Verification: the solve plus SEM358/SEM201/SEM356/SEM359. **Agreement: relations and accesses are re-derived and must equal the Verified contract.** |
| P7 | Materialization (instantiation/specialization; each materialized body re-inferred, `borrow-solver.md:1033`) |
| P8 | Projection/ABI/tooling read the admitted contracts |

The design premise "relation inference reads no access summary" (`borrow-solver.md:956-958`) caused defect #19. P3 never asked whether a call writes through a token (audit RC5).

### 3.3 The inferred-boundary-contract design

- **Contracts are inferred.** "Principal local inference remains the default. Deliberate public ceilings pin intentional guarantees, not every inferred fact" (`compiler/incremental-compilation.md:27-30`).
- **Ten dimensions are inferred.** Effects, allocation, execution, relations, crossing, NoSuspend, `no_panic`, `no_trap`, access summaries and failure eligibility (Sept A7, Sept:845-847).

**Consequences for incremental builds:**
1. "A runtime-private edit **with unchanged public contract** does not semantically rebuild dependents" (`incremental-compilation.md:56-57`). The condition is the point. A body edit that changes an inferred relation, effect or failure fact *is* a public-contract change.
2. The dependency key binds the dependency's whole interface vector: PublicContract, Implementation, **Companion (`relations/*`)**, Codegen and Tooling. "Version 1 binds every channel, so a dependency is bound by its whole produced image" (`incremental-compilation.md:169-176`). Only an edit that leaves the image byte-identical cuts off.
3. Signature-edit fan-out at lookup granularity is "not delivered" (`query-engine.md:167-168`).
4. Inside one package, contract inference runs by SCC over bodies (P3/P5). A body's contract feeds its callers' lowering (P2 "pending" arguments, P4 that never shipped). **[Interp]** A body edit can therefore change the MIR of its callers, which makes body-level reuse in MIR hard.
   - **Measured.** The GT5 phase split of host 50k edit time is MIR group 5.60 s, `sf-mir-instantiate` 2,985 ms and `sf-mir-lower` 2,062 ms (`gate.md:173-183`). "The remaining whole-program MIR/HIR work is serial or conservative" (`gate.md:180-181`).
   - **How the gate attributes it.** GT5 names missing per-body products as the owners: per-body HIR, fine lookup validity, content-keyed substitution/per-instance transform products and stable MIR translation (`gate.md:182-183`). It does not name contract fan-out.
   - **Reading.** The measurement is consistent with the contract-fan-out interpretation but does not prove it.
5. **Measured.** A Std.Kernel private edit followed by a bsum build took 9.94 s at baseline ("no early cutoff: a cold build", `compiler-performance-plan.md:43`). After Sprint 2's early cutoff it took 2.77 s CLI / 0.82 s host (`gate.md:129-130`).

**[Interp]** Inferring rich contracts across modules makes every body part of its callers' interface. The only honest caches are whole-image hashes plus replay. Explicit signatures would make the body edit local by construction.

---

## 4. Performance

### 4.1 Gate history (CLI = one-shot `bukc`; host = retained `bukc-host`)

Machine: Ryzen 7 9800X3D, 16 threads, 61.7 GiB (`gate.md:53-54`).

| Scenario | Baseline 8c1767cb | GT1 | GT2 | GT3 | GT4 | GT5 | End target | Verdict (GT5) |
|---|---:|---:|---:|---:|---:|---:|---|---|
| bsum unchanged, host | — | — | 58.7 ms | 58 ms | 125 ms | **177.7 ms** | ≤30 ms | missed (regressed) |
| bsum private edit, CLI | 3.78 s | 3.15 | 3.14 | 2.62 | 2.98 | 3.10 s | — | informative |
| bsum private edit, host | — | — | 0.999 | 0.789 | 0.652 | **0.494 s** | ≤0.3 s | missed |
| Kernel edit → bsum, CLI / host | 9.94 s | 7.89 | 3.39 / 1.54 | 2.71 / 1.15 | 3.22 / 1.13 | 2.77 / 0.82 s | ≤1.5 s host | informative |
| 50k private edit, CLI | 67.4 s | 46.6 | 36.4 | 26.2 | 32.8 | 19.6 s | — | informative |
| 50k private edit, host | — | — | 33.3 | 19.0 | 18.1 | **10.66 s** | ≤1 s | missed |
| 50k cold (Std prepared), CLI | 56.2 s | 51.8 | 39.4 | 29.4 | 35.9 | **23.55 s** | ≤8 s | missed |
| 50k edit allocation, CLI | 47 GB | 41.6 | 41.6 | 19 | 21.9 | 22.5 GB | ≤10 GB | informative |
| mirWork (strict) | 9,655,514 | 6.98M | 6.98M | 5.93M | 5,344,379 | 5,344,379 | ≤5.5M | **met** |
| S3 minutes | 31.5 | — | 11.1 | 12 | 21.4 | **23.98** | ≤16 | missed |
| Host heap growth, 50 cycles | — | — | — | — | +32% | **+27%** | ≤5% | missed |
| One-body edit re-emits partitions | — | — | — | — | whole module | **1 of 128** | ≤2 | **met** |

Source: `gate.md:121-143`. Spec phase rows at jobs 8 (`gate.md:140-142`):

| Phase, 50k cold | Measured | Target |
|---|---:|---:|
| Front end | 3.29 s | ≤1.5 s |
| MIR | 9.63 s | ≤3.0 s |
| LLVM | 5.13 s | ≤2.0 s |

All three missed. "Jobs 8 and jobs 16 differ little, so dispatch width is not the bottleneck" (`gate.md:203-204`). The parallel share is 37.4% cold and 11.7% on edit (CLI), and **−4% on the host** (`gate.md:145-150`).

### 4.2 Bottlenecks found

From the perf plan §2 (`:51-76`):
- contract inference 24.7%;
- reclaim insertion 12.1% (quadratic walks);
- `resolveInterfaceCalls` twice 18.9%;
- SemanticGeneric materialization 10.5%;
- repeated value walks ≈15%;
- Std.Kernel was charged **30 times** in mirWork, 84.4% of it (`:39`);
- Std.Kernel preparation was ≈48% of corpus test-seconds (`:58-60`);
- one `[x; 4096]` test spent 57 s inside LLVM;
- 50k edit: 21% of wall in GC pauses, 47 GB allocated (`:42`);
- "one function of 1,000 statements crashes the compiler (non-tail recursion)" (`:75-76`).

The pathology fixture `chained-generic-8000` still fails with `BND001 relation solving exceeds the admitted input/fact budget`. It takes 22.85 s to fail, against 11.54 s at GT4 (`gate.md:264-268`).

### 4.3 Still missed

Every Sprint 5 timing target and the heap criterion missed. They were carried to new slices: PERF-MIR-COLD-001, PERF-FRONT-COLD-001, PERF-LLVM-COLD-001, PERF-REUSE-GATES-001, PERF-HOST-HEAP-001, PERF-S3-WALL-001 and PERF-PATH-001 (`gate.md:318-338`). The host 50k edit allocation *doubled* (12.76 → 25.49 GB) and is unattributed (`gate.md:228-229`).

### 4.4 Suite and self-build times

| Item | Value | Source |
|---|---|---|
| S3 at GT5 | 23.98 min. The tests step took 1,305 s wall at 11.44 average concurrency over 11,474 tests. "The cost is suite volume." | `gate.md:211-215` |
| Borrow-era full suite | "full suite 37-38 min at S3; a loaded `test -Affected` 66-80 min; matrix sample 4-5 min; parity 40 min; soak 22 min" | audit `14-process.md:61-62` |
| Instruction files | CLAUDE.md still says 13–16 min suite / 16–18 min S3 | `CLAUDE.md` |
| Corpus case cost | median 0.39 s (fail) and 0.72 s (run); corpus total ≈3,030 test-s per S3 | `gate.md:246-250` |
| Compiler self-build | verified Release `build`: 95.6 s; `build -UserCompiler` 19.4 s | `gate.md:95-96` |
| Compiler self-build in Sept | clean build 41–62 s; Semantics body edit → focused test ≈52 s | Sept:1195-1196 |

**[Interp]** The instruction files are stale against their own measurements: S3 is 24 min (GT5) and the full suite 37–38 min (audit), not 13–16 min.

### 4.5 .NET startup and why `bukc-host` exists

On the 3.78 s bsum edit (`compiler-performance-plan.md:66-70`):
- "Process start, load, authority and hashing ≈0.76 s";
- "JIT on the critical path 0.5–0.75 s … 5,344 methods despite R2R".

**Responses:**
- a retained compile host behind a NativeAOT client, with server GC for the host only (`:140`, `:310` SGC1);
- TieredPGO is off (`src/Buk.Compiler/Buk.Compiler.fsproj:9`);
- composite R2R was deferred because "the host removes JIT on the edit path" (`:233`).

**[Interp]** About 1.3 s of a 3.8 s edit was runtime tax. The host exists to amortize JIT and startup, and then created a second class of problems: retained-heap growth of +27%, LRU retention rules, and per-request authority re-checks.

---

## 5. Std inside the compiler

| Item | Sept | Today | Evidence |
|---|---|---|---|
| `MirUnaryOperator` cases | 68 (64 library intrinsics) | **72**, still List/SmallList/Span/Box/Shared/Weak/Range/Process intrinsics | `MirModel.fs:32-110` |
| `GetDisjointMut` special-casing | 190 refs / 37 files | **136 refs / 40 files** | `grep -rn GetDisjointMut src` |
| Containers as builtins | List, SmallList, OwnedArray, Box, Shared, Weak, Span | unchanged; the move to Std is deferred to the Std rewrite | memory note "Std rewrite plan state"; `roadmap/stdlib-rewrite-plan.md` (917 lines) |
| Spelling dispatch | `BodyBinding.fs:4841-4990` | **persists** in other places; see below | read-only check |
| Internal `Error "MIR…"` literals | ≈551 | 172 `Error "MIR`; 423 `Error "MIR/HIR/SEM` combined | `grep -rhoE 'Error "(MIR\|HIR\|SEM)'`. The method may differ from Sept's. |

Spelling dispatch that persists:
- `ForeignExpressionBinding.fs:246-263` matches `(pointerKind, "Nullable" | "IsNotNull" | "Read" | "Take" …)`, with a `| _, "Nullable" -> Error SEM258` fallthrough;
- `BodyBinding.fs:5139` (`methodName.Text = "Set"`), `:5848` (`first.Text = "List"`) and `:7064` (`"IntoIter"` on a List receiver).

Whether Sept's user-struct `Nullable()` bug still reproduces was not run (read-only).

**[Interp]** Every library feature still costs compiler code across Bound/HIR/MIR/LLVM. The borrow audit's RC2 is partly a consequence: each intrinsic is an operator that the 88 enumerating functions must classify.

---

## 6. Process numbers

### 6.1 Policies and ceremony

| Item | Size | Source |
|---|---:|---|
| Development policy docs (validation 687, agent-workflow 418, slice-review 217, orchestration 333, greenfield 38, F# standards 214, Buk standards 835, Std standards 232, testing-strategy 403, review-language 100, test-suite-mapping 101, dogfood 149) | **3,727 lines** | `wc -l development/*.md` |
| Decision log | 1,587 lines / 562 KB / 636 rows | — |
| Compiler design docs (`compiler/*.md`) | 7,779 lines; borrow-solver 1,855, incremental 767, projection 717 | `wc -l compiler/*.md` |
| Plans | roadmap.md 1,119; stdlib-rewrite-plan 917; compiler-performance-plan 609; borrow-final-plan 427 | `wc -l` |
| Always-loaded agent context | CONTEXT.md 279 lines / 20.7 KB; AGENTS 106; CLAUDE 51; AI.md 309 | `wc` |
| Slice specs | 373 | `ls roadmap/slices \| wc -l` |
| Slice links per lane row (roadmap lane table) | L1 11, L2 12, S 19, M 15, **C 72**, G 24, H 21, **F 1**. This counts `slices/*.md` links per row, so it includes landed and queued slices. | `roadmap/roadmap.md:246+`, awk count |
| Validation profiles | 5. stdlib-core has 10 steps: doctor, format-check, release-build, tests, architecture, native-run, numeric-policy, lock-check, truth, diff-check | `development/agent-workflow-profiles.json` |
| Review tiers | A/B: 1 reviewer; **C: 3 reviewers on distinct surfaces**. C covers "all MIR owners", HIR, Codegen/LLVM, projection, borrow/ownership/relations, authority/admission/verification/contracts, cache identity, and most binder owners. | `slice-review-policy.md:11-40` |
| Saved review reports | 579 Markdown reports in 183 slice dirs | `find .buk/reviews -name '*.md'` |
| Orchestration records | 1,037 Markdown files / 88,563 lines | `find .buk/orchestration -name '*.md'` |
| Receipts | per-profile receipt JSON binding candidate identity, TRX and review hashes; `land`/`publish` consume them | `validation-policy.md:294-311` |

**[Interp]** The tier table places essentially every compiler change of substance at Tier C, so the "1 reviewer" tiers rarely apply to compiler work.

### 6.2 Commit classification (non-merge commits)

Method: each commit is classified by the paths it touches. "Code" is `src/`, `lib/`, `tests/`, `tools/` and `dogfood/`. "Docs" is `*.md`, `status/` and `roadmap/`.

| Class | Commits |
|---|---:|
| code-only | 599 |
| **docs-only** | **909** |
| mixed | 999 |
| other | 10 |

| Lines added (all history) | Lines |
|---|---:|
| Markdown | 199,915 |
| JSON | 2,255,789 (mostly evidence) |
| code dirs (including tests) | 1,041,251 |

- Week 42 added 4.23M "doc" lines. The top contributors are tracked evidence artefacts, for example a 269,954-line `source-delta-before-format.diff.log` and 81K-line JSON files ×8 under `roadmap/assessments/borrow-baseline-integration-001/evidence/` (numstat of W42).
- **Rework indicators** (`git log -i --grep`): "fix" 600, "review r/recheck" 93, "rotat/handoff" 69, "revert" 21.
- `.buk/` holds files such as `io-associated-build1..16.log` and `io-associated-format1..22.log` for one slice (`ls F:/Buk/.buk`). **[Interp]** That is a trial-and-patch loop of 16 builds and 22 format passes.

### 6.3 Time per slice (sample; caveat)

Method: the first and last commit whose message names the ID (`git log --all --grep=<ID>`). Pre-October messages often omit IDs, so the September rows are lower bounds.

| Slice / sprint | Commits | First → last |
|---|---:|---|
| SCALAR-001 | 7 | 09-24 14:06 → 16:18 (2 h) |
| MODULES-001 | 7 | 09-24 → 09-25 (25 h) |
| INFER-CALL-ANCHOR-001 | 8 | 09-26 → 10-06 (10 d) |
| REVIEW-TIERS-001 | 12 | 09-26 → 10-07 (11 d) |
| MEMORY-SAFETY-003 | 9 | 09-26 → 10-08 (12 d) |
| FLOAT-001 | 9 | 10-07 → 10-15 (8 d) |
| PERF-REDUNDANT-001 | 86 | 10-09 → 10-10 (17 h) |
| PERF-VERIFY-001 | 142 | 10-10 → 10-11 (26 h) |
| PERF-IDENTITY-001 | 155 | 10-10 → 10-12 (2.4 d) |
| PERF-PARALLEL-001 | 146 | 10-09 → 10-14 (5 d) |
| BORROW-CORE-001 | 116 | 10-13 → 10-17 (4.5 d) |
| BORROW-FINAL-INTEGRATION-001 | 197 | 10-16 → 10-23 (6 d) |

Sept measured ≈24 h per slice under strict review and 28 review rounds for S20 (Sept:1201-1203). The borrow close-out (audit W6) recorded:
- C1: 6 review reports, 6 blocked, 0 clear;
- 31 rotations and 47 handoffs;
- 466 known golden reds in every wave run, at 66–80 min each;
- "CO-INT 19.5% of ended Muse writer hours" (audit 10-diagnosis.md:169-175).

**[Interp]** October sprints ran 1–7 days with 69–197 commits each. That is high throughput of commits, not of capability. The Final Borrow plan landed with "all exit gates open; no qualification claimed" (CONTEXT.md), and 22 wrong-code defects remain on main (audit summary).

### 6.4 Effort allocation (sequencing)

Since Sep 25:
- 602 of 2,074 commits are BORROW-prefixed and 515 PERF-prefixed (54% together). STD has 14 and MODULES 6.
- Churn: `src/` 1,065 commits, `language/` 137, decision log 331, **`lib/` 42** (`git log --since=2026-09-24 -- <dir> | wc -l`).
- The roadmap's own rule (Sept 25, SQ1) orders work "by what the next real program needs" (`roadmap/roadmap.md:12-15`). It then puts the perf plan "now (1), before all language and Std work" and BORROW-CLOSEOUT-002 before the Std rewrite (`roadmap.md:31-35`).
- PARSE-001, HASHMAP-001 and TEST-001 are still queued "then" (`roadmap.md:37`).

---

## 7. F# as implementation language

| Observed | Evidence |
|---|---|
| **Pro: phantom-typed, sealed IR phases.** `MirBody<'phase>` sits behind a `.fsi`, so an unadmitted phase cannot be forged. | Sept:1031; `MirAdmission.fsi`, `MirModel.fs:13-24` |
| **Pro: typed IDs and exhaustive DUs.** The one complete classifier, `MirOperation.valueClassification`, is exhaustive "by F# match in one place". | audit 12 §3 D-ARCH-4 |
| **Pro: FS1182 (unused bindings) as an error** and warnings as errors | `Directory.Build.props:8-9` |
| **Con: file order = dependency order forces slot planning.** A deferral was justified "for fsproj order" (`borrow-solver.md:196-200`). The real obstacle was `BorrowIssue` (slot 28) after `MirRelationInference` (27), so `valueViews` "could not be read by inference", which produced two models (audit 12 §2 "Stale reason"). The target architecture specifies new modules by slot number ("after BorrowCalls 24, before BorrowAffine 25"). | audit 12-target-architecture.md:20-33, 58-64 |
| **Con: god functions and serial type-checking.** `BodyBinding.fs` is 13,340 lines. `prepareDefinition` starts at its top and runs to the end of the file (≈13.1K lines; Sept measured 9,164). `inferFrom` has 2,398 lines and is allowlisted oversized. | awk over `BodyBinding.fs`; audit RC1 |
| **Con: parallel F# compilation disabled by policy.** "Authority grants bind the compiler assemblies' MVIDs … F# parallel compilation makes the MVIDs differ between rebuilds", so `--parallelcompilation-` is passed. | `Directory.Build.props:21-29` |
| **Con: runtime startup and JIT.** ≈1.3 s per process; GC pauses were 21% of a 50k edit; host heap grew +27% over 50 cycles. | §4.5; plan `:42`; `gate.md:298-306` |
| **Con: non-tail recursion over statement lists** crashed on 1,000 statements; tail-call A/B was mixed (bsum −6%, 50k +9%) | plan `:75-76, :231` |
| Self-build | 95.6 s full verified build | `gate.md:95` |
| Agent effectiveness | Context rotations at ~650k tokens, 31 rotations in one sprint. **[Interp]** Giant files like BodyBinding cannot be read whole, which pushes agents into local, shape-based fixes. This is consistent with the audit's RC2. | CLAUDE.md; audit RC7 |

**[Interp]** F#'s type system helped wherever it was used to enforce structure: phases, IDs and exhaustive matches. The pain came from not using it for the one thing that mattered most, a single catalog that every borrow rule must match. That is design, not language. The language-attributable costs are startup/JIT/GC, file-order rigidity and serial type-checking of huge files. The MVID-determinism policy that disables parallel compilation is a process choice that compounds them.

---

## 8. Root causes of tedium (ranked)

| Rank | Cause | Class | Evidence |
|---:|---|---|---|
| 1 | **Rich public contracts inferred from bodies.** There are ten inferred dimensions (Sept A7). Relations need a P2–P6 SCC fixed point whose results feed callers' lowering. This produces multi-producer facts, phase-order holes (P4 missing; P3 before P5, defect #19) and whole-image cache keys. Body edits are not local. | **language-semantics-driven** (test a: **confirmed**) | §3.3; `incremental-compilation.md:27-30,56-57,169-176`; `borrow-solver.md:700-713,956-958`; audit RC5; GT5 MIR group 5.6 s on a one-body host edit |
| 2 | **The same facts re-derived by many phases and producers.** 12 of 14 borrow questions have 2+ producers. Disposition has three copies. Cleanup summaries are solved in HIR and again in MIR. Contracts are re-derived for "agreement". 24.7% + 18.9% + 15% of compile work was repeat derivation, against ≈0% for solving. | **IR/architecture-driven** (test b: **confirmed**, largest structural cause) | audit RC1 (10 of 22 defects are two producers disagreeing); perf plan `:51-56`; `HirCallContracts.fs:5-8` |
| 3 | **Rules written as shape lists over IR forms**, not provenance over one catalog. 88 enumerating functions, of which 6 use the classifier. 72 intrinsic operators multiply the arms. 314 fail-open allowlisted catch-alls. | **IR/architecture-driven**, amplified by Std-in-compiler | audit RC2; `MirModel.fs:32-110` |
| 4 | **Depth before breadth.** Borrow precision, perf qualification and verification were built before basic Std and programs. Std is flat at 9.2K; dogfood is 1.2K. The compiler is tuned against tests, not programs. MIR grew 1.9× since Sep 24 (3.1× since Sep 1); borrow code grew 3.3× since Sep 24 (10.1K → 33.5K). | **sequencing-driven** (test c: **confirmed**) | §0, §6.4; 54% of commits BORROW/PERF; `roadmap.md:31-37`; lane C holds 72 slice links against F's 1 |
| 5 | **Verification as a second implementation.** HIR has ≈4.9 lines of checking per line of production. Verifiers re-run the same inference, so "a mode disagreement is not possible by construction" while 22 wrong-code defects pass every mode. Checking code doubles feature cost but does not add independence. | **IR/architecture-driven** | §2; audit RC4 |
| 6 | **Evidence and review ceremony.** Tier C (3 reviewers) covers nearly all compiler code. Receipts bind exact hashes, so any rebase reruns S3. 909 docs-only commits against 599 code-only. 9.4M tracked assessment lines. 579 review reports. In the borrow sprint, reviewers found 11 of the 22 defects and the writers the other 11; test layers found 0. | **process/tooling-driven** (test e: **confirmed as cost**; *partially refuted as waste*, since xhigh reviews were the only effective defect finder, audit H10) | §6; audit 10-diagnosis.md:101-102, 190 |
| 7 | **The specification is a verifier checklist at the boundary and silent in the body.** No normative table says per construct what it views, loans or writes. `language/borrowing.md` changed 52 times and the decision log 345 times since Sep 24 (audit's count over its trees; this audit's `git log` on main gives 331). 26 QUESTIONs. Writers decide per shape. | **language-semantics-driven / process** (test d: **partially confirmed**; the boundary algebra itself was consistent, 14/15 probes) | audit RC6, H3; Sept A10 |
| 8 | **No generator over the semantic lattice**; tests judge human-written programs. The 191,100-row matrix covers loan overlap in one frame only. 466 known golden reds per wave make every run a bisect. | **process/tooling-driven** | audit RC3; `14-process.md:57-62` |
| 9 | **Slow inner loop and suite.** 95.6 s self-build, ≈52 s edit→test (Sept), S3 24–38 min, `test -Affected` 66–80 min under load, .NET startup/JIT ≈1.3 s per compile, and Std.Kernel preparation ≈48% of corpus test-seconds. | **implementation-language + tooling** | §4.4–4.5 |
| 10 | **Std written against a moving language and inside the compiler.** 72 intrinsics; containers are builtins. The current Std is declared "disposable" and will be rewritten; 42 `lib/` commits since Sep 24 against 1,065 `src/`. | **sequencing / architecture** (test f: **confirmed for waste, refuted as a soundness cause**: "none was caused by Std", audit summary; H11 refuted) | §5; audit 10-diagnosis.md:30, 191 |
| 11 | **Deterministic work-budget accounting (mirWork, capacity) as an invariant of caching.** Every cached product carries a replayed work trace. Caching that would be trivial elsewhere needs rulings (QC1, R76, R79, R123). | **process/architecture** (self-imposed) | `query-engine.md:44-62,175-180` |
| 12 | **Monolithic files plus fsproj order plus agent context limits.** Two producers persisted because the reader "could not" sit before the producer. 13K-line files exceed what an agent can hold, which drives local patches and rotations. | **implementation-language + process** | §7; audit RC1 "why it survived", RC7 |

---

## 9. What went right (keep in Zaken)

| Practice | Why it worked | Evidence |
|---|---|---|
| **Phantom-typed, sealed IR phases** | Forgery-proof phase transitions with no runtime cost | Sept:1031; `MirAdmission.fsi` |
| **File-based corpus with header expectations** (`// corpus: run`, `expect-exit`, `expect-error: SEM117 @ 12:9`) | A new case needs no F# change. 5,944 cases run in 16 shards. | `tests/corpus/README.md:1-40` |
| **Fail-closed budgets and typed outcomes** | The compiler never hangs on hostile input. Capacity, cancellation and invariant failures are distinct outcomes. | Sept:1035; `query-engine.md:40-47` |
| **Greenfield rule** (delete what you replace; one owner; search proof) | Kept the code from accreting parallel routes; the drivers converged (`CompilationDriver.fs:2`) | `development/greenfield-rules.md:1-38` |
| **Structural fingerprints and stable identities** (no dense IDs across products) | Fixed Sept's unsound `%A` hashing and enabled the partition cache | `StructuralFingerprint.fs`; plan §4.3 |
| **Early cutoff on the interface vector** | Kernel edit → bsum went from 9.94 s to 2.77 s CLI / 0.82 s host | `gate.md:129-130` |
| **Partition object cache** | A one-body edit re-emits 1 of 128 partitions | `gate.md:143` |
| **Retained host + NativeAOT client** | Removes JIT and startup from the edit path. bsum host no-op is 58–178 ms, against 0.85 s CLI. | `gate.md:123-124` |
| **Verify once in production, Paranoid/Shadow in tests** | Cut 8 MIR verifications per package to about 1 | `VerificationPolicy.fs`; `MirAdmission.fs:49-52` |
| **Receipts binding candidate, tests and reviews** | No unverified landing. Failed evidence is never clearance. | `validation-policy.md:294-311` |
| **Measured gates with raw data and "no target raised"** | Honest perf reporting, including misses | `gate.md:168-171, 340-341` |
| **Independent, executable adversarial review** (xhigh, probe sets, a01/a02 twins) | The only layer that found wrong code: 26 of 30 P1 headings | audit 10-diagnosis.md:107-108, 174 |
| **Ownership core semantics** (Look/Change/Take, `use`, typed failure) | Judged correct twice (Sept §9; audit "boundary algebra … code matches it") | Sept:1224; audit RC6 |

---

## 10. Recommendations for Zaken

### 10.1 Architecture rules

1. **Explicit boundaries, inferred bodies.** Public function signatures state every cross-module fact the checker needs: ownership mode, borrow relation if any, and failure set. Bodies never change their callers' compilation. Intra-module inference may exist but must not feed lowering of callers before checking. This prevents cause 1: no SCC fixed point over contracts and no "pending" arguments.
2. **One fact, one producer, declared in a registry.** Each semantic question (viewed storage, writes, failure set, cleanup) has exactly one module that computes it. An architecture test fails on a second definition. Downstream phases *read* facts and never re-derive them. Prevents causes 2 and 5.
3. **One operation catalog.** Every IR operation has one table row (views, loans, writes, consumes, effects), matched exhaustively in one place. No `| _ ->` in semantic analyses: a gate rejects operator-name arms outside the catalog. Prevents cause 3.
4. **No library in the compiler.** The compiler knows raw memory, pointers, integers, calls and a minimal unsafe surface. List, Box, Span, Shared and friends are library code over that. The intrinsic budget is fixed, around 10–15, each with an irreducible reason. Intrinsics resolve by authenticated identity, never by spelling. Prevents causes 3 and 10.
5. **Few IRs, each genuinely lowered.** Use AST → typed HIR (desugared, explicit temporaries and drops) → MIR (CFG) → backend. Never keep an IR that clones the previous one case-for-case (47/47 today).
6. **Checkers check certificates; independence is designed, not hoped for.** Production verifies only at trust boundaries (package import). Any internal verifier must use a different algorithm from the producer, for example a dynamic oracle, a reference interpreter or a separate dataflow, or it is labelled self-consistency. Verification code is held to ≤10% of the compiler.
7. **Incrementality by explicit interfaces.** Use a per-module interface hash computed from *declared* signatures only. A private body edit recompiles that body, re-emits one object and relinks. Do not build a work-replay budget system: budgets bound input size and recursion; they need not replay identically across caches (cause 11).
8. **Files ≤1,500 lines and functions ≤200 lines, enforced by a gate with no allowlist.** Split by syntax kind from day one. **[Interp]** In F#, signature files and project order must be planned up front. In a language without file order (Rust, OCaml with dune, Zig, C#) the slot problem disappears.
9. **Implementation-language choice.** The F# lessons are: keep phase typing and exhaustive matching, and avoid per-process JIT on the edit path. **[Interp]** A natively compiled implementation (Rust, OCaml, Zig) or NativeAOT from day one removes the host-and-heap class of work, about 1.3 s per process plus the +27% retained-heap repair. If .NET is kept, do not tie build determinism to MVIDs in a way that disables parallel compilation.
10. **Diagnostics are part of the production model.** Each checker emits located user diagnostics directly. Internal errors are bugs with a test, never a user-visible path (Sept C6).

### 10.2 Process rules

1. **Breadth first, with a weekly program milestone.** Each week the flagship program does something new (Sept §9). No precision or perf sprint while number parsing, a hash map or a test framework is missing. Std is written only against frozen language features, and the language is frozen per milestone.
2. **Write the body-semantics table before the checker.** For every construct and operation: views, loans, writes, consumes, effects. The checker and the generator are both derived from it. Prevents cause 7.
3. **Generators over the semantic lattice before precision work.** Generated programs with expected verdicts *and* expected contracts (a `wrong-contract` judge), plus runtime value oracles. Goldens are re-captured every wave and never carried red. Prevents cause 8.
4. **Evidence lives in CI artefacts, not in git.** Ban committed logs, diffs and evidence JSON over a small size cap. Today 9.4M tracked lines sit in `roadmap/assessments`. Keep one decision log under a size limit with one-line rulings.
5. **Review proportional to risk, measured by defects found.** One reviewer by default. Three reviewers only for the soundness core (checker catalog, unsafe surface), and those reviewers can run code. Track the defects each layer finds; drop gates that find none. A second P1 of the same class stops route fixes and triggers redesign (audit 14 §1).
6. **Fast loop budgets as gates.** Compiler self-build ≤20 s. Edit → focused test ≤10 s. Full suite ≤10 min on the dev machine. A suite that exceeds its budget blocks feature work until it is fixed, so cost cannot be paid in waiting.
7. **Small owner files and one writer per owner per wave** (audit 14 §1), so that parallel agents do not collide in 3K–13K-line files.
8. **Instruction files generated from measured state.** CONTEXT.md quotes suite times 2–3× below the measured ones. Automate the numbers or drop them.

---

## Appendix: commands used (selection)

- `find src -name '*.fs' -o -name '*.fsi' | xargs wc -l | sort -rn`
- `grep -c 'Compile Include' src/*/*.fsproj` (Semantics 113, Mir 48, Compiler 34, Llvm 20, Codegen 16, Base 8, Client 5, SourceSyntax 3, Project 1)
- `git rev-list -1 --before=<date> main` plus `git show <rev>:<file> | wc -l`, for the LOC history
- `git log --no-merges --format='@@%ad' --numstat`, classified with awk (§6.2)
- `git log -i --grep=fix|review r|revert|rotat` (§6.2)
- `grep -rn '\.Invalidate' src`; `grep -rn 'sprintf "%A"' src`; `grep -rn GetDisjointMut src`
- An awk count of `| Case` lines in `BoundExpressionKind` (SemanticModel.fs) and `HirExpressionKind` (HirModel.fs)
