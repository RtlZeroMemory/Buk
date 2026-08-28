# Buk Iteration

This document owns Buk's one colorless Iterator protocol, loop selection,
ownership modes, adapters, failure composition, materialization, and the
post-Phase-5 sealed conformance-inference rule.

```buk
export interface Iterator
{
    type Item;
    type Error = Never;
    relation ItemRelation = .Independent;
    func Next(change self): Option[Self.Item] fails Self.Error suspends
        [applies(Self.ItemRelation, result.Some, self)];
}
```

`None` means exhaustion; failure uses `Iterator.Error`. `for` requires a Direct
Next. `await for` accepts Direct, Suspending, or unresolved Selectable Next,
permits suspension, and erases its machinery after a Direct specialization.

## Ownership and loops

```buk
for user in users { Read(user); }          // compiler-known shared iteration
for user in users.Mut() { user.Enabled = false; }
for file in take files { Consume(take file); }
await for packet in socket.Packets() { Process(packet); }
```

`ItemRelation` is a compile-time descriptor over the closed public boundary
relation algebra. Its canonical source presets are `.Independent`,
`.StableShared`, `.SharedLend`, `.ExclusiveLend`, and `.Forwarded`. There is no
`.Borrowed`: it is underspecified and rejected. Descriptors contain no runtime
data, and their serialized/hash identity is the normalized finite relation
truth rather than source spelling.

- `.Independent` adds no item-to-iterator borrow or backing relation.
- `.StableShared` adds a shared borrow from the Iterator's authenticated source
  closure and backing from its authenticated backing closure. A later
  `Next(change self)` does not itself invalidate the item; ordinary source
  invalidators still do.
- `.SharedLend` adds the same shared borrow/backing relations plus invalidation on the
  next successfully activated conflicting Change of the Iterator. Reservation
  or failure before successful entry does not activate Change.
- `.ExclusiveLend` adds an exclusive borrow from the authenticated source
  closure, backing from the authenticated backing closure, and invalidation on
  the next conflicting Change. NLL must end the item's liveness before that
  Change can activate.
- `.Forwarded` introduces no authority. HIR/MIR must authenticate and normalize
  it to the exact relation already carried through the Iterator layer before
  public projection or final specialization. Opaque or unauthenticated
  forwarding fails closed.

Conformances normalize their exact descriptor; generic consumers use it without
lifetime parameters or runtime data. Each loop iteration applies ordinary NLL
so a lending item must expire before the next conflicting `Next`. Canonical
uses are ranges and consuming iteration for `.Independent`, `List[T].Iter()`
and `Span[T].Iter()` for `.StableShared`, reusable-buffer producers for
`.SharedLend`, and `List[T].Mut()` and `MutableSpan[T].Mut()` for
`.ExclusiveLend`.

`Iter` yields shared `View[T]`, `Mut` yields exclusive MoveOnly `MutView[T]`,
and `IntoIter` consumes its source and yields owned `T`. Custom providers use
these explicit methods; direct collection loops are compiler-known sugar only.
There is no Copy-dependent change of item ownership.

A non-resource IntoIter may have ordinary residual cleanup. A resource-bearing
IntoIter is MustDrop. Direct consuming loops require exhaustive transfer on
every controlled exit. Otherwise the programmer must name and later
return/transfer the residual, or select a reviewed element-discharge policy:

```buk
let files = take files.IntoIter();
while files.Next() is .Some(file)
{
    Consume(take file);
}
files.DischargeWith(|take File file| file.Close());
```

`DischargeWith` accepts only the iterator's declared Direct, infallible,
compiler-proven panic-free/trap-free policy. Without one, early/fallible exit
is rejected
and the residual transfers outward. Cancellation retains it in the draining
owner. Panic runs controlled iterator cleanup; Trap is fatal and does not
unwind the trapped frame. Collections never silently
recursively finalize remaining resource elements.

## Adapters

Canonical lazy adapters are:

```text
Map Filter FilterMap FlatMap MapError
Take Skip TakeWhile SkipWhile
Enumerate Zip Chain Inspect Scan Copied
```

Terminals are `Fold`, `Reduce`, `Find`, `Position`, `Any`, `All`, `Count`,
`Min`, `Max`, `ForEach`, and `Collect`. Adapter construction is static and
noalloc; each Next joins upstream and callback effects, allocation, execution,
backing, and capture facts. Operations inherently requiring storage—sorting,
grouping, buffering, lookup construction, or set-backed `Unique(in: ...)`—name
their destination.

Every adapter forwards or composes `ItemRelation`; it cannot erase backing,
invalidators, generation bounds, NoSuspendWhileLive, or crossing requirements.
Lazy `FlatMap` rejects
an inner iterator that borrows a movable outer item while the adapter stores and
moves both. It is admitted only when the inner iterator uses stable external
backing, the outer item has an independently stable address, or explicit stable
storage is supplied. The diagnostic directs callers to stable materialization
or an explicit loop; Buk does not add Pin to rescue self-referential adapters.

