// What this file is:
// SingleFlightLru, the process memo's bounded single-flight table.
// What it does:
// Retains successful values by content key in a bounded LRU. Concurrent requests for one key
// serialize on that key's gate, so the first computes while later ones wait (cancellably) and
// then hit; only a successful value is published, and only when its producer marks it retainable
// (a library compilation that wrote shadow records is not).
// Why and how:
// LibraryCompilationMemo shares several roles (package products, per-bundle import facts,
// per-admission selection indexes and whole-closure import layers) under one retention
// policy. Each role is its own table of this one mechanism, so a failure,
// cancellation, exception or capacity outcome belongs to its own request and the next caller
// computes again. A slot counts its users between enter and leave; an unfilled slot is removed
// by its last user, a filled slot stays until LRU eviction. Every mutable field changes under the
// table lock; computations and callbacks run outside it. Retained waits are scoped by the
// caller's worker budget (`WorkerBudget.Await`), so a waiter never holds the permit its
// gate-owning miss needs.
namespace Buk.Compiler

open System.Collections.Generic
open System.Threading
open Buk.Base

module internal SingleFlightLru =

    type Slot<'T> =
        private
            { Key: ContentHash
              Gate: SemaphoreSlim
              mutable Value: 'T option
              mutable Recency: LinkedListNode<Slot<'T>> option
              mutable Users: int }

    /// A bounded LRU of retained values; the owner bypasses a table of capacity 0.
    type Table<'T> =
        private
            { Capacity: int
              Lock: obj
              Slots: Dictionary<ContentHash, Slot<'T>>
              Recency: LinkedList<Slot<'T>> }

    let create capacity : Table<'T> =
        if capacity < 0 then
            invalidArg (nameof capacity) "single-flight table capacity cannot be negative"

        { Capacity = capacity
          Lock = obj ()
          Slots = Dictionary<ContentHash, Slot<'T>>()
          Recency = LinkedList<Slot<'T>>() }

    let capacity (table: Table<'T>) = table.Capacity

    let private enter (table: Table<'T>) key =
        lock table.Lock (fun () ->
            let slot =
                match table.Slots.TryGetValue key with
                | true, slot -> slot
                | false, _ ->
                    let slot =
                        { Key = key
                          Gate = new SemaphoreSlim(1, 1)
                          Value = None
                          Recency = None
                          Users = 0 }

                    table.Slots.Add(key, slot)
                    slot

            slot.Users <- slot.Users + 1
            slot)

    let private leave (table: Table<'T>) (slot: Slot<'T>) =
        lock table.Lock (fun () ->
            slot.Users <- slot.Users - 1

            if slot.Users = 0 && slot.Value.IsNone then
                table.Slots.Remove slot.Key |> ignore)

    // A hit refreshes recency. Reading under the table lock orders it with eviction.
    let private touch (table: Table<'T>) (slot: Slot<'T>) =
        lock table.Lock (fun () ->
            match slot.Value, slot.Recency with
            | Some value, Some node ->
                table.Recency.Remove node
                table.Recency.AddFirst node
                Some value
            | _ -> None)

    // Publication inserts the newest entry first and evicts from the tail. An evicted slot
    // with active users stays in the table unfilled; its last user removes it on leave.
    let private publish (table: Table<'T>) (slot: Slot<'T>) value =
        lock table.Lock (fun () ->
            slot.Value <- Some value
            slot.Recency <- Some(table.Recency.AddFirst slot)

            while table.Recency.Count > table.Capacity do
                let evicted = table.Recency.Last.Value
                table.Recency.RemoveLast()
                evicted.Value <- None
                evicted.Recency <- None

                if evicted.Users = 0 then
                    table.Slots.Remove evicted.Key |> ignore)

    /// Returns hit applied to the retained value for key, or miss's value computed once.
    ///
    /// wait wraps the cancellable gate wait (a measurement span). Only an Ok from miss that miss
    /// marks retainable is published; an Error, a thrown exception, a cancelled wait or a value
    /// miss withholds retains nothing, and the next caller computes again.
    let obtainWhere
        (table: Table<'T>)
        (cancellation: CancellationToken)
        (wait: (unit -> unit) -> unit)
        key
        (hit: 'T -> Result<'T, 'E>)
        (miss: unit -> Result<'T * bool, 'E>)
        =
        let slot = enter table key

        try
            wait (fun () -> slot.Gate.Wait cancellation)

            try
                match touch table slot with
                | Some value -> hit value
                | None ->
                    miss ()
                    |> Result.map (fun (value, retainable) ->
                        if retainable then
                            publish table slot value

                        value)
            finally
                slot.Gate.Release() |> ignore
        finally
            leave table slot

    /// obtainWhere for a miss whose every Ok value is retainable.
    let obtain table cancellation wait key hit (miss: unit -> Result<'T, 'E>) =
        obtainWhere table cancellation wait key hit (fun () -> miss () |> Result.map (fun value -> value, true))

    /// Number of retained values, for bounded-retention checks.
    let count (table: Table<'T>) =
        lock table.Lock (fun () -> table.Recency.Count)
