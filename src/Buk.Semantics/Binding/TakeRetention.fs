// What this file is:
// The producer of Take retention summaries (BORROW-CLOSEOUT-002 C6 B2, decision CLOSEOUT-C6-RETENTION1):
// for each Take parameter of each bound function, whether its body may hand the taken value back in its
// result and which parameter positions' storage may receive it. A failure payload is not a hand-back:
// where the owner is at a callee's failure edge is its TakeFailureDispositions' fact, read through the
// dependency a fallible call records; the may-flow still taints through a caught payload conservatively
// (FailureHolds), so a body that returns what a payload carried is seen.
// What it does:
// Runs a flow-insensitive may-flow over each body: locals initialized, assigned or bound from a value that
// mentions the owner are tainted; a tainted value returned sets HandsBack; a tainted value stored
// into a place rooted at a parameter, or passed by `take` to a callee whose own summary retains it in an
// argument rooted at a parameter, adds that parameter's position. A flow it cannot follow (a store through a
// view of a local or of an unknown root, a `change` of a tainted local, a capture by `defer`, an atomic or
// callback-scope operand) is top: HandsBack and every write-capable position. Calls with no summary (an
// interface call, a callable, a callee without a published summary) take the type-based fallback: the call
// value carries the owner when the result can hold storage, and every write-capable argument may receive it.
// Summaries over the call graph are a least fixpoint, so recursion converges to a sound answer.
// Why and how:
// The owner-flow walk (FunctionSummaries) and its HIR and MIR mirrors read the summary to tell a callee that
// keeps the owner in an argument from one that only hands it back (rev-c6-1 F3, CO-R64): one producer here,
// MIR re-derives and checks coverage. It classifies bound forms through FunctionSummaries.ownerStep (BA3) and
// names the local-defining forms exhaustively.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

