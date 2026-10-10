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

Planned in Phase A; superseded where rulings changed them: R31 builds the identity fixtures in a temporary directory (nothing committed under `tests/fixtures/pipe-identity/`), R30 transports UTF-16 text (no non-UTF-8 bytes on the host route) and R22 buffers frames until the exit frame. The executed tests are in rows C.4–C.T7.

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
  *Superseded* by C.8a and R25: pricing showed NativeAOT publishes in the Linux
  image without extra packages (no Dockerfile change).
- Handle inheritance: a host started with inherited handles would keep the
  caller's stdout pipe open for 10 minutes; hence `bInheritHandles=FALSE`.
- Host working directory must not be the client's cwd (it would pin user
  directories on Windows).

## HS6 Path-independent compiler builds

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| H.1 | `PathMap` in `Directory.Build.props` for every compiler assembly | done | `ccc54f30`; CodeView paths read `/_//src/<project>/obj/...pdb` in both checkouts | maps the root to `/_/` |
| H.2 | Nothing reads source paths at run time | done | `git grep "__SOURCE_DIRECTORY__\|__SOURCE_FILE__\|CallerFilePath" -- src`: no match | fsc match-failure nodes did embed paths: see H.8 |
| H.3 | Two checkouts of different path lengths: identical MVIDs of all 8 assemblies | done | checkouts of `1018e9cd` at 35 and 76 characters (`perf-s2-client-exp`, `perf-s2-client-exp-with-a-much-longer-checkout-path-for-hs6`), `build -UserCompiler` each: all 8 MVIDs equal | at `ccc54f30` Buk.Semantics/Buk.Mir differed (match-failure strings, fixed by R32). Ruling R37: cross-checkout MVID equality is this recorded proof; the in-suite test (H.8) asserts the path-dependent inputs of an MVID |
| H.4 | Equal `CompilerBuildIdentity` value | done | same run: identity sha256 `6f34c44d785ec188...` in both | MVIDs + deps.json hash |
| H.5 | Equal IL image bytes | skipped-ruling(R35) | same run: IL `.dll` bytes differ only by 80 bytes of CodeView zero padding plus shifted debug offsets; fsc sizes the CodeView record by the unmapped PDB path; probe: `DebugType=embedded` still differs, only `DebugType=none` is equal | consequence: IL development builds do not share store entries across checkouts; recorded in decision row HS6 |
| H.6 | Equal R2R image bytes (or report why not) | done | same run: every file of the published image equal | the image without the client (proof ran before the client landed); the client's determinism is V.3 |
| H.7 | HS5 tests still hold (`compiler assemblies embed no source revision`, harness) | done | `CompilerCliTests` 128/128 at `c7a38272`+fix (TRX `25a1b9f1`), earlier `3aceb6ce`, `6c40a587`; `harness-test` and `harness-test -WithCompiler` all PASS at `dd7eb303` (HS5 build stamp, user compiler image, compiler fixture rows); corpus for the R32 rewrites: see H.11 | |
| H.8 | Regression that fails before: no checkout path in CodeView/PDB documents or IL user strings | done | `CompilerCliTests.compiler assemblies embed no checkout path`: failed at parent props (TRX `01fae072`), failed before R32 rewrites on the IL user string (TRX `2cf480dc`), passed after (TRX `3aceb6ce`; focused HIR/borrow/parity set 1111/1111, TRX `6c40a587`); after the gate rework `f50618d0`: FactProducerGateTests + CompilerCliTests + the same focused set 1139/1139, TRX `0dc28265` | R32 rewrites: `1018e9cd` (equivalence in the commit message). `check` then refused three of them (FactProducerGateTests: two new catch-all arms over IR forms, four borrow functions over the 150/60-line ceiling); `f50618d0` keeps the behaviour within the gates (module-level total match `BorrowIssue.standingPlace`, an `if` for HirReturn, a shorter createdOrdinary). Ruling R37: the test asserts the mapped CodeView/PDB/IL-user-string paths (the path-dependent inputs of an MVID); MVID equality across checkouts is H.3's proof |
| H.9 | Decision-log row HS6; HS3/HS5 and validation-policy path wording updated | done | `ccc54f30`, `06c7b70f` (R35 residual) | |
| H.10 | Experiment worktrees removed | done | `git -C F:/Buk worktree remove --force` for both HS6 checkouts and for the T2.8 pricing checkout `perf-s2-client-exp` (generation 2); `git worktree list` shows none | |
| H.11 | Corpus over the R32 rewrites (HIR ownership, body binding, borrow arguments/issues) | done | `test -Filter "Category=Corpus"` at `d5eb864a`: 4745/4745, TRX `ae9f886c`; after the gate rework at `f50618d0`: 4745/4745, TRX `442a3673` (4 m 24 s, `DOTNET_PROCESSOR_COUNT=2`) | same count as the parent corpus (IMPORTS' parent run 4745/4745) |

## T2.7(c) Client

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| C.P | Price: NativeAOT console in the pinned SDK, nuget.org only, locked restore; linker; reported to `main` | done | experiment in `perf-s2-client-exp`: implicit ILCompiler 10.0.11 (both host RIDs in one lock), publish 9.4 s, 0 warnings, 3.25 MB, MSVC 14.51; client+child +45 ms over the child (median 86.7 vs 41.3 ms, N=20, indicative); crash code passes through | KILL not hit; vcvarsall fails under the 18,395-character PATH (publish uses a fixed PATH); F# unions/records root FSharp.Core printf under AOT, so the client uses classes and options only |
| C.1 | `src/Buk.Client` (no `Buk.*` reference), solution, architecture ledger, lock file | done | `c7a38272`: `Buk.Client.fsproj` (no `ProjectReference`), `Buk.sln`, `status/compiler-architecture.json` owner `compile-client` group `client` (`uses: []`), `src/Buk.Client/packages.lock.json`; `harness-test`: `PASS architecture`, `architecture-self-test (46 rejection cases)` | |
| C.2 | Published as `bukc.exe` beside the compiler image; compiler assembly `bukc-host` | done | `Buk.Compiler.fsproj` `AssemblyName` `bukc-host`; `Publish-UserCompiler` publishes the client into the image (`dd7eb303`, NativeOutputPath in the stage); image after `test -Filter Slice=client` holds `bukc.exe`, `bukc-host.exe`, `bukc-host.dll`, `ready-to-run.json`; `harness-test` `PASS user compiler: exact bytes/file set, schema, path, host, client, manifest copy and linked-parent refusal` | the user command stays `bukc` |
| C.3 | Every reference to the compiler image file name updated; `git grep` proof before/after | done | `git grep -n -E "bukc\.(exe\|dll\|deps\|runtimeconfig\|pdb)"`: at `9a180efa` 46 files incl. `tools/buk.ps1` (7), `tools/borrow-matrix.ps1` (6), `tests/Buk.Tests/LibraryArtifactCacheTests.fs` (2), `TestHelpers.fs`, `.claude/skills/buk-debug/SKILL.md`, `dogfood/bsum/README.md`, `tests/borrow-matrix/README.md`; at `dd7eb303` the only current-code hits are the client name (`Get-CompilerClientName`, `compile-scale.ps1` client lookup, `CompilerClientTests` `clientBeside`); the rest are history (decision-log PC5, `.buk/reviews/**`, `roadmap/assessments/**`) and the plan/spec text that names the client `bukc.exe` | fake compilers named `bukc` in BorrowMatrixToolTests/borrow-matrix self-tests are test doubles, not the image |
| C.4 | Forward argv, cwd, entire environment; stdout/stderr frames byte for byte; host exit code; stdin not forwarded | done | `host frames are buffered and written in order when the exit frame arrives` (argv without program name, cwd, whole env incl. a client-only variable; frames written in order after the exit frame, R22; NUL, CRLF, astral, two unpaired surrogates, a 1,048,576-unit frame plus a split), `the published client passes host output and exit code through its process` (real `bukc.exe`, 800 kB stdout, stderr, exit 64), `the host request and the one-shot child see the same effective environment`: TRX `3f662e3f` (`Slice=client` 14/14 at `d5eb864a`) | R46: `data` is base64 of UTF-16LE code units, decoded unit by unit (exact for unpaired surrogates); malformed data (not base64, odd byte count) is a host failure (`a connection that ends before the exit frame ...`, six cases) |
| C.5 | Absent pipe: start `bukc-host host` detached with `DOTNET_gcServer=1` (R8) and connect | integration-only(real host start: no `host` command on this member; launch code unit-tested through injected starts) | `HostLaunch.fs` (Windows `CreateProcessW`, `bInheritHandles=FALSE`, `DETACHED_PROCESS\|CREATE_NEW_PROCESS_GROUP`, cwd = image dir, inherited environment block); R47: the client's effective environment carries `DOTNET_gcServer=1` unless set, so the host inherits it; in-process tests inject the start (`no host answers within the connect window`, `a host that exits without serving ends the wait at once`) | a real host start is integration-only (no `host` command on this branch); HOST-g3 also sets the host's cwd to its image dir |
| C.6 | Unreachable within 2 s or `BUK_HOST=0`: one-shot `bukc-host`, same arguments, inherited stdio | done | `no host answers within the connect window: the client runs one-shot` (bounded 2 s window), `a connection that ends before the exit frame discards the output and runs one-shot` (R22; six broken or malformed sequences), `BUK_HOST=0 passes exit codes and the environment through to the one-shot child`, `text with an unpaired surrogate runs one-shot` (R46: argv, cwd, env name, env value): TRX `3f662e3f` (`Slice=client` 14/14 at `d5eb864a`) | |
| C.7 | IL image (no `ready-to-run.json`): host only with `BUK_HOST=1`; R5 IL identity | done | `route: BUK_HOST, IL images, the host command and drive-relative arguments` (also R23 `host` not forwarded, R27 drive-relative argv one-shot); `pipe identity of the IL fixture binds every dll, json and host file`: TRX `3f662e3f` (`Slice=client` 14/14 at `d5eb864a`) | |
| C.8 | Linux: uid instead of SID; NativeAOT in the Linux lane or managed shape reported | done | `PipeIdentity.fs` uses `getuid` on Linux; in the Linux lane image (`buk-linux-x64`, Dockerfile unchanged since `f7a3b431`) the client publishes NativeAOT and runs one-shot: see C.8a | the host route on Linux runs with the integration's Linux lane |
| C.8a | Linux NativeAOT price (R25) | done | `docker run buk-linux-x64`: locked restore from nuget.org 21.4 s; `dotnet publish src/Buk.Client -c Release` generates native code, `bukc` 3.57 MB (+ `bukc.dbg` 5.29 MB), links only libc/libm (ldd); no `zlib1g-dev` in the image and none needed; `/bin/sh` copied as `bukc-host`, `BUK_HOST=0`: env forwarded (`BUK_PROBE`), `DOTNET_gcServer=1` by default and `0` when preset, exit 64 and signal exit 139 passed through | R25: Dockerfile unchanged; Linux keeps the NativeAOT client |
| C.9 | `Publish-UserCompiler` writes `ready-to-run.json` into the image; pointer stays; client in the image | done | schema 2 manifest; image copy byte-equal to the pointer, outputs exclude it (R23); `Test-UserCompilerImage` requires `bukc-host.dll`, host, client and the equal copy; `harness-test` `PASS user compiler: ... manifest copy ...`; real publish in every test run since `dd7eb303` (client reuse when facts are equal) | first attempt failed: ILC's native intermediates under `bin/` changed the stamped outputs; fixed by `NativeOutputPath` in the stage (`dd7eb303`) |
| C.10 | Pipe identity unit test of exact output for a fixture directory | done | `pipe identity of the ReadyToRun fixture` (`47041f529ec5b874`) and `pipe identity of the IL fixture ...` (`70c8e2005999ef28`), fixtures built in a temp dir per R31 (no committed fixture): TRX `f04b216f` | values reported to `main` and pinned by HOST |
| C.T1 | `BUK_HOST=0` equals `bukc-host` directly (stdout, stderr, exit, outputs) over bsum and corpus cases | done | `BUK_HOST=0 output equals running bukc-host directly` x3 (`run/basic-exit.buk`, `fail/borrow-structure-array-overlap.buk`, `dogfood/bsum`): TRX `f04b216f`, TRX `3f662e3f` (`Slice=client` 14/14 at `d5eb864a`) | first run failed (TRX `25a1b9f1`, 2/3): per-route `--out` directories are printed, and every process signs `.bki` with its own ephemeral key (only manifest `authority`/`signature` lines differ; measured on bsum's 9 Std bundles); fixed by a shared output path and an unsigned-bundle comparison (`dd7eb303`). Since R47 the one-shot child runs server GC and direct `bukc-host` workstation: outputs stay equal |
| C.T2 | 2 s fallback when no host answers | done | `no host answers within the connect window: the client runs one-shot`; `a host that exits without serving ends the wait at once` (< 1.5 s): TRX `3f662e3f` (`Slice=client` 14/14 at `d5eb864a`) | |
| C.T3 | Exit-code passthrough 0, 1, 64, crash code | done | `BUK_HOST=0 passes exit codes and the environment through to the one-shot child` (real `bukc-host` 0/1/64; a shell copied as `bukc-host` exits `0xC0000005`); host route exit 64 and 3 in the fake-host tests: TRX `3f662e3f` (`Slice=client` 14/14 at `d5eb864a`); Linux one-shot 64 and SIGSEGV 139 (C.8a) | |
| C.T4 | Byte-exact passthrough of non-UTF-8 and large output (fake pipe server) | done | `host frames are buffered ...` (NUL, CRLF, `é € 😀`, unpaired U+D800 and U+DC00, 1,048,576 + 4 code units across two frames), `the published client passes host output ...` (800,000 bytes through the real process): TRX `3f662e3f` (`Slice=client` 14/14 at `d5eb864a`) | R30/R46 transport UTF-16 code units, so the host route is exact text; the one-shot route inherits the handles (no copy) |
| C.T5 | Pipe identity fixture | done | see C.10 | |
| C.T6 | IL-build rule | done | see C.7 | |
| C.T7 | Environment forwarding | done | host route: `BUK_CLIENT_ONLY` in the request (`host frames are buffered ...`, `the published client ...`); one-shot: `BUK_HOST=0 passes exit codes and the environment ...`; both routes equal (R47): `the host request and the one-shot child see the same effective environment` (default and preset `DOTNET_gcServer`): TRX `3f662e3f` (`Slice=client` 14/14 at `d5eb864a`) | |
| C.I | Client↔host end-to-end (parity, crash fallback, cancellation) | integration-only(real host from HOST) | | |

## T2.7(d) + T2.9 Harness and measurement

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| D.1 | One-shot rows run the client with `BUK_HOST=0`; direct `bukc-host` informative beside it | done | `tools/compile-scale.ps1` `Get-ScaleCompilers` (route client; `candidate-direct` bsum only, R24); `harness-test`: `PASS scale routes: client one-shot, informative direct bsum, historical direct, host samples only from a serving host`; `harness-test -WithCompiler`: `PASS scale workloads: generated 1k program builds and exits 42` | |
| D.2 | `-ViaHost`: warmed host, one discarded warm-up per scenario, host started and stopped by the run, oracles outside the timer | integration-only(real -ViaHost run, D.5; plumbing self-tested) | round 0 discarded into `warmupSamples`; `Invoke-HostedChild` requires one serving host whose CPU advanced; `finally` kills serving hosts; self-test stubs both outcomes (`PASS scale routes`) | the real host route is D.5 (integration) |
| D.3 | Plan §6 M3 rows | done | `roadmap/compiler-performance-plan.md` §6: M2 records the client one-shot rows, M3 names `scale ... -OrdinaryBuilds -SkipRust -ViaHost` (`dd7eb303`) | integration writer reconciles |
| D.4 | Harness self-test of the plumbing (host route falls back on this branch) | done | `Test-ScaleRoutes` (`PASS scale routes ...`), `Test-UserCompilerImages` (`PASS user compiler ...`) at `dd7eb303` | |
| D.5 | Real M3 run | integration-only(needs HOST's server) | | |

## T2.8 Host GC policy

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| G.1 | Client starts the host with `DOTNET_gcServer=1`; runtimeconfig stays workstation | done | R47: `ClientRoute.useServerGcUnlessSet` sets the variable in the client process before the request snapshot; the host start inherits it; `the host request and the one-shot child see the same effective environment` and the Linux probe (C.8a) show `DOTNET_gcServer=1` by default, the user's value when preset; `Buk.Compiler.fsproj` sets no `ServerGarbageCollection` | |
| G.2 | Price server GC for one-shot: bsum cold/edit/no-op, 50k edit, A/B N ≥ 5, peak memory | done | detached `perf-s2-client-exp` at `9a180efa` (base image, direct `bukc`): `scale -Workloads bsum,scale -Sizes 50000 -Repeat 1 -OrdinaryBuilds -SkipRust`, workstation and `DOTNET_gcServer=1` interleaved, N = 5 each, no processor-count cap; table below (raw `results.json` per run were in the removed worktree; the table is also in decision SGC1) | indicative: shared machine, other writers active |
| G.3 | Adopt for one-shot only if no bsum scenario > +2% and peak < 1.5×; else keep workstation | done | rule met (worst bsum delta -0.5%, worst peak 1.38x at 50k edit); adopted through the client only (R47), decision SGC1 amended; the quiet post-landing gate re-checks the rule and reverts the one-shot part if it fails | the informative `candidate-direct` scale rows (`bukc-host` directly) stay workstation, so client-vs-direct bsum rows now also differ by GC mode |
| G.4 | Host-memory KILL on the 50k program | integration-only(real host) | | |

T2.8 pricing (G.2): medians in seconds (range), server GC versus workstation, and peak working set.

| Program | Scenario | Workstation | Server GC | Delta | Peak WS → server (MB) | Peak ratio |
| --- | --- | --- | --- | --- | --- | --- |
| bsum | cold | 10.034 (9.443–12.098) | 9.666 (8.286–10.587) | −3.7% | 262 → 319 | 1.22 |
| bsum | private-edit | 3.528 (3.165–3.937) | 3.494 (3.205–4.435) | −1.0% | 255 → 254 | 1.00 |
| bsum | unchanged | 0.834 (0.776–1.179) | 0.793 (0.751–1.197) | −4.9% | 149 → 113 | 0.76 |
| bsum | dependency-warm | 3.431 (3.115–4.003) | 3.412 (3.143–4.310) | −0.5% | 253 → 259 | 1.02 |
| bsum | public-dependent | 9.535 (9.424–10.567) | 8.710 (7.990–10.368) | −8.7% | 267 → 345 | 1.29 |
| buk-50000 | edit | 60.935 (59.138–70.000) | 50.203 (46.854–53.733) | −17.6% | 1637 → 2257 | 1.38 |
| buk-50000 | cold | 69.235 (67.448–71.256) | 53.064 (50.073–62.935) | −23.4% | 1720 → 2259 | 1.31 |
| buk-50000 | warm | 1.343 (1.297–1.547) | 1.229 (1.125–1.401) | −8.5% | 248 → 251 | 1.01 |


## Early review r1 (ruling R50)

Report `F:/Buk-worktrees/perf-products-001/.buk/reviews/perf-products-001/client-r1.md` (blocked on five P2s, no P1). Fixed in `8529c655`.

| # | Finding | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| V.1 | F1 (P2): `host` after leading options was forwarded (R23) | done | `ClientRoute.route` runs one-shot when any argv token is `host`; `route: BUK_HOST, IL images, the host command and drive-relative arguments` now covers `--diagnostics json host`, `build host` and `build hosts` (host route): Slice=client 16/16, TRX `5c2163ea` (`8529c655`) | the integration checks that the host refuses `host` in any position |
| V.2 | F2 (P2): one-shot `scale` and `harness-test -WithCompiler` started a host through the `help` probe | done | `Assert-OneShotClientCall` in `Invoke-Child` refuses any client call without `BUK_HOST=0` outside `-ViaHost`; `Assert-OrdinaryBuildCompilers` passes it explicitly; `Test-ScaleRoutes` asserts the refusal and the probe (`PASS scale routes: client one-shot (every call BUK_HOST=0) ...`); `harness-test -WithCompiler` `PASS scale workloads` ran the real client under the guard; no `bukc-host` process afterwards | |
| V.3 | F3 (P2): HS6 overstated the image; the client was not deterministic | done | `Buk.Client.fsproj` links with `/PDBALTPATH:%_PDB%` and `/Brepro` on Windows; probe: two publishes into stages of different path lengths gave byte-equal `bukc.exe` (without `/Brepro` the RSDS GUID and timestamp differed; before `/PDBALTPATH` the stage path was embedded); `the published client embeds no checkout or stage path` (CodeView path `bukc.pdb`): Slice=client 16/16, TRX `5c2163ea` (`8529c655`); HS6 decision row states the exact path-independent scope and that image identity and pipe name are per publish | the stage stays a per-publish directory: with `/PDBALTPATH` its path no longer reaches the bytes, so a fixed native output path is unnecessary; Linux client determinism is not claimed |
| V.4 | F4 (P2): client facts missed ILC-only inputs | done | `Get-UserClientFacts` binds the client project file, the shared build inputs, the toolchain receipt and `Get-AotLinkerIdentity` (vswhere's newest VC x64 install, clang on Linux); `harness-test` `PASS user compiler ...`; the first publish after the change re-ran ILC (client facts changed) | |
| V.5 | F5 (P2): GC mode per row not recorded | done | `compilers[].gc` (`server (client default, ruling R47)`, `workstation (runtimeconfig)` or `DOTNET_gcServer=<v> (set for the run)`) and `routePolicy` text; `Test-ScaleRoutes` asserts the three modes and a preset | |
| V.6 | F6 (P3): missing `bukc-host` crashed the client | done | one diagnostic `bukc: cannot start the compiler <path>: ...` and exit 127 (`ClientRoute.HostMissing`), asserted in `BUK_HOST=0 passes exit codes and the environment ...`: Slice=client 16/16, TRX `5c2163ea` (`8529c655`) | |
| V.7 | F7 (P3): replay inside the failure `try` | done | `ClientRoute.exchange` returns the frames; `serve` writes them outside the handler (R22) | covered by the fake-host tests (Slice=client 16/16, TRX `5c2163ea` (`8529c655`)) |
| V.8 | F8 (P3): Linux host in the caller's process group | implemented-unverified | `HostLaunch.startUnix` starts `setsid --wait <bukc-host> host` when `/usr/bin/setsid` or `/bin/setsid` exists, else the host directly (documented in the file) | Linux lane at integration (R50) |
| V.9 | F9 (P3): no real `HostLaunch` test | done | `HostLaunch starts the host detached in the image directory with server GC` (Windows): a freestanding C recorder (generated kernel32 import library, clang + lld-link) as `bukc-host` records cwd = image directory, `DOTNET_gcServer=1`, standard handles `000`; the client's output ends while the host still runs; the one-shot fallback runs in the caller's directory: Slice=client 16/16, TRX `5c2163ea` (`8529c655`) | Linux start: integration Linux lane |
| V.10 | F10 (P3): user store in CompilerClientTests | done | the compiler runs of `BUK_HOST=0 passes exit codes ...` use private `BUK_CACHE_DIR`/`BUK_CACHE_KEY_DIR`; the parity theory already did | |
| V.11 | F11 (P3): comment placement | done | `standingPlace` sits above the FR1 B1 comment of `valueViews` | |
| V.12 | Reruns | done | Slice=client 16/16, TRX `5c2163ea` (`8529c655`); `harness-test -WithCompiler` all PASS; BorrowMatrixToolTests, CapsuleDispatchTests, CompilerCliTests, LibraryArtifactCacheTests, NativeExecutionTests, NumericPolicyTests, OptimizationTests, FactProducerGateTests and the client: 461/461, TRX `6894da2a`; `check` at the fix commit (IMPLEMENTED event) | |
| V.13 | Round 2 (report `client-r2.md`, clear) N1: the HostLaunch test passed vacuously on Linux | done | `WindowsHostLaunchFact` reports it skipped off Windows (the `WindowsOnlyTheory` convention); `Trait("Category", "Native")` added (it needs clang, llvm-dlltool, lld-link): Slice=client 16/16, TRX `c061b04e` | the Linux setsid start runs in the integration's Linux lane |
| V.14 | Round 2 N2: a setsid without `--wait` would disable the host route | implemented-unverified | `HostLaunch.startUnix`: a setsid that exits within 100 ms with any code but 2 (pipe already served) is replaced by a direct host start; header notes it | Linux lane at integration |

## READY evidence

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| R.1 | Client tests | done | `Slice=client` 14/14, TRX `3f662e3f` (`d5eb864a`) and TRX `099034b5` | |
| R.2 | `CompilerCliTests` and every test that spawns the compiler image | done | every class that calls `Helpers.compilerPath` plus the client: BorrowMatrixToolTests 16, CapsuleDispatchTests 32, CompilerCliTests 128, CompilerClientTests 14, LibraryArtifactCacheTests 41, NativeExecutionTests 43, NumericPolicyTests 143, OptimizationTests 14 = 431/431, TRX `099034b5` | first run (TRX `f3516f3a`) failed `BorrowMatrixToolTests.the runner's self-test passes`: the rename made the self-test's synthetic assembly contents `<name>.dll` while its restore step writes `<name>`, so the plan-judge check saw a changed compiler identity; fixed in `tools/borrow-matrix.ps1` (contents = name without extension); `borrow-matrix.ps1 selftest` PASS at the base and after the fix |
| R.3 | `harness-test`, `harness-test -WithCompiler` | done | both all PASS at `dd7eb303` | |
| R.4 | HS6 two-checkout identity evidence | done | H.3–H.6 | |
| R.5 | T2.8 pricing table | done | G.2 table | |
| R.6 | `check` | done | `pwsh ./tools/buk.ps1 check` passed at the READY commit (see the READY event) | first attempt refused the R32 rewrites (H.8), fixed in `f50618d0` |
