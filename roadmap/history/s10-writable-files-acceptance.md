# S10 writable-file acceptance

S10 implements the bounded writable-file part of product task 2.2 on base
`132005ea190f1513e05d208a07c6e84f965fd81e`. Its `stdlib-core` terminal
receipt governs publication. Review remains `deferred-combined`: the writer
applies and attests the Buk, Stdlib and F# source standards; no independent
review clearance is claimed.

## Implemented surface

`File.OpenWrite(PathView)` creates or truncates a file. `File.OpenAppend`
creates a missing file or preserves an existing file and uses the operating
system's native append mode. `FileWriter.Write` implements the existing
`Std.IO.Writer` contract and reports the exact successful prefix, so existing
`WriteAll` and `Copy` retain ownership of looping, zero-progress rejection,
invalid-progress Panic and checked totals.

`FileWriter.Finish(take self)` flushes and then closes exactly once. Its typed
`FileFinishError` distinguishes flush, close, and combined flush-plus-close
failure. Fallback `Abandon` is cleanup only: it closes once and cannot claim
flush success. `FinishFileFailure` preserves a primary operation error and
attaches a simultaneous finalization error as `FileOperationError`.

The Sys owners use `WriteFile`/`FlushFileBuffers`/`CloseHandle` on Windows and
`write`/`fsync`/`close` on Linux. POSIX write and fsync retry `EINTR`; close is
never retried. Empty writes do not enter native code, platform-sized writes are
capped before narrowing, and native failure is checked before any byte count is
trusted. The existing three-argument POSIX `open` owner now supplies mode
`0666` whenever `O_CREAT` is present.

The compiler prerequisite in `MirBorrow` recognizes nested call results that
are consumed by a Look argument. This is the shared ownership check needed for
ordinary expressions such as comparing a `CopyFile(source.AsView(),
destination.AsView())` result; it does not weaken escape or retention rules.
The touched `Args.Get` and `OwnedArgs.Get` implementations also use expected
return types for `.None`/`.Some` instead of repeating `Option[OsStringView]`.

## Executed evidence

| Contract | Evidence |
| --- | --- |
| Binary file-to-file Copy with a three-byte caller buffer; exact count; short final chunk; create/truncate; native append preservation; empty-file copy; typed read-open and write-open failures | `Buk.Tests.NativeIoTests.S10 native FileWriter copies truncates appends finishes and composes failures` |
| Consuming Finish, fallback-safe single release, operation-primary composition and source-present/source-deleted parity | the same S10 native test plus the existing HIR/MIR MustDrop, consuming-argument and Writer-retention suites |
| Linux flush failure and simultaneous operation-plus-finish failure against `/dev/full` | the same S10 test under the focused Linux harness |
| Both admitted target source graphs remain source-valid after the API addition | `Buk.Tests.NativeIoTests.S03-S10 streaming sources qualify on both admitted targets` |

The terminal `stdlib-core` S3 owns the configured Windows suite, HIR/MIR/LLVM
verification, native smoke, formatting, truth and strict numeric policy. The
focused Linux container run supplies Linux native behavior and retained test
evidence.

## Limits

Finish means the operating system accepted the file-data flush and close; it
does not promise directory-entry durability, power-loss-proof filesystem
commit, remote-filesystem durability, or atomic replacement. POSIX append uses
`O_APPEND`; remote filesystems may not preserve local append guarantees. Copy
retains an already-written destination prefix if a later read, write, flush or
close fails. This slice adds no seek, metadata, rename, recursive copy,
asynchronous IO, hidden buffer, compatibility API or second Copy loop.
