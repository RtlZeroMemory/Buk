# Standard Library Platform and IO

This document owns safe host capabilities, Direct IO composition, paths,
files, environment, processes, time, terminals, and network handles. Runtime
adapters are in [runtime-async.md](runtime-async.md).

Sys owns raw declarations. Platform exposes safe wrappers with exact effects,
allocation, ownership/cleanup, affinity, backing, blocking, and failure.
Unsupported behavior fails explicitly.

Reader/Writer are small composition interfaces over caller-owned buffers.
ReadExact, WriteAll, and Copy are shared algorithms without hidden scratch.
Buffered wrappers capture storage.

`Std.IO.Reader` supplies `Read(change self, change MutableSpan[u8] buffer): usize
fails Self.Error`. A successful count is at most the supplied capacity and names
the initialized prefix. Zero on a nonempty destination means EOF; a positive
short read is progress, not EOF. An empty destination may return zero without
establishing EOF. The operation borrows the destination only for the call; it
must not retain its backing or substitute unrelated storage for the destination.
These are Reader contract requirements; Change alone does not prove descriptor
equality or validate the implementation's reported byte contents.
On typed failure, some destination bytes may already have changed; failure does
not roll back that prefix or the reader position.

`Std.IO.ReadUpTo(change input, change buffer)` repeatedly reads until the supplied
buffer is full or a nonempty read returns zero. An empty buffer makes no Read
calls. It returns the total written count and propagates the exact associated
reader error; a reported count beyond remaining capacity is an invariant Panic.
It preserves the caller's view descriptor and adds no allocation, captured storage
or scratch buffer. Reader currently has no transitive `noalloc` ceiling: the
reader implementation retains its own declared effects and allocation behavior.
ReadUpTo returns early EOF as a count.

`Std.IO.ReadExact(change input, change buffer)` returns Unit only after filling
that entire destination. It reuses ReadUpTo and fails with
`ReadExactError[R.Error]`: `Reader(error)` owns the original reader error, while
`UnexpectedEof(count)` reports the initialized prefix written by this invocation.
The wrapper preserves the payload's Copy, MoveOnly or MustDrop obligations; it
adds no implicit cleanup policy. Reader(error) does not additionally report the
cumulative count, since a failing Reader does not supply one. Failure preserves
partial writes and reader advancement rather than rolling them back. Empty
buffers succeed without calling Read. Oversized reported reads retain the same
invariant Panic. ReadExact adds no scratch allocation or captured storage; its
execution retains the Reader effects and the shared algorithm's invariant Panic.

`Std.IO.Writer` supplies `Write(change self, Span[u8] bytes): usize fails
Self.Error`. Success reports the accepted prefix, at most `bytes.Count()`.
Positive short writes are progress. Zero for nonempty input is no progress.
The offered backing is borrowed only for the call and cannot be retained in
the receiver, a result or a failure payload. Failure may follow observable
output and does not provide a known transferred-byte count or roll it back.

`Std.IO.WriteAll(change output, bytes)` drains successive suffixes until every
byte is accepted. Empty input succeeds without a Writer call. A nonempty zero
write fails with `WriteAllError[W.Error].NoProgress`; a writer failure becomes
`Writer(error)`, owning the original error. An overcount is an invariant Panic
before advancing the suffix. Error transport preserves Copy, MoveOnly and
MustDrop obligations without adding a cleanup policy.

`Std.IO.Copy(change input, change output, change buffer)` requires a nonempty
caller-owned buffer. It fails with `CopyError[R.Error, W.Error].InvalidBuffer`
before any IO when the buffer is empty. Each positive read is drained through
WriteAll before the next read; zero means EOF. Success returns the checked
total number of copied bytes. Reader and Writer failures become side-specific
`Reader(error)` and `Writer(error)` cases owning their original payloads;
`NoProgress` identifies a nonempty zero write. Overcounts and total overflow
are invariant Panics. On failure, the input, buffer and output retain whatever
progress already occurred; no cumulative count is fabricated. Only the reported
initialized prefix is offered to the writer.

WriteAll and Copy add no allocation, owned storage or hidden scratch. Their
effects include the invoked implementations' effects and invariant Panic;
neither interface imposes a transitive no-allocation ceiling. Copy preserves
the caller's buffer descriptor. It does not flush or finalize an output owner.

`Std.Platform.Output` explicitly conforms to Writer with `ConsoleError`.
Its existing Unit-returning text `Write` and byte `WriteBytes` remain nominal
members. The Writer implementation uses WriteBytes and reports the entire
count only after success. Both Sys.Console target routes continue until all
bytes are written, reject invalid progress, and report native failure without
inventing a partial count. Windows text conversion stays separate from binary
output. The bounded implementation and evidence are recorded in
[S03 streaming IO acceptance](../roadmap/history/s03-streaming-io-acceptance.md).

