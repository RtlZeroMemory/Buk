// What this file is:
// FunctionSummaries owns completed-body dependency, cleanup, exit and effect summaries.
// What it does:
// Collects summary call dependencies, canonicalizes application identities and
// builds ordered reverse dependencies; reads imported effect/exit contracts.
// Evaluates recursive safety and effect facts with root-result caches and ordered worklists.
// Checks their ceilings and publishes effect and Take-disposition contracts (access
// summaries are produced on MIR, MirSummaryScheduler P5).
// Why and how:
// Two explicit stacks preserve the existing body walk without recursive frames.
// Cleanup/defer targets are dependencies; closed thunk targets and interface
// slots are not. Imported ordinary contracts precede imported generic contracts.
// Inputs are completed bodies and identities, with no declaration/body callback.
// Take interface selection uses the concrete normalization owner to preserve
// context/application adoption and diagnostics at their original demand sites.
// Cleanup back edges remain neutral; only complete DFS-root results enter the cache.
// A cleanup action (`@cleanup`, defer) is infallible, noalloc, no_panic and no_trap:
// one predicate over the infallibility, effect and exit walks; primitive operations
// take their panic and trap from the canonical PrimitiveEffect table.
namespace Buk.Semantics

open Buk.Base

[<RequireQualifiedAccess>]
module internal FunctionSummaries =
    open BindingModel

    let canonicalFunction applicationTemplatesById functionId =
        Map.tryFind functionId applicationTemplatesById
        |> Option.defaultValue functionId

    let private summaryCalls statements =
        let calls = System.Collections.Generic.HashSet<FunctionId>()
        let conversions = ResizeArray<FunctionId * TextRange>()
        let expressions = System.Collections.Generic.Stack<BoundExpression>()
        let pendingStatements = System.Collections.Generic.Stack<BoundStatement>()
        let pushExpressions values = values |> List.iter expressions.Push

        let pushStatements values =
            values |> List.iter pendingStatements.Push

        pushStatements statements

        while pendingStatements.Count > 0 || expressions.Count > 0 do
            if expressions.Count = 0 then
                match pendingStatements.Pop() with
                | BoundLocalDeclaration(_, _, value, _)
                | BoundAssignment(_, value, _)
                | BoundExpressionStatement(value, _)
                | BoundReturn(_, value, _) -> expressions.Push value
                | BoundFieldAssignment(target, value, _) -> pushExpressions [ target; value ]
                | BoundIf(condition, yes, no, _) ->
                    expressions.Push condition
                    pushStatements yes
                    pushStatements no
                | BoundWhile(condition, body, _) ->
                    expressions.Push condition
                    pushStatements body
                | BoundLoop(body, _)
                | BoundAwaitFor(body, _)
                | BoundBlock(body, _) -> pushStatements body
                | BoundDefer(_, target, _, _) -> calls.Add target |> ignore
                | BoundUse(_, _, target, value, _) ->
                    target
                    |> CleanupTarget.functionId
                    |> Option.iter (fun functionId -> calls.Add functionId |> ignore)

                    expressions.Push value
                | _ -> ()
            else
                let expression = expressions.Pop()

                let behavior =
                    match expression.Kind with
                    | BoundCall(_, _, behavior, _)
                    | BoundInterfaceCall(_, _, _, _, behavior, _, _)
                    | BoundCallableCall(_, _, behavior, _) -> behavior
                    | BoundBoxCreate(_, behavior, _)
                    | BoundListReserve(_, _, behavior)
                    | BoundListAdd(_, _, _, _, _, _, behavior)
                    | BoundSmallListSet(_, _, _, _, _, _, behavior)
                    | BoundFail(_, _, _, behavior)
                    | BoundTryResult(_, _, _, _, _, _, _, behavior) -> Some behavior
                    | _ -> None

                match behavior with
                | Some(BoundPropagate conversion) ->
                    for target in BoundFailureConversion.targets conversion do
                        calls.Add target |> ignore
                        conversions.Add(target, expression.Origin)
                | _ -> ()

                match expression.Kind with
                | BoundBlockValue(statements, tail) ->
                    pushStatements statements
                    expressions.Push tail
                | BoundCall(target, _, _, arguments) ->
                    calls.Add target |> ignore
                    pushExpressions arguments
                | BoundInterfaceCall(_, _, _, _, _, arguments, _)
                | BoundBoxCreate(_, _, arguments)
                | BoundAtomicOperation(_, _, arguments)
                | BoundFloatOperation(_, arguments)
                | BoundIntegerNamed(_, arguments)
                | BoundSumCase(_, _, arguments)
                | BoundFixedArray arguments -> pushExpressions arguments
                | BoundCallableCall(callable, _, _, arguments) ->
                    expressions.Push callable
                    pushExpressions arguments
                | BoundClosedThunk(_, captures, _, _) -> captures |> List.iter (snd >> expressions.Push)
                | BoundListReserve(left, right, _)
                | BoundBinary(left, _, right)
                | BoundCatch(left, _, right, _) -> pushExpressions [ left; right ]
                | BoundListAdd(_, receiver, value, _, _, _, _) -> pushExpressions [ receiver; value ]
                | BoundSmallListSet(receiver, index, value, _, _, _, _) -> pushExpressions [ receiver; index; value ]
                | BoundTransfer(_, _, value)
                | BoundOpaquePack(_, value)
                | BoundErasedPack(_, _, value)
                | BoundPass(_, _, _, _, value)
                | BoundUnary(_, value)
                | BoundField(value, _)
                | BoundIs(value, _, _, _, _)
                | BoundFail(_, value, _, _)
                | BoundAttempt(value, _, _, _, _)
                | BoundTryResult(value, _, _, _, _, _, _, _)
                | BoundAwait(_, value)
                | BoundFixedArrayRepeat(value, _) -> expressions.Push value
                | BoundProduct(_, fields) -> fields |> List.iter (snd >> expressions.Push)
                | BoundMatch(subject, _, arms, _) ->
                    expressions.Push subject

                    for arm in arms do
                        arm.Condition |> Option.iter expressions.Push
                        expressions.Push arm.Value
                | _ -> ()

        (calls |> Seq.toList), (conversions |> Seq.toList)

    let dependencies (functionsById: Map<FunctionId, BoundFunction>) applicationTemplatesById =
        let canonicalFunction = canonicalFunction applicationTemplatesById

        let summaryFunctionIds =
            functionsById.Keys |> Seq.map canonicalFunction |> Seq.distinct |> Seq.toList

        let summaryDependencies =
            summaryFunctionIds
            |> List.map (fun functionId ->
                functionId,
                functionsById[functionId].Body.Statements
                |> summaryCalls
                |> fst
                |> List.map canonicalFunction
                |> List.filter functionsById.ContainsKey
                |> List.distinct)
            |> Map.ofList

        let summaryDependents =
            let result =
                functionsById
                |> Map.keys
                |> Seq.map (fun functionId -> functionId, ResizeArray<FunctionId>())
                |> dict

            for KeyValue(source, dependencies) in summaryDependencies do
                for dependency in dependencies do
                    result[dependency].Add source

            result

        summaryFunctionIds, summaryDependents

    let importedSummary
        (allImportedFunctions: ImportedFunction list)
        (importedTemplates: ImportedGenericFunction list)
        functionId
        =
        allImportedFunctions
        |> List.tryFind (fun imported -> imported.FunctionId = functionId)
        |> Option.map (fun imported ->
            imported.FailureType,
            imported.NoAlloc,
            imported.MayPanic,
            imported.MayTrap,
            imported.Pure,
            imported.Effects,
            imported.Blocking)
        |> Option.orElseWith (fun () ->
            importedTemplates
            |> List.tryFind (fun imported -> imported.Function.FunctionId = functionId)
            |> Option.map (fun imported ->
                imported.Function.FailureType,
                imported.NoAlloc,
                imported.Function.MayPanic,
                imported.Function.MayTrap,
                imported.Pure,
                imported.Effects,
                imported.Blocking))

    // One analysis run owns these completed inputs and the existing root-result cache.
    // The summary worklists seed/update this same cache before validation.
    type CleanupState =
        private
            { Functions: Map<FunctionId, BoundFunction>
              ApplicationTemplates: Map<FunctionId, FunctionId>
              InterfaceSlots: Map<FunctionId, FunctionId>
              Interfaces: seq<SemanticInterface>
              Imports: ImportedFunction list
              ImportedTemplates: ImportedGenericFunction list
              Cache: System.Collections.Generic.Dictionary<FunctionId, bool> }

    // InterfaceSlots maps each specialized application of a generic interface
    // method to its slot: the application is the same method, so every exit
    // and effect fact reads the slot's declared contract.
    let createCleanup functions applicationTemplates interfaceSlots interfaces imports importedTemplates =
        { Functions = functions
          ApplicationTemplates = applicationTemplates
          InterfaceSlots = interfaceSlots
          Interfaces = interfaces
          Imports = imports
          ImportedTemplates = importedTemplates
          Cache = System.Collections.Generic.Dictionary<FunctionId, bool>() }

    let private interfaceSlotMethod (state: CleanupState) slot =
        let slot = Map.tryFind slot state.InterfaceSlots |> Option.defaultValue slot

        state.Interfaces
        |> Seq.collect _.Methods
        |> Seq.tryFind (fun method' -> method'.FunctionId = slot)


    // Transitive infallibility, one of the three conditions of a cleanup action (with
    // noalloc and no_panic/no_trap, which effectSafe and bodyExitSafe own): no `fails`
    // contract, no `fail`, and every callee, callable, interface slot and nested cleanup
    // action infallible. Panic, trap and allocation are not decided here (BA4).
    let rec infallibleCore (state: CleanupState) visiting functionId =
        if Set.contains functionId visiting then
            true
        else
            let bodyFunctionId =
                Map.tryFind functionId state.ApplicationTemplates
                |> Option.defaultValue functionId

            match Map.tryFind bodyFunctionId state.Functions with
            | None ->
                importedSummary state.Imports state.ImportedTemplates functionId
                |> Option.exists (fun (failure, _, _, _, _, _, _) -> failure.IsNone)
            | Some function' when function'.FailureType.IsSome -> false
            | Some function' ->
                let visiting = Set.add functionId visiting

                let rec expressionSafe (expression: BoundExpression) =
                    let many values = values |> List.forall expressionSafe

                    match expression.Kind with
                    | BoundBlockValue(statements, tail) -> List.forall statementSafe statements && expressionSafe tail
                    | BoundFail _ -> false
                    | BoundInterfaceCall(_, _, _, failure, _, arguments, _) -> many arguments && failure.IsNone
                    | BoundAtomicOperation(_, _, arguments)
                    | BoundFloatOperation(_, arguments)
                    | BoundIntegerNamed(_, arguments)
                    | BoundBoxCreate(_, _, arguments) -> many arguments
                    | BoundCall(target, _, _, arguments) -> many arguments && infallible state visiting target
                    | BoundCallableCall(callable, failureType, _, arguments) ->
                        failureType.IsNone && expressionSafe callable && many arguments
                    | BoundTransfer(_, _, nested)
                    | BoundOpaquePack(_, nested)
                    | BoundErasedPack(_, _, nested)
                    | BoundPass(_, _, _, _, nested)
                    | BoundField(nested, _)
                    | BoundIs(nested, _, _, _, _)
                    | BoundUnary(_, nested) -> expressionSafe nested
                    | BoundBinary(left, _, right) -> expressionSafe left && expressionSafe right
                    | BoundProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
                    | BoundFixedArray values -> many values
                    | BoundFixedArrayRepeat(value, _) -> expressionSafe value
                    | BoundSumCase(_, _, values) -> many values
                    | BoundMatch(subject, _, arms, _) ->
                        expressionSafe subject
                        && (arms
                            |> List.forall (fun arm ->
                                arm.Condition |> Option.forall expressionSafe && expressionSafe arm.Value))
                    | BoundCatch(value, _, handler, _) -> expressionSafe value && expressionSafe handler
                    | BoundAttempt(value, _, _, _, _)
                    | BoundTryResult(value, _, _, _, _, _, _, _)
                    | BoundAwait(_, value) -> expressionSafe value
                    | _ -> true

                and statementSafe (statement: BoundStatement) =
                    match statement with
                    | BoundLocalDeclaration(_, _, value, _)
                    | BoundAssignment(_, value, _)
                    | BoundExpressionStatement(value, _)
                    | BoundReturn(_, value, _) -> expressionSafe value
                    | BoundFieldAssignment(target, value, _) -> expressionSafe target && expressionSafe value
                    | BoundIf(condition, yes, no, _) ->
                        expressionSafe condition
                        && List.forall statementSafe yes
                        && List.forall statementSafe no
                    | BoundWhile(condition, body, _) -> expressionSafe condition && List.forall statementSafe body
                    | BoundLoop(body, _)
                    | BoundAwaitFor(body, _)
                    | BoundBlock(body, _) -> List.forall statementSafe body
                    | BoundDefer(_, target, _, _) -> infallible state visiting target
                    | BoundUse(_, _, target, value, _) ->
                        expressionSafe value
                        && (target |> CleanupTarget.functionId |> Option.forall (infallible state visiting))
                    | _ -> true

                function'.Body.Statements |> List.forall statementSafe

    and infallible (state: CleanupState) visiting functionId =
        let functionId = canonicalFunction state.ApplicationTemplates functionId

        match state.Cache.TryGetValue functionId with
        | true, result -> result
        | _ ->
            let result = infallibleCore state visiting functionId

            // A value computed below another DFS root contains a neutral
            // back-edge approximation. Only root results are complete SCC
            // summaries and may be shared with later callers.
            if Set.isEmpty visiting then
                state.Cache[functionId] <- result

            result

    // Completed bodies only contain callable invocations admitted against a CallableType.
    // Their context-owned IDs resolve in the shared catalog without completing a source
    // nominal declaration. Keep this live catalog reference: normalization may intern
    // additional shapes later, but summary evaluation itself performs no declaration demand.
    type EffectState =
        private
            { Cleanup: CleanupState
              Catalog: SemanticTypeCatalog.Catalog
              ExitCache: System.Collections.Generic.Dictionary<bool * bool * FunctionId, bool>
              FactsCache: System.Collections.Generic.Dictionary<FunctionId, EffectFacts>
              SafeCache: System.Collections.Generic.Dictionary<bool * FunctionId, bool> }

    let createEffects cleanup catalog =
        { Cleanup = cleanup
          Catalog = catalog
          ExitCache = System.Collections.Generic.Dictionary<bool * bool * FunctionId, bool>()
          FactsCache = System.Collections.Generic.Dictionary<FunctionId, EffectFacts>()
          SafeCache = System.Collections.Generic.Dictionary<bool * FunctionId, bool>() }


    let rec bodyExitSafeCore (state: EffectState) requireNoPanic requireNoTrap visiting functionId =
        if Set.contains functionId visiting then
            true
        else
            let bodyFunctionId =
                Map.tryFind functionId state.Cleanup.ApplicationTemplates
                |> Option.defaultValue functionId

            match Map.tryFind bodyFunctionId state.Cleanup.Functions with
            | None ->
                importedSummary state.Cleanup.Imports state.Cleanup.ImportedTemplates functionId
                |> Option.exists (fun (_, _, mayPanic, mayTrap, _, _, _) ->
                    (not requireNoPanic || not mayPanic) && (not requireNoTrap || not mayTrap))
            | Some function' ->
                let visiting = Set.add functionId visiting

                // A primitive operation's panic and trap come from the canonical table (BA4).
                let primitiveSafe kind =
                    match
                        BoundOperation.expressionEffect
                            (fun typeId ->
                                SemanticTypeCatalog.tryFixedArray state.Catalog typeId
                                |> Option.bind (fun array -> ConstantExtent.tryValue array.Length))
                            kind
                    with
                    | Some effect ->
                        (not requireNoPanic || not (PrimitiveEffect.mayPanic effect))
                        && (not requireNoTrap || not (PrimitiveEffect.mayTrap effect))
                    | None -> true

                let rec expressionSafe (expression: BoundExpression) =
                    let many values = values |> List.forall expressionSafe

                    match expression.Kind with
                    | BoundBlockValue(statements, tail) -> List.forall statementSafe statements && expressionSafe tail
                    | BoundPanic -> not requireNoPanic
                    | BoundTrap -> not requireNoTrap
                    | BoundCall(target, _, _, arguments) ->
                        many arguments
                        && bodyExitSafe state requireNoPanic requireNoTrap visiting target
                    | BoundInterfaceCall(_, _, slot, _, _, arguments, _) ->
                        many arguments
                        && (interfaceSlotMethod state.Cleanup slot
                            |> Option.exists (fun method' ->
                                (not requireNoPanic || method'.NoPanic) && (not requireNoTrap || method'.NoTrap)))
                    | BoundAtomicOperation(_, _, arguments)
                    | BoundFloatOperation(_, arguments)
                    | BoundIntegerNamed(_, arguments) -> many arguments
                    | BoundCallableCall(callable, _, _, arguments) ->
                        many (callable :: arguments)
                        && (SemanticTypeCatalog.tryCallable state.Catalog callable.Type
                            |> Option.exists (fun contract ->
                                (not requireNoPanic || contract.NoPanic)
                                && (not requireNoTrap || contract.NoTrap)))
                    | BoundScratchAllocator _ -> primitiveSafe expression.Kind
                    | BoundBoxCreate(_, _, arguments)
                    | BoundSumCase(_, _, arguments)
                    | BoundFixedArray arguments -> many arguments
                    | BoundListReserve(receiver, capacity, _) -> expressionSafe receiver && expressionSafe capacity
                    | BoundListAdd(_, receiver, value, _, _, _, _) ->
                        primitiveSafe expression.Kind && expressionSafe receiver && expressionSafe value
                    | BoundSmallListSet(receiver, index, value, _, _, _, _) ->
                        expressionSafe receiver && expressionSafe index && expressionSafe value
                    | BoundTransfer(_, _, nested)
                    | BoundOpaquePack(_, nested)
                    | BoundErasedPack(_, _, nested)
                    | BoundPass(_, _, _, _, nested)
                    | BoundField(nested, _)
                    | BoundIs(nested, _, _, _, _)
                    | BoundFail(_, nested, _, _)
                    | BoundAttempt(nested, _, _, _, _)
                    | BoundTryResult(nested, _, _, _, _, _, _, _)
                    | BoundAwait(_, nested) -> expressionSafe nested
                    | BoundUnary(_, nested) -> primitiveSafe expression.Kind && expressionSafe nested
                    | BoundBinary(left, _, right) ->
                        primitiveSafe expression.Kind && expressionSafe left && expressionSafe right
                    | BoundProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
                    | BoundFixedArrayRepeat(value, _) -> expressionSafe value
                    | BoundMatch(subject, _, arms, _) ->
                        expressionSafe subject
                        && (arms
                            |> List.forall (fun arm ->
                                arm.Condition |> Option.forall expressionSafe && expressionSafe arm.Value))
                    | BoundCatch(value, _, handler, _) -> expressionSafe value && expressionSafe handler
                    | _ -> true

                and statementSafe =
                    function
                    | BoundLocalDeclaration(_, _, value, _)
                    | BoundAssignment(_, value, _)
                    | BoundExpressionStatement(value, _)
                    | BoundReturn(_, value, _) -> expressionSafe value
                    | BoundFieldAssignment(target, value, _) -> expressionSafe target && expressionSafe value
                    | BoundIf(condition, yes, no, _) ->
                        expressionSafe condition
                        && List.forall statementSafe yes
                        && List.forall statementSafe no
                    | BoundWhile(condition, body, _) -> expressionSafe condition && List.forall statementSafe body
                    | BoundLoop(body, _)
                    | BoundAwaitFor(body, _)
                    | BoundBlock(body, _) -> List.forall statementSafe body
                    | BoundDefer(_, target, _, _) -> bodyExitSafe state requireNoPanic requireNoTrap visiting target
                    | BoundUse(_, _, target, value, _) ->
                        expressionSafe value
                        && (target
                            |> CleanupTarget.functionId
                            |> Option.forall (bodyExitSafe state requireNoPanic requireNoTrap visiting))
                    | _ -> true

                function'.Body.Statements |> List.forall statementSafe

    and bodyExitSafe state requireNoPanic requireNoTrap visiting functionId =
        let functionId = canonicalFunction state.Cleanup.ApplicationTemplates functionId
        let key = requireNoPanic, requireNoTrap, functionId

        match state.ExitCache.TryGetValue key with
        | true, result -> result
        | _ ->
            let result = bodyExitSafeCore state requireNoPanic requireNoTrap visiting functionId

            if Set.isEmpty visiting then
                state.ExitCache[key] <- result

            result

    let drainSafe state visiting functionId =
        bodyExitSafe state true true visiting functionId

    let rec bodyEffectFactsCore (state: EffectState) visiting functionId =
        if Set.contains functionId visiting then
            EffectFacts.none
        else
            let bodyFunctionId =
                Map.tryFind functionId state.Cleanup.ApplicationTemplates
                |> Option.defaultValue functionId

            match Map.tryFind bodyFunctionId state.Cleanup.Functions with
            | None ->
                importedSummary state.Cleanup.Imports state.Cleanup.ImportedTemplates bodyFunctionId
                |> Option.map (fun (_, _, _, _, _, effects, blocking) ->
                    { Domains = effects
                      Blocking = blocking })
                |> Option.defaultValue EffectFacts.unknown
            | Some function' ->
                let visiting = Set.add functionId visiting

                let thread blocking =
                    { Domains = Set.singleton EffectDomain.Thread
                      Blocking = blocking }

                let many values =
                    values |> List.fold EffectFacts.join EffectFacts.none

                let rec expressionFacts (expression: BoundExpression) =
                    let nested values =
                        values |> List.map expressionFacts |> many

                    match expression.Kind with
                    | BoundBlockValue(statements, tail) ->
                        many ((statements |> List.map statementFacts) @ [ expressionFacts tail ])
                    | BoundCall(target, _, _, arguments) ->
                        EffectFacts.join (nested arguments) (publishedEffectFacts state visiting target)
                    | BoundInterfaceCall(_, _, slot, _, _, arguments, _) ->
                        let contract =
                            interfaceSlotMethod state.Cleanup slot
                            |> Option.map (fun method' ->
                                { Domains = method'.Effects
                                  Blocking = method'.Blocking })
                            |> Option.defaultValue EffectFacts.unknown

                        EffectFacts.join (nested arguments) contract
                    | BoundCallableCall(callable, _, _, arguments) ->
                        let contract =
                            SemanticTypeCatalog.tryCallable state.Catalog callable.Type
                            |> Option.map (fun contract ->
                                { Domains = contract.Effects
                                  Blocking = contract.Blocking })
                            |> Option.defaultValue EffectFacts.unknown

                        EffectFacts.join (nested (callable :: arguments)) contract
                    | BoundBinary(storage, BoundRetainedCallbackStart _, value) ->
                        EffectFacts.join (nested [ storage; value ]) (thread BlockingPolicy.NonBlocking)
                    | BoundUnary(BoundRetainedCallbackFinish _, value) ->
                        EffectFacts.join (expressionFacts value) (thread BlockingPolicy.Blocking)
                    | BoundBinary(left, BoundStructuredChildStart _, right) ->
                        EffectFacts.join (nested [ left; right ]) (thread BlockingPolicy.NonBlocking)
                    | BoundStructuredCallbackScope(_, arguments) ->
                        EffectFacts.join (nested arguments) (thread BlockingPolicy.Blocking)
                    | BoundAtomicOperation(_, _, arguments) ->
                        EffectFacts.join (nested arguments) (thread BlockingPolicy.Blocking)
                    | BoundFloatOperation(_, arguments)
                    | BoundIntegerNamed(_, arguments) -> nested arguments
                    | BoundUnary((BoundListDischargeRemaining | BoundSmallListDischargeRemaining | BoundSharedRelease | BoundWeakRelease),
                                 value) ->
                        EffectFacts.join
                            (expressionFacts value)
                            { Domains = Set.empty
                              Blocking = BlockingPolicy.Blocking }
                    | BoundBoxCreate(_, _, arguments)
                    | BoundSumCase(_, _, arguments)
                    | BoundFixedArray arguments -> nested arguments
                    | BoundListReserve(receiver, capacity, _) -> nested [ receiver; capacity ]
                    | BoundListAdd(_, receiver, value, _, _, _, _) -> nested [ receiver; value ]
                    | BoundSmallListSet(receiver, index, value, _, _, _, _) -> nested [ receiver; index; value ]
                    | BoundTransfer(_, _, value)
                    | BoundOpaquePack(_, value)
                    | BoundErasedPack(_, _, value)
                    | BoundPass(_, _, _, _, value)
                    | BoundUnary(_, value)
                    | BoundField(value, _)
                    | BoundIs(value, _, _, _, _)
                    | BoundFail(_, value, _, _)
                    | BoundAttempt(value, _, _, _, _)
                    | BoundTryResult(value, _, _, _, _, _, _, _)
                    | BoundAwait(_, value)
                    | BoundFixedArrayRepeat(value, _) -> expressionFacts value
                    | BoundBinary(left, _, right)
                    | BoundCatch(left, _, right, _) -> nested [ left; right ]
                    | BoundProduct(_, fields) -> fields |> List.map snd |> nested
                    | BoundMatch(subject, _, arms, _) ->
                        subject
                        :: (arms
                            |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ]))
                        |> nested
                    | _ -> EffectFacts.none

                and statementFacts =
                    function
                    | BoundLocalDeclaration(_, _, value, _)
                    | BoundAssignment(_, value, _)
                    | BoundExpressionStatement(value, _)
                    | BoundReturn(_, value, _) -> expressionFacts value
                    | BoundFieldAssignment(target, value, _) -> many [ expressionFacts target; expressionFacts value ]
                    | BoundIf(condition, yes, no, _) ->
                        many
                            [ expressionFacts condition
                              yes |> List.map statementFacts |> many
                              no |> List.map statementFacts |> many ]
                    | BoundWhile(condition, body, _) ->
                        many [ expressionFacts condition; body |> List.map statementFacts |> many ]
                    | BoundLoop(body, _)
                    | BoundAwaitFor(body, _)
                    | BoundBlock(body, _) -> body |> List.map statementFacts |> many
                    | BoundDefer(_, target, _, _) -> publishedEffectFacts state visiting target
                    | BoundUse(_, _, target, value, _) ->
                        target
                        |> CleanupTarget.functionId
                        |> Option.map (publishedEffectFacts state visiting)
                        |> Option.defaultValue
                            { Domains = Set.empty
                              Blocking = BlockingPolicy.Blocking }
                        |> EffectFacts.join (expressionFacts value)
                    | _ -> EffectFacts.none

                function'.Body.Statements |> List.map statementFacts |> many

    and bodyEffectFacts state visiting functionId =
        let functionId = canonicalFunction state.Cleanup.ApplicationTemplates functionId

        match state.FactsCache.TryGetValue functionId with
        | true, result -> result
        | _ ->
            let result = bodyEffectFactsCore state visiting functionId

            if Set.isEmpty visiting then
                state.FactsCache[functionId] <- result

            result

    and publishedEffectFacts state visiting functionId =
        let bodyFunctionId =
            Map.tryFind functionId state.Cleanup.ApplicationTemplates
            |> Option.defaultValue functionId

        match Map.tryFind bodyFunctionId state.Cleanup.Functions with
        | None -> bodyEffectFacts state visiting functionId
        | Some function' ->
            let actual = bodyEffectFacts state visiting functionId

            { Domains =
                if Set.isEmpty function'.Effects then
                    actual.Domains
                else
                    function'.Effects
              Blocking =
                if function'.Blocking = BlockingUnknown then
                    actual.Blocking
                else
                    function'.Blocking }

    let rec effectSafeCore (state: EffectState) requirePure visiting functionId =
        if Set.contains functionId visiting then
            true
        else
            let bodyFunctionId =
                Map.tryFind functionId state.Cleanup.ApplicationTemplates
                |> Option.defaultValue functionId

            match Map.tryFind bodyFunctionId state.Cleanup.Functions with
            | None ->
                importedSummary state.Cleanup.Imports state.Cleanup.ImportedTemplates functionId
                |> Option.exists (fun (_, noAlloc, _, _, isPure, _, _) -> noAlloc && (not requirePure || isPure))
            | Some function' ->
                let visiting = Set.add functionId visiting

                let rec expressionSafe (expression: BoundExpression) =
                    let many values = values |> List.forall expressionSafe

                    match expression.Kind with
                    | BoundBlockValue(statements, tail) -> List.forall statementSafe statements && expressionSafe tail
                    | BoundAtomicOperation(_, _, arguments) -> many arguments && not requirePure
                    | BoundFloatOperation(_, arguments)
                    | BoundIntegerNamed(_, arguments) -> many arguments
                    | BoundBoxCreate _
                    | BoundListReserve _
                    | BoundListAdd _
                    | BoundSmallListSet _ -> false
                    | BoundCall(target, _, _, arguments) ->
                        many arguments && effectSafe state requirePure visiting target
                    | BoundCallableCall(callable, _, _, arguments) ->
                        many (callable :: arguments)
                        && not requirePure
                        && (SemanticTypeCatalog.tryCallable state.Catalog callable.Type
                            |> Option.exists _.NoAlloc)
                    | BoundInterfaceCall(_, _, slot, _, _, arguments, _) ->
                        many arguments
                        && (interfaceSlotMethod state.Cleanup slot
                            |> Option.exists (fun method' -> method'.NoAlloc && (not requirePure || method'.Pure)))
                    | BoundUnary((BoundListDischargeRemaining | BoundSmallListDischargeRemaining | BoundSharedRelease | BoundWeakRelease),
                                 nested) -> expressionSafe nested && not requirePure
                    | BoundTransfer(_, _, nested)
                    | BoundOpaquePack(_, nested)
                    | BoundErasedPack(_, _, nested)
                    | BoundPass(_, _, _, _, nested)
                    | BoundUnary(_, nested)
                    | BoundField(nested, _)
                    | BoundIs(nested, _, _, _, _)
                    | BoundFail(_, nested, _, _)
                    | BoundAttempt(nested, _, _, _, _)
                    | BoundTryResult(nested, _, _, _, _, _, _, _)
                    | BoundAwait(_, nested) -> expressionSafe nested
                    | BoundBinary(left, _, right) -> expressionSafe left && expressionSafe right
                    | BoundProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
                    | BoundFixedArray values -> many values
                    | BoundFixedArrayRepeat(value, _) -> expressionSafe value
                    | BoundSumCase(_, _, values) -> many values
                    | BoundMatch(subject, _, arms, _) ->
                        expressionSafe subject
                        && (arms
                            |> List.forall (fun arm ->
                                arm.Condition |> Option.forall expressionSafe && expressionSafe arm.Value))
                    | BoundCatch(value, _, handler, _) -> expressionSafe value && expressionSafe handler
                    | _ -> true

                and statementSafe =
                    function
                    | BoundLocalDeclaration(_, _, value, _)
                    | BoundAssignment(_, value, _)
                    | BoundExpressionStatement(value, _)
                    | BoundReturn(_, value, _) -> expressionSafe value
                    | BoundFieldAssignment(target, value, _) -> expressionSafe target && expressionSafe value
                    | BoundIf(condition, yes, no, _) ->
                        expressionSafe condition
                        && List.forall statementSafe yes
                        && List.forall statementSafe no
                    | BoundWhile(condition, body, _) -> expressionSafe condition && List.forall statementSafe body
                    | BoundLoop(body, _)
                    | BoundAwaitFor(body, _)
                    | BoundBlock(body, _) -> List.forall statementSafe body
                    | BoundDefer(_, target, _, _) -> effectSafe state requirePure visiting target
                    | BoundUse(_, _, target, value, _) ->
                        expressionSafe value
                        && (match target with
                            | StaticCleanupTarget target -> effectSafe state requirePure visiting target
                            | CallableEnvironmentCleanupTarget _ -> not requirePure)
                    | _ -> true

                function'.Body.Statements |> List.forall statementSafe

    and effectSafe state requirePure visiting functionId =
        let functionId = canonicalFunction state.Cleanup.ApplicationTemplates functionId
        let key = requirePure, functionId

        match state.SafeCache.TryGetValue key with
        | true, result -> result
        | _ ->
            let result = effectSafeCore state requirePure visiting functionId

            if Set.isEmpty visiting then
                state.SafeCache[key] <- result

            result

    // The one cleanup-action predicate for `@cleanup` functions and defer actions (SEM168,
    // ownership.md): transitively infallible, noalloc, no_panic and no_trap.
    let cleanupActionSafe state visiting functionId =
        infallible state.Cleanup visiting functionId
        && effectSafe state false visiting functionId
        && bodyExitSafe state true true visiting functionId

    // Seed neutral values before each fixed point. A changed root schedules only its
    // original reverse dependents; phase order keeps pattern diagnostics between
    // exit solving and effect solving, exactly as in the binding pipeline.
    let private solveBooleanSummary
        summaryFunctionIds
        (summaryDependents: System.Collections.Generic.IDictionary<FunctionId, ResizeArray<FunctionId>>)
        (cache: System.Collections.Generic.Dictionary<'Key, bool>)
        (key: FunctionId -> 'Key)
        (evaluate: FunctionId -> bool)
        =
        let pending = System.Collections.Generic.Queue<FunctionId>()
        let queued = System.Collections.Generic.HashSet<FunctionId>()

        for functionId in summaryFunctionIds do
            cache[key functionId] <- true
            pending.Enqueue functionId
            queued.Add functionId |> ignore

        while pending.Count > 0 do
            let functionId = pending.Dequeue()
            queued.Remove functionId |> ignore
            let cacheKey = key functionId
            let result = evaluate functionId

            if cache[cacheKey] <> result then
                cache[cacheKey] <- result

                for dependent in summaryDependents[functionId] do
                    if queued.Add dependent then
                        pending.Enqueue dependent

    let solveExits (state: EffectState) summaryFunctionIds summaryDependents =
        solveBooleanSummary
            summaryFunctionIds
            summaryDependents
            state.Cleanup.Cache
            id
            (infallibleCore state.Cleanup Set.empty)

        for requireNoPanic, requireNoTrap in [ true, false; false, true; true, true ] do
            solveBooleanSummary
                summaryFunctionIds
                summaryDependents
                state.ExitCache
                (fun functionId -> requireNoPanic, requireNoTrap, functionId)
                (bodyExitSafeCore state requireNoPanic requireNoTrap Set.empty)

    let solveEffects
        (state: EffectState)
        summaryFunctionIds
        (summaryDependents: System.Collections.Generic.IDictionary<FunctionId, ResizeArray<FunctionId>>)
        =
        let pendingEffects = System.Collections.Generic.Queue<FunctionId>()
        let queuedEffects = System.Collections.Generic.HashSet<FunctionId>()

        for functionId in summaryFunctionIds do
            state.FactsCache[functionId] <- EffectFacts.none
            pendingEffects.Enqueue functionId
            queuedEffects.Add functionId |> ignore

        while pendingEffects.Count > 0 do
            let functionId = pendingEffects.Dequeue()
            queuedEffects.Remove functionId |> ignore
            let result = bodyEffectFactsCore state Set.empty functionId

            if state.FactsCache[functionId] <> result then
                state.FactsCache[functionId] <- result

                for dependent in summaryDependents[functionId] do
                    if queuedEffects.Add dependent then
                        pendingEffects.Enqueue dependent

        for requirePure in [ true; false ] do
            solveBooleanSummary
                summaryFunctionIds
                summaryDependents
                state.SafeCache
                (fun functionId -> requirePure, functionId)
                (effectSafeCore state requirePure Set.empty)

    // The one predicate for a declared no_panic/no_trap ceiling (SEM309): the exit check
    // reports it, and the noalloc check skips a function it already reported.
    let private exceedsExitCeiling state (header: FunctionHeader) functionId =
        (header.NoPanic && not (bodyExitSafe state true false Set.empty functionId))
        || (header.NoTrap && not (bodyExitSafe state false true Set.empty functionId))

    // The implementations over their slot's pure/noalloc/effect/no_panic/no_trap ceilings,
    // one entry per method binding: SEM191 reports each, and the noalloc check skips them.
    let private slotCeilingViolations
        (state: EffectState)
        (semanticConformances: seq<SemanticConformance>)
        (semanticInterfacesById: Map<InterfaceId, SemanticInterface>)
        =
        [ for conformance in semanticConformances do
              let interface' = semanticInterfacesById[conformance.InterfaceId]

              for { Slot = slot; Target = target } in conformance.MethodBindings do
                  match interface'.Methods |> List.tryFind (fun method' -> method'.FunctionId = slot) with
                  | Some method' when
                      state.Cleanup.Functions.ContainsKey target
                      && (let actualEffects = publishedEffectFacts state Set.empty target

                          (method'.Pure && not (effectSafe state true Set.empty target))
                          || (method'.NoAlloc && not (effectSafe state false Set.empty target))
                          || not (
                              EffectFacts.within
                                  { Domains = method'.Effects
                                    Blocking = method'.Blocking }
                                  actualEffects
                          )
                          || (method'.NoPanic && not (bodyExitSafe state true false Set.empty target))
                          || (method'.NoTrap && not (bodyExitSafe state false true Set.empty target)))
                      ->
                      yield target
                  | Some _
                  | None -> () ]

    // A diagnostic witness reads already-solved safety predicates. It never
    // decides admission: cleanupActionSafe remains the owner of that verdict.
    let private cleanupOperationCause state (expression: BoundExpression) =
        let effects noAlloc noPanic noTrap infallible =
            [ if not noAlloc then
                  "may allocate"
              if not noPanic then
                  "may panic"
              if not noTrap then
                  "may trap"
              if not infallible then
                  "may fail" ]

        let targetCause target =
            let canonical = canonicalFunction state.Cleanup.ApplicationTemplates target

            let name =
                Map.tryFind canonical state.Cleanup.Functions
                |> Option.map _.Name
                |> Option.orElseWith (fun () ->
                    state.Cleanup.Imports
                    |> List.tryFind (fun value -> value.FunctionId = canonical)
                    |> Option.map _.Name)
                |> Option.defaultValue "the selected call"

            name,
            effects
                (effectSafe state false Set.empty target)
                (bodyExitSafe state true false Set.empty target)
                (bodyExitSafe state false true Set.empty target)
                (infallible state.Cleanup Set.empty target)

        match expression.Kind with
        | BoundCall(target, _, _, _) -> Some(targetCause target)
        | BoundCallableCall(callable, failure, _, _) ->
            SemanticTypeCatalog.tryCallable state.Catalog callable.Type
            |> Option.map (fun contract ->
                "callable invocation", effects contract.NoAlloc contract.NoPanic contract.NoTrap failure.IsNone)
        | BoundInterfaceCall(_, _, slot, failure, _, _, _) ->
            interfaceSlotMethod state.Cleanup slot
            |> Option.map (fun method' ->
                method'.Name, effects method'.NoAlloc method'.NoPanic method'.NoTrap failure.IsNone)
        | BoundBoxCreate _ -> Some("Box or array construction", [ "may allocate" ])
        | BoundListReserve _ -> Some("List reservation", [ "may allocate" ])
        | BoundListAdd(inlineStorage, _, _, _, _, _, _) ->
            let panics =
                BoundOperation.expressionEffect
                    (fun typeId ->
                        SemanticTypeCatalog.tryFixedArray state.Catalog typeId
                        |> Option.bind (fun array -> ConstantExtent.tryValue array.Length))
                    expression.Kind
                |> Option.exists PrimitiveEffect.mayPanic

            let operation, allocation =
                if inlineStorage then
                    "SmallList insertion", "lacks a compiler proof of noalloc"
                else
                    "List insertion", "may allocate"

            Some(operation, allocation :: effects true (not panics) true true)
        | BoundSmallListSet _ -> Some("SmallList replacement", [ "lacks a compiler proof of noalloc" ])
        | BoundFail _ -> Some("failure propagation", [ "may fail" ])
        | BoundPanic -> Some("panic", [ "may panic" ])
        | BoundTrap -> Some("trap", [ "may trap" ])
        | BoundConstantParameter _
        | BoundAssociatedConstant _
        | BoundFloatConstant _
        | BoundInt32Constant _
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
        | BoundClosedThunk _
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
        | BoundFloatOperation _
        | BoundIntegerNamed _
        | BoundField _
        | BoundSumCase _
        | BoundMatch _
        | BoundBlockValue _
        | BoundIs _
        | BoundCatch _
        | BoundAttempt _
        | BoundTryResult _
        | BoundAwait _
        | BoundScratchAllocator _ ->
            BoundOperation.expressionEffect
                (fun typeId ->
                    SemanticTypeCatalog.tryFixedArray state.Catalog typeId
                    |> Option.bind (fun array -> ConstantExtent.tryValue array.Length))
                expression.Kind
            |> Option.map (fun effect ->
                PrimitiveEffect.operationName effect,
                effects true (not (PrimitiveEffect.mayPanic effect)) (not (PrimitiveEffect.mayTrap effect)) true)

    let private cleanupCauses state functionId =
        let rec expression value =
            let children = BoundFlow.expressionChildren value |> List.collect expression

            let own =
                cleanupOperationCause state value
                |> Option.filter (snd >> List.isEmpty >> not)
                |> Option.map (fun (name, effects) -> value.Origin, name, effects)
                |> Option.toList

            children @ own

        let rec functionCauses visited target =
            let target = canonicalFunction state.Cleanup.ApplicationTemplates target

            if Set.contains target visited then
                []
            else
                match Map.tryFind target state.Cleanup.Functions with
                | None -> []
                | Some function' ->
                    let expressions =
                        function'.Body.Statements
                        |> List.collect BoundFlow.statementExpressions
                        |> List.collect expression

                    let nested =
                        function'.Body.Statements
                        |> List.collect BoundFlow.statementDeferredTargets
                        |> List.collect (functionCauses (Set.add target visited))

                    expressions @ nested

        functionCauses Set.empty functionId |> List.distinct

    let private reportCleanup state tree (errors: ResizeArray<Diagnostic>) (cleanup: BoundFunction) =
        match cleanupCauses state cleanup.FunctionId with
        | [] ->
            errors.Add(
                diagnostic
                    "SEM168"
                    tree
                    cleanup.Origin
                    "cleanup/defer action must be transitively noalloc, no_panic, no_trap, and infallible"
            )
        | causes ->
            for origin, operation, effects in causes do
                let effects = String.concat ", " effects

                let message =
                    $"cleanup/defer ceiling disallows '{operation}': this operation {effects}"

                if
                    not (
                        errors
                        |> Seq.exists (fun known ->
                            known.Id = "SEM168" && known.Range = Some origin && known.Message = message)
                    )
                then
                    errors.Add(diagnostic "SEM168" tree origin message)

    // Completed safety results are checked in source phase order: function exit,
    // effect and cleanup ceilings, interface ceilings, then deferred/drain bodies.
    // Keep each pass separate so diagnostics retain their original ordering.
    let validateEffects
        (state: EffectState)
        (tree: Buk.SourceSyntax.SyntaxTree)
        (errors: ResizeArray<Diagnostic>)
        (headers: seq<FunctionHeader>)
        (allBoundFunctions: BoundFunction list)
        (semanticConformances: seq<SemanticConformance>)
        (semanticInterfacesById: Map<InterfaceId, SemanticInterface>)
        =
        let exitCeilings =
            headers |> Seq.map (fun header -> header.FunctionId, header) |> Map.ofSeq

        // Generic Error: From[S] uses the From.From slot as a constraint witness.
        // Concrete panicking implementations still go through the body check.
        let constrainedFromWitness target =
            semanticInterfacesById
            |> Map.exists (fun _ interface' ->
                interface'.Parameters.Length = 1
                && (interface'.Methods
                    |> List.exists (fun method' ->
                        method'.FunctionId = target
                        && not method'.HasReceiver
                        && method'.ParameterModes = [ Take ]
                        && method'.ParameterRoles = [ Ordinary ]
                        && method'.FailureType.IsNone
                        && method'.Pure
                        && method'.NoAlloc
                        && method'.Execution = Direct
                        && method'.GenericParameters.IsEmpty)))

        for function' in allBoundFunctions do
            for target, origin in summaryCalls function'.Body.Statements |> snd do
                let canonical = canonicalFunction state.Cleanup.ApplicationTemplates target

                if not (constrainedFromWitness canonical) then
                    let safe =
                        match Map.tryFind canonical state.Cleanup.Functions with
                        | Some implementation -> not implementation.UnsafeCallerObligation
                        | None ->
                            Seq.append state.Cleanup.Imports (state.Cleanup.ImportedTemplates |> Seq.map _.Function)
                            |> Seq.tryFind (fun imported -> imported.FunctionId = canonical)
                            |> Option.exists (fun imported ->
                                not imported.UnsafeCallerObligation && imported.Execution = Direct)

                    if
                        not safe
                        || not (effectSafe state true Set.empty target)
                        || not (bodyExitSafe state true true Set.empty target)
                    then
                        errors.Add(
                            diagnostic
                                "SEM137"
                                tree
                                origin
                                "implicit From requires the selected safe Direct infallible pure/noalloc/no_panic/no_trap operation"
                        )

        allBoundFunctions
        |> Seq.iter (fun function' ->
            match Map.tryFind function'.FunctionId exitCeilings with
            | Some header when exceedsExitCeiling state header function'.FunctionId ->
                errors.Add(
                    diagnostic "SEM309" tree function'.Origin "function exceeds its no_panic/no_trap effect ceiling"
                )
            | _ -> ())

        allBoundFunctions
        |> Seq.iter (fun function' ->
            match Map.tryFind function'.FunctionId exitCeilings with
            | Some header ->
                let actual = bodyEffectFacts state Set.empty function'.FunctionId
                let domainCeiling = header.Pure || header.DeclaredEffects.DomainsSpecified

                if
                    (domainCeiling
                     && not (Set.isSubset actual.Domains header.DeclaredEffects.Domains))
                    || (header.DeclaredEffects.Blocking
                        |> Option.exists (fun ceiling -> not (BlockingPolicy.satisfies ceiling actual.Blocking)))
                then
                    errors.Add(
                        diagnostic
                            "SEM310"
                            tree
                            function'.Origin
                            "function exceeds its declared uses/Blocking effect ceiling"
                    )
            | None -> ())


        allBoundFunctions
        |> Seq.filter _.IsCleanup
        |> Seq.filter (fun cleanup -> not (cleanupActionSafe state Set.empty cleanup.FunctionId))
        |> Seq.iter (reportCleanup state tree errors)

        for target in slotCeilingViolations state semanticConformances semanticInterfacesById do
            errors.Add(
                diagnostic
                    "SEM191"
                    tree
                    state.Cleanup.Functions[target].Origin
                    "interface implementation exceeds its pure/noalloc effect ceiling"
            )

        allBoundFunctions
        |> Seq.collect (fun function' -> function'.Body.Statements |> List.collect BoundFlow.statementDeferredTargets)
        |> Seq.distinct
        // A defer action is a cleanup action: the same predicate as `@cleanup`, whose effect
        // and exit parts read a callable call's declared `noalloc no_panic no_trap` contract.
        |> Seq.filter (fun target -> not (cleanupActionSafe state Set.empty target))
        |> Seq.iter (fun target -> reportCleanup state tree errors state.Cleanup.Functions[target])

        allBoundFunctions
        |> Seq.collect (fun function' -> function'.Body.Statements |> List.collect BoundFlow.statementDrainTargets)
        |> Seq.distinct
        |> Seq.filter (drainSafe state Set.empty >> not)
        |> Seq.iter (fun target ->
            let consumer = state.Cleanup.Functions[target]

            errors.Add(
                diagnostic
                    "SEM227"
                    tree
                    consumer.Origin
                    "SmallList.Drain consumer must be transitively no_panic, no_trap, and infallible"
            ))

        exitCeilings

    // A declared noalloc ceiling (a function's, or a closure literal's callable type's) is
    // checked here, located, after effect solving; HIR051 is its consumer-verification twin.
    // One diagnostic per function: a function whose ceilings another check owns is skipped
    // (@cleanup and defer actions: SEM168; an implementation over its slot's ceilings:
    // SEM191, while an implementation's own stricter noalloc is checked here; a function
    // already over its no_panic/no_trap ceiling: the SEM309 exit check).
    let validateNoAllocCeilings
        (state: EffectState)
        (tree: Buk.SourceSyntax.SyntaxTree)
        (errors: ResizeArray<Diagnostic>)
        (exitCeilings: Map<FunctionId, FunctionHeader>)
        (allBoundFunctions: BoundFunction list)
        (semanticConformances: seq<SemanticConformance>)
        (semanticInterfacesById: Map<InterfaceId, SemanticInterface>)
        =
        let deferTargets =
            allBoundFunctions
            |> Seq.collect (fun function' ->
                function'.Body.Statements |> List.collect BoundFlow.statementDeferredTargets)
            |> Set.ofSeq

        let slotReported =
            slotCeilingViolations state semanticConformances semanticInterfacesById
            |> Set.ofList

        let reportedElsewhere (function': BoundFunction) =
            function'.IsCleanup
            || slotReported.Contains function'.FunctionId
            || deferTargets.Contains function'.FunctionId
            || (Map.tryFind function'.FunctionId exitCeilings
                |> Option.exists (fun header -> exceedsExitCeiling state header function'.FunctionId))

        allBoundFunctions
        |> Seq.filter (fun function' ->
            function'.NoAlloc
            && not (reportedElsewhere function')
            && not (effectSafe state false Set.empty function'.FunctionId))
        |> Seq.iter (fun function' ->
            errors.Add(diagnostic "SEM309" tree function'.Origin "function exceeds its noalloc effect ceiling"))

    // `bounds` is the constraint scope's proven Copy bound (GC4), never an assumed empty one.
    let private dispositionCopyUnder builtins definitionsById fixedArrays bounds typeId =
        OwnershipObligations.isDispositionCopy
            bounds
            (OwnershipObligations.isCopyScalar builtins)
            (TypeDefinitions.dispositionCopyShape definitionsById fixedArrays)
            typeId

    /// The proven Copy bound of the package's Take-failure rows (IE-04): the Copy rows of its
    /// function templates and conformances, the scope the HIR and MIR verifiers re-derive
    /// the rows under (HirFacts.copyBoundTypes, MirFacts.copyBoundTypes).
    let summaryCopyBounds (functionTemplates: seq<SemanticFunctionTemplate>) (conformances: seq<SemanticConformance>) =
        Seq.append (functionTemplates |> Seq.collect _.Constraints) (conformances |> Seq.collect _.Constraints)
        |> GenericBounds.copyBounds

    // Publication consumes solved Take facts. Declaration-dependent target matching
    // remains upstream; these maps never initiate a new conformance demand.
    type PublicationInputs =
        { Effects: EffectState
          Tree: Buk.SourceSyntax.SyntaxTree
          Errors: ResizeArray<Diagnostic>
          Builtins: BuiltinTypes
          Definitions: Map<TypeId, SemanticTypeDefinition>
          Arrays: seq<SemanticFixedArray>
          CopyBound: CopyBounds<TypeId>
          Ceilings: Map<FunctionId, FunctionHeader>
          Analyses: Map<FunctionId * int, Set<TakeFailureDisposition> * Set<FunctionId * int>>
          Summaries: Map<FunctionId * int, Set<TakeFailureDisposition>> }

    let requiredParameters builtins definitionsById fixedArrays bounds (function': BoundFunction) =
        let required =
            function'.Parameters
            |> List.map (fun parameter -> parameter.Mode, parameter.Type)
            |> OwnershipObligations.takeFailureDispositionIndices
                (dispositionCopyUnder builtins definitionsById fixedArrays bounds)
                function'.FailureType.IsSome
            |> Set.ofList

        function'.Parameters |> List.indexed |> List.filter (fst >> required.Contains)

    let finalizeFunction (inputs: PublicationInputs) (function': BoundFunction) =
        let actualEffects = bodyEffectFacts inputs.Effects Set.empty function'.FunctionId

        let declaredEffects =
            Map.tryFind function'.FunctionId inputs.Ceilings
            |> Option.map _.DeclaredEffects
            |> Option.defaultValue
                { Domains = Set.empty
                  DomainsSpecified = false
                  Blocking = None }

        let publishedEffects =
            if declaredEffects.DomainsSpecified || function'.Pure then
                declaredEffects.Domains
            else
                actualEffects.Domains

        let publishedBlocking =
            declaredEffects.Blocking |> Option.defaultValue actualEffects.Blocking

        let dispositions =
            requiredParameters inputs.Builtins inputs.Definitions inputs.Arrays inputs.CopyBound function'
            |> List.map (fun (index, parameter) ->
                let key = function'.FunctionId, index

                let values =
                    match Map.tryFind key inputs.Analyses with
                    | Some(_, dependencies) when
                        dependencies
                        |> Set.forall (fun dependency ->
                            let target, index = dependency

                            let target =
                                Map.tryFind target inputs.Effects.Cleanup.ApplicationTemplates
                                |> Option.defaultValue target

                            Map.tryFind (target, index) inputs.Summaries
                            |> Option.exists (Set.isEmpty >> not))
                        ->
                        Map.tryFind key inputs.Summaries |> Option.defaultValue Set.empty
                    | _ -> Set.empty

                if values.IsEmpty then
                    inputs.Errors.Add(
                        diagnostic
                            "SEM174"
                            inputs.Tree
                            parameter.Origin
                            $"fallible Take owner '{parameter.Name}' has no verified Returned, Transferred, Discharged, or Committed disposition"
                    )

                index, values |> Set.toList)

        { function' with
            Pure = function'.Pure || effectSafe inputs.Effects true Set.empty function'.FunctionId
            NoAlloc =
                function'.NoAlloc
                || effectSafe inputs.Effects false Set.empty function'.FunctionId
            NonBlocking = publishedBlocking = BlockingPolicy.NonBlocking
            Effects = publishedEffects
            Blocking = publishedBlocking
            TakeFailureDispositions = dispositions }

    // Interface publication follows function execution/await validation. Preserve
    // implementation order and require one common verified disposition contract.
    let finalizeInterfaces
        (inputs: PublicationInputs)
        (semanticInterfaces: seq<SemanticInterface>)
        (semanticConformances: seq<SemanticConformance>)
        =
        let requiredIndices
            (parameterModes: PassingMode list)
            (parameterTypes: TypeId list)
            (failureType: TypeId option)
            =
            List.zip parameterModes parameterTypes
            |> OwnershipObligations.takeFailureDispositionIndices
                (dispositionCopyUnder inputs.Builtins inputs.Definitions inputs.Arrays inputs.CopyBound)
                failureType.IsSome

        let dispositionRows
            (functionId: FunctionId)
            (parameterModes: PassingMode list)
            (parameterTypes: TypeId list)
            (failureType: TypeId option)
            =
            requiredIndices parameterModes parameterTypes failureType
            |> List.choose (fun index ->
                Map.tryFind (functionId, index) inputs.Summaries
                |> Option.map (Set.toList >> fun values -> index, values))

        let finalizedInterfaces =
            semanticInterfaces
            |> Seq.map (fun interface' ->
                { interface' with
                    Methods =
                        interface'.Methods
                        |> List.map (fun method' ->
                            let implementations =
                                semanticConformances
                                |> Seq.choose (fun conformance ->
                                    if conformance.InterfaceId = interface'.InterfaceId then
                                        conformance.MethodBindings
                                        |> List.tryFind (_.Slot >> (=) method'.FunctionId)
                                        |> Option.map _.Target
                                    else
                                        None)
                                |> Seq.distinct
                                |> Seq.toList

                            let candidates =
                                implementations
                                |> List.map (fun target ->
                                    dispositionRows
                                        target
                                        method'.ParameterModes
                                        method'.ParameterTypes
                                        method'.FailureType)
                                |> List.distinct

                            let dispositions =
                                if not method'.TakeFailureDispositions.IsEmpty then
                                    method'.TakeFailureDispositions
                                else
                                    match candidates with
                                    | [ values ] -> values
                                    | _ -> []

                            if
                                not
                                    (requiredIndices method'.ParameterModes method'.ParameterTypes method'.FailureType)
                                        .IsEmpty
                                && (dispositions.IsEmpty || candidates |> List.exists ((<>) dispositions))
                            then
                                inputs.Errors.Add(
                                    packageDiagnostic
                                        "SEM174"
                                        $"fallible Take interface method '{method'.Name}' has no single verified disposition"
                                )

                            { method' with
                                TakeFailureDispositions = dispositions }) })
            |> Seq.toList

        finalizedInterfaces

    // Take failure analysis walks completed bodies in function/parameter order.
    // Exact interface selection still normalizes prerequisites at each original
    // encounter: that can allocate types, adopt applications and report failures.
    // Use the concrete source normalization owner, not a copied context or a
    // callback service. This operation has no initializer/body reentry parameter.
    // Invocation dependencies and ordinary dependencies remain distinct inputs to
    // the existing OwnershipObligations solver; this owner adds no second solver.
    let analyzeTake
        (effects: EffectState)
        (declarationState: DeclarationCompletion.State)
        (definitionsById: Map<TypeId, SemanticTypeDefinition>)
        (fixedArrays: seq<SemanticFixedArray>)
        (copyBound: CopyBounds<TypeId>)
        (allBoundFunctions: BoundFunction list)
        (semanticConformances: seq<SemanticConformance>)
        =
        let exactFunction functionId =
            Map.tryFind functionId effects.Cleanup.ApplicationTemplates
            |> Option.defaultValue functionId
            |> fun target -> Map.tryFind target effects.Cleanup.Functions

        let interfaceTarget subject interfaceId interfaceArguments slot =
            let matching =
                semanticConformances
                |> Seq.choose (fun conformance ->
                    TypeNormalization.matchPattern
                        declarationState.TypeCatalog
                        conformance.TargetTypeId
                        conformance.InterfaceArguments
                        conformance.InterfaceId
                        subject
                        interfaceArguments
                        interfaceId
                        conformance.Parameters
                    |> Option.filter (fun bindings ->
                        DeclarationCompletion.conformancePrerequisitesSatisfiedWith
                            declarationState
                            (GenericBounds.copyBounds
                             >> dispositionCopyUnder declarationState.Builtins definitionsById fixedArrays)
                            []
                            bindings
                            conformance.Constraints
                        && conformance.Parameters
                           |> List.forall (fun parameter -> Map.containsKey parameter.TypeId bindings))
                    |> Option.map (fun bindings -> conformance, bindings))
                |> Seq.toList

            let matchingById =
                matching
                |> List.map (fun (conformance, bindings) -> conformance.ConformanceId, (conformance, bindings))
                |> Map.ofList

            Specialization.selectMostSpecific
                (fun conformanceId ->
                    Map.tryFind conformanceId matchingById
                    |> Option.bind (fst >> _.ParentConformanceId))
                (matchingById |> Map.keys |> Seq.toList)
            |> Option.bind (fun conformanceId -> Map.tryFind conformanceId matchingById)
            |> Option.bind (fun (conformance, _) ->
                let slot =
                    Map.tryFind slot effects.Cleanup.InterfaceSlots |> Option.defaultValue slot

                conformance.MethodBindings
                |> List.tryFind (_.Slot >> (=) slot)
                |> Option.map _.Target)

        let directTakenLocal (value: BoundExpression) =
            match value with
            | { Kind = BoundPass(index, Take, true, _, { Kind = BoundLocal local }) } -> Some(index, local)
            | _ -> None

        let directDisposition target =
            match exactFunction target with
            | Some function' when function'.FailureType.IsSome -> None
            | Some function' when function'.IsCleanup -> Some(Discharged target)
            | Some _ -> Some(Committed target)
            | None ->
                effects.Cleanup.Imports
                |> List.tryFind (fun imported -> imported.FunctionId = target)
                |> Option.bind (fun imported ->
                    if imported.FailureType.IsSome then None
                    elif imported.IsCleanup then Some(Discharged target)
                    else Some(Committed target))

        let invocationDependencies =
            System.Collections.Generic.Dictionary<FunctionId * int, Set<(FunctionId * int) * (FunctionId * int)>>()

        let analyzeParameter (function': BoundFunction) (parameter: BoundParameter) =
            let key =
                function'.FunctionId,
                (function'.Parameters
                 |> List.findIndex (fun value -> value.LocalId = parameter.LocalId))

            // The path rule (ERA1 FR3 R3-1): the published dispositions must hold on every path
            // that reaches a failure edge, so one path's Committed or Returned never masks
            // another path that moved the owner where no disposition is verified (into a
            // local, a struct, a tuple, a stored field: reclaimed at scope exit, which is no
            // disposition). The analysis below marks each such move (`lostMoves`), and the
            // statement walk carries whether the owner may have been lost on the way; a
            // propagating failure point reached in that state makes the whole parameter
            // unverified (SEM174). A failure point in the same statement as the move counts as
            // after it. `Reclaimed` is FALLIBLE-TAKE-RECLAIM-001.
            let lostMoves = ref 0
            let lostBeforeFailure = ref false

            let rec propagates part =
                match part with
                | BoundPart.Expression expression ->
                    (match BoundFlow.failureDisposition expression with
                     | Some(BoundPropagate _) -> true
                     | Some BoundCapture
                     | None -> false)
                    || (BoundParts.expressionParts expression |> List.exists propagates)
                | BoundPart.Statement statement -> BoundParts.statementParts statement |> List.exists propagates

            // Runs one statement's analysis and applies the path rule to it.
            let guarded mayLost current analyze =
                let before = lostMoves.Value
                let result: Set<TakeFailureDisposition> * Set<FunctionId * int> = analyze ()
                let lostHere = lostMoves.Value > before

                if (mayLost || lostHere) && propagates (BoundPart.Statement current) then
                    lostBeforeFailure.Value <- true

                result, mayLost || lostHere

            let lose () =
                lostMoves.Value <- lostMoves.Value + 1
                Set.empty, Set.empty

            let rec analyzeExpression inFailurePayload (value: BoundExpression) =
                let many values =
                    values
                    |> List.map (analyzeExpression inFailurePayload)
                    |> List.fold
                        (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                            Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                        (Set.empty, Set.empty)

                // The operands other than a direct `take` of the parameter, which the form
                // itself turns into a disposition or a dependency.
                let others values =
                    values
                    |> List.filter (directTakenLocal >> Option.forall (snd >> (<>) parameter.LocalId))

                let call target values =
                    let mutable nested = many (others values)

                    for value in values do
                        match value.Kind with
                        | BoundPass(index, Take, _, _, { Kind = BoundClosedThunk(thunk, captures, _, _) }) ->
                            for _, capture in captures do
                                match directTakenLocal capture with
                                | Some(captureIndex, local) when local = parameter.LocalId ->
                                    match directDisposition target with
                                    | Some disposition -> nested <- Set.add disposition (fst nested), snd nested
                                    | None ->
                                        let known =
                                            match invocationDependencies.TryGetValue key with
                                            | true, values -> values
                                            | _ -> Set.empty

                                        invocationDependencies[key] <-
                                            Set.add ((target, index), (thunk, captureIndex)) known
                                | _ -> ()
                        | _ -> ()

                    values
                    |> List.choose directTakenLocal
                    |> List.filter (snd >> (=) parameter.LocalId)
                    |> List.fold
                        (fun (dispositions, dependencies) (index, _) ->
                            match directDisposition target with
                            | Some disposition -> Set.add disposition dispositions, dependencies
                            | None -> dispositions, Set.add (target, index) dependencies)
                        nested

                match value.Kind with
                | BoundBlockValue(statements, tail) ->
                    let (dispositions, dependencies), _ = sequence false statements
                    let tailDispositions, tailDependencies = analyzeExpression inFailurePayload tail
                    Set.union dispositions tailDispositions, Set.union dependencies tailDependencies
                | BoundTransfer(true, _, { Kind = BoundLocal local }) when local = parameter.LocalId ->
                    if inFailurePayload then
                        Set.singleton Returned, Set.empty
                    else
                        lose ()
                | BoundPass(_, Take, true, _, { Kind = BoundLocal local }) when
                    local = parameter.LocalId && not inFailurePayload
                    ->
                    lose ()
                | BoundCall(target, _, _, values) -> call target values
                | BoundCallableCall(callable, _, _, values) ->
                    let dispositions, dependencies = many (others [ callable ] @ values)

                    match directTakenLocal callable with
                    | Some(_, local) when local = parameter.LocalId ->
                        Set.add (Invoked parameter.Type) dispositions, dependencies
                    | _ -> dispositions, dependencies
                | BoundListAdd(_, receiver, added, _, _, _, BoundPropagate _) ->
                    let receiverDispositions, receiverDependencies = analyzeExpression false receiver

                    let addedDispositions, addedDependencies = analyzeExpression true added

                    Set.union receiverDispositions addedDispositions, Set.union receiverDependencies addedDependencies
                | BoundListAdd(_, receiver, added, _, _, _, BoundCapture) -> many [ receiver; added ]
                | BoundSmallListSet(receiver, index, added, _, _, _, BoundPropagate _) ->
                    let receiverDispositions, receiverDependencies = analyzeExpression false receiver

                    let indexDispositions, indexDependencies = analyzeExpression false index
                    let addedDispositions, addedDependencies = analyzeExpression true added

                    Set.unionMany [ receiverDispositions; indexDispositions; addedDispositions ],
                    Set.unionMany [ receiverDependencies; indexDependencies; addedDependencies ]
                | BoundSmallListSet(receiver, index, added, _, _, _, BoundCapture) -> many [ receiver; index; added ]
                | BoundInterfaceCall(subject, interfaceId, slot, _, _, values, interfaceArguments) ->
                    match interfaceTarget subject interfaceId interfaceArguments slot with
                    | Some target -> call target values
                    | None -> many values
                | BoundBoxCreate(_, _, values) ->
                    let dispositions, dependencies = many (others values)

                    values
                    |> List.choose directTakenLocal
                    |> List.filter (snd >> (=) parameter.LocalId)
                    |> List.fold
                        (fun (dispositions, dependencies) _ -> Set.add Returned dispositions, dependencies)
                        (dispositions, dependencies)
                | BoundStructuredCallbackScope(_, values) ->
                    // The environment operand (index 1) discharges the moved parameter; a move
                    // of it into any other operand is analyzed, and verifies nothing.
                    match
                        values
                        |> List.indexed
                        |> List.choose (fun (index, value) ->
                            match value.Kind with
                            | BoundPass(_, Take, true, _, { Kind = BoundLocal local })
                            | BoundTransfer(true, _, { Kind = BoundLocal local }) -> Some(index, local)
                            | _ -> None)
                        |> List.tryFind (fun (index, local) -> index = 1 && local = parameter.LocalId)
                    with
                    | Some _ ->
                        let dispositions, dependencies =
                            values |> List.indexed |> List.filter (fst >> (<>) 1) |> List.map snd |> many

                        Set.add (EnvironmentDischarged parameter.Type) dispositions, dependencies
                    | None -> many values
                | BoundFail(_, nested, _, BoundPropagate _) -> analyzeExpression true nested
                | BoundFail(_, nested, _, BoundCapture) -> analyzeExpression false nested
                | BoundTransfer(_, _, nested)
                | BoundOpaquePack(_, nested)
                | BoundErasedPack(_, _, nested)
                | BoundPass(_, _, _, _, nested)
                | BoundUnary(_, nested)
                | BoundField(nested, _)
                | BoundIs(nested, _, _, _, _) -> analyzeExpression inFailurePayload nested
                | BoundBinary(left, _, right) -> many [ left; right ]
                | BoundProduct(_, fields) -> fields |> List.map snd |> many
                | BoundFixedArray values -> many values
                | BoundFixedArrayRepeat(value, _) -> analyzeExpression inFailurePayload value
                | BoundSumCase(_, _, values) -> many values
                | BoundMatch(subject, _, arms, _) ->
                    subject
                    :: (arms
                        |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ]))
                    |> many
                | BoundCatch(value, _, handler, _) -> many [ value; handler ]
                | BoundTryResult(({ Kind = BoundLocal local } as nested), _, _, _, _, _, _, BoundPropagate _) when
                    local = parameter.LocalId
                    ->
                    let dispositions, dependencies = analyzeExpression inFailurePayload nested
                    Set.add Returned dispositions, dependencies
                | BoundAttempt(nested, _, _, _, _)
                | BoundTryResult(nested, _, _, _, _, _, _, _)
                | BoundAwait(_, nested) -> analyzeExpression inFailurePayload nested
                | _ -> Set.empty, Set.empty

            and statement mayLost =
                function
                | BoundLocalDeclaration(_, _, value, _)
                | BoundAssignment(_, value, _)
                | BoundExpressionStatement(value, _)
                | BoundReturn(_, value, _) as current ->
                    guarded mayLost current (fun () -> analyzeExpression false value)
                | BoundFieldAssignment(target, value, _) as current ->
                    guarded mayLost current (fun () ->
                        let firstDispositions, firstDependencies = analyzeExpression false target
                        let secondDispositions, secondDependencies = analyzeExpression false value

                        Set.union firstDispositions secondDispositions, Set.union firstDependencies secondDependencies)
                | BoundIf(condition, yes, no, _) -> branches mayLost condition yes no
                | BoundWhile(condition, body, _) -> repeated mayLost (Some condition) body
                | BoundLoop(body, _)
                | BoundAwaitFor(body, _) -> repeated mayLost None body
                | BoundBlock(body, _) -> sequence mayLost body
                | BoundUse(_, _, target, value, _) as current ->
                    guarded mayLost current (fun () ->
                        match value.Kind with
                        | BoundLocal local
                        | BoundTransfer(true, _, { Kind = BoundLocal local }) when local = parameter.LocalId ->
                            match target with
                            | StaticCleanupTarget target -> Set.singleton (Discharged target), Set.empty
                            | CallableEnvironmentCleanupTarget typeId ->
                                Set.singleton (EnvironmentDischarged typeId), Set.empty
                        | _ ->
                            match value.Kind with
                            | BoundUnary(BoundOwnedArrayFromList,
                                         { Kind = BoundPass(_, Take, true, _, { Kind = BoundLocal local }) })
                            | BoundUnary(BoundBoxIntoInner,
                                         { Kind = BoundTransfer(true, _, { Kind = BoundLocal local }) }) when
                                local = parameter.LocalId
                                ->
                                // The original storage is consumed, and the payload's registered
                                // static cleanup covers every later failure. Environment discharge
                                // describes a taken callable itself; it cannot certify an
                                // extracted container payload.
                                match target with
                                | StaticCleanupTarget cleanup -> Set.singleton (Discharged cleanup), Set.empty
                                | CallableEnvironmentCleanupTarget _ ->
                                    Set.singleton (Transferred value.Type), Set.empty
                            | _ -> analyzeExpression false value)
                | BoundDefer(_, target, captures, _) when
                    captures
                    |> List.exists (fun (local, mode, _, _) -> local = parameter.LocalId && mode = Take)
                    ->
                    ((directDisposition target |> Option.toList |> Set.ofList), Set.empty), mayLost
                | _ -> (Set.empty, Set.empty), mayLost

            // An `if` continues with what either branch that does not leave carries.
            and branches mayLost condition yes no =
                let (conditionDispositions, conditionDependencies), afterCondition =
                    guarded mayLost (BoundExpressionStatement(condition, condition.Origin)) (fun () ->
                        analyzeExpression false condition)

                let (yesDispositions, yesDependencies), afterYes = sequence afterCondition yes
                let (noDispositions, noDependencies), afterNo = sequence afterCondition no

                let continues statements after =
                    after && not (BoundFlow.sequenceDiverges statements)

                (Set.unionMany [ conditionDispositions; yesDispositions; noDispositions ],
                 Set.unionMany [ conditionDependencies; yesDependencies; noDependencies ]),
                continues yes afterYes || continues no afterNo

            // A loop body is entered with what its condition carries (a body that moved the owner
            // and continued is SEM123); after the loop a move anywhere in it may be lost, by a
            // `break` or a final iteration.
            and repeated mayLost condition body =
                let before = lostMoves.Value

                let (conditionDispositions, conditionDependencies), afterCondition =
                    match condition with
                    | Some condition ->
                        guarded mayLost (BoundExpressionStatement(condition, condition.Origin)) (fun () ->
                            analyzeExpression false condition)
                    | None -> (Set.empty, Set.empty), mayLost

                let (bodyDispositions, bodyDependencies), _ = sequence afterCondition body

                (Set.union conditionDispositions bodyDispositions, Set.union conditionDependencies bodyDependencies),
                afterCondition || lostMoves.Value > before

            and sequence mayLost statements =
                statements
                |> List.fold
                    (fun ((dispositions, dependencies), mayLost) current ->
                        let (nextDispositions, nextDependencies), after = statement mayLost current
                        (Set.union dispositions nextDispositions, Set.union dependencies nextDependencies), after)
                    ((Set.empty, Set.empty), mayLost)

            let analyzed, _ = sequence false function'.Body.Statements

            if lostBeforeFailure.Value then
                Set.empty, Set.empty
            else
                analyzed

        let requiredParameters =
            requiredParameters declarationState.Builtins definitionsById fixedArrays copyBound

        let analyses =
            allBoundFunctions
            |> List.collect (fun function' ->
                requiredParameters function'
                |> List.map (fun (index, parameter) ->
                    (function'.FunctionId, index), analyzeParameter function' parameter))
            |> Map.ofList

        let dispositionOwnerTypes =
            allBoundFunctions
            |> List.collect (fun function' ->
                requiredParameters function'
                |> List.map (fun (index, parameter) -> (function'.FunctionId, index), parameter.Type))
            |> Map.ofList

        let initialSummaries =
            [ yield! effects.Cleanup.Imports
              yield! effects.Cleanup.ImportedTemplates |> List.map _.Function ]
            |> List.collect (fun imported ->
                imported.TakeFailureDispositions
                |> List.map (fun (index, values) -> (imported.FunctionId, index), Set.ofList values))
            |> List.fold (fun state (key, values) -> Map.add key values state) Map.empty

        let summaries =
            OwnershipObligations.resolveTakeFailureDispositions
                (fun (target, index) ->
                    Map.tryFind target effects.Cleanup.ApplicationTemplates
                    |> Option.defaultValue target,
                    index)
                directDisposition
                (invocationDependencies
                 |> Seq.map (fun pair -> pair.Key, pair.Value)
                 |> Map.ofSeq)
                dispositionOwnerTypes
                initialSummaries
                analyses

        analyses, summaries

    let validatePatternCalls (state: EffectState) (errors: ResizeArray<Diagnostic>) patternCallChecks =
        for (target: FunctionId), (problem: Diagnostic) in patternCallChecks do
            let interfaceSafe =
                state.Cleanup.Interfaces
                |> Seq.collect _.Methods
                |> Seq.exists (fun method' -> method'.FunctionId = target && method'.NoPanic)

            if
                not interfaceSafe
                && not (bodyExitSafe state true false Set.empty target)
                && not (
                    errors
                    |> Seq.exists (fun (known: Diagnostic) ->
                        known.Id = problem.Id
                        && known.FileId = problem.FileId
                        && (known.Range |> Option.map _.Start) = (problem.Range |> Option.map _.Start)
                        && known.Message = problem.Message)
                )
            then
                errors.Add problem

    // Generative callback carriers may discharge or invoke, but cannot be returned
    // or transferred through typed failure. Check the published function contracts
    // before execution publication, preserving the original first match.
    let validateGenerativeDispositions
        (tree: Buk.SourceSyntax.SyntaxTree)
        (errors: ResizeArray<Diagnostic>)
        (generativeFacts: TypeDefinitions.GenerativeFacts)
        (effectFinalizedFunctionTemplates: SemanticFunctionTemplate list)
        =
        for template in effectFinalizedFunctionTemplates do
            template.GenerativeParameter
            |> Option.iter (fun marker ->
                let invalidCarrierDisposition =
                    template.Function.Parameters
                    |> List.tryFindIndex (fun parameter ->
                        TypeDefinitions.containsGenerativeType generativeFacts marker parameter.Type)
                    |> Option.bind (fun index ->
                        template.Function.TakeFailureDispositions |> List.tryFind (fst >> (=) index))
                    |> Option.exists (fun (_, dispositions) ->
                        dispositions
                        |> List.exists (function
                            | Discharged _
                            | EnvironmentDischarged _
                            | Committed _
                            | Invoked _ -> false
                            | Returned
                            | Transferred _ -> true))

                if invalidCarrierDisposition then
                    errors.Add(
                        diagnostic
                            "SEM309"
                            tree
                            template.Function.Origin
                            "generative callback ownership cannot escape on typed failure"
                    ))