Failure composition is the strict `MergeFailure[A,B]` relation:
`Never/E -> E`, `E/Never -> E`, and `E/E -> E`. Other pairs diagnose.
`MapError` is the sole iterator-error mapping adapter; ordinary `catch` maps a
callback error.

```buk
let records = lines.Iter().Map(|line| ParseRecord(line));

let parsed = source
    .MapError(|error| AppError.Io(error))
    .Map(|bytes| Parse(bytes) catch
    {
        error => fail AppError.Parse(error),
    });

func ProcessAll[I](take I iterator)
requires I: Iterator[Error = Never]
{
    await for item in iterator { Process(item); }
}
```

## Collection

`Collect` is the sole materializer. Its target is a concrete collection type or
an expected-type-selected constructor application; allocating targets receive
explicit/forwarded storage under the memory owner.

```buk
let ids = users.Iter()
    .Filter(|user| user.Active)
    .Map(|user| user.Id)
    .Collect[List[_]](in: arena);

let inferred: List[UserId] = users.Iter()
    .Map(|user| user.Id)
    .Collect(in: arena);
```

`Collect` remains an Iterator terminal/member surface. There is no parallel
free `Collect(source, ...)` normal form. After principal generic inference lands,
expected target type removes redundant explicit target arguments where unique.

Failure is the named `CollectError[IteratorError, TargetError]` with Never/E
reductions. For MustDrop items, Collect requires reviewed Direct, infallible,
panic-free/trap-free discharge policies for both partial target and residual
source;
otherwise an explicit owned loop is required. No anonymous union,
implicit conversion, or hidden recursive element destruction is introduced.

Adapters are ordinary structs and statically specialized. MIR may fuse them
only after proving identical item order, invocation count, failure precedence,
ownership/discharge, backing, execution, and allocation behavior.

StringView.Runes/RuneIndices/Graphemes/GraphemeIndices use this Iterator with
`Error = Never` and Direct execution. Offsets/ranges are bytes; Grapheme items
borrow the source. Valid UTF-8 is established before iteration, so Utf8Error
never enters adapter failure merging.

Parallel iteration is an explicit capability-consuming semantic plan over this
same Iterator, not a second protocol or implicit execution mode. It names a
bounded ParallelExecutor, preserves item ownership/backing/residual rules, and
requires verified crossing, effects, partition/disjointness, allocator, and
drain facts. SumOrdered preserves deterministic encounter order;
SumUnordered alone permits scheduler/tree reassociation.

## Design-cemented sealed Iterator conformance inference

The mandatory post-Phase-5 migration makes ordinary custom Iterator authoring
state + one exact body-bearing `Next` + explicit nominal intent:

```buk
struct Range
{
    i32 Current;
    i32 End;

    func Next(change self): Option[i32]
    {
        if self.Current >= self.End
        {
            return .None;
        }

        let value = self.Current;
        self.Current = self.Current + 1;
        return .Some(value);
    }
}

conform Range to Iterator;
```

For **Iterator only**, this empty exact conformance may infer:

```text
Item         <- T from Option[T]
Error        <- E from `fails E`, otherwise Never
ItemRelation <- unique normalized relation of result.Some to iterator/source
Next target  <- exact inherent body-bearing Next
Execution    <- exact selected Next execution contract
```

The rule is admitted only when one exact inherent `Next(change self)` satisfies
the interface, the signature/body is available at the conformance site, every
inferred value has one authenticated principal solution, relation truth is
projectable, and the complete conformance can be serialized source-free. If one
conclusion is ambiguous, source supplies only the minimum missing associated
item; unique conclusions remain inferable.

This is not general associated-item inference. Other interfaces continue to
require non-defaulted associated items explicitly unless a separately designed
sealed protocol proves one unique equation.

Concrete `.Forwarded` cannot survive as opaque projected safety truth: it must
normalize to exact finite relation facts. A generic adapter whose relation is
symbolically dependent on an upstream associated relation projects the real
associated relation application/dependency through its capsule/contract.

A consumer of `.bki` sees the same fully explicit Item/Error/ItemRelation/Next/
execution contract regardless of how little source the implementing package
wrote.

No generator/yield syntax, generator state machine, AsyncIterator,
LendingIterator, or another protocol is added. Mutable collection traversal
stays:

```buk
for item in values.Mut()
{
    Normalize(change item);
}
```

There is no `for change` syntax in this reconciliation. If post-inference real
dogfood still shows material custom-Iterator authoring pain, a future change must
prove a net reduction in source/control semantics before reopening generator or
loop syntax.
