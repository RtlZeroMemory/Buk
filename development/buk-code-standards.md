# Buk Source Code Standards

This document owns how repository-authored Buk is written: Std, Runtime,
first-party packages, dogfood, examples, tests, generated Buk, and later
self-hosted components. Language topic documents own what Buk *means*; this
document owns the paved, ergonomic way Buk's own code uses those semantics.
Compiler-host F# follows [F# compiler standards](fsharp-code-standards.md).
Std source and APIs also follow [Buk Stdlib code standards](buk-stdlib-code-standards.md),
including semantic named constants for numeric literals other than 0, 1 and 2
(decision D5). Every slice
reviewer applies both source standards; the harness records exact acknowledgements.

The governing rule is:

> **Expose semantic intent, authority, cost, and ownership. Do not expose
> compiler ceremony when an ordinary Buk construct already expresses the
> meaning.**

Repeated ceremony is a design smell. If source repeatedly writes forwarding
`catch`, explicit relation facts, `Operation` wrappers, cloning, erasure,
allocator plumbing, or resource machinery only to satisfy an implementation
shape, reviewers must first ask whether the API, inference, or abstraction is
wrong. Do not normalize avoidable ceremony into Std style.

Canonical semantics remain owned by the [language constitution](../language/constitution.md),
[failure](../language/failure.md), [ownership](../language/ownership.md),
[borrowing](../language/borrowing.md), [memory](../language/memory-allocation.md),
[arrays](../language/arrays.md),
[effects/capabilities](../language/effects-capabilities.md),
[async execution](../language/async-execution.md),
[concurrency](../language/concurrency.md), [iteration](../language/iteration.md),
[generics/interfaces](../language/generics-interfaces.md),
[callables](../language/callables.md), [control/patterns](../language/control-patterns.md),
[unsafe/FFI](../language/unsafe-ffi.md), and
[metaprogramming](../language/metaprogramming.md). This standard may choose a
preferred composition but cannot weaken those owners.

## Specification alignment and compiler prerequisites

