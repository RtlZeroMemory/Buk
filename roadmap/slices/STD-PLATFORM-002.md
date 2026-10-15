# STD-PLATFORM-002: Sprint 6, platform and IO

| Field | Value |
| --- | --- |
| Lane | S (plan §4 passes the lane M paths `lib/Std.Sys*`, `lib/Std.Platform`, `lib/Std.IO*` and `std/platform-io.md` to lane S for the program); compiler startup owners coordinated with lane C |
| Sprint | 6 of 8 in the [Std rewrite plan](../stdlib-rewrite-plan.md) |
| Minimum review tier | C |
| Pre-review | required after M1 |
| Depends on | STD-SYSTEM-001; STD-TEXT-001; STD-HARNESS-001 (lanes: non-root Linux user, digest-pinned image, IPv6 probe, ConPTY fixture), before M1; MODULE-ALIAS-001 (M3: `import Std.Files;` binds `Files`); DEFAULT-PARAM-001 (defaults such as `capacity: usize = DefaultBufferBytes`) and NAMED-PAYLOAD-001 (named payloads such as `FlushAndClose { Flush: IoError, Close: IoError }`), both in bundle (e) |
| Unblocks | STD-DATA-001 (after M6); ASYNC-WORKERS-001 (Platform files, after M3); ASYNC-WINDOWS-001 and ASYNC-LINUX-001 (Platform sockets and `AsNativeHandle`, after M6) |
| Decisions | SR3, SR5, SR6, SR10, SR11, SR14, SR17, SR18, SR19, SR21, SR22, SR23, SR24, SR26, SR27, SR31, SR32, SR33, SR34; SB3, SB4, SB6, SB8, SB14, SB15; SI1, SI2, SI3, SI3b, SI4, SI5, OC8; IT4, IT9; OD7; D5; D9; MD2; P3; W4 |
| Profile | advanced-concurrency |
| Status | proposed |

This sprint absorbs STD-PLATFORM-001 (Platform, fd 0–2), NATIVE-TEXT-001,
FILE-ERROR-KIND-001 and STD-SYS-001 (files, console, process, environment,
arguments) (plan §11). Their acceptance rows are inputs here, never lowered.

## Goal

The host surface is shared Buk over one host Sys layer.
- `Buk.Std.Sys.Host` replaces the five per-concern Sys packages and their 50
  exported externs.
- Std.Platform has no per-target file and no target branch.
- `IoError` is the one failure domain, with portable kinds and system message
  text.
- Std.IO.Buffered is final.
- Native text and paths are lossless over Memory's byte owners. Files,
  directories, process, environment, termination, console, terminal and
  blocking sockets are complete.
- The process contract is explicit: SIGPIPE, standard descriptors, the
  environment copy, WTF-8 arguments and termination requests.
- Every parity break recorded at entry is closed.

## Entry criteria

1. **Predecessors** (plan §5: Sprints 3 and 4, STD-HARNESS-001).
   - STD-SYSTEM-001 has landed:
     - `Buk.Std.Sys` core with Errors, Threads, Wait, Clock, NativeLock and
       System;
     - the Std.Time core: `Instant`, `Duration`, `MonotonicInstant[C]`,
       `Deadline[C]`, `DeadlineOutcome[T]`, `SystemMonotonicClock` with
       `SystemDomain`;
     - `Std.Sys.Time` and Platform's temporal duplicates are deleted.
   - STD-TEXT-001 has landed:
     - String, StringBuilder, ByteBuilder and OwnedBytes;
     - the final Std.IO protocols and caller-buffer algorithms, and
       `Utf8Writer` (`writer.AsText()`);
     - `Print` and `$"…"`;
     - Std.Unicode with `DisplayWidthProfile`.
   - Landed earlier and relied on here:
     - STD-MEMORY-001: `IoError`, the closed `IoErrorKind` and the
       domain-tagged `NativeErrorCode` in Std.IO; `Std.Sys.Errors` capture; the
       ABI base packages; List, Arena, `FreshIdentity` and inline `Uninit`;
     - STD-CORE-001: `Key` and `OrderedKey` (M3; so there is no edge to
       STD-COLLECTIONS-001), the forwarding interfaces (M4), the UTF-8, UTF-16
       and WTF-8 cores, `IndexOf`/`IndexOfAny`, opaque iterator results;
     - FFI-VARIADIC-001 (`openat`, `fcntl` and `ioctl` declared variadic);
     - TEST-POINTS-001 (OS seams for fault injection and syscall counts);
     - OWNER-FACTS-001 (conditional `@cleanup`) and REJECTED-PROPAGATION-001
       (SR31);
     - the Windows libcall and stack-probe providers (SR10), which the 4 and
       8 KiB conversion frames need.
