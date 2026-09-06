# Inference-First Normal Buk — Source Ergonomics Freeze

**Status:** design-frozen amendment

**Applies immediately to:** `ADV-CONC-003`, all first-party Buk, Std/Runtime,
dogfood, examples, tests, generated Buk, projection, and source-free callers.

This freeze is an authoritative amendment to the current wording in
`language/async-execution.md`, `language/callables.md`, `language/failure.md`,
`language/grammar.md`, `language/source-ergonomics.md`, `std/synchronization.md`,
`std/runtime-async.md`, and `development/buk-code-standards.md` where those files
still permit or demonstrate avoidable source ceremony. The focused closure
refinement is owned by
[Principal Closure Authority Inference](principal-closure-authority-inference-freeze.md).
The implementation goal must fold these amendments back into canonical owners
atomically and leave no conflicting wording or compatibility spelling.

The governing law is:

> **Infer every semantic fact that Buk can prove uniquely. Source spells only
> domain intent, authority changes, and the irreducible contract delta.**

Inference is the first design choice, not optional sugar. `.bki`, HIR/MIR,
query identity, diagnostics, and API diff retain the complete semantic truth even
when normal source omits it.

## 1. Body-bearing execution is inferred

A body-bearing function normally spells no execution clause. The compiler
infers Direct, Selectable, or Suspending from the body and selected callees and
projects the result source-free.

```buk
func Serve(Socket socket): Reply fails IoError
{
    let request = await socket.Read();
    let reply = Handle(request);
    await socket.Write(reply);
    return reply;
}
```

`await` remains explicit at every possible suspension point. Colorless means the
function declaration is not colored; it does not mean suspension points are
hidden.

`suspends always` on an ordinary body-bearing function is redundant and is no
longer Normal Buk. The migration removes it from Std, Runtime, dogfood, tests,
and examples. There is no compatibility spelling after migration.

Bodyless/interface/foreign/erased callable contracts still need execution truth
because there is no body to infer from:

```buk
interface Reader
{
    func Read(change self, change Buffer buffer): usize fails ReadError suspends;
}
```

A body-bearing declaration may retain an explicit `suspends` ceiling only when
it intentionally publishes a contract different from the uniquely inferred
actual implementation (for example, a deliberately stable Selectable public
ceiling over a currently Direct implementation). That is a power-road API
choice, not routine Std style. Merely restating the inferred class is rejected
or diagnosed as redundant.

Exact `suspends always` remains only where an exact Suspending bodyless or
first-class/erased contract genuinely requires it. It is never emitted merely
because a body contains `await`.

## 2. Body-bearing effects and callable ceilings are inference-first

The same law applies to `noalloc`, `nonblocking`, `no_panic`, `no_trap`, effects,
crossing, relations, and other projectable facts.

A body-bearing implementation omits a fact when the compiler can derive it
uniquely. An explicit fact is justified only when it supplies information the
body cannot provide or deliberately constrains a public/bodyless/foreign/erased
boundary independently of the current implementation.

In particular:

- `@cleanup` already creates a semantic cleanup obligation; the compiler infers
  and verifies Direct/noalloc/no-panic/no-trap eligibility rather than requiring
  those facts to be repeated on every cleanup body;
- simple getters do not repeat `[noalloc]` merely because they are noalloc;
- a higher-order callback may still publish `[nonblocking]` when that is a real
  external requirement that cannot yet be derived from its use context;
- a bodyless callable contract spells every ceiling callers need to know;
- inferred public facts are projected and API-diff relevant exactly like
  explicitly written facts.

Do not trade source terseness for weaker verification. Omission means “compiler
must prove and project it,” never “forget this fact.”

## 3. Declaration-shaped callback parameters are the paved road

Normal higher-order APIs use a function-declaration-shaped callback parameter:

```buk
func callback(change T): R fails E
```

or, when a rare irreducible callable ceiling is needed:

```buk
func callback(change T): R fails E [nonblocking]
```

Callable parameters are scoped and nonescaping by default. Normal source never
writes redundant `scoped` on such a parameter.

The three callable invocation kinds remain semantic power:

```buk
func callback(Event event): R
func change callback(Event event): R
func take callback(Event event): R
```

For the declaration-shaped paved form, `func change` implies the ordinary
mutable callable-parameter authority required to invoke a mutable environment;
`func take` implies the one-shot consuming authority. The common form needs one
visible disposition, not an outer/inner duplicate.

The existing grouped first-class callable type remains the power road when
parameter disposition and invocation kind intentionally differ, for example an
API that takes ownership of a repeatable callable for durable storage:

```buk
take (func(Event): R) handler
```

First-class type aliases, fields, erasure, FFI callable types, and genuinely
escaping callable contracts remain type-shaped because they are values/types,
not callback parameter declarations.

The following modifier stack is explicitly noncanonical and must disappear:

```buk
change scoped nonblocking func change(change T): R fails E callback
```

Do not replace it with a type alias solely to hide the ceremony. Fix the source
surface or infer the redundant facts.

## 4. Closure scaffolding infers principal authority

The same inference law applies inside closure syntax.

Ordinary call-site authority remains visible:

```buk
Sort(change left, query);
Consume(take owner);
```

Those are semantic authority transitions and are not inferred away.

But a closure should not repeat the same fact in its environment declaration
when its body and expected callable contract already determine one answer.
Therefore Normal Buk prefers this designed closure-spelling fragment. `values`
is a MutableSpan; helper definitions, fallible Scope/Spawn handling and outcome
disposition are omitted in both comparison forms:

```buk
let (left, right) = values.SplitAtMut(mid);

let outcome = Thread.Scope(
    capacity: 2,
    |scope|
    {
        scope.Spawn(|| Sort(change left));
        scope.Spawn(|| Sort(change right));
    },
    in: arena,
);
```

over:

```buk
[change left, change right] |change scope|
{
    scope.Spawn([change left] || Sort(change left));
    scope.Spawn([change right] || Sort(change right));
}
```

Binding computes omitted free-variable capture demand with principal precedence:

```text
Look < Change < Take
```

and uses the expected callable contract for omitted closure-parameter authority.
The result is normalized to the same explicit Bound/HIR/MIR capture modes before
verification/projection.

Inference may never make a program legal by silently choosing stronger ownership
semantics. In particular, an invalid borrowed escape does not become Copy, Take,
Clone, Retain, Shared, allocation, boxing, or erasure. An inferred Take requires
visible consuming intent in the closure body, normally an explicit `take` use.

Explicit capture lists remain the power road for pinned capture sets, explicit
Look/Change/Take, deliberate ownership transfer, or explicit Copy snapshot
semantics. See the focused freeze for exact omission/pinning/source-free rules.

## 5. Failure control remains semantic, and `try` owns Result consumption

Compatible typed failure propagates automatically. If a call already fails the
ambient `E`, call it normally.

`attempt` is reserved for the semantic transition from a native failure edge to
`Result[T,E]` data. It is justified when the outcome must be stored, queued,
selected, inspected as data, or when ordinary work must occur after both success
and typed failure while Panic remains a distinct control exit.

`try` is the inverse transition from `Result[T,E]` data back into typed failure
control. `try` consumes the Result container when ownership extraction requires
consumption. Therefore normal source writes:

```buk
return try outcome;
```

not:

```buk
return try take outcome;
```

The explicit `take` is redundant because the `try` operator itself defines the
consuming data-to-control transition. The migration deletes `try take` as a
normal/accepted spelling; no compatibility alias remains.

Do not use `attempt` followed by unconditional state mutation and `try` unless
that state mutation is intentionally required on both success and typed failure
but not Panic.

## 6. Mutex poison examples are normative

The current `Repair` implementation exposed both source ceremony and a real
correctness bug. Repair must clear poison only on successful repair. Typed
failure and Panic leave the mutex poisoned; the lock is still released by
ordinary controlled cleanup.

Internal protected-state fragment after authenticated acquisition; access and
queued waiting belong to the synchronization/runtime owners:

```buk
state.Poisoned = true;
let result = repair(change state.Value);
state.Poisoned = false;
return result;
```

