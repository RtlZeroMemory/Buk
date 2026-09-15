# Buk FFI Treaties

This document owns evidence-backed semantic adaptation from exact Raw C
bindings to safe Buk APIs. Smart FFI never guesses.

## Evidence and admission

A treaty may state nullability, ownership, consumption, retention,
borrowed-return backing/invalidators, out initialization, buffer/length
relations, error conventions, errno/GetLastError use, blocking, affinity,
callback retention/thread behavior, foreign allocator/free pairing, fallback
cleanup, and semantic finalization.

Each asserted fact retains evidence value, kind, source anchor, author/package
authority, applicability, and stable identity. Evidence may be Clang types,
recognized annotations, exact declaration shape, an explicit package treaty,
an audited wrapper assertion, or a compiler-known target fact. Naming
conventions create suggestions, never facts.

Automated wrappers consume a versioned declarative treaty schema, not scripts.
It covers symbol/target identity, nullability, ownership and fallible-Take
disposition on every outcome, consumption, out initialization, buffer/length
relations, borrowed backing/invalidators in the public relation algebra,
retention owner, cleanup/free pairing, immediate error capture, blocking,
native-thread affinity, callback cardinality/concurrency/reentrancy,
unregister/quiescence, Panic containment, evidence anchors, and assertion
authority. Manual exact C interop, CAbiSafe/classification, header export, and
Raw bindgen precede treaty parsing/verifying and generated safe wrappers;
advanced retained callbacks follow. Missing protocol truth leaves Raw available
and blocks Smart generation.

```text
Raw binding: generated
Safe wrapper: blocked
Missing treaty fact: ownership of returned pointer
Suggestion: declaration shape resembles an owned return
```

Any required fact blocks generation when missing: nullability, ownership,
retention, cleanup, initialization, buffer/length relation, invalidation, error,
blocking, affinity, foreign allocator pairing, or callback lifetime/thread/
concurrency/containment truth. Raw remains available.

`result-pointer-provenance` is the finite treaty fact for a readable raw
pointer result derived from an existing readable pointer parameter. It names
that backing parameter and a `usize`/`C.Size` length parameter. Verification
transports the backing argument's existing compiler-private provenance and
bounds it by both extents; it never originates lineage, ownership, retention,
initialization, or change access. Mutable returned-pointer transport remains
Raw until its distinct access relation is admitted.

```json
{"kind":"result-pointer-provenance","backing":0,"length":1,"evidence":{"kind":"treaty","anchor":"native.slice","authority":"audit","identity":"sha256:..."}}
```

## Failure and lifecycle

C status, sentinel, null, out, errno, and GetLastError conventions map to normal
Buk `fails E`. A treaty defines success, output initialization/non-nullness,
ownership on every outcome, and error mapping. Foreign call plus immediately
required error-source capture is one ordered boundary operation: cleanup,
allocation, instrumentation, helpers, callbacks, or another foreign call cannot
intervene.

Foreign ownership is more than `owned(free = X)`. A lifecycle treaty states
transfer on every outcome, an optional Direct/infallible/noalloc/panic-free/
trap-free abandonment cleanup, and a distinct meaningful/fallible consuming
finalizer.
If close may fail while ownership remains unresolved, Smart FFI does not invent
`@cleanup`; it requires a custom lifecycle. Safe APIs prefer domain owners such
as Database, Window, Device, Decoder, Context, and Socket. A generic FfiHandle
substrate is advanced/internal and has static cleanup identity.

```buk
@must_drop
export opaque Database
{
    export func Open(path: PathView): Database fails SqliteError { ... }

    @cleanup
    func Release(take self)
    {
        unsafe "the treaty proves database_destroy infallibly abandons this owner"
        {
            Raw.database_destroy(self.Raw());
        }
    }
}
```

## Borrowing and retention

A retained pointer is an ordinary Buk loan tied to a typed registration or
operation owner. The normal solver rejects reset, rewind, mutation, transfer,
cleanup, or backing release while retention remains live:

```buk
use registration = device.Register(buffer);
arena.Reset(); // rejected: registration retains arena-backed buffer
```

Borrowed returns project backing. If `context.Error()` returns CStr until the
next context mutation, it carries `backing(message) = context` and that
mutation as an invalidator. There are no lifetime glyphs or FFI lifetime
runtime.

StringView, CStr, CString, PathView, Path, and OsString remain distinct. Normal
C-string conversion rejects embedded NUL, names storage such as
`CString.ToOwned(text, in: scratch)`, and keeps raw extraction inside the boundary.
A retained C string also retains that storage. CString.ToOwned is the one text
conversion: it rejects embedded NUL and creates exactly one terminator.
Path/OsString use `NativePathArg.Copy(path, in: storage)`, the separately named
target-native foreign-path adapter that preserves POSIX bytes or the required
Windows representation and owns any terminator. Raw pointer extraction remains
unsafe inside the treaty; paths never pass through StringView implicitly.

## Callbacks and completion

A synchronous non-retained treaty may expose a scoped closure when it proves
completion before return, no retention/context escape, thread policy,
reentrancy, invocation cardinality/concurrency, and containment. A
monomorphized C trampoline uses stack/scoped context with no heap, erased dispatch,
or manual trampoline.

```buk
let threshold = 20;
library.Visit(items, |item| item.Score >= threshold);
```

A retained callback names stable storage and returns a MoveOnly MustDrop
Registration owning its foreign handle, trampoline context, captures, and
loans. Cleanup requires honestly infallible unregister.

```buk
use registration = watcher.OnEvent(
    [take state] |event| { state.Handle(event); },
    in: system,
);
```

Thread policy is registering context, any foreign thread, or named affinity.
Invocation is once/many, nonreentrant/reentrant, and serialized/concurrent.
Any-thread capture uses normal crossing; concurrent invocation rejects mutable
unsynchronized captures and requires the applicable Share/Sync contract.

Exceptional control never crosses C. Typed failure requires explicit C
status/output mapping. Callback cancellation is rejected unless the foreign
protocol defines it. Panic requires a named surviving containment domain and
mapped return. Trap never resumes the C caller: it terminates the declared
callback/process domain. Missing policy blocks wrapper generation; no foreign
unwind is attempted.

A one-shot completion callback maps to `Operation[T]` and
`ExternalCompleter[T]`, not Registration, Future, or Task:

```buk
let operation = device.Read(buffer);
let count = await operation;
```

Loans live until terminal completion or cancellation drain; cancellation
request alone releases nothing.

## Blocking and explain

Foreign calls are Direct for suspension but independently `nonblocking`,
`blocking`, or `unknown`. Unknown is conservative. A policy that forbids worker
blocking requires explicit BlockingExecutor use.

Debug checks may detect nonnull/uninitialized outputs, leaks, double free,
free-after-detach, callback-after-unregister, wrong-thread entry, retained
backing invalidation, and affine misuse. They name symbol, wrapper, fact, and
evidence and never replace static correctness.

`buk explain ffi <symbol-or-wrapper>` reports symbol, logical native dependency,
resolved target LinkPlan input,
convention,
parameter/return ABI, nullability, ownership, retention, errors, cleanup,
blocking, affinity, callback policy, wrapper, unsafe categories, and evidence.

Foreign handles and callback contexts derive Send/Share/ThreadLocal only from
the treaty's ownership, cleanup affinity, invocation thread, and concurrency
facts. Any-thread callbacks require compatible captured context; raw pointer
representation proves no crossing. Retained foreign loans remain live across
synchronization and end only at authenticated release/terminal drain.
