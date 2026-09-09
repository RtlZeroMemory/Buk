// What this file is:
// DeclarationCompletion is the source declaration-demand driver.
// What it does:
// Resolves types, signatures, constants and applications through the earlier
// declaration owners, preserving their active/cache transitions and demand order.
// Why and how:
// One concrete state shares the existing owners and declaration context. The only
// reverse body edge is a typed ordinary-initializer callback passed to demands;
// preparation returns before that callback executes recursive constant bodies.
// Binding still owns outer phases and the growing application drains. Remaining
// member/cleanup demand algorithms move to their family owners during R02.
namespace Buk.Semantics

open System
open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

module internal DeclarationCompletion =
    open BindingModel
    open SignatureBinding

    // These are shared owner references and current facts, never copied tables or
    // a service registry. Context is the one declaration-side ID authority cursor;
    // even shape and ownership demands may advance it before returning a failure.
    type State =
        { mutable Context: SemanticContext
          mutable ResolvingTypeDepth: int
          // Actual call values distinguish closure resources from their callable
          // type. The retained body adapter sets and clears this same evidence.
          mutable DefaultNoopEvidence: BoundExpression list option
          Tree: SyntaxTree
          Builtins: BuiltinTypes
          RawFfiPackage: string
          ModuleName: string
          RawFfiAuthorized: bool
          CanonicalStdAuthority: CanonicalStdAuthority option
          TrustedAuthority: TrustedAuthority option
          Names: DeclarationIndex.Names
          Imports: BindingImports
          Errors: ResizeArray<Diagnostic>
          Headers: ResizeArray<FunctionHeader>
          ConstantDeclarations: DeclarationIndex.ConstantSources
          ConstantState: ConstantBinding.State
          SourceApplications: DeclarationIndex.ApplicationIndex
          SourceTemplates: DeclarationIndex.TemplateIndex
          TypeCatalog: SemanticTypeCatalog.Catalog
          Normalization: TypeNormalization.State
          TypeSyntax: TypeSyntaxBinding.State
          FunctionApplications: FunctionApplications.State
          ApplicationDefinitions: TypeDefinitions.ApplicationState
          ImportedDefinitionsById: Map<TypeId, SemanticTypeDefinition>
          TypeDefinitions: TypeDefinitions.State
          FunctionSignatures: FunctionSignatures.State
          ExternCompletions: FunctionSignatures.ExternState
          TypeContainment: TypeDefinitions.ContainmentState
          CollectionCleanupHeaders: ResizeArray<FunctionHeader>
          CollectionCleanupFunctions: ResizeArray<BoundFunction>
          SyntheticTypes: ResizeArray<SemanticTypeDefinition>
          InterfaceCompletions: InterfaceBinding.State
          ModuleLink: string option
          BoundaryContracts: DeclarationContracts.BoundaryState
          FunctionDeclarations: FunctionDeclaration list
          FunctionDeclarationsByName: Map<string, FunctionDeclaration>
          ImportedHeaders: FunctionHeader list
          ImportedTemplateHeaders: FunctionHeader list
          ImportedFunctionHeadersByName: Map<string, FunctionHeader>
          ConformanceDeclarations: ConformanceDeclarations.State
          CrossingState: CrossingState<TypeId> }

    // The body enters with its latest IDs and synchronizes again in finally.
    // A failed shape, inference or ownership demand can still allocate identities.
    let synchronizeContext (state: State) context =
        state.Context <- SemanticContext.merge state.Context context
        state.Context

    let private trustedPrimitive (state: State) key =
        state.TrustedAuthority
        |> Option.bind (Ffi.trustedPrimitive state.RawFfiPackage key)

    let private bindHeader
        (tree: SyntaxTree)
        (i32Type: TypeId)
        (trustedPrimitive: TrustedPrimitive option)
        (ownerTypeId: TypeId option)
        (conformanceId: ConformanceId option)
        (genericParameters: SemanticGenericParameter list)
        (constraints: SemanticConstraint list)
        (resolveType: TypeSyntax option -> Result<TypeId, Diagnostic>)
        (resolveResultType: TypeSyntax option -> Result<TypeId, Diagnostic>)
        (validateBoundaryPath: TypeId -> string list -> bool)
        (allocate: unit -> FunctionId * BodyId)
        (syntax: FunctionSyntax)
        =
        match FunctionSignatures.headerName tree syntax with
        | Error problem -> Error problem
        | Ok name ->
            let parameterTypes =
                syntax.Parameters
                |> List.map (fun parameter -> resolveType (Some parameter.Type))

            let resultType = resolveResultType syntax.ReturnType
            let failureType = syntax.FailureType |> Option.map (Some >> resolveType)

            FunctionSignatures.prepareHeaderTypes
                tree
                i32Type
                trustedPrimitive
                ownerTypeId
                conformanceId
                genericParameters
                constraints
                syntax
                name
                parameterTypes
                resultType
                failureType
            |> Result.bind (fun types ->
                let functionId, bodyId = allocate ()
                FunctionSignatures.prepareHeaderEffects types functionId bodyId)
            |> Result.bind (fun header ->
                let receiverTypes, explicitTypes, resultType =
                    FunctionSignatures.headerBoundaryTypes header

                let validatePath root path =
                    let typeId =
                        match root with
                        | ReceiverRoot -> receiverTypes |> List.tryHead
                        | ParameterRoot index -> explicitTypes |> List.tryItem index
                        | ResultRoot -> Some resultType

                    typeId |> Option.exists (fun typeId -> validateBoundaryPath typeId path)

                let relations =
                    bindFunctionRelations syntax.Receiver syntax.Parameters validatePath (fun _ -> None) syntax.Effects

                FunctionSignatures.finishHeader header relations)


    let requestForeignFunctionType (state: State) convention parameters result =
        let typeId, next =
            SemanticTypeCatalog.requestForeignFunction state.TypeCatalog state.Context convention parameters result

        state.Context <- next
        typeId

    let requestCallableType (state: State) contract =
        let typeId, next =
            SemanticTypeCatalog.requestCallable state.TypeCatalog state.Context contract

        state.Context <- next
        typeId

    let requestTupleType (state: State) elements =
        let typeId, next =
            SemanticTypeCatalog.requestTuple state.TypeCatalog state.Context elements

        state.Context <- next
        typeId

    let requestFixedArray (state: State) elementType length =
        let typeId, next =
            SemanticTypeCatalog.requestFixedArray state.TypeCatalog state.Context elementType length

        state.Context <- next
        typeId

    let applicationTemplateId (state: State) =
        SemanticTypeCatalog.templateId state.Builtins


    let requestConstructor (state: State) templateTypeId arguments =
        let typeId, next =
            SemanticTypeCatalog.requestConstructor state.TypeCatalog state.Context templateTypeId arguments

        state.Context <- next
        typeId


    let tryDeclaredTemplate (state: State) typeId =
        DeclarationIndex.tryTemplate state.SourceTemplates typeId


    let withTypeDiagnostics (state: State) resolve =
        let firstProblem = state.Errors.Count
        let result = resolve ()

        if state.Errors.Count = firstProblem then
            result
        else
            let problem = state.Errors[firstProblem]
            state.Errors.RemoveRange(firstProblem, state.Errors.Count - firstProblem)
            Error problem



    let bindConstantInitializer
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (constantScope, parameters, names, name, declaredType, valueSyntax, range)
        =
        let header, next =
            ConstantBinding.prepareInitializer state.Builtins state.Context parameters name declaredType range

        state.Context <- next

        let bound =
            bindInitializer
                { Header = header
                  Value = valueSyntax
                  Expected = declaredType
                  TypeNames = names
                  Constants = constantScope }

        let admitted, next =
            ConstantBinding.admitInitializer state.Tree range state.Context bound

        state.Context <- next

        admitted
        |> Result.bind (ConstantBinding.evaluateInitializer state.ConstantState state.Builtins state.Tree range)


    let finishNormalization (state: State) (outcome: TypeNormalization.Outcome<'Value>) =
        // Shape and proof requests can allocate before reporting a failure.
        // Adopt the context first, then retain every discovered application.
        state.Context <- outcome.Context

        DeclarationIndex.adoptApplications state.SourceApplications state.TypeCatalog state.Normalization state.Builtins

        for failure in outcome.Failures do
            state.Errors.Add(
                TypeSyntaxBinding.normalizationProblem
                    state.Tree
                    (DeclarationIndex.templatesById state.SourceTemplates)
                    state.Normalization
                    (InterfaceBinding.definitions state.InterfaceCompletions)
                    failure
            )

        outcome.Value


    let rec resolveTokens
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constantScope
        substitution
        (tokens: Token list)
        =
        if state.ResolvingTypeDepth >= 256 then
            let range =
                tokens
                |> List.tryHead
                |> Option.map _.Range
                |> Option.defaultValue (TextRange.create 0 0)

            Error(diagnostic "SEM078" state.Tree range "type nesting exceeds the bounded semantic depth")
        else
            state.ResolvingTypeDepth <- state.ResolvingTypeDepth + 1

            try
                (withTypeDiagnostics state) (fun () ->
                    (resolveTokensUnchecked state bindInitializer) constantScope substitution tokens)
            finally
                state.ResolvingTypeDepth <- state.ResolvingTypeDepth - 1

    and resolveTokensUnchecked
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constantScope
        substitution
        (tokens: Token list)
        =
        match TypeSyntaxBinding.classifyTokens state.Tree tokens with
        | Error problem -> Error problem
        | Ok(TypeSyntaxBinding.NamedTokens(name, arguments)) ->
            (resolveName state bindInitializer) constantScope substitution name arguments
        | Ok(TypeSyntaxBinding.FixedArrayTokens(element, extent)) ->
            let parsed, expression = Parser.parseExpressionTokens state.Tree.FileId extent

            match syntaxDiagnostics parsed, expression with
            | problem :: _, _ -> Error problem
            | [], expression ->
                (resolveConstantExtent state bindInitializer) constantScope substitution "SEM207" expression
                |> Result.bind (fun length ->
                    (resolveTokens state bindInitializer) constantScope substitution element
                    |> Result.map (fun element -> (requestFixedArray state) element length))

    and resolveName
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constantScope
        substitution
        (name: Token)
        (arguments: Token list list)
        =
        if Map.containsKey name.Text substitution then
            (resolveNonAliasName state bindInitializer) constantScope substitution name arguments
        else
            match
                Map.tryFind name.Text state.Names.AliasesByName, Map.tryFind name.Text state.Names.ImportedAliasesByName
            with
            | Some alias, _ ->
                (resolveLocalAlias state bindInitializer) alias
                |> Result.bind (fun alias ->
                    (applyAlias state bindInitializer) constantScope substitution name arguments alias)
            | None, Some alias -> (applyAlias state bindInitializer) constantScope substitution name arguments alias
            | None, None -> (resolveNonAliasName state bindInitializer) constantScope substitution name arguments

    and resolveLocalAlias
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (alias: TypeAliasHeader)
        =
        match TypeSyntaxBinding.beginAlias state.TypeSyntax state.Tree alias with
        | Some result -> result
        | None ->
            let substitution = TypeSyntaxBinding.localAliasScope alias

            let result =
                (resolveType state bindInitializer) Map.empty substitution (Some alias.Syntax.Value)

            TypeSyntaxBinding.finishAlias state.TypeSyntax alias result

    and applyAlias
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constantScope
        substitution
        (name: Token)
        (arguments: Token list list)
        (alias: SemanticTypeAlias)
        =
        match TypeSyntaxBinding.prepareAliasApplication state.Tree name arguments alias with
        | Error problem -> Error problem
        | Ok(TypeSyntaxBinding.ExistingAliasTarget typeId) -> Ok typeId
        | Ok(TypeSyntaxBinding.AliasArgumentDemands assigned) ->
            assigned
            |> List.map (fun (parameter, tokens) ->
                if TypeSyntaxBinding.isAliasHole tokens then
                    Ok None
                else
                    (resolveTokens state bindInitializer) constantScope substitution tokens
                    |> Result.bind (
                        TypeSyntaxBinding.finishGenericArgument state.Tree state.TypeCatalog name parameter
                    ))
            |> TypeSyntaxBinding.collectResults
            |> Result.bind ((instantiateAlias state bindInitializer) name alias)

    and instantiateAlias
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (name: Token)
        (alias: SemanticTypeAlias)
        (slots: TypeId option list)
        =
        let prepared =
            TypeSyntaxBinding.prepareAliasSubstitution state.Tree name alias slots

        let rec substitute visiting typeId =
            let visiting, step =
                TypeSyntaxBinding.aliasStep
                    prepared
                    state.TypeCatalog
                    (DeclarationIndex.applicationsById state.SourceApplications)
                    (SemanticTypeCatalog.fixedArrays state.TypeCatalog)
                    visiting
                    typeId

            match step with
            | TypeSyntaxBinding.AliasValue value -> Ok value
            | TypeSyntaxBinding.AliasTuple elements ->
                elements
                |> List.map (substitute visiting)
                |> TypeSyntaxBinding.collectResults
                |> Result.bind (TypeSyntaxBinding.aliasTupleElements prepared)
                |> Result.map ((requestTupleType state) >> Some)
            | TypeSyntaxBinding.AliasCallable contract ->
                TypeSyntaxBinding.aliasCallableMembers contract
                |> List.map (substitute visiting)
                |> TypeSyntaxBinding.collectResults
                |> Result.bind (TypeSyntaxBinding.aliasCallableContract prepared contract)
                |> Result.map ((requestCallableType state) >> Some)
            | TypeSyntaxBinding.AliasConstructor(template, arguments) ->
                arguments
                |> List.map (function
                    | None -> Ok None
                    | Some argument -> substitute visiting argument)
                |> TypeSyntaxBinding.collectResults
                |> Result.map ((requestConstructor state) template >> Some)
            | TypeSyntaxBinding.AliasApplication(template, arguments) ->
                arguments
                |> List.map (substitute visiting)
                |> TypeSyntaxBinding.collectResults
                |> Result.map (fun arguments ->
                    if arguments |> List.exists Option.isNone then
                        (requestConstructor state) ((applicationTemplateId state) template) arguments
                    else
                        (requestApplicationCore state bindInitializer) template (arguments |> List.choose id)
                    |> Some)
            | TypeSyntaxBinding.AliasFixedArray(element, length) ->
                substitute visiting element
                |> Result.bind (TypeSyntaxBinding.aliasArrayElement prepared)
                |> Result.map (fun element -> Some((requestFixedArray state) element length))

        substitute Set.empty alias.TargetTypeId
        |> Result.bind (TypeSyntaxBinding.finishAliasSubstitution prepared)

    and resolveNonAliasName
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constantScope
        substitution
        (name: Token)
        arguments
        =
        match
            TypeSyntaxBinding.classifyName
                state.Tree
                state.Builtins
                state.TypeCatalog
                substitution
                state.Names.HeadersByName
                state.Names.ImportedTypesByName
                name
                arguments
        with
        | Error problem -> Error problem
        | Ok(TypeSyntaxBinding.ResolvedName typeId) -> Ok typeId
        | Ok(TypeSyntaxBinding.ConstructorName template) -> Ok((requestConstructor state) template [ None ])
        | Ok(TypeSyntaxBinding.ApplicationName template) ->
            arguments
            |> List.map ((resolveTokens state bindInitializer) constantScope substitution)
            |> TypeSyntaxBinding.collectResults
            |> Result.map ((requestApplicationCore state bindInitializer) template)
        | Ok TypeSyntaxBinding.BoxName ->
            arguments
            |> List.map ((resolveTokens state bindInitializer) constantScope substitution)
            |> TypeSyntaxBinding.collectResults
            |> Result.map ((requestBoxApplication state bindInitializer) name.Range)
        | Ok TypeSyntaxBinding.SmallListName ->
            let parsed, expression = Parser.parseExpressionTokens state.Tree.FileId arguments[1]

            match syntaxDiagnostics parsed with
            | problem :: _ -> Error problem
            | [] ->
                (resolveConstantExtent state bindInitializer) constantScope substitution "SEM225" expression
                |> Result.bind (fun value ->
                    (resolveTokens state bindInitializer) constantScope substitution arguments[0]
                    |> Result.map (fun element ->
                        let storage = (requestFixedArray state) element value

                        (requestApplicationCore state bindInitializer)
                            (BuiltinTemplate BuiltinSmallList)
                            [ element; storage ]))
        | Ok(TypeSyntaxBinding.DeclaredName header) ->
            let prepared =
                TypeSyntaxBinding.prepareDeclaredArguments state.Tree name header arguments

            let slots =
                prepared.Assigned
                |> List.map (fun (parameter, tokens) ->
                    TypeSyntaxBinding.declaredArgumentTokens state.Tree name tokens
                    |> Result.bind (function
                        | None -> Ok None
                        | Some tokens ->
                            (resolveTokens state bindInitializer) constantScope substitution tokens
                            |> Result.bind (
                                TypeSyntaxBinding.finishGenericArgument state.Tree state.TypeCatalog name parameter
                            )))

            TypeSyntaxBinding.finishDeclaredArguments prepared slots
            |> Result.map (fun slots ->
                if slots |> List.exists Option.isNone then
                    (requestConstructor state) header.TypeId slots
                else
                    slots |> List.choose id |> (requestApplication state bindInitializer) header)

    and requestBoxApplication
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        range
        arguments
        =
        (requestApplicationCore state bindInitializer) (BuiltinTemplate BuiltinBox) arguments

    and requestApplication
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        header
        arguments
        =
        (requestApplicationCore state bindInitializer) (DeclaredTemplate header.TypeId) arguments

    and requestApplicationCore
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        template
        arguments
        =
        TypeNormalization.requestApplication state.Normalization state.Context template arguments
        |> (finishNormalization state)

    and resolveType
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constantScope
        (substitution: Map<string, TypeId>)
        (syntax: TypeSyntax option)
        =
        (withTypeDiagnostics state) (fun () ->
            (resolveTypeCore state bindInitializer) constantScope substitution syntax)

    and resolveTypeCore
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constantScope
        (substitution: Map<string, TypeId>)
        (syntax: TypeSyntax option)
        =
        TypeSyntaxBinding.prepareTypeRequest state.Tree syntax
        |> Result.bind (function
            | TypeSyntaxBinding.UnitRequest -> Ok state.Builtins.Unit
            | TypeSyntaxBinding.FixedArrayRequest(element, length) ->
                (resolveConstantExtent state bindInitializer) constantScope substitution "SEM207" length
                |> Result.bind (fun value ->
                    (resolveType state bindInitializer) constantScope substitution (Some element)
                    |> Result.map (fun elementType -> (requestFixedArray state) elementType value))
            | TypeSyntaxBinding.TupleRequest(syntax, elements) ->
                elements
                |> List.map (Some >> (resolveType state bindInitializer) constantScope substitution)
                |> TypeSyntaxBinding.collectResults
                |> Result.bind (TypeSyntaxBinding.prepareTupleElements state.Tree state.Builtins.Allocator syntax)
                |> Result.map (requestTupleType state)
            | TypeSyntaxBinding.ForeignRequest(syntax, convention, parameters, result) ->
                let convention =
                    TypeSyntaxBinding.prepareForeignConvention state.Tree syntax convention

                let parameterTypes =
                    parameters
                    |> List.map (Some >> (resolveType state bindInitializer) constantScope substitution)

                let resultType =
                    (resolveType state bindInitializer) constantScope substitution result

                TypeSyntaxBinding.finishForeignType convention parameterTypes resultType
                |> Result.map (fun (convention, parameters, result) ->
                    (requestForeignFunctionType state) convention parameters result)
            | TypeSyntaxBinding.CallableRequest(syntax, callable) ->
                let declaredEffects = bindDeclaredEffects callable.Effects

                let parameterTypes =
                    callable.Parameters
                    |> List.map (fun parameter ->
                        (resolveType state bindInitializer) constantScope substitution (Some parameter.Type))

                let resultType =
                    (resolveType state bindInitializer) constantScope substitution callable.Result

                let failureType =
                    match callable.Failure with
                    | Some failure ->
                        (resolveType state bindInitializer) constantScope substitution (Some failure)
                        |> Result.map Some
                    | None -> Ok None

                TypeSyntaxBinding.finishCallableType
                    state.Tree
                    syntax
                    callable
                    parameterTypes
                    resultType
                    failureType
                    declaredEffects
                |> Result.map (requestCallableType state)
            | TypeSyntaxBinding.AssociatedNameRequest(syntax, qualified) ->
                TypeSyntaxBinding.resolveAssociatedName state.Tree state.Builtins substitution syntax qualified
            | TypeSyntaxBinding.AssociatedConstructorRequest(syntax, qualified) ->
                TypeSyntaxBinding.prepareAssociatedConstructor state.Tree substitution syntax qualified
                |> Result.bind (fun constructorId ->
                    syntax.Arguments
                    |> List.map (_.Tokens >> (resolveTokens state bindInitializer) constantScope substitution)
                    |> TypeSyntaxBinding.collectResults
                    |> Result.bind (
                        TypeSyntaxBinding.finishAssociatedConstructor
                            state.Tree
                            state.TypeCatalog
                            state.Builtins
                            syntax
                            qualified
                            constructorId
                    )
                    |> Result.map (fun (template, arguments) ->
                        (requestApplicationCore state bindInitializer) template arguments))
            | TypeSyntaxBinding.NamedRequest(name, arguments) ->
                (resolveName state bindInitializer) constantScope substitution name arguments)
    // Completion caches both success and diagnostics; an active demand
    // is distinct from a completed failure and from the depth bound.
    // Publish generic template facts only after successful completion.
    // Finally clears the active marker even when infrastructure fails,
    // so a later demand cannot mistake abandoned work for recursion.
    and completeNominal
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (header: TypeHeader)
        : Result<SemanticTypeDefinition, Diagnostic list> =
        match TypeDefinitions.beginNominal state.TypeDefinitions state.Tree header with
        | Some result -> result
        | None ->
            try
                (definitionFor state bindInitializer) header
                |> TypeDefinitions.finishNominal state.TypeDefinitions header
            finally
                TypeDefinitions.leaveNominal state.TypeDefinitions header.TypeId

    and definitionFor
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (header: TypeHeader)
        : Result<SemanticTypeDefinition, Diagnostic list> =
        let draft, opaqueType = TypeDefinitions.prepareDefinition state.Tree header

        let substitution =
            header.Parameters
            |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
            |> Map.ofList

        match opaqueType with
        | None -> ()
        | Some syntax ->
            let result =
                (resolveType state bindInitializer) Map.empty substitution (Some syntax)

            state.Context <- TypeDefinitions.finishOpaque draft syntax result state.Context

        for field in header.Syntax.Fields do
            let result =
                (resolveType state bindInitializer) Map.empty substitution (Some field.Type)

            state.Context <- TypeDefinitions.finishField draft field result state.Context

        for case in header.Syntax.Cases do
            let pending, demands, next = TypeDefinitions.prepareCase draft case state.Context
            state.Context <- next

            match pending with
            | None -> ()
            | Some pending ->
                for index, syntax in demands |> List.indexed do
                    let result =
                        (resolveType state bindInitializer) Map.empty substitution (Some syntax)

                    state.Context <- TypeDefinitions.finishPayload draft pending index syntax result state.Context

                TypeDefinitions.finishCase draft pending

        TypeDefinitions.finishDefinition draft state.Builtins.Unit

    and resolveInterfaceType
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constantScope
        substitution
        (syntax: TypeSyntax)
        =
        InterfaceBinding.prepareReference state.Tree state.Builtins.Allocator state.Names.InterfacesByName syntax
        |> Result.bind (fun header ->
            syntax.Arguments
            |> List.map (_.Tokens >> (resolveTokens state bindInitializer) constantScope substitution)
            |> TypeSyntaxBinding.collectResults
            |> Result.bind (InterfaceBinding.finishReference state.Tree state.Builtins.Allocator syntax header))

    and resolveConstraints
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (substitution: Map<string, TypeId>)
        (constraints: ConstraintSyntax list)
        =
        let resolveSubject (syntax: TypeSyntax) =
            match syntax.Name, syntax.Associated, syntax.Arguments with
            | Some name, None, [] ->
                match Map.tryFind name.Text substitution with
                | Some typeId -> Ok typeId
                | None -> (resolveType state bindInitializer) Map.empty substitution (Some syntax)
            | _ -> (resolveType state bindInitializer) Map.empty substitution (Some syntax)

        let values =
            constraints
            |> List.collect (fun constraint' ->
                constraint'.Interfaces
                |> List.map (fun interfaceSyntax ->
                    match
                        resolveSubject constraint'.Subject,
                        (resolveInterfaceType state bindInitializer) Map.empty substitution interfaceSyntax
                    with
                    | Ok subject, Ok(interface', arguments) ->
                        InterfaceBinding.finishConstraint
                            state.Tree
                            state.TypeCatalog
                            constraint'.Subject
                            subject
                            interface'
                            arguments
                    | Error problem, _
                    | _, Error problem -> Error problem))

        match
            values
            |> List.tryPick (function
                | Error problem -> Some problem
                | Ok _ -> None)
        with
        | Some problem -> Error problem
        | None ->
            Ok(
                values
                |> List.choose (function
                    | Ok value -> Some value
                    | Error _ -> None)
            )

    and findNominalDefinition (state: State) (bindInitializer: InitializerRequest -> InitializerBindingResult) typeId =
        if state.Names.LocalTypeIds.Contains typeId then
            (tryDeclaredTemplate state) typeId
            |> Option.map ((completeNominal state bindInitializer) >> Result.map Some)
            |> Option.defaultValue (Ok None)
        else
            Ok(Map.tryFind typeId state.ImportedDefinitionsById)

    and substituteBoundaryType
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        substitution
        typeId
        =
        match Map.tryFind typeId substitution with
        | Some replacement -> replacement
        | None ->
            match (DeclarationIndex.applicationsById state.SourceApplications).TryGetValue typeId with
            | true, application ->
                application.Arguments
                |> List.map ((substituteBoundaryType state bindInitializer) substitution)
                |> (requestApplicationCore state bindInitializer) application.Template
            | _ -> typeId

    and validateBoundaryPath
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        typeId
        path
        =
        match path with
        | [] -> true
        | name :: rest ->
            let definition, substitution =
                match (DeclarationIndex.applicationsById state.SourceApplications).TryGetValue typeId with
                | true,
                  { Template = DeclaredTemplate template
                    Arguments = arguments } ->
                    (findNominalDefinition state bindInitializer) template,
                    List.zip
                        (((DeclarationIndex.templatesById state.SourceTemplates)[template]).Parameters
                         |> List.map _.TypeId)
                        arguments
                    |> Map.ofList
                | _ -> (findNominalDefinition state bindInitializer) typeId, Map.empty

            match TypeDefinitions.boundaryPathStep definition name rest with
            | TypeDefinitions.AcceptedPath -> true
            | TypeDefinitions.RejectedPath -> false
            | TypeDefinitions.FieldPaths candidates ->
                candidates
                |> List.exists (fun (fieldType, fieldPath) ->
                    (validateBoundaryPath state bindInitializer)
                        ((substituteBoundaryType state bindInitializer) substitution fieldType)
                        fieldPath)

    and completeInterface
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (header: InterfaceHeader)
        =
        match InterfaceBinding.beginCompletion state.InterfaceCompletions state.Tree header with
        | Some result -> result
        | None ->
            try
                (bindInterfaceDeclaration state bindInitializer) header
                |> InterfaceBinding.finishCompletion state.InterfaceCompletions state.Normalization header
            finally
                InterfaceBinding.leaveCompletion state.InterfaceCompletions header.InterfaceId

    and findInterfaceDefinition
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        range
        interfaceId
        =
        match Map.tryFind interfaceId (InterfaceBinding.headers state.InterfaceCompletions) with
        | Some header ->
            match (completeInterface state bindInitializer) header with
            | Ok definition -> Ok definition
            | Error(problem :: _) -> Error problem
            | Error [] -> invalidOp "interface completion omitted its diagnostic"
        | None ->
            match Map.tryFind interfaceId (InterfaceBinding.definitions state.InterfaceCompletions) with
            | Some definition -> Ok definition
            | None when interfaceId = BuiltinProtocolIdentity.allocatorInterfaceId ->
                Error(diagnostic "SEM180" state.Tree range "Allocator cannot be used as an opaque or erased interface")
            | None -> invalidOp "interface identity has no registered declaration"

    and bindInterfaceDeclaration
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (header: InterfaceHeader)
        : Result<SemanticInterface<AssociatedConstantDefault>, Diagnostic list> =
        let firstProblem = state.Errors.Count
        let draft = InterfaceBinding.prepareDeclaration state.Tree header

        for associated in header.Syntax.AssociatedTypes do
            let prepared, next =
                InterfaceBinding.prepareAssociatedType draft state.TypeCatalog associated state.Context

            state.Context <- next

            match prepared with
            | None -> ()
            | Some(name, parameter) ->
                let value =
                    associated.Value
                    |> Option.map (fun syntax ->
                        (resolveType state bindInitializer)
                            Map.empty
                            (InterfaceBinding.substitution draft)
                            (Some syntax))

                InterfaceBinding.finishAssociatedType draft state.TypeCatalog associated name parameter value

        for associated in header.Syntax.AssociatedConsts do
            let result =
                (resolveType state bindInitializer)
                    Map.empty
                    (InterfaceBinding.substitution draft)
                    (Some associated.Type)

            InterfaceBinding.finishAssociatedConstant draft associated result

        for associated in header.Syntax.AssociatedRelations do
            InterfaceBinding.admitAssociatedRelation draft associated

        for syntax in header.Syntax.Methods do
            let prepared, next =
                InterfaceBinding.prepareMethod draft state.TypeCatalog syntax state.Context

            state.Context <- next

            match prepared with
            | None -> ()
            | Some(name, parameters, substitution) ->
                let receiverTypes =
                    syntax.Receiver
                    |> Option.map (fun _ -> [ Ok header.SelfTypeId ])
                    |> Option.defaultValue []

                let parameterTypes =
                    receiverTypes
                    @ (syntax.Parameters
                       |> List.map (fun parameter ->
                           (resolveType state bindInitializer) Map.empty substitution (Some parameter.Type)))

                let resultType =
                    (resolveType state bindInitializer) Map.empty substitution syntax.ReturnType

                let failureType =
                    syntax.FailureType
                    |> Option.map (fun syntax ->
                        (resolveType state bindInitializer) Map.empty substitution (Some syntax))

                let prepared, next =
                    InterfaceBinding.prepareResolvedMethod
                        draft
                        (DeclarationIndex.applicationsById state.SourceApplications)
                        state.Builtins
                        syntax
                        name
                        parameters
                        (TypeSyntaxBinding.collectResults parameterTypes)
                        resultType
                        failureType
                        state.Context

                state.Context <- next

                match prepared with
                | None -> ()
                | Some method' ->
                    let explicitParameterTypes, resultType =
                        InterfaceBinding.methodBoundaryTypes method'

                    let validatePath root path =
                        let typeId =
                            match root with
                            | ReceiverRoot ->
                                if syntax.Receiver.IsSome then
                                    Some header.SelfTypeId
                                else
                                    None
                            | ParameterRoot index -> explicitParameterTypes |> List.tryItem index
                            | ResultRoot -> Some resultType

                        typeId
                        |> Option.exists (fun typeId -> (validateBoundaryPath state bindInitializer) typeId path)

                    let relationResult =
                        bindFunctionRelations
                            syntax.Receiver
                            syntax.Parameters
                            validatePath
                            (fun name -> InterfaceBinding.tryRelation draft name)
                            syntax.Effects

                    InterfaceBinding.finishMethod draft method' relationResult

        let constraints =
            (resolveConstraints state bindInitializer) (InterfaceBinding.substitution draft) header.Syntax.Constraints

        let completed =
            InterfaceBinding.completeDeclaration
                draft
                state.Builtins
                state.RawFfiPackage
                state.ModuleName
                state.CanonicalStdAuthority
                constraints

        let dependencyProblems = state.Errors |> Seq.skip firstProblem |> Seq.toList

        if state.Errors.Count > firstProblem then
            state.Errors.RemoveRange(firstProblem, state.Errors.Count - firstProblem)

        InterfaceBinding.finishDeclaration draft completed dependencyProblems

    and withAssociatedTypes
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        substitution
        constraints
        =
        let projections =
            constraints
            |> List.collect (fun (constraint': SemanticConstraint) ->
                let items =
                    match
                        Map.tryFind constraint'.InterfaceId (InterfaceBinding.headers state.InterfaceCompletions)
                    with
                    | Some header ->
                        match (completeInterface state bindInitializer) header with
                        | Ok definition -> definition.AssociatedTypes
                        | Error problems ->
                            state.Errors.AddRange problems
                            []
                    | None ->
                        Map.tryFind constraint'.InterfaceId (InterfaceBinding.definitions state.InterfaceCompletions)
                        |> Option.map _.AssociatedTypes
                        |> Option.defaultValue []

                InterfaceBinding.associatedScopeCandidates substitution constraint' items)
            |> List.groupBy fst

        (substitution, projections)
        ||> List.fold (fun names (name, candidates) ->
            match candidates |> List.map snd |> List.distinct with
            | [ slot, arguments ] ->
                Map.add name ((requestApplicationCore state bindInitializer) (AssociatedTemplate slot) arguments) names
            | _ -> names)

    and declarationTrustedPrimitive
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (declaration: FunctionDeclaration)
        =
        declaration.Syntax.Name
        |> Option.bind (fun name ->
            (match declaration.Owner with
             | Some owner -> Ffi.trustedMemberKey state.RawFfiPackage state.ModuleName owner.Name name.Text
             | None -> Ffi.trustedFunctionKey state.RawFfiPackage state.ModuleName name.Text)
            |> (trustedPrimitive state))

    and bindFunctionDeclaration
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (declaration: FunctionDeclaration)
        : Result<FunctionHeader, Diagnostic list> =
        let firstProblem = state.Errors.Count
        let draft = FunctionSignatures.prepareDeclaration state.Tree declaration
        let mutable completedHeader = None
        let owner = declaration.Owner
        let syntax = declaration.Syntax

        let ownerTypeId =
            owner
            |> Option.map (fun owner ->
                if owner.Parameters.IsEmpty then
                    owner.TypeId
                else
                    (requestApplicationCore state bindInitializer)
                        (DeclaredTemplate owner.TypeId)
                        (owner.Parameters |> List.map _.TypeId))

        let explicitSubstitution = FunctionSignatures.explicitSubstitution draft ownerTypeId

        for index, (parameter: ParameterSyntax) in syntax.Parameters |> List.indexed do
            if FunctionSignatures.isCapabilityWitness state.Names.InterfacesByName parameter then

                let resolved =
                    (resolveInterfaceType state bindInitializer) Map.empty explicitSubstitution parameter.Type

                state.Context <-
                    FunctionSignatures.admitCapabilityWitness draft state.TypeCatalog index resolved state.Context

        let parameters = FunctionSignatures.parameters draft
        let mutable substitution = explicitSubstitution
        let capabilityTypes = FunctionSignatures.capabilityTypes draft

        let allocate () =
            declaration.FunctionId, declaration.BodyId

        let trusted = (declarationTrustedPrimitive state bindInitializer) declaration
        FunctionSignatures.validateDeclaration draft state.RawFfiAuthorized trusted

        let resolveResultType syntax =
            FunctionSignatures.prepareResultType state.Tree parameters.IsEmpty syntax
            |> Result.bind (function
                | FunctionSignatures.ResolvedDeclarationType typeId -> Ok typeId
                | FunctionSignatures.OrdinaryDeclarationType ordinary ->
                    (resolveType state bindInitializer) Map.empty substitution ordinary
                | FunctionSignatures.InterfaceDeclarationType boundary ->
                    (resolveInterfaceType state bindInitializer) Map.empty substitution boundary
                    |> Result.bind (fun (interface', arguments) ->
                        (findInterfaceDefinition state bindInitializer) boundary.Range interface'.InterfaceId
                        |> Result.bind (fun semanticInterface ->
                            let result, next =
                                DeclarationContracts.admitOpaque
                                    state.BoundaryContracts
                                    state.Tree
                                    boundary.Range
                                    semanticInterface
                                    interface'
                                    arguments
                                    state.Context

                            state.Context <- next
                            result)))

        let resolveParameterType syntax =
            FunctionSignatures.prepareParameterType state.Tree parameters.IsEmpty capabilityTypes syntax
            |> Result.bind (function
                | FunctionSignatures.ResolvedDeclarationType typeId -> Ok typeId
                | FunctionSignatures.OrdinaryDeclarationType ordinary ->
                    (resolveType state bindInitializer) Map.empty substitution ordinary
                | FunctionSignatures.InterfaceDeclarationType boundary ->
                    (resolveInterfaceType state bindInitializer) Map.empty substitution boundary
                    |> Result.bind (fun (interfaceHeader, arguments) ->
                        (findInterfaceDefinition state bindInitializer) boundary.Range interfaceHeader.InterfaceId
                        |> Result.bind (fun interface' ->
                            let result, next =
                                DeclarationContracts.admitErased
                                    state.BoundaryContracts
                                    state.Tree
                                    boundary.Range
                                    (DeclarationIndex.applicationsById state.SourceApplications)
                                    interface'
                                    interfaceHeader
                                    arguments
                                    state.Context

                            state.Context <- next
                            result)))

        match (resolveConstraints state bindInitializer) substitution syntax.Constraints with
        | Error problem -> FunctionSignatures.addProblem draft problem
        | Ok constraints ->
            let constraints = FunctionSignatures.withCapabilityConstraints draft constraints

            substitution <- (withAssociatedTypes state bindInitializer) substitution constraints

            match
                bindHeader
                    state.Tree
                    state.Builtins.I32
                    trusted
                    ownerTypeId
                    None
                    parameters
                    constraints
                    resolveParameterType
                    resolveResultType
                    (validateBoundaryPath state bindInitializer)
                    allocate
                    syntax
            with
            | Ok header ->
                completedHeader <- Some header

                DeclarationContracts.attachOpaqueFunction state.BoundaryContracts header.ResultType header.FunctionId
            | Error problem -> FunctionSignatures.addProblem draft problem

        let dependencyProblems = state.Errors |> Seq.skip firstProblem |> Seq.toList

        if state.Errors.Count > firstProblem then
            state.Errors.RemoveRange(firstProblem, state.Errors.Count - firstProblem)

        FunctionSignatures.finishDeclaration draft completedHeader dependencyProblems

    and completeSignature
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (declaration: FunctionDeclaration)
        =
        match FunctionSignatures.beginSignature state.FunctionSignatures state.Tree declaration with
        | Some result -> result
        | None ->
            try
                (bindFunctionDeclaration state bindInitializer) declaration
                |> FunctionSignatures.finishSignature state.FunctionSignatures declaration.FunctionId
            finally
                FunctionSignatures.leaveSignature state.FunctionSignatures declaration.FunctionId

    and substituteType
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        substitution
        visiting
        typeId
        =
        TypeNormalization.substitute state.Normalization state.Context substitution visiting typeId
        |> (finishNormalization state)

    and materializeApplication
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        application
        =
        if not (TypeDefinitions.hasApplication state.ApplicationDefinitions application.TypeId) then
            match application.Template with
            | ParameterTemplate _
            | AssociatedTemplate _ -> ()
            | BuiltinTemplate builtin ->
                TypeDefinitions.completeBuiltinApplication
                    state.ApplicationDefinitions
                    (SemanticTypeCatalog.fixedArrays state.TypeCatalog)
                    application
                    builtin
            | DeclaredTemplate applicationTemplate when
                TypeDefinitions.nominalFailed state.TypeDefinitions applicationTemplate
                ->
                ()
            | DeclaredTemplate applicationTemplate ->
                let template = TypeDefinitions.template state.TypeDefinitions applicationTemplate

                let substitution, draft =
                    TypeDefinitions.prepareMaterialization
                        ((DeclarationIndex.templatesById state.SourceTemplates)[applicationTemplate]).Parameters
                        application

                let cloneField field =
                    let fieldId, next =
                        TypeDefinitions.prepareMaterializedField draft field state.Context

                    state.Context <- next

                    { field with
                        FieldId = fieldId
                        Type =
                            (substituteType state bindInitializer)
                                substitution
                                (Set.singleton applicationTemplate)
                                field.Type }

                let fields = template.Fields |> List.map cloneField

                let cases =
                    template.Cases
                    |> List.map (fun case ->
                        let caseId, next = TypeDefinitions.prepareMaterializedCase draft case state.Context

                        state.Context <- next

                        { case with
                            CaseId = caseId
                            Fields = case.Fields |> List.map cloneField })

                TypeDefinitions.publishMaterializedMappings draft

                TypeDefinitions.addApplication
                    state.ApplicationDefinitions
                    (application.TypeId,
                     { template with
                         TypeId = application.TypeId
                         Kind =
                             match template.Kind with
                             | OpaqueType representation ->
                                 OpaqueType(
                                     (substituteType state bindInitializer)
                                         substitution
                                         (Set.singleton applicationTemplate)
                                         representation
                                 )
                             | kind -> kind
                         Fields = fields
                         Cases = cases })

    and findDefinition (state: State) (bindInitializer: InitializerRequest -> InitializerBindingResult) typeId =
        (if (DeclarationIndex.applicationsById state.SourceApplications).ContainsKey typeId then
             Ok None
         else
             (findNominalDefinition state bindInitializer) typeId)
        |> Result.bind (function
            | Some definition -> Ok(Some definition)
            | None ->
                match TypeDefinitions.tryApplication state.ApplicationDefinitions typeId with
                | true, definition -> Ok(Some definition)
                | _ ->
                    match (DeclarationIndex.applicationsById state.SourceApplications).TryGetValue typeId with
                    | true, application ->
                        let completion =
                            match application.Template with
                            | DeclaredTemplate header when state.Names.LocalTypeIds.Contains header ->
                                (completeNominal state bindInitializer) (
                                    (DeclarationIndex.templatesById state.SourceTemplates)[header]
                                )
                                |> Result.map ignore
                            | _ -> Ok()

                        completion
                        |> Result.map (fun () ->
                            (materializeApplication state bindInitializer) application

                            match TypeDefinitions.tryApplication state.ApplicationDefinitions typeId with
                            | true, definition -> Some definition
                            | _ -> None)
                    | _ ->
                        Seq.concat
                            [ (SemanticTypeCatalog.foreignDefinitions state.TypeCatalog)
                              (SemanticTypeCatalog.callableDefinitions state.TypeCatalog)
                              (SemanticTypeCatalog.tupleDefinitions state.TypeCatalog)
                              state.SyntheticTypes ]
                        |> Seq.tryFind (fun definition -> definition.TypeId = typeId)
                        |> Option.orElseWith (fun () ->
                            match DeclarationContracts.tryErased state.BoundaryContracts typeId with
                            | true, draft -> Some(DeclarationContracts.definitionForErased draft)
                            | _ -> None)
                        |> Ok)

    and isRepresentedType (state: State) (bindInitializer: InitializerRequest -> InitializerBindingResult) typeId =
        TypeDefinitions.hasNominalRepresentation
            state.Names.LocalTypeIds
            state.ImportedDefinitionsById
            state.TypeDefinitions
            (DeclarationIndex.applicationsById state.SourceApplications)
            typeId
        || DeclarationContracts.hasErased state.BoundaryContracts typeId
        || TypeDefinitions.hasStructuralRepresentation
            (SemanticTypeCatalog.foreignDefinitions state.TypeCatalog)
            (SemanticTypeCatalog.callableDefinitions state.TypeCatalog)
            (SemanticTypeCatalog.tupleDefinitions state.TypeCatalog)
            typeId

    and isMustDrop (state: State) (bindInitializer: InitializerRequest -> InitializerBindingResult) _ typeId =
        OwnershipObligations.requiresCleanup
            (fun typeId ->
                (match (findDefinition state bindInitializer) typeId with
                 | Ok definition -> definition
                 | Error problems ->
                     state.Errors.AddRange problems
                     None)
                |> Option.map TypeDefinitions.cleanupAggregate)
            typeId

    and crossingFacts (state: State) (bindInitializer: InitializerRequest -> InitializerBindingResult) typeId =
        Concurrency.queryCrossingFacts
            state.CrossingState
            (TypeDefinitions.crossingBuiltin state.Builtins)
            (fun typeId ->
                (findDefinition state bindInitializer) typeId
                |> Result.map (
                    TypeDefinitions.crossingShape (SemanticTypeCatalog.fixedArrays state.TypeCatalog) typeId
                ))
            typeId
        |> function
            | Ok facts -> facts
            | Error problems ->
                state.Errors.AddRange problems
                Set.empty

    and requireFfiValue (state: State) (bindInitializer: InitializerRequest -> InitializerBindingResult) typeId =
        FfiBinding.requireValue
            state.Builtins
            (fun typeId ->
                match (findDefinition state bindInitializer) typeId with
                | Ok definition -> definition
                | Error problems ->
                    state.Errors.AddRange problems
                    None)
            (fun typeId ->
                (SemanticTypeCatalog.fixedArrays state.TypeCatalog)
                |> Seq.tryFind (fun array -> array.TypeId = typeId))
            typeId

    and completeExtern
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (header: FunctionHeader)
        =
        match FunctionSignatures.beginExtern state.ExternCompletions state.Tree header with
        | Some result -> result
        | None ->
            try
                (bindExternDeclaration state bindInitializer) header
                |> FunctionSignatures.finishExtern state.ExternCompletions header.FunctionId
            finally
                FunctionSignatures.leaveExtern state.ExternCompletions header.FunctionId

    and findFfiFunction (state: State) (bindInitializer: InitializerRequest -> InitializerBindingResult) functionId =
        match
            state.Imports.Functions
            |> List.tryFind (fun function' -> function'.FunctionId = functionId)
        with
        | Some function' -> Some function'
        | None ->
            state.FunctionDeclarations
            |> Seq.tryFind (fun declaration ->
                declaration.FunctionId = functionId
                && (declaration.Syntax.Attributes
                    |> List.exists (fun attribute -> attribute.Text = "extern")))
            |> Option.bind (fun declaration ->
                match
                    (completeSignature state bindInitializer) declaration
                    |> Result.bind (completeExtern state bindInitializer)
                with
                | Ok function' -> Some function'
                | Error problems ->
                    state.Errors.AddRange problems
                    None)

    and bindExternDeclaration
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (header: FunctionHeader)
        =
        let firstProblem = state.Errors.Count

        DeclarationContracts.externHeaderProblems state.Tree state.ModuleLink header
        |> state.Errors.AddRange

        for index, parameterType in header.ParameterTypes |> List.indexed do
            let result = (requireFfiValue state bindInitializer) parameterType

            DeclarationContracts.externParameterProblem state.Tree header index result
            |> Option.iter state.Errors.Add

        let result = (requireFfiValue state bindInitializer) header.ResultType

        DeclarationContracts.externResultProblem state.Tree header result
        |> Option.iter state.Errors.Add

        DeclarationContracts.externConventionProblem state.Tree header
        |> Option.iter state.Errors.Add

        let bound =
            FunctionSignatures.externHeader state.ModuleName state.ModuleLink state.RawFfiAuthorized header

        if state.Errors.Count = firstProblem then
            Ok bound
        else
            let problems = state.Errors |> Seq.skip firstProblem |> Seq.toList
            state.Errors.RemoveRange(firstProblem, state.Errors.Count - firstProblem)
            Error problems

    and containsCompletedType
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        needle
        typeId
        =
        match TypeDefinitions.tryContainment state.TypeContainment needle typeId with
        | true, result -> result
        | _ ->
            let firstProblem = state.Errors.Count

            let result, completed =
                SemanticTypeGraph.containsWithWork
                    (fun () -> TypeDefinitions.tickContainment state.TypeContainment)
                    (fun current ->
                        match TypeDefinitions.tryContainment state.TypeContainment needle current with
                        | true, result -> Some result
                        | _ -> None)
                    (fun current ->
                        let definition =
                            match (findDefinition state bindInitializer) current with
                            | Ok definition -> definition
                            | Error problems ->
                                state.Errors.AddRange problems
                                None

                        TypeDefinitions.completedChildren
                            (DeclarationIndex.applicationsById state.SourceApplications)
                            (SemanticTypeCatalog.fixedArrays state.TypeCatalog)
                            definition
                            current)
                    needle
                    typeId

            if state.Errors.Count = firstProblem then
                for current, value in completed do
                    TypeDefinitions.cacheContainment state.TypeContainment needle current value

            result

    and tryDeclarationDefinition
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        typeId
        =
        match (findNominalDefinition state bindInitializer) typeId with
        | Error problems ->
            state.Errors.AddRange problems
            None
        | Ok definition ->
            definition
            |> Option.orElseWith (fun () ->
                Seq.concat
                    [ (SemanticTypeCatalog.foreignDefinitions state.TypeCatalog)
                      (SemanticTypeCatalog.callableDefinitions state.TypeCatalog)
                      (SemanticTypeCatalog.tupleDefinitions state.TypeCatalog) ]
                |> Seq.tryFind (fun definition -> definition.TypeId = typeId))

    and tryObligationDefinition
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        typeId
        =
        (match TypeDefinitions.builtinObligation state.Builtins typeId with
         | TypeDefinitions.ObligationDefinition definition -> definition
         | TypeDefinitions.ObligationDeclaration requested -> (tryDeclarationDefinition state bindInitializer) requested)
        |> Option.orElseWith (fun () -> TypeDefinitions.tryStructuralObligation state.TypeCatalog typeId)
        |> Option.orElseWith (fun () ->
            match (DeclarationIndex.applicationsById state.SourceApplications).TryGetValue typeId with
            | true, application ->
                match TypeDefinitions.applicationObligation state.Builtins typeId application with
                | TypeDefinitions.ObligationDefinition definition -> definition
                | TypeDefinitions.ObligationDeclaration template ->
                    (tryDeclarationDefinition state bindInitializer) template
                    |> Option.map (fun templateDefinition ->
                        let substitution =
                            List.zip
                                ((DeclarationIndex.templatesById state.SourceTemplates)[template]).Parameters
                                application.Arguments
                            |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                            |> Map.ofList

                        let substitute =
                            (substituteType state bindInitializer) substitution (Set.singleton template)

                        let fields =
                            templateDefinition.Fields
                            |> List.map (fun field ->
                                { field with
                                    Type = substitute field.Type })

                        let cases =
                            templateDefinition.Cases
                            |> List.map (fun case ->
                                { case with
                                    Fields =
                                        case.Fields
                                        |> List.map (fun field ->
                                            { field with
                                                Type = substitute field.Type }) })

                        { templateDefinition with
                            TypeId = typeId
                            Kind =
                                match templateDefinition.Kind with
                                | OpaqueType representation -> OpaqueType(substitute representation)
                                | kind -> kind
                            Fields = fields
                            Cases = cases })
            | _ -> None)

    and isAllocatorImplementation
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        visiting
        typeId
        =
        match DeclarationContracts.tryAllocatorResult state.Builtins visiting typeId with
        | Some result -> result
        | None ->
            (tryDeclarationDefinition state bindInitializer) typeId
            |> Option.bind DeclarationContracts.allocatorRepresentation
            |> Option.exists (fun representation ->
                (isAllocatorImplementation state bindInitializer) (Set.add typeId visiting) representation)

    and resolveTypeExpression
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constantScope
        substitution
        expression
        =
        match expression with
        | NameExpression name -> (resolveName state bindInitializer) constantScope substitution name []
        | BracketExpression(NameExpression name, arguments, _) ->
            (resolveName state bindInitializer) constantScope substitution name (arguments |> List.map _.Tokens)
        | _ ->
            Error(
                diagnostic
                    "SEM079"
                    state.Tree
                    (expressionRange expression)
                    "bracket suffix is neither a generic application nor an index"
            )

    and findFunctionHeader (state: State) (bindInitializer: InitializerRequest -> InitializerBindingResult) name =
        match Map.tryFind name state.FunctionDeclarationsByName with
        | Some declaration ->
            match (completeSignature state bindInitializer) declaration with
            | Ok header -> Ok(Some header)
            | Error(problem :: _) -> Error problem
            | Error [] -> invalidOp "signature completion omitted its diagnostic"
        | None -> Ok(Map.tryFind name state.ImportedFunctionHeadersByName)

    and declaredOwnerId (state: State) (bindInitializer: InitializerRequest -> InitializerBindingResult) owner =
        match (DeclarationIndex.applicationsById state.SourceApplications).TryGetValue owner with
        | true, { Template = DeclaredTemplate header } -> header
        | _ -> owner

    and findDeclaredOwnedHeader
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        hasReceiver
        owner
        name
        =
        let ownerId = (declaredOwnerId state bindInitializer) owner

        state.FunctionDeclarations
        |> Seq.tryFind (fun declaration ->
            declaration.Owner |> Option.exists (fun header -> header.TypeId = ownerId)
            && declaration.Syntax.Receiver.IsSome = hasReceiver
            && (declaration.Syntax.Name |> Option.exists (fun token -> token.Text = name)))
        |> function
            | None -> Ok None
            | Some declaration ->
                match (completeSignature state bindInitializer) declaration with
                | Ok header -> Ok(Some header)
                | Error(problem :: _) -> Error problem
                | Error [] -> invalidOp "signature completion omitted its diagnostic"

    and validateCleanupGroup
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        owner
        (values: FunctionHeader list)
        =
        let firstProblem = state.Errors.Count
        let draft = DeclarationContracts.prepareCleanupGroup state.Tree values

        for cleanup in values do
            let ownerAdmitted =
                owner |> Option.map ((isMustDrop state bindInitializer) Set.empty)

            DeclarationContracts.finishCleanupMember draft state.Builtins.Unit cleanup ownerAdmitted

        let dependencyProblems =
            if state.Errors.Count > firstProblem then
                let captured = state.Errors |> Seq.skip firstProblem |> Seq.toArray
                state.Errors.RemoveRange(firstProblem, state.Errors.Count - firstProblem)
                captured
            else
                [||]

        DeclarationContracts.finishCleanupGroup draft dependencyProblems

    and completeDeclaredCleanups
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        owner
        =
        let ownerId = (declaredOwnerId state bindInitializer) owner

        state.FunctionDeclarations
        |> Seq.filter (fun declaration ->
            (declaration.Owner |> Option.exists (fun header -> header.TypeId = ownerId))
            && (declaration.Syntax.Attributes
                |> List.exists (fun attribute -> attribute.Text = "cleanup")))
        |> Seq.fold
            (fun result declaration ->
                result
                |> Result.bind (fun completed ->
                    match (completeSignature state bindInitializer) declaration with
                    | Ok header -> Ok(header :: completed)
                    | Error(problem :: _) -> Error problem
                    | Error [] -> invalidOp "signature completion omitted its diagnostic"))
            (Ok [])
        |> Result.map List.rev
        |> Result.bind (fun completed ->
            let declaredOwner = completed |> List.tryHead |> Option.bind _.OwnerTypeId

            (validateCleanupGroup state bindInitializer) declaredOwner completed
            |> Result.mapError (function
                | problem :: _ -> problem
                | [] -> invalidOp "cleanup validation omitted its diagnostic")
            |> Result.map (fun () -> completed))

    and completeCollectionCleanup
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (definition: SemanticTypeDefinition)
        =
        if not (state.CollectionCleanupHeaders.Exists(fun header -> header.OwnerTypeId = Some definition.TypeId)) then
            let firstProblem = state.Errors.Count

            let payload, operation, cleanupName, required =
                match definition.Kind with
                | ListType payload
                | OwnedArrayType payload ->
                    Some payload,
                    BoundListDischargeRemaining,
                    "DischargeRemaining",
                    (isMustDrop state bindInitializer) Set.empty payload
                | SmallListType(payload, _, _) ->
                    Some payload,
                    BoundSmallListDischargeRemaining,
                    "DischargeRemaining",
                    (isMustDrop state bindInitializer) Set.empty payload
                | SharedType payload -> Some payload, BoundSharedRelease, "Release", true
                | WeakType payload -> Some payload, BoundWeakRelease, "Release", true
                | SmallListIteratorType representation ->
                    match (findDefinition state bindInitializer) representation with
                    | Ok(Some { Kind = SmallListType(payload, _, _) }) ->
                        Some payload,
                        BoundSmallListDischargeRemaining,
                        "DischargeRemaining",
                        (isMustDrop state bindInitializer) Set.empty payload
                    | Error problems ->
                        state.Errors.AddRange problems
                        None, BoundSmallListDischargeRemaining, "DischargeRemaining", false
                    | _ -> None, BoundSmallListDischargeRemaining, "DischargeRemaining", false
                | _ -> None, BoundSmallListDischargeRemaining, "DischargeRemaining", false

            match payload with
            | Some _ when required && state.Errors.Count = firstProblem ->
                let functionId, next = SemanticContext.addFunction state.Context
                state.Context <- next
                let bodyId, next = SemanticContext.addBody state.Context
                state.Context <- next
                let ownerLocal, next = SemanticContext.addLocal state.Context
                state.Context <- next
                let returnLocal, next = SemanticContext.addLocal state.Context
                state.Context <- next
                let range = definition.Origin

                let cleanupToken =
                    { Kind = Identifier
                      Text = cleanupName
                      Range = range }

                let syntax =
                    { FunctionSignatures.emptySyntax () with
                        Attributes =
                            if required then
                                [ { Kind = Identifier
                                    Text = "cleanup"
                                    Range = range } ]
                            else
                                []
                        Name = Some cleanupToken
                        Receiver = Some Take
                        DeclarationOnly = false
                        Range = range }

                let parameter =
                    { LocalId = ownerLocal
                      Name = "self"
                      Role = Ordinary
                      Mode = Take
                      Type = definition.TypeId
                      Origin = range }

                let header =
                    { Syntax = syntax
                      FunctionId = functionId
                      BodyId = bodyId
                      Name = cleanupName
                      Exported = true
                      CExported = false
                      ConcurrencyPrimitive = None
                      RuntimeLinkRole = None
                      CompilerPrimitive = None
                      OwnerTypeId = Some definition.TypeId
                      ConformanceId = None
                      IsCleanup = required
                      HasReceiver = true
                      GenericParameters = []
                      GenerativeParameter = None
                      Constraints = []
                      ParameterNames = [ "self" ]
                      ParameterRoles = [ Ordinary ]
                      ParameterModes = [ Take ]
                      ParameterTypes = [ definition.TypeId ]
                      ResultType = state.Builtins.Unit
                      FailureType = None
                      Pure = false
                      NoAlloc = true
                      NonBlocking = false
                      NoPanic = true
                      NoTrap = true
                      DeclaredEffects =
                        { Domains = Set.empty
                          DomainsSpecified = false
                          Blocking = None }
                      ExecutionCeiling = Inferred
                      Relations = RelationDescriptor.independent
                      AccessSummary = AccessSummary.independent }

                let owner =
                    { Kind = BoundLocal ownerLocal
                      Type = definition.TypeId
                      Origin = range }

                let discharge =
                    { Kind =
                        BoundUnary(
                            operation,
                            if required then
                                { Kind = BoundTransfer(true, None, owner)
                                  Type = definition.TypeId
                                  Origin = range }
                            else
                                owner
                        )
                      Type = state.Builtins.Unit
                      Origin = range }

                state.CollectionCleanupHeaders.Add header

                state.CollectionCleanupFunctions.Add
                    { FunctionId = functionId
                      BodyId = bodyId
                      Name = cleanupName
                      Exported = true
                      CExported = false
                      UnsafeCallerObligation = false
                      ConcurrencyPrimitive = None
                      RuntimeLinkRole = None
                      CompilerPrimitive = None
                      OwnerTypeId = Some definition.TypeId
                      ConformanceId = None
                      IsCleanup = required
                      HasReceiver = true
                      Pure = false
                      NoAlloc = true
                      NonBlocking = false
                      Effects = Set.empty
                      Blocking = BlockingUnknown
                      ActualExecution = Direct
                      PublishedExecution = Direct
                      EntersRuntimeHost = false
                      Relations = RelationDescriptor.independent
                      AccessSummary = AccessSummary.independent
                      Parameters = [ parameter ]
                      TakeFailureDispositions = []
                      ResultType = state.Builtins.Unit
                      FailureType = None
                      Body =
                        { ResultType = state.Builtins.Unit
                          FailureType = None
                          Parameters = [ parameter ]
                          Statements =
                            [ BoundExpressionStatement(discharge, range)
                              BoundReturn(
                                  returnLocal,
                                  { Kind = BoundUnitConstant
                                    Type = state.Builtins.Unit
                                    Origin = range },
                                  range
                              ) ] }
                      Origin = range }
            | _ -> ()

    and findOwnedFunctionCandidates
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        hasReceiver
        owner
        name
        =
        (findDeclaredOwnedHeader state bindInitializer) hasReceiver owner name
        |> Result.map (fun declared ->
            Seq.concat
                [ declared |> Option.toList :> seq<FunctionHeader>
                  state.Headers :> seq<FunctionHeader>
                  state.CollectionCleanupHeaders :> seq<FunctionHeader>
                  state.ImportedHeaders :> seq<FunctionHeader>
                  state.ImportedTemplateHeaders :> seq<FunctionHeader> ]
            |> Seq.distinctBy _.FunctionId
            |> Seq.filter (fun candidate ->
                candidate.Name = name
                && candidate.Syntax.Receiver.IsSome = hasReceiver
                && not candidate.GenericParameters.IsEmpty)
            |> Seq.toList)

    and retainedCallbackFinishHeaders
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        ()
        =
        state.FunctionDeclarations
        |> Seq.filter (fun declaration ->
            (declarationTrustedPrimitive state bindInitializer) declaration = Some TrustedRetainedCallbackFinish)
        |> Seq.fold
            (fun result declaration ->
                result
                |> Result.bind (fun completed ->
                    match (completeSignature state bindInitializer) declaration with
                    | Ok header -> Ok(header :: completed)
                    | Error(problem :: _) -> Error problem
                    | Error [] -> invalidOp "signature completion omitted its diagnostic"))
            (Ok [])
        |> Result.map (fun completed ->
            Seq.concat
                [ List.rev completed :> seq<FunctionHeader>
                  state.Headers :> seq<FunctionHeader>
                  state.CollectionCleanupHeaders :> seq<FunctionHeader>
                  state.ImportedTemplateHeaders :> seq<FunctionHeader>
                  state.ImportedHeaders :> seq<FunctionHeader> ]
            |> Seq.choose (fun candidate ->
                candidate.OwnerTypeId
                |> Option.map (fun owner -> (candidate.Syntax.Receiver.IsSome, owner, candidate.Name), candidate))
            |> Seq.distinctBy fst
            |> Seq.choose (fun ((hasReceiver, _, _), target) ->
                if
                    hasReceiver
                    && target.ConcurrencyPrimitive = Some RetainedCallbackFinish
                    && not target.IsCleanup
                    && target.GenericParameters.Length = 2
                then
                    Some target
                else
                    None)
            |> Seq.toList)

    and typeObligationFree (state: State) (bindInitializer: InitializerRequest -> InitializerBindingResult) typeId =
        OwnershipObligations.classifyType
            (SemanticTypeCatalog.parameters state.TypeCatalog
             |> Seq.map _.TypeId
             |> Set.ofSeq)
            (tryObligationDefinition state bindInitializer)
            typeId
        |> OwnershipObligations.isNoopSafe

    and expressionObligationFree
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        expression
        =
        OwnershipObligations.expressionIsNoopSafe
            (SemanticTypeCatalog.parameters state.TypeCatalog
             |> Seq.map _.TypeId
             |> Set.ofSeq)
            (tryObligationDefinition state bindInitializer)
            expression

    and scopedCarrier (state: State) (bindInitializer: InitializerRequest -> InitializerBindingResult) typeId =
        (tryObligationDefinition state bindInitializer) typeId
        |> Option.exists (fun definition ->
            definition.MoveOnlyRoot && definition.MustDropRoot && definition.NoSuspendRoot)

    and scopedCallable (state: State) (bindInitializer: InitializerRequest -> InitializerBindingResult) typeId =
        let pending = Stack<TypeId>()
        let visited = HashSet<TypeId>()
        let mutable found = false
        pending.Push typeId

        while not found && pending.Count > 0 do
            let current = pending.Pop()

            if visited.Add current then
                let scoped, children =
                    (tryObligationDefinition state bindInitializer) current
                    |> DeclarationContracts.scopedCallableShape

                found <- scoped
                children |> List.iter (fun field -> pending.Push field.Type)

        found

    and inferOwnerArguments
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (candidate: FunctionHeader)
        actualOwner
        =
        FunctionApplications.inferOwnerArguments
            state.Builtins
            (DeclarationIndex.applicationsById state.SourceApplications)
            candidate
            actualOwner

    and appliedHeader
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (template: FunctionHeader)
        arguments
        functionId
        bodyId
        =
        let substitution = FunctionApplications.appliedSubstitution template arguments
        let normalize = (substituteType state bindInitializer) substitution Set.empty
        let ownerType = template.OwnerTypeId |> Option.map normalize

        let constraints =
            template.Constraints
            |> List.map (fun value ->
                { value with
                    Subject = normalize value.Subject
                    Arguments = value.Arguments |> List.map normalize })

        let parameterTypes = template.ParameterTypes |> List.map normalize
        let resultType = normalize template.ResultType
        let failureType = template.FailureType |> Option.map normalize

        FunctionApplications.finishAppliedHeader
            template
            functionId
            bodyId
            ownerType
            constraints
            parameterTypes
            resultType
            failureType

    and requestInterfaceFunctionApplication
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (method': SemanticInterfaceMethod)
        arguments
        =
        FunctionApplications.prepareInterfaceApplication state.Tree state.TypeCatalog method' arguments
        |> Result.bind (fun substitution ->
            let resultType =
                (substituteType state bindInitializer) substitution Set.empty method'.ResultType

            if (scopedCallable state bindInitializer) resultType then
                Error(
                    diagnostic
                        "SEM299"
                        state.Tree
                        (TextRange.create 0 0)
                        "scoped callable cannot escape through a function result"
                )
            else
                let functionId, next =
                    FunctionApplications.requestInterface
                        state.FunctionApplications
                        method'.FunctionId
                        arguments
                        state.Context

                state.Context <- next
                Ok functionId)

    and expandInterfaceConstraints
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constraints
        =
        TypeNormalization.expandConstraints state.Normalization state.Context constraints
        |> (finishNormalization state)

    and conformancePrerequisitesSatisfied
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        availableConstraints
        bindings
        constraints
        =
        TypeNormalization.provesPrerequisites
            state.Normalization
            state.Context
            availableConstraints
            bindings
            constraints
        |> (finishNormalization state)

    and hasNominalConformance
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        availableConstraints
        subject
        interfaceId
        interfaceArguments
        =
        ((ConformanceDeclarations.drafts state.ConformanceDeclarations)
         |> Seq.exists (fun conformance ->
             TypeNormalization.matchPattern
                 state.TypeCatalog
                 conformance.TargetTypeId
                 conformance.InterfaceArguments
                 conformance.Interface.InterfaceId
                 subject
                 interfaceArguments
                 interfaceId
                 conformance.Parameters
             |> Option.exists (fun bindings ->
                 (conformancePrerequisitesSatisfied state bindInitializer)
                     availableConstraints
                     bindings
                     conformance.Constraints)))
        || (state.Imports.Conformances
            |> List.exists (fun conformance ->
                TypeNormalization.matchPattern
                    state.TypeCatalog
                    conformance.TargetTypeId
                    conformance.InterfaceArguments
                    conformance.InterfaceId
                    subject
                    interfaceArguments
                    interfaceId
                    conformance.Parameters
                |> Option.exists (fun bindings ->
                    (conformancePrerequisitesSatisfied state bindInitializer)
                        availableConstraints
                        bindings
                        conformance.Constraints)))

    and ensureDefaultNoopConformance
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        interfaceId
        arguments
        (payloadEvidence: BoundExpression list)
        =
        let payloadAdmitted =
            match arguments with
            | [ payload ] ->
                match (tryObligationDefinition state bindInitializer) payload with
                | Some { Kind = CallableType _ } ->
                    not payloadEvidence.IsEmpty
                    && (payloadEvidence |> List.forall (expressionObligationFree state bindInitializer))
                | _ -> (typeObligationFree state bindInitializer) payload
            | _ -> false

        let admitted, next =
            ConformanceDeclarations.admitDefault
                state.ConformanceDeclarations
                state.Normalization
                state.Builtins
                (InterfaceBinding.definitions state.InterfaceCompletions)
                state.Imports.Conformances
                interfaceId
                arguments
                payloadAdmitted
                state.Context

        state.Context <- next
        admitted

    and requestFunctionApplicationWithConstraints
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        availableConstraints
        (template: FunctionHeader)
        arguments
        =
        let availableConstraints =
            (expandInterfaceConstraints state bindInitializer) availableConstraints

        let kindMismatch =
            FunctionApplications.kindMismatch state.TypeCatalog template.GenericParameters arguments

        let allocatorArgumentsAdmitted =
            List.zip template.GenericParameters arguments
            |> List.forall (fun (parameter, argument) ->
                not ((isAllocatorImplementation state bindInitializer) Set.empty argument)
                || FunctionApplications.allowsAllocatorArgument template parameter)

        let preparedArguments =
            match FunctionApplications.kindProblem state.Tree state.TypeCatalog template kindMismatch with
            | Some problem -> Error problem
            | None ->
                let hasAllocator =
                    arguments
                    |> List.exists ((isAllocatorImplementation state bindInitializer) Set.empty)

                FunctionApplications.prepareSourceArguments
                    state.Tree
                    (DeclarationIndex.applicationsById state.SourceApplications)
                    template
                    arguments
                    hasAllocator
                    allocatorArgumentsAdmitted

        match preparedArguments with
        | Error problem -> Error problem
        | Ok substitution ->
            let invalidDefaultNoop =
                template.Constraints
                |> List.tryFind (fun constraint' ->
                    let subject =
                        (substituteType state bindInitializer) substitution Set.empty constraint'.Subject

                    if
                        FunctionApplications.isDefaultNoopSubject
                            state.InterfaceCompletions
                            state.Builtins
                            subject
                            constraint'.InterfaceId

                    then
                        let interfaceArguments =
                            constraint'.Arguments
                            |> List.map ((substituteType state bindInitializer) substitution Set.empty)

                        state.DefaultNoopEvidence.IsSome
                        && not (
                            (ensureDefaultNoopConformance state bindInitializer)
                                constraint'.InterfaceId
                                interfaceArguments
                                (FunctionApplications.defaultNoopPayloadEvidence
                                    template
                                    state.DefaultNoopEvidence
                                    constraint')
                        )
                    else
                        false)

            match invalidDefaultNoop with
            | Some _ -> Error(FunctionApplications.missingDefaultNoopProblem state.Tree template)
            | None ->
                let unsatisfied =
                    template.Constraints
                    |> List.tryFind (fun constraint' ->
                        let subject =
                            (substituteType state bindInitializer) substitution Set.empty constraint'.Subject

                        let interfaceArguments =
                            constraint'.Arguments
                            |> List.map ((substituteType state bindInitializer) substitution Set.empty)

                        let defaultNoopWitness =
                            FunctionApplications.isDefaultNoopSubject
                                state.InterfaceCompletions
                                state.Builtins
                                subject
                                constraint'.InterfaceId

                        let nominallySatisfied =
                            if defaultNoopWitness then
                                state.DefaultNoopEvidence.IsNone
                                || (ensureDefaultNoopConformance state bindInitializer)
                                    constraint'.InterfaceId
                                    interfaceArguments
                                    (FunctionApplications.defaultNoopPayloadEvidence
                                        template
                                        state.DefaultNoopEvidence
                                        constraint')
                            else
                                (hasNominalConformance state bindInitializer)
                                    availableConstraints
                                    subject
                                    constraint'.InterfaceId
                                    interfaceArguments

                        let allocatorSatisfied =
                            constraint'.InterfaceId = BuiltinProtocolIdentity.allocatorInterfaceId
                            && (isAllocatorImplementation state bindInitializer) Set.empty subject
                            && interfaceArguments.IsEmpty

                        not (
                            FunctionApplications.constraintSatisfied
                                availableConstraints
                                subject
                                constraint'.InterfaceId
                                interfaceArguments
                                allocatorSatisfied
                                nominallySatisfied
                        ))

                match unsatisfied with
                | Some constraint' ->
                    let subject =
                        (substituteType state bindInitializer) substitution Set.empty constraint'.Subject

                    let defaultNoopMissing =
                        FunctionApplications.isDefaultNoopSubject
                            state.InterfaceCompletions
                            state.Builtins
                            subject
                            constraint'.InterfaceId


                    Error(
                        FunctionApplications.constraintProblem
                            state.Tree
                            template
                            constraint'.InterfaceId
                            defaultNoopMissing
                    )
                | None ->
                    match
                        FunctionApplications.tryHeader state.FunctionApplications (template.FunctionId, arguments)
                    with
                    | true, application -> Ok application
                    | _ ->
                        let functionId, next = SemanticContext.addFunction state.Context
                        state.Context <- next
                        let bodyId, next = SemanticContext.addBody state.Context
                        state.Context <- next

                        let application =
                            (appliedHeader state bindInitializer) template arguments functionId bodyId

                        let scopedResultEscapes =
                            (scopedCallable state bindInitializer) application.ResultType
                            && not (
                                template.Syntax.DeclarationOnly
                                && (scopedCarrier state bindInitializer) application.ResultType
                            )

                        FunctionApplications.finishSourceApplication
                            state.Tree
                            state.FunctionApplications
                            template
                            arguments
                            functionId
                            bodyId
                            application
                            scopedResultEscapes

    and requestFunctionApplication
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        template
        arguments
        =
        (requestFunctionApplicationWithConstraints state bindInitializer) [] template arguments

    and resolveFunctionExpression
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constantScope
        availableConstraints
        substitution
        expression
        =
        match expression with
        | NameExpression name ->
            match (findFunctionHeader state bindInitializer) name.Text with
            | Error problem -> Error problem
            | Ok(Some header) when header.GenericParameters.IsEmpty -> Ok header
            | Ok(Some _) ->
                Error(
                    diagnostic "SEM083" state.Tree name.Range $"generic function '{name.Text}' requires type arguments"
                )
            | Ok None -> Error(diagnostic "SEM017" state.Tree name.Range $"unknown function '{name.Text}'")
        | BracketExpression(NameExpression name, arguments, _) ->
            match (findFunctionHeader state bindInitializer) name.Text with
            | Error problem -> Error problem
            | Ok None -> Error(diagnostic "SEM017" state.Tree name.Range $"unknown function '{name.Text}'")
            | Ok(Some header) when header.GenericParameters.IsEmpty ->
                Error(diagnostic "SEM075" state.Tree name.Range $"function '{name.Text}' is not generic")
            | Ok(Some header) when header.GenerativeParameter.IsSome ->
                Error(
                    diagnostic
                        "SEM309"
                        state.Tree
                        name.Range
                        $"generative function '{name.Text}' cannot be constructed as a function address"
                )
            | Ok(Some header) when
                (FunctionSignatures.sourceGenericParameters header |> List.length)
                <> arguments.Length
                ->
                Error(
                    diagnostic
                        "SEM076"
                        state.Tree
                        name.Range
                        $"function '{name.Text}' expects {FunctionSignatures.sourceGenericParameters header |> List.length} arguments, found {arguments.Length}"
                )
            | Ok(Some header) ->
                let sourceParameters = FunctionSignatures.sourceGenericParameters header

                arguments
                |> List.map (_.Tokens >> (resolveTokens state bindInitializer) constantScope substitution)
                |> TypeSyntaxBinding.collectResults
                |> Result.bind (fun arguments ->
                    let supplied =
                        List.zip sourceParameters arguments
                        |> List.map (fun ((_, parameter), argument) -> parameter.TypeId, argument)

                    if sourceParameters.Length = header.GenericParameters.Length then
                        (requestFunctionApplicationWithConstraints state bindInitializer)
                            availableConstraints
                            header
                            arguments
                    else
                        let substitution = supplied |> Map.ofList

                        Ok
                            { header with
                                OwnerTypeId =
                                    header.OwnerTypeId
                                    |> Option.map ((substituteType state bindInitializer) substitution Set.empty)
                                ParameterTypes =
                                    header.ParameterTypes
                                    |> List.map ((substituteType state bindInitializer) substitution Set.empty)
                                ResultType =
                                    (substituteType state bindInitializer) substitution Set.empty header.ResultType
                                FailureType =
                                    header.FailureType
                                    |> Option.map ((substituteType state bindInitializer) substitution Set.empty) })
        | _ -> Error(diagnostic "SEM031" state.Tree (expressionRange expression) "call target must be a function name")

    and resolvePartialArguments
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constantScope
        substitution
        (name: Token)
        header
        arguments
        =
        let sourceParameters = FunctionSignatures.sourceGenericParameters header

        let rec bind remaining nextPosition labeled assigned =
            match remaining with
            | [] ->
                Ok(
                    header,
                    [ 0 .. header.GenericParameters.Length - 1 ]
                    |> List.map (fun index -> Map.tryFind index assigned)
                )
            | item :: rest ->
                match item.Tokens with
                | [ placeholder ] when placeholder.Kind = Identifier && placeholder.Text = "_" ->
                    if nextPosition >= sourceParameters.Length then
                        Error(
                            diagnostic
                                "SEM076"
                                state.Tree
                                item.Range
                                $"function '{name.Text}' expects {sourceParameters.Length} generic arguments"
                        )
                    else
                        bind rest (nextPosition + 1) labeled assigned
                | label :: colon :: value when label.Kind = Identifier && colon.Kind = Colon && not value.IsEmpty ->
                    match
                        sourceParameters
                        |> List.tryFind (fun (_, parameter) -> parameter.Name = label.Text)
                    with
                    | None ->
                        Error(
                            diagnostic
                                "SEM229"
                                state.Tree
                                label.Range
                                $"unknown generic parameter '{label.Text}' on function '{name.Text}'"
                        )
                    | Some(index, _) when Map.containsKey index assigned ->
                        Error(
                            diagnostic
                                "SEM230"
                                state.Tree
                                label.Range
                                $"generic parameter '{label.Text}' is supplied more than once"
                        )
                    | Some(index, _) ->
                        (resolveTokens state bindInitializer) constantScope substitution value
                        |> Result.bind (fun argument -> bind rest nextPosition true (Map.add index argument assigned))
                | _ when labeled ->
                    Error(
                        diagnostic
                            "SEM231"
                            state.Tree
                            item.Range
                            "positional generic arguments must precede labeled arguments"
                    )
                | _ when nextPosition >= sourceParameters.Length ->
                    Error(
                        diagnostic
                            "SEM076"
                            state.Tree
                            item.Range
                            $"function '{name.Text}' expects {sourceParameters.Length} generic arguments"
                    )
                | _ ->
                    (resolveTokens state bindInitializer) constantScope substitution item.Tokens
                    |> Result.bind (fun argument ->
                        let index, _ = sourceParameters[nextPosition]
                        bind rest (nextPosition + 1) false (Map.add index argument assigned))

        bind arguments 0 false Map.empty

    and resolvePartialFunctionExpression
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constantScope
        substitution
        expression
        =
        match expression with
        | BracketExpression(NameExpression name, arguments, _) ->
            match (findFunctionHeader state bindInitializer) name.Text with
            | Error problem -> Error problem
            | Ok None -> Error(diagnostic "SEM017" state.Tree name.Range $"unknown function '{name.Text}'")
            | Ok(Some header) when header.GenericParameters.IsEmpty ->
                Error(diagnostic "SEM075" state.Tree name.Range $"function '{name.Text}' is not generic")
            | Ok(Some header) ->
                (resolvePartialArguments state bindInitializer) constantScope substitution name header arguments
        | _ -> Error(diagnostic "SEM031" state.Tree (expressionRange expression) "call target must be a function name")

    and completeConformance
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (syntax: ConformanceSyntax)
        =
        match ConformanceDeclarations.beginCompletion state.ConformanceDeclarations state.Tree syntax with
        | Some result -> result
        | None ->
            try
                let result =
                    (bindConformanceDeclaration state bindInitializer) syntax
                    |> Result.map (fun (draft, methodHeaders) ->
                        ConformanceDeclarations.registerDraft state.ConformanceDeclarations state.Normalization draft

                        state.Headers.AddRange methodHeaders
                        draft)

                ConformanceDeclarations.finishCompletion state.ConformanceDeclarations syntax result
            finally
                ConformanceDeclarations.leaveCompletion state.ConformanceDeclarations syntax

    and bindConformanceDeclaration
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (syntax: ConformanceSyntax)
        : Result<ConformanceDraft * FunctionHeader list, Diagnostic list> =
        let firstProblem = state.Errors.Count

        let draft, next =
            ConformanceDeclarations.prepareDeclaration state.Tree state.TypeCatalog syntax state.Context

        state.Context <- next
        let substitution = ConformanceDeclarations.substitution draft

        match
            (resolveType state bindInitializer) Map.empty substitution (Some syntax.Target),
            ((resolveInterfaceType state bindInitializer) Map.empty substitution syntax.Interface
             |> Result.bind (fun (interface', arguments) ->
                 match Map.tryFind interface'.InterfaceId (InterfaceBinding.headers state.InterfaceCompletions) with
                 | Some header ->
                     match (completeInterface state bindInitializer) header with
                     | Ok _ -> Ok(interface', arguments)
                     | Error(problem :: _) -> Error problem
                     | Error [] -> invalidOp "interface completion omitted its diagnostic"
                 | None -> Ok(interface', arguments)))
        with
        | Error problem, _
        | _, Error problem -> ConformanceDeclarations.addProblem draft problem
        | Ok targetTypeId, Ok(interface', interfaceArguments) ->
            let conformanceId, next =
                ConformanceDeclarations.prepareTarget
                    draft
                    state.Builtins
                    state.TypeCatalog
                    (InterfaceBinding.definitions state.InterfaceCompletions)
                    targetTypeId
                    interface'
                    state.Context

            state.Context <- next

            let resolvedConstraints =
                (resolveConstraints state bindInitializer) (Map.add "Self" targetTypeId substitution) syntax.Constraints

            let constraints =
                ConformanceDeclarations.completeTarget
                    draft
                    state.TypeCatalog
                    (DeclarationIndex.applicationsById state.SourceApplications)
                    conformanceId
                    targetTypeId
                    interface'
                    interfaceArguments
                    resolvedConstraints

            let conformanceSubstitution =
                (withAssociatedTypes state bindInitializer) (Map.add "Self" targetTypeId substitution) constraints

            for methodSyntax in syntax.Methods do
                let allParameters, methodSubstitution, next =
                    ConformanceDeclarations.prepareMethod
                        draft
                        state.TypeCatalog
                        conformanceSubstitution
                        methodSyntax
                        state.Context

                state.Context <- next

                let allocate () =
                    let functionId, next = SemanticContext.addFunction state.Context
                    state.Context <- next
                    let bodyId, next = SemanticContext.addBody state.Context
                    state.Context <- next
                    functionId, bodyId

                match (resolveConstraints state bindInitializer) methodSubstitution methodSyntax.Constraints with
                | Error problem -> ConformanceDeclarations.addProblem draft problem
                | Ok methodConstraints ->
                    let constraints = constraints @ methodConstraints |> List.distinct

                    let methodSubstitution =
                        (withAssociatedTypes state bindInitializer) methodSubstitution constraints

                    match
                        bindHeader
                            state.Tree
                            state.Builtins.I32
                            None
                            (Some targetTypeId)
                            (Some conformanceId)
                            allParameters
                            constraints
                            ((resolveType state bindInitializer) Map.empty methodSubstitution)
                            ((resolveType state bindInitializer) Map.empty methodSubstitution)
                            (validateBoundaryPath state bindInitializer)
                            allocate
                            methodSyntax
                    with
                    | Error problem -> ConformanceDeclarations.addProblem draft problem
                    | Ok methodHeader -> ConformanceDeclarations.addHeader draft methodHeader



        let dependencyProblems = state.Errors |> Seq.skip firstProblem |> Seq.toList

        if state.Errors.Count > firstProblem then
            state.Errors.RemoveRange(firstProblem, state.Errors.Count - firstProblem)

        ConformanceDeclarations.finishDeclaration draft dependencyProblems

    and resolveConstantExtent
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constantScope
        substitution
        code
        expression
        =
        let parameters =
            SemanticTypeCatalog.parameters state.TypeCatalog
            |> Seq.filter (fun parameter -> substitution |> Map.exists (fun _ typeId -> typeId = parameter.TypeId))
            |> Seq.toList

        (bindConstantInitializer state bindInitializer) (
            constantScope,
            parameters,
            substitution,
            None,
            (Some state.Builtins.USize),
            expression,
            (expressionRange expression)
        )
        |> Result.bind (fun value ->
            match value.Kind with
            | BoundUnsignedConstant length when value.Type = state.Builtins.USize -> Ok length
            | _ -> Error(diagnostic code state.Tree value.Origin "type extent requires a constant usize expression"))

    and resolveConstant
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        owner
        name
        range
        =
        let key = owner, name

        match ConstantBinding.beginNamed state.ConstantState state.Tree key range with
        | Some result -> result
        | None ->
            let syntax = DeclarationIndex.constantSource state.ConstantDeclarations key

            ConstantBinding.enterNamed state.ConstantState key

            let parameters =
                owner
                |> Option.bind (fun typeId -> (tryDeclaredTemplate state) typeId)
                |> Option.map _.Parameters
                |> Option.defaultValue []

            let substitution =
                parameters
                |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
                |> Map.ofList

            let result =
                (match syntax.Type with
                 | Some type' ->
                     (resolveType state bindInitializer) Map.empty substitution (Some type')
                     |> Result.map Some
                 | None -> Ok None)
                |> Result.bind (fun declaredType ->
                    (bindConstantInitializer state bindInitializer) (
                        Map.empty,
                        parameters,
                        substitution,
                        syntax.Name,
                        declaredType,
                        syntax.Value,
                        syntax.Range
                    ))

            ConstantBinding.finishNamed state.ConstantState key syntax range result
