// What this file is:
// LayerScope and the layered binder stores (PERF-IDENTITY-001 T4.7 overlay interner).
// What it does:
// Lets one package binding open a frame over every shared binder store, so a body binds on
// top of the stores as they stand and its writes either commit (an ordinary body, in
// canonical commit order) or are discarded (a speculative bare-`fails` inference bind).
// Why and how:
// Phase 1 binds serially, so a frame is an undo journal: reads see the stores directly and a
// discarded frame replays its inverse writes in reverse order. Undoing additions in reverse
// order frees dictionary slots so later additions refill them in insertion order, which keeps
// an add-only frame's stores in exactly the enumeration order they had before it; undoing a
// removal restores the entry, possibly in a new slot (contents kept, not order).
// Identities a discarded frame allocated stay consumed: the cursor is not rewound, so no
// identity is ever reused by a different entity, and a store left outside the journal can only
// keep an unreachable entry. Sprint 5 implements the same frame contract with isolated
// per-body layers merged through the same commit: `LayerScope.Fork` is that isolation
// primitive (each registered store forked in registration order at the same locator,
// detach-on-write, child stores rebound), so a worker's logged writes replay into the
// canonical scope exactly as a kept body product's do.
// Retained ordinary bodies and the explicit re-commit observer use a commit-only body frame
// that records the touch sequence (R67). One-shot production binding opens no such frame:
// in order, every keyed overlay entry the body creates and every one it reads past the frozen
// declaration layer. An entry lists the identities it claims and the entries its creation
// created or read, so a hit re-emits the whole entry. A body frame journals nothing; at its
// end every identity the frame allocated must be claimed by a keyed entry (fail closed).
// When the binding keeps body products across requests (FRONT2, T4.7 d), a body frame also logs
// every layered-store write as data (`LayerWrite`), attributed to the keyed entry being created
// or to the body: a replay re-applies an entry's writes only when it allocates the entry, and the
// body's own writes always. Stores are found again by locator: a root store by its registration
// ordinal, a store held in a map by its parent and key.
// Prepared imports share frozen map/list backing. A declaration's first write detaches that
// store; body frames then use its ordinary journal and write log. Only immutable imported
// values are shared, and each consumer owns its scope, store wrappers and completion state.
namespace Buk.Semantics

open System.Collections
open System.Collections.Generic

/// How a keyed overlay entry is named across bodies and snapshots.
type OverlayKey =
    /// A structural type shape (application, constructor, tuple, callable, fixed array,
    /// failure set, constant argument, C function pointer): its content key, spelled from the
    /// catalog by `stableTypeKey` at commit.
    | ShapeKey
    /// A shared entry derived from other identities: its role plus the identities it is
    /// derived from (a function application's template and arguments, a materialized
    /// application, a collection cleanup's owner type).
    | DerivedKey of role: string * subjects: IdentityClaim list
    /// An entry only its creating body owns (a closure or thunk function, a closure
    /// environment, a generative domain, a constant initializer): its role and its ordinal
    /// among the body's owned entries of that role. Never shared, never deduplicated.
    | OwnedKey of role: string

/// Where a layered store is found in one package binding: a root store by its registration
/// ordinal in the scope (roots are created in a fixed order before any body binds), or the store
/// held as the value of a map entry, by that map and the entry's key.
type StoreLocator =
    | RootStore of int
    | ChildStore of parent: StoreLocator * key: obj
    /// A store created inside a body frame and not yet placed in a map: never logged.
    | PendingStore

/// One write a body frame made to a layered store, as data (keys and values boxed).
type LayerWrite =
    | MapAdd of StoreLocator * key: obj * value: obj
    | MapSet of StoreLocator * key: obj * value: obj
    | MapRemove of StoreLocator * key: obj
    /// A first-wins offer: `value` is added under `key` when the key is absent. Logged whether or
    /// not it added, so a replay decides again against the stores as they stand.
    | MapOffer of StoreLocator * key: obj * value: obj
    | MapClear of StoreLocator
    | SetAdd of StoreLocator * value: obj
    | SetRemove of StoreLocator * value: obj
    | ListAdd of StoreLocator * value: obj
    | ListAddRange of StoreLocator * values: obj array
    | ListSet of StoreLocator * index: int * value: obj
    | ListClear of StoreLocator
    /// The value a map holds under `key` was mutated in place with `value` (a typed mutation
    /// its store owner defines: a mutable field set, or an item added when absent).
    | MapMutated of StoreLocator * key: obj * value: obj * mutation: StoreMutation

