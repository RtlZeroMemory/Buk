<!-- Assessment snapshot of origin/main 2fff2b0e (WARM-BUILD-001 landed), written 2026-09-26 by COMPILE-SCALE-001. It is rationale and measurement, not normative truth; the budgets it proposes await the owner's ruling (slice spec, CB1-CB7). -->

# Compile-time scaling: baseline against Rust (2026-09-26)

**Candidate measured:** `origin/main` at `2fff2b0e` (WARM-BUILD-001 landed)
plus COMPILE-SCALE-001's phase spans, which don't change behavior. A
pre-WARM-BUILD reference (`ba14ef64`) is in the history section.

**Command:** `pwsh ./tools/buk.ps1 scale -Repeat 3` (seed 1; sizes 1k, 5k, 20k
and 50k; three interleaved rounds; medians).

**Toolchains:** bukc (.NET 10.0.303, LLVM 20.1.2, lld-link); rustc and cargo
1.93.0 (x86_64-pc-windows-msvc, debug profile, incremental), linked with the
MSVC 14.43 toolset and Windows SDK 10.0.26100 (found with vswhere).

**Machine:** Windows 11 Pro, AMD family 26 (16 logical processors). The machine
is shared: other lanes' builds ran during parts of the measurement. Cells whose
spread exceeded 10% are marked in the tables.

## 1. Headline

- **Full build.** A warm `bukc build`, with Std from the cache, is 13× slower
  than `cargo build` at 1k lines, 16× at 5k, 24× at 20k and 39× at 50k: 83 s
  against 2.1 s for a 50k-line program.
- **One-module edit.** Buk rebuilds the whole package: 81 s at 50k lines
  against cargo's 0.8 s (102×), and 24 s at 20k against 0.5 s (47×).
- **Scaling.** Buk is super-linear and Rust is sub-linear over this range.
  Between 20k and 50k lines Buk's root compile grows as lines^1.40 (the MIR
  stages as lines^1.58), while `cargo build` grows as lines^0.77.
- **The fixed floor.** A warm 1k-line build takes 4.9 s, against cargo's 0.36 s.
  The size-independent parts are process start, JIT, Std import (0.9–1.5 s),
  link and session load.
- **Where the time goes at 50k.** MIR plus its verification is 55 s of 83 s
  (66%). Next come LLVM emission (10 s, one serial module), the eager HIR/MIR
  text dumps (8.4 s, which no build reads) and binding (4.5 s). The build
  allocates 110 GiB of managed memory (2.3 MiB per source line) and peaks at
  0.97 GB.
- **The two remaining quadratic owners.**
  - `MirBorrow.verifyBoundaryExports` rebuilds whole-program field and case maps
    per function.
  - The type-reachability graph is rebuilt per verification and per transform.
  - Both are paid in each of the five MIR verifications that remain after
    WARM-BUILD-001 (decision WB3).
- **WARM-BUILD-001 helped a lot.** It removed the first quadratic owner and cut
  the 50k-line warm build from 490 s to 83 s and the 20k-line build from 72 s to
  25 s.
- **Reaching the budgets needs structural work.** The ranked fixes in section
  6 project a 50k-line warm build of about 20–25 s after the per-program facts,
  the shared reachability product, loan certificates, lazy dumps, parallel
  codegen and binding indexes. That is still about 10× cargo. Parallel MIR,
  ReadyToRun and module-granular rebuilds are needed to reach the proposed
  budgets.

## 2. What was measured

### The corpus

`tools/generate-scale.ps1` writes equivalent Buk and Rust programs from one
per-module data model. Each size has about 250 lines per feature module
(1k: 3 modules; 5k: 19; 20k: 79; 50k: 199), a core module and a main module.

Each feature module:
- declares an enum, a struct, a union, a failure enum and a tally struct;
- conforms its struct and union to the core `Metric` interface;
- scores them through the core generic `Score[T] requires T: Metric`;
- takes the maximum through `Larger[T] requires T: Ord + Copy`.

Its step functions are drawn by seed from eight templates:
- a shape step: union and enum `match`, and a typed failure with `catch`;
- a digit loop;
- an enum `match` that calls a generic;
- a cross-module call to two earlier modules' leaves;
- a List-backed span loop, with `fails AllocError`;
- a `change`-borrow tally;
- an integer-literal `match`;
- a Std text-predicate step.

`main` sums every module's `Run` function, prints the total with
`Display` and exits 42 when the total equals the model's value. The generator's
model computes that value, so a miscompile cannot pass. The one-module edit
changes a constant in the leaf of the module nearest the middle whose leaf
another module calls (for seed 1 at every default size, the middle module
itself). The edited model's total must differ from the unedited one, and it is
checked too.

