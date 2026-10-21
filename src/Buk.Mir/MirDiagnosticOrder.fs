// What this file is:
// MirDiagnosticOrder, the canonical order in which MIR verification selects what it reports
// (decision DS1, PERF-IDENTITY-001 T4.4).
// What it does:
// Keys a function by its declaration's source start and its stable key, and a point of one
// function by its block's source position, its instruction index and its rule; every MIR
// selection that picks one of several computed problems takes the least key.
// Why and how:
// Dense function, block, point and local IDs and the list and worklist orders that follow them
// change when bodies are reused, renumbered or bound in parallel, so a reported error chosen by
// them would change with the schedule. A package-space offset orders exactly as (ordinal
// relative path, offset in the file): PackageSources places members at consecutive bases in
// ordinal relative-path order, and file-relative ranges are rebased into that space on
// retrieval, so the start of a range is the canonical source position. A materialized
// application is keyed through its template, whose body and source points it copies (the
// source map of BorrowDiagnostics.sourceOrigins); an imported or capsule template's origin lies in
// its own package's source space, which orders deterministically but is not (file path, offset)
// of this package. A block's source position is its first
// instruction that carries a source range, else the function's start (plan §10.5 T4.4); a
// synthetic range is no position. Keys are built only when a selection compares candidates,
// so an accepted program builds none.
namespace Buk.Mir

open System
open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

/// A function's place in the selection order: the start of its declaration (Int32.MaxValue when
/// it has no source origin), then its stable key, compared ordinally.
[<RequireQualifiedAccess>]
type MirFunctionKey = { Origin: int; StableKey: string }

/// A point's place in one function's selection order: its block's source position, the
/// instruction index, the rule's rank (0 for a problem that is not a source rule), then the
/// block's body-local ID (blocks with one
/// position and index are told apart by the function's own MIR, never by another function).
[<RequireQualifiedAccess>]
type MirPointKey =
    { BlockPosition: int
      Index: int
      Rule: int
      Block: int }

/// The point order of one function, built on first use from the body's source map.
type MirPointOrder =
    private
        { Positions: Lazy<IReadOnlyDictionary<BlockId, int> * int> }

