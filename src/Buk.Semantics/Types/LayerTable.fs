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
// every store's enumeration order exactly as if the discarded writes never happened.
// Identities a discarded frame allocated stay consumed: the cursor is not rewound, so no
// identity is ever reused by a different entity, and a store left outside the journal can only
// keep an unreachable entry. Sprint 5 implements the same frame contract with isolated
// per-body layers merged through the same commit.
namespace Buk.Semantics

open System.Collections
open System.Collections.Generic

/// The frames of one package binding. Writes made while a speculative frame is open are
/// journaled and undone when the frame is discarded; committed frames keep their writes.
[<AllowNullLiteral>]
type LayerScope() =
    let frames = Stack<ResizeArray<unit -> unit>>()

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