`Std.Platform.Input.Standard` is the explicit standard-input value (decisions
SI1 and SI2): a stateless selector over the process's borrowed input handle,
named at each use rather than reached as an ambient global. It conforms to
Reader with `InputError { Unavailable, Native(i32) }`. `Read` returns raw bytes
through `Std.Sys.Console.ReadStandardInput`: Windows `ReadFile` on the standard
input handle, POSIX `read` on descriptor 0 retried on `EINTR`. Zero on a
nonempty buffer is end of input; the writer closing a Windows pipe
(`ERROR_BROKEN_PIPE`) is end of input too. `Unavailable` reports that the process
has no readable standard input (Windows `ERROR_INVALID_HANDLE`, including an
absent handle, or `ERROR_ACCESS_DENIED` for a handle not open for reading;
POSIX `EBADF`); any other failure carries its native code. On POSIX a closed
descriptor 0 is reused by the next file the process opens, which then reads as
standard input; reopening closed standard descriptors at startup belongs to
[STD-PLATFORM-001](../roadmap/slices/STD-PLATFORM-001.md). A read
after end of input reads the handle again. Windows console input arrives in the
console's input code page, since the byte route performs no conversion.
Terminal modes and raw keyboard input are Terminal concerns.

`Std.IO.Buffered` holds buffered readers and writers that own allocated
storage; `Std.IO` itself depends on nothing (decision SI5). Its `LineReader`
yields byte lines from any Reader (decision SI3b):

    var lines = LineReader.Create(4096, in: storage);
    let line = lines.ReadLine(change input);

`Create(capacity, in storage)` allocates the buffer once; `ReadLine(change
self, change input: R): Option[Span[u8]] fails LineError[R.Error]` never
allocates. A line ends at a line feed; a carriage return directly before it
belongs to the terminator, any other carriage return is content, and a final
unterminated line is a line. The yielded span excludes the terminator, borrows
the reader until the next call and is raw bytes with no UTF-8 claim; text lines
wait for checked UTF-8 admission ([UNICODE-001](../roadmap/slices/UNICODE-001.md)).
The capacity is the longest line including its terminator, so a CR LF line needs
one byte more than the same line ending in LF, and a final unterminated line fits
when its content fits. An overlong line fails `TooLong`, its bytes are discarded
and the next call resumes after its line feed. `Reader(error)` keeps the buffered
bytes; the next call reads the input again. End of input also ends an overlong
line, so bytes read after `None` start a new line. The buffered remainder
belongs to one input, so every call on a reader passes the same input.
LineReader is not an Iterator: a call after `None` or `Reader(error)` reads the
input again, and a call after `TooLong` continues after the discarded line.
The fixed capacity is the current bounded stage, not the final contract: the
target LineReader grows its buffer to the longest line and has no `TooLong`
(its failure set gains allocation failure instead), so code should not depend
on `TooLong`.
Today a loop that recovers from a failure with a value `catch` keeps the line's
loan across the next iteration ([LOOP-CATCH-LOAN-001](../roadmap/slices/LOOP-CATCH-LOAN-001.md));
read each line in a helper function until that lands.

    let path = Path.FromText(configPath, in: storage);
    use file = File.OpenRead(path.AsView());
    let count = file.Read(change buffer);

Non-owning consumers accept PathView/OsStringView. Owner AsView performs no
allocation or normalization and retains the owner's lifetime/invalidation
contract. Retire OpenOwned when the view composition has identical semantics.

Convenience materializers name in:. Directory enumeration may stream; a list
names storage. Fallible flush/commit is consuming; fallback cleanup is
infallible.

Path/OsString preserve platform-native round trip; bytes/code units are not
interchange ABI. Display and serialization policies are explicit. CString/CStr
serve C boundaries; bounded scratch may create nonescaping temporary forms.
Owned path, native-string, argument-snapshot, CString, and NativePathArg buffers
use automatic StorageReclaim; they are not semantic resources merely because
their backing must be released.

POSIX native strings/paths preserve arbitrary non-NUL bytes, including invalid
UTF-8. Windows preserves every UTF-16 sequence, including unpaired surrogates,
through reversible WTF-8-compatible storage or equivalent exact encoding.
Neither representation can leak as valid StringView. There is no universal
native AsBytes ABI.

PathView/OsStringView.ToText returns a backed StringView only when native data
is valid UTF-8, otherwise NativeTextError. Lossy display is separately named,
materializes/writes explicitly, and can never reopen, compare, hash, or
serialize a path. Construction performs no Unicode/case/separator/dot/symlink
normalization. File/process APIs continue to accept semantic Path/OsString.

Console/Terminal separate streams, size, raw mode, events, colors, and display
width. `Terminal.WidthProfile()` returns the explicit DisplayWidthProfile used
by `Display.Width`; no universal ANSI/UTF-8/fixed-width assumption exists.

