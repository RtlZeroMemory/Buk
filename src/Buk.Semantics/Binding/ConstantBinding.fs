// What this file is:
// ConstantBinding owns named constant evaluation state and initializer preparation.
// What it does:
// Keeps completed/failed/active keys and the module budget, builds the ordinary
// initializer header and evaluates the resulting bound scalar through Meta.
// Why and how:
// Source admission and typed dependency discovery stay with their owners.
// Prepared headers let DeclarationCompletion's bounded demand scheduler unwind
// ordinary binding before retrying a dependency. Named completion removes active
// membership after Result completion, preserving existing failure behavior;
// runtime-name masks and lexical substitutions pass through unchanged.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

module internal ConstantBinding =
    open BindingModel

    type State =
        private
            { Values: LayerMap<ConstantOwner * string, SemanticConstant>
              Depths: Dictionary<ConstantOwner * string, int>
              Failed: LayerMap<ConstantOwner * string, Diagnostic>
              Active: HashSet<ConstantOwner * string>
              Frames: Dictionary<ConstantOwner * string, int>
              Stack: ResizeArray<ConstantOwner * string>
              Prepared: LayerMap<ConstantOwner * string, FunctionHeader>
              ConformanceValues:
                  LayerMap<
                      ConformanceId,
                      Result<(string * BoundExpression) list * (string * TypeId) list, Diagnostic list>
                   >
              Budget: ConstantEvaluationBudget
              AssociatedActive: HashSet<ConformanceId * TypeId * string>
              AssociatedResults: LayerMap<ConformanceId * TypeId * string, Result<BoundExpression, Diagnostic>> }

    let create scope tree (imports: ImportedConstant list) =
        let values = Dictionary<ConstantOwner * string, SemanticConstant>()
        let depths = Dictionary<ConstantOwner * string, int>()
        let failed = Dictionary<ConstantOwner * string, Diagnostic>()
        let active = HashSet<ConstantOwner * string>()
        let frames = Dictionary<ConstantOwner * string, int>()
        let stack = ResizeArray<ConstantOwner * string>()
        let prepared = Dictionary<ConstantOwner * string, FunctionHeader>()
        let budget = Meta.constantBudget ()
        let problems = ResizeArray<Diagnostic>()

        for imported in imports do
            let constant = imported.Constant
            let key = ConstantOwner.ofImported imported, constant.Name

            if not (values.TryAdd(key, constant)) then
                problems.Add(diagnostic "SEM326" tree constant.Origin $"ambiguous imported constant '{constant.Name}'")
            else
                depths[key] <- 1

        { Values = LayerMap(scope, values)
          Depths = depths
          Failed = LayerMap(scope, failed)
          Active = active
          Frames = frames
          Stack = stack
          Prepared = LayerMap(scope, prepared)
          ConformanceValues =
            LayerMap(
                scope,
                Dictionary<
                    ConformanceId,
                    Result<(string * BoundExpression) list * (string * TypeId) list, Diagnostic list>
                 >()
            )
          Budget = budget
          AssociatedActive = HashSet<ConformanceId * TypeId * string>()
          AssociatedResults =
            LayerMap(scope, Dictionary<ConformanceId * TypeId * string, Result<BoundExpression, Diagnostic>>()) },
        problems |> Seq.toList

    /// The worker-private constant state (T5.2): layered value/failure/prepared stores are
    /// their fork counterparts, the plain depth/active/frame bookkeeping is copied (the
    /// cached depth `beginNamed` consumes is part of the snapshot), and the budget is the
    /// private seeded fork whose receipt the canonical merge replays.
    let fork (scope: LayerScope) (state: State) : State =
        { Values = scope.Forked state.Values
          Depths = Dictionary(state.Depths)
          Failed = scope.Forked state.Failed
          Active = HashSet(state.Active)
          Frames = Dictionary(state.Frames)
          Stack = ResizeArray(state.Stack)
          Prepared = scope.Forked state.Prepared
          ConformanceValues = scope.Forked state.ConformanceValues
          Budget = Meta.forkConstantBudget state.Budget
          AssociatedActive = HashSet(state.AssociatedActive)
          AssociatedResults = scope.Forked state.AssociatedResults }

    // None requests source lookup. The driver must perform that indexed lookup
    // before enterNamed, so an unknown key retains its infrastructure failure.
    let beginNamed state tree (owner, name) range =
        let key = owner, name

        match state.Values.TryGetValue key with
        | true, constant ->
            let depth =
                match state.Depths.TryGetValue key with
                | true, value -> value
                | _ -> 1

            if state.Active.Count + depth > 128 then
                Some(Error(diagnostic "SEM324" tree range "constant dependency depth exceeds its finite limit"))
            else
                if state.Stack.Count > 0 then
                    let parent = state.Stack[state.Stack.Count - 1]
                    state.Frames[parent] <- max state.Frames[parent] depth

                Some(Ok { constant.Value with Origin = range })
        | _ when state.Failed.ContainsKey key -> Some(Error state.Failed[key])
        | _ when state.Active.Contains key ->
            Some(Error(diagnostic "SEM325" tree range $"cyclic constant dependency through '{name}'"))
        | _ when state.Active.Count >= 128 ->
            Some(Error(diagnostic "SEM324" tree range "constant dependency depth exceeds its finite limit"))
        | _ -> None

    let enterNamed state key =
        state.Active.Add key |> ignore
        state.Frames[key] <- 0
        state.Stack.Add key

    let currentNamed state =
        if state.Stack.Count = 0 then
            None
        else
            Some state.Stack[state.Stack.Count - 1]

    let abortNamed state key =
        state.Active.Remove key |> ignore
        state.Frames.Remove key |> ignore

        if state.Stack.Count > 0 && state.Stack[state.Stack.Count - 1] = key then
            state.Stack.RemoveAt(state.Stack.Count - 1)

    let preparedInitializer state key context create =
        match key with
        | Some key ->
            match state.Prepared.TryGetValue key with
            | true, header -> header, context
            | _ ->
                let header, next = create ()
                state.Prepared.Add(key, header)
                header, next
        | None -> create ()

    let finishNamed state (owner, name) (syntax: ConstantSyntax) range result =
        let key = owner, name
        let depth = 1 + state.Frames[key]
        state.Active.Remove key |> ignore
        state.Frames.Remove key |> ignore
        state.Stack.RemoveAt(state.Stack.Count - 1)

        match result with
        | Error problem -> state.Failed[key] <- problem
        | Ok _ ->
            state.Depths[key] <- depth

            if state.Stack.Count > 0 then
                let parent = state.Stack[state.Stack.Count - 1]
                state.Frames[parent] <- max state.Frames[parent] depth

        result
        |> Result.map (fun value ->
            state.Values.Add(
                key,
                { Name = name
                  OwnerTypeId = ConstantOwner.typeId owner
                  Exported = Visibility.exported syntax.Visibility
                  Imported = false
                  Value = value
                  Origin = syntax.Range }
            )

            { value with Origin = range })

    let publishInherent state (owner: TypeId) name exported origin (value: BoundExpression) =
        let key = ConstantOwner.Type owner, name

        if not (state.Values.ContainsKey key) then
            state.Values.Add(
                key,
                { Name = name
                  OwnerTypeId = Some owner
                  Exported = exported
                  Imported = false
                  Value = value
                  Origin = origin }
            )

    // Completed and failed demands share one declaration-owned cache. Late
    // synthesized conformances use the same completion path without replay.
    let tryConformanceCompletion state identity =
        match state.ConformanceValues.TryGetValue identity with
        | true, result -> Some result
        | _ -> None

    let finishConformanceCompletion state identity result =
        state.ConformanceValues.Add(identity, result)
        result

    let keys state =
        state.Values.Keys :> seq<ConstantOwner * string>

    let value state key = state.Values[key]

    let values state =
        state.Values.Values :> seq<SemanticConstant>

    let prepareInitializer (builtins: BuiltinTypes) context parameters name declaredType range =
        let mutable currentContext = context
        let functionId, next = SemanticContext.addFunction currentContext
        let bodyId, next = SemanticContext.addBody next
        currentContext <- next

        // This isolated binder context is never registered or emitted as a function.
        let header =
            { Syntax =
                { Attributes = []
                  Visibility = None
                  Name = name
                  GenericParameters = []
                  Receiver = None
                  Parameters = []
                  ReturnType = None
                  FailureType = None
                  InferredFailure = None
                  Execution = None
                  Effects = []
                  Constraints = []
                  DeclarationOnly = false
                  Body = []
                  Range = range }
              FunctionId = functionId
              BodyId = bodyId
              Name = name |> Option.map _.Text |> Option.defaultValue "constant"
              Exported = false
              CExported = false
              ConcurrencyPrimitive = None
              RuntimeLinkRole = None
              CompilerPrimitive = None
              OwnerTypeId = None
              ConformanceId = None
              IsCleanup = false
              HasReceiver = false
              GenericParameters = parameters
              GenerativeParameter = None
              Constraints = []
              ParameterNames = []
              ParameterRoles = []
              ParameterModes = []
              ParameterTypes = []
              ResultType = declaredType |> Option.defaultValue builtins.Unit
              FailureType = None
              Pure = false
              NoAlloc = false
              NonBlocking = false
              NoPanic = false
              NoTrap = false
              DeclaredEffects =
                { Domains = Set.empty
                  DomainsSpecified = false
                  Blocking = None }
              ExecutionCeiling = Inferred
              Relations = RelationDescriptor.independent
              AccessSummary = AccessSummary.independent }

        header, currentContext

    // Return the context before scalar evaluation so the driver can adopt it even
    // when the evaluator subsequently raises an infrastructure exception.
    let admitInitializer
        tree
        range
        context
        (result:
            Result<
                BodyBindingValue *
                (BoundFunction * SemanticGenericParameter list * FunctionHeader) list *
                SemanticContext,
                Diagnostic list
             >)
        =
        match result with
        | Ok(ConstantInitializerBinding value, [], next) -> Ok value, SemanticContext.merge context next
        | Ok(ConstantInitializerBinding _, _, _) ->
            Error(diagnostic "SEM322" tree range "constant initializer cannot retain generated callable bodies"),
            context
        | Ok(FunctionBodyBinding _, _, _) -> invalidOp "constant initializer binding returned a function body"
        | Error(problem :: _) -> Error problem, context
        | Error [] -> invalidOp "failed initializer binding omitted its diagnostic"

    // Both named and lexical constants use Meta's scalar evaluator and the
    // caller-owned work budget. Their existing admission messages stay distinct.
    let private evaluateScalar
        budget
        (builtins: BuiltinTypes)
        (tree: SyntaxTree)
        range
        message
        (value: BoundExpression)
        =
        if Meta.isScalarConstantType builtins value.Type then
            Meta.evaluateConstant budget builtins tree.FileId value
        else
            Error(diagnostic "SEM322" tree range message)

    let evaluateInitializer state builtins tree range value =
        evaluateScalar
            state.Budget
            builtins
            tree
            range
            "constants require an admitted integer, Boolean or literal StringView type"
            value

    // Required generic arguments share the declaration budget and the ordinary
    // typed expression evaluator; the catalog owns normalized value identities.
    let budget state = state.Budget

    let requestArgumentWithBudget budget catalog context builtins (tree: SyntaxTree) (value: BoundExpression) =
        Meta.constantTermOfExpression budget builtins tree.FileId value
        |> Result.bind (fun term ->
            SemanticTypeCatalog.requestConstantArgument
                catalog
                context
                budget
                builtins
                tree.FileId
                value.Origin
                Map.empty
                term)

    let requestArgument state catalog context builtins tree value =
        requestArgumentWithBudget state.Budget catalog context builtins tree value

    // Recipe adapters keep the declaration budget inside its owning state.
    let normalizeRecipe state builtins (tree: SyntaxTree) substitution (value: BoundExpression) =
        Meta.constantTermOfExpression state.Budget builtins tree.FileId value
        |> Result.bind (Meta.normalizeConstantTerm state.Budget builtins tree.FileId value.Origin substitution)

    // Applied inherent values consume the same declaration budget as recipes.
    let normalizeAppliedRecipe state normalization context substitution term =
        TypeNormalization.normalizeConstantWithBudget normalization context state.Budget substitution term

    let evaluateLocalInitializer
        budget
        (builtins: BuiltinTypes)
        describe
        tree
        range
        declaredType
        (value: BoundExpression)
        =
        match declaredType with
        | _ when value.Type = builtins.StringView || declaredType = Some builtins.StringView ->
            Error(diagnostic "SEM322" tree range "text constants are admitted only at module and inherent scope")
        | Some declared when declared <> value.Type ->
            Error(
                diagnostic
                    "SEM327"
                    tree
                    range
                    $"constant initializer does not match its declared type: {TypeDisplay.mismatch describe declared value.Type}"
            )
        | _ ->
            evaluateScalar
                budget
                builtins
                tree
                range
                "local constants require an admitted integer or Boolean type"
                value

    // Authenticate the declaration name against its template while preserving
    // the actual application for dependent inherent constant substitution.
    let owner applications (ownedNames: HashSet<TypeId * string>) typeId name =
        let owner =
            match (DeclarationIndex.applicationsById applications).TryGetValue typeId with
            | true, { Template = DeclaredTemplate header } -> header
            | _ -> typeId

        if ownedNames.Contains(owner, name) then
            Some typeId
        else
            None

    // Exact selected identity prevents different implementations or subjects sharing
    // a result. Failed demands are retained too, bounding diamond dependencies.
    // Active membership is separately cleared by the driver in finally.
    let beginAssociated state tree key range =
        match state.AssociatedResults.TryGetValue key with
        | true, result -> Some(result |> Result.map (fun value -> { value with Origin = range }))
        | _ when state.AssociatedActive.Contains key ->
            Some(Error(diagnostic "SEM325" tree range "cyclic associated constant dependency"))
        | _ when state.AssociatedActive.Count >= 128 ->
            Some(Error(diagnostic "SEM324" tree range "associated constant dependency depth exceeds its finite limit"))
        | _ -> None

    let enterAssociated state key =
        state.AssociatedActive.Add key |> ignore

    let finishAssociated state key result = state.AssociatedResults[key] <- result

    let leaveAssociated state key =
        state.AssociatedActive.Remove key |> ignore
