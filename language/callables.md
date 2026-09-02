# Buk Callables and Closures

Buk has three source callable kinds: `func`, `func change`, and `func take`.

```buk
func(i32): bool
func change(i32): bool fails ParseError
func take() suspends
type ChildWork[T,E] = scoped func take(): T fails E suspends;
```

A required `func` accepts only `func`; a required `func change` accepts `func` or
`func change`; a required `func take` accepts all three. Invocation of a `func take`
consumes the callable. Failure, effects, allocation, backing, execution, and
crossing are part of the callable contract and cannot be hidden by erasure.
Parameter disposition is independent and remains outside the callable type.
The unambiguous grouped form `take (func take(Event): Result) handler` takes a
one-shot callable without conflating outer Take with invocation kind.

Named functions coerce to matching no-capture callables. Closure syntax is:

```buk
|value| value + 1
[config] |item| Check(config, item)
[change state] |item| Update(change state, item)
[take owner] || Consume(take owner)
```

Invocation kind is inferred from use of the environment, independently of
capture mode: an owned capture read repeatedly may still satisfy `func`, while a
mutable capture requires `func change` and a consumed capture requires `func take`.

Capture inference is allowed for shared borrows whenever the compiler proves
the resulting callable and every lazy adapter containing it are bounded by the
borrowed value's current scope and cannot escape. Adapter-internal storage for a
bounded iterator chain is not durable storage, so ordinary filters remain terse:

```buk
let minimum = 100;
users.Iter()
    .Filter(|user| user.Score >= minimum)
    .Map(|user| user.Id);
```

Change or Take capture always requires an explicit list. Return, durable
storage, spawn, boxing/erasure, FFI retention, or any other unproven escape also
requires one. A capture-bearing value carries its backing and becomes
`MustDrop` when it owns a resource obligation.
Erasure is admitted only when every obligation-bearing capture has one
canonical Direct/noalloc/no-panic/no-trap cleanup. The compiler stores that
concrete,
statically verified environment-cleanup thunk beside the erased callable;
Box.Release invokes it before releasing backing. Projection and explain record
the cleanup contract; it is never guessed from the erased type.

Callable parameters are scoped and nonescaping unless the contract says
`escaping`. `CallableBox.Erase(take callable, in: storage)` is one target-typed
operation. Its expected `Box[erased ...]` type fixes invocation kind, execution,
failure, arguments/results, and the environment cleanup contract; insufficient
context diagnoses instead of overload-ranking. A one-shot callable never becomes
repeatable. Erasure fixes execution as Direct or Suspending; unresolved Selectable
erasure is rejected.

```buk
let callback: Box[erased func take(Event): Result suspends always] =
    CallableBox.Erase(take handler, in: storage);
```

Foreign function pointers are explicit and capture-free:

```buk
let callback: extern("c") unsafe func(
    Ptr[C.Void] context,
    C.Int value,
): C.Int = NativeCallback;
```

An ABI pointer never acquires closure capture, typed-failure, allocation, or
unwind behavior implicitly.

## Provider expressions

`expr` constructs a typed provider representation instead of executing a local
callable:

```buk
let rows = db.Table[User]()
    .Filter(expr [minAge] |user| user.Age >= minAge and user.Active)
    .Map(expr |user| UserRow { Id: user.Id, Name: user.Name })
    .Collect[List[_]](db, in: arena);
```

Provider expressions use the same typed names, types, captures, HKT, and
failure/storage contracts but are a distinct non-callable semantic type. Only
provider-approved pure operations are representable; unsupported local calls,
mutation, resource capture, or suspension diagnose. HIR preserves the typed
expression tree, provider identity, captures, and materialization destination.

An unsafe caller obligation is part of callable identity and survives indirect
and generic use. Raw ABI pointers are capture-free `extern("c") unsafe func`.
Treaty-proved synchronous non-retained callbacks adapt scoped closures through
monomorphized noalloc trampolines. Retained closures name stable storage and a
MustDrop Registration; any-thread captures use normal crossing facts.
Callback treaties also state once/many, reentrancy, and serialized/concurrent
invocation. Concurrent callbacks cannot use mutable unsynchronized captures and
must satisfy their Share/Sync contract.

`nonblocking`, `no_panic`, and `no_trap` are callable ceilings used by
synchronization and ownership-discharge boundaries. `no_panic` excludes the
controlled safe-language exit; `no_trap` excludes abrupt fatal termination.
They participate in satisfaction, inference, projection, and diagnostics;
ordinary Direct alone implies none of them.

A retained one-shot foreign callback materializes its concrete target,
environment fields, and static cleanup plan into the explicitly selected stable
storage before the retaining call returns. The public callable parameter remains
nonescaping; retention is an authenticated operation performed by the callee.
The materialized environment never points at the caller's temporary closure
object, and allocation failure returns the uncommitted callable owner when the
retaining API promises ownership return.