The Rust crate has the same modules, types, traits, generics, `match`
arms, `Result` handling, `Vec` and slice loops and `&mut` tally, and prints the
same total. Rust lines are about 9% fewer, with the same content. Buk's
own-line opening braces add about 40 lines per module; Rust's derive attributes
and one-variant-per-line enums win back about half of that.

bsum (732 lines, five modules) is the real-code point. Its Std closure is nine
packages and about 5,000 lines of Std source. A copy of it is measured; the
tracked files are never edited.

### The scenarios

| Scenario | Buk | Rust |
| --- | --- | --- |
| cold | `bukc measure native` with an empty private cache: Std is compiled | `cargo build` into an empty target (Rust's std is prebuilt) |
| warm | the same cache, sources unchanged: Std comes from the cache, the root package compiles in full | `cargo build` again: a no-op |
| edit | the one-module edit on the warm cache | `cargo build` after the same edit (incremental) |
| check | none (Buk has no check-only mode) | `cargo check` cold and after the edit |

The fair "full build" comparison is **Buk warm against cargo cold**. Both
compile the whole program from source, and both take their standard library
prebuilt.

Buk times are the compiler process's wall time minus the measured program's
run. The grant each generated program needs (PRJ032) is issued before the
timed build and is not counted. The per-phase split comes from the compiler's
`QueryExecutor.Measure` spans. The `sf-*` spans that COMPILE-SCALE-001 adds
split the package compile into:
- imports (the Std bundle admission for the root);
- parse and bind;
- HIR (lower and verify);
- MIR (lower, then instantiate, specialize, primitive and codegen-ready, each
  with its verification);
- codegen (ABI plan and LLVM emission);
- link;
- render (the HIR and MIR text dumps).

"Other" is the rest: process start, JIT warm-up outside the spans, and
session load.

CPU and allocation stacks come from `dotnet-trace` (sampled thread time and
`gc-verbose`, converted to speedscope). They were taken on the WARM-BUILD-001
merge candidate at 5k, 20k and 50k lines, and on the pre-WARM-BUILD main at 5k
and 20k. The traces stay outside the repository (the slice scratch directory).

## 3. Buk against Rust, per size

| Lines (Buk / Rust) | Buk cold | Buk warm | Buk edit | cargo build (cold) | cargo build after edit | cargo check (cold) | cargo check after edit | Buk warm ÷ cargo build | Buk edit ÷ cargo edit | Buk warm lines/s | cargo build lines/s |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 981 / 888 | 8.36 s | 4.87 s | 4.67 s | 0.36 ± s | 0.36 s | 0.19 s | 0.11 s | 13× | 13× | 201 | 2434 |
| 4921 / 4475 | 11.7 s | 8.31 s | 8.52 s | 0.52 s | 0.39 s | 0.28 s | 0.15 s | 16× | 22× | 592 | 8577 |
| 19794 / 18054 | 27.6 ± s | 25.0 ± s | 23.8 ± s | 1.05 s | 0.51 s | 0.66 ± s | 0.23 s | 24× | 47× | 790 | 17227 |
| 49641 / 45332 | 82.4 ± s | 83.1 ± s | 81.4 ± s | 2.14 s | 0.80 s | 1.29 s | 0.42 ± s | 39× | 102× | 597 | 21209 |
| bsum 732 | 8.92 s | 5.10 s | 5.27 s | – | – | – | – | – | – | 143 | – |

- Rust's lines are counted the same way (every generated line), and the Rust
  crate is about 9% shorter.
- `cargo build` in an empty target compiles the whole crate but not std, which
  is prebuilt. Buk's cold cell also compiles its Std closure: nine packages,
  about 5,000 lines, in 6.7–7.8 s. That is the COMPILER-CACHE-001 miss path, so
  the fair full-build comparison is Buk warm against cargo cold.
- "±" marks a cell whose three rounds spread more than 10% (up to 31% at 20k
  and 50k). Other lanes' builds were running on the machine at the time.
- A Buk edit cell equals its warm cell: there is no reuse below the package.
- rustc's debug build runs in parallel (codegen units on 16 logical
  processors), while bukc is essentially serial: at 50k lines its process CPU
  time (83.9 s) about equals its wall time (83.1 s). The ratios are wall-clock,
  as a user sees them. Cargo's CPU time is not recorded, because rustc runs in
  child processes of cargo.

## 4. Per-phase curves (warm, the root compile)

