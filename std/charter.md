# Standard Library Charter

This document owns Std API law. Package placement is owned by
[package architecture](package-architecture.md).

## Laws

1. One canonical public name per operation.
2. Recoverable procedure failure uses fails E; Result stores data.
3. Absence uses Option; caller bugs and safe invariant violations Panic. Trap is
   reserved for abrupt low-level fatal termination.
4. New ownership selects `in:`. Existing owners/views receive ordinary Change
   authority; `into:` applies when the API declares a caller-owned storage destination.
5. Allocating owners capture storage once; no global/default allocator.
6. No public Try twin merely to signal fallibility.
7. Views are the algorithm substrate; collections share iteration vocabulary.
8. Semantic resource owners use one @cleanup and normally use; graceful finalization is
   explicit consuming behavior.
9. StorageReclaim automatically releases backing and never performs semantic
   resource cleanup; resource containers use an explicit captured Discharge[T].
10. No hidden heap fallback, async runtime, scheduler, pool, or blocking.
11. Every public symbol has docs and a compiling example.
12. Projected API grammar is mechanically linted.

Canonical verbs are Create, Clone, ToOwned, Parse, From, As*, To*, Get, GetChecked,
Find, Add, Set, Remove, Reserve, AddReserved, Iter/Mut, Read/Write, and
Finish/Commit/Stop. A method is preferred with a natural receiver; otherwise a
module function owns the concept.

    func Load(
        path: Path,
        limits: JsonLimits,
        in storage: Allocator,
    ): Config fails LoadError
    {
        let bytes = File.ReadAll(path.AsView());
        return Json.Deserialize(bytes.AsSpan(), limits: limits);
    }

    let owned = view.ToOwned(in: arena);
    Json.Write(value, change writer, limits: limits);

Reserve establishes capacity; AddReserved is noalloc and panics if the
programmer violates the known-capacity invariant.

Views and iterators are static/noalloc until a materializer names storage:

    let active = users.Iter()
        .Filter(|user| user.Active)
        .Collect[List[UserView]](in: arena);

The iterator vocabulary is Iter, Mut, IntoIter, Map, Filter, FilterMap, FlatMap,
and Collect. Copy is structural; Clone duplicates owned data, ToOwned detaches
a view, and Retain acquires the same Shared identity.

Resource-bearing collections discharge elements explicitly with Pop/Remove,
Drain, or the one reviewed generic Discharge[T] fallback captured at
construction. StorageReclaim is compiler-owned and separate. Allocator choice
never makes String/List/Box/builders semantic MustDrop.

Minimal entry needs no allocator. A process that allocates declares the root
capability explicitly:

```buk
export func Main(args: Args, in storage: Allocator): i32 fails StartupError
{
    return Run(args);
}
```

Generated startup supplies the System-backed process-root Allocator to that
declared StorageDestination parameter. It is not global, and ordinary APIs have no System
fallback.

The API linter rejects aliases/duplicates, Try twins, routine Result control,
unowned allocation, inconsistent absence/failure, missing storage capture,
hidden resource minting/destruction, missing docs, and package-DAG violations.

Text admits no Length/index aliases, comparison matrix, ambient locale,
eager-interpolation String, runtime static-format parser, builder ToString, or
hidden comparer state. Build is the one consuming builder finalization;
String.Format is the one owned interpolation materializer. Linguistic behavior
is explicit optional Globalization data, never ordinary String policy.

Temporal APIs admit no catch-all DateTime, ambient clock/zone/locale, implicit
local-to-Instant conversion, wall-clock timeout, unversioned TZDB replay, or
hidden calendar adjustment. Concurrency admits no user-asserted crossing,
hidden detach/pool/blocking, lock guard across await, ownership-losing channel,
unbounded default queue, broad RefCell, safe raw atomic pointer, default/invalid
atomic order, or claim of universal deadlock/logical-race freedom.
