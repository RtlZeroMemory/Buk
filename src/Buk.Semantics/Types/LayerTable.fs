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
// per-body layers merged through the same commit.
// Each ordinary body binds in a commit-only body frame that records its touch sequence (R67):
// in order, every keyed overlay entry the body creates and every one it reads past the frozen
// declaration layer. An entry lists the identities it claims and the entries its creation
// created or read, so a hit re-emits the whole entry. A body frame journals nothing; at its
// end every identity the frame allocated must be claimed by a keyed entry (fail closed).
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

/// One keyed overlay entry: the identities it claims and the entries its creation created or
/// read, in order. Its primary identity is its first claim.
[<AllowNullLiteral>]
type OverlayEntry(key: OverlayKey) =
    member _.Key = key
    member val Events = ResizeArray<OverlayEvent>()

and OverlayEvent =
    | Claimed of IdentityClaim
    | Created of OverlayEntry
    | Referenced of OverlayEntry

/// The frames of one package binding. Writes made while a speculative frame is open are
/// journaled and undone when the frame is discarded; committed frames keep their writes.
[<AllowNullLiteral>]
type LayerScope() =
    let frames = Stack<ResizeArray<unit -> unit>>()
    let entries = Dictionary<IdentityClaim, OverlayEntry>()

    let derived =
        Dictionary<string * IdentityClaim list, OverlayEntry>(HashIdentity.Structural)

    let creating = Stack<OverlayEntry>()
    let touched = HashSet<OverlayEntry>(HashIdentity.Reference)
    let created = ResizeArray<OverlayEntry>()
    let mutable frontier: SemanticContext option = None
    let mutable body: ResizeArray<OverlayEvent> = null

    let append event =
        if creating.Count > 0 then
            creating.Peek().Events.Add event
        else
            body.Add event

    let touch entry =
        if creating.Count > 0 then
            creating.Peek().Events.Add(Referenced entry)
        elif touched.Add entry then
            body.Add(Referenced entry)

    /// Freezes the declaration layer: the frontier body frames allocate from.
    member _.Freeze(context: SemanticContext) = frontier <- Some context

    /// The frozen declaration layer's frontier, once frozen.
    member _.Frontier = frontier

    /// Whether a body frame is recording its touch sequence.
    member _.Recording = not (isNull body)

    /// Opens a body frame.
    member _.BeginBody() =
        if not (isNull body) then
            invalidOp "BND002 a body frame opened inside another body frame"

        body <- ResizeArray()
        touched.Clear()
        created.Clear()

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
                | Referenced _ -> ()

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
        events

    /// Closes a body frame whose binding failed: its sequence is dropped (the package
    /// reports the body's diagnostics and publishes nothing from it).
    member _.AbandonBody() =
        body <- null
        creating.Clear()
        touched.Clear()
        created.Clear()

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

            match Seq.tryHead entry.Events with
            | Some(Claimed primary) -> entries[primary] <- entry
            | _ ->
                match entry.Key with
                | DerivedKey _ -> ()
                | ShapeKey
                | OwnedKey _ -> invalidOp "BND002 a keyed overlay entry claims no identity"

            created.Add entry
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

/// A dictionary whose writes are journaled by its scope.
type LayerMap<'K, 'V when 'K: equality>(scope: LayerScope, table: Dictionary<'K, 'V>) =
    new(scope) = LayerMap<'K, 'V>(scope, Dictionary<'K, 'V>())

    new(scope, items: seq<KeyValuePair<'K, 'V>>) = LayerMap<'K, 'V>(scope, Dictionary<'K, 'V>(items))

    member _.Count = table.Count
    member _.Keys = table.Keys
    member _.Values = table.Values
    member _.ContainsKey key = table.ContainsKey key

    member _.TryGetValue(key, [<System.Runtime.InteropServices.Out>] value: byref<'V>) = table.TryGetValue(key, &value)

    member _.Add(key, value) =
        table.Add(key, value)

        if scope.Journaling then
            scope.Record(fun () -> table.Remove key |> ignore)

    member this.TryAdd(key, value) =
        if table.ContainsKey key then
            false
        else
            this.Add(key, value)
            true

    member _.Item
        with get key = table[key]
        and set key value =
            if scope.Journaling then
                match table.TryGetValue key with
                | true, previous -> scope.Record(fun () -> table[key] <- previous)
                | _ -> scope.Record(fun () -> table.Remove key |> ignore)

            table[key] <- value

    member _.Clear() =
        if scope.Journaling then
            let previous = Seq.toArray table

            scope.Record(fun () ->
                table.Clear()

                for KeyValue(key, value) in previous do
                    table.Add(key, value))

        table.Clear()

    member _.Remove(key: 'K) =
        match table.TryGetValue key with
        | true, previous ->
            table.Remove key |> ignore

            if scope.Journaling then
                scope.Record(fun () -> table.Add(key, previous))

            true
        | _ -> false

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

/// A hash set whose writes are journaled by its scope.
type LayerSet<'T when 'T: equality>(scope: LayerScope, table: HashSet<'T>) =
    new(scope) = LayerSet<'T>(scope, HashSet<'T>())

    member _.Count = table.Count
    member _.Contains value = table.Contains value

    member _.Add value =
        let added = table.Add value

        if added && scope.Journaling then
            scope.Record(fun () -> table.Remove value |> ignore)

        added

    member _.Remove value =
        let removed = table.Remove value

        if removed && scope.Journaling then
            scope.Record(fun () -> table.Add value |> ignore)

        removed

    interface IEnumerable<'T> with
        member _.GetEnumerator() =
            (table :> IEnumerable<_>).GetEnumerator()

    interface IEnumerable with
        member _.GetEnumerator() = (table :> IEnumerable).GetEnumerator()

/// An append-ordered list whose writes are journaled by its scope.
type LayerList<'T>(scope: LayerScope, items: ResizeArray<'T>) =
    new(scope) = LayerList<'T>(scope, ResizeArray<'T>())

    new(scope, initial: seq<'T>) = LayerList<'T>(scope, ResizeArray<'T>(initial))

    member _.Count = items.Count

    member _.Item
        with get index = items[index]
        and set index value =
            let previous = items[index]
            items[index] <- value

            if scope.Journaling then
                scope.Record(fun () -> items[index] <- previous)

    member _.Add value =
        items.Add value

        if scope.Journaling then
            scope.Record(fun () -> items.RemoveAt(items.Count - 1))

    member _.AddRange(values: seq<'T>) =
        let first = items.Count
        items.AddRange values

        if scope.Journaling then
            scope.Record(fun () -> items.RemoveRange(first, items.Count - first))

    member _.Clear() =
        if scope.Journaling then
            let previous = items.ToArray()
            scope.Record(fun () -> items.AddRange previous)

        items.Clear()

    member _.ToArray() = items.ToArray()
    member _.Exists predicate = items.Exists predicate

    interface IReadOnlyList<'T> with
        member _.Count = items.Count

        member _.Item
            with get index = items[index]

    interface IEnumerable<'T> with
        member _.GetEnumerator() =
            (items :> IEnumerable<_>).GetEnumerator()

    interface IEnumerable with
        member _.GetEnumerator() = (items :> IEnumerable).GetEnumerator()