| Program | Lines | Build | Root compile | Imports | Parse | Bind | HIR | MIR + verify | Codegen | Render | Link | Other | Std from cache | Alloc (GiB) | Peak (MB) |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| bsum | 732 | 5.1 | 3.7 | 1.18 | 0.00 | 0.47 | 0.40 | 1.01 | 0.92 | 0.10 | 0.17 | 0.37 | 0.49 | 1.5 | 773 |
| buk-1000 | 981 | 4.9 | 3.4 | 1.26 | 0.00 | 0.44 | 0.36 | 1.16 | 0.42 | 0.22 | 0.16 | 0.36 | 0.49 | 1.7 | 227 |
| buk-5000 | 4921 | 8.3 | 6.2 | 1.13 | 0.01 | 0.58 | 0.46 | 3.00 | 1.21 | 0.86 | 0.16 | 0.40 | 0.49 | 5.3 | 299 |
| buk-20000 | 19794 | 25.0 | 20.2 | 1.24 | 0.08 | 1.38 | 0.92 | 12.80 | 3.96 | 3.34 | 0.17 | 0.47 | 0.58 | 26.7 | 512 |
| buk-50000 | 49641 | 83.1 | 72.8 | 1.53 | 0.16 | 4.50 | 1.75 | 54.64 | 10.12 | 8.35 | 0.16 | 0.54 | 0.76 | 110.1 | 970 |

Per-phase time and managed allocation (medians of the warm cells):

| Phase (time / GiB allocated) | bsum | buk-1000 | buk-5000 | buk-20000 | buk-50000 |
| --- | --- | --- | --- | --- | --- |
| sf-import-prepare | 0.91 s / 0.6 GiB | 1.02 s / 0.5 GiB | 0.88 s / 0.5 GiB | 0.93 s / 0.5 GiB | 1.06 s / 0.5 GiB |
| sf-parse | 0.00 s / 0.0 GiB | 0.00 s / 0.0 GiB | 0.01 s / 0.0 GiB | 0.08 s / 0.1 GiB | 0.16 s / 0.1 GiB |
| sf-bind | 0.47 s / 0.0 GiB | 0.44 s / 0.0 GiB | 0.58 s / 0.2 GiB | 1.38 s / 1.0 GiB | 4.50 s / 4.6 GiB |
| sf-hir-lower | 0.05 s / 0.0 GiB | 0.04 s / 0.0 GiB | 0.05 s / 0.0 GiB | 0.09 s / 0.1 GiB | 0.21 s / 0.2 GiB |
| sf-hir-verify | 0.36 s / 0.1 GiB | 0.32 s / 0.1 GiB | 0.41 s / 0.2 GiB | 0.83 s / 1.0 GiB | 1.54 s / 2.9 GiB |
| sf-mir-lower | 0.08 s / 0.0 GiB | 0.09 s / 0.0 GiB | 0.17 s / 0.1 GiB | 0.54 s / 0.4 GiB | 1.39 s / 1.4 GiB |
| sf-mir-instantiate | 0.64 s / 0.2 GiB | 0.69 s / 0.3 GiB | 1.52 s / 1.4 GiB | 6.08 s / 9.2 GiB | 26.78 s / 43.3 GiB |
| sf-mir-specialize | 0.11 s / 0.1 GiB | 0.13 s / 0.1 GiB | 0.47 s / 0.7 GiB | 2.49 s / 3.9 GiB | 8.20 s / 16.8 GiB |
| sf-mir-primitive | 0.10 s / 0.1 GiB | 0.13 s / 0.1 GiB | 0.46 s / 0.7 GiB | 2.16 s / 3.9 GiB | 9.58 s / 16.8 GiB |
| sf-mir-codegen-ready | 0.08 s / 0.1 GiB | 0.12 s / 0.1 GiB | 0.38 s / 0.6 GiB | 1.97 s / 3.7 GiB | 9.26 s / 16.4 GiB |
| llvm-emit | 0.84 s / 0.0 GiB | 0.34 s / 0.0 GiB | 1.14 s / 0.1 GiB | 3.87 s / 0.3 GiB | 9.97 s / 0.7 GiB |
| source-free-abi-plan | 0.08 s / 0.0 GiB | 0.08 s / 0.0 GiB | 0.08 s / 0.0 GiB | 0.10 s / 0.0 GiB | 0.14 s / 0.1 GiB |
| render-hir | 0.02 s / 0.0 GiB | 0.07 s / 0.0 GiB | 0.28 s / 0.2 GiB | 1.07 s / 0.7 GiB | 2.66 s / 1.7 GiB |
| render-mir | 0.08 s / 0.0 GiB | 0.15 s / 0.1 GiB | 0.58 s / 0.4 GiB | 2.27 s / 1.6 GiB | 5.68 s / 3.9 GiB |

Growth exponents (time ∝ lines^k between neighbouring sizes, warm):