module internal TakeRetentions =
    module Steps = FunctionSummaries

    /// The facts the producer reads from the binder: the bodies, imported summaries, the
    /// application-to-template map, and the type predicates of the disposition walk.
    type Inputs =
        { Functions: BoundFunction list
          Imported: Map<FunctionId * int, TakeRetention>
          Template: FunctionId -> FunctionId
          Copy: TypeId -> bool
          WriteAuthority: TypeId -> bool
          // Whether a callee's failure payload can hold storage (its failure type is not Copy): a call
          // to it may return a taken owner through the payload a catch binds, so its value mentions the
          // owner even when its summary does not hand it back in the result.
          FailureHolds: FunctionId -> bool }

    let bottom = { HandsBack = false; RetainedIn = [] }

    // The Take positions a function publishes a summary for: a non-Copy Take parameter of a function whose
    // source body is its behavior. A compiler or concurrency primitive (a trusted start or scope, whose MIR body
    // the compiler supplies) publishes none, so its callers keep the type-based fallback.
    let takePositions (copy: TypeId -> bool) (function': BoundFunction) =
        if function'.CompilerPrimitive.IsSome || function'.ConcurrencyPrimitive.IsSome then
            []
        else
            function'.Parameters
            |> List.indexed
            |> List.filter (fun (_, parameter) -> parameter.Mode = Take && not (copy parameter.Type))
            |> List.map fst

    // The positions of a function whose storage can receive a value: a non-Copy `change`
    // parameter, or one whose type carries write authority (a Take one included).
    let writeCapablePositions (inputs: Inputs) (function': BoundFunction) =
        function'.Parameters
        |> List.indexed
        |> List.filter (fun (_, parameter) ->
            (parameter.Mode = Change && not (inputs.Copy parameter.Type))
            || inputs.WriteAuthority parameter.Type)
        |> List.map fst

    // The locals a local-defining form binds from its subject (patterns, error and result locals).
    let private definedLocals (value: BoundExpression) =
        match value.Kind with
        | BoundMatch(_, subject, arms, result) ->
            subject
            :: result
            :: (arms |> List.collect (_.Pattern >> BoundFlow.patternLocals))
        | BoundIs(_, subject, pattern, result, _) -> subject :: result :: BoundFlow.patternLocals pattern
        | BoundCatch(_, error, _, result) -> [ error; result ]
        | BoundAttempt(_, _, _, error, result) -> [ error; result ]
        | BoundTryResult(_, _, _, _, _, result, _, _) -> [ result ]
        | BoundConstantParameter _
        | BoundAssociatedConstant _
        | BoundInt32Constant _
        | BoundFloatConstant _
        | BoundInt64Constant _
        | BoundUnsignedConstant _
        | BoundStringConstant _
        | BoundBooleanConstant _
        | BoundUnitConstant
        | BoundLocal _
        | BoundFunctionAddress _
        | BoundInterfaceMethodAddress _
        | BoundTransfer _
        | BoundPass _
        | BoundCall _
        | BoundCallableCall _
        | BoundClosedThunk _
        | BoundBoxCreate _
        | BoundListReserve _
        | BoundListAdd _
        | BoundSmallListSet _
        | BoundInterfaceCall _
        | BoundOpaquePack _
        | BoundErasedPack _
        | BoundUnary _
        | BoundBinary _
        | BoundAtomicOperation _
        | BoundStructuredCallbackScope _
        | BoundMutableSpanGetDisjointMutChecked _
        | BoundProduct _
        | BoundFixedArray _
        | BoundFixedArrayRepeat _
        | BoundIntegerNamed _
        | BoundFloatOperation _
        | BoundField _
        | BoundSumCase _
        | BoundBlockValue _
        | BoundFail _
        | BoundAwait _
        | BoundScratchAllocator _
        | BoundPanic
        | BoundTrap -> []

    // Whether an operation of an operand list may store one of them elsewhere (an atomic).
    let private storesOperands (value: BoundExpression) =
        match value.Kind with
        | BoundAtomicOperation _ -> true
        | BoundConstantParameter _
        | BoundAssociatedConstant _
        | BoundInt32Constant _
        | BoundFloatConstant _
        | BoundInt64Constant _
        | BoundUnsignedConstant _
        | BoundStringConstant _
        | BoundBooleanConstant _
        | BoundUnitConstant
        | BoundLocal _
        | BoundFunctionAddress _
        | BoundInterfaceMethodAddress _
        | BoundTransfer _
        | BoundPass _
        | BoundCall _
        | BoundCallableCall _
        | BoundClosedThunk _
        | BoundBoxCreate _
        | BoundListReserve _
        | BoundListAdd _
        | BoundSmallListSet _
        | BoundInterfaceCall _
        | BoundOpaquePack _
        | BoundErasedPack _
        | BoundUnary _
        | BoundBinary _
        | BoundStructuredCallbackScope _
        | BoundMutableSpanGetDisjointMutChecked _
        | BoundProduct _
        | BoundFixedArray _
        | BoundFixedArrayRepeat _
        | BoundIntegerNamed _
        | BoundFloatOperation _
        | BoundField _
        | BoundSumCase _
        | BoundMatch _
        | BoundBlockValue _
        | BoundIs _
        | BoundFail _
        | BoundCatch _
        | BoundAttempt _
        | BoundTryResult _
        | BoundAwait _
        | BoundScratchAllocator _
        | BoundPanic
        | BoundTrap -> false

    // One analysis of one Take position: the tainted locals and the facts found so far.
    type private Flow =
        { Inputs: Inputs
          Summary: FunctionId -> int -> TakeRetention option
          Positions: Map<LocalId, int>
          // The positions whose storage can receive a value (writeCapablePositions).
          Writable: Set<int>
          Tainted: HashSet<LocalId>
          mutable HandsBack: bool
          mutable Retained: Set<int>
          mutable Top: bool }

    let private taint (flow: Flow) local = flow.Tainted.Add local |> ignore

    // Whether a value may hold the owner: a tainted local, an aggregate, field or carrier of one,
    // or the value of a call that hands a tainted `take` argument back.
    let rec private mentions (flow: Flow) (value: BoundExpression) =
        not (flow.Inputs.Copy value.Type)
        && match Steps.ownerStep value with
           | Steps.BareLocal local
           | Steps.MovedLocal(local, _) -> flow.Tainted.Contains local
           | Steps.Lent _
           | Steps.Changed _
           | Steps.Operands _
           | Steps.Inserted _
           | Steps.Failed _
           | Steps.Leaf -> false
           | Steps.Projected nested
           | Steps.Handed(_, nested)
           | Steps.Unwrapped nested
           | Steps.TriedResult(nested, _) -> mentions flow nested
           | Steps.Carried values
           | Steps.Aggregate values
           | Steps.BoxCreated values
           | Steps.Closure(_, values)
           | Steps.TakenThunk(_, _, values) -> List.exists (mentions flow) values
           | Steps.Matched(_, _, values) -> List.exists (mentions flow) values
           | Steps.ValueBlock(_, tail) -> mentions flow tail
           | Steps.Called(target, values) -> calledHandsBack flow target values
           | Steps.InterfaceCalled(_, _, _, _, values)
           | Steps.CallbackScope values -> List.exists (mentions flow) values
           | Steps.CallableCalled(callable, values) -> List.exists (mentions flow) (callable :: values)

    // A call value carries the owner when a tainted argument at a Take position is handed back by the
    // callee's summary, may come back in its failure payload (FailureHolds), or by the type-based
    // fallback with no summary (the call's value is not Copy, checked above).
    and private calledHandsBack (flow: Flow) target values =
        values
        |> List.indexed
        |> List.exists (fun (position, argument) ->
            mentions flow argument
            && (flow.Summary target position
                |> Option.map (fun summary -> summary.HandsBack || flow.Inputs.FailureHolds target)
                |> Option.defaultValue true))

    let private top (flow: Flow) = flow.Top <- true

    // The place a value is stored into or lent by `change`: a parameter adds its position; a local
    // without write authority on the way becomes a holder (tainted); anything else is top.
    let rec private placeRoot (flow: Flow) crossesView (place: BoundExpression) =
        let crosses = crossesView || flow.Inputs.WriteAuthority place.Type

        match Steps.ownerStep place with
        | Steps.BareLocal local
        | Steps.MovedLocal(local, _) ->
            match Map.tryFind local flow.Positions with
            | Some position -> flow.Retained <- Set.add position flow.Retained
            | None when not crosses -> taint flow local
            | None -> top flow
        | Steps.Projected nested
        | Steps.Changed nested
        | Steps.Lent nested -> placeRoot flow crosses nested
        | Steps.Handed _
        | Steps.Carried _
        | Steps.Aggregate _
        | Steps.Operands _
        | Steps.Matched _
        | Steps.ValueBlock _
        | Steps.Failed _
        | Steps.TriedResult _
        | Steps.Called _
        | Steps.InterfaceCalled _
        | Steps.CallableCalled _
        | Steps.TakenThunk _
        | Steps.Closure _
        | Steps.Unwrapped _
        | Steps.BoxCreated _
        | Steps.Inserted _
        | Steps.CallbackScope _
        | Steps.Leaf -> top flow

    // Whether an argument is write-capable at the call site: a non-Copy `change` argument, or one
    // whose type carries write authority.
    let private writeCapable (flow: Flow) (argument: BoundExpression) =
        match Steps.ownerStep argument with
        | Steps.Changed nested -> not (flow.Inputs.Copy nested.Type)
        | _ -> flow.Inputs.WriteAuthority argument.Type

    // Whether a place's root local is tainted (a `change` of a holder).
    let rec private placeTainted (flow: Flow) (place: BoundExpression) =
        match Steps.ownerStep place with
        | Steps.BareLocal local
        | Steps.MovedLocal(local, _) -> flow.Tainted.Contains local
        | Steps.Projected nested
        | Steps.Changed nested
        | Steps.Lent nested -> placeTainted flow nested
        | _ -> false

    // A call's retention: each tainted argument at a Take position is kept where the callee's
    // summary says (or in every write-capable argument, without one); a tainted `change` argument
    // may be emptied into anything (top); a Copy place holds no owner to empty.
    let private callRetention (flow: Flow) (summary: int -> TakeRetention option) values =
        let indexed = List.indexed values

        for position, argument in indexed do
            match Steps.ownerStep argument with
            | Steps.Changed nested when placeTainted flow nested && not (flow.Inputs.Copy nested.Type) -> top flow
            | _ when mentions flow argument ->
                let receivers =
                    match summary position with
                    | Some retention -> retention.RetainedIn
                    | None -> indexed |> List.filter (snd >> writeCapable flow) |> List.map fst

                for receiver in receivers do
                    match List.tryItem receiver values with
                    | Some place -> placeRoot flow false place
                    | None -> top flow
            | _ -> ()

    // The effects of one expression node (its operands are visited by the caller): retention by
    // calls and insertions, and locals bound from a tainted subject. A failure payload is no
    // hand-back (the header): its operands are visited like any other value's.
    let private expressionEffect (flow: Flow) (value: BoundExpression) =
        let bindsFrom subjects =
            if List.exists (mentions flow) subjects then
                definedLocals value |> List.iter (taint flow)

        match Steps.ownerStep value with
        | Steps.Called(target, values) -> callRetention flow (flow.Summary target) values
        | Steps.InterfaceCalled(_, _, _, _, values) -> callRetention flow (fun _ -> None) values
        | Steps.CallableCalled(callable, values) -> callRetention flow (fun _ -> None) (callable :: values)
        | Steps.Inserted(receiver, added, _, _) ->
            if mentions flow added then
                placeRoot flow false receiver
        | Steps.Failed _ -> ()
        | Steps.CallbackScope values ->
            if List.exists (mentions flow) values then
                top flow
        // A primitive operation may store a tainted operand through another operand that carries write
        // authority (a view or span store); an atomic may store it anywhere (top).
        | Steps.Operands values ->
            if List.exists (mentions flow) values then
                if storesOperands value then
                    top flow
                else
                    values
                    |> List.filter (fun operand ->
                        flow.Inputs.WriteAuthority operand.Type && not (mentions flow operand))
                    |> List.iter (placeRoot flow true)
        | Steps.Matched(subject, _, _)
        | Steps.Lent subject
        | Steps.TriedResult(subject, _) -> bindsFrom [ subject ]
        | Steps.Carried values -> bindsFrom values
        | Steps.BareLocal _
        | Steps.MovedLocal _
        | Steps.Changed _
        | Steps.Projected _
        | Steps.Handed _
        | Steps.Aggregate _
        | Steps.ValueBlock _
        | Steps.TakenThunk _
        | Steps.Closure _
        | Steps.Unwrapped _
        | Steps.BoxCreated _
        | Steps.Leaf -> ()

    let rec private visitExpression (flow: Flow) (value: BoundExpression) =
        for part in BoundParts.expressionParts value do
            match part with
            | BoundPart.Expression nested -> visitExpression flow nested
            | BoundPart.Statement statement -> visitStatement flow statement

        expressionEffect flow value

    and private visitStatement (flow: Flow) (statement: BoundStatement) =
        for part in BoundParts.statementParts statement do
            match part with
            | BoundPart.Expression nested -> visitExpression flow nested
            | BoundPart.Statement nested -> visitStatement flow nested

        match statement with
        | BoundLocalDeclaration(local, _, value, _)
        | BoundUse(_, local, _, value, _) ->
            if mentions flow value then
                taint flow local
        // A whole new value of a write-capable parameter is stored in the caller's place.
        | BoundAssignment(local, value, _) ->
            if mentions flow value then
                match Map.tryFind local flow.Positions with
                | Some position when flow.Writable.Contains position -> flow.Retained <- Set.add position flow.Retained
                | _ -> taint flow local
        | BoundFieldAssignment(target, value, _) ->
            if mentions flow value then
                placeRoot flow false target
        | BoundReturn(_, value, _) ->
            if mentions flow value then
                flow.HandsBack <- true
        | BoundDefer(_, _, captures, _) ->
            if captures |> List.exists (fun (local, _, _, _) -> flow.Tainted.Contains local) then
                top flow
        | BoundExpressionStatement _
        | BoundIf _
        | BoundWhile _
        | BoundLoop _
        | BoundBreak _
        | BoundContinue _
        | BoundAwaitFor _
        | BoundBlock _ -> ()

    // One Take position of one function: taint to a fixpoint (the body is flow-insensitive), then
    // the summary; top widens to every write-capable position.
    let private analyze (inputs: Inputs) summary (function': BoundFunction) position =
        let flow =
            { Inputs = inputs
              Summary = summary
              Positions =
                function'.Parameters
                |> List.mapi (fun index parameter -> parameter.LocalId, index)
                |> Map.ofList
              Writable = writeCapablePositions inputs function' |> Set.ofList
              Tainted = HashSet [ function'.Parameters[position].LocalId ]
              HandsBack = false
              Retained = Set.empty
              Top = false }

        let mutable count = -1

        while count <> flow.Tainted.Count && not flow.Top do
            count <- flow.Tainted.Count
            function'.Body.Statements |> List.iter (visitStatement flow)

        // Top hands back only where the result can hold the owner.
        if flow.Top then
            { HandsBack = not (inputs.Copy function'.ResultType)
              RetainedIn = writeCapablePositions inputs function' }
        else
            { HandsBack = flow.HandsBack
              RetainedIn = Set.toList flow.Retained }

    /// Every function's Take retention summaries, keyed by (function, position): a least fixpoint
    /// over the local call graph from the bottom summary, with imported summaries as given (a local
    /// summary wins: the disposition walk must read the same imported facts its HIR/MIR mirrors do).
    let compute (inputs: Inputs) =
        let functions =
            inputs.Functions
            |> List.collect (fun function' ->
                takePositions inputs.Copy function'
                |> List.map (fun position -> function', position))

        let table = Dictionary<FunctionId * int, TakeRetention>()

        for function', position in functions do
            table[(function'.FunctionId, position)] <- bottom

        let summary target position =
            let key = inputs.Template target, position

            match table.TryGetValue key with
            | true, value -> Some value
            | _ -> Map.tryFind key inputs.Imported

        let mutable changed = true

        while changed do
            changed <- false

            for function', position in functions do
                let key = function'.FunctionId, position
                let next = analyze inputs summary function' position

                if next <> table[key] then
                    table[key] <- next
                    changed <- true

        let local = table |> Seq.map (fun pair -> pair.Key, pair.Value) |> Map.ofSeq

        inputs.Imported
        |> Map.fold
            (fun summaries key summary ->
                if Map.containsKey key summaries then
                    summaries
                else
                    Map.add key summary summaries)
            local
