# Native Threading

This document owns native OS threads. Runtime Scope/Child owns scheduled work;
native Thread never hides a pool or changes behavior by ambient context.

`Std.Thread` exports module functions `Scope` and `Spawn`; import them with
`import Std.Thread.{Scope,Spawn};`. `Scope` is the preferred surface. Its Direct nonescaping callback may
spawn children with relation-proven borrowed captures. Scope exit joins every
child on success, typed failure, and contained Panic paths before owner use
resumes. Immutable scoped reads require Share plus backing proof; moved captures
require Send; mutable captures require authenticated disjointness. Arena reset,
rewind/drop, owner movement, and conflicting mutation remain blocked until
join.

Scope selects `Discharge[scoped must_drop func take(change ThreadScope[E]) fails E]`
before reserving outcome storage. Every Thread work and body parameter
(`Spawn`, `Scope`, `ThreadScope.Spawn`) is a `must_drop func take`, so a
resource-owning closure passes in and an unmarked one widens; code that
receives returned work (`failure.Work`) spells `must_drop`
([callables](../language/callables.md#the-obligation-permission-must_drop)). Its authenticated primitive invokes the exact
selected method directly, without a discharge callback or relay environment. Pre-callback allocation failure uses it; invocation commits the
callable owner. Obligation-free environments receive the synthesized no-op.

Normal Buk infers closure capture/parameter authority from the body and expected
callback contract. `change`/`take` remain visible at the real mutation/transfer
use site; Thread examples do not repeat them in closure scaffolding when there is
one principal result. This is a designed application fragment with `values` a
MutableSpan; the Handle helpers are application policy, and the enclosing
allocation-failure context and setup are omitted. It is not a current compiler
support claim:

```buk
import Std.Thread.{Scope};

let (left, right) = values.SplitAtMut(mid);

let outcome = Scope(
    capacity: 2,
    |scope|
    {
        HandleScopedSpawn(
            scope.Spawn(|| Sort(change left)),
        );
        HandleScopedSpawn(
            scope.Spawn(|| Sort(change right)),
        );
    },
    in: arena,
);

for event in take outcome.IntoEvents()
{
    HandleThreadScopeEvent(event);
}
```

Binding normalizes the example to a Change `scope` parameter plus Change captures
of `left` and `right`; the same Disjoint/backing proof remains mandatory. An
explicit `[change ...]`, `[take ...]`, `[copy ...]`, or empty capture list is the
power road for a deliberate capture choice, never required merely to transcribe
what the body already proves.

Scope reserves caller-named outcome capacity before starting the callback;
reservation may fail AllocError before any child exists. It uses one shared
worker failure type and publishes a MoveOnly ordered ThreadScopeOutcome stream
containing the body outcome, every child Completed/Failed/Panicked outcome, and
every OS start failure that consumed a reserved slot. A capacity rejection is
fully observable through `ScopedSpawn.Capacity { Work }` and is not duplicated
in the bounded outcome stream. It never silently drops secondary causes or
pretends already-running native children were fail-fast cancelled. ScopedSpawn
returns the not-started work on OS/capacity failure, preserving captures.

Unscoped `Spawn` accepts owned Take captures or explicit proven-Copy
snapshots, each satisfying independent Send. Copy does not detach borrowed backing;
borrowed scope-only, NoSend, and ThreadLocal captures reject, but for distinct
reasons: NoSend forbids relocation to another execution context, while
ThreadLocal carries actual native OS-thread affinity. NoSend may survive local
suspension when the same execution context is guaranteed; ThreadLocal may cross
suspension only under a same-native-thread resume guarantee. Returned values and
typed failures must cross back to the joiner. ThreadSpawn is Started(handle) or
NotStarted { Work, Error }; OS creation failure returns the moved closure and
all captures to the caller.

Capture inference never escalates a borrowed closure merely to satisfy unscoped
Spawn. A body such as `|| Inspect(state)` remains a Look capture and rejects if
that borrow cannot cross/escape. A one-shot body such as `|| Run(take state)` may
infer a Take capture because the consuming intent is visible in the body and
normal Send/crossing rules still admit it.

`ThreadStartError` is the one start-failure domain:

```buk
union ThreadStartError
{
    Allocation(AllocError),
    Platform(i32),
}
```

Allocation reports failure to acquire the caller-selected callback/control
storage. Platform carries the exact admitted OS start status normalized to its
32-bit bit pattern. Both failures return the unstarted Work owner.

ThreadHandle[T,E] is MoveOnly/MustDrop obligation-bearing. `Join(take self)` is
Direct and Blocking, consumes the handle, and returns exactly one:

```buk
union ThreadOutcome[T,E]
{
    Completed(T),
    Failed(E),
    Panicked(PanicReport),
}
```

Worker Panic remains distinct from typed failure. It performs controlled frame
cleanup before the native thread-root containment trampoline publishes the
Panicked outcome. Trap performs no frame cleanup and terminates the declared
fatal domain, normally the process; Thread never converts it into a join result.

A handle must Join or transfer into a Supervisor/Service/other structured owner.
Dropping/disappearance is never detach. There is no ordinary safe Detach. A
narrow unsafe platform detach requires an independently proven lifetime,
containment, cleanup, TLS, and reclamation owner.

`Scope` and `Spawn` (functions of the module `Std.Thread`) and `ThreadHandle.Join` use explicit Thread authority; scope/join project
Blocking. Suspending runtime code uses a chosen BlockingExecutor boundary;
work is never silently relocated.

HIR/MIR preserve native scope, normalized captures/backing, unscoped handoff,
join, root Panic containment, fatal Trap policy, outcome, and platform ABI plan.
Spawn transfers one owned start record to either child or caller on failure.
Query identity includes threading platform/trampoline/trap policy and public
crossing contract; `.bki` never exposes OS handle layout.

```buk
match Spawn(|| Run(take state), in: threads)
{
    .Started(thread) => match thread.Join()
    {
        .Completed(value) => Use(take value),
        .Failed(error) => Report(take error),
        .Panicked(report) => ContainPanic(report),
    },
    .NotStarted { Work, Error } => Recover(take Work, Error),
}
```

The principal closure inference rules are normative in
[`roadmap/principal-closure-authority-inference-freeze.md`](../roadmap/principal-closure-authority-inference-freeze.md).

## Async integration

[Runtime machinery](runtime-machinery.md) fixes provider/execution-thread
ownership and the target-specific native mapping. These threads do not replace
Thread.Scope/Spawn, weaken scoped borrow proof, or make Join nonblocking.
Existing native evidence stays bounded to its executed target and contracts;
Darwin admission requires new exact-target evidence.
