// What this file is:
// BinderNodes, the binder's explicit cross-body nodes (PERF-IDENTITY-001 T4.7).
// What it does:
// Names each step of package binding in which one body's result reaches another function as
// a node with explicit inputs and a product: header-affecting bare-`fails` inference, one
// ordinary body, the commit of body products, default-noop witnesses, the application
// closure, the post-body recursive-storage check and the function-fact solvers.
// Why and how:
// Binding.bindModuleCore demands the nodes in the canonical order (header order for bodies,
// demand order for applications, decision R34); in phase 1 every node runs on every request.
// A node's diagnostics are its own contiguous slice of the package list, so a later phase can
// attribute them to the node (a fact node's caller diagnostics never belong to a body).
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

[<RequireQualifiedAccess>]
module internal BinderNodes =
    open BindingModel

    // Each IT4 inference round adds at least one member to some inferred set;
    // a group that still grows after this many rounds is rejected (SEM413).
    [<Literal>]
    let private InferredFailureRoundLimit = 64

    /// One ordinary body bound against the declaration layer: its function, the thunks it
    /// generated and the identity frontier it reached.
    type BodyProduct =
        { Header: FunctionHeader
          Function: BoundFunction
          Thunks: (BoundFunction * SemanticGenericParameter list * FunctionHeader) list
          Context: SemanticContext }

    /// The functions and templates bodies contribute, in commit order.
    type BoundBodies =
        { Functions: ResizeArray<BoundFunction>
          Templates: ResizeArray<SemanticFunctionTemplate>
          SyntheticHeaders: ResizeArray<FunctionHeader> }

    /// The diagnostics a node appended to the package list.
    type NodeDiagnostics = { First: int; Count: int }

    let private sliceSince (errors: ResizeArray<Diagnostic>) first =
        { First = first
          Count = errors.Count - first }

    // Preparation returns before execution so recursive constant demand does not retain the
    // body-construction frame of the caller.
    let private runPrepared prepare header =
        let run = prepare header
        run ()

    /// The finite-scalar members synthesized so far: they are complete functions, not bodies.
    let synthesizedFunctions (state: DeclarationCompletion.State) =
        state.FiniteScalarFunctions
        |> Seq.map (fun function' -> function'.FunctionId)
        |> Set.ofSeq

    let createBodies () =
        { Functions = ResizeArray()
          Templates = ResizeArray()
          SyntheticHeaders = ResizeArray() }

    /// Node `HeaderBodyScc` (R44: one node over every private bare-`fails` body). Each round
    /// rebinds every inferred body under the current provisional contracts in a discarded
    /// frame; members only accumulate, so the rounds reach a fixed point for recursive and
    /// mutually recursive groups. The product is the rewritten headers and SEM413.
    let headerFailures (moduleState: BodyBinding.ModuleState) bindInitializer =
        let state = moduleState.Declaration
        let headers = state.Headers
        let errors = state.Errors
        let first = errors.Count

        let inferredFailures =
            headers
            |> Seq.filter (fun header -> header.Syntax.InferredFailure.IsSome)
            |> Seq.map _.FunctionId
            |> Seq.toList

        if not inferredFailures.IsEmpty then
            let catalog = state.TypeCatalog
            let rejected = HashSet<FunctionId>()
            let mutable changed = true
            let mutable rounds = 0

            while changed && rounds < InferredFailureRoundLimit do
                changed <- false
                rounds <- rounds + 1

                for functionId in inferredFailures do
                    if not (rejected.Contains functionId) then
                        let index = headers.FindIndex(fun header -> header.FunctionId = functionId)
                        let header = headers[index]

                        // Each inference bind is speculative: its frame is discarded, so no
                        // application, closure environment, draft or origin it created survives
                        // (R45). Identities it allocated stay consumed, never reused.
                        match
                            state.Layers.Speculate(fun () ->
                                BodyBinding.inferFailureMembers moduleState bindInitializer header)
                        with
                        | Error _ -> rejected.Add functionId |> ignore
                        | Ok(members, next) ->
                            state.Context <- SemanticContext.merge state.Context next

                            let previous =
                                header.FailureType
                                |> Option.map (fun failure ->
                                    SemanticTypeCatalog.tryFailureSet catalog failure
                                    |> Option.defaultValue [ failure ])
                                |> Option.defaultValue []

                            let failure =
                                match List.distinct (previous @ members) with
                                | [] -> None
                                | values -> Some(DeclarationCompletion.requestFailureSet state values)

                            if failure <> header.FailureType then
                                changed <- true
                                let updated = { header with FailureType = failure }
                                headers[index] <- updated
                                FunctionSignatures.replaceInferredFailure state.FunctionSignatures updated

            if changed then
                for functionId in inferredFailures do
                    let header = headers.Find(fun header -> header.FunctionId = functionId)

                    header.Syntax.InferredFailure
                    |> Option.iter (fun range ->
                        errors.Add(
                            diagnostic
                                "SEM413"
                                state.Tree
                                range
                                $"bare 'fails' inference of '{header.Name}' does not reach a fixed point within {InferredFailureRoundLimit} rounds"
                        ))

        sliceSince errors first

    /// Node `Body(declaration key)`: one ordinary body bound against the declaration layer.
    let body (moduleState: BodyBinding.ModuleState) bindInitializer (header: FunctionHeader) =
        match runPrepared (BodyBinding.prepareFunction moduleState bindInitializer) header with
        | Ok(FunctionBodyBinding function', thunks, next) ->
            Ok
                { Header = header
                  Function = function'
                  Thunks = thunks
                  Context = next }
        | Ok(ConstantInitializerBinding _, _, _) -> invalidOp "function binding returned a constant initializer"
        | Error problems -> Error problems

    /// Commits one body product: its function or template, its thunks and its identities.
    let commit (state: DeclarationCompletion.State) (bodies: BoundBodies) (product: BodyProduct) =
        let header = product.Header

        if header.GenericParameters.IsEmpty then
            bodies.Functions.Add product.Function
        else
            bodies.Templates.Add
                { Function = product.Function
                  Parameters = header.GenericParameters
                  GenerativeParameter = header.GenerativeParameter
                  Constraints = header.Constraints }

        for thunk, parameters, thunkHeader in product.Thunks do
            bodies.SyntheticHeaders.Add thunkHeader

            if parameters.IsEmpty then
                bodies.Functions.Add thunk
            else
                bodies.Templates.Add
                    { Function = thunk
                      Parameters = parameters
                      GenerativeParameter = None
                      Constraints = thunkHeader.Constraints }

        state.Context <- SemanticContext.merge state.Context product.Context

    /// Demands `Body` for every ordinary source header in header order and commits each product
    /// in that order. Finite-scalar members synthesized before header inference and externs
    /// have no source body.
    let ordinaryBodies
        (moduleState: BodyBinding.ModuleState)
        bindInitializer
        (synthesized: Set<FunctionId>)
        (bodies: BoundBodies)
        =
        let state = moduleState.Declaration
        let errors = state.Errors
        let first = errors.Count

        for header in
            state.Headers
            |> Seq.filter (fun header ->
                not (synthesized.Contains header.FunctionId)
                && (header.Syntax.Attributes
                    |> List.exists (fun attribute -> attribute.Text = "extern")
                    |> not)) do
            match body moduleState bindInitializer header with
            | Ok product -> commit state bodies product
            | Error problems -> errors.AddRange problems

        sliceSince errors first

    /// Node `DefaultWitnesses(package)`: the generated default-noop implementations. They are
    /// allocated after every body has committed, so a private witness never collides with a
    /// body identity.
    let defaultWitnesses (state: DeclarationCompletion.State) (bodies: BoundBodies) =
        for KeyValue(conformanceId, (method', payload)) in
            ConformanceDeclarations.defaults state.ConformanceDeclarations do
            let functionId, next = SemanticContext.addFunction state.Context
            state.Context <- next
            let bodyId, next = SemanticContext.addBody state.Context
            state.Context <- next
            let parameterLocal, next = SemanticContext.addLocal state.Context
            state.Context <- next
            let resultLocal, next = SemanticContext.addLocal state.Context
            state.Context <- next

            // A `must_drop` callable payload is a MustDrop parameter: the witness disposes of
            // it through its environment cleanup (CE5).
            let callableDisposal =
                match SemanticTypeCatalog.tryCallable state.TypeCatalog payload with
                | Some contract when contract.MustDrop ->
                    let cleanupId, next = SemanticContext.addCleanup state.Context
                    state.Context <- next
                    let heldLocal, next = SemanticContext.addLocal state.Context
                    state.Context <- next
                    Some(cleanupId, heldLocal)
                | _ -> None

            bodies.Functions.Add(
                ConformanceBinding.defaultNoopImplementation
                    state.Builtins.Unit
                    conformanceId
                    method'
                    payload
                    functionId
                    bodyId
                    parameterLocal
                    resultLocal
                    callableDisposal
            )

            ConformanceDeclarations.registerDefaultBinding
                state.ConformanceDeclarations
                conformanceId
                method'
                functionId

    /// Node `Conformances(package)`: default witnesses now exist; complete the conformances
    /// that waited for them, then check the whole set once.
    let conformances
        (state: DeclarationCompletion.State)
        bindInitializer
        authenticatedProtocols
        canonicalFixCandidates
        resolvedAssociatedTypes
        (semanticInterfacesById: Map<InterfaceId, SemanticInterface>)
        =
        DeclarationCompletion.fulfillConformances
            state
            bindInitializer
            authenticatedProtocols
            canonicalFixCandidates
            resolvedAssociatedTypes
            semanticInterfacesById

        DeclarationCompletion.checkConformanceContracts state semanticInterfacesById

    /// Node `ApplicationClosure(package)`: the interface call dependencies of every concrete
    /// body, then the dependencies of every function application in canonical request order
    /// (the drafts list grows while it drains, R34), then fresh local identities for each
    /// application of a source template.
    let applicationClosure
        (state: DeclarationCompletion.State)
        bindInitializer
        (functions: ResizeArray<BoundFunction>)
        (dependencyBodies: Map<FunctionId, ExecutionBodyDependencies>)
        (templatesByFunctionId: Map<FunctionId, BoundFunction>)
        templateHeadersByFunctionId
        semanticInterfacesById
        semanticConformances
        =
        let applications = state.FunctionApplications

        for function' in Seq.toList functions do
            DeclarationCompletion.completeInterfaceCallDependencies
                state
                bindInitializer
                function'.FunctionId
                None
                function'.Origin
                Map.empty
                []
                function'.Body.Statements
                semanticInterfacesById
                semanticConformances

        let mutable index = 0

        while index < FunctionApplications.count applications do
            let caller = FunctionApplications.item applications index

            if caller.Arguments.Length = caller.Template.GenericParameters.Length then
                match Map.tryFind caller.Template.FunctionId dependencyBodies with
                | None -> ()
                | Some dependencies ->
                    DeclarationCompletion.completeFunctionApplicationDependencies
                        state
                        bindInitializer
                        caller
                        dependencies
                        (Map.tryFind caller.Template.FunctionId templatesByFunctionId)
                        templateHeadersByFunctionId
                        semanticInterfacesById
                        semanticConformances

            index <- index + 1

    /// Fresh local identities for each application of a source template, in draft order.
    let applicationLocals (state: DeclarationCompletion.State) (templatesByFunctionId: Map<FunctionId, BoundFunction>) =
        for application in FunctionApplications.drafts state.FunctionApplications do
            match Map.tryFind application.Template.FunctionId templatesByFunctionId with
            | None -> ()
            | Some template ->
                let locals = FunctionApplications.localIds template

                application.LocalIds <-
                    locals
                    |> List.map (fun local ->
                        let replacement, next = SemanticContext.addLocal state.Context
                        state.Context <- next
                        local, replacement)

    let rec private placeRead (expression: BoundExpression) =
        match expression.Kind with
        | BoundLocal _ -> true
        | BoundField(inner, _) -> placeRead inner
        | BoundPass(_, mode, _, _, inner) when mode <> Take -> placeRead inner
        | _ -> false

    /// Node `RecursiveStorage(package)`: RS2 after body binding. One walk over each body finds
    /// the Box constructions and the arguments of each awaited call (amendment K42): the
    /// caller's frame holds them until the callee starts, so a cancellation at that suspension
    /// reclaims them; an `await for` step's call holds the loop's iterator. A place read lends
    /// its binding, whose availability the binder records. An owned operand evaluated before an
    /// await in an enclosing call or construction is already SEM173 or SEM166. The product is
    /// the recursive-storage problems, then the cancellation edges they do not supersede (one
    /// report per suspension point, decision EI-CANCEL-MUSTDROP).
    let recursiveStorage
        (errors: ResizeArray<Diagnostic>)
        (bodies: seq<BoundFunction>)
        (suspensionHolds: seq<TypeId * string * TextRange>)
        (cancellationEdges: seq<Diagnostic>)
        (problemsOf: (TypeId * TextRange) list -> (TypeId * string * TextRange) list -> Diagnostic list)
        =
        let first = errors.Count
        let boxConstructions = ResizeArray<TypeId * TextRange>()
        let argumentHolds = ResizeArray<TypeId * string * TextRange>()

        for function' in bodies do
            let pending =
                Stack<BoundExpression>(function'.Body.Statements |> List.collect BoundFlow.statementExpressions)

            while pending.Count > 0 do
                let expression = pending.Pop()

                match expression.Kind with
                | BoundBoxCreate(payload, _, _) when not (SyntheticOrigin.isSynthetic expression.Origin) ->
                    boxConstructions.Add((payload, expression.Origin))
                | BoundAwait(site, operand) ->
                    for argument in BoundFlow.expressionChildren operand do
                        match site with
                        | AwaitForProtocol _ ->
                            argumentHolds.Add((argument.Type, "the 'await for' iterator", expression.Origin))
                        | ExplicitAwait when not (placeRead argument) ->
                            argumentHolds.Add((argument.Type, "an argument of the awaited call", expression.Origin))
                        | ExplicitAwait -> ()
                | _ -> ()

                for child in BoundFlow.expressionChildren expression do
                    pending.Push child

        let recursiveProblems =
            problemsOf (List.ofSeq boxConstructions) (List.ofSeq suspensionHolds @ List.ofSeq argumentHolds)

        errors.AddRange recursiveProblems

        let recursiveSites = recursiveProblems |> List.choose _.Range |> Set.ofList

        cancellationEdges
        |> Seq.filter (fun problem -> problem.Range |> Option.forall (recursiveSites.Contains >> not))
        |> errors.AddRange

        sliceSince errors first

    /// The inputs of the function-fact nodes: the committed functions and templates, the
    /// function-application drafts and the declaration facts they read.
    type FactInputs =
        { State: DeclarationCompletion.State
          Functions: BoundFunction list
          Templates: SemanticFunctionTemplate list
          Headers: seq<FunctionHeader>
          Interfaces: SemanticInterface list
          InterfacesById: Map<InterfaceId, SemanticInterface>
          Conformances: seq<SemanticConformance>
          Imports: ImportedFunction list
          ImportedTemplates: ImportedGenericFunction list
          ImportedBodies: Map<FunctionId, ExecutionBodyDependencies>
          Definitions: Map<TypeId, SemanticTypeDefinition>
          FixedArrays: seq<SemanticFixedArray>
          GenerativeFacts: TypeDefinitions.GenerativeFacts
          PatternCallChecks: seq<FunctionId * Diagnostic>
          CanonicalFixCandidates: ResizeArray<CanonicalFixCandidate> }

    /// The function-fact nodes' product: every function and template with its published
    /// facts, and the interfaces with their method contracts.
    type FactProduct =
        { Functions: BoundFunction list
          Templates: SemanticFunctionTemplate list
          Interfaces: SemanticInterface list
          Diagnostics: NodeDiagnostics }

    /// Nodes `Exits`, `Effects`, `Take` and `Execution` over the package's call graph, in that
    /// order: exits (panic, trap, infallible) feed pattern calls and effects; effects feed the
    /// noalloc ceilings; Take feeds publication, generative dispositions and interfaces; the
    /// execution summaries come last over the finalized functions.
    let functionFacts (inputs: FactInputs) =
        let state = inputs.State
        let errors = state.Errors
        let tree = state.Tree
        let first = errors.Count
        let applications = state.FunctionApplications
        let allBoundFunctions = inputs.Functions @ (inputs.Templates |> List.map _.Function)

        let functionsById =
            allBoundFunctions
            |> Seq.map (fun function' -> function'.FunctionId, function')
            |> Map.ofSeq

        let applicationTemplatesById =
            FunctionApplications.drafts applications
            |> Seq.map (fun application -> application.FunctionId, application.Template.FunctionId)
            |> Map.ofSeq

        let summaryFunctionIds, summaryDependents =
            FunctionSummaries.dependencies functionsById applicationTemplatesById

        let cleanupSummary =
            FunctionSummaries.createCleanup
                functionsById
                applicationTemplatesById
                (FunctionApplications.interfaces applications
                 |> Seq.map (fun application -> application.FunctionId, application.TemplateFunctionId)
                 |> Map.ofSeq)
                inputs.Interfaces
                inputs.Imports
                inputs.ImportedTemplates

        // EL1 seal (CALLABLE-IDENTITY-EL1-001, K4a): every callable identity is keyed by its
        // completed reading; a provisional spelling key that survived reconciliation would
        // split one type, so fail closed.
        if not (SemanticTypeCatalog.unsettledCallables state.TypeCatalog state.Builtins).IsEmpty then
            invalidOp "EL1 callable identity seal found a provisional callable identity"

        let effectSummary = FunctionSummaries.createEffects cleanupSummary state.TypeCatalog

        FunctionSummaries.solveExits effectSummary summaryFunctionIds summaryDependents
        FunctionSummaries.validatePatternCalls effectSummary errors inputs.PatternCallChecks
        FunctionSummaries.solveEffects effectSummary summaryFunctionIds summaryDependents

        let exitCeilings =
            FunctionSummaries.validateEffects
                effectSummary
                tree
                errors
                inputs.Headers
                allBoundFunctions
                inputs.Conformances
                inputs.InterfacesById

        FunctionSummaries.validateNoAllocCeilings
            effectSummary
            tree
            errors
            exitCeilings
            allBoundFunctions
            inputs.Conformances
            inputs.InterfacesById

        let summaryCopyBound =
            FunctionSummaries.summaryCopyBounds inputs.Templates inputs.Conformances

        let analyses, summaries =
            FunctionSummaries.analyzeTake
                effectSummary
                state
                inputs.Definitions
                inputs.FixedArrays
                summaryCopyBound
                allBoundFunctions
                inputs.Conformances

        let publication: FunctionSummaries.PublicationInputs =
            { Effects = effectSummary
              Tree = tree
              Errors = errors
              Builtins = state.Builtins
              Definitions = inputs.Definitions
              Arrays = inputs.FixedArrays
              CopyBound = summaryCopyBound
              Ceilings = exitCeilings
              Analyses = analyses
              Summaries = summaries }

        let finalizeFunction = FunctionSummaries.finalizeFunction publication
        let effectFinalizedFunctions = inputs.Functions |> List.map finalizeFunction

        let effectFinalizedTemplates =
            inputs.Templates
            |> List.map (fun template ->
                { template with
                    Function = finalizeFunction template.Function })

        FunctionSummaries.validateGenerativeDispositions tree errors inputs.GenerativeFacts effectFinalizedTemplates

        let finalizedFunctions, finalizedTemplates =
            ExecutionBinding.finalize
                { Tree = tree
                  Errors = errors
                  Catalog = state.TypeCatalog
                  Headers = inputs.Headers
                  Applications = FunctionApplications.drafts applications
                  SelectedCalls = FunctionApplications.executionCalls applications
                  SubstituteType =
                    fun substitution typeId -> DeclarationCompletion.substituteType state substitution typeId
                  CanonicalFixCandidates = inputs.CanonicalFixCandidates
                  FunctionsById = functionsById
                  Imports = inputs.Imports
                  ImportedTemplates = inputs.ImportedTemplates
                  ImportedBodies = inputs.ImportedBodies
                  Interfaces = inputs.Interfaces
                  InterfacesById = inputs.InterfacesById
                  Conformances = inputs.Conformances }
                effectFinalizedFunctions
                effectFinalizedTemplates

        let finalizedInterfaces =
            FunctionSummaries.finalizeInterfaces publication inputs.Interfaces inputs.Conformances

        { Functions = finalizedFunctions
          Templates = finalizedTemplates
          Interfaces = finalizedInterfaces
          Diagnostics = sliceSince errors first }
