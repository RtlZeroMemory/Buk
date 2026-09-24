# Useful Core Alpha — Phase 5 closure

Phase 5 is complete for `x86_64-pc-windows-msvc` on the Windows native host.
The publication profile is `stdlib-core`; its ignored receipt is stored under
`.buk/receipts/stdlib-core/<tracked-content-digest>.json`.

## Delivered surface

### Language

The validated language surface is the union recorded by
[`language-capabilities.json`](../../status/language-capabilities.json): the native
syntax/query/HIR/MIR/LLVM spine; ordinary functions and control flow; products,
sums, patterns, generics and static interfaces; ownership passing modes; typed
failure, panic and trap; explicit allocation routing and captured storage;
automatic storage reclaim; lexical defer, `use`, MustDrop and fallible-Take
dispositions; and the complete Borrow Core.

Borrow Core includes deterministic place-sensitive NLL, two-phase `Change`,
backing and generation invalidation, exact boundary relations, body-relation
inference, typed reset/rewind/release events, `u8` and `usize`, compiler-owned
machine addresses, real address-backed `View`/`MutView` and
`Span`/`MutableSpan`, checked access, source-linked diagnostics, and stable
shared, exclusive lending, and owned consuming iteration. The canonical
`Independent`, `StableShared`, `SharedLend`, `ExclusiveLend`, and `Forwarded`
Iterator relation forms normalize to authenticated finite relation truth.

Phase 5 adds native canonical `[T; N]` syntax, identity, layout and checked
operations plus the collection/storage primitives used by the public Std
implementation. It adds no second parser, binder, relation solver, MIR,
backend, pointer model, or compatibility route.

### Projection and tooling

Projection Core provides independently identified declaration, relation,
generic-capsule, target and tooling sections; stable semantic keys rehydrated
to snapshot-local IDs; authenticated trust/hash/cohort validation; hostile
decode rejection; exact relation and associated-item round trips; private
generic dependency closure; lazy companion loading; deterministic query
cutoff; semantic API comparison; and compiler-service declaration, contract,
hover and definition lookup without dependency source. Native fixed-array
identity remains structural and target-neutral until ABI planning.

The executable acceptance compiles a consumer against an authenticated `.bki`
with the dependency source unavailable. There is no dependency-source fallback
and no alternate projection parser or binder.

### Std and Rift

- Ordinary public packages: `Std.Kernel`, `Std.Memory`, `Std.Platform`,
  `Std.Json`, and `Std.Testing`. `Std.Sys` is the authenticated internal native
  substrate and is not an application-facing API.
- Native fixed arrays, `Span`/`MutableSpan`, `List`, `SmallList`, `OwnedArray`,
  strings and builders, paths and OS strings, files/directories, processes,
  environment and arguments, JSON document/boolean helpers, testing support, and
  monotonic `Instant`/`Duration` behavior required by the alpha mission.
- Authenticated source-free package dependencies and public projection/tooling
  for the delivered declarations, generic and fixed-array structure, native
  target facts, hover/definition, API comparison, and executable compilation.
- Rift, built from repository-owned Buk source through only public package and
  Std surfaces, with file and directory comparison black-box coverage.

The exact exported declarations are owned by the package sources:
[`Std.Kernel`](../../lib/Std.Kernel/src/kernel.buk),
[`Std.Memory`](../../lib/Std.Memory/src/memory.buk),
[`Std.Platform`](../lib/Std.Platform/src/platform.buk),
[`Std.Json`](../../lib/Std.Json/src/json.buk), and
[`Std.Testing`](../../lib/Std.Testing/src/testing.buk). In particular, the alpha
surface includes `String`, `StringBuilder`, owned bytes and byte builders,
`StringMap`, `Path`/`PathView`, `OsString`/`OsStringView`, `CString`, arguments,
environment, files, directories, child processes, output sinks, `Instant`,
`MonotonicInstant`, `Duration`, JSON document/boolean helpers, and testing
assertions. The compiler-known fixed-array, List, SmallList, OwnedArray,
View/MutView and Span/MutableSpan families are public Foundation identities used
by these packages.

Collection payload ownership is native: successful insertion transfers the
payload; reservation failure preserves or discharges it according to the public
operation; return, typed failure, and panic paths reclaim residual resource and
nested storage owners exactly once.

## Phase 5R Normal-Buk reconciliation

Phase 5R migrated the validated product to the final source model without adding
application capability. `in: Allocator storage` is the one forwarded ownership
destination; ordinary and auxiliary Allocator values remain explicit, and
generic non-storage `using` remains distinct. Finite relation presentations,
sealed Iterator inference, and principal local generic application inference
lower to the existing exact semantic truth and project source-free through the
same `.bki` owner.

The one compiler service now supplies versioned check, allocation, borrow,
Iterator, ownership, failure, and test facts plus source-fingerprint-bound
canonical fixes. Std and Rift contain no allocator-specific `using Allocator`
source or compatibility route. Rift's observed friction was classified without
inventing syntax: nested Options remain algebraic construction; direct From
wrappers remain the later `@derive(From)` target; the Unit Ignore helper remains
under the admitted failure surface; byte comparison awaits a named Std
algorithm; and Directory/reparse flags remain independent Boolean domain facts.

## Product evidence

The focused clean Rift source-free build and black-box corpus completed in
5.829 seconds. The resulting Windows executable was 297,472 bytes. A warm
four-byte equal-file comparison, measured as 25 fresh captured processes after
five warmups, had a 4.900 ms median (4.818 ms minimum, 5.221 ms maximum).
These numbers are an environment baseline, not an optimization claim.

Environment: Microsoft Windows 10.0.26200, x64, AMD Ryzen 7 9800X3D,
.NET SDK 10.0.303, and LLD 21.1.8.

The Phase 5R focused source-free Rift/black-box run completed in 5.793 seconds.
The executable was 288,256 bytes. After five warmups, 25 fresh equal-file
processes had a 5.115 ms median (4.859 ms minimum; one 15.519 ms scheduler
outlier). Against the Phase-5 values above, compile time was unchanged within
measurement noise, size decreased, and median startup/compare time increased
4.4%, which is accepted for this source-only reconciliation. No new destination
lookup, allocation-forwarding runtime operation, or backend allocation path was
introduced.

Independent adversarial review covered correctness, ownership/resource
cleanup, projection/source-free consumption, phase acceptance, and first-party
Buk/Std ergonomics. Confirmed defects were fixed and targeted regressions were
added before the terminal profile.

## Validation identities

- Borrow Core: `borrow-core`, digest
  `f21819a44c039a04f99d8481a937066242a564b40b0cad89b56c296362e5369d`.
- Projection Core: `projection-core`, digest
  `cb7ab09687c30208de1404c16089f50139c538ed0260d7e8c197054ddd5f2dcd`.
- Std/Rift closure: `stdlib-core`; the final ignored receipt is
  `.buk/receipts/stdlib-core/<tracked-content-digest>.json` because the receipt
  filename is derived from the complete tracked closure, including this report.
- Normal-Buk reconciliation: `stdlib-core`; its final ignored Phase 5R receipt
  is the same tracked-content-digest form and is published with Issue #6.

## Retained friction and nonclaims

Direct checked Span indexing and path-prefix composition remain more verbose
than desired, so a small amount of private first-party helper ceremony remains.
This is language-ergonomics work, not a missing Phase 5 capability.

This closure makes no optimization, async/runtime, C ABI/FFI, SIMD,
concurrency, globalization, or post-alpha compatibility claim. The measurements
above are regression evidence, not an optimization claim. Phase 6 and later
roadmap work were not started.
