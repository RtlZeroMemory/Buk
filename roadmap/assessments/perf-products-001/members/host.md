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
- Requests: every connection reads its request (10 s limit), then waits on one
  FIFO execution gate (one request at a time; other workspaces queue). A
  pending one-byte read detects disconnect and cancels the request's token; a
  request that disconnects while queued is dropped. Each request: re-attach the
  store configuration from its own environment, `Program.execute`, exit frame.
- Retained across requests: `LibraryCompilationMemo.shared` (products,
  admissions, wire receipt, IMPORTS' `import-facts`), `ToolchainFileLease`
  records, `FfiBindgen.authorityFactCache` (content-keyed). Authority, grants and
  target checks stay inside each build (OC12). Failures, cancellations and
  capacity outcomes are never retained (memo rule unchanged).
- Lifecycle: idle exit when no request ran or waited for the idle timeout; after
  each request, `GC.GetGCMemoryInfo().HeapSizeBytes` above the ceiling, a
  `cache clean` request (R28) or an unhandled exception makes the host stop
  listening, finish queued requests and exit 0.
- Runtimeconfig unchanged (R8).

### Framing (fixed; sent to `main` for CLIENT)

- One request per connection. Frame = 4-byte little-endian unsigned length `N`
  (1 to 16,777,216), then `N` bytes of UTF-8 JSON (one object, no BOM).
- Client to host, exactly one frame: `{"argv":[...],"cwd":"<absolute>","env":{"NAME":"value",...}}`.
  `argv` excludes the program name; `env` is the client's whole
  `Environment.GetEnvironmentVariables()`; nothing else is sent (no stdin). The
  client keeps the connection open until it has read the exit frame; closing it
  earlier cancels the request.
- Host to client: zero or more `{"stream":"stdout"|"stderr","data":"<text>"}` in
  write order, then exactly one `{"exit":<int32>}`, then the host closes. `data`
  is the exact UTF-16 text the command wrote (JSON string, valid UTF-16), at most
  1,048,576 code units per frame, never splitting a surrogate pair. The client
  writes it with `Console.Out.Write`/`Console.Error.Write`, so the console
  encoding equals a one-shot process's.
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
| `LibraryCompilationMemo.shared.Store` (mutable lazy; deleted) | store configuration | moved to the request: `Stores` maps a request's store configuration key (root, cap, key directory) to its enabled store (at most 16); each work selects by its own request; a disabled store is never remembered |
| wire receipt `ReferenceEquals` on admissions (`SourceFreeDependencies`) | immutable shared admissions | request-independent (process-scoped immutable objects) |
| `CompilerBuildIdentity.value`/`physicalImage`/`hostDependencies` | image identity | request-independent |
| `FfiBindgen.authorityFactCache` | manifest hash + source identity; LRU 64 | request-independent |
| `ToolchainFileLease.records`/`hashes`/`gates` | absolute path, revalidated per use (LK1) | request-independent; unbounded by distinct path (host: linker and SDK files only) |
| `CompilationHost.linuxLinkers` | `which clang` per (cwd, `PATH`) | keyed by request values; failures not retained |
| `CompilationHost.stackProbeLibraryPaths` | MSVC CRT paths from Program Files | request-independent (process user) |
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
| T2.7(b) | `bukc host`: R5 pipe, CurrentUserOnly, request loop, queue, cancellation, idle exit, heap ceiling | open | | |
| T2.7(b)-identity | Pipe-name formula unit test over the fixture (both R5 cases) | open | | R31 fixtures; expected identities (CLIENT, verified by the coordinator): r2r `47041f529ec5b874`, il `70c8e2005999ef28`; extensions ordinal case-sensitive, top level only. integration-only(CLIENT agreement test on the real image) |
| T2.7(b)-protocol | Framing written to `compiler/incremental-compilation.md`; sent to `main` | open | | |
| T2.7(b)-parity | Host vs one-shot: stdout, stderr, exit code and output bytes over bsum, Rift, Weave and 20 corpus cases (run/fail/check mix) through the in-test client | open | | |
| T2.7(b)-cancel | Client disconnect cancels; a retry succeeds and equals one-shot | open | | |
| T2.7(b)-workspaces | Two workspaces | open | | |
| T2.7(b)-grant | Grant revocation between requests fails the second | open | | |
| T2.7(b)-path | `PATH` change between requests selects a different linker/lease | open | | |
| T2.7(b)-ceiling | Heap-ceiling exit after the current request (small ceiling hook) | open | | |
| T2.7(b)-idle | Idle exit (short timeout hook) | open | | |
| T2.7(b)-security | CurrentUserOnly pipe ACL; pre-existing pipe refused; cross-user refusal documented | open | | |
| T2.7(b)-clean | `cache clean` through the host drops memory | open | | Q4 |
| T2.7(b)-crash | Host crash mid-request: client falls back | integration-only(CLIENT fallback through the real client) | | |
| T2.7(b)-acc | bsum unchanged <= 60 ms, bsum private edit <= 1.3 s, 50k private edit <= 45 s through the in-test client, warmed host | open | | indicative; gate through the real client at integration |
| T2.7-np | Numeric policy mirWork unchanged (6,983,797) | implemented-unverified | parent `9a180efa`: 6,983,797; T2.7(a) tree: 6,983,797 (`numeric-policy -Strict -Output .buk/perf/np-t27a.json`, distinctMirWork 1,217,271 both) | final value after T2.7(b) |
| T2.7-check | `pwsh ./tools/buk.ps1 check` | open | | |
| T2.7-evidence | `CompilerCliTests`, `LibraryCompilationMemoTests`, `LibraryArtifactCacheTests`, `ToolchainFileLeaseTests`, `NativeExecutionTests` subset, `FfiTests` signing-key subset, host and architecture tests, corpus sample through the host | open | | |
