# STD-HARNESS-001: Std benchmarks with pinned baselines, a non-root Linux lane, and lane probes

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | C. The Linux lane and its image are validation inputs: `Invoke-LinuxTest`, `Invoke-LinuxLane`, `tools/docker/linux-x64.Dockerfile`. The new `buk.ps1` command and parameters and the `Get-ReviewTier` edit are also C. After this slice, bench edits classify A (Scope 16). |
| Depends on | E0 of the [Std rewrite plan](../stdlib-rewrite-plan.md) (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001); [ASYNC-PROTOCOL-001](ASYNC-PROTOCOL-001.md) M1 (E6): container grants through `grants`, the seccomp profile, and the lane evidence (kernel release, io_uring, image identity) that this slice extends. It lands solo, because it edits `tools/`. |
| Unblocks | STD-CORE-001 M4 (benchmarks); STD-PLATFORM-002 M1 (lanes: non-root user, lane facts, IPv6 and ConPTY fixtures); every later sprint's MEAS rows; MIGRATE-HEAP-001's parity infrastructure, instead of NIGHTLY-001 (plan §11) |
| Decisions | SR3; SR24; P6 as SR3 refines it; RT1; HG4 |
| Profile | advanced-concurrency (its `linux-native` step runs the changed lane) |
| Status | proposed (readiness slice of the [Std rewrite plan](../stdlib-rewrite-plan.md)) |

## Goal

1. **Measurement.** `bench/` holds Buk benchmark programs and offline,
   version-pinned baselines in Rust and C. `bukc measure native` times them
   with repetitions and records every sample. A MEAS report records each run
   for the owner to read. MEAS is never a gate (P6, SR3,
   `optimization/benchmarking.md`). Runs are manual and recorded; there is no
   nightly or scheduled job.
2. **Lanes.** The Linux lane runs as a non-root user, on an image pinned by
   digest. Each lane records its facts: kernel, glibc, IPv6 loopback and the
   image digest on Linux; the OS build, IPv6 loopback and ConPTY on Windows.
3. **Probes and fixtures.** An IPv6 loopback probe on both lanes, and a ConPTY
   fixture for Windows console tests.

## Why now

- **Plan §10 needs baselines.** Each named algorithm compares against a
  baseline, and STD-CORE-001 M4 brings the first cores (pdqsort, powersort,
  SWAR search, UTF-8, integer text). The sprint specs measure against
  STD-HARNESS-001's pinned baselines. The repository has no `bench/`, and the
  Linux image has no Rust.
- **`bukc measure native` measures once.** It builds, then runs the program a
  single time: `NativeBuild.reportBuild` writes `buk.measure.v1` with
  `WarmupCount = 0` and `RepetitionCount = 1`. S18 repeated its runs with an ad
  hoc runner (`roadmap/history/s18-o2-measurement-inventory.md`).
- **The Linux container runs as root.** `Invoke-LinuxLane` passes no `--user`,
  and the Dockerfile has no `USER`, so mode bits never deny. STD-PLATFORM-002's
  PermissionDenied acceptance cannot pass.
- **The image floats.** It starts `FROM mcr.microsoft.com/dotnet/sdk:10.0`,
  which today resolves to Ubuntu 24.04 with glibc 2.39. SR24
  states glibc 2.34 as the floor.
- **Probes are missing.** Default Docker networking does not guarantee IPv6
  loopback, and `WriteConsoleW` behavior needs a real console that the
  unattended host lacks.
- **Wording to retire.** The validation policy still says measurement and
  qualification "run as the nightly job". SR3 replaces that with manual,
  recorded runs, and Buk has no CI or scheduled job.

## Design gate

None of these choices fixes public semantics. The coordinator decides them at
the pre-implementation review. The owner may overrule G5, which costs
repository size, and G6, which costs a C++ build in both lanes.

