# STD-COLLECTIONS-001: Sprint 5, hashing and collections

| Field | Value |
| --- | --- |
| Lane | S (no compiler work is planned; a compiler gap found here is repaired at its lane G or C owner under the stop rule) |
| Sprint | 5 of 8 in the [Std rewrite plan](../stdlib-rewrite-plan.md) |
| Minimum review tier | C (unsafe Std cores; crossing roles) |
| Pre-review | required after M1 |
| Depends on | STD-MEMORY-001 (Sprint 2: List, String, RawStorage, the test allocators, the leak-check build, and the ProcessSeed and FreshIdentity cells of its M3, which gate M1; through it STD-CORE-001's Key, OrderedKey, Hasher, HashSeed, Bound, Reversed, Debug, forwarding interfaces and FromIterator builder); DERIVE-002 (gates M1: the Debug derive; DERIVE-001's Eq, Hash and Ord derives landed in ERA1, and `@derive(Key)` for user keys comes from STD-CORE-001 M3). Readiness rows of plan §4: DEFAULT-PARAM-001 (M1: the `seed` default of `HashMap.Create`) and VIEW-PLACES-001 (M1: compound assignment and destructuring through views). |
| Unblocks | STD-DATA-001 (needs M1 and M2: JSON object maps and the collection serialization conformances); STD-QUALIFY-001; the Era 1 criterion "groups with a HashMap". No async sprint depends on this sprint (plan §6). |
| Decisions | SR1, SR3, SR8, SR11, SR12, SR13, SR14, SR15, SR18, SR21, SR26, SR27, SR29, SR31, SR32, SR33, SR34; SB8, SB11, SB15; BF-G3, BA8, OD6; D5; P3, P5, P6; W4 |
| Profile | advanced-concurrency |
| Status | proposed |

## Goal

Std gets its complete collection set, written in Buk over Std.Memory's storage:
- HashMap and HashSet: a SwissTable with hashbrown's byte encoding, a
  non-generic core, per-map seeds and borrowed-key lookup through Kernel `Key`;
- OrderedMap and OrderedSet: a B-tree;
- Deque (which is also the FIFO queue), PriorityQueue and BitSet;
- Collect, Clone and Debug for every one of them.

StringMap, today's linear scan, is deleted. The sprint absorbs HASHMAP-001 (M1)
and QUEUE-001 (M3; its `Queue` is dropped by SR27). Their acceptance rows are
inputs to this sprint's acceptance and are never lowered. bsum groups with a
HashMap, which meets the Era 1 criterion.

## Entry criteria

1. **Predecessors.** STD-MEMORY-001 and DERIVE-002's Debug half have landed (DERIVE-001 landed in ERA1). That is the
   whole hard set (plan §5). This sprint needs nothing from STD-SYSTEM-001 or
   STD-TEXT-001:
   - entropy comes through the ProcessSeed cell of STD-MEMORY-001 M3 (SR11);
   - Debug conformances are written against Kernel `Debug`;
   - `Key` comes from STD-CORE-001 M3.
2. **Readiness rows.** No row of plan §4 gates a milestone here. The rows this
   sprint consumes landed before Sprint 1 or Sprint 2 needed them. The probes
   below confirm each one on the base.
3. **Baselines.** STD-HARNESS-001 has pinned the hashbrown, Rust `BTreeMap`,
   `VecDeque` and `BinaryHeap` baselines, and the Abseil `flat_hash_map`
   context baseline if it pins one.
4. **Entry probes.** They run on the base before any production edit. A failing
   probe stops the milestone it names, with the exact blocker recorded (plan
   §7.1). The fix goes to the named owner, never into a Std workaround.

| # | Probe | Gates | Owner if it fails |
| --- | --- | --- | --- |
| P1 | Kernel `Key` has `type Lookup` and `EqualsLookup`; `HashKey` adds `HashLookup[H]`; `OrderedKey` adds `CompareLookup` (SR27). Generated conformances exist for every integer width, `bool` and `Rune`, and tag-only enums get synthesized ones. `@derive(Eq, Hash, Key)` on a struct that holds a String gives `Lookup = Self`. | M1 (OrderedKey: M2) | STD-CORE-001 M3 (the Key derive); DERIVE-001 (Eq, Hash) |
| P2 | `Hasher`, `Hash.Hash[H]`, `DefaultHasher`, `HashSeed.Fixed`, `Fold` and `MultiplyWide` exist; the Kernel cells `ProcessSeed()` and `FreshIdentity()` return values | M1 | STD-CORE-001 M3; STD-MEMORY-001 M3 |
| P3 | A defaulted parameter whose default is a call is evaluated at every call that omits it; named union payloads construct and match | M1 | DEFAULT-PARAM-001 (defaults) and NAMED-PAYLOAD-001 (named payloads), both in readiness bundle (e) |
| P4 | A failure set that names a method generic parameter (`fails AllocError \| E`) binds and propagates | M1 | ERROR-COMPOSE-001 or E2 |
| P5 | OWNER-FACTS-001: a generic opaque with `@cleanup` is MustDrop exactly when its parameters carry obligations; `List[String]` releases every String when it dies, with no `use` (CountingAllocator balanced): this is the owner release this sprint's collections use; a Std owner over raw storage can take the `unique-owner` crossing role | M1 | OWNER-FACTS-001; STD-MEMORY-001 |
| P6 | `try values.Add(take item);` propagates `AllocError` for an obligation-free item (SR31) | M1 | REJECTED-PROPAGATION-001 |
| P7 | RELATION-SOURCE-001's presentations hold on a raw-pointer-backed type: retention `backed_by(self, value)`, `.SharedFrom(self)` and `.ExclusiveFrom(self)` results, and GetDisjointMut's disjointness facts | M1 | RELATION-SOURCE-001 |
| P8 | `opaque Iterator[Item = (View[K], View[V])]` is admitted as the result of a member of a generic opaque, from source and from `.bki` | M1 | OPAQUE-RESULT-001 |
| P9 | A small non-generic Std.Memory function and the `DefaultHasher` members, called from a generic that a consumer package instantiates, inline at O2 | M1 | INLINE-CAPSULE-001 |
| P10 | An unaligned eight-byte load from the raw-pointer family (or `u64.FromLittleEndianBytes` over an eight-byte copy) lowers to one `load i64 … align 1` at O2 | M1 | STD-CORE-001 M2 |
| P11 | Std.Testing's Arbitrary core with recorded seeds and replay; CountingAllocator and FailingAllocator; the SR12 leak-check build for corpus and native runs | M1 | STD-CORE-001 M1; STD-MEMORY-001 |
| P12 | Kernel `Bound[T]` exists; `Reversed[T]` conforms to `OrderedKey` with `Lookup = T.Lookup` and the reversed `CompareLookup` | M2 | STD-CORE-001 M3. If only the conformance is missing, M2 adds it in the Kernel module that declares `Reversed`, its one owner. |
| P13 | A dependent extent `[T; C + 1]` under a const generic parameter `C` | M2 | the typed const owner (S01). Fallback: the B-tree core takes a second const parameter `Edges` and asserts `Edges == C + 1`. |
| P14 | `MutableSpanSource[T]` and its default members (SR32) | M3 | STD-CORE-001 M4 |
| P15 | STD-CORE-001 M5's FromIterator builder passes SizeHint's lower bound to the destination's construction member and calls `ReserveNext` before every `Next`, including the one that ends the source; inside a generic conformance, an unbounded type parameter `K` gets the synthesized no-op `Discharge[K]` | M4 | STD-CORE-001 M5; STD-COLLECT-001 |

**Borrow outcomes** (plan §4, borrow-programme dependencies). E0 lands every
borrow sprint before this sprint starts. A row can still be missing at E0: a
member its sprint ejected, an owner-only decision not ratified, or a facility
outside the qualified scope. A milestone that meets a missing row follows its
rule and records it. This sprint uses them in: M4 Collect targets (BO1, BO2); fallible insertion (BO5); map and set iterators (BO6); OrderedMap node code (BO9: PARTIAL-MOVE-RECLAIM-001).

| ID | Borrow outcome | Owning borrow sprint | If it is missing at E0 |
| --- | --- | --- | --- |
| BO1 | Scratch and allocation backing cannot escape through Change inputs (BA8; C33, SCRATCH-CLAIM-CONTAINER-ESCAPE-001; SEM351, SEM356) | BORROW-CORE-001 | Not optional (soundness). `Collect` over a claim-retaining iterator stays rejected; such an iterator declares a non-independent ItemRelation. |
| BO2 | The proposed Change-input retention source for allocation backing | owner row pending in the borrow programme; its implementing slice is named when decided | BO1's rule applies, and the consuming milestone records the exclusion in its acceptance. |
| BO5 | Sound fallible-Take shapes re-admitted by FALLIBLE-TAKE-RECLAIM-001's `Reclaimed` disposition | BORROW-PRECISION-001 (its owner row prepared by BORROW-BASELINE-001 T1.10) | Std code avoids ThenCommit, FailViaLocal, ChangeParam, UseCleanup, StoreThenReturn, Keep hand-back, ChangeLocalConsume, ThunkIntoResultCallee and mutable-alias retention. A milestone that cannot avoid one is blocked on FALLIBLE-TAKE-RECLAIM-001 and records it. |
| BO6 | Generic forwarding of associated item relations (RR15) | BORROW-PRECISION-001 T4.2 (REPAIR or NEW) | Adapters and iterators over borrowed items stay within the qualified scope; NEW rows keep their design gate. |
| BO9 | BORROW-PRECISION-SURVIVORS-001, EMPTY-CASE-EVIDENCE-001, PARTIAL-MOVE-RECLAIM-001, GENERIC-PANIC-EDGE-001 | BORROW-PRECISION-001 | The milestone uses the qualified shapes and records the blocker; never a Std workaround (plan §13). |
| BO11 | The qualified scope: place lending, views as places, owner indexing, generic iterator item relations, relation facts in source | BORROW-QUALIFY-001 (its assessment) | A facility outside it is built by its readiness slice under that slice's own Tier-C gate. |
| BO12 | The census of false rejections (`roadmap/assessments/borrow-baseline-001/census.json`) | BORROW-BASELINE-001, kept live by every sprint | Before designing around a rejection, cite its census row or add one. |

## Milestones and technical design

### Rules for every collection

- **Placement** (package architecture, SR27). The public types are thin shells
  in `Std.Collections`. The non-generic cores are internal modules:
  `Std.Collections.RawTable` (M1) and `Std.Collections.BTree`
  (M2). Deque, PriorityQueue and BitSet build on `Std.Memory.Storage`'s typed
  element operations and on List. None of these names joins a prelude (SR8), so
  users import `Std.Collections.{HashMap, …}`.
- **Bounds.** Each collection states its key or element bound and the BF-G3
  MustDrop permission once, at type level (OPAQUE-BOUNDS-001):
  `HashMap[K, V] requires K: HashKey + MustDrop, V: MustDrop`. GC5 merges the
  rows into every member and conformance, so read-only members such as
  `HashMap[String, File].Get` admit obligation-carrying elements. Each body
  passes every element value on along every edge, the Panic edge included
  (MP1).
- **Obligations and release** (SR18, SR29). Each collection with element type
  parameters declares `@cleanup DischargeRemaining(take self)`. It is MustDrop
  exactly when its element types carry obligations (OWNER-FACTS-001), so a
  storage-only collection needs no `use`. When an owner dies, its storage is
  released: the table block, every B-tree node, the ring and the element owners
  such as String keys. Release goes through the same owner-release mechanism
  STD-MEMORY-001 gives `List[String]` (probe P5).
- **Policies.** Each collection captures its `Discharge` policies at
  construction, as List does. The compiler supplies the no-op for an
  obligation-free payload.
- **Failure atomicity.** Fallible insertion hands the taken owners back in
  `Rejected` and leaves the contents unchanged. Every reservation happens
  before the first mutation.
- **User code.** Hash, Eq, Key and Ord members, predicates and `create`
  callbacks never run while a structure is in a transient state. There are two
  guarded exceptions: Hash during an in-place rehash (M1) and Compare during a
  heap sift (M3).
