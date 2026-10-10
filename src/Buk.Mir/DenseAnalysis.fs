// What this file is:
// DenseAnalysis is the one dense-state toolkit of the per-function MIR analyses
// (flow, cleanup and relation verification, and the boundary borrow analyses).
// What it does:
// Gives graph analyses integer-indexed state: dense key positions, bitsets over them
// (relation live sets), position-indexed read-only tables (a function graph's point
// tables) and strongly connected component order for reachability pruning.
// Why and how:
// PERF-VERIFY-001 T3.7/T3.12 replace per-step persistent maps and repeated graph
// walks by state indexed once per analysis. Nothing here selects an order, a
// diagnostic or a fact: callers keep their own visiting order and use these
// structures only to answer the same questions faster. No state outlives the
// analysis that builds it.
namespace Buk.Mir

open System.Collections.Generic
open System.Numerics

/// Dense positions of an analysis' keys, in the order given (callers that iterated an
/// F# Set give ascending key order, so ascending positions iterate as the Set did).
[<Sealed>]
type internal DenseIndex<'K when 'K: equality>(keys: 'K[]) =
    let positions =
        let positions = Dictionary<'K, int>(keys.Length, HashIdentity.Structural)

        for position = 0 to keys.Length - 1 do
            positions[keys[position]] <- position

        positions

    member _.Count = keys.Length
    member _.Key position = keys[position]

    member _.TryPosition(key: 'K, position: byref<int>) = positions.TryGetValue(key, &position)

/// A set of keys of one DenseIndex as a bitset: membership by position, ascending
/// iteration, count by population. A key outside the index is never a member.
[<Sealed>]
type internal DenseSet<'K when 'K: equality>(index: DenseIndex<'K>, words: uint64[]) =
    new(index: DenseIndex<'K>) = DenseSet(index, Array.zeroCreate ((index.Count + 63) / 64))

    member _.Contains(key: 'K) =
        let mutable position = 0

        index.TryPosition(key, &position)
        && (words[position >>> 6] &&& (1UL <<< (position &&& 63))) <> 0UL

    /// Adds a key of the index; false for a member or an unknown key.
    member _.Add(key: 'K) =
        let mutable position = 0

        if index.TryPosition(key, &position) then
            let bit = 1UL <<< (position &&& 63)
            let word = words[position >>> 6]
            words[position >>> 6] <- word ||| bit
            word &&& bit = 0UL
        else
            false

    member _.Count =
        let mutable count = 0

        for word in words do
            count <- count + BitOperations.PopCount word

        count

    member _.Intersect(other: DenseSet<'K>) =
        DenseSet(index, Array.map2 (fun left right -> left &&& right) words other.Words)

    member _.Except(other: DenseSet<'K>) =
        DenseSet(index, Array.map2 (fun left right -> left &&& ~~~right) words other.Words)

    /// The members except the given keys (keys outside the index are ignored).
    member this.ExceptKeys(keys: 'K seq) =
        let removed = DenseSet(index)

        for key in keys do
            removed.Add key |> ignore

        this.Except removed

    /// The members in ascending position order.
    member _.Keys =
        let found = ResizeArray<'K>()

        for wordIndex = 0 to words.Length - 1 do
            let mutable word = words[wordIndex]

            while word <> 0UL do
                found.Add(index.Key((wordIndex <<< 6) + BitOperations.TrailingZeroCount word))
                word <- word &&& (word - 1UL)

        found

    member internal _.Words = words

/// A read-only table over keys with dense integer positions (a function graph's points),
/// values in arrays by position. It answers lookup, membership and iteration as an F#
/// Map keyed by the same keys answers them when the keys' order is their position order
/// (PointId's): iteration runs in ascending position. No equality: a table is never
/// compared.
[<Sealed; NoEquality; NoComparison>]
type internal DenseMap<'K, 'V>(position: 'K -> int, keys: 'K[], values: 'V[], present: bool[]) =
    member _.TryFind(key: 'K) =
        let at = position key

        if at >= 0 && at < present.Length && present[at] then
            Some values[at]
        else
            None

    member _.ContainsKey(key: 'K) =
        let at = position key
        at >= 0 && at < present.Length && present[at]

    member _.Item
        with get (key: 'K) =
            let at = position key

            if at >= 0 && at < present.Length && present[at] then
                values[at]
            else
                raise (KeyNotFoundException())

    /// The pairs in ascending position order.
    member _.Pairs =
        seq {
            for at = 0 to present.Length - 1 do
                if present[at] then
                    yield keys[at], values[at]
        }

    member internal _.Map(mapping: 'K -> 'V -> 'U) =
        let mapped = Array.zeroCreate<'U> values.Length

        for at = 0 to present.Length - 1 do
            if present[at] then
                mapped[at] <- mapping keys[at] values[at]

        DenseMap(position, keys, mapped, present)

/// The Map functions over a DenseMap: a reader migrates `Map.f` to `DenseMap.f`.
module internal DenseMap =
    /// A table of `size` positions from pairs; a repeated key keeps its last value, as
    /// Map.ofList/ofSeq do.
    let ofSeq (position: 'K -> int) size (pairs: ('K * 'V) seq) =
        let keys = Array.zeroCreate<'K> size
        let values = Array.zeroCreate<'V> size
        let present = Array.zeroCreate<bool> size

        for key, value in pairs do
            let at = position key
            present[at] <- true
            keys[at] <- key
            values[at] <- value

        DenseMap(position, keys, values, present)

    /// Per key, its values in input order, for the keys that occur: what
    /// `List.groupBy fst >> Map.ofList >> Map.map (fun _ -> List.map snd)` gives.
    let group (position: 'K -> int) size (pairs: ('K * 'V) seq) =
        let keys = Array.zeroCreate<'K> size
        let buckets = Array.zeroCreate<ResizeArray<'V>> size

        for key, value in pairs do
            let at = position key

            if isNull buckets[at] then
                buckets[at] <- ResizeArray()
                keys[at] <- key

            buckets[at].Add value

        DenseMap(
            position,
            keys,
            buckets
            |> Array.map (fun bucket -> if isNull bucket then [] else List.ofSeq bucket),
            buckets |> Array.map (isNull >> not)
        )

    let tryFind key (table: DenseMap<'K, 'V>) = table.TryFind key
    // No reader calls `find` today; it is the target the R46 transformation rule maps
    // `Map.find` on these tables to, so code merged from other members migrates by name.
    let find key (table: DenseMap<'K, 'V>) = table[key]
    let containsKey key (table: DenseMap<'K, 'V>) = table.ContainsKey key
    let toSeq (table: DenseMap<'K, 'V>) = table.Pairs
    let toList (table: DenseMap<'K, 'V>) = List.ofSeq table.Pairs
    let keys (table: DenseMap<'K, 'V>) = table.Pairs |> Seq.map fst
    let map mapping (table: DenseMap<'K, 'V>) = table.Map mapping

module internal DenseAnalysis =
    // Tarjan's components, iteratively, over `nodes` in the given order. Components are
    // numbered in completion order, so every edge u -> v has index v <= index u: a node
    // reachable from p has an index at most p's. A successor that is not a node is ignored.
    let componentIndex (nodes: 'T seq) (successors: 'T -> 'T list) =
        let index = Dictionary<'T, int>(HashIdentity.Structural)
        let low = Dictionary<'T, int>(HashIdentity.Structural)
        let componentOf = Dictionary<'T, int>(HashIdentity.Structural)
        let known = HashSet<'T>(nodes, HashIdentity.Structural)
        let stack = Stack<'T>()
        let onStack = HashSet<'T>(HashIdentity.Structural)
        let frames = Stack<'T * 'T list>()
        let mutable counter = 0
        let mutable components = 0

        let enter node =
            index[node] <- counter
            low[node] <- counter
            counter <- counter + 1
            stack.Push node
            onStack.Add node |> ignore
            frames.Push(node, successors node |> List.filter known.Contains)

        let close node =
            if low[node] = index[node] then
                let mutable finished = false

                while not finished do
                    let member' = stack.Pop()
                    onStack.Remove member' |> ignore
                    componentOf[member'] <- components
                    finished <- member' = node

                components <- components + 1

        for root in known |> Seq.toList do
            if not (index.ContainsKey root) then
                enter root

                while frames.Count > 0 do
                    match frames.Pop() with
                    | node, next :: rest ->
                        frames.Push(node, rest)

                        if not (index.ContainsKey next) then
                            enter next
                        elif onStack.Contains next then
                            low[node] <- min low[node] index[next]
                    | node, [] ->
                        close node

                        if frames.Count > 0 then
                            let parent, _ = frames.Peek()
                            low[parent] <- min low[parent] low[node]

        componentOf
