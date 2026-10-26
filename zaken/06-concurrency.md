# 06 — Async and concurrency: Go-easy, Buk-safe

Design inputs: Buk's colorless execution inference
([language/async-execution.md](../language/async-execution.md)) — one
of Buk's best ideas — plus structured concurrency (Trio/Kotlin/Swift
lineage), Go's runtime ergonomics, and Rust's data-race freedom
*without* `Send`/`Sync` as user-asserted traits.

## 1. No function color

There is no `async fn`. Whether a call may suspend is an inferred
fact, checked by the compiler and queryable by agents
(`zaken explain fn:load` prints *may-suspend: yes, via fs.read*).
Suspension points are spelled `await` where the inference says a call
can actually suspend (Buk EXEC-ERGO rule: `await` only where possible;
a spurious `await` is a lint with a delete-fix).

```zaken
fn fetch_all(rt: Runtime, urls: view[text.View]) -> List[Page] fails NetError {
    let shared = Mutex.new(List[Page].new(rt.alloc))   // shared by Look: the Mutex is the sync owner (§3)
    scope {
        for u in urls {
            spawn {                            // child of this scope, only here
                let p = try await rt.net.get(u)   // try + await: both costs visible
                shared.with |change pages| pages.push(p)
            }
        }
    }   // scope exit = all children done (or cancelled and drained)
    return shared.into_inner()
}
```

Children capture `shared` by Look and mutate only inside `Mutex.with`.
Capturing a plain `var` list by `change` in two children is a compile
error — that rejection *is* the data-race freedom claim, not a lint.

Why colorless is safe here when it worries people elsewhere: surprise
suspension matters when it yields while invariants or locks are held.
Zaken answers structurally: a `change` loan must not be live across a
suspension unless its contract says `NoSuspend`-free (a boundary fact
from [03-language.md](03-language.md) §5); holding a std lock across
`await` is a located diagnostic; and suspension facts are part of the
public contract, spelled in `.zki`. Color moves from syntax (viral,
uninformative) to facts (checked, diffable).

## 2. Structured scopes only

- `scope { … }` owns every child it spawns. There is no detached
  spawn, no global executor handle, no fire-and-forget. Long-lived
  services are a `scope` in `main` — the lifetime is lexical because
  it *is* the process lifetime.
- Failure policy is explicit per scope: `scope` (first failure
  cancels siblings, then propagates) or `scope.collect` (all run;
  failures aggregate into a list for inspection). No silent
  swallowing, no unsupervised task death (Erlang supervision is a
  std pattern `[E3]` built on `collect` + restart, not a runtime
  magic).
- Cancellation is **drain**: children observe cancellation at their
  next `await` (or an explicit check), run their `defer`/`onfail`
  cleanup, and exit. Cancellation is never a failure value and never
  abandons a `must_drop` obligation — the compiler checks suspension
  points for live obligations exactly as it checks returns.
- `select` over channels/awaitables is a std construct with fair
  scheduling; ties are unspecified but starvation is bounded by
  contract.

## 3. Data-race freedom, derived — never asserted

- A value crosses a task/thread boundary only by `take` (move), by
  being immutable (`Copy` or frozen `Shared[T]`), or inside a
  synchronization owner (`Mutex[T]`, `Channel[T]`). A `change` loan
  never crosses. These follow from the ownership types themselves:
  there is no `unsafe impl Send`, no marker-trait assertion a human
  can get wrong at 3 a.m.
- Shared mutable state therefore has exactly two spellings — message
  or mutex — both library types whose `change` access is scoped by
  construction (`Mutex.with |change v| …`).
- Threads are std (`std.thread`), used by the runtime and by
  CPU-bound pools. The language promises the same rules on threads as
  on tasks; the runtime is free to run a scope single-threaded,
  work-stealing `[E3]`, or pinned, without program changes.

## 4. The runtime is a library; there is exactly one

- Stackless state machines, one std scheduler, IO backends per
  platform (poll/epoll/IOCP/io_uring `[E3]`). No competing executors
  (the Rust fragmentation tax), no GC'd green threads with hidden
  stacks (the Go cost model), no runtime in every binary beyond the
  linked std runtime.
- `fn main(rt: Runtime)` receives the runtime as a value: allocator,
  IO, clock, args. Tests inject a deterministic runtime (virtual
  clock, scripted IO) *without* recompiling the program — agents can
  replay a failing interleaving from its seed.
- Blocking legacy/FFI calls run on a declared blocking pool
  (`rt.blocking { … }`); blocking the scheduler is a diagnostic the
  facts API can see (`may-block` on externs is part of their treaty).

## 5. What agents get

Concurrency is where agents most need facts, because interleavings do
not fit in a diff. `zaken check` emits, per function: may-suspend
sites, loans live across them, scope tree, channel endpoints and
their types, `may-block` leaves. `zaken test --seed N` replays the
scheduler deterministically. A data race is a *compile* error class,
so the agent's loop is: edit → check → located witness → ranked fix —
the same loop as for types and borrows.

## 6. Era honesty

E1: single-threaded cooperative scopes + channels + timers (enough
for CLIs, servers with async IO on one core, generators-as-structs).
E3 adds the work-stealing multi-thread runtime and platform backends;
E1 programs recompile unchanged. Buk's own async sprint plan (eight
slices, still queued) is the evidence that runtime breadth is its own
programme — Zaken sequences it after the language it serves exists.
