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

Files split `OpenRead`, `OpenWrite`, and `OpenAppend`. A fallible writer
`Finish(take self)` consumes it and owns flush/commit failure; fallback cleanup
only abandons safely. If operation and finalization both fail, the operation
failure is primary and the finalization failure is attached structurally.

Platform resource duplication is a named `DuplicateHandle` operation with its
own effects and failure; resources never implement generic Clone.

    let executable = Path.FromText(executablePath, in: storage);
    let command = Process.Command(executable.AsView(), in: storage);
    use child = command.Spawn(in: storage);

Child process is a resource. Wait/kill/drain/capture/cleanup precedence is
documented and captured output names storage/writer.

Temporal semantics are owned by [temporal](temporal.md). Platform exposes only
explicit SystemClock/system-monotonic sources, `SystemTimeZones.Load`, and
`SystemTimeZone.Detect`; it never supplies ambient time or zone. Native OS
threads are owned by [native threading](native-threading.md). Deadlines use
monotonic time.

Platform owns safe socket/address handles and Direct operations. Runtime wraps
those handles in completion-owned Operation without duplicating socket policy.

CStr is a borrowed NUL-terminated C view; CString is its owned storage. Neither
is StringView, PathView, or OsString. `CString.ToOwned(value, in: storage)` rejects
embedded NUL and preserves backing; raw extraction stays inside a reasoned
boundary. `NativePathArg.Copy(path, in: storage)` is the distinct target-native
foreign-path owner; it preserves POSIX bytes or Windows code units and owns the
required terminator. Domain handles use static cleanup identity and split infallible
abandonment from meaningful fallible Finish/Close. Every call publishes
nonblocking, blocking, or conservative unknown.