- **Broken laws.** A Key, Hash, Eq or Ord conformance that breaks its law can
  make lookups miss or keep logical duplicates. It never causes undefined
  behavior: no unsafe invariant depends on a user law. Probes terminate because
  Empty slots always remain, and every tree descent is bounded by the height.
- **Order.** The iteration order of a hashed collection is never a contract
  (SR13). Goldens and parity outputs never print a hashed collection in table
  order.
- **Named constants** (D5): `GroupWidth` = 8, `EmptyControl` = 0xFF,
  `DeletedControl` = 0x80, `TagShift` = 57, `HighBits` = 0x8080808080808080,
  `LowBits` = 0x0101010101010101, `LoadDenominator` = 8, `NodeCapacity` = 11,
  `WordBits` = 64, and `FreshSeedMultiplier` (an odd constant taken from
  foldhash's `ARBITRARY` set, cited beside it).
- **Unsafe placement** (SR26). Std.Memory's manifest lists
  `Std.Collections` (typed slot and node access in the shells),
  `Std.Collections.RawTable` and `Std.Collections.BTree` under
  `[unsafe] modules`. Each `unsafe "reason"` block names its invariant (an
  initialized full slot, bounds, alignment, exclusive access) and where that
  invariant is established.

### M1. HashMap and HashSet

**Signature table.**

The Kernel protocol this milestone consumes is restated here for
self-containment. STD-CORE-001 M3 owns its text and its facts.

```buk
export interface Key requires Self: Eq
{
    type Lookup;
    func EqualsLookup(self, key: Self.Lookup): bool;
}

export interface HashKey requires Self: Key + Hash
{
    func HashLookup[H](key: Self.Lookup, change hasher: H) requires H: Hasher;
}

export interface OrderedKey requires Self: Key + Ord
{
    func CompareLookup(self, key: Self.Lookup): Ordering;
}
```

Laws (SR27), for `k: K` and `q: K.Lookup`:
- **L1.** `k.EqualsLookup(q)` holds exactly when `q` denotes a key equal to `k`.
- **L2.** When L1 holds, `K.HashLookup(q, change h)` makes exactly the writes
  that `k.Hash(change h)` makes, into any hasher.
- **L3.** `k.CompareLookup(q)` agrees with `Ord.Compare` between `k` and the key
  that `q` denotes.

Added to `Std.Kernel`, inside HashSeed's declaration (STD-CORE-001 M3's module):

```buk
export func Fresh(): HashSeed;
```

Added to `Std.Text`, the owner of String (coherence allows the head's
package):

```buk
conform String to Key
{
    type Lookup = StringView;
    func EqualsLookup(self, key: StringView): bool;
}

conform String to HashKey
{
    func HashLookup[H](key: StringView, change hasher: H) requires H: Hasher;
}
```

If STD-MEMORY-001 did not declare `String: Eq` and `String: Hash`, M1 adds them
beside it, each forwarding to the view's conformance. `String: OrderedKey`
comes in M2.

Added to `Std.Collections`:

```buk
export opaque HashMap[K, V] requires K: HashKey + MustDrop, V: MustDrop
{
    // Create never allocates and never fails; WithCapacity reserves (SR39).
    export func Create[DK, DV](
        seed: HashSeed = HashSeed.Fresh(),
        in storage: Allocator,
        using keyDischarge: DK,
        using valueDischarge: DV,
    ): HashMap[K, V] requires DK: Discharge[K], DV: Discharge[V];
    export func WithCapacity[DK, DV](
        capacity: usize,
        seed: HashSeed = HashSeed.Fresh(),
        in storage: Allocator,
        using keyDischarge: DK,
        using valueDischarge: DV,
    ): HashMap[K, V] fails AllocError requires DK: Discharge[K], DV: Discharge[V];

    export func Count(self): usize;
    export func IsEmpty(self): bool;
    export func Capacity(self): usize;
    export func Reserve(change self, additional: usize) fails AllocError;
    export func Clear(change self);

    export func Get(self, key: K.Lookup): Option[View[V]];
    export func GetMut(change self, key: K.Lookup): Option[MutView[V]];
    export func ContainsKey(self, key: K.Lookup): bool;
    export func GetDisjointMut[const N: usize](change self, keys: [K.Lookup; N]): [MutView[V]; N]
        fails DisjointKeyError;

    export func Add(change self, take key: K, take value: V)
        fails Rejected[(K, V), MapAddError];                   // a new key only
    export func Set(change self, take key: K, take value: V): Option[V]
        fails Rejected[(K, V), AllocError];                    // insert or replace; the old value
    export func GetOrInsert(change self, take key: K, take value: V): MutView[V]
        fails Rejected[(K, V), AllocError];                    // the key as stored
    export func GetOrInsertWith[E](
        change self,
        key: K.Lookup,
        must_drop func take create(): (K, V) fails E,
    ): MutView[V] fails AllocError | E;                        // a borrowed probe; the owned key is made on a miss

    export func Remove(change self, key: K.Lookup): Option[V];
    export func RemoveEntry(change self, key: K.Lookup): Option[(K, V)];
    export func RemoveWhere(change self, func remove(key: View[K], value: View[V]): bool);
    export func Drain(change self, func change consumer(take key: K, take value: V) [no_panic, no_trap]);

    export func Iter(self): opaque Iterator[Item = (View[K], View[V])];
    export func Mut(change self): opaque Iterator[Item = (View[K], MutView[V])];
    export func IntoIter(take self): opaque Iterator[Item = (K, V)];
    export func Keys(self): opaque Iterator[Item = View[K]];
    export func Values(self): opaque Iterator[Item = View[V]];
    export func ValuesMut(change self): opaque Iterator[Item = MutView[V]];

    @cleanup export func DischargeRemaining(take self);
}

@derive(Eq, Debug)
export union MapAddError
{
    Duplicate,
    Allocation(AllocError),
}

@derive(Debug)
export enum DisjointKeyError { Missing, Duplicate }

export opaque HashSet[T] requires T: HashKey + MustDrop
{
    export func Create[D](
        seed: HashSeed = HashSeed.Fresh(),
        in storage: Allocator,
        using discharge: D,
    ): HashSet[T] requires D: Discharge[T];
    export func WithCapacity[D](
        capacity: usize,
        seed: HashSeed = HashSeed.Fresh(),
        in storage: Allocator,
        using discharge: D,
    ): HashSet[T] fails AllocError requires D: Discharge[T];

    export func Count(self): usize;
    export func IsEmpty(self): bool;
    export func Capacity(self): usize;
    export func Reserve(change self, additional: usize) fails AllocError;
    export func Clear(change self);

    export func Add(change self, take value: T): bool fails Rejected[T, AllocError];
    export func Contains(self, value: T.Lookup): bool;
    export func Get(self, value: T.Lookup): Option[View[T]];
    export func Remove(change self, value: T.Lookup): Option[T];
    export func RemoveWhere(change self, func remove(value: View[T]): bool);
    export func Drain(change self, func change consumer(take value: T) [no_panic, no_trap]);

    export func Iter(self): opaque Iterator[Item = View[T]];
    export func IntoIter(take self): opaque Iterator[Item = T];
    export func Union(self, other: HashSet[T]): opaque Iterator[Item = View[T]];
    export func Intersection(self, other: HashSet[T]): opaque Iterator[Item = View[T]];
    export func Difference(self, other: HashSet[T]): opaque Iterator[Item = View[T]];

    @cleanup export func DischargeRemaining(take self);
}
```

**Relation facts.** These members state their facts with RELATION-SOURCE-001's
presentations, because their bodies reach storage through raw pointers. Each
copies the facts of its List counterpart.

| Members | Stated facts |
| --- | --- |
| `Get` (both types) | `[relation result = .SharedFrom(self)]`, as `List.Get` |
| `GetMut` | `[relation result = .ExclusiveFrom(self)]`, as `List.GetMut` |
| `GetOrInsert` | `[relation result = .ExclusiveFrom(self), backed_by(self, key), backed_by(self, value)]` |
| `GetOrInsertWith` | `[relation result = .ExclusiveFrom(self), backed_by(self, create)]` |
| `GetDisjointMut` | `List.GetDisjointMut`'s facts: exclusive from `self`, pairwise disjoint |
| `Add`, `Set`, `HashSet.Add` | retention `backed_by(self, key)` and `backed_by(self, value)`, as `List.Add` (BA8) |
| `Remove`, `RemoveEntry`, `Set`'s old value, `Rejected` payloads, `Drain` and `IntoIter` items | transfer of the stored owner with its retained dependencies, as `List.Remove` |
| `Iter`, `Keys`, `Values` | ItemRelation `.StableShared` |
| `Union`, `Intersection`, `Difference` | `.StableShared`, backed by both `self` and `other` |
| `Mut`, `ValuesMut` | `.ExclusiveLend` |
| `IntoIter` | `.Independent` |

**Policy table** (API F8). It says which disposal each operation applies.

| Operation | Incoming owners | Stored owners |
| --- | --- | --- |
| `Add`, new key | stored | — |
| `Add`, present key | both returned in `Rejected` (`Duplicate`) | kept |
| `Add` or `Set`, allocation failure | both returned in `Rejected` | kept |
| `Set`, new key | stored; result `None` | — |
| `Set`, present key | value stored; the incoming key through `keyDischarge` | key kept; old value returned as `Some` |
| `GetOrInsert`, hit | the incoming key and value through `keyDischarge` and `valueDischarge` | kept |
| `GetOrInsert`, miss | stored | — |
| `GetOrInsert`, allocation failure | both returned in `Rejected` | kept |
| `GetOrInsertWith`, hit | `create` is not invoked | kept |
| `GetOrInsertWith`, miss | the created pair is stored | — |
| `GetOrInsertWith`, reservation failure | `create` is not invoked; `AllocError` | kept |
| `GetOrInsertWith`, `create` fails | nothing was created; `E` propagates | kept |
| `GetOrInsertWith`, created key not equal to `key` | created key through `keyDischarge`, created value through `valueDischarge`, then Panic | kept |
| `Remove`, hit | — | the value returned; the key through `keyDischarge` |
| `RemoveEntry`, hit | — | both returned |
| `RemoveWhere`, selected entry | — | `keyDischarge`, `valueDischarge` |
| `Drain` | — | each pair moves to the consumer |
| `Clear`, `DischargeRemaining`, abandonment, Panic cleanup | — | `keyDischarge`, `valueDischarge` |
| `IntoIter` residual | — | `keyDischarge`, `valueDischarge` |
| in-place rehash Panic guard, pending slots | — | `keyDischarge`, `valueDischarge` |
| Collect (M4), duplicate key | the redundant key through `keyDischarge` | the old value through `valueDischarge` |
| `HashSet.Add`, present value | the incoming value through `discharge`; result `false` | kept |

**Design.**

1. **Seeds** (SR11, SR13).
   - `HashSeed.Fresh()` is `HashSeed.Fixed(Fold(ProcessSeed() ^ FreshIdentity(),
     FreshSeedMultiplier))`. The process seed carries the entropy, the
     never-zero FreshIdentity counter makes each call distinct, and the folded
     multiply (high ^ low of `MultiplyWide`) spreads the counter's low bits over
     all 64 bits.
   - The default `seed` is evaluated at each `Create` that omits it (P3). Every
     map therefore draws one FreshIdentity and gets its own seed.
   - ProcessSeed is STD-MEMORY-001 M3's lazy cell. It is filled on first use
     from non-blocking entropy (Linux `getrandom(GRND_INSECURE)`, then
     `GRND_NONBLOCK`, then `/dev/urandom`; Windows `BCryptGenRandom`) and never
     fails: entropy failure gives its documented weak time-and-address seed.
     This sprint adds no startup fact, no Kernel-to-Sys coupling and no exit
     status (SR11).
   - DefaultHasher derives its keys from the seed by folding it with fixed
     nonzero constants; the raw seed is never a multiplier (SR13). The map
     stores its HashSeed and creates a DefaultHasher per hash; creating one
     derives nothing at run time (STD-CORE-001 M3's HashSeed holds the derived
     keys). STR-1 checks this in the IR.
   - `HashSeed.Fixed(value)` gives a reproducible table order for one build of
     Std. That order is still not a contract.
   - **Threat model** (the text `std/collections.md` states). The default
     hasher, like foldhash, does not claim resistance to adaptive (interactive)
     HashDoS attackers. Per-map seeds defeat precomputed collision sets only,
     and ProcessSeed's weak fallback weakens even that when entropy is
     unavailable. OrderedMap gives O(log n) worst cases for untrusted keys. A
     keyed hasher for adversarial keys is a later owner decision; custom hasher
     parameters are out of scope (plan §12).