| Phase | 1k→5k | 5k→20k | 20k→50k |
| --- | --- | --- | --- |
| Buk build | 0.33 | 0.79 | 1.30 |
| Buk root | 0.37 | 0.85 | 1.40 |
| Buk bind | 0.17 | 0.62 | 1.28 |
| Buk hir | 0.14 | 0.50 | 0.70 |
| Buk mir | 0.59 | 1.04 | 1.58 |
| Buk codegen | 0.66 | 0.85 | 1.02 |
| Buk render | 0.85 | 0.97 | 1.00 |
| cargo cold | 0.22 | 0.50 | 0.77 |
| cargo edit | 0.06 | 0.19 | 0.48 |
| cargo check-cold | 0.24 | 0.61 | 0.73 |

## 5. Super-linear phases and their owners

The sampled stacks below are from the WARM-BUILD-001 candidate, which is
functionally the measured main. Each row buckets the busiest thread's samples
by the first matching owner (seconds, share of the traced build). Tracing and
load inflate the traced builds: the 20k-line trace ran 32.3 s against 25.0 s
untraced (29%), and the 50k-line trace ran 163.6 s against 83.1 s (97%; it
also ran while another `scale` run shared the machine, and gc-verbose
allocation events grow with allocation). The seconds in the table are
traced seconds. The costs quoted in sections 5.1–5.3 are normalised as the
owner's share of the traced build times the untraced median. Growth exponents come from those normalised seconds or from untraced
spans:

| Owner | pre-WARM-BUILD 5k | WARM-BUILD 5k | pre-WARM-BUILD 20k | WARM-BUILD 20k | WARM-BUILD 50k |
| --- | --- | --- | --- | --- | --- |
| render: HIR/MIR text dumps (NativeBuild render-hir/render-mir) | 0.9 s (5%) | 1.1 s (11%) | 3.7 s (4%) | 4.2 s (13%) | 11.9 s (7%) |
| imports: Std bundle admission (prepareConsumerImports) | 3.4 s (19%) | 1.2 s (12%) | 3.7 s (4%) | 1.4 s (4%) | 3.4 s (2%) |
| MIR verify: boundary exports (MirBorrow.verifyBoundaryExports) | 0.6 s (3%) | 0.5 s (5%) | 8.2 s (10%) | 5.3 s (17%) | 54.8 s (34%) |
| MIR verify: boundary loans/borrow solve (MirBorrow.verifyBoundaryLoans) | 2.9 s (16%) | 0.9 s (8%) | 32.5 s (39%) | 2.7 s (8%) | 11.8 s (7%) |
| MIR verify: flow facts (MirFlowVerification.functionFacts) | 1.4 s (8%) | 0.2 s (2%) | 9.6 s (12%) | 0.6 s (2%) | 3.6 s (2%) |
| MIR verify: contracts metadata (MirContracts.invalidSourceMetadata) | 0.4 s (2%) | 0.3 s (3%) | 2.3 s (3%) | 1.4 s (4%) | 5.9 s (4%) |
| MIR verify: other per-function (MirFlowVerification.verifyFunction) | 1.5 s (9%) | 0.9 s (9%) | 6.2 s (8%) | 2.7 s (9%) | 12.6 s (8%) |
| MIR verify: program-level (MirVerification.verifyUnchecked) | 1.1 s (6%) | 0.8 s (8%) | 3.7 s (4%) | 2.7 s (8%) | 15.4 s (9%) |
| MIR transforms (instantiate/specialize/primitive/codegen-ready) | 1.0 s (6%) | 0.5 s (5%) | 2.6 s (3%) | 1.9 s (6%) | 12.4 s (8%) |
| LLVM emit (Backend) | 1.8 s (10%) | 1.8 s (17%) | 5.4 s (6%) | 5.1 s (16%) | 14.0 s (9%) |
| HIR relations (HirRelations.inferProgram) | 0.0 s (0%) | 0.0 s (0%) | 0.1 s (0%) | 0.1 s (0%) | 0.1 s (0%) |
| HIR verify | 0.6 s (3%) | 0.5 s (4%) | 1.1 s (1%) | 1.1 s (3%) | 4.3 s (3%) |
| HIR lower | 0.1 s (0%) | 0.1 s (1%) | 0.1 s (0%) | 0.1 s (0%) | 0.5 s (0%) |
| bind: conformance candidates (ConformanceBinding.methodCandidates) | 0.0 s (0%) | 0.0 s (0%) | 0.3 s (0%) | 0.2 s (1%) | 1.2 s (1%) |
| bind: other | 0.9 s (5%) | 0.6 s (6%) | 2.1 s (3%) | 1.6 s (5%) | 9.3 s (6%) |
| parse | 0.1 s (1%) | 0.1 s (1%) | 0.3 s (0%) | 0.3 s (1%) | 0.8 s (0%) |
| link and run (ChildProcess) | 0.3 s (2%) | 0.3 s (3%) | 0.4 s (1%) | 0.3 s (1%) | 0.6 s (0%) |
| library cache (deps) | 0.2 s (1%) | 0.2 s (2%) | 0.2 s (0%) | 0.2 s (1%) | 0.3 s (0%) |
| session load | 0.2 s (1%) | 0.2 s (2%) | 0.2 s (0%) | 0.2 s (1%) | 0.3 s (0%) |
| other (JIT, runtime, startup, unattributed) | 0.1 s (1%) | 0.1 s (1%) | 0.2 s (0%) | 0.2 s (1%) | 0.4 s (0%) |
| total traced | 17.5 s | 10.3 s | 82.8 s | 32.3 s | 163.6 s |

