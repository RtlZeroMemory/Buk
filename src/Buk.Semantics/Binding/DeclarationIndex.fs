// What this file is:
// DeclarationIndex owns source declaration names and their initial semantic IDs.
// What it does:
// Reserves imported type identities and admits type, alias and interface headers,
// returning ordered facts and diagnostics to the existing declaration driver.
// Also admits module/inherent constant syntax in source order for later evaluation
// and owns source application/template registration and completed function names.
// Why and how:
// Identity-admitting operations advance SemanticContext at their original invocation point.
// Rejected parameters do not allocate; named reserved owners still do, and duplicate
// names are diagnosed after their IDs exist. Completion/body policy stays outside
// this owner. Header buffers are operation-local and escape only as lists; the
// private constant source index lasts for one module and exposes ordered queries.
namespace Buk.Semantics

open System
open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

module internal DeclarationIndex =
    open BindingModel

    // Reserve the existing import inventory before taking the module ID. This is
    // identity admission, not discovery of additional semantic type dependencies.
    let reserveModule (imports: BindingImports) context =
        // Recipes contain semantic parameter IDs as well as their own identity.
        // Reserve every referenced ID before local declaration allocation.
        let rec constantTypeIds term =
            term.ValueType
            :: (match term.Expression with
                | ScalarValue _ -> []
                | ScalarParameter parameter -> [ parameter ]
                | ScalarAssociatedConstant selection -> selection.Subject :: selection.Arguments
                | ScalarUnary(_, operand) -> constantTypeIds operand
                | ScalarBinary(left, _, right) -> constantTypeIds left @ constantTypeIds right)

        let importedTypeIds =
            [ yield! imports.Types |> List.map _.TypeId
              yield!
                  imports.ConstantArguments
                  |> List.collect (fun argument -> argument.TypeId :: constantTypeIds argument.Term)
              yield! imports.TypeTemplates |> List.map _.Definition.TypeId
              yield!
                  imports.TypeTemplates
                  |> List.collect (fun template -> template.Parameters |> List.map _.TypeId)
              yield!
                  imports.TypeApplications
                  |> List.collect (fun application -> application.TypeId :: application.Arguments)
              yield!
                  imports.TypeConstructors
                  |> List.collect (fun constructor ->
                      constructor.TypeId
                      :: constructor.TemplateTypeId
                      :: (constructor.Arguments |> List.choose id))
              yield!
                  imports.TypeAliases
                  |> List.collect (fun alias -> alias.TargetTypeId :: (alias.Parameters |> List.map _.TypeId))
              yield! imports.Constants |> List.map (fun constant -> constant.Value.Type)
              yield!
                  imports.FixedArrays
                  |> List.collect (fun array -> [ array.TypeId; array.ElementTypeId ])
              yield!
                  imports.Interfaces
                  |> List.collect (fun interface' ->
                      interface'.SelfTypeId :: (interface'.Parameters |> List.map _.TypeId)) ]

        let reservedContext =
            importedTypeIds
            |> List.fold (fun state typeId -> SemanticContext.reserveTypesThrough typeId state) context

        SemanticContext.addModule reservedContext

    let declareTypes (builtins: BuiltinTypes) (tree: SyntaxTree) context =
        let mutable currentContext = context
        let typeHeaders = ResizeArray<TypeHeader>()
        let errors = ResizeArray<Diagnostic>()

        for syntax in tree.Types do
            match syntax.Name with
            | None -> errors.Add(diagnostic "SEM040" tree syntax.Range "type name is missing")
            | Some name ->
                if reservedDeclarationName name.Text then
                    errors.Add(diagnostic "SEM041" tree name.Range $"reserved type '{name.Text}'")

                let typeId, next = SemanticContext.addType currentContext
                currentContext <- next
                let parameters = ResizeArray<SemanticGenericParameter>()
                let parameterNames = HashSet<string>(StringComparer.Ordinal)

                for parameter in syntax.GenericParameters do
                    match parameter with
                    | ConstParameterSyntax(token, annotation) when
                        (constantParameterKind builtins annotation |> Option.isSome)
                        && token.Text <> "Self"
                        && not (reservedTypeName token.Text)
                        && not (reservedCapabilityWitnessName token.Text)
                        && parameterNames.Add token.Text
                        ->
                        let parameterId, next = SemanticContext.addType currentContext
                        currentContext <- next

                        parameters.Add
                            { TypeId = parameterId
                              Name = token.Text
                              Kind = (constantParameterKind builtins annotation).Value }
                    | ConstParameterSyntax(token, _) ->
                        errors.Add(
                            diagnostic
                                "SEM081"
                                tree
                                token.Range
                                "const generic parameters require the admitted usize const domain"
                        )
                    | ConstructorParameterSyntax(token, _) when
                        reservedTypeName token.Text
                        || reservedCapabilityWitnessName token.Text
                        || not (parameterNames.Add token.Text)
                        ->
                        errors.Add(
                            diagnostic
                                "SEM077"
                                tree
                                token.Range
                                $"invalid or duplicate constructor parameter '{token.Text}'"
                        )
                    | ConstructorParameterSyntax(token, arity) ->
                        let parameterId, next = SemanticContext.addType currentContext
                        currentContext <- next

                        parameters.Add
                            { TypeId = parameterId
                              Name = token.Text
                              Kind = ConstructorKind arity }
                    | TypeParameterSyntax token when
                        reservedTypeName token.Text
                        || reservedCapabilityWitnessName token.Text
                        || not (parameterNames.Add token.Text)
                        ->
                        errors.Add(
                            diagnostic "SEM077" tree token.Range $"invalid or duplicate type parameter '{token.Text}'"
                        )
                    | TypeParameterSyntax token ->
                        let parameterId, next = SemanticContext.addType currentContext
                        currentContext <- next

                        parameters.Add(
                            { TypeId = parameterId
                              Name = token.Text
                              Kind = ConcreteTypeKind }
                        )

                typeHeaders.Add(
                    { Syntax = syntax
                      TypeId = typeId
                      Name = name.Text
                      Parameters = parameters |> Seq.toList }
                )

        (typeHeaders |> Seq.toList), currentContext, (errors |> Seq.toList)

    let declareAliases (builtins: BuiltinTypes) (tree: SyntaxTree) context =
        let mutable currentContext = context
        let aliasHeaders = ResizeArray<TypeAliasHeader>()
        let errors = ResizeArray<Diagnostic>()

        for syntax in tree.TypeAliases do
            match syntax.Name with
            | None -> errors.Add(diagnostic "SEM291" tree syntax.Range "type alias name is missing")
            | Some name ->
                if reservedDeclarationName name.Text then
                    errors.Add(diagnostic "SEM041" tree name.Range $"reserved type alias '{name.Text}'")

                let parameters = ResizeArray<SemanticGenericParameter>()
                let parameterNames = HashSet<string>(StringComparer.Ordinal)

                for parameter in syntax.GenericParameters do
                    match parameter with
                    | ConstParameterSyntax(token, annotation) when
                        (constantParameterKind builtins annotation |> Option.isSome)
                        && token.Text <> "Self"
                        && not (reservedTypeName token.Text)
                        && not (reservedCapabilityWitnessName token.Text)
                        && parameterNames.Add token.Text
                        ->
                        let parameterId, next = SemanticContext.addType currentContext
                        currentContext <- next

                        parameters.Add
                            { TypeId = parameterId
                              Name = token.Text
                              Kind = (constantParameterKind builtins annotation).Value }
                    | ConstParameterSyntax(token, _) ->
                        errors.Add(
                            diagnostic
                                "SEM081"
                                tree
                                token.Range
                                "const generic parameters require the admitted usize const domain"
                        )
                    | ConstructorParameterSyntax(token, _) when
                        reservedTypeName token.Text
                        || reservedCapabilityWitnessName token.Text
                        || not (parameterNames.Add token.Text)
                        ->
                        errors.Add(
                            diagnostic
                                "SEM077"
                                tree
                                token.Range
                                $"invalid or duplicate constructor parameter '{token.Text}'"
                        )
                    | ConstructorParameterSyntax(token, arity) ->
                        let parameterId, next = SemanticContext.addType currentContext
                        currentContext <- next

                        parameters.Add
                            { TypeId = parameterId
                              Name = token.Text
                              Kind = ConstructorKind arity }
                    | TypeParameterSyntax token when
                        reservedTypeName token.Text
                        || reservedCapabilityWitnessName token.Text
                        || not (parameterNames.Add token.Text)
                        ->
                        errors.Add(
                            diagnostic "SEM077" tree token.Range $"invalid or duplicate type parameter '{token.Text}'"
                        )
                    | TypeParameterSyntax token ->
                        let parameterId, next = SemanticContext.addType currentContext
                        currentContext <- next

                        parameters.Add
                            { TypeId = parameterId
                              Name = token.Text
                              Kind = ConcreteTypeKind }

                aliasHeaders.Add
                    { Syntax = syntax
                      Name = name.Text
                      Parameters = parameters |> Seq.toList }

        (aliasHeaders |> Seq.toList), currentContext, (errors |> Seq.toList)

    // Run after alias IDs are allocated: duplicate diagnostics preserve the
    // second declaration's range and the existing type-before-alias order.
    let checkTypeNames tree (typeHeaders: TypeHeader list) (aliasHeaders: TypeAliasHeader list) =
        let errors = ResizeArray<Diagnostic>()

        let duplicateTypes =
            typeHeaders
            |> Seq.groupBy _.Name
            |> Seq.filter (fun (_, values) -> Seq.length values > 1)
            |> Seq.toList

        for name, values in duplicateTypes do
            errors.Add(
                diagnostic "SEM041" tree (values |> Seq.skip 1 |> Seq.head).Syntax.Range $"duplicate type '{name}'"
            )

        let duplicateAliases =
            aliasHeaders
            |> Seq.groupBy _.Name
            |> Seq.filter (fun (_, values) -> Seq.length values > 1)
            |> Seq.toList

        for name, values in duplicateAliases do
            errors.Add(
                diagnostic
                    "SEM291"
                    tree
                    (values |> Seq.skip 1 |> Seq.head).Syntax.Range
                    $"duplicate type alias '{name}'"
            )

        errors |> Seq.toList

    // Self arity is the existing shallow signature observation. Interface and
    // Self identities precede generic parameters, even when admission diagnoses.
    let declareInterfaces (builtins: BuiltinTypes) (tree: SyntaxTree) context =
        let mutable currentContext = context
        let interfaceHeaders = ResizeArray<InterfaceHeader>()
        let errors = ResizeArray<Diagnostic>()

        for syntax in tree.Interfaces do
            match syntax.Name with
            | None -> errors.Add(diagnostic "SEM084" tree syntax.Range "interface name is missing")
            | Some name ->
                if reservedDeclarationName name.Text then
                    errors.Add(diagnostic "SEM085" tree name.Range $"reserved interface '{name.Text}'")

                let interfaceId, next = SemanticContext.addInterface currentContext
                currentContext <- next
                let selfTypeId, next = SemanticContext.addType currentContext
                currentContext <- next
                let parameters = ResizeArray<SemanticGenericParameter>()
                let names = HashSet<string>(StringComparer.Ordinal)

                for parameter in syntax.GenericParameters do
                    match parameter with
                    | ConstParameterSyntax(token, annotation) when
                        (constantParameterKind builtins annotation |> Option.isSome)
                        && token.Text <> "Self"
                        && not (reservedTypeName token.Text)
                        && not (reservedCapabilityWitnessName token.Text)
                        && names.Add token.Text
                        ->
                        let parameterId, next = SemanticContext.addType currentContext
                        currentContext <- next

                        parameters.Add
                            { TypeId = parameterId
                              Name = token.Text
                              Kind = (constantParameterKind builtins annotation).Value }
                    | ConstParameterSyntax(token, _) ->
                        errors.Add(
                            diagnostic
                                "SEM081"
                                tree
                                token.Range
                                "const generic parameters require the admitted usize const domain"
                        )
                    | ConstructorParameterSyntax(token, _) when
                        token.Text = "Self"
                        || reservedTypeName token.Text
                        || reservedCapabilityWitnessName token.Text
                        || not (names.Add token.Text)
                        ->
                        errors.Add(
                            diagnostic
                                "SEM077"
                                tree
                                token.Range
                                $"invalid or duplicate constructor parameter '{token.Text}'"
                        )
                    | ConstructorParameterSyntax(token, arity) ->
                        let typeId, next = SemanticContext.addType currentContext
                        currentContext <- next

                        parameters.Add
                            { TypeId = typeId
                              Name = token.Text
                              Kind = ConstructorKind arity }
                    | TypeParameterSyntax token when
                        token.Text = "Self"
                        || reservedTypeName token.Text
                        || reservedCapabilityWitnessName token.Text
                        || not (names.Add token.Text)
                        ->
                        errors.Add(
                            diagnostic "SEM077" tree token.Range $"invalid or duplicate type parameter '{token.Text}'"
                        )
                    | TypeParameterSyntax token ->
                        let typeId, next = SemanticContext.addType currentContext
                        currentContext <- next

                        parameters.Add
                            { TypeId = typeId
                              Name = token.Text
                              Kind = ConcreteTypeKind }

                let selfArities =
                    syntax.Methods
                    |> List.collect (fun method' ->
                        [ yield! method'.Parameters |> List.map _.Type
                          yield! method'.ReturnType |> Option.toList
                          yield! method'.FailureType |> Option.toList ])
                    |> List.choose (fun type' ->
                        match type'.Name, type'.Associated with
                        | Some name, None when name.Text = "Self" && not type'.Arguments.IsEmpty ->
                            Some type'.Arguments.Length
                        | _ -> None)
                    |> List.distinct

                if selfArities.Length > 1 then
                    errors.Add(
                        diagnostic "SEM284" tree syntax.Range "constructor interface uses Self with inconsistent arity"
                    )

                let selfKind =
                    selfArities
                    |> List.tryHead
                    |> Option.map ConstructorKind
                    |> Option.defaultValue ConcreteTypeKind

                interfaceHeaders.Add
                    { Syntax = syntax
                      InterfaceId = interfaceId
                      SelfTypeId = selfTypeId
                      SelfKind = selfKind
                      Name = name.Text
                      Parameters = parameters |> Seq.toList }

        let duplicateInterfaces =
            interfaceHeaders
            |> Seq.groupBy _.Name
            |> Seq.filter (fun (_, values) -> Seq.length values > 1)

        for name, values in duplicateInterfaces do
            errors.Add(
                diagnostic "SEM085" tree (values |> Seq.skip 1 |> Seq.head).Syntax.Range $"duplicate interface '{name}'"
            )

        (interfaceHeaders |> Seq.toList), currentContext, (errors |> Seq.toList)

    // Immutable lexical indexes preserve their original import/local precedence.
    type Names =
        { UniqueHeaders: TypeHeader list
          LocalTypeIds: Set<TypeId>
          UniqueAliasHeaders: TypeAliasHeader list
          UniqueInterfaceHeaders: InterfaceHeader list
          InterfacesByName: Map<string, InterfaceReference>
          ImportedTypeHeaders: TypeHeader list
          HeadersByName: Map<string, TypeHeader>
          ImportedTypesByName: Map<string, TypeId>
          KnownTypes: Map<string, TypeId>
          AuthenticatedTypes: Map<AuthenticatedTypeIdentity, TypeId>
          AliasesByName: Map<string, TypeAliasHeader>
          ImportedAliasesByName: Map<string, SemanticTypeAlias> }

    let indexNames
        (tree: SyntaxTree)
        (imports: BindingImports)
        rawFfiPackage
        (moduleAt: TextRange -> string)
        canonicalStdAuthority
        (typeHeaders: TypeHeader list)
        (aliasHeaders: TypeAliasHeader list)
        (interfaceHeaders: InterfaceHeader list)
        =
        let errors = ResizeArray<Diagnostic>()

        let canonicalStdAuthorizes semantic =
            canonicalStdAuthority
            |> Option.exists (Ffi.authorizeCanonicalStd rawFfiPackage semantic)

        let uniqueHeaders = typeHeaders |> Seq.distinctBy _.Name |> Seq.toList
        let localTypeIds = uniqueHeaders |> List.map _.TypeId |> Set.ofList
        let uniqueAliasHeaders = aliasHeaders |> Seq.distinctBy _.Name |> Seq.toList
        let uniqueInterfaceHeaders = interfaceHeaders |> Seq.distinctBy _.Name |> Seq.toList

        for alias in uniqueAliasHeaders do
            if uniqueHeaders |> List.exists (_.Name >> (=) alias.Name) then
                errors.Add(
                    diagnostic
                        "SEM291"
                        tree
                        alias.Syntax.Range
                        $"type alias '{alias.Name}' conflicts with a type declaration"
                )

        let interfacesByName =
            ((uniqueInterfaceHeaders
              |> List.map (fun header ->
                  header.Name,
                  { InterfaceId = header.InterfaceId
                    SelfTypeId = header.SelfTypeId
                    SelfKind = header.SelfKind
                    Name = header.Name
                    Parameters = header.Parameters
                    Origin = header.Syntax.Range }))
             @ (imports.Interfaces
                |> List.filter (fun interface' -> not (imports.SourceHidden.Interfaces.Contains interface'.InterfaceId))
                |> List.map (fun interface' ->
                    interface'.Name,
                    { InterfaceId = interface'.InterfaceId
                      SelfTypeId = interface'.SelfTypeId
                      SelfKind = interface'.SelfKind
                      Name = interface'.Name
                      Parameters = interface'.Parameters
                      Origin = SyntheticOrigin.range })))
            |> Map.ofList

        let importedTypeHeaders =
            imports.TypeTemplates
            |> List.map (fun template ->
                let definition = template.Definition

                { Syntax =
                    { Attributes = []
                      Visibility = None
                      Sealed = false
                      Kind =
                        match definition.Kind with
                        | StructType -> StructDeclaration
                        | ViewStructType -> ViewStructDeclaration
                        | EnumType -> EnumDeclaration
                        | FlagsEnumType -> FlagsEnumDeclaration
                        | UnionType -> UnionDeclaration
                        | _ -> OpaqueDeclaration
                      Name = None
                      GenericParameters = []
                      Constraints = []
                      Representation = None
                      Fields = []
                      Cases = []
                      Constants = []
                      Methods = []
                      Range = SyntheticOrigin.range }
                  TypeId = definition.TypeId
                  Name = definition.Name
                  Parameters = template.Parameters })

        // A hidden template stays registered for instantiation but has no source name.
        let headersByName =
            (importedTypeHeaders
             |> List.filter (fun header -> not (imports.SourceHidden.Types.Contains header.TypeId)))
            @ uniqueHeaders
            |> List.map (fun header -> header.Name, header)
            |> Map.ofList

        let sourceTypes =
            imports.Types
            |> List.filter (fun definition -> not (imports.SourceHidden.Types.Contains definition.TypeId))

        let importedTypesByName =
            sourceTypes
            |> List.map (fun definition -> definition.Name, definition.TypeId)
            |> Map.ofList

        for definition in sourceTypes do
            let name = definition.Name

            match uniqueHeaders |> List.tryFind (fun header -> header.Name = name) with
            | Some local ->
                errors.Add(
                    importDiagnostic
                        "SEM187"
                        tree
                        name
                        [ { Span = local.Syntax.Range
                            Label = "the local declaration is here" } ]
                        $"imported type '{name}' conflicts with a local declaration"
                )
            | None -> ()

        for header in importedTypeHeaders do
            match
                uniqueHeaders
                |> List.tryFind (fun local ->
                    local.Name = header.Name
                    && not (imports.SourceHidden.Types.Contains header.TypeId))
            with
            | Some local ->
                errors.Add(
                    importDiagnostic
                        "SEM187"
                        tree
                        header.Name
                        [ { Span = local.Syntax.Range
                            Label = "the local declaration is here" } ]
                        $"imported type '{header.Name}' conflicts with a local declaration"
                )
            | None -> ()

        for alias in imports.TypeAliases do
            if
                uniqueHeaders |> List.exists (_.Name >> (=) alias.Name)
                || uniqueAliasHeaders |> List.exists (_.Name >> (=) alias.Name)
            then
                errors.Add(
                    importDiagnostic
                        "SEM291"
                        tree
                        alias.Name
                        []
                        $"imported type alias '{alias.Name}' conflicts with a local declaration"
                )

        let knownTypes =
            (uniqueHeaders |> Seq.map (fun header -> header.Name, header.TypeId) |> Map.ofSeq)
            |> Map.fold (fun state name typeId -> Map.add name typeId state) importedTypesByName

        // Only local types can own a local canonical identity; imported ones arrive already
        // authenticated with their imports.
        let authenticatedTypes =
            uniqueHeaders
            |> List.choose (fun header ->
                let name, typeId = header.Name, header.TypeId

                AuthenticatedTypeIdentity.tryLocal rawFfiPackage (moduleAt header.Syntax.Range) name
                |> Option.filter (AuthenticatedTypeIdentity.stableKey >> canonicalStdAuthorizes)
                |> Option.map (fun identity -> identity, typeId))
            |> Map.ofList
            |> Map.fold
                (fun identities identity typeId -> Map.add identity typeId identities)
                imports.AuthenticatedTypes

        let aliasesByName =
            uniqueAliasHeaders |> List.map (fun alias -> alias.Name, alias) |> Map.ofList

        let importedAliasesByName =
            imports.TypeAliases |> List.map (fun alias -> alias.Name, alias) |> Map.ofList

        { UniqueHeaders = uniqueHeaders
          LocalTypeIds = localTypeIds
          UniqueAliasHeaders = uniqueAliasHeaders
          UniqueInterfaceHeaders = uniqueInterfaceHeaders
          InterfacesByName = interfacesByName
          ImportedTypeHeaders = importedTypeHeaders
          HeadersByName = headersByName
          ImportedTypesByName = importedTypesByName
          KnownTypes = knownTypes
          AuthenticatedTypes = authenticatedTypes
          AliasesByName = aliasesByName
          ImportedAliasesByName = importedAliasesByName },
        errors |> Seq.toList

    // Function skeletons are admitted only when the driver reaches signatures.
    // Owner parameters seed duplicate checks; explicit parameters enter the catalog
    // before function/body IDs. Problems remain attached to each declaration.
    let declareFunctions
        (builtins: BuiltinTypes)
        (tree: SyntaxTree)
        (uniqueHeaders: TypeHeader list)
        typeCatalog
        context
        =
        let mutable currentContext = context

        let functionSyntax =
            (tree.Functions |> List.map (fun syntax -> None, syntax))
            @ (uniqueHeaders
               |> List.collect (fun owner -> owner.Syntax.Methods |> List.map (fun syntax -> Some owner, syntax)))

        let functionDeclarations = ResizeArray<FunctionDeclaration>()

        for owner, syntax in functionSyntax do
            let problems = ResizeArray<Diagnostic>()
            let parameters = ResizeArray<SemanticGenericParameter>()
            let names = HashSet<string>(StringComparer.Ordinal)

            if
                (syntax.Attributes |> List.exists (fun attribute -> attribute.Text = "cleanup"))
                && not syntax.GenericParameters.IsEmpty
            then
                problems.Add(
                    diagnostic "SEM159" tree syntax.Range "cleanup cannot declare method-local generic parameters"
                )

            // Methods are members of their owner; only a module-scope function claims the name.
            match owner, syntax.Name with
            | None, Some name when reservedQualifierName name.Text ->
                problems.Add(reservedQualifierDiagnostic tree name "function")
            | _ -> ()

            owner
            |> Option.iter (fun owner ->
                for parameter in owner.Parameters do
                    names.Add parameter.Name |> ignore)

            for parameter in syntax.GenericParameters do
                match parameter with
                | ConstParameterSyntax(token, annotation) when
                    (constantParameterKind builtins annotation |> Option.isSome)
                    && token.Text <> "Self"
                    && not (reservedTypeName token.Text)
                    && not (reservedCapabilityWitnessName token.Text)
                    && names.Add token.Text
                    ->
                    let parameterId, next = SemanticContext.addType currentContext
                    currentContext <- next

                    parameters.Add
                        { TypeId = parameterId
                          Name = token.Text
                          Kind = (constantParameterKind builtins annotation).Value }
                | ConstParameterSyntax(token, _) ->
                    problems.Add(
                        diagnostic
                            "SEM081"
                            tree
                            token.Range
                            "const generic parameters require the admitted usize const domain"
                    )
                | ConstructorParameterSyntax(token, _) when
                    reservedTypeName token.Text
                    || reservedCapabilityWitnessName token.Text
                    || not (names.Add token.Text)
                    ->
                    problems.Add(
                        diagnostic
                            "SEM077"
                            tree
                            token.Range
                            $"invalid or duplicate constructor parameter '{token.Text}'"
                    )
                | ConstructorParameterSyntax(token, arity) ->
                    let typeId, next = SemanticContext.addType currentContext
                    currentContext <- next

                    parameters.Add
                        { TypeId = typeId
                          Name = token.Text
                          Kind = ConstructorKind arity }
                | TypeParameterSyntax token when
                    reservedTypeName token.Text
                    || reservedCapabilityWitnessName token.Text
                    || not (names.Add token.Text)
                    ->
                    problems.Add(
                        diagnostic "SEM077" tree token.Range $"invalid or duplicate type parameter '{token.Text}'"
                    )
                | TypeParameterSyntax token ->
                    let typeId, next = SemanticContext.addType currentContext
                    currentContext <- next

                    parameters.Add
                        { TypeId = typeId
                          Name = token.Text
                          Kind = ConcreteTypeKind }

            let explicitParameters =
                (owner |> Option.map _.Parameters |> Option.defaultValue [])
                @ (parameters |> Seq.toList)

            explicitParameters
            |> List.iter (fun parameter -> SemanticTypeCatalog.registerParameter typeCatalog parameter)

            let functionId, next = SemanticContext.addFunction currentContext
            let bodyId, next = SemanticContext.addBody next
            currentContext <- next

            functionDeclarations.Add
                { Syntax = syntax
                  Owner = owner
                  FunctionId = functionId
                  BodyId = bodyId
                  ExplicitParameters = explicitParameters
                  Problems = problems |> Seq.toList }

        let functionDeclarationsByName =
            functionDeclarations
            |> Seq.choose (fun declaration ->
                if declaration.Owner.IsNone then
                    declaration.Syntax.Name |> Option.map (fun name -> name.Text, declaration)
                else
                    None)
            |> Map.ofSeq

        functionDeclarations |> Seq.toList, functionDeclarationsByName, currentContext

    // Constant source admission retains insertion order for the later eager walk;
    // it does not mark a declaration evaluated or supply an evaluator budget.
    type ConstantSources = private ConstantSources of Dictionary<TypeId option * string, ConstantSyntax>

    let createConstantSources () =
        ConstantSources(Dictionary<TypeId option * string, ConstantSyntax>())

    let admitModuleConstants (ConstantSources declarations) (tree: SyntaxTree) importedKeys =
        let problems = ResizeArray<Diagnostic>()

        for syntax in tree.Constants do
            // A reserved name is still admitted so its uses do not cascade as unknown values.
            match syntax.Name with
            | Some name when reservedQualifierName name.Text ->
                problems.Add(reservedQualifierDiagnostic tree name "constant")
            | _ -> ()

            match syntax.Name with
            | Some name when Set.contains (None, name.Text) importedKeys ->
                problems.Add(diagnostic "SEM326" tree name.Range $"constant '{name.Text}' conflicts with an import")
            | Some name when declarations.TryAdd((None, name.Text), syntax) -> ()
            | Some name -> problems.Add(diagnostic "SEM326" tree name.Range $"duplicate constant '{name.Text}'")
            | None -> problems.Add(diagnostic "SEM326" tree syntax.Range "constant name is missing")

        problems |> Seq.toList

    let admitOwnedConstants (ConstantSources declarations) tree (typeHeaders: TypeHeader list) =
        let problems = ResizeArray<Diagnostic>()

        for owner in typeHeaders do
            let memberNames =
                Seq.concat
                    [ owner.Syntax.Fields |> Seq.choose (fun field -> field.Name |> Option.map _.Text)
                      owner.Syntax.Cases |> Seq.choose (fun case' -> case'.Name |> Option.map _.Text)
                      owner.Syntax.Methods
                      |> Seq.choose (fun method' -> method'.Name |> Option.map _.Text) ]
                |> fun names -> HashSet<string>(names, StringComparer.Ordinal)

            for syntax in owner.Syntax.Constants do
                match syntax.Name with
                | Some name when not (memberNames.Add name.Text) ->
                    problems.Add(diagnostic "SEM326" tree name.Range $"duplicate inherent member '{name.Text}'")
                | Some _ when
                    Visibility.exported syntax.Visibility
                    && not (Visibility.exported owner.Syntax.Visibility)
                    ->
                    problems.Add(diagnostic "SEM328" tree syntax.Range "exported constant requires an exported owner")
                | Some name -> declarations.Add((Some owner.TypeId, name.Text), syntax)
                | None -> problems.Add(diagnostic "SEM326" tree syntax.Range "constant name is missing")

        problems |> Seq.toList

    let constantKeys (ConstantSources declarations) =
        declarations.Keys :> seq<TypeId option * string>

    let constantSource (ConstantSources declarations) key = declarations[key]
    let tryConstantSource (ConstantSources declarations) key = declarations.TryGetValue key

    let constantSources (ConstantSources declarations) =
        declarations :> seq<KeyValuePair<TypeId option * string, ConstantSyntax>>

    // Only module functions enter name lookup. Ordered Map.ofList retains the
    // existing last-row precedence, with template rows following ordinary rows.
    let importedFunctionHeadersByName (headers: FunctionHeader list) (templates: FunctionHeader list) =
        headers @ templates
        |> List.filter (fun header -> header.OwnerTypeId.IsNone)
        |> List.map (fun header -> header.Name, header)
        |> Map.ofList

    // Completed headers are checked at the existing late declaration phase.
    // Preserve first-group order and report the second occurrence in each group.
    let duplicateFunctionProblems tree (headers: seq<FunctionHeader>) =
        let errors = ResizeArray<Diagnostic>()

        let duplicates =
            headers
            |> Seq.groupBy (fun header -> header.OwnerTypeId, header.ConformanceId, header.Name)
            |> Seq.filter (fun (_, values) -> Seq.length values > 1)
            |> Seq.toList

        for (_, _, name), values in duplicates do
            errors.Add(
                diagnostic "SEM003" tree (values |> Seq.skip 1 |> Seq.head).Syntax.Range $"duplicate function '{name}'"
            )

        errors |> Seq.toList

    // One source application index owns both ordered discovery and identity lookup.
    // Read-only views remain live for growing application drains. These publication
    // routes intentionally retain their different insertion orders if catalog work
    // throws; they are not a new transaction or normalization engine.
    type ApplicationIndex =
        private
            { Rows: ResizeArray<TypeApplicationDraft>
              ById: Dictionary<TypeId, TypeApplicationDraft> }

    let createApplications () : ApplicationIndex =
        { Rows = ResizeArray()
          ById = Dictionary() }

    let applications (state: ApplicationIndex) =
        state.Rows :> IReadOnlyList<TypeApplicationDraft>

    let applicationsById (state: ApplicationIndex) =
        state.ById :> IReadOnlyDictionary<TypeId, TypeApplicationDraft>

    let registerBuiltinApplication (state: ApplicationIndex) catalog builtins (application: TypeApplicationDraft) =
        if state.ById.TryAdd(application.TypeId, application) then
            SemanticTypeCatalog.registerApplicationAlias
                catalog
                { TypeId = application.TypeId
                  TemplateTypeId = SemanticTypeCatalog.templateId builtins application.Template
                  Arguments = application.Arguments }

            state.Rows.Add application

    // Imported headers retain their own immutable lookup. The combined template
    // index keeps imported last-key precedence initially and admits generated
    // headers later, without changing the original imported-template candidates.
    type TemplateIndex =
        private
            { Imported: Map<TypeId, TypeHeader>
              ById: Dictionary<TypeId, TypeHeader> }

    let createTemplates (uniqueHeaders: TypeHeader list) (importedHeaders: TypeHeader list) : TemplateIndex =
        let imported =
            importedHeaders |> List.map (fun header -> header.TypeId, header) |> Map.ofList

        let byId =
            Dictionary<TypeId, TypeHeader>(
                (uniqueHeaders @ importedHeaders)
                |> List.map (fun header -> header.TypeId, header)
                |> Map.ofList
                |> Map.toSeq
                |> Seq.map (fun (typeId, header) -> KeyValuePair(typeId, header))
            )

        { Imported = imported; ById = byId }

    let templatesById (state: TemplateIndex) =
        state.ById :> IReadOnlyDictionary<TypeId, TypeHeader>

    let tryTemplate (state: TemplateIndex) typeId =
        match state.ById.TryGetValue typeId with
        | true, header -> Some header
        | _ -> None

    let registerTemplateIds (state: TemplateIndex) catalog =
        state.ById.Keys
        |> Seq.iter (SemanticTypeCatalog.registerDeclaredTemplate catalog)

    let registerGeneratedTemplate (state: TemplateIndex) catalog (header: TypeHeader) =
        state.ById[header.TypeId] <- header
        SemanticTypeCatalog.registerDeclaredTemplate catalog header.TypeId

    // Preserve the first identity in this ordered source/import parameter inventory.
    // Registration uses the existing catalog; no semantic identity is allocated here.
    let registerParameters catalog (imports: BindingImports) (names: Names) =
        [ yield! imports.TypeTemplates |> List.collect _.Parameters
          yield! imports.Interfaces |> List.collect _.Parameters
          yield! imports.Conformances |> List.collect _.Parameters
          yield!
              imports.FunctionTemplates
              |> List.collect _.GenericParameters
              |> List.filter (fun parameter ->
                  match parameter.Kind with
                  | ConstructorKind _
                  | ConstKind _ -> true
                  | _ -> false)
          yield! names.UniqueHeaders |> List.collect _.Parameters
          yield! imports.TypeAliases |> List.collect _.Parameters
          yield! names.UniqueAliasHeaders |> List.collect _.Parameters
          yield! names.UniqueInterfaceHeaders |> List.collect _.Parameters
          yield!
              names.UniqueInterfaceHeaders
              |> List.map (fun header ->
                  { TypeId = header.SelfTypeId
                    Name = "Self"
                    Kind = header.SelfKind })
          yield!
              imports.Interfaces
              |> List.map (fun interface' ->
                  { TypeId = interface'.SelfTypeId
                    Name = "Self"
                    Kind = interface'.SelfKind })
          yield!
              imports.Interfaces
              |> List.collect (fun interface' ->
                  interface'.AssociatedConstructors
                  |> List.map (fun (_, parameter, _) -> parameter))
          yield!
              imports.Interfaces
              |> List.collect (fun interface' -> interface'.Methods |> List.collect _.GenericParameters) ]
        |> Seq.distinctBy _.TypeId
        |> Seq.iter (SemanticTypeCatalog.registerParameter catalog)

    // Template precedence remains imported header, constructor parameter, builtin,
    // then imported associated slot. Catalog registration precedes index and row.
    let registerImportedApplication
        (state: ApplicationIndex)
        (templates: TemplateIndex)
        catalog
        builtins
        (interfaces: SemanticInterface list)
        (imported: SemanticTypeApplication)
        =
        let template =
            Map.tryFind imported.TemplateTypeId templates.Imported
            |> Option.map (fun header -> DeclaredTemplate header.TypeId)
            |> Option.orElseWith (fun () ->
                match SemanticTypeCatalog.tryParameter catalog imported.TemplateTypeId with
                | Some({ Kind = ConstructorKind _ } as parameter) -> Some(ParameterTemplate parameter)
                | _ -> None)
            |> Option.orElseWith (fun () -> SemanticTypeCatalog.tryBuiltinTemplate builtins imported.TemplateTypeId)
            |> Option.orElseWith (fun () ->
                interfaces
                |> List.tryFind (fun interface' ->
                    interface'.AssociatedTypes
                    |> List.exists (fun (_, slot, _) -> slot = imported.TemplateTypeId))
                |> Option.map (fun _ -> AssociatedTemplate imported.TemplateTypeId))

        match template with
        | Some template when not (state.ById.ContainsKey imported.TypeId) ->
            let application =
                { TypeId = imported.TypeId
                  Template = template
                  Arguments = imported.Arguments
                  Imported = true
                  ImportedConcrete = Some imported.Concrete
                  FieldIds = imported.FieldIds
                  CaseIds = imported.CaseIds }

            SemanticTypeCatalog.registerApplication
                catalog
                { TypeId = application.TypeId
                  TemplateTypeId = SemanticTypeCatalog.templateId builtins template
                  Arguments = imported.Arguments }

            state.ById[imported.TypeId] <- application
            state.Rows.Add application
        | None -> ()
        | Some _ -> ()

    // Normalization context is already adopted. Drain generated applications once;
    // each new source row precedes its identity entry, as in the original driver.
    let adoptApplications (state: ApplicationIndex) catalog normalization builtins =
        for application in SemanticTypeCatalog.takeGeneratedApplications catalog do
            if not (state.ById.ContainsKey application.TypeId) then
                let draft =
                    { TypeId = application.TypeId
                      Template = TypeNormalization.applicationTemplate normalization builtins application
                      Arguments = application.Arguments
                      Imported = false
                      ImportedConcrete = None
                      FieldIds = []
                      CaseIds = [] }

                state.Rows.Add draft
                state.ById.Add(draft.TypeId, draft)

    // The declaration header of a source-local type or of the local template of a local
    // application; None for imported, builtin and structural types.
    let localTypeHeader (names: Names) (applications: ApplicationIndex) typeId =
        let origin id =
            names.UniqueHeaders |> List.tryFind (fun header -> header.TypeId = id)

        if names.LocalTypeIds.Contains typeId then
            origin typeId
        else
            match applications.ById.TryGetValue typeId with
            | true,
              { Template = DeclaredTemplate header
                Imported = false } when names.LocalTypeIds.Contains header -> origin header
            | _ -> None

    // A declared application has source-local identity only when its template is
    // local and the application was not imported. Direct local IDs win first.
    let isLocalType (names: Names) (applications: ApplicationIndex) typeId =
        names.LocalTypeIds.Contains typeId
        || (match applications.ById.TryGetValue typeId with
            | true,
              { Template = DeclaredTemplate header
                Imported = false } -> names.LocalTypeIds.Contains header
            | _ -> false)
