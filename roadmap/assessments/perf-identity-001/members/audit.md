# PERF-IDENTITY-001 member AUDIT: completion matrix

Member AUDIT of the Sprint 4 integration wave (T4.1: (a) the leak audit, (b) the
incremental parity comparator). Branch `slice/perf-identity-001-audit`, base
`68061041`. Tier C; review surface: identity audit completeness and the
comparator's oracle strength (R4, the after-M1 pre-review). Binding: packet
`audit.md`, rulings R0-R17 (R8 goldens, R10 counters, R11 work replay).

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`,
`killed`, `skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`,
`out-of-scope(<reason>, <owner>)`.

## Design note

### (a) Leak audit

- **Method.** A mechanical search of `src/` (every project) and the tests that pin
  raw IDs for dense or unstable values (typed dense IDs `FunctionId`, `TypeId`,
  `LocalId`, `BlockId`, `BodyId`, `CleanupId`, `FieldId`, `CaseId`, `InterfaceId`,
  `ConformanceId` and the MIR point/loan IDs; counters `.Count`, `Next*`, `incr`,
  ordinal `mutable`s, `mapi`/`indexed` indices; package-space offsets `.Start`,
  `Base`) reaching an output: symbol/COMDAT/global names, product/store/query keys,
  `.bki` bytes, diagnostic text, diagnostic selection, or output order (sorts,
  `distinct`, `Seq.sortBy string`, `compare`, `Map`/`Set` iteration over dense IDs).
  Every grep pattern is recorded with the table so a reviewer can rerun it.
- **Output.** `roadmap/assessments/perf-identity-001/leak-audit.md` (tracked, linked
  here): site (file, function), what leaks (kind → output), owner member and task,
  status. Sent to `main` as `IMPLEMENTED AUDIT T4.1a <commit>` when complete; the
  coordinator forwards new rows.
- **Beyond IDs: context isolation.** The audit also lists process-lifetime state
  that a request reads outside the injectable context (module-level caches), because
  the comparator's "fresh context" is only fresh if every cross-request product hangs
  off the context it creates. First row found while designing:
  `PackageCompilation.sessionFromLoaded` binds `LibraryCompilationMemo.shared` into
  every session's `consumerImports`, whatever memo the build entry is given
  (owner: DRIVER, one driver).

### (b) The comparator

- **Files (new, test-only).** `tests/Buk.Tests/IncrementalParity.fs` (helper module
  `IncrementalParity`, compiled before every test file that uses it, so later members
  call it from their own test files) and `tests/Buk.Tests/IncrementalParityTests.fs`
  (the pins). fsproj compile lines; one affinity rule
  `^tests/Buk\.Tests/IncrementalParity(Tests)?\.fs$` →
  `Category=IncrementalParity`, `Category=IncrementalParityScale`. Traits:
  `Slice=driver` (plan §10.5 uses it for the host tests), `Category=IncrementalParity`
  for every pin except the 50k program (`Category=IncrementalParityScale`).
- **Contexts.** A *context* is the set of process-lifetime products the host keeps
  between requests: today one `LibraryCompilationMemo` (`create`) plus a private
  persistent store (`BUK_CACHE_DIR` under the test root, `UserStore = true`, as a CLI
  or host request). `retained` is one context for every step of a script; `fresh` is a
  new memo and a new empty store directory per clean build. Both use one private key
  directory per pin (authority grants are DPAPI-signed beside the manifest; the key
  directory carries no products). The session is built from the context's memo
  (`CompilationHost.loadWorkspace` + `PackageCompilation.sessionFromSnapshot memo`),
  never from `LibraryCompilationMemo.shared` (see the audit row above), with the
  loader profile of `--profile baseline`, and the build is
  `NativeBuild.buildWithSessionMeasured memo { Inspect = false } session true out true`
  (the host's route with the memo injected; measured so request counters record).
- **Edit scripts.** `Edit = InsertBeforeFirstDeclaration of file * text` (offset from
  the parser: after the module header and imports, so no doc comment is detached) `|
  Replace of file * before * after` (exactly one occurrence, asserted) `| Write of
  file * text` (whole file, for the 50k generator's edit variants) `| Revert` (every
  touched file back to its original bytes). `Step = { Name; Edits; Regrant }`
  (`Regrant` re-issues the pin's authority grant after a Std edit, as the `scale` std
  workload does). A script is a step list run in order through the retained context.
- **Oracle, at every step (not only the final state).** After each step the retained
  context builds into one persistent output directory (as a host serving
  `build --out out` repeatedly), and a fresh context builds the same tree into a new
  directory. Compared, all exactly: outcome and exit code; diagnostics as the
  `buk.cli-diagnostics.v1` document (`Program.failureDocument`: IDs, stage, file,
  line/column, offsets, message, related, notes, in `Diagnostics.order`) and the human
  lines (`Program.failureLines`); the request's warning text; every output file by
  name and SHA-256 (objects, executables), `.bki` by its signature-free projection
  payload (`NativeOutputParity.payloadHash`, the Sprint 1-3 rule); the run of the
  executable where the pin runs (exit code, stdout, stderr; empty stdin or the pin's
  arguments); and the request work map (`QueryStatistics.RequestWork`: `mir-work`,
  `inference-work`, `verify-work` and every other charged limit; R11). The tree's
  first build in the retained context is itself a fresh build, so a later state equal
  to it (revert) compares against it instead of building a third time (clean results
  are cached per pin by the tree's content hash).
- **R10 hook.** Each step returns `StepReport = { Step; Retained: Observation; Clean:
  Observation; Queries: QueryExecutor option }` (the retained request's executor; None only
  when the build failed before its work existed). `IncrementalParity.counter name report`
  reads a request counter (`QueryExecutor.Counters()`, 0 when absent) and
  `IncrementalParity.calls name report` a phase's call count (`PhaseRecords`); owners add
  counters (`files-parsed`, `bodies-bound`, MIRQ's) and assert reuse in their own tests with
  their own scripts. `IncrementalParity.runWith` takes the retained observer, so a self-test
  can serve a stale observation.
- **Pins (`IncrementalParityTests`, a Theory row per pin, counted).**
  - bsum (`TrackedPackages.copy`: private `lib/` and package): insert into the first
    module file; a private body edit in `output.buk`; a private Std.Kernel body edit
    (`PlanPadding`, the `scale` std recipe) with regrant; revert. Runs on a fixed
    CSV input.
  - 20 corpus cases (materialized by `Corpus.writePackage`, run per their header):
    | Case | Why |
    | --- | --- |
    | `run/closure-environment/loop-closure-kept-across-iterations.buk` | closures (offset-named today) |
    | `run/closure-environment/async-loop-closure-across-await.buk` | closure across `await`, Std.Runtime |
    | `run/closure-environment/a35-await-taken-callable-local.buk` | async callable, generic `Serve[C]` instance |
    | `run/memory-safety/capture-demand-defer-nested-closure.buk` | closure nested in a defer (R7 nested names) |
    | `run/generics/copy-bound-defer-read.buk` | defer inside a generic instance |
    | `run/generics/copy-bound-closure-capture.buk` | closure in a generic instance |
    | `run/generics/default-generic-conformance-instantiations.buk` | several instances of default generic conformances, no deps |
    | `run/callable-env-drop/async-list-storage.buk` | async, callable environments, Std.Memory/Runtime |
    | `run/borrow-cleanup/published-generic/` | multi-module package, generic, Std.Kernel/Memory |
    | `run/modules-same-private-name/` | 4 modules with equal private names (name identity) |
    | `run/members-conformance-qualified-by-module/` | 4 modules, cross-module conformance |
    | `run/modules-cycle/` | 3 modules in an import cycle |
    | `run/modules-dependency-same-name/` | package and Std (Kernel, Platform, Runtime) declaring one name |
    | `check/modules-alias-beside-conformed-type/` | check mode, 3 modules |
    | `run/interpolation/expressions-and-escapes.buk` | Std consumer (formatting) |
    | `run/io-lines/crlf-split-across-reads.buk` | Std.IO consumer, stdin |
    | `fail/borrow-fix-g6c/use-owner-stored-outer.buk` | multi-error (SEM118/120/166) |
    | `fail/change-restore/mustdrop-restore-unmarked.buk` | multi-error with positions across functions |
    | `fail/let-patterns/tuple-at-end-of-file.buk` | six syntax errors (parse positions) |
    | `fail/modules-private-member/` | compile-fail package |
    Script per case: insert a comment line and a new private function before the first
    declaration of the package's first file (package-space order); a hand-written
    private body edit per case (listed in the test, `Replace` with an exact-once
    anchor, chosen to change MIR, not only text); revert.
  - T4.7 named scripts over a small inline three-module fixture (no Std), active only
    if they pass at base: an exported signature edit; a declaration that shadows an
    import; a constant value change; a generic body change consumed by an instance in
    another module; each followed by revert.
  - 50k (`Category=IncrementalParityScale`): `tools/generate-scale.ps1 -Lines 50000
    -Language buk -Seed 1 -Edits 1 -StdRoot <repo>/lib` in a child pwsh (the `scale`
    generator itself, never a copy); steps: insert before the first declaration of the
    first module; revert (review r1 F2: the identity-shifting edit, four builds). Every step
    meets `scale.json`'s expected exit and stdout.
  - A path library (review r1 F5): an application over a two-file library with a closure, a
    defer and an exported generic using a closure; insert before the first declaration of
    the library's first file, a generic body edit in its second file, revert; the library's
    `.bki` payload is compared at every step.
- **At base.** Every pin must pass; a failure is an existing reuse defect, reported
  with data (`BLOCKED`/`QUESTION`), never hidden or weakened.

### Contracts with other members

- **C1 (proposed, all members adding cross-request products: FRONT, DRIVER, FRONT2,
  MIRQ).** Every cross-request product introduced in this sprint hangs off the one
  injectable process-lifetime context the build entry receives (today
  `LibraryCompilationMemo.Memo`, the `libraries` argument), never a module-level
  singleton, so that `create` is a truly fresh context and the comparator's clean
  build is clean.
- **C2 (QUESTION, DRIVER).** The build entry exposes the request's `QueryExecutor` on
  every outcome; today `buildRootMeasured` returns it only with a success, so a
  failing step's work totals and counters are unobservable.
- **C3 (gives).** `IncrementalParity` API above; FRONT2/MIRQ add their scripts (per-fact
  scripts of §10.5 T4.7, `Instances` order R16) in their own test files.

### Pricing plan

- Wall per pin at base (DOTNET_PROCESSOR_COUNT=2, one test thread): the corpus Theory,
  bsum, the T4.7 fixture, and the 50k pin. The 50k pin must fit about 3 minutes of one
  test thread: at base a 50k build is about 27-29 s one-shot, so the script is at most
  four retained builds plus two clean builds; if it does not fit, the insert step moves
  to the smaller pins and the 50k script keeps the generator edit and revert (recorded).

### Risks

- Fresh context not fresh (singletons): C1 plus the audit's context rows.
- Failing steps without work totals: C2.
- Reusing one output directory may expose a stale output file: any difference is a
  finding, investigated, not masked.
- The Std compile in every fresh context dominates small pins (about one Std closure
  compile per clean build); the pin mix keeps 6 cases without Std deps.

## Matrix

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| A1 | T4.1(a) mechanical search of `src/` and raw-ID tests, patterns recorded | done | [leak-audit.md](../leak-audit.md) "Method" (patterns), commit `e92de69c` | read-only helper search verified by hand at the new rows (C3-C5, H1-H9, I1-I2) |
| A2 | T4.1(a) known WHERE list confirmed and re-anchored at `68061041` | done | leak-audit.md A1, A3, A20, B1, B2, B6, C1, C2, E1-E3, E5, G1, G4, G6 | `MemberDemand` ruled out (no dense ID or offset; "Ruled out") |
| A3 | T4.1(a) every leak has an owner member and task (table) | done | leak-audit.md tables A-I, owner column | *route?* rows (C4, D7, D17, F1-F3) await the coordinator's routing |
| A4 | T4.1(a) raw-ID tests: owner member per test | done | leak-audit.md G1-G8 | |
| A5 | T4.1(a) context-isolation rows | done | leak-audit.md I1-I3 | I1 routed to DRIVER (R30) |
| A6 | T4.1(a) table sent to `main` | done | `IMPLEMENTED AUDIT T4.1a e92de69c`; R35 rows added (H1-H9) | |
| B1 | T4.1(b) comparator engine: retained context, fresh clean context, per-step comparison | done | `tests/Buk.Tests/IncrementalParity.fs` `run`; 26/26 `Category=IncrementalParity` at `25b0bc1d` (TRX `bb3a061d…`, heavy slot, 5 min 58 s; first pass `f4e8d46e…` 255 s summed); one earlier rerun failed on `LNK006 … LLVM ERROR: out of memory` (machine, R70, infrastructure; TRX `32d08af5…`) | sessions from the context's memo (`sessionFromSnapshot`), never `LibraryCompilationMemo.shared` (I1) |
| B2 | Oracle: diagnostics (document and human lines), exit, warnings | done | `differences`; self-test "the comparator detects a stale retained result" (exit, diagnostic position) | |
| B3 | Oracle: objects, executables, `.bki` payloads | done | `NativeOutputParity.fileHashes`; self-test (files) | a failed step is observed by the outputs it changed: a failed build leaves the previous request's outputs in place (first run at base: signature-edit and shadowing-import steps differed only by those stale files) |
| B4 | Oracle: run of the executable (exit, stdout, stderr) | done | self-test (run); corpus pins assert their header (run exit, fail, check) on the initial build | |
| B5 | Oracle: request work map (R11) | done | `Work` = `QueryStatistics.RequestWork`, compared every step (R65 (a)); self-test (work) | the build route charges only `inference-work`: `CompilationHost.checkMirWork`/`checkVerifyWork` charge only aggregate sessions (`BoundAggregateWork`) |
| B6 | Oracle: request work map on failing steps | done | R29: `NativeBuild.buildRootMeasured` returns the request `QueryExecutor` with a failure; callers updated | |
| B6a | R65: bsum script in aggregate-work mode (mir-work, verify-work) | done (INT) | `BoundAggregateWork` is set only by `NumericPolicyService` (line 324); the build entry creates its work with `false` (`CompilationHost.compilationWorkMeasured`) and no test configuration reaches it without a src change **Final combined disposition:** The retained workspace is enabled in IncrementalParity.runWithMeasure, including runAggregate; the aggregate edit script passes on the combined tree, with exact nonzero mir/verify work and output equality ([integration record](../integration-record.md#17-final-integration-only-dispositions)). | R65: recorded; MIRQ adds the case in phase 2 |
| B7 | R10 hook: per-step counters | done | `StepReport.Queries`; `IncrementalParity.counter`, `IncrementalParity.calls` | owners add counters |
| B8 | Edit scripts (1) insert, (2) private body edit, (3) revert | done | every corpus pin and bsum | insertion offset from the parser's tokens (after the module header and imports) |
| B9 | Pin bsum (incl. Std.Kernel private edit) | done | bsum Fact passed (34.3 s) | regrant after the Std edit and the revert |
| B10 | Pins: 20 corpus cases, reasons listed | done | 20 Theory rows passed (TRX `f4e8d46e…`) | reasons beside each case in `IncrementalParityPins.corpus` |
| B11 | Pin 50k (`Category=IncrementalParityScale`), duration measured | done | review r1 F2 ruling: script [insert before the first declaration of the first module; revert], 4 builds; passed 1/1 in 1 min 47 s one test thread (heavy slot, `DOTNET_PROCESSOR_COUNT=2`; TRX `47ea4015…`) | history: [insert; generator edit; revert] 5 min 14 s (TRX `60de59b3…`); [generator edit; revert] 3 min 2 s (TRX `3f8d528b…`), both superseded; every step meets `scale.json` exit and stdout |
| B12 | T4.7 named scripts | done | 4 Theory rows passed: signature-edit, declaration-shadows-import, constant-value-change, generic-body-change | inline three-module fixture, no Std |
| B13 | Every script passes at base | done | 26/26 and 1/1 at `68061041` + comparator | no reuse defect found at base |
| B14 | Comparator self-tests (oracle strength) | done | "the comparator detects a stale retained result" (`differences`: files, run, work, exit, diagnostic position; R29: a failed observation has `Some` queries and `inference-work` > 0) and "run fails naming the step when a retained observation is stale" (`runWith` with a stale retained observer: throws naming `step limit-18`, `files:` and `run:`) | review r1 F1 |
| B15 | Fail pins fail for the header's reasons | done | the four fail pins assert the header's `expect-error` IDs (multiset) in the initial diagnostics document | review r1 F3 |
| B16 | Edited path-library pin (closure, defer, exported generic) | done | "an edited path library's incremental builds equal clean builds": insert into the library's first file, generic body edit, revert; `parity-lib.bki` payload compared each step | review r1 F5 |
| B17 | Review r1 fixes evidence | done | `Category=IncrementalParity` 28/28 (TRX `8a811010…`, 3 min); `Category=IncrementalParityScale` 1/1 (TRX `47ea4015…`) | F4: design note, file headers and the leak table routing (R60, R62, R66, R68, R71) corrected |
| T1 | New test files: traits, affinity rule, fsproj order | done | `Slice=driver`, `Category=IncrementalParity`/`IncrementalParityScale`; rule `^tests/Buk\.Tests/IncrementalParity(Tests)?\.fs$` | R31: INT adds the src rules |
| T2 | `Slice=architecture`, `PerfParity`, R29 caller classes, `check` | done | `Slice=architecture|Category=PerfParity|ImportFactsTests|LibraryArtifactCacheTests|LibraryCompilationMemoTests|LinkReceiptTests|EarlyCutoffTests`: 737/739 (TRX `e952e926…`); the 2 failures were R29 test fallout (a receipt test compared two Results carrying executors), fixed in `25b0bc1d`, class rerun 48/49 (TRX `a9d1943d…`) with the 49th an OutOfMemoryException (machine, R70), passed alone 1/1; `check` passed at `25b0bc1d` (architecture 33/33) | |
| K1 | KILL: none (spec) | n/a | | |