### 5.1 `MirBorrow.verifyBoundaryExports`: whole-program maps rebuilt per function (quadratic)

- **Cost** (share of the traced build times the untraced median). About 0.4 s
  at 5k lines (4.9%), 4.1 s at 20k (16.4%) and 28 s at 50k (33.5%): a third of
  the 50k build. That grows as about n^1.7 between 5k and 20k and n^2.1
  between 20k and 50k.
- **Where.** Within it, 91% of the time is F# `Map` construction
  (`MapTreeModule.mk`, `add`, `collapseLHS`). The stacks lead to
  `verifyBoundaryExports`'s own `fieldNames` and `caseDefinitions` maps
  (`MirBorrow.fs`, `verifyBoundaryExports`). Each is built from
  `typeDefinitions |> Map.values` over every type of the program, once per
  verified function, and each function is verified five times per build (the
  verifications that remain after WB3).
- **Why it is quadratic.** It is the same shape WARM-BUILD-001 fixed for the
  boundary-loan reachability (per-function whole-program facts). Here the facts
  are field names and case definitions.
- **Fix.** Build both maps once per verified program (or per
  `typeDefinitions` identity) and pass them in. (`locationOf`, a linear scan of
  the point table, runs only when a violation is reported, so it is not on the
  hot path of a valid build.)

### 5.2 Program-level MIR verification and the MIR transforms (about n^1.4–1.6)

- **Cost** (normalised as above). The program-level verifier
  (`MirVerification.verifyUncheckedWithWork` outside the per-function checks)
  takes about 7.8 s at 50k lines against 2.1 s at 20k (n^1.4). The MIR
  transforms take about 6.3 s against 1.5 s (n^1.6).
- **Where.** The leaves are again persistent-map and set construction:
  - `SemanticTypeGraph.reverseGraph`, reached from `MirFacts.borrowReachableTypes`
    and `typesReachingWithWork` in the transforms and in
    `MirRelationInference.inferWithWork`;
  - `MirContracts.invalidSourceMetadata`;
  - `MirFlowVerification.members`;
  - `MirCleanupVerification.borrowedLocals`.
- **Why.** WARM-BUILD-001 made the boundary-loan catalogs lazy and shared
  within one verification, but the reachability graph is still rebuilt in each
  of the five verifications and in the transforms. Its per-call cost grows
  with the number of types times the number of callers.
- **Fix.** One type-graph and reachability product per MIR program, shared by
  the transforms and every verification. VERIFY-CONSOLIDATE-001 then keeps the
  five verifications but has them check a loan certificate instead of
  re-solving borrows.

### 5.3 Binding (about n^1.3)

- **Cost.** 1.4 s at 20k lines and 4.5 s at 50k (4.6 GiB allocated).
- **Where.** `ModuleScope.view` and `ModuleScope.select`,
  `ConformanceBinding.methodCandidates` and
  `DeclarationCompletion.findOwnedFunctionCandidates` and `memberCandidates`.
  `HashSet` resizes and lazy `seq` generators dominate the leaves.
- **Why.** Member and conformance candidates are gathered by scanning every
  visible declaration. The candidate set per call site grows with the program
  (every module conforms to the same interface).
- **Fix.** Index conformances by (interface, head type) and members by
  (owner, name) once per module scope.

### 5.4 Linear but large

- **LLVM emission.** 3.9 s at 20k lines and 10.0 s at 50k.
  - 81% of it is `LLVMTargetMachineRef.TryEmitToFile` (instruction selection
    and object emission) of one module.
  - `LLVMModuleRef.PrintToString` costs another 1 s at 50k. Every emission prints the
    module twice (raw and optimized, `LlvmModule.fs`), and only `emit llvm`
    and `measure` read the text.
  - Emission is serial: one LLVM module and a process-wide gate
    (QUERY-DRIVER-001 names `nativeEmissionGate`).
