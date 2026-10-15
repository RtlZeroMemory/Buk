// What this file is:
// DeclarationIndex owns source declaration names and their initial semantic IDs.
// What it does:
// Reserves imported type identities and admits type, alias and interface headers,
// returning ordered facts and diagnostics to the existing declaration driver.
// Also admits module/inherent constant syntax in source order for later evaluation
// and owns source application/template registration and completed function names.
// Builds the per-member-module views of the type, alias, interface and function name tables
// through ModuleScope, which owns every top-level duplicate and import conflict (SEM370); this
// file reports only member-level duplicates.
// Why and how:
// Identity-admitting operations advance SemanticContext at their original invocation point.
// Rejected parameters do not allocate; named reserved owners still do, and duplicate
// names are diagnosed after their IDs exist. Completion/body policy stays outside
// this owner. Header buffers are operation-local and escape only as lists; the
// constant source index (module constants keyed by their declaring member module) lasts for one
// package binding and exposes ordered queries.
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
              yield! imports.Constants |> List.map (fun imported -> imported.Constant.Value.Type)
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

        (interfaceHeaders |> Seq.toList), currentContext, (errors |> Seq.toList)

    // Immutable lexical indexes preserve their original import/local precedence. Name tables are
    // views per member module (ModuleScope): a lookup at a use sees its own module's declarations
    // first, then the declarations it imports from package modules, then the dependency identities
    // its imports resolved, then the prelude.
    type Names =
        { Scope: ModuleScope.Scope
          UniqueHeaders: TypeHeader list
          LocalTypeIds: Set<TypeId>
          UniqueAliasHeaders: TypeAliasHeader list
          UniqueInterfaceHeaders: InterfaceHeader list
          InterfacesByName: ModuleScope.View<InterfaceReference>
          ImportedTypeHeaders: TypeHeader list
          HeadersByName: ModuleScope.View<TypeHeader>
          ImportedTypesByName: ModuleScope.View<TypeId>
          KnownTypes: ModuleScope.View<TypeId>
          AuthenticatedTypes: Map<AuthenticatedTypeIdentity, TypeId>
          AliasesByName: ModuleScope.View<TypeAliasHeader>
          ImportedAliasesByName: ModuleScope.View<SemanticTypeAlias> }

    /// The worker-private name tables (T5.2): every view and header list is immutable
    /// and shared; only the scope is replaced by its fork, the same forked scope the
    /// private declaration state names.
    let forkNames (scope: ModuleScope.Scope) (names: Names) : Names = { names with Scope = scope }

    /// The interfaces visible to a use at `range`.
    let interfacesAt (names: Names) range =
        ModuleScope.at names.Scope names.InterfacesByName range

    /// The nominal type headers visible to a use at `range`.
    let headersAt (names: Names) range =
        ModuleScope.at names.Scope names.HeadersByName range

    /// The type names visible to a use at `range`.
    let knownTypesAt (names: Names) range =
        ModuleScope.at names.Scope names.KnownTypes range

    /// The dependency types visible to a use at `range`.
    let importedTypesAt (names: Names) range =
        ModuleScope.at names.Scope names.ImportedTypesByName range

    /// The local type aliases visible to a use at `range`.
    let aliasesAt (names: Names) range =
        ModuleScope.at names.Scope names.AliasesByName range

    /// The dependency type aliases visible to a use at `range`.
    let importedAliasesAt (names: Names) range =
        ModuleScope.at names.Scope names.ImportedAliasesByName range

    let indexNames
        (scope: ModuleScope.Scope)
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

        // Declarations are unique per (module, name); a name declared twice in one module is
        // ModuleScope's SEM370.
        let key (range: TextRange) name = ModuleScope.moduleAt scope range, name

        let uniqueHeaders =
            typeHeaders
            |> Seq.distinctBy (fun header -> key header.Syntax.Range header.Name)
            |> Seq.toList

        let localTypeIds = uniqueHeaders |> List.map _.TypeId |> Set.ofList

        let uniqueAliasHeaders =
            aliasHeaders
            |> Seq.distinctBy (fun header -> key header.Syntax.Range header.Name)
            |> Seq.toList

        let uniqueInterfaceHeaders =
            interfaceHeaders
            |> Seq.distinctBy (fun header -> key header.Syntax.Range header.Name)
            |> Seq.toList

        // A dependency identity enters a module's view only as the identity its import resolved.
        let overlay pick (local: ModuleScope.View<'T>) =
            ModuleScope.withImported scope pick local

        let none () = ModuleScope.view scope Seq.empty

        let importedInterfaces =
            imports.Interfaces
            |> List.map (fun interface' ->
                interface'.InterfaceId,
                { InterfaceId = interface'.InterfaceId
                  SelfTypeId = interface'.SelfTypeId
                  SelfKind = interface'.SelfKind
                  Name = interface'.Name
                  Parameters = interface'.Parameters
                  Origin = SyntheticOrigin.range })
            |> Map.ofList

        let interfacesByName =
            uniqueInterfaceHeaders
            |> List.map (fun header ->
                header.Name,
                header.Syntax.Range,
                { InterfaceId = header.InterfaceId
                  SelfTypeId = header.SelfTypeId
                  SelfKind = header.SelfKind
                  Name = header.Name
                  Parameters = header.Parameters
                  Origin = header.Syntax.Range })
            |> ModuleScope.view scope
            |> overlay (function
                | ImportedName.Interface interfaceId -> Map.tryFind interfaceId importedInterfaces
                | _ -> None)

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
                        | UnionType
                        | FailureSetType _ -> UnionDeclaration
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

        let importedHeadersById =
            importedTypeHeaders
            |> List.map (fun header -> header.TypeId, header)
            |> Map.ofList

        let headersByName =
            uniqueHeaders
            |> List.map (fun header -> header.Name, header.Syntax.Range, header)
            |> ModuleScope.view scope
            |> overlay (function
                | ImportedName.Type typeId -> Map.tryFind typeId importedHeadersById
                | _ -> None)

        let importedTypeIds = imports.Types |> List.map _.TypeId |> Set.ofList

        let importedType =
            function
            | ImportedName.Type typeId when importedTypeIds.Contains typeId -> Some typeId
            | _ -> None

        let importedTypesByName = none () |> overlay importedType

        let knownTypes =
            uniqueHeaders
            |> List.map (fun header -> header.Name, header.Syntax.Range, header.TypeId)
            |> ModuleScope.view scope
            |> overlay importedType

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
            uniqueAliasHeaders
            |> List.map (fun alias -> alias.Name, alias.Syntax.Range, alias)
            |> ModuleScope.view scope

        let importedAliasesByName =
            none ()
            |> overlay (function
                | ImportedName.Alias alias -> Some alias
                | _ -> None)

        { Scope = scope
          UniqueHeaders = uniqueHeaders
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
        scope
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

        // Module functions are named per member module; methods are members of their owner.
        let functionDeclarationsByName =
            functionDeclarations
            |> Seq.choose (fun declaration ->
                if declaration.Owner.IsNone then
                    declaration.Syntax.Name
                    |> Option.map (fun name -> name.Text, name.Range, declaration)
                else
                    None)
            |> ModuleScope.view scope

        functionDeclarations |> Seq.toList, functionDeclarationsByName, currentContext

    // Constant source admission retains insertion order for the later eager walk;
    // it does not mark a declaration evaluated or supply an evaluator budget.
    type ConstantSources = private ConstantSources of Dictionary<ConstantOwner * string, ConstantSyntax>

    let createConstantSources () =
        ConstantSources(Dictionary<ConstantOwner * string, ConstantSyntax>())

    /// The worker-private constant sources (T5.2): a copy of the admitted declaration
    /// table (its syntax values are immutable), so no private admission can write the
    /// canonical table.
    let forkConstantSources (ConstantSources declarations) =
        ConstantSources(Dictionary<ConstantOwner * string, ConstantSyntax>(declarations))

    // Module constants are keyed by their declaring module; a constant that shares its module's
    // name with another declaration or an import of that module is ModuleScope's SEM370.
    let admitModuleConstants scope (ConstantSources declarations) (tree: SyntaxTree) =
        let problems = ResizeArray<Diagnostic>()

        for syntax in tree.Constants do
            // A reserved name is still admitted so its uses do not cascade as unknown values.
            match syntax.Name with
            | Some name when reservedQualifierName name.Text ->
                problems.Add(reservedQualifierDiagnostic tree name "constant")
            | _ -> ()

            let declaring = ModuleScope.declaringModule scope syntax.Range

            // A second constant of one name in one module is ModuleScope's SEM370; the first is
            // the one bound.
            match syntax.Name with
            | Some name ->
                declarations.TryAdd((ConstantOwner.Module declaring, name.Text), syntax)
                |> ignore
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
                | Some name -> declarations.Add((ConstantOwner.Type owner.TypeId, name.Text), syntax)
                | None -> problems.Add(diagnostic "SEM326" tree syntax.Range "constant name is missing")

        problems |> Seq.toList

    let constantKeys (ConstantSources declarations) =
        declarations.Keys :> seq<ConstantOwner * string>

    /// Module constant names per member module: the owner key of the constant each name binds
    /// (a source constant's declaring module, or a dependency constant its import resolved).
    let moduleConstants scope (ConstantSources declarations) =
        declarations
        |> Seq.choose (fun (KeyValue((owner, name), syntax)) ->
            match owner with
            | ConstantOwner.Module _ -> Some(name, syntax.Range, owner)
            | ConstantOwner.Imported _
            | ConstantOwner.Type _ -> None)
        |> Seq.sortBy (fun (_, range, _) -> range.Start)
        |> ModuleScope.view scope
        |> ModuleScope.withImported scope (function
            | ImportedName.Constant key -> Some(ConstantOwner.Imported key)
            | _ -> None)

    let constantSource (ConstantSources declarations) key = declarations[key]
    let tryConstantSource (ConstantSources declarations) key = declarations.TryGetValue key

    let constantSources (ConstantSources declarations) =
        declarations :> seq<KeyValuePair<ConstantOwner * string, ConstantSyntax>>

    // Only module functions enter name lookup; a module sees the dependency functions its imports
    // resolved (ModuleScope).
    let importedFunctionHeadersByName scope (headers: FunctionHeader list) (templates: FunctionHeader list) =
        let byId =
            headers @ templates
            |> List.filter (fun header -> header.OwnerTypeId.IsNone)
            |> List.map (fun header -> header.FunctionId, header)
            |> Map.ofList

        ModuleScope.view scope Seq.empty
        |> ModuleScope.withImported scope (function
            | ImportedName.Function functionId -> Map.tryFind functionId byId
            | _ -> None)

    // Completed headers are checked at the existing late declaration phase.
    // Preserve first-group order and report the second occurrence in each group.
    // Members are unique per owner or conformance; a module function declared twice in one module
    // is ModuleScope's SEM370 (one owner for top-level names).
    let duplicateFunctionProblems tree (headers: seq<FunctionHeader>) =
        let errors = ResizeArray<Diagnostic>()

        let duplicates =
            headers
            |> Seq.filter (fun header -> header.OwnerTypeId.IsSome || header.ConformanceId.IsSome)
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
            { Rows: LayerList<TypeApplicationDraft>
              ById: LayerMap<TypeId, TypeApplicationDraft> }

    let createApplications scope : ApplicationIndex =
        { Rows = LayerList(scope, ResizeArray())
          ById = LayerMap(scope, Dictionary()) }

    /// The worker-private application index (T5.2): the forked stores, with every draft
    /// cloned once — a draft's mutable field/case mappings and request list are private
    /// scratch, and both stores name the same clone per application as canonically.
    /// Logged `MapMutated` writes remain how the merge replays a private mutation.
    let forkApplications (scope: LayerScope) (state: ApplicationIndex) : ApplicationIndex =
        let rows = scope.Forked state.Rows
        let byId = scope.Forked state.ById
        let clones = Dictionary<TypeId, TypeApplicationDraft>()

        let clone (draft: TypeApplicationDraft) =
            match clones.TryGetValue draft.TypeId with
            | true, copy -> copy
            | _ ->
                let copy = { draft with Requests = draft.Requests }
                clones[draft.TypeId] <- copy
                copy

        for index in 0 .. rows.Count - 1 do
            rows[index] <- clone rows[index]

        for key in Seq.toList byId.Keys do
            byId[key] <- clone byId[key]

        { Rows = rows; ById = byId }

    let applications (state: ApplicationIndex) =
        state.Rows :> IReadOnlyList<TypeApplicationDraft>

    let applicationsById (state: ApplicationIndex) =
        state.ById :> IReadOnlyDictionary<TypeId, TypeApplicationDraft>

    let private requested: StoreMutation =
        { Name = "Requests"
          Apply =
            fun target value ->
                let draft = target :?> TypeApplicationDraft
                let origin = unbox<TextRange> value

                if not (List.contains origin draft.Requests) then
                    draft.Requests <- draft.Requests @ [ origin ] }

    let private materialized: StoreMutation =
        { Name = "FieldIds/CaseIds"
          Apply =
            fun target value ->
                let draft = target :?> TypeApplicationDraft
                let fields, cases = unbox<(FieldId * FieldId) list * (CaseId * CaseId) list> value
                draft.FieldIds <- fields
                draft.CaseIds <- cases }

    /// Logs (for a body product kept across requests) that the draft of `typeId` recorded the
    /// source request `origin` (RS2): added when absent.
    let recordedRequest (state: ApplicationIndex) typeId (origin: TextRange) =
        state.ById.Mutated(typeId, box origin, requested)

    /// Logs that the draft of `typeId` published its materialized field and case mappings.
    let publishedMappings (state: ApplicationIndex) typeId fieldIds caseIds =
        state.ById.Mutated(typeId, box (fieldIds, caseIds), materialized)

    // EL1 reconciliation (CALLABLE-IDENTITY-EL1-001): the drafts follow completeIdentities'
    // representative maps; a draft whose identity was merged away leaves the index.
    let rewriteApplicationIdentities (state: ApplicationIndex) maps =
        let rows =
            state.Rows
            |> Seq.filter (fun draft -> SemanticIdentity.typeId maps draft.TypeId = draft.TypeId)
            |> Seq.map (fun draft ->
                { draft with
                    Arguments = List.map (SemanticIdentity.typeId maps) draft.Arguments })
            |> Seq.toList

        state.Rows.Clear()
        state.Rows.AddRange rows
        state.ById.Clear()

        for draft in rows do
            state.ById[draft.TypeId] <- draft

    let applicationNamedTypes (state: ApplicationIndex) =
        state.Rows |> Seq.collect (fun draft -> draft.TypeId :: draft.Arguments)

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
              ById: LayerMap<TypeId, TypeHeader> }

    let createTemplates scope (uniqueHeaders: TypeHeader list) (importedHeaders: TypeHeader list) : TemplateIndex =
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

        { Imported = imported
          ById = LayerMap(scope, byId) }

    /// The worker-private template index (T5.2): the imported map is immutable and
    /// shared; the combined lookup is its fork counterpart.
    let forkTemplates (scope: LayerScope) (state: TemplateIndex) : TemplateIndex =
        { Imported = state.Imported
          ById = scope.Forked state.ById }

    let templatesById (state: TemplateIndex) =
        state.ById :> IReadOnlyDictionary<TypeId, TypeHeader>

    let tryTemplate (state: TemplateIndex) typeId =
        match state.ById.TryGetValue typeId with
        | true, header -> Some header
        | _ -> None

    let private registerTemplate catalog (header: TypeHeader) =
        SemanticTypeCatalog.registerDeclaredTemplate catalog header.TypeId

        SemanticTypeCatalog.registerTemplateParameters catalog header.TypeId (header.Parameters |> List.map _.TypeId)

    let registerTemplateIds (state: TemplateIndex) catalog =
        state.ById.Values |> Seq.iter (registerTemplate catalog)

    let registerGeneratedTemplate (state: TemplateIndex) catalog (header: TypeHeader) =
        state.ById[header.TypeId] <- header
        registerTemplate catalog header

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
                  CaseIds = imported.CaseIds
                  Requests = [] }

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
        let layers = SemanticTypeCatalog.layers catalog

        for application in SemanticTypeCatalog.takeGeneratedApplications catalog do
            if not (state.ById.ContainsKey application.TypeId) then
                let draft =
                    { TypeId = application.TypeId
                      Template = TypeNormalization.applicationTemplate normalization builtins application
                      Arguments = application.Arguments
                      Imported = false
                      ImportedConcrete = None
                      FieldIds = []
                      CaseIds = []
                      Requests = [] }

                // Adopting an application a body created is a consequence of that creation.
                layers.Within(
                    IdentityClaim.ofType application.TypeId,
                    fun () ->
                        state.Rows.Add draft
                        state.ById.Add(draft.TypeId, draft)
                )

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
