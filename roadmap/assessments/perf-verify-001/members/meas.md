# PERF-VERIFY-001 member MEAS: completion matrix

Member MEAS of the Sprint 3 integration wave (T3.16, then T3.15). Branch
`slice/perf-verify-001-meas`, base `efbff990`. Spec:
[PERF-VERIFY-001](../../../slices/PERF-VERIFY-001.md) T3.15, T3.16; binding
rulings: [plan §10.1, §10.4](../../../compiler-performance-plan.md) and the
coordinator journal rulings R1, R2, R14, R15. Tier: A (measurement tool) and B
(client); the sprint is C. Time numbers are indicative: seven writers share one
8-core machine (R1, R2).

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`,
`killed`, `skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`,
`out-of-scope(<reason>, <spec>)`.

## Design note (Phase A, written before any build)

### T3.16(a) host measurement route (`tools/compile-scale.ps1`, `tools/generate-scale.ps1`)

Mechanism found at `efbff990`: each round uses a fresh private store and key,
but the warmed host keeps content-keyed products in memory
(`LibraryCompilationMemo.obtainProduct`: `library-cache-hit`,
`executable-cache-hit`). Every round repeats one edit, so after round 0 an edit
is a memory hit: the Sprint 2 gate run `perf-s2/gate-s2/scale-host-50k` shows
`edit` r0 with `executable-cache-miss`, `executable-store-miss` and
`compile-consumer`, `sf-bind`, `sf-hir-lower`, `sf-mir-lower`, `llvm-emit` (32.3 s),
and `edit` r1 with only `executable-cache-hit` and `library-cache-hit` (0.56 s).
The host oracle `exeHits + exeMisses = 1` accepts that. A memory hit replays
request-work charges (`Query.ReplayWork`), not timing spans, so the compile spans
are a sound proof of real work. The `dependency-warm` oracle requires root
compile spans, which the host serves from memory, so bsum fails it.

Design:
1. **Per-round edits (one recipe, every route).** An edit's content is a pure
   function of (seed, round): `Get-EditTag $Round $Width` encodes
   `(Seed + Round) mod 26^Width` in lowercase letters, so rounds 0..20 are
   pairwise distinct for any width ≥ 1. The recipes keep their kind and size:
   - bsum private: the heading `"bytes"` becomes `"o" + tag(4)` (was `"octet"`);
     the runtime oracle expects that word, so the run proves which round's
     executable ran.
   - bsum/Weave public: `export func PerfPublicProbe<Tag>(): i32 { return 0; }`
     appended to Std.Kernel (a new Kernel interface each round).
   - Rift private: `"equal"` becomes `"s" + tag(3)`; Rift public:
     `ReadUpTo` becomes `ReadAtMost<Tag>` in Std.IO and its consumers.
   - Weave private: the separator `" "` becomes `tag(1) + " "` (was `", "`).
   - std (Kernel private, behaviour-preserving, interface unchanged): the
     PlanPadding comparison flip stays and its body gains a round constant,
     `padding = width - length + K - K;` with `K = 1 + (Seed + Round) mod 1000`,
     so the edited body itself differs semantically per round (a comment-only
     difference would be defeated by future body-level reuse, PERF-IDENTITY-001
     T4.10). Fallback if the run copy refuses it: a round comment, recorded.
   - Generated program (scale, Buk and Rust): `generate-scale.ps1` gains
     `-Edits <n>` and writes `edit/<k>/<path>` with leaf constant `+ d_k`, where
     `d_1 < d_2 < ...` are the first deltas whose totals differ from the base and
     from each other (deterministic skip); `scale.json` schema
     `buk.compile-scale-program.v2` lists `edits[]` (replacement, expected stdout,
     expected exit). Round r uses edit r (`-Edits = Repeat + 1`).
   - Program objects carry per-round variants (`privateFiles[r]`,
     `publicFiles[r]`, oracle words), `Set-ProgramSource -Round`, and the frozen
     inputs key `base` / `<state>-r<round>`; session edits read the round's
     variant directory.
2. **Host-aware oracle table.** `Get-ScenarioPremise` (one table, every route):
   `warm-process` = cold, dependency-warm, prepared (memory hits accepted;
   dependency-warm requires root compile spans only when the root executable
   missed); `unchanged` = warm, unchanged, missing-output (executable hit
   required, as today); `edit` = edit, private-edit, public-dependent,
   std-private-edit (must compile: root edits require no executable memory or
   store hit, one executable store miss and the root compile spans; the std edit
   requires exactly Kernel missing, `Assert-CacheSplit` as today, plus the
   dependency compile spans `sf-bind`, `sf-mir-lower`, `llvm-emit`). The checks
   move from `Measure-BukNative` into one function `Assert-ScenarioWork`.
3. **Edit identity proof.** Each edit sample records `editIdentity` (SHA-256
   over the round variant's changed files); after the rounds the run fails unless
   every (program, compiler, edit scenario) has pairwise distinct identities
   across all rounds including the warm-up. The route record (`host <pipe>` per
   sample, R56) and the discarded round 0 stay.
4. **Self-test** (`Test-HostEditRoute`, called by `Invoke-SelfTest`; kept apart
   from the pathology region DENSE edits): distinct per-round content and oracle
   words for every dogfood recipe and the generated program (with
   `-RepositoryRoot`), the premise table pinned as text, acceptance of memory hits
   for cold/dependency-warm/prepared, rejection of a memory-hit edit row
   (`executable-cache-hit` on `edit`, no compile spans on `private-edit`, Kernel
   memory hit on `std-private-edit`), and rejection of a repeated edit identity.
5. `harness-test -WithCompiler` (`Test-ScaleWorkloads`, the real 1k `-ViaHost`
   run) additionally asserts the edit row compiled and its identities differ
   between rounds 0 and 1.

Not mine: the `BUK_LLVM_VERIFY_EACH` entry of the recorded-environment list
(POLICY) and the pathology generator (DENSE).

### T3.16(b) SGC1 (`src/Buk.Client`)

Default (pending the coordinator's A/B ruling with `GO`): the one effective
environment of R47 splits in two. `ClientRoute.useServerGcUnlessSet` (which
mutated the client's own process environment before the snapshot) is deleted.
The request/one-shot environment is the client's environment less its control
variables; the host-start environment is that plus `DOTNET_gcServer=1` unless
the name is set (platform comparer), computed by one pure function
`ClientRoute.hostStartEnvironment` and passed explicitly to `HostLaunch.start`
(Windows: an explicit sorted UTF-16 block with `CREATE_UNICODE_ENVIRONMENT`;
Linux: `ProcessStartInfo.Environment` replaced by it, for the `setsid` and the
direct start). Receipt key: the compiler never reads `DOTNET_*` (no reference
under `src/` outside `Buk.Client`); the link receipt key hashes the request's
environment less `LINK`/`_LINK_` (`NativeBuild.linkerRequest`), and the
host-start-only variable never enters a request, so both routes still key
equally (one-time key change against Sprint 2, where both carried
`DOTNET_gcServer=1`: stale receipts miss once and relink). Tests:
`the host request and the one-shot child see the same environment` (no
`DOTNET_gcServer` unless preset), a new in-process test of
`hostStartEnvironment` (absent adds `1`, preset `0` kept, other names
untouched), and the real `HostLaunch` test (host `1`, one-shot fallback child
empty: fails before the change). `scale`: `Get-EffectiveGcMode` client =
workstation, host = server (host start, SGC1), direct = workstation; route
policy text. Docs: `compiler/incremental-compilation.md` client paragraph, file
headers, `status/compiler-architecture.json` client row; SGC1 decision-log row
with the coordinator's wording. If the ruling re-adopts, the client is unchanged
and only the record is written.

### T3.15 Linux lane

After T3.16: `linux-test -Slice native` and one run with
`-Filter "Slice=client|Category=CompileHost|Category=RequestInputs|Category=LinkReceipt|Category=StoreIndex|Category=LibraryCache|Category=PreparedStd"`
(one container build each; counts per filter from the TRX by trait), one at a
time, in the background, timed. On a failure: the same filter at `efbff990` in a
throwaway detached worktree `F:/Buk-worktrees/perf-s3-meas-exp` for the base
set; failures outside it fixed at their PERF-PRODUCTS-001 owner with a
regression, or a bug-slice stub. `bukc prepare` and `grants` in the container:
covered by `Category=PreparedStd` if those tests run them; otherwise QUESTION
(the lane issues a fixed grant list, `Invoke-LinuxLane`).

### Risks

- Per-round recipes change every route's fixtures (one recipe, greenfield);
  historical one-shot rows used "octet"/", "/"same": same kind and size, so the
  rows stay comparable; baseline-compiler pairing compares the same round's
  content.
- The 50k program's distinct deltas: generator throws only if no deltas exist
  (deterministic skip), checked at the parent for sizes 1000 and 50000, seed 1.
- Docker runs are heavy (container `build -Full`); one at a time.

## Completion matrix

| ID | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| A.1 | T3.16(a) per-round distinct private and public edits for bsum (and Rift, Weave) | done | `Get-DogfoodEdit`; real run `scale -Workloads bsum,std,scale -Sizes 50000 -Repeat 2 -OrdinaryBuilds -SkipRust -ViaHost -Output .buk/perf/scale-meas-host` at `46ad4eb9` (4 min 58 s, shared machine): bsum `private-edit` identities `a4fdc62f`, `2178f1c3`, `0e88e84c` and `public-dependent` `3e9f3bb0`, `93114f7b`, `5c89afa5` (r0–r2), each with its round's heading word checked by the runtime oracle; self-test rounds 0, 1, 2, 20 for bsum, Rift, Weave | recipe changed on every route (ruling R24 Q2): bsum heading `"bytes"` → `"o"+tag4` (was `"octet"`), Rift `"equal"` → `"s"+tag3` (was `"same"`), Weave separator `tag1+" "` (was `", "`), public probe `PerfPublicProbe<TAG4>`, Rift `ReadAtMost<TAG3>`; same kind and size |
| A.2 | T3.16(a) per-round distinct edit for the generated 50k program (Buk and Rust) | done | `generate-scale.ps1 -Edits n` (schema `buk.compile-scale-program.v2`, `edits[]`, deltas with pairwise distinct totals); real run: `buk-50000` `edit` identities `619fa37a`, `78bf8ab2`, `e762e387`; harness `Test-ScaleGenerator` (3 distinct variants and outputs, Buk = Rust outputs) | `compile-scale` asks for `Repeat + 1` variants; round r applies variant r + 1 |
| A.3 | T3.16(a) per-round distinct Std.Kernel private edit for `std` | done | real run: `std-private-edit` identities `401af6fd`, `6181c5b4`, `fba26096`, each exactly one library store miss (Kernel), `leaf-parse-bind`/`leaf-mir-lower`/`llvm-emit` ran, root executable a memory hit (ECUT1) | edit: PlanPadding flip plus `+ K - K`, `K = 1 + (Seed + round) mod 1000`; the run copy compiles it (2.15–2.27 s) |
| A.4 | Host-aware oracles: memory hits accepted for cold, dependency-warm, prepared | done | `Get-ScenarioPremise`/`Assert-ScenarioWork`; real run: bsum and std `cold`, bsum `dependency-warm`, std `prepared`, 50k `cold` served from host memory and accepted (r1, r2); self-test accepted cases | at `efbff990` bsum `dependency-warm` failed its oracle on the host (gate finding) |
| A.5 | Edit rows require real work; a memory-hit edit row fails the run | done | real run: all 12 edit rows (r0–r2) compiled: root edits `executable-store-miss` 1, no `executable-cache-hit`, `compile-consumer`, `sf-bind`, `llvm-emit` > 0 (50k `edit` 50.2 / 53.4 / 55.5 s; bsum `private-edit` 1.46 / 1.55 / 1.46 s; `public-dependent` 7.09 / 6.98 / 7.19 s with 6 library misses); `Assert-DistinctEdits` passed; self-test rejects 12 cases (memory-hit `edit`/`private-edit`/`public-dependent`, store-hit root edit, span-less edit, Kernel memory hit on `std-private-edit`, a repeated edit identity) | failed hypothesis: the std oracle first required `sf-*` spans; Kernel (no dependencies) compiles through `leaf-*` spans (smoke run at `3eec1de8` failed `std-private-edit omitted sf-bind`); fixed in `46ad4eb9` with alternatives |
| A.6 | Route record per sample and discarded warm-up round kept | done | real run: every sample `hostRoute = host buk-S-1-5-21-…`, one `hostProcessId` 46188; round 0 in `warmupSamples`; the run stopped its host (no `bukc-host` process afterwards) | |
| A.7 | `-SelfTest` pins per-round distinct edits, the oracle table, memory-hit edit rejection | done | `Test-HostEditRoute` and the recipe block of `Invoke-SelfTest`: `harness-test` at `3eec1de8` `PASS scale host edits: …` and `PASS compile-scale self-test` (7 min 45 s, exit 0) | `Set-ProgramSource` round trip added in `46ad4eb9` (A.9) |
| A.8 | Real run: every edit row compiled, per-round edit identities distinct | done | A.5, A.6; summary table in `.buk/perf/scale-meas-host/summary.txt` (indicative): 50k edit median 54.44 s, bsum private edit 1.50 s, Kernel edit → bsum 2.25 s, bsum unchanged 0.08 s | indicative (R2); gate rows 1a–1d are the coordinator's on Sprint 2's compiler after landing; the 50k edit here exceeds Sprint 2's warm-up 32.3 s on a loaded machine (GC pause 13.4 s median) |
| A.9 | `harness-test` and `harness-test -WithCompiler` (real 1k `-ViaHost`) | done | `harness-test -WithCompiler` at `46ad4eb9` (12 min 25 s, exit 0): `PASS scale host edits`, `PASS compile-scale self-test` (recipe rounds and the `Set-ProgramSource` round trip), `PASS scale workloads: … through the compile host (a new edit per round, compiled)`, `PASS harness-self-test` | `Test-ScaleWorkloads` asserts the timed edit's identity differs from the warm-up's and that it ran `compile-consumer` without `executable-cache-hit` Rerun at `82e01779` content (g2): `harness-test` exit 0 (9 min 26 s; includes the dot-sourced `compile-scale.ps1 -SelfTest`) and `harness-test -WithCompiler` exit 0 (11 min 6 s; the real 1k one-shot and `-ViaHost` runs); no `bukc-host` process left afterwards |
| B.1 | SGC1 A/B outcome | done | ruling R19: interleaved quiet A/B (ABBA, N = 5 per arm, direct bsum): unchanged +8.1%, the rule fires | implemented as the default |
| B.2 | Client: host start keeps server GC; one-shot child and forwarded request do not | done | `79eacabc`: `ClientRoute.hostStartEnvironment` (deleted `useServerGcUnlessSet`), `HostLaunch.start … environment` (Windows explicit Unicode block, Linux `ProcessStartInfo.Environment`); `Slice=client` 25/25 TRX `799833073e0348679e51425554918ed5` | a user-set `DOTNET_gcServer` passes through unchanged on every route |
| B.3 | Receipt key unaffected; one-time change against Sprint 2 | done | no `DOTNET_` read under `src/` outside `Buk.Client` (grep at `efbff990` and `79eacabc`); the link receipt key hashes the request environment less `LINK`/`_LINK_` (`NativeBuild.linkerRequest`); the host-start-only variable never enters a request | one-time receipt-key change: Sprint 2 clients put `DOTNET_gcServer=1` into every request environment; now it is absent unless the user set it, so a completed-link receipt written by a Sprint 2 client misses once and relinks (both routes still key equally) |
| B.4 | Client tests updated and new (`Slice=client`) | done | `the host request and the one-shot child see the same environment` (no `DOTNET_gcServer` unless preset), new `only the host start environment adds server GC unless the user set it`, `HostLaunch starts the host detached …` (host `1`, one-shot fallback child empty; at the parent the same test asserted and observed `1` for the child, so the new assertion fails there): 25/25, TRX `79983307` | |
| B.5 | `scale` GC labels and route policy | done | `Get-EffectiveGcMode`: client and direct `workstation (runtimeconfig)`, host `server (host start, decision SGC1)`; self-test pins it; real run records `server (host start, decision SGC1)` | |
| B.6 | SGC1 decision-log row, plan §7 row, docs | done | R19 sentence appended to `development/decision-log.md` SGC1 and the plan §7 SGC1 row; `compiler/incremental-compilation.md` host and client paragraphs | the architecture row (`server GC, ruling R8`) stays true for the host start |
| B.7 | Flake: `HostLaunch starts the host detached …` failed once under load on POLICY's run (fixed 10 s `WaitForExit`, host lifetime a fixed 4 s sleep) | done | `b4227baa`: the recorder as `host` runs until the test creates `BUK_RELEASE` (bounded at 120 s, 200 ms polls); the test snapshots the serving host, releases it, asserts the snapshot found it and waits for its exit with a 120 s bound: no fixed sleep, no weaker assertion. Windows `Slice=client` plus `LibraryArtifactCacheTests` 70/70 (TRX `abc0359c3e5449ea8146255c3216b43b`); later Windows runs below pass it again | reported by the coordinator; the old 4 s host lifetime also made `serving.Length = 1` race a slow client return; on Linux the test is skipped (Windows-only) |
| C.1 | `linux-test -Slice native` | done | g1 branch `9a67d598`: 677 executed, 626 passed, 51 failed (35 min); base `efbff990`: 677, 629 passed, 48 failed (32 min). g2 at `59f9831a` (after C.4, C.6): **680 executed, 664 passed, 16 failed, 0 ETXTBSY**, lane 31 min 24 s (image, restore, full build 175 s, grant, tests 264 s). The 16: the 13 pre-existing base cases of C.3 plus 3 LibraryArtifactCacheTests expectations the fixes unmasked (C.7, fixed in `6a31e2a2`) | the lane throws on any failure, so the remaining base set keeps it red; logs `linux1.log`, `linux-base1.log`, `linux2.log` (g1/g2 scratchpad), TRX inside the deleted lane copy |
| C.2 | Linux classes: `Slice=client`, `Category=CompileHost`, `RequestInputs`, `LinkReceipt`, `StoreIndex`, `LibraryCache`, `PreparedStd` | done | at `6a31e2a2`: **130 executed, 123 passed, 5 skipped (Windows-only client/end-to-end cases), 2 failed**, lane 30 min 15 s (tests 199 s). Both failures CompileHost (Sprint 2 paths): `each request finds its linker on its own PATH` (product, C.8) and `requests for two workspaces queue and both equal one-shot` (test picked `*.exe`, C.8); fixed after the run and green on Linux in C.10 (R54). `ArtifactStoreIndexTests` journal case passed in both g2 runs (C.9) | PreparedStd (incl. `bukc prepare` cases) and LibraryCache (incl. `bsum reuses its Std graph …`, 9 store hits) pass on Linux after C.4 |
| C.3 | Base set at `efbff990` and its causes | done | deterministic in both g1 runs (34 by name; g1's 32 was a miscount, `ResidualReplacement set-small` was ETXTBSY in both): (a) 18 LibraryArtifactCacheTests, (b) 2 PreparedStd, (c) `POSIX startup …` = Sprint 2 store identity or Linux-incorrect fixtures, all fixed (C.4, C.5b, C.7); **pre-existing, recorded with cause (not Sprint 2 paths):** 10 NativeCallableTests (`typed callable handoffs` x4, `MapError` x3, `Scope` x2, `transferred callable captures`): test vendor `thread.c` calls Windows-only `HeapAlloc` (tests since `08b34f00`/`f60dea42`, 2026-10-06/07); 2 NativeCollectionTests interpolation cases: vendor `runtime.c` redefines `malloc` over `HeapAlloc` (FLOAT-001/INTERP-001 `be54b458`); `FiniteScalarNativeTests.Hash mixes HashState seed policy …`: compiler LLVM text (`getelementptr inbounds nuw`) assembled by the container's older clang (oracle since `b64b8903`) | the pre-existing 13 stay red on the lane; no run at `9a180efa` needed (each cause read from the failure and the test source) |
| C.4 | Linux store identity (R48 step 1) | done | `128e0133`: `CompilerBuildIdentity.depsFiles` splits `APP_CONTEXT_DEPS_FILES` on `;` (the host joins it with `;` on every platform; `Path.PathSeparator` is `:` on Linux, so the whole value read as one missing file and `hostDependencies` became `unavailable:<guid>` per process); `hostDependenciesOf` keeps the fail-closed per-process identity for an empty list or an unreadable file. Tests (LibraryCache): `host dependency manifests are listed by the host's semicolon separator on every platform`, `readable host dependency manifests yield a stable identity and unobservable ones fail closed`, `the running host's dependency manifests yield a content identity` (the Linux regression; at the parent the same observation was `unavailable:<guid>` on Linux, g1 diag2, and the cross-process cases `bsum reuses …` and PreparedStd failed with 0 hits in both g1 runs). Windows 4/4 (TRX `39de4cec…`); Linux: pass in C.1 (g2) and C.2; cross-process hits restored (`bsum reuses …` 9 hits, PreparedStd) | Windows behavior unchanged (`;` was already its separator) |
| C.5 | `bukc prepare` and `grants` in the container | done | `Category=PreparedStd` passed on Linux in C.1 g2 and C.2 (its `bukc prepare` cases run there); g1 diag1: `bukc-host prepare` of a plain library exit 0; the lane's own `bukc-host authority grant` step passed in both g2 runs. Per ruling R54 `grants` in the image is covered by the lane's own authority-grant step plus PreparedStd passing on Linux (no one-off run) | (b) `PreparedStdTests` picked the executable as the extension-less file; `Buk.Rift` has an apparent extension: now the one output with an execute bit (`59f9831a`) |
| C.6 | ETXTBSY flakes (R48 step 3, ruling R49) | done | classification: all 30 (16 branch, 14 base) fail in the test's own start of a just-built executable (25 `Helpers.run`, 3 `ResidualPayloadCases.run`, 1 `NativeWriteFailureTests`, 1 `NativeIoTests`); cause: the compiler copies the linked executable in process (R53) while other threads fork, and a child holds the inherited writer descriptor until its exec; the product's measure run (`NativeBuild` via `ChildProcess.run`) has the same race. `59f9831a`: `ChildProcess.start` retries only Linux ETXTBSY (errno 26), 8 attempts, 25 ms doubling to 400 ms (about 1.6 s), side-effect free (no child exists after the failure); `ChildProcess.run` and the four helpers use it (R49, `Helpers.run` one line in POLICY's file). Tests (RequestInputs): `only a Linux text-file-busy start failure is retried`, `a start retries while the executable is still open for writing` (Linux: Process.Start fails with errno 26 under a held writer, `start` succeeds once it is released). Linux C.1 g2: 0 ETXTBSY in 680; C.2 passes both tests; `Process.Start only inside ChildProcess` architecture rule passes (RequestInputs 14/14 on Windows) | no bug-slice stub needed |
| C.7 | LibraryArtifactCacheTests expectations unmasked on Linux | done | C.1 g2 failures once `exactlyOne` no longer hid them: `entries signed by another or a rotated key …` (expected 6 removed entries, Linux 3: completed-link receipts exist only for a closed, Windows link plan, LINK-RECEIPT-LINUX-001), `the size cap evicts …` (2 survivors on Windows, 1 on Linux, same cause), `an unusable key store …` (the malformed-key cases wrote a 0755 key directory and a 0644 key, so the R51 user-only policy answered `key-store-permissions` before the content check). `6a31e2a2`: platform-aware counts; the key directory and file made user-only on Linux. Windows `FullyQualifiedName~LibraryArtifactCacheTests` 48/48; Linux: third run (C.10) | test expectations only; product behavior is the decided one |
| C.8 | CompileHost Linux failures (C.2) | done | (a) product: `CompilationHost.findLinker` spawned `which clang` through the request PATH; a request PATH without `which` crashed the one-shot compiler (exit 134, unhandled `Win32Exception` ENOENT) and the host request failed. `82e01779`: `ChildProcess.searchPathFor` searches the request PATH in process (what `which` does: PATH entries only, relative entries against the request directory, execute bit) and `findLinker` uses it (no spawn); docs `compiler/llvm-backend.md`, `compiler/incremental-compilation.md`. Tests: CompileHost `each request finds its linker on its own PATH` (the Linux regression, failed in C.2), RequestInputs `a PATH search reads only the request PATH`. (b) test: `requests for two workspaces queue …` selected `*.exe`; now the execute-bit output off Windows. Windows seven classes 131/131 (TRX `69be90c1479d43b2b9b272268e7b402c`); Linux: C.10 | Sprint 2 path (PERF-PRODUCTS-001 T2.7(a) request PATH); Windows linker search unchanged |
| C.9 | Branch-only `ArtifactStoreIndexTests` journal `publish-failed` (R48 step 4) | done | `a journal grown by hits is compacted …` passed in C.1 g2 (native slice) and C.2 (`Category=StoreIndex`); the g1 failure was at the first `publish` of a fresh private store (`publish-failed` = an `IOException`/`UnauthorizedAccessException` around the temporary write or rename), not reproduced in two runs | recorded as a one-off; no change |
| C.10 | Third narrow Linux run (ruling R54): `Category=CompileHost`, `LibraryCache`, `RequestInputs` | done | at `82e01779`: **81 executed, 81 passed** (lane exit 0, 27 min 40 s, tests 2 min 41 s; image `sha256:127b8c80…`; TRX `.buk/test-results/7757d4524a374efc9ee4f2716721f21d`, evidence `linux-cd3ef3d3e6ab4946967638a4e47feed9.json`): C.4 identity tests, C.6 retry tests, C.7 cache expectations and C.8 linker search pass on Linux | the lane is green for these three classes |
| D.1 | `Slice=architecture` | done | at `82e01779` content: 188 executed, 188 passed (Windows) | includes the `Process.Start only inside ChildProcess` and BuildRequest rules |
| D.2 | `check` | done | `pwsh ./tools/buk.ps1 check` exit 0 at `3447e58c` (1 min 14 s): truth, links, format, build reuse, architecture, locks, diff-check | |
| D.3 | Experiment worktrees removed; no host process left running | done | `perf-s3-meas-exp` removed (`git worktree remove`), `.buk/diag` deleted, no `bukc-host`/`bukc` process running after the last run; no background task left | |
| E.1 | Review r1 F1 (P2): bsum and Weave public edits were the same Kernel edit within a round | done | `Get-PublicProbeName` derives the probe from (program, seed, round) (`PerfPublicProbe<Program><TAG>`); `Assert-DistinctEdits` also refuses one identity owned by two programs under one tool (host); the run asserts the frozen recipes up front (`Freeze-ProgramInputs` records `New-RecipeEdit`, checked before any timed work) and the samples again at the end. Self-test: `Test-HostEditRoute` pins 63 distinct probes (3 programs x 21 rounds) and the cross-program rejection (`bukc-candidate repeats an edit across programs: bsum, weave`, while the same identity under two tools passes); the recipe block asserts the bsum/Rift/Weave/std recipes of rounds 0, 1, 2, 20 across programs. The reviewer's failing probe `scale -Workloads bsum,weave -Repeat 1 -SkipRust -ViaHost -OrdinaryBuilds` now exits 0 (1 min 21 s, `.buk/perf/scale-meas-f1`): 8 edit samples, all valid, identities distinct (bsum public r0/r1 `f0a2f877`/`4b0b8185`, Weave `1dbc4094`/`23ab320b`); no `bukc-host` left; `harness-test` exit 0 (11 min 40 s) | DENSE's pathology growth-fit line untouched |
| E.2 | Review r1 F2 (P3): wall-clock bound in the retry test | done | `ChildProcess.startWith windows launch` carries the retry; `start` = `startWith (OperatingSystem.IsWindows()) Process.Start`. `only a Linux text-file-busy start failure is retried` counts attempts through an injected launch: persistent ETXTBSY exactly `StartAttempts` (8) then the same exception, Windows or any other failure 1; no clock | |
| E.3 | Review r1 F3 (P3): duplicated PATH-entry normalisation | done | one private `pathEntries` used by `candidates` and `searchPathFor`; documented that an empty PATH element (POSIX current directory) is skipped | |
| E.4 | Review r1 F4 (P3): SGC1 record columns | done | decision-log SGC1: decided-by adds the R19 one-shot revert, slice column adds PERF-VERIFY-001 T3.16(b); plan §7 SGC1 Sprint column `2, 3` | |
| E.5 | Fix evidence | done | Windows: `Slice=client` plus RequestInputTests, CompilerClientTests, LibraryArtifactCacheTests 88/88; `Slice=architecture` 188/188; `harness-test` exit 0; `check` exit 0 at `2728aaae` | |