| Gate | Options | Recommended |
| --- | --- | --- |
| G1 Timing owner | (a) `bukc measure native` times the Buk program and every baseline of a row, with one timer and interleaved rounds. (b) The harness times baselines and the compiler times Buk. | (a). One timing implementation (`NativeBuild.reportBuild` already times the child), and interleaving spreads machine drift across all programs. |
| G2 Non-root identity | (a) The image's `app` user (UID and GID 1654, present in the .NET images). (b) A user the Dockerfile creates. | (a), with `--user 1654:1654`. |
| G3 IPv6 in the container | (a) Enable loopback IPv6 with `--sysctl net.ipv6.conf.all.disable_ipv6=0` and `--sysctl net.ipv6.conf.lo.disable_ipv6=0`, then probe. (b) Keep Docker's default and assert the typed failure on Linux. | (a). Tests exercise real IPv6 wherever the kernel has it, and the probe records the outcome either way. |
| G4 Bench image | (a) A bench image layered on the lane image, adding only the pinned Rust toolchain. (b) Rust in the lane image. | (a). The S3 lane image stays lean, and glibc and clang are identical in both. |
| G5 Vendoring form | (a) A checked-in `cargo vendor` tree and checked-in corpora. (b) Pinned archives fetched once into an ignored cache. | (a): offline from the first run and reviewable as a diff. ICU4X's compiled data dominates the size. The tree is part of every Linux lane copy, so the slice records its size, and above 50 MB it stops for the owner to choose (a) or (b). |
| G6 Abseil `flat_hash_map` | (a) Pin it, adding a C++ build of the Abseil sources to both lanes. (b) Leave it out; HashMap compares against `hashbrown`, and plan §10 lists Abseil only beside it. | (b). STD-COLLECTIONS-001 treats it as optional context. The owner may choose (a). |

## Scope

### Measurement

1. **Layout.**

   ```text
   bench/
     README.md                    method, commands, program contract, report format
     manifest.json                buk.bench-manifest.v1: one entry per row
     common/                      the shared SplitMix64 input generator in Buk, Rust and C
     corpora/                     pinned input files, with their source, license and SHA-256
     fixtures/<row>/              this slice's rows, which run end to end today
     std/<row>/buk.toml, src/     Buk programs, added by each row's owning sprint
     baselines/
       rust/                      Cargo workspace: Cargo.lock, rust-toolchain.toml,
                                  .cargo/config.toml (vendored source), vendor/, src/bin/<row>.rs
       c/<row>.c                  C baselines
   ```

   Each Buk program depends on `lib/` packages by relative path and commits no
   `buk.lock`. `bukc measure native` neither reads nor writes a lock, and
   `BenchSmokeTests` builds a copy under `.buk/test-artifacts`, as the corpus
   runner does. Until LOCK-PORTABLE-001 (LP1), a tracked lock would also record
   Windows host facts that the Linux runs reject.

2. **Manifest row.** Each row records:
   - its id;
   - its plan §10 component and algorithm;
   - its owner (sprint and milestone);
   - its lanes;
   - its workload: generator, seed, smoke size, measure size and the kernel
     repeat count;
   - its programs: the Buk package and each baseline, with its reference name;
   - the SHA-256 of the smoke output, taken from the row's reference baseline
     when the row is added; every program of the row must reproduce it.

   A sprint adds its rows with the workloads of its MEAS table. That table is
   part of the sprint spec, so each workload is fixed before candidate code is
   measured (`optimization/benchmarking.md`).
3. **Program contract** (Buk, Rust and C alike).
   - A program takes one argument: `smoke`, `measure` or `setup`.
   - It generates its input in-process, with the shared SplitMix64 generator
     and the row's seed, or reads a pinned file from `bench/corpora/`. Reading
     is setup work, and the `setup` twin measures it.
   - It runs the kernel the declared number of times, except for `setup`, which
     generates the input only.
   - It prints one line holding a checksum of the results, and exits 0.
   - Equal standard output across languages is the row's correctness identity.
   - The `setup` twin is a calibration row. Each workload's measure size makes
     the setup twin's median at most 10% of the row's median, so the timed
     process is dominated by the kernel.
