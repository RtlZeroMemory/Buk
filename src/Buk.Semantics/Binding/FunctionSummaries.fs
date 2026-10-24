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
    let internal dispositionCopyUnder builtins definitionsById fixedArrays bounds typeId =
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
          Summaries: Map<FunctionId * int, Set<TakeFailureDisposition>>
          Retentions: Map<FunctionId * int, TakeRetention> }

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
                            $"fallible Take owner '{parameter.Name}' has no verified Returned, Transferred, Discharged, Committed, or Reclaimed disposition"
                    )

                index, values |> Set.toList)

        { function' with
            Pure = function'.Pure || effectSafe inputs.Effects true Set.empty function'.FunctionId
            NoAlloc =
                function'.NoAlloc
                || effectSafe inputs.Effects false Set.empty function'.FunctionId
            NonBlocking = publishedBlocking = BlockingPolicy.NonBlocking
            Infallible = infallible inputs.Effects.Cleanup Set.empty function'.FunctionId
            NoPanic = bodyExitSafe inputs.Effects true false Set.empty function'.FunctionId
            NoTrap = bodyExitSafe inputs.Effects false true Set.empty function'.FunctionId
            Effects = publishedEffects
            Blocking = publishedBlocking
            TakeFailureDispositions = dispositions
            TakeRetentions =
                function'.Parameters
                |> List.indexed
                |> List.choose (fun (position, _) ->
                    Map.tryFind (function'.FunctionId, position) inputs.Retentions
                    |> Option.map (fun summary -> position, summary)) }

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

    // Where a moved Take owner's value goes (analyzeTake): kept, carried by a propagated
    // failure, or surviving the caller's failure edges (returned on success, or inserted into a
    // container the caller reaches through a parameter).
    type private OwnerSite =
        | StoredSite
        | PayloadSite
        | ReturnedSite

    // One Take parameter's flow through its body: the dispositions its recognised sites give, the
    // callee dispositions it depends on, and whether a move reached no recognised site (Incomplete).
    type private OwnerFlow =
        { Dispositions: Set<TakeFailureDisposition>
          Dependencies: Set<FunctionId * int>
          Invocations: Set<(FunctionId * int) * (FunctionId * int)>
          Incomplete: bool }

    // What an expression does with the values inside it, for the owner-flow walk: the one total
    // classification of bound expression forms (BA3), so the walk itself names no IR form.
    type internal OwnerStep =
        // A move of a local (`take x`, a transfer); `Some index` for a retiring `take x` argument.
        | MovedLocal of LocalId * int option
        // A local read as a value.
        | BareLocal of LocalId
        // An operand only lent or read in place.
        | Lent of BoundExpression
        // An operand passed by `change`: lent for the call, and a place the callee may keep a taken
        // argument in (BA8 retention), so a `take owner` beside it may stay in the caller's storage.
        | Changed of BoundExpression
        // A field read of its operand; `take` of a field of a local moves its single-field owner
        // (SEM124), so the taken field is a move of that local.
        | Projected of BoundExpression
        // Operands whose values become part of this value.
        | Carried of BoundExpression list
        // A `take`/transfer of a value that is no local (a call result, an aggregate); `Some index`
        // for a `take` argument at that position (BORROW-CLOSEOUT-002 C6 B1 carriers).
        | Handed of int option * BoundExpression
        // An aggregate literal's field values (a carrier when one holds the owner, C6 B1).
        | Aggregate of BoundExpression list
        // Operands consumed as temporaries of this expression.
        | Operands of BoundExpression list
        | Matched of subject: BoundExpression * conditions: BoundExpression list * values: BoundExpression list
        | ValueBlock of BoundStatement list * BoundExpression
        | Failed of payload: BoundExpression * propagates: bool
        | TriedResult of BoundExpression * propagates: bool
        | Called of FunctionId * BoundExpression list
        | InterfaceCalled of TypeId * InterfaceId * FunctionId * TypeId list * BoundExpression list
        | CallableCalled of BoundExpression * BoundExpression list
        | TakenThunk of argument: int * thunk: FunctionId * captures: BoundExpression list
        // A closure literal and its capture values.
        | Closure of FunctionId * BoundExpression list
        // A storage owner unwrapped into its payload (`OwnedArray.FromList`, `Box.IntoInner`).
        | Unwrapped of BoundExpression
        | BoxCreated of BoundExpression list
        | Inserted of
            receiver: BoundExpression *
            added: BoundExpression *
            operands: BoundExpression list *
            propagates: bool
        | CallbackScope of BoundExpression list
        | Leaf

    let private propagates =
        function
        | BoundPropagate _ -> true
        | BoundCapture -> false

    let rec internal ownerStep (value: BoundExpression) =
        match value.Kind with
        | BoundLocal local -> BareLocal local
        | BoundPass(index, Take, retires, _, nested) -> takenStep (Some index) retires nested
        | BoundTransfer(_, _, nested) -> takenStep None false nested
        | BoundPass(_, Change, _, _, nested) -> Changed nested
        | BoundField(nested, _) -> Projected nested
        | BoundPass(_, Look, _, _, nested)
        | BoundIs(nested, _, _, _, _) -> Lent nested
        | BoundUnary(operator, nested) ->
            if operator = BoundOwnedArrayFromList || operator = BoundBoxIntoInner then
                Unwrapped nested
            else
                Carried [ nested ]
        | BoundOpaquePack(_, nested)
        | BoundErasedPack(_, _, nested)
        | BoundFixedArrayRepeat(nested, _)
        | BoundAttempt(nested, _, _, _, _)
        | BoundAwait(_, nested) -> Carried [ nested ]
        | BoundClosedThunk(thunk, captures, _, _) -> Closure(thunk, List.map snd captures)
        | BoundProduct(_, fields) -> Aggregate(List.map snd fields)
        | BoundSumCase(_, _, values)
        | BoundFixedArray values -> Carried values
        | BoundCatch(nested, _, handler, _) -> Carried [ nested; handler ]
        | BoundMatch(subject, _, arms, _) -> Matched(subject, arms |> List.choose _.Condition, arms |> List.map _.Value)
        | BoundBlockValue(statements, tail) -> ValueBlock(statements, tail)
        | BoundFail(_, nested, _, failure) -> Failed(nested, propagates failure)
        | BoundTryResult(nested, _, _, _, _, _, _, failure) -> TriedResult(nested, propagates failure)
        | BoundCall(target, _, _, values) -> Called(target, values)
        | BoundInterfaceCall(subject, interfaceId, slot, _, _, values, interfaceArguments) ->
            InterfaceCalled(subject, interfaceId, slot, interfaceArguments, values)
        | BoundCallableCall(callable, _, _, values) -> CallableCalled(callable, values)
        | BoundBoxCreate(_, _, values) -> BoxCreated values
        | BoundListAdd(_, receiver, added, _, _, _, failure) -> Inserted(receiver, added, [], propagates failure)
        | BoundSmallListSet(receiver, position, added, _, _, _, failure) ->
            Inserted(receiver, added, [ position ], propagates failure)
        | BoundStructuredCallbackScope(_, values) -> CallbackScope values
        | BoundBinary(left, operator, right) ->
            // A capacity-checked insertion (`list.AddReserved(value)`, read through the primitive
            // effect table) has no failure edge of its own.
            if BoundOperation.binaryEffect operator = PrimitiveEffect.CheckedCapacity then
                Inserted(left, right, [], false)
            else
                Operands [ left; right ]
        | BoundListReserve(receiver, count, _) -> Operands [ receiver; count ]
        | BoundMutableSpanGetDisjointMutChecked(receiver, positions, _, _, _, _) -> Operands [ receiver; positions ]
        | BoundAtomicOperation(_, _, values)
        | BoundIntegerNamed(_, values)
        | BoundFloatOperation(_, values) -> Operands values
        | BoundConstantParameter _
        | BoundAssociatedConstant _
        | BoundInt32Constant _
        | BoundFloatConstant _
        | BoundInt64Constant _
        | BoundUnsignedConstant _
        | BoundStringConstant _
        | BoundBooleanConstant _
        | BoundUnitConstant
        | BoundFunctionAddress _
        | BoundInterfaceMethodAddress _
        | BoundScratchAllocator _
        | BoundPanic
        | BoundTrap -> Leaf

    // The local a field chain reads from, if it is one.
    and internal projectedRoot value =
        match ownerStep value with
        | BareLocal local -> Some local
        | Projected nested -> projectedRoot nested
        | _ -> None

    // A `take`/transfer of a local is a move, as is a retiring `take` of a field of a local (its
    // single-field owner moves); of a closure literal, a taken thunk argument.
    and internal takenStep index retires nested =
        match ownerStep nested with
        | BareLocal local -> MovedLocal(local, (if retires then index else None))
        | Projected owner when retires ->
            match projectedRoot owner with
            | Some local -> MovedLocal(local, index)
            | None -> Handed(index, nested)
        | Closure(thunk, captures) when index.IsSome -> TakenThunk(index.Value, thunk, captures)
        | _ -> Handed(index, nested)


    // The recognised-site facts the owner-flow walk reads from its caller: a callee's direct
    // disposition, whether it may hand a Take argument back, and an interface call's exact target.
    type private OwnerSites =
        { Direct: FunctionId -> TakeFailureDisposition option
          // Whether a callee may hand back the Take argument at a position in its result: its Take
          // retention summary (C6 B2, CLOSEOUT-C6-RETENTION1), or, without one, whether its result
          // can hold storage. A failure payload is no hand-back: its flow is the callee's
          // TakeFailureDispositions dependency.
          HandsBack: FunctionId -> int -> bool
          // The argument positions a callee may keep the Take argument at a position in (its summary's
          // RetainedIn); None without a summary, when every argument may receive it.
          RetainedIn: FunctionId -> int -> Set<int> option
          // Whether a value of a type is disposition-Copy, so it cannot hold an owner.
          Copy: TypeId -> bool
          // Whether a value of a type can carry write authority into storage it does not own.
          WriteAuthority: TypeId -> bool
          InterfaceTarget: TypeId -> InterfaceId -> TypeId list -> FunctionId -> FunctionId option }

    // One walk of one Take parameter (analyzeTake, FALLIBLE-JOIN-DISPOSITION-001): each move of the
    // owner either reaches a recognised disposition site or marks the path incomplete.
    type private OwnerWalk =
        { Sites: OwnerSites
          Owner: LocalId
          OwnerType: TypeId
          Parameters: Set<LocalId>
          // Locals whose write authority reaches only parameter storage (parameterViewLocals,
          // CO-R125): the parameters and the immutable locals derived from them.
          ParameterViews: Set<LocalId>
          // Named-local carriers live on the walk's current path (BORROW-CLOSEOUT-002 C6 B1).
          mutable Carriers: Set<LocalId>
          // Dispositions reached on the current path that no later failure edge has confirmed yet:
          // only a disposition a failure edge follows is published (CO-R76).
          mutable Pending: OwnerFlow
          // Pending dispositions of paths that returned (kept so a body with no failure edge at
          // all still publishes where the owner ends).
          mutable Exited: OwnerFlow
          mutable Edges: int
          mutable Flow: OwnerFlow }

    let private emptyFlow: OwnerFlow =
        { Dispositions = Set.empty
          Dependencies = Set.empty
          Invocations = Set.empty
          Incomplete = false }

    let private unionFlows left right : OwnerFlow =
        { Dispositions = Set.union left.Dispositions right.Dispositions
          Dependencies = Set.union left.Dependencies right.Dependencies
          Invocations = Set.union left.Invocations right.Invocations
          Incomplete = left.Incomplete || right.Incomplete }

    let private dispose (walk: OwnerWalk) disposition =
        walk.Pending <-
            { walk.Pending with
                Dispositions = Set.add disposition walk.Pending.Dispositions }

    // A failure edge confirms the dispositions reached on this path before it (CO-R76): those
    // are the owner's dispositions at that edge. A disposition on a path that returns (or ends)
    // before any edge is never confirmed and is not published.
    let private confirm (walk: OwnerWalk) =
        walk.Flow <- unionFlows walk.Flow walk.Pending
        walk.Pending <- emptyFlow

    let private place (walk: OwnerWalk) site =
        match site with
        | PayloadSite -> dispose walk Returned
        | ReturnedSite -> ()
        | StoredSite -> walk.Flow <- { walk.Flow with Incomplete = true }

    // A named-local carrier (BORROW-CLOSEOUT-002 C6 B1): an immutable local initialized from the owner
    // or from a value carrying it (an aggregate holding it as a field, a hands-back call), with no
    // failure point in that initializer. The carrier is the owner's one holder until a recognised
    // site consumes it; a failure edge while it is live, a `change` of it or a store into it makes
    // the path incomplete, because the compiler's reclaim of a local is no disposition.
    let private isOwner (walk: OwnerWalk) local =
        local = walk.Owner || walk.Carriers.Contains local

    let private moved (walk: OwnerWalk) value =
        match ownerStep value with
        | MovedLocal(local, _)
        | BareLocal local -> isOwner walk local
        | _ -> false

    let rec private carrierRooted (walk: OwnerWalk) value =
        match ownerStep value with
        | BareLocal local
        | MovedLocal(local, _) -> walk.Carriers.Contains local
        | Lent nested
        | Changed nested
        | Projected nested -> carrierRooted walk nested
        | _ -> false

    // A recognised site consumed this carrier: it is no longer live on this path.
    let private retire (walk: OwnerWalk) value =
        match ownerStep value with
        | MovedLocal(local, _)
        | BareLocal local when walk.Carriers.Contains local -> walk.Carriers <- Set.remove local walk.Carriers
        | _ -> ()

    // A failure edge here while a carrier is live: that path publishes nothing. The edge also
    // confirms the dispositions this path has reached so far (CO-R76).
    let private failureEdge (walk: OwnerWalk) =
        walk.Edges <- walk.Edges + 1

        if not walk.Carriers.IsEmpty then
            walk.Flow <- { walk.Flow with Incomplete = true }

        confirm walk

    // Whether evaluating this node itself may leave by a propagated failure (or a cancellation at
    // an await), after its operands.
    let private failsHere (value: BoundExpression) =
        match value.Kind with
        | BoundCall(_, _, failure, _)
        | BoundCallableCall(_, _, failure, _)
        | BoundInterfaceCall(_, _, _, _, failure, _, _) -> failure |> Option.exists propagates
        | BoundBoxCreate(_, failure, _)
        | BoundListReserve(_, _, failure)
        | BoundListAdd(_, _, _, _, _, _, failure)
        | BoundSmallListSet(_, _, _, _, _, _, failure)
        | BoundMutableSpanGetDisjointMutChecked(_, _, _, _, _, failure)
        | BoundFail(_, _, _, failure)
        | BoundTryResult(_, _, _, _, _, _, _, failure) -> propagates failure
        | BoundAwait _ -> true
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
        | BoundClosedThunk _
        | BoundOpaquePack _
        | BoundErasedPack _
        | BoundUnary _
        | BoundBinary _
        | BoundAtomicOperation _
        | BoundStructuredCallbackScope _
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
        | BoundCatch _
        | BoundAttempt _
        | BoundScratchAllocator _
        | BoundPanic
        | BoundTrap -> false

    // Whether a value may leave by a failure anywhere inside it; a block or a match counts as one.
    let rec private hasFailurePoint (value: BoundExpression) =
        failsHere value
        || match ownerStep value with
           | MovedLocal _
           | BareLocal _
           | Leaf -> false
           | Lent nested
           | Changed nested
           | Projected nested
           | Unwrapped nested
           | Failed(nested, _)
           | TriedResult(nested, _) -> hasFailurePoint nested
           | Handed(_, nested) -> hasFailurePoint nested
           | Carried values
           | Aggregate values
           | Operands values
           | Closure(_, values)
           | TakenThunk(_, _, values)
           | BoxCreated values
           | CallbackScope values
           | Called(_, values)
           | InterfaceCalled(_, _, _, _, values) -> List.exists hasFailurePoint values
           | CallableCalled(callable, values) -> List.exists hasFailurePoint (callable :: values)
           | Inserted(receiver, added, operands, _) -> List.exists hasFailurePoint (receiver :: added :: operands)
           | Matched _
           | ValueBlock _ -> true

    // Referent-root provenance (CO-R125, the referent-root reading of CO-R64(b)): whether every
    // storage a value's write authority may write is, on every path, storage of a parameter of
    // this function. Provenance is inherited only through derivations that preserve the referent
    // (a lent pass, a field projection, a primitive view derivation, a payload unwrap, an
    // aggregate whose write-capable parts all carry it) and through locals in `views`; every
    // other source (a caller-local root, a call result, a raw reconstruction, a `change` place)
    // is caller-local. HirCallContracts and MirCallContracts read the same rule.
    let rec private viewProvenanced (writeAuthority: TypeId -> bool) (views: Set<LocalId>) (value: BoundExpression) =
        let provenanced = viewProvenanced writeAuthority views

        match BoundOperation.derivationSources value with
        | Some sources -> not sources.IsEmpty && List.forall provenanced sources
        | None ->
            match ownerStep value with
            | BareLocal local
            | MovedLocal(local, _) -> views.Contains local
            | Lent nested
            | Projected nested
            | Handed(_, nested)
            | TriedResult(nested, _) -> provenanced nested
            | Carried values
            | Aggregate values ->
                values |> List.exists (fun part -> writeAuthority part.Type)
                && values
                   |> List.forall (fun part -> not (writeAuthority part.Type) || provenanced part)
            | Matched(_, _, values) ->
                values |> List.exists (BoundFlow.expressionDiverges >> not)
                && values
                   |> List.forall (fun arm -> BoundFlow.expressionDiverges arm || provenanced arm)
            | ValueBlock(_, tail) -> provenanced tail
            | Changed _
            | Operands _
            | Failed _
            | Called _
            | InterfaceCalled _
            | CallableCalled _
            | TakenThunk _
            | Closure _
            | Unwrapped _
            | BoxCreated _
            | Inserted _
            | CallbackScope _
            | Leaf -> false

    // The definitions view provenance may follow in one body: each immutable local's defining
    // values (its declaration, and the subject of the match or `is` pattern that binds it), and
    // the locals it may never follow (a `var` declaration, an assignment target).
    let private viewDefinitions (function': BoundFunction) =
        let definitions =
            System.Collections.Generic.Dictionary<LocalId, BoundExpression list>()

        let poisoned = System.Collections.Generic.HashSet<LocalId>()

        let define local value =
            let known =
                match definitions.TryGetValue local with
                | true, values -> values
                | _ -> []

            definitions[local] <- value :: known

        let part visitExpression visitStatement =
            function
            | BoundPart.Expression nested -> visitExpression nested
            | BoundPart.Statement nested -> visitStatement nested

        let rec visitExpression (value: BoundExpression) =
            BoundFlow.patternPayloadDefinitions value
            |> List.iter (fun (local, subject) -> define local subject)

            BoundParts.expressionParts value
            |> List.iter (part visitExpression visitStatement)

        and visitStatement (statement: BoundStatement) =
            BoundParts.statementParts statement
            |> List.iter (part visitExpression visitStatement)

            match statement with
            | BoundLocalDeclaration(local, false, value, _)
            | BoundUse(_, local, _, value, _) -> define local value
            | BoundLocalDeclaration(local, true, _, _)
            | BoundAssignment(local, _, _) -> poisoned.Add local |> ignore
            | BoundExpressionStatement _
            | BoundFieldAssignment _
            | BoundReturn _
            | BoundDefer _
            | BoundIf _
            | BoundWhile _
            | BoundLoop _
            | BoundBreak _
            | BoundContinue _
            | BoundAwaitFor _
            | BoundBlock _ -> ()

        function'.Body.Statements |> List.iter visitStatement
        definitions, poisoned

    // The locals whose write authority reaches only parameter storage (CO-R125): the parameters,
    // and every unpoisoned local all of whose definitions are view-provenanced, to a fixpoint.
    let private parameterViewLocals (sites: OwnerSites) (function': BoundFunction) =
        let definitions, poisoned = viewDefinitions function'

        let mutable views = function'.Parameters |> List.map _.LocalId |> Set.ofList

        let mutable growing = true

        while growing do
            growing <- false

            for pair in definitions do
                if
                    not (views.Contains pair.Key)
                    && not (poisoned.Contains pair.Key)
                    && pair.Value |> List.forall (viewProvenanced sites.WriteAuthority views)
                then
                    views <- Set.add pair.Key views
                    growing <- true

        views

    let rec private reachesParameter (walk: OwnerWalk) value =
        match ownerStep value with
        | BareLocal local
        | MovedLocal(local, _) -> walk.Parameters.Contains local
        | Lent nested
        | Changed nested
        | Projected nested -> reachesParameter walk nested
        | _ -> false

    // A direct `take owner` argument of a call: the callee's disposition (Committed or Discharged, or
    // its own published failure dispositions). A callee that may hand the owner back is not its
    // disposition: the owner continues in the call's value, which only a success return keeps
    // disposed of, or (an infallible one) a propagated failure payload that carries it (Returned); a store
    // makes the path incomplete, so the three IR derivations agree.
    let private consumedBy (walk: OwnerWalk) target argument site =
        let handsBack = walk.Sites.HandsBack target argument

        match walk.Sites.Direct target with
        | Some disposition when not handsBack -> dispose walk disposition
        | Some _ -> ()
        | None ->
            walk.Pending <-
                { walk.Pending with
                    Dependencies = Set.add (target, argument) walk.Pending.Dependencies }

        match site with
        | ReturnedSite -> ()
        // An infallible callee that may hand the owner back inside a propagated failure payload:
        // the owner is consumed by it or travels in the payload (Returned), as MirCallContracts
        // reads it (BORROW-CLOSEOUT-002 C6 B1, FailWrap).
        | PayloadSite when handsBack && (walk.Sites.Direct target).IsSome -> place walk PayloadSite
        | PayloadSite
        | StoredSite ->
            if handsBack then
                place walk StoredSite

    // A taken thunk argument capturing `take owner`: the callee's disposition when it invokes the
    // thunk (its own, or its published invocation dispositions), under the same hands-back gate and
    // site rule as a direct argument (consumedBy): a callee that may return the thunk is not its
    // disposition, and the owner continues in the call's value.
    let private invokedBy (walk: OwnerWalk) target (position, thunk, captureIndex) site =
        let handsBack = walk.Sites.HandsBack target position

        match walk.Sites.Direct target with
        | Some disposition when not handsBack -> dispose walk disposition
        | Some _ -> ()
        | None ->
            walk.Pending <-
                { walk.Pending with
                    Invocations = Set.add ((target, position), (thunk, captureIndex)) walk.Pending.Invocations }

        match site with
        | ReturnedSite -> ()
        | PayloadSite
        | StoredSite ->
            if handsBack then
                place walk StoredSite

    // Whether a call's arguments include one the caller does not reach through a parameter
    // where the callee may keep a taken argument (BA8 retention, BP-R58): a `change` argument
    // that is not disposition-Copy, or an argument of any mode that carries write authority (not
    // a thunk capturing the owner itself, which is how the owner reaches the callee) (a
    // MutView, MutableSpan or an aggregate holding one, BP-R61). HirCallContracts and
    // MirCallContracts read the same rule.
    // The arguments a callee may keep the owner taken at `positions` in: those at its summaries'
    // RetainedIn positions (C6 B2, CLOSEOUT-C6-RETENTION1), or every argument when a position has no
    // summary or the owner's position is unknown.
    let private receivers (walk: OwnerWalk) target positions (values: BoundExpression list) =
        let retained = positions |> List.map (walk.Sites.RetainedIn target)

        match positions with
        | _ :: _ when List.forall Option.isSome retained ->
            let kept = retained |> List.choose id |> Set.unionMany

            values |> List.indexed |> List.filter (fst >> kept.Contains) |> List.map snd
        | _ -> values

    // A write-capable argument is parameter-reached by its referent root (CO-R125): a view held
    // in an immutable caller local counts when its provenance reaches a parameter
    // (viewProvenanced over walk.ParameterViews). A `change` argument stays a place reading
    // (reachesParameter): the callee may rewrite the place itself, so a view local passed by
    // `change` remains caller-local.
    let private retainsLocally (walk: OwnerWalk) target positions values =
        receivers walk target positions values
        |> List.exists (fun (argument: BoundExpression) ->
            match ownerStep argument with
            | Changed nested -> not (walk.Sites.Copy argument.Type) && not (reachesParameter walk nested)
            | TakenThunk(_, _, captures)
            | Closure(_, captures) when List.exists (moved walk) captures -> false
            | _ ->
                walk.Sites.WriteAuthority argument.Type
                && not (viewProvenanced walk.Sites.WriteAuthority walk.ParameterViews argument))

    // Whether a call's arguments include one the callee may keep a taken argument in, wherever it
    // is rooted: a `change` argument that is not disposition-Copy or an argument of any mode that
    // carries write authority (not a thunk capturing the owner itself). A callee that may hand the
    // owner back beside one is no disposition (CLOSEOUT-C6-HANDBACK1): it may divert the owner into
    // that storage, even parameter-reached, and hand back a fresh value; only a callee
    // non-retention summary (the carried TakeConsumption row) could prove otherwise.
    let private writeCapable (walk: OwnerWalk) target positions values =
        receivers walk target positions values
        |> List.exists (fun (argument: BoundExpression) ->
            match ownerStep argument with
            | Changed _ -> not (walk.Sites.Copy argument.Type)
            | TakenThunk(_, _, captures)
            | Closure(_, captures) when List.exists (moved walk) captures -> false
            | _ -> walk.Sites.WriteAuthority argument.Type)

    // A hands-back carrier (BORROW-CLOSEOUT-002 C6 B1): the owner moved by `take` into an infallible
    // callee that may hand it back (`Wrap(take owner)`, `Holder.Create(take owner)`, a generic
    // `Keep`), directly or through another such call's result passed by `take`, beside no argument
    // the callee may keep it in, wherever it is rooted (writeCapable, CLOSEOUT-C6-HANDBACK1). The owner
    // is then consumed by that callee or
    // inside the call's value, so the site the value reaches is the owner's disposition site.
    // MirCallContracts.handsBackCarrier reads the same nested call values.
    let rec private carriesOwner (walk: OwnerWalk) (value: BoundExpression) =
        moved walk value || handsBackCarrier walk value

    // The argument positions of a call that carry the owner: moved, in a hands-back carrier, or
    // captured by a taken thunk.
    and private ownerPositions (walk: OwnerWalk) values =
        values
        |> List.indexed
        |> List.filter (fun (_, argument) ->
            carriesOwner walk argument
            || (match ownerStep argument with
                | TakenThunk(_, _, captures) -> List.exists (moved walk) captures
                | _ -> false))
        |> List.map fst

    and private handsBackCarrier (walk: OwnerWalk) (value: BoundExpression) =
        match ownerStep value with
        | Handed(_, nested) -> handsBackCarrier walk nested
        | Called(target, values) ->
            let positions = ownerPositions walk values

            List.exists (walk.Sites.HandsBack target) positions
            && (walk.Sites.Direct target).IsSome
            && not (writeCapable walk target positions values)
            && not (List.exists hasFailurePoint values)
        | Aggregate fields ->
            fields |> List.exists (carriesOwner walk)
            && not (fields |> List.exists hasFailurePoint)
        | _ -> false

    // The values a carrier chain evaluates beside the owner: the operands of each call or aggregate
    // in the chain that carry no owner, walked as ordinary values. A carrier local the chain moves
    // is consumed by it.
    let rec private carrierRest (walk: OwnerWalk) (value: BoundExpression) =
        let operands values =
            values
            |> List.collect (fun argument ->
                if moved walk argument then
                    retire walk argument
                    []
                elif handsBackCarrier walk argument then
                    carrierRest walk argument
                else
                    [ argument ])

        match ownerStep value with
        | Handed(_, nested) -> carrierRest walk nested
        | Called(_, values)
        | Aggregate values -> operands values
        | _ -> []

    // A value's operands, then the value itself: a failure edge it may leave by sees the carriers
    // still live after its operands.
    let rec private ownerExpression (walk: OwnerWalk) site (value: BoundExpression) =
        ownerValue walk site value

        if failsHere value then
            failureEdge walk

    and private ownerValue (walk: OwnerWalk) site (value: BoundExpression) =
        let expression = ownerExpression walk
        let kept = ownerExpression walk StoredSite

        match ownerStep value with
        | MovedLocal(local, _)
        | BareLocal local when isOwner walk local ->
            place walk site
            retire walk value
        | MovedLocal _
        | BareLocal _
        | Leaf -> ()
        | Changed nested when carrierRooted walk nested -> place walk StoredSite
        | Lent nested
        | Changed nested
        | Projected nested ->
            if not (moved walk nested) then
                kept nested
        | Handed(_, nested) -> expression site nested
        | Carried values
        | Aggregate values
        | Closure(_, values)
        | TakenThunk(_, _, values) -> values |> List.iter (expression site)
        | Unwrapped nested -> expression site nested
        | Operands values -> values |> List.iter kept
        | Matched(subject, conditions, values) ->
            match ownerStep subject with
            | BareLocal local when local = walk.Owner -> ()
            | _ -> kept subject

            conditions |> List.iter kept

            // Arms are alternative paths: a carrier stays live after the match unless every arm
            // consumed it, and each arm's pending dispositions join (CO-R76).
            let before = walk.Carriers
            let beforePending = walk.Pending

            match values with
            | [] -> ()
            | _ ->
                let arms =
                    values
                    |> List.map (fun arm ->
                        walk.Carriers <- before
                        walk.Pending <- beforePending
                        expression site arm
                        walk.Carriers, walk.Pending)

                walk.Carriers <- arms |> List.map fst |> Set.unionMany
                walk.Pending <- arms |> List.map snd |> List.fold unionFlows emptyFlow
        | ValueBlock(statements, tail) ->
            statements |> List.iter (ownerStatement walk)
            expression site tail
        | Failed(payload, true) -> expression PayloadSite payload
        | Failed(payload, false) -> kept payload
        | TriedResult(nested, propagates) when propagates && moved walk nested ->
            dispose walk Returned
            place walk site
        | TriedResult(nested, _) -> expression site nested
        | Called(target, values) -> ownerArguments walk site target values
        | InterfaceCalled(subject, interfaceId, slot, interfaceArguments, values) ->
            match walk.Sites.InterfaceTarget subject interfaceId interfaceArguments slot with
            | Some target -> ownerArguments walk site target values
            | None -> values |> List.iter kept
        | CallableCalled(callable, values) ->
            if moved walk callable then
                dispose walk (Invoked walk.OwnerType)
                retire walk callable
            else
                kept callable

            values |> List.iter kept
        | BoxCreated values ->
            if values |> List.exists (moved walk) then
                dispose walk Returned

            values |> List.iter (retire walk)
            values |> List.iter (expression site)
        | Inserted(receiver, added, operands, propagates) -> ownerInserted walk receiver added operands propagates
        | CallbackScope values ->
            values
            |> List.iteri (fun position scoped ->
                if position = 1 && moved walk scoped then
                    dispose walk (EnvironmentDischarged walk.OwnerType)
                    retire walk scoped
                else
                    kept scoped)

    // A call's arguments. A `take owner` argument (direct, or captured by a taken thunk) beside a
    // `change` argument the caller does not reach through a parameter may be kept in that local
    // storage by the callee (BA8 retention, read from the call site alone since owner types carry no
    // retention fact; BP-R58), so the path is incomplete; a disposition-Copy `change` argument
    // cannot hold the owner (BP-R61). Beside only parameter-reached `change`
    // arguments it survives the caller's failure edges as a parameter-reached insertion does, and the
    // callee's disposition stands.
    and private ownerArguments (walk: OwnerWalk) site target values =
        // A callee that may hand the owner back is no disposition beside a write-capable argument at
        // a failure payload either (CLOSEOUT-C6-HANDBACK1): the payload may not hold the owner.
        let positions = ownerPositions walk values

        let retainedLocally =
            retainsLocally walk target positions values
            || (List.exists (walk.Sites.HandsBack target) positions
                && writeCapable walk target positions values
                && (match site with
                    | PayloadSite -> true
                    | ReturnedSite
                    | StoredSite -> false))

        for argument in values do
            match ownerStep argument with
            | MovedLocal(local, Some position) when isOwner walk local ->
                if retainedLocally then
                    place walk StoredSite
                else
                    consumedBy walk target position site

                retire walk argument
            | TakenThunk(position, thunk, captures) ->
                for capture in captures do
                    match ownerStep capture with
                    | MovedLocal(local, Some captureIndex) when isOwner walk local ->
                        if retainedLocally then
                            place walk StoredSite
                        else
                            invokedBy walk target (position, thunk, captureIndex) site

                        retire walk capture
                    | _ -> ownerExpression walk StoredSite capture
            | Handed(Some position, _) when handsBackCarrier walk argument ->
                carrierRest walk argument |> List.iter (ownerExpression walk StoredSite)

                if retainedLocally then
                    place walk StoredSite
                else
                    consumedBy walk target position site
            | _ -> ownerExpression walk StoredSite argument

    // An insertion: a propagated failure returns the inserted value, owner included, in its payload;
    // on success the value lives in the container, which survives the caller's failure edges (like a
    // returned value) only when it is reached through a parameter. Otherwise the path is incomplete.
    and private ownerInserted (walk: OwnerWalk) receiver added operands propagates =
        if not (moved walk receiver) then
            ownerExpression walk StoredSite receiver

        operands |> List.iter (ownerExpression walk StoredSite)

        if propagates then
            ownerExpression walk PayloadSite added

        ownerExpression
            walk
            (if reachesParameter walk receiver then
                 ReturnedSite
             else
                 StoredSite)
            added

    and private ownerStatement (walk: OwnerWalk) statement =
        let kept = ownerExpression walk StoredSite
        let statements = List.iter (ownerStatement walk)

        match statement with
        // `let h = Holder { L: take owner }` (or the owner, or a hands-back call): `h` carries the owner.
        | BoundLocalDeclaration(local, false, value, _) when carriesOwner walk value && not (hasFailurePoint value) ->
            carrierRest walk value |> List.iter kept
            retire walk value
            walk.Carriers <- Set.add local walk.Carriers
        | BoundLocalDeclaration(_, _, value, _)
        | BoundAssignment(_, value, _)
        | BoundExpressionStatement(value, _) -> kept value
        // A store into a place reached through a parameter (`out.L = take owner`): the owner
        // survives the caller's failure edges in the caller's storage, as a parameter-reached
        // insertion does (BORROW-CLOSEOUT-002 C6 B1, ChangeParam).
        // A store into a carrier replaces what it holds: no disposition (C6 B1).
        | BoundFieldAssignment(target, value, _) when carrierRooted walk target ->
            place walk StoredSite
            kept value
        | BoundFieldAssignment(target, value, _) when reachesParameter walk target && not (moved walk target) ->
            ownerExpression walk ReturnedSite value
            kept target
        | BoundFieldAssignment(target, value, _) ->
            kept value
            kept target
        // A return ends this path without a failure edge: its pending dispositions leave the
        // path (kept only for the no-edge-at-all fallback; edges inside the returned value
        // confirm first) (CO-R76).
        | BoundReturn(_, value, _) ->
            ownerExpression walk ReturnedSite value
            walk.Exited <- unionFlows walk.Exited walk.Pending
            walk.Pending <- emptyFlow
        // Branches are alternative paths: a carrier stays live after them unless both consumed it; a
        // loop body may not run, so its carriers join the ones before it. Pending dispositions
        // join the same way; an edge inside a loop confirms what a later iteration reaches it with.
        | BoundIf(condition, yes, no, _) ->
            kept condition
            let before = walk.Carriers
            let beforePending = walk.Pending
            statements yes
            let afterYes = walk.Carriers
            let afterYesPending = walk.Pending
            walk.Carriers <- before
            walk.Pending <- beforePending
            statements no
            walk.Carriers <- Set.union afterYes walk.Carriers
            walk.Pending <- unionFlows afterYesPending walk.Pending
        | BoundWhile(condition, body, _) ->
            let edgesBefore = walk.Edges
            kept condition
            let before = walk.Carriers
            let beforePending = walk.Pending
            statements body
            walk.Carriers <- Set.union before walk.Carriers
            walk.Pending <- unionFlows beforePending walk.Pending

            if walk.Edges > edgesBefore then
                confirm walk
        // The explicit discard `_ = owner;` (its hidden local, declared alone in the discard's block
        // with the statement's own range, BodyBinding's DiscardStatement) of the whole owner: the
        // compiler reclaims it where the statement ends, so no later failure edge holds it
        // (Reclaimed, BB1). A move into any other local keeps the owner alive (FR1 C2).
        | BoundBlock([ BoundLocalDeclaration(_, false, ({ Kind = BoundTransfer(true, _, _) } as value), declared) ],
                     range) when declared = range && moved walk value ->
            dispose walk (Reclaimed walk.OwnerType)
            retire walk value
        | BoundLoop(body, _)
        | BoundAwaitFor(body, _) ->
            let edgesBefore = walk.Edges
            let before = walk.Carriers
            let beforePending = walk.Pending
            statements body
            walk.Carriers <- Set.union before walk.Carriers
            walk.Pending <- unionFlows beforePending walk.Pending

            if walk.Edges > edgesBefore then
                confirm walk
        | BoundBlock(body, _) -> statements body
        | BoundUse(_, _, target, value, _) -> ownerUse walk target value
        | BoundDefer(_, target, captures, _) ->
            if
                captures
                |> List.exists (fun (local, mode, _, _) -> isOwner walk local && mode = Take)
            then
                walk.Sites.Direct target |> Option.iter (dispose walk)

                for local, mode, _, _ in captures do
                    if mode = Take then
                        walk.Carriers <- Set.remove local walk.Carriers
        | BoundBreak _
        | BoundContinue _ -> ()

    // `use` of the bare owner discharges it by its cleanup; `use` of an unwrapped storage owner is
    // discharged by the payload's registered static cleanup (environment discharge describes a taken
    // callable itself, so it cannot certify an extracted payload). A `use` of any other value
    // holding the owner keeps it in a local.
    and private ownerUse (walk: OwnerWalk) target (value: BoundExpression) =
        match ownerStep value with
        | Unwrapped nested when moved walk nested ->
            match target with
            | StaticCleanupTarget cleanup -> dispose walk (Discharged cleanup)
            | CallableEnvironmentCleanupTarget _ -> dispose walk (Transferred value.Type)

            retire walk nested
        | _ when moved walk value ->
            match target with
            | StaticCleanupTarget cleanup -> dispose walk (Discharged cleanup)
            | CallableEnvironmentCleanupTarget typeId -> dispose walk (EnvironmentDischarged typeId)

            retire walk value
        // `use h = Holder { F: take owner, ... }`: the registered aggregate holds the owner as a
        // direct field, so its cleanup discharges it on every later edge (BORROW-CLOSEOUT-002 C6 B1,
        // UseCleanup), as `use` of the bare owner does.
        | Aggregate fields when List.exists (moved walk) fields ->
            match target with
            | StaticCleanupTarget cleanup ->
                dispose walk (Discharged cleanup)
                carrierRest walk value |> List.iter (ownerExpression walk StoredSite)
            | CallableEnvironmentCleanupTarget _ -> ownerExpression walk StoredSite value
        // `use x = Keep(take owner)` or `use x = T.Create(take owner)` (BB1 priority shape, BP-R87):
        // an infallible callee that may hand the owner back either consumed it or returns it inside
        // the value `use` registers, whose cleanup then discharges it on every later edge. Beside a
        // write-capable argument, parameter-reached included (writeCapable, CLOSEOUT-C6-HANDBACK1),
        // the callee may keep it elsewhere, so this is no disposition (ownerArguments).
        | Called(callee, values) when
            (match target with
             | StaticCleanupTarget _ -> true
             | CallableEnvironmentCleanupTarget _ -> false)
            && List.exists (walk.Sites.HandsBack callee) (ownerPositions walk values)
            && (walk.Sites.Direct callee).IsSome
            && not (writeCapable walk callee (ownerPositions walk values) values)
            ->
            match target with
            | StaticCleanupTarget cleanup -> dispose walk (Discharged cleanup)
            | CallableEnvironmentCleanupTarget _ -> ()

            carrierRest walk value |> List.iter (ownerExpression walk StoredSite)
        | _ -> ownerExpression walk StoredSite value

    let private walkOwner sites (function': BoundFunction) index =
        let walk =
            { Sites = sites
              Owner = function'.Parameters[index].LocalId
              OwnerType = function'.Parameters[index].Type
              Carriers = Set.empty
              Pending = emptyFlow
              Exited = emptyFlow
              Edges = 0
              Parameters = function'.Parameters |> List.map _.LocalId |> Set.ofList
              ParameterViews = parameterViewLocals sites function'
              Flow = emptyFlow }

        function'.Body.Statements |> List.iter (ownerStatement walk)

        // A body with no failure edge at all publishes where the owner ends: its callers'
        // failure edges follow the call (CO-R76).
        if walk.Edges = 0 then
            walk.Flow <- unionFlows walk.Flow (unionFlows walk.Pending walk.Exited)

        walk.Flow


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
        (retentions: Map<FunctionId * int, TakeRetention>)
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

        let resultCopy =
            dispositionCopyUnder declarationState.Builtins definitionsById fixedArrays copyBound

        // Whether a callee may hand a Take argument back: its declared result (of the template, for
        // an application) can hold storage. Then the call is not the owner's disposition; the owner
        // continues in the call's value (BB1: compiler reclaim never justifies Committed). The HIR
        // (HirCallContracts.handsBackWithFacts) and MIR (MirCallContracts) checks read the same
        // declared result, so the three derivations agree.
        let handsBack target =
            let template =
                Map.tryFind target effects.Cleanup.ApplicationTemplates
                |> Option.defaultValue target

            match exactFunction target with
            | Some function' -> Some function'.ResultType
            | None ->
                effects.Cleanup.Imports
                |> List.tryFind (fun imported -> imported.FunctionId = template)
                |> Option.map _.ResultType
                |> Option.orElse (
                    effects.Cleanup.ImportedTemplates
                    |> List.tryFind (fun imported -> imported.Function.FunctionId = template)
                    |> Option.map _.Function.ResultType
                )
            |> Option.forall (resultCopy >> not)

        // The one total rule (ownership.md: "one verified disposition … on every failure edge … An
        // incomplete or merely assumed disposition rejects"; FALLIBLE-JOIN-DISPOSITION-001, BP-R43).
        // Every move of the owner must reach a recognised disposition site: a direct `take` call
        // argument whose callee consumes it (Committed or Discharged, or the callee's own published
        // failure dispositions), a callable invoked as the owner, a callback scope's environment,
        // `use` or `defer` of the bare owner, a propagated failure payload (Returned), a container
        // insertion into a container reached through a parameter, or a success return. Any other move
        // (into a local, an aggregate, a `use` of an aggregate, a Box, a local container, an aggregate
        // call argument, or a callee that hands it back) makes that path incomplete, so the parameter
        // publishes nothing (SEM174). HirCallContracts.analyzeCalls mirrors the rule by hand; its
        // HIR049 verifies lowering fidelity and forged dispositions, not the rule itself.
        // A callee's Take retention summary at a position (TakeRetention.compute; an application
        // reads its template's).
        let retention target position =
            Map.tryFind
                (Map.tryFind target effects.Cleanup.ApplicationTemplates
                 |> Option.defaultValue target,
                 position)
                retentions

        let sites =
            { Direct = directDisposition
              HandsBack =
                fun target position ->
                    match retention target position with
                    | Some summary -> summary.HandsBack
                    | None -> handsBack target
              RetainedIn = fun target position -> retention target position |> Option.map (_.RetainedIn >> Set.ofList)
              Copy = resultCopy
              WriteAuthority =
                OwnershipObligations.carriesWriteAuthority
                    (OwnershipObligations.isCopyScalar declarationState.Builtins)
                    (TypeDefinitions.writeAuthorityShape definitionsById fixedArrays)
              InterfaceTarget = interfaceTarget }

        let analyzeParameter (function': BoundFunction) (parameter: BoundParameter) =
            let index =
                function'.Parameters
                |> List.findIndex (fun value -> value.LocalId = parameter.LocalId)

            let flow = walkOwner sites function' index

            if not flow.Invocations.IsEmpty then
                invocationDependencies[(function'.FunctionId, index)] <- flow.Invocations

            if flow.Incomplete then
                Set.empty, Set.empty
            else
                flow.Dispositions, flow.Dependencies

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

    // What TakeRetentions.compute reads from the effect state (C6 B2): the imported Take retention
    // summaries and the application-to-template map.
    let retentionImports (effects: EffectState) =
        [ yield! effects.Cleanup.Imports
          yield! effects.Cleanup.ImportedTemplates |> List.map _.Function ]
        |> List.collect (fun imported ->
            imported.TakeRetentions
            |> List.map (fun (position, summary) -> (imported.FunctionId, position), summary))
        |> Map.ofList

    let applicationTemplate (effects: EffectState) target =
        Map.tryFind target effects.Cleanup.ApplicationTemplates
        |> Option.defaultValue target

    // Whether a callee's failure payload can hold storage, for TakeRetentions.compute's payload
    // taint (C6 B2): the exact function, its import or its imported template; an unknown callee
    // (an interface slot) reads conservatively.
    let failureHolds (effects: EffectState) (copy: TypeId -> bool) target =
        let target = applicationTemplate effects target

        let failureType =
            match Map.tryFind target effects.Cleanup.Functions with
            | Some function' -> Some function'.FailureType
            | None ->
                effects.Cleanup.Imports
                |> List.tryFind (fun imported -> imported.FunctionId = target)
                |> Option.map _.FailureType
                |> Option.orElse (
                    effects.Cleanup.ImportedTemplates
                    |> List.tryFind (fun imported -> imported.Function.FunctionId = target)
                    |> Option.map _.Function.FailureType
                )

        match failureType with
        | Some failureType -> failureType |> Option.exists (copy >> not)
        | None -> true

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
                            | Reclaimed _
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
