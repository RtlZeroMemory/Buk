# PERF-PRODUCTS-001 member CLIENT: completion matrix

Member CLIENT of the Sprint 2 integration wave (T2.7(c)(d), T2.8, T2.9, HS6).
Branch `slice/perf-products-001-client`, base `9a180efa`. Spec:
[PERF-PRODUCTS-001](../../../slices/PERF-PRODUCTS-001.md); binding rulings:
[plan §10.3](../../../compiler-performance-plan.md#103-sprint-2-perf-products-001)
and the coordinator journal rulings R4, R5, R8, R10. Time numbers are
indicative: five writers share one 8-core machine (ruling R1).

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`,
`killed`, `skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`,
`out-of-scope(<reason>, <spec>)`.

## Design note (Phase A, written before any build)

### HS6 path-independent compiler builds

- Owner: `Directory.Build.props`. Add `PathMap` mapping the repository root
  (`$(MSBuildThisFileDirectory)`, normalized with a trailing separator) to a fixed
  root `/_/`. The SDK passes `PathMap` to fsc (`--pathmap`), which maps the PDB
  document paths and, to be proven, the PE CodeView PDB path and any source path
  string F# emits into IL (match-failure file names). `DeterministicSourcePaths`
  is not usable alone: it derives the map from `SourceRoot` items, which HS5
  removed with source control queries.
- Replace the HS5 comment "(and checkout path)" in `Directory.Build.props`;
  amend the path wording in `development/validation-policy.md` (S3 deterministic
  builds paragraph); add decision-log row HS6 (R4 text, "decided by the
  coordinator under the owner's delegation"); HS5 gains a cross-reference
  ("path dependence removed by HS6").
- Run-time source path reads: `git grep` for `__SOURCE_DIRECTORY__`,
  `__SOURCE_FILE__`, `CallerFilePath` under `src/` (none at `9a180efa`; re-run as
  evidence).
- Regression (fails before): `CompilerCliTests` gains "compiler assemblies embed
  no checkout path": for each of the 8 compiler assemblies the CodeView debug
  directory path and every portable-PDB document name start with `/_/` and do not
  contain the repository root.
- Evidence: two detached checkouts of the HS6 commit,
  `F:/Buk-worktrees/perf-s2-client-exp` and
  `F:/Buk-worktrees/perf-s2-client-exp-with-a-much-longer-checkout-path`;
  `build` and `build -UserCompiler` in each; compare MVIDs of the 8 assemblies,
  `CompilerBuildIdentity.value` (recomputed from MVIDs + deps.json hash by a
  throwaway script), IL bytes, R2R bytes. Worktrees removed afterwards.

### T2.7(c) client

- Price first (after GO): a throwaway F# console with `PublishAot=true` in the
  experiment worktree; locked restore from nuget.org only; machine has MSVC
  14.43 (VS 2022) and 14.51 (VS 18), vswhere, Windows SDK 10.0.26100, and
  `microsoft.dotnet.ilcompiler`/`runtime.win-x64.microsoft.dotnet.ilcompiler`
  10.0.12 in the NuGet cache. Questions the price answers: which ILCompiler
  version SDK 10.0.303 selects and whether it can be pinned like the R2R packs
  (explicit `IsImplicitlyDefined` references for both host RIDs so one lock file
  serves win-x64 and linux-x64); whether ILC reports FSharp.Core trim/AOT
  warnings under `TreatWarningsAsErrors`; binary size; client start time.
  Report to `main` before implementing. KILL as the spec states.
- Language: F# (repository language), FSharp.Core used only for core types; no
  `printf`/`%A`/reflection; JSON through `Utf8JsonWriter`/`Utf8JsonReader`
  (no reflection serializer under AOT).
- New project `src/Buk.Client/Buk.Client.fsproj`, `AssemblyName` `bukc`,
  `OutputType` Exe, `PublishAot` true, no `ProjectReference`; files (compile
  order): `PipeIdentity.fs` (R5 formula: user SID / Linux uid; R2R and IL image
  identity), `HostProtocol.fs` (the only framing owner: request write, frame
  read; replaced verbatim when HOST's exact framing arrives),
  `HostLaunch.fs` (detached host start: Windows `CreateProcessW` with
  `bInheritHandles=FALSE`, `DETACHED_PROCESS | CREATE_NEW_PROCESS_GROUP`,
  working directory = image directory, environment = client snapshot plus
  `DOTNET_gcServer=1`; Linux `Process.Start` with redirected, closed stdio),
  `ClientRoute.fs` (route decision, connect with 2 s deadline, frame pump,
  one-shot run with inherited stdio and `ArgumentList`), `Program.fs`
  (`[<EntryPoint>]`). Names avoid the architecture gate's stale-owner words
  (no `Fallback`).
- Route rule: `BUK_HOST=0` → one-shot. Otherwise, the image directory (the
  client's own directory) with `ready-to-run.json` → host; without it → host only
  if `BUK_HOST=1`. Host: try connect (no wait); if absent, start
  `bukc-host host`, connect until 2 s after start; on success send
  `{argv, cwd, env}` (entire environment snapshot), pump frames to the raw
  stdout/stderr streams byte for byte, exit with `{exit}`. Unreachable within 2 s
  → one-shot `bukc-host` with the same arguments, inherited stdio, exit code
  passed through (Windows 32-bit codes, crash codes included). The client
  connects with `PipeOptions.CurrentUserOnly` (refuses a pipe owned by another
  user). Stdin is not forwarded.
- Rename: `Buk.Compiler.fsproj` `AssemblyName` `bukc` → `bukc-host`;
  `src/Buk.Codegen/Buk.Codegen.fsproj` `InternalsVisibleTo Include="bukc"` →
  `bukc-host`; `tests/Buk.Tests/packages.lock.json` project key; every reference
  in tools, tests, skills and current docs (search proof below); history records
  (decision-log PC5, `.buk/reviews/**`, `roadmap/assessments/**`) stay as
  written.
- Solution and ledgers: `Buk.sln` gains `src/Buk.Client`; `tools/buk.ps1`
  `Test-Architecture` expected production project set gains `Buk.Client` (it
  references nothing); `status/compiler-architecture.json` gains an
  implementation group `client` (`uses: []`); `src/Buk.Client/packages.lock.json`
  committed; `tools/borrow-matrix.ps1` excludes `Buk.Client` from the compiler
  identity (it is not a compiler assembly) and maps `Buk.Compiler` to
  `bukc-host.dll`.
- Image publication (`Publish-UserCompiler`): after the R2R compiler publish,
  `dotnet publish src/Buk.Client --no-build --no-restore` (NativeAOT) into the
  same immutable image directory; client facts (client IL outputs, ILCompiler
  packs, publisher digest including `src/Buk.Client/packages.lock.json`) join
  the image input identity; an unchanged client is copied from the previous
  valid image instead of re-running ILC. The manifest's `outputs` cover every
  image file except `ready-to-run.json`; the manifest is written byte-identically
  to `<image>/ready-to-run.json` (R5 identity input) and to the
  `.buk/compiler/ready-to-run.json` pointer; `Test-UserCompilerImage` requires
  `bukc-host.dll`, the host apphost, the client and the image copy equal to the
  pointer. `Get-BukCompilerPath` returns the image's `bukc-host`; new
  `Get-BukClientPath` returns the image's `bukc`.
- Harness callers keep the compiler image (`bukc-host`) for grants,
  numeric-policy, measure, tests (`BUK_COMPILER_PATH`), borrow matrix and the
  Linux lane grant (QUESTION Q1); only `scale` gate rows run the client (R10).

### T2.7(c) tests (new `tests/Buk.Tests/CompilerClientTests.fs`, Slice=client, Category=CompilerClient; Buk.Tests references Buk.Client)

| Test | Kind | Proves |
| --- | --- | --- |
| pipe identity of the R2R fixture | in-process | `buk-<SID>-<16 hex>` over `tests/fixtures/pipe-identity/r2r/ready-to-run.json` equals the pinned value (HOST pins the same fixture) |
| pipe identity of the IL fixture | in-process | sorted (name, SHA-256) list over `*.dll`, `*.json`, host executable; a changed dependency changes the name |
| IL image rule | in-process | no `ready-to-run.json`: one-shot unless `BUK_HOST=1`; `BUK_HOST=0` always one-shot |
| 2 s fallback when no host answers | in-process, injected host start | started host never binds: one-shot after 2 s (bounded, measured) |
| byte-exact passthrough | fake pipe server in the test | non-UTF-8 bytes, a 16 MiB frame sequence and interleaved stderr reach the streams unchanged; exit frame code returned |
| request carries argv, cwd, entire environment | fake pipe server | a variable set only in the client reaches the request |
| process passthrough through the AOT client | real `bukc.exe` copied beside a fake server | stdout/stderr bytes and exit code through the real console streams |
| exit-code passthrough 0, 1, 64, crash code | real `bukc.exe` with `BUK_HOST=0` | real `bukc-host` (0, 1 compile error, 64 usage) and a shell copied as `bukc-host` (crash code `0xC0000005`) |
| `BUK_HOST=0` equals `bukc-host` directly | real image, bsum + 3 corpus cases | stdout, stderr, exit code and output bytes equal |
| environment forwarding to the one-shot child | real `bukc.exe` with `BUK_HOST=0` | a variable set only in the client environment reaches the child |

### T2.7(d) + T2.9 harness

- `tools/buk.ps1` `scale` passes the image client (`Get-BukClientPath`) and a new
  `-ViaHost` switch; `tools/compile-scale.ps1` gains `-ViaHost` (requires
  `-OrdinaryBuilds`; refuses `-Trace`, `-SessionEdits`, `-BaselineCompiler`).
- One-shot rows (R10): a client image (a `bukc` with `bukc-host` beside it) runs
  with `BUK_HOST=0`; the direct `bukc-host` number is an informative interleaved
  row (`route = direct`); a historical compiler without a client keeps its direct
  route (`-BaselineCompiler`). Setup probes and grants run one-shot.
- `-ViaHost`: refuses if a `bukc-host` of this image already runs; the first
  warm-up build per scenario (discarded) lets the client start the host; the run
  records the host PID by image path, asserts per sample that the host is alive
  and its CPU time advanced (no silent one-shot), keeps runtime oracles outside
  the timer, and kills the host in `finally`. On this branch (no `host`
  command) the run refuses with "no host served the warm-up"; the self-test
  stubs both outcomes.
- Plan §6 M3 row text (integration writer reconciles).

### T2.8 pricing plan

- Today's compiler (base image), `scale -Workloads bsum,scale -Sizes 50000
  -Repeat 1 -OrdinaryBuilds -SkipRust`, alternating runs with and without
  `DOTNET_gcServer=1` in the pwsh process (the run records the variable),
  N = 5 each (A,B,A,B...), medians/ranges of bsum cold, private-edit, unchanged
  and 50k edit, plus `peakWorkingSetBytes`. Adopt for one-shot only under the
  spec rule (no bsum scenario > +2%, peak < 1.5×); otherwise record and keep
  workstation (R8: runtimeconfig stays workstation either way; the client sets
  the variable only for the host).

### Risks

- ILC warnings from FSharp.Core under `TreatWarningsAsErrors` (price; F# client
  without FSharp.Core reflection paths).
- Lock file host-RID dependence of the ILCompiler package (the R2R packs solved
  the same with explicit implicit references).
- Linux lane: NativeAOT needs clang (present in the image) and zlib development
  files (absent); `Publish-UserCompiler` runs in the Linux lane's `test`.
- Handle inheritance: a host started with inherited handles would keep the
  caller's stdout pipe open for 10 minutes; hence `bInheritHandles=FALSE`.
- Host working directory must not be the client's cwd (it would pin user
  directories on Windows).

## HS6 Path-independent compiler builds

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| H.1 | `PathMap` in `Directory.Build.props` for every compiler assembly | done | `ccc54f30`; CodeView paths read `/_//src/<project>/obj/...pdb` in both checkouts | maps the root to `/_/` |
| H.2 | Nothing reads source paths at run time | done | `git grep "__SOURCE_DIRECTORY__\|__SOURCE_FILE__\|CallerFilePath" -- src`: no match | fsc match-failure nodes did embed paths: see H.8 |
| H.3 | Two checkouts of different path lengths: identical MVIDs of all 8 assemblies | done | checkouts of `1018e9cd` at 35 and 76 characters (`perf-s2-client-exp`, `perf-s2-client-exp-with-a-much-longer-checkout-path-for-hs6`), `build -UserCompiler` each: all 8 MVIDs equal | at `ccc54f30` Buk.Semantics/Buk.Mir differed (match-failure strings, fixed by R32) |
| H.4 | Equal `CompilerBuildIdentity` value | done | same run: identity sha256 `6f34c44d785ec188...` in both | MVIDs + deps.json hash |
| H.5 | Equal IL image bytes | skipped-ruling(R35) | same run: IL `.dll` bytes differ only by 80 bytes of CodeView zero padding plus shifted debug offsets; fsc sizes the CodeView record by the unmapped PDB path; probe: `DebugType=embedded` still differs, only `DebugType=none` is equal | consequence: IL development builds do not share store entries across checkouts; recorded in decision row HS6 |
| H.6 | Equal R2R image bytes (or report why not) | done | same run: every file of the published image equal | the image without the client (proof ran before the client landed) |
| H.7 | HS5 tests still hold (`compiler assemblies embed no source revision`, harness) | implemented-unverified | `CompilerCliTests` HS5 test passed in TRX `3aceb6ce` (2/2) and `6c40a587` | harness-test and the corpus run for the R32 rewrites still to run |
| H.8 | Regression that fails before: no checkout path in CodeView/PDB documents or IL user strings | done | `CompilerCliTests.compiler assemblies embed no checkout path`: failed at parent props (TRX `01fae072`), failed before R32 rewrites on the IL user string (TRX `2cf480dc`), passed after (TRX `3aceb6ce`; focused HIR/borrow/parity set 1111/1111, TRX `6c40a587`) | R32 rewrites: `1018e9cd` (equivalence in the commit message) |
| H.9 | Decision-log row HS6; HS3/HS5 and validation-policy path wording updated | done | `ccc54f30`, `06c7b70f` (R35 residual) | |
| H.10 | Experiment worktrees removed | open | | |

## T2.7(c) Client

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| C.P | Price: NativeAOT console in the pinned SDK, nuget.org only, locked restore; linker; reported to `main` | done | experiment in `perf-s2-client-exp`: implicit ILCompiler 10.0.11 (both host RIDs in one lock), publish 9.4 s, 0 warnings, 3.25 MB, MSVC 14.51; client+child +45 ms over the child (median 86.7 vs 41.3 ms, N=20, indicative); crash code passes through | KILL not hit; vcvarsall fails under the 18,395-character PATH (publish uses a fixed PATH); F# unions/records root FSharp.Core printf under AOT, so the client uses classes and options only |
| C.1 | `src/Buk.Client` (no `Buk.*` reference), solution, architecture ledger, lock file | open | | |
| C.2 | Published as `bukc.exe` beside the compiler image; compiler assembly `bukc-host` | open | | |
| C.3 | Every reference to the compiler image file name updated; `git grep` proof before/after | open | | |
| C.4 | Forward argv, cwd, entire environment; stdout/stderr frames byte for byte; host exit code; stdin not forwarded | open | | framing: HOST's exact text via `main` |
| C.5 | Absent pipe: start `bukc-host host` detached with `DOTNET_gcServer=1` (R8) and connect | open | | |
| C.6 | Unreachable within 2 s or `BUK_HOST=0`: one-shot `bukc-host`, same arguments, inherited stdio | open | | |
| C.7 | IL image (no `ready-to-run.json`): host only with `BUK_HOST=1`; R5 IL identity | open | | |
| C.8 | Linux: uid instead of SID; NativeAOT in the Linux lane or managed shape reported | open | | R9 |
| C.9 | `Publish-UserCompiler` writes `ready-to-run.json` into the image; pointer stays; client in the image | open | | |
| C.10 | Pipe identity unit test of exact output for a fixture directory | open | | HOST pins the same fixture |
| C.T1 | `BUK_HOST=0` equals `bukc-host` directly (stdout, stderr, exit, outputs) over bsum and corpus cases | open | | |
| C.T2 | 2 s fallback when no host answers | open | | |
| C.T3 | Exit-code passthrough 0, 1, 64, crash code | open | | |
| C.T4 | Byte-exact passthrough of non-UTF-8 and large output (fake pipe server) | open | | |
| C.T5 | Pipe identity fixture | open | | |
| C.T6 | IL-build rule | open | | |
| C.T7 | Environment forwarding | open | | |
| C.I | Client↔host end-to-end (parity, crash fallback, cancellation) | integration-only(real host from HOST) | | |

## T2.7(d) + T2.9 Harness and measurement

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| D.1 | One-shot rows run the client with `BUK_HOST=0`; direct `bukc-host` informative beside it | open | | R10 |
| D.2 | `-ViaHost`: warmed host, one discarded warm-up per scenario, host started and stopped by the run, oracles outside the timer | open | | |
| D.3 | Plan §6 M3 rows | open | | integration writer reconciles |
| D.4 | Harness self-test of the plumbing (host route falls back on this branch) | open | | |
| D.5 | Real M3 run | integration-only(needs HOST's server) | | |

## T2.8 Host GC policy

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| G.1 | Client starts the host with `DOTNET_gcServer=1`; runtimeconfig stays workstation | open | | R8 |
| G.2 | Price server GC for one-shot: bsum cold/edit/no-op, 50k edit, A/B N ≥ 5, peak memory | open | | |
| G.3 | Adopt for one-shot only if no bsum scenario > +2% and peak < 1.5×; else keep workstation | open | | |
| G.4 | Host-memory KILL on the 50k program | integration-only(real host) | | |

## READY evidence

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| R.1 | Client tests | open | | |
| R.2 | `CompilerCliTests` and every test that spawns the compiler image | open | | |
| R.3 | `harness-test`, `harness-test -WithCompiler` | open | | |
| R.4 | HS6 two-checkout identity evidence | open | | |
| R.5 | T2.8 pricing table | open | | |
| R.6 | `check` | open | | |