[<RequireQualifiedAccess>]
module MirDiagnosticOrder =
    let private position (range: TextRange) =
        if SyntheticOrigin.isSynthetic range then
            None
        else
            Some range.Start

    /// The function whose source map holds `functionId`'s origin and points: a materialized
    /// application's template, else the function itself.
    let private sourceFunction (body: UncheckedMir) functionId =
        body.FunctionApplications
        |> List.tryFind (fun application -> application.FunctionId = functionId)
        |> Option.map _.TemplateFunctionId
        |> Option.defaultValue functionId

    let private origin (body: UncheckedMir) functionId =
        let source = sourceFunction body functionId

        body.FunctionOrigins
        |> List.tryPick (fun value ->
            if value.FunctionId = source then
                position value.Origin
            else
                None)

    /// The stable key of a function for the selection order: its `MirFunction.StableKey` text
    /// (FunctionKeys, PERF-IDENTITY-001 R32/R37), which tells apart functions with one origin
    /// (the instances of one template, the closures of one declaration).
    let private stableKey (function': MirFunction) =
        Buk.Semantics.FunctionKeys.text function'.StableKey

    let functionKey (body: UncheckedMir) (function': MirFunction) =
        { MirFunctionKey.Origin = origin body function'.FunctionId |> Option.defaultValue Int32.MaxValue
          MirFunctionKey.StableKey = stableKey function' }

    /// `candidates` in selection order (a stable sort: equal keys keep their order).
    let sortFunctions (body: UncheckedMir) (function': 'Candidate -> MirFunction) (candidates: 'Candidate list) =
        match candidates with
        | []
        | [ _ ] -> candidates
        | _ ->
            candidates
            |> List.map (fun candidate -> functionKey body (function' candidate), candidate)
            |> List.sortWith (fun (left, _) (right, _) -> compare left right)
            |> List.map snd

    /// The point order of `function'` in `body`.
    let pointOrder (body: UncheckedMir) (function': MirFunction) =
        { Positions =
            lazy
                (let source = sourceFunction body function'.FunctionId
                 let start = origin body function'.FunctionId |> Option.defaultValue Int32.MaxValue
                 let first = Dictionary<BlockId, int * int>()

                 for point in body.SourcePoints do
                     if point.FunctionId = source then
                         match position point.Origin with
                         | Some pointStart ->
                             match first.TryGetValue point.BlockId with
                             | true, (index, _) when index <= point.Index -> ()
                             | _ -> first[point.BlockId] <- (point.Index, pointStart)
                         | None -> ()

                 let positions = Dictionary<BlockId, int>()

                 for KeyValue(block, (_, blockStart)) in first do
                     positions[block] <- blockStart

                 positions :> IReadOnlyDictionary<BlockId, int>, start) }

    /// The point order of a function without a source map: every block at one position, so
    /// points order by instruction index, rule and block.
    let unmapped =
        { Positions = lazy (Dictionary<BlockId, int>() :> IReadOnlyDictionary<BlockId, int>, Int32.MaxValue) }

    /// The start offset of the function's source, when it has one (a capacity location,
    /// BORROW-CORE-001 T2.6).
    let functionStart (order: MirPointOrder) =
        let _, start = order.Positions.Value
        if start = Int32.MaxValue then None else Some start

    /// The key of a problem without a point: after every located point.
    let unlocated =
        { MirPointKey.BlockPosition = Int32.MaxValue
          MirPointKey.Index = Int32.MaxValue
          MirPointKey.Rule = 0
          MirPointKey.Block = Int32.MaxValue }

    /// The key of the point at instruction `index` of `block`.
    let pointKey (order: MirPointOrder) (block: BlockId, index: int) =
        let positions, start = order.Positions.Value

        { MirPointKey.BlockPosition =
            match positions.TryGetValue block with
            | true, value -> value
            | _ -> start
          MirPointKey.Index = index
          MirPointKey.Rule = 0
          MirPointKey.Block = BlockId.value block }

    /// The rank of a source rule among the rules recorded at one point: conflicts at the point
    /// (write authority, borrow, argument and access conflicts) precede suspension crossings,
    /// escapes, and relation and contract problems, so the report names what the statement
    /// does wrong before what its result cannot outlive. The match is exhaustive: a new rule
    /// takes its place explicitly.
    let ruleRank =
        function
        | SharedTokenWrite _ -> 1
        | UnwitnessedBorrowConflict -> 2
        | ArgumentBorrowConflict _ -> 3
        | AccessOutsideStatedSummary -> 4
        | UnprovenCrossingRequirement _ -> 5
        | UninferredBoundaryEvent -> 6
        | BorrowedResultEscape _ -> 7
        | AllocationBackingEscape _ -> 8
        | BorrowedTemporaryResult -> 9
        | FrameEnvironmentEscape -> 10
        | ScratchRegionExitHolder -> 11
        | FallibleTakeOwnerEscape -> 12
        | ReturnOutsideStatedRelation _
        | FailOutsideStatedRelation _ -> 13
        | IrreducibleResultRelation _ -> 14
        | ConformanceRelationNotRefined _ -> 15
        | CallableRelationNotRefined _ -> 16
        | RawReconstructionUnproven _ -> 17

    /// The key of a rule violation: its point, or after every point when the producer did not
    /// record one.
    let ruleKey (order: MirPointOrder) (violation: MirRuleViolation) =
        let point =
            match violation.Location with
            | Some location -> pointKey order location
            | None -> unlocated

        { point with
            MirPointKey.Rule = ruleRank violation.Rule }

    /// `blocks` in selection order: by source position, then body-local ID.
    let sortBlocks (order: MirPointOrder) (blocks: MirBlock list) =
        blocks |> List.sortBy (fun block -> pointKey order (block.Id, 0))