/// An in-place mutation of a store value: its name (diagnostics) and how it applies a translated
/// argument to the held value. Defined by the store's owner next to the mutable field.
and StoreMutation =
    { Name: string
      Apply: obj -> obj -> unit }

/// A layered store as replay sees it: its locator, whether it is a body-owned output list
/// (appended per body in commit order, never deduplicated), and the replay of one logged write
/// whose keys and values `translate` maps into this binding.
[<AllowNullLiteral>]
type ILayerStore =
    abstract Locator: StoreLocator with get, set
    abstract BodyOwned: bool
    abstract Describe: string
    /// The store held under `key` (a map of stores), when present.
    abstract Child: key: obj -> ILayerStore option
    abstract Replay: write: LayerWrite * translate: (obj -> obj) -> unit
    /// A private counterpart of this store registered in `scope` (T5.2): it starts from this
    /// store's current contents and detaches on its first write, so a worker binding against
    /// the fork never writes the canonical store. Values are shared under the same law as
    /// `Share`; an owner of mutable values clones them at its own fork boundary.
    abstract ForkShell: scope: LayerScope -> ILayerStore
    /// Replaces the child stores this store holds with their forked counterparts.
    abstract RebindForks: forkOf: (ILayerStore -> ILayerStore) -> unit

/// One keyed overlay entry: the identities it claims and the entries its creation created or
/// read, in order, and (when the scope logs writes) the store writes its creation made. Its
/// primary identity is its first claim.
and [<AllowNullLiteral>] OverlayEntry(key: OverlayKey) =
    member _.Key = key
    member val Events = ResizeArray<OverlayEvent>()

    /// The entry's primary identity: its first claim. A store write of its creation may
    /// precede that claim in `Events`, so the primary is never just the first event.
    member this.PrimaryClaim =
        this.Events
        |> Seq.tryPick (function
            | Claimed claim -> Some claim
            | Created _
            | Referenced _
            | Wrote _ -> None)

and OverlayEvent =
    | Claimed of IdentityClaim
    | Created of OverlayEntry
    | Referenced of OverlayEntry
    | Wrote of LayerWrite