4. **Timing (G1).** `bukc measure native <buk.toml> --out <sample.json>`
   gains `--repetitions <n>` (default 1), `--warmup <n>` (default 0),
   `--run-argument <text>` (repeatable), and `--compare <name>=<executable>`
   (repeatable).
   - It builds the Buk program once, as today, and keeps the compile record.
   - It runs the warmup rounds and then `n` measured rounds. Each round runs
     the Buk executable and each compare executable once, as fresh processes.
     Round `r` starts with executable `r mod k` (rotated interleaving).
   - Each run records: wall time from process start to exit (one timer for all
     programs), process CPU time, exit code, and the SHA-256 of standard output.
   - A run is valid when every exit is 0 and every output hash equals the Buk
     program's. Otherwise the sample is `invalid`, carries no summary, and the
     command exits nonzero.
   - Each executable gets a summary: count, minimum, median, p90, maximum and
     interquartile range. Each compare median also gets its ratio to the Buk
     median.
   - The exit code never depends on timing.
   - The schema becomes `buk.measure.v2` and replaces v1 for both
     `measure native` and `measure session`; there is no v1 writer left. The two
     readers migrate in this slice: `Invoke-Measure` (`buk.measure-host.v2`
     envelope) and `tools/compile-scale.ps1`, which reads
     `runtimeWallMilliseconds`.
