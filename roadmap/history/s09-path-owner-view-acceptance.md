# S09 Path and OsString owner-view acceptance

S09 implements the bounded path-composition part of D04-D05 on base
`988672d61bbe91c6e85c176d8c4e507cfe52a6a0`. Its `stdlib-core` terminal
receipt governs publication. Review remains `deferred-combined`: the writer
applies and attests the Buk, Stdlib and F# source standards; no independent
review clearance is claimed.

## Implemented surface

`Path.FromText` constructs target-native terminated storage from valid
`StringView`: UTF-8 bytes on Linux and UTF-16 code units on Windows. It reports
embedded NUL and allocation failure as `PathFromTextError`, and performs no
separator, case, dot or symlink normalization. `Path.FromOsString` copies the
native representation exactly, preserving invalid POSIX UTF-8 and unpaired
Windows surrogates. `Path.AsView` and `OsString.AsView` borrow the owner's
existing terminated storage without allocation.

`File.OpenRead`, `Directory.Open`, `JoinEntry`, `Process.Command` and Rift now
compose through `PathView`. The redundant owning-only `File.OpenOwned` route is
deleted. There is one path owner, one native-string owner and no compatibility
API or alternate platform route.

## Executed evidence

| Contract | Evidence |
| --- | --- |
| Empty, ASCII and non-ASCII `FromText`; embedded-NUL and allocation failures; allocation-free `AsView`; real file open; source-deleted `.bki` consumer; rejected local owner-view escape | `Buk.Tests.NativeIoTests.owned paths construct losslessly and compose through borrowed file views`, Windows and Linux native |
| Exact Windows native owner copy and view, including an unpaired surrogate after source backing mutation; source-deleted consumer | `Buk.Tests.NativeIoTests.Windows startup owns native argument backing once across completion`, five Windows scenarios |
| Exact Linux native owner copy and view, including invalid UTF-8 bytes; source-deleted consumer | `Buk.Tests.NativeIoTests.POSIX startup preserves empty repeated and invalid UTF8 arguments`, Linux native |
| Structured child launch uses `OsString.ToOwned` → `Path.FromOsString` → `Path.AsView` for its executable and preserves hostile arguments | `Buk.Tests.NativeStdTests.Std Platform console writes through its authenticated Sys dependency`, Windows native |

The terminal `stdlib-core` S3 owns the full configured Windows suite, HIR/MIR/
LLVM verification, native smoke, formatting, truth and strict numeric policy.
The focused Linux container run supplies the target-native claims above.

## Limits

This slice does not implement native `PathView`/`OsStringView` text decoding,
lossy display, writable files, path normalization, fresh-process compiler
distribution, or new collection/resource semantics. `FromOsString` remains the
lossless route for native data that is not valid Unicode text. Owner-backed
views cannot outlive or survive invalidation of their owner.