- **The HIR and MIR text dumps.**
  - Every build renders both, and only `bukc emit hir|mir` reads them.
  - The owner is `NativeBuild.buildRootMeasured` (the `render-hir` and
    `render-mir` spans). It fills `BuildArtifact.HirText` and `MirText`, whose
    only consumers are `SemanticOperations.fs:1095` and `SemanticOperations.fs:1098`.
  - Cost: 0.9 s at 5k lines, 3.3 s at 20k, 8.4 s at 50k.
  - The dumps also pay reflection: F# union `ToString` through `MdConstant.GetValue`
    and `getUnionTypeTagNameMap` under `HirBinaryOperator.ToString`,
    `Pipeline.terminator` and `Pipeline.blocks`.
- **Structural fingerprints.** `StructuralFingerprint.classify` pays the same
  union-reflection cost.
- **Imports.** The root's Std import (`sf-import-prepare`) is a fixed 0.9–1.1 s
  after WARM-BUILD-001 (3.0–3.5 s before it). WARM-BUILD-002 owns the
  remaining public-index re-verification inside capsule verification.
- **The fixed floor.**
  - A warm 1k-line build takes 4.9 s (bsum 5.1 s): process start, JIT, session load,
    imports, link and the program run.
  - WARM-BUILD-001 measured about 3.5 s of JIT in a warm build.
  - Tiered compilation shows up as a cold build whose root compile is *faster*
    than the warm build's at 1k–20k lines, by 2.7–3.9 s in every round, because
    the cold build's dependency compilation has already JIT-compiled (and
    promoted) the shared compiler code. At 50k lines the difference is within
    the noise.
  - R2R-BUILD-001 owns ReadyToRun, and the runtime settings go with it.

### 5.5 Allocation sources

Managed allocation grows faster than time: about 1.7 GiB for a 1k-line warm
build and 110 GiB at 50k lines (2.3 MiB per source line).
- **By phase:** the four MIR stages allocate 93 GiB of the 110 GiB at 50k. The
  instantiate stage alone allocates 43 GiB, because it verifies twice and
  runs the reachability product.
- **By leaf:** the dominant allocating leaves in every trace are F# persistent
  `Map` and `Set` node construction (`MapTreeModule.mk`, `SetTreeModule.mk`,
  `add`, `collapseLHS`), mostly under the per-function whole-program maps above.
  Next come list cons and enumerators in `List.map` over function lists, and
  the text dumps' string building.
- Peak working set stays near 1 GB at 50k lines: the garbage is short-lived.
  The allocation rate is a CPU cost (GC and cache misses), not a memory limit
  yet.

## 6. Ranked structural fixes

The estimates are for a warm build of the 20k- and 50k-line programs on the
measured main. They are cumulative in rank order: each estimate assumes the
fixes ranked above it. They are engineering estimates from the phase splits
and the normalised traces, not measurements.

| Rank | Fix | Owner and route | 20k warm (25.0 s) | 50k warm (83.1 s) | Growth |
| --- | --- | --- | --- | --- | --- |
| 1 | Build `verifyBoundaryExports`' `fieldNames`/`caseDefinitions` once per verified program, not per function | `MirBorrow.verifyBoundaryExports`; WARM-BUILD-002 (scope item 3) | −3 to −4 s | −22 to −26 s | removes the steepest quadratic term (n^2.1 between 20k and 50k) |
| 2 | Check a loan certificate in each of the five remaining MIR verifications instead of re-solving borrows (`verifyBoundaryLoans` and its solver) | `MirAdmission.verifyWithWork` (five verifications since WB3), `MirBorrow`; VERIFY-CONSOLIDATE-001 | −1.5 to −2 s | −4 to −5 s | cuts the borrow re-solve (the boundary-loan bucket without exports: 7–8% of the traced build, about 2.1 s at 20k and 6 s at 50k normalised) to a check |
| 3 | One type-graph and reachability product per MIR program, shared by the transforms, `MirRelationInference` and the verifier | `SemanticTypeGraph.reverseGraph`, `MirFacts.borrowReachableTypes`, `MirRelationInference.inferWithWork`; WARM-BUILD-002 (scope item 3) | −1 to −2 s | −4 to −7 s | n^1.4–1.6 → linear |
| 4 | Render the HIR/MIR text dumps only for `bukc emit`, and print the LLVM module text only for `emit llvm` and `measure` | `NativeBuild.buildRootMeasured` (render-hir, render-mir) → `BuildArtifact.HirText`/`MirText`, read only at `SemanticOperations.fs:1095/1098`; `LlvmModule.fs` `PrintToString` (twice per emission); WARM-BUILD-002 (scope item 3) | −3.3 s (−13%) | −8.4 s, plus about −1 s of LLVM printing (−11%) | linear; near-trivial |
| 5 | Replace union `ToString` by reflection (`MdConstant.GetValue`, `getUnionTypeTagNameMap`) in `StructuralFingerprint.classify` and the printers with generated tag names | `Buk.Base.StructuralFingerprint`; WARM-BUILD-002 (it already owns the `RuntimePlan` identity strings) | −0.3 s | −1 s | linear |
| 6 | Parallel LLVM codegen units with thread-local contexts; remove the process-wide `nativeEmissionGate` | `Buk.Backend.Llvm.LlvmModule`; QUERY-DRIVER-001 | −2.5 to −3 s | −7 to −8 s (8 units) | linear → linear/cores |
| 7 | Index conformance and member candidates by (interface, head) and (owner, name) per module scope | `ConformanceBinding.methodCandidates`, `DeclarationCompletion.findOwnedFunctionCandidates`/`memberCandidates`, `ModuleScope.view`; WARM-BUILD-002 (scope item 3) | −0.5 s | −3 s | n^1.3 → linear |
| 8 | Arrays and dictionaries instead of persistent `Map`/`Set` building in per-function verification and flow facts (the WARM-BUILD-001 hot-path rules) | `MirFlowVerification.functionFacts`/`members`, `MirContracts.invalidSourceMetadata`, `MirCleanupVerification.borrowedLocals`; WARM-BUILD-002 (scope item 3) | −1 to −2 s | −3 to −5 s | cuts much of the 110 GiB; less GC and cache pressure |
| 9 | Parallel per-function MIR transforms and verification (the work is per function after 1–3) | MIR pipeline; QUERY-DRIVER-001 | ×3–6 on the remaining MIR | ×3–6 on the remaining MIR | linear/cores |
| 10 | The fixed floor: ReadyToRun or tiering for bukc, and the Std import's public-index re-verification | R2R-BUILD-001 (JIT, about 3.5 s per WARM-BUILD-001); WARM-BUILD-002 (capsule/public-index re-verification, about 12% of warm bsum) | −2 to −3 s | −2 to −3 s | constant; decides CB5 |
| 11 | Module-granular incremental rebuild: per-module and per-function queries with cutoff | QUERY-DRIVER-001 | edit: 24 s → about 1–2 s | edit: 81 s → about 1–3 s | makes edits independent of program size |

