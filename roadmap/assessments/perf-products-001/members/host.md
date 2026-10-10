# PERF-PRODUCTS-001 member HOST: completion matrix

Member HOST of the Sprint 2 integration wave: T2.7(a) request inputs
(`BuildRequest`) and T2.7(b) the compile host (HOST1). Branch
`slice/perf-products-001-host`, base `9a180efa`. Order: (a), then (b).

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`,
`killed`, `skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`,
`out-of-scope(<reason>, <owner>)`. Time numbers are indicative (ruling R1).

## Design note (Phase A)

### Request propagation (ruling R26)

- New file `src/Buk.Compiler/BuildRequest.fs` (first file of the host layer,
  before `ChildProcess.fs`). `BuildRequest = { Arguments; WorkingDirectory;
  Environment; Output; Error; Warnings; Cancellation; UserStore }`;
  `Environment` is an immutable snapshot (`OrdinalIgnoreCase` on Windows,
  `Ordinal` elsewhere). `BuildRequest.ofProcess` (in-process callers, no user
  store) and `ofCommandLine` (the one-shot CLI, user store) are the only code that
  reads the process (`Environment.GetEnvironmentVariables`,
  `Environment.CurrentDirectory`, `Console.Out`/`Console.Error`).
- The request is explicit, never ambient (R26): `CompilationWork.Request`
  (set by `compilationWork request limits`), `CompilerSession.Request`, the
  request-first driver entries Program calls (`NativeBuild.*For`,
  `SemanticOperations.*` with `request` first, `NumericPolicyService.*For`,
  `FfiBindgen.*For`, `LibraryArtifactStore.configure request`,
  `LibraryCacheKey.directory request`, `CompilationHost.findLinker request`),
  and explicit parameters derived from it (the backend's `verifyEachPass`).
  Memo-level reads without a work (`diagnosticVerification`, `wireMemo`, store
  configuration) take the request; the memo keeps one enabled store per
  configuration key (root, cap, key directory; at most 16), never "first request
  wins". Test-facing wrappers (`NativeBuild.build`, `Service.semanticReport`,
  ...) pass `BuildRequest.ofProcess ()` explicitly, so test call sites keep their
  forms; `Service.*For` are the request-taking forms Program dispatches to.
- One route: `Program.main` = `Program.execute (BuildRequest.ofCommandLine argv)`;
  `execute request` parses `request.Arguments`, resolves path arguments against
  the request directory (`CommandLine.resolvePaths`), runs the command on a
  thread of `CommandStackBytes` and returns `Result<int, ExceptionDispatchInfo>`
  (the one-shot rethrows on the main thread as before). In JSON mode the request's
  warnings go to `TextWriter.Null`. The host calls the same `execute` with a
  request decoded from the pipe.

### Ambient reads replaced (expression-only edits outside HOST files)

| Site | Before | After |
| --- | --- | --- |
| `CompilationHost.discoverLinker` | `Directory.GetCurrentDirectory()`, `PATH` | request cwd and `PATH`; Linux `which clang` output resolved against the request cwd; memo keyed by (cwd, `PATH`) |
| `LibraryCompilationMemo.shared` | `BUK_LIBRARY_CACHE_ENTRIES` | process entry value (host: its start environment); R28 |
| `LibraryCompilationMemo.diagnosticVerification`, `key`, `executableKey` | `BUK_LLVM_VERIFY_EACH` | `BuildRequest.variable` |
| `LibraryArtifactStore.root`/`configure` | `BUK_CACHE_DIR`, `XDG_CACHE_HOME`, `HOME`, `BUK_CACHE_MAX_BYTES`; `GetFullPath value` | request values; `GetFullPath(value, request cwd)` |
| `LibraryCacheKey.directory` | `BUK_CACHE_KEY_DIR`, `XDG_CONFIG_HOME`, `HOME` | request values |
| `NativeBuild.hardwareIdentity` | `PROCESSOR_IDENTIFIER` | request value |
| `NativeBuild`, `SemanticOperations`, `NumericPolicyService`, `PackageCompilation`, `FfiBindgen` command entry wrappers | `CancellationToken.None` | `request.Cancellation` (R29) |
| every `Path.GetTempPath()` (Program, NativeBuild staging/package, PackageCompilation, NumericPolicyService, SemanticOperations) | process `TMP`/`TEMP`/`TMPDIR` | `BuildRequest.temporaryDirectory request`: the platform rule over the request environment (Windows `TMP`, `TEMP`, `USERPROFILE`, Windows directory; Linux `TMPDIR` else `/tmp/`), pinned equal to `Path.GetTempPath()` for the process environment (R29) |
| `FfiBindgen.injectedAuthorityKey` | `BUK_AUTHORITY_SIGNING_KEY` | request value |
| `LlvmModule.verifyEachPass` (Buk.Backend.Llvm) | `BUK_LLVM_VERIFY_EACH` | explicit `verifyEachPass` parameter of the `Backend.*Verified*` family (the compiler route); the raw-plan family (test-only) passes `false` (R29) |
| `Program` | `Environment.CurrentDirectory`, `Console.*` | request cwd and writers |
| `ChildProcess.run` | inherits process environment, cwd and `PATH` search | exactly the request environment; working directory defaults to the request cwd; a bare program name is resolved against the request (Windows: `CreateProcess` order with the request cwd and `PATH`, `.exe` appended; Linux: .NET's order) and an unresolved name fails with .NET's own message text |

### Argument paths

Path-valued arguments are made absolute at the entry against the request cwd
without normalization (`Path.Join(cwd, value)`; root-relative `\x` joins the
cwd's root; empty, whitespace and fully qualified values unchanged), so every
later `GetFullPath` sees the same path a process with that cwd would. Paths:
each command's manifest (for `explain`/`facts` the last positional), `explain
api <before> <after>`, `ffi bindgen <input>`, `numeric-policy <root>`,
`numeric-policy verify-inputs <root>`, `authority grant <manifest>`, `--out`,
`--build-out`, `--report`, `--edit-source`. Never: `--edit-member` (a member
name), `--module`, `--link`, `--target`, `--profile`, `--diagnostics`, package
names. Audit (read-only helper): every path reaches `GetFullPath` before any
output, except `verify-inputs <report.json>`, whose raw text is the capacity key:
it stays raw and its reader opens `BuildRequest.resolvePath path` (exact).
Windows drive-relative `D:foo` has no request equivalent (per-drive current
directories are not in the environment block): ruling R27 (one-shot resolves it as before; the host refuses it, exit 2).

### Host (T2.7(b))

- New files: `CompileHostProtocol.fs` (pipe identity formula, frame codec, frame
  writers; after `CommandLine.fs`) and `CompileHost.fs` (server; before
  `Program.fs`). `bukc host [--pipe <name>] [--idle-timeout <seconds>]
  [--heap-ceiling <bytes>]` (defaults: R5 name, 600 s, 4 GiB).
- Pipe: R5 name; `PipeOptions.CurrentUserOnly`, first instance also
  `FirstPipeInstance` on Windows (a pre-existing pipe of that name, a squatter or
  a second host, makes startup fail with exit 2). Linux: numeric uid via
  `geteuid`; the .NET Unix-socket mapping.
- Protocol: see the framing below (also written to
  `compiler/incremental-compilation.md`, new host section). JSON is written with
  `Utf8JsonWriter` and read with `JsonDocument` (no reflection, NR1).
- Requests: every connection reads its request (10 s limit) and joins one FIFO
  queue served by one worker thread (one request at a time; other workspaces
  queue). A pending one-byte read detects disconnect and cancels the request's
  token; a request that disconnects while queued never runs. Each request runs
  `Program.execute` with a `BuildRequest` from the client's argv, cwd and
  environment (`UserStore = true`; its store is selected from its own
  environment), its output collected in write order, then the frames and the
  exit frame. A listening instance is created before a connected one is handed
  off, so the name never disappears while the host runs.
- Retained across requests: `LibraryCompilationMemo.shared` (products,
  admissions, wire receipt, IMPORTS' `import-facts`), `ToolchainFileLease`
  records, `FfiBindgen.authorityFactCache` (content-keyed). Authority, grants and
  target checks stay inside each build (OC12). Failures, cancellations and
  capacity outcomes are never retained (memo rule unchanged).
- Lifecycle: idle exit when no request ran or waited for the idle timeout; after
  each request, `GC.GetTotalMemory false` above the ceiling or a `cache clean`
  request (R28) makes the host stop listening, finish queued requests and exit 0.
  An unhandled exception closes its connection without an exit frame (the
  client reruns one-shot, R22), drops queued connections the same way, and the
  host rethrows it.
- Runtimeconfig unchanged (R8).

### Framing (fixed; sent to `main` for CLIENT)

- One request per connection. Frame = 4-byte little-endian unsigned length `N`
  (1 to 16,777,216), then `N` bytes of UTF-8 JSON (one object, no BOM).
- Client to host, exactly one frame: `{"argv":[...],"cwd":"<absolute>","env":{"NAME":"value",...}}`.
  `argv` excludes the program name; `env` is the client's whole
  `Environment.GetEnvironmentVariables()`; nothing else is sent (no stdin). The
  client keeps the connection open until it has read the exit frame; closing it
  earlier cancels the request.
- Host to client: zero or more `{"stream":"stdout"|"stderr","data":"<base64>"}` in
  write order, then exactly one `{"exit":<int32>}`, then the host closes. `data`
  is base64 of the UTF-16LE code units the command wrote (R46 amendment of R30:
  exact for unpaired surrogates, which a JSON string cannot carry), at most
  1,048,576 code units per frame, never splitting a surrogate pair. The client
  decodes it and writes the text with `Console.Out.Write`/`Console.Error.Write`,
  so the console encoding equals a one-shot process's.
- Requests: each member once; every `argv`, `cwd` and environment string valid
  UTF-16 (an escaped unpaired surrogate or invalid UTF-8 is refused with the
  malformed reply; the client runs such a command one-shot, R46).
- A malformed request gets `{"stream":"stderr","data":"bukc host: malformed request: <reason>\n"}`
  and `{"exit":2}`. End of stream before an exit frame is a host failure.
- IL identity text (R5, R23, no `ready-to-run.json`): UTF-8 lines
  `<file name>:<lowercase hex SHA-256 of the file>\n` sorted by ordinal file
  name over the top-level `*.dll`, `*.json` (ordinal, case-sensitive extensions)
  and the host executable (`bukc-host`/`bukc-host.exe`); the pipe name uses the
  first 16 lowercase hex of SHA-256 of that text. No committed fixture: the unit
  test builds R31's fixtures in a temporary directory.

### Process-global state audit (read-only helper, completed in Phase B)

| Value | Holds / key | Verdict |
| --- | --- | --- |
| `LibraryCompilationMemo.shared` (slots, admissions, wires) | content-keyed products; bounded | request-independent; capacity from the process entry (R28) |
| `LibraryCompilationMemo.shared.Store` (mutable lazy; deleted) | store configuration | moved to the request: `Stores` maps a request's store configuration key (root, cap, key directory, SHA-256 of the key file's current bytes; R46) to its enabled store (at most 16), remembered under the digest of the bytes its key was read from; each work selects by its own request; a disabled store is never remembered; a key rotated by another process selects a new store |
| wire receipt `ReferenceEquals` on admissions (`SourceFreeDependencies`) | immutable shared admissions | request-independent (process-scoped immutable objects) |
| `CompilerBuildIdentity.value`/`physicalImage`/`hostDependencies` | image identity | request-independent |
| `FfiBindgen.authorityFactCache` | manifest hash + source identity; LRU 64 | request-independent |
| `ToolchainFileLease.records`/`hashes`/`gates` | absolute path, revalidated per use (LK1) | request-independent; bounded to toolchain and SDK files (linker, system and SDK libraries: `Scope.Retain`); a link scope drops the records of its objects, native inputs and payloads when it ends (R46; r1 F4 corrected the earlier "linker and SDK files only" claim) |
| `CompilationHost.linuxLinkers` | `which clang` per (cwd, `PATH`) | keyed by request values; failures not retained |
| `CompilationHost.stackProbeLibraryPaths` (process lazy; deleted) | MSVC CRT paths from Program Files | time-dependent, not request-independent (r1 F3): observed on every link (`stackProbeLibraryPathsIn`), never kept for the process (R46) |
| `LlvmModule.initialization`, `nativeEmissionGate` | LLVM target init, emission lock | request-independent |
| `ProjectionBundle.capsuleVerifications`, `MirFacts.conformanceIndexes`, `BorrowIssue.viewMemos` (CWT) | identity of immutable objects; weak | entries never outlive their key; request-created keys are never reused across requests |
| `StructuralFingerprint.shapes`/`names` | CLR type | request-independent |
| `Environment.UserName` (`Loader.withLockFile` mutex name), `Environment.GetFolderPath` (Windows branches), `Environment.OSVersion`, `Environment.ProcessPath` | process user and image | request-independent; not request inputs |

## Tasks

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| T2.7(a) | `BuildRequest`: argv, cwd, environment snapshot, stdout/stderr, cancellation created at the entry; every ambient read above routed through it | done | build green; TRX `02e666ae` (`CompilerCliTests`, `LibraryCompilationMemoTests`, `LibraryArtifactCacheTests`, `ToolchainFileLeaseTests`, `ImportAdmissionTests`, `BackendTests`, `QueryTests`, `OptimizationTests`, `MemberResolutionTests`): 348/353, the 5 failures were memo-store test fixtures still on the process request (fixed: `storeRequest`), rerun `e72f64e0` (`LibraryArtifactCacheTests`, `CapsuleDispatchTests`, `NumericPolicyTests`) 216/216; `2ec0f129` (`FfiTests`, `NativeExecutionTests`) 236/236; TRX `8ca684d9` (`Category=RequestInputs`, `CompilerCliTests`, parity-golden classes): 268/268; `a7a06d44` RequestInputs 8/8 | Ruling R26: explicit `CompilationWork.Request`, `CompilerSession.Request`, request-first driver entries; test wrappers pass `BuildRequest.ofProcess ()`; `Service.*For` forms for Program. Store selection per request configuration (`Stores`, max 16); `attachConfiguredStore`/`attachStore`/`Service.attachPersistentLibraryCache` deleted |
| T2.7(a)-child | Child processes (linker, clang/bindgen, `which`, measured executable) receive exactly the request environment and cwd; bare names resolved against the request | done | `RequestInputTests`: `a child process receives exactly the request environment and directory`, `a bare program name is searched in the request PATH` (resolution and not-found message equal to `Process.Start`) in TRX `8ca684d9` |  |
| T2.7(a)-paths | Path arguments absolute at the entry; outputs unchanged | done | `RequestInputTests`: `path arguments join the request directory without normalization`, `only path-valued arguments are resolved`, `a command runs in the request directory and writes to the request writers` (TRX `8ca684d9`); CLI output unchanged: `CompilerCliTests` in the same TRX | R27: drive-relative stays raw one-shot (exact as before); the host refuses it (T2.7(b)) |
| T2.7(a)-audit | Process-global mutable values audited (table above) | done | table above (helper audit, Phase B) |  |
| T2.7(a)-arch | Architecture test: `Environment.GetEnvironmentVariable(s)`, `Environment.CurrentDirectory`, `Directory.GetCurrentDirectory`, `Console.`, `Path.GetTempPath` only in `BuildRequest.fs` | done | `RequestInputTests.only BuildRequest reads the process environment, directory, console or temporary path` (TRX `8ca684d9`); also bans `printf`/`eprintf`; fails at the parent (Program reads `Console`, `Environment.CurrentDirectory`) | `src/Buk.Client/` (CLIENT) excluded |
| T2.7(a)-parity | Outputs, diagnostics and exit codes unchanged; `t1-*` goldens pass | done | parity-golden classes (`InterfaceRequestTests`, `MaterializationParityTests`, `NativeOutputParityTests`, `PrimitiveParityTests`, `SpecializationResidualTests`) in TRX `8ca684d9`; numeric policy mirWork unchanged |  |
| T2.7(a)-kill | KILL: a request input that cannot be routed without changing outputs | done | no input needed an output change: every ambient read routed (architecture test); drive-relative ruled by R27 | not triggered |
| T2.7(b) | `bukc host`: R5 pipe, CurrentUserOnly, request loop, queue, cancellation, idle exit, heap ceiling | done | commit `bda25987`; TRX `c942b54a` (`Category=CompileHost|Category=RequestInputs|CompilerCliTests`): 149/149 at `bda25987`+tests; `CompileHostTests` 15 tests | `CompileHostProtocol.fs`, `CompileHost.fs` (fsproj after `CommandLine.fs`; architecture ledger host module). Requests serial in arrival order through `Program.execute`; `bukc host` dispatch hands `execute` to `CompileHost.serve` |
| T2.7(b)-identity | Pipe-name formula unit test over the fixture (both R5 cases) | done | `CompileHostTests.the pipe identity follows the R31 fixtures` (r2r `47041f529ec5b874`, il `70c8e2005999ef28`, pipe name `buk-<SID>-...`) in TRX `c942b54a` (`Category=CompileHost|Category=RequestInputs|CompilerCliTests`): 149/149 at `bda25987`+tests | R31 fixtures; expected identities (CLIENT, verified by the coordinator): r2r `47041f529ec5b874`, il `70c8e2005999ef28`; extensions ordinal case-sensitive, top level only. integration-only(CLIENT agreement test on the real image) |
| T2.7(b)-protocol | Framing written to `compiler/incremental-compilation.md`; sent to `main` | done | `compiler/incremental-compilation.md` section "Compile host"; R30 adopted the framing; `requests and frames decode exactly` (malformed shapes, frame bounds, surrogate split, write order) in TRX `c942b54a` (`Category=CompileHost|Category=RequestInputs|CompilerCliTests`): 149/149 at `bda25987`+tests |  |
| T2.7(b)-parity | Host vs one-shot: stdout, stderr, exit code and output bytes over bsum, Rift, Weave and 20 corpus cases (run/fail/check mix) through the in-test client | done | `the host equals one-shot over corpus cases and the CLI surface` (8 run, 8 fail incl. `--diagnostics json`, 4 check incl. `facts check`; help, usage errors, emit hir/llvm, explain, resolve, missing manifest) and `the host equals one-shot for bsum, Rift and Weave` (cold and warm host) in TRX `c942b54a` (`Category=CompileHost|Category=RequestInputs|CompilerCliTests`): 149/149 at `bda25987`+tests | Output bytes compared per file; `.bki` after resealing both with one test signer: two one-shot processes already differ only in the ephemeral signing authority (measured: 9 Std `.bki` differ between two one-shot bsum builds, every other file equal). Byte equality through the real console client is integration-only (CLIENT) |
| T2.7(b)-cancel | Client disconnect cancels; a retry succeeds and equals one-shot | done | `a disconnected request is cancelled and a retry equals one-shot` (a queued request that disconnects during a cold bsum build never runs: its output directory never appears; a running one that disconnects is cancelled, the host keeps serving and the retry equals one-shot) in TRX `c942b54a` (`Category=CompileHost|Category=RequestInputs|CompilerCliTests`): 149/149 at `bda25987`+tests |  |
| T2.7(b)-workspaces | Two workspaces | done | `requests for two workspaces queue and both equal one-shot` (concurrent clients; executables return 1 and 2) in TRX `c942b54a` (`Category=CompileHost|Category=RequestInputs|CompilerCliTests`): 149/149 at `bda25987`+tests |  |
| T2.7(b)-grant | Grant revocation between requests fails the second | done | `a grant revoked between requests fails the second request` (bsum: granted exit 0, grant file deleted, second request exit 1 with PRJ032, both equal one-shot) in TRX `c942b54a` (`Category=CompileHost|Category=RequestInputs|CompilerCliTests`): 149/149 at `bda25987`+tests |  |
| T2.7(b)-path | `PATH` change between requests selects a different linker/lease | done | `each request finds its linker on its own PATH` (request PATH naming another `lld-link.exe` links with it and fails like one-shot; the next request with the original PATH succeeds) in TRX `c942b54a` (`Category=CompileHost|Category=RequestInputs|CompilerCliTests`): 149/149 at `bda25987`+tests | Windows linker discovery reads only the request cwd and PATH; the lease is per resolved path (LK1) |
| T2.7(b)-ceiling | Heap-ceiling exit after the current request (small ceiling hook) | done | `the host exits after a request above its heap ceiling` (`--heap-ceiling 1`: the request is answered, then exit 0) in TRX `c942b54a` (`Category=CompileHost|Category=RequestInputs|CompilerCliTests`): 149/149 at `bda25987`+tests | no test hook: the CLI setting is the hook |
| T2.7(b)-idle | Idle exit (short timeout hook) | done | `an idle host exits` (`--idle-timeout 1`: exit 0) in TRX `c942b54a` (`Category=CompileHost|Category=RequestInputs|CompilerCliTests`): 149/149 at `bda25987`+tests |  |
| T2.7(b)-security | CurrentUserOnly pipe ACL; pre-existing pipe refused; cross-user refusal documented | done | `the pipe belongs to the current user and an existing pipe stops a second host` (Windows ACL rules name only the current user SID; a second `bukc host` on the same name exits 2 naming the pipe); clients connect with `PipeOptions.CurrentUserOnly` (server owner checked) in TRX `c942b54a` (`Category=CompileHost|Category=RequestInputs|CompilerCliTests`): 149/149 at `bda25987`+tests | A different user cannot be tested on one machine; documented in the host section |
| T2.7(b)-clean | `cache clean` through the host drops memory | done | `cache clean through the host clears the store and ends the host` (entries removed, exit 0, then the host exits 0) in TRX `c942b54a` (`Category=CompileHost|Category=RequestInputs|CompilerCliTests`): 149/149 at `bda25987`+tests | R28 |
| T2.7(b)-crash | Host crash mid-request: client falls back | integration-only(CLIENT fallback through the real client) | host side: `an unhandled exception ends its connection without an exit frame and leaves the host` (no frame of the failed request is sent; `serve` rethrows) in TRX `7057ba58` | |
| T2.7(b)-acc | bsum unchanged <= 60 ms, bsum private edit <= 1.3 s, 50k private edit <= 45 s through the in-test client, warmed host | measured-short | Indicative, shared machine (other members building), 2026-10-10, compiler of `bda25987`, throwaway in-script PowerShell protocol client against a warmed host vs the one-shot compiler process, interleaved A/B, private store per run. bsum (N=7): unchanged host median 0.157 s (0.117-0.214) vs one-shot 0.760 s (0.706-0.832); private edit (unique `output.buk` change per build) host 1.043 s (0.862-3.827; the first sample is the first edit) vs one-shot 3.402 s (3.236-4.697). 50k scale program (generate-scale seed 1, 49,641 lines, N=5): unchanged host 0.490 s (0.413-0.632) vs one-shot 1.406 s; private edit (unique `src/m0100.buk` change) host 59.21 s (57.03-64.73) vs one-shot 62.16 s (61.44-66.60). Client floor (`--help` through the same client) 2-3 ms vs one-shot 88-109 ms | bsum private edit meets 1.3 s. bsum unchanged misses 60 ms: a warm `--report` breakdown shows `link-execute` 73 ms (the unchanged build always relinks; LINK T2.5/T2.6 link receipt) and `import-parse` 14.5 ms (IMPORTS T2.1), so the row is dependency(LINK, IMPORTS) and gated through the real client at integration. 50k private edit misses 45 s: the host removes process start and Std reuse (about 3 s); the remaining cost is the root package compile itself (one-module edit recompiles the whole 199-module root), not a host mechanism; the coordinator assigns it to a later sprint. The machine was not quiet (one-shot 62 s here vs the Sprint 1 gate 46.59 s) |
| T2.7-np | Numeric policy mirWork unchanged (6,983,797) | done | parent `9a180efa`: 6,983,797; `408847be` (T2.7(a)): 6,983,797 (`np-t27a.json`); `bda25987` (T2.7(b)): 6,983,797 (`numeric-policy -Strict -Output .buk/perf/np-t27b.json`); distinctMirWork 1,217,271 throughout |  |
| T2.7-check | `pwsh ./tools/buk.ps1 check` | done | passed at `c53a68c8` (truth, format, build, architecture 33/33, lock-check, scalars, diff-check) and again at the matrix commit | |
| T2.7-evidence | `CompilerCliTests`, `LibraryCompilationMemoTests`, `LibraryArtifactCacheTests`, `ToolchainFileLeaseTests`, `NativeExecutionTests` subset, `FfiTests` signing-key subset, host and architecture tests, corpus sample through the host | done | TRX `02e666ae`+`e72f64e0` (`CompilerCliTests`, `LibraryCompilationMemoTests`, `LibraryArtifactCacheTests`, `ToolchainFileLeaseTests`, `ImportAdmissionTests`, `BackendTests`, `QueryTests`, `OptimizationTests`, `MemberResolutionTests`, `CapsuleDispatchTests`, `NumericPolicyTests`); `2ec0f129` (`FfiTests` incl. the signing-key case, `NativeExecutionTests`) 236/236; `8ca684d9` parity goldens 268/268; `c942b54a` host+request+CLI 149/149; `7057ba58` host non-native incl. the crash test 8/8. Corpus sample through the host: 20 cases in `the host equals one-shot over corpus cases and the CLI surface` | No full suite at member level (brief) |

## Review r1 findings (REV-HOST r1, ruling R46; HOST generation 3)

Parent defects reproduced at `39c0c761` with the parent compiler image and a throwaway
pipe probe (not committed): a host that served `--help` with `--idle-timeout 2` was still
alive after 15 s (F1); a lone-surrogate argv request and an invalid-UTF-8 request got no
reply within 15 s, and the host still served `--help` afterwards (F2). F5's regression
failed before its fix (`the running process kept the rotated key`; a first attempt that
keyed the store by the current key file alone also failed it, because a store configured
while the key was absent was remembered under "absent").

| Finding | Fix | Regression and evidence | Disposition |
| --- | --- | --- | --- |
| F1 (P1) idle exit never re-armed after a served request | `CompileHost.serve`: one pending connection wait spans the loop; the idle deadline is re-checked whenever it passes (the full period while requests are outstanding, the remainder after the last one ended), so the host exits `--idle-timeout` after its last request as well as after startup. A failed wait re-listens instead of escaping. | `CompileHostTests.a host that served a request exits after its idle timeout` (`--idle-timeout 2`, one `--help`, exit 0 within 30 s); `an idle host exits` still passes | done |
| F2 (P2) malformed text hangs the connection; leaked count | `decodeRequest` maps `JsonException`, `InvalidOperationException` and `ArgumentException` to the malformed reply and rejects repeated members; `accept` runs on the pool and any exception before the worker owns the connection runs `finish()` and closes it. Framing amendment (R30 by R46): output `data` is base64 of the UTF-16LE code units (`outputFrame`, `outputText`); requests with unpaired surrogates or invalid UTF-8 are refused. `compiler/incremental-compilation.md` host section updated. | `requests and frames decode exactly` (repeated member, lone surrogates in argv, env name, env value and cwd, invalid UTF-8; lone surrogates in output round-trip exactly; malformed base64 rejected); `malformed, drive-relative and host requests are refused` (pipe level: four lone-surrogate/duplicate requests and one invalid-UTF-8 request each get the malformed reply within 60 s, then `--help` is served) | done |
| F3 (P2) process-lazy MSVC CRT discovery | `CompilationHost.stackProbeLibraryPathsIn roots` (public seam) observed on every link through `stackProbeLibraryPaths ()`; the lazy is deleted. Audit row and ledger corrected. | `RequestInputTests.the MSVC runtime pair is observed per link, never kept for the process` (none, 14.38 installed, 14.40 installed, 14.40 removed, all removed, one process) | done |
| F4 (P3) lease tables unbounded by output paths | `ToolchainFileLease.Scope.Retain`: NativeBuild retains the linker, system and SDK library paths of the plan; on Dispose the scope forgets every other observed path (records, hash counts, gates). Audit row corrected. | `ToolchainFileLeaseTests.a link scope keeps only the records of the files it retains` | done |
| F5 (P3) cached store key across rotations by another process | `LibraryCacheKey.CacheKey.FileDigest` (SHA-256 of the key file bytes the key was read from) and `LibraryCacheKey.fileIdentity`; `LibraryArtifactStore.configurationKey` includes the current key file digest and the memo remembers a store under `storeConfigurationKey` (the digest its key was read from). Deviation from R46's wording "(volume serial + file ID)": the content digest is used instead, because Linux reuses a freed inode at once and a rotation must always change the identity; it is strictly stronger and needs no new native call. | `LibraryArtifactCacheTests.a key rotated by another process is used by the next request of a running process` (one memo, rotation between two requests, the second request creates and uses a new key) | done |
| F6 (P3) image identity | Default pipe name from `AppContext.BaseDirectory` (apphost and `dotnet bukc.dll`) | covered by `the pipe identity follows the R31 fixtures` (formula); launch form is integration-only(CLIENT) | done |
| F6 host cwd | `BuildRequest.leaveWorkingDirectory ()` at `bukc host` startup sets the process directory to the image directory | host tests run with the root as start directory and pass; documented | done |
| F6 ledger and docs | `status/compiler-architecture.json` stateLifetime: per-link stack-probe observation, (cwd, PATH) Linux linker memo, host process lifetime; incremental-compilation.md: native LLVM stderr (`errs()`, verify-each) goes to the host's stderr, not to frames | truth via `check` | done |
| F6 architecture bans | `RequestInputTests.only BuildRequest reads ...` also bans `Environment.ExpandEnvironmentVariables`, `Process.Start` outside `ChildProcess.fs` and single-argument `Path.GetFullPath` (balanced-paren scan; self-tests for each form). 47 sites converted: request-scoped ones to `Path.GetFullPath(x, request.WorkingDirectory)` (NativeBuild, SemanticOperations, FfiBindgen entries), the rest to `AbsolutePath.normalize` (new, `Buk.Base`), which refuses a relative path instead of reading the process directory. `LinkPlan.verify` reports a plan with a non-absolute path as LNK006 (as before, now without resolving it). | architecture test; `BackendTests.link plan rejects argument mutation and missing object` | done |
| F6 culture (`CultureInfo.CurrentCulture`, Linux) | not in R46 | | out-of-scope(not ruled, R46) |
| r1-evidence | Focused evidence after the fixes | done | TRX `1e1efa82` (`Category=RequestInputs|Category=CompileHost`, `CompilerCliTests`, `LibraryCompilationMemoTests`, `LibraryArtifactCacheTests`, `ToolchainFileLeaseTests`, parity-golden classes `NativeOutputParityTests`, `InterfaceRequestTests`, `MaterializationParityTests`, `PrimitiveParityTests`, `SpecializationResidualTests`, plus `PackageTests`, `BackendTests`, `NumericPolicyTests`, `FfiTests` for the converted path sites): 811/811; corpus TRX `8c4f540d` (`Category=Corpus`): 4746/4746; numeric policy `np-host-r1.json`: mirWork 6,983,797 (unchanged) | A first run of the same selection (TRX `2abec1a4`, 809/811) found `LinkPlan.verify` throwing on a tampered relative output path (fixed: LNK006) and one `LibraryArtifactCacheTests.a retained executable demands one captured inspection after its files change` NullReferenceException in `QueryExecutor.exitSpan` under concurrent lazy inspection; that test passed alone and in the rerun (not touched by these fixes; a pre-existing race candidate, reported) |

## Review r2 findings (REV-HOST r2 clear; ruling R51 P3 pass; F5 deviation accepted by R49)

| Finding | Fix | Regression and evidence | Disposition |
| --- | --- | --- | --- |
| F7 (P3, pre-existing at `9a180efa`) render measurements race on the caller-serialized `QueryExecutor` | NativeBuild's `hirText`/`mirText` lazies measure `render-hir`/`render-mir` under one per-build lock (`render`); the inspection lazy runs on its own work | the existing concurrent-forcing test unchanged: `a retained executable demands one captured inspection after its files change` 5/5 (TRX `87a9cdfd`, `97ecc850`, `085172e0`, `e37d1e6a`, `3e41a35a`) | done (timing race; no deterministic regression) |
| F8a in-process wrappers narrowed to absolute manifests | request-level loader entries resolve their manifest or root with `BuildRequest.resolvePath` (`CompilationHost.loadWorkspaceForLinker`, `rootDiagnosticSource`, `SemanticOperations.grantResolvedAuthorityForTarget`, `NumericPolicyService.numericPolicyFor`, `verifyNumericPolicyInputsFor`); Program's absolute arguments are unchanged by it | `RequestInputTests.an in-process build accepts a manifest relative to the process directory` (`Service.build` of a relative manifest runs and returns 42) | done |
| F8b Linux key policy not rechecked for a remembered store | `LibraryCacheKey.fileIdentity` is `policy:<reason>` when the key directory or file fails the user-only policy (Linux), so a remembered store is not selected and the fresh configuration disables the store as one-shot does | `LibraryArtifactCacheTests.the key file identity follows its content and its permission policy` (digest equals `CacheKey.FileDigest`; Linux: group-readable key gives `policy:key-store-permissions`; rotation gives `absent`); the Linux branch runs in the integration lane (R9) | done (Windows executed; Linux integration-only) |
| r2-evidence | | TRX `932ca66b` (`Category=RequestInputs|Category=CompileHost`, `LibraryArtifactCacheTests`, `LibraryCompilationMemoTests`): 79/79 | done |