Apply [specification alignment and strategic fixes](agent-workflow.md#specification-alignment-and-strategic-fixes).
Resolve material semantic ambiguity from canonical owners or an explicit decision
before dependent implementation; current compiler behavior is not automatically
the intended language. Derive acceptance from the spec, including negative cases.

When valid ordinary Buk exposes a compiler gap, repair its shared semantic or
phase owner. Do not cement a workaround in Std source, introduce a shim or
compiler-recognized algorithm, or weaken authority/cleanup to obtain a green test.
Retained low-level mechanisms require a real semantic/platform need. Every
reviewer checks this within its surface and records sources and justification.

## 1. Paved road before power road

First-party APIs provide the simplest semantic operation as the normal surface.
Expose a more explicit lower-level form only when it gives the caller a real
additional capability.

Examples:

```text
Read(...) / Receive(...) / Run(...)
    ordinary operation; may suspend; returns the semantic result directly.

BeginRead(...) / BeginReceive(...) / Submit(...)
    intentionally split-phase; returns ownership of already-started work.

Find(...)
    Option[T] when absence is normal.

Open(...)
    resource acquisition; use at the owning scope.

Finish/Commit/Stop(...)
    meaningful consuming finalization.
```

Do not make every caller pay for an advanced feature merely because an
implementation uses it internally. Low-level primitives may be explicit; paved
Std wrappers should collapse them into ordinary Buk semantics where no power is
lost.

## 2. Choose the construct by meaning

### Failure and outcomes

| Meaning | Paved construct |
| --- | --- |
| expected absence | `Option[T]` |
| business/domain outcome | enum/union/struct data |
| recoverable control failure | `T fails E` |
| stored, queued, batched, or delayed outcome | `Result[T,E]` |
| recover/translate/change policy | `catch` |
| control failure -> data | `attempt` |
| Result data -> control failure | `try` |
| safe-language invariant failure | Panic |
| fatal unsafe/runtime invariant | Trap |
| structured stop | cancellation |
| time policy | `Deadline` / explicit timeout outcome |

### Execution and concurrency

| Meaning | Paved construct |
| --- | --- |
| ordinary possibly-suspending call | normal function + explicit `await` at the call |
| concurrent bounded computation | `Scope` + `Child` |
| stream/sequence | the one `Iterator`; `for` or `await for` |
| long-lived owned work | `Supervisor` / `ServiceHandle` |
| started one-shot split completion | `Operation[T]` |
| one-shot foreign/runtime producer authority | `ExternalCompleter[T]` |
| message ownership transfer | bounded `Channel` |
| synchronization wait | direct Mutex/Semaphore/Signal API |
| race already-started operations | `Select` + `DrainSet` |

### Ownership and storage

| Meaning | Paved construct |
| --- | --- |
| observe | Look / unmarked ordinary argument |
| mutate without transfer | `change` |
| transfer ownership | `take` |
| independent duplicate of owned data | `Clone` |
| detach a view/borrow into ownership | `ToOwned` |
| another claim to the same shared object | `Retain` |
| new owned materialization | `in storage: Allocator` |
| write into caller-owned destination | `into:` |
| exact compile-time-length inline storage | `[T; N]` |
| bounded runtime-count inline storage | `SmallList[T,N]` |
| exact runtime-length owned storage | `OwnedArray[T]` |
| growable contiguous owned storage | `List[T]` |
| borrowed contiguous access | `Span[T]` / `MutableSpan[T]` |
| grouped lifetime | `Arena` |
| bounded nonescaping temporary work | `scratch CAP as storage { ... }` |
| semantic resource obligation | `use` / transfer / explicit consume |
| backing reclamation only | compiler-owned `StorageReclaim`; no `use` ceremony |

### Abstraction

| Need | Paved construct |
| --- | --- |
| static interface abstraction | named generic + nominal constraint |
| hide concrete static result type | `opaque Interface` |
| runtime dispatch | `erased Interface` |
| owned storage for erased value | explicit `Box[erased ...]` |
| constructor-level abstraction | HKT only when ordinary generics cannot express it |
| multiple ownership | `Shared[T]` only when identity sharing is real |
| synchronized shared mutation | synchronization around the payload; `Shared` alone never implies it |

## 3. Failure code must remain semantic and terse

### 3.1 Propagate the same failure domain without syntax

If a callee's failure is already the caller's failure, call it normally.
Do not write a forwarding catch.

Preferred:

```buk
func Decode(bytes: Span[u8]): Model fails DecodeError
{
    let header = ReadHeader(bytes);
    let body = ReadBody(bytes, header);
    return Build(header, body);
}
```

Rejected style:

```buk
let header = ReadHeader(bytes) catch
{
    error => fail error,
};
```

A `catch` that only forwards the same error is presumptively a review finding.

### 3.2 Create error types at failure-domain boundaries, not per function

A new `FooError` is justified when the API introduces a real failure domain,
callers make meaningful decisions among its cases, implementation failures need
redaction/translation, or domain context is required.

Do not create wrapper errors merely because a helper has a different name.
Expose an existing `AllocError`, `Utf8Error`, or subsystem error directly when
that is the honest contract.

Libraries prefer small reusable failure domains. Applications may aggregate at
real orchestration boundaries, but one giant universal `AppError` used
throughout the program is usually the static equivalent of an exception base
class and should be challenged.

### 3.3 Use direct `From` to remove repeated obvious conversion, not to build a graph

One visible direct pure/noalloc/infallible `From[E1]` may make propagation terse
inside a coherent layering boundary. Do not create conversion chains or a web
of broad conversions merely to make every error reach one root type.

An important boundary may deliberately use explicit `catch` as documentation
when the policy or domain changes.

### 3.4 Catch means policy changed

Use `catch` for recovery, translation, enrichment, or consumption of the
failure edge.

Good:

```buk
let config = LoadConfig(path) catch
{
    .NotFound => Config.Default(),
    error => fail error,
};
```

Good boundary translation:

```buk
let input = Json.Deserialize[CreateUser](request.BodyText(), in: storage) catch
{
    error =>
    {
        BadRequestJson(change response, error);
        return;
    },
};
```

If a subsystem implementation is covered in `catch { error => fail .X(error) }`,
review the error-domain design before accepting the code.

### 3.5 Result is data, not the default function-failure wrapper

Use `Result[T,E]` when an outcome must be stored, queued, batched, selected,
retried as data, or delivered by a completion protocol. Do not wrap every
fallible function in Result.

Use `attempt` when failure must temporarily become data for policy, and `try`
only where Result data deliberately re-enters typed failure control.

### 3.6 Option and domain outcomes prevent error inflation

Routine absence is usually `Option`. Validation, conflict, rejection,
not-found-at-a-business-boundary, accepted-for-processing, and similar expected
results often belong in explicit domain data rather than `fails`.

The same underlying condition may legitimately change representation when
responsibility changes. For example, a provider outage may be a typed failure
before durable handoff and a `RetryLater` work outcome after an outbox owns the
retry. Model meaning, not the origin exception category.

### 3.7 Public failure is explicit; private inference is allowed

Exported, bodyless, interface, foreign, trusted, and unsafe boundaries state the
stable concrete failure type. A private body-bearing helper may use bare
`fails` only when the language can infer one stable concrete type. Do not expose
implementation-inferred public failure identity.

### 3.8 Keep Panic, Trap, cancellation, and time out of ordinary error unions

Do not catch or translate Panic into typed business failure. Do not model Trap
as a recoverable result. Cancellation is structured control and is not a
`CancelledError`. Deadlines/timeouts are explicit policy outcomes unless the
particular domain deliberately chooses otherwise.

Application diagnostic context belongs at an explicit owned `FaultContext` or
reporting boundary; propagation itself does not allocate stack/context objects.

## 4. Colorless async must stay colorless

### 4.1 Ordinary suspending APIs return the semantic result directly

Preferred:

```buk
let user = await repository.Find(id, in: storage);
let count = await socket.Read(change buffer);
use permit = await semaphore.Acquire();
```

A normal API must not expose `Task`, `Future`, `Poll`, or an `Operation` wrapper
merely because its implementation suspends. Execution is an orthogonal semantic
fact; body-bearing code relies on inference and callers mark possible suspension
with `await`.

### 4.2 `Operation[T]` is not Buk's async return wrapper

`Operation[T]` exists only when an **already-started one-shot activity must be a
first-class owned value between initiation and terminal completion**.

Legitimate uses include:

- start IO now and await later;
- race already-started operations with `Select`;
- request cancellation and retain responsibility until terminal drain;
- transfer pending responsibility to authenticated containment;
- bridge a foreign/runtime one-shot callback with `ExternalCompleter`.

If code routinely does:

```buk
let operation = Foo();
let value = await operation;
```

without using first-class pending ownership between the two lines, the API
should normally expose `await Foo()` instead.

### 4.3 Use explicit split-phase naming

When a subsystem genuinely supports both forms, prefer a naming distinction
such as:

```text
Read / BeginRead
Receive / BeginReceive
Run / Submit
```

The ordinary form may be implemented internally as Begin + await + result/failure
adaptation. `Begin*`/`Submit` means initiation is Direct and ownership of real
pending work is returned.

Do not automatically convert arbitrary suspending functions into Operation.
Concurrent arbitrary computation belongs in `Scope.Spawn`, not a compiler
`begin Foo()` Future factory.

### 4.4 Do not build a Future ecosystem around Operation

No general-purpose Promise constructor, user Awaitable protocol, Poll protocol,
or `Map`/`Then`/`FlatMap`/`WhenAll` continuation algebra should become the paved
Operation surface. Compose ordinary suspending calls with ordinary Buk control
flow. Use Scope for concurrent computation, Iterator for streams, Select for
operation races, and domain-specific deadline APIs for timeout policy.

### 4.5 Every Operation has real ownership obligations

Operation is MoveOnly/MustDrop. A producer must establish:

- exactly one terminal consumer/completer protocol;
- result disposition/discharge for an unobserved `T`;
- every retained loan/backing relation;
- a valid containment path through cancellation/Panic;
- no release of backing on cancellation request alone.

`Abandon`/containment transfer is not detach or forget. It is legal only when
the surviving owner can preserve every transitive backing and cleanup
obligation until terminal drain. A raw stack/scratch view cannot be made safe by
putting it in an Operation.

### 4.6 Computation concurrency uses Scope/Child

Do not expose Operation just to run two normal functions concurrently.
`Scope[E]` owns bounded child work, `Child[T,E]` owns one observation, and Scope
drains before exit. Long-lived work belongs to Supervisor/ServiceHandle.
Ownerless detached work is forbidden.

### 4.7 Streams and synchronization hide pending-operation machinery

`await for` is the normal suspending stream surface. Mutex, Semaphore, Signal,
Channel Send/Receive, and similar waits use their direct suspending APIs.
A `BeginReceive` or other Operation adapter is justified when Select needs an
independently pending value, not as the normal receive spelling.

### 4.8 Deadlines and cancellation are not Future combinators

Use matching-domain monotonic `Deadline` APIs. `DeadlineElapsed` remains policy
data. Cancellation requests are followed by terminal drain; do not free buffers,
close backing, or reuse exclusive state merely because cancellation was
requested.

## 5. Data modeling should remove control ceremony

Use structs for products, enums for closed tag-only states, unions for semantic
alternatives/payloads, view structs for borrowed representations, and opaque
abstractions when construction/representation must stay owned by the module.

Prefer a union over several correlated booleans. Prefer target-typed `.Case`
when the expected type is unambiguous. Use `match` for exhaustive partitioning,
`is` for one refutable test, and ordinary Boolean `if` for Boolean policy. Do
not emulate deleted `guard` syntax with helper ceremony.

Use value `if` with `else` for Boolean selection, and scoped arm blocks when
an arm needs statements before its value. A statement arm block has no tail.
Use `_ = expression;` for a result proven free of MustDrop obligations, and
`{}` for an empty Unit arm. Do not create Ignore or side-effect helpers whose
only purpose is to fit an expression arm. Name reusable text with one literal
`StringView` constant at module or inherent scope. Omit redundant imports of
canonical prelude Option and Result; user declarations with those names keep
ordinary imports and shadowing.

Pattern bindings inherit scrutinee authority. Use `take` patterns only where a
payload is actually consumed. Do not scatter borrow-like pattern annotations;
Buk has none.

## 6. Look by default; Change and Take only for real authority

An unmarked argument is the ordinary observation path. Spell `change` when the
callee may mutate through that place and `take` when ownership transfers.
Call-site Change/Take are valuable precisely because they are uncommon enough
to highlight authority changes.

Do not add `change` defensively to avoid designing a narrower API. Do not `take`
merely to avoid a borrow error if the value remains conceptually caller-owned.

Use:

- `Copy` for trivial structural duplication;
- `Clone` for an independent owned duplicate;
- `ToOwned` to detach a borrow/view;
- `Retain` for another claim on the same shared identity.

Cloning or materializing solely to silence the relation solver is a review
smell. First ask whether the view should be bounded more narrowly, the ownership
should transfer, or the API should accept the existing backing.

Every fallible Take must preserve the frozen Returned/Transferred/Discharged/
Committed law. Std APIs should expose returned ownership naturally (`Rejected`,
domain outcome, returned message, etc.) rather than forcing callers into unsafe
recovery conventions.

## 7. `use` is for semantic obligations, not memory

Bind MustDrop resources with `use` when the current scope owns their fallback
cleanup responsibility. Transfer/consume disarms that path. `StorageReclaim`
needs no `use`; String/List/OwnedBytes/ordinary path backing is automatically
reclaimed according to captured storage policy.

Keep meaningful fallible finalization separate:

```buk
use transaction = connection.BeginTransaction();
...
transaction.Commit();
```

Rollback/abandonment cleanup is not a hidden successful Commit. Likewise
`Finish`, `FlushAndClose`, `Stop`, and `Wait` remain explicit domain operations.

Use `defer` only for a local synchronous infallible/no-panic/no-trap action that
is clearer than a small owner. There is no async destructor and no await in
defer.

## 8. Storage is explicit at ownership boundaries and quiet inside them

A repeated-allocation boundary should usually accept `in storage: Allocator`.
Owned materialization uses `in:`; an existing caller-owned destination uses
`into:`. Once a collection/builder captures storage, its normal mutations do not
ask for the allocator again.

Do not:

- hide a System fallback;
- put allocator instances in ordinary generic type parameters;
- pass an allocator through every internal call when StorageDestination
  forwarding already expresses the selection;
- use Arena for every object instead of a meaningful grouped lifetime;
- use scratch for variable-sized/recoverable/escaping work.

### 8.1 Native arrays use the canonical `[]` syntax

Use `[T; N]` for exact compile-time-length inline storage. Never write or add an
`Array[T,N]` compatibility type/alias/helper. Literals are `[a, b, c]` and the
Copy-only repeat `[value; N]`.

Choose the family by semantic shape:

```text
[T; N]
    exact compile-time length, inline, no allocation

SmallList[T,N]
    runtime Count bounded by compile-time N, inline, no allocation/fallback

OwnedArray[T]
    exact runtime length, separately owned backing, no growth

List[T]
    runtime growable contiguous owner

Span[T] / MutableSpan[T]
    borrowed contiguous access
```

Do not use List merely because the compiler implementation has not yet made a
fixed/bounded family convenient. Do not use `[T; N]` merely to avoid naming
runtime storage when N is not actually part of the semantic contract.

`SmallList` full capacity is a real typed capacity outcome; it must never spill
to System/Arena. `OwnedArray` does not acquire Add/Reserve/Grow behavior. A
large inline array remains inline wherever its containing value lives; do not
assume "array" means stack allocation.

### 8.2 Prefer views for algorithms and large-array access

If an algorithm does not semantically depend on N, accept Span/MutableSpan
rather than introducing a const-N generic. This lets native arrays, SmallList,
OwnedArray and List share one implementation and avoids gratuitous
specialization/code size.

Do not copy a large Copy array merely to observe it. Use Look, AsSpan, or a
narrow view. Do not Clone/ToOwned an array solely to appease borrowing.

Safe indexing stays checked. Use `GetChecked` when an out-of-range index is data;
let normal indexing Panic for programmer-invalid bounds and let range analysis
erase proven checks. Never introduce unsafe/raw pointer indexing merely to skip
a bounds check the optimizer can prove.

A live view into `[T; N]` or SmallList inline storage blocks relocating its owner.
Do not work around that with cloning or Pin-like wrappers. End the view, use
stable external backing, or choose OwnedArray/List when stable separately
allocated backing is the actual need.

Raw `[T; N]` has no hidden element destructor or captured Discharge field. For
general MustDrop/resource collections prefer SmallList/OwnedArray/List with an
explicit `Discharge[T]` policy. Use a raw resource array only where exhaustive
ownership transfer/disposition is naturally provable; never rely on scope exit
to recursively finalize its elements.

Use `scratch CAP as storage { ... }` for bounded lexical, nonescaping, non-suspending temporary
work. Arena reset/rewind is a semantic invalidation event and must not be treated
as a cheap free while views/operations remain live.

Capabilities use the same lexical `using` law. Do not recreate service
locators, dependency injection graphs, globals, factories, or recursive
capability lookup around it.

## 9. Borrowing should normally be invisible in application source

Prefer explicit view types (`StringView`, Span-like/view structs, domain views)
for long-lived borrowed representation and let the compiler infer local loans,
last use, backing, and public reducible relations.

Explicit public `relation` facts are for reusable/bodyless/generic lending
boundaries, associated relation descriptors, or deliberate assertions. Ordinary
Std/application implementations full of relation annotations indicate an
inference or API problem and require reviewer justification.

Do not introduce lifetime-glyph substitutes in names, generic parameters, or
wrapper types. Do not add Pin-like APIs to rescue movable self-reference; use
stable external backing, independently stable storage, ownership, or redesign.

## 10. Static abstraction first; runtime erasure only when runtime identity varies

For ordinary polymorphism prefer:

```buk
func Write[W](writer: W)
requires W: Writer;
```

Use `opaque Writer` when the producer chooses and hides one static implementer.
Use `erased Writer` only when the value's concrete implementation genuinely
varies at runtime. Erasure itself is not allocation; use explicit
`Box[erased Writer]` only when owned erased storage is required.

Nominal `conform` is mandatory. Do not emulate structural interfaces, extension
search, wrapper generation, or overload ranking. Concise inherent-member
autobinding is preferred when the exact member already satisfies the contract;
write an adaptation body only when behavior genuinely differs.

Use ordinary generics before HKT/type lambdas. Constructor abstraction is power
for real constructor-polymorphic APIs, not a prestige feature to spread through
Std.

Use [expression-local inference](../language/inference.md) to remove mechanical
type/generic repetition. A local annotation or explicit application may instead
assert an intended contract, aid readability or pin a future constraint; retain
that concrete purpose. Present normalized equality alone does not make its
removal an equivalent automatic repair. No special comment or marker is required
on every intentional assertion; reviewers distinguish its purpose from staging
locals needed only to relay context the compiler should already carry.

## 11. Closures expose capture authority only when needed

Follow the ratified [principal closure authority freeze](../roadmap/principal-closure-authority-inference-freeze.md).
Omit the capture list and contextual closure-parameter modes when the body plus
expected callable contract determine one principal result, unless explicitly
pinning a capture or parameter contract is the intended source assertion. Keep `change` and
`take` visible at the actual mutation/transfer use sites. Omission means infer;
explicit `[]` forbids captures. Explicit lists pin Look/Change/Take/Copy choices
when that choice has unique semantics, including intentional Copy snapshots.

Never strengthen a borrow into Take, Copy, Clone, Retain or Shared merely to
satisfy escape/crossing. Construct any additional owner explicitly through its
ordinary API. This is the frozen source target; capability evidence determines
which inference forms the current compiler implements. Preserve executable
fixtures until their implementation slice admits and verifies the shorter form.

Choose the narrowest callable invocation kind: `func`, then `func change`, then
`func take`. Invocation kind is independent from outer Look/Change/Take of the
callable value and parameter modes; do not conflate them.

Do not box/erase a closure merely to pass it through a generic API. Retained or
cross-context closures must own stable backing and satisfy ordinary resource and
crossing rules.

## 12. One Iterator means one iteration style

Use `for` for Direct producers and `await for` when suspension is admitted. Do
not invent AsyncIterator/Stream/Poll families. Prefer standard static adapters
for lazy transformations and `Collect` as the sole materialization boundary;
allocating collection targets name `in:` storage.

Call `Next` manually only when the algorithm genuinely needs explicit residual
or state control. Resource-bearing consuming iteration must explicitly preserve
or discharge residual ownership; collections never recursively finalize
remaining semantic resources by accident.

Adapter chains should not erase backing, invalidation, failure precedence,
execution, or ownership. A convenience adapter that requires hidden buffering
must instead name storage or be a materializing operation.

## 13. Structured concurrency before shared state

Prefer scoped borrowing and owned transfer into children. Use `Shared` only for
actual multiple ownership, and synchronization only for actual shared mutation.
`Shared[T]` is not a lock.

Keep critical sections Direct and nonblocking. Do not await inside runtime Mutex
callbacks or carry NoSuspend guards across suspension. Compute/suspend outside,
then enter the smallest mutation section.

NoSend means no relocation, not OS-thread affinity. Use ThreadLocal only for
actual native-thread affinity. Do not assert Send/Share/Sync in ordinary code to
silence crossing diagnostics; structural/trusted evidence owns those facts.

Channels transfer ownership. Capacity/closed/deadline outcomes must return or
discharge an uncommitted payload honestly. No detach, cancel-then-drop, or
ownerless child/thread/service pattern is acceptable.

## 14. Text, paths, formatting, and serialization preserve domains

`StringView` is valid UTF-8 text. Native `Path`/`OsString` preserve platform
identity and are not silently converted through lossy Unicode. `CString`/`CStr`
exist for C boundaries, not as general text types.

Formatting prefers direct typed sinks/builders; do not allocate an intermediate
String only to immediately write it. Locale/globalization is explicit and must
not affect ordinary ordinal parsing/comparison/formatting through ambient
process state.

Use compile-time typed JSON/serialization surfaces. Do not add runtime
reflection, a mandatory DOM intermediate, or hidden unbounded limits merely for
framework familiarity.

## 15. Unsafe and FFI stay behind narrow semantic wrappers

Safe code is the default. Every unsafe block states a concrete reason tied to
bounds, ownership, initialization, lifetime/backing, alignment, thread context,
or foreign guarantee. `unsafe` never means "make the compiler accept this".

Raw FFI remains in authorized Raw/platform/binding modules. Safe packages expose
domain types, typed failure, ownership, cleanup, retention, callback, blocking,
and crossing according to treaty evidence. Do not leak C status/sentinel/null
conventions through otherwise safe APIs when a verified semantic adaptation
exists.

Do not use raw pointers as a shortcut around borrowing, Send/Share, or stable
storage. A reviewer must reject unsafe introduced solely to bypass a missing
compiler feature unless the exact unsafe boundary is part of the frozen design.

## 16. Meta and derive remove repetition, not semantic visibility

Use ordinary const-capable code first. Use derive for repetitive structural
conformance/serialization patterns. Use typed meta when semantic program/type
inspection or deterministic generation is genuinely required.

Generated Buk obeys this entire standard: ordinary ownership, failure,
allocation, resources, borrowing, API visibility, diagnostics, and review. Meta
must not manufacture a second language, token DSL, ambient build script, or
hidden runtime reflection model.

Do not introduce HKT/meta/type-lambda machinery into application or Std code
solely because it is available. Advanced power needs a concrete simplifying
use-case.

## 17. Public APIs are `.bki` contracts, not implementation conveniences

Export the smallest stable semantic surface. Module-private is the default.
Public Look/Change/Take, failure, backing/relations, allocation/storage,
execution ceilings, resource cleanup, crossing, conformance, and representation
facts become package contract/API-diff truth.

Body-bearing code normally omits inferred facts. Spell a ceiling/explicit
relation only when callers need that deliberate contract. Do not publish a
narrowing implementation accident that will unnecessarily freeze future
implementations.

Prefer exact imports and coherent nominal ownership. Do not add aliases,
reopenings, extension families, duplicate conveniences, or compatibility shims
to imitate another language ecosystem.

Public `Operation[T]`, `erased I`, explicit relation syntax, unsafe contracts,
allocator parameters, and advanced constructor abstraction all deserve an API
review question: **what unique capability does this expose that the paved form
cannot?** Public `[T; N]` also deserves a narrower question: **is exact N part of
the semantic API, or should the boundary expose Span/OwnedArray instead?**

## 18. Std specifically owns the low-ceremony example

Std and Runtime set the idiom every Buk programmer will copy. Therefore their
high-level APIs must be stricter about ceremony than internal compiler/runtime
plumbing.

For each new Std surface, reviewers ask:

1. Can ordinary sequential code return/accept the semantic domain value directly?
2. Are absence, domain outcome, failure control, completion data, cancellation,
   and deadline policy modeled separately?
3. Does a caller need to see this `Operation`, relation, allocator, erased value,
   discharge policy, or unsafe fact, or can the implementation own it?
4. Is `change`/`take` revealing genuine authority rather than compensating for a
   broad API?
5. Can lexical `using`, inference, target typing, or a direct `From` remove
   repeated plumbing without hiding cost/authority?
6. Does the advanced form remain separately available when it gives real power?

A low-level primitive and an ergonomic wrapper are not duplicate APIs when they
expose genuinely different authority (for example `Read` versus `BeginRead`).
Aliases that only shorten spelling are duplication and should be deleted.

## 19. Readability and naming

Follow current grammar/examples:
name-first parameters/fields, `func`,
`let` for immutable bindings, `var` only for reassignment, target-typed `.Case`,
native `[T; N]` fixed arrays, and explicit `change`/`take` at calls. Let the
formatter own mechanical layout.

Prefer names that state semantic action (`Find`, `BeginRead`, `Commit`,
`ToOwned`, `IntoIter`) over framework jargon (`Manager`, `ProviderFactory`,
`Awaitable`, `AsyncResult`). Use labeled arguments for policy/capacity/storage or
multiple same-typed parameters when they improve call-site meaning.

Keep helpers focused on domain behavior. Avoid generic wrapper/helper layers
whose only purpose is to forward a call, rewrap an error, or rename an existing
semantic operation.

Comments explain invariants, policy, ownership/backing rationale, or non-obvious
performance decisions. Do not narrate syntax.

### Consuming receiver names

A `take self` method's name and API documentation must make its semantic action
and terminal ownership transition understandable. Prefer established names such
as Build, Finish, Close, Join, IntoX, TakeX and Release when they describe the
operation. Abandon, DischargeRemaining, CancelAndDrain, Await, Unregister,
DeferToScope, Stop and consuming adapters retain their distinct real meanings.
Do not introduce aliases or rename an operation into an inaccurate terminal verb.

There is no closed whitelist, compiler name-based authority or rule that a
particular verb proves consumption. `take self` is the authority source; the
ordinary consuming-receiver call-site exception is unchanged. Author ergonomics
checks flag misleading observer-like names on consumers and unexplained
consumption in API docs. Future semantic tooling may advise from the resolved
receiver contract; no regex-only lint or existing-source mass rename is admitted.

## 20. Mandatory independent Buk-source ergonomics review

Every goal that adds or materially changes production `.buk` source, Std API,
Runtime API, dogfood, or generated Buk must include a **Buk-source ergonomics**
review lens on the settled identity. This is separate from semantic soundness:
valid code can still be bad Buk.

The reviewer actively searches for:

- forwarding `catch` blocks and one-error-type-per-function taxonomy;
- Result used as the universal function failure wrapper;
- Option/business outcomes incorrectly modeled as failure;
- broad direct-From graphs or giant universal error unions;
- Operation used as the default async return type;
- immediate `BeginX` -> `await` ceremony without a direct suspending paved form;
- Future/Promise/Poll/Awaitable/combinator reinvention around Operation;
- Scope/Child work encoded as Operations or detached work;
- cancellation request treated as terminal drain;
- explicit relation annotations in ordinary code where inference should work;
- Clone/ToOwned/Shared introduced only to appease borrowing/crossing;
- `change`/`take` broader than the actual authority required;
- repeated closure capture/parameter authority when one principal result is
  available, or inferred authority escalation merely to satisfy escape/crossing;
- `use` on storage-only values or hidden semantic destruction in StorageReclaim;
- hidden System allocation/fallback, allocator generic parameters, or repeated
  allocator plumbing after capture;
- stale `Array[T,N]` spelling or wrapper aliases instead of native `[T; N]`;
- List used as a substitute for an honestly fixed/bounded `[T; N]` or
  SmallList, or `[T; N]` exposed publicly when N is not semantically meaningful;
- SmallList/inline storage that silently spills, or OwnedArray that silently
  grows;
- large fixed arrays copied merely for observation instead of Look/Span;
- unsafe indexing introduced merely to avoid safe bounds checks;
- hidden recursive cleanup of resource-array elements, or raw MustDrop arrays
  used where a container with explicit Discharge is the honest abstraction;
- erased interfaces/boxed callables where static generic or opaque abstraction
  suffices;
- structural/wrapper conformance machinery instead of nominal exact binding;
- custom async iterator/task abstractions instead of Iterator/Scope/runtime
  primitives;
- await/blocking inside a lock critical callback;
- Shared used as automatic "concurrent" decoration;
- lossy path/text conversion, hidden locale, hidden intermediate formatting
  allocation, or reflection serialization;
- unsafe/FFI used to silence a safe-language ownership/crossing problem;
- meta/HKT/derive used where ordinary Buk is clearer;
- exported implementation facts that unnecessarily freeze `.bki` contracts;
- helper/alias layers that add spelling but no semantic capability.

A confirmed ceremony finding is fixed like any other confirmed review finding. The
writer either simplifies the code/API or records the concrete semantic reason
that the explicit mechanism is necessary. "The compiler/API currently made me"
is not sufficient for first-party Std; repair the owner when the paved language
can express the intended semantics.

## 21. Acceptance standard

The best Buk should look deceptively ordinary. Application/domain code should
mostly talk about its own model while the compiler carries loans, execution,
cleanup, projection, and proof machinery underneath. Advanced syntax is a sign
that the domain actually needs advanced authority, not a tax paid for memory
safety.

Rift and later Bombaster are not merely feature tests; they are readability
checks. If normal dogfood is dominated by explicit relations, forwarding
catches, Operation plumbing, cloning, allocator arguments, erasure, cleanup
ceremony, or avoidable collection/storage-shape mismatches, treat that as a
language/Std usability defect before treating it as acceptable style.

## Scheduled name-first source migration

[CORE-DECLARATIONS-001](../roadmap/history/name-first-declarations-plan.md) accepts
name-first named value slots as the final target. S12 migrates every active
repository source, generator, embedded source test and teaching example, then
updates this standard to the admitted form. Until that publication, the
type-first examples above remain the current compiler surface; do not mix new
syntax before the S12 migration. Inferred types/modes, receiver spelling, call labels, cleanup
and strict semantic numeric constants remain unchanged.