Environment and arguments preserve native strings. Owned snapshots name
storage. Process construction uses structured argv and never shell-parses
unless an explicit shell API is chosen:

`Args.Current()` returns a borrowed native-string view owned by startup;
`Args.Get(index)` returns Option[OsStringView]; `Args.ToOwned(in: storage)`
copies the snapshot. `Path.FromOsString` preserves the native representation,
and `PathView.ToOwned` detaches it. `Path.FromText(text, in: storage)` encodes
valid Unicode text to the target-native representation and fails with
`PathFromTextError.Allocation` or `EmbeddedNul`. Supported targets admit
StringView's valid UTF-8 as native bytes or UTF-16, but native path boundaries
cannot represent an embedded NUL.
It cannot represent arbitrary native bytes, for which FromOsString remains the
lossless route.

The executable initializes argument backing before `Main`. Windows acquires one
`CommandLineToArgvW` vector and releases it after normal return or controlled
Panic; acquisition failure exits with status 102 before `Main`. Linux borrows
the entry `argc`/`argv` bytes. Native argument spans include their terminating
NUL, while public code-unit counts exclude it. Empty arguments, arbitrary POSIX
bytes and unpaired Windows UTF-16 units retain their native representation.

`Args.Current()` needs no allocator, failure handler or `use`. Its returned
views outlive the local `Args` value. `OwnedArgs` is an ordinary storage owner:
`ToOwned(in: storage)` copies units and ranges, and views from that snapshot
borrow its storage rather than the executable's backing. They cannot escape
their local snapshot. These implementation boundaries and measured target
evidence are recorded in [CORE-PROCESS-001](../roadmap/history/core-process-001.md).

Files split `OpenRead`, `OpenWrite`, and `OpenAppend`. A fallible writer
`Finish(take self)` consumes it and owns flush/commit failure; fallback cleanup
only abandons safely. If operation and finalization both fail, the operation
failure is primary and the finalization failure is attached structurally by
`FinishFileFailure`. `OpenWrite` creates or truncates, while `OpenAppend`
creates or preserves and uses native append mode. `FileWriter.Write` delegates
progress semantics to the existing `Writer`/`WriteAll`/`Copy` contracts.
Finish reports flush, close, or both; it does not claim directory-entry,
power-loss or remote-filesystem durability. The implemented boundary and
evidence are recorded in [S10 writable-file acceptance](../roadmap/history/s10-writable-files-acceptance.md).

Platform resource duplication is a named `DuplicateHandle` operation with its
own effects and failure; resources never implement generic Clone.

    let executable = Path.FromText(executablePath, in: storage);
    let command = Process.Command(executable.AsView(), in: storage);
    use child = command.Spawn(in: storage);

Child process is a resource. Wait/kill/drain/capture/cleanup precedence is
documented and captured output names storage/writer.

File, Directory and ChildProcess cleanup consumes the exact Platform owner.
The Sys CloseFile/CloseFind/CloseProcess boundary is an unsafe in-place
destructor requiring Change and final exclusive access to a successfully
acquired native token. The caller must never reuse that token after the call,
even if release reports failure. Acquisition sentinels are not live owners.
Linux Sys WaitProcess also requires unsafe Change: success reaps the child and
invalidates its token, while failure leaves it available for retry or cleanup.
Platform caches completion and never reaps again. Windows waiting does not
release the process handle; final cleanup still closes it after cached Wait.
See [native destruction authority](../roadmap/history/core-native-handle-001.md) for
the bounded implementation and evidence.

Temporal semantics are owned by [temporal](temporal.md). Platform exposes only
explicit SystemClock/system-monotonic sources, `SystemTimeZones.Load`, and
`SystemTimeZone.Detect`; it never supplies ambient time or zone. Native OS
threads are owned by [native threading](native-threading.md). Deadlines use
monotonic time.

Platform owns safe socket/address handles and Direct operations. Runtime wraps
those handles in paved suspending calls or owned split-phase Operations without
duplicating socket policy. [Runtime machinery](runtime-machinery.md) fixes
readiness/claim versus native completion, exact event retirement, explicit file
provider selection and cancellation lifetime. An asynchronous completion API
may have Blocking/unknown submission; the selected provider must isolate that
through an explicitly provisioned executor or pump. No task worker receives a
silent blocking fallback.

CStr is a borrowed NUL-terminated C view; CString is its owned storage. Neither
is StringView, PathView, or OsString. `CString.ToOwned(value, in: storage)` rejects
embedded NUL and preserves backing; raw extraction stays inside a reasoned
boundary. `NativePathArg.Copy(path, in: storage)` is the distinct target-native
foreign-path owner; it preserves POSIX bytes or Windows code units and owns the
required terminator. Domain handles use static cleanup identity and split infallible
abandonment from meaningful fallible Finish/Close. Every call publishes
nonblocking, blocking, or conservative unknown.
