# CORE-NATIVE-HANDLE-001 — native destruction authority

This bounded repair implements [REC-5263-01](strategic-reconciliation-52634454.md#rec-5263-01--p1-native-close-functions-destroy-borrowed-handles).
Its base is `cedded6fe38743b1e8e1467fb02d587d692e605d`; publication requires the
matching reviewed stdlib-core receipt. It is a prerequisite repair, not one of
the five broad implementation outcomes in [the roadmap](../roadmap.md).

## Contract and owners

The existing Windows/Linux Std.Sys.Files CloseFile/CloseFind and
Std.Sys.Process CloseProcess functions now require unsafe Change. Their caller
grants final exclusive access to a successfully acquired token and must not use
or close it again, including when native release returns false. Failed acquisition
sentinels never enter Platform resource cleanup. These are low-level in-place
destructors, not safe borrowing operations or retryable finalizers.

Platform File, Directory and ChildProcess retain their ordinary safe consuming
Close/cleanup surface. That consuming boundary owns the sole final native call;
its cleanup body has exclusive field access. No additional wrapper, registry,
runtime liveness state or compiler owner was introduced. Unsafe Change expresses
the native invalidation obligation; Take at the Platform boundary retires the
source owner. Existing numeric debt is unchanged and not certified compliant.

Linux WaitProcess also reaps its child, so it now requires unsafe Change:
success invalidates the pid token; failure leaves it for retry/fallback cleanup.
Platform caches successful completion before further child operations and skips
subsequent Linux reaping. Windows WaitProcess still observes: completion does
not release its independent process handle, which cleanup closes exactly once.

The implementation uses the existing source unsafe/parameter-mode facts,
Binding admission and authenticated projection reconstruction. No language
semantics or independent HIR/MIR verifier was weakened. Ownership and FFI
contracts remain in [ownership](../../language/ownership.md),
[unsafe/FFI](../../language/unsafe-ffi.md) and [Platform IO](../../std/platform-io.md).

## Finite checks and evidence limits

- `FfiTests.native handle destruction requires final exclusive unsafe authority`
  reads both actual Sys target sources. Safe calls reject SEM240; Look cannot
  supply Change even inside unsafe (SEM122); final unsafe Change is admitted.
  Authenticated projected contracts retain both facts.
- `NativeExecutionTests.published native handle callers preserve unsafe exclusive authority`
  uses complete host bundles emitted by Service.build, including the production
  target overlays. Imported safe/Look calls reject and unsafe Change calls
  compile. Linux includes WaitProcess when this test runs on that target.
- `NativeIoTests.Windows file and directory owners release once on every controlled exit`
  uses real CreateFileW/FindFirstFileW/CloseHandle/FindClose interception. Normal,
  explicit consuming Close,
  typed-failure and Panic paths require `[O][E][D][F]`; failed file acquisition
  requires no markers and failed directory acquisition `[O][F]`. Release markers
  require successful native release. Duplicate invalid calls are not executed.
  The published consumer repeats these traces; File/Directory/ChildProcess
  duplicate Close and use-after-Close inputs reject SEM117 without execution.
- `NativeExecutionTests.Windows ChildProcess releases handles independently of wait completion`
  retains its published wait/failure/abandon checks and adds Panic exit 101 with
  exactly `[Q][P]`. Normal cases independently compare eight child creations,
  releases, wait counts and process handle count; Panic checks one real release
  marker and does not run the normal final-count oracle. A native drain timeout
  emits `[T]`, rejecting Panic as well as normal executions.

These native consumers use the existing compiler process and published bundles
after deleting entry source (and the process probe source where applicable).
Std dependency sources remain on disk. This is not fresh-process compiler/trust
qualification. Both target source variants are inspected and compiled. Separate
Linux execution below establishes only its named cases. File bytes, enumeration
counts, native close failure, broader Runtime and ordinary indexing/IO expansion
are not claimed by this repair.

Focused evidence before terminal settlement: `579f7827` passed the three retained
child cases; `9e1242a2` passed both Sys source/projection cases; `94eb7b7` passed
four child cases including Panic but rejected the new file fixture's incorrect
receiver ToOwned spelling; `462bbd93` passed all five corrected file/directory cases
and exposed missing target overlays in the expanded Sys importer fixture.
`6587b05d` identified the fixture's cross-drive manifest path; `54acc89f` passed
the production-bundle importer checks and all six file/directory cases (seven
tests, zero skips). The importer fixture now uses the existing complete build
route instead of constructing its own target data.
`24782a71a9db4463a6c3a73c5c90dd1e` passed all four ChildProcess cases,
zero skips, after making drain timeouts observable on the Panic path.
The initial unmatched filter (`49bb6fdc`) and F# fixture indentation build failure
are not passing evidence. All logs remain under ignored harness outputs.

Linux `e5b64bf7fc164c5d825ba173da254c16` passed five tests, zero skips: both Sys
source/metadata cases, production-bundle imported authority (including reaping
WaitProcess), Platform native execution, and Rift's file/directory corpus.
It ran in image `sha256:127b8c8043080d7ba32f01ec8c50c16d89a5586c1cb8562154e78ccebc405e31`.
This includes Linux object generation for the imported Sys calls and real
Platform/Rift execution, but not Windows-style Linux exact-release interception.
Host package lockfiles and authority were restored by the existing harness
afterward. Rift and Weave product locks record the changed Windows Std dependency
identities. The first terminal attempt stopped on unrelated ignored draft links;
the next passed all execution gates but could not issue a receipt because Weave's
lock refreshed during tests. The corrected candidate settles both product locks
before its fresh reviewed terminal run; neither failed attempt authorizes publication.

Independent review resolved the missing imported-Sys enforcement check by using
actual build-produced bundles. Source ergonomics retains only native unsafe
invalidation, exclusive final access and consuming resource cleanup; no new
production numeric literals or alternative owners were introduced. Existing
numeric debt and the entire-Std migration remain open. Terminal results and exact
tree identity belong to the ignored stdlib-core receipt, not this coverage text.

The next constituent is CORE-CONST-001 report
output protection, followed by its independent associated-initializer scope repair.