Applied together, items 1–8 project to about 10–12 s at 20k lines and
about 20–25 s at 50k lines (about 10× cargo). Items 9–11 then bring the full
build toward the 2× budget, and the edit toward the 1 s budget. These are
estimates to verify with `scale`, not measurements.

**Routing.** Until the owner rules on a consolidated optimization slice (on hold
until after wave 3), WARM-BUILD-002 is the queued owner of ranks 1, 3, 4, 5, 7
and 8, under its scope item 3. Its spec now points at this list.

WARM-BUILD-002 already owns three items:
- public-index re-verification inside capsule verification (about 12% of a
  warm bsum build);
- the re-planned codegen unit;
- reflection-built identity strings in `RuntimePlan`.

They are listed there, not duplicated here. If the owner files a
consolidated optimization slice, it would take over WARM-BUILD-002 and this
list.

## 7. Gap to Rust and the proposed budgets

| ID | Budget | Target | Today (2fff2b0e) |
| --- | --- | --- | --- |
| CB1 | Linear scaling | growth exponent at most 1.1 for every phase between 20k and 50k lines, measured on process CPU time, the minimum of five rounds, on an otherwise idle machine | wall-clock medians: build 1.30, MIR 1.58, bind 1.28 (per-round exponents 0.97–1.56 on the shared machine) |
| CB2 | Full debug build | warm `bukc build` at most 2× `cargo build` (cold target) at 5k–50k lines; long-term 1× | 16×, 24×, 39× |
| CB3 | One-module edit | at most 1 s at 20k lines, and at most 2× cargo's edit rebuild | 23.8 s (47×) |
| CB4 | Check | a check-only mode (no LLVM) at most 2× `cargo check` | no check mode |
| CB5 | Fixed floor | warm build of a 1k-line program under 1 s | 4.9 s |
| CB6 | Memory | peak working set under 1 GB and managed allocation under 200 KiB per line at 50k lines | 0.97 GB; 2.3 MiB per line |
| CB7 | Std closure | first-ever (cold-cache) bsum build under 5 s | 8.9 s (Std 6.9 s) |

The owner's ruling decides which of these become NIGHTLY-001 trend gates
(regressions flagged) and which become the acceptance of the owning
optimization work: WARM-BUILD-002, or a consolidated optimization slice if the
owner files one.

## 8. History: before WARM-BUILD-001 (`ba14ef64`)

Medians of two interleaved rounds of the same corpus, compiler-reported wall
times (the third round was stopped when WARM-BUILD-001 landed):

