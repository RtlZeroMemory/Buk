// What this file is:
// MirOperandOrigins, the source ranges of the value-level calls nested inside one MIR instruction
// (BORROW-CLOSEOUT-002 C9, IO-1).
// What it does:
// Enumerates the call forms of an instruction's (or a terminator's) values in one canonical
// pre-order, records the lowering's call origins by their ordinal there, and resolves a diagnostic
// location to the deepest recorded call that holds every load of a local at that location.
// Why and how:
// A MIR source point locates an instruction index, so a conflict inside `F(G(a), H(b))` was
// reported at the whole statement. Lowering knows each call's HIR origin; the call's ordinal in the
// canonical enumeration survives local renaming and identity rewrites, so the record is (point,
// ordinal). The origins are presentation facts: no verifier, fact producer or backend reads them,
// so no verdict, artifact or work count depends on them (they join the body's structural
// fingerprint exactly as SourcePoints do). A location whose local is loaded outside every single
// recorded call keeps its statement (never a guessed call).
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base

[<RequireQualifiedAccess>]
module internal MirOperandOrigins =
    /// A call form a source call lowers to as a value (BorrowForms reads every form).
    let isCall (value: MirValue) =
        match BorrowForms.call value with
        | ValueCall.DirectCall _
        | ValueCall.InterfaceCall _
        | ValueCall.CallableCall _
        | ValueCall.ScopeCall _ -> true
        | ValueCall.InvokedCall _
        | ValueCall.NotACall -> false

    /// The call forms among `roots` and their operands, in pre-order: a call before the calls
    /// nested in its operands, roots in order.
    let calls (roots: MirValue list) =
        let found = ResizeArray<MirValue>()

        let rec visit (value: MirValue) =
            if isCall value then
                found.Add value

            MirValue.children value |> List.iter visit

        roots |> List.iter visit
        List.ofSeq found

    // The value roots at each index of a block: its instructions', then its terminator's at
    // index `Instructions.Length` (the source point convention).
    let private rootsOf (block: MirBlock) =
        (block.Instructions |> List.map MirInstruction.values)
        @ [ MirTerminator.blockValues block.Terminator ]

    /// The recorded call origins of one lowered function: each call value of `blocks` that
    /// lowering registered in `origins` (by reference), at its index and ordinal.
    let record functionId (blocks: MirBlock list) (origins: IReadOnlyDictionary<MirValue, TextRange>) =
        [ for block in blocks do
              for index, roots in rootsOf block |> List.indexed do
                  for ordinal, call in calls roots |> List.indexed do
                      match origins.TryGetValue call with
                      | true, origin ->
                          yield
                              { Point =
                                  { FunctionId = functionId
                                    BlockId = block.Id
                                    Index = index
                                    Origin = origin }
                                Call = ordinal }
                      | false, _ -> () ]

    /// The source range of the deepest recorded call at `(blockId, index)` of `function'` whose
    /// operands hold every load of `local` there. None when there is no recorded call, when the
    /// local is loaded outside the deepest such call, or when two calls hold loads of it (the
    /// caller keeps the statement's point).
    let resolve (operands: MirOperandOrigin list) (function': MirFunction) (blockId, index) (local: LocalId) =
        let recorded =
            operands
            |> List.filter (fun operand ->
                operand.Point.FunctionId = function'.FunctionId
                && operand.Point.BlockId = blockId
                && operand.Point.Index = index)

        if recorded.IsEmpty then
            None
        else
            function'.Blocks
            |> List.tryFind (fun block -> block.Id = blockId)
            |> Option.bind (fun block -> rootsOf block |> List.tryItem index)
            |> Option.bind (fun roots ->
                let origins =
                    recorded
                    |> List.map (fun operand -> operand.Call, operand.Point.Origin)
                    |> Map.ofList

                let candidates =
                    calls roots
                    |> List.indexed
                    |> List.filter (fun (ordinal, call) ->
                        origins.ContainsKey ordinal && MirValue.readsLocal local call)

                // Whether `local` is loaded anywhere in `roots` outside the subtree of `call`.
                let loadedOutside (call: MirValue) =
                    let rec visit (value: MirValue) =
                        not (obj.ReferenceEquals(value, call))
                        && (value.Kind = MirLoadLocal local
                            || (MirValue.children value |> List.exists visit))

                    roots |> List.exists visit

                // Pre-order puts an inner call after its outer one: the last candidate that
                // holds every load is the deepest; it qualifies only if every other candidate
                // encloses it (so no sibling call holds a load too).
                match
                    candidates
                    |> List.filter (fun (_, call) -> not (loadedOutside call))
                    |> List.tryLast
                with
                | Some(ordinal, _) -> Map.tryFind ordinal origins
                | None -> None)
