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

`None` reports exhaustion for that advancement; ordinary loops stop on it.
Iterator does not promise fused exhaustion: an explicit later Next may still
produce an item. Failure uses `Iterator.Error` and likewise does not universally
terminate the iterator. `for` requires a Direct Next. `await for` accepts Direct, Suspending, or unresolved Selectable Next,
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
`.StableShared`, `.SharedLend`, `.ExclusiveLend`, `.ExclusivePartition`, and
`.Forwarded`. ExclusivePartition is an accepted future addition under
CORE-ITER-PARTITION-001; this list is not an implementation inventory. There is no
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
- `.ExclusivePartition` transfers a fresh exclusive sub-place of the source,
  retains source backing and proves disjointness from all still-live yielded
  parts and the iterator's remaining authority. Later Next does not invalidate
  earlier items; ordinary source invalidators remain. Admission is governed by
  [the partition proof](#exclusive-partition-iteration), never by item type alone.

Conformances normalize their exact descriptor; generic consumers use it without
lifetime parameters or runtime data. Each loop iteration applies ordinary NLL
so a lending item must expire before the next conflicting `Next`. Canonical
uses are ranges and consuming iteration for `.Independent`, `List[T].Iter()`
and `Span[T].Iter()` for `.StableShared`, reusable-buffer producers for
`.SharedLend`, and reusable mutable buffers for `.ExclusiveLend`. The accepted
target for contiguous collection Mut is `.ExclusivePartition` once its proof
and migration pass; existing lending evidence does not establish that target.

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
files.DischargeWith(|take file: File| file.Close());
```

`DischargeWith` accepts only the iterator's declared Direct, infallible,
compiler-proven panic-free/trap-free policy. Without one, early/fallible exit
is rejected
and the residual transfers outward. Cancellation retains it in the draining
owner. Panic runs controlled iterator cleanup; Trap is fatal and does not
unwind the trapped frame. Collections never silently
recursively finalize remaining resource elements.

Until the opaque consuming-iterator type lands, `List.IntoIter` and
`OwnedArray.IntoIter` return the collection itself. Every view, index, `Set`
and pointer of a partly consumed iterator covers only its remaining elements,
and `Capacity`, `AddReserved` and `Reserve` measure from the first remaining
element: an element already moved out by `Next` is never visible or
overwritten again.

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

func ProcessAll[I](take iterator: I)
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

S11 admits Copy-item List Collect. Omitted Collect failure is MergeFailure of
iterator Error and List construction/growth AllocError, with Never/E reductions.
The design name CollectError refers to that merge; this slice does not introduce
a distinct public `CollectError` type. The partial target and the residual
source are disposed as the next paragraph states; every mechanism it admits is
Direct, infallible, panic-free and trap-free. No anonymous union, implicit
conversion, or hidden recursive element destruction is introduced.

`Collect` consumes its source (`take self`). A `use`-bound source may be
passed: the take-self call disarms the caller's cleanup on that path, as for
any Take transfer. Before successful call entry the caller keeps
responsibility for the source; after entry `Collect` owns it on success, typed
failure, cancellation and Panic, and disposes the residual source exactly once
on every exit, success included. The residual source and, on every failure
edge after construction, the partial destination are each disposed through a
verified existing mechanism for their type: none for an obligation-free type,
the type's statically known `@cleanup`, or an explicit `Discharge` policy
(`Discharge[Self]` for the residual source). An item discharge policy lets the
destination discharge its items; it does not by itself prove that the
destination is disposed. A source or destination with none of these
dispositions is rejected at the call. Every item the source yields is
transferred into the destination before the next failure point, so each item
is owned by exactly one of them at every point: construction failure,
reservation failure, source failure, success, Panic and cancellation after
entry all dispose every owner exactly once.

Adapters are ordinary structs and statically specialized. MIR may fuse them
only after proving identical item order, invocation count, failure precedence,
ownership/discharge, backing, execution, and allocation behavior.

### Gated explicit output-error selection

S11 admits local labeled `Error = E` selection for Map and Collect. The spelling
below is the production Copy-item surface. Resource/lending materialization
remains S13. Independent combined review remains deferred; the author
ergonomics check and [S11 acceptance](../roadmap/history/s11-iterator-collect-acceptance.md)
record the executable gate.

```buk
let records = lines
    .Map[Error = ImportError](ParseRecord)
    .Collect[List[_], Error = ImportError](in: storage);
```

Error must be a real labeled generic parameter on the selected operation. With
explicit E, each contributing failure is Never, identity E, or exactly one
eligible direct consuming From into E under [failure](failure.md). Never needs
no conversion and does not erase the explicitly selected published E. Map
adapts upstream Next and callback failures; Collect adapts iterator and its
actual target-construction failure. The latter is not necessarily AllocError:
incoming rejected owners require valid disposition or intact payload transport.

Omission preserves the strict MergeFailure rules above. Neither
the enclosing function's fails, expected result nor an earlier adapter chooses
E implicitly. A later incompatible adapter needs its own explicit choice.
Named callable types remain unchanged; adaptation is local to their failure
continuation. Result items, including attempt outcomes, remain data.

Laziness, evaluation order, partial target/residual cleanup and backing are
unchanged. Argument/source construction failures occur immediately; the selected
lazy conversion runs only on a corresponding failed advance. MapError/catch
remain the policy road for enrichment, recovery and role-specific translation.
There is no common-error search, conversion chain, anonymous error tree or new
Iterator family. MustDrop item Collect and residual lending stay in S13.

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
    Current: i32;
    End: i32;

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

This sealed-inference reconciliation adds no generator implementation. The
2026-09-16 [generator amendment](generators.md) separately accepts a future
yields/yield source form producing this same Iterator, under CORE-GENERATOR-001.
AsyncIterator, LendingIterator and parallel protocols remain excluded. Mutable
collection traversal stays:

```buk
for item in values.Mut()
{
    Normalize(change item);
}
```

There is no `for change` syntax. The owner has now selected adapter authoring
boilerplate as the generator consumer; its separate gate must prove net source
reduction and full outcome/ownership equivalence. Manual Iterator authoring
remains valid and no language implementation is claimed by that amendment.

## Exclusive partition iteration

CORE-ITER-PARTITION-001 completes the existing authenticated partition hook in
S13 after callable result contracts. The use case includes retaining two mutable
elements in ordinary sequential code; no parallel runtime is a prerequisite.
Native arrays, SmallList, OwnedArray, List and MutableSpan Mut use this stronger
contract only after their common contiguous partition proof is implemented.
Pool.Mut follows with the Pool gate. Reusable-buffer producers remain lending.

Next splits authenticated remaining authority, returns a fresh part and stores
only the complement. All paths preserve that invariant: repeated calls,
backedges, None, failure, early exit and adapter state changes cannot reconstruct
the original span, revisit a yielded index or reset into surrendered storage.
Live items stay disjoint from one another and from future iterator access.
Ending the iterator does not release backing still required by escaped items.
Conflicting source mutation, growth, removal, reset or release requires the
relevant iterator and item loans to end under ordinary NLL.

Sealed Iterator inference selects this descriptor only from authenticated
split/partition operations and a proved state transition. A MutView return alone
proves neither partition nor lending; the complete actual relation is checked.
The public protocol transfer contract instantiates finite Disjoint facts for
live items, without public provenance IDs or a user theorem language. Extend
existing HIR/MIR, substitution, projection, invalidation and API-diff owners;
checking one split pair is insufficient to prove successive yields.

Adapters preserve the proof or publish their weaker actual contract; they never
duplicate an exclusive item or strip external backing. Collecting partitioned
items retains source and destination backing and any ordinary ownership policy.
Collecting next-call-invalidated lending views still rejects. Partition does
not imply Send, Share, suspension safety or automatic parallel execution.

Acceptance includes two retained items, consumed iterator with live items,
duplicate-yield/reset counterexamples, source growth/release, zero-sized elements,
generic adapters, source-free/native parity and forged HIR/MIR descriptors.
ChunksMut can follow this primitive in the range consumer; SplitMut awaits its
predicate/failure contract. Shared Windows retains StableShared. These extra
adapters are consumer work, not prerequisites of S13.

## Range iteration

The [range value contract](arrays.md#range-values-and-slice-expressions) is
implemented. Range.Iter produces a distinct mutable
state iterator with Item=T, Error=Never, and independent items. Direct for-range
loops select that Iter by the existing compiler-known collection-loop rule;
they do not require IntoIterator, generator implementation or another Iterator
family. The later generator source form has its own gate.

Rev reverses the finite sequence; StepBy takes a strictly positive usize stride,
with zero producing controlled Panic. Applying these adapters in different
orders follows ordinary sequence composition. Signed element domains do not
make negative strides legal. Inclusive maximum endpoints terminate before an
increment would overflow; reversed empty intervals never decrement a minimum.
Advance uses checked remaining-distance logic rather than overflowing endpoint
arithmetic. The consumer must prove these cases natively and source-free.

Fusion and bounds-check elimination remain measured optimization of ordinary
lowered loops. No special MIR range family is required for source admission.