/// The frames of one package binding. Writes made while a speculative frame is open are
/// journaled and undone when the frame is discarded; committed frames keep their writes.
and [<AllowNullLiteral>] LayerScope() =
    let frames = Stack<ResizeArray<unit -> unit>>()
    let entries = Dictionary<IdentityClaim, OverlayEntry>()

    let derived =
        Dictionary<string * IdentityClaim list, OverlayEntry>(HashIdentity.Structural)

    let creating = Stack<OverlayEntry>()
    let touched = HashSet<OverlayEntry>(HashIdentity.Reference)
    let created = ResizeArray<OverlayEntry>()
    let stores = ResizeArray<ILayerStore>()
    let forks = Dictionary<ILayerStore, ILayerStore>(HashIdentity.Reference)
    let mutable frontier: SemanticContext option = None
    let mutable importFrontier: SemanticContext option = None
    let mutable body: ResizeArray<OverlayEvent> = null
    let mutable logWrites = false
    let mutable detached = false
    let mutable attached = 0
    let mutable attributing: OverlayEntry = null
    let createdHere = HashSet<IdentityClaim>()
    let mutable unreplayable: string option = None

    // The creation depth at which the current `Within` attribution began.
    let mutable attributingDepth = 0

    // The event list a touch or write belongs to: the innermost of an entry being created and
    // the entry a `Within` consequence attaches to, else the body frame itself. A consequence
    // that runs while an enclosing entry is still being created belongs to the entry it is a
    // consequence of, not the enclosing one: a replay that skips that entry (the target holds
    // it) must skip its consequences with it.
    let append event =
        if not (isNull attributing) && creating.Count = attributingDepth then
            attributing.Events.Add event
        elif creating.Count > 0 then
            creating.Peek().Events.Add event
        else
            body.Add event

    let touch entry =
        if creating.Count > 0 || not (isNull attributing) then
            append (Referenced entry)
        elif touched.Add entry then
            body.Add(Referenced entry)

    /// Freezes the declaration layer: the frontier body frames allocate from.
    member _.Freeze(context: SemanticContext) = frontier <- Some context

    /// The frozen declaration layer's frontier, once frozen.
    member _.Frontier = frontier

    /// Records the bottom layer (rulings R23, R49): the imports' allocation frontier the
    /// declaration layer starts from. Identities below it belong to the import layer.
    member _.FreezeImports(context: SemanticContext) = importFrontier <- Some context

    /// The import layer's frontier, once recorded.
    member _.ImportFrontier = importFrontier

    /// Whether body frames log their layered-store writes (a binding that keeps body products).
    member _.LogWrites
        with get () = logWrites
        and set value = logWrites <- value

    /// Registers a store; a store created outside a body frame is a root store.
    member _.Register(store: ILayerStore) =
        if isNull body && not detached then
            store.Locator <- RootStore stores.Count
            stores.Add store
        else
            store.Locator <- PendingStore

    /// The store a locator names in this binding; `translate` maps a logged key into it.
    member this.Resolve(locator: StoreLocator, translate: obj -> obj) : ILayerStore =
        match locator with
        | RootStore index when index < stores.Count -> stores[index]
        | RootStore index -> invalidOp $"BND005 a replayed write names root store {index} that this binding lacks"
        | ChildStore(parent, key) ->
            match this.Resolve(parent, translate).Child(translate key) with
            | Some store -> store
            | None -> invalidOp "BND005 a replayed write names a child store this binding lacks"
        | PendingStore -> invalidOp "BND005 a replayed write names a store that was never placed"

    /// Logs one write of a store while a logging body frame records. A write to a shared store
    /// outside a keyed entry makes the body's product unreplayable: whether a fresh bind makes it
    /// can depend on what earlier bodies wrote, which no sharing signature records.
    /// A `bodyDetermined` write (an in-place mutation whose occurrence depends only on the body's
    /// own syntax) never refuses. A write made while a keyed entry is being created is that
    /// entry's creation write and is logged inside it (in chronological order among its
    /// events, so a replay applies writes in their original order); any other write is
    /// logged at the body's top level.
    member _.Wrote(store: ILayerStore, write: LayerWrite, ?bodyDetermined: bool) =
        if logWrites && not (isNull body) then
            match store.Locator with
            | PendingStore -> ()
            | _ ->
                if
                    creating.Count = 0
                    && attached = 0
                    && not store.BodyOwned
                    && not (defaultArg bodyDetermined false)
                    && unreplayable.IsNone
                then
                    unreplayable <- Some $"shared write outside an entry: {store.Describe}"

                append (Wrote write)

    /// Whether a body frame logging its writes is open.
    member _.Logging = logWrites && not (isNull body)

    /// Why the body frame being recorded cannot be replayed, if it cannot.
    member _.Unreplayable = unreplayable

    /// Marks the body frame being recorded unreplayable.
    member _.RefuseReplay(reason: string) =
        if not (isNull body) && unreplayable.IsNone then
            unreplayable <- Some reason

    /// Runs `action` with store registration detached: a store it creates (a translated nested
    /// store of a kept or replayed product) is never a root store.
    member _.Detached(action: unit -> 'T) =
        let previous = detached
        detached <- true

        try
            action ()
        finally
            detached <- previous


    /// Runs `action` as part of creating the entry whose primary identity is `primary`, when this
    /// body frame created that entry: writes the creation implies later in the body (adopting a
    /// generated application) are then the entry's consequences, not shared writes of the body,
    /// and are logged inside that entry (after its creation events) so a replay applies or
    /// skips them with it.
    member _.Within(primary: IdentityClaim, action: unit -> 'T) =
        if not (isNull body) && createdHere.Contains primary then
            attached <- attached + 1

            let previous = attributing
            let previousDepth = attributingDepth

            match entries.TryGetValue primary with
            | true, entry ->
                attributing <- entry
                attributingDepth <- creating.Count
            | _ -> ()

            try
                action ()
            finally
                attributing <- previous
                attributingDepth <- previousDepth
                attached <- attached - 1
        else
            action ()

    /// Whether the body frame being recorded created the entry whose primary identity is `primary`.
    member _.CreatedHere(primary: IdentityClaim) =
        not (isNull body) && createdHere.Contains primary

    /// The registered entry whose primary identity is `primary`.
    member _.TryEntry(primary: IdentityClaim) =
        match entries.TryGetValue primary with
        | true, entry -> Some entry
        | _ -> None

    /// The registered derived entry of a role and subjects.
    member _.TryDerived(role: string, subjects: IdentityClaim list) =
        match derived.TryGetValue((role, subjects)) with
        | true, entry -> Some entry
        | _ -> None

    /// Registers an entry a replayed product contributes, so later bodies' reads touch it.
    member _.Adopt(entry: OverlayEntry) =
        match entry.Key with
        | DerivedKey(role, subjects) -> derived[(role, subjects)] <- entry
        | ShapeKey
        | OwnedKey _ -> ()

        match entry.PrimaryClaim with
        | Some primary -> entries[primary] <- entry
        | _ -> ()

    /// Whether a body frame is recording its touch sequence.
    member _.Recording = not (isNull body)

    /// Opens a body frame.
    member _.BeginBody() =
        if not (isNull body) then
            invalidOp "BND002 a body frame opened inside another body frame"

        body <- ResizeArray()
        touched.Clear()
        created.Clear()
        createdHere.Clear()
        unreplayable <- None

    /// Closes a body frame and returns its touch sequence. Every identity the frame allocated
    /// between `before` and `after`, locals and cleanups excepted (body ordinals), must be
    /// claimed by an entry the frame created.
    member _.EndBody(before: SemanticContext, after: SemanticContext) =
        if creating.Count > 0 then
            invalidOp "BND002 a body frame closed while a keyed overlay entry was still open"

        let claimed = HashSet<IdentityClaim>()

        for entry in created do
            for event in entry.Events do
                match event with
                | Claimed claim -> claimed.Add claim |> ignore
                | Created _
                | Referenced _
                | Wrote _ -> ()

        for domain in
            [ TypeDomain
              FunctionDomain
              BodyDomain
              FieldDomain
              CaseDomain
              InterfaceDomain
              ConformanceDomain ] do
            for value = SemanticContext.next domain before to SemanticContext.next domain after - 1 do
                if not (claimed.Contains { Domain = domain; Value = value }) then
                    invalidOp
                        $"BND002 a body frame allocated {IdentityClaim.domainName domain} {value} without a keyed overlay entry"

        let events = body.ToArray()
        body <- null
        touched.Clear()
        created.Clear()
        createdHere.Clear()
        events

    /// Closes a body frame whose binding failed: its sequence is dropped (the package
    /// reports the body's diagnostics and publishes nothing from it).
    member _.AbandonBody() =
        body <- null
        creating.Clear()
        touched.Clear()
        created.Clear()
        createdHere.Clear()

    /// Starts creating a keyed entry; claims and nested touches attach to it until `Close`.
    member _.Open(key: OverlayKey) =
        if not (isNull body) then
            creating.Push(OverlayEntry key)

    /// Claims an identity for the entry being created.
    member _.Claim(claim: IdentityClaim) =
        if not (isNull body) then
            if creating.Count = 0 then
                invalidOp "BND002 an identity claim outside a keyed overlay entry"

            creating.Peek().Events.Add(Claimed claim)

    /// Finishes the entry being created and registers it by its primary identity and, for a
    /// derived entry, by its role and subjects.
    member _.Close() =
        if not (isNull body) then
            let entry = creating.Pop()

            match entry.Key with
            | DerivedKey(role, subjects) -> derived[(role, subjects)] <- entry
            | _ -> ()

            match entry.PrimaryClaim with
            | Some primary -> entries[primary] <- entry
            | _ ->
                match entry.Key with
                | DerivedKey _ -> ()
                | ShapeKey
                | OwnedKey _ -> invalidOp "BND002 a keyed overlay entry claims no identity"

            created.Add entry

            match entry.PrimaryClaim with
            | Some primary -> createdHere.Add primary |> ignore
            | _ -> ()

            touched.Add entry |> ignore
            append (Created entry)

    /// Creates a leaf entry that claims `claims`, in order.
    member this.Created(key: OverlayKey, claims: IdentityClaim list) =
        if not (isNull body) then
            this.Open key

            for claim in claims do
                this.Claim claim

            this.Close()

    /// Records a read of an existing entry by its primary identity. Only entries a body frame
    /// created are registered, so a read of the declaration layer records nothing.
    member _.Read(primary: IdentityClaim) =
        if not (isNull body) then
            match frontier with
            // A body-created entry's primary identity lies past the frozen frontier, so a read
            // of the declaration layer needs no lookup.
            | Some frontier when primary.Value < SemanticContext.next primary.Domain frontier -> ()
            | _ ->
                match entries.TryGetValue primary with
                | true, entry -> touch entry
                | _ -> ()

    /// Records a read of an existing derived entry by its role and subjects.
    member _.ReadDerived(role: string, subjects: IdentityClaim list) =
        if not (isNull body) then
            match derived.TryGetValue((role, subjects)) with
            | true, entry -> touch entry
            | _ -> ()

    /// Whether a speculative frame is open, so writes must be journaled.
    member _.Journaling = frames.Count > 0

    /// The writes journaled in the innermost open frame (0 outside one): a caller that
    /// pushed a frame reads it to learn whether the scoped stores changed.
    member _.JournalCount = if frames.Count > 0 then frames.Peek().Count else 0

    member _.Record(undo: unit -> unit) =
        if frames.Count > 0 then
            frames.Peek().Add undo

    /// Opens a speculative frame.
    member _.Push() = frames.Push(ResizeArray())

    /// Keeps the innermost frame's writes. Inside an outer frame they stay undoable by it.
    member _.Commit() =
        let top = frames.Pop()

        if frames.Count > 0 then
            frames.Peek().AddRange top

    /// Undoes the innermost frame's writes, newest first.
    member _.Discard() =
        let top = frames.Pop()

        for index = top.Count - 1 downto 0 do
            top[index]()

    /// Runs `body` in a speculative frame that is always discarded.
    member this.Speculate(body: unit -> 'T) =
        this.Push()

        try
            body ()
        finally
            this.Discard()

    /// Initializes a fresh scope as this scope's fork (see `Fork`): the same frontiers and
    /// entry registries, and the canonical-to-private store map its owners rebuild from.
    member internal _.InitializeFork
        (
            sourceFrontier: SemanticContext option,
            sourceImports: SemanticContext option,
            sourceLogWrites: bool,
            map: Dictionary<ILayerStore, ILayerStore>,
            sourceEntries: Dictionary<IdentityClaim, OverlayEntry>,
            sourceDerived: Dictionary<string * IdentityClaim list, OverlayEntry>
        ) =
        frontier <- sourceFrontier
        importFrontier <- sourceImports
        logWrites <- sourceLogWrites

        for KeyValue(store, shell) in map do
            forks[store] <- shell

        for KeyValue(claim, entry) in sourceEntries do
            entries[claim] <- entry

        for KeyValue(key, entry) in sourceDerived do
            derived[key] <- entry

    /// An isolated per-body layer over this scope's stores as they stand (T5.2): every
    /// registered store is forked in registration order, so a logged write's root locator
    /// names the same store in both scopes and the canonical merge can replay it. Child
    /// stores are rebound to their forks. The fork is private scratch: it is discarded
    /// after its body's commit, and this scope is not written while a fork is live.
    member this.Fork() =
        let forked = LayerScope()
        let map = Dictionary<ILayerStore, ILayerStore>(HashIdentity.Reference)
        let shells = ResizeArray<ILayerStore>()

        for store in stores do
            let shell = store.ForkShell forked
            map[store] <- shell
            shells.Add shell

        let rec forkOf (store: ILayerStore) =
            match map.TryGetValue store with
            | true, shell -> shell
            | _ ->
                let shell = forked.Detached(fun () -> store.ForkShell forked)
                map[store] <- shell
                shell.RebindForks forkOf
                shell

        for shell in shells do
            shell.RebindForks forkOf

        forked.InitializeFork(frontier, importFrontier, logWrites, map, entries, derived)
        forked

    /// The private counterpart of a canonical store in this forked scope.
    member _.ForkOf(store: ILayerStore) =
        match forks.TryGetValue store with
        | true, shell -> shell
        | _ -> invalidOp "BND005 a forked scope does not hold a counterpart of this store"

    /// The private counterpart of a canonical store, at its concrete store type.
    member this.Forked<'Store when 'Store :> ILayerStore>(store: 'Store) : 'Store =
        unbox<'Store> (box (this.ForkOf store))

/// Immutable dictionary backing shared by import layers. The owning store freezes its table
/// and detaches before its next write; callers cannot recover a mutable dictionary.
type FrozenLayerMap<'K, 'V when 'K: equality> internal (table: Dictionary<'K, 'V>) =
    member internal _.Table = table
    member _.Count = table.Count

/// A dictionary whose writes are journaled by its scope and logged by a logging body frame.
type LayerMap<'K, 'V when 'K: equality>(scope: LayerScope, table: Dictionary<'K, 'V>, _registered: unit) =
    static let holdsStores = typeof<ILayerStore>.IsAssignableFrom typeof<'V>

    let mutable locator = PendingStore
    let mutable owned = false
    let mutable journaled = true
    let mutable table = table
    let mutable shared = false

    let writable () =
        if shared then
            table <- Dictionary<'K, 'V>(table, table.Comparer)
            shared <- false

    let place (key: 'K) (value: 'V) =
        if holdsStores then
            match box value with
            | :? ILayerStore as child -> child.Locator <- ChildStore(locator, box key)
            | _ -> ()

    new(scope: LayerScope, table: Dictionary<'K, 'V>) as this =
        LayerMap<'K, 'V>(scope, table, ())
        then scope.Register this

    new(scope: LayerScope) = LayerMap<'K, 'V>(scope, Dictionary<'K, 'V>())

    new(scope: LayerScope, items: seq<KeyValuePair<'K, 'V>>) = LayerMap<'K, 'V>(scope, Dictionary<'K, 'V>(items))

    new(scope: LayerScope, bottom: FrozenLayerMap<'K, 'V>) as this =
        LayerMap<'K, 'V>(scope, bottom.Table)
        then this.Share() |> ignore

    /// Values must be immutable at the owning import boundary. Nested mutable stores require
    /// their owner's independent reconstruction and must never be shared through this method.
    member _.Share() =
        shared <- true
        FrozenLayerMap table

    /// Marks this fork's backing shared with its canonical store: the first write detaches it.
    member internal _.DetachOnWrite() = shared <- true

    /// Carries the canonical store's output/journal flags onto its fork.
    member internal _.AdoptForkFlags(sourceOwned: bool, sourceJournaled: bool) =
        owned <- sourceOwned
        journaled <- sourceJournaled

    /// The private counterpart of this map in `newScope` (see ILayerStore.ForkShell). When
    /// the map holds child stores, `RebindForks` replaces them before the fork is used.
    member _.Fork(newScope: LayerScope) =
        let copy = LayerMap<'K, 'V>(newScope, table)
        copy.DetachOnWrite()
        copy.AdoptForkFlags(owned, journaled)
        copy

    /// Replaces the child stores this fork holds with their own forks, at their child
    /// locators under this fork (see ILayerStore.RebindForks).
    member _.RebindForks(forkOf: ILayerStore -> ILayerStore) =
        if holdsStores then
            let rebound = Dictionary<'K, 'V>(table.Comparer)

            for KeyValue(key, value) in table do
                let child = forkOf (box value :?> ILayerStore)
                child.Locator <- ChildStore(locator, box key)
                rebound[key] <- unbox<'V> (box child)

            table <- rebound
            shared <- false

    /// Marks the map a body-owned output (see ILayerStore).
    member this.Owned() =
        owned <- true
        this

    /// Exempts the map from speculative frames: its writes survive a discarded frame (they are
    /// still logged for a kept body product).
    member this.Unjournaled() =
        journaled <- false
        this

    member _.Count = table.Count
    member _.Keys = table.Keys
    member _.Values = table.Values
    member _.ContainsKey key = table.ContainsKey key

    member _.TryGetValue(key, [<System.Runtime.InteropServices.Out>] value: byref<'V>) = table.TryGetValue(key, &value)

    member this.Add(key, value) =
        writable ()
        table.Add(key, value)
        place key value

        if journaled && scope.Journaling then
            scope.Record(fun () -> table.Remove key |> ignore)

        if scope.Logging then
            scope.Wrote(this, MapAdd(locator, box key, box value))

    member this.TryAdd(key, value) =
        if table.ContainsKey key then
            false
        else
            this.Add(key, value)
            true

    /// Adds `value` under `key` when the key is absent (first wins). The caller ignores whether it
    /// added and calls it only as the body being bound demands, so a replay re-offers it.
    member this.Offer(key: 'K, value: 'V) =
        if not (table.ContainsKey key) then
            writable ()
            table.Add(key, value)
            place key value

            if journaled && scope.Journaling then
                scope.Record(fun () -> table.Remove key |> ignore)

        if scope.Logging then
            scope.Wrote(this, MapOffer(locator, box key, box value), true)

    member this.Item
        with get key = table[key]
        and set key value =
            writable ()

            if journaled && scope.Journaling then
                match table.TryGetValue key with
                | true, previous -> scope.Record(fun () -> table[key] <- previous)
                | _ -> scope.Record(fun () -> table.Remove key |> ignore)

            table[key] <- value
            place key value

            if scope.Logging then
                scope.Wrote(this, MapSet(locator, box key, box value))

    member this.Clear() =
        writable ()

        if journaled && scope.Journaling then
            let previous = Seq.toArray table

            scope.Record(fun () ->
                table.Clear()

                for KeyValue(key, value) in previous do
                    table.Add(key, value))

        table.Clear()

        if scope.Logging then
            scope.Wrote(this, MapClear locator)

    member this.Remove(key: 'K) =
        match table.TryGetValue key with
        | true, previous ->
            writable ()
            table.Remove key |> ignore

            if journaled && scope.Journaling then
                scope.Record(fun () -> table.Add(key, previous))

            if scope.Logging then
                scope.Wrote(this, MapRemove(locator, box key))

            true
        | _ -> false

    /// Logs that the value held under `key` was mutated in place by `mutation` with `value`. The
    /// caller made the mutation and journals its undo, and guarantees that whether it happens
    /// depends only on the body being bound (an item of the body's own positions added when
    /// absent, a set inside the entry the body creates). A replay applies it to the held value,
    /// which may already hold it (a kept value is captured when its body ends), so a mutation
    /// is idempotent.
    member this.Mutated(key: 'K, value: obj, mutation: StoreMutation) =
        if scope.Logging then
            scope.Wrote(this, MapMutated(locator, box key, value, mutation), true)

    interface ILayerStore with
        member _.Locator
            with get () = locator
            and set value = locator <- value

        member _.BodyOwned = owned
        member _.Describe = $"LayerMap<{typeof<'K>.Name}, {typeof<'V>.Name}>"

        member _.Child(key: obj) =
            match table.TryGetValue(unbox<'K> key) with
            | true, value ->
                match box value with
                | :? ILayerStore as child -> Some child
                | _ -> None
            | _ -> None

        member this.Replay(write, translate) =
            match write with
            | MapAdd(_, key, value) -> this.Add(unbox<'K> (translate key), unbox<'V> (translate value))
            | MapSet(_, key, value) -> this[unbox<'K> (translate key)] <- unbox<'V> (translate value)
            | MapRemove(_, key) -> this.Remove(unbox<'K> (translate key)) |> ignore
            | MapOffer(_, key, value) -> this.Offer(unbox<'K> (translate key), unbox<'V> (translate value))
            | MapClear _ -> this.Clear()
            | MapMutated(_, key, value, mutation) ->
                mutation.Apply (box table[unbox<'K> (translate key)]) (translate value)
            | _ -> invalidOp $"BND005 a replayed write does not fit {(this :> ILayerStore).Describe}"

        member this.ForkShell(newScope) = this.Fork newScope :> ILayerStore
        member this.RebindForks forkOf = this.RebindForks forkOf

    interface IReadOnlyDictionary<'K, 'V> with
        member _.Count = table.Count
        member _.Keys = table.Keys
        member _.Values = table.Values
        member _.ContainsKey key = table.ContainsKey key
        member _.TryGetValue(key, value) = table.TryGetValue(key, &value)

        member _.Item
            with get key = table[key]

    interface IEnumerable<KeyValuePair<'K, 'V>> with
        member _.GetEnumerator() =
            (table :> IEnumerable<_>).GetEnumerator()

    interface IEnumerable with
        member _.GetEnumerator() = (table :> IEnumerable).GetEnumerator()

/// A hash set whose writes are journaled by its scope and logged by a logging body frame.
type LayerSet<'T when 'T: equality>(scope: LayerScope, table: HashSet<'T>, _registered: unit) =
    let mutable locator = PendingStore
    let mutable owned = false

    new(scope: LayerScope, table: HashSet<'T>) as this =
        LayerSet<'T>(scope, table, ())
        then scope.Register this

    new(scope: LayerScope) = LayerSet<'T>(scope, HashSet<'T>())

    /// Marks the set a body-owned output (see ILayerStore).
    member this.Owned() =
        owned <- true
        this

    /// Carries the canonical store's output flag onto its fork.
    member internal _.AdoptForkFlags(sourceOwned: bool) = owned <- sourceOwned

    /// The private counterpart of this set in `newScope`: an eager copy of its members
    /// (sets have no detach-on-write backing).
    member _.Fork(newScope: LayerScope) =
        let copy = LayerSet<'T>(newScope, HashSet<'T>(table, table.Comparer))
        copy.AdoptForkFlags owned
        copy

    member _.Count = table.Count
    member _.Contains value = table.Contains value

    member this.Add value =
        let added = table.Add value

        if added && scope.Journaling then
            scope.Record(fun () -> table.Remove value |> ignore)

        if added && scope.Logging then
            scope.Wrote(this, SetAdd(locator, box value))

        added

    member this.Remove value =
        let removed = table.Remove value

        if removed && scope.Journaling then
            scope.Record(fun () -> table.Add value |> ignore)

        if removed && scope.Logging then
            scope.Wrote(this, SetRemove(locator, box value))

        removed

    interface ILayerStore with
        member _.Locator
            with get () = locator
            and set value = locator <- value

        member _.BodyOwned = owned
        member _.Describe = $"LayerSet<{typeof<'T>.Name}>"
        member _.Child _ = None

        member this.Replay(write, translate) =
            match write with
            | SetAdd(_, value) -> this.Add(unbox<'T> (translate value)) |> ignore
            | SetRemove(_, value) -> this.Remove(unbox<'T> (translate value)) |> ignore
            | _ -> invalidOp $"BND005 a replayed write does not fit {(this :> ILayerStore).Describe}"

        member this.ForkShell(newScope) = this.Fork newScope :> ILayerStore
        member _.RebindForks _ = ()

    interface IEnumerable<'T> with
        member _.GetEnumerator() =
            (table :> IEnumerable<_>).GetEnumerator()

    interface IEnumerable with
        member _.GetEnumerator() = (table :> IEnumerable).GetEnumerator()

/// Immutable list backing; sharing it gives a request its own list on the first write.
type FrozenLayerList<'T> internal (items: ResizeArray<'T>) =
    member internal _.Items = items

/// An append-ordered list whose writes are journaled by its scope and logged by a logging body
/// frame.
type LayerList<'T>(scope: LayerScope, items: ResizeArray<'T>, _registered: unit) =
    let mutable locator = PendingStore
    let mutable owned = false
    let mutable items = items
    let mutable shared = false

    let writable () =
        if shared then
            items <- ResizeArray<'T>(items)
            shared <- false

    new(scope: LayerScope, items: ResizeArray<'T>) as this =
        LayerList<'T>(scope, items, ())
        then scope.Register this

    new(scope: LayerScope) = LayerList<'T>(scope, ResizeArray<'T>())

    new(scope: LayerScope, initial: seq<'T>) = LayerList<'T>(scope, ResizeArray<'T>(initial))

    new(scope: LayerScope, bottom: FrozenLayerList<'T>) as this =
        LayerList<'T>(scope, bottom.Items)
        then this.Share() |> ignore

    /// Only immutable values may enter a shared import list.
    member _.Share() =
        shared <- true
        FrozenLayerList items

    /// Marks this fork's backing shared with its canonical store: the first write detaches it.
    member internal _.DetachOnWrite() = shared <- true

    /// Carries the canonical store's output flag onto its fork.
    member internal _.AdoptForkFlags(sourceOwned: bool) = owned <- sourceOwned

    /// The private counterpart of this list in `newScope` (see ILayerStore.ForkShell).
    member _.Fork(newScope: LayerScope) =
        let copy = LayerList<'T>(newScope, items)
        copy.DetachOnWrite()
        copy.AdoptForkFlags owned
        copy

    /// Marks the list a body-owned output (see ILayerStore).
    member this.Owned() =
        owned <- true
        this

    member _.Count = items.Count

    member this.Item
        with get index = items[index]
        and set index value =
            writable ()
            let previous = items[index]
            items[index] <- value

            if scope.Journaling then
                scope.Record(fun () -> items[index] <- previous)

            if scope.Logging then
                scope.Wrote(this, ListSet(locator, index, box value))

    member this.Add value =
        writable ()
        items.Add value

        if scope.Journaling then
            scope.Record(fun () -> items.RemoveAt(items.Count - 1))

        if scope.Logging then
            scope.Wrote(this, ListAdd(locator, box value))

    member this.AddRange(values: seq<'T>) =
        writable ()
        let first = items.Count
        items.AddRange values

        if scope.Journaling then
            scope.Record(fun () -> items.RemoveRange(first, items.Count - first))

        if scope.Logging then
            let added = Array.init (items.Count - first) (fun index -> box items[first + index])
            scope.Wrote(this, ListAddRange(locator, added))

    member this.Clear() =
        writable ()

        if scope.Journaling then
            let previous = items.ToArray()
            scope.Record(fun () -> items.AddRange previous)

        items.Clear()

        if scope.Logging then
            scope.Wrote(this, ListClear locator)

    member _.ToArray() = items.ToArray()
    member _.Exists predicate = items.Exists predicate

    interface ILayerStore with
        member _.Locator
            with get () = locator
            and set value = locator <- value

        member _.BodyOwned = owned
        member _.Describe = $"LayerList<{typeof<'T>.Name}>"
        member _.Child _ = None

        member this.Replay(write, translate) =
            match write with
            | ListAdd(_, value) -> this.Add(unbox<'T> (translate value))
            | ListAddRange(_, values) -> this.AddRange(values |> Array.map (translate >> unbox<'T>))
            | ListSet(_, index, value) -> this[index] <- unbox<'T> (translate value)
            | ListClear _ -> this.Clear()
            | _ -> invalidOp $"BND005 a replayed write does not fit {(this :> ILayerStore).Describe}"

        member this.ForkShell(newScope) = this.Fork newScope :> ILayerStore
        member _.RebindForks _ = ()

    interface IReadOnlyList<'T> with
        member _.Count = items.Count

        member _.Item
            with get index = items[index]

    interface IEnumerable<'T> with
        member _.GetEnumerator() =
            (items :> IEnumerable<_>).GetEnumerator()

    interface IEnumerable with
        member _.GetEnumerator() = (items :> IEnumerable).GetEnumerator()