| Program | Cold | Warm | Edit | MIR (warm) | Allocated (warm) |
| --- | --- | --- | --- | --- | --- |
| bsum | 19.8 s | 9.6 s | 9.2 s | 2.8 s | 3.7 GiB |
| 1k | 20.2 s | 10.0 s | 10.5 s | 3.4 s | 4.3 GiB |
| 5k | 27.1 s | 17.6 s | 17.8 s | 8.7 s | 13.5 GiB |
| 20k | 75.7 s | 71.6 s | 85.1 s | 54.1 s | 97.2 GiB |
| 50k | 416 s | 490 s ± (419 s and 560 s) | 425 s (one round) | 451 s | 555 GiB |

In the pre-WARM-BUILD traces, 39% of the 20k build (32.5 s) was
`MirBorrow.verifyBoundaryLoans` rebuilding whole-program type reachability per
function (`SemanticTypeGraph.reverseGraph` under `borrowReachableTypes` and
`MirFacts.callableCallRelationsFor`). That was routed to WARM-BUILD-001 and
fixed there. It is the main reason the 20k build fell from 72 s to 25 s.

## 9. Findings outside performance

- **A valid program the compiler rejects with an internal error.** A generic
  `requires T: Copy` that copies a `T` out of a `Span[T]` in a `for` loop fails
  HIR verification (`HIR054 invalid Copy read through View`). It is filed as
  [COPY-BOUND-VIEW-READ-001](../slices/COPY-BOUND-VIEW-READ-001.md), at the
  head of lane G. The generator avoids the pattern: its span loops are
  non-generic and call the generic `Larger` per element.
- **A literal does not take its type from a generic sibling argument.**
  `Largest(values.AsSpan(), 0)` with `values: List[i64]` infers `T = i32` from
  the literal and reports SEM019. A typed `let` works around it. This note
  first called it the defaulting rule working as specified. It is not: local
  inference lets any argument anchor the literal before the default batch, and
  the compiler does so for a typed local but not for a call result or a
  `[T; N]` shape. The owner confirmed the rule as LA1 (2026-09-26), and
  [INFER-CALL-ANCHOR-001](../slices/INFER-CALL-ANCHOR-001.md) (lane G) owns
  the fix.
- **Span indexing.** `values[0]` on a generic `Span[T]` parameter is SEM079
  ("bracket suffix is neither a generic application nor an index"), so the
  generator iterates instead. The owner ruled on 26 September 2026 (SX1) that
  a `Span[T]` element is indexable for reading;
  [VIEW-WRITE-001](../slices/VIEW-WRITE-001.md) (in MEMORY-SAFETY-003) owns the
  read together with the `MutableSpan[T]` index write.
- **Every edit rebuilds the whole root package.** A one-module edit costs a
  full warm build (the edit cells equal the warm cells). Module-granular reuse
  is QUERY-DRIVER-001.
- **The grant covers the graph's sources.** Every source edit invalidates the
  resolved-authority grant, and a build without it stops at PRJ032. The
  measurement re-grants outside the timed build. For users this is
  GRANT-SCOPE-001 (decision F3).

## 10. Reproducing the measurements

From a worktree at the measured commit:

```powershell
pwsh ./tools/buk.ps1 build
pwsh ./tools/buk.ps1 grants
pwsh ./tools/buk.ps1 scale -Repeat 3 -Output .buk/scale/<run>   # results.json + summary.txt
pwsh ./tools/buk.ps1 scale -Sizes 1000,5000 -Repeat 1 -SkipRust  # a quick subset
```

A single generated program, and a sampled trace of one warm build:

```powershell
pwsh ./tools/generate-scale.ps1 -Lines 20000 -Language buk -Seed 1 -OutputDirectory .buk/scale/g20k -StdRoot lib
# grant as PRJ032 names it, then, with BUK_CACHE_DIR and BUK_CACHE_KEY_DIR set to a warm private cache:
dotnet-trace collect --profile dotnet-sampled-thread-time,gc-verbose -o <trace>.nettrace -- `
    <worktree>/src/Buk.Compiler/bin/Release/net10.0/win-x64/bukc.exe measure native .buk/scale/g20k/buk.toml --out <sample>.json --build-out <dir>
dotnet-trace convert <trace>.nettrace --format speedscope
```

The data behind this assessment is kept outside the repository, in
`C:\Users\k3nig\buk-wt\perf-data\compile-scale-001\` on the development machine
(about 2.2 GB):
- the `scale` run on 2fff2b0e (`scale-final-2fff2b0e`, with the generated
  programs);
- the run on the WARM-BUILD-001 candidate;
- the pre-WARM-BUILD samples;
- the `.nettrace` and speedscope traces;
- the dump-based stack samples;
- the aggregation scripts (`ss.py` for self and inclusive time, `buckets.py`
  for the owner buckets, `within.py` for the drill-down, and `tables.py` and
  `alloc.py` for this document's tables).
