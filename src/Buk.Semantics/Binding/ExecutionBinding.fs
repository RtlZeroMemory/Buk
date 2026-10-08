// What this file is:
// ExecutionBinding owns completed-function execution and RuntimeHost publication.
// What it does:
// Collects call/callable equations, invokes the shared Execution solver, applies
// ceilings, checks interface contracts and validates source await/await-for sites.
// Why and how:
// Ordered imported/interface facts and application-template edges feed one solver.
// Body publication precedes interface checks and await diagnostics. Callable calls
// already carry catalog-owned CallableType identities, so contract inspection does
// not reenter declaration completion or allocate semantic identities.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

[<RequireQualifiedAccess>]
module internal ExecutionBinding =
    open BindingModel

    type Inputs =
        { Tree: SyntaxTree
          Errors: ResizeArray<Diagnostic>
          Catalog: SemanticTypeCatalog.Catalog
          Headers: seq<FunctionHeader>
          Applications: seq<FunctionApplicationDraft>
          FunctionsById: Map<FunctionId, BoundFunction>
          Imports: ImportedFunction list
          ImportedTemplates: ImportedGenericFunction list
          Interfaces: seq<SemanticInterface>
          InterfacesById: Map<InterfaceId, SemanticInterface>
          Conformances: seq<SemanticConformance> }

    let rec expressionCallableFacts (catalog: SemanticTypeCatalog.Catalog) (expression: BoundExpression) =
        let join (leftExecution, leftHost) (rightExecution, rightHost) =
            Execution.join leftExecution rightExecution, leftHost || rightHost

        let many values =
            values
            |> List.fold (fun facts value -> join facts (expressionCallableFacts catalog value)) (Direct, false)

        match expression.Kind with
        | BoundCallableCall(callable, _, _, arguments) ->
            let contract = SemanticTypeCatalog.tryCallable catalog callable.Type

            let callableFacts =
                contract
                |> Option.map (fun value -> value.Execution, value.EntersRuntimeHost)
                |> Option.defaultValue (Direct, false)

            join callableFacts (many (callable :: arguments))
        | BoundCall(_, _, _, values)
        | BoundInterfaceCall(_, _, _, _, _, values, _)
        | BoundAtomicOperation(_, _, values)
        | BoundFloatOperation(_, values)
        | BoundIntegerNamed(_, values)
        | BoundBoxCreate(_, _, values)
        | BoundSumCase(_, _, values)
        | BoundFixedArray values -> many values
        | BoundClosedThunk(_, captures, _, _) -> captures |> List.map snd |> many
        | BoundListReserve(left, right, _)
        | BoundBinary(left, _, right)
        | BoundCatch(left, _, right, _) -> many [ left; right ]
        | BoundListAdd(_, receiver, value, _, _, _, _) -> many [ receiver; value ]
        | BoundSmallListSet(receiver, index, value, _, _, _, _) -> many [ receiver; index; value ]
        | BoundTransfer(_, _, value)
        | BoundPass(_, _, _, _, value)
        | BoundOpaquePack(_, value)
        | BoundErasedPack(_, _, value)
        | BoundUnary(_, value)
        | BoundField(value, _)
        | BoundIs(value, _, _, _, _)
        | BoundFail(_, value, _, _)
        | BoundAttempt(value, _, _, _, _)
        | BoundTryResult(value, _, _, _, _, _, _, _)
        | BoundAwait(_, value)
        | BoundFixedArrayRepeat(value, _) -> expressionCallableFacts catalog value
        | BoundProduct(_, fields) -> fields |> List.map snd |> many
        | BoundMatch(subject, _, arms, _) ->
            subject
            :: (arms
                |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ]))
            |> many
        // A value block's statements are ordinary statements: their operand
        // expressions carry the callable facts.
        | BoundBlockValue(statements, tail) -> List.collect BoundFlow.statementExpressions statements @ [ tail ] |> many
        | _ -> Direct, false

    // Caller supplies completed access/effect bodies and the same ordered live
    // declaration facts. No mutation occurs between solving and publication here.
    let finalize (inputs: Inputs) (functions: BoundFunction list) (templates: SemanticFunctionTemplate list) =
        let executionHeaders =
            inputs.Headers
            |> Seq.map (fun header -> header.FunctionId, header.ExecutionCeiling)
            |> Map.ofSeq

        let rec expressionCalls (expression: BoundExpression) =
            let many values = values |> List.collect expressionCalls

            match expression.Kind with
            | BoundCall(target, _, _, values) -> target :: many values
            | BoundClosedThunk(_, captures, _, _) -> captures |> List.map snd |> many
            | BoundInterfaceCall(_, _, target, _, _, values, _) -> target :: many values
            | BoundAtomicOperation(_, _, values) -> many values
            | BoundBoxCreate(_, _, values)
            | BoundSumCase(_, _, values)
            | BoundFixedArray values -> many values
            | BoundListReserve(left, right, _)
            | BoundBinary(left, _, right)
            | BoundCatch(left, _, right, _) -> many [ left; right ]
            | BoundListAdd(_, receiver, value, _, _, _, _) -> many [ receiver; value ]
            | BoundSmallListSet(receiver, index, value, _, _, _, _) -> many [ receiver; index; value ]
            | BoundTransfer(_, _, value)
            | BoundPass(_, _, _, _, value)
            | BoundOpaquePack(_, value)
            | BoundErasedPack(_, _, value)
            | BoundUnary(_, value)
            | BoundField(value, _)
            | BoundIs(value, _, _, _, _)
            | BoundFail(_, value, _, _)
            | BoundAttempt(value, _, _, _, _)
            | BoundTryResult(value, _, _, _, _, _, _, _)
            | BoundAwait(_, value) -> expressionCalls value
            | BoundProduct(_, fields) -> fields |> List.collect (snd >> expressionCalls)
            | BoundFixedArrayRepeat(value, _) -> expressionCalls value
            | BoundMatch(subject, _, arms, _) ->
                expressionCalls subject
                @ (arms
                   |> List.collect (fun arm ->
                       (arm.Condition |> Option.toList |> List.collect expressionCalls)
                       @ expressionCalls arm.Value))
            | BoundBlockValue(statements, tail) -> List.collect statementCalls statements @ expressionCalls tail
            | _ -> []

        and statementCalls statement =
            match statement with
            | BoundLocalDeclaration(_, _, value, _)
            | BoundAssignment(_, value, _)
            | BoundExpressionStatement(value, _)
            | BoundReturn(_, value, _)
            | BoundUse(_, _, _, value, _) -> expressionCalls value
            | BoundFieldAssignment(left, right, _) -> expressionCalls left @ expressionCalls right
            | BoundIf(condition, yes, no, _) -> expressionCalls condition @ ((yes @ no) |> List.collect statementCalls)
            | BoundWhile(condition, body, _) -> expressionCalls condition @ (body |> List.collect statementCalls)
            | BoundLoop(body, _)
            | BoundAwaitFor(body, _)
            | BoundBlock(body, _) -> body |> List.collect statementCalls
            | BoundDefer(_, target, _, _) -> [ target ]
            | _ -> []

        let rec statementCallableFacts statement =
            let join (leftExecution, leftHost) (rightExecution, rightHost) =
                Execution.join leftExecution rightExecution, leftHost || rightHost

            let many statements =
                statements
                |> List.fold (fun facts statement -> join facts (statementCallableFacts statement)) (Direct, false)

            match statement with
            | BoundLocalDeclaration(_, _, value, _)
            | BoundAssignment(_, value, _)
            | BoundExpressionStatement(value, _)
            | BoundReturn(_, value, _)
            | BoundUse(_, _, _, value, _) -> expressionCallableFacts inputs.Catalog value
            | BoundFieldAssignment(left, right, _) ->
                join (expressionCallableFacts inputs.Catalog left) (expressionCallableFacts inputs.Catalog right)
            | BoundIf(condition, yes, no, _) ->
                join (expressionCallableFacts inputs.Catalog condition) (many (yes @ no))
            | BoundWhile(condition, body, _) -> join (expressionCallableFacts inputs.Catalog condition) (many body)
            | BoundLoop(body, _)
            | BoundAwaitFor(body, _)
            | BoundBlock(body, _) -> many body
            | _ -> Direct, false

        let externalExecutions = Dictionary<FunctionId, ExecutionKind>()
        let externalRuntimeHosts = Dictionary<FunctionId, bool>()

        inputs.Imports
        |> List.iter (fun function' ->
            externalExecutions[function'.FunctionId] <- function'.ActualExecution

            externalRuntimeHosts[function'.FunctionId] <- function'.EntersRuntimeHost)

        inputs.ImportedTemplates
        |> List.iter (fun template ->
            externalExecutions[template.Function.FunctionId] <- template.Function.ActualExecution

            externalRuntimeHosts[template.Function.FunctionId] <- template.Function.EntersRuntimeHost)

        inputs.Interfaces
        |> Seq.collect _.Methods
        |> Seq.iter (fun method' ->
            externalExecutions[method'.FunctionId] <- method'.Execution
            externalRuntimeHosts[method'.FunctionId] <- method'.EntersRuntimeHost)

        let allEffectFinalized = functions @ (templates |> List.map _.Function)

        let equations =
            (allEffectFinalized
             |> List.map (fun function' ->
                 let callableExecution, callableRuntimeHost =
                     function'.Body.Statements
                     |> List.fold
                         (fun (execution, entersHost) statement ->
                             let nestedExecution, nestedEntersHost = statementCallableFacts statement

                             Execution.join execution nestedExecution, entersHost || nestedEntersHost)
                         (Direct, false)

                 { FunctionId = function'.FunctionId
                   Ceiling =
                     Map.tryFind function'.FunctionId executionHeaders
                     |> Option.defaultValue Inferred
                   Calls =
                     if function'.ConcurrencyPrimitive = Some RuntimeHostEntry then
                         []
                     else
                         function'.Body.Statements |> List.collect statementCalls |> List.distinct
                   Intrinsic =
                     if function'.ConcurrencyPrimitive = Some RuntimeHostEntry then
                         Direct
                     else
                         Execution.join
                             (function'.CompilerPrimitive
                              |> Option.map CompilerPrimitive.execution
                              |> Option.defaultValue Direct)
                             callableExecution
                   EntersRuntimeHost = function'.ConcurrencyPrimitive = Some RuntimeHostEntry || callableRuntimeHost }))
            @ (inputs.Applications
               |> Seq.map (fun application ->
                   { FunctionId = application.FunctionId
                     Ceiling = Inferred
                     Calls = [ application.Template.FunctionId ]
                     Intrinsic = Direct
                     EntersRuntimeHost = false })
               |> Seq.toList)

        let inferredExecutions =
            Execution.infer externalExecutions equations
            |> List.map (fun (functionId, actual, ceiling) -> functionId, (actual, ceiling))
            |> Map.ofList

        let runtimeHostEntries =
            Execution.inferRuntimeHostEntries externalExecutions externalRuntimeHosts equations
            |> Map.ofList

        // Interface default bodies carry the slot's `suspends` contract. That is
        // not a redundant body annotation; Collect awaits and must stay Selectable.
        let interfaceDefaultBodies =
            inputs.Interfaces
            |> Seq.collect _.Methods
            |> Seq.choose (fun method' -> method'.DefaultImplementation)
            |> Set.ofSeq

        let withExecution (function': BoundFunction) =
            let actual, ceiling =
                Map.tryFind function'.FunctionId inferredExecutions
                |> Option.defaultValue (Direct, Inferred)

            if not (Execution.satisfies ceiling actual) then
                inputs.Errors.Add(
                    diagnostic
                        "SEM229"
                        inputs.Tree
                        function'.Origin
                        $"function execution {actual} does not satisfy its {ceiling} ceiling"
                )

            if
                actual = Suspending
                && Map.tryFind function'.FunctionId runtimeHostEntries = Some true
                && function'.ConcurrencyPrimitive <> Some RuntimeHostEntry
            then
                inputs.Errors.Add(
                    diagnostic
                        "SEM319"
                        inputs.Tree
                        function'.Origin
                        "a suspending RuntimeHost activation cannot enter another RuntimeHost"
                )

            if
                ceiling = AdmitsSelectable
                && actual = Selectable
                && not (interfaceDefaultBodies.Contains function'.FunctionId)
            then
                inputs.Errors.Add(
                    diagnostic
                        "SEM310"
                        inputs.Tree
                        function'.Origin
                        "body-bearing functions infer selectable execution; remove redundant 'suspends'"
                )

            { function' with
                ActualExecution = actual
                PublishedExecution = Execution.published ceiling actual
                EntersRuntimeHost = Map.tryFind function'.FunctionId runtimeHostEntries |> Option.defaultValue false }

        let finalizedFunctions = functions |> List.map withExecution

        let finalizedFunctionTemplates =
            templates
            |> List.map (fun template ->
                { template with
                    Function = withExecution template.Function })

        let templateExecutions =
            finalizedFunctionTemplates
            |> List.map (fun template -> template.Function.FunctionId, template.Function)
            |> Map.ofList

        let publishedExecutions =
            Seq.concat
                [ finalizedFunctions
                  |> Seq.map (fun function' -> function'.FunctionId, function'.PublishedExecution)
                  finalizedFunctionTemplates
                  |> Seq.map (fun template -> template.Function.FunctionId, template.Function.PublishedExecution)
                  inputs.Imports
                  |> Seq.map (fun function' -> function'.FunctionId, function'.Execution)
                  inputs.Applications
                  |> Seq.map (fun application ->
                      application.FunctionId,
                      (Map.tryFind application.Template.FunctionId templateExecutions
                       |> Option.map _.PublishedExecution
                       |> Option.defaultWith (fun () ->
                           match application.Template.ExecutionCeiling with
                           | Inferred -> Direct
                           | AdmitsSelectable -> Selectable
                           | RequiresSuspending -> Suspending)))
                  inputs.Interfaces
                  |> Seq.collect _.Methods
                  |> Seq.map (fun method' -> method'.FunctionId, method'.Execution) ]
            |> Map.ofSeq

        let executionName target =
            Map.tryFind target inputs.FunctionsById
            |> Option.map _.Name
            |> Option.orElseWith (fun () ->
                inputs.Imports
                |> List.tryFind (fun function' -> function'.FunctionId = target)
                |> Option.map _.Name)
            |> Option.orElseWith (fun () ->
                inputs.ImportedTemplates
                |> List.tryFind (fun template -> template.Function.FunctionId = target)
                |> Option.map _.Function.Name)
            |> Option.orElseWith (fun () ->
                inputs.Interfaces
                |> Seq.collect _.Methods
                |> Seq.tryFind (fun method' -> method'.FunctionId = target)
                |> Option.map _.Name)
            |> Option.orElseWith (fun () ->
                inputs.Headers
                |> Seq.tryFind (fun header -> header.FunctionId = target)
                |> Option.map _.Name)
            |> Option.orElseWith (fun () ->
                inputs.Applications
                |> Seq.tryFind (fun application -> application.FunctionId = target)
                |> Option.map _.Template.Name)
            // Diagnostics name source functions; a target without one is described.
            |> Option.map (fun name -> $"'{name}'")
            |> Option.defaultValue "a function without a source name"

        let publishedRuntimeHostEntries =
            Seq.concat
                [ inputs.Interfaces
                  |> Seq.collect _.Methods
                  |> Seq.map (fun method' -> method'.FunctionId, method'.EntersRuntimeHost)
                  finalizedFunctions
                  |> Seq.map (fun function' -> function'.FunctionId, function'.EntersRuntimeHost)
                  finalizedFunctionTemplates
                  |> Seq.map (fun template -> template.Function.FunctionId, template.Function.EntersRuntimeHost)
                  inputs.ImportedTemplates
                  |> Seq.map (fun template -> template.Function.FunctionId, template.Function.EntersRuntimeHost)
                  inputs.Applications
                  |> Seq.map (fun application ->
                      application.FunctionId,
                      (Map.tryFind application.FunctionId runtimeHostEntries
                       |> Option.defaultValue false))
                  inputs.Imports
                  |> Seq.map (fun function' -> function'.FunctionId, function'.EntersRuntimeHost) ]
            |> Map.ofSeq

        for conformance in inputs.Conformances do
            let interface' = inputs.InterfacesById[conformance.InterfaceId]

            for { Slot = slot; Target = target } in conformance.MethodBindings do
                match interface'.Methods |> List.tryFind (fun method' -> method'.FunctionId = slot) with
                | Some method' ->
                    let actual = Map.tryFind target publishedExecutions |> Option.defaultValue Direct

                    if method'.Execution <> Selectable && actual <> method'.Execution then
                        inputs.Errors.Add(
                            diagnosticAt
                                "SEM233"
                                inputs.Tree
                                (Map.tryFind target inputs.FunctionsById |> Option.map _.Origin)
                                $"interface member '{method'.Name}' requires {method'.Execution} execution but implementation publishes {actual}"
                        )

                    let actualRuntimeHostEntry = Map.tryFind target publishedRuntimeHostEntries

                    // Generic default templates are not always published into the
                    // host map. Missing means the slot's own flag, not a mismatch.
                    if
                        actualRuntimeHostEntry.IsSome
                        && actualRuntimeHostEntry <> Some method'.EntersRuntimeHost
                    then
                        inputs.Errors.Add(
                            diagnosticAt
                                "SEM319"
                                inputs.Tree
                                (Map.tryFind target inputs.FunctionsById |> Option.map _.Origin)
                                $"interface member '{method'.Name}' publishes RuntimeHost entry {method'.EntersRuntimeHost}, but implementation {executionName target} publishes {actualRuntimeHostEntry}"
                        )
                | None -> ()

        let rec validateAwaitExpression awaitFor awaited (expression: BoundExpression) =
            let many values =
                values |> List.iter (validateAwaitExpression awaitFor None)

            let validateCall target =
                let execution = Map.tryFind target publishedExecutions |> Option.defaultValue Direct

                let loopAwait =
                    match awaited with
                    | Some(AwaitForProtocol selected) -> awaitFor && selected = target
                    | _ -> false

                let selectedAwait = awaited.IsSome

                if execution <> Direct && not selectedAwait then
                    inputs.Errors.Add(
                        diagnostic
                            "SEM230"
                            inputs.Tree
                            expression.Origin
                            $"call to {executionName target} has {execution} execution and requires source await"
                    )
                elif execution = Direct && selectedAwait && not loopAwait then
                    inputs.Errors.Add(
                        diagnostic
                            "SEM231"
                            inputs.Tree
                            expression.Origin
                            $"call to {executionName target} is Direct and cannot suspend"
                    )

            match expression.Kind with
            | BoundAwait(site, value) ->
                if
                    (match site with
                     | AwaitForProtocol _ -> true
                     | _ -> false)
                    && not awaitFor
                then
                    inputs.Errors.Add(
                        diagnostic
                            "SEM232"
                            inputs.Tree
                            expression.Origin
                            "await-for protocol selection is only valid in an await-for loop"
                    )

                match value.Kind with
                | BoundCall _
                | BoundCallableCall _
                | BoundInterfaceCall _ -> validateAwaitExpression awaitFor (Some site) value
                | _ ->
                    inputs.Errors.Add(
                        diagnostic
                            "SEM232"
                            inputs.Tree
                            expression.Origin
                            "await requires one selected callable operation"
                    )

                    validateAwaitExpression awaitFor None value
            | BoundCall(target, _, _, values) ->
                validateCall target
                many values
            | BoundCallableCall(callable, _, _, values) ->
                let execution =
                    SemanticTypeCatalog.tryCallable inputs.Catalog callable.Type
                    |> Option.map _.Execution
                    |> Option.defaultValue Direct

                if execution <> Direct && awaited.IsNone then
                    inputs.Errors.Add(
                        diagnostic
                            "SEM230"
                            inputs.Tree
                            expression.Origin
                            $"callable has {execution} execution and requires source await"
                    )
                elif execution = Direct && awaited.IsSome then
                    inputs.Errors.Add(
                        diagnostic "SEM231" inputs.Tree expression.Origin "Direct callable cannot suspend"
                    )

                validateAwaitExpression awaitFor None callable
                many values
            | BoundInterfaceCall(_, _, target, _, _, values, _) ->
                validateCall target
                many values
            | BoundBoxCreate(_, _, values)
            | BoundAtomicOperation(_, _, values)
            | BoundSumCase(_, _, values)
            | BoundFixedArray values -> many values
            // Runtime Scope.Spawn runs its closed work to completion inside Spawn
            // (compiler/borrow-solver.md), so that work must be Direct.
            | BoundBinary(left, BoundScopeSpawn _, ({ Kind = BoundClosedThunk(work, _, _, _) } as right)) ->
                if Map.tryFind work publishedExecutions |> Option.exists ((<>) Direct) then
                    inputs.Errors.Add(
                        diagnostic
                            "SEM231"
                            inputs.Tree
                            right.Origin
                            "Runtime Scope.Spawn work runs to completion inside Spawn and cannot suspend"
                    )

                many [ left; right ]
            | BoundListReserve(left, right, _)
            | BoundBinary(left, _, right)
            | BoundCatch(left, _, right, _) -> many [ left; right ]
            | BoundListAdd(_, receiver, value, _, _, _, _) -> many [ receiver; value ]
            | BoundSmallListSet(receiver, index, value, _, _, _, _) -> many [ receiver; index; value ]
            | BoundTransfer(_, _, value)
            | BoundPass(_, _, _, _, value)
            | BoundOpaquePack(_, value)
            | BoundErasedPack(_, _, value)
            | BoundUnary(_, value)
            | BoundField(value, _)
            | BoundIs(value, _, _, _, _)
            | BoundFail(_, value, _, _)
            | BoundAttempt(value, _, _, _, _)
            | BoundTryResult(value, _, _, _, _, _, _, _) -> validateAwaitExpression awaitFor None value
            | BoundProduct(_, fields) -> fields |> List.iter (snd >> validateAwaitExpression awaitFor None)
            | BoundFixedArrayRepeat(value, _) -> validateAwaitExpression awaitFor None value
            | BoundMatch(subject, _, arms, _) ->
                validateAwaitExpression awaitFor None subject

                arms
                |> List.iter (fun arm ->
                    arm.Condition |> Option.iter (validateAwaitExpression awaitFor None)
                    validateAwaitExpression awaitFor None arm.Value)
            | BoundBlockValue(statements, tail) ->
                statements |> List.iter (validateAwaitStatement awaitFor)
                validateAwaitExpression awaitFor None tail
            | _ -> ()

        and validateAwaitStatement awaitFor statement =
            match statement with
            | BoundLocalDeclaration(_, _, value, _)
            | BoundAssignment(_, value, _)
            | BoundExpressionStatement(value, _)
            | BoundReturn(_, value, _)
            | BoundUse(_, _, _, value, _) -> validateAwaitExpression awaitFor None value
            | BoundFieldAssignment(left, right, _) ->
                validateAwaitExpression awaitFor None left
                validateAwaitExpression awaitFor None right
            | BoundIf(condition, yes, no, _) ->
                validateAwaitExpression awaitFor None condition
                (yes @ no) |> List.iter (validateAwaitStatement awaitFor)
            | BoundWhile(condition, body, _) ->
                validateAwaitExpression awaitFor None condition
                body |> List.iter (validateAwaitStatement awaitFor)
            | BoundLoop(body, _)
            | BoundBlock(body, _) -> body |> List.iter (validateAwaitStatement awaitFor)
            | BoundAwaitFor(body, _) -> body |> List.iter (validateAwaitStatement true)
            | _ -> ()

        finalizedFunctions
        |> List.iter (fun function' -> function'.Body.Statements |> List.iter (validateAwaitStatement false))

        finalizedFunctionTemplates
        |> List.iter (fun template -> template.Function.Body.Statements |> List.iter (validateAwaitStatement false))


        finalizedFunctions, finalizedFunctionTemplates
