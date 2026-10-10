# PERF-PRODUCTS-001 member HOST: completion matrix

Member HOST of the Sprint 2 integration wave: T2.7(a) request inputs
(`BuildRequest`) and T2.7(b) the compile host (HOST1). Branch
`slice/perf-products-001-host`, base `9a180efa`. Order: (a), then (b).

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`,
`killed`, `skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`,
`out-of-scope(<reason>, <owner>)`. Time numbers are indicative (ruling R1).

## Design note (Phase A)

### Request propagation

- New file `src/Buk.Compiler/BuildRequest.fs` (first file of the host layer,
  before `ChildProcess.fs`). `BuildRequest = { Arguments; WorkingDirectory;
  Environment; Output; Error; Cancellation }`; `Environment` is an immutable
  snapshot (`OrdinalIgnoreCase` on Windows, `Ordinal` elsewhere).
  `BuildRequest.ofProcess` is the only code that reads the process
  (`Environment.GetEnvironmentVariables`, `Environment.CurrentDirectory`,
  `Console.Out`/`Console.Error`).
- The entry installs the request for the dynamic extent of one command
  (`BuildRequest.run request action`, an `AsyncLocal` that flows into the
  command thread and any task it starts); compiler code reads its inputs through
  `BuildRequest.current ()` accessors (`variable`, `workingDirectory`,
  `cancellation`, `temporaryDirectory`, `resolvePath`). A compile with no
  installed request (xUnit in-process routes) runs as the process's request, which
  is exactly what the one-shot entry installs. Rejected alternative: new
  parameters on `Service`/`NativeBuild`/`LibraryCompilationMemo`/`CompilationWork`
  entry points (about 900 test call sites; KEYS/LINK/IMPORTS signatures).
  QUESTION Q1.
- One route: `Program.main` = `BuildRequest.ofProcess argv` then
  `Program.execute request` (thread of `CommandStackBytes`, request installed,
  dispatch, join). The host calls the same `Program.execute` with a request
  decoded from the pipe. Only the unhandled-exception presentation differs (the
  one-shot rethrows on the main thread as today; the host writes
  `Unhandled exception. <exception>` to the request's stderr, exits with the
  runtime's code and then restarts itself).

### Ambient reads replaced (expression-only edits outside HOST files)

| Site | Before | After |
| --- | --- | --- |
| `CompilationHost.discoverLinker` | `Directory.GetCurrentDirectory()`, `PATH` | request cwd and `PATH`; Linux `which clang` output resolved against the request cwd; memo keyed by (cwd, `PATH`) |
| `LibraryCompilationMemo.shared` | `BUK_LIBRARY_CACHE_ENTRIES` | process entry value (host: its start environment); Q3 |
| `LibraryCompilationMemo.diagnosticVerification`, `key`, `executableKey` | `BUK_LLVM_VERIFY_EACH` | `BuildRequest.variable` |
| `LibraryArtifactStore.root`/`configure` | `BUK_CACHE_DIR`, `XDG_CACHE_HOME`, `HOME`, `BUK_CACHE_MAX_BYTES`; `GetFullPath value` | request values; `GetFullPath(value, request cwd)` |
| `LibraryCacheKey.directory` | `BUK_CACHE_KEY_DIR`, `XDG_CONFIG_HOME`, `HOME` | request values |
| `NativeBuild.hardwareIdentity` | `PROCESSOR_IDENTIFIER` | request value |
| `NativeBuild`, `SemanticOperations`, `NumericPolicyService`, `PackageCompilation`, `FfiBindgen` command entry wrappers | `CancellationToken.None` | `BuildRequest.cancellation ()` (Q5) |
| every `Path.GetTempPath()` (Program, NativeBuild staging/package, PackageCompilation, NumericPolicyService, SemanticOperations) | process `TMP`/`TEMP`/`TMPDIR` | `BuildRequest.temporaryDirectory ()`: the platform rule over the request environment (Windows `TMP`, `TEMP`, `USERPROFILE`, Windows directory; Linux `TMPDIR` else `/tmp/`), pinned equal to `Path.GetTempPath()` for the process environment (Q5) |
| `FfiBindgen.injectedAuthorityKey` | `BUK_AUTHORITY_SIGNING_KEY` | request value |
| `LlvmModule.verifyEachPass` (Buk.Backend.Llvm) | `BUK_LLVM_VERIFY_EACH` | explicit `verifyEachPass` parameter of the `Backend.*Verified*` family (the compiler route); the raw-plan family (test-only) passes `false` (Q6) |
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
directories are not in the environment block): Q2.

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
  `cache clean` request (Q4) or an unhandled exception makes the host stop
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
- IL identity text (R5, no `ready-to-run.json`): UTF-8 lines
  `<file name>\t<lowercase hex SHA-256 of the file>\n` sorted by ordinal file
  name over the top-level `*.dll`, `*.json` and the host executable; the pipe
  name uses the first 16 lowercase hex of SHA-256 of that text. Fixture:
  `tests/fixtures/compile-host-identity/` (`r2r/`, `il/`; files without newlines).

### Process-global state audit (read-only helper, completed in Phase B)

| Value | Holds / key | Verdict |
| --- | --- | --- |
| `LibraryCompilationMemo.shared` (slots, admissions, wires) | content-keyed products; bounded | request-independent; capacity from the process entry (Q3) |
| `LibraryCompilationMemo.shared.Store` (mutable lazy) | store configuration | moves to the request: re-attached from each request's environment before it runs (requests are serial) |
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
| T2.7(a) | `BuildRequest`: argv, cwd, environment snapshot, stdout/stderr, cancellation created at the entry; every ambient read above routed through it | open (WIP `dfcce1ba`, does not build) | | Ruling R26 supersedes the AsyncLocal design above: explicit `CompilationWork.Request`, `CompilerSession.Request`, request-first driver entries, test wrappers pass `BuildRequest.ofProcess ()`. Parent mirWork 6,983,797 (`.buk/perf/np-parent-9a180efa.json`) |
| T2.7(a)-child | Child processes (linker, clang/bindgen, `which`, measured executable) receive exactly the request environment and cwd; bare names resolved against the request | open | | |
| T2.7(a)-paths | Path arguments absolute at the entry; outputs unchanged | open | | Q2 (drive-relative) |
| T2.7(a)-audit | Process-global mutable values audited (table above) | open | | |
| T2.7(a)-arch | Architecture test: `Environment.GetEnvironmentVariable(s)`, `Environment.CurrentDirectory`, `Directory.GetCurrentDirectory`, `Console.`, `Path.GetTempPath` only in `BuildRequest.fs` | open | | `src/Buk.Client/` (CLIENT) excluded |
| T2.7(a)-parity | Outputs, diagnostics and exit codes unchanged; `t1-*` goldens pass | open | | |
| T2.7(a)-kill | KILL: a request input that cannot be routed without changing outputs | open | | Q2 |
| T2.7(b) | `bukc host`: R5 pipe, CurrentUserOnly, request loop, queue, cancellation, idle exit, heap ceiling | open | | |
| T2.7(b)-identity | Pipe-name formula unit test over the fixture (both R5 cases) | open | | integration-only(CLIENT agreement test) |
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
| T2.7-np | Numeric policy mirWork unchanged (6,983,797) | open | parent `9a180efa`: 6,983,797 (`numeric-policy -Strict`, 24.3 s) | |
| T2.7-check | `pwsh ./tools/buk.ps1 check` | open | | |
| T2.7-evidence | `CompilerCliTests`, `LibraryCompilationMemoTests`, `LibraryArtifactCacheTests`, `ToolchainFileLeaseTests`, `NativeExecutionTests` subset, `FfiTests` signing-key subset, host and architecture tests, corpus sample through the host | open | | |