This fragment makes no acquisition or execution-mode claim. No `attempt`/`try`
is needed: ordinary typed failure exits before
`Poisoned = false`, which is exactly the Repair contract.

`WithLock` is different. Typed callback failure must *not* poison, while Panic
during exclusive mutation must poison. Under the current failure model,
materializing only typed failure is a legitimate rare `attempt` use:

```buk
self.Value.Poisoned = true;
let outcome = attempt callback(change self.Value.Value);
self.Value.Poisoned = false;
return try outcome;
```

Here the round trip is semantic rather than ceremonial: `attempt` intercepts
typed failure but does not intercept Panic. The explicit Result type and
`try take` are still redundant and disappear.

`WithLockUntil` follows the same law before wrapping the successful value in its
deadline outcome.

## 7. Inference and projection law

Every omission above must be closed before verified HIR/MIR:

1. parser preserves whether source omitted or explicitly constrained a fact;
2. binding resolves/infers the complete callable/function/closure contract;
3. verified HIR contains explicit normalized execution/effect/callable/capture facts;
4. `.bki` projects exactly the same normalized public contract;
5. source-free callers/specializations make the same admission decision;
6. API diff compares normalized semantics, not source spelling;
7. diagnostics/explain report both the inferred fact and why explicit source is
   or is not required.

Inference is local/principal/bounded. Do not add global search, overload ranking,
whole-program guessing, runtime erasure of Selectable execution, a second
capture analysis, or another effect/borrow/callable solver.

## 8. Migration law

The implementation that absorbs this freeze must preserve completed source
migrations while adding the remaining concise closure surface through:

- grammar/parser preserving omitted versus explicit capture/parameter authority;
- binding and callable/capture contract inference;
- HIR/MIR verification;
- projection/import/API diff and generic capsules;
- diagnostics/explain and canonical fixes;
- Std.Sync, Std.Runtime, Std.Thread and later structured concurrency;
- every affected first-party package and dogfood;
- tests, examples, design docs, code standards, and validation harness.

Delete obsolete mandatory-ceremony paths in the same change. No `Compat`, legacy
grammar, rewriter fallback, dual parser path, Thread/Scope name special case, or
special-case acceptance is allowed.

The closure-authority migration is not complete while first-party source still
contains redundant forms such as:

```text
[change x] || F(change x)
[take x] || F(take x)
[change a, change b] |change scope| ...
```

when the shorter form has one principal normalized meaning.

## 9. Acceptance

This freeze is satisfied only when executable evidence proves:

1. body-bearing suspending functions infer/project execution without a marker;
2. deliberate bodyless/first-class execution contracts remain expressible;
3. direct specialization still erases `await`/frame machinery where valid;
4. declaration-shaped callback parameters round-trip through `.bki`;
5. scoped/nonescaping default is identical source-present/source-free;
6. callable ceilings are inferred where uniquely provable and explicit only
   where semantically required;
7. omitted closure parameters adopt the unique expected callable authority;
8. omitted free-variable captures infer Look/Change/Take from bound body demand;
9. nested closures propagate their capture demand outward;
10. inferred Take requires visible consuming intent and never appears merely to
    satisfy an escape;
11. invalid borrowed escape never silently becomes Copy/Take/Clone/Retain/Shared;
12. explicit capture lists still pin capture set/authority and explicit Copy
    snapshot remains available for proven-Copy values;
13. explicit and inferred equivalent closures normalize to identical Bound/HIR/MIR
    semantics and source-free specialization;
14. `try outcome` correctly consumes MoveOnly Result data and `try take` is gone;
15. Std.Sync `WithLock` typed failure leaves the mutex healthy, Panic poisons;
16. Std.Sync `Repair` typed failure and Panic leave poison set, success clears it;
17. Std.Runtime mutex has the same poison laws across suspension/acquisition;
18. lock release occurs on success, typed failure, and controlled Panic;
19. first-party source contains none of the obsolete modifier/capture stacks;
20. malformed projection/HIR/MIR cannot strengthen an inferred callable,
    execution, backing, or capture fact;
21. no compatibility syntax survives the migration.