2. **Lanes before M1** (STD-HARNESS-001; sceptic #15).
   - The Linux lane runs as a non-root user in an image pinned by digest, with
     glibc 2.34 or later (SR24). The receipt records the kernel, glibc,
     `requiredGlibc` and digest.
   - The Linux lane records whether IPv6 loopback works.
   - The Windows S3 host (Windows 10 1809 / Server 2019 or later) has a ConPTY
     fixture: it runs a program on a pseudoconsole, sends keystrokes and
     control events, and reads the output.
3. **Base probes.** Each is recorded on the base and becomes a failing-before
   regression in the milestone named in brackets.
   - A POSIX Buk program writing to a closed pipe dies by SIGPIPE [M1].
   - A closed descriptor 0 is reused by the next file the program opens
     (found by STDIN-001's review) [M1].
   - Linux `OpenFileRead` omits `O_CLOEXEC` and the EINTR retry [M3].
   - Linux `FindNextFile` calls `fstatat` for every entry instead of reading
     `d_type` [M3].
   - Linux `ChildProcess.Close` blocks in `waitpid` (`CloseProcess` in
     `Std.Sys.Process`) [M4].
   - The Linux argv rescan: `NativeArgumentPointer` walks the whole command
     once per argument in `ProcessCommand.Spawn`, O(argc × length) [M4].
   - Linux spawn forks (`SpawnProcess`), and Windows `CreateProcessW` searches
     for the program itself, current directory included [M4].
   - Windows `WriteTextHandle` calls `GetConsoleMode` on every write [M5].
   - Windows console input arrives in the console input code page [M5].
4. **Facility probes.** A failing probe stops its milestone before any
   production edit.
   - M2: Windows startup can emit the argument transcoding loop (lane C).
   - M3: a Buk C-ABI callback with a context pointer works as `CopyFileExW`'s
     progress routine.
   - M3: STD-TEXT-001 M1's `ByteBuilder.SpareCapacity`/`unsafe CommitSpare`
     and the copy-free validated `String.FromBytes` exist (their owner is
     STD-TEXT-001; a gap goes back to it).
   - M4: a Buk C-ABI callback with `[noalloc, nonblocking, no_panic, no_trap]`
     installs through `sigaction`, and one with `[noalloc, no_panic, no_trap]`
     (it may block) through `SetConsoleCtrlHandler`; both store into a
     startup-memory cell.
   - M5: the ConPTY fixture runs a Buk program.
   - M6: the receipt carries the lane's IPv6 probe result.

**Borrow outcomes** (plan §4, borrow-programme dependencies). E0 lands every
borrow sprint before this sprint starts. A row can still be missing at E0: a
member its sprint ejected, an owner-only decision not ratified, or a facility
outside the qualified scope. A milestone that meets a missing row follows its
rule and records it. This sprint uses them in: fallible construction of handles, buffered readers and writers, and Commands (BO4, BO5).

| ID | Borrow outcome | Owning borrow sprint | If it is missing at E0 |
| --- | --- | --- | --- |
| BO4 | One total disposition join for fallible Take | BORROW-CORE-001 (its fallible-join disposition work) | Not optional (it removes false Committed facts). |
| BO5 | Sound fallible-Take shapes re-admitted by FALLIBLE-TAKE-RECLAIM-001's `Reclaimed` disposition | BORROW-PRECISION-001 (its owner row prepared by BORROW-BASELINE-001 T1.10) | Std code avoids ThenCommit, FailViaLocal, ChangeParam, UseCleanup, StoreThenReturn, Keep hand-back, ChangeLocalConsume, ThunkIntoResultCallee and mutable-alias retention. A milestone that cannot avoid one is blocked on FALLIBLE-TAKE-RECLAIM-001 and records it. |
| BO11 | The qualified scope: place lending, views as places, owner indexing, generic iterator item relations, relation facts in source | BORROW-QUALIFY-001 (its assessment) | A facility outside it is built by its readiness slice under that slice's own Tier-C gate. |
| BO12 | The census of false rejections (`roadmap/assessments/borrow-baseline-001/census.json`) | BORROW-BASELINE-001, kept live by every sprint | Before designing around a rejection, cite its census row or add one. |

## Milestones and technical design

Layout at the end of the sprint:

```text
Std.Sys.Win32 | Std.Sys.Posix   ABI base: one declaration per symbol, error channels, layouts, constants
Std.Sys                         core (earlier sprints); this sprint extends Errors
Std.Sys.Host                    Files, Directories, Console, Process, Environment, Arguments, Net,
                                Signals: shared fronts plus per-target .Native modules
Std.IO                          protocols and IoError, plus the IoError text from M1
Std.IO.Buffered                 BufferedReader, BufferedWriter, LineReader, TextLines
Std.Platform                    shared modules only: Errors, NativeText, Paths, Arguments, Files,
                                Process, Environment, Termination, Console, Terminal, Net
```

### M1. Host base, the process contract and buffering

Owners: new `lib/Std.Sys.Host`; `lib/Std.Sys` (`Errors`); `lib/Std.Sys.Win32`
and `lib/Std.Sys.Posix`; `lib/Std.IO` (error text); `lib/Std.IO.Buffered`;
`lib/Std.Platform` (new `Errors` module; `Environment.Contains` re-pointed);
compiler startup (`LlvmStartup.fs`, `AbiPlan.fs`, `CodegenModel.fs`, `Ffi.fs`).

**Signature table.**

```buk
// Std.IO. The types come from STD-MEMORY-001 M1; this milestone adds their text.
conform IoErrorKind to DisplayFormat;   // the text column of the kind table
conform IoErrorKind to Debug;
conform IoError to DisplayFormat;       // "not found (errno 2)", "permission denied (Win32 error 5)"
conform IoError to Debug;

// Std.Errors
export opaque SystemMessage;            // noalloc view over one code
conform SystemMessage to DisplayFormat;
export func Message(code: NativeErrorCode): SystemMessage [noalloc];

// Std.IO.Buffered
export const DefaultBufferBytes: usize = 8192;

@move_only export opaque BufferedReader[R] requires R: Reader + MustDrop
{
    export func Create[D](take inner: R, capacity: usize = DefaultBufferBytes,
        in storage: Allocator, using discharge: D): BufferedReader[R]
        fails AllocError [backed_by(result, inner)] requires D: Discharge[R];
    export func Peek(change self): Span[u8] fails R.Error;
    export func Consume(change self, count: usize);
    export func IntoInner(take self): R;
    @cleanup export func Close(take self);
}
conform[R] BufferedReader[R] to Reader requires R: Reader + MustDrop { type Error = R.Error; }

@move_only export opaque BufferedWriter[W] requires W: Writer + MustDrop
{
    export func Create[D](take inner: W, capacity: usize = DefaultBufferBytes,
        in storage: Allocator, using discharge: D): BufferedWriter[W]
        fails AllocError [backed_by(result, inner)] requires D: Discharge[W];
    export func Flush(change self) fails W.Error;
    export func Finish(take self): W fails Rejected[BufferedWriter[W], W.Error];
    @cleanup export func Abandon(take self);
}
conform[W] BufferedWriter[W] to Writer requires W: Writer + MustDrop { type Error = W.Error; }

@move_only export opaque LineReader[R] requires R: Reader + MustDrop
{
    export func Create[D](take inner: R, capacity: usize = DefaultBufferBytes,
        in storage: Allocator, using discharge: D): LineReader[R]
        fails AllocError [backed_by(result, inner)] requires D: Discharge[R];
    export func ReadLine(change self): Option[Span[u8]] fails R.Error | AllocError;
    @cleanup export func Close(take self);
}

@move_only export opaque TextLines[R] requires R: Reader + MustDrop
{
    export func Create[D](take inner: R, capacity: usize = DefaultBufferBytes,
        in storage: Allocator, using discharge: D): TextLines[R]
        fails AllocError [backed_by(result, inner)] requires D: Discharge[R];
    export func ReadLine(change self): Option[StringView]
        fails R.Error | AllocError | TextLineError;
    @cleanup export func Close(take self);
}
export struct TextLineError { Line: usize; Error: Utf8Error; }
```

Sys fronts (exported for Platform; not application API):
`Std.Sys.Errors.WriteMessage(code: NativeErrorCode, change into: MutableSpan[u8]): usize [noalloc]`
and `Std.Sys.Host.Environment.Contains(name: Span[u8]): bool`.

Paved calls:

```buk
use lines = try TextLines.Create(take file, in: storage);          // file: File, so `use`
while try lines.ReadLine() is .Some(line) { Tally(line); }

var output = try BufferedWriter.Create(take sink, in: storage);    // sink: ByteBuilder, no obligation
try output.AsText().PrintLine($"{count} rows");
let bytes = try output.Finish();                                   // SR31: Rejected becomes AllocError

try errors.PrintLine($"cannot read: {error.Kind} ({Errors.Message(error.Code)})");
```

**Design.**
1. **`Buk.Std.Sys.Host`** (SR6; sceptic #41).
   - Modules: Files, Directories, Console, Process, Environment, Arguments, Net
     and Signals. Each is a shared front plus one `.Native` module per target,
     selected with `[source.targets.*]`. M1 creates the package with
     Environment; every later milestone adds the modules it migrates.
   - Dependencies: Std.IO (IoError), `Buk.Std.Sys` (Errors, Wait) and the ABI
     base. Never Std.Memory: a Sys API measures, then fills a caller buffer,
     and allocation belongs to Platform (sceptic #20).
   - Authority (MD2, SR26): `raw_ffi_modules` and `[unsafe] modules` list
     exactly the `.Native` modules. Fronts are safe code.
   - Link inputs: `kernel32` (M1), `ntdll` (M3) and `ws2_32` (M6) on Windows;
     `c` on Linux.
2. **Rules for every Sys.Host module.** M1 states them; M2–M6 follow them.
   - **Declarations** (SR6; tech #9, #10). Every extern is declared once in
     the ABI base with its exact C prototype and its error channel:
     - last-error or errno;
     - a returned errno (`posix_spawn*`, `__xpg_strerror_r`);
     - NTSTATUS (`NtCreateFile`);
     - a returned Winsock error (`WSAStartup`, `GetAddrInfoW`);
     - `EAI_*` (`getaddrinfo`, where `EAI_SYSTEM` defers to errno).

     C variadics (`openat`, `fcntl`, `ioctl`) are declared variadic
     (FFI-VARIADIC-001). Layouts and constants live in the per-target layout
     files, and every number is a named constant (D5). The `addrinfo` layouts
     differ in field order (glibc puts `ai_addr` before `ai_canonname`;
     Windows `ADDRINFOW` the reverse).
   - **Capture.** Last-error and errno are read right after the failing call,
     before any other call (`Std.Sys.Errors`). A failure that Std detects
     itself carries the code the target reports for the same condition, so a
     Kind is always the table's mapping of its Code, apart from the
     refinements in item 3.
   - **EINTR** (tech #24). Every retryable call loops on EINTR, except:
     - `close`, which is never retried: Linux releases the descriptor even
       when it reports EINTR;
     - `connect`, which completes asynchronously after EINTR: wait with
       `poll(POLLOUT)` and read `SO_ERROR`.

     Calls with a timeout recompute it from the monotonic deadline.
   - **Handles.**
     - Every descriptor or handle Std creates is close-on-exec on Linux
       (`O_CLOEXEC`, `pipe2(O_CLOEXEC)`, `SOCK_CLOEXEC`, `accept4`,
       `F_DUPFD_CLOEXEC`) and non-inheritable on Windows (no inheritable
       security attributes; `WSA_FLAG_NO_HANDLE_INHERIT`).
     - Sys handle owners hold the handle as an integer (`usize` for HANDLE and
       SOCKET, `i32` for a descriptor). Only `.Native` code converts it to the
       C type at the call. Platform owners are therefore Send by
       representation, which ASYNC-WORKERS-001's Blocking file provider needs.
       If the unsafe integer-to-pointer conversion is not admitted, the owners
       keep the pointer type and take OWNER-FACTS-001's `unique-owner` crossing
       role instead; either way the evidence is a COR case that moves each
       owner into `Thread.Spawn`.
     - Release is an `unsafe` Sys function that takes final exclusive access
       and is never retried (platform-io.md, native destruction authority).
   - **Short IO.** One call offers at most the target's per-call maximum:
     Linux `read`/`write` 0x7FFFF000 bytes, Windows `ReadFile`/`WriteFile`
     `u32.Max`, Winsock `i32.Max`. A reported count beyond the offered length
     is an invariant Panic.
   - **Minimum versions** (SR24; tech #17): Windows 10 1809 / Server 2019
     (designed, not evidenced: the S3 host runs a later build) and glibc 2.34
     (recorded as `requiredGlibc`). A function newer than 1809 is resolved through
     `GetProcAddress` and has a stated fallback (`GetTempPath2W`, M3); no
     import may stop a program from loading on 1809.
   - **Darwin** is named, not admitted. Its mappings: `__error`; `fstatat` (no
     `statx`); `readdir` with `d_type`; `fcopyfile` (no `copy_file_range`); no
     `pipe2`, `accept4` or `SOCK_CLOEXEC`, so `fcntl(FD_CLOEXEC)` right after
     creation plus `POSIX_SPAWN_CLOEXEC_DEFAULT`;
     `posix_spawn_file_actions_addchdir_np` (macOS 10.15+); `SO_NOSIGPIPE`
     instead of `MSG_NOSIGNAL`; the XSI `strerror_r`; `ioctl(TIOCGWINSZ)`;
     `getaddrinfo`; `os_sync_wait_on_address` behind Std.Sys.Wait.
3. **Kinds and text** (SR21; FILE-ERROR-KIND-001; tech #10, #11, #34; API A8,
   G9, G15).
   - `IoErrorKind` is closed and declared by STD-MEMORY-001 M1, without
     `UnexpectedEof` (it belongs to ReadExact). This milestone completes the
     per-target mapping tables in `Std.Sys.Errors` with the host entries
     below, and every entry has a table test. If the declared set lacks a
     kind this table needs, M1 stops: adding a kind later is a breaking change.
   - Refinements:
     - standard input maps `ERROR_ACCESS_DENIED` to `Unavailable` and treats
       `ERROR_BROKEN_PIPE` as end of input (SI1);
     - a Windows `ERROR_ACCESS_DENIED` whose target is a directory, checked on
       the failure path with `GetFileAttributesW`, is `IsADirectory`.
   - `EAI_SYSTEM` carries the errno in the errno domain. NTSTATUS maps through
     `RtlNtStatusToDosError` to the Win32 table and keeps its NTSTATUS domain.
     `OutOfMemory` means the OS reported it; Std allocation failure is
     `AllocError`.

     | Kind | Text | Linux (errno; `EAI_*`) | Windows (Win32 and Winsock) |
     | --- | --- | --- | --- |
     | NotFound | `not found` | ENOENT; EAI_NONAME, EAI_NODATA, EAI_ADDRFAMILY | ERROR_FILE_NOT_FOUND, ERROR_PATH_NOT_FOUND, ERROR_INVALID_DRIVE, ERROR_BAD_NETPATH, ERROR_BAD_NET_NAME, WSAHOST_NOT_FOUND, WSANO_DATA |
     | PermissionDenied | `permission denied` | EACCES, EPERM | ERROR_ACCESS_DENIED, ERROR_PRIVILEGE_NOT_HELD |
     | AlreadyExists | `already exists` | EEXIST | ERROR_FILE_EXISTS, ERROR_ALREADY_EXISTS |
     | IsADirectory | `is a directory` | EISDIR | the refinement above |
     | NotADirectory | `not a directory` | ENOTDIR | ERROR_DIRECTORY |
     | DirectoryNotEmpty | `directory not empty` | ENOTEMPTY | ERROR_DIR_NOT_EMPTY |
     | ReadOnlyFileSystem | `read-only file system` | EROFS | ERROR_WRITE_PROTECT |
     | StorageFull | `storage full` | ENOSPC, EDQUOT | ERROR_DISK_FULL, ERROR_HANDLE_DISK_FULL, ERROR_DISK_QUOTA_EXCEEDED |
     | FileTooLarge | `file too large` | EFBIG | ERROR_FILE_TOO_LARGE |
     | ResourceBusy | `resource busy` | EBUSY, ETXTBSY | ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION, ERROR_BUSY, WSAEPROCLIM |
     | CrossesDevices | `crosses devices` | EXDEV | ERROR_NOT_SAME_DEVICE |
     | TooManyLinks | `too many links` | EMLINK | ERROR_TOO_MANY_LINKS |
     | InvalidFilename | `invalid file name` | ENAMETOOLONG, EILSEQ | ERROR_FILENAME_EXCED_RANGE, ERROR_INVALID_NAME, ERROR_BAD_PATHNAME |
     | InvalidInput | `invalid input` | EINVAL; EAI_BADFLAGS, EAI_SERVICE, EAI_SOCKTYPE, EAI_OVERFLOW | ERROR_INVALID_PARAMETER, ERROR_NEGATIVE_SEEK, WSAEINVAL, WSATYPE_NOT_FOUND |
     | InvalidData | `invalid data` | EBADMSG | ERROR_NO_UNICODE_TRANSLATION |
     | TimedOut | `timed out` | ETIMEDOUT | ERROR_TIMEOUT, WAIT_TIMEOUT, WSAETIMEDOUT |
     | WouldBlock | `would block` | EAGAIN (EWOULDBLOCK) | WSAEWOULDBLOCK |
     | BrokenPipe | `broken pipe` | EPIPE | ERROR_BROKEN_PIPE, ERROR_NO_DATA, ERROR_PIPE_NOT_CONNECTED, WSAESHUTDOWN |
     | ConnectionRefused | `connection refused` | ECONNREFUSED | WSAECONNREFUSED |
     | ConnectionReset | `connection reset` | ECONNRESET | WSAECONNRESET, ERROR_NETNAME_DELETED |
     | ConnectionAborted | `connection aborted` | ECONNABORTED | WSAECONNABORTED |
     | NotConnected | `not connected` | ENOTCONN | WSAENOTCONN |
     | AddressInUse | `address in use` | EADDRINUSE | WSAEADDRINUSE |
     | AddressNotAvailable | `address not available` | EADDRNOTAVAIL | WSAEADDRNOTAVAIL |
     | NetworkUnreachable | `network unreachable` | ENETUNREACH, ENETDOWN | WSAENETUNREACH, WSAENETDOWN |
     | HostUnreachable | `host unreachable` | EHOSTUNREACH, EHOSTDOWN | WSAEHOSTUNREACH, WSAEHOSTDOWN |
     | Unavailable | `unavailable` | EBADF; EAI_AGAIN | ERROR_INVALID_HANDLE, WSATRY_AGAIN, WSASYSNOTREADY |
     | Unsupported | `unsupported` | ENOSYS, EOPNOTSUPP, EAFNOSUPPORT, EPROTONOSUPPORT, ENOTTY; EAI_FAMILY | ERROR_NOT_SUPPORTED, ERROR_CALL_NOT_IMPLEMENTED, WSAEAFNOSUPPORT, WSAEOPNOTSUPP, WSAEPROTONOSUPPORT, WSAVERNOTSUPPORTED |
     | OutOfMemory | `out of memory` | ENOMEM; EAI_MEMORY | ERROR_NOT_ENOUGH_MEMORY, ERROR_OUTOFMEMORY |
     | Other | `other error` | every other code (EMFILE, ENFILE, ELOOP, EAI_FAIL, …) | every other code (WSANO_RECOVERY, …) |

   - Text. `IoErrorKind`'s DisplayFormat writes the text column, held as text
     constants. `IoError`'s DisplayFormat writes the kind text and the tagged
     code: `(errno 2)`, `(Win32 error 5)`, `(NTSTATUS 0xC0000034)`,
     `(getaddrinfo error -2)`. Debug writes the same text. Neither allocates
     or calls the OS, so output that prints only the kind is identical on both
     targets.
   - System messages. `Std.Sys.Errors.WriteMessage` fills UTF-8 text:
     - Windows: `FormatMessageW(FORMAT_MESSAGE_FROM_SYSTEM |
       FORMAT_MESSAGE_IGNORE_INSERTS, …)` into a 512-unit stack buffer, with
       the trailing CR LF removed, transcoded by the Kernel core; NTSTATUS goes
       through `RtlNtStatusToDosError` first.
     - Linux: `__xpg_strerror_r` (the XSI symbol with an int result; the plain
       `strerror_r` symbol is the GNU variant, which may return a static
       string) for errno, and `gai_strerror` for `EAI_*`.
     - Linux text is the C locale's (Buk never calls `setlocale`); Windows
       text is in the user's language.
   - `Errors.Message(code)` is a view whose Display fills a 1 KiB stack buffer
     through `WriteMessage` and writes it lossily, or `unknown error` when the
     OS has no text. Programs that need stable text print the kind.
4. **The process contract** (SR22, SR24; STD-PLATFORM-001; sceptic #17; tech
   #25; F33). Generated POSIX startup does the following before `Main`, for
   every executable (there are no demand facts, SR11):
   - **SIGPIPE** is set to `SIG_IGN`, so writes report `BrokenPipe`. Children
     get the default disposition: M4's `POSIX_SPAWN_SETSIGDEF`, and until M4
     the existing fork path calls `signal(SIGPIPE, SIG_DFL)` in the child
     before `execv`.
   - **Standard descriptors.** Each of descriptors 0, 1 and 2 that is closed
     (`fcntl(fd, F_GETFD)` fails EBADF) is reopened on `/dev/null`: `O_WRONLY`
     for 0 and `O_RDONLY` for 1 and 2, without `O_CLOEXEC`. No later open can
     take these numbers. A read of a closed standard input and a write to a
     closed standard output still fail EBADF, which maps to `Unavailable`
     (SI1), with no recorded state.
   - **Environment.** `main` receives `envp`, and startup copies the pointer
     array once (`malloc`) beside `argv`. Environment reads only this copy, so
     `setenv` and `unsetenv` by linked C code cannot change it under Buk. The
     strings are the kernel-provided startup strings, which libc never
     rewrites.
   - A failure of any step (allocation, `/dev/null`) exits with status 102
     before `Main`, as argument acquisition does.
   - Windows needs no step: a missing standard handle fails
     `ERROR_INVALID_HANDLE` (`Unavailable`), and M4 reads
     the live environment block.
   - M1 re-points `Environment.Contains` on both targets to
     `Std.Sys.Host.Environment.Contains`. Linux searches the copy with exact
     byte names; Windows calls `GetEnvironmentVariableW` after
     `SetLastError(0)`. Until M2 the Windows caller transcodes its UTF-16 name
     to WTF-8 with the Kernel core; M2 deletes that glue.
5. **Std.IO.Buffered** (SI5, OC8; API G6, A7).
   - **BufferedReader.**
     - Create allocates the buffer once and zero-fills it, so reads always
       target initialized bytes; `capacity` zero panics.
     - `Read` serves buffered bytes first. When the buffer is empty and the
       request is at least the capacity, it reads into the caller's span
       directly.
     - `Peek` returns the buffered bytes, reading once when the buffer is
       empty; an empty result is end of input. `Consume(count)` panics when
       `count` exceeds the buffered bytes. `IntoInner` drops buffered bytes.
   - **BufferedWriter.**
     - `Write` copies into the buffer. When the buffer is empty and the input
       is at least the capacity, it writes straight to the inner writer.
     - `Flush` drains with Std.IO's write-all algorithm and keeps the unwritten
       suffix on failure.
     - `Finish` flushes and returns the inner writer, or hands back the
       BufferedWriter with its unflushed bytes and the error (`Rejected`).
       `Abandon` drops unflushed bytes and discharges the inner writer.
     - Formatted text reaches it through `AsText()` (SR17).
   - **Ownership.** Each of the four types is MustDrop exactly when its inner
     type is (OWNER-FACTS-001, SR18): `BufferedWriter[ByteBuilder]` needs no
     `use`, and `BufferedWriter[FileWriter]` does. When Create's allocation
     fails, it disposes of the inner value through the captured `discharge`
     policy and fails `AllocError` (SR39). The policy exists for exactly this
     case, and a File's own `@cleanup` is its implicit policy, so
     `try TextLines.Create(take file)` reads a file with no catch. `IntoInner`
     and `Finish` return the inner value on the success paths. Each type is a thin generic shell over
     a non-generic byte core (SB15).
   - **LineReader** is a BufferedReader whose buffer doubles when a line does
     not fit (OC8's growing reader).
     - It finds line ends with the Kernel `IndexOf` core and compacts with
       `CopyWithin`.
     - The SI3 rules hold: a line ends at LF; a CR directly before it belongs
       to the terminator; any other CR is content; a final unterminated line
       is a line.
     - The returned span borrows the reader until the next call. It is not an
       Iterator, because lending items are not supported (SI3; sceptic #22).
     - A reader or allocation failure keeps the buffered bytes, and the next
       call resumes.
   - **TextLines** is a LineReader that validates each line once with
     `StringView.FromBytes`. An invalid line fails
     `TextLineError { Line, Error }` with its 1-based number and `ValidPrefix`;
     the line is consumed, so the next call continues after it.
   - The inner reader moves into the reader at Create, which amends SI3's
     per-call input. The failure set `R.Error | AllocError` replaces the
     `LineError` stand-in (SI3).

**Compiler work** (lane C coordination; F33).
- `LlvmStartup.fs`: the POSIX entry becomes `main(i32, ptr, ptr)`. It emits the
  SIGPIPE, standard-descriptor and environment-copy steps and exits 102 when
  one fails.
- `AbiPlan.fs`, `CodegenModel.fs`: `ProcessArgumentsPlan` gains the environment
  symbols (`__buk_process_environment_count`, `__buk_process_environment_values`)
  and the POSIX startup steps.
- `Ffi.fs` (`TrustedPrimitive`), `DeclarationContracts.fs`,
  `ProjectionEncoding.fs`, `ProjectionGenericBody.fs`,
  `ProjectionRehydration.fs`, the MIR unary operators and `LlvmPrimitives.fs`:
  two identities join the `process-arguments` family:
  - `process-environment-count`;
  - `process-environment`, an indexed `Span[u8]` holding `NAME=value` and its
    NUL.

  Only the Linux `Std.Sys.Host.Environment.Native` declares them. Each gets
  hostile evidence: ordinary-lookalike denial, HIR forgery and projection
  forgery.

**Deletes.**
- `Std.Sys.Environment` (4 exported externs: `getenv`;
  `GetEnvironmentVariableW`, `GetLastError`, `SetLastError`) and its grant.
- `LineError[E]` and the per-call-input `LineReader.ReadLine(change input,
  in storage)`.

**Migration.** A checked-in script, `tools/migrations/std-platform-002/m1.ps1`,
that reviewers can rerun. It rewrites:
- LineReader construction and calls;
- `LineError` arms into failure-set arms;
- manifests: `Std.Sys.Environment` removed, `Std.Sys.Host` added to
  Std.Platform, `// deps` headers included.

It covers `lib/`, `dogfood/` and `tests/`.

**Landable.** Yes.
- One environment owner behind one Sys front: the startup copy on POSIX, the
  live block on Windows.
- One buffering owner.
- The fork path still spawns, with its interim SIGPIPE reset, until M4.

### M2. Native text, paths and arguments

Owners: `lib/Std.Platform` (new shared modules `NativeText`, `Paths` and
`Arguments`); `lib/Std.Sys.Host` (`Files` path grammar and conversion,
`Arguments`); `lib/Std.Sys.Win32` (`GetFullPathNameW`); compiler startup
(Windows arguments) and the `process-arguments` family.

**Signature table.**

```buk
// Std.Paths. Encoded bytes: raw bytes on POSIX, WTF-8 on Windows (SR23).
// SR38: an API that only reads a borrowed path or OS string takes a source. Each
// conversion is free, lossless and borrow-only: UTF-8 text is valid WTF-8 and
// valid POSIX bytes, and nothing transcodes before the syscall boundary.
export interface OsTextSource
{
    func AsOsText(self): OsStringView [borrows(result, self)];
}
export interface PathSource
{
    func AsPath(self): PathView [borrows(result, self)];
}
// StringView, String, OsStringView, OsString, PathView and Path conform to both.

export view struct OsStringView
{
    export func ToText(self): StringView fails Utf8Error;   // free; validates once
    export func Lossy(self): LossyText;                     // free
    export func AsSpan(self): Span[u8];                     // the encoded bytes
    export func ByteLength(self): usize;                    // encoded bytes (SR33)
    export func IsEmpty(self): bool;
}
conform OsStringView to Eq;               // also Hash, Ord and Debug, all over the encoded bytes
conform OsStringView to ToOwned { type Owned = OsString; }

@move_only export opaque OsString
{
    export func AsView(self): OsStringView;
}
conform OsString to SpanSource[u8];       // AsSpan, Count, IsEmpty and the span algorithms (SR32)
conform OsString to Key { type Lookup = OsStringView; }    // also HashKey and OrderedKey (SR27)
                                                           // also Eq, Hash, Ord, Debug and Clone

@move_only export opaque OsStringBuilder
{
    export func Create(in storage: Allocator): OsStringBuilder;                       // no allocation (SR39)
    export func WithCapacity(byteLength: usize, in storage: Allocator): OsStringBuilder fails AllocError;
    export func Write(change self, text: StringView) fails AllocError;        // autobinds TextWriter
    export func WriteNative(change self, value: OsStringView) fails AllocError;
    export func AsView(self): OsStringView;
    export func Build(take self): OsString;
}
conform OsStringBuilder to TextWriter { type Error = AllocError; }

export opaque LossyText;                  // view; DisplayFormat only
conform LossyText to DisplayFormat;

@move_only export opaque CString
{
    export func FromText(text: StringView, in storage: Allocator): CString fails CStringError | AllocError;
    export func AsCStr(self): CStr;
}
export enum CStringError { EmbeddedNul }
export view struct CStr { export unsafe func AsPtr(self): Ptr[C.Char]; }

// Std.Paths
export view struct PathView                 // a PathSource and an OsTextSource (AsPath, AsOsText)
{
    export func ToText(self): StringView fails Utf8Error;
    export func Lossy(self): LossyText;
    export func Components(self): opaque Iterator[Item = PathComponent];
    export func Parent(self): Option[PathView];
    export func FileName(self): Option[OsStringView];
    export func Stem(self): Option[OsStringView];
    export func Extension(self): Option[OsStringView];
    export func IsAbsolute(self): bool;
    export func StartsWithPath[P](self, base: P): bool requires P: PathSource;     // component-wise
    export func Join[P](self, other: P, in storage: Allocator): Path fails AllocError requires P: PathSource;
    export func AsSpan(self): Span[u8];
    export func ByteLength(self): usize;                    // encoded bytes (SR33)
    export func IsEmpty(self): bool;
}
conform PathView to Eq;                   // also Hash, Ord and Debug
conform PathView to ToOwned { type Owned = Path; }

@move_only export opaque Path                // made by ToOwned(in:), PathBuilder or a Files call
{
    export func AsView(self): PathView;
}
conform Path to SpanSource[u8];           // also Eq, Hash, Ord, Debug and Clone
conform Path to Key { type Lookup = PathView; }            // also HashKey and OrderedKey

@move_only export opaque PathBuilder
{
    export func Create(in storage: Allocator): PathBuilder;                           // no allocation (SR39)
    export func WithCapacity(byteLength: usize, in storage: Allocator): PathBuilder fails AllocError;
    export func Push[P](change self, component: P) fails AllocError requires P: PathSource;
    export func Pop(change self): bool;
    export func SetFileName(change self, name: OsStringView) fails AllocError;
    export func SetExtension(change self, extension: OsStringView): bool fails AllocError;
    export func Clear(change self);
    export func AsView(self): PathView;
    export func Build(take self): Path;
}

export union PathComponent
{
    Prefix { Kind: PrefixKind, Text: OsStringView },
    RootDirectory,
    CurrentDirectory,
    ParentDirectory,
    Normal(OsStringView),
}
export enum PrefixKind { Disk, Unc, Device, Verbatim, VerbatimDisk, VerbatimUnc }

@move_only export opaque NativePathArg
{
    export func FromPath[P](path: P, in storage: Allocator): NativePathArg fails IoError | AllocError requires P: PathSource;   // allocates: From*, not Create (SR39)
    export func AsView(self): PathView;            // carries the converted native form
    export unsafe func AsPtr(self): Ptr[C.Void];   // NUL-terminated; UTF-16 on Windows, bytes on POSIX
}

// Std.Process
export view struct Args
{
    export func Current(): Args [noalloc];
    export func Count(self): usize;
    export func IsEmpty(self): bool;
    export func Get(self, index: usize): Option[OsStringView];
    export func GetPath(self, index: usize): Option[PathView];
    export func GetText(self, index: usize): Option[StringView] fails Utf8Error;   // validates the one argument
    export func Iter(self): opaque Iterator[Item = OsStringView];
}
conform Args to ToOwned { type Owned = OwnedArgs; }

@move_only export opaque OwnedArgs
{
    export func Count(self): usize;
    export func IsEmpty(self): bool;
    export func Get(self, index: usize): Option[OsStringView];
    export func GetPath(self, index: usize): Option[PathView];
    export func Iter(self): opaque Iterator[Item = OsStringView];
}
```

Paved calls:

```buk
for argument in Args.Current().Iter()
{
    if argument == "--help".AsOsText() { return Help(); }
}
try output.PrintLine($"skipped {path.Lossy()}");
let target = try directory.Join("out.csv", in: arena);           // any PathSource (SR38)
```

**Design.**
1. **Encoding** (SR23; SB14; tech #5; API G1, G11, G12).
   - OsString, Path and their builders store the encoded bytes in Memory's
     byte owners (OwnedBytes; ByteBuilder for the builders), without a
     terminator.
     - POSIX: any bytes.
     - Windows: WTF-8, the generalized UTF-8 of UTF-16 code units. A surrogate
       pair is always one 4-byte sequence; an unpaired surrogate is the 3-byte
       form of its code point.
   - Construction never normalizes case, separators, dots, Unicode or links.
   - `WriteNative` on Windows joins a trailing encoded lead surrogate and a
     leading encoded trail surrogate into one 4-byte sequence; POSIX appends
     bytes. PathBuilder never puts two code-unit runs side by side without a
     separator, dot or prefix between them, so it never needs the rule.
   - An interior NUL can be stored. It fails `InvalidInput` at the syscall.
   - `ToText` validates with the Kernel UTF-8 core. An encoded surrogate is
     invalid UTF-8, so `ToText` fails exactly on names that are not text.
     FromText, ToText and AsSpan allocate nothing on either target.
   - **Lossy** writes the text and replaces each invalid part with one U+FFFD:
     an encoded surrogate (3 bytes) is one part, and every other invalid
     sequence follows the Unicode maximal-subpart rule. A valid name displays
     identically on both targets. LossyText has no Eq, Hash or serialization,
     so it can never reopen, compare or hash a path (platform-io.md).
   - Eq, Hash and Ord compare encoded bytes. The order is total, not a
     collation, and on Windows it differs from UTF-16 code-unit order. Debug
     writes `"…"` with OD7 escapes, `\x{hh}` for an invalid byte and
     `\u{d8xx}` for an encoded surrogate.
   - The owners reach the span algorithms through `SpanSource[u8]` (SR32); the
     views expose the same bytes through `AsSpan`, `Count` and `IsEmpty`. Those
     bytes are Std's encoding, not the native wire form and not an interchange
     format (platform-io.md: no universal AsBytes ABI). A forwarded
     `StartsWith` on Path compares bytes, so the component-wise test has its
     own name, `StartsWithPath`.
2. **Path grammar** (tech #54). The grammar is pure target logic in
   `Std.Sys.Host.Files.Native` (SR6). Platform's shared path code asks the front
   for a prefix's length and kind and whether a byte separates.
   - POSIX: `/` separates, and a leading `/` is the root.
   - Windows prefixes are disk (`C:`), UNC (`\\server\share`), device
     (`\\.\name`) and the verbatim forms (`\\?\name`, `\\?\C:`,
     `\\?\UNC\server\share`). `/` and `\` both separate, except inside a
     verbatim path, where only `\` separates and `.` and `..` are ordinary
     names.
   - `Components` follows Rust's `Path::components`: repeated separators
     collapse, `.` appears only as the first component of a relative path,
     `..` always appears, and a trailing separator is ignored.
   - `Parent`, `FileName`, `Stem` and `Extension` follow Rust: `.bashrc` has no
     extension, and `a.tar.gz` has stem `a.tar`. `IsAbsolute` on Windows needs
     a prefix with a root, or a verbatim, UNC or device prefix.
   - `Join` and `Push` follow `PathBuf::push`: an absolute or prefixed `other`
     replaces the base, and a Windows rooted `other` without a prefix keeps the
     base's prefix.
   - Std-detected path errors carry target codes: overlong input is
     `ERROR_FILENAME_EXCED_RANGE`/`ENAMETOOLONG` (`InvalidFilename`), and an
     interior NUL is `ERROR_INVALID_PARAMETER`/`EINVAL` (`InvalidInput`).
3. **Syscall conversion** (SR23; tech #13; sceptic #21; API G8). Every
   path-taking Sys function receives the encoded bytes and converts them into a
   4 KiB stack buffer: `[Uninit[u16]; 2048]` on Windows, `[Uninit[u8]; 4096]`
   on Linux. No PathView call allocates.
   - Linux: the bytes and a NUL. Input of 4,096 bytes or more (PATH_MAX
     counts the NUL) fails `InvalidFilename`.
   - Windows: WTF-8 to UTF-16 through the Kernel core.
     - A result that does not fit `MAX_PATH` (260 units; 248 for
       `CreateDirectoryW`) and is not already verbatim is made absolute with
       `GetFullPathNameW` into the rest of the buffer and passed in verbatim
       form (`\\?\C:\…`, `\\?\UNC\server\share\…`), as Rust's `maybe_verbatim`
       does. Without the prefix, Windows applies MAX_PATH unless the registry
       and the executable manifest both opt in.
     - The input and its absolute form must fit the 2,048 units together, so
       a PathView reaches paths of about 1,000 units. Anything longer fails
       `InvalidFilename`.
   - Rename and Copy convert two paths, 8 KiB.
   - **NativePathArg** is the explicit owner for longer paths and hot loops.
     - `Create` converts once into owned storage. On Windows that is the
       verbatim absolute form, up to 32,767 units plus the NUL; a relative
       path resolves against the current directory at the time of Create.
     - `AsView` returns a PathView that carries this native form, and Sys
       passes it to the OS without the stack conversion. A sub-view (Parent,
       Components) drops it.
     - On Linux it saves only the copy; the kernel still limits paths to
       PATH_MAX.
4. **Arguments** (NATIVE-TEXT-001; SR23; API G2).
   - Windows startup converts the `CommandLineToArgvW` vector to WTF-8 once:
     one `HeapAlloc` block holding a pointer array and NUL-terminated WTF-8
     strings, the same shape as POSIX `argv`. The vector is released right
     after. A failure exits 102 before `Main`. Linux keeps borrowing `argv`.
   - `process-argument` returns a `Span[u8]` with its NUL on both targets.
     `Std.Sys.Host.Arguments` declares both family identities, re-keyed from
     `Std.Sys.Arguments`.
   - `Args` views borrow startup memory and outlive the local `Args` value.
     `Get` measures only the argument it returns. `Iter` yields every argument
     in order, including empty ones, so loops need no index (SR14). `ToOwned`
     copies everything with one allocation per backing list.

**Compiler work** (lane C coordination).
- `LlvmStartup.fs` (Windows):
  - measure each argument's WTF-8 length;
  - `HeapAlloc(GetProcessHeap())` once;
  - transcode 1 to 4 bytes per code point, an unpaired surrogate as its 3-byte
    form;
  - `LocalFree` the vector;
  - exit 102 on failure.

  An EXH row compares the emitted transcoder with the Kernel WTF-8 core.
- `AbiPlan.fs`: the `WindowsCommandLine` acquisition produces byte spans, and
  its length symbol becomes `lstrlenA`.
- `DeclarationContracts.fs`, the `process-arguments` verifier rules and
  `status/compiler-primitives.json`: indexed access returns `Span[u8]` on both
  targets, and the authenticated module is `Std.Sys.Host.Arguments`.

**Deletes.**
- `Std.Sys.Arguments` (no exported externs; `NativeTextView`, `NativeCodeUnit`,
  `NativeTextPointer`).
- From the per-target Platform files:
  - OsString, OsStringView, Path, PathView, Args, OwnedArgs, CString, CStr and
    NativePathArg, with their `List[u16]`/`List[u8]` storage;
  - `PathFromTextError`;
  - the static `Path.ToOwned` and `OsString.ToOwned`;
  - `CodeUnitCount`, `CodeUnit`, `EqualsAscii` and `AsPointer`;
  - the private UTF-8 decoder `AppendTextAsUtf16`.
- M1's Windows name transcoding glue.

**Migration.** Script `m2.ps1`:
- imports to the new modules;
- `Path.FromText` catch arms;
- `CString.ToOwned` → `FromText`, `NativePathArg.Copy` → `Create`,
  `AsPointer` → `AsPtr`;
- `x.EqualsAscii("t")` → `x == "t".AsOsText()`;
- `PathView.FromText(x)`, `OsStringView.FromText(x)` → `x` where a source is taken, else `x.AsPath()`/`x.AsOsText()` (SR38);
- index loops over Args → `Iter()`, in bsum and the listed corpus files.

The per-target File, Directory and Process code converts the new PathView
through the Sys conversion until M3 and M4 delete it.

**Landable.** Yes. One native-text owner and one path grammar. Files, process
and console stay in the per-target files until their milestones.

### M3. Files and directories

Owners: `lib/Std.Platform` (`Files`); `lib/Std.Sys.Host` (`Files`,
`Directories`); the ABI base; `lib/Std.Memory` (`Text`) for the members at the
end of the table.

**Signature table.**

```buk
// Std.Files: module functions for every path-level operation (SR33, SR39). A path
// parameter takes any PathSource (SR38): a literal, a StringView, a String or a
// Path. Each function is a thin inline shell over a non-generic PathView core (SB15).
export func ReadAll[P](path: P, in storage: Allocator): OwnedBytes fails IoError | AllocError requires P: PathSource;
export func ReadText[P](path: P, in storage: Allocator): String fails IoError | AllocError | Utf8Error requires P: PathSource;
export func WriteAll[P, B](path: P, bytes: B) fails IoError requires P: PathSource, B: SpanSource[u8];
export func WriteText[P, T](path: P, text: T) fails IoError requires P: PathSource, T: TextSource;
export func OpenRead[P](path: P): File fails IoError requires P: PathSource;
export func OpenWrite[P](path: P, mode: WriteMode = WriteMode.Truncate): FileWriter fails IoError requires P: PathSource;
export func Open[P](path: P, options: OpenOptions): FileWriter fails IoError requires P: PathSource;
export func Entries[P](path: P): DirectoryEntries fails IoError requires P: PathSource;
export func Walk[P](root: P, in storage: Allocator): DirectoryWalk fails IoError | AllocError requires P: PathSource;
export func Exists[P](path: P): bool fails IoError requires P: PathSource;          // NotFound is false; other failures fail
export func CreateDirectory[P](path: P) fails IoError requires P: PathSource;
export func CreateDirectories[P](path: P) fails IoError requires P: PathSource;
export func RemoveFile[P](path: P) fails IoError requires P: PathSource;
export func RemoveDirectory[P](path: P) fails IoError requires P: PathSource;
export func RemoveAll[P](path: P, in storage: Allocator) fails RemoveAllError | AllocError requires P: PathSource;
export func Rename[P, Q](source: P, target: Q) fails IoError requires P: PathSource, Q: PathSource;
export func Copy[P, Q](source: P, target: Q): u64 fails IoError requires P: PathSource, Q: PathSource;
export func Metadata[P](path: P): FileMetadata fails IoError requires P: PathSource;
export func SymlinkMetadata[P](path: P): FileMetadata fails IoError requires P: PathSource;
export func Canonicalize[P](path: P, in storage: Allocator): Path fails IoError | AllocError requires P: PathSource;

export enum WriteMode { Truncate, Append, CreateNew }

@move_only @must_drop export opaque File       // a read handle, opened by Files.OpenRead
{
    export func ReadAt(change self, offset: u64, change buffer: MutableSpan[u8]): usize fails IoError;
    export func Position(change self): u64 fails IoError;
    export func SetPosition(change self, position: u64) fails IoError;
    export func Metadata(self): FileMetadata fails IoError;
    export func DuplicateHandle(self): File fails IoError;
    @cleanup export func Close(take self);
}
conform File to Reader { type Error = IoError; }

@move_only @must_drop export opaque FileWriter
{
    export func WriteAt(change self, offset: u64, bytes: Span[u8]): usize fails IoError;
    export func ReadAt(change self, offset: u64, change buffer: MutableSpan[u8]): usize fails IoError;
    export func Position(change self): u64 fails IoError;
    export func SetPosition(change self, position: u64) fails IoError;
    export func SyncAll(change self) fails IoError;
    export func Metadata(self): FileMetadata fails IoError;
    export func Finish(take self) fails FileFinishError;
    @cleanup export func Abandon(take self);
}
conform FileWriter to Writer { type Error = IoError; }

export struct OpenOptions { Read: bool; Create: CreateMode; Truncate: bool; Append: bool; }
export enum CreateMode { Existing, IfMissing, New }

export opaque FileMetadata                                  // Copy
{
    export func Kind(self): FileKind;
    export func ByteLength(self): u64;
    export func Modified(self): Instant;
    export func IsReadOnly(self): bool;
}
export enum FileKind { File, Directory, Symlink, Other }

@move_only @must_drop export opaque DirectoryEntries
{
    export func Metadata(self, entry: DirectoryEntry): FileMetadata fails IoError;   // never follows a link
    @cleanup export func Close(take self);
}
conform DirectoryEntries to Iterator { type Item = DirectoryEntry; type Error = IoError; }

// Recursive traversal: depth first, each directory's entries in name order, links
// not followed. The walker owns one directory handle per level and a reused path
// buffer from `in storage`.
@move_only @must_drop export opaque DirectoryWalk
{
    @cleanup export func Close(take self);
}
conform DirectoryWalk to Iterator { type Item = WalkEntry; type Error = IoError; relation ItemRelation = .SharedLend; }
export view struct WalkEntry                    // valid until the next Next
{
    export func Path(self): PathView;           // the root joined with the entry's relative path
    export func RelativePath(self): PathView;   // relative to the root
    export func Name(self): OsStringView;
    export func Kind(self): Option[FileKind];
    export func Depth(self): usize;             // 1 for the root's own entries
    export func Metadata(self): FileMetadata fails IoError;   // never follows a link
}

export opaque DirectoryEntry                                // Copy; owns its name inline
{
    export func Name(self): OsStringView;
    export func Kind(self): Option[FileKind];
}

export struct RemoveAllError { Path: Path; Error: IoError; }
export union FileFinishError { Flush(IoError), Close(IoError), FlushAndClose { Flush: IoError, Close: IoError } }
export union FileOperationError[E] { Operation(E), OperationAndFinish(E, FileFinishError) }
export func FinishFileFailure[E](take output: FileWriter, take error: E) fails FileOperationError[E];

// Std.Environment: the shared module starts here; M4 adds Get, Contains and Snapshot
export func CurrentDirectory(in storage: Allocator): Path fails IoError | AllocError;
export func TempDirectory(in storage: Allocator): Path fails IoError | AllocError;

// Used from STD-TEXT-001 M1: ByteBuilder.SpareCapacity, unsafe ByteBuilder.CommitSpare,
// String.FromBytes(take bytes: OwnedBytes): String fails Rejected[OwnedBytes, Utf8Error].
```

Paved calls:

```buk
let bytes = try Files.ReadAll(path, in: arena);
use entries = try Files.Entries(directory);
for entry in entries { Tally(entry.Name(), entry.Kind()); }
use output = try Files.OpenWrite(path);
try output.AsText().PrintLine($"{total} rows");
try output.Finish();
let scratch = try Environment.TempDirectory(in: arena);
```

**Design.**
1. **File and FileWriter** (API G7, G10).
   - Opening: Linux `openat(AT_FDCWD, path, flags | O_CLOEXEC,
     CreatedFileMode)` with EINTR retry. Windows `CreateFileW` with share mode
     read, write and delete, so open files can be renamed or deleted, and no
     inheritable security attributes.
   - `OpenRead` of a directory fails `IsADirectory` on both targets. Linux
     checks the opened descriptor once (`statx(fd, "", AT_EMPTY_PATH,
     STATX_TYPE)`); Windows uses the directory refinement of
     `ERROR_ACCESS_DENIED`.
   - `OpenWrite` creates or truncates. `OpenAppend` creates or keeps, and
     appends natively (`O_APPEND`; `FILE_APPEND_DATA`).
   - `Open(path, options)` is the power road and always returns a FileWriter:
     - `Create` selects open-existing, create-if-missing or create-new
       (`O_EXCL`; `CREATE_NEW`);
     - `Truncate` together with `Append` fails `InvalidInput`;
     - `Read` adds read access. Without it, `FileWriter.ReadAt` fails
       `PermissionDenied` on both targets before any OS call.
   - `WriteAt` on a writer opened for append fails `InvalidInput` before any
     OS call (Linux `pwrite` ignores the offset under `O_APPEND`; SB4).
   - `ReadAt` and `WriteAt` use `pread64`/`pwrite64`, and `ReadFile`/`WriteFile`
     with `OVERLAPPED` offsets. Afterwards the stream position is unspecified on
     both targets (Windows moves it); `SetPosition` restores it.
   - `SyncAll` is `fsync` or `FlushFileBuffers`. `Finish` is SyncAll and then
     close. It reports the flush, the close or both, with IoError payloads
     (SR21); EINTR from `close` counts as released. It claims no
     directory-entry, power-loss or remote-file-system durability
     (platform-io.md). `Abandon` and File's `Close` are infallible and never
     retried.
   - `DuplicateHandle` is `fcntl(fd, F_DUPFD_CLOEXEC, 3)`, which never yields a
     standard descriptor, or `DuplicateHandle(…, FALSE, DUPLICATE_SAME_ACCESS)`.
     The duplicate shares the position.
   - File and FileWriter are Send, because their handles are integers. The
     Blocking file provider (ASYNC-WORKERS-001) moves them to pool threads.
2. **ReadAll and ReadText** (Rust's `default_read_to_end`; sceptic #15).
   - Open as OpenRead, take the size hint from the open handle (`statx`
     `STATX_SIZE`; `FileStandardInfo.EndOfFile`), and create a ByteBuilder with
     that capacity.
   - Read into `SpareCapacity` through the Sys uninitialized-read call, then
     `CommitSpare` the count. When the builder is exactly full, one 32-byte
     probe read into a stack buffer detects end of file without growing. A
     growing file continues with geometric growth, at least 8 KiB of spare
     space per read.
   - An exact-size file costs one allocation, the reads its size needs at the
     per-call maximum, and the probe.
   - ReadText validates once and converts with `String.FromBytes`, without a
     copy. SR31 turns its `Rejected` into `Utf8Error`. `ReadTextError` is gone.
   - `WriteAll` is OpenWrite, Std.IO's write-all algorithm and Finish. It fails
     with the write error, else the flush error, else the close error.
3. **Metadata** (tech #56).
   - Linux: `statx(AT_FDCWD, path, AT_STATX_SYNC_AS_STAT, STATX_BASIC_STATS)`,
     with `AT_SYMLINK_NOFOLLOW` for SymlinkMetadata, falling back to `fstatat`
     on `ENOSYS` or `EPERM` (older seccomp profiles). Every `statx` use shares
     that fallback: Metadata, the `OpenRead` directory check and the `ReadAll`
     size hint.
   - Windows: `CreateFileW` with no access rights and
     `FILE_FLAG_BACKUP_SEMANTICS` (needed for directories), plus
     `FILE_FLAG_OPEN_REPARSE_POINT` for SymlinkMetadata; then
     `GetFileInformationByHandleEx` for `FileBasicInfo`, `FileStandardInfo` and
     `FileAttributeTagInfo`.
   - Kind: on Linux `S_IFREG`, `S_IFDIR` and `S_IFLNK`, everything else
     `Other`. On Windows a name-surrogate reparse point (symbolic link or
     junction) is `Symlink`; otherwise the directory attribute decides, as in
     Rust's `FileType`.
   - `IsReadOnly`: no write permission bit set (Linux mode `& 0o222` is zero,
     as Rust's `Permissions::readonly`); Windows `FILE_ATTRIBUTE_READONLY`.
   - `Modified` converts FILETIME with STD-SYSTEM-001's rebasing rule, and
     `statx` times directly, into Std.Time's `Instant`.
4. **Entries** (sceptic #22; API G13).
   - Linux: `openat(path, O_RDONLY | O_DIRECTORY | O_CLOEXEC)`, `fdopendir`
     and `readdir`. The kind comes from `d_type`, with `DT_UNKNOWN` as `None`,
     never from a per-entry stat.
   - Windows: `FindFirstFileExW(path\*, FindExInfoBasic, …,
     FIND_FIRST_EX_LARGE_FETCH)` and `FindNextFileW`; kinds come from the
     attributes and the reparse tag.
   - `.` and `..` are skipped.
   - Each entry copies its name into an inline buffer of
     `Std.Sys.Host.Directories.MaximumNameBytes`: 255 on Linux (NAME_MAX) and
     765 on Windows (255 UTF-16 units as WTF-8). Items are independent of the
     iterator (`ItemRelation = .Independent`), so no lending is needed. A
     longer name, which admitted file systems cannot produce, fails the
     iteration with `InvalidFilename`.
   - `DirectoryEntries.Metadata(entry)` never follows a link: Linux
     `statx(dirfd, name, AT_SYMLINK_NOFOLLOW)`; Windows reads the find data that
     each `DirectoryEntry` carries (its attributes, size and times are copied
     into the entry, so any entry answers, not only the latest).
   - Iteration is fused (IT9) and follows the directory's order.
5. **Path operations.**
   - `CreateDirectory` is `mkdirat` or `CreateDirectoryW`. `CreateDirectories`
     creates the missing ancestors front to back over byte prefixes of the same
     view, with no allocation. An ancestor created concurrently is accepted
     when it is a directory; a prefix that is a file fails `NotADirectory`.
   - `RemoveDirectory` removes an empty directory. `Remove` removes a file or a
     link, never a directory. A Windows directory link or junction is removed
     with `RemoveDirectoryW`, as Linux `unlinkat` removes a link.
   - **Rename** (tech #65). Linux `renameat`. Windows opens the source with
     `DELETE` access and `FILE_FLAG_BACKUP_SEMANTICS |
     FILE_FLAG_OPEN_REPARSE_POINT`, then calls `SetFileInformationByHandle`
     (`FileRenameInfoEx`, `FILE_RENAME_FLAG_REPLACE_IF_EXISTS |
     FILE_RENAME_FLAG_POSIX_SEMANTICS`) with the target in verbatim form. When
     the file system rejects that class, it falls back to
     `MoveFileExW(MOVEFILE_REPLACE_EXISTING)`.
     - An existing file is replaced on both targets.
     - Replacing an existing empty directory with a directory succeeds on
       Linux (a file source fails with `EISDIR`'s kind) and fails
       `PermissionDenied` on Windows: an SB4 difference with a decision entry.
   - **Copy** (tech #55) returns the bytes copied.
     - Windows: `CopyFileExW`, which also copies attributes, timestamps and
       alternate data streams; the count comes from its progress routine. The
       same file (equal volume serial and file id) fails `InvalidInput`.
     - Linux: open the source and `statx` it; open the target without
       truncating; fail `InvalidInput` for the same file (equal device and
       inode); truncate; then `copy_file_range`. It falls back to a read/write
       loop, before any byte is copied, on `ENOSYS`, `EXDEV`, `EINVAL`, `EPERM`,
       `EOPNOTSUPP`, `EBADF` or `EOVERFLOW`, or when the first call copies zero
       bytes (procfs; overlayfs in Docker; Rust's `kernel_copy`). Then `fchmod`
       sets the source's permission bits.
     - platform-io.md lists the metadata each target preserves (SB4).
   - **Canonicalize** (sceptic #28): Linux `realpath` into a PATH_MAX stack
     buffer; Windows `GetFinalPathNameByHandleW(FILE_NAME_NORMALIZED |
     VOLUME_NAME_DOS)` on a handle opened with `FILE_FLAG_BACKUP_SEMANTICS`,
     which returns the verbatim form. The result is measured, then copied into
     `in storage`.
6. **RemoveAll** (tech #26, CVE-2022-21658; sceptic #21; API G13).
   - The walk is descriptor-relative and iterative. An explicit stack in
     `in storage` holds one open directory per level and the current path (a
     PathBuilder, for failure reports). There is no recursion.
   - Linux opens each child with `openat(parent, name, O_RDONLY | O_DIRECTORY |
     O_NOFOLLOW | O_CLOEXEC)`. `ELOOP` or `ENOTDIR` means a non-directory,
     removed with `unlinkat(parent, name, 0)`. An emptied directory is removed
     with `unlinkat(parent, name, AT_REMOVEDIR)`. `DT_UNKNOWN` asks
     `statx(parent, name, AT_SYMLINK_NOFOLLOW)`.
   - Windows enumerates the open directory handle with
     `GetFileInformationByHandleEx(FileIdBothDirectoryInfo)` into a per-level
     buffer from `in storage`. It opens each child relative to its parent's
     handle with `NtCreateFile` (`RootDirectory`, `FILE_OPEN_REPARSE_POINT`:
     the relative counterpart of `FILE_FLAG_OPEN_REPARSE_POINT |
     FILE_FLAG_BACKUP_SEMANTICS`) and checks the reparse and directory
     attributes on the opened handle. It deletes through the handle with
     `SetFileInformationByHandle(FileDispositionInfoEx,
     FILE_DISPOSITION_FLAG_DELETE | FILE_DISPOSITION_FLAG_POSIX_SEMANTICS |
     FILE_DISPOSITION_FLAG_IGNORE_READONLY_ATTRIBUTE)`, falling back to
     `FileDispositionInfo`.
   - A link or junction, including one swapped in during the walk, is removed
     and never followed. A root that is itself a link removes only the link.
   - The first failure stops the walk, closes every open level and fails
     `RemoveAllError { Path, Error }` with the failing entry's path. An
     allocation failure fails `AllocError`.
7. **Process directories** (shared `Std.Environment` module).
   - `CurrentDirectory`: Windows `GetCurrentDirectoryW`, measured and then
     filled; Linux `getcwd` into a growing buffer (`ERANGE` doubles it,
     starting at 512 bytes).
   - `TempDirectory` (tech #65): Windows `GetTempPath2W`, resolved through
     `GetModuleHandleW` and `GetProcAddress` because a static import would stop
     programs from loading on 1809, falling back to `GetTempPathW`. Linux
     `TMPDIR` from the startup copy when it is set and non-empty, else `/tmp`.
     `Std.Sys.Host.Environment` gains its value lookup (measure, then fill)
     here; M4's `Get` reuses it.
   - Neither changes process state. Changing the working directory is not
     offered (SR22).

**Deletes.**
- `Std.Sys.Files` (20 exported externs) and its grant.
- From the per-target Platform files: File, FileWriter, Directory,
  DirectoryEntry (`SameName`, `IsDirectory`, `IsReparsePoint`), `JoinEntry`,
  `FileError` (with `UnsupportedReparsePoint`), the find-data code, the
  per-entry `fstatat`, and M2's file glue.
- Foundation's design names `ReadAllError`, `OpenError`, `ReadError`,
  `WriteError`, `DuplicateError` and `FinishError`.

**Migration.** Script `m3.ps1`:
- imports;
- `FileError` arms to IoError kind arms;
- `Directory.Open`/`Next` loops to `Files.Entries`;
- `JoinEntry` to `Join` or `PathBuilder.Push`;
- Rift's `UnsupportedReparsePoint` check to `entry.Kind() == .Some(.Symlink)`.

Error-handling sites the script cannot rewrite are listed in the script and
edited one at a time; they are a handful of files, never a bulk edit.

**Landable.** Yes. One file owner. ASYNC-WORKERS-001 may start once this lands
and its other predecessors have.

### M4. Process, environment and termination

Owners: `lib/Std.Platform` (`Process`, `Environment`, `Termination`);
`lib/Std.Sys.Host` (`Process`, `Environment`, `Signals`); the ABI base;
compiler (the termination cell).

**Signature table.**

```buk
// Std.Process
export view struct Command                       // a borrowed plan (API G3)
{
    export func Create[P](program: P): Command [backed_by(result, program)] requires P: PathSource;   // stores program.AsPath()
    // Args keeps a borrowed view of the caller's span as an internal unsafe
    // ErasedOsTextSpan { Base: Ptr[u8], Count: usize, Stride: usize,
    // View: func(Ptr[u8]): OsStringView } in the `[unsafe] modules` entry
    // Std.Process.Arguments. Its invariant: the span outlives the Command
    // (backed_by(result, values)), and View is the instantiated AsOsText thunk of
    // the element type. Spawn converts each element; nothing is copied before.
    export func Args[S, A](take self, values: S): Command [backed_by(result, values)]
        requires S: SpanSource[A], A: OsTextSource;
    export func Environment(take self, changes: Span[EnvironmentChange]): Command;
    export func ClearEnvironment(take self): Command;
    export func CurrentDirectory[P](take self, path: P): Command [backed_by(result, path)] requires P: PathSource;
    export func StandardInput(take self, stdio: Stdio): Command;
    export func StandardOutput(take self, stdio: Stdio): Command;
    export func StandardError(take self, stdio: Stdio): Command;
    export func Spawn(self, in storage: Allocator): ChildProcess fails IoError | AllocError;
    export func Output(self, in storage: Allocator): ProcessOutput fails IoError | AllocError;
    export func Run(self, in storage: Allocator): ExitStatus fails IoError | AllocError;   // inherits stdio, waits
}
export enum Stdio { Inherit, Null, Pipe }
export union EnvironmentChange { Set { Name: OsStringView, Value: OsStringView }, Remove { Name: OsStringView } }

@move_only @must_drop export opaque ChildProcess
{
    export func Id(self): u32;
    export func Wait(change self): ExitStatus fails IoError;
    export func TryWait(change self): Option[ExitStatus] fails IoError;
    export func Kill(change self) fails IoError;
    export func TakeStandardInput(change self): Option[PipeWriter];
    export func TakeStandardOutput(change self): Option[PipeReader];
    export func TakeStandardError(change self): Option[PipeReader];
    @cleanup export func Close(take self);
}
export union ExitStatus
{
    Code(i32),
    Signal(i32),                                  // POSIX only
    export func IsSuccess(self): bool;
}
conform ExitStatus to DisplayFormat;              // "exit code 3", "signal 9"; also Eq and Debug
export struct ProcessOutput { Status: ExitStatus; StandardOutput: OwnedBytes; StandardError: OwnedBytes; }

@move_only @must_drop export opaque PipeReader { @cleanup export func Close(take self); }
conform PipeReader to Reader { type Error = IoError; }
@move_only @must_drop export opaque PipeWriter { @cleanup export func Close(take self); }
conform PipeWriter to Writer { type Error = IoError; }

export func Exit(code: i32): Never;
export func CurrentId(): u32;
export func CurrentExecutable(in storage: Allocator): Path fails IoError | AllocError;

// Std.Environment (SR22; CurrentDirectory and TempDirectory arrived in M3)
export func Get[N](name: N, in storage: Allocator): Option[OsString] fails AllocError requires N: OsTextSource;
export func GetText[N](name: N, in storage: Allocator): Option[String] fails AllocError | Utf8Error
    requires N: OsTextSource;
export func Contains[N](name: N): bool requires N: OsTextSource;
export func Snapshot(in storage: Allocator): EnvironmentSnapshot fails IoError | AllocError;

@move_only export opaque EnvironmentSnapshot
{
    export func Count(self): usize;
    export func IsEmpty(self): bool;
    export func Get[N](self, name: N): Option[OsStringView] requires N: OsTextSource;
    export func Iter(self): opaque Iterator[Item = (OsStringView, OsStringView)];
}

// Std.Process (SR11, SR24)
export enum TerminationKind { Interrupt, Terminate }
export opaque Termination                         // Copy token proving the handlers are installed
{
    export func Install(): Termination fails IoError;
    export func Requested(self): Option[TerminationKind];
    export func Wait(self): TerminationKind;
    export func WaitUntil(self, deadline: Deadline[SystemDomain]): DeadlineOutcome[TerminationKind];
}
```

Paved calls:

```buk
// The argument array is a temporary that lives until the statement ends.
let result = try Command.Create("git").Args(["status", "--short"]).Output(in: arena);
let home = try Environment.GetText("HOME", in: arena);
let termination = try Termination.Install();
if termination.Requested() is .Some(_) { return Shutdown(); }
```

**Design.**
1. **Command** (API G3; SR34).
   - A Command is a view plan. It borrows its program, arguments, changes and
     directory, and every setter is an infallible `take self` that returns the
     updated plan. Only `Spawn` and `Output` take storage.
   - `Args` replaces the argument list; argv[0] is the program as given.
     `Environment` replaces the change list. `ClearEnvironment` starts the child
     from an empty environment. The defaults inherit the environment, the
     current directory and all three standard streams.
   - Spawn measures every native buffer (program path, command line or argv,
     environment block or envp, directory, attribute list) and allocates them
     once from `in storage`. They are released when Spawn returns.
   - A NUL in the program, an argument, a name or a value fails `InvalidInput`;
     so does an empty name or a name containing `=` (after the first character
     on Windows).
2. **Windows spawn** (tech #27, #29, #35, #53).
   - **Program.** A program with a separator or a drive is used as given and
     made absolute against the parent's directory (`GetFullPathNameW`). A bare
     name is searched in the child's PATH when the plan sets one, else the
     parent's, with `.exe` appended when it has no extension. The current
     directory is never searched. The resolved path is `lpApplicationName`, so
     `CreateProcessW` searches nothing.
   - **Command line**: the inverse of the MSVC argument rules. An empty
     argument, or one containing a space or tab, is quoted. n backslashes
     before a `"` become 2n+1, and before the closing quote 2n. The program
     name follows the first-argument rule and may not contain `"`. The line is
     a writable buffer of at most 32,767 units including the NUL; a longer one
     fails `InvalidInput`.
   - **Batch files.** A `.bat` or `.cmd` target runs as `cmd.exe /e:ON /v:OFF
     /d /c "<script> <arguments>"`, with `cmd.exe` from `GetSystemDirectoryW`
     and cmd escaping as in Rust's `make_bat_command_line`. An argument that cmd
     cannot represent fails `InvalidInput` (CVE-2024-24576). Batch detection
     is case-insensitive and runs on the resolved path after Win32
     normalization (`GetFullPathNameW`, which strips trailing dots and
     spaces), and PATH candidates are normalized the same way
     (CVE-2024-43402); acceptance 22 includes `x.bat.`, `x.bat ` and `X.BaT`.
   - **Environment block**, when the plan changes or clears the environment:
     UTF-16 `NAME=value` entries starting from `GetEnvironmentStringsW` (unless
     cleared), with the changes applied by case-insensitive name. The entries
     are sorted by name with `CompareStringOrdinal(…, TRUE)`, names are
     deduplicated case-insensitively, and an extra NUL ends the block (an empty
     block is two NULs). It is passed with `CREATE_UNICODE_ENVIRONMENT`.
   - **Inheritance**: `STARTUPINFOEXW` with `EXTENDED_STARTUPINFO_PRESENT`,
     `bInheritHandles = TRUE` and `PROC_THREAD_ATTRIBUTE_HANDLE_LIST`. The list
     holds exactly the child's standard handles, deduplicated, without null or
     pseudo handles, each an inheritable duplicate made for this spawn with
     `DuplicateHandle` and closed after `CreateProcessW`. No parent handle
     changes its inheritability. When the child inherits no standard handle,
     the attribute is omitted and `bInheritHandles` is FALSE, because
     `UpdateProcThreadAttribute` rejects an empty list. A missing parent standard handle stays null in
     `STARTUPINFO`.
   - **Pipes.** Each piped stream is a uniquely named pipe,
     `\\.\pipe\buk-<pid>-<FreshIdentity()>`, created with
     `FILE_FLAG_FIRST_PIPE_INSTANCE` and `PIPE_REJECT_REMOTE_CLIENTS`; a name
     collision retries with a new identity up to `PipeNameAttempts` times. The
     parent's end is opened with `FILE_FLAG_OVERLAPPED`, as Rust's
     `anon_pipe` does: anonymous pipes cannot do overlapped IO, which the async
     sprints need. The child's end is synchronous. `Null` opens `NUL`. Blocking
     PipeReader and PipeWriter calls issue overlapped IO with an event and wait
     for it.
   - The thread handle is closed at once. ChildProcess keeps the process
     handle and the process id.
3. **Linux spawn** (tech #28). Std never forks.
   - `posix_spawnp` is used only for a bare name when the plan leaves PATH
     unchanged (glibc searches the parent's PATH). Otherwise Platform resolves
     the path by execvp's rules over the child's PATH (a candidate is a
     regular file that `faccessat(…, X_OK, AT_EACCESS)` admits; an unset PATH
     searches `/bin:/usr/bin`) and calls `posix_spawn`.
   - A relative program path is made absolute against the parent's directory
     on both targets, so `CurrentDirectory` never changes which program
     runs.
   - File actions: `posix_spawn_file_actions_adddup2` for the child's pipe
     ends; `addopen("/dev/null")` for `Null`; `addchdir_np` for the directory
     (glibc 2.29+; the POSIX.1-2024 name `addchdir` is exported only from glibc
     2.44). Pipe ends are never descriptors 0–2, because startup reopened them
     (M1).
   - Attributes: `POSIX_SPAWN_SETSIGMASK` with an empty mask and
     `POSIX_SPAWN_SETSIGDEF` with SIGPIPE, so children get the default
     disposition (SR24).
   - The environment is an `envp` built from the startup copy (unchanged
     entries point into it) plus the plan's changes, matched by exact bytes.
   - Pipes are `pipe2(O_CLOEXEC)`. `posix_spawn*` returns its error number,
     exec failures included (error channel: returned errno).
   - Every other descriptor Std opened is close-on-exec. Descriptors that
     foreign code opens without `O_CLOEXEC` are outside the contract.
4. **ChildProcess** (tech #33; API G14).
   - `Wait` blocks (`waitpid` with EINTR retry; `WaitForSingleObject(INFINITE)`
     and then `GetExitCodeProcess`), caches the status, and reaps exactly once.
   - `TryWait` is the non-blocking variant (SR33): `waitpid(WNOHANG)`. Windows
     tests `WaitForSingleObject(handle, 0)` before `GetExitCodeProcess`,
     because a process may exit with code 259 (`STILL_ACTIVE`).
   - `Kill` sends SIGKILL or calls `TerminateProcess(handle, 1)`; on Windows an
     access-denied result for a process that has already exited counts as
     success. After a cached status it does nothing, so Linux never signals a
     reaped id.
   - `ExitStatus.Code` holds the exit code on both targets (Windows keeps the
     32-bit pattern); `Signal` occurs only on POSIX. `IsSuccess` is `Code(0)`.
   - `@cleanup Close` closes the process handle and the untaken pipe ends and,
     on Linux, makes one `waitpid(WNOHANG)` reap attempt. It never blocks and
     never kills, on either target. A child that is still running keeps
     running; on Linux its zombie remains until the parent exits. This replaces
     the blocking Linux close.
5. **Output** (Rust's `read2`; API G4).
   - Output spawns with standard output and error piped, and standard input
     `Null` unless the plan sets it; a piped standard input is closed at once
     (Rust's `wait_with_output`).
   - It drains both pipes at once on the calling thread, with no helper thread.
     Linux sets the parent's ends `O_NONBLOCK` and `poll`s both. Windows issues
     an overlapped `ReadFile` on each, with one event each, and waits with
     `WaitForMultipleObjects`.
   - Each read targets at least 8 KiB of ByteBuilder spare capacity. After
     both streams end, it waits for the child and builds the ProcessOutput.
6. **Environment** (SR22; G2 as SR22 settles it).
   - `Get` copies the value into `in storage`. `Contains` copies nothing.
     `Snapshot` copies every entry into one owner whose views iterate in native
     order. A name that is empty, contains a NUL, or contains `=` (after the
     first character on Windows) is never present.
   - POSIX reads only the startup copy (M1), with exact byte names. Windows
     reads the live block: `GetEnvironmentVariableW`, measured and then filled
     (retried when the value grows in between), and
     `GetEnvironmentStringsW`/`FreeEnvironmentStringsW`, converted to WTF-8,
     with case-insensitive names (`CompareStringOrdinal`).
   - So a change made by foreign code after startup is visible on Windows and
     not on POSIX. Safe Buk cannot make one; the decision entry records the
     difference.
   - There is no Set and no Remove. A child gets an explicit environment
     through its Command.
   - `Contains` moves from the per-target files into the shared module, which
     M3 created.
   - `Process.CurrentExecutable` (sceptic #28): Linux
     `readlink("/proc/self/exe")` into a growing buffer; Windows
     `GetModuleFileNameW(NULL)`, measured by doubling.
7. **Termination** (SR11, SR24; sceptic #17).
   - `Install` installs the handlers once and sets the cell's installed bit;
     later calls only return the token. Concurrent first calls may both
     install, which is harmless.
   - POSIX: `sigaction` for SIGINT and SIGTERM with `SA_RESTART`. The handler
     is a Buk C-ABI function with `[noalloc, nonblocking, no_panic, no_trap]`.
     It saves errno, ORs the kind bit into the cell with Release ordering,
     wakes waiters with `Std.Sys.Wait.WakeAll` (a futex syscall, which is
     async-signal-safe), and restores errno.
   - Windows: `SetConsoleCtrlHandler`. The handler runs on a system-created
     thread and is declared `[noalloc, no_panic, no_trap]`, not `nonblocking`:
     for the close events it blocks in `Std.Sys.Wait.Wait` on the cell.
     - `CTRL_C_EVENT` and `CTRL_BREAK_EVENT` set `Interrupt` and return TRUE.
     - `CTRL_CLOSE_EVENT`, `CTRL_LOGOFF_EVENT` and `CTRL_SHUTDOWN_EVENT` set
       `Terminate`, wake waiters, and then block. The program keeps the
       system's grace period (about five seconds for close) to observe the
       request and exit; the system ends the process when it expires.
   - `Requested` reads the cell with Acquire ordering. `Terminate` dominates
     `Interrupt`, and requests are sticky. `Wait` and `WaitUntil` park on the
     cell through `Std.Sys.Wait`.
   - Before Install, the default dispositions hold. Children do not inherit
     the handlers: exec resets caught signals on POSIX, and console handlers are
     per process on Windows.
8. **Exit.** `Process.Exit(code)` calls `exit` on Linux (linked C `atexit`
   handlers run; Buk cleanup does not) or `ExitProcess` on Windows. POSIX keeps
   the low 8 bits. `CurrentId` keeps its name (SR34 does not rename it).

**Compiler work.** The termination cell (SR11) joins STD-MEMORY-001 M3's
process-cell family:
- a zero-initialized `u32` in startup memory;
- the trusted `process-termination-cell` identity,
  `TerminationRequestCell(): View[Atomic[u32]]` in `Std.Sys.Host.Signals`;
- its lowering, its inventory row, and hostile evidence (ordinary lookalike,
  HIR forgery, projection forgery).

**Deletes.**
- `Std.Sys.Process` (16 exported externs, including `fork`, `execv` and
  `_exit`) and its grant; M1's interim child reset.
- From the per-target Platform files: the `Process` struct, `ProcessCommand`
  (`ArgNative`), the Windows `AppendQuoted`, `ChildProcess`, `ProcessError`,
  the `Environment` struct, `NativeArgumentPointer` (the argv rescan),
  `NativeArgumentCount`, and M2's process glue.
- The blocking Linux child cleanup.

**Migration.** Script `m4.ps1`:
- `Process.Command(path, in:)` plus `ArgNative` calls to
  `Command.Create(path).Args(...)`, with the arguments collected into an array
  or a List;
- `ChildProcess.Wait` results from `i32` to `ExitStatus`;
- `ProcessError` arms; imports.

**Landable.** Yes. One spawn route per target, and no fork. One environment
owner.

### M5. Console and terminal

Owners: `lib/Std.Platform` (`Console`, `Terminal`); `lib/Std.Sys.Host`
(`Console`); the ABI base. The per-target Platform files are deleted here.

**Signature table.**

```buk
// Std.Console
@move_only export opaque Output             // standard output or standard error (SR39)
{
    export func Standard(): Output;
    export func StandardError(): Output;
    // The inherent text members shadow Writer's byte Write (two-tier lookup), so
    // output.Write("text") writes text and WriteBytes is the byte route. Generic
    // code reaches both through TextWriter and Writer.
    export func Write(change self, text: StringView) fails IoError;
    export func WriteLine(change self, text: StringView) fails IoError;
    export func WriteBytes(change self, bytes: Span[u8]) fails IoError;
}
conform Output to TextWriter { type Error = IoError; }   // Print and PrintLine are its defaults
conform Output to Writer { type Error = IoError; }       // its Write forwards to WriteBytes

@move_only export opaque Input
{
    export func Standard(): Input;
    export func Read(change self, change buffer: MutableSpan[u8]): usize fails IoError;
}
conform Input to Reader { type Error = IoError; }

// Std.Console
export enum StandardStream { Input, Output, Error }
export struct TerminalSize { Columns: u16; Rows: u16; }
export func IsTerminal(stream: StandardStream): bool;
export func Size(): Option[TerminalSize];
export func WidthProfile(): DisplayWidthProfile;
export func EnableVirtualTerminal(stream: StandardStream) fails IoError;
```

Paved calls:

```buk
var output = Output.Standard();
try output.PrintLine($"{name.Lossy()}: {count}");
var lines = try TextLines.Create(take Input.Standard(), in: storage);   // no obligation: no `use`
if Console.IsTerminal(.Output) { try Console.EnableVirtualTerminal(.Output); }
```

**Design.**
1. **Stream values** (SI2 amended; tech #30).
   - `Output` and `Input` become MoveOnly owners created by `Standard()`, and
     `Output.StandardError()` gives the error stream (one type, SR39). Each queries its standard handle and console mode once at
     creation (`GetStdHandle`, `GetConsoleMode`; POSIX needs neither), never
     per write.
   - On a Windows console each holds a few bytes inline: Output up to three bytes of a UTF-8 sequence split across writes;
     Input a pending lead surrogate and up to three UTF-8 bytes of a read that
     did not fit the caller's buffer. Copying would duplicate held bytes, so
     the values are not Copy. On POSIX the hold is always empty.
   - This amends SI2's stateless Copy selector (decision entry):
     `Output.Standard` becomes `Output.Standard()`.
2. **Output on Windows** (tech #30).
   - A console handle receives UTF-16 through `WriteConsoleW` in chunks of at
     most `ConsoleChunkUnits` that end on scalar boundaries. Every chunk is
     written completely.
   - The byte route (`WriteBytes` and the Writer conformance) holds a UTF-8
     sequence split across calls (at most three bytes) until it completes, and
     counts the held bytes as written. Bytes that cannot be valid UTF-8 fail
     `InvalidData` (`ERROR_NO_UNICODE_TRANSLATION`) when they come first in the
     call; otherwise the valid prefix is written and its count returned.
   - The text route (`Write`, `WriteLine`, TextWriter) writes valid text; a
     pending held sequence makes it fail `InvalidData`.
   - A redirected handle (file or pipe) receives the bytes through `WriteFile`,
     with no transcoding and no hold.
   - Held bytes left when the value is dropped are an incomplete sequence and
     are dropped, as in Rust's console writer.
3. **Output on POSIX.** `write` with EINTR retry. EPIPE is `BrokenPipe`,
   because SIGPIPE is ignored. A closed stream is `Unavailable` (EBADF).
   Invalid UTF-8 passes unchanged on POSIX and on Windows redirected handles;
   only a Windows console rejects it, an SB4 difference with a decision entry.
4. **Input** (SI1; STDIN-001; tech #30).
   - Windows console: `ReadConsoleW` reads UTF-16 cooked line input, and the
     value transcodes it to UTF-8. It holds a lead surrogate across reads and
     the UTF-8 bytes that did not fit the caller's buffer, so even a 1-byte
     buffer works. `CONSOLE_READCONSOLE_CONTROL` wakes on Ctrl-Z, and a Ctrl-Z
     at the start of a line is end of input. A read interrupted by a console
     control event (`ERROR_OPERATION_ABORTED`) is retried.
   - Windows redirected: `ReadFile`; `ERROR_BROKEN_PIPE` is end of input.
     POSIX: `read` with EINTR retry.
   - STDIN-001's rules hold: zero on a nonempty buffer is end of input, a read
     after it reads again, and a missing or unreadable stream is
     `Unavailable` (Windows `ERROR_INVALID_HANDLE` or `ERROR_ACCESS_DENIED`;
     POSIX EBADF, including a descriptor that M1 reopened).
5. **Terminal.**
   - `IsTerminal`: `isatty`; on Windows, `GetConsoleMode` succeeds. An MSYS or
     Cygwin pty is a pipe and reports false.
   - `Size`: the terminal of standard output, else of standard error, through
     `ioctl(fd, TIOCGWINSZ)` (variadic) or the window rectangle of
     `GetConsoleScreenBufferInfo`. None when neither is a terminal.
   - `WidthProfile` is `Wide` when the Windows console output code page is 932,
     936, 949 or 950, or when the first set of `LC_ALL`, `LC_CTYPE` and `LANG`
     in the POSIX startup environment begins with `ja`, `ko` or `zh`.
     Otherwise it is `Narrow`.
   - `EnableVirtualTerminal(stream)` sets `ENABLE_VIRTUAL_TERMINAL_PROCESSING`
     on a Windows console output handle (Windows 10 1511+); on POSIX it makes
     no call when the stream is a terminal. A stream that is not a terminal
     fails `Unsupported` on both targets (`ENOTTY`; `ERROR_NOT_SUPPORTED`).

**Deletes.**
- `Std.Sys.Console` (10 exported externs, including `MultiByteToWideChar`) and
  its grant.
- `lib/Std.Platform/src/linux.buk`, `lib/Std.Platform/src/windows.buk` and the
  `[source.targets]` entries of `lib/Std.Platform/buk.toml`.
- `ConsoleError`, `InputError`, the per-write console-mode query and the
  code-page console input.

**Migration.** Script `m5.ps1`: `Output.Standard` → `Output.Standard()`,
`ErrorOutput.Standard` → `Output.StandardError()` and `Input.Standard` →
`Input.Standard()`, with a `var` binding (every write takes `change self`); ConsoleError and InputError arms to IoError; imports.

**Landable.** Yes. Std.Platform has no per-target file and no target branch,
and no `export extern` exists outside the ABI base.

### M6. Networking

Owners: `lib/Std.Platform` (`Net`); `lib/Std.Sys.Host` (`Net`); the ABI base
(sockets, resolver, layouts).

**Signature table.**

```buk
// Std.Net (SR24)
export union IpAddress
{
    V4 { Octets: [u8; 4] },
    V6 { Octets: [u8; 16], Scope: u32 },
    export func Parse(text: StringView): IpAddress fails AddressParseError;
}
conform IpAddress to DisplayFormat;               // RFC 5952; also Eq, Hash, Ord and Debug
export struct SocketAddress
{
    Address: IpAddress;
    Port: u16;
    export func Parse(text: StringView): SocketAddress fails AddressParseError;
}
conform SocketAddress to DisplayFormat;           // "1.2.3.4:80", "[::1%3]:80"; also Eq, Hash, Ord, Debug
export struct AddressParseError { Kind: AddressParseErrorKind; Index: usize; }
export enum AddressParseErrorKind
{
    UnexpectedEnd, InvalidCharacter, LeadingZero, OutOfRange,
    WrongGroupCount, InvalidCompression, InvalidZone, MissingPort,
}

export func Resolve(host: StringView, port: u16, in storage: Allocator): List[SocketAddress]
    fails IoError | AllocError;

@move_only @must_drop export opaque TcpListener
{
    export func Bind(address: SocketAddress): TcpListener fails IoError;
    export func Accept(change self): (TcpStream, SocketAddress) fails IoError;
    export func AcceptUntil(change self, deadline: Deadline[SystemDomain])
        : DeadlineOutcome[(TcpStream, SocketAddress)] fails IoError;
    export func LocalAddress(self): SocketAddress fails IoError;
    export unsafe func AsNativeHandle(self): NativeSocket;
    @cleanup export func Close(take self);
}

@move_only @must_drop export opaque TcpStream
{
    export func Connect(address: SocketAddress): TcpStream fails IoError;
    export func ConnectUntil(address: SocketAddress, deadline: Deadline[SystemDomain])
        : DeadlineOutcome[TcpStream] fails IoError;
    export func ReadUntil(change self, change buffer: MutableSpan[u8], deadline: Deadline[SystemDomain])
        : DeadlineOutcome[usize] fails IoError;
    export func WriteUntil(change self, bytes: Span[u8], deadline: Deadline[SystemDomain])
        : DeadlineOutcome[usize] fails IoError;
    export func Shutdown(change self, direction: ShutdownDirection) fails IoError;
    export func SetNoDelay(change self, enabled: bool) fails IoError;
    export func LocalAddress(self): SocketAddress fails IoError;
    export func PeerAddress(self): SocketAddress fails IoError;
    export unsafe func AsNativeHandle(self): NativeSocket;
    @cleanup export func Close(take self);
}
conform TcpStream to Reader { type Error = IoError; }
conform TcpStream to Writer { type Error = IoError; }
export enum ShutdownDirection { Read, Write, Both }

@move_only @must_drop export opaque UdpSocket
{
    export func Bind(address: SocketAddress): UdpSocket fails IoError;
    export func SendTo(change self, bytes: Span[u8], target: SocketAddress): usize fails IoError;
    export func ReceiveFrom(change self, change buffer: MutableSpan[u8]): Datagram fails IoError;
    export func ReceiveFromUntil(change self, change buffer: MutableSpan[u8], deadline: Deadline[SystemDomain])
        : DeadlineOutcome[Datagram] fails IoError;
    export func Connect(change self, peer: SocketAddress) fails IoError;
    export func Send(change self, bytes: Span[u8]): usize fails IoError;
    export func Receive(change self, change buffer: MutableSpan[u8]): Datagram fails IoError;
    export func LocalAddress(self): SocketAddress fails IoError;
    export unsafe func AsNativeHandle(self): NativeSocket;
    @cleanup export func Close(take self);
}
export struct Datagram { ByteLength: usize; Source: SocketAddress; Truncated: bool; }

// Std.Sys.Host.Net: `export opaque NativeSocket` (Copy; SOCKET or descriptor as an integer)
```

Paved calls:

```buk
use stream = try TcpStream.Connect(address);
let deadline = monotonic.After(Duration.Seconds(5));          // monotonic: SystemMonotonicClock
match try stream.ReadUntil(change buffer, deadline)
{
    .Completed(count) => Consume(buffer.AsSpan().Prefix(count)),
    .DeadlineElapsed => Retry(),
}
let addresses = try Net.Resolve("localhost", 8080, in: arena);
```

**Design.**
1. **Addresses** (tech #57).
   - Parsing is strict. IPv4 is four dotted decimal octets without leading
     zeros (no octal, hex or shortened forms). IPv6 follows RFC 4291 §2.2: one
     to four hex digits per group, `::` at most once, embedded IPv4 in the last
     32 bits, and an optional `%<decimal>` zone (interface names are not
     resolved).
   - Output is canonical RFC 5952 text: lowercase hex, no leading zeros, and
     `::` for the longest run of two or more zero groups (the first on a tie)
     and never for one group. IPv4-mapped addresses (`::ffff:0:0/96`) print as
     a dotted quad (§5). A nonzero scope prints `%<decimal>`.
   - `SocketAddress` text is `a.b.c.d:port` or `[v6%scope]:port`.
     `AddressParseError` has the shared `{ Kind, Index }` shape (SR19).
2. **Resolution** (API G15).
   - `Resolve` is Blocking: `getaddrinfo` or `GetAddrInfoW` with
     `ai_socktype = SOCK_STREAM` (one entry per address), in the resolver's
     order, freed with `freeaddrinfo` or `FreeAddrInfoW`.
   - The host must be ASCII and non-empty; anything else fails `InvalidInput`.
     IDNA is out of scope, so Windows passes `AI_DISABLE_IDN_ENCODING` for
     parity with glibc.
   - `EAI_*` codes keep their own domain in NativeErrorCode; Windows resolver
     errors are Winsock codes. Kinds follow the M1 table: "host not found"
     (`EAI_NONAME`, `WSAHOST_NOT_FOUND`) is `NotFound`, and a temporary failure
     is `Unavailable`.
3. **Sockets** (tech #31, #32; SR24).
   - Creation: Linux `socket(…, SOCK_CLOEXEC)` and `accept4(…, SOCK_CLOEXEC)`.
     Windows `WSASocketW` with `WSA_FLAG_OVERLAPPED | WSA_FLAG_NO_HANDLE_INHERIT`
     (overlapped is also what the async backends need), plus
     `SetHandleInformation` to clear inheritance on accepted sockets.
   - IPv6 sockets set `IPV6_V6ONLY` on both targets, because the defaults
     differ. Linux listeners set `SO_REUSEADDR`; Windows sets nothing (its
     `SO_REUSEADDR` allows port theft). The backlog is `ListenBacklog` (128).
   - Linux sends use `MSG_NOSIGNAL`, so a socket write fails `BrokenPipe` even
     if foreign code restores SIGPIPE. ASYNC-LINUX-001's io_uring sends inherit
     the ignored disposition and should pass the same flag.
   - `ReceiveFrom` and `Receive` report truncation with the initialized
     prefix. Linux reads with `recvmsg` and checks `MSG_TRUNC` in `msg_flags`;
     Windows `recvfrom` fills the buffer and fails `WSAEMSGSIZE`, which becomes
     `Truncated = true`. An empty datagram is a real message.
   - Windows unconnected UDP sockets disable `SIO_UDP_CONNRESET` (`WSAIoctl`),
     so an earlier ICMP port-unreachable never fails a later `ReceiveFrom`, as
     on Linux.
   - `@cleanup Close` is infallible and never retried (`close`,
     `closesocket`). `unsafe AsNativeHandle` returns the handle for the async
     backends, which register these same handles (SR24) and own any later mode
     changes.
4. **Deadlines** (API G5; temporal.md). There are no sticky socket timeouts.
   - An `*Until` operation first attempts the operation without waiting. While
     the deadline has not elapsed, it waits for readiness and tries again. The
     socket is nonblocking for the call only: Linux passes `MSG_DONTWAIT` where
     the call takes flags and otherwise sets and restores `O_NONBLOCK` (accept,
     connect); Windows sets and restores `ioctlsocket(FIONBIO)`. The waits are
     `poll` on Linux and `select` on Windows.
   - The wait time is the remaining time from `SystemMonotonicClock`, rounded
     up to the wait call's unit and recomputed after every wake.
   - When the deadline elapses with no progress, the result is
     `DeadlineElapsed` and nothing is consumed or sent. A partial write
     returns `Completed` with its count. The outcome is identical on both
     targets; no blocking call ever times out inside Winsock, so a socket never
     enters Winsock's indeterminate timed-out state.
   - `ConnectUntil` connects nonblocking. Linux waits with `poll(POLLOUT)` and
     reads `SO_ERROR`. Windows waits with `select` (write set for success,
     except set for failure), because `WSAPoll` misses failed connects before
     Windows 10 2004.
5. **Winsock** (SR11; consistency #41).
   - Every Windows socket owner and every `Resolve` call holds one
     `WSAStartup(MAKEWORD(2, 2))` reference: taken before the socket is created
     or the resolver runs, released with `WSACleanup` after `closesocket` or
     `FreeAddrInfoW`. Each accepted socket takes its own reference.
   - A failed `WSAStartup` fails that Bind, Connect, Accept or Resolve with an
     IoError holding the returned code (`WSASYSNOTREADY` is `Unavailable`,
     `WSAVERNOTSUPPORTED` `Unsupported`, `WSAEPROCLIM` `ResourceBusy`). There is
     no global initializer and no startup fact.
6. **IPv6 lanes.** When the lane's probe reports IPv6 loopback unavailable, the
   IPv6 rows assert the documented typed failure: binding `[::1]` fails
   `Unsupported` (EAFNOSUPPORT) or `AddressNotAvailable` (EADDRNOTAVAIL), and
   the receipt records which. They never skip.

**Deletes.** Nothing old: networking is new. `Std.Platform` gains `ws2_32`
through Std.Sys.Host only.

**Migration.** None. New corpus and native cases.

**Landable.** Yes. ASYNC-WINDOWS-001 and ASYNC-LINUX-001 may start; STD-DATA-001
may start once the whole sprint has landed.

## Out of scope

- Async IO, registration and awaitable socket or process types: the async
  sprints. They receive Platform files (M3) and `AsNativeHandle` (M6).
  Adopting a socket that a backend or foreign code created into a Platform
  owner is not offered here.
- STD-PLATFORM-001's Sync, Thread, AT4 and BlockingExecutor parts:
  STD-SYSTEM-001 (plan §11; consistency #13).
- Raw terminal mode, key and mouse events, and colors beyond enabling VT
  processing.
- File locking, memory-mapped files, creating symbolic or hard links,
  permission and time setters, `SetLength`, extended attributes and file
  watching.
- Setting environment variables or the working directory (SR22).
- Process groups, sessions, resource limits, job objects, `pidfd` handles
  (tech #66) and waiting for a child with a deadline.
- TLS, HTTP, Unix domain sockets, raw sockets, multicast, socket options other
  than `TCP_NODELAY` and `IPV6_V6ONLY`, and linger.
- IDNA, and DNS beyond `getaddrinfo`.
- Signals other than SIGINT and SIGTERM, and SIGPIPE's disposition.
- Time zones and the system zone providers (plan §12).
- Darwin and ARM64 admission; Darwin mappings are named only.

## Acceptance

1. `Buk.Std.Sys.Host` exists as shared fronts plus `.Native` modules, and its
   `.Native` modules alone hold unsafe code and raw-FFI authority. Every
   extern it uses is declared once in the ABI base with its C prototype and
   error channel. [M1]
2. Every entry of both mapping tables is exercised by a table test. Native
   tests produce, on both targets: NotFound (missing file, missing parent),
   PermissionDenied (Linux as the non-root user; Windows on a read-only file),
   AlreadyExists (create-new), IsADirectory (a directory opened for write and
   for read), NotADirectory (Entries of a file), DirectoryNotEmpty,
   InvalidFilename (overlong path), InvalidInput (interior NUL), BrokenPipe and
   Unavailable (closed standard input). Linux also produces CrossesDevices
   (rename from `/dev/shm`). [M1, M3]
3. IoErrorKind text exists for every kind. IoError's Display shows the kind
   text and the tagged code. `Errors.Message` writes the OS text for a fixed
   code set and `unknown error` for an unassigned code, without allocating.
   No Windows message contains an unexpanded `%1`. [M1]
4. Injected EINTR (test points) on read, write, open, wait and poll is retried;
   `close` is never retried; connect after EINTR completes through
   `poll(POLLOUT)` and `SO_ERROR`. [M1, M6]
5. Process contract, by process isolation on Linux:
   - a Buk program writing to a closed pipe fails `BrokenPipe` and chooses its
     own exit status; it is not killed by SIGPIPE;
   - its child has SIGPIPE at the default (mask `0x1000` of `SigIgn` in
     `/proc/self/status` is clear: signal 13 is bit 12), through the interim reset in M1 and
     `posix_spawn` in M4;
   - descriptors 0, 1 and 2 closed at entry are never returned by a later
     open; reading the closed standard input and writing the closed standard
     output fail `Unavailable`;
   - a linked C fixture's `setenv` and `unsetenv` after startup do not change
     `Environment.Contains`, `Get` or `Snapshot`;
   - an injected startup failure exits 102 before `Main`. [M1, M4]
6. Buffering, under one-byte, exact and oversized scripted reads and writes:
   - BufferedReader, BufferedWriter, LineReader and TextLines meet their
     contracts, and reads and writes at least the capacity bypass the buffer;
   - `Finish` hands back the writer and its unflushed bytes on failure;
   - a failing Create allocation disposes of the inner value through its
     policy exactly once (FailingAllocator; a File inner is closed) and fails
     `AllocError`;
   - `BufferedWriter[ByteBuilder]` needs no `use`, and `BufferedWriter[FileWriter]`
     without `use` is rejected (COR);
   - LineReader keeps the SI3 terminator rules and grows past its initial
     capacity;
   - TextLines reports the first invalid line with its 1-based number and
     `ValidPrefix`, then continues. [M1]
7. Native text: POSIX non-UTF-8 names and Windows unpaired-surrogate names
   round-trip through OsString, Path, Args, directory listing and open.
   `ToText` fails exactly on invalid data. Lossy writes one U+FFFD per encoded
   surrogate and per maximal invalid subpart. FromText, ToText, Lossy, AsSpan,
   `Args.Get` and `Args.Iter` allocate nothing. [M2, M3]
8. WTF-8: `WriteNative` joins a trailing lead and a leading trail surrogate
   into one 4-byte sequence, and no stored value contains a surrogate pair as
   two 3-byte sequences. [M2]
9. The path component table matches the expected decomposition of every
   fixture: Windows disk, UNC, device and the three verbatim forms, mixed
   separators, `/`, `.` and `..` inside verbatim paths; POSIX root, `.`, `..`
   and repeated separators. Parent, FileName, Stem, Extension, IsAbsolute,
   StartsWithPath, Join and PathBuilder agree with the table recorded from
   Rust's `Path` and `PathBuf`. [M2]
10. Long paths on a default Windows machine (no long-path opt-in): a
    1,000-unit path opens through PathView by verbatim conversion; a
    32,000-unit path opens through NativePathArg; a path beyond the scratch
    fails `InvalidFilename` through PathView. Linux: a 4,095-byte path opens,
    and 4,096 bytes fail `InvalidFilename`. [M2]
11. Arguments: Windows arguments arrive as WTF-8 with their exact native units
    (empty, quotes, backslashes, unpaired surrogates), checked by spawning with
    a native command line; an injected conversion failure exits 102;
    `Args.Iter` yields every argument in order, including empty ones; `Get(i)`
    reads only argument i (STR). [M2]
12. OsString and Path satisfy the Key laws with their views as Lookup: lookups
    by view agree with Eq and Hash. CString rejects an interior NUL, and
    NativePathArg passes a path to a foreign function on both targets. [M2]
13. Files: ReadAll of empty, 1, 4,095, 4,096 and 4,097 bytes, 64 MiB and a
    file growing during the read is exact. An exact-size file costs one
    allocation (STR). A forced short-read seam exercises the per-call cap.
    ReadText fails `Utf8Error` with the exact `ValidPrefix`. WriteAll replaces
    the content. [M3]
14. File and FileWriter:
    - the Open options matrix (Existing, IfMissing, New × Truncate × Append ×
      Read) behaves alike on both targets;
    - ReadAt and WriteAt hit their offsets, and SetPosition restores the
      position;
    - `FileWriter.ReadAt` without read access fails `PermissionDenied`;
    - Finish reports flush, close and both by fault injection, with IoError
      payloads;
    - DuplicateHandle returns an independent close-on-exec, non-inheritable
      handle that shares the position. [M3]
15. Every file, directory, pipe and socket handle Std opens is close-on-exec
    (`FD_CLOEXEC` set; a child sees none) and non-inheritable on Windows
    (`HANDLE_FLAG_INHERIT` clear). [M3, M4, M6]
16. Metadata: kinds (file, directory, symlink, Windows junction, Linux FIFO as
    Other), ByteLength, Modified (consistent with SystemClock within the file
    system's resolution) and IsReadOnly are right. `statx` falls back to
    `fstatat` on injected ENOSYS and EPERM. SymlinkMetadata never follows a
    link. [M3]
17. Entries over 10,000 entries yields each name once, with kinds, `.` and
    `..` skipped and no per-entry stat on Linux (STR). An entry stays valid
    after later Next calls (COR run). [M3]
18. RemoveAll:
    - removes a tree 1,000 levels deep without recursion;
    - never follows a link or junction swapped in during the walk, through a
      test-point pause between enumeration and open;
    - removes only the link when the root is a link;
    - stops at the first failure with its exact path in RemoveAllError
      (PermissionDenied on the non-root Linux lane; a file open without share
      delete on Windows). [M3]
19. Rename replaces an existing file on both targets, on Windows through
    `FileRenameInfoEx` and through `MoveFileExW` when a seam forces the
    fallback. Renaming onto an existing empty directory gives the documented
    per-target result. [M3]
20. Copy preserves bytes (empty, 1 byte, 64 MiB) and permission bits (Linux)
    or attributes (Windows), returns the count, refuses the same file with
    `InvalidInput`, and on Linux falls back on each listed errno and on a zero
    first copy (test points). [M3]
21. Canonicalize returns the absolute path with links resolved (the verbatim
    form on Windows). CreateDirectories accepts existing and concurrently
    created directories and fails `NotADirectory` when a prefix is a file.
    CurrentDirectory returns the absolute working directory; TempDirectory
    honors a set `TMPDIR` on Linux and uses `GetTempPathW` when a seam hides
    `GetTempPath2W`. [M3]
22. Command quoting round-trips every fixture through a child echo program:
    spaces, tabs, quotes, backslash runs before quotes and at the end, empty,
    Unicode, unpaired surrogates (Windows) and invalid UTF-8 (Linux). argv[0]
    follows its rule. `.bat` and `.cmd` targets reject unescapable arguments
    with `InvalidInput` (the CVE-2024-24576 fixtures). A NUL anywhere, and a
    command line over 32,767 units, fail `InvalidInput`. [M4]
23. Program resolution: a bare name is found in the child's PATH when the plan
    changes it, else the parent's; the Windows current directory is never
    searched; `.exe` is appended; a relative program resolves against the
    parent's directory on both targets, even with CurrentDirectory; a
    missing program fails `NotFound`. [M4]
24. Environment: explicit changes and ClearEnvironment give the child exactly
    the requested environment (Windows block sorted case-insensitively and
    deduplicated; Linux `envp`). `Get`, `Contains` and `Snapshot` are exact,
    including non-UTF-8 values on Linux and unpaired surrogates on Windows. No
    setter exists (COR fail). [M4]
25. Spawn: the child inherits only its standard handles (a parent file and the
    parent's pipe ends are invisible to it); Spawn allocates once (STR); no
    `fork` symbol remains in Std (LINT); the child's signal mask is empty. [M4]
26. ChildProcess: Wait caches its status and reaps once; TryWait returns None
    for a running child; a Windows child exiting with 259 is reported exited;
    Kill terminates the child and does nothing after a cached status; dropping
    a running child performs no blocking wait and no kill (ISO, counted through
    test points). [M4]
27. Output collects 10 MiB on each stream without deadlock and without a new
    thread (ISO). [M4]
28. Termination:
    - Install is idempotent;
    - SIGINT and SIGTERM on Linux, and Ctrl-C, Ctrl-Break and closing the
      pseudoconsole on Windows (ConPTY), set Requested and wake Wait and
      WaitUntil;
    - without Install, SIGINT ends the process with the signal;
    - a child of an installed process has default dispositions. [M4]
29. `Process.Exit` exits with its code, and CurrentExecutable returns this
    program's path. [M4]
30. Console output under ConPTY:
    - ASCII, BMP and astral text appear exactly;
    - a UTF-8 sequence split across byte writes is held and completed;
    - invalid UTF-8 fails `InvalidData` on the console, while the same bytes
      reach a pipe and a file unchanged;
    - console and pipe output of the same text are identical;
    - one `GetConsoleMode` per stream value (STR). [M5]
31. Console input under ConPTY: typed BMP and astral characters arrive as
    exact UTF-8, through 1-byte and 3-byte caller buffers, and across a
    surrogate pair split between `ReadConsoleW` calls. Ctrl-Z at the start of a
    line ends input. Ctrl-C with Termination installed does not fail the read.
    Redirected input returns raw bytes. STDIN-001's closed-input rules hold on
    both targets. [M5]
32. Terminal: IsTerminal is true under ConPTY and a Linux pty and false for
    pipes and files; Size reports the fixture's size; EnableVirtualTerminal
    succeeds on a console and fails `Unsupported` on a pipe on both targets;
    WidthProfile follows its rule. [M5]
33. Addresses: IPv4 and IPv6 parse and RFC 5952 output round-trip. The invalid
    matrix (leading zeros, octal, hex and short IPv4, too many groups, two
    `::`, bad embedded IPv4, non-numeric zone, port out of range) fails with
    the exact kind and index. IPv4-mapped addresses print as a dotted quad.
    [M6]
34. Resolve: `localhost` resolves to loopback, a numeric host resolves without
    DNS, a non-ASCII host fails `InvalidInput`, and injected resolver codes
    (test points) map to their kinds. [M6]
35. TCP over IPv4 and IPv6 (or IPv6's documented typed failure when the probe
    says it is unavailable):
    - echo, Accept, Connect, Shutdown and NoDelay work;
    - a closed port gives `ConnectionRefused`, a bound port `AddressInUse`;
    - a write after the peer closes gives `BrokenPipe` or `ConnectionReset`,
      never SIGPIPE;
    - ReadUntil, WriteUntil, AcceptUntil and ConnectUntil return
      `DeadlineElapsed` with nothing consumed when the deadline passes, and
      `Completed` otherwise, identically on both targets; ConnectUntil's
      elapsed case is driven by a TEST-POINTS-001 seam on the connect wait.
      [M6]
36. UDP: send and receive work; truncation reports the initialized prefix and
    `Truncated` on both targets; an empty datagram is a message;
    ReceiveFromUntil follows the deadline rules; a Windows unconnected socket
    never fails `ConnectionReset` after an ICMP port-unreachable. [M6]
37. Each Windows socket and each Resolve holds exactly one `WSAStartup`
    reference and releases it at close (counted through test points). An
    injected `WSAStartup` failure surfaces as the documented IoError. [M6]
38. No `export extern` exists outside the ABI base. The five old Sys packages
    and the per-target Platform files are gone, Std.Platform's manifest has no
    `[source.targets]`, and Std lint is clean for these packages. No resource
    or guard type in Std.Platform, Std.IO.Buffered or Std.Sys.Host exposes a
    field (SB6; STD-PLATFORM-001). [M5]
39. Source-free consumers use Std.Platform, Std.IO.Buffered and Std.Sys.Host
    through `.bki`, including bsum. [M1–M6]
40. bsum and Rift pass their black-box suites on both lanes after every
    landing. [M1–M6]
41. [M2–M5] Sources and the v3 file and process surface (SR38, SR39):
    - `Files.ReadText("x.txt", in:)`, `Files.ReadText(path, in:)` with a `Path`,
      a `String` and an `OsString`, and `Command.Create("git").Args(["a", "b"])`
      compile with no conversion call, allocate nothing before the syscall
      boundary, and give the same native calls as the PathView forms (STR);
    - `Files.Walk` visits a fixture tree depth first in name order without
      following links, its entry paths are valid until the next `Next`, and
      closing it early releases every directory handle;
    - `Files.Exists` is false for a missing path and fails for a permission
      error; `Files.WriteText` round-trips with `ReadText`;
    - `Command.Run` inherits the standard streams and returns the exit status;
    - `Output.StandardError()` writes to standard error with Output's console
      rules, and `output.Write("text")` resolves to the text member while
      `Writer` generic code writes bytes.

## Test plan

Mode-bit, permission and long-path fixtures live under the lane's `TMPDIR`
(STD-HARNESS-001 Scope 11), never in the bind-mounted lane copy. Console rows
run under STD-HARNESS-001's ConPTY fixture on Windows and its pty fixture on
Linux.

Every gate runs in the real lanes (sceptic #15): the Windows S3 host with its
ConPTY fixture, and the non-root Linux container on its pinned image with its
IPv6 probe. Platform-tagged tests never skip silently. Heavy rows say "S3
sample; full sweep is a recorded qualification run".

| ID | Type | Covers | Lanes |
| --- | --- | --- | --- |
| T1 | UNIT | both mapping tables, entry by entry; kind text (acceptance 2–3) | both |
| T2 | NAT | kind production matrix (acceptance 2) | both |
| T3 | UNIT + STR | IoError Display, `Errors.Message`, no allocation (acceptance 3) | both |
| T4 | FI | EINTR seams; close not retried; connect completion (acceptance 4) | Linux |
| T5 | ISO | SIGPIPE, child disposition, descriptor reopen, environment copy with a C fixture, exit 102 (acceptance 5) | Linux; Windows (closed handles) |
| T6 | UNIT + FI + PROP | buffered types under scripted readers and writers with recorded seeds; FailingAllocator on Create and growth (acceptance 6) | both |
| T7 | COR | conditional MustDrop of buffered types (run and fail cases) | both |
| T8 | NAT | native-text round trips through every API (acceptance 7) | both |
| T9 | EXH | WTF-8 join over every lead and trail pair; Lossy over every 1–3 byte sequence; startup transcoder against the Kernel core. S3 sample; full sweep is a recorded qualification run | both |
| T10 | DIF | path grammar and operations against the table recorded from Rust (acceptance 9) | both |
| T11 | NAT | long paths, NativePathArg, interior NUL (acceptance 10) | both |
| T12 | ISO + FI | Windows WTF-8 arguments; exit 102; iteration and no rescan (acceptance 11) | Windows; both |
| T13 | UNIT | Key laws for OsString and Path; CString; NativePathArg through a foreign call (acceptance 12) | both |
| T14 | NAT + FI + STR | ReadAll, ReadText and WriteAll matrix; short-read seam; one allocation (acceptance 13) | both |
| T15 | NAT + FI | Open options matrix, positional IO, Finish faults, DuplicateHandle (acceptance 14) | both |
| T16 | ISO | close-on-exec and non-inheritance of every handle kind (acceptance 15) | both |
| T17 | NAT + FI | Metadata kinds and fields; `statx` fallback seam (acceptance 16) | both |
| T18 | NAT + STR + COR | Entries over 10,000 entries; syscall counts; entry validity (acceptance 17) | both |
| T19 | NAT + FI | RemoveAll depth, link swap at a test-point pause, link root, first failure (acceptance 18) | both |
| T20 | NAT + FI | Rename, Copy, Canonicalize, CreateDirectories, CurrentDirectory, TempDirectory (acceptance 19–21) | both |
| T21 | ISO | quoting fixtures through a child echo program; batch-file fixtures (acceptance 22) | both; Windows |
| T22 | ISO | program resolution and directories (acceptance 23) | both |
| T23 | ISO + NAT + COR | environment changes, Get, Contains, Snapshot; no setter (acceptance 24) | both |
| T24 | ISO + STR | inheritance, one allocation, empty signal mask (acceptance 25) | both |
| T25 | ISO | ChildProcess lifecycle, exit code 259, non-blocking cleanup (acceptance 26) | both |
| T26 | ISO | Output with 10 MiB per stream; thread count (acceptance 27) | both |
| T27 | ISO | Termination by signal and console event (acceptance 28) | Linux; Windows (ConPTY) |
| T28 | ISO | Exit and CurrentExecutable (acceptance 29) | both |
| T29 | NAT | console output under ConPTY; the same bytes to a pipe and a file (acceptance 30) | Windows; both for pipes |
| T30 | NAT | console input under ConPTY; redirected input; STDIN-001 rules (acceptance 31) | Windows; both |
| T31 | NAT | terminal under ConPTY and a Linux pty (acceptance 32) | both |
| T32 | UNIT + EXH | address parse and format; the invalid matrix; every IPv6 zero-run pattern of eight groups (acceptance 33) | both |
| T33 | NAT + FI | Resolve, including injected resolver codes (acceptance 34) | both |
| T34 | NAT | TCP matrix, deadlines, IPv6 or its typed failure (acceptance 35) | both |
| T35 | NAT | UDP matrix (acceptance 36) | both |
| T36 | FI + STR | Winsock references and an injected `WSAStartup` failure (acceptance 37) | Windows |
| T37 | LINT | externs only in the ABI base; no per-target Platform files; unsafe only in listed modules; numeric policy (acceptance 38) | both |
| T38 | SF | Platform, Buffered and Sys.Host through `.bki`; hostile summaries reject (acceptance 39) | both |
| T39 | COR | one run case per paved call of every new public type | both |
| T40 | DOC | every export's doc example runs as a doc-test | both |
| T41 | NAT | bsum and Rift black-box suites (acceptance 40) | both |
| T42 | MEAS | the rows in Performance evidence | Windows, Linux |
| T43 | HAR | Std lint refuses a seeded per-target file in Std.Platform and a seeded exported extern in Std.Sys.Host | Windows |
| T44 | COR, SF | path and argument sources; `Files.Walk`, `Exists`, `WriteText`; `Command.Run`; `Output.StandardError` (acceptance 41) | both |

## Review surfaces

1. **Sys exactness and the process contract.**
   - Every extern against its C prototype, error channel and link input;
     layouts (`statx`, `dirent64`, `WIN32_FIND_DATAW`, the `FILE_*_INFO`
     classes, `STARTUPINFOEXW`, `sockaddr_*`, `addrinfo`/`ADDRINFOW`, `msghdr`,
     `WSADATA`).
   - Error capture order; the EINTR and close rules; close-on-exec and
     inheritance.
   - The startup changes: `envp` copy, descriptor reopen, SIGPIPE, Windows
     WTF-8 arguments, the termination cell, and their trusted identities.
   - Spawn on both targets: quoting, batch files, program resolution, the
     handle list, the environment block, `posix_spawn` actions and attributes.
   - Signal and console handlers; Winsock references; RemoveAll's relative
     opens.
   - Spec alignment with SR6, SR11, SR22–SR24 and the technical review items;
     maintainability of the `.Native` split; test adequacy of the FI and ISO
     rows.
2. **API semantics and the Std source profile.**
   - Lossless native text and the WTF-8 invariant; the lexical path grammar
     and the conversion policy; the IoError domain, kinds and text.
   - Resources: Close, Finish and Abandon, child cleanup precedence, the
     buffered types' ownership and Rejected hand-back.
   - The read-only environment; console encoding and the hold; deadlines as
     `*Until` operations; the SR33 conventions and the SR34 renames.
   - The paved call sites against the source-ergonomics questions; every
     changed `.buk` file against the Std rewrite source profile.
   - Spec alignment with SR21, SR23, SR32–SR34 and the API review items;
     maintainability of one owner per mechanism; test adequacy of the UNIT,
     COR and DOC rows.
3. **Parity, evidence and performance.**
   - The Windows and Linux matrix and every documented SB4 difference.
   - Gates that the real lanes can satisfy: non-root, ConPTY, the IPv6 probe,
     verbatim paths.
   - Fault injection through test points; process isolation; the STR gates
     and MEAS rows.
   - Migration completeness: the scripts, stale-reference searches, bsum and
     Rift, the ledgers and identity delta.
   - The handle surface that ASYNC-WORKERS-001, ASYNC-WINDOWS-001 and
     ASYNC-LINUX-001 consume.
   - Spec alignment with the plan's §7–§10; test adequacy across all rows.

## Greenfield

- **Adds:**
  - `Buk.Std.Sys.Host` with Files, Directories, Console, Process, Environment,
    Arguments, Net and Signals;
  - Std.Platform's shared modules (Errors, NativeText, Paths, Arguments, Files,
    Process, Environment, Termination, Console, Terminal, Net);
  - the final Std.IO.Buffered; IoError text and the host mapping entries;
  - the POSIX startup contract, Windows WTF-8 arguments and the termination
    cell.
- **Deletes (Std):**
  - the packages `Std.Sys.Files`, `Std.Sys.Console`, `Std.Sys.Process`,
    `Std.Sys.Environment` and `Std.Sys.Arguments`, with their 50 exported
    externs;
  - `lib/Std.Platform/src/linux.buk` and `windows.buk`;
  - `NativeTextView`, `PathFromTextError`, `FileError`, `InputError`,
    `ConsoleError`, `ProcessError`, `LineError`, `Directory`, `JoinEntry`,
    `ProcessCommand`, `ArgNative`;
  - the static `Path.ToOwned` and `OsString.ToOwned`; `CString.ToOwned`;
    `NativePathArg.Copy`; `AsPointer`; `CodeUnitCount`, `CodeUnit` and
    `EqualsAscii`; `DirectoryEntry.SameName`, `IsDirectory` and
    `IsReparsePoint`;
  - the fork spawn, the argv rescan, the blocking Linux child cleanup, the
    per-entry `fstatat`, the per-write console-mode query, the code-page
    console input and the private UTF-8 decoder.
- **Deletes (compiler):** the Windows `Span[u16]` argument shape and its
  `lstrlenW` length symbol, and the retention of the `CommandLineToArgvW`
  vector until completion.
- **Stale references that must reach zero** in `lib/`, `dogfood/`, `tests/`,
  `std/` and `src/`: `Std.Sys.Files`, `Std.Sys.Console`, `Std.Sys.Process`,
  `Std.Sys.Environment`, `Std.Sys.Arguments`, `NativeTextView`,
  `PathFromTextError`, `FileError`, `InputError`, `ConsoleError`,
  `ProcessError`, `ReadTextError`, `FileErrorKind`, `UnsupportedReparsePoint`,
  `LineError`, `ProcessCommand`, `ArgNative`, `JoinEntry`, `CodeUnitCount`,
  `EqualsAscii`, `NativeArgumentPointer`, `execv`, `fork`, `CString.ToOwned`,
  `NativePathArg.Copy`, `AsPointer`, `ErrorOutput`, `PathView.FromText`,
  `OsStringView.FromText`, and `Output.Standard` and `Input.Standard`
  without a call (the old spelling).

## Identity and ledger delta

| Kind | Item | Change | Evidence |
| --- | --- | --- | --- |
| Trusted family | `process-arguments` (`process-argument-count`, `process-argument`) | re-keyed to `Std.Sys.Host.Arguments` (M2); Windows indexed access returns WTF-8 `Span[u8]`; the "native code unit" verifier rule becomes "byte spans on both targets" | T12; hostile rows re-run |
| Trusted identities (new) | `process-environment-count`, `process-environment` | added to the family (M1), declared only on POSIX; read the startup `envp` copy | T5; hostile rows |
| Process cell (new) | `process-termination-cell` | added to the process-cell family (M4) with its inventory row | T27; hostile rows |
| Startup behavior | POSIX SIGPIPE ignored, descriptors 0–2 reopened, `envp` copied; Windows arguments converted to WTF-8; exit 102 on failure | recorded in the family's verifier rules and startup notes (M1, M2) | T5, T12 |
| Exported externs outside the ABI base | Environment 4 (M1), Files 20 (M3), Process 16 (M4), Console 10 (M5) | 50 → 0 | T37 |
| Authority grants | `Buk.Std.Sys.Host` (raw FFI scoped to its `.Native` modules) | added (M1); the grants of the five old packages removed as each is deleted; bsum, Rift and Weave grant commands updated | `grants` on both lanes |
| Ledger | `std.standard-input` | implemented → validated (M5): Linux native claimed, text lines delivered; raw keyboard input stays a Terminal concern out of scope | T5, T30, re-keyed STDIN001 rows |
| Ledger | `std.ffi-foundation` | stays validated; evidence re-keyed to `CString.FromText` and `NativePathArg.FromPath` (M2) | T13 |
| Ledger | `std.foundation` | stays validated; S09, S10 and COREPROCESS001 evidence re-keyed to the migrated tests | T8, T14, T21 |
| Ledger (new) | `std.platform-io` | new row → validated at M5: files, directories, paths, native text, process, environment, termination, console, terminal | T8–T31 |
| Ledger (new) | `std.blocking-sockets` | new row → validated at M6 | T32–T36 |
| Architecture | `status/compiler-architecture.json` | owner notes for `LlvmStartup.fs` (startup contract) and `AbiPlan.fs` (`ProcessArgumentsPlan`); no new F# file | — |

Ledger states change only with the passing tests named in the receipt.

## Performance evidence

**Gates** (STR; deterministic; plan §7.5):

| ID | Gate |
| --- | --- |
| P1 | Entries over 10,000 entries: zero `statx`/`fstatat` calls on Linux; zero per-entry queries on Windows |
| P2 | ReadAll of an exact-size file: one allocation; ⌈size / per-call maximum⌉ reads plus one probe |
| P3 | Every PathView call, FromText, ToText, Lossy, `Args.Get`/`Iter` and `Errors.Message`: zero allocations |
| P4 | BufferedWriter: N writes of total B bytes at capacity C issue at most ⌈B / C⌉ inner writes plus the bypass writes; a bypassing BufferedReader read copies nothing into the buffer |
| P5 | One `GetConsoleMode` per stream value; none per write |
| P6 | `Command.Spawn`: one allocation from `in storage` |
| P7 | LineReader and TextLines search lines with the Kernel `IndexOf` core (IR shape: no per-byte Option accessor in the loop) |
| P8 | An `*Until` operation with data ready makes no wait call |
| P9 | One `WSAStartup` and one `WSACleanup` per socket and per Resolve |

**Measurements** (MEAS; recorded at O2 on both lanes against STD-HARNESS-001's
pinned baselines, read by the owner, never gates):

| ID | Workload | Named algorithm | Baseline |
| --- | --- | --- | --- |
| M-1 | ReadAll of 1 GiB (qualification run; 64 MiB in S3) | size hint plus a 32-byte probe (Rust's `default_read_to_end`) | Rust `fs::read`; C `read` loop |
| M-2 | Entries over 10,000 entries | `readdir` with `d_type`; `FindFirstFileExW` with large fetch | Rust `fs::read_dir`; C `readdir` |
| M-3 | spawn and wait of a trivial child | `posix_spawn`; `CreateProcessW` with a handle list | Rust `Command::status`; C `posix_spawn` |
| M-4 | 10^6 lines through BufferedWriter to a pipe | buffered write-through | Rust `BufWriter<Stdout>` |
| M-5 | LineReader and TextLines over 1 GiB | line split by `memchr` (Rust's `BufRead::read_until`) | Rust `BufRead::lines` |
| M-6 | Components of 10^6 paths | Rust's `Path::components` | Rust |
| M-7 | 1 GiB TCP loopback echo | blocking sockets | Rust `TcpStream` |
| M-8 | Command.Output with 10 MiB per stream | Rust's `read2` | Rust `Command::output` |

Each landing also records compile time (bsum warm, Std cold) and suite time,
before and after.

**`mirWork` gate** (plan §7.5; performance plan risk K5, decision MW1).
Each landing runs the strict numeric policy three times, and `mirWork` must
be equal in all three. The per-package own and replayed `mirWork` table is a
landing artifact, recorded beside the receipt with its change against the
sprint's base. A landing above 85% of `MaxMirWork` stops the sprint until the
owner decides; the budget is never raised to pass.

## Flagship use

`dogfood/bsum` changes in the same publication as each milestone (P3):
- **M1.** `bsum big.csv | head -1` on Linux ends with status 2 and `bsum:
  cannot write output`, instead of dying by SIGPIPE; the black-box suite pins
  it.
- **M2.** File names print with `{name.Lossy()}`, so a non-ASCII name prints
  the same on both targets; arguments iterate with `Args.Current().Iter()`;
  `EqualsAscii` becomes `==`. `WriteName` and the index loops in
  `dogfood/bsum/src/cli.buk` and `main.buk` are deleted (NATIVE-TEXT-001's
  flagship use).
- **M3.**
  - A directory argument summarizes every regular file below it, walked with
    `Files.Walk`: depth first, entries in name order, links not followed,
    rows named by their relative path.
  - Named files and walked files open with `Files.OpenRead` and stream through
    `TextLines`, so bsum's memory bound stays one buffer per input.
  - Failures print the kind: `bsum: cannot read 'missing.csv': not found`
    (FILE-ERROR-KIND-001's flagship use; this amends SI4's `native error N`
    message).
- **M4.** bsum installs a `Termination` listener: Ctrl-C or SIGTERM stops it
  after the current input, and it prints the partial summary with status 130.
- **M5.** bsum writes through `Output.Standard()` and reads through
  `Input.Standard()`; Windows console output of non-ASCII names is exact.
- **M6.** None: bsum has no network input. SR1's per-landing rule records
  the exception; M1–M5 carry the sprint's use.

Rift migrates with M2, M3 and M5 (Args, Entries, Join, console values).

## Adoption list

- **Removed stand-ins:**
  - `LineError[E]`, the failure-set stand-in on ERROR-COMPOSE-001's adoption
    list (SI3) [M1];
  - the static `Path.ToOwned` and `OsString.ToOwned` from STD-PLATFORM-001's
    list [M2];
  - bsum's `WriteName` (NATIVE-TEXT-001) [M2];
  - the native-code-only `FileError` and `InputError` reports
    (FILE-ERROR-KIND-001) [M3, M5].
- **Created stand-ins:** none that outlive the sprint. M1's fork-child SIGPIPE
  reset and M2's per-target conversion glue are deleted by M4 and by M3–M5.
  Literal paths need no conversion call: path and argument parameters take
  `PathSource`/`OsTextSource` (SR38), so no literal target typing is needed.

## Exit and stop conditions

- **Landable boundaries:** after each of M1–M6. Each leaves one owner per
  mechanism.
  - ASYNC-WORKERS-001 may start after M3 lands, once its other predecessors
    have.
  - ASYNC-WINDOWS-001, ASYNC-LINUX-001 and STD-DATA-001 wait for M6.
- **W4.** A milestone that is not clear after two review rounds or twelve
  hours splits; finished milestones land.
- **Stop rules:**
  - If `posix_spawn` cannot express a required file action, attribute or
    directory change on the lane, stop M4 and record it. Never fall back to
    `fork` without a decision.
  - A behavior one target cannot provide becomes a typed failure and a
    decision-log entry (SB4), never a silent difference.
  - If a Buk C-ABI callback cannot be admitted as a signal or console handler,
    stop M4's Termination part and repair the callback owner (lane C). Never
    install a handler written outside Buk.
  - If a lane facility is missing (non-root user, ConPTY, IPv6 probe), stop
    the gates that need it. Never skip a Platform-tagged test.
  - If a startup emission (environment copy, descriptor reopen, argument
    transcoding, termination cell) fails a hostile verifier case, stop and
    repair the compiler owner.
  - If `IoErrorKind` lacks a kind the tables need, stop M1 (adding one later
    is breaking).
  - After two similar failures, trace the facts and change the hypothesis. A
    compiler gap is repaired at its owner, never shimmed in Std (plan §7.11).
- **`mirWork`.** A landing whose `mirWork` (strict numeric policy, three equal
  runs) exceeds 85% of `MaxMirWork` stops the sprint until the owner decides;
  the budget is never raised (plan §7.5, MW1).

## Documents and ledgers to update

- Std owners:
  - `std/platform-io.md`, every section: IO buffering, native text, paths and
    conversion, files, directories, process, environment, termination,
    console, terminal, sockets and deadlines, the error domain, the process
    contract, and the per-target preserved metadata and SB4 differences;
  - `std/foundation-api.md`: the Platform block, Std.IO.Buffered, Errors;
  - `std/package-architecture.md`: Std.Sys.Host, the Platform modules, and the
    migration-table rows closed;
  - `std/temporal.md`: socket `*Until` operations on `Deadline[SystemDomain]`.
- Development:
  - `development/testing-strategy.md`: ISO process, stream and signal tests;
    the ConPTY fixture; PermissionDenied on the non-root lane;
  - `development/decision-log.md`, proposed entries: the SI2 amendment
    (stateful standard streams); the SI3 amendment (owned inner reader); the
    SI4 message change; and the SB4 differences (Rename onto a directory,
    Copy metadata, Windows console UTF-8, environment changes by foreign code).
- Roadmap: header lines naming the owning milestone in NATIVE-TEXT-001,
  FILE-ERROR-KIND-001, STD-PLATFORM-001 and STD-SYS-001, if the cementing
  slice has not added them.
- Dogfood: `dogfood/bsum/README.md` (directories, error text, memory bound,
  grants) and `dogfood/bsum/PAIN-POINTS.md` (rows 5 and 7 closed).
- Status: `status/stdlib-capabilities.json`, `status/compiler-primitives.json`
  and `status/compiler-architecture.json`, as in the delta table.
