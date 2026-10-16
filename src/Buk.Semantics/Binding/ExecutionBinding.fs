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
          SelectedCalls: Map<FunctionId * ExecutionCall, FunctionId>
          SubstituteType: Map<TypeId, TypeId> -> TypeId -> TypeId
          CanonicalFixCandidates: LayerList<CanonicalFixCandidate>
          FunctionsById: Map<FunctionId, BoundFunction>
          Imports: ImportedFunction list
          ImportedTemplates: ImportedGenericFunction list
          ImportedBodies: Map<FunctionId, ExecutionBodyDependencies>
          Interfaces: seq<SemanticInterface>
          InterfacesById: Map<InterfaceId, SemanticInterface>
          Conformances: seq<SemanticConformance> }

    let finalize (inputs: Inputs) (functions: BoundFunction list) (templates: SemanticFunctionTemplate list) =
        let selectedCall owner site fallback =
            Map.tryFind (owner, site) inputs.SelectedCalls |> Option.defaultValue fallback

        let normalizer (application: FunctionApplicationDraft) =
            FunctionApplications.appliedSubstitution application.Template application.Arguments
            |> inputs.SubstituteType

        let executionHeaders =
            inputs.Headers
            |> Seq.map (fun header -> header.FunctionId, header.ExecutionCeiling)
            |> Map.ofSeq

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

        let dependencyBodies =
            allEffectFinalized
            |> List.fold
                (fun bodies body -> Map.add body.FunctionId (BoundFlow.executionDependencies body) bodies)
                inputs.ImportedBodies

        let equation identity ceiling normalizeType (body: ExecutionBodyDependencies) =
            let callableExecution, callableHost =
                body.CallableTypes
                |> List.fold
                    (fun (execution, host) typeId ->
                        match SemanticTypeCatalog.tryCallable inputs.Catalog (normalizeType typeId) with
                        | Some contract ->
                            Execution.join execution contract.Execution, host || contract.EntersRuntimeHost
                        | None -> execution, host)
                    (Direct, false)

            { FunctionId = identity
              Ceiling = ceiling
              Calls =
                body.Calls
                |> List.map (fun site ->
                    let fallback =
                        match site with
                        | ExecutionCall.Ordinary target
                        | ExecutionCall.Interface(_, _, _, target) -> target

                    selectedCall identity site fallback)
                |> List.distinct
              Intrinsic = Execution.join body.Intrinsic callableExecution
              EntersRuntimeHost = body.EntersRuntimeHost || callableHost }

        let equations =
            (allEffectFinalized
             |> List.map (fun function' ->
                 equation
                     function'.FunctionId
                     (Map.tryFind function'.FunctionId executionHeaders
                      |> Option.defaultValue Inferred)
                     id
                     dependencyBodies[function'.FunctionId]))
            @ (inputs.Applications
               |> Seq.map (fun application ->
                   match Map.tryFind application.Template.FunctionId dependencyBodies with
                   | Some body -> equation application.FunctionId Inferred (normalizer application) body
                   | None ->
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

        let selectedExecutions =
            Seq.append
                (externalExecutions |> Seq.map (fun pair -> pair.Key, pair.Value))
                (inferredExecutions
                 |> Map.toSeq
                 |> Seq.map (fun (identity, (execution, _)) -> identity, execution))
            |> Map.ofSeq

        // A package boundary exposes only the published execution ceiling: a
        // deliberate `suspends` on an imported function (or on the template of
        // an imported generic application) pins the await requirement, so a
        // later body edit within that ceiling cannot break a consumer. Calls
        // inside the defining package elide by the selected actual execution.
        let importedTemplates =
            inputs.ImportedTemplates
            |> List.map (fun template -> template.Function.FunctionId, template.Function)
            |> Map.ofList

        let importedCeilings =
            Seq.append
                (inputs.Imports
                 |> Seq.filter (fun function' -> function'.Execution <> function'.ActualExecution)
                 |> Seq.map (fun function' -> function'.FunctionId, function'.Execution))
                (inputs.Applications
                 |> Seq.choose (fun application ->
                     Map.tryFind application.Template.FunctionId importedTemplates
                     |> Option.filter (fun template -> template.Execution <> template.ActualExecution)
                     |> Option.map (fun template -> application.FunctionId, template.Execution)))
            |> Map.ofSeq

        let awaitExecution target =
            match Map.tryFind target importedCeilings with
            | Some ceiling -> ceiling, $"its published {ceiling} execution ceiling"
            | None ->
                let execution = Map.tryFind target selectedExecutions |> Option.defaultValue Direct
                execution, $"{execution} execution for the available arguments"

        let redundantAwait range =
            Execution.redundantAwaitFix range
            |> Option.iter inputs.CanonicalFixCandidates.Add

        // A closure or function value takes the execution its callable type states (TV-14):
        // a Direct or Suspending contract admits only a body that publishes that same kind.
        let validateCallableValue (expression: BoundExpression) description target =
            match SemanticTypeCatalog.tryCallable inputs.Catalog expression.Type with
            | Some contract ->
                let actual = Map.tryFind target publishedExecutions |> Option.defaultValue Direct

                if not (Execution.satisfiesCallable contract.Execution actual) then
                    let required =
                        match contract.Execution with
                        | Direct -> "Direct execution (no 'suspends' marker)"
                        | Selectable -> "Selectable execution ('suspends')"
                        | Suspending -> "Suspending execution ('suspends always')"

                    inputs.Errors.Add(
                        diagnostic
                            "SEM229"
                            inputs.Tree
                            expression.Origin
                            $"{description} has {actual} execution, but its callable type requires {required}"
                    )
            | None -> ()

        let rec validateAwaitExpression owner awaitFor awaited (expression: BoundExpression) =
            let many values =
                values |> List.iter (validateAwaitExpression owner awaitFor None)

            let validateCall sourceTarget target =
                let execution, reason = awaitExecution target

                let loopAwait =
                    match awaited with
                    | Some(AwaitForProtocol selected, _) -> Option.isSome awaitFor && selected = sourceTarget
                    | _ -> false

                let selectedAwait = awaited.IsSome

                if execution <> Direct && not selectedAwait then
                    inputs.Errors.Add(
                        diagnostic
                            "SEM230"
                            inputs.Tree
                            expression.Origin
                            $"call to {executionName target} may suspend ({reason}); add await"
                    )
                elif execution = Direct && selectedAwait then
                    if loopAwait then
                        awaitFor |> Option.iter redundantAwait
                    else
                        awaited |> Option.iter (snd >> redundantAwait)

            match expression.Kind with
            | BoundAwait(site, value) ->
                if
                    (match site with
                     | AwaitForProtocol _ -> true
                     | _ -> false)
                    && Option.isNone awaitFor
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
                | BoundInterfaceCall _ -> validateAwaitExpression owner awaitFor (Some(site, expression.Origin)) value
                | _ ->
                    inputs.Errors.Add(
                        diagnostic
                            "SEM232"
                            inputs.Tree
                            expression.Origin
                            "await requires one selected callable operation"
                    )

                    validateAwaitExpression owner awaitFor None value
            | BoundCall(target, _, _, values) ->
                validateCall target (selectedCall owner (ExecutionCall.Ordinary target) target)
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
                    awaited |> Option.iter (snd >> redundantAwait)

                validateAwaitExpression owner awaitFor None callable
                many values
            | BoundInterfaceCall(subject, interfaceId, target, _, _, values, interfaceArguments) ->
                validateCall
                    target
                    (selectedCall
                        owner
                        (ExecutionCall.Interface(subject, interfaceId, interfaceArguments, target))
                        target)

                many values
            | BoundBoxCreate(_, _, values)
            | BoundAtomicOperation(_, _, values)
            | BoundSumCase(_, _, values)
            | BoundFixedArray values -> many values
            // Runtime Scope.Spawn runs its closed work to completion inside Spawn
            // (compiler/borrow-solver.md), so that work must be Direct.
            | BoundBinary(left, BoundScopeSpawn _, ({ Kind = BoundClosedThunk(work, _, _, _) } as right)) ->
                if Map.tryFind work selectedExecutions |> Option.exists ((<>) Direct) then
                    inputs.Errors.Add(
                        diagnostic
                            "SEM231"
                            inputs.Tree
                            right.Origin
                            "Runtime Scope.Spawn work runs to completion inside Spawn and cannot suspend"
                    )

                // SEM231 states the Spawn rule; the work's captures are still checked.
                many (left :: BoundFlow.expressionChildren right)
            | BoundClosedThunk(work, _, _, _) ->
                validateCallableValue expression "closure" work

                BoundFlow.expressionChildren expression
                |> List.iter (validateAwaitExpression owner awaitFor None)
            | BoundFunctionAddress target -> validateCallableValue expression (executionName target) target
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
            | BoundTryResult(value, _, _, _, _, _, _, _) -> validateAwaitExpression owner awaitFor None value
            | BoundProduct(_, fields) -> fields |> List.iter (snd >> validateAwaitExpression owner awaitFor None)
            | BoundFixedArrayRepeat(value, _) -> validateAwaitExpression owner awaitFor None value
            | BoundMatch(subject, _, arms, _) ->
                validateAwaitExpression owner awaitFor None subject

                arms
                |> List.iter (fun arm ->
                    arm.Condition |> Option.iter (validateAwaitExpression owner awaitFor None)
                    validateAwaitExpression owner awaitFor None arm.Value)
            | BoundBlockValue(statements, tail) ->
                statements |> List.iter (validateAwaitStatement owner awaitFor)
                validateAwaitExpression owner awaitFor None tail
            // Every other form (scalar operations, closure captures, callback scopes,
            // disjoint element access) checks the calls among its operands.
            | _ ->
                BoundFlow.expressionChildren expression
                |> List.iter (validateAwaitExpression owner awaitFor None)

        and validateAwaitStatement owner awaitFor statement =
            match statement with
            | BoundLocalDeclaration(_, _, value, _)
            | BoundAssignment(_, value, _)
            | BoundExpressionStatement(value, _)
            | BoundReturn(_, value, _)
            | BoundUse(_, _, _, value, _) -> validateAwaitExpression owner awaitFor None value
            | BoundFieldAssignment(left, right, _) ->
                validateAwaitExpression owner awaitFor None left
                validateAwaitExpression owner awaitFor None right
            | BoundIf(condition, yes, no, _) ->
                validateAwaitExpression owner awaitFor None condition
                (yes @ no) |> List.iter (validateAwaitStatement owner awaitFor)
            | BoundWhile(condition, body, _) ->
                validateAwaitExpression owner awaitFor None condition
                body |> List.iter (validateAwaitStatement owner awaitFor)
            | BoundLoop(body, _)
            | BoundBlock(body, _) -> body |> List.iter (validateAwaitStatement owner awaitFor)
            | BoundAwaitFor(body, range) -> body |> List.iter (validateAwaitStatement owner (Some range))
            | _ -> ()

        finalizedFunctions
        |> List.iter (fun function' ->
            function'.Body.Statements
            |> List.iter (validateAwaitStatement function'.FunctionId None))

        finalizedFunctionTemplates
        |> List.iter (fun template ->
            template.Function.Body.Statements
            |> List.iter (validateAwaitStatement template.Function.FunctionId None))


        finalizedFunctions, finalizedFunctionTemplates