2. **RawTable core** (non-generic, internal; SB15). The reference is hashbrown's
   `RawTableInner`.
   - **Representation.** `{ Storage: RawStorage[u8]; BucketMask: usize; Items:
     usize; GrowthLeft: usize }`. The shell passes the slot layout (`Layout.Of`
     its internal `Slot[K, V] { Key: K; Value: V; }`) to every call that needs
     it.
   - **Layout.** One block from the captured allocator holds `Buckets +
     GroupWidth` control bytes, padding to the slot alignment, then `Buckets`
     slots. `Buckets` is zero (unallocated) or a power of two of at least
     `GroupWidth`, so no table is smaller than one group and hashbrown's
     small-table special case never arises. The layout arithmetic is checked,
     and overflow fails `TooLarge`.
   - **Control bytes.** `EmptyControl` is 0xFF and `DeletedControl` is 0x80. A
     full slot holds its tag `h2 = hash >> TagShift`, the top seven bits
     (0b0xxxxxxx). The probe starts at `hash & BucketMask`. The `GroupWidth`
     bytes after the table mirror the first `GroupWidth` bytes, so a group read
     at any start position up to `BucketMask` stays inside the block. Every
     control write also writes its mirror byte at
     `((index − GroupWidth) & BucketMask) + GroupWidth`.
   - **Groups (SWAR, eight wide).** A group is one unaligned eight-byte load
     (P10), read little-endian.
     - `MatchTag(group, tag)` is the has-zero-byte test on
       `x = group ^ Broadcast(tag)`: `(x − LowBits) & ~x & HighBits`. It can
       flag a byte equal to `tag ^ 1` directly above a true match. Such a byte
       is always a full slot, so key equality confirms every candidate. It never
       flags an Empty or Deleted byte, so a confirmation reads only initialized
       slots; this is the unsafe invariant of every candidate read.
     - `MatchEmpty` is `group & (group << 1) & HighBits`, `MatchEmptyOrDeleted`
       is `group & HighBits` and `MatchFull` is `~group & HighBits`. All three
       are exact.
     - The lowest flagged byte is `TrailingZeros(mask) / 8`.
     - A 16-wide SIMD group replaces these helpers when SIMD lands; the probing
       logic does not change (plan §12).
   - **Probing.** Probing is triangular over groups: start at
     `hash & BucketMask`; after each group, `stride += GroupWidth` and
     `position = (position + stride) & BucketMask`. With a power-of-two bucket
     count this visits every group once. A lookup stops at the first group that
     holds an Empty byte. It terminates because at least one eighth of the
     buckets stay Empty.
   - **Load.** `CapacityOf(Buckets) = Buckets − Buckets / LoadDenominator`, the
     7/8 maximum load. `GrowthLeft = CapacityOf(Buckets) − Items − Deleted` is
     kept exact:
     - an insertion into an Empty slot uses one unit;
     - an insertion into a Deleted slot uses none;
     - only an erase that writes Empty gives a unit back.

     `Capacity()` reports `Items + GrowthLeft`.
   - **Insertion.** The shell probes for the key and remembers the first
     Empty-or-Deleted slot on the probe sequence. On a miss, if that slot is
     Empty and `GrowthLeft` is zero, it reserves first (below) and then finds
     the insert slot again. It then writes the slot and then the tag and its
     mirror. No user code runs between the reservation and the writes, except
     `GetOrInsertWith`'s `create` and its key check, which both finish before
     the first write.
   - **Erase** (hashbrown `erase`). Remove writes `Empty` only when every
     `GroupWidth`-byte window that contains the slot also contains an `Empty`
     byte, that is, when the run of non-`Empty` control bytes through the slot
     (at most `GroupWidth − 1` before it and `GroupWidth` from it, wrapping
     through the mirror) is shorter than `GroupWidth`; otherwise it writes
     `Deleted`. Probes start at any byte offset, so one aligned group is not
     enough. Every control write also updates its mirrored byte, and growth
     left is credited only for `Empty`.
     - Computed as: `before = MatchEmpty(group at (index − GroupWidth) &
       BucketMask)` and `after = MatchEmpty(group at index)`. Write Deleted when
       `LeadingZeros(before) / 8 + TrailingZeros(after) / 8 ≥ GroupWidth`;
       otherwise write Empty and add one to `GrowthLeft`.
   - **Rehash and growth** (`ReserveRehash(additional)`, hashbrown
     `reserve_rehash`). Let `needed = Items + additional` (checked; overflow
     fails `TooLarge`) and `full = CapacityOf(Buckets)`.
     - If `needed ≤ full / 2`, the table rehashes in place.
     - Otherwise it resizes to the smallest power of two whose capacity holds
       `max(needed, full + 1)`, with at least `GroupWidth` buckets.

     So the table rehashes in place if the live entries plus the pending
     insertion are at most half the maximum load (7/8 of the buckets), and
     otherwise grows to the next power of two that holds max(live + 1, maximum
     load + 1) entries. Tombstone churn at a constant size therefore rehashes
     in place and never grows the table by more than one doubling.
   - **In-place rehash** (hashbrown `rehash_in_place`).
     1. Convert every full byte to Deleted and every Empty or Deleted byte to
        Empty, a group at a time, and fix the mirror.
     2. For each slot still marked Deleted (pending), hash its key through the
        shell's callback and find its insert slot.
        - If both positions fall in the same probe group for that hash, write
          the tag in place.
        - Otherwise, if the target is Empty, copy the slot bytes there and mark
          the source Empty.
        - Otherwise the target is pending: swap the two slots and process the
          element that moved in.
     3. Set `GrowthLeft = CapacityOf(Buckets) − Items`.
   - **Panic guard** (tech #22). A Panic in a key's `Hash` during in-place
     rehash leaves the table consistent: slots still awaiting rehash are
     discharged and removed from the count by the rehash cleanup guard (as
     hashbrown's guard does); resize hashes into the new table before the old
     one is released.
     - The guard is a `defer` registration that runs only while the rehash is
       incomplete. It discharges each pending slot through the shell's
       discharge callback (the two policies), marks it Empty, lowers `Items`,
       and recomputes `GrowthLeft`.
     - Entries that are not yet rehashed are lost on that Panic; the table stays
       consistent and every owner is disposed exactly once. This is documented.
   - **Resize.**
     1. Allocate the new block. On failure the table is unchanged and the
        result is `AllocError`.
     2. Fill its control bytes Empty with one bulk fill.
     3. For each full old slot: hash it, find the first Empty slot in the new
        table, write the tag, and copy the slot bytes.
     4. Swap. The old block is released without touching elements.

     Until the swap, the old table keeps ownership of every element, and a
     Panic in Hash releases only the new block.
   - **Element access.** The core moves slots by byte copy through the slot size
     and alignment. Hashing during a rehash calls back through a function value
     the shell supplies (an unsafe callable that reads the key of a full slot).
     Only key equality, hashing and typed slot access are generic.
   - **Unallocated table.** It has zero buckets. Every lookup answers absence
     before reading a control byte. The first insertion allocates `GroupWidth`
     buckets (capacity 7) or the reserved size.
   - **Other core operations.**
     - `Clear` discharges each full slot through the callback, fills the control
       bytes Empty with one bulk fill, sets `Items` to zero and resets
       `GrowthLeft`. It keeps the block.
     - Full-slot iteration uses aligned group loads from zero (never the
       mirror) with `MatchFull`, lowest byte first.
3. **Generic shell.**
   - The shell owns the only two generic probe loops, because they compare keys:
     - `FindLookup(key: K.Lookup)` hashes with `K.HashLookup` and confirms with
       `EqualsLookup`;
     - `FindOwned(key: K)` hashes with `Hash.Hash` and confirms with
       `Eq.Equals`.
   - Each is a short loop over the core's inline group helpers.
   - Views come from `View.FromRaw`/`MutView.FromRaw` over a confirmed full
     slot, under the facts above.
4. **HashMap operations.**
   - `Get`, `GetMut` and `ContainsKey` use `FindLookup`. `Remove` uses it, moves
     the key and value out of the slot, and erases it.
   - `Add` uses `FindOwned`. A hit fails `Duplicate` and allocates nothing. A
     miss reserves if needed (failure: `Allocation`) and then inserts.
   - `Set` uses `FindOwned`. A hit replaces the value in place and returns
     `Replaced`. A miss inserts as `Add` does and returns `Inserted`. A hit
     never allocates.
   - `GetOrInsertWith` probes with the borrowed key (API F2).
     1. A hit returns the value's view; `create` does not run.
     2. On a miss it reserves first, so a failure leaves the map unchanged and
        `create` uninvoked.
     3. It finds the insert slot, invokes `create` once, and checks
        `created.EqualsLookup(key)`. On a mismatch it discharges both created
        owners and panics with the reason "GetOrInsertWith: the created key
        does not equal the lookup key".
     4. It writes the entry and returns the view. A failure `E` of `create`
        propagates with the map unchanged.

     The owned key is therefore created only on a miss.
   - `GetDisjointMut` finds every key's slot first (a miss fails `Missing`) and
     rejects equal slot indices with an O(N²) comparison (`Duplicate`), all
     before any view exists. It then mints one view per validated slot with
     List.GetDisjointMut's facts. N = 0 returns the empty array without minting
     a loan; N = 1 is still checked. Slot indices are logical, so zero-sized
     values stay distinct.
   - `RemoveWhere` walks the full slots. The predicate sees each entry by Look.
     An entry it selects is erased and discharged before the predicate runs
     again, so a Panic in the predicate leaves the map consistent.
   - `Drain` moves each entry to the consumer, which is `no_panic`, and then
     resets the control bytes. It keeps the capacity.
   - Every iterator reports an exact SizeHint (the full slots that remain).
     `IntoIter` owns the table; when it dies, its residual is disposed through
     the policies and its block is released.
   - `DischargeRemaining` disposes every entry through the policies; storage
     release follows.
5. **HashSet** is a thin shell over `HashMap[T, Unit]`.
   - `Add` with a present value returns `false`, keeps the stored value and
     disposes the incoming one through `discharge` (the compiler's no-op for an
     obligation-free `T`, after which StorageReclaim frees its storage).
     Allocation failure hands the value back in `Rejected[T, AllocError]`.
   - `Get` returns the stored element, which is what interning needs.
   - `Union` yields `self`, then the elements of `other` absent from `self`.
     `Intersection` yields the elements of `self` present in `other`.
     `Difference` yields the elements of `self` absent from `other`.
   - A membership test against the other set uses that set's own seed and the
     owned-key probe (Hash and Eq), so no conversion to the lookup form is
     needed.
   - SizeHints: Union `(self.Count(), Some(self.Count() + other.Count()))`;
     Intersection `(0, Some(self.Count().Min(other.Count())))`; Difference
     `(0, Some(self.Count()))`.
6. **String's Key conformance.**
   - `EqualsLookup` is view equality, which takes the Kernel `bcmp` path.
   - `HashLookup` is StringView's `Hash`.
   - String's `Hash` forwards to its view, so L2 holds by construction.
   - With it, `map.Get("text")` takes the literal as the StringView it already
     is, with no allocation and no conversion.
7. **Crossing** (SR29). HashMap holds its keys and values only as bytes inside a
   `RawStorage[u8]`, so its crossing cannot be derived from its fields. It takes
   OWNER-FACTS-001's `unique-owner` role:
   - Send when `K` and `V` are Send and the captured allocator's provider may
     cross;
   - Share when `K` and `V` are Share (no Look path mutates).

   HashSet derives its crossing structurally from its HashMap.
8. **Test-only invariant checker** (internal, used by the test overlay). It
   checks that:
   - `Items` equals the number of full control bytes;
   - the mirror bytes equal their sources;
   - `GrowthLeft` equals `CapacityOf(Buckets) − Items − Deleted`;
   - every full slot is found by a probe for its own key.

**Compiler work.** None. A compiler gap found here (for example an STR gate
that cannot be met because a helper does not inline) stops the milestone and is
repaired at its owner (plan §13).

**Deletes.**
- `StringMap`, `StringMapEntry` and `StringMapAddError` from
  `lib/Std.Memory/src/collections.buk`. StringMap has no compiler twin.
- The tests that pin StringMap migrate (below); none is deleted.

**Migration.**
- A checked-in script, `tools/migrations/stringmap-to-hashmap.ps1` with the
  standard file header, rewrites tokens in place. It never adds or removes a
  line, so `expect-error` positions stay valid. It rewrites:
  - `Std.Collections.{StringMap}` to `{HashMap}`;
  - `StringMap[V]` to `HashMap[String, V]`;
  - `StringMapAddError` to `MapAddError` and `StringMapEntry[V]` to
    `(String, V)`.
- `Create(n)` stays valid, because `capacity` is the first positional
  parameter. `// deps` headers already name Std.Memory.
- The script covers every file that names StringMap at entry. At `4972dbcc`
  that is 13 files:
  - `tests/corpus/run/std-kernel/concern-module-imports.buk`;
  - `tests/corpus/run/borrow-fix-g10b2/g10b2-stringmap-key-inner-valid.buk`
    and `…-key-outer-valid.buk`;
  - `tests/corpus/fail/memory-safety/carried-loan-std-stringmap-add-failure-payload.buk`
    and `…-add-write.buk`;
  - `tests/corpus/fail/borrow-fix-g10b2/g10b2-stringmap-scratch-key-outer.buk`;
  - `tests/borrow-matrix/m7/i2-std-stringmap-add-span.buk` and
    `…-add-span-valid.buk`;
  - `tests/borrow-matrix/g2b3/fr03-c04-p51-stringmap-failure-payload.buk`;
  - `tests/borrow-matrix/g10b2/g10b2-stringmap-key-inner-valid.buk` and
    `…-key-outer-valid.buk`;
  - `tests/borrow-matrix/g10b/g10b-stringmap-scratch-key-outer.buk`;
  - the Std.Memory collections case in `tests/Buk.Tests/NativeStdTests.fs`.
- Earlier sprints' renames in these files are already applied by their own
  scripts.
- A `borrow-matrix.ps1 snapshot` before the migration and a `compare` after it
  must show identical outcomes, diagnostic IDs and positions. The
  `known-failure` mark of FR-03 (failure-payload relations) carries over
  unchanged.

**Landable.** Yes. At the boundary:
- HashMap and HashSet are the one hashed-collection owner, and StringMap is
  gone;
- `HashSeed.Fresh` is the one per-map seed route;
- bsum groups with a HashMap (Flagship use).

### M2. OrderedMap and OrderedSet

**Signature table** (`Std.Collections`; `String: OrderedKey` in
`Std.Text`):

```buk
conform String to OrderedKey
{
    func CompareLookup(self, key: StringView): Ordering;
}

export opaque OrderedMap[K, V] requires K: OrderedKey + MustDrop, V: MustDrop
{
    export func Create[DK, DV](
        in storage: Allocator,
        using keyDischarge: DK,
        using valueDischarge: DV,
    ): OrderedMap[K, V] requires DK: Discharge[K], DV: Discharge[V];

    export func Count(self): usize;
    export func IsEmpty(self): bool;
    export func Clear(change self);

    export func Get(self, key: K.Lookup): Option[View[V]];
    export func GetMut(change self, key: K.Lookup): Option[MutView[V]];
    export func ContainsKey(self, key: K.Lookup): bool;

    export func Add(change self, take key: K, take value: V)
        fails Rejected[(K, V), MapAddError];
    export func Set(change self, take key: K, take value: V): Option[V]
        fails Rejected[(K, V), AllocError];
    export func GetOrInsert(change self, take key: K, take value: V): MutView[V]
        fails Rejected[(K, V), AllocError];
    export func GetOrInsertWith[E](
        change self,
        key: K.Lookup,
        must_drop func take create(): (K, V) fails E,
    ): MutView[V] fails AllocError | E;

    export func Remove(change self, key: K.Lookup): Option[V];
    export func RemoveEntry(change self, key: K.Lookup): Option[(K, V)];
    export func First(self): Option[(View[K], View[V])];
    export func Last(self): Option[(View[K], View[V])];
    export func PopFirst(change self): Option[(K, V)];
    export func PopLast(change self): Option[(K, V)];
    export func RemoveWhere(change self, func remove(key: View[K], value: View[V]): bool);
    export func Drain(change self, func change consumer(take key: K, take value: V) [no_panic, no_trap]);

    export func Range(self, lower: Bound[K.Lookup], upper: Bound[K.Lookup])
        : opaque Iterator[Item = (View[K], View[V])];
    export func RangeReversed(self, lower: Bound[K.Lookup], upper: Bound[K.Lookup])
        : opaque Iterator[Item = (View[K], View[V])];
    export func Iter(self): opaque Iterator[Item = (View[K], View[V])];
    export func Reversed(self): opaque Iterator[Item = (View[K], View[V])];
    export func Mut(change self): opaque Iterator[Item = (View[K], MutView[V])];
    export func IntoIter(take self): opaque Iterator[Item = (K, V)];
    export func Keys(self): opaque Iterator[Item = View[K]];
    export func Values(self): opaque Iterator[Item = View[V]];
    export func ValuesMut(change self): opaque Iterator[Item = MutView[V]];

    @cleanup export func DischargeRemaining(take self);
}

export opaque OrderedSet[T] requires T: OrderedKey + MustDrop
{
    export func Create[D](in storage: Allocator, using discharge: D): OrderedSet[T] requires D: Discharge[T];

    export func Count(self): usize;
    export func IsEmpty(self): bool;
    export func Clear(change self);

    export func Add(change self, take value: T): bool fails Rejected[T, AllocError];
    export func Contains(self, value: T.Lookup): bool;
    export func Get(self, value: T.Lookup): Option[View[T]];
    export func Remove(change self, value: T.Lookup): Option[T];
    export func First(self): Option[View[T]];
    export func Last(self): Option[View[T]];
    export func PopFirst(change self): Option[T];
    export func PopLast(change self): Option[T];
    export func RemoveWhere(change self, func remove(value: View[T]): bool);
    export func Drain(change self, func change consumer(take value: T) [no_panic, no_trap]);

    export func Range(self, lower: Bound[T.Lookup], upper: Bound[T.Lookup])
        : opaque Iterator[Item = View[T]];
    export func RangeReversed(self, lower: Bound[T.Lookup], upper: Bound[T.Lookup])
        : opaque Iterator[Item = View[T]];
    export func Iter(self): opaque Iterator[Item = View[T]];
    export func Reversed(self): opaque Iterator[Item = View[T]];
    export func IntoIter(take self): opaque Iterator[Item = T];
    export func Union(self, other: OrderedSet[T]): opaque Iterator[Item = View[T]];
    export func Intersection(self, other: OrderedSet[T]): opaque Iterator[Item = View[T]];
    export func Difference(self, other: OrderedSet[T]): opaque Iterator[Item = View[T]];

    @cleanup export func DischargeRemaining(take self);
}
```

If STD-MEMORY-001 did not declare `String: Ord`, M2 adds it, forwarding to the
view. The shared members have M1's meanings, failure types, policy rows and
relation facts, including the retention of key and value by `Add` and `Set`. `First`, `Last`, `Range`, `RangeReversed` and `Reversed` state
`.SharedFrom(self)` / `.StableShared`.

**Design** (the reference is Rust `alloc::collections::btree`).

1. **Core and capacity.**
   - `OrderedMap[K, V]` wraps the internal `BTree[K, V, NodeCapacity]`. The
     capacity is a const generic parameter of the core, so the test overlay
     instantiates `BTree[K, V, 3]` and `BTree[K, V, 5]` (sceptic #34). There is
     no conditional compilation.
   - `C` is odd and at least 3. With `B = (C + 1) / 2`, a non-root node holds
     between `B − 1` and `C` keys. The core's `Create` asserts this.
   - Capacity 11 follows plan §10 ("by measurement"). The MEAS row records a
     sweep over 5, 7, 11 and 15. A different production capacity would be a
     proposal to the owner, never an automatic change (P6).
2. **Nodes.**
   - `LeafNode[K, V, C] { Parent: NullableMutPtr[InternalNode[K, V, C]];
     ParentIndex: u16; Count: u16; Keys: [Uninit[K]; C]; Values: [Uninit[V];
     C]; }`.
   - `InternalNode[K, V, C] { Data: LeafNode[K, V, C]; Edges:
     [Uninit[MutPtr[LeafNode[K, V, C]]]; C + 1]; }` (P13).
   - Each node is one allocation through the captured allocator capability
     (`Layout.Of` the node type). The tree holds the capability, the root
     pointer, the height and the entry count. An empty map has no root.
   - Parent links make every cursor two words (node, index), and the algorithms
     need no recursion and no depth stack.
   - **Height bound** (tech #52). Every non-root internal node has at least
     m = ⌈(NodeCapacity + 1)/2⌉ children, so the height is at most
     1 + ⌈log_m 2^63⌉: 26 for capacity 11, and 64 covers every capacity ≥ 3,
     including the capacity-three test build. One insertion therefore reserves
     at most Height + 2 nodes.
3. **Split between core and shell** (SB15).
   - The non-generic part owns node headers, parent links, edge arrays, and the
     range moves of keys, values and edges. It works by memmove through a
     `NodeShape` (key and value strides, array offsets, capacity) that the shell
     computes once per instantiation.
   - The generic part is search and typed access only.
4. **Search.** From the root, a linear scan in each node finds the first key not
   below the probe. Equal means found. Otherwise the search descends that edge,
   or at a leaf reports the insertion position.
   - Lookups compare with `CompareLookup(stored, key)`.
   - Owned-key operations (`Add`, `Set`, Collect) compare with `Ord.Compare`.
   - A branchless binary search may replace the scan for large keys after
     measurement, with no API change.
5. **Insertion** (tech #23). Insertion searches first; a hit replaces in place
   and allocates nothing. A miss inserts into the leaf and splits upward; before
   any mutation it reserves the nodes the split chain needs (one per full node
   on the path, plus a new root), so `AllocError` leaves the tree unchanged.
   - The chain is the run of full nodes from the target leaf upward through the
     parent links. A failed reservation releases the nodes this call allocated.
   - Splits follow Rust's `splitpoint` rule, so both halves keep at least
     `B − 1` keys.
   - No Compare runs during the mutation.
   - `GetOrInsertWith` searches with the lookup key and reserves the chain
     before it invokes `create`. It requires
     `created.CompareLookup(key) == .Equal`; on a mismatch it discharges both
     created owners and panics, as in M1.
6. **Removal** (Rust `remove_kv_tracking`).
   - A key in an internal node swaps with its in-order predecessor (the last key
     of the rightmost leaf under its left edge), which is removed from that
     leaf.
   - An underfull non-root node steals through the parent separator from a
     sibling holding more than `B − 1` keys. If no sibling can lend, it merges
     with a sibling and the separator, which may underfill the parent and
     repeats upward.
   - An empty internal root is replaced by its only child and reclaimed.
   - Removal never allocates and never fails. Merged-away nodes go back to the
     allocator.
7. **Ordered operations.**
   - `First` and `Last` descend edge 0 and edge `Count` in O(height).
     `PopFirst` and `PopLast` remove at those positions.
   - `Range(lower, upper)` sets two cursors:
     - the front cursor is the first entry not below `lower` (Included) or
       above it (Excluded);
     - the back cursor is the last entry not above `upper` (Included) or below
       it (Excluded);
     - Unbounded selects the first or last entry.

     Iteration ends when the cursors cross. If the front cursor's entry already
     lies after the back cursor's entry (`Ord.Compare` of the two stored keys),
     the range is empty. An inverted range is therefore empty, not a Panic: it
     cannot be told apart from an empty valid range, because Key offers no
     comparison between two lookup values.
   - `RangeReversed` walks the same span from the back. `Reversed` iterates the
     whole map in descending order. Forward and reverse iteration both follow
     the parent links.
   - SizeHint is exact for whole-map iteration and `(0, Some(Count()))` for
     ranges.
   - `RemoveWhere` runs in order with a leaf cursor. An entry the predicate
     selects is removed through the routine that returns the next entry's
     cursor (Rust `ExtractIf`).
   - `Clear` and `DischargeRemaining` dispose every entry in order through the
     policies, then reclaim every node bottom-up through the parent links.
     `IntoIter` frees each node once it has yielded the node's last entry (Rust's
     dying handles).
   - Descending key order without reversed iteration uses
     `OrderedMap[Reversed[K], V]`. Its lookups still take `K.Lookup` (P12), so
     `Get(5)` works.
8. **OrderedSet** is a thin shell over `OrderedMap[T, Unit]`. Its set algebra
   iterators are ascending merges of two cursors.
9. **Crossing.** The core holds raw node pointers. The `unique-owner` role is on
   `BTree[K, V, C]`, with the same rule as HashMap. OrderedMap and OrderedSet
   derive their crossing structurally.
10. **Creation.** A B-tree reserves nothing and allocates its first node at the
    first insertion, so `Create` takes no capacity and cannot fail. This is a
    deliberate exception to SR33's growable-owner form; `std/collections.md`
    records it.
11. **Test-only invariant checker.** It checks that:
    - keys ascend strictly in order;
    - node occupancy is within bounds;
    - parent links and indices are consistent;
    - every leaf has the same depth, equal to the height;
    - the count equals the number of keys.

**Compiler work.** None. If P13 fails, the core takes the second const
parameter instead.

**Deletes.** Nothing in Std. In documents: v1's `Reverse[K]` spelling (it is
`Reversed[K]`, SR14).

**Migration.** None. There are no callers of an earlier ordered map.

**Landable.** Yes. At the boundary, OrderedMap and OrderedSet are the one
ordered-collection owner, and `String` is an OrderedKey.

### M3. Deque, PriorityQueue and BitSet

**Signature table** (`Std.Collections`):

```buk
export opaque Deque[T] requires T: MustDrop
{
    export func Create[D](in storage: Allocator, using discharge: D): Deque[T] requires D: Discharge[T];
    export func WithCapacity[D](capacity: usize, in storage: Allocator, using discharge: D)
        : Deque[T] fails AllocError requires D: Discharge[T];

    export func Count(self): usize;
    export func IsEmpty(self): bool;
    export func Capacity(self): usize;
    export func Reserve(change self, additional: usize) fails AllocError;
    export func Clear(change self);

    export func Add(change self, take value: T) fails Rejected[T, AllocError];          // at the back
    export func AddFirst(change self, take value: T) fails Rejected[T, AllocError];
    export func PopFirst(change self): Option[T];                                         // the FIFO end
    export func PopLast(change self): Option[T];
    export func First(self): Option[View[T]];
    export func Last(self): Option[View[T]];
    export func Get(self, index: usize): Option[View[T]];
    export func GetMut(change self, index: usize): Option[MutView[T]];

    export func AsSpans(self): (Span[T], Span[T]);
    export func AsMutableSpans(change self): (MutableSpan[T], MutableSpan[T]);
    export func AsMutableSpan(change self): MutableSpan[T];

    export func Drain(change self, func change consumer(take value: T) [no_panic, no_trap]);
    export func Iter(self): opaque Iterator[Item = View[T]];
    export func Reversed(self): opaque Iterator[Item = View[T]];
    export func Mut(change self): opaque Iterator[Item = MutView[T]];
    export func IntoIter(take self): opaque Iterator[Item = T];

    @cleanup export func DischargeRemaining(take self);
}

conform[T] Deque[T] to MutableSpanSource[T] requires T: MustDrop;

export opaque PriorityQueue[T] requires T: Ord + MustDrop
{
    export func Create[D](in storage: Allocator, using discharge: D): PriorityQueue[T] requires D: Discharge[T];
    export func WithCapacity[D](capacity: usize, in storage: Allocator, using discharge: D)
        : PriorityQueue[T] fails AllocError requires D: Discharge[T];

    export func Count(self): usize;
    export func IsEmpty(self): bool;
    export func Capacity(self): usize;
    export func Reserve(change self, additional: usize) fails AllocError;
    export func Clear(change self);

    export func Add(change self, take value: T) fails Rejected[T, AllocError];
    export func Pop(change self): Option[T];
    export func Peek(self): Option[View[T]];

    export func Drain(change self, func change consumer(take value: T) [no_panic, no_trap]);
    export func Iter(self): opaque Iterator[Item = View[T]];
    export func IntoIter(take self): opaque Iterator[Item = T];
    export func IntoList(take self): List[T];

    @cleanup export func DischargeRemaining(take self);
}

conform[T] PriorityQueue[T] to From[List[T]] requires T: Ord + MustDrop;

export opaque BitSet
{
    export func Create(in storage: Allocator): BitSet;
    export func WithCapacity(capacity: usize, in storage: Allocator): BitSet fails AllocError;

    export func Count(self): usize;
    export func IsEmpty(self): bool;
    export func Capacity(self): usize;
    export func Clear(change self);

    export func Add(change self, index: usize): bool fails AllocError;
    export func Remove(change self, index: usize): bool;
    export func Contains(self, index: usize): bool;
    export func Iter(self): opaque Iterator[Item = usize];

    export func UnionWith(change self, other: BitSet) fails AllocError;
    export func IntersectWith(change self, other: BitSet);
    export func DifferenceWith(change self, other: BitSet);
    export func SymmetricDifferenceWith(change self, other: BitSet) fails AllocError;
}
```

Relation facts:
- `First`, `Last`, `Get` and `Peek` use `.SharedFrom(self)`, and
  `GetMut` uses `.ExclusiveFrom(self)`.
- `AsSpans` returns two shared spans from `self`. `AsMutableSpans` returns two
  exclusive spans with a stated `Disjoint` atom between them.
- `Iter` and `Reversed` are `.StableShared`, `Mut` is `.ExclusiveLend`, and
  `IntoIter` is `.Independent`.
- Deque's `Add` and `AddFirst`, and PriorityQueue's `Add`, retain `value`, as
  `List.Add` does.

**Design.**

1. **Deque** is a power-of-two ring.
   - **Representation.** `{ Storage: RawStorage[T]; Head: usize; Count: usize }`.
     Element `i` sits at `(Head + i) & (Capacity − 1)`. `Capacity` is zero or a
     power of two.
   - **Verbs** (SR27; Deque is also the FIFO, so there is no `Queue` type).
     - `Add` writes at the back and `AddFirst` at `Head − 1` (wrapping).
     - `PopFirst` takes from the front (the FIFO end) and `PopLast` from the
       back. Deque has no bare `Pop`, because its natural end depends on use
       (SR39).
     - `First` and `Last` view the ends. `Get` and `GetMut` take a
       logical index.
     - A full ring grows before writing. Allocation failure hands the value back
       in `Rejected` and leaves the ring unchanged.
   - **Growth.** The new capacity is `max(2 · capacity, required)`, at least
     List's size-class minimum (8, 4 or 1, each a power of two), rounded up to a
     power of two. It goes through `RawStorage.Resize`. If the old contents
     wrapped, the shorter contiguous segment then moves past the old end or to
     the new end (Rust `VecDeque::handle_capacity_increase`), with
     `MoveWithin`, which is one memmove.
   - **Two-span access.** `AsSpans` and `AsMutableSpans` return the front run and
     the wrapped run, either of which may be empty.
   - `AsMutableSpan` is the `MutableSpanSource` member (SR32). It rotates the
     ring until the elements are contiguous, by Rust's `make_contiguous`
     (moving into free space when the shorter run fits, otherwise rotating the
     initialized region), and returns them as one span. So `queue.Sort()`
     reaches the Kernel sort with no forwarding member. Deque has no
     `SpanSource` conformance, because a Look receiver cannot make the ring
     contiguous.
   - Iteration runs front to back, and `Reversed` back to front. SizeHints are
     exact.
2. **PriorityQueue** is a binary heap on a List (SR27).
   - It is Ord-only and pops the least element first. `PriorityQueue[Reversed[T]]`
     pops the greatest first. There is no comparator constructor, and
     Foundation's `Comparator[T]` is deleted.
   - **Representation.** `{ Items: List[T] }`. The List captures the policy.
   - `Add` appends (a List rejection propagates as is) and sifts up.
   - `Pop` takes the root, moves the hole down to the bottom along the smaller
     child (one comparison per level), places the last element there and sifts
     it up. This is the bottom-up sift of Rust `BinaryHeap::sift_down_to_bottom`.
   - `From[List[T]]` is the O(n) heapify (Floyd: sift down from `n / 2 − 1` to
     0). It makes at most 2n comparisons and allocates nothing.
   - `IntoList` gives the items back in unspecified order without allocating.
     Sorted extraction is `IntoList` followed by the span `Sort`, so there is no
     `IntoSorted`.
   - Sifts use the hole technique with a `defer` guard that writes the held
     element back. A panicking `Compare` therefore leaves every element present
     exactly once; the heap order is unspecified afterwards.
   - `Iter`, `IntoIter` and `Drain` yield in unspecified order. `Peek` views the
     root.
3. **BitSet** is a List of u64 words.
   - Bit `i` is bit `i % WordBits` of word `i / WordBits`. `Capacity()` counts
     the bits that the allocated words hold.
   - `WithCapacity(capacity)` allocates the words once, and `Add` below the capacity
     never allocates; this is QUEUE-001's fixed-capacity use. An index at or
     above the capacity grows the words geometrically, zero-filled by one bulk
     fill. Growth failure fails `AllocError` and leaves the set unchanged.
   - `Add` and `Remove` report whether the set changed (SR27: set `Add` returns
     `bool`).
   - `Count` sums `PopCount` over the words. `Iter` walks the set bits in
     ascending order with `TrailingZeros` and clears the lowest bit after each
     one. Its SizeHint is `(0, Some(Capacity()))`.
   - The set operations work word by word. `UnionWith` and
     `SymmetricDifferenceWith` may grow to the other set's length;
     `IntersectWith` zeroes the words beyond it.
   - BitSet holds only words, so it has no policy and no cleanup member.
4. **Crossing.** Deque crosses as its `RawStorage[T]` does, which is `T`'s
   crossing together with the provider's (OWNER-FACTS-001). PriorityQueue and
   BitSet cross as their List does. No role is needed.

**Compiler work.** None.

**Deletes.** Nothing in Std. In documents: QUEUE-001's `Queue[T]`; v1's
`PushBack`, `PushFront`, `Front`, `Back`, `CreateBy`, `IntoSorted` and
`MakeContiguous`; and Foundation's `Comparator[T]` with its mention in
`std/globalization.md`, if still present (SR27, SR34).

**Migration.** None. There are no callers.

**Landable.** Yes. At the boundary, Deque is the one queue owner, PriorityQueue
is the one heap owner, and BitSet is the one dense-set owner.

### M4. Collect, Clone and Debug

**Signature table** (`Std.Collections`):

```buk
conform[K, V] HashMap[K, V] to FromIterator[(K, V)] requires K: HashKey;
conform[T] HashSet[T] to FromIterator[T] requires T: HashKey + MustDrop;
conform[K, V] OrderedMap[K, V] to FromIterator[(K, V)] requires K: OrderedKey;
conform[T] OrderedSet[T] to FromIterator[T] requires T: OrderedKey + MustDrop;
conform[T] Deque[T] to FromIterator[T] requires T: MustDrop;
conform[T] PriorityQueue[T] to FromIterator[T] requires T: Ord + MustDrop;
conform BitSet to FromIterator[usize];

conform[K, V] HashMap[K, V] to Clone requires K: HashKey + Clone, V: Clone;
conform[T] HashSet[T] to Clone requires T: HashKey + Clone;
conform[K, V] OrderedMap[K, V] to Clone requires K: OrderedKey + Clone, V: Clone;
conform[T] OrderedSet[T] to Clone requires T: OrderedKey + Clone;
conform[T] Deque[T] to Clone requires T: Clone;
conform[T] PriorityQueue[T] to Clone requires T: Ord + Clone;
conform BitSet to Clone;

conform[K, V] HashMap[K, V] to Debug requires K: HashKey + Debug + MustDrop, V: Debug + MustDrop;
conform[T] HashSet[T] to Debug requires T: HashKey + Debug + MustDrop;
conform[K, V] OrderedMap[K, V] to Debug requires K: OrderedKey + Debug + MustDrop, V: Debug + MustDrop;
conform[T] OrderedSet[T] to Debug requires T: OrderedKey + Debug + MustDrop;
conform[T] Deque[T] to Debug requires T: Debug + MustDrop;
conform[T] PriorityQueue[T] to Debug requires T: Ord + Debug + MustDrop;
conform BitSet to Debug;
```

The members are those of STD-CORE-001 M5's FromIterator builder, Std.Memory's
`Clone(self, in storage: Allocator): Self fails AllocError` and Kernel's
`Debug[W](self, change writer: W) fails W.Error requires W: TextWriter`.

**Design.**

1. **FromIterator** (OD6, SR14). The Kernel loop owns the residual source and
   the failure matrix. Each destination supplies its construction, one
   reservation and its own disposition, which is its conditional `@cleanup`.
   - **HashMap.** Construction reserves SizeHint's lower bound (P15), so an
     exact source allocates once. `ReserveNext` grows geometrically only when
     `GrowthLeft` is zero. `AddNext` has Set semantics: a later duplicate
     replaces the value, and the redundant key and old value are disposed
     through the policies.
     - Collect admits only obligation-free keys and values. `K` and `V` are
       unbounded in the conformance (BF-G3), and the policies are the
       synthesized no-ops (P15).
     - The builder hands over one `Discharge[(K, V)]`, which cannot become the
       map's separate key and value policies. A map of MustDrop entries is
       therefore built with `Add` or `Set`; a Collect into one is rejected at
       the call (SEM095).
   - **HashSet** captures the builder's item policy as its `discharge`, so it
     admits MustDrop items. A duplicate is disposed through that policy.
   - **OrderedMap and OrderedSet** ignore the hint, because a B-tree has no
     capacity.
     - `ReserveNext` tops up a spare-node list to one leaf and Height + 1
       internal nodes, so `AddNext` cannot fail. `AddNext` inserts with Set
       semantics and takes nodes from the spares.
     - The spares left at the end stay in the map (at most Height + 2 nodes),
       are used first by later insertions, and are released with the map.
     - OrderedMap's entry rule is HashMap's; OrderedSet's is HashSet's.
   - **Deque** reserves the hint and adds at the back.
   - **PriorityQueue** reserves the hint, and `AddNext` sifts up. That costs at
     most ⌊log2 n⌋ comparisons per item. The builder has no completion member,
     so Collect cannot heapify at the end. The O(n) path is
     `PriorityQueue.From(take items)` over a collected List.
   - **BitSet** ignores the hint, because its capacity is an index bound, not a
     count.
     - `AddNext` sets a bit below the capacity. Otherwise it records the index
       as the single pending index.
     - The next `ReserveNext` grows the words to cover the pending index and sets
       it. P15 confirms that `ReserveNext` also runs before the final `Next`, so
       no pending index survives a successful Collect.
2. **Clone.** Each clone captures `storage` and copies the source's policies.
   - **HashMap** keeps the source's bucket count and seed. It copies the control
     bytes with one bulk copy and clones each full slot's key and value into the
     same slot. No key is rehashed, and the table is allocated once; element
     clones allocate only as their own `Clone` does.
   - **OrderedMap** clones node by node into the same shape, top-down with a
     cursor.
   - **Deque** clones into a contiguous ring with `Head` = 0.
   - **PriorityQueue** clones its List, so the heap order is kept.
   - **BitSet** copies its words in bulk.
   - **HashSet** and **OrderedSet** clone their maps.
   - A failure releases the partial clone and fails `AllocError`. The `Clone`
     bounds make the elements obligation-free (BF-G3), so nothing needs a
     policy.
3. **Debug** (Kernel Debug; TEXT-DEBUG-001's element forms).
   - Maps write `{key: value, key: value}`.
   - Sets and BitSet write `{a, b}`.
   - Deque and PriorityQueue write `[a, b]`.
   - Empty collections write `{}` or `[]`.
   - OrderedMap and OrderedSet write in ascending order, Deque from front to
     back, and the hashed collections and PriorityQueue in their unspecified
     order.

**Compiler work.** None. If P15 fails, its owner fixes the builder.

**Deletes.** None.

**Migration.** None.

**Landable.** Yes. At the boundary, every collection is a Collect target with
one reservation owner, the builder.

## Out of scope

- **Later collection features.** Concurrent and persistent collections; an Entry
  API (deferred by SR39: a vacant entry's insert would retain the key through a
  consumed token, which BA8 does not state yet); shrinking; positional Deque insertion and
  removal; `PeekMut` and decrease-key heaps; an inline fixed-capacity bitset
  type; GetDisjointMut on OrderedMap.
- **Conformances without a consumer.** Eq, Hash and Ord on collections and
  `AddAll`. A later slice adds them together with a consumer.
- **Hashing.** A SIMD group width; a keyed hasher for adversarial keys and
  custom hasher parameters (plan §12; SR13); rapidhash and a non-power-of-two
  Deque (tech #66: "not now").
- **Key conformances owned elsewhere.**
  - Tuples, `Option` and other Kernel types belong to STD-CORE-001.
  - `OsString` (`Lookup = OsStringView`) and `Path` (`Lookup = PathView`)
    belong to STD-PLATFORM-002, which needs nothing from this sprint
    (consistency #4).
- **Serialization.** Serialize and Deserialize for every collection here,
  including HashSet and OrderedSet (API H7), are STD-DATA-001's. JSON maps bound
  their keys by Serialize and Deserialize, not by Key (API F9).
- **Std.Memory's other collections.** List, OwnedArray, SmallList, Box,
  Shared/Weak and Pool/Handle belong to STD-MEMORY-001.
- **Std.Runtime's internal queues.** The async sprints may adopt Deque later.

## Acceptance

1. [M1] The `.bki` of HashMap, HashSet, MapAddError, DisjointKeyError,
   `HashSeed.Fresh` and `String: Key` matches the M1 signature table (API diff
   against the table, from a source-free consumer).
2. [M1] HashMap and HashSet equal their models (a List of pairs with linear
   lookup) under random sequences of 10^5 operations covering every member. The
   runs use recorded seeds, with both Fixed and Fresh map seeds, and include
   insert, lookup and remove at 100,000 entries (HASHMAP-001). The invariant
   checker passes after every operation.
3. [M1] `MatchEmpty`, `MatchEmptyOrDeleted` and `MatchFull` equal a
   byte-by-byte reference for every control byte and lane. `MatchTag`'s flags
   are a superset of the exact matches: every extra flag is a full byte equal
   to `tag ^ 1` immediately above a flagged byte, its lowest flag is exact, and
   it never flags an Empty or Deleted byte (checked over adjacent-byte
   patterns). The erase decision equals the brute-force window definition for
   every one of the 2^16 Empty patterns at each of the 16 slots of a 16-bucket
   table, and for a sampled 32-bucket table, mirror bytes included.
4. [M1] With every key colliding (one hash, distinct Eq):
   - insert, get and remove each work;
   - removing one key leaves the others reachable;
   - growth keeps every entry;
   - an absent lookup terminates and reports absence.

   The same holds with equal tags and different probe starts.
5. [M1] Tombstone churn of 10^6 insert-and-remove cycles at a constant size
   rehashes in place. The bucket count never exceeds one doubling of the
   starting count, and the churn performs zero allocations after warm-up.
6. [M1] `Add` of a present key fails `Duplicate`, hands back both owners and
   leaves the map unchanged. `Set` of a present key returns `Some` with the old
   value and disposes the incoming key through `keyDischarge`; `Count` does not
   grow, and a later `Get` sees the new value. `Set` of a new key returns
   `None`. `Remove` returns the value and disposes the key; `RemoveEntry` returns
   both. No MustDrop owner is
   dropped silently or disposed twice (HASHMAP-001).
7. [M1] `GetOrInsert(take key, take value)`:
   - on a hit, the incoming key and value are disposed through the policies and
     nothing is allocated;
   - on a miss, the pair is stored and the result views the stored value;
   - on an allocation failure, both owners come back in `Rejected` and the map
     is unchanged;
   - `let count = try counts.GetOrInsert(word, 0); count += 1;` over a
     `HashMap[StringView, u32]` counts words with no allocation per word
     (VIEW-PLACES-001).

   `GetOrInsertWith`:
   - on a hit, `create` is not invoked and nothing is allocated;
   - on a miss, `create` is invoked once and the entry is stored;
   - on a reservation failure, the result is `AllocError`, `create` is not
     invoked, and the map is unchanged;
   - a failure of `create` propagates with the map unchanged;
   - a created key that is not equal to the lookup key disposes both created
     owners and ends in a Panic whose report names the reason.
8. [M1] Allocation failure on every growth path (`Add`, `Set`, `GetOrInsert`,
   `GetOrInsertWith`, `Reserve`, `HashSet.Add`) leaves the map unchanged and
   hands back the owners (HASHMAP-001).
9. [M1] MustDrop keys and values are disposed exactly once on every row of the
   M1 policy table, by counted fixtures. The rows include abandonment, Panic
   cleanup and the rehash guard. A MustDrop map bound without `use`, or created
   without a policy, is rejected. A storage-only map needs neither.
10. [M1] A Panic in a key's Hash during an in-place rehash leaves the table
    consistent (invariant checker). It disposes each pending entry exactly once
    and leaves `Count` equal to the entries that remain. A Panic during a resize
    leaves the old table intact.
11. [M1] `GetDisjointMut` gives disjoint writable views for distinct present
    keys. A missing or duplicate key fails before any view exists and leaves the
    map unchanged. N = 0 and N = 1 behave as specified.
12. [M1] A view from `Get` blocks `Set`, `Add`, `Remove`, `Clear` and `Reserve`
    while it is live (SEM202). Two items of `Mut` cannot be live together.
    Insertion retains the key's and the value's backing. The migrated
    carried-loan and scratch-key cases keep their exact verdicts.
13. [M1] Literal keys work:
    - `HashMap[String, V]` takes `"x"` in `Get`, `ContainsKey`, `Remove` and
      `GetOrInsertWith`, with zero allocations for the lookup;
    - `HashMap[u64, V].Get(5)` types the literal as `u64`.
14. [M1] `try map.Set(take key, take value);` propagates `AllocError` with no
    catch for obligation-free entries (SR31). `_ = try map.Set(…)` discards a
    storage-only outcome.
15. [M1] For generated strings, `String.HashLookup(view)` makes the same hasher
    writes as `String.Hash`, and `EqualsLookup` agrees with equality (L1, L2).
16. [M1] Keys with a random Hash or an inconsistent `EqualsLookup` cause no crash
    and no leak under the leak-check build, and `Count` equals the accepted
    insertions minus the removals.
17. [M1] Seeds:
    - two `HashSeed.Fresh()` calls in one process differ, and so do the seeds of
      two maps created without one;
    - `HashSeed.Fixed(v)` gives the same iteration order in two processes;
    - two processes give different Fresh seeds (a false failure has probability
      2^-64);
    - no other test depends on iteration order.
18. [M1] STR-1, STR-2 and STR-3 hold (Performance evidence).
19. [M1] StringMap, StringMapEntry and StringMapAddError are gone, and the
    greenfield searches return zero. The differential run against StringMap
    agrees, and the borrow-matrix snapshot comparison shows no difference.
20. [M1] `HashMap[String, u64]` and `HashSet[String]` move into a thread scope.
    A program that moves an Arena-backed map across threads while the Arena is
    not Share is rejected at compile time.
21. [M1] bsum's `--count-by` golden outputs match on both lanes. Its grouping
    core performs one allocation per distinct key plus one per table growth
    (STR-7).
22. [M2] OrderedMap and OrderedSet equal sorted models under random sequences at
    C = 3, 5 and 11, with recorded seeds. The invariant checker passes after every
    operation, so every split, steal and merge shape is exercised.
23. [M2] At C = 3, every insertion order of the keys 1..7, each followed by
    removal in ascending, descending and one recorded random order, gives valid
    trees whose contents equal the model's after every step.
24. [M2] `Set` of a present key allocates nothing. Insertion allocates exactly
    the nodes its splits create, excluding the spare nodes a Collect keeps. An injected allocation failure at each position
    of a split chain leaves the tree unchanged, as the checker and the model
    confirm.
25. [M2] `Range` is correct under all nine Bound combinations, including empty,
    single-entry and inverted ranges and bounds absent from the map.
    `RangeReversed` equals `Range` reversed. `First`, `Last`, `PopFirst`,
    `PopLast` and `Reversed` match the model.
26. [M2] `OrderedMap[Reversed[u64], V]` iterates in descending order, and
    `Get(5)` works. `OrderedMap[String, V].Get("x")` allocates nothing.
27. [M2] The height never exceeds the tech #52 bound (checked at C = 3 with 10^5
    entries). A panicking Compare during a search leaves the tree unchanged.
    MustDrop entries are disposed exactly once on every policy row.
28. [M3] Deque equals a List model across wraparound and growth at every
    capacity transition, with the empty and one-element boundaries (QUEUE-001).
    The concatenated `AsSpans` equal the model. `AsMutableSpan` keeps the order
    and returns contiguous elements, and `queue.Sort()` sorts through
    `MutableSpanSource`.
29. [M3] PriorityQueue pops in ascending order, and `PriorityQueue[Reversed[T]]`
    in descending order.
    - `From[List[T]]` makes at most 2n comparisons.
    - `Add` makes at most ⌊log2 n⌋ comparisons.
    - `Pop` makes at most 2⌊log2 n⌋ comparisons.
    - A panicking Compare during a sift leaves every element present exactly
      once.
30. [M3] BitSet equals a `HashSet[usize]` model for Add, Remove, Contains,
    Count, Iter and the four set operations, around the word boundaries
    (63, 64, 65, 127, 128). Add below the capacity allocates nothing.
31. [M3] Growth allocation failure in Deque, PriorityQueue and BitSet leaves the
    contents unchanged and hands back the owner (QUEUE-001). MustDrop elements
    are disposed exactly once on abandonment and on every policy row.
32. [M4] Every collection is a Collect target.
    - From exact sources, HashMap, HashSet, Deque and PriorityQueue allocate
      once. OrderedMap and OrderedSet allocate the final tree's nodes plus at
      most Height + 2 spares.
    - Duplicate keys and values follow Set semantics and dispose through the
      policies.
    - BitSet sets every index, including indices beyond its starting capacity.
    - The applicable OD6 failure rows hold, with counts: reservation failure,
      source failure and Panic in `Next`.
33. [M4] A Collect into a map whose keys or values carry obligations is rejected
    at the call (SEM095), as documented.
34. [M4] Every clone equals its source by iteration and is independent of it. A
    `HashMap[u64, u64]` clone allocates once and rehashes nothing. A clone that
    fails or panics partway (AllocError, or a Panic in an element's Clone)
    releases exactly the slots and nodes already cloned through a guard and
    never reads an uncloned slot (hashbrown's `clone_from_impl`); the
    CountingAllocator balances on both edges.
35. [M4] Debug writes the stated forms. Hashed collections are tested with zero
    or one entry only.
36. [M1–M4] Source-free consumers use every collection through `.bki` with the
    same results and counts. A hostile summary with a forged crossing role is
    rejected.
37. [M1–M4] IteratorLaws hold for every iterator member: fused behavior after
    exhaustion, SizeHint bounds and residual disposal.
38. [M1–M4] Every export has a doc example that runs. Std lint reports no new
    violation. Unsafe code exists only in the listed modules, and every numeric
    literal other than 0, 1 and 2 is a named constant.
39. [M1–M4] Every corpus run case and native test of this sprint passes under the
    SR12 leak-check build.
40. [M4] `Collect` and `Extend` into every collection of this sprint over a
    claim-retaining iterator are rejected (SEM351 or SEM356) unless the
    iterator declares a non-independent ItemRelation; the exclusion is
    documented on each target until the proposed Change-input retention
    source for allocation backing lands (plan §4).

## Test plan

Unit tests live in Std.Memory's `[test]` overlay, which reaches the internal
cores and `BTree[K, V, 3]`. Corpus cases live under
`tests/corpus/{run,fail}/std/memory/{hashmap,orderedmap,deque,priorityqueue,bitset}-*.buk`.
Panic rows use `Expect.Panics` (STD-CORE-001 M1) and read the state after it
returns; they need no Std.Thread dependency. A new F# test file
gets its `development/test-affinity.json` rule.

| ID | Type | Covers | Lanes |
| --- | --- | --- | --- |
| T1 | EXH | group primitives over every tag, control byte and lane (acceptance 3) | both |
| T2 | EXH | the erase rule over all 2^16 Empty patterns × 16 slots of a 16-bucket table, and a sampled 32-bucket table, against the brute-force windows (3) | both |
| T3 | PROP | HashMap against the model, 10^5 operations, Fixed and Fresh seeds, 100k scale, invariant checker (2) | both |
| T4 | PROP | HashSet against the model, set algebra included (2) | both |
| T5 | UNIT | colliding keys (4) | both |
| T6 | UNIT + STR | tombstone churn (5) | both |
| T7 | UNIT + ISO | Add, Set, GetOrInsert and GetOrInsertWith outcomes; the mismatched created key ends in exit 101 with its reason printed (6, 7) | both |
| T8 | FI | allocation failure on every M1 growth path (7, 8) | both |
| T9 | UNIT + COR | the MustDrop policy rows with counters; `use` and policy rules (9) | both |
| T10 | COR | Panic in Hash during in-place rehash and during resize, under containment (10) | both |
| T11 | UNIT + COR | GetDisjointMut (11) | both |
| T12 | COR fail | borrow rejections and retention, including the migrated StringMap cases (12) | both |
| T13 | COR run + STR | literal keys, `try` propagation and `_ =` (13, 14) | both |
| T14 | PROP | String's Key law (15) | both |
| T15 | UNIT | keys and orders that break their laws (16, 27) | both |
| T16 | UNIT + ISO | seeds within one process and across processes (17) | both |
| T17 | STR | IR shape and allocation counts STR-1 to STR-7 (18, 21, 24, 30, 32, 34) | both |
| T18 | DIF | StringMap against `HashMap[String, i32]` over recorded operation sequences, run before deletion with its record attached to the M1 review; borrow-matrix snapshot comparison after the migration (19) | both |
| T19 | COR | crossing: Send and Share, and the Arena-backed rejection (20) | both |
| T20 | UNIT + STR | bsum: dogfood goldens for `--count-by`, and the grouping core with a CountingAllocator in bsum's `[test]` overlay (21) | both |
| T21 | PROP | OrderedMap and OrderedSet against models at C = 3, 5 and 11, with the invariant checker (22, 25) | both |
| T22 | EXH | C = 3 insertion orders of 1..7 with removal orders: S3 sample; the full sweep, orders of 1..9, is a recorded qualification run (23) | both |
| T23 | FI + STR | split-chain allocation failure at every position; no allocation on a hit (24) | both |
| T24 | COR run | `Reversed[K]` keys; string-literal ordered lookups (26) | both |
| T25 | UNIT | height bound, panicking Compare, M2 MustDrop rows (27) | both |
| T26 | PROP | Deque against a List model at every capacity transition (28) | both |
| T27 | PROP + UNIT | PriorityQueue against a sorted model; comparison counts; Panic in a sift (29) | both |
| T28 | PROP + STR | BitSet against `HashSet[usize]` around word boundaries (30) | both |
| T29 | FI + UNIT | M3 growth failures and MustDrop rows (31) | both |
| T30 | UNIT + COR + STR | the Collect matrix, the rejected MustDrop map Collect, and the BitSet pending index (32, 33) | both |
| T31 | UNIT + FI | Clone equality, independence, allocation failure and a Panic in an element's Clone (34) | both |
| T32 | UNIT | Debug forms (35) | both |
| T33 | SF | source-free parity for every collection; hostile role rejection (36) | both |
| T34 | UNIT | IteratorLaws over every iterator member (37) | both |
| T35 | DOC + LINT | doc examples, the lint ratchet, unsafe placement, named constants (38) | both |
| T36 | MEAS | the Performance evidence rows; recorded, never a gate | Windows, Linux |
| T37 | COR | [M4] Collect and Extend over a claim-retaining iterator into HashMap, HashSet, OrderedMap, OrderedSet, Deque and PriorityQueue: fail cases, and the non-independent ItemRelation run case (40) | both |

All runs of T3–T34 use the leak-check build (acceptance 39). S3 runs every row
except T22's full sweep and T36.

## Review surfaces

1. **Tables and trees.**
   - **Specification alignment:** the RawTable control bytes, groups, probing,
     load accounting, erase rule, rehash, resize and Panic guard against
     hashbrown and tech items #12, #22 and #51; the B-tree's search, reserved
     upward splits, removal, cursors and height bound against Rust BTreeMap and
     tech items #23 and #52; the Deque ring and growth; the heap sifts and their
     hole guard; the BitSet word operations.
   - **Strategic maintainability:** every unsafe block, its stated invariant and
     its listed module; the core/shell split (SB15); the crossing roles.
   - **Test adequacy:** T1, T2, T5, T6, T10, T15, T22, T23 and T25.
2. **Contracts and ownership.**
   - **Specification alignment:** every signature table against SR27, SR33 and
     SR34, with receivers, modes, failures and bounds; Key use and its laws;
     String's conformances; owners handed back and failure atomicity; the policy
     table; the relation facts; the Collect, Clone and Debug conformances; the
     seed policy and threat-model text.
   - **Strategic maintainability:** the StringMap migration script and its
     verdict parity; the paved call sites (the Buk-source ergonomics lens);
     `std/collections.md` and Foundation.
   - **Test adequacy:** T7–T9, T11–T14, T16, T19, T24, T30–T32 and T35.
3. **Evidence and performance.**
   - **Specification alignment:** model tests with recorded seeds; DIF against
     StringMap; source-free parity; the leak-check build; the STR gates; the
     MEAS rows against the plan §10 baselines; the flagship change.
   - **Strategic maintainability:** the compile-time, suite-time and
     capsule-size records; the absorbed acceptance of HASHMAP-001 and QUEUE-001.
   - **Test adequacy:** every behavioral, negative and boundary case per export;
     T3, T4, T17, T18, T20, T21, T26–T29, T33, T34 and T36.

## Greenfield

- **Adds.**
  - `Std.Collections`:
    - HashMap, HashSet, MapAddError and DisjointKeyError (M1);
    - OrderedMap and OrderedSet (M2);
    - Deque, PriorityQueue and BitSet (M3);
    - the FromIterator, Clone and Debug conformances (M4).
  - The internal cores `Std.Collections.RawTable` (M1) and
    `Std.Collections.BTree` (M2).
  - `HashSeed.Fresh` in Kernel.
  - String's `Key` and `OrderedKey` conformances, plus `Eq`, `Hash` and `Ord` if
    they are absent.
  - The migration script, `bench/std/collections/` programs, tests, and the bsum
    change.
- **Deletes.**
  - Std: `StringMap`, `StringMapEntry` and `StringMapAddError`.
  - Compiler: none. StringMap has no twin, and the HashState twin is
    STD-CORE-001 M3's.
  - Documents: Foundation's `Comparator[T]`, if still present; `Queue[T]`; and
    v1 designs this spec replaces (the ProcessSeed startup fact and exit status
    104, the `Lookup[Q]` protocol, `GetManyMut`, and the Deque and
    PriorityQueue spellings listed in M3).
- **Stale references that must reach zero.** Excluded are `roadmap/history/`,
  `roadmap/assessments/`, the decision log and the absorbed specs' historical
  text.
  - `StringMap` in `lib/`, `dogfood/`, `tests/`, `src/`, `std/` and `language/`.
  - In `std/`, `status/` and the live specs: `GetManyMut`, `HashSeed.Process`,
    `EntropyUnavailableExitStatus`, `interface Lookup[`, `Lookup[StringView]`,
    `Comparator[` and `CreateBy(`.
  - `Queue[` as a type in `std/` and `status/`.
  - `PushBack` and `PushFront` as Deque members.

## Identity and ledger delta

| Kind | Delta | Evidence |
| --- | --- | --- |
| Authenticated identities | None added, re-keyed or deleted. The collections are ordinary Std declarations, and StringMap was never authenticated. | — |
| Trusted roles | OWNER-FACTS-001's `unique-owner` crossing role on `HashMap[K, V]` (M1) and `BTree[K, V, C]` (M2), projected through `.bki`; hostile reconstruction rejects a forged role | T19, T33 |
| Grants | The Std.Kernel and Std.Memory grants are re-issued for their changed graphs (`pwsh ./tools/buk.ps1 grants`). bsum's grant is re-issued after its new Std.Memory dependency and re-lock (`locks -Apply`). | the grants step of `validate` |
| Primitive inventory (`status/compiler-primitives.json`) | No row added or deleted. The ProcessSeed and FreshIdentity rows belong to STD-MEMORY-001 M3 and the HashState rows to STD-CORE-001 M3. | — |
| `[unsafe] modules` | Std.Memory adds `Collections.RawTable` and `Collections.BTree`, and lists `Collections` if STD-MEMORY-001 did not | T35 |
| `status/stdlib-capabilities.json` | New row `std.maps` (HashMap, HashSet, OrderedMap, OrderedSet): `implementation-active` after M1, `implemented` after M2 | T3–T25, T33 |
|  | `std.queues` is rewritten (Deque, PriorityQueue and BitSet; `Queue` dropped by SR27): `implemented` after M3 | T26–T29, T33 |
|  | `std.hash` gains the per-map seed evidence of `HashSeed.Fresh` | T16 |
|  | `std.json` drops its HASHMAP-001 blocker text | — |
|  | Promotion to `validated` is STD-QUALIFY-001's audit | — |

## Performance evidence

**STR gates** (deterministic; plan §7.5):

| Row | Gate |
| --- | --- |
| STR-1 | In the O2 IR of `HashMap[u64, u64].Get`, instantiated in a consumer package, the probe loop contains no call instruction: the DefaultHasher members, the `Key` members and the RawTable group helpers inline through INLINE-CAPSULE-001. It does one unaligned eight-byte control load per group and no allocation. |
| STR-2 | In the O2 IR of `HashMap[String, u64].Get(StringView)`, nothing calls a DefaultHasher member or a RawTable helper, and nothing allocates. Candidate confirmation may call `bcmp`. |
| STR-3 | Inserting n entries into `Create()` allocates exactly once per bucket-count doubling from `GroupWidth` buckets. `WithCapacity(n)` or `Reserve(n)` followed by n insertions allocates once. `GetOrInsertWith` on a present key allocates nothing. Tombstone churn allocates nothing after warm-up. `Clear` keeps the block. |
| STR-4 | OrderedMap: `Set` on a present key allocates nothing; an insertion allocates exactly the nodes its splits create (excluding Collect's spares); `Remove` allocates nothing. |
| STR-5 | Deque and PriorityQueue allocate nothing at a steady size after warm-up. BitSet `Add` below the capacity allocates nothing. |
| STR-6 | Collect from exact-size sources allocates once for HashMap, HashSet, Deque and PriorityQueue. A `HashMap[u64, u64]` clone allocates once. |
| STR-7 | bsum's grouping core allocates once per distinct key plus once per table growth. |

**MEAS rows** (recorded, never gates; P6; `bench/std/collections/` programs
under `bukc measure native` against STD-HARNESS-001's pinned baselines, plan
§10):

| Row | Workload | Baseline |
| --- | --- | --- |
| MEAS-1 | `HashMap[u64, u64]`: insert into an empty and a reserved map, hit, miss, remove and iterate, at 10^3, 10^5 and 10^7 entries | hashbrown (foldhash); Abseil `flat_hash_map` for context |
| MEAS-2 | `HashMap[String, u64]` with 8-, 16- and 32-byte keys and StringView lookups | the same |
| MEAS-3 | word grouping with `GetOrInsertWith` over a fixed text | hashbrown's entry API |
| MEAS-4 | StringMap against `HashMap[String, u64]` at 10^3, recorded once before deletion (HASHMAP-001) | StringMap |
| MEAS-5 | `OrderedMap[u64, u64]`: random and sorted insert, lookup, range scan and remove; a node-capacity sweep over 5, 7, 11 and 15 through the const-generic core | Rust `BTreeMap` |
| MEAS-6 | Deque: FIFO `Add`/`PopFirst`, a mix at both ends, iteration across the wrap | Rust `VecDeque` |
| MEAS-7 | PriorityQueue: random `Add`/`Pop`; `From` heapify | Rust `BinaryHeap` |
| MEAS-8 | BitSet: Add, Contains, Count, Iter and UnionWith | none in plan §10; recorded alone |
| MEAS-9 | Footprint: each owner's size, and bytes per entry at 10^6 entries | the baselines' sizes |
| MEAS-10 | Compile time (bsum warm, Std cold), suite time, numeric-policy session imports | the previous sprint's record |

HashMap u64 lookups at 10^5 entries more than 25% slower than hashbrown is a
finding that the sprint report explains, not a gate. A SWAR group is expected to
trail hashbrown's SSE2 groups until SIMD lands (tech #66).

**`mirWork` gate** (plan §7.5; performance plan risk K5, decision MW1).
Each landing runs the strict numeric policy three times, and `mirWork` must
be equal in all three. The per-package own and replayed `mirWork` table is a
landing artifact, recorded beside the receipt with its change against the
sprint's base. A landing above 85% of `MaxMirWork` stops the sprint until the
owner decides; the budget is never raised to pass.

## Flagship use

bsum gains `--count-by=<n>`, the Era 1 "groups with a HashMap" criterion
(FLAGSHIP-001 stage 4). It lands with M1.
- In the CSV and TSV modes, `--count-by=<n>` (n is a positive field number)
  prints a second table after the summary. The table has one row per distinct
  value of field n over the non-blank lines of all inputs, with the number of
  lines that hold it, in ascending byte order of the value.
- A line with fewer than n fields counts under the empty value. A field that is
  not UTF-8 is reported once per input, that line is skipped, and the input's
  status becomes 1. With `--lines`, the option is a usage error.
- The scanner copies field n's bytes into one reusable buffer, so the field may
  cross the 4,096-byte read boundary. At each line end it validates the bytes
  (`StringView.FromBytes`) and runs
  `let count = try groups.GetOrInsertWith(key, || (try key.ToOwned(in: storage), 0));`
  then `count += 1;` (VIEW-PLACES-001) on a `HashMap[String, usize]`. The key is
  borrowed for the probe and owned only on first sight (STR-7); `GetOrInsertWith`
  is the right member here because the probe is a view of a reused buffer and
  the stored key must be a copy. The output sorts `(key, count)` rows by
  `StringView.Compare`, so table order never reaches the output (SR13).
- bsum's manifest gains Std.Memory and is re-locked. Its grant is re-issued.
  `dogfood/bsum/README.md` documents the option and stage 4. The HashMap half
  of pain point 11 is removed.
- **M2.** `--count-by` prints its groups in key order through an
  `OrderedMap[String, usize]`, which deletes bsum's post-sort.
- **M3.** None: bsum has no queue, heap or bit-set use. SR1's per-landing
  rule records the exception; M1, M2 and M4 carry the sprint's use.
- **M4.** The group table is built with `Collect` from the counted pairs.

## Adoption list

- **Removed by this sprint.**
  - StringMap, the linear scan on HASHMAP-001's adoption list.
  - The HashMap half of bsum pain point 11.
  - Foundation's `Comparator[T]` and v1's PriorityQueue comparator (SR27).
  - The `std.json` blocker that waits for HASHMAP-001.
- **Created by this sprint.** None. A stand-in that an entry probe would force
  is not written: the milestone stops, and the gap goes to the probe's owner
  (plan §13).
- **Handed over** (not stand-ins):
  - Serialize and Deserialize for these collections go to STD-DATA-001 (API H7,
    F9).
  - The OsString and Path Key conformances go to STD-PLATFORM-002.
  - Deque adoption in Std.Runtime's queues is the async sprints' choice.

## Exit and stop conditions

- **Landable boundaries.** After M1 (HashMap and HashSet replace StringMap;
  bsum groups), after M2, after M3 and after M4. Each landing is a full slice:
  a tier-C review on the three surfaces, with the pre-review after M1; an S3
  receipt; `land -Rebase`.
- **W4.** A milestone that is not clear after two review rounds or twelve hours
  lands nothing past the previous boundary. Its remainder becomes a follow-up
  spec that keeps this spec's acceptance.
- **Stop rules.**
  - A failing entry probe stops its milestone before any production edit, with
    the exact blocker recorded.
  - Any model divergence stops the milestone until its cause is fixed.
  - An STR gate that fails because of a compiler gap is repaired at its owner
    (INLINE-CAPSULE-001, OWNER-FACTS-001, RELATION-SOURCE-001,
    OPAQUE-RESULT-001), never with a Std workaround.
  - Never add a String-specific map method, a `Lookup` conversion or a second
    probe route.
  - Numeric-policy session imports above 85% of the limit stop the sprint (plan
    §13).
  - After two similar failures, trace the facts and change the hypothesis.
- **`mirWork`.** A landing whose `mirWork` (strict numeric policy, three equal
  runs) exceeds 85% of `MaxMirWork` stops the sprint until the owner decides;
  the budget is never raised (plan §7.5, MW1).

## Documents and ledgers to update

- **Std owners.**
  - `std/collections.md`:
    - the inventory, with Deque as the queue and the Map/Set/Queue/Deque
      sentence corrected;
    - the map members and the policy table;
    - lookups by `K.Lookup` and literal keys;
    - seeds, `HashSeed.Fresh` and the threat model;
    - iteration order as a non-contract;
    - B-tree capacity, the reservation rule and the worst case;
    - the PriorityQueue rule (least first, Ord-only);
    - BitSet;
    - Collect, Clone and Debug;
    - the creation exception for ordered collections;
    - the StringMap sentence removed;
    - the implemented subset moved, with evidence.
  - `std/foundation-api.md`: the collection declarations, MapAddError,
    DisjointKeyError and `HashSeed.Fresh`; `Comparator[T]` removed.
  - `std/package-architecture.md`: the Std.Memory module table with the
    RawTable and BTree cores.
  - `std/globalization.md`: the Comparator sentence.
- **Absorbed specs.** `roadmap/slices/HASHMAP-001.md` (owning milestone M1) and
  `roadmap/slices/QUEUE-001.md` (owning milestone M3; `Queue` dropped) each gain
  a header line naming the owner.
- **Roadmap.** `roadmap/finishing-map.md`: the "Groups with a HashMap" row with
  its evidence. The roadmap lane table follows.
- **Flagship.** `dogfood/bsum/README.md`, `dogfood/bsum/PAIN-POINTS.md`, and the
  stage table of `roadmap/slices/FLAGSHIP-001.md`.
- **Status.** `status/stdlib-capabilities.json` (`std.maps`, `std.queues`,
  `std.hash`, `std.json`), and `development/test-affinity.json` for any new F#
  test file.