5. **The `bench` command.**
   `pwsh ./tools/buk.ps1 bench [-Row <pattern>] [-Lane windows|linux] [-Repetitions 11] [-Warmup 1] [-Smoke] [-CompileTime] [-Receipt <receipt.json>] [-Output <dir>]`
   - `buk.ps1` dispatches through `Invoke-Bench` to `tools/bench-std.ps1`,
     the way `scale` reaches `tools/compile-scale.ps1`.
   - `-Smoke` builds every program of the selected rows, baselines included,
     runs each once at the smoke size and checks the manifest's hash, with no
     timing. It sets a new row's reference hash and precedes a measured run.
   - It holds the clone's S3 slot (`Enter-S3Slot`, `Exit-S3Slot`) for the whole
     run, so no full suite runs during measurement.
   - **Windows.**
     - It uses the verified Release build.
     - It builds the Rust baselines with `cargo build --release --frozen`
       (locked and offline), the pinned toolchain, and private `CARGO_HOME` and
       `CARGO_TARGET_DIR` directories under the output directory. One owner
       finds the Rust toolchain: `Get-RustEnvironment` moves from
       `tools/compile-scale.ps1` into a shared measurement helper,
       `tools/measurement-support.ps1`, which both tools load.
     - It builds the C baselines with the LLVM installation's clang at `-O2`
       for generic x86-64, linking the UCRT.
     - It builds each Buk program from a copy under the output directory and
       grants that copy's Std scopes the way the scale tool grants its
       programs: a probe build, then only the printed `bukc authority grant`
       commands that name the copy's manifest and `Buk.Std.*` packages
       (`ConvertTo-AdmittedGrant`, `Grant-Program`). That logic moves into the
       shared measurement helper as well, so it keeps one owner.
   - **Linux.**
     - It builds the bench image (G4) and copies the candidate with
       `New-LinuxLaneCopy`.
     - It runs the build, the container grants (E6's route), the baseline
       builds and the measurement as the lane user, with `--network none`
       for the baseline builds and the runs.
     - It moves the report out, as the lane moves its TRX files.
   - **Baselines.** Every baseline builds for generic x86-64, with no native
     CPU features, matching Buk's codegen. Rust uses `opt-level = 2`,
     `codegen-units = 1`, no LTO and `panic = "abort"`; C uses `-O2`. Buk rows
     build at `--profile o2` (plan §10).
6. **MEAS report.** `.buk/bench/<run>/report.json` (`buk.meas-report.v1`)
   and `report.md`. They hold:
   - the run id and times;
   - the candidate identity (base, tree, patch);
   - the compiler identity;
   - the lane and its facts (Scope 13) and the hardware identity;
   - the toolchains: rustc, cargo, clang, the crate versions with checksums,
     and the libc;
   - the noise policy: warmup, repetitions, rotation, one process per sample,
     and the timer;
   - one entry per row: workload, programs with source and executable hashes,
     every sample, the summaries, the ratios and the validity;
   - the calibration rows;
   - the compile-time and suite-time records (item 8);
   - the comparison with the previous run of the same row under `.buk/bench/`
     on the same lane and hardware identity, when one exists, as a ratio with
     no threshold;
   - the nonclaims: whole-process timing, a single machine, a shared host, and
     AVX2 libc routines against SWAR code (plan §10: a gap is expected).
7. **Never a gate, and manual.**
   - No profile step runs `bench`. `$script:ProfileSteps` gains no bench step,
     and the existing unknown-step refusal rejects a profile that names one.
   - `validate`, `land`, `publish` and `train` never read a bench report.
   - A run is a manual qualification run. The coordinator records it for a
     sprint by committing its `report.md`, with the JSON's SHA-256, under
     `roadmap/assessments/meas/`. Tests and validation never write tracked
     files, and neither does `bench`.
   - There is no scheduled job, task-scheduler entry or CI hook.
8. **Compile and suite time** (plan §7.5).
   - `-CompileTime` runs the scale tool's bsum cells (`scale -Workloads bsum`)
     in the same session. That gives bsum warm, and bsum cold, which compiles
     the Std closure with an empty cache. The report embeds their summary;
     the measuring owner is not duplicated.
   - `-Receipt` reads the TRX files that a named S3 receipt references and
     records each lane's suite duration.
9. **Smoke test.** `BenchSmokeTests` (F#) builds every Buk program of the
   manifest at `o2` and checks that its `smoke` output hash equals the
   manifest's. It runs on both lanes, with no timing. Its suite-time cost is
   recorded in the landing report. The baselines need the bench toolchains,
   so `bench -Smoke` checks them instead.
10. **Baselines this slice pins, and its own rows.** These are plan §10's
    baselines, with the sprint whose MEAS rows first use each one.

    | Plan §10 component | First MEAS rows (plan §5) | Pinned baseline |
    | --- | --- | --- |
    | Unstable sort; stable sort | STD-CORE-001 M4; STD-MEMORY-001 M5 | Rust `sort_unstable` (ipnsort); `slice::sort` (driftsort) |
    | Binary search | STD-CORE-001 M4 | none in plan §10; recorded alone |
    | Byte search | STD-CORE-001 M4 | `memchr` crate (`memchr`, `memmem`); glibc `memchr` and `memmem` (Linux); UCRT `memchr` (Windows) |
    | UTF-8 | STD-CORE-001 M4 | Rust `str::from_utf8` |
    | Integer text | STD-CORE-001 M4 | `itoa`; Rust `str::parse` |
    | Hashing | STD-CORE-001 M3 | `foldhash`; Rust `DefaultHasher` (SipHash-1-3, for context) |
    | System | STD-MEMORY-001 M1 | C `malloc` (glibc; UCRT) |
    | Arena | STD-MEMORY-001 M3 | `bumpalo` |
    | List | STD-MEMORY-001 M5 | Rust `Vec` |
    | Shared/Weak | STD-MEMORY-001 M7 | Rust `Arc` |
    | Mutex, RwLock, Once, Condition | STD-SYSTEM-001 M3 | Rust `std::sync` |
    | Unicode | STD-TEXT-001 M2 | ICU4X (`icu_segmenter`, `icu_normalizer`, `icu_casemap`, with compiled data); `unicode-segmentation` |
    | Float text | STD-TEXT-001 M4 | `ryu`, `fast-float`; glibc `snprintf` and `strtod`; UCRT `snprintf` and `strtod` |
    | HashMap | STD-COLLECTIONS-001 M1 | `hashbrown`; Abseil per G6 |
    | OrderedMap, Deque, PriorityQueue | STD-COLLECTIONS-001 | Rust `BTreeMap`, `VecDeque`, `BinaryHeap` |
    | JSON | STD-DATA-001 | `serde_json`; the corpora `twitter.json`, `canada.json` and `citm_catalog.json` |
    | Random | STD-DATA-001 | `rand` with `SmallRng` (xoshiro256++) |

    - The vendored crates are `hashbrown`, `foldhash`, `ryu`, `fast-float`,
      `serde_json`, `bumpalo`, `memchr`, `unicode-segmentation`, `rand` and the
      ICU4X crates above, with their dependencies (`serde` and `itoa` among
      them). Each is pinned in `Cargo.lock` and keeps its license files. A
      NOTICE in `bench/baselines/` lists them, and the corpora record their
      sources and licenses.
    - The Rust toolchain is a pinned stable release, 1.81 or later (ipnsort and
      driftsort), recorded in `rust-toolchain.toml`.
    - UCRT before Windows 10 2004 (build 19041) rounds exact ties away from
      zero. On an older host a UCRT float-text program fails its smoke hash, so
      its runs are recorded invalid rather than compared.
    - This slice's own rows are `process.null`, which measures process start
      for each language, and `span.sum`, S18's span-sum kernel. Each has a Buk
      program, a Rust program and a C program, and both run end to end on both
      lanes now. Each sprint adds its MEAS rows (item 2): the Buk program, and
      baseline programs over the pinned sources above.

### Lanes

11. **Non-root Linux lane (G2).**
    - `tools/docker/linux-x64.Dockerfile` installs as root, creates the NuGet
      cache mount point owned by the lane user, and ends with `USER 1654:1654`.
      A new named volume therefore inherits that owner.
    - `Invoke-LinuxLane` adds `--user 1654:1654` to its `docker run` arguments,
      names the NuGet volume after the user (`buk-nuget-1654`), so a volume
      created by an earlier root run is never reused, and sets `TMPDIR` to
      `/tmp` on the container filesystem.
    - A Docker Desktop bind mount of a Windows directory need not enforce Linux
      mode bits. Mode-bit fixtures therefore live under `TMPDIR`, never in the
      bind-mounted lane copy, and the lane probes that `TMPDIR` enforces them.
12. **Pinned image (SR24).**
    - The `FROM` line carries `@sha256:<digest>`. `Invoke-LinuxTest` refuses a
      Dockerfile whose `FROM` has no digest.
    - Every other download names a version and is checked against a hash
      recorded in the Dockerfile: the apt package set (an Ubuntu snapshot
      timestamp), the .NET SDK archive, the PowerShell tool, and, in the bench
      image, `rustup-init` and the toolchain.
13. **Lane facts.**
    - The `linux-native` evidence gains `laneFacts`:
      - `user` (uid and gid), refused when uid is 0;
      - `kernelRelease` (E6);
      - `glibc`, refused below 2.34;
      - `requiredGlibc`: the highest `GLIBC_` symbol version the lane's built
        executables need (from their dynamic symbol table), refused above the
        lane's own glibc;
      - `ipv6Loopback`;
      - `modeBitsEnforced`, refused when false;
      - `baseImageDigest`, refused when absent;
      - `imageIdentity`;
      - `ioUring` (E6).
    - The host `tests` evidence gains `osBuild` (refused below 17763, which is
      Windows 10 1809 / Server 2019), `ipv6Loopback` and `conpty`.
    - Receipt verification requires these facts for `advanced-concurrency`.
    - Facts reach tests through environment variables that the harness sets for
      the test process, starting with
      `BUK_LANE_IPV6_LOOPBACK=available|unavailable`.

### Probes and fixtures

14. **IPv6 probe (G3).** The probe runs before tests on each lane. It binds a
    TCP listener on `[::1]:0`, connects to it and exchanges one byte; the
    container runs with G3's sysctls. A test that needs IPv6 loopback reads the
    fact:
    - when it is available, the operation must succeed;
    - when it is not, the test asserts the documented typed failure, which
      STD-PLATFORM-002 owns, and the receipt names the fact.

    Nothing skips (async plan §5).
15. **ConPTY fixture.** `ConsoleFixture` in `tests/Buk.Tests` starts an
    executable attached to a pseudo console:
    - `CreatePseudoConsole` at a fixed size, `STARTUPINFOEX` with
      `PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE`, and input and output pipes;
    - it drains output on its own thread from start to finish, so
      `ClosePseudoConsole` never blocks on an undrained pipe;
    - it takes a scripted input sequence of UTF-8 bytes and named control
      events (Ctrl-C, Ctrl-Z; Ctrl-Break through win32-input-mode input or
      `GenerateConsoleCtrlEvent` from a helper attached to the pseudoconsole),
      and can close the pseudoconsole while the child runs;
    - it returns the raw VT byte stream and a plain-text rendering: control
      sequences removed and CR LF normalized.

    Its self-test uses a Buk fixture program that declares its own
    `GetStdHandle`, `GetConsoleMode` and `WriteConsoleW` externs. Under the
    fixture, `GetConsoleMode` succeeds and a non-ASCII string written with
    `WriteConsoleW` renders exactly. With redirected output, the same program
    reports no console. The tests carry `Platform=windows`.

    A Linux pty fixture (`openpty`, the child on the replica, the same scripted
    input and draining) serves STD-PLATFORM-002's Linux console rows.

### Review tier and cleanup

16. **Review tier.**
    - `Get-ReviewTier` (`tools/harness-state.ps1`) adds `tools/bench-std.ps1`
      and `tools/measurement-support.ps1` to the measurement tools, beside
      `compile-scale.ps1`, and `Invoke-Bench` to the non-gate `buk.ps1`
      functions. It classifies `bench/**` as A, like `tests/`.
    - The Dockerfiles, `Invoke-LinuxTest`, `Invoke-LinuxLane` and the lane
      evidence code stay C.
    - The harness self-tests pin both sides.
17. **Cleanup.** `Invoke-ArtifactClean` lists `.buk/bench` runs past the
    retention period, like the other generated directories.

## Out of scope

- Any nightly, scheduled or CI job. NIGHTLY-001 is neither a dependency nor
  implemented here.
- Wall-clock thresholds of any kind, including "flag a 10% slowdown".
- In-process benchmarking (`Bench` in Std.Testing.Host, STD-DATA-001); this
  slice times whole processes.
- IR-shape (STR) assertions. Each sprint writes them with the existing
  optimization test helpers.
- Recording format for EXH and stress full sweeps (SR3: the coordinator
  records them; the test owners define the sweeps).
- MEAS rows for components that do not exist yet; each sprint adds its rows
  and their programs (Scope 2 and 10).
- Abseil `flat_hash_map`, unless the owner chooses G6 (a).
- Darwin and ARM64 lanes; the remaining LINUX-LANE-001 scope.

## Acceptance

1. The Linux lane runs as uid and gid 1654, and its evidence records them. In
   `Test-LinuxLane` with docker stubbed, a run without `--user`, or a probe
   reporting uid 0, is refused.
2. Under `TMPDIR` in the container, a file with mode 000 cannot be opened for
   reading (EACCES), and `modeBitsEnforced` is true. A fixture that reports
   false is refused.
3. The Dockerfile's `FROM` carries a digest, and `Invoke-LinuxTest` refuses a
   fixture Dockerfile without one. The evidence records `baseImageDigest` and
   `imageIdentity`.
4. The evidence records `kernelRelease`, `glibc` (at least 2.34),
   `requiredGlibc` (not above `glibc`) and `ipv6Loopback`. A fixture with
   glibc 2.33, a `requiredGlibc` above the lane's glibc, or any fact missing,
   is refused by receipt verification. The host evidence records `osBuild`,
   `ipv6Loopback` and `conpty`, and a build below 17763 is refused.
5. The IPv6 probe runs on both lanes. With G3's sysctls, the container reports
   `available` on the reference host. A test process sees
   `BUK_LANE_IPV6_LOOPBACK`, and a fixture test asserts the behavior that
   matches the fact.
6. The ConPTY self-test passes: console mode is present, the non-ASCII string
   renders exactly, scripted BMP and astral input and Ctrl-C, Ctrl-Z and
   Ctrl-Break reach the child, closing the pseudoconsole while the child runs
   ends it without a hang, and the redirected control has no console. These
   `Platform=windows` tests appear executed and passed in the receipt. The
   Linux pty fixture passes the same input rows.
7. `bukc measure native` with `--repetitions 3 --warmup 1 --compare
   null=<executable> --run-argument measure`:
   - writes `buk.measure.v2` with 3 samples per executable in rotated order,
     the warmup excluded, and the summaries and ratios;
   - with a compare executable whose output differs, records `invalid` and
     exits nonzero;
   - with a compare executable that is ten times slower, exits 0 and reports
     the ratio;
   - rejects 0 repetitions, a missing compare path and a malformed
     `name=path` with CLI diagnostics.
8. `tools/compile-scale.ps1` (its `-SelfTest`) and `Invoke-Measure` read
   `buk.measure.v2`. No v1 writer remains.
9. `bench -Lane windows` and `bench -Lane linux` produce a MEAS report for the
   fixture rows. Every field of Scope 6 is present, the calibration rows are
   included, and the Linux baselines build and run with `--network none`.
10. `bench` holds the S3 slot: a concurrent `validate` waits and names it as
    the holder.
11. No gate reads MEAS. A profile that names a `bench` step is refused. A
    `validate` run does not open `.buk/bench`. `bench` writes no tracked file.
12. The fixture rows' Buk programs build and match their smoke hashes on both
    lanes (`BenchSmokeTests`). `bench -Smoke` on both lanes builds their Rust
    and C programs offline, and each matches its row's smoke hash. On both
    lanes, one Rust probe that uses every vendored crate builds with the pinned
    toolchain and no network, and one C probe links the libc functions Scope 10
    names for that lane.
13. `Get-ReviewTier` classifies `bench/` paths, `tools/bench-std.ps1`,
    `tools/measurement-support.ps1` and a `buk.ps1` change confined to
    `Invoke-Bench` as A. It classifies `tools/docker/linux-x64.Dockerfile` and
    a change to `Invoke-LinuxLane` as C.
14. `clean` lists stale `.buk/bench` runs, and `clean -Apply` removes them.

## Tests

| ID | Type | Covers | Lanes |
| --- | --- | --- | --- |
| T1 | HAR | Acceptance 1–4: non-root user, mode bits, digest, lane facts and their refusals (`Test-LinuxLane`, receipt fixtures) | Windows |
| T2 | NAT | Acceptance 1, 2 and 4: the lane's real facts (`Platform=linux`), including the mode-bit probe under `TMPDIR` | Linux |
| T3 | NAT | Acceptance 5: IPv6 probe and the environment fact in a test process | both |
| T4 | NAT | Acceptance 6: ConPTY fixture self-test and redirected control (`Platform=windows`) | Windows |
| T5 | UNIT (F#) | Acceptance 7: `measure native` v2 options, rotation, validity, ratios, CLI refusals | both |
| T6 | HAR | Acceptance 8, 10, 11 and 14: v2 readers, the S3 slot, MEAS never a gate, cleanup | Windows |
| T7 | HAR | Acceptance 13: review-tier classification of bench paths and lane paths | Windows |
| T8 | DIF (F#) | Acceptance 12: `BenchSmokeTests`, Buk programs against the reference smoke hash | both |
| T9 | DIF | Acceptance 12: `bench -Smoke` on the fixture rows' baselines; the offline Rust and C probes; a recorded manual run | Windows, Linux |
| T10 | MEAS | Acceptance 9: a manual recorded run of the fixture rows on both lanes; recorded, never a gate | Windows, Linux |

Each new F# test file gets its `development/test-affinity.json` rule.

## Std use

None in `lib/`. The bench programs are reference Buk: they follow the Buk
source standards and use only public Std APIs, so each one is also an API-shape
check for its sprint.

## Documents and ledgers to update

- `development/validation-policy.md`:
  - the Linux lane paragraph: non-root user, pinned image, lane facts and their
    refusals;
  - "Measurement and qualification … run as the nightly job" becomes SR3's
    manual recorded runs, never a gate;
  - `bench` holds the S3 slot.
- `development/testing-strategy.md` and `development/test-suite-mapping.md`:
  MEAS and the smoke test, lane facts in tests, the IPv6 rule and the ConPTY
  fixture.
- `development/slice-review-policy.md`: the measurement tools list.
- `optimization/benchmarking.md`: the layout, program contract, baselines,
  noise policy and report format.
- `compiler/services-tooling.md`: the `measure native` options and
  `buk.measure.v2`.
- `bench/README.md` (new).
- No capability ledger changes state.

## Flagship use

bsum's cold and warm build times become the first compile-time rows of a MEAS
report (`bench -CompileTime`, plan §7.5). bsum's source does not change.
