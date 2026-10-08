# Buk Async Execution

This document owns colorless execution, structured concurrency, cancellation,
selection, crossing, and asynchronous resource semantics.

Every body-bearing function has inferred actual Direct, Suspending, or
Selectable execution. These are semantic facts, not function colors or type
parameters. "Colorless" means one function model: a function returns its
semantic result and its execution is inferred, while every possible suspension
site stays explicit (`await`) and execution facts remain part of callable
contracts. It does not mean that execution facts disappear. With no clause the inferred actual class is also public; a body may
deliberately publish `suspends` as a Selectable ceiling only when that ceiling
differs from its uniquely inferred actual implementation. A body-bearing
`suspends always`, or a `suspends` clause that merely repeats inferred
Selectable execution, is rejected as redundant. Bodyless declarations and
first-class callable types use no marker for Direct, `suspends` for Selectable,
or `suspends always` for Suspending.

Await is explicit at every possible suspension site. A call whose selected
execution is statically Direct at the call site (for its concrete receiver and
generic arguments) is not a suspension site and needs no `await`; a redundant
`await` is a canonical-fix warning. This is a ratified change
([decision D2](../development/decision-log.md#language-decisions)); until the
language capability ledger records it as implemented, the binder requires
`await` according to the callee's declared execution ceiling. Await does not
unwrap a Future or Result. A Direct specialization erases await and all
frame/scheduler machinery. Runtime-erased Selectable dispatch is rejected.

An executable `Main` must be Direct after specialization. Genuinely suspending
work enters through an explicit `RuntimeHost` with caller-selected storage and
bounded task-region and provider configuration; executable startup never synthesizes a
hidden scheduler or allocator. Source-free and library functions may remain
Suspending.

RuntimeHost entry is non-reentrant in the current runtime. A Suspending resume
path may not reach another authenticated RuntimeHost entry, including through
Direct helpers; top-level Direct entry remains valid.

Direct `for` selects a Direct Next. `await for` accepts Direct, Suspending, or
unresolved Selectable Next, selects the viable path, and specializes away for a
Direct producer. There is one iterator protocol.

Concurrent work has an owner. `Scope[E]` owns a bounded heterogeneous set of
children; each spawn independently returns `Child[T,E]`, so ordinary fan-out
does not need a union result or multiple scopes. A scope cannot finish with an
undrained child. Supervisor owns long-lived work through
ServiceHandle[E]. Detached ownerless work does not exist.

Operation[T] is completion data. `BlockingExecutor.RunRequired` returns the
submitted Operation, or disposes of the unstarted Work on a Capacity or Disabled
submission by its ordinary cleanup and fails:

    let op: Operation[Result[Digest, HashError]] =
        try runtime.Blocking().RunRequired(|| try HashFile(take path));
    let completion = await op;
    let digest = try completion;

Await yields the Result as data. Only the separate `try` converts it into
typed failure. A split-phase byte-IO start instead takes its IoBuffer and
returns it inside `IoCompletion` on every terminal outcome (see
[runtime machinery](../std/runtime-machinery.md)).

Foreign/domain failure is explicit Result data; an adapter may re-enter typed
failure with try. `Operation[Result[T,E]]` is permanent public semantics, not a
temporary lowering shape, and changing it to failure control is an ordinary
breaking API change. ExternalCompleter[T] holds the one-shot producer authority.

Cancellation is structured diverging control, not typed failure. Catch and
attempt do not intercept it. A request is followed by terminal drain; loans,
buffers, children, and registrations remain live until drain completes.
Every suspension point is therefore a cancellation exit on which only `use` and
`defer` registrations run: a MustDrop owner live there and not registered is
rejected, exactly as on a Panic edge ([ownership](ownership.md), decision
EI-CANCEL-MUSTDROP).

Select uses source-order decision scans, with ready completion/claim before
deadline at each scan. Only in-flight completion losers are cancel-requested.
Uncommitted claim and ungranted grant losers remain live Operations; no message
or stream bytes are consumed merely by losing. A typed MoveOnly/MustDrop
`DrainSet` owns every loser and retained loan. Finish returns each loser's
outcome, including `Unclaimed(operation)`, and waits only for pending native
completion. The winner is observable before that drain. DeferTo transfers
observation/disposition to authenticated surviving containment whose backing
suffices; TwoAndDrain explicitly waits and returns both winner and loser data.
Two and static positive-N Any need no extra allocation. Their captured
discharge policies are used for abandonment/defer/shutdown, not silent disposal
of otherwise observable losing results. Queues and storage remain bounded.

Pending operations retain typed loans. Conflicting access, owner movement,
finalization, arena reset/rewind/drop, and invalid crossings are rejected.
A movable Operation owns its buffer or retains independently owned backing.
Caller-borrowed IO is allowed only through a paved suspending call whose stable
callee request and caller loan remain retained until native drain. Raw
stack/frame views without that retained-backing proof cannot cross await.
Registered IoBuffer is the stable-backing surface, not a promise of OS pinning.

A closure's captured environment lives in its function's frame. A closure
expression whose environment may stay live across an await, through any carrier
(a local, a field, a container, a call result), keeps it in one frame slot of
its own. A closure expression that runs again while an environment it created
earlier is still held across an await cannot keep both in that slot: SEM349 at
the await names the value that holds it (ERA1 A24). Outside that case one slot
per expression serves every execution whose earlier environment is no longer
used, so a loop that creates and uses a closure per iteration does not grow
the stack (A23); an expression whose earlier environments stay in use gets
storage per execution.

Local execution is NoSend by default. NoSend forbids relocation to another
execution context but may survive local suspension when the executor preserves
that context. ThreadLocal instead means native OS-thread affinity and may cross
suspension only under a same-thread-resume guarantee. Cross-context movement
requires Send.
Worker topology is runtime configuration, not language semantics. Blocking
foreign work uses explicit BlockingExecutor; selected audited native-provider
pumps may isolate native submission under the same existing Blocking facts.
No provider silently falls back or runs unknown/blocking submission on a worker.

Native OS threads are distinct structured resources. Thread.Scope joins all
scoped children; unscoped Thread.Spawn accepts only owned independent crossing
captures. Thread handles are obligations and never detach when discarded.
Join and Std.Sync acquisition are Blocking and require an explicit boundary in
a suspending runtime context.

Scoped borrowing is preferred for child work. Long-lived work may transfer a
retained `Shared[T]` claim; a Shared-backed view crosses await only while the
frame retains a strong claim and applicable backing/crossing facts permit it.
Send is required only when execution actually relocates across contexts.

There is no async destructor or await in defer. Graceful async Finish/Stop is
explicit consuming behavior. Canonical cleanup remains Direct and infallible.
HIR/MIR preserve execution, ownership, cancellation, and operation loans until
specialization and primitive lowering.

Every timeout is a matching-domain monotonic Deadline. DeadlineElapsed remains
distinct from cancellation, typed failure, success, panic, and trap. Runtime lock,
channel, semaphore, signal, and timer cancellation requests retain their loans
and ownership until terminal drain; no race may lose a lock, message, permit,
or waiter.

Runtime.WithDeadline is the explicit lexical cancellation boundary; Until
methods instead produce timeout data. Shield masks task cancellation observation
while its action is active, including requests from nested WithDeadline, and
never prevents native terminal drain. Both control boundaries remain suspending
after Direct action specialization and invoke their committed action once.
Ordinary Direct call/await erasure remains unchanged. Runtime public semantics
and its declaration inventory own the exact signatures and outcome policies.
Host-bound values retain generative backing/nonescape relations through aggregates
and captures even when their nominal type omits the host parameter.

One-shot foreign completion callbacks use Operation/ExternalCompleter. Their
buffers, context, and registration loans live until terminal completion or
cancellation drain. A raw C call is Direct even when its independent Blocking
fact requires explicit BlockingExecutor or selected audited provider-pump policy.
Operation is MoveOnly/MustDrop. Await consumes after terminal drain;
CancelAndDrain requests cancellation then consumes after drain. Direct
infallible Abandon transfers completion ownership and every pending loan to a
surviving runtime containment owner, never releases them. Unused,
cancel-then-drop, failure, cancellation, and Panic exits retain one owner. Trap
is fatal and offers no continuing ownership state.
ExternalCompleter is MoveOnly/MustDrop producer authority: generated/runtime
code proves exactly one consuming Complete or AbandonAfterDrain. Registration
failure may abandon before handoff; cancellation may abandon only after the
foreign operation is terminal and drained. A callback that never reaches a
terminal protocol keeps the Operation unresolved rather than releasing loans.

Implementation boundary (BORROW-QUALIFICATION-001): today's value-backed
Operation and its public completer do not establish genuine pending native
containment. The latent Abandon corpus pin uses a completed, ready value holding
a span and checks current admission only. It cannot prove release or transfer of
a pending runtime loan. BA15 keeps such a loan in the surviving containment owner
until terminal drain; implementing pending work must add the rejecting
owner-write counterpart. Raw views of an unpinned suspending function's own frame
remain rejected with SEM349; future stable-frame facilities are not supplied by
the value model.

Panic is a controlled safe-language containment exit. Compiler/runtime-owned
propagation runs statically known `use`/`defer` cleanup through every exiting
safe frame and may become a `Panicked`
outcome at Scope, Supervisor, Operation, or another declared containment
boundary. It never unwinds across C. Trap is an abrupt low-level fatal exit with no frame-cleanup promise;
an in-process runtime never converts it to a resumable child result and instead
terminates the declared trap domain, normally the process.

## Phase-6 admission under final Normal Buk

Async Core is dependency-blocked until the mandatory post-Phase-5 ergonomics
reconciliation is validated. The runtime semantics above are unchanged by that
source migration; Phase 6 simply starts on the final normal-source boundary.

Final async/runtime source follows these rules:

- an API that creates/returns new owned storage uses the dedicated
  StorageDestination parameter role from
  [source-ergonomics](source-ergonomics.md), not allocator-specific lexical
  `using`;
- genuine non-storage lexical capabilities such as Runtime/IoAuthority/
  Discharge may still use `using` where their owning docs require deterministic
  lexical capability selection;
- suspending custom Iterators use the same sealed exact Iterator conformance
  inference as Direct Iterators; execution and ItemRelation are inferred/projected
  independently when uniquely proven;
- body-bearing retained-buffer/Operation relations are inferred; bodyless
  boundaries use the finite normal relation presentation or exact atoms;
- principal local generic call inference may remove uniquely determined type
  arguments but cannot infer execution mode, crossing authority, HKT constructor
  identity, or runtime erasure through global search;
- normal suspending functions continue returning their semantic result directly;
  no Future/Task/Promise/Poll wrapper appears. The separately accepted future
  [generator form](generators.md) produces Iterator, not an async return wrapper;
- `Operation` remains restricted to real already-started split-phase completion;
- one Iterator remains the stream surface and `await for` remains the one
  possibly-suspending loop form;
- structured Scope/Child ownership, cancellation/drain, Select/DrainSet, and
  NoSend/ThreadLocal semantics are unchanged.

`std/runtime-async.md` examples and Foundation signatures are reconciled to
these final source rules. Future runtime documentation may not copy
pre-migration allocator-specific `using` spelling merely because it existed in
early design examples.

## Future generator execution boundary

[CORE-GENERATOR-001](generators.md) separates the Direct, infallible inline
factory from deferred Next execution. Yield alone is not async; await and the
existing execution contract govern Next. Direct specialization erases async
scheduling, not persistent iterator state. Pending Next reuses this owner's
resume ABI, operation loans, cancellation/drain and containment law; it cannot
free a parked frame while a child still owns its backing. This is designed
future integration, not broader async implementation evidence.

## Accepted machinery and evidence boundary

[Runtime machinery](../std/runtime-machinery.md) fixes task/root lifetimes,
pre-commit task-region reservation, task-local FrameBudget exits, permanent
notification headers, producer/consumer quiescence, bounded LeafLock regions,
registration retirement and platform providers. AT1 accepts this contract and
AT2–AT8 amend it; capability ledgers continue to distinguish implemented slices
from design.
Scope slots recycle after Join or deferred event delivery. NoSend/ThreadLocal
cleanup remains on a proven legal lane through containment. A0 protocol models
and per-target native qualification are mandatory before implementation claims.
