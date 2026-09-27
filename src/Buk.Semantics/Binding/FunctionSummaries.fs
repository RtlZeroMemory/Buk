// What this file is:
// FunctionSummaries owns completed-body dependency, cleanup, exit and effect summaries.
// What it does:
// Collects summary call dependencies, canonicalizes application identities and
// builds ordered reverse dependencies; reads imported effect/exit contracts.
// Evaluates recursive safety and effect facts with root-result caches and ordered worklists.
// Checks their ceilings and publishes effect, Take-disposition and access contracts.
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
                | Some(BoundPropagate(BoundFailureFrom target)) ->
                    calls.Add target |> ignore
                    conversions.Add(target, expression.Origin)
                | _ -> ()

                match expression.Kind with
                | BoundCall(target, _, _, arguments) ->
                    calls.Add target |> ignore
                    pushExpressions arguments
                | BoundInterfaceCall(_, _, _, _, _, arguments, _)
                | BoundBoxCreate(_, _, arguments)
                | BoundAtomicOperation(_, _, arguments)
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
                    | BoundFail _ -> false
                    | BoundInterfaceCall(_, _, _, failure, _, arguments, _) -> many arguments && failure.IsNone
                    | BoundAtomicOperation(_, _, arguments)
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

                let rec statementSafe (statement: BoundStatement) =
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
                    match BoundOperation.expressionEffect kind with
                    | Some effect ->
                        (not requireNoPanic || not (PrimitiveEffect.mayPanic effect))
                        && (not requireNoTrap || not (PrimitiveEffect.mayTrap effect))
                    | None -> true

                let rec expressionSafe (expression: BoundExpression) =
                    let many values = values |> List.forall expressionSafe

                    match expression.Kind with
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

                let rec statementSafe =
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

                let rec statementFacts =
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
                    | BoundAtomicOperation(_, _, arguments) -> many arguments && not requirePure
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

                let rec statementSafe =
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

    // Normalize exposed field paths at the same completed-definition boundary used
    // by binding. Opaque storage stops a path; parameter authority caps inferred
    // access. Report each declared-ceiling failure as its function is finalized.
    let prepareAccess
        (tree: Buk.SourceSyntax.SyntaxTree)
        (errors: ResizeArray<Diagnostic>)
        (definitionsById: Map<TypeId, SemanticTypeDefinition>)
        (undeterminedType: TypeId -> bool)
        =
        let fieldNames: Map<FieldId, string> =
            definitionsById
            |> Map.values
            |> Seq.collect (fun (definition: SemanticTypeDefinition) ->
                definition.Fields @ (definition.Cases |> List.collect _.Fields))
            |> Seq.map (fun (field: SemanticField) -> field.FieldId, field.Name)
            |> Map.ofSeq

        let exclusiveView typeId =
            Map.tryFind typeId definitionsById
            |> Option.exists SemanticBorrowTypes.writeToken

        // A Look pass of a value lends write authority when its type is a directly held
        // write token (OD2b), or may be one: a generic body is summarized once, before
        // substitution, so a type parameter or an associated type is read as a token.
        // Each instance's summary reads the substituted types (AccessSummary.instantiate).
        let lendsWrite typeId =
            exclusiveView typeId || undeterminedType typeId

        let inferAccessSummary (function': BoundFunction) =
            let offset = if function'.HasReceiver then 1 else 0

            let roots =
                function'.Parameters
                |> List.indexed
                |> List.map (fun (index, parameter) ->
                    parameter.LocalId,
                    { Root =
                        if function'.HasReceiver && index = 0 then
                            ReceiverRoot
                        else
                            ParameterRoot(index - offset)
                      Path = [] })
                |> Map.ofList

            let rec place (expression: BoundExpression) =
                match expression.Kind with
                | BoundLocal local -> Map.tryFind local roots
                | BoundField(parent, field) ->
                    Option.map2
                        (fun parent name ->
                            { parent with
                                Path = parent.Path @ [ name ] })
                        (place parent)
                        (Map.tryFind field fieldNames)
                // An element access is summarized as its whole array: summary paths
                // name fields only, and dropping the access would let a caller keep a
                // loan across a write the callee performs. A view read names the place
                // of the view it reads through.
                | BoundBinary(parent, BoundFixedArrayIndex, _)
                | BoundUnary(BoundViewRead, parent)
                | BoundPass(_, _, _, _, parent)
                | BoundTransfer(_, _, parent) -> place parent
                // Not rooted at a parameter: the callers of `place` walk the operands.
                | _ -> None

            let accesses = ResizeArray<BoundaryAccess>()

            let normalize target =
                let rootType =
                    match target.Root with
                    | ReceiverRoot when function'.HasReceiver ->
                        function'.Parameters |> List.tryHead |> Option.map _.Type
                    | ParameterRoot index when index >= 0 ->
                        function'.Parameters |> List.tryItem (index + offset) |> Option.map _.Type
                    | _ -> None

                let rec visiblePath typeId accepted remaining =
                    match remaining, Map.tryFind typeId definitionsById with
                    | [], _ -> accepted
                    | _, Some { Kind = OpaqueType _ } -> accepted
                    | name :: rest, Some definition ->
                        definition.Fields
                        |> List.tryFind (fun field -> field.Name = name)
                        |> Option.map (fun field -> visiblePath field.Type (accepted @ [ name ]) rest)
                        |> Option.defaultValue accepted
                    | _ -> accepted

                { target with
                    Path =
                        rootType
                        |> Option.map (fun typeId -> visiblePath typeId [] target.Path)
                        |> Option.defaultValue target.Path }

            function'.Parameters
            |> List.indexed
            |> List.iter (fun (index, parameter) ->
                if parameter.Mode = Take then
                    accesses.Add
                        { AccessKind = AccessTake
                          Target =
                            normalize
                                { Root =
                                    if function'.HasReceiver && index = 0 then
                                        ReceiverRoot
                                    else
                                        ParameterRoot(index - offset)
                                  Path = [] } })

            // A Look parameter is only read, except a directly held write token (MutView,
            // MutableSpan, or a type that may be one, `lendsWrite`): it lends exclusive
            // authority over its referent (OD2b), so a
            // write through it is a Change of the token's place, which a caller applies
            // to the token it passes. It cannot be replaced or consumed, so a Take or an
            // invalidation through it is a Change too. A token reached through a Look
            // container is rooted at that container and stays a read (shared downgrade).
            let add kind expression =
                place expression
                |> Option.iter (fun target ->
                    let parameter =
                        match target.Root with
                        | ReceiverRoot when function'.HasReceiver -> function'.Parameters |> List.tryHead
                        | ParameterRoot index when index >= 0 -> function'.Parameters |> List.tryItem (index + offset)
                        | _ -> None

                    let kind =
                        match
                            parameter
                            |> Option.map (fun parameter -> parameter.Mode, lendsWrite parameter.Type),
                            kind
                        with
                        | Some(Look, true), (AccessChange | AccessTake | AccessInvalidate) -> AccessChange
                        | Some(Look, _), _ -> AccessLook
                        | Some(Change, _), (AccessTake | AccessInvalidate) -> AccessChange
                        | _ -> kind

                    accesses.Add
                        { AccessKind = kind
                          Target = normalize target })

            let addCallableAccesses (callable: BoundExpression) arguments =
                match Map.tryFind callable.Type definitionsById with
                | Some { Kind = CallableType contract } ->
                    contract.AccessSummary
                    |> AccessSummary.accesses
                    |> List.iter (fun access ->
                        match access.Target.Root with
                        | ParameterRoot index when index >= 0 ->
                            arguments
                            |> List.tryItem index
                            |> Option.bind place
                            |> Option.iter (fun target ->
                                let target =
                                    { target with
                                        Path = target.Path @ access.Target.Path }

                                accesses.Add
                                    { AccessKind = access.AccessKind
                                      Target = normalize target })
                        | _ -> ())
                | _ -> ()

            // A mutating operator or the creation of an exclusive borrow changes its
            // receiver place: the callee may write it, so a caller's loan of the place
            // conflicts.
            let rec expression (value: BoundExpression) =
                match BoundFlow.changedReceiver exclusiveView value with
                | Some receiver ->
                    add AccessChange receiver
                    BoundFlow.expressionChildren value |> List.iter expression
                | None -> operands value

            and operands (value: BoundExpression) =
                let many values = values |> List.iter expression

                match value.Kind with
                | BoundLocal _
                | BoundField _ -> passed AccessLook value
                | BoundTransfer(true, _, nested) -> passed AccessTake nested
                | BoundTransfer(false, _, nested) -> expression nested
                // A write token (or a value that may be one) passed by Look lends
                // exclusive authority over its referent (OD2b): the callee may write it, a
                // Change of the passed place.
                | BoundPass(_, mode, _, _, nested) ->
                    passed
                        (match mode with
                         | Look when lendsWrite nested.Type -> AccessChange
                         | Look -> AccessLook
                         | Change -> AccessChange
                         | Take -> AccessTake)
                        nested
                | BoundCall(_, _, _, values)
                | BoundInterfaceCall(_, _, _, _, _, values, _)
                | BoundAtomicOperation(_, _, values)
                | BoundIntegerNamed(_, values)
                | BoundBoxCreate(_, _, values)
                | BoundSumCase(_, _, values)
                | BoundFixedArray values -> many values
                | BoundCallableCall(callable, _, _, values) ->
                    expression callable
                    many values
                    addCallableAccesses callable values
                | BoundClosedThunk(_, captures, _, _) -> captures |> List.iter (snd >> expression)
                | BoundBinary(left, _, right)
                | BoundCatch(left, _, right, _) -> many [ left; right ]
                | BoundStructuredCallbackScope(_, values) -> many values
                | BoundOpaquePack(_, nested)
                | BoundErasedPack(_, _, nested)
                | BoundUnary(_, nested)
                | BoundIs(nested, _, _, _, _)
                | BoundFail(_, nested, _, _)
                | BoundAttempt(nested, _, _, _, _)
                | BoundTryResult(nested, _, _, _, _, _, _, _)
                | BoundAwait(_, nested) -> expression nested
                | BoundProduct(_, fields) -> fields |> List.iter (snd >> expression)
                | BoundFixedArrayRepeat(nested, _) -> expression nested
                | BoundMatch(subject, _, arms, _) ->
                    expression subject

                    arms
                    |> List.iter (fun arm ->
                        arm.Condition |> Option.iter expression
                        expression arm.Value)
                // Any other form: its operands, so no nested access is dropped.
                | _ -> BoundFlow.expressionChildren value |> List.iter expression

            // A place used with `kind` (read, passed or transferred): the access to its
            // parameter place, and every access its evaluation performs. An operand that
            // is not a parameter place (a call result, an element view) is walked, so a
            // pass nested inside it is summarized (H-06).
            and passed kind (operand: BoundExpression) =
                add kind operand
                placeOperands operand

            // The evaluated parts of a place: its indices and a computed root. A nested
            // `change` in an index is a change the callee performs.
            and placeOperands (target: BoundExpression) =
                match target.Kind with
                | BoundLocal _ -> ()
                | BoundField(parent, _) -> placeOperands parent
                | BoundBinary(parent, BoundFixedArrayIndex, index) ->
                    placeOperands parent
                    expression index
                | _ -> expression target

            let rec statement =
                function
                | BoundLocalDeclaration(_, _, value, _)
                | BoundExpressionStatement(value, _)
                | BoundReturn(_, value, _)
                | BoundUse(_, _, _, value, _) -> expression value
                | BoundAssignment(local, value, _) ->
                    Map.tryFind local roots
                    |> Option.iter (fun target ->
                        accesses.Add
                            { AccessKind = AccessChange
                              Target = normalize target })

                    expression value
                | BoundFieldAssignment(target, value, _) ->
                    add AccessChange target
                    placeOperands target
                    expression value
                | BoundIf(condition, yes, no, _) ->
                    expression condition
                    (yes @ no) |> List.iter statement
                | BoundWhile(condition, body, _) ->
                    expression condition
                    body |> List.iter statement
                | BoundLoop(body, _)
                | BoundAwaitFor(body, _)
                | BoundBlock(body, _) -> body |> List.iter statement
                | BoundDefer(_, _, captures, _) ->
                    captures
                    |> List.iter (fun (local, mode, _, _) ->
                        Map.tryFind local roots
                        |> Option.iter (fun target ->
                            accesses.Add
                                { AccessKind =
                                    match mode with
                                    | Look -> AccessLook
                                    | Change -> AccessChange
                                    | Take -> AccessTake
                                  Target = normalize target }))
                | BoundBreak _
                | BoundContinue _ -> ()

            function'.Body.Statements |> List.iter statement
            let inferred = accesses |> Seq.toList |> AccessSummary.create

            if
                function'.AccessSummary <> AccessSummary.independent
                && not (AccessSummary.refines function'.AccessSummary inferred)
            then
                errors.Add(
                    diagnostic
                        "SEM201"
                        tree
                        function'.Origin
                        $"declared access summary for '{function'.Name}' does not cover its body"
                )

            { function' with
                AccessSummary =
                    if function'.AccessSummary = AccessSummary.independent then
                        inferred
                    else
                        function'.AccessSummary }

        inferAccessSummary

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
            | Some header when
                (header.NoPanic
                 && not (bodyExitSafe state true false Set.empty function'.FunctionId))
                || (header.NoTrap
                    && not (bodyExitSafe state false true Set.empty function'.FunctionId))
                ->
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
        |> Seq.iter (fun cleanup ->
            errors.Add(
                diagnostic
                    "SEM168"
                    tree
                    cleanup.Origin
                    "@cleanup must be transitively noalloc, no_panic, no_trap, and infallible"
            ))

        for conformance in semanticConformances do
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
                    errors.Add(
                        diagnostic
                            "SEM191"
                            tree
                            state.Cleanup.Functions[target].Origin
                            "interface implementation exceeds its pure/noalloc effect ceiling"
                    )
                | _ -> ()

        allBoundFunctions
        |> Seq.collect (fun function' -> function'.Body.Statements |> List.collect BoundFlow.statementDeferredTargets)
        |> Seq.distinct
        // A defer action is a cleanup action: the same predicate as `@cleanup`, whose effect
        // and exit parts read a callable call's declared `noalloc no_panic no_trap` contract.
        |> Seq.filter (fun target -> not (cleanupActionSafe state Set.empty target))
        |> Seq.iter (fun target ->
            let thunk = state.Cleanup.Functions[target]

            errors.Add(
                diagnostic
                    "SEM168"
                    tree
                    thunk.Origin
                    "defer action must be transitively noalloc, no_panic, no_trap, and infallible"
            ))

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

    // `bounds` is the constraint scope's proven Copy bound (GC4), never an assumed empty one.
    let private dispositionCopyUnder builtins definitionsById fixedArrays bounds typeId =
        OwnershipObligations.isDispositionCopy
            bounds
            (OwnershipObligations.isCopyScalar builtins)
            (TypeDefinitions.dispositionCopyShape definitionsById fixedArrays)
            typeId

    // Take-failure disposition rows are published per template and re-derived with no
    // bound by MIR's summary verifier and the projection verifier, so a Copy-bounded
    // parameter keeps its row here too (conservative: a row for a Copy value is inert).
    let private summaryCopyBounds: CopyBounds<TypeId> = CopyBounds.concrete

    // Publication consumes solved Take facts. Declaration-dependent target matching
    // remains upstream; these maps never initiate a new conformance demand.
    type PublicationInputs =
        { Effects: EffectState
          Tree: Buk.SourceSyntax.SyntaxTree
          Errors: ResizeArray<Diagnostic>
          Builtins: BuiltinTypes
          Definitions: Map<TypeId, SemanticTypeDefinition>
          Arrays: seq<SemanticFixedArray>
          Ceilings: Map<FunctionId, FunctionHeader>
          Analyses: Map<FunctionId * int, Set<TakeFailureDisposition> * Set<FunctionId * int>>
          Summaries: Map<FunctionId * int, Set<TakeFailureDisposition>> }

    let requiredParameters builtins definitionsById fixedArrays (function': BoundFunction) =
        let bounds = summaryCopyBounds

        function'.Parameters
        |> List.mapi (fun index parameter -> index, parameter)
        |> List.filter (fun (_, parameter) ->
            function'.FailureType.IsSome
            && parameter.Mode = Take
            && not (dispositionCopyUnder builtins definitionsById fixedArrays bounds parameter.Type))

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
            requiredParameters inputs.Builtins inputs.Definitions inputs.Arrays function'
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
        let dispositionRows
            (functionId: FunctionId)
            (parameterModes: PassingMode list)
            (parameterTypes: TypeId list)
            (failureType: TypeId option)
            =
            if failureType.IsSome then
                List.zip parameterModes parameterTypes
                |> List.indexed
                |> List.choose (fun (index, (mode, typeId)) ->
                    if
                        mode = Take
                        && not (
                            dispositionCopyUnder
                                inputs.Builtins
                                inputs.Definitions
                                inputs.Arrays
                                summaryCopyBounds
                                typeId
                        )
                    then
                        Map.tryFind (functionId, index) inputs.Summaries
                        |> Option.map (Set.toList >> fun values -> index, values)
                    else
                        None)
            else
                []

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
                                (method'.FailureType.IsSome
                                 && List.zip method'.ParameterModes method'.ParameterTypes
                                    |> List.exists (fun (mode, typeId) ->
                                        mode = Take
                                        && not (
                                            dispositionCopyUnder
                                                inputs.Builtins
                                                inputs.Definitions
                                                inputs.Arrays
                                                summaryCopyBounds
                                                typeId
                                        )))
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

            let rec analyzeExpression inFailurePayload (value: BoundExpression) =
                let many values =
                    values
                    |> List.map (analyzeExpression inFailurePayload)
                    |> List.fold
                        (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                            Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                        (Set.empty, Set.empty)

                let call target values =
                    let mutable nested = many values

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
                | BoundTransfer(true, _, { Kind = BoundLocal local }) when local = parameter.LocalId ->
                    if inFailurePayload then
                        Set.singleton Returned, Set.empty
                    else
                        Set.empty, Set.empty
                | BoundCall(target, _, _, values) -> call target values
                | BoundCallableCall(callable, _, _, values) ->
                    let dispositions, dependencies = many (callable :: values)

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
                    interfaceTarget subject interfaceId interfaceArguments slot
                    |> Option.map (fun target -> call target values)
                    |> Option.toList
                    |> List.fold
                        (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                            Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                        (many values)
                | BoundBoxCreate(_, _, values) ->
                    let dispositions, dependencies = many values

                    values
                    |> List.choose directTakenLocal
                    |> List.filter (snd >> (=) parameter.LocalId)
                    |> List.fold
                        (fun (dispositions, dependencies) _ -> Set.add Returned dispositions, dependencies)
                        (dispositions, dependencies)
                | BoundStructuredCallbackScope(_, values) ->
                    let dispositions, dependencies = many values

                    values
                    |> List.indexed
                    |> List.choose (fun (index, value) ->
                        match value.Kind with
                        | BoundPass(_, Take, true, _, { Kind = BoundLocal local })
                        | BoundTransfer(true, _, { Kind = BoundLocal local }) -> Some(index, local)
                        | _ -> None)
                    |> List.filter (snd >> (=) parameter.LocalId)
                    |> List.fold
                        (fun (dispositions, dependencies) (index, _) ->
                            match index with
                            | 1 -> Set.add (EnvironmentDischarged parameter.Type) dispositions, dependencies
                            | _ -> dispositions, dependencies)
                        (dispositions, dependencies)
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

            let rec statement =
                function
                | BoundLocalDeclaration(_, _, value, _)
                | BoundAssignment(_, value, _)
                | BoundExpressionStatement(value, _)
                | BoundReturn(_, value, _) -> analyzeExpression false value
                | BoundFieldAssignment(target, value, _) ->
                    let firstDispositions, firstDependencies = analyzeExpression false target
                    let secondDispositions, secondDependencies = analyzeExpression false value

                    Set.union firstDispositions secondDispositions, Set.union firstDependencies secondDependencies
                | BoundIf(condition, yes, no, _) ->
                    sequence (BoundExpressionStatement(condition, condition.Origin) :: yes @ no)
                | BoundWhile(condition, body, _) ->
                    sequence (BoundExpressionStatement(condition, condition.Origin) :: body)
                | BoundLoop(body, _)
                | BoundAwaitFor(body, _)
                | BoundBlock(body, _) -> sequence body
                | BoundUse(_, _, target, value, _) ->
                    let dispositions, dependencies = analyzeExpression false value

                    match value.Kind with
                    | BoundLocal local
                    | BoundTransfer(true, _, { Kind = BoundLocal local }) when local = parameter.LocalId ->
                        let disposition =
                            match target with
                            | StaticCleanupTarget target -> Discharged target
                            | CallableEnvironmentCleanupTarget typeId -> EnvironmentDischarged typeId

                        Set.add disposition dispositions, dependencies
                    | _ ->
                        match value.Kind with
                        | BoundUnary(BoundOwnedArrayFromList,
                                     { Kind = BoundPass(_, Take, true, _, { Kind = BoundLocal local }) }) when
                            local = parameter.LocalId
                            ->
                            Set.add (Transferred value.Type) dispositions, dependencies
                        | _ -> dispositions, dependencies
                | BoundDefer(_, target, captures, _) when
                    captures
                    |> List.exists (fun (local, mode, _, _) -> local = parameter.LocalId && mode = Take)
                    ->
                    (directDisposition target |> Option.toList |> Set.ofList), Set.empty
                | _ -> Set.empty, Set.empty

            and sequence statements =
                statements
                |> List.map statement
                |> List.fold
                    (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                        Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                    (Set.empty, Set.empty)

            sequence function'.Body.Statements

        let requiredParameters =
            requiredParameters declarationState.Builtins definitionsById fixedArrays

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
    // before access and execution publication, preserving the original first match.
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
