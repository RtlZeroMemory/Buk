# COMPILE-SCALE-001: compile-time scaling benchmark, baseline and budgets against Rust

| Field | Value |
| --- | --- |
| Lane | C (compiler front end and speed) |
| Minimum review tier | C (all of `tools/`) |
| Depends on | COMPILER-CACHE-001 (landed; the persistent dependency cache the warm cells use); measured after WARM-BUILD-001 (landed) |
| Unblocks | NIGHTLY-001 (adopts `scale` as its compile-time corpus); WARM-BUILD-002, VERIFY-CONSOLIDATE-001 and QUERY-DRIVER-001 (the ranked fixes, measured against the budgets) |
| Decisions | CS1–CS3 (this slice); OG1, P2, PC2 (scratch caches) |
| Profile | stdlib-core (a behaviour-neutral compiler change and an F# test) |
| Status | landed |

## Goal

Measure how Buk's compile time grows with program size and put it next to Rust
on equivalent programs, so the owner's direction ("imagine a program much
larger than bsum, thousands of lines ... we can't have compile times much worse
than Rust") becomes numbers, curves and budgets.

## Why now

bsum is 732 lines over a Std closure of about 5k lines (nine packages). It builds in about 18 s
cold and about 9 s warm, and its own root compile manages about 300 lines/s.
Nothing measured how that grows. WARM-BUILD-001 attacks the bsum floor. This
slice supplies the scaling curve, the gap to Rust and the ranked structural
fixes, and it names super-linear hotspots for WARM-BUILD-001 while that slice is
still running.

## Scope

1. **Program generator** (`tools/generate-scale.ps1`). A pure, seed-driven
   generator of equivalent Buk and Rust programs of a requested size (1k, 5k,
   20k and 50k lines by default). The programs use only syntax that compiles
   today:
   - many modules with imports and cross-module calls;
   - structs, unions and enums, with `match` on enum, union and integer literal
     patterns;
   - an interface declared in one module and conformed to in every other, with
     generics under interface bounds (`requires T: Metric`, `requires T: Ord + Copy`);
   - `change` borrows, and spans over List storage;
   - typed failures with `catch`;
   - loops, Std text predicates, and Display formatting.

   A model evaluator in the generator computes each program's output, so every
   build must run and print the model's total (exit 42). The same holds after
   the one-module edit.
2. **Rust comparison.** The same generator emits the equivalent Cargo crate.
   The measurement runs `cargo build` (debug; cold, no-op and after a
   one-module edit) and `cargo check` (cold and after the edit). Cargo's child
   gets the newest complete MSVC toolset and Windows SDK, found with vswhere
   (process-local), because on this machine the newest Visual Studio has no x64
   libraries.
3. **Harness command** `pwsh ./tools/buk.ps1 scale [-Sizes …] [-Repeat 3]
   [-Seed 1] [-Output <dir>] [-SkipRust] [-SkipBsum]`, driving
   `tools/compile-scale.ps1`:
   - It measures bsum (a copy; tracked files are never edited) and the
     generated programs.
   - Each Buk program is measured cold (an empty private cache), warm (the same
     cache, no change) and after a one-module edit.
   - Measurements run in interleaved rounds.
   - Caches and Cargo targets live in a private temporary directory
     (BUK_CACHE_DIR and BUK_CACHE_KEY_DIR), never the user's cache.
   - It writes `results.json` (`buk.compile-scale.v1`: every sample and the
     per-cell medians) and a readable table.
   - Per cell it reports wall time, managed allocations, peak working set and
     the per-phase split. The phases are imports, parse and bind, HIR, MIR with
     verification, projection, LLVM codegen and link.
4. **Phase spans.** `compileSourceFreeModules` gets behaviour-neutral
   `QueryExecutor.Measure` spans (`sf-import-prepare`, `sf-parse`, `sf-bind`,
   `sf-hir-lower`, `sf-hir-verify`, `sf-mir-lower`, `sf-mir-instantiate`,
   `sf-mir-specialize`, `sf-mir-primitive`, `sf-mir-codegen-ready`,
   `sf-projection`). They cost one closure call when measurement is off, and
   the object bytes are unchanged.
5. **Baseline report**
   [`roadmap/assessments/compile-scale-2026-09-26.md`](../assessments/compile-scale-2026-09-26.md):
   the curves per phase, the super-linear phases with their owners (from sampled
   stacks), the gap to Rust per size, and the ranked structural fixes.
6. **Budgets** (below), proposed for the owner's ruling.

## Out of scope

Compiler optimization. Hotspots found here go to WARM-BUILD-001 or a follow-up
optimization slice. The only compiler change is the phase spans. Out of scope
too: nightly scheduling (NIGHTLY-001) and a `bukc check` measurement (Buk has no
check-only mode that skips codegen).

## Acceptance

| Case | Expected |
| --- | --- |
| The generator at one size, seed and language, twice | byte-identical programs, LF only (harness self-test `Test-ScaleGenerator`) |
| The Buk and Rust programs of one seed | the same model output, before and after the edit (self-test) |
| Every generated Buk and Rust program in `scale` | builds, runs, exit 42 and the model's stdout; after the edit, the edited model's stdout |
| `measure native` on a two-module package | each sf-* span once, exit 42, object bytes equal to a plain `build` (`CompilerCliTests`) |
| `scale` with the default sizes, three rounds | `results.json` and the table; the numbers are in the assessment |

## Documents and ledgers to update

- `compiler/incremental-compilation.md` (the scaling corpus and its budgets);
- `development/decision-log.md` (CS1–CS3);
- the lane C row;
- the assessment;
- `roadmap/slices/COPY-BOUND-VIEW-READ-001.md` (a bug found while generating;
  lane G head).

## Follow-up: proposed budgets (for the owner's ruling)

Measured on the generated corpus (`scale`, seed 1) on the development machine,
medians of three interleaved rounds. "Warm" means the Std closure comes from the
persistent cache. That is the fair comparison with `cargo build`, which never
compiles Rust's prebuilt std. See the assessment for the numbers each target
starts from.

| ID | Budget | Target | Today (2fff2b0e) |
| --- | --- | --- | --- |
| CB1 | Linear scaling | growth exponent at most 1.1 for every phase between 20k and 50k lines, measured on process CPU time, the minimum of five rounds, on an otherwise idle machine | wall-clock medians: build 1.30, MIR 1.58, bind 1.28 |
| CB2 | Full debug build | warm `bukc build` at most 2× `cargo build` (debug, cold target) on the equivalent program at 5k–50k lines; long-term 1× | 16×, 24×, 39× |
| CB3 | One-module edit | a one-module body edit in the 20k-line program rebuilds in at most 1 s wall, and at most 2× cargo's rebuild after the same edit | 23.8 s (47×) |
| CB4 | Check | a check-only mode (no LLVM) at most 2× `cargo check` | no check mode |
| CB5 | Fixed floor | a warm build of the 1k-line program under 1 s (process start, Std import and link included) | 4.9 s |
| CB6 | Memory | peak working set under 1 GB and managed allocation under 200 KiB per source line at 50k lines | 0.97 GB; 2.3 MiB per line |
| CB7 | Std closure | a first-ever (cold-cache) bsum build under 5 s | 8.9 s |

The owner's ruling decides which become NIGHTLY-001 trend gates (regressions
flagged, not publication gates) and which become the acceptance of the owning
optimization work: WARM-BUILD-002, or a consolidated optimization slice if the
owner files one. Ordinary unit tests do not assert fragile wall-clock
performance (incremental compilation).

## Follow-up: ranked structural fixes

The assessment's section 6 ranks eleven fixes with estimated gains. It is the
input for a consolidated optimization slice, which the owner will decide on
after wave 3. Until then WARM-BUILD-002 (scope item 3) owns ranks 1, 3, 4, 5, 7
and 8, and the others name their queued slices:
1. per-program `verifyBoundaryExports` maps;
2. loan certificates in the five remaining MIR verifications (VERIFY-CONSOLIDATE-001);
3. one type-reachability product per MIR program;
4. lazy HIR/MIR/LLVM text dumps;
5. reflection-free union names;
6. parallel LLVM codegen units (QUERY-DRIVER-001);
7. binding candidate indexes;
8. arrays instead of persistent maps in per-function verification;
9. parallel per-function MIR (QUERY-DRIVER-001);
10. the fixed floor (R2R-BUILD-001, WARM-BUILD-002);
11. module-granular incremental rebuild (QUERY-DRIVER-001).
